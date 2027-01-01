#!/usr/bin/env bash
# Builds the solution and runs the Godot headless smoke three times: the full run (spawn -> pickup ->
# deliver -> wallet -> ... -> results), the raid playtest (--shift=2 --no-quota --raid
# --playtest-package), and the debug world (--debug-world).
# Exits 0 only if the game printed "SMOKE OK" each time and leaked nothing on its way out, and then
# a bot played the generated Small Island town (doc 02) of the same seed to "BOT OK", and one the Large Island,
# and a captain sailed the Large Island's far-town boat route, and a short shift was recorded and its music and sounds
# found in the recording (--audio-check), and a bot played on a dedicated server (--server).
set -euo pipefail
cd "$(dirname "$0")/.."

DOTNET="${DOTNET:-$HOME/.dotnet/dotnet}"
GODOT="${GODOT:-$HOME/.local/bin/godot}"
SEED="${1:-1}"

# Godot finds the .NET runtime through `dotnet` on PATH or DOTNET_ROOT; make sure it can.
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$(readlink -f "$DOTNET")")}"
export PATH="$DOTNET_ROOT:$PATH"

[ -n "${SKIP_BUILD:-}" ] || "$DOTNET" build PerformativeMail.sln -nodeReuse:false -v quiet -nologo
# The content the game is about to boot with must pass the validator CI runs (doc 07 §6).
"$DOTNET" tools/ContentValidator/bin/Debug/net8.0/ContentValidator.dll content
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
# A profile file of its own: the smoke checks that the run's XP is saved, never the player's real profile.
profile="$work/profile.json"

# run_smoke <log> <godot user args...>: one headless run that must exit 0, print "SMOKE OK" and
# leave nothing behind at exit (nit 16).
run_smoke() {
    local log="$1" status
    shift
    set +e
    timeout 300 "$GODOT" --headless --path . -- --smoke "--seed=$SEED" "$@" 2>&1 | tee "$log"
    status=${PIPESTATUS[0]}
    set -e
    if [ "$status" -ne 0 ]; then
        echo "smoke: godot exited with $status ($*)" >&2
        exit "$status"
    fi
    grep -q "^SMOKE OK$" "$log" || { echo "smoke: no SMOKE OK line ($*)" >&2; exit 1; }
    if grep -q "leaked at exit" "$log"; then
        echo "smoke: objects leaked at exit ($*)" >&2
        exit 1
    fi
}

run_smoke "$work/log" "--profile=$profile"
grep -q '"rankXp": [1-9]' "$profile" || { echo "smoke: no XP in the saved profile $profile" >&2; exit 1; }

