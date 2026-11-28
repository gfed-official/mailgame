#!/usr/bin/env bash
# The bot load test on the dedicated server (doc 06 §9, doc 12 M5): one "--server" process and N bot
# "--join" processes over real ENet sockets, each a DeliveryBot, then a report of every figure next to
# its target (tools/loadtest-report.py), printed and written to loadtest-results/<UTC stamp>/report.md.
#   tools/loadtest.sh [players=8] [seconds=900] [seed=1] [--world=large|island] [--shift=5]
#                     [--conditioner=RTT_MS:LOSS_PCT] [--factory=TILES[:ITEMS]] [--raiders=N] [--no-rerun]
#   tools/loadtest.sh --short      the CI mode: 8 bots, 120 s, the Large Island, shift 5, the big factory, 40 raiders kept up
#   tools/loadtest.sh --long       the manual mode: the same for 900 s at 100 ms / 2 %
# --conditioner=100:2 puts doc 06 §9's conditioner on every bot's end of the wire: 50 ms each way (100 ms
# round trip) with 10 ms of jitter, and 2 % of the unreliable packets lost each way (design choice 189).
# A shift above 1 also asks for its raid at once and waives the quota, so the run stays in that shift's
# finale (a run that ends starts again at that shift, QuickStart). A tick-time miss on a busy machine
# (load average above half the CPUs), and any miss in a run the machine froze in (the server logs a
# "stall" when its frames are over 0.5 s apart), is run once more before it counts; --no-rerun turns that off.
# Exit 0: "LOADTEST OK"; 1: a figure missed.
set -uo pipefail
cd "$(dirname "$0")/.."

DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"
[ -x "$DOTNET" ] || DOTNET="$(command -v dotnet)"
GODOT="${GODOT:-$HOME/.local/bin/godot}"
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(readlink -f "$DOTNET")")}"
export PATH="$DOTNET_ROOT:$PATH"
export MSBUILDDISABLENODEREUSE=1

players=8 seconds=900 seed=1 world="" shift_n=1 conditioner="" factory="" raiders=0 rerun=1
positional=0
for arg in "$@"; do
    case "$arg" in
        --short) players=8 seconds=120 world=large shift_n=5 factory=1500:5000 raiders=40 ;;
        --long) players=8 seconds=900 world=large shift_n=5 factory=1500:5000 raiders=40 conditioner=100:2 ;;
        --raiders=*) raiders="${arg#--raiders=}" ;;
        --world=*) world="${arg#--world=}" ;;
        --shift=*) shift_n="${arg#--shift=}" ;;
        --conditioner=*) conditioner="${arg#--conditioner=}" ;;
        --factory=*) factory="${arg#--factory=}" ;;
        --no-rerun) rerun=0 ;;
        --*) echo "loadtest: unknown flag $arg" >&2; exit 2 ;;
        *)
            positional=$((positional + 1))
            case "$positional" in 1) players="$arg" ;; 2) seconds="$arg" ;; 3) seed="$arg" ;; esac ;;
    esac
done

[ -n "${SKIP_BUILD:-}" ] || "$DOTNET" build PerformativeMail.sln -nodeReuse:false -v quiet -nologo || exit 1
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
results="loadtest-results/$stamp"
mkdir -p "$results"
cpus="$(nproc)"

# --net-timeout: this box's VM is at times frozen whole for a minute or more; a peer waits that out (design choice 190).
server_args=(--server --port=0 --quick "--seed=$seed" --idle-shutdown=15 "--quit-after=$((seconds + 900))" --net-timeout=300)
[ -n "$world" ] && server_args+=("--world=$world")
[ -n "$factory" ] && server_args+=("--playtest-factory=$factory")
[ "$raiders" -gt 0 ] && server_args+=("--playtest-raiders=$raiders")
bot_args=(--net-timeout=300)
if [ "$shift_n" -gt 1 ]; then bot_args+=("--shift=$shift_n" --raid --no-quota); fi
if [ -n "$conditioner" ]; then
    rtt="${conditioner%%:*}"
    loss="${conditioner#*:}"
    [ "$loss" = "$conditioner" ] && loss=0
    bot_args+=("--net-latency=$((rtt / 2))" "--net-jitter=$((rtt / 10))" "--net-loss=$loss")
fi
config="$players bots, ${seconds} s, seed $seed, world ${world:-test_street}, shift $shift_n, factory ${factory:-none}, raiders kept at ${raiders}, conditioner ${conditioner:-none}"

