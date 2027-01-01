#!/usr/bin/env bash
# Runs one set of tests and records which lines of src/ they ran, as Cobertura XML in coverage-results/.
#   tools/coverage/run.sh unit          tests/Sim.Tests
#   tools/coverage/run.sh integration   tests/Net.Tests
#   tools/coverage/run.sh play          tools/smoke.sh, the real game in Godot (needs $GODOT and an imported project)
# Extra arguments for unit and integration go to `dotnet test` (e.g. --filter ExitTests).
# Then: python3 tools/coverage/report.py --base origin/main
# Exits with the tests' own status; the record is written either way.
set -euo pipefail
cd "$(dirname "$0")/../.."
kind="${1:-}"
[ $# -eq 0 ] || shift
case "$kind" in unit|integration|play) ;; *) echo "usage: tools/coverage/run.sh unit|integration|play [dotnet test arguments]" >&2; exit 2 ;; esac

if [ -z "${DOTNET:-}" ]; then
    if [ -x "$HOME/.dotnet/dotnet" ]; then DOTNET="$HOME/.dotnet/dotnet"; else DOTNET="$(command -v dotnet)"; fi
fi
export DOTNET DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(readlink -f "$DOTNET")")}"
export PATH="$DOTNET_ROOT:$PATH"

version=18.12.0
tools="$HOME/.cache/mailgame-coverage/$version"
[ -x "$tools/dotnet-coverage" ] || "$DOTNET" tool install dotnet-coverage --version "$version" --tool-path "$tools"
settings=tools/coverage/settings.xml
mkdir -p coverage-results
out="coverage-results/$kind.xml"
rm -f "$out"

"$DOTNET" build PerformativeMail.sln -nodeReuse:false -v quiet -nologo
collect() { "$tools/dotnet-coverage" collect --nologo -s "$settings" -f cobertura -o "$out" "$@"; }

case "$kind" in
unit)        collect "$DOTNET" test tests/Sim.Tests --no-build -nologo "$@" ;;
integration) collect "$DOTNET" test tests/Net.Tests --no-build -nologo "$@" ;;
play)
    # Godot loads the game's assemblies from memory, where the collector cannot see them, so they are
    # instrumented on disk first and the plain ones put back afterwards. The collector must then not
    # instrument as they load too: once the content validator has loaded the same Sim, it would do the
    # game's a second time, and the game would stop on an InvalidProgramException.
    bin=.godot/mono/temp/bin/Debug
    plain="$(mktemp -d)"
    cp "$bin"/PerformativeMail*.dll "$bin"/PerformativeMail*.pdb "$plain"/
    trap 'rm -f "$bin"/PerformativeMail*.orig; cp "$plain"/PerformativeMail* "$bin"/; rm -rf "$plain"' EXIT
    for name in PerformativeMail PerformativeMail.Sim PerformativeMail.Server PerformativeMail.Client; do
        "$tools/dotnet-coverage" instrument --nologo -s "$settings" "$bin/$name.dll"
    done
    sed 's|<CodeCoverage>|&<EnableDynamicManagedInstrumentation>False</EnableDynamicManagedInstrumentation>|' \
        "$settings" > "$plain/settings.xml"
    settings="$plain/settings.xml"
    SKIP_BUILD=1 collect tools/smoke.sh
    ;;
esac