# The raid playtest (nits 13 and 18): the run starts at shift 2, its raid comes at once and is
# fought through the real HUD, with the packages --playtest-package hands out and the hammer,
# and the missed quota does not end the run.
run_smoke "$work/log-playtest" "--profile=$work/profile-playtest.json" --shift=2 --no-quota --raid --playtest-package
grep -q "^\[smoke\] playtest: run started at shift 2" "$work/log-playtest" || { echo "smoke: the raid playtest did not run" >&2; exit 1; }
# The Post Office's HP (doc 05 §5): a blow seen on the HUD, mending in the next Prep.
grep -q "^\[smoke\] post office: a blow of 120" "$work/log-playtest" || { echo "smoke: no blow on the Post Office was seen" >&2; exit 1; }
# A ruin rebuilt in Prep (doc 05 §5): a wall broken in shift 2's Delivery, back in shift 3's Prep for half its cost through the prompt.
grep -q "^\[smoke\] ruin: the Wooden Wall broken in shift 2's Delivery rebuilt in shift 3's Prep" "$work/log-playtest" || { echo "smoke: no ruin was rebuilt in Prep" >&2; exit 1; }
# Postage Stamps and Cursed Mail (doc 01 §6, doc 05 §6): the stamp set in the Lobby, a cursed letter's mini-raid at the wrong mailbox.
grep -q "^\[smoke\] stamps: Cursed Mail set in the Lobby" "$work/log-playtest" || { echo "smoke: the Cursed Mail stamp was not set in the Lobby" >&2; exit 1; }
grep -q "^\[smoke\] cursed mail: a cursed Letter put in the wrong mailbox" "$work/log-playtest" || { echo "smoke: no cursed letter brought a mini-raid" >&2; exit 1; }
# Doc 10 §3's Extended Forecast (design choice 176): bought by its card, the coming Delivery's mail by street in the feed.
grep -q "^\[smoke\] shop: the Extended Forecast bought by its card" "$work/log" || { echo "smoke: the Extended Forecast was not bought at the counter" >&2; exit 1; }
# Apple Watch blueprint & corner minimap (design choice 237): bought by its card, minimap visible with houses and centred local arrow.
grep -q "^\[smoke\] watch: Blueprint: Apple Watch bought, minimap visible" "$work/log" || { echo "smoke: the Apple Watch blueprint / minimap was not checked" >&2; exit 1; }
# Doc 09 §2.9 (design choice 177): the Payday card's mail forecast for the next shift.
grep -q "^\[smoke\] payday: the card's mail forecast \"Mail next shift: ~" "$work/log" || { echo "smoke: no Payday card had the next shift's mail forecast" >&2; exit 1; }
# The Repair Hammer (doc 05 §4): the rebuilt wall hurt and mended through the HUD, for a Log.
grep -q "^\[smoke\] repair: the Wooden Wall mended" "$work/log-playtest" || { echo "smoke: no wall was mended with the Repair Hammer" >&2; exit 1; }
# Enemy perk drops (Evan 2026-12-06, doc 01 §4): glowing pickup drawn, walked over with HUD toast, both standalone and from Shift 2's guaranteed first raid wave.
grep -q "^\[smoke\] perk drop: .* glowing pickup drawn, picked up on foot, toast " "$work/log" || { echo "smoke: no enemy perk drop was drawn and picked up" >&2; exit 1; }
grep -q "^\[smoke\] playtest: .* raid dropped [1-9].* picked up on foot" "$work/log-playtest" || { echo "smoke: shift 2 raid dropped no perk pickup" >&2; exit 1; }
# Build mode (doc 09 §2.7): the full run builds by hand with what the land gave.
grep -q "^\[smoke\] build: a Wooden Wall and a Chest built" "$work/log" || { echo "smoke: nothing was built in Build mode" >&2; exit 1; }
grep -q "^\[smoke\] belts: a line of 5 Conveyor Belts dragged" "$work/log" || { echo "smoke: no belt was dragged out" >&2; exit 1; }
grep -q "^\[smoke\] street belt: a Conveyor Belt built across the street" "$work/log" || { echo "smoke: no ground belt was built across the street" >&2; exit 1; }
# Doc 07 §5's belt far rendering (design choice 194): the line far from 100 m up, near again at the eyes.
grep -q "^\[smoke\] belts: far rendering:" "$work/log" || { echo "smoke: the belt's far rendering was not checked" >&2; exit 1; }
grep -q "^\[smoke\] outfeed: two belts dragged north" "$work/log" || { echo "smoke: the Intake's outfeed fed no belt" >&2; exit 1; }
grep -q "^\[smoke\] splitter: built at" "$work/log" || { echo "smoke: no Splitter was built" >&2; exit 1; }
grep -q "^\[smoke\] belt ramps: 2-level line built and linked at col [0-9]*, host walked up to level 2" "$work/log" || { echo "smoke: 2-level belt ramp line and walking up to level 2 were not checked" >&2; exit 1; }
# Hot reload (doc 07 §6): a changed number taken at once, a broken file turned away, the files back.
grep -q "^\[smoke\] hot reload: walk speed" "$work/log" || { echo "smoke: the content was not hot reloaded" >&2; exit 1; }
# The starting kit (doc 03 §4.4): the Land kit in the pockets, the team's in the chest and by the counter.
grep -q "^\[smoke\] kit: the Land kit" "$work/log" || { echo "smoke: the starting kit was not handed out" >&2; exit 1; }
# The host's world in the Lobby (doc 06 §5): over to the seed's island, a new seed, and back.
grep -q "^\[smoke\] world: Test Street, then Small Island" "$work/log" || { echo "smoke: the host did not switch the world in the Lobby" >&2; exit 1; }
# The map (doc 09 §2.6): up with mail in the hotbar, the route to its house drawn.
grep -q "^\[smoke\] map: up with mail" "$work/log" || { echo "smoke: the map was not shown with a route" >&2; exit 1; }
# The shop's first blueprint (doc 10 §3 bp_defense): bought in shift 2 and built with.
# Doc 10 §4.1 Local Knowledge: the teal marker names the mailbox of the mail in hand.
grep -q "^\[smoke\] local knowledge: the teal marker points to the mail's mailbox" "$work/log" || { echo "smoke: the Local Knowledge marker was not seen" >&2; exit 1; }
grep -q "^\[smoke\] fortify: Blueprint: Fortify bought" "$work/log" || { echo "smoke: the Fortify blueprint was not bought and built with" >&2; exit 1; }
grep -q "^\[smoke\] fortify: .*, a Stone Wall (800 HP" "$work/log" || { echo "smoke: no Stone Wall was built with the Fortify blueprint" >&2; exit 1; }
# Healing (doc 05 §1.1): a Bandage at once, Berries over their seconds, the health bar following.
grep -q "^\[smoke\] heal: a Bandage gave" "$work/log" || { echo "smoke: healing with a Bandage and Berries was not checked" >&2; exit 1; }
# The Gate and the Alarm Post (doc 05 §4): built, walked through, and ringing in the shift's raid.
grep -q "^\[smoke\] defences: a Gate built" "$work/log" || { echo "smoke: no Gate and Alarm Post were built" >&2; exit 1; }
# The bike (doc 04 §3.1): the Land kit's (the card sells a lone carrier no second), got on through its prompt,
# ridden at road speed, its rack opened, got off.
grep -q "^\[smoke\] bike: the Land kit's, ridden" "$work/log" || { echo "smoke: the kit's bike was not ridden" >&2; exit 1; }
# The sea path (doc 04 §3.3): a Pier built from the beach, a Rowboat placed, rowed and left from the pier.
grep -q "^\[smoke\] boats: a Pier built" "$work/log" || { echo "smoke: no Pier and Rowboat in the smoke" >&2; exit 1; }
grep -q "^\[smoke\] boats: a Small Port built" "$work/log" || { echo "smoke: no Small Port and Motor Boat in the smoke" >&2; exit 1; }

