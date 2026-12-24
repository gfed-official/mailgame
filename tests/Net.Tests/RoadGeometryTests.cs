using System;
using System.Collections.Generic;
using PerformativeMail.Client;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Unit tests for V-04 pure terrain/road/curb/walkway/step and slope-aware street furniture
    /// geometry in <see cref="RoadGeometry"/>.
    /// </summary>
    public class RoadGeometryTests
    {
        private static WorldMap MakeMap(int cols, int rows, TileType[] tiles, short[]? corners = null)
        {
            var map = new WorldMap
            {
                Id = $"road_geom_{cols}x{rows}",
                Name = "Road Geom Test",
                Cols = cols,
                Rows = rows,
                Tiles = tiles,
                TileDistrict = new byte[cols * rows],
                Bare = true,
            };
            if (corners != null) map.SetCornerHeightsCm(corners);
            return map;
        }

        [Fact]
        public void GroundSurfaceY_MatchesGroundChunkDiagonalSplit_AndFlatMapsStayZero()
        {
            // Flat map returns 0 everywhere and smooth normal (0, 1, 0).
            var flat = MakeMap(2, 2, new[] { TileType.Street, TileType.Street, TileType.Grass, TileType.Grass });
            Assert.Equal(0f, RoadGeometry.GroundSurfaceY(flat, 1.3f, 2.7f));
            Assert.Equal((0f, 1f, 0f), RoadGeometry.SmoothNormalAt(flat, 1.3f, 2.7f));

            // Saddle tile: h00=20cm, h10=0, h01=0, h11=20cm -> |h00-h11| == 0 <= |h10-h01| == 0 -> splits 00-11 (ridge = 0.20 m!).
            // Notice HeightAt(1,1) is 0.10 m while GroundSurfaceY(1,1) is 0.20 m, matching BuildGroundChunkMesh exactly.
            var saddle = MakeMap(1, 1, new[] { TileType.Street }, new short[] { 20, 0, 0, 20 });
            Assert.Equal(0.20f, RoadGeometry.GroundSurfaceY(saddle, 1f, 1f), 5);
            Assert.Equal(0.20f, RoadGeometry.GroundSurfaceY(saddle, 0f, 0f), 5);
            Assert.Equal(0.00f, RoadGeometry.GroundSurfaceY(saddle, 2f, 0f), 5);
            Assert.Equal(0.00f, RoadGeometry.GroundSurfaceY(saddle, 0f, 2f), 5);
            Assert.Equal(0.20f, RoadGeometry.GroundSurfaceY(saddle, 2f, 2f), 5);
            Assert.Equal(0.20f, RoadGeometry.SurfaceMaxY(saddle, 1f, 1f), 5);
            Assert.Equal(0.10f, RoadGeometry.SurfaceMinY(saddle, 1f, 1f), 5);

            // Planar ramp: +20 cm per tile along X -> GroundSurfaceY == HeightAt everywhere, normal matches slope.
            var ramp = MakeMap(2, 1, new[] { TileType.Street, TileType.Street }, new short[] { 0, 20, 40, 0, 20, 40 });
            Assert.Equal(0.15f, RoadGeometry.GroundSurfaceY(ramp, 1.5f, 1.0f), 5);
            var n = RoadGeometry.SmoothNormalAt(ramp, 1.5f, 1.0f);
            float invLen = 1f / MathF.Sqrt(0.1f * 0.1f + 1f);
            Assert.Equal(-0.1f * invLen, n.X, 4);
            Assert.Equal(invLen, n.Y, 4);
            Assert.Equal(0f, n.Z, 4);
        }

        [Fact]
        public void CollectCurbs_BordersNonStreetLand_SkipsCrossStreetsAndWater_AndCarvesWalkwayBreaks()
        {
            // 6x6 map:
            // Row 2-3: east-west street across cols 0..5
            // Col 2-3, row 0..1: north cross-street joining the main street
            // Row 4, col 4..5: water (no curb along water)
            // Rest: grass/lot (curb eligible)
            const int cols = 6, rows = 6;
            var tiles = new TileType[cols * rows];
            for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Grass;
            for (int x = 0; x < cols; x++)
            {
                tiles[2 * cols + x] = TileType.Street;
                tiles[3 * cols + x] = TileType.Street;
            }
            for (int z = 0; z < 2; z++)
            {
                tiles[z * cols + 2] = TileType.Street;
                tiles[z * cols + 3] = TileType.Street;
            }
            tiles[4 * cols + 4] = TileType.Water;
            tiles[4 * cols + 5] = TileType.Water;

            var map = MakeMap(cols, rows, tiles);

            // Add a synthetic walkway meeting the south edge of row 3 (gridZ = 4, outSign = +1) at x = 3.0 m.
            var walkways = new List<RoadGeometry.WalkwaySpan>
            {
                new RoadGeometry.WalkwaySpan(3f, 10f, 3f, 8f, 0f, -1f, 2f, true, true, 4, 1, 3f),
            };

            var curbs = RoadGeometry.CollectCurbs(map, walkways);
            Assert.NotEmpty(curbs);

            // 1. No horizontal curb spans across the north cross-street opening [4.0, 8.0] on gridZ = 2, outSign = -1.
            foreach (var c in curbs)
            {
                if (c.Horizontal && c.GridLine == 2 && c.OutSign == -1)
                    Assert.True(c.End <= 4f + 1e-3f || c.Start >= 8f - 1e-3f,
                        $"Curb [{c.Start}, {c.End}] crossed north cross-street [4, 8].");
            }

            // 2. No horizontal curb spans over the south water tiles [8.0, 12.0] on gridZ = 4, outSign = +1.
            foreach (var c in curbs)
            {
                if (c.Horizontal && c.GridLine == 4 && c.OutSign == 1)
                    Assert.True(c.End <= 8f + 1e-3f, $"Curb [{c.Start}, {c.End}] bordered water.");
            }

            // 3. Walkway curb break at x = 3.0 m splits the south curb on gridZ = 4 into two tapered pieces leaving a gap > 1.5 m.
            var southCurbs = curbs.FindAll(c => c.Horizontal && c.GridLine == 4 && c.OutSign == 1);
            Assert.Equal(2, southCurbs.Count);
            Assert.True(southCurbs[0].TaperEnd);
            Assert.True(southCurbs[1].TaperStart);
            Assert.True(southCurbs[1].Start - southCurbs[0].End >= 1.5f);
            Assert.True(southCurbs[0].End < 3f && southCurbs[1].Start > 3f);
        }

        [Fact]
        public void SampleCurbProfile_RetainingSkirtAlwaysExtendsBelowMinMinus18Cm()
        {
            // Street on row 1 at +0.60 m, adjacent lot on row 0 dropping sharply down to 0.00 m (terrace drop).
            const int cols = 4, rows = 3;
            var tiles = new TileType[cols * rows];
            for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Lot;
            for (int x = 0; x < cols; x++) tiles[1 * cols + x] = TileType.Street;

            int cc = cols + 1;
            var corners = new short[cc * (rows + 1)];
            for (int cx = 0; cx < cc; cx++)
            {
                corners[0 * cc + cx] = 0;    // z = 0 m
                corners[1 * cc + cx] = 60;   // z = 2 m (street north edge)
                corners[2 * cc + cx] = 60;   // z = 4 m (street south edge)
                corners[3 * cc + cx] = 120;  // z = 6 m (uphill terrace south of street)
            }
            var map = MakeMap(cols, rows, tiles, corners);

            // Downhill terrace north edge (gridZ = 1, z = 2 m, outSign = -1).
            RoadGeometry.SampleCurbProfile(map, true, 2f, -1, 4f, 1f,
                out float topDown, out float inBotDown, out float outBotDown, out float hStreetDown, out float hAdjDown);
            Assert.True(topDown > hStreetDown + RoadGeometry.RoadLift + 0.08f);
            Assert.True(outBotDown <= MathF.Min(hStreetDown, hAdjDown) - 0.18f,
                $"Downhill retaining skirt {outBotDown} must extend below min({hStreetDown},{hAdjDown}) - 0.18");
            Assert.True(inBotDown < hStreetDown);

            // Uphill cut south edge (gridZ = 2, z = 4 m, outSign = +1).
            RoadGeometry.SampleCurbProfile(map, true, 4f, 1, 4f, 1f,
                out float topUp, out _, out float outBotUp, out float hStreetUp, out float hAdjUp);
            Assert.True(topUp > hStreetUp + RoadGeometry.RoadLift);
            Assert.True(outBotUp <= MathF.Min(hStreetUp, hAdjUp) - 0.18f,
                $"Uphill retaining skirt {outBotUp} must extend below min({hStreetUp},{hAdjUp}) - 0.18");
        }

        [Fact]
        public void PlanWalkwaySections_GentleUsesFlagstoneStrip_SteepGeneratesGroundedStoneSteps()
        {
            // 4x4 lot climbing steeply along +Z (0 cm at z=0 -> 120 cm at z=6 m => 20% grade > 10% threshold).
            const int cols = 4, rows = 4;
            var tiles = new TileType[cols * rows];
            for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Lot;
            int cc = cols + 1;
            var steepCorners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    steepCorners[cz * cc + cx] = (short)(cz * 40); // 40 cm / 2 m = 20% grade

            var steepMap = MakeMap(cols, rows, tiles, steepCorners);
            var walk = new RoadGeometry.WalkwaySpan(4f, 1f, 4f, 5f, 0f, 1f, 4f, false, false, 0, 0, 0f);
            var steepSections = RoadGeometry.PlanWalkwaySections(steepMap, walk);

            Assert.Contains(steepSections, s => s.IsStairs && s.Steps.Length >= 2);
            foreach (var sec in steepSections)
            {
                if (!sec.IsStairs) continue;
                for (int i = 0; i < sec.Steps.Length; i++)
                {
                    var st = sec.Steps[i];
                    float tm = 0.5f * (st.T0 + st.T1);
                    float gMid = RoadGeometry.GroundSurfaceY(steepMap, walk.X0, walk.Z0 + tm);
                    Assert.True(st.TreadY >= gMid + 0.03f, $"Step {i} tread {st.TreadY} clipped terrain {gMid}");
                    Assert.True(st.RiserBottomY <= RoadGeometry.SurfaceMinY(steepMap, walk.X0, walk.Z0 + st.T0) - 0.18f,
                        $"Step {i} riser bottom {st.RiserBottomY} did not sink into terrain.");
                    if (i > 0) Assert.True(st.TreadY > sec.Steps[i - 1].TreadY);
                }
            }

            // Gentle 5% slope stays a continuous conforming flagstone strip (no stairs).
            var gentleCorners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    gentleCorners[cz * cc + cx] = (short)(cz * 10); // 10 cm / 2 m = 5% grade
            var gentleMap = MakeMap(cols, rows, tiles, gentleCorners);
            var gentleSections = RoadGeometry.PlanWalkwaySections(gentleMap, walk);
            Assert.Single(gentleSections);
            Assert.False(gentleSections[0].IsStairs);
        }

        [Fact]
        public void PlanFence_SamplesEveryPicketAndPitchesRailsCleanlyAlongSlope()
        {
            // 5x2 tiles sloping +30 cm per tile along X (15% grade), fence spanning 8 m (0.5 m -> 8.5 m).
            const int cols = 5, rows = 2;
            var tiles = new TileType[cols * rows];
            int cc = cols + 1;
            var corners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    corners[cz * cc + cx] = (short)(cx * 30);
            var map = MakeMap(cols, rows, tiles, corners);

            RoadGeometry.PlanFence(map, 0.5f, 1.5f, 8.5f, 1.5f, out float len, out var samples, out var bays);
            Assert.Equal(8.0f, len, 4);
            Assert.True(samples.Length >= 20);
            Assert.True(bays.Length >= 3); // 8 m fence split into intermediate post bays

            // Every picket/post must sit grounded below local terrain and reach above local terrain.
            foreach (var s in samples)
            {
                float g = map.HeightAt(0.5f + s.AlongX, 1.5f);
                Assert.Equal(g, s.GroundY, 4);
                Assert.True(s.BottomY <= g - RoadGeometry.FencePostSink + 1e-4f);
                Assert.True(s.TopY >= g + (s.IsPost ? 0.98f : 0.81f));
            }

            // Every rail bay must pitch at atan(0.15) and align with its endpoint post heights.
            float expectedPitch = MathF.Atan2(0.15f, 1f);
            foreach (var bay in bays)
            {
                Assert.InRange(bay.PitchRad, expectedPitch - 0.02f, expectedPitch + 0.02f);
                Assert.True(bay.Y1 > bay.Y0);
            }
        }

        [Fact]
        public void BenchLampSignAndHedge_GroundCleanlyOnSlopesWithoutFloating()
        {
            // 4x4 tiles sloping +30 cm/tile along X and +20 cm/tile along Z.
            const int cols = 4, rows = 4;
            var tiles = new TileType[cols * rows];
            int cc = cols + 1;
            var corners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    corners[cz * cc + cx] = (short)(cx * 30 + cz * 20);
            var sloped = MakeMap(cols, rows, tiles, corners);
            var flat = MakeMap(cols, rows, tiles);

            // Bench on slope: samples both endpoints, needs plinth, skirt extends strictly below min(h0, h1) - 0.15 m.
            var bp = RoadGeometry.ComputeBenchPlacement(sloped, 2.25f, 3.0f, 3.75f, 3.0f, 0f);
            Assert.True(bp.NeedsPlinth);
            Assert.True(bp.H1 > bp.H0);
            Assert.True(bp.BaseY >= bp.MaxH);
            Assert.True(bp.PlinthBottomY <= MathF.Min(bp.H0, bp.H1) - 0.15f);
            Assert.True(bp.PlinthBottomY <= bp.MinH - 0.15f);
            // Bench on flat map: clean ground seating without unnecessary plinth.
            var bpFlat = RoadGeometry.ComputeBenchPlacement(flat, 2.25f, 3.0f, 3.75f, 3.0f, 0f);
            Assert.False(bpFlat.NeedsPlinth);
            Assert.Equal(0f, bpFlat.BaseY);

            // Lamp on slope: vertical post, plinth extends below minY - 0.15 m across 0.25 m base footprint.
            var lp = RoadGeometry.ComputeLampPlacement(sloped, 4.0f, 4.0f);
            Assert.True(lp.BaseY >= lp.MaxY);
            Assert.True(lp.PlinthBottomY <= lp.MinY - 0.15f);
            Assert.True(lp.PlinthTopY > lp.BaseY);

            // Street sign on slope: groundY matches HeightAt, post extends <= minY - 0.20 m.
            RoadGeometry.ComputeStreetSignHeights(sloped, 4.0f, 4.0f, null, out float signY, out float signBot);
            Assert.Equal(sloped.HeightAt(4f, 4f), signY, 5);
            Assert.True(signBot <= signY - 0.20f);

            // Hedge block on slope: pitches positively uphill and sinks below lowest point.
            RoadGeometry.ComputeHedgeBlock(4.0f, 0.20f, 0.50f, 0.80f, 0.40f, 1.0f,
                out float pitch, out float centerY, out float scaleY, out float scaleX);
            Assert.Equal(MathF.Atan2(0.60f, 4.0f), pitch, 5);
            Assert.True(scaleX > 1.0f);
            float hedgeBottom = centerY - 0.5f * 1.25f * scaleY;
            Assert.True(hedgeBottom <= 0.40f - RoadGeometry.HedgeBaseSink + 1e-4f);
        }

        [Fact]
        public void RealGeneratedIslandsAndFlatMaps_ProduceValidCurbsWalkwaysAndFurniture()
        {
            var maps = new[]
            {
                WorldGenerator.Resolve(Shared.Content, "test_street", 1),
                WorldGenerator.Generate(Shared.Content, 1),
                WorldGenerator.Generate(Shared.Content, 7),
                LargeIslandGenerator.Generate(Shared.Content, 1),
            };

            foreach (var map in maps)
            {
                var walkways = RoadGeometry.CollectWalkways(map);
                var curbs = RoadGeometry.CollectCurbs(map, walkways);

                Assert.NotEmpty(walkways);
                Assert.NotEmpty(curbs);

                foreach (var c in curbs)
                {
                    Assert.True(c.End > c.Start);
                    float edgeCoord = c.GridLine * RoadGeometry.Tile;
                    float mid = 0.5f * (c.Start + c.End);
                    RoadGeometry.SampleCurbProfile(map, c.Horizontal, edgeCoord, c.OutSign, mid, 1f,
                        out float topY, out float inBot, out float outBot, out float hSt, out float hAdj);
                    Assert.True(float.IsFinite(topY) && float.IsFinite(outBot));
                    Assert.True(topY > hSt + RoadGeometry.RoadLift);
                    Assert.True(outBot <= MathF.Min(hSt, hAdj) - 0.18f + 1e-4f);
                    Assert.True(inBot < hSt);
                }

                foreach (var w in walkways)
                {
                    var sections = RoadGeometry.PlanWalkwaySections(map, w);
                    Assert.NotEmpty(sections);
                }

                foreach (var prop in map.Props)
                {
                    if (prop.Kind == PropKind.Fence)
                    {
                        RoadGeometry.PlanFence(map, prop.X, prop.Z, prop.X2, prop.Z2, out float flen, out var ps, out var bs);
                        if (flen >= 0.1f)
                        {
                            Assert.True(ps.Length >= 3);
                            Assert.NotEmpty(bs);
                        }
                    }
                    else if (prop.Kind == PropKind.Bench)
                    {
                        var bp = RoadGeometry.ComputeBenchPlacement(map, prop.X, prop.Z, prop.X2, prop.Z2, prop.Yaw);
                        if (bp.NeedsPlinth)
                            Assert.True(bp.PlinthBottomY <= MathF.Min(bp.H0, bp.H1) - 0.15f + 1e-4f);
                    }
                    else if (prop.Kind == PropKind.Lamp)
                    {
                        var lp = RoadGeometry.ComputeLampPlacement(map, prop.X, prop.Z);
                        Assert.True(lp.PlinthBottomY <= lp.MinY - 0.15f + 1e-4f);
                    }
                }
            }
        }
    }
}
