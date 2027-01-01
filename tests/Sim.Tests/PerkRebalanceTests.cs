using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Story ML-51 — Perk rebalance (100 maxStacks, 1/10 per-stack strength, diminishing returns &amp;
    /// hard clamps in stat computation, team perk stacking, on-ground exclusion only at max, distinct
    /// 5-personal-perk cap, chooser eligibility at max, pity behaviour, and 0 B/tick steady-state alloc).
    /// </summary>
    public class PerkRebalanceTests
    {
        private static ContentDb Db => TestContent.Db;

        private static SimWorld NewDeliveryWorld(
            uint seed = 51,
            bool perkChoice = false,
            int hostRank = 20,
            int playerCount = 1,
            ContentDb? content = null,
            IReadOnlyList<string>? forcedPerks = null)
        {
            var world = new SimWorld(content ?? Db, new SimSettings
            {
                Seed = seed,
                Raids = false,
                PerkChoice = perkChoice,
                ForcedPerks = forcedPerks,
            });
            var host = world.AddPlayer("Ada")!;
            world.SetRank(host, hostRank);
            for (int i = 1; i < playerCount; i++)
                world.AddPlayer(i == 1 ? "Bob" : $"P{i + 1}");

            world.Submit(host.Id, SimRequest.StartRun(1));
            world.Step();
            uint req = 2;
            foreach (var p in world.Players)
                world.Submit(p.Id, SimRequest.SetReady(req++, true));
            world.Step();
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            return world;
        }

        private static float ApplyN(PerkDef perk, Stat stat, float baseValue, int stacks)
        {
            var sheet = new StatSheet();
            for (int i = 0; i < stacks; i++) sheet.Apply(perk);
            return sheet.Resolve(stat, baseValue);
        }

        private static MemoryContentSource SourceWithCustomPerks(string perksJson)
        {
            string root = DirectoryContentSource.FindContentRoot(AppContext.BaseDirectory)!;
            var source = new MemoryContentSource();
            foreach (string file in Directory.GetFiles(root, "*.json", SearchOption.AllDirectories))
                source.Files[Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')] = File.ReadAllText(file);
            foreach (string key in source.Files.Keys.Where(k => k.StartsWith("perks/", StringComparison.Ordinal)).ToList())
                source.Files.Remove(key);
            source.Files["perks/perks.json"] = perksJson;
            return source;
        }

        [Fact]
        public void StackingMath_AtOneFourAndHundredStacks_MatchesRepresentativeStatTypes()
        {
            // 1. Upward multiplicative speed/throughput stats: a quarter of the old full strength at 1 stack, all of it at 4, DR-bounded at 100.
            Assert.Equal(1.03f, ApplyN(Db.Perk("long_legs"), Stat.PlayerSpeed, 1f, 1), 4);
            Assert.Equal(1.12f, ApplyN(Db.Perk("long_legs"), Stat.PlayerSpeed, 1f, 4), 4);
            Assert.Equal(2.1094f, ApplyN(Db.Perk("long_legs"), Stat.PlayerSpeed, 1f, 100), 3);

            Assert.Equal(1.1f, ApplyN(Db.Perk("bike_courier"), Stat.BikeSpeed, 1f, 1), 4);
            Assert.Equal(1.4f, ApplyN(Db.Perk("bike_courier"), Stat.BikeSpeed, 1f, 4), 4);
            Assert.Equal(2.3869f, ApplyN(Db.Perk("bike_courier"), Stat.BikeSpeed, 1f, 100), 3);

            Assert.Equal(1.125f, ApplyN(Db.Perk("express_lane"), Stat.BeltSpeed, 1f, 1), 4);
            Assert.Equal(1.5f, ApplyN(Db.Perk("express_lane"), Stat.BeltSpeed, 1f, 4), 4);
            Assert.Equal(3.569f, ApplyN(Db.Perk("express_lane"), Stat.BeltSpeed, 1f, 100), 3);

            Assert.Equal(1.25f, ApplyN(Db.Perk("greased_inserters"), Stat.InserterRate, 1f, 1), 4);
            Assert.Equal(2.0f, ApplyN(Db.Perk("greased_inserters"), Stat.InserterRate, 1f, 4), 4);
            Assert.Equal(4.6667f, ApplyN(Db.Perk("greased_inserters"), Stat.InserterRate, 1f, 100), 3);

            Assert.Equal(1.25f, ApplyN(Db.Perk("postmasters_eye"), Stat.SorterThroughput, 1f, 1), 4);
            Assert.Equal(2.0f, ApplyN(Db.Perk("postmasters_eye"), Stat.SorterThroughput, 1f, 4), 4);
            Assert.Equal(4.6667f, ApplyN(Db.Perk("postmasters_eye"), Stat.SorterThroughput, 1f, 100), 3);

            // 2. Upward economy / combat / storage multipliers.
            Assert.Equal(1.0625f, ApplyN(Db.Perk("stamp_collector"), Stat.PaperMailValue, 1f, 1), 4);
            Assert.Equal(1.25f, ApplyN(Db.Perk("stamp_collector"), Stat.PaperMailValue, 1f, 4), 4);
            Assert.Equal(3.1357f, ApplyN(Db.Perk("stamp_collector"), Stat.PaperMailValue, 1f, 100), 3);

            Assert.Equal(1.125f, ApplyN(Db.Perk("bulk_depot"), Stat.StorageRows, 1f, 1), 4);
            Assert.Equal(1.5f, ApplyN(Db.Perk("bulk_depot"), Stat.StorageRows, 1f, 4), 4);
            Assert.Equal(1.98f, ApplyN(Db.Perk("bulk_depot"), Stat.StorageRows, 1f, 100), 3);

            Assert.Equal(1.25f, ApplyN(Db.Perk("bulk_mailer"), Stat.PaperMailStack, 1f, 1), 4);
            Assert.Equal(2.0f, ApplyN(Db.Perk("bulk_mailer"), Stat.PaperMailStack, 1f, 4), 4);
            Assert.Equal(4.6667f, ApplyN(Db.Perk("bulk_mailer"), Stat.PaperMailStack, 1f, 100), 3);

            Assert.Equal(1.0375f, ApplyN(Db.Perk("second_district"), Stat.SpawnValue, 1f, 1), 4);
            Assert.Equal(1.15f, ApplyN(Db.Perk("second_district"), Stat.SpawnValue, 1f, 4), 4);
            Assert.Equal(2.1318f, ApplyN(Db.Perk("second_district"), Stat.SpawnValue, 1f, 100), 3);

            Assert.Equal(1.125f, ApplyN(Db.Perk("union_muscle"), Stat.MeleeDamage, 1f, 1), 4);
            Assert.Equal(1.5f, ApplyN(Db.Perk("union_muscle"), Stat.MeleeDamage, 1f, 4), 4);
            Assert.Equal(4.2097f, ApplyN(Db.Perk("union_muscle"), Stat.MeleeDamage, 1f, 100), 3);

            Assert.Equal(1.25f, ApplyN(Db.Perk("union_muscle"), Stat.MeleeKnockback, 1f, 1), 4);
            Assert.Equal(2.0f, ApplyN(Db.Perk("union_muscle"), Stat.MeleeKnockback, 1f, 4), 4);
            Assert.Equal(3.4118f, ApplyN(Db.Perk("union_muscle"), Stat.MeleeKnockback, 1f, 100), 3);

            Assert.Equal(1.1f, ApplyN(Db.Perk("reinforced"), Stat.ConstructHp, 1f, 1), 4);
            Assert.Equal(1.4f, ApplyN(Db.Perk("reinforced"), Stat.ConstructHp, 1f, 4), 4);
            Assert.Equal(4.0182f, ApplyN(Db.Perk("reinforced"), Stat.ConstructHp, 1f, 100), 3);

            Assert.Equal(1.05f, ApplyN(Db.Perk("hot_barrels"), Stat.TurretDamage, 1f, 1), 4);
            Assert.Equal(1.5f, ApplyN(Db.Perk("hot_barrels"), Stat.TurretDamage, 1f, 10), 4);
            Assert.Equal(3.4688f, ApplyN(Db.Perk("hot_barrels"), Stat.TurretDamage, 1f, 100), 3);

            // 3. Downward reduction multipliers (never approach 0 / 100% reduction).
            Assert.Equal(0.875f, ApplyN(Db.Perk("quick_hands"), Stat.InsertHold, 1f, 1), 4);
            Assert.Equal(0.5f, ApplyN(Db.Perk("quick_hands"), Stat.InsertHold, 1f, 4), 4);
            Assert.Equal(0.3033f, ApplyN(Db.Perk("quick_hands"), Stat.InsertHold, 1f, 100), 4);

            Assert.Equal(0.875f, ApplyN(Db.Perk("strong_back"), Stat.WeightPenalty, 1f, 1), 4);
            Assert.Equal(0.5f, ApplyN(Db.Perk("strong_back"), Stat.WeightPenalty, 1f, 4), 4);
            Assert.Equal(0.1599f, ApplyN(Db.Perk("strong_back"), Stat.WeightPenalty, 1f, 100), 3);

            Assert.Equal(0.975f, ApplyN(Db.Perk("union_rep"), Stat.Quota, 1f, 1), 4);
            Assert.Equal(0.9f, ApplyN(Db.Perk("union_rep"), Stat.Quota, 1f, 4), 4);
            Assert.Equal(0.5571f, ApplyN(Db.Perk("union_rep"), Stat.Quota, 1f, 100), 3);

            Assert.Equal(0.875f, ApplyN(Db.Perk("fragile_handling"), Stat.MisdeliveryPenalty, 1f, 1), 4);
            Assert.Equal(0.5f, ApplyN(Db.Perk("fragile_handling"), Stat.MisdeliveryPenalty, 1f, 4), 4);
            Assert.Equal(0.1599f, ApplyN(Db.Perk("fragile_handling"), Stat.MisdeliveryPenalty, 1f, 100), 3);

            Assert.Equal(0.875f, ApplyN(Db.Perk("fragile_handling"), Stat.MisdeliveryComplaint, 1f, 1), 4);
            Assert.Equal(0.5f, ApplyN(Db.Perk("fragile_handling"), Stat.MisdeliveryComplaint, 1f, 4), 4);
            Assert.Equal(0.1599f, ApplyN(Db.Perk("fragile_handling"), Stat.MisdeliveryComplaint, 1f, 100), 3);

            // 4. Additive diminishing-returns stats.
            Assert.Equal(0.075f, ApplyN(Db.Perk("postal_sprint"), Stat.DeliveryBoost, 0f, 1), 4);
            Assert.Equal(0.3f, ApplyN(Db.Perk("postal_sprint"), Stat.DeliveryBoost, 0f, 4), 4);
            Assert.Equal(0.8538f, ApplyN(Db.Perk("postal_sprint"), Stat.DeliveryBoost, 0f, 100), 3);

            Assert.Equal(1.0f, ApplyN(Db.Perk("postal_sprint"), Stat.DeliveryBoostSeconds, 0f, 1), 4);
            Assert.Equal(4.0f, ApplyN(Db.Perk("postal_sprint"), Stat.DeliveryBoostSeconds, 0f, 4), 4);
            Assert.Equal(11.3846f, ApplyN(Db.Perk("postal_sprint"), Stat.DeliveryBoostSeconds, 0f, 100), 3);

            Assert.Equal(20.0f, ApplyN(Db.Perk("early_warning"), Stat.RaidWarningSeconds, 15f, 1), 4);
            Assert.Equal(35.0f, ApplyN(Db.Perk("early_warning"), Stat.RaidWarningSeconds, 15f, 4), 4);
            Assert.Equal(58.7624f, ApplyN(Db.Perk("early_warning"), Stat.RaidWarningSeconds, 15f, 100), 3);

            // 5. Hard-clamped integer row/shift/slot stats.
            Assert.Equal(0.25f, ApplyN(Db.Perk("big_pockets"), Stat.InventoryRows, 0f, 1), 4);
            Assert.Equal(1.0f, ApplyN(Db.Perk("big_pockets"), Stat.InventoryRows, 0f, 4), 4);
            Assert.Equal(4.0f, ApplyN(Db.Perk("big_pockets"), Stat.InventoryRows, 0f, 100), 4);
            Assert.Equal(0, StatCurves.FloorInt(ApplyN(Db.Perk("big_pockets"), Stat.InventoryRows, 0f, 1)));
            Assert.Equal(1, StatCurves.FloorInt(ApplyN(Db.Perk("big_pockets"), Stat.InventoryRows, 0f, 4)));
            Assert.Equal(4, StatCurves.FloorInt(ApplyN(Db.Perk("big_pockets"), Stat.InventoryRows, 0f, 100)));

            Assert.Equal(0.25f, ApplyN(Db.Perk("bike_courier"), Stat.BikeCargoRows, 0f, 1), 4);
            Assert.Equal(1.0f, ApplyN(Db.Perk("bike_courier"), Stat.BikeCargoRows, 0f, 4), 4);
            Assert.Equal(4.0f, ApplyN(Db.Perk("bike_courier"), Stat.BikeCargoRows, 0f, 100), 4);

            Assert.Equal(0.25f, ApplyN(Db.Perk("second_district"), Stat.DistrictsEarly, 0f, 1), 4);
            Assert.Equal(1.0f, ApplyN(Db.Perk("second_district"), Stat.DistrictsEarly, 0f, 4), 4);
            Assert.Equal(4.0f, ApplyN(Db.Perk("second_district"), Stat.DistrictsEarly, 0f, 100), 4);

            Assert.Equal(3.0f, ApplyN(Db.Perk("postmasters_eye"), Stat.SorterFilterSlots, 1f, 1), 4);
            Assert.Equal(3.0f, ApplyN(Db.Perk("postmasters_eye"), Stat.SorterFilterSlots, 1f, 100), 4);

            // 6. Rule / unlock perks stay maxStacks == 1 with their full current effect.
            string[] rulePerks =
            {
                "bunny_hop", "second_wind", "local_knowledge", "extra_labels", "presort",
                "shared_build", "forecast_desk", "grace_period", "priority_post", "insured",
            };
            foreach (string id in rulePerks) Assert.Equal(1, Db.Perk(id).MaxStacks);
            foreach (var p in Db.Perks.Where(p => !rulePerks.Contains(p.Id)))
                Assert.Equal(100, p.MaxStacks);
        }

        [Fact]
        public void AllClampsAndCurves_AreMonotonicAndNeverCrossBounds_UpToAndPast100Stacks()
        {
            // Every upward C¹ soft-cap stat: strictly increasing 0..100, strictly below asymptote even at 500 stacks.
            var upward = new (string PerkId, Stat Stat, float Cap)[]
            {
                ("long_legs", Stat.PlayerSpeed, 2.50f),
                ("bike_courier", Stat.BikeSpeed, 2.50f),
                ("express_lane", Stat.BeltSpeed, 4.00f),
                ("greased_inserters", Stat.InserterRate, 5.00f),
                ("bulk_depot", Stat.StorageRows, 2.00f),
                ("postmasters_eye", Stat.SorterThroughput, 5.00f),
                ("stamp_collector", Stat.PaperMailValue, 4.00f),
                ("bulk_mailer", Stat.PaperMailStack, 5.00f),
                ("second_district", Stat.SpawnValue, 2.50f),
                ("union_muscle", Stat.MeleeDamage, 5.00f),
                ("union_muscle", Stat.MeleeKnockback, 3.50f),
                ("reinforced", Stat.ConstructHp, 5.00f),
                ("hot_barrels", Stat.TurretDamage, 5.00f),
            };
            foreach (var (perkId, stat, cap) in upward)
            {
                var perk = Db.Perk(perkId);
                var sheet = new StatSheet();
                float prev = sheet.Resolve(stat, 1f);
                Assert.Equal(1f, prev);
                for (int n = 1; n <= 100; n++)
                {
                    sheet.Apply(perk);
                    float cur = sheet.Resolve(stat, 1f);
                    Assert.True(float.IsFinite(cur), $"{stat} non-finite at n={n}");
                    Assert.True(cur > prev, $"{stat} not strictly increasing at n={n}: {prev} -> {cur}");
                    Assert.True(cur < cap, $"{stat} crossed cap {cap} at n={n}: {cur}");
                    prev = cur;
                }
                for (int n = 101; n <= 500; n++) sheet.Apply(perk);
                float extreme = sheet.Resolve(stat, 1f);
                Assert.True(float.IsFinite(extreme) && extreme >= prev && extreme <= cap,
                    $"{stat} at 500 stacks out of bounds: {extreme} (cap {cap})");
            }

            // Every downward C¹ soft-cap stat: strictly decreasing 0..100, strictly above floor even at 500 stacks.
            var downward = new (string PerkId, Stat Stat, float Floor)[]
            {
                ("quick_hands", Stat.InsertHold, 0.30f),
                ("strong_back", Stat.WeightPenalty, 0.15f),
                ("union_rep", Stat.Quota, 0.50f),
                ("fragile_handling", Stat.MisdeliveryPenalty, 0.15f),
                ("fragile_handling", Stat.MisdeliveryComplaint, 0.15f),
            };
            foreach (var (perkId, stat, floor) in downward)
            {
                var perk = Db.Perk(perkId);
                var sheet = new StatSheet();
                float prev = sheet.Resolve(stat, 1f);
                Assert.Equal(1f, prev);
                for (int n = 1; n <= 100; n++)
                {
                    sheet.Apply(perk);
                    float cur = sheet.Resolve(stat, 1f);
                    Assert.True(float.IsFinite(cur), $"{stat} non-finite at n={n}");
                    Assert.True(cur < prev, $"{stat} not strictly decreasing at n={n}: {prev} -> {cur}");
                    Assert.True(cur > floor, $"{stat} crossed floor {floor} at n={n}: {cur}");
                    prev = cur;
                }
                for (int n = 101; n <= 500; n++) sheet.Apply(perk);
                float extreme = sheet.Resolve(stat, 1f);
                Assert.True(float.IsFinite(extreme) && extreme <= prev && extreme >= floor,
                    $"{stat} at 500 stacks out of bounds: {extreme} (floor {floor})");
            }

            // Additive C¹ soft-cap stats: strictly increasing 0..100, strictly below asymptote.
            var additive = new (string PerkId, Stat Stat, float BaseVal, float MaxVal)[]
            {
                ("postal_sprint", Stat.DeliveryBoost, 0f, 0.90f),
                ("postal_sprint", Stat.DeliveryBoostSeconds, 0f, 12.0f),
                ("early_warning", Stat.RaidWarningSeconds, 15f, 60.0f),
            };
            foreach (var (perkId, stat, baseVal, maxVal) in additive)
            {
                var perk = Db.Perk(perkId);
                var sheet = new StatSheet();
                float prev = sheet.Resolve(stat, baseVal);
                for (int n = 1; n <= 100; n++)
                {
                    sheet.Apply(perk);
                    float cur = sheet.Resolve(stat, baseVal);
                    Assert.True(float.IsFinite(cur) && cur > prev && cur < maxVal,
                        $"{stat} invalid at n={n}: prev={prev}, cur={cur}, max={maxVal}");
                    prev = cur;
                }
                for (int n = 101; n <= 500; n++) sheet.Apply(perk);
                float extreme = sheet.Resolve(stat, baseVal);
                Assert.True(float.IsFinite(extreme) && extreme >= prev && extreme <= maxVal);
            }

            // Hard-clamped integer / ratio / floor stats: non-decreasing (or floored), never crossing bounds.
            var hardCapped = new (string PerkId, Stat Stat, float BaseVal, float MinVal, float MaxVal)[]
            {
                ("big_pockets", Stat.InventoryRows, 0f, 0f, 4f),
                ("bike_courier", Stat.BikeCargoRows, 0f, 0f, 4f),
                ("second_district", Stat.DistrictsEarly, 0f, 0f, 4f),
                ("postmasters_eye", Stat.SorterFilterSlots, 1f, 1f, 3f),
                ("bunny_hop", Stat.AirJumps, 0f, 0f, 1f),
                ("grace_period", Stat.LateValueRatio, 0.5f, 0f, 1f),
            };
            foreach (var (perkId, stat, baseVal, minVal, maxVal) in hardCapped)
            {
                var perk = Db.Perk(perkId);
                var sheet = new StatSheet();
                float prev = sheet.Resolve(stat, baseVal);
                for (int n = 1; n <= 100; n++)
                {
                    sheet.Apply(perk);
                    float cur = sheet.Resolve(stat, baseVal);
                    Assert.True(cur >= prev && cur >= minVal && cur <= maxVal,
                        $"{stat} out of bounds at n={n}: {cur} not in [{minVal}, {maxVal}]");
                    prev = cur;
                }
                Assert.Equal(maxVal, prev);
            }

            // RespawnSeconds hard floor (>= 1 s) even if a custom modifier tries to zero it out.
            var zeroRespawn = new StatSheet();
            zeroRespawn.Apply(new[] { new StatModifier(Stat.RespawnSeconds, ModifierOp.Mul, 0f) });
            Assert.Equal(1f, zeroRespawn.Resolve(Stat.RespawnSeconds, 10f));

            // Combined player speed (100x Long Legs + 100x Postal Sprint) stays capped at MaxCombinedPlayerSpeedMult (3.0x).
            var world = NewDeliveryWorld(seed: 52);
            var p = world.Players[0];
            for (int i = 0; i < 100; i++)
            {
                Assert.Equal(OpResult.Ok, world.GrantPerk(p, Db.Perk("long_legs")));
                Assert.Equal(OpResult.Ok, world.GrantPerk(p, Db.Perk("postal_sprint")));
            }
            var dest = world.Map.Destinations[0];
            var mail = TestContent.Mail("letter", dest.Address, 990001, world.Run.Shift);
            Assert.True(world.Give(p.Hotbar, ItemStack.OfMail(mail)));
            SimDriver.Teleport(p, dest.MailboxX, dest.MailboxZ);
            SimDriver.StepTicks(world, 15);
            var entry = p.Hotbar.Entries.Single();
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, p, SimRequest.Deliver(0, p.Hotbar.Id, entry.EntryId, dest.Id), keepEvents: true));
            Assert.True(p.BoostUntilTick > world.Tick);
            Assert.InRange(p.SpeedMult, 2.5f, StatCurves.MaxCombinedPlayerSpeedMult);
        }

        [Fact]
        public void TeamStacking_StacksToMax_AndGroundExclusionAppliesOnlyWhenMaxedCountingGround()
        {
            // Custom 2-perk pool: one stackable team perk (maxStacks = 3) and one rule team perk (maxStacks = 1).
            var db = ContentDb.Load(SourceWithCustomPerks("["
                + "{ \"id\": \"team_stackable\", \"name\": \"Team Stack\", \"description\": \"-\", \"category\": \"postal\", \"scope\": \"team\", \"rarity\": \"common\", \"modifiers\": [{ \"stat\": \"PaperMailValue\", \"op\": \"mul\", \"value\": 1.05 }], \"maxStacks\": 3 },"
                + "{ \"id\": \"team_once\", \"name\": \"Team Once\", \"description\": \"-\", \"category\": \"postal\", \"scope\": \"team\", \"rarity\": \"rare\", \"rules\": [\"forecast_desk\"], \"maxStacks\": 1 }"
                + "]"));

            var world = NewDeliveryWorld(seed: 61, content: db, playerCount: 2, forcedPerks: new[] { "team_stackable" });
            var ada = world.Players[0];
            var bob = world.Players[1];
            SimDriver.Teleport(ada, 6f, 28f);
            SimDriver.Teleport(bob, 6f, 28f);

            var stackable = db.Perk("team_stackable");
            var once = db.Perk("team_once");

            // Drop 1 of team_stackable -> 0 held + 1 on ground (< 3): allowed.
            void KillGuaranteed(float x)
            {
                var e = world.SpawnEnemy(db.Enemy("giant"), x, 28f)!;
                e.GuaranteedPerkDrop = true;
                world.DamageEnemy(e, 99999f, ada);
            }

            KillGuaranteed(24f);
            Assert.Equal(1, world.PerkDrops.Count(d => ReferenceEquals(d.Perk, stackable)));

            // Drop 2 while Drop 1 is STILL on the ground -> 0 held + 2 on ground (< 3): STILL allowed!
            KillGuaranteed(26f);
            Assert.Equal(2, world.PerkDrops.Count(d => ReferenceEquals(d.Perk, stackable)));

            // Grant 1 stack directly (now 1 held + 2 on ground == 3 == maxStacks):
            // team_stackable is now EXCLUDED from further drops, so the next guaranteed kill drops team_once instead!
            Assert.Equal(OpResult.Ok, world.GrantPerk(ada, stackable));
            Assert.Equal(1, world.TeamStacks(stackable));

            KillGuaranteed(28f);
            Assert.Equal(2, world.PerkDrops.Count(d => ReferenceEquals(d.Perk, stackable)));
            Assert.Equal(1, world.PerkDrops.Count(d => ReferenceEquals(d.Perk, once)));

            // Now team_once has 0 held + 1 on ground == 1 == maxStacks -> BOTH perks are excluded counting ground, so next kill drops nothing!
            int totalBefore = world.PerkDrops.Count;
            KillGuaranteed(30f);
            Assert.Equal(totalBefore, world.PerkDrops.Count);

            // Walk Bob onto both ground drops of team_stackable -> reaches 3/3 (maxStacks), then stack 4 is refused with PerkMaxed.
            SimDriver.StepTicks(world, 20);
            SimDriver.Teleport(bob, 24f, 28f);
            world.Step();
            SimDriver.Teleport(bob, 26f, 28f);
            world.Step();
            Assert.Equal(3, world.TeamStacks(stackable));
            Assert.Equal(OpResult.PerkMaxed, world.CanTake(ada, stackable));
            Assert.Equal(OpResult.PerkMaxed, world.GrantPerk(bob, stackable));

            // Walk Ada onto team_once -> 1/1, refused with PerkTaken on second attempt.
            SimDriver.Teleport(ada, 28f, 28f);
            world.Step();
            Assert.Equal(1, world.TeamStacks(once));
            Assert.Equal(OpResult.PerkTaken, world.CanTake(bob, once));
        }

        [Fact]
        public void PersonalCap_CountsDistinctPerks_AllowsMoreStacksOfOwned_RefusesSixthDistinct()
        {
            var world = NewDeliveryWorld(seed: 71, playerCount: 2);
            var ada = world.Players[0];
            var bob = world.Players[1];

            // Give Ada 5 distinct personal perks (1 stack each).
            string[] five = { "long_legs", "big_pockets", "quick_hands", "strong_back", "bunny_hop" };
            foreach (string id in five) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk(id)));
            Assert.Equal(5, SimWorld.DistinctPersonalPerks(ada));
            Assert.True(world.AtPersonalCap(ada));

            // Taking a 6th distinct personal perk is refused with PerkCapped.
            Assert.Equal(OpResult.PerkCapped, world.CanTake(ada, Db.Perk("postal_sprint")));
            Assert.Equal(OpResult.PerkCapped, world.GrantPerk(ada, Db.Perk("postal_sprint")));
            Assert.Equal(OpResult.PerkCapped, world.GrantPerk(ada, Db.Perk("local_knowledge")));
            Assert.Equal(OpResult.PerkCapped, world.GrantPerk(ada, Db.Perk("second_wind")));

            // Taking additional stacks of an ALREADY OWNED stackable personal perk is ALLOWED even at 5 distinct!
            var legs = Db.Perk("long_legs");
            for (int i = 1; i < 100; i++)
                Assert.Equal(OpResult.Ok, world.GrantPerk(ada, legs));
            Assert.Equal(100, SimWorld.Stacks(ada, legs));
            Assert.Equal(5, SimWorld.DistinctPersonalPerks(ada));

            // Once an owned perk hits maxStacks (100), taking stack 101 returns PerkMaxed (and bunny_hop at 1 returns PerkMaxed).
            Assert.Equal(OpResult.PerkMaxed, world.CanTake(ada, legs));
            Assert.Equal(OpResult.PerkMaxed, world.CanTake(ada, Db.Perk("bunny_hop")));

            // Walk-over pickup: Ada CAN walk over a ground drop of owned quick_hands, but NOT unowned postal_sprint (left for Bob).
            SimDriver.Teleport(ada, 10f, 28f);
            SimDriver.Teleport(bob, 10f, 28f);
            var dropOwned = world.SpawnPerkDrop(Db.Perk("quick_hands"), 22f, 28f);
            var dropSixth = world.SpawnPerkDrop(Db.Perk("postal_sprint"), 26f, 28f);
            SimDriver.StepTicks(world, 20);

            SimDriver.Teleport(ada, 22f, 28f);
            world.Step();
            Assert.Equal(2, SimWorld.Stacks(ada, Db.Perk("quick_hands")));
            Assert.DoesNotContain(world.PerkDrops, d => d.Id == dropOwned.Id);

            SimDriver.Teleport(ada, 26f, 28f);
            world.Events.Clear();
            world.Step();
            Assert.Contains(world.PerkDrops, d => d.Id == dropSixth.Id);
            Assert.Equal(OpResult.PerkCapped, Assert.Single(world.Events.OfType<PerkPickupRefusedEvent>()).Reason);

            // Uncapped Bob picks up postal_sprint cleanly.
            SimDriver.Teleport(bob, 26f, 28f);
            world.Step();
            Assert.Empty(world.PerkDrops);
            Assert.Equal(1, SimWorld.Stacks(bob, Db.Perk("postal_sprint")));
        }

        [Fact]
        public void ChooserEligibility_OfferedBelowMax_NotOfferedAtMax_ForPersonalAndTeam()
        {
            var world = NewDeliveryWorld(seed: 81, perkChoice: true, hostRank: 20);
            var ada = world.Players[0];
            SimDriver.Teleport(ada, 24f, 28f);
            var list = new List<PerkDef>();

            // Give Ada 5 distinct personal perks, with long_legs at 99/100 and union_rep (team) at 99/100.
            var legs = Db.Perk("long_legs");
            var unionRep = Db.Perk("union_rep");
            var priorityPost = Db.Perk("priority_post");
            foreach (string id in new[] { "big_pockets", "quick_hands", "strong_back", "bunny_hop" })
                Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk(id)));
            for (int i = 0; i < 99; i++)
            {
                Assert.Equal(OpResult.Ok, world.GrantPerk(ada, legs));
                Assert.Equal(OpResult.Ok, world.GrantPerk(ada, unionRep));
            }
            Assert.True(world.AtPersonalCap(ada));

            // At 99/100: long_legs IS offered in Common chooser (owned & below max), union_rep IS offered in Uncommon chooser!
            world.FillEligibleChoicePerks(ada, PerkRarity.Common, list);
            Assert.Contains(legs, list);
            Assert.Equal(OpResult.Ok, world.CanChoosePerk(ada, legs));

            world.FillEligibleChoicePerks(ada, PerkRarity.Uncommon, list);
            Assert.Contains(unionRep, list);
            Assert.Equal(OpResult.Ok, world.CanChoosePerk(ada, unionRep));

            // Confirm stack 100 of long_legs via ChoosePerk -> succeeds; now at 100/100 it vanishes from chooser!
            var commonDrop = world.SpawnPerkChoiceDrop(PerkRarity.Common, 24f, 28f);
            SimDriver.StepTicks(world, 20);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, ada, SimRequest.ChoosePerk(0, commonDrop.Id, legs.Index), keepEvents: true));
            Assert.Equal(100, SimWorld.Stacks(ada, legs));

            world.FillEligibleChoicePerks(ada, PerkRarity.Common, list);
            Assert.DoesNotContain(legs, list);
            Assert.Equal(OpResult.PerkMaxed, world.CanChoosePerk(ada, legs));

            // Confirm stack 100 of team perk union_rep via ChoosePerk -> succeeds; now at 100/100 it vanishes from chooser!
            var uncommonDrop = world.SpawnPerkChoiceDrop(PerkRarity.Uncommon, 24f, 28f);
            SimDriver.StepTicks(world, 20);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, ada, SimRequest.ChoosePerk(0, uncommonDrop.Id, unionRep.Index), keepEvents: true));
            Assert.Equal(100, world.TeamStacks(unionRep));

            world.FillEligibleChoicePerks(ada, PerkRarity.Uncommon, list);
            Assert.DoesNotContain(unionRep, list);
            Assert.Equal(OpResult.PerkMaxed, world.CanChoosePerk(ada, unionRep));

            // Rule team perk (maxStacks = 1): offered at 0, not offered at 1 (PerkTaken).
            world.FillEligibleChoicePerks(ada, PerkRarity.Rare, list);
            Assert.Contains(priorityPost, list);
            var rareDrop = world.SpawnPerkChoiceDrop(PerkRarity.Rare, 24f, 28f);
            SimDriver.StepTicks(world, 20);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, ada, SimRequest.ChoosePerk(0, rareDrop.Id, priorityPost.Index), keepEvents: true));
            world.FillEligibleChoicePerks(ada, PerkRarity.Rare, list);
            Assert.DoesNotContain(priorityPost, list);
            Assert.Equal(OpResult.PerkTaken, world.CanChoosePerk(ada, priorityPost));
        }

        [Fact]
        public void PityBehaviour_RaisesChanceAndResetsOnDrop_InChoiceAndNormalModes_AndPoolExhaustionGuardStaysSafe()
        {
            // 1. In Perk choice mode with the 100-stack pool, dry-kill pity still ramps after 6 dry kills and resets on drop.
            var src = SourceWithCustomPerks(File.ReadAllText(Path.Combine(
                DirectoryContentSource.FindContentRoot(AppContext.BaseDirectory)!, "perks", "perks.json")));
            src.Files["enemies/enemies.json"] = src.Files["enemies/enemies.json"].Replace(
                "\"perkDrop\": { \"chance\": 0.012, \"rarityWeights\": [80, 18, 2] }",
                "\"perkDrop\": { \"chance\": 0.0, \"rarityWeights\": [80, 18, 2] }");
            // The shipped step is 0 (no bad-luck help); the mechanism still works for content that sets one.
            src.Files["balance.json"] = src.Files["balance.json"].Replace("\"perkPityStepChance\": 0,", "\"perkPityStepChance\": 0.10,");
            var zeroSwarmDb = ContentDb.Load(src);

            foreach (bool choiceMode in new[] { false, true })
            {
                var world = NewDeliveryWorld(seed: 91, perkChoice: choiceMode, content: zeroSwarmDb);
                var ada = world.Players[0];
                SimDriver.Teleport(ada, 6f, 28f);
                var swarm = zeroSwarmDb.Enemy("swarmling");

                for (int k = 0; k < 6; k++)
                {
                    Assert.Equal(0, world.PerkDropChancePermille(swarm, mega: false));
                    var e = world.SpawnEnemy(swarm, 28f, 28f)!;
                    world.DamageEnemy(e, 99999f, ada);
                    Assert.Empty(world.PerkDrops);
                }
                Assert.Equal(6, world.PerkDryKills);
                Assert.Equal(100, world.PerkDropChancePermille(swarm, mega: false));

                int extra = 0;
                while (world.PerkDrops.Count == 0 && extra < 10)
                {
                    var e = world.SpawnEnemy(swarm, 28f, 28f)!;
                    world.DamageEnemy(e, 99999f, ada);
                    extra++;
                }
                Assert.Single(world.PerkDrops);
                Assert.Equal(choiceMode, world.PerkDrops[0].IsChoice);
                Assert.Equal(0, world.PerkDryKills);
            }

            // 2. Pool-exhaustion safety guard remains reachable and safe when every perk in a custom pool reaches maxStacks.
            var tinyDb = ContentDb.Load(SourceWithCustomPerks(
                "[ { \"id\": \"tiny_team\", \"name\": \"Tiny Team\", \"description\": \"-\", \"category\": \"postal\", \"scope\": \"team\", \"rarity\": \"common\", \"modifiers\": [{ \"stat\": \"Quota\", \"op\": \"mul\", \"value\": 0.99 }], \"maxStacks\": 2 } ]"));
            var tinyWorld = NewDeliveryWorld(seed: 92, perkChoice: false, content: tinyDb);
            var h = tinyWorld.Players[0];
            SimDriver.Teleport(h, 6f, 28f);
            Assert.Equal(OpResult.Ok, tinyWorld.GrantPerk(h, tinyDb.Perk("tiny_team")));
            Assert.Equal(OpResult.Ok, tinyWorld.GrantPerk(h, tinyDb.Perk("tiny_team")));

            var giant = tinyWorld.SpawnEnemy(tinyDb.Enemy("giant"), 28f, 28f)!;
            giant.GuaranteedPerkDrop = true;
            tinyWorld.DamageEnemy(giant, 99999f, h);
            Assert.Empty(tinyWorld.PerkDrops);
        }

        [Collection(ZeroAllocationCollection.Name)]
        public class ZeroAllocation
        {
            [Fact]
            public void HighStackSteadyState_AllocatesZeroBytesPerTick()
            {
                var world = NewDeliveryWorld(seed: 99, perkChoice: true, hostRank: 20, playerCount: 2);
                var ada = world.Players[0];
                var bob = world.Players[1];

                // Load heavy stacks across personal & team perks (5 distinct personal perks × 100 stacks + multiple 100-stack team perks).
                foreach (string id in new[] { "long_legs", "big_pockets", "quick_hands", "strong_back", "postal_sprint" })
                    for (int i = 0; i < 100; i++)
                        Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk(id)));
                foreach (string id in new[] { "express_lane", "union_rep", "reinforced", "early_warning", "bulk_mailer", "second_district" })
                    for (int i = 0; i < 100; i++)
                        Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk(id)));

                SimDriver.Teleport(ada, 26f, 28f);
                SimDriver.Teleport(bob, 6f, 28f);
                world.SpawnPerkChoiceDrop(PerkRarity.Common, 26f, 28f);
                world.Spawner.EndShift();

                // Warm up past drop settle & initial offer so we measure pure steady-state per-tick allocations.
                for (int i = 0; i < 30; i++)
                {
                    world.Step();
                    world.Events.Clear();
                }

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 60; i++)
                {
                    world.Step();
                    world.Events.Clear();
                }
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.Equal(0L, allocated);
            }
        }
    }
}
