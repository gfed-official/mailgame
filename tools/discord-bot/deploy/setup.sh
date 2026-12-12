#!/usr/bin/env bash
# Installs Viralinator 6000, the Discord suggestions bot, on a Debian VM (e.g. GCP e2-micro, us-west1).
# Run as root from tools/discord-bot: sudo deploy/setup.sh
# Idempotent: safe to re-run; never overwrites /etc/mailgame-discord.env.
set -euo pipefail

APP_USER=mailgame-discord
APP_DIR=/opt/mailgame-discord
ENV_FILE=/etc/mailgame-discord.env
UNIT=mailgame-discord.service
SRC_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

if [[ $EUID -ne 0 ]]; then
  echo "Run as root (sudo deploy/setup.sh)." >&2
  exit 1
fi

export DEBIAN_FRONTEND=noninteractive
apt-get update -qq
apt-get install -y -qq python3 python3-venv git libopus0

if ! id -u "$APP_USER" >/dev/null 2>&1; then
  useradd --system --home-dir "$APP_DIR" --no-create-home --shell /usr/sbin/nologin "$APP_USER"
fi

install -d -m 755 "$APP_DIR"
install -m 644 "$SRC_DIR/bot.py" "$SRC_DIR/suggest_core.py" "$SRC_DIR/voice_core.py" "$SRC_DIR/requirements.txt" "$APP_DIR/"

if [[ ! -x "$APP_DIR/.venv/bin/python" ]]; then
  python3 -m venv "$APP_DIR/.venv"
fi
"$APP_DIR/.venv/bin/pip" install -q --upgrade pip
"$APP_DIR/.venv/bin/pip" install -q -r "$APP_DIR/requirements.txt"
chown -R root:root "$APP_DIR"
chmod -R a+rX,go-w "$APP_DIR"

if [[ ! -e "$ENV_FILE" ]]; then
  install -m 600 -o root -g root "$SRC_DIR/.env.example" "$ENV_FILE"
  echo "Created $ENV_FILE from .env.example. Fill in the real values before starting."
else
  echo "$ENV_FILE exists; leaving it unchanged."
fi
chown root:root "$ENV_FILE"
chmod 600 "$ENV_FILE"

install -d -m 750 -o root -g "$APP_USER" /etc/mailgame-discord
for secret in token gemini_key; do
  if [[ ! -e /etc/mailgame-discord/$secret ]]; then
    install -m 640 -o root -g "$APP_USER" /dev/null "/etc/mailgame-discord/$secret"
    echo "Created empty /etc/mailgame-discord/$secret; paste the value into it."
  fi
done

install -m 644 "$SRC_DIR/deploy/$UNIT" "/etc/systemd/system/$UNIT"
systemctl daemon-reload
systemctl enable "$UNIT"

if [[ ! -s /etc/mailgame-discord/token ]]; then
  echo "/etc/mailgame-discord/token is empty; not starting. Fill it, then: systemctl restart $UNIT"
else
  systemctl restart "$UNIT"
  systemctl --no-pager --lines=0 status "$UNIT" || true
fi
