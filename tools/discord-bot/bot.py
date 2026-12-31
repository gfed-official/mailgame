"""Viralinator 6000: Performative Mail suggestions bot (py-cord adapter)."""

from __future__ import annotations

import asyncio
import logging
import os
import sys
import time
from collections.abc import Callable
from datetime import UTC, datetime
from typing import Any

import aiohttp
import discord

from suggest_core import (
    Config,
    ConfigError,
    OptOutStore,
    SlidingWindowRateLimiter,
    Suggestion,
    WebhookPoster,
    build_payload,
    find_by_name_or_id,
    long_enough,
)
from voice_core import (
    GeminiClient,
    Utterance,
    UtteranceSegmenter,
    VoicePipeline,
)

log = logging.getLogger("viralinator")

BOT_NAME = "Viralinator 6000"
NICKNAME = "🔴 Viralinator 6000 (listening for suggestions)"
CONSENT_NOTICE = (
    "🔴 Viralinator 6000 is listening for suggestions. "
    "Say 'suggestion: …' or 'hey viralinator …'. "
    "/optout to exclude yourself. No audio is stored."
)
AUTOJOIN_RETRY_SECONDS = 30
DAVE_READY_TIMEOUT = 15.0
DAVE_POLL_INTERVAL = 0.25
TICK_INTERVAL_SECONDS = 0.2
WATCHDOG_INTERVAL_SECONDS = 5.0
STALL_SECONDS = 60.0
MAX_STALL_SECONDS = 900.0  # stall backoff cap: avoids reconnect churn
PIPELINE_CONCURRENCY = 2


def is_dave_ready(vc: Any) -> bool:
    conn = getattr(vc, "_connection", None)
    if conn is None:
        return False
    if getattr(conn, "dave_protocol_version", 0) == 0:
        return True
    session = getattr(conn, "dave_session", None)
    return session is not None and bool(getattr(session, "ready", False))


def has_human(channel: Any) -> bool:
    return any(not getattr(m, "bot", False) for m in getattr(channel, "members", ()))


def has_unmuted_human(channel: Any) -> bool:
    for member in getattr(channel, "members", ()):
        if getattr(member, "bot", False):
            continue
        voice = getattr(member, "voice", None)
        if voice is None or (
            not getattr(voice, "self_mute", False) and not getattr(voice, "mute", False)
        ):
            return True
    return False


class VoiceSink(discord.sinks.Sink):
    """In-memory sink feeding decoded PCM into UtteranceSegmenter from py-cord's router thread."""

    def __init__(
        self,
        segmenter: UtteranceSegmenter,
        clock: Callable[[], float] = time.monotonic,
    ) -> None:
        super().__init__()
        self.segmenter = segmenter
        self._clock = clock
        self.last_packet_at = clock()

    def write(
        self,
        data: Any,
        user: discord.User | discord.Member | None,
    ) -> None:
        now = self._clock()
        self.last_packet_at = now
        if user is not None and getattr(user, "bot", False):
            return
        pcm = data.pcm if hasattr(data, "pcm") else data
        ssrc = data.packet.ssrc if hasattr(data, "packet") else 0
        uid = user.id if user is not None else None
        self.segmenter.feed(ssrc, uid, pcm, now)

    def cleanup(self) -> None:
        self.finished = True


