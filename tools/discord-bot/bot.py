"""Viralinator 6000: Performative Mail suggestions bot (py-cord adapter)."""

from __future__ import annotations

import asyncio
import logging
import os
import sys
from datetime import UTC, datetime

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

log = logging.getLogger("viralinator")

BOT_NAME = "Viralinator 6000"
NICKNAME = "🔴 Viralinator 6000 (listening for suggestions)"
CONSENT_NOTICE = (
    "🔴 Viralinator 6000 is listening for suggestions. "
    "Say 'suggestion: …' or 'hey viralinator …'. "
    "/optout to exclude yourself. No audio is stored."
)
AUTOJOIN_RETRY_SECONDS = 30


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
            log.warning(
                "VOICE_TRANSCRIBE=1 requested but not implemented yet; ignoring"
            )
        if not self.config.autojoin_enabled:
            log.info("Auto-join off (AUTOJOIN_GUILD/AUTOJOIN_CHANNEL not both set)")
        elif self.autojoin_task is None or self.autojoin_task.done():
            self.autojoin_task = asyncio.create_task(self.autojoin())

    async def on_guild_join(self, guild: discord.Guild) -> None:
        log.info("Joined guild %r (%s)", guild.name, guild.id)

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

    async def join(self, channel: discord.VoiceChannel) -> None:
        guild = channel.guild
        vc = guild.voice_client
        if vc is not None and vc.channel.id == channel.id and vc.is_connected():
            log.info("Already in voice channel %r", channel.name)
        else:
            if vc is not None:
                await vc.disconnect(force=True)
            await channel.connect()
            await guild.change_voice_state(channel=channel, self_deaf=False)
            log.info(
                "Connected to voice channel %r in guild %r (self_deaf=False)",
                channel.name,
                guild.name,
            )
        await self.set_nickname(guild)
        try:
            await channel.send(CONSENT_NOTICE)
            log.info("Consent notice posted in %r text chat", channel.name)
        except discord.HTTPException as exc:
            log.warning("Could not post consent notice in %r: %s", channel.name, exc)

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
        assert self.poster is not None
        return await self.poster.send(build_payload(suggestion, datetime.now(UTC)))

    async def close(self) -> None:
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
