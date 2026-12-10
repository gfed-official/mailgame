import json
from datetime import UTC, datetime, timedelta, timezone

import pytest

from suggest_core import (
    Config,
    ConfigError,
    OptOutStore,
    SlidingWindowRateLimiter,
    Suggestion,
    build_payload,
    find_by_name_or_id,
    long_enough,
    match_trigger,
)


@pytest.fixture
def env(tmp_path):
    # Point every file path at tmp_path so tests never read real secrets.
    return {
        "DISCORD_TOKEN_FILE": str(tmp_path / "missing-token"),
        "BOT_ENV_FILE": str(tmp_path / "missing-bot.env"),
        "GEMINI_KEY_FILE": str(tmp_path / "missing-gemini-key"),
        "DISCORD_TOKEN": "env-token",
        "WEBHOOK_URL": "https://webhook.invalid/hook",
        "WEBHOOK_SECRET": "secret",
        "STATE_DIR": str(tmp_path / "state"),
    }


def test_config_reads_token_file_first(env, tmp_path):
    token = tmp_path / "token"
    token.write_text("file-token\n")
    cfg = Config.from_env({**env, "DISCORD_TOKEN_FILE": str(token)})
    assert cfg.discord_token == "file-token"
    assert cfg.webhook_configured
    assert cfg.autojoin_enabled is False
    assert cfg.voice_transcribe is False


def test_config_falls_back_to_token_env(env):
    assert Config.from_env(env).discord_token == "env-token"


def test_config_missing_token_fails_fast(env):
    del env["DISCORD_TOKEN"]
    with pytest.raises(ConfigError, match="No Discord token"):
        Config.from_env(env)


def test_config_webhook_optional_but_paired(env):
    del env["WEBHOOK_URL"], env["WEBHOOK_SECRET"]
    assert Config.from_env(env).webhook_configured is False
    with pytest.raises(ConfigError, match="both"):
        Config.from_env({**env, "WEBHOOK_URL": "https://webhook.invalid/hook"})


def test_config_loads_bot_env_file_with_process_env_winning(env, tmp_path):
    env_file = tmp_path / "bot.env"
    env_file.write_text(
        "# comment\nWEBHOOK_URL=https://file.invalid/hook\n"
        "export WEBHOOK_SECRET='file-secret'\nAUTOJOIN_CHANNEL=Lobby\n"
    )
    del env["WEBHOOK_URL"], env["WEBHOOK_SECRET"]
    cfg = Config.from_env({**env, "BOT_ENV_FILE": str(env_file)})
    assert cfg.webhook_url == "https://file.invalid/hook"
    assert cfg.webhook_secret == "file-secret"
    assert cfg.autojoin_channel == "Lobby"
    cfg = Config.from_env(
        {**env, "BOT_ENV_FILE": str(env_file), "AUTOJOIN_CHANNEL": "General"}
    )
    assert cfg.autojoin_channel == "General"


def test_autojoin_needs_both_guild_and_channel(env):
    assert Config.from_env({**env, "AUTOJOIN_GUILD": "x"}).autojoin_enabled is False
    cfg = Config.from_env({**env, "AUTOJOIN_GUILD": "x", "AUTOJOIN_CHANNEL": "y"})
    assert cfg.autojoin_enabled is True


def test_find_by_name_or_id():
    class Item:
        def __init__(self, id, name):
            self.id, self.name = id, name

    guilds = [Item(1, "Other"), Item(1234, "SWIFT SOUNDBOARD")]
    assert find_by_name_or_id(guilds, "Swift Soundboard") is guilds[1]
    assert find_by_name_or_id(guilds, "1234") is guilds[1]
    assert find_by_name_or_id(guilds, " other ") is guilds[0]
    assert find_by_name_or_id(guilds, "general") is None
    assert find_by_name_or_id(guilds, "999") is None


def test_config_repr_hides_secrets(env):
    text = repr(Config.from_env({**env, "WEBHOOK_SECRET": "hunter2"}))
    assert "env-token" not in text
    assert "hunter2" not in text
    assert "webhook.invalid" not in text


def test_optout_persists_atomically(tmp_path):
    path = tmp_path / "state" / "optout.json"
    store = OptOutStore(path)
    store.opt_out(42)
    store.opt_out(7)
    assert 42 in OptOutStore(path)
    store.opt_in(42)
    reloaded = OptOutStore(path)
    assert 42 not in reloaded
    assert 7 in reloaded
    assert json.loads(path.read_text()) == [7]
    assert sorted(p.name for p in path.parent.iterdir()) == ["optout.json"]


@pytest.mark.parametrize(
    ("transcript", "expected"),
    [
        ("suggestion: add dogs", "add dogs"),
        ("Suggestion, more trucks", "more trucks"),
        ("suggestions add a map", "add a map"),
        ("um suggestion add hats", "add hats"),
        ("sugestion add rain", "add rain"),
        ("Hey Viralinator, faster mail", "faster mail"),
        ("hey viral inator add cats", "add cats"),
        ("hey viralinater add rain", "add rain"),
        ("heyviralinator add x", "add x"),
        ("I have a suggestion about trucks", None),
        ("my suggestion is x", None),
        ("suggest more trucks", None),
        ("viralinator do this", None),
        ("hey mailbot add cats", None),
        ("hello there", None),
        ("", None),
    ],
)
def test_match_trigger(transcript, expected):
    assert match_trigger(transcript) == expected


@pytest.mark.parametrize(
    ("text", "expected"),
    [
        ("", False),
        ("short", False),
        ("   123456789   ", False),
        ("1234567890", True),
        ("please add more mailboxes", True),
    ],
)
def test_minimum_length(text, expected):
    assert long_enough(text) is expected


class FakeClock:
    def __init__(self):
        self.now = 1000.0

    def __call__(self):
        return self.now


def test_rate_limit_five_per_hour_sliding():
    clock = FakeClock()
    limiter = SlidingWindowRateLimiter(clock=clock)
    assert [limiter.allow(1) for _ in range(5)] == [True] * 5
    assert limiter.allow(1) is False
    clock.now += 3599
    assert limiter.allow(1) is False
    clock.now += 1
    assert limiter.allow(1) is True


def test_rate_limit_is_per_user():
    limiter = SlidingWindowRateLimiter(clock=FakeClock())
    for _ in range(5):
        limiter.allow(1)
    assert limiter.allow(2) is True


def test_payload_shape():
    s = Suggestion(
        author="Evan",
        author_id=42,
        text="add a dog",
        link="https://discord.com/channels/1/2/3",
        channel="suggestions",
    )
    when = datetime(2026, 12, 10, 8, 30, 0, tzinfo=timezone(timedelta(hours=-8)))
    assert build_payload(s, when) == {
        "author": "Evan",
        "author_id": "42",
        "text": "add a dog",
        "link": "https://discord.com/channels/1/2/3",
        "channel": "suggestions",
        "time": "2026-12-10T16:30:00Z",
        "source": "slash",
        "test": False,
    }


def test_voice_payload_shape():
    s = Suggestion(
        author="Evan",
        author_id=42,
        text="add a dog",
        link="https://discord.com/channels/1/9",
        channel="General",
        source="voice",
    )
    when = datetime(2026, 12, 10, 16, 30, 0, tzinfo=UTC)
    assert build_payload(s, when) == {
        "author": "Evan",
        "author_id": "42",
        "text": "add a dog",
        "link": "https://discord.com/channels/1/9",
        "channel": "General",
        "time": "2026-12-10T16:30:00Z",
        "source": "voice",
        "test": False,
    }
