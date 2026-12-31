# 05 — Combat

Hostile enemies attack players and their constructs in swarms. The design doc describes the roster in Clash of Clans terms (Barbarian, Archer, Giant, Wall Breaker, Hog Rider, Balloon, Tank) with randomly spawned "mega" versions. This chapter defines player combat, the enemy roster and AI, wave generation, mega variants, defenses, and construct damage.

Combat is deliberately shallow compared to logistics: it is a pressure system that punishes fragile factory layouts and rewards walls, turrets, and coordination, not a hero shooter.

## 1. Player combat

### 1.1 Stats

| Stat | Baseline |  
| :-: | :-: |  
| HP | 100 |  
| Regen | 2 HP/s after 5 s without damage |  
| Walk / sprint | 5 / 7.5 m/s (weight-scaled, chapter 03) |  
| Respawn | 10 s at the PO, inventory dropped as a death bag |

Berries heal 25 HP over 5 s. Bandage (shop) heals 50 HP instantly.

### 1.2 Weapons

Tools double as weapons; dedicated weapons come from the shop (`tool.weapon` block in `content/items/tools.json`, doc 08 §2.1). Standard melee is a 0.6 s swing with a 60° arc; dedicated weapons support melee stabs, server-side hitscan, deterministic multi-pellet spreads, and server-simulated returning projectiles with pooled client VFX. Held in the hotbar, LMB (`Attack`) uses the weapon while RMB (`AltAttack`) keeps the mail cannon.

| Weapon | Damage | Rate | Range | Notes |  
| :-: | :-: | :-: | :-: | :-: |  
| Fists | 5 | 0.5 s | 1.5 m |  |  
| Axe | 15 | 0.6 s | 2 m | Also harvests wood |  
| Pickaxe | 12 | 0.6 s | 2 m | Also harvests stone/ore; 2× vs Tanks |  
| Mail Bat | 25 | 0.7 s | 2.5 m | Shop 150 ¢; knockback 2 m |  
| Slingshot | 12 | 0.8 s | 25 m | Shop 200 ¢ (shift 2); uses Stone as ammo (1 Stone = 5 shots); hits Balloons |  
| Letter Opener (`letter_opener`) | 10 | 0.3 s | 1.8 m | Shop 120 ¢ (shift 1); narrow 40° melee stab; scales with `Stat.MeleeDamage`; ground raiders only (cannot hit Balloons); no ammo |  
| Stamp Shooter (`stamp_shooter`) | 6 | 0.2 s | 20 m | Shop 300 ¢ (shift 2); rapid hitscan; uses Stone as ammo (1 Stone = 10 shots; no Paper material exists); hits Balloons |  
| Bulk Mailer (`bulk_mailer`) | 5 × 6 (30) | 1.2 s | 12 m | Shop 450 ¢ (shift 2); 5 deterministic hitscan pellets fanned evenly across 20° (zero RNG), each hitting the first body on its line; uses Stone as ammo (1 Stone = 2 volleys); hits Balloons |  
| Boomerang Parcel (`boomerang_parcel`) | 20 | 1.5 s | 18 m | Shop 400 ¢ (shift 2); thrown projectile (18 m/s out and back) that pierces all enemies/rivals (each target at most once per throw), stops its outward leg on solid tiles/constructs without damaging constructs, and homes back to the thrower (cannot re-throw while in flight); hits Balloons; no ammo |  
| Package Cannon | 40 AoE r=2 m | 2 s | 30 m | Shop 600 ¢ + blueprint; fires a Small Package from inventory (the package is destroyed; misdelivery penalty does not apply, but the mail is lost) |  

Friendly fire is off in co-op (see §8 for Free-for-All). Players cannot damage constructs with weapons (deconstruct instead).

## 2. Enemy roster

Enemies are server-only agents: a character body on the server with a behaviour tree, replicated as transform + animation state. Baseline stats (tunable, chapter 11). "Target" is the acquisition priority list; enemies pick the nearest valid target of the highest priority class within aggroRange, re-evaluating every 1 s.

