"""Pure suggestion logic and webhook delivery, independent of discord.py."""

from __future__ import annotations

import asyncio
import difflib
import json
import logging
import math
import os
import re
import tempfile
import time
from collections import defaultdict, deque
from collections.abc import Awaitable, Callable, Mapping
from dataclasses import dataclass, field
from datetime import UTC, datetime
from pathlib import Path
from typing import Any

import aiohttp

log = logging.getLogger("viralinator")

MIN_LENGTH = 10
RATE_LIMIT = 5
RATE_WINDOW_SECONDS = 3600.0
RETRY_DELAYS = (1.0, 2.0, 4.0)  # 4 attempts total
REQUEST_TIMEOUT_SECONDS = 10.0
DEFAULT_TOKEN_FILE = "~/.config/mailgame-discord/token"
DEFAULT_BOT_ENV_FILE = "~/.config/mailgame-discord/bot.env"
DEFAULT_STATE_DIR = "~/.local/state/mailgame-discord"
DEFAULT_GEMINI_KEY_FILE = "~/.config/mailgame-discord/gemini_key"
DEFAULT_TRANSCRIBE_MODEL = "gemini-3.5-transcribe"
DEFAULT_TEXT_MODEL = "gemini-3.5-flash-lite"
DEFAULT_SILENCE_SECONDS = 0.8
DEFAULT_MAX_UTTERANCE_SECONDS = 30.0
TRIGGERS = (("suggestion",), ("hey", "viralinator"))
FILLERS = frozenset({"um", "uh", "er", "erm", "okay", "ok", "so", "oh"})
TRIGGER_RATIO = 0.85


class ConfigError(Exception):
    pass


def load_gemini_key(path: Path) -> str:
    """Read and strip the Gemini API key file; fail fast without exposing its value."""
    if not path.is_file():
        raise ConfigError(f"Gemini key file is missing: {path}")
    key = path.read_text().strip()
    if not key:
        raise ConfigError(f"Gemini key file is empty: {path}")
    return key


def _parse_positive_float(env: Mapping[str, str], name: str, default: float) -> float:
    raw = env.get(name, "").strip()
    if not raw:
        return default
    try:
        value = float(raw)
    except ValueError as exc:
        raise ConfigError(f"{name} must be a number > 0, got {raw!r}") from exc
    if not math.isfinite(value) or value <= 0:
        raise ConfigError(f"{name} must be > 0, got {raw!r}")
    return value


