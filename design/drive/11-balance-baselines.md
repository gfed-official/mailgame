# 11 — Balance Baselines

Every number here is a starting point for tuning, stored in content/balance.json or the relevant def file (chapter 08). This chapter collects them in one place, explains the reasoning, and defines the throughput models that tools/BalanceSim uses to check that the quota curve is winnable and that automation becomes necessary.

## 1. Run timing

| Key | Value | Rationale |  
| :-: | :-: | :-: |  
| prepSeconds | [60, 90, 90, 90, 90] (shift N > 5 uses last entry: 90 s) | Shift 1 is short: Land kit starts with 8 Planks + 8 Iron Ingots for a quick starter belt line; 90 s from shift 2 onward |  
| deliverySeconds | [240, 270, 270, 270, 300] (shift N > 5 caps at 300 s) | Shift 5+ reaches full 5-minute shifts so late factories run at steady cadence |  
| raidWindowSeconds | 90 | Overlaps the end of Delivery (shifts 2+) |  
| paydaySeconds | 20 | Long enough to read the summary, buy, and grab late-raid perk drops |  
| mailWarnSeconds | 60 | Mail deadline timer turns amber when estimated time to shift rollover is ≤ 60 s (radial pie full window = current shift's `deliverySeconds`) |  
| Nominal run | Endless (shifts 1–5: ~25–29 min; ~5.5–7 min per shift beyond 5) | Strong solo runs reach shifts 13–16; strong 4-player runs reach shifts 16–24 (Draft removed) |

## 2. Player-count scaling

```  
playerScale(n) = n ^ 0.65  
```

| n | playerScale | Per-player share |  
| :-: | :-: | :-: |  
| 1 | 1.00 | 1.00 |  
| 2 | 1.57 | 0.78 |  
| 3 | 2.04 | 0.68 |  
| 4 | 2.46 | 0.62 |  
| 6 | 3.20 | 0.53 |  
| 8 | 3.86 | 0.48 |

A power law is used rather than a decaying exponential because it stays monotonic (an 8-player quota is always higher than a 6-player quota). Per-player workload falls to about half at 8 players, which is intentional: large groups spend proportionally more time building and coordinating, and the map (a single island) cannot physically absorb 8× the foot traffic.

Wave scaling uses a steeper linear curve (1 + 0.35 × (n − 1), 8 players → 3.45×) because combat parallelises better than delivery: 8 players with axes clear enemies much faster than 1.

## 3. Quota and spawn

Shifts 1–5 use the authored `baseQuota` table `[480, 860, 1190, 1700, 2360]`. It is the slower curve of Evan 2026-12-09 (`[600, 1100, 1570, 2240, 3200]`: shifts 1–2 unchanged, shift 5 −20% vs the earlier 4000 ¢ baseline), lowered again the same day when parcels were cut to about a third of their value (small 10, medium 23, large 53, cargo 200). Each shift's quota is scaled by the drop in gold per piece of that shift's spawned mix (0.79 on shift 1, 0.78 on shift 2, 0.76 on shifts 3–4, 0.74 from shift 5), so meeting the quota still takes about as many pieces of mail as before (within ±1.5%; §3.1). From shift 6 onward, `baseQuota` grows geometrically by `+16%/shift` (`baseQuotaGrowthPermille = 1160`, integer half-up rounding, capped at `100,000,000`):

```  
baseQuota(N) = round(baseQuota(N - 1) × 1160 / 1000)   // for N > 5
quota(N, p)  = round(baseQuota(N) × playerScale(p))    // exact integer millionths table for p = 1..10
```

Because Delivery caps at 300 s from shift 5 while mail value grows linearly (`+10%/shift`), compounding `+16%/shift` makes required physical throughput grow ~1.08–1.12× per shift until the quota overtakes even a fully automated island.

| Shift | baseQuota / 1p (¢) | Solo spawn (×1.6) | 2p quota | 4p quota | 8p quota | Delivery (s) | Wave baseBudget |  
| :-: | :-: | :-: | :-: | :-: | :-: | :-: | :-: |  
| 1 | 480 | 768 | 753 | 1182 | 1855 | 240 | 0 |  
| 2 | 860 | 1376 | 1349 | 2118 | 3323 | 270 | 120 |  
| 3 | 1190 | 1904 | 1867 | 2930 | 4598 | 270 | 150 |  
| 4 | 1700 | 2720 | 2668 | 4186 | 6568 | 270 | 250 |  
| 5 | 2360 | 3776 | 3703 | 5811 | 9118 | 300 | 360 |  
| 6 | 2738 | 4381 | 4296 | 6742 | 10579 | 300 | 414 |  
| 7 | 3176 | 5082 | 4984 | 7820 | 12271 | 300 | 476 |  
| 8 | 3684 | 5894 | 5781 | 9071 | 14234 | 300 | 547 |  
| 9 | 4273 | 6837 | 6705 | 10521 | 16510 | 300 | 629 |  
| 10 | 4957 | 7931 | 7778 | 12206 | 19153 | 300 | 723 |  
| 11 | 5750 | 9200 | 9023 | 14158 | 22217 | 300 | 831 |  
| 12 | 6670 | 10672 | 10466 | 16423 | 25771 | 300 | 956 |  
| 13 | 7737 | 12379 | 12141 | 19051 | 29894 | 300 | 1099 |  
| 14 | 8975 | 14360 | 14083 | 22099 | 34677 | 300 | 1264 |  
| 15 | 10411 | 16658 | 16337 | 25635 | 40225 | 300 | 1454 |  
| 16 | 12077 | 19323 | 18951 | 29737 | 46662 | 300 | 1672 |  
| 17 | 14009 | 22414 | 21982 | 34494 | 54127 | 300 | 1923 |  
| 18 | 16250 | 26000 | 25499 | 40012 | 62786 | 300 | 2211 |  
| 19 | 18850 | 30160 | 29579 | 46414 | 72832 | 300 | 2543 |  
| 20 | 21866 | 34986 | 34311 | 53840 | 84485 | 300 | 2924 |

spawnOverhead 1.6 means a team must deliver \~63% of spawned value, correctly and on time, to meet quota. Typical waste sources: undelivered backlog, late mail (50%), misdelivery (−50% and item lost).

### 3.1 Item counts implied (solo)

Using the mail mix (chapter 03) and base values with district/shift multipliers averaged:

| Shift | Approx. items spawned | Of which letters/postcards | Packages | Cargo |  
| :-: | :-: | :-: | :-: | :-: |  
| 1 | \~85 | \~58 | \~26 | 0 |  
| 2 | \~140 | \~94 | \~47 | 0 |  
| 3 | \~155 | \~99 | \~56 | 0–1 |  
| 4 | \~185 | \~118 | \~66 | 1 |  
| 5 | \~220 | \~135 | \~85 | 2 |

Letters stack per address (\~7 per house on shift 1), so the number of stacks to move is much lower than the item count.

## 4. Throughput models (BalanceSim)

BalanceSim simulates a shift with abstract "delivery agents" against the spawn schedule. Each agent model is a rate of value delivered per minute under stated conditions.

| Agent | Value/min (shift 1 mix) | Value/min (shift 3 mix) | Conditions |  
| :-: | :-: | :-: | :-: |  
| Hand, district 1 | 220 | 180 | 60 s circuits over 10 houses; letters stacked; \~30% of time sorting at the Intake |  
| Hand, districts 1–3 | — | 110 | 150 s circuits, 28 houses, weight penalties from packages |  
| Bike, districts 1–3 | — | 200 | Circuit 90 s; grid 2x8 extra |  
| Truck, presorted, 1 driver | — | 520 | Chapter 04 reference of 25 items/min mixed value |  
| NPC truck, one route | — | 250 | 60% speed, waits at stops |  
| Belt line + sorter to 8 mailboxes | — | 900 (cap: spawn rate) | Limited by what the Intake receives |  
| Motorboat to second town | — | 380 | Large Island only |

### 4.1 Viability checks

| Case | Expected result |  
| :-: | :-: |  
| Solo, hand only, shift 1 | 220 × 4 min ≈ 880 ≥ 480 → pass with margin |  
| Solo, hand only, shift 2 | 180 × 4.5 ≈ 810 \< 860 → fail; bike (Land kit or 120 ¢) alone gives 200 × 4.5 = 900, still short; hand + bike + one belt from Intake to the nearest 2 houses (8 tiles funded free by the Land kit, with a second 8-tile line available via the 250 ¢ `starter_belt_pack`) ≈ 1150 → marginal pass. This is the intended "you must start building" moment |  
| Solo, shift 3 | Requires sorter or truck; truck alone ≈ 520 × 4.5 = 2340 ≥ 1190 → pass |  
| Solo, shift 5 (checkpoint) | 2360 over 5 min = 472/min: truck + belt line + NPC driver ≈ 1600/min capacity → pass if the factory survives raids (mid-run checkpoint; run continues into shift 6+) |  
| 4 players, hand only, shift 1 | 4 × 220 × 4 = 3520 ≥ 1182 → easy (by design; groups should be able to skip early automation and invest in it during shift 1–2) |  
| 8 players, shift 5 (checkpoint) | Quota 9118 over 5 min = 1824/min; requires ≥ 2 belt lines + trucks; feasible with \~4 players building and 4 driving |  
| Solo, shifts 13–16 (endless ceiling) | Quota 7737–12077 over 5 min = 1547–2415/min (~954–1310/min in shift-1-equivalent value): overtakes a single-player factory with one sorted belt line, truck, and NPC driver |  
| 4 players, shifts 16–24 (endless ceiling) | Quota 29737–97487 over 5 min = 5947–19497/min (~3225–8010/min shift-1-equivalent): overtakes a mature 4-player factory (multiple Mk2 belt lines, sorters, depots, trucks, NPC drivers, boat/port, perks) |

BalanceSim runs these as regression tests: a content change that makes "solo, shift 1 hand only" fail or "8 players, shift 5 full factory" fail by more than 20% breaks CI.

## 5. Economy

| Key | Value |  
| :-: | :-: |  
| misdeliveryPenaltyRatio | 0.5 |  
| lateValueRatio | 0.5 |  
| deadLetterShifts | 2 |  
| walletFloor | −500 |  
| zeroMisdeliveryBonus | +10% shift earnings |  
| salvageRatioPrep / salvageRatioDelivery | 1.0 / 0.5 |  
| ruinRebuildRatio | 0.5 |  
| sellPriceRatio | 0.25 of buy price |  
| npcHireCost | 150 per shift |

Blueprint prices (300–700 ¢) are sized so that a solo player can afford bp_sorting (400) plus a bike (120) from shift 1 surplus (\~880 − 480 = 400 surplus + wallet carry, in the old parcel values; with parcels at a third the hand-only income and the quota both fall by about a fifth, so the surplus in gold is smaller) by early shift 2 only if they over-deliver; a 4-player team can afford two blueprints after shift 1. Groups therefore reach automation one shift earlier than solo, which is compensated by the higher quota.

## 6. Mail values and multipliers

| Key | Value |  
| :-: | :-: |  
| Postcard / Letter / Small / Medium / Large / Cargo base value | 4 / 8 / 10 / 23 / 53 / 200 (parcels about a third of the earlier 30 / 70 / 160 / 600, Evan 2026-12-09) |  
| distanceMultiplierPerDistrict | +0.25 per district beyond the first |  
| shiftMultiplierPerShift | +0.10 per shift beyond the first |  
| streetStreakRatio | 0.30 |  
| batchIntervalSeconds / jitter | 15 / ±3 |  
| Cursed value mult | 1.5 |  
| Priority (perk) value mult / time limit | 3.0 / 60 s |  
| Lost Parcel value mult | 3.0 |

## 7. Complaint meter

| Key | Value |  
| :-: | :-: |  
| Range | 0–100 |  
| Decay | 0.1 per second during Delivery (1 per 10 s) |  
| Misdelivery increments | Postcard 3, Letter 5, Small 8, Medium 12, Large 16, Cargo 20 |  
| Backlog increment | +1 per 15 s while Intake is full |  
| Late delivery | +2 |  
| Inspector threshold | 75 (50 with Postal Audit stamp) |  
| Raid multiplier | 1 + complaint/100 |

## 8. Player

| Key | Value |  
| :-: | :-: |  
| HP / regen delay / regen | 100 / 5 s / 2 HP/s |  
| Walk / sprint | 5.0 / 7.5 m/s |  
| Jump height | 1.2 m |  
| Weight points: light / medium / heavy | 1 / 3 / 8 |  
| Weight speed multiplier | clamp(1 − 0.01 × points, 0.6, 1.0) |  
| Interact range | 2.5 m |  
| Mailbox hold | 0.4 s |  
| Respawn | 10 s |  
| Death bag despawn | 30 s (mail returns to Intake) |  
| World item despawn | 300 s |

## 9. Automation

| Key | Value |  
| :-: | :-: |  
| Belt Mk1 / Mk2 / Mk3 speed | 2 / 4 / 6 m/s |  
| Belt item spacing | 0.5 m per lane |  
| Pipe speed / spacing | 5 m/s / 1 m |  
| Sorter Mk1 throughput | 2 items/s |  
| Inserter rate | 1.25 items/s |  
| Destination insert rate | 2 items/s |  
| Operated belt multiplier | 1.5× |  
| Operated turret fire rate | 2× |  
| NPC speed ratio | 0.6 |  
| Pump output | 1 Oil Can per 45 s |

Constructs always run at full rated speed. There are no wattage, brownout, or generator fuel numbers.

### 9.1 First automation line & reference factory (shift 1–3 targets)

**First belt line & starting resources (Evan 2026-12-06, design choice 215):**
With wallet 0 and `belt_mk1` remaining at the min-1 floor (`1 Plank + 1 Iron Ingot` per tile — the 3-tiles-per-recipe idea was not adopted), previously the first belt tiles required buying `plank_x20` (140 ¢) + `iron_ingot_x10` (350 ¢) = **490 ¢** (82% of the 600 ¢ solo shift-1 quota; 336 ¢ unit-equivalent for 8 Planks + 8 Iron Ingots). Two targeted additions fix that early-game wall without changing `belt_mk1`/`belt_mk2`/pipe recipes or individual bundle prices:

- **Land kit team stash:** starts with **8 Planks + 8 Iron Ingots** alongside the existing 10 Logs (in the PO chest, once per run), letting a brand-new solo run place an 8-tile `belt_mk1` line in Prep 1 with wallet 0 and no shop visit.
- **Starter Belt Pack (`starter_belt_pack`):** shift-1 fixed material special in the shop at **250 ¢** (200 ¢ when rolled on 20% special; repeatable, not `oncePerRun`), granting **8 Planks + 8 Iron Ingots** (enough for 8 `belt_mk1` tiles — 26% cheaper than the 336 ¢ bundle unit rate and 49% cheaper than the 490 ¢ two-bundle outlay).

**Reference factory (shift 3 target)** after the ~33% build cost reduction (Evan 2026-12-05, respecting the 1-per-listed-resource floor on `belt_mk1` = 1 Plank, 1 Iron Ingot):

- **40 belt tiles, 1 Address Sorter, 4 Inserters:** exact recipe total is **44 Plank, 4 Stone, 47 Iron Ingot** (down from 44 Plank, 6 Stone, 52 Iron Ingot; the original doc estimate of "~20 Plank, 12 Stone, 40 Iron" predated the final `belt_mk1` recipe). Because 1-tile belts are already at the 1-unit floor per resource, savings concentrate on machines and infrastructure.
- **Starter automation cluster (16 belt tiles, 2 Belt Ramps, 2 Splitters, 1 Address Sorter, 4 Inserters, 1 Depot, 1 Vehicle Depot):** **36 Plank, 14 Stone, 33 Iron Ingot** (down from 40 Plank, 22 Stone, 44 Iron Ingot — 24% fewer materials, ~33% cheaper across every multi-unit construct: Sorter 3I/4S, Depot 5S/3I, Vehicle Depot 8P/5S/3I, Turret 4I/1S, Walls 2L or 3S).

Resource placement guarantees enough raw harvestables on a Small Island (resourceMultiplier 3.0) to fund this via shop conversion; `starter_belt_pack` (250 ¢ for 8+8), `iron_ingot_x10` (350 ¢), and `plank_x20` (140 ¢) provide the money-for-time shop paths. No generators, poles, or power math.

## 10. Combat

| Enemy | HP | Dmg | Rate (s) | Speed | Cost |  
| :-: | :-: | :-: | :-: | :-: | :-: |  
| Barbarian | 60 | 10 | 1.0 | 4.5 | 10 |  
| Archer | 40 | 8 | 1.5 | 4.0 | 15 |  
| Giant | 400 | 40 | 2.0 | 3.0 | 60 |  
| Wall Breaker | 30 | 150 (walls/belts) / 20 | — | 6.0 | 12 |  
| Hog Rider | 120 | 20 | 1.0 | 7.0 | 25 |  
| Balloon | 90 | 30 AoE r2 | 3.0 | 2.5 | 30 |  
| Tank | 900 | 60 | 3.0 | 2.0 | 150 |

| Key | Value |  
| :-: | :-: |  
| baseBudget | [0, 120, 150, 250, 360] (shift N > 5: ×1.15/shift, cap 10000) |  
| maxAlive | 48 simultaneous enemies |  
| waveScalePerExtraPlayer | 0.35 |  
| soloMult (≤ 2 players) | 0.8 |  
| Pulses / interval / finale mult | 6 / 15 s / 1.5 |  
| megaChanceBase / per shift / max | 0.05 / +0.02 / 0.50 (×2 with Megamail) |  
| Enemy health growth | none to shift 10, then ×1.15 per shift compounding |  
| Exit bosses | shifts 10, 15, 20, …: 6,000 HP, then 8,000 HP (chapter 05 §3.5) |  
| guaranteedMegaFromShift | 5 (pulse 6 always includes ≥ 1 Mega from shift 5 onward) |  
| Mega HP / dmg / scale / speed | ×2.5 / ×1.5 / ×1.4 / ×0.9 |  
| Warning | 15 s (+20 s with Early Warning, +15 s per Alarm Post in range, max 45 s) |  
| Perk drop despawn | 300 s (persists through Payday, cleared at next Prep) |  
| Perk pity / wave guarantee | Pulse 1 marks top `N = present players × perkFirstRaidWaveGuaranteedPerPlayer` (1/player) highest-cost enemies (remainder carries to later pulses of that raid); dry-kill pity off (step 0) |  
| Mega perk drop bonus | +15% chance, [+0, +15, +25] rarity weights; Rare +5/shift beyond shift 1 |  
| Expected perks per shift (1 player) | Shift 1: 0 (no raid); Shift 2: ~1.5–2; Shift 3: ~2–2.5; Shifts 4–5: ~2.5–4.5 |  
| Expected perks per shift (4 players) | Shift 1: 0 (no raid); Shift 2: ~5.5–6; Shift 3: ~6–7; Shifts 4–5: ~7.5–10 |

### 10.1 Sanity checks

- Solo shift 2: budget 96 → \~6 Barbarians + 2 Archers over 6 pulses. An axe (25 DPS) kills a Barbarian in 2.4 s. A single Wooden Wall (300 HP) holds 3 Barbarians for 10 s. Expected outcome: a solo player loses 0–2 belt tiles if undefended and nothing if they built 6 walls (now 12 Logs instead of 18).  
- 4 players shift 4: budget 250 × 2.05 = 513 → e.g. 1 Tank, 1–2 Giants, 2–3 Hog Riders, 1–2 Balloons, mixed Barbarians/Archers. Requires at least one Turret or two players on defense.  
- 8 players shift 5+ finale pulse: at shift 5, ~311 budget in pulse 6 (scaling up by +15%/shift, e.g. ~626 at shift 10, ~1258 at shift 15, bounded by Tank cap 3 and `maxAlive = 48`) with ≥ 1 guaranteed Mega every shift from shift 5 onward.

Construct HP (chapter 05 §5) is set so that a Giant (20 DPS) destroys a belt tile in 4 s, a Depot in 40 s, and the PO in 150 s of uninterrupted attack; the PO cannot fall to a single shift-3 wave if any player responds.

## 11. Meta-progression

| Key | Value |  
| :-: | :-: |  
| XP per completed shift (shifts 1–5 / shift 6+) | 100 (`xpPerShift`, first `xpFullShifts = 5`) / 50 (`xpLateShift`) |  
| Milestone XP bonus | +50 (`xpMilestoneBonus`) per `xpMilestoneEvery = 5` completed shifts (replaces legacy Victory bonus) |  
| Delivery XP | 5 × max(1, floor(teamDeliveries ÷ players)), capped at `xpDeliveryCap = 2000` (400 deliveries/player) |  
| Base XP cap | `xpMaxBase = 4000` (before stamp bonus) |  
| Exit XP | 1000 / 2500 / 5000 (2, 5, 10 ranks) for leaving by the 1st / 2nd / 3rd+ exit, on top of the base cap and before the stamp bonus |  
| Stamp XP bonus | +10% per active stamp |  
| rankXpPerRank | 500 |  
| Rank 4 Lucky Drops | ×1.25 base enemy perk drop chance (replaces former second Draft reroll) |  
| Personal perk cap | 5 (strict; capped player leaves personal drops for teammates) |

Worked examples (0 stamps):
- Shift 1 fail (1 delivery): `0 + 0 + 5 = 5 XP`.
- Shift 5 checkpoint (5 completed shifts, ~400 deliveries/player): `500 + 50 + 2000 = 2550 XP` ≈ 5 ranks — identical to the old 5-shift Victory payout, so Sea kit (Rank 2) and Large Island (Rank 3) keep their exact unlock pacing.
- Shift 15 deep endless run (15 completed shifts, ~2000 deliveries/player): `500 + 500 + 150 + 2000 = 3150 XP` (~6.3 ranks); even extreme endless runs cap at 4000 base XP (8 ranks) so one long run cannot collapse the entire Postal Rank ladder.
- Exit XP: a typical run to shift 10 earns `500 + 250 + 100 + 2000 = 2850 XP`, so the first exit adds about a third. Staying for the next exit earns 300 XP more in shifts whatever happens. With the measured odds of beating the second boss (about 30% solo, 50% with 4 players), 2500 makes staying a coin-toss solo (`300 + 0.3 × 2500 ≈ 1050` against 1000) and a good bet for a team (`≈ 1550`). The third exit is a gamble for all but strong builds.

## 12. Tuning process

1. Every value above is loaded from data; the debug overlay exposes a live editor for balance.json in dev builds.  
2. tools/BalanceSim runs the viability checks in §4 on every content change (CI).  
3. Telemetry (opt-in, local file in v1): per run, per shift: earned, quota, deliveries by kind, misdeliveries, constructs built/lost, deaths, perks picked, time in each phase. Used to re-derive the throughput models from real play.  
4. Target outcomes after tuning (no stamps, Rank 5 player): median solo run reaches shifts 6–8 (strong solo automation reaches shifts 13–16); median 4-player run reaches shifts 10–13 (strong 4-player factories reach shifts 16–24); ≤ 10% of runs end at shift 1.  
