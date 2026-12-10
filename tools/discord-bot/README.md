# Viralinator 6000

A Discord bot that collects suggestions for Performative Mail and forwards them to a
webhook. It runs on py-cord.

## Status

| Feature | State |
| --- | --- |
| Auto-join the `AUTOJOIN_CHANNEL` voice channel in `AUTOJOIN_GUILD` on startup | live, off unless both are set |
| Guild nickname `🔴 Viralinator 6000 (listening for suggestions)` | live when the bot has Change Nickname; otherwise skipped with a warning |
| Consent notice in the voice channel's text chat | live |
| Auto-leave when no non-bot members remain in the voice channel | live |
| `/suggest`, `/listen`, `/stop`, `/optout`, `/optin` | live |
| Voice transcription (Gemini) and spoken suggestions | implemented, off by default (`VOICE_TRANSCRIBE=0`) |

With `VOICE_TRANSCRIBE=0` (the default), the bot attaches no audio sink, reads no
Gemini key, and makes no Gemini calls. To enable voice transcription, put a Gemini API
key in `GEMINI_KEY_FILE` (mode 600) and set `VOICE_TRANSCRIBE=1` in `bot.env` or the
process environment.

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
- `/listen` joins the caller's voice channel (and starts voice capture when
  `VOICE_TRANSCRIBE=1`). `/stop` stops recording and leaves.
- Auto-leave runs regardless of `VOICE_TRANSCRIBE`: when the last non-bot member leaves
  the bot's voice channel, the bot stops recording and disconnects. It stays disconnected
  until someone runs `/listen`, or (when auto-join is configured) a human joins the
  configured channel again.
- `/optout` and `/optin` add or remove you from a persisted ignore list
  (`$STATE_DIR/optout.json`, written atomically). Voice from users on the list is
  dropped before buffering (including any early packets attributed once their SSRC maps).
- When `VOICE_TRANSCRIBE=1`, the bot waits for DAVE readiness, decodes opus audio in
  memory with libopus (`libopus0`), buffers PCM per speaker until `SILENCE_SECONDS` of
  silence or `MAX_UTTERANCE_SECONDS`, downsamples stereo 48 kHz PCM to 16 kHz mono WAV
  in memory before upload, and sends utterances to `GEMINI_TRANSCRIBE_MODEL`. A 5 s
  watchdog reconnects if voice drops, DAVE stops being ready, or no packets arrive for
  60 s while an unmuted human is in the channel. Repeated stall reconnects back off
  (60 s, 120 s, ... up to 15 min) until packets flow again, because a silent unmuted
  listener also sends no packets.
- Wake phrases for voice: "suggestion" and "hey viralinator" at the start of an
  utterance, matched fuzzily (`match_trigger` in `suggest_core.py`). Speech that doesn't
  start with one is dropped immediately without calling the classifier or logging the
  transcript. Matched speech is checked and cleaned by `GEMINI_TEXT_MODEL`, rate-limited,
  and forwarded to the webhook with `"source": "voice"`. Audio is never written to disk
  or logs; only the suggestion text and its author are kept.
- `/suggest <text>` (10+ characters) sends a suggestion and replies privately with
  "sent" or "failed". If the webhook isn't configured, it replies that logging isn't
  configured.
- Each user can send 5 suggestions per hour (sliding window, shared between `/suggest`
  and voice).
- The webhook gets this JSON with `Authorization: Bearer $WEBHOOK_SECRET`:

  ```json
  {"author": "...", "author_id": "...", "text": "...", "link": "...", "channel": "...",
   "time": "2026-12-10T16:30:00Z", "source": "slash", "test": false}
  ```

  `source` is `slash` for `/suggest` and `voice` for spoken suggestions.
  Delivery is retried up to 4 times (1 s, 2 s, 4 s backoff) on network errors, 429 and
  5xx, and not retried on other 4xx.

## Configuration

