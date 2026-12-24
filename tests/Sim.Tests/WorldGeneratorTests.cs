using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// The Small Island town from a seed (doc 02): the same seed makes the same town to the last
    /// tile, every town is valid — mailboxes the Post Office walks to, unique addresses, districts
    /// of houses grown out from it —, and a run plays on it.
    /// </summary>
    public class WorldGeneratorTests
    {
        private static ContentDb Db => TestContent.Db;

        [Fact]
        public void TheSameSeed_MakesTheSameTown_AndOtherSeedsOthers()
        {
            var a = WorldGenerator.Generate(Db, 42);
            var b = WorldGenerator.Generate(Db, 42);
            Assert.Equal(a.MapHash, b.MapHash);
            Assert.Equal(a.Tiles, b.Tiles);
            Assert.Equal(a.TileDistrict, b.TileDistrict);
            Assert.Equal(a.Props.Count, b.Props.Count);
            Assert.Equal(a.Destinations.Select(d => (d.Address, d.MailboxX, d.MailboxZ, d.Variant)), b.Destinations.Select(d => (d.Address, d.MailboxX, d.MailboxZ, d.Variant)));

            var hashes = new HashSet<ulong>();
            for (uint seed = 1; seed <= 20; seed++) hashes.Add(WorldGenerator.Generate(Db, seed).MapHash);
            Assert.True(hashes.Count >= 19, $"{hashes.Count} different towns from 20 seeds");
            Assert.Equal(WorldGenerator.SmallIsland, a.Id);
            Assert.True(WorldGenerator.Generates(WorldGenerator.SmallIsland));
            Assert.Same(Db.Map("test_street"), WorldGenerator.Resolve(Db, "test_street", 42));
        }

        [Fact]
        public void EveryTownOfFiftySeeds_IsAMediumTownThatValidates()
        {
            for (uint seed = 1; seed <= 50; seed++)
            {
                var map = WorldGenerator.Generate(Db, seed);
                Assert.Null(WorldGenerator.Validate(map));
                // Doc 02 §1: a medium town grown towards a large one through its districts.
                Assert.InRange(map.Destinations.Count, 26, 60);
                Assert.Equal(map.Destinations.Count, map.Destinations.Select(d => d.Address).Distinct().Count());
                // Unique names per street (segments of one street share it), all from streets.json.
                foreach (var s in map.Streets) Assert.Contains(s.Name, Db.StreetNames);
                // Every house a lot of its own on the grid, its mailbox on open ground at its front.
                Assert.Equal((WorldGenerator.SmallCols, WorldGenerator.SmallRows), (map.Cols, map.Rows));
                foreach (var d in map.Destinations)
                {
                    int tx = (int)MathF.Floor(d.MailboxX / SimConstants.TileSize), tz = (int)MathF.Floor(d.MailboxZ / SimConstants.TileSize);
                    Assert.False(map.IsSolid(tx, tz));
                    // (The PO Box Bank's boxes stand on the verge before the Post Office, no lot of their own.)
                    if (!d.IsPoBoxBank)
                    {
                        bool hasLotTile = false;
                        for (int lz = d.Lot.Y; lz < d.Lot.Y + d.Lot.H; lz++)
                            for (int lx = d.Lot.X; lx < d.Lot.X + d.Lot.W; lx++)
                            {
                                var tt = map.GetTile(lx, lz);
                                if (d.Building.Contains(lx, lz)) Assert.Equal(TileType.Building, tt);
                                else if (tt == TileType.Lot) hasLotTile = true;
                            }
                        Assert.True(hasLotTile, $"seed {seed}: {map.FormatAddress(d.Address)} has no open lot tile");
                    }
                }
                // Irregular multi-lobe coastline surrounded by shallow & deep water, with beach, harbour PO, and connected roads.
                Assert.True(map.Tiles.Any(t => t == TileType.Beach), $"seed {seed}: no beach");
                Assert.True(map.Tiles.Any(t => t == TileType.Water), $"seed {seed}: no shallow water");
                Assert.True(map.Tiles.Any(t => t == TileType.DeepWater), $"seed {seed}: no deep water");
                Assert.True(map.IsWater(0, 0) && map.IsWater(map.Cols - 1, map.Rows - 1));
                Assert.True(map.PostOffice.HasShop);
                Assert.Single(map.Chests);
                Assert.True(map.Routes.Connected(), $"seed {seed}: streets are not one connected network");

                // V-02 playable relief invariants across all 50 seeds.
                var relief = WorldGenerator.ComputeReliefStats(map);
                Assert.Equal(1, relief.LandComponents);
                Assert.Equal(0, relief.CliffTiles);
                Assert.True(relief.MaxStreetStepCm <= 20, $"seed {seed}: max street grade {relief.MaxStreetGradePct:F1}%");
                Assert.True(relief.MaxLotSpreadCm <= 98, $"seed {seed}: max lot spread {relief.MaxLotSpreadCm} cm");
                Assert.Equal(0, relief.MinHeightCm);
                Assert.True(relief.MaxHeightCm >= 600, $"seed {seed}: max height {relief.MaxHeightM:F2} m too flat");
            }
        }

        [Fact]
        public void DistrictsGrowFromThePostOfficeOut_EightToTwelveHousesWhereTheyCan()
        {
            for (uint seed = 1; seed <= 30; seed++)
            {
                var map = WorldGenerator.Generate(Db, seed);
                Assert.InRange(map.Districts.Count, 3, WorldGenerator.MaxDistricts);
                for (int i = 0; i < map.Districts.Count; i++)
                {
                    var district = map.Districts[i];
                    Assert.Equal((i + 1, i + 1), (district.Id, district.UnlockShift));
                    int houses = map.Destinations.Count(d => d.Address.District == district.Id);
                    Assert.True(houses >= 1, $"seed {seed}: district {district.Id} is empty");
                    // A district is closed once it has eight; one segment more can take it a little past twelve.
                    if (district.Id < map.Districts.Count) Assert.InRange(houses, 8, 20);
                }
                // District 1 is the Post Office's: on average its houses are nearer than the last's.
                var po = map.PostOffice;
                double Mean(int id) => map.Destinations.Where(d => d.Address.District == id)
                    .Average(d => Math.Abs(d.MailboxX - po.SpawnPadX) + Math.Abs(d.MailboxZ - po.SpawnPadZ));
                Assert.True(Mean(1) < Mean(map.Districts.Count), $"seed {seed}: district 1 is not the nearest");
                // Every street segment and lot tile is marked with its district.
                foreach (var d in map.Destinations)
                    Assert.Equal(d.Address.District, map.TileDistrict[d.Lot.Y * map.Cols + d.Lot.X]);
            }
        }

        [Fact]
        public void NumbersRunFromTheWestEnd_OddNorthEvenSouth()
        {
            var map = WorldGenerator.Generate(Db, 7);
            foreach (var group in map.Destinations.Where(d => !d.IsPoBoxBank && !d.IsDock).GroupBy(d => d.Street.Name))
            {
                static bool IsOddSide(DestinationDef d) =>
                    d.Building.CenterZ < d.MailboxZ - 0.01f
                    || (MathF.Abs(d.Building.CenterZ - d.MailboxZ) <= 0.01f && d.Building.CenterX < d.MailboxX);

                foreach (var d in group)
                    Assert.Equal(IsOddSide(d) ? 1 : 0, d.Address.Number % 2);
                foreach (bool side in new[] { true, false })
                {
                    var row = group.Where(d => IsOddSide(d) == side)
                        .OrderBy(d => d.MailboxX).ThenBy(d => d.MailboxZ)
                        .Select(d => d.Address.Number).ToList();
                    for (int i = 0; i < row.Count; i++) Assert.Equal(side ? 2 * i + 1 : 2 * i + 2, row[i]);
                }
            }
        }

        [Fact]
        public void ARunIsPlayedOnTheTown_MailComesAndIsDelivered()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 11, MapId = WorldGenerator.SmallIsland, Raids = false, QuickStart = true });
            Assert.Equal(WorldGenerator.SmallIsland, world.Map.Id);
            Assert.Equal(WorldGenerator.Generate(Db, 11).MapHash, world.Map.MapHash);
            var host = world.AddPlayer("host")!;
            for (int i = 0; i < 30 * 30 && world.Intake.EntryCount == 0; i++) world.Step();
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.True(world.Intake.EntryCount > 0);

            // A letter for the farthest house, walked there from the pad along the tile paths.
            var far = world.Map.Houses.OrderByDescending(d => Math.Abs(d.MailboxX - host.Move.X) + Math.Abs(d.MailboxZ - host.Move.Z)).First();
            var letter = TestContent.Mail("letter", far.Address, 990001, world.Run.Shift);
            Assert.True(world.Give(host.Hotbar, ItemStack.OfMail(letter)));
            Assert.True(SimDriver.WalkTo(world, host, far.MailboxX, far.MailboxZ, stopDistance: 1.5f, maxTicks: 6000, sprint: true));
            var entry = host.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Mail && e.Stack.Address == far.Address);
            world.Events.Clear();
            world.Submit(host.Id, SimRequest.Deliver(1, host.Hotbar.Id, entry.EntryId, far.Id));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, world.Events.OfType<RequestResultEvent>().Single(e => e.RequestId == 1).Result);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void MailGoesOnlyToTheDistrictsOpenByTheShift(int shift)
        {
            // Doc 01 §1.2: district N opens in shift N; until then no mail is addressed to its houses.
            var world = new SimWorld(Db, new SimSettings { Seed = 5, MapId = WorldGenerator.SmallIsland, Raids = false });
            var host = world.AddPlayer("host")!;
            world.SetPlaytest(host, PlaytestFlags.None, shift);
            world.Submit(host.Id, SimRequest.StartRun(1));
            world.Step();
            world.Submit(host.Id, SimRequest.SetReady(2, true));
            world.Step();
            Assert.Equal((RunPhase.Delivery, shift), (world.Run.Phase, world.Run.Shift));
            SimDriver.StepTicks(world, 90 * 30);
            var districts = world.Intake.Entries.Where(e => e.Stack.Kind == StackKind.Mail).Select(e => e.Stack.Address.District).ToList();
            Assert.NotEmpty(districts);
            Assert.All(districts, d => Assert.InRange(d, 1, shift));
            // The newest district gets its share at once.
            Assert.Contains(shift, districts);
        }
        [Fact]
        public void EveryTownOfFiftySeeds_HasABusinessDockOnTheBeachOverDeepWater_FromShiftFour()
        {
            var path = new System.Collections.Generic.List<(float X, float Z)>();
            for (uint seed = 1; seed <= 50; seed++)
            {
                var map = WorldGenerator.Generate(Db, seed);
                var dock = Assert.Single(map.Destinations, d => d.IsDock);
                Assert.Equal(("business_dock", WorldGenerator.DockShift), (dock.Type.Id, map.OpensAt(dock)));
                int tx = (int)MathF.Floor(dock.MailboxX / SimConstants.TileSize), tz = (int)MathF.Floor(dock.MailboxZ / SimConstants.TileSize);
                // At the quay's edge: open ground under it, deep water in front, walked to from the Post Office.
                Assert.False(map.IsSolid(tx, tz) || map.IsWater(tx, tz));
                Assert.Equal(TileType.DeepWater, map.GetTile(tx, tz + 1));
                Assert.True(TilePathfinder.Find(map, map.PostOffice.SpawnPadX, map.PostOffice.SpawnPadZ, dock.MailboxX, dock.MailboxZ, path), $"seed {seed}: no walk to the dock");
            }
        }

        [Theory]
        [InlineData(42u, "twin")]
        [InlineData(7u, "L")]
        [InlineData(101u, "hook")]
        [InlineData(202u, "comma")]
        public void CanonicalSmallIslandSeeds_MeetV02ReliefAndOrganicTownInvariants(uint seed, string expectedArchetype)
        {
            Assert.Equal(expectedArchetype, WorldGenerator.SmallIslandArchetype(seed));
            var map = WorldGenerator.Generate(Db, seed);
            var repeat = WorldGenerator.Generate(Db, seed);

            // Bit-identical determinism across repeated calls.
            Assert.Equal(map.MapHash, repeat.MapHash);
            Assert.Equal(map.CornerCm, repeat.CornerCm);
            Assert.Equal(map.Tiles, repeat.Tiles);

            Assert.Null(WorldGenerator.Validate(map));
            Assert.Equal((WorldGenerator.SmallCols, WorldGenerator.SmallRows), (map.Cols, map.Rows));
            Assert.NotNull(map.Relief);
            Assert.Equal(1, map.Routes.Components());

            var stats = WorldGenerator.ComputeReliefStats(map);
            Assert.Equal(1, stats.LandComponents);
            Assert.Equal(0, stats.MinHeightCm);
            Assert.InRange(stats.MaxHeightM, 11.0f, 14.2f);
            Assert.True(stats.MaxStreetStepCm <= 20, $"seed {seed}: max street grade {stats.MaxStreetGradePct:F1}% > 10.0%");
            Assert.Equal(0, stats.CliffTiles);
            Assert.True(stats.MaxLotSpreadCm <= 98, $"seed {seed}: max lot spread {stats.MaxLotSpreadCm} cm > 98 cm");

            // Water and beach corners stay pinned at 0 cm; zero interior cliff tiles.
            for (int tz = 0; tz < map.Rows; tz++)
            {
                for (int tx = 0; tx < map.Cols; tx++)
                {
                    var t = map.GetTile(tx, tz);
                    if (t is TileType.Water or TileType.DeepWater or TileType.Beach)
                    {
                        Assert.Equal((short)0, map.CornerHeightCm(tx, tz));
                        Assert.Equal((short)0, map.CornerHeightCm(tx + 1, tz));
                        Assert.Equal((short)0, map.CornerHeightCm(tx, tz + 1));
                        Assert.Equal((short)0, map.CornerHeightCm(tx + 1, tz + 1));
                    }
                    else
                    {
                        Assert.False(map.IsCliff(tx, tz), $"seed {seed}: cliff at ({tx},{tz})");
                    }
                }
            }

            // 31..38 organically spread hillside houses (excluding PO Box Bank and Business Dock).
            // V-09 slope-aware reachability catches an unreachable >60 cm roadside verge on seed 202 attempt 0,
            // advancing seed 202 to attempt 1 (31 fully reachable houses).
            int houses = map.Destinations.Count(d => !d.IsDock && !d.IsPoBoxBank);
            Assert.InRange(houses, 31, 38);
            Assert.Single(map.Destinations, d => d.IsPoBoxBank);
            Assert.Single(map.Destinations, d => d.IsDock);
        }

        /// <summary>The dock's number is past the whole street's, not its segment's: seed 15 had "14 Heron Bend" for a house and the dock.</summary>
        [Theory]
        [InlineData(15u)]
        [InlineData(132u)]
        public void NoTwoDestinations_ShareALabel(uint seed)
        {
            var map = WorldGenerator.Generate(Db, seed);
            Assert.Equal(map.Destinations.Count, map.Destinations.Select(d => map.FormatAddress(d.Address)).Distinct().Count());
        }

        [Fact]
        public void GoldenMapHashes_SeedsOneToSixteen_AreUnchanged()
        {
            // Seed 13 updated for V-09: slope-aware Validate catches a >60 cm unreachable verge on attempt 0
            // and advances to attempt 1; seeds 1–12 and 14–16 are unchanged.
            ulong[] expected =
            {
                0x0d0928e6e2c4c90dUL, 0x9d8ae49bcf4cea40UL, 0xdaf780d4c47ba8b5UL, 0xa15e02a2f2df795cUL,
                0xd95db1caae54e030UL, 0x60e831d74db5f5dfUL, 0x4a9f71bdaa329c52UL, 0x336758bd3502f165UL,
                0xe6f95605f17dd3f2UL, 0x9b765d4784520776UL, 0x7b505c6ae2eaf4cbUL, 0x44ceda8451908ac6UL,
                0x17a47331e1c7b73eUL, 0x7ce62dad1b8b86f5UL, 0x32d445827fdb20d8UL, 0x8245b63bd9a12fa5UL,
            };
            for (uint seed = 1; seed <= expected.Length; seed++)
                Assert.Equal(expected[seed - 1], WorldGenerator.Generate(Db, seed).MapHash);
        }
    }
}