# The Wall Breaker (doc 05 §2) at a wall, not the carrier (0abedd1 nit b): the blast on the wall, the fireball drawn there.
grep -q "^\[smoke\] combat: a wall breaker ran at a wooden wall [0-9.]* m before the host and went off against it" "$work/log" || { echo "smoke: no wall breaker went off at a wall" >&2; exit 1; }

# The Balloon (doc 05 §2): flown to a depot, drawn aloft, its bomb drawn falling on it.
grep -q "^\[smoke\] combat: a balloon flew to a depot" "$work/log" || { echo "smoke: no balloon bombed a depot" >&2; exit 1; }
grep -q "^\[smoke\] slingshot: a Stone loosed at the balloon" "$work/log" || { echo "smoke: no Stone from the Slingshot struck the balloon" >&2; exit 1; }

# The Tank (doc 05 §2): a wooden wall in its way shoved a tile on, the feed saying so.
grep -q "^\[smoke\] combat: an iron tank shoved a wooden wall a tile on" "$work/log" || { echo "smoke: no tank shoved a wall" >&2; exit 1; }

# The debug world (design choice 119): the showcase map, every station built and running, the mail
# going through each of them, its toggles, bookmarks, free camera and time scale.
run_smoke "$work/log-debug" "--profile=$work/profile-debug.json" --debug-world
grep -q "^\[smoke\] debug world: every station ran" "$work/log-debug" || { echo "smoke: mail did not go through every station of the debug world" >&2; exit 1; }
grep -q "^\[smoke\] debug world: the broken Stone Wall left its ruin" "$work/log-debug" || { echo "smoke: no ruin was left and cleared in the debug world" >&2; exit 1; }
grep -q "^\[smoke\] debug world: 11 bookmarks" "$work/log-debug" || { echo "smoke: the debug world's bookmarks were not checked" >&2; exit 1; }
grep -q "^\[smoke\] debug world: the turret operated by hand" "$work/log-debug" || { echo "smoke: the debug world's turret was not operated by hand" >&2; exit 1; }

