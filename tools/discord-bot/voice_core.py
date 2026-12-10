"""Pure voice segmentation, WAV conversion, Gemini wrapper and pipeline (no discord import)."""

from __future__ import annotations

import base64
import io
import json
import logging
import sys
import threading
import wave
from array import array
from collections.abc import Awaitable, Callable
from dataclasses import dataclass, field
from typing import Any

from suggest_core import SlidingWindowRateLimiter, Suggestion, match_trigger

log = logging.getLogger("viralinator")

PCM_RATE = 48000
PCM_CHANNELS = 2
PCM_SAMPLE_WIDTH = 2  # s16le
PCM_BYTES_PER_SECOND = PCM_RATE * PCM_CHANNELS * PCM_SAMPLE_WIDTH  # 192000
PCM_FRAME_MS = 20
PCM_FRAME_BYTES = PCM_BYTES_PER_SECOND * PCM_FRAME_MS // 1000  # 3840

WAV_RATE = 16000
WAV_CHANNELS = 1
WAV_DECIMATE = PCM_RATE // WAV_RATE  # 3
_GROUP_BYTES = (
    PCM_CHANNELS * PCM_SAMPLE_WIDTH * WAV_DECIMATE
)  # 12 bytes = 3 stereo frames

CLASSIFY_PROMPT = (
    "Decide whether the following spoken text is a genuine feature, gameplay, or bug "
    "suggestion for the video game Performative Mail. "
    "If it is, return is_suggestion=true and a concise, cleaned-up suggestion in text. "
    "Otherwise return is_suggestion=false and an empty string.\n\n"
    "Text: "
)

CLASSIFY_RESPONSE_FORMAT: dict[str, Any] = {
    "type": "text",
    "mime_type": "application/json",
    "schema": {
        "type": "object",
        "properties": {
            "is_suggestion": {"type": "boolean"},
            "text": {"type": "string"},
        },
        "required": ["is_suggestion", "text"],
    },
}


@dataclass(frozen=True)
class Utterance:
    user_id: int
    pcm: bytes


@dataclass
class _SsrcBuffer:
    user_id: int | None
    last_seen: float
    buf: bytearray = field(default_factory=bytearray)


class UtteranceSegmenter:
    """Thread-safe per-SSRC PCM buffer that emits utterances on silence or max length."""

    def __init__(
        self,
        silence_seconds: float = 0.8,
        max_seconds: float = 30.0,
        min_seconds: float = 0.3,
        is_ignored: Callable[[int], bool] | None = None,
    ) -> None:
        self.silence_seconds = silence_seconds
        self.max_seconds = max_seconds
        self.min_seconds = min_seconds
        self._max_bytes = round(max_seconds * PCM_BYTES_PER_SECOND)
        self._min_bytes = round(min_seconds * PCM_BYTES_PER_SECOND)
        self._is_ignored = is_ignored or (lambda _uid: False)
        self._lock = threading.Lock()
        self._ssrc_user: dict[int, int] = {}
        self._buffers: dict[int, _SsrcBuffer] = {}
        self._ready: list[Utterance] = []

    def feed(self, ssrc: int, user_id: int | None, pcm: bytes, now: float) -> None:
        if not pcm:
            return
        with self._lock:
            if user_id is not None:
                self._ssrc_user[ssrc] = user_id
            uid = user_id if user_id is not None else self._ssrc_user.get(ssrc)
            if uid is not None and self._is_ignored(uid):
                self._buffers.pop(ssrc, None)
                return
            state = self._buffers.get(ssrc)
            if state is None:
                state = _SsrcBuffer(user_id=uid, last_seen=now)
                self._buffers[ssrc] = state
            elif uid is not None:
                state.user_id = uid
            state.buf.extend(pcm)
            state.last_seen = now
            while len(state.buf) >= self._max_bytes:
                chunk = bytes(state.buf[: self._max_bytes])
                del state.buf[: self._max_bytes]
                if state.user_id is not None and not self._is_ignored(state.user_id):
                    self._ready.append(Utterance(user_id=state.user_id, pcm=chunk))
            if not state.buf:
                self._buffers.pop(ssrc, None)

    def map_ssrc(self, ssrc: int, user_id: int) -> None:
        with self._lock:
            self._ssrc_user[ssrc] = user_id
            state = self._buffers.get(ssrc)
            if state is None:
                return
            if self._is_ignored(user_id):
                self._buffers.pop(ssrc, None)
                return
            state.user_id = user_id

    def tick(self, now: float) -> list[Utterance]:
        with self._lock:
            out = [u for u in self._ready if not self._is_ignored(u.user_id)]
            self._ready.clear()
            for ssrc, state in list(self._buffers.items()):
                if now - state.last_seen + 1e-9 < self.silence_seconds:
                    continue
                self._buffers.pop(ssrc)
                uid = (
                    state.user_id
                    if state.user_id is not None
                    else self._ssrc_user.get(ssrc)
                )
                if uid is None or self._is_ignored(uid):
                    continue
                if len(state.buf) < self._min_bytes:
                    continue
                out.append(Utterance(user_id=uid, pcm=bytes(state.buf)))
            return out

    def clear(self) -> None:
        with self._lock:
            self._buffers.clear()
            self._ready.clear()
            self._ssrc_user.clear()


