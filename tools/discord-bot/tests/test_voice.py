import base64
import io
import struct
import wave
from datetime import UTC, datetime
from types import SimpleNamespace

import pytest

import bot as bot_module
from bot import Viralinator, VoiceSink, has_human, has_unmuted_human, is_dave_ready
from suggest_core import (
    Config,
    ConfigError,
    OptOutStore,
    SlidingWindowRateLimiter,
    Suggestion,
    build_payload,
)
from voice_core import (
    PCM_BYTES_PER_SECOND,
    PCM_FRAME_BYTES,
    GeminiClient,
    Utterance,
    UtteranceSegmenter,
    VoicePipeline,
    pcm_to_wav,
)


def make_frame(fill: int = 1) -> bytes:
    return bytes([fill]) * PCM_FRAME_BYTES


@pytest.fixture
def env(tmp_path):
    return {
        "DISCORD_TOKEN_FILE": str(tmp_path / "missing-token"),
        "BOT_ENV_FILE": str(tmp_path / "missing-bot.env"),
        "GEMINI_KEY_FILE": str(tmp_path / "missing-gemini-key"),
        "DISCORD_TOKEN": "env-token",
        "WEBHOOK_URL": "https://webhook.invalid/hook",
        "WEBHOOK_SECRET": "secret",
        "STATE_DIR": str(tmp_path / "state"),
    }


# --- Config voice settings ---


def test_config_voice_on_loads_key_and_hides_in_repr(env, tmp_path):
    key_file = tmp_path / "gemini_key"
    key_file.write_text("  super-secret-gemini-key \n")
    cfg = Config.from_env(
        {
            **env,
            "VOICE_TRANSCRIBE": "1",
            "GEMINI_KEY_FILE": str(key_file),
            "GEMINI_TRANSCRIBE_MODEL": "custom-transcribe",
            "GEMINI_TEXT_MODEL": "custom-text",
            "SILENCE_SECONDS": "0.9",
            "MAX_UTTERANCE_SECONDS": "25",
        }
    )
    assert cfg.voice_transcribe is True
    assert cfg.gemini_key == "super-secret-gemini-key"
    assert cfg.gemini_key_file == key_file
    assert cfg.transcribe_model == "custom-transcribe"
    assert cfg.text_model == "custom-text"
    assert cfg.silence_seconds == 0.9
    assert cfg.max_utterance_seconds == 25.0
    assert "super-secret-gemini-key" not in repr(cfg)


def test_config_voice_on_defaults(env, tmp_path):
    key_file = tmp_path / "gemini_key"
    key_file.write_text("gem-key\n")
    cfg = Config.from_env(
        {**env, "VOICE_TRANSCRIBE": "1", "GEMINI_KEY_FILE": str(key_file)}
    )
    assert cfg.transcribe_model == "gemini-3.5-transcribe"
    assert cfg.text_model == "gemini-3.5-flash-lite"
    assert cfg.silence_seconds == 0.8
    assert cfg.max_utterance_seconds == 30.0


def test_config_voice_on_missing_or_empty_key_fails_fast(env, tmp_path):
    with pytest.raises(ConfigError, match="missing"):
        Config.from_env({**env, "VOICE_TRANSCRIBE": "1"})

    empty = tmp_path / "empty_key"
    empty.write_text("   \n")
    with pytest.raises(ConfigError, match="empty"):
        Config.from_env({**env, "VOICE_TRANSCRIBE": "1", "GEMINI_KEY_FILE": str(empty)})


def test_config_voice_off_never_reads_key_file(env, tmp_path):
    # Point at a directory: reading it would raise IsADirectoryError if touched.
    bad_path = tmp_path / "dir_not_a_file"
    bad_path.mkdir()
    cfg = Config.from_env({**env, "GEMINI_KEY_FILE": str(bad_path)})
    assert cfg.voice_transcribe is False
    assert cfg.gemini_key is None


