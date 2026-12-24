using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// The Large Island from a seed (doc 02 §1, §3.3–§3.8, §3.12; doc 12 M4): two or three towns, the Post Office's
    /// holding districts 1–2 and the others 3–5, an inlet between them crossed by a road round its head or by a marked
    /// ferry lane, 60-odd houses, a Business Dock or two — and doc 12's acceptance: 100 seeds that validate.
    /// </summary>
    public class LargeIslandTests
    {
        private static ContentDb Db => TestContent.Db;

        [Fact]
        public void TheSameSeed_MakesTheSameIsland_AndOtherSeedsOthers()
        {
            var a = LargeIslandGenerator.Generate(Db, 42);
            var b = LargeIslandGenerator.Generate(Db, 42);
            Assert.Equal(a.MapHash, b.MapHash);
            Assert.Equal(a.Tiles, b.Tiles);
            Assert.Equal(a.Props.Count, b.Props.Count);
            Assert.Equal(a.FerryLanes.Select(l => (l.AX, l.AZ, l.BX, l.BZ)), b.FerryLanes.Select(l => (l.AX, l.AZ, l.BX, l.BZ)));
            Assert.Equal(LargeIslandGenerator.LargeIsland, a.Id);
            Assert.Equal(LargeIslandGenerator.TerrainSize, a.Terrain!.Cols);
            Assert.True(WorldGenerator.Generates(LargeIslandGenerator.LargeIsland));
            Assert.Equal(a.MapHash, WorldGenerator.Resolve(Db, LargeIslandGenerator.LargeIsland, 42).MapHash);
            Assert.NotEqual(WorldGenerator.Generate(Db, 42).MapHash, a.MapHash);
            var hashes = new HashSet<ulong>();
            for (uint seed = 1; seed <= 8; seed++) hashes.Add(LargeIslandGenerator.Generate(Db, seed).MapHash);
            Assert.Equal(8, hashes.Count);
        }

        /// <summary>Doc 12 M4: "100 Large Island seeds validate (all destinations reachable by walk or ferry lane; ≥ 1 Business Dock)".</summary>
        [Fact]
        public void AHundredSeeds_Validate_EveryDestinationWalkedToOrFerried_AndADockEach()
        {
            var maps = new WorldMap[100];
            Parallel.For(0, maps.Length, i => maps[i] = LargeIslandGenerator.Generate(Db, (uint)(i + 1)));
            int ferried = 0, roundTheHead = 0, threeTowns = 0;
            foreach (var map in maps)
            {
                string at = map.Name;
                Assert.Null(WorldGenerator.Validate(map));
                Assert.NotNull(map.Relief);
                var relief = WorldGenerator.ComputeReliefStats(map);
                Assert.Equal(0, relief.CliffTiles);
                Assert.True(relief.MaxStreetStepCm <= 20, $"{at}: max street grade {relief.MaxStreetGradePct:F1}%");
                Assert.True(relief.MaxLotSpreadCm <= 98, $"{at}: max lot spread {relief.MaxLotSpreadCm} cm");
                Assert.Equal(0, relief.MinHeightCm);
                Assert.True(relief.MaxHeightCm >= 800, $"{at}: playable relief max {relief.MaxHeightM:F2} m too flat");
                Assert.True(map.Destinations.Count(d => d.IsDock) >= 1, $"{at}: no Business Dock");
                Assert.Equal(map.Destinations.Count, map.Destinations.Select(d => map.FormatAddress(d.Address)).Distinct().Count());
                int houses = map.Houses.Count;
                Assert.InRange(houses, LargeIslandGenerator.MinHouses, LargeIslandGenerator.MaxHouses);
                Assert.Equal(5, map.Districts.Count);
                foreach (var district in map.Districts)
                    Assert.InRange(map.Houses.Count(h => h.Address.District == district.Id), LargeIslandGenerator.MinDistrictHouses, LargeIslandGenerator.MaxDistrictHouses);

                // Doc 02 §3.7: the towns past the Post Office's are districts 3–5, all of them west of the PO town's houses.
                float poTownWest = map.Houses.Where(h => h.Address.District <= 2).Min(h => h.MailboxX);
                Assert.All(map.Houses.Where(h => h.Address.District >= 3), h => Assert.True(h.MailboxX < poTownWest, $"{at}: {map.FormatAddress(h.Address)} of district {h.Address.District} in the PO town"));
                // A third town lies down a long road (80 m and more) west of the second.
                if (map.Houses.Where(h => h.Address.District == 4).Min(h => h.MailboxX) - map.Houses.Where(h => h.Address.District == 5).Max(h => h.MailboxX) > 80f) threeTowns++;

                var path = new List<(float X, float Z)>();
                var po = map.PostOffice;
                bool allWalked = map.Destinations.All(d => TilePathfinder.Find(map, po.SpawnPadX, po.SpawnPadZ, d.MailboxX, d.MailboxZ, path));
                if (map.FerryLanes.Count == 0)
                {
                    // A road round the inlet's head: every mailbox walked to.
                    Assert.True(allWalked, $"{at}: no ferry lane, yet a mailbox no walk reaches");
                    roundTheHead++;
                    continue;
                }
                ferried++;
                // The lane is needed (the far town cannot be walked to), runs from the PO's shore to the far one over water only.
                Assert.False(allWalked, $"{at}: a ferry lane where every mailbox can be walked to");
                foreach (var lane in map.FerryLanes)
                {
                    Assert.True(TilePathfinder.Find(map, po.SpawnPadX, po.SpawnPadZ, lane.AX, lane.AZ, path), $"{at}: the lane's near end is not walked to");
                    Assert.False(TilePathfinder.Find(map, po.SpawnPadX, po.SpawnPadZ, lane.BX, lane.BZ, path), $"{at}: the lane's far end is walked to");
                    Assert.InRange(lane.Length, 20f, 40f);
                    for (int k = 1; k < 20; k++)
                    {
                        float x = lane.AX + (lane.BX - lane.AX) * k / 20f, z = lane.AZ + (lane.BZ - lane.AZ) * k / 20f;
                        int tx = (int)(x / 2f), tz = (int)(z / 2f);
                        Assert.True(map.IsWater(tx, tz) || (Math.Abs(x - lane.AX) < 1.5f && Math.Abs(z - lane.AZ) < 1.5f) || (Math.Abs(x - lane.BX) < 1.5f && Math.Abs(z - lane.BZ) < 1.5f), $"{at}: the lane crosses land at {tx},{tz}");
                    }
                }
                // Every mailbox is walked to from the pad or from a lane's far end.
                foreach (var d in map.Destinations)
                    Assert.True(TilePathfinder.Find(map, po.SpawnPadX, po.SpawnPadZ, d.MailboxX, d.MailboxZ, path)
                        || map.FerryLanes.Any(l => TilePathfinder.Find(map, l.BX, l.BZ, d.MailboxX, d.MailboxZ, path)), $"{at}: {map.FormatAddress(d.Address)} reached neither way");
                // The raiders come in only where they can walk to the Post Office.
                foreach (var edge in map.SpawnEdges)
                    Assert.True(TilePathfinder.Find(map, edge.X, edge.Z, po.SpawnPadX, po.SpawnPadZ, path), $"{at}: the raiders' way in from {edge.Name} cannot reach the Post Office");
            }
            // Both crossings come up, and both town counts.
            Assert.InRange(ferried, 20, 80);
            Assert.InRange(roundTheHead, 20, 80);
            Assert.InRange(threeTowns, 20, 80);
            double mean = maps.Average(m => m.Houses.Count);
            Assert.InRange(mean, 60.0, 70.0);
        }

        [Fact]
        public void TheIsland_IsAThousandMetresAcross_WithTheInletCutIntoIt()
        {
            var map = Enumerable.Range(1, 20).Select(s => LargeIslandGenerator.Generate(Db, (uint)s)).First(m => m.FerryLanes.Count > 0);
            var t = map.Terrain!;
            Assert.Equal(1000f, t.Cols * 2f);
            // The grid's inlet is the island's water under the sea; its banks are beach.
            var lane = map.FerryLanes[0];
            int mx = (int)((lane.AX + lane.BX) * 0.25f), mz = (int)((lane.AZ + lane.BZ) * 0.25f);
            Assert.True(map.IsWater(mx, mz));
            Assert.True(IslandTerrain.IsWater(map.BiomeAt(mx, mz)));
            int bank = (int)(lane.AX / 2f);
            Assert.Equal(TileType.Beach, map.GetTile(bank, mz + 6));
            Assert.Equal(Biome.Beach, map.BiomeAt(bank, mz + 6));
            // Cut on north through the island to the sea: the island tile just north of the grid in the inlet is water.
            Assert.True(IslandTerrain.IsWater(t.BiomeAt(t.TownX + mx, t.TownZ - 1)));
            Assert.True(IslandTerrain.IsWater(t.BiomeAt(t.TownX + mx, t.TownZ - 20)));
            // Nothing grows on the water.
            foreach (var p in map.Props)
                Assert.False(map.IsWater((int)(p.X / 2f), (int)(p.Z / 2f)) && p.Kind != PropKind.Fence, $"a {p.Kind} on the water at {p.X:0},{p.Z:0}");
        }

        /// <summary>Doc 02 §3.8 "never a soft lock": the team's Rowboat at the lane's near end, rowed across, the far town walked to.</summary>
        [Fact]
        public void AFerryLane_HasTheTeamsRowboat_AndACarrierRowsAcrossToTheFarTown()
        {
            uint seed = Enumerable.Range(1, 20).Select(s => (uint)s).First(s => LargeIslandGenerator.Generate(Db, s).FerryLanes.Count > 0);
            var world = new SimWorld(Db, new SimSettings { Seed = seed, MapId = LargeIslandGenerator.LargeIsland, Raids = false });
            var host = world.AddPlayer("host")!;
            void Move(float x, float z, bool jump = false)
            {
                world.QueueInput(host.Id, new Players.PlayerInput
                {
                    Seq = host.LastQueuedSeq + 1, MoveX = Players.PlayerInput.QuantizeAxis(x), MoveZ = Players.PlayerInput.QuantizeAxis(z),
                    Buttons = jump ? Players.InputButtons.Jump : 0,
                });
                world.Step();
            }
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            var map = world.Map;
            var lane = map.FerryLanes[0];
            // Whatever the kit (the Land kit's here): the Rowboat moored a little out from the near end.
            var boat = Assert.Single(world.Vehicles, v => v.Def.Id == SimWorld.FerryBoat);
            Assert.True(map.IsWater((int)(boat.X / 2f), (int)(boat.Z / 2f)));
            Assert.InRange(MathF.Sqrt((boat.X - lane.AX) * (boat.X - lane.AX) + (boat.Z - lane.AZ) * (boat.Z - lane.AZ)), 2f, 4f);

            Assert.True(SimDriver.WalkTo(world, host, lane.AX, lane.AZ, stopDistance: 0.6f, maxTicks: 6000, sprint: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Mount(0, boat.Id.Value)));
            Assert.True(host.Move.Riding);
            float ux = (lane.BX - lane.AX) / lane.Length, uz = (lane.BZ - lane.AZ) / lane.Length;
            for (int i = 0; i < 30 * 30 && MathF.Abs(host.Move.X - lane.BX) + MathF.Abs(host.Move.Z - lane.BZ) > 2.2f; i++) Move(ux, uz);
            for (int i = 0; i < 3 && host.Move.Riding; i++) Move(0f, 0f, jump: true);
            Assert.False(host.Move.Riding);
            var path = new List<(float X, float Z)>();
            var po = map.PostOffice;
            Assert.False(TilePathfinder.Find(map, po.SpawnPadX, po.SpawnPadZ, host.Move.X, host.Move.Z, path), "the carrier landed on the Post Office's side");
            var far = map.Houses.First(d => !TilePathfinder.Find(map, po.SpawnPadX, po.SpawnPadZ, d.MailboxX, d.MailboxZ, path));
            Assert.True(SimDriver.WalkTo(world, host, far.MailboxX, far.MailboxZ, stopDistance: 1.5f, maxTicks: 9000, sprint: true), $"no walk from the landing to {map.FormatAddress(far.Address)}");
        }

        /// <summary>Doc 02 §3.5 "Business Dock · Yes on Large Island": its docks open in shift 4, and Cargo comes for them (by shift 7, solo, there is budget for a crate under the 2026-12-09 quota curve), only for them.</summary>
        [Theory]
        [InlineData(7)]
        public void CargoComesForTheIslandsDocks(int shift)
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 6, MapId = LargeIslandGenerator.LargeIsland, Raids = false });
            var host = world.AddPlayer("host")!;
            world.SetPlaytest(host, PlaytestFlags.NoQuota | PlaytestFlags.NoTimer, shift);
            world.Submit(host.Id, SimRequest.StartRun(1));
            world.Step();
            world.Submit(host.Id, SimRequest.SetReady(2, true));
            world.Step();
            Assert.Equal((RunPhase.Delivery, shift), (world.Run.Phase, world.Run.Shift));
            var docks = world.Map.Destinations.Where(d => d.IsDock).ToList();
            Assert.Equal(2, docks.Count);
            Assert.All(docks, d => Assert.Equal(4, world.Map.OpensAt(d)));
            var cargo = Db.MailKind("cargo");
            int seen = 0;
            // A crate's worth accrues over the shift's batches (design choice 114): the first comes late in a solo shift.
            for (int i = 0; i < 12 && seen == 0; i++)
            {
                SimDriver.StepTicks(world, 30 * 30);
                foreach (var e in world.Intake.Entries.ToList())
                {
                    if (e.Stack.Kind == StackKind.Mail && e.Stack.DefIndex == cargo.Index)
                    {
                        seen++;
                        Assert.Contains(docks, d => d.Takes(e.Stack.Address));
                    }
                    world.Intake.Remove(e.EntryId);
                }
            }
            Assert.True(seen > 0, $"no Cargo came in shift {shift}: {world.Run.Phase} tick {world.Tick}, spawned {world.Spawner.MailSpawnedTotal}");
        }

        /// <summary>
        /// The island is up to 260 tiles wide; a tile's column past 255 must still reach the server and come back in its
        /// events (they were bytes: a wall by the east street mouth went up at column 1).
        /// </summary>
        [Fact]
        public void AWallIsBuiltPastColumn255_WhereItWasAskedFor()
        {
            uint seed = Enumerable.Range(1, 20).Select(s => (uint)s).First(s => LargeIslandGenerator.Generate(Db, s).Cols > 256);
            var world = new SimWorld(Db, new SimSettings { Seed = seed, MapId = LargeIslandGenerator.LargeIsland, Raids = false });
            var host = world.AddPlayer("host")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            var wall = Db.Building("wall_wood");
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("log"), 10)));
            var map = world.Map;
            var (tx, tz) = Enumerable.Range(0, map.Rows).SelectMany(z => Enumerable.Range(256, map.Cols - 256).Select(x => (x, z)))
                .First(t => BuildRules.CheckPlacement(map, world.Constructs, wall, t.x, t.z, 0) == OpResult.Ok);
            SimDriver.Teleport(map, host, BuildRules.TileCentre(tx - 2), BuildRules.TileCentre(tz));
            SimDriver.StepTicks(world, 12);
            world.Events.Clear();
            world.Submit(host.Id, SimRequest.PlaceConstruct(0, wall.Index, tx, tz, 0));
            world.Step();
            Assert.Equal(OpResult.Ok, world.Events.OfType<RequestResultEvent>().Last().Result);
            Assert.Equal(wall, world.Constructs.At(tx, tz)?.Def);
            var placed = world.Events.OfType<ConstructPlacedEvent>().Single();
            Assert.Equal((tx, tz), ((int)placed.X, (int)placed.Y));

            // A dragged line's end tile past column 255 too.
            bool Open(int x, int z) => BuildRules.CheckPlacement(map, world.Constructs, wall, x, z, 0) == OpResult.Ok;
            var (lx, lz) = Enumerable.Range(0, map.Rows).SelectMany(z => Enumerable.Range(256, map.Cols - 257).Select(x => (x, z)))
                .First(t => Open(t.x, t.z) && Open(t.x + 1, t.z));
            SimDriver.Teleport(map, host, BuildRules.TileCentre(lx - 2), BuildRules.TileCentre(lz));
            SimDriver.StepTicks(world, 12);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, wall.Index, lx, lz, lx + 1, lz, 0)));
            Assert.Equal(wall, world.Constructs.At(lx, lz)?.Def);
            Assert.Equal(wall, world.Constructs.At(lx + 1, lz)?.Def);
        }

        [Fact]
        public void ARunIsPlayedOnTheIsland_ALetterIsDeliveredInThePostOfficesTown()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, MapId = LargeIslandGenerator.LargeIsland, Raids = false, QuickStart = true });
            Assert.Equal(LargeIslandGenerator.LargeIsland, world.Map.Id);
            var host = world.AddPlayer("host")!;
            for (int i = 0; i < 30 * 30 && world.Intake.EntryCount == 0; i++) world.Step();
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.True(world.Intake.EntryCount > 0);
            // Shift 1's mail is all for district 1.
            foreach (var e in world.Intake.Entries)
                if (e.Stack.Kind == StackKind.Mail) Assert.Equal(1, e.Stack.Address.District);

            var far = world.Map.Houses.Where(d => d.Address.District == 2).OrderByDescending(d => Math.Abs(d.MailboxX - host.Move.X)).First();
            Assert.True(SimDriver.WalkTo(world, host, far.MailboxX, far.MailboxZ, stopDistance: 1.5f, maxTicks: 6000, sprint: true));
        }

        [Fact]
        public void LargeIslandNeverRunsOutOfStreetNames_AndShrinkTestProvesTheGuard()
        {
            // Doc 10 §7: ~120 unique street names give generous headroom over Large Island demand.
            Assert.InRange(Db.StreetNames.Count, 110, 130);
            var catalog = new HashSet<string>(Db.StreetNames, StringComparer.Ordinal);
            Assert.Equal(Db.StreetNames.Count, catalog.Count);
            int maxUsed = 0;
            for (uint seed = 1; seed <= 50; seed++)
            {
                var map = LargeIslandGenerator.Generate(Db, seed);
                var used = new HashSet<string>(map.Streets.Select(s => s.Name), StringComparer.Ordinal);
                Assert.All(used, n => Assert.Contains(n, catalog));
                if (used.Count > maxUsed) maxUsed = used.Count;
            }
            Assert.True(Db.StreetNames.Count >= maxUsed * 4, $"only {Db.StreetNames.Count} names for max {maxUsed} used");

            // Proves the generator guard fires when streets.json is too small (keep only static maps' 7 names).
            string root = DirectoryContentSource.FindContentRoot(AppContext.BaseDirectory)!;
            var source = new MemoryContentSource();
            foreach (string file in Directory.GetFiles(root, "*.json", SearchOption.AllDirectories))
                source.Files[Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')] = File.ReadAllText(file);
            source.Files["streets.json"] = "{ \"names\": [\"Larch Lane\", \"Beacon Road\", \"Anvil Close\", \"Quayside\", \"Fern Hollow\", \"Ropewalk\", \"Cobble Hill\"] }";
            var thin = ContentDb.Load(source);
            var ex = Assert.Throws<InvalidOperationException>(() => LargeIslandGenerator.Generate(thin, 1));
            Assert.Contains("not enough street names", ex.Message);
        }

        [Theory]
        [InlineData(42u, "boot")]
        [InlineData(7u, "diag")]
        [InlineData(101u, "twin")]
        [InlineData(202u, "hook")]
        public void CanonicalLargeIslandSeeds_MeetV03ReliefAndCoastlineInvariants(uint seed, string expectedArchetype)
        {
            Assert.Equal(expectedArchetype, LargeIslandGenerator.LargeIslandArchetype(seed));

            // §5.4 irregular multi-lobe silhouette + ~20–22 m ridges (0 cliffs, single connected landmass, deterministic).
            var sil = LargeIslandGenerator.ComputeSilhouetteStats(seed);
            var silRepeat = LargeIslandGenerator.ComputeSilhouetteStats(seed);
            Assert.Equal(expectedArchetype, sil.Archetype);
            Assert.Equal(1, sil.LandComponents);
            Assert.Equal(0, sil.CliffTiles);
            Assert.InRange(sil.MaxHeightM, 20.0f, 23.5f);
            Assert.Equal(sil.MaxHeightCm, silRepeat.MaxHeightCm);
            Assert.Equal(sil.MaxSlopeCm, silRepeat.MaxSlopeCm);
            Assert.Equal(sil.LandTiles, silRepeat.LandTiles);

            // Full Large Island WorldMap with playable corner heightfield + 500×500 irregular IslandTerrain.
            var map = LargeIslandGenerator.Generate(Db, seed);
            var repeat = LargeIslandGenerator.Generate(Db, seed);

            // Bit-identical determinism across repeated runs.
            Assert.Equal(map.MapHash, repeat.MapHash);
            Assert.Equal(map.CornerCm, repeat.CornerCm);
            Assert.Equal(map.Tiles, repeat.Tiles);
            Assert.Equal(map.Terrain!.HeightCm, repeat.Terrain!.HeightCm);
            Assert.Equal(map.Terrain.Biomes, repeat.Terrain.Biomes);

            Assert.Null(WorldGenerator.Validate(map));
            Assert.Null(LargeIslandGenerator.Check(map));
            Assert.NotNull(map.Relief);
            Assert.NotNull(map.CornerCm);

            // 500×500 irregular island silhouette carries smooth ~20–22 m summits above town datum with 0 cliffs.
            var t = map.Terrain;
            Assert.Equal(LargeIslandGenerator.TerrainSize, t.Cols);
            float islandPeakAboveTownM = (t.MaxHeightCm - IslandTerrain.TownLevelCm) / 100f;
            Assert.InRange(islandPeakAboveTownM, 20.0f, 24.0f);
            for (int iz = 0; iz < t.Rows; iz++)
                for (int ix = 0; ix < t.Cols; ix++)
                    if (!IslandTerrain.IsWater(t.BiomeAt(ix, iz)))
                    {
                        int landSlope = 0;
                        int h = t.Height(ix, iz);
                        if (ix > 0 && t.Height(ix - 1, iz) > 0) landSlope = Math.Max(landSlope, Math.Abs(h - t.Height(ix - 1, iz)));
                        if (ix < t.Cols - 1 && t.Height(ix + 1, iz) > 0) landSlope = Math.Max(landSlope, Math.Abs(h - t.Height(ix + 1, iz)));
                        if (iz > 0 && t.Height(ix, iz - 1) > 0) landSlope = Math.Max(landSlope, Math.Abs(h - t.Height(ix, iz - 1)));
                        if (iz < t.Rows - 1 && t.Height(ix, iz + 1) > 0) landSlope = Math.Max(landSlope, Math.Abs(h - t.Height(ix, iz + 1)));
                        Assert.True(landSlope <= IslandTerrain.CliffSlopeCm, $"seed {seed}: island cliff {landSlope} cm at ({ix},{iz})");
                    }

            // Playable corner heightfield invariants: smooth sweeping hills, 0 cliffs, <= 10% streets, <= 98 cm lots.
            var stats = WorldGenerator.ComputeReliefStats(map);
            Assert.Equal(0, stats.MinHeightCm);
            Assert.InRange(stats.MaxHeightM, 12.0f, 23.5f);
            Assert.Equal(0, stats.CliffTiles);
            Assert.True(stats.MaxStreetStepCm <= 20, $"seed {seed}: max street grade {stats.MaxStreetGradePct:F1}% > 10.0%");
            Assert.True(stats.MaxLotSpreadCm <= 98, $"seed {seed}: max lot spread {stats.MaxLotSpreadCm} cm > 98 cm");
            Assert.Equal(map.FerryLanes.Count > 0 ? 2 : 1, stats.LandComponents);
            Assert.InRange(map.Houses.Count, LargeIslandGenerator.MinHouses, LargeIslandGenerator.MaxHouses);

            // Water, beaches (including inlet banks), Business Docks, and ferry terminals are pinned to 0 cm; 0 cliffs on land.
            for (int tz = 0; tz < map.Rows; tz++)
            {
                for (int tx = 0; tx < map.Cols; tx++)
                {
                    var tile = map.GetTile(tx, tz);
                    if (tile is TileType.Water or TileType.DeepWater or TileType.Beach)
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
            foreach (var dock in map.Destinations.Where(d => d.IsDock))
            {
                for (int cz = dock.Lot.Y; cz <= dock.Lot.Y + dock.Lot.H; cz++)
                    for (int cx = dock.Lot.X; cx <= dock.Lot.X + dock.Lot.W; cx++)
                        Assert.Equal((short)0, map.CornerHeightCm(cx, cz));
            }
            foreach (var lane in map.FerryLanes)
            {
                Assert.Equal(0f, map.HeightAt(lane.AX, lane.AZ));
                Assert.Equal(0f, map.HeightAt(lane.BX, lane.BZ));
            }

            // WorldMap height/slope/normal/pad queries work cleanly on the populated heightfield.
            var n = map.NormalAt(map.PostOffice.SpawnPadX, map.PostOffice.SpawnPadZ);
            Assert.InRange(n.X * n.X + n.Y * n.Y + n.Z * n.Z, 0.999f, 1.001f);
            Assert.True(n.Y > 0.5f);
            Assert.True(map.SlopeAt(map.PostOffice.SpawnPadX, map.PostOffice.SpawnPadZ) >= 0f);
            Assert.InRange(map.BuildingPadCm(map.PostOffice.Rect), -PlayableRelief.MaxBuildingPadCm, PlayableRelief.MaxBuildingPadCm);
        }

        [Fact]
        public void GoldenMapHashes_SeedsOneToSixteen_AreUnchanged()
        {
            ulong[] expected =
            {
                0x1e10cd01141b9725UL, 0xfd862a2a3ec74547UL, 0x38202aad6742c4a0UL, 0x9bbd55b8ab8b2e48UL,
                0xcbc5a016fa9f88aaUL, 0x9446b854e136cd9eUL, 0x99a7a86e0520e4b9UL, 0xb538c98837184d13UL,
                0xbfc39584f415ad82UL, 0x11eedecc96ed4ffeUL, 0xd91e6e843f88f0daUL, 0x64cdea78e47382c3UL,
                0x145b0145a7f57ff4UL, 0x8fb379dd3ef28fbeUL, 0x412bc83bf25fac75UL, 0x6a2c970e5d6158a7UL,
            };
            for (uint seed = 1; seed <= expected.Length; seed++)
                Assert.Equal(expected[seed - 1], LargeIslandGenerator.Generate(Db, seed).MapHash);
        }
    }
}
