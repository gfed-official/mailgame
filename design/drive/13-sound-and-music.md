# 13 — Sound and Music

How the game sounds, and why each thing sounds the way it does. One idea runs through it: **a small, slightly shabby cartoon band plays the shift, and the post office itself is the percussion.** Songs tell you which part of the shift you are in; effects tell you what just happened. The two must never be mistaken for each other.

## 1. The rules

1. **Every phase has its own song**, with its own key and speed. A player with their eyes shut knows the phase.  
2. **Songs change on the beat, through a lead-in** that belongs to both (§4). Nothing cuts.  
3. **Effects stay out of the band.** The band uses ordinary drums. Stamp, paper, cardboard and counter bell belong to the effects alone.  
4. **Only news has a note in it.** Deliveries, perks and alarms are pitched; the work of the hands (pick up, build, swing) is unpitched, so it never sounds like a wrong note.  
5. **The Post Office's alarm uses a note nothing else uses** (G sharp). It wins over every other alarm.  
6. **Quiet for what is common, loud for what is rare.** What you do is heard in full; what others do, from where they do it, softer; machines deliver in silence.  
7. **Sound never carries news alone.** Every alarm and reward also has its text or banner (chapter 09 §5).

## 2. The songs

| Moment | Song | Speed and length |  
| :-: | :-: | :-: |  
| Prep | Easy stroll: clarinet, banjo, pizzicato | 112 BPM, 1:43 |  
| Delivery | The busy main tune, 20 sections before it comes round | 156 BPM, 4:06 |  
| Raid, and a Free-for-All match | Medieval cartoon battle: low tune, low brass, war drums, heavy bass | 168 BPM, 1:43 |  
| Boss | The raid's big sister, in three parts: arrives, calls for help, rages. Each part loops until the boss moves on | 168 BPM, 2:29 |  
| Payday with the quota met, and a won run | Bright brass swagger | 138 BPM, 0:56 |

The battles are sung about an octave below Delivery: danger sits low. They keep the same keys, so lead-ins and effects still fit.

No song in the Lobby, while an island generates, or once the run is lost: the run's closing sound is the last thing heard. A song left halfway goes on from its next section when it returns, so shifts do not all open with the same bars.

## 3. The effects

Levels are in LUFS (loudest 0.4 s). "Dip" is what the music is multiplied by while the sound plays.

| Group | Level | Dip | Sounds |  
| :-: | :-: | :-: | :-: |  
| Danger | −13 to −16 | 0.35 | Post Office hit, boss calls for help, raid or mega warning, heavy blow winding up and landing, you are down |  
| Reward | −17 to −19 | 0.45 | delivery bell, misdelivery thud, perk, last-seconds clock, quota met, run over, back up, healed, till |  
| Action | −19 to −21 | 0.6 | pick up a parcel, build, remove, repair, chop, mine, dig, pick, mail arrives, refused, mount, ping |  
| Fight | −15 to −24 | none | raid alarm bell, hurt, heartbeat, hammer, hits, shots, cannon, throw, turret, raider falls, construct cracks and breaks, blast, arrow |  
| Detail | −21 to −30 | none | pick up a letter, buttons, bag and map, coins, loot, perk drop glow, footsteps; loops for bike, engine, oars and belts |

- **Deliveries climb.** Deliveries within 4 s of each other step up four bell notes; a stack posted in one press is one bell.  
- **One alarm at a time**, in this order: Post Office, boss's call, warning, blow, wind-up.  
- **Heavy blows tell you when.** The wind-up starts with the enemy's ring on the ground and the slam lands with the blow.  
- **Low health** (under 30%) is a heartbeat, faster the lower it gets.  
- **A raid begins with the town's alarm bell**, a low cast bell struck on every beat of the war drums. It does not dip them: the two are one sound. The light hand bell 15 s before only says raiders are seen, and the horn is kept for a boss calling for help.  
- The clock ticks every 2 s in the last 10 s of Delivery (last 4 s of a Free-for-All match).  
- Fighting never dips the music, or a raid would have none.

## 4. How songs change

| From | To | Lead-in |  
| :-: | :-: | :-: |  
| Prep | Delivery | 7.2 s that speed up from one tempo to the other; only its second half when everyone was ready early |  
| Prep, Delivery, Payday | Raid | War drums, 3 s |  
| Raid, Boss, Delivery | Payday | Relief: the drums fall away, 3 s |  
| Payday | Prep | Wind-down, 4 s |  
| anything else | | Straight over, on the next bar line |

When the clock is about to bring the change, the lead-in starts early enough to land within about half a bar of it. When it comes unannounced, the lead-in starts on the next bar line. While a paused clock or an open exit vote leaves the next phase unknown, nothing starts early.

## 5. In code

- `src/Client/Audio/MusicDirector.cs` picks the song and the moment, and `SoundDirector.cs` turns server events and the player's own state into sounds, by the table in `SoundTable.cs`. None of them knows Godot; tests drive them directly.  
- `src/Client/Presentation/GameAudio.cs` plays what they decide. It belongs to `Boot`, not to the screen, so a song survives a new island and menus click without a session. No audio on a headless client or the dedicated server.  
- Every music file opens 0.1 s before its first beat and rings on 1 s after its last. The next file is started that 0.1 s early, silent, and comes up on the beat, so neither the frame rate nor a loop point is heard.  
- Buses: `Music` and `Sfx` into `Master`, which has a limiter. Settings has a volume for each (chapter 09 §2.12).  
- Checked on every pull request: unit tests play every event to `SoundDirector` and measure every effect's file against its group's loudness; a play test (`--audio-check`, `src/App/AudioCheckDriver.cs`) records a short shift and finds the songs in it, on the beat.  
- To change, add or remake a sound or song, follow the steps in `tools/audio/README.md`.
