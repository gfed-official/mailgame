using System;
using System.Collections.Generic;
using PerformativeMail.Client;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Pure C# unit tests for V-07 construct seating: unclamped deterministic whole-cm footprint pads,
    /// foundation skirt depth invariants, flat-map parity, multi-tile rotation-aware footprints (2×2,
    /// 3×3, Small Port 3×4 land vs water rows), stepped wall/gate bases, ghost cache keys, and
    /// consistent <see cref="ConstructSeating.ConstructBaseY(WorldMap, Construct)"/> across
    /// <see cref="AimBox.Built"/>, health bars, hit markers, damage numbers, turret seat/muzzle, and tracers.
    /// </summary>
    public class ConstructSeatingTests
    {
        private const float Tile = SimConstants.TileSize;

        private static WorldMap MakeMap(int cols, int rows, short[]? corners = null, TileType[]? tiles = null)
        {
            if (tiles == null)
            {
                tiles = new TileType[cols * rows];
                for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Grass;
            }
            var map = new WorldMap
            {
                Id = $"construct_seat_{cols}x{rows}",
                Name = "Construct Seating Test",
                Cols = cols,
                Rows = rows,
                Tiles = tiles,
                TileDistrict = new byte[cols * rows],
                Destinations = Array.Empty<DestinationDef>(),
                PostOffice = new PostOfficeDef(),
                Bare = true,
            };
            if (corners != null) map.SetCornerHeightsCm(corners);
            return map;
        }

        private static (int PadCm, int MinCm, int MaxCm) ExpectedCornersFromTiles(
            WorldMap map, BuildingDef def, int tx, int tz, int rotation, int? maxAlong = null)
        {
            var unique = new HashSet<(int Cx, int Cz)>();
            int length = maxAlong.HasValue ? Math.Min(def.Length, maxAlong.Value) : Math.Max(1, def.Length);
            int width = Math.Max(1, def.Width);
            for (int across = 0; across < width; across++)
            {
                for (int along = 0; along < length; along++)
                {
                    var (x, z) = Construct.TileOf(tx, tz, rotation, along, across);
                    unique.Add((Math.Clamp(x, 0, map.Cols), Math.Clamp(z, 0, map.Rows)));
                    unique.Add((Math.Clamp(x + 1, 0, map.Cols), Math.Clamp(z, 0, map.Rows)));
                    unique.Add((Math.Clamp(x, 0, map.Cols), Math.Clamp(z + 1, 0, map.Rows)));
                    unique.Add((Math.Clamp(x + 1, 0, map.Cols), Math.Clamp(z + 1, 0, map.Rows)));
                }
            }
            long sum = 0;
            int min = int.MaxValue, max = int.MinValue;
            foreach (var (cx, cz) in unique)
            {
                int h = map.CornerHeightCm(cx, cz);
                sum += h;
                if (h < min) min = h;
                if (h > max) max = h;
            }
            return ((int)PlayableRelief.DivRH(sum, unique.Count), min, max);
        }

        [Fact]
        public void FlatMapAndFlatPlateau_ZeroSkirtsAndFlatParityForEveryBuilding()
        {
            var flat = WorldGenerator.Resolve(Shared.Content, "test_street", 1);
            Assert.Null(flat.Relief);

            foreach (var def in Shared.Content.Buildings)
            {
                var spec = ConstructSeating.Compute(flat, def, 10, 10, 0);
                Assert.Equal(0, spec.BaseCm);
                Assert.Equal(0f, spec.BaseY);
                Assert.False(spec.HasSkirt, $"{def.Id} should not have a skirt on flat maps");
                Assert.False(spec.HasWallBase, $"{def.Id} should not have a stepped wall base on flat maps");
                Assert.Equal(0, spec.SkirtDepthCm);
                Assert.Equal(0f, spec.BaseDrop);
                Assert.Equal(0f, ConstructSeating.ConstructBaseY(flat, def, 10, 10, 0));
            }

            // Elevated flat plateau (+450 cm): unclamped 4.50 m base Y, zero skirts because footprint is level.
            const int cols = 12, rows = 12;
            var corners = new short[(cols + 1) * (rows + 1)];
            Array.Fill(corners, (short)450);
            var plateau = MakeMap(cols, rows, corners);

            foreach (var def in Shared.Content.Buildings)
            {
                var spec = ConstructSeating.Compute(plateau, def, 5, 5, 0);
                float expectedY = def.Behaviour == BuildingBehaviour.Boat ? 0f : 4.50f;
                Assert.Equal(expectedY, spec.BaseY, 5);
                Assert.False(spec.HasSkirt, $"{def.Id} should not have a skirt on a level plateau");
                Assert.False(spec.HasWallBase, $"{def.Id} should not have a wall drop on a level plateau");
            }
        }

        [Fact]
        public void SlopedConstructs_UnclampedDeterministicPadAndSkirtDepthInvariant()
        {
            const int cols = 14, rows = 14;
            int cc = cols + 1;

            // 1. High hillside (6.00 m .. 8.50 m) — strictly above PlayableRelief.MaxBuildingPadCm (+1.00 m)!
            var highCorners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    highCorners[cz * cc + cx] = (short)(600 + cx * 22 + cz * 14);
            var highMap = MakeMap(cols, rows, highCorners);

            string[] skirtIds =
            {
                "address_sorter_mk1", "depot", "vehicle_depot", "turret",
                "inserter", "inserter_long", "chest", "alarm_post",
                "oil_pump", "spike_strip", "pipe_inlet", "pipe_outlet", "pipe_junction",
            };

            foreach (string id in skirtIds)
            {
                var def = Shared.Content.Building(id);
                var spec = ConstructSeating.Compute(highMap, def, 5, 5, 0);
                var (expectedPad, expectedMin, expectedMax) = ExpectedCornersFromTiles(highMap, def, 5, 5, 0);

                Assert.True(spec.BaseY > 6.0f, $"{id} BaseY {spec.BaseY} was clamped to ±1 m instead of real hill height");
                Assert.Equal(expectedPad, spec.BaseCm);
                Assert.Equal(expectedPad / 100f, spec.BaseY, 6);
                Assert.Equal(expectedMin, spec.MinGroundCm);
                Assert.Equal(expectedMax, spec.MaxGroundCm);
                Assert.True(spec.HasSkirt, $"{id} must emit a foundation skirt on sloped terrain");
                Assert.True(spec.SkirtBottomY <= spec.MinGroundY - ConstructSeating.MinSkirtSink + 1e-5f,
                    $"{id} skirt bottom {spec.SkirtBottomY:F3} m did not extend >= 0.15 m below lowest corner {spec.MinGroundY:F3} m");
                Assert.True(spec.SkirtSizeX > 0.3f && spec.SkirtSizeZ > 0.3f);
            }

            // 2. Deep negative valley (-3.40 m .. -2.10 m) — must NOT float up to -1.00 m clamp!
            var negCorners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    negCorners[cz * cc + cx] = (short)(-210 - cx * 15 - cz * 12);
            var negMap = MakeMap(cols, rows, negCorners);

            var negDepot = ConstructSeating.Compute(negMap, Shared.Content.Building("depot"), 4, 4, 0);
            Assert.True(negDepot.BaseY < -2.0f, $"Negative-elevation Depot pad {negDepot.BaseY} floated to ±1 m clamp");
            Assert.True(negDepot.HasSkirt);
            Assert.True(negDepot.SkirtBottomY <= negDepot.MinGroundY - 0.15f + 1e-5f);

            // 3. Near-datum slope (within [-100, +100] cm): matches WorldMap.BuildingPadCm bit-for-bit!
            var nearCorners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    nearCorners[cz * cc + cx] = (short)(-40 + cx * 10 + cz * 7);
            var nearMap = MakeMap(cols, rows, nearCorners);

            var vdepotDef = Shared.Content.Building("vehicle_depot");
            var nearSpec = ConstructSeating.Compute(nearMap, vdepotDef, 3, 3, 0);
            Assert.Equal(nearMap.BuildingPadCm(3, 3, 3, 3), nearSpec.BaseCm);

            // 4. Non-pad V-08 / water families keep existing height behaviour without skirts; boat stays at 0 datum.
            string[] nonPadIds = { "belt_mk1", "belt_mk2", "splitter", "merger", "belt_mk1_ramp", "belt_mk1_elevated", "pipe", "pipe_underground", "pier" };
            foreach (string id in nonPadIds)
            {
                var def = Shared.Content.Building(id);
                var spec = ConstructSeating.Compute(highMap, def, 5, 5, 0);
                Assert.False(spec.HasSkirt, $"{id} should not emit a foundation skirt");
                Assert.False(spec.HasWallBase);
                Assert.Equal(highMap.HeightAt(BuildRules.TileCentre(5), BuildRules.TileCentre(5)), spec.BaseY, 6);
            }
            var boatSpec = ConstructSeating.Compute(highMap, Shared.Content.Building("rowboat_build"), 5, 5, 0);
            Assert.Equal(0f, boatSpec.BaseY);
            Assert.False(boatSpec.HasSkirt);
        }

        [Fact]
        public void MultiTileFootprints_AllFourRotations_ComputeRotationAwarePadsAndSkirts()
        {
            const int cols = 16, rows = 16;
            int cc = cols + 1;
            // Non-symmetric curved hillside so every rotation covers different corners and produces distinct pads.
            var corners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    corners[cz * cc + cx] = (short)(250 + cx * 24 + cz * 13 + (cx * cz) / 3);
            var map = MakeMap(cols, rows, corners);

            string[] multiIds = { "address_sorter_mk1", "depot", "vehicle_depot" };
            foreach (string id in multiIds)
            {
                var def = Shared.Content.Building(id);
                var padsSeen = new HashSet<int>();
                for (int rot = 0; rot < 4; rot++)
                {
                    var built = new Construct(def, 7, 7, rot, def.Hp, 0);
                    var spec = ConstructSeating.Compute(map, built);
                    var (expectedPad, expectedMin, expectedMax) = ExpectedCornersFromTiles(map, def, 7, 7, rot);

                    Assert.Equal(expectedPad, spec.BaseCm);
                    Assert.Equal(expectedMin, spec.MinGroundCm);
                    Assert.Equal(expectedMax, spec.MaxGroundCm);
                    Assert.True(spec.HasSkirt);
                    Assert.True(spec.SkirtBottomY <= expectedMin / 100f - 0.15f + 1e-5f);
                    Assert.Equal(built.CentreX, spec.SkirtCenterX, 4);
                    Assert.Equal(built.CentreZ, spec.SkirtCenterZ, 4);
                    padsSeen.Add(spec.BaseCm);
                }
                // All 4 rotations around anchor (7,7) occupy 4 distinct quadrants -> at least 3 distinct pad heights.
                Assert.True(padsSeen.Count >= 3, $"{id} should produce rotation-dependent pad heights, saw {padsSeen.Count}");
            }
        }

        [Fact]
        public void SmallPort_AllFourRotations_UsesLandQuayRowsOnlyAndExcludesWaterRows()
        {
            const int cols = 16, rows = 16;
            int cc = cols + 1;
            var portDef = Shared.Content.Building("small_port");

            for (int rot = 0; rot < 4; rot++)
            {
                var corners = new short[cc * (rows + 1)];
                // Fill the map with a gentle land slope (+20..+80 cm), then drop the port's 2 water rows to -250 cm.
                for (int cz = 0; cz <= rows; cz++)
                    for (int cx = 0; cx < cc; cx++)
                        corners[cz * cc + cx] = (short)(20 + (cx - 4) * 5 + (cz - 4) * 4);

                // Collect land corners so we don't overwrite shared shoreline corners; push strictly-water corners deep.
                var landCorners = new HashSet<(int, int)>();
                for (int across = 0; across < portDef.Width; across++)
                    for (int along = 0; along < BuildRules.PortQuayRows; along++)
                    {
                        var (lx, lz) = Construct.TileOf(7, 7, rot, along, across);
                        landCorners.Add((lx, lz));
                        landCorners.Add((lx + 1, lz));
                        landCorners.Add((lx, lz + 1));
                        landCorners.Add((lx + 1, lz + 1));
                    }
                for (int across = 0; across < portDef.Width; across++)
                    for (int along = BuildRules.PortQuayRows; along < portDef.Length; along++)
                    {
                        var (wx, wz) = Construct.TileOf(7, 7, rot, along, across);
                        foreach (var c in new[] { (wx, wz), (wx + 1, wz), (wx, wz + 1), (wx + 1, wz + 1) })
                            if (!landCorners.Contains(c)) corners[c.Item2 * cc + c.Item1] = -250;
                    }

                var map = MakeMap(cols, rows, corners);
                var port = new Construct(portDef, 7, 7, rot, portDef.Hp, 0);
                var spec = ConstructSeating.Compute(map, port);
                var (expectedPad, expectedMin, _) = ExpectedCornersFromTiles(map, portDef, 7, 7, rot, maxAlong: BuildRules.PortQuayRows);

                // Pad height must match ONLY the 2×3 land quay rows (positive ~35..65 cm, never pulled negative by water!).
                Assert.Equal(expectedPad, spec.BaseCm);
                Assert.True(spec.BaseCm > 0, $"Small Port rot {rot} pad {spec.BaseCm} cm was polluted by water rows");
                Assert.True(spec.HasSkirt);
                Assert.True(spec.SkirtBottomY <= expectedMin / 100f - 0.15f + 1e-5f);

                // Skirt footprint must cover 2×3 land quay rows (~4 m × 6 m), NOT the full 4-row length (8 m).
                float smallSide = MathF.Min(spec.SkirtSizeX, spec.SkirtSizeZ);
                float largeSide = MathF.Max(spec.SkirtSizeX, spec.SkirtSizeZ);
                Assert.InRange(smallSide, 3.8f, 4.0f);
                Assert.InRange(largeSide, 5.8f, 6.0f);

                // Ghost footprint tile pads: land rows at quay pad height, water rows at water datum (0).
                for (int i = 0; i < portDef.TileCount; i++)
                {
                    int along = i % portDef.Length;
                    int tilePadCm = ConstructSeating.GhostFootprintPadCm(map, portDef, 7, 7, rot, i, in spec);
                    Assert.Equal(along < BuildRules.PortQuayRows ? spec.BaseCm : 0, tilePadCm);
                }
            }
        }

        [Fact]
        public void SteppedWallsAndGate_NoSlopeGapsAndFlatParity()
        {
            const int cols = 12, rows = 12;
            int cc = cols + 1;
            // Downhill slope along +X: -40 cm per tile (~11.3°), starting at 400 cm.
            var corners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    corners[cz * cc + cx] = (short)(400 - cx * 40);
            var map = MakeMap(cols, rows, corners);

            var woodWall = Shared.Content.Building("wall_wood");
            var stoneWall = Shared.Content.Building("wall_stone");
            var gate = Shared.Content.Building("gate");

            BuildingDef[] line = { woodWall, woodWall, gate, stoneWall, stoneWall };
            float prevBaseY = float.PositiveInfinity;
            for (int i = 0; i < line.Length; i++)
            {
                int tx = 2 + i, tz = 5;
                var spec = ConstructSeating.Compute(map, line[i], tx, tz, 0);
                float tileCentreY = map.HeightAt(BuildRules.TileCentre(tx), BuildRules.TileCentre(tz));
                float lowestCornerY = MathF.Min(
                    MathF.Min(map.CornerHeightCm(tx, tz), map.CornerHeightCm(tx + 1, tz)),
                    MathF.Min(map.CornerHeightCm(tx, tz + 1), map.CornerHeightCm(tx + 1, tz + 1))) / 100f;

                Assert.Equal(tileCentreY, spec.BaseY, 6);
                Assert.True(spec.BaseY < prevBaseY, $"Wall tile {i} should step down the slope");
                Assert.False(spec.HasSkirt, "Walls/gates use stepped bases, not full-tile rectangular skirts");
                Assert.True(spec.HasWallBase);
                Assert.True(spec.BaseDrop > 0.15f);
                Assert.True(spec.WallBaseBottomY <= lowestCornerY - ConstructSeating.MinSkirtSink + 1e-5f,
                    $"{line[i].Id} tile {i} base bottom {spec.WallBaseBottomY:F3} m left a gap above lowest corner {lowestCornerY:F3} m");
                prevBaseY = spec.BaseY;
            }
        }

        [Fact]
        public void GhostCacheKey_StableOnFlatGround_ChangesAcrossSlopesAndDragHeights()
        {
            const int cols = 14, rows = 14;
            int cc = cols + 1;
            // Columns 0..4 flat at 0 cm; columns 5..8 gentle 10 cm/tile slope; columns 9..13 steeper 40 cm/tile slope.
            var corners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
            {
                for (int cx = 0; cx < cc; cx++)
                {
                    int h = cx <= 4 ? 0
                        : cx <= 8 ? (cx - 4) * 10
                        : 40 + (cx - 8) * 40;
                    corners[cz * cc + cx] = (short)h;
                }
            }
            var map = MakeMap(cols, rows, corners);

            var depot = Shared.Content.Building("depot");
            string SingleKey(BuildingDef def, int tx, int tz, int rot = 0)
            {
                var tiles = new[] { (tx, tz, OpResult.Ok) };
                var seatings = new[] { ConstructSeating.Compute(map, def, tx, tz, rot) };
                return ConstructSeating.BuildGhostCacheKey(map, def, tx, tz, rot, tiles, new[] { rot }, new[] { 0 }, seatings);
            }

            // Moving across two different flat tiles produces the identical cache key (no mesh rebuild).
            string flatA = SingleKey(depot, 1, 2);
            string flatB = SingleKey(depot, 2, 6);
            Assert.Equal(flatA, flatB);

            // Moving from flat -> gentle slope -> steeper slope produces distinct keys so skirts update.
            string gentle = SingleKey(depot, 5, 5);
            string steep = SingleKey(depot, 9, 5);
            Assert.NotEqual(flatA, gentle);
            Assert.NotEqual(gentle, steep);

            // Drag line of walls over flat ground vs over the sloped hillside produces distinct keys.
            var wall = Shared.Content.Building("wall_wood");
            string DragKey(int startX)
            {
                var tiles = new List<(int, int, OpResult)>();
                var seatings = new List<ConstructSeating.SeatingSpec>();
                var dirs = new List<int>();
                var levels = new List<int>();
                for (int k = 0; k < 4; k++)
                {
                    tiles.Add((startX + k, 5, OpResult.Ok));
                    seatings.Add(ConstructSeating.Compute(map, wall, startX + k, 5, 0));
                    dirs.Add(0);
                    levels.Add(0);
                }
                return ConstructSeating.BuildGhostCacheKey(map, wall, startX, 5, 0, tiles, dirs, levels, seatings);
            }

            string dragFlat = DragKey(0);
            string dragSlope = DragKey(5);
            string dragSteep = DragKey(9);
            Assert.NotEqual(dragFlat, dragSlope);
            Assert.NotEqual(dragSlope, dragSteep);
            // Same slope at another row produces the same key (no redundant rebuild).
            var tilesRow7 = new[] { (9, 7, OpResult.Ok), (10, 7, OpResult.Ok), (11, 7, OpResult.Ok), (12, 7, OpResult.Ok) };
            var seatingsRow7 = new[]
            {
                ConstructSeating.Compute(map, wall, 9, 7, 0),
                ConstructSeating.Compute(map, wall, 10, 7, 0),
                ConstructSeating.Compute(map, wall, 11, 7, 0),
                ConstructSeating.Compute(map, wall, 12, 7, 0),
            };
            string dragSteepRow7 = ConstructSeating.BuildGhostCacheKey(map, wall, 9, 7, 0, tilesRow7, new[] { 0, 0, 0, 0 }, new[] { 0, 0, 0, 0 }, seatingsRow7);
            Assert.Equal(dragSteep, dragSteepRow7);
        }

        [Fact]
        public void AimBoxHealthBarHitMarkerTurretSeatAndTracer_AllConsistentWithConstructBaseY()
        {
            const int cols = 14, rows = 14;
            int cc = cols + 1;
            // Curved hill crest so footprint corner mean differs from raw tile/centre HeightAt!
            var corners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                {
                    int dx = cx - 6, dz = cz - 6;
                    corners[cz * cc + cx] = (short)(420 - (dx * dx + dz * dz) * 3);
                }
            var map = MakeMap(cols, rows, corners);
            var world = new ClientWorld(Shared.Content, map);

            var sorterDef = Shared.Content.Building("address_sorter_mk1");
            var vdepotDef = Shared.Content.Building("vehicle_depot");
            var turretDef = Shared.Content.Building("turret");
            var wallDef = Shared.Content.Building("wall_wood");

            var sorter = world.Constructs.Add(sorterDef, 5, 5, 0, sorterDef.Hp, 0);
            var vdepot = world.Constructs.Add(vdepotDef, 8, 5, 0, vdepotDef.Hp, 0);
            var turret = world.Constructs.Add(turretDef, 3, 5, 0, turretDef.Hp, 0);
            var wall = world.Constructs.Add(wallDef, 3, 8, 0, wallDef.Hp, 0);

            // Sanity: on this curved hill crest, sorter's centre corner (420 cm) differs from its 9-corner mean!
            float sorterBaseY = ConstructSeating.ConstructBaseY(map, sorter);
            Assert.NotEqual(map.HeightAt(sorter.CentreX, sorter.CentreZ), sorterBaseY);

            // 1. AimBox.Built uses ConstructBaseY for multi-tile Sorter, Vehicle Depot console, Turret, and Wall.
            var sorterBox = AimBox.Built(map, sorter, world.Constructs);
            Assert.Equal(sorterBaseY + sorterDef.Height * 0.5f, sorterBox.Y, 5);

            float vdepotBaseY = ConstructSeating.ConstructBaseY(map, vdepot);
            var vdepotBox = AimBox.Built(map, vdepot, world.Constructs);
            SimWorld.Console(vdepot, out float kx, out float kz);
            Assert.Equal(kx, vdepotBox.X, 5);
            Assert.Equal(kz, vdepotBox.Z, 5);
            Assert.Equal(vdepotBaseY + 0.75f, vdepotBox.Y, 5);

            float turretBaseY = ConstructSeating.ConstructBaseY(map, turret);
            var turretBox = AimBox.Built(map, turret, world.Constructs);
            Assert.Equal(turretBaseY + turretDef.Height * 0.5f, turretBox.Y, 5);

            float wallBaseY = ConstructSeating.ConstructBaseY(map, wall);
            var wallBox = AimBox.Built(map, wall, world.Constructs);
            Assert.Equal(wallBaseY + wallDef.Height * 0.5f, wallBox.Y, 5);

            // 2. Health bar, damage number, and attack marker align with ConstructBaseY — even after destruction!
            Assert.Equal(sorterBaseY + world.Constructs.TopHeight(sorter) + ConstructSeating.HealthBarOffsetY,
                ConstructSeating.HealthBarY(map, world.Constructs, sorter), 5);

            world.NoteConstructHit(sorter, 120, broke: true);
            world.Constructs.Remove(sorter.Tx, sorter.Tz);
            var hit = Assert.Single(world.ConstructHits);
            Assert.True(hit.HasBaseY);
            Assert.Equal(sorterBaseY, hit.BaseY, 5);
            Assert.Equal(sorterBaseY + hit.Top + ConstructSeating.DamageNumberOffsetY,
                ConstructSeating.DamageNumberY(map, hit), 5);
            Assert.Equal(sorterBaseY + hit.Top + ConstructSeating.AttackMarkerOffsetY,
                ConstructSeating.AttackMarkerY(map, hit), 5);

            // 3. Turret seat and muzzle base align with ConstructBaseY.
            Assert.Equal(turretBaseY + TurretSight.SeatHeight, ConstructSeating.TurretSeatY(map, turret), 5);
            Assert.Equal(turretBaseY + ConstructSeating.TurretHeadHeight, ConstructSeating.TurretMuzzleY(map, turret), 5);

            // 4. Tracer target: open ground uses terrain HeightAt + 1.1; landing on a pad-seated construct uses ConstructBaseY + 1.1.
            float openX = BuildRules.TileCentre(1), openZ = BuildRules.TileCentre(1);
            Assert.Equal(map.HeightAt(openX, openZ) + ConstructSeating.TracerTargetOffsetY,
                ConstructSeating.TracerTargetY(map, world.Constructs, openX, openZ), 5);

            float onVdepotX = BuildRules.TileCentre(8), onVdepotZ = BuildRules.TileCentre(5);
            Assert.Equal(vdepotBaseY + ConstructSeating.TracerTargetOffsetY,
                ConstructSeating.TracerTargetY(map, world.Constructs, onVdepotX, onVdepotZ), 5);
        }

        [Fact]
        public void RealGeneratedSmallIslands_SlopedBuildableHillsideConstructsSatisfyAllSeatingInvariants()
        {
            uint[] seeds = { 1, 7, 42 };
            var depotDef = Shared.Content.Building("depot");
            var vdepotDef = Shared.Content.Building("vehicle_depot");
            var turretDef = Shared.Content.Building("turret");
            var wallDef = Shared.Content.Building("wall_wood");

            bool sawHillsideAboveOneMetre = false;

            foreach (uint seed in seeds)
            {
                var map = WorldGenerator.Generate(Shared.Content, seed);
                var field = new ConstructField(map);
                int slopedDepotsChecked = 0;
                int slopedVDepotsChecked = 0;
                int slopedWallsChecked = 0;

                for (int tz = 2; tz < map.Rows - 4; tz++)
                {
                    for (int tx = 2; tx < map.Cols - 4; tx++)
                    {
                        if (slopedDepotsChecked < 12 && BuildRules.CheckPlacement(map, field, depotDef, tx, tz, 0) == OpResult.Ok)
                        {
                            var spec = ConstructSeating.Compute(map, depotDef, tx, tz, 0);
                            if (spec.MaxGroundCm > spec.MinGroundCm)
                            {
                                Assert.True(spec.HasSkirt);
                                Assert.True(spec.SkirtBottomY <= spec.MinGroundY - 0.15f + 1e-5f);
                                Assert.InRange(spec.BaseCm, spec.MinGroundCm, spec.MaxGroundCm);
                                if (spec.BaseY > 1.2f) sawHillsideAboveOneMetre = true;
                                slopedDepotsChecked++;
                            }
                        }

                        if (slopedVDepotsChecked < 8 && BuildRules.CheckPlacement(map, field, vdepotDef, tx, tz, 0) == OpResult.Ok)
                        {
                            var spec = ConstructSeating.Compute(map, vdepotDef, tx, tz, 0);
                            if (spec.MaxGroundCm > spec.MinGroundCm)
                            {
                                Assert.True(spec.HasSkirt);
                                Assert.True(spec.SkirtBottomY <= spec.MinGroundY - 0.15f + 1e-5f);
                                slopedVDepotsChecked++;
                            }
                        }

                        if (slopedWallsChecked < 20 && BuildRules.CheckPlacement(map, field, wallDef, tx, tz, 0) == OpResult.Ok)
                        {
                            var wallSpec = ConstructSeating.Compute(map, wallDef, tx, tz, 0);
                            if (wallSpec.MaxGroundCm > wallSpec.MinGroundCm)
                            {
                                Assert.True(wallSpec.HasWallBase);
                                Assert.True(wallSpec.WallBaseBottomY <= wallSpec.MinGroundY - 0.15f + 1e-5f);
                                var turretSpec = ConstructSeating.Compute(map, turretDef, tx, tz, 0);
                                Assert.True(turretSpec.HasSkirt);
                                Assert.Equal(wallSpec.BaseCm, turretSpec.BaseCm);
                                slopedWallsChecked++;
                            }
                        }
                    }
                }

                Assert.True(slopedDepotsChecked > 0, $"Seed {seed}: expected sloped buildable 2×2 Depot sites");
                Assert.True(slopedWallsChecked > 0, $"Seed {seed}: expected sloped buildable wall/turret sites");
            }

            Assert.True(sawHillsideAboveOneMetre, "Expected real generated Small Islands to have sloped buildable hillside sites above 1.2 m");
        }
    }
}