| Enemy | HP | Damage | Attack rate | Speed | Target priority | Behaviour |  
| :-: | :-: | :-: | :-: | :-: | :-: | :-: |  
| Barbarian | 60 | 10 | 1.0 s | 4.5 m/s | Nearest of: player, construct | Melee swarmer. Spawns in groups of 3–6. Paths on the routing graph then straight-lines the last 15 m. |  
| Archer | 40 | 8 | 1.5 s | 4 m/s | Player > turret > construct | Ranged 15 m. Keeps 10 m distance; retreats from approaching players. Fires 24 m/s arrows after a 0.4 s draw (dodgeable by strafing). Pairs with Barbarians. |  
| Giant | 400 | 40 | 2.0 s | 3 m/s | Construct (buildings first: depots, sorters) > player | Slow siege unit. Ignores players unless attacked by one within 5 m for 3 s. Does not prioritise generators (none exist in v1). |  
| Wall Breaker | 30 | 150 to walls/gates/belts, 20 otherwise | Suicide (0.4 s fuse) | 6 m/s | Wall > gate > belt segment | Runs to the nearest wall or belt in the path to the PO, lights a 0.4 s fuse (`fuseSeconds`, telegraph ring + fiery flash), and explodes (r = 1.5 m). Killing it mid-fuse cancels the blast. |  
| Hog Rider | 120 | 20 | 1.0 s | 7 m/s | Depot > Vehicle Depot > chest > player | Jumps over walls (1 m). Steals: each hit on a container pulls 1 random item out and drops it as a WorldItem 3 m away. |  
| Balloon | 90 | 30 AoE r=2 m | 3.0 s | 2.5 m/s | Turret > depot > Vehicle Depot > sorter | Airborne (6 m). Only ranged weapons and turrets can hit it. Drops bombs on turrets and logistics hubs (0.4 s release wind-up + 0.5 s fall with ground ring before blast). |  
| Tank | 900 | 60 | 3.0 s | 2 m/s | PO > depot > any construct | Shift 4+ only. Pushes constructs it walks into (destroys belts in path). Pickaxe deals 2×. |

Enemies never attack mailboxes or resident houses. Enemies attack any construct blocking their path (walls) even if not their preferred target.

### 2.1 Mega variants

When an enemy is spawned there is a megaChance (baseline 5%, +2% per shift, capped at 50%, then ×2 with the Megamail stamp) to spawn as a Mega:

- HP ×2.5, damage ×1.5, scale ×1.4, speed ×0.9.  
- Aura: nearby normal enemies of the same type gain +20% speed within 8 m.  
- Guaranteed drop on death: a Lost Parcel (Medium Package with a random unlocked address, value ×3) plus 2 Iron Ingots.  
- Perk drop bonus: +15% additive perk drop chance (capped at 100%) and rarity weight bonus [+0 Common, +15 Uncommon, +25 Rare].  
- Announced on the HUD when spawned ("Mega Giant sighted, north").

### 2.2 Drops

| Enemy | Material drop (chance) | Perk drop chance | Perk rarity weights (C / U / R) |  
| :-: | :-: | :-: | :-: |  
| Swarmling | none | 1.2% | 80 / 18 / 2 |  
| Wall Breaker | nothing (0% on self-destruct) | 1.8% (if killed) | 75 / 22 / 3 |  
| Barbarian (Raider) | 1 Fiber (50%) | 3% | 70 / 25 / 5 |  
| Archer | 2 Stone (50%) | 3.6% | 65 / 28 / 7 |  
| Hog Rider | returns 1 stolen item (100%) | 6% | 55 / 35 / 10 |  
| Balloon | 1 Oil Can (30%) | 7.2% | 50 / 38 / 12 |  
| Giant | 3 Stone, 1 Iron Ore (100%) | 15% | 35 / 45 / 20 |  
| Tank | 4 Iron Ingot (100%) | 30% | 20 / 45 / 35 |

Normal material/coin drops are WorldItems with a 2 min (120 s) despawn.

