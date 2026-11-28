#!/usr/bin/env python3
"""The report of a bot load test (tools/loadtest.sh; doc 06 §9, doc 12 M5, doc 07 §8).

Reads the run's logs in WORK (server.log, bot*.log, rss.txt, meta.txt), prints every figure next to
its target and writes WORK/report.md. Exit status: 0 every judged figure met; 2 only server tick times
missed (the script may run again on a quieter machine); 3 a figure missed in a run the machine froze in
for 5 s or more (the server's "stall" lines); 1 anything else missed or a log is missing.
    tools/loadtest-report.py WORK
"""
import glob
import os
import re
import sys

TICK_MS = 8.0          # doc 07 §8 / doc 12 M5: server tick p99 <= 8 ms
TICK_SMALL_MS = 2.0    # doc 12 M0: <= 2 ms with 8 players on the test map (judged there only)
MEMORY_MB = 512.0      # doc 07 §8: dedicated server memory
DOWN_KBPS = 40.0       # doc 06 §4.2: per client, 8 players, a raid of 40 and 30 belt segments in interest
DOWN_WORST_KBPS = 80.0 # doc 06 §4.2: worst case, all 8 in one factory in a shift-5 finale
UP_KBPS = 8.0          # doc 06 §4.2
RESYNCS_PER_SEGMENT_MINUTE = 1.0  # doc 12 M2: checksum resends <= 1 per segment per minute

NUM = r"([0-9]+(?:\.[0-9]+)?)"


def read(path):
    try:
        with open(path, encoding="utf-8", errors="replace") as f:
            return f.read()
    except OSError:
        return None