@pytest.mark.parametrize(
    ("name", "value"),
    [
        ("SILENCE_SECONDS", "0"),
        ("SILENCE_SECONDS", "-0.5"),
        ("SILENCE_SECONDS", "abc"),
        ("MAX_UTTERANCE_SECONDS", "0"),
        ("MAX_UTTERANCE_SECONDS", "nan"),
    ],
)
def test_config_invalid_timing_fails_fast(env, name, value):
    with pytest.raises(ConfigError, match=name):
        Config.from_env({**env, name: value})


# --- UtteranceSegmenter ---


def test_segmenter_emits_after_silence_and_not_before():
    seg = UtteranceSegmenter(silence_seconds=0.8, max_seconds=30.0)
    frame = make_frame(7)
    t = 100.0
    for _ in range(50):  # 1.0 s
        seg.feed(101, 42, frame, t)
        t += 0.02
    last_t = t - 0.02

    assert seg.tick(last_t + 0.79) == []
    out = seg.tick(last_t + 0.8)
    assert len(out) == 1
    assert out[0].user_id == 42
    assert len(out[0].pcm) == 192000
    assert seg.tick(last_t + 2.0) == []


def test_segmenter_two_interleaved_speakers():
    seg = UtteranceSegmenter(silence_seconds=0.8, max_seconds=30.0)
    f1, f2 = make_frame(1), make_frame(2)
    t = 10.0
    for _ in range(25):  # 0.5 s each
        seg.feed(1, 10, f1, t)
        seg.feed(2, 20, f2, t + 0.01)
        t += 0.02

    out = seg.tick(t + 1.0)
    assert [(u.user_id, len(u.pcm)) for u in out] == [
        (10, 96000),
        (20, 96000),
    ]
    assert out[0].pcm == f1 * 25
    assert out[1].pcm == f2 * 25


def test_segmenter_cuts_at_max_seconds_immediately_and_emits_remainder():
    seg = UtteranceSegmenter(silence_seconds=0.8, max_seconds=30.0)
    frame = make_frame(3)
    t = 0.0
    emitted_during_stream = []
    for _ in range(1750):  # 35.0 s
        seg.feed(7, 99, frame, t)
        emitted_during_stream.extend(seg.tick(t))
        t += 0.02
    last_t = t - 0.02

    assert len(emitted_during_stream) == 1
    assert emitted_during_stream[0].user_id == 99
    assert len(emitted_during_stream[0].pcm) == 5760000

    assert seg.tick(last_t + 0.5) == []
    remainder = seg.tick(last_t + 0.8)
    assert len(remainder) == 1
    assert remainder[0].user_id == 99
    assert len(remainder[0].pcm) == 960000


def test_segmenter_drops_short_blip():
    seg = UtteranceSegmenter(silence_seconds=0.8, max_seconds=30.0, min_seconds=0.3)
    frame = make_frame(4)
    t = 5.0
    for _ in range(14):  # 0.28 s < 0.3 s
        seg.feed(1, 42, frame, t)
        t += 0.02
    assert seg.tick(t + 1.0) == []


def test_segmenter_drops_unmapped_ssrc():
    seg = UtteranceSegmenter(silence_seconds=0.8, max_seconds=30.0)
    frame = make_frame(5)
    t = 0.0
    for _ in range(30):
        seg.feed(555, None, frame, t)
        t += 0.02
    assert seg.tick(t + 1.0) == []


def test_segmenter_early_packet_attribution():
    seg = UtteranceSegmenter(silence_seconds=0.8, max_seconds=30.0)
    early, late = make_frame(1), make_frame(2)
    t = 0.0
    for _ in range(10):  # 0.2 s before SSRC mapped
        seg.feed(88, None, early, t)
        t += 0.02
    seg.map_ssrc(88, 77)
    for _ in range(15):  # 0.3 s after mapping
        seg.feed(88, None, late, t)
        t += 0.02

    out = seg.tick(t + 1.0)
    assert len(out) == 1
    assert out[0].user_id == 77
    assert out[0].pcm == early * 10 + late * 15


