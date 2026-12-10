#!/usr/bin/env bash
# Exports Linux x86_64, Windows x86_64 and/or macOS universal client release artifacts from
# export_presets.cfg into release-build/. Needs Godot's .NET export templates of the matching version; without
# them it lists what is missing and where it goes, and exits 3 (same convention as
# tools/export-server.sh).
#
# Usage:
#   tools/export-release.sh <linux|windows|macos|appimage|windows-installer|all> [version]
#
# Targets:
#   linux              Export Linux client and build portable .zip
#   windows            Export Windows client and build portable .zip
#   macos              Export macOS universal (x86_64 + arm64) .app, ad-hoc sign it with rcodesign,
#                      and build a .zip (no Apple identity, not notarized: first launch needs
#                      right-click > Open). Needs rcodesign (see RCODESIGN below).
#   appimage           Export Linux client and build single-file .AppImage
#   windows-installer  Export Windows client and build NSIS *-setup.exe installer
#   all                Export Linux and Windows and build zips + AppImage + Setup.exe
#                      (does not include macos; run it separately)
#
# Set SKIP_EXPORT=1 to reuse an existing release-build/<platform>/ directory (used by CI
# when packaging both the zip and AppImage/installer from a single Godot export).
set -euo pipefail
cd "$(dirname "$0")/.."

usage() {
    echo "Usage: tools/export-release.sh <linux|windows|macos|appimage|windows-installer|all> [version]" >&2
}

if [ $# -lt 1 ] || [ $# -gt 2 ]; then
    usage
    exit 2
fi

want_linux_zip=0
want_linux_appimage=0
want_windows_zip=0
want_windows_installer=0
want_macos=0

case "$1" in
    -h|--help)
        usage
        exit 0
        ;;
    linux)
        want_linux_zip=1
        ;;
    windows)
        want_windows_zip=1
        ;;
    macos)
        want_macos=1
        ;;
    appimage)
        want_linux_appimage=1
        ;;
    windows-installer)
        want_windows_installer=1
        ;;
    all)
        want_linux_zip=1
        want_linux_appimage=1
        want_windows_zip=1
        want_windows_installer=1
        ;;
    *)
        echo "export-release: unknown target '$1' (expected linux, windows, macos, appimage, windows-installer, or all)" >&2
        usage
        exit 2
        ;;
esac

