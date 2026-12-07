#!/usr/bin/env bash
# Builds a self-contained Linux x86_64 AppImage from an exported release-build/linux/ directory
# using pinned appimagetool 1.9.1 (cached in ~/.cache/appimagetool/ and invoked with
# --appimage-extract-and-run so FUSE is not required).
#
# Usage:
#   tools/release/appimage.sh <src_dir> <out_appimage>
set -euo pipefail

if [ $# -ne 2 ]; then
    echo "Usage: tools/release/appimage.sh <src_dir> <out_appimage>" >&2
    exit 2
fi

SRC_DIR="$1"
OUT_APPIMAGE="$2"
REPO_ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
ICON_PNG="$REPO_ROOT/icon.png"

APPIMAGETOOL_VERSION="${APPIMAGETOOL_VERSION:-1.9.1}"
APPIMAGETOOL_URL="https://github.com/AppImage/appimagetool/releases/download/${APPIMAGETOOL_VERSION}/appimagetool-x86_64.AppImage"
APPIMAGETOOL_CACHE="${APPIMAGETOOL_CACHE:-$HOME/.cache/appimagetool}"
APPIMAGETOOL="$APPIMAGETOOL_CACHE/appimagetool-${APPIMAGETOOL_VERSION}-x86_64.AppImage"

[ -f "$SRC_DIR/PerformativeMail.x86_64" ] || { echo "appimage: missing $SRC_DIR/PerformativeMail.x86_64" >&2; exit 1; }
[ -f "$SRC_DIR/PerformativeMail.pck" ] || { echo "appimage: missing $SRC_DIR/PerformativeMail.pck" >&2; exit 1; }
[ -d "$SRC_DIR/data_PerformativeMail_linuxbsd_x86_64" ] || { echo "appimage: missing $SRC_DIR/data_PerformativeMail_linuxbsd_x86_64" >&2; exit 1; }
[ -f "$ICON_PNG" ] || { echo "appimage: missing icon $ICON_PNG" >&2; exit 1; }

if [ ! -x "$APPIMAGETOOL" ]; then
    command -v curl >/dev/null 2>&1 || { echo "appimage: curl is required to download appimagetool" >&2; exit 1; }
    mkdir -p "$APPIMAGETOOL_CACHE"
    tmp_tool="$APPIMAGETOOL.tmp.$$"
    trap 'rm -f "$tmp_tool"' EXIT
    echo "== downloading appimagetool ${APPIMAGETOOL_VERSION} to $APPIMAGETOOL"
    curl -fsSL -o "$tmp_tool" "$APPIMAGETOOL_URL"
    chmod +x "$tmp_tool"
    mv "$tmp_tool" "$APPIMAGETOOL"
    trap - EXIT
fi

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

appdir="$work/PerformativeMail.AppDir"
mkdir -p \
    "$appdir/usr/lib/PerformativeMail" \
    "$appdir/usr/share/icons/hicolor/256x256/apps"

cp -a "$SRC_DIR/." "$appdir/usr/lib/PerformativeMail/"
chmod +x "$appdir/usr/lib/PerformativeMail/PerformativeMail.x86_64"

cat > "$appdir/AppRun" <<'EOF'
#!/usr/bin/env sh
set -eu
HERE="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
exec "$HERE/usr/lib/PerformativeMail/PerformativeMail.x86_64" "$@"
EOF
chmod +x "$appdir/AppRun"

cat > "$appdir/performative-mail.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=Performative Mail
Exec=AppRun
Icon=performative-mail
Categories=Game;
Terminal=false
EOF

cp "$ICON_PNG" "$appdir/performative-mail.png"
cp "$ICON_PNG" "$appdir/usr/share/icons/hicolor/256x256/apps/performative-mail.png"
ln -s performative-mail.png "$appdir/.DirIcon"

mkdir -p "$(dirname "$OUT_APPIMAGE")"
out_abs="$(cd "$(dirname "$OUT_APPIMAGE")" && pwd)/$(basename "$OUT_APPIMAGE")"
rm -f "$out_abs"

ARCH=x86_64 "$APPIMAGETOOL" --appimage-extract-and-run --no-appstream "$appdir" "$out_abs"
chmod +x "$out_abs"
[ -x "$out_abs" ] || { echo "appimage: appimagetool wrote no executable $OUT_APPIMAGE" >&2; exit 1; }
