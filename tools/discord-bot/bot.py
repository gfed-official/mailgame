"""Discord adapter for the Performative Mail suggestions bot."""

from __future__ import annotations

import logging
import os
import sys
from datetime import UTC, datetime

import aiohttp
import discord
from discord import app_commands

from suggest_core import (
    Config,
    ConfigError,
    SlidingWindowRateLimiter,
    Suggestion,
    WebhookPoster,
    build_payload,
    long_enough,
)


class SuggestBot(discord.Client):
    def __init__(self, config: Config) -> None:
        intents = discord.Intents.none()
        intents.guilds = True
        super().__init__(intents=intents)
        self.config = config
        self.tree = app_commands.CommandTree(self)
        self.limiter = SlidingWindowRateLimiter()
        self.session: aiohttp.ClientSession | None = None
        self.poster: WebhookPoster | None = None

    async def setup_hook(self) -> None:
        self.session = aiohttp.ClientSession()
        self.poster = WebhookPoster(
            self.session, self.config.webhook_url, self.config.webhook_secret
        )
        self.tree.add_command(suggest_command(self))
        await self.tree.sync()

    async def close(self) -> None:
        if self.session is not None:
            await self.session.close()
        await super().close()

    async def forward(self, suggestion: Suggestion) -> bool:
        assert self.poster is not None
        payload = build_payload(suggestion, datetime.now(UTC))
        return await self.poster.send(payload)


def suggest_command(bot: SuggestBot) -> app_commands.Command:
    @app_commands.command(
        name="suggest", description="Send a suggestion for Performative Mail"
    )
    @app_commands.describe(text="Your suggestion")
    async def suggest(interaction: discord.Interaction, text: str) -> None:
        text = text.strip()
        if not long_enough(text):
            await interaction.response.send_message(
                "Suggestion is too short (minimum 10 characters).", ephemeral=True
            )
            return
        if not bot.limiter.allow(interaction.user.id):
            await interaction.response.send_message(
                "You've sent 5 suggestions in the last hour. Try again later.",
                ephemeral=True,
            )
            return
        await interaction.response.defer(ephemeral=True)
        channel = interaction.channel
        link = f"https://discord.com/channels/{interaction.guild_id or '@me'}/{interaction.channel_id}"
        ok = await bot.forward(
            Suggestion(
                author=interaction.user.display_name,
                author_id=interaction.user.id,
                text=text,
                link=link,
                channel=getattr(channel, "name", "direct-message"),
            )
        )
        await interaction.followup.send(
            "Thanks, your suggestion was sent."
            if ok
            else "Sorry, sending failed. Try again later.",
            ephemeral=True,
        )

    return suggest


def main() -> int:
    logging.basicConfig(
        level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s: %(message)s"
    )
    try:
        config = Config.from_env(os.environ)
    except ConfigError as exc:
        print(f"Configuration error: {exc}", file=sys.stderr)
        return 2
    SuggestBot(config).run(config.discord_token, log_handler=None)
    return 0


if __name__ == "__main__":
    sys.exit(main())
