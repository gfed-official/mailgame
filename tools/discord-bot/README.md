# Viralinator 6000

A Discord bot that collects suggestions for Performative Mail and forwards them to a
webhook. It runs on py-cord.

## Status

| Feature | State |
| --- | --- |
| Auto-join the `AUTOJOIN_CHANNEL` voice channel in `AUTOJOIN_GUILD` on startup | live, off unless both are set |
| Guild nickname `🔴 Viralinator 6000 (listening for suggestions)` | live when the bot has Change Nickname; otherwise skipped with a warning |
| Consent notice in the voice channel's text chat | live |
| `/suggest`, `/listen`, `/stop`, `/optout`, `/optin` | live |
| Voice transcription (Gemini) and spoken suggestions | work in progress, off (`VOICE_TRANSCRIBE=0`) |

The current build receives no audio at all: it attaches no audio sink and makes no
Gemini calls.

## Behaviour

- Auto-join is off unless both `AUTOJOIN_GUILD` and `AUTOJOIN_CHANNEL` are set. When
  they are, the bot finds the guild and its voice channel by numeric ID or by name,
  case-insensitively (e.g. `Swift Soundboard` matches `SWIFT SOUNDBOARD`). It retries
  every 30 s until the guild and channel are visible, then joins with
  `self_deaf=False`, sets its guild nickname, and posts this notice in the voice
  channel's text chat:

  > 🔴 Viralinator 6000 is listening for suggestions. Say 'suggestion: …' or
  > 'hey viralinator …'. /optout to exclude yourself. No audio is stored.

- The bot always logs the guilds it can see (name and ID) on ready.
- `/listen` joins the caller's voice channel. `/stop` leaves.
- `/optout` and `/optin` add or remove you from a persisted ignore list
  (`$STATE_DIR/optout.json`, written atomically). Voice from users on the list will be
  dropped before any processing.
- `/suggest <text>` (10+ characters) sends a suggestion and replies privately with
  "sent" or "failed". If the webhook isn't configured, it replies that logging isn't
  configured.
- Each user can send 5 suggestions per hour (sliding window).
- The webhook gets this JSON with `Authorization: Bearer $WEBHOOK_SECRET`:

  ```json
  {"author": "...", "author_id": "...", "text": "...", "link": "...", "channel": "...",
   "time": "2026-12-10T16:30:00Z", "source": "slash", "test": false}
  ```

  `source` is `slash` for `/suggest` and will be `voice` for spoken suggestions.
  Delivery is retried up to 4 times (1 s, 2 s, 4 s backoff) on network errors, 429 and
  5xx, and not retried on other 4xx.
- Wake phrases for voice: "suggestion" and "hey viralinator" at the start of an
  utterance, matched fuzzily (`match_trigger` in `suggest_core.py`). Speech that doesn't
  start with one will be dropped immediately. Audio is never written to disk or logs;
  only the suggestion text and its author are kept.

## Configuration

| Setting | Default | Meaning |
| --- | --- | --- |
| `DISCORD_TOKEN_FILE` | `~/.config/mailgame-discord/token` | File holding the bot token (mode 600). `DISCORD_TOKEN` env is a fallback. |
| `WEBHOOK_URL`, `WEBHOOK_SECRET` | unset | Both or neither. From the process env or `BOT_ENV_FILE`. |
| `BOT_ENV_FILE` | `~/.config/mailgame-discord/bot.env` | Optional KEY=VALUE file (mode 600); process env wins |
| `AUTOJOIN_GUILD` | unset | Guild name or ID to auto-join (needs `AUTOJOIN_CHANNEL` too) |
| `AUTOJOIN_CHANNEL` | unset | Voice channel name or ID to auto-join |
| `STATE_DIR` | `~/.local/state/mailgame-discord` | Opt-out list location |
| `VOICE_TRANSCRIBE` | `0` | Voice transcription (not implemented yet) |
| `GEMINI_KEY_FILE` | `~/.config/mailgame-discord/gemini_key` | Gemini API key file, for voice |

