# Changing the music and sounds

Everything in `assets/audio/` is made by the scripts here, so change the script and remake the file; don't edit a `.wav` or `.ogg` by hand. Read `design/drive/13-sound-and-music.md` first: it says what plays when and which rules keep the sounds apart from the music.

| To change | Edit |
| --- | --- |
| how an effect sounds | its `S['name']=` line in `sfx.py` |
| how loud an effect is | its group in `levels.py` |
| a tune, its instruments or its sections | `music.js` |
| how loud a song is | `FULL` in `render.py` |
| when an effect plays | `src/Client/Audio/SoundDirector.cs` |
| how often it may repeat, its random pitch, how far it dips the music | `src/Client/Audio/SoundTable.cs` |
| when songs change | `src/Client/Audio/MusicDirector.cs` |

## Set up once

Linux, or WSL on Windows:

```
sudo apt install fluidsynth fluid-soundfont-gm ffmpeg nodejs npm python3-numpy python3-scipy
pip install mido
export GODOT=/path/to/godot        # the 4.7.2 .NET build; not needed if it is ~/.local/bin/godot
```

If the SoundFont is not at `/usr/share/sounds/sf2/FluidR3_GM.sf2`, set `SOUNDFONT` to it. Effects need only Python and `ffmpeg`.

## Change an effect

1. Find its name in `SoundTable.cs`. A sound with several takes has one file each: `hit_1`, `hit_2`, `hit_3`.
2. Edit its `S['name']=` line in `sfx.py`. Build it from the helpers at the top (`paper`, `card`, `wood`, `bell`, `thud`, `whoosh`), so it sounds like the rest of the game. `mix((0.1, sound, 0.5), …)` means "start at 0.1 s, at half volume".
3. Remake it: `tools/audio/make.sh sfx hit`. This prints its loudness next to the target. A very short sound may stop a little under.
4. Check and listen, as below.

Name only what you changed. The noise in the effects is random, so remaking one you didn't touch replaces a sound the team has approved with a slightly different one.

## Add an effect

1. Add an `S['name']=` line at the **end** of the list in `sfx.py`, just before `for k,x in LOOP.items()`. Earlier, it would shift the random noise of every sound after it. For a loop, add `name_loop` to `LOOP` instead.
2. Add the name to a group in `levels.py`.
3. Add a row to `SoundTable.All` in `SoundTable.cs`, with `Variants:` if it has several takes. A loop goes in `SoundTable.Loops`, and is played from `GameAudio.Loops`.
4. Play it from `SoundDirector.cs`: a server event in `Heard`, a refused request in `Answered`, something read every frame in `Frame`. `By(...)` plays the player's own in full and others' from where they stand; `At(...)` plays it at a place; `Play(new SoundCue("name"))` plays it for everyone alike.
5. `tools/audio/make.sh sfx name` also adds its row to `assets/LICENSES.md`.
6. Add it to the table in `13-sound-and-music.md` §3.

To remove an effect, undo each of these and delete its `.wav`, its `.wav.import` and its ledger row.

## Change a song

1. Edit it in `music.js`. A section is `sec(name, instruments, chords, tune)`: eight bars separated by `|`, eight steps in each, `~` for a rest, `@2` to hold a note for two steps. The songs are [Strudel](https://strudel.cc) patterns, and the site has a guide to the notation.
2. Remake it: `tools/audio/make.sh music raid`. Names: `prep delivery raid boss payday`, and the lead-ins `leadin wardrums relief winddown`.
3. If it prints a NOTE about the length, or you changed the tempo or the number of sections, update that song's row in `MusicDirector.Tracks`. `Openings` lists the sections a lead-in may land on.
4. Check and listen, as below.

Keep in mind:

- Write original tunes. Never copy a melody from a song or another game.
- Keep each song's key (Prep D, Delivery and Payday G, Raid and Boss D minor), or the lead-ins and the pitched effects clash with it.
- A lead-in speeds up or slows down between its two songs, so a new tempo also changes the lead-ins on both sides of that song. `raid_bell` in `sfx.py` is timed to the beats of `wardrums`.
- The boss song's sections carry a `stage`. Their counts are in `MusicDirector.Region`.

## Check it

```
dotnet build PerformativeMail.sln -nodeReuse:false
dotnet test tests/Net.Tests -nodeReuse:false --filter "SoundDirector|SoundFile|MusicDirector"
godot --headless --path . -- --audio-check
tools/ci.sh content
```

These fail when:

- a sound has no file, a file has no sound, or a song's length differs from its row in `MusicDirector.Tracks`;
- an event does not make its sound, or nothing makes a sound that is in the table. **A new sound needs a line in `EveryEvent_MakesItsSound_AndEverySoundHasItsEvent`** (`tests/Net.Tests/SoundDirectorTests.cs`);
- an effect is silent, clips, or is not as loud as its group in `levels.py` (`SoundFileTests`);
- `--audio-check`, a play test of about 30 seconds that needs no speakers, does not find the songs, the raid bell and a few effects in a recording of a short shift, or finds a song off the beat, clipping or silent. `tools/smoke.sh` runs it too, so every pull request does.

**Someone has to listen.** An AI agent can't hear the result, so say that plainly and give the person the new file to play, with the old one beside it (`git show HEAD:assets/audio/sfx/hit_1.wav > old.wav`). Then have them try it in a round: a sound that is fine alone can still clash with the music.

Commit the script, the `.wav` or `.ogg`, its `.import` file and the ledger row together.

## What the scripts do

- `make.sh` runs the others and copies only what you named.
- `sfx.py` synthesises every effect from scratch; `levels.py` sets each to its group's loudness.
- `events.mjs` turns `music.js` into a list of notes; `render.py` plays them with FluidSynth and mixes one `.ogg` per song.

Every song file opens 0.1 s before its first beat and rings on 1 s after its last, and the game relies on both. `render.py` takes care of it.

## Instruments

The songs are played on the FluidR3 GM SoundFont, Copyright © 2000-2002, 2008 Frank Wen, © 2008 Toby Smithe, released under the MIT licence. The SoundFont itself is not in this repository or the game, only the recordings played on it. Players see the credit and licence on the Main Menu's Credits screen (`src/Client/Menu/Credits.cs`). Anything else you add from outside must be CC0 (`assets/LICENSES.md`).
