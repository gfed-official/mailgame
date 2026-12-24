using System;
using System.Linq;
using PerformativeMail.Sim.Automation;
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
    /// V-10 deterministic Sim tests: on-foot walkable slope limit (&lt;= ~35°, ADR-0026 700‰, tan = 0.70,
    /// matching <see cref="IslandTerrain.CliffSlopeCm"/> = 140 cm / <see cref="WorldMap.IsCliff"/>),
    /// steep slope (&gt; 35°, including 45° and non-cliff diagonal tiles) blocking and tangential sliding,
    /// step-up (&lt;= 0.75 m) vs blocking (&gt; 0.75 m) ledges, cliff drop (&gt; 0.50 m) into freefall and
    /// clean landing (AirStepUp = 0.15 m), unchanged jump apex on slopes, sloped belt riding &amp; Belt Ramp
    /// cliff crossing, height-aware ConstructField.Push (against ConstructBaseY + Def.Height),
    /// height-aware ConstructField.Between cover, and flat-map parity.
    /// </summary>
    public class PlayerSlopeMovementTests
    {
        private const int Tps = SimConstants.TickRate;
        private static ContentDb Db => TestContent.Db;
        private static MoveConstants Consts => MoveConstants.From(Db);
        private static BuildingDef WallWood => Db.Building("wall_wood");
        private static BuildingDef Chest => Db.Building("chest");
        private static BuildingDef Depot => Db.Building("depot");
        private static BuildingDef Belt => Db.Building("belt_mk1");
        private static BuildingDef Ramp => Db.Building("belt_mk1_ramp");

        private static PlayerInput Input(float mx, float mz, InputButtons buttons = InputButtons.None) => new PlayerInput
        {
            MoveX = PlayerInput.QuantizeAxis(mx),
            MoveZ = PlayerInput.QuantizeAxis(mz),
            Buttons = buttons,
        };

        private static WorldMap MakeOpenMap(int cols, int rows, short[]? corners = null)
        {
            var tiles = new TileType[cols * rows];
            Array.Fill(tiles, TileType.Grass);
            var map = new WorldMap
            {
                Id = $"v10_slope_{cols}x{rows}",
                Name = "V10 Slope Test",
                Cols = cols,
                Rows = rows,
                Tiles = tiles,
                TileDistrict = new byte[cols * rows],
                Destinations = Array.Empty<DestinationDef>(),
                PostOffice = new PostOfficeDef { IntakeX = -100f, IntakeZ = -100f, SpawnPadX = -100f, SpawnPadZ = -100f },
                Bare = true,
            };
            if (corners != null) map.SetCornerHeightsCm(corners);
            return map;
        }

        private static short[] UniformSlopeX(int cols, int rows, int stepCmPerTile, int baseCm = 0)
        {
            int stride = cols + 1;
            var corners = new short[stride * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * stride + cx] = (short)(baseCm + cx * stepCmPerTile);
            return corners;
        }

        private static short[] ColumnProfile(int cols, int rows, Func<int, int> heightAtCornerX)
        {
            int stride = cols + 1;
            var corners = new short[stride * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * stride + cx] = (short)heightAtCornerX(cx);
            return corners;
        }

        private static short[] RowProfile(int cols, int rows, Func<int, int> heightAtCornerZ)
        {
            int stride = cols + 1;
            var corners = new short[stride * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
            {
                short h = (short)heightAtCornerZ(cz);
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * stride + cx] = h;
            }
            return corners;
        }

        private static PlayerMoveState GroundedAt(WorldMap map, float x, float z) => new PlayerMoveState
        {
            X = x,
            Y = map.HeightAt(x, z),
            Z = z,
            Grounded = true,
        };

        // -----------------------------------------------------------------------------------------
        // 1. Walkable slopes (<= ~35°, tan = 0.70, ADR-0026 / CliffSlopeCm): uphill and downhill grounded
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void MaxWalkableSlope_MatchesAdr0026AndCliffSlopeCm()
        {
            Assert.Equal(0.70f, PlayerMovement.MaxWalkableSlope);
            Assert.Equal(IslandTerrain.CliffSlopeCm / (SimConstants.TileSize * 100f), PlayerMovement.MaxWalkableSlope);
        }

        [Theory]
        [InlineData(100)] // ~26.6° (tan 0.50)
        [InlineData(140)] // ~35.0° exact (CliffSlopeCm / MaxWalkableSlope, tan 0.70)
        public void WalkAndSprint_UpAndDownWalkableSlope_StaysGroundedAndSmooth(int stepCmPerTile)
        {
            var map = MakeOpenMap(14, 8, UniformSlopeX(14, 8, stepCmPerTile, baseCm: 0));
            var c = Consts;

            // Walk east uphill across 4 tiles (8 m).
            var s = GroundedAt(map, TileCentre(2), TileCentre(4));
            float startX = s.X, startY = s.Y;
            for (int t = 0; t < 60; t++)
            {
                PlayerMovement.Step(ref s, Input(1f, 0f), map, 1f, c);
                Assert.True(s.Grounded, $"detached walking uphill on {stepCmPerTile} cm/tile at tick {t}");
                Assert.Equal(map.HeightAt(s.X, s.Z), s.Y, 4);
            }
            Assert.InRange(s.X - startX, 9.8f, 10.2f);
            float expectedRise = (s.X - startX) * (stepCmPerTile / 200f);
            Assert.InRange(s.Y - startY, expectedRise - 0.05f, expectedRise + 0.05f);

            // Sprint west downhill back to start: must stay grounded (per-tick drop <= 0.175 m <= StepDownHeight 0.50 m).
            float topX = s.X, topY = s.Y;
            for (int t = 0; t < 40; t++)
            {
                PlayerMovement.Step(ref s, Input(-1f, 0f, InputButtons.Sprint), map, 1f, c);
                Assert.True(s.Grounded, $"detached sprinting downhill on {stepCmPerTile} cm/tile at tick {t}");
                Assert.Equal(map.HeightAt(s.X, s.Z), s.Y, 4);
            }
            Assert.True(s.X < topX - 8f, $"expected sprint downhill, x={s.X:0.00} from {topX:0.00}");
            Assert.True(s.Y < topY - 3f, $"expected Y to descend, y={s.Y:0.00} from {topY:0.00}");
        }

        [Fact]
        public void Walkable35DegreeSlope_WorksSymmetricallyAlongAllCardinalDirections()
        {
            // +Z rising at ~35° (140 cm/tile = CliffSlopeCm).
            var mapZ = MakeOpenMap(8, 14, RowProfile(8, 14, cz => cz * 140));
            var s = GroundedAt(mapZ, TileCentre(4), TileCentre(2));
            for (int t = 0; t < 45; t++)
            {
                PlayerMovement.Step(ref s, Input(0f, 1f), mapZ, 1f, Consts);
                Assert.True(s.Grounded);
                Assert.Equal(mapZ.HeightAt(s.X, s.Z), s.Y, 4);
            }
            Assert.True(s.Z > TileCentre(5), $"expected +Z climb, z={s.Z:0.00}");

            // -X rising at ~35° (140 cm/tile).
            var mapNegX = MakeOpenMap(14, 8, ColumnProfile(14, 8, cx => (14 - cx) * 140));
            var sn = GroundedAt(mapNegX, TileCentre(11), TileCentre(4));
            for (int t = 0; t < 45; t++)
            {
                PlayerMovement.Step(ref sn, Input(-1f, 0f), mapNegX, 1f, Consts);
                Assert.True(sn.Grounded);
                Assert.Equal(mapNegX.HeightAt(sn.X, sn.Z), sn.Y, 4);
            }
            Assert.True(sn.X < TileCentre(8), $"expected -X climb, x={sn.X:0.00}");
        }

        // -----------------------------------------------------------------------------------------
        // 2. Steep slopes & cliffs (> ~35°, tan > 0.70): blocked + tangential sliding, no tunneling, no jump-climbing
        // -----------------------------------------------------------------------------------------

        [Theory]
        [InlineData(150)] // ~36.9° (tan 0.75, just over CliffSlopeCm)
        [InlineData(160)] // ~38.7° (tan 0.80)
        [InlineData(200)] // 45.0° (tan 1.00 — steep under ADR-0026 0.70 limit)
        [InlineData(350)] // 60.3° cliff (tan 1.75)
        [InlineData(550)] // 70.0° cliff (tan 2.75)
        public void SteepCliffFace_BlocksDirectWalkAndSprint_AndSlidesTangentially(int cliffHeightCm)
        {
            // Flat ground x <= 8.0 (cx <= 4), steep cliff across tile 4 (x = 8..10), flat plateau x >= 10.
            var map = MakeOpenMap(14, 14, ColumnProfile(14, 14, cx => cx <= 4 ? 0 : cliffHeightCm));
            var c = Consts;
            float cliffFootX = 4 * SimConstants.TileSize; // 8.0 m
            float cliffHeightM = cliffHeightCm / 100f;

            // 1. Direct walk & sprint east into cliff: blocked before cliff face, never climbs or tunnels.
            var direct = GroundedAt(map, 6.5f, 10.0f);
            for (int t = 0; t < 60; t++)
            {
                PlayerMovement.Step(ref direct, Input(1f, 0f, InputButtons.Sprint), map, 1f, c);
                Assert.True(direct.Grounded);
                Assert.True(direct.X <= cliffFootX - c.Radius + 0.02f,
                    $"penetrated {cliffHeightCm} cm cliff at tick {t}: x={direct.X:0.000}, y={direct.Y:0.000}");
                Assert.Equal(0f, direct.Y, 3);
            }
            // Reached right up to contact with cliff foot (8.0 - r = 7.6 m), not stuck far back.
            Assert.InRange(direct.X, cliffFootX - c.Radius - 0.05f, cliffFootX - c.Radius + 0.02f);

            // 2. Diagonal push (+X, +Z) into cliff: blocked in X, slides smoothly along +Z at tangential speed.
            var slide = GroundedAt(map, cliffFootX - c.Radius - 0.1f, 6.0f);
            float d = MathF.Sqrt(0.5f);
            for (int t = 0; t < 45; t++)
            {
                PlayerMovement.Step(ref slide, Input(d, d), map, 1f, c);
                Assert.True(slide.Grounded);
                Assert.True(slide.X <= cliffFootX - c.Radius + 0.02f, $"climbed while sliding: x={slide.X:0.000}");
                Assert.Equal(0f, slide.Y, 3);
            }
            // 45 ticks = 1.5 s at 5 m/s * 0.707 = ~5.3 m tangential progress along +Z.
            Assert.True(slide.Z > 10.5f, $"expected smooth tangential slide along +Z, z={slide.Z:0.00}");

            // 3. Shallow oblique zig-zag attempt (mostly +Z, slightly +X): still cannot climb the cliff face!
            var zigzag = GroundedAt(map, cliffFootX - c.Radius, 6.0f);
            for (int t = 0; t < 60; t++)
            {
                PlayerMovement.Step(ref zigzag, Input(0.25f, 0.96f), map, 1f, c);
                Assert.True(zigzag.X <= cliffFootX - c.Radius + 0.02f, $"zig-zag climbed cliff: x={zigzag.X:0.000}");
                Assert.Equal(0f, zigzag.Y, 3);
            }
            Assert.True(zigzag.Z > 14f, $"expected shallow slide progress, z={zigzag.Z:0.00}");

            // 4. Slow creep at the foot crease (verifying MinSlopeAt's 0.2 mm crease band cannot be exploited).
            var creep = GroundedAt(map, cliffFootX - c.Radius - 0.01f, 10.0f);
            for (int t = 0; t < 120; t++)
            {
                PlayerMovement.Step(ref creep, Input(0.05f, 0f), map, 1f, c);
                Assert.True(creep.Grounded);
                Assert.True(creep.X <= cliffFootX - c.Radius + 0.02f,
                    $"slow creep climbed {cliffHeightCm} cm foot crease at tick {t}: x={creep.X:0.000}, y={creep.Y:0.000}");
                Assert.Equal(0f, creep.Y, 3);
            }

            // 5. Repeated jumping while pushing into cliff cannot jump-climb onto the plateau.
            var jumper = GroundedAt(map, cliffFootX - c.Radius, 10.0f);
            for (int t = 0; t < 90; t++)
            {
                var btns = (t % 20 == 0) ? InputButtons.Jump : InputButtons.None;
                PlayerMovement.Step(ref jumper, Input(1f, 0f, btns), map, 1f, c);
                Assert.True(jumper.X < cliffFootX + SimConstants.TileSize - 0.05f,
                    $"jump-climbed onto {cliffHeightCm} cm plateau: x={jumper.X:0.00}, y={jumper.Y:0.00}");
                Assert.True(jumper.Y < cliffHeightM - 0.05f,
                    $"reached plateau height on {cliffHeightCm} cm cliff: x={jumper.X:0.00}, y={jumper.Y:0.00}");
            }
            // Let settle with no input: must slide off and land back at bottom y = 0, never stuck on the cliff face.
            for (int t = 0; t < 60; t++)
                PlayerMovement.Step(ref jumper, Input(0f, 0f), map, 1f, c);
            Assert.True(jumper.Grounded);
            Assert.Equal(0f, jumper.Y, 2);
            Assert.True(jumper.X <= cliffFootX + 0.05f, $"settled inside {cliffHeightCm} cm cliff at x={jumper.X:0.00}");
        }

        [Fact]
        public void NonCliffDiagonalSlopeAbovePoint70_StillBlocksUphillAndSlidesTangentially()
        {
            // Every tile edge is <= 130 cm <= CliffSlopeCm (140 cm), so IsCliff is FALSE everywhere,
            // yet the analytic diagonal gradient is sqrt(0.65^2 + 0.65^2) = 0.9192 (~42.6°) > 0.70!
            // Verifies the TileHasSlopeAboveCm fast path does not skip non-cliff steep diagonal tiles.
            int cols = 16, rows = 16, stride = cols + 1;
            var corners = new short[stride * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * stride + cx] = (short)(Math.Max(0, cx + cz - 10) * 130);
            var map = MakeOpenMap(cols, rows, corners);
            var relief = map.Relief!;

            // Confirm no tile is classified as IsCliff, while tiles in the diagonal ramp have slope > 0.70.
            for (int tz = 0; tz < rows; tz++)
                for (int tx = 0; tx < cols; tx++)
                    Assert.False(map.IsCliff(tx, tz), $"expected IsCliff == false at ({tx},{tz})");
            Assert.True(relief.TileHasSlopeAboveCm(7, 7, IslandTerrain.CliffSlopeCm));
            Assert.True(relief.SlopeAt(TileCentre(7), TileCentre(7)) > 0.91f);

            // Boundary sanity checks on TileHasSlopeAboveCm.
            var unit = MakeOpenMap(1, 1, new short[] { 0, 140, 0, 140 });
            Assert.False(unit.Relief!.TileHasSlopeAboveCm(0, 0, IslandTerrain.CliffSlopeCm));
            unit.SetCornerHeightsCm(new short[] { 0, 141, 0, 141 });
            Assert.True(unit.Relief!.TileHasSlopeAboveCm(0, 0, IslandTerrain.CliffSlopeCm));
            unit.SetCornerHeightsCm(new short[] { 0, 98, 98, 196 }); // 98^2 + 98^2 = 19208 <= 19600
            Assert.False(unit.Relief!.TileHasSlopeAboveCm(0, 0, IslandTerrain.CliffSlopeCm));
            unit.SetCornerHeightsCm(new short[] { 0, 100, 100, 200 }); // 100^2 + 100^2 = 20000 > 19600
            Assert.False(unit.IsCliff(0, 0));
            Assert.True(unit.Relief!.TileHasSlopeAboveCm(0, 0, IslandTerrain.CliffSlopeCm));

            // 1. Direct diagonal sprint (+X, +Z) from flat ground into the non-cliff 0.92 slope:
            //    must be blocked and never climb onto the steep face (with old IsCliff fast path this climbed > 6 m!).
            var c = Consts;
            float d = MathF.Sqrt(0.5f);
            var direct = GroundedAt(map, 8.0f, 8.0f);
            Assert.Equal(0f, direct.Y, 3);
            for (int t = 0; t < 60; t++)
            {
                PlayerMovement.Step(ref direct, Input(d, d, InputButtons.Sprint), map, 1f, c);
                Assert.True(direct.Grounded);
                Assert.True(direct.Y < 0.75f,
                    $"climbed non-cliff 0.92 diagonal slope at tick {t}: ({direct.X:0.00}, {direct.Z:0.00}, y={direct.Y:0.00})");
                Assert.True(relief.MinSlopeAt(direct.X, direct.Z, out _, out _, out _) <= PlayerMovement.MaxWalkableSlope + 1e-2f,
                    $"stood on non-cliff >0.70 face at ({direct.X:0.00}, {direct.Z:0.00})");
            }

            // 2. Pushing purely east (+X) into the non-cliff 0.92 diagonal slope slides southeast (+X, -Z)
            //    along the contour while staying on walkable slope and never climbing.
            var slide = GroundedAt(map, 8.5f, 10.0f);
            float startZ = slide.Z;
            for (int t = 0; t < 45; t++)
            {
                PlayerMovement.Step(ref slide, Input(1f, 0f), map, 1f, c);
                Assert.True(slide.Grounded);
                Assert.True(slide.Y < 0.75f, $"climbed while sliding non-cliff slope: y={slide.Y:0.00}");
                Assert.True(relief.MinSlopeAt(slide.X, slide.Z, out _, out _, out _) <= PlayerMovement.MaxWalkableSlope + 1e-2f);
            }
            Assert.True(slide.X > 9.5f && slide.Z < startZ - 1.0f,
                $"expected diagonal contour slide (+X, -Z), ended at ({slide.X:0.00}, {slide.Z:0.00})");
        }

        [Fact]
        public void SteepCliff_FacingWest_BlocksSymmetrically()
        {
            // High plateau x <= 8.0 (3.5 m), cliff sloping down east across tile 4, flat 0 m for x >= 10.0.
            var map = MakeOpenMap(14, 14, ColumnProfile(14, 14, cx => cx <= 4 ? 350 : 0));
            var c = Consts;
            float cliffFootX = 5 * SimConstants.TileSize; // 10.0 m

            var s = GroundedAt(map, 11.5f, 10.0f);
            for (int t = 0; t < 60; t++)
            {
                PlayerMovement.Step(ref s, Input(-1f, 0f, InputButtons.Sprint), map, 1f, c);
                Assert.True(s.Grounded);
                Assert.True(s.X >= cliffFootX + c.Radius - 0.02f, $"penetrated west cliff at tick {t}: x={s.X:0.000}");
                Assert.Equal(0f, s.Y, 3);
            }
            Assert.InRange(s.X, cliffFootX + c.Radius - 0.02f, cliffFootX + c.Radius + 0.05f);
        }

        [Fact]
        public void DiagonalCliff_BlocksUphillAndSlidesAlongDiagonalContour()
        {
            // Diagonal cliff rising toward (+X, +Z) where cx + cz > 10.
            int cols = 14, rows = 14, stride = cols + 1;
            var corners = new short[stride * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * stride + cx] = (short)(cx + cz <= 10 ? 0 : (cx + cz - 10) * 300);
            var map = MakeOpenMap(cols, rows, corners);
            var c = Consts;

            // Start on flat ground (cx+cz < 10) and push purely east (+X) into the diagonal cliff.
            // Note: tiles with 1 raised corner (0,0,0,300) have a shallow (<35°) bilinear foot apron near their
            // lower corner before crossing 0.70, so the player may step slightly onto that apron while staying
            // strictly on walkable slope (<= 0.70) and sliding southeast (+X, -Z) along the contour.
            var s = GroundedAt(map, 8.5f, 10.0f);
            float startZ = s.Z;
            for (int t = 0; t < 45; t++)
            {
                PlayerMovement.Step(ref s, Input(1f, 0f), map, 1f, c);
                Assert.True(s.Grounded);
                Assert.True(s.Y < 0.35f, $"climbed diagonal cliff: y={s.Y:0.00}");
                Assert.True(map.Relief!.MinSlopeAt(s.X, s.Z, out _, out _, out _) <= PlayerMovement.MaxWalkableSlope + 1e-2f,
                    $"stood on >35° cliff face at ({s.X:0.00}, {s.Z:0.00})");
            }
            // Pushing east against a NE-facing cliff slides southeast (+X, -Z) along the contour.
            Assert.True(s.X > 9.5f && s.Z < startZ - 1.0f,
                $"expected diagonal contour slide (+X, -Z), ended at ({s.X:0.00}, {s.Z:0.00})");
        }

        [Fact]
        public void BuildingAndCliffCorner_NeverTunnelsIntoSolidOrCliff()
        {
            var map = MakeOpenMap(14, 14, ColumnProfile(14, 14, cx => cx <= 4 ? 0 : 400));
            // Solid building at tile (3, 3) (x 6..8, z 6..8) meeting cliff at x = 8.
            map.Tiles[3 * map.Cols + 3] = TileType.Building;
            var c = Consts;

            var s = GroundedAt(map, 7.0f, 9.0f);
            for (int t = 0; t < 60; t++)
            {
                PlayerMovement.Step(ref s, Input(0.7f, -0.7f, InputButtons.Sprint), map, 1f, c);
                Assert.False(map.IsSolid((int)MathF.Floor(s.X / SimConstants.TileSize), (int)MathF.Floor(s.Z / SimConstants.TileSize)),
                    $"inside solid tile at ({s.X:0.00}, {s.Z:0.00})");
                Assert.True(s.Z >= 8f + c.Radius - 0.02f, $"clipped building south face: z={s.Z:0.00}");
                Assert.True(s.X <= 8f - c.Radius + 0.02f, $"clipped cliff west face: x={s.X:0.00}");
                Assert.Equal(0f, s.Y, 3);
            }
        }

        // -----------------------------------------------------------------------------------------
        // 3. Step-up <= 0.75 m ledge vs > 0.75 m ledge blocking
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void TerrainStepUp_AllowsUpToStepUpHeight_AndBlocksSteepLedgeAboveStepUpHeight()
        {
            var c = Consts;

            // A. Terrace ledge of exact StepUpHeight (0.75 m) from ground: walks smoothly up to 0.75 m.
            var terraceMap = MakeOpenMap(14, 8, ColumnProfile(14, 8, cx => cx <= 4 ? 0 : 75));
            var st = GroundedAt(terraceMap, 7.0f, 8.0f);
            for (int t = 0; t < 45; t++)
            {
                PlayerMovement.Step(ref st, Input(1f, 0f), terraceMap, 1f, c);
                Assert.True(st.Grounded);
            }
            Assert.True(st.X > 11.0f, $"failed to step up 0.75 m terrace, x={st.X:0.00}");
            Assert.Equal(0.75f, st.Y, 3);

            // B. Steep (> ~35°, tan > 0.70) faces across multiple slopes (36.9°, 45°, 56.3°):
            //    - From a lip within StepUpHeight (~0.68 m below plateau): steps up cleanly!
            //    - From > StepUpHeight (~0.85 m below plateau, or at ground 0.0 m): BLOCKED!
            foreach (int plateauCm in new[] { 150, 200, 300 })
            {
                var steepMap = MakeOpenMap(14, 8, ColumnProfile(14, 8, cx => cx <= 4 ? 0 : plateauCm));
                float plateauM = plateauCm / 100f;
                float slope = plateauCm / 200f;

                // ~0.68 m remaining rise (<= 0.75 m StepUpHeight): steps up cleanly onto plateau.
                float stepStartX = 10.0f - 0.68f / slope;
                var canStep = GroundedAt(steepMap, stepStartX, 8.0f);
                Assert.InRange(plateauM - canStep.Y, 0.64f, PlayerMovement.StepUpHeight);
                for (int t = 0; t < 35; t++)
                    PlayerMovement.Step(ref canStep, Input(1f, 0f), steepMap, 1f, c);
                Assert.True(canStep.X > 11.0f,
                    $"expected step-up on <= 0.75 m steep lip ({plateauCm} cm/tile), stopped at x={canStep.X:0.00}");
                Assert.True(canStep.Grounded);
                Assert.Equal(plateauM, canStep.Y, 3);

                // ~0.85 m remaining rise (> 0.75 m StepUpHeight): blocked!
                float blockStartX = 10.0f - 0.85f / slope;
                var tooTall = GroundedAt(steepMap, blockStartX, 8.0f);
                Assert.True(plateauM - tooTall.Y > PlayerMovement.StepUpHeight);
                for (int t = 0; t < 35; t++)
                    PlayerMovement.Step(ref tooTall, Input(1f, 0f), steepMap, 1f, c);
                Assert.True(tooTall.X < 10.0f && tooTall.Y < plateauM - 0.05f,
                    $"steep > 0.75 m ledge ({plateauCm} cm/tile) should block, reached ({tooTall.X:0.00}, {tooTall.Y:0.00})");

                // From ground (plateauM > 0.75 m): blocked completely at cliff foot.
                var fromGround = GroundedAt(steepMap, 7.0f, 8.0f);
                for (int t = 0; t < 45; t++)
                    PlayerMovement.Step(ref fromGround, Input(1f, 0f), steepMap, 1f, c);
                Assert.True(fromGround.X <= 8.0f - c.Radius + 0.02f,
                    $"climbed {plateauCm} cm/tile steep face from ground: x={fromGround.X:0.00}");
                Assert.Equal(0f, fromGround.Y, 3);
            }
        }

        // -----------------------------------------------------------------------------------------
        // 4. Cliff drop (> 0.50 m) into freefall and clean landing + airborne jump onto reachable ledge
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void WalkingOffCliffDrop_DetachesIntoFreefall_AndLandsCleanlyBelow()
        {
            // Top plateau y = 3.5 m (x <= 8), 60° cliff drop across x = 8..10, bottom plateau y = 0.0 m (x >= 10).
            var map = MakeOpenMap(14, 8, ColumnProfile(14, 8, cx => cx <= 4 ? 350 : 0));
            var c = Consts;

            // Case 1: Walk straight off the edge while continuing east.
            var s = GroundedAt(map, 7.2f, 8.0f);
            Assert.Equal(3.5f, s.Y, 3);
            int airTicks = 0;
            bool detached = false;
            float maxFallSpeed = 0f;
            for (int t = 0; t < 60; t++)
            {
                PlayerMovement.Step(ref s, Input(1f, 0f), map, 1f, c);
                if (!s.Grounded)
                {
                    detached = true;
                    airTicks++;
                    maxFallSpeed = MathF.Min(maxFallSpeed, s.VelY);
                }
                else if (detached)
                {
                    break;
                }
            }
            Assert.True(detached && airTicks >= 12, $"expected gravity freefall off 3.5 m cliff, detached={detached}, airTicks={airTicks}");
            Assert.True(maxFallSpeed < -5f, $"expected downward velocity under gravity, min VelY={maxFallSpeed:0.00}");
            Assert.True(s.Grounded);
            Assert.Equal(0f, s.Y, 3);
            Assert.Equal(0f, s.VelY);

            // Case 2: Step just past the rim then release movement input — must slide off the cliff face and land at 0.0 m.
            var dropStill = GroundedAt(map, 7.95f, 8.0f);
            bool detachedStill = false;
            int airStill = 0;
            for (int t = 0; t < 80; t++)
            {
                var inp = !detachedStill ? Input(1f, 0f) : Input(0f, 0f);
                PlayerMovement.Step(ref dropStill, inp, map, 1f, c);
                if (!dropStill.Grounded) { detachedStill = true; airStill++; }
                else if (detachedStill) break;
            }
            Assert.True(detachedStill && airStill >= 10, $"expected freefall/slide after stepping off rim, airTicks={airStill}");
            Assert.True(dropStill.Grounded);
            Assert.Equal(0f, dropStill.Y, 3);
            Assert.True(dropStill.X >= 9.95f, $"expected landing at cliff bottom, x={dropStill.X:0.00}");
            // Case 3: Stepping off a 45° (200 cm/tile > 0.70) rim also detaches and slides cleanly to y = 0.0 m.
            var map45 = MakeOpenMap(14, 8, ColumnProfile(14, 8, cx => cx <= 4 ? 200 : 0));
            var drop45 = GroundedAt(map45, 7.95f, 8.0f);
            bool detached45 = false;
            int air45 = 0;
            for (int t = 0; t < 80; t++)
            {
                var inp = !detached45 ? Input(1f, 0f) : Input(0f, 0f);
                PlayerMovement.Step(ref drop45, inp, map45, 1f, c);
                if (!drop45.Grounded) { detached45 = true; air45++; }
                else if (detached45) break;
            }
            Assert.True(detached45 && air45 >= 6, $"expected detach/slide off 45° rim, airTicks={air45}");
            Assert.True(drop45.Grounded);
            Assert.Equal(0f, drop45.Y, 3);
            Assert.True(drop45.X >= 9.95f, $"expected landing at 45° bottom, x={drop45.X:0.00}");
        }

        [Fact]
        public void AirborneJump_CanLandOnReachableHighLedge_WithAirStepUp()
        {
            // Steep 47.7° ledge (2.20 m rise over 2 m -> slope 1.10 > 0.70, unwalkable on foot from y = 0).
            var map = MakeOpenMap(14, 8, ColumnProfile(14, 8, cx => cx <= 4 ? 0 : 220));
            var c = Consts;

            // Grounded walking cannot climb it.
            var walk = GroundedAt(map, 7.0f, 8.0f);
            for (int t = 0; t < 45; t++)
                PlayerMovement.Step(ref walk, Input(1f, 0f), map, 1f, c);
            Assert.True(walk.X <= 8.0f - c.Radius + 0.02f);
            Assert.Equal(0f, walk.Y, 3);

            // Airborne double-jump (Bunny Hop, airJumps = 1) clears 2.20 m and lands cleanly on the top plateau!
            var jump = GroundedAt(map, 7.4f, 8.0f);
            for (int t = 0; t < 70; t++)
            {
                var btns = (t == 0 || t == 9) ? InputButtons.Jump : InputButtons.None;
                PlayerMovement.Step(ref jump, Input(1f, 0f, btns), map, 1f, c, airJumps: 1);
                if (jump.Grounded && jump.X >= 10.0f) break;
            }
            Assert.True(jump.Grounded);
            Assert.True(jump.X >= 10.0f, $"expected Bunny Hop to clear 2.20 m ledge, stopped at ({jump.X:0.00}, {jump.Y:0.00})");
            Assert.Equal(2.20f, jump.Y, 3);
        }

        // -----------------------------------------------------------------------------------------
        // 5. Jump apex unchanged on slopes
        // -----------------------------------------------------------------------------------------

        [Theory]
        [InlineData(0)]   // flat
        [InlineData(115)] // ~30°
        [InlineData(140)] // ~35° exact (MaxWalkableSlope, tan 0.70)
        public void JumpApex_IsUnchangedOnSlopes(int stepCmPerTile)
        {
            var map = MakeOpenMap(12, 8, stepCmPerTile == 0 ? null : UniformSlopeX(12, 8, stepCmPerTile, baseCm: 100));
            var c = Consts;
            var s = GroundedAt(map, TileCentre(5), TileCentre(4));
            float baseY = s.Y;

            PlayerMovement.Step(ref s, Input(0f, 0f, InputButtons.Jump), map, 1f, c);
            Assert.False(s.Grounded);
            float apex = s.Y;
            for (int t = 1; t < 120 && !s.Grounded; t++)
            {
                PlayerMovement.Step(ref s, Input(0f, 0f), map, 1f, c);
                apex = MathF.Max(apex, s.Y);
            }
            Assert.True(s.Grounded);
            Assert.Equal(baseY, s.Y, 4);
            Assert.InRange(apex - baseY, 1.18f, 1.201f);
        }

        // -----------------------------------------------------------------------------------------
        // 6. Sloped belt riding unchanged + Belt Ramp crossing a steep cliff
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void BeltRidingOnSlopedBelt_AndWalkingUpBeltRampOverCliff_WorkCleanly()
        {
            var c = Consts;

            // 1. Ground belt on 14° (50 cm/tile) uphill slope carries smoothly with no blocking.
            var slopeMap = MakeOpenMap(14, 8, UniformSlopeX(14, 8, 50, baseCm: 100));
            var slopeField = new ConstructField(slopeMap);
            for (int x = 2; x <= 7; x++) slopeField.Add(Belt, x, 4, 0, Belt.Hp, 0);
            Assert.True(PlayerMovement.BeltSurfaceAt(slopeMap, slopeField, TileCentre(2), TileCentre(4), out float startY));
            var rider = new PlayerMoveState { X = TileCentre(2), Y = startY, Z = TileCentre(4), Grounded = true };
            for (int t = 0; t < 150 && rider.X < TileCentre(6); t++)
            {
                PlayerMovement.Step(ref rider, Input(0f, 0f), slopeMap, 1f, c, slopeField);
                Assert.True(rider.Grounded);
                Assert.True(PlayerMovement.BeltSurfaceAt(slopeMap, slopeField, rider.X, rider.Z, out float deckY));
                Assert.Equal(deckY, rider.Y, 4);
            }
            Assert.True(rider.X >= TileCentre(6), $"belt rider stopped early at x={rider.X:0.00}");

            // 2. Belt Ramp bridging a 2.20 m steep terrace (cx <= 4: 0, cx == 5: 220, cx >= 6: 440 — 47.7° cliff!).
            //    Ground walking off-belt is blocked, but walking up the Belt Ramp carries the player smoothly onto the upper terrace!
            var cliffMap = MakeOpenMap(12, 8, ColumnProfile(12, 8, cx => cx <= 4 ? 0 : cx == 5 ? 220 : 440));
            var cliffField = new ConstructField(cliffMap);
            cliffField.Add(Belt, 2, 4, 0, Belt.Hp, 0);
            cliffField.Add(Ramp, 3, 4, 0, Ramp.Hp, 0); // tiles 3..4 climbing 0->1 (exit deck 3.66 m matches tile 5 deck 3.66 m)
            cliffField.Add(Belt, 5, 4, 0, Belt.Hp, 0);
            var belts = new BeltNetwork(Db, cliffMap, cliffField);
            belts.Compile();

            Assert.True(PlayerMovement.BeltSurfaceAt(cliffMap, cliffField, TileCentre(2), TileCentre(4), out float rStartY));
            var rampWalker = new PlayerMoveState { X = TileCentre(2), Y = rStartY, Z = TileCentre(4), Grounded = true };
            for (int t = 0; t < 60 && rampWalker.X < TileCentre(5); t++)
            {
                PlayerMovement.Step(ref rampWalker, Input(1f, 0f), cliffMap, 1f, c, cliffField);
                Assert.True(rampWalker.Grounded, $"detached on belt ramp over cliff at x={rampWalker.X:0.00}");
            }
            Assert.True(rampWalker.X >= TileCentre(5), $"blocked on belt ramp over cliff at x={rampWalker.X:0.00}");
        }

        // -----------------------------------------------------------------------------------------
        // 7. Height-aware construct collision (ConstructField.Push against ConstructBaseY + Def.Height)
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void ConstructPush_ComparesFeetYAgainstConstructBaseYPlusHeight_OnHillAndSlope()
        {
            // Hill plateau at 3.00 m (cx >= 5), low ground at 0.00 m (cx <= 4).
            var map = MakeOpenMap(14, 10, ColumnProfile(14, 10, cx => cx <= 4 ? 0 : 300));
            var field = new ConstructField(map);
            var wall = field.Add(WallWood, 6, 4, 1, WallWood.Hp, 0); // wall running N-S at x = 13.0, baseY = 3.0 m, top = 5.4 m
            float baseY = ConstructHeight.ConstructBaseY(map, wall);
            Assert.Equal(3.0f, baseY, 4);
            float wallTop = baseY + WallWood.Height; // 5.4 m
            float r = Consts.Radius;

            // 1. Player at hill elevation (feetY = 3.0 m): blocked!
            float x1 = TileCentre(6) - 0.1f, z1 = TileCentre(4);
            Assert.True(field.Push(ref x1, ref z1, baseY, r, carrier: true));
            Assert.True(x1 <= TileCentre(6) - WallWood.Radius - r + 0.01f);

            // 2. Player just below wall top (feetY = 5.3 m): still blocked!
            float x2 = TileCentre(6) - 0.1f, z2 = TileCentre(4);
            Assert.True(field.Push(ref x2, ref z2, wallTop - 0.1f, r, carrier: true));

            // 3. Player at or above wall top (feetY = 5.4 m, 5.6 m): NOT ghost-blocked!
            float x3 = TileCentre(6) - 0.1f, z3 = TileCentre(4);
            Assert.False(field.Push(ref x3, ref z3, wallTop, r, carrier: true));
            Assert.Equal(TileCentre(6) - 0.1f, x3);

            float x4 = TileCentre(6) - 0.1f, z4 = TileCentre(4);
            Assert.False(field.Push(ref x4, ref z4, wallTop + 0.5f, r, carrier: true));
            Assert.Equal(TileCentre(6) - 0.1f, x4);

            // 4. Low-ground player (feetY = 0.0 m) approaching a wall on a hill: blocked!
            float x5 = TileCentre(6) - 0.1f, z5 = TileCentre(4);
            Assert.True(field.Push(ref x5, ref z5, 0f, r, carrier: true));

            // 5. Full PlayerMovement.Step integration at hill elevation: blocked by wall on hill.
            var walker = GroundedAt(map, TileCentre(5), TileCentre(4));
            Assert.Equal(3.0f, walker.Y, 3);
            for (int t = 0; t < 45; t++)
                PlayerMovement.Step(ref walker, Input(1f, 0f), map, 1f, Consts, field);
            Assert.InRange(walker.X, TileCentre(6) - WallWood.Radius - r - 0.02f, TileCentre(6) - WallWood.Radius - r + 0.02f);

            // 6. Multi-tile construct (2x2 Depot, height 2.0 m) on a 14° slope (50 cm/tile):
            //    Roof height must be uniform ConstructBaseY + Def.Height, NOT local HeightAt(nearX, nearZ) + Def.Height!
            var slopedMap = MakeOpenMap(14, 10, UniformSlopeX(14, 10, 50, baseCm: 100));
            var slopedField = new ConstructField(slopedMap);
            var depot = slopedField.Add(Depot, 4, 4, 0, Depot.Hp, 0); // occupies x=4..5, z=4..5; corners cx=4..6 -> mean 350 cm = 3.50 m
            float depotBase = ConstructHeight.ConstructBaseY(slopedMap, depot);
            float depotTop = depotBase + Depot.Height;
            // On the downhill west edge of the depot, local HeightAt is 0.50 m LOWER than depotBase!
            // feetY = depotTop - 0.15 m is ABOVE local HeightAt + Height, yet BELOW ConstructBaseY + Height -> MUST block!
            float westX = 4 * SimConstants.TileSize + 0.2f;
            float midZ = 5 * SimConstants.TileSize;
            Assert.True(slopedMap.HeightAt(westX, midZ) + Depot.Height < depotTop - 0.15f);
            float dx = westX, dz = midZ;
            Assert.True(slopedField.Push(ref dx, ref dz, depotTop - 0.15f, r, carrier: true));
            // At or above ConstructBaseY + Height on the uphill east edge (where local HeightAt > depotBase): MUST NOT ghost-block!
            float eastX = 6 * SimConstants.TileSize - 0.2f;
            Assert.True(slopedMap.HeightAt(eastX, midZ) + Depot.Height > depotTop + 0.05f);
            float ex = eastX, ez = midZ;
            Assert.False(slopedField.Push(ref ex, ref ez, depotTop + 0.05f, r, carrier: true));
            Assert.Equal(eastX, ex);
        }

        // -----------------------------------------------------------------------------------------
        // 8. Height-aware cover (ConstructField.Between) on sloped terrain & in SimWorld combat
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void ConstructBetween_IsHeightAwareOnReliefMaps_AndMatchesFlatMaps()
        {
            // Terrain with a deep dip at tx = 5 (0.0 m) between two 4.5 m hills (cx <= 4 and cx >= 7 at 450 cm).
            var dipMap = MakeOpenMap(14, 10, ColumnProfile(14, 10, cx => cx <= 4 || cx >= 7 ? 450 : 0));
            var dipField = new ConstructField(dipMap);
            var lowWall = dipField.Add(WallWood, 5, 4, 1, WallWood.Hp, 0); // baseY = 0.0 m, top = 2.4 m
            Assert.Equal(0f, ConstructHeight.ConstructBaseY(dipMap, lowWall), 4);

            // Attackers/targets on the 4.5 m hills (strike height 5.5 m) shoot cleanly OVER the 2.4 m wall in the dip!
            Assert.Null(dipField.Between(TileCentre(3), TileCentre(4), TileCentre(7), TileCentre(4)));

            // Explicit 3D check at the wall's elevation (y = 1.0 m) DOES hit the wall.
            Assert.Same(lowWall, dipField.Between(TileCentre(3), 1.0f, TileCentre(4), TileCentre(7), 1.0f, TileCentre(4)));
            // Explicit 3D check above the wall top (y = 2.6 m) clears the wall.
            Assert.Null(dipField.Between(TileCentre(3), 2.6f, TileCentre(4), TileCentre(7), 2.6f, TileCentre(4)));

            // Wall on a 3.0 m hill plateau: strike between two points on the same hill IS blocked by the wall.
            var hillMap = MakeOpenMap(14, 10, ColumnProfile(14, 10, cx => cx <= 2 ? 0 : 300));
            var hillField = new ConstructField(hillMap);
            var hillWall = hillField.Add(WallWood, 6, 4, 1, WallWood.Hp, 0); // baseY = 3.0 m, top = 5.4 m
            Assert.Same(hillWall, hillField.Between(TileCentre(5), TileCentre(4), TileCentre(7), TileCentre(4)));
            // Strike line below the hill wall's base (y = 1.0 m) does NOT intersect [3.0, 5.4].
            Assert.Null(hillField.Between(TileCentre(5), 1.0f, TileCentre(4), TileCentre(7), 1.0f, TileCentre(4)));
            // Strike line above the hill wall's top (y = 6.0 m) does NOT intersect [3.0, 5.4].
            Assert.Null(hillField.Between(TileCentre(5), 6.0f, TileCentre(4), TileCentre(7), 6.0f, TileCentre(4)));
            // Slanted strike line from 2.5 m -> 4.5 m crosses the wall at midpoint y = 3.5 m ∈ [3.0, 5.4] -> blocked!
            Assert.Same(hillWall, hillField.Between(TileCentre(5), 2.5f, TileCentre(4), TileCentre(7), 4.5f, TileCentre(4)));

            // Flat map parity: Between(x0, z0, x1, z1) behaves identically to 2D.
            var flatMap = MakeOpenMap(14, 10);
            var flatField = new ConstructField(flatMap);
            var flatWall = flatField.Add(WallWood, 6, 4, 1, WallWood.Hp, 0);
            Assert.Same(flatWall, flatField.Between(TileCentre(5), TileCentre(4), TileCentre(7), TileCentre(4)));
            Assert.Null(flatField.Between(TileCentre(5), TileCentre(6), TileCentre(7), TileCentre(6)));
        }

        [Fact]
        public void SimWorldMeleeCover_UsesWallElevationOnHills()
        {
            // SmallIsland creates a fresh WorldMap per SimWorld so SetCornerHeightsCm does not mutate shared maps.
            var world = new SimWorld(Db, new SimSettings { Seed = 7, MapId = WorldGenerator.SmallIsland, Raids = false });
            var host = world.AddPlayer("host")!;
            world.SetPlaytest(host, PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 1);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);

            // Find an open 3x1 grass strip away from fixtures/streets.
            var map = world.Map;
            int bx = -1, bz = -1;
            for (int z = 6; z < map.Rows - 6 && bx < 0; z++)
                for (int x = 6; x < map.Cols - 6 && bx < 0; x++)
                    if (CheckTile(map, world.Constructs, x - 1, z) == OpResult.Ok
                        && CheckTile(map, world.Constructs, x, z) == OpResult.Ok
                        && CheckTile(map, world.Constructs, x + 1, z) == OpResult.Ok)
                    { bx = x; bz = z; }
            Assert.True(bx > 0, "no open 3-tile strip found");

            // Put the whole strip on a 4.0 m hill plateau and place a wall at (bx, bz) facing N-S (rot 1).
            var corners = new short[map.CornerCols * map.CornerRows];
            Array.Fill(corners, (short)400);
            map.SetCornerHeightsCm(corners);

            var wall = world.Constructs.Add(WallWood, bx, bz, 1, WallWood.Hp, 0);
            Assert.Equal(4.0f, ConstructHeight.ConstructBaseY(map, wall), 4);

            // Stand player right behind the wall on the 4.0 m hill, and spawn a raider right in front of the wall.
            SimDriver.Teleport(host, TileCentre(bx) + 0.7f, TileCentre(bz));
            host.Move.Y = 4.0f;
            var raider = world.SpawnEnemy(Db.Enemy("barbarian"), TileCentre(bx) - 0.7f, TileCentre(bz))!;
            Assert.Same(wall, world.Constructs.Between(
                raider.X, map.HeightAt(raider.X, raider.Z) + ConstructField.CoverStrikeHeight, raider.Z,
                host.Move.X, host.Move.Y + ConstructField.CoverStrikeHeight, host.Move.Z));

            // Raider's blow must hit the wall, not the player behind it.
            SimDriver.RunUntil(world, () => wall.Hp < WallWood.Hp, 3);
            Assert.True(wall.Hp < WallWood.Hp);
            Assert.Equal(host.MaxHp, host.Hp);
        }

        // -----------------------------------------------------------------------------------------
        // 9. Flat-map parity & bit-exact determinism
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void FlatMap_AndReliefMap_MovementIsBitDeterministic()
        {
            // Flat map parity: Relief == null fast path matches exact flat physics.
            var flat = MakeOpenMap(16, 16);
            Assert.Null(flat.Relief);
            var f1 = new PlayerMoveState { X = 10f, Z = 10f, Grounded = true };
            var f2 = new PlayerMoveState { X = 10f, Z = 10f, Grounded = true };
            var rng = new Random(123);
            for (int t = 0; t < 300; t++)
            {
                var inp = Input((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1), (InputButtons)rng.Next(0, 4));
                PlayerMovement.Step(ref f1, inp, flat, 1f, Consts);
                PlayerMovement.Step(ref f2, inp, flat, 1f, Consts);
                Assert.Equal(BitConverter.SingleToInt32Bits(f1.X), BitConverter.SingleToInt32Bits(f2.X));
                Assert.Equal(BitConverter.SingleToInt32Bits(f1.Y), BitConverter.SingleToInt32Bits(f2.Y));
                Assert.Equal(BitConverter.SingleToInt32Bits(f1.Z), BitConverter.SingleToInt32Bits(f2.Z));
                Assert.Equal(f1.Grounded, f2.Grounded);
            }

            // Relief map with 35° walkable slope + 45° steep slope + 60° cliff drop: two independent runs produce bit-identical state.
            var relief = MakeOpenMap(16, 16, ColumnProfile(16, 16, cx => cx <= 4 ? 0 : cx <= 6 ? (cx - 4) * 140 : cx == 7 ? 480 : cx == 8 ? 600 : 100));
            var r1 = GroundedAt(relief, 6f, 12f);
            var r2 = GroundedAt(relief, 6f, 12f);
            var rng2 = new Random(456);
            for (int t = 0; t < 400; t++)
            {
                var inp = Input((float)(rng2.NextDouble() * 2 - 1), (float)(rng2.NextDouble() * 2 - 1), (InputButtons)rng2.Next(0, 4));
                PlayerMovement.Step(ref r1, inp, relief, 1f, Consts);
                PlayerMovement.Step(ref r2, inp, relief, 1f, Consts);
                Assert.Equal(BitConverter.SingleToInt32Bits(r1.X), BitConverter.SingleToInt32Bits(r2.X));
                Assert.Equal(BitConverter.SingleToInt32Bits(r1.Y), BitConverter.SingleToInt32Bits(r2.Y));
                Assert.Equal(BitConverter.SingleToInt32Bits(r1.Z), BitConverter.SingleToInt32Bits(r2.Z));
                Assert.Equal(BitConverter.SingleToInt32Bits(r1.VelY), BitConverter.SingleToInt32Bits(r2.VelY));
                Assert.Equal(r1.Grounded, r2.Grounded);
            }
        }
    }
}
