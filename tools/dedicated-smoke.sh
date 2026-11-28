#!/usr/bin/env bash
# The dedicated server's smoke (doc 07 §3, doc 06 §6, §7.2, doc 12 M5), three legs, about 80 s:
#   1. "--server --quick": a bot joins over ENet, the quick run starts with it, it delivers and leaves, and
#      the server exits 0 by its idle shutdown (--idle-shutdown=5);
#   2. no --quick: the bot is the Lobby's host, starts the run, and it goes through Generating and Prep into Delivery;
#   3. --debug-crash-after: the tick throws, crash-<UTC>.json is written and the server exits 70.
# A leg fails on a non-zero exit, "leaked at exit", a desync, a bad packet or a crash line.
#   tools/dedicated-smoke.sh [seed] [--server-binary=PATH]   (PATH: an exported server, tools/export-server.sh;
#                                                             default: the project under godot --headless)
set -euo pipefail
cd "$(dirname "$0")/.."

DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"
[ -x "$DOTNET" ] || DOTNET="$(command -v dotnet)"
GODOT="${GODOT:-$HOME/.local/bin/godot}"
SEED=1
SERVER_BINARY=""
for arg in "$@"; do
    case "$arg" in
        --server-binary=*) SERVER_BINARY="${arg#--server-binary=}" ;;
        *) SEED="$arg" ;;
    esac
done
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(readlink -f "$DOTNET")")}"
export PATH="$DOTNET_ROOT:$PATH"
[ -n "${SKIP_BUILD:-}" ] || "$DOTNET" build PerformativeMail.sln -nodeReuse:false -v quiet -nologo
work="$(mktemp -d)"
trap 'kill $(jobs -p) 2>/dev/null || true; rm -rf "$work"' EXIT
# 1. "--server" has no player of its own: a bot joins it, plays the quick run and leaves; the idle shutdown ends it.
# start_server <log> <args...>: a dedicated server in the background on a free port; sets server_pid and server_port.
start_server() {
    local log="$1"
    shift
    if [ -n "$SERVER_BINARY" ]; then
        timeout 180 "$SERVER_BINARY" --headless -- --server --port=0 "$@" >"$log" 2>&1 &
    else
        timeout 180 "$GODOT" --headless --path . -- --server --port=0 "$@" >"$log" 2>&1 &
    fi
    server_pid=$!
    server_port=""
    for _ in $(seq 1 300); do
        server_port="$(sed -n 's/^\[server\] dedicated server on UDP port \([0-9]*\):.*/\1/p' "$log" | head -n 1)"
        [ -n "$server_port" ] && return 0
        kill -0 "$server_pid" 2>/dev/null || break
        sleep 0.1
    done
    cat "$log"
    echo "smoke: the dedicated server did not come up ($*)" >&2
    exit 1
}
# check_server_log <log> <name>: what no run of a server may print.
check_server_log() {
    local bad="leaked at exit|[1-9][0-9]* desyncs|[1-9][0-9]* bad packets|dropped bad packet|CRASH|BOT FAIL"
    if grep -qE "$bad" "$1"; then
        grep -E "$bad" "$1" | head -n 5 >&2
        echo "smoke: the $2 printed a leak, a desync, a bad packet or a crash" >&2
        exit 1
    fi
}
start_server "$work/log-dedicated" --quick --idle-shutdown=5 "--seed=$SEED"
set +e
timeout 120 "$GODOT" --headless --path . -- --bot "--join=127.0.0.1:$server_port" --name=Bot1 --quit-after=40 "--profile=$work/profile-dedicated.json" 2>&1 | tee "$work/log-dedicated-bot"
status=${PIPESTATUS[0]}
wait "$server_pid"
server_status=$?
set -e
cat "$work/log-dedicated"
[ "$status" -eq 0 ] || { echo "smoke: the bot on the dedicated server exited with $status" >&2; exit "$status"; }
grep -q "^BOT OK$" "$work/log-dedicated-bot" || { echo "smoke: the bot on the dedicated server did not finish OK" >&2; exit 1; }
grep -qE "^\[bot\] .*delivered [1-9][0-9]* stacks" "$work/log-dedicated-bot" || { echo "smoke: the bot on the dedicated server delivered nothing" >&2; exit 1; }
[ "$server_status" -eq 0 ] || { echo "smoke: the dedicated server exited with $server_status" >&2; exit 1; }
grep -q "^\[server\] Bot1 joined as" "$work/log-dedicated" || { echo "smoke: the bot never joined the dedicated server" >&2; exit 1; }
grep -q "^\[server\] phase Delivery of shift 1" "$work/log-dedicated" || { echo "smoke: the quick run did not start on the dedicated server" >&2; exit 1; }
grep -q "^\[server\] status .* 1 players" "$work/log-dedicated" || { echo "smoke: no status line with the bot in it" >&2; exit 1; }
grep -q "^\[server\] final: stopped (nobody here for 5 s)" "$work/log-dedicated" || { echo "smoke: the dedicated server did not stop by its idle shutdown" >&2; exit 1; }
grep -q "^\[server\] traffic Bot1: down " "$work/log-dedicated" || { echo "smoke: no traffic line for the bot" >&2; exit 1; }
check_server_log "$work/log-dedicated" "dedicated server"
check_server_log "$work/log-dedicated-bot" "bot on the dedicated server"
echo "dedicated server OK"