def test_segmenter_drops_ignored_user_and_early_buffered_audio():
    ignored = {42}
    seg = UtteranceSegmenter(
        silence_seconds=0.8, max_seconds=30.0, is_ignored=ignored.__contains__
    )
    frame = make_frame(9)
    t = 0.0
    # Known ignored user: dropped immediately
    for _ in range(30):
        seg.feed(1, 42, frame, t)
        t += 0.02
    # Unknown SSRC buffered early, then mapped to ignored user: dropped at map_ssrc
    for _ in range(30):
        seg.feed(2, None, frame, t)
        t += 0.02
    seg.map_ssrc(2, 42)
    assert seg.tick(t + 1.0) == []


def test_segmenter_consults_optout_store_in_tmp_path(tmp_path):
    store = OptOutStore(tmp_path / "optout.json")
    store.opt_out(42)
    seg = UtteranceSegmenter(
        silence_seconds=0.8, max_seconds=30.0, is_ignored=store.__contains__
    )
    frame = make_frame(2)
    t = 0.0
    for _ in range(25):
        seg.feed(1, 42, frame, t)
        seg.feed(2, 43, frame, t)
        t += 0.02
    out = seg.tick(t + 1.0)
    assert [u.user_id for u in out] == [43]

    store.opt_in(42)
    t += 2.0
    for _ in range(25):
        seg.feed(1, 42, frame, t)
        t += 0.02
    out = seg.tick(t + 1.0)
    assert [u.user_id for u in out] == [42]


# --- pcm_to_wav ---