@dataclass(frozen=True)
class Config:
    discord_token: str = field(repr=False)
    webhook_url: str | None = field(repr=False)
    webhook_secret: str | None = field(repr=False)
    state_dir: Path
    autojoin_guild: str | None
    autojoin_channel: str | None
    voice_transcribe: bool
    gemini_key_file: Path = field(
        default_factory=lambda: Path(DEFAULT_GEMINI_KEY_FILE).expanduser()
    )
    gemini_key: str | None = field(default=None, repr=False)
    transcribe_model: str = DEFAULT_TRANSCRIBE_MODEL
    text_model: str = DEFAULT_TEXT_MODEL
    silence_seconds: float = DEFAULT_SILENCE_SECONDS
    max_utterance_seconds: float = DEFAULT_MAX_UTTERANCE_SECONDS

    @property
    def autojoin_enabled(self) -> bool:
        return bool(self.autojoin_guild and self.autojoin_channel)

    @property
    def webhook_configured(self) -> bool:
        return bool(self.webhook_url and self.webhook_secret)

    @classmethod
    def from_env(cls, env: Mapping[str, str]) -> Config:
        """Process env wins over BOT_ENV_FILE (default ~/.config/mailgame-discord/bot.env)."""
        env_file = Path(env.get("BOT_ENV_FILE") or DEFAULT_BOT_ENV_FILE).expanduser()
        file_vals = parse_env_file(env_file.read_text()) if env_file.is_file() else {}
        env = {**file_vals, **{k: v for k, v in env.items() if v.strip()}}
        token_file = Path(
            env.get("DISCORD_TOKEN_FILE") or DEFAULT_TOKEN_FILE
        ).expanduser()
        token = token_file.read_text().strip() if token_file.is_file() else ""
        token = token or env.get("DISCORD_TOKEN", "").strip()
        if not token:
            raise ConfigError(
                f"No Discord token: {token_file} is missing or empty and DISCORD_TOKEN is unset"
            )
        url = env.get("WEBHOOK_URL", "").strip() or None
        secret = env.get("WEBHOOK_SECRET", "").strip() or None
        if bool(url) != bool(secret):
            raise ConfigError("Set both WEBHOOK_URL and WEBHOOK_SECRET, or neither")
        voice_transcribe = env.get("VOICE_TRANSCRIBE", "0").strip() == "1"
        gemini_key_file = Path(
            env.get("GEMINI_KEY_FILE") or DEFAULT_GEMINI_KEY_FILE
        ).expanduser()
        gemini_key = load_gemini_key(gemini_key_file) if voice_transcribe else None
        return cls(
            discord_token=token,
            webhook_url=url,
            webhook_secret=secret,
            state_dir=Path(env.get("STATE_DIR") or DEFAULT_STATE_DIR).expanduser(),
            autojoin_guild=env.get("AUTOJOIN_GUILD", "").strip() or None,
            autojoin_channel=env.get("AUTOJOIN_CHANNEL", "").strip() or None,
            voice_transcribe=voice_transcribe,
            gemini_key_file=gemini_key_file,
            gemini_key=gemini_key,
            transcribe_model=env.get("GEMINI_TRANSCRIBE_MODEL", "").strip()
            or DEFAULT_TRANSCRIBE_MODEL,
            text_model=env.get("GEMINI_TEXT_MODEL", "").strip() or DEFAULT_TEXT_MODEL,
            silence_seconds=_parse_positive_float(
                env, "SILENCE_SECONDS", DEFAULT_SILENCE_SECONDS
            ),
            max_utterance_seconds=_parse_positive_float(
                env, "MAX_UTTERANCE_SECONDS", DEFAULT_MAX_UTTERANCE_SECONDS
            ),
        )


def parse_env_file(text: str) -> dict[str, str]:
    """KEY=VALUE lines; blank lines, comments and optional `export ` are ignored."""
    values = {}
    for raw in text.splitlines():
        line = raw.strip().removeprefix("export ").strip()
        if not line or line.startswith("#") or "=" not in line:
            continue
        key, value = line.split("=", 1)
        value = value.strip()
        if len(value) >= 2 and value[0] == value[-1] and value[0] in "\"'":
            value = value[1:-1]
        values[key.strip()] = value
    return values


def find_by_name_or_id(items, wanted: str):
    """First item whose numeric .id equals `wanted`, or whose .name matches it
    case-insensitively."""
    wanted = wanted.strip()
    if wanted.isdigit():
        found = next((i for i in items if i.id == int(wanted)), None)
        if found is not None:
            return found
    key = wanted.casefold()
    return next((i for i in items if i.name.strip().casefold() == key), None)


class OptOutStore:
    """Persisted set of Discord user IDs whose audio is ignored."""

    def __init__(self, path: Path) -> None:
        self.path = path
        self._ids: set[int] = (
            set(json.loads(path.read_text())) if path.is_file() else set()
        )

    def __contains__(self, user_id: int) -> bool:
        return user_id in self._ids

    def opt_out(self, user_id: int) -> None:
        self._ids.add(user_id)
        self._save()

    def opt_in(self, user_id: int) -> None:
        self._ids.discard(user_id)
        self._save()

    def _save(self) -> None:
        self.path.parent.mkdir(parents=True, exist_ok=True)
        fd, tmp = tempfile.mkstemp(dir=self.path.parent, prefix=".optout-")
        with os.fdopen(fd, "w") as f:
            json.dump(sorted(self._ids), f)
        os.replace(tmp, self.path)


def _close(a: str, b: str, ratio: float = TRIGGER_RATIO) -> bool:
    return difflib.SequenceMatcher(None, a, b).ratio() >= ratio


