#!/usr/bin/env bash
# Remakes the named sounds or songs and puts them in assets/audio (see README.md beside this file).
#   tools/audio/make.sh sfx NAME...      effects from sfx.py; "hit" remakes hit_1, hit_2, hit_3
#   tools/audio/make.sh music NAME...    songs and lead-ins from music.js
# Adds a ledger row for a new file, and runs the Godot import when GODOT is set (or ~/.local/bin/godot exists).
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"; root="$(cd "$here/../.." && pwd)"
kind="${1:-}"; shift || true
if [ $# -eq 0 ] || { [ "$kind" != sfx ] && [ "$kind" != music ]; }; then sed -n '2,5p' "$0" | cut -c3-; exit 2; fi
work="$(mktemp -d)"; trap 'rm -rf "$work"' EXIT
files=()

if [ "$kind" = sfx ]; then
    mkdir "$work/raw" "$work/out"
    python3 "$here/sfx.py" "$work/raw"
    names=()
    for name in "$@"; do
        if [ -f "$work/raw/$name.wav" ]; then names+=("$name")
        elif [ -f "$work/raw/${name}_1.wav" ]; then for f in "$work/raw/${name}"_[0-9].wav; do names+=("$(basename "$f" .wav)"); done
        else echo "make: sfx.py makes no '$name'" >&2; exit 1; fi
    done
    python3 "$here/levels.py" "$work/raw" "$work/out" "${names[@]}"
    for name in "${names[@]}"; do cp "$work/out/$name.wav" "$root/assets/audio/sfx/"; files+=("assets/audio/sfx/$name.wav"); done
else
    [ -d "$here/node_modules/@strudel/mini" ] || (cd "$here" && npm install --no-package-lock --no-audit --no-fund --silent)
    (cd "$here" && node events.mjs music.js "$work/events.json" > "$work/log" 2>&1) || { cat "$work/log" >&2; exit 1; }
    mkdir "$work/out"
    python3 "$here/render.py" "$work/events.json" "$work/out" "$@"
    for name in "$@"; do
        cp "$work/out/$name.ogg" "$root/assets/audio/music/"; files+=("assets/audio/music/$name.ogg")
        # The game switches songs by this table, so a wrong length is heard as a stumble.
        length="$(python3 -c 'import json,sys; print(round(json.load(open(sys.argv[1]))[sys.argv[2]]["seconds"],4))' "$work/events.json" "$name")"
        grep -q "File = \"$name\", Length = $length\b" "$root/src/Client/Audio/MusicDirector.cs" ||
            echo "NOTE: $name is now $length s long; put that in MusicDirector.Tracks (src/Client/Audio/MusicDirector.cs)"
    done
fi

for f in "${files[@]}"; do
    grep -qF "| \`$f\` |" "$root/assets/LICENSES.md" && continue
    if [ "$kind" = sfx ]; then
        echo "| \`$f\` | audio (WAV; sound effect) | synthesised by \`tools/audio/sfx.py\` for this repo | Performative Mail project | CC0-1.0 | levelled by \`tools/audio/levels.py\` | no |"
    else
        echo "| \`$f\` | audio (OGG; song) | composed in Strudel for this repo and rendered by \`tools/audio/render.py\` | Performative Mail project | CC0-1.0 | original tune; instruments played with the FluidR3 GM SoundFont, Copyright (c) 2000-2002, 2008 Frank Wen, (c) 2008 Toby Smithe, MIT licence (\`tools/audio/README.md\`) | no |"
    fi >> "$root/assets/LICENSES.md"
    echo "added a ledger row for $f"
done

godot="${GODOT:-$HOME/.local/bin/godot}"
if [ -x "$godot" ]; then
    "$godot" --headless --path "$root" --import > "$work/import" 2>&1 || { tail -5 "$work/import" >&2; exit 1; }
    for f in "${files[@]}"; do
        case "$f" in *_loop.wav) # a loop must say so in its import settings, and be imported once more
            if grep -q '^edit/loop_mode=0' "$root/$f.import"; then
                sed -i 's#^edit/loop_mode=0#edit/loop_mode=2#' "$root/$f.import"
                "$godot" --headless --path "$root" --import > "$work/import" 2>&1
            fi ;;
        esac
    done
else
    echo "NOTE: no Godot found, so nothing was imported. Set GODOT and run this again, or open the project in the editor, before you commit."
fi
printf 'made %s\n' "${files[@]}"
