from datetime import datetime, timedelta, timezone

import pytest

from suggest_core import (
    Config,
    ConfigError,
    SlidingWindowRateLimiter,
    Suggestion,
    build_payload,
    long_enough,
)

ENV = {
    "DISCORD_TOKEN": "token",
    "WEBHOOK_URL": "https://webhook.invalid/hook",
    "WEBHOOK_SECRET": "secret",
}


def test_config_parses_all_vars():
    cfg = Config.from_env(ENV)
    assert cfg.webhook_secret == "secret"


@pytest.mark.parametrize("name", sorted(ENV))
def test_config_missing_var_fails_fast(name):
    env = dict(ENV)
    del env[name]
    with pytest.raises(ConfigError, match=name):
        Config.from_env(env)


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
        "test": False,
    }
