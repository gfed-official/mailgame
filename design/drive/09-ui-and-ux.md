# 09 — UI and UX

Screens, HUD elements, interaction flows, and input mapping. The UI is built with Godot Control nodes driven by ClientWorld; every UI action becomes a request (chapter 06 §4) and every displayed value comes from replicated state or a local prediction tagged as pending.

## 1. Principles

- Read the address, not the tooltip. Addresses are legible on the item mesh, on the mailbox, on the street sign, and on the map, with consistent colour coding (district = swatch colour, street = stripe colour). Text is the fallback, not the primary channel.  
- Never block the clock. No modal screen pauses the run in multiplayer. Inventory, map, and build menus are overlays; the shift timer and raid warnings remain visible.  
- One panel plus one. A player sees at most their own inventory panel and one external container. Everything else is a HUD widget.  
- Controller-complete. Every flow works with a gamepad; grid inventory uses cursor-snapping with rotate on a bumper.

## 2. Screens

### 2.1 Main menu

Play (Host Arcade, Join, Free Play [locked in v1 build]), Profile (rank, unlocks, stats, cosmetics), Perks (perk codex, §2.14), Settings, Credits (§2.15), Quit. Version and protocol hash in the corner.

### 2.2 Lobby

| Region | Content |  
| :-: | :-: |  
| Left | Player list: avatar, name, kit (dropdown per player), ready state. Host badge. |  
| Centre | Map archetype card (art, name, rank lock), seed field (random / enter / daily), Postage Stamps grid (toggle tiles with score multiplier and tier lock), computed score multiplier. |  
| Right | Run rules summary (shifts, players, quota preview for current player count), invite button (Steam) / IP field, visibility toggle. |  
| Bottom | Ready / Start (host). Start disabled until all ready or host overrides after 10 s. |

Returning from a finished run or a host **Restart to Lobby** lands all connected players back here with the chosen world, seed, mode, Postage Stamps, and **Perk choice** toggle intact.

- **Perk choice toggle (host-only, `[L]`)**: ON by default. When ON, the Lobby world tracker plate appends ` · Perk choice` (or `Daily YYYY-MM-DD · Perk choice` on Daily seeds so it fits the tracker plate; the plate suffix is not shown in Free-for-All, where no perks drop, so the FFA plate stays `Free-for-All · mail cannon`), and the host's mode keys line reads `[P] practice · [O] daily · [I] FFA · [L] turn perk choice off` (`[L] turn perk choice on` when OFF).

### 2.3 Loading

World generation progress bar with stage names (from chapter 02), a seed string, and a tip. Client verifies worldHash; mismatch shows an error and returns to the menu.

### 2.4 In-game HUD

```  
+------------------------------------------------------------------+  
| [Shift 3 · best 9]  [Phase: DELIVERY 02:14]       [Quota 640 / 2930] |  
| [Complaint envelope]                              [Wallet \$18.20]  |  
|                                                                    |  
|  [Compass strip with district colours, pings, raid direction]      |  
|                                                                    |  
|       (reticle / interact prompt: "Deliver 3 Letters to            |  
|                    13 Larch Lane  [E]")                            |  
|                                                                    |  
| [Event feed: "Jules delivered 12 letters", "Mega Giant north"]     |  
| [HP bar] [Weight icon]              [Hotbar 1..8 with selected]    |  
+------------------------------------------------------------------+  
```

- Shift and phase: endless Arcade shows the current shift number with no upper cap (`Shift 3   DELIVERY 02:14`, or `Shift 3 · best 9   DELIVERY 02:14` once the player has a recorded best shift); Practice mode still shows `Shift 1 / 2`. Countdown mm:ss from server tick turns amber at 60 s, red at 15 s, pulses during Raid.  
- Quota: progress bar shiftEarnings / quota; fills green when met, with a small "+surplus" label.  
- Complaint envelope: an envelope icon that fills red with complaint value; shakes on increment; tooltip shows the causes this shift.  
- Wallet: team wallet; pending purchases shown greyed until confirmed.  
- Compass: 360° strip with district colour bands, teammate markers, map pings, raid spawn edge icon during warning, construct-under-attack icon.  
- Interact prompt: context-sensitive: deliver (shows the selected stack's address and the mailbox's address side by side, with a green tick if they match and a red cross if not — the game never hides a mismatch), open, drive, operate, harvest, rebuild ruin.  
- Event feed: last 5 events, 6 s each. Deliveries by teammates are compressed ("Jules delivered 12 letters").  
- Hotbar: 8 slots; slot 1 "hands", 2–8 tools and mail. Number keys / d-pad cycle.