**Perk pickups** drop alongside normal loot on enemy death (never on Wall Breaker self-destruct) and are rolled deterministically on the `perks` RNG stream:
- Rare weight increases by +5 per shift beyond shift 1; Mega enemies add +15% drop chance and [+0, +15, +25] rarity weights.
- **First-raid-wave guarantee**: pulse 1 of every shift's raid marks the N highest-cost spawned enemies (tie-break: Mega first, then spawn order) as guaranteed perk drops when killed, where `N = present players × perkFirstRaidWaveGuaranteedPerPlayer` (baseline 1 per present player). If pulse 1 spawns fewer than N enemies, the remainder carries over to the next pulse(s) of that raid.
- **Pity counter**: off since 2026-12-31 (`perkPityStepChance` 0), because it handed out most of a big raid's perks. Each kill without a perk drop still increments a run-scoped dry-kill counter (reset to 0 on any perk drop), so content can set a step again: past `perkPityStartKills` (6) dry kills, each further kill adds the step to the chance.
- **Rank 4 Lucky Drops**: if the host is Postal Rank 4+ (or `--playtest-stamps`), base enemy perk drop chances are multiplied by ×1.25.
- **Despawn**: perk pickups last 300 s (5 min) and persist through Payday so late-raid drops can be collected before the next shift's Prep clears combat entities.

### 2.3 Attack wind-ups, reach, and telegraphs

Enemy attacks are tuned so visuals honestly show **when** and **where** hits land and players can dodge by stepping out of reach or out of a projectile's path:

- **Wind-up duration**: All standard enemy melee, ranged, and bomb-release attacks commit to a `0.4 s` (`enemyWindupSeconds`, 12 sim ticks) wind-up before the strike/release tick. Wall Breakers commit to a data-driven `0.4 s` fuse (`traitParams.fuseSeconds`, 12 ticks) when reaching their target; killing a Wall Breaker during its fuse cancels the explosion (and can drop its normal 3% perk chance).
- **Honest melee reach**: Against players, the strike check uses the exact reach `attackRange + radius` (zero hidden slack; `0.2 m` slack remains only for immovable constructs and the Post Office). Melee enemies step `0.15 m` inside their hit reach before committing so small crowd bumps never whiff a stationary target. Standard melee (`barbarian`, `swarmling`, `hog_rider`) checks the committed frontal hemisphere outside point-blank (`radius + playerRadius`), so circling behind a swinging raider dodges; Siege (`giant`) slams a full 360° circle matching its ground telegraph.
- **Simulated projectiles**:
  - **Archer arrows** spawn as real sim projectiles at the end of the `0.4 s` draw (aimed along the target direction tracked during wind-up) and travel straight at `enemyArrowSpeed` (`24 m/s`, sub-stepped every `0.25 m`, player hit radius `playerRadius + 0.15 m = 0.55 m`). Strafing perpendicular to the shot line dodges incoming arrows; client visuals fly at the same `24 m/s` speed and stop on hit.
  - **Balloon bombs** release at the end of the `0.4 s` drop wind-up and fall for `enemyBombFallSeconds` (`0.5 s`, 15 ticks) before detonating (`bombRadius = 2.0 m`, player hit radius `2.0 + 0.4 = 2.4 m`). Clients show a ground target ring during both the hoist wind-up and the `0.5 s` fall, exploding on the exact impact tick.
- **Ground ring telegraphs**: Heavy slams (`giant`, `tank`), Wall Breaker fuses, and Balloon bomb drops project an unshaded ground ring with an expanding inner fill disc locked to the authoritative strike centre and exact player-centre hit radius (`Reach`). Wall Breakers also pulse bright fiery orange during their fuse.

## 3. Waves

### 3.1 Schedule

- Raids occur during the last 90 s of Delivery on every shift from shift 2 onward (and the first 60 s with Double Raids). A warning plays 15 s before the first spawn ("Raid incoming from the east") with the spawn edge(s) marked on the map and compass.  
- A raid is a sequence of spawn pulses every 15 s (6 pulses in 90 s). Each pulse spends part of the wave budget, subject to the simultaneous alive-enemy cap (`maxAlive = 48`) so late endless shifts never overwhelm tick budgets or readability.

### 3.2 Budget

