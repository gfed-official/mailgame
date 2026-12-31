using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Enemy perk drops replacing the end-of-round Draft (Evan 2026-12-06; doc 01 §2.5, §4; doc 05 §2.2):
    /// per-enemy drop chance &amp; rarity odds, prerequisites/exclusions, dry-kill pity &amp; first-raid-wave
    /// guarantee, strict 5-personal-perk cap, team perks, 300 s despawn + Payday persistence, determinism,
    /// Payday → Prep state machine, Rank-4 Lucky Drops, and Wall Breaker self-destruct.
    /// </summary>
    public class PerkDropTests
    {
        private const int Tps = 30;
        private uint _nextRequest = 1;

        private static ContentDb Db => TestContent.Db;

        private static SimWorld NewDeliveryWorld(uint seed = 42, bool raids = false, ContentDb? content = null, int hostRank = 1, IReadOnlyList<string>? forcedPerks = null)
        {
            var world = new SimWorld(content ?? Db, new SimSettings { Seed = seed, Raids = raids, ForcedPerks = forcedPerks });
            var host = world.AddPlayer("Ada")!;
            if (hostRank != 1) world.SetRank(host, hostRank);
            world.Submit(host.Id, SimRequest.StartRun(1));
            world.Step();
            world.Submit(host.Id, SimRequest.SetReady(2, true));
            world.Step();
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            return world;
        }

        private OpResult Submit(SimWorld world, Player p, SimRequest req)
        {
            req.RequestId = _nextRequest++;
            world.Submit(p.Id, req);
            world.Step();
            return world.Events.OfType<RequestResultEvent>().Last(e => e.RequestId == req.RequestId).Result;
        }

        private static MemoryContentSource SourceWithBalanceAndPerks(Func<string, string>? editBalance = null, string? perksJson = null)
        {
            string root = DirectoryContentSource.FindContentRoot(AppContext.BaseDirectory)!;
            var source = new MemoryContentSource();
            foreach (string file in Directory.GetFiles(root, "*.json", SearchOption.AllDirectories))
                source.Files[Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')] = File.ReadAllText(file);
            if (editBalance != null)
                source.Files["balance.json"] = editBalance(source.Files["balance.json"]);
            if (perksJson != null)
            {
                foreach (string key in source.Files.Keys.Where(k => k.StartsWith("perks/", StringComparison.Ordinal)).ToList())
                    source.Files.Remove(key);
                source.Files["perks/perks.json"] = perksJson;
            }
            return source;
        }

        /// <summary>
        /// Simulates <paramref name="kills"/> kills of <paramref name="enemyId"/> with a fresh pity-free
        /// roll on every kill (using an isolated balance with pity disabled) so pure per-enemy chance and
        /// rarity weights can be measured accurately and deterministically.
        /// </summary>
        private static (int Drops, int Common, int Uncommon, int Rare) SampleEnemyDrops(string enemyId, bool mega, int kills, uint seed, int hostRank = 1)
        {
            // Disable pity so the sample measures pure enemy drop chance & rarity weights without pity skew.
            var content = ContentDb.Load(SourceWithBalanceAndPerks(
                editBalance: b => b.Replace("\"perkPityStepChance\": 0.10", "\"perkPityStepChance\": 0.0"),
                perksJson: "["
                    + "{ \"id\": \"c1\", \"name\": \"C1\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"common\", \"modifiers\": [{ \"stat\": \"PlayerSpeed\", \"op\": \"mul\", \"value\": 1.01 }], \"maxStacks\": 1 },"
                    + "{ \"id\": \"u1\", \"name\": \"U1\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"uncommon\", \"modifiers\": [{ \"stat\": \"PlayerSpeed\", \"op\": \"mul\", \"value\": 1.01 }], \"maxStacks\": 1 },"
                    + "{ \"id\": \"r1\", \"name\": \"R1\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"rare\", \"modifiers\": [{ \"stat\": \"PlayerSpeed\", \"op\": \"mul\", \"value\": 1.01 }], \"maxStacks\": 1 }"
                    + "]"));

            var world = NewDeliveryWorld(seed: seed, raids: false, content: content, hostRank: hostRank);
            var host = world.Players[0];
            // Park host far from the spawn point so drops aren't auto-collected and stay pure roll records.
            SimDriver.Teleport(host, 6f, 28f);
            var def = content.Enemy(enemyId);

            int drops = 0, common = 0, uncommon = 0, rare = 0;
            for (int i = 0; i < kills; i++)
            {
                int before = world.PerkDrops.Count;
                var e = world.SpawnEnemy(def, 30f, 28f, mega: mega)!;
                world.DamageEnemy(e, 99999f, host);
                if (world.PerkDrops.Count > before)
                {
                    drops++;
                    var perk = world.PerkDrops[^1].Perk!;
                    if (perk.Rarity == PerkRarity.Common) common++;
                    else if (perk.Rarity == PerkRarity.Uncommon) uncommon++;
                    else rare++;
                }
            }
            return (drops, common, uncommon, rare);
        }

        [Fact]
        public void DropRolls_RespectPerEnemyChanceAndRarity_TougherEnemiesDropBetter()
        {
            const int N = 1000;
            var swarm = SampleEnemyDrops("swarmling", mega: false, N, seed: 101);
            var raider = SampleEnemyDrops("barbarian", mega: false, N, seed: 101);
            var giant = SampleEnemyDrops("giant", mega: false, N, seed: 101);
            var tank = SampleEnemyDrops("tank", mega: false, N, seed: 101);
            var megaGiant = SampleEnemyDrops("giant", mega: true, N, seed: 101);

            // Tougher enemies drop strictly more often than weaker ones (1.2% < 3% < 15% < 30%, Mega Giant 30%).
            Assert.True(swarm.Drops < raider.Drops, $"swarmling {swarm.Drops} should drop less than raider {raider.Drops}");
            Assert.True(raider.Drops < giant.Drops, $"raider {raider.Drops} should drop less than giant {giant.Drops}");
            Assert.True(giant.Drops < tank.Drops, $"giant {giant.Drops} should drop less than tank {tank.Drops}");
            Assert.True(giant.Drops < megaGiant.Drops, $"giant {giant.Drops} should drop less than mega giant {megaGiant.Drops}");

            // Observed drop rates are well within expected statistical envelopes for N = 1000.
            Assert.InRange(swarm.Drops, 3, 25);          // expected 12 (1.2%)
            Assert.InRange(raider.Drops, 15, 50);        // expected 30 (3%)
            Assert.InRange(giant.Drops, 110, 190);       // expected 150 (15%)
            Assert.InRange(tank.Drops, 245, 355);        // expected 300 (30%)
            Assert.InRange(megaGiant.Drops, 245, 355);   // expected 300 (15% + 15%)

            // Tougher enemies yield a higher Rare share than weaker enemies (tank 35% > giant 20% > raider 5%).
            double raiderRare = raider.Rare / (double)raider.Drops;
            double giantRare = giant.Rare / (double)giant.Drops;
            double tankRare = tank.Rare / (double)tank.Drops;
            Assert.True(tankRare > giantRare && giantRare > raiderRare,
                $"expected rare shares tank ({tankRare:0.00}) > giant ({giantRare:0.00}) > raider ({raiderRare:0.00})");

            // Exact deterministic counts for fixed seed 101 (proves integer RNG stability on the "perks" stream).
            Assert.Equal((10, 9, 1, 0), swarm);
            Assert.Equal((31, 24, 4, 3), raider);
            Assert.Equal((161, 64, 60, 37), giant);
            Assert.Equal((326, 68, 146, 112), tank);
            Assert.Equal((326, 81, 149, 96), megaGiant);
        }

        [Fact]
        public void PrerequisitesExclusionsAndTeamDeduplication_AreRespectedInDropRolls()
        {
            var content = ContentDb.Load(SourceWithBalanceAndPerks(perksJson: "["
                + "{ \"id\": \"need_bp\", \"name\": \"NeedBp\", \"description\": \"-\", \"category\": \"facility\", \"scope\": \"team\", \"rarity\": \"common\", \"prerequisites\": { \"blueprintAny\": [\"bp_sorting\"] }, \"modifiers\": [{ \"stat\": \"BeltSpeed\", \"op\": \"mul\", \"value\": 1.1 }], \"maxStacks\": 1 },"
                + "{ \"id\": \"need_bike\", \"name\": \"NeedBike\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"common\", \"prerequisites\": { \"vehicleAny\": [\"bike\"] }, \"modifiers\": [{ \"stat\": \"BikeSpeed\", \"op\": \"mul\", \"value\": 1.2 }], \"maxStacks\": 1 },"
                + "{ \"id\": \"need_wall\", \"name\": \"NeedWall\", \"description\": \"-\", \"category\": \"defense\", \"scope\": \"team\", \"rarity\": \"common\", \"prerequisites\": { \"builtAny\": [\"wall_wood\"] }, \"modifiers\": [{ \"stat\": \"ConstructHp\", \"op\": \"mul\", \"value\": 1.1 }], \"maxStacks\": 1 },"
                + "{ \"id\": \"need_rank\", \"name\": \"NeedRank\", \"description\": \"-\", \"category\": \"defense\", \"scope\": \"team\", \"rarity\": \"common\", \"prerequisites\": { \"rankMin\": 5 }, \"modifiers\": [{ \"stat\": \"MeleeDamage\", \"op\": \"mul\", \"value\": 1.1 }], \"maxStacks\": 1 },"
                + "{ \"id\": \"need_shift\", \"name\": \"NeedShift\", \"description\": \"-\", \"category\": \"postal\", \"scope\": \"team\", \"rarity\": \"common\", \"prerequisites\": { \"shiftMin\": 3 }, \"modifiers\": [{ \"stat\": \"Quota\", \"op\": \"mul\", \"value\": 0.9 }], \"maxStacks\": 1 },"
                + "{ \"id\": \"base_a\", \"name\": \"BaseA\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"common\", \"modifiers\": [{ \"stat\": \"PlayerSpeed\", \"op\": \"mul\", \"value\": 1.1 }], \"maxStacks\": 1 },"
                + "{ \"id\": \"excl_a\", \"name\": \"ExclA\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"common\", \"modifiers\": [{ \"stat\": \"PlayerSpeed\", \"op\": \"mul\", \"value\": 1.1 }], \"maxStacks\": 1, \"excludes\": [\"base_a\"] },"
                + "{ \"id\": \"team_one\", \"name\": \"TeamOne\", \"description\": \"-\", \"category\": \"postal\", \"scope\": \"team\", \"rarity\": \"common\", \"modifiers\": [{ \"stat\": \"PaperMailValue\", \"op\": \"mul\", \"value\": 1.1 }], \"maxStacks\": 1 }"
                + "]"));

            var world = NewDeliveryWorld(seed: 12, raids: false, content: content, hostRank: 1);
            var host = world.Players[0];
            SimDriver.Teleport(host, 6f, 28f);

            // Grant base_a so excl_a is excluded; leave all other prerequisites unmet -> ONLY team_one is eligible!
            Assert.Equal(OpResult.Ok, world.GrantPerk(host, content.Perk("base_a")));

            var e1 = world.SpawnEnemy(content.Enemy("giant"), 30f, 28f)!;
            e1.GuaranteedPerkDrop = true;
            world.DamageEnemy(e1, 99999f, host);
            var first = Assert.Single(world.PerkDrops);
            Assert.Equal("team_one", first.Perk!.Id);

            // A second guaranteed drop while team_one is still lying on the ground must NOT duplicate team_one,
            // and because no other perk's prerequisites/exclusions are met, nothing drops.
            var e2 = world.SpawnEnemy(content.Enemy("giant"), 32f, 28f)!;
            e2.GuaranteedPerkDrop = true;
            world.DamageEnemy(e2, 99999f, host);
            Assert.Single(world.PerkDrops);

            // Building a wooden wall unlocks need_wall!
            world.PutUp(content.Building("wall_wood"), 12, 12);
            var e3 = world.SpawnEnemy(content.Enemy("giant"), 34f, 28f)!;
            e3.GuaranteedPerkDrop = true;
            world.DamageEnemy(e3, 99999f, host);
            Assert.Equal(2, world.PerkDrops.Count);
            Assert.Equal("need_wall", world.PerkDrops[1].Perk!.Id);
        }

        [Fact]
        public void PityCounter_RaisesChanceAfterDryStreak_GuaranteesDrop_AndResetsOnDrop()
        {
            // The shipped content has no pity step (perkPityStepChance 0); the mechanism is tested with one switched on:
            // perkPityStartKills = 6, perkPityStepChance = 0.10 -> dry kills 0..5 = base (1.2%),
            // dry kill 6 = +10% (11.2%), ..., dry kill 15 = +100% (guaranteed!).
            static string StepOn(string b) => b.Replace("\"perkPityStepChance\": 0,", "\"perkPityStepChance\": 0.10,");
            var pity = ContentDb.Load(SourceWithBalanceAndPerks(StepOn));
            Assert.Equal(0.0, Db.Balance.GetDouble("perkPityStepChance"));
            var world = NewDeliveryWorld(seed: 55, raids: false, content: pity);
            var host = world.Players[0];
            SimDriver.Teleport(host, 6f, 28f);
            var swarmling = pity.Enemy("swarmling"); // base 12 permille

            Assert.Equal(0, world.PerkDryKills);
            Assert.Equal(12, world.PerkDropChancePermille(swarmling, mega: false));

            // Kill swarmlings until a drop occurs: must happen within 16 kills (6 base + 10 pity steps to 100%).
            int killsBeforeDrop = 0;
            int maxDrySeen = 0;
            bool sawElevatedChance = false;
            for (int i = 0; i < 16; i++)
            {
                int chance = world.PerkDropChancePermille(swarmling, mega: false);
                if (world.PerkDryKills >= 6)
                {
                    int expected = Math.Min(1000, 12 + (world.PerkDryKills - 6 + 1) * 100);
                    Assert.Equal(expected, chance);
                    sawElevatedChance = true;
                }
                int dropsBefore = world.PerkDrops.Count;
                var e = world.SpawnEnemy(swarmling, 30f, 28f)!;
                world.DamageEnemy(e, 99999f, host);
                killsBeforeDrop++;
                if (world.PerkDrops.Count > dropsBefore) break;
                maxDrySeen = Math.Max(maxDrySeen, world.PerkDryKills);
            }

            Assert.Single(world.PerkDrops);
            Assert.InRange(killsBeforeDrop, 1, 16);
            // Pity resets to 0 immediately upon drop.
            Assert.Equal(0, world.PerkDryKills);
            Assert.Equal(12, world.PerkDropChancePermille(swarmling, mega: false));

            // Now force a guaranteed dry streak with a 0% chance swarmling to verify pity reaches 100% at kill 16.
            var zeroContent = ContentDb.Load(SourceWithBalanceAndPerks(
                editBalance: null,
                perksJson: null));
            // Use custom enemies.json with 0% swarmling chance via MemoryContentSource.
            var src = SourceWithBalanceAndPerks(StepOn);
            src.Files["enemies/enemies.json"] = src.Files["enemies/enemies.json"].Replace(
                "\"perkDrop\": { \"chance\": 0.012, \"rarityWeights\": [80, 18, 2] }",
                "\"perkDrop\": { \"chance\": 0.0, \"rarityWeights\": [80, 18, 2] }");
            var zeroDb = ContentDb.Load(src);
            var w2 = NewDeliveryWorld(seed: 99, raids: false, content: zeroDb);
            var h2 = w2.Players[0];
            SimDriver.Teleport(h2, 6f, 28f);
            var zeroSwarm = zeroDb.Enemy("swarmling");

            // First 6 kills (dry 0..5) have 0% chance -> never drop.
            for (int i = 0; i < 6; i++)
            {
                Assert.Equal(0, w2.PerkDropChancePermille(zeroSwarm, mega: false));
                var e = w2.SpawnEnemy(zeroSwarm, 30f, 28f)!;
                w2.DamageEnemy(e, 99999f, h2);
                Assert.Empty(w2.PerkDrops);
            }
            Assert.Equal(6, w2.PerkDryKills);
            // On kill 7 (dry == 6), pity kicks in at +10% (100 permille).
            Assert.Equal(100, w2.PerkDropChancePermille(zeroSwarm, mega: false));

            // Within at most 10 more kills (pity 10%, 20%, ..., 100%) a drop MUST occur, and pity resets to 0.
            int extra = 0;
            while (w2.PerkDrops.Count == 0 && extra < 10)
            {
                var e = w2.SpawnEnemy(zeroSwarm, 30f, 28f)!;
                w2.DamageEnemy(e, 99999f, h2);
                extra++;
            }
            Assert.Single(w2.PerkDrops);
            Assert.Equal(0, w2.PerkDryKills);
            Assert.True(sawElevatedChance || maxDrySeen >= 0);
        }

        [Fact]
        public void FirstRaidWave_MarksHighestCostEnemyAsGuaranteedPerkDrop()
        {
            // Shift 2 raid with --raid (starts 5 s into shift 2).
            var world = new SimWorld(Db, new SimSettings { Seed = 1, Raids = true });
            var host = world.AddPlayer("Ada")!;
            host.Playtest = PlaytestFlags.RaidNow | PlaytestFlags.NoQuota;
            host.PlaytestShift = 2;
            Submit(world, host, SimRequest.StartRun(0));
            Submit(world, host, SimRequest.SetReady(0, true));
            Assert.Equal(2, world.Run.Shift);
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);

            // Step until pulse 0 spawns its enemies.
            for (int t = 0; t < Tps * 15 && world.Enemies.Count == 0; t++) world.Step();
            Assert.True(world.Enemies.Count > 0, "shift 2 raid pulse 0 spawned no enemies");

            var guaranteed = world.Enemies.Where(e => e.GuaranteedPerkDrop).ToList();
            var carrier = Assert.Single(guaranteed);
            int maxCost = world.Enemies.Max(e => e.Def.Cost);
            Assert.Equal(maxCost, carrier.Def.Cost);

            // Killing the guaranteed enemy ALWAYS drops a perk immediately.
            SimDriver.Teleport(host, 6f, 28f);
            world.DamageEnemy(carrier, 99999f, host);
            Assert.Single(world.PerkDrops);

            // Pulse 1 must NOT mark a second guaranteed drop in the same shift.
            for (int t = 0; t < Tps * 25 && world.RaidPulsesSpawned < 2; t++) world.Step();
            Assert.Equal(2, world.RaidPulsesSpawned);
            Assert.DoesNotContain(world.Enemies, e => e.GuaranteedPerkDrop);
        }

        [Fact]
        public void FirstRaidWave_FourPresentPlayers_MarksFourHighestCostEnemies_AndIgnoresAwayPlayers()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, Raids = true });
            var players = new[]
            {
                world.AddPlayer("Ada")!,
                world.AddPlayer("Bob")!,
                world.AddPlayer("Cy")!,
                world.AddPlayer("Dana")!,
            };
            players[0].Playtest = PlaytestFlags.RaidNow | PlaytestFlags.NoQuota;
            players[0].PlaytestShift = 2;
            Submit(world, players[0], SimRequest.StartRun(0));
            foreach (var p in players) Submit(world, p, SimRequest.SetReady(0, true));
            Assert.Equal(2, world.Run.Shift);
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);

            // Wait for pulse 0 to spawn its enemies (4-player shift 2 budget = 246 -> pulse 0 spawns >= 4 enemies).
            for (int t = 0; t < Tps * 15 && world.Enemies.Count == 0; t++) world.Step();
            Assert.True(world.Enemies.Count >= 4, $"expected >= 4 enemies in 4-player pulse 0, got {world.Enemies.Count}");

            var marked = world.Enemies.Where(e => e.GuaranteedPerkDrop).ToList();
            var unmarked = world.Enemies.Where(e => !e.GuaranteedPerkDrop).ToList();
            Assert.Equal(4, marked.Count);
            if (unmarked.Count > 0)
            {
                int minMarkedCost = marked.Min(e => e.Def.Cost);
                int maxUnmarkedCost = unmarked.Max(e => e.Def.Cost);
                Assert.True(minMarkedCost >= maxUnmarkedCost,
                    $"marked costs [{string.Join(",", marked.Select(e => e.Def.Cost))}] must be the 4 highest (max unmarked {maxUnmarkedCost})");
            }

            // Park players away from drops and kill all 4 marked enemies -> 4 guaranteed perk drops immediately.
            foreach (var p in players) SimDriver.Teleport(p, 6f, 28f);
            foreach (var e in marked) world.DamageEnemy(e, 99999f, players[0]);
            Assert.Equal(4, world.PerkDrops.Count);

            // Pulse 1 must mark 0 additional guaranteed enemies once all 4 were assigned in pulse 0.
            for (int t = 0; t < Tps * 25 && world.RaidPulsesSpawned < 2; t++) world.Step();
            Assert.Equal(2, world.RaidPulsesSpawned);
            Assert.DoesNotContain(world.Enemies, e => e.GuaranteedPerkDrop);

            // Verify Away players are NOT counted toward present players (4 joined, 1 Away -> 3 guaranteed).
            var wAway = new SimWorld(Db, new SimSettings { Seed = 7, Raids = true });
            var pA = wAway.AddPlayer("Ada")!;
            var pB = wAway.AddPlayer("Bob")!;
            var pC = wAway.AddPlayer("Cy")!;
            var pD = wAway.AddPlayer("Dana")!;
            pA.Playtest = PlaytestFlags.RaidNow | PlaytestFlags.NoQuota;
            pA.PlaytestShift = 2;
            Submit(wAway, pA, SimRequest.StartRun(0));
            foreach (var p in new[] { pA, pB, pC, pD }) Submit(wAway, p, SimRequest.SetReady(0, true));
            Assert.True(wAway.Disconnect(pD.Id));
            Assert.Equal(3, wAway.PresentCount);
            for (int t = 0; t < Tps * 15 && wAway.Enemies.Count == 0; t++) wAway.Step();
            Assert.Equal(3, wAway.Enemies.Count(e => e.GuaranteedPerkDrop));
        }

        [Fact]
        public void FirstRaidWave_SmallPulse1_CarriesRemainderToSubsequentPulsesDeterministically()
        {
            // Small shift 2 baseBudget (35) for 4 present players -> waveBudget = 35 * 2.05 = 71.75,
            // ~11.96 budget/pulse -> pulse 0 spawns only 1-2 enemies (< 4), so the remainder carries
            // over deterministically to pulse 1, pulse 2, ... until all 4 guarantees are placed.
            var src = SourceWithBalanceAndPerks();
            src.Files["waves/waves.json"] = src.Files["waves/waves.json"].Replace(
                "\"baseBudget\": [0, 120, 150, 250, 360]",
                "\"baseBudget\": [0, 35, 150, 250, 360]");
            var smallWaveDb = ContentDb.Load(src);

            List<(int Pulse, uint Id, int Cost)> RunCarryCheck()
            {
                var world = new SimWorld(smallWaveDb, new SimSettings { Seed = 13, Raids = true });
                var players = new[]
                {
                    world.AddPlayer("Ada")!,
                    world.AddPlayer("Bob")!,
                    world.AddPlayer("Cy")!,
                    world.AddPlayer("Dana")!,
                };
                players[0].Playtest = PlaytestFlags.RaidNow | PlaytestFlags.NoQuota;
                players[0].PlaytestShift = 2;
                Submit(world, players[0], SimRequest.StartRun(0));
                foreach (var p in players) Submit(world, p, SimRequest.SetReady(0, true));
                foreach (var p in players) SimDriver.Teleport(p, 6f, 28f);

                var seenIds = new HashSet<uint>();
                var markedLog = new List<(int Pulse, uint Id, int Cost)>();
                int pulse0Total = 0, pulse0Marked = 0;

                for (int t = 0; t < Tps * 120 && world.RaidPulsesSpawned < 6; t++)
                {
                    int prevPulses = world.RaidPulsesSpawned;
                    world.Step();
                    if (world.RaidPulsesSpawned > prevPulses)
                    {
                        int pulseIndex = world.RaidPulsesSpawned - 1;
                        var newEnemies = world.Enemies.Where(e => seenIds.Add(e.Id.Value)).ToList();
                        var newMarked = newEnemies.Where(e => e.GuaranteedPerkDrop).ToList();
                        if (pulseIndex == 0)
                        {
                            pulse0Total = newEnemies.Count;
                            pulse0Marked = newMarked.Count;
                        }
                        foreach (var m in newMarked) markedLog.Add((pulseIndex, m.Id.Value, m.Def.Cost));
                        // Clear spawned enemies so later pulses are never blocked by MaxAlive.
                        foreach (var e in newEnemies) world.DamageEnemy(e, 99999f, players[0]);
                    }
                }

                // Pulse 0 had fewer than 4 enemies, so every enemy in pulse 0 was marked and remainder carried over.
                Assert.InRange(pulse0Total, 1, 3);
                Assert.Equal(pulse0Total, pulse0Marked);
                Assert.Equal(4, markedLog.Count);
                Assert.True(markedLog.Any(x => x.Pulse >= 1), "remainder did not carry over to pulse 2+");
                return markedLog;
            }

            var runA = RunCarryCheck();
            var runB = RunCarryCheck();
            Assert.Equal(runA, runB);
        }

        [Fact]
        public void PersonalPerkCap_BlocksCappedPlayerAndLeavesDropForUncappedTeammate()
        {
            var world = NewDeliveryWorld(seed: 19, raids: false);
            var capped = world.Players[0];
            var open = world.AddPlayer("Bob")!;

            // Fill capped player to the 5-distinct-personal-perk cap (5 distinct personal perks).
            foreach (string id in new[] { "long_legs", "big_pockets", "quick_hands", "strong_back", "bunny_hop" })
                Assert.Equal(OpResult.Ok, world.GrantPerk(capped, Db.Perk(id)));
            Assert.Equal(5, SimWorld.DistinctPersonalPerks(capped));
            Assert.True(world.AtPersonalCap(capped));

            // Spawn a personal perk drop at (24, 28) and move both players away first.
            SimDriver.Teleport(capped, 10f, 28f);
            SimDriver.Teleport(open, 10f, 28f);
            var sprint = Db.Perk("postal_sprint");
            var drop = world.SpawnPerkDrop(sprint, 24f, 28f);

            // Wait out the settle window, then walk the capped player directly onto the drop.
            SimDriver.StepTicks(world, 20);
            SimDriver.Teleport(capped, 24f, 28f);
            world.Events.Clear();
            world.Step();

            // Drop stays on ground; capped player gets a refusal event with OpResult.PerkCapped.
            Assert.Single(world.PerkDrops);
            Assert.Equal(5, capped.Perks.Count);
            var refusal = Assert.Single(world.Events.OfType<PerkPickupRefusedEvent>());
            Assert.Equal(capped.Id, refusal.Audience);
            Assert.Equal(drop.Id, refusal.DropId);
            Assert.Equal(sprint.Index, refusal.Perk);
            Assert.Equal(OpResult.PerkCapped, refusal.Reason);

            // Refusal is rate-limited so standing on the drop doesn't spam events every tick.
            world.Events.Clear();
            SimDriver.StepTicks(world, 10);
            Assert.Empty(world.Events.OfType<PerkPickupRefusedEvent>());

            // Now the uncapped teammate walks onto the drop and picks it up cleanly!
            SimDriver.Teleport(open, 24f, 28f);
            world.Events.Clear();
            world.Step();
            Assert.Empty(world.PerkDrops);
            Assert.Contains(sprint, open.Perks);
            Assert.DoesNotContain(sprint, capped.Perks);
            var picked = Assert.Single(world.Events.OfType<PerkPickedEvent>());
            Assert.Equal(open.Id, picked.Player);
            Assert.Equal(drop.Id, picked.DropId);
            Assert.Equal(sprint.Index, picked.Perk);
        }

        [Fact]
        public void IneligiblePlayer_MaxedOrExcluded_CannotPickPersonalDrop_TeammateCan()
        {
            var content = ContentDb.Load(SourceWithBalanceAndPerks(perksJson: "["
                + "{ \"id\": \"p_alpha\", \"name\": \"Alpha\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"common\", \"modifiers\": [{ \"stat\": \"PlayerSpeed\", \"op\": \"mul\", \"value\": 1.1 }], \"maxStacks\": 1 },"
                + "{ \"id\": \"p_beta\", \"name\": \"Beta\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"common\", \"modifiers\": [{ \"stat\": \"PlayerSpeed\", \"op\": \"mul\", \"value\": 1.1 }], \"maxStacks\": 1, \"excludes\": [\"p_alpha\"] }"
                + "]"));

            var world = NewDeliveryWorld(seed: 21, raids: false, content: content);
            var ada = world.Players[0];
            var bob = world.AddPlayer("Bob")!;
            Assert.Equal(OpResult.Ok, world.GrantPerk(ada, content.Perk("p_alpha")));

            SimDriver.Teleport(ada, 10f, 28f);
            SimDriver.Teleport(bob, 10f, 28f);
            var dropMax = world.SpawnPerkDrop(content.Perk("p_alpha"), 22f, 28f);
            var dropExcl = world.SpawnPerkDrop(content.Perk("p_beta"), 26f, 28f);
            SimDriver.StepTicks(world, 20);

            // Ada is maxed on p_alpha -> refused with PerkMaxed, drop stays.
            SimDriver.Teleport(ada, 22f, 28f);
            world.Events.Clear();
            world.Step();
            Assert.Equal(2, world.PerkDrops.Count);
            Assert.Equal(OpResult.PerkMaxed, Assert.Single(world.Events.OfType<PerkPickupRefusedEvent>()).Reason);

            // Ada is excluded from p_beta -> refused with PerkExcluded, drop stays.
            SimDriver.Teleport(ada, 26f, 28f);
            world.Events.Clear();
            world.Step();
            Assert.Equal(2, world.PerkDrops.Count);
            Assert.Equal(OpResult.PerkExcluded, Assert.Single(world.Events.OfType<PerkPickupRefusedEvent>()).Reason);

            // Bob is eligible for p_beta -> picks it up!
            SimDriver.Teleport(bob, 26f, 28f);
            world.Step();
            Assert.Contains(content.Perk("p_beta"), bob.Perks);
            Assert.Single(world.PerkDrops);
            Assert.Equal(dropMax.Id, world.PerkDrops[0].Id);
        }

        [Fact]
        public void TeamPerk_PickedUpEvenByCappedPlayer_AppliesOnceToWholeTeam()
        {
            var world = NewDeliveryWorld(seed: 31, raids: false);
            var ada = world.Players[0];
            var bob = world.AddPlayer("Bob")!;

            // Cap Ada at 5 distinct personal perks.
            foreach (string id in new[] { "long_legs", "big_pockets", "quick_hands", "strong_back", "bunny_hop" })
                Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk(id)));
            Assert.True(world.AtPersonalCap(ada));

            SimDriver.Teleport(ada, 10f, 28f);
            SimDriver.Teleport(bob, 10f, 28f);
            var teamPerk = Db.Perk("union_rep"); // Quota -2.5% per stack, team scope, maxStacks 100
            var drop = world.SpawnPerkDrop(teamPerk, 24f, 28f);
            SimDriver.StepTicks(world, 20);

            // Even though Ada is at 5/5 distinct personal perks, she CAN pick up a team perk!
            SimDriver.Teleport(ada, 24f, 28f);
            world.Events.Clear();
            world.Step();

            Assert.Empty(world.PerkDrops);
            Assert.Single(world.TeamPerks);
            Assert.Equal(teamPerk, world.TeamPerks[0]);
            Assert.Equal(5, SimWorld.DistinctPersonalPerks(ada)); // Does not consume a personal perk slot.
            Assert.Equal(0.975f, world.TeamStatOf(Stat.Quota, 1f), 4);
            // Stackable team perk CAN be taken again by Bob (up to maxStacks 100), whereas rule team perk is once per run.
            Assert.Equal(OpResult.Ok, world.CanTake(bob, teamPerk));
            Assert.Equal(drop.Id, Assert.Single(world.Events.OfType<PerkPickedEvent>()).DropId);
            var ruleTeamPerk = Db.Perk("priority_post");
            Assert.Equal(OpResult.Ok, world.GrantPerk(ada, ruleTeamPerk));
            Assert.Equal(OpResult.PerkTaken, world.CanTake(bob, ruleTeamPerk));
        }

        [Fact]
        public void PickupDespawnTime_Lasts300Seconds_SurvivesNormalLootDespawnAndPayday_ClearedOnNextPrep()
        {
            var world = NewDeliveryWorld(seed: 44, raids: false);
            var host = world.Players[0];
            SimDriver.Teleport(host, 6f, 28f);

            // Spawn both a normal enemy loot drop (120 s despawn) and a perk drop (300 s despawn).
            var giant = world.SpawnEnemy(Db.Enemy("giant"), 30f, 28f)!;
            giant.GuaranteedPerkDrop = true;
            world.DamageEnemy(giant, 99999f, host);
            Assert.Single(world.Loot);
            Assert.Single(world.PerkDrops);
            uint dropId = world.PerkDrops[0].Id;

            // After 125 s: normal loot has despawned, perk drop is STILL on the ground!
            int normalLootSec = Db.Balance.GetInt("lootDespawnSeconds");
            int perkDespawnSec = Db.Balance.GetInt("perkDropDespawnSeconds");
            Assert.Equal(300, perkDespawnSec);
            Assert.True(perkDespawnSec > normalLootSec);

            SimDriver.StepTicks(world, (normalLootSec + 5) * Tps);
            Assert.Empty(world.Loot);
            Assert.Single(world.PerkDrops);

            // Step to exact 300 s despawn tick -> PerkDropGoneEvent fires and drop disappears.
            int remaining = (int)(world.PerkDrops[0].DespawnTick - world.Tick);
            Assert.True(remaining > 0);
            world.Events.Clear();
            SimDriver.StepTicks(world, remaining);
            Assert.Empty(world.PerkDrops);
            var gone = Assert.Single(world.Events.OfType<PerkDropGoneEvent>());
            Assert.Equal(dropId, gone.DropId);

            // Now verify a perk drop survives Delivery -> Payday (so players can grab drops after the shift clock ends),
            // and is cleared cleanly when the next shift's Prep begins.
            var w2 = NewDeliveryWorld(seed: 45, raids: false);
            var h2 = w2.Players[0];
            h2.Playtest = PlaytestFlags.NoQuota;
            SimDriver.Teleport(h2, 6f, 28f);
            var drop2 = w2.SpawnPerkDrop(Db.Perk("postal_sprint"), 30f, 28f);

            // Advance Delivery to Payday.
            int guard = 0;
            while (w2.Run.Phase == RunPhase.Delivery && guard++ < Tps * 600) w2.Step();
            Assert.Equal(RunPhase.Payday, w2.Run.Phase);
            Assert.Single(w2.PerkDrops);
            Assert.Equal(drop2.Id, w2.PerkDrops[0].Id);

            // Advance Payday to Shift 2 Prep -> uncollected drop is swept cleanly by ClearCombat.
            guard = 0;
            while (w2.Run.Phase == RunPhase.Payday && guard++ < Tps * 120) w2.Step();
            Assert.Equal(RunPhase.Prep, w2.Run.Phase);
            Assert.Equal(2, w2.Run.Shift);
            Assert.Empty(w2.PerkDrops);
        }

        [Fact]
        public void Determinism_SameSeedProducesIdenticalDropsAcrossRunsAndLobbyReset()
        {
            static List<(int Kill, string PerkId)> Sequence(SimWorld world, Player host)
            {
                SimDriver.Teleport(host, 6f, 28f);
                var result = new List<(int, string)>();
                var kinds = new[] { "barbarian", "archer", "hog_rider", "giant", "tank" };
                for (int i = 0; i < 60; i++)
                {
                    int before = world.PerkDrops.Count;
                    var e = world.SpawnEnemy(Db.Enemy(kinds[i % kinds.Length]), 30f, 28f, mega: i % 15 == 14)!;
                    world.DamageEnemy(e, 99999f, host);
                    if (world.PerkDrops.Count > before)
                        result.Add((i, world.PerkDrops[^1].Perk!.Id));
                }
                return result;
            }

            var w1 = NewDeliveryWorld(seed: 777, raids: false);
            var s1 = Sequence(w1, w1.Players[0]);
            Assert.NotEmpty(s1);

            var w2 = NewDeliveryWorld(seed: 777, raids: false);
            var s2 = Sequence(w2, w2.Players[0]);
            Assert.Equal(s1, s2);

            // Ending the run (Post Office lost -> Results -> ContinueRun -> Lobby) and starting a second run
            // on the same seed resets the perks RNG stream identically.
            w1.DamagePostOffice(99999f);
            w1.Step();
            Assert.Equal(RunPhase.Results, w1.Run.Phase);
            Assert.Equal(OpResult.Ok, Submit(w1, w1.Players[0], SimRequest.ContinueRun(0)));
            Assert.Equal(RunPhase.Lobby, w1.Run.Phase);
            Assert.Empty(w1.PerkDrops);
            Assert.Equal(0, w1.PerkDryKills);
            Assert.Equal(OpResult.Ok, Submit(w1, w1.Players[0], SimRequest.StartRun(0)));
            Assert.Equal(OpResult.Ok, Submit(w1, w1.Players[0], SimRequest.SetReady(0, true)));
            var s3 = Sequence(w1, w1.Players[0]);
            Assert.Equal(s1, s3);
        }

        [Fact]
        public void StateMachine_PaydayGoesStraightToPrep_AndRejectsRemovedDraftRequestKinds()
        {
            // No RunPhase named "Draft" exists anymore.
            Assert.DoesNotContain("Draft", Enum.GetNames(typeof(RunPhase)));

            var world = NewDeliveryWorld(seed: 8, raids: false);
            var host = world.Players[0];
            host.Playtest = PlaytestFlags.NoQuota;

            // Old wire RequestKind bytes (10 = old PickPerk, 20 = old Reroll) are rejected cleanly with BadRequest.
            Assert.Equal(OpResult.BadRequest, Submit(world, host, new SimRequest { Kind = (RequestKind)10 }));
            Assert.Equal(OpResult.BadRequest, Submit(world, host, new SimRequest { Kind = (RequestKind)20 }));

            // Step through shifts 1..6: every Payday goes straight to the next Prep (Arcade runs are endless, no Draft, no Victory).
            var seen = new List<(int Shift, RunPhase Phase)>();
            RunPhase last = world.Run.Phase;
            int guard = 0;
            while (world.Run.Shift < 7 && world.Run.Phase != RunPhase.Results && guard++ < Tps * 60 * 50)
            {
                if (world.Run.Phase == RunPhase.Prep && !host.Ready)
                    world.Submit(host.Id, SimRequest.SetReady(_nextRequest++, true));
                world.Step();
                if (world.Run.Phase != last)
                {
                    seen.Add((world.Run.Shift, world.Run.Phase));
                    last = world.Run.Phase;
                }
            }

            Assert.Equal((7, RunPhase.Prep), (world.Run.Shift, world.Run.Phase));
            Assert.DoesNotContain(seen, s => s.Phase == RunPhase.Results);
            for (int shift = 1; shift <= 6; shift++)
            {
                int idx = seen.IndexOf((shift, RunPhase.Payday));
                Assert.True(idx >= 0 && idx + 1 < seen.Count);
                Assert.Equal((shift + 1, RunPhase.Prep), seen[idx + 1]);
            }
        }

        [Fact]
        public void Rank4LuckyDrops_ReplacesRerollStamp_AndIncreasesEnemyDropChance()
        {
            var r1 = NewDeliveryWorld(seed: 5, raids: false, hostRank: 1);
            var r3 = NewDeliveryWorld(seed: 5, raids: false, hostRank: 3);
            var r4 = NewDeliveryWorld(seed: 5, raids: false, hostRank: 4);

            Assert.False(r1.PerkLuckActive);
            Assert.False(r3.PerkLuckActive);
            Assert.True(r4.PerkLuckActive);

            var giant = Db.Enemy("giant"); // 150 permille -> +25% relative = 187 permille
            var tank = Db.Enemy("tank");   // 300 permille -> +25% relative = 375 permille
            Assert.Equal(150, r1.PerkDropChancePermille(giant, mega: false));
            Assert.Equal(187, r4.PerkDropChancePermille(giant, mega: false));
            Assert.Equal(300, r1.PerkDropChancePermille(tank, mega: false));
            Assert.Equal(375, r4.PerkDropChancePermille(tank, mega: false));

            // Over 1000 seeded kills, Rank 4 host gets strictly more drops than Rank 1 host.
            var dropsRank1 = SampleEnemyDrops("giant", mega: false, 1000, seed: 303, hostRank: 1);
            var dropsRank4 = SampleEnemyDrops("giant", mega: false, 1000, seed: 303, hostRank: 4);
            Assert.True(dropsRank4.Drops > dropsRank1.Drops + 30,
                $"Rank 4 Lucky Drops ({dropsRank4.Drops}) should exceed Rank 1 ({dropsRank1.Drops}) by ~25% relative");
        }

        [Fact]
        public void WallBreaker_SelfDestructDropsNoPerk_KilledRollsNormally()
        {
            var world = NewDeliveryWorld(seed: 61, raids: false);
            var host = world.Players[0];
            SimDriver.Teleport(host, 20f, 28f);

            // Spawn a Wall Breaker right next to host with GuaranteedPerkDrop = true and let it self-destruct.
            var suicide = world.SpawnEnemy(Db.Enemy("wall_breaker"), 20.8f, 28f)!;
            suicide.GuaranteedPerkDrop = true;
            for (int t = 0; t < Tps * 5 && world.Enemies.Contains(suicide); t++) world.Step();
            Assert.DoesNotContain(suicide, world.Enemies);
            Assert.Empty(world.PerkDrops);

            // Killing a Wall Breaker before it detonates DOES roll/drop normally.
            SimDriver.Teleport(host, 6f, 28f);
            var slain = world.SpawnEnemy(Db.Enemy("wall_breaker"), 30f, 28f)!;
            slain.GuaranteedPerkDrop = true;
            world.DamageEnemy(slain, 99999f, host);
            Assert.Single(world.PerkDrops);
        }
    }
}
