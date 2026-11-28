#!/usr/bin/env bash
# Compares two client perf captures (--perf-capture's perf.json, design choice 195): every frame-time and
# draw figure of the finale and of each view, before and after, with the change. Says when the two
# were drawn by different adapters or by a software renderer, whose numbers are a relative guide only.
#   tools/perf-compare.sh BEFORE/perf.json AFTER/perf.json
set -euo pipefail
[ $# -eq 2 ] || { echo "usage: tools/perf-compare.sh before.json after.json" >&2; exit 2; }
python3 - "$1" "$2" <<'PY'
import json, sys
a, b = (json.load(open(p)) for p in sys.argv[1:3])
print(f"before: {a.get('adapter')} {a.get('resolution')}  ·  after: {b.get('adapter')} {b.get('resolution')}")
if a.get("adapter") != b.get("adapter") or a.get("resolution") != b.get("resolution"):
    print("note: different adapters or resolutions — the figures do not compare")
if a.get("softwareRenderer") or b.get("softwareRenderer"):
    print("note: a software renderer drew at least one of them — a relative guide only, no GPU target is judged")
keys = ["frameMeanMs", "frameP50Ms", "frameP95Ms", "frameP99Ms", "frameMaxMs", "drawCallsMean", "primitivesMean", "objectsMean", "secondsOver20Ms", "beltItemsDrawnMean"]
parts = [("finale", a.get("finale", {}), b.get("finale", {}))]
for name in a.get("views", {}):
    parts.append((name, a["views"][name], b.get("views", {}).get(name, {})))
print(f"{'part':<16}{'figure':<20}{'before':>12}{'after':>12}{'change':>10}")
for name, x, y in parts:
    for k in keys:
        if k not in x or k not in y:
            continue
        before, after = float(x[k]), float(y[k])
        change = "" if before == 0 else f"{(after - before) / before * 100:+.0f} %"
        print(f"{name:<16}{k:<20}{before:>12.1f}{after:>12.1f}{change:>10}")
for k in ("videoMemoryMB", "textureMemoryMB"):
    if k in a and k in b:
        print(f"{'':<16}{k:<20}{float(a[k]):>12.0f}{float(b[k]):>12.0f}")
PY
