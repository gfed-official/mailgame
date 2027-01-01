# Performative Mail — build progress

From-scratch build on `fable52/blank`. The spec is `design/drive/` (chapters 00–12). This file tracks
what exists, what is next, and every place the docs were silent and a choice was made.

New "### N." sections and design choices go at the end of their list. Git merges this file with
`merge=union`, so after merging main run `tools/check-progress.sh` and renumber the later duplicate it names.

## Starting point

- Branch root commit `66c56ab` contains only `design/drive/*.md`. No code, no project, no content.

## Target: M0 — Foundation (doc 12)

Netcode, movement, hand delivery on a fixed map. Standing rule: rough playable first, harden later.

### Rough playable loop (first goal)

- [x] Solution skeleton: `PerformativeMail.Sim` (plain C#, no Godot), Server, Client, App, xUnit tests
- [x] Content as data (`content/`): mail kinds, mix, destinations, containers, balance, test map
- [x] Sim: 30 Hz tick, player movement + tile collision, grid containers, mail spawn into Intake,
      mailbox acceptance / misdelivery, team wallet
- [x] Net: binary messages, protocol hash, loopback transport, ServerRuntime / ClientRuntime
- [x] Headless bot that walks Intake → mailbox and delivers (the smoke proof of the loop)
- [x] Godot host window: world view, camera (first person since 2026-11-11), minimal HUD (timer, wallet, interact prompt)
- [x] Godot headless smoke that boots the project and exercises spawn → pickup → deliver → wallet

**The rough loop is done.** `godot --path .` hosts over loopback on the test street: walk (WASD,
mouse look, Shift, Space), open the Intake with E, click manifest rows to take mail, select a hotbar
slot (1–8 / wheel), hold E at a mailbox to deliver, F delivers every matching stack; the HUD shows
shift / phase / timer, quota, wallet, the prompt with its match mark and the event feed.
`tools/smoke.sh` proves it headless. A human playtest of `b2b9159` passed.
Since then: G starts the run / readies / continues, Esc frees the mouse (and pauses a solo run), Tab
opens the inventory — drag a stack to move it, Ctrl+drag takes half, R turns it, right-click puts it
back, a click sends it across, and the buttons sort.

### First person and the playtest nits (after the b2b9159 playtest)

- [x] First-person camera (`FirstPersonCamera`): at `SimConstants.EyeHeight` (1.6 m) on the local
      player, mouse look = yaw + pitch in `ClientInput`, local body not drawn (only the held mail),
      orbit/boom rig removed. Doc 00 "Perspective and art" updated (Evan, 2026-11-11).
- [x] Interaction ray from the camera: `ViewRay` (eyes + yaw/pitch) against an `AimBox` per
      interactable; the prompt only shows for what the crosshair is on, within interact range.
- [x] Nit 1 — boot view: the map gives `postOffice.spawnLookAt`; server and client start the player
      facing it (down the street), and the smoke checks the camera is at the eyes, outside every
      solid tile, with 8 m of clear view.
- [x] Nit 2 — match mark: the default font has no ✓ / ✗ glyphs (they drew as nothing). The mark is
      now drawn as lines (`MatchMark`) beside the words MATCH / WRONG ADDRESS, and `HotbarAssist`
      selects picked-up mail so a stack is actually selected at the mailbox. The smoke checks both
      marks appear and that no text on screen lacks a glyph (`FontCheck`).
- [x] Nit 3 — clipped top row: every HUD element keeps a 28 px safe margin; the smoke checks the
      top row lies fully inside the screen.
- [x] Smoke asserts the camera sits at the player's eye position (every frame against the local
      view, and at the end against the server position) and aims along the interact ray.

## Feature batch after the first-person pass (planned, checked off as it lands)

Order: the run / shift loop of doc 01 first (it is M1 scope, pulled forward), then the M0 hardening
list below.

### Run / shift loop (doc 01 §1–§3, §5.1, §7)

- [x] Sim: run state machine Lobby → Prep → Delivery → Payday → (next shift's Prep | Results) →
      Lobby, phase clocks from `balance.json`, host-only Start / Continue, Ready ends Prep early
      (`SimWorld.Run.cs`, `RunLoopTests`)
- [x] Sim: quota check at Payday, shift summary (earned vs quota, deliveries by kind, misdeliveries,
      late, MVP), zero-misdelivery shift bonus, run results (outcome, score, XP)
- [x] Sim: mailboxes only accept mail during Delivery; join only in Lobby / Prep; an empty server
      abandons the run after the grace period; a finished run resets for the next one
- [x] Net: requests (start, ready, continue), events (shift summary, run results), host and ready
      flags replicated, protocol schema bumped to `m1.0`
- [x] Client: phase-aware HUD (phase line, hints, ready count), Payday summary and Results panel,
      the "go" key (G: start / ready / continue), event feed lines
- [x] Bot plays whole runs (start, ready, deliver to quota, continue); Net.Tests cover a full run
      (`RunFlowTests`)
- [x] The Godot host runs the real loop (boots into the Lobby; `--quick` keeps the old straight-
      into-a-shift start), and the smoke walks Lobby → Prep → Delivery → Payday → … → Results →
      Lobby, checking the HUD and the panel at each step against the server
- [x] Postal Rank XP kept in a local MetaProfile (doc 01 §5.1, doc 08 §3.8; XP only):
      `src/Client/Meta` (`MetaProfile` JSON, `ProfileTracker`, `FileProfileStore` on
      `user://profile.json`), saved at every Payday and at Results, rank line on the HUD in the
      Lobby and on the Results panel ("RANK UP!" when it rose), `ProfileTests`, smoke checks the
      saved file
- [x] Solo pause (doc 01 §1 "Shift clock", doc 09 §2.12): the host of a solo run stops the server
      tick with Esc and resumes with Esc or a click; `SetPaused` request, `PausedChangedEvent`,
      PAUSED on the HUD, protocol `m1.1`; `RunLoopTests`, `RunFlowTests`, a pause step in the smoke

### Playtest nits on fa44a16 (`logs/fable52/nits-fa44a16.md`, 2026-11-12)

- [x] Nit 1 — huge world labels: house numbers, mailbox addresses, INTAKE, POST OFFICE and name
      tags are `SizedLabel3D`: real size from far away, but never more than 5 % of the screen height
      per line up close (`LabelSizing`, unit-tested; the smoke checks every label every frame). House
      numbers moved from above the ridge to above the wall that faces the mailbox, where the roof
      does not hide the now-small number from the street.
- [x] Nit 2 — a manifest click put a Small Package (1×2) upright into the inventory although the
      hotbar had room: quick-move tried every target unrotated before any rotated. Now the order of
      the targets wins: the hotbar is tried upright and on its side before the inventory (choice 37).
      A click on a carried stack while the Intake is open still moves it "across", back to the
      Intake — that is the rough panel's one rule (its hint line says so) until drag and drop lands.
- [x] Nit 3 — manifest rows moved under the cursor as mail arrived: `ManifestList` keeps the rows
      still while the Intake is open (address order when it opens, new addresses at the bottom, an
      emptied row stays in place greyed out; choice 38). The list widget is updated in place.
- [x] Nit 4 — an emptied hotbar slot stayed selected: `HotbarAssist` selects the next mail stack,
      or the hands (slot 1) when no mail is left.
- [x] Nit 5 — a very fast E tap could fail to open the Intake: the press is now also taken from
      the input event (a tap shorter than a frame never shows when polling), and a press is
      remembered for 0.25 s, so one made while the previous request is still unanswered counts.
- [x] Nit 6 — complaint 20 after one 4-letter misdelivery: checked, left as is. Doc 01 §3.3 says
      "Misdelivery: +5 (letters) to +20 (cargo)" per item, `kinds.json` has `complaintOnMisdelivery`
      5 for a letter, and 4 letters × 5 = 20. The docs are followed; whether a whole stack should
      count once is a design question for Evan, not a bug.

### Hardening toward the written M0 acceptance criteria (after the rough loop)

- [x] ENet transport (listen server + remote clients), protocol hash rejection (design choice 42).
      The smoke ends with a second client joining the host's socket, walking, and leaving, and a
      wrong-hash client being turned away; `tools/soak.sh` plays N processes over real sockets.
- [x] Inventory panel: drag and drop / rotate / sort, optimistic ops with rollback (design choice
      43). `InventoryPrediction` shows a Move / QuickMove / Sort at once (faint until confirmed) and
      drops it again if the server refuses; `InventoryDrag` is the stack on the cursor; the panel
      has sort buttons and shows a chest as a second grid. 9 Net.Tests (latency, refusal, split,
      chained moves, a container closing under a move, drag / rotate / half / merge) and a smoke
      stage that drives the real panel with mouse events against a chest.
- [x] 8 clients / 10 min soak with container hash check on every version (design choice 44).
      In-process (`AcceptanceTests`, 18 000 ticks, 33 ms each way, 2 % loss): 2 764 container
      versions verified, 0 desyncs, 558 stacks delivered. As eight Godot processes over ENet
      (`tools/soak.sh 8 600 1`, run twice, both SOAK OK): every process 0 desyncs and 0 bad
      packets, 286–414 versions verified each (≈ 2 800 in total), 49–80 stacks delivered per bot.
- [x] Prediction error < 10 cm RMS at 200 ms / 5 % loss (`AcceptanceTests`, ten minutes each, the
      `LoopbackHub` conditioner). 100 ms each way + 5 % loss: rms 0.23 cm, worst single correction
      24.5 cm. 200 ms each way + 5 % loss: rms 0.23 cm, worst 25.0 cm. 100 ms each way without
      loss: 0 — latency alone never corrects. A correction happens only when three input packets
      in a row are lost (each packet repeats the last three inputs). *Since the weight carried
      slows a carrier* (re-measured 2026-11-24): without loss the worst correction is 1.0–2.5 cm,
      each where the speed multiplier changed (0.96 → 0.95) and the client learnt it a round trip
      after the server moved by it; the no-loss bound is now 5 cm, RMS still under 0.01 cm. Known limits: the conditioner
      has no jitter; and after a *server* stall of a second or more (seen on this shared machine
      in the ENet soak, see the tick item below) a guest is pulled back once by up to a few
      metres, because the inputs that queued up meanwhile run into the server's speed clamp.
- [x] 10 000-op two-player chest fuzz: no duplicate / lost item (`ChestFuzzTests`, three seeds at
      0 / 67 / 167 ms of latency each way, through the real clients and the wire). Each run: two
      players at one chest send 10 000 moves, splits, merges, quick-moves, sorts and nonsense in
      ~3 500 ticks, deciding on their own predicted picture, now and then closing the chest under
      a move in flight. After every server tick: the count of every kind of thing and every piece
      of mail is what was given, no entry id in two places, no two stacks on one cell, no stack
      above its limit; at the end both mirrors hash-equal the server with 0 desyncs. About 55 %
      of the ops are accepted, 4–8 % lose a race for a stack the other took (`UnknownEntry`).
- [x] Delivery / misdelivery pay exactly per ch. 03 §2.2 (unit tests)
- [x] Server tick ≤ 2 ms with 8 players on the test map (`TickStats`, design choice 44; judged on
      mean and p99 after a 150-tick warm-up). In-process, 8 bots, 17 850 ticks: mean 0.009 ms, p99
      0.04 ms, worst 0.42–0.66 ms. Inside the Godot host with 7 guests over ENet, ten real minutes
      (18 003 ticks), two runs: mean 0.29 / 0.33 ms, p99 0.50 / 0.74 ms.
      **Not clean:** both ENet runs had a handful of very slow ticks (second run: 34 over 5 ms out
      of 18 003; the first run's log stopped at its cap of 20; the worst 2.2 s and 1.9 s). The slow-tick log of the second run says where the time
      went: all but two of them sat inside ENet's `Service` / send calls (sockets), not in the sim
      step (the two sim ones: 13.8 ms at the first Payday, 5.5 ms), and the collector accounts for
      one of them (154 ms). The machine was not idle either time — `/proc/pressure` showed IO and
      memory "full" stalls of 1–2 % and other sessions were compiling — so I read these as the
      process being stalled by the machine, and the in-process run (no sockets, same sim, worst
      tick under 1 ms) agrees. It is not proven; the soak should be repeated on a quiet machine,
      and `tools/soak.sh` prints the slow ticks so the answer is one run away.
- [x] ContentValidator CLI (`tools/ContentValidator`, `tools/validate-content.sh`, design choice
      45): "content OK: 6 mail kinds, 4 destination types, 10 containers, 11 items, 1 maps, 32
      street names; content hash b55d7575", or one `error:` line per problem and exit code 1.
      Five tests in Sim.Tests; `tools/smoke.sh` runs it before the game.

All of the hardening list is done. What is left of M0 as doc 12 writes it and is not covered by
a test here: the "2 real players" of the soak, and a tick-time run on a quiet machine.

## Feature batch from the concept video (2026-11-15)

Order given by Evan: (1) the look and the systems of the concept video, (2) playtest nits 7–11,
(3) further features from `design/drive/` in the docs' milestone order.

### 1. The concept video is the reference (`design/reference/higgsfield-01/`, nit 12)

Evan's video (`/workspace/repos/refs/higgsfield-ref.mp4`, 15 s; frames every 0.5 s are in
`design/reference/higgsfield-01/frame-001…030.jpg`, the mp4 itself is not in the repo). His look
direction: "remove the low poly, more like satisfactory". Doc 00 "Perspective and art" now says so.

What the video shows, frame by frame:

- **Frames 1–6, the town at golden hour.** First person on a dirt path between colourful clapboard
  houses (red, blue, yellow, green, magenta) with white trim, white-framed windows, dark shingle
  gable roofs, porches and glowing wall lanterns; white picket fences, red street lamps, benches,
  round bushes and round-canopy trees, boulders, flowers; townsfolk in caps. A pink-to-purple
  sunset sky with a big sun disc, bloom and haze. Smooth, rounded, saturated shapes — no facets.
- **Frames 7–12, a fight.** A helmeted dark-red raider charges; the player swings a big
  stone-headed hammer (lower right of the view), then fires a "mail cannon" (cream and red body,
  envelope emblem, glowing orange ring barrel): an orange blast, dark smoke with embers.
- **Frames 13–16, loot.** Three glowing gold coins fly to the player; a dark-blue rounded card
  panel titled "Heavy Mail" shows three item cards with $ values, the best one outlined in gold.
- **Frames 17–22, the vista.** The island from a cliff: sea, a harbour dock with crates, red and
  white mail trucks, red boats, conveyors carrying boxes up to a wooden tower.
- **Frames 23–30, the night raid.** Blue night; a spiked-log palisade with a gate gap, two roofed
  watch towers, torches; a giant horned boss with a swarm of small red creatures.
- **HUD in every frame.** Top centre: a thin orange bar, a label and a long white progress bar.
  Bottom left: red health bar with number, a 5-segment white stamina bar, money. Bottom centre: a
  hotbar of teal rounded squares (slot number top-left, count bottom-right, the selected one gold
  and glowing). Bottom right: tracker rows (icon, name, timer). A small ring crosshair.

Visuals (all built in code; there are no art assets yet):

- [x] Sky, light and atmosphere (`Atmosphere`, `Shaders.Sky`): sunset gradient sky with a sun disc
      and drifting cloud bands, warm low key light with soft shadows, glow, ambient occlusion, pink
      haze; a blue starlit night with a moon-coloured key light and warm pools under the lamps,
      porch lanterns and torches (`Atmosphere.TargetNight` blends between the two)
- [x] Town (`HouseBuilder`, `SceneryView`, `Shaders.Ground / Clapboard / Shingles / Foliage`):
      clapboard houses in the video's colours with white trim, framed windows, porches with rails,
      shingle gable roofs, chimneys and glowing lanterns; a cobbled dirt path with soft edges, grass,
      picket fences with a gate gap at each mailbox, red street lamps, benches, round bushes,
      clumped-crown trees, boulders, flowers; the Post Office with awning, sign and loading yard
- [x] The island around the street (`IslandView`): terrain falling to cliffs and the sea, a harbour
      dock with crates, mail trucks, boats, a conveyor carrying parcels up to a wooden tower; the
      spiked-log palisade with its gate, two roofed watch towers and torches at the east end of
      the street
- [x] The town is solid: trees, lamps, benches, boulders and fences stop a walker (fences can be
      jumped); `Scenery` places them from the map hash, so server, clients and bots agree without
      a byte on the wire (`SceneryTests`, choice 46)
- [x] Characters (`CharacterModel`, `PlayerView`, `EnemiesView`): smooth carriers with caps;
      raiders in helmets, the horned giant, the small red swarm — they walk, wind up, strike,
      flash when hit and fall; a health bar over each hurt enemy
- [x] First-person hammer and mail cannon (`WeaponModels`, `FirstPersonCamera`), the swing and
      the shot; blast, smoke, embers, coins flying to the carrier (`CombatEffects`)
- [x] HUD in the video's layout (`Hud`, `HudBars`, `LootPanel`, `GridView`): top-centre quota bar,
      phase line and clock bar; health with its number and five stamina blocks bottom left, the
      feed above them; the teal hotbar with a gold selected slot; tracker plates bottom right
      (wallet, quota / rank, backlog, deliveries, raid, the own death bag); ring crosshair; loot cards over the
      hotbar; a red flash when hurt, the raid banner, the DOWN countdown

Systems (server-authoritative, unit-tested):

- [x] Health, regeneration, death and respawn at the Post Office; stamina for sprinting
      (all of the fight's sim tests are in `CombatTests`)
- [x] Attack input; the hammer (melee arc) and the mail cannon (a package shot with a blast)
- [x] Enemies: raider, swarmling, horned giant — chase, attack, die; replicated in snapshots
      (`CodecTests` for the wire)
- [x] The night raid: the last part of Delivery on shifts 2–5, warning, pulses from the wave
      budget of doc 05, enemies flee when the shift ends
- [x] Loot: coins fly to whoever is near and pay the wallet; item drops go to the inventory; the
      loot cards show what a kill gave (`LootCards`, `CombatHudTests`)

The smoke plays the fight too (see "Commands"): a raider felled with the hammer, a giant shot
with the mail cannon, the loot on the cards and in the wallet; and, since the death bag
(section 3), the host going down and fetching their bag.

### 2. Playtest nits 7–11 (`logs/fable52/nits-fa44a16.md`, 2026-11-15)

- [x] Nit 7 — split stack counts are hard to read: the count is `x12` at the stack's lower right,
      14 px white on a 5 px dark rim, set over the stack's edge (`GridView.DrawStack`; checked in
      the smoke's `match.png` and `chest.png`)
- [x] Nit 8 — `slow tick 295: 6.7 ms network` when a guest joined: measured, and it is not the join
      message (124 bytes, 0.02 ms to build and write) but the first use of the ENet path in the
      process. The host now walks that path once at boot (`EnetWarmUp`: it knocks on its own port
      with a Hello the server refuses) and the start of a shift in a scratch world (`SimWarmUp`,
      which also removes the 7 ms first tick of the first Delivery). Host + late guest over ENet:
      no slow tick at the join, at the shift start or when the guest leaves
      (`WarmUpTests`; design choice 56)
- [x] Nit 9 — a chest placed in the map: `content/maps/test_street.json` has a `"chests"` list, and
      one chest stands in the Post Office yard against the hall's east wall, north of the Intake.
      It is a solid thing (collision and the bots' paths go round it), its 8×4 grid exists from the
      start of the world, "Open Chest  [E]" / "Close Chest  [E]" open and close it, walking away
      closes it, and a new run starts with it empty (`MapChestTests`,
      `ContentValidatorTests.AChestInAWallOrOfAnUnknownKindIsAProblem`,
      `InteractionTests.TheMapsChestOpensOnInteractAndClosesWhenTheCarrierWalksAway`; the smoke
      walks to it, opens it through the prompt and does its inventory gestures in it:
      `chest-prompt.png`, `chest.png`; design choice 57)
- [x] Nit 10 — playtest flags, for a host and a `--join` guest alike (they travel in the Hello):
      `--playtest-no-timer` (the shift clock stands while that player is in the game; the HUD says
      "(stopped)" and the host's go key ends the shift) and `--playtest-mailbox` (that player
      starts, and starts every shift, before a mailbox of their own, looking at it, with three
      letters for it in the hotbar). Off by default; the smoke's ENet guest joins with them
      (`PlaytestTests`, `PlaytestFlowTests`, `CodecTests`; design choice 58)
- [x] Nit 13 — the fight can be playtested live, by a host and a `--join` guest alike: `--shift=N`
      (the run starts at shift N, with its quota and its raid), `--no-quota` (a missed quota does
      not end the run: Payday says "playtest: the run goes on" and the next shift comes) and
      `--raid` (every shift's raid is announced as the shift starts and is there 5 s later; shift
      1, which has none, borrows shift 2's). Off by default, listed under "Commands".
      `tools/smoke.sh` has a second Godot run, `--smoke --shift=2 --no-quota --raid`: the host
      fights the whole scheduled raid (15 raiders in 6 pulses) through the real HUD, takes the
      loot, misses the quota and stands in shift 3's Prep (`PlaytestTests`, `PlaytestFlowTests`,
      `CodecTests`; protocol `m1.5`; design choice 59)
- [x] Nit 11 — player ids are reused: a player's id is its seat (seat 0 is Player#1), and a
      joiner takes the lowest free seat, so a guest who leaves and rejoins is Player#2 again
      (`SimWorldTests.ALeaversIdAndSeatGoToTheNextToJoin`,
      `CombatTests.WhoeverTakesALeaversId_InheritsNothingOfTheirFight`,
      `LoopbackTests.AGuestWhoLeavesAndComesBack_IsPlayerTwoAgain_OnEveryScreen`; design choice 60)

### 2b. Playtest nits 14–18 (`logs/fable52/nits-fa44a16.md`, 2026-11-17)

- [x] Nit 14 — the shift's line lay on the white clock bar and a name tag lay on both: the top
      group has room now (quota bar, 4 px, the line in a 36 px row, 4 px, clock bar; the hint
      under it) and stands on a dark plate of its own, and no world label is drawn where it would
      lie on the plate, the hint or the banner (`Hud.KeepClear`, `LabelDeclutterer`). The smoke
      checks that the four rows do not touch, that they are on the plate, that the line fits it,
      and every frame that no drawn label lies on the HUD (design choice 62)
- [x] Nit 15 — far address labels piled up on each other and on the crosshair: a mailbox's
      address thins out from 9 m and is gone at 15 m, a house number from 34 m to 46 m (INTAKE
      30–42 m; POST OFFICE and name tags are read from anywhere), and where two labels would
      still cover each other only one is drawn: the higher rank (name tag, then address and
      sign, then house number), then the nearer. Fades take a fifth of a second.
      `LabelDeclutter` is Godot-free (`LabelDeclutterTests`, 7); the smoke checks every frame that
      no label is drawn past its distance (design choice 62)
- [x] Nit 16 — objects leaked at exit (seen on both smoke passes here, in most runs: one `Image`
      and one `DummyTexture`, at times ENet peers too). Cause: a C# `Variant` that carries an
      object holds a reference of its own until the garbage collector finalises it, and what is
      still held that way when the game quits is let go after the renderer has shut down. Two
      places did that: the ground map texture handed to the ground shader (`Shaders.Ground`), and
      the event arrays of ENet's `Service` (every event kept its peer). Both are now disposed
      where they are used (`using`), as are the ground material's C# handle and the ENet host and
      peer on `Close`. `tools/smoke.sh` now fails on any "leaked at exit" line; four runs in a row
      were clean.
- [x] Nit 17 — the raid camped the spawn pad: every raider walked at the nearest carrier from
      anywhere on the map, so the whole wave ended up on the pad and whoever stood up there was
      down again. Five rules now (design choice 63; all numbers in `balance.json`):
      - a raider goes for the nearest carrier within its `aggroRange` (15 m, doc 05 §2) and
        lets go of one who got 1.5× that far from where it last had them in range;
      - a blow brings the one who was hit over from any distance for 6 s (no free cannon shots
        at the line);
      - with nobody to go for, the raiders walk to **their line** and hold it: across the
        street 19 m from the pad toward the gate (x ≈ 31.7 on Test Street, four lanes, six
        ranks), facing the Post Office. Pad and Intake are farther from it than any aggro
        range, so a carrier can stand up, fetch a package at the Intake and shoot from the
        yard; the street to the mailboxes is what the raid holds;
      - back on their feet a carrier is **protected** for 5 s — not hurt, not gone for — until
        they strike a blow of their own (hammer or cannon). The HUD banner says "PROTECTED · 4
        s, or until you strike" in green. A shift boundary's respawn gives none (what ends it
        and how long it holds in the yard changed in 2c (d));
      - at most four raiders close in on one carrier; the others wait 4 m off until there is
        room, so the mob no longer covers the camera.
      `CombatTests` (9 new, among them the playtest's raid with two carriers: on the pad both
      are left alone; the one who walks into the line and goes down stands up on a pad no
      raider is within aggro range of, and opens the Intake unhurt), `CombatHudTests`, `CodecTests`;
      the smoke's fallen host is checked for the banner, and the raid smoke's host now goes at
      the raiders on their line. Protocol `m1.7` (snapshot player flag `protected`,
      `PlayerRespawned.protectedUntil`)
- [x] Nit 18 — `--playtest-package`: that player has four Small Packages (what the mail cannon
      fires, RMB) when a shift's Delivery starts, when they join one under way and whenever they
      are back on their feet — topped up to four, never more. Host and `--join` guest alike (a
      fifth bit in the Hello's playtest byte), off by default, listed under "Commands". It goes
      together with `--raid` and with `--playtest-mailbox` (letters for the mailbox and packages
      for the cannon side by side). The raid smoke is now run with it: the host fires all four
      at the raid before the hammer comes out (`PlaytestTests` 4 new, `PlaytestFlowTests` — a
      guest fires through its own input —, `CodecTests`; protocol `m1.8`; design choice 64)

### 2c. Playtest issues of the a5d987e report (`mailgame-harness/results/20261117-235926-a5d987e/report.md`, 2026-11-18)

The report tested a5d987e, before nits 14–18. Each issue was looked at again on e7577cc; what
was still there is fixed, what was already gone is pinned by a check that would catch it.

- [x] (a) The Guest's nameplate over the HUD's top bar — **gone on e7577cc** (nit 14: no world
      label is drawn on the top plate, the hint or the banner), but gone altogether: with the
      guest right before the host, as in the report's picture, there was no name at all. Now a
      carrier's name that would stand on the HUD is **drawn under it** instead (at most 240 px
      lower; past that, with its owner in your face, it is left out), and takes its room there.
      `LabelDeclutterTests` (3 new); the smoke puts the returned guest 1 m before the host and
      checks that the name would stand on the top lines, is drawn in full, lower, clear of the
      HUD (`nametag.png` with `--shots`; design choice 67)
- [x] (b) Distant address labels stack — **gone on e7577cc** (nit 15: addresses thin out from
      9 m and are gone at 15 m, house numbers from 34 m to 46 m, and of two that would cover
      each other one is drawn). Checked on the boot view (`boot.png`: "1 Larch Lane", "2",
      "4", nothing else) and with a guest in the Lobby. The smoke now also checks every frame
      that no two drawn labels lie on each other, and that it has seen a street's worth of them
- [x] (c) Cannon shots never hit raiders — two causes. The one of the report ("every package
      went into the death bag at the first down") went with nit 18. The other was still there:
      a package only went off when it touched a raider (0.75 m to either side of its line) and
      otherwise flew on to the end of its range, 30 m off. Now it has a **fuse**: it goes off at
      the point where it is nearest to a raider if that is within `cannonFuseRadius` (1.2 m) of
      the raider's body, and the blast (2 m) has them. Aim is what it was: where the camera
      looks (checked: the shot's yaw is the view's). `CombatTests` (6 new cases: aimed 1.2 m beside a
      raider it hits, 3.5 m beside it flies on; from the pad four packages aimed 2–3° beside the
      raid on its line all hit); the raid smoke counts the blasts that hit and fails under
      three of four (4 of 4 here) (design choice 68)
- [x] (d) The death-bag re-down loop at spawn — still there in two ways: the 5 s protection
      ended with the first swing at the air (and who stands up in a fight is hammering the
      button), and once it had run out a fight that had come to the pad went on on top of
      them. Now **only a blow that hurts a raider ends the protection**, and **in the yard**
      (`respawnYardMetres`, 8 m around the pad: pad, Intake, chest — and the bag of who fell
      there) it holds past the 5 s for as long as raiders are about and they stay in it. The
      HUD says which: "PROTECTED · 4 s, or until you hit a raider", then "PROTECTED in the yard
      · until you leave it or hit a raider". `CombatTests` (6 new or rewritten, among them the
      playtest's case: eight raiders on the pad, a second carrier fighting them; who falls
      there stands up, is not turned on for eight seconds, walks to the bag and takes every
      item back), `CombatHudTests` (1 new) (design choice 69)
- [x] (e) Shift 3 sends 32 raiders and cannot be won — measured on e7577cc with two carriers:
      20–24 raiders in shift 2, 34–35 in shift 3, 45–50 in shift 4, and a team that plays it
      plainly was down 20–50 times in shifts 4 and 5. `waves.json` `baseBudget` is now
      120 / 150 / 185 / 225 for shifts 2–5 (was 120 / 220 / 360 / 560): a quarter more from
      shift to shift instead of nearly twice. Two carriers now meet 24–27 raiders in shift 3,
      31–34 in shift 4, 33–44 in shift 5. `RaidFightTests` (9 cases) plays whole raids with
      clumsy bots (`RaidBot`: straight at the nearest raider, 25° off, a blow every 1.2 s):
      the budget grows by 15–34 % a shift; shift 3 sends at most half again as many as shift 2;
      one, two and four carriers win the raid of every shift within four minutes and are down
      at most eight times a head; two carriers in shift 3 are down four times at most between
      them, never within 8 s of standing up (design choice 70)

### 2d. Playtest issues of the 25fbca5 report (`mailgame-harness/results/20261119-082044-25fbca5/report.md`, 2026-11-19)

The report tested 25fbca5, one commit before the harvesting UI. Each issue was looked at again
on b44a177; what was still there is fixed, what was already gone is pinned by a check.

- [x] (a) Payday: the counter is a walk away inside the 20 s window, and the host stood facing
      the Intake — **still there**, and worse than reported: a Payday finds the carriers out on
      their rounds, up to 70 m from the Post Office, and nobody walks that in 20 s. Now **at
      Payday the counter serves the team where it stands**: the server asks for no reach in
      that phase (buying and selling), the new shop key **C** puts the cards up anywhere, and
      the Payday hint names it ("Quota met — shift 2 in 00:17 · [C] shop"). In Prep the same
      key opens the counter from within its reach without any aim. `paydaySeconds` stays 20 (doc
      11). `ShopTests` (1 new, 1 widened: host and guest buy and sell from across the map at
      Payday, `OutOfRange` again in the next Prep), `ShopFlowTests` (1 new: the key in Prep,
      Delivery and Payday, bought and sold 10 m and more from the counter, interact or the key
      takes the cards down); the smoke puts the host at the mailbox farthest from the counter
      (70 m) at the first Payday, reads the hint, presses the key, buys the cheapest card with
      its number, sells it back and checks the wallet on both ends and that the summary is back
      (`payday-shop.png` with `--shots`; design choice 73)
- [x] (b) The shop prompt wants about 1 m and an exact aim at the counter's body — **still
      there**: the reach was the mailboxes' 2.5 m measured from the wall behind the counter,
      and the box to aim at was the counter's body, 1.8 m wide. Now the counter has **a reach
      of its own** (`shopRange` 4 m, the server's `serverShopRange` 4.5 m: every seat of the
      spawn pad is inside it), **a box to aim at 2.6 m wide and 2.5 m high** (counter, window
      and sign), and where the crosshair is on nothing at all **facing a counter is enough**:
      within 40° to either side of it, whatever the pitch, the prompt is the Intake's or the
      shop's, whichever is faced more squarely. What the crosshair is on still comes first.
      `ShopFlowTests` (1 new: from each of the four seats, turned to the counter, at eye level,
      looking up at the sign and down at the ground, 34° off to either side — the prompt; with
      the back to it — none; the report's seat facing the Intake gets the Intake, turned to the
      counter the shop and E opens it; a shut counter only answers to the crosshair)
      (design choice 74)
- [x] (c) The mouse is not recaptured after the Draft or after closing the shop — **still
      there** in two ways: whether the mouse was the view's hung on three flags spread over
      the input node (a pause wish, a "UI open" setter, the last mode set), written once on the
      change and never looked at again, so a grab lost to the window manager or to an Esc with
      nothing open stayed lost without a word on screen; and the Draft's cards could only be
      taken by key, so a carrier who went for the pointer in the Draft pressed Esc for it and
      came out of the Draft with a free mouse. Now one rule, `MouseCapture` (Godot-free): the
      mouse is the view's unless a panel is open or Esc let it go; **closing a panel always
      gives it back**, whatever was pressed before; the mode is set anew every frame and
      grabbed again when the window gets the focus back. **The Draft is a panel**: while a card
      is still to be taken the pointer is free and a click on a card takes it (the keys still
      do), Esc sets the cards aside for a look around, and with the pick the view is the
      mouse's again. With the mouse let go outside a panel the HUD says so ("Mouse let go · a
      click or [Esc] takes the view back"), and that click is not a swing. `MouseCaptureTests`
      (4), `DraftFlowTests` (`ChoosingCard`); the smoke checks the rule after every panel it
      opens and shuts (shop by E, by C, at Payday, the Draft by key in the full run and by a
      click on the card in the raid run) and the HUD's note. Checked in a window with real X
      input (Xvfb, xdotool): the view turns with the mouse in Prep, not with the shop open,
      again right after C closes it, a real click on a Draft card takes it and the view turns
      in the next Prep, Esc frees the pointer and a click takes it back (design choice 75)
- [x] (d) The Guest's nameplate over a corner of the Draft panel — **still there**: the world's
      labels kept clear of the HUD's plates, prompt and hint, but not of its panels. The
      Draft's cards, the Payday / Results panel and the inventory screen (with chest and shop)
      are now in `Hud.KeepClear()`: a name over a panel slides under its edge if that is near
      (240 px), else it is left out; signs and house numbers behind a panel are not drawn.
      `LabelDeclutterTests` (1 new: a name over a corner, over the middle, beside the panel);
      in every Draft the smoke turns the host to a label of the world so that it lies under
      the cards and checks that none is drawn on them (design choice 76)
- [x] (e) Harvesting has no client UI — **gone on b44a177** (the report tested the commit
      before): prompt with yield and hits left, the hold bar, the swing, the feed's count, bare
      and full nodes, berries and ore — "The nodes on screen" in section 3. Pinned by
      `HarvestFlowTests` (4) and the smoke's harvest steps; looked at again on the current tree
      in a window.

### 2e. A read-through of Build mode and Fortify on c4d1d4d (2026-11-20)

No playtest report on c4d1d4d; the unit tests and `tools/smoke.sh` were green on it. A read of
the building code against the server's rules found no break in the codec, the mirror, the
prediction, the spikes, the blueprint or the refunds, and three smaller faults, fixed:

- [x] A **Mega raider's body** is wider than its kind's (×1.4, to the props' 0.5 m limit) on
      the server; the client's ghost tested the kind's radius, so beside a Mega it could be
      green and the server answered "Occupied". Both now use `WaveDef.BodyRadius`.
      `BuildFlowTests.AMegaRaidersBodyKeepsTheGhostRed_AsTheServerSeesIt`
- [x] The right button **held on a shut chest with something in it** asked to take it down
      twice a second, each refused with a feed line: the client cannot see into a shut chest.
      A refused take-down is not asked again until the button is let go or the crosshair moves.
      `BuildFlowTests.TakingDownAShutChestWithSomethingInIt_IsAskedOnce_UntilTheButtonIsLetGo`
- [x] **On a gamepad** Build mode could take down (left trigger held) but not build or turn:
      the right trigger now builds as the left mouse button does, the right shoulder turns.

One smoke run on the way timed out in its ENet walk (step 1 has 10 s of wall clock for ~2 s of
walking) while the shared machine was busy; the run after it passed. Left as it is.

### 2f. A read-through of Sand, the Shovel, tools in the hand, the Gate and the Alarm Post on c59cf39 (2026-11-20)

No playtest report on c59cf39; the unit tests and `tools/smoke.sh` were green on it. A read of
the three commits against the server's rules (the gate in movement, prediction and the bot's
paths, the warning moved by posts and frozen once announced, the held-tool byte, the sand
piles' regrowth, what a late joiner is told) found no break, and one wrong line, fixed:

- [x] With the playtest's `--raid` (the raid called at once, 5 s of warning) an Alarm Post in
      range was still credited in the raid's feed line ("… 5 s of warning with the Alarm
      Post"). The posts are named only when the warning is longer than the team's own without
      them. `CombatHudTests.TheRaidsLine_NamesTheAlarmPost_OnlyWhenItRangTheRaidInEarly`

Trees on the beach's corner are not grown there at all (scenery only grows on grass); the
others keep their places, as the commit said. Left as it is.

### 2g. A check of the bike, the generated town and the district unlocks on 189065e (2026-11-20)

No playtest report on 189065e; the unit tests (338 + 154) and `tools/smoke.sh` were green on it.
The bike and the raid had only been tried on the test street, so both were tried on the seed's
town; no break found, the two checks stay:

- [x] `VehicleTests.OnTheGeneratedTown_TheBikeStandsByTheCounter_AndRunsTheMainStreetAt8`
      (seeds 1, 4, 9: bought at the town's counter, parked on an open tile, 8 m/s down the main
      street from its west end)
- [x] `RaidFightTests.OnTheGeneratedTown_TheRaidersFindTheirWayToThePostOffice` (seeds 2, 13:
      in from the main street's east end, down to their line before the Post Office)

### 2h. Playtest issues of the c59d497 report (`mailgame-harness/results/20261121-064749-c59d497/report.md`, 2026-11-21)

Each one checked on 7e68047 first; all four were still there.

- [x] (a) A guest's name tag showed through the map (its back is 92 % opaque, the big name in
      the view behind it). While the map is up its panel is one of the places world labels keep
      off (`MapPanel.PanelArea`, `Hud.KeepClear`); a name tag cannot slide 400 px down, so it is
      not drawn. `LabelDeclutterTests.ANameOnTheOpenMapIsNotDrawn_ItCannotSlideFarEnough`; the
      smoke's map step checks that no world label under the panel is drawn ("18 world labels
      under it kept off").
- [x] (b) `--playtest-mailbox`'s park at the shift's start took a rider off the bike (it wrote a
      new move state with no ride) and left the bike at the Post Office. A rider is now parked
      in the saddle: the bike comes along, its cargo with it, standing, facing the box, and the
      spot is worked out for the bike's radius. `PlaytestTests.AtMailbox_ARiderIsParkedInTheSaddle_TheBikeComesAlong`.
      The "wedged" part was checked on the island: every seat's spot on 12 seeds is a street
      tile nothing pushes a carrier or a bike out of
      (`AtMailbox_OnTheIsland_EverySeatStandsFree_OnFootAndOnABike`); being stuck came from
      getting off the bike there, which no longer happens.
- [x] (c) The Fortify Stone Wall had no smoke check. The smoke's Fortify visit now also builds
      one in Build mode from four Stone: its key, a green ghost and "Build Stone Wall", built on
      both ends, blocking, 800 HP, four Stone gone, drawn (`fortify-stone-ghost`,
      `fortify-stone-wall` shots); `tools/smoke.sh` greps for it.
- [x] (d) Bandage and Berry healing, never seen live: a smoke stage of its own
      (`SmokeDriver.Heal.cs`) in the first Prep after the shop. Hurt by 60 with a Bandage in the
      hand, the use key gives 50 HP at once; with Berries, part of their 25 HP halfway through
      their 5 s and all of it at the end; the HUD's number and bar follow the server each time;
      at full health the use key uses nothing. The carrier's own mending is held off while it
      measures. Nothing was broken; the check stays (`heal-bandage`, `heal-berries` shots).
- [x] `--playtest-wallet=N` (the report's issue 3): runs start with $N in the team's wallet ("5"
      or "4.50"; capped at $1000). Carried in the Hello like `--shift` (protocol `m1.17`), the
      most any player in the game asked for counts; asked for in a run under way, the wallet is
      topped up to it at once. Topped up, never added to, and not income: the quota, the score
      and the run's totals do not see it (design choice 88). `PlaytestTests.Wallet_*`,
      `PlaytestFlowTests.AGuestWithAWallet_*`, `CodecTests`.

The report's issue 1 (input lag at 8–13 FPS eating the 20 s Payday window) is the box's software
rendering; issue 6 (the island's north hedge with trees behind it) is the island's edge as
generated. Both left as they are.

### 2i. A check of spawn edges, settlement placement and Generating on 6290846 (2026-11-21)

No playtest report on 6290846. `tools/smoke.sh` and the unit tests were green; the SeedViewer ran
over seeds 1–220 with every town valid.

- [x] The settlement search said "within 80 m of the middle" but tried every site of a ±40-tile
      *square*: seeds 21–24, 219 and others put the town 88–112 m off the middle. A site now
      counts only within 40 tiles all round (`IslandTerrain.PlaceTown`); over seeds 1–220 none is
      further than 80 m. `IslandTerrainTests.TheTownsSite_*` checks it on 30 seeds (four of them
      failed before). World hashes of those seeds changed; nothing pins them.
- [x] Generating: the client's own "my world is drawn" was a plain Ready, and the server took it
      in Prep too. A slow client whose word came just after the ten seconds (or a joiner's, after
      the last other client's) was then Ready for Prep without pressing anything, and the others'
      Ready ended Prep under them. It is now `SimRequest.WorldDrawn` (a SetReady with count 2),
      refused outside Generating. `GeneratingTests.AWorldDrawnThatArrivesInPrep_IsNoReadyForPrep`.
      The spawn edges were read through for the same; nothing found.

### 2j. A check of belts, the Intake outfeed, splitters and mergers on 789d49f (2026-11-22)

No playtest report on 789d49f. The unit tests were green; `tools/smoke.sh` was red twice in a row.

- [x] The smoke's fight failed "the hammer never showed in the player's hands" although the raider
      fell: the hammer comes up in real time (a tenth of a second to half way), the smoke runs
      the fight at three ticks a frame, and headless frames quick enough let the raider fall
      first. After the fall the smoke now gives it half a second of real time before it checks.
- [x] Belts: whenever the network was compiled again (any belt, splitter or merger built, turned
      or taken down anywhere), mail put on a head less than a length ago — its rear still behind
      the head, e.g. the Intake's outfeed's newest letter every quarter second — counted as not
      fitting and went back into the Intake. Only mail whose *front* is pushed off the head goes
      now. `BeltTests.MailJustPutOn_StaysOnTheBelt_WhenABeltIsBuiltElsewhere` (failed before);
      `BeltFuzzTests` builds random networks of belts, splitters and mergers round a mailbox,
      rebuilds them under the mail for 3000 ticks on 8 seeds, and checks that no mail is made,
      lost or doubled, every lane keeps its order and spacing, and a client's mirror moved by
      the hand-offs alone has the same mail lane by lane on every segment (it found the bug).
- The island bot's 2 ms tick budget missed once at p99 2.16 ms (mean 0.12 ms) under the box's
  load; three runs on their own passed.

### 2k. Playtest issues of the df77576 report (`mailgame-harness/results/20261122-132422-df77576/report.md`, 2026-11-22)

Checked on 1ac7271; all three were still there.

- [x] `--raid` with `--playtest-mailbox`: the raid holds its line 19 m from the Post Office
      (`raidStandoffMetres`), on the test street a few metres past the mailboxes of seats 0 and
      1, so its 16–21 raiders found the parked carriers within 10 s and downed them (a repro
      without input: both down 26 s in). A carrier parked in a shift with a raid (to come or
      under way, also by a Hello in the middle of one) is now let be at the mailbox — not hurt,
      not gone for — until they walk 4 m off the spot (`PlaytestSpot.GuardRadius`) or hurt a
      raider (`Player.ProtectedAtPark`, as the yard keeps who stood up in it); the banner says
      "PROTECTED at the mailbox · until you walk off or hit a raider" (design choice 100).
      `PlaytestTests.AtMailboxWithRaidNow_*` (two carriers through all six pulses, then a blow
      and a walk off), `AtMailboxWithoutARaid_NoGuard`, `AtMailbox_AskedForInARaidUnderWay_*`,
      `CombatHudTests.ParkedAtTheMailboxWithARaid_*`
- [x] C late in Payday: the shop's cards came down under the Draft's and the next number key
      took a card. The number keys are the shop's first while its cards are up, and for 1.5 s
      after the Draft took them down the Draft's keys take no card (a click does;
      `ClientRuntime.DraftKeysHeld`, design choice 101). `DraftFlowTests.AShopKeyPressedAsTheDraftTakesOver_TakesNoCard`,
      `WithoutTheShopUp_TheDraftsKeysAreLiveAtOnce`
- [x] "Nothing back" for a belt in Delivery: the 50 % of doc 04 §1.4 was rounded down input by
      input, so anything of one Plank and one Iron Ingot gave nothing. It is now half of the
      materials as a whole, rounded down, the dearer first (`BuildRules.RefundCounts`; design
      choice 102): a belt gives its Iron Ingot back, a splitter still one Ingot, Prep still all.
      `BuildTests.TheRefundIsHalfOfTheMaterialsAsAWhole_*`, `ABeltTakenDownInDelivery_*`
- Belt lines from the outfeed into a mailbox backing up on mixed Intake mail is choice 94 as
  meant; the Address Sorter (below) is what sorts it.

### 2l. A check of belts, the Address Sorter, the Inserter and the Depot on 387171e (2026-11-23)

No playtest on 387171e. Build, Sim.Tests (443), Net.Tests (181) and both smokes were green; nothing
was found broken.

- [x] The belt fuzz did not have the Depot in its mix: `BeltFuzzTests` now builds depots too (with
      a container id, as the server does), its sink stores every third piece that reaches one, and
      the count of mail made must equal what rides, waits in a sorter, was delivered, **was stored**
      or went back to the Intake; the client's mirror takes stored mail off as the server's
      `BeltItemRemoved` would. The fuzz area grew from 8 × 8 to 10 × 10 tiles (2 × 2 depots and
      sorters crowded the lines out), and `RandomNetworks_FeedDepots` checks over four seeds that
      depots really were fed. All invariants held on every seed

### 2m. A check of pipes, the Mail Truck, the Long Inserter, belts, the sorter, the inserter and the Depot on 136f335 (2026-11-24)

No playtest on 136f335. Build, Sim.Tests (459), Net.Tests (183) and both smokes were green on it;
nothing was found broken in those systems, so nothing needed fixing before the next features.

### 2n. A check of the Vehicle Depot on 55889d6, before NPC drivers (2026-11-24)

No playtest. Build, Sim.Tests (469), Net.Tests (185) and both smokes were green; the island bot
failed once on its 2 ms tick budget (p99 2.02 ms, one 6.2 ms tick with a GC pause while the box
was loaded) and passed twice when run again: load on the shared machine, not a regression.
Nothing in pipes, the truck, the inserters, belts, the sorter or the depots needed fixing.
Later in the batch (on the sea path) one `tools/smoke.sh` hung in the first smoke after the hot
reload and one island bot run timed out right after joining, both while other sessions loaded the
box; each passed alone at once and the whole script passed again after. Watch for it.

### 2o. A check of the sea path, the depots, drivers, the truck, pipes, inserters and belts on 346eb3e (2026-11-24)

No playtest on 346eb3e. Build, Sim.Tests (479), Net.Tests (186) and `tools/smoke.sh` were green.
A read of the sea path found two ways to be stuck in the basin, both fixed (design choice 113):

- [x] A carrier who went down in a boat on open water left their bag on the water, where no one
      can walk, and their body thrashing in it until the respawn. They and the bag now wash up on
      the nearest shore or deck. `BoatTests.GoneDownInABoatOnOpenWater_*`
- [x] A Motor Boat run dry set its skipper down into the sea, stuck. It now drifts to a stop with
      them aboard (`Becalmed`, protocol `m2.9`), and an Oil Can from the seat fills it.
      `PortTests.AMotorBoatRunDryOnTheWater_*`, `CodecTests` (the move flag)

Nothing in the Vehicle Depot, drivers, the truck, pipes, inserters or belts needed fixing.
Later in the batch the rendered smoke (`--shots` at 1280 × 720) found the shop's cards running off
the screen once Blueprint: Oil made 21 (choice 118); after the fix it passed whole (SMOKE OK), with
shots of the dock, the port's console, the pump, the ping wheel and the pings. One rendered run
before that had the ENet guest time out joining while the box was loaded; the next passed.

### 2p. The debug world, and the 346eb3e playtest's Route Console and truck view (2026-11-25)

- [x] **`--debug-world`** (`content/maps/debug_world.json`; design choice 119). A bare 60 × 40 map
      (no scenery, no nodes; `"bare": true`) with the sea along its south edge, whose `debug` block
      (`WorldMap.Debug`, `DebugWorldDef`) puts every construct there is up and running as each run
      starts (`SimWorld.BuildShowcase`, at the end of `SetUpRun`; the host's `--debug-world` is a
      quick start, so the run is in Delivery of shift 5 from the first tick): the Intake's outfeed into
      a belt line up a Belt Ramp, over two Elevated Belts, down a ramp and along three Fast Belts into a
      Splitter whose three ways meet again in a Merger; an Address Sorter (front: Anvil Close by a
      belt into its mailbox; left: Cargo, by a belt into the Small Port's loading face; right: Beacon
      Road, by a belt into the Vehicle Depot's loading face; overflow: a belt into a Pipe Inlet);
      pipes (straight, buried under Beacon Road, two junctions) to three outlets — one before Fern
      Hollow's mailbox, one into a Chest that an Inserter empties into Cobble Hill's, one into a Depot
      that a Long Inserter empties into Ropewalk's; the Vehicle Depot with a Mail Truck in its bay and
      a hired driver (stops: Beacon Road's three houses); the Small Port with a Motor Boat and a hired
      captain (stop: the Business Dock "1 Quayside"); and an Oil Pump on a seep beside the depot's bay
      that fills the truck (which starts with 200 s of fuel). Instead of the spawner's batches the
      Intake gets one piece a second, the addresses in turn, each in turn of the kinds it takes
      (`MailSpawner.SpawnOne`). Toggles, each in the file: **god mode** (`DamagePlayer` does nothing),
      **unlimited** (the wallet topped up to $1000 every tick, every blueprint granted at the start,
      building takes no materials — on the server and in the client's `RecipeState`/`LineStates`),
      **the clock stopped** (`ClockStopped`, shown "(stopped)"), the quota waived, and **no raids**
      unless a player asks with `--raid`. `ShowcaseProbe` (`SimWorld.Showcase`) watches each of the
      ten **stations**' proofs from the sim's own events: mail onto the belt over a tile, a machine's
      delivery (to an address), a can pumped. All ten come true in 45 s of sim time; over five
      minutes nothing jams and nothing is misdelivered. *In the client* (`DebugWorldController`): F1–F5
      and F7–F11 put a **free camera** at the stations' bookmarks (F6 stays the hot reload), F12 gives
      the view back, the backquote key frees the camera where it is (WASD flies it the way it looks,
      Space and Ctrl lift and lower, Shift is faster, the mouse turns it, the carrier stands still:
      `PlayerInputController.Suspended`), and comma / period / slash set the **time scale** to 0.25×,
      1× and 4× (`GameSession.TimeScale`, both ends of a host); three amber lines at the top left say
      what is on. `--debug-world --shots=DIR` (under xvfb) waits for the flow at 4× and saves
      `debug-01-intake-and-belt-line.png` … `debug-10-long-inserter-and-depot.png`, one per bookmark,
      then "SHOTS OK". `DebugWorldTests` (6), `DebugWorldFlowTests` (a client mirrors the showcase,
      belts item for item, no desync, every recipe open to empty pockets); **`tools/smoke.sh` runs
      `--smoke --debug-world` third** (`DebugWorldDriver`): Delivery of shift 5, the clock stopped and
      the wallet full on the HUD, every station's proofs (fast-forwarded), the client's constructs,
      vehicles and crews equal to the server's with mail drawn on the belts and the pump nodding, no
      damage, a Stone Wall out of empty pockets, the Route Console taps below, each bookmark key (the
      camera there, looking at its station, the station in view, its name on the line), the free
      camera flown 8 m while the carrier stood, and the three time scales measured (0.26 / 0.99 /
      4.0 in the last run)
- [x] **The Route Console missed a quick tap of Esc, E or Tab** (playtest 346eb3e issue 1). While a
      filter panel or console was up, `ClientRuntime.PressFilterKey` took *every* key (a key that is
      no number came to it as a "digit" far out of range), so the key branch of
      `PlayerInputController` swallowed Esc, Tab and E before their actions were looked at; only E
      held a quarter second got through, by polling. Now only the number keys are the panel's (both
      ends: the controller makes any other key −1, `PressFilterKey` refuses one out of 0–11). The
      debug-world smoke opens the depot's console and taps each key for less than a frame through the
      real controller; without the fix all three taps leave it up
- [x] **The Mail Truck's body blocked the driving view** (issue 2). The eyes sat in the middle of
      the truck at 1.6 m — inside the cargo box. At the wheel of a long land vehicle they are now in
      the cab, 1.15 m ahead of the middle and 1.8 m up (`FirstPersonCamera.EyePosition(feet, world)`,
      `CabEyeForward`, `CabEyeHeight`; design choice 120); the smoke checks it as the host gets in.
      The interact ray stays at the body's eyes
- Issues 3 and 4 of that report (a driver in Waiting cannot be taken over; "Something stands
  there" on one's own tile) are as designed; nothing in the Map pings, the Oil Pump, the sea path,
  the Vehicle Depot, drivers, the truck, pipes, inserters or belts needed fixing beyond these.

### 2q. Playtest nits of the f5813b5 report (`mailgame-harness/results/20261125-140250-f5813b5/report.md`, 2026-11-25)

- [x] **The truck's cab hid the near road** (nit 2, check 5b). The eyes sat at 1.8 m, just over the
      cab's roof (its top at 1.73 m), so the roof filled the lower 40 % of the view. Now the cab's
      shell — roof, sides, windscreen, side windows — is one node (`VehiclesView` `CabShell`) not
      drawn for the one at its wheel, and the eyes sit at a driver's 1.6 m (`CabEyeHeight`); what is
      left in front is the chassis, bumper and lamps, below the view. `VehiclesView.PartsBlockingNearView`
      counts the truck's parts (bigger than 0.3 m) seen within 4 m ahead and below the eyes in a 16:9
      view; the smoke checks it is none looking down the truck's way level and 11° down, and with
      `--shots` saves `truck-cab.png` (design choice 127)
- [x] **F10 "Inserter and chest" was half a house roof** (nit 1). Its eye stood against 1 Cobble
      Hill's west wall; it is now at (78, 6.5, 31) looking at (71, 0.5, 22), from the south-east over
      the chest and the inserter to the mailbox and the house behind. The debug-world smoke now casts
      a 12 × 7 grid of rays through each bookmark's picture and fails if 20 % or more meet a house
      (walls and roof as a box) within half the way to the station (it found 68 % before; every
      bookmark is 0–2 % now headless, the Small Port 11 % in a 1280 × 720 window, where the box of a
      house's corner at the picture's edge is counted generously)
- [x] **The turret range's picture caught no raider** (nit 3). With `--shots` (and in the smoke) the
      bookmark waits, up to 900 frames past settling, for a frame with a tracer drawn
      (`ConstructsView.TracersShown`) and a raider in view, and takes that one
- [x] **A quick Space tap at the wheel was lost** (nit 4). Jump was only polled once a frame, so a
      press and release between two frames never counted. A Space press now also comes from the input
      event into `ClientInput.Tapped`, which the next tick's input adds once (`StepInput`; dropped under
      a panel or in the free camera). `TruckFlowTests.AQuickTapOfSpace_NeverSeenHeld_GetsTheDriverOff`;
      the full smoke taps Space for less than a frame through the real controller at the truck's wheel
      and checks the host is off

### 3. Further features from `design/drive/`, in milestone order

The order is doc 12's M1 "Systems" list (the next milestone after M0, whose hardening list is
above). A box is ticked when the whole line of the doc exists; the sub-lines say which parts do.

- [ ] World generation pipeline (all stages) for Small Island; worldHash; client-side
      regeneration; SeedViewer tool
      - [x] `worldHash` checked at connect (over the static map and the content, choice 3)
      - [x] **The Small Island town from a seed** (doc 02 §2–§3.7, §3.11–§3.12; design choice
            83). `WorldGenerator` (map id `small_island`, `--world=island` on a host) builds the
            seed's town in integer tiles from streams of its own ("towns", "roads",
            "addresses"): 76–88 × 60 tiles, a main street from shore to shore past the Post
            Office (the raiders' way in at its east end), a back street to either side tied to
            it by cross streets every 12–16 tiles (some to one side only), 38–50 houses on 4 × 4
            lots along the frontages with the mailbox at the verge and neighbours in different
            colours, a beach along the south shore with its sand piles, the scenery and the
            resource nodes grown as on the test street (~350 nodes). Street names from
            streets.json, unique per street; numbers from the west end out, odd north, even
            south. **Districts** of 8–12 houses grown from the Post Office out, street segment
            by street segment (up to five, district N unlocks at shift N in the map's data;
            the remainder goes to the last). Validated — every mailbox walked to from the pad,
            unique addresses, 400 open tiles by the Post Office, no empty district — and drawn
            again otherwise (eight tries). The map is not sent: the Welcome carries its id, the
            seed and the world hash, and **the client builds the town itself** and refuses a
            hash that differs. **`tools/SeedViewer`** (`SeedViewer [SEED[-LAST]] [--map]`): a
            line of figures per seed and the town in letters. Off the map only a street that
            leaves it runs on to the island's backdrop. `WorldGeneratorTests` (5: the same
            seed to the tile, 50 seeds valid, districts from the Post Office out, numbering, a
            run played and a letter delivered at the farthest house), `LoopbackTests` (1: two
            clients build the town from the seed, their bots deliver); `tools/smoke.sh` runs
            the SeedViewer over seeds 1–20 and a bot on the smoke seed's town to "BOT OK"
      - [x] **The island: heightmap, coastline and biomes in the sim** (doc 02 §2, §3.1–§3.2,
            §3.9, §3.12; design choice 84). `IslandTerrain`: 300 × 300 tiles of 2 m (the doc's
            600 × 600 m) round the town, heights in whole centimetres from `FixedNoise` (value
            noise on an integer lattice, smoothstep in 16.16 fixed point — no floats, so every
            machine builds the same island), from the seed's own "heightmap" and "biomes"
            streams; a radial falloff with a noisy coast, the town levelled to 1.5 m above the
            sea with the land blending up from it over 26 tiles, and a **bay** cut into the south
            shore right below the town's beach. The coast is smoothed (no land tile with fewer
            than two land neighbours). **Biomes** by the doc's table: deep / shallow water by
            depth (2 m), beach within 3 tiles of the water (in town: the town's own beach rows),
            rocky above 60 % of the highest ground or steeper than 20°, forest on the grassland
            where a noise mask is highest — 30 % of the land —, grassland the rest. Retried with
            a wider radius while less than 30 % of the land can be built on (35°) or there is no
            deep water within 200 m of the pad. The heights and biomes are in the world hash.
            **The town's scenery grows by its biome** (`Scenery.Odds`: woods in the forest,
            boulders — and their ore veins — on rocky ground, bushes and flowers on the
            grassland); the test street keeps its mix to the tree. Validation has **resource
            minimums** (30 trees, 15 boulders, 60 bushes, 20 sand piles). `SeedViewer` prints the
            biome shares and the node counts, `--island` draws the island. *On screen* the
            backdrop of a generated town is the sim's island: its heights and coast, the sea at
            its level, woods on its forest, boulders on its rocky ground, the ground shader's
            beach, forest floor and rock from a biome texture, and the harbour's deck and jetties
            in the bay under the town's beach (the test street keeps its drawn island).
            `IslandTerrainTests` (4)
      - [x] **The routing graph** (doc 02 §3.8 and §4; design choice 85). `RoutingGraph`, built
            from every map's streets on the server and the clients alike: a node where streets
            meet, end, or leave the map (the main street's two ways in from the island), an edge
            along each stretch of street centre line between two, with its length, its surface
            (paved; dirt paths come with towns of their own) and its street. Routes from any
            point to any point: on to the nearest stretch, Dijkstra along the graph, off it to the
            goal. Validation: the streets are one network and every mailbox stands by one.
            `SeedViewer` prints its nodes, edges and metres. `RoutingGraphTests` (4: the test
            street is one edge from edge to edge; 40 towns are one network with every street tile
            on it; routes from the pad to every house run on streets, no shorter than the crow
            flies; the same seed, the same graph)
      - [x] **The map, M** (doc 09 §2.6, §4; its first user). An overlay under the HUD's top
            plate and above the event feed — the clock stays in view, the mouse stays the view's,
            the walk goes on under it: the town from above out of the tile grid (streets, lots in
            their district's colour, houses in their own, the Post Office, the beach), street
            names along the streets, house numbers where there is room, districts not open yet
            greyed and hatched with "Opens in shift N" on their houses, the other carriers as
            dots with names, yourself as an arrow the way you look, a white ring round every house
            you carry mail for, and **the route to the house of the mail in the hand** (the held
            slot's, else the first mail in the hotbar) along the routing graph in amber, with the
            line "To 8 Larch Lane · 64 m by the streets · 00:13 on foot, 00:09 running" (by bike
            when riding). M or Esc puts it down; the pad's D-pad down too (doc 09's View button is
            the go key here). The interact prompt keeps off it while it is up. `MapGuide`,
            `MapPanel`; `MapFlowTests` (2: test street and generated town); the smoke puts it up
            in the first Delivery once the bot carries mail and checks the route, the line and
            the layout (`map.png`)
      - [x] the archetype choice in the Lobby — see the Lobby line below (Small Island is the
            one archetype built; Large Island is M4 in doc 12)
      - [x] **Enemy spawn edges** (doc 02 §3.10, doc 05 §3.1–§3.4; design choice 92).
            `SpawnEdges.Build`, on the server and every client from the map alone: the first
            way in is the east end of the first street, open from shift 1 (on the test street
            the only one, where the raiders always came from); every district that opens later
            adds the way in facing it — on the side of the map (never the beach's) it lies
            towards from the Post Office, at a street that leaves the map near there, else at
            the nearest open tile of that edge the pad can be walked to from —, at least 40 m
            from the pad, shared with a way in already within 30 m. Each has its compass point,
            its street, its unlock shift and its path to the pad over the routing graph. A
            raid takes its ways in from the seed's "spawns" stream among those open: pulses 1–3
            by one, 4–6 by two in turns (doc 05 §3.2); each raider holds its line on its own way
            in's path (raidStandoffMetres from the pad, lanes across it) and flees by the way it
            came. An Alarm Post rings early near any way in open by the shift. Protocol `m1.19`
            (the raid's two ways in in the global state and the raid event). Banner "Raid
            incoming from the east and the north", feed "Raid incoming from the east, along
            Harbour Road, later also the north"; the map (M) marks each open way in with a red
            arrowhead, the raid's bright with "RAID" and its path dashed. `SeedViewer` prints
            "raiders from east@1 north@2 west@4" and draws '@'. `SpawnEdgeTests` (6),
            `SpawnEdgeFlowTests` (1), `CombatHudTests`; the smoke checks the map marks the test
            street's one way in
      - [x] **Settlement placement searched for** (doc 02 §3.3; design choice 84, amended).
            `IslandTerrain` now draws the natural ground first, then tries the town's grid
            every 4 tiles within 40 tiles (80 m) of the island's middle: a site must be ≥ 97 %
            land with land 8 tiles beyond its west, north and east edges (where the streets
            leave and the raiders come in); it scores by flat ground (under 10°) ×2, less the
            mean levelling in cm, less 5 a tile of bay to the sea and 5 a tile from the middle
            ("towns like the coast", "PO near centre"); the best is levelled and the bay cut
            below it. 30 seeds give 25+ different sites. `SeedViewer` prints "town at 148,156
            (flat 96% levelled 455 cm, 98 m from the sea, 106 m off the middle)". The island
            view draws the terrain and the islets round the island's middle, not the town's.
            `IslandTerrainTests` (1 new)
      - [x] **The Generating phase with its progress bar** (doc 01 §1; design choice 93).
            The host's start puts the run into `RunPhase.Generating` (`SimSettings.Generating`,
            on in the game, off in tests that start straight into Prep): the run is set up at
            once (wallet, perks, shop, nodes, constructs, vehicles, kits) and the server waits
            until every carrier here has said their world is built and drawn — their Ready —, or
            `generatingSeconds` (10) are up; then the first shift's Prep. A player may join while
            it lasts (their `--shift` counts). The client sends that Ready itself
            (`ClientRuntime.WorldDrawn`: the screen has drawn the world two frames since it was
            last built; a headless client at once). The loading panel (`GeneratingPanel`):
            "GENERATING", the world and its seed string with houses and districts, a bar that
            fills with the share of carriers ready, a line each ("Bo · building the world…" /
            "Ada (you) · ready"), "The first Prep starts when everyone has the world, in 00:08 at
            the latest"; the phase line "GENERATING", the hint "Building Small Island" / "waiting
            for 1 of 2"; world labels keep off the panel. Protocol `m1.20`. `GeneratingTests`
            (4), `GeneratingFlowTests` (1); in the smoke the host's screen holds back its Ready
            for a few frames and the panel must read as `HudText.GeneratingLines` says, with its
            bar, before Prep (`generating.png`)
      - [x] Checked along the way: the rider's prediction on the generated town keeps with the
            server tick by tick (`VehicleFlowTests.OnTheGeneratedTown_TheRidersPredictionKeepsWithTheServer`)
- [x] Districts and per-shift unlock; address assignment; street names; house model variants and
      colour coding (on the generated town; the test street keeps its one district)
      - [x] on the generated town: districts, address assignment, street names, colour coding
            (the house variants of the test street, neighbours never alike) — see above
      - [x] **The per-shift unlock** (doc 01 §1.2 "district unlock", doc 09 §2.6 "locked ones …
            'Unlocks shift N'"). The spawner has addressed mail only to districts open by the
            shift since M0; on the generated town that now means district N's houses get mail
            from shift N on. On screen: a house whose district is not open yet carries "opens in
            shift N" in grey under its address, until the shift comes; as a Prep begins the feed
            says which district opens ("District 2 opens: 11 more houses on Pelican Drive and
            Mackerel Mews · 20 in all"; in shift 1 "Post Office District: 9 houses on … take
            mail · another district opens every shift"); a one-district map (the test street)
            says nothing of it. `WorldGeneratorTests.MailGoesOnlyToTheDistrictsOpenByTheShift`
            (3), `CombatHudTests` (1)
- [ ] Run state machine with all phases; quota; spawn budget and mail mix; complaint meter;
      deadlines; death and respawn; death bag
      - [x] Lobby, Prep, Delivery, Payday, Results; quota; spawn budget and mix; the complaint
            meter; deadlines and late value (the run / shift loop above)
      - [x] death and respawn (section 1, with the fight)
      - [x] **Death bag** (doc 01 §2.2 "Player death", doc 03 §3.1, doc 11): who goes down leaves
            hotbar and inventory in a bag where they fell, 30 s on the clock. Anyone in reach opens
            it like a chest ("Open your bag  [E]   ·   gone in 00:18", "Open Cass's bag …") and
            takes from it or puts into it; emptied, it is gone at once. When the time is up its
            mail is back in the Intake and the rest in its owner's pockets. On the HUD: an own-bag
            tracker plate with the countdown, feed lines, a leather satchel on the ground that
            throbs in its last 8 s. Protocol `m1.6` (`BagDropped`, `BagGone`, bags in the Welcome
            for a late joiner). `DeathBagTests` (9), `DeathBagFlowTests` (3), `CodecTests`; the
            smoke fells the host, walks them back and takes it all out again (`bag-down.png`,
            `bag-prompt.png`, `bag-open.png`); design choice 61
      - [x] **The Draft phase** (doc 01 §1 and §2.5): after every Payday the run survives, but the
            last, three cards of one shared offer lie open for 30 s; see the perk line below
      - [x] the Generating phase (see the world generation line above)
      - [ ] the Raid phase as a phase of its own (the raid runs inside Delivery, choice 50)
- [ ] Shop (blueprints, bike, consumables, refined materials); bike as first vehicle (driver
      prediction path)
      - [x] **The counter in the sim** (doc 01 §2.4 and §3.4, doc 08 §2.10, doc 10 §3; design
            choice 71). `content/shop/shop.json` (validated: unknown item, kind or category, a
            price under the sell-back value, a blueprint that is not once-per-run, kinds that
            cannot be honoured yet), seven entries: Bandages ×3, Planks ×20, Rope ×10, Glass ×10,
            Iron Ingots ×10, Oil Cans ×3 (from shift 2), and the First-Aid Kit that only comes as
            a special. `Buy` takes the price out of the team wallet and puts the stack in the
            buyer's pockets — whole or not at all —, `Sell` pays an item's `sellPrice` per unit,
            both only at the counter (the shop stands 4 m along the Post Office front from the
            Intake) and only in Prep and at Payday. Two specials a shift, rolled when the shift
            begins: 20 % off. A once-per-run entry (blueprints) is the team's until the run ends.
            `Use`: a Bandage gives 50 HP at once, Berries 25 HP over 5 s, refused at full health.
            Protocol `m1.11` (`Buy` / `Sell` / `Use` requests, `ShopOffer`, `ShopBought`,
            `ShopSold`, specials and owned entries in the Welcome). `ShopTests` (19), `CodecTests`
      - [x] **The counter on screen** (doc 09 §2.8). A wooden counter with a green top and its
            wares under a SHOP sign; "Open Shop  [E]" puts the cards up on the right of the
            inventory screen — key, name ×count, price ("SPECIAL · $2.80 (was $3.50)", framed
            amber), what it is, and what stands in the way in red ("Not enough money", "From shift
            2", "The team owns it", "No room in your pockets"), greyed when it cannot
            be bought; "SHOP · team wallet $6.56" over them. A number key or a click buys; a
            click on a stack of your own sells it, Ctrl+click one of it; E or Esc closes, and so
            does walking off, going down, or the shift starting. Outside Prep and Payday the
            counter says "Shop · closed — the counter serves in Prep and at Payday". The stack in
            the hand is named over the hotbar ("2 Bandages · [Q] use"), Q uses it. Feed lines for
            everybody ("On special at the shop: …", "Bo bought Planks ×20 for $1.40", "You sold 1
            Bandage  +$0.07"). The wallet's change reaches every screen with the next snapshot.
            `ShopFlowTests` (4); the smoke goes shopping in the first Prep the wallet allows
            (`shop-counter.png`, `shop.png`)
      - [x] the tools: the Axe ($0.80) and the Pickaxe ($1.00) are on the counter from shift 1
            (nine cards now), never as specials — see harvesting below
      - [x] **The first blueprint: Fortify** (doc 10 §3 bp_defense, doc 04 §1.3, doc 05 §4;
            design choice 79). "Blueprint: Fortify", $3.00 from shift 2, once per run and the
            whole team's: nothing lands in the pockets, the card says "Once per run, for the
            whole team" and then "The team owns it", and the feed "Blueprint: Fortify: the team
            can build Stone Wall and Spike Strip now · [B]". The **Stone Wall** (4 Stone, 800
            HP, a dry-stone wall that joins the wooden ones at a corner) and the **Spike Strip**
            (2 Iron Ingots, 150 HP, a plate of iron spikes: in nobody's way — carriers walk over
            it, the raiders' paths go across it — and 15 HP a second off every raider standing
            on its tile, never off a carrier; content's new `spikes` behaviour with
            `params.damagePerSecond`, validated). Without the blueprint their ghosts say "Needs
            the Blueprint: Fortify from the shop". The tenth card of the shop has the key 0.
            `FortifyTests` (5), `BuildFlowTests` (1 new: Ada buys it with the card's key, Bo
            builds with it and walks over the strip), `ContentValidatorTests` (1 new); the smoke
            buys it in shift 2 and builds a strip (`fortify-*.png`)
      - [x] **The bike, the first vehicle** (doc 04 §3.1, doc 06 §3 "S with driver prediction",
            doc 10 §1.3 and §3; design choice 82)
            - [x] *In the sim.* `content/vehicles` (validated: unknown or hand-carried cargo,
                  seats other than 1, speeds, rates, radius) has the **Bike**: 8 m/s on the road
                  (the street and the Post Office yard), 5 off it, 150 HP, the `bike_cargo` rack
                  of 2x8. The shop sells it (`kind: vehicle`, $1.20 from shift 1, the card after
                  the Shovel; the blueprint's key moves one on, to the **equals key** in a shift
                  with the First-Aid Kit on special): one for each carrier
                  present, parked on the free tile nearest the counter. `Mount` (in reach,
                  nobody on it) puts the carrier into the saddle where the bike stood; from then
                  on the bike is part of the rider's movement state (`PlayerMoveState.Ride`,
                  `RideSpeed`, `HeadX/Z`) and `PlayerMovement.Step` rides it — the front follows
                  the steer at 200°/s, the speed comes up at 5 m/s², hard back brakes at 10, let
                  go it rolls out at 3, a wall takes the speed it cannot make good, the pockets'
                  weight does not slow it —, the same step on the server and in the rider's
                  prediction. The **jump key gets off** (predicted too), and so do going down and
                  losing the connection; the bike stays parked where it was. The rack is the
                  rider's to open, from the saddle anywhere. Bikes are the team's until the run
                  ends. Protocol `m1.15` (the `Mount` request; `VehicleAdded` / `Mounted` /
                  `Parked` / `VehiclesCleared`; the vehicles in the Welcome; the ride, its speed
                  and heading in the own snapshot, the ride and its heading per player).
                  `VehicleTests` (11), `CodecTests`, `ShopTests`, `ContentValidatorTests`
            - [x] *On screen* (doc 09 §2.4 prompts, §3 "vehicles"). A postman's bike: a red
                  diamond frame, black tyres on spoked wheels that turn with the ground covered,
                  a sprung leather saddle, swept bars with a lamp, and a rack over the rear wheel
                  with the canvas mail satchel that is its cargo; parked where it was left, under
                  its rider while ridden (the local rider's where the prediction has them, the
                  others' where their body is drawn, up on the saddle and turned the way the bike
                  points). Beside a parked one, looking at it: "Ride Bike  [E]", a tap gets on.
                  In the saddle with nothing else in view the prompt is "Open Bike cargo  [E]   ·
                  [Space] get off": E opens the rack on the right of the inventory screen, Space
                  gets off. The card says "One for each carrier · parked by the counter", greyed
                  "A Bike for each of you already". Feed lines ("The Bike stands by the counter ·
                  look at it and [E] to ride", "You are on the Bike · [Space] gets off · [E]
                  opens its rack", "Ada got on a Bike", "You got off the Bike", and why a saddle
                  was refused). The tracker plates step aside while the shop's cards are up (the
                  twelfth card sits in their corner; the wallet is on the cards' title).
                  `VehicleFlowTests` (1: bought with the card's key, the prompt, E, 8 m/s down the
                  street with the prediction within a tick of the server every tick, the heading
                  the others see, the rack from the saddle, the jump key off on the rider's end
                  at once, a late joiner finds it parked); in the smoke the host buys one in
                  shift 2's Prep, gets on through its prompt, rides the street at 8 m/s, opens the
                  rack, gets off, and in the Lobby no bike is left on either end (`bike-*.png`)
      - [ ] the other blueprints (they need belts, sorters, vehicles, turrets), the other
            vehicles, hires and services
- [x] **Perk system** (StatSheet, modifiers, team/personal, prerequisites, exclusions) with 11
      perks (doc 01 §2.5 and §4, doc 07 §6, doc 08 §2.9, doc 09 §2.10; design choice 66)
      - [x] *The stat sheet.* `content/perks/perks.json` (validated: unknown stat, op, category,
            rarity, scope, excluded perk; a team perk that stacks; a personal perk on a team
            stat), a closed `Stat` enum of fifteen numbers, `StatSheet` (base × every mul + every
            add). A team perk is held once by the team, a personal one by its holder up to
            `maxStacks`; exclusions hold in both directions. Eleven perks, each acting in the sim:
            Long Legs, Quick Hands, Strong Back, Second Wind, Postal Sprint (personal); Union Rep,
            Stamp Collector, Fragile Handling, Grace Period, Early Warning, Union Muscle (team).
            `PerkTests` (23)
      - [x] *The Draft.* Each card's rarity is rolled first (60 / 30 / 10, Rare +5 per shift),
            then a perk of it that somebody here can still take; one card each (`PickPerk`), the
            perk is theirs at once; a team card is gone for the others once taken; the Draft ends
            as soon as everybody present has chosen, and at 30 s the clock gives the first open
            card to whoever has not. Who is away gets none; who comes back mid-Draft finds the
            table as it stands. Perks end with the run. Protocol `m1.10` (`DraftOffer`,
            `PerkPicked`, the `PickPerk` request; perks, offer and picks in the Welcome).
            `DraftTests` (14), `DraftFlowTests` (6), `CodecTests`
      - [x] *On screen.* The three cards in the middle of the view — key, name, category badge, a
            frame in the rarity's colour, what it does, "Team perk" / "Personal perk · stacks to
            3 · never with …", and who took it as soon as they did; a card not open to you is
            greyed and says why ("The team has it", "Not with Heavy Boots", "You hold all you can
            of it"), your own is framed green. Keys 1–3 take a card (and are the hotbar's again
            once you have chosen). Under the cards the 30 s as a bar and the run's perks so far;
            the hint under the top plate says "Take a perk: [1] [2] [3] · 1 / 2 have chosen",
            then "You took Union Rep · waiting for 1 more"; a "Perks · team 1 · yours 2" tracker
            plate for the rest of the run; feed lines ("Bo took Union Rep for the team", "You
            were given Long Legs"). The smoke reads the cards off the screen against the
            server's, presses a card's key and finds the perk on both ends (`draft1.png`)
      - [x] **Rerolls** (doc 01 §2.5 "one free reroll per player per run", §5.2 a second from
            Postal Rank 4, doc 09 §2.10 "reroll button with remaining count", doc 11 §10; design
            choice 91). Before choosing, R or the button under the cards draws three new cards
            of the player's own — none of those they had, all open to them, from the Draft's perk
            stream — and the others keep the shared ones. `rerollsPerRun` (1) and
            `rerollSecondRank` (4) in the balance; the rerolls come back with a new run. The card
            taken, the clock's pick and the Welcome of who comes back mid-Draft all go by the
            player's own cards; a pick is shown on others' screens by its perk, not its number
            ("Taken by Ada" only on the card of the same perk). `NoRerolls` / `NoNewCards`
            refusals, feed lines ("You drew new cards · 0 rerolls left this run"), the hint's
            "[R] new cards". Protocol `m1.18` (the `Reroll` request; the offer event to each
            player with `reroll` and `rerollsLeft`; rerolls and the pick's perk in the Welcome).
            `DraftTests` (+4), `DraftFlowTests` (+2), `CodecTests`; the smoke's first Draft
            clicks the button and checks the new cards on both ends (`draft-reroll` shot)
      - [ ] the personal-perk cap (M4), the remaining perks of the doc's list (they need
            buildings, vehicles, the shop)
- [x] Lobby with seed, archetype, kit; join-in-progress in Prep; disconnect grace
      - [x] a Lobby the host starts from; joining in Lobby and Prep
      - [x] **The 120 s disconnect grace** (doc 06 §6): who loses the connection outside the
            Lobby stays where they stood — "Bo (away)" over their head, not moving, not hurt, not
            hunted, pockets on them, seat held — and the feed says "Bo lost the connection — 02:00
            to come back". The same account back within the two minutes is the same player (id,
            body, pockets), in any phase, told what they missed ("Bo is back"); otherwise the
            pockets lie in a bag where they stood and they are gone ("Bo did not come back"). Prep
            does not wait for them, the next shift counts without them, the host role passes on.
            Protocol `m1.9` (`PlayerAway`, `PlayerBack`, an `away` flag per player, an account in
            the Hello, the raid / respawn / protection ticks and the loot on the ground in the
            Welcome). `AwayTests` (18), `AwayFlowTests` (9), `CodecTests`, `ProfileTests`; the
            smoke drops an ENet guest in Prep, reads the name tag and the feed on the host's
            screen and brings them back as Player#2; design choice 65
      - [x] **The starting kit, picked in the Lobby** (doc 03 §4.4, doc 01 §5.2, doc 06 §5–§6;
            design choice 86). `content/kits` (validated: unknown item or vehicle, more than one
            stack's worth, a rank under 1, a default that is not open from rank 1): **Land**
            (rank 1, the default: Axe, Fiber ×4; the team Log ×10 and a Bike), **Sea** (rank 2:
            Axe, Rope ×2; the team Log ×10), **Pipes** (rank 10: Pickaxe; the team Iron Ingot
            ×10). The Hello carries the player's Postal Rank from their profile; `SetKit` in the
            Lobby takes a kit up to it (`RankTooLow` otherwise, `WrongPhase` once the run is on).
            As the run starts every player present gets their kit's personal items in the
            inventory; the host's kit gives the team its items in the chest by the Post Office
            (the map's Depot) and its vehicles parked by the counter; who joins in Prep gets
            theirs on the way in, who comes back after losing the connection not twice; every
            run anew. On screen: **K** picks the next kit open at your rank, the Lobby's hint ends
            "[K] kit: Land", the feed "Your kit: Sea — Axe, Rope ×2 for you · Log ×10 for the
            team", "Your Land kit is in your pockets: Axe, Fiber ×4", "The team's kit (Ada's Land
            kit): Log ×10 in the chest by the Post Office · a Bike by the counter". Every
            player's kit is in the snapshot. Protocol `m1.16` (the Hello's rank, the `SetKit`
            request, `KitGiven`, a kit byte per player). `KitTests` (4), `KitFlowTests` (1),
            `CodecTests`, `ContentValidatorTests` (1 new); the smoke checks the Land kit at the
            first Prep, then walks to the chest and puts the Axe and Fiber in with the Logs, and
            rides the kit's bike in shift 2 (its card says "A Bike for each of you already")
      - [x] **The world and its seed, picked by the host in the Lobby** (doc 01 §1 and §5.3,
            doc 06 §5, doc 09 §2.2; design choice 87). `SimWorld.WorldChoices`: the test street
            and the seed's Small Island. `SetWorld` (host, Lobby: `NotHost` / `WrongPhase`
            otherwise) builds the map and swaps it in where the old one stood — the Intake stays
            the same container, the map's chests are new ones, nodes, what is built, perks and the
            shop start afresh, the mail and the raids follow the new seed, every carrier stands on
            the new pad — and sends one reliable `WorldChanged` (id, seed, hash, the chests'
            containers): every client builds the map itself, checks the hash as at the Welcome
            (a mismatch ends the connection) and swaps its world, and the screen is built anew
            for it (out of the tree, as the first time). Who joins later is welcomed into it. On
            screen in the Lobby, three plates where the shift's are: the world and its seed as a
            string to share ("Small Island · PM1-SMALL-2A94F8CE", doc 01 §5.3 without stamps),
            the kit ("Kit: Land · [K]"), and for the host "[V] world · [N] new seed"; **V**
            steps through the worlds from the same seed, **N** draws a new one; the feed "Ada
            chose Small Island · PM1-SMALL-00000003 · 46 houses, 5 districts". Protocol `m1.16`
            (the `SetWorld` request, `WorldChanged`). `WorldChoiceTests` (2), `WorldFlowTests`
            (1), `CodecTests`; the smoke, back in the Lobby after its run, reads the plates, goes
            to the island with V (the screen rebuilt, the host on its pad, out of the saddle),
            draws a new seed with N, and goes back to the test street from its own seed for the
            stages that follow (`lobby-island.png`)
- [x] Content pipeline: JSON defs, validator in CI, hot reload
      - [x] JSON defs and the validator (`tools/validate-content.sh`, run by `tools/smoke.sh`)
      - [x] **The CI job** (doc 07 §10; design choice 89). `.github/workflows/ci.yml`: three jobs
            on every push and pull request — the content validator, the Sim and Net tests, and
            the headless smoke (after the validator; Godot .NET 4.7.2, the csproj's SDK, fetched
            from the release page and cached, the project imported once). Each job is a stage
            of `tools/ci.sh` (`content`, `test`, `smoke`; all three without arguments), so the
            box runs exactly what CI runs. The content stage also proves the validator still
            fails: a copy of the content with a recipe for an unknown item must be turned away,
            naming it. Not run on GitHub from here (nothing is pushed); every stage passed
            locally. The export of the dedicated server and clients (doc 07 §10's second line)
            waits for export presets.
      - [x] **Hot reload, F6 in a debug build** (doc 07 §6; design choice 90).
            `ContentDb.ReloadFrom` loads and validates the files as at boot; if every table
            still has the same ids in the same order and the maps and street names are the same,
            the new values are copied into the defs already loaded (their defs inside — a
            recipe's Log, a bike's cargo grid — stay the loaded ones), the balance table is
            swapped in place and the content hash is the new one. Then the server reads its
            numbers again and applies the perks taken again over them (a carrier's health keeps
            its share of a new maximum), the host's client predicts with the new numbers, the
            screen's shots and swings read theirs, and only a guest with the new content gets in
            (`ServerRuntime.ContentReloaded`, `ClientRuntime.ContentReloaded`). An id added,
            removed or moved, a changed map or broken content is refused, nothing changes, and
            the feed says what was in the way ("Content not reloaded: …"; the log has all of it).
            Only a host alone in the game may: a guest's content could not follow.
            `ContentReloadTests` (6), `HotReloadFlowTests` (the prediction keeps with the
            server at a new walk speed; a guest on the old content is turned away); the smoke's
            first Prep reloads through `res://content` with the walk speed changed, then a
            broken balance.json, then the files as they are, and checks each.
- [x] Results screen and MetaProfile persistence (XP only) — the run / shift loop above. The
      unlocks table is not wired yet.
- [ ] Resource nodes and harvesting (wood, fiber, stone, ore); hand-built Wooden Wall and Chest
      from harvested materials
      - [x] a chest in the world, placed by the map (nit 9)
      - [x] **The nodes in the sim** (doc 02 §3.9, doc 08 §2.3 and §2.8; design choice 72).
            `content/nodes/nodes.json` (validated: unknown prop, item or tool rule, a prop variant
            claimed twice, a node no tool can work, a tool for what no node gives) makes the
            map's own scenery
            give: every Tree is wood (Logs, 5 hits, 2 a hit with the Axe, 1 by hand), a Bush
            Fiber (3 hits of 3) or Berries (2 hits of 2), a Boulder Stone (6 hits of 3) or, one in
            three, an Ore Vein (Iron Ore, 8 hits of 2) — the last two only with the Pickaxe in the
            hand. 92 nodes on the test street. `Harvest` is one hit: in reach, in Prep or
            Delivery, not faster than a swing (0.6 s), and only if what it gives fits in the
            pockets (a hit that does not fit is not spent). A node worked out stays where it is —
            a stump, a bare twig, rubble — and gives nothing; the bushes are full again when the
            next shift begins, everything with the next run. Protocol `m1.12` (the `Harvest`
            request, `NodeHarvested`, `NodesRegrown`, the worked nodes in the Welcome).
            `HarvestTests` (11), `CodecTests`, `ContentValidatorTests`
      - [x] **The nodes on screen** (doc 09 §2.4, the interact prompt's "harvest"). Looked at from beside it a node has a
            prompt — "Pick Bush · Fiber x3 a hit · 3 hits left [hold E]", "Chop Tree · Log x1 a
            hit (more with an Axe) · 5 hits left [hold E]", in red with the ✗ "Boulder · needs a
            Pickaxe in the hand" or "Berry Bush · no room in your pockets for Berries x2". E held
            fills the bar under the prompt once a swing; at its end the hit is asked for and the
            hammer swings in the hands (the others see the swing on the carrier's body). The feed
            counts a run of hits in one line ("You gathered Fiber x9", "Ada gathered Log x4") and
            says "The bushes have grown back". Berry bushes carry red berries, an Ore Vein rust-
            red lumps in the rock; the nodes are their own mesh batch, drawn anew only when one
            runs out or grows back. `HarvestFlowTests` (4); in the smoke the host picks a bush
            clean, is refused at a boulder, chops a tree down by hand, looks at a Berry Bush and
            an Ore Vein, and sells the lot at the counter (`harvest-*.png`)
      - [x] **Building by hand, in the sim** (doc 04 §1, doc 08 §2.6–§2.7; design choice 77).
            `content/buildings` and `content/recipes` (validated: a behaviour nothing honours
            yet, a footprint other than one tile, a recipe that makes an item, takes time, names
            an unknown input or a card that is no blueprint, a building without its recipe) give
            the Wooden Wall (3 Logs, 300 HP, turned two ways) and the Chest (4 Logs, 200 HP, a
            chest's 8×4 grid). `PlaceConstruct` puts one on a tile within 8 m in Prep or
            Delivery — open ground only: not the street, not where a house, tree, fence, mailbox,
            the Intake, the counter or the pad is, not onto a carrier or a raider — out of the
            Logs in the pockets (inventory first). `RemoveConstruct` takes it down for all of
            its Logs in Prep, half in Delivery, less for what it has lost of its HP; a chest
            only once it is empty. Walls stand in everybody's way across their tile and close
            the corner where two meet; a chest is hopped over. The raiders path round what is
            built; shut out, they break the wall in their way (a blow of their damage every
            attackRate: three Raiders are through a Wooden Wall in about 10 s), and a blow at a
            carrier right behind a wall lands on the wall. A broken chest spills into a bag.
            What is built stands from shift to shift and is gone with the run. Protocol `m1.13`
            (the two requests, `ConstructPlaced` / `Removed` / `Damaged` / `ConstructsCleared`,
            what stands in the Welcome). `BuildTests` (29), `CodecTests`, `ContentValidatorTests`
      - [x] **Building by hand, on screen** (doc 09 §2.7 Build mode, doc 09 §4 "B"; design
            choice 78). **B** puts Build mode up in Prep and Delivery ("Building is done in
            Prep and during Delivery" in the feed otherwise, and it comes down by itself with
            the phase or a fall). In the hotbar's place (two rows at most, clear of the feed
            and the trackers — the smoke checks) the recipe bar — "[1] Wooden Wall · Log x3
            [2] Chest · Log x4", the chosen one green (amber when the pockets cannot pay for
            it), the others red when they cannot — and the keys under it ("[LMB] build [R] turn
            [hold RMB] take down [Q] pick [B] done"). The ghost stands on the tile of the ground
            the crosshair is on (up to 14 m), a see-through palisade or chest and the tile it
            takes, **green where it can be built and red where not**, and the prompt line says
            why: "Wooden Wall · Missing 3 Log", "On the street: it stays open for the mail",
            "Something stands there", "Somebody is in the way", "Too far away", "From shift N",
            "Needs the … from the shop". The number keys choose, R turns, the left button builds
            on green; on something built the prompt is "Take down Wooden Wall · Log x3 back
            [hold RMB]" (less with lost HP, "· 180/300 HP"; "empty it first" for a chest with
            something in it) and the right button held 0.5 s fills the bar and takes it down;
            Q picks its recipe and turn. Esc puts the mode down before it lets the mouse go.
            Built chests open with E like the map's. In the world a Wooden Wall is a palisade
            of pointed logs on two rails along its arms — two walls that meet close their
            corner on screen as in the sim —, darker and leaning under half its HP; a Chest
            is the map's banded chest. Feed lines "Ada built a Wooden Wall", "You took down a
            Chest", "The raiders broke a Wooden Wall". The client mirrors what stands (Welcome
            and the four events), walks against it in its own prediction, the delivery bot
            paths round it. `BuildFlowTests` (4); in the smoke the host builds a turned wall
            with the tree's Logs, sees the ghost red out of reach, takes the wall down, builds,
            opens, closes and takes down a Chest, builds the wall again and leaves it for the
            run — gone on both ends in the Lobby (`build-*.png`)
      - [x] **Sand and the Shovel; tools drawn in the hand** (doc 02 §3.2 and §3.9, doc 10
            §1.1–§1.2 and §3; design choice 80). The test street has a **beach**: the map's new
            optional `beaches` (tile rects, `TileType.Beach`, walkable open ground that can be
            built on) lays sand in its south-west corner, towards the harbour. On it lie **Sand
            Piles** (`PropKind.SandPile`, grown from a random stream of their own, so no tree of
            the street moves: the scenery key reads a beach as grass) — `sand_pile` in
            content/nodes: 4 Sand a hit, 4 hits, full again with the next shift, only with the
            **Shovel** (content/items/tools, harvests `sand`), $0.90 on the counter from shift 1:
            the eleventh card, on the **minus key** ("[-]" — the blueprint moved there, the
            Shovel stands with the other tools). A heap of pale sand with shells and pebbles, a
            low ring round a hollow when dug out; the ground shader draws the beach's tiles as
            rippled sand. **Tools in the hand**: an Axe, a Pickaxe or a Shovel in the held slot
            is drawn in the right hand of the first-person view for as long as it is held, and
            it is what swings — at a node and at a raider (the blow is still the hammer's) —;
            the cannon still comes up for a shot. The others see it in the carrier's fist: the
            snapshot carries a `HeldTool` byte per player (protocol `m1.14`). `HarvestTests` (2
            new: the pile wants a Shovel and regrows; the beach is open ground and moves no
            tree), `HarvestFlowTests` (1 new: the prompt, the dig, the tool seen by the other
            client), `CodecTests`, `ShopTests`, `ContentValidatorTests`; in the smoke the host is
            refused at a pile with bare hands, is handed a Shovel, holds it in view and digs the
            pile out, and sells the Sand (`harvest-sand_pile-*.png`)

- [x] **The Gate and the Alarm Post** (doc 05 §4, doc 08 §2.6, doc 10 §2, doc 11 §10; design
      choice 81), the two defences without a blueprint
      - [x] *In the sim.* The **Gate** (`gate`, behaviour `gate`: 4 Logs and an Iron Ingot, 500
            HP, turned two ways) joins the walls in a line; carriers walk through it — their
            movement, the client's prediction and the delivery bot's tile paths
            (`TilePathfinder.Find(carrier: true)`) — and the raiders treat it as a wall: their
            paths keep off it, shut out they strike it, and it is cover. The **Alarm Post**
            (`alarm_post`, behaviour `alarm`: 2 Logs and an Iron Ingot, 100 HP, params
            `warningBonusSeconds` 15 and `revealRadius` 40, validated) stands in the way like a
            chest; every post within 40 m of the raiders' way in rings the raid in 15 s earlier,
            to 45 s in all (`waves.json` `maxWarningSeconds`, perks included) — built or taken
            down in Prep or in Delivery before the warning, it moves the warning; once the
            raid is announced it stays. A raider within 40 m of any post is marked
            (`RaidRules.Revealed`, `ClientWorld.MarkedEnemies`). Build prompts say "rings the
            raid in 15 s early" or "too far from the raiders' way in to ring early", the raid's
            feed line "… · 30 s of warning with the Alarm Post", the raid tracker "· 3 by the
            alarm". `GateAndAlarmTests` (6), `BuildFlowTests` (1 new), `BuildTests`,
            `ContentValidatorTests`
      - [x] *On screen.* A Gate is two squared posts with pointed caps under a beam, in the
            palisade's line (what joins it from the sides is palisade), and two plank leaves
            with battens and iron straps that swing open while a carrier is within 2.6 m and
            shut behind them. An Alarm Post is a tall post on a footing with a little red roof,
            a brass bell on a crossbar and a lamp on top that flashes red while a raider is
            within its 40 m. A raider within reach of a post wears a red arrowhead over its
            head, seen through walls. Build mode's recipe bar now has six cards: three rows of
            the smaller font between the feed and the bottom edge, the keys line over them (the
            smoke checks every card against the bar, the margin, the keys and the feed). In the
            smoke the host builds a Gate turned across the way, walks through it as it swings
            open, builds an Alarm Post in range (its prompt says so), and in the shift's raid the
            feed names the post's warning, the lamp flashes and the raiders are marked
            (`gate-*.png`, `alarm-*.png`)

Next in this order: the other blueprints and vehicles wait for belts, sorters and turrets (later milestones).

### 4. M2 — Automation (doc 12 M2, doc 04), in the docs' order

Doc 12's M2 "Systems" list, the parts of it in doc 04's order (§1 building, §2 item transport,
§2.3–§2.6 splitters, sorters, inserters, storage, §3 vehicles, §3.3 ports). A box is ticked when
the whole line exists; the sub-lines say which parts do.

- [ ] Build mode with ghost validity, drag lines, deconstruct, pipette; construct registry and
      placement validation; terrain flattening deltas
      - [x] Ghost validity, deconstruct, pipette (M1, above)
      - [x] **Drag lines** (doc 04 §1.1, doc 09 §2.7). For belts and walls (`BuildingDef.Drags`)
            the attack button pressed on a tile begins a line, held it runs along the row or the
            column the crosshair is further along (up to 16 tiles, `BuildRules.MaxLine`), and let
            go it is laid: one `PlaceLine` request (protocol `m2.0`), every tile judged by itself
            on the server, built from the start of the line on until the materials run out. A
            belt faces the way the line was drawn, a wall stands along it; a press let go where it
            began builds one tile as before. The ghost is every tile of the line, green or red
            each (`ClientWorld.LineStates` does the server's sums: tiles past what the pockets
            hold are "Missing"), the prompt "Lay 5 Conveyor Belts · Plank x5, Iron Ingot x5 [let
            go]", the feed one line ("You built 5 Conveyor Belts"). `BeltTests`,
            `BeltFlowTests` (the gesture through `BuildController`, a wall down a column)
      - [ ] Terrain flattening deltas
- [ ] Belt segments (compiled runs, two lanes, ramps, elevated), splitters, mergers; Intake
      outfeed; endpoints into mailboxes, containers, vehicles
      - [x] **Conveyor Belt Mk1** (doc 04 §2.1, doc 10 §2.1, doc 07 §8; design choice 94).
            `belt_mk1` (behaviour `belt`, 80 HP, a Plank and an Iron Ingot, 2 m/s, four ways,
            flat: walked over and laid under the feet). `Automation/BeltNetwork` compiles the
            belts into **segments** — from a head with no single feeder behind it, tile after tile
            while each is fed by the one before it alone (corners included), so a merge starts a
            segment and a loop is one segment feeding itself — named by their head tile, so the
            server and every client compiling the same tiles agree. **Two lanes**, 0.5 m apart
            (Cargo takes both and 2 m: `kinds.json` beltLength 2.0), advanced in one pass a
            segment, front first, each item up to the one ahead in its lane. **Endpoints**: the
            next segment's head (straight on an item keeps its lane, from the side it takes the
            lane of that side), a **mailbox** (the tile it faces holds one: in Delivery, at the
            destination type's insert rate, by the hand's rules; mail it would not take as a
            match waits at the end and the line backs up), otherwise the end holds what comes.
            Taking a belt down (or losing it) puts the mail on it back into the Intake; the rest
            keep their place by tile. A belt's delivery pays as a hand's, credited to nobody ("A
            belt delivered 1 Letter to 4 Larch Lane"). *On screen*: a steel frame on legs,
            yellow-capped rails, a dark rubber belt with pale chevrons, a corner as an L
            (`ConstructsView.BeltTile`); the mail riding it as one MultiMesh (`BeltItemsView`),
            an envelope flat and a parcel standing, in the colour of its house. `BeltTests` (7),
            `BeltFlowTests` (4), `CodecTests`, `BuildTests`, `ContentValidatorTests`; in the smoke
            the host drags five belts to a mailbox, three letters ride to its end and wait (Prep),
            the same on both ends and drawn, and in Delivery the mailbox takes them
            (`belt-drag`, `belt-line`, `belt-mail` shots)
      - [x] **Intake outfeed** (doc 04 §2.6; design choice 95). A belt on the tile north of the
            Intake's, facing north (`BeltNetwork.OutfeedTile`, `OutfeedRotation`), is fed by
            the Intake in Prep and in Delivery: the oldest mail there first (spawn order, FIFO by
            mail id), one piece a tick while the belt's head has room, the Intake's grid and
            backlog following. A chute out of the counter's north end and a yellow arrow painted
            on the tile show where; a belt ghost there says "fed by the Intake" (or "[R] to face
            away from the Intake"). The map chest moved a tile up and over on the test street and
            in the generated towns, out of the outfeed's way. `BeltTests` (FIFO, only the belt
            facing away; on 20 island seeds the outfeed tile takes a belt and leads somewhere); in
            the smoke the host drags two belts north out of the outfeed, the Intake's oldest mail
            rides them the same on both ends (`outfeed-drag`, `outfeed-mail`), and taken down they
            give it back to the Intake. The Presort perk (by street) comes with the perk pool
      - [x] **Splitters and mergers** (doc 04 §2.3, doc 10 §2.1; design choice 96). `splitter`
            and `merger` (150 HP, two Iron Ingots and a Plank, four ways, low enough to walk
            over). Each is a one-tile segment of its own in the belt network, so mail crosses it
            as it crosses a belt and the clients follow it by the same events. A **splitter**
            takes mail from behind only and hands what reaches its end to front, left and right
            in turn, skipping a way with no room; with every way full it backs up. A **merger**
            takes from back, left and right in turn — an input whose turn it is holds the others
            back only while it has mail waiting — onto its one output. Drawn as the belt under a
            steel housing with yellow arrows on its roof, out for a splitter and in for a merger.
            The recipe bar takes a fourth row (the feed goes up 18 px while Build mode is up).
            `BeltTests` (splitter round-robin and skipping a full way, merger in turn),
            `BeltFlowTests` (a client's mirror through a split-and-merge loop), `BuildTests`,
            `ContentValidatorTests`; in the smoke a Splitter is built by its key (`splitter`
            shot). The optional per-output kind filter waits for the filter panel the Address
            Sorter brings
      - [x] **Fast Belt** (doc 04 §2.1 Mk2, doc 10 §2.1, §3; design choice 97). `belt_mk2` (100 HP,
            a Plank and two Iron Ingots, 4 m/s) behind `bp_fast_belts` (Blueprint: Fast Belts,
            $5.00, from shift 3, once a run for the team). It shares the Conveyor Belt's key of
            Build mode: recipes now have a `group`, the wheel steps through a group while Build mode
            is up, the key remembers the choice (`BuildController.Cycle`, `Chosen`,
            `ContentDb.RecipeKeys`). Drawn with blue rail caps and doubled chevrons.
            `FastBeltTests` (content, refused without the blueprint, bought in shift 3 and laid
            after two Conveyor Belts: a segment of its own at 4 m/s), `BeltFlowTests` (the wheel and
            the key on a client), shop tests; in the smoke the wheel on the belt key shows "Fast
            Belt 2/2", red for want of its blueprint, and back
      - [x] **A carrier carried along, pushing a belt** (doc 04 §2.1 "player operation", doc 11
            operated multiplier 1.5; design choice 98). Standing on a belt, a splitter or a merger
            (grounded, alive) a carrier is moved the way it runs at its rated speed on top of their
            own walk, and stands on its running surface (`BeltNetwork.SurfaceHeight`, 0.36 m) —
            in `PlayerMovement.Step`, so a client predicts it exactly. Held interact at a belt
            (the new prompt "Push the Conveyor Belt · ×1.5 while held [hold E]", "Pushing the
            Conveyor Belt · 3.0 m/s") sends `PushBelt` every 0.4 s (protocol `m2.1`); the server
            gives the segment 0.7 s of push (`beltPushMultiplier`, `beltPushSeconds` in
            balance.json) and tells everybody (`BeltPushedEvent`), each side counting it down in
            its own steps. `BeltRideTests` (carried at 2 m/s and set down off the end, predicted
            exactly, a push at 3 m/s that runs out, refused out of reach or off a belt),
            `BeltFlowTests` (the prompt, the push on both ends, the ride with nothing to correct),
            `CodecTests`; in the smoke the host pushes the line from beside it and rides it 2 m in
            a second (`belt-push` shot)
      - [x] **Ramps and elevated belts** (doc 04 §2.1 elevated variant, §1.1 street crossings,
            doc 10 §2.1; design choice 99). `belt_mk1_elevated` (Elevated Belt, 80 HP, two Planks
            and an Iron Ingot) runs one level (2.2 m) up on two posts and may stand on a street
            (`BuildingDef.OnStreet`; a ground belt there is still "OnStreet"). `belt_mk1_ramp` (Belt
            Ramp, 120 HP, three Planks and two Iron Ingots) is the first construct of two tiles
            (`BuildingDef.Length`, footprint [1, 2]): built on a tile it takes the one in front too,
            both must be open (`BuildRules.CheckPlacement`), one `Construct` stands on both, taken
            down by either; R turns it through 8 ways, four up and four down (the prompt says "up a
            level the way it faces" / "down …"). In the belt network a tile has a height mail comes
            in and goes out at (`InLevel`, `OutLevel`, in half levels); mail is handed on only where
            they meet, a ramp takes mail from behind only, a mailbox only from a belt on the ground
            and the outfeed feeds only one. Mail is drawn at its height along the slope
            (`BeltNetwork.HeightAt`). Neither carries a walker: under an elevated belt the street
            stays open. Both are on the belt's key (the wheel: 3/4 and 4/4). `RampTests` (content;
            two tiles, refused onto the street, taken down by the second; a line over Larch Lane up
            a ramp, over two elevated belts and down another with a letter riding it; no hand-off
            where heights differ, none into a mailbox from above; walking under), `BeltFuzzTests`
            with ramps, elevated and fast belts in the mix, `BeltFlowTests` (a client builds the
            crossing, the same segments, mail and checksums on both ends, a late joiner's ramps
            on two tiles); in the smoke the wheel builds a Belt Ramp (`ramp` shot) and an
            Elevated Belt on the street (`elevated` shot). Crossing another belt (two constructs
            on one tile) waits for a construct layer over the ground one
      - [x] The keys line of Build mode had grown into the tracker plates at the bottom right
            (with "[wheel] tier" it ran to x 1010 of 1280; before it, to about 967): it is
            shorter and drawn at 14 px while Build mode is up, and the smoke measures its words
            against the recipe bar's span
      - [x] Endpoints into containers: the Depot (see the Depot under M2's sorting line); vehicles wait for the Mail Truck
- [ ] Belt replication: LaneInsert/Remove/Checksum/State; client visual sim; interest management for segments
      - [x] Events `BeltState` (a segment whole: when compiled anew, to a joiner after the
            Welcome, on request), `BeltItemAdded`, `BeltItemMoved` (end to the next head),
            `BeltItemRemoved`, `BeltChecksum` (every 2 s a segment: count and a hash of the mail
            lane by lane in order); a client whose checksum is off asks `BeltResync` and gets the
            segment whole. The client runs the same `BeltNetwork` each tick without endpoints, so
            nothing is drawn past an end before the server says so
      - [ ] Interest management for segments (everything is global, as for the rest so far);
            the M2 bandwidth and 5000-item acceptance figures
- [x] Address Sorter with filter UI; Inserters (and the Long Inserter); Depot
      - [x] **Address Sorter and its filter panel** (doc 04 §2.4, doc 09 §2.7, doc 10 §2.2–§3,
            doc 06 §3 ConfigureConstruct; design choice 103). `address_sorter_mk1` (behaviour
            `sorter`, 500 HP, four Iron Ingots and six Stones, footprint [2, 2]) behind
            `bp_sorting` (Blueprint: Sorting, $4.00, from shift 1). A construct may now be two
            tiles wide (`BuildingDef.Width`, `TileCount`; `Construct.TileOf`, `CentreX/Z`; a solid one
            pushes walkers from the middle of its tiles). In the belt network a sorter is a
            `SorterNode`: a belt facing into the tile it was built on, from behind, ends in its
            buffer (8); it looks at one piece every 0.5 s (`throughputPerSecond` 2) and puts it on the
            head of the belt out of its front, left or right by the first of those whose filter
            catches it, else out of its overflow (beside the input, going back); with no belt there,
            or no room, it waits and the line backs up. Filters (`MailFilter`: street, district,
            kind; one slot an output) live on the construct; a sorter taken down puts its buffer back
            into the Intake. **The splitter's kind filter**: an output with a kind takes that kind,
            the rest go round the outputs without one (each its own turn). The **filter panel** on
            the right of the inventory screen (`UI/FilterPanel`): E at a sorter, or at a splitter in
            Build mode ("[E] filters"), puts it up; a card for each way out with its key, its filter
            and how much of the Intake's mail it would take now (`SorterStatusEvent` every 0.5 s to
            whoever has it up), the sorter's buffer and counts over them; a click or the output's
            number key steps the filter on through nothing, the streets and districts open by the
            shift and the kinds, a right click back. `ConfigureConstruct` (open, close, set; protocol
            `m2.2`), `ConstructConfiguredEvent` to everybody, filters in the Welcome. Drawn as a
            grey steel machine on a base plate with an orange band, a lit console and framed mouths
            (green in, amber out, red overflow). Build mode's recipe bar takes a fifth row (the feed
            goes up 36 px). `SorterTests` (content, four tiles turned, **1000 pieces turned all four
            ways with no misroute and the overflow exactly the unmatched**, rate and buffer, the
            splitter's filter, the server's requests and status, mail out of a line and back to the
            Intake), `BeltFuzzTests` with sorters and filters in the mix, `SorterFlowTests` (E, the
            panel's text, key 1 on both ends, a late joiner, walking off; the splitter in Build mode),
            `CodecTests`; in the smoke the blueprint is bought by its card's key, the sorter built by
            key 0 (`sorter-ghost`, `sorter`), its filters put up by E and the front set by key 1
            (`sorter-filters`)
      - [x] **Inserter** (doc 04 §2.5, doc 10 §2.2, doc 11 "inserter rate 1.25"; design choice
            104). `inserter` (120 HP, two Iron Ingots and a Plank, no blueprint) on the sorter's key
            of Build mode (recipe group "sorting", doc 09 §2.7's Sorting category; the wheel steps
            between them, so Build mode keeps ten keys). In the tick after the belts
            (`SimWorld.StepInserters`), at its rate, it moves one piece of mail from behind it — a
            chest's or depot's grid in order, the Intake's oldest piece (on the outfeed's tile, facing
            away), or the piece waiting at the end of a belt running into it — to the front: a
            mailbox (in Delivery, by the rules a belt goes by), a chest, a sorter's input, or the head of a
            belt (which it starts, as a sorter's port does). It takes only what the front will take
            and its kind filter lets through (the filter panel, one card "Takes", by E), so nothing
            waits in its arm. A delivery by it is the team's and the feed says "An inserter
            delivered…" (`DeliveredEvent.Machine`; protocol `m2.4`); `InserterSwungEvent` swings its
            arm on every client (a boom with a grab turning from back to front with the piece, and
            back). Drawn as a steel post on a plate with an orange collar and a yellow arrow.
            Build mode lifts the feed 36 px and holds its oldest line back while up (the recipe bar's
            fifth row). `InserterTests` (content, chest into a mailbox at its rate and only its own
            mail, the Intake oldest first onto a belt and a belt into a chest, the kind filter into a
            sorter), `InserterFlowTests` (E and the panel, swings and the feed on a client),
            `BeltFuzzTests` with inserters, `CodecTests`; in the smoke an Inserter on the outfeed by
            the wheel on key 0 puts the Intake's mail on a belt, its arm swinging (`inserter`).
            The Long Inserter: see below
      - [x] **Long Inserter** (doc 04 §2.5, doc 08 §2.6 "reach (1 or 2)", doc 10 §2.2; design
            choice 106). `inserter_long` (120 HP, three Iron Ingots and a Plank, behind
            `bp_sorting`) is an inserter with `params.reach` 2 (`BuildingDef.Reach`, validated 1
            or 2 and only on an inserter): from two tiles behind (a chest's or depot's grid, the
            Intake, the end of a belt running into the tile between) into two tiles in front (a
            mailbox, a chest or depot, a sorter's input, a belt's head, which it starts), over
            whatever stands between (`BeltNetwork.FedBy` / `EndingAt` take a reach). On the
            sorter's key, third on the wheel. Drawn taller, with a boom a tile longer, blue bands and
            a counterweight (`ConstructsView.ArmLength`, `ArmHeight`). `InserterTests` (content and
            the blueprint; a chest into a mailbox over a belt that is not fed; the Intake over a belt
            on the outfeed onto a belt two on, off its end over an empty tile into a chest),
            `BeltFuzzTests` with it, the content pins; in the smoke the wheel on key 0 builds one a
            tile past the outfeed, it puts the Intake's mail on a belt two tiles on, its arm
            swinging with the grab 3.02 m out (`long-inserter`)
      - [x] **Depot** (doc 04 §2.6, doc 10 §2.2; design choice 105). `depot` (behaviour
            `container`, 800 HP, footprint [2, 2], eight Stones and four Iron Ingots, no
            blueprint) with the `depot` grid of 16 × 10 (`beltAccess: any_side`), on the chest's
            key of Build mode (recipe group "storage", the wheel steps between them). A belt on the
            ground running into any of its four tiles from any side ends in it
            (`BeltEndKind.Container`, `IBeltSink.TryStore`): the piece goes into its grid while
            there is room, else it waits and the line backs up; an inserter pulls from it as from a
            chest. A chest is still fed by an inserter only. Its grid is reached from round all its
            tiles (the container sits at its middle with `Reach` its half width, on the server and
            in the client's prompt); it is not taken down with anything in it. Drawn as a ribbed
            steel store between orange corner posts with a roll-up door and the belts' amber band.
            `DepotTests` (content, belts from the west and the south into it, opened from beside it,
            refused removal, an inserter pulling it onto a belt; a chest holds the line); in the
            smoke the wheel on the chest's key builds one (ghost prompt "Build Depot"), E opens it
            with its grid on screen (`depot-open`, `depot`), and it is taken down again
- [x] Pipes (inlet filters, junctions, outlets, underground) behind bp_pipes
      - [x] **Pneumatic pipes** (doc 04 §2.2, doc 10 §2.1, doc 11 "pipe speed 5 m/s, spacing 1 m";
            design choice 107). Behaviour `pipe` with a role (`BuildingDef.PipeRole`): `pipe`
            (Pneumatic Pipe, 100 HP, an Iron Ingot and a Glass; straight, open behind and in front),
            `pipe_underground` (shown as Buried Pipe, 200 HP, twice the materials; straight, on a
            street too, walked and driven over), `pipe_junction` (120 HP; open on all four sides),
            `pipe_inlet` (150 HP; takes from behind, opens in front) and `pipe_outlet` (120 HP; opens
            behind, puts out in front), all behind `bp_pipes` (Blueprint: Pneumatics, $7.00, from
            shift 3) on one key of Build mode (the wheel steps through the five; the Splitter and the
            Merger now share a key, doc 09 §2.7's Transport, so Build mode keeps ten). Straight pipes
            and buried ones are dragged in lines and walked over; the boxes stand. `Automation/
            PipeNetwork`: two tiles are joined where both open towards each other; per outlet a
            breadth-first count of tiles to it; a capsule (one piece of mail) runs the shortest way
            (the lowest direction first on a tie) at 5 m/s. **Routing at the inlet**: the nearest
            outlet it reaches whose filter catches the piece (an outlet with no filter standing
            before a mailbox catches that house's mail), else the nearest default (no filter, no
            mailbox), of those with room (8 sent or waiting, `pipeOutletCapacity`); one a filter
            catches but none with room makes it wait, never a default. An inlet sends a capsule a
            metre's spacing apart (0.2 s) and takes a piece only when it can send it: from the end of
            a belt running into it (`BeltEndKind.Inlet`), from an inserter in front of it, or, on
            the outfeed's tile facing away from the counter, the oldest piece of the Intake it can
            route. An outlet puts its oldest piece out at 2 a second (a mailbox's insert rate if
            slower) into a mailbox (in Delivery; "A pipe delivered…", `DeliveryMachine.Pipe`), a
            chest or depot, a sorter's input, an inlet or a belt's head (which it starts), as an
            inserter does (`SimWorld.TargetOf` shared). A pipe taken down under capsules sends them
            the shortest way left from where they are, or back to the Intake; an outlet taken down
            gives its queue back. Its filter (street, district or kind, as a sorter's) is set on the
            filter panel by E ("PIPE OUTLET · what the inlets send it", "Takes", "this house's mail"
            / "whatever no other outlet takes"). Net: `PipeCapsuleEvent` (the mail, from a tile to
            an outlet: sent, sent round, or to a joiner from where it is), `PipeCapsuleRemovedEvent`
            (protocol `m2.5`); the client runs the same `PipeNetwork` without arrivals.
            *On screen*: a glass tube on a steel stand with orange collars, the capsules (in the
            colour of their house) seen through it (`PipeCapsulesView`), a junction a steel hub with
            four stubs, an inlet a box with a green mouth behind and an outlet one with an amber
            mouth in front, a buried pipe a flush hatch with yellow chevrons (none drawn under it).
            Build mode's recipe cards are now each half the bar wide (ellipsis as a last resort), at
            12 px with a tighter " · ", and the smoke measures every recipe of every key against
            that width. `PipeTests` (content and keys; the blueprint and the street; the Intake by
            filter and default, one capsule each 0.2 s; 5 m/s by the shortest way; a full outlet
            holding the inlet, an outlet and a pipe taken down under capsules; inserter → inlet,
            outlet → belt → inlet, outlet → chest; an outlet before a mailbox in Prep and in
            Delivery), `PipeFlowTests` (a client's capsules on the server's ways, a joiner's, the
            outlet's panel), `CodecTests`, the shop and content pins; in the smoke the server grants
            the blueprint, the wheel on key 0 builds a Pipe Inlet on the outfeed, pipes lead to an
            outlet, the Intake's letters ride drawn in capsules (`pipes`), wait in the outlet, and
            go back to the Intake when the pipes are taken down. Vertical pipes (up buildings) wait:
            nothing is built up a building yet
- [x] Mail Truck; Vehicle Depot with route console; NPC driver behaviour; player takeover
      - [x] **Mail Truck** (doc 04 §3.1, doc 10 §1.3 and §3; design choice 108). `mail_truck`
            (600 HP, 14 m/s on the road and 7 off it, two seats of which the driver's is used, a
            cargo bay `mail_truck_cargo` of 8 × 10 for mail) sold at the counter for $9.00 from shift
            2 once the team owns `bp_truck` (Blueprint: Motor Pool, $5.00, shift 2; shop entries may
            now `require` a blueprint, `ShopItemDef.Requires`, refused `NeedsBlueprint`); a carrier
            may have one of each kind of vehicle (a bike and a truck). It drives on the bike's
            physics, predicted the same, but its body is 3.4 m long: it bumps with a circle at its
            nose and one at its tail (`VehicleDef.Length`, `BodyOffset`). **Fuel**: an Oil Can
            drives it 5 minutes (`fuelSecondsPerCan` 300, tank 600); bought with one can's worth;
            it burns while it rolls, everybody hears the tank every second it is driven
            (`VehicleFuelEvent`, to a joiner too), and run dry it stops and sets its driver down; empty
            it is not driven ("out of fuel — an Oil Can in the hand fills it", `NoFuel`). With an Oil
            Can in the hand, E at it refuels it (`Refuel` request, protocol `m2.6`; `TankFull`,
            `NoOilCan`). The prompts: "Drive the Mail Truck [E] · fuel 05:00 of 10:00", "Refuel the
            Mail Truck with an Oil Can [E] · …", the fuel on the cargo prompt while driving.
            **Loading face**: standing parked (nobody in it), a belt on the ground ending into the
            tile its rear is on loads mail into its bay while there is room (`IBeltSink.TryLoad`), and
            an inserter facing that tile does too; ridden, the line waits. Drawn as a chunky cream
            van after the reference's: dark chassis and bumpers, a cab with dark glass and lit lamps,
            a taller cargo box with the post's red band, an amber roll-up door at the rear, four fat
            wheels turning. `SimWorld.RemoveVehicle` (its mail back to the Intake,
            `VehicleRemovedEvent`) for the smoke and tests. The shop's descriptions of the
            blueprints were shortened so the 17 cards stay one height and inside a 720 p view.
            `TruckTests` (content; sold with the blueprint beside a bike; 14 m/s, burning, dry,
            refused, refuelled and full; the nose bumping into a house; loaded by a belt and by an
            inserter, not while ridden), `TruckFlowTests` (the prompt, the drive predicted, the fuel
            on both ends, refuelled by E, a joiner), `CodecTests`, shop and content pins; in the
            smoke the server grants the blueprint and parks a truck with its rear at the end of two
            belts out of the outfeed, the Intake's mail rides into its bay, the prompt reads with its
            fuel, the host gets in, and it is taken away again (`truck` shot). The Vehicle Depot,
            the route console and NPC drivers are next; passengers wait for them
      - [x] **Vehicle Depot and its Route Console** (doc 04 §3.2, doc 10 §2.2, doc 09 §2.7; design
            choice 109). `vehicle_depot` (behaviour `vehicle_depot`, footprint [3, 3], 1000 HP, 12
            Planks, 8 Stones and 4 Iron Ingots, behind `bp_truck`) on the chest's key (the wheel's
            3/3: Build mode keeps ten keys); one for every two carriers in the game, rounded up
            (`DepotLimit`, the ghost says so). It is a pad: walked and driven over. Its **bay** is the
            middle of its nine tiles, facing the way it does (`SimWorld.Bay`); a truck got off with
            its middle on the pad is set into the bay if that is free (`SnapIntoBay`), and its rear
            then stands on the back middle tile, its **loading face**: a belt ending into that tile
            or an inserter facing it loads the truck. Its **Route Console** stands at the left of
            the bay (`SimWorld.Console`, the aim box there): E opens it on the filter panel — six
            stop cards, each stepped by its number key or a click (right click back) through the
            houses open by this shift, their streets and their districts (`FilterKind.Address`, a
            house by its destination index in 15 bits of the filter's 16); each card says how many
            pieces in the truck in the bay are for it, the line under the title how many houses the
            route visits and its round trip by the streets at a driver's pace
            (`Vehicles/RoutePlan`: the houses of each stop nearest first, each once; the server's
            driver will plan by the same code). Stops are kept as the construct's filters, so they
            travel by `ConstructConfigured` and the Welcome; protocol `m2.7`. Drawn as a concrete
            pad with the bay painted in yellow, a ribbed steel canopy on four orange posts, the
            loading face hatched with an amber arrow, and a grey console with a lit screen. A
            recipe card of three materials names two and "+1" (the prompt names all).
            `VehicleDepotTests` (content; the blueprint and the limit; a truck got off crooked set
            into the bay, a belt and an inserter loading it there; walked over; the console's stops,
            refusals and counts, the plan), shop and content pins; in the smoke the wheel on the
            chest's key builds one (`vehicle-depot-ghost`), a truck stands in its bay with two
            letters, E at the console puts it up and key 1 makes stop 1 the first house with "2 for
            it in the truck" (`vehicle-depot-console`, `vehicle-depot`); it now stays for the driver
      - [x] **NPC drivers and player takeover** (doc 04 §3.2, doc 10 §3 npc_driver, doc 11; design
            choice 110). The console's seventh card is its **driver**: key 7 or a click hires one
            for the shift ($1.50, `npcHireCost`; from shift 2 for a solo carrier, 3 for a group;
            one a depot, `AlreadyHired`), in Prep or Delivery (`ConfigureHire`, protocol `m2.8`).
            In Delivery the driver takes the truck standing in the bay out once it holds mail for
            the route's houses and nothing more has been loaded for 4 s (`npcDepartWaitSeconds`);
            it drives along the routing graph at 60 % of the truck's speed for the ground
            (`npcSpeedRatio`), burning fuel, to the houses of the stops nearest first
            (`RoutePlan`), and at each puts the mail for it into the box at the box's insert rate by
            the belts' rules (it never guesses), then comes back into the bay; what matched no
            stop rides home. Raiders within 20 m of the truck or the way still to go send it home
            (Fleeing); run dry it is Stranded until an Oil Can fills it. **Takeover**: a carrier
            may get in at any time ("Take the wheel of the Mail Truck [E] · the driver moves
            over"); the truck then runs at full speed under them, and the driver hands the mail out
            wherever it stands still within 3.5 m of a box of the route; getting off hands the
            wheel back in the same tick (left in the bay, the driver is home). At Payday the hire
            ends and the truck is put back into its bay if that is free. Every change is a
            `DriverEvent` (to a joiner too); the snapshot carries where each NPC-driven truck is
            (13 bytes each, only while there are any; doc 06 "without driver prediction"), eased
            between snapshots on the client. Drawn: a carrier in the post's blue with a cap in the
            cab, at the wheel or beside the carrier, the window beside them rolled down. The feed
            says when it is hired, sets out, turns back, runs dry, is back and is let go, and a
            delivery is "A driver delivered …"; the console's card says what it does ("out to 1
            Larch Lane (1 of 2)"). `DriverTests` (the hire's rules; a three-stop route delivering
            only its stops' mail at 60 % and back; takeover and hand-back within a tick with mail
            handed out meanwhile; raiders; Payday), `DriverFlowTests` (key 7, the truck followed
            on a client, the wheel offered), `CodecTests` (the snapshot's block); in the smoke key
            7 hires the driver in shift 2's Prep, and in Delivery it takes the truck's two letters
            to the first house, the truck drawn where the server has it with its driver aboard
- [x] Sea path: rowboat, pier, motorboat, small port, NPC captain; water navmesh
      - [x] **Water, the Pier and the Rowboat** (doc 04 §3.1 and §3.3, doc 02 §3.2, doc 10 §1.3, §2
            and §3; design choice 111). The map now has **water**: `TileType.Water` (shallow) and
            `DeepWater`, from a map file's optional `water` / `deepWater` rects; the test street
            grew from 26 to 34 rows, a harbour basin of eight rows along its south edge — shallow
            for three rows under the beach's west, deep along the rest of the quay — and the
            generated island's map gets six rows of the same under its beach (`WorldGenerator`
            `ShallowRows`, `DeepRows`); the scenery key and the sand piles' hash are the land's, so
            no tree or pile moved. Nobody walks into water and raiders do not path over it (it is
            nav-blocked), except onto a deck. The **Pier** (`pier`, 1 × 3, 300 HP, 6 Logs, on the
            chest's key) goes over shallow water only, built out from the shore or another pier
            (`NotOnWater`, `NotFromShore`); its deck is walked on and is in a boat's way. The
            **Rowboat** (`rowboat`: 120 HP, one seat, a 2 × 8 locker, 3 m/s on the water and
            nowhere else, `VehicleDef.WaterSpeed`) is placed in Build mode from `rowboat_build`
            (8 Logs, 2 Rope, behind `bp_rowboat`; one of each kind a carrier) — `bp_rowboat` is a
            blueprint the counter never sells (availability slot `kit`) and the **Sea kit** gives it
            to the team (`teamBlueprints`) — or bought for $2.00 from shift 2, moored on the free
            water nearest the counter. It is rowed on the bike's physics with the water as its only
            ground, predicted the same; the jump key gets the rower out onto the nearest point of a
            pier's deck or the shore within 2.6 m (`PlayerMovement.Landing`), and out on open water
            does nothing ("row to a pier or the shore to get out"). Prompts "Get into the Rowboat
            [E]", the feed "You are in the Rowboat · [Space] by a pier or the shore gets out".
            Drawn: the basin with a stone quay and sea walls, sand under the shallows and a dark
            bed under the deep, the water at 0.45 m below the quay; the pier a deck of weathered
            planks on posts with iron bollards; the rowboat a blue clinker hull with a cream
            gunwale, thwarts and two oars that sweep as it moves, rocking on the water; the map
            screen shows the water. `BoatTests` (content; nobody walks in; the pier's rules and its
            deck; the kit's blueprint, placing, 3 m/s, held to the water; out onto the pier, never
            into open water; bought and moored), `BoatFlowTests` (the prompt, rowing predicted, the
            sea wall, the hint, out on the quay on both ends), content and shop pins; in the smoke
            the host builds a pier from the beach, places a rowboat, gets in by its prompt, rows it
            out (`rowboat-prompt`, `rowboat-row`), fails to get out in the basin, and steps out onto
            the pier's end (`pier`)
      - [x] **Motor Boat and Small Port** (doc 04 §3.1 and §3.3, doc 10 §1.3, §2 and §3; design
            choice 112). `bp_motorboat` ("Blueprint: Harbour", $5.00, shift 3) opens the **Motor
            Boat** at the counter ($7.00, shift 3: 500 HP, two seats, 9 m/s on the water, an 8 × 10
            hold for mail, an Oil Can a 5 minutes as the truck's, moored on the free water nearest
            the counter) and the **Small Port** (`small_port`, 3 × 4 tiles, 1200 HP, 16 Planks, 10
            Stones, 6 Iron Ingots, on the chest's key): its back two rows a quay on open ground, its
            front two over deep water (`BuildRules.CheckPort`, `NotOnWater`). The quay is walked
            on; between its two pontoons the middle column of water is the **bay** (boats go there
            and nowhere else of the port), and a Motor Boat left with its middle on the port's water
            is set into it, its stern at the quay's edge (`SimWorld.Bay`, `SnapIntoBay`). The
            **loading face** is the quay's back middle tile (`PortLoadingTile`): a belt ending into
            it from behind the port, or an inserter facing it, loads the boat in the bay while
            nobody is in it. Getting out of a boat in the bay steps onto the quay. Drawn: a
            concrete quay with an orange rail and iron bollards either side of the bay, the loading
            face hatched with a roller chute down to the boat, a derrick with its hook over the bay,
            and two floating pontoons; the boat a white workboat with the post's red band, a
            wheelhouse with dark glass and a mast lamp, a hold aft with an amber roll-up door, an
            outboard. `PortTests` (content; bought with the blueprint, 9 m/s on fuel; the port's
            placement, its quay, bay and pontoons; a boat left crooked set into the bay, out onto
            the quay, loaded from a belt, not while ridden), shop and content pins; in the smoke the
            host builds a Small Port on the deep quay, a Motor Boat lies in its bay, and a letter
            rides a belt into its hold (`small-port`). NPC captains (and the water routes and
            navmesh they need) wait for a second harbour to sail to — a Business Dock or another
            town
      - [x] **The Business Dock: somewhere to sail to** (doc 02 §3.5, doc 03 §1.1 and §2.1, doc 08
            destination types; design choice 114). `business_dock` destinations (in
            `destinations.json` since M0) now stand in the world: a destination may open later than
            its district (`unlockShift`, `WorldMap.OpensAt`); the test street's is the eleventh,
            "11 Larch Lane", at the east end of the quay from shift 3 (lot 4 × 6, a 3 × 3 warehouse,
            its unloading zone's middle at the quay's edge, deep water in front), and the generator
            gives every Small Island one on the beach's east end over deep water from shift 4
            (`WorldGenerator.DockShift`), on the nearest street open by then. Cargo (5 × 8, not
            carried by hand) is addressed to it. In Delivery a vehicle standing in its zone — a truck
            on its yard or a boat at its quay, within `dockZoneReach` 4 m, parked or held still —
            has the Cargo for it taken out at the dock's insert rate (2 a second) by the belts'
            rules (`SimWorld.StepDocks`, `DeliveryMachine.Dock`: "The dock at 11 Larch Lane took 1
            Cargo +$7.20"); a belt ending into the zone's tile feeds it as a mailbox; the hand
            cannot (no prompt; `WontFitHere`). A kind whose share of a whole shift buys not one
            piece hands it to the largest kind as one without a destination does, so a solo run's
            Cargo first comes in shift 5 and a group's earlier. The town's scenery grows as if the
            dock were not there and its lot is cleared after, so no tree of the street moved.
            Drawn: a concrete yard, a ribbed steel warehouse with an amber roll-up door under a red
            band and a lamp, BUSINESS DOCK over the door, pallets of crates, the zone framed and
            hatched in yellow with bollards and a yellow jib crane, its address "· Cargo" in yellow
            (greyed with "opens in shift 3" until then); the map screen shows it as DOCK. `Houses`
            on the map lists the others (the bot, the playtest mailbox, tests). `DockTests`
            (Cargo for it from the shift it opens; a truck in the zone unloaded at the rate and
            nothing else; outside it or rolling through, nothing; a boat at its quay; a belt; not the
            hand), `WorldGeneratorTests` (fifty seeds: one dock on the beach over deep water, walked
            to, east of the Post Office, from shift 4), `ContentTests`, `IslandTerrainTests`; the
            smoke checks its sign. Nothing but belts may be built on a dock's yard (a port tried
            to take its quay in the smoke)
      - [x] **The water navmesh and the NPC captain** (doc 04 §3.3 "NPC captains behave like NPC
            drivers on water routes … a coarse water navmesh generated per seed", doc 10 §3
            npc_captain; design choice 115). `World/WaterNav`: every tile a boat may lie on (water
            with nothing over it but a port's bay) is a cell joined to its eight neighbours (a
            corner only past two open sides); A* over the cells, then the way pulled tight to the
            farthest point a hull sails straight to; read off the map and what is built when asked,
            so a pier across a lane is sailed round at once. `Berth`: the open cell nearest a
            destination's mailbox within the dock zone's reach (a dock has one, a house none). The
            Small Port now has a **Route Console** (`routeStops` 6, `npcHireCost` 150 like the
            depot's; `BuildingDef.HasConsole`) on its quay left of the bay: its stops are the docks
            open by this shift that a boat can lie at; key 7 hires a **captain** from shift 3
            (`npcCaptainHireShift`), $1.50 for the shift, one a port. The depot's driver code runs
            it: in Delivery the captain takes the Motor Boat out of the bay once it holds Cargo for
            the route and nothing more came for 4 s, sails the navmesh at 60 % of 9 m/s burning
            fuel, unloads at each dock's berth at its rate (`DeliveryMachine.Captain`, "A captain
            delivered 1 Cargo to 11 Larch Lane"), and sails home into the bay; raiders, a dry tank,
            a carrier at the wheel ("the captain stands by") and Payday as for a driver; a way cut
            off leaves the boat where it is. The console's line is the round trip over the water at
            a captain's pace ("1 dock · 160 m round trip over the water, about 00:30 …"); its cards
            say "for it in the boat"; the feed "You hired a captain for the Small Port", "The
            captain sets out with the boat: 1 dock", "The captain is back at the Small Port". Drawn:
            the port's console (as the depot's) and the captain in navy with a white peaked cap in
            the wheelhouse while out. `CaptainTests` (round a pier; no way onto land; berths;
            hire from shift 3; the crate sailed to the dock over water only at 60 % and the boat
            back in the bay, the letter riding home; Payday), `CaptainFlowTests` (the console's
            choices, line, cards and hint, key 7, the boat followed here, the feed); in the smoke
            E at the port's console puts it up in shift 2: no dock open yet, the captain "from
            shift 3" (`small-port-console`). The main smoke run ends in shift 2, so the sailing
            itself is proved by the tests
- [x] Oil Pump for vehicle fuel
      - [x] **Oil seeps and the Oil Pump** (doc 10 §2.3, doc 11 "Pump output 1 Oil Can per 45 s",
            doc 02 §3.9 "Oil · Seep (marsh) · Requires Pump", doc 12 M2; design choice 116). The
            map has **oil seeps** (`WorldMap.OilSeeps`): the test street's two from its file
            (`oilSeeps`, (28, 22) and (34, 23) on the grass between the houses and the quay), every
            Small Island three from a stream of its own (`WorldGenerator.SeepCount`) on open grass
            14 tiles or more from the Post Office and 10 from one another; nothing of the scenery
            stands within reach of one (grown first, cleared after, so nothing else moved). The
            **Oil Pump** (`oil_pump`, 1 tile, 400 HP, 6 Iron Ingots and 2 Glass, behind
            **Blueprint: Oil** — `bp_oil`, $6.00 from shift 3 at the counter; on the chest's key, as
            the bar holds ten) stands on a seep only (`NotOnSeep`: "An Oil Pump stands on an oil
            seep"). In Prep and Delivery it fills an Oil Can into its tank (`pump_tank`, 2 × 2: ten
            cans) every 45 s of work (`cycleSeconds`), stopping while the tank is full; no power is
            drawn. E opens the tank as a chest's ("Open Oil Pump [E]"). Its forecourt: a fuelled
            vehicle held still within 3.2 m (plus a truck's half length) whose tank takes a whole
            can is filled from the pump's tank, a can a second (`VehicleFuelEvent`; a becalmed
            boat's skipper sails again). Drawn: a pumpjack — a concrete pad, an orange A-frame, the
            gearbox with its crank discs, the wellhead in a stain of oil, a red can tank, and a
            walking beam with its horse head and counterweight that nods while the run works
            (`ConstructsView.PumpsNodding`); a seep is a black glossy pool with bubbles in a ring of
            stained ground, labelled "Oil seep", and a black drop on the map screen. `PumpTests`
            (content; seeps on the street and on thirty islands, none nav-blocked; the blueprint,
            on a seep only; a can in 45 s, the tank full at ten, cans taken out; nothing at Payday;
            a truck beside it filled), content, shop and key pins; in the smoke the host, given
            Blueprint: Oil in shift 2's Prep, is refused off the seep, builds a pump on it, and it
            nods and works, "Open Oil Pump [E]" (`oil-pump`)
- [x] Map screen with layers, filter chips, pings, route editor (all four below)
      - [x] **Pings** (doc 09 §2.6 "Ping: click to place a world ping visible to teammates (compass
            icon + 3D marker, 10 s). Hold for ping wheel", §4 middle mouse / RS click; design choice
            117). `Ping` request (protocol `m2.10`): a point of the map and one of five kinds; the
            server checks it (on the map, a kind it knows, two a second a carrier) and tells
            everyone a `PingEvent` with the tick it is gone by (10 s). `PingController`: a tap of the
            middle button pings "Look here" where the crosshair meets the ground (within 120 m;
            looking up, none); held 0.25 s the **ping wheel** comes up round the crosshair and the
            mouse moves its pointer instead of the view — up "Deliver here", right "Build here", down
            "Need materials", left "Danger", the middle "Look here" — and letting go pings the word
            where the crosshair was when the button went down. The client keeps three pings a
            carrier (a fourth replaces the oldest) and drops them at their tick. Drawn: a beam of
            light in the ping's colour from a ring on the ground, a turning diamond and "Ada ·
            Danger" over it, readable from anywhere, fading in its last two seconds (`PingsView`);
            on the map a ring and the same words; the feed "Ada pinged: Danger · 24 m away" (red
            for danger), "You pinged: …". `PingTests`, `PingFlowTests` (a tap and a held wheel
            through the real controller, the other carrier's world and feed, gone after 10 s, none
            at the sky). The compass strip of doc 09 §2.2 does not exist yet; the pings stand in the
            world and on the map
      - [x] **Layers** (doc 09 §2.6 "resources, constructs (belts as coloured lines with flow arrows),
            teammates, vehicles, NPC routes, enemies within any Alarm Post radius"; design choice
            121). `MapLayers` (Client, no Godot) works them out while the map is up and `MapPanel`
            draws them over the tiles: every belt and pipe tile as a line the way it carries with a
            flow arrow (amber, a Fast Belt blue, ramps and elevated pale yellow, pipes thin grey), the
            other constructs as their tiles in a colour by kind (walls, storage, sorters, inserters,
            the pump, depots and ports), the vehicles as little bodies pointing their way, the hired
            crews' routes dashed — a driver's by the streets round its stops' houses and home, a
            captain's over the water to its docks' berths (planned by `RoutePlan`, `WaterNav`, as the
            consoles do, once a second) — with numbered stops, the one under way white, and the
            raiders an Alarm Post reveals as red dots
      - [x] **Filter chips** (doc 09 §2.6 "Mail, Routes, Resources"): pills under the map's line,
            lit while on, on Z, X and V while the map is up (doc 09 has no keys for them; V is the
            Lobby's world key only with the map down). **Mail** rings the houses with mail waiting
            and how much: the server's new `MailWaitingEvent` (protocol `m2.11`; when it changes, at
            most once a second, and to a joiner) counts the Intake, the map's chests and the Chests
            and Depots built, and the client adds its own pockets. **Routes** shows the crews'
            routes, **Resources** the nodes with something left in their resource's colour. Mail
            and Routes start on, Resources off. `MapLayersFlowTests` (2: the debug world's belts,
            machines, vehicles, both crews' routes, the server's counts; the test street's nodes, a
            parcel in the map chest told within a second, a letter in the pockets), `CodecTests`;
            the debug-world smoke opens the map and checks every belt, machine, vehicle and both
            routes drawn and the chips by their keys through the real controller (`map-layers`
            shot); the main smoke's map step checks the Resources chip and the Mail ring
      - [x] **The route editor** (doc 09 §2.6 "when a Vehicle Depot console is open: click stops in
            order; district macro by clicking the district label; drag to reorder; estimated
            round-trip time shown from the routing graph"; design choice 122). With a depot's or a
            port's console up, M puts the map over it as the editor ("ROUTE · Vehicle Depot   [M]
            back to the console"; the console's cards wait under it, the pointer stays free, the
            map takes the clicks): a click on a house (its building or mailbox) makes it the next
            stop after the last there is, a click on a district's name (drawn over the middle of its
            houses) the district; a stop's numbered marker dragged onto another's moves it there,
            the ones between moving over; a right click on a marker takes the stop off and the later
            ones move up. A depot's driver calls at houses only, a port's captain at docks only. The
            line under the title is the console's round trip at the crew's pace, and the edited
            route is drawn as it stands, every frame. Each change is the console's own `SetFilter`
            requests slot by slot (`RouteEditor`, Client), so the server judges it as a key at the
            console; Esc takes the editor and the console down together (`GameScreen.Cancel`).
            The consoles' hints say "[M] route on the map". `RouteEditorFlowTests` (houses and a
            district clicked in, a drag, a removal, the server's filters, the planned route, the
            port's docks only); in the debug-world smoke the depot's console goes up, M, a click on
            1 Anvil Close's mailbox on the map makes it stop 2, its marker dragged onto stop 1 swaps
            them, a right click takes it off — each on the server — and Esc through the real
            controller takes both down (`route-editor` shot)

### 4b. Gold instead of dollars (Evan, 2026-11-25; design choice 124)

- [x] Every amount on screen is gold: "600 g" for the old $6.00, "8 g" for an 8¢ letter (`HudText.Gold`);
      the wallet, quota, shop, feed, Payday, Results, hire costs, loot cards and refusals; the sim's
      numbers unchanged. `RunFlowTests` finds no "$" or "¢" in a run's feed, summary and results; the
      smoke checks the HUD's wallet and quota lines and the shop's text are in gold

### 5. M3 — Combat (doc 12 M3, doc 05), in the docs' order

Picking up after what was already on main from M1 (raids and their waves, the Wooden and Stone
Walls, the Spike Strip, the Gate, the Alarm Post, the Repair Hammer, the mail cannon, death bags).
Doc 12's M3 "Defenses" line is the first with a piece still missing.

- [ ] Defenses: walls, gate, spikes, turret (auto and operated), alarm post, repair hammer
      - [x] Walls, the Gate, spikes, the Alarm Post (M1, above)
      - [x] **The Repair Hammer** (doc 05 §4 "Repair Hammer (tool) — Shop 100 ¢ — Repairs 50 HP/s to a
            construct; consumes materials at 25% of build cost per full HP bar"; §5 "the PO … can be
            repaired with the hammer"; doc 09 §3 "Repair hammer shows a target health bar"; doc 10
            `repair_hammer` 1x2, shop 100 from shift 2; design choice 139). Found missing after the M1
            list counted "the hammer" (the fight's hammer) as it. `repair_hammer`: a tool whose `tool`
            block `repairs` 50 HP a second at `repairCostRatio` 0.25 (a tool now harvests something or
            repairs; the validator says so); `ItemDef.RepairPerSecond`, `RepairCostRatio`. In the shop
            for 100 g from shift 2. `RepairRules` (shared by the server and the HUD): in Prep and
            Delivery, held in the hand with attack held, it is at the nearest hurt construct within
            2.5 m of its near side and 50° of the facing, or failing one at the Post Office if hurt and
            its wall is within 2.5 m ahead; `SimWorld.StepRepair` mends it 10 HP at a time (every 0.2 s),
            each 10 paid for out of the pockets at a quarter of the recipe a full bar — a unit of each
            input taken when what was paid runs short, the rest of it kept for the next
            (`Player.RepairPaid`); the Post Office as if built of 30 Logs (`balance.postOfficeRepairLogs`:
            7.5 Logs a full bar of 3000). Without the materials nothing is mended (and nothing swung);
            with nothing hurt before it, it swings as the hammer does. Its HP goes out as
            `ConstructDamagedEvent` (going up, so no number and no marker), the Post Office's in the
            global block; `RepairedEvent` (protocol `m2.21`) when it is whole: "You mended the Wooden
            Wall". Others see the hammer go up and down (an `AttackEvent` of no hits). The HUD: "Mend
            the Stone Wall  [hold LMB]   ·   620 / 800 HP   ·   Stone x1 a full bar" (red "… mending it
            takes Stone" with none in the pockets), "[LMB] mend, 50 HP a second" on the weapons line, and a health bar over what it is held at. Drawn in the hand: a
            claw hammer with an orange grip. The client's Post Office HP heard from a blow gives way to
            the snapshot's after half a second (it could be mended in Delivery now). `RepairTests` (the
            content; a wall 100 → 200 for one Log, whole on the paid part, `RepairedEvent` once; no Log,
            no mend and no blow; bare hands or nothing hurt ahead, a swing; out of reach; the Post Office
            for Logs, facing it), `RepairFlowTests` (the line red then with its cost, mended on the
            client, the feed once), codec pin; the raid playtest's smoke hurts the rebuilt wall by 150
            in shift 3's Prep and mends it through the HUD, checking the line, the weapons line, the bar
            and the hammer in the hand, for one Log (with `--shots`: `repair.png`, `repaired.png`)
      - [x] **The Turret, automatic** (doc 05 §4 "1 tile, 400 HP, Blueprint; 6 Iron Ingot, 2
            Stone; 12 dmg / 0.5 s, 18 m range; always fires at full rate; targets nearest enemy";
            design choice 123). `turret` (behaviour `turret`, params `shotDamage` 12, `shotSeconds`
            0.5, `range` 18; the validator wants all three on a turret and none elsewhere) behind
            **Blueprint: Turret** (`bp_turret`, $6.00 from shift 3 at the counter), on the Alarm
            Post's key (the towers, `group: "tower"`). `SimWorld.StepTurrets`, after the raiders
            move: a turret whose gun is ready shoots the nearest raider within 18 m that is not
            fleeing, and hits; nobody's kill (its loot lies for anybody); never a carrier.
            `TurretFiredEvent` (protocol `m2.12`) tells the clients where it aimed. Drawn
            (`ConstructsView.TurretBase`/`TurretHead`): a concrete pad, a steel ring with orange
            trim on bolted feet, a pedestal, and a gun head that turns (6 rad/s) on the raider it
            last shot or the nearest in range — a sloped housing, twin barrels in shrouds, an ammo
            drum, a sight — with a muzzle flash and a tracer to the raider for a tenth of a second;
            red on the map screen. `TurretTests` (content; no blueprint, no turret; the nearest
            first, a shot every 15 ticks, five shots fell a raider and the gun goes on to the next;
            nothing beyond 18 m, at a fleeing raider or at the carrier beside it), content, shop,
            key and codec pins. **The debug world's turret range**: a turret at (54, 10) and a
            practice raider stood up at (57, 2), 17 m off, 4 s after the last one fell (`debug.targets`,
            raids or not; the toggle test now allows only it), an eleventh station "Turret range"
            on **Home** with the proof `{"fired": [54, 10]}`; `DebugWorldTests` shoots two down in
            20 s with nothing of the showcase hurt; the debug-world smoke checks the shots reach the
            client and the view takes them up
      - [x] **The turret operated by a carrier** (doc 05 §4 "Player-operated: 2× fire rate and manual
            aim"; design choice 125). A turret's new param `operatedRate` (2; the validator wants it
            ≥ 1 on a turret and on nothing else). Beside a turret nobody holds the prompt reads
            "Operate the Turret  [E]   ·   aimed by hand, 2× the rate"; E sends `OperateTurret`
            (request 27, `Count` 1 takes, 0 lets go; `OpResult.Manned` for a turret somebody holds,
            `OutOfRange` from further than the server's interact reach). `TurretOperatedEvent`
            (protocol `m2.13`) tells everybody who holds which (`ClientWorld.TurretOperators`,
            `LocalTurret`). At the controls: the client sends no walking (the carrier stands), the
            attack is the gun's — no hammer, no cannon — and fires along the carrier's facing from
            the turret's middle every 0.25 s (7.5 ticks, timed from when the shot was due) at the first
            raider within 0.3 m of the line and 18 m, fleeing or not; it can miss (the tracer goes to
            the end of its reach); the kill is the carrier's. The gun does not fire by itself while
            held. The prompt then reads "At the Turret's controls   ·   [LMB] fire where you look
            ·   [E] let go" and the weapons line "[LMB] turret, a shot every 0.25 s, 18 m"; the
            gun's head is drawn pointing where its operator looks (`ConstructsView.TurretsManned`).
            The controls are let go of with E, by walking off (beyond the interact reach), going
            down, getting away or into a saddle, leaving the game, or when the turret is taken down
            or the run ends. `OperatedTurretTests` (2× the rate: eight shots in 2 s; the line, not the
            nearest; misses; the kill; let go, walked off; one at a time, from beside it; taken down),
            `TurretFlowTests` (prompt, E, standing still, attack, no hammer, the other client sees who
            is at it, E again), codec pin; the debug-world smoke takes the range's turret's controls
            through the prompt, holds attack a second on the practice raider (four shots), checks the
            weapons line, the gun drawn manned and the carrier standing, and lets go with E
- [ ] Enemy traits (doc 05 §2, doc 08 §2.10 `traits`, `traitParams`, `targetPriority`)
      - [x] **Traits and target priority in content** (design choice 128). `EnemyDef.Traits` (the
            closed set of doc 08: swarm, ranged, siege, suicide, jumps_walls, steals_items, airborne,
            pushes_constructs, flees_players), `TargetPriority` (player, turret, wall, gate, belt,
            sorter, vehicle_depot, chest, any_construct; a carrier only when none is given) and
            `traitParams.keepDistance`; the validator refuses an unknown trait, target or param, a
            ranged enemy without a keepDistance under its attackRange, and an aggroRange under the
            attackRange. `SimWorld.AcquireByPriority`: the first class with one in aggroRange — the
            nearest valid carrier, or the nearest standing construct of that class
      - [x] **The Archer** (doc 05 §2 "40 HP, 8 dmg, 1.5 s, 4 m/s, Player > turret > construct;
            Ranged 15 m. Keeps 10 m distance; retreats from approaching players"; doc 05 §2.2 "2
            Stone (50%)"; cost 15 from shift 2, weights 30/30/25/20 on shifts 2–5 beside the raiders,
            swarmlings and giants). `SimWorld.StepRanged`: it walks up to 15 m of its carrier and
            shoots after the windup, an arrow every 1.5 s (`Loose`); a wall or gate between takes the
            arrow; a carrier nearer than 10 m it backs off from (straight away, or turned up to 90°
            round what stands there), still facing them — for 2 s, then it stands and shoots once and
            backs off again; with no carrier within its 15 m it shoots the nearest turret; it takes
            no place among the melee raiders at a carrier (`RankAttackers`). `EnemyShotEvent`
            (protocol `m2.15`) says from where to where an arrow flew; the clients draw it
            (`CombatEffects`, a shaft with a steel head and white fletching in a low arc at 32 m/s, a
            spark where it lands). Drawn (`CharacterModel.Archer`): a lean raider in a hooded green
            cloak, a quiver of arrows on the back, a long bow upright in the hand. `ArcherTests`
            (content; four arrows in five seconds from 13 m without coming nearer; walks up from 18 m
            to its reach; backs off 3 m in a second from a carrier at 6 m; shoots a carrier on its
            heels after 2 s; a Stone Wall takes the arrows; a turret shot at with nobody about; a
            raider still walks up beside it), codec pin; the full smoke puts an archer 12 m down the
            street from the host, checks it is drawn as one, its arrow drawn and 8 health gone, and
            fells it. The M0 prediction-error measure now leaves out the snapshots where the carrier
            goes down or stands up again (a respawn is the server's word, not a misprediction): with
            archers about, the acceptance bot is shot down in the raids. `RaidFightTests`' two clumsy
            carriers in shift 3 may now be down 5 times between them (1–5 over its seeds; 4 before)
      - [x] **The Wall Breaker** (doc 05 §2 "30 HP; 150 to walls/gates/belts, 20 otherwise; suicide;
            6 m/s; Wall > gate > belt segment; runs to the nearest wall or belt … and explodes (r =
            1.5 m)"; §2.2 "nothing"; §4 "Stone Wall: Wall Breaker damage reduced 50 %"; cost 12 from
            shift 3, weights 10/15/10 on shifts 3–5; design choice 129). Trait `suicide` with
            `traitParams` `blastRadius` 1.5 and `structureDamage` 150 (the validator wants both on a
            suicide enemy and on no other), `targetPriority` wall, gate, belt, player, aggroRange 18;
            buildings' `params.wallBreakerResist` (a wall's or a gate's, 0–1; the Stone Wall's 0.5).
            `SimWorld.StepSuicide`: it runs at the first of its priority within 18 m and goes off
            beside it, or against whatever built stands in its way (`GoOff`): structureDamage less the
            resist to every wall, gate and belt in the blast, its damage 20 to everything else built
            in it and to every carrier in it (×1.5 for a Mega); it is gone — nobody's kill, no loot,
            no "felled" line; felled first, it does not go off. `EnemyShotEvent` kind `blast`
            (protocol `m2.16`); the clients draw the cannon's fireball and smoke there. Drawn
            (`CharacterModel.WallBreaker`): a small runner in rags and a rag mask with burning eyes, a
            banded black keg on its shoulder with a lit fuse. `WallBreakerTests` (content; a Wooden
            Wall loses 150, a Stone Wall 75; the wall before the carrier, a carrier against the wall
            hurt 20 too; with nothing built it runs at a carrier; felled on the way it does not go
            off; nothing within 18 m, it holds the line); the full smoke puts one 10 m from the host
            and checks it is drawn as one, goes off, is gone and took 20 health. `RaidFightTests`:
            two carriers' shift-3 raid now sends 18–28 heads on average (20–28 before; a pulse that
            buys a Wall Breaker buys fewer)
      - [x] **The Giant's siege** (doc 05 §2 "400 HP, 40 dmg, 2.0 s, 3 m/s; Construct (buildings first:
            depots, sorters) > player; Slow siege unit. Ignores players unless attacked by one within
            5 m for 3 s"; design choice 131). Trait `siege` with `traitParams` `provokeRange` 5 and
            `provokeSeconds` 3 (the validator wants both on a siege enemy and on no other),
            `targetPriority` chest (chests and depots), sorter, vehicle_depot, any_construct, player;
            aggroRange 30 (doc 05 §3.3's "noticed within 30 m"). `SimWorld.StepSiege`: it walks at
            the first of its priority within 30 m and strikes it from its 2.4 m reach, 40 every 2 s
            (the windup's blow lands from that reach too), breaking what stands in its way; a carrier
            is its target only after hurting it from within 5 m (`Enemy.ProvokedBy`, `Provoke`), at
            once and for 3 s after the last such blow — the cannon from 10 m it does not notice (the
            kill is still the carrier's); with nothing built in reach it holds the line. `GiantTests`
            (content; a carrier beside it ignored; a wall struck 40 every 2 s from its reach; a chest
            before a wall; turned on from 3 m, back at the wall 3 s later; not from 10 m; a raider
            beside it still goes for the carrier), validator test; `CombatTests`' blow from afar is a
            raider's now; the full smoke checks the giant shot from 10 m is after nobody 2 s later,
            then hurts it from 3 m and takes its blow. `RaidFightTests`' clumsy team may be down
            9 times a head (8 before: four carriers' shift 5 on seed 11 went from 31 to 35 downs,
            while the four seeds' sum fell from 97 to 74)
      - [x] **The Hog Rider** (doc 05 §2 "120 HP, 20 dmg, 1.0 s, 7 m/s; Depot > Vehicle Depot > chest >
            player; Jumps over walls (1 m). Steals: each hit on a container pulls 1 random item out and
            drops it as a WorldItem 3 m away"; §2.2 "returns 1 stolen item (100%)"; cost 25 from shift 3,
            weights 5/10/10 on shifts 3–5; design choice 132). Traits `jumps_walls` and `steals_items`,
            `targetPriority` chest (chests and depots), vehicle_depot, player, aggroRange 20, attackRange
            1.2, coins 8–14. Jumps walls: walls and gates do not stop it — its collisions
            (`ConstructField.Push`/`PlayerMovement.ResolveCollisions` `jumper`), its tile paths and
            straight lines (`Blocks`, `TilePathfinder.Find`), what it strikes in its way (`Ahead`) and
            the cover a wall gives a carrier from its blow all leave them out. It goes the way
            `StepPriorityMelee` (the Giant's, renamed) sends it. Steals (`SimWorld.Steal`): each blow on
            a container takes one unit of a random stack out first; the first it keeps
            (`Enemy.Carried`), every further one lands in a bag that is nobody's 3 m from the container
            on its side (the same bag while it lies there); felled, what it kept lies in a bag where it
            fell; fled or swept away at the shift's end, kept mail goes back to the Intake (doc 03 §3.3)
            and anything else is gone. Every melee raider's windup now lands on a construct from its
            attackRange. Drawn (`CharacterModel.HogRider`): a bare-armed brute with a topknot and a war
            hammer astride a bristling brown hog with tusks; over a wall or gate it is drawn in a leap
            that clears it (`EnemiesView.JumpLift`). `HogRiderTests` (content; over a Stone Wall to the
            carrier behind it, the wall unhurt; a chest before a carrier, three blows three things out —
            one kept, two in one bag 3 m off; felled, it drops what it kept; with nothing built it rides
            at a carrier); `SimWorld.PutUp`/`TakeDown` put a construct up and down for the smoke, the
            clients told; the full smoke puts a Wooden Wall 5 m from the host and a hog rider 10 m off,
            checks it is drawn as one, drawn over 1 m up going over the wall, the wall unhurt and its
            blow of 20 taken (with `--shots`: `hogrider.png` at its blow, `hogrider-leap.png` over the wall)
      - [x] **The Balloon** (doc 05 §2 "90 HP, 30 AoE r=2 m, 3.0 s, 2.5 m/s; Turret > depot > Vehicle
            Depot > sorter; Airborne (6 m). Only ranged weapons and turrets can hit it. Drops bombs on
            turrets and logistics hubs"; §2.2 "1 Oil Can (30%)"; §3.2 cost 30 from shift 4, weights 5/10
            on shifts 4–5; doc 08 "Balloon targetPriority is turret, depot, vehicle_depot, sorter"; design
            choice 135). `balloon` ("Bomb Balloon"): trait `airborne` with `traitParams` `altitude` 6 and
            `bombRadius` 2 (the validator wants both on an airborne enemy and on no other), attackRange 0.8,
            aggroRange 30, coins 10–16; a new target class `depot` (a container of more than one tile).
            `SimWorld.StepAirborne`: it flies straight (no tile path, no collisions with houses, walls or
            anything built, no shoving with those on the ground) at the first of its priority within 30 m
            and, hovering over its middle, drops a bomb every 3 s after the windup (`DropBomb`): 30 to
            everything built and every carrier within 2 m of the point under it. With none of its targets
            about it hovers on the raid's line. The hammer and spikes do not reach it; the mail cannon's
            package and turrets (automatic and operated) do; it keeps nothing from being built under it.
            `EnemyShotEvent` kind `bomb` (protocol `m2.18`): the clients draw a black bomb with a lit fuse
            falling from the basket and the fireball where it lands. Drawn (`CharacterModel.Balloon`): a
            red envelope with eight cream gores and a dark cap, a skirt and the burner's glow, four ropes
            to a banded wicker basket with bombs slung on its sides and a goggled bomber in a leather cap
            with a bomb in the hand; 6 m up and bobbing, a shadow on the ground under it; felled, it drops
            out of the sky. `BalloonTests` (content; straight over a line of Stone Walls to the turret
            behind, the walls unhurt, a bomb of 30 every 3 s; the bomb's 2 m on a chest and a carrier,
            not on a wall or a carrier further off; turret, then depot, never a chest, then its line; the
            hammer and spikes do not hurt it, the cannon and a turret do; a wall built under it),
            `CombatTests`' roster, a validator test; the full smoke puts a Depot 8 m from the host and a balloon 14 m off,
            checks it is drawn as one 6 m up, its bomb drawn falling on the depot, the depot down 30 a
            bomb, the host unhurt (with `--shots`: `balloon.png`). `RaidFightTests`' hammer-only bots
            leave balloons alone and a raid is won when the ground is clear (a balloon goes for nobody);
            their sidestep off a house now tries the other way when the first did not get them loose (four
            carriers in shift 4 on seed 40 stood stuck on a corner with the new raid mix)
      - [x] **The Tank** (doc 05 §2 "900 HP, 60 dmg, 3.0 s, 2 m/s; PO > depot > any construct; Shift 4–5
            only. Pushes constructs it walks into (destroys belts in path). Pickaxe deals 2×"; §2.2 "4 Iron
            Ingot (100%)"; §3.2 cost 150 from shift 4, "1 (max 1) / 10 (max 3)"; design choice 136).
            `tank` ("Iron Tank"): trait `pushes_constructs`, `traitParams.pickaxeMult` 2 (any enemy may have
            one, at least 1), `targetPriority` depot, any_construct (the Post Office comes with its HP),
            attackRange 1.6, aggroRange 30, coins 40–70. The wave table takes `{ "weight": w, "max": m }`
            for an enemy a raid sends at most m of (`WaveDef.MaxFor`; `SpawnPulse` counts each raid's).
            `SimWorld.StepPusher`: it walks at the first of its priority within 30 m (its paths go round
            houses only) and strikes it from its reach, 60 every 3 s; a belt, splitter, merger or pipe
            under it or in its way it crushes (a ruin left); a one-tile construct with nothing in it in
            its way it shoves a tile on along its way, once a second, where that tile could be built on
            and nobody stands (`Shove`: taken away and put up there as it was, its health kept); what it
            cannot shove it strikes. It goes for no carrier and strikes none. A carrier with the Pickaxe
            in the hand hurts it twice as much with the hammer. `ConstructPushedEvent` (protocol `m2.19`):
            the feed says "An Iron Tank shoved a Wooden Wall out of its way" (not "Someone built …").
            Drawn (`CharacterModel.Tank`, twice a carrier's size): a brute in riveted iron plate under a
            red tabard, round pauldrons, a slit-visored great helm, a tower shield on the left arm and a
            spiked mace. `TankTests` (content and caps; two walls across its way shoved a tile on, the hurt
            one still hurt, no ruin left; walls with no room behind struck 60 a blow; belts in its way
            crushed, then the depot struck; it goes for no carrier, a Pickaxe doubles the hammer; eight
            carriers' raids of shifts 4 and 5 send tanks, never more than the cap), codec pin, `CombatTests`'
            roster; the full smoke puts a Depot, two Wooden Walls and a tank on a strip of open ground and
            checks it is drawn as one and shoves a wall a tile on, on the client and in the feed (with
            `--shots`: `tank.png`). With today's raid budgets a pulse affords a tank (150) only in big
            games: the finale of shift 5 from six carriers, of shift 4 from eight
- [ ] Construct damage (doc 05 §5)
      - [x] Item spill (M1: a broken chest's items in a bag that is nobody's, its mail back to the
            Intake when the bag goes; a broken belt's mail back to the Intake)
      - [x] **Ruins and rebuilding** (doc 05 §5, doc 01 §2 "a 'ruin' ghost that can be rebuilt for
            50% cost during the next Prep", doc 08 `ruinRebuildRatio` 0.5; design choice 126). At 0 HP a
            construct leaves its ruin on its tiles (`ConstructField.Ruins`, `RuinAt`, `Taken`):
            nothing is built over it, but it stops nobody, does nothing and is no raider's
            target. `RuinEvent` (protocol `m2.14`) tells the clients when one is left, rebuilt or
            cleared; one who joins gets the ruins in the Welcome as constructs of 0 HP. Beside a
            ruin in Prep the prompt reads "Rebuild the Stone Wall  [E]   ·   Stone x2 (half its
            cost)" (", with its filters" / ", with its route" for a sorter, a splitter or a console);
            E sends `RebuildRuin` (request 28): half of each input, rounded up, out of the pockets,
            judged as a placement with the ruin out of the way, and it stands again turned as it
            was, with its filters or route. In Delivery the prompt reads "Clear the ruin of the …
            [E]   ·   rebuilt in Prep for half its cost, or anew at full cost" and E clears it away
            for nothing; Build mode's take-down clears it too ("Clear the ruin of the …   ·   for
            nothing   [hold RMB]"). The feed: "The raiders broke a Stone Wall: its ruin is left,
            rebuilt in Prep for half its cost", "You rebuilt the Stone Wall" (no second "built"
            line), "You cleared away the ruin of the Stone Wall"; refusals say why. Drawn as the
            shape it had in charred see-through grey over a heap of rubble on each of its tiles
            (`ConstructsView.RuinsDrawn`). The run's end clears the ruins with everything built.
            `RuinTests` (the ruin and its event; stops nobody, holds its tile; half the cost, as
            turned; too little or too far; Delivery: not rebuilt, cleared for nothing, then built at
            full cost; Build mode clears it; a sorter back with its filters, from any of its tiles;
            a chest spills and leaves one; the run's end), `RuinFlowTests` (seen by both, by a late
            joiner, the prompts, E, the feed), codec pin; the debug-world smoke breaks its Stone Wall,
            checks the ruin is on the client and drawn and clears it with the prompt
      - [x] **The Post Office's HP** (doc 05 §5 "PO 3000 … The PO cannot become a ruin: at 0 HP the run
            ends. The PO regenerates 5 HP/s during Prep"; doc 01 §7 "Post Office HP reaches 0 — Run Over
            (immediate)"; doc 11 "the PO in 150 s of uninterrupted attack" by a Giant; design choice 137).
            `balance.postOfficeHp` 3000 and `postOfficeRegenPerSecond` 5. `SimWorld.PostOfficeHp`: whole
            at the run's start and in the Lobby, 5 a second back in Prep (never past 3000), nothing in
            the other phases; `DamagePostOffice` (not in the debug world's god mode): at 0 the run goes
            straight to Results with the new outcome `PostOfficeLost`, the quota waived or not. A new
            target class `po` (the validator refuses it on a ranged, suicide or airborne enemy): the
            Tank's priority is now po, depot, any construct, the Giant's chest, sorter, vehicle depot,
            any construct, po, player; they walk to just outside the nearest point of its walls and
            strike it from their reach (a windup's blow for it lands if they are still in reach). The
            other raiders still hold their line. The global block carries its HP (`u16 poHp`) and
            `PostOfficeDamagedEvent` each blow (protocol `m2.20`): the client counts it as it counts a
            blow on a construct (`ConstructHit` without a `Def`), so a red number rises over its roof and
            the HUD's marker reads "Post Office under attack" ("Post Office fallen"); a new tracker plate
            reads "Post Office   2880 / 3000 HP   ·   under attack" while it is hurt; the feed says "The
            Post Office is under attack!" at the first blow of a quiet 10 s and "The Post Office has
            fallen"; Results: "RUN OVER — the Post Office fell in shift N". `PostOfficeTests` (3000 and
            the mending in Prep, none in Delivery; a giant with nothing built about strikes it 40 every
            2 s; a tank goes for it before a nearer depot; a raider holds its line; at 0 the run is over
            with the quota waived, whole again in the Lobby), `PostOfficeFlowTests` (the blow, its number
            and marker, the tracker, the feed once, the fall and the headline), codec pins; the raid
            playtest's smoke deals it a blow of 120 in shift 2 and checks the tracker, the number and the
            marker, and that it mends in shift 3's Prep (with `--shots`: `postoffice-hit.png`).
            Repaired with the Repair Hammer since (below)
      - [x] **Damage numbers, health bars over damaged constructs, the HUD's under-attack marker**
            (doc 05 §5; doc 12 M3 "HUD: … under-attack indicators, health bars"; design choice 130).
            The client keeps the blows it hears (`ClientWorld.ConstructHits`, from `ConstructDamaged`
            where the health went down — a mend is none — and from a construct removed as broken,
            with what it had left) for 8 s. `ConstructHealthView`: a red number ("-150"; amber for the
            blow that broke it) rises and fades off each over 1.2 s, seen through walls; a health
            bar (the raiders' shader) stands over each construct hit in the last 8 s that is still
            hurt; the HUD's `AttackMarker` — a red chevron and "Stone Wall under attack" / "… broken"
            — stands over the nearest construct hit in the last 3 s where it is in view, else on the
            screen's edge pointing its way (`EdgeMarker.Place`; behind the camera turned round).
            `ConstructHitFlowTests` (the blow and its amount reach the client, a mend does not count,
            under attack 3 s and shown 8, the broken one's last; the nearest is the marker's; the
            marker over it in view, on the edge its way off screen and behind); the debug-world smoke
            deals the Stone Wall a blow of 200 and checks the client's health, the bar, "-200", and the
            marker's words and place on screen

Batch after e23d8d7: item 1 (keep smoke and the unit tests green, fix any break in the Archer, the
Wall Breaker, the HUD's damage numbers, ruins, turrets, the debug world …) found nothing broken —
`tools/smoke.sh` (the three smokes and the island bot) and Sim.Tests 538 / Net.Tests 201 passed on
e23d8d7 as it was.

### 5a. Playtest nits of the 0abedd1 report (`mailgame-harness/results/20261125-200919-0abedd1/report.md`, 2026-11-25)

- [x] **(a) A ruin rebuilt in Prep, proven by the smoke** (`SmokeDriver.Ruin.cs`). The raid playtest's
      smoke (shift 2 → 3), once its raid is beaten, puts a Wooden Wall up beside the host and breaks
      it (`DamageConstruct`, as a raider's blow); the feed's "The raiders broke a Wooden Wall: its
      ruin is left, …" is seen. In shift 3's Prep the host stands beside the ruin, the prompt reads
      "Rebuild the Wooden Wall  [E]   ·   Log x2 (half its cost)", E rebuilds it: turned as it was, at
      its full 300 HP, two of its three Logs gone (half, rounded up), "You rebuilt the Wooden Wall" in the feed (with
      `--shots`: `ruin-rebuild.png`, `ruin-rebuilt.png`). `tools/smoke.sh` greps for it. The full run
      could not carry it: its Build mode wall goes up in the last Prep before its Results. It worked
      as built; nothing in the rebuild had to change.
- [x] **(b) A Wall Breaker's blast at a wall** (`SmokeDriver.Combat`, steps 13–14). After the one that
      runs at the host, the full smoke puts a Wooden Wall on a strip of open ground (`OpenStrip`, the
      Tank's too: the host's own spot had a tree's crown filling the view), the host 5 m north of it
      and a second Wall Breaker 10 m east: it runs at the wall and goes off against it — the wall 150 HP down on both
      ends, the host unhurt, the fireball (`CombatEffects.LastWallBreakerBlast`, counted in
      `WallBreakerBlastsAtConstructs`) drawn within 1.5 m of the wall; with `--shots`:
      `wallbreaker-wall.png`. `tools/smoke.sh` greps for it.
- [x] **(c) The Results headline with playtest flags** (design choice 133). `RunResults` now carries
      the shift the run started on and ended on and whether the quota was waived (protocol `m2.17`);
      `HudText.ResultsHeadline`: "RUN OVER — shifts 3–5 played, quota off (0 of 3 met)" for a run
      with the quota waived that missed one, "VICTORY — shifts 3–5 delivered" for one started later
      that met them all, "RUN OVER — quota missed on shift N" naming the shift it ended on (it said
      ShiftsCompleted + 1, so shift 1 for a run started at 3); "Shifts completed n / m" counts from
      the first shift. `PlaytestFlowTests` (--shift=3 --no-quota to the end; started at 2, missed on 3),
      codec pin
- [x] **(d) The operated turret hits what is under the crosshair** (design choice 134).
      `FireOperatedTurret` casts the shot along the carrier's line of sight from where they stand
      (their eyes' ground point and facing — what the crosshair is on), not from the turret's middle
      along their facing: the first raider within 0.3 m of that line whose body is within the gun's
      18 m of its middle takes it. A miss is drawn to where the line of sight leaves the gun's reach
      (`TurretSight.Exit`), and the manned gun's head is drawn turned on that point. `OperatedTurretTests`
      (a raider 3 m ahead of the carrier, 2 m beside the barrel's line, is hit — the old line missed it;
      one beyond the reach is not; the miss point)

Batch after 5ace9e6 (item 1, the 0abedd1 nits; item 2, further features): nits a–d above; the Balloon,
the Tank and the Post Office's HP. The Giant's and the Hog Rider's tests, the turret's, the ruins' and
the earlier M2/M3 tests and smokes stayed green throughout; two things found on the way are fixed: the
feed said "felled a Archer" (now "an Archer"), and `RaidFightTests`' bots could stand stuck on a house's
corner for good.

**Found missing: the Repair Hammer** (now done, above, after the f32ea2e nits).

- [x] **Cursed Mail, with the Postage Stamps** (doc 05 §6 "When the Cursed Mail stamp is active, 10% of
      mail carries the Cursed flag (glowing purple label). Misdelivering a cursed item spawns a mini-raid
      at the mailbox: 4 Barbarians + 1 Archer (30 budget), no warning. Correct delivery pays ×1.5"; doc 01
      §6 stamps "Selected in the lobby by the host … score multiplier", Cursed Mail tier 1, ×1.15; doc 08
      §2.12 StampDef; doc 11 "Stamp XP bonus +10% per active stamp"; doc 12 M3 "Cursed Mail flag support";
      design choice 140). `content/stamps/stamps.json` (`StampDef`: tier, scoreMult, rules from the
      closed `StampRule` set — `cursed_mail` only so far — its `params.chance` 0.10 and `valueMult` 1.5,
      its `miniRaid` of enemies and counts; the validator checks them). The host's T in the Lobby steps
      through the sets of stamps (`SetStamps`, request 29; `SimWorld.Stamps`, a bit mask in the global
      block, protocol `m2.22`); the Lobby's plate reads "Stamps: Cursed Mail   ·   score ×1.15" and the
      host's keys "… [T] stamps". With it on, `MailSpawner` curses a tenth of the mail from a stream of
      its own (`mail.curse`, so without the stamp a seed spawns what it always did): `MailFlags.Cursed`,
      its value ×1.5 (so a right mailbox pays half again); cursed mail stacks only with cursed. Put in
      the wrong mailbox by hand (the only way mail is misdelivered), 4 Barbarians and an Archer appear
      round that mailbox 3 m out, at once, no warning and no raid (`SpawnMiniRaid`, `CursedRaidEvent`):
      they fight as raiders and flee when Delivery ends. The client: a purple rim and "CURSED" on the
      stack, a glowing purple label on the letter in the hand, "Cursed 1 Letter for …", the wrong
      mailbox's prompt adds "·   raiders come!" (the stack's words already say "Cursed"), the feed "Your cursed Letter at 9 Larch
      Lane: 5 raiders!". Results: the score is the earnings times the
      stamps' multipliers ("Score 1150 g (1000 g × the stamps)"), the XP 10 % more a stamp.
      `CursedMailTests` (the stamp; only the host in the Lobby; a tenth cursed and worth half again, the
      same for the same seed, none without; the wrong box's mini-raid of 4 + 1 at the mailbox and no
      raid; the right box pays and brings nobody, plain mail at the wrong box neither; score ×1.15 and
      XP +10 %), `CursedMailFlowTests` (a guest's key does nothing, both see the plate, the stack's words,
      the prompt's warning, the feed line, the raiders on the client), codec pins; the raid playtest's
      smoke sets the stamp with the host's key in the Lobby and, after the raid, puts a cursed letter in
      the nearest wrong mailbox through the prompt (with `--shots`: `lobby-stamps.png`,
      `cursed-prompt.png`, `cursed-raid.png`)

- [x] **Drops** (doc 05 §2.2's table, "Drops are WorldItems with a 2 min despawn"; doc 12 M3 "Drops").
      Found already in from M1: each felled raider's coins and its kind's drops from `enemies.json`
      (Fiber 50 %, 2 Stone 50 %, 3 Stone and an Iron Ore, an Oil Can 30 %, 4 Iron Ingots) lie as a
      loot bundle with a `WorldItem` id, fly to who is near, and go after `lootDespawnSeconds` 120; the
      Hog Rider's stolen item lies where it fell (`CombatTests`, `HogRiderTests`). Nothing changed
- [x] **Lost Parcels and the Mega's announcement** (doc 05 §2.1 "Guaranteed drop on death: a Lost Parcel
      (Medium Package with a random unlocked address, value ×3) plus 2 Iron Ingots. Announced on the HUD
      when spawned (\"Mega Giant sighted, north\")"; doc 12 M3 "Lost Parcels"; design choice 142).
      `waves.json` `mega.lostParcel` (`kind` medium, `valueMult` 3, `items` 2 Iron Ingots; the validator
      checks the kind, the items and counts). A felled Mega's loot has the two Iron Ingots besides its
      kind's drops ×3; the parcel (`MailSpawner.LostParcel`: an unlocked address that takes a Medium
      Package, from the loot stream, priced as a batch would price it ×3, `MailFlags.Lost`) lies in a
      bag that is nobody's where it fell, like a Hog Rider's theft: anybody takes it and delivers it as
      any mail; left lying, it goes back to the Intake with the bag (mail is never destroyed). A raid's
      Mega is announced as it comes in (`MegaSightedEvent`, its way in), the parcel when it drops
      (`LostParcelEvent`; protocol `m2.23`). The client: the feed's "Mega Horned Giant sighted, east" (red)
      and "The Mega Horned Giant dropped a Lost Medium Package for 9 Larch Lane"; the stack reads "Lost 1
      Medium Package for …" with an amber rim and "LOST PARCEL" on it. `LostParcelTests` (the content;
      the bag, the address, ×3; the Iron Ingots and none for a plain raider; taken and delivered home for
      its value; back in the Intake when the bag's time is up; a raid's Mega announced with its way in),
      `LostParcelFlowTests` (the feed's lines, the bag on the client, the stack's words), codec pins

- [x] **The Slingshot** (doc 05 §1.2 "Slingshot | 12 | 0.8 s | 25 m | Shop 200 ¢; uses Stone as ammo (1
      Stone = 5 shots)"; "ranged uses server-side hitscan"; §2 Balloon "Only ranged weapons and turrets can
      hit it"; doc 12 M3 "Player combat: … hitscan …; weapons"; design choice 143). A tool
      (`tool.shoots`: damage 12, cooldown 0.8, range 25, ammo stone, shotsPerAmmo 5; the validator checks
      them and that the ammo is an item) in the shop for 200 g from shift 2. Held, attack looses a Stone
      along the carrier's facing instead of the hammer's swing (`SimWorld.Slingshot`, `SlingRules`): the
      first raider whose body is within 0.3 m of the line and 25 m takes 12, a Balloon in the air too; the
      first shot takes a Stone from the pockets (inventory first) and loads five; with none it does nothing
      (and the hammer does not swing instead). The mail cannon stays on the other button.
      `SlingshotFiredEvent` (from, to, ground / air / miss, the shots left in the pouch; protocol `m2.24`).
      The client: a forked branch with its band and pouch in the hand, the Stone drawn flying (a spark where
      it strikes), the weapons line "[LMB] slingshot, 44 shots   ·   [RMB] mail cannon …" ("…: no Stone"),
      the shots predicted on the cooldown like the hammer's. `SlingshotTests` (the content and the shop;
      12 to a raider 10 m ahead and the Stone's five shots; held down, one every 0.8 s and a Stone every
      fifth; nothing without a Stone; the first on the line, not one beside it nor beyond 25 m; a Balloon;
      the cannon on the other button), `SlingshotFlowTests` (the line's shots on the client, a shot through
      the client's own input hurts the raider, another client hears it, the pouch's count), codec pin; the
      combat smoke shoots the bombed Balloon with it through the client's input (`slingshot.png` with
      `--shots`). The hand's model is not checked by a smoke: in that stage of the main smoke the
      first-person camera's frame did not run (its hand still showed the cannon of an earlier step), which
      is left to look into

- [x] **The Mega's aura** (doc 05 §2.1 "Aura: nearby normal enemies of the same type gain +20% speed
      within 8 m"; doc 12 M3 "mega rolls"). `waves.json` `mega.aura` (radius 8, speedMult 1.2, checked by
      the validator). Once a tick, before anyone walks, a raider of a Mega's kind within 8 m of it walks a
      fifth faster (`Enemy.BaseSpeed`, `InAura`, `SimWorld.StepMegaAuras`); a Mega is in no aura, and two
      Megas near do not stack. Nothing is drawn for it: the raiders are seen walking faster.
      `LostParcelTests.AMegasAura_…` (its kind within 8 m, not one beyond nor another kind nor the Mega
      itself, gone with the Mega); `RaidFightTests` green with it

- [x] **Lag compensation's rewind buffer** (doc 06 §4.3 "Melee: server checks the target within an
      expanded hit volume (+0.3 m) using the target's position at serverTick − attackerRTT/2 (rewind buffer
      of 250 ms)"; doc 12 M3 "Player combat: melee arc, hitscan, lag compensation rewind buffer"; design
      choice 145). Each raider keeps where it stood at the end of its last 8 ticks (`Enemy.RecordPosition`,
      `PositionAgo`, recorded once a tick after the fight's step). Every input now says the server tick its
      client drew the raiders at (`PlayerInput.View`, its low 16 bits, 0 for none; the client's
      `ServerTick − EnemyInterpolationDelayTicks`, 5; protocol `m2.25`). An input packet now carries its first input's seq and the newest one's drawn tick once (the inputs of a packet are consecutive, each earlier one drawn a tick before), 26 bytes for three inputs, 6.2 kbps up at 30 Hz (was 32 bytes, 7.7 kbps; with the tick on each input it would have been 9.1, over doc 06 §4.2's 8 kbps; `CodecTests.InputsRoundTrip` pins the size). The swing, the
      Slingshot's Stone and a manned turret's shot are judged where the raiders stood then, at most 7 ticks
      (250 ms) back, none for a client that says none or draws ahead (`SimWorld.RewindTicks`, `Rewound`,
      `SimWorld.Rewind.cs`); the damage and the shove land on the raider where it is, shoved from there. The
      swing's reach is each raider's body and 0.3 m (`MeleeHitSlack`). The automatic turret, the cannon's
      flying package and the raiders' own blows are the server's and not rewound. `LagCompensationTests`
      (the Stone hits a raider where it was drawn 5 ticks ago and misses it where it is; 250 ms at most; ahead
      and none not rewound, the wire's 16 bits; the hammer the same and its shove; its +0.3 m; the manned
      turret), `SlingshotFlowTests.BehindLatency_…` (over a loopback with latency, a client looses a Stone at
      a 7.5 m/s raider as it draws it on the line, where the server has it a metre past: hit, rewound 4–7
      ticks; it fails with the input's tick left out)

- [x] **M3 acceptance: 40 enemies to 8 clients within the per-client budget** (doc 12 M3 "40 enemies in
      interest replicated to 8 clients within the 40 kbps per-client budget; 80 kbps worst case"; doc 06
      §4.2 "≤ 40 kbps down, ≤ 8 kbps up"; design choice 146). Measured first: eight bots on the street with
      forty raiders among them were sent **70 kbps** each — 20 snapshots a second of ~410 bytes (the own
      state 49, the eight carriers 24 each, the forty raiders 9 each every other snapshot). Doc 06 §4.2's
      "Snapshots are delta-compressed against the last acked snapshot per client (bitmask of changed fields
      per entity)" was not built. Now: each input packet acks the newest snapshot the client decoded and the
      newest with the raider list in it (`InputsMsg.Ack`, `EnemyAck`); the server keeps what it sent at each
      of the last 32 snapshot ticks (`ServerRuntime._sent`) and writes each carrier and raider as its id, a
      mask of the fields that differ from the acked one, and only those, a short move as a signed byte a
      coordinate (`SnapshotDelta`, `PlayerQ`, `EnemyQ`); one not in the baseline goes whole, and so does all
      of it while nothing acked is still kept. The client keeps what it decoded by tick
      (`ClientRuntime.Baselines`) and drops a snapshot against a baseline it lacks (`UndecodableSnapshots`;
      none in the tests). The own state leaves out the saddle's 13 bytes on foot. Protocol `m2.26`. Now
      **29.7 kbps** mean, 39 in the busiest second, 4.9 kbps up. `M3AcceptanceTests.FortyRaidersToEightClients_…`
      (two minutes, 33 ms each way, 2 % lost: mean ≤ 40, busiest second ≤ 80, up ≤ 8, every client drew all
      forty, nothing undecodable or desynced); `CodecTests` (a delta's bytes, a long move whole, a missing
      baseline undecodable; whole raiders 10 bytes; the input packet 24 bytes); the prediction acceptance
      tests behind latency and loss stay green

- [x] **M3 acceptance: the pathing fuzz** (doc 12 M3 "Enemy pathing never stalls: a fuzz test spawning
      waves against 200 random wall layouts finds a path or a wall to break within 2 s for every enemy";
      design choice 147). `PathingFuzzTests`: 200 seeded layouts, each with one or two carriers on the street
      round the Post Office, 10–80 Wooden and Stone Walls and Gates put up about them in lone pieces and runs,
      and in a third a ring of walls shut round a carrier; then the raid of a random shift 2–5 at once, every
      raider of it watched for 45 s. A raider stalls when for 2 s it neither went a metre nor struck (within
      its own time between blows: a Tank's are 3 s) and was not resting where it should (its place on the raid's
      line, waiting for room at its carrier, in reach of its carrier or of the construct it goes for). First
      run: 2439 raiders, 76 stalls, two of them real bugs, both fixed:
      - **A Giant walked dead centre into a post for good**: shoved onto a tree's tile, its next leg ran
        exactly through a thin prop (0.12 m), and the collision pushed it straight back every tick. Raiders now
        steer: one whose step is undone 4 ticks running walks 70° to one side for 8 ticks, the other side if
        that is blocked too (`Enemy.Blocked`, `SteerTicks`, `SimWorld.NoteBlocked`)
      - **A Tank dithered between a wall and the Post Office**: its way round to a wall 29 m off led out of its
        30 m aggroRange, so the next repath it went for the Post Office, came back within range and turned for
        the wall again, every half second for good. What a raider already goes for (a construct, the Post Office)
        it now keeps while within its leash (aggroRange × 1.5), as it does a carrier (`AcquireByPriority`)
      The other 74 were the fuzz's own first criterion (a Tank between its 3 s blows at a wall it was breaking).
      Now 0 of 2439 stall, 10438 walls, in 9 s; with either fix taken out the fuzz finds its stall again.
      `RaidFightTests` and the rest green with both

- [x] **M3 acceptance: no friendly fire, no enemy damage to mailboxes or houses** (doc 12 M3 "(assertion
      tests)"). `M3AssertionTests`: a hammer swung with a carrier in its arc hits nothing; a cannon package
      over one carrier's head goes off at a raider beside another, and a Slingstone flies past a carrier on its
      line to the raider: no carrier loses a point. Shift 3's raid (more than 20 raiders of four kinds and more)
      fought for two minutes by two carriers standing at mailboxes: no construct was struck (none was built),
      the map's tiles (the houses) and every destination's mailbox are as they were, and a dozen mailboxes
      each take their mail after it. Both held as built; nothing changed

- [x] **The chapter 11 §10.1 sanity check: a solo carrier in shift 2 loses no belt behind six walls** (design
      choice 151). Played on the real sim, not on BalanceSim's abstract agents (`BalanceSanityTests`): one
      clumsy carrier answers shift 2's raid with six Conveyor Belts beside the street the raiders come down,
      with six Wooden Walls on their side and without; four seeds. Every raider passes within 2–2.5 m of the
      line, every one is felled, and no belt is lost or even struck either way (the doc allows 0–2 undefended).
      Doc 12's scripted scenarios (Wall Breakers at walls, Hog Riders over them at a chest, Balloons at turrets,
      Tanks shoving walls and crushing belts) were already covered by `WallBreakerTests`, `HogRiderTests`,
      `BalloonTests` and `TankTests`; nothing was added for them

M3's list in doc 12 is done.

### 5b. Playtest nits of the f32ea2e report (`mailgame-harness/results/20261126-001813-f32ea2e/report.md`, 2026-11-26)

- [x] **(a) The operated turret's view** (design choice 138). At a turret's controls the eyes are in the
      gunner's seat: over the gun's bearing, 0.3 m behind it against its facing, 2.4 m over the ground
      (`TurretSight.Seat`, `SeatBack`, `SeatHeight`; `FirstPersonCamera.GunnerEye`), not where the
      carrier stood, where the gun's head filled the middle third of the view and hid the crosshair.
      The head and the barrels are now at the bottom of the frame and the raider in front of the gun is
      seen; nothing is in the hands. The shot goes along the line of sight from the seat — the gun's
      own line — so the crosshair is still exactly what is hit (design choice 134 holds), and the gun
      head is drawn on that line for every client. The turret still does not fire by itself while
      someone holds its controls (doc 05 §4 "manual aim"; choice 125). `OperatedTurretTests`
      (`TheLineOfSight_IsFromTheGunnersSeat_OverTheGun`: a raider close beside the barrel is hit, one on
      the old line from where the carrier stands is not; the miss point from the seat); the debug-world
      smoke checks the camera is in the seat, that every corner of the drawn head and the muzzles is in
      the lower 38 % of the view, and that the prompt reads "At the Turret's controls"; with `--shots`:
      `debug-turret-operated.png`
- [x] **(b) The stale ruin prompt after a rebuild.** The live game recomputes the prompt every frame;
      the raid playtest's smoke drives the interaction itself and stopped once the ruin was gone, so
      `ruin-rebuilt.png` kept the ruin's prompt. The smoke now looks at the standing wall, recomputes the
      prompt and checks that it no longer names a ruin before the shot
- [x] **(c) The under-attack marker over the shift's plate.** `AttackMarker.KeepClear` takes the HUD's
      keep-clear boxes (`Hud.KeepClear`: the shift's plate, the line under it, the banner, panels up):
      a chevron that would stand in one (or reach up into one) goes just under it
      (`EdgeMarker.TipClear`), its words go under any they would sit on (`EdgeMarker.WordsClear`); over a
      construct in view, words that cannot stand over the chevron go 80 px to its right, clear of the
      numbers rising. The in-view chevron stands 1.7 m over the construct's top, over where its numbers
      rise to (they sat on "Stone Wall under attack"). `ConstructHitFlowTests.OnTheTopEdge_…`; the
      debug-world smoke checks the words overlap no keep-clear box and no number
- [x] **(d) Damage numbers and health bars in a picture.** They were drawn; the debug world's
      `hurt-wall.png` stood the carrier right beside the wall looking past it. It now stands 4 m off,
      facing the wall, and the smoke checks the "-200" and the bar project onto the screen
      (`ConstructHealthView.LastNumberAt`, `BarsAt`) and the marker is over the wall
- [x] **(e) The Wall Breaker's blast at a wall.** Confirmed green on aa106cb and after these changes:
      "a wall breaker ran at a wooden wall 5.0 m before the host and went off against it for 150, its
      fireball drawn 0.8 m from it"; the rendered `wallbreaker-wall.png` shows the fireball on the wall
      and the host at 100 HP. Nothing in the Wall Breaker changed

### 5c. The aa106cb playtest's new bug (`mailgame-harness/results/20261126-041122-aa106cb/report.md`, 2026-11-26)

- [x] **A raid of a team of four or fewer could not afford a Tank, and seldom a Giant** (design choice
      141). Each pulse spent budget / 6 (the finale half again): two carriers' shift 5 had 243, 40 a
      pulse and 61 for the finale, and a Tank costs 150, a Giant 60, so host and guest in shift 5 met
      29 raiders in eight minutes and never a blow at the Post Office. Two changes. (1) `baseBudget` is
      120 / 150 / **250 / 360** (was 120 / 150 / 185 / 225; doc 05 §3.2's 120 / 220 / 360 / 560):
      shifts 2 and 3, the a5d987e wall, are as they were; 4 and 5 climb back toward the doc now walls,
      turrets, the shop and perks are in (choice 70 said to). (2) **Leads**: a `weightsByShift` entry may
      say `"lead": n` — the raid buys n of it from its whole budget when it starts (the pulses' shares
      together), dearest first, each while what is left is at least `leadBudgetRatio` (1.75) times its
      cost, and they walk in one a pulse from the first pulse (the Tank walks 2 m/s; the raid is 90 s).
      What they cost comes off every pulse's share alike; a lead counts against its cap (`max`). Shift 4
      leads with a Tank, shift 5 with a Tank and two Giants. So: one carrier's shift 4 has no Tank (217 <
      262); two carriers' shift 4 a Tank and 142 of rolls; two carriers' shift 5 a Tank, two Giants and
      151 of rolls (one of them a Mega in the finale); four carriers' shift 5 a Tank, two Giants and 530
      of rolls, where pulses of 82 roll more Giants. The pulses roll as before (`SpawnPulse`); a lead that
      finds `maxAlive` reached comes with the next pulse. `SimWorld.RaidLeads`. The validator checks a lead
      is 1..max. Tests: `RaidFightTests` — its clumsy bots still win every shift for 1, 2 and 4 carriers
      with and without the cannon, within 240 s and 9 downs a head (`AClumsyTeamWinsTheRaidOfEveryShift`
      unchanged); `ATeamOfFourOrFewer_MeetsATankInShiftsFourAndFive_AndBeatsIt` (2 and 4 carriers in
      shift 4, 1, 2 and 4 in shift 5, four seeds), `ASoloShiftFour_HasNoTank`,
      `ShiftFiveBringsGiants_MoreThanTheOldBudgetBought` (0 and 1 Giants over the four seeds before),
      `TheBudgetGrowsByAThirdAtMostIntoShiftThree_ThenFasterWithTheDefences` (never past the doc's table);
      `TankTests.ATeamOfFourOrFewer_WhoBuildNothing_HasThePostOfficeStruckByTheTank` (the playtest's repro:
      two carriers in shifts 4 and 5, four in 5, nothing built — the Tank strikes the Post Office). A team
      that answers no raid at all now loses the Post Office in shift 5 (doc 01 §7): the three run-loop
      tests that played five shifts standing still (`FiveShiftsOnQuotaIsAVictory`, `NoQuota_AMissed…`,
      `AHostWithShift3AndNoQuota_…`) do so with raids off
- [x] **Found on the way: the blow that fells the Post Office broke the server's step.** `BeginResults`
      clears the field from inside `StepEnemies`; the loop then read past the end of the list (the four
      carriers' `RaidFightTests` hit it once a Tank reached the Post Office). The loop now picks up from
      the end of what is left. `PostOfficeTests.TheBlowThatFellsIt_AmongOtherRaiders_…`

### 5d. Playtest bugs of the 0e940bc report (`mailgame-harness/results/20261126-081147-0e940bc/report.md`, 2026-11-26)

- [x] **(1) A held E at a wrong mailbox emptied the whole hotbar into it.** Each hold put the selected
      stack in, `HotbarAssist` then selected the next mail stack, and the still-held E went on with that
      one: 2.5 s held put five stacks (19 items) in. A held E now puts in the one selected stack; the next
      goes in only after E is let go (`InteractionController._holdSpent`); F still delivers every matching
      stack one after another (choice 14). `InteractionTests.AHeldE_InsertsTheSelectedStackOnly_…`
- [x] **(2) The shop's number keys changed between Payday and Prep.** The shelf was the catalogue's
      order with the rotating specials in their places, so the First-Aid Kit (rotating, sixth in the
      catalogue) on special in the next Prep put every card after it one key on: [0] was the Repair
      Hammer at Payday, the Shovel in Prep. The shelf is now the fixed stock in the catalogue's order and
      then the rotating specials (`ClientWorld.ShopShelf`; design choice 144): a fixed card's key never
      changes. `ShopFlowTests.TheShelfsNumberKeys_DoNotChangeWithTheSpecials_…` (the game's own catalogue:
      the Repair Hammer is [0] either way)
- [x] **(3) The under-attack marker over "PROTECTED in the yard".** The banner kept a fixed 640 px of its
      line clear (f32ea2e, choice 138's work), and "PROTECTED in the yard   ·   until you leave it or hit a
      raider" at 28 px is wider: the chevron and its words stood on its ends. The banner's keep-clear box is
      now as wide as its words and 24 px either side, 640 at least (`Hud.BannerTextWidth`, `BannerTextRect`);
      the marker's own placing (`AttackMarker`, `EdgeMarker`) is as it was. The bag smoke checks the
      protected banner's words are all inside a keep-clear box; the raid playtest's Post Office blow checks
      the marker's words and tip are in none
- [x] **(4) Payday said "SHIFT 5 — QUOTA MISSED" under `--no-quota`.** The Payday panel's title is now
      "SHIFT 5 — QUOTA OFF (playtest)" when the quota is waived and was not met (met, it still says QUOTA
      MET), and the last shift's hint "Quota off — results in …" (`HudText.SummaryLines`, `PhaseHint`).
      `PlaytestFlowTests` (the --no-quota guest's Payday), the raid playtest's smoke checks the panel
- [x] **(5) Cursed Mail's words at 1280×720.** CURSED on a 1×1 stack (34 px) was clipped to "CURSE": a
      stack's tag is now drawn centred and smaller, 9 px down to 7, until it fits (`GridView.DrawTag`,
      `TagFontSize`); LOST PARCEL reads LOST where it would not fit. The prompt line ("✕ WRONG ADDRESS · Deliver
      Cursed 1 Postcard for … · raiders come! · deliver all matching …") is drawn smaller, 20 px down to 13,
      until it fits between the margins (`Hud.FitPrompt`). The Intake's rows say which are cursed: "9 Larch
      Lane  —  5 Letters  (2 stacks)   ·   2 CURSED" on a purple ground (`ManifestRow.Cursed`, `Lost`).
      `ManifestListTests` (the counts and the words); the raid playtest's cursed step checks the prompt's
      words lie on the screen and CURSED fits a 1×1 stack
- [x] **(6) The Repair Hammer's target health bar.** The bar over the construct was drawn (the smoke
      checked `RepairBarShown`) but stood 0.45 m over its top, above a first-person view from within the
      hammer's 2.5 m: no shot had it. Doc 09 §3's "target health bar" is now also the HUD's own, under the
      crosshair where the hold bar stands, for the construct or the Post Office the hammer is held at
      (`HudText.RepairTargetHealth`, `Hud.RepairBarValue`). `RepairFlowTests` (a third, then none once
      whole); the raid playtest's repair step checks the HUD's bar shows the wall's 150 / 300

Item 1 of this batch: `tools/smoke.sh` (SMOKEEXIT 0: the three smokes and the island bot), Sim.Tests 608 and
Net.Tests 211 green after (1)–(6).

### 5e. Playtest bugs of the e36633c report (`mailgame-harness/results/20261126-121731-e36633c/report.md`, 2026-11-26)

- [x] **(1) The under-attack chevron on "PROTECTED in the yard".** The words went under the banner
      (0e940bc), but the clamp held only the chevron's tip off the HUD's lines: pointing up at the Post
      Office, the tip stood under the playtest hint and just over the banner, and the chevron's body (20 px
      back from the tip) lay on "until". The whole chevron is now held off every keep-clear box: its outline
      for the way it points (`EdgeMarker.Extent`, `ChevronBack`, `ChevronHalfWidth`) goes just under any box
      it would touch (`EdgeMarker.TipClear` takes the angle). The hint's box is as wide as its words too,
      560 px at least ("Playtest: the shift clock is stopped · [G] ends the shift"). `ConstructHitFlowTests`
      (`AChevronOverTheProtectedBanner_…`: plate, hint and banner, an upward chevron and one beside the
      banner's end); the raid playtest's Post Office blow checks the chevron's box (`AttackMarker.ChevronRect`)
      lies in no keep-clear box
- [x] **(2) The Intake's cursed count cut off on long rows.** "3 Larch Lane — 6 Letters (2 stacks) · 1 CU…":
      the count now leads the row, where the list's ellipsis cannot reach it: "1 CURSED  ·  3 Larch Lane  —
      6 Letters  (2 stacks)", LOST likewise (`HudText.ManifestRow`). `ManifestListTests`
- [x] **(3) Payday under `--no-quota` in two words.** The card said QUOTA OFF, the hint "Quota missed —
      playtest: …" and the feed "quota missed". All say "quota off" now: the hint "Quota off — playtest: the
      run goes on · shift N in …", the feed "Shift 4 is over: quota off (0 g of 4237 g)" and not in red
      (`EventFeed`). `PlaytestFlowTests`
- [x] **(4) The Repair Hammer at the Post Office beside the counter said "Shop · closed".** The mend line
      stood only where nothing was looked at. It now also wins over a counter that serves nothing (closed,
      outside Prep and Payday); an open counter keeps its "Open Shop [E]" (E opens it, LMB still mends)
      (`HudText.FocusPrompt`; design choice 148). `ShopFlowTests.TheHammerAtTheHurtPostOffice_…`
- [x] **(5) Results said "Shifts completed 0 / 2" after shift 4 was played with the quota off.** With the
      quota waived the shifts met say nothing of how far the run went: the line is "Shifts played 4–5   ·
      quota off" (`HudText.ShiftsLine`; design choice 148). A normal run keeps "Shifts completed 3 / 5".
      `PlaytestFlowTests`
- [x] **(6) `Hud.FitPrompt` out of the tree.** On the Results → Lobby rebuild it asked for the viewport of a
      HUD not yet in the tree (`!is_inside_tree()` once a run). `FitPrompt` waits for the next frame there,
      `PromptTextRect` is empty; the smoke logs show no ERROR

- [x] **(7) A click shorter than a frame fired nothing.** The report put it down to the harness, but the
      attack button was only polled each frame (`Input.IsActionPressed`), so a press and release between two
      frames — a quick click at ~10 FPS — was never an input; interact and jump were already latched. A left
      press with the view captured is now also the next tick's attack (`ClientInput.Tapped`, as the jump),
      so a short click swings the hammer or looses a Stone once. Not covered by a unit test (it is Godot's
      input events); the smokes drive attack through `Input.Buttons` as before

Item 1: `tools/smoke.sh`
(SMOKEEXIT 0), Sim.Tests 617 and Net.Tests 216 green.

### 5f. HUD polish (`logs/fable52/ui-polish-plan.md` items 2–5, refs in `/workspace/ui-refs/`, 2026-11-26)

- [x] **One real font and one theme** (plan item 2; design choice 149). `content/ui/theme.tres` is the project's
      `gui/theme/custom`: the PanelContainer plate (dark slate, 10 px corners, a light rim), the `HudLabel`
      variation (black outline 6, the outline the HUD's labels each set before), the `DisplayLabel` variation
      (the display face, outline 7) and a `Keycap` plate. Two OFL faces under `content/fonts/` (`OFL.txt`):
      **Nunito** at weight 650 for the body and **Fredoka** at weight 600 for numbers, titles and banners (the
      shift's line, the banner, PAUSED, the health number, the Payday / Results title, the Draft's, the shop's,
      the filters' and Generating's titles). Neither has ✓ ✕ ✗, so both fall back to **PM Marks**, Balsamiq
      Sans Bold cut down to those marks and the arrows, its ascent and descent cut to Fredoka's (Godot lays a
      line out as tall as the tallest face of its chain: a Noto Symbols fallback made every 12 px line 21 px
      high and the recipe bar spilled over the screen's foot). The fonts are content read at boot
      (`UiTheme.Load`, `FontFile.LoadDynamicFont`) like the JSON, so nothing needs importing. The per-widget
      outline colour / size and the Payday and Generating panels' own plates are gone (the theme's now). The
      smoke checks the prompt is in the theme's body face and the shift's line in its display face, that both
      draw ✓ ✕ ✗ · — ×, and FontCheck still finds no missing glyph

- [x] **The gold and the quota as big numbers on the top plate** (plan item 3; ref R.E.P.O.). The Wallet and
      Quota rows left the bottom-right stack: the top plate now reads, from the top, "4700 g" in the display
      face at 30 px in gold, "quota 1240 / 4237 g" under it with the quota's bar (green once met), then the
      shift's line and the clock bar as before. Between runs the quota rows close up. Each change of the
      wallet floats "+17 g" (green; a spend or penalty "−5 g", red) beside the number for 1.1 s, rising and
      fading, summing what comes while it is up (`Hud.NoteWallet`, `StepEarnPop`; no allocation a frame).
      `HudText.Wallet` / `Quota` / `EarnPop`. `RunFlowTests`, `InteractionTests`; the smoke checks the plate
      holds gold, quota, bar, shift's line and clock, each as high as its text and none touching, and that a
      "+… g" rose for a paid delivery
- [x] **Only what is urgent at the bottom right** (plan item 4; ref Valheim, Peak). The Delivered /
      Misdelivered and Backlog / Complaint rows are gone from the HUD: they head the inventory screen in a run
      (`InventoryPanel.TallyText`, `HudText.ShiftTally`) and the Payday card has a "Backlog 3   ·   Complaint
      1" line. The Post Office row (shown only when hurt, as before) has a real HP bar along its foot and its
      mark beats while it is struck (`TrackerRow.Bar`, `Pulse`); the Raid row only in a raid, as before.
      `RunFlowTests`; the smoke checks the inventory screen's head line in Delivery, that no corner row
      shows the tallies, and the Post Office row's bar after a blow

- [x] **Shorter prompts with keycap chips** (plan item 5; ref Peak, Valheim; design choice 150). The interact
      prompt is a card: a bold noun line in the display face ("MAILBOX  ·  2 Larch Lane  ·  MATCH", "TREE  ·  5
      hits left", "SHOP  ·  closed") over verb rows, each led by a keycap drawn as the theme's `Keycap`
      PanelContainer with its StyleBoxFlat ("[hold E] Deliver 3 Letters for 2 Larch Lane ✓", "[F] Deliver all
      matching (2)", "[Space] Get off"). The explanatory clauses are gone ("Closed until Delivery", "Open in Prep
      and at Payday", "[E] Clear it away"); the delivery row ends in ✓ / ✕, which the theme's faces now draw (the
      drawn MatchMark stays beside the card). `HudText.Card` builds the text (noun, then a line a row); the HUD's
      `PromptCard` lays it out, fits the widest line down to 12 px, and tints the words by the tone, not the
      keycaps. Still screen-fixed under the crosshair (ADR-0018 H11). The Repair Hammer's line is a card too
      ("WOODEN WALL  ·  100 / 300 HP" over "[hold LMB] Mend  ·  Log x0.75 a full bar"). Tests and smokes now
      hold the card text; the harvest smoke checks the keycap drawn is HOLD E
- [x] **The polish at 1280×720, seen in rendered runs** (`--shots` under xvfb). The headless smoke's view is
      taller, so it missed three overlaps the new top plate and the prompt card made at 720 px: the hint, now
      at 145–173 px, ran into the Draft's cards and Payday's panel (anchored at a fifth of the screen, 144 px)
      and into the raid / PROTECTED banner (a quarter, 160–200 px); and a card of three rows ran down onto the
      loot cards over the hotbar, its second row under the hold bar. The Draft, the Payday / Results panel
      and the banner now hang from under the hint (`Hud.LayoutTop`); the hold and mend bars stand right under
      the crosshair and the card under them (`PromptCard` from 400 px). The raid playtest's smoke checks the
      banner is under the hint and the cursed card is under the hold bar and above 72 % of the view
      (`Hud.PromptTextRect` is now worked out from the card's size, not its rect a frame late); both rendered
      smokes pass at 720p

### 5g. Playtest bugs of the f40acb7 report (`mailgame-harness/results/20261126-161222-f40acb7/report.md`, 2026-11-26)

The report was played on f40acb7, before the HUD polish of 5f; each bug was checked against the current HUD.

- [x] **(N1) The under-attack chevron parted from its words.** At 1280×420 the chevron stood in the gap under the
      hint and "Post Office under attack" under PROTECTED; with the Intake open the words dropped to the screen's
      foot. The chevron and its words were each cleared of the HUD on their own. They are now one group: the
      words beside the chevron on the edge (level with its middle, towards the screen's middle), over it above
      the construct (`EdgeMarker.WordsAbout`), and the two moved as one under every box the HUD keeps clear, or
      over them where under runs off the screen (`EdgeMarker.GroupClear`; design choice 152).
      `ConstructHitFlowTests.TheChevronAndItsWords_StayTogether_ClearOfTheHud` (the guest at 1280×420 with the
      banner, the host at 720 with the Intake), `OverTheConstruct_…`; the raid smoke's check of the chevron and
      its words against every keep-clear box holds
- [x] **(N2) The open Intake covered the Post Office's HP row and "Close Intake [E]".** The tracker rows now stack
      from the bottom right without gaps for the hidden ones, and from the top right while the open inventory
      screen would cover them at the bottom (`PanelDodge.TrackersFromTop`). The prompt goes under the open panel,
      else over it (under the hint), else into the gutter on its left (`PanelDodge.Prompt`); the held stack's name
      waits while the prompt stands on it; the mend bar waits while a panel is open. `PanelDodgeTests`; the smoke
      checks, with the Intake open in Delivery, that the prompt and every tracker row are clear of the panel
- [x] **(N3) Cursed Intake rows cut the stack count ("… 9 Letters (2 sta…").** A row too long for the list is set
      closer ("2 CURSED · 4 Larch Lane — 9 Letters (2 stacks)"), then without the stacks, never a word cut in
      half; the whole row is the row's tooltip (`HudText.ManifestRow` with the list's measure, `InventoryPanel.FitsRow`).
      `ManifestListTests`
- [x] **(d-b) `--playtest-materials`**: the player's pockets are topped up to **20 Logs and 40 Stone**
      (`PlaytestMask.Materials`; six Wooden Walls or the Hammer's mending, ten Stone Walls once Fortify is bought,
      or 200 Slingshot shots) when a shift's Prep or Delivery starts, when they join a run under way, and when
      they are back on their feet; in the inventory before the hotbar. Only for who asked; nothing in the Lobby,
      Payday or Results (nothing is built then). No shop price or drop table changed. Protocol `m2.27` (the Hello's
      flag). `PlaytestTests.Materials_…`, `CodecTests`
- [x] **(d-a) "The hedge past the yard blocked the way to the boulders."** Checked on the sim: no. The test street's
      10 rock nodes (8 Boulders, 2 Ore Veins, grown by `Scenery.Generate`) were all reached from the spawn pad by a
      flood fill over the real `PlayerMovement.ResolveCollisions` (99 360 of 104 215 free 0.2 m cells reachable, every
      rock within reach even at twice a carrier's radius) and by a sim carrier walked to each; the nearest are 14 m
      south-west and 17 m north of the yard. The hedge and the east palisade stand on the sim's own map edge. What
      misled: `IslandView.Greenery` drew boulders from 3.5 m past the hedge, larger than the town's (×1.4–2.2 against
      ×0.85–1.35), the first rocks one sees from the yard — and no node. No rocks are drawn within 15 m past the
      town's edge now (`IslandView.RocksOff`; the island's own growth likewise); trees and bushes stay. The
      materials flag above is the unblock either way

### 5h. HUD polish, the rest (`logs/fable52/ui-polish-plan.md` items 6–11, refs in `/workspace/ui-refs/`, 2026-11-26)

- [x] **The shop as icon tiles in sections** (plan item 6; ref Webfishing 03, DRG 05; design choice 153). The counter
      is four sections — SUPPLIES, TOOLS, VEHICLES, BLUEPRINTS (`HudText.ShopSectionOf`: by kind, a tool item under
      Tools) — that flow side by side as room allows (Tools and Vehicles share a row at 1280×720). Each card is an
      80×84 tile drawn with StyleBoxes and strings (`ShopTile`, no art): a swatch in its section's colour with a
      letter-mark (`HudText.Monogram`: "RH", "Ax"), the buy key as a badge top left, the count ("×20") top right, the
      name without "Blueprint" or the count, a short tag for what stands in the way ("SHIFT 3", "OWNED", "ONCE A
      RUN", "1 EACH", "NO ROOM") and a price chip at the foot. A special has a gold frame, a gold chip and its old
      price struck through (a filled box, no DrawLine); a tile that cannot be bought is at half opacity, its chip red
      when the gold is short. What it is and the whole note are the tile's tooltip (`HudText.ShopTooltip`). Keys stay
      the shelf's places. `ShopFlowTests` (tiles, tooltip, sections, letter-marks); the smoke's shop text, card
      count, greyed and specials checks and "every card inside the view" hold
- [x] **Payday and Results as a stamped report card** (plan item 7; ref Lethal Company, R.E.P.O., DRG; design choice
      153). The Payday card: "SHIFT 2 — PAYDAY", a rubber stamp turned −8° — QUOTA MET (green), MISSED (red), QUOTA
      OFF (grey) — a rotated Label in a rimmed PanelContainer that lands with a thump, beside the postal grade in a
      ring; "Earned 1240 g of 4237 g" in gold counting up over 1.2 s; then the rows as before (delivered by kind,
      misdelivered and late, backlog and complaint, bonus, most deliveries). The grade (`HudText.PostalGrade`) is
      what went to the right box in time over all that went into a box: A from 95 %, B 85, C 70, D 50, else F; a dash
      for nothing delivered. Results: the headline, a stamp — DELIVERED for a victory, QUOTA OFF for a run with the
      quota waived, else RETURNED — and the grade, the rows per player as before, and an XP bar under the Postal Rank
      line filling with the count-up. `RunFlowTests`, `PlaytestFlowTests`; the smoke checks the stamp's words and
      turn at every Payday and at Results, and the earned line
- [x] **Hotbar polish** (plan item 8; ref Valheim, Peak). The held slot keeps its teal, rimmed thick in gold and
      lifted 5 px out of the bar with its stack; an empty slot is drawn at half strength; a tool's tile carries its
      letter-mark under its name ("Ax", "RH"; `HudText.Monogram`, inventory grids too); the Slingshot carries its shots
      left as a corner badge (`GridView.HotbarStyle`, `GridView.Badge`). The held stack's name over the bar shows for
      1.5 s after a switch (or a change of what is held) and fades in 0.4 s (`Hud.HeldAlpha`); Build mode's keys stay
- [x] **The event feed and the banners** (plan item 9; ref Lethal Company). A line said again while it is up counts
      up ("Mega Swarmling sighted, east ×2") and starts its six seconds over (`EventFeed.Add`); the HUD draws the newest
      four of the doc's five (`EventFeed.VisibleRows`), the last 1.5 s of each fading; only bad news is red, good news
      (a paid delivery, a quota met) light green. The playtest's note ("Playtest: the shift clock is stopped · [G]
      ends the shift") is a small amber tag in the top left corner, no longer a line under the plate competing with
      PROTECTED and the raid's banner (`HudText.IsPlaytestHint`, `Hud.PlaytestTagText`; a keep-clear box). One
      banner at a time held already (down, else PROTECTED, else the raid). `InteractionTests.TheFeedCountsALineSaidAgain_…`
- [x] **Edge markers that read at a glance** (plan item 10; ref DRG, Lethal Company). Over the words, a short tag and
      the distance in the display face: "PO  42 m", "Stone Wall  8 m" (`HudText.MarkerTag`); the words under it,
      smaller. While the construct is being struck (not broken) the chevron beats: a fading copy swells from it. The
      tag and the words stay one group with the chevron (item 1's `GroupClear`), right-aligned when they stand left of
      it. `PostOfficeFlowTests`, `ConstructHitFlowTests`; the raid smoke checks "PO  … m" and the beat
- [x] Seen in a rendered 1280×720 `--shots` run: the stamp measured before the theme was on it overlapped the grade
      ring (now measured from the face, with room for the turn), and an oil pump's prompt stood on the Results card
      (the prompt now dodges the Payday / Results card as it does the inventory screen)
- [x] **A warm postal palette for panels** (plan item 11; ref Webfishing 03, Stardew 07). Theme and Palette values
      only: the theme's PanelContainer plate is dark kraft at 87 % (the inventory screen, the shop, the Payday /
      Results card, Generating) with a tan rim, 4 px at the head; the shop's and the Draft's cards a darker brown with
      a muted tan rim; the shop's title in postal red (`Palette.Kraft`, `KraftRim`, `PostalRed`); the report card's
      title cream, its stamp carrying how it went. Not cream paper with dark ink: every panel's words are white on a
      black outline (the theme's HudLabel), and paper that light would need all of them re-inked — left for a pass
      with Evan (design choice 154). The one opacity serves day and night (the plan's ~85 %)
- [x] The prompt dodges the Payday / Results card from its very first frame (it stood on the card for that one frame:
      the card's rect is laid out a frame after its lines are made). The HUD makes the card's lines before it works out
      the panel to dodge, takes the old lines out of the box at once rather than at the frame's end, and reckons the
      card's box from its anchors, offsets and the size its new lines ask (`PanelDodge.LaidOut`, Godot's grow rule)
      instead of last frame's rect. `PanelDodgeTests`; the smoke checks every frame of the card that the prompt is off
      the box dodged, and on its first frames that the box is where the card is then laid out
- Not built, as asked: plan item 12 (compass strip, complaint envelope) needs an ADR-0018 amendment first

Items 1 and 6–11: `tools/smoke.sh` (SMOKEEXIT 0: SMOKE OK ×3, BOT OK, island OK), Sim.Tests 621 and Net.Tests 227
green; the base smoke passes rendered at 1280×720 (`--shots`).

### 6. M4 — Rogue-lite depth (doc 12 M4; doc 01 §4, §6; doc 10 §4), in the docs' order (2026-11-26)

- [x] **The personal perk cap** (doc 01 §4.2; design choice 155). A carrier may hold five personal perks (every stack
      counts; `personalPerkCap` in the balance, required). At the cap a personal card is closed to them
      (`OpResult.PerkCapped`, "5 personal perks held: a team perk now" on the card) while a team perk of the next
      shift's pool is still open to them; with none left the cap gives way and the sixth may be personal. A capped
      carrier whose shared cards are all closed to them is dealt three of their own at the Draft's start (free, not a
      reroll; the cap fills them with team perks), and a reroll of theirs is team cards too. The client closes a
      personal card while a team card before the player is open (`ClientWorld.AtPersonalCap`). `DraftTests` (the cap,
      the deal, the cap giving way, the balance key), `DraftFlowTests.AtThePersonalCap_…`. `tools/smoke.sh`: SMOKE OK ×3,
      the island bot once over its tick budget on a loaded box (p99 4.4 ms, mean 0.25 ms), BOT OK when run again

- [x] **The perk pool, first part** (doc 10 §4; doc 01 §2.5; design choice 156). Perks may now carry rule flags
      (`"rules"`, the closed `RuleFlag` enum of ADR-0010: `insured_rebuild`, `presort`) and prerequisites beyond shift
      and rank (`"prerequisites": { "builtAny", "blueprintAny", "vehicleAny" }`, checked against the buildings, the
      shop's blueprints and the vehicles at load; `SimWorld.PrerequisitesMet` filters the Draft's pool and the cap's
      "team perk left"). A perk needs a modifier or a flag. New stats, all the team's: `BeltSpeed`, `InserterRate`,
      `TurretDamage`, `ConstructHp`, `SpawnValue`, `DistrictsEarly`. Each acts where the number is used (no perk ids
      in code); `StatSheet.Has(flag)` is the one rule-flag test.
      - Express Lane: belts carry mail 50 % faster (server and the client's belt prediction; a carrier riding a belt
        keeps the belt's own push)
      - Greased Inserters: inserters swing twice as often
      - Presort (rule flag): the Intake's outfeed puts out the oldest mail of the street it last served first
      - Zoning Board (`second_district`): every district opens a shift early (never before shift 1; a Business Dock
        keeps its own later shift; the raiders' ways in keep theirs), and a Delivery spawns 15 % more mail value;
        the mailbox signs, the Route Console's and sorter's choices, the map's title and the Prep feed line follow
      - Reinforced: every construct's most HP ×1.4 (`Construct.MaxHp`, `ConstructField.HpScale`); those standing
        grow in proportion (the server's `ConstructDamagedEvent`s say so), those built after start at the new most;
        repair, the HUD's bars and the worn look go by `MaxHp`
      - Hot Barrels: turret shots +50 % (offered once `bp_turret` is owned)
      - Insured (rule flag): as Prep begins every ruin stands again, free, as it was (filters and routes too), where
        its ground allows; the feed says "Insured: the Stone Wall stands again"
      Tests: `TurretTests`, `InserterTests`, `BeltTests` (Express Lane, Presort), `RuinTests` (Insured, not insured,
      Reinforced), `PerkTests` (Zoning Board, the pool). The smoke's wall checks go by `MaxHp` (its Draft took
      Reinforced once and the Fortify check read 1120 of 800 HP)

- [x] **Priority Post and Local Knowledge** (doc 10 §4.3, §4.1; design choice 157). Two more rule flags:
      - Priority Post (`priority_post`, team): with it a tenth of the mail spawns Priority (its own RNG stream, drawn
        only while the flag is on; never cursed too), worth ×3, for 60 s (`priorityMailChance`, `priorityValueMult`,
        `priorityMailSeconds` in the balance). `MailFlags.Priority` and `MailItem.DueTick` (on the wire only for
        Priority mail); Priority stacks only with Priority. Delivered after its time it pays a third, as if it had
        not been Priority (`DeliveryRules.PriorityLapsed`). The slot shows a red rim and "PRI 0:42" (then "LATE"),
        the words "Priority 0:42 3 Letters for …"
      - Local Knowledge (`local_knowledge`, personal; the only personal flag): a second edge marker of the under-attack
        marker's kind, in teal, over the mailbox of the mail in hand (the map's way-finding target), on the screen's
        edge where it is out of view: "#8  54 m" over "Mail for 8 Larch Lane". No new HUD widget kind (ADR-0018);
        client only, the server only holds the flag. The smoke grants it with mail in the hotbar and checks the words
      `PerkTests` (spawn share and time, payment in time and late), `CodecTests.PriorityMail_…`, the smoke's
      "local knowledge" line

- [x] **Bunny Hop, Bike Courier, Big Pockets, Bulk Depot** (doc 10 §4.1, §4.2; design choice 158). New stats
      `AirJumps`, `BikeSpeed`, `InventoryRows`, `BikeCargoRows` (the carrier's) and `StorageRows` (the team's).
      - Bunny Hop: a fresh press of jump in the air jumps again, as high, once a time off the ground (shared movement
        step; `PlayerMoveState.JumpHeld` / `AirJumped` ride in the snapshot's move flags, so the client predicts it)
      - Bike Courier (offered once a bike is in the world): its holder rides a pedalled land vehicle 40 % faster, and
        every bike's cargo grid has a row more while anybody holds it
      - Big Pockets (stacks twice): the inventory grid 2×8 → 3×8 → 4×8
      - Bulk Depot: built chests 8×4 → 8×6 and depots 16×10 → 16×15 (a map's own chest stays as it is)
      A grid grows a row at a time below its def's (`GridContainer.Resize`, `ContainerState.ExtraRows` on the wire,
      the rows in its hash); whoever has it open is sent it whole; a death bag grows to hold bigger pockets. Protocol
      `m4.1`. `MovementTests`, `VehicleTests`, `PerkTests` (Big Pockets, shrink, Bulk Depot), `DraftFlowTests`
      (the client's inventory grows in step). Not yet looked at rendered: a 4-row inventory at 1280×720

- [x] **Bulk Mailer, Extra Labels, Postmaster's Eye** (doc 10 §4.2, §4.3; design choice 159). Stats
      `PaperMailStack`, `SorterFilterSlots`, `SorterThroughput` (the team's).
      - Bulk Mailer: a stack of letters or postcards holds twice its kind's (20 → 40, 40 → 80) in every grid, the
        server's and the clients' mirrors alike (`GridContainer.MailStackMult`, used where stacks merge); parcels as
        before
      - Extra Labels (offered once `bp_sorting` is owned): an Address Sorter's output takes up to three labels and a
        piece goes out by the first output any of whose labels catches it. The Mk1 sorter now holds three slots an
        output (`filterSlotsPerOutput: 3`) of which one is open (`filterSlotsOpen: 1`); the stat opens the rest
        (`FilterSlotsOpen`, a set past them is `NotAllowed`). The filters lie slot by slot (`Construct.FilterIndex`),
        so a list of one filter an output — a route, the debug world's sorters, a ruin's — still is a whole setting.
        On the panel Shift + click steps an output's second label and Ctrl + click its third; the card reads
        "Larch Lane + District 2"; the hint says so once they are open
      - Postmaster's Eye: every slot open and the sorters twice as fast (`BeltNetwork.SorterThroughputMult`)
      `PerkTests` (Bulk Mailer), `SorterTests` (the slots, Extra Labels, Postmaster's Eye), `RuinTests`

- [x] **Shared Build and Forecast Desk: the pool of doc 10 §4 is whole** (29 perks, none power-related; design
      choice 160). Two more rule flags:
      - Shared Build (`shared_build`): what is built or rebuilt takes what the pockets lack from the Post Office's
        depot — the map's chest by the Post Office, which the kits already fill as "the Depot" — wherever it is built
        (`BuildRules.Have(…, depot)`, `TakeMaterials(…, depot)`: pockets first). A client mirrors that chest only
        while it is open, so otherwise its recipe cards read as open and the server's verdict says if the stock falls
        short (`ClientWorld.BuildBlind`)
      - Forecast Desk (`forecast_desk`): as each Prep begins everybody gets about how much mail the coming Delivery
        brings each street (`ForecastEvent`, `MailSpawner.Forecast`: each kind's share of the spawn value over its
        price, spread over the open houses; nothing drawn from the streams), as a feed line: "Forecast, shift 2:
        ~14 Larch Lane · ~9 Oak Street · …"
      `RuinTests.SharedBuild_…`, `PerkTests.ForecastDesk_…` (said within ⅔–3⁄2 of what came), `CodecTests`

- [x] **The eight Postage Stamps** (doc 01 §6, no Brownout; design choice 161). Beside Cursed Mail: Rush Hour (tier 1,
      ×1.10), Heavy Load (1, ×1.10), Double Raids (2, ×1.25), No Roads (2, ×1.15), Postal Audit (3, ×1.20), Megamail
      (3, ×1.25), Skeleton Crew (3, ×1.30), all through the existing `StampDef`: a stamp now carries `"modifiers"` on
      the closed `Stat` set, laid on the team's stat sheet under its perks (server and clients alike,
      `RebuildTeamSheet`), and two more `StampRule`s.
      - Rush Hour: `DeliverySeconds` −30 (never under 30 s). Skeleton Crew: `QuotaPlayers` +2 (the quota's
        playerScale(n+2), and so the mail's value). Postal Audit: `ComplaintDecay` ×0.5. Megamail: `MegaChance` ×2.
        No Roads: `VehicleRoadSpeed` ×0.6 — a land vehicle on a road (the carrier's ride in the shared movement step,
        and the NPC drivers)
      - Heavy Load (rule): each package kind's share of the mix goes to the next larger package kind (Small → Medium →
        Large → Cargo, which keeps its own); letters and postcards as they were
      - Double Raids (rule): a raid in the first 60 s of Delivery too — a 10 s warning, its pulses close enough to come
        within the minute, its raiders fleeing at the minute's end — then the shift's own raid as before
        (`doubleRaidSeconds`, `doubleRaidWarnSeconds`); a shift with no raid budget gets neither
      - Tiers (doc 01 §5.2): tier 2 opens at Postal Rank 6, tier 3 at 12 (`stampTierRanks`), the host's rank; a stamp
        on already may always come off. `--playtest-stamps` opens every tier for a playtesting host
        (`PlaytestFlags.AllStamps`, protocol schema updated)
      - The Lobby: the host's [T] points at the next stamp and [Y] puts it on or off; a plate under the stamps
        reads "[T] Double Raids ×1.25 · tier 2 from Postal Rank 6" or "… · [Y] on" (it counted through every mask
        before, 256 of them with eight)
      - Results: "Score 1712 g (1240 g × 1.38 (Cursed Mail 1.15 × Rush Hour 1.1 × …))", the multipliers multiplied
      Not built: Postal Audit's "Inspector at ≥ 50" — the Postal Inspector is a run event (doc 10), and run events
      are not started in this batch. `StampTests` (content, tiers, each stamp), `CursedMailFlowTests` (the Lobby's
      pointer and lock, the Results line), `CodecTests`

- Rendered check at 1280×720 (`--shots` under xvfb): the Lobby's new stamp plate ("[T] Cursed Mail ×1.15 · [Y]
      on") fits over the other plates in `boot.png`. The rendered smoke went through the Lobby, the Draft, building,
      defences and belts with no failure in two tries, but both were cut off by the session ending before it reached
      Results. Still to look at rendered: a 4-row inventory (Big Pockets twice) and the Extra Labels card text

Batch 6 (item 1, the cap, the 29 perks, the eight stamps): `tools/smoke.sh` SMOKE OK ×3, BOT OK, island OK;
Sim.Tests 652 and Net.Tests 231 green.

### 6a. Playtest bugs of the e5be644 report (`mailgame-harness/results/20261127-001505-e5be644/report.md`, 2026-11-27)

- [x] **(N3) The crosshair on the Payday / Results card's words.** The ring is not drawn while the card or the Draft's
      cards are up (they take the mouse). The smoke checks every frame of the card and of the Draft (`Hud.CrosshairShown`)
- [x] **(N4) `--playtest-materials` piled up over knockdowns** (shots 200 → 396 → 588 → 684 → 800): the top-up on
      standing up came on top of the bag, whose return then brought the flag's materials back a second time. Going down,
      a playtester now leaves out of the bag what the top-up gives back (`TakeBackPlaytestMaterials`): what they held
      beyond 20 Logs / 40 Stone is in the bag and comes back with it; a kept hotbar's stock counts as held.
      `PlaytestTests.Materials_AKnockdownsBagReturn_DoesNotAddThemAgain` (three knockdowns stay at 20 / 40; 55 Stone
      come back to 55)
- [x] **The empty hotbar on the second shift-3 raid run** (not confirmed in the report): reproduced in the sim. A bag's
      return put everything in the inventory first, so after a knockdown the tools of the hotbar came back in the
      inventory and the hotbar stood empty. What lay in the bag's hotbar rows now goes back to its slot, else the
      hotbar, else the inventory. `DeathBagTests.ABagsReturn_PutsTheHotbarsToolsBackInTheHotbar_InTheirSlots`
- [x] **(N6) The Intake's prompt behind the Draft's "[R] New cards".** The Draft is a panel the prompt dodges, as the
      Payday card, from its laid-out box (`Hud.DraftDodgeBox`); the smoke checks it while the Draft is up
- [x] **(N7) The map's head on the hint's line.** The map hangs under the hint (`MapPanel.TopClear` = `Hud.HintBottom`);
      the map smoke checks its panel starts under it
- [x] **(N8) Old feed lines on the open shop's foot.** A feed line whose words would lie on the open inventory screen
      (the shop, a chest, the Intake) waits while it is open
- [x] **(N9) PROTECTED across the inventory's and the map's head.** The banner keeps off the open inventory screen, the
      map and the prompt: the nearest spot under or over them between the hint and the hotbar, else it waits while
      they are up (`PanelDodge.Banner`). `PanelDodgeTests.TheBanner_KeepsOffTheOpenPanels_…`
- [x] **(N10) A near raider's HP bar across the top plate.** The bars over raiders and constructs are 3D quads under the
      HUD, and the plate lets the view through; a bar whose quad falls on a box the HUD keeps clear (the plate, the
      hint, a banner, an open panel) is not drawn that frame (`WorldBarClear`, `EnemiesView.BarsHeldOff`)
- [x] **(N11) The open shop: the hint through its head, the "−200 g" pop over the plate's edge, "SHOP" on its foot.**
      The hint waits while an open panel covers its words. The gold pop rises inside the plate, not out over its top.
      The "SHOP" was the prompt card's noun line: with no room under, over or beside the shop, the card was pressed up
      onto the panel's foot. Now it goes without its noun line ("E Close") down to the hotbar's top, and if even that
      is on the panel it waits (`PromptCard.Compact`, `Hud.PromptShown`). The shop smoke checks the hint and the
      prompt are off the open shop
- [x] **(N12) "0 / 3000 HP · under attack" after the fall.** Down, the tracker reads "Post Office 0 / 3000 HP · fallen".
      `PostOfficeFlowTests`
- Not changed, as asked: N1 (not seen), N2 (gone), N5 (Swarmling is an enemy); the perk cap, the pool, the stamps and the
      HUD polish

### 6b. M4 run events (doc 12 M4; doc 10 §6; doc 01 §3.3), 2026-11-27

- [x] **The scheduler** (design choice 162). Content as data: `content/events/events.json` (`RunEventDef`: a trigger —
      `prep`, `delivery_start`, `delivery`, `payday`, `complaint` —, `minShift`, `weight`, `oncePerRun`, `needsDock`,
      `modifiers` on the closed `Stat` set, `rules` of the closed `RunEventRule` set, `params`, `kinds`, `buildings`;
      checked at load). As each shift begins (shift 2 on; none in the debug world) one event at most is rolled on the
      waves' own stream `waves.events` (`runEventChance` 0.5 in the balance, then by weight among those that may come:
      past their `minShift`, a once-a-run one not yet had, Bulk Drop only with a Business Dock open). It happens at its
      trigger and is live for the rest of the shift (`SimWorld.LiveEvents`, a bit each in the global block with
      Street Festival's street; protocol `m4.2`): its modifiers lie on the team's sheet with the stamps and the perks,
      on the server and the clients alike; its rules act through the handlers of `SimWorld.RunEvents.cs`, the only place
      that reads them (no event id in code). On in the game (`SimSettings.RunEvents`), off in tests unless asked;
      `--event=ID` (host) forces one into every shift it may come in. Announced by `RunEventEvent` (`Fired`, `Ended`,
      `Paid`, `Fizzled`, `Coming`): a feed line, the banner (the event's name for 4 s, under the down / PROTECTED / raid
      lines) and a tracker row while live (all existing HUD kinds). `RunEventTests` (no event in shift 1, about half
      the shifts from 2 over 480 rolls, each within its shifts, the same seed the same, the mail of a seed untouched)
- [x] **The events of the Small Island and the test street**:
      - Street Festival (Prep): a street with an open house that takes letters; land vehicles on it crawl at a fifth of
        their speed (the shared movement step, so the client predicts it; NPC drivers too); letters to it pay ×2
      - Postal Inspector (no roll): complaint ≥ 75 at Payday calls it for the next shift (`Coming`), whose deliveries pay
        ×0.9 (`Stat.DeliveryEarnings`); Postal Audit's "Inspector at ≥ 50" is the stamp's modifier on
        `Stat.InspectorComplaint` (−25), so the stamp of batch 6 now does what doc 01 §6 says. None at the last Payday
      - Lost Parcels (Prep): told of in Prep, the 5 parcels (Medium, value ×3) lie on the open streets as Delivery
        begins, each in a bag that is nobody's until Delivery's end (the Mega's path, `LostParcelEvent` with no enemy);
        a bag with a Lost Parcel carries a "LOST PARCEL" world label read from 30 m (a Mega's too)
      - Wildfire (a moment of Delivery, shift 4+): wooden walls, belts, ramps, elevated belts, splitters and mergers
        take 1 damage a second for 60 s unless water is within 6 m (and leave ruins as any broken construct)
      - Overtime (Payday, once a run): a quota missed by 10 % or less keeps Delivery going 60 s more; the next Payday
        checks the quota again
      - Neighbourhood Watch (Prep): no misdelivery in the shift pays +25 % of its earnings at Payday, beside the shift
        bonus and like it not towards the quota; a misdelivery says "no bonus"
      - Mega Migration (Prep, shift 3+): `MegaChance` ×3 for the shift, every felled Mega drops 2 Lost Parcels
      - Bulk Drop (Delivery's start): a Cargo item for every Business Dock open this shift, value ×1.5, into the
        Intake. The test street's dock opens at shift 3 and the Small Island's (doc 02 §3.5) at shift 4, so it can
        come from then on
      - Not built: Sea Fog (Large Island only, which does not exist yet) — left out of the content until then
      `RunEventTests` (each event), `RunEventFlowTests` (the feed, the banner, the tracker, the client's closed street
      and sheet), `CodecTests`; the smoke checks every event's line reaches the feed and the tracker row while live

### 6c. Payday MVP callouts, extended results, seed copy (doc 12 M4; doc 01 §2.4; doc 09 §2.9, §2.11), 2026-11-27

- [x] **MVP callouts on the Payday card** (design choice 163). Beside most deliveries, doc 01 §2.4's most damage (to
      raiders, by the hammer, the Slingshot, the cannon; what the blow took, not its overkill) and most built (placed or
      a ruin rebuilt by a carrier), on one line, each only when somebody did it; and "Constructs lost N" beside the
      misdeliveries when any broke. Counted from the shift's Prep (`Player.ShiftDamage`, `ShiftBuilt`; `ShiftSummary.MvpDamage`,
      `MvpBuilt`, `ConstructsLost`). Protocol `m4.3`
- [x] **Extended results** (doc 09 §2.11 "run stats"): each carrier's row adds the raiders they felled and what they
      built ("Ada: 41 delivered, 1 misdelivered, 980 g, 12 felled, 6 built · +350 XP"; damage on the wire and in
      `PlayerResult`), the run's line the constructs lost
- [x] **Seed copy** (doc 09 §2.11 "seed string with a copy button"): the Results card ends with "Seed PM1-TEST-00000001 ·
      [C] copies it"; in the Lobby and at Results, where the shop is shut, the shop's key puts the seed string on the
      clipboard and the feed says "Seed … copied" (`ClientRuntime.SeedToCopy`). A key rather than a button: the card
      takes no clicks, and C is the one key free in both
      `MvpTests`, `CodecTests`, `RunFlowTests`; the smoke checks the seed line and its copy at Results
- Not built in this batch: the Payday card's "misdeliveries with the offending addresses" and "upcoming district preview
      and mail forecast" (doc 09 §2.9; the forecast exists as Forecast Desk's feed line), the Results' "Play again (same
      seed)" / "New seed" buttons (the Lobby's [N] and G do that today)

Batch 6a–6c (the e5be644 bugs, run events, the callouts / results / seed copy): `tools/smoke.sh`'s three Godot smokes
SMOKE OK, BOT OK, the seeds valid; Sim.Tests 667 and Net.Tests 234 green. The rendered 1280×720 smoke passed after 6a
(the shop's hint and prompt, the Payday card without the crosshair and the map under the hint checked in its shots).

### 6d. Playtest bugs of the d0c338e report (`mailgame-harness/results/20261127-041832-d0c338e/report.md`, 2026-11-27)

The report played d0c338e, before 5a22419: its N3 and N6–N12 rows are the e5be644 bugs fixed there (6a) and were not
touched again. N4 and the bag's hotbar return passed.

- [x] **(N13) The Lobby's stamps line past its plate** ("Stamps: Rush Hour, Heavy Load, Double Raids"). A tracker row
      now shrinks its words from 15 px down to 11 px until they fit the plate (`TrackerRow.FitText`, `TextFits`), and
      the stamps line names at most two stamps of up to 26 letters together, else counts them: "Stamps: 3 on   ·
      score ×1.51" (the [T] line above it still names each and whether it is on). The smoke checks in the Lobby that
      every stamp's [T] line, locked and open, and the line of all eight fit (`Hud.TrackerFits`)
- [x] **(N15) "under attack" past the Post Office's plate** ("2640 / 3000 HP · under attack"): the same fit; the smoke
      checks every shown tracker line every frame of the run (`Hud.TrackerOverflows`) and the struck Post Office's line
- [x] **(N14) Four inventory rows (Big Pockets twice) over the Prep hint.** The inventory screen stays centred unless its
      head would lie on the hint's line; then it stands just under that line, as long as it still ends over the hotbar
      (`InventoryPanel.KeepBetween`, `Hud.HintLineBottom`, `Hud.HotbarTop`). The smoke gives the host Big Pockets twice
      with Local Knowledge and checks the Intake's screen with four rows starts under the hint
- [x] Minor: "You went down to a Archer" → "an Archer" (`HudText.WithArticle`); the Results' score line has one pair of
      brackets: "Score 61 g = 44 g × 1.38 (Heavy Load 1.1 × Double Raids 1.25)"
- Not changed: under `--no-quota` the quota is still shown (the flag only keeps a missed quota from ending the run; the
      quota is still what the shift is measured by, and the Payday card says "playtest: the run goes on")
- `CursedMailFlowTests` (the stamps line, the article); smoke checks above

### 6e. Postal Rank unlock tracks and seeds (doc 12 M4; doc 01 §5.2–§5.3; doc 09 §2.2, §2.11, §6), 2026-11-27

- [x] **Perk pool expansions by rank** (doc 01 §5.2; design choice 164). The facility perks (Express Lane, Greased
      Inserters, Bulk Depot, Extra Labels, Presort, Shared Build, Postmaster's Eye) ask Postal Rank 5 and the defense
      perks (Early Warning, Union Muscle, Reinforced, Hot Barrels, Insured) rank 8, as data: `"prerequisites":
      { "rankMin": … }` in `content/perks/perks.json` (doc 08 §2.9's field, read since batch 6 but never checked). The
      Draft's pool is the host's rank, fixed as the run is set up (`SimWorld.PerkPoolRank`), so a host handing the run
      on does not change it; a guest's higher rank opens nothing. `--playtest-stamps` (now also `--playtest-unlocks`,
      `PlaytestFlags.AllUnlocks`) opens the whole pool as well as every stamp tier, so a playtester of rank 1–3 still
      sees every card. `DraftTests` (the content's ranks; the pool at host ranks 1, 4, 5, 7, 8 and with the flag; a
      guest's rank 9; the host handing over)

- [x] **Practice seed** (doc 09 §6; design choice 165). There is no main menu, so the host's [P] in the Lobby chooses it
      (and [P] again leaves it, for the test street on a seed drawn at random): the test street, already the practice
      street, from `practiceSeed` (1), `practiceShifts` (2) shifts, no raid (none is scheduled; `--raid` aside, the
      raid code returns before it starts), no run event, no stamps (they come off and the Lobby's [T] line is gone; the
      server refuses them, `NotAllowed`), 0 XP in the results; the client's profile neither counts the run nor its
      deliveries. The run's kind is `RunState.Mode` (`RunMode`: `Normal`, `Practice`, `Daily`), sent in the global
      block's flags; `SimRequest.SetWorld` carries it (its `X`), so no new request kind. The Lobby's world plate reads
      "Practice · 2 shifts, no raid, no XP", the Results "PRACTICE DONE — all 2 shifts delivered" and "Practice run
      · no XP", the HUD's shift line "Shift 1 / 2". A new plate under the stamps: "[P] practice   ·   [O] daily seed".
      A practice run stays chosen run after run until the host picks another world, seed or the daily
- [x] **Daily Seed** (doc 01 §5.3, doc 09 §2.2): the host's [O]: the server reads its UTC date (`SimSettings.UtcNow`)
      and plays the Small Island from FNV-1a of "PM1-DAILY-2026-11-27" (`RunModes.DailySeed`), with the stamps marked
      `"daily"` in the content (Rush Hour and Heavy Load, tier 1, on whatever the host's rank; the [T] line is gone and
      the server refuses other stamps). The day rides in the global block (`DailyDay`, protocol `m4.4`); the plate
      reads "Daily 2026-11-27 · PM1-SMALL-…", Results "Daily Seed of 2026-11-27". [O] again, a new seed, or [V] leave it
      and take its stamps off. No leaderboard (deferred by the doc). Every stamp now has a two-letter `"code"` (CM, RH,
      HL, DR, NR, PA, MM, SC) for the seed string, checked unique at load
      `RunModeTests` (practice: world, seed, two shifts, no raid or event, no XP, stamps refused, kept for the next run;
      leaving it; the daily: the date's seed and island for anyone that day, another the next, its stamps, leaving it;
      the codes), `ProfileTests` (a practice run over loopback: the plates and keys, no raid, 0 XP, the profile
      untouched, [P] back; the daily reaching both clients, a guest's key doing nothing); the smoke's world stage goes
      island → daily → practice → back and checks the server and the plates

- [x] **Pasting a shareable seed string** (doc 01 §5.3, doc 09 §2.2 "seed field … enter"; design choice 166). The
      string now carries the stamps by their codes: "PM1-SMALL-7F3A9C21-CM.DR" (`SeedStrings.Format`; the Results'
      seed line and its [C] copy, `HudText.ShareString`; the world plate keeps the bare seed, the stamps have their own
      plate). In the Lobby the host's Ctrl+V reads the clipboard (`SeedStrings.TryParse`: any case, blanks around it,
      1–8 hex digits, codes once each) and chooses its world, seed and stamps — a run of their own, out of practice or
      the daily; a stamp of a tier their rank has not opened, an unknown world or a broken string changes nothing and
      the feed says why ("Not pasted: Double Raids needs Postal Rank 6"). The mode plate reads "[P] practice   ·   [O]
      daily   ·   [Ctrl+V] a seed". `RunModeTests` (written and read back, ten broken strings), `ProfileTests` (pasted
      over loopback, refused); the smoke's world stage comes back to the test street by pasting its own string

- [x] **MetaProfile.unlocks filled, and the Results' unlock reveals** (doc 08 §3.8, doc 01 §5.2, doc 09 §2.11; design
      choice 167). `RankUnlocks.For(content, rank)` reads what a rank opens from where the content keeps it — the kits'
      ranks, the stamps' tier ranks, the perks' `rankMin` by category, `rerollSecondRank` — and the profile file now
      holds it (`"unlocks": { "kits": ["land", "sea"], "archetypes": ["small_island"], "perkPools": ["carrier",
      "postal"], "cosmetics": [], "stampTiers": 1, "rerolls": 1 }`), set when the tracker starts and after each run's
      XP, and read back. At a rank-up the Results card says what opened under the rank line: "Unlocked: the Sea kit",
      "… Postage Stamps tier 2", "facility perks in the Draft", "a second Draft reroll" (`RankUnlocks.Revealed`,
      `ProfileGain.Unlocked`). `ProfileTests` (ranks 1, 8, 12, every reveal, the file round trip, the run that rises
      to rank 2); the smoke checks the stored unlocks

- [x] **Payday: the misdeliveries' mailboxes** (doc 09 §2.9 "misdeliveries with the offending addresses"). The server
      notes each mailbox wrong mail went into during the shift and how much (`SimWorld.NoteMisdelivery`); the summary
      carries the eight with the most, most first (`ShiftSummary.MisdeliveredAt` / `MisdeliveredCounts`, protocol
      `m4.5`), and the card's line reads "Misdelivered 3 (2 at 4 Larch Lane, 1 at 7 Oak Street)   ·   Late 0", two
      named and "+N more" past them so the card does not widen at 720p. The address is the wrong mailbox's — where the
      carrier went wrong — not the mail's own. `MvpTests`, `CodecTests`; the smoke checks the line at a Payday with a
      misdelivery
- Not built in this batch: Payday's "upcoming district preview" (doc 09 §2.9; since 7e), Results' Play again / New seed (the
      Lobby's [N], G and now Ctrl+V cover them), cosmetics; Large Island, Sea Fog, onboarding tips, leaderboard, M5

Batch 6d–6e (the d0c338e bugs; the perk pool by rank, practice, the Daily Seed, the pasted seed string, the unlocks,
the misdeliveries' mailboxes): `tools/smoke.sh`'s three Godot smokes SMOKE OK, BOT OK, the seeds valid; Sim.Tests 694
and Net.Tests 240 green. Not yet looked at rendered at 1280×720: the mode plate and the four-row inventory under the
hint (both checked headless).

### 7. Evan's ask: the top plate becomes small elements in the top left (2026-11-27; design choice 168)

Evan, 2026-11-27 7:16 AM PT: "Instead of the overlay in the top middle of the screen, can it be smaller elements in the
top left? It takes up a lot of screen real estate."

- [x] **The run's state small in the top left corner** (`TopCorner`, `Hud.LayoutTop`). The 448 × 139 px plate across the
      top centre (gold at 30 px, quota, the shift's line at 20 px, the clock bar) and the hint under it down to 173 px are
      gone. In their place, inside the safe area, one plate of 270 × 86 px: the shift's line ("Shift 2 / 5   Delivery
      3:12", display face 14 px; white, amber under a minute, red under 15 s), the clock's 3 px bar in the same colour, the
      gold ("4700 g", display 18 px; red below zero) with its "+17 g" pop beside it (15 px, rising 10 px inside the
      plate), "quota 1240 / 4237 g" (12 px, green once met) over its 4 px bar (green once met). Between runs the quota
      rows go and the plate closes up under the gold (56 px high). The hint ("Press [G] to start the run …", amber) stands
      centred on the top row beside the plate and shrinks from 18 px to 13 until it fits between the plate and the
      right edge, or the tracker column while it stands from the top right (`TopCorner.HintRoom`, `HintFit`); if it fits
      at no size it goes under the plate. The playtest's amber tag moved under the plate. Everything that hung under the
      old plate now hangs under the lower of the plate and the hint (`Hud.HintBottom`, `HintLineBottom`): the banner,
      the Payday / Results card and its title line, the Draft's cards (all from 120 px instead of 181), the prompt's
      ceiling, the map's top (`MapPanel.TopClear`), the inventory screen's `KeepBetween`; the world labels' and bars'
      keep-clear boxes (`Hud.KeepClear`, `WorldBarClear`, `PanelDodge`) take the plate where it now is. The debug world's
      amber lines moved under the plate
- [x] `TopCornerTests` (the rows in order and on the plate, the plate far smaller than the old one, the hint's room and
      size at 1280 px with and without the trackers on top); the smoke checks the five rows in order on the plate, the
      plate small in the top left inside the safe area, the hint's words never on the plate nor on a tracker row every
      frame, the banner and the Draft under the hint and the plate; the name tag's check stands the guest 0.9 m away so
      that the name falls on the hint's row (at 1 m it no longer meets any HUD line)
- Checked rendered at 1280×720 (`--shots` under xvfb, the full run and the raid playtest, SMOKE OK both): the corner
      plate in Prep, Delivery, Payday (with the "+72 g" pop), the Draft and the Lobby (practice / daily / stamps plates);
      the hint on the top row clear of it; the Draft's cards, the Payday card and the raid's banner under it; the smoke
      now also saves a shot of the Intake's screen with four inventory rows (`inventory-four-rows`)
- For Mail Lead to file: **an ADR-0018 placement amendment** — the wallet moves from the top right to the top left
      with the timer (Evan's call here; ADR-0018 already had the timer top-left)

### 7a. M4 — the Large Island (doc 12 M4; doc 02 §1, §3.1–§3.8, §3.11–§3.12; doc 01 §2.1, §5.2), 2026-11-27

- [x] **The Large Island map** (`LargeIslandGenerator`, design choice 169). Two or three towns on the south coast of an
      island of 500 × 500 tiles (1000 m; `IslandTerrain.Shape`: size, radius, the grid's own water, a channel north),
      west of one another: the Post Office's, a medium town of two streets (main and north, 66–74 tiles), east, its
      main street leaving the map (the raiders' first way in, as on the Small Island); an inlet of the sea (12–16
      tiles of water, shelving two tiles in from beach banks, deep between, on into the harbour basin) west of it; then
      either a large town of three streets (74–82 tiles), or a medium one of two (64–72) with a small one of a single
      street (46–52) 40–48 tiles down a long dirt road further west. The towns are ≥ 150 m apart centre to centre.
      Districts: 1 is the 10–12 houses nearest the Post Office, 2 the rest of its town, 3–5 the other towns' in
      distance order (the second town split evenly into two or three, the third town 5), so a crossing is in play from
      shift 3 (doc 02 §3.7). Districts of 8–18 houses, 56–76 houses in all (mean 63 over 100 seeds; doc 01 §2.1 "end
      nearer 60–70"), else the draw is made again (eight attempts). Each of the first two towns has a Business Dock on
      its beach over deep water, open from shift 4 (doc 02 §3.5 "Yes on Large Island"); four oil seeps, two by the
      inlet's banks (doc 02 §3.2 marsh). The client builds it from the seed like the Small Island: the ground leaves the
      inlet open (`WorldView.AddGround` a row at a time where water runs through a chunk), the basin is drawn wherever
      the map has water (`IslandView.Basin`: the bed, quay walls along every land/water edge, sea walls at the map's
      edge, one sheet of water), the north hedge breaks for the inlet, the islets stand out past a 1000 m coast.
      **The Lobby:** `SimWorld.WorldChoices` is now test street, Small Island, Large Island; the host's [V] steps
      onto it from Postal Rank 3 (`largeIslandRank` in balance.json; `SimWorld.WorldOpen`, the server answers
      `RankTooLow` below it), or with `--playtest-unlocks`; `--world=large` hosts it straight away. The seed string is
      "PM1-LARGE-0000002A" (pasting one below rank 3: "Not pasted: the Large Island needs Postal Rank 3"); the world
      plate "Large Island · PM1-LARGE-…". `MetaProfile.unlocks.archetypes` lists "large_island" from rank 3, and the
      Results card reveals "Unlocked: … the Large Island" at the rise. The Daily Seed stays the Small Island.
      `SeedViewer --large` (ferry lanes and docks in the line, ',' ';' water and '-' lanes on the map)
- [x] **Ferry lanes and reachability** (doc 02 §3.8, §3.12; doc 12 M4 acceptance). Half the seeds' inlets run right
      through the island (the terrain's channel on north to the sea); the others end 8–11 tiles short of the north
      edge and a dirt road leads round the head from the PO town's north street to the next town's. Where no walk
      joins a town to the Post Office's, `FerryLanes.Mark` parts the ground into what can be walked between and joins
      each ground holding destinations to the reached ones by the nearest two shore tiles with only water between
      (ties to street end to street end: the main streets run down to the water) — `WorldMap.FerryLanes`, in the world
      hash. `WorldGenerator.Validate` now asks every mailbox be walked to from the pad or from the far end of a lane
      whose near end is walked to, and the streets to be one network per shore (`RoutingGraph.Components`). Never a
      soft lock: whatever the kit, a run on a ferry map starts with the team's Rowboat moored at each lane's near end
      (`SimWorld.MoorFerries`; Rowboats are in the shop from shift 2, Piers need no blueprint). The raiders come in only
      where they can walk to the Post Office (`SpawnEdges`: a street mouth beyond the inlet is no way in; one flood
      from the pad, `TilePathfinder.Reach`, instead of a search per edge tile). The map draws each lane dashed, "FERRY"
      by it. **100 seeds validate** (`LargeIslandTests`: every destination walked to or ferried, ≥ 1 Business Dock,
      unique labels, the districts' towns, lanes only where needed and over water only, the raiders' ways in walkable,
      both crossings and both town counts among them; generated in parallel, ~8 s)
- [x] Fixed on the way: a Business Dock took its number past its street *segment's* houses, so on Small Island seeds 15
      and 132 it shared a house's label ("14 Heron Bend" twice); it now numbers past the whole street's
      (`WorldGenerator`, `WorldGeneratorTests.NoTwoDestinations_ShareALabel`). Scenery's "is it free" check looked at
      every prop placed so far (850 ms on a three-town island); it asks a grid of 4 m cells now, the same answers
      (the Small Island's props unchanged)
- `LargeIslandTests` (6: determinism, the 100 seeds, Cargo for its docks by a solo shift 5, the 1000 m island and its cut inlet, a ferry crossed by the
      moored Rowboat to a far mailbox, a run in the PO town), `WorldChoiceTests` (the rank gate at 1, 2, 3 and with the
      flag; the seed string), `ProfileTests` (the unlocks and the reveal at rank 3, the refused paste), `RunModeTests`;
      the smoke: the Lobby refuses a pasted Large Island at rank 1, `tools/smoke.sh` validates Large Island seeds 1–20
      and a bot plays one to "BOT OK"; looked at rendered (`--lookdev` on Large Island #1: the ferry's view across the
      inlet, the inlet from above, the island)

### 7b. M4 — Apartment Complexes (doc 02 §3.5–§3.6; doc 03 §2.1–§2.2), 2026-11-27

- [x] **Apartment Complexes** (`Apartments`, design choice 170). After a town's houses are laid out, one house of its
      districts of shift 4–5 whose lot has two tiles of open grass beside it becomes a complex: the lot widened to 6 × 4
      tiles (doc 02 §3.5 "4 × 6 lot"), a block of 5 × 3 tiles at its back, its Mail Room entrance at the street where the
      house's mailbox stood, and 6–12 units (from the "apartments" stream, so the town is drawn as before). At most one
      a medium town: on the Small Island in district 4 or 5 (42 of seeds 1–50 find room), on the Large Island in the
      second town (district 4, or 4–5 when that town is large; every seed), none in the Post Office's town (no district
      past 2) nor the small third. One `DestinationDef` with `Units` and one interaction point; mail is addressed to
      "9 Ropewalk, Unit 4" (`AddressId.Unit`, already in the codec), and `DestinationDef.Takes(address)` is the match
      everywhere a destination meets mail — the hand, belts, pipes, the truck's stops and drivers, the HUD's mark and
      F's "deliver all matching", the map and the Mail chip (`WorldMap.FindDestination` by the complex). The Mail Room
      takes every kind but Cargo (content's `acceptedBy`); a unit it does not have is a misdelivery (doc 03 §2.2 rule
      5). **Mail for it:** the spawner weighs every address alike (doc 03 §1.3), so a complex of 10 units draws ten
      houses' share; the one draw that picks it says the unit (`MailSpawner.Weighted`; on a map without complexes the
      draws are what they were). The debug world's feed and Bulk Drop give its units in turn. **On screen:** a
      three-storey brick block with white bands, a parapet and a roof tank, rows of windows, the Mail Room's glazed door
      under a canopy lit like a porch (`ApartmentBuilder`), "9  APARTMENTS" over it, and at the street a bank of steel
      unit boxes on a post (`MailRoomBoxes`), labelled "9 Ropewalk · Mail Room · Units 1-10"; the prompt reads "MAIL ROOM
      · 9 Ropewalk · MATCH" (`HudText.DestinationNoun`). SeedViewer lists it and draws its block as 'A'
- `ApartmentTests` (3: placement over 30 Small and 12 Large Island seeds — district, units, wide lot, block tiles,
      nothing on it, the map still valid, its units and label —; every kind but Cargo taken for its units, a wrong unit
      and a house's mail misdelivered; its mail in shift 4 for its units, well over one house's share). Looked at rendered
      (`--lookdev` on Small Island #1's complex: by day and dusk)

### 7c. M4 — the PO Box Bank (doc 02 §3.5; doc 03 §2.1), 2026-11-27

- [x] **PO Box Bank** (`PoBoxes`, design choice 171). Every generated island has one at the street before the Post
      Office's hall, on the verge row of district 1 ("inside PO district"), 8–16 boxes from the "poboxes" stream, one
      destination with a box a unit (the `Units` / `Takes` of 7b) numbered past its street's houses ("PO Boxes 1-14 · 23
      Larch Lane"; a piece reads "PO Box 7, 23 Larch Lane"). It takes postcards and letters (the content's `acceptedBy`),
      nothing bigger ("does not fit these boxes"); a box it does not have is a misdelivery. In the mail draw the bank is
      **one address** among the houses, its box a draw of its own (`MailSpawner.Weight`) — a box an address would hand it
      half of shift 1's letters, a few steps from the Intake. No fence, bushes or house of its own; on screen the bank
      of steel boxes on a post (`ApartmentBuilder.MailRoomBoxes`), on the map "BOXES" at it; the prompt "PO BOXES · 23
      Larch Lane". The map's ring round the houses of the mail carried and its route now go by the destination, so a
      unit's or a box's mail rings its complex or bank (`MapGuide.Carried`)
- `PoBoxTests` (3: one bank on 30 Small and 8 Large Island seeds — district 1, its boxes, walked to, its verge in the
      district, labels unique —; letters and postcards for its boxes, nothing bigger, a wrong box misdelivered; its mail
      letters for its boxes, about one address's share); tests that took every destination for a house now skip the
      bank (`WorldGeneratorTests`) or address mail by `DestinationDef.MailAddress` (`MapFlowTests`). Looked at rendered

### 7d. M4 — the Sea Fog run event (doc 10 §6), 2026-11-27

- [x] **Sea Fog** (`content/events/events.json` "fog"; design choice 172). "Random Delivery start (Large Island) · Boat
      speed −30%, Balloons do not spawn": rolled like the other events, as Delivery starts, only where the map is one
      its new `"maps"` names (`RunEventDef.Maps`, `MayCome`; on the test street and the Small Island it never comes,
      even forced). Its modifier `BoatSpeed ×0.7` is a new team stat (`Stat.BoatSpeed`): a boat's top speed on the
      water, ridden (`PlayerMovement.Step`'s `boatMult`, predicted alike on the client) or crewed by a depot's driver.
      Its rule `sea_fog` keeps every airborne raider out of the raid's pulses while it lies (`SpawnRaidPulse`; a led
      Balloon is skipped). On screen the fog rolls in over four seconds: grey, thick (density 0.0045 → 0.06), over
      the sky too (`Atmosphere.TargetFog`, driven by the live rule); the tracker row and banner are the events' own.
      `--event=fog` forces it on a Large Island; `--lookdev-views` takes a fifth part, the fog 0..1. The live events'
      mask is sixteen bits now (`RunEventDef.MaxEvents` 16; the global block's `u16 events`, protocol `m4.6`): Sea Fog
      is the ninth event
- `SeaFogTests` (3: only on the Large Island, live from Delivery's start with BoatSpeed 0.7; a Rowboat rows 2.1 m/s
      against 3; a shift-5 raid with no Balloon among 10+ raiders), `RunEventTests` (the content), `CodecTests` (an
      event past the eighth's bit round-trips), `ContentValidatorTests`. Looked at rendered (the ferry's view in the fog)

### 7e. Payday's upcoming district preview (doc 09 §2.9), 2026-11-27

- [x] **The next shift on the Payday card** (`HudText.Upcoming`). Under the MVP line: "Next: District 3 opens in shift 3
      ·  13 houses on Fern Hollow, Quay Street +1" (the destinations whose district — or own shift, a dock's — opens
      next shift, with the Zoning Board's early districts), then, when any, "By the ferry" (a Large Island's far town no
      walk reaches), "an Apartment Complex (10 units)", "2 Business Docks open", "New mail: Postcards, Large Packages"
      (the kinds whose first shift is the next and that something open then takes — Cargo waits for the docks). Nothing
      after the last shift or a missed quota that ends the run. The forecast by street stays the Forecast Desk perk's
      (doc 10 §4.3), told at Prep
- `PaydayPreviewTests` (2: a Small Island's shift 1 → 2 card; a Large Island's shift 2 card by the ferry); looked at
      rendered at 1280×720 (the test street's card: one district, the new-mail line; the card still clear of the hotbar)

### 7f. `--playtest-perks=id,id` (playtests), 2026-11-27

- [x] As host, the named perks (ids of content/perks) are the first cards of every Draft, past the pool's shift and
      Postal Rank, so long as somebody here could take them (not a perk held to its limit, nor one excluded by a card on
      the table); the rest of the offer is drawn as ever, and a reroll draws from the pool alone. An unknown id stops the
      boot with exit 2 ("--playtest-perks: no such perk 'nope'"). Host-side like `--event` (`SimSettings.ForcedPerks`),
      no protocol change. `DraftTests.APlaytestsPerks_AreTheFirstCards_PastThePoolsRank_ButNotOnAReroll`

### 7g. Playtest bugs of the 16e094f report (`mailgame-harness/results/20261127-080948-16e094f/report.md`, 2026-11-27)

The report played 16e094f (before this batch: the old top-centre plate). Its fix re-checks passed or were not observed
(N14 Big Pockets twice and N15 the struck Post Office's pill: the smoke checks both). Its new bugs:

- [x] **(1) "White world-marker pills" over the map panel.** They were the prompt card's four empty keycaps: the card's
      constructor put up "" while "" was already its text, so the early return left the four rows, keycaps and all,
      visible under the crosshair until the first prompt came — over the map too (the HUD is drawn over it). Seen in
      every shot with the hands in Prep or the Lobby (`PromptCard._laidOut`). The smoke checks no keycap is drawn while
      there is no prompt, every frame
- [x] **(2) The red "Postal Inspector…" feed line touched the mailbox prompt.** A feed line whose words would meet the
      prompt card's waits while the card is up (the card's words win, as the open panels do; `Hud.Refresh`); the smoke
      checks every frame that no shown feed line meets the prompt's words (`Hud.FeedWordRects`)
- [x] (4) The Results' score base (13 g) over the Paydays' "Earned" (12 g): the no-misdelivery bonus is in the run's
      score, and its Payday line now says so ("No misdeliveries: bonus +1 g, into the run's score")
- (3) The Draft's auto-pick when idle is as designed (noted by the report for context)

Batch 7–7g (Evan's top-left HUD; the Large Island with ferry lanes and its 100-seed validation; Apartment Complexes;
the PO Box Bank; Sea Fog; Payday's preview; `--playtest-perks`; the 16e094f playtest's bugs): `tools/smoke.sh` SMOKE OK
×3, BOT OK on the Small and the Large Island, the seeds valid; Sim.Tests 716 and Net.Tests 245 green (the 8-client
acceptance run once failed its 2 ms tick bound while the box was loaded — CPU pressure avg60 23 % — and passed alone:
mean 0.04 ms, p99 0.54 ms). Rendered at 1280×720: the default and raid smokes SMOKE OK; the corner plate, the Lobby,
the Draft, Payday, a four-row inventory, the Large Island, an apartment block, the PO boxes and the fog looked at.
Next in the docs' order: Cargo by boat to the far town's dock (the Motor Boat route of doc 11 §4), the map's outline of
the incoming district (doc 01 §2.1 "Preview"), then M5.

### 8. M4 — onboarding tips, the replay acceptance test, cosmetics, the Results keys (doc 12 M4; doc 09 §6, §2.11; doc 10 §8), 2026-11-27

The 24cbd0a playtest was still running when this batch began (its results directory had no report yet); the build was
green at 24cbd0a (Sim.Tests 716, Net.Tests 245, `tools/smoke.sh` SMOKE OK ×3, BOT OK ×2), so M4 went on meanwhile.

- [x] **Onboarding tips** (`TipTracker`, design choice 173). A profile with no finished run sees, in shift 1's
      Delivery, one tip at a time on the hint's line (amber, top row beside the corner's plate; the hint is empty in
      Delivery): "Tip: pick up mail from the Intake — [E] at the Intake, click its rows", then while carrying mail "Tip:
      match the address — hold [E] at the mailbox that says MATCH", then "Tip: build a belt from the Intake's outfeed —
      [B], then [n] for the belt" (n is the belts' Build mode key, from the content), and in the shift's last minute (or
      once the others are done) "Tip: raids start next shift — build walls and turrets in Prep" (not in a practice run
      or a one-shift run). Each ends "[H] hide tip". A tip is done when the local carrier does the thing (holds mail;
      delivers by hand; builds a belt; reaches Payday with the raids' tip shown) or puts it away with H, and is written
      into `MetaProfile.TipsDone` (`"tipsDone"` in the file) and saved: never shown again. A profile that has finished a
      run sees none; `--playtest-tips` forces them on any profile and in any shift (the done list is then not read).
      No new HUD widget kind: the hint's own line (ADR-0018).
- [x] **The Lobby's "How to play" card** (doc 09 §6). H in the Lobby puts up the Payday / Results card (the same plate,
      title face and dodging) with the shift loop in seven lines: "A run is 5 shifts; each is Prep, Delivery and
      Payday", Prep (build, buy at the counter, [G] ready), Delivery (take mail from the Intake, match each address),
      belts / sorters / trucks, Payday (meet the quota or the run ends, then a perk), raiders from shift 2, "[H] close".
      The Lobby's hint ends "[H] how to play" for everyone. The card leaves with the Lobby.
- [x] Tests: `TipTests` (a first run's order intake → address → belt → raids, the done list saved and read back, none
      past shift 1 or for a played profile, the forced flag, H's dismissal; the Lobby hint and card lines). The smoke opens
      and closes the card in the Lobby (its words, on screen, clear of the corner's plate, the hint and every Lobby
      plate; shot `how-to-play`), checks every frame that a tip is the hint's line in Delivery (the hint checks keep it
      off the plate and the trackers), and that shift 1 of its fresh profile showed the Intake's tip and ended with the
      Intake's and the address's tips done.
- [x] **The replay acceptance test** (doc 12 M4: "Same seed + stamps + player count reproduces the mail schedule and
      perk offers exactly"; `ReplayTests`). Two servers set up alike — the Small Island with Rush Hour and Double Raids
      for two carriers, the Large Island with Megamail solo, the Daily Seed (a fixed UTC date) for three — play three
      shifts with run events, raids, starting kits and the Draft on, idle carriers (no quota), the host rerolling the
      first Draft once and everyone taking the first open card. Every mail item as it first reaches the Intake (tick, id,
      kind, address, value, shifts, flags, due tick: 340–600 items a run) and every offer (three Drafts and the reroll)
      are the same; another seed gives another schedule. It found no non-determinism (the sim's sets and maps iterate in
      insertion order, never by hash; the daily date comes from `SimSettings.UtcNow`).

- [x] **Cosmetics** (doc 10 §8, doc 01 §5.2 rank 15+; `Looks`, design choice 174). Tints with no new art and no
      gameplay effect, in `content/cosmetics/cosmetics.json`: 8 uniform colours (Post Red, Royal Blue, Forest Green,
      Mustard, Plum, Charcoal, Stamp Violet, Coral) and 6 cap colours (Red, Navy, Green, Spotless White, Gold, Black)
      after the defaults (the team colour of the carrier's place, a cap a shade darker). One opens at each Postal Rank
      from 15 (uniform 15, cap 16, … up to 25), four by the doc's achievements: first Victory (the Gold cap), Victory with 3
      stamps (Stamp Violet), 1000 lifetime deliveries (Charcoal), a zero-misdelivery run (Spotless White). In the Lobby
      U steps the uniform and J the cap through what is open; the Lobby's "Look: Royal Blue, Gold cap   ·   [U] [J]"
      plate says what is worn (at rank 1 "Look: team colour   ·   more at rank 15"). The profile keeps them (`"cosmetics": {"uniform", "cap"}`,
      `"achievements"`, `unlocks.cosmetics`); the client sends its look to every server it joins (`SetLook`, Lobby or
      Prep), and the others see it: the carrier's jacket and cap are drawn in it (the body drawn anew when it changes).
      The Results' "Unlocked:" line names a rank's cosmetic and an achievement's ("the Gold cap for first Victory").
      Protocol m4.7 (the look rides in the snapshot with the kit). `CosmeticTests` (content, opening by rank and
      achievement, the profile file, the achievements of a run, two clients: the look from the profile on joining,
      the keys, Lobby only); the smoke checks the Lobby's look line and that a guest's Post Red and Gold cap reach the
      host and its drawing (shot `nametag`).

- [x] **Results: Play again (same seed) / New seed** (doc 09 §2.11). At Results the host's hint reads "[R] play again
      (same seed)   ·   [N] new seed   ·   [G] back to the lobby" (a practice run: "[R] practise again"). R takes the
      team back to the Lobby and starts the run again at once on the same world, seed and stamps; N the same on a new
      seed of the same world (as the Lobby's N draws it). Client-side, no protocol change (`ClientRuntime.PlayAgain`:
      ContinueRun, then in the Lobby NewSeed and StartRun). `ResultsKeysTests`; the smoke checks the Results' hint.

- [x] **The map's outline of the incoming district** (doc 01 §2.1 "Preview: the map shows the incoming district
      outline"). The M map draws an amber line round the lots, yards and houses of the district(s) opening next shift
      (not their streets), and that district's "Opens in shift N" reads "Opens next shift" in amber; the later ones stay
      hatched grey with their shift. The forecast half of the preview is the Forecast Desk perk's (choice 160). The
      smoke opens the map on the Small Island in the Lobby and checks the outline is drawn (shot `map-incoming`).

### 8a. Playtest bugs of the 24cbd0a report (`mailgame-harness/results/20261127-120917-24cbd0a/report.md`, 2026-11-27)

The report played 24cbd0a (before section 8). Its checks of the top-left plate, the 16e094f fixes, the Large Island,
the apartments, the PO boxes and the forced perks passed or were partial for want of time at the box's frame rate; its
tests were green (the island bot's 2 ms tick budget failed once under the box's load and passed idle). Its new bugs:

- [x] **N17: the "PROTECTED at the mailbox" banner lay on the playtest's tag** ("Playtest: the shift clock is stopped")
      under the corner's plate. The banner's line, the cards and the panels now hang under the tag while it is up
      (`Hud.LayoutTop`), and `HintBottom` (the prompt's ceiling, the map's top, the inventory's) counts it. The raid
      playtest smoke stops the clock for a few frames and checks the banner's line stands under the tag (shot
      `playtest-tag`); without the fix the check fails.
- [x] **N18: every PO box's mail read "#17" in the hotbar** (the bank's street number). A stack's tag is now "Box 13"
      for a PO box and "#12-3" for a flat of an Apartment Complex, "#17" for a house (`HudText.MailTag`). `MailTagTests`.
- [x] **N19: the map's "Opens in shift 3" lay on street names; the crosshair was drawn over the map.** Each such label
      takes the first place near its district's middle house clear of the street names and the other labels
      (`MapPanel.OpensLabelRects`), and the crosshair waits while the map is up. The smoke checks both on the Small
      Island's map (which showed three labels on one another before).
- Facts, as designed: `--playtest-perks` offers its perks past the pool's rank and prerequisites (extra_labels at rank
  1); `--raid` raids inside Delivery, so the plate reads "DELIVERY".

Batch 8–8a (onboarding tips and the How to play card; the M4 replay acceptance test; cosmetics; the Results' Play again /
New seed; the map's outline of the incoming district; the 24cbd0a playtest's N17–N19): `tools/smoke.sh` SMOKE OK ×3,
BOT OK on the Small and the Large Island (once the island bot's 2 ms tick budget failed under the box's load, p99
2.38 ms, as in the playtest's own run; it passed on the rerun); Sim.Tests 719 and Net.Tests 254 green. Rendered at
1280×720: the default and raid smokes SMOKE OK; the How to play card, a tip, a guest in Post Red with a Gold cap, the
map's outline and labels, and the playtest tag looked at. Next in the docs' order: Cargo by boat to the far town's
dock (doc 11 §4's Motor Boat route), then M5.

### 9. Keeping the build green; the far town by Motor Boat (2026-11-27)

No playtest report of 07a41ed or later had landed (the newest, 20261127-120917-24cbd0a, was fixed in section 8a); the build was
green at 07a41ed (Sim.Tests 719, Net.Tests 254, `tools/smoke.sh` SMOKE OK ×3, BOT OK on both islands). A break found in the
Large Island's M4 work came first:

- [x] **Tile columns past 255 on the Large Island.** Its maps are up to 260 tiles wide (seeds 1, 4: 258 and 259), but a tile's
      x and y went over the wire as bytes, in every request (placing, removing, configuring, pushing, turrets, ruins) and every
      construct, belt, pipe, turret and driver event and the welcome's constructs: a wall asked for by the east street mouth,
      where the raiders come in, went up at column 1 (or 2, 3) at the far west end. They are u16 now (protocol m4.8).
      `LargeIslandTests.AWallIsBuiltPastColumn255_WhereItWasAskedFor` (fails with the old byte), `CodecTests` (a construct
      at column 257 in the welcome)
- [x] **Cargo and mail by Motor Boat to the far town** (doc 11 §4 "Motorboat to second town · Large Island only", doc 04
      §3.3, doc 10 motorboat / small_port / bp_motorboat; design choice 175). What already worked when looked at: the Large
      Island's basin runs under the whole south coast, deep under the east half of each town, so a Small Port goes up by
      the Post Office town's dock and a hired captain sails Cargo to the far town's Business Dock over the water and back
      (now proved on a through-inlet seed and a road-round-the-head seed). What was missing was the far town's other mail:
      the dock takes Cargo only. Now **the team's second Small Port is the far town's harbour**: a captain's route may
      name houses, streets or districts no boat can lie by; each such house is served from the team's port nearest it if
      that is not the captain's own (`SeaRoute.PortFor`), and after the docks the trip calls at those ports
      (`DepotDriver.Ports`): the boat sails into the other port's bay and lies there while **an inserter behind the port's
      loading face** (its back on the face, facing inland) takes the mail out into what stands in front — a chest, a belt,
      a sorter, a mailbox — and leaves when none is left for that port's houses or none has gone for 4 s
      (`npcDepartWaitSeconds`), then on or home. The same inserter unloads a boat a carrier leaves in that bay (or any
      port's), so a carrier can sail the town's mail across too and let the far side's belts take it on. The home port's
      Route Console offers the streets and districts the team's other ports are nearest; its line counts them ("1 dock,
      1 other port   ·   … m round trip over the water"); the captain's status says "sailing to the Small Port by 13 Sorrel
      Walk (2 of 2)", "lying at the Small Port by …: an inserter behind its loading face takes the mail out"; the feed's
      "The captain sets out with the boat: 2 stops" (stops, not docks). Protocol m4.9 (the driver event names the port
      of its leg). `FarTownRouteTests` (the crate to the far dock and back on seeds 1 and 2; dock then port, three
      letters out into the far chest, a Post Office town letter left aboard, the events of the leg; a carrier's boat left
      in the far bay unloaded by the inserter, none at home), `FarTownFlowTests` (over loopback: the console's choices and
      line, key 7, the client's status lines of both legs, the feed), `CodecTests`, `CaptainFlowTests`. The smoke:
      `--smoke --world=large --shift=4 --boat-route` builds the two ports, the inserter and the chest through the
      client, routes and hires at the real console panel, and follows the captain through Delivery (the client's boat
      within 0.4 m of the server's, seen lying in the far bay; the crate in the feed; three letters in the chest; the
      boat back home) — in `tools/smoke.sh` as "boat route OK"
- [x] **The shop's services** (doc 10 §3 `forecast`, `po_repair`; doc 08 §2.8 kind "service"; design choice 176), the
      next leftover named in the docs (choice 160: "the Extended Forecast is a shop service … that does not exist yet").
      **Extended Forecast** (100 g, from shift 1, once a shift for the team): bought in Prep it tells everybody the coming
      Delivery's mail by street, the Forecast Desk's estimate ("Forecast, shift 2: ~14 Larch Lane · ~9 Heron Bend · …");
      at Payday the next shift's; at the last shift's Payday there is none to tell ("No shift left to forecast", tag LAST
      SHIFT). **Emergency PO Repair** (200 g, from shift 2, as often as wanted): the Post Office +1000 HP at once, up to
      its full bar; not while it is unhurt ("The Post Office is unhurt", tag UNHURT); the feed "You bought Emergency PO
      Repair  -200 g   ·   the Post Office +1000 HP". Both are content (`"kind": "service"`, `grants.service`,
      `grants.amount`, `"oncePerShift"`; the validator refuses an unknown service or a repair without an amount; "hire"
      is still refused at the counter: hires are made at the consoles), at the end of the catalogue so no card's number
      key moved, drawn at the end of the Supplies row. Found on the way: the counter's "already owned" check only looked
      at once-a-run entries. `ShopServiceTests` (content; the forecast for everybody, once a shift, the next shift's at
      Payday, none at the last; the repair from shift 2, +1000, capped, not unhurt), `ShopFlowTests` (the cards' notes
      and tags, the feed, the Post Office's HP on the client), `ShopTests` / `ContentValidatorTests` pins; the smoke's
      shop visit buys the Extended Forecast by a click on its card and sees the forecast in the feed
- [x] **The free mail forecast** (doc 01 §2.1 "Preview: the map shows … a 'mail forecast' (counts by size class and
      district)", doc 09 §2.9 Payday's "mail forecast for the next shift", doc 12 M4 "Payday … forecast"; design choice
      177), the last two of choice 160's "still to do". As each Prep begins every team hears about how many pieces of
      each kind the coming Delivery brings each district (`MailForecastEvent`, protocol m4.10; the Forecast Desk's
      estimate by kind instead of by street, `MailSpawner.ForecastByKind`; no stream drawn, so `ReplayTests` stand), and
      at a Payday the run goes on from, the next shift's; a joiner hears the last one. The M map's line under its title
      reads it in Prep while no mail is in the hand ("Mail forecast, shift 3: ~52 Letters · ~20 Postcards · ~6 Small
      Packages  ·  District 1 ~30 · District 2 ~26 · District 3 ~22"), the way to the mail's house once some is; the
      Payday card ends "Mail next shift: …". No feed line (the Extended Forecast's streets stay the shop's).
      `MailForecastTests` (every Prep, for everybody, the open districts, the same estimate as the streets'; at Payday
      the next shift's, none after the last), `PaydayPreviewTests` (the card's line; the map's line in Prep, gone in
      Delivery), `CodecTests`; the smoke checks the Payday card has the line whenever a shift follows
- Looked at rendered at 1280×720 (`--smoke --shots`, SMOKE OK): the Payday card with its forecast line fits; the shop's
  Supplies row takes the two services, but the PO Repair's tile wore a "×1000" badge (its HP) and a clipped name —
  services have no count badge now and the tile reads "PO Repair" (`ShopFlowTests`)

Batch 9 (the Large Island's columns past 255; the far-town Motor Boat route; the shop's services; the free mail
forecast): Sim.Tests 731 and Net.Tests 257 green; `tools/smoke.sh` SMOKE OK ×4 (the new `--boat-route` stage on the Large
Island among them), BOT OK on both islands; rendered at 1280×720 SMOKE OK. Next: the docs' playable leftovers are thin —
the Package Cannon of doc 10 (`bp_cannon`, a 2 × 2 weapon) overlaps the always-at-hand mail cannon (choice 51), the Mail
Bat is the hammer (choice 50), truck liveries / mailbox skins / emotes need art; what remains is M5.

### 9a. Playtest bugs of the ec62063 report (`mailgame-harness/results/20261127-161122-ec62063/report.md`, 2026-11-27)

The report played ec62063 (the first of batch 9). Its tests and smoke were green; N17 and N19 passed and stay closed. Its
open items, fixed in its order:

- [x] **N18 / N20: the hotbar's address tags clipped.** The tag was drawn at 13 px and cut at the stack's edge, so a PO
      box's "Box 2" read "Box" and "3 Harrow Street, Unit 10"'s "#3-10" read "#3-1" — unit 1's tag. The tag is now drawn
      whole, at 13 px or smaller down to 8 until it fits the stack (`GridView.MailTagFontSize`). `MailTagTests` pins
      "#3-10" and "Box 2"; the smoke checks "Box 2", "Box 13", "#3-10", "#12-13" and "#58-12" fit a 1×1 stack in the
      hotbar's own font (with the old 13 px they did not).
- [x] **N22: the Lobby's right-hand plates (practice, Cursed Mail, stamps, keys, Look, Kit, seed, rank) stood on the open
      map**, over the Large Island's east district and its dock. While the map is up, a tracker plate that would stand
      on its panel is not drawn (`Hud.HideTrackersUnderMap`; the ones under it stay); closing the map brings them back.
      The world smoke's Lobby map and the boat-route smoke's map check no plate's rectangle meets the map's panel.
- [x] **N21: street names overprinted each other on the Large Island's map** ("Slate Street" through "Mackerel Mews",
      "Larch Lane" under "Slate Street" and "Puffin Place"). Every name was written in the middle of its street's longest
      stretch. `StreetLabels.Place` now places them: the longest streets first, each in the middle of its longest
      stretch if that is clear, else further along it or along another of its stretches, else just beside the street,
      else a size smaller (11, then 10 px); a name still on another chooses again among all the others. The "Opens in
      shift N" labels keep their N19 placement off the street names. `StreetLabelTests` (no two names meet on the Large
      Island's seeds 1–8 or the Small Island's 1–4 at the 1280×720 map size; a clear name stays in the middle); the
      boat-route smoke checks the Large Island's names on its map with the real font, in the Lobby and in Prep.
      Rendered at 1280×720 two more things showed and were fixed: the start district's names moved, so the Lobby's
      "Opens next shift" found no clear place among its offsets and fell back onto "Slate Street" (it has more offsets
      now, further out, and the boat-route smoke checks it off the names); and the amber outline of the incoming
      district was drawn over the names ("Sl te Str t") — the names are drawn after it now.
- [x] **N23: the GENERATING card stood over the open map for 15 s.** Not a stale draw: the real-time client
      (`ClientRuntime.Update`) never said it had the world drawn — only the fixed ticks of the tests and bots did — so
      every real game's Generating ran out its whole 10 s deadline (longer in wall time at the box's frame rate), with
      or without the map. `Update` now sends it, and Prep begins as soon as everybody has the world.
      `GeneratingFlowTests` (the real-time driver reaches Prep in under a second; it fails without the fix); the
      boat-route smoke opens the map in the Lobby, presses G, and checks Generating ended by the Ready (well before its
      deadline) and that no GENERATING card is up over the map in Prep.

### 9b. Batch 9's work looked at rendered at 1280×720 (2026-11-27)

No playable leftover is left in PROGRESS or the docs that is not M5 or one of the set-aside items (the Package Cannon
overlaps the mail cannon, choice 51; the Mail Bat is the hammer, choice 50; liveries, mailbox skins and emotes need art).
The few unchecked sub-lines of the M1–M2 lists are settled or M5: the Raid phase stays inside Delivery (choice 50),
terrain flattening has no terrain to flatten on the flat towns, and interest management / the bandwidth figures are M5's
hardening. So batch 9's new work was looked at rendered instead (`--smoke --shots` SMOKE OK; the boat-route smoke under
xvfb on the Large Island): the Payday card's "Mail next shift: …" line, the shop's Extended Forecast and PO Repair tiles
and the hotbar's tags were clean. One break:

- [x] **The free mail forecast ran off the map's panel** in a Large Island Prep: "Mail forecast, shift 4: ~78 Letters ·
      … · District 3 ~44 ·" with District 4 cut at the panel's end. The line under the map's title is drawn at 15 px,
      smaller down to 11 until it fits (`MapPanel.RouteFontSize`). The boat-route smoke checks that in Prep the map's
      line is the forecast and is drawn whole (it fails at the old fixed 15 px).

With that, the docs' playable leftovers are exhausted pending M5.

Batch 10 (the ec62063 playtest's N18/N20, N22, N21, N23; the rendered look at batch 9): Sim.Tests 731 and Net.Tests
261 green; `tools/smoke.sh` SMOKE OK ×4, BOT OK on both islands; rendered at 1280×720 `--smoke --shots` SMOKE OK and the
Large Island's map in the Lobby and in Prep looked at. Next: M5.

### 9c. Playtest bug of the 785048b report (`mailgame-harness/results/20261127-201002-785048b/report.md`, 2026-11-27)

- [x] **N24: the Extended Forecast listed "Larch Lane" twice on the Large Island**, every street at "~14". Two causes.
      The Large Island cuts a street into pieces between its cross streets, each piece its own street id under the one
      name, and the forecast was by id; and the estimate spread each kind's pieces evenly over the destinations open to
      it, while the draw weighs an Apartment Complex by its units — so equal pieces of houses all read the same ~14.
      `MailSpawner.Forecast` now counts by name (under the name's first id, `WorldMap.FirstStreetNamed`), and the
      estimate weighs each destination as the draw does (the free mail forecast by kind and district too). Seed 1, shift
      4: "~14 Larch Lane · ~14 Larch Lane · ~14 Sorrel Walk · ~14 Mackerel Mews · 12 more streets" is now "~46 Harrow
      Street · ~44 Larch Lane · ~36 Sorrel Walk · ~33 Mackerel Mews". `StreetForecastTests`: each name once under its
      first id, and the forecast is what 12 real Deliveries bring each name (within 25%; the old estimate was a quarter
      of it on the busiest street). The boat-route smoke (Large Island, 1280×720 window) buys the Extended Forecast at the
      counter through the client's cards in shift 4's Prep and checks the feed line: each name once, each count the
      server's, not all alike, the words on the screen. Both fail on 5b33eb0. Design choice 179.

### 9d. Playtest bug of the 5b33eb0 report (`mailgame-harness/results/20261128-001227-5b33eb0/report.md`, 2026-11-28)

- [x] **N25: the Large Island's Payday card ran off both screen edges at 1280×720.** Its last line, "Mail next shift:
      ~78 Letters · … · ~3 Large Packages  ·  District 1 ~41 · … · District 4 ~27", stretched the card (it sizes itself
      to its widest line) to x −152 … 1432. The card writes the forecast on two lines now, "Mail next shift: <kinds>" and
      "By district: <districts>" (`HudText.MailForecastParts`; the Prep map keeps the joined line, which it shrinks),
      and any line of the Payday / Results card is drawn at 18 px, smaller down to 12 until the card stays inside the
      screen's 28 px margins (`Hud.FitCardLine`). `PaydayPreviewTests`: on the Large Island at Payday of shift 3 the
      forecast is the two lines, kinds then all four districts, each line short. The boat-route smoke (1280×720) goes on
      past the boat to shift 4's Payday (the host's G, clock stood and quota off) and checks the two lines and the card
      inside the margins: x 171 … 1110 now; with the old one line it fails at −152 … 1432. Design choice 180.

### 10. M5 — the dedicated server and a performance pass only (doc 12 M5; doc 06 §2, §6, §9; doc 07 §3, §5, §7.2, §8–§10), 2026-11-28

Evan's slice of M5: the dedicated server, bot load tests over it, and a performance pass. Not in it (deliberately):
accessibility, localisation, the gamepad pass, the Free Play toggle and SaveGame, server replay recording, telemetry,
crash-rate gates, Steam relay, host migration, new gameplay, new art, any HUD change (ADR-0018), a leaderboard.

**ADR-0002 §5's trigger (2) "a dedicated server ships" has fired.** This batch deliberately keeps the sim on the main
thread in whole 1/30 s ticks (the dedicated server is one node's `_Process`, like the host's `GameSession`); no
superseding ADR is written here, and none is needed for what this batch builds. The trigger stays open for whoever moves
the sim off the main thread.

- [x] **1. The dedicated server** (design choices 181–186). `godot --headless --path . -- --server [--port=N]
      [--world=island|large | --map=ID] [--seed=N] [--max-players=1..8] [--idle-shutdown=SECONDS] [--quit-after=SECONDS]
      [--crash-dir=PATH] [--quick] [--event=ID] [--playtest-perks=A,B]`: `Boot` hands the process to `DedicatedServerNode`
      before any theme, profile, input action or view is made; the node owns only content, the ENet socket and a
      Godot-free `DedicatedServer` (`src/Server/Dedicated/`) that it drives from `_Process` with a `Stopwatch` (ADR-0002;
      `Engine.MaxFps` 120). No ClientRuntime, no local player. A `[server] status …` line every 10 s (tick mean / p99 /
      max, players and connections, phase and shift, bytes down / up per client in those 10 s), a `[server] phase …` line
      at each phase change, and at the end a `[server] final: …` line (mean / p50 / p99 / max, slow ticks) and a
      `[server] traffic <name>: …` line per player who was there (`ServerRuntime` now counts every client's payload
      bytes each way and its busiest second, by ticks: `TrafficMeter`, `ClientTraffic`).
      - The Lobby with no host player was already built and is now tested on a server without a local client:
        `SimWorld.UpdateHost` gives the host role to the longest present and hands it on; only the host starts.
        `SimSettings.MaxPlayers` (`--max-players`) turns the next one away as `ServerFull`.
      - **Idle shutdown** (doc 06 §6): `IdleShutdown` counts the transport's connections; with none, the process exits 0
        after `--idle-shutdown` seconds (default 60; from boot when nobody has come; 0 = never); a connection during the
        countdown calls it off. It and `emptyServerGraceSeconds` (an emptied run back to the Lobby) are independent: the
        run's return does not touch the countdown (tested). SIGTERM / SIGINT (`PosixSignalRegistration`, the callback
        only sets a flag) stop it at the next frame with the final lines, exit 0.
      - **Crash dump** (doc 07 §7.2, not the Free Play SaveGame): a `RunSnapshot` (settings, seed, world, tick, phase,
        shift, wallet, quota, per player name / carried summary / position / HP) taken at boot and again at each Payday;
        a throw in the tick or the transport (caught explicitly around `Frame` and the flush: Godot swallows what
        `_Process` throws) or an unhandled exception writes `<crash-dir>/crash-<UTC>.json` (that snapshot, one of the
        moment if the world can still be read, the exception, the last 50 log lines, content hash, protocol version and
        hash, the options), logs its path and exits 70. No load path. `--debug-crash-after=SECONDS` makes the tick throw,
        for the smoke.
      - **Export**: `export_presets.cfg` has a "Linux Dedicated Server" preset (dedicated-server export, .NET, the content
        JSON packed); `tools/export-server.sh` exports it to `build-server/` (git-ignored) or, without the templates,
        names the two missing files and the URL and exits 3. On the box the templates were downloaded once (1.2 GB; only
        `linux_release.x86_64` / `linux_debug.x86_64` kept) and the export works in ~25 s; the exported server passes
        `tools/dedicated-smoke.sh --server-binary=build-server/PerformativeMailServer.x86_64`. CI: a `dedicated-export`
        job (templates cached like the Godot binary) runs `tools/ci.sh export` (export + that smoke).
      - Clients join by direct IP (`--join=ADDRESS[:PORT]`, as before). **Steam relay is deferred**: the net stack has no
        Steam code and none was added (doc 06 §2's GodotSteam path stays open).
      - Tests: `DedicatedServerTests` (10: no player of its own, join and leave, the countdown from boot / from the last
        leave / called off by a joiner / 0 = never, the run's return to the Lobby not touching it and a sane Lobby for the
        next joiner, the host handed on and starting the run, `--max-players` refusal, the crash dump's file and contents
        and the fail-fast, the Payday snapshot, the command line). `tools/dedicated-smoke.sh` (called by `tools/smoke.sh`,
        about 80 s): the quick run with a bot that delivers and leaves and the idle shutdown's exit 0; the whole Lobby
        (Generating, Prep, Delivery, started by the bot as the Lobby's host); the crash leg's dump and exit 70.

- [x] **2. The bot load test on the dedicated server** (design choices 187–192). `tools/loadtest.sh [players=8]
      [seconds=900] [seed] [--world=large] [--shift=5] [--conditioner=RTT:LOSS] [--factory=TILES[:ITEMS]]`, `--short`
      (CI: 8 bots, 120 s, Large Island, shift 5, the 1500-tile factory) and `--long` (the same for 900 s at 100 ms /
      2 %): one `--server --quick` and N `--bot --join` processes over real ENet sockets; `soak.sh` is kept as it was.
      `tools/loadtest-report.py` prints every figure next to its target and writes
      `loadtest-results/<UTC>/report.md` (git-ignored): per client desyncs, bad packets, belt resyncs asked,
      prediction rms / max, snapshots, stacks; the server's tick mean / p50 / p99 / max (the build named), slow ticks,
      stalls, RSS at start / end / peak (`/proc/<pid>/status` every 5 s), and per client down (mean after the join,
      busiest second after it, the join state) and up. A tick-only miss on a busy machine, or any miss in a run the VM
      froze in, is run once more. `tools/ci.sh loadtest` (not a default stage) and a nightly / manual `loadtest` job
      in ci.yml run `--short`.
      - **The conditioner on the real path**: `--net-latency=MS --net-jitter=MS --net-loss=PCT` on `--server` and
        `--join`, a wrapper of the transport seam (`NetConditionerTests`: latency on every channel, loss on the
        unreliable one only, no reordering, the hang-up after the reason, the client's end, and a 60 s game of 3 bots
        through it at 100 ms / 2 % with no desync).
      - **The shift-5 factory**: `--playtest-factory=TILES[:ITEMS]` (design choice 188; `FactoryTests`) and
        `--playtest-raiders=N` (choice 191). Reached: **1504 belt tiles in 102 rings, 4997 letters, 39–48 raiders at
        once** on Large Island seed 1 (doc 07 §8: 400 tiles, 5000 items, 40 enemies; more tiles than asked because a
        ring's loop seam keeps the letters in one lane).
      - **Found and fixed**: a guest joining a run under way counted two container desyncs (choice 192).
      - **Numbers on the box** (all Debug builds; the box has 8 CPUs, shared, load 3–14 during the runs):
        - short, 8 bots, 120 s, Large Island shift 5, factory, no conditioner: tick mean 0.71 ms, p50 0.54, p99 4.36,
          max 45.9 ms; RSS 180 → 263 MB; 0 container desyncs, 0 bad packets; 102 belt resyncs a client (one a ring,
          within doc 12 M2's 1 per segment per minute); per client down 45.7 kbps after the join (busiest second 47
          kbps, 426 kbps for three clients when their 102 resyncs came), join state ~200 KB, up 5.3 kbps.
        - long, 8 bots, 900 s, the same at 100 ms / 2 % (`--long`; attempt 1 had 14 s of VM freeze, attempt 2 ran
          on a machine at load 10): tick mean 1.46 ms, p50 1.42, p99 6.46, max 111 ms (attempt 1: 1.92 / 7.70 and a
          9.3 s "tick" that was a freeze); RSS 180 → 269 MB, peak 273 MB; 0 container desyncs, 0 bad packets on all 8
          clients over 27 500 ticks; 102 belt resyncs a client (≤ 1530 allowed); prediction rms 0.0 cm, max 2 cm;
          down **49.5 kbps** mean after the join, **busiest second 1224 kbps**; up 7.1 kbps; 13–37 stacks delivered.
        - Met: server tick mean and p99 ≤ 8 ms (Debug, on a busy box), memory ≤ 512 MB, zero desyncs and bad packets,
          up ≤ 8 kbps, join state ≤ 2 MB, belt resync rate. **Missed: per-client down** — steady ~50 kbps against
          40, and a burst every time a QuickStart run starts again (the factory's 1500 placements and 102 whole rings
          sent to everybody at once). Both are the game's; story 3 looks at them.

- [x] **3. The performance pass** (design choices 193–197). Measured first, then fixed what the numbers named.
      - **a) The server benchmark** `tools/bench.sh` (`tools/Bench`, Release; choice 193): the shift-5 finale on Large
        Island seed 1, 8 DeliveryBot clients in lockstep, the 1504-tile factory of 4997 letters, 40 raiders kept up (48
        at once with the raid's own), 8400 ticks after 300 of warm-up; per-phase cost and allocations, the snapshot's
        build / encode / send, bytes sent by kind, collections, pauses, memory. `--alloc-types` samples what the server's
        thread allocates by type.
      - **BEFORE (Release, box load 3–8)**: tick mean **0.573 ms**, p50 0.520, p99 **1.561**, max 35.0; combat 0.437
        ms of it (76 %), automation 0.097; allocated **29 357 B a tick** (23 851 in the sim step: automation 19 582,
        inputs 2 025, combat 1 704), gen0 72 / gen1 5 / gen2 0, pauses 270 ms; 73 kbps down a client (lockstep, all of it).
      - **b) Fixes** (choice 197; each with the tests, the belt fuzz, the replay and the M0 / M3 acceptance tests green
        and the same world at the end of the bench: 1477 constructs, 4997 letters at most, 103 segments, 152 compiles):
        - a raider's nearest construct of a class: **combat 0.437 → 0.087 ms a tick**, the whole tick mean 0.573 →
          0.248 ms, p99 1.56 → 1.26 ms;
        - the belts' and pipes' layout signature without a string: −2 KB a tick (automation 19.6 → 17.6 KB);
        - the snapshot baselines' dictionaries pooled: snapshot build 1 486 → 83 B a tick;
        - **belt interest** (doc 06 §4.1, choice 196): down a client in the bench 70.6 → 56.2 kbps (hand-offs 15.4 → 5.4,
          checksums 4.4 → 1.6, whole states 3.9 → 2.6); on the real path (`--short`, Debug) 45.7 → 28.5 kbps mean
          after the join, busiest second 426 → 41 kbps, resyncs 102 → 38 a client.
      - **AFTER (Release, box load 6–7)**: tick mean **0.254 ms**, p50 0.187, p99 **1.292**, max 36.3; allocated **24 545
        B a tick** (20 985 in the sim step), gen0 65 / gen1 2 / gen2 0, pauses 224 ms; managed peak 107 MB.
      - **What still allocates in the tick** (ADR-0006 wants 0 in the sim step; reported, not stopped on): the belt
        compile after every belt a raider breaks rebuilds every segment and its item list (~17.6 KB a tick averaged,
        152 compiles in 8700 ticks); inputs 2.0 KB (the input queue); combat 0.8 KB; events are classes (SimEvent),
        so every event is an object (~1 KB a tick out), and each send is a new `byte[]` (1.2 KB a tick: the transport
        seam takes arrays and ENet copies them into its own packet).
      - **The load test after the fixes** (`--short` with 40 raiders kept up, Debug): tick mean 1.20 ms, p99 5.36 ms;
        RSS peak 261 MB; 0 desyncs; down **42.4 kbps** mean after the join (48 raiders at once, against doc 06's 40
        kbps for 40), busiest second 72.7 kbps (≤ 80), join state 118 KB, up 5.0 kbps. What is left of the downstream
        is the snapshot (48 raiders at 10 Hz and 8 carriers at 20 Hz: 31 kbps in the bench) and the test bot's Intake
        loop, fixed afterwards (choice 198: in the bench every client then gets 43.5–45 kbps with 48 raiders, Intake
        states 24.8 → 1.7 kbps).
      - **c) The client perf capture** (choice 195): `--perf-capture=DIR` with `--bot` (below), `tools/perf-compare.sh
        a/perf.json b/perf.json`. Tested on the box under xvfb / llvmpipe (`--low`, 1280×720): it runs and writes both
        files; its frame times (~450 ms in the finale) are a software renderer's and say nothing of a GPU.
      - **d) Belt far rendering** (choice 194): beyond 60 m (a 56–64 m band) a segment's letters are hidden and its tiles
        drawn with a scrolling busy-belt shader; the client's belt sim and its checksums are untouched. On llvmpipe the
        capture showed the letters drawn down 50–100 % a view (the finale 1 798 → 694) and frame times a few percent
        better or worse (the box's CPU rasterises ~5.6 M primitives a frame; a relative guide only). No other LOD or
        visibility range was added: the box cannot show what a GPU's frame would gain, and doc 07 §5's house and prop
        LODs would change the look far off (left for Evan's capture to call for). `BeltLodTests`; the smoke looks at
        its belt line from 100 m up (far: letters hidden, busy surface on) and from the eyes again (near).
      - **e) Unproven without a GPU**: doc 07 §8's ≤ 16.6 ms client frame in a shift-5 raid and doc 12 M5's p99 ≤ 20 ms
        in a shift-5 finale with a 400-tile factory. Evan runs (on omarchy):
        `godot --path . -- --perf-capture=/tmp/perf --bot --quick --solo --world=large --seed=1 --shift=5 --raid --no-quota --playtest-factory=1500:5000 --playtest-raiders=40`
        and once more with `--no-belt-lod` into another folder, then `tools/perf-compare.sh` the two `perf.json`.

#### M5 (dedicated server and performance only) — where it stands

- **Done**: the dedicated server (`--server`, its CLI, idle shutdown, signals, the crash dump, the Linux dedicated
  export and its CI job), the bot load test over it (`tools/loadtest.sh --short / --long`, the conditioner on the real
  path, the factory and raid presets, the report, a nightly CI job), and the performance pass (the Release benchmark,
  four server fixes, belt interest, the client perf capture, the belts' far rendering). No story was stopped and no
  ADR amendment was needed: the sim stays on the main thread in whole ticks (ADR-0002's trigger recorded above), the
  conditioner sits behind the transport seam (ADR-0011), the profiling hooks read no clock in the Sim and allocate
  nothing (ADR-0006), and the HUD is as it was (ADR-0018).
- **Deliberately not done** (out of this slice): accessibility, localisation / string tables, the gamepad pass, the Free
  Play toggle and SaveGame, server replay recording, telemetry, crash-rate gates, Steam relay, host migration, new
  gameplay, new art, any HUD change, a leaderboard.
- **The numbers** (box: 8 shared CPUs, no GPU): server tick in the Release benchmark mean 0.573 → 0.254 ms, p99 1.56 →
  1.29 ms (doc 07 §8: ≤ 8 ms); the 15-minute load test at 100 ms / 2 % (Debug, before the fixes) tick mean 1.46 ms, p99
  6.46 ms, RSS ≤ 273 MB (≤ 512), zero desyncs and bad packets on 8 clients; per-client downstream after the fixes 28.5
  kbps with the raid as it comes, 42.4 kbps with 48 raiders kept up (doc 06: ≤ 40 for 40 raiders) — the one target
  still (narrowly) missed in the short run with 48 raiders.
- **The 15-minute load test after every fix** (`--long`: 8 bots, Large Island shift 5, 1504-tile factory, 40 raiders kept
  up (48 at once), 100 ms / 2 % on every bot; Debug build, the box at load 7–13): server tick mean **1.13 ms**, p50 0.90,
  p99 **5.62 ms**, max 173 ms; RSS 183 → 271 MB (peak 271); **0 container desyncs, 0 bad packets** on all 8 clients over
  ~27 000 ticks; belt resyncs ≤ 50 a client (≤ 1530 allowed); per client down **39.3–40.2 kbps** mean after the join (≤
  40: met), join state ≤ 121 KB, up 7.1 kbps; all 8 BOT OK. Still missed: the **busiest second, ~860 kbps on every
  client at the same moments**; it fits the QuickStart run starting again after shift 5's Results, when the factory
  preset puts its 1504 belts and rings up in one tick (~107 KB to each client, the size of a join state) — the preset's
  doing, not play's, but not proven here (the meter does not say when its busiest second was).
- **The one thing for Evan to check on his machine**: the client perf capture (section 3e's command, with and without
  `--no-belt-lod`, then `tools/perf-compare.sh`), against doc 07 §8's 16.6 ms and doc 12 M5's p99 ≤ 20 ms. Nothing here
  claims a frame-time target was met.

#### M5 leftovers (found or left in this slice)

- **Raider interest** (doc 06 §4.1: raiders outside 150 m not replicated) would take most of the remaining downstream,
  but the HUD's "Raid · N raiders left" and the map's raider marks are counted from the client's list: it needs a count
  in the global block first, a design decision (it changes what a far player knows).
- **The belt loop quirks** (choice 188): a loop's head is a corner, which `EntryLane` takes for a side feed, so a loop's
  mail all ends in one lane; and its seam passes a letter only every half second. Left alone (no behaviour change here).
- **A loop's checksum is order-dependent**, so a client a tick off at a wrap asks for one resync per loop (about once per
  ring per client at the start); within doc 12 M2's rate.
- **The belt compile rebuilds every segment** when one belt changes (a raider breaks one): ~120–240 KB a compile, the
  biggest allocation left in the tick; an incremental compile is the fix.
- **Other per-tick allocations** (ADR-0006): SimEvent classes, a `byte[]` per send, the input queue; see section 3.
- **The Intake's whole state on every opening**: a client that opens it again gets it whole, however little changed;
  with a big backlog that is many KB an opening (the test bot's loop of choice 198 made it 230 kbps). A delta against
  what the client last held would do; not built here.
- **House and prop LODs** (doc 07 §5's 3 LODs), visibility ranges: not added without a GPU capture to call for them;
  the box's capture shows ~5.6 M primitives a frame on the Large Island at `--low`.
- **Steam relay**: no Steam code in the stack.

### 11. Bug fix pass and code cut (Evan, 2026-12-04: "do a bug fix pass on the repo, ensure everything works with 50% less code")

Part A fixes the known bugs (each with a test that fails without it); part B cuts the production code (src/**/*.cs,
48,242 tokei code lines at 58092c2) toward half with no behaviour change. Out of it: everything of section 10's "not
done" list, raider interest (a design decision for Evan), house / prop LODs, any HUD change (ADR-0018).

#### A. Bug fixes

- [x] **N26, the per-client download** (design choices 199, 200). The snapshot was already delta-coded against the
      client's acked baseline (choice 146); what was left was ids: a player's `u32` id is now its seat in a byte, an
      enemy's `u16` id the step from the one before it in the list in a byte (escapes for anything else; protocol
      `m5.1`, the hash bumped, both ends changed together). The receiver's own movement state still goes as exact
      floats, so prediction and reconciliation are unchanged. The one-second spike was belt states: walking into the
      factory brought up to ~10.5 KB of whole rings into one second (a temporary per-second, per-kind log on the
      server showed it: `BeltStateEvent=10575` of a 16.8 KB second); now at most 64 letters of segments come into a
      client's interest a look (every 0.5 s), the nearest first, and a segment not yet sent stays out of interest
      (none of its events go) until a look sends it. A compile now lets into interest only the segments it changed
      (whose whole state is among its events), not every segment the carrier has walked near since the last look.
      - bench (Release, 8 clients, factory, 40 raiders), bytes a client: snapshot **3928 → 2980 B/s** (31.4 → 23.8
        kbps), in all **5590 → 4642 B/s** (44.7 → 37.1 kbps); every other kind unchanged (BeltItemMoved 671, BeltState
        322, ContainerState 226, BeltChecksum 199 B/s).
      - `loadtest --short` (Debug, box): worst client's mean down **40.5–41.7 → 32.5–35.9 kbps** (≤ 40), busiest second
        **94.7–159 → 66–70 kbps** (≤ 80) over five runs with these two fixes (final numbers below). Left of the busiest second: the Intake's whole
        state on an opening (~2.6 KB) and a compile's changed segments after a raider breaks a belt.
      - Tests: `CodecTests.ASnapshotDeltaCodedAgainstAnAckedOne_CarriesOnlyWhatChanged` (the sizes, and the escapes),
        `BeltInterestTests.ManyRingsComingNearAtOnce_GoWholeOverSeveralLooks_EachBeforeAnyOfItsEvents` (fails without
        the budget).

- [x] **The turret flake** (`--debug-world --shots`, ~1 run in 3: "Turret range: no tracer at a raider in view";
      design choice 202). The game's: the client stamps a turret shot with its own clock when the event comes and
      draws the flash and tracer while the shot is under 3 ticks old, but a frame on a slow machine runs several client
      ticks, so by the time the view looked the shot had aged out and was never drawn (on llvmpipe under load the frames
      are 0.1–0.5 s). A shot's flash and tracer are now drawn for its tenth of a second and at least on the first frame
      after it came. Proved by 5 consecutive green `--debug-world --shots` runs under xvfb (SHOTS OK ×5).
- [x] **The belt loop bugs** (design choice 201), each with a test that fails without its fix (`BeltTests`): a loop's
      seam keeps a letter's lane (`EntryLane` took the loop's corner head for a side feed:
      `RoundALoop_EveryLetterKeepsItsLane`); the seam passes letters as close as they ride (it wanted a letter's length
      clear past the head, so a full ring passed one every 0.5 s: `ALoopsSeam_PassesLettersAsCloseAsTheyRide`, 14
      letters on an 8 m ring now wrap 3.5 a second, before 2); a loop's checksum reads each lane from its lowest mail id,
      so where the seam is does not count (`ALoopsChecksum_IsTheSame_WhereverItsSeamIs`; a client a tick off at a wrap
      asked for one resync a ring). The load test's factory still fills one lane of each ring (95 letters a 28-tile
      ring), so it measures the same factory.

- [x] **The rejoin race** (playtest 58092c2, design choice 203): a client killed and started again within seconds was
      refused as `RunInProgress` until the server noticed its dead connection (up to ENet's timeout). Where a join
      would be refused, a connection of the same account that has said nothing for a second (a live client sends its
      inputs every tick) is let go and the seat goes to the new one as a reconnect; a twin of a live account and a
      stranger are still turned away (`AwayFlowTests.TheSeatIsOnlyForItsAccount…` unchanged).
      `AwayFlowTests.AQuickRelaunch_BeforeTheOldConnectionIsSeenToDrop_IsLetBackIn` (fails without it).
- [x] **A ring's wraps on the wire** (design choice 204, found by the load test after the seam fix: the ring's letters now
      go round twice as fast, and every wrap was a `BeltItemMovedEvent` to every client in interest, the worst client
      back up to 39 kbps). A ring nothing else feeds is wrapped by the client's belt step as by the server's, and no
      event goes for it (protocol `m5.2`); with the checksum indifferent to the seam the two ends never disagree for it.
      `BeltInterestTests.ARing_IsWrappedOnBothEnds_WithNoEventForIt_AndNoResync`.
- **N26 after all of part A** (bench, Release, 8 clients, the factory and 40 raiders; bytes a client a second):
  | kind | 58092c2 | after |
  |---|---|---|
  | snapshot | 3928 | 2966 |
  | BeltItemMovedEvent | 671 | 0 (below the list's 14th) |
  | BeltStateEvent | 322 | 316 |
  | ContainerStateEvent | 226 | 227 |
  | BeltChecksumEvent | 199 | 198 |
  | in all | 5590 (44.7 kbps) | 3949 (31.6 kbps) |

  `tools/loadtest.sh --short` (Debug, box), two runs: **LOADTEST OK** both; worst client's mean down **26.2 / 27.1
  kbps** (58092c2: 40.5 / 41.7), busiest second **68.9 / 59.0 kbps** (94.7 / 135.3), belt resyncs asked **0** (39),
  0 desyncs, server tick p99 4.1 / 4.6 ms.

**Bug fix pass, done** (part A): N26 (snapshot ids, belt interest spread, ring wraps), the turret flake (a game bug: a
slow frame never drew the tracer), the three belt loop bugs, and the rejoin race; each with a test that fails without
it (the turret with 5 green shots runs). No other open bug in this file is a bug rather than a design question (raider
interest, house / prop LODs, the factory preset's restart burst in `--long`: left). Tests 741 + 295 → 744 + 298.

#### B. The code cut

**Code cut plan** (measured after part A at c8a7691: 48,355 tokei code lines in src/**/*.cs; Sim 19,643, Server 1,504,
Client 17,843, App 9,365; the target is 24,121). Fable was asked once, read-only, for a ranked map (its answer: fifteen
concrete cuts worth ~3,300–4,000 lines, "perhaps 6,000–8,000" pushing the same patterns everywhere, and **50 % not
reachable without changing behaviour or the rules of this batch**: the Sim and Client are mostly bespoke rules,
hand-placed meshes that are the look, and player-facing strings with no second copy; only the codecs and the harness
have a mirror structure that halves). A dead-symbol sweep agrees the code is lean: ~20 members referenced nowhere.
Ranked by lines saved and risk (each its own commits, ci green on each):

| # | Cut | Est. lines | Risk |
|---|---|---|---|
| 1 | Dead members (the sweep) | ~60 | low |
| 2 | One symmetric codec (`EventCodec`, `Messages`, `ContainerCodec`, `GlobalCodec`): each type's fields stated once for write and read; the bytes unchanged | 500–600 | low |
| 3 | The harness: one base for `SmokeDriver` / `DebugWorldDriver` / `BoatRouteSmoke` (check, fail, shot, finish, watchdog), and step helpers for the smoke partials' wait / check / next-step plumbing; every check kept | 1,100–1,400 | medium |
| 4 | `ContentDb`: one list loader and one id table instead of nineteen loader blocks and fifteen accessor triples; every error text kept | 220–260 | low |
| 5 | `HudText`: refusal tables with a shared default, card builders deduplicated; every string the same (HudTextTests pin them) | 200–250 | low |
| 6 | `ClientWorld` / `SimWorld` rules the client re-implements (perk caps, team stats, run events, shop prices): one Godot-free copy in Sim | 250–300 | medium |
| 7 | Presentation: material palettes and the mesh helpers repeated in each view moved into `MeshKit` (same parameters, same look) | 180–220 | low |
| 8 | UI panels' plates / labels; Hud tracker rows and probes; ClientRuntime's request builder; Boot's flag parsing; forecast duplication; the belt / pipe layout signature | 400–600 | low–med |

Expected total about 3,000–4,000 lines (to ~44,500, −7 to −8 %); the target of 24,121 is out of reach under the batch's
rules. What was landed and why it stopped there: "Bug fix pass and code cut — where it stands" below.

| Step | Commit | src LOC | Tests (Sim / Net) |
|---|---|---|---|
| baseline | 58092c2 | 48,242 | 741 / 295 |
| after part A | c8a7691 | 48,355 | 744 / 298 |
| 1 dead members | 92a34ff | 48,335 | 744 / 298 |
| 2 one symmetric codec (`NetIo`); `WireGoldenTests` pins every event and message byte for byte | 7c33e29 | 47,924 | 744 / 300 |
| 3 methods that were one returning `switch` statement are switch expressions (10) | c904605 | 47,894 | 744 / 300 |
| 4 the belt smoke leg's six build-at-a-tile blocks, six ring searches and five letters each one helper (`PlaceAt`, `FindNear`, `BeltLetter`); every check kept | 0487565 | 47,772 | 744 / 300 |
| 5 `ContentDb`: eight definition lists read by one `LoadAll` (files → parse → unique id → kept); every error text the same | 2183756 | 47,744 | 744 / 300 |
| 6 Sim pairs: the Tank's step is the priority melee step that pushes (`StepPriorityMelee(pushes)`); `MailSpawner`'s three pricings of a piece are one `Priced` (the same arithmetic: × 1.0 is exact) | 56b72ad | 47,713 | 744 / 300 |

#### Bug fix pass and code cut — where it stands (stopped short of the target, 2026-12-05)

- **Bugs fixed** (part A, each with a test that fails without it; the turret with 5 green shots runs):
  - **N26**, per-client download: snapshot ids in a byte (choice 199), whole belt states into interest at most 64
    letters a look, nearest first (choice 200), a ring's wraps simulated on both ends with no event (choice 204).
    Bench (Release) bytes a client: snapshot 3928 → 2966 B/s, BeltItemMoved 671 → 0, in all **44.7 → 31.6 kbps**.
    `loadtest --short` (Debug): worst mean down **40.5 / 41.7 → 26.2 / 27.1 kbps** (and 28.2 at the end of part B),
    busiest second **94.7 / 135.3 → 68.9 / 59.0 kbps** (58.4 at the end), belt resyncs 39 → 0, LOADTEST OK three times.
  - **The turret flake**: the game's, a slow frame never drew the tracer (choice 202).
  - **The belt loop**: lanes kept round a loop's seam, letters through it as close as they ride, a checksum
    indifferent to the seam (choice 201).
  - **The rejoin race**: a silent same-account connection gives its seat up to a quick relaunch (choice 203).
- **LOC** (tokei code lines, src/**/*.cs): **48,242 → 47,713 (−529, −1.1 %)**; part A added 113 (the fixes), part B
  cut 642. By folder: Sim 19,573 → 19,167, Server 1,461 → 1,504 (the rejoin race, belt interest), Client 17,843 →
  17,799, App 9,365 → 9,243. **The target (24,121) was not reached and is not reachable under this batch's rules.**
- **Tests**: Sim 741 → 744, Net 295 → 300 (all added: `BeltTests` +3, `BeltInterestTests` +2, `AwayFlowTests` +1,
  `WireGoldenTests` +2); none merged or removed, so no assertion moved (no consolidation map needed). Tests 28,376
  → 28,803 code lines (only the new tests; no production code moved there). ci (content, test, smoke) green on every
  commit; `--debug-world --shots` SHOTS OK at the end (pictures against part A's: ≤ 1.5 % of pixels differ, moving mail
  and raiders); `loadtest --short` LOADTEST OK at the end.
- **Why the cut stopped at 1 %** (measured, not guessed): a normalised clone scan of every 6-line window finds only
  ~1,160 of 48,000 lines repeated anywhere; a dead-symbol sweep found ~20 members referenced nowhere (removed); Fable's
  read-only map put fifteen concrete cuts at 3,300–4,000 lines and its own ceiling at 12–16 % ("50 % is not reachable
  under the stated constraints"), and its biggest items turned out smaller on contact: the smoke's step plumbing is
  ~80 step changes, not hundreds (the 8,500 harness lines are bespoke checks, each asserting something); the
  presentation's material lines are one a material; the client's rule copies work on other types and already share
  `ShopRules`; `ContentDb`'s blocks save a few lines each once their parse is a lambda. What would make the number
  move, and why it was not done:
  - **Allman → K&R braces** would "cut" ~5,300 lines (10,691 lines are a lone brace): formatting, not code — gaming.
  - **Dropping smoke legs or checks**: the coverage rule; the harness must run inside Godot, so it cannot move to tests.
  - **One-line event classes, shader text in .gdshader files, attribute-bound JSON for the defs**: line packing or
    moving code into data, both excluded.
  - **Merging Sim / Server / Client, or the transport seam**: Accepted ADRs (0001, 0011); no cut here needed that,
    so **no ADR amendment was proposed**.
  - Left as candidates (each under ~80 lines, some with risk): the two island generators' shared lot and frontage code
    (the map hash is on the wire: needs golden hashes first), a base class for the three harness nodes (~25 lines),
    the belt / pipe layout signature, `Boot`'s flag parsing.
- **For Evan to check on his machine**: a GPU frame-time capture (section 10's command, with and without
  `--no-belt-lod`, then `tools/perf-compare.sh`): presentation code changed only in the turret's flash (choice 202) and
  `CharacterModel.Enemy`'s form, but nothing here measured a GPU frame. And a quick relaunch after a kill should now
  be let back in within a second or two (choice 203).

### 12. Gemini 4 Neon pass (2026-12-05, branch `gemini-neon/pass` from `c3ace71`)

One bug-fix and simplification pass over `/workspace/repos/mailgame-neon`, keeping the wire format (`WireGoldenTests`),
determinism (replay and 32 golden map hashes), look, and every harness CLI flag and output unchanged.

#### Bug fixes (each verified with a test that fails without the fix)

- [x] **N27, flaky Balloon smoke failure** (`ce691ea`): `SlingshotFiredEvent` travels reliably at 30 Hz while enemy HP
      rides 10 Hz snapshots (one every 3 ticks). At `FixedTicksPerFrame = 3`, in 2 of the 6 `(Tick % 3, SnapshotCount % 2)`
      phases (including the 973-tick phase seen in CI and QA's `smoke-all.log`) the first post-hit enemy snapshot was
      still in flight on the frame `SmokeDriver.Sling` asserted `seen.Hp < 255`. Added `ClientWorld.EnemiesTick`
      (stamped in `ClientRuntime.ApplyEnemies`) and `SlingStep.WaitingSnapshot` so `SmokeDriver.Sling` waits strictly
      for `EnemiesTick >= hitTick` before asserting `Hp < 255` once (no retry on `Hp`, no snapshot bandwidth increase).
      - Test: `SlingshotFlowTests.ASlingShotAtABalloon_AcrossEverySnapshotPhase_ShowsHurtOnTheFirstPostHitEnemySnapshot`
        (fails pre-fix on phases where the hit-frame snapshot is stale).
- [x] **Flaky 8-client CI timing test** (`faebe59`): `AcceptanceTests.EightClientsForTenMinutes_NoContainerDesync_TicksUnderTwoMilliseconds`
      now calibrates host CPU speed with a short deterministic loop (clamped `1.0x–4.0x`) and evaluates `p50`, `mean`,
      `p95`, and `p99` via `EvaluateTickBudget` with hard ceilings (`p50 <= 4 ms`, `mean/p95 <= 8 ms`, `p99 <= 20 ms`),
      keeping all container desync, version, snapshot, delivery, and prediction assertions strict.
      - Test: `AcceptanceTests.TickBudget_ToleratesBusyRunnerTailJitter_WhileCatchingOrderOfMagnitudeRegressions`
        (fails against the old fixed `p99 <= 2.0 ms` predicate).
- [x] **Factory first-interest ~455 kbps one-second spike** (`cb8c7bb`): when a 1500:5000 factory was raised in
      Generating (or rebuilt on run restart) while clients were past the 5 s join window (`TrafficMeter.JoinTicks`),
      `ServerRuntime` sent all 1,504 `ConstructPlacedEvent`s (~25.6 KB) and every near ring's `BeltStateEvent` (~31 KB)
      in one tick. Added a per-client post-join construct pacing budget (45-construct burst so debug worlds and normal
      edits have zero delay; 6 constructs/tick = ~24.5 kbps sustained) with O(1) damage/remove coalescing and causal
      flushing on configure/push, tracked `ConstructField.Clears` so run restarts clear `BeltInterest` before new rings
      compile, held belt interest entry until pending constructs drain so fresh `BeltStateEvent`s stream nearest-first
      at 64 items per 0.5 s, and budgeted post-join `BeltLook.Compiled` entries the same way. Wire format and `SimWorld`
      determinism are unchanged.
      - Tests: `BeltInterestTests.FactoryBuiltAfterJoin_StaysWithinBandwidthBudget_AndSyncsWithoutResyncs` (failed at
        ~454 kbps pre-fix; passes `<= 80 kbps` across Run 1 and Run 2 restart with 0 desyncs and 0 belt resyncs),
        `BeltInterestTests.PendingConstructDamagedOrRemoved_BeforeItDrains_ReachesClientWithFinalState`.
- [x] **Lobby map switch server crash** (`fec4b33`): joining a Lobby on `test_street` (`64×48 = 3,072` tiles), switching
      the world to `small_island` or `large_island`, and building a belt past tile 3,072 crashed `ServerRuntime` with
      `IndexOutOfRangeException` because `Client.BeltInterest` was never resized and compile/clear counters were never
      reset on map change. Tracked active `WorldMap` in `ServerRuntime`, resized `BeltInterest` defensively,
      bounds-checked `BeltEventFor`, and cleared `_beltResyncAsked` in `ClientRuntime.ReplaceWorld`.
      - Test: `BeltInterestTests.SwitchingToALargerMapInLobby_ResizesBeltInterest_AndSyncsBeltsWithoutCrashing`
        (crashed with `IndexOutOfRangeException` pre-fix).
- [x] **Sim Dictionary-order determinism (ADR-0006 rule 3)** (`0aa846f`): `GridContainer.Entries` exposes
      `Dictionary.Values`, whose order changes after removals reuse internal free-list slots — two chests with identical
      entries and `ComputeHash()` picked different mail in `SimWorld.Inserters.TakeFromContainer`. Made
      `TakeFromContainer`, `SimWorld.Drivers.UnloadOne`, `SimWorld.Pumps.TakeOne` / `Vehicles.RefuelOp` select by lowest
      `EntryId`; routed `RemovePlayer` / `Build.Spill` / `Vehicles.RemoveVehicle` through `ReturnMailToIntake`
      (`SortedEntries`); iterated `_players` in `SimWorld.Turrets.CheckOperators` (and released turrets on
      `RemovePlayer`); and kept `PipeNetwork.Outlets` / `Inlets` in build-order lists.
      - Test: `InserterTests.FromAChest_PicksByLowestEntryId_NotDictionarySlotOrder` (failed pre-fix: expected `980002`,
        actual `980003`).

#### Simplification and LOC

- **Removed / deduplicated** (no line-packing, no brace reformatting, no HUD/Presentation churn):
  - `1de8182`: pinned 32 golden `MapHash` values (Small Island and Large Island seeds 1–16 in `WorldGeneratorTests` and
    `LargeIslandTests`) and deduplicated the shared town-building helpers between `WorldGenerator` and
    `LargeIslandGenerator` (−161 code lines).
  - `ff80bbe`: removed 4 dead symbols (`HudText.Crew`, `MapPanel.DistrictLabels`, `NetIo.Reader`, `ApartmentBuilder.Tile`)
    and deduplicated `ConstructSignature` (`BeltNetwork`/`PipeNetwork`), `InventoryOps.TryFindSpot`,
    `ContentDb.ReadModifiers` (perks/stamps/run events), `StartConstructWindup` (`SimWorld.Combat`/`Push`),
    `SimWorld.Playtest.FindItem`, and `InteractionController.Step` press dispatch (−92 code lines).
  - `64ea99a`: replaced manual prefix-length `Substring` arithmetic in `Boot.cs` with `Opt`/`IntOpt`/`DoubleOpt`,
    shared `Harness.SaveFrame`/`Finish` across `SmokeDriver`, `DebugWorldDriver`, `BoatRouteSmoke`, and `LookDev`,
    removed write-only `SmokeDriver._runEventsSeen`, and shared `BuildOnOutfeed` in `SmokeDriver.Belts` (−8 code lines).
- **LOC** (`tokei $(git ls-files 'src/*.cs')`): **47,713 → 47,624 (−89, −0.2 %)** net (bug fixes added +172 to 47,885;
  simplification cut −261). By folder: Sim 19,167 → 18,991, Server 1,504 → 1,644, Client 17,799 → 17,747, App 9,243 →
  9,242.
- **Tests**: Sim **744 → 747** (+3), Net **300 → 305** (+5).

#### Verification numbers

- **`tools/bench.sh`** (Release, 8 bots, Large Island #1, shift 5, 1500:5000 factory, 40 raiders, 8,400 ticks):
  tick **mean 0.221 ms, p50 0.171 ms, p99 1.172 ms**; download **3,901 B/s (31.2 kbps)** per client (down from 3,949
  B/s / 31.6 kbps on `c3ace71`: `BeltStateEvent` 316 → 279 B/s, `BeltChecksumEvent` 198 → 187 B/s).
- **`tools/loadtest.sh --short`** (Debug, 8 bots, 120 s, Large Island #1, shift 5, 1500:5000 factory, 40 raiders), two
  runs: **LOADTEST OK** both; worst mean down **27.5 / 27.4 kbps** (≤ 40), busiest second **52.9 / 58.8 kbps** (≤ 80),
  join state **82 / 85 KB** (≤ 2048), worst up **4.9 / 4.9 kbps** (≤ 8), tick mean **0.933 / 1.084 ms**, p99 **3.98 /
  4.08 ms** (≤ 8), RSS peak **253 / 260 MB** (≤ 512), **0** desyncs, **0** bad packets, **0** belt resyncs, 8/8 BOT OK
  (run 1 triggered the script's built-in busy-host retry at load average 14.12 and passed on attempt 2).
- **`--debug-world --solo --shots`** (xvfb-run, opengl3, 1280×720): **SHOTS OK** (11 station PNGs saved).
- **Skipped / unchanged**: out-of-scope areas (accessibility, localisation, telemetry, new features, raider interest,
  HUD/UI panels) were not touched; no Accepted ADR was contradicted and no ADR amendment was needed; two candidate
  abstractions (`ClientWorld` `PoseRing`, `NetConditioner` `DelayQueue`) were reverted because they were net-neutral or
  net-longer.

### 13. Spec gaps batch 2 (Gemini 4 Neon): Pipes kit and street names

Branch `gemini-neon/batch2` stacked on `24679e2`. Scope is strictly two spec gaps — **Story A** (Pipes kit blueprints)
and **Story B** (120 unique street names) — with no wire format changes, no Accepted ADR contradictions, and no ADR
amendments needed.

#### Design note

- **Story A — Pipes kit grants pipes and one pump** (`design/drive/01` §5.2, `03` §4.4, `10` §3):
  - **Spec-vs-tree note**: doc 03 §4.4 lists `"8 Pipe, 1 Pump blueprint, 10 Iron Ingot"` while doc 01 §5.2 says
    `"pipes and one pump pre-unlocked"` and doc 10 §3 says `bp_pipes` is `"free with Pipes kit"`. In the tree, pipes and
    `oil_pump` are placed constructs gated on `bp_pipes` and `bp_oil` (there is no inventory item for a pipe or pump),
    so following the Sea / `bp_rowboat` pattern (`design choice 86`, `ContentDb` `teamBlueprints`, `SimWorld.Kits.GiveTeamKit`
    calling `Grant(bp, host)`), add `"teamBlueprints": [ "bp_pipes", "bp_oil" ]` to `pipes` in `content/kits/kits.json`
    and update its description so it no longer says the pipes and pump come only with Pneumatics.
  - **Shop interaction (`ShopRules.Check`)**: `bp_pipes` and `bp_oil` remain fixed shop entries (`fromShift: 3`) for
    teams that did not take the Pipes kit. When granted at run start by the Pipes kit, `SimWorld.Grant` adds both to
    `ShopOwned` and emits zero-price `ShopBoughtEvent`s (replicated to all clients and included in `WelcomeMsg.ShopOwned`).
    In `ShopRules.Check`, check `AlreadyOwned` before `FromShift > shift` (still after `Rotating`/`KitOnly` -> `BadRequest`,
    preserving `bp_rowboat`'s `BadRequest` contract) so a Pipes-kit team cannot buy `bp_pipes` or `bp_oil` in any shift
    (shifts 1–2 as well as shift 3+), is charged 0 gold, and sees `OWNED` / `"The team owns it"` rather than `"SHIFT 3"`
    in shifts 1–2. Both `bp_pipes` and `bp_oil` recipes already have `unlockShift: 1`, so a Pipes-kit team can build pipes
    and an oil pump from shift 1.
  - **Tests**: verify pre-change failure, then verify green in `KitTests` (content `TeamBlueprints`, description, run-start
    grant of `bp_pipes` + `bp_oil`, building pipe & `oil_pump` in shift 1, shop refusal with `AlreadyOwned` and 0 gold
    charged in both shift 1 and shift 3+) and `KitFlowTests` (replicated `ShopOwned` and client `ShopState == AlreadyOwned`
    over loopback).

- **Story B — Street names (~120)** (`design/drive/02` §3.4, `10` §7):
  - Grow `content/streets.json` from 32 to **120** unique names: keep all 32 existing names intact in place (preserving
    `test_street.json`, `debug_world.json`, and `ContentReloadTests`'s `"Larch Lane",` hook; avoid `"Gull Row"` which
    `ContentReloadTests` injects as a reload delta) and append 88 concise, unique postal/coastal/whimsical English town
    street names (≤ 17 chars to stay crisp on street signs and keep `StreetLabelTests` collision-free at 1280×720).
  - **Golden map hashes**: `WorldGenerator.PickName` draws from `content.StreetNames` via `addresses.NextInt(pool.Count)`
    and `WorldMap.ComputeHash()` hashes every street's `Name` into `SceneryKey` and `MapHash`. Growing the pool from 32
    to 120 therefore intentionally changes the 32 generated golden `MapHash` values in `WorldGeneratorTests` and
    `LargeIslandTests` (static maps `test_street` and `debug_world` are unaffected). We will refresh those 32 hashes
    deliberately after verifying all 50 Small Island and 100 Large Island seeds validate cleanly and `StreetLabelTests`
    passes.
  - **Tests**: verify pre-change failure, then verify green for street count (~120 unique non-empty non-numbered names),
    Large Island generation never failing with `"not enough street names"` across 100+ seeds, and `StreetLabelTests`
    staying overlap-free.

#### Implementation and verification

- [x] **Story A — Pipes kit grants `bp_pipes` and `bp_oil`** (`7d18092`):
  - Added `"teamBlueprints": [ "bp_pipes", "bp_oil" ]` and updated the description of `pipes` in `content/kits/kits.json`.
  - Checked `AlreadyOwned` before `FromShift > shift` in `ShopRules.Check` (keeping `Rotating`/`KitOnly` -> `BadRequest`
    first), so a Pipes-kit team owns both blueprints from shift 1, can place pipes and `oil_pump` in shift 1, sees `OWNED`
    in the shop from shift 1, and is refused with `AlreadyOwned` (0 gold charged) in shifts 1–2 and 3+.
  - Tests added (verified failing pre-change): `KitTests.ThePipesKitGrantsPipesAndPumpBlueprints_AndTheShopDoesNotChargeForThem`
    (plus content assertions in `KitTests.TheContentHasTheKitsOfTheDocs`) and
    `KitFlowTests.PipesKitBlueprints_ReplicateToClients_AndShowAsOwnedAtTheShop`.
- [x] **Story B — Street names grown to 120** (`8be70ea`):
  - Expanded `content/streets.json` from 32 to 120 unique postal/coastal/whimsical names (preserving all 32 existing names
    in place, no numbered duplicates, ≤ 17 chars).
  - Deliberately refreshed the 32 generated golden `MapHash` values (Small Island and Large Island seeds 1–16 in
    `WorldGeneratorTests` and `LargeIslandTests`) because `WorldGenerator.PickName` draws from `content.StreetNames` and
    `WorldMap.ComputeHash` hashes street names into `SceneryKey` and `MapHash`. Static maps (`test_street`, `debug_world`)
    are unchanged.
  - Tests added (verified failing pre-change at 32 names): `ContentTests.StreetNamesHasAboutOneHundredTwentyUniquePostalNames`
    and `LargeIslandTests.LargeIslandNeverRunsOutOfStreetNames_AndShrinkTestProvesTheGuard`.
- **Tests**: Sim **747 → 750** (+3), Net **305 → 306** (+1); wire format (`WireGoldenTests`, protocol `m5.2`) unchanged.
- **`tools/loadtest.sh --short`** (Debug, 8 bots, 120 s, Large Island #1, shift 5, 1500:5000 factory, 40 raiders,
  `loadtest-results/20261206T043814Z/report.md`): **LOADTEST OK** on attempt 1; server tick mean **1.101 ms**, p50 **0.74 ms**,
  p99 **6.52 ms** (≤ 8 ms), max **29.74 ms** over 4,085 ticks; RSS start **175 MB**, end/peak **251 MB** (≤ 512 MB);
  factory **1500 tiles in 101 rings / 5000 items** (peak 4972), raiders peak **42**; worst client mean down **30.9 kbps**
  (≤ 40), busiest second **63.2 kbps** (≤ 80), join state **88 KB** (≤ 2048), worst mean up **5.0 kbps** (≤ 8); **8/8 BOT OK**,
  13 stacks delivered, **0** container desyncs, **0** bad packets, **0** belt resyncs.
- **Spec-vs-choice conflicts / ADRs**: doc 03 §4.4 writes `"8 Pipe, 1 Pump blueprint"` while doc 01 §5.2 writes `"pipes and
  one pump pre-unlocked"` and doc 10 §3 makes `bp_pipes` free with the Pipes kit; pipes and `oil_pump` are placed constructs
  (not inventory items) in the codebase, so granting `teamBlueprints: ["bp_pipes", "bp_oil"]` matches the Sea / `bp_rowboat`
  pattern and design choice 86. No Accepted ADR was contradicted and no ADR amendment was needed.

### 14. Spec gaps batch 1 (Gemini 4 Neon): backpack and take-all

Design decisions recorded before implementation (no Accepted ADR contradicted; no ADR amendment required).

#### Story 1: Backpack (`03 §3.1`, `09 §2.5`, `10 §1.2 / §3`)

- **Model**: each `Player` owns a dedicated `GridContainer Backpack` (`def = "backpack"`, `8×2`, `handCarried: true` from
  `content/items/containers.json`) alongside `Hotbar` (`8×1`) and `Inventory` (`8×2`), gated by `bool HasBackpack`. The
  container id is allocated at `AddPlayer` and sent in `WelcomeMsg` (along with `HasBackpack`), so client and server
  always agree on its id without ambiguity against external containers; `Access()` and all pocket operations ignore or
  refuse `Backpack` with `OpResult.NotOpen` while `!HasBackpack`.
- **Stacking with Big Pockets (`big_pockets`, `+1` `InventoryRows`, `maxStacks: 2`)**:
  - `player_inventory` keeps `ExtraRows` (`0 / 1 / 2` → 2 / 3 / 4 rows). `backpack` adds 2 rows below it when equipped.
  - Combined carried inventory rows (excluding the 1×8 hotbar): **2 / 3 / 4 rows** without a backpack, **4 / 5 / 6
    rows** (32 / 40 / 48 cells + 7 hotbar cells) with a backpack.
  - **Divider placement**: `InventoryPanel` draws Hotbar → Inventory (with its sort buttons) → a horizontal divider row
    (thin filled bar per ADR-0018, `"Backpack"` label, and Backpack's own Sort by address / Sort by size buttons) →
    `BackpackGrid` (2×8), shown only when `HasBackpack`. At 0 Big Pockets, Inventory is rows 1–2, divider, Backpack is
    rows 3–4 (matching `03 §3.1` and `09 §2.5`). Taking Big Pockets expands Inventory above the divider (rows 1–3 or
    1–4) while Backpack remains below the divider (rows 4–5 or 5–6), so existing items never shift coordinates or cross
    the divider.
- **Starting kits vs. shop (spec tension)**: `03 §4.4` and `06 §6` give every starting kit (including Prep joiners) a
  backpack, while `10 §3` lists Backpack in the shop (`150 g`, shift 1, `"For late joiners"`). Resolution: all starting
  kits (`land`, `sea`, `pipes` in `content/kits/kits.json`) set `"backpack": true` and equip the backpack in
  `GivePersonalKit`; AND `content/shop/shop.json` adds a `backpack` entry (`kind: "backpack"`, `price: 150`,
  `fromShift: 1`, `slot: "fixed"`, Tools section, appended at the end of `shop.json` so existing shop hotkeys 1–12 and
  specials RNG are undisturbed). Buying equips the backpack directly without needing free grid cells (`10 §1.2`
  `"equipped, not in grid"`); buying when already equipped returns `OpResult.AlreadyOwned` (tile tagged `"EQUIPPED"`).
  This covers runs with `StartingKits = false`, kits without a backpack, or a carrier who lost/unequipped theirs.
- **Losing / dropping a backpack (`UnequipBackpack`)**: knockdown/respawn does **not** strip the backpack (the "lootable
  backpack" of `01 §2.2` is the Death Bag of carried items). If a backpack is unequipped/lost via
  `SimWorld.UnequipBackpack(player, dropOverflow: true)`, its entries (sorted by `EntryId`, ADR-0006) are moved via
  `AutoPlace` into `Inventory` then `Hotbar`; any remaining overflow is dropped into a lootable death bag at the
  player's feet (mail is never lost, `03 §3.3`). On `ReturnToLobby`, the backpack is cleared and unequipped.
- **Death bag**: `DropBag` collects Hotbar (unless `keepHotbar`), Inventory, and Backpack (when equipped), sizing the
  `death_bag` container (`8×4` base + `ExtraRows`) to `hotbar.Rows + inventory.Rows + (hasBackpack ? backpack.Rows : 0)`
  (up to 7 rows with Big Pockets ×2 + Backpack): row 0 = Hotbar, rows `1..inv.Rows` = Inventory, rows
  `1+inv.Rows..` = Backpack. On 30 s despawn (`ReturnBag`), mail returns to PO Intake and non-mail returns to
  Hotbar/Inventory/Backpack.
- **120 s rejoin grace (`SimWorld.Away`)**: while disconnected within the 120 s grace, `HasBackpack` and `Backpack`
  contents stay on the frozen player; reconnecting within 120 s restores both via `WelcomeMsg`; if the grace expires,
  `DropBag` drops Hotbar + Inventory + Backpack into an unclaimed bag before `RemovePlayer` removes all three containers.
- **Carried-pocket integration**: Backpack contents count toward carrier weight (`RecomputeWeight`), quick-move (external
  → Hotbar/Inventory/Backpack; own with no external open: Hotbar → Inventory/Backpack, Inventory → Hotbar/Backpack,
  Backpack → Hotbar/Inventory), drag/drop, sort, `[F]` deliver-all, shop buy/sell/use, build/repair/ruin/harvest,
  slingshot/cannon ammo, and vehicle refuel.
- **Wire / protocol**: `WelcomeMsg` carries `HasBackpack` + `Backpack` `ContainerState`; new `BackpackChangedEvent`
  (`EventType.BackpackChanged = 75`) signals equip/unequip; `Protocol.Schema` bumped (`m5.3`).

#### Story 3: "Take all mail for this district" (`09 §2.5 / §3.2`)

- **UI placement**: `"Take all mail for [district]"` sits in `_externalSort` directly beside `"Sort by address"` and
  `"Sort by size"` on external grid containers (Chest, Depot, Vehicles, Death Bag) and is also shown on the Post Office
  Intake manifest view (where the two sort buttons stay hidden per choice 43).
- **Current district resolution (`WorldMap.DistrictAt(x, z)`)**: Post Office yard and open grass tiles have
  `TileDistrict == 0`. `DistrictAt` returns `TileDistrict[tz * Cols + tx]` when non-zero, otherwise falls back to the
  nearest `StreetDef` rectangle's district (deterministic tie-break by lowest district id, then `Districts[0].Id`). Both
  server and UI call `WorldMap.DistrictAt`, so standing at the PO Intake or yard chest resolves to District 1 ("Post
  Office District") and standing in District 2–5 resolves to that district.
- **Server-authoritative op & capacity / reason model**: new `RequestKind.TakeAllDistrict = 31`
  (`SimRequest.TakeAllDistrict(reqId, container, district)` using `Container` and `Count`, keeping `RequestMsg` at 28 B;
  `Protocol.Schema` bumped to `m5.4`). Server checks `!player.Dead` (`OpResult.Dead`), `Access(player, container)`
  (`UnknownContainer`/`NotOpen`/`OutOfRange`), external-only (`!player.Owns(from)`, else `OpResult.NotAllowed`), and
  validates `district` against `Map.Districts` (defaulting `0` to `Map.DistrictAt(player.Move.X, player.Move.Z)`, else
  `OpResult.BadRequest`). `InventoryOps.TakeAllForDistrict` scans matching mail (`Kind == Mail && Address.District ==
  district`) in deterministic `EntryId` order (ADR-0006), skips non-hand-carryable mail (e.g. Cargo), and transfers into
  `[Hotbar, Inventory, (Backpack if equipped)]` via `QuickMove` (stack merges first across targets, then placement;
  supports partial merge when pockets fill). If at least 1 unit moves — including partial takes when full — touched
  containers commit and the reply is `OpResult.Ok` (ADR-0009); if nothing moves, nothing is mutated and the reply is
  `OpResult.NotMail` (no mail for that district in the container), `OpResult.NotAllowed` (only non-carryable mail
  matched), or `OpResult.DoesNotFit` (pockets full).
- **Client prediction**: `InventoryPrediction` replays `InventoryOps.TakeAllForDistrict` on scratch views so the taken
  mail appears immediately at 60 % opacity and snaps back cleanly on refusal.

#### Spec-vs-choice notes & UI polish

- **Currency (`10 §3` vs. choice 124)**: Backpack is priced at `150 g` (gold, not dollars/cents).
- **Kits vs. shop (`03 §4.4` / `06 §6` vs. `10 §3`)**: all kits equip a backpack (`"backpack": true`) AND the shop sells
  one (`150 g`, shift 1, Tools section) so carriers without a kit backpack (or after unequip/loss) can equip one;
  carriers who already have one see `"EQUIPPED"` (`OpResult.AlreadyOwned`).
- **Intake manifest (`09 §2.5` vs. choice 43)**: the Intake stays a manifest with Sort by address / Sort by size hidden
  (choice 43), while `"Take all mail for [district]"` is shown above the manifest as well as beside the sort controls on
  all external grids.
- **1280×720 vertical fit polish**: windowed `--smoke --shots` under real Nunito/Fredoka font metrics showed 4 Inventory
  rows (Big Pockets ×2) + divider + 2 Backpack rows + Hotbar sat a few pixels over the vertical budget between
  `Hud.HintLineBottom` and `Hud.HotbarTop`. Trimmed redundant inner top/bottom `MarginContainer` padding (the kraft
  `PanelContainer` `StyleBox` already pads top/bottom) and tightened `InventoryPanel` section/button typography (`14` /
  `12` px), keeping all 6 rows + Hotbar cleanly between the hint line and bottom hotbar (verified in rendered shots).
- **Tests**: Sim **747 → 762** (+15: 9 in `BackpackTests`, 6 in `TakeAllDistrictTests`), Net **305 → 312** (+7: 4 in
  `BackpackFlowTests`, 3 in `TakeAllDistrictFlowTests`); **1,074** unit/net tests passing, 0 failures.

### 15. Pause menu and main menu (Gemini 4 Neon, branch gemini-neon/batch3)

#### Design note

- **Architecture and split**:
  - Plain C# (Godot-free, unit-tested in `tests/Net.Tests`, zero changes to `src/Sim/` so `WireGoldenTests`, determinism,
    and replay hashes stay untouched):
    - `src/Client/Meta/GameSettings.cs`: `GameSettings` model, `ISettingsStore` (`FileSettingsStore`, `MemorySettingsStore`),
      and `SettingsTracker`.
    - `src/Client/Menu/LaunchPolicy.cs`: CLI flag-bypass decision (`ShouldShowMainMenu`, `ShouldRunMenuShots`).
    - `src/Client/Menu/JoinAddress.cs`: direct IP/hostname/IPv6 + port parser and validator.
    - `src/Client/Menu/InviteAddress.cs`: local LAN IP selection and invite display/copy formatter.
    - `src/Client/Menu/MainMenuController.cs`: Main Menu state machine (`Home`, `Play`, `Profile`, `Settings`, `Connecting`)
      plus profile name and cosmetic editing over existing `MetaProfile`, `IProfileStore`, and `Looks.IsOpen`.
    - `src/Client/Menu/PauseMenuController.cs`: Pause Menu state machine (`Closed`, `Root`, `Settings`, `Invite`,
      `ConfirmLeave`), solo-only pause rule (`IsOpen && world.CanPause`), and Leave confirmation reusing
      `ClientRuntime.Disconnect()`.
  - Thin Godot UI (`src/Client/UI/`, `src/App/`): `MenuStyle`, shared `SettingsPanel`, `MainMenuPanel`, `PauseMenuPanel`,
    `MenuShotDriver`, and lifecycle hooks in `Boot`, `GameSession`, `GameScreen`, `Hud`, and `PlayerInputController`.
  - No autoloads and no `ChangeSceneToFile` (ADR-0019 §1): `Boot` swaps child subtrees (`MainMenuPanel` vs
    `GameSession` + `GameScreen`). No `DrawLine`/`DrawPolyline` (ADR-0018/0019). No HUD/wallet placement changes
    (ADR-0018 / design choice 168). No `SceneTree.Paused` (ADR-0012 §7): solo pause uses the existing server-side
    `SetPaused` request (`SimWorld.SetPausedOp`, choice 41).

- **Layout and visual look**:
  - Uses the existing project theme (`content/ui/theme.tres`), fonts (`UiTheme`: **Fredoka** display for titles/headers,
    **Nunito** body, **PM Marks** fallback; only glyphs supported by the loaded faces so `FontCheck` stays clean), and
    the warm kraft/postal palette (`Palette`: kraft panels with tan rim, postal red primary/danger accents, amber status,
    match green, mismatch red).
  - **Main Menu (`design/drive/09 §2.1`)**: full-screen warm dusk backdrop with a centered kraft card and the version +
    protocol hash (`v1 (m5.2)   ·   protocol <8-hex>`) in the bottom-right corner inside `Hud.SafeMargin`.
    - `Home`: title (`PERFORMATIVE MAIL`), Play, Profile, Settings, Quit (plus status banner on connection failure/return).
    - `Play`: Host Arcade (starts listen server on `DefaultPort` 24565 into the Lobby), Join (address `LineEdit` with
      live validation + Join button), Free Play (shown disabled with `LOCKED` badge, "Locked in v1 build").
    - `Profile`: editable display name (saved to `MetaProfile`), Postal Rank + XP + lifetime stats readout, and Uniform /
      Cap cosmetic selectors cycling through what `Looks.IsOpen` allows (persisted to `IProfileStore`).
    - `Settings`: shared `SettingsPanel` (Mouse Sensitivity slider `0.20x–3.00x`, Invert Y toggle, Master Volume slider
      `0–100%`, Fullscreen toggle, Reset Defaults, Back).
    - `Connecting`: connecting status with Cancel button; failures return to `Play` with `HudText.ConnectionEnded` reason.
  - **Pause Menu (`design/drive/09 §2.12`)**: translucent dark scrim over the live world with a centered kraft card drawn
    above the HUD/Inventory in `GameScreen`'s UI layer (and registered with `Hud.KeepClear` so world labels stay clear and
    the crosshair and duplicate HUD `PAUSED` banner stay hidden while the menu is open).
    - `Root`: header (`PAUSED` in solo, `PAUSE MENU` in multiplayer), status badge (`Game paused (solo)` vs
      `Multiplayer — world keeps running`), Resume, Settings, Invite, Leave.
    - `Settings`: shared `SettingsPanel` (live-applies mouse sensitivity/Invert Y to `PlayerInputController`, master
      volume to `AudioServer` bus 0, and fullscreen to `DisplayServer.WindowSetMode` outside headless mode).
    - `Invite`: shows the direct-IP join address (`<ip>:<port>` for a listening host, server address for a remote guest,
      or "Solo session (not listening)" for `--solo`), a Copy Address button, and the current Lobby/run seed code
      (`HudText.ShareString`). Steam invite remains deferred (choice 185).
    - `ConfirmLeave`: confirmation step stating the existing `disconnectGraceSeconds` (120 s) rule from `balance.json`
      during a run (carrier frozen/protected for 120 s for reconnect, then inventory drops as a death bag; plus a host
      warning if hosting other connected players). Cancel returns to `Root` with no side effect; Confirm invokes the
      existing `ClientRuntime.Disconnect()` path (reusing `ServerRuntime.OnClientDisconnected` → `SimWorld.Disconnect`
      and its 120 s grace, never inventing a new disconnect path), synchronously shuts down the local `GameSession`, and
      returns to the Main Menu.

- **Flow and input (`Esc`)**:
  - Replaces the "Esc frees the mouse" stopgap in `PlayerInputController`: pressing `Esc` when no inventory/shop/filter/
    draft panel, map, or Build mode is open opens the Pause Menu (`PauseMenuController.HandleEscape()`), which frees the
    mouse via `MouseCapture.SetPanelOpen(true)` and suppresses world inputs/hotkeys while open.
  - Pressing `Esc` inside Pause Menu subviews (`Settings`, `Invite`, `ConfirmLeave`) steps back to `Root`; pressing `Esc`
    (or clicking Resume) from `Root` closes the Pause Menu, resumes the server if solo-paused, and recaptures the mouse on
    the next frame without triggering a hammer swing.
  - Solo-only pause rule: `PauseMenuController.SyncPause()` sends `SetPaused(true)` only when `world.CanPause` (`IsHost &&
    Players.Count == 1`, choices 41 and 65). In multiplayer (or while any away seat is held), `SetPaused(true)` is never
    requested and the world keeps running behind the overlay; if a second player joins while paused, the server unpauses
    and the Pause Menu remains open with its multiplayer status text.
  - `MouseCapture` and `Hud._mouseNote` remain intact so existing `MouseCaptureTests` and `SmokeDriver.Shop.CheckMouseNote`
    continue to pass unchanged.

- **Flag bypass (`LaunchPolicy`)**:
  - Main Menu shows **only** on a plain windowed launch with zero user arguments (`godot --path .`), or when explicitly
    opted in via `--menu` (not headless, not `--server`, not `--smoke`).
  - Every existing CLI flag and harness combination (`--smoke`, `--debug-world`, `--bot`, `--join=...`, `--solo`,
    `--port=...`, `--world=...`, `--map=...`, `--seed=...`, `--name=...`, `--profile=...`, `--quick`, `--low`,
    `--shots=...`, `--lookdev=...`, `--perf-capture=...`, `--server`, all `--playtest-*` / `--shift=` / `--no-quota` /
    `--raid` / `--event=` / `--boat-route` / `--net-*` flags) bypasses the Main Menu byte-for-byte as before.
  - Headless (`DisplayServer.GetName() == "headless"`) and dedicated (`--server`) modes never show a menu, even if
    `--menu` is passed.
  - `--menu --shots=DIR` activates `MenuShotDriver` to capture Main Menu and Pause Menu screenshots via the existing
    `Harness.SaveFrame` / `SHOTS OK` path; `--menu` is never passed by existing harnesses.

- **Where settings are stored**:
  - Saved as versioned JSON (`version: 1`) at `user://settings.json` (`FileSettingsStore`: atomic `.tmp` write + move;
    unreadable/corrupt JSON is set aside to `settings.json.bad` and defaults are returned; missing file returns defaults
    silently). Kept separate from `user://profile.json` so machine audio/display/mouse settings stay decoupled from
    player rank/stats and `MetaProfile` serialization stays unchanged (choice 40).
  - `--smoke`, `--bot`, headless runs, and `--menu --shots` use `MemorySettingsStore` (unless `--settings=FILE` is passed)
    so automated runs never touch the player's real `user://settings.json`.

- **What's in / what's out**:
  - *In*: Main Menu (Play: Host Arcade / Join with validation / Free Play locked; Profile: name + stats + existing
    cosmetics; Settings; Quit; version + protocol hash), Pause Menu (Resume, Settings, Invite address, Leave with 120 s
    grace confirmation reusing existing disconnect path; solo-only pause), shared persistent settings (`user://settings.json`),
    strict CLI flag bypass + `--menu` opt-in, unit tests, and rendered screenshots.
  - *Out*: accessibility options, localisation, gamepad menu navigation, telemetry, Steam invite/relay, Free Play mode,
    key rebinding, and any wire-format or Sim changes.

#### What landed

- **Godot-free menu logic and settings (`4b2300b`)**:
  - `src/Client/Meta/GameSettings.cs`: versioned `GameSettings` (`MouseSensitivity`, `InvertY`, `MasterVolume`,
    `Fullscreen`), `ISettingsStore`, `FileSettingsStore` (atomic `.tmp` + move, `.bad` set-aside), `MemorySettingsStore`,
    and `SettingsTracker`.
  - `src/Client/Menu/LaunchPolicy.cs`: CLI flag-bypass (`ShouldShowMainMenu`, `ShouldRunMenuShots`).
  - `src/Client/Menu/JoinAddress.cs` & `src/Client/Menu/InviteAddress.cs`: direct IP/hostname/IPv6 + port parser/validator
    and LAN IP / invite address formatter.
  - `src/Client/Menu/MainMenuController.cs` & `src/Client/Menu/PauseMenuController.cs`: Godot-free state machines for
    both menus, solo-only pause ownership (`_pauseOwned` + `ClientWorld.CanPause`), and Leave confirmation reusing
    `ClientRuntime.Disconnect()`.
- **Pause Menu & shared Settings UI (`579791a`, polished in `52bb91a`)**:
  - `src/Client/UI/MenuStyle.cs`, `SettingsPanel.cs`, `PauseMenuPanel.cs`: warm kraft/postal UI using `content/ui/theme.tres`
    and `UiTheme` (Fredoka + Nunito + PM Marks).
  - Replaced the "Esc frees the mouse" stopgap in `PlayerInputController` (applying sensitivity and Invert Y from
    `SettingsTracker`), wired `GameScreen`, `GameSession` (`Shutdown`, `GetInviteInfo`, `Settings`), and `Hud`
    (`KeepClear`, crosshair/PAUSED suppression while `PauseMenu` is open).
- **Main Menu UI, Boot flag-bypass, and `--menu --shots` (`4e7cd3e`, polished in `52bb91a`)**:
  - `src/Client/UI/MainMenuPanel.cs`: Play (Host Arcade, Join with validation, Free Play locked), Profile (display name,
    rank/stats, existing uniform & cap cosmetics), shared Settings, Quit, and bottom-right version + protocol hash
    (`v1 (m5.2)   ·   protocol 007347a3`).
  - `src/App/Boot.cs`: plain launch shows Main Menu; all existing CLI/harness flags bypass byte-for-byte; `--menu` opts
    in; headless / `--server` never show a menu; synchronous session teardown on Leave back to Main Menu.
  - `src/App/MenuShotDriver.cs`: captures all 8 menu screens (`01-main-menu-home.png` .. `08-pause-menu-leave.png`) into
    `/workspace/repos/logs/neon4/shots/` under `--menu --shots=DIR` with `FontCheck` and solo-pause assertions.

#### What was skipped and why

- **Out of scope by brief**: accessibility options, localisation, gamepad menu navigation, telemetry, key rebinding, Steam
  invite/relay (choice 185), Free Play implementation (locked in v1 per doc 09 §2.1), and any `src/Sim/` / wire-format
  changes (`WireGoldenTests`, determinism, and replay hashes unchanged).
- **Deferred to omarchy (planner instruction)**: final `tools/ci.sh loadtest` (`--short`) and `--debug-world --solo
  --shots=...` verification were deferred to the planner's omarchy GPU machine (commits `1b06241` through `52bb91a` each
  passed `tools/ci.sh` content + test + smoke before the machine handoff, and the 8 menu screenshots in
  `/workspace/repos/logs/neon4/shots/` were captured and inspected from the earlier `xvfb-run` render at 1280×720).

#### Test counts

- **`PerformativeMail.Sim.Tests`**: **747 / 747** passed (0 failed, 0 skipped; unchanged).
- **`PerformativeMail.Net.Tests`**: **380 / 380** passed (**+75** from 305; 0 failed, 0 skipped):
  - `SettingsTests`: 4 passed (JSON/file round-trip, missing/corrupt `.bad` fallback, out-of-range/NaN clamping & reset,
    write-failure recovery).
  - `MenuTests`: 71 passed (plain launch / `--menu` / headless / dedicated + 38 harness flag combinations, 8 valid + 19
    invalid Join addresses, Invite formatting, Main Menu navigation / version / profile name & cosmetics, Pause Menu
    solo-only pause + multiplayer overlay + mid-pause join + rapid open/close + direct `TogglePause` preservation, Leave
    confirm cancel vs confirm reusing the 120 s disconnect grace & reconnect + Lobby leave).
  - `WireGoldenTests`: 2 / 2 passed (wire format unchanged).

### 16. Belts: connect onto belts, corner pieces, resting items (Gemini 4 Neon, branch `gemini-neon/belts`)

Root-cause fixes for Evan's playtest report on `a48c17d` (`logs/neon5/evan-belt-blocked.png`), keeping `WireGoldenTests`,
determinism (`ReplayTests` and 32 golden map hashes), and existing CLI smoke/shot runs unchanged.

#### Bug fixes (each verified with a test that fails without the fix)

- [x] **Placing or dragging onto/across existing belts returned `Blocked` ("Something stands there")** (`f59097d`):
  - **Root cause**: `BuildRules.CheckPlacement` rejected any occupied tile (`constructs.Taken(tx, tz)`) via `CheckTile`,
    even when placing a belt onto an existing belt. On top of that, `AimBox.Built` for `belt_mk1` covered only
    `1.3 m × 1.3 m` of a `2 m × 2 m` tile, so aiming at the outer `0.35 m` margin fell through to `BuildAim.Place` and
    flashed red `"Something stands there"`, while aiming at the middle selected `BuildAim.Construct` where LMB/drag did
    nothing; `ClientWorld.LineStates` also ignored rotation and material netting.
  - **Fix**: Added shared `BuildRules.IsFlatBelt`, `CanReplaceBelt`, `ReplaceDelta`, `GiveItems`, and `ItemsFit` so
    server (`SimWorld.Build`) and client (`ClientWorld.PlaceState`, `LineStates`, `BuildController`, `HudText`) agree
    tile-for-tile (choice 208). Same-level 1×1 non-ramp belts can now be re-oriented free in place (preserving `Hp`, no
    free-heal or `Built` inflation), replaced across belt tiers (`belt_mk1` ↔ `belt_mk2`) netting recipe inputs against
    phase/HP-scaled deconstruct refunds, and connected cleanly via drag lines starting/ending on existing belts. RMB
    hold-to-remove and `Q` pipette still work on `Ghost.Target`; real blockers (other constructs, ramps, cross-level
    belts, ruins, ground belts on streets, water, fixtures) remain `Blocked`.
  - **Tests**: `BeltTests.PlacingABelt_OnAnExistingBelt_ReorientsFree_KeepsHpAndMail_AndKeepsRealBlockersBlocked`,
    `BeltTests.ADragLine_StartingOrEndingOnAnExistingBelt_ConnectsAndChargesOnlyNewTiles`,
    `BeltTests.UpgradingAConveyorBeltToFastBelt_InPlace_NetsOnlyTheExtraMaterial`,
    `BeltFlowTests.BuildMode_AimingOrDraggingOntoAnExistingBelt_GhostMatchesServer_AndStillAllowsRemoveAndPipette`.

- [x] **No curved conveyor belts** (`e0abe5b`):
  - **Root cause**: `ConstructsView.BeltEntry` only checked `k > 0` inside a single segment (so segment heads never
    curved), `BeltTile` drew two overlapping 90° straight boxes whose side rails cut across the rubber belt surface,
    `BeltNetwork.PointAt` snapped abruptly at `t = 0.5` (teleporting items `0.64–0.71 m` diagonally with a 90° yaw snap),
    and `BeltSegment.Length` treated every corner tile as `2.0 m` in both lanes.
  - **Fix**: Added neighbour-derived Factorio-style auto-corners in `BeltNetwork.Compile` (`InDirAt`, `TurnAt`,
    `PreviewInDir`, zero wire change; choice 209) for both left and right turns on ground and elevated flat belts.
    Added per-lane corner arc lengths (`CornerInnerLength = π/2 × 0.55 ≈ 0.864 m`, `CornerCenterLength = π/2 × 1.00 ≈
    1.571 m`, `CornerOuterLength = π/2 × 1.45 ≈ 2.278 m`), `TileProgress` cross-lane ordering, `ConvertPos` cross-lane
    frontier projection, smooth quarter-circle `PointAt(..., out float yaw)`, and `EntryLane` checking `_inDir[to.Head]`
    so feeding into a curved head preserves both lanes while side-loading a straight belt still forces that side's lane.
    Added cached procedural `MeshKit.QuarterArc` and curved `ConstructsView.BeltTile` / `ElevatedTile` (rubber, steel
    bed, concentric inner/outer steel rails + yellow/blue caps, tangent chevrons, curved-frame legs, radial elevated
    posts/crossbeam) plus curved ghost previews (`PreviewInDir`) and continuous yaw in `BeltItemsView`.
  - **Tests**: `BeltTests.CurvedCorner_InnerLaneArrivesBeforeOuterLane_AndPathHasNoTeleport`,
    `BeltTests.CurvedCorners_AutoFormLeftAndRight_NotWhenBackFedOrDualSideFed`,
    `BeltTests.CurvedBelts_OverManyTicks_AreDeterministic_AndNeverLoseOrReorderMail`,
    `BeltFlowTests.CurvedBeltLine_SyncsIdenticallyBetweenServerAndClient_AndLateJoiner` (plus updated per-lane invariants
    in `BeltFuzzTests` and `BeltTests` 2×2 ring helpers).

- [x] **Items vibrate at a belt end instead of resting** (`d90bd39`):
  - **Root cause**: `BeltItemsView.Refresh()` extrapolated every item forward by `s.Speed * TickFraction * TickDt` while
    clamping only against `s.Length`, ignoring the per-lane `frontier` of the item ahead. On any backed-up dead-end belt,
    every queued item behind the frontmost piece extrapolated forward up to `+6.7 cm` (Mk1) or `+13.3 cm` (Mk2) into the
    item ahead over each 33.3 ms tick interval, then snapped backward at 30 Hz when `ClientRuntime` stepped the sim and
    reset `_accumulator`. It also ignored `world.Paused`, `Stat.BeltSpeed`, and `PushTicks`.
  - **Fix**: Added zero-allocation `BeltNetwork.PreviewFrontPositions` sharing the exact per-lane `frontier`, `LimitFor`,
    `SetFrontierFor`, `speedMult`, and `PushMultiplier` logic of `Step`, plus Godot-free `Client.BeltItemRender` called
    by `BeltItemsView.Refresh()` (freezing extrapolation when `world.Paused`; choice 210). Resting items stay bit-for-bit
    stationary across all ticks and sub-tick frames; moving items glide smoothly into the queue with zero overshoot.
  - **Tests**: `BeltTests.RestingItemsAtABeltEnd_StayStrictlyPut_InSimAndSubTickPreview`,
    `BeltFlowTests.RestingItemsAtABeltEnd_DoNotVibrate_AcrossFramesAndTicks_OrWhenPaused` (failed pre-fix with
    `0.0167 m` drift at `frac=0.25` / `0.0660 m` at `frac=0.99`; passes at `0.0000 m`).

- [x] **GPU screenshot hook** (`8c5694a`): Added flag-gated `--belt-shots` in `Boot.cs` and `DebugWorldDriver.cs` (off by
  default; existing `--debug-world --smoke` / `--shots` unchanged) that builds an Mk1 S-curve + dead-end and an Mk2
  double-turn on open grass, exercises in-place belt re-orientation, asserts zero resting vibration across 20 live
  rendered frames, and saves `debug-belt-corners.png` and `debug-belt-resting.png`.

#### Verification & design choices

- **Design choices added**: #208, #209, #210 (no existing choice or Accepted ADR contradicted; `WireGoldenTests`
  unchanged).
- **Tests**: `PerformativeMail.Sim.Tests` **754 / 754** passed (+7); `PerformativeMail.Net.Tests` **308 / 308** passed
  (+3); `PerformativeMail.csproj` builds with **0 warnings, 0 errors**.
- **Skipped on this host**: Godot runtime (`tools/smoke.sh`, `--debug-world --shots`, `--belt-shots`) not executed here
  per host constraints; left for the planner on the GPU machine (`omarchy`).

### 17. Summaries: dismissable round/run summary (Gemini 4 Neon, branch gemini-neon/summary-dismiss)

#### Root cause (confirmed)

1. **Display-only cards & captured cursor**: `Hud._overlay` had `MouseFilter = Ignore` and only rendered labels / stamp /
   XP bar (no clickable buttons), and `GameScreen._Process` omitted the summary card from `Mouse.SetPanelOpen(...)`, so
   the cursor remained captured and nothing on the card could be clicked.
2. **Incomplete dismiss keys & unskippable Payday**: Results could only be closed by the host pressing `[G]` (or `[R]` /
   `[N]` to play again), discovered only on the top hint line — `Esc`, `Enter`, and `Space` did not dismiss. Payday could
   not be skipped at all (`SimWorld.ContinueRunOp` rejected `RunPhase.Payday` with `OpResult.WrongPhase` and
   `ClientRuntime.PressGo` returned `0`, forcing the full 20 s timer).
3. **Batch 3 `Esc` regression**: In batch 3 `Esc` (`InputActions.Pause`) replaced "Esc frees the mouse" with opening the
   Pause Menu (`PauseMenuController.HandleEscape()`). Because the summary overlay was not `UiOpen`, pressing `Esc` on a
   Payday or Results summary opened the Pause Menu on top of the card; in solo play that also froze the server
   (`world.Paused = true`), which froze Payday's 20 s clock and made `PlayerInputController` ignore `[G]`.

#### What changed

- **Sim (`dc2b991`)**: Extended existing `ContinueRunOp` (`src/Sim/SimWorld.Run.cs`) to also accept `RunPhase.Payday` for
  the host (returning `OpResult.NotHost` for guests, leaving the 20 s default timer untouched when nobody dismisses) and
  transition via the existing `EndPayday()` path (`Draft` when quota met + draft on; next shift's `Prep` when draft off;
  `Results` on missed quota or final shift). Zero wire-format or protocol changes (`WireGoldenTests` and `ReplayTests`
  unchanged).
- **Godot-free client logic & HUD strings (`b80e6c0`)**:
  - `src/Client/ClientWorld.cs`: `SummaryVisible` (`!ShopOpen` during Payday/Results with payload) and
    `CanDismissSummary` (`IsHost && SummaryVisible`).
  - `src/Client/ClientRuntime.cs`: `DismissSummary()`, extended `PressGo()` for Payday, and `_continuePending` debounce so
    rapid double-dismiss on a missed-quota/final Payday cannot accidentally skip straight through Results to Lobby.
  - `src/Client/SummaryDismissPolicy.cs`: Godot-free panel/cursor policy (`ShouldPanelHoldMouse`,
    `IsDismissableSummaryActive`) and input router (`ResolveEscape`, `HandleEscape`, `TryHandleSummaryConfirmKey`) so a
    host-dismissable summary holds the cursor visible/clickable, `Esc` closes overlays/map/build first, then dismisses the
    summary without opening `PauseMenu` (returning `Esc` to Pause once the summary is gone; guests keep `Esc` -> Pause as
    usual), and `Enter`/`Space` dismiss instead of chat/jump.
  - `src/Client/HudText.cs`: `SummaryCloseKeys` (`[Esc/Enter/Space/G]`), `SummaryCloseButton`, `SummaryPlayAgainButton`,
    `SummaryNewSeedButton`, `SummaryFooter`, and updated `PhaseHint` on Payday (host continue keys placed before
    `[C] shop`) and Results.
- **Godot UI, input & smoke (`49fa4d1`)**:
  - `src/Client/UI/Hud.cs`: styled action row on `_overlay` matching `MenuStyle` / `UiTheme` (Fredoka + Nunito): Payday
    shows primary `Continue` (plus secondary `Shop [C]` when a shift follows and shop serves); Results shows secondary
    `Play again (same seed)` (or `Practise again`), secondary `New seed` (omitted in practice), and primary
    `Back to lobby`; muted key/waiting footer underneath (guests get only the waiting caption, no fake close button);
    `_overlay.MouseFilter` switches to `Stop` while `CanDismissSummary` is true; rebuilds if host role/mode changes.
  - `src/App/GameScreen.cs` & `src/Client/Input/PlayerInputController.cs`: wired `SummaryDismissPolicy` for
    `Mouse.SetPanelOpen`, `Esc`, and `Enter` / `KpEnter` / `Space`; generalized attack-swallow on panel close so clicking
    a summary button never triggers a stray hammer swing on the next frame.
  - `src/App/SmokeDriver.cs` & `src/App/SmokeDriver.Shop.cs`: updated Results hint assertion to `SummaryCloseKeys`, added
    `OverlayCloseButtonText` and `Mouse.PanelOpen` checks on Payday and Results, and updated `StepPaydayShop` step 5 so
    closing the Payday shop expects the mouse to remain free while the Payday summary card is back on screen.

#### Design choices added

- **Choice 212**: Host early dismiss of Payday via `ContinueRun` -> `EndPayday()` (20 s default clock preserved; skipping
  trades away remaining Payday shop time; no protocol bump).
- **Choice 213**: Host-dismissable Payday and Results summaries act as clickable panels (`Mouse.SetPanelOpen(true)`), with
  `Esc` / `Enter` / `Space` / `G` closing them (and `Esc` not opening the Pause Menu while they are active); guests keep
  normal `Esc` -> Pause Menu and receive no fake close button.

#### Tests added & counts

- **`PerformativeMail.Sim.Tests`**: **750 / 750** passed (**+3** from 747; 0 failed, 0 skipped):
  - `RunLoopTests.Payday_HostContinueEndsEarly_IntoDraftOrNextPrep`
  - `RunLoopTests.Payday_HostContinueEndsEarly_IntoResultsOnMissedQuotaAndLastShift`
  - `RunLoopTests.Payday_GuestCannotSkip_AndWithoutDismissFullClockRuns`
  - (All 3 watched failing with `WrongPhase` before the `SimWorld.Run.cs` fix; `ReplayTests` unchanged.)
- **`PerformativeMail.Net.Tests`**: **386 / 386** passed (**+6** from 380; 0 failed, 0 skipped):
  - `SummaryDismissTests` (6 tests): Results dismiss (button / Go / Esc / Enter / Space / Play again / New seed / Practice
    / guest refusal), Payday early dismiss across all 4 outcomes + double-dismiss debounce, Payday guest refusal + Shop
    overlay priority, solo host Esc-vs-PauseMenu & cursor capture policy (verifying `Go` is never blocked by a pause from
    Esc-on-summary), guest vs host cursor policy after Payday shop closes, and `HudText` hint/button/footer labels.
  - `ResultsKeysTests`, `MenuTests` (71/71), `MouseCaptureTests` (4/4), and `WireGoldenTests` (2/2) all green.

#### What was skipped and why

- **Out of scope by brief**: accessibility, localisation, gamepad summary navigation, telemetry, and protocol bumps.
- **Deferred to omarchy GPU machine (planner instruction)**: Godot headless smoke (`tools/smoke.sh` / `tools/ci.sh`),
  rendered `--smoke --shots=DIR` (`payday1..N.png`, `results.png`, `playtest-payday.png`), and loadtest.

### 18. Endless runs and cheaper builds (Gemini 4 Neon, branch `gemini-neon/endless` from `24679e2`, 2026-12-05)

Owner decision (Evan, 2026-12-05 10:38 PM PT): *"we need to rethink some balancing, it is a little hard to get to the point of automation in a 5 run game. Maybe the game should not have a run limit, and make it cheaper to build things."* Implemented as (1) endless Arcade runs (ending only on missed quota, Post Office HP 0, all players disconnecting, or host quitting; Practice keeps its fixed 2-shift tutorial run ending in `PRACTICE DONE`), and (2) ~33% cheaper build recipe costs across `content/recipes/recipes.json` (× ~0.67, min 1 per listed resource, preserving tier order; shop consumables/tools/vehicles/blueprints/services and `postOfficeRepairLogs` unchanged). See design choice **214** (superseding choices **25, 33, 36, 53, 59, 66, 133, 148, 174, 176, 177**).

#### Spec & code commits

- `75dc4cd` — `Spec: endless runs, builds ~33% cheaper (Evan 2026-12-05)`: updated `design/drive/` (`00-readme.md`, `01-run-structure.md`, `03-mail-destinations-inventory-economy.md`, `04-automation.md`, `05-combat.md`, `08-data-schemas.md`, `09-ui-and-ux.md`, `10-content-tables.md`, `11-balance-baselines.md`, `12-milestones.md`, `SOURCE.md`) and recorded design choice 214 in `PROGRESS.md`.
- `a6c459a` — `Sim: endless shift schedule, formulas, and mode rules (47760 LOC)`: added `src/Sim/Run/ShiftSchedule.cs` (pure integer arithmetic for unbounded shift N: quota, clocks, wave budget, mega chance/finale, mail mix fallback, endless XP); updated `RunModes.ShiftCount` (`0` = endless for Arcade Normal/Daily, `2` for Practice) plus `IsEndless` / `IsLastShift` / `MaxStartShift`; extended `content/balance.json`, `content/waves/waves.json`, `Defs.cs`, `ContentDb.cs` validation, `MailSpawner.cs` (shift 6+ falls back to shift 5 mix instead of spawning 0 mail), `ShopRules.ServiceCheck`, `SimWorld.Run/Combat/RunEvents/Playtest`; added `tests/Sim.Tests/EndlessRunTests.cs`.
- `ad94cd8` — `Content: cut build recipe costs by ~33% (47760 LOC)`: scaled all 27 build recipes in `content/recipes/recipes.json` and updated recipe assertions across `tests/Sim.Tests/`.
- `2ab8118` — `Client/App: endless HUD, BestShift profile, and late-shift smoke (47885 LOC)`: added `MetaProfile.BestShift` (`stats.bestShift`, safely migrated from `max(recentRuns[].shiftsCompleted)` on pre-endless saves while keeping `stats.wins`/`recentRuns[].victory` compatible), `ProfileGain.NewBestShift`, updated `HudText.ShiftAndPhase` (`Shift 7   DELIVERY 04:59` / `Shift 7 · best 9   DELIVERY 04:59`, no `/ 5` in Arcade; Practice keeps `/ 2`), `TopCorner.PhaseFit` + 5-line `Hud.cs` width fit, `HudText.ResultsHeadline` / `ShiftsLine` (`RUN OVER — quota missed on shift N`, `Shifts completed N (NEW BEST!)`, no Arcade `VICTORY`), `Looks.Earned` (5 completed shifts unlocks `first_victory` / `stamped_victory`), `TipTracker` shift-1 raids tip fix, `SmokeDriver` / `DebugWorldDriver` updates, and flag-gated late-shift harness (`--smoke --shift=N` for `N >= 6`, shooting `late-prep`, `late-hud`, `late-payday`, `late-results`); added `tests/Net.Tests/EndlessClientTests.cs`.

#### Endless formulas & shifts 1–20 checkpoints

- **Quota (`ShiftSchedule.Quota`, pure integer math):** shifts 1–5 unchanged `[600, 1100, 1800, 2700, 4000]`; for `N > 5`, `baseQuota(N) = round(baseQuota(N-1) × 1200 / 1000)` (+20%/shift, cap `100,000,000`), multiplied by fixed integer millionths of `n^0.65`. Delivery caps at `300 s` (shift 5+) while mail value inflates `+10%/shift`, so required physical throughput climbs ~1.12–1.15×/shift: strong solo factories hit their ceiling around shifts 9–12, strong 4-player factories around shifts 12–18.
  - Solo / 4p / 8p / wave baseBudget checkpoints: S1 `600 / 1477 / 2318 / 0`, S5 `4000 / 9849 / 15455 / 360`, S6 `4800 / 11819 / 18546 / 414`, S10 `9953 / 24507 / 38456 / 723`, S12 `14333 / 35292 / 55379 / 956`, S15 `24768 / 60986 / 95697 / 1454`, S18 `42799 / 105384 / 165364 / 2211`, S20 `61631 / 151753 / 238126 / 2924`.
- **Raids (`content/waves/waves.json`):** shifts 1–5 unchanged `[0, 120, 150, 250, 360]`; for `N > 5`, `+15%/shift` (`budgetGrowthPermille = 1150`) capped at `budgetCap = 10000`, `maxAlive = 48`, shift 5 weights/Tank cap (3)/leads reused for shift 6+, `megaChance` capped at `0.50` (×2 with Megamail), pulse 6 guarantees ≥ 1 Mega from shift 5+.
- **Postal Rank XP (`content/balance.json`):** `100 × min(shifts, 5) + 50 × max(0, shifts − 5) + 50 × floor(shifts / 5) + min(2000, 5 × max(1, floor(teamDeliveries / players)))`, base capped at `4000` before `+10%/stamp` (Practice = 0). Shift 5 checkpoint (~400 deliveries) yields `2550 XP` (identical to prior pacing).

#### Build recipe cost reduction (~33% target, min 1 per listed resource)

| Building | Before | After | Δ value |
|---|---|---|---|
| Wooden Wall (`wall_wood`) | 3 Log (36¢) | 2 Log (24¢) | -33% |
| Chest (`chest`) | 4 Log (48¢) | 3 Log (36¢) | -25% |
| Stone Wall (`wall_stone`) | 4 Stone (32¢) | 3 Stone (24¢) | -25% |
| Spike Strip (`spike_strip`) | 2 Iron Ingot (80¢) | 1 Iron Ingot (40¢) | -50% |
| Gate (`gate`) | 4 Log, 1 Iron Ingot (88¢) | 3 Log, 1 Iron Ingot (76¢) | -14% |
| Alarm Post (`alarm_post`) | 2 Log, 1 Iron Ingot (64¢) | 1 Log, 1 Iron Ingot (52¢) | -19% |
| Conveyor Belt (`belt_mk1`) | 1 Plank, 1 Iron Ingot (48¢) | 1 Plank, 1 Iron Ingot (48¢) | 0% (min-1 floor) |
| Splitter (`splitter`) | 2 Iron Ingot, 1 Plank (88¢) | 1 Iron Ingot, 1 Plank (48¢) | -45% |
| Merger (`merger`) | 2 Iron Ingot, 1 Plank (88¢) | 1 Iron Ingot, 1 Plank (48¢) | -45% |
| Fast Belt (`belt_mk2`) | 1 Plank, 2 Iron Ingot (88¢) | 1 Plank, 2 Iron Ingot (88¢) | 0% (tier > mk1) |
| Belt Ramp (`belt_mk1_ramp`) | 3 Plank, 2 Iron Ingot (104¢) | 3 Plank, 1 Iron Ingot (64¢) | -38% |
| Elevated Belt (`belt_mk1_elevated`) | 2 Plank, 1 Iron Ingot (56¢) | 2 Plank, 1 Iron Ingot (56¢) | 0% (tier > mk1) |
| Address Sorter (`address_sorter_mk1`) | 4 Iron Ingot, 6 Stone (208¢) | 3 Iron Ingot, 4 Stone (152¢) | -27% |
| Inserter (`inserter`) | 2 Iron Ingot, 1 Plank (88¢) | 1 Iron Ingot, 1 Plank (48¢) | -45% |
| Long Inserter (`inserter_long`) | 3 Iron Ingot, 1 Plank (128¢) | 2 Iron Ingot, 1 Plank (88¢) | -31% |
| Depot (`depot`) | 8 Stone, 4 Iron Ingot (224¢) | 5 Stone, 3 Iron Ingot (160¢) | -29% |
| Vehicle Depot (`vehicle_depot`) | 12 Plank, 8 Stone, 4 Iron Ingot (320¢) | 8 Plank, 5 Stone, 3 Iron Ingot (224¢) | -30% |
| Pneumatic Pipe (`pipe`) | 1 Iron Ingot, 1 Glass (70¢) | 1 Iron Ingot, 1 Glass (70¢) | 0% (min-1 floor) |
| Buried Pipe (`pipe_underground`) | 2 Iron Ingot, 2 Glass (140¢) | 1 Iron Ingot, 2 Glass (100¢) | -29% |
| Pipe Junction (`pipe_junction`) | 2 Iron Ingot, 1 Glass (110¢) | 1 Iron Ingot, 1 Glass (70¢) | -36% |
| Pipe Inlet (`pipe_inlet`) | 3 Iron Ingot, 1 Glass (150¢) | 2 Iron Ingot, 1 Glass (110¢) | -27% |
| Pipe Outlet (`pipe_outlet`) | 2 Iron Ingot (80¢) | 1 Iron Ingot (40¢) | -50% |
| Pier (`pier`) | 6 Log (72¢) | 4 Log (48¢) | -33% |
| Rowboat (`rowboat_build`) | 8 Log, 2 Rope (126¢) | 5 Log, 1 Rope (75¢) | -40% |
| Small Port (`small_port`) | 16 Plank, 10 Stone, 6 Iron Ingot (448¢) | 11 Plank, 7 Stone, 4 Iron Ingot (304¢) | -32% |
| Oil Pump (`oil_pump`) | 6 Iron Ingot, 2 Glass (300¢) | 4 Iron Ingot, 1 Glass (190¢) | -37% |
| Turret (`turret`) | 6 Iron Ingot, 2 Stone (256¢) | 4 Iron Ingot, 1 Stone (168¢) | -34% |

Total across all 27 recipes: **172 → 120 units (−30.2%)**, **3540¢ → 2451¢ (−30.8%)** (~33.4% reduction excluding the 4 min-1 / tier-ordered 1-tile belt/pipe recipes). Not cut (by rule): shop consumables/tools/vehicles/blueprints/materials bundles, `npcHireCost` (150¢ service), `postOfficeRepairLogs` (30). Note: if Evan later wants 1-tile belts cheaper still, the two levers are either removing `iron_ingot` from `belt_mk1` or discounting shop `iron_ingot_x10` / `plank_x20` bundles.

#### Verification, wire & save compatibility

- **Tests:** `Sim.Tests` **806 / 806** (+59), `Net.Tests` **311 / 311** (+6), `ContentValidator` **OK** (`17d37c62`), `PerformativeMail.sln` build **0 errors**.
- **LOC** (`tokei $(git ls-files 'src/*.cs')`): **47,624 → 47,885 (+261)**.
- **Wire / ADRs:** Zero wire changes (`Protocol.Schema` & `WireGoldenTests` untouched; `RunOutcome.Victory` retained as legacy/Practice-only; `MaxShift = 250` keeps all `byte` shift fields safe). No Accepted ADR contradicted.
- **Saves:** Backward-compatible (`stats.bestShift` added and auto-migrated from `recentRuns` on older saves; `stats.wins` & `recentRuns[].victory` preserved).
- **Skipped on this host (for GPU machine):** Godot smokes, screenshots, and loadtest were not run on this CPU-paused host; see planner verification commands.

#### Follow-up: Starter Belt Pack & Land kit belt materials (Evan 2026-12-06, design choice 215)

Owner follow-up (Evan, 2026-12-06, *"do it"*): to eliminate the 490 ¢ early-belt barrier (`plank_x20` 140 ¢ + `iron_ingot_x10` 350 ¢ = 82% of solo shift-1 quota) without lowering `belt_mk1`/`belt_mk2`/pipe recipe costs or altering individual bundle prices, added two approved items:
- **Shop pack (`starter_belt_pack`):** shift-1 `fixed` material special ("Starter Belt Pack", `tags: ["material", "special"]`, `oncePerRun: false`) priced at **250 ¢** (200 ¢ on 20% special; cheaper than the 336 ¢ unit-equivalent rate and 490 ¢ two-bundle buy), granting **8 Plank + 8 Iron Ingot** (builds 8 `belt_mk1` tiles) via backward-compatible `grants.items` support on `ShopKind.Item` (`ShopGrant`, `ShopItemDef.Items`, atomic all-or-nothing `ShopRules.Fits`/`PlaceAll` across Inventory → Hotbar → Backpack, combined sell-back validation in `ContentDb`). `ShopPanel` adjusted to 10-tile rows (`Width = 78`, `TileGap = 4`, `h_separation = 12`) so 9–10 Supplies tiles stay on one row and Tools + Vehicles share one row at 720p.
- **Land starter kit (`content/kits/kits.json`):** added **8 Plank + 8 Iron Ingot** to Land's `team` stash alongside the existing 10 Logs (with Backpack, Axe, 4 Fiber personal and Bike team unchanged) so a fresh solo run can place an 8-tile belt line in Prep 1 with wallet 0 and no shop visit. Updated Land kit description and `SmokeDriver.Kit.cs` assertions.
- **Explicitly not done:** the unapproved "one recipe places 3 belt tiles" idea was not implemented; `belt_mk1`, `belt_mk2`, pipe recipes, `plank_x20` (140 ¢), and `iron_ingot_x10` (350 ¢) are unchanged.
- **Commits & tests:** `6e4f938` (`RunLoopTests` merge fixup), `735ec8e` (`Sim/Client: multi-stack shop grants for item packs`), `fc04183` (`EndlessRunTests` merge fixup), `c966be2` (`Content/Tests: Starter Belt Pack (250c) and Land kit 8+8 belt materials`), plus docs commit. Added Godot-free tests in `KitTests`, `ShopTests`, and `ShopFlowTests` covering Land kit Prep-1 8-belt placement with wallet 0, 250 ¢ vs 336 ¢/490 ¢ pricing, repeat Payday purchase, special discount, atomic `DoesNotFit`/overflow to Hotbar & Backpack, and validator rejection of unknown items / sell-back loops inside `grants.items`. `Sim.Tests` **836 / 836**, `Net.Tests` **400 / 400**, `ContentValidator` **OK** (`35ce8a74`, 29 shop entries), `PerformativeMail.csproj` builds with **0 warnings, 0 errors**, zero wire/protocol changes (`WireGoldenTests` untouched).

### 19. Perk drops replace the Draft (Gemini 4 Neon, branch gemini-neon/perk-drops)

Implements Evan's recorded decision (2026-12-06 11:03 PM PT): *"Drops only, remove the end-of-round draft."*
Perks now drop from slain enemies as Risk-of-Rain-style glowing 3D world pickups rolled deterministically on the
`"perks"` RNG stream, and the end-of-round `Draft` phase is removed end-to-end (state machine, protocol, UI,
smoke drivers, and tests).

- **Decision & spec updates** (`8dd2916`): Updated `design/drive/00-readme.md`, `01-run-structure.md`,
  `05-combat.md`, `08-data-schemas.md`, `09-ui-and-ux.md`, `10-content-tables.md`, `11-balance-baselines.md`, and
  `SOURCE.md`. Added design choices **#216–#221** and explicitly marked superseded choices **#66, #75, #91, #101,
  #155, #164, #165**. No Accepted ADR contradicted.
- **Per-enemy perk drop table** (`content/enemies/enemies.json`, validated by `ContentValidator`):

  | Enemy | Drop chance | Rarity weights (C / U / R) | Notes |
  | --- | ---: | :---: | --- |
  | Swarmling (`swarmling`) | 2% | 80 / 18 / 2 | |
  | Wall Breaker (`wall_breaker`) | 3% | 75 / 22 / 3 | Killed only (0% on self-destruct) |
  | Raider (`barbarian`) | 5% | 70 / 25 / 5 | |
  | Archer (`archer`) | 6% | 65 / 28 / 7 | |
  | Hog Rider (`hog_rider`) | 10% | 55 / 35 / 10 | |
  | Bomb Balloon (`balloon`) | 12% | 50 / 38 / 12 | |
  | Horned Giant (`giant`) | 25% | 35 / 45 / 20 | |
  | Iron Tank (`tank`) | 50% | 20 / 45 / 35 | |
  | Mega modifier (`megaPerkChanceBonus`, `megaPerkRarityBonus`) | +35% (cap 100%) | +0 / +15 / +25 | Stacks with enemy base |
  | Shift Rare scaling (`perkRareWeightPerShift`) | — | +5 Rare / shift > 1 | Applied before integer weight draw |

- **Bad-luck protection & despawn** (`content/balance.json`):
  - **First-raid-wave guarantee** (`perkFirstRaidWaveGuaranteedPerPlayer: 1`): Pulse 1 of each shift's raid marks
    the `N = present players × perkFirstRaidWaveGuaranteedPerPlayer` highest-cost enemies (`GuaranteedPerkDrop = true`,
    tie-break: Mega first, then spawn order) so multiplayer matches the old Draft's per-player cadence (1 player → 1,
    4 players → 4). If pulse 1 spawns fewer than N enemies, the remainder carries over to subsequent pulses of that
    same raid (fleeing unkilled grants none).
  - **Per-kill pity** (`perkPityStartKills: 6`, `perkPityStepChance: 0.10`): Consecutive non-dropping kills increment
    `PerkDryKills`; starting at dry kill 6, each dry kill adds +10% (100 permille) to the next drop roll (100% by
    dry kill 15) and resets to 0 on any drop. All chance and rarity math uses integer permille arithmetic on the
    `"perks"` `RngStream`.
  - **Pickup despawn & Payday window**: Perk drops last `perkDropDespawnSeconds: 300` (5 min, vs 120 s for normal
    loot), survive through `Payday` so late-raid drops can be picked up after the shift clock ends, and are swept
    when the next shift's `Prep` calls `ClearCombat()`.
- **Walk-over pickup, 5-perk cap, and team perks**:
  - Perk is rolled at drop time (filtering prerequisites, exclusions, host `PerkPoolRank`, non-duplication of ground
    team drops, and eligibility for at least one living present player) so all clients see the exact same perk/rarity.
  - Nearest eligible living player within `lootPickupRange` after settle picks it up. Strict `personalPerkCap` (5):
    capped, maxed, or excluded players cannot take a personal drop; it remains on the ground for teammates and emits
    a rate-limited `PerkPickupRefusedEvent` (3 s cooldown) with a clear HUD refusal toast. Team perks apply once to
    the whole team and can be picked up by anyone (even at 5/5 personal perks).
- **Reroll replacement & save migration**:
  - Rank 4's former second Draft reroll (`rerollsPerRun`, `rerollSecondRank`) is replaced by **Lucky Drops**
    (`perkLuckRank: 4`, `perkLuckBonus: 0.25`): when the host is Postal Rank 4+ (or `--playtest-stamps` /
    `AllUnlocks`), enemy base perk drop chances are multiplied by ×1.25 (integer permille).
  - `MetaProfile` replaces `unlocks.rerolls` with `unlocks.perkDropBonus` (`0` or `25`); `MetaProfile.FromJson`
    migrates legacy saves cleanly (`rerolls >= 2 -> 25`, else `0`) and re-serializes as `perkDropBonus`.
- **Protocol & wire impact (`m5.5` → `m5.6`)**:
  - Removed `RunPhase.Draft`, `RequestKind.PickPerk`, `RequestKind.Reroll`, `OpResult.AlreadyPicked`/`NoRerolls`/
    `NoNewCards`, `DraftOfferEvent`, and `WelcomeMsg` draft fields.
  - Added `PerkDroppedEvent` (type 76), `PerkDropGoneEvent` (type 77), `PerkPickupRefusedEvent` (type 78),
    `WelcomeMsg.PerkDrops`, and `DropId` on `PerkPickedEvent`.
  - Updated `WireGoldenTests.cs` deliberately (6 entries: removed `DraftOfferEvent=6:1bc96527`; added
    `PerkDropGoneEvent=5:33182ada`, `PerkDroppedEvent=20:4acfde25`, `PerkPickupRefusedEvent=7:d20a6395`; updated
    `PerkPickedEvent` `8:6f30b431` → `10:04cc61e0` and `Welcome` `489:64f34f53` → `512:8f313aa1`).
  - `ReplayTests` updated to fell raid enemies deterministically and verify bit-identical `PerkDrops` + `Mail`
    schedules across Small Island, Large Island, and Daily Seed.
- **Visuals, HUD toast, smoke & `--perk-drop-shot`**:
  - `CombatEffects` draws each `PerkDrop` as a glowing rarity-coloured 3D double-pyramid crystal, orbiting halo ring,
    ground ring, translucent vertical light beacon, `OmniLight3D` (skipped in `--low`/`Cheap`), floating
    `SizedLabel3D` (`RARE · Postal Sprint` / `TEAM · UNCOMMON · Union Rep`), and pickup sparkle burst.
  - `Hud` removes `DraftPanel` and renders `PerkToast` (rarity-bordered top-centre toast banner with fade-out, kept
    clear of world labels and overlays): `"Dana picked up Rare: Postal Sprint"` / `"Team perk: Union Rep — Uncommon
    (Dana)"` + description, plus refusal notices.
  - Replaced `SmokeDriver.Draft.cs` with `SmokeDriver.PerkDrop.cs`, updated `SmokeDriver.cs`, `SmokeDriver.Bag.cs`,
    `SmokeDriver.Playtest.cs`, and `tools/smoke.sh` (verifies glowing pickup, walk-over pickup, toast, tracker,
    Shift 2 guaranteed first-raid-wave perk drop, and direct Payday → Prep transition).
  - Added `--perk-drop-shot` (`PerkDropShotDriver.cs` + `Boot.cs`) to capture `perk-drop.png` and `perk-toast.png`.
- **Files changed**:
  - Spec: `design/drive/{00,01,05,08,09,10,11,SOURCE}.md`, `PROGRESS.md`
  - Content: `content/balance.json`, `content/enemies/enemies.json`
  - Sim & Server: `src/Sim/{SimWorld,SimWorld.Combat,SimWorld.Kits,SimWorld.Perks,SimWorld.Playtest,SimWorld.PostOffice,SimWorld.Requests,SimWorld.Run,SimRequest,SimEvents}.cs`, `src/Sim/Combat/Enemy.cs`, `src/Sim/Content/{ContentDb,Defs}.cs`, `src/Sim/Inventory/InventoryOps.cs`, `src/Sim/Net/{EventCodec,Messages}.cs`, `src/Sim/Players/Player.cs`, `src/Sim/Run/RunState.cs`, `src/Server/ServerRuntime.cs`
  - Client & App: `src/Client/{ClientRuntime,ClientWorld,EventFeed,HudText,MouseCapture,PerkToast}.cs`, `src/Client/Bot/DeliveryBot.cs`, `src/Client/Meta/{MetaProfile,RankUnlocks}.cs`, `src/Client/Menu/PauseMenuController.cs`, `src/Client/Presentation/{CombatEffects,Palette}.cs`, `src/Client/UI/Hud.cs` (deleted `DraftPanel.cs`), `src/Client/Input/PlayerInputController.cs`, `src/App/{Boot,GameScreen,PerkDropShotDriver,SmokeDriver,SmokeDriver.Bag,SmokeDriver.PerkDrop,SmokeDriver.Playtest}.cs` (deleted `SmokeDriver.Draft.cs`), `tools/smoke.sh`
  - Tests: added `tests/Sim.Tests/PerkDropTests.cs` (14 tests) and `tests/Net.Tests/PerkDropFlowTests.cs` (2 tests), added legacy save migration test in `tests/Net.Tests/ProfileTests.cs` and validator test in `tests/Sim.Tests/ContentValidatorTests.cs`, deleted `tests/Sim.Tests/DraftTests.cs` and `tests/Net.Tests/DraftFlowTests.cs`, updated `WireGoldenTests.cs`, `CodecTests.cs`, `ReplayTests.cs`, `PlaytestFlowTests.cs`, and `SimSettings` across test files.
- **Verification**:
  - `PerformativeMail.sln`: builds with **0 warnings, 0 errors**.
  - `PerformativeMail.Sim.Tests`: **757 / 757** passed.
  - `PerformativeMail.Net.Tests`: **383 / 383** passed.
  - `ContentValidator`: `content OK` (`content hash d3a4b628`).
  - **Skipped on this host**: Godot runtime (`tools/smoke.sh`, `--perk-drop-shot`) left for the planner.

### 20. Belts along streets (Gemini 4 Neon, branch gemini-neon/belt-street)

Implements Evan's recorded decision (2026-12-08): *"Allow ground belts along streets (they don't carry walkers there)."*
Plain flat ground conveyor belts (`belt_mk1`, `belt_mk2`) may now be built on straight `TileType.Street` tiles when
facing along the street's axis, while across-street belts and junction/corner tiles are refused with a distinct message
pointing players to Ramps and Elevated Belts, and ground belts on street tiles do not carry walkers.

- **Decision & spec updates**: Amended `design/drive/04-automation.md` §1.1 Placement and §2.1 Conveyor belts; added
  design choice **#222** and marked choices **#77** and **#99** superseded in part by choice **#222**.
- **Street axis rule & thresholds (`WorldMap.StreetAxis`)**:
  - `WorldMap.StreetWidth = 2` (standard road width). `WorldMap.StreetAxis(tx, tz)` returns `StreetAxisKind`
    (`None`, `EastWest`, `NorthSouth`, `Junction`) directly from the `TileType.Street` grid in O(1) time (checking at
    most 2 tiles in each cardinal direction to determine whether the contiguous street run length `ew` / `ns` exceeds
    `StreetWidth`, i.e. `>= 3`).
  - `ew > 2 && ns <= 2` → `EastWest` (rotations 0 / 2 allowed); `ns > 2 && ew <= 2` → `NorthSouth` (rotations 1 / 3
    allowed).
  - **Crossings, junctions, corners, and ambiguous shapes**: tiles with both runs `> 2` (cross intersections,
    T-junctions, 90° L-corners such as `debug_world` and Large Island inlet road bends, or 3+-wide plazas) and tiles
    with neither run `> 2` (isolated 1×1 / 2×2 stubs) return `Junction` and are refused regardless of rotation (safe
    default: ambiguous = crossing = refused). Out-of-bounds bounds-checking prevents streets running along or ending at
    grid edges from being misread.
- **Content flag & validation (`placement.streetAlong`)**:
  - Added `placement.streetAlong: true` → `BuildingDef.StreetAlong` on `belt_mk1` and `belt_mk2` in
    `content/buildings/buildings.json` (`belt_mk1_elevated` and `pipe_underground` keep `placement.onStreet: true`;
    ramps, splitters, mergers, sorters, inserters, walls, and regular pipes have neither).
  - `ContentDb` (used by `ContentValidator`) rejects `placement.streetAlong: true` on any building that is not a 1×1
    level-0 non-ramp `BuildingBehaviour.Belt` with `onStreet: false`.
- **Placement, re-orient, drag & refusal (`OpResult.AcrossStreet`)**:
  - Appended `OpResult.AcrossStreet` at the end of `OpResult` (`src/Sim/Inventory/InventoryOps.cs`).
  - Unified street validation in `BuildRules.CheckStreet`, wired through `BuildRules.CheckTile`, both branches of
    `BuildRules.CheckPlacement` (new placement and flat-belt in-place re-orient/replace), and `SimWorld.Push.cs`.
    Client ghost preview (`ClientWorld.PlaceState`, `ClientWorld.LineStates`, `BuildController`) and server
    `PlaceConstruct` / `PlaceLine` / `RebuildRuin` all share `BuildRules.CheckPlacement`.
  - `HudText.PlaceReason` and `HudText.BuildRefused` map `OpResult.AcrossStreet` to
    `"A belt runs along a street, not across it: cross with a Ramp and an Elevated Belt"`; walls and other non-street
    buildings keep `OpResult.OnStreet` (`"On the street: it stays open for the mail"`).
- **Walker carry & mail flow**:
  - `PlayerMovement.Step` skips belt carry whenever `map.GetTile(belt.Tx, belt.Tz) == TileType.Street` (shared by
    server simulation and client prediction); belts remain non-solid and walkable-over, while off-street belts still
    carry walkers at rated speed.
  - Mail flows on street belts like any ground belt and feeds mailboxes either directly (when a straight street tile
    faces a mailbox tile) or through a verge belt fed by a street belt.
- **Wire, protocol & content impact**:
  - No wire message layout changes (`Protocol.Schema` stays `m5.6`, `WireGoldenTests` untouched). Appending
    `OpResult.AcrossStreet` at the end of the `byte` enum preserves all existing enum values, and editing
    `content/buildings/buildings.json` changes `ContentDb.ContentHash` to `45c5ca9a`, which automatically updates
    `Protocol.Hash(content)` so mismatched builds fail the connect handshake.
- **Smoke check & `--belt-street-shot`**:
  - Added a street-belt placement & across-refusal check to `src/App/SmokeDriver.Belts.cs` (cases 91–92, printing
    `[smoke] street belt: a Conveyor Belt built along the street ...`) and matching grep in `tools/smoke.sh`.
  - Added `src/App/BeltStreetShotDriver.cs` gated by `--belt-street-shot` (with `--shots=DIR`, wired in `Boot.cs`),
    laying a 6-tile `belt_mk1` run with 4 mail items along Larch Lane, checking along/across/no-walker-carry, and saving
    `belt-street.png` (`SHOTS OK`).
- **Files changed**:
  - Spec & docs: `design/drive/04-automation.md`, `PROGRESS.md`
  - Content: `content/buildings/buildings.json`
  - Sim: `src/Sim/World/WorldMap.cs`, `src/Sim/Inventory/InventoryOps.cs`, `src/Sim/Content/{Defs,ContentDb}.cs`,
    `src/Sim/Run/BuildRules.cs`, `src/Sim/SimWorld.Push.cs`, `src/Sim/Players/PlayerMovement.cs`
  - Client & App: `src/Client/HudText.cs`, `src/App/{Boot,BeltStreetShotDriver,SmokeDriver.Belts}.cs`, `tools/smoke.sh`
  - Tests: added `tests/Sim.Tests/BeltStreetTests.cs` (8 tests); added validator test in
    `tests/Sim.Tests/ContentValidatorTests.cs` (1 test) and networked ghost/drag/replication/no-carry test in
    `tests/Net.Tests/BeltFlowTests.cs` (1 test); updated old `OnStreet` assertions in `tests/Sim.Tests/BeltTests.cs` and
    `tests/Sim.Tests/RampTests.cs`.
- **Verification**:
  - `PerformativeMail.sln`: builds with **0 warnings, 0 errors**.
  - `PerformativeMail.Sim.Tests`: **832 / 832** passed.
  - `PerformativeMail.Net.Tests`: **398 / 398** passed.
  - `ContentValidator`: `content OK` (`content hash 45c5ca9a`, 27 buildings).
  - **Skipped on this host**: Godot runtime (`tools/smoke.sh`, `--belt-street-shot`) left for the planner.
### 21. Per-mail deadline timer on grid tiles and hover tooltips (Gemini 4 Neon, branch `gemini-neon/mail-timer`)

Implements Evan's request (*"a timer on each piece of mail to show when it's late would be good"*): every piece of
mail now shows how long until it is late, and clearly marks when it is already late, across all grid containers
(hotbar, inventory, backpack, chests, sorter buffers).

- **Existing shift-granular deadline rule (no sim rule or wire change)**:
  - `MailItem.DeadlineShift` already exists on every mail item (`SpawnShift + MailKindDef.DeadlineOffsetShifts`: 0
    for standard mail, +1 for Cargo) and already travels in `ContainerCodec`.
  - Delivery timeliness in `DeliveryRules` flips at the end of Payday (when `Run.Shift` increments in `EndPayday()`),
    so late deliveries continue to pay `lateValueRatio` (`50%`) one shift late (`0%` after that) plus `+2` complaint
    (`complaintLateDelivery`), unchanged.
  - Because clients derive every timer locally from the already-replicated phase clock (`ClientWorld.Global` +
    `ClientWorld.PhaseSecondsLeft`), there is **zero per-tick network traffic** and the protocol stays **`m5.6`**
    (`WireGoldenTests` untouched and byte-identical).
- **Numbers & pure Sim helper (`src/Sim/Mail/MailDeadline.cs`, `src/Sim/Inventory/ItemStack.cs`)**:
  - Added `mailWarnSeconds: 60` to `content/balance.json` (validated `> 0` and required by `ContentDb` /
    `ContentValidator`, with a `60.0` fallback in `MailDeadline` when absent).
  - `MailDeadline.TryGet(balance, shift, phase, phaseSecondsLeft, deadlineShift, out MailTimer)` computes estimated
    seconds until `Run.Shift` rolls past `deadlineShift` (current phase remainder + remaining phases of `shift` +
    full future shifts up to `deadlineShift`, noting future lengths are balance estimates), state (`OnTime`,
    `Warning` at `<= mailWarnSeconds`, `Late` when `shift > deadlineShift`), and radial fill fraction
    `Clamp(SecondsLeft / DeliverySeconds(balance, shift), 0, 1)`. Returns `false` in `Lobby`, `Generating`, and
    `Results`. Kept strictly out of the authoritative Sim step path.
  - Added `ItemStack.SoonestDeadline` and `ItemStack.LateCount(int currentShift)` without changing `CanStackWith`
    (mixed-deadline stacks still merge freely).
- **Client UI (`src/Client/HudText.cs`, `src/Client/UI/GridView.cs`, `src/Client/Presentation/Palette.cs`)**:
  - `GridView.DrawStack` draws a small `r = 6` radial pie with a dark backdrop at the top-right corner of every mail
    tile during Prep/Delivery/Payday: green (`#2a8f4c`) on time, amber (`#ffbf47`) in warning, and a full red disc
    (`#d93829`) with a white `"!"` when late.
  - Mail tiles without a special Cursed / Priority / Lost band also draw a matching bottom band (`mm:ss` via
    `HudText.Clock` or `"LATE"` via `DrawTag`/`TagFontSize`); Cursed, Priority, and Lost stacks keep their own bands
    unchanged and gain only the corner pie.
  - `GridView._Process` includes shift, phase, and whole-second phase countdown in its redraw token only while mail
    is present in the shown container (redraws once per second and on shift/phase change; never redraws empty or
    non-mail grids).
  - `GridView._GetTooltip` returns `HudText.MailTooltip(world, stack)` (`HudText.Stack` + `HudText.MailDueLine`:
    `"Due in mm:ss (end of shift N)"`, `"Due in mm:ss - hurry"`, `"LATE: pays 50%"` / `"LATE: pays nothing"`, plus
    `" (X of Y late)"` on mixed-deadline stacks) and `""` for non-mail items.
- **Smoke hook (`src/App/SmokeDriver.Inventory.cs`)**:
  - After the Take-all check while the chest is still open, stages a temporary shift-2 Delivery clock (~25 s left,
    restored to Lobby immediately afterward) with OnTime, Warning, Late (1-shift & 2-shift), Priority, and mixed-stack
    mail across pockets and chest, verifies `MailDeadline` (including Cargo's +1 shift), `HudText`, and
    `GridView._GetTooltip`, and captures `Shot("mail-timers")`.
- **Tests & Docs**:
  - Added `tests/Sim.Tests/MailDeadlineTests.cs` (12 tests covering Prep/Delivery/Payday, Cargo/multi-shift, exact
    `mailWarnSeconds` boundary, fallback, Late across phases, no timer in Lobby/Generating/Results, Fraction clamping,
    and `ItemStack.SoonestDeadline`/`LateCount` on mixed stacks), validator coverage in
    `tests/Sim.Tests/ContentValidatorTests.cs`, and `tests/Net.Tests/MailTimerTextTests.cs` (4 tests covering
    `MailTimerTag`, `MailDueLine`, and `MailTooltip`).
  - Updated `design/drive/{01,03,09,11}.md` and added design choice **#222**.
- **Verification**:
  - `PerformativeMail.sln` (including `PerformativeMail.Client` and Godot `PerformativeMail.csproj`): **0 warnings, 0 errors**.
  - `ContentValidator`: `content OK` (`content hash 229be018`).
  - `PerformativeMail.Sim.Tests`: **834 / 834** passed.
  - `PerformativeMail.Net.Tests`: **401 / 401** passed (including `WireGoldenTests`).
  - **Skipped on this host**: Godot runtime (`tools/smoke.sh`, `mail-timers` screenshot) left for the planner.
### 26. Visual Build catalog screen with 3D thumbnails (Gemini 4 Neon, branch gemini-neon/build-menu)

Implements Evan's request (*"make the build menu into a proper screen with pictures of each thing that can be built. Then it will close the screen upon clicking something to build, and you have that selected and ready to build"*): previously `recipe_vehicle_depot` (and 6 other buildings) shared key `2`'s `"storage"` group behind `Chest` and were invisible unless cycled with the scroll wheel. Now all 27 buildings appear at once on a full-screen Build catalog overlay with lazily rendered 3D model thumbnails and clear unlock/material states (design choice 222).

- **Catalog model & HUD text** (`src/Client/BuildCatalog.cs`, `src/Client/ClientWorld.cs`, `src/Client/HudText.cs`, `src/Client/SummaryDismissPolicy.cs`):
  - Client-derived categories with zero content-schema change: **Belts & Logistics** (13), **Sorting** (1), **Storage** (2), **Vehicles & Boats** (4 — including Vehicle Depot), **Industry** (1 — Oil Pump), **Defense** (6), plus an **Other** catch-all so no recipe can ever be dropped.
  - Per-card helpers for footprint (`W×L`), quick-pick key hint (`"3"` or `"3 + wheel"`), material have/need strings (`ClientWorld.BuildHave` calling `BuildRules.Have` across hotbar + inventory + active backpack + Shared Build depot), state text for every `ClientWorld.RecipeState` verdict (`Ready`, `Missing materials`, `Needs blueprint: <name>`, `Unlocks at shift N`, `Build in Prep or Delivery`), composed short building descriptions, and `BuildCatalog.Pick(BuildController, RecipeDef)`.
  - Added `EscapeAction.CloseBuildCatalog` and optional `buildCatalogOpen` parameter on `SummaryDismissPolicy` so Esc closes the catalog without leaving Build mode and mouse capture releases while the catalog is open.
- **3D model thumbnails + headless fallback** (`src/Client/Presentation/ConstructsView.cs`, `src/Client/Presentation/BuildThumbnails.cs`):
  - Added `ConstructsView.DrawPreview(MeshBatch, BuildingDef)` reusing the world's normal mesh builders (plus static previews of gate leaves, inserter arms, oil-pump walking beam, and turret gun head) without modifying existing world/ghost drawing.
  - `BuildThumbnails` renders up to 4 buildings in parallel into 128×128 transparent off-screen `SubViewport`s (`OwnWorld3D = true`, 3/4 camera AABB-framed, warm key + cool fill lights), caches `ImageTexture`s by building id for the session, and frees viewports when idle. Under `headless` or the `dummy` renderer (or on render failure), cards fall back to a category-coloured footprint tile silhouette with monogram (StyleBoxes/rects/strings only, ADR-0018).
- **UI & controls** (`src/Client/UI/BuildCatalogPanel.cs`, `src/Client/UI/Hud.cs`, `src/Client/Input/InputActions.cs`, `src/Client/Input/PlayerInputController.cs`, `src/App/GameScreen.cs`):
  - Full-screen dimmed backdrop (`MenuStyle.Scrim`, leaving the top-left Shift/Clock/Wallet/Quota plate visible above the card per doc 09 §1), `HFlowContainer` of category sections with focusable card `Button`s inside `ScrollContainer` (`FollowFocus = true`, gamepad D-pad/left-stick navigable), and a bottom detail strip updated on hover or focus.
  - **Controls**: **B** (pad **LB**) enters Build mode and opens the catalog (wired from the input path so `BuildController.Toggle()` stays unchanged for smoke/bot drivers); **B** while open closes the catalog and leaves Build mode; **Tab** (pad **Y**) toggles the catalog while in Build mode instead of Inventory; **Esc** (pad **B** / `ui_cancel`) closes the catalog while staying in Build mode; clicking a card, **Enter** / pad **A**, or number keys select that recipe and close the catalog with attack/jump swallowing so the closing click never places a building or jumps. Catalog auto-closes if Build mode ends (phase change or death). Quick-pick bar keeps number keys + wheel and adds a `[Tab] all buildings` hint underneath.
- **Smoke hook & `--build-menu-shot`** (`src/App/SmokeDriver.Build.cs`, `src/App/BuildMenuShotDriver.cs`, `src/App/Boot.cs`):
  - `SmokeDriver.Build.cs` opens the catalog via `GameScreen.ToggleBuildCatalog()`, verifies all 27 recipes including `recipe_vehicle_depot` and zero missing glyphs, picks Vehicle Depot through the card pick path, verifies close + selection + active Build mode, and restores the prior recipe/group choice.
  - Added `--build-menu-shot` (with `--shots=DIR`) to capture `build-catalog.png` (varied Ready / Missing materials / Needs blueprint states with rendered 3D thumbnails) and `build-ghost.png` (Vehicle Depot picked from the catalog with green 3×3 ghost on open ground near spawn), ending with `SHOTS OK`.
- **No sim, wire, or protocol change**: `src/Sim` and `WireGoldenTests.cs` are untouched; `Protocol.Schema` unchanged.
- **Docs & tests**: updated `design/drive/09-ui-and-ux.md` (§2.7, §4) and added `tests/Net.Tests/BuildCatalogTests.cs` (5 tests covering category coverage/order + catch-all, every `RecipeState` verdict, have/need material counting across hotbar/inventory/backpack/Shared Build depot, `BuildCatalog.Pick`, and `SummaryDismissPolicy` Esc/mouse rules).
- **Verification**:
  - `src/Client/PerformativeMail.Client.csproj` and `PerformativeMail.csproj`: built with **0 warnings, 0 errors**.
  - `PerformativeMail.Sim.Tests`: **822 / 822** passed.
  - `PerformativeMail.Net.Tests`: **402 / 402** passed.
  - `tools/check-progress.sh`: OK.
  - **Skipped on this host**: Godot runtime (`tools/smoke.sh`, `--build-menu-shot`) left for the planner.
### 22. Restart to Lobby from Pause Menu (Gemini 4 Neon, branch gemini-neon/restart-lobby)

Implements Evan's request: *"make a button to restart the game (return to game lobby where you set settings)"*.
Adds a host-only **Restart to Lobby** action with a confirmation dialog to the Esc (Pause) menu that cleanly ends
the active run from any non-Lobby phase and returns all connected players to the Lobby with lobby settings (world,
seed, mode, Postage Stamps) and connections intact.

- **New request & protocol bump (`m5.6` → `m5.7`)**:
  - Added `RequestKind.RestartRun = 32` (`SimRequest.RestartRun(uint reqId)`), handled in `SimWorld.Requests.cs`
    by `RestartRunOp(Player)`: returns `OpResult.WrongPhase` in `RunPhase.Lobby`, `OpResult.NotHost` for non-hosts,
    and calls `ReturnToLobby()` (`OpResult.Ok`) for `Run.Host` in any active phase (`Generating`, `Prep`,
    `Delivery`, `Payday`, `Results`).
  - Updated `ApplyPauseRequests()` so a solo-paused host sending `RestartRun` while `Paused == true` executes
    immediately rather than stalling in the pause queue.
  - Bumped `Protocol.Schema` in `src/Sim/Net/Messages.cs` with `"m5.7;Kinds:+restartRun;"` and appended
    `restartRun` to `Kinds:` (`Protocol.Version == "m5.7"`). `WireGoldenTests` remains green with no new event
    types added.
- **Hardened `ReturnToLobby()` & Sim cleanup**:
  - Audited `SimWorld.ReturnToLobby()` for mid-run calls from `Prep`/`Generating`/`Delivery`/`Payday` and fixed
    state leaks:
    - Reordered `ClearConstructs()` and `ClearVehicles()` *before* `ClearMail(Intake)` and `Spawner.Reset()` so
      mail carried on belts or pipes (returned to Intake by `ClearBelts`/`ClearPipes`) no longer leaks into Lobby
      `Intake` or `Spawner._backlog`.
    - Unpaused (`SetPaused(false)`), zeroed `_emptyTicks`, closed open external containers (`CloseExternal`),
      and reset every player's HP, berry healing, respawn/protection timers, Lobby spawn-pad position/facing,
      `ViewingFilters`, `KitGiven`, `SlingLoaded`, repair progress, weapon cooldowns, delivery/harvest flags, and
      per-shift/per-run stat counters (also cleared `SlingLoaded`/repair fields in `SetUpRun()`).
    - Cleared `Becalmed` and vehicle heading in `RemoveVehicle()`/`ClearVehicles()`, `_inserterNext`/`_pumpWork`/
      `ViewingFilters` in `ClearConstructs()`, `_earlyRaidDone`/`_raidEdgeA`/`_raidEdgeB`/`RaidTick` unconditionally
      in `ClearCombat()` (moving raid wave/budget counters into `ResetCombatRng()` so `BeginResults()` preserves
      `RaidPulsesSpawned`), batch/stamp fields in `MailSpawner.Reset()`, `_wildfireNextTick`/`_burning` in
      `ResetRunEvents()`, and added `ClearDebugRun()`, `ClearFactory()`, `ClearMailWaiting()`, plus resets for
      `LastForecast`, `LastMailForecast`, `Run.FirstShift`, `_dockNextTick`, `_runConstructsLost`,
      `_shiftConstructsLost`, `_shiftMisdeliveredAt`, `SetPerkPoolRank()`, and `ResetCombatRng()`.
- **Client, Pause Menu UI & mid-run Lobby cleanup**:
  - Added `ClientRuntime.RestartRun()` (clears `_afterResults` and sends `SimRequest.RestartRun`) and
    `ClientWorld.PreviousPhase` / `ResetPostOffice()` / `ClientPlayer.ClearSamples()`.
  - Hardened `ClientRuntime` on `PhaseChangedEvent(RunPhase.Lobby)` to clear stale global shift/wallet/raid/event
    fields, enemies, loot, bags, pings, construct hits, inserter swings, turret shots/operators, drivers, mail
    forecast/waiting, banner events, respawn/protection ticks, interpolation samples, open external container,
    active filter target (`CloseFiltersHere`), `SlingLoaded`, `_beltResyncAsked`, and skip one reconciliation
    error sample across the Lobby spawn-pad teleport (`_reconcileSkipUntilTick`). Also cleared `InserterSwings`,
    `TurretShots`, and `FilterTarget` on `ConstructsClearedEvent`, cleared `LootCards` on Lobby entry, reset
    wallet earn-pop state in `Hud.NoteWallet()`, and closed inventory/map overlays in `GameScreen.OnClientEvent`.
  - `EventFeed` resets per-run feed state on Lobby entry, posts `"Host restarted the run"` when returning from
    any mid-run phase (vs `"Back in the lobby"` from Results) without adding a new wire event, and formats
    `RestartRun` refusals via `HudText.RestartRefused`.
  - `PauseMenuController` and `PauseMenuPanel`: added `PauseMenuView.ConfirmRestart`, `RestartButton` (hidden in
    `Lobby`; enabled only for `Run.Host` in a run; disabled for non-hosts with hint `"Only the host can restart"`),
    and `RestartConfirmView` (Cancel / Confirm Restart, auto-exits confirmation if phase returns to Lobby or host
    changes).
- **Docs & tests**:
  - Updated `design/drive/01-run-structure.md`, `06-multiplayer-and-netcode.md`, `09-ui-and-ux.md`, and
    `PROGRESS.md` (design choice **#222**). No Accepted ADR contradicted.
  - Added `tests/Sim.Tests/RestartRunTests.cs` (8 tests: Lobby `WrongPhase`, non-host `NotHost`, Prep restart,
    Delivery restart wiping belts/raid edges/vehicles/bags/loot/HP/sling/away/pause, solo paused host restart,
    Generating/Payday/Results restart + Practice preservation, host handover, and clean fresh-run comparison),
    `tests/Net.Tests/RestartRunFlowTests.cs` (3 tests: `m5.7` wire round-trip, loopback host/client mid-run
    restart + fresh run, and `DedicatedServer` restart + host handover), and 2 Godot-free Pause Menu tests in
    `tests/Net.Tests/MenuTests.cs`.
  - `SmokeDriver` left unchanged (Godot cannot run on this host; skipped cleanly).
- **Verification**:
  - `PerformativeMail.csproj`: builds with **0 warnings, 0 errors**.
  - `PerformativeMail.Sim.Tests`: **830 / 830** passed.
  - `PerformativeMail.Net.Tests`: **402 / 402** passed.
  - `tools/check-progress.sh`: **OK**.
  - **Skipped on this host**: Godot runtime (`tools/ci.sh`, `tools/smoke.sh`, shots, loadtest) left for the planner.
### 27. Address Sorter house filters & picking mail off conveyor belts (Gemini 4 Neon, branch gemini-neon/sorter-house-pickup)

Addresses Evan's feedback (*"We can only sort by Lane, not house number, and we can't remove the mail from the conveyor"*):

- **House filters on Address Sorters (and Pipe Outlets)**:
  - `MailFilter.Matches(WorldMap, in MailItem)` resolves `FilterKind.Address` via `WorldMap.GetDestination(Value)?.Takes(mail.Address)`, matching exact single houses as well as **all units** of an Apartment Complex and **all boxes** of a PO Box Bank.
  - `SorterNode` now carries the `WorldMap` reference so `SorterNode.PortFor`, `SimWorld.Sorting.CountMatch` (`SorterStatusEvent`), `SimWorld.Pipes.OutletTakes` / `OutletMatches`, and `SimWorld.Inserters.Passes` all honour `FilterKind.Address`. `RoutePlan` and Vehicle Depot / Small Port console behaviour remain unchanged.
  - `SimWorld.Sorting.FilterExists` enables `FilterKind.Address` for `def.FiltersAddresses` (Address Sorter and Pipe Outlet) and enforces server-side unlock gating (`Map.OpensAt(dest, DistrictsEarly) <= shift` for addresses, plus district unlock checks for streets and districts), refusing locked or nonexistent filters with `OpResult.BadRequest`. Extra Labels (slots 2–3) and Postmaster's Eye continue to work unchanged.
  - Client picker (`src/Client/FilterHousePicker.cs`, Godot-free) provides a two-level **Street → House** picker (6 entries/page, `[1-6]` or click to choose, `[0]` / `Backspace` / `Esc` / right-click to step back, `[-]` / `[=]` / arrows / wheel to page; automatically skips the street list when only one street is unlocked), reachable via a `"House…"` button on each output card (Shift/Ctrl for slots 2/3) or `[F]`, alongside cycling unlocked houses in `ClientWorld.FilterChoices`. Shared `HudText.AddressFilterLabel` formats houses (`"12 Larch Lane"`), apartments (`"9 Larch Lane (all units)"`), PO Box banks (`"1 Larch Lane (all PO boxes)"`), and docks (`"11 Larch Lane (Dock)"`). Number-range filters remain deferred (no extra wire change).
- **Taking mail off conveyor belts**:
  - Added server-authoritative `RequestKind.PickBeltItem` (`SimRequest.PickBeltItem(reqId, tx, tz)`) and `SimWorld.PickBeltItemOp` validating dead, away, phase (`Prep`/`Delivery`), in-bounds belt tile, interact reach, item presence (`BeltNetwork.FindItemOnTile`), hand-carryability (`OpResult.NotAllowed` for Cargo), and pocket space across Hotbar / Inventory / Backpack with merge-first placement (`OpResult.DoesNotFit` leaves the item untouched on the belt).
  - `BeltNetwork.FindItemOnTile` picks the front-most piece whose visual centre lies on the aimed tile (falling back to body overlap, breaking lane ties by proximity to the carrier), so wrong-address mail jammed at a mailbox on the last belt tile is picked first and unblocks the line behind it.
  - Replicates via existing `BeltItemRemovedEvent` + `ContainerDeltaEvent` (zero new event types). Bumped `Protocol.Schema` to **`m5.8`** (`"m5.8;Kinds:+pickBeltItem;"`, on top of restart-to-lobby's `m5.7`; `RequestKind.PickBeltItem = 33`, after `RestartRun = 32`).
  - Client control: tapping `E` (< 0.2 s) on a belt tile sends `ClientRuntime.PickBeltItem(tx, tz)`; holding `E` (≥ 0.2 s) pushes the belt as before (releasing after pushing never triggers a pick). HUD prompt displays `[hold E] Push  ·  ×1.5 while held` with a second `[tap E] Take mail` row whenever mail sits on the aimed belt tile (keeping `SmokeDriver.Belts.cs` `StartsWith("CONVEYOR BELT\n[hold E] Push")` intact). Refusals (`DoesNotFit`, `NotAllowed`) surface in `EventFeed` via `HudText.PickBeltRefused`.
- **Verification**:
  - `PerformativeMail.csproj` (Sim + Server + Client + Godot UI/Input/App): builds with **0 warnings, 0 errors**.
  - `PerformativeMail.Sim.Tests`: **829 / 829** passed (7 new tests across `SorterTests`, `PipeTests`, and `BeltTests`).
  - `PerformativeMail.Net.Tests`: **401 / 401** passed (4 new tests across `CodecTests`, `SorterFlowTests`, and `BeltFlowTests`; all `WireGoldenTests` green).
  - `tools/check-progress.sh`: OK.
  - **Skipped on this host**: Godot runtime / `tools/smoke.sh` left for the planner.
### 28. Honest enemy wind-ups (Gemini 4 Neon, branch gemini-neon/enemy-telegraphs)

Implements the owner request: *"Enemy animations need to be more accurate to dodge hits."* Every enemy attack now
commits visually when the server commits, aligns its strike/impact frame to the exact server damage tick from the local
player's point of view, judges player hits against the exact reach shown (no hidden slack), simulates Archer arrows and
Balloon bombs over real travel/fall time, gives Wall Breakers a readable fuse, and shows cheap ground ring telegraphs
for heavy and AoE attacks.

- **Root causes found in audit** (`/workspace/repos/logs/neon-enemy/audit.md`):
  1. Clients previously learned `EnemyState.Windup` only from unreliable 10 Hz enemy snapshots and drew enemies 5 ticks
     (`167 ms`) behind `ServerTick`, while `CharacterModel.Animate` raised the arm gradually (`MoveToward` at `5/s`) and
     only fired `Strike()` after seeing the post-strike snapshot — so melee strikes landed visually **~220–287 ms AFTER**
     server damage arrived.
  2. `SimWorld.Combat` judged melee hits using `AttackRange + Radius + WindupSlack` (`+0.6 m` invisible extra reach) in
     a full 360° circle regardless of enemy facing, so players stepping cleanly clear of a Raider's club still took hits.
  3. Wall Breaker (`SimWorld.Suicide.GoOff`) had **zero wind-up** (instant detonation on the tick it reached a target),
     and `CombatEffects` drew its blast with the cannon's `2.0 m` radius instead of `1.5 m`.
  4. Archer arrows and Balloon bombs applied damage **instantly on release tick** (0 ticks flight/fall) while
     `CombatEffects` animated them visually over `0.15–0.75 s` and `0.7 s` afterwards — impossible to dodge.
- **Reliable `EnemyWindupEvent` & un-delayed animation timeline (`m5.9`, design choice 233)**:
  - Added `EnemyWindupEvent` (type `79`, 23 bytes: `Enemy`, `Kind` [`Melee`, `Heavy`, `Ranged`, `Fuse`, `Bomb`],
    `StrikeTick`, `WindupTicks`, authoritative `X`/`Z`, `Reach`), emitted reliably whenever any enemy enters
    `EnemyState.Windup`.
  - **Interpolation reconciliation (Option ii)**: Enemy bodies remain smoothly interpolated 5 ticks (`167 ms`) behind
    `ServerTick` from 10 Hz snapshots, while `EnemiesView` schedules each enemy's raise/hold/downswing pose
    (`CharacterModel.AnimateTelegraph`) and world-locked ground ring directly against `ServerTick + TickFraction`
    and `StrikeTick`. Because enemies stop walking on entering `Windup` (`12` ticks = `400 ms` > `5` ticks lag), the
    interpolated body finishes stepping into its committed `(X, Z)` during the raise and lands its impact pose on the
    exact tick damage arrives (`0` ticks error).
  - Protocol bumped `m5.6` → `m5.9` (`WireGoldenTests`: added `EnemyWindupEvent=23:8840128a`; `M3AcceptanceTests`
    40-raider / 8-client bandwidth stayed well within budget at `26.8 kbps` mean / `36.6 kbps` peak vs `40 / 80 kbps`).
- **Exact player reach, frontal arc, and Wall Breaker `0.4 s` fuse (design choice 234)**:
  - Removed player `WindupSlack` (`0.6 m` → `0 m`); melee hit reach judged against players is now exact
    `AttackRange + Radius` (`MeleeTriggerMargin = 0.15 m` steps enemies inside reach before committing so crowd bumps
    never whiff stationary targets; `ConstructWindupSlack = 0.2 m` kept for immovable constructs/PO).
  - Standard melee (`barbarian`, `swarmling`, `hog_rider`) requires the player to remain in the committed frontal
    hemisphere outside point-blank `e.Radius + playerRadius`; Siege (`giant`) remains a full 360° slam matching its
    ground ring.
  - Added data-driven `traitParams.fuseSeconds: 0.4` (`12` ticks) to `wall_breaker` in `content/enemies/enemies.json`
    (validated in `ContentDb` / `ContentValidator`). Killing a Wall Breaker mid-fuse cancels the detonation (and rolls
    its normal 3% perk drop). **Balance note**: slightly lowers solo Wall Breaker threat against alert players or fast
    turret fire (0.4 s extra kill window and dodgeable blast), which is intentional so players can read and react to
    keg runners instead of taking undodgeable instant blasts.
- **Simulated Archer arrows, Balloon bombs & heavy/AoE ground rings (design choice 235)**:
  - Added `enemyArrowSpeed: 24` (m/s) and `enemyBombFallSeconds: 0.5` (15 ticks) to `content/balance.json` (validated in
    `ContentDb` / `ContentValidator`).
  - Archer `Loose()` spawns a real `EnemyArrow` flying straight at `24 m/s` (sub-stepped every `0.25 m`, hit radius
    `playerRadius + 0.15 m = 0.55 m`) along release-time aim; strafing dodges incoming arrows. `CombatEffects` flies
    visuals at the exact same horizontal speed and stops + sparks on living player impact.
  - Balloon `DropBomb()` spawns a real `EnemyBomb` with `ExplodeTick = Tick + 15` (`0.5 s`); `CombatEffects` drops the
    bomb over `0.5 s` with a ground ring at `BombRadius + playerRadius = 2.4 m` and explodes on the impact tick at
    `2.0 m` visual blast radius.
  - `EnemiesView` draws a cheap unshaded ground ring + expanding inner fill disc (world-locked via `TopLevel = true` to
    the authoritative strike centre, scaling to exact `windup.Reach`) for `Heavy` (Giant/Tank), `Fuse` (Wall Breaker,
    plus pulsing fiery-orange overlay flash), and `Bomb` (Balloon hoist), with Wall Breaker blast radius corrected from
    `2.0 m` to `1.5 m`.
- **Files changed**:
  - Spec: `design/drive/05-combat.md`, `design/drive/06-multiplayer-and-netcode.md`, `PROGRESS.md`
  - Content: `content/balance.json`, `content/enemies/enemies.json`
  - Sim: `src/Sim/Combat/Enemy.cs`, `src/Sim/Content/{ContentDb,Defs}.cs`, `src/Sim/Net/{EventCodec,Messages}.cs`,
    `src/Sim/{SimEvents,SimWorld.Airborne,SimWorld.Combat,SimWorld.Ranged,SimWorld.Siege,SimWorld.Suicide}.cs`
  - Client & App: `src/Client/{ClientRuntime,ClientWorld}.cs`,
    `src/Client/Presentation/{CharacterModel,CombatEffects,EnemiesView}.cs`, `src/App/SmokeDriver.Combat.cs`
  - Tests: added `tests/Sim.Tests/EnemyTelegraphTests.cs` (10 cases) and `tests/Net.Tests/EnemyWindupNetTests.cs`
    (3 tests); updated `tests/Sim.Tests/{ArcherTests,ContentValidatorTests,WallBreakerTests}.cs` and
    `tests/Net.Tests/{AcceptanceTests,CodecTests,WireGoldenTests}.cs` (drained `Hub.DelayPolls + 1` client polls at the
    end of `EightClientsForTenMinutes` so reliable deltas sent on the final tick are delivered before asserting mirror
    versions).
- **Verification**:
  - `PerformativeMail.Sim.Tests`: **833 / 833** passed.
  - `PerformativeMail.Net.Tests`: **400 / 400** passed (including `M3AcceptanceTests` bandwidth budget and
    `WireGoldenTests`).
  - `PerformativeMail.Client.csproj` and `PerformativeMail.csproj`: **0 warnings, 0 errors**.
  - `ContentValidator`: `content OK` (`content hash 3017ceef`).
  - `tools/check-progress.sh`: exit 0.
### 24. Multi-level belts and standing on ramps (Gemini 4 Neon, branch gemini-neon/belt-ramps)

Implements Evan's playtest feedback (2026-12-08): *"the conveyor belts when sloped were not able to be stood on, and the conveyor belts ramps could not go infinitely up" … "I just can't make 2 high"*.

- [x] **Spec & docs**: Updated `design/drive/04-automation.md` (§1.1, §2.1), amended design choice **#99**, and recorded design choices **#228–#230**.
- [x] **Multi-level belt solver (`ConstructField`, `BeltNetwork`, `ContentDb`)**: Graph-derived per-tile half-levels (up to `MaxLevel = 8`, zero wire changes) so ramps step `±1` level, flat belts / splitters / mergers inherit their feeder's level (default `0`), `belt_mk1_elevated` stands at any level `≥ 1` (default `1`), contradictory height-changing loops do not link and terminate cleanly, and ground endpoints (mailboxes, depots, sorters, inserters, pipe inlets, trucks) remain level `0` only.
- [x] **Standing & walking on ramps and raised belts (`PlayerMovement`)**: Shared server + client-prediction floor tracks `terrain + SurfaceHeight + beltElevation` (continuous ramp slope, raised belt deck) with grounded step-up limit `0.75 m`, airborne landing guard (`VelY ≤ 0`, `0.15 m` slack), and step-down ledge detach (`0.50 m`) so walking under elevated belts stays at ground height, walking up/down ramps is smooth, and stepping off a raised belt falls with gravity. Only ground-level (level `0`, non-ramp) belts carry riders; vehicles ignore belt surfaces.
- [x] **Client aiming, rendering, ghost & HUD (`ViewRay`, `BuildController`, `HudText`, `ConstructsView`, `ConstructHealthView`)**: Level-accurate `AimBox` heights; belt-family aiming lets ghosts reach empty tiles past a ramp's high end or ahead on a raised belt's deck plane while preserving RMB removal and Q pipette; `HudText.RampNote` shows destination level (`"up to level 2"`, `"down to level 1"`, `"down to level 0"`); `ConstructsView` draws tall multi-level trestle posts and cross-braces for built pieces and ghosts.
- [x] **Godot-free tests (`Sim.Tests`, `Net.Tests`)**: 2-level and 3-level mail runs up/down into ground belts and mailboxes, contradictory loop non-linking and termination, standing/walking up ramps, standing on level 1/2 without carrying, walking under elevated belts on streets, falling off raised belts with gravity, server/client prediction parity, aiming/pipette/removal, ramp prompt text, and item height rendering.
- [x] **Smoke & screenshot driver (`SmokeDriver.Belts.cs`, `tools/smoke.sh`, `BeltRampShotDriver.cs`, `Boot.cs`)**: Smoke builds a 2-level ramp line, walks the host up onto the level-2 belt, prints `[smoke] belt ramps: ...`, and is grepped in `tools/smoke.sh`; added `--belt-ramp-shot --shots=DIR` capturing `belt-ramps.png` and `belt-ramps-side.png` (`SHOTS OK`).
### 23. Belts can be built over bushes (Gemini 4 Neon, branch `gemini-neon/belt-bushes`)

Implements Evan's approved feature so conveyor networks and dragged belt lines run cleanly across grassy areas without
leaving gaps at bushes (choice **227**, amending choice **72**). Everything is derived deterministically from
`ConstructField` + `WorldMap.Props` with zero new network state, no wire/protocol changes (`WireGoldenTests` untouched),
and no map hash changes.

- [x] **Bush-only placement for the belt family (`WorldMap`, `BuildRules`)**:
  - `WorldMap.IndexProps` additionally records per tile whether any non-bush blocker (`Building`, `Water`, `DeepWater`,
    or any non-bush solid prop) nav-blocks the tile, the bush prop indices nav-blocking each tile (`BushesBlocking`),
    and each bush's nav-block footprint tiles (`BushFootprint`, where `d < radius + NavRadius`), exposing
    `IsBushOnlyBlocked(tx, tz)`.
  - `BuildRules.CheckTile` gains an optional `bool allowBushes = false` parameter (non-belt callers unchanged);
    `BuildRules.CheckPlacement` passes `allowBushes: def.Carries` (covering `belt_mk1`, `belt_mk2`, `belt_mk1_ramp`
    across both tiles, `belt_mk1_elevated`, `splitter`, and `merger`) and applies the same bush-only allowance in its
    flat-belt in-place re-orient/upgrade branch.
  - Non-bush blockers (trees, boulders, fences, lamps, benches, houses, fixtures, water, street rules, mixed bush +
    other solid tiles) and non-belt buildings (walls, chests, pipes, inserters, sorters, etc.) on bush-only tiles
    remain `Blocked`. Dragged `PlaceLineOp` belt lines through bushes now build every tile with no gaps.
- [x] **Dynamic bush hiding, solidity, pathing, harvesting, ruins, and client views (`ConstructField`, `PlayerMovement`, `TilePathfinder`, `SimWorld.*`, `ClientWorld`, `InteractionController`, `MapLayers`, `NodesView`)**:
  - `ConstructField` refcounts standing belt (`def.Carries`) coverage per bush footprint tile and exposes
    `BushCovered(propIndex)`, `NavBlocked(tx, tz)`, `HasSolidProp(tx, tz)`, and `BushCoverVersion`. Ruins do not count
    as covering (only standing belts do); removing or destroying a belt restores the bush with its `NodeField` picked/
    depleted state intact, and rebuilding a belt ruin in Prep covers it again.
  - Runtime solidity/navigation checks (`PlayerMovement.ResolveCollisions`, `Landing`, `Ashore`, `TilePathfinder.Find`,
    `SimWorld.Combat` `LineClear`/`FindPath`, `SimWorld.Ranged.BackOff`, `SimWorld.Steal`, `SimWorld.Vehicles.ParkingFree`)
    consult dynamic coverage so walkers, vehicles, carriers, and raiders cross covered bushes unimpeded; if a bush
    reappears under a player's exact centre, `ResolveCollisions` pushes them onto a non-solid, non-water direction.
  - `SimWorld.HarvestOp` and `ClientWorld.NodeState` refuse covered bushes with `OpResult.Blocked`;
    `InteractionController` skips covered bushes so aiming passes through to the belt; `MapLayers` omits covered bushes
    from the Resources overlay; `NodesView` omits covered bushes and redraws only when `NodeField.Version` or
    `ConstructField.BushCoverVersion` changes (never per-frame or on unrelated construct edits/damage).
- [x] **Tests**:
  - `tests/Sim.Tests/BeltBushTests.cs`: `BushOnlyTile_AcceptsEveryBeltPiece_AndAllowsFlatBeltReplace`,
    `NonBushBlockers_MixedBushTiles_AndNonBeltsOnBush_AreStillRefused`,
    `StandingBeltHidesBush_RemovesCollision_OpensPath_AndBlocksHarvest_UntilRemoved`,
    `DestroyedBeltRuin_DoesNotCoverBush_PreservesDepletedState_AndRebuildingCoversAgain`,
    `PlaceLineDragThroughBushes_BuildsEveryTileWithNoGaps`,
    `BushCoverage_IsDeterministicAcrossIndependentWorldsAndFields`.
  - `tests/Net.Tests/BeltBushFlowTests.cs`:
    `ClientAndServerAgreeOnBushBelts_GhostAimMapLayersAndLateJoiner_WithNoNewNetworkState`.
### 25. Slower quota curve (Gemini 4 Neon, branch gemini-neon/quota-curve)

Owner request (Evan, 2026-12-09): *"The game needs to scale a little slower in terms of quota."* Implemented as a data-only change in `content/balance.json` (zero `src/` code changes; zero wire changes; Practice's 2-shift curve and raid wave budgets untouched). See design choice **225** (tuning the quota parameters of design choice **214** without rewriting §18 history).

- **Data keys changed (`content/balance.json`):**
  - `baseQuota`: `[600, 1100, 1800, 2700, 4000]` → `[600, 1100, 1570, 2240, 3200]` (shifts 1–2 unchanged; shift 5 = exactly −20%; shifts 3–4 geometrically interpolated between 1100 and 3200, rounded to 10 ¢).
  - `baseQuotaGrowthPermille`: `1200` → `1160` (+16%/shift beyond shift 5, reducing the +20% endless increment by 20%).
  - Because `spawnValue = round(quota × spawnOverhead)` (`1.6`), mail spawn volume scales down automatically with the quota. Required physical throughput beyond shift 5 now climbs ~1.08–1.12×/shift (down from ~1.12–1.15×/shift), moving typical endless ceilings later (strong solo ~shifts 13–16 vs 9–12; strong 4-player ~shifts 16–24 vs 12–18).
- **Before / after quota table (exact `ShiftSchedule.Quota` integer math, ¢):**

  | Shift | Solo old | Solo new | Δ | 4p old | 4p new |
  | ---: | ---: | ---: | ---: | ---: | ---: |
  | 1 | 600 | 600 | 0.0% | 1477 | 1477 |
  | 2 | 1100 | 1100 | 0.0% | 2709 | 2709 |
  | 3 | 1800 | 1570 | −12.8% | 4432 | 3866 |
  | 4 | 2700 | 2240 | −17.0% | 6648 | 5516 |
  | 5 | 4000 | 3200 | −20.0% | 9849 | 7879 |
  | 6 | 4800 | 3712 | −22.7% | 11819 | 9140 |
  | 7 | 5760 | 4306 | −25.2% | 14183 | 10603 |
  | 8 | 6912 | 4995 | −27.7% | 17019 | 12299 |
  | 9 | 8294 | 5794 | −30.1% | 20422 | 14267 |
  | 10 | 9953 | 6721 | −32.5% | 24507 | 16549 |
  | 11 | 11944 | 7796 | −34.7% | 29410 | 19196 |
  | 12 | 14333 | 9043 | −36.9% | 35292 | 22266 |
  | 13 | 17200 | 10490 | −39.0% | 42351 | 25829 |
  | 14 | 20640 | 12168 | −41.0% | 50822 | 29961 |
  | 15 | 24768 | 14115 | −43.0% | 60986 | 34755 |

- **Tests updated and added:**
  - `tests/Sim.Tests/EndlessRunTests.cs`: renamed theory to `Quota_UsesAuthoredShiftsOneToFive_AndCompoundsBySixteenPercentBeyondFive` and updated pinned quota assertions (plus added `(3, 4, 3866)` and `(9, 4, 14267)` cases); updated shift-6 quota assert (`4800` → `3712`) in `ShiftFiveMet_ContinuesToShiftSix_WithMailClockForecastAndRaid_ThenMissedQuotaEndsRun`; added focused data-driven test `QuotaCurve_KeepsEarlyShifts_LowersShiftFiveByTwentyPercent_AndGrowsSixteenPercentBeyondFive` asserting shifts 1–2 unchanged, shift 5 within ±1% of −20% (`3200`), and +16%/shift compounding across shifts 6–15.
  - `tests/Sim.Tests/ContentTests.cs`: updated shift-5 solo assert in `QuotaFollowsChapter01Formula` (`4000` → `3200`).
  - `tests/Sim.Tests/DockTests.cs` (`CargoIsAddressedToTheDock_FromTheShiftItOpens`) & `tests/Sim.Tests/LargeIslandTests.cs` (`CargoComesForTheIslandsDocks`): shifted solo Cargo spawn check from shift `5` → shift `7`. Because `spawnValue` scales with quota, solo Cargo's 15% share on shift 5 (`768 ¢`) and shift 6 (`891 ¢`) falls below 1 crate (`600 × shiftMult` = `840 / 900 ¢`) and rolls into Large Packages per design choice **114(d)**; solo crosses the 1-crate threshold on shift 7 (`1034 ¢ ≥ 960 ¢`), while 2+ players still receive Cargo on shift 5 (`1205 ¢ ≥ 840 ¢`) and 4+ on shift 4 (`883 ¢ ≥ 780 ¢`).
- **Docs updated:** `design/drive/01-run-structure.md` (nominal pacing + §3.1 formula and +16%/shift rationale), `design/drive/08-data-schemas.md` (`baseQuotaGrowthPermille (1160)`), `design/drive/09-ui-and-ux.md` (shift-3 4p HUD mock `4432` → `3866`), `design/drive/11-balance-baselines.md` (§1 nominal run, §3 shifts 1–20 table, §3.1 approximate solo item counts, §4.1 viability checks, §12 target outcomes), `design/drive/12-milestones.md` (M4 acceptance target mirror).
- **Verification:**
  - `PerformativeMail.Sim.Tests`: **825 / 825** passed (0 failed, 0 skipped).
  - `PerformativeMail.Net.Tests`: **397 / 397** passed (0 failed, 0 skipped).
  - `ContentValidator`: `content OK` (`content hash 5f087ae5`).
  - `tools/check-progress.sh`: OK.
  - **Skipped on this host**: Godot runtime, `tools/ci.sh`, smoke, and loadtest left for the planner.

### 29. Ground belts across streets and street corners (Gemini 4 Neon, branch gemini-neon/street-cross)

Implements Evan's playtest feedback (2026-12-09): *"belts should be able to go across streets, how could delivery work if you can't put a curved belt"*.

- [x] **Build rules & `AcrossStreet` removal (`BuildRules.cs`, `InventoryOps.cs`, `Defs.cs`, `HudText.cs`)**: Simplified `BuildRules.CheckStreet` so any building marked `placement.streetAlong: true` (`belt_mk1`, `belt_mk2`) is allowed on any `TileType.Street` tile in all 4 rotations — along, across, on T-junctions, and on L-corners — letting curved belt corners form on street tiles like anywhere else. Walls, belt ramps, splitters, mergers, sorters, inserters, and regular pipes stay refused with `OpResult.OnStreet`; elevated belts and buried pipes (`onStreet: true`) and walker non-carry on street belts (`PlayerMovement.Step`) are unchanged. Removed `OpResult.AcrossStreet` and `HudText.AcrossStreetReason` (+ its `PlaceReason`/`BuildRefused` mappings).
- [x] **Wire & protocol impact (zero bump, stays `m5.9`)**: `OpResult.AcrossStreet` was the final value (byte `51`) of the `byte` enum `OpResult`, sent via `io.E8(...)` in `RequestResultEvent` and `PerkPickupRefusedEvent`. Removing it shifts no other enum values (`0..50` unchanged), `Protocol.Schema` does not enumerate `OpResult` members, `content/buildings/buildings.json` keeps `placement.streetAlong: true` (so `ContentHash` `acd442e5` and `Protocol.Hash` stay unchanged), and all `WireGoldenTests` hashes remain byte-for-byte identical.
- [x] **Godot-free tests (`Sim.Tests`: 880 / 880, `Net.Tests`: 421 / 421)**: Updated `BeltStreetTests`, `BeltTests`, `RampTests`, and `BeltFlowTests` to assert across-street, T-junction, and L-corner placement is `OpResult.Ok` in all 4 rotations for both `belt_mk1` and `belt_mk2`, in-place re-orient/upgrade across a street succeeds, `PlaceLine` drags across streets and through junctions/L-corners build every tile, walls/other buildings still return `OpResult.OnStreet`, walkers standing on along- or across-street belts are still not carried (off-street belts still carry), and mail crossing a street or rounding a curved corner on a street (and T-junction) delivers to a far-side mailbox (`DeliveredEvent`, replicated cleanly across server, host, and guest with 0 belt mismatches).
- [x] **Smoke & two-client shot driver (`SmokeDriver.Belts.cs`, `tools/smoke.sh`, `BeltStreetShotDriver.cs`, `Boot.cs`)**: Smoke cases 91–94 build an along-street feeder and an across-street belt forming a street corner through player build input, assert derived `TurnRight` on server and client, print `[smoke] street belt: a Conveyor Belt built across the street at (...)`, remove both before the ramp steps, and `tools/smoke.sh` greps the new line. Rewrote `--belt-street-shot` with `--wait-players=N` and `--belt-street-guest` (wired in `Boot.cs` with `--port`/`--join`) to check across/junction/L-corner rules, build a straight street crossing and a street-corner line delivering to far-side mailboxes (`DeliveredEvent`), verify walker non-carry, save `belt-street-crossing.png`, `belt-street-corner-delivery.png`, and `guest-view.png` (`SHOTS OK` / `GUEST OK`).
- [x] **Spec & docs**: Updated `design/drive/04-automation.md` §1.1, marked choice **#222** superseded by **#236** (and noted **#236** in choices **#77** and **#99**), and recorded design choice **#236**.

### 30. Apple Watch blueprint and corner minimap (Gemini 4 Neon, branch gemini-neon/watch)

Implements Evan's request (2026-12-09): *"add a blueprint for an apple watch, it will give you a minimap"*.

- [x] **Team shop blueprint `bp_watch` (`content/shop/shop.json`, `HudText.cs`, `SimWorld.Debug.cs`)**: Added `bp_watch` (`"Blueprint: Apple Watch"`, `kind: "blueprint"`, `price: 350`, `availability: { "fromShift": 1, "slot": "fixed" }`, `tags: ["blueprint"]`, description `"A corner minimap for everybody on the team: streets, houses, you and your crew."`) right after `bp_turret`. Blueprints remain team-owned, once-per-run, replicated via existing `ShopBoughtEvent` and `WelcomeMsg.ShopOwned` (`SimWorld.OwnsBlueprint` / `ClientWorld.ShopOwned`). `ContentDb` / `ContentValidator` already accept a blueprint that gates no build recipe (validation only checks recipe -> blueprint references, not the converse), `BuildCatalog` / `BuildCatalogPanel` iterate recipes only so they stay untouched, `ShopPanel`'s Blueprints section now has 9 tiles (still fits cleanly in its single 10-tile row), `SimWorld.BuildShowcase` automatically grants all `ShopKind.Blueprint` items in the Debug World (and `MiniMapView.IsUnlocked` also honours `ClientWorld.Unlimited`), and `HudText.BlueprintBought` announces `"Blueprint: Apple Watch: corner minimap unlocked for the team"`.
- [x] **No protocol change (stays `m5.9`)**: Minimap visibility and rendering are pure client-side presentation driven by already-replicated `ClientWorld.ShopOwned`, `ClientWorld.Players`, `ClientWorld.Constructs`, and `ClientWorld.MailWaiting`. All `WireGoldenTests` hashes remain byte-for-byte identical.
- [x] **Godot-free model & corner widget (`MiniMapView.cs`, `MapLayers.cs`, `MapPanel.cs`, `MiniMapPanel.cs`, `Hud.cs`, `GameScreen.cs`)**: Extracted reusable `MapLayers.CollectBelts` / `CollectMailHouses` and `MapPanel.BuildTownTexture` / `EnsureTownTexture` so the minimap shares the cached town texture and belt/mail-waiting logic with `MapPanel` (zero duplication, `MapPanel` behaviour identical). `MiniMapView` holds unlock/visibility rules, north-up world-to-pixel projection (`180×180 px`, `30 m` radius / `60 m` window, `3 px/m`), clipped town-texture slicing when near map edges so the local player stays dead centre, in-window dot padding, out-of-window hiding, and zero-allocation update buffers. `MiniMapPanel` sits in the free top-right HUD corner inside `Hud.SafeMargin` (`x = [1072, 1252], y = [28, 208]` at 1280×720), throttled to ~15 Hz, drawing streets/lots/houses/PO/beach/water, thin belt/pipe lines, yellow mail-waiting highlights, `"PO"`/`"N"` labels, other players inside the window as coloured dots, and the local player at centre as a bright white facing arrow. Registered in `Hud.KeepClear()` and `Hud.FitHint()`, and automatically hidden whenever `MapPanel`, `Shop`/`Inventory` (or external container/filter panel), `BuildCatalog`, `PauseMenu`, or the Payday/Results overlay is open.
- [x] **ADR-0018 note**: ADR-0018 (minimal HUD) is silent on a minimap; Evan's request is the amendment trigger — **ADR-0018 amendment to file: a corner minimap widget (client-only, behind `bp_watch`)**.
- [x] **Tests (`Sim.Tests`: 890 / 890, `Net.Tests`: 428 / 428, `ContentValidator`: `content OK` `e62557e5`)**: Added `ShopTests.AppleWatchBlueprint_ValidatesWithNoRecipe_AndGrantsTeamOwnershipOncePerRun`, `ShopFlowTests.AppleWatchBlueprint_BoughtByHost_ReplicatesToGuestAndLateJoinerWithNoDesync`, `DebugWorldTests`/`DebugWorldFlowTests` `bp_watch` checks, and `MiniMapViewTests` (unlock/Unlimited, panel hiding, north-up transform & edge clamping, map slice clipping, 720p HUD non-overlap, live filtering of teammates/mail-waiting houses/belts inside vs outside window). Updated `ContentValidatorTests` (`30 shop entries`) and `ShopTests` catalog list.
- [x] **Two-client shot driver & smoke (`WatchShotDriver.cs`, `Boot.cs`, `SmokeDriver.Shop.cs`, `tools/smoke.sh`)**: Added `--watch-shot` (host, `--shots=DIR`, `--wait-players=2`) and `--watch-guest` (guest, `--join=...`, `--shots=DIR`) using `test_street` Shift 1 Prep and signal files (`host-pre-buy`, `guest-pre-buy`, `host-bought`, `guest-near-done`, `host-done`, `guest-done`): checks minimap hidden pre-buy (`host-before.png`, `guest-before.png`), buys `bp_watch` via real `PressShopKey`, verifies both clients mirror `ShopOwned` and show the minimap with teammate dot inside window (`host-minimap.png`, `guest-minimap.png`) and outside window (`host-minimap-far.png`, `guest-minimap-far.png`) plus M-key MapPanel hide/restore, logs `[watch]` lines and exits `GUEST OK` / `SHOTS OK`. Added `bp_watch` purchase + visible minimap/centred arrow check to `SmokeDriver.Shop.cs` (`[smoke] watch: ...` grepped in `tools/smoke.sh`).
- [x] **Spec & docs**: Updated `design/drive/10-content-tables.md` §3, `design/drive/09-ui-and-ux.md` §2.6, `design/drive/04-automation.md` §1.3, and recorded design choice **#237**. **Skipped on this host**: Godot runtime, `tools/ci.sh`, smoke, shots, and loadtest left for the planner.

### 31. A truck at the wheel pays for the mail it hands out (bug fix, v0.2.0 report)

Evan, playing v0.2.0 on the live server: *"The mail truck does not give money for deliveries"*.

- [x] **Root cause**: a Mail Truck only ever put mail into a mailbox through a hired Vehicle Depot driver on a route (`StepPassenger` / `StepUnloading`, 150 g a shift, a route console to set up) or at a Business Dock. A carrier who bought a truck, loaded it and drove up to a house with it got nothing: hand delivery (`DeliverOp`) only takes mail from the carrier's own pockets, never from a vehicle's grid, so the mail rode round in the cargo bay unpaid.
- [x] **Fix (`SimWorld.Docks.cs` `StepTruckRiders`, `SimWorld.Belts.cs` `DeliverAutomated`, `SimWorld.Drivers.cs` `UnloadOne`)**: in Delivery a carrier at the wheel of a truck (a land vehicle with a loading face), held still (ride speed <= 0.5 m/s) within `npcStopReach` of a house's mailbox, has that house's mail put into the box at the box's insert rate, by the rules a belt goes by (never a guess: wrong address or refused kind stays aboard). Nearest box with mail for it first, so a truck between two houses serves both. The delivery is the carrier's: wallet and shift earnings through `Economy.Apply` as always, plus the carrier's own `Deliveries`, `ShiftDeliveries` and `Earned`, and the `DeliveredEvent` names them (`Machine.Hand`). A hired driver's route stops are still handed out by the driver (no double delivery). Bikes, boats and parked trucks are unchanged.
- [x] **No protocol change (stays `m5.9`)**: `DeliveredEvent` already carries a player; the server alone decides and pays, so clients on v0.2.0 see it with a server update only.
- [x] **Tests**: `TruckPayTests` (stopped truck pays host and wallet, rolling truck or far from a box pays nothing, a truck between two houses serves both, never guesses) and `DriverTests.TheDriversDeliveriesPayIntoTheWallet_AndTheShiftEarnings` (the driver's path already paid; now pinned). Two-client `--truckpay-shot` / `--truckpay-guest` (`TruckPayShotDriver.cs`): a loaded truck at 3 and 4 Larch Lane, host at the wheel, 0 g to 56 g seen on both clients.
- [x] **Spec**: `design/drive/04-automation.md` §3.1 and design choice **#238**.
### 32. Build count limits removed (branch nolimits)

Implements Evan's request (2026-12-09): *"Also remove build limits (trucks per player etc)"*.

- [x] **Shop vehicles**: the counter sold the team one of each kind of vehicle (bike, Mail Truck, boats) for each carrier present (`ShopRules.VehicleCheck`, `SimWorld.Shop` BuyOp, client `ClientWorld.ShopState`; `OpResult.OnePerCarrier`). Removed: any number can be bought while there is a free parking/mooring spot by the counter (`NoParking` stays, a physical spot) and gold.
- [x] **Built boats** (`rowboat_build` placed on the water): same one-of-each-kind-per-carrier cap in `SimWorld.Build.PlaceOne`. Removed; the 1.8 m "another vehicle stands there" overlap check stays.
- [x] **Vehicle Depot**: one depot per two carriers present, rounded up (doc 04 §3.2), in `SimWorld.Build.PlaceOne`, client `ClientWorld.PlaceState`, `SimWorld.Ruins` rebuild and insured auto-rebuild (`OpResult.DepotLimit`; `VehicleDepotLimit`/`VehicleDepotCount`). Removed everywhere.
- [x] **Kept**: `NoParking` (no free spot by the counter), placement rules (streets, overlap, bounds, water/shore/seep), costs and blueprints, `AlreadyHired` (one NPC driver per depot per shift: hiring, not building), the personal perk cap (not a build limit). The Welcome message lists vehicles with a one-byte count (`List8`), so a client joining mid-run is told about at most 255 vehicles; this is a wire-format truncation, not a gameplay refusal, and is left as is (changing it would bump the protocol).
- [x] **Wire**: `OpResult.OnePerCarrier` (byte 35) and `OpResult.DepotLimit` (byte 43) are no longer produced; both are kept unused so no later value is renumbered. No protocol change (stays `m5.9`). Content unchanged (no content hash change).
- [x] **HUD**: shop card note for vehicles "One for each carrier   ·   parked by the counter" is now "Parked by the counter"; the refusal texts for `OnePerCarrier` / `DepotLimit` are removed.
- [x] **Tests**: `VehicleTests` (third and fourth bike for two carriers), `TruckTests` (three trucks for a solo carrier), `BoatTests` (second rowboat), `VehicleDepotTests` (second depot solo), `VehicleFlowTests` note, `SmokeDriver.Bike` (kit bike no longer refuses the card).
- [x] **Shot driver**: `--nolimits-shot` / `--nolimits-guest` (`NoLimitsShotDriver`) — two clients, shift 2, 3 Mail Trucks bought and 2 Vehicle Depots built by the host.
- [x] **Docs**: `design/drive/04-automation.md` §3.2 depot clause updated. Design choice **#239**. No ADR mandates these caps.

### 33. FPS cap setting (Evan 2026-12-10)

Evan: *"Also add a setting for FPS cap"*.

- [x] **Settings row `FPS cap` (`SettingsPanel.cs`)**: in the shared Settings view (Main Menu and Pause Menu), under Fullscreen: `< value >` cycling **Unlimited, 30, 60, 120, 144, 240**. Default Unlimited (nothing capped the client before).
- [x] **Stored in `user://settings.json` (`GameSettings.cs`, field `fpsCap`, 0 = Unlimited)**: unknown or missing values read as Unlimited; `Reset Defaults` returns to Unlimited.
- [x] **Applied with `Engine.MaxFps` (`SettingsPanel.ApplyFpsCap`)**: immediately on change, and at boot in `Boot` right after the settings load. Skipped in headless runs; the dedicated server returns before the settings load and keeps its own 120; bots (60) and `--perf-capture` (uncapped) set their own value after boot. VSync is not touched and there is no VSync setting: Godot's frame limiter sleeps on top of VSync, so a cap below the refresh rate still holds.
- [x] **Client-only, no protocol change.**
- [x] **Tests**: `SettingsTests.FpsCap_DefaultsToUnlimited_PersistsAcrossReload_AndRejectsUnknownValues`, `SettingsTests.FpsCapChoices_CycleInOrderAndWrap`.
- [x] **Harness**: `--fps-cap-shot [--fps-cap-check] --settings=FILE --shots=DIR` (`FpsCapShotDriver.cs`) opens Settings, presses `>` once and measures the real frame rate against the wall clock.
### 34. Parcels pay about a third; the quota is lowered to match (Evan 2026-12-09)

Evan: *"also non-letter mail needs to generate less gold"*, and chose **"A third (10 / 23 / 53 / 200)"**.

- [x] **Mail values (`content/mail/kinds.json`)**: Small Package 30 → **10**, Medium 70 → **23**, Large 160 → **53**, Cargo 600 → **200**. Postcard 4 and Letter 8 unchanged.
- [x] **Quota (`content/balance.json`)**: `baseQuota` [600, 1100, 1570, 2240, 3200] → **[480, 860, 1190, 1700, 2360]**, growth 1160 permille kept. The spawn budget is a value budget (`quota × spawnOverhead`), so the spawned gold is the same share of the quota whatever the piece prices; what changes is the gold per piece. Each shift's quota is scaled by the drop in gold per piece of that shift's spawned mix (0.79 / 0.78 / 0.76 / 0.76 / 0.74), so meeting the quota takes about as many pieces as before (within ±1.5%; a new behavior test, `EndlessRunTests.ParcelCut_KeepsThePiecesNeededToMeetQuota_AboutTheSame`). Shift 1 is 480 rather than the pure 470 because at 470 the solo delivery bot and the PO box test missed shift 1.
- [x] **Side effects (reported, not redesigned)**: cargo comes earlier (solo from shift 7 → 4, 2 players from 5 → 4); the spawned mix shifts toward packages (about 2–3× as many package pieces); misdelivery penalties for parcels fall to about a third (small 15 → 5, medium 35 → 11, large 80 → 26, truncated); cannon ammo (a Small Package) costs 10 instead of 30 in opportunity; Lost Parcels and Bulk Drop pay a third; shop and blueprint prices are unchanged in gold while income falls about a fifth to a quarter.
- [x] **Protocol**: schema stays `m5.9`, but the content hash changes, so server and clients must run the same content.
- [x] **Tests**: old quota and parcel pins updated, or derived from content; `ParcelValueShotDriver` (`--parcel-shot` / `--parcel-guest`) for the two-client check.
- [x] **Spec**: design docs 01 §3.1, 03 (kinds table), 09 (HUD mock), 11 §3, §3.1, §4.1, §5, §6; design choice **#241**.

### 35. Minimap shows the route (Evan 2026-12-10)

Evan: *"implement the suggestion"* — Discord suggestion ([Trello QyZetrX2](https://trello.com/c/QyZetrX2)): *"Minimap should show route pathing like the normal map"*.

- [x] **Shared `MapGuide` & route rendering (`MiniMapPanel.cs`, `MapPanel.cs`)**: `MiniMapPanel` shares `MapPanel.Guide` when given a `townSource` (falling back to its own `MapGuide` otherwise; safe because `MiniMapView.ShouldShow` hides the minimap whenever `MapPanel` is open) and reuses `MapPanel.Route` (`#ffbf47`, exposed `internal static readonly`). Draws clipped route segments with `DrawLine` (3.5 px dark outline pass then 2 px amber pass, zero per-draw array allocations) after belts, waiting-mail highlights, and the PO label, and before other-player dots and the local arrow; exposes `RouteSegmentsDrawn` for smoke/shot checks.
- [x] **Clipping & target marker (`MiniMapView.cs`)**: `MiniMapView.SegmentOverlapsWindow` AABB-rejects off-window segments, `WorldToPixel` projects them, and Liang-Barsky `MiniMapView.ClipSegment` clips each surviving segment strictly to `[0, sizePx]` into a pre-sized reusable `List<MiniMapRouteSegment>` (zero per-frame list reallocations). `MiniMapView.ProjectTarget` projects the target mailbox and marks `TargetVisible` / `TargetInWindow` / `TargetPinned` / `TargetPx` / `TargetPy`: inside the window it draws a scaled filled amber circle + ring; outside the window it pins via `ClampToInner` and draws a hollow amber ring.
- [x] **Hide/show lifecycle & 4 Hz throttle (`MiniMapView.cs`, `MiniMapPanel.cs`, `MapGuide.cs`)**: clearing `View.ClearRoute()` when hidden or locked (without mutating the shared `MapGuide`) ensures nothing stale is drawn or counted; becoming visible forces an immediate recompute. While visible, route recomputation is throttled via `MiniMapView.ShouldRecomputeRoute` to `RouteIntervalSeconds = 0.25 s` (≤ 4 Hz), while the 15 Hz redraw only re-projects existing `MapGuide.Points`. Replaced `MapGuide.Update`'s per-call `new[] { world.Hotbar, world.Inventory, world.ActiveBackpack }` allocation with an allocation-free grid scan (`CollectCarried`). Known cost (pre-existing, untouched): `RoutingGraph.Route` in `src/Sim` allocates its Dijkstra arrays when a street route is needed; at ≤ 4 Hz this is acceptable.
- [x] **Client-only, no protocol change (`m5.9`), content hash unchanged (`40a269a8`).** `src/Sim`, `src/Server`, and `content/` untouched.
- [x] **Tests (`tests/Net.Tests/MiniMapViewTests.cs`)**: `ClipSegment_ClipsToWindowRect_ForInsideOutsideEdgeCrossingCornerAndDegenerate`, `ProjectTarget_DistinguishesInWindowFromPinned_OnAllFourSidesAndCorners`, `ShouldRecomputeRoute_ThrottlesByInterval_AndHonoursForce`, `UpdateRoute_ProjectsClippedRouteAndTarget_ReprojectsWithoutRecompute_AndClearsState`.
- [x] **Harness (`src/App/WatchShotDriver.cs`)**: extended `--watch-shot` / `--watch-guest` with a route check between the near and far steps — carries an in-window letter (`5 Larch Lane`, saves `host-minimap-route.png`, checks `MapPanel` toggle hide/recompute), swaps to an out-of-window letter (`10 Larch Lane`, saves `host-minimap-route-pinned.png` with `pinned=True`), then moves mail out of the hotbar and confirms `RouteSegmentsDrawn == 0` and target cleared.
- [x] **Spec**: `design/drive/09-ui-and-ux.md` §2.6 Minimap; design choice **#242**.

### 36. Mail Cannon Free-for-All (FFA-001..005, PRs #133-#136 plus FFA-005's PR #137)

Competitive Free-for-All mode using the existing mail cannon on the Small Island, shipped across five stories while keeping co-op modes (including `M3AssertionTests.NoFriendlyFire_TheHammerTheCannonAndTheSlingshotHurtNoCarrier`) unchanged:

- [x] **FFA-001 (PR #133) — Mode & Lobby pick (`m5.10`)**: added `RunMode.Ffa` (`Global` mode bit `16`), host-only `[I]` toggle in the Lobby locking `small_island` with no Postage Stamps and plate `"Free-for-All · mail cannon"`, phase flow `Generating -> 5 s countdown (Prep, Ready disabled) -> 8 min match (Delivery) -> Results -> Lobby`, `Restart to Lobby` support, and `RunModes` capability helpers turning off mail spawning/delivery, quota, wallet/gold, PO shop, raids, run events, Payday, and Postal Rank XP (`RunModeTests`, `ProfileTests`, `CodecTests`, `WireGoldenTests`, plus Practice playtest floor preservation).
- [x] **FFA-002 (PR #134) — Player combat, Small Package pickups & fast respawn**: enabled FFA player-vs-player damage (Package Cannon 40 AoE with player touch/proximity detonation, Hammer 25, Slingshot 12 at current values; no self-damage; spawn protection blocks damage/fuse and ends on dealing damage), 12 deterministic spread-out Small Package ammo pickups (`ffaPickupCount = 12`, `ffaPickupAmmo = 3`, `ffaPickupRespawnSeconds = 15`), `ffaStartAmmo = 2` on match start and respawn, 3 s respawn (`ffaRespawnSeconds = 3`) at the precomputed FFA spawn farthest from living players (`PickFfaSpawn`), 2 s spawn protection (`ffaProtectionSeconds = 2`, no yard carry-over), and carried ammo cleared with no death bag (`SimWorld.Ffa.cs`, `FfaCombatTests`, `DeathBagFlowTests`).
- [x] **FFA-003 (PR #135) — Scoring, kill limit, sudden death, Results ranking & driver (`m5.11`)**: extended wire schema (`PlayerDied:+u32 killerPlayer`, `Results:+u32 winner`, `Global:+suddenDeath bit 32`); `OnFfaKnockout` / `EndFfaMatch` win on reaching `ffaKillLimit = 20` as sole leader, time-up sole leader win, 60 s sudden-death overtime (`ffaSuddenDeathSeconds = 60`) on a top-score tie where the next sole leader wins, or Draw (`Winner = EntityId.None`) if still tied; ranked Results lines (`WINNER` / `TIED`); added two-client `--ffa-shot` / `--ffa-guest` verification and screenshot driver (`FfaShotDriver.cs`, `FfaScoreTests`, `FfaFlowTests`).
- [x] **FFA-004 (PR #136) — FFA HUD, Tab/[I] split & trade kill**: widened FFA top-left plate (`FREE-FOR-ALL   MATCH mm:ss  ·  X / 20 kills`, `SUDDEN DEATH`, wallet/quota/tally hidden), kill feed naming killer/victim (`You`/`you`, suicide, environmental), Tab-held live scoreboard overlay during FFA match phases (`Prep` / `Delivery`) moving keyboard Inventory / Build catalog to `[I]` (gamepad `Y` unchanged), whole-second `KNOCKED OUT  ·  back in N` countdown handing off to `PROTECTED   ·   N s`, live client tally replaced by authoritative Results, and trade-kill credit (`ResolveFfaKiller`: an in-flight cannon shell still credits its owner even if the owner died or respawned before landing, unless disconnected/away; `LastAttacker` fallback still requires a living player; `FfaHudTests`, `TopCornerTests`, `FfaScoreTests`).
- [x] **FFA-005 (this PR, #137) — Docs, two-client driver check & Results tracker fixes**: hides the Post Office HP tracker (`HudText.PostOfficeTracker`) and bottom-right Postal Rank tracker (`HudText.RankTracker`) on the FFA Results screen only (both cached in `Hud.cs` with zero per-frame allocations; FFA Lobby and co-op modes/phases unchanged) and keeps the top-left gold readout hidden (`!RunModes.HasMailEconomy` / `HudText.Wallet`), adds unit tests in `FfaHudTests` covering all three across FFA and co-op modes, extends `FfaShotDriver` to assert and log `postOfficeTracker=hidden rank=hidden gold=hidden` on host and guest Results, and documents the epic across `design/drive/01-run-structure.md` §10 (including the two-client driver CLI), `05-combat.md` §8, `09-ui-and-ux.md` §2.13 & §4, and design choice **#243**.
- [x] **Key decisions**: Evan's decisions — separate mode picked by the host in the Lobby; weapon is the existing mail cannon; co-op unchanged including the M3 no-friendly-fire test; 40 damage per hit vs 100 HP; ammo from Small Package pickups; match ends at 20 kills or 8 min with ties going to sudden death; map Small Island. Lead's defaults — hammer (25) and Slingshot (12) damage players at current values; `ffaStartAmmo = 2` kept.
- [ ] **Known limit — mid-match reconnect kill tally**: a client that reconnects by account into an active FFA `Delivery` phase counts only kills seen after rejoining until `Results` arrives (when authoritative `PlayerResult.Kills` replaces the tally), because `Welcome` carries no per-player kill counts; fixing it needs protocol `m5.12`.

### 37. Perk choice mode (ML-50 part 1)

Optional host-authoritative **Perk choice** mode (OFF by default) where enemy perk drops reveal only their rarity on the ground and walking onto a drop opens a real-time per-player chooser listing every eligible perk of that exact rarity. With the toggle OFF, every existing drop, hash, event, and toast is unchanged.

- [x] **Host Lobby toggle & run state (`RunState.cs`, `SimWorld.cs`, `SimWorld.Run.cs`, `SimWorld.Perks.cs`, `ServerRuntime.cs`, `HudText.cs`, `InputActions.cs`, `PlayerInputController.cs`)**: added `SimSettings.PerkChoice` and `RunState.PerkChoice` (default `false`), `GlobalState.PerkChoice` (replicated on `Global` bit `64`; `ServerRuntime` tracks `Client.PerkChoiceSent` for immediate lobby replication), host-only Lobby request `RequestKind.SetPerkChoice` (`34`) bound to `[L]` (`InputActions.PerkChoice`), copied into `Run.PerkChoice` at run start and preserved across Restart to Lobby / next run. Updated Lobby host mode keys (`[P] practice · [O] daily · [I] FFA · [L] turn perk choice on` / `[L] turn perk choice off`) and world tracker plate (` · Perk choice`, or `Daily YYYY-MM-DD · Perk choice` on Daily seeds, and omitted in FFA where no perks drop); widened `Hud.TrackerWidth` from `330` px to `360` px (keeping every tracker row aligned, shifting the Build recipe bar clear at 720p, and sizing `TrackerRow` in `_Ready()` to avoid frame-0 overflow) so the longer `[L] turn perk choice on/off` keys line fits in every mode.
- [x] **Rarity-only drops, server-side eligibility & race/death/leave handling (`Enemy.cs`, `SimWorld.Perks.cs`, `SimWorld.Combat.cs`, `SimWorld.cs`, `SimRequest.cs`, `SimWorld.Requests.cs`, `SimEvents.cs`)**: `PerkDrop` carries `PerkDef? Perk` (`null` for choice drops), `PerkRarity Rarity`, `IsChoice`, and a per-seat `uint InRangeMask`. When `Run.PerkChoice` is ON, `SpawnPerkChoiceDrop` rolls only the drop's rarity on the deterministic `perks` RNG stream (same enemy/Mega/shift/Rank-4/pity/first-raid-wave rules, dropping nothing when no eligible perk exists) and emits `PerkDroppedEvent` with `Perk = PerkDroppedEvent.NoPerk` (`255`) + `Rarity`. `StepChoiceDrop` detects 0→1 pickup-range entry per living player in zero heap allocations per tick: if eligible perks exist via `CanChoosePerk` (reusing `InPool` + `PrerequisitesMet` + `CanTake`), it emits `PerkChoiceOfferEvent` to the picker; if none of that rarity are eligible, it emits `PerkPickupRefusedEvent` with `NoPerk` and leaves the drop for teammates. `RequestKind.ChoosePerk` (`35`) re-validates drop existence, choice flag, rarity match, `CanChoosePerk`, living/present player, and `LootPickupRange`, then grants via `Grant` (existing `PerkPickedEvent` + toast) and consumes the drop, or emits a refusal + `OpResult` leaving the drop intact. First valid confirm in deterministic tick/request order wins races; death (`DamagePlayer`), disconnect/removal (`ForgetPlayerInPerks`), despawn, or phase change clears range bits and rejects late confirms.
- [x] **Real-time chooser UI & rarity visuals (`PerkChooserPanel.cs`, `ClientWorld.cs`, `ClientRuntime.cs`, `CombatEffects.cs`, `PerkToast.cs`, `EventFeed.cs`, `SummaryDismissPolicy.cs`, `Hud.cs`, `MiniMapView.cs`, `MiniMapPanel.cs`, `GameScreen.cs`)**: choice drops render with rarity colour/beacon and floating label `COMMON PERK` / `UNCOMMON PERK` / `RARE PERK` (never exposing a perk id/name). Walking onto a choice drop opens the non-pausing `PerkChooserPanel` for the picking player only (mouse hover/click, `Up`/`Down`/`W`/`S` + `Enter`/`Space` + `1`–`9` + `Esc`, gamepad D-pad/left stick + `A`/`B`; hides crosshair and minimap while open; `Esc` closes chooser via `EscapeAction.ClosePerkChooser` before Pause). Auto-closes on `PerkDropGoneEvent`, `PerkPickedEvent` for the same drop, local death, disconnect, or leaving `Delivery`/`Payday`, and refreshes remaining options live if a teammate claims another perk while the chooser is open.
- [x] **Protocol (`m5.12`) & content hash**: prepended `"m5.12;Perk choice;Global:+perkChoice bit 64;Kinds:+setPerkChoice,+choosePerk;PerkDropped:+u8 rarity (perk=255 choice);Ev:+perkChoiceOffer;PerkChoiceOffer:u32 id,u8 rarity,u8 n,{u8 perk};"` to `Protocol.Schema` (protocol hash `ff3b736c` → `383051b3`); updated `GlobalCodec`, `EventCodec`, `WelcomeMsg.PerkDrops`, and wire goldens (`PerkDroppedEvent` `21:832917c1`, `Welcome` `514:4403d02e`, new `PerkChoiceOfferEvent` `9:f500782e`; all other 79 wire goldens unchanged). Content hash unchanged (`9707528c`).
- [x] **Tests & shot driver**: **969** `Sim.Tests` passed (**+12** new in `tests/Sim.Tests/PerkChoiceTests.cs`, including toggle-off parity matching pre-change golden digest `720aa21b`, Lobby toggle, rarity-only drop + pool exhaustion, exact-rarity `CanTake`/cap/`maxStacks`/exclusion/rank-pool/unique-team/prereq filtering, valid confirm, all rejection cases, cancel + re-offer, nothing-eligible refusal, same-tick & cross-tick races, death/leave/despawn, and 0 B/tick steady-state allocation check) and **460** `Net.Tests` passed (**+6** new in `tests/Net.Tests/PerkChoiceFlowTests.cs`, covering codec round-trips, Lobby sync, end-to-end rarity-only drop / picker-only chooser / cancel / confirm / late-join Welcome, nothing-eligible refusal, two-player race auto-close, and death/disconnect/despawn/`EscapeAction`). Added single- and two-client `--perk-choice-shot` / `--perk-choice-guest` driver (`src/App/PerkChoiceShotDriver.cs` + `Boot.cs`), verified headless in both single-client (`PERK CHOICE SHOTS OK`) and host+guest (`PERK CHOICE SHOTS OK` / `PERK CHOICE GUEST OK`) runs.
- [x] **Docs**: updated `design/drive/01-run-structure.md` (§2.5, §4.2), `10-content-tables.md` (§4.5), `09-ui-and-ux.md` (§2.2, §2.6, §2.10, §4), and design choice **#244**.

### 38. Perk codex (ML-50 part 2, Evan 2026-12-13)

Main Menu Perk codex screen reading every perk from `ContentDb.Perks` so players can browse the full pool grouped by rarity before starting a run:

- [x] **Godot-free model (`src/Client/Menu/PerkCodex.cs`)**: `PerkCodexEntry` (`Id`, `Name`, `Scope` `"Team"`/`"Personal"`, `Team`, `Description`, `MaxStacks`, `Rarity`), `PerkCodexGroup` (`Rarity`, `Title`, `Entries`), `PerkCodex.Build(ContentDb)` / `Build(IReadOnlyList<PerkDef>)` grouping by `PerkRarity` enum order (Common, Uncommon, Rare; omitting empty rarities) and sorting entries deterministically by Name (ordinal, case-insensitive) then Id, plus `StacksText` (`"Max stacks: N"`) and `CountText` (`"N perks"` / `"1 perk"`) helpers.
- [x] **Menu controller (`src/Client/Menu/MainMenuController.cs`)**: added `MainMenuView.Perks`, `OpenPerks()` (clears `StatusNotice`, sets view, fires `StateChanged`), and lazily cached `PerkCodexGroups` built once from `Content`; `Back()` and `HandleEscape()` return to Home.
- [x] **Main Menu UI (`src/Client/UI/MainMenuPanel.cs`)**: added secondary `"Perks"` button (`PerksButton`) on Home between Profile and Settings, and built `PerksView` once at `Setup` (zero per-frame allocations) inside the existing Main Menu card: `"PERKS"` heading, muted caption, vertical `ScrollContainer` (`PerksScroll`, `HorizontalScrollMode.Disabled`, `VerticalScrollMode.Auto`), rarity-coloured headers (`Palette.PerkRarity`) with perk counts, per-perk `MenuStyle.MakeInsetBox("PerkEntry_<id>")` entries showing rarity-coloured name, text-only scope badge (`TEAM` / `PERSONAL`), right-aligned `"Max stacks: N"`, and wrapped Cream description, plus pinned `"PerksBackButton"` outside the scroll.
- [x] **Verification & screenshot driver (`src/App/PerkCodexShotDriver.cs`, `src/App/Boot.cs`)**: opt-in `--menu --perk-codex-shot --shots=DIR` flag checks Home (`PerksButton`), opens Perks, asserts entry count and per-rarity counts against `ContentDb.Perks`, vertical scroll range (`MaxValue > Page`), entry/description right-edge bounds (no horizontal overflow), scrolls through 1/3, 2/3, and end, presses `PerksBackButton`, and verifies return to Home (`[perkcodex] PERKCODEX OK`).
- [x] **Client-only**: no protocol, balance, or content hash changes (`src/Sim`, `src/Server`, `content/` untouched).
- [x] **Tests (`tests/Net.Tests/PerkCodexTests.cs`)**: 6 xUnit tests covering full `ContentDb.Perks` coverage, determinism, rarity group order, case-insensitive name + id sort, field & helper formatting (including personal `long_legs` and team `express_lane` / `insured`), ContentDb-free synthetic input (omitting empty rarities and breaking name ties by id), and `MainMenuController` Perks navigation/Escape/StatusNotice/lazy caching.
- [x] **Docs**: `design/drive/09-ui-and-ux.md` §2.1 & §2.14, `design/drive/10-content-tables.md` §4 pointer, and design choice **#245**.

### 39. Perk rebalance: 100 stacks (ML-51)

Rebalanced every stackable perk (personal and team) to `maxStacks = 100` at ~1/10 of its previous per-stack strength so 10 stacks match prior single-stack power, kept rule/unlock perks at `maxStacks = 1`, added deterministic diminishing-returns curves and hard clamps in stat resolution, enabled team perk stacking, and switched the 5-personal cap to count distinct personal perks:

- [x] **Content rebalance (`content/perks/perks.json`, `src/Sim/Content/ContentDb.cs`)**: set `maxStacks = 100` and ~1/10 per-stack values with updated per-stack descriptions across all 19 stackable perks (6 personal: `long_legs`, `big_pockets`, `quick_hands`, `strong_back`, `bike_courier`, `postal_sprint`; 13 team: `express_lane`, `greased_inserters`, `bulk_depot`, `postmasters_eye`, `union_rep`, `stamp_collector`, `fragile_handling`, `bulk_mailer`, `second_district`, `early_warning`, `union_muscle`, `reinforced`, `hot_barrels`). Kept all 10 rule-changing / on-off unlock perks at `maxStacks = 1` with full effect (`bunny_hop`, `second_wind`, `local_knowledge`, `extra_labels`, `presort`, `shared_build`, `forecast_desk`, `grace_period`, `priority_post`, `insured`). Removed the `team && maxStacks > 1` rejection in `ContentDb.cs`. Content hash updated `9707528c` → `cadfa0fb`; before/after table written to `/workspace/repos/logs/perk-rebalance/perk-table.md`.
- [x] **Deterministic stat curves & clamps (`src/Sim/Perks/StatCurves.cs`, `src/Sim/Perks/StatSheet.cs`, `src/Sim/SimWorld.cs`, `src/Sim/SimWorld.Requests.cs`, `src/Sim/Inventory/GridContainer.cs`)**: `StatSheet` accumulates linear multiplier deltas and adders in exact integer millionths (zero float32 ULP drift across 10/100 stacks, 0 B/tick allocated) and resolves through `StatCurves.Resolve` identically on server and client. C¹ soft-cap curves keep 1..10 stacks exact and smoothly bound 100 stacks below finite ceilings/floors across all 13 upward multipliers (`PlayerSpeed` <2.5×, `BikeSpeed` <2.5×, `BeltSpeed` <4×, `InserterRate`/`SorterThroughput`/`PaperMailStack`/`MeleeDamage`/`ConstructHp`/`TurretDamage` <5×, `StorageRows` <2×, `PaperMailValue` <4×, `SpawnValue` <2.5×, `MeleeKnockback` <3.5×), 5 downward multipliers (`InsertHold` >0.30×, `WeightPenalty`/`MisdeliveryPenalty`/`MisdeliveryComplaint` >0.15×, `Quota` >0.50×), and 3 additive stats (`DeliveryBoost` <+0.90, `DeliveryBoostSeconds` <12 s, `RaidWarningSeconds` <+45 s), plus hard clamps on `InventoryRows`/`BikeCargoRows`/`DistrictsEarly` (`[0, 4]` via `FloorInt`), `SorterFilterSlots` (`[1, 3]`), `AirJumps` (`[0, 1]`), `LateValueRatio` (`[0, 1]`), `RespawnSeconds` (`≥ 1 s`), and combined `PlayerSpeed × (1 + DeliveryBoost)` (`≤ 3.0×`). Changed `GridContainer.MailStackMult` to `float` so `Bulk Mailer` scales smoothly from stack 1 (`+2` letters / `+4` postcards per stack). *(ML-51b: `StatCurves.MinDeliverIntervalTicks` adds a 2-tick server delivery-interval floor bounded by `max(1, floor(hold × TickRate))` so honest clients are never refused; 0/10/100 Quick Hands stacks → 9/3/2 ticks.)*
- [x] **Team stacking, distinct 5-personal cap, ground exclusion & pity (`src/Sim/Perks/PerkDef.cs`, `src/Sim/SimWorld.Perks.cs`, `src/Client/ClientWorld.cs`, `src/Client/HudText.cs`, `src/Client/Menu/PerkCodex.cs`, `src/App/SmokeDriver.cs`)**: `CanTake` / `CanChoosePerk` allow team perks to stack up to `maxStacks` (`PerkMaxed` at max for stackables, `PerkTaken` for `maxStacks = 1` rule team perks) and count distinct personal perks (`PerkDef.DistinctCount`, 0 B allocated via `stackalloc`) against `personalPerkCap = 5` so additional stacks of owned personal perks remain allowed even at 5/5 distinct. Replaced `GroundHasTeamPerk` with `TeamPerkMaxedWithGround` (`held + groundDrops >= maxStacks`), kept dry-kill drop pity (`perkPityStartKills = 6`, `+10%`/dry kill) as drop-frequency bad-luck protection, and retained zero-allocation empty-pool / empty-rarity safety guards for custom content. Fixed `ClientWorld.AddPerk` to apply stacked team perks (live and via `WelcomeMsg`) and updated `HudText` (`PerkChooserSubtitle` shows distinct `K/5`, `PerkChooserScopeTag` shows `Team (N/100)` / `Personal (N/100)`, toasts/feed show `xN` from stack 2, refusal notices distinguish maxed team perks). Protocol stays `m5.12` (wire format unchanged; `WelcomeMsg.Perks` is `List16`, `ExtraRows` is `u8` ≤ 20, construct HP is `u16` ≤ 3,840).
- [x] **Tests & goldens**: updated existing assertions & `ToggleOffParity` golden digest (`0x720aa21b` → `0x19b2257e`) and added **+7** Sim tests (`tests/Sim.Tests/PerkRebalanceTests.cs`, **976** Sim tests passing) and **+3** Net tests (`tests/Net.Tests/PerkRebalanceFlowTests.cs`, **469** Net tests passing), covering 1/10/100-stack math across every stat type, monotonicity & bounds of every clamp/curve up to 500 stacks, team stacking + on-ground exclusion only at max, distinct 5-personal cap, chooser eligibility at 99 vs 100 stacks, pity behaviour + exhaustion guard, 0 B/tick high-stack steady-state allocation, networked team-stacking + late-join `WelcomeMsg` sync, chooser HUD formatting, and codex text checks.
- [x] **Docs**: updated `design/drive/01-run-structure.md` (§2.5, §4.1–§4.2), `design/drive/10-content-tables.md` (§4.1–§4.6 including full curve/clamp table), `design/drive/09-ui-and-ux.md` (§2.10, §2.14), and design choice **#246**.

### 40. New shop weapons (ML-52 part 1, Evan 2026-12-13)

Four new data-driven shop weapons held in the hotbar (`LMB` fires the weapon, `RMB` keeps the mail cannon), tuned for both co-op raids and Free-for-All PvP (every new weapon has base FFA KO time ≥ the Package Cannon's 4.0 s), with personal perk stat hooks, protocol `m5.13`, pooled client VFX, tests, and two-client shot verification:

- [x] **Data-driven weapon schema & shop catalog (`content/items/tools.json`, `content/shop/shop.json`, `src/Sim/Content/Defs.cs`, `src/Sim/Content/ContentDb.cs`)**: added `WeaponKind` (`melee|hitscan|spread|boomerang`) and `WeaponDef` (`tool.weapon`, mutually exclusive with legacy `tool.shoots`) with full `ContentDb` validation (ranges, arcs, pellet counts, spread angles, pierce, boomerang speed/returns, existing non-tool ammo & `shotsPerAmmo`). Added four fixed-slot shop weapons tagged `["tool","weapon"]` (content hash `cadfa0fb` → `3777d339`): **Letter Opener** (`letter_opener`, melee stab, 10 co-op / 7 FFA dmg, 0.3 s, 1.8 m, 40° arc, `Stat.MeleeDamage`, ground-only, 120 ¢, shift 1), **Stamp Shooter** (`stamp_shooter`, hitscan, 6 co-op / 4 FFA dmg, 0.2 s, 20 m, 1 Stone = 10 shots because no Paper material exists, hits Balloons, 300 ¢, shift 2), **Bulk Mailer** (`bulk_mailer`, 5 deterministic hitscan pellets fanned evenly across 20° with zero RNG, 6 co-op / 4 FFA per pellet, 1.2 s, 12 m, 1 Stone = 2 volleys, hits Balloons, 450 ¢, shift 2), and **Boomerang Parcel** (`boomerang_parcel`, 18 m/s thrown piercing projectile, 20 co-op / 20 FFA dmg, 1.5 s cooldown + cannot re-throw while in flight, 18 m outward range, hits each target at most once per throw, reverses on solid tiles/constructs without construct damage, homes back to thrower, hits Balloons, no ammo, 400 ¢, shift 2).
- [x] **Deterministic server combat & FFA KO-time floor (`src/Sim/Run/WeaponRules.cs`, `src/Sim/SimWorld.Weapons.cs`, `src/Sim/SimWorld.Combat.cs`, `src/Sim/SimWorld.Slingshot.cs`, `src/Sim/SimWorld.Run.cs`, `src/Sim/Combat/Enemy.cs`, `src/Sim/Players/Player.cs`)**: zero-allocation per-tick simulation using preallocated `Player.WeaponLoaded`/`WeaponReadyTicks` arrays, fixed `RayHit[16]` scratch buffer, and pooled `Boomerang` instances (`MaxRecordedHits = 72`, 0 B/tick in steady state including active boomerang flight). Full lag-compensated rewind for melee/hitscan/spread, live projectile stepping for boomerangs, co-op friendly fire strictly off, and FFA PvP via `DamagePlayer(..., attacker: p)` (kill credit, no self-damage, protection respected and ended on hit). Base FFA KO times `(ceil(100 / damagePerAttack) - 1) × cooldown`: Letter Opener `4.2 s`, Stamp Shooter `4.8 s`, Bulk Mailer `4.8 s` (full 5-pellet volley = 20 dmg), Boomerang Parcel `6.0 s` (once per throw = 20 dmg), Slingshot `6.4 s` — all ≥ Package Cannon's `4.0 s`.
- [x] **Personal weapon perk hooks (`src/Sim/Perks/Stat.cs`, `src/Sim/Perks/StatCurves.cs`, `src/Sim/Run/SlingRules.cs`)**: appended `WeaponFireRate`, `AmmoEfficiency`, `WeaponPierce`, and `SpreadPellets` at the end of `Stat` as personal stats (`!Stats.IsTeam`), with deterministic ML-51-style curves/clamps (`WeaponFireRate` / `AmmoEfficiency` upward C¹ soft-cap `knee 0.50`, `maxBonus 3.00`, `< 4.00×`, cooldown ≥ 1 tick; `WeaponPierce` / `SpreadPellets` hard-clamped `[0, 5]` via `FloorInt`), wired into both new weapons and Slingshot while unused by current perk content so base stats stay unchanged.
- [x] **Wire protocol (`m5.13`) & pooled client visuals (`src/Sim/SimEvents.cs`, `src/Sim/Net/EventCodec.cs`, `src/Sim/Net/Messages.cs`, `src/Client/ClientRuntime.cs`, `src/Client/HudText.cs`, `src/Client/UI/Hud.cs`, `src/Client/UI/ShopPanel.cs`, `src/Client/Presentation/WeaponModels.cs`, `src/Client/Presentation/FirstPersonCamera.cs`, `src/Client/Presentation/CombatEffects.cs`)**: prepended `m5.13` to `Protocol.Schema` (protocol hash `5dca72f5` → `0682af4b`) adding `WeaponFiredEvent` (`38:a70898ba`) and `BoomerangEvent` (`23:a1d8ce7d`); all 81 prior wire goldens unchanged. Added distinct procedural held models (first-person and remote carriers, hiding Boomerang Parcel while in flight), pooled zero-steady-state-allocation VFX (silver stab streak + 40° arc, bright Stamp Shooter tracer + square postage-stamp impact flash, Bulk Mailer 5 envelope-white fan tracers + muzzle puff, spinning Boomerang Parcel flight mesh + trail), hotbar ammo badges, held-weapon HUD key hints, and 8 px minimum shop-tile name sizing so `"Boomerang Parcel"` renders unclipped.
- [x] **Tests & two-client shot driver (`tests/Sim.Tests/WeaponsTests.cs`, `tests/Net.Tests/WeaponsFlowTests.cs`, `tests/Sim.Tests/M3AssertionTests.cs`, `src/App/WeaponsShotDriver.cs`, `src/App/Boot.cs`)**: **989** `Sim.Tests` passed (**+13** in `WeaponsTests`, plus `M3AssertionTests.NoFriendlyFire_TheHammerTheCannonAndTheSlingshotHurtNoCarrier` extended to all four new weapons, content-driven FFA KO-time guard, 100-stack perk hook clamp checks, determinism, and 0 B/tick boomerang flight allocation check) and **472** `Net.Tests` passed (**+2** in `WeaponsFlowTests`, plus `WireGoldenTests` / `CodecTests` updates). Added `--weapons-shot` / `--weapons-guest` driver verified end-to-end via `/workspace/repos/logs/new-weapons/run-weapons-shot.sh` (`[weapons] WEAPONS OK` / `[weapons] WEAPONS GUEST OK`, exit `0`/`0`, 10 verified PNGs covering host + guest combat VFX and shift-2 ShopPanel).
- [x] **Docs**: updated `design/drive/05-combat.md` (§1.2, §8.1 including FFA KO-time math table), `10-content-tables.md` (§1.2, §3, §4.6), `08-data-schemas.md` (§2.1, §5), and design choice **#247**.
- [ ] **Known limit — legacy Hammer FFA KO time & mid-flight boomerang reconnect**: the pre-existing Hammer / Mail Bat (`25 dmg / 0.7 s = 2.1 s` FFA KO) predates the ≥ 4.0 s floor rule and is intentionally left unchanged; a client reconnecting mid-flight will not see an already-thrown boomerang's mesh until the next throw (it despawns within ≤ 2–5 s).

### 41. New perks (ML-52 part 2)

Added 10 new 100-stack perks to `content/perks/perks.json` (total `29 → 39`: `15` personal, `24` team; `17` Common, `14` Uncommon, `8` Rare; `29` stackable at `maxStacks = 100`, `10` rule/unlock at `maxStacks = 1`), covering all four PR #143 weapon stats plus fresh non-weapon utility/economy/mobility perks, with an in-sim FFA KO-time clamp enforcing the Package Cannon's 4.0 s floor even at max stacks:

- [x] **10 new perks (`content/perks/perks.json`, content hash `3777d339` → `a25eccb5`)**: **6 personal** — `quick_draw` (*Quick Draw*, Common, `WeaponFireRate` +5%/stack), `thrifty_stamps` (*Thrifty Stamps*, Common, `AmmoEfficiency` +5%/stack), `coffee_break` (*Coffee Break*, Common, `HealthRegen` +5%/stack), `scatter_shot` (*Scatter Shot*, Uncommon, `SpreadPellets` +0.1/stack, +1 pellet per 10 stacks, max +5), `field_mechanic` (*Field Mechanic*, Uncommon, `RepairSpeed` +5%/stack), `piercing_postage` (*Piercing Postage*, Rare, `WeaponPierce` +0.1/stack, +1 target per 10 stacks, max +5); **4 team** — `good_pr` (*Good PR*, Common, `ComplaintDecay` +5%/stack), `express_fleet` (*Express Fleet*, Uncommon, Rank 5 + `vehicleAny`, `VehicleRoadSpeed` +3% and `BoatSpeed` +3%/stack), `militia_drill` (*Militia Drill*, Rare, Rank 8, `MeleeDamage` +3% and `WeaponFireRate` +3%/stack for all carriers), `hazard_pay` (*Hazard Pay*, Rare, Rank 8, `LootCoins` +5%/stack). All 10 use verbatim `"per stack"` descriptions so Perk choice and Perk codex display them automatically with no duplicated rules.
- [x] **Appended stats, explicit `Stats.IsTeam`, & curves (`src/Sim/Perks/Stat.cs`, `src/Sim/Perks/StatCurves.cs`, `src/Sim/SimWorld.Combat.cs`, `src/Sim/SimWorld.Repair.cs`)**: appended `HealthRegen` (41, personal), `RepairSpeed` (42, personal), and `LootCoins` (43, team) at the end of `Stat` without shifting existing ordinals, and replaced the ordinal range check in `Stats.IsTeam(Stat)` with an explicit `switch` over all 25 team stats. Added upward C¹ soft-cap curves for `HealthRegen`, `RepairSpeed`, `LootCoins`, `ComplaintDecay` (`knee 0.50`, `maxBonus 3.00`, `< 4.00×`, 10 stk `1.500×`, 100 stk `3.107×`) and `VehicleRoadSpeed`, `BoatSpeed` (`knee 0.30`, `maxBonus 0.80`, `< 1.80×`, 10 stk `1.300×`, 100 stk `1.722×`), keeping downward stamp/event multipliers (`postal_audit` ×0.5, `no_roads` ×0.6, `fog` ×0.7) exact multiplicatively. Wired `HealthRegen` in `StepHealth`, `RepairSpeed` in `StepRepair`, and `LootCoins` in `DropLoot` (clamped `0..ushort.MaxValue`).
- [x] **In-sim FFA KO-time clamp (`src/Sim/Run/WeaponRules.cs`, `src/Sim/SimWorld.Weapons.cs`, `src/Sim/SimWorld.Slingshot.cs`, `src/Sim/SimWorld.Combat.cs`)**: added `WeaponRules.FfaMinKoSeconds = 4.0f` and `WeaponRules.ClampFfaPerHitDamage(rawPerHitDamage, cooldownTicks, pellets, playerHp, minKoSeconds)` using exact integer ceiling division (`intervals = (minKoTicks + cd - 1u) / cd`) so both discrete `(ceil(100 / attackDmg) - 1) × cd` and continuous `100 / (attackDmg / cd)` stay `>= 4.0 s` across every weapon in `RunMode.Ffa` even with 100 stacks of every damage/rate/pellet perk (down to the 1-tick cooldown floor) and zero per-tick heap allocations. Base FFA weapon damages sit strictly under the ceiling and are untouched; co-op enemy combat is untouched. Legacy Hammer (`25 dmg / 0.7 s = 2.1 s` base, documented known limit) is capped at `<= _combat.HammerDamage` (`25`) in FFA so `Union Muscle` / `Militia Drill` cannot make FFA less safe while keeping existing FFA hammer tests intact.
- [x] **Wire protocol unchanged (`m5.13`)**: all 39 perks fit the `u8` wire index (`0..38 < 255`); server-authoritative stats and FFA clamping need no new packet fields, and `VehicleRoadSpeed` / `BoatSpeed` / PR #143 weapon stats already sync via `ClientWorld.LocalStat`. All 83 `WireGoldenTests` are unchanged; `Protocol.Hash(content)` guards handshake parity via content hash `a25eccb5`.
- [x] **Tests & goldens**: **1,003** `Sim.Tests` passed (**+9** new in `tests/Sim.Tests/NewPerksTests.cs`, plus `WeaponsTests.EveryContentWeaponWithFfaDamage_HasEffectiveKoTimeAtLeastThePackageCannons` extended to max-stacked perk combinations) and **474** `Net.Tests` passed (**+2** new in `tests/Net.Tests/NewPerksFlowTests.cs`), covering stacking math at 1/10/100 stacks, monotonicity & bounds up to 500 stacks, explicit `Stats.IsTeam`, live sim integration for weapon and non-weapon perks, team perk fan-out & stacking, live FFA duel KO-time proofs (all 5 weapons + wall-bounce Boomerang + legacy Hammer cap + unclamped co-op), 0 B/tick steady-state allocation, Perk codex entries (`39/39`), and end-to-end Perk choice sync. Deliberately updated pool-dependent expectations in `PerkTests.cs` (`29 → 39` perks, `9 → 15` personal, `19 → 29` stackables), `PerkChoiceTests.cs` (`ToggleOffParity` digest `0x19b2257e` → `0xdbe490d1`, `TeamPerks` `6 → 7`, `HostPerks` `3 → 2`; rank-1 Rare & Uncommon lists), and `PerkChoiceFlowTests.cs` (Bob's Rare offers `["postal_sprint"]` → `["postal_sprint", "piercing_postage"]`).
- [x] **Docs & perk table**: updated `design/drive/10-content-tables.md` (§4, §4.1–§4.4, §4.6), `design/drive/01-run-structure.md` (§2.5, §4.1–§4.2), `design/drive/05-combat.md` (§8.1), design choice **#248**, and wrote the before/after perk table to `/workspace/repos/logs/new-perks/perk-table.md`.
- [ ] **Known limits**: legacy Hammer keeps its pre-existing `2.1 s` base FFA KO time (capped at `<= 25` dmg in FFA so perks never accelerate it); `PerkDef.Prerequisites` has no `weaponAny` field, so personal weapon perks can appear before a player buys a specific weapon (all four also work cleanly with Slingshot or the first weapon bought, except `Scatter Shot` which applies to spread weapons like Bulk Mailer).
### 42. Fewer, stronger perks (balance experiments, 2026-12-31)

About 40% of the perk drops, each worth 2.5× as much, and the player picks. From simulated runs of the options (findings linked in `design/drive/SOURCE.md`).

- [x] **Drops (`content/enemies/enemies.json`, `content/balance.json`)**: every enemy's perk chance × 0.6 (raider 5% → 3%, giant 25% → 15%, tank 50% → 30%), `megaPerkChanceBonus` 0.35 → 0.15, `perkPityStepChance` 0.10 → 0 (the pity code stays for content that sets a step). One guaranteed drop per player in the first raid wave is unchanged.
- [x] **Strength (`content/perks/perks.json`)**: every 100-stack perk is 2.5× stronger per stack (4 stacks now give what 10 gave) with the same caps, except Hot Barrels, which already carries turret builds.
- [x] **Unlocks**: `union_muscle`, `militia_drill` and `hot_barrels` from Rank 1, so a new player can find fighting perks. The profile's "defense" pool is therefore open from Rank 1 and Rank 8's Results card no longer announces it.
- [x] **Perk choice ON by default** for hosted games (`Boot` → `GameSession`) and the dedicated server; the host still turns it off with `[L]`. `SimSettings.PerkChoice` stays false, and bots, the smoke and `--playtest-perks` keep concrete drops.
- [x] **Protocol unchanged**; content hash `a25eccb5` → `0704bb6f`.
- [x] **Tests**: the numbers pinned to the old perks were updated; the pity test runs on content with a step set.

### 43. Exit bosses and enemy health growth (2026-12-31)

A way to win an endless run: beat a boss at shift 10, 15, 20, … and vote to cash out or keep playing.

- [x] **Sim (`src/Sim/SimWorld.Exits.cs`, `content/waves/waves.json` `exits`)**: the boss joins the first pulse of the shift's own raid, calls helpers at 2/3 and 1/3 health, speeds up at 1/3, and flees with the raid. `RunState.Exit`, `Player.ExitVote`, request `VoteExit`; leaving is `RunOutcome.Victory` with the exit's XP.
- [x] **Enemy health growth**: `ShiftSchedule.EnemyHpMult`, ×1.15 per shift after shift 10, applied in `SpawnEnemy`.
- [x] **Wire (`m5.14`)**: `BossEvent`, `Global` + exit, boss id and vote counts (42 → 47 B), request 36; content hash `0704bb6f` → `eb6253ee`.
- [x] **Client**: `BossBar`, boss banner and feed lines, the vote on the Payday card for host and guests (`[1]` / `[2]`), "YOU MADE IT OUT" Results.
- [x] **Screens**: `--exit-shot --solo --shots=DIR` (`src/App/ExitShotDriver.cs`) plays an exit shift through to the Results and saves five pictures.
- [x] **Tests**: `tests/Sim.Tests/ExitTests.cs`, `tests/Net.Tests/ExitFlowTests.cs`.
- [ ] **Known limits**: the bosses are Mega versions of the Giant and the Tank under placeholder names, without models, music or slam effects of their own. Bots do not vote, so a bot run keeps playing.

### 44. Music and sound (2026-12-31)

The game's first audio (doc 13): five songs that follow the shift, lead-ins that join them on the beat, and 53 sounds.

- [x] **Assets (`assets/audio/`, 9 `.ogg`, 68 `.wav`, about 17 MB with their import files)**: made by `tools/audio/` (Strudel patterns through FluidSynth; effects synthesised from scratch), one ledger row each. `*_loop.wav` have `edit/loop_mode=2` in their `.import`.
- [x] **Music (`src/Client/Audio/MusicDirector.cs`)**: `MusicInput.From(world)` reads the wanted song, the boss's part and what the clock brings next; `Update` answers with the next file, where in it to start, and when to let it up. Godot-free.
- [x] **Effects (`SoundDirector.cs`, `SoundTable.cs`)**: server events, refused requests, and per frame the player's health, mail count, steps, ride, nearest belt and the last seconds of the clock.
- [x] **Playback (`src/Client/Presentation/GameAudio.cs`, `default_bus_layout.tres`)**: owned by `Boot`; nothing on a headless client. `GameScreen.Pages` tells it when the bag, map or catalog turns over.
- [x] **Settings**: Music and Sound effects volumes beside Master (`musicVolume`, `effectsVolume` in `settings.json`; older files read as 100%).
- [x] **Credits (`src/Client/Menu/Credits.cs`, doc 09 §2.15)**: a Main Menu screen naming the FluidR3 SoundFont, the fonts and Godot, with the MIT texts.
- [x] **Tests**: `MusicDirectorTests`, `SoundDirectorTests` (every sound has its file and every file its sound), `SettingsTests`. Checked once in the engine by recording the Master bus through prep, delivery, a boss raid, payday and the next shift: every switch landed within 6 ms of its beat.
- [x] **Changing a sound (`tools/audio/README.md`)**: step-by-step instructions, and `tools/audio/make.sh`, which remakes only the named files, adds the ledger row and imports them. A test compares each song's length with its table row.
- [x] **Checks that listen (`--audio-check`, `src/App/AudioCheckDriver.cs`, in `tools/smoke.sh`)**: plays a short shift headless in real time, records the Music and Sfx buses and finds in them each song within 20 ms of its beat, the raid bell on its drums, a click, a page, a breaking wall and a belt; then listens through every song file for clipping, silence and level. `SoundDirectorTests` covers every event and every sound of the table, `SoundFileTests` every effect's loudness (BS.1770, against `levels.py`) and peak.
- [ ] **Not yet**: other players' footsteps and vehicles, a Lobby song, ambience (sea, birds), voices.

### 45. Test coverage of a pull request (2027-01-01)

Says which lines a change adds to `src/` that no unit, integration or play test runs. It never blocks a merge.

- [x] **Measuring (`tools/coverage/run.sh unit|integration|play`)**: Microsoft's `dotnet-coverage`, one Cobertura file per kind in `coverage-results/` (not committed). Godot loads the game's assemblies from memory, where the collector cannot see them, so `play` instruments them on disk, runs `tools/smoke.sh` and puts the plain ones back.
- [x] **Report (`tools/coverage/report.py`)**: the new lines tested, the untested blocks, and a table of every part of the game by kind of test. The play tests' own code is left out.
- [x] **CI (`.github/workflows/coverage.yml`)**: on every pull request, three measuring jobs and a report, apart from `ci.yml`, which still judges whether the tests pass.
- [x] **Tests (`tools/coverage/test_report.py`)**: run by the report job.

### 46. Shared PBR texture library and terrain PBR for rock, sand, and forest floor (GFX-010a, 2027-01-01)

First slice of Evan's 2027-01-01 PBR materials pass (`GFX-010`, PR 1 of 4; client-only, protocol `m5.14` and content hash `eb6253ee` unchanged).

- [x] **Shared PBR library (`src/Client/Meta/PbrConfig.cs`, `src/Client/Presentation/PbrMaterials.cs`)**: Godot-free `PbrRenderConfig` resolves `EffectiveGraphics` (`QualityTier`, `IsForwardPlus`, `ForceLow`, `TownPbrTextures`) into `PbrEnabled`, `HighDetail`, `UseTriplanarRock`, and `UseAntiTiling`. Session-cached `TerrainDetailSet` (2-texture albedo + RGBA detail) and reusable `PbrOrmSet` (3-texture albedo + normal + ORM scaffold for `GFX-010b–d`) loaders degrade cleanly to procedural parameters when any map is null. Weak-referenced `PbrMaterialRegistry` updates every live registered `ShaderMaterial` (`pbr_enabled`, `pbr_high_detail`) on runtime graphics changes and applies the current config to materials created afterwards.
- [x] **Packed 2-texture terrain & masonry (`src/Client/Presentation/Shaders.cs`, `WorldView.cs`, `IslandView.cs`)**: all six terrain layers (grass, dirt, cobblestone paths, cliff rock `cliff_side`, beach sand `coast_sand_01`, forest floor `forest_leaves_02`) packed into sRGB JPEG albedo + linear RGBA WebP detail map (`R=nx, G=ny, B=roughness, A=AO`, encoded with ImageMagick as lossy WebP at quality 100 with `webp:exact=true` and `webp:alpha-quality=100` for lossy VP8 RGB and bit-exact alpha/AO), keeping `GroundCode` at exactly **14** `sampler2D` uniforms with zero texture arrays. Rock (both PBR and Low/procedural) is strictly cliff-slope-gated (`TerrainCliffRock`: `1.0 - smoothstep(0.72, 0.8192, ng.y + n * 0.03)`, matching `IslandTerrain.CliffSlopeCm` = 140 cm / 2 m = 700‰ / ~35° `IsCliff`) rather than painting whole `Biome.Rocky` regions; non-cliff `Biome.Rocky` uplands blend patchy dirt over grass so trees never stand on rock, and client outer-island greenery (`IslandView.IslandGreenery`) skips >35° coastal cliff drop-offs. Forward+ High/Ultra uses `pow(abs(ng), vec3(4.0))` triplanar cliff rock and dual-rotated anti-tiling; Medium and Compatibility switch to single-tap dominant-axis rock projection and skip secondary anti-tiling samples while still displaying all six PBR surfaces; Low / `--low` / Cheap preserves the procedural fallback. `Shaders.StoneMasonry` migrates to `TriplanarDetailPbrCode` binding `paths_albedo.jpg` + `paths_detail.webp`.
- [x] **Settings & ledger (`GameSettings.cs`, `SettingsPanel.cs`, `assets/LICENSES.md`, `assets/README.md`)**: widened `TownPbrTextures` (with `PbrTextures` alias) to cover all PBR textures while keeping `"townPbrTextures"` in `settings.json`, relabelled the Settings toggle to `"PBR Textures"`, replaced the 9 removed separate terrain maps (6.57 MiB) with the 9 new/repacked files (10.12 MiB added, +3.55 MiB net vs `main`; 6.02 MiB / 6,307,283 bytes for the three new sets within the 8 MiB budget; 12.67 MiB across all six terrain source sets; imported GPU textures unchanged at 6.00 MiB new / 12.00 MiB total) in `assets/LICENSES.md`.
- [x] **Tests**: `tests/Net.Tests/PbrMaterialsTests.cs` and `tests/Net.Tests/SettingsTests.cs` cover tier/renderer/ForceLow resolution, legacy `"townPbrTextures"` persistence, live material updates and post-toggle creation, missing-texture fallback, `GroundCode` sampler count (14 `sampler2D`, no texture arrays), and cliff-slope-only rock gating (`TerrainCliffRock` + real Large/Small Island tree slope verification); `SmokeDriver.World.cs` checks all six packed terrain texture sets and live `GroundMaterial` `pbr_enabled`/`pbr_high_detail` updates inside Godot.

## How to build and check

See "Commands" at the bottom (filled in as the tooling lands).

## Design choices where the docs are silent or ambiguous

(Each entry: the question, then the choice.)

1. **Godot allows one C# script assembly per project; doc 07 lists Server / Client / App as separate
   modules.** Choice: `src/Sim`, `src/Server`, `src/Client` are plain class libraries with *no Godot
   references* (ServerRuntime, ClientRuntime, loopback transport, bot). Everything that needs Godot
   (ENet transports, Presentation, UI, Input, App) is compiled into the single root Godot project
   `PerformativeMail.csproj`, which references the three libraries. Folder layout still follows doc 07.
2. **Sim target framework.** Doc 07 says `netstandard2.1` for Sim and .NET 8 for the game. Sim is
   `netstandard2.1`; Server / Client / Godot project / tests are `net8.0`.
3. **M0 has no world generation (M1).** The test map is a hand-authored static file
   `content/maps/test_street.json`. Its `mapHash` (FNV-1a 64 of tile + address tables) stands in for
   `worldHash` and is checked at connect.
4. **Run state machine (doc 01 §1), replacing the old "always Delivery of shift 1" stand-in.**
   Implemented phases: Lobby → Prep → Delivery → Payday → next shift's Prep, or Results → Lobby.
   Not yet: Raid (M2); Generating came with choice 93. Draft came with the perks
   (choice 66); before them Payday went straight to the next Prep. Mail spawn budget per shift is still
   `quota(shift, n) × spawnOverhead`, as in ch. 01 §3. The details the docs leave open are choices
   25–36. `SimSettings.QuickStart` keeps the old behaviour for tests, soaks and bots that only care
   about the delivery loop: a run starts as soon as a player is present, Prep is skipped, Results
   returns to the Lobby by itself after `paydaySeconds`, and joining is allowed at any time.
5. **Where the transport interfaces live.** `IServerTransport` / `IClientTransport`, the message
   schemas and codecs are in `src/Sim/Net` (doc 07 lists `Net/` under Sim), so Server and Client only
   depend on Sim. `LoopbackHub` (src/Server/Transport) serves any number of in-process clients and
   doubles as the M0 network conditioner (delay in ticks, loss on the unreliable channel).
6. **Protocol hash.** FNV-1a 32 of a hand-maintained schema text in `Protocol.Schema` (one line per
   message layout) plus `ContentDb.ContentHash`. Changing a layout means changing that text.
7. **Snapshots are not delta-compressed yet.** Every snapshot carries all players (interest stub:
   everything global). Other players are quantised to 1 cm; the receiver's own movement state is sent
   as raw floats so prediction replays from exactly the server's state. The global block (wallet,
   complaint, quota progress) rides every 6th snapshot.
8. **Speed clamp (doc 06 §7).** The server simulates movement itself from inputs, so the clamp is on
   input consumption: a per-player credit refills at 1.15 inputs per tick (burst 4, max 3 per tick).
9. **Mail on a leaving player.** M0 has no death bags; a disconnecting player's mail returns to the
   Intake (or backlog) immediately instead of the 120 s freeze of doc 06 §6.
10. **Bot pathing.** `DeliveryBot` uses a breadth-first tile path (`TilePathfinder`, client side). The
    routing graph of doc 02 arrives with world generation in M1.
11. **Godot-free client logic.** The interact prompt and its requests (`InteractionController`), every
    HUD string (`HudText`) and the event feed (`EventFeed`) live in the plain `src/Client` library so
    xUnit covers them; the Godot nodes only draw them. `src/Client/{Presentation,UI,Input}` are
    excluded from that library and compiled into the root Godot project instead (choice 1).
12. **Namespace of the input layer.** The folder is `src/Client/Input` (doc 07) but the namespace is
    `PerformativeMail.Client.InputHandling`: a namespace ending in `.Input` would hide `Godot.Input`
    from every `PerformativeMail.Client.*` file.
13. **Input map.** The default bindings of doc 09 §4 are registered in code at boot
    (`InputActions.Register`), not serialized in `project.godot`; an action already present in the
    project is left alone, so rebinding can come later without a migration.
14. **How a delivery is aimed.** Doc 09 has a hold to insert. Rough loop: the stack in the *selected
    hotbar slot* is what a held E inserts (slot 1 is hands); F delivers every carried stack that
    matches the mailbox, hotbar then inventory, one per hold time. The prompt always shows the
    stack's address beside the mailbox's with ✓ or ✗ — a mismatch is never hidden, and never blocked.
15. **Intake UI.** The Intake is `view: "manifest"`: one row per (address, kind), a click quick-moves
    the oldest stack of that row. A container whose def has another `view` (the chest) is drawn as
    a grid beside the player's own; own containers are grids too (choice 43 for what the mouse does).
16. **Greybox visuals.** No art yet: boxes and capsules built in code from the `WorldMap`. A house,
    its mailbox, its manifest row and the stripe on its mail share one colour (`Palette`, by the
    destination's `variant`), as a readability aid on top of the printed address.
17. **Host loop and the smoke.** `GameSession` drives client then server from `_Process`. Real time
    uses the frame delta; the smoke sets `FixedTicksPerFrame` (3) so a run is the same every time and
    takes seconds. The bot decides at `ClientRuntime.TickStarting`. After the deliveries the smoke
    switches back to the frame clock for 1 s to check that path too.
18. **`.gdignore` in `design/` and `tests/`** keeps Godot from importing docs and test projects.
19. **First-person details (doc 00 only says "first-person").** Eye height 1.6 m; FOV 75°; pitch
    clamped to ±1.45 rad; the body yaw is the view yaw (movement is relative to it). Pitch is
    client-side only and is not sent to the server. "Hands" are reduced to the held mail item
    drawn in the lower right of the view; the local `PlayerView` has no meshes.
20. **What the interact ray can hit.** No physics engine is involved: each interactable has an
    axis-aligned `AimBox` (mailbox: 1 × 2 × 1 m around post, box and address plate; Intake: 2 m
    cube around the counter and its sign). The target is the nearest box the view ray hits, among
    interactables whose ground distance is within `interactRange` (the server's range check is
    unchanged). The ray may be `range + 1 m` long because the eyes are above the ground point the
    range is measured from. An open Intake stays targeted while in range (the mouse is on its panel).
21. **Spawn facing.** `postOffice.spawnLookAt` in the map file (default: centre of the first
    street) gives `SpawnYaw`; it is part of the map hash. Players spawn facing it.
22. **Match mark.** Drawn, not typed (see nit 2), plus the verdict in words at the start of the
    prompt line: `MATCH · Deliver …` / `WRONG ADDRESS · Deliver …`.
23. **Hotbar assist.** Mail picked up while no mail is selected becomes the selected slot, and when
    the selected stack is delivered the next mail slot is selected. Selecting "hands" by key is
    respected until one of those two things happens.
24. **UI scaling.** `window/stretch/mode = canvas_items`, aspect `expand`: the HUD is laid out for
    1280 × 720 and scales with the window (this also gives the headless smoke a real screen size).
25. **How a run ends (doc 01 has RunOver and Victory screens).** One `Results` phase plus a
    `RunOutcome` (`Victory` after shift 5's quota, `QuotaMissed` otherwise). Lobby and Results have
    no clock (`PhaseEndTick = 0`); Results waits for the host's Continue, which returns to the Lobby.
26. **Who is the host inside the sim.** The longest-connected player (`Player.JoinOrder`); if they
    leave, the role passes to the next one (on a listen server the process dies with the host
    anyway, so "the run ends when the host quits" needs no sim rule). Only the host may Start
    (Lobby) and Continue (Results). The host may start at any time — no "all ready or 10 s
    override" rule in the Lobby yet.
27. **Ready.** A per-player flag, settable in Lobby and Prep, cleared on every phase change. Prep
    ends early the moment every connected player is ready; in the Lobby it is only shown.
28. **Mailboxes outside Delivery.** A delivery request in any other phase is refused with
    `OpResult.WrongPhase`; carried mail simply stays carried into the next shift (deadlines apply).
29. **Joining.** Only in Lobby and Prep (`SimWorld.AcceptsPlayers`); later a Hello is rejected with
    `RejectReason.RunInProgress`. Doc 06's mid-run join / reconnect comes with ENet.
30. **Empty server.** If nobody is connected for `emptyServerGraceSeconds` (60) during a run, the
    run is abandoned straight to the Lobby without Results. Phases keep advancing meanwhile.
31. **Shift bonus.** +10 % (`zeroMisdeliveryBonus`) of the shift's earnings when it had no
    misdelivery and earned more than 0; paid into the wallet at Payday. It is *not* part of the
    quota check (the check uses the earnings at the end of Delivery) and counts toward the score.
32. **Quota timing.** The quota shown in Prep is a preview from the current player count; the
    binding quota is sampled when Delivery starts. Shift earnings reset when Prep starts.
33. **Score and XP.** Score = money earned over the run (stamps come later). XP per player =
    `xpPerShift` × shifts completed + `xpVictory` on a win + `xpPerDelivery` × max(1, team
    deliveries ÷ players) (doc 11's worked example), computed once at Results rather than at each
    Payday (doc 06) — the totals are the same.
34. **What resets between runs.** Wallet, complaint and counters; the Intake, every player's
    containers (mail only) and the backlog are cleared; the spawner's random streams restart, so
    the same seed deals the same mail again. Players are *not* moved back to the spawn pad (no
    respawn exists until world generation, and a teleport would show as a prediction error).
35. **How the client learns of it.** Ready is a bit in the per-player `flags` byte of snapshots;
    host and outcome ride the global block; `ShiftSummaryEvent` and `RunResultsEvent` are reliable
    events sent just before the `PhaseChangedEvent` that opens Payday / Results.
36. **Meta XP numbers** (`xpPerShift` 100, `xpVictory` 50, `xpPerDelivery` 5, `rankXpPerRank` 500)
    live in `balance.json`; doc 11 gives the formula but not a rank curve, so 500 XP per rank is a
    placeholder.
37. **Quick-move order.** Doc 03 §3.2 says auto-place tries "stack merges first, then unrotated,
    then rotated" but not how that combines with several target containers. Merges are tried in
    every target first; then each target in order (hotbar before inventory) is tried unrotated and
    rotated before the next one, so mail lands in the hotbar whenever it fits there at all.
38. **Manifest order.** Doc 03 §3.2 gives the manifest "one row per (address, kind)" and no order.
    Rows are in address order when the Intake is opened and then hold still: later arrivals for a
    new address are appended, an emptied row stays (greyed, not clickable) until the Intake is
    closed, except at the very end of the list where dropping it moves nothing.
39. **World label size.** Labels are world-sized from far away (a house number reads from across
    the map) and capped at 5 % of the screen height per line up close (36 px at 720p).
40. **MetaProfile, as far as it goes.** Doc 08 §3.8 gives the file shape and doc 07 §7.1 when it is
    written (every Payday, and Results). The rest is chosen here:
    - The profile is the *client's* (each player keeps their own file); the server only reports XP
      in `RunResults`, the client adds its own row to its profile. `profileId` is `local:<guid>`.
    - `stats.deliveries` / `misdeliveries` count the player's own events as they happen, so a
      Payday save already holds them; XP, runs, wins, best score and the `recentRuns` line are
      added once, at Results. A run abandoned before Results gives no XP (doc 01 §2: XP "at
      Results").
    - Rank = 1 + rankXp / `rankXpPerRank` (rank 1 at 0 XP).
    - `seedString` is the numeric seed until seeds can be typed (doc 01 §1 seed strings are not in
      yet); `date` is the local date.
    - `unlocks`, `cosmetics` and `settings` are written empty and not read back: nothing fills
      them yet.
    - A profile that cannot be parsed is renamed to `profile.json.bad` and a new one started,
      rather than overwritten. A failed save is kept in `ProfileTracker.SaveProblem` and retried
      at the next save; it never stops the game.
    - Writes go to `profile.json.tmp` and are moved over the file, so a crash mid-write cannot
      leave half a profile.
    - `--name=X` renames the profile; without it the stored name is used (first start: "Postie").
    - The smoke never touches the real profile: in memory by default, or the file given with
      `--profile=FILE` (which `tools/smoke.sh` points at a temp file and then checks for XP).

41. **Solo pause.** Doc 01 §1 gives the rule ("server tick freezes; a paused flag is replicated for
    UI") and doc 09 §2.12 the key (Esc opens the pause menu, which "pauses the server in solo").
    The rest is chosen here:
    - Only the host, and only while alone on the server (`OpResult.NotSolo` otherwise); any phase.
      A second player joining, or the host leaving, ends the pause.
    - A paused `SimWorld.Step` does nothing but answer pause requests: the tick counter stands, so
      every clock that is a tick (phase end, deadlines, the empty-server grace) stands with it.
      Other requests wait in the queue and are applied on the first tick after the resume.
    - The flag travels as a reliable `PausedChangedEvent` with the tick the server stands on; no
      snapshots are sent meanwhile. The client sets its clock to that tick, and neither predicts
      nor sends input while paused. A joining player needs no flag: their join ended the pause.
    - There is no pause menu yet, so the freed mouse is the menu: Esc lets the mouse go and (solo)
      pauses; Esc again, or a click into the window, takes the mouse back and resumes. With other
      players present Esc only frees the mouse. Losing window focus does not pause.
    - While paused the HUD shows PAUSED and "The clock is stopped · [Esc] resume", the interact
      prompt is hidden, and E / F / G do nothing.

42. **ENet (doc 06 §2), as far as M0 needs it.** The doc names the transport and its three channels;
    the rest is chosen here:
    - Godot's low-level `ENetConnection` / `ENetPacketPeer`, not the high-level multiplayer API: the
      game has its own messages, so ENet only carries bytes (`src/App/Net/EnetTransport.cs`, behind
      the same `IServerTransport` / `IClientTransport` as loopback).
    - A host is a listen server: its own client stays on loopback (doc 06 §1 "in-process"), remote
      clients come in over ENet, and `CompositeServerTransport` (Godot-free, unit-tested) puts both
      behind the one `ServerRuntime`.
    - Channel 0 is sent unreliable *sequenced* with `FlagUnreliableFragment`: ENet drops a late
      packet instead of delivering it out of order (the doc says "unordered"; both ends only ever
      want the newest input / snapshot), and a snapshot above the MTU is fragmented, not promoted
      to reliable. Channels 1 and 2 are reliable ordered.
    - Default UDP port 24565 (`GameSession.DefaultPort`); `--port=N` picks another, `--port=0` any
      free one, `--solo` does not listen. A host listens by default. If the port cannot be bound
      the host plays on alone with an error line — a busy port must not stop a solo game.
    - 16 ENet peers for 8 players, so a ninth client gets the "server full" answer instead of a
      timeout. A rejected client is disconnected with `PeerDisconnectLater`, so the reason arrives.
    - Both ends flush the socket at the end of every frame instead of waiting for the next poll
      (otherwise every message would sit for a frame).
    - `--join=ADDRESS[:PORT]` is the whole join UI until there is a menu (M1). Refused / no answer:
      a line in the window (headless: exit code 3). Host lost after joining (doc 06 §5): the world
      stands still under a HOST LOST banner; there is no main menu to return to yet. Reconnect and
      the 120 s freeze of a disconnected player are M1 scope and not done.
    - ENet's own timeouts (5–30 s) decide when a silent peer is gone.
    - `--bot` lets a `DeliveryBot` play the process's client (as host: `--wait-players=N` holds the
      run until N players are in the Lobby); `--quit-after=SECONDS` ends it with `BOT OK` /
      `BOT FAIL`. Bots keep their profile in memory. `tools/soak.sh` starts a host and N−1 guests
      this way — the soak over real sockets.

43. **Inventory screen: prediction and the mouse (doc 09 §2.5, doc 06 §4).** The docs give "shows
    at 60 % until confirmed, snaps back on refusal", drag, R to rotate and sort buttons; the rest
    is chosen here:
    - `ClientWorld.Containers` stay the *confirmed* mirrors (hash-checked on every version). The UI
      reads `ClientWorld.Hotbar / Inventory / OpenContainer`, which are predicted views: the mirror
      itself while nothing is pending, otherwise a clone with the pending requests replayed through
      the same `InventoryOps` the server runs. A refused request simply drops out of the replay —
      that is the snap-back. `Prediction.Revision` is the redraw key.
    - Predicted: Move, QuickMove, Sort. Not predicted: Deliver (the mailbox answers within the hold
      time anyway), open / close.
    - A predicted split needs an entry id the server has not given yet: it gets a private one from
      `0x8000_0000` up. Such a stack is shown but cannot be picked up or clicked until the server's
      delta names it.
    - No cursor container on the server. A drag is client-only state (`InventoryDrag`, Godot-free);
      the drop is exactly one `Move`. While dragging, `Aim` runs the server's rules on clones of
      the predicted views each time the cell, the rotation or the revision changes: the outline is
      green or red, and a red drop is not sent (a text notice says why in the hint line; no sound
      yet). The server still validates everything.
    - The stack is held by the cell it was grabbed at; over a different stack of the same kind the
      drop is a merge onto that stack.
    - Mouse: drag = move the whole stack; Ctrl / Cmd + drag = the bigger half ((n + 1) / 2); a
      press and release within 6 px = quick-move (as before; shift-click is not a separate
      gesture); R (`rotate` action) turns the dragged stack; right-click puts it back. The context
      menu of doc 09 is not done.
    - Sort buttons ("Sort by address", "Sort by size") on the Inventory and on an external grid.
      Not on the hotbar (its cells are the number keys) and not on the Intake (a manifest).
    - Closing the panel, or the dragged stack disappearing (someone else took it), ends the drag.
    - The test street has no chest; `SimWorld.AddWorldContainer("chest", x, z)` puts one down for
      the tests and the smoke. Placing storage in the world is M1 (building).

44. **How the M0 acceptance criteria (doc 12) are measured.** The doc gives the numbers, not the
    method:
    - *"8 clients (2 real, 6 bots) … for 10 min, hashes match on every version."* Eight bots: no
      test can supply the two real players. Held twice — in-process (`AcceptanceTests`, ten minutes
      of game time over the loopback wire with 33 ms each way and 2 % loss) and for ten real
      minutes as eight Godot processes over ENet (`tools/soak.sh 8 600`). "Every version" is
      literal: each container delta carries the server's hash of that version and the client
      compares its mirror after applying it (`ContainerVersionsVerified` / `ContainerDesyncs`).
    - *"Prediction error … 200 ms simulated latency with 5 % loss … below 10 cm RMS."* The error
      is the distance the predicted position jumps at a reconciliation, over every snapshot.
      "200 ms" is tested both as the round trip (100 ms each way) and as each direction. The
      conditioner (`LoopbackHub`) delays by whole ticks and drops unreliable packets in both
      directions; it has no jitter. *"No visible rubber-banding at 100 ms"* is held as: latency
      alone gives no correction at all (≤ 1 cm asserted, 0 measured). `TheMeasureSeesAServerSide
      Correction` shows the instrument is alive (a 1 m server-side shove reads as 1 m, once).
    - *"Server tick ≤ 2 ms with 8 players."* `ServerRuntime.TickTimes` (`TickStats`): wall time of
      a whole tick (network in, sim step, events and snapshots out), skipping the first 150 ticks
      (JIT). Judged: the mean and the 99th percentile. Printed but not judged: the worst single
      tick — one GC pause or a descheduled process is not the game's cost. Ticks over 5 ms are
      logged (`[server] slow tick …`, the first 40) with the split network in / sim / out and
      the GC pause time since the last one, so a slow tick can be told from a stalled machine.
      A bot host fails its soak if mean or p99 exceed 2 ms.
    - *"10 000 randomized ops."* Per seed, not in total; three seeds, see `ChestFuzzTests`.

45. **ContentValidator (doc 07 §6).** The rules live in `ContentDb.TryLoad` — the game refuses to
    boot on the same list — and `tools/ContentValidator` is the command around it: every problem
    on its own `error:` line, exit code 1 (2 for a wrong command line). One rule is the tool's
    own: a `.json` under `content/` that no loader read is an error (a misspelt file name would
    otherwise be silently ignored). Of doc 08 §5 only the rules for def types that exist are in
    (unique ids, references, `acceptedBy`, mix shares = 1 ± 0.001, positive grids); perks, waves,
    archetypes, recipes and buildings get theirs with their loaders. `tools/smoke.sh` runs the
    validator before the game; its tests sit in Sim.Tests.

46. **Scenery (the video's town dressing) and what is solid.** The map file still only has tiles,
    houses and mailboxes. Everything else the video shows on the street — trees, bushes, boulders,
    lamps, benches, fences, flowers — is placed by `Scenery.Generate` (Sim, no Godot) from a random
    stream seeded with the map hash, so the server, every client and the bot derive the same props
    and nothing is sent. Rules: nothing on a street tile or within reach of one, nothing in front
    of a door, a walkway or a mailbox, fences leave a gap at the walk and the mailbox.
    Trees, lamps, benches, boulders and fences are solid circles / capsules in
    `PlayerMovement.ResolveCollisions` (shared by the server and prediction); bushes by a house
    corner are solid too, flowers are not. A prop lower than the walker's feet is passed over, so
    a 0.95 m fence can be jumped (jump height 1.2 m). `WorldMap.IsNavBlocked` marks tiles a walker
    cannot cross; `TilePathfinder` moved from the client to `Sim/World` (the bot, the tests' walker
    and the enemies all use it).
47. **The look is built in code.** There are still no art assets: `MeshKit` makes rounded boxes,
    lumpy blobs and clumps with smooth normals ("remove the low poly"), `MeshBatch` turns each
    (mesh, material) pair into one MultiMesh, and five small shaders (ground, clapboard, shingles,
    foliage, water, sky) do the surfaces. The whole town is about 1.3 million triangles in ~120
    draw calls. Forward+ on a GPU; the same scene also runs in the Compatibility renderer (the
    screenshots under xvfb), which needed `limits/opengl/max_lights_per_object` raised to 32 because
    a whole-town MultiMesh is one "object" to its 8-light limit.
48. **`--low` and the smoke on a software renderer.** `WorldView.Cheap`: no lamp lights, shadows,
    glow, ambient occlusion or anti-aliasing, and `MeshKit.LowDetail` builds every shape from about
    a fifth of the triangles. On llvmpipe at 1280×720 that is 70 ms a frame instead of 560. The
    smoke turns it on by itself when the adapter is llvmpipe (otherwise its ENet step, which has
    a 10 s wall-clock limit, cannot finish); `--low` turns it on for a player with a weak GPU.
49. **`--lookdev=DIR`.** A tour of fixed viewpoints (street, house, Post Office, gate, harbour,
    from above, two at night) saved as PNGs, with the frame time printed — the way the look was
    compared with the reference frames. `--lookdev-views=name:ex,ey,ez:tx,ty,tz[:night];…` adds
    views of one's own.
50. **What the video adds to the docs' fight.** Doc 05 has health, the Mail Bat, raiders and the
    night raid; the video adds a stamina bar, coins flying out of the fallen, loot cards, a swarm
    of small red creatures and a horned giant. So: sprinting spends stamina (five blocks, 8 s of
    sprint, 5 s to refill; empty, a carrier walks until one block is back); the `swarmling` is an enemy of its own
    (video only, not in doc 05's table); loot coins go straight to the team wallet in cents but
    count for neither the shift's earnings, the quota nor the score (those stay "mail delivered").
    The hammer is doc 05's Mail Bat drawn as the video's stone-headed hammer.
51. **Weapons without slots.** Hammer on LMB / right trigger, mail cannon on RMB / left trigger,
    always at hand whatever the hotbar holds — the video shows no weapon slot and the hotbar is
    for mail. The viewmodel is drawn during a raid and for 4 s after an attack (the cannon for
    2.5 s after a shot), otherwise the hands are free for the held letter, which moved to the
    lower left of the view. The click that recaptures the mouse is not a swing. The cannon fires
    a Small Package out of the carrier's own mail (hotbar first, oldest first); the package is
    gone, with no misdelivery penalty and no complaint — the price is the delivery not made.
52. **Enemies on the wire.** The enemy list rides every second snapshot (10 Hz), 9 bytes an enemy
    (id, kind + mega, position, yaw, state, health in 255ths); clients draw them 5 ticks in the
    past between two samples. Everything else of the fight is a reliable event. A late joiner is
    told the enemies but not the loot already lying on the ground (it can still be taken).
53. **The raid.** Comes through the gate at the east end of the street, in the last part of
    Delivery on shifts 2–5; the sky follows its state (0.55 night at the warning, full night while
    it lasts). A Mega's body in the sim is capped at `WorldMap.WalkerReach` so it fits the paths;
    it is only drawn larger. Between phases `ClearCombat` removes enemies, shots and loot and puts
    downed carriers back on their feet; on the return to the Lobby the carriers' containers are
    emptied.
54. **Loot.** A bundle lies for 15 ticks before it can be taken (so the coins are seen to drop),
    then goes to the nearest living carrier within 2.5 m; items that do not fit stay on the
    ground and are tried again every second until the despawn. The card value of an item is its
    sell price; the most valuable card is the gold one; cards stay 4 s after the last pickup and
    kills within that time add to the cards on show.
55. **The HUD follows the video, not doc 09's first sketch.** (Its top centre is superseded by choice 168: the top left.) Top centre: quota bar (orange,
    green once met), the phase line, the clock bar (its full length is the longest time left seen
    in the phase). Bottom left: feed, weapons line (only while there is something to fight),
    health, stamina. Bottom right: plates for wallet, quota (rank in the Lobby), backlog and
    complaint, the delivery tally, the raid. The prompt row moved up to 62 % of the height to
    clear the loot cards. The feed folds a run of kills into one line ("You felled 3 Swarmlings").
    All characters, weapons and effects are procedural rounded shapes like the town (choice 47).
56. **Nit 8 asks whether the join snapshot can be spread out or made cheaper; it is already
    small.** Measured on a host with a guest joining 8 s in: the Welcome is 124 bytes; `HandleHello`
    takes 0.7 ms the first time (add the player 0.33, first ENet send 0.31). The 5.7–7.2 ms of
    "network in" were first-use costs: Godot making the C# wrapper of the first `ENetPacketPeer`
    (3.4 ms), the connect branch through the composite transport (2.1 ms), the first `GetPacket`
    (0.5 ms). Choice: nothing is spread out; the host pays these at boot. `EnetWarmUp` connects to
    the host's own port, sends a Hello with the wrong protocol hash and pumps the transport (not
    the world) until the refusal and the disconnect have come back: connect, receive, send and
    disconnect are then compiled, no player or player id is made, and the log is attached only
    afterwards. It costs one ENet connection id (real guests start at 2) and gives up after
    250 ms. `SimWarmUp` runs 90 ticks of a quick-start shift in a scratch world (about 20 ms at
    boot) for the same reason: the first Delivery tick was 7 ms, of which 2–4 ms GC. A slow tick
    that still shows up now and then on this box (e.g. 23 ms once, no game event near it) is the
    shared machine, not the game.
57. **Nit 9: where a placed chest lives.** Doc 04 has chests as buildings a player places (M2);
    until then the map file places them: `"chests": [{ "container", "at": [x, z], "yawDegrees" }]`,
    checked by the loader (a storage grid, not hand-carried; inside the map; not in a building
    tile; not on a street, which the tile paths need clear). Both ends know the chest from the map,
    so nothing new is replicated: it is a solid prop added after the grown scenery (the scenery's
    seed is `SceneryKey`, the hash of the ground alone, so adding a chest moves no tree), its
    container is made when the world is (ids right after the Intake's), and the Welcome carries
    the chests' container ids in map order (protocol `m1.3`; a count that differs from the map's
    is a map mismatch). Its things are the run's: it is emptied on the return to the Lobby like
    the pockets. The prompt needs the look (ray on a box a little larger than the model) and the
    client's 2.5 m; the mailbox wins when both are under the crosshair. The smoke also got a
    watchdog: a minute without a frame prints the stage and exits 3 (one run sat silent until the
    shell's 300 s timeout right after a build and did not do it again in 14 runs).
58. **Nit 10: the playtest flags are asked for by the client and granted by the server.** A flag
    on the command line would otherwise only reach a host. They are a byte in the Hello (protocol
    `m1.4`), kept on the player, and unknown bits are dropped; the server's log says who joined
    with what. No build is without them and no permission is asked: this is a co-op game among
    friends and the flags are for checking it, but they are off unless a player starts the game
    with them, and they end when that player leaves. *No timer*: while such a player is in the
    game the Delivery clock stands (the phase end, and a raid that has not begun, move one tick
    later every tick, so nothing else needs to know); the clients get `clockStopped` in the global
    block and freeze their own countdown; the host's go key, which does nothing in a running
    Delivery, ends a stopped one. Prep and Payday keep their clocks (they have a ready key and are
    short). *At a mailbox*: seat k (join order) gets the map's k-th destination; the player is put
    1.3 m in front of it on a free spot when joining and at every shift start, and at shift start
    gets three pieces of mail addressed to it (ids from 0xF0000000 up, outside the shift's own
    mail; delivered, they pay like any other). The client turns the camera to the box
    when the server says it parked the player (`PlayerParked`, to that player only).
59. **Nit 13: `--shift=N`, `--no-quota`, `--raid`.** Same road as nit 10: two more bits and a
    start-shift byte in the Hello (protocol `m1.5`), kept on the player, gone when the player
    leaves; `quotaWaived` joins `clockStopped` in the global block. *Shift*: a run starts at the
    highest shift any present player asked for (never past the last one); a tester who joins in
    the Prep of an earlier shift moves the run up to theirs, from that Prep's start; a shift
    under way is never replaced. Shifts skipped are not "completed": XP counts only quotas met.
    *No quota*: after a missed quota the next shift comes; after the last shift the run ends as
    ever, a victory only if that last quota was met. *Raid*: the warning comes on the shift's
    first tick and the raid 5 s later (`PlaytestMask.RaidNowSeconds`), in every Delivery while
    the tester is there, and at once (5 s) when they join a shift under way that has no raid
    yet. It is the shift's own raid (budget, kinds, six pulses 15 s apart), only early; shift 1
    has no budget, so it takes the first later shift that has one. It stays until the shift ends,
    like any raid, and `--playtest-no-timer` does not hold it back (the clock it stops is the
    shift's). With flags, `--smoke` plays the raid playtest instead of the full run, and wants
    exactly `--shift=2 --no-quota --raid`.
60. **Nit 11: free player ids are reused.** Decided yes: with at most eight players the number
    after the name is how people tell each other apart ("Player#2", the seat colour), and it
    should not creep up over an evening of joins. The id is now derived from the seat
    (`EntityClass.Player`, seat + 1) instead of a counter, so id, seat and colour always go
    together and no free-list is needed. What made the old rule safe was that an id never came
    back; so leaving now wipes every place the sim kept that id (queued requests, enemies'
    target and last-hit, shots in flight: a kill by a departed player's blow is nobody's), the
    client drops the player on `PlayerLeft` before any `PlayerJoined` (reliable, in order), and
    `PlayersView` rebuilds a view whose carrier object changed under the same id. Join order,
    not the id, still picks the next host. Other entity classes keep never-reused ids.
61. **The death bag (first of the M1 list, section 3).** It goes first because the piece it
    completes (death and respawn) came in with the fight, and until now going down cost nothing.
    Doc 01 §2.2 says the "contents return to PO Intake", doc 11 says "mail returns to Intake";
    doc 03 §3.3 says a despawn must never lose mail. What the docs leave open, and what was
    chosen:
    - *What is in it*: hotbar and inventory, every stack in the cell it had (the bag is the 8×4
      `death_bag` of doc 03 §3.1: row 0 the hotbar, rows 1–2 the inventory). Empty pockets drop
      no bag. A carrier may have several bags lying about; the tracker shows the one with the
      least time left.
    - *Who may open it*: anyone in reach, the owner too once they are up; it is a container like
      a chest, so things can also be put in. Emptied, it is gone at once. Someone who is down
      gets no interact prompt at all.
    - *When the 30 s are up* (`deathBagDespawnSeconds`; respawn is 10 s, so about 20 s to get
      back): mail goes to the Intake (to the backlog if that is full), everything else to the
      owner's inventory, then hotbar. What does not fit there, or has no owner any more, is
      lost: the Intake is for mail, and a bag nobody fetched should cost something. A phase
      boundary returns every bag the same way (`ClearCombat`), so no bag outlives its shift.
    - *Leavers*: leaving the game still sends carried mail straight back to the Intake, as
      before, and drops no bag; a bag the leaver had already dropped stays as "an unclaimed
      bag" (nobody's, so whoever takes the reused id inherits nothing of it). Doc 06's
      "the body drops a death bag" after the 120 s disconnect grace came with that grace
      (choice 65): only a leave in the Lobby is still a plain leave.
    - *Not yet*: the `second_wind` perk (no perks yet), the "+ overflow" of doc 03 (the pockets
      are 24 cells, the bag has 32), vehicles dropping a bag.
    - *Wire*: `BagDropped` (container, owner, place, despawn tick) and `BagGone` (returned or
      emptied, how much mail went back); the Welcome lists the bags lying about. The client
      takes a bag off its list only after the feed has heard `BagGone`, so the line can still
      say whose it was. The countdown on the HUD is the despawn tick against the server clock.

62. **Nits 14 and 15: which world labels are drawn.** The docs have no rule for world labels
    (doc 09 only lists the HUD). Chosen: one pass a frame over all `SizedLabel3D`s
    (`LabelDeclutterer`): each has a box on the screen (its capped height, its text's width, 6 px
    of air), a distance fade and a rank; by rank, then nearest first, a label is drawn unless it
    has faded out, lies on the HUD's keep-clear boxes or on a label already drawn. The distances
    follow what each label is for: the address on a mailbox is for the last steps to it (the
    prompt names it too), the number over a house is what is read from down the street, and
    beyond half the street nothing is worth reading. The ring in the middle is not kept clear:
    the address of the mailbox one looks at stands right over it. The top of the HUD got a plate
    (as the trackers have) instead of more outline: the sky behind it goes from white sun to
    night, and outlined text alone lost against both the bar and the world.

63. **Nit 17: who the raiders go for, and where they stand otherwise.** Doc 05 §2 gives every
    enemy an `aggroRange` and says "nearest valid target within aggroRange, re-evaluated every
    0.5 s"; the code had ignored the range, which is what made the whole wave walk to the pad.
    Doc 05 §5 has the raid's real objective — the Post Office with HP, sieged — but that is an
    M2 line (PO HP, repair, the run lost with the PO); until then the docs do not say what a
    raider with no target does. Chosen:
    - *The line.* They walk to a line across the street, `raidStandoffMetres` (19) from the
      pad on the gate's side, and hold it in ranks, facing the Post Office. 19 m keeps the pad
      (and the Intake, 3.6 m from it) outside every aggro range in the content (15 m at most),
      and leaves the first mailboxes (x 24) on the carriers' side of the line: a delivery run
      down the street is what crosses it. When the PO gets HP the same line is where the siege
      starts from.
    - *The leash* is measured from where the raider last had its target in range, not from
      where it is now: a raider on its way round a house walks away from its target for a
      while (`RaidersFindTheirWayAroundAHouse` caught that) and must not lose it there.
    - *Provoked.* Without it the line would be a shooting gallery from 16 m: a raider that is
      hit goes for whoever hit it for `enemyProvokedSeconds` (6), from any distance.
    - *Protection* rather than a sanctuary: a no-raider zone round the pad was rejected because
      a carrier could fight from inside it for free. 5 s of not being hurt or targeted, gone
      with their own first blow, is the usual rule and has no such corner. It is on the
      snapshot (one flag bit per player) so that the HUD's banner is the server's word.
    - *Four at a time.* `maxAttackersPerCarrier` (4): the nearest four close in, the others
      stand `attackerWaitMetres` (4) off. It keeps the view clear and makes a wave of fifteen
      survivable for one carrier with a hammer, which the playtest said it was not. Rejected:
      pushing bodies apart harder (giants then bulldoze the others onto the carrier).

64. **Nit 18: `--playtest-package`.** The nit offered two roads (a flag of its own, or making
    `--playtest-mailbox` work with `--raid`); both are true now, and the flag of its own is the
    one to use, because the mailbox flag also moves the player and hands out letters, which the
    cannon cannot fire. Chosen: *four* packages, not one — one shot every two seconds is over
    too soon to judge the cannon by, and four still leave most of the pockets free (three lie
    in the hotbar, one in the inventory). *Topped up*, not handed out: at every shift's start
    and on standing up (the ones carried lie in the bag where the carrier fell, and the point of
    the flag is not to have to walk for ammunition), never above four. They are real mail with
    an address (the mailbox of the player's seat if it takes packages), so delivering one pays
    as any package does — as the mailbox flag's letters do. Nothing in the Lobby or Prep: there
    is no mail outside a shift (doc 01 §1).

65. **The 120 s disconnect grace.** Doc 06 §6 has the rule in four sentences (frozen and
    invulnerable for 120 s, inventory on the body, the same account id resumes, otherwise a
    death bag; the player count for scaling drops at the next Delivery start). What they leave
    open, and what was chosen:
    - *Which disconnects.* Every one outside the Lobby, a clean quit too: the transport does not
      tell a quit from a pulled cable, and somebody who quit by mistake wants the same two
      minutes. In the Lobby there is no run to come back to, so a leave is a leave. `--quick`
      servers follow the same rule.
    - *Away means*: stepped with an empty input (they come to rest, they do not hang in the
      air), not hurt, not targeted (a raider that had them lets go), no loot picked up, the
      chest they had open closed, what they had asked for forgotten, not ready, their pause
      ended. One who was down still stands up at the pad on the respawn clock. The seat is
      held: a full server stays full.
    - *Who is counted.* Present players only for "everyone ready", the Prep hint, the quota
      preview and the head count taken at Delivery start. Within a shift nothing is recounted:
      the raid's budget now reads that shift-start count (it read the live list before, which
      the doc's last sentence forbids).
    - *Playtest flags* of one who is away rest (no stopped clock for an empty chair) and count
      again on their return; the Hello of the return applies them afresh.
    - *The host* is whoever has been present longest: the role passes on when the host goes
      away and is not taken back on return. With nobody present it stays where it was.
    - *Nobody present*: doc 01 §7's empty-server rule wins over the 120 s — after
      `emptyServerGraceSeconds` (60) the run is given up, the away players are removed without
      bags and the server is back in the Lobby. A dedicated server must not sit in a dead run.
    - *Pause*: only a server with exactly one seat taken pauses, so not while a seat is held.
    - *Not back in time*: the pockets become a death bag where they stood (nobody's — "an
      unclaimed bag" — with the usual 30 s; empty pockets leave none), then they are removed
      as any leaver. From then on the same account is a stranger and joins as one.
    - *Coming back*: the server looks the Hello's account up among the away players only, in
      any phase, before the join-in-progress rule; a stranger mid-Delivery is still turned
      away with `RunInProgress`, and so is an account that is present (two windows on one
      machine share a profile). In Payday or Results the returner is sent the summary or the
      results they missed. Input sequence numbers start afresh.
    - *The account id* is the FNV-64 of the profile's id (never 0; 0 means "none" and is never
      matched) until a platform gives a real one (doc 06 §2, Steam, is M3). It is what the
      client says it is: on a listen server among friends that is enough, and it is not
      authentication. A new profile is now written to disk at once, so that the id of the
      first session is the id of the second.
    - *What a mid-shift Welcome must carry.* Joining had only ever happened in the Lobby and in
      Prep; a returner can land in a raid. The Welcome gained the raid's start tick, their own
      respawn and protection ticks and the loot lying about; and since the Welcome travels on
      the bulk channel and events on the reliable one, the client now keeps events that
      overtake the Welcome and plays them after it (`WhatOvertakesTheWelcomeIsNotLost`).
    - *On screen*: "(away)" behind the name over their head; feed lines for away, back, and
      "did not come back" (against "left" for a Lobby leave); their bag reads "Bo's bag lies
      where they stood". No countdown over the head: the feed line says the two minutes once,
      and the name tag stays a name.
    - *Not yet*: a "reconnecting…" screen on the returner's side (they see the normal join),
      vehicles (doc 06: a driver who drops leaves the seat), authentication of the account.

66. **Perks and the Draft.** Doc 01 §2.5 and §4, doc 08 §2.9, doc 09 §2.10 and doc 10 §4 give
    the rules and the list. What they leave open, and what was chosen:
    - *Stats.* A closed `Stat` enum of 15 and a `StatSheet` (base × every multiplier + every
      addend); a perk is a list of modifiers on them and nothing else. A team stat can only be
      changed by a team perk. No rule flag and no recipe exists yet, so a perk naming either
      fails validation; the eleven perks in `content/perks` are those of doc 10's list that
      need no building, vehicle or shop.
    - *Rounding and floors.* What paper mail pays, what a misdelivery costs and the complaint
      it raises are rounded to whole numbers, a half away from zero, and never fall below 0;
      nor does the quota.
    - *Grace Period*: mail one shift late pays in full but still counts as late (the
      complaint stands).
    - *Union Rep* lowers the quota that is shown and that binds; the mail spawn budget is still
      worked out from the unmodified quota, so the perk makes the shift easier, not emptier.
    - *Prerequisites.* `shiftMin` is checked against the shift that comes after the Draft.
      `rankMin` above 1 is never met: the server is not told anybody's Postal Rank, so
      everyone counts as rank 1.
    - *Exclusions.* A team perk is checked against the team's perks and everybody's personal
      ones, a personal perk against the team's and the picker's own.
    - *Dealing.* Per card the rarity is rolled first (over the rarities that still have a
      candidate), then one perk of it with equal chance. A candidate is a perk somebody
      present could take and that does not conflict with a card already on the table. "Rare
      +5 per shift" is read as +5 × (coming shift − 2): nothing extra in the first Draft. With
      no candidate at all there is no Draft. The perks RNG stream starts afresh with every run.
    - *When.* After every Payday the run survives, except the last: doc 01's "Draft → Victory"
      would deal perks nobody can use. `Run.Shift` stays the shift just paid, and the HUD's
      phase line says so ("Shift 1 / 5   DRAFT 00:30"). `--quick` servers and
      `SimSettings.Draft = false` go from Payday straight to the next shift.
    - *Ending.* As soon as everybody present has chosen or has no open card; otherwise at 30 s
      the clock gives each of them the first card still open to them (the feed says "was
      given"). Who is away gets nothing; who comes back mid-Draft finds the table as it
      stands, in the Welcome. Whatever fight was left is cleared when the Draft begins.
    - *Taking a card*: keys 1–3, no mouse (the cursor is captured in play and the cards are
      three). While a card is open to you the keys are the cards' — the key of one that is
      not open does nothing — and once you have chosen they are the hotbar's again. You can
      walk about during the Draft.
    - *On the card* instead of doc 09's "teammate avatars": "Taken by Bo", "Taken for the team
      by you". There are no avatars.
    - *Where.* The panel stands in the middle of the view and draws over the crosshair ring;
      the Payday summary is gone by then. The "Perks" tracker plate took slot 4 of the right
      column (raid 5, bag 6).
    - *Not yet*: rerolls and the cap of five personal perks (doc 12: M4), the other perks of
      the list, a perks page outside the Draft (the tracker plate only counts them).

67. **Playtest issue (a): a name on the HUD is drawn under it.** Choice 62 leaves out any
    world label that would lie on the HUD. For a carrier's name that is the wrong answer in
    the one case where it happens — somebody standing right before you —, so name tags
    (`SizedLabel3D.Slides`) are moved down on the screen to under every HUD box in their way
    and take their room there (rank and distance decide as before who is drawn where two
    meet). The label itself stays over the head; only its text is drawn lower (`Label3D.Offset`).
    More than 240 px (`LabelDeclutter.MaxSlide`) and it is left out: its owner is in your face.
    Addresses, signs and house numbers are still left out rather than moved.

68. **Playtest issue (c): the mail cannon's fuse.** Doc 05 gives the cannon a blast radius and
    says nothing of what sets a package off. Touching a raider or a wall did; now it also goes
    off beside a raider: at the point of its flight nearest to one, if that is within
    `cannonFuseRadius` (1.2 m) of the raider's body. Not "on coming within 1.2 m" — that would
    go off in front of a pack and reach fewer of them, and at the muzzle if a raider stands
    close. With the 2 m blast, anything aimed within about 1.8 m of a raider hurts it; a
    package aimed 3.5 m wide flies on. Walls and range are as before.

69. **Playtest issue (d): what ends the protection, and the yard.** Choice 63 ended it with the
    carrier's first blow, landed or not. Now:
    - only a blow that takes health from a raider ends it (hammer or blast; the bags of loot
      are not raiders);
    - who was put back on their feet by the respawn timer stays protected past the 5 s for as
      long as they stay within `respawnYardMetres` (8 m) of the spawn pad **and** there is a
      raider anywhere. Leaving the yard after the 5 s ends it for good (coming back does not
      bring it back), as does the last raider's fall. Leaving it within the 5 s keeps the
      rest of the 5 s;
    - it cannot be used to fight from: the first blow that lands ends it, and a blow brings
      the raider over from anywhere (choice 63). It can be used to sit a raid out in the yard
      once fallen; the raid then waits on its line, and the shift clock runs.
    Nothing new on the wire: the snapshot's `protected` flag and `PlayerRespawned.protectedUntil`
    say it all, and the HUD reads "in the yard" from protected-with-no-seconds-left.

70. **Playtest issue (e): the wave budget.** Doc 05 §3.2's table (120 / 220 / 360 / 560) is
    written for a game with walls, turrets, a shop and perks to answer it with. None of the
    first three exists yet, and with hammer and cannon alone shift 3 was the wall the playtest
    hit. `baseBudget` is 120 / 150 / 185 / 225 until they do; the formula around it (players,
    complaint, the 0.8 for one or two) is the doc's. To be raised again when defences land —
    `RaidFightTests` is the measure: its bots must still get through. (Shifts 4 and 5 were
    raised with the defences in: design choice 141.)

71. **The shop.** Doc 01 §2.4 / §3.4, doc 08 §2.10, doc 09 §2.8 and doc 10 §3 give the list, the
    prices and "a grid of cards". What they leave open, and what was chosen:
    - *Where and when.* A counter of the Post Office (`postOffice.shop` in the map), reached
      like the Intake (server range 3 m). It serves in Prep and at Payday (doc 01: "Prep" and
      "Payday (+ shop)"); in the Lobby, Delivery, the Draft and Results a request is `WrongPhase`.
    - *A purchase* is one catalog entry: its stack, whole or not at all (`DoesNotFit` costs
      nothing). Consumables and tools go to the hotbar first, everything else to the inventory
      first. The buyer carries it; the money is the team's, and anybody may spend it.
    - *Selling* pays the item's `sellPrice` per unit into the wallet. It is team money but not
      shift earnings: the quota is met with mail. Mail cannot be sold. The validator refuses a
      catalog entry that costs less per unit than it sells back for.
    - *Specials.* Two a shift, rolled from the shop's own RNG stream when the shift begins, so
      Prep and that shift's Payday show the same two. A fixed entry on special is 20 % off
      (`shopSpecialDiscount`); a `rotating` entry (the First-Aid Kit) is only on the counter
      when it is a special, at its list price. An entry the team already owns, or one that is
      not yet unlocked (`fromShift`), is not put on special.
    - *Once per run.* Blueprint entries are bought once and are the team's until the run ends
      (`AlreadyOwned` after that); a late joiner gets the list in the Welcome. No blueprint is
      in the real catalog yet — there is nothing to build — but the rule is tested. Entry kinds
      `vehicle`, `hire` and `service` fail validation until the sim can honour them.
    - *Use.* Doc 09 §4 has no key for a consumable and both mouse buttons are weapons: Q (joypad
      B) uses the stack in the hand. Bandage: 50 HP at once; Berries: 25 HP over 5 s; refused at
      full health ("You are at full health" in the feed) and while down; works anywhere, in
      any phase.
    - *On screen.* The cards are the right side of the inventory screen, where an open
      container would be; the shop being open is the client's own state (the server only
      checks reach and phase per request), so opening it needs no round trip. Opening the shop
      shuts an open container and the other way round. The cards come down when the player is
      more than reach + 0.4 m away, goes down, or the phase closes the counter. While they are
      up the number keys are the cards' (1–9), not the hotbar's; a click on a card buys as
      well. A click on an own stack sells all of it, Ctrl+click one. More than six cards are
      laid out three abreast. At Payday the summary panel steps aside while the cards are up.
    - *The wallet is not predicted.* A card whose purchase is on its way is greyed ("On its
      way"); the server puts the global block into the very next snapshot whenever the wallet
      changed (it otherwise rides every sixth), so the cards follow within a tick or two.
    - *A closed counter still answers*: the prompt says when it serves, and a press on it is
      spent — it does not open the cards a moment later when the phase changes.
    - *Not yet*: the bike and the other vehicles, hires, services, the Tailor.

72. **Resource nodes and harvesting.** Doc 02 §3.9 has the generator scatter nodes by biome;
    the map is still the static test street (choice 3). What was chosen until it is not:
    - *The nodes are the scenery.* `content/nodes` tells which of the map's props give
      something, by kind and variant: every Tree wood; a Bush of variant 0 or 1 Fiber, of
      variant 2 Berries; a Boulder of variant 0 or 1 Stone, of variant 2 Iron Ore. No new
      roll, so the map hash and the look of the street are as before — and the bushes at the
      house corners can be picked. A node's id on the wire is its index in `map.Props`. Sand
      and the Shovel wait for a biome that has sand.
    - *A hit.* One request, one hit: the node loses a hit and its yield is in the pockets, or
      nothing happens (`Depleted`, `NeedsTool`, `DoesNotFit`, `OutOfRange` at more than reach
      + the prop's radius, `WrongPhase` outside Prep and Delivery, `TooFast` under a swing
      less 0.1 s). The slot of the hand rides the request — the server's idea of the held slot
      lags the scroll wheel. Berries go to the hotbar first, materials to the inventory first.
    - *Tools.* A node is `none` (hands), `optional` (hands give `handYield` of it: a tree half)
      or `required`. The tool is whatever item `harvests` the node's resource: Axe wood,
      Pickaxe stone and ore. Both are bought at the counter ($0.80, $1.00; doc 10's prices);
      the kits that would start with one are not in yet. No durability, and as a weapon (doc
      10: "melee 15") they wait for the weapon slots.
    - *Regrowth.* Bushes are full again when a shift begins (doc 02 §3.9: "Regrows in 1
      shift"); trees and rock stay as they were left until the run ends. A node worked out
      stays solid — stump, twig, rubble — so no path opens mid-run and no navigation changes
      *(amended by choice 227: a picked bush still stays solid on its own, but a bush under a
      standing belt is hidden, non-solid and unharvestable until the belt is removed or broken).*
    - *The key.* Doc 09 §2.4 names "harvest" among the interact prompts, so it is E, held: every
      0.6 s of holding is a swing, the hit lands at its end. The bar fills on while the last
      answer is on its way, but the next hit is not asked for before it is here. Nothing is
      predicted: the pockets and the node follow the server's answer.
    - *What is drawn.* The hammer's swing stands in for the tool (there are no tool models
      yet); the others see a hammer swing. Nodes are drawn by `NodesView` in one batch of their
      own, rebuilt when the set of worked-out nodes changes (twice a shift at most, plus once
      per node felled), not per hit.

73. **At Payday the shop comes to the carrier; the shop key is C** (playtest 25fbca5, issue a).
    Doc 01's phase table gives Payday 20 s and "Shop opens for a fixed window"; doc 09 §2.8
    puts the shop "at PO counter during Prep and Payday". Both cannot hold for a carrier whose
    shift ended at a mailbox 70 m away, so the phase table wins: at Payday `BuyOp` and `SellOp`
    ask for no reach (`ShopRules.ServesAnywhere`), in Prep the counter is a counter. The
    window was not widened: `paydaySeconds` is doc 11's 20, and a longer Payday is a longer
    wait for everybody who does not shop. The key: doc 09 §4 has none for the shop and gives B
    to Build mode, so it is **C** (the counter; D-pad up on a pad), an action of its own —
    `shop` — rather than a second meaning of E, which at Payday may well have a mailbox or the
    Intake under the crosshair. C toggles; E and Esc still close. The cards opened at Payday
    stay up while the carrier walks; they come down with the phase unless the carrier is at
    the counter when Prep begins.
74. **The counter's reach and aim are its own** (playtest 25fbca5, issue b). `shopRange` 4 m
    for the client, `serverShopRange` 4.5 m for the server (the same half metre of slack as
    `interactRange` 2.5 / `serverInteractRange` 3), measured as before from the map's `shop`
    point on the wall. Doc 09 §3.1's 2.5 m is the reach of a mailbox, a thing one walks up to;
    the counter is a place one stands before, and the farthest seat of the spawn pad is 3.5 m
    from it. The facing rule
    (`InteractionController.FacingCone`, 0.7 rad) applies to the Intake and to a serving shop
    counter only, and only when the view ray hits no interactable at all — so a chest, a bag,
    a mailbox or a node under the crosshair is never taken over by a counter beside it. A shut
    counter (Delivery, Lobby) answers "closed" to the crosshair only: nobody walking past the
    Post Office with mail in hand is told about the shop.
75. **Whose the mouse is; the Draft is a panel with cards to click** (playtest 25fbca5, issue
    c). Doc 09 §2.10 draws the Draft's cards and says nothing of how one is taken; the keys
    1–3 were the only way. A carrier fresh from the shop's clickable cards reaches for the
    pointer, so the Draft now frees it — only for who still has a card to take
    (`ClientWorld.ChoosingCard`); who has chosen, or was given a card by the clock, looks
    around again while the others think. Esc in the Draft sets the cards aside (they stay on
    screen, keys still work) rather than releasing the mouse a second way. Esc with nothing
    open still lets the mouse go — a solo host's pause, and in multiplayer the way to the
    desktop — but the HUD now says so, and the first click into the view only takes the mouse
    back. `MouseCapture` lives in `src/Client` without Godot so the rule has unit tests; the
    input node applies it every frame, which costs a property read.
76. **Panels are kept clear of the world's labels** (playtest 25fbca5, issue d). A panel's
    ground is translucent — the street stays in sight behind the cards — and a bright name
    tag, drawn without depth test to be seen through walls, shows through it as if it lay on
    top of the cards' text. Rather than making the panels opaque, the declutterer's keep-clear
    list (HUD plates, prompt, hint) takes the visible panels too; a tag there slides under the
    panel's edge or is left out, like under any plate.
77. **Building by hand.** Doc 04 §1 gives the grid (2 m tiles, one building a tile), the
    phases, the refund and "not on streets"; doc 08 §2.6 the building's fields. What was
    chosen where they stop:
    - *What a tile takes.* Open ground only (`BuildRules.CheckTile`): never a Street tile
      (`OnStreet` — the mail and the raid both need it, and the test street has one; superseded in
      part by choice 222: ground belts may run along a straight street, and by 236: ground belts may
      stand on any street tile in any direction); not a
      tile the tile paths already keep off (a house, a tree, a fence: `Blocked`); not a tile
      with a fixture that has to stay in reach (a mailbox, the Intake, the counter, a map
      chest, the pad and its eight seats); not onto a body (`Occupied`: a carrier's or a
      raider's circle touching the tile). Range is to the middle of the tile, `buildRange` 8 m
      for the client and `serverBuildRange` 8.5 m against the carrier's last ticks.
    - *The shape.* A wall is not a filled tile: two arms of `params.radius` (0.2 m) from the
      middle to the tile's edges along the way it was turned, and one more towards a
      neighbouring wall that runs at it, so an L or a T is shut without a corner piece. A
      single wall is walked round at its ends, where the next tile begins. A
      chest is the map chest's body (0.45 m, 0.8 m high: a jump clears it). For the raiders'
      tile paths every built tile is closed, whichever way the wall is turned.
    - *The refund scales with what is left.* floor(count × phase ratio × hp / maxHp): a wall
      at half its HP gives 1 Log in Prep, none in Delivery. Without it a wall about to fall
      would be pulled for full price under the raiders' hands. The refund has to fit the
      pockets (`DoesNotFit`, nothing happens), and a chest has to be empty (`NotEmpty`).
      Anybody takes down what anybody built: the base is the team's.
    - *Raiders and walls* (doc 05 §4 "structures take damage"). One rule: a raider walking at
      its target that is up against something built (within 0.3 m, ahead of it) stands and
      strikes it, its own damage every attackRate. Its path keeps off built tiles, so that
      only happens where there is no way round — then it takes the way there would be
      without the walls — or where its target stands right behind one. A blow aimed at a
      carrier with a wall on the line between them lands on the wall (chests are no cover).
      The hammer and the mail cannon are not stopped by walls yet. At 0 HP a construct is
      gone (ruins and rebuilding are doc 12's M3); a chest's contents lie in a bag that is
      nobody's, mail and all, with a death bag's time to live.
    - *From shift to shift.* What is built stands until the run is over; then it is cleared,
      chests with what was in them (a new run starts from the kit).
    - *Recipes.* `craftSeconds` has to be 0 and `produces` a building (doc 08 §2.7: no item
      crafting). `unlockShift` and `blueprint` are read and enforced (`RecipeLocked`,
      `NeedsBlueprint`); the two M1 recipes need neither.

78. **Build mode's keys and the ghost** (doc 09 §2.7 and §4). Doc 09 gives B, R, Q and "hold
    on a construct for 0.5 s" but no buttons for placing and taking down; the attack button
    builds and the alt button held takes down, since in Build mode the hammer and the cannon
    are put away (no swing, no shot). The number keys are the recipes while the mode is up,
    as they are the shop's cards at the counter. Placing is one click per construct: drag
    lines (doc 12's M2 "drag lines") wait for belts. The ghost follows the view ray down to
    the ground and is shown up to 14 m away even where the hands do not reach (8 m), red
    with "Too far away", so the player sees where they are pointing; looking up shows none.
    What is built in front of the ghost's tile is looked at instead (taking down, pipette).
    A built chest is opened by the interact key in or out of Build mode. The mode is not a
    panel: the view keeps the mouse and the carrier walks.

79. **Fortify, the first blueprint.** Doc 10 §3 has bp_defense unlock "Stone wall, spikes"
    from shift 2 at 300 ¢; doc 05 §4 gives the two buildings' HP, costs and what spikes do.
    Where they stop: a blueprint is not an item (it is the team's the moment it is bought,
    held in the shop's once-per-run set the server already had); the Spike Strip covers its
    whole tile, hurts a raider whose middle stands on the tile (its 15 HP a second in 1/30
    steps, the kill nobody's but whoever hit it last), is not struck by raiders (it is not in
    their way) and so never wears; it does not hurt carriers ("Turrets and spike strips do not
    damage players"); nothing else is built on its tile. The Stone Wall's "Wall Breaker damage
    reduced 50 %" waits for the Wall Breaker (no such raider yet). The smoke hands the host
    the two Iron Ingots for the strip: the run has no money for the shop's ten after the
    blueprint, and no refining (doc 03: there is none).

80. **Sand, the Shovel, and what the hand holds.** Doc 02 §3.2 puts sand on the Beach biome
    ("land tiles within 3 tiles of water"); the test street is still static (choice 3) and its
    water lies outside the map (`IslandView`), so the map names its beach itself: `beaches` in
    the map JSON, a strip in the south-west corner on the side of the harbour. It is laid
    before the streets, lots and the Post Office, so they stay what they are. The scenery key
    treats a beach tile as grass (and the map hash does not), so the street's trees and bushes
    stand where they stood; the grid's trees, bushes and boulders keep off the sand, which
    takes 6 of the 92 nodes away. Sand piles come from a stream of their own seeded by the map
    hash: 45 % of 4 m cells on the beach, kept a walker's width from the map's edge. A pile is
    solid but low (0.45 m × scale: a jump clears it), like a boulder for paths. Doc 10 gives
    the Shovel's price (90 ¢) and grid; its sell price is 22 ¢ (the other tools' 25 ¢ scaled).
    The shop has eleven cards now; the eleventh takes the key right of 0, minus. *The tool in
    the hand*: doc 10 §1.2 gives the tools melee damage, which waits for the weapon slots;
    until then a tool in the held slot is only drawn — in the hammer's place, swung by the
    same swing — so the hand shows what the carrier will harvest with. Mail and materials in
    the held slot are not drawn as tools (a letter is still the letter). The others learn the
    tool from one byte per player in the snapshot (item index + 1, 0 = none) rather than from
    the hotbar contents, which only their owner is sent.

81. **The Gate and the Alarm Post.** Doc 05 §4: a gate "opens for players and friendly
    vehicles; enemies treat as wall", an alarm post "extends raid warning by 15 s and marks
    enemies within 40 m on the map"; doc 11 §10: "+15 s per Alarm Post in range, max 45 s".
    Where they stop: *in range* is in range of the raiders' way in (the east end of the street,
    where they come from, `RaidRules.Gate`): a post is a lookout on the road the raid takes,
    and one by the Post Office rings nothing early — the build prompt says which before it is
    built. The 40 m of the doc's marking radius is the range for both. The cap is on the whole
    warning (with Early Warning's 20 s too), and never below what the perks alone give. The
    warning is the shift's when Delivery begins, moved by every post built or lost until the
    announcement; after that the clock stands. *Marks on the map*: there is no map screen yet
    (doc 09 §2.6 comes with M2's UI), so a marked raider wears a red mark over its head that
    shows through walls, and the raid tracker counts them. The gate is not drawn open by the
    sim: it opens on screen for a carrier near it; raiders never pass, so there is nothing to
    hold open. Friendly vehicles wait for the bike.
82. **The bike.** Doc 04 §3.1 gives 2x8, 8 / 5 m/s, one seat, "Land kit or shop 120 ¢", "no
    fuel; parked only, not carried"; doc 06 §3 "driving client predicts; server simulates and
    corrects"; doc 07 §5 a "2.5D arcade model (heading, speed, grip …)". Where they stop: the
    *road* is paved ground — the street's and the Post Office yard's tiles —, everything else
    is off road. The arcade model is a heading that follows the steer at a turn rate and a
    speed that comes up at an acceleration, with braking and rolling out; no grip, no slope
    (the map is flat). Riding is part of the rider's own movement state, so the prediction
    path is the players' own with no second one to keep in step; the server's +15 % input
    clamp holds for it as for walking. Getting on is a request (it moves the carrier onto the
    bike, the server's to say); getting off is the **jump key**, because a bike does not
    jump and E is the mailbox's and the chest's — so it is predicted like any step. Who gets
    off stands where the bike was; the bike is not solid (carriers and raiders pass it, as
    they pass a bag), so nobody is pushed off it. The pockets' weight does not slow a bike
    (it carries the load) and perks of walking speed do not speed it (Bike Courier will).
    *One for each carrier present*: one seat each, so a team of four buys at most four. The
    Land kit has no kits to come with yet (no Lobby choice), so the shop is the only way in.
    A bike's 150 HP is kept but nothing hurts it yet (doc 05 §2 targets constructs; the
    raiders' priority lists name no vehicles); deliveries and swings from the saddle are
    allowed — the rack is the bike's point.
83. **The generated town.** Doc 02 describes the whole island (300 × 300 tiles of fixed-point
    noise, biomes, settlement sites); doc 12 M1 asks for "all stages". What is built: the
    town's stages — street graph and lots, buildings and destinations, addresses, districts,
    the Post Office, validation, worldHash, client-side regeneration and the SeedViewer — on
    a town-sized grid (76–88 × 60 tiles, ~160 × 120 m); the island around it stays the
    backdrop the test street already has (flat in the sim, as the sim's ground is flat
    everywhere so far). The street graph is a main street, two back streets and cross
    streets: a grid with removed links (a cross street may reach one side only), no bent
    segments. Lots are 4 × 4 only (no 4 × 6, no corner landmarks, no apartments or PO Box
    Bank yet — those destination types come with the later shifts' content). A street is cut
    into segments at its crossings, each a `StreetDef` of its own with the street's name, so
    that a district can take whole segments ("following whole streets where possible");
    numbers run along the whole street. District growth orders the segments by distance from
    the Post Office along the streets (Manhattan, across-block weighted), closes a district at
    8–12 houses, at most five; district N unlocks at shift N. "Towns like the coast" is a
    beach along the south shore. The test street stays the default map (the smoke's checks
    are made for its layout); `--world=island` plays the generated town, and the smoke plays
    it with a bot.

84. **The island round the town.** Doc 02 §3.1 asks for layered fixed-point OpenSimplex2; the
    noise is value noise on an integer lattice with a smoothstep in 16.16 fixed point, four
    octaves (`FixedNoise`) — integer-only as the doc wants, simpler than simplex, and pinned by
    a test. The sim walks the town flat as before (`WorldMap.HeightAt` stays 0): the town grid
    is levelled to 1.5 m over the sea ("buildings auto-level" taken for the whole town site),
    and the relief is the island's round it, which nobody walks yet. Settlement placement is
    searched for (since the batch after 941ca96): the one town's grid goes to the best-scoring
    all-land site near the middle (doc 02 §3.3's flatness and coast, doc 02 §1's "PO near
    centre"); its candidates are placements of the town's fixed-size grid rather than flat
    regions of minTownTiles, as the grid is the town. "Towns like the coast" stays a bay cut
    from the south shore to the town's beach (shorter the nearer the coast the site is), so the
    beach of design choice 83 is a real shore and deep water lies within 200 m. Rocky
    ground inside the town is where the levelled-out natural ground would have stood above 60 %
    of the top (slope cannot make it rocky there). Forest is the top 30 % of a noise mask over
    the grassland, so the doc's "≥ 25 % of land" always holds. Driftwood on the beach and the
    marsh (Large Island) are not made. The resource minimums are counts of nodes on the town
    grid (the island outside it is scenery only), set under the least of 50 seeds.

85. **The routing graph and the map.** The graph is built from the `StreetDef`s, not from the
    tiles: a street is a straight 2-tile strip, its centre line an edge, and a point within
    2.5 m of another street's end or crossing is the same node — enough for the grid towns there
    are. Every map has one (the test street's is a single edge), so the map works on both. The
    map is the doc's first layer set without zoom, filter chips, pings or the route editor
    (they need pings, depots and NPC drivers): it shows the route of the mail in the hand,
    which is what a carrier wants of it now. It is drawn under the HUD (the clock, the plates,
    the hotbar and the feed stay on top) and does not take the mouse, so it can be kept up
    while walking. Doc 09 §4 gives the pad's View button for the map; here that button is the
    go key, so the map is on the D-pad's down.

86. **Starting kits.** Doc 03 §4.4's table is followed where the items exist: there is no
    Backpack yet (every kit's), no Rowboat blueprint (Sea), no pipes or pump (Pipes); those
    come with the systems they belong to. The Depot is not built yet, so the team's items go
    into the map's chest by the Post Office (into the host's pockets on a map without one).
    The rank is the profile's at connect time, sent in the Hello and trusted like the rest of
    the local profile (doc 01 §5.2 "starting kits are per player from their own profile"); a
    rank-up during the session opens the next kit from the next connect. Kits are a
    `SimSettings.StartingKits` switch the game turns on and tests leave off, so the many tests
    that count pockets and bikes stay as they were. K picks the kit (doc 09 §4 has no key;
    the doc's Lobby screen with per-player dropdowns comes with a Lobby screen of its own).

87. **The world in the Lobby.** The doc's lobby picks the archetype and the seed before
    "Generating"; here the world is generated the moment the host picks it (a town takes
    ~60 ms), so the Lobby already stands in it and the Generating phase is not needed for
    it. The choices are the test street (the M0 map, kept as a practice street) and Small
    Island; Large Island and Land are later milestones, the Daily Seed needs the leaderboard
    backend (deferred by the doc). The seed string is doc 01 §5.3's without the stamps
    (there are none yet). A new seed for a map from a file keeps the map and changes the
    mail, the raids and the shop. Without a Lobby screen of its own (doc 09 §2.2's three
    columns) the choices are keys and HUD plates, as the kit's are. The host's choice is not
    rank-locked: both worlds are open from rank 1.
88. **`--playtest-wallet`.** A playtest flag, not a game rule, so it follows the others: any
    player may ask (the most asked counts, like `--shift`), and it goes when they go. It sets
    the wallet as the run starts rather than adding loot, so a re-ask cannot print money and
    the run's summary (earned, loot, spent) stays the game's own.

89. **CI.** Doc 07 §10 asks for the tests, the validator and a smoke that "boots, hosts, and
    connects a bot for 60 s"; `tools/smoke.sh` is that and more (two runs, an ENet guest, the
    island bot), so CI runs it rather than a second, smaller smoke. The workflow sits in the
    repo but is unproven until the repo is pushed to a host that runs it.
90. **Hot reload in place.** Doc 07 §6 says "reloads content and re-applies perks". The defs
    are immutable to the game, but everything holds them by reference (constructs, vehicles,
    stacks, perks taken, the shop's shelf), so the new values are copied into the loaded defs
    by reflection rather than a new ContentDb swapped in, and anything whose index or id would
    move needs a restart. What was sampled stays sampled (a Delivery's quota, a raid already
    scheduled, a construct's HP), as with a perk taken mid-shift. F6 does nothing in a release
    build.
91. **Rerolls are personal.** Doc 01 §2.5's offer is shared, but the reroll is "per player":
    rerolling the shared cards would take them from teammates who are still reading them, so a
    reroll deals the player a table of their own and leaves everybody else's alone. A team perk
    on a personal table is still the team's once. Rank 4's second reroll comes from the rank in
    the Hello (the server has it since the kits); the perk pool itself is not rank-locked yet.
92. **Spawn edges on a town grid.** Doc 02 §3.10 asks for mouths 120 m from the PO and 40 m
    from any house; the sim's walkable world is the town grid (~170 × 120 m, houses up to its
    edges), so no tile of it is that far. The mouths are on the grid's edge, at least 40 m from
    the pad, and raiders are taken to walk in from the island beyond. "Facing the newly unlocked
    area" is the side of the map the district's mailboxes lie towards from the pad. The east end
    of the first street is always the first way in, open from shift 1, so the test street and
    the doc's example ("Raid incoming from the east") keep it. Alarm Posts ring early near any
    way in open by the shift, not only the raid's: the raid's ways in are drawn as Delivery
    starts, and a post built in Prep should know whether it is any use. Water edges for
    Balloons come with Balloons.
93. **What Generating waits for.** The world is generated when the host picks it in the Lobby
    (choice 87: a town takes ~60 ms on the server and each client), so Generating does not
    generate it again; it is the run's set-up (doc 01: "spawns Post Office, players, initial
    resources") and the wait for every client to have that world built and drawn, which is what
    a guest who joined a moment after the host's V or N needs. Its bar therefore fills with the
    carriers whose screen is ready, not with generation stages. The Ready of Generating is the
    client's own, not a key; the feed says nothing of it (its five lines are kept for the kits
    handed out at the same moment).
94. **Belts: what the docs leave open.** (a) A belt ending at a mailbox puts in only mail the
    box takes as a match; anything else waits at the end and the line backs up behind it. Doc 04
    §3.2 has NPC drivers "never guess", and a belt that misdelivered every stray letter would
    make one mis-sort cost the whole line; a jam is visible and is what the Address Sorter is
    for. (b) A belt ending in the open holds its items at the end: there are no loose
    WorldItems for mail yet (doc 04 §2.1's 5-minute despawn back to the Intake comes with them);
    a chest is fed by an inserter only (doc 04 §2.6), so it holds too. (c) Mail coming onto a belt
    from the side goes into the lane on that side, straight on it keeps its lane (the usual
    side-loading rule; doc 04 is silent). (d) What lay on a belt that is taken down or broken
    goes back to the Intake at once, as mail never is lost (doc 03 §3.3). (e) Segments are named
    by their head tile instead of a server id, since every client compiles the same tiles. (f)
    The checksum hashes which mail is where and in what order, not positions: a client lags the
    server's tick by its latency, so positions differ by design; only the order and set of mail
    show a real desync. (g) A belt delivery is the team's, credited to nobody: it counts for the
    quota and the shift's deliveries, not for anybody's MVP line or Postal Rank deliveries.
95. **Where the Intake's outfeed opens.** Doc 10 §3 has the outfeed face "on the east side". On
    both maps the Intake is a counter against the hall's east wall, and east of it is where the
    carriers stand to use it, with the spawn pad's seats on those tiles (fixtures nothing is built
    on). So the outfeed opens at the counter's north end: a belt on the tile north of the Intake's,
    facing north, away from it. The map chest, which stood on that tile's north neighbour on both
    maps and boxed it in, moved one tile up and east (still in the Post Office's yard). The
    outfeed gives one piece a tick at most; the belt's head room is what limits it (8 a second on
    two lanes of a Mk1 belt), so no rate of its own is invented.
96. **Splitters and mergers.** Doc 04 §2.3 gives their ways and round-robin, not the rest. A
    splitter takes mail only from the belt behind it (a side belt would be a fourth way, and its
    left and right are outputs); a merger takes from anything facing into it but its front.
    Round-robin is per item handed on; a merger's turn passes over an input with nothing waiting,
    so an idle input never stalls the others. Both move mail at the Mk1 belt speed across their
    tile (params.speed 2). Like belts they lie low (0.7 m) and are walked over rather than walked
    round, which keeps them out of the raiders' tile paths until M3 decides what raiders do to
    belts.
97. **The Fast Belt and the keys of Build mode.** Doc 10 gives belt_mk2 (100 HP, a Plank and two
    Iron Ingots) and bp_fast_belts (500 ¢, shift 3, "Belt Mk2"), doc 11 its 4 m/s; doc 09 §2.7
    "scroll switches belt tier". With it Build mode would have had 12 recipes for 12 number keys
    and no key left for ramps or sorters, so a recipe may name a `group`: the recipes of a group
    share one key (the place of the group's first recipe), the wheel steps through them while
    Build mode is up (the hotbar is down then), and a key brings back the group's last choice.
    The belts are one group ("belt"); the content validator refuses more than 12 keys. The card
    says "[7] Fast Belt 2/2", the keys line "[wheel] belt tier". A Fast Belt is drawn as the
    Conveyor Belt with blue rail caps and two chevrons a half; a change of tier starts a segment.
98. **Riding and pushing belts.** Doc 04 §2.1 says a carrier on a belt is carried and one pushing a
    segment gives it +50 % "while held". The ride is at the belt's *rated* speed, push or not: a
    push is server state the rider's prediction would only learn late, and the ride is the fast
    travel, the push is for the mail. A carrier on a belt stands on its top (0.36 m), a step up
    onto it and down off it with no climb. "While held" is a 0.7 s push renewed every 0.4 s by a
    client holding E, so a dropped packet or a let-go key ends it within a second and the server
    keeps no per-player hold state. Splitters and mergers carry and are pushed like belts.
99. **Ramps and elevated belts.** Doc 04 §2.1 originally had belts "raised one level (1 m) to cross streets
    and other belts" and "ramps 2 tiles long". A level is 2.2 m here, not 1 m: the point of the
    crossing is a street that stays open, and 1 m would stop every carrier and bike at it; a
    4 m ramp up 2.2 m is steep, as factory belts are. A ramp faces the way the mail goes and
    runs up (turned 0–3) or down (4–7), so one recipe serves both ends of a crossing. Mail moves
    between tiles only at the same height; a ramp is fed from behind only (from the side it
    would come in half way up). Only the elevated belt is built on a street (superseded in part by
    choice 222: ground belts may also run along a straight street, without carrying walkers, and by
    236: ground belts may stand on any street tile in any direction); ramps
    stand on the verges. Neither is solid (the posts are walked through, as belts are walked over) and
    neither carries a walker. Crossing another belt needs two constructs on one tile and is
    left for later. *(Partially superseded by choices 228 and 229: belts now stack across multiple
    levels up to `MaxLevel = 8` rather than a single level, and carriers stand and walk on ramps
    and raised belts while still not being carried by them and still walking freely underneath them.)*

100. **A playtest carrier parked into a raid.** `--raid --playtest-mailbox` parked the carrier at
    a mailbox the raid holds its line beside. Rather than move the mailbox (on the test street
    every one is within the raiders' reach of the line) or thin the raid (it is the raid's
    playtest), the parked carrier is protected the way a respawned one is in the yard: for as
    long as they stay within 4 m of the spot and have not hurt a raider. The fight starts when
    they choose. A park in a shift with no raid gives no protection.
101. **Shop keys and the Draft.** The Draft follows Payday at once, and the shop's cards (open
    anywhere at Payday) come down under it. A number key is the shop's while its cards are up;
    for 1.5 s after the Draft took them down the number keys take no card and select no slot,
    which covers a key pressed in the second the screen changed. A click on a card counts at once.
102. **What comes back of a construct.** Doc 04 §1.4: 100 % in Prep, 50 % in Delivery. The part is
    of the construct's materials as a whole, rounded down (and scaled by the HP it has left, as
    before): each input its own share rounded down, the rest of the whole one unit each to the
    inputs with most left over, the dearer item (sell price) on a tie. Rounded input by input,
    any construct of single units (a belt: a Plank and an Iron Ingot) gave nothing at all.

103. **The Address Sorter.** Doc 04 §2.4 gives the ways out, not their places: the input comes into
    the tile it was built on from behind; front and left leave the tile ahead of it, right the
    tile beside that, the overflow the tile beside the input, going back (doc: "the same side as
    the input, offset by one tile"). The sorter is no segment: mail goes into its buffer and out
    onto the heads of the belts its ports face (a port's belt counts as fed, so it starts a
    segment). An output with no filter takes nothing; one whose belt is missing is passed over;
    a piece with nowhere to go waits at the front of the buffer. Filters are by house/destination,
    street, district and kind (single houses and apartment complexes via `FilterKind.Address` added
    in section 27 / choice 231; number ranges remain deferred), one a slot, one slot an output (Extra
    Labels comes with that perk); the server and panel both gate sorter/outlet address, street, and
    district filters to those open by the shift. The splitter's filter (doc 04 §2.3) is a kind
    only; its filtered outputs take what they catch, its unfiltered ones the rest, each in its
    own turn. The panel is up for one carrier at a time per client and asks the server nothing but
    open/close/set; "matches N in the Intake" is the server's count of where the Intake's mail would
    go by the filters alone. E at a sorter configures it; at a splitter E pushes, so its filters are
    E in Build mode (doc 09 §2.7 puts "configure" there).

104. **Inserters.** Doc 04 §2.5 says what an inserter takes from and puts into, not when. It
    moves a piece only when the front takes it then (a mailbox by the rules of design choice
    94, a grid with room, a sorter's buffer with room, a belt head with room in a lane), so no
    piece is ever held in the arm or dropped; from a grid it takes the first such piece in the
    grid's order, from the Intake the oldest, from a belt only the piece waiting at the very
    end. It works in Prep and Delivery, like the belts' outfeed, and moves mail only (doc 04's
    examples are all mail; materials stay in the pockets and chests). Its kind filter is the
    splitter's kind; it is configured by E as a sorter is. It stands in the way (it is a machine
    with a post, unlike a belt). It shares the sorter's key: with it Build mode would have had 11
    keys, and doc 09 §2.7 groups them as "Sorting".
105. **The Depot.** Doc 04 §2.6 gives a grid of 10 × 16 and "belts feed directly on any side"
    but no footprint or HP. It stands on 2 × 2 tiles like the sorter (the store of the
    reference's yard), 800 HP, and holds the grid 16 wide and 10 high so it fits the inventory
    screen beside the pockets. Only a belt on the ground feeds it (an elevated belt runs over),
    any piece of mail it has room for, in Prep and Delivery alike; nothing else of a belt's
    goes in. It shares the chest's key (group "storage") so Build mode keeps ten keys, and it
    needs no blueprint (doc 04 lists none for it). Its grid is reached within the interact
    range of its sides, not of its middle.
106. **The Long Inserter.** Doc 04 §2.5 says only "2-tile reach", doc 08 "reach (1 or 2)",
    doc 10 its cost and bp_sorting. It takes from the tile two behind and puts into the tile two
    in front, reaching over the tile between whatever stands there (a belt there is neither fed
    nor emptied); from a belt it takes the piece waiting at the end of a belt two behind that
    runs into the tile between (which must not hold a belt that carries it on). Everything else
    is the Inserter's: rate 1.25, the kind filter, the targets. It shares the sorter's key (the
    wheel: Address Sorter, Inserter, Long Inserter). Drawn with a taller post, a boom a tile
    longer (3.02 m to the grab) at 1.25 m, blue bands (the second tier's colour, as the Fast
    Belt's caps) and a counterweight.
107. **Pneumatic pipes.** Doc 04 §2.2 gives capsules at 5 m/s, 1 m apart, a target outlet chosen
    at the inlet by "a filter (address prefix or kind) mapping to an outlet id", unmatched to the
    default outlet, and an underground piece under streets at twice the cost; doc 10 the five
    pieces and costs. Choices: (a) the filter lives on the **outlet** (one card "Takes", street,
    district or kind, as a sorter's) rather than as a table on the inlet: the inlet sends a piece
    to the nearest reachable outlet whose filter catches it, else to the nearest one without a
    filter (the default); the routing is still decided at the inlet and every capsule carries its
    outlet. An outlet without a filter that stands before a mailbox takes that house's mail, so a
    house fed by pipe needs no setting. (b) Nothing ever collides in a pipe: an inlet sends no
    more to an outlet than it holds (8, sent or waiting) and no faster than one capsule a metre
    apart; a piece some outlet catches waits while those are full rather than going to a default.
    (c) A straight pipe opens behind and in front, a junction on all sides (corners, tees and
    crosses are junctions), an inlet only in front, an outlet only behind. Straight and buried
    pipes are walked over (not solid, like belts); junctions, inlets and outlets stand. (d) The
    underground pipe is one tile a piece, straight, allowed on a street (doc 10's "+span" read as
    a piece per tile), shown as "Buried Pipe" so its recipe card fits Build mode's bar. (e)
    Outlets put out at 2 pieces a second ("same insert rate"). (f) bp_pipes is $7.00 from shift 3
    (doc 10: 700, shift 3). (g) Splitter and Merger share a key of Build mode now so the pipes
    get one and Build mode keeps ten keys. (h) Vertical pipes up buildings wait for something to
    build up.
108. **The Mail Truck.** Doc 04 §3.1 gives 10x8, 14 / 7 m/s, two seats, 900 ¢ with the truck
    blueprint, "1 Oil Can per 5 min driving" and a loading zone at the rear; doc 10 600 HP and
    bp_truck (500, shift 2). Choices: (a) the bay is the existing `mail_truck_cargo` (8 wide, 10
    high, mail only) and is opened from the driver's seat as a bike's rack is; (b) the second
    seat is not used until NPC drivers and passengers come; (c) its body is two 0.5 m circles
    1.2 m before and behind its middle (the prop index is built for bodies of 0.5 m, so no
    wider), so its nose and tail do not go through walls; its width overhangs a little; (d) the
    tank holds two cans (10 minutes) and a bought truck comes with one; it burns only while it
    rolls faster than 0.1 m/s, and run dry it stops and its driver is set down; an Oil Can in
    the hand and E at it fills it (one can a press); (e) "parked" is "nobody in it": then a belt
    on the ground ending into the tile under the middle of its rear, or an inserter facing that
    tile, loads it; (f) a carrier may own one vehicle of each kind (a bike and a truck), the
    counter's old "one for each carrier" now per kind; (g) a free entry (a grant) reads "You were
    given …" in the feed.

109. **The Vehicle Depot.** Doc 04 §3.2 gives 3 × 3 tiles, "one parking zone, one loading face,
    one Route Console", stops of an address, a district macro or a construct, and one depot per
    two players rounded up; doc 10 its HP, cost and blueprint. Choices: (a) it is a pad that
    walkers and vehicles cross, its canopy drawn high over a truck; (b) the bay is the middle
    tile, the loading face the back middle tile (where a truck's rear stands in the bay), and a
    truck got off with its middle on the pad is set straight into the bay, so belts meet its rear;
    (c) six stops, each a house, a street or a district — a street is a macro like a district;
    construct stops (a Depot, a Port) wait for the ports; (d) a stop is set on the console's cards
    as a sorter's filter is, stepping through houses, then streets, then districts open by the
    shift: the map's route editor of doc 09 §2.6 waits for the map screen's layers; (e) the
    recipe is open from shift 1 and its blueprint (sold from shift 2) is what holds it back; (f) it
    shares the chest's key of Build mode (doc 09 groups it under Vehicles, but Build mode has ten
    keys and every group but two is used).

110. **NPC drivers.** Doc 04 §3.2 gives 150 ¢ a shift, one a depot, 60 % of player speed, the
    stops' mail at the box's insert rate, never guessing, fleeing raiders within 20 m, and the
    takeover. Choices: (a) the driver is hired on the console's seventh card and its hire ends at
    Payday; (b) it sets out with the truck in the bay once that holds mail for a stop and 4 s went
    by with nothing more loaded (doc 11's "waits at stops"), never with an empty truck; (c) it
    drives the routing graph's way kinematically (not the carriers' physics), at 0.6 of the
    vehicle's road or off-road speed, and stops within 3.5 m of a box; (d) "the route" for fleeing
    is the truck, the way still to go and the houses still to come; (e) while a carrier drives,
    the driver hands mail out wherever the truck stands still by a box of the route; (f) the
    server sends NPC-driven trucks' places in every snapshot while any is driven, eased on the
    client; (g) drivers do not fight and cannot be hurt (vehicle HP waits for wrecks).

111. **Water and the Rowboat.** Doc 02 §3.2 has shallow and deep water, doc 04 §3.3 a 1 × 3 pier
    "over shallow water" for "rowboat mooring", doc 10 the rowboat's stats, its build placement
    from the Sea kit's blueprint and the shop's 200 ¢ from shift 2. Choices: (a) the sim's water
    is tiles of the map (a basin inside the map's edge on the test street, closed by a sea wall);
    walkers cannot enter it, and there is no swimming; (b) its surface is drawn 0.45 m under the
    quay and the sim stays flat, so a rower's eyes are where a walker's are; (c) a pier must start
    from walkable ground or another pier, so it is always reachable; (d) out of a boat one steps to
    the nearest walkable point within 2.2 m, else not at all; (e) the placed rowboat is no construct
    but a vehicle (a Build-mode recipe with behaviour `boat`), on the chest's key with the pier
    (Build mode keeps ten keys); (f) one boat of a kind per carrier, as with bikes and trucks; (g) a
    bought rowboat is moored on the free water nearest the counter, with water all round it; (h) a
    kit-only blueprint is a shop entry of slot `kit`, never on the counter; (i) the basin shelves:
    shallow under the beach's west (piers), deep along the rest of the quay (ports); getting out
    reaches 2.6 m.

112. **The Small Port and the Motor Boat.** Doc 04 §3.3 gives "3 × 4 with 2 tiles over deep water",
    a parking zone with a loading face, belts and inserters, a Route Console for captains; doc 10
    its HP, cost and the Harbour blueprint. Choices: (a) the back two rows are a quay on land, the
    front two over deep water; (b) the bay is the middle column of the water rows, the boat's
    stern at the quay's edge, and the side columns hold pontoons boats cannot pass; (c) the loading
    face is the back middle tile of the quay (a belt reaches it from behind the port, as a depot's),
    drawn with a chute down to the boat; (d) the Route Console and NPC captains wait: on one island
    with one basin there is no second harbour to run a water route to; (e) the Motor Boat drives
    on the truck's fuel rules and is moored like a bought rowboat.

113. **Going down and running dry on the water.** The docs say a dry vehicle stops (doc 04 §3.1)
    and a carrier who goes down leaves a bag where they fell (doc 05 §1.1), and nothing about the
    water. Set down into the basin, nobody can walk out (water is solid to feet) or reach a bag.
    Choices: (a) a carrier who goes down in a boat on the water lies, with their bag, at the
    nearest point of shore or deck (`PlayerMovement.Ashore`), "washed up"; (b) a boat run dry
    keeps its skipper aboard and drifts to a stop (`PlayerMoveState.Becalmed`, set by the server
    from the tank, a move flag in the snapshot so prediction agrees, protocol `m2.9`); an Oil Can
    from the seat fills it ("Refuel … [E]" in place of the locker's prompt), and the jump key
    still gets out by a pier or the shore. A truck run dry still sets its driver down.

114. **The Business Dock.** Doc 02 §3.5 puts one "on a coastal lot with deep water; accepts Cargo
    only", the Small Island's "from shift 4"; doc 03 its acceptance "Boat or vehicle unloading
    zone, belt end, or crane (deferred) · Instant" and Cargo "Cannot be carried by hand". Choices:
    (a) a destination like a house, with its own `unlockShift`; on the test street (a test map,
    whose boats come at shift 3) it opens with the Motor Boat in shift 3; (b) its "mailbox" is the
    middle of its unloading zone at the quay's edge, reached by a truck from land and a boat from
    the water; (c) "Instant" is read as automatic: a vehicle held still in the zone is unloaded
    without a key, at the dock's insert rate, by the rules automation goes by (it never takes what
    would be a misdelivery), whoever drives it; an NPC driver or captain unloads by themselves;
    (d) by doc 11's numbers a crate (600 ¢ and the shift's multiplier) is more than Cargo's share of
    a solo shift 3 or 4 (5 % / 10 % of 1.6 × the quota), and the spawner's per-shift accrual would
    lose that share: a kind that cannot make one piece in a shift hands its share to the largest
    kind, as Cargo did while no dock stood; (e) the scenery grows as if the dock were not there and
    its lot is cleared after (the stream's draws depend on what fits), so adding a dock to a map
    moves no tree elsewhere; (f) a dock's address is "11 Larch Lane" like any; it is named on its
    sign and the map.

115. **The water navmesh and the captain.** Doc 04 §3.3 says captains "behave like NPC drivers on
    water routes (routing graph includes ferry lanes and a coarse water navmesh generated per
    seed)"; doc 10 §3 hires one for 150 ¢ a shift from shift 3 at a Small Port. Choices: (a) the
    navmesh is the grid of open water tiles (8-connected, no corner cut past land or a pier) with
    A* and string pulling, computed on demand from the map and what stands on it rather than
    baked, since piers and ports change it; ferry lanes wait for the Large Island; (b) the
    captain is the depot driver's state machine with the water's way, speed (60 % of the boat's
    9 m/s) and berths in place of streets and mailboxes; (c) a port's stops are docks only (only
    a destination with a berth within the dock zone's reach can be served from a boat), by
    address; (d) the hire shift is 3 for a solo carrier and a group alike (doc 10 gives one
    number); (e) a carrier who boards the captain's boat takes the wheel and the captain stands by
    and unloads at the route's docks, as a driver does; (f) a way cut off (a pier built across)
    leaves the boat standing where it is until the shift ends.

116. **Oil seeps and the Oil Pump.** Doc 02 §3.9 puts oil in seeps of the marsh, a Large Island
    biome; doc 10 gives the pump (1 tile, 400 HP, 6 Iron Ingots, 2 Glass, bp_oil, "1 Oil Can /
    45 s; no power draw; place on oil seep") and the blueprint ($6.00, shift 3), and says nothing
    of where the cans go. Choices: (a) a Small Island has no marsh, so it gets three seeps on
    open grass out of town from a stream of their own (and the test street two in its file), or
    the pump could not be built at all before M3; (b) the cans go into a small tank on the pump
    (ten cans), taken out by hand as from a chest — belts and inserters carry mail only; (c) it
    pumps in Prep and Delivery, the run's working phases (as belts run), and stops while the tank
    is full; (d) a forecourt: a vehicle held still beside it is filled straight from the tank, a
    whole can at a time, so a truck or a boat parked by a pump never runs dry; (e) the doc's id
    `pump` is `oil_pump` here; it shares the chest's key of Build mode (the recipe bar holds ten
    keys, and doc 09 §2.7's "Extractors" category has only this one).

117. **Pings and the wheel.** Doc 09 §2.6 and §4 give a click to ping, a hold for a wheel of four
    words, 10 s, a compass icon and a 3D marker; nothing on how the wheel is steered with a
    captured mouse. Choices: (a) the ping goes where the crosshair meets the ground (the map
    screen does not take the mouse; pinging on it waits for the map's mouse mode); (b) while the
    wheel is up the mouse moves the wheel's pointer and not the view, and letting go in its
    middle pings "Look here"; (c) at most two pings a second a carrier on the server, three
    standing a carrier on the screen; (d) a ping in the feed for everyone, red for danger; (e)
    until the compass strip exists, the beam (7 m of light) shows the way from afar.

118. **A crowded counter.** With Blueprint: Oil the shelf holds 21 cards in shift 1 and 22 in
    shift 2; seven rows of three do not fit at 1280 × 720 (the rendered smoke caught it; 20 did).
    Choice: above 20 cards the counter lays them four abreast and narrower, without the line saying what each is
    (name, price and note stay; `HudText.ShopCompact`).
119. **A debug world.** Nothing in the docs; asked for to see and photograph every construct at work
    without building it. Choice: a map file of its own whose `debug` block lists the showcase by
    building ids, tiles and turns, as a carrier would build it, and is built through the same
    placement rules (a layout that breaks a rule throws, and the tests build it). Its mail is one
    piece a second for the addresses in turn instead of the spawner's batches, so every station sees
    mail at a steady pace; the run is shift 5 so every blueprint, the captain and Cargo are out. It
    is not one of the Lobby's worlds (`WorldChoices`). The toggles live in the file, not on keys, so
    a guest's client knows them from the map it builds; only the camera and the time scale are keys.
    The sea lies along the south edge as on the other maps, because the basin and its backdrop are
    drawn there (`IslandView.Basin`).
120. **Where the eyes are at a truck's wheel.** The docs say only "first person". Choice: in the cab
    over the bonnet (1.15 m ahead of the middle, 1.8 m up), seeing past the cab's own walls; a bike
    and the boats keep the eyes over the seat.
121. **The map's layers and chips.** Doc 09 §2.6 lists them without keys, defaults or the source of
    "mail in the Intake/Depot". Choice: the layers that cost nothing to read are always drawn;
    the three chips start Mail and Routes on, Resources off (the nodes crowd a town); keys Z, X, V
    while the map is up. The Intake's and the storage's contents are the server's (a client sees
    a container only while it has it open), so it tells everybody a per-house count when it
    changes, at most once a second.
122. **The route editor's gestures.** Doc 09 §2.6 says click, click a district's label, drag. Choice:
    the map over an open console is the editor (M toggles it there as anywhere); a house click
    fills the stop after the last one (a route has no holes), a district needs its name drawn to
    be clicked so the editor draws each district's name; drag drops a stop onto another's place;
    a right click takes one off (as a right click steps a card back at the console). The edits
    are the console's requests, nothing new on the wire.
123. **The turret's sums.** Doc 05 §4 gives damage, rate and range; it is silent on whether a shot
    can miss, whom a turret's kill belongs to, whether it fires at a raider running away, and where
    it sits on the build bar. Choice: hitscan, it never misses (as the hammer's blow); the kill is
    nobody's, the loot lies for anybody; a fleeing raider is let go (the raid is over for it); on
    the Alarm Post's key as the second tower.
    The debug world gets a turret range of its own so the turret is seen working without a raid.
124. **Gold, not dollars.** Evan (2026-11-25): "Can we use gold instead of dollars/coins." Choice: the
    sim's integer amounts are unchanged and one unit is one gold (the old 1¢: $6.00 is 600 gold, an
    8¢ letter 8 gold); every amount on screen is a whole number with a " g" after it (`HudText.Gold`,
    `HudText.GoldUnit`) — HUD wallet and quota, shop prices and specials, the feed, Payday and
    Results, the consoles' hire costs, the loot cards (the coin card is called "Gold") and the
    refusals ("Not enough gold"); no "$" or "¢" anywhere. `--playtest-wallet=N` is now N gold, a
    whole number (`--playtest-wallet=500` is the old 5). Balance numbers do not move; the docs keep
    their ¢ with a note in doc 03 §4.1 that they are shown as gold.
125. **The turret by hand.** Doc 05 §4 says only "Player-operated: 2× fire rate and manual aim".
    Choices: (a) the controls are taken with E from within the interact reach and held standing
    (the client sends no walking; walking off would let go) — no seat, no camera of its own: the
    carrier's eyes are beside the gun, which turns where they look; (b) "manual aim" is the
    carrier's facing on the ground, the shot hitscan from the turret's middle, hitting the first
    raider whose body is within 0.3 m of the line, fleeing or not, and missing otherwise; (c) the
    kill is the operator's (they chose it), and the raider's attention turns to them as from any
    blow; (d) one carrier at a time; while held, the turret does not also fire by itself; (e) a
    late joiner learns who holds a turret only at the next change (there is no turret state in the
    join snapshot; letting go is quick and a shift's end clears it).
126. **Ruins.** Doc 05 §5 says a ruin is "a non-functional ghost occupying its tiles", rebuilt in
    Prep for 50% "(interact with the ruin)", deconstructed free in Delivery; silent on rounding,
    on whether it blocks, on what "deconstruct" is, and on the PO. Choices: (a) a ruin blocks
    building and nothing else — carriers and raiders walk through it, raiders never target it;
    (b) half of each input rounded up (a gate's one Iron Ingot is one), per building
    (`ruinRebuildRatio`, default 0.5); the blueprint and the shift still have to allow the recipe;
    (c) deconstructing is clearing it away for nothing, by its prompt in Delivery and by Build
    mode's take-down in Prep or Delivery — nothing comes back; (d) rebuilt, it stands at full HP,
    turned as it was and with its filters or route, but not with a hired driver or captain (they
    were the shift's); (e) a broken belt's mail goes back to the Intake as before (a piece of mail
    is never lost, doc 03 §3.3), not onto the ground; (f) the run's end clears ruins as it clears
    what is built.
127. **The driver's view.** Playtest f5813b5 asked to raise the eye or hide or trim the hood. Choice:
    the cab's shell is not drawn for whoever is at the wheel (the others see it whole) and the eye
    goes down to 1.6 m, inside it; raising the eye further would have looked over the roof from a
    height no driver sits at. The chassis, lamps, mirrors and the NPC beside stay drawn.
128. **The Archer's ways.** Doc 05 §2 gives "Player > turret > construct", "Keeps 10 m distance;
    retreats from approaching players" and no aggroRange. Choice: aggroRange 15 (its reach; the raid
    line stands 19 m from the pad so that nobody there is fought who did not pick the fight); a
    carrier first, then the nearest turret in reach; "construct" is left to what blocks its way, as for
    the raiders (they hold their line otherwise, nit 17). Backing off is straight away from the
    carrier nearer than 10 m for at most 2 s at a time, then one shot — so a carrier who chases it
    down is still shot at, and one who stands 10–15 m off is shot every 1.5 s. Arrows always hit
    what is first on their line (no misses, no dodging): the wall or gate between, else the carrier.
    The barbarian's doc priority "Nearest of: player, construct" is not applied yet: the raiders
    keep holding their line until a carrier comes (nit 17).
129. **The Wall Breaker's blast.** Doc 05 §2 says "runs to the nearest wall or belt in the path to the
    PO" and "20 otherwise". Choice: the nearest wall, gate or belt within its aggroRange of 18 m (just
    inside the raid line's 19 m, so it never runs at the pad), else a carrier within it, else it
    holds the line with the others; it also goes off against anything built in its way. "Otherwise"
    is read as everything else in the blast: other constructs and carriers take 20; raiders take
    nothing. It drops nothing and counts as nobody's kill.
130. **What shows a construct is hurt.** Doc 05 §5 says numbers and a bar "appear over constructs
    when damaged" and the HUD shows "a compass marker for any construct under attack"; there is no
    compass strip. Choice: the bar is up for 8 s after the last blow (a field of worn walls would
    otherwise be a field of bars), the numbers are the health a blow took, and one marker — for the
    nearest construct hit in the last 3 s — stands over it or on the screen's edge its way, as a
    compass mark would point; the words beside it name it.
131. **The Giant's siege.** Doc 05 §2 says "Construct (buildings first: depots, sorters) > player" and
    "Ignores players unless attacked by one within 5 m for 3 s"; doc 08's target classes have no
    "depot". Choice: chest (which is any container, so depots and chests), sorter, vehicle depot,
    then any construct; "player" in its list means only the carrier who provoked it: a blow from
    within 5 m (of its body) turns it on that carrier at once, ahead of every construct, until 3 s
    after the last such blow; a blow from farther is not noticed (the kill still counts). Its
    aggroRange is doc 05 §3.3's 30 m "noticed", so from the raid line it can reach what is built
    round the Post Office. It strikes a construct from its attackRange (2.4 m), not from beside it.
132. **The Hog Rider's theft.** Doc 05 §2 says each hit "pulls 1 random item out and drops it as a
    WorldItem 3 m away", §2.2 that it "returns 1 stolen item (100%)", and "Jumps over walls (1 m)";
    doc 08 has no "depot" target class. Choice: "chest" (any container, so depots too) first, then
    the vehicle depot, then a carrier within 20 m. A "random item" is one unit of a random stack
    (one letter, one stone). The first it pulls out it keeps and drops where it is felled (the
    "returned" item); the rest go into a bag that is nobody's — the death bags' rules: anybody takes
    from it, its mail goes back to the Intake when its time is up — 3 m from the container towards
    the rider, or at its feet where that is no open ground. What it kept when it gets away is lost,
    unless it is mail, which goes back to the Intake. "Jumps over walls" is read as every wall and
    gate, whatever its height; it is drawn in a leap clearing the wall, not 1 m up. There is no feed
    line for a theft yet (the container's own change is seen by whoever has it open).
133. **The Results headline of a playtest run.** A run with `--no-quota` that misses a quota goes on
    to the last shift and ends with the outcome QuotaMissed (or Victory if the last one was met).
    Choice: with the quota waived and any shift missed, the headline says which shifts were played,
    that the quota was off and how many were met; otherwise it names the shift the run ended on, and
    a Victory from a later start names its shifts. The outcome itself (and its XP) is unchanged.
134. **Where an operated turret's shot goes.** Doc 05 §4 says only "manual aim". The carrier stands
    beside the gun (up to the interact reach), so a line from the gun along their facing runs beside
    the one they look along, and close raiders under the crosshair were missed. Choice: the shot is
    the carrier's line of sight (on the ground plane; the sim has no pitch), from where they stand;
    the gun's reach is still counted from its middle (18 m); a raider behind the carrier is not hit.
    The tracer is drawn from the muzzle to the raider hit, so it is the gun that is seen to fire.
135. **The Balloon.** Doc 05 §2 gives "Turret > depot > Vehicle Depot > sorter", "Airborne (6 m). Only
    ranged weapons and turrets can hit it. Drops bombs on turrets and logistics hubs"; doc 02 says
    Balloons may spawn on water edges. Choice: a new target class `depot` (a container of more than
    one tile; a chest is not one); "ranged weapons" are the mail cannon (its package goes off on it
    at ground level — the sim has no height) and turrets, automatic or operated; the hammer and spikes
    do not reach it. It flies straight over everything and stops nobody; it bombs from over the
    middle of its target, and the bomb hurts everything built and every carrier within 2 m of where
    it falls, raiders not. With none of its targets within 30 m it hovers on the raid's line (it
    never goes for a carrier). It comes in by the raid's land edges like the rest; there are no water
    edges yet. The bomb's harm is done when it is dropped; the clients draw it falling for 0.4 s.
136. **The Tank's push.** Doc 05 §2 says "Pushes constructs it walks into (destroys belts in path).
    Pickaxe deals 2×" and gives no "player" in its priority. Choice: belts, splitters, mergers and
    pipes under it or in its way are crushed (each leaves a ruin); a one-tile construct without a
    container or a bay is shoved one tile along the axis it walks most along, once a second, if that
    tile could be built on with its rules and nobody stands there — moved whole, turned as it was,
    its health kept, a turret's controls let go; anything bigger, a container, or one with no room
    behind it, it strikes (60 every 3 s). It never targets or strikes a carrier, even one who hurts
    it. "Pickaxe deals 2×": the hammer's blow of a carrier holding the Pickaxe (the hammer is the
    only melee) hurts it twice as much (`traitParams.pickaxeMult`). Its cost stays the docs' 150
    against the raid budgets lowered after the a5d987e playtest (120 / 150 / 185 / 225 for shifts 2–5), so it comes only in big games; the
    Post Office as its first target waits for the Post Office's HP. "Shift 4–5 only" is its
    unlockShift 4 and the wave table's caps (1 in shift 4, 3 in shift 5).
137. **Who goes for the Post Office, and where it is hit.** Doc 05 §5 gives it 3000 HP and says the
    run ends at 0; doc 05 §3.3 says raiders "approach the PO, then divert to targets by priority";
    only the Tank names "PO" in its priority, and doc 11 sizes its HP by a Giant's 20 DPS. Choice:
    the Tank goes for it first and the Giant after every construct (before a carrier who provoked it
    — that one still comes first); the other raiders keep holding their line (design choice 63), so
    the swarm is not a timer on the run. It is struck from outside the nearest point of its walls
    (the map's solid rects) at a raider's reach. Its health mends only in Prep; a blow in Payday or
    the Draft still counts (there are no raiders then). At 0 the run is over at once with its own
    outcome, `--no-quota` or not; the debug world (god mode) cannot lose it. The HUD shows it on a
    tracker plate of its own only while it is hurt — it has no world-space bar (its building is the
    size of a house; the number over its roof and the marker point at it).
138. **The operated turret's view.** The f32ea2e playtest: from where the carrier stood beside the
    turret, its head and barrels filled the middle of the view. Choices weighed: hiding the gun for its
    operator (no gun to see), a see-through gun, or moving the eyes. Choice: the gunner's seat — the eyes
    over the gun's bearing, a little behind it, 2.4 m up, looking where the carrier looks; the gun is
    seen at the bottom of the view and the shot's line is the gun's own line from that seat (so the
    crosshair is what is hit, as choice 134 wanted). The carrier's body stays where they took the
    controls (others see them there); they cannot walk while at them (as before).
139. **The Repair Hammer's rules.** Doc 05 §4 gives the rate and the cost ("25% of build cost per full
    HP bar") and nothing of how it is used. Choices: it is a tool in the hand (doc 10 lists it with the
    tools), used with attack held (doc 09's "target health bar" wants it aimed), and it mends what is
    before it within the fight hammer's reach (2.5 m) and a 50° arc, nearest first; with nothing hurt
    there it swings as the fight's hammer. Paid as it goes, whole units out of the pockets, the part of
    a unit not used carried to the next mend (so a wall of 3 Logs costs 0.75 Log a full bar on
    average, not a Log each time); with none, nothing. The Post Office has no build cost: it is mended
    as if built of 30 Logs (7.5 Logs a full bar of 3000), so a hammer is no free answer to a Tank. Open
    in Prep and Delivery, like building. A ruin is not mended (it is rebuilt).
140. **Postage Stamps and Cursed Mail.** Doc 01 §6 lists eight stamps (M4); doc 05 §6 / doc 12 M3 want
    Cursed Mail now. Only it is in content; the rest come with M4 through the same `StampDef` and its
    closed `StampRule` set. The host steps through every set of stamps with one key (T), as a bit mask,
    rather than a grid of tiles (doc 09 §2's Lobby screen does not exist yet); the tier lock (rank) waits
    for M4's unlocks. "10% of mail" is each spawned piece cursed with chance 0.10 from its own random
    stream; "pays ×1.5" is its value raised at spawn (as the label shows it). Only a hand can misdeliver
    (automation never does, choice 94), and a stack put in at once brings one mini-raid, not one a
    piece. "(30 budget)" is the doc's costs; here a Barbarian costs 10 and an Archer 15, so the mini-raid
    is the doc's 4 + 1 by count. It is no raid: no warning, the raid's state unchanged, its raiders
    flee at the end of Delivery like any. The score is the run's earnings times the product of the
    stamps' multipliers; XP 10 % more a stamp (doc 11).

141. **A raid's leads (the aa106cb playtest).** Doc 05 §3.2 is at odds with itself: its pulse rule
    (budget / 6 a pulse, the finale +50 %) never buys a Tank (150) under a pulse of 150, yet its own
    example, "4 players shift 4: budget 360 × 2.05 = 738 → e.g. 1 Tank, 2 Giants, …", has one, from a
    pulse of 123. Rolling the whole raid's roster at once matches the example but changed shift 3
    (Giants bought from the whole budget: one carrier on seed 40 down 10 times, two carriers 6), the
    wall the a5d987e playtest hit. So the pulse rule stands and the heavy few are bought first, from
    the whole budget, as "leads" named in `waves.json` (shift 4 a Tank; shift 5 a Tank and two Giants;
    a Giant lead in shift 4 had one carrier down 11 times), each only while what is left is 1.75 times
    its cost so a lead never eats the raid whole; they come with the first pulses because the Tank is
    slow and the raid is 90 s. `baseBudget` 250 / 360 for shifts 4 and 5 (from 185 / 225), steps of
    1.67 and 1.44, under the doc's 360 / 560: high enough that two carriers' shift 4 can lead with a
    Tank, low enough that `RaidFightTests`' clumsy hammer bots (no walls, no turrets) still get through
    every shift within 9 downs a head. Choice 70 stands for shifts 2 and 3.

142. **The Lost Parcel's bag.** Doc 05 §2.1 says only "Guaranteed drop". Loot bundles carry items
    and coins and fly to whoever is near; mail cannot (it would fill a carrier's pockets unasked and
    loot has no address), so the parcel lies in a bag that is nobody's, as a Hog Rider's theft does,
    and its 30 s and the Intake afterwards keep doc 03 §3.3's "mail is never destroyed". "Random
    unlocked address": uniform over the unlocked addresses that take a Medium Package, from the loot's
    stream so the mail's own streams spawn what they did. "Value ×3": three times what a batch would
    price that piece for that address in that shift; its deadline is a Medium Package's. The 2 Iron
    Ingots are not multiplied by the Mega's loot ×3 (they are the Mega's own). Only a raid's Mega is
    announced (a debug or test spawn is not); the words are the doc's with the kind's name.

143. **The Slingshot's shot.** Doc 05 §1.2 says "ranged uses server-side hitscan" and nothing of
    where. The input carries only the yaw (no pitch), so the line is the carrier's facing on the
    ground plane, from where they stand, 25 m long, and a raider is struck when its body is within
    0.3 m of it (the operated turret's leeway, choice 134) — a Balloon included, whatever its height:
    a slingshot is aimed up at it. Walls do not stop the Stone (it flies over a 1 m wall). It hits the
    first body on the line only. "1 Stone = 5 shots": a Stone is taken when the pouch is empty and a
    shot is loosed, so carrying 9 Stones is 45 shots; the pouch's count is the server's, told with
    each shot. Held, it replaces the hammer's swing on attack, as the Repair Hammer does.

144. **The shop's card order.** Doc 09 §2.8 numbers the cards but not their order. The fixed stock
    comes first in the catalogue's order, the shift's rotating specials after it, so the number key
    of anything always sold is the same every shift (the 0e940bc playtest bought a Shovel with the
    key that had been the Repair Hammer's).

145. **What the rewind goes back to.** Doc 06 §4.3 says "serverTick − attackerRTT/2": the one-way
    trip, which is right for a client that draws the newest state. Ours draws the raiders 5 ticks behind
    its newest snapshot (to have two samples to draw between), so the server rewinds to the tick the
    client says it drew them at, sent with each input, which takes in the trip both ways and the queue
    the input waited in; the doc's 250 ms is the cap (a client that lies gains at most that). The rewind
    is for the carriers' own hits on raiders (the swing, the Slingshot, a manned turret: what a player aims);
    the +0.3 m is the swing's alone, as the doc says (the hitscan lines already have their 0.3 m, choices
    134 and 143). Players are not rewound for the raiders' blows: those are the server's own.

146. **What the bandwidth budget counts, and the deltas' baseline.** Doc 06 §4.2's kbps are read as
    the payload the server offers a connection (what the loopback hub counts), without UDP / IP / ENet
    headers: with them, 30 input packets a second alone would be 6.7 kbps of headers against the 8 kbps
    up. The baseline is per client and per list: the newest decoded snapshot for the carriers and the
    newest decoded raider list for the raiders (it rides every other snapshot, and the ack of a snapshot
    without it says nothing of the last one with it). A client acks only what it decoded, so it always
    has the baseline it is sent against while the server keeps it (32 snapshots, 1.6 s; the client keeps
    96); past that, all goes whole. A short move is a signed byte in the wire's own unit (1 cm for a
    carrier, 2 cm for a raider), so a decoded delta is exactly the whole value.

147. **What "never stalls" is held to.** Doc 12 says "finds a path or a wall to break within 2 s for every
    enemy". A raider walking in from the edge has a path from its first tick, so that alone tests nothing;
    the fuzz holds every raider, all through the raid's first 45 s, to never spending 2 s without going a metre
    or striking, unless it rests where its rules put it (its line spot, waiting its turn, in reach of what it
    fights); a blow counts for the raider's own time between blows (a Tank's 3 s). The steering it led to is
    local and plain (70° aside for 8 ticks after 4 blocked ones), not a full avoidance scheme: the tile paths
    already go round what is built, and a raider only needs nudging off a dead-centre bump.

148. **What wins the line under the crosshair, and the Results' shifts under `--no-quota`.** A focus
    that offers nothing to do (a closed counter) yields the line to the Repair Hammer's mend line, since
    the hammer is in the hand for that; one that offers something (an open counter, a mailbox) keeps it,
    and the hammer still mends with LMB. With the quota waived the Results count the shifts played ("4–5")
    and say the quota was off, not how many quotas were met: that number is 0 by design of the flag. A run
    with the quota on keeps the old denominator (the shifts it set out to play from its first one).

149. **The faces, and how they are loaded.** The plan named Fredoka SemiBold or Lilita One for the display
    face and Nunito or Inter for the body; Fredoka (rounded, close to the concept video's friendly lettering)
    at 600 and Nunito at 650 (650 rather than 400: thin strokes vanish over a bright 3D world at 720p) were
    taken, both as the variable fonts Google ships. The repo imports nothing (no .import files, `.godot/` is
    ignored), so the theme is a text resource and the fonts are attached to it at boot from the raw files
    rather than referenced by it; an exported build will have to list `content/fonts/*` as non-resource files,
    as it already must `content/*.json`.

150. **What the prompt card covers.** The interaction prompts and the Repair Hammer's line became cards. Build
    mode's readout ("Build Wooden Wall · Log x2 [LMB]", "Take down … [hold RMB]") stays one line, drawn as one
    row without a noun: its keys are listed on the keys line over the recipe bar, and every build smoke step
    keys on its wording. A key in a card is the first "[…]" of a row; a row without one (a closed counter, "Needs
    a Pickaxe in the hand") has no keycap. "hold E" is drawn on the keycap as HOLD E rather than as a separate
    hold glyph (no icon assets).

151. **§10.1 on the real sim, and an open question.** BalanceSim (doc 11 §4) does not exist; the sanity check
    is a scenario on `SimWorld` instead, which tests the real raiders rather than a model of them. It holds
    trivially in one sense: shift 2 rolls Raiders, Swarmlings and Archers only, and by choice 128 (nit 17)
    those go for carriers and hold their line otherwise, striking a construct only where it blocks their way,
    so six walls change nothing in shift 2. Doc 05 §2 gives the Raider "Nearest of: player, construct" and
    the Archer "Player > turret > construct"; with those, belts beside the street would be struck in shift 2
    and the walls would matter. **For Evan:** keep nit 17's holding line, or give Raiders the doc's construct
    targeting? Left as is in this batch (a balance change with playtest weight, not a bug).

152. **The under-attack marker's words beside the chevron, and the group cleared as one** (the f40acb7 playtest).
    On the screen's edge the words now stand beside the chevron, level with it, on the side towards the middle
    (they stood under or over it before, offset by its quadrant), so the pair is short enough to fit between the
    HUD's lines; when it cannot, it goes under the next box, or over it where under is off the screen. Over a
    construct in view the words stay over the chevron. With a panel open, the tracker rows go to the top right
    only if the panel covers them at the bottom; the prompt prefers under the panel, then over it, then the left
    gutter. `--playtest-materials` tops up rather than adds (as `--playtest-package`), so a playtest can build all
    shift without the box's resource nodes or the raiders' drops.

153. **The shop's sections and the report card's grade.** The plan named the sections; which entry goes where is by
    kind (vehicle, blueprint) and, for items, by whether the item is a tool — a First-Aid Kit is a supply. The tile's
    key badge is the card's place on the shelf, as before, so keys do not run in order across sections; the hint
    still says a number key buys. The grade's "in time" counts a late delivery as a miss (doc 01 has no grade);
    Results grade the whole run on its deliveries and misdeliveries (the run keeps no late count). RETURNED is the
    stamp of a run that ended badly, the Post Office's fall included.

154. **Kraft, not cream.** Plan item 11 asks for cream / kraft-paper panels. Cream with the HUD's white words would
    not read, and re-inking every panel label dark is a larger change than "theme values only"; the panels are dark
    kraft (warm brown) with a tan rim instead, which keeps every label legible and moves the look off the slate
    glass. A light-paper variant with dark ink is a follow-up if Evan wants it.

155. **The personal cap when no team card is before a capped carrier.** Doc 01 §4.2: "the 6th pick must be a team perk
    if any is available". "Available" is read as "in the pool for the next shift and open to the carrier" (shift,
    rank, prerequisites, not taken, no exclusion), not "on the shared cards": a capped carrier whose shared cards hold
    no open team card is dealt cards of their own, which can only be team cards, rather than going without. When no
    team perk is left at all, the cap gives way and the pick may be personal: holding the player to nothing would make
    the late Drafts of a long run empty for them. Left as is: if a teammate takes the only team card a capped carrier
    was dealt, that carrier has no open card in that Draft and goes without (no new deal mid-Draft, which would need a
    wire flag to tell it from a reroll). In a solo run the shared cards of a capped carrier are team cards only,
    as every card already has to be one somebody present can take.

156. **Rule-flag perks and an ADR-0010 amendment (proposed).** ADR-0010 (Accepted) names a closed `RuleFlag` enum
    "for behaviour switches (on while ≥ 1 live source holds it)" and doc 08 §2.9 a perk's `"rules"`; the code had no
    such enum (Cursed Mail's switch is `StampRule`, Second Wind's an on-above-0 stat). The perks now use `RuleFlag`
    as the ADR says, held in the `StatSheet` by count. **Proposed amendment for Evan**: (a) ADR-0010 §7's RuleFlag
    list gains `InsuredRebuild` and `Presort` (and, with later perks, `PriorityPost`); (b) a perk's prerequisites
    gain `blueprintAny` and `vehicleAny` beside doc 08's `builtAny`, since doc 10 writes "Prereq: bp_sorting" and
    "Prereq: bike exists"; (c) Stamps keep `StampRule` for now — folding it into `RuleFlag` is a rename with no
    behaviour, left for the amendment. Choices inside the perks: Insured rebuilds what is a ruin when Prep begins
    (a ruin a carrier cleared is gone, so not insured), free, and leaves a ruin under a carrier or past the Vehicle
    Depot limit to be rebuilt by hand; Reinforced scales what a construct has with its most (a wall at 700 of 800
    has 980 of 1120); Zoning Board moves the districts (and with them their mail, signs and choices) but not the
    raiders' spawn edges, which doc 05 ties to the shift, not the district.

157. **Priority Post's 60 s, and a personal rule flag.** Doc 10 says "×3 value, must be delivered within 60 s" and
    not what happens after. The choice: late Priority mail is still mail and pays what it would have paid without the
    priority (a third), with no complaint; a misdelivered one costs the usual share of its (×3) value, as Cursed mail's
    raised value does. The 60 s run from the spawn, through Prep's standing still as well. Local Knowledge is the one
    rule flag a personal perk may hold (`RuleFlags.IsTeam`); doc 10's "compass arrow" is read as the existing edge
    marker pointing to the mailbox of the mail in hand, not an arrow for every item in the inventory (several arrows
    at once would be a new widget and noise).

158. **Grids that grow, and what doc 10 leaves open.** Big Pockets, Bike Courier's "bike grid +1 row" and Bulk
    Depot all make a grid bigger mid-run, which a grid fixed by its def could not be. The rows are added under the
    def's, so nothing moves; when the perks are cleared at the run's end a grid gives its rows back only once nothing
    stands in them (nothing is dropped or lost; it tries again whenever the perks change). Bike Courier is a personal
    perk but a bike's cargo is not a person's: the bikes' grids grow while anybody holds it. "+50 %" of a depot's 10
    rows is 15, of a chest's 4 is 6 (rounded). Bunny Hop's "jumping onto a belt keeps momentum" is not built: there
    is no air momentum in the movement step to keep (a carrier on a belt is carried at the belt's pace already).

159. **"Unlimited" sorter slots.** Postmaster's Eye's "filter slots unlimited" is read as all the slots a sorter has
    (three, the most the validator and doc 04 allow a sorter), so after Extra Labels it adds only the speed. A
    sorter that could take any number of labels would need a list editor on the panel rather than three cards'
    slots. The extra labels are set with Shift / Ctrl + click (the number keys stay the first label's); no new widget.

160. **Shared Build's depot, and a forecast that is an estimate.** There is no PO Depot construct; the map's chest by
    the Post Office already stands for it (the team kit goes there, `SimWorld.Kits`), so Shared Build draws on that
    chest. Repair costs stay the pockets' (doc 10 says "build"). The Extended Forecast is a shop service in doc 10 §2.8
    that does not exist yet; Forecast Desk gives its content (the next shift's mail by street) without the shop
    entry, as an estimate so that no RNG stream is drawn ahead and the mail schedule stays the same with or without
    the perk (doc 12 M4's replay rule). It is a feed line, not a panel (ADR-0018); the Prep map's "mail forecast"
    of doc 01 §2.1 and Payday's forecast (doc 12 M4) are still to do.

161. **Stamps on the stat sheet, and readings of doc 01 §6.** A stamp's numbers lie on the team's sheet like a team
    perk's (stamps first, then perks, all multiplied), so a stamp needs no code of its own beyond a Stat that exists;
    Heavy Load and Double Raids change rules and are `StampRule`s like Cursed Mail. "No Roads: roads are dirt paths:
    vehicles 40 % slower off asphalt" is read as every road being dirt, so a land vehicle on a road goes at 60 % of
    its road speed (a bike 8 → 4.8 m/s, a little under its 5 m/s on grass; the grass stays as it is). Double Raids'
    first raid has the shift's whole budget, as its own raid does; its raiders run once the minute is up so the two
    never overlap. Skeleton Crew raises the quota only (doc 01 §6 says "Quota uses playerScale(n+2)"), not the raids.
    The tier lock follows doc 01 §5.2, which locks most stamps away from today's playtesters (Postal Rank 1–3):
    `--playtest-stamps` is the way in for a playtest.

162. **Run events (doc 10 §6), what the table leaves open.** "0–1 per shift from shift 2, waves RNG": one roll a shift
    on a stream of its own, `waves.events`, so the raids' and the mail's draws are what they were (doc 12 M4's replay
    criterion); the chance of an event is `runEventChance` 0.5 (not in the docs), then equal weights. The Postal
    Inspector is no roll but doc 01 §3.3's consequence of the meter, so a shift may have it and a rolled event. An event
    lasts its shift (Prep to Payday); the Inspector the shift after the Payday that called it. "Closed to vehicles" is a
    crawl (×0.2) rather than a wall, so a vehicle on the street when it closes is not stuck and the drivers' routes
    still run; "letters" means the Letter kind (postcards are their own kind). Lost Parcels are announced in Prep and
    laid as Delivery begins (bags are swept between phases and mailboxes only take mail in Delivery), on street tiles
    of open districts so every one is reachable; "marked at ≤ 30 m" is a world label that fades in from 30 m, not a
    HUD marker. Wildfire burns the wooden wall and every belt-like construct (belts, ramps, elevated belts, splitters,
    mergers), not the chest, Gate or Alarm Post; its moment is 10–60 % into Delivery. Overtime is rolled like the rest
    ("random Payday") and only acts if the quota is then missed by ≤ 10 %; the extra 60 s carry on the same shift,
    raid and spawn. Neighbourhood Watch's +25 % is paid like the zero-misdelivery shift bonus (into the wallet, not
    towards the quota). Mega Migration's "all megas drop 2 Lost Parcels" replaces the one, it does not add one. Sea Fog
    waits for the Large Island.

163. **Payday's callouts and the run stats.** "Most damage" counts what a carrier's blows took off raiders (capped at
    the HP left, so a 1e6 blow on a 20 HP Swarmling is 20), not damage to constructs; "most built" counts placements and
    ruins rebuilt by hand, not Insured's free rebuilds or the debug showcase. A tie goes to whoever joined first (the
    first to reach the count), as most deliveries did. All three share one line so the card does not grow at 720p.

164. **Which rank opens the perk pool, and what "facility (sorter perks)" covers.** Doc 01 §5.2 says the archetypes
    and stamps of a lobby are "the union of the host's unlocks" and the kits each player's own; it says nothing of the
    perks. The Draft deals shared cards, so one rank must decide the pool: the host's, as for the stamps (a carrier
    who is dealt a card of their own by a reroll or the cap draws from the same pool). It is read once as the run is
    set up and kept, so a host leaving mid-run does not shrink or grow it. "Facility perk pool expansion (sorter
    perks)" gates the whole facility category of doc 10 §4.2, not only Extra Labels and Postmaster's Eye: the
    parenthesis names the pool's best-known cards, and splitting the category would leave rank 5 opening two cards
    that already wait for `bp_sorting`. The ranks are per perk in the content (`rankMin`), not per category in code.
    The playtest flag that opens the stamp tiers opens the pool too; both are what Postal Rank locks.

165. **Practice and the Daily Seed without a main menu.** Doc 09 §6 puts the practice seed on the main menu, which
    does not exist; the Lobby's host keys are where the world and seed are chosen, so practice is a Lobby key there
    (P) and so is the daily (O; doc 09 §2.2's seed field "random / enter / daily"). Practice reuses the test street —
    it is a short, fixed street made for learning the loop — with seed 1 and the first two shifts' quotas. "No raid"
    is read as no raid and no run event (Wildfire, the Inspector), and no stamps, so nothing hits a learner; the Draft
    between the two shifts stays (it is part of the loop). "Does not award XP" is read as the profile not counting
    the run at all (runs, wins, best score, deliveries, recent runs), so practice cannot pad the stats. The Daily
    Seed's "fixed stamp set" is a set marked in the content (Rush Hour + Heavy Load, both tier 1 so every rank can play
    the same daily) rather than one drawn from the date, so everybody's daily is comparable; its world is the Small
    Island (the rank-1 archetype). The UTC date is the server's (the host's machine), read once when the host chooses
    the daily; a Lobby left over midnight keeps the day it chose.

166. **A seed string pasted, not typed.** Doc 09 §2.2 has a seed field to enter; the Lobby has no text fields (its
    controls are keys over plates), and the strings are made to be copied (the [C] at Results) and shared in chat, so
    Ctrl+V pastes one from the clipboard rather than a field being typed into. A daily's string is an ordinary one: its
    seed and stamps played as a run of one's own (no date check). The stamps a string names must be open to the
    pasting host's rank, as if put on by hand; the whole paste is refused rather than half applied.

167. **Unlocks derived, not stored as truth.** Doc 08 §2.15 sketches a `content/unlocks.json` table of ranks; every
    entry of it already lives in the content (kit ranks, stamp tier ranks, perk rankMin, the reroll rank), and a second
    table could disagree with them. So the unlocks are computed from the rank and the content, and the profile's
    "unlocks" block is written as a record for whoever reads the file; the game never reads it back to decide anything
    (the rank does), so an edited file opens nothing. The Large Island (rank 3) and cosmetics (15+) are not built, so
    they are neither listed nor revealed; a rank-3 rise reveals nothing yet. (Since 7a the Large Island is listed from rank 3
    and revealed at the rise.)

168. **The top plate in the top left (Evan, 2026-11-27), superseding choice 55's top centre.** One small plate in the
    corner rather than four loose elements, so the world behind cannot be read into the numbers (nit 14 still holds);
    the order is the shift's line first (what Evan looks at most), then the gold, then the quota and its bar. The sizes
    were cut to the least that reads at 720p (14 / 18 / 12 px); the colour states are as before. The hint stays centred
    on the top row, since it is what to do next and was never part of the plate; at 1280 px it has 680 px at 18 px,
    540 px beside the top-right trackers, and shrinks rather than wrapping. The panels still hang from under the plate
    even where they would clear it sideways (the Draft's three cards reach x 260 at 720p), one rule for all of them.
    ADR-0018 placed the timer top left; the wallet's move from the top right is Evan's call, noted for an amendment.

169. **The Large Island, where doc 02 leaves room.** (a) As with the Small Island (choice 84) the island is the doc's
    size (1000 m) and the playable grid is the towns' frame in its south (330–520 × 132 m), not the whole island: the
    sim's map is flat and walled at its edge, and the towns, the inlet and the road are what is played. (b) The towns
    lie west of one another along the south coast, the Post Office's east, so that its main street keeps the east edge
    as the raiders' first way in; "water inlets or ridges" — the sim has no heights, so the second town is parted by an
    inlet and a third by a long road (80–96 m of dirt path). (c) "Dirt paths between towns" are 2 tiles wide like the
    streets (the doc says 1), so that vehicles and the routing graph use them unchanged; a road takes the district of
    the town it leads to. (d) Ferry lanes are marked, not run: nothing ferries on its own; the team's Rowboat at each
    lane's near end is how "never a soft lock" holds for a Land-kit team with no gold, and one boat is enough to come
    back with. (e) The two docks open from shift 4 like the Small Island's, not with their towns, so Cargo does not
    come before the team has had a Payday to buy a boat or truck. (f) No Arcade weighting is applied: there is no random
    archetype draw in the Lobby (the host picks with [V]); doc 02's 62.5 / 37.5 % would weigh such a draw, which
    nothing asks for yet. The Daily Seed stays the Small Island so that it is everybody's. (g) The seed string's tag is
    "LARGE" (`SeedStrings.Tag`: the map id's first word).

170. **Apartment Complexes, what doc 02 / 03 leave open.** (a) A complex replaces a house rather than being added, so the
    district counts the generators balance stay what they were and nothing else moves; its lot takes the gap to the
    next lot (lots then touch). (b) "At most 1 per medium town": exactly one where a house of the right districts has
    room; a large town (the Large Island's two-town case) also gets one, not two. (c) One destination with units, not a
    destination a unit: one interaction point (doc 03 §2.1), one mailbox label, one map marker; the unit lives in the
    mail's address only. (d) "Weights every unlocked address equally" counts each unit as an address, so a complex is
    a hot spot worth a belt or a truck stop — the point of it in the doc's district 4–5. (e) A unit the complex does not
    have is a wrong address, misdelivered like any other. (f) The Mail Room's boxes at the street, not a room inside:
    the sim has no interiors; the door is drawn for the look.

171. **The PO Box Bank's place and weight.** (a) Before the Post Office's hall on the street, not inside it: the sim
    has no interiors, and the verge row there is the only ground of district 1 the generator leaves free. (b) It is
    one address in the mail draw although its boxes are numbered: doc 03 §1.3 weighs addresses alike, but 8–16 boxes
    a few steps from the Intake would take half of shift 1's letters and with them the walk the shift is about; as one
    address it takes a house's share, the box still to be sorted. (c) Numbered past its street's last house, as a dock
    is (choice 169's fix), so its label is never a house's.

172. **Sea Fog, where doc 10 is short.** (a) "Boat speed −30%" is every boat's on the water, the team's and the depots'
    drivers', as a stat on the team's sheet like the other events' numbers; a land vehicle is untouched. (b) "Balloons
    do not spawn" is every airborne raider (the Balloon is the only one), for the shift the fog lies, raid pulses and
    led raiders alike; one already up stays. (c) "(Large Island)" as data: an event may name the maps it comes on, so
    the rule is not tied to an id in code. (d) The fog is drawn as a thick grey environment fog on every client, not a
    gameplay sight limit; the edge markers and world labels still show through it.

173. **Onboarding tips, where doc 09 §6 is short.** (a) "First run (per profile)" is a profile with no finished run
    (`Runs` 0; a practice run is not counted, so it keeps the tips for whoever starts with one); a profile from before
    the tips that has played sees none. (b) One tip at a time, on the hint's line, which is empty in Delivery: no new
    widget (ADR-0018), and in Prep the hint has its own words. (c) "Once the action is performed": the Intake's tip when
    the local carrier holds mail, the address's on a hand delivery of theirs, the belt's when they build a belt piece;
    "Raids start next shift" has no action, so it counts as read once shift 1's Payday comes with it shown (it comes in
    the shift's last minute at the latest). H puts the shown tip away for good, as doc 09's "dismissable". (d) The done
    list is the profile's `tipsDone` (doc 08 §3.8 has no field for it); what a carrier does counts even while no tip is
    shown. (e) The Lobby's "How to play" card is the Payday / Results card's plate on H, not a new kind of panel.

174. **Cosmetics, where doc 10 §8 and doc 01 §5.2 are short.** (a) Tints only: a uniform colours the jacket, a cap
    the cap; the default uniform stays the colour of the carrier's place in the team, so a team of defaults still tells
    its carriers apart. Truck liveries, mailbox skins and emotes wait (they need art or animation). (b) "15+ every
    rank": one cosmetic a rank from 15 to 25, uniform and cap by turns; the other four come from the doc's four
    achievements, one each. (c) "Zero-misdelivery run": three shifts or more played, some mail delivered and no
    misdelivery by anybody in the team, whatever the outcome (a one-shift run without a mistake is too cheap); "Victory
    with 3 stamps": three or more stamps on; a practice run earns none. (d) The server never sees a profile (doc 07
    §7.1), so it checks only that the look's indices exist; what is open is the client's to know, as with the rank.
    (e) The look is picked in the Lobby (U / J) and sent again on joining, in the Lobby or Prep.

175. **The Motor Boat to the second town (doc 11 §4), what the docs leave open.** Doc 11 gives the route a rate (380 a
    minute) and doc 04 the port's "loading face; belts and inserters connect", but nothing says how a town's letters get
    off a boat, and the Business Dock takes Cargo only. Choices: (a) the far town's harbour is a second Small Port the
    team builds, not a new building; no generated harbour is added (the dock is the island's own far-side quay). (b) An
    inserter whose back is a port's loading face unloads the boat lying in the bay, the mirror of the inserter that loads
    it; a belt cannot (a belt ending into the face loads, as before). (c) A house of the route is the far port's if that
    port is the team's port nearest its mailbox as the crow flies and the captain's own is not; houses the home port is
    nearest stay off the trip (their mail rides along and home). (d) The docks first, then the ports, each once; at a
    port the captain waits while pieces go out and leaves once none is left for that port's houses or none has gone for
    the 4 s a captain waits to set out — so a port with nothing behind its face costs a 4 s stop, not a stuck boat. (e)
    The inserter takes what its filter and its front allow, also mail that is not the port's; the filter is the player's
    tool. (f) "Load at a port or Business Dock": loading stays a port's (belt, inserter, hand into the hold); a Business
    Dock is somewhere to deliver Cargo, not to load from — no doc gives it a loading face.

176. **The shop's services, what doc 10 §3 leaves open.** (a) "Shows next shift's mail by street": bought in Prep, the
    shift about to be delivered (that is the next Delivery, and Forecast Desk tells the same); bought at Payday, the
    shift after; the same estimate as Forecast Desk (no RNG stream drawn ahead, so the replay rule holds), one feed line
    for everybody (ADR-0018: no panel). (b) "Per shift" is once a shift for the whole team, whoever buys; Prep and that
    shift's Payday are one shift. (c) Emergency PO Repair has no limit ("no" in the once-per-run column) but is refused
    at full HP, and caps at the bar; in Prep the Post Office mends itself anyway, so it is the Payday buy after a hard
    raid. (d) Services are not specials (not tagged) and have no number key while the shelf has more than twelve cards
    before them; a click buys.

177. **The free mail forecast, what doc 01 §2.1 / doc 09 §2.9 leave open.** (a) "Size class" is the mail kind (letters,
    postcards, small and large packages, Cargo: the kinds are the size classes). (b) It is free and for every team —
    the docs put it in the Prep preview and on the Payday card for all — while the Extended Forecast and Forecast Desk
    keep the street-by-street detail. (c) An estimate, rounded, like Forecast Desk's (no stream drawn ahead: doc 12
    M4's replay rule); it counts the carriers here when it is sent, as the quota preview does. (d) On the map it takes
    the route line, which in Prep with nothing in the hand only said to take mail; no new widget (ADR-0018). (e) A
    Payday that ends the run (the last shift, a missed quota) has none.
178. **The ec62063 playtest's map and hotbar fixes, what the report leaves open.** (a) A tag that does not fit its stack
    is drawn smaller (down to 8 px) rather than wrapped or shortened: "#3-10" and "Box 2" stay one word the player
    reads as the address. (b) The open map hides the tracker plates that would stand on it rather than dimming or
    moving them: the map is a short look and the plates are back when it closes; plates clear of it stay. (c) A street
    name may leave its street's middle, its street (beside it) and its size (12 → 10 px) to stay off the others, in that
    order; the "Opens in shift N" labels are placed after the names, as in N19.

179. **The N24 forecast by street, what the report leaves open.** (a) Merged by name, not told apart: the player reads
    a street by its name and the addresses run along the whole name ("13 Larch Lane" is one street on the sign), so a
    piece's id would be a distinction nobody can see. (b) "Per street" is the draw's own expectation: each address weighs
    the same (an Apartment Complex its units, a PO Box Bank one), the street streak of a batch left out — it moves
    pieces between streets already in the batch, not the mean much.

180. **N25's Payday forecast, wrap or shrink.** Both, in that order: the kinds and the districts are two lines (a break at
    the meaning's seam reads better than an autowrap mid-list, and an 18 px card line stays as big as its neighbours);
    a line still too wide shrinks down to 12 px rather than wrap, as the map's line does. The map's line in Prep stays
    one line: its panel has one row under the title.

181. **The dedicated server's shape.** A node of its own (`DedicatedServerNode`), not a branch of `GameSession`: the
    session is built around a local client (its `_Process` returns without one), and the server needs none of its
    feed, profile, interaction or build controllers. Everything testable is Godot-free in `src/Server/Dedicated/`
    (options, idle shutdown, snapshot, crash dump, the driver); the node feeds it a `Stopwatch` (ADR-0002: not the
    frame's delta), flushes ENet and quits with its status. `Engine.MaxFps` is 120 rather than the bots' 60: an idle
    frame costs microseconds and a tick then starts at most ~8 ms late instead of ~17. The command line is read strictly:
    a bad `--port`, `--max-players` (1–8), `--idle-shutdown`, `--world` or `--seed` exits 2 with the reason, because a
    server quietly on the default port is hard to find. The sim stays on the main thread (ADR-0002 §5 trigger recorded
    in section 10, no amendment needed).

182. **What "the last player leaves" counts.** Transport connections, the ones still knocking included: a joiner in the
    countdown calls it off as soon as it connects, not after its Hello. A carrier who lost the connection mid-run (doc
    06 §6: 120 s to come back) does not hold the server up: doc 06 says the server "continues while any player is
    connected", and with `--idle-shutdown` above 120 a host who wants the grace can have it. `--idle-shutdown=0` turns
    the shutdown off. It counts from boot while nobody has come (the brief's rule), so an unused server goes away too.
    The run's own empty-server grace is untouched and separate.

183. **The crash dump's contents and the exit status.** Exit 70 (EX_SOFTWARE), distinct from the game's 1–3. The
    snapshot of doc 07 §7.2 is refreshed at each Payday and also taken at boot (a crash in shift 1 still names the
    settings), and the dump adds a best-effort one of the moment (the world may be what broke: its own failure is
    written down instead). The default folder is the user data folder's `crash/` (`--crash-dir` for another). The dump
    is JSON (System.Text.Json, in the Server library) and has no reader in the game: it is for a person.

184. **The export on the box.** The templates were fetched once (the allowance of one ~1 GB download), only the two Linux
    x86_64 files kept and the archive deleted; `tools/export-server.sh` sets `MSBUILDDISABLENODEREUSE=1` because the
    export's own `dotnet publish` hung on another session's MSBuild nodes. `application/run/flush_stdout_on_print` is on
    in project.godot: a release export buffers stdout otherwise, and a server's log (and the smoke's wait for its port
    line) must see each line as it is printed; debug builds flushed already, so the editor and the box's runs are as
    before.

185. **Steam relay deferred** (doc 06 §2, doc 12 M5 "Steam relay path and direct IP both exercised"): there is no Steam
    code in the stack; only direct IP is exercised. Recorded, not built (out of this batch's scope).

186. **Where the bandwidth is counted for a real run.** In `ServerRuntime` (every `Send` and every received packet, payload
    bytes as design choice 146 reads doc 06 §4.2), not in a transport: it is the same for loopback, ENet and the
    conditioner, and it stays with the server for the report after a client has gone. The busiest second is counted by
    the server's ticks (30 to a second), so a loaded machine does not smear it.

187. **The network conditioner on the real path** (doc 06 §9; ADR-0011). A wrapper of the transport seam on each end
    (`ConditionedServerTransport`, `ConditionedClientTransport`, `NetConditioner`; Godot-free, in the Server library
    next to the loopback hub), not the OS (tc/netem needs root). Latency and jitter on every channel, loss on the
    unreliable one only (as `LoopbackHub`): a dropped reliable packet above ENet's reliability would be lost for good.
    No packet overtakes the one before it on its end (a jittered one waits), so the reliable channels stay ordered
    and the unreliable one stays as ENet sequences it; jitter then shows as bunching. A refusal's hang-up is queued
    behind the reason. `Flush()` stays off the interfaces: the owner keeps its concrete ENet reference and calls the
    wrapper's `Pump()` (what is due goes to the socket) before each flush. The server's ENet warm-up knocks around
    the conditioner (its 250 ms are no time for a delayed link). Flags: `--net-latency=MS --net-jitter=MS
    --net-loss=PCT` on `--server` and on `--join`; the CLI only (no menu, no HUD).

188. **The load test's factory** (doc 07 §8 "400 belt tiles … 5000 belt items"; `--playtest-factory=TILES[:ITEMS]`,
    `SimSettings.Factory`). Closed square rings of Conveyor Belts (side 8, then 6 and 4 where the Large Island's woods
    leave no room), laid as a run starts on free ground nearest the Post Office but kept off every street's edge (1
    tile), every mailbox (3) and the Post Office (10), because a belt carries whoever stands on it; only a ring's own
    tiles need the ground. Each ring gets its share of letters at once, evenly spaced, as the segment's whole state.
    Two quirks of the belts were found and left alone (no behaviour change in this batch; M5 leftovers): a loop's
    head is always a corner tile, which `EntryLane` takes for a side feed, so everything that comes round goes into
    one lane — the factory fills only that lane (6.8 letters a tile at 85 %, not 13.6); and a loop's seam passes a
    letter only once the one before it is a whole letter length on, so a ring flows at about 2 letters a second.
    Raiders that break a ring are not stopped; it is not mended. Reached on Large Island seed 1: 1504 tiles in 102
    rings, 4997 letters (seed 2: 1104 / 3707); 400 tiles hold 1300 letters.

189. **What the load test runs and judges.** One `--server --quick` and N `--bot --join` processes (`tools/loadtest.sh`;
    `soak.sh` keeps the host-bot shape). A shift above 1 makes the bots ask for it with `--raid --no-quota`, so the
    run stays in that shift's finale (QuickStart restarts a finished run at that shift). `--conditioner=RTT:LOSS` is
    put on every bot's end: RTT/2 each way (so the round trip is RTT), RTT/10 of jitter, LOSS % each way of the
    unreliable packets. Judged: container desyncs 0, bad packets 0 (both ends), server tick mean and p99 ≤ 8 ms (doc
    07 §8; the M0 2 ms only on the test map without a factory), RSS end and peak ≤ 512 MB, per client after the join
    mean down ≤ 40 kbps, busiest second down ≤ 80 kbps, mean up ≤ 8 kbps (doc 06 §4.2, payload as choice 146), the
    join state (a connection's first 5 s, `TrafficMeter.JoinBytes`) ≤ 2 MB (doc 07 §8), belt resyncs ≤ 1 per segment
    per minute (doc 12 M2's rate: a belt resync is the repair, a container desync the fault), every bot BOT OK and
    stacks delivered > 0 in all. A bot whose only failure is "delivered nothing" passes: on the Large Island at shift
    5 a short run can end before a bot's first trip does. The box runs the Debug build, and every tick figure says so.

190. **`--net-timeout=SECONDS` (load tests only).** This box's VM is at times frozen whole for 10–170 s (every process
    at once: the load test's `sleep 5` memory sampler skipped 173 s, the server logged an 89.8 s gap between two
    frames); after such a freeze ENet's own ~30 s peer timeout ended every connection ("Host lost" on all bots at
    the same tick). The flag lengthens ENet's peer timeout on both ends (`peer.SetTimeout(32, 5000, N s)`); without
    it ENet's default stays, so players are told of a lost host as before. The server logs every gap of more than
    0.5 s between frames as a `stall` (counted in the final line), and the load test runs once more when a figure
    missed in a run with 5 s or more of stalls (and, as asked, when only tick times missed on a busy machine).

191. **The raid's floor** (`--playtest-raiders=N`, `SimSettings.RaidersAlive`; doc 07 §8's "40 enemies"). The shift-5 raid
    of 8 bots reached 5–12 raiders at once in the first short runs (its pulses come and are fought), so a load test or
    benchmark can ask for N kept up through every Delivery: one a tick by the raid's ways in by turns, Raiders,
    Swarmlings, Archers and Wall Breakers in turn, inside the content's cap of 48 alive. Off unless asked.

192. **A guest who joins a run under way had two container desyncs at once** (found by the first load test: 2 of 3 bots
    joining a QuickStart run; the same for any guest joining in Prep). The server hands the kit's personal items to
    a joiner (doc 06 §6) before it writes the Welcome, so the Welcome holds the hotbar and inventory at version 2 and
    the queued version-2 deltas follow it; the client counted a delta it could not apply. Its mirror was right all
    along. Now a delta at or below the mirror's version is old news and skipped. `DedicatedServerTests`
    `AGuestJoiningInPrep_GetsTheKitsItems_WithoutADesync` and `BotsJoiningAQuickRunUnderWay_SeeNoDesync` fail without
    it. `ClientRuntime.LastDesync` / `LastBeltMismatch` now say what the newest one was about (the bot's line prints them).

193. **The server benchmark's shape** (`tools/bench.sh`, `tools/Bench`; ADR-0006 §8). A Release console host on Sim,
    Server and Client (the bots are the DeliveryBot clients; no Godot): a ServerRuntime over the loopback hub, 8
    clients in lockstep, the Large Island seed 1 at shift 5 (`RaidNow`, `NoQuota`), the 1500-tile factory, a raid kept
    at 40, 8400 ticks after 300 of warm-up, no wall clock in any decision. Tiered compilation off and workstation GC
    without concurrency (pinned, as §8 asks). The Sim reads no clock (ADR-0006): it tells an `IStepObserver` as each
    phase of `Step` ends (doc 07 §4's inputs, players, vehicles, drivers, automation, combat, mail, run), and the bench
    reads the clock and `GC.GetAllocatedBytesForCurrentThread` there; a world nobody watches pays a null check a phase.
    `ServerTickProfile` splits the rest of a tick (poll, events out, snapshot build / encode / send) and counts the
    bytes sent by what they carry. The clients tick on a thread of their own by strict turns with the server, so the
    server thread's allocations (and `--alloc-types`, the runtime's AllocationTick samples by type) are the server's
    alone; collection counts stay the process's. Every tick figure written down says Release (the bench) or Debug
    (the game on the box).

194. **The belts' far rendering** (doc 07 §5; `BeltLod`, `BeltItemsView`). Per segment, the distance from the camera to the
    nearest point of its tiles' box (the camera's height above the ground counted): far once past 64 m, near again
    inside 56 m (a band either side of 60 m, unit-tested not to flicker). A far segment's letters are not drawn and its
    tiles get one quad each of a "busy belt" shader (pale bands sliding along the belt by TIME, one shared material),
    laid again only when the far set changes; up close nothing changes. The client's belt sim, its checksums and its
    resyncs are untouched: only what is drawn changes. `--no-belt-lod` draws every piece at any distance (for a
    before/after capture); `BeltItemsView.EyeOverride` lets the smoke look from 100 m up.

195. **The client perf capture** (`--perf-capture=DIR [--perf-seconds=60]`, `tools/perf-compare.sh`). With `--bot`, the
    host's own bot plays; once the Delivery is under way with the factory up and 30 raiders in (or after 90 s), every
    frame is timed for the given seconds through the player's own camera and HUD, then five fixed views (the ring
    nearest the Post Office from near and from 100 m, the Post Office, the raid, the town from above) for 90 frames
    each; frame mean / p50 / p95 / p99 / max, seconds with a frame over 20 ms (the worst five), draw calls, primitives,
    objects, belt items drawn, video and texture memory, the adapter and resolution, into `perf.json` / `perf.md`. The
    bot's 60 fps cap and vsync are off while it measures (a capped frame time is the cap). Under a software renderer
    the report says so and holds each view 15 frames.

196. **Belt interest** (doc 06 §4.1, open since M2). The server keeps, per client, which segments have a part within 150 m
    of its carrier, looked at every 0.5 s (before the step, so a segment come within reach goes out whole ahead of that
    tick's moves and checksums) and again at once after any compile (a new segment's events must not wait for the next
    look; the compile itself sends every changed segment whole). A segment's checksums, added pieces and whole states
    go only to clients that have it; a hand-off to whoever has either end (the event keeps the segment it left, off the
    wire). Removals, pushes and the rest go to all. What leaves interest is left as the client last saw it: it is drawn
    far (doc 07 §5) long before 150 m, and coming back sends it whole. `BeltInterestTests`.

197. **The server fixes, and why each decides the same** (story 3b). (a) A raider's nearest construct of a class scanned
    every construct per class it asks for, on every tick it had nothing to go for: `ConstructField.OfClass` keeps each
    class's list in `All`'s order (rebuilt only on a build or a take-down), so the nearest, ties included, is the same
    one; and a construct whose middle is more than half a tile plus the best so far away is passed over without
    measuring (its body is within half a tile of its middle; a 1 cm margin covers rounding). (b) A hit on any construct
    moves `ConstructField.Version`, and the belts and pipes then rebuilt a string of every belt-like construct to learn
    that nothing changed; they keep the layout as numbers and compare in place (an empty

198. **The load test's bot looped at the Intake** (found by the per-client bytes of the bench: one client at 230 kbps,
    the others at 44). A DeliveryBot carrying mail no house of the map takes chose it as its target, found no house,
    went back to the Intake, could take nothing (its trip was full), closed it and chose the same stack again, every few
    ticks, and every open sent it the Intake whole; over a long run with the quota waived the backlog grows and so did
    the bytes (62.6 kbps a client averaged over 15 minutes in the bench). The bot now carries back across what no
    house takes and only targets stacks with a house (`DeliveryBotTests`, fails without it). The game is unchanged; that
    a player's every opening of the Intake sends its whole state stays noted (M5 leftovers). And `--net-timeout` now
    sets ENet's minimum timeout too (with only the maximum raised, a peer whose retries ran out during a 100 s freeze
    was still dropped after 5 s: one bot of the first after-fix long run).

 layout is where it starts, as
    the empty string was). (c) The snapshot baselines' dictionaries are taken from those that fall off the ring.

199. **N26: ids in the snapshot in a byte.** A player's id is its seat (`EntityClass.Player`, counter < 255) in one
    byte, 255 and the whole `u32` otherwise; an enemy's is the step from the previous enemy of the list (the world's
    list goes by spawn order) in one byte, 0 and the `u16` otherwise. Chosen over a coarser quantisation (it would
    change how raiders move on screen) and over a delta of the receiver's own state (it must stay exact, and the ids
    alone met the target): −24 B a snapshot (−950 B/s a client in the bench).

200. **N26: whole belt states into interest at most 64 letters a look, the nearest first.** A segment come within 150 m
    and not yet sent stays out of the client's interest (none of its moves, adds or checksums go) until a look sends it
    whole, so it is never seen half; the nearest go first, so what is drawn with its letters (within 60 m, doc 07 §5)
    comes at once and only far rings, drawn as a busy band, wait. 64 letters (~1 KB) a look keeps the worst second
    under 80 kbps beside a 24 kbps snapshot; a whole factory (~3000 letters in range) then takes ~25 s to come in. A
    compile lets into interest only the segments it changed (`BeltSegment.ChangedIn`), as their state is among its
    events; before, any segment walked near since the last look was let in without its state.

201. **The belt loop's seam.** Round a loop (a segment whose `Next` is itself) a letter is the same run: its lane is
    kept (`EntryLane` returns it as it is for `from == to`); it needs only the rearmost letter of its lane clear of the
    head (rear ≥ 0), as it does not move, only its position's origin does; and the checksum reads each lane from its
    lowest mail id round, the same order otherwise, so it is the same on server and client whatever the wrap point. A
    seam between two segments still asks a letter's length of room past the next head (`HasRoom`), as it did: not a
    reported bug, and a change there would change every belt line's throughput.

202. **A turret shot is drawn on at least one frame.** The tracer and muzzle flash show while the shot is under 0.1 s old
    by the client's clock or until the first frame has drawn it, whichever is later; on a fast machine nothing changes.

203. **The rejoin race: a silent connection of the same account gives its seat up.** Only where the join would be refused
    (a run under way, the world not paused, an account that is not 0), and only for a connection the server has not
    heard from for 30 ticks (counted in ticks run, paused or not). A live twin is still refused, so the existing rule
    "the account opens nothing more while its seat is taken" holds for anybody playing.

204. **No event for a ring's wrap.** A loop whose head is not a merger (`Ins` empty) is wrapped by `BeltNetwork.Step`
    on the client too (the same rule: the rearmost of the lane clear of the head); the server sends nothing for it.
    A merger-fed loop still goes by events (its turn-taking state is the server's).

205. **One symmetric codec.** `NetIo` (a struct over the writer or the reader) writes a field or reads it into the same
    place, so each event's layout is its `SimEvent.Io` and each message's one private `Io`, stated once for both ends;
    `EventCodec` keeps the type byte and a factory. The bytes are unchanged: `WireGoldenTests` fills every event and
    message field by field, compares the hash of what is written with what c8a7691 wrote, and reads it back to the same
    bytes (no protocol bump). `InputsMsg` and `SnapshotMsg` stay hand-written (their deltas and implied fields). A
    count read is checked against what is left of the message for every two-byte list now (it threw a little later
    on such a malformed packet before; the packet is dropped either way).

206. **Backpack and Big Pockets (`03 §3.1`, `09 §2.5`, `10 §1.2/§3`).** Backpack is a dedicated `8×2` `GridContainer`
    (`backpack`) on `Player`, gated by `HasBackpack`, shown below a divider row under `Inventory` in `InventoryPanel`.
    Big Pockets still adds +1/+2 `ExtraRows` to `player_inventory` above the divider (total carried rows: 2–4 without
    pack, 4–6 with pack), so items never cross the divider or shift coordinates. All starting kits equip a backpack
    (`"backpack": true` in `kits.json`), and the shop sells one (`150 g`, shift 1, `ShopKind.Backpack`, equips directly
    without grid space, `AlreadyOwned` if equipped) for carriers without one (resolving the `03 §4.4`/`06 §6` vs
    `10 §3` "late joiners" tension). Knockdown keeps the backpack equipped and drops Hotbar + Inventory + Backpack into
    a dynamically sized `death_bag` (up to 7 rows); 120 s rejoin grace keeps `HasBackpack` and contents; explicit
    unequip spills overflow to a lootable bag (never losing mail). Protocol bumped to `m5.3`.

207. **"Take all mail for this district" (`09 §2.5`, `§3.2`).** Added `RequestKind.TakeAllDistrict = 31` (`m5.4`) and
    the button next to Sort by address / Sort by size on external containers (and above the Intake manifest). Both ends
    resolve the carrier's current district via `WorldMap.DistrictAt(x, z)` (tile district, falling back to nearest
    street's district with lowest-id tie-break so the PO yard resolves to District 1). Transfers matching hand-carryable
    mail in `EntryId` order into Hotbar → Inventory → Backpack (partial take returns `Ok`; zero-move returns `NotMail`,
    `NotAllowed`, or `DoesNotFit`), with optimistic client prediction.

208. **Placing or dragging a belt onto an existing same-level belt re-orients or replaces it in place.** Any 1×1 flat
    non-ramp belt (`IsFlatBelt`) may be placed over another 1×1 flat belt on the same height level (`def.Level ==
    existing.Def.Level`) via `PlaceConstruct` or `PlaceLine`, shared between `BuildRules.CheckPlacement`,
    `SimWorld.Build`, `ClientWorld.PlaceState`/`LineStates`, and `BuildController`. Same-def same-rotation is a free
    idempotent no-op; same-def different-rotation re-orients free while preserving `existing.Hp` (preventing free-heal
    exploits or `Built` stat inflation); different belt tiers (`belt_mk1` ↔ `belt_mk2`) net new recipe inputs against
    phase/HP-scaled deconstruct refunds (returning `DoesNotFit` if refunds cannot fit in pockets). Items riding the tile
    migrate via `BeltNetwork.Compile`. Real blockers (other construct types, ramps, cross-level belts, ruins, street
    tiles for ground belts, water, fixtures) remain `Blocked`, and RMB hold-to-remove / `Q` pipette still act on
    `Ghost.Target`.

209. **Curved conveyor corners are neighbour-derived (zero wire change) with exact quarter-circle per-lane arc lengths.**
    `BeltNetwork.Compile` derives each flat non-ramp belt tile's incoming direction (`_inDir`) from its directional
    feeders (Factorio auto-corner rule): straight if fed from behind (including the Intake outfeed), if fed from both
    sides, or if unfed from either side; left or right 90° corner if fed exclusively from one side by a belt, splitter,
    merger, ramp, or sorter at the same height level (splitters, mergers, and ramps never curve). On a 2 m tile with
    `LaneOffset = 0.45 m`, corner arc lengths are exact quarter-circles: inner `r = 0.55 m` (`π/2 × 0.55 ≈ 0.864 m`),
    center/Cargo `r = 1.00 m` (`π/2 × 1.00 ≈ 1.571 m`), outer `r = 1.45 m` (`π/2 × 1.45 ≈ 2.278 m`), keeping world speed
    constant and tile-boundary seams continuous. Corners remain part of one `BeltSegment`, items are ordered by
    cross-section `TileProgress` with `ConvertPos` cross-lane frontier clamping, `PointAt` outputs smooth world `(x, z)`
    and continuous tangent `yaw`, and `EntryLane` checks `_inDir[to.Head]` so feeding a curved head preserves both lanes
    while side-loading a straight belt still forces that side's lane (choice 94). No protocol or wire fields changed.

210. **Sub-tick belt rendering previews against the per-lane frontier and freezes while paused.** `BeltItemsView` and
    Godot-free tests share `Client.BeltItemRender.ComputeFrontPositions` → `BeltNetwork.PreviewFrontPositions`, which
    advances each item over `TickFraction * TickDt` using the same per-lane `frontier`, `Stat.BeltSpeed`, and
    `PushMultiplier` as `BeltNetwork.Step`, clamping `ahead = 0` when `world.Paused`. Resting items backed up behind a
    dead end or full downstream segment therefore stay strictly stationary between ticks instead of extrapolating forward
    into the item ahead and snapping back at 30 Hz.

211. **Client release pipeline (`RELEASING.md`, `.github/workflows/release.yml`, `tools/export-release.sh`, `tools/release/`).**
    Added `Linux x86_64` and `Windows x86_64` client presets to `export_presets.cfg` alongside the unchanged
    dedicated-server preset (`dedicated_server=false`, `embed_pck=false`, `dotnet/include_debug_symbols=false`,
    `include_filter` adding `content/fonts/*` per choice 149, whose `.ttf.import` files are committed with `importer="keep"` so the raw fonts ship in the pck (as imported FontFiles they were left out and an export drew no text); Windows sets `application/modify_resources=false` for
    Linux cross-export and `debug/export_console_wrapper=0`), and set `config/icon="res://icon.png"` in `project.godot`.
    `tools/export-release.sh <linux|windows|appimage|windows-installer|all> [version]` builds portable zips (preserving
    Unix execute bits), a Linux AppImage (`tools/release/appimage.sh`, pinned `appimagetool` 1.9.1 with
    `--appimage-extract-and-run --no-appstream`), and a per-user Windows NSIS installer (`tools/release/installer.nsi`,
    MUI2, HKCU uninstall, Start Menu + optional Desktop shortcuts using `tools/release/icon.ico`, leaving save data under
    `%APPDATA%\Godot\app_userdata\Performative Mail\` intact) into `release-build/` (git-ignored) with `SHA256SUMS.txt`.
    Pushing a `v*` tag validates content (`tools/ci.sh content`), builds all four artifacts on `ubuntu-latest`, and
    publishes them plus `SHA256SUMS.txt` to a GitHub Release (`--prerelease` on hyphenated tags); `workflow_dispatch`
    uploads artifacts only.

212. **Host may dismiss Payday early.** Doc 09 §2.9 ("overlay for 20 s") and doc 11 ("long enough to read and buy")
    describe the default Payday duration, not a ban on closing once the report card has been read. `ContinueRunOp`
    now also accepts `RunPhase.Payday` from the host (`OpResult.NotHost` for guests) and runs the existing
    `EndPayday()` path immediately (next shift's Prep when the quota is met; Results on a missed quota or
    Practice's final shift; the Draft step it once led to is gone, choice 216). Without a host dismiss, Payday still lasts the full `paydaySeconds` (20 s) clock;
    dismissing early trades away remaining Payday shop time. Reusing `ContinueRun` keeps the wire format and
    `WireGoldenTests` unchanged (no protocol bump).

213. **Summary cards as clickable panels with Esc / Enter / Space dismiss.** While a Payday or Results summary card
    that the local player can dismiss is showing (`ClientWorld.CanDismissSummary`: host only, not hidden under the
    Payday shop), it is treated as a clickable panel (`MouseCapture.SetPanelOpen(true)` -> cursor visible and buttons
    clickable). On that card, `Esc` closes any open inventory/shop/map/build overlay first, and otherwise dismisses
    the summary without opening the Pause Menu (and without pausing solo play); once the summary is gone, `Esc`
    opens the Pause Menu again. `Enter` and `Space` dismiss instead of chat / jump while the summary is active, and
    `[G]` remains supported. Results shows visible buttons for "Play again (same seed)" / "Practise again", "New
    seed" (omitted in practice), and primary "Back to lobby"; Payday shows primary "Continue" (plus "Shop [C]" when a
    shift follows). Guests do not receive a working close button and keep normal `Esc` -> Pause Menu behaviour.

214. **Owner decision (Evan, 2026-12-05): endless Arcade runs and ~33% cheaper build costs.** Evan's words: *"we need
    to rethink some balancing, it is a little hard to get to the point of automation in a 5 run game. Maybe the game
    should not have a run limit, and make it cheaper to build things."* He explicitly chose (1) endless Arcade runs
    ending only on missed quota, Post Office destruction, all players disconnecting (60 s grace), or host quitting
    (removing the 5-shift limit and shift-5 Victory; Practice keeps its fixed 2-shift run ending in "Practice Done" via
    the legacy `RunOutcome.Victory` wire value so the wire stays compatible), and (2) cutting build recipe costs by
    ~33% (× ~0.67, rounded sensibly, never below 1 of any listed resource, keeping relative tier ordering; shop prices
    for consumables, tools, vehicles, blueprints, services, and `postOfficeRepairLogs` unchanged).
    - **Superseded design choices:** 25 (run ends in Victory after shift 5 — Arcade only; Practice keeps Victory),
      33 & 36 (Score & XP with `xpVictory = 50` and uncapped delivery XP — replaced by diminishing shift XP + 5-shift
      milestones + delivery/base XP caps), 53 (raids on shifts 2–5 only — extended to shift 2+), 59 (`--shift=N`
      clamped to 5 and `--no-quota` stopping after shift 5 — now unbounded up to wire byte safety cap `MaxShift = 250`),
      66 ("Draft after every Payday except the last" — Draft runs after every met quota in endless mode, skipped
      cleanly if the perk pool is exhausted), 133 & 148 (HUD/Results showing `Shift X / 5` and `VICTORY` — Arcade now
      omits `/ 5`, shows `best` shift when > 0, and has no Victory), 174 (`first_victory` / `stamped_victory` cosmetic
      achievements — now unlock on completing 5 shifts in a run, keeping IDs for save compatibility), 176 & 177
      (Extended Forecast / free forecast suppressed at shift 5's Payday — now active for every shift in endless runs).
    - **Shift N > 5 formulas (all integer-deterministic in `ShiftSchedule`):**
      - `baseQuota(N)`: shifts 1–5 unchanged `[600, 1100, 1800, 2700, 4000]`; for N > 5,
        `round(baseQuota(N-1) × 1200 / 1000)` (+20%/shift, cap 100,000,000), scaled by exact integer millionths table
        for `n ^ 0.65`. Solo factories hit their ceiling around shifts 9–12; strong 4-player factories around shifts 12–18.
      - Clocks: `prepSeconds` = 60 (shift 1), 90 (shift 2+); `deliverySeconds` = 240 (shift 1), 270 (shifts 2–4),
        capped at 300 (shift 5+).
      - Mail mix & districts: shift 6+ reuses shift 5's mature mail mix; no further districts unlock once all island
        districts are open.
      - Raids: `baseBudget` shifts 1–5 unchanged `[0, 120, 150, 250, 360]`; for N > 5,
        `min(10000, round(baseBudget(N-1) × 1150 / 1000))` (+15%/shift), `maxAlive = 48`, shift 5's weights/caps/leads
        reused for shift 6+, `megaChance` capped at 50% (×2 with Megamail), pulse 6 guarantees ≥ 1 Mega from shift 5+.
      - Postal Rank XP: `100 × min(shiftsCompleted, 5) + 50 × max(0, shiftsCompleted − 5) + 50 × floor(shiftsCompleted / 5)
        + min(2000, 5 × max(1, floor(teamDeliveries / players)))`, base capped at 4000 before `+10%/stamp` (Practice = 0).
      - Profile: `MetaProfile` gains `stats.bestShift` (migrated on load from `max(recentRuns[].shiftsCompleted)` if
        absent); `stats.wins` and `recentRuns[].victory` (`false` in Arcade) stay for backward save compatibility.
      - Wire: unchanged (`Protocol.Schema` & `WireGoldenTests` untouched; `RunOutcome.Victory` reserved for Practice).

215. **Owner decision (Evan, 2026-12-06): Starter Belt Pack (250 ¢) and Land kit 8+8 belt materials.** Because `belt_mk1`
    stays at its min-1 floor (`1 Plank + 1 Iron Ingot`), starting with wallet 0 and no planks/ingots previously forced a
    490 ¢ outlay (`plank_x20` 140 ¢ + `iron_ingot_x10` 350 ¢ = 82% of solo shift-1 quota) before laying the first belt.
    Evan approved two targeted additions (and explicitly not "one recipe places 3 belt tiles", leaving all belt/pipe
    recipes and `plank_x20`/`iron_ingot_x10` prices untouched):
    - **Multi-stack shop schema (`grants.items`):** `ShopKind.Item` now accepts either `{ "item", "count" }` (every
      existing entry loads identically, `Item` + `Count` + single-element `Items`) or `{ "items": [ { "item", "count" }, ... ] }`
      (`ShopGrant`, `ShopItemDef.Items`; `Item = null`, `Count = 0` when >1 stack so single-item count badges and smoke
      heal/payday single-item pickers stay clean). `ContentDb` validates every entry in `grants.items` (non-empty, cannot
      combine `item` and `items`, known item, `1..MaxStack`) and rejects any pack priced below the combined sell-back
      value of all its stacks after the 20% special discount (`96 ¢` for 8 Plank + 8 Iron Ingot vs 200 ¢ special price).
      Zero wire/protocol changes: shop catalog is content-only (`ShopBoughtEvent` / `ShopOfferEvent` carry `def.Index`).
    - **`starter_belt_pack` (`content/shop/shop.json`):** fixed shift-1 material special (`fromShift: 1`, `slot: "fixed"`,
      `tags: ["material", "special"]`), priced at **250 ¢** (200 ¢ on 20% special, beating both the 336 ¢ bundle
      unit-equivalent rate and 490 ¢ two-bundle outlay), granting **8 Plank + 8 Iron Ingot** (8 `belt_mk1` tiles).
      **`oncePerRun: false`** (repeatable): matches all other material bundles and lets a team buy a second starter belt
      line or rebuild after a raid without breaking late-game pricing. **Atomic `DoesNotFit` policy:** matches existing
      all-or-nothing shop rules — `ShopRules.Fits` simulates multi-stack placement on cloned containers (`Inventory →
      Hotbar → Backpack` for materials via `HotbarFirst`, same overflow rules as single-item buys) so a buyer with only
      one free cell gets `OpResult.DoesNotFit` with 0 gold spent and 0 items granted. `ShopPanel` widens its row cap from
      9 to 10 (`ShopTile.Width = 78`, `TileGap = 4`, `h_separation = 12`) so Supplies fits on 1 row even with `first_aid_kit`
      on special and Tools + Vehicles share a row within 1280×720.
    - **Land kit team stash (`content/kits/kits.json`):** added `plank ×8` and `iron_ingot ×8` to Land's **`team`** stash
      alongside `log ×10` (placed once per run in the PO chest, matching `log ×10` in Land/Sea and `iron_ingot ×10` in
      Pipes, avoiding 8× material duplication in 8-player co-op while letting a solo player pull them out and lay 8
      conveyor belts in Prep 1 with wallet 0 and no shop visit). Personal items (Backpack, Axe, Fiber ×4) and Bike are
      unchanged.

216. **Perks drop from enemies; end-of-round Draft removed (Evan, 2026-12-06 11:03 PM PT).** Evan asked: *"Is it
    possible for us to change the perk drops from something you get at end of round to a chance of dropping from
    enemies. Like risk of rain"* and explicitly picked: *"Drops only, remove the end-of-round draft."*
    `RunPhase.Draft`, `DraftOfferEvent`, `RequestKind.PickPerk`, `RequestKind.Reroll`, `DraftPanel.cs`, and
    `SmokeDriver.Draft.cs` are removed completely. `Payday` transitions directly to `Prep` (`shift < 5`, quota met or
    waived) or `Results` (`Victory` on shift 5 quota met; `QuotaMissed` otherwise).
    - *Superseded choices*: **66** (Draft dealing/when/ending/card keys/panel; stat sheet, rounding, Grace Period,
      Union Rep, and exclusion logic still hold), **75** (Draft clickable panel; general `MouseCapture` rules for
      Shop/Inventory/Esc still hold), **91** (personal rerolls — fully superseded), **101** (Shop keys → Draft grace —
      fully superseded), **155** (capped carrier fallback deal in Draft — superseded by choice 219), **164** (Draft
      wording only; host Postal Rank locked at run start still gates perk pools and Rank 4 Lucky Drops), **165**
      (Draft between Practice shifts — superseded; Practice still runs 2 shifts with no raid and no XP).

217. **Per-enemy perk drop table and deterministic drop-time rolling.** Each `EnemyDef` in `content/enemies/enemies.json`
    declares `"perkDrop": { "chance": <0..1>, "rarityWeights": [C, U, R] }`, validated by `ContentValidator`:
    Swarmling 2% (80/18/2), Wall Breaker 3% if killed (75/22/3; 0% on self-destruct), Raider 5% (70/25/5), Archer 6%
    (65/28/7), Hog Rider 10% (55/35/10), Balloon 12% (50/38/12), Giant 25% (35/45/20), Tank 50% (20/45/35). Mega
    enemies add `megaPerkChanceBonus` (+35%, capped at 100%) and `megaPerkRarityBonus` (+0/+15/+25); Rare weight also
    gains `+perkRareWeightPerShift` (+5) per shift beyond shift 1. All chance and rarity math uses integer permille
    arithmetic on the existing deterministic `"perks"` `RngStream` (no float drift). The perk itself is rolled at drop
    time so every player sees the same perk and rarity on the ground, filtered by prerequisites (`shiftMin`, `rankMin`
    against host `PerkPoolRank`, `builtAny`, `blueprintAny`, `vehicleAny`), exclusions, non-duplication of uncollected
    team perks already on the ground, and eligibility for at least one living, present player (falling back to any
    present player if all are down when a turret/spike gets a kill).

218. **Bad-luck protection and perk pickup despawn.** Two complementary rules in `content/balance.json` keep expected
    yield near or above the old Draft's per-player cadence (1 player: ~1.5–2 on shift 2, ~2–2.5 on shift 3, ~2.5–4.5
    on shifts 4–5; 4 players: ~5.5–6 on shift 2, ~6–7 on shift 3, ~7.5–10 on shifts 4–5):
    (a) **First-raid-wave guarantee** (`perkFirstRaidWaveGuaranteedPerPlayer: 1`): when a shift's first raid begins,
    it budgets `N = present players × perkFirstRaidWaveGuaranteedPerPlayer` guaranteed drops (excluding `Away` players);
    pulse 1 marks its `min(N, spawned)` highest-cost enemies (deterministic tie-break: Mega desc, then `EntityId` asc)
    with `GuaranteedPerkDrop = true`, and if pulse 1 spawns fewer than N enemies the unspent remainder carries over to
    pulse 2+ of that same raid (cleared on `EndRaid()` / `ClearCombat()`; fleeing unkilled grants nothing);
    (b) **Per-kill pity** (`perkPityStartKills: 6`, `perkPityStepChance: 0.10`): a run-scoped dry-kill counter
    increments on every non-dropping enemy kill and resets to 0 whenever any perk drops; from the 6th dry kill onward,
    each dry kill adds +10% (100 permille) to the next drop roll, reaching 100% by the 15th dry kill. Perk pickups
    last `perkDropDespawnSeconds: 300` (5 min, vs 120 s for normal loot) and remain on the ground through Payday so
    late-raid drops can be grabbed before the next Prep's `ClearCombat()` sweeps them.

219. **Walk-over pickup, strict 5-personal-perk cap, and team perks.** Perk drops use the existing walk-over model
    (`lootPickupRange` 2.5 m after `LootSettleTicks` 15 ticks / 0.5 s), scanning living present players in range
    nearest-first (tie-break by `EntityId`). A personal perk goes to the first eligible player; the 5-personal-perk cap
    (`personalPerkCap`) is strict (superseding choice 155) — a capped, maxed, or excluded player cannot pick up the
    personal drop, which stays on the ground for eligible teammates while a player-targeted `PerkPickupRefusedEvent`
    (rate-limited to 3 s per drop/player) shows a clear HUD reason. A team perk applies once to the whole team and can
    be picked up by anyone, including a player at the 5-personal-perk cap.

220. **Rank 4 reroll unlock replaced by Lucky Drops (+25% perk drop chance) + save migration.** Replaces Rank 4's
    former `"Second perk reroll"` (`rerollsPerRun`, `rerollSecondRank`) with `perkLuckRank: 4` and
    `perkLuckBonus: 0.25`: when the host is Postal Rank 4+ (or `--playtest-stamps` / `AllUnlocks` is active, locked at
    `SetUpRun()` alongside `PerkPoolRank`), enemy base perk drop chances are multiplied by ×1.25 (integer permille).
    (Trade-off vs doc 01 §5.1 *"Ranks unlock content, never stats"*: per Evan's direction to repurpose the reroll stamp
    sensibly, this raises perk drop frequency modestly without adding raw player stats.) In `MetaProfile`,
    `unlocks.rerolls` is replaced by `unlocks.perkDropBonus` (`0` or `25`); `MetaProfile.FromJson` migrates legacy
    `"rerolls"` cleanly (`>= 2 -> 25`, else `0`) so old save files load without error.

221. **Perk pickup visuals, HUD toast, wire bump (`m5.6`), and `--perk-drop-shot`.** `CombatEffects` renders each
    `PerkDrop` as a distinct glowing rarity-coloured 3D crystal with orbiting halo, ground ring, vertical light beacon,
    `OmniLight3D` (off in `--low`), and floating `SizedLabel3D` (`RARE · Postal Sprint` / `TEAM · UNCOMMON · Union Rep`),
    plus a pickup sparkle burst. On pickup, all clients show a rarity-bordered HUD toast (`PerkToast`, 4.5 s:
    `"Dana picked up Rare: Postal Sprint"` or `"Team perk: Union Rep — Uncommon (Dana)"` plus description) and an event
    feed line. `Protocol.Schema` bumps from `m5.5` to `m5.6` (removing `DraftOfferEvent`, `PickPerk`, `Reroll`,
    `WelcomeMsg` draft fields; adding `PerkDroppedEvent`, `PerkDropGoneEvent`, `PerkPickupRefusedEvent`,
    `WelcomeMsg.PerkDrops`, and `DropId` on `PerkPickedEvent`). `--perk-drop-shot --shots=DIR` (optional
    `--playtest-perks=ID`, default `postal_sprint`) spawns and kills a Horned Giant with a guaranteed perk drop ahead of
    the player on Larch Lane, captures `perk-drop.png`, walks over it to pick it up, captures `perk-toast.png`, checks
    assertions and glyphs, and exits with `SHOTS OK`.
222. **Ground belts along streets, axis rule, and walker non-carry (supersedes choices 77 and 99 in part).**
    Per Evan's 2026-12-08 decision, plain 1×1 level-0 non-ramp ground conveyor belts (`belt_mk1`, `belt_mk2`,
    marked with `placement.streetAlong: true` → `BuildingDef.StreetAlong`) may be placed on straight
    `TileType.Street` tiles only when facing along the street's axis. `WorldMap.StreetAxis(tx, tz)` derives
    `StreetAxisKind` (`None`, `EastWest`, `NorthSouth`, `Junction`) purely from the tile grid using
    `StreetWidth = 2`: a contiguous street run strictly longer than 2 (`>= 3`) along one axis and `<= 2`
    across it sets that axis; both runs `>= 3` (intersections, T-junctions, L-corners/bends, wide plazas) or
    neither `>= 3` (ambiguous 1×1/2×2 stubs) return `Junction` and are refused safely in all rotations.
    Across-street and junction placements (including flat-belt in-place re-orient/replace and `PlaceLine`
    drags) return `OpResult.AcrossStreet` (appended at the end of `OpResult`, keeping wire layout unchanged
    at `m5.6` while `buildings.json` bumps `ContentHash` → `Protocol.Hash`) with HUD guidance telling the
    player to cross with a Ramp and an Elevated Belt; elevated belts and buried pipes keep `onStreet: true`
    (any direction, including junctions), and non-belt buildings keep `OpResult.OnStreet`. To keep streets
    comfortable to walk on, `PlayerMovement.Step` skips belt carry when the belt stands on `TileType.Street`
    (belts remain walkable-over; off-street belts still carry). Added `--belt-street-shot`
    (`BeltStreetShotDriver.cs`) and a `SmokeDriver.Belts.cs` street-belt check. *(Superseded by choice 236:
    ground belts may now stand on any street tile in any direction — along, across, junctions, and L-corners —
    forming curved corners on streets normally; `OpResult.AcrossStreet` and `HudText.AcrossStreetReason` were
    removed while walker non-carry on street belts remains.)*

223. **Client-derived per-mail deadline timers (`mailWarnSeconds = 60`, no wire bump).** Every `MailItem` already
    replicates its shift-granular `DeadlineShift` (`SpawnShift + DeadlineOffsetShifts`), and `DeliveryRules` flips
    timeliness at `EndPayday()` (`50%` pay one shift late, `0%` after, `+2` complaint — unchanged). Rather than adding
    per-item tick clocks or wire traffic, `MailDeadline.TryGet` derives seconds remaining client-side from the
    replicated phase clock plus balance phase durations (`Prep`/`Delivery`/`Payday`, noted as estimates when Rush
    Hour, Overtime, or early Ready alter a phase), staying on protocol **`m5.6`**. Warning begins at
    `<= mailWarnSeconds` (`60 s`, `content/balance.json`), and the top-right `r = 6` radial pie fills against a
    one-Delivery-phase window (`DeliverySeconds(balance, shift)`) in green (`#2a8f4c`), amber (`#ffbf47`), or a full
    red disc (`#d93829`) with white `"!"` when late. Plain mail tiles also get a matching bottom band (`mm:ss` /
    `LATE`), while Cursed / Priority / Lost stacks keep their own bands and gain only the corner pie. Mixed-deadline
    stacks remain stackable (`CanStackWith` unchanged), display their soonest deadline (`ItemStack.SoonestDeadline`),
    and report partial lateness (`"(X of Y late)"`) in `GridView._GetTooltip`.
226. **Visual Build catalog screen, 3D thumbnail caching, and Build-mode input routing (doc 09 §2.7, §4).** To prevent
    grouped recipes like `recipe_vehicle_depot` from hiding behind shared number keys (`group: "storage"`), pressing
    **B** (pad **LB**) enters Build mode and opens a full-screen `BuildCatalogPanel` overlay showing all recipes grouped
    into client-derived categories (`Belts & Logistics`, `Sorting`, `Storage`, `Vehicles & Boats`, `Industry`, `Defense`,
    plus an `Other` catch-all — no content-schema change). Each card renders a lazily captured 128×128 transparent 3D
    thumbnail via off-screen `SubViewport`s (`BuildThumbnails`) using `ConstructsView.DrawPreview` (cached for the
    session, viewports freed when idle; falls back to a category-coloured footprint tile silhouette with monogram when
    `headless` or on the `dummy` renderer), plus footprint, have/need material counts (`ClientWorld.BuildHave`), quick
    key hint, availability state, and hover/focus detail footer. All cards (including dimmed blueprint/shift-locked
    ones) remain selectable so the ghost explains any placement lock. Opening the catalog is wired from
    `PlayerInputController` → `GameScreen` (not inside `BuildController.Toggle()`) so existing smoke/bot drivers stay
    unaffected; **Tab** (pad **Y**) toggles the catalog while in Build mode, **Esc** (pad **B**) closes only the catalog
    (`EscapeAction.CloseBuildCatalog`), **B** while open exits Build mode, and closing a panel swallows attack/jump
    input so the closing click/press never places a building. Zero sim, wire, or protocol changes.
224. **Restart to Lobby from the Pause Menu (`RequestKind.RestartRun`, protocol `m5.7`).**
    - *Separate request kind rather than overloading `ContinueRun`*: `ContinueRun` advances phase-specific gates
      (`Delivery` with stopped clock → `Payday`, `Payday` → next `Prep` / `Results`, `Results` → `Lobby`), so
      restarting mid-run uses a dedicated `RequestKind.RestartRun = 32` (`Protocol.Version = "m5.7"`). It is
      host-only (`OpResult.NotHost` for non-hosts) and valid in any non-Lobby phase (`OpResult.WrongPhase` in
      `Lobby`), reusing `SimWorld.ReturnToLobby()` so settings (world, seed, mode, Postage Stamps) and all
      connected players stay intact.
    - *Solo-pause handling*: `ApplyPauseRequests()` processes `RequestKind.RestartRun` alongside `SetPaused` so a
      solo host whose `SetPaused(true)` is in flight or active never deadlocks the restart request;
      `ReturnToLobby()` calls `SetPaused(false)` before `EnterPhase(RunPhase.Lobby, 0)`.
    - *Cleanup ordering & combat counters*: `ReturnToLobby()` clears constructs and vehicles *before* clearing
      `Intake` and calling `Spawner.Reset()` so belt/pipe mail returned to Intake during teardown is wiped rather
      than leaked into Lobby. `ClearCombat()` unconditionally resets raid edges, `RaidTick`, and `_earlyRaidDone`,
      while per-run raid pulse/budget counters reset in `ResetCombatRng()` (`ReturnToLobby()` / `SetUpRun()`) so
      end-of-run `BeginResults()` → `ClearCombat()` preserves `RaidPulsesSpawned` for summary/test inspection.
    - *Feed notice with zero new wire events*: `ClientWorld.PreviousPhase` records the prior phase on
      `PhaseChangedEvent`; when entering `RunPhase.Lobby` from any phase other than `Results` or `Lobby`,
      `EventFeed` posts `"Host restarted the run"` (instead of `"Back in the lobby"`).
    - *Pause menu UX*: The `Restart to Lobby` button is hidden in `Lobby`, enabled only for `Run.Host` during a
      run, and shown disabled with `"Only the host can restart"` for non-hosts. Pressing it opens a confirmation
      subview (`PauseMenuView.ConfirmRestart`) matching `ConfirmLeave`, which automatically closes back to Root
      if the run returns to Lobby or host ownership transfers away.
228. **Multi-level belt height solver (supersedes choice 99's single-level cap).** Belt levels are derived
    deterministically from `ConstructField` (and `WorldMap` ground anchors: Intake outfeed, sorters, inserters, pipe
    outlets) with zero wire/protocol changes — cached lazily on `ConstructField` keyed by its structural `_layout`
    counter so `BeltNetwork` and `PlayerMovement` share a single source of truth on both server and client. Each
    belt-carrying construct has a height delta (`+1` ramp up, `-1` ramp down, `0` flat belt / splitter / merger), a
    minimum entry level (`0` for ground pieces and ramp up, `1` for `belt_mk1_elevated` and ramp down), and a cap of
    `BeltNetwork.MaxLevel = 8` (17.6 m, well inside snapshot `i16 ycm` and sane for trestle rendering). Resolution runs
    Kahn topological propagation over geometrically compatible edges (preferring rear feeders over side feeders, then
    lowest valid level, so an overhead line ending beside a ground line never hijacks the ground line), breaks stalled
    cycles that have valid external offers in deterministic `(level, !rear, tileIndex)` order, and solves isolated
    unsettled cycles via Tarjan SCCs: height-balanced cycles (flat rings, rollercoaster loops) get their consistent
    minimum valid height, while height-contradictory cycles (e.g. a loop that gains or loses height) fall back to
    default per-piece levels so at least one edge has `OutLevel != InLevel` and never links. `Accepts` continues to
    require `OutLevel(from) == InLevel(to)`; mailboxes, depots, pipe inlets, trucks, inserters, and sorters continue to
    interact with level `0` only. `ContentDb` allows belt `level` in `0..MaxLevel` and `onStreet` for `level >= 1`
    (ramps stay off-street on verges).

229. **Standing and walking on ramps and raised belts (supersedes choice 99's ground-only walker floor).** In
    `PlayerMovement.Step`, a carrier's floor checks `terrain + BeltNetwork.SurfaceHeight + beltElevation` at `(x, z)`
    using the exact same half-level slope model as `BeltNetwork.HeightAt` (continuous across a ramp's two tiles and
    flat on raised belts, splitters, and mergers). To keep streets and ground walkable underneath overhead belts without
    teleporting upward, a grounded carrier adopts a belt surface only if it is at most `StepUpHeight = 0.75 m` above
    their current feet (enough for fast-sprinting entry onto a ramp's low end, far below level 1's 2.56 m or a ramp's
    1.46 m midpoint), and an airborne carrier lands on a belt surface only while descending (`VelY <= 0`) within
    `AirStepUp = 0.15 m` above their previous feet (so jumping underneath an overhead belt never snaps up onto it).
    When grounded and the floor drops more than `StepDownHeight = 0.50 m` (stepping off a raised belt or high ramp
    edge, vs walking downhill on a ramp or stepping off a 0.36 m ground belt), the carrier detaches (`Grounded = false`,
    `VelY = 0`) and falls under gravity. Carrying (`BeltUnder`) remains restricted to ground-level (level `0`, non-ramp)
    belts when the carrier's feet are actually at ground-belt height; ramps and raised belts are stood and walked on
    without carrying. Vehicles (`StepRide`) are unchanged: they stay on terrain ground and drive underneath elevated
    belts.

230. **Multi-level belt aiming, rendering, ramp HUD level, smoke and `--belt-ramp-shot`.** `AimBox.Built` accepts an
    optional `ConstructField` so elevated belts and ramps position their hit boxes at their actual level (deck-height
    box for raised flat belts, sloped span `[lowY, highY]` for ramps). In `BuildController.Aim`, when a belt-family
    recipe (`def.Carries`) is selected, the ray may pass through belt-family constructs to place on an empty tile past a
    ramp's high end or beside a raised belt, and when the builder stands on a raised surface (`feetElevation >= 1.0 m`)
    the aim plane lifts to foot level so extending a level-1/2+ line forward works naturally; aiming at an occupied belt
    tile or directly up at a belt deck still targets that construct for RMB removal and Q pipette. `HudText.RampNote`
    queries `BeltNetwork.PreviewInLevel` and prints `"up to level N"` / `"down to level N"` (and `PreviewInDir` /
    `ConstructsView` ghost rendering follow the predicted level, including drag lines). `ConstructsView.ElevatedTile`
    and `RampTile` draw full-height posts to the ground (adding low-end posts for ramps starting at level `≥ 1` and
    intermediate horizontal cross-braces at each level for tall trestles) and lift splitter/merger housings to their
    belt level; `ConstructHealthView` lifts damage bars accordingly. `SmokeDriver.Belts.cs` (grepped in `tools/smoke.sh`)
    builds a 2-level line across Larch Lane and walks the host up onto level 2 (`[smoke] belt ramps: ...`), and
    `--belt-ramp-shot --shots=DIR` (`BeltRampShotDriver.cs`) builds a 2-level line with live mail and the player
    standing on top, saving `belt-ramps.png` and `belt-ramps-side.png` (`SHOTS OK`).
227. **Belts can be built over bushes (Evan-approved, amending choice 72).** Dragged belt lines across grass were broken
    up by bushes because `WorldMap.IndexProps` nav-blocked every tile within `prop.Radius + NavRadius` (`0.42 m`) of a
    bush and `BuildRules.CheckTile` refused all nav-blocked tiles. Choices:
    - *Bush-only rule and belt family:* `WorldMap.IndexProps` records per-tile non-bush nav-blockers (`Building`,
      `Water`, `DeepWater`, or any non-bush solid prop) alongside the list of `PropKind.Bush` indices nav-blocking each
      tile (`BushesBlocking`) and each bush's footprint (`BushFootprint`). A tile with `IsBushOnlyBlocked(tx, tz)` is
      accepted by `BuildRules.CheckTile(..., allowBushes: true)` and the flat-belt replace branch of `CheckPlacement`
      strictly for belt-family constructs (`def.Carries`: `belt_mk1`, `belt_mk2`, `belt_mk1_ramp` across both tiles,
      `belt_mk1_elevated`, `splitter`, `merger`). Non-belt buildings, non-bush props (trees, boulders, fences, lamps,
      benches, houses, fixtures), and mixed bush + non-bush tiles remain `Blocked`, even if a sibling tile of a bush's
      footprint already holds a belt.
    - *Derived coverage, zero network state:* `ConstructField` refcounts standing `def.Carries` constructs on each
      bush's footprint tiles and exposes `BushCovered(propIndex)`, `NavBlocked(tx, tz)`, `HasSolidProp(tx, tz)`, and
      `BushCoverVersion`. Because both server and clients share the map-hash `WorldMap.Props` and replicate constructs
      already, no new message, `WelcomeMsg` field, wire bump, or map hash change is needed.
    - *Ruins do not cover:* When a belt over a bush is destroyed to 0 HP, `RemoveConstruct` uncovers the bush and
      `AddRuin` leaves `_bushCovers` unchanged, so the bush reappears (preserving its `NodeField` picked/depleted state).
      Rebuilding the belt ruin in Prep (or via Insured) calls `CheckPlacement` with the belt def and covers the bush
      again.
    - *Runtime solidity, harvest, push-out, and redraws:* While covered, a bush is skipped in `PlayerMovement`
      (`ResolveCollisions`, `Landing`, `Ashore`), `TilePathfinder`, `LineClear`, `BackOff`, `Steal`, `ParkingFree`,
      `InteractionController`, `MapLayers`, and `NodesView`, and refused by `SimWorld.HarvestOp` / `ClientWorld.NodeState`
      with `OpResult.Blocked`. When a belt is removed under a player standing at a bush's exact centre,
      `ResolveCollisions` chooses a non-solid, non-water push-out cardinal direction so a house-corner bush never traps
      the player against a wall. `NodesView` tracks `ConstructField.BushCoverVersion` (bumped only on 0↔1 bush cover
      transitions) so unrelated construct placement or damage triggers zero node-batch rebuilds.

231. **Single-house filters on Address Sorters and Pipe Outlets (`FilterKind.Address`) + two-level House Picker.**
    Reuses the existing 16-bit `FilterKind.Address` wire encoding (`0x8000 | destId`, no wire format change for filters)
    on `BuildingDef.FiltersAddresses` constructs (Address Sorter and Pipe Outlet) while leaving Vehicle Depot and Small
    Port route console behaviour unchanged. `MailFilter.Matches(WorldMap, in MailItem)` delegates `FilterKind.Address` to
    `DestinationDef.Takes(mail.Address)` so an Apartment Complex filter catches every unit (`1..Units`) and a PO Box Bank
    filter catches every box without needing per-unit filter entries; number-range filters remain deferred. Server
    `FilterExists` enforces unlock gating (`Map.OpensAt(dest, DistrictsEarly) <= shift` for addresses; district unlock for
    streets/districts) and refuses locked or unknown targets with `OpResult.BadRequest`. On the client, `FilterHousePicker`
    adds a Godot-free Street → House picker (6 entries/page to fit 720p cleanly, auto-skipping the street list when only
    one street is unlocked, accessible via `"House…"` on each output card or `[F]`) while preserving single-key `[1-3]`
    cycling (starting with `FilterKind.Street` and ending with `FilterKind.Kind`) for fast street/kind selection and smoke
    compatibility.

232. **Taking mail off conveyor belts: tap `E` vs hold `E` and `PickBeltItem` (`m5.8`).**
    Because belts already use `hold E` for pushing (+50% speed), taking mail off a belt shares `E` via a 0.2 s tap/hold
    split (`InteractionController.BeltPushHoldSeconds = 0.2`): releasing `E` before 0.2 s (or a sub-frame tap) sends
    `RequestKind.PickBeltItem(tx, tz)`, while holding ≥ 0.2 s enters push mode and suppresses pick on release; a fresh
    press is required on the belt so closing a nearby panel with `E` never accidentally picks off a belt behind it.
    `BeltNetwork.FindItemOnTile` picks the front-most piece whose visual centre (`max(0, pos - length/2)`) sits on the
    aimed tile (falling back to body overlap, tie-breaking lanes by distance to the carrier) so a wrong-address item jammed
    at a mailbox on the last belt tile is always taken first and immediately unblocks the lane behind it. Placement follows
    the `QuickMove`/`TakeAllDistrict` pocket order (merge-first across Hotbar, Inventory, Backpack, then free space),
    refusing with `OpResult.DoesNotFit` (full pockets) or `OpResult.NotAllowed` (non-carryable Cargo) without mutating the
    belt, and replicates over the existing `BeltItemRemovedEvent` + `ContainerDeltaEvent`. `Protocol.Schema` bumps to
    `m5.8` (`"m5.8;Kinds:+pickBeltItem;"`, on top of restart-to-lobby's `m5.7`; request kind 33).

233. **Honest enemy wind-up timeline via reliable `EnemyWindupEvent` (`m5.9`).** Enemy bodies continue to interpolate
    5 ticks (`167 ms`) behind `ServerTick` from unreliable 10 Hz snapshots so movement stays smooth without extra
    bandwidth, while attack timing uses the un-delayed `ServerTick + TickFraction` timeline (Option ii rather than
    server-side enemy rewind). Whenever any enemy commits to `EnemyState.Windup`, the server emits a 23-byte reliable
    `EnemyWindupEvent` (`Enemy`, `Kind`, `StrikeTick`, `WindupTicks`, authoritative `X`/`Z`, `Reach`). Because enemies
    stop walking during their 12-tick (`0.4 s`) wind-up, the interpolated body finishes stepping onto `(X, Z)` during
    the quick weapon lift (`0..35%`), holds cocked (`35..78%`), and snaps through the downswing (`78..100%`) so the
    visual impact pose lands at `nowTick == StrikeTick` — 0 ticks error relative to server damage arrival, 100%
    deterministic, and identical for players and constructs. `Protocol.Schema` bumps `m5.6` → `m5.9` (`EventType` 79,
    `EnemyWindupEvent=23:8840128a`); 40-raider / 8-client bandwidth increases by only `+2.8 kbps` mean (`26.8 kbps`
    vs `40 kbps` budget).

234. **Exact player melee reach (zero player `WindupSlack`), frontal hemisphere, and Wall Breaker `0.4 s` fuse.**
    Against players, melee strike resolution removes the hidden `0.6 m` `WindupSlack` so judged reach equals visual
    reach `AttackRange + Radius` (`MeleeTriggerMargin = 0.15 m` ensures enemies step inside reach before committing so
    crowd separation bumps do not whiff stationary players; `ConstructWindupSlack = 0.2 m` remains for immovable
    constructs and the PO). Non-Siege melee (`barbarian`, `swarmling`, `hog_rider`) also checks that the player stays
    within the committed frontal hemisphere outside point-blank `e.Radius + playerRadius` so circling behind dodges;
    Siege (`giant`) keeps a 360° slam matching its circular ground ring. Wall Breakers gain a data-driven
    `traitParams.fuseSeconds: 0.4` (`12` ticks) wind-up before `GoOff()` so players can react, step outside the `1.9 m`
    player-centre blast radius, or kill the runner mid-fuse to cancel the explosion (at a modest reduction in solo
    Wall Breaker lethality against alert players/turrets).

235. **Simulated enemy projectiles (`enemyArrowSpeed`, `enemyBombFallSeconds`) and heavy/AoE ground ring telegraphs.**
    Archer arrows (`enemyArrowSpeed: 24` m/s in `balance.json`, sub-stepped at `0.25 m`, `playerRadius + 0.15 m` hit
    radius) and Balloon bombs (`enemyBombFallSeconds: 0.5` s / 15 ticks) are now server-simulated projectiles instead
    of instant damage on release tick, with `EnemyShotEvent` emitted on launch and `CombatEffects` matching the exact
    sim speed, fall duration, and blast radii (`1.5 m` Wall Breaker, `2.0 m` Balloon). `EnemiesView` projects cheap
    unshaded ground rings (rim + expanding fill disc, `TopLevel = true` locked to authoritative strike `(X, Z)` so
    they never trail behind 5-tick movement interpolation) scaled to exact player-centre `Reach` for `Heavy` (Giant,
    Tank), `Fuse` (Wall Breaker, paired with a pulsing fiery-orange overlay flash), and `Bomb` (Balloon hoist and fall).

225. **Slower quota curve (Evan 2026-12-09).** Evan's words: *"The game needs to scale a little slower in terms of
    quota."* Pure data change in `content/balance.json` (no code changes in `src/`), tuning the quota parameters of
    design choice **214** while leaving shifts 1–2 (and Practice's 2-shift run) and raid wave budgets untouched:
    - `baseQuota`: `[600, 1100, 1800, 2700, 4000]` → `[600, 1100, 1570, 2240, 3200]` — shifts 1–2 stay `600 / 1100`,
      shift 5 drops by exactly 20% to `3200`, and shifts 3–4 follow geometric interpolation between `1100` and `3200`
      rounded to 10 ¢ (`1570`, `2240`; −12.8% and −17.0%).
    - `baseQuotaGrowthPermille`: `1200` → `1160` (+16%/shift beyond shift 5, cutting the +20% endless growth increment
      by 20%). With Delivery capped at 300 s and mail value inflating +10%/shift linearly, required physical throughput
      beyond shift 5 now rises ~1.08–1.12×/shift instead of ~1.12–1.15×/shift, pushing typical endless ceilings later
      (strong solo ~shifts 13–16 vs 9–12; strong 4-player ~shifts 16–24 vs 12–18).
    - **Side effect on solo Cargo onset (choice 114(d)):** because `spawnValue = round(quota × 1.6)`, solo Cargo's 15%
      share on shift 5 (`768 ¢ < 840 ¢`) and shift 6 (`891 ¢ < 900 ¢`) now falls below 1 crate (`600 × shiftMult`) and
      hands its share to Large Packages until **shift 7** (`1034 ¢ ≥ 960 ¢`). Co-op groups are unaffected in practice
      (2+ players still cross 1 crate on shift 5 at `1205 ¢ ≥ 840 ¢`, and 4+ players on shift 4 at `883 ¢ ≥ 780 ¢`), so
      `content/mail/kinds.json` and `mix.json` are left untouched and solo Cargo tests (`DockTests`, `LargeIslandTests`)
      now exercise shift 7.
236. **Ground belts across streets and street corners (supersedes choice 222; extends choices 77 and 99).**
    Per Evan's 2026-12-09 playtest feedback (*"belts should be able to go across streets, how could delivery work
    if you can't put a curved belt"*), `BuildRules.CheckStreet` now allows `BuildingDef.StreetAlong` ground belts
    (`belt_mk1`, `belt_mk2`, keeping `placement.streetAlong: true` in `buildings.json`) on any `TileType.Street`
    tile in all 4 rotations — along, across, T-junctions, and L-corners — so straight crossings and curved belt
    corners form and deliver across streets like anywhere else. Non-belt constructs (walls, ramps, splitters,
    mergers, sorters, inserters, regular pipes) remain refused with `OpResult.OnStreet`; elevated belts and buried
    pipes (`onStreet: true`) and walker non-carry on street belts (`PlayerMovement.Step`) are unchanged. Removed
    `OpResult.AcrossStreet` (previously the final byte enum value `51`, so removing it shifts no other values and
    keeps `Protocol.Schema` at `m5.9`, `ContentHash` at `acd442e5`, and all `WireGoldenTests` hashes identical)
    along with `HudText.AcrossStreetReason` and its two switch arms. `WorldMap.StreetAxis` remains intact as a
    read-only street geometry helper. Updated `SmokeDriver.Belts.cs` / `tools/smoke.sh` to build an across-street
    belt forming a street corner, and updated `BeltStreetShotDriver.cs` / `Boot.cs` with `--wait-players=N` and
    `--belt-street-guest` for two-client crossing, corner-delivery, and walker non-carry verification.
237. **Apple Watch blueprint (`bp_watch`) and top-right corner minimap (extends choices 119 and 168; ADR-0018 amendment to file).**
    Per Evan's 2026-12-09 request (*"add a blueprint for an apple watch, it will give you a minimap"*):
    (a) **Team blueprint without recipes**: `bp_watch` ("Blueprint: Apple Watch", `kind: "blueprint"`, 350 ¢, shift 1+, fixed slot, tags `["blueprint"]`) follows the existing team-owned once-per-run blueprint model (`SimWorld.OwnsBlueprint` / `ClientWorld.ShopOwned`, automatically granted in Debug World's Unlimited mode), requiring zero protocol changes (stays `m5.9`, all `WireGoldenTests` unchanged). `ContentDb` / `ContentValidator` already allow a blueprint that gates no build recipe, `BuildCatalog` iterates recipes only, and `ShopPanel`'s Blueprints row fits all 9 blueprint tiles on one line.
    (b) **Placement & hiding**: placed in the top-right HUD corner inside `Hud.SafeMargin` (`180×180 px`, `x = [1072, 1252], y = [28, 208]` at 1280×720) — the only corner clear of the top-left shift/wallet/quota plate (choice 168), bottom-left health/event feed, bottom hotbar, and bottom-right trackers. Registered in `Hud.KeepClear()` and `Hud.FitHint()`, and hidden whenever `MapPanel`, `Shop`/`Inventory` (including containers/filters), `BuildCatalog`, `PauseMenu`, or the Payday/Results overlay is up (so it never competes with `PanelDodge.TrackersFromTop`). **ADR-0018 amendment to file: a corner minimap widget (client-only, behind `bp_watch`)**.
    (c) **Presentation & reuse**: client-side `MiniMapView` (Godot-free, tested) + `MiniMapPanel` (throttled to ~15 Hz) keep the local player arrow dead centre in a north-up `60 m × 60 m` (`30 m` radius) window, clipping the town-texture slice near map edges via shared `MapPanel.EnsureTownTexture` / `BuildTownTexture`, drawing belts/pipes and waiting-mail highlights via shared `MapLayers.CollectBelts` / `CollectMailHouses`, showing other carriers inside the window as coloured dots (clamped inside border padding) and hiding players outside the window. Verified via two-client `--watch-shot` / `--watch-guest` (`WatchShotDriver`) and `SmokeDriver.Shop.cs` (`[smoke] watch:`).
238. **A carrier at a truck's wheel is paid for the mail the truck hands out (bug fix).** Doc 04 §3.1 lists "Truck,
   one player, presorted: 25 items a minute" but nothing let a player's own truck deliver; only a hired driver or a Dock
   did. Choice: in Delivery, a land vehicle with a loading face (the Mail Truck) with a carrier at the wheel, held still
   within `npcStopReach` of a house's mailbox, puts that house's mail into it at the box's insert rate by belt rules (never
   a guess), and the carrier is credited. No hire is needed; a hired driver's route houses stay the driver's. Server-side
   only, no wire change.

239. **No build count limits (Evan 2026-12-09).** Evan's words: *"Also remove build limits (trucks per player etc)"*.
    Removed: (a) the counter's and the build placement's "one of each kind of vehicle for each carrier" (`OnePerCarrier`);
    (b) "one Vehicle Depot per two carriers rounded up" (doc 04 §3.2; `DepotLimit`), including ruin rebuilds and the insured
    auto-rebuild. Kept: `NoParking` (physical free spot by the counter), all placement rules and costs, `AlreadyHired`
    (one NPC driver per depot per shift: a hire rule, not a build limit), perk caps. `OnePerCarrier` and `DepotLimit` stay
    in the `OpResult` byte enum unused so nothing is renumbered; protocol stays `m5.9`.
240. **FPS cap choices and default.** Choice: the Settings screen offers Unlimited, 30, 60, 120, 144, 240 as a
   `< value >` picker; the default is Unlimited, which is what the client did before. The cap is client-only and is not
   applied in headless runs or the dedicated server.
241. **Parcels pay about a third, and the quota follows the gold per piece (Evan 2026-12-09).** Evan asked that non-letter mail generate less gold and picked "A third (10 / 23 / 53 / 200)". Choice: `baseValue` small 10, medium 23, large 53, cargo 200; postcards and letters unchanged. The quota is lowered so a shift stays about as hard: because the spawn budget is in value, the expected income per unit of piece handling is the gold per piece of the spawned mix (count-average over the value-share mix), and `baseQuota` is scaled by the new/old ratio of that per shift: [480, 860, 1190, 1700, 2360] (shift 1 set to 480, not 470, so the solo bot still clears it), growth +16% kept. An alternative that counted inventory grid cells instead of pieces gave a bigger cut (0.52–0.66) and was not used.
242. **Minimap guide route shares `MapGuide`, throttles recompute to 0.25 s, clips to the window, and pins off-window targets (Evan 2026-12-10; extends choice 237).** Per Evan's *"implement the suggestion"* for *"Minimap should show route pathing like the normal map"* (Trello `QyZetrX2`):
    (a) **Shared `MapGuide` & colour**: `MiniMapPanel` reuses `MapPanel.Guide` (via its existing `townSource` reference, falling back to its own `MapGuide` when standalone) and `MapPanel.Route` (`#ffbf47`), which is safe because `MiniMapView.ShouldShow` hides the minimap whenever `MapPanel` is open. Hiding the minimap clears only `MiniMapView`'s projected state (`ClearRoute`) so `MapPanel` keeps its guide intact.
    (b) **0.25 s route throttle & allocation-free update**: route recomputation runs immediately on becoming visible and at most every `MiniMapView.RouteIntervalSeconds = 0.25 s` (≤ 4 Hz) while visible; the 15 Hz redraw only re-projects existing `MapGuide.Points` around the player's current centre. `MapGuide.Update` no longer allocates a container array (uses an allocation-free cell scan over Hotbar, Inventory, and ActiveBackpack); `RoutingGraph.Route`'s pre-existing Dijkstra array allocation in `src/Sim` is left untouched as an acceptable ≤ 4 Hz cost.
    (c) **Clipping & pinned target marker**: surviving segments (after `SegmentOverlapsWindow` AABB reject) are projected and clipped strictly to `[0, sizePx]` via Liang-Barsky (`MiniMapView.ClipSegment`) into a pre-sized reusable `List<MiniMapRouteSegment>`, drawn with `DrawLine` (3.5 px dark outline pass then 2 px amber pass). Targets inside the window draw a scaled filled amber circle + ring; targets outside the window pin to the inner edge via `MiniMapView.ClampToInner` (`TargetInWindow == false` / `TargetPinned == true`) and draw as a distinct hollow amber ring. Client-only, no protocol or content change.
243. **Mail Cannon Free-for-All epic (FFA-001..005, PRs #133–#137; protocol `m5.10`–`m5.11`; docs 01 §10, 05 §8, 09 §2.13 & §4).**
    (a) **Mode & Evan's core rules (FFA-001, PR #133)**: separate `RunMode.Ffa` toggled host-only in the Lobby (`[I]`, plate `"Free-for-All · mail cannon"`, locked to Small Island with no Postage Stamps), reusing `Prep` as a fixed 5 s countdown (Ready disabled) and `Delivery` as the 8 min (480 s) match before `Results` (`Generating -> Prep -> Delivery -> Results -> Lobby`, plus host `Restart to Lobby`), with mail economy, quota, wallet, shop, raids, run events, Payday, death bags, and Postal Rank XP disabled via `RunModes` helpers. Protocol `m5.10` adds `Global` mode bit `16`. Co-op modes — including `M3AssertionTests.NoFriendlyFire_TheHammerTheCannonAndTheSlingshotHurtNoCarrier` — stay unchanged.
    (b) **Combat, ammo pickups & respawn (FFA-002, PR #134)**: weapon is the existing mail cannon (40 AoE damage vs 100 HP, detonating on living non-protected enemy players on touch or proximity fuse), with Lead's defaults keeping hammer (25) and Slingshot (12) damaging players at current values and `ffaStartAmmo = 2` on match start/respawn; no self-damage; spawn protection blocks damage/fuse and ends on dealing damage. Ammo comes from 12 deterministic spread-out Small Package pickups (`ffaPickupCount = 12`, `ffaPickupAmmo = 3`, `ffaPickupRespawnSeconds = 15`). Knockouts clear carried ammo with no death bag, respawn in 3 s (`ffaRespawnSeconds = 3`) at the spread-out land spawn maximising minimum distance to living players, and grant 2 s fixed protection (`ffaProtectionSeconds = 2`, no yard carry-over).
    (c) **Scoring, sudden death & trade kills (FFA-003 PR #135, FFA-004 PR #136)**: protocol `m5.11` adds `PlayerDied:+u32 killerPlayer`, `Results:+u32 winner`, and `Global:+suddenDeath bit 32`. First sole leader to `ffaKillLimit = 20` wins immediately; at 8 min a sole leader wins, a 2+ leader tie enters 60 s sudden death (`ffaSuddenDeathSeconds = 60`, next sole leader wins), and a surviving tie ends as a Draw (`Winner = EntityId.None`). Trade kills: an explicit attacker (e.g. an in-flight cannon shell) still credits its owner even if the owner died or respawned before impact, unless disconnected or away; `LastAttacker` fallback still requires a living player.
    (d) **FFA HUD, `Tab`/`[I]` split, Results trackers & known limit (FFA-004 PR #136, FFA-005 PR #137)**: compact widened FFA top-left plate (`FREE-FOR-ALL   MATCH mm:ss  ·  X / 20 kills` / `SUDDEN DEATH`, wallet/quota/tally hidden), kill feed naming killer/victim, whole-second `KNOCKED OUT  ·  back in N` countdown -> `PROTECTED   ·   N s`, and Tab-held live ranking overlay during FFA match phases (`Prep` / `Delivery`) moving keyboard Inventory / Build catalog to `[I]` (gamepad `Y` unchanged; `Tab` unchanged outside FFA match phases). On FFA Results only, `HudText.PostOfficeTracker` and `HudText.RankTracker` both return `""` (cached in `Hud.cs`, zero per-frame allocations) while the gold readout stays hidden across FFA via `!RunModes.HasMailEconomy` / `HudText.Wallet`, so Post Office HP, Postal Rank, and gold are all hidden on FFA Results while FFA Lobby and co-op modes (Normal, Practice, Daily) stay unchanged. Known limit: a client reconnecting by account into FFA `Delivery` counts only post-rejoin kills until authoritative `Results` arrives, because `Welcome` carries no per-player kill counts (fixing it needs `m5.12`).
244. **Perk choice mode (ML-50 part 1; protocol `m5.12`; docs 01 §2.5 & §4.2, 10 §4.5, 09 §2.2 / §2.6 / §2.10 / §4).**
    (a) **Server-authoritative Lobby flag & toggle-off parity**: `SimSettings.PerkChoice` / `RunState.PerkChoice` defaults to `false`, rides `Global` bit `64` (42 B wire size unchanged) via host-only Lobby `RequestKind.SetPerkChoice` (`[L]`), is copied into `RunState` at run start, and is preserved across Restart to Lobby and subsequent runs. When OFF, the drop-roll, pickup, event, and toast paths execute untouched (verified bit-for-bit against pre-change `origin/main` digest `720aa21b`). Tracker plates (`Hud.TrackerWidth`) are widened from 330 px to 360 px so the longer `"[L] turn perk choice on/off"` mode keys line fits with 10 px spare in every Lobby mode without overflowing; Daily + Perk choice shortens the Lobby plate to `"Daily YYYY-MM-DD · Perk choice"`, and FFA omits the `" · Perk choice"` plate suffix since no perks drop in FFA.
    (b) **Rarity-only drops & zero-allocation offer edge trigger**: choice drops hold `Perk = null` and `Rarity` only (transmitted as `PerkDroppedEvent.NoPerk = 255` + `Rarity` in both `PerkDroppedEvent` and `WelcomeMsg.PerkDrops`), so clients never receive a hidden concrete perk id. `StepChoiceDrop` tracks per-seat range membership in a `uint InRangeMask` bitmask and fires `PerkChoiceOfferEvent` (or `PerkPickupRefusedEvent` with `NoPerk` when nothing of that rarity is eligible) only on the 0→1 entry edge — 0 B/tick allocated in steady state and no offer spam while standing on a drop after cancelling. Both offer construction and `RequestKind.ChoosePerk` validation call `SimWorld.CanChoosePerk` (`InPool` + `PrerequisitesMet` + `CanTake`) with no duplicated rules; valid confirms reuse `Grant`.
    (c) **Real-time chooser, races, death/leave/despawn & known limits**: `PerkChooserPanel` opens only for the picking player without pausing the match, supports mouse, keyboard (`Up`/`Down`/`W`/`S`, `Enter`/`Space`, `1`–`9`, `Esc`), and gamepad (D-pad/stick, `A`/`B`), hides crosshair/minimap, and refreshes options if a teammate claims another perk while it is open. Races resolve deterministically in server tick/request order (first valid confirm wins and consumes the drop; later confirms fail with `UnknownEntry` and close the loser's chooser). Death, disconnect, drop despawn, or leaving `Delivery`/`Payday` closes the chooser client-side and rejects late confirms server-side. Known limits: a mid-run reconnect does not re-open an in-flight chooser from `Welcome` (stepping onto the drop opens a fresh offer immediately), and in FFA mode no enemies or perk drops spawn even if Perk choice is ON.

245. **Perk codex in the Main Menu (ML-50 part 2, Evan 2026-12-13; docs 09 §2.1 & §2.14).** Choice: the Perk codex is a Main Menu view built directly from `ContentDb.Perks` (`Name`, `Scope`, `Description`, `MaxStacks`), with nothing hard-coded so content additions appear automatically. Perks are grouped by `PerkRarity` in enum order (`Common`, `Uncommon`, `Rare`, omitting empty rarities) and sorted deterministically within each group by `Name` (ordinal, case-insensitive) then `Id`. It is rendered once at menu setup inside the existing Main Menu card using a vertical `ScrollContainer` (`PerksScroll`) with a pinned Back button outside the scroll (Esc also returns to Home). The stacks line shows `Max stacks: N` for every perk including team perks (team perks remain unique per run regardless). Client-only, so neither the wire protocol nor the balance/content hash changes.
246. **Perk rebalance to 100 stacks (ML-51, Evan's revised plan; protocol `m5.12` unchanged; content hash `9707528c` → `cadfa0fb`; docs 01 §2.5 & §4, 10 §4–§4.6, 09 §2.10 & §2.14).**
    (a) **Stackable vs rule/unlock split**: all 19 numeric perks (6 personal, 13 team) move to `maxStacks = 100` with ~1/10 per-stack effect so 10 stacks match prior single-stack strength; all 10 rule-changing / on-off unlock perks (`bunny_hop`, `second_wind`, `local_knowledge`, `extra_labels`, `presort`, `shared_build`, `forecast_desk`, `grace_period`, `priority_post`, `insured`) stay at `maxStacks = 1` with their full effect. `postmasters_eye` and `second_district` stack to 100 because their numeric modifiers (`SorterThroughput`, `SpawnValue`) scale cleanly while their discrete caps (`SorterFilterSlots` [1, 3], `DistrictsEarly` [0, 4]) hard-clamp safely.
    (b) **C¹ soft-cap curves & exact micro-unit accumulation (`StatCurves` / `StatSheet`)**: `StatSheet` accumulates linear multiplier deltas and adders in exact `long` millionths (`MicroScale = 1_000_000`) so repeated stacks (e.g. 10 × `1.025` or 10 × `0.95`) never suffer float32 ULP drift on midpoint rounding, then resolves in deterministic float32 math with zero heap allocations. Upward/downward/additive continuous stats use C¹ soft-cap curves (exact linear through the 10-stack knee `K`, then hyperbolic `1 - 1/(1 + dx/rem)` diminishing returns approaching finite ceilings/floors, overflow-proof even past 500 stacks); integer row/shift/slot/ratio/floor stats use hard clamps (`InventoryRows`/`BikeCargoRows`/`DistrictsEarly` `[0, 4]` via `FloorInt`, `SorterFilterSlots` `[1, 3]`, `AirJumps` `[0, 1]`, `LateValueRatio` `[0, 1]`, `RespawnSeconds` `≥ 1 s`, combined `PlayerSpeed × (1 + DeliveryBoost)` `≤ 3.0×`). Uncurved stamp/event stats stay untouched. `GridContainer.MailStackMult` is `float` so `Bulk Mailer` scales from stack 1 (`+2` letters / `+4` postcards per stack). *(ML-51b adds the 2-tick server delivery-interval floor `StatCurves.MinDeliverIntervalTicks`, bounded by `max(1, floor(hold × TickRate))` for honest clients.)*
    (c) **Team stacking, distinct 5-personal cap, pity & wire format**: team perks stack up to `maxStacks` everywhere (`ContentDb`, `SimWorld.CanTake`, `ClientWorld.CanTake`, `ClientWorld.AddPerk`, `HudText`), with ground team drops excluded from further rolls only once `held + onGround >= maxStacks`. `personalPerkCap = 5` counts distinct personal perks (`PerkDef.DistinctCount`, 0 B `stackalloc`), allowing additional stacks of already-owned personal perks while refusing a 6th distinct one. Dry-kill drop pity (`perkPityStartKills = 6`, `+10%`/dry kill) stays as drop-frequency bad-luck protection and zero-allocation empty-pool/empty-rarity guards stay as safety for custom content. Wire protocol stays `m5.12` because `WelcomeMsg.Perks` already uses `List16` (max 65,535 entries), single-pickup events send perk index `u8`, `ExtraRows` stays `≤ 20` (`u8`), and max construct HP stays `≤ 3,840` (`u16`); `Protocol.Hash(content)` automatically guards handshake parity via the updated content hash `cadfa0fb`.
247. **Four new shop weapons (ML-52 part 1, Evan 2026-12-13; protocol `m5.13`, hash `5dca72f5` → `0682af4b`; content hash `cadfa0fb` → `3777d339`; docs 05 §1.2 & §8.1, 08 §2.1 & §5, 10 §1.2 / §3 / §4.6).**
    (a) **Data-driven `tool.weapon` schema & ammo economy**: dedicated weapons live under `tool.weapon` in `content/items/tools.json` (`kind: melee|hitscan|spread|boomerang`, mutually exclusive with legacy `tool.shoots` so Slingshot tests and behaviour stay untouched) with fixed-slot `shop.json` entries tagged `["tool","weapon"]` (`Letter Opener` shift 1, others shift 2). Because `content/items/materials.json` has no Paper item, `Stamp Shooter` uses Stone at `1 Stone = 10 shots` (60 co-op dmg/Stone, matching Slingshot's 60 dmg/Stone) and `Bulk Mailer` uses Stone at `1 Stone = 2 volleys` (60 co-op dmg/Stone at point-blank 5 × 6 = 30), keeping Stone ammo value consistent across ranged weapons. `Bulk Mailer` fans 5 pellets deterministically across 20° (`-10°, -5°, 0°, +5°, +10°`, zero RNG) with each pellet stopping at its first struck body (or `1 + WeaponPierce` targets with perks).
    (b) **Boomerang Parcel lifecycle & FFA KO-time honesty**: `Boomerang Parcel` hits each target at most **once per throw** (tracked in a preallocated `EntityId[72]` array on pooled `Boomerang` instances) rather than once per leg, keeping FFA damage honest at 20 per throw (`5 throws → 6.0 s` KO time ≥ cannon's `4.0 s`) while piercing every enemy/rival in its path on either leg. Outward flight reverses on solid tiles or blocking constructs without dealing construct damage; return flight homes straight to the thrower's live position (falling back to last known position if dead/away) and despawns on catch or timeout (`MaxFlightTicks`), while `HasActiveBoomerang` prevents re-throwing while in flight. `Bulk Mailer` FFA damage is tuned to `4` per pellet (`20` full volley → `5 volleys → 4.8 s` ≥ `4.0 s`) instead of `5` (`3.6 s` would beat the cannon); `Letter Opener` (`7` → `4.2 s`) and `Stamp Shooter` (`4` → `4.8 s`) also satisfy `≥ 4.0 s`, enforced by a content-driven unit test. The pre-existing Hammer (`25 / 0.7 s = 2.1 s`) predates this rule and is left unchanged as a documented known limit.
    (c) **Personal perk hooks, protocol `m5.13` & pooled VFX**: appended `WeaponFireRate`, `AmmoEfficiency`, `WeaponPierce`, and `SpreadPellets` at the end of `Stat` so existing enum ordinals never shift, updating `Stats.IsTeam` to `stat >= Stat.Quota && stat < Stat.WeaponFireRate` so personal perks can modify them, with safe curves/clamps in `StatCurves` (cooldown never < 1 tick, `ShotsPerAmmo` in `1..255`, pierce/pellets hard-capped `[0, 5]`). Wire protocol `m5.13` adds `WeaponFiredEvent` (compact `List8` of `WeaponRay`) and `BoomerangEvent` (`Thrown|Return|Hit|Gone`), driving pooled `MeshInstance3D`/material/boomerang nodes in `CombatEffects` with zero steady-state heap allocations and no `DrawLine`/`DrawPolyline`. Lowered `ShopTile` minimum name font size from 9 px to 8 px so 16-character names (`"Boomerang Parcel"`, `"Extended Forecast"`) fit cleanly inside 78 px tiles.
248. **Ten new 100-stack perks and in-sim FFA damage-rate clamp (ML-52 part 2; protocol `m5.13` unchanged; content hash `3777d339` → `a25eccb5`; docs 01 §2.5 & §4, 05 §8.1, 10 §4–§4.6).**
    (a) **Pool mix & prerequisites**: added 10 stackable (`maxStacks = 100`, 0 new rule perks) perks at indices 29–38 covering all three rarities and both scopes (`6` personal: `quick_draw`, `thrifty_stamps`, `coffee_break`, `scatter_shot`, `field_mechanic`, `piercing_postage`; `4` team: `good_pr`, `express_fleet`, `militia_drill`, `hazard_pay`; `4` Common, `3` Uncommon, `3` Rare), bringing the pool from 29 to 39 (`15` personal, `24` team; `17` Common, `14` Uncommon, `8` Rare). Five target the PR #143 weapons (`quick_draw`, `thrifty_stamps`, `scatter_shot`, `piercing_postage`, `militia_drill`), while five broaden sustain, repair, complaint decay, fleet speed, and raid economy (`coffee_break`, `field_mechanic`, `good_pr`, `express_fleet`, `hazard_pay`). Because `PerkDef.Prerequisites` supports `rankMin`, `builtAny`, `blueprintAny`, and `vehicleAny` (no `weaponAny` field), personal weapon perks carry no weapon prerequisite so they remain usable with any bought weapon or Slingshot; `express_fleet` gates on `rankMin: 5` + `vehicleAny: ["bike","mail_truck","rowboat","motorboat"]`, and `militia_drill` / `hazard_pay` gate on `rankMin: 8` (`defense` tier).
    (b) **Appended stats, explicit `Stats.IsTeam`, & curves**: appended `HealthRegen` (41, personal), `RepairSpeed` (42, personal), and `LootCoins` (43, team) at the end of `Stat` to preserve existing enum ordinals, and replaced the fragile ordinal range in `Stats.IsTeam(Stat)` with an explicit `switch` over all 25 team stats (verified by unit test across every `Enum.GetValues<Stat>()`). Team perks (e.g. `militia_drill`) may modify carrier stats such as `WeaponFireRate` for every carrier, while `ContentDb` continues rejecting personal perks that touch team stats. Added upward C¹ soft-cap curves in `StatCurves` for `HealthRegen`, `RepairSpeed`, `LootCoins`, `ComplaintDecay` (`knee 0.50`, `maxBonus 3.00`, `< 4.00×`) and `VehicleRoadSpeed`, `BoatSpeed` (`knee 0.30`, `maxBonus 0.80`, `< 1.80×`), leaving existing downward stamp/event multipliers exact multiplicatively via `mulDown`.
    (c) **In-sim FFA KO-time floor (`WeaponRules.FfaMinKoSeconds = 4.0f`)**: although normal FFA spawns no perk drops, playtest/lobby/admin grants can still bestow perks in FFA. Rather than relying solely on tests or restricting co-op weapon scaling, `SimWorld` applies `WeaponRules.ClampFfaPerHitDamage` to every FFA player hit from `Letter Opener`, `Stamp Shooter`, `Bulk Mailer`, `Boomerang Parcel`, and `Slingshot`, bounding per-hit damage against post-perk `cooldownTicks` and `pellets` (`intervals = ceil(minKoTicks / cd)`, `maxAttackDamage = (playerHp - 0.1) / intervals`) so both discrete `(ceil(100 / attackDmg) - 1) × cd` and continuous `100 / (attackDmg / cd)` stay `>= 4.0 s` even with 100 stacks of every damage/rate/pellet perk (down to the 1-tick cooldown floor) and zero heap allocations. All base FFA damages sit strictly below the ceiling and stay unchanged, co-op combat is completely unchanged, and legacy Hammer (`25 dmg / 0.7 s = 2.1 s` base, known limit) is capped at `<= _combat.HammerDamage` (`25`) in FFA so `Union Muscle` / `Militia Drill` cannot lower its FFA KO time below baseline.
249. **The music plays its files one after another instead of looping them (doc 13 §4-5).** A loop, a boss's next part and a change of phase are the same act: the next file starts 0.1 s before the beat, silent, and is let up on it. The director hears only how far the playing file is, so it needs no engine to test. Sounds are decided on the client from events every client already gets; no packet changed.
250. **Shared PBR texture library and 2-texture terrain packing (GFX-010a, Evan 2027-01-01; doc 07 §5).** To add cliff rock, coastal sand, and forest floor to `Shaders.Ground` without exceeding the 16-sampler OpenGL Compatibility baseline or relying on compressed texture arrays (which have driver issues on Compatibility), all six terrain layers pack into two 1024×1024 maps: sRGB JPEG albedo and linear RGBA WebP detail (`R=normal.x, G=normal.y, B=roughness, A=AO`, `compress/mode=2`, `compress/normal_map=0`, `process/fix_alpha_border=false`), yielding exactly 14 `sampler2D` uniforms (`ground_map`, `biome_map`, and 6×2 layers). Rock is gated strictly to cliff-steep slopes exceeding `IslandTerrain.CliffSlopeCm` (140 cm / 2 m, 700‰, ~35°, `ng.y < 0.8192`) in both PBR and Low/procedural paths so non-cliff `Biome.Rocky` highlands show patchy upland dirt over grass rather than rock under trees, while client outer-island greenery (`IslandView.IslandGreenery`) skips >35° coastal cliff drop-offs. `Shaders.StoneMasonry` switches to the same 2-texture detail layout (`paths_albedo.jpg` + `paths_detail.webp`) so the 9 old separate terrain maps can be removed with near-zero net GPU memory change. Pure-C# `PbrRenderConfig`, `PbrTextureCache<T>`, `PbrMaterialRegistry<T>`, and `TerrainCliffRock` live in `src/Client/Meta/PbrConfig.cs` so `tests/Net.Tests` verifies tier resolution (`Low`/`Medium`/`High`/`Ultra`/`Custom` × Forward+/Compatibility × `ForceLow`), live updates, post-toggle creation, missing-texture fallback, and cliff-rock slope gating without Godot; `SettingsPanel` widens the toggle label to `"PBR Textures"` while preserving the `"townPbrTextures"` JSON key.
## Commands

All from the repo root. `-nodeReuse:false` avoids hangs on stale MSBuild nodes on this machine.

```
~/.dotnet/dotnet build PerformativeMail.sln -nodeReuse:false
~/.dotnet/dotnet test  PerformativeMail.sln -nodeReuse:false     # Sim.Tests + Net.Tests
# the M0 acceptance tests and the chest fuzz, with their measured numbers:
~/.dotnet/dotnet test tests/Net.Tests -nodeReuse:false --filter "Acceptance|ChestFuzz" --logger "console;verbosity=detailed"

tools/validate-content.sh [CONTENT_DIR] [--quiet]   # ContentValidator: "content OK …" / "error: …" lines, exit 0 / 1
~/.dotnet/dotnet tools/SeedViewer/bin/Debug/net8.0/SeedViewer.dll 1-20 [--large] [--map] [--island]   # the generated town of each seed: figures, the town in letters, the island by biome (--large: the Large Island)

tools/smoke.sh [seed]            # build + three Godot headless smokes (the full run, the raid playtest, the debug world); exit 0 and "SMOKE OK" three times
~/.local/bin/godot --headless --path . -- --smoke --seed=1      # the smoke alone (build first)
~/.local/bin/godot --headless --path . -- --smoke --seed=1 --shift=2 --no-quota --raid --playtest-package   # the raid playtest's smoke alone

tools/coverage/run.sh unit       # or integration, or play: the tests with the lines they run recorded (unit takes about three times as long)
python3 tools/coverage/report.py --base origin/main   # the committed change's new lines that no recorded test runs

# the smoke in a (virtual) window, saving PNGs of the boot view and each prompt:
xvfb-run -a -s "-screen 0 1280x720x24" ~/.local/bin/godot --path . --rendering-driver opengl3 -- --smoke --shots=/tmp/shots

~/.local/bin/godot --path .                                      # play: host on the test street, in the Lobby (G starts)
~/.local/bin/godot --path . -- --seed=7 --name=Ada               # user args go after "--"
~/.local/bin/godot --path . -- --quick                           # skip Lobby and Prep: straight into shift 1
~/.local/bin/godot --path . -- --debug-world                     # the showcase: every construct built and running (design choice 119)
#   F1-F5, F7-F11 station bookmarks · F12 back to the carrier · ` free camera (WASD, Space/Ctrl, Shift) · , . / time 0.25x 1x 4x
#   god mode, unlimited money/materials/blueprints, the clock stopped; no raid unless --raid
~/.local/bin/godot --headless --path . -- --smoke --debug-world  # its smoke alone ("SMOKE OK")
xvfb-run -a -s "-screen 0 1280x720x24" ~/.local/bin/godot --path . --rendering-driver opengl3 -- --debug-world --solo --shots=/tmp/dbg   # a PNG per bookmark, "SHOTS OK"
~/.local/bin/godot --path . -- --world=island --seed=7           # host the seed's generated Small Island town instead of the test street
~/.local/bin/godot --path . -- --world=large --seed=7            # host the seed's Large Island (two or three towns, an inlet, maybe a ferry lane)
~/.local/bin/godot --path . -- --profile=/tmp/p.json             # another profile file than user://profile.json
~/.local/bin/godot --path . -- --low                             # weak GPU: no lamp lights, shadows, glow, AA; coarser shapes
# in the Lobby: K picks your starting kit (Sea from Postal Rank 2); the host's V steps through the worlds (the Large Island from Postal Rank 3), N draws a new seed,
#   T points at the next of the eight Postage Stamps and Y puts it on or off (tier 2 from Postal Rank 6, tier 3 from 12),
#   P chooses the practice run (test street, 2 shifts, no raid, no XP), O today's Daily Seed, I Free-for-All, and L toggles Perk choice mode (rarity-only drops with real-time chooser); each again leaves it;
#   Ctrl+V pastes a seed string ("PM1-SMALL-7F3A9C21-CM.DR", as C copies it at Results) with its stamps
# in the Lobby U and J step your uniform and cap through the cosmetics your rank and achievements have opened
# in the Lobby H puts the "How to play" card up or down; in a first run's shift 1, H puts the shown tip away
# at Results the host's R plays again on the same seed, N on a new seed, G goes back to the Lobby
# perks drop from slain enemies as glowing pickups (walk over to collect; Rank 4 unlocks Lucky Drops +25% drop chance)
# capture glowing perk drop + HUD pickup toast screenshots (perk-drop.png, perk-toast.png, "SHOTS OK"):
xvfb-run -a -s "-screen 0 1280x720x24" ~/.local/bin/godot --path . --rendering-driver opengl3 -- --perk-drop-shot --shots=/tmp/perk-shots --name=Dana --playtest-perks=postal_sprint
# capture Perk choice mode screenshots (single-client: perk-choice-lobby.png, perk-choice-drop.png, perk-choice-chooser.png, perk-choice-toast.png, "PERK CHOICE SHOTS OK"):
xvfb-run -a -s "-screen 0 1280x720x24" ~/.local/bin/godot --path . --rendering-driver opengl3 -- --perk-choice-shot --shots=/tmp/perk-choice-shots --name=Dana
# two-client Perk choice mode host + guest race verification (adds perk-choice-guest-drop.png, perk-choice-guest-chooser.png, perk-choice-guest-toast.png, "PERK CHOICE SHOTS OK" / "PERK CHOICE GUEST OK"):
xvfb-run -a -s "-screen 0 1280x720x24" ~/.local/bin/godot --path . --rendering-driver opengl3 -- --perk-choice-shot --port=24962 --wait-players=2 --shots=/tmp/perk-choice-shots --name=Alice --profile=/tmp/pc-alice.json --settings=/tmp/pc-set-a.json
xvfb-run -a -s "-screen 0 1280x720x24" ~/.local/bin/godot --path . --rendering-driver opengl3 -- --perk-choice-guest --join=127.0.0.1:24962 --shots=/tmp/perk-choice-shots --name=Bob --profile=/tmp/pc-bob.json --settings=/tmp/pc-set-b.json
# capture Build catalog (3D thumbnails + varied card states) and Vehicle Depot ghost screenshots (build-catalog.png, build-ghost.png, "SHOTS OK"):
xvfb-run -a -s "-screen 0 1280x720x24" ~/.local/bin/godot --path . --rendering-driver opengl3 -- --build-menu-shot --shots=/tmp/build-shots
# in a debug build: F6 reloads content/ (a host alone in the game; the feed says whether it took)
# in a run: M puts up the map with the way to the house of the mail in your hand; Z / X / V toggle its Mail / Routes / Resources chips; at a depot's or port's console, M edits its route on the map

# pictures of the world from a tour of viewpoints (and the frame time), then quit:
xvfb-run -a -s "-screen 0 1280x720x24" ~/.local/bin/godot --path . --rendering-driver opengl3 -- --solo --lookdev=/tmp/look
#   own views: "--lookdev-views=street:17,1.6,28.5:40,2.2,27;gate:70,3,28:92,3,28:1"  (name:eye:target[:night 0..1[:fog 0..1]])

# multiplayer: a host listens on UDP 24565 by default
~/.local/bin/godot --path . -- --port=24600                      # host on another port (0 = any free one; --solo = do not listen)
~/.local/bin/godot --path . -- --join=192.168.1.20               # join a host (ADDRESS or ADDRESS:PORT), in its Lobby or Prep
~/.local/bin/godot --headless --path . -- --bot --wait-players=2 # a bot hosts and starts the run once 2 players are in
~/.local/bin/godot --headless --path . -- --bot --join=127.0.0.1 --quit-after=60   # a bot guest; ends with BOT OK / BOT FAIL

# playtest flags: off by default, for a host and a --join guest alike, in force while that player is in the game
#   --playtest-no-timer   the Delivery clock stands ("(stopped)" on the HUD); the host's G ends the shift
#   --playtest-mailbox    start, and start every shift, at a mailbox of your own with three letters for it
#   --shift=N             the run starts at shift N (1-250 in endless Arcade, 1-2 in Practice), with its quota and its raid
#   --no-quota            a missed quota does not end the run; the next shift comes
#   --raid                every shift's raid is announced as the shift starts and comes 5 s later
#   --playtest-package    four Small Packages for the mail cannon (RMB) when a shift starts and when back on your feet
#   --playtest-wallet=N   runs start with N gold in the team's wallet (e.g. 500); asked in a run, topped up to it at once
#   --playtest-materials  20 Logs and 40 Stone in your pockets when a shift's Prep or Delivery starts and when back on your feet
#   --playtest-stamps     as host, every tier of the Postage Stamps, the whole perk pool and the Large Island are open whatever your Postal Rank
#                         (--playtest-unlocks says the same)
#   --playtest-perks=A,B  as host, those perks (content/perks ids) drop first from defeated enemies, whatever the pool
#   --boat-route          with --smoke --world=large --shift=4: the far-town Motor Boat route's smoke on its own (design choice 175)
#   --playtest-tips       the onboarding tips (doc 09 §6) as on a first run, on any profile and in any shift (the client's own flag)
#   --event=ID            as host, the run event ID of content/events (festival, lost_parcels, wildfire, fog on a Large Island, …) comes in every shift it may
~/.local/bin/godot --path . -- --shift=2 --no-quota --raid       # host: G, G, and the fight is on
~/.local/bin/godot --path . -- --raid --playtest-package         # host: G, G, and the cannon is loaded when the raiders come
~/.local/bin/godot --path . -- --join=192.168.1.20 --raid --playtest-package --playtest-mailbox   # a guest: all three go together
~/.local/bin/godot --path . -- --join=192.168.1.20 --raid --playtest-no-timer   # a guest brings a raid and stops the clock

tools/ci.sh [content] [test] [smoke] [export] [loadtest]   # what CI runs (.github/workflows/ci.yml), stage by stage; "CI OK"
# the dedicated server (no player of its own; design choices 181-186):
~/.local/bin/godot --headless --path . -- --server [--port=24565] [--world=island|large | --map=ID] [--seed=N] [--max-players=8] \
    [--idle-shutdown=60] [--quit-after=SECONDS] [--crash-dir=PATH] [--quick]
#   exits 0 when nobody has been connected for --idle-shutdown seconds (0 = never), on SIGTERM / SIGINT and at --quit-after;
#   70 after a crash, with <crash-dir>/crash-<UTC>.json (default crash-dir: ~/.local/share/godot/app_userdata/Performative Mail/crash)
~/.local/bin/godot --path . -- --join=SERVER_IP[:PORT]            # play on it (the first to join is the Lobby's host)
tools/dedicated-smoke.sh [seed] [--server-binary=PATH]           # its smoke alone (also part of tools/smoke.sh); "DEDICATED OK"
tools/export-server.sh                                           # export build-server/PerformativeMailServer.x86_64 (exit 3: no export templates)
tools/export-release.sh <linux|windows|appimage|windows-installer|all> [version]  # export client zips, AppImage, and Windows installer (see RELEASING.md)
build-server/PerformativeMailServer.x86_64 --headless -- --server --port=24565   # the exported server, same flags
tools/loadtest.sh --short                          # a dedicated server and 8 bot processes, 120 s, Large Island shift 5, the factory, 40 raiders; "LOADTEST OK"
tools/loadtest.sh --long                           # the same for 900 s at 100 ms / 2 % loss (doc 12 M5)
tools/loadtest.sh [players=8] [seconds=900] [seed] [--world=large] [--shift=5] [--conditioner=100:2] [--factory=1500:5000] [--no-rerun]
#   report: loadtest-results/<UTC>/report.md; the network conditioner alone: --net-latency=MS --net-jitter=MS --net-loss=PCT
#   on --server and on --join; the load presets on --server: --playtest-factory=TILES[:ITEMS] --playtest-raiders=N
tools/bench.sh [--ticks=8400] [--alloc-types] [--world=large|island|test] [--factory=1500:5000|none] [--raiders=40]   # the Release server benchmark; bench-results/<UTC>/
# the client perf capture (a GPU's numbers: run it on a real machine; under llvmpipe it only shows it works):
~/.local/bin/godot --path . -- --perf-capture=/tmp/perf --bot --quick --solo --world=large --seed=1 --shift=5 --raid --no-quota --playtest-factory=1500:5000 --playtest-raiders=40
#   [--perf-seconds=60] [--no-belt-lod] [--low]; writes /tmp/perf/perf.json and perf.md, "PERF OK"
tools/perf-compare.sh before/perf.json after/perf.json
tools/soak.sh [players=8] [seconds=600] [seed]   # host + guests as separate headless bot processes over ENet; "SOAK OK"
                                                 # (also judges the host's tick times; give it 120 s or more — in less, a bot may not get to deliver)
```

The profile (Postal Rank XP, stats, last 10 runs) is `user://profile.json`, on Linux
`~/.local/share/godot/app_userdata/Performative Mail/profile.json`; delete it to start at rank 1.

Godot needs to find the .NET runtime: either `dotnet` on `PATH` or `DOTNET_ROOT=$HOME/.dotnet`
(`tools/smoke.sh` sets both itself).

Godot loads the assembly from `.godot/mono/temp/bin/Debug/`, so run `dotnet build` after every code
change before starting Godot from the command line.

The smoke plays one whole run inside the real Godot host (about 10 s): it boots into the Lobby
(HUD says so, no mail yet), the host presses go, Prep shows the coming quota, Ready ends Prep, then
(before that, the solo host pauses: for ten frames the server tick, the client's clock and the HUD
clock must stand, and the HUD must say PAUSED; then it resumes), then
in Delivery the close-up checks below run at 3 ticks per frame; after them the rest of the run is
fast-forwarded at 30 ticks per frame with the bot delivering, and at every Payday and at Results the
panel on screen must equal `HudText` of the server's summary / results; Payday transitions straight to
the next shift's Prep (no Draft); in the first Prep the counter serves the host first works
the land at a tick a frame: beside a Bush the prompt must read as `HudText.Prompt` says, E held
must fill the bar and take the three hits in three swings and no fewer than 51 ticks, the Fiber
must be in the pockets and in the feed, the bush bare on both ends and drawn bare after one
redraw of the nodes; a Boulder must ask for a Pickaxe in red and take no swing; a Tree is chopped
down by hand the same way; a Berry Bush and an Ore Vein are looked at; then the host goes to the
shop (at a player's pace): "Open Shop  [E]" at the counter under its sign, a press, and the cards
on screen must read as `HudText.ShopText` says — the server's specials framed, the cards that
cannot be bought greyed, all inside the view; a click on a greyed card sends nothing, the key of
the Bandages buys them (wallet, hotbar and feed checked on both ends), one is sold back, one is
used at 40 HP from the hand ("… · [Q] use" over the hotbar), the last is sold, the Fiber and the
Logs go over the counter at their sell price, and a second press
takes the cards down; at the first Payday the host is put at the mailbox farthest from the counter:
the hint must end in "[C] shop", the shop key must put the cards up there with the summary out
of the way, a number key buys the cheapest card, it is sold back, the wallet is right on both
ends and the summary is back once the key took the cards down; the host continues and the
Lobby must be clean (wallet 0, no carried mail, no perks, panel gone, every node whole again). Close-up checks: the player spawns on the pad; mail arrives; the Intake
prompt and manifest show; mail is carried; the mailbox prompt shows; delivery and misdelivery events
reach the client; server wallet = start + paid − penalties = client wallet = the HUD's wallet line;
no container desync or bad packet; the world, player view and camera exist; the boot view (camera
at the eyes, not in a wall, clear view along the map's spawn facing); the camera at the player's eye
position and aimed along the interact ray every frame; no local body; the ✓ and ✗ marks drawn; no
missing glyphs; the top HUD row fully on screen; the real-time loop advances the server. At Results
the profile must hold the run's XP, run count, deliveries and recent-run line, the panel must show
the rank line, and the saved profile must read back equal; `tools/smoke.sh` then also looks for the
XP in the profile file itself. Back in the Lobby, the inventory screen: the server puts a log,
fibers and stones into the host's inventory and the chest in the Post Office yard; the host walks
to the chest, looks at it ("Open Chest  [E]"), taps interact, and the smoke then feeds the
panel's grids the mouse events of a hand — drag the 1×2 log over the hotbar (red outline), R (green),
drop; Ctrl+drag half the fibers into the chest; drop stones onto logs (refused locally, nothing
sent, the hint says "No room there"); click the stones across; press both sort buttons — and after
each gesture the screen must show the result in the same frame (pending), the confirmed mirror must
not have moved yet, and a moment later server, mirror and screen must agree with no desync; a
second tap ("Close Chest  [E]") closes it. Then the
fight, through the client's own input: the server puts a raider beside the host, the smoke aims and
holds attack until it falls (three swings; the enemy drawn, the hammer in the hands, the weapons
line, the feed line), its loot must be drawn, taken, on the cards under "Raider" and in the wallet
line; then a giant down the street and one Small Package: one cannon shot, the package gone, a blast
drawn and the giant hurt; the giant's blow must show on the health number and bar; felled, its
stones are on the cards; nothing is left behind and the camera never left the eyes. Then the
death bag: the server fells the host with the loot in their pockets; down, the pockets must be
empty, one bag (the host's own) must lie where they fell on the server, in the client's list and
drawn, the tracker must count it down and there must be no prompt; back on their feet the host
walks to it, looks at it ("Open your bag  [E]   ·   gone in 00:…"), taps interact, and the panel
titled "Your bag" must hold everything they carried; stack by stack it goes back, and the emptied
bag must be gone everywhere with the same items in the pockets as before and no desync. Next, the
perk drop check (`SmokeDriver.PerkDrop.cs`): a Horned Giant guaranteed to drop a perk is felled, the
glowing 3D pickup is drawn and walked over, and the stat grant, sparkle burst, HUD toast, perks
tracker and event feed are checked. Last, ENet: a second `ClientRuntime` connects to
the host's own UDP port, joins (both ends, the host's HUD and the host's player views count two
players), walks a second down the street (the server moves it, its prediction agrees), and leaves;
next to it a client saying Hello with a wrong protocol hash must get `ProtocolMismatch` and be
disconnected. That guest joins with every playtest flag and `--shift=3`: it must stand at its
mailbox, and the server must have the clock stopped, the quota waived and the next run at shift 3
until it leaves.

The second run, `--smoke --shift=2 --no-quota --raid --playtest-package` (about 15 s), is the
playtest of nits 13 and 18 as a player would do it: the flags must be on the host's player, go
starts Prep of "Shift 2 / 5" with shift 2's quota (and no package yet), Ready starts it; the raid
banner and the tracker's countdown must show from the first second, with four packages in the
pockets and "mail cannon x4" on the weapons line, and the raid must be there 5 s in; the host
walks out to the street and fights through the client's input — the four packages out of the
cannon at raiders 5–24 m down the street (four shots, four blasts, none left), then the hammer,
going at raiders who hold their line — until all six pulses are in and nobody of them is left on
the server, in the client's list or drawn (every raider felled by the host, the tracker counting
them, the feed saying so); it walks over the loot (coins in the wallet line, cards shown); the
rest of the shift runs out, Payday's panel says QUOTA OFF and the hint "playtest: the run goes
on · shift 3 in …", and the run transitions straight to shift 3's Prep (no Draft) carrying the
perk(s) dropped by shift 2's guaranteed first raid wave (glowing pickup seen, walked over, toast
shown), with no Results and no raid left.