def main(work):
    meta = dict(line.split("=", 1) for line in (read(os.path.join(work, "meta.txt")) or "").splitlines() if "=" in line)
    server = read(os.path.join(work, "server.log"))
    rows = []      # (figure, value, target, verdict)  verdict: "ok", "MISSED", "-" (not judged)
    tick_missed = other_missed = False

    def judge(figure, value, target, ok, tick=False):
        nonlocal tick_missed, other_missed
        verdict = "-" if ok is None else ("ok" if ok else "MISSED")
        if ok is False:
            if tick:
                tick_missed = True
            else:
                other_missed = True
        rows.append((figure, value, target, verdict))

    if server is None:
        print("loadtest: no server log", file=sys.stderr)
        return 1
    final = re.search(r"^\[server\] final: stopped \((.*?)\) after " + NUM + r" s at tick ([0-9]+); ticks mean " + NUM + r" ms, p50 " + NUM
                      + r" ms, p99 " + NUM + r" ms, max " + NUM + r" ms over ([0-9]+) ticks; ([0-9]+) slow ticks, ([0-9]+) stalls", server, re.M)
    config = meta.get("config", "")
    build = meta.get("build", "Debug")
    if not final:
        judge("server ran to its end", "no final line", "a final line", False)
    else:
        mean, p50, p99, mx = (float(final.group(i)) for i in (4, 5, 6, 7))
        judge("server stopped", final.group(1), "idle shutdown or --quit-after", "nobody here" in final.group(1) or "quit-after" in final.group(1))
        judge(f"server tick mean ({build})", f"{mean:.3f} ms", f"<= {TICK_MS:g} ms", mean <= TICK_MS, tick=True)
        judge(f"server tick p50 ({build})", f"{p50:.2f} ms", "(shown)", None)
        judge(f"server tick p99 ({build})", f"{p99:.2f} ms", f"<= {TICK_MS:g} ms", p99 <= TICK_MS, tick=True)
        judge(f"server tick max ({build})", f"{mx:.2f} ms", "(shown; one GC pause or a busy box is not the game)", None)
        small = meta.get("world", "") in ("", "test_street") and meta.get("factory", "") == ""
        judge(f"server tick p99 vs doc 12 M0's 2 ms", f"{p99:.2f} ms", f"<= {TICK_SMALL_MS:g} ms" + ("" if small else " (test map only: not judged here)"),
              (p99 <= TICK_SMALL_MS and mean <= TICK_SMALL_MS) if small else None, tick=True)
        judge("server ticks counted", final.group(8), "(after the 150-tick warm-up)", None)
        judge("slow ticks (> 5 ms)", final.group(9), "(shown)", None)
        judge("stalls (> 0.5 s between frames: the box, not a tick)", final.group(10), "(shown)", None)
    slow = re.findall(r"^\[server\] slow tick.*$", server, re.M)
    stalled = sum(float(x) for x in re.findall(r"^\[server\] stall: " + NUM + r" s between two frames", server, re.M))
    judge("time the machine stood still (stalls)", f"{stalled:.0f} s", "(the box: every process frozen; not judged)", None)
    bad_server = len(re.findall(r"dropped bad packet", server))
    judge("bad packets at the server", str(bad_server), "0", bad_server == 0)
    crash = "CRASH" in server
    judge("server crash", "yes" if crash else "no", "no", not crash)

    factory = re.search(r"^\[server\] factory: (.*)$", server, re.M)
    statuses = re.findall(r"([0-9]+) raiders, ([0-9]+) belt items in ([0-9]+) segments", server)
    peak_raiders = max((int(r) for r, _, _ in statuses), default=0)
    peak_items = max((int(i) for _, i, _ in statuses), default=0)
    segments = max((int(s) for _, _, s in statuses), default=0)
    shifts = sorted(set(re.findall(r"^\[server\] phase Delivery of shift ([0-9]+)", server, re.M)))
    judge("factory", factory.group(1) if factory else "none", "(doc 07 §8: 400 belt tiles, 5000 items)", None)
    judge("belt items (peak)", str(peak_items), "(doc 07 §8: up to 5000)", None)
    judge("raiders at once (peak)", str(peak_raiders), "(doc 07 §8: 40)", None)
    judge("shifts delivered", ", ".join(shifts) or "none", "(shown)", None)

    # Memory: VmRSS samples over the run, VmHWM (the peak) at the last sample.
    rss = []
    hwm = 0
    for line in (read(os.path.join(work, "rss.txt")) or "").splitlines():
        parts = line.split()
        if len(parts) >= 3:
            rss.append(int(parts[1]) / 1024.0)
            hwm = max(hwm, int(parts[2]) / 1024.0)
    if rss:
        judge("server RSS at start", f"{rss[0]:.0f} MB", "(shown)", None)
        judge("server RSS at end", f"{rss[-1]:.0f} MB", f"<= {MEMORY_MB:g} MB", rss[-1] <= MEMORY_MB)
        judge("server RSS peak (VmHWM)", f"{hwm:.0f} MB", f"<= {MEMORY_MB:g} MB", hwm <= MEMORY_MB)
    else:
        judge("server RSS", "not sampled", f"<= {MEMORY_MB:g} MB", False)

    traffic = re.findall(r"^\[server\] traffic (\S+): down ([0-9]+) B, " + NUM + r" kbps mean, " + NUM + r" kbps busiest second after the join's ([0-9]+) B; up ([0-9]+) B, "
                         + NUM + r" kbps mean, " + NUM + r" kbps busiest second; over ([0-9]+) s", server, re.M)
    # The budget is the steady stream: the join state of the first 5 s is judged on its own.
    def steady(t):
        return (int(t[1]) - int(t[4])) * 8 / 1000.0 / max(1, int(t[8]) - 5)
    worst_down = max((steady(t) for t in traffic), default=0.0)
    worst_burst = max((float(t[3]) for t in traffic), default=0.0)
    worst_up = max((float(t[6]) for t in traffic), default=0.0)
    worst_join = max((int(t[4]) for t in traffic), default=0)
    if traffic:
        judge("per-client down, mean after the join (worst client)", f"{worst_down:.1f} kbps", f"<= {DOWN_KBPS:g} kbps", worst_down <= DOWN_KBPS)
        judge("per-client down, busiest second (worst)", f"{worst_burst:.1f} kbps", f"<= {DOWN_WORST_KBPS:g} kbps", worst_burst <= DOWN_WORST_KBPS)
        judge("join state per client (first 5 s, worst)", f"{worst_join / 1024:.0f} KB", "<= 2048 KB worst (doc 07 §8; 200 KB typical)", worst_join <= 2 * 1024 * 1024)
        judge("per-client up, mean (worst client)", f"{worst_up:.1f} kbps", f"<= {UP_KBPS:g} kbps", worst_up <= UP_KBPS)
    else:
        judge("per-client traffic", "no traffic lines", "one per bot", False)

    bots = sorted(glob.glob(os.path.join(work, "bot*.log")), key=lambda p: int(re.sub(r"\D", "", os.path.basename(p)) or 0))
    bot_rows = []
    totals = {"desyncs": 0, "bad": 0, "resyncs": 0}
    minutes = 0.0
    for path in bots:
        name = os.path.basename(path)[:-4]
        text = read(path) or ""
        lines = re.findall(r"^\[bot\] .*$", text, re.M)
        ok = re.search(r"^BOT OK$", text, re.M) is not None
        fail = re.search(r"^BOT FAIL: (.*)$", text, re.M)
        last = lines[-1] if lines else ""
        m = re.search(r"([0-9]+) s: .*delivered ([0-9]+) stacks.*?; ([0-9]+) snapshots, ([0-9]+) container versions verified, ([0-9]+) desyncs, ([0-9]+) bad packets, "
                      r"([0-9]+) belt resyncs, prediction rms " + NUM + r" cm \(max " + NUM + r"\)", last)
        if not m:
            bot_rows.append((name, "no stats line", "", "", "", "", "", "", "MISSED"))
            other_missed = True
            continue
        secs, delivered, snaps, verified, desyncs, bad, resyncs, rms, pmax = m.groups()
        minutes = max(minutes, int(secs) / 60.0)
        totals["desyncs"] += int(desyncs)
        totals["bad"] += int(bad)
        totals["resyncs"] = max(totals["resyncs"], int(resyncs))
        # A bot that walked the Large Island's far districts for the whole short run may not have handed in a stack: not a load
        # figure (the stacks of all bots together are judged below); every other BOT FAIL is.
        slow_walker = fail is not None and fail.group(1) == "the bot delivered nothing"
        verdict = "ok" if ok else ("ok (delivered nothing yet)" if slow_walker else f"FAIL: {fail.group(1) if fail else 'no verdict'}")
        totals["stacks"] = totals.get("stacks", 0) + int(delivered)
        if not ok and not slow_walker:
            other_missed = True
        bot_rows.append((name, delivered, snaps, verified, desyncs, bad, resyncs, f"{rms} / {pmax}", verdict))
    judge("bots that ended BOT OK", f"{sum(1 for r in bot_rows if r[-1].startswith('ok'))} of {len(bots)}", f"{meta.get('players', '?')}",
          len(bots) > 0 and all(r[-1].startswith("ok") for r in bot_rows) and str(len(bots)) == meta.get("players", str(len(bots))))
    judge("stacks delivered (all bots)", str(totals.get("stacks", 0)), "> 0", totals.get("stacks", 0) > 0)
    judge("container desyncs (all clients)", str(totals["desyncs"]), "0", totals["desyncs"] == 0)
    judge("bad packets (all clients)", str(totals["bad"]), "0", totals["bad"] == 0)
    if segments > 0 and minutes > 0:
        allowed = RESYNCS_PER_SEGMENT_MINUTE * segments * minutes
        judge("belt resyncs asked (worst client)", str(totals["resyncs"]), f"<= {allowed:.0f} (1 per segment per minute, doc 12 M2)", totals["resyncs"] <= allowed)

    out = []
    out.append(f"# Load test {meta.get('stamp', '')}\n")
    out.append(f"- configuration: {config}")
    out.append(f"- build: {build} (every tick time below is of this build; the box runs Debug, ADR-0006 §8 measures Release)")
    out.append(f"- machine: load average {meta.get('load_start', '?')} at the start, {meta.get('load_end', '?')} at the end, {meta.get('cpus', '?')} CPUs"
               + (" — the machine was busy" if meta.get("busy") == "1" else ""))
    out.append(f"- server: {meta.get('server_cmd', '')}")
    if meta.get("attempt", "1") != "1":
        out.append(f"- attempt {meta.get('attempt')}: a rerun after a tick-time miss on a busy machine")
    out.append("")
    out.append("| Figure | Value | Target | Verdict |")
    out.append("|---|---|---|---|")
    for figure, value, target, verdict in rows:
        out.append(f"| {figure} | {value} | {target} | {verdict} |")
    out.append("")
    out.append("| Client | Stacks delivered | Snapshots | Container versions verified | Desyncs | Bad packets | Belt resyncs | Prediction rms / max (cm) | Verdict |")
    out.append("|---|---|---|---|---|---|---|---|---|")
    for r in bot_rows:
        out.append("| " + " | ".join(r) + " |")
    out.append("")
    out.append("| Client (server side) | Down mean kbps (all) | Down busiest s kbps (after the join) | Join state KB (first 5 s) | Up mean kbps | Up busiest s kbps | Seconds |")
    out.append("|---|---|---|---|---|---|---|")
    for t in traffic:
        out.append(f"| {t[0]} | {t[2]} | {t[3]} | {int(t[4]) / 1024:.0f} | {t[6]} | {t[7]} | {t[8]} |")
    if slow:
        out.append("")
        out.append(f"Slow ticks logged (the first {len(slow)}; network in / sim / out):")
        out.append("")
        for line in slow[:40]:
            out.append(f"    {line}")
    verdict = "LOADTEST OK" if not tick_missed and not other_missed else ("LOADTEST FAIL (tick times only)" if not other_missed else "LOADTEST FAIL")
    out.append("")
    out.append(f"**{verdict}**")
    report = "\n".join(out) + "\n"
    with open(os.path.join(work, "report.md"), "w", encoding="utf-8") as f:
        f.write(report)
    print(report)
    if (other_missed or tick_missed) and stalled >= 5:
        return 3
    if other_missed:
        return 1
    return 2 if tick_missed else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1]))
