# 01 — Run Structure (Arcade)

Arcade is the rogue-lite mode: an endless, escalating run where players build automation to outpace a compounding quota until a missed quota or a fallen Post Office ends the session (typically 20–45 minutes depending on factory depth; Practice mode keeps a fixed 2-shift tutorial run). This chapter defines the run state machine, the shift loop, quota, perks, meta-progression, difficulty modifiers, and end conditions.

## 1. Run state machine

```  
Lobby -> Generating (host starts run)  
Generating -> Prep (map ready, players spawned)  
Prep -> Delivery (timer ends or all players Ready)  
Delivery -> Raid (raid window opens, shift >= 2)  
Delivery -> Payday (shift clock ends, shift 1)  
Raid -> Payday (shift clock ends)  
Payday -> Prep (quota met; next shift)  
Payday -> RunOver (quota missed)  
Delivery/Raid -> RunOver (Post Office destroyed)  
RunOver -> Results -> Lobby  
Any non-Lobby phase -> Lobby (host restarts run from Pause menu; ends cleanly without Results, keeps lobby settings and player connections)
```

*(Practice mode is the sole exception: it runs 2 shifts with no raids and transitions `Payday -> Practice Done -> Results -> Lobby` after shift 2, reusing the legacy `Victory` outcome internally.)*

The state machine is server-only. Clients receive the current phase, the phase deadline (server tick), and phase payload (shop offers, results) via replicated RunState (see chapter 08).

### Phase table

| Phase | Duration (tunable) | What happens | Player actions allowed |  
| :-: | :-: | :-: | :-: |  
| Lobby | until host starts | Seed, Postage Stamps, and starting kit chosen. Players join/leave. | Ready up, pick kit, pick cosmetics |  
| Generating | \< 5 s target | Server generates world from seed, spawns Post Office, players, initial resources. Clients build map from seed and receive deltas. | None (loading screen) |  
| Prep | 60 s (shift 1), 90 s (shift 2+) | Scheduled district unlocks (while locked districts remain). Shop open at PO. Build, rearrange belts, harvest. No mail spawns. Join-in-progress allowed. | Move, build, harvest, shop, sort existing mail |  
| Delivery | 240 s (shift 1), 270 s (shifts 2–4), 300 s (shift 5+) | Mail spawns at PO on a schedule. Deliveries earn money. Clock visible to all. | Everything |  
| Raid | last 90 s of Delivery, shift 2+ | Enemy wave spawns at map edge and advances on constructs. Overlaps Delivery; mail continues to spawn at reduced rate. | Everything |  
| Payday | 20 s | Quota evaluated. Summary shown. Shop opens for a fixed window. Uncollected perk drops remain on the ground until next Prep. | Shop, move, collect perk drops |  
| Results | until host continues | Score, shifts completed, new-best check, Postal Rank XP, unlocks. | View, return to lobby |

Nominal pacing: shifts 1–5 take ~25–29 minutes (Prep 60+90×4 = 420 s, Delivery 240+270×3+300 = 1350 s, Payday 5×20 = 100 s; typically faster when Prep ends early). Each shift beyond shift 5 adds 300 s of Delivery plus up to 90 s Prep and 20 s Payday (~6–7 min max; ~5.5 min typical). Strong 4-player factories generally run 16–24 shifts before quota overtakes them.

### Shift clock

- The shift clock is a server tick countdown replicated once per second plus on phase change; clients interpolate locally.  
- Prep ends early when all connected players press Ready.  
- Nothing pauses the clock in multiplayer. In a solo run the host may pause (server tick freezes; a paused flag is replicated for UI).

## 2. Shift loop in detail

### 2.1 Prep

- District unlock: the district scheduled for this shift becomes deliverable. Its houses become valid mail destinations and its road segments are added to the routing graph. Districts already unlocked stay unlocked. Shift 1 unlocks the PO district (8–12 houses); shifts 2–5 each add a scheduled district so the deliverable house count grows across the opening shifts (targets: 10 → 18 → 28 → 38 → 50 on a Small Island seed; Large Island seeds add a second town from shift 3 and reach ~60–70). Once every scheduled district on the island is unlocked (shift 5, or shift 4 with Zoning Board), no further districts unlock and all districts remain open for shift 6+.  
- Shop: the PO shop sells tools, vehicles, building materials (including refined materials), and refills. Inventory is fixed per shift with rotating "special" slots rolled from the run RNG (see chapter 10 for the catalog).  
- Preview: the map shows the incoming district outline (while locked districts remain) and a "mail forecast" (counts by size class and district) so players can plan sorting. From shift 6 onward, mail mix uses the mature shift-5 share table.