if [ $# -eq 2 ] && [ -n "$2" ]; then
    release_version="$2"
else
    release_version="$(git describe --tags --always --dirty 2>/dev/null || echo dev)"
fi

case "$release_version" in
    */*|*..*|*[[:space:]]*)
        echo "export-release: invalid version '$release_version' (must not contain '/', '..', or whitespace)" >&2
        exit 2
        ;;
esac

need_linux=$((want_linux_zip || want_linux_appimage))
need_windows=$((want_windows_zip || want_windows_installer))

platforms=()
[ "$need_linux" -eq 1 ] && platforms+=(linux)
[ "$need_windows" -eq 1 ] && platforms+=(windows)
[ "$want_macos" -eq 1 ] && platforms+=(macos)

# Derive a safe 4-part numeric Windows PE version (a.b.c.d, each 0..65535) for NSIS VIProductVersion.
derive_vi_version() {
    local raw="$1"
    raw="${raw#v}"
    raw="${raw#V}"
    local core="${raw%%[-+]*}"
    if [[ ! "$core" =~ ^[0-9]+(\.[0-9]+){0,3}$ ]]; then
        echo "0.0.0.0"
        return
    fi
    local IFS=.
    local parts=()
    read -r -a parts <<< "$core"
    local out=()
    local i val
    for i in 0 1 2 3; do
        val="${parts[$i]:-0}"
        val=$((10#$val))
        if [ "$val" -gt 65535 ]; then
            echo "0.0.0.0"
            return
        fi
        out+=("$val")
    done
    echo "${out[0]}.${out[1]}.${out[2]}.${out[3]}"
}

# Check packaging tools up front so we fail fast before running Godot.
if [ "$want_linux_zip" -eq 1 ] || [ "$want_windows_zip" -eq 1 ] || [ "$want_macos" -eq 1 ]; then
    command -v python3 >/dev/null 2>&1 || { echo "export-release: python3 is required to build zip archives" >&2; exit 1; }
fi
if [ "$want_windows_installer" -eq 1 ]; then
    command -v makensis >/dev/null 2>&1 || {
        echo "export-release: makensis (NSIS) is required to build the Windows installer (install with: sudo apt-get install -y nsis)" >&2
        exit 1
    }
fi

RCODESIGN="${RCODESIGN:-}"
if [ "$want_macos" -eq 1 ]; then
    [ -z "${SKIP_EXPORT:-}" ] || { echo "export-release: the macos target does not support SKIP_EXPORT" >&2; exit 2; }
    [ -n "$RCODESIGN" ] || RCODESIGN="$(command -v rcodesign 2>/dev/null || true)"
    [ -n "$RCODESIGN" ] || [ ! -x "$HOME/.cache/rcodesign/rcodesign" ] || RCODESIGN="$HOME/.cache/rcodesign/rcodesign"
    if [ -z "$RCODESIGN" ] || [ ! -x "$RCODESIGN" ]; then
        echo "export-release: rcodesign (apple-codesign) is required to ad-hoc sign the macOS app (set RCODESIGN=/path/to/rcodesign)" >&2
        echo "  https://github.com/indygreg/apple-platform-rs/releases (apple-codesign-<ver>-x86_64-unknown-linux-musl.tar.gz)" >&2
        exit 3
    fi
    command -v unzip >/dev/null 2>&1 || { echo "export-release: unzip is required to package the macOS app" >&2; exit 1; }
fi

if [ -z "${SKIP_EXPORT:-}" ]; then
    DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"
    [ -x "$DOTNET" ] || DOTNET="$(command -v dotnet)"
    GODOT="${GODOT:-$HOME/.local/bin/godot}"
    if [ ! -x "$GODOT" ]; then
        echo "export-release: Godot binary not found or not executable: $GODOT (set GODOT=...)" >&2
        exit 3
    fi
    export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(readlink -f "$DOTNET")")}"
    export PATH="$DOTNET_ROOT:$PATH"
    # Godot runs "dotnet publish" for the export; stale MSBuild nodes of other builds can hang it here.
    export MSBUILDDISABLENODEREUSE=1

    # "4.7.2.stable.mono.official.ed1daf0bf" -> templates in export_templates/4.7.2.stable.mono/
    full="$("$GODOT" --headless --version 2>/dev/null | tail -n 1)"
    version="$(echo "$full" | cut -d. -f1-5)"
    case "$version" in
        *.mono) ;;
        *) echo "export-release: $GODOT is '$full', not a .NET (mono) build of Godot" >&2; exit 3 ;;
    esac

    templates="${GODOT_TEMPLATES:-$HOME/.local/share/godot/export_templates/$version}"
    required_templates=()
    for p in "${platforms[@]}"; do
        case "$p" in
            linux)
                required_templates+=(linux_release.x86_64 linux_debug.x86_64)
                ;;
            windows)
                # debug/export_console_wrapper=0 in export_presets.cfg, so console wrapper
                # templates (windows_*_x86_64_console.exe) are not required.
                required_templates+=(windows_release_x86_64.exe windows_debug_x86_64.exe)
                ;;
            macos)
                required_templates+=(macos.zip)
                ;;
        esac
    done

    missing=()
    for t in "${required_templates[@]}"; do
        [ -f "$templates/$t" ] || missing+=("$templates/$t")
    done
    if [ ${#missing[@]} -gt 0 ]; then
        echo "export-release: the Godot $version export templates are not installed; missing:" >&2
        for m in "${missing[@]}"; do echo "  $m" >&2; done
        upstream="$(echo "$version" | sed 's/\.stable\.mono$//')"
        echo "export-release: get Godot_v${upstream}-stable_mono_export_templates.tpz from" >&2
        echo "  https://github.com/godotengine/godot/releases/download/${upstream}-stable/Godot_v${upstream}-stable_mono_export_templates.tpz" >&2
        echo "  and unzip its templates/ folder's files into $templates/ (or set GODOT_TEMPLATES)" >&2
        exit 3
    fi
fi

write_play_txt() {
    local platform="$1"
    local out_dir="$2"
    local ver="$3"

    if [ "$platform" = "macos" ]; then
        cat > "$out_dir/PLAY.txt" <<EOF
Performative Mail ($ver) - macOS (Apple Silicon and Intel)
==========================================================

INSTALLING
----------
1. Unzip the download and drag "Performative Mail.app" into your Applications
   folder (or anywhere you like).
2. FIRST LAUNCH: the app is not signed by an Apple developer account and is not
   notarized, so macOS blocks a plain double-click the first time. Either:
   - Right-click (or Control-click) "Performative Mail" -> Open -> Open.
   - If there is no Open button (macOS 15 Sequoia and later): try to open it once,
     then go to System Settings -> Privacy & Security, scroll down to the
     "Performative Mail was blocked" message, click "Open Anyway", and confirm.
   - Or, in Terminal, remove the download quarantine flag:
       xattr -dr com.apple.quarantine "/Applications/Performative Mail.app"
   After the first launch it opens normally.

HOSTING & JOINING A GAME
------------------------
Launching with no arguments opens the Main Menu:
- Host: click Play -> Host Arcade to start a 1-8 player lobby on UDP port
  24565. For friends over the internet, forward UDP 24565 on your router (or
  play over LAN / Tailscale / ZeroTier). You can view/copy the join address
  from the Pause Menu (Esc) -> Invite.
- Join: click Play -> Join and enter ADDRESS or ADDRESS:PORT (port defaults
  to 24565).
- Profile: set your carrier name before joining.

COMMAND-LINE OPTIONS (user flags go after "--")
-----------------------------------------------
  "/Applications/Performative Mail.app/Contents/MacOS/Performative Mail" -- --join=ADDRESS[:PORT]
  ... -- --port=24600   ... -- --solo   ... -- --name=YourName   ... -- --low

Press H in the Lobby for the "How to play" card; Esc opens the Pause Menu.
EOF
    elif [ "$platform" = "linux" ]; then
        cat > "$out_dir/PLAY.txt" <<EOF
Performative Mail ($ver) - Linux x86_64
======================================

LAUNCHING
---------
- AppImage (easiest): download PerformativeMail-$ver-linux-x86_64.AppImage,
  run "chmod +x PerformativeMail-$ver-linux-x86_64.AppImage", then double-click
  or launch it from a terminal. (If FUSE is unavailable, pass
  --appimage-extract-and-run.)
- Portable zip: extract this entire archive and keep PerformativeMail.x86_64,
  PerformativeMail.pck, and data_PerformativeMail_linuxbsd_x86_64/ together in
  the same folder. Run ./PerformativeMail.x86_64; if your extractor dropped
  permissions, run:
    chmod +x PerformativeMail.x86_64

HOSTING & JOINING A GAME
------------------------
Launching with no arguments opens the Main Menu:
- Host: click Play -> Host Arcade to start a 1-8 player lobby on UDP port
  24565. For friends over the internet, forward UDP 24565 on your router (or
  play over LAN / Tailscale / ZeroTier). You can view/copy the join address
  from the Pause Menu (Esc) -> Invite.
- Join: click Play -> Join and enter ADDRESS or ADDRESS:PORT (port defaults
  to 24565).
- Profile: set your carrier name before joining.

COMMAND-LINE OPTIONS (user flags go after "--")
-----------------------------------------------
  ./PerformativeMail.x86_64 -- --join=ADDRESS[:PORT]   Join a host directly
  ./PerformativeMail.x86_64 -- --port=24600            Host on another UDP port
  ./PerformativeMail.x86_64 -- --solo                  Play solo (do not listen)
  ./PerformativeMail.x86_64 -- --name=YourName         Set carrier display name
  ./PerformativeMail.x86_64 -- --low                   Lower graphics for weak GPUs

(The same flags work when passed directly to the .AppImage.)
Press H in the Lobby for the "How to play" card; Esc opens the Pause Menu.
EOF
    else
        cat > "$out_dir/PLAY.txt" <<EOF
Performative Mail ($ver) - Windows x86_64
========================================

LAUNCHING
---------
- Installer (easiest): run PerformativeMail-$ver-windows-x86_64-setup.exe
  (installs per-user with no admin required, adds Start Menu and optional
  Desktop shortcuts; uninstalling keeps your save data under
  %APPDATA%\Godot\app_userdata\Performative Mail\).
- Portable zip: right-click the zip -> Extract All... (do not run from inside
  Windows Explorer's zip preview). Keep PerformativeMail.exe,
  PerformativeMail.pck, and data_PerformativeMail_windows_x86_64\ together in
  the same folder, then double-click PerformativeMail.exe.
- SmartScreen note: the installer and game are unsigned (no code-signing
  certificate). If Windows Defender SmartScreen shows "Windows protected your
  PC", click "More info" -> "Run anyway".

HOSTING & JOINING A GAME
------------------------
Launching with no arguments opens the Main Menu:
- Host: click Play -> Host Arcade to start a 1-8 player lobby on UDP port
  24565. For friends over the internet, forward UDP 24565 on your router (or
  play over LAN / Tailscale / ZeroTier). You can view/copy the join address
  from the Pause Menu (Esc) -> Invite.
- Join: click Play -> Join and enter ADDRESS or ADDRESS:PORT (port defaults
  to 24565).
- Profile: set your carrier name before joining.

COMMAND-LINE OPTIONS (user flags go after "--")
-----------------------------------------------
  PerformativeMail.exe -- --join=ADDRESS[:PORT]   Join a host directly
  PerformativeMail.exe -- --port=24600            Host on another UDP port
  PerformativeMail.exe -- --solo                  Play solo (do not listen)
  PerformativeMail.exe -- --name=YourName         Set carrier display name
  PerformativeMail.exe -- --low                   Lower graphics for weak GPUs

Press H in the Lobby for the "How to play" card; Esc opens the Pause Menu.
EOF
    fi
}

zip_release() {
    local src_dir="$1"
    local top_dir="$2"
    local zip_path="$3"

    python3 - "$src_dir" "$top_dir" "$zip_path" <<'PY'
import os
import shutil
import stat
import sys
import time
import zipfile

src_dir, top_dir, zip_path = sys.argv[1], sys.argv[2], sys.argv[3]
tmp_zip = zip_path + ".tmp"
if os.path.exists(tmp_zip):
    os.remove(tmp_zip)

def mtime_tuple(ts):
    t = time.localtime(ts)
    if t.tm_year < 1980:
        return (1980, 1, 1, 0, 0, 0)
    return (t.tm_year, t.tm_mon, t.tm_mday, t.tm_hour, t.tm_min, t.tm_sec)

def add_dir_entry(zf, arc_dir, mtime, mode=0o755):
    zi = zipfile.ZipInfo(arc_dir.rstrip("/") + "/", date_time=mtime_tuple(mtime))
    zi.create_system = 3  # Unix
    zi.compress_type = zipfile.ZIP_STORED
    zi.external_attr = ((stat.S_IFDIR | (mode & 0o777)) << 16) | 0x10
    zf.writestr(zi, b"")

try:
    with zipfile.ZipFile(tmp_zip, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        add_dir_entry(zf, top_dir, os.stat(src_dir).st_mtime)
        for root, dirs, files in os.walk(src_dir, followlinks=False):
            dirs.sort()
            files.sort()
            rel = os.path.relpath(root, src_dir)
            rel_posix = "" if rel == "." else rel.replace(os.sep, "/")
            arc_root = top_dir if not rel_posix else top_dir + "/" + rel_posix

            keep_dirs = []
            for d in dirs:
                full_d = os.path.join(root, d)
                arc_d = arc_root + "/" + d
                st = os.lstat(full_d)
                if stat.S_ISLNK(st.st_mode):
                    zi = zipfile.ZipInfo(arc_d, date_time=mtime_tuple(st.st_mtime))
                    zi.create_system = 3
                    zi.compress_type = zipfile.ZIP_STORED
                    zi.external_attr = (stat.S_IFLNK | 0o777) << 16
                    zf.writestr(zi, os.readlink(full_d))
                else:
                    add_dir_entry(zf, arc_d, st.st_mtime, st.st_mode)
                    keep_dirs.append(d)
            dirs[:] = keep_dirs

            for name in files:
                full = os.path.join(root, name)
                arc = arc_root + "/" + name
                st = os.lstat(full)
                if stat.S_ISLNK(st.st_mode):
                    zi = zipfile.ZipInfo(arc, date_time=mtime_tuple(st.st_mtime))
                    zi.create_system = 3
                    zi.compress_type = zipfile.ZIP_STORED
                    zi.external_attr = (stat.S_IFLNK | 0o777) << 16
                    zf.writestr(zi, os.readlink(full))
                else:
                    zi = zipfile.ZipInfo.from_file(full, arc)
                    zi.create_system = 3
                    zi.compress_type = zipfile.ZIP_DEFLATED
                    zi.external_attr = (st.st_mode & 0xFFFF) << 16
                    with open(full, "rb") as fp, zf.open(zi, "w") as out:
                        shutil.copyfileobj(fp, out, 1024 * 1024)
    os.replace(tmp_zip, zip_path)
except Exception:
    if os.path.exists(tmp_zip):
        os.remove(tmp_zip)
    raise
PY
}

export_platform() {
    local platform="$1"
    local preset bin_name out_dir data_dir

    case "$platform" in
        linux)
            preset="Linux x86_64"
            bin_name="PerformativeMail.x86_64"
            ;;
        windows)
            preset="Windows x86_64"
            bin_name="PerformativeMail.exe"
            ;;
    esac

    out_dir="release-build/$platform"
    # Godot names the .NET data folder after its own platform id: "linuxbsd" for Linux, "windows".
    if [ "$platform" = linux ]; then data_dir="data_PerformativeMail_linuxbsd_x86_64"; else data_dir="data_PerformativeMail_windows_x86_64"; fi

    if [ -z "${SKIP_EXPORT:-}" ]; then
        echo "== exporting $preset ($release_version)"
        rm -rf "$out_dir"
        mkdir -p "$out_dir"
        "$GODOT" --headless --path . --export-release "$preset" "$out_dir/$bin_name"
    else
        echo "== reusing existing export in $out_dir ($release_version)"
    fi

    if [ "$platform" = "linux" ]; then
        [ -x "$out_dir/$bin_name" ] || { echo "export-release: missing executable $out_dir/$bin_name" >&2; exit 1; }
    else
        [ -f "$out_dir/$bin_name" ] || { echo "export-release: missing $out_dir/$bin_name" >&2; exit 1; }
    fi
    [ -f "$out_dir/PerformativeMail.pck" ] || { echo "export-release: missing $out_dir/PerformativeMail.pck" >&2; exit 1; }
    [ -d "$out_dir/$data_dir" ] || { echo "export-release: missing .NET data folder $out_dir/$data_dir" >&2; exit 1; }

    write_play_txt "$platform" "$out_dir" "$release_version"
}

# Derive a CFBundleVersion-safe a.b.c string (digits and dots only) from the release version.
derive_mac_version() {
    local raw="$1"
    raw="${raw#v}"
    raw="${raw#V}"
    local core="${raw%%[-+]*}"
    if [[ "$core" =~ ^[0-9]+(\.[0-9]+){0,2}$ ]]; then
        echo "$core"
    else
        echo "0.0.0"
    fi
}

# Exports the universal .app with Godot (zip output), sets the bundle version, ad-hoc signs every
# Mach-O in the bundle with rcodesign, and leaves the finished bundle in release-build/macos/.
export_macos() {
    local preset="macOS universal"
    local out_dir="release-build/macos"
    local app_name="Performative Mail.app"
    local stage="release-build/macos-stage"

    echo "== exporting $preset ($release_version)"
    rm -rf "$out_dir" "$stage"
    mkdir -p "$out_dir" "$stage"
    # Godot refuses a universal/arm64 export unless ETC2/ASTC import is on. Enable it only for this
    # export (the other platforms' builds are unchanged) and restore project.godot afterwards.
    local restore_project=0
    if ! grep -q '^textures/vram_compression/import_etc2_astc=true' project.godot; then
        cp project.godot "$stage/project.godot.orig"
        python3 - <<'PY'
import re
s = open("project.godot").read()
if re.search(r"^textures/vram_compression/import_etc2_astc=", s, re.M):
    s = re.sub(r"^textures/vram_compression/import_etc2_astc=.*$", "textures/vram_compression/import_etc2_astc=true", s, flags=re.M)
elif re.search(r"^\[rendering\]\s*$", s, re.M):
    s = re.sub(r"^\[rendering\]\s*$", "[rendering]\n\ntextures/vram_compression/import_etc2_astc=true", s, count=1, flags=re.M)
else:
    s = s.rstrip("\n") + "\n\n[rendering]\n\ntextures/vram_compression/import_etc2_astc=true\n"
open("project.godot", "w").write(s)
PY
        restore_project=1
    fi
    local rc=0
    "$GODOT" --headless --path . --export-release "$preset" "$out_dir/PerformativeMail.zip" || rc=$?
    if [ "$restore_project" -eq 1 ]; then
        cp "$stage/project.godot.orig" project.godot
    fi
    [ "$rc" -eq 0 ] || { echo "export-release: Godot macOS export failed ($rc)" >&2; exit 1; }
    [ -f "$out_dir/PerformativeMail.zip" ] || { echo "export-release: Godot wrote no $out_dir/PerformativeMail.zip" >&2; exit 1; }
    # unzip (not Python) keeps the executable bit on the main binary and dylibs.
    unzip -q "$out_dir/PerformativeMail.zip" -d "$stage/raw"
    rm -f "$out_dir/PerformativeMail.zip"
    [ -d "$stage/raw/$app_name" ] || { echo "export-release: macOS export has no '$app_name' (found: $(ls "$stage/raw"))" >&2; exit 1; }
    python3 - "$stage/raw/$app_name/Contents/Info.plist" "$(derive_mac_version "$release_version")" <<'PY'
import plistlib, sys
path, ver = sys.argv[1], sys.argv[2]
with open(path, "rb") as f:
    pl = plistlib.load(f)
pl["CFBundleShortVersionString"] = ver
pl["CFBundleVersion"] = ver
with open(path, "wb") as f:
    plistlib.dump(pl, f)
PY
    echo "== ad-hoc signing $app_name"
    mkdir -p "$out_dir"
    "$RCODESIGN" sign "$stage/raw/$app_name" "$out_dir/$app_name"
    rm -rf "$stage"

    local app="$out_dir/$app_name"
    local exe="$app/Contents/MacOS/Performative Mail"
    [ -x "$exe" ] || { echo "export-release: missing executable $exe" >&2; exit 1; }
    [ -f "$app/Contents/Info.plist" ] || { echo "export-release: missing $app/Contents/Info.plist" >&2; exit 1; }
    [ -f "$app/Contents/Resources/Performative Mail.pck" ] || { echo "export-release: missing the .pck in $app/Contents/Resources" >&2; exit 1; }
    local arch
    for arch in x86_64 arm64; do
        [ -f "$app/Contents/Resources/data_PerformativeMail_macos_$arch/PerformativeMail.dll" ] \
            || { echo "export-release: missing .NET data folder for $arch in $app/Contents/Resources" >&2; exit 1; }
        [ -f "$app/Contents/Resources/data_PerformativeMail_macos_$arch/libcoreclr.dylib" ] \
            || { echo "export-release: missing libcoreclr.dylib for $arch in $app/Contents/Resources" >&2; exit 1; }
    done
    # The main binary must carry both slices and an (ad-hoc) signature.
    "$RCODESIGN" print-signature-info "$exe" 2>&1 | grep -q 'ADHOC' \
        || { echo "export-release: $exe has no ad-hoc signature" >&2; exit 1; }
    python3 - "$exe" <<'PY'
import struct, sys
with open(sys.argv[1], "rb") as f:
    magic, n = struct.unpack(">II", f.read(8))
    if magic != 0xCAFEBABE:
        sys.exit("export-release: macOS binary is not a universal (fat) Mach-O")
    cpus = set()
    for _ in range(n):
        cpus.add(struct.unpack(">I", f.read(20)[:4])[0])
if cpus != {0x01000007, 0x0100000C}:
    sys.exit("export-release: macOS binary slices are %s, expected x86_64 + arm64" % sorted(hex(c) for c in cpus))
PY
    write_play_txt macos "$out_dir" "$release_version"
    mkdir -p "$out_dir/pkg"
    mv "$app" "$out_dir/pkg/$app_name"
    mv "$out_dir/PLAY.txt" "$out_dir/pkg/PLAY.txt"
}

if [ -z "${SKIP_EXPORT:-}" ]; then
    "$DOTNET" build PerformativeMail.sln -nodeReuse:false -v quiet -nologo -c Release
fi

produced=()

if [ "$need_linux" -eq 1 ]; then
    export_platform linux
    if [ "$want_linux_zip" -eq 1 ]; then
        zip_path="release-build/PerformativeMail-${release_version}-linux-x86_64.zip"
        echo "== packaging $zip_path"
        zip_release "release-build/linux" "PerformativeMail-${release_version}-linux" "$zip_path"
        produced+=("$zip_path")
    fi
    if [ "$want_linux_appimage" -eq 1 ]; then
        appimage_path="release-build/PerformativeMail-${release_version}-linux-x86_64.AppImage"
        echo "== packaging $appimage_path"
        tools/release/appimage.sh "release-build/linux" "$appimage_path"
        produced+=("$appimage_path")
    fi
fi

if [ "$need_windows" -eq 1 ]; then
    export_platform windows
    if [ "$want_windows_zip" -eq 1 ]; then
        zip_path="release-build/PerformativeMail-${release_version}-windows-x86_64.zip"
        echo "== packaging $zip_path"
        zip_release "release-build/windows" "PerformativeMail-${release_version}-windows" "$zip_path"
        produced+=("$zip_path")
    fi
    if [ "$want_windows_installer" -eq 1 ]; then
        setup_path="release-build/PerformativeMail-${release_version}-windows-x86_64-setup.exe"
        vi_version="$(derive_vi_version "$release_version")"
        echo "== packaging $setup_path (VIProductVersion=$vi_version)"
        makensis -V2 \
            "-DVERSION=$release_version" \
            "-DVI_VERSION=$vi_version" \
            "-DSRC=$PWD/release-build/windows" \
            "-DOUT=$PWD/$setup_path" \
            tools/release/installer.nsi
        [ -f "$setup_path" ] || { echo "export-release: makensis wrote no $setup_path" >&2; exit 1; }
        produced+=("$setup_path")
    fi
fi

if [ "$want_macos" -eq 1 ]; then
    export_macos
    zip_path="release-build/PerformativeMail-${release_version}-macos-universal.zip"
    echo "== packaging $zip_path"
    zip_release "release-build/macos/pkg" "PerformativeMail-${release_version}-macos" "$zip_path"
    produced+=("$zip_path")
fi

# Refresh release-build/SHA256SUMS.txt covering all release artifacts for this version.
if command -v sha256sum >/dev/null 2>&1; then
    (
        cd release-build
        shopt -s nullglob
        LC_ALL=C
        artifacts=(
            "PerformativeMail-${release_version}-"*.AppImage
            "PerformativeMail-${release_version}-"*-setup.exe
            "PerformativeMail-${release_version}-"*.zip
        )
        if [ ${#artifacts[@]} -gt 0 ]; then
            sha256sum "${artifacts[@]}" > SHA256SUMS.txt
        fi
    )
fi

echo "Release artifacts:"
for a in "${produced[@]}"; do
    size="$(du -h "$a" | cut -f1)"
    bytes="$(wc -c < "$a" | tr -d ' ')"
    echo "  $a ($size, $bytes bytes)"
done
if [ -f release-build/SHA256SUMS.txt ]; then
    echo "  release-build/SHA256SUMS.txt"
fi
echo "RELEASE EXPORT OK"
