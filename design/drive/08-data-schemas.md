# 08 — Data Schemas

Schemas for content definitions (authored data) and runtime state (replicated or persisted). Shown as JSON with // comments; the on-disk format may be JSON or Godot .tres Resources with identical field names. Ids are lowercase snake_case strings in content and mapped to uint16 indices at load for network use.

## 1. Conventions

- id: unique within its file type. References use the id string.  
- grid: [cols, rows] (width, height).  
- Money is integer ¢. Time in content is seconds (converted to ticks at load). Distances in metres.  
- Optional fields are marked ?. Enums are given as string sets.  
- Every def file may carry "tags": [] for filtering (perk prerequisites, shop rotation).

## 2. Content definitions

### 2.1 ItemDef (content/items/*.json)

Covers tools, materials, consumables, ammo. Mail kinds are a separate def because they carry addressing behaviour.

```  
{  
  "id": "axe",  
  "name": "Axe",  
  "category": "tool",              // tool | material | consumable | ammo | blueprint | weapon  
  "grid": [1, 2],  
  "maxStack": 1,  
  "weightClass": "light",          // light | medium | heavy | bulk  
  "sellPrice": 25,                 // ¢ at PO shop; 0 = not sellable  
  "buyPrice?": 0,                  // ¢ when sold by shop; omit if not buyable  
  "tool?": {  
    "harvests?": ["wood"],         // resource types (chapter 02)  
    "yieldMultiplier?": 1.0,  
    "swingTime": 0.6,  
    "repairs?": 50,                // HP/s (Repair Hammer)  
    "repairCostRatio?": 0.25,  
    "shoots?": {                   // legacy Slingshot block (mutually exclusive with weapon)  
      "damage": 12, "cooldown": 0.8, "range": 25, "ammo": "stone", "shotsPerAmmo": 5  
    },  
    "weapon?": {                   // dedicated shop weapons (ML-52, chapter 05 §1.2)  
      "kind": "melee",             // melee | hitscan | spread | boomerang  
      "damage": 10,                // co-op damage per hit (or per pellet for spread)  
      "ffaDamage?": 7,             // FFA damage per hit/pellet (defaults to damage)  
      "cooldown": 0.3,             // seconds between attacks  
      "range": 1.8,                // metres (0, 100]  
      "arcDegrees?": 40,           // required for melee, (0, 360]  
      "pellets?": 5,               // spread: 2..16; non-spread defaults to 1  
      "spreadDegrees?": 20,        // required for spread, (0, 180]  
      "pierce?": 0,                // extra targets pierced beyond first, 0..255  
      "returns?": false,           // must be true for boomerang  
      "speed?": 18,                // required for boomerang, m/s in (0, 100]  
      "ammo?": "stone",            // optional non-tool item id (forbidden for melee)  
      "shotsPerAmmo?": 10          // required in 1..255 when ammo is set  
    }  
  },  
  "consumable?": { "healInstant": 0, "healOverTime": 25, "duration": 5 },  
  "tags": ["starter"]  
}  
```

### 2.2 MailKindDef (content/mail/kinds.json)

```  
{  
  "id": "letter",  
  "name": "Letter",  
  "grid": [1, 1],  
  "maxStack": 20,                  // stacks only with same addressId  
  "baseValue": 8,  
  "weightClass": "light",  
  "carryByHand": true,             // false for cargo  
  "beltLanes": 1,                  // 1 or 2 (cargo)  
  "beltLength": 0.5,               // metres of lane occupied  
  "deadlineOffsetShifts": 0,       // added to spawnShift  
  "acceptedBy": ["house", "apartment", "pobox"],   // destination types  
  "complaintOnMisdelivery": 5,  
  "unlockShift": 1  
}  
```

### 2.3 MailMixDef (content/mail/mix.json)

```  
{  
  "shifts": [  
    { "shift": 1, "shares": { "letter": 0.60, "small": 0.30, "medium": 0.10 } },  
    { "shift": 2, "shares": { "postcard": 0.10, "letter": 0.40, "small": 0.30, "medium": 0.15, "large": 0.05 } }  
  ],  
  "streetStreakRatio": 0.30,  
  "batchIntervalSeconds": 15,  
  "batchJitterSeconds": 3,  
  "spawnOverhead": 1.6,  
  "distanceMultiplierPerDistrict": 0.25,  
  "shiftMultiplierPerShift": 0.10,  
  "lateValueRatio": 0.5,  
  "misdeliveryPenaltyRatio": 0.5  
}  
```