class Viralinator(discord.Bot):
    def __init__(self, config: Config) -> None:
        intents = discord.Intents.none()
        intents.guilds = True
        intents.voice_states = True
        super().__init__(intents=intents)
        self.config = config
        self.limiter = SlidingWindowRateLimiter()
        self.optout = OptOutStore(config.state_dir / "optout.json")
        self.session: aiohttp.ClientSession | None = None
        self.poster: WebhookPoster | None = None
        self.autojoin_task: asyncio.Task | None = None
        self.gemini: GeminiClient | None = None
        self.segmenter: UtteranceSegmenter | None = None
        self.pipeline: VoicePipeline | None = None
        if config.voice_transcribe:
            assert config.gemini_key is not None
            self.gemini = GeminiClient(
                config.gemini_key, config.transcribe_model, config.text_model
            )
            self.segmenter = UtteranceSegmenter(
                config.silence_seconds,
                config.max_utterance_seconds,
                is_ignored=self.optout.__contains__,
            )
            self.pipeline = VoicePipeline(self.gemini, self.limiter, self.forward)
        self._sink: VoiceSink | None = None
        self._voice_channel: discord.VoiceChannel | None = None
        self._voice_guild_id: int | None = None
        self._tick_task: asyncio.Task | None = None
        self._watchdog_task: asyncio.Task | None = None
        self._voice_tasks: set[asyncio.Task] = set()
        self._pipeline_sem = asyncio.Semaphore(PIPELINE_CONCURRENCY)
        self._unmuted_since: float | None = None
        self._stall_after = STALL_SECONDS

    async def on_ready(self) -> None:
        log.info("%s logged in as user id %s", BOT_NAME, self.user.id)
        log.info("Guilds: %s", [(g.name, g.id) for g in self.guilds])
        if self.config.webhook_configured and self.poster is None:
            self.session = aiohttp.ClientSession()
            self.poster = WebhookPoster(
                self.session, self.config.webhook_url, self.config.webhook_secret
            )
        if self.config.webhook_configured:
            log.info("Webhook configured: /suggest logging on")
        else:
            log.warning("WEBHOOK_URL/WEBHOOK_SECRET not set: /suggest logging disabled")
        if self.config.voice_transcribe:
            log.info(
                "Voice transcription on (transcribe=%s, text=%s)",
                self.config.transcribe_model,
                self.config.text_model,
            )
        if not self.config.autojoin_enabled:
            log.info("Auto-join off (AUTOJOIN_GUILD/AUTOJOIN_CHANNEL not both set)")
        elif self.autojoin_task is None or self.autojoin_task.done():
            self.autojoin_task = asyncio.create_task(self.autojoin())

    async def on_guild_join(self, guild: discord.Guild) -> None:
        log.info("Joined guild %r (%s)", guild.name, guild.id)

    async def on_voice_state_update(
        self,
        member: discord.Member,
        before: discord.VoiceState,
        after: discord.VoiceState,
    ) -> None:
        guild = member.guild
        vc = guild.voice_client
        if vc is not None and vc.is_connected() and vc.channel is not None:
            left_bot_channel = (
                before.channel is not None
                and before.channel.id == vc.channel.id
                and (after.channel is None or after.channel.id != vc.channel.id)
            )
            is_self = self.user is not None and member.id == self.user.id
            if left_bot_channel and not is_self and not has_human(vc.channel):
                log.info(
                    "No non-bot members left in %r; leaving voice channel",
                    vc.channel.name,
                )
                if self.autojoin_task is not None:
                    self.autojoin_task.cancel()
                self.stop_voice(vc, clear_channel=True)
                await vc.disconnect(force=True)
                return

        if not self.config.autojoin_enabled or member.bot or after.channel is None:
            return
        if before.channel is not None and before.channel.id == after.channel.id:
            return
        if vc is not None and vc.is_connected():
            return
        if find_by_name_or_id([guild], self.config.autojoin_guild) is None:
            return
        if find_by_name_or_id([after.channel], self.config.autojoin_channel) is None:
            return
        log.info("Human joined configured channel %r; joining", after.channel.name)
        await self.join(after.channel)

    async def autojoin(self) -> None:
        cfg = self.config
        while True:
            guild = find_by_name_or_id(self.guilds, cfg.autojoin_guild)
            if guild is None:
                log.info(
                    "Guild %r not visible yet; retrying in %ss",
                    cfg.autojoin_guild,
                    AUTOJOIN_RETRY_SECONDS,
                )
            else:
                channel = find_by_name_or_id(guild.voice_channels, cfg.autojoin_channel)
                if channel is None:
                    log.warning(
                        "Voice channel %r not found in %r; retrying in %ss",
                        cfg.autojoin_channel,
                        guild.name,
                        AUTOJOIN_RETRY_SECONDS,
                    )
                else:
                    try:
                        await self.join(channel)
                        return
                    except Exception:
                        log.exception(
                            "Auto-join failed; retrying in %ss", AUTOJOIN_RETRY_SECONDS
                        )
            await asyncio.sleep(AUTOJOIN_RETRY_SECONDS)

    async def join(
        self, channel: discord.VoiceChannel, *, announce: bool = True
    ) -> None:
        guild = channel.guild
        vc = guild.voice_client
        if vc is not None and vc.channel.id == channel.id and vc.is_connected():
            log.info("Already in voice channel %r", channel.name)
        else:
            if vc is not None:
                self.stop_voice(vc, clear_channel=False)
                await vc.disconnect(force=True)
            vc = await channel.connect()
            await guild.change_voice_state(channel=channel, self_deaf=False)
            log.info(
                "Connected to voice channel %r in guild %r (self_deaf=False)",
                channel.name,
                guild.name,
            )
        await self.set_nickname(guild)
        if announce:
            try:
                await channel.send(CONSENT_NOTICE)
                log.info("Consent notice posted in %r text chat", channel.name)
            except discord.HTTPException as exc:
                log.warning(
                    "Could not post consent notice in %r: %s", channel.name, exc
                )
        if self.config.voice_transcribe:
            await self.start_voice(vc)

    async def start_voice(self, vc: Any) -> bool:
        if not self.config.voice_transcribe or vc is None:
            return False
        assert self.segmenter is not None
        self._voice_channel = vc.channel
        self._unmuted_since = None
        if vc.is_recording():
            self._ensure_voice_loops(vc.guild)
            return True
        deadline = time.monotonic() + DAVE_READY_TIMEOUT
        while vc.is_connected() and not is_dave_ready(vc):
            if time.monotonic() >= deadline:
                log.warning(
                    "DAVE not ready after %ss in %r; watchdog will retry",
                    DAVE_READY_TIMEOUT,
                    vc.channel.name,
                )
                self._ensure_voice_loops(vc.guild)
                return False
            await asyncio.sleep(DAVE_POLL_INTERVAL)
        if not vc.is_connected():
            return False
        self._sink = VoiceSink(self.segmenter)
        self._sync_ssrcs(vc)
        vc.start_recording(self._sink, self._on_recording_stop)
        self._ensure_voice_loops(vc.guild)
        log.info("Started voice recording in %r", vc.channel.name)
        return True

    def stop_voice(self, vc: Any = None, *, clear_channel: bool = True) -> None:
        if clear_channel:
            self._voice_channel = None
            self._voice_guild_id = None
            for task in (self._tick_task, self._watchdog_task):
                if task is not None and not task.done():
                    task.cancel()
            self._tick_task = None
            self._watchdog_task = None
        self._unmuted_since = None
        if vc is not None and vc.is_recording():
            try:
                vc.stop_recording()
            except discord.DiscordException as exc:
                log.warning("Error stopping voice recording: %s", exc)
        self._sink = None
        if self.segmenter is not None:
            self.segmenter.clear()

    def _on_recording_stop(self, _sink: discord.sinks.Sink) -> None:
        log.info("Voice recording stopped")

    def _sync_ssrcs(self, vc: Any) -> None:
        if self.segmenter is None:
            return
        ssrc_map = getattr(getattr(vc, "_connection", None), "ssrc_user_map", None)
        if not ssrc_map:
            return
        for ssrc, uid in list(ssrc_map.items()):
            self.segmenter.map_ssrc(ssrc, uid)

    def _ensure_voice_loops(self, guild: discord.Guild) -> None:
        if self._voice_guild_id is not None and self._voice_guild_id != guild.id:
            for task in (self._tick_task, self._watchdog_task):
                if task is not None and not task.done():
                    task.cancel()
            self._tick_task = None
            self._watchdog_task = None
        self._voice_guild_id = guild.id
        if self._tick_task is None or self._tick_task.done():
            self._tick_task = asyncio.create_task(self._tick_loop(guild))
        if self._watchdog_task is None or self._watchdog_task.done():
            self._watchdog_task = asyncio.create_task(self._watchdog_loop(guild))

    async def _tick_loop(self, guild: discord.Guild) -> None:
        while self._voice_channel is not None:
            await asyncio.sleep(TICK_INTERVAL_SECONDS)
            vc = guild.voice_client
            if vc is None or not vc.is_connected() or self.segmenter is None:
                continue
            self._sync_ssrcs(vc)
            channel = vc.channel
            link = f"https://discord.com/channels/{guild.id}/{channel.id}"
            for utterance in self.segmenter.tick(time.monotonic()):
                member = guild.get_member(utterance.user_id)
                if member is not None and member.bot:
                    continue
                author = (
                    member.display_name
                    if member is not None
                    else str(utterance.user_id)
                )
                task = asyncio.create_task(
                    self._process_utterance(utterance, author, link, channel.name)
                )
                self._voice_tasks.add(task)
                task.add_done_callback(self._voice_tasks.discard)

    async def _process_utterance(
        self,
        utterance: Utterance,
        author_name: str,
        link: str,
        channel_name: str,
    ) -> None:
        async with self._pipeline_sem:
            try:
                assert self.pipeline is not None
                await self.pipeline.process(utterance, author_name, link, channel_name)
            except Exception:
                log.exception("Voice pipeline error for user %s", utterance.user_id)

    async def _watchdog_loop(self, guild: discord.Guild) -> None:
        while self._voice_channel is not None:
            await asyncio.sleep(WATCHDOG_INTERVAL_SECONDS)
            try:
                await self._watchdog_check(guild)
            except asyncio.CancelledError:
                raise
            except Exception:
                log.exception("Voice watchdog error")

    async def _watchdog_check(self, guild: discord.Guild) -> None:
        channel = self._voice_channel
        if channel is None:
            return
        vc = guild.voice_client
        if vc is None or not vc.is_connected():
            log.warning("Voice disconnected in %r; rejoining", channel.name)
            await self.join(channel, announce=False)
            return
        if not is_dave_ready(vc):
            log.warning("DAVE not ready in %r; restarting voice", channel.name)
            self.stop_voice(vc, clear_channel=False)
            await self.start_voice(vc)
            return
        if not vc.is_recording():
            log.warning("Voice not recording in %r; restarting", channel.name)
            await self.start_voice(vc)
            return
        now = time.monotonic()
        active_channel = vc.channel or channel
        if not has_unmuted_human(active_channel):
            self._unmuted_since = None
            return
        if self._unmuted_since is None:
            self._unmuted_since = now
        last = self._sink.last_packet_at if self._sink is not None else now
        if now - last < WATCHDOG_INTERVAL_SECONDS:
            self._stall_after = STALL_SECONDS
        if now - max(last, self._unmuted_since) >= self._stall_after:
            log.warning(
                "Voice stall in %r (no packets for %ss); reconnecting",
                active_channel.name,
                int(self._stall_after),
            )
            self._stall_after = min(self._stall_after * 2, MAX_STALL_SECONDS)
            self.stop_voice(vc, clear_channel=False)
            await vc.disconnect(force=True)
            await self.join(active_channel, announce=False)

    async def set_nickname(self, guild: discord.Guild) -> None:
        if guild.me.nick == NICKNAME:
            return
        if not guild.me.guild_permissions.change_nickname:
            log.warning(
                "No Change Nickname permission in %r; skipping nickname", guild.name
            )
            return
        try:
            await guild.me.edit(nick=NICKNAME)
            log.info("Nickname set to %r", NICKNAME)
        except discord.Forbidden:
            log.warning(
                "No Change Nickname permission in %r; keeping current name", guild.name
            )
        except discord.HTTPException as exc:
            log.warning("Could not set nickname in %r: %s", guild.name, exc)

    async def forward(self, suggestion: Suggestion) -> bool:
        if self.poster is None:
            log.warning("Webhook not configured; dropping suggestion")
            return False
        return await self.poster.send(build_payload(suggestion, datetime.now(UTC)))

    async def close(self) -> None:
        if self.autojoin_task is not None:
            self.autojoin_task.cancel()
        self.stop_voice(None, clear_channel=True)
        for vc in list(self.voice_clients):
            self.stop_voice(vc, clear_channel=False)
        for task in list(self._voice_tasks):
            task.cancel()
        if self.session is not None:
            await self.session.close()
        await super().close()