```  
waveBudget(shift, n) = baseBudget(shift) × waveScale(n) × complaintMult × stampMult × soloMult

baseBudget(shift):
  shift 1..5  = [0, 120, 150, 250, 360]          // shift 1 has no raid; tuned live baseline
  shift N>5   = min(10000, round(baseBudget(N - 1) × 1.15))   // +15%/shift (1150‰), integer rounded
waveScale(n)  = 1 + 0.35 × (n − 1)               // 8 players: 3.45×  
complaintMult = 1 + complaint / 100              // max 2×  
soloMult      = 0.8 if n \<= 2 else 1.0  
```

Budget is spent on enemies by cost:

| Enemy | Cost | Unlock shift | Weight by shift 2 / 3 / 4 / 5+ |  
| :-: | :-: | :-: | :-: |  
| Barbarian | 10 | 2 | 60 / 40 / 30 / 25 |  
| Archer | 15 | 2 | 30 / 30 / 25 / 20 |  
| Giant | 60 | 3 | 0 / 15 / 15 / 15 |  
| Wall Breaker | 12 | 3 | 0 / 10 / 15 / 10 |  
| Hog Rider | 25 | 3 | 0 / 5 / 10 / 10 |  
| Balloon | 30 | 4 | 0 / 0 / 5 / 10 |  
| Tank | 150 | 4 | 0 / 0 / 1 (max 1) / 10 (max 3) |

Shift 6+ reuses shift 5's mature enemy weights and per-wave Tank cap (max 3).

Pulse composition: pick weighted enemy types until the pulse budget is spent or `maxAlive` (48) is reached (pulse budget = waveBudget / 6, with pulse 6 getting +50% "finale"). Spawn edges: 1 edge for pulses 1–3, 2 edges for 4–6 (chosen from edges facing unlocked districts). From shift 5 onward (`guaranteedMegaFromShift = 5`), pulse 6 always includes at least one Mega.

### 3.3 Targeting the factory

Enemies use the routing graph to approach the PO, then divert to targets by priority. Constructs within 30 m of an enemy's path are "noticed". This means factories built along the road from the spawn edges to the PO are hit first; factories tucked behind the PO are safer. Walls redirect pathing: the pathfinder treats walls as impassable except for Hog Riders, and Wall Breakers seek the wall segment on the shortest blocked path.

### 3.4 End of raid

When the shift clock ends, all enemies enter Flee: they run to their spawn edge for 5 s, then despawn. Enemies never persist into Prep.

### 3.5 Enemy health growth and exit bosses (2026-12-31)

**Health growth**: enemies keep their table health up to the first exit (shift 10). After it every enemy's health grows 15% per shift, compounding: ×1.15 on shift 11, ×2.0 on shift 15, ×4.0 on shift 20 (`hpGrowthPermille`, `hpGrowthAfterShift`).

**Exit bosses** come with the first pulse of an exit shift's own raid (chapter 01 §2.6):

| Exit shift | Boss (placeholder names) | Body | HP | HP solo |  
| :-: | :-: | :-: | :-: | :-: |  
| 10 | Toll Giant | Mega Horned Giant in a collector's cap, a toll barrier for a club | 5,500 | 5,000 |  
| 15, 20, 25, … | Toll Tank | Mega Iron Tank in yellow plate, a striped ram, a toll booth on its back | 8,000 | 6,000 |

- The HP is the same for any team of two or more, lower for one carrier alone (`hpSolo`), and does not grow.
- **Each has one attack of its own** besides its kind's, every 9 s when a carrier (else a turret) is near, shown on the ground while it winds up (data: `attack` in waves.json):
  - *Toll Giant, shockwave*: a 7 m ring after 1.2 s; 35 damage to everybody standing in it and 40 to what is built there. Run out of it or jump as it lands.
  - *Toll Tank, charge*: a 13 m lane after 1.1 s, then it runs it at 14 m/s; 50 damage to each carrier in the lane, 150 to a construct. The lane does not follow a carrier who steps aside. What survives the hit (a stone wall), a house or water ends the run.
  - After either it rests 2.5 s, coins circling over it, and takes 1.5× damage.