pids=()
cleanup() { for p in "${pids[@]}"; do kill "$p" 2>/dev/null; done; }
trap cleanup EXIT

# run_once <dir> <attempt>: one whole load test into <dir>; the report's status.
run_once() {
    local work="$1" attempt="$2"
    mkdir -p "$work"
    local load_start
    load_start="$(cut -d' ' -f1-3 /proc/loadavg)"
    "$GODOT" --headless --path . -- "${server_args[@]}" >"$work/server.log" 2>&1 &
    local server_pid=$!
    pids=("$server_pid")
    local port=""
    for _ in $(seq 1 600); do
        port="$(sed -n 's/^\[server\] dedicated server on UDP port \([0-9]*\):.*/\1/p' "$work/server.log" | head -n 1)"
        [ -n "$port" ] && break
        kill -0 "$server_pid" 2>/dev/null || break
        sleep 0.1
    done
    if [ -z "$port" ]; then
        cat "$work/server.log" >&2
        echo "loadtest: the server did not come up" >&2
        return 1
    fi
    echo "loadtest: attempt $attempt: server on UDP port $port (pid $server_pid): $config"
    # Server memory every 5 s: seconds, VmRSS kB, VmHWM kB.
    (
        start=$(date +%s)
        while kill -0 "$server_pid" 2>/dev/null; do
            rss="$(awk '/^VmRSS:/ {print $2}' "/proc/$server_pid/status" 2>/dev/null)"
            hwm="$(awk '/^VmHWM:/ {print $2}' "/proc/$server_pid/status" 2>/dev/null)"
            [ -n "$rss" ] && echo "$(( $(date +%s) - start )) $rss $hwm" >>"$work/rss.txt"
            sleep 5
        done
    ) &
    local sampler=$!
    local bots=()
    for i in $(seq 1 "$players"); do
        "$GODOT" --headless --path . -- --bot "--join=127.0.0.1:$port" "--name=Bot$i" "--quit-after=$seconds" "${bot_args[@]}" >"$work/bot$i.log" 2>&1 &
        bots+=($!)
        pids+=($!)
        sleep 0.5
    done
    for b in "${bots[@]}"; do wait "$b"; done
    # The server goes by its idle shutdown once the last bot has left.
    wait "$server_pid"
    local server_status=$?
    wait "$sampler" 2>/dev/null
    local load_end busy=0
    load_end="$(cut -d' ' -f1-3 /proc/loadavg)"
    awk -v l="${load_end%% *}" -v c="$cpus" 'BEGIN { exit !(l > c / 2) }' && busy=1
    awk -v l="${load_start%% *}" -v c="$cpus" 'BEGIN { exit !(l > c / 2) }' && busy=1
    {
        echo "stamp=$stamp"
        echo "attempt=$attempt"
        echo "config=$config"
        echo "players=$players"
        echo "world=${world:+$( [ "$world" = large ] && echo large_island || echo small_island )}"
        echo "factory=$factory"
        echo "build=Debug"
        echo "cpus=$cpus"
        echo "load_start=$load_start"
        echo "load_end=$load_end"
        echo "busy=$busy"
        echo "server_cmd=godot --headless --path . -- ${server_args[*]} (exit $server_status)"
    } >"$work/meta.txt"
    [ "$server_status" -eq 0 ] || echo "loadtest: the server exited with $server_status" >&2
    python3 tools/loadtest-report.py "$work"
    local verdict=$?
    [ "$server_status" -eq 0 ] || verdict=1
    BUSY=$busy
    return $verdict
}

run_once "$results/run1" 1
status=$?
if [ "$rerun" -eq 1 ] && { [ "$status" -eq 3 ] || { [ "$status" -eq 2 ] && [ "$BUSY" -eq 1 ]; }; }; then
    if [ "$status" -eq 3 ]; then
        echo "loadtest: a figure missed in a run the machine froze in (stall lines in the server log): once more" >&2
    else
        echo "loadtest: only the server tick times missed, on a busy machine (load average above $((cpus / 2))): once more" >&2
    fi
    run_once "$results/run2" 2
    status=$?
elif [ "$status" -eq 2 ]; then
    echo "loadtest: the server tick times missed on a machine that was not busy and did not freeze: that is the game's" >&2
fi
last="$(ls -d "$results"/run* | tail -n 1)"
cp "$last/report.md" "$results/report.md"
echo "loadtest: report in $results/report.md"
if [ "$status" -eq 0 ]; then echo "LOADTEST OK: $config"; exit 0; fi
echo "LOADTEST FAIL: $config" >&2
exit 1