Intents: guilds and voice states only. No privileged intents.

```bash
mkdir -p ~/.config/mailgame-discord && chmod 700 ~/.config/mailgame-discord
install -m 600 /dev/null ~/.config/mailgame-discord/token       # paste the bot token
install -m 600 /dev/null ~/.config/mailgame-discord/gemini_key  # paste the Gemini key
```

## Discord developer portal (Evan)

Application ID: `1580500286261432383`.

1. **Bot** page: reset or copy the token into the token file. Leave all privileged
   intents off.
2. **OAuth2 → URL Generator**: scopes **bot** and **applications.commands**;
   permissions View Channels, Send Messages, Connect, Use Voice Activity, Change
   Nickname and Use Application Commands (Speak isn't needed; the bot doesn't talk).
   Permissions integer **2249198592**:

   ```
   https://discord.com/oauth2/authorize?client_id=1580500286261432383&scope=bot%20applications.commands&permissions=2249198592
   ```

   Without Change Nickname (integer 2182089728) the bot logs a warning and keeps its
   name.

## Local run

```bash
cd tools/discord-bot
python3.12 -m venv .venv
.venv/bin/pip install -r requirements.txt   # needs git; voice needs libopus0
.venv/bin/python bot.py
```

## Tests

```bash
.venv/bin/pip install -r requirements-dev.txt
.venv/bin/python -m pytest -q
.venv/bin/ruff check . && .venv/bin/ruff format --check .
```

The tests mock the network and use temp files only. They never contact Discord, Gemini
or the webhook.

## Deploy (Debian VM, e.g. GCP e2-micro, us-west1)

```bash
cd tools/discord-bot
sudo deploy/setup.sh
sudo nano /etc/mailgame-discord/token        # bot token
sudo nano /etc/mailgame-discord.env          # WEBHOOK_URL / WEBHOOK_SECRET
sudo systemctl restart mailgame-discord
journalctl -u mailgame-discord -f
```

`setup.sh` is idempotent. It installs `python3`, `python3-venv`, `git` (for the py-cord
git pin) and `libopus0` (opus decoding for voice; ffmpeg isn't needed). It creates the
`mailgame-discord` user, copies the code to `/opt/mailgame-discord`, and builds the venv.
It creates empty `/etc/mailgame-discord/{token,gemini_key}` (root:mailgame-discord,
640) and `/etc/mailgame-discord.env` (600) if they're missing, and never overwrites
them. It installs and enables the unit, which runs as `mailgame-discord` with
`StateDirectory=/var/lib/mailgame-discord`, `MemoryMax=400M` and systemd hardening, and
starts it once the token file is non-empty. The code runs on Python 3.11+ (Debian 12
ships 3.11, Debian 13 ships 3.13) and is tested on 3.12.

## Costs and risks

- **py-cord is pinned to a git commit** (`9f7dd165`, PR #3159, DAVE receive). Move to
  `py-cord[voice]==2.9.0rc1` once it ships. `davey` stays below 0.2.0 (pycord #3442:
  DAVE never becomes ready with 0.2.0).
- **DAVE receive is new** and could stall silently; the voice build will add a
  readiness check and a watchdog.
- **e2-micro** (2 shared vCPU, 1 GB RAM): decoding several speakers' opus can be
  heavy. The unit caps memory at 400 MB.
- **Gemini cost** (voice build): `gemini-3.5-transcribe` is about $0.005 per minute of
  audio (Google pricing page), so every utterance costs money even when it isn't a
  suggestion. That's about $0.30 per hour of continuous talk, plus a small
  `gemini-3.5-flash-lite` call per wake-phrase match.
- **Consent and privacy**: while transcription is on, everything said in the channel is
  sent to Google for transcription. The notice, `/optout` and drop-on-no-match limit
  this, but people in the channel should know.