- Below 2/3 of its health it calls 4 Swarmlings, below 1/3 it calls 4 Raiders and moves 1.5× as fast (8 at each call for teams of 4+).
- The team has the 90 s raid window. A boss still standing at the end flees with the raid.
- The HUD shows its name and health with marks at 1/3 and 2/3. Prep of an exit shift announces it in the feed.

Measured before the bosses had their own attacks and solo health, with bots in the game itself (48 runs an arm; one turret a shift, two for 4 players; Rank 1): the first boss falls in 58% of solo runs and 81% of 4-player runs, the second in 31% and 46%, the third in 0% and 10%. Bots that always take turret perks beat the first two in 100% / 88% solo and 79% / 100% with 4 players (24 runs).

With both (same bots, first two exits): solo, the first boss falls in 80 to 87% of 60 runs and the second in 62 to 65%; with 4 players 60 to 75% and 48 to 55% of 40. The range is a bot that dodges against one that does not.

## 4. Defenses

| Construct | Footprint | HP | Cost | Function |  
| :-: | :-: | :-: | :-: | :-: |  
| Wooden Wall | 1 tile | 300 | 2 Logs | Blocks ground enemies. Hog Riders jump it. |  
| Stone Wall | 1 tile | 800 | 3 Stone | As above; Wall Breaker damage reduced 50% |  
| Gate | 1 tile | 500 | 3 Logs, 1 Iron Ingot | Opens for players and friendly vehicles; enemies treat as wall |  
| Spike Strip | 1 tile | 150 | 1 Iron Ingot | 15 dmg/s to ground enemies standing on it; does not block |  
| Turret | 1 tile | 400 | Blueprint; 4 Iron Ingot, 1 Stone | 12 dmg / 0.5 s, 18 m range; always fires at full rate; targets nearest enemy, can hit Balloons. Player-operated: 2× fire rate and manual aim |  
| Alarm Post | 1 tile | 100 | 1 Log, 1 Iron Ingot | Extends raid warning by 15 s and marks enemies within 40 m on the map |  
| Repair Hammer (tool) | — | — | Shop 100 ¢ | Repairs 50 HP/s to a construct; consumes materials at 25% of build cost per full HP bar |

Turrets and spike strips do not damage players.

## 5. Construct damage

Every construct has HP (chapter 10 lists them; baseline: belt piece 80, pipe piece 100, sorter 500, inserter 120, chest 200, depot 800, vehicle depot 1000, port 1200, PO 3000). Vehicles: bike 150, truck 600, rowboat 120, motorboat 500.

- At 0 HP a construct becomes a Ruin: a non-functional ghost occupying its tiles. Items inside a destroyed container spill as WorldItems (mail returns to Intake after despawn). Belt items on a destroyed segment drop.  
- A Ruin can be rebuilt during Prep for 50% of its material cost (interact with the ruin), restoring its configuration (sorter filters, route console routes). During Delivery a ruin must be deconstructed (free) and rebuilt at full cost, or left in place.  
- The PO cannot become a ruin: at 0 HP the run ends. The PO regenerates 5 HP/s during Prep and can be repaired with the hammer.  
- Damage numbers and a health bar appear over constructs when damaged; the HUD shows a compass marker for any construct under attack.

## 6. Cursed Mail (Postage Stamp)

When the Cursed Mail stamp is active, 10% of mail carries the Cursed flag (glowing purple label). Misdelivering a cursed item spawns a mini-raid at the mailbox: 4 Barbarians + 1 Archer (30 budget), no warning. Correct delivery pays ×1.5.

## 7. Free Play notes

In Free Play raids follow the day/night cycle (one raid per night after night 2) and the budget scales with total constructs built rather than shift number. Everything else in this chapter applies unchanged.

## 8. Mail Cannon Free-for-All combat

In `RunMode.Ffa` (chapter 01 §10), enemies and raids are disabled and player weapons damage rival carriers. Co-op friendly fire remains strictly off (`M3AssertionTests.NoFriendlyFire_TheHammerTheCannonAndTheSlingshotHurtNoCarrier`).

### 8.1 Player damage, weapons, and protection

Carriers keep baseline 100 HP and standard regeneration (2 HP/s after 5 s without damage).

