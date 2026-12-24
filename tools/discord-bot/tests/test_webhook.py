import aiohttp
import pytest

from suggest_core import WebhookPoster

URL = "https://webhook.invalid/hook"
SECRET = "s3cret"
PAYLOAD = {"text": "hi", "test": False}


class FakeResponse:
    def __init__(self, status):
        self.status = status

    async def __aenter__(self):
        return self

    async def __aexit__(self, *exc):
        return None


class FakeSession:
    """Yields queued outcomes: an int status or an exception to raise."""

    def __init__(self, outcomes):
        self.outcomes = list(outcomes)
        self.calls = []

    def post(self, url, *, json, headers, timeout):
        self.calls.append({"url": url, "json": json, "headers": dict(headers)})
        outcome = self.outcomes.pop(0)
        if isinstance(outcome, BaseException):
            raise outcome
        return FakeResponse(outcome)


class FakeSleep:
    def __init__(self):
        self.delays = []

    async def __call__(self, delay):
        self.delays.append(delay)


async def run(outcomes):
    session, sleep = FakeSession(outcomes), FakeSleep()
    poster = WebhookPoster(session, URL, SECRET, sleep=sleep)
    ok = await poster.send(PAYLOAD)
    return ok, session, sleep


async def test_success_first_try():
    ok, session, sleep = await run([204])
    assert ok is True
    assert len(session.calls) == 1
    assert sleep.delays == []
    call = session.calls[0]
    assert call["url"] == URL
    assert call["json"] == PAYLOAD
    assert call["headers"] == {"Authorization": f"Bearer {SECRET}"}


async def test_retry_then_success_with_backoff():
    ok, session, sleep = await run([503, 429, 200])
    assert ok is True
    assert len(session.calls) == 3
    assert sleep.delays == [1.0, 2.0]


async def test_network_error_is_retried():
    ok, session, _ = await run([aiohttp.ClientConnectionError(), TimeoutError(), 200])
    assert ok is True
    assert len(session.calls) == 3


async def test_give_up_after_four_attempts():
    ok, session, sleep = await run([500, 502, 503, 504])
    assert ok is False
    assert len(session.calls) == 4
    assert sleep.delays == [1.0, 2.0, 4.0]


@pytest.mark.parametrize("status", [400, 401, 403, 404, 422])
async def test_no_retry_on_other_4xx(status):
    ok, session, sleep = await run([status])
    assert ok is False
    assert len(session.calls) == 1
    assert sleep.delays == []