### 2.2 Delivery

- Mail spawn: the PO generates mail into its Intake container (a large grid container, 20x16) on a spawn schedule. Spawn budget per shift is derived from the quota (section 3). Mail is generated in batches every 15 s (tunable) with a small random jitter so belts are not perfectly regular.  
- Intake overflow: if the Intake is full, spawned mail is queued as "backlog". Backlog is not lost, but each 15 s tick of backlog above 0 adds to the complaint meter. This punishes ignoring the PO without hard-failing the run.  
- Delivery: inserting mail into the correct destination pays the mail's value instantly to the team wallet and emits a delivery event (score, stats). Inserting into the wrong destination deducts misdeliveryPenaltyRatio × value (baseline 0.5) and adds to the complaint meter; the mail item is consumed (the resident keeps it) so the mistake is permanent.  
- Deadlines: each mail item has deadlineShift. Delivering in a later shift pays lateValueRatio (baseline 0.5). Mail older than 2 shifts is "dead letter": worth 0 but still clears when delivered. Undelivered mail is not a fail condition; it is a wasted spawn budget. Deadlines roll over at the end of Payday, and every mail tile in inventory grids displays its countdown and late state (chapter 03 §2.2, chapter 09 §2.5).  
- Player death: players who die respawn at the PO after 10 s with their inventory dropped as a lootable backpack at the death location (30 s despawn, then contents return to PO Intake). No permanent penalty; the cost is time.

### 2.3 Raid

- Raids occur during the final 90 s of Delivery on every shift from shift 2 onward. Shift 1 has no raid so new players learn delivery before defense.  
- Wave composition and budget are defined in chapter 05. Budget scales with shift number, player count, complaint meter, and Postage Stamps.  
- A raid ends when the shift clock ends: remaining enemies flee (despawn over 5 s, playing a retreat animation). There is no "kill everything" requirement; the raid is a time-boxed pressure event.  
- Constructs destroyed during a raid leave a "ruin" ghost that can be rebuilt for 50% cost during the next Prep.

### 2.4 Payday

- Quota check: teamEarningsThisShift >= quota(shift). Earnings are gross delivery income for the shift (penalties already subtracted). Spending does not reduce earnings.  
- On success the surplus is kept in the team wallet.  
- On failure the run ends. The Results screen still awards Postal Rank XP for the shifts completed.  
- Payday summary shows: earned vs quota, deliveries by size class, misdeliveries, late deliveries, constructs lost, MVP callouts (most deliveries, most damage, most built).

### 2.5 Perk drops (replacing the end-of-round Draft, Evan 2026-12-06)