| Weapon | FFA damage | Delivery & rules |
| :-: | :-: | :-: |
| Package Cannon (`AltAttack`, RMB / LT) | **40** AoE | Blast radius `2.0 m` (+ player radius `0.4 m`), `2.0 s` cooldown, `30 m` range, `40 m/s` projectile speed. In FFA, shells also detonate on living, non-protected enemy players on direct touch (`0.4 + 0.35 = 0.75 m`) or proximity fuse (`0.4 + 1.2 = 1.6 m` as the shell passes), never on the shooter. Three hits knock out a full-HP player (`100 -> 60 -> 20 -> 0`). |
| Hammer / Mail Bat (`Attack`, LMB / RT) | **25** | Current `hammerDamage` value; `0.7 s` cooldown, `2.5 m` range (+ melee body slack), `60°` arc. Predates the KO-time floor rule (known limit, unchanged). |
| Slingshot (held `Attack`) | **12** | Current `shoots.damage` value; server-side hitscan, `0.8 s` cooldown, `25 m` range (consumes Stone ammo if carried). |
| Letter Opener (`letter_opener`, held `Attack`) | **7** | Fast melee stab, `0.3 s` cooldown, `1.8 m` range (+ melee body slack), `40°` arc; scales with `Stat.MeleeDamage`. |
| Stamp Shooter (`stamp_shooter`, held `Attack`) | **4** | Rapid hitscan, `0.2 s` cooldown, `20 m` range; 1 Stone = 10 shots. |
| Bulk Mailer (`bulk_mailer`, held `Attack`) | **4** / pellet (**20** full volley) | 5 deterministic hitscan pellets across `20°`, `1.2 s` cooldown, `12 m` range; 1 Stone = 2 volleys. |
| Boomerang Parcel (`boomerang_parcel`, held `Attack`) | **20** (once per throw) | Thrown piercing projectile (`18 m/s`, `18 m` range), `1.5 s` cooldown (cannot re-throw while in flight), returns to thrower; hits each rival at most once per throw so return catches cannot double-hit. |

Effective FFA knockout time against a full 100 HP carrier (first hit at `t = 0`, regen ignored because hits arrive faster than 5 s): `(ceil(100 / damagePerAttack) - 1) × cooldown`. Every new shop weapon is tuned so its base KO time is **≥ the Package Cannon's 4.0 s** (verified automatically from content data by `WeaponsTests.EveryContentWeaponWithFfaDamage_HasEffectiveKoTimeAtLeastThePackageCannons`):

| Weapon | FFA damage / attack | Hits to KO (100 HP) | Base cooldown | Effective KO time | Status |
| :-: | :-: | :-: | :-: | :-: | :-: |
| Package Cannon | 40 | 3 | 2.0 s | **4.0 s** | Baseline floor |
| Letter Opener | 7 | 15 | 0.3 s | **4.2 s** | ≥ 4.0 s |
| Stamp Shooter | 4 | 25 | 0.2 s | **4.8 s** | ≥ 4.0 s |
| Bulk Mailer | 20 (5 × 4 full volley) | 5 | 1.2 s | **4.8 s** | ≥ 4.0 s |
| Boomerang Parcel | 20 (once per throw) | 5 | 1.5 s | **6.0 s** | ≥ 4.0 s |
| Slingshot | 12 | 9 | 0.8 s | **6.4 s** | ≥ 4.0 s |
| Hammer / Mail Bat | 25 | 4 | 0.7 s | **2.1 s** | Existing weapon (predates rule; known limit, unchanged) |