def pcm_to_wav(pcm: bytes) -> bytes:
    """Convert 48 kHz stereo s16le PCM to 16 kHz mono WAV bytes in memory."""
    usable = len(pcm) - (len(pcm) % _GROUP_BYTES)
    samples = array("h")
    if usable:
        samples.frombytes(pcm[:usable])
        if sys.byteorder != "little":
            samples.byteswap()
        mono = array(
            "h",
            (
                (a + b + c + d + e + f) // 6
                for a, b, c, d, e, f in zip(
                    samples[0::6],
                    samples[1::6],
                    samples[2::6],
                    samples[3::6],
                    samples[4::6],
                    samples[5::6],
                    strict=True,
                )
            ),
        )
        if sys.byteorder != "little":
            mono.byteswap()
        raw = mono.tobytes()
    else:
        raw = b""
    buf = io.BytesIO()
    with wave.open(buf, "wb") as wf:
        wf.setnchannels(WAV_CHANNELS)
        wf.setsampwidth(PCM_SAMPLE_WIDTH)
        wf.setframerate(WAV_RATE)
        wf.writeframes(raw)
    return buf.getvalue()


class GeminiClient:
    """Thin async wrapper over google.genai interactions for transcription and classification."""

    def __init__(
        self,
        key: str,
        transcribe_model: str,
        text_model: str,
        client: Any = None,
    ) -> None:
        self._key = key
        self.transcribe_model = transcribe_model
        self.text_model = text_model
        self._client = client

    def __repr__(self) -> str:
        return (
            f"GeminiClient(transcribe_model={self.transcribe_model!r}, "
            f"text_model={self.text_model!r})"
        )

    def _get_client(self) -> Any:
        if self._client is None:
            from google import genai

            self._client = genai.Client(api_key=self._key)
        return self._client

    async def transcribe(self, wav: bytes) -> str:
        encoded = base64.b64encode(wav).decode("ascii")
        response = await self._get_client().aio.interactions.create(
            model=self.transcribe_model,
            input=[{"type": "audio", "data": encoded, "mime_type": "audio/wav"}],
        )
        return response.output_text or ""

    async def classify(self, text: str) -> tuple[bool, str]:
        try:
            response = await self._get_client().aio.interactions.create(
                model=self.text_model,
                input=CLASSIFY_PROMPT + text,
                response_format=CLASSIFY_RESPONSE_FORMAT,
            )
            data = json.loads(response.output_text or "")
        except Exception as exc:  # noqa: BLE001
            log.warning("Gemini classify failed: %s", type(exc).__name__)
            return False, ""
        if not isinstance(data, dict):
            return False, ""
        is_suggestion = data.get("is_suggestion")
        cleaned = data.get("text")
        if not isinstance(is_suggestion, bool) or not isinstance(cleaned, str):
            return False, ""
        cleaned = cleaned.strip()
        if not is_suggestion or not cleaned:
            return False, ""
        return True, cleaned


class VoicePipeline:
    """Transcribe -> trigger -> classify -> rate limit -> send."""

    def __init__(
        self,
        gemini: Any,
        limiter: SlidingWindowRateLimiter,
        send: Callable[[Suggestion], Awaitable[bool]],
    ) -> None:
        self.gemini = gemini
        self.limiter = limiter
        self.send = send

    async def process(
        self,
        utterance: Utterance,
        author_name: str,
        link: str,
        channel_name: str,
    ) -> str:
        uid = utterance.user_id
        wav = pcm_to_wav(utterance.pcm)
        try:
            transcript = (await self.gemini.transcribe(wav)).strip()
        except Exception as exc:  # noqa: BLE001
            log.warning("Gemini transcribe failed: %s", type(exc).__name__)
            return self._outcome(uid, "empty")
        finally:
            del wav
        if not transcript:
            return self._outcome(uid, "empty")
        after = match_trigger(transcript)
        del transcript
        if after is None:
            return self._outcome(uid, "no_trigger")
        if not after:
            return self._outcome(uid, "not_suggestion")
        is_suggestion, cleaned = await self.gemini.classify(after)
        if not is_suggestion or not cleaned:
            return self._outcome(uid, "not_suggestion")
        if not self.limiter.allow(uid):
            return self._outcome(uid, "rate_limited")
        ok = await self.send(
            Suggestion(
                author=author_name,
                author_id=uid,
                text=cleaned,
                link=link,
                channel=channel_name,
                source="voice",
            )
        )
        return self._outcome(uid, "sent" if ok else "send_failed")

    @staticmethod
    def _outcome(user_id: int, outcome: str) -> str:
        log.info("voice utterance user=%s outcome=%s", user_id, outcome)
        return outcome
