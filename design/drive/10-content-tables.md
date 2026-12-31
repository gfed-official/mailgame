# 10 — Content Tables

Initial content for Arcade v1. All numbers are baselines (chapter 11 for the balance rationale). Ids match the schema conventions in chapter 08.

## 1. Items

### 1.1 Materials

| id | Name | Grid | Stack | Source | Shop buy / sell (¢) |  
| :-: | :-: | :-: | :-: | :-: | :-: |  
| log | Log | 1x2 | 10 | Trees (axe) | 12 / 3 |  
| fiber | Fiber | 1x1 | 20 | Bushes (hand) | 4 / 1 |  
| rope | Rope | 1x1 | 10 | Shop | 15 / 3 |  
| plank | Plank | 1x1 | 20 | Shop (also Land kit, Starter Belt Pack) | 8 / 2 |  
| stone | Stone | 1x1 | 20 | Boulders (pickaxe) | 8 / 2 |  
| sand | Sand | 1x1 | 20 | Beach piles (shovel) | 6 / 1 |  
| iron_ore | Iron Ore | 1x1 | 20 | Ore veins (pickaxe) | — / 4 |  
| iron_ingot | Iron Ingot | 1x1 | 20 | Shop (also Land kit, Starter Belt Pack, mega/tank drops) | 40 / 10 |  
| glass | Glass | 1x1 | 20 | Shop | 30 / 7 |  
| oil_can | Oil Can | 1x2 | 5 | Pump output or shop | 60 / 15 |  
| berries | Berries | 1x1 | 10 | Bushes | — / 1 |

There is no crafting or forge. Refined materials (rope, plank, iron_ingot, glass) are bought from the shop; raw materials come from harvesting and enemy drops.

### 1.2 Tools and weapons

| id | Name | Grid | Function | Acquire |  
| :-: | :-: | :-: | :-: | :-: |  
| axe | Axe | 1x2 | Harvest wood; melee 15 | Land/Sea kit or shop 80 |  
| pickaxe | Pickaxe | 1x2 | Harvest stone/ore; melee 12, 2× vs Tank | Pipes kit or shop 100 |  
| shovel | Shovel | 1x2 | Harvest sand | Shop 90 |  
| repair_hammer | Repair Hammer | 1x2 | Repair 50 HP/s | Shop 100 |  
| mail_bat | Mail Bat | 1x2 | Melee 25, knockback | Shop 150 |  
| slingshot | Slingshot | 1x2 | Ranged 12, Stone ammo (5/Stone) | Shop 200 |  
| letter_opener | Letter Opener | 1x1 | Melee stab 10 / 0.3 s, 1.8 m, 40° arc (ground only) | Shop 120 |  
| stamp_shooter | Stamp Shooter | 1x1 | Hitscan 6 / 0.2 s, 20 m, Stone ammo (10/Stone) | Shop 300 |  
| bulk_mailer | Bulk Mailer | 1x2 | 5-pellet spread 6×5 / 1.2 s, 12 m, 20°, Stone ammo (2 volleys/Stone) | Shop 450 |  
| boomerang_parcel | Boomerang Parcel | 1x1 | Piercing returning throw 20 / 1.5 s, 18 m, no ammo | Shop 400 |  
| package_cannon | Package Cannon | 2x2 | Ranged AoE 40, fires Small Packages | Shop 600 + bp_cannon |  
| bandage | Bandage | 1x1 (stack 5) | Heal 50 instant | Shop 30 |  
| backpack | Backpack | 2x2 (equipped, not in grid) | +2x8 rows | All kits; shop 150 |

Tools are never crafted. Kits and the shop are the only acquisition paths.

### 1.3 Vehicles

| id | Name | Cargo grid | Seats | Speed road / off / water | Fuel | HP | Acquire |  
| :-: | :-: | :-: | :-: | :-: | :-: | :-: | :-: |  
| bike | Bike | 2x8 | 1 | 8 / 5 / — | none | 150 | Land kit (team) or shop 120 |  
| mail_truck | Mail Truck | 10x8 | 2 | 14 / 7 / — | 1 Oil Can / 5 min | 600 | Shop 900 + bp_truck (shift 2+) |  
| rowboat | Rowboat | 2x8 | 1 | — / — / 3 | none | 120 | Sea kit blueprint + build placement (5 Log, 1 Rope), or shop 200 |  
| motorboat | Motor Boat | 10x8 | 2 | — / — / 9 | 1 Oil Can / 5 min | 500 | Shop 700 + bp_motorboat (shift 3+) |

## 2. Buildings