- There is no end-of-round Draft phase; `Payday` transitions straight to the next `Prep` (Arcade runs are endless; Practice ends after shift 2).
- Defeated enemies roll for a glowing **perk pickup** world item using the deterministic `perks` RNG stream (integer permille arithmetic). Drop chance and rarity weights depend on enemy type (tougher enemies and Mega variants drop perks more often and at higher rarity; see chapter 05 §2.2 and chapter 10 §4.5). Rare rarity weight increases by +5 per shift beyond shift 1.
- The specific perk is rolled at drop time so all players see the same perk and rarity on the ground. Rolls filter by prerequisites, host rank pool, exclusions, and eligibility (eligible for at least one living, present player; falling back to any present player if all are down; an uncollected team perk drop on the ground is excluded from further drops only once held stacks plus uncollected ground drops would reach that perk's `maxStacks`).
Both `baseQuota(N)` and `playerScale(n)` are evaluated with deterministic integer arithmetic (half-up rounding; `playerScale` uses a fixed 1..10 millionths lookup table for the baseline 0.65 exponent) so server and clients never drift.

- Pool exhaustion & pity (ML-51 / ML-52 part 2): stackable personal and team perks stack up to `maxStacks = 100` (29 stackable perks, 10 rule/unlock perks at `maxStacks = 1`; 39 perks total), so the default pool practically never exhausts in normal play. Dry-kill drop pity is off (`perkPityStepChance = 0`, 2026-12-31), and the zero-allocation empty-pool / empty-rarity safety guards remain in place for custom content, tests, or extreme late runs (once no eligible perk remains for any present player, kills simply drop no perk).
- **Perk choice mode (host Lobby toggle, ON by default since 2026-12-31)**: the lobby host can toggle **Perk choice** (`[L]`, `InputActions.PerkChoice`; replicated via `Global` bit `64` and copied into server-authoritative `RunState.PerkChoice` at run start, preserved across Restart to Lobby / next run). With the toggle OFF, every drop, hash, event, and toast behaves identically to the random-drop flow above. When ON:
  - Enemy kills still roll drop chance and rarity on the deterministic `perks` RNG stream using the same enemy/Mega/shift/Rank-4/pity/first-raid-wave rules (dropping nothing if no present player is eligible for any perk of any rarity), but the spawned ground drop carries **only its rarity** (`Common` / `Uncommon` / `Rare`) and never exposes a concrete perk id or name to clients.
  - Walking over a choice drop opens a real-time (non-pausing) chooser overlay for **that player only**, listing every perk of that exact drop's rarity that the player is currently eligible for (reusing `SimWorld.CanTake` + host rank pool + prerequisites). If nothing of that rarity is eligible for that player, no chooser opens — the existing refusal toast is shown and the drop remains on the ground for teammates.
  - Confirming sends a `ChoosePerk` request `(dropId, perkIndex)` to the server, which re-validates that the drop still exists and is a choice drop, the chosen perk matches the drop's rarity, `CanTake`/pool eligibility passes, and the player is alive, in-run, and within pickup range (`LootPickupRange`). Valid confirms grant the perk through the existing give path (same events and toasts) and consume the drop; invalid confirms are rejected with a refusal toast (`OpResult`) and leave the drop untouched. Cancelling leaves the drop on the ground.
  - Races, death, disconnect, and despawn: if two players open a chooser on the same drop, the first valid confirm processed by the server (deterministic tick/request order) wins and consumes the drop; the second confirm is rejected (`UnknownEntry` / drop gone) and the other player's chooser closes. Player death, disconnect, phase exit (`Delivery`/`Payday`), or drop despawn closes the open chooser client-side and rejects any late confirm server-side.

### 2.6 Exits (2026-12-31)

- Every fifth shift from shift 10 on (10, 15, 20, …; `content/waves/waves.json` `exits`) is an exit shift. A boss joins its raid (chapter 05 §3.5).
- Beat the boss before the raid ends **and** meet the quota: Payday lasts 30 s and the whole team votes on the Payday card, **cash out** `[1]` or **keep playing** `[2]`. Most votes win; a tie, or nobody voting, keeps playing. The vote ends early once everybody here has voted, and the host cannot skip it.
- Cashing out ends the run as a win: Results ("YOU MADE IT OUT"), then the Lobby. It pays extra Postal Rank XP (§5.1): 1000 at the first exit, 2500 at the second, 5000 from the third on. Only the exit you leave by pays.
- A boss that outlives the raid flees with it, and the exit stays shut until the next exit shift. A missed quota ends the run even with the boss beaten.
- Practice and Free-for-All have no exits.

## 3. Quota and spawn budget

### 3.1 Quota formula

```  
quota(shift, n) = round(baseQuota(shift) × playerScale(n)) × stampMultiplier  // integer ¢

baseQuota(shift):
  shift 1..5 = [480, 860, 1190, 1700, 2360]                                   // tunable (slower curve 2026-12-09, lowered with the parcel cut to a third)
  shift N>5  = round(baseQuota(N - 1) × baseQuotaGrowthPermille / 1000)       // +16%/shift (1160‰), cap 100,000,000

playerScale(n)  = n ^ 0.65                 // sublinear: 1→1.00, 2→1.57, 4→2.46, 8→3.86  
```

Both `baseQuota(N)` and `playerScale(n)` are evaluated with deterministic integer arithmetic (half-up rounding; `playerScale` uses a fixed 1..10 millionths lookup table for the baseline 0.65 exponent) so server and clients never drift.

playerScale is intentionally sublinear: an 8-player run should be socially busy, not 8× the volume. Mail volume scales with the same curve so per-player workload drops to about half at 8 players, and the larger group's advantage is parallelism in building rather than raw delivery. stampMultiplier here refers only to stamps that change quota (Skeleton Crew); score multipliers are separate (§6).

Why +16%/shift beyond shift 5: from shift 5 onward, Delivery duration caps at 300 s (5 minutes) while mail value increases linearly (`+10%/shift`). Compounding quota by 1.16× per shift outpaces linear value inflation so required physical throughput climbs ~1.08–1.12× every shift (gentler than the earlier +20%/shift curve, Evan 2026-12-09). Endless ceilings move correspondingly later: a strong solo factory typically hits its ceiling around shifts 13–16 (previously 9–12), and a well-built 4-player factory (multiple sorted belt lines, trucks, NPC drivers, boat/port, perks) is overtaken around shifts 16–24 (previously 12–18). See chapter 11 §3 for the full shifts 1–20 quota table.

### 3.2 Spawn budget

```  
spawnValue(shift, n) = quota(shift, n) × spawnOverhead      // spawnOverhead baseline 1.6  
```

The PO spawns mail whose summed value equals spawnValue over the Delivery phase, so a team that delivers \~63% of what spawns, correctly and on time, exactly meets quota. Mail mix (letters vs packages vs cargo) shifts toward larger items in later shifts (see chapter 03, mail mix table). Batches are sized so that the per-batch value is spawnValue / batchesPerShift.

### 3.3 Complaint meter

- Range 0–100, team-wide, decays 1 point per 10 s during Delivery.  
- Misdelivery: +5 (letters) to +20 (cargo), scaled by value class. Backlog: +1 per 15 s tick while Intake is overflowing. Late delivery: +2.  
- Effects: raid budget multiplier 1 + complaint/100 (max 2×); at ≥ 75 a "Postal Inspector" event is scheduled for the next Payday (a one-shift penalty perk such as "Audit: −10% earnings").  
- Displayed on the HUD as a stamped envelope that fills red.

## 4. Perks

Perks are run-scoped modifiers applied to data-driven stat blocks. They never require new code paths: every perk is a list of StatModifier and/or UnlockRecipe entries (chapter 08).

### 4.1 Categories

| Category | Scope | Examples |  
| :-: | :-: | :-: |  
| Carrier | Personal | +movement speed, +inventory rows, faster mailbox insert, double jump, bike sprint, weapon fire rate / ammo efficiency / spread pellets / pierce, health regen, faster repairs |  
| Facility | Team | belt speed, sorter filter slots, inserter rate, depot capacity, shared build range, road & boat fleet speed |  
| Postal Service | Team | quota −1%/stack, letter value +2.5%/stack, bulk letter bundles, misdelivery penalty −5%/stack, faster complaint decay, extra district preview |  
| Defense | Team | wall HP, turret damage, hammer damage/knockback, team melee & weapon fire rate drill, raider coin bounty, raid warning earlier |

### 4.2 Rules

- **100-stack rebalance (ML-51)**: every stackable numeric perk — personal and team alike — has `maxStacks = 100` with 1/4 of its original per-stack strength since 2026-12-31 (so 4 stacks match the original single-stack power; Hot Barrels keeps 1/10; Big Pockets gives a whole row per stack, `maxStacks = 4`). Rule-changing and on/off unlock perks (`bunny_hop`, `second_wind`, `local_knowledge`, `extra_labels`, `presort`, `shared_build`, `forecast_desk`, `grace_period`, `priority_post`, `insured`) stay at `maxStacks = 1` with their full effect.
- **Distinct 5-personal-perk cap**: personal perks go to whoever picks up the drop and stack per player up to `maxStacks`, with a cap of **5 distinct personal perks** per player (`personalPerkCap = 5`, counting distinct perks rather than total stacks). Taking another stack of a personal perk you already hold is allowed even at 5 distinct perks (until that perk hits `maxStacks`); taking a 6th distinct personal perk is refused (`PerkCapped`) and the drop stays on the ground for eligible teammates.
- **Team stacking**: team perks apply to the whole team and stack up to `maxStacks` (100 for numeric team perks; 1 for rule/unlock team perks). Anyone — including a player at the 5-distinct personal cap — can pick up an eligible team perk drop. Uncollected team drops on the ground are only excluded from further rolls once `held + onGround >= maxStacks`.
- **Stat curves and clamps**: high-stack stats that would otherwise explode, hit 0, exceed 100%, or overflow container grids are bounded deterministically in `StatCurves` / `StatSheet.Resolve` (C¹ soft-cap diminishing returns above the 10-stack knee, or hard clamps for integer rows/slots/ratios/floors; see chapter 10 §4.6).
- Perk effects apply immediately on pickup and persist until Results.
- Full pool (39 perks: 15 personal, 24 team; 17 Common, 14 Uncommon, 8 Rare; 29 stackable at `maxStacks = 100`, 10 rule/unlock at `maxStacks = 1`; no power-related perks) is in chapter 10.
- In **Perk choice mode** (§2.5), both the chooser's eligible perk list and the server's confirm validation reuse these exact rules (`SimWorld.CanChoosePerk` / `SimWorld.CanTake`, host rank pool, prerequisites, distinct 5-personal cap, per-perk `maxStacks`, exclusions, and team stacking) with no duplicated eligibility logic: a perk is offered only while strictly below its `maxStacks`.

## 5. Meta-progression

### 5.1 Postal Rank

- Players earn Postal Rank XP at Results (Practice runs award 0 XP):  
  ```  
  shiftXp     = 100 × min(shiftsCompleted, 5) + 50 × max(0, shiftsCompleted − 5)  
  milestoneXp = 50 × floor(shiftsCompleted / 5)                // +50 every 5 completed shifts (replaces Victory bonus)  
  deliveryXp  = min(2000, 5 × max(1, floor(teamDeliveries / players)))  
  baseXp      = min(4000, shiftXp + milestoneXp + deliveryXp)  
  exitXp      = 1000 / 2500 / 5000 leaving by the 1st / 2nd / 3rd+ exit (§2.6), else 0; 0 for a playtest run  
  totalXp     = round((baseXp + exitXp) × (1 + 0.10 × activeStamps))  
  ```  
- Diminishing shift XP after shift 5, the 5-shift milestone bonus (replacing the old 50 XP Victory bonus), and the delivery/base caps keep progression pacing identical at the shift-5 checkpoint (~2550 XP ≈ 5 ranks) while preventing a single 20-shift endless run from skipping the entire unlock track.  
- Rank thresholds grow linearly (500 XP per rank, tunable). Ranks unlock content, never stats.

### 5.2 Unlock tracks

| Rank | Unlock |  
| :-: | :-: |  
| 1 | Default: Land starter kit, Small Island archetype, base perk pool, Postage Stamps tier 1 |  
| 2 | Sea starter kit (rowboat blueprint pre-unlocked, +1 rope) |  
| 3 | Large Island archetype |  
| 4 | Lucky Drops (+25% relative perk drop chance for the host's run; replaces the former second Draft reroll) |  
| 5 | Facility perk pool expansion (sorter perks) |  
| 6 | Postage Stamps tier 2 |  
| 8 | Rest of the Defense perk pool (Early Warning, Reinforced, Insured, Hazard Pay; Union Muscle, Militia Drill and Hot Barrels are open from Rank 1) |  
| 10 | Pipes starter kit (pipes and one pump pre-unlocked) |  
| 12 | Postage Stamps tier 3 |  
| 15+ | Cosmetics (uniforms, truck liveries, mailbox skins) every rank |

Unlocks are stored in the local MetaProfile (chapter 08). In a multiplayer lobby, available archetypes and Stamps are the union of the host's unlocks; starting kits are per player from their own profile.

### 5.3 Seeds

- A seed is a 32-bit integer plus the ordered list of active Postage Stamps and the archetype. Encoded as a shareable string, e.g. PM1-SMALL-7F3A9C21-CM.DR.  
- Same seed + same stamps + same player count reproduces map, mail schedule, and perk drop rolls (from the deterministic `perks` RNG stream). Player actions diverge outcomes.  
- A "Daily Seed" (UTC date hashed) is offered in the lobby with a fixed stamp set for leaderboards (deferred: leaderboard backend).

## 6. Postage Stamps (difficulty modifiers)

Selected in the lobby by the host. Each stamp has a score multiplier and a tier requirement.

| Stamp | Tier | Effect | Score × |  
| :-: | :-: | :-: | :-: |  
| Rush Hour | 1 | Delivery phase −30 s | 1.10 |  
| Cursed Mail | 1 | 10% of mail is Cursed: misdelivery spawns a mini-raid on the spot | 1.15 |  
| Heavy Load | 1 | Package mix skews one size class larger | 1.10 |  
| Double Raids | 2 | Raids also occur in the first 60 s of Delivery | 1.25 |  
| No Roads | 2 | Roads are dirt paths: vehicles 40% slower off asphalt | 1.15 |  
| Postal Audit | 3 | Complaint meter decays 50% slower; Inspector at ≥ 50 | 1.20 |  
| Megamail | 3 | All mega enemies 2× as frequent | 1.25 |  
| Skeleton Crew | 3 | Quota uses playerScale(n+2) | 1.30 |

Multipliers are multiplicative. Score is totalEarned × product(stampMultipliers) and is shown on Results. (Eight stamps; Brownout is not in Arcade v1.)

## 7. End conditions

| Condition | Result |  
| :-: | :-: |  
| Quota missed at any Payday | Run Over |  
| The team votes to leave at an open exit (§2.6) | Results as a win (`Victory`), plus the exit's XP |  
| Post Office HP reaches 0 | Run Over (immediate) |  
| All players disconnect | Run ends without Results; server shuts down after 60 s grace |  
| Host restarts to lobby (Pause menu) | Run ends cleanly without Results; all connected players return to Lobby keeping world, seed, mode, and Postage Stamps |  
| Host quits | Run ends for everyone (no host migration in v1). Results shown with "Run abandoned". |

Arcade runs are endless: there is no fixed final shift, and the one way to win is to leave by an exit (§2.6). Practice mode keeps a fixed 2-shift completion ("Practice Done"). Individual player death never ends the run. If every player is dead simultaneously the run continues; respawns proceed as normal.

## 8. Solo and small-group adjustments

- playerScale(1) = 1.0 is the baseline; solo is the tuning reference.  
- With 1–2 players, raid budgets are reduced by 20% and enemy target selection favours constructs over players so a solo player can keep delivering.  
- The NPC driver at the Vehicle Depot is available from shift 2 in solo runs (shift 3 in groups) so a solo player has an "extra pair of hands" earlier.

## 9. Free Play differences (for reference)

Free Play uses the same state machine with: no Payday fail, no perk drops (replaced by the tech tree), Delivery of unbounded length with a day/night cycle, raids on a night schedule, persistent saves, and the full map archetypes including Land. Everything else in this spec applies.

## 10. Mail Cannon Free-for-All

Mail Cannon Free-for-All (`RunMode.Ffa`) is a separate competitive mode on the **Small Island** (`small_island`) where every carrier fights for themselves using the existing mail cannon (plus melee/slingshot; see chapter 05 §8). Co-op modes (Normal, Practice, Daily) are unchanged.

### 10.1 Lobby pick and phase flow

- **Lobby selection**: only the lobby host can toggle Free-for-All, using `[I]` (`InputActions.Ffa`). Toggling FFA on locks the archetype to **Small Island** with no Postage Stamps and updates the Lobby world plate to `"Free-for-All · mail cannon"` (mode keys switch from `[I] FFA` to `[I] leave FFA`; pressing `[I]` again leaves FFA and rolls a normal seed).
- **Phase flow**:
  ```
  Lobby -> Generating -> Prep (5 s countdown) -> Delivery (8 min match) -> Results -> Lobby
  Any non-Lobby phase -> Lobby (host Restart to Lobby from Pause menu; clean return without Results, keeping lobby settings and connections)
  ```
  - `Prep` is reused as a fixed 5 s pre-match countdown (`ffaCountdownSeconds`); players cannot ready up to skip it (`SetReady` returns `WrongPhase`).
  - `Delivery` is reused as the 8-minute match (`ffaMatchSeconds = 480 s`). When `Delivery` begins, players are placed at spread-out FFA spawn points with starting cannon ammo, Small Package ammo pickups spawn around the island, and brand-new joins are closed (`AcceptsPlayers == false`; only disconnected players reconnecting by account within the disconnect grace period may return).
- **Turned off in FFA**: no mail spawning or delivery (`HasMailEconomy == false`), no quota, no team wallet/gold, no PO shop, no enemy raids (`HasRaids == false`), no random run events (`HasRunEvents == false`), no `Payday` phase, no Postal Rank XP (`AwardsXp == false`), and no death bags.

### 10.2 Scoring, kill limit, sudden death, and draw

- **Scoring**: every credited knockout increments the killer's `FfaKills` by 1 (never negative). Suicides and unattributed environmental deaths credit no kill.
- **Trade kill**: a cannon shell already in flight still credits its owner if the owner died or respawned before the shell landed, provided the owner is still in the match and not `Away`; a disconnected or away owner receives no credit. Fallback credit via `Player.LastAttacker` (when a lethal blow has no explicit attacker) still requires a living, present, non-away player.
- **Kill limit**: reaching `ffaKillLimit` (20 kills) as sole leader ends the match immediately (`EndFfaMatch`), transitioning to `Results` with `RunOutcome.Victory` and `Winner = leader`.
- **Time-up and sudden death**: when the 8-minute match clock expires, a sole leader wins immediately. If two or more players are tied for the highest kill count, the match stays in `Delivery`, sets `Global.SuddenDeath = true`, and extends the phase clock by `ffaSuddenDeathSeconds` (60 s). During sudden death, the first kill that establishes a sole leader wins immediately.
- **Draw**: if a top-score tie still stands when sudden death expires (or no sole leader exists), the match ends in a draw (`RunOutcome.Victory`, `Results.Winner = EntityId.None`).
- **Results**: displays the winner (or Draw) and authoritative per-player kill ranking (`PlayerResult.Kills`), awards 0 XP, and returns to the Lobby when the host continues (or restarts on the same/new seed).

### 10.3 Balance keys (`content/balance.json`)

| Key | Value | Purpose |
| :-: | :-: | :-: |
| `ffaCountdownSeconds` | `5` | Pre-match countdown duration in `Prep` (s) |
| `ffaMatchSeconds` | `480` | Match length in `Delivery` (8 min, s) |
| `ffaSuddenDeathSeconds` | `60` | Sudden-death overtime extension on a top-score tie (s) |
| `ffaKillLimit` | `20` | First-to kill target that wins the match immediately |
| `ffaRespawnSeconds` | `3` | Knockout respawn delay (s) |
| `ffaProtectionSeconds` | `2` | Post-respawn spawn protection duration (s; no yard carry-over) |
| `ffaPickupCount` | `12` | Spread-out Small Package ammo pickup slots around the island |
| `ffaPickupRespawnSeconds` | `15` | Per-slot respawn time after a pickup is collected (s) |
| `ffaPickupAmmo` | `3` | Small Packages granted per ammo pickup |
| `ffaStartAmmo` | `2` | Small Packages granted on match start and each respawn |

### 10.4 Protocol and known limit

- **`m5.10`**: `Global` mode/playtest bitfield adds mode bit `16` (`RunMode.Ffa`).
- **`m5.11`**: `PlayerDied` adds `u32 killerPlayer`; `Results` adds `u32 winner` (`EntityId.None` on draw or non-FFA); `Global` bitfield adds `suddenDeath` bit `32`.
- **Known limit — mid-match reconnect tally**: a client that disconnects and reconnects by account into an active FFA `Delivery` phase counts only kills observed after rejoining until `Results` arrives (when authoritative `PlayerResult.Kills` replaces the local tally), because `Welcome` carries no per-player kill counts. Syncing pre-reconnect kill tallies in `Welcome` requires protocol `m5.12`.

### 10.5 Two-client verification driver (`--ffa-shot` / `--ffa-guest`)

`src/App/FfaShotDriver.cs` drives a live two-client FFA match over loopback ENet, verifying Lobby pick (`"Free-for-All · mail cannon"`), Generating -> countdown -> match start, three real mail-cannon hits (`100 -> 60 -> 20 -> KO`), kill feed, 3 s respawn countdown and 2 s spawn protection, score plate, Tab-held live scoreboard, and Results (including winner ranking and hidden Post Office HP tracker, Postal Rank tracker, and gold readout), saving screenshots and crops to `--shots=<DIR>`.

Build first, then launch host and guest against a free UDP port (e.g. under Xvfb or a desktop display):

```bash
~/.dotnet/dotnet build PerformativeMail.csproj -nodeReuse:false -v quiet -nologo

# Host (--ffa-shot implies --playtest-no-timer; pass it explicitly if desired):
godot --path . --rendering-driver opengl3 --resolution 1280x720 --position 0,0 -- \
  --ffa-shot --playtest-no-timer --port=24961 --wait-players=2 --shots=/path/to/shots \
  --name=Alice --profile=/tmp/ffa-alice.json --settings=/tmp/ffa-set-a.json

# Guest (launch once the host is listening):
godot --path . --rendering-driver opengl3 --resolution 1280x720 --position 1600,0 -- \
  --ffa-guest --join=127.0.0.1:24961 --shots=/path/to/shots \
  --name=Bob --profile=/tmp/ffa-bob.json --settings=/tmp/ffa-set-b.json
```

Both processes exit `0` printing `FFA SHOTS OK` (host) and `FFA GUEST OK` (guest).