# 2. The dedicated server's whole Lobby: no --quick, the bot is the Lobby's host and starts the run, which goes through
# Generating (the bot's client says it has the world) and Prep (the bot readies) into Delivery.
start_server "$work/log-dedicated-lobby" --idle-shutdown=3 "--seed=$SEED"
set +e
timeout 120 "$GODOT" --headless --path . -- --bot "--join=127.0.0.1:$server_port" --name=Host1 --quit-after=25 "--profile=$work/profile-dedicated-lobby.json" 2>&1 | tee "$work/log-dedicated-lobby-bot"
wait "$server_pid"
server_status=$?
set -e
cat "$work/log-dedicated-lobby"
[ "$server_status" -eq 0 ] || { echo "smoke: the dedicated server (Lobby) exited with $server_status" >&2; exit 1; }
grep -q "^BOT OK$" "$work/log-dedicated-lobby-bot" || { echo "smoke: the Lobby's host bot on the dedicated server did not finish OK" >&2; exit 1; }
for phase in Generating Prep Delivery; do
    grep -q "^\[server\] phase $phase of shift 1" "$work/log-dedicated-lobby" || { echo "smoke: the dedicated server's run never reached $phase" >&2; exit 1; }
done
check_server_log "$work/log-dedicated-lobby" "dedicated server (Lobby)"
check_server_log "$work/log-dedicated-lobby-bot" "bot on the dedicated server (Lobby)"
echo "dedicated lobby OK"

# 3. The crash dump (doc 07 §7.2): a tick that throws writes crash-<UTC>.json and the server exits 70, not 0.
start_server "$work/log-dedicated-crash" --idle-shutdown=0 --debug-crash-after=2 "--crash-dir=$work/crash"
set +e
wait "$server_pid"
server_status=$?
set -e
[ "$server_status" -eq 70 ] || { cat "$work/log-dedicated-crash"; echo "smoke: the crashed dedicated server exited with $server_status, not 70" >&2; exit 1; }
dump="$(ls "$work"/crash/crash-*.json 2>/dev/null | head -n 1)"
[ -n "$dump" ] || { cat "$work/log-dedicated-crash"; echo "smoke: the crashed dedicated server wrote no dump" >&2; exit 1; }
grep -q '"Where": "tick"' "$dump" && grep -q '"ProtocolVersion": "m' "$dump" && grep -q '"LastPayday": {' "$dump" \
    || { cat "$dump"; echo "smoke: the crash dump lacks the tick, the protocol or the snapshot" >&2; exit 1; }
grep -q "^\[server\] crash dump written to $dump" "$work/log-dedicated-crash" || { echo "smoke: the crash dump's path was not logged" >&2; exit 1; }
grep -q "leaked at exit" "$work/log-dedicated-crash" && { echo "smoke: objects leaked at exit (crashed server)" >&2; exit 1; }
echo "dedicated crash OK"
[ -n "$SERVER_BINARY" ] && echo "DEDICATED OK ($SERVER_BINARY)" || echo "DEDICATED OK"