There is no power widget.

### 2.5 Inventory panel (Tab / Y)

- Left: player's Hotbar (1x8), Inventory (2x8), Backpack (2x8) stacked as one visual grid with dividers.  
- Right: the external container, if open. Small grids render every cell; containers above 160 cells render the manifest view: a scrollable list grouped by (kind, address) with counts and a fill bar; drop targets are group rows or a "put anywhere" bar.  
- Item cells show the item icon, stack count, and for mail a mini address label with the district swatch and street stripe. Hover shows the full address and value.  
- Mail deadline timer: during Prep, Delivery, and Payday, every mail tile in any grid (hotbar, inventory, backpack, chests, sorter buffers) draws a small filled radial pie at the top-right corner (full pie = at least one shift Delivery phase remaining, with a dark backdrop for contrast) and, on stacks without a Cursed / Priority / Lost band, a bottom band showing `mm:ss` or `LATE` (Priority, Cursed, and Lost stacks keep their own band and still show the corner pie). Colours follow urgency: green (`#2a8f4c`) on time, amber (`#ffbf47`) at or below `mailWarnSeconds` (60 s), and red (`#d93829`, full red disc with white `!`) once overdue (`currentShift > deadlineShift`). Mixed-deadline stacks track their soonest piece. Hovering a mail tile shows its stack description plus a second deadline line (`Due in mm:ss (end of shift N)`, `Due in mm:ss - hurry`, or `LATE: pays 50%` / `LATE: pays nothing`, with `(X of Y late)` on mixed stacks); non-mail items have no grid tooltip.  
- Controls: drag/drop, R rotate while dragging, shift-click quick-move to the other panel, ctrl-click split (mail stacks and materials), right-click context (Deliver-all when at a mailbox, Drop).  
- Buttons: "Sort by address", "Sort by size" on each container; "Take all mail for [current district]" appears on external containers.  
- Pending state: a moved item shows at 60% opacity until the server confirms; on rejection it snaps back with a sound.

### 2.6 Map (M)

- Top-down stylised map generated from the tile grid at load. Layers: districts (locked ones hatched with "Unlocks shift N"), streets with names on hover, houses with numbers at zoom ≥ 2, resources, constructs (belts as coloured lines with flow arrows), teammates, vehicles, NPC routes, enemies within any Alarm Post radius.  
- Filter chips: Mail (highlights houses that currently have mail for them in the Intake/Depot/your inventory), Routes, Resources.  
- Ping: click to place a world ping visible to teammates (compass icon + 3D marker, 10 s). Hold for ping wheel: "Deliver here", "Build here", "Danger", "Need materials".  
- Route editor (when a Vehicle Depot console is open): click stops in order; district macro by clicking the district label; drag to reorder; estimated round-trip time shown from the routing graph.

#### Minimap (Apple Watch blueprint, `bp_watch`)

