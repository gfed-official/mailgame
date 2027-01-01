# Performative Mail

A first-person co-op game for 1 to 8 players: run a post office, automate deliveries, survive raids, meet a rising quota. Godot 4.7.2 (.NET edition), C# 12, .NET 8.

## Where to look

- `design/drive/`: the spec. Start with `00-readme.md`. `12-milestones.md` is the roadmap, `10-content-tables.md` lists the content.
- `PROGRESS.md`: what is built and why, as numbered sections and numbered design choices. It is about 775 KB, so search it instead of reading it whole. Some older unchecked boxes were built later; check the code before trusting one.
- `RELEASING.md`: how a version tag becomes downloads.

## Layout

- `src/Sim`: all game rules, in plain C# with no Godot references. It must stay deterministic: 30 ticks a second, seeded random streams, whole-number money.
- `src/Server`: runs the sim and sends state to clients. The server decides everything; clients only ask.
- `src/Client`: prediction, drawing, UI, input.
- `src/App`: startup, menus, the automated play-throughs (`SmokeDriver*`) and screenshot runs (`*ShotDriver`).
- `content/`: items, perks, enemies, shop and balance as JSON. Change numbers here, not in code.
- `tests/Sim.Tests`, `tests/Net.Tests`: xUnit tests. Reuse the shared helpers in `TestContent.cs`; a test fails if you copy one.

## Commands

```
dotnet build PerformativeMail.sln -nodeReuse:false
dotnet test tests/Sim.Tests -nodeReuse:false --filter "ExitTests"   # one class while working
tools/ci.sh content    # content, asset licences and PROGRESS.md numbering
tools/ci.sh test       # all tests, several minutes
tools/ci.sh smoke      # plays the game headless; needs Godot
godot --path .         # play; run `godot --headless --path . --import` once on a fresh clone
```

`tools/ci.sh` with no stage runs content, test and smoke. CI runs those and also exports the dedicated server. Scripts need bash. Playtest flags (skip to a shift, force a raid, free money) are under "Commands" at the end of `PROGRESS.md`.

## Every code path needs a test

Every path in the code must be testable, and a change is not done until each path it adds or alters is covered, including failures, refusals and edge cases. Use at least one of these, and prefer an automated test in CI plus a play test for anything a player sees or hears:

- **Unit test** (`tests/Sim.Tests`): game rules and numbers.
- **Integration test** (`tests/Net.Tests`): server and client together, messages, client logic.
- **Play test** (`src/App`): the real game in Godot. Extend `SmokeDriver*`, which CI runs, for behaviour; add or extend a `*ShotDriver` for how something looks.

If a path can't be tested, restructure it so it can: move the logic out of the Godot node into plain C#, or pass in the clock, files or network. A bug fix needs a test that fails without the fix. Never skip, delete or loosen a test to get CI green. In the PR, say which test covers each new path and name anything left uncovered.

CI's "Coverage report" lists the new lines no test runs; it warns and does not block. Locally: `tools/coverage/run.sh unit` (or `integration`, `play`), commit, then `python3 tools/coverage/report.py --base origin/main`.

## When you change something

- Rebuild before starting Godot; it loads the last compiled code.
- Warnings are errors.
- Changed a network message? Update `Protocol.Schema` in `src/Sim/Net/Messages.cs` and the pinned values in `WireGoldenTests`.
- A change to messages or `content/` stops older builds from joining. Say so in the PR.
- Changed behaviour or numbers? Update the matching chapter in `design/drive/`, and log owner decisions in `design/drive/SOURCE.md`.
- Finished a feature? Add the next numbered section, and any design choice, at the end of their lists in `PROGRESS.md`. After merging main, run `tools/check-progress.sh` to catch duplicate numbers.
- Changing, adding or removing a sound or song? Follow `tools/audio/README.md`.
- New asset? Add its row to `assets/LICENSES.md`. Shipped assets are CC0 only, with a narrow exception for AI-made models cleaned up in Blender.
- Code that runs every tick should not allocate memory; several tests check for zero bytes. Put such a test in a nested class with `[Collection(ZeroAllocationCollection.Name)]`, so other tests cannot upset the count.

## Known traps

- On Windows, clone with `core.autocrlf=false`; converted line endings break some tests.
- `FfaCombatTests.NonFfaModes_FriendlyFireRemainsOff…(mode: Daily)` uses today's daily map and fails on some dates. Check whether it also fails on `main` before blaming your change.
