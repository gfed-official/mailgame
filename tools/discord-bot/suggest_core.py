"""Pure suggestion logic and webhook delivery, independent of discord.py."""

from __future__ import annotations

import asyncio
import logging
import time
from collections import defaultdict, deque
from collections.abc import Awaitable, Callable, Mapping
from dataclasses import dataclass
from datetime import UTC, datetime
from typing import Any

import aiohttp

log = logging.getLogger("mailgame-discord")

MIN_LENGTH = 10
RATE_LIMIT = 5
RATE_WINDOW_SECONDS = 3600.0
RETRY_DELAYS = (1.0, 2.0, 4.0)  # 4 attempts total
REQUEST_TIMEOUT_SECONDS = 10.0
REQUIRED_ENV = (
    "DISCORD_TOKEN",
    "WEBHOOK_URL",
    "WEBHOOK_SECRET",
)


class ConfigError(Exception):
    pass


@dataclass(frozen=True)
class Config:
    discord_token: str
    webhook_url: str
    webhook_secret: str

    @classmethod
    def from_env(cls, env: Mapping[str, str]) -> Config:
        missing = [name for name in REQUIRED_ENV if not env.get(name, "").strip()]
        if missing:
            raise ConfigError(
                "Missing required environment variables: " + ", ".join(missing)
            )
        return cls(
            discord_token=env["DISCORD_TOKEN"].strip(),
            webhook_url=env["WEBHOOK_URL"].strip(),
            webhook_secret=env["WEBHOOK_SECRET"].strip(),
        )


@dataclass(frozen=True)
class Suggestion:
    author: str
    author_id: int
    text: str
    link: str
    channel: str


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