- Unlocked for every player on the team once the team buys **Blueprint: Apple Watch** (`bp_watch`, 350 ¢, shift 1+) at the PO Shop (also always unlocked in the Debug World's Unlimited mode); client-only presentation, each player sees their own view centred on themselves.
- Placement and size: top-right HUD corner inside the 28 px safe margin (`180×180 px`, thin border, semi-transparent dark backdrop, subtle `"N"` north-up badge), clear of the top-left shift/clock/wallet/quota plate, top hint, bottom-left health/event feed, bottom hotbar, and bottom-right trackers; world labels and edge markers keep clear of it.
- Window and contents: north-up `60 m × 60 m` window (`30 m` radius around the local player, reusing the cached town tile texture from the M-key map) showing streets, lots, houses, Post Office (`PO`), beach, and water; houses/mailboxes with mail waiting highlighted in yellow; belts/pipes as thin coloured lines; the guide route for the held (or first hotbar) mail drawn in amber (`#ffbf47`) with a dark outline along the same street path as the M-key map (clipped to the window, recomputed at ≤ 4 Hz and immediately when shown), with a target mailbox marker (filled amber dot + ring when inside the window, or a hollow amber ring pinned to the window edge when outside; hidden when no mail is in the hotbar); the local player as a bright white facing arrow at centre; other players inside the window as coloured carrier dots (players outside the window are hidden).
- Hides automatically whenever the M-key Map panel, Shop/Inventory (or external container/filter panel), Build catalog, Perk chooser, Pause menu, or Payday/Results summary overlay is open.

### 2.7 Build mode (B)

- **Build catalog screen**: pressing **B** (pad **LB**) enters Build mode and opens a full-screen dimmed catalog overlay listing every recipe grouped by category — **Belts & Logistics** (belts, ramps, elevated, splitter, merger, inserters, pneumatic pipes), **Sorting** (address sorter), **Storage** (chest, depot), **Vehicles & Boats** (vehicle depot, pier, rowboat, small port), **Industry** (oil pump), and **Defense** (walls, gate, spike strip, alarm post, turret), with an **Other** catch-all so no recipe is hidden.
- **Cards**: one focusable card per building showing a lazily rendered 3D preview thumbnail (off-screen SubViewport using the world's mesh builders; falls back to a category-coloured footprint tile silhouette with monogram when headless/dummy), building name, footprint (`W×L`), have/need material cost across pockets + active backpack + Shared Build depot, quick-pick key hint (`3` or `3 + wheel`), and state (`Ready`, `Missing materials`, `Needs blueprint: …`, `Unlocks at shift N`, or `Build in Prep or Delivery`). Locked cards stay visible but dimmed (~50% opacity) with amber/red reason text; the currently selected recipe is highlighted. Hovering or focusing a card shows its description in the bottom detail strip (and tooltip).
- **Catalog controls**: clicking a card (or Enter / pad **A** on the focused card) selects that building, closes the catalog, and recaptures the mouse with the ghost ready to place (without placing on that press). Number keys quick-pick and close; **Esc** (or pad **B**) closes the catalog while staying in Build mode; **B** (pad **LB**) while open closes the catalog and leaves Build mode; **Tab** (pad **Y**) in Build mode opens or closes the catalog instead of the inventory. The catalog closes automatically if Build mode ends (phase change or knockdown).
- **Quick-pick bar**: while Build mode is active with the catalog closed, the compact recipe bar at the bottom keeps number keys and scroll-wheel cycling inside shared groups, with a `[Tab] all buildings` hint underneath.
- Ghost preview with validity colour and reason text ("On street", "Too steep", "Needs deep water", "Missing 2 Iron Ingot").  
- Drag lines for belts, pipes, walls; R rotates; scroll switches belt tier; Q picks the hovered construct's type ("pipette").  
- Deconstruct mode: hold on a construct for 0.5 s; refund preview shown.  
- Configure: interacting with a sorter (or pipe outlet) opens the filter panel (per output: cycle unlocked streets, single houses/destinations, districts, and kinds, or click "House…" / press `[F]` to open the two-level street → house picker listing only unlocked streets and houses, with apartment complexes labelled `(all units)` and catching all units; live "matches N in the Intake now" counter; Shift/Ctrl + click sets Extra Labels slots 2–3). Interacting with a depot console opens the route editor on the map.

### 2.8 Shop (at PO counter during Prep and Payday)

Grid of cards: name, icon, price, description, "once per run" or "hire" tag, unlock shift lock. Rotating specials highlighted. Buy is a request; the card greys with a spinner until confirmed. Team-shared: everyone sees the same stock, and a card bought by one player updates for all.

### 2.9 Payday summary

Full-screen but non-blocking overlay for 20 s: quota bar filling with a count-up; breakdown by mail kind; misdeliveries with the offending addresses; constructs lost; MVP callouts; upcoming district preview and mail forecast for the next shift.

**At an open exit** (chapter 01 §2.6) the card asks everybody, not only the host: "THE EXIT IS OPEN", **Cash out: win, +1000 XP `[1]`** and **Keep playing `[2]`**, with the votes so far under them. Continue waits for the vote.

### 2.10 Perk pickups and HUD toast

- **World pickup**: each dropped perk renders as a glowing 3D crystal/medallion with a vertical beacon and aura coloured by rarity (Common `#b8c4d0`, Uncommon `#5bc0eb`, Rare `#f6c453`), plus a floating label naming its rarity/scope and perk name (e.g. `RARE · Postal Sprint` or `TEAM · Express Lane`).
- **Pickup toast**: when any player collects a perk, a rarity-bordered HUD toast banner appears for everyone (4.5 s) naming who took it, its rarity, perk name (plus `xN` from stack 2 onward), and short effect description — e.g. `Dana picked up Rare: Postal Sprint` for a personal perk, or `Team perk: Express Lane x2 — Uncommon (Dana)` for a stacked team perk — alongside an event feed entry.
- **Ineligible pickup notice**: when a player at the 5-distinct-personal-perk cap (trying to pick up a 6th distinct personal perk) or already maxed/excluded on that perk walks over a drop, it remains on the ground for teammates and a short refusal toast explains why (e.g. `Personal perk cap (5/5) — Postal Sprint left for teammates`, or `Team already maxed Express Lane`).
- **Perk choice mode (host Lobby toggle `[L]`, ON by default)**:
  - **Rarity-only world pickup**: ground choice drops still render with the rarity-coloured crystal, beacon, and aura, but their floating label names **only the rarity** (`COMMON PERK`, `UNCOMMON PERK`, or `RARE PERK`) — never a concrete perk name.
  - **Real-time chooser overlay (`PerkChooserPanel`)**: walking over a choice drop opens a non-pausing overlay for **that player only** (the world clock, teammates, and raids keep running; crosshair and minimap hide while open), listing every perk of that exact drop's rarity the player is eligible for (numbered `[1]`–`[9]` with rarity header/border, subtitle showing distinct personal cap `Personal K/5`, `Team (N/100)` / `Team` / `Personal (N/100)` / `Personal` scope and stack/category tags, and per-stack description). Supports mouse hover/click, keyboard (`Up`/`Down` or `W`/`S`, `Enter`/`Space` or `1`–`9` to confirm, `Esc` to cancel), and gamepad (D-pad / left stick, `A` confirm, `B` cancel).
  - **Confirm, cancel, refusal & auto-close**: confirming sends `(dropId, perkIndex)` to the server and, on acceptance, closes the panel and triggers the standard pickup toast and event feed entry. Cancelling closes the panel and leaves the drop on the ground (stepping away and back re-opens the chooser without spamming while standing on it). If no perk of that rarity is eligible for the player, no chooser opens and the refusal toast explains why while the drop stays for teammates. If a teammate claims the drop first, the drop despawns, the player dies, or the run leaves `Delivery`/`Payday`, the open chooser closes automatically (and a late confirm from a lost race shows `"That perk drop is already gone"`).

### 2.11 Results

Run Over banner (stating the cause and shift reached, e.g. "RUN OVER — quota missed on shift N"; Practice runs show "PRACTICE DONE"); shifts completed with "(NEW BEST!)" when the run beats the profile's recorded `bestShift` (or `(best M)` otherwise); score with stamp multiplier breakdown; per-player XP with rank bar animation and unlock reveals; run stats; seed string with a copy button; "Play again (same seed)", "New seed", "Back to lobby".

### 2.12 Pause menu (Esc)

Resume, Settings, Invite, **Restart to Lobby** (visible only during a run, hidden in the Lobby; enabled only for the lobby host — non-hosts see it disabled with the hint `"Only the host can restart"`; opens a confirmation dialog before ending the run cleanly and returning all connected players to the Lobby with lobby settings and connections kept), and Leave run / Leave lobby (with confirmation; during a run explains inventory is dropped after 120 s). Does not pause in multiplayer; pauses the server in solo (confirming Restart unpauses cleanly).

Settings has three volumes: Master, Music and Sound effects.

### 2.13 Free-for-All HUD and overlays

In `RunMode.Ffa` (chapter 01 §10, chapter 05 §8), co-op economy widgets are hidden and replaced with competitive match HUD elements:

- **Lobby**: the world plate reads `"Free-for-All · mail cannon"`; host mode keys show `[I] FFA` / `[I] leave FFA`; Postage Stamp picker and gold readout are hidden; **How to play** (`[H]`) summarises FFA match length and the `[Tab]` / `[I]` split.
- **Top-left plate**: uses a widened compact stack (`Phase` and `TimeBar` only; team gold wallet, earn pop, quota text/bar, and shift tally are hidden). Reads:
  - `FREE-FOR-ALL   COUNTDOWN mm:ss` during the 5 s `Prep` countdown (hint reminds players `hold [Tab] for scores · [I] inventory`),
  - `FREE-FOR-ALL   MATCH mm:ss  ·  X / 20 kills` during `Delivery` (local kill tally out of `ffaKillLimit`),
  - `FREE-FOR-ALL   SUDDEN DEATH mm:ss  ·  X / 20 kills` (amber urgency, bar reset for the 60 s overtime) during sudden death,
  - `RESULTS   MATCH OVER` on the Results screen.
- **Kill feed**: FFA knockouts post to the bottom-left event feed naming killer and victim, with local-player variants: `"You knocked out <victim>"` (green), `"<killer> knocked out you"` (red), `"<killer> knocked out <victim>"` (neutral), plus suicide (`"You knocked yourself out"` / `"<victim> knocked themselves out"`) and unattributed knockout (`"You were knocked out"` / `"<victim> was knocked out"`) lines.
- **Tab-held live ranking overlay**: during FFA match phases (`Prep` and `Delivery`), holding **Tab** (when no blocking panel, pause menu, or map is open) displays the live scoreboard overlay (`FREE-FOR-ALL` / `FREE-FOR-ALL   SUDDEN DEATH`, `First to 20 kills` / `Sudden death   ·   next sole leader wins`, players sorted by kills descending with stable join-order tiebreak and local player tagged `(you)` in gold, footer `Release [Tab] to close  ·  [I] inventory`) and hides the crosshair while held. *Known limit*: a client that reconnects by account mid-match only counts kills seen after rejoining until authoritative Results arrives (`Welcome` carries no kill counts; fixing it requires protocol `m5.12`).
- **Respawn countdown & protection banner**: while knocked out in FFA, the top-centre banner ticks down whole seconds (`"KNOCKED OUT  ·  back in 3"` → `2` → `1`) and hands off on respawn to `"PROTECTED   ·   2 s"` → `1 s` (no yard carry-over text).
- **Results screen**: shows `"<Winner> wins the Free-for-All"` (or `"Draw — Free-for-All"`), authoritative ranked standings (`#1  <Name>  ·  N kills  ·  WINNER`, or `TIED` for tied leaders on a draw), `"Free-for-All · mail cannon"`, the seed copy line, and host actions (`Play again (same seed)`, `New seed`, `Back to lobby`). No XP gain is displayed, and all three co-op Results readouts stay hidden on FFA Results: the **Post Office HP tracker** (`HudText.PostOfficeTracker` returns `""` for `RunMode.Ffa` + `RunPhase.Results`), the bottom-right **Postal Rank tracker** (`HudText.RankTracker` returns `""` for `RunMode.Ffa` + `RunPhase.Results`, while still showing in the FFA Lobby and in all co-op modes), and the top-left **gold readout** (`HudText.Wallet` / `_wallet`, hidden across all FFA phases via `!RunModes.HasMailEconomy`). Co-op modes (Normal, Practice, Daily) and non-Results phases are unchanged.

### 2.14 Perk codex

Accessible from the Main Menu's **Perks** button (between Profile and Settings), rendered inside the existing Main Menu card as a client-only view (no protocol or balance change):

- **Content-driven**: lists every perk loaded from `ContentDb.Perks` (`content/perks/perks.json`) with nothing hard-coded, so perks added to content appear automatically.
- **Grouping & sorting**: grouped by rarity in order **Common**, **Uncommon**, **Rare** (only non-empty rarities are shown), with rarity-coloured section headers (`#b8c4d0`, `#5bc0eb`, `#f6c453`, matching §2.10) and per-group perk counts. Entries within each group are sorted deterministically by name (ordinal, case-insensitive) then id.
- **Entry fields**: each entry displays the perk name (rarity-coloured), scope badge (`TEAM` or `PERSONAL`), `Max stacks: N` (`Max stacks: 100` for stackable personal and team perks; `Max stacks: 1` for rule/unlock perks), and the wrapped per-stack description.
- **Navigation**: the list scrolls vertically (`ScrollContainer`) while the **Back** button stays pinned beneath it; clicking **Back** or pressing **Esc** returns to the Main Menu home view.

### 2.15 Credits

Main Menu, between Settings and Quit: a scrolling list naming the third-party work whose licence asks for it (the music's SoundFont, the fonts, the engine), with the MIT texts in full. Anything new that ships under such a licence gets a line here.

## 3. Interaction flows

### 3.1 Manual delivery

1. Player selects a hotbar slot containing mail (or opens inventory and picks a stack) → enters delivery stance; the held item shows its address label.  
2. Approach a mailbox (≤ 2.5 m): prompt shows both addresses with match indicator.  
3. Hold interact 0.4 s: progress ring; on completion the server validates; on success "cha-ching", wallet increments, feed entry; on mismatch "thud", penalty toast, complaint envelope shakes.  
4. "Deliver all matching" (F) delivers every stack in the player's panel addressed to this mailbox, one per 0.4 s.

### 3.2 Loading a truck by hand

Open the truck's rear (container) → the right panel shows a 10x8 grid → shift-click stacks or press "Take all mail for District 2" on the PO Depot first, then "Put all" into the truck → "Sort by address" on the truck so the driver can pull stacks in street order.

### 3.3 Building a sorted belt line

Build mode → belt from PO Intake outfeed face → Address Sorter → per-output belts → mailboxes. Filter panel per output. HUD shows the sorter's live "unmatched items → overflow" count so an incomplete filter set is visible before mail piles up.

### 3.4 Raid

Warning banner + horn + compass marker (15 s). Constructs under attack pulse on the compass and map. Repair hammer shows a target health bar. Turret operation: interact to mount, mouse aim, 2× fire rate; a mounted player has a "Dismount" prompt and is still vulnerable.

## 4. Input map (default)

| Action | Keyboard/Mouse | Gamepad |  
| :-: | :-: | :-: |  
| Move / look | WASD / mouse | Left stick / right stick |  
| Sprint | Shift | L3 |  
| Jump | Space | A |  
| Interact / deliver / belt push & pick | E (hold to deliver or push belt; tap on belt to take mail) | X (hold / tap) |  
| Deliver all matching | F | Hold X longer (1 s) |  
| Attack / use tool | LMB | RT |  
| Inventory / Build catalog (in Build mode) | Tab (`I` in FFA match phases) | Y |  
| FFA live scoreboard (hold, FFA match phases) | Tab | — |  
| Map | M | View |  
| Build mode (+ catalog) | B | LB |  
| Rotate (build / inventory) | R | RB |  
| Hotbar select | 1–8 / scroll | D-pad L/R |  
| Ping | Middle mouse (hold for wheel) | RS click |  
| Chat | Enter | Menu (radial emotes) |  
| Pause menu | Esc | Menu |

**FFA `Tab` / `[I]` split**: during Free-for-All match phases (`Prep` countdown and `Delivery`), holding **Tab** (`InputActions.Scoreboard`) shows the live ranking overlay and keyboard Inventory / Build catalog toggling moves to **I** (`InputActions.FfaInventory`; gamepad **Y** still opens Inventory / Build catalog, and Build catalog hints update to `[I] all buildings` / `[I / Esc] close`). Everywhere else — Lobby, Results, and all co-op modes — **Tab** remains the Inventory / Build catalog key as before. (In the Lobby, host-only **I** toggles Free-for-All mode without conflicting with FFA match Inventory, and host-only **L** (`InputActions.PerkChoice`) toggles Perk choice mode.)

**Perk chooser overlay**: when Perk choice mode is ON and the real-time chooser is open, `Up`/`Down` or `W`/`S` (gamepad D-pad / left stick) moves selection, `Enter`/`Space`/click (or quick-pick `1`–`9`, gamepad `A`) confirms, and `Esc` (gamepad `B`) cancels without pausing the run.

## 5. Accessibility

- Colour-blind safe palette for district and street colours (8 distinguishable hues plus patterns: stripes, dots, chevrons) with a setting to force patterns on labels.  
- Text scale 100–150%; address labels scale in the inventory and HUD.  
- Hold-to-interact can be switched to toggle.  
- Subtitles for barks and captions for key sounds. Every alarm and reward sound (chapter 13 §3) already comes with a banner, a feed line or a marker.  
- Reduced screen shake and flash options.

## 6. Onboarding

- First run (per profile): shift 1 shows contextual tips: "Pick up mail from the Intake", "Match the address", "Build a belt from the Intake's outfeed", "Raids start next shift". Tips are dismissable and never appear again once the action is performed.  
- Lobby "How to play" card summarising the shift loop.  
- Practice seed: a fixed seed with a 2-shift run and no raid, selectable from the main menu, does not award XP.  