### 2.4 DestinationTypeDef (content/mail/destinations.json)

```  
{  
  "id": "house",  
  "insertRate": 2.0,               // items per second for automated feeders  
  "manualInsertHold": 0.4,  
  "maxAutomatedFeeders": 1,  
  "requiresUnit": false,           // true for apartment, pobox (box number)  
  "requiresVehicleZone": false     // true for business_dock  
}  
```

### 2.5 ContainerDef (content/items/containers.json)

```  
{  
  "id": "mail_truck_cargo",  
  "grid": [8, 10],  
  "view": "grid",                  // grid | manifest (auto if cells > 160)  
  "beltAccess": "loading_face",    // none | any_side | loading_face | outfeed_only  
  "allowedCategories?": ["mail"]   // omit = any  
}  
```

### 2.6 BuildingDef (content/buildings/*.json)

```  
{  
  "id": "address_sorter_mk1",  
  "name": "Address Sorter",  
  "footprint": [2, 2],             // tiles  
  "rotations": 4,  
  "hp": 500,  
  "placement": {  
    "onStreet": false,  
    "onWater": "none",             // none | shallow | deep | shore  
    "maxSlopeDeg": 15,  
    "dragLine": false  
  },  
  "behaviour": "sorter",           // belt | pipe | splitter | merger | sorter | inserter | container | wall | gate | spike | turret | alarm | vehicle_depot | port | pump | pier  
  "params": {                      // behaviour-specific  
    "throughputPerSecond": 2.0,  
    "outputs": 4,  
    "filterSlotsPerOutput": 1,  
    "bufferGrid": [4, 2]  
  },  
  "container?": "sorter_buffer",   // ContainerDef id if it has an inventory  
  "recipe": "recipe_address_sorter_mk1",  
  "ruinRebuildRatio": 0.5,  
  "tags": ["automation", "sorting"]  
}  
```

There are no `powerDraw` or `powerSupply` fields. Constructs always run at full rated speed.

Behaviour params by type:

| behaviour | params |  
| :-: | :-: |  
| belt | speed, lanes (2), elevated (bool) |  
| pipe | speed, underground (bool), inlet/outlet/junction role |  
| splitter / merger | ways (3), filterable (bool) |  
| sorter | throughputPerSecond, outputs, filterSlotsPerOutput, bufferGrid |  
| inserter | rate, reach (1 or 2), filterable |  
| container | none (uses container) |  
| wall / gate | blocksAir (false), wallBreakerResist (0–1) |  
| spike | dps |  
| turret | damage, rate, range, hitsAir, operatedRateMult |  
| alarm | warningBonusSeconds, revealRadius |  
| vehicle_depot / port | vehicleClass (land / water), parkingOffset, loadingFace, npcHireCost |  
| pump | outputItem, rate |  
| pier | none |

### 2.7 RecipeDef (content/recipes/*.json)

Recipes exist only for building placement. They never produce items and never have craftSeconds > 0.

```  
{  
  "id": "recipe_address_sorter_mk1",  
  "produces": { "building": "address_sorter_mk1" },  
  "inputs": [ { "item": "iron_ingot", "count": 3 }, { "item": "stone", "count": 4 } ],  
  "blueprint?": "bp_sorting",      // ShopItem id that must be owned by the team  
  "craftSeconds": 0,               // must be 0; placement is instant once materials are paid  
  "unlockShift": 1  
}  
```

ContentValidator rejects any RecipeDef whose `produces` is an item, or whose `craftSeconds` is greater than 0.

### 2.8 ShopItemDef (content/shop/*.json)

