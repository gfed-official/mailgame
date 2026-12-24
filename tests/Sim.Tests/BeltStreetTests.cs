using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Ground conveyor belts on streets: axis classification across real and edge-case maps,
    /// placement on any street tile in all 4 rotations (both axes, junctions, L-corners, both tiers),
    /// in-place re-orient/replace across streets, drag lines across streets and through junctions,
    /// preserved elevated/underground/non-belt behaviour, no walker carry on street belts,
    /// and mail flow + corner + mailbox delivery across streets.
    /// </summary>
    public class BeltStreetTests
    {
        private const int Tps = 30;
        private const int East = 0, South = 1, West = 2, North = 3;

        private uint _nextMail = 998000;

        private static ContentDb Db => TestContent.Db;
        private static BuildingDef BeltMk1 => Db.Building("belt_mk1");
        private static BuildingDef BeltMk2 => Db.Building("belt_mk2");
        private static BuildingDef Elevated => Db.Building("belt_mk1_elevated");
        private static BuildingDef Ramp => Db.Building("belt_mk1_ramp");
        private static BuildingDef PipeUnder => Db.Building("pipe_underground");
        private static BuildingDef Pipe => Db.Building("pipe");
        private static BuildingDef Wall => Db.Building("wall_wood");
        private static BuildingDef Splitter => Db.Building("splitter");
        private static BuildingDef Merger => Db.Building("merger");
        private static BuildingDef Sorter => Db.Building("address_sorter_mk1");
        private static BuildingDef Inserter => Db.Building("inserter");

        private static (SimWorld World, Player Host) InPrep(string mapId = "test_street", uint seed = 7, bool unlockAll = false)
        {
            var world = new SimWorld(Db, new SimSettings { MapId = mapId, Seed = seed, Raids = false });
            var host = world.AddPlayer("host")!;
            if (unlockAll && !world.Unlimited)
            {
                world.SetPlaytest(host, PlaytestFlags.AllUnlocks, startShift: 5, startWallet: 50000);
            }
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            if (unlockAll && !world.Unlimited)
            {
                SimDriver.Teleport(host, world.Map.PostOffice.ShopX + 1.5f, world.Map.PostOffice.ShopZ);
                SimDriver.StepTicks(world, 2);
                foreach (var bp in new[] { "bp_fast_belts", "bp_pipes", "bp_sorting" })
                {
                    var item = Db.ShopItem(bp);
                    if (world.Economy.Wallet < item.Price) world.Economy.AddLoot(item.Price);
                    Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Buy(0, item.Index)));
                }
            }
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("plank"), 60)));
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("iron_ingot"), 60)));
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("log"), 30)));
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("stone"), 30)));
            return (world, host);
        }

        private static OpResult Put(SimWorld world, Player host, BuildingDef def, int tx, int tz, int rotation)
        {
            SimDriver.Teleport(host, TileCentre(tx), TileCentre(tz));
            SimDriver.StepTicks(world, 2);
            return SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, def.Index, tx, tz, rotation));
        }

        private static OpResult PutBeside(SimWorld world, Player host, BuildingDef def, int tx, int tz, int rotation)
        {
            SimDriver.Teleport(host, TileCentre(tx) + 2.2f, TileCentre(tz) + 2.2f);
            SimDriver.StepTicks(world, 2);
            return SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, def.Index, tx, tz, rotation));
        }

        private static WorldMap SyntheticMap(int cols, int rows, TileType[] tiles, DestinationDef[]? destinations = null) =>
            new WorldMap
            {
                Id = "synthetic",
                Name = "Synthetic",
                Cols = cols,
                Rows = rows,
                Tiles = tiles,
                TileDistrict = new byte[cols * rows],
                Destinations = destinations ?? Array.Empty<DestinationDef>(),
            };

        private static void FillRect(TileType[] tiles, int cols, int x0, int z0, int w, int h, TileType type)
        {
            for (int z = z0; z < z0 + h; z++)
                for (int x = x0; x < x0 + w; x++)
                    tiles[z * cols + x] = type;
        }

        private static void Stand(SimWorld world, Player p, int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.QueueInput(p.Id, new PlayerInput { Seq = p.LastQueuedSeq + 1, Yaw = p.Move.Yaw });
                world.Step();
            }
        }

        // --- 1. Axis classification across real generated maps and edge cases --------------------

        [Fact]
        public void StreetAxis_ClassifiesEveryTile_OnTestStreet_DebugWorld_SmallIsland_LargeIsland_AndDailySeed()
        {
            var maps = new List<(string Label, WorldMap Map)>
            {
                ("test_street", Db.Map("test_street")),
                ("debug_world", Db.Map("debug_world")),
            };
            foreach (uint seed in new uint[] { 1, 2, 7, 13, 42 })
                maps.Add(($"small#{seed}", WorldGenerator.Generate(Db, seed)));
            // Include multiple Large Island seeds spanning both through-inlets and road-round-inlet bends.
            bool sawInletRoad = false, sawThroughInlet = false;
            for (uint seed = 1; seed <= 12; seed++)
            {
                var large = LargeIslandGenerator.Generate(Db, seed);
                maps.Add(($"large#{seed}", large));
                if (large.FerryLanes.Count == 0) sawInletRoad = true;
                else sawThroughInlet = true;
            }
            Assert.True(sawInletRoad, "expected at least one Large Island seed with a road around the inlet head");
            Assert.True(sawThroughInlet, "expected at least one Large Island seed with a through-inlet");

            // Daily Seed (UTC day hash on Small Island).
            uint dailySeed = RunModes.DailySeed(RunModes.Day(new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc)));
            maps.Add(($"daily#{dailySeed}", WorldGenerator.Generate(Db, dailySeed)));

            foreach (var (label, map) in maps)
            {
                int ewCount = 0, nsCount = 0, juncCount = 0;
                for (int z = 0; z < map.Rows; z++)
                {
                    for (int x = 0; x < map.Cols; x++)
                    {
                        var tile = map.GetTile(x, z);
                        var axis = map.StreetAxis(x, z);
                        if (tile != TileType.Street)
                        {
                            Assert.Equal(StreetAxisKind.None, axis);
                            continue;
                        }
                        Assert.NotEqual(StreetAxisKind.None, axis);
                        if (axis == StreetAxisKind.EastWest) ewCount++;
                        else if (axis == StreetAxisKind.NorthSouth) nsCount++;
                        else juncCount++;
                    }
                }
                Assert.True(ewCount > 0, $"{label}: expected east-west street tiles");

                // Out of bounds is always None.
                Assert.Equal(StreetAxisKind.None, map.StreetAxis(-1, 0));
                Assert.Equal(StreetAxisKind.None, map.StreetAxis(map.Cols, 0));
                Assert.Equal(StreetAxisKind.None, map.StreetAxis(0, -1));
                Assert.Equal(StreetAxisKind.None, map.StreetAxis(0, map.Rows));

                // Every street rect's straight interior tiles must classify as that rect's axis,
                // and every overlap of an EW street rect with an NS street rect (crossings and bends) must be Junction.
                var ewRects = map.Streets.Where(s => s.Rect.W > WorldMap.StreetWidth && s.Rect.H <= WorldMap.StreetWidth).ToList();
                var nsRects = map.Streets.Where(s => s.Rect.H > WorldMap.StreetWidth && s.Rect.W <= WorldMap.StreetWidth).ToList();

                foreach (var ew in ewRects)
                {
                    foreach (var ns in nsRects)
                    {
                        // Overlap or abutment (e.g. debug_world's T-junctions/L-corners where an NS rect abuts an EW rect).
                        int ox0 = Math.Max(ew.Rect.X, ns.Rect.X), ox1 = Math.Min(ew.Rect.X + ew.Rect.W, ns.Rect.X + ns.Rect.W);
                        int oz0 = Math.Max(ew.Rect.Y, ns.Rect.Y), oz1 = Math.Min(ew.Rect.Y + ew.Rect.H, ns.Rect.Y + ns.Rect.H);
                        bool touchesVertically = ox0 < ox1 && (ns.Rect.Y == ew.Rect.Y + ew.Rect.H || ns.Rect.Y + ns.Rect.H == ew.Rect.Y);
                        if (ox0 < ox1 && oz0 < oz1)
                        {
                            for (int z = oz0; z < oz1; z++)
                                for (int x = ox0; x < ox1; x++)
                                    Assert.Equal(StreetAxisKind.Junction, map.StreetAxis(x, z));
                        }
                        else if (touchesVertically)
                        {
                            for (int z = ew.Rect.Y; z < ew.Rect.Y + ew.Rect.H; z++)
                                for (int x = ox0; x < ox1; x++)
                                    Assert.Equal(StreetAxisKind.Junction, map.StreetAxis(x, z));
                        }
                    }
                }

                // Check every non-abutted interior tile on EW and NS street rects matches its rect's axis,
                // and verify each orientation has straight interior tiles whenever such rects exist.
                bool anyEwStraight = false;
                foreach (var ew in ewRects)
                {
                    for (int x = ew.Rect.X; x < ew.Rect.X + ew.Rect.W; x++)
                    {
                        int z = ew.Rect.Y;
                        if (map.GetTile(x, z - 1) != TileType.Street && map.GetTile(x, z + ew.Rect.H) != TileType.Street)
                        {
                            Assert.Equal(StreetAxisKind.EastWest, map.StreetAxis(x, z));
                            Assert.Equal(StreetAxisKind.EastWest, map.StreetAxis(x, z + ew.Rect.H - 1));
                            anyEwStraight = true;
                        }
                    }
                }
                if (ewRects.Count > 0) Assert.True(anyEwStraight, $"{label}: no EW street had a straight tile");

                bool anyNsStraight = false;
                foreach (var ns in nsRects)
                {
                    for (int z = ns.Rect.Y; z < ns.Rect.Y + ns.Rect.H; z++)
                    {
                        int x = ns.Rect.X;
                        if (map.GetTile(x - 1, z) != TileType.Street && map.GetTile(x + ns.Rect.W, z) != TileType.Street)
                        {
                            Assert.Equal(StreetAxisKind.NorthSouth, map.StreetAxis(x, z));
                            Assert.Equal(StreetAxisKind.NorthSouth, map.StreetAxis(x + ns.Rect.W - 1, z));
                            anyNsStraight = true;
                        }
                    }
                }
                if (nsRects.Count > 0) Assert.True(anyNsStraight, $"{label}: no NS street had a straight tile");

                if (label != "test_street")
                {
                    Assert.True(nsCount > 0, $"{label}: expected north-south street tiles");
                    Assert.True(juncCount > 0, $"{label}: expected junction/corner street tiles");
                }
                else
                {
                    // Test street has only Larch Lane (straight east-west from x=0 to x=45, touching both grid edges).
                    Assert.Equal(0, nsCount);
                    Assert.Equal(0, juncCount);
                    Assert.Equal(StreetAxisKind.EastWest, map.StreetAxis(0, 13));
                    Assert.Equal(StreetAxisKind.EastWest, map.StreetAxis(map.Cols - 1, 14));
                }
            }

            // Explicitly verify debug_world's L-corners (Cobble Hill x Ropewalk/Fern Hollow) and T-junctions (Beacon x Anvil/Quayside).
            var dbg = Db.Map("debug_world");
            Assert.Equal(StreetAxisKind.Junction, dbg.StreetAxis(20, 4));
            Assert.Equal(StreetAxisKind.Junction, dbg.StreetAxis(21, 5));
            Assert.Equal(StreetAxisKind.Junction, dbg.StreetAxis(46, 4));
            Assert.Equal(StreetAxisKind.Junction, dbg.StreetAxis(47, 5));
            Assert.Equal(StreetAxisKind.Junction, dbg.StreetAxis(28, 18));
            Assert.Equal(StreetAxisKind.Junction, dbg.StreetAxis(29, 19));
            Assert.Equal(StreetAxisKind.EastWest, dbg.StreetAxis(27, 18));
            Assert.Equal(StreetAxisKind.NorthSouth, dbg.StreetAxis(28, 20));
            Assert.Equal(StreetAxisKind.EastWest, dbg.StreetAxis(22, 4));
            Assert.Equal(StreetAxisKind.NorthSouth, dbg.StreetAxis(20, 6));
        }

        [Fact]
        public void StreetAxis_HandlesGridEdges_DeadEnds_AndAmbiguousShapesSafely()
        {
            const int cols = 20, rows = 20;
            var tiles = new TileType[cols * rows];
            // 1. Straight EW road running right along the north grid edge (z = 0..1, x = 0..8) with dead-end at x = 8.
            FillRect(tiles, cols, 0, 0, 9, 2, TileType.Street);
            // 2. Straight NS road running right along the west grid edge (x = 0..1, z = 6..15), clipped to 1-wide at bottom? No, full 2-wide to edge.
            FillRect(tiles, cols, 0, 6, 2, 10, TileType.Street);
            // 3. L-corner right at the south-east grid edge: EW (12..19, 18..19) meeting NS (18..19, 12..19).
            FillRect(tiles, cols, 12, 18, 8, 2, TileType.Street);
            FillRect(tiles, cols, 18, 12, 2, 8, TileType.Street);
            // 4. Isolated ambiguous 2x2 street square (10..11, 8..9) and 1x1 tile (15, 5): neither axis > 2 -> Junction (refused).
            FillRect(tiles, cols, 10, 8, 2, 2, TileType.Street);
            tiles[5 * cols + 15] = TileType.Street;
            // 5. 1-tile-wide street along the north grid edge (x = 12..17, z = 0).
            FillRect(tiles, cols, 12, 0, 6, 1, TileType.Street);

            var map = SyntheticMap(cols, rows, tiles);
            // Edge-hugging EW road including both grid-edge and dead-end tiles.
            Assert.Equal(StreetAxisKind.EastWest, map.StreetAxis(0, 0));
            Assert.Equal(StreetAxisKind.EastWest, map.StreetAxis(4, 1));
            Assert.Equal(StreetAxisKind.EastWest, map.StreetAxis(8, 0));
            // Edge-hugging NS road.
            Assert.Equal(StreetAxisKind.NorthSouth, map.StreetAxis(0, 6));
            Assert.Equal(StreetAxisKind.NorthSouth, map.StreetAxis(1, 15));
            // Edge L-corner: 2x2 corner is Junction, legs are their straight axes.
            Assert.Equal(StreetAxisKind.Junction, map.StreetAxis(18, 18));
            Assert.Equal(StreetAxisKind.Junction, map.StreetAxis(19, 19));
            Assert.Equal(StreetAxisKind.EastWest, map.StreetAxis(17, 19));
            Assert.Equal(StreetAxisKind.NorthSouth, map.StreetAxis(19, 17));
            // Ambiguous 2x2 and 1x1 shapes default safely to Junction.
            Assert.Equal(StreetAxisKind.Junction, map.StreetAxis(10, 8));
            Assert.Equal(StreetAxisKind.Junction, map.StreetAxis(11, 9));
            Assert.Equal(StreetAxisKind.Junction, map.StreetAxis(15, 5));
            // 1-wide edge road along z=0.
            Assert.Equal(StreetAxisKind.EastWest, map.StreetAxis(12, 0));
            Assert.Equal(StreetAxisKind.EastWest, map.StreetAxis(17, 0));
        }

        // --- 2. Placement, re-orient, replace, drag, and non-belt rules --------------------------

        [Fact]
        public void GroundBelts_PlaceOnAnyStreetTile_AllRotations_AllTiers()
        {
            // Content flag check: only 1x1 flat ground belts carry StreetAlong.
            var streetAlongDefs = Db.Buildings.Where(b => b.StreetAlong).Select(b => b.Id).OrderBy(x => x).ToArray();
            Assert.Equal(new[] { "belt_mk1", "belt_mk2" }, streetAlongDefs);

            // Use debug_world (has straight EW Beacon Road, straight NS Anvil Close, T-junction (28,18), L-corner (20,4)).
            var (world, host) = InPrep(mapId: "debug_world", unlockAll: true);
            const int ewX = 10, ewZ = 18;   // straight East-West Beacon Road
            const int nsX = 28, nsZ = 24;   // straight North-South Anvil Close
            const int tJuncX = 28, tJuncZ = 18;
            const int cornerX = 20, cornerZ = 4;

            Assert.Equal(StreetAxisKind.EastWest, world.Map.StreetAxis(ewX, ewZ));
            Assert.Equal(StreetAxisKind.NorthSouth, world.Map.StreetAxis(nsX, nsZ));
            Assert.Equal(StreetAxisKind.Junction, world.Map.StreetAxis(tJuncX, tJuncZ));
            Assert.Equal(StreetAxisKind.Junction, world.Map.StreetAxis(cornerX, cornerZ));

            foreach (var def in new[] { BeltMk1, BeltMk2 })
            {
                // Straight EW street, straight NS street, T-junction, and L-corner: all 4 rotations are OK.
                foreach (var (tx, tz) in new[] { (ewX, ewZ), (nsX, nsZ), (tJuncX, tJuncZ), (cornerX, cornerZ) })
                {
                    for (int rot = 0; rot < 4; rot++)
                    {
                        Assert.Equal(OpResult.Ok, Put(world, host, def, tx, tz, rot));
                        Assert.Equal((def, (byte)rot), (world.Constructs.At(tx, tz)!.Def, world.Constructs.At(tx, tz)!.Rotation));
                        Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RemoveConstruct(0, tx, tz)));
                    }
                }
            }
        }

        [Fact]
        public void ReplacingOrReorienting_AStreetBelt_AllowsAnyRotationAndUpgrade()
        {
            var (world, host) = InPrep(mapId: "test_street", unlockAll: true);
            const int tx = 14, tz = 13; // Larch Lane, East-West

            Assert.Equal(OpResult.Ok, Put(world, host, BeltMk1, tx, tz, East));
            world.DamageConstruct(world.Constructs.At(tx, tz)!, 30);
            Assert.Equal(50, world.Constructs.At(tx, tz)!.Hp);

            // Re-orienting across the street (South, then North) succeeds free and keeps HP.
            Assert.Equal(OpResult.Ok, Put(world, host, BeltMk1, tx, tz, South));
            Assert.Equal((BeltMk1, (byte)South, 50), (world.Constructs.At(tx, tz)!.Def, world.Constructs.At(tx, tz)!.Rotation, world.Constructs.At(tx, tz)!.Hp));
            Assert.Equal(OpResult.Ok, Put(world, host, BeltMk1, tx, tz, North));
            Assert.Equal((BeltMk1, (byte)North, 50), (world.Constructs.At(tx, tz)!.Def, world.Constructs.At(tx, tz)!.Rotation, world.Constructs.At(tx, tz)!.Hp));

            // Re-orienting along the street (West) still succeeds free and keeps HP.
            Assert.Equal(OpResult.Ok, Put(world, host, BeltMk1, tx, tz, West));
            Assert.Equal((BeltMk1, (byte)West, 50), (world.Constructs.At(tx, tz)!.Def, world.Constructs.At(tx, tz)!.Rotation, world.Constructs.At(tx, tz)!.Hp));

            // Upgrading to Fast Belt across the street succeeds.
            Assert.Equal(OpResult.Ok, Put(world, host, BeltMk2, tx, tz, South));
            Assert.Equal((BeltMk2, (byte)South), (world.Constructs.At(tx, tz)!.Def, world.Constructs.At(tx, tz)!.Rotation));

            // Re-orienting Fast Belt along the street succeeds too.
            Assert.Equal(OpResult.Ok, Put(world, host, BeltMk2, tx, tz, East));
            Assert.Equal((BeltMk2, (byte)East), (world.Constructs.At(tx, tz)!.Def, world.Constructs.At(tx, tz)!.Rotation));
        }

        [Fact]
        public void PlaceLine_AlongAcrossAndThroughJunctions_BuildsAllTiles()
        {
            var (world, host) = InPrep(mapId: "debug_world", unlockAll: true);

            // Drag along East-West Beacon Road (10..13, 18), rotation East: all 4 build.
            SimDriver.Teleport(host, TileCentre(12), TileCentre(18));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 10, 18, 13, 18, East)));
            for (int x = 10; x <= 13; x++)
                Assert.Equal((BeltMk1, (byte)East), (world.Constructs.At(x, 18)!.Def, world.Constructs.At(x, 18)!.Rotation));

            // Drag across East-West Beacon Road (15, 17) -> (15, 19), rotation South: all 3 tiles build (verge + both street lanes).
            SimDriver.Teleport(host, TileCentre(15), TileCentre(18));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 15, 17, 15, 19, South)));
            for (int z = 17; z <= 19; z++)
                Assert.Equal((BeltMk1, (byte)South), (world.Constructs.At(15, z)!.Def, world.Constructs.At(15, z)!.Rotation));

            // Drag across North-South Anvil Close (28, 24) -> (29, 24), rotation East: both tiles build.
            SimDriver.Teleport(host, TileCentre(28), TileCentre(24));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 28, 24, 29, 24, East)));
            for (int x = 28; x <= 29; x++)
                Assert.Equal((BeltMk1, (byte)East), (world.Constructs.At(x, 24)!.Def, world.Constructs.At(x, 24)!.Rotation));

            // Drag east through the Anvil Close T-junction (27..30, 18): all 4 tiles build including junction 28..29.
            SimDriver.Teleport(host, TileCentre(28), TileCentre(18));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 27, 18, 30, 18, East)));
            for (int x = 27; x <= 30; x++)
                Assert.Equal((BeltMk1, (byte)East), (world.Constructs.At(x, 18)!.Def, world.Constructs.At(x, 18)!.Rotation));

            // Drag through the Cobble Hill / Ropewalk L-corner (20..22, 4): all 3 tiles build including L-corner 20..21.
            SimDriver.Teleport(host, TileCentre(21), TileCentre(4));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 20, 4, 22, 4, East)));
            for (int x = 20; x <= 22; x++)
                Assert.Equal((BeltMk1, (byte)East), (world.Constructs.At(x, 4)!.Def, world.Constructs.At(x, 4)!.Rotation));
        }

        [Fact]
        public void ElevatedBeltAndBuriedPipe_StillPlaceAnywhereOnStreet_AndNonBeltsKeepOnStreet()
        {
            var (world, host) = InPrep(mapId: "debug_world", unlockAll: true);
            const int ewX = 12, ewZ = 18;
            const int juncX = 28, juncZ = 18;

            // Elevated belt and buried pipe place across straight streets and on junctions in any direction.
            foreach (var def in new[] { Elevated, PipeUnder })
            {
                Assert.Equal(OpResult.Ok, Put(world, host, def, ewX, ewZ, South));
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RemoveConstruct(0, ewX, ewZ)));
                Assert.Equal(OpResult.Ok, Put(world, host, def, juncX, juncZ, East));
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RemoveConstruct(0, juncX, juncZ)));
            }

            // Walls, splitters, mergers, sorters, inserters, ramps, regular pipes still get OpResult.OnStreet (including on junctions).
            foreach (var def in new[] { Wall, Splitter, Merger, Inserter, Pipe })
            {
                Assert.Equal(OpResult.OnStreet, PutBeside(world, host, def, ewX, ewZ, East));
                Assert.Equal(OpResult.OnStreet, PutBeside(world, host, def, juncX, juncZ, East));
            }
            Assert.Equal(OpResult.OnStreet, PutBeside(world, host, Sorter, ewX, ewZ, East));
            Assert.Equal(OpResult.OnStreet, PutBeside(world, host, Ramp, ewX, ewZ, East));
            Assert.Equal(OpResult.OnStreet, PutBeside(world, host, Ramp, ewX, ewZ - 1, South));
        }

        // --- 3. Walker carry rule ----------------------------------------------------------------

        [Fact]
        public void WalkerStandingOnStreetBelt_IsNotCarried_WhileOffStreetBeltStillCarries()
        {
            var (world, host) = InPrep(mapId: "test_street", unlockAll: true);
            const int streetZ = 13, vergeZ = 12;

            // Lay ground belts (Mk1 and Mk2) along Larch Lane (z=13) and an off-street belt on the verge (z=12).
            SimDriver.Teleport(host, TileCentre(7), TileCentre(streetZ));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 5, streetZ, 7, streetZ, East)));
            Assert.Equal(OpResult.Ok, Put(world, host, BeltMk2, 8, streetZ, East));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 5, vergeZ, 8, vergeZ, East)));
            world.Step();

            // 1. Standing on the street Mk1 belt: server does NOT move the carrier, and belt is still walkable.
            float sx = TileCentre(6), sz = TileCentre(streetZ);
            SimDriver.Teleport(host, sx, sz);
            Stand(world, host, Tps);
            Assert.Equal(sx, host.Move.X, 3);
            Assert.Equal(sz, host.Move.Z, 3);
            Assert.True(host.Move.Grounded);

            // 2. Standing on the street Mk2 belt and on an across-street belt: also NOT moved.
            float fx = TileCentre(8);
            SimDriver.Teleport(host, fx, sz);
            Stand(world, host, Tps);
            Assert.Equal(fx, host.Move.X, 3);
            Assert.Equal(sz, host.Move.Z, 3);

            Assert.Equal(OpResult.Ok, Put(world, host, BeltMk1, 9, streetZ, South));
            world.Step();
            float ax = TileCentre(9);
            SimDriver.Teleport(host, ax, sz);
            Stand(world, host, Tps);
            Assert.Equal(ax, host.Move.X, 3);
            Assert.Equal(sz, host.Move.Z, 3);

            // 3. PlayerMovement.Step directly (shared by client prediction): no carry on street belt, full walking over it.
            var c = MoveConstants.From(Db);
            var s = new PlayerMoveState { X = sx, Z = sz, Grounded = true };
            for (int i = 0; i < Tps; i++) PlayerMovement.Step(ref s, new PlayerInput(), world.Map, 1f, c, world.Constructs);
            Assert.Equal((sx, sz), (s.X, s.Z));

            // Walking east across the street belt moves at exact walk speed (not walk + belt speed, not blocked).
            var walk = new PlayerInput { MoveX = PlayerInput.QuantizeAxis(1f) };
            float beforeWalk = s.X;
            for (int i = 0; i < 15; i++) PlayerMovement.Step(ref s, walk, world.Map, 1f, c, world.Constructs);
            Assert.InRange(s.X - beforeWalk, 15 * SimConstants.TickDt * c.WalkSpeed - 0.05f, 15 * SimConstants.TickDt * c.WalkSpeed + 0.05f);

            // 4. Off-street belt on the verge STILL carries the walker at 2 m/s.
            float vx = TileCentre(5), vz = TileCentre(vergeZ);
            SimDriver.Teleport(host, vx, vz);
            Stand(world, host, 1);
            float startX = host.Move.X;
            Stand(world, host, Tps);
            Assert.InRange(host.Move.X - startX, 1.95f, 2.05f);
            Assert.Equal(vz, host.Move.Z, 3);
        }

        // --- 4. Mail flow & mailbox delivery -----------------------------------------------------

        [Fact]
        public void MailFlowsAlongStreetBelt_IntoVergeBelt_AndDeliversToMailbox()
        {
            // 1. On test_street: mail flows freely along a ground belt on Larch Lane (both Mk1 and Mk2).
            {
                var (tw, th) = InPrep(mapId: "test_street", unlockAll: true);
                SimDriver.Teleport(th, TileCentre(12), TileCentre(13));
                SimDriver.StepTicks(tw, 2);
                Assert.Equal(OpResult.Ok, SimDriver.Request(tw, th, SimRequest.PlaceLine(0, BeltMk1.Index, 10, 13, 13, 13, East)));
                Assert.Equal(OpResult.Ok, Put(tw, th, BeltMk2, 14, 13, East));
                tw.Step();
                var mk1Seg = tw.Belts.SegmentAt(10, 13)!;
                var mk2Seg = tw.Belts.SegmentAt(14, 13)!;
                Assert.Equal(4, mk1Seg.Tiles.Count);
                Assert.Same(mk2Seg, mk1Seg.Next);
                var house1 = tw.Map.Destinations.Single(d => d.Address.Number == 1);
                var letter = TestContent.Mail("letter", house1.Address, _nextMail++, tw.Run.Shift);
                Assert.True(tw.PutOnBelt(mk1Seg, letter));
                // 8 m at 2 m/s (4 s) + 2 m at 4 m/s (0.5 s) -> reaches end of Mk2 street belt within 6 s.
                SimDriver.StepTicks(tw, 6 * Tps);
                Assert.Equal(letter.Id, mk2Seg.Items.Single().Mail.Id);
            }

            // 2. On debug_world: a ground belt runs South along Anvil Close (29, 28..31), feeds directly onto a verge/grass
            //    belt at (29, 32) turning East and North into 1 Anvil Close's mailbox at (33, 26), and delivers + pays in Delivery.
            var (world, host) = InPrep(mapId: "debug_world", unlockAll: true);
            var dest = world.Map.Destinations.Single(d => d.Street.Name == "Anvil Close" && d.Address.Number == 1);
            Assert.Equal((33, 26), ((int)(dest.MailboxX / SimConstants.TileSize), (int)(dest.MailboxZ / SimConstants.TileSize)));

            SimDriver.Teleport(host, TileCentre(29), TileCentre(30));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 29, 28, 29, 31, South)));
            Assert.Equal(TileType.Street, world.Map.GetTile(29, 31));
            Assert.NotEqual(TileType.Street, world.Map.GetTile(29, 32));

            SimDriver.Teleport(host, TileCentre(31), TileCentre(32));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 29, 32, 32, 32, East)));
            SimDriver.Teleport(host, TileCentre(33), TileCentre(30));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 33, 32, 33, 27, North)));

            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            world.Step();

            var streetSeg = world.Belts.SegmentAt(29, 28)!;
            Assert.Equal(BeltEndKind.Mailbox, streetSeg.End);
            Assert.Equal(dest.Id, streetSeg.DestId);
            var mail = TestContent.Mail("letter", dest.Address, _nextMail++, world.Run.Shift);
            Assert.True(world.PutOnBelt(streetSeg, mail));

            int walletBefore = world.Economy.Wallet;
            bool delivered = false;
            for (int t = 0; t < 20 * Tps; t++)
            {
                world.Step();
                if (world.Events.OfType<DeliveredEvent>().Any(e => e.MailId == mail.Id && e.DestId == dest.Id))
                {
                    delivered = true;
                    break;
                }
            }
            Assert.True(delivered, "letter placed on street belt did not deliver to 1 Anvil Close's mailbox");
            Assert.True(world.Economy.Wallet > walletBefore);
        }

        private sealed class CapturingSink : IBeltSink
        {
            public readonly List<(int DestId, uint MailId)> Delivered = new List<(int, uint)>();
            public bool TryDeliver(BeltSegment segment, in BeltItem item) { Delivered.Add((segment.DestId, item.Mail.Id)); return true; }
            public void Moved(BeltSegment from, BeltSegment to, in BeltItem item) { }
            public bool TryStore(BeltSegment segment, in BeltItem item) => false;
            public void Took(BeltSegment from, in BeltItem item) { }
            public void Sorted(SorterNode sorter, int port, BeltSegment to, in BeltItem item) { }
        }

        [Fact]
        public void StreetBeltEndingFacingAMailbox_DirectlyFeedsAndDeliversToIt()
        {
            // Synthetic straight EW street (x = 2..6, z = 4..5) dead-ending directly in front of a mailbox at (7, 4).
            const int cols = 12, rows = 10;
            var tiles = new TileType[cols * rows];
            FillRect(tiles, cols, 2, 4, 5, 2, TileType.Street);
            var street = new StreetDef { Id = 1, Name = "Dead End Lane", District = 1, Rect = new TileRect(2, 4, 5, 2) };
            var dest = new DestinationDef
            {
                Id = 0,
                Type = Db.DestinationType("house"),
                Address = new AddressId(1, 1, 1),
                Street = street,
                Lot = new TileRect(7, 3, 4, 4),
                Building = new TileRect(8, 3, 3, 2),
                MailboxX = TileCentre(7),
                MailboxZ = TileCentre(4),
            };
            var map = SyntheticMap(cols, rows, tiles, new[] { dest });
            var constructs = new ConstructField(map);

            // Ground belts along the street ending at (6, 4) facing East directly into mailbox (7, 4).
            for (int x = 3; x <= 6; x++)
            {
                Assert.Equal(OpResult.Ok, CheckPlacement(map, constructs, BeltMk1, x, 4, East));
                constructs.Add(BeltMk1, x, 4, East, BeltMk1.Hp, 0);
            }
            Assert.Equal(OpResult.Ok, CheckPlacement(map, constructs, BeltMk1, 3, 5, North));

            var belts = new BeltNetwork(Db, map, constructs);
            belts.Compile();
            var seg = belts.SegmentAt(3, 4)!;
            Assert.Equal(4, seg.Tiles.Count);
            Assert.Equal(BeltEndKind.Mailbox, seg.End);
            Assert.Equal(dest.Id, seg.DestId);

            var mail = TestContent.Mail("letter", dest.Address, _nextMail++, shift: 1);
            Assert.True(belts.TryInsert(seg, mail, out _));
            var sink = new CapturingSink();
            for (uint tick = 1; tick <= 6 * Tps; tick++)
                belts.Step(SimConstants.TickDt, sink, tick);

            var hit = Assert.Single(sink.Delivered);
            Assert.Equal((dest.Id, mail.Id), hit);
        }

        [Fact]
        public void GroundBeltCrossingStreet_AndCornerOnStreet_DeliverToFarSideMailbox()
        {
            // 1. On debug_world:
            //    a) Straight crossing across Beacon Road (10, 17..19) South into 3 Beacon Road's mailbox (10, 20).
            //    b) Corner on Beacon Road: (13..15, 18) East -> (16, 18) South (curved corner on street) -> (16, 19) South into 1 Beacon Road's mailbox (16, 20).
            //    c) Corner on a T-junction: (26..27, 18) East -> (28, 18) South (corner on junction) -> (28, 19..20) South.
            var (world, host) = InPrep(mapId: "debug_world", unlockAll: true);
            var dest3 = world.Map.Destinations.Single(d => d.Street.Name == "Beacon Road" && d.Address.Number == 3);
            var dest1 = world.Map.Destinations.Single(d => d.Street.Name == "Beacon Road" && d.Address.Number == 1);
            Assert.Equal((10, 20), ((int)(dest3.MailboxX / SimConstants.TileSize), (int)(dest3.MailboxZ / SimConstants.TileSize)));
            Assert.Equal((16, 20), ((int)(dest1.MailboxX / SimConstants.TileSize), (int)(dest1.MailboxZ / SimConstants.TileSize)));

            // Straight crossing into 3 Beacon Road.
            SimDriver.Teleport(host, TileCentre(10), TileCentre(18));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 10, 17, 10, 19, South)));

            // Corner on Beacon Road turning south into 1 Beacon Road.
            SimDriver.Teleport(host, TileCentre(15), TileCentre(18));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 13, 18, 15, 18, East)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 16, 18, 16, 19, South)));

            // Corner on the Beacon Road / Anvil Close T-junction (28, 18).
            SimDriver.Teleport(host, TileCentre(27), TileCentre(18));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 26, 18, 27, 18, East)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, BeltMk1.Index, 28, 18, 28, 20, South)));

            // Enter Delivery so mailbox deliveries are accepted and paid.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            world.Step();

            var crossSeg = world.Belts.SegmentAt(10, 17)!;
            Assert.Equal(3, crossSeg.Tiles.Count);
            Assert.Equal(BeltEndKind.Mailbox, crossSeg.End);
            Assert.Equal(dest3.Id, crossSeg.DestId);

            var cornerSeg = world.Belts.SegmentAt(13, 18)!;
            Assert.Equal(5, cornerSeg.Tiles.Count);
            Assert.True(cornerSeg.HasCorners);
            Assert.Equal(TileType.Street, world.Map.GetTile(16, 18));
            Assert.Equal(BeltNetwork.TurnRight, world.Belts.TurnAt(16, 18));
            Assert.Equal(BeltEndKind.Mailbox, cornerSeg.End);
            Assert.Equal(dest1.Id, cornerSeg.DestId);

            var juncSeg = world.Belts.SegmentAt(26, 18)!;
            Assert.Equal(5, juncSeg.Tiles.Count);
            Assert.True(juncSeg.HasCorners);
            Assert.Equal(StreetAxisKind.Junction, world.Map.StreetAxis(28, 18));
            Assert.Equal(BeltNetwork.TurnRight, world.Belts.TurnAt(28, 18));

            var crossMail = TestContent.Mail("letter", dest3.Address, _nextMail++, world.Run.Shift);
            var cornerMail = TestContent.Mail("letter", dest1.Address, _nextMail++, world.Run.Shift);
            var juncMail = TestContent.Mail("letter", dest1.Address, _nextMail++, world.Run.Shift);
            Assert.True(world.PutOnBelt(crossSeg, crossMail));
            Assert.True(world.PutOnBelt(cornerSeg, cornerMail));
            Assert.True(world.PutOnBelt(juncSeg, juncMail));

            int walletBefore = world.Economy.Wallet;
            bool crossDelivered = false, cornerDelivered = false;
            for (int t = 0; t < 12 * Tps; t++)
            {
                world.Step();
                foreach (var ev in world.Events.OfType<DeliveredEvent>())
                {
                    if (ev.MailId == crossMail.Id && ev.DestId == dest3.Id && ev.Machine == DeliveryMachine.Belt) crossDelivered = true;
                    if (ev.MailId == cornerMail.Id && ev.DestId == dest1.Id && ev.Machine == DeliveryMachine.Belt) cornerDelivered = true;
                }
                if (crossDelivered && cornerDelivered) break;
            }
            Assert.True(crossDelivered, "letter on ground belt crossing Beacon Road did not deliver to 3 Beacon Road");
            Assert.True(cornerDelivered, "letter on ground belt corner on Beacon Road did not deliver to 1 Beacon Road");
            Assert.True(world.Economy.Wallet > walletBefore);
            // Junction-corner mail advanced around the T-junction corner onto the Anvil Close leg.
            Assert.Single(juncSeg.Items, i => i.Mail.Id == juncMail.Id && i.Pos > 5f);

            // 2. On test_street: ground belt corner on Larch Lane turning across into 4 Larch Lane's mailbox (19, 15).
            var (tw, th) = InPrep(mapId: "test_street", unlockAll: true);
            var house4 = tw.Map.Destinations.Single(d => d.Address.Number == 4);
            Assert.Equal((19, 15), ((int)(house4.MailboxX / SimConstants.TileSize), (int)(house4.MailboxZ / SimConstants.TileSize)));

            SimDriver.Teleport(th, TileCentre(18), TileCentre(13));
            SimDriver.StepTicks(tw, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(tw, th, SimRequest.PlaceLine(0, BeltMk1.Index, 17, 13, 18, 13, East)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(tw, th, SimRequest.PlaceLine(0, BeltMk1.Index, 19, 13, 19, 14, South)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(tw, th, SimRequest.SetReady(0, true)));
            Assert.Equal(RunPhase.Delivery, tw.Run.Phase);
            tw.Step();

            var larchSeg = tw.Belts.SegmentAt(17, 13)!;
            Assert.True(larchSeg.HasCorners);
            Assert.Equal(BeltNetwork.TurnRight, tw.Belts.TurnAt(19, 13));
            Assert.Equal(BeltEndKind.Mailbox, larchSeg.End);
            Assert.Equal(house4.Id, larchSeg.DestId);

            var larchMail = TestContent.Mail("letter", house4.Address, _nextMail++, tw.Run.Shift);
            Assert.True(tw.PutOnBelt(larchSeg, larchMail));
            bool larchDelivered = false;
            for (int t = 0; t < 10 * Tps; t++)
            {
                tw.Step();
                if (tw.Events.OfType<DeliveredEvent>().Any(e => e.MailId == larchMail.Id && e.DestId == house4.Id && e.Machine == DeliveryMachine.Belt))
                {
                    larchDelivered = true;
                    break;
                }
            }
            Assert.True(larchDelivered, "letter on Larch Lane street corner did not deliver to 4 Larch Lane");
        }
    }
}
