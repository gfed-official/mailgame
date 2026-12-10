# Discord suggestions bot

A small Discord bot that forwards suggestions for Performative Mail to a webhook.

> **On hold:** Mail Lead paused the channel-listening part on Dec 10, 2026 because
> Evan wants the bot to listen in a voice channel instead of reading text. A revised
> spec is coming. This commit contains only the parts that carry over: the
> `/suggest` slash command, the webhook payload builder and sender with retry, the
> rate limiter, env config and tests.

- `/suggest <text>` works anywhere, including DMs, and replies privately (ephemeral)
  with "sent" or "failed". Text shorter than 10 characters is rejected.
- Each user can send 5 suggestions per hour (sliding window).
- For each accepted suggestion the bot POSTs this JSON to `WEBHOOK_URL`:

  ```json
  {"author": "...", "author_id": "...", "text": "...", "link": "...", "channel": "...",
   "time": "2026-12-10T16:30:00Z", "test": false}
  ```

  The request carries `Authorization: Bearer $WEBHOOK_SECRET`. `time` is ISO-8601 UTC.
  `link` is the channel link.
- The POST is retried up to 4 times with backoff (1 s, 2 s, 4 s) on network errors,
  timeouts, HTTP 429 and 5xx. Other 4xx responses are not retried. If delivery fails,
  the bot logs the failure and tells the user in the ephemeral reply.

## Configuration

All config comes from environment variables. The bot exits at startup and names any
that are missing.

| Variable | Meaning |
| --- | --- |
| `DISCORD_TOKEN` | Bot token from the Discord developer portal |
| `WEBHOOK_URL` | URL that receives suggestion JSON |
| `WEBHOOK_SECRET` | Sent as `Authorization: Bearer <secret>` |

## Discord developer portal steps (Evan)

1. Open <https://discord.com/developers/applications>, click **New Application**, name it
   (for example "Performative Mail Suggestions"), and create it. Copy the
   **Application ID** (this is `CLIENT_ID` below).
2. Go to **Bot**, click **Reset Token**, and copy the token into `DISCORD_TOKEN`.
3. Under **OAuth2 → URL Generator**, select the scopes **bot** and
   **applications.commands**. Under **Bot Permissions** select
   **Use Application Commands** (the only permission `/suggest` needs). Its permissions
   integer is **2147483648**, so the invite URL is:

   ```
   https://discord.com/oauth2/authorize?client_id=CLIENT_ID&scope=bot%20applications.commands&permissions=2147483648
   ```

   Open it and add the bot to the server.

The bot requests only the guilds intent. No privileged intents are needed.

## Local run

```bash
cd tools/discord-bot
python3.12 -m venv .venv
.venv/bin/pip install -r requirements.txt
set -a; source .env; set +a   # your local copy of .env.example, gitignored
.venv/bin/python bot.py
```

## Tests

```bash
.venv/bin/pip install -r requirements-dev.txt
.venv/bin/python -m pytest -q
.venv/bin/ruff check .
```

The tests mock the network completely. Nothing is sent to Discord or the webhook.

## Deploy (Debian VM, e.g. GCP e2-micro, us-west1)

From a checkout on the VM, as root:

```bash
cd tools/discord-bot
sudo deploy/setup.sh
sudo nano /etc/mailgame-discord.env   # fill in the three values
sudo systemctl restart mailgame-discord
journalctl -u mailgame-discord -f
```

`deploy/setup.sh` is idempotent. It:

- installs `python3` and `python3-venv`;
- creates the system user `mailgame-discord`;
- copies the code to `/opt/mailgame-discord` and builds `/opt/mailgame-discord/.venv`;
- creates `/etc/mailgame-discord.env` from `.env.example` with mode 600, root-owned,
  if it doesn't exist, and never overwrites an existing file;
- installs and enables `deploy/mailgame-discord.service`, and starts it only once the
  env file has no empty values.

The unit runs as the non-root user with `Restart=on-failure` and basic systemd
hardening. Debian 12 ships Python 3.11. The code uses only features from 3.11 and
earlier, and is tested on 3.12.