Cost is the build recipe (materials consumed on placement, reduced by ~33% per Evan's 2026-12-05 decision, never below 1 of any listed resource while preserving tier ordering); BP is the required blueprint (shop). HP as in chapters 04–05. Constructs always run at full rated speed (no power column).

### 2.1 Transport

| id | Name | Footprint | HP | Cost | BP |  
| :-: | :-: | :-: | :-: | :-: | :-: |  
| belt_mk1 | Conveyor Belt | 1 | 80 | 1 Plank, 1 Iron Ingot per tile | — |  
| belt_mk1_ramp | Belt Ramp | 2 | 120 | 3 Plank, 1 Iron Ingot | — |  
| belt_mk1_elevated | Elevated Belt | 1 | 80 | 2 Plank, 1 Iron Ingot | — |  
| belt_mk2 | Fast Belt | 1 | 100 | 1 Plank, 2 Iron Ingot | bp_fast_belts |  
| splitter | Splitter | 1 | 150 | 1 Iron Ingot, 1 Plank | — |  
| merger | Merger | 1 | 150 | 1 Iron Ingot, 1 Plank | — |  
| pipe | Pneumatic Pipe | 1 | 100 | 1 Iron Ingot, 1 Glass | bp_pipes |  
| pipe_junction | Pipe Junction | 1 | 120 | 1 Iron Ingot, 1 Glass | bp_pipes |  
| pipe_inlet | Pipe Inlet | 1 | 150 | 2 Iron Ingot, 1 Glass | bp_pipes |  
| pipe_outlet | Pipe Outlet | 1 | 120 | 1 Iron Ingot | bp_pipes |  
| pipe_underground | Underground Pipe | 1 (+span) | 200 | 1 Iron Ingot, 2 Glass | bp_pipes |

### 2.2 Sorting and storage

| id | Name | Footprint | HP | Cost | BP |  
| :-: | :-: | :-: | :-: | :-: | :-: |  
| address_sorter_mk1 | Address Sorter | 2x2 | 500 | 3 Iron Ingot, 4 Stone | bp_sorting |  
| inserter | Inserter | 1 | 120 | 1 Iron Ingot, 1 Plank | — |  
| inserter_long | Long Inserter | 1 | 120 | 2 Iron Ingot, 1 Plank | bp_sorting |  
| chest | Chest | 1 | 200 | 3 Log | — |  
| depot | Depot | 2x2 | 800 | 5 Stone, 3 Iron Ingot | — |

### 2.3 Resource extractors

| id | Name | Footprint | HP | Cost | BP | Notes |  
| :-: | :-: | :-: | :-: | :-: | :-: | :-: |  
| pump | Oil Pump | 1 | 400 | 4 Iron Ingot, 1 Glass | bp_oil | 1 Oil Can / 45 s; no power draw; place on oil seep |

Oil Pumps produce vehicle fuel only. There are no generators, poles, or cables.

### 2.4 Vehicles infrastructure

| id | Name | Footprint | HP | Cost | BP |  
| :-: | :-: | :-: | :-: | :-: | :-: |  
| vehicle_depot | Vehicle Depot | 3x3 | 1000 | 8 Plank, 5 Stone, 3 Iron Ingot | bp_truck |  
| pier | Pier | 1x3 shallow | 300 | 4 Log | — |  
| small_port | Small Port | 3x4 (2 deep) | 1200 | 11 Plank, 7 Stone, 4 Iron Ingot | bp_motorboat |  
| rowboat_build | Rowboat (place) | free | 120 | 5 Log, 1 Rope | Sea kit bp_rowboat |

### 2.5 Defense

| id | Name | Footprint | HP | Cost | BP |  
| :-: | :-: | :-: | :-: | :-: | :-: |  
| wall_wood | Wooden Wall | 1 | 300 | 2 Log | — |  
| wall_stone | Stone Wall | 1 | 800 | 3 Stone | bp_defense |  
| gate | Gate | 1 | 500 | 3 Log, 1 Iron Ingot | — |  
| spike_strip | Spike Strip | 1 | 150 | 1 Iron Ingot | bp_defense |  
| turret | Turret | 1 | 400 | 4 Iron Ingot, 1 Stone | bp_turret |  
| alarm_post | Alarm Post | 1 | 100 | 1 Log, 1 Iron Ingot | — |

### 2.6 Pre-built at the PO

| Name | Notes |  
| :-: | :-: |  
| PO building | 6x6, 3000 HP, regen 5 HP/s during Prep |  
| Intake | 16x20 container, outfeed face on the east side |  
| Depot (PO) | 16x20 team storage |  
| Shop counter | Opens the shop during Prep and Payday |  
| Spawn pad | Respawn point |

There is no Forge.

## 3. Shop catalog

| id | Name | Kind | Price | From shift | Once | Notes |  
| :-: | :-: | :-: | :-: | :-: | :-: | :-: |  
| bp_sorting | Blueprint: Sorting | blueprint | 400 | 1 | yes | Sorter, long inserter |  
| bp_fast_belts | Blueprint: Fast Belts | blueprint | 500 | 3 | yes | Belt Mk2 |  
| bp_truck | Blueprint: Motor Pool | blueprint | 500 | 2 | yes | Mail truck, vehicle depot |  
| bp_motorboat | Blueprint: Harbour | blueprint | 500 | 3 | yes | Motor boat, small port |  
| bp_pipes | Blueprint: Pneumatics | blueprint | 700 | 3 | yes | Pipes (free with Pipes kit) |  
| bp_oil | Blueprint: Oil | blueprint | 600 | 3 | yes | Oil pump |  
| bp_defense | Blueprint: Fortify | blueprint | 300 | 2 | yes | Stone wall, spikes |  
| bp_turret | Blueprint: Turret | blueprint | 600 | 3 | yes | Turret |  
| bp_watch | Blueprint: Apple Watch | blueprint | 350 | 1 | yes | Team-owned corner minimap HUD widget (streets, houses, mail waiting, belts, local arrow, crew dots) |  
| bp_cannon | Blueprint: Package Cannon | blueprint | 400 | 4 | yes |  |  
| bp_rowboat | Blueprint: Rowboat | blueprint | — | — | kit | Granted by Sea kit; enables build placement |  
| bike | Bike | vehicle | 120 | 1 | no |  |  
| mail_truck | Mail Truck | vehicle | 900 | 2 | no | Requires bp_truck |  
| motorboat | Motor Boat | vehicle | 700 | 3 | no | Requires bp_motorboat |  
| rowboat | Rowboat | vehicle | 200 | 2 | no | Alternative to building from Sea kit |  
| backpack | Backpack | item | 150 | 1 | no | For late joiners |  
| axe | Axe | item | 80 | 1 | no |  |  
| pickaxe | Pickaxe | item | 100 | 1 | no |  |  
| shovel | Shovel | item | 90 | 1 | no |  |  
| repair_hammer | Repair Hammer | item | 100 | 2 | no |  |  
| mail_bat | Mail Bat | item | 150 | 2 | no |  |  
| slingshot | Slingshot | item | 200 | 2 | no |  |  
| letter_opener | Letter Opener | item | 120 | 1 | no | Tags `["tool", "weapon"]`; fast 1.8 m melee stab |  
| stamp_shooter | Stamp Shooter | item | 300 | 2 | no | Tags `["tool", "weapon"]`; rapid 20 m hitscan (10 shots/Stone) |  
| bulk_mailer | Bulk Mailer | item | 450 | 2 | no | Tags `["tool", "weapon"]`; 5-pellet 12 m spread (2 volleys/Stone) |  
| boomerang_parcel | Boomerang Parcel | item | 400 | 2 | no | Tags `["tool", "weapon"]`; piercing returning 18 m throw, no ammo |  
| bandage_x3 | Bandages ×3 | item | 80 | 1 | no |  |  
| oil_can_x3 | Oil Cans ×3 | item | 160 | 2 | no |  |  
| iron_ingot_x10 | Iron Ingots ×10 | item | 350 | 1 | no | For teams that skip mining |  
| starter_belt_pack | Starter Belt Pack | item | 250 | 1 | no | 8 Planks + 8 Iron Ingots (builds 8 Conveyor Belts); fixed shift-1 material special |  
| plank_x20 | Planks ×20 | item | 140 | 1 | no | Refined materials |  
| rope_x10 | Rope ×10 | item | 120 | 1 | no | Refined materials |  
| glass_x10 | Glass ×10 | item | 250 | 1 | no | Refined materials |  
| npc_driver | Hire NPC Driver | hire | 150 | 2 (solo) / 3 | per shift | Requires a vehicle depot |  
| npc_captain | Hire NPC Captain | hire | 150 | 3 | per shift | Requires a small port |  
| po_repair | Emergency PO Repair | service | 200 | 2 | no | +1000 PO HP |  
| forecast | Extended Forecast | service | 100 | 1 | per shift | Shows next shift's mail by street |

Rotating specials: 2 slots per shift rolled from shop RNG among items tagged `special` (fixed entries like `starter_belt_pack`, `plank_x20`, `iron_ingot_x10`, `bandage_x3` at 20% off — e.g. 200 ¢ for `starter_belt_pack` — or rotating offers such as `first_aid_kit`).

### 3.1 Starting kits

| id | Name | Rank | Personal | Team (once per run, host's kit) |  
| :-: | :-: | :-: | :-: | :-: |  
| land | Land (default) | 1 | Backpack, Axe, Fiber ×4 | Bike, Log ×10, Plank ×8, Iron Ingot ×8 |  
| sea | Sea | 2 | Backpack, Axe, Rope ×2 | Rowboat blueprint (`bp_rowboat`), Log ×10 |  
| pipes | Pipes | 10 | Backpack, Pickaxe | Pneumatics + Oil blueprints (`bp_pipes`, `bp_oil`), Iron Ingot ×10 |

## 4. Perks (pool of 39; ML-51 100-stack rebalance + ML-52 part 2)

Rarity: C common, U uncommon, R rare. Scope: T team, P personal. Every stackable numeric perk (29 total: 12 personal, 17 team) has `maxStacks = 100` with 1/4 of its old single-stack effect so **4 stacks match full single-stack strength** (Hot Barrels keeps 1/10, so 10 stacks; 2026-12-31); rule-changing and on/off unlock perks (10 total: 3 personal, 7 team) stay at `maxStacks = 1` with their full effect. Across rarities: 17 Common, 14 Uncommon, 8 Rare (15 personal, 24 team). The Main Menu's Perk codex (chapter 09 §2.14) mirrors this pool directly from `content/perks/perks.json`.

### 4.1 Carrier (personal)

| id | Name | Rarity | Per-stack effect | Max stacks | Notes |
| :-: | :-: | :-: | :-: | :-: | :-: |
| long_legs | Long Legs | C | +3% move speed | 100 | 4 stacks = +12%; DR cap 2.50× |
| big_pockets | Big Pockets | C | +0.25 inventory row (+1 row every 4 stacks) | 100 | Hard cap +4 extra rows (6×8) |
| quick_hands | Quick Hands | C | Mailbox insert hold −12.5% | 100 | 4 stacks = −50%; DR floor 0.30× |
| strong_back | Strong Back | C | Weight speed penalty −12.5% | 100 | 4 stacks = −50%; DR floor 0.15× |
| quick_draw | Quick Draw | C | Weapon fire rate +12.5% | 100 | 4 stacks = 1.50×; DR cap 4.00×; cooldown ≥ 1 tick |
| thrifty_stamps | Thrifty Stamps | C | Weapon shots per ammo +12.5% | 100 | 4 stacks = 1.50×; DR cap 4.00× (`ShotsPerAmmo` 1..255) |
| coffee_break | Coffee Break | C | Health regeneration +12.5% | 100 | 4 stacks = 1.50× (3 HP/s); DR cap 4.00× (< 8 HP/s) |
| bunny_hop | Bunny Hop | U | Double jump: press jump again in the air | 1 | On/off unlock |
| bike_courier | Bike Courier | U | Bike +10% speed, +0.25 bike cargo row | 100 | Prereq: bike exists; DR cap 2.50× / +4 rows |
| second_wind | Second Wind | U | Respawn in 3 s and keep hotbar on death | 1 | On/off death rule |
| local_knowledge | Local Knowledge | U | Mail in hand shows a compass arrow to its mailbox | 1 | Rule flag |
| scatter_shot | Scatter Shot | U | +0.25 spread pellet (+1 pellet every 4 stacks) | 100 | Hard cap +5 extra pellets (10 total on Bulk Mailer) |
| field_mechanic | Field Mechanic | U | Repair Hammer mends +12.5% faster | 100 | 4 stacks = 1.50× (75 HP/s); DR cap 4.00× (< 200 HP/s) |
| postal_sprint | Postal Sprint | R | Correct delivery grants +7.5% speed for +1 s | 100 | 4 stacks = +30% / 4 s; DR caps +90% / 12 s |
| piercing_postage | Piercing Postage | R | +0.25 ranged pierce (+1 extra target every 4 stacks) | 100 | Hard cap +5 extra pierced targets |

### 4.2 Facility (team)

| id | Name | Rarity | Per-stack effect | Max stacks | Notes |
| :-: | :-: | :-: | :-: | :-: | :-: |
| express_lane | Express Lane | U | Belt speed +12.5% | 100 | Rank 5; 4 stacks = +50%; DR cap 4.00× |
| express_fleet | Express Fleet | U | Road vehicle speed +7.5% and boat speed +7.5% | 100 | Rank 5, prereq: any vehicle exists; 4 stacks = +30%; DR cap 1.80× |
| greased_inserters | Greased Inserters | C | Inserter rate +25% | 100 | Rank 5; 4 stacks = ×2; DR cap 5.00× |
| bulk_depot | Bulk Depot | C | Depot and chest grids +12.5% rows | 100 | Rank 5; 4 stacks = +50%; DR cap 2.00× |
| extra_labels | Extra Labels | C | Sorter filter slots per output 1 → 3 | 1 | Rank 5, prereq: bp_sorting; unlock |
| presort | Presort | U | PO Intake outfeed groups mail by street | 1 | Rank 5; rule flag |
| shared_build | Shared Build | C | Build from PO Depot materials anywhere on the map | 1 | Rank 5; rule flag |
| postmasters_eye | Postmaster's Eye | R | All 3 sorter filter slots; sorter throughput +25% | 100 | Rank 5, prereq: bp_sorting; 4 stacks = ×2; DR cap 5.00× |

Power-related perks (Copper Wire, Overclock, Pneumatic Post, Conveyor Grease) are not in Arcade v1.

### 4.3 Postal Service (team)

| id | Name | Rarity | Per-stack effect | Max stacks | Notes |
| :-: | :-: | :-: | :-: | :-: | :-: |
| union_rep | Union Rep | U | Quota −2.5% | 100 | 4 stacks = −10%; DR floor 0.50× |
| stamp_collector | Stamp Collector | C | Letter and postcard value +6.25% | 100 | 4 stacks = +25%; DR cap 4.00× |
| fragile_handling | Fragile Handling | C | Misdelivery penalty −12.5% and complaint −12.5% | 100 | 4 stacks = −50%; DR floor 0.15× |
| good_pr | Good PR | C | Complaint meter decays +12.5% faster | 100 | 4 stacks = 1.50×; DR cap 4.00× |
| bulk_mailer | Bulk Mailer | U | Letter and postcard stack size +25% | 100 | 4 stacks = ×2 (40/80); DR cap 5.00× |
| forecast_desk | Forecast Desk | C | Free Extended Forecast every shift | 1 | Rule flag |
| grace_period | Grace Period | U | Mail one shift late pays 100% | 1 | On/off deadline rule (clamped [0, 1]) |
| priority_post | Priority Post | R | 10% of mail spawns as Priority: ×3 value for 60 s | 1 | Rule flag |
| second_district | Zoning Board | R | +0.25 district shift early (+1 per 4); spawn value +3.75% | 100 | Hard cap +4 shifts; DR cap 2.50× spawn value |

### 4.4 Defense (team)

| id | Name | Rarity | Per-stack effect | Max stacks | Notes |
| :-: | :-: | :-: | :-: | :-: | :-: |
| early_warning | Early Warning | C | Raid warning +5 s | 100 | Rank 8; 4 stacks = +20 s; DR cap +45 s (60 s total) |
| union_muscle | Union Muscle | U | Hammer damage +12.5% and knockback +25% | 100 | 4 stacks = +50% / ×2; DR caps 5.00× / 3.50× |
| reinforced | Reinforced | C | All construct HP +10% | 100 | Rank 8; 4 stacks = +40%; DR cap 5.00× |
| hot_barrels | Hot Barrels | U | Turret damage +5% | 100 | Prereq: bp_turret; 10 stacks = +50%; DR cap 5.00× |
| insured | Insured | R | Destroyed constructs rebuild free at next Prep | 1 | Rank 8; rule flag |
| militia_drill | Militia Drill | R | All carriers gain +7.5% melee damage and +7.5% weapon fire rate | 100 | 4 stacks = +30% / +30%; DR caps 5.00× / 4.00× |
| hazard_pay | Hazard Pay | R | Raiders drop +12.5% more coins | 100 | Rank 8; 4 stacks = 1.50×; DR cap 4.00× |

### 4.5 Perk drop table (content/enemies/enemies.json & content/balance.json)

Perks drop from defeated enemies as glowing world pickups (replacing the end-of-round Draft; Evan 2026-12-06). Rolled deterministically on the `perks` RNG stream at drop time.

| Enemy | Base chance | Rarity weights (C / U / R) | Notes |
| :-: | :-: | :-: | :-: |
| swarmling | 1.2% | 80 / 18 / 2 | |
| wall_breaker | 1.8% | 75 / 22 / 3 | Killed only (0% on self-destruct) |
| barbarian | 3% | 70 / 25 / 5 | |
| archer | 3.6% | 65 / 28 / 7 | |
| hog_rider | 6% | 55 / 35 / 10 | |
| balloon | 7.2% | 50 / 38 / 12 | |
| giant | 15% | 35 / 45 / 20 | |
| tank | 30% | 20 / 45 / 35 | |

Modifiers (`balance.json`): Mega enemies +15% additive chance (capped at 100%) and [+0, +15, +25] rarity weights; Rare weight +5 per shift beyond shift 1; Postal Rank 4 Lucky Drops ×1.25 base chance; first raid wave (pulse 1) marks the N highest-cost enemies as guaranteed drops (`N = present players × perkFirstRaidWaveGuaranteedPerPlayer`, default 1/player, carrying any remainder to subsequent pulses of that raid if pulse 1 spawns fewer than N enemies); **dry-kill pity** is off (`perkPityStepChance` 0; a step above 0 adds that chance per dry kill after `perkPityStartKills`); 300 s despawn (persists through Payday, cleared at next Prep).

**Team ground-drop exclusion & exhaustion guards (ML-51)**: uncollected team perk drops on the ground are excluded from further rolls only once `heldStacks + groundDrops >= maxStacks` (so `maxStacks = 1` rule team perks still never duplicate on the ground, while `maxStacks = 100` stackable team perks can drop multiple copies until maxed counting ground drops). Empty-pool (`candidates == 0`) and empty-rarity fallbacks remain as zero-allocation safety guards for custom content and tests.

**Perk choice mode** (host Lobby toggle, ON by default; chapter 01 §2.5): uses this exact drop-chance, rarity-weight, Mega, shift-scaling, Rank-4 Lucky Drops, first-raid-wave guarantee, pity, and 300 s despawn table to roll **only the drop's rarity** among rarities that have at least one perk eligible for a present player (falling back to no drop if every eligible perk is exhausted). Concrete perk selection within that exact rarity is deferred to the picking player's real-time chooser using the §4 pool and rules above (offering perks only while strictly below `maxStacks`, with the 5-personal cap counting distinct personal perks).

### 4.6 Stat curves and clamps (`src/Sim/Perks/StatCurves.cs`)

All high-stack bounds are enforced deterministically in `StatSheet.Resolve` via `StatCurves` (pure float32 math over exact integer-millionth accumulated deltas so low stacks never drift; 0 B/tick allocated, shared identically by server sim and client prediction).

Three curve primitives:
- **Upward C¹ soft-cap**: exact `1 + x` for `x ≤ knee`; for `x > knee`, `1 + knee + rem · (1 − 1 / (1 + (x − knee) / rem))` where `rem = maxBonus − knee` (strictly monotonic, strictly `< 1 + maxBonus`).
- **Downward C¹ soft-cap**: exact `1 − r` for `r ≤ kneeRed`; for `r > kneeRed`, `1 − (kneeRed + rem · (1 − 1 / (1 + (r − kneeRed) / rem)))` where `rem = maxRed − kneeRed` (strictly monotonic decreasing, strictly `> 1 − maxRed`).
- **Additive C¹ soft-cap**: exact `a` for `a ≤ knee`; for `a > knee`, `knee + rem · (1 − 1 / (1 + (a − knee) / rem))` where `rem = maxAdd − knee` (strictly `< maxAdd`).

| Stat | Perk(s) | Curve / Clamp | 1 stack | 4 stacks (10 for Hot Barrels) | 100 stacks | Hard bound / asymptote |
| :-: | :-: | :-: | :-: | :-: | :-: | :-: |
| `PlayerSpeed` | `long_legs` | Upward C¹ soft-cap (`knee 0.25`, `maxBonus 1.50`) | 1.030× | 1.120× | 2.109× | `< 2.50×` (combined w/ `DeliveryBoost` hard-capped `≤ 3.00×`) |
| `BikeSpeed` | `bike_courier` | Upward C¹ soft-cap (`knee 0.40`, `maxBonus 1.50`) | 1.100× | 1.400× | 2.387× | `< 2.50×` |
| `BeltSpeed` | `express_lane` | Upward C¹ soft-cap (`knee 0.50`, `maxBonus 3.00`) | 1.125× | 1.500× | 3.569× | `< 4.00×` |
| `InserterRate` | `greased_inserters` | Upward C¹ soft-cap (`knee 1.00`, `maxBonus 4.00`) | 1.250× | 2.000× | 4.667× | `< 5.00×` |
| `StorageRows` | `bulk_depot` | Upward C¹ soft-cap (`knee 0.50`, `maxBonus 1.00`) | 1.125× | 1.500× | 1.980× | `< 2.00×` (chest max 8 rows, depot max 20 rows) |
| `SorterThroughput` | `postmasters_eye` | Upward C¹ soft-cap (`knee 1.00`, `maxBonus 4.00`) | 1.250× | 2.000× | 4.667× | `< 5.00×` |
| `PaperMailValue` | `stamp_collector` | Upward C¹ soft-cap (`knee 0.25`, `maxBonus 3.00`) | 1.063× | 1.250× | 3.136× | `< 4.00×` |
| `PaperMailStack` | `bulk_mailer` | Upward C¹ soft-cap (`knee 1.00`, `maxBonus 4.00`) | 1.250× | 2.000× | 4.667× | `< 5.00×` (93 letters / 186 postcards at 100 stacks) |
| `SpawnValue` | `second_district` | Upward C¹ soft-cap (`knee 0.15`, `maxBonus 1.50`) | 1.038× | 1.150× | 2.132× | `< 2.50×` |
| `MeleeDamage` | `union_muscle`, `militia_drill` | Upward C¹ soft-cap (`knee 0.50`, `maxBonus 4.00`) | 1.125× *(or 1.075×)* | 1.500× *(or 1.300×)* | 4.210× *(3.833×; 4.467× both)* | `< 5.00×` (FFA clamped; see doc 05 §8.1) |
| `MeleeKnockback` | `union_muscle` | Upward C¹ soft-cap (`knee 1.00`, `maxBonus 2.50`) | 1.250× | 2.000× | 3.412× | `< 3.50×` |
| `ConstructHp` | `reinforced` | Upward C¹ soft-cap (`knee 0.40`, `maxBonus 4.00`) | 1.100× | 1.400× | 4.018× | `< 5.00×` (max construct HP 4,822 ≪ `ushort` 65,535) |
| `TurretDamage` | `hot_barrels` | Upward C¹ soft-cap (`knee 0.50`, `maxBonus 4.00`) | 1.050× | 1.500× | 3.469× | `< 5.00×` |
| `InsertHold` | `quick_hands` | Downward C¹ soft-cap (`kneeRed 0.50`, `maxRed 0.70`) | 0.875× (0.35 s) | 0.500× (0.20 s) | 0.3033× (0.121 s) | `> 0.30×` (`> 0.12 s`; server min interval floored at `MinDeliverIntervalFloorTicks = 2` ticks, capped by `max(1, floor(hold × 30))` so honest clients are never refused — ML-51b) |
| `WeightPenalty` | `strong_back` | Downward C¹ soft-cap (`kneeRed 0.50`, `maxRed 0.85`) | 0.875× | 0.500× | 0.1599× | `> 0.15×` (max 85% reduction; never reaches 100%) |
| `Quota` | `union_rep` | Downward C¹ soft-cap (`kneeRed 0.10`, `maxRed 0.50`) | 0.975× | 0.900× | 0.5571× | `> 0.50×` (max 50% quota reduction) |
| `MisdeliveryPenalty` | `fragile_handling` | Downward C¹ soft-cap (`kneeRed 0.50`, `maxRed 0.85`) | 0.875× | 0.500× | 0.1599× | `> 0.15×` (max 85% reduction) |
| `MisdeliveryComplaint` | `fragile_handling` | Downward C¹ soft-cap (`kneeRed 0.50`, `maxRed 0.85`) | 0.875× | 0.500× | 0.1599× | `> 0.15×` (max 85% reduction) |
| `DeliveryBoost` | `postal_sprint` | Additive C¹ soft-cap (`knee 0.30`, `maxAdd 0.90`) | +0.075 | +0.300 | +0.854 | `< +0.90` (combined speed ≤ 3.00×) |
| `DeliveryBoostSeconds` | `postal_sprint` | Additive C¹ soft-cap (`knee 4.0`, `maxAdd 12.0`) | +1.00 s | +4.00 s | +11.38 s | `< 12.0 s` |
| `RaidWarningSeconds` | `early_warning` | Additive C¹ soft-cap (`knee 20.0`, `maxAdd 45.0`) | +5.0 s (20 s) | +20.0 s (35 s) | +43.76 s (58.76 s) | `< +45.0 s` (`< 60.0 s` total w/ 15 s base) |
| `InventoryRows` | `big_pockets` | Hard clamp `[0, 4]` extra rows (`FloorInt`) | 0.25 (0 rows) | 1.0 (+1 row) | 4.0 (+4 rows) | `[0, 4]` extra rows (6×8 max inventory) |
| `BikeCargoRows` | `bike_courier` | Hard clamp `[0, 4]` extra rows (`FloorInt`) | 0.25 (0 rows) | 1.0 (+1 row) | 4.0 (+4 rows) | `[0, 4]` extra rows (6×8 max bike cargo) |
| `DistrictsEarly` | `second_district` | Hard clamp `[0, 4]` shifts (`FloorInt`) | 0.25 (0 shifts) | 1.0 (+1 shift) | 4.0 (+4 shifts) | `[0, 4]` shifts (opens all districts on shift 1) |
| `SorterFilterSlots` | `extra_labels`, `postmasters_eye` | Hard clamp `[1, 3]` | 3 | 3 | 3 | `[1, 3]` physical filter slots per output |
| `AirJumps` | `bunny_hop` | Hard clamp `[0, 1]` | 1 | — (`maxStacks 1`) | — | `[0, 1]` double jump |
| `LateValueRatio` | `grace_period` | Hard clamp `[0, 1]` | 1.0 | — (`maxStacks 1`) | — | `[0, 1]` (never > 100%) |
| `RespawnSeconds` | `second_wind` | Hard floor `≥ 1.0 s` | 3.0 s | — (`maxStacks 1`) | — | `≥ 1.0 s` (never heads to 0 s) |
| `WeaponFireRate` | `quick_draw`, `militia_drill` | Upward C¹ soft-cap (`knee 0.50`, `maxBonus 3.00`) | 1.125× *(or 1.075×)* | 1.500× *(or 1.300×)* | 3.569× *(3.342×; 3.716× both)* | `< 4.00×` (carrier; cooldown ≥ 1 tick; FFA clamped) |
| `AmmoEfficiency` | `thrifty_stamps` | Upward C¹ soft-cap (`knee 0.50`, `maxBonus 3.00`) | 1.125× | 1.500× | 3.569× | `< 4.00×` (carrier; `ShotsPerAmmo` clamped `1..255`) |
| `WeaponPierce` | `piercing_postage` | Hard clamp `[0, 5]` extra targets (`FloorInt`) | 0.25 (0) | 1.0 (+1) | 5.0 (+5) | `[0, 5]` extra targets pierced (carrier) |
| `SpreadPellets` | `scatter_shot` | Hard clamp `[0, 5]` extra pellets (`FloorInt`) | 0.25 (0) | 1.0 (+1) | 5.0 (+5) | `[0, 5]` extra spread pellets (carrier; volley `1..16`; FFA clamped) |
| `HealthRegen` | `coffee_break` | Upward C¹ soft-cap (`knee 0.50`, `maxBonus 3.00`) | 1.125× (2.25 HP/s) | 1.500× (3.00 HP/s) | 3.569× (7.14 HP/s) | `< 4.00×` (`< 8.0 HP/s` after 5 s delay; carrier) |
| `RepairSpeed` | `field_mechanic` | Upward C¹ soft-cap (`knee 0.50`, `maxBonus 3.00`) | 1.125× (56.3 HP/s) | 1.500× (75.0 HP/s) | 3.569× (178.4 HP/s) | `< 4.00×` (`< 200 HP/s`; material cost/HP unchanged; carrier) |
| `ComplaintDecay` | `good_pr` | Upward C¹ soft-cap (`knee 0.50`, `maxBonus 3.00`) | 1.125× | 1.500× | 3.569× | `< 4.00×` (team; Postal Audit `×0.5` preserved multiplicatively) |
| `VehicleRoadSpeed` | `express_fleet` | Upward C¹ soft-cap (`knee 0.30`, `maxBonus 0.80`) | 1.075× | 1.300× | 1.768× | `< 1.80×` (team; No Roads `×0.6` preserved multiplicatively) |
| `BoatSpeed` | `express_fleet` | Upward C¹ soft-cap (`knee 0.30`, `maxBonus 0.80`) | 1.075× | 1.300× | 1.768× | `< 1.80×` (team; Sea Fog `×0.7` preserved multiplicatively) |
| `LootCoins` | `hazard_pay` | Upward C¹ soft-cap (`knee 0.50`, `maxBonus 3.00`) | 1.125× | 1.500× | 3.569× | `< 4.00×` (team; bundle coins clamped `0..65,535`) |

The ML-52 stats (`WeaponFireRate`, `AmmoEfficiency`, `WeaponPierce`, `SpreadPellets`, `HealthRegen`, `RepairSpeed` as carrier/personal stats, and `LootCoins` as a team stat) are appended at the end of `Stat` so existing enum values never shift, and `Stats.IsTeam` checks an explicit set rather than an ordinal range. Team perks such as `union_muscle` and `militia_drill` may modify carrier stats for every carrier, while personal perks remain forbidden from touching team stats.

## 5. Enemies

Summary from chapter 05 (full stats there).

| id | Cost | Unlock shift | Role |  
| :-: | :-: | :-: | :-: |  
| barbarian | 10 | 2 | Melee swarm |  
| archer | 15 | 2 | Ranged, hunts players |  
| giant | 60 | 3 | Building siege (depots, sorters) |  
| wall_breaker | 12 | 3 | Suicide vs walls/belts |  
| hog_rider | 25 | 3 | Wall jumper, item thief |  
| balloon | 30 | 4 | Airborne, anti-turret |  
| tank | 150 | 4 | Pushes through factories, targets PO |

Mega variants of each: HP ×2.5, damage ×1.5, scale ×1.4, speed ×0.9, aura +20% speed within 8 m, Lost Parcel drop (plus 2 Iron Ingots).

## 6. Run events (rolled per shift, 0–1 per shift from shift 2, waves RNG)

| id | Name | Trigger | Effect |  
| :-: | :-: | :-: | :-: |  
| bulk_drop | Bulk Drop | Random Delivery start | A Cargo item for every unlocked Business Dock spawns at once (value ×1.5) |  
| fog | Sea Fog | Random Delivery start (Large Island) | Boat speed −30%, Balloons do not spawn |  
| festival | Street Festival | Random Prep | One street is closed to vehicles this shift; letters to that street pay ×2 |  
| inspector | Postal Inspector | Complaint ≥ 75 at Payday | Next shift earnings −10% |  
| lost_parcels | Lost Parcels | Random Prep | 5 Lost Parcels (value ×3) scattered on the map, marked at ≤ 30 m |  
| wildfire | Wildfire | Random Delivery, shift 4+ | Wooden walls and belts take 1 dmg/s for 60 s unless within 6 m of water |  
| overtime | Overtime | Random Payday, if quota missed by ≤ 10% | One-time: Delivery extended 60 s; run continues if the shortfall is covered (once per run) |  
| delivery_bonus | Neighbourhood Watch | Random Prep | Zero misdeliveries this shift → +25% shift earnings |  
| mega_migration | Mega Migration | Random Prep, shift 3+ | Mega chance ×3 this shift; all megas drop 2 Lost Parcels |

There is no power_surge event.

## 7. Street names (excerpt of \~120)

Larch Lane, Saltmarsh Row, Pelican Drive, Foghorn Street, Kettle Court, Binnacle Way, Gullwing Avenue, Harrow Street, Tidewater Terrace, Anvil Close, Cobble Hill, Driftwood Lane, Beacon Road, Lantern Street, Sorrel Walk, Quayside, Cannery Row, Mackerel Mews, Heron Bend, Windlass Way, Slate Street, Brine Alley, Coral Court, Oyster Lane, Puffin Place, Ropewalk, Compass Close, Harbour Street, Fern Hollow, Mill Race, Tallow Lane, Orchard Row.

## 8. Cosmetics (meta unlock, no gameplay effect)

Carrier styles (4, all open from the start): Classic (the default), Storybook, Carved, Inked. Seven more uniform colours (Cherry, Orange, Lemon, Lime, Teal, Sky Blue, Pink) and six more caps (Orange, Lemon, Teal, Sky Blue, Pink, Brown) are also open from the start; the ones below are earned.

Uniform colours (8), caps (6), truck liveries (6), mailbox skins for the PO Intake (4), emotes (8). Unlocked at ranks 15+ and via achievements (completing 5 shifts in one run, completing 5 shifts with 3+ stamps, 1000 lifetime deliveries, zero-misdelivery run).  