# The generated Small Island town (doc 02): twenty seeds make valid towns (SeedViewer), and a bot
# plays the smoke seed's town for 25 s, the client building it from the seed and checking its hash.
"$DOTNET" tools/SeedViewer/bin/Debug/net8.0/SeedViewer.dll 1-20 > "$work/seeds" || { cat "$work/seeds"; echo "smoke: a seed made no valid town" >&2; exit 1; }
set +e
timeout 120 "$GODOT" --headless --path . -- --bot --solo --world=island "--seed=$SEED" --quit-after=25 "--profile=$work/profile-island.json" 2>&1 | tee "$work/log-island"
status=${PIPESTATUS[0]}
set -e
[ "$status" -eq 0 ] || { echo "smoke: the bot on the generated town exited with $status" >&2; exit "$status"; }
grep -q "^BOT OK$" "$work/log-island" || { echo "smoke: the bot on the generated town did not finish OK" >&2; exit 1; }
grep -q "on Small Island #$SEED" "$work/log-island" || { echo "smoke: the bot did not play on the generated town" >&2; exit 1; }
grep -q "leaked at exit" "$work/log-island" && { echo "smoke: objects leaked at exit (island bot)" >&2; exit 1; }
echo "island OK"

# The Large Island (doc 02 §1, doc 12 M4): twenty seeds validate (the 100-seed run is LargeIslandTests), and a bot
# plays a seed's island over loopback, the client building it — inlet, towns, ferry lane — from the seed.
"$DOTNET" tools/SeedViewer/bin/Debug/net8.0/SeedViewer.dll 1-20 --large > "$work/seeds-large" || { cat "$work/seeds-large"; echo "smoke: a seed made no valid Large Island" >&2; exit 1; }
set +e
timeout 120 "$GODOT" --headless --path . -- --bot --solo --world=large "--seed=$SEED" --quit-after=25 "--profile=$work/profile-large.json" 2>&1 | tee "$work/log-large"
status=${PIPESTATUS[0]}
set -e
[ "$status" -eq 0 ] || { echo "smoke: the bot on the Large Island exited with $status" >&2; exit "$status"; }
grep -q "^BOT OK$" "$work/log-large" || { echo "smoke: the bot on the Large Island did not finish OK" >&2; exit 1; }
grep -q "on Large Island #$SEED" "$work/log-large" || { echo "smoke: the bot did not play on the Large Island" >&2; exit 1; }
grep -q "leaked at exit" "$work/log-large" && { echo "smoke: objects leaked at exit (Large Island bot)" >&2; exit 1; }
echo "large island OK"

# Doc 11 §4 "Motorboat to second town" (design choice 175): on the Large Island the captain of a Small Port in the Post
# Office's town sails a crate to the far town's Business Dock and lies in the team's second port there, whose inserter
# takes the town's letters out; the client follows the boat, the console and the feed say so.
run_smoke "$work/log-boat-route" "--profile=$work/profile-boat-route.json" --world=large --shift=4 --boat-route
grep -q "^\[smoke\] boat route: the captain sailed the crate to" "$work/log-boat-route" || { echo "smoke: the boat route to the far town was not sailed" >&2; exit 1; }
grep -q "^\[smoke\] boat route: the Payday card of shift 4 on the Large Island lies inside the screen" "$work/log-boat-route" || { echo "smoke: the Large Island's Payday card was not checked" >&2; exit 1; }
echo "boat route OK"


# Sound (doc 13): a short shift played in real time and recorded, every song found in it on the beat.
set +e
timeout 120 "$GODOT" --headless --path . -- --audio-check 2>&1 | tee "$work/log-audio"
status=${PIPESTATUS[0]}
set -e
[ "$status" -eq 0 ] || { echo "smoke: the audio check exited with $status" >&2; exit "$status"; }
grep -q "^AUDIO OK$" "$work/log-audio" || { echo "smoke: no AUDIO OK line" >&2; exit 1; }
grep -q "leaked at exit" "$work/log-audio" && { echo "smoke: objects leaked at exit (audio check)" >&2; exit 1; }
echo "audio OK"

# The dedicated server (doc 07 §3, doc 06 §6, doc 12 M5): its own script, which CI also runs against the exported binary.
SKIP_BUILD=1 tools/dedicated-smoke.sh "$SEED"