- **FFA perk damage-rate clamp (`WeaponRules.FfaMinKoSeconds = 4.0f`, ML-52 part 2)**: although normal FFA matches disable enemy perk drops, perks can still be granted via playtest tools, lobby mutators, or tests. To guarantee that no weapon/perk combination in FFA can ever beat the Package Cannon's **4.0 s** KO floor, `SimWorld.Weapons.cs` and `SimWorld.Slingshot.cs` route every FFA rival hit through `WeaponRules.ClampFfaPerHitDamage(rawPerHit, cooldownTicks, pellets, playerHp, minKoSeconds)`. Given the post-perk integer `cooldownTicks` (floored at 1 tick) and `pellets`, the sim computes `intervals = ceil(minKoTicks / cooldownTicks)` (exact integer ceiling division over `120` ticks = `4.0 s`) and caps per-hit FFA damage to `(playerHp - FfaKoDamageHeadroom) / intervals / pellets` (`FfaKoDamageHeadroom = 0.1f`). At 0 perks every content weapon's base FFA damage is strictly below this ceiling and untouched; at up to 100 stacks of every fire-rate, melee-damage, and spread-pellet perk together, both discrete KO time `(ceil(100 / attackDmg) - 1) × cooldown` and continuous `100 / (attackDmg / cooldown)` stay **≥ 4.0 s**. Non-FFA co-op weapon damage is completely unaffected. Legacy Hammer / Mail Bat (`2.1 s` base KO, known limit) is capped at `≤ hammerDamage` (25) in FFA so melee perks never speed it up past its base FFA damage.
- **No self-damage**: a carrier's own cannon blast, hammer swing, slingshot shot, or shop weapon (including a returning Boomerang Parcel) never damages themselves (`ReferenceEquals(attacker, p)` is ignored).
- **Spawn protection**: a protected player (`Protected(p)`) takes no weapon damage and does not trigger enemy cannon shell detonation. Dealing damage to another player with any weapon immediately ends the attacker's own active spawn protection (`EndProtection(attacker)`).

### 8.2 Ammo pickups

- **Starting ammo**: every present player receives `ffaStartAmmo` (**2** Small Packages) placed into hotbar/inventory/backpack at match start (`Delivery`) and on every FFA respawn during `Delivery`.
- **World pickups**: `ffaPickupCount` (**12**) deterministic, spread-out Small Package pickup slots are precomputed on reachable walkable land (`RngStream(seed, "ffa")`), kept clear of FFA spawn points (`lootPickupRange + 1.5 m`).
- **Collection and respawn**: walking over an active pickup collects up to `ffaPickupAmmo` (**3**) Small Packages (`LootBundle.AmmoPickupKind`, no despawn while sitting on the ground). Once a slot is emptied, it respawns after `ffaPickupRespawnSeconds` (**15 s**).

### 8.3 Knockout and respawn

- **No death bag**: knocking out a carrier clears all carried mail/ammo (`ClearFfaCarriedAmmo`) and drops no death bag (disconnected/away cleanup also drops no bag in FFA).
- **Fast respawn away from others**: knocked-out carriers respawn after `ffaRespawnSeconds` (**3 s**) at the precomputed FFA spawn point (out of 16 spread-out land points, avoiding construct-blocked tiles when possible) that maximises minimum distance to all other living, non-away players (`PickFfaSpawn`).
- **Spawn protection**: respawned carriers stand up with 100 HP, `ffaStartAmmo` (2 Small Packages), and `ffaProtectionSeconds` (**2 s**) of fixed spawn protection with **no Post Office yard carry-over** (`ProtectedInYard = false`).

### 8.4 Trade kills and kill credit

`ResolveFfaKiller(victim, attacker)` attributes every FFA knockout during `Delivery`:

- **Direct attacker (trade kill)**: an explicit `attacker` passed with the lethal blow — such as a cannon shell already in flight — still credits its owner even if the owner died or respawned before impact, as long as the same player instance is still in the match and not `Away`.
- **Disconnected or away owner**: if the owner disconnected or went `Away` before the shell lands, no kill is credited (`ForgetInCombat` clears in-flight `Shot.Owner` and `Player.LastAttacker`, and `ResolveFfaKiller` rejects `Away` or absent players).
- **Fallback credit**: when a lethal blow carries no direct attacker (`attacker == null`), fallback credit via `Player.LastAttacker` requires a **living**, present, non-away player other than the victim.
- **No self/environmental credit**: suicides and unattributed environmental deaths emit `KillerPlayer = EntityId.None` and increment nobody's score.

See chapter 01 §10 for match flow, balance keys, sudden death, protocol (`m5.10`/`m5.11`), and the two-client `--ffa-shot` / `--ffa-guest` driver command line.
