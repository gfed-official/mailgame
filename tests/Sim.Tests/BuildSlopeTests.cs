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
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// V-06 sim placement slope/cliff/cut-fill rules and 3D vertical build reach:
    /// cliffs refuse every land-placed construct, buildings require <= 15° (54 cm) and <= 1 m (100 cm) cut/fill,
    /// belt-family pieces allow gentle slopes <= 20° (73 cm), straight/underground pipes allow non-cliff slopes,
    /// water-placed pieces are exempt, existing failure verdicts keep priority, and vertical reach caps at 4 m.
    /// </summary>
    public class BuildSlopeTests
    {
        private static ContentDb Db => TestContent.Db;

        private static WorldMap MakeSyntheticMap(int cols, int rows,
            TileType[]? tiles = null, (int X, int Z)[]? oilSeeps = null, PostOfficeDef? po = null)
        {
            if (tiles == null)
            {
                tiles = new TileType[cols * rows];
                for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Grass;
            }
            return new WorldMap
            {
                Id = $"synth_slope_{cols}x{rows}",
                Name = $"Synth Slope {cols}x{rows}",
                Cols = cols,
                Rows = rows,
                Tiles = tiles,
                TileDistrict = new byte[cols * rows],
                OilSeeps = oilSeeps ?? Array.Empty<(int, int)>(),
                PostOffice = po ?? new PostOfficeDef { IntakeX = -100f, IntakeZ = -100f, SpawnPadX = -100f, SpawnPadZ = -100f },
                Bare = true,
            };
        }

        private static short[] MakeUniformSlopeX(int cols, int rows, int stepCmPerTile, int baseCm = 0)
        {
            int stride = cols + 1;
            var corners = new short[stride * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * stride + cx] = (short)(baseCm + cx * stepCmPerTile);
            return corners;
        }

        private static short[] MakeUniformSlopeZ(int cols, int rows, int stepCmPerTile, int baseCm = 0)
        {
            int stride = cols + 1;
            var corners = new short[stride * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * stride + cx] = (short)(baseCm + cz * stepCmPerTile);
            return corners;
        }

        private static void SetCorner(short[] corners, int cols, int cx, int cz, short hCm) =>
            corners[cz * (cols + 1) + cx] = hCm;

        private static readonly string[] SolidBuildingIds =
        {
            "wall_wood", "wall_stone", "gate", "chest", "depot", "alarm_post", "spike_strip",
            "address_sorter_mk1", "inserter", "inserter_long", "vehicle_depot",
            "oil_pump", "turret", "pipe_inlet", "pipe_outlet", "pipe_junction",
        };

        private static readonly string[] BeltFamilyIds =
        {
            "belt_mk1", "belt_mk2", "splitter", "merger", "belt_mk1_ramp", "belt_mk1_elevated",
        };

        private static readonly string[] PipeLineIds =
        {
            "pipe", "pipe_underground",
        };

        [Fact]
        public void ThresholdConstants_MatchDocumentedExactIntegers()
        {
            Assert.Equal(54, BuildRules.BuildingMaxSlopeCm);
            Assert.Equal(100, BuildRules.MaxBuildingCutFillCm);
            Assert.Equal(IslandTerrain.RockySlopeCm, BuildRules.BeltMaxSlopeCm);
            Assert.Equal(73, BuildRules.BeltMaxSlopeCm);
            Assert.Equal(140, IslandTerrain.CliffSlopeCm);
            Assert.Equal(4f, BuildRules.VerticalBuildReach);
        }

        [Fact]
        public void EveryBuildingDef_IsClassifiedIntoAnExpectedFamily()
        {
            var allAccounted = SolidBuildingIds
                .Concat(BeltFamilyIds)
                .Concat(PipeLineIds)
                .Concat(new[] { "pier", "rowboat_build", "small_port" })
                .OrderBy(id => id)
                .ToArray();
            var actual = Db.Buildings.Select(b => b.Id).OrderBy(id => id).ToArray();
            Assert.Equal(actual, allAccounted);
        }

        [Fact]
        public void CliffTile_RefusesEveryLandPlacedConstructFamily_WhileWaterPlacedAreExempt()
        {
            const int cols = 12, rows = 12;
            const int tx = 4, tz = 4;

            // Land map with an oil seep on (tx, tz) and cliff step (141 cm > 140) on every tile.
            var map = MakeSyntheticMap(cols, rows, oilSeeps: new[] { (tx, tz) });
            map.SetCornerHeightsCm(MakeUniformSlopeX(cols, rows, IslandTerrain.CliffSlopeCm + 1));
            var constructs = new ConstructField(map);
            Assert.True(map.IsCliff(tx, tz));

            foreach (var def in Db.Buildings)
            {
                if (def.OnWater || def.IsPort) continue;
                Assert.Equal(OpResult.TooSteep, CheckPlacement(map, constructs, def, tx, tz, 0));
            }

            // Small Port with cliff on its land quay row (rows 4..5 land, rows 6..7 deep water, facing South rot=1).
            var portTiles = new TileType[cols * rows];
            for (int z = 0; z < rows; z++)
                for (int x = 0; x < cols; x++)
                    portTiles[z * cols + x] = z >= 6 ? TileType.DeepWater : TileType.Grass;
            var portMap = MakeSyntheticMap(cols, rows, tiles: portTiles);
            var portCorners = new short[(cols + 1) * (rows + 1)];
            // Put a 141 cm cliff step on just one quay tile (x=4, z=4).
            SetCorner(portCorners, cols, 4, 4, 141);
            portMap.SetCornerHeightsCm(portCorners);
            Assert.True(portMap.IsCliff(4, 4));
            var portConstructs = new ConstructField(portMap);
            // Anchor (6, 4) facing South (rot=1): across goes west (x = 6, 5, 4), along goes south (z = 4, 5 land; 6, 7 deep water).
            Assert.Equal(OpResult.TooSteep, CheckPlacement(portMap, portConstructs, Db.Building("small_port"), 6, 4, 1));

            // Water-placed pieces (pier, rowboat_build) on water are exempt even if corners carry steep relief.
            var waterTiles = new TileType[cols * rows];
            for (int z = 0; z < rows; z++)
                for (int x = 0; x < cols; x++)
                    waterTiles[z * cols + x] = z >= 5 ? TileType.Water : TileType.Grass;
            var waterMap = MakeSyntheticMap(cols, rows, tiles: waterTiles);
            var waterCorners = new short[(cols + 1) * (rows + 1)];
            SetCorner(waterCorners, cols, 5, 5, 200);
            waterMap.SetCornerHeightsCm(waterCorners);
            var waterConstructs = new ConstructField(waterMap);
            Assert.Equal(OpResult.Ok, CheckPlacement(waterMap, waterConstructs, Db.Building("pier"), 5, 5, 1));
            Assert.Equal(OpResult.Ok, CheckPlacement(waterMap, waterConstructs, Db.Building("rowboat_build"), 5, 5, 0));
        }

        [Fact]
        public void SolidBuildings_AllowUpTo54CmSlope_AndRefuse55CmSlope()
        {
            const int cols = 10, rows = 10;
            const int tx = 4, tz = 4;

            // Single-tile ramp on (tx, tz) only (so multi-tile buildings stay well under 100 cm cut/fill
            // when testing the exact 54 cm vs 55 cm tile slope boundary).
            foreach (int slopeCm in new[] { 54, 55 })
            {
                var map = MakeSyntheticMap(cols, rows, oilSeeps: new[] { (tx, tz) });
                var corners = new short[(cols + 1) * (rows + 1)];
                // Raise all corners at cx >= tx + 1 by slopeCm -> step is only across tile column tx!
                for (int cz = 0; cz <= rows; cz++)
                    for (int cx = tx + 1; cx <= cols; cx++)
                        SetCorner(corners, cols, cx, cz, (short)slopeCm);
                map.SetCornerHeightsCm(corners);
                Assert.Equal(slopeCm, map.TileMaxSlopeCm(tx, tz));
                var constructs = new ConstructField(map);
                var expected = slopeCm <= BuildingMaxSlopeCm ? OpResult.Ok : OpResult.TooSteep;

                foreach (string id in SolidBuildingIds)
                {
                    var def = Db.Building(id);
                    Assert.Equal(expected, CheckPlacement(map, constructs, def, tx, tz, 0));
                }
            }
        }

        [Fact]
        public void SolidBuilding_1x1DiagonalCutFillExceeding100Cm_IsRefused()
        {
            const int cols = 4, rows = 4;
            var map = MakeSyntheticMap(cols, rows);
            var constructs = new ConstructField(map);
            var wall = Db.Building("wall_wood");

            // Corners (0, 50, 50, 100): every edge step is 50 <= 54, spread is 100 <= 100 -> Ok.
            var okCorners = new short[(cols + 1) * (rows + 1)];
            SetCorner(okCorners, cols, 1, 1, 0);
            SetCorner(okCorners, cols, 2, 1, 50);
            SetCorner(okCorners, cols, 1, 2, 50);
            SetCorner(okCorners, cols, 2, 2, 100);
            map.SetCornerHeightsCm(okCorners);
            Assert.Equal(50, map.TileMaxSlopeCm(1, 1));
            Assert.Equal(OpResult.Ok, CheckPlacement(map, constructs, wall, 1, 1, 0));

            // Corners (0, 52, 52, 104): every edge step is 52 <= 54, but spread is 104 > 100 -> TooSteep.
            var badCorners = new short[(cols + 1) * (rows + 1)];
            SetCorner(badCorners, cols, 1, 1, 0);
            SetCorner(badCorners, cols, 2, 1, 52);
            SetCorner(badCorners, cols, 1, 2, 52);
            SetCorner(badCorners, cols, 2, 2, 104);
            map.SetCornerHeightsCm(badCorners);
            Assert.Equal(52, map.TileMaxSlopeCm(1, 1));
            Assert.Equal(OpResult.TooSteep, CheckPlacement(map, constructs, wall, 1, 1, 0));
        }

        [Fact]
        public void MultiTile2x2DepotAndSorter_Enforce100CmCutFillAcrossAllRotations()
        {
            const int cols = 10, rows = 10;
            var depot = Db.Building("depot");
            var sorter = Db.Building("address_sorter_mk1");

            // 50 cm/tile slope along X -> 2 tiles span 100 cm (<= 100) and tile slope 50 (<= 54): Ok in all 4 rotations.
            var okMap = MakeSyntheticMap(cols, rows);
            okMap.SetCornerHeightsCm(MakeUniformSlopeX(cols, rows, 50));
            var okConstructs = new ConstructField(okMap);
            for (int rot = 0; rot < 4; rot++)
            {
                Assert.Equal(OpResult.Ok, CheckPlacement(okMap, okConstructs, depot, 5, 5, rot));
                Assert.Equal(OpResult.Ok, CheckPlacement(okMap, okConstructs, sorter, 5, 5, rot));
            }

            // 51 cm/tile slope along X -> each tile slope is 51 (<= 54), but 2 tiles span 102 cm (> 100): TooSteep in all 4 rotations.
            var badMap = MakeSyntheticMap(cols, rows);
            badMap.SetCornerHeightsCm(MakeUniformSlopeX(cols, rows, 51));
            var badConstructs = new ConstructField(badMap);
            Assert.Equal(51, badMap.TileMaxSlopeCm(5, 5));
            for (int rot = 0; rot < 4; rot++)
            {
                Assert.Equal(OpResult.TooSteep, CheckPlacement(badMap, badConstructs, depot, 5, 5, rot));
                Assert.Equal(OpResult.TooSteep, CheckPlacement(badMap, badConstructs, sorter, 5, 5, rot));
            }

            // Rotation-aware check: put a single steep tile at (6, 5) only (east of anchor 5, 5).
            // Rot 0 (east, across south): tiles (5,5),(6,5),(5,6),(6,6) -> covers (6,5) -> TooSteep.
            // Rot 1 (south, across west): tiles (5,5),(5,6),(4,5),(4,6) -> avoids (6,5) -> Ok.
            // Rot 2 (west, across north): tiles (5,5),(4,5),(5,4),(4,4) -> avoids (6,5) -> Ok.
            // Rot 3 (north, across east): tiles (5,5),(5,4),(6,5),(6,4) -> covers (6,5) -> TooSteep.
            var rotMap = MakeSyntheticMap(cols, rows);
            var rotCorners = new short[(cols + 1) * (rows + 1)];
            SetCorner(rotCorners, cols, 7, 5, 60);
            SetCorner(rotCorners, cols, 7, 6, 60);
            rotMap.SetCornerHeightsCm(rotCorners);
            var rotConstructs = new ConstructField(rotMap);
            Assert.Equal(OpResult.TooSteep, CheckPlacement(rotMap, rotConstructs, depot, 5, 5, 0));
            Assert.Equal(OpResult.Ok, CheckPlacement(rotMap, rotConstructs, depot, 5, 5, 1));
            Assert.Equal(OpResult.Ok, CheckPlacement(rotMap, rotConstructs, depot, 5, 5, 2));
            Assert.Equal(OpResult.TooSteep, CheckPlacement(rotMap, rotConstructs, depot, 5, 5, 3));
        }

        [Fact]
        public void MultiTile3x3VehicleDepot_Enforces100CmCutFill_AndAllowsFlatHighPlateau()
        {
            const int cols = 12, rows = 12;
            var vdepot = Db.Building("vehicle_depot");

            // 33 cm/tile slope along Z -> 3 tiles span 99 cm (<= 100): Ok in all 4 rotations.
            var okMap = MakeSyntheticMap(cols, rows);
            okMap.SetCornerHeightsCm(MakeUniformSlopeZ(cols, rows, 33));
            var okConstructs = new ConstructField(okMap);
            for (int rot = 0; rot < 4; rot++)
                Assert.Equal(OpResult.Ok, CheckPlacement(okMap, okConstructs, vdepot, 6, 6, rot));

            // 34 cm/tile slope along Z -> each tile is 34 cm (<= 54), but 3 tiles span 102 cm (> 100): TooSteep in all 4 rotations.
            var badMap = MakeSyntheticMap(cols, rows);
            badMap.SetCornerHeightsCm(MakeUniformSlopeZ(cols, rows, 34));
            var badConstructs = new ConstructField(badMap);
            for (int rot = 0; rot < 4; rot++)
                Assert.Equal(OpResult.TooSteep, CheckPlacement(badMap, badConstructs, vdepot, 6, 6, rot));

            // Flat plateau at +800 cm (8 m elevation): cut/fill is 0 cm -> Ok!
            var plateau = MakeSyntheticMap(cols, rows);
            plateau.SetCornerHeightsCm(MakeUniformSlopeX(cols, rows, 0, baseCm: 800));
            var plateauConstructs = new ConstructField(plateau);
            Assert.Equal(OpResult.Ok, CheckPlacement(plateau, plateauConstructs, vdepot, 6, 6, 0));
            Assert.Equal(OpResult.Ok, CheckPlacement(plateau, plateauConstructs, Db.Building("depot"), 6, 6, 0));
        }

        [Fact]
        public void SmallPort_ChecksLandQuaySlopeAndCutFill_IgnoringWaterRows()
        {
            const int cols = 12, rows = 12;
            var tiles = new TileType[cols * rows];
            for (int z = 0; z < rows; z++)
                for (int x = 0; x < cols; x++)
                    tiles[z * cols + x] = z >= 6 ? TileType.DeepWater : TileType.Grass;

            var port = Db.Building("small_port");
            // Anchor (6, 4) facing South (rot=1): land quay tiles x in {4,5,6}, z in {4,5}; water tiles z in {6,7}.
            // 1. Quay tiles rise +50 cm across 2 rows (z=4..6 -> 100 cm): Ok.
            var okMap = MakeSyntheticMap(cols, rows, tiles: tiles);
            var okCorners = new short[(cols + 1) * (rows + 1)];
            for (int cx = 0; cx <= cols; cx++)
            {
                SetCorner(okCorners, cols, cx, 4, 100);
                SetCorner(okCorners, cols, cx, 5, 50);
                // Put a huge artificial cliff only on the deep water far edge (z=8): water rows are exempt.
                SetCorner(okCorners, cols, cx, 8, -300);
            }
            okMap.SetCornerHeightsCm(okCorners);
            Assert.Equal(OpResult.Ok, CheckPlacement(okMap, new ConstructField(okMap), port, 6, 4, 1));

            // 2. Quay tiles rise +51 cm per row (102 cm cut/fill > 100 cm, even though each tile is 51 <= 54): TooSteep.
            var cutMap = MakeSyntheticMap(cols, rows, tiles: tiles);
            var cutCorners = new short[(cols + 1) * (rows + 1)];
            for (int cx = 0; cx <= cols; cx++)
            {
                SetCorner(cutCorners, cols, cx, 4, 102);
                SetCorner(cutCorners, cols, cx, 5, 51);
            }
            cutMap.SetCornerHeightsCm(cutCorners);
            Assert.Equal(OpResult.TooSteep, CheckPlacement(cutMap, new ConstructField(cutMap), port, 6, 4, 1));

            // 3. Quay tile slope 55 cm (> 54 cm) on a single quay tile: TooSteep.
            var slopeMap = MakeSyntheticMap(cols, rows, tiles: tiles);
            var slopeCorners = new short[(cols + 1) * (rows + 1)];
            SetCorner(slopeCorners, cols, 4, 4, 55);
            slopeMap.SetCornerHeightsCm(slopeCorners);
            Assert.Equal(OpResult.TooSteep, CheckPlacement(slopeMap, new ConstructField(slopeMap), port, 6, 4, 1));
        }

        [Fact]
        public void BeltsSplittersMergersRampsAndElevatedBelts_AllowUpTo73Cm_AndRefuse74Cm()
        {
            const int cols = 10, rows = 10;
            const int tx = 4, tz = 4;

            var okMap = MakeSyntheticMap(cols, rows);
            okMap.SetCornerHeightsCm(MakeUniformSlopeX(cols, rows, BeltMaxSlopeCm)); // 73 cm = 20°
            var okConstructs = new ConstructField(okMap);
            Assert.Equal(73, okMap.TileMaxSlopeCm(tx, tz));
            foreach (string id in BeltFamilyIds)
            {
                var def = Db.Building(id);
                for (int rot = 0; rot < def.Rotations; rot++)
                    Assert.Equal(OpResult.Ok, CheckPlacement(okMap, okConstructs, def, tx, tz, rot));
            }

            var badMap = MakeSyntheticMap(cols, rows);
            badMap.SetCornerHeightsCm(MakeUniformSlopeX(cols, rows, BeltMaxSlopeCm + 1)); // 74 cm > 20°
            var badConstructs = new ConstructField(badMap);
            foreach (string id in BeltFamilyIds)
            {
                var def = Db.Building(id);
                for (int rot = 0; rot < def.Rotations; rot++)
                    Assert.Equal(OpResult.TooSteep, CheckPlacement(badMap, badConstructs, def, tx, tz, rot));
            }

            // Belt Ramp 1x2: anchor tile flat, second tile steep (74 cm) -> refused for both up (rot=0) and down (rot=4),
            // allowed when turned away (rot=2 / rot=6).
            var rampMap = MakeSyntheticMap(cols, rows);
            var rampCorners = new short[(cols + 1) * (rows + 1)];
            SetCorner(rampCorners, cols, tx + 2, tz, 74);
            SetCorner(rampCorners, cols, tx + 2, tz + 1, 74);
            rampMap.SetCornerHeightsCm(rampCorners);
            var rampConstructs = new ConstructField(rampMap);
            var ramp = Db.Building("belt_mk1_ramp");
            Assert.Equal(0, rampMap.TileMaxSlopeCm(tx, tz));
            Assert.Equal(74, rampMap.TileMaxSlopeCm(tx + 1, tz));
            Assert.Equal(OpResult.TooSteep, CheckPlacement(rampMap, rampConstructs, ramp, tx, tz, 0));
            Assert.Equal(OpResult.TooSteep, CheckPlacement(rampMap, rampConstructs, ramp, tx, tz, 4));
            Assert.Equal(OpResult.Ok, CheckPlacement(rampMap, rampConstructs, ramp, tx, tz, 2));
            Assert.Equal(OpResult.Ok, CheckPlacement(rampMap, rampConstructs, ramp, tx, tz, 6));

            // Flat belt replace branch: replacing an existing belt on a gentle slope (73 cm) is Ok; on 74 cm is TooSteep.
            var belt1 = Db.Building("belt_mk1");
            var belt2 = Db.Building("belt_mk2");
            okConstructs.Add(belt1, tx, tz, 0, belt1.Hp, 0);
            Assert.Equal(OpResult.Ok, CheckPlacement(okMap, okConstructs, belt2, tx, tz, 1));
            badConstructs.Add(belt1, tx, tz, 0, belt1.Hp, 0);
            Assert.Equal(OpResult.TooSteep, CheckPlacement(badMap, badConstructs, belt2, tx, tz, 1));
        }

        [Fact]
        public void StraightAndUndergroundPipes_AllowNonCliffSlopesUpTo140Cm_RefuseCliff141Cm_WhilePipeMachinesUseBuildingRule()
        {
            const int cols = 8, rows = 8;
            const int tx = 3, tz = 3;

            // Steep non-cliff slope (100 cm and exact 140 cm boundary): pipe & pipe_underground Ok, pipe machines TooSteep.
            foreach (int slopeCm in new[] { 100, IslandTerrain.CliffSlopeCm })
            {
                var map = MakeSyntheticMap(cols, rows);
                map.SetCornerHeightsCm(MakeUniformSlopeX(cols, rows, slopeCm));
                var constructs = new ConstructField(map);
                Assert.False(map.IsCliff(tx, tz));
                Assert.Equal(OpResult.Ok, CheckPlacement(map, constructs, Db.Building("pipe"), tx, tz, 0));
                Assert.Equal(OpResult.Ok, CheckPlacement(map, constructs, Db.Building("pipe_underground"), tx, tz, 0));
                Assert.Equal(OpResult.TooSteep, CheckPlacement(map, constructs, Db.Building("pipe_inlet"), tx, tz, 0));
                Assert.Equal(OpResult.TooSteep, CheckPlacement(map, constructs, Db.Building("pipe_outlet"), tx, tz, 0));
                Assert.Equal(OpResult.TooSteep, CheckPlacement(map, constructs, Db.Building("pipe_junction"), tx, tz, 0));
            }

            // Cliff (141 cm > 140 cm): all pipes refused.
            var cliffMap = MakeSyntheticMap(cols, rows);
            cliffMap.SetCornerHeightsCm(MakeUniformSlopeX(cols, rows, IslandTerrain.CliffSlopeCm + 1));
            var cliffConstructs = new ConstructField(cliffMap);
            Assert.True(cliffMap.IsCliff(tx, tz));
            foreach (string id in new[] { "pipe", "pipe_underground", "pipe_inlet", "pipe_outlet", "pipe_junction" })
                Assert.Equal(OpResult.TooSteep, CheckPlacement(cliffMap, cliffConstructs, Db.Building(id), tx, tz, 0));
        }

        [Fact]
        public void ExistingTileVerdicts_TakePrecedenceOverSlopeVerdicts()
        {
            const int cols = 8, rows = 8;
            var tiles = new TileType[cols * rows];
            for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Grass;
            tiles[2 * cols + 2] = TileType.Street;
            tiles[2 * cols + 3] = TileType.Water;
            tiles[2 * cols + 4] = TileType.Building;

            var map = MakeSyntheticMap(cols, rows, tiles: tiles);
            // Make EVERY tile a cliff (> 140 cm).
            map.SetCornerHeightsCm(MakeUniformSlopeX(cols, rows, 160));
            var constructs = new ConstructField(map);
            var wall = Db.Building("wall_wood");
            var belt = Db.Building("belt_mk1");
            var pipe = Db.Building("pipe");
            var pump = Db.Building("oil_pump");
            var depot = Db.Building("depot");

            // Street still returns OnStreet for wall (and TooSteep for belt which is allowed on streets).
            Assert.Equal(OpResult.OnStreet, CheckPlacement(map, constructs, wall, 2, 2, 0));
            Assert.Equal(OpResult.TooSteep, CheckPlacement(map, constructs, belt, 2, 2, 0));

            // Water still returns NotOnWater.
            Assert.Equal(OpResult.NotOnWater, CheckPlacement(map, constructs, wall, 3, 2, 0));
            Assert.Equal(OpResult.NotOnWater, CheckPlacement(map, constructs, belt, 3, 2, 0));
            Assert.Equal(OpResult.NotOnWater, CheckPlacement(map, constructs, pipe, 3, 2, 0));

            // Building / occupied tile still returns Blocked.
            Assert.Equal(OpResult.Blocked, CheckPlacement(map, constructs, wall, 4, 2, 0));
            constructs.Add(wall, 5, 2, 0, wall.Hp, 0);
            Assert.Equal(OpResult.Blocked, CheckPlacement(map, constructs, wall, 5, 2, 0));

            // Oil pump off seep still returns NotOnSeep.
            Assert.Equal(OpResult.NotOnSeep, CheckPlacement(map, constructs, pump, 1, 1, 0));

            // Multi-tile 2x2 Depot where anchor (1, 2) is open cliff grass and (2, 2) is street -> OnStreet wins over TooSteep!
            Assert.Equal(OpResult.OnStreet, CheckPlacement(map, constructs, depot, 1, 2, 0));
        }

        [Fact]
        public void SimWorld_VerticalBuildReach_RefusesAbove4m_AllowsWithin4m_AndJumpApexStaysInReach()
        {
            // Verify jump height and Bunny Hop double jump stay well below VerticalBuildReach on flat ground.
            float jumpHeight = Db.Balance.GetFloat("jumpHeight");
            Assert.True(jumpHeight < VerticalBuildReach, $"jumpHeight {jumpHeight} >= {VerticalBuildReach}");
            Assert.True(jumpHeight * 2f < VerticalBuildReach, $"double jump {jumpHeight * 2f} >= {VerticalBuildReach}");

            // Fresh Small Island world with a controlled synthetic relief patch:
            // two flat plateaus separated by a steep scarp (player stands on one, builds on the other).
            var world = new SimWorld(Db, new SimSettings { Seed = 7, MapId = WorldGenerator.SmallIsland, Raids = false });
            var host = world.AddPlayer("host")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("log"), 40)));

            var map = world.Map;
            var wall = Db.Building("wall_wood");
            // Find an open 6x2 horizontal grass strip.
            int baseX = -1, baseZ = -1;
            for (int z = 6; z < map.Rows - 6 && baseX < 0; z++)
                for (int x = 6; x < map.Cols - 10 && baseX < 0; x++)
                {
                    bool open = true;
                    for (int dx = 0; dx < 6 && open; dx++)
                        if (CheckTile(map, world.Constructs, x + dx, z) != OpResult.Ok) open = false;
                    if (open) { baseX = x; baseZ = z; }
                }
            Assert.True(baseX >= 0, "no open 6-tile strip found");

            // Plateau A at x <= baseX + 1: 0 cm; scarp across x = baseX + 2; Plateau B at x >= baseX + 3: +450 cm (4.5 m).
            var corners = new short[map.CornerCols * map.CornerRows];
            for (int cz = 0; cz < map.CornerRows; cz++)
                for (int cx = baseX + 3; cx < map.CornerCols; cx++)
                    corners[cz * map.CornerCols + cx] = 450;
            map.SetCornerHeightsCm(corners);

            // Horizontal distance from (baseX+1) to (baseX+3) is 4 m (well within 8 m horizontal reach),
            // but vertical delta is 4.5 m (> 4.0 m VerticalBuildReach) -> OutOfRange!
            SimDriver.Teleport(map, host, TileCentre(baseX + 1), TileCentre(baseZ));
            Assert.Equal(0f, host.Move.Y);
            Assert.Equal(4.5f, map.HeightAt(TileCentre(baseX + 3), TileCentre(baseZ)));
            Assert.Equal(OpResult.OutOfRange, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, wall.Index, baseX + 3, baseZ, 0)));

            // Reverse direction: player on high plateau (4.5 m), target on low plateau (0 m) -> OutOfRange!
            SimDriver.Teleport(map, host, TileCentre(baseX + 4), TileCentre(baseZ));
            Assert.Equal(4.5f, host.Move.Y);
            Assert.Equal(OpResult.OutOfRange, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, wall.Index, baseX + 1, baseZ, 0)));

            // Lower plateau B to exact 400 cm (4.0 m == VerticalBuildReach): allowed from both directions!
            for (int cz = 0; cz < map.CornerRows; cz++)
                for (int cx = baseX + 3; cx < map.CornerCols; cx++)
                    corners[cz * map.CornerCols + cx] = 400;
            map.SetCornerHeightsCm(corners);

            SimDriver.Teleport(map, host, TileCentre(baseX + 1), TileCentre(baseZ));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, wall.Index, baseX + 3, baseZ, 0)));
            Assert.NotNull(world.Constructs.At(baseX + 3, baseZ));

            SimDriver.Teleport(map, host, TileCentre(baseX + 4), TileCentre(baseZ));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, wall.Index, baseX + 1, baseZ, 0)));
            Assert.NotNull(world.Constructs.At(baseX + 1, baseZ));

            // Flat map jumping player stays within VerticalBuildReach at jump apex.
            var flatWorld = new SimWorld(Db, new SimSettings { Seed = 3, Raids = false });
            var jumper = flatWorld.AddPlayer("jumper")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(flatWorld, jumper, SimRequest.StartRun(0)));
            Assert.True(flatWorld.Give(jumper.Inventory, ItemStack.OfItem(Db.Item("log"), 10)));
            SimDriver.Teleport(jumper, TileCentre(21), TileCentre(15));
            // Jump and step to near apex.
            flatWorld.QueueInput(jumper.Id, new PlayerInput { Seq = 1, Buttons = InputButtons.Jump });
            flatWorld.Step();
            for (int t = 2; t <= 9; t++)
            {
                flatWorld.QueueInput(jumper.Id, new PlayerInput { Seq = (uint)t });
                flatWorld.Step();
            }
            Assert.InRange(jumper.Move.Y, 0.8f, jumpHeight + 0.1f);
            Assert.Equal(OpResult.Ok, SimDriver.Request(flatWorld, jumper, SimRequest.PlaceConstruct(0, wall.Index, 22, 15, 0)));
        }

        [Fact]
        public void PlaceLineOp_AcrossGentleSteepAndCliffTiles_SkipsTooSteepAndBuildsValidTiles()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 11, MapId = WorldGenerator.SmallIsland, Raids = false });
            var host = world.AddPlayer("host")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("log"), 40)));
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("plank"), 40)));
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("iron_ingot"), 40)));

            var map = world.Map;
            int bx = -1, bz = -1;
            for (int z = 6; z < map.Rows - 6 && bx < 0; z++)
                for (int x = 6; x < map.Cols - 10 && bx < 0; x++)
                {
                    bool open = true;
                    for (int dx = 0; dx < 5 && open; dx++)
                        if (CheckTile(map, world.Constructs, x + dx, z) != OpResult.Ok
                            || CheckTile(map, world.Constructs, x + dx, z + 1) != OpResult.Ok) open = false;
                    if (open) { bx = x; bz = z; }
                }
            Assert.True(bx >= 0);

            // Profile across 5 tiles along X (columns bx..bx+4), flat heights kept <= 300 cm so vertical reach never triggers:
            // bx+0: 0 -> 0 (0 cm, flat)
            // bx+1: 0 -> 65 (65 cm, > 54 building limit, <= 73 belt limit)
            // bx+2: 65 -> 220 (155 cm, cliff!)
            // bx+3: 220 -> 220 (0 cm, flat)
            // bx+4: 220 -> 260 (40 cm, gentle <= 54)
            var corners = new short[map.CornerCols * map.CornerRows];
            short[] colH = { 0, 0, 65, 220, 220, 260 };
            for (int cz = 0; cz < map.CornerRows; cz++)
                for (int cx = 0; cx < map.CornerCols; cx++)
                {
                    int idx = Math.Clamp(cx - bx, 0, colH.Length - 1);
                    corners[cz * map.CornerCols + cx] = colH[idx];
                }
            map.SetCornerHeightsCm(corners);

            SimDriver.Teleport(map, host, TileCentre(bx + 2), TileCentre(bz));

            // Row bz: Wooden Wall drag across bx..bx+4 -> builds bx+0, bx+3, bx+4; skips bx+1 (65 cm > 54) and bx+2 (cliff).
            var wall = Db.Building("wall_wood");
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, wall.Index, bx, bz, bx + 4, bz, 0)));
            Assert.NotNull(world.Constructs.At(bx, bz));
            Assert.Null(world.Constructs.At(bx + 1, bz));
            Assert.Null(world.Constructs.At(bx + 2, bz));
            Assert.NotNull(world.Constructs.At(bx + 3, bz));
            Assert.NotNull(world.Constructs.At(bx + 4, bz));

            // Drag covering ONLY steep/cliff tiles (bx+1..bx+2) returns TooSteep and builds nothing.
            Assert.Equal(OpResult.TooSteep, SimDriver.Request(world, host, SimRequest.PlaceLine(0, wall.Index, bx + 1, bz, bx + 2, bz, 0)));

            // Row bz+1: Conveyor Belt drag across bx..bx+4 -> builds bx+0, bx+1 (65 <= 73!), bx+3, bx+4; skips bx+2 (cliff).
            var belt = Db.Building("belt_mk1");
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, belt.Index, bx, bz + 1, bx + 4, bz + 1, 0)));
            Assert.NotNull(world.Constructs.At(bx, bz + 1));
            Assert.NotNull(world.Constructs.At(bx + 1, bz + 1));
            Assert.Null(world.Constructs.At(bx + 2, bz + 1));
            Assert.NotNull(world.Constructs.At(bx + 3, bz + 1));
            Assert.NotNull(world.Constructs.At(bx + 4, bz + 1));
        }

        [Collection(ZeroAllocationCollection.Name)]
        public class ZeroAllocation
        {
            [Fact]
            public void FlatAndReliefMaps_CheckSlopeIsZeroAllocation()
            {
                var flat = MakeSyntheticMap(8, 8);
                Assert.Null(flat.Relief);
                var relief = MakeSyntheticMap(8, 8);
                relief.SetCornerHeightsCm(MakeUniformSlopeX(8, 8, 40));
                var depot = Db.Building("depot");
                var wall = Db.Building("wall_wood");
                var belt = Db.Building("belt_mk1");
                var pipe = Db.Building("pipe");

                // Warm up JIT.
                int ok = 0;
                if (CheckSlope(flat, depot, 2, 2, 0) == OpResult.Ok) ok++;
                if (CheckSlope(relief, depot, 2, 2, 0) == OpResult.Ok) ok++;
                if (CheckSlope(relief, wall, 2, 2, 0) == OpResult.Ok) ok++;
                if (CheckSlope(relief, belt, 2, 2, 0) == OpResult.Ok) ok++;
                if (CheckSlope(relief, pipe, 2, 2, 0) == OpResult.Ok) ok++;
                Assert.Equal(5, ok);

                int flatOk = 0, reliefOk = 0;
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 1000; i++)
                {
                    if (CheckSlope(flat, depot, 2, 2, i & 3) == OpResult.Ok) flatOk++;
                    if (CheckSlope(flat, wall, 2, 2, i & 1) == OpResult.Ok) flatOk++;
                    if (CheckSlope(flat, belt, 2, 2, i & 3) == OpResult.Ok) flatOk++;
                    if (CheckSlope(flat, pipe, 2, 2, i & 3) == OpResult.Ok) flatOk++;
                    if (CheckSlope(relief, depot, 2, 2, i & 3) == OpResult.Ok) reliefOk++;
                    if (CheckSlope(relief, wall, 2, 2, i & 1) == OpResult.Ok) reliefOk++;
                    if (CheckSlope(relief, belt, 2, 2, i & 3) == OpResult.Ok) reliefOk++;
                    if (CheckSlope(relief, pipe, 2, 2, i & 3) == OpResult.Ok) reliefOk++;
                }
                long after = GC.GetAllocatedBytesForCurrentThread();
                Assert.Equal(0L, after - before);
                Assert.Equal(4000, flatOk);
                Assert.Equal(4000, reliefOk);
            }
        }
    }
}
