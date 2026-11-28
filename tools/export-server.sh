#!/usr/bin/env bash
# Exports the headless Linux dedicated server (doc 07 §10, doc 12 M5) with the "Linux Dedicated Server"
# preset of export_presets.cfg into build-server/. Needs Godot's .NET export templates of the same
# version; without them it says what is missing and where it goes, and exits 3 (not a failure of the
# game: the box has none, CI downloads them).
#   tools/export-server.sh            then: build-server/PerformativeMailServer.x86_64 --headless -- --server [--port=N] …
set -euo pipefail
cd "$(dirname "$0")/.."

DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"
[ -x "$DOTNET" ] || DOTNET="$(command -v dotnet)"
GODOT="${GODOT:-$HOME/.local/bin/godot}"
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(readlink -f "$DOTNET")")}"
export PATH="$DOTNET_ROOT:$PATH"
# Godot runs "dotnet publish" for the export; stale MSBuild nodes of other builds can hang it here.
export MSBUILDDISABLENODEREUSE=1

# "4.7.2.stable.mono.official.ed1daf0bf" -> templates in export_templates/4.7.2.stable.mono/
full="$("$GODOT" --headless --version 2>/dev/null | tail -n 1)"
version="$(echo "$full" | cut -d. -f1-5)"
case "$version" in
    *.mono) ;;
    *) echo "export-server: $GODOT is '$full', not a .NET (mono) build of Godot" >&2; exit 3 ;;
esac
templates="${GODOT_TEMPLATES:-$HOME/.local/share/godot/export_templates/$version}"
missing=()
for t in linux_release.x86_64 linux_debug.x86_64; do
    [ -f "$templates/$t" ] || missing+=("$templates/$t")
done
if [ ${#missing[@]} -gt 0 ]; then
    echo "export-server: the Godot $version export templates are not installed; missing:" >&2
    for m in "${missing[@]}"; do echo "  $m" >&2; done
    upstream="$(echo "$version" | sed 's/\.stable\.mono$//')"
    echo "export-server: get Godot_v${upstream}-stable_mono_export_templates.tpz from" >&2
    echo "  https://github.com/godotengine/godot/releases/download/${upstream}-stable/Godot_v${upstream}-stable_mono_export_templates.tpz" >&2
    echo "  and unzip its templates/ folder's files into $templates/ (or set GODOT_TEMPLATES)" >&2
    exit 3
fi

"$DOTNET" build PerformativeMail.sln -nodeReuse:false -v quiet -nologo -c Release
rm -rf build-server
mkdir -p build-server
"$GODOT" --headless --path . --export-release "Linux Dedicated Server" build-server/PerformativeMailServer.x86_64
[ -x build-server/PerformativeMailServer.x86_64 ] || { echo "export-server: Godot wrote no build-server/PerformativeMailServer.x86_64" >&2; exit 1; }
echo "EXPORT OK: build-server/PerformativeMailServer.x86_64"