```  
{  
  "id": "bp_sorting",  
  "name": "Blueprint: Sorting",  
  "kind": "blueprint",             // blueprint | item | vehicle | hire | service | backpack  
  "price": 400,  
  "grants": { "blueprint": "bp_sorting" },   // or { "item": "bandage", "count": 3 } | { "items": [ { "item": "plank", "count": 8 }, { "item": "iron_ingot", "count": 8 } ] } | { "vehicle": "mail_truck" }  
  "availability": { "fromShift": 2, "slot": "fixed" },   // fixed | rotating | kit  
  "oncePerRun": true,  
  "tags": ["automation"]  
}  
```

For `kind: "item"`, `grants` accepts either the single-stack form `{ "item", "count" }` or the multi-stack pack form `{ "items": [ { "item", "count" }, ... ] }` (non-empty; cannot mix `item` and `items`). Purchases are all-or-nothing (`DoesNotFit` if the buyer's pockets cannot hold every stack in the pack), and ContentValidator rejects any unknown item, out-of-range count, or pack priced below the combined sell-back value of its stacks (including after the 20% special discount if tagged `"special"`).

### 2.9 PerkDef (content/perks/*.json)

```  
{  
  "id": "express_lane",  
  "name": "Express Lane",  
  "description": "Conveyor belts move 50% faster.",  
  "category": "facility",          // carrier | facility | postal | defense  
  "scope": "team",                 // team | personal  
  "rarity": "uncommon",            // common | uncommon | rare  
  "modifiers": [  
    { "stat": "BeltSpeed", "op": "mul", "value": 1.5 }  
  ],  
  "unlocks?": [ { "recipe": "recipe_belt_mk3" } ],  
  "rules?": [ "insured_rebuild" ],  // closed set of rule flags implemented in code  
  "prerequisites?": { "builtAny": ["belt_mk1", "belt_mk2"], "shiftMin": 2, "rankMin": 5 },  
  "excludes?": [],  
  "maxStacks": 1,                  // personal perks may allow >1  
  "tags": ["belt"]  
}  
```

stat values are a closed enum (Stat in code). op is mul or add. Stat resolution: base × Π(mul) + Σ(add). There are no power-related stats or rule flags (no pipes_no_power, no consumer draw multipliers).

### 2.10 EnemyDef (content/enemies/*.json)

```  
{  
  "id": "hog_rider",  
  "name": "Hog Rider",  
  "hp": 120,  
  "damage": 20,  
  "attackRate": 1.0,  
  "attackRange": 1.5,  
  "speed": 7.0,  
  "aggroRange": 40,  
  "airborne": false,  
  "cost": 25,  
  "unlockShift": 3,  
  "targetPriority": ["depot", "vehicle_depot", "chest", "player"],   // construct behaviours or "player" | "po" | "any_construct"  
  "traits": ["jumps_walls", "steals_items"],   // closed set: swarm, ranged, siege, suicide, jumps_walls, steals_items, airborne, pushes_constructs, flees_players  
  "traitParams?": { "stealDropDistance": 3 },  
  "drops": [ { "item": "stolen", "chance": 1.0 } ],  
  "perkDrop": { "chance": 0.10, "rarityWeights": [55, 35, 10] },  
  "mega": { "hpMult": 2.5, "dmgMult": 1.5, "scale": 1.4, "speedMult": 0.9, "auraRadius": 8, "auraSpeedMult": 1.2 }  
}  
```

Balloon targetPriority is `["turret", "depot", "vehicle_depot", "sorter"]`. Giant targetPriority prefers depots and sorters (not generators).

### 2.11 WaveDef (content/waves/waves.json)

```  
{  
  "baseBudget": [0, 120, 150, 250, 360],  
  "budgetGrowthPermille": 1150,  
  "budgetCap": 10000,  
  "waveScalePerExtraPlayer": 0.35,  
  "soloMult": 0.8,  
  "soloMaxPlayers": 2,  
  "pulses": 6,  
  "pulseIntervalSeconds": 15,  
  "finalePulseMult": 1.5,  
  "warningSeconds": 15,  
  "raidWindowSeconds": 90,  
  "megaChanceBase": 0.05,  
  "megaChancePerShift": 0.02,  
  "megaChanceMax": 0.50,  
  "guaranteedMegaFromShift": 5,  
  "hpGrowthPermille": 1150,  
  "hpGrowthAfterShift": 10,  
  "exits": {  
    "firstShift": 10, "everyShifts": 5, "voteSeconds": 30, "xp": [1000, 2500, 5000],  
    "helpers": 4, "helpersBigTeam": 8, "bigTeamPlayers": 4, "rageSpeedMult": 1.5,  
    "bosses": [ { "name": "Toll Giant", "enemy": "giant", "hp": 5500, "hpSolo": 5000, "helpers": ["swarmling", "barbarian"],  
      "attack": { "kind": "shockwave", "range": 5.5, "reach": 7, "everySeconds": 9, "windupSeconds": 1.2, "restSeconds": 2.5, "restDamageMult": 1.5, "damage": 35, "structureDamage": 40 } } ]  
  },  
  "maxAlive": 48,  
  "weightsByShift": {  
    "2": { "barbarian": 60, "archer": 30 },  
    "3": { "barbarian": 40, "archer": 30, "giant": 15, "wall_breaker": 10, "hog_rider": 5 }  
  },  
  "caps": { "tank": { "4": 1, "5": 3 } }  
}  
```

### 2.12 StampDef (content/stamps/*.json)

```  
{  
  "id": "double_raids",  
  "name": "Double Raids",  
  "tier": 2,  
  "scoreMult": 1.25,  
  "modifiers": [ { "stat": "RaidAlsoAtStart", "op": "add", "value": 1 } ],  
  "rules": ["raid_at_delivery_start"]  
}  
```

### 2.13 ArchetypeDef (content/world/archetypes.json)

```  
{  
  "id": "small_island",  
  "weight": 50,  
  "sizeTiles": [300, 300],  
  "towns": [ { "size": "medium", "count": 1 } ],  
  "districtHouseCounts": [10, 8, 10, 10, 12],  
  "apartmentComplexes": { "fromDistrict": 4, "max": 1 },  
  "businessDocks": { "fromDistrict": 4, "max": 1 },  
  "forestRatioMin": 0.25,  
  "resourceMultiplier": 3.0,  
  "rankRequired": 1  
}  
```

### 2.14 Balance (content/balance.json)

Flat key/value file for every tunable not owned by another def: baseQuota, baseQuotaGrowthPermille (1160), playerScaleExponent (0.65), spawnOverhead (1.6), prepSeconds, deliverySeconds, paydaySeconds, perkDropDespawnSeconds (300), perkRareWeightPerShift (5), megaPerkChanceBonus (0.15), megaPerkRarityBonus ([0, 15, 25]), perkPityStartKills (6), perkPityStepChance (0 = off), perkFirstRaidWaveGuaranteedPerPlayer (1), perkLuckRank (4), perkLuckBonus (0.25), personalPerkCap (5), complaintDecayPerSecond, complaintInspectorThreshold, respawnSeconds, deathBagDespawnSeconds, worldItemDespawnSeconds, interestRadius, playerHp, playerRegen, walkSpeed, sprintSpeed, weightSpeedFloor, npcSpeedRatio (0.6), operatedBeltMult (1.5), salvageRatioDelivery (0.5), rankXpPerRank (500), xpPerShift (100), xpFullShifts (5), xpLateShift (50), xpMilestoneEvery (5), xpMilestoneBonus (50), xpPerDelivery (5), xpDeliveryCap (2000), xpMaxBase (4000), etc. Chapter 11 lists values. There are no power-related balance keys.

### 2.15 Streets (content/streets.json), Unlocks (content/unlocks.json)

```  
// streets.json  
{ "names": ["Larch Lane", "Saltmarsh Row", "Pelican Drive", "..."] }

// unlocks.json  
{ "ranks": [ { "rank": 2, "unlocks": [ { "kit": "sea" } ] }, { "rank": 3, "unlocks": [ { "archetype": "large_island" } ] } ] }  
```

## 3. Runtime state

### 3.1 RunSettings (lobby → server; replicated in JoinState)

```  
{  
  "seed": 2134567890,  
  "archetype": "small_island",  
  "stamps": ["cursed_mail", "double_raids"],  
  "maxPlayers": 8,  
  "visibility": "friends",         // public | friends | invite  
  "hostKit": "land",  
  "protocolHash": "a91f...",  
  "contentHash": "77c2..."  
}  
```

### 3.2 RunState (replicated as PhaseChanged payload plus 5 Hz global block)

```  
{  
  "phase": "delivery",             // lobby | generating | prep | delivery | raid | payday | results | run_over | victory (Practice only)  
  "shift": 3,  
  "phaseDeadlineTick": 54000,  
  "playerCountForScaling": 4,  
  "wallet": 1820,  
  "shiftEarnings": 640,  
  "quota": 2214,  
  "complaint": 23,  
  "unlockedDistricts": [1, 2, 3],  
  "teamPerks": ["express_lane"],  
  "ownedBlueprints": ["bp_sorting", "bp_truck"],  
  "payload?": {                    // per phase  
    "shopOffer": ["bandage", "oil_can", "bp_motorboat"],  
    "results": { "score": 12345, "xpPerPlayer": {}, "stats": {} }  
  }  
}  
```

### 3.3 PlayerState (snapshot entity)

```  
{  
  "entityId": 16777217,  
  "profileId": "steam:7656...",  
  "name": "Jules",  
  "position": [x, y, z], "yaw": 0.0,     // quantised on wire  
  "animState": "run",  
  "heldSlot": 3,  
  "hp": 100,  
  "weightPoints": 12,  
  "vehicleId?": 33554433, "seat?": 0,  
  "personalPerks": ["long_legs", "long_legs"],  
  "lastProcessedInputTick": 53990,      // for reconciliation, sent only to owner  
  "containers": { "hotbar": 101, "inventory": 102, "backpack?": 103 }   // container ids  
}  
```

### 3.4 Container state and ops

```  
// Full state (sent on open / join)  
{  
  "containerId": 102,  
  "def": "player_inventory",  
  "version": 87,  
  "entries": [  
    { "entryId": 5001, "x": 0, "y": 0, "rotated": false,  
      "item": { "kind": "mail", "mailKind": "letter", "addressId": "1:4:13", "mailIds": [9001, 9002, 9003], "value": 8 } },  
    { "entryId": 5002, "x": 2, "y": 0, "rotated": true,  
      "item": { "kind": "item", "itemId": "log", "count": 6 } }  
  ]  
}

// InventoryOp request (client -> server)  
{ "reqId": 771, "op": "move", "fromContainer": 102, "entryId": 5002, "toContainer": 210, "x": 4, "y": 1, "rotated": false, "count?": 3 }

// ops: move | split | merge | sort | drop | deliver | quick_move

// InventoryOp event (server -> clients viewing either container)  
{ "container": 210, "version": 12, "apply": [ { "add": { "entryId": 5002 } } ], "reqId?": 771, "ok": true }  
```

### 3.5 ConstructState (event on place/config; HP in snapshot while damaged)

```  
{  
  "entityId": 50331649,  
  "def": "address_sorter_mk1",  
  "tile": [148, 152], "rotation": 1,  
  "owner": 16777217,  
  "hp": 500,  
  "ruin": false,  
  "config?": {  
    "sorter": { "outputs": [ { "side": "north", "filters": [ { "street": 4 } ] }, { "side": "east", "filters": [ { "district": 2 } ] } ] },  
    "route": { "stops": [ { "address": "1:4:13" }, { "district": 2 }, { "construct": 50331700 } ], "npcHired": true },  
    "inserterFilter": { "kind": "letter" }  
  }  
}  
```

There is no `generatorFuel` field.

### 3.6 Belt lane events

```  
{ "type": "lane_insert", "segment": 300, "lane": 0, "mailId": 9004, "mailKind": "small", "addressId": "1:4:13", "pos": 0.0, "tick": 53991 }  
{ "type": "lane_remove", "segment": 300, "lane": 0, "mailId": 9004, "tick": 54020 }  
{ "type": "lane_checksum", "segment": 300, "lane": 0, "count": 7, "hash": 2671514308, "tick": 54030 }  
{ "type": "lane_state", "segment": 300, "lane": 0, "items": [ { "mailId": 9004, "pos": 3.25 } ], "speed": 2.0, "tick": 54031 }  
```

### 3.7 EnemyState (snapshot, interest-managed)

```  
{ "entityId": 33554500, "def": "giant", "mega": false, "position": [x,y,z], "yaw": 0, "animState": "attack", "hpPct": 180, "targetId?": 50331649 }  
```

### 3.8 MetaProfile (local persistence)

```  
{  
  "profileId": "steam:7656...",  
  "displayName": "Jules",  
  "rankXp": 3400,  
  "unlocks": { "kits": ["land", "sea"], "archetypes": ["small_island", "large_island"], "stampTiers": 2, "perkPools": ["base", "sorting"], "perkDropBonus": 25, "cosmetics": ["cap_red"] },  
  "cosmetics": { "uniform": "default", "cap": "cap_red" },  
  "stats": { "runs": 14, "wins": 0, "bestShift": 9, "deliveries": 2310, "misdeliveries": 88, "bestScore": 21400 },  
  "recentRuns": [ { "seedString": "PM1-SMALL-7F3A9C21-CM.DR", "shiftsCompleted": 9, "victory": false, "score": 21400, "players": 3, "date": "2026-12-05" } ],  
  "settings": { "sensitivity": 1.0, "invertY": false, "fov": 80 }  
}  
```

Schema compatibility: `stats.wins` and `recentRuns[].victory` remain in the JSON schema for backward compatibility with older saves (in Arcade `victory` is true only for a run left by an exit, chapter 01 §2.6). When loading a save written before `stats.bestShift` existed, `bestShift` is initialized to the maximum `shiftsCompleted` across `recentRuns` (or 0 if none).

### 3.9 JoinState (server → joining client, channel 2, chunked)

```  
{  
  "settings": RunSettings,  
  "worldHash": "...",  
  "worldDeltas": { "depletedNodes": [ids], "flattenedTiles": [[x,y,h]], "ruins": [entityIds] },  
  "constructs": [ConstructState],  
  "vehicles": [VehicleState],  
  "players": [PlayerState],  
  "runState": RunState,  
  "containers": [ContainerState]   // the joining player's own containers + PO Intake/Depot summaries  
}  
```

## 4. Wire encoding

- Messages are binary; a hand-written BitWriter/BitReader in Sim/Net with per-message Serialize/Deserialize and a generated schema hash. Strings (addresses, names) are interned per run into uint16 ids after JoinState.  
- Snapshot entity fields use fixed quantisation: position int32 cm, yaw uint16 (0–65535 → 0–360°), HP uint8 percent, anim uint8.  
- Reliable events are batched per tick into one packet on channel 1.

## 5. Validation rules (ContentValidator)

- All ids unique per def type; all references resolve.  
- Every MailKindDef.acceptedBy entry is a DestinationTypeDef id.  
- Every PerkDef.modifiers[].stat is in the Stat enum; every rules[] flag is in the RuleFlag enum.  
- Every EnemyDef.perkDrop has chance in [0, 1] and rarityWeights as 3 non-negative integers (sum > 0 when chance > 0).  
- WaveDef.weightsByShift only references enemies with unlockShift \<= shift.  
- ArchetypeDef.districtHouseCounts sum lies within the doc's population band for the town size.  
- Sum of MailMixDef.shares per shift = 1.0 ± 0.001.  
- Every RecipeDef.blueprint references a ShopItemDef of kind blueprint.  
- Every RecipeDef.produces a building (never an item); craftSeconds must equal 0.  
- BuildingDef must not declare powerDraw, powerSupply, or behaviours generator | pole | cable.  
- Every `ItemDef.tool.weapon` block (mutually exclusive with `tool.shoots`) validates `kind` (`melee|hitscan|spread|boomerang`), positive `damage`/`ffaDamage`/`cooldown`, `range` in `(0, 100]`, `pellets` in `1..16` (`>= 2` and `spreadDegrees` in `(0, 180]` for `spread`), `pierce` in `0..255`, `arcDegrees` in `(0, 360]` and no ammo for `melee`, `returns: true` and `speed` in `(0, 100]` for `boomerang`, and existing non-tool `ammo` with `shotsPerAmmo` in `1..255`.
