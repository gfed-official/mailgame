#!/usr/bin/env bash
# Builds and runs tools/ContentValidator over content/ (or the directory given), then checks
# the repository's assets/ licence ledger via assets/check-licenses.sh.
# Exit code 0: valid; 1: problems, one "error: ..." line each; 2: wrong usage.
#   tools/validate-content.sh [CONTENT_DIR] [--quiet]
set -euo pipefail
cd "$(dirname "$0")/.."

DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"
"$DOTNET" build tools/ContentValidator -nodeReuse:false -v quiet -nologo >/dev/null
"$DOTNET" tools/ContentValidator/bin/Debug/net8.0/ContentValidator.dll "$@"

quiet=0
for arg in "$@"; do
    case "$arg" in
        --help|-h) exit 0 ;;
        --quiet|-q) quiet=1 ;;
    esac
done

if [ "$quiet" -eq 1 ]; then
    assets/check-licenses.sh --quiet
else
    assets/check-licenses.sh
fi
