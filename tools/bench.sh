#!/usr/bin/env bash
# The server benchmark of M5 (doc 07 §8, ADR-0006 §8): tools/Bench built in Release, run once, its
# report printed and kept in bench-results/<UTC stamp>/ (bench.txt, bench.json; git-ignored). The
# default is the shift-5 finale on the Large Island: 8 bots, the 1500-tile factory of 5000 letters,
# a raid kept at 40, 8400 ticks after 300 of warm-up. Every argument goes to Bench as it is.
#   tools/bench.sh [--ticks=8400] [--warmup=300] [--players=8] [--seed=1] [--world=large|island|test]
#                  [--shift=5] [--factory=1500:5000|none] [--raiders=40] [--label=TEXT]
set -euo pipefail
cd "$(dirname "$0")/.."

DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"
[ -x "$DOTNET" ] || DOTNET="$(command -v dotnet)"
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(readlink -f "$DOTNET")")}"
export PATH="$DOTNET_ROOT:$PATH"
export MSBUILDDISABLENODEREUSE=1

"$DOTNET" build tools/Bench/Bench.csproj -c Release -nodeReuse:false -v quiet -nologo
out="bench-results/$(date -u +%Y%m%dT%H%M%SZ)"
"$DOTNET" tools/Bench/bin/Release/net8.0/Bench.dll "--out=$out" "$@"
echo "bench: $out/bench.txt"
