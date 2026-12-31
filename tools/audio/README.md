# Making the music and sounds

Everything under `assets/audio/` is made by these scripts; the rules they follow are `design/drive/13-sound-and-music.md`. Nothing here ships.

- `music.js`: the songs and lead-ins as [Strudel](https://strudel.cc) patterns. Edit a tune here.
- `events.mjs`: turns the patterns into a list of notes. `render.py`: plays the notes with FluidSynth and mixes one `.ogg` per song.
- `sfx.py`: synthesises every effect from scratch. `levels.py`: sets each to its group's loudness.

```
cd tools/audio && npm install
node events.mjs music.js /tmp/events.json
python3 render.py /tmp/events.json ../../assets/audio/music raid     # leave the names out for all of them
mkdir -p /tmp/raw && python3 sfx.py /tmp/raw && python3 levels.py /tmp/raw /tmp/levelled      # then copy what you changed
```

Needs `node`, `ffmpeg`, `fluidsynth` with `/usr/share/sounds/sf2/FluidR3_GM.sf2` (`apt install fluidsynth fluid-soundfont-gm`), and Python with `numpy`, `scipy`, `mido`.

- A new length, tempo or section count must also go in `MusicDirector.Tracks`; `render.py` prints them.
- `build clock deliver hammer letter mail_in misdeliver parcel perk po_damaged quota_met raid_horn refused run_over slam turret ui windup` ship as the takes the team approved. Their noise is random, so a new run sounds alike but is not the same file: copy only what you meant to change.
- A new looping effect needs `edit/loop_mode=2` in its `.import` file.

## Instruments

The songs are played on the FluidR3 GM SoundFont, Copyright © 2000-2002, 2008 Frank Wen, © 2008 Toby Smithe, released under the MIT licence. The SoundFont itself is not in this repository or the game, only the recordings played on it. Players see the credit and licence on the Main Menu's Credits screen (`src/Client/Menu/Credits.cs`).