def register_commands(bot: Viralinator) -> None:
    @bot.slash_command(
        name="suggest", description="Send a suggestion for Performative Mail"
    )
    @discord.option("text", str, description="Your suggestion")
    async def suggest(ctx: discord.ApplicationContext, text: str) -> None:
        text = text.strip()
        if not long_enough(text):
            await ctx.respond(
                "Suggestion is too short (minimum 10 characters).", ephemeral=True
            )
            return
        if not bot.config.webhook_configured:
            await ctx.respond(
                "Suggestion logging isn't configured yet, sorry.", ephemeral=True
            )
            return
        if not bot.limiter.allow(ctx.author.id):
            await ctx.respond(
                "You've sent 5 suggestions in the last hour. Try again later.",
                ephemeral=True,
            )
            return
        await ctx.defer(ephemeral=True)
        link = f"https://discord.com/channels/{ctx.guild_id or '@me'}/{ctx.channel_id}"
        ok = await bot.forward(
            Suggestion(
                author=ctx.author.display_name,
                author_id=ctx.author.id,
                text=text,
                link=link,
                channel=getattr(ctx.channel, "name", "direct-message"),
                source="slash",
            )
        )
        await ctx.followup.send(
            "Thanks, your suggestion was sent."
            if ok
            else "Sorry, sending failed. Try again later.",
            ephemeral=True,
        )

    @bot.slash_command(
        name="listen", description=f"{BOT_NAME} joins your voice channel"
    )
    async def listen(ctx: discord.ApplicationContext) -> None:
        voice = getattr(ctx.author, "voice", None)
        if ctx.guild is None or voice is None or voice.channel is None:
            await ctx.respond("Join a voice channel first.", ephemeral=True)
            return
        await ctx.defer(ephemeral=True)
        await bot.join(voice.channel)
        await ctx.followup.send(f"Joined {voice.channel.name}.", ephemeral=True)

    @bot.slash_command(name="stop", description=f"{BOT_NAME} leaves the voice channel")
    async def stop(ctx: discord.ApplicationContext) -> None:
        vc = ctx.guild.voice_client if ctx.guild else None
        if vc is None:
            await ctx.respond("I'm not in a voice channel.", ephemeral=True)
            return
        if bot.autojoin_task is not None:
            bot.autojoin_task.cancel()
        bot.stop_voice(vc, clear_channel=True)
        await vc.disconnect(force=True)
        log.info("Left voice channel via /stop")
        await ctx.respond("Left the voice channel.", ephemeral=True)

    @bot.slash_command(name="optout", description=f"{BOT_NAME} ignores your voice")
    async def optout(ctx: discord.ApplicationContext) -> None:
        bot.optout.opt_out(ctx.author.id)
        await ctx.respond(
            "You're opted out. Your voice will be ignored.", ephemeral=True
        )

    @bot.slash_command(
        name="optin", description=f"{BOT_NAME} may hear your suggestions again"
    )
    async def optin(ctx: discord.ApplicationContext) -> None:
        bot.optout.opt_in(ctx.author.id)
        await ctx.respond("You're opted back in.", ephemeral=True)


def main() -> int:
    logging.basicConfig(
        level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s: %(message)s"
    )
    try:
        config = Config.from_env(os.environ)
    except ConfigError as exc:
        print(f"Configuration error: {exc}", file=sys.stderr)
        return 2
    bot = Viralinator(config)
    register_commands(bot)
    bot.run(config.discord_token)
    return 0


if __name__ == "__main__":
    sys.exit(main())