def test_pcm_to_wav_downmixes_and_decimates():
    # 960 stereo frames (20 ms at 48 kHz) with L=1000, R=3000 -> mono average 2000
    input_frames = 960
    pcm = struct.pack("<hh", 1000, 3000) * input_frames
    wav_bytes = pcm_to_wav(pcm)

    with wave.open(io.BytesIO(wav_bytes), "rb") as wf:
        assert wf.getnchannels() == 1
        assert wf.getframerate() == 16000
        assert wf.getsampwidth() == 2
        assert wf.getnframes() == input_frames // 3
        frames = wf.readframes(wf.getnframes())

    samples = struct.unpack(f"<{input_frames // 3}h", frames)
    assert samples == (2000,) * (input_frames // 3)


# --- GeminiClient ---


class FakeInteractions:
    def __init__(self, responses):
        self.responses = list(responses)
        self.calls = []

    async def create(self, **kwargs):
        self.calls.append(kwargs)
        resp = self.responses.pop(0)
        if isinstance(resp, BaseException):
            raise resp
        return resp


def make_fake_genai(responses):
    interactions = FakeInteractions(responses)
    client = SimpleNamespace(aio=SimpleNamespace(interactions=interactions))
    return client, interactions


async def test_gemini_client_transcribe_sends_wav_base64():
    fake_client, interactions = make_fake_genai(
        [SimpleNamespace(output_text="suggestion add dogs")]
    )
    gemini = GeminiClient(
        "secret-key", "gemini-3.5-transcribe", "gemini-3.5-flash-lite", fake_client
    )
    wav = b"RIFFfakewavbytes"
    text = await gemini.transcribe(wav)

    assert text == "suggestion add dogs"
    assert "secret-key" not in repr(gemini)
    assert len(interactions.calls) == 1
    call = interactions.calls[0]
    assert call["model"] == "gemini-3.5-transcribe"
    assert len(call["input"]) == 1
    audio_part = call["input"][0]
    assert audio_part["type"] == "audio"
    assert audio_part["mime_type"] == "audio/wav"
    assert base64.b64decode(audio_part["data"]) == wav


async def test_gemini_client_classify_parses_json():
    fake_client, interactions = make_fake_genai(
        [
            SimpleNamespace(
                output_text='{"is_suggestion": true, "text": "Add more dogs"}'
            )
        ]
    )
    gemini = GeminiClient(
        "secret-key", "gemini-3.5-transcribe", "gemini-3.5-flash-lite", fake_client
    )
    ok, cleaned = await gemini.classify("add more dogs")

    assert (ok, cleaned) == (True, "Add more dogs")
    assert len(interactions.calls) == 1
    call = interactions.calls[0]
    assert call["model"] == "gemini-3.5-flash-lite"
    assert call["response_format"]["mime_type"] == "application/json"
    assert call["response_format"]["schema"]["required"] == ["is_suggestion", "text"]


@pytest.mark.parametrize(
    "response",
    [
        SimpleNamespace(output_text="not valid json"),
        SimpleNamespace(output_text="[]"),
        SimpleNamespace(output_text='{"is_suggestion": "yes", "text": "x"}'),
        SimpleNamespace(output_text='{"is_suggestion": false, "text": "nope"}'),
        SimpleNamespace(output_text=None),
        RuntimeError("network boom"),
    ],
)
async def test_gemini_client_classify_bad_json_or_error_returns_false(response):
    fake_client, _ = make_fake_genai([response])
    gemini = GeminiClient(
        "secret-key", "gemini-3.5-transcribe", "gemini-3.5-flash-lite", fake_client
    )
    assert await gemini.classify("add dogs") == (False, "")


# --- VoicePipeline ---


class FakeGemini:
    def __init__(self, transcript: str, classify_result: tuple[bool, str] = (True, "")):
        self.transcript = transcript
        self.classify_result = classify_result
        self.transcribe_calls: list[bytes] = []
        self.classify_calls: list[str] = []

    async def transcribe(self, wav: bytes) -> str:
        self.transcribe_calls.append(wav)
        return self.transcript

    async def classify(self, text: str) -> tuple[bool, str]:
        self.classify_calls.append(text)
        return self.classify_result


def sample_utterance(uid: int = 42) -> Utterance:
    return Utterance(user_id=uid, pcm=bytes(PCM_BYTES_PER_SECOND // 2))


async def test_pipeline_no_trigger_drops_before_classify():
    gemini = FakeGemini("just chatting about mail trucks")
    sent: list[Suggestion] = []

    async def send(s: Suggestion) -> bool:
        sent.append(s)
        return True

    pipe = VoicePipeline(gemini, SlidingWindowRateLimiter(), send)
    outcome = await pipe.process(
        sample_utterance(), "Evan", "https://discord.com/channels/1/9", "General"
    )
    assert outcome == "no_trigger"
    assert len(gemini.transcribe_calls) == 1
    assert gemini.classify_calls == []
    assert sent == []


async def test_pipeline_empty_transcript():
    gemini = FakeGemini("   ")
    sent: list[Suggestion] = []

    async def send(s: Suggestion) -> bool:
        sent.append(s)
        return True

    pipe = VoicePipeline(gemini, SlidingWindowRateLimiter(), send)
    outcome = await pipe.process(
        sample_utterance(), "Evan", "https://discord.com/channels/1/9", "General"
    )
    assert outcome == "empty"
    assert gemini.classify_calls == []
    assert sent == []


async def test_pipeline_trigger_and_classify_yes_sends_voice_payload():
    gemini = FakeGemini(
        "Hey Viralinator, add a golden retriever mail carrier",
        (True, "Add a golden retriever mail carrier"),
    )
    sent: list[Suggestion] = []

    async def send(s: Suggestion) -> bool:
        sent.append(s)
        return True

    pipe = VoicePipeline(gemini, SlidingWindowRateLimiter(), send)
    outcome = await pipe.process(
        sample_utterance(42), "Evan", "https://discord.com/channels/1/9", "General"
    )

    assert outcome == "sent"
    assert gemini.classify_calls == ["add a golden retriever mail carrier"]
    assert sent == [
        Suggestion(
            author="Evan",
            author_id=42,
            text="Add a golden retriever mail carrier",
            link="https://discord.com/channels/1/9",
            channel="General",
            source="voice",
        )
    ]
    when = datetime(2026, 12, 10, 16, 30, 0, tzinfo=UTC)
    assert build_payload(sent[0], when) == {
        "author": "Evan",
        "author_id": "42",
        "text": "Add a golden retriever mail carrier",
        "link": "https://discord.com/channels/1/9",
        "channel": "General",
        "time": "2026-12-10T16:30:00Z",
        "source": "voice",
        "test": False,
    }


async def test_pipeline_classify_no_drops():
    gemini = FakeGemini("suggestion never mind", (False, ""))
    sent: list[Suggestion] = []

    async def send(s: Suggestion) -> bool:
        sent.append(s)
        return True

    pipe = VoicePipeline(gemini, SlidingWindowRateLimiter(), send)
    outcome = await pipe.process(
        sample_utterance(), "Evan", "https://discord.com/channels/1/9", "General"
    )
    assert outcome == "not_suggestion"
    assert gemini.classify_calls == ["never mind"]
    assert sent == []


async def test_pipeline_rate_limited():
    gemini = FakeGemini("suggestion: add cats", (True, "Add cats"))
    limiter = SlidingWindowRateLimiter(limit=1, clock=lambda: 100.0)
    sent: list[Suggestion] = []

    async def send(s: Suggestion) -> bool:
        sent.append(s)
        return True

    pipe = VoicePipeline(gemini, limiter, send)
    first = await pipe.process(
        sample_utterance(42), "Evan", "https://discord.com/channels/1/9", "General"
    )
    second = await pipe.process(
        sample_utterance(42), "Evan", "https://discord.com/channels/1/9", "General"
    )
    assert first == "sent"
    assert second == "rate_limited"
    assert len(sent) == 1


async def test_pipeline_send_failed():
    gemini = FakeGemini("suggestion: add cats", (True, "Add cats"))

    async def send(_s: Suggestion) -> bool:
        return False

    pipe = VoicePipeline(gemini, SlidingWindowRateLimiter(), send)
    outcome = await pipe.process(
        sample_utterance(42), "Evan", "https://discord.com/channels/1/9", "General"
    )
    assert outcome == "send_failed"


# --- Bot adapter helpers ---


def test_dave_ready_and_member_helpers():
    no_dave = SimpleNamespace(
        _connection=SimpleNamespace(dave_protocol_version=0, dave_session=None)
    )
    assert is_dave_ready(no_dave) is True

    dave_waiting = SimpleNamespace(
        _connection=SimpleNamespace(
            dave_protocol_version=1, dave_session=SimpleNamespace(ready=False)
        )
    )
    assert is_dave_ready(dave_waiting) is False

    dave_ready = SimpleNamespace(
        _connection=SimpleNamespace(
            dave_protocol_version=1, dave_session=SimpleNamespace(ready=True)
        )
    )
    assert is_dave_ready(dave_ready) is True

    bot_member = SimpleNamespace(
        bot=True, voice=SimpleNamespace(self_mute=False, mute=False)
    )
    muted_human = SimpleNamespace(
        bot=False, voice=SimpleNamespace(self_mute=True, mute=False)
    )
    unmuted_human = SimpleNamespace(
        bot=False, voice=SimpleNamespace(self_mute=False, mute=False)
    )
    assert has_human(SimpleNamespace(members=[bot_member])) is False
    assert has_human(SimpleNamespace(members=[bot_member, muted_human])) is True
    assert (
        has_unmuted_human(SimpleNamespace(members=[bot_member, muted_human])) is False
    )
    assert (
        has_unmuted_human(SimpleNamespace(members=[bot_member, unmuted_human])) is True
    )


def test_voice_sink_feeds_segmenter_and_cleanup_is_noop():
    now = [10.0]
    seg = UtteranceSegmenter(silence_seconds=0.8, max_seconds=30.0)
    sink = VoiceSink(seg, clock=lambda: now[0])
    pkt = SimpleNamespace(packet=SimpleNamespace(ssrc=12), pcm=make_frame(5))
    human = SimpleNamespace(id=42, bot=False)
    bot_user = SimpleNamespace(id=99, bot=True)

    for _ in range(25):
        sink.write(pkt, human)
        sink.write(pkt, bot_user)
        now[0] += 0.02
    assert sink.last_packet_at == pytest.approx(10.48)
    out = seg.tick(12.0)
    assert [(u.user_id, len(u.pcm)) for u in out] == [(42, 96000)]

    sink.cleanup()
    assert sink.finished is True


async def test_bot_auto_leave_when_last_human_leaves(env):
    cfg = Config.from_env(env)
    bot = Viralinator(cfg)
    assert bot.gemini is None
    assert bot.segmenter is None

    disconnected = []

    class FakeVC:
        def __init__(self, channel):
            self.channel = channel

        def is_connected(self):
            return True

        def is_recording(self):
            return False

        async def disconnect(self, *, force=False):
            disconnected.append(force)

    bot_member = SimpleNamespace(id=1, bot=True)
    channel = SimpleNamespace(id=9, name="General", members=[bot_member])
    vc = FakeVC(channel)
    guild = SimpleNamespace(id=100, name="Test", voice_client=vc)
    human = SimpleNamespace(id=42, bot=False, guild=guild)

    await bot.on_voice_state_update(
        human,
        before=SimpleNamespace(channel=channel),
        after=SimpleNamespace(channel=None),
    )
    assert disconnected == [True]


async def test_bot_rejoins_configured_channel_when_human_joins(env):
    cfg = Config.from_env(
        {**env, "AUTOJOIN_GUILD": "Swift Soundboard", "AUTOJOIN_CHANNEL": "General"}
    )
    bot = Viralinator(cfg)
    joined = []

    async def fake_join(ch, *, announce=True):
        joined.append((ch.name, announce))

    bot.join = fake_join  # type: ignore[method-assign]
    guild = SimpleNamespace(id=100, name="SWIFT SOUNDBOARD", voice_client=None)
    channel = SimpleNamespace(id=9, name="General", guild=guild)
    human = SimpleNamespace(id=42, bot=False, guild=guild)

    await bot.on_voice_state_update(
        human,
        before=SimpleNamespace(channel=None),
        after=SimpleNamespace(channel=channel),
    )
    assert joined == [("General", True)]


async def test_watchdog_stall_reconnect_backs_off_until_packets_return(
    env, monkeypatch
):
    bot = Viralinator(Config.from_env(env))
    reconnects = []

    class FakeVC:
        _connection = SimpleNamespace(dave_protocol_version=0, dave_session=None)

        def is_connected(self):
            return True

        def is_recording(self):
            return True

        async def disconnect(self, *, force=False):
            pass

    human = SimpleNamespace(id=42, bot=False, voice=None)
    channel = SimpleNamespace(id=9, name="General", members=[human])
    vc = FakeVC()
    vc.channel = channel
    guild = SimpleNamespace(id=100, name="Test", voice_client=vc)

    async def fake_join(ch, *, announce=True):
        reconnects.append(announce)

    bot.join = fake_join  # type: ignore[method-assign]
    bot.stop_voice = lambda *a, **k: None  # type: ignore[method-assign]
    bot._voice_channel = channel
    bot._sink = SimpleNamespace(last_packet_at=0.0)
    clock = SimpleNamespace(now=100.0)
    monkeypatch.setattr(bot_module.time, "monotonic", lambda: clock.now)

    for now in (100.0, 159.0):
        clock.now = now
        await bot._watchdog_check(guild)
    assert reconnects == []
    clock.now = 160.0
    await bot._watchdog_check(guild)
    assert reconnects == [False]
    clock.now = 219.0
    await bot._watchdog_check(guild)
    assert reconnects == [False]
    clock.now = 220.0
    await bot._watchdog_check(guild)
    assert reconnects == [False, False]
    bot._sink.last_packet_at = clock.now = 300.0
    await bot._watchdog_check(guild)
    assert bot._stall_after == 60.0