| Setting | Default | Meaning |
| --- | --- | --- |
| `DISCORD_TOKEN_FILE` | `~/.config/mailgame-discord/token` | File holding the bot token (mode 600). `DISCORD_TOKEN` env is a fallback. |
| `WEBHOOK_URL`, `WEBHOOK_SECRET` | unset | Both or neither. From the process env or `BOT_ENV_FILE`. |
| `BOT_ENV_FILE` | `~/.config/mailgame-discord/bot.env` | Optional KEY=VALUE file (mode 600); process env wins |
| `AUTOJOIN_GUILD` | unset | Guild name or ID to auto-join (needs `AUTOJOIN_CHANNEL` too) |
| `AUTOJOIN_CHANNEL` | unset | Voice channel name or ID to auto-join |
| `STATE_DIR` | `~/.local/state/mailgame-discord` | Opt-out list location |
| `VOICE_TRANSCRIBE` | `0` | Set to `1` to enable voice capture and Gemini transcription (off by default) |
| `GEMINI_KEY_FILE` | `~/.config/mailgame-discord/gemini_key` | Gemini API key file (mode 600); read at startup only when `VOICE_TRANSCRIBE=1` |
| `GEMINI_TRANSCRIBE_MODEL` | `gemini-3.5-transcribe` | Gemini model used to transcribe 16 kHz mono WAV utterances |
| `GEMINI_TEXT_MODEL` | `gemini-3.5-flash-lite` | Gemini model used to classify and clean trigger-matched suggestions |
| `SILENCE_SECONDS` | `0.8` | Seconds of silence that closes a speaker's utterance (must be `> 0`) |
| `MAX_UTTERANCE_SECONDS` | `30` | Maximum utterance length before cutting immediately (must be `> 0`) |

Intents: guilds and voice states only. No privileged intents.

```bash
mkdir -p ~/.config/mailgame-discord && chmod 700 ~/.config/mailgame-discord
install -m 600 /dev/null ~/.config/mailgame-discord/token       # paste the bot token
install -m 600 /dev/null ~/.config/mailgame-discord/gemini_key  # paste the Gemini key
```

To turn on voice transcription locally, put your Gemini API key in
`~/.config/mailgame-discord/gemini_key` and add `VOICE_TRANSCRIBE=1` to
`~/.config/mailgame-discord/bot.env` (or export `VOICE_TRANSCRIBE=1`).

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
sudo nano /etc/mailgame-discord/gemini_key   # Gemini key (needed if VOICE_TRANSCRIBE=1)
sudo nano /etc/mailgame-discord.env          # WEBHOOK_URL / WEBHOOK_SECRET / VOICE_TRANSCRIBE
sudo systemctl restart mailgame-discord
journalctl -u mailgame-discord -f
```

`setup.sh` is idempotent. It installs `python3`, `python3-venv`, `git` (for the py-cord
git pin) and `libopus0` (opus decoding for voice in memory; ffmpeg isn't needed). It
creates the `mailgame-discord` user, copies the code to `/opt/mailgame-discord`, and
builds the venv. It creates empty `/etc/mailgame-discord/{token,gemini_key}`
(root:mailgame-discord, 640) and `/etc/mailgame-discord.env` (600) if they're missing,
and never overwrites them. It installs and enables the unit, which runs as
`mailgame-discord` with `StateDirectory=/var/lib/mailgame-discord`,
`GEMINI_KEY_FILE=/etc/mailgame-discord/gemini_key`, `MemoryMax=400M` and systemd
hardening, and starts it once the token file is non-empty. The code runs on Python 3.11+
(Debian 12 ships 3.11, Debian 13 ships 3.13) and is tested on 3.12.

## Costs and risks

- **py-cord is pinned to a git commit** (`9f7dd165`, PR #3159, DAVE receive). Move to
  `py-cord[voice]==2.9.0rc1` once it ships. `davey` stays below 0.2.0 (pycord #3442:
  DAVE never becomes ready with 0.2.0).
- **DAVE receive is new** and could stall silently; `bot.py` waits up to 15 s for DAVE
  readiness and runs a 5 s watchdog that reconnects on disconnect, unready DAVE, or a
  60 s packet stall while an unmuted human is present.
- **e2-micro** (2 shared vCPU, 1 GB RAM): decoding several speakers' opus can be heavy.
  Audio is downsampled in memory to 16 kHz mono WAV before upload, pipeline concurrency
  is capped at 2, and the systemd unit caps memory at 400 MB.
- **Gemini cost** (when `VOICE_TRANSCRIBE=1`): `gemini-3.5-transcribe` is about $0.005
  per minute of audio (Google pricing page), so every utterance costs money even when it
  isn't a suggestion. That's about $0.30 per hour of continuous talk, plus a small
  `gemini-3.5-flash-lite` call per wake-phrase match. Downsampling to 16 kHz mono reduces
  upload size by 6× without changing per-minute audio billing.
- **Consent and privacy**: while `VOICE_TRANSCRIBE=1`, speech from non-opted-out users
  in the channel is sent to Google for transcription. The notice, `/optout`, auto-leave on
  empty channel, in-memory-only processing, and immediate drop-on-no-match limit this,
  but people in the channel should know.