def match_trigger(transcript: str) -> str | None:
    """Text after a leading wake phrase ("suggestion", "hey viralinator"), else None."""
    tokens = re.findall(r"[a-z0-9']+", transcript.lower())
    words = re.findall(r"\S+", transcript)
    if len(tokens) != len(words):
        words = tokens
    skip = 0
    while skip < len(tokens) and tokens[skip] in FILLERS:
        skip += 1
    rest = tokens[skip:]
    for trigger in TRIGGERS:
        n = len(trigger)
        if len(rest) >= n and all(
            _close(w, t) for w, t in zip(rest, trigger, strict=False)
        ):
            return _tail(words, skip + n)
        joined = "".join(trigger)
        if n > 1 and rest and _close(rest[0], joined, 0.9):
            return _tail(words, skip + 1)
        if (
            n > 1
            and len(rest) >= n + 1
            and _close("".join(rest[1:3]), trigger[1])
            and _close(rest[0], trigger[0])
        ):
            return _tail(words, skip + 3)
    return None


def _tail(words: list[str], n: int) -> str:
    return " ".join(words[n:]).strip(" :,-.;")


@dataclass(frozen=True)
class Suggestion:
    author: str
    author_id: int
    text: str
    link: str
    channel: str
    source: str = "slash"


def long_enough(text: str) -> bool:
    return len(text.strip()) >= MIN_LENGTH


class SlidingWindowRateLimiter:
    """Allows `limit` events per key in any `window` seconds."""

    def __init__(
        self,
        limit: int = RATE_LIMIT,
        window: float = RATE_WINDOW_SECONDS,
        clock: Callable[[], float] | None = None,
    ) -> None:
        self.limit = limit
        self.window = window
        self.clock = clock or time.monotonic
        self._events: dict[int, deque[float]] = defaultdict(deque)

    def allow(self, key: int) -> bool:
        now = self.clock()
        events = self._events[key]
        while events and now - events[0] >= self.window:
            events.popleft()
        if len(events) >= self.limit:
            return False
        events.append(now)
        return True


def iso_utc(when: datetime) -> str:
    return when.astimezone(UTC).isoformat(timespec="seconds").replace("+00:00", "Z")


def build_payload(s: Suggestion, when: datetime) -> dict[str, Any]:
    return {
        "author": s.author,
        "author_id": str(s.author_id),
        "text": s.text,
        "link": s.link,
        "channel": s.channel,
        "time": iso_utc(when),
        "source": s.source,
        "test": False,
    }


def is_retryable_status(status: int) -> bool:
    return status == 429 or status >= 500


class WebhookPoster:
    def __init__(
        self,
        session: Any,
        url: str,
        secret: str,
        sleep: Callable[[float], Awaitable[None]] = asyncio.sleep,
        delays: tuple[float, ...] = RETRY_DELAYS,
    ) -> None:
        self.session = session
        self.url = url
        self.secret = secret
        self.sleep = sleep
        self.delays = delays

    async def send(self, payload: Mapping[str, Any]) -> bool:
        headers = {"Authorization": f"Bearer {self.secret}"}
        attempts = len(self.delays) + 1
        for attempt in range(1, attempts + 1):
            retryable = True
            try:
                async with self.session.post(
                    self.url,
                    json=dict(payload),
                    headers=headers,
                    timeout=aiohttp.ClientTimeout(total=REQUEST_TIMEOUT_SECONDS),
                ) as response:
                    status = response.status
                if 200 <= status < 300:
                    return True
                retryable = is_retryable_status(status)
                reason = f"HTTP {status}"
            except (TimeoutError, aiohttp.ClientError, OSError) as exc:
                reason = type(exc).__name__
            log.warning("webhook attempt %d/%d failed: %s", attempt, attempts, reason)
            if not retryable or attempt == attempts:
                break
            await self.sleep(self.delays[attempt - 1])
        log.error("webhook delivery gave up after %d attempt(s): %s", attempt, reason)
        return False
