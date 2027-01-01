using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Story ML-52 part 2 — 10 new perks (6 personal, 4 team; 4 Common, 3 Uncommon, 3 Rare):
    /// stat-enum <see cref="Stats.IsTeam"/> explicit-set coverage, 1/10/100-stack math, monotonicity
    /// and bounds of every new/changed clamp up to 500 stacks, live-sim weapon-perk &amp; non-weapon
    /// integration, team stacking across all carriers, chooser eligibility, live-sim FFA KO-time
    /// enforcement (&gt;= Package Cannon's 4.0 s floor), and 0 B/tick steady-state allocations.
    /// </summary>
    public class NewPerksTests
    {
        private const int Tps = SimConstants.TickRate;
        private const float East = -MathF.PI / 2f;
        private const float West = MathF.PI / 2f;

        private static ContentDb Db => TestContent.Db;
        private static ItemDef Stone => Db.Item("stone");
        private static ItemDef Log => Db.Item("log");

        private static readonly string[] NewPerkIds =
        {
            "quick_draw", "thrifty_stamps", "coffee_break", "scatter_shot", "field_mechanic", "piercing_postage",
            "good_pr", "express_fleet", "militia_drill", "hazard_pay",
        };

        private static SimWorld NewDeliveryWorld(uint seed = 52, bool perkChoice = false, int hostRank = 20, int playerCount = 1, bool startingKits = false)
        {
            var world = new SimWorld(Db, new SimSettings
            {
                Seed = seed,
                Raids = false,
                PerkChoice = perkChoice,
                StartingKits = startingKits,
            });
            var host = world.AddPlayer("Ada")!;
            world.SetRank(host, hostRank);
            host.MaxHp = host.Hp = 100000f;
            for (int i = 1; i < playerCount; i++)
            {
                var p = world.AddPlayer(i == 1 ? "Bob" : $"P{i + 1}")!;
                p.MaxHp = p.Hp = 100000f;
            }
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            foreach (var p in world.Players)
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, p, SimRequest.SetReady(0, true)));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            return world;
        }

        private static float ApplyN(PerkDef perk, Stat stat, float baseValue, int stacks)
        {
            var sheet = new StatSheet();
            for (int i = 0; i < stacks; i++) sheet.Apply(perk);
            return sheet.Resolve(stat, baseValue);
        }

        private static byte Equip(SimWorld world, Player p, string itemId, int stones = 0)
        {
            foreach (var e in p.Hotbar.Entries.ToList()) p.Hotbar.Remove(e.EntryId);
            var item = Db.Item(itemId);
            Assert.True(world.Give(p.Hotbar, ItemStack.OfItem(item, 1)));
            if (stones > 0) Assert.True(world.Give(p.Inventory, ItemStack.OfItem(Stone, stones)));
            byte slot = (byte)p.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == item.Index).X;
            p.HeldSlot = slot;
            return slot;
        }

        private static List<SimEvent> Hold(SimWorld world, Player p, float yaw, int ticks, InputButtons buttons = InputButtons.Attack)
        {
            var seen = new List<SimEvent>();
            ushort qyaw = PlayerInput.QuantizeYaw(yaw);
            for (int i = 0; i < ticks; i++)
            {
                world.Events.Clear();
                world.QueueInput(p.Id, new PlayerInput { Seq = p.LastQueuedSeq + 1, Yaw = qyaw, Buttons = buttons, HeldSlot = p.HeldSlot });
                world.Step();
                seen.AddRange(world.Events);
            }
            return seen;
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

        private static void FindOpenEastLine(WorldMap map, int tilesNeeded, out float x, out float z)
        {
            const float tile = SimConstants.TileSize;
            for (int tz = 2; tz < map.Rows - 2; tz++)
            {
                int run = 0;
                for (int tx = 2; tx < map.Cols - 2; tx++)
                {
                    if (map.GetTile(tx, tz) == TileType.Street && !map.IsNavBlocked(tx, tz))
                    {
                        if (++run >= tilesNeeded)
                        {
                            int startTx = tx - tilesNeeded + 1;
                            x = (startTx + 0.5f) * tile;
                            z = (tz + 0.5f) * tile;
                            return;
                        }
                    }
                    else run = 0;
                }
            }
            throw new InvalidOperationException("No open east street line found");
        }

        // --- 1. Content metadata & Stat.IsTeam explicit-set tests ------------------------------

        [Fact]
        public void NewPerks_ContentMetadataRarityScopeAndDescriptions_AreCompleteAndValid()
        {
            Assert.Equal(39, Db.Perks.Count);
            Assert.Equal(17, Db.Perks.Count(p => p.Rarity == PerkRarity.Common));
            Assert.Equal(14, Db.Perks.Count(p => p.Rarity == PerkRarity.Uncommon));
            Assert.Equal(8, Db.Perks.Count(p => p.Rarity == PerkRarity.Rare));
            Assert.Equal(15, Db.Perks.Count(p => !p.Team));
            Assert.Equal(24, Db.Perks.Count(p => p.Team));

            var added = NewPerkIds.Select(id => Db.Perk(id)).ToList();
            Assert.Equal(10, added.Count);
            Assert.Equal(6, added.Count(p => !p.Team));
            Assert.Equal(4, added.Count(p => p.Team));
            Assert.Equal(4, added.Count(p => p.Rarity == PerkRarity.Common));
            Assert.Equal(3, added.Count(p => p.Rarity == PerkRarity.Uncommon));
            Assert.Equal(3, added.Count(p => p.Rarity == PerkRarity.Rare));

            foreach (var p in added)
            {
                Assert.True(p.Index < byte.MaxValue, $"{p.Id} index must fit u8 wire byte");
                Assert.False(string.IsNullOrWhiteSpace(p.Name));
                Assert.False(string.IsNullOrWhiteSpace(p.Description));
                Assert.Contains("per stack", p.Description, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(100, p.MaxStacks);
                Assert.NotEmpty(p.Modifiers);
                Assert.NotEmpty(p.Tags);
            }
        }

        [Fact]
        public void StatsIsTeam_ExplicitSetCoversEveryStatIncludingAppendedMl52Stats()
        {
            // Existing enum ordinals never shifted; new ML-52 part 2 stats appended at the end.
            Assert.Equal(0, (int)Stat.PlayerSpeed);
            Assert.Equal(13, (int)Stat.Quota);
            Assert.Equal(36, (int)Stat.BoatSpeed);
            Assert.Equal(37, (int)Stat.WeaponFireRate);
            Assert.Equal(40, (int)Stat.SpreadPellets);
            Assert.Equal(41, (int)Stat.HealthRegen);
            Assert.Equal(42, (int)Stat.RepairSpeed);
            Assert.Equal(43, (int)Stat.LootCoins);

            var expectedTeam = new HashSet<Stat>
            {
                Stat.Quota, Stat.PaperMailValue, Stat.MisdeliveryPenalty, Stat.MisdeliveryComplaint,
                Stat.LateValueRatio, Stat.RaidWarningSeconds, Stat.BeltSpeed, Stat.InserterRate,
                Stat.TurretDamage, Stat.ConstructHp, Stat.SpawnValue, Stat.DistrictsEarly,
                Stat.StorageRows, Stat.PaperMailStack, Stat.SorterFilterSlots, Stat.SorterThroughput,
                Stat.DeliverySeconds, Stat.MegaChance, Stat.ComplaintDecay, Stat.QuotaPlayers,
                Stat.VehicleRoadSpeed, Stat.DeliveryEarnings, Stat.InspectorComplaint, Stat.BoatSpeed,
                Stat.LootCoins,
            };

            foreach (Stat stat in Enum.GetValues(typeof(Stat)))
            {
                Assert.Equal(expectedTeam.Contains(stat), Stats.IsTeam(stat));
                Assert.True(Stats.TryParse(stat.ToString(), out var parsed));
                Assert.Equal(stat, parsed);
            }

            // ContentDb rejects a personal perk touching new team stat LootCoins, and allows personal
            // perks on HealthRegen/RepairSpeed and team perks on carrier/weapon stats.
            string json = "["
                + "{ \"id\": \"bad_personal_loot\", \"name\": \"Bad\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"common\", \"modifiers\": [{ \"stat\": \"LootCoins\", \"op\": \"mul\", \"value\": 1.05 }], \"maxStacks\": 100 },"
                + "{ \"id\": \"ok_personal_regen\", \"name\": \"Good Regen\", \"description\": \"-\", \"category\": \"carrier\", \"scope\": \"personal\", \"rarity\": \"common\", \"modifiers\": [{ \"stat\": \"HealthRegen\", \"op\": \"mul\", \"value\": 1.05 }, { \"stat\": \"RepairSpeed\", \"op\": \"mul\", \"value\": 1.05 }], \"maxStacks\": 100 },"
                + "{ \"id\": \"ok_team_weapon\", \"name\": \"Good Team\", \"description\": \"-\", \"category\": \"defense\", \"scope\": \"team\", \"rarity\": \"rare\", \"modifiers\": [{ \"stat\": \"WeaponFireRate\", \"op\": \"mul\", \"value\": 1.03 }, { \"stat\": \"LootCoins\", \"op\": \"mul\", \"value\": 1.05 }], \"maxStacks\": 100 }"
                + "]";
            ContentDb.TryLoad(SourceWithCustomPerks(json), out var errors);
            string joined = string.Join("\n", errors);
            Assert.Contains("'bad_personal_loot': a personal perk cannot change the team stat LootCoins", joined);
            Assert.DoesNotContain("'ok_personal_regen'", joined);
            Assert.DoesNotContain("'ok_team_weapon'", joined);
        }

        // --- 2. Stacking math (1 / 10 / 100 stacks) & monotonicity to 500 stacks ---------------

        [Fact]
        public void NewPerks_StackingMathAtOneFourAndHundredStacks_MatchesDocumentedCurves()
        {
            // WeaponFireRate, AmmoEfficiency, HealthRegen, RepairSpeed, ComplaintDecay, LootCoins:
            // +12.5%/stack -> 1.125 at 1, 1.50 at 4 (knee), 3.5690 at 100 (< 4.00 asymptote).
            var perStack = new (string Id, Stat Stat)[]
            {
                ("quick_draw", Stat.WeaponFireRate),
                ("thrifty_stamps", Stat.AmmoEfficiency),
                ("coffee_break", Stat.HealthRegen),
                ("field_mechanic", Stat.RepairSpeed),
                ("good_pr", Stat.ComplaintDecay),
                ("hazard_pay", Stat.LootCoins),
            };
            foreach (var (id, stat) in perStack)
            {
                var perk = Db.Perk(id);
                Assert.Equal(1.125f, ApplyN(perk, stat, 1f, 1), 4);
                Assert.Equal(1.500f, ApplyN(perk, stat, 1f, 4), 4);
                Assert.Equal(3.5690f, ApplyN(perk, stat, 1f, 100), 3);
            }

            // Hard-clamped integer weapon stats: +0.25/stack -> 0.25 (floor 0) at 1, 1.0 (+1) at 4, 5.0 (+5) at 20..100.
            foreach (var (id, stat) in new[] { ("scatter_shot", Stat.SpreadPellets), ("piercing_postage", Stat.WeaponPierce) })
            {
                var perk = Db.Perk(id);
                Assert.Equal(0.25f, ApplyN(perk, stat, 0f, 1), 4);
                Assert.Equal(0, StatCurves.FloorInt(ApplyN(perk, stat, 0f, 1)));
                Assert.Equal(1.0f, ApplyN(perk, stat, 0f, 4), 4);
                Assert.Equal(1, StatCurves.FloorInt(ApplyN(perk, stat, 0f, 4)));
                Assert.Equal(5.0f, ApplyN(perk, stat, 0f, 20), 4);
                Assert.Equal(5.0f, ApplyN(perk, stat, 0f, 100), 4);
                Assert.Equal(5, StatCurves.FloorInt(ApplyN(perk, stat, 0f, 100)));
            }

            // Express Fleet: VehicleRoadSpeed & BoatSpeed +7.5%/stack -> 1.075 at 1, 1.30 at 4, 1.7675 at 100 (< 1.80).
            var fleet = Db.Perk("express_fleet");
            foreach (var stat in new[] { Stat.VehicleRoadSpeed, Stat.BoatSpeed })
            {
                Assert.Equal(1.075f, ApplyN(fleet, stat, 1f, 1), 4);
                Assert.Equal(1.300f, ApplyN(fleet, stat, 1f, 4), 4);
                Assert.Equal(1.7675f, ApplyN(fleet, stat, 1f, 100), 3);
            }

            // Militia Drill: MeleeDamage +7.5%/stack & WeaponFireRate +7.5%/stack.
            var drill = Db.Perk("militia_drill");
            Assert.Equal(1.075f, ApplyN(drill, Stat.MeleeDamage, 1f, 1), 4);
            Assert.Equal(1.300f, ApplyN(drill, Stat.MeleeDamage, 1f, 4), 4);
            Assert.Equal(3.8333f, ApplyN(drill, Stat.MeleeDamage, 1f, 100), 3);
            Assert.Equal(1.075f, ApplyN(drill, Stat.WeaponFireRate, 1f, 1), 4);
            Assert.Equal(1.300f, ApplyN(drill, Stat.WeaponFireRate, 1f, 4), 4);
            Assert.Equal(3.3421f, ApplyN(drill, Stat.WeaponFireRate, 1f, 100), 3);

            // Combined team + personal weapon stacking stays strictly under the shared curve ceilings.
            var team = new StatSheet();
            var personal = new StatSheet();
            for (int i = 0; i < 100; i++)
            {
                team.Apply(drill);
                team.Apply(Db.Perk("union_muscle"));
                personal.Apply(Db.Perk("quick_draw"));
            }
            Assert.Equal(4.4674f, team.Resolve(Stat.MeleeDamage, 1f, personal), 3);
            Assert.Equal(3.7159f, team.Resolve(Stat.WeaponFireRate, 1f, personal), 3);

            // Existing downward stamp/event modifiers on newly curved stats stay exact at 0 perk stacks
            // and combine multiplicatively with the new upward perks.
            var audit = new StatSheet();
            audit.Apply(Db.Stamp("postal_audit").Modifiers);
            Assert.Equal(0.500f, audit.Resolve(Stat.ComplaintDecay, 1f), 4);
            for (int i = 0; i < 4; i++) audit.Apply(Db.Perk("good_pr"));
            Assert.Equal(0.750f, audit.Resolve(Stat.ComplaintDecay, 1f), 4);

            var noRoads = new StatSheet();
            noRoads.Apply(Db.Stamp("no_roads").Modifiers);
            Assert.Equal(0.600f, noRoads.Resolve(Stat.VehicleRoadSpeed, 1f), 4);
            for (int i = 0; i < 4; i++) noRoads.Apply(fleet);
            Assert.Equal(0.780f, noRoads.Resolve(Stat.VehicleRoadSpeed, 1f), 4);

            var seaFog = new StatSheet();
            seaFog.Apply(Db.RunEvent("fog").Modifiers);
            Assert.Equal(0.700f, seaFog.Resolve(Stat.BoatSpeed, 1f), 4);
            for (int i = 0; i < 4; i++) seaFog.Apply(fleet);
            Assert.Equal(0.910f, seaFog.Resolve(Stat.BoatSpeed, 1f), 4);
        }

        [Fact]
        public void NewAndChangedClamps_AreMonotonicAndWithinBounds_UpTo500Stacks()
        {
            var upward = new (string PerkId, Stat Stat, float Cap)[]
            {
                ("quick_draw", Stat.WeaponFireRate, 4.00f),
                ("thrifty_stamps", Stat.AmmoEfficiency, 4.00f),
                ("coffee_break", Stat.HealthRegen, 4.00f),
                ("field_mechanic", Stat.RepairSpeed, 4.00f),
                ("good_pr", Stat.ComplaintDecay, 4.00f),
                ("hazard_pay", Stat.LootCoins, 4.00f),
                ("express_fleet", Stat.VehicleRoadSpeed, 1.80f),
                ("express_fleet", Stat.BoatSpeed, 1.80f),
                ("militia_drill", Stat.MeleeDamage, 5.00f),
                ("militia_drill", Stat.WeaponFireRate, 4.00f),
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
                    Assert.True(float.IsFinite(cur) && cur > prev && cur < cap,
                        $"{perkId}/{stat} at n={n}: prev={prev}, cur={cur}, cap={cap}");
                    prev = cur;
                }
                for (int n = 101; n <= 500; n++) sheet.Apply(perk);
                float extreme = sheet.Resolve(stat, 1f);
                Assert.True(float.IsFinite(extreme) && extreme >= prev && extreme <= cap,
                    $"{perkId}/{stat} at 500 stacks out of bounds: {extreme} (cap {cap})");
            }

            foreach (var (perkId, stat, cap) in new[]
            {
                ("scatter_shot", Stat.SpreadPellets, 5f),
                ("piercing_postage", Stat.WeaponPierce, 5f),
            })
            {
                var perk = Db.Perk(perkId);
                var sheet = new StatSheet();
                float prev = sheet.Resolve(stat, 0f);
                Assert.Equal(0f, prev);
                for (int n = 1; n <= 500; n++)
                {
                    sheet.Apply(perk);
                    float cur = sheet.Resolve(stat, 0f);
                    Assert.True(float.IsFinite(cur) && cur >= prev && cur <= cap,
                        $"{perkId}/{stat} at n={n}: prev={prev}, cur={cur}, cap={cap}");
                    prev = cur;
                }
                Assert.Equal(cap, prev);
            }
        }

        // --- 3. Real-sim weapon-perk integration ------------------------------------------------

        [Fact]
        public void WeaponPerks_IntegrateThroughRealSim_CooldownAmmoPelletsAndPierce()
        {
            // 1. Quick Draw shortens Stamp Shooter cooldown in exact ticks: 6 -> 4 (4 stk) -> 2 (100 stk).
            {
                var world = NewDeliveryWorld(seed: 101);
                var ada = world.Players[0];
                Equip(world, ada, "stamp_shooter", stones: 5);
                SimDriver.Teleport(ada, 30f, 28f);
                var giant = world.SpawnEnemy(Db.Enemy("giant"), 18f, 28f)!;
                giant.Speed = giant.BaseSpeed = 0f;

                int idx = Db.Item("stamp_shooter").Weapon!.WeaponIndex;
                Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>());
                Assert.Equal(world.Tick + 6u - 1u, ada.WeaponReadyTicks[idx] - 1u); // ready at fireTick + 6

                // Grant 4 stacks Quick Draw -> 1.5x fire rate -> cooldown 0.2 / 1.5 = 0.133 s = 4 ticks.
                SimDriver.StepTicks(world, 10);
                for (int i = 0; i < 4; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("quick_draw")));
                Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>());
                Assert.Empty(Hold(world, ada, West, 3).OfType<WeaponFiredEvent>());
                Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>());

                // Grant the remaining stacks (100 total -> 3.569x) -> cooldown 2 ticks (1 silent tick, fires on 2nd).
                SimDriver.StepTicks(world, 10);
                for (int i = 4; i < 100; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("quick_draw")));
                Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>());
                Assert.Empty(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>());
                Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>());
            }

            // 2. Thrifty Stamps increases shots per Stone on Stamp Shooter (10 -> 15 at 4 stk -> 35 at 100 stk)
            //    and Bulk Mailer (2 -> 3 at 4 stk -> 7 at 100 stk).
            {
                var world = NewDeliveryWorld(seed: 102);
                var ada = world.Players[0];
                SimDriver.Teleport(ada, 30f, 28f);
                Equip(world, ada, "stamp_shooter", stones: 3);

                for (int i = 0; i < 4; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("thrifty_stamps")));
                var ev10 = Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>());
                Assert.Equal((byte)14, ev10.Loaded); // 15 loaded - 1 fired = 14 left

                // Drain remaining 14 shots, grant to 100 stacks, fire to trigger fresh reload of 35 shots!
                for (int i = 4; i < 100; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("thrifty_stamps")));
                for (int s = 0; s < 14; s++)
                {
                    SimDriver.StepTicks(world, 6);
                    Hold(world, ada, West, 1);
                }
                SimDriver.StepTicks(world, 6);
                var ev100 = Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>());
                Assert.Equal((byte)34, ev100.Loaded); // 35 loaded - 1 fired = 34 left

                // Bulk Mailer at 100 stacks: 2 * 3.569 = 7 volleys per Stone -> 6 left after 1st volley.
                Equip(world, ada, "bulk_mailer", stones: 1);
                SimDriver.StepTicks(world, 40);
                var bulkEv = Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>());
                Assert.Equal((byte)6, bulkEv.Loaded);
            }

            // 3. Scatter Shot adds +1 pellet every 4 stacks on Bulk Mailer, capped at +5 (10 total rays).
            {
                var world = NewDeliveryWorld(seed: 103);
                var ada = world.Players[0];
                SimDriver.Teleport(ada, 30f, 28f);
                Equip(world, ada, "bulk_mailer", stones: 10);

                // 3 stacks -> still 5 pellets.
                for (int i = 0; i < 3; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("scatter_shot")));
                Assert.Equal(5, Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>()).Rays.Count);

                // 4th stack -> 6 pellets.
                SimDriver.StepTicks(world, 40);
                Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("scatter_shot")));
                Assert.Equal(6, Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>()).Rays.Count);

                // 20 stacks -> 10 pellets (5 base + 5 cap); 100 stacks -> still capped at 10 pellets.
                SimDriver.StepTicks(world, 40);
                for (int i = 4; i < 20; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("scatter_shot")));
                Assert.Equal(10, Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>()).Rays.Count);

                SimDriver.StepTicks(world, 40);
                for (int i = 20; i < 100; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("scatter_shot")));
                Assert.Equal(10, Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>()).Rays.Count);
            }

            // 4. Piercing Postage hits +1 extra target every 4 stacks on Stamp Shooter, capped at +5 (6 targets total).
            {
                var world = NewDeliveryWorld(seed: 104);
                var ada = world.Players[0];
                SimDriver.Teleport(ada, 30f, 28f);
                Equip(world, ada, "stamp_shooter", stones: 5);

                // Line up 7 Giants along the west ray (inside 20 m range, spaced 2 m apart).
                var line = new List<Enemy>();
                for (int k = 0; k < 7; k++)
                {
                    var g = world.SpawnEnemy(Db.Enemy("giant"), 28f - k * 2f, 28f)!;
                    g.Speed = g.BaseSpeed = 0f;
                    line.Add(g);
                }

                // 0 stacks -> hits 1 target (front only).
                Assert.Equal((byte)1, Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>()).Hits);
                Assert.True(line[0].Hp < line[0].Def.Hp && line[1].Hp == line[1].Def.Hp);

                // 4 stacks -> hits 2 targets (front two).
                SimDriver.StepTicks(world, 10);
                for (int i = 0; i < 4; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("piercing_postage")));
                Assert.Equal((byte)2, Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>()).Hits);
                Assert.True(line[1].Hp < line[1].Def.Hp && line[2].Hp == line[2].Def.Hp);

                // 100 stacks -> capped at +5 pierce = 6 targets hit; 7th enemy remains untouched!
                SimDriver.StepTicks(world, 10);
                for (int i = 4; i < 100; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("piercing_postage")));
                Assert.Equal((byte)6, Assert.Single(Hold(world, ada, West, 1).OfType<WeaponFiredEvent>()).Hits);
                for (int k = 0; k < 6; k++) Assert.True(line[k].Hp < line[k].Def.Hp, $"target {k} should be pierced");
                Assert.Equal(line[6].Def.Hp, line[6].Hp); // 7th target beyond +5 pierce cap stays unhurt
            }
        }

        // --- 4. Real-sim non-weapon perk integration -------------------------------------------

        [Fact]
        public void NonWeaponNewPerks_IntegrateThroughRealSim_RegenRepairComplaintFleetAndLootCoins()
        {
            // 1. Coffee Break speeds passive HP regen after the 5 s delay.
            {
                var world = NewDeliveryWorld(seed: 111, playerCount: 2);
                var plain = world.Players[0];
                var coffee = world.Players[1];
                plain.MaxHp = coffee.MaxHp = 100f;
                plain.Hp = coffee.Hp = 40f;
                plain.LastDamageTick = coffee.LastDamageTick = world.Tick;
                for (int i = 0; i < 4; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(coffee, Db.Perk("coffee_break")));

                // Step past 5 s delay (150 ticks) + 10 s of regen (300 ticks, noting tick LastDamageTick + 150
                // is inclusive -> 301 regen ticks total; base 2 HP/s vs 4 stacks Coffee Break 3 HP/s).
                SimDriver.StepTicks(world, 15 * Tps - 1);
                Assert.Equal(60f, plain.Hp, 2);
                Assert.Equal(70f, coffee.Hp, 2);
            }

            // 2. Field Mechanic speeds Repair Hammer mending without changing material cost per HP.
            {
                (int HpGained, int LogsLeft) RunRepair(int stacks)
                {
                    var world = NewDeliveryWorld(seed: 112);
                    var host = world.Players[0];
                    for (int i = 0; i < stacks; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(host, Db.Perk("field_mechanic")));
                    Equip(world, host, "repair_hammer");
                    Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Log, 2)));
                    var wall = world.PutUp(Db.Building("wall_wood"), 22, 15);
                    world.DamageConstruct(wall, 200); // 100 / 300 HP
                    SimDriver.Teleport(host, wall.CentreX + 1.8f, wall.CentreZ);
                    float yaw = MathF.Atan2(-(wall.CentreX - host.Move.X), -(wall.CentreZ - host.Move.Z));
                    Hold(world, host, yaw, 2 * Tps); // 2 s of mending
                    return (wall.Hp - 100, BuildRules.Have(host.Hotbar, host.Inventory, Log));
                }

                var baseRep = RunRepair(0);
                var fourRep = RunRepair(4);
                Assert.InRange(baseRep.HpGained, 90, 100);   // 50 HP/s * 2 s = 100 HP
                Assert.InRange(fourRep.HpGained, 140, 150);   // 75 HP/s * 2 s = 150 HP
                Assert.True(fourRep.HpGained > baseRep.HpGained);
                Assert.Equal(1, fourRep.LogsLeft); // Still only 1 Log spent for 150 HP (< 0.75 Logs per full 300 HP bar)
            }

            // 3. Good PR speeds complaint meter decay for the whole team.
            {
                int Decayed(int stacks)
                {
                    var world = NewDeliveryWorld(seed: 113);
                    for (int i = 0; i < stacks; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(world.Players[0], Db.Perk("good_pr")));
                    world.Economy.AddComplaint(30);
                    SimDriver.StepTicks(world, 60 * Tps);
                    return 30 - world.Economy.Complaint;
                }

                int plain = Decayed(0);
                int four = Decayed(4);
                int hundred = Decayed(100);
                Assert.Equal(6, plain);          // 0.1/s * 60 s = 6
                Assert.Equal(9, four);           // 1.5x -> 9
                Assert.True(hundred >= 21 && hundred < 24, $"100-stack decay over 60 s should be ~21 (< 24), got {hundred}");
            }

            // 4. Express Fleet boosts road vehicle speed and boat speed across the team.
            {
                var world = NewDeliveryWorld(seed: 114, startingKits: true);
                var ada = world.Players[0];
                Assert.Equal(1f, world.TeamStatOf(Stat.VehicleRoadSpeed, 1f), 4);
                Assert.Equal(1f, world.TeamStatOf(Stat.BoatSpeed, 1f), 4);
                for (int i = 0; i < 4; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("express_fleet")));
                Assert.Equal(1.3f, world.TeamStatOf(Stat.VehicleRoadSpeed, 1f), 4);
                Assert.Equal(1.3f, world.TeamStatOf(Stat.BoatSpeed, 1f), 4);

                // Verify actual PlayerMovement.Step uses the boosted road speed on a bike.
                var bike = Db.Vehicle("bike");
                var c = MoveConstants.From(Db);
                var sPlain = new PlayerMoveState { X = 30f, Z = 28.5f, Grounded = true, Ride = (byte)(bike.Index + 1), HeadX = 1f };
                var sFleet = sPlain;
                var accel = new PlayerInput { MoveX = 127, Yaw = 0 };
                for (int i = 0; i < 3 * Tps; i++)
                {
                    PlayerMovement.Step(ref sPlain, accel, world.Map, 1f, c, world.Constructs, 0, 1f, 1f);
                    PlayerMovement.Step(ref sFleet, accel, world.Map, 1f, c, world.Constructs, 0, 1f, world.TeamStatOf(Stat.VehicleRoadSpeed, 1f));
                }
                Assert.Equal(8.0f, sPlain.RideSpeed, 2);
                Assert.Equal(8.0f * 1.3f, sFleet.RideSpeed, 2);
            }

            // 5. Hazard Pay multiplies enemy coin drops deterministically for the team.
            {
                int DropCoins(int stacks)
                {
                    var world = NewDeliveryWorld(seed: 115);
                    var host = world.Players[0];
                    SimDriver.Teleport(host, 6f, 28f);
                    for (int i = 0; i < stacks; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(host, Db.Perk("hazard_pay")));
                    var giant = world.SpawnEnemy(Db.Enemy("giant"), 30f, 28f)!;
                    world.DamageEnemy(giant, 99999f, host);
                    return Assert.Single(world.Loot).Coins;
                }

                int baseCoins = DropCoins(0);
                int fourCoins = DropCoins(4);
                int hundredCoins = DropCoins(100);
                Assert.InRange(baseCoins, 30, 50);
                Assert.Equal((int)MathF.Round(baseCoins * 1.5f), fourCoins);
                Assert.Equal((int)MathF.Round(baseCoins * 3.5689655f), hundredCoins);
            }
        }

        // --- 5. Team weapon perk across all carriers & stacking --------------------------------

        [Fact]
        public void TeamWeaponPerk_MilitiaDrill_AppliesToAllCarriersAndStacksWithPersonalPerks()
        {
            var world = NewDeliveryWorld(seed: 121, playerCount: 2);
            var ada = world.Players[0];
            var bob = world.Players[1];
            var drill = Db.Perk("militia_drill");

            // Ada and Bob each contribute 2 stacks -> 4 team stacks (+30% MeleeDamage, +30% WeaponFireRate).
            for (int i = 0; i < 2; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, drill));
            for (int i = 0; i < 2; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(bob, drill));
            Assert.Equal(4, world.TeamStacks(drill));

            // Late-joining carrier also receives the team bonus!
            var cara = world.AddPlayer("Cara")!;
            cara.MaxHp = cara.Hp = 100000f;

            var opener = Db.Item("letter_opener").Weapon!;
            uint expectedCd = WeaponRules.CooldownTicks(opener.Cooldown, 1.3f); // 0.3 / 1.3 = 0.2308 s -> 7 ticks (down from 9)
            Assert.Equal(7u, expectedCd);

            foreach (var p in new[] { ada, bob, cara })
            {
                Equip(world, p, "letter_opener");
                SimDriver.Teleport(p, 30f, 28f);
                var g = world.SpawnEnemy(Db.Enemy("giant"), 28.5f, 28f)!;
                g.Speed = g.BaseSpeed = 0f;
                Hold(world, p, West, 1);
                Assert.Equal(g.Def.Hp - 13f, g.Hp, 2); // 10 base * 1.3 = 13 co-op damage
                Assert.Equal(world.Tick + expectedCd, p.WeaponReadyTicks[opener.WeaponIndex]);
                world.DamageEnemy(g, 99999f, null);
            }

            // Personal Quick Draw (4 stacks = +50%) stacks on top of Militia Drill (4 stacks = +30%) for Ada only!
            for (int i = 0; i < 4; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(ada, Db.Perk("quick_draw")));
            // Combined raw x = 0.80 > knee 0.50 -> SoftCapUp(0.80, 0.50, 3.00) = 1.7679x -> Letter Opener cd = 5 ticks.
            SimDriver.StepTicks(world, 10);
            Hold(world, ada, West, 1);
            Assert.Equal(5u, ada.WeaponReadyTicks[opener.WeaponIndex] - world.Tick);
            // Bob still has only Militia Drill's 7-tick cooldown.
            Hold(world, bob, West, 1);
            Assert.Equal(7u, bob.WeaponReadyTicks[opener.WeaponIndex] - world.Tick);
        }

        // --- 6. Live-sim FFA KO invariant with max-stacked perks -------------------------------

        [Fact]
        public void FfaKoTimeInvariant_LiveSimCombatWithMaxStackedPerks_NeverBeatsCannonFourSecondFloor()
        {
            static (SimWorld World, Player Host, Player Guest, float Sx, float Sz) SetupMaxedFfa(uint seed)
            {
                var world = new SimWorld(Db, new SimSettings { Seed = seed, Raids = false, StartingKits = false });
                var host = world.AddPlayer("Ada")!;
                var guest = world.AddPlayer("Bob")!;
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, seed, RunMode.Ffa), keepEvents: true));
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
                SimDriver.StepTicks(world, (int)(world.Run.PhaseEndTick - world.Tick));
                Assert.Equal((RunMode.Ffa, RunPhase.Delivery), (world.Run.Mode, world.Run.Phase));

                // Grant 100 stacks of EVERY combat/weapon perk (personal + team) to the attacker!
                // Note: 4 personal combat perks (within 5-distinct cap) + both team combat perks (union_muscle, militia_drill).
                foreach (string id in new[] { "quick_draw", "thrifty_stamps", "scatter_shot", "piercing_postage", "union_muscle", "militia_drill" })
                {
                    var perk = Db.Perk(id);
                    for (int s = 0; s < perk.MaxStacks; s++)
                        Assert.Equal(OpResult.Ok, world.GrantPerk(host, perk));
                }

                FindOpenEastLine(world.Map, 12, out float sx, out float sz);
                return (world, host, guest, sx, sz);
            }

            uint minKoTicks = SimConstants.SecondsToTicks(WeaponRules.FfaMinKoSeconds); // 120 ticks = 4.0 s
            Assert.Equal(120u, minKoTicks);

            // Every content weapon (4 ML-52 weapons + Slingshot) sustained fire from tick 0:
            // victim MUST still be alive for the entire < 4.0 s window (ticks 0..119 after first hit)
            // and must die on or after tick 120 (>= 4.0 s).
            foreach (var (weaponId, dist, stones) in new[]
            {
                ("letter_opener", 1.5f, 0),
                ("stamp_shooter", 4.0f, 20),
                ("bulk_mailer", 2.0f, 20),
                ("boomerang_parcel", 2.5f, 0),
                ("slingshot", 4.0f, 20),
            })
            {
                var (world, host, guest, sx, sz) = SetupMaxedFfa(seed: 131);
                Equip(world, host, weaponId, stones);
                SimDriver.Teleport(world.Map, host, sx, sz);
                SimDriver.Teleport(world.Map, guest, sx + dist, sz);
                guest.Hp = 100f;
                guest.ProtectedUntilTick = 0;

                uint? firstHitTick = null;
                uint? koTick = null;
                ushort qEast = PlayerInput.QuantizeYaw(East);

                // Allow up to 30 s so clamped Boomerang Parcel (2.0 s round-trip flight × 11 throws ≈ 22 s) finishes cleanly.
                for (int t = 0; t < Tps * 30; t++)
                {
                    float hpBefore = guest.Hp;
                    world.Events.Clear();
                    world.QueueInput(host.Id, new PlayerInput { Seq = host.LastQueuedSeq + 1, Yaw = qEast, Buttons = InputButtons.Attack, HeldSlot = host.HeldSlot });
                    world.Step();
                    if (firstHitTick == null && guest.Hp < hpBefore)
                        firstHitTick = world.Tick;
                    if (guest.Dead)
                    {
                        koTick = world.Tick;
                        break;
                    }
                }

                Assert.NotNull(firstHitTick);
                Assert.NotNull(koTick);
                uint elapsed = koTick!.Value - firstHitTick!.Value;
                Assert.True(elapsed >= minKoTicks,
                    $"Weapon '{weaponId}' with max-stacked perks knocked out rival in {elapsed} ticks ({elapsed * SimConstants.TickDt:0.###} s) < {minKoTicks} ticks ({WeaponRules.FfaMinKoSeconds:0.###} s)");
            }

            // Worst-case Boomerang Parcel exploit: target standing right in front of a wall so the
            // boomerang bounces back almost immediately and is re-thrown on every cooldown tick (13 ticks).
            // Must STILL take >= 120 ticks (4.0 s) to knock out.
            {
                var (world, host, guest, sx, sz) = SetupMaxedFfa(seed: 134);
                Equip(world, host, "boomerang_parcel");
                SimDriver.Teleport(world.Map, host, sx, sz);
                SimDriver.Teleport(world.Map, guest, sx + 1.4f, sz);
                var wallDef = Db.Building("wall_wood");
                int wallTx = (int)MathF.Floor((sx + 2.6f) / SimConstants.TileSize);
                int wallTz = (int)MathF.Floor(sz / SimConstants.TileSize);
                Assert.NotNull(world.Constructs.Add(wallDef, wallTx, wallTz, 0, wallDef.Hp, 0));
                guest.Hp = 100f;
                guest.ProtectedUntilTick = 0;

                uint? firstHit = null, ko = null;
                ushort qEast = PlayerInput.QuantizeYaw(East);
                for (int t = 0; t < Tps * 12; t++)
                {
                    float hpBefore = guest.Hp;
                    world.Events.Clear();
                    world.QueueInput(host.Id, new PlayerInput { Seq = host.LastQueuedSeq + 1, Yaw = qEast, Buttons = InputButtons.Attack, HeldSlot = host.HeldSlot });
                    world.Step();
                    if (firstHit == null && guest.Hp < hpBefore) firstHit = world.Tick;
                    if (guest.Dead) { ko = world.Tick; break; }
                }
                Assert.NotNull(firstHit);
                Assert.NotNull(ko);
                uint elapsed = ko!.Value - firstHit!.Value;
                Assert.True(elapsed >= minKoTicks,
                    $"Wall-bounced Boomerang Parcel KO'd in {elapsed} ticks ({elapsed * SimConstants.TickDt:0.###} s) < {minKoTicks} ticks");
            }

            // Legacy Hammer in FFA with 100x union_muscle + 100x militia_drill: clamped at its base 25 damage
            // (never made less safe than base Hammer by perks), while co-op keeps full perk scaling!
            {
                var (world, host, guest, sx, sz) = SetupMaxedFfa(seed: 132);
                foreach (var e in host.Hotbar.Entries.ToList()) host.Hotbar.Remove(e.EntryId);
                host.HeldSlot = 0; // bare hands -> Hammer
                SimDriver.Teleport(world.Map, host, sx, sz);
                SimDriver.Teleport(world.Map, guest, sx + 1.5f, sz);
                guest.Hp = 100f;
                guest.ProtectedUntilTick = 0;
                Hold(world, host, East, 1);
                Assert.Equal(100f - Db.Balance.GetFloat("hammerDamage"), guest.Hp, 3);
            }

            // Non-FFA co-op behaviour is completely unclamped: Letter Opener with 100x union_muscle + 100x militia_drill
            // deals full boosted damage (~38.86 vs 10 base) to an enemy Giant!
            {
                var coop = NewDeliveryWorld(seed: 133);
                var ada = coop.Players[0];
                for (int i = 0; i < 100; i++)
                {
                    Assert.Equal(OpResult.Ok, coop.GrantPerk(ada, Db.Perk("union_muscle")));
                    Assert.Equal(OpResult.Ok, coop.GrantPerk(ada, Db.Perk("militia_drill")));
                    Assert.Equal(OpResult.Ok, coop.GrantPerk(ada, Db.Perk("quick_draw")));
                }
                Equip(coop, ada, "letter_opener");
                SimDriver.Teleport(ada, 30f, 28f);
                var giant = coop.SpawnEnemy(Db.Enemy("giant"), 28.5f, 28f)!;
                giant.Speed = giant.BaseSpeed = 0f;
                Hold(coop, ada, West, 1);
                Assert.True(giant.Def.Hp - giant.Hp > 35f, $"co-op Letter Opener damage should be unclamped (~38.86), dealt {giant.Def.Hp - giant.Hp:0.##}");
            }
        }

        // --- 7. Chooser eligibility & 0 B/tick steady-state allocations ------------------------

        [Collection(ZeroAllocationCollection.Name)]
        public class ZeroAllocation
        {
            [Fact]
            public void ChooserEligibility_AndHighStackNewPerksSteadyState_AllocateZeroBytesPerTick()
            {
                // 1. Rank & vehicle prerequisites respected by CanChoosePerk / FillEligibleChoicePerks.
                var r1 = NewDeliveryWorld(seed: 141, perkChoice: true, hostRank: 1, startingKits: false);
                var list = new List<PerkDef>();

                r1.FillEligibleChoicePerks(r1.Players[0], PerkRarity.Common, list);
                Assert.Contains(list, p => p.Id == "quick_draw");
                Assert.Contains(list, p => p.Id == "thrifty_stamps");
                Assert.Contains(list, p => p.Id == "coffee_break");
                Assert.Contains(list, p => p.Id == "good_pr");

                r1.FillEligibleChoicePerks(r1.Players[0], PerkRarity.Uncommon, list);
                Assert.Contains(list, p => p.Id == "scatter_shot");
                Assert.Contains(list, p => p.Id == "field_mechanic");
                Assert.DoesNotContain(list, p => p.Id == "express_fleet"); // rank 5 + vehicleAny

                r1.FillEligibleChoicePerks(r1.Players[0], PerkRarity.Rare, list);
                Assert.Contains(list, p => p.Id == "piercing_postage");
                Assert.Contains(list, p => p.Id == "militia_drill");       // a fighting perk: open from Rank 1
                Assert.DoesNotContain(list, p => p.Id == "hazard_pay");    // rank 8

                // Rank 8 with a vehicle (Land kit gives Bike): express_fleet and hazard_pay join them!
                var r8 = NewDeliveryWorld(seed: 142, perkChoice: true, hostRank: 8, startingKits: true);
                r8.FillEligibleChoicePerks(r8.Players[0], PerkRarity.Uncommon, list);
                Assert.Contains(list, p => p.Id == "express_fleet");
                r8.FillEligibleChoicePerks(r8.Players[0], PerkRarity.Rare, list);
                Assert.Contains(list, p => p.Id == "militia_drill");
                Assert.Contains(list, p => p.Id == "hazard_pay");

                // 2. 0 B/tick steady-state allocation with 100 stacks of new personal + team perks active
                //    (including active passive HealthRegen and ComplaintDecay ticking).
                var allocWorld = NewDeliveryWorld(seed: 143, perkChoice: true, hostRank: 8, startingKits: false);
                var ada = allocWorld.Players[0];
                ada.MaxHp = 1000f;
                ada.Hp = 500f; // below MaxHp so HealthRegen runs every tick!
                ada.LastDamageTick = 0;
                allocWorld.Economy.AddComplaint(50); // above 0 so ComplaintDecay runs!

                foreach (string id in new[] { "quick_draw", "thrifty_stamps", "coffee_break", "scatter_shot", "piercing_postage" })
                    for (int i = 0; i < 100; i++)
                        Assert.Equal(OpResult.Ok, allocWorld.GrantPerk(ada, Db.Perk(id)));
                foreach (string id in new[] { "good_pr", "express_fleet", "militia_drill", "hazard_pay" })
                    for (int i = 0; i < 100; i++)
                        Assert.Equal(OpResult.Ok, allocWorld.GrantPerk(ada, Db.Perk(id)));

                allocWorld.Spawner.EndShift();
                for (int i = 0; i < 180; i++)
                {
                    allocWorld.Step();
                    allocWorld.Events.Clear();
                }

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 60; i++)
                {
                    allocWorld.Step();
                    allocWorld.Events.Clear();
                }
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.Equal(0L, allocated);
            }
        }
    }
}
