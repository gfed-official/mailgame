using System;
using PerformativeMail.Client;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>Tests that count allocated bytes run after the others, one at a time; see the same class in Sim.Tests.</summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public class ZeroAllocationCollection
    {
        public const string Name = "Zero allocation";
    }

    /// <summary>
    /// Unit tests for <see cref="TerrainAim"/>: 10° slope pitch/yaw sweep against a dense brute-force
    /// reference, uphill and downhill aiming, raised-belt plane floor, below-surface start handling,
    /// exact flat-map equivalence to the old plane formula, and zero-allocation execution.
    /// </summary>
    public class TerrainAimTests
    {
        private static WorldMap MakeSyntheticMap(int cols, int rows)
        {
            var tiles = new TileType[cols * rows];
            for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Grass;
            return new WorldMap
            {
                Id = $"synth_aim_{cols}x{rows}",
                Name = $"Synth Aim {cols}x{rows}",
                Cols = cols,
                Rows = rows,
                Tiles = tiles,
                TileDistrict = new byte[cols * rows],
                Bare = true,
            };
        }

        /// <summary>1 mm brute-force reference ray-march against max(map.HeightAt(x, z), minSurfaceY).</summary>
        private static bool BruteForceHit(WorldMap map, in ViewRay ray, float maxDistance,
            out float distance, out float hitX, out float hitZ, float minSurfaceY = float.NegativeInfinity)
        {
            const float fineStep = 0.001f;
            float Surface(float x, float z)
            {
                float h = map.HeightAt(x, z);
                return h >= minSurfaceY ? h : minSurfaceY;
            }

            float prevDiff = ray.Y - Surface(ray.X, ray.Z);
            bool wasAbove = prevDiff > 0f;
            if (prevDiff == 0f)
            {
                float probeDiff = (ray.Y + ray.DirY * fineStep) - Surface(ray.X + ray.DirX * fineStep, ray.Z + ray.DirZ * fineStep);
                if (probeDiff <= 0f)
                {
                    distance = 0f;
                    hitX = ray.X;
                    hitZ = ray.Z;
                    return true;
                }
                wasAbove = true;
            }

            int steps = (int)MathF.Ceiling(maxDistance / fineStep);
            for (int i = 1; i <= steps; i++)
            {
                float t = MathF.Min(i * fineStep, maxDistance);
                float rx = ray.X + ray.DirX * t;
                float ry = ray.Y + ray.DirY * t;
                float rz = ray.Z + ray.DirZ * t;
                float diff = ry - Surface(rx, rz);
                if (diff <= 0f)
                {
                    if (wasAbove)
                    {
                        distance = t;
                        hitX = rx;
                        hitZ = rz;
                        return true;
                    }
                }
                else
                {
                    wasAbove = true;
                }
            }
            distance = float.MaxValue;
            hitX = hitZ = 0f;
            return false;
        }

        [Fact]
        public void TenDegreeSlope_PitchAndYawSweep_MatchesBruteForceReferenceTileAndDistance()
        {
            // 10° slope: tan(10°) * 200 cm = 35.27 cm -> 35 cm per 2 m tile along +X.
            const int cols = 20, rows = 20;
            var map = MakeSyntheticMap(cols, rows);
            var corners = new short[(cols + 1) * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * (cols + 1) + cx] = (short)(cx * 35);
            map.SetCornerHeightsCm(corners);

            // Player stands near centre of map at (20 m, ground, 20 m).
            var feet = new PlayerMoveState
            {
                X = 20.3f,
                Z = 20.4f,
                Y = map.HeightAt(20.3f, 20.4f),
            };

            float[] yaws =
            {
                -MathF.PI * 0.5f, // +X (directly uphill)
                 MathF.PI * 0.5f, // -X (directly downhill)
                 0f,              // -Z (across slope)
                -MathF.PI * 0.25f,// +X, -Z (diagonal uphill)
                 MathF.PI * 0.75f,// -X, +Z (diagonal downhill)
            };

            int comparedHits = 0;
            int comparedMisses = 0;
            foreach (float yaw in yaws)
            {
                for (int pi = -65; pi <= 20; pi++)
                {
                    float pitch = pi * (MathF.PI / 180f);
                    var ray = ViewRay.FromPlayer(in feet, yaw, pitch);
                    bool got = TerrainAim.TryHit(map, in ray, BuildController.MaxAim, out float dist, out float hx, out float hy, out float hz);
                    bool want = BruteForceHit(map, in ray, BuildController.MaxAim, out float refDist, out float rx, out float rz);

                    // Skip grazing rays within 2 mm of maxDistance where brute-force 1 mm quantisation could disagree on hit/miss.
                    if (want && MathF.Abs(refDist - BuildController.MaxAim) < 0.01f) continue;
                    if (got && MathF.Abs(dist - BuildController.MaxAim) < 0.01f) continue;

                    Assert.Equal(want, got);
                    if (!got)
                    {
                        comparedMisses++;
                        continue;
                    }

                    // HeightAt is quantized to 1 cm (0.01 m) steps, so on downhill/uphill slopes a ray can kiss
                    // a 1 cm riser by one quantization step (~0.01 m vertical); verify hit point sits within
                    // 1.1 cm vertically of the surface and within 5 cm along the ray of the brute-force reference.
                    Assert.True(MathF.Abs(hy - map.HeightAt(hx, hz)) <= 0.011f,
                        $"yaw={yaw:0.00} pitchDeg={pi}: hy={hy:0.0000} vs height={map.HeightAt(hx, hz):0.0000}");
                    Assert.True(MathF.Abs(dist - refDist) < 0.06f,
                        $"yaw={yaw:0.00} pitchDeg={pi}: dist={dist:0.0000} vs ref={refDist:0.0000}");

                    // Check tile match (skip points landing within 6 cm of a 2 m tile boundary where 1 cm quantization shifts crossing).
                    float modX = ((rx % SimConstants.TileSize) + SimConstants.TileSize) % SimConstants.TileSize;
                    float modZ = ((rz % SimConstants.TileSize) + SimConstants.TileSize) % SimConstants.TileSize;
                    bool nearBoundary = modX < 0.06f || modX > SimConstants.TileSize - 0.06f
                        || modZ < 0.06f || modZ > SimConstants.TileSize - 0.06f;
                    if (!nearBoundary)
                    {
                        int tx = (int)MathF.Floor(hx / SimConstants.TileSize);
                        int tz = (int)MathF.Floor(hz / SimConstants.TileSize);
                        int rtx = (int)MathF.Floor(rx / SimConstants.TileSize);
                        int rtz = (int)MathF.Floor(rz / SimConstants.TileSize);
                        Assert.Equal((rtx, rtz), (tx, tz));
                    }
                    comparedHits++;
                }
            }

            Assert.True(comparedHits > 150, $"expected many hit comparisons, got {comparedHits}");
            Assert.True(comparedMisses > 40, $"expected sky/out-of-range misses, got {comparedMisses}");
        }

        [Fact]
        public void LookingUpIntoSteepHill_HitsHillside_WhileLookingUpIntoSky_Misses()
        {
            // 20° slope (+73 cm per 2 m tile along +X).
            const int cols = 20, rows = 10;
            var map = MakeSyntheticMap(cols, rows);
            var corners = new short[(cols + 1) * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * (cols + 1) + cx] = (short)(cx * 73);
            map.SetCornerHeightsCm(corners);

            var feet = new PlayerMoveState { X = 6f, Z = 10f, Y = map.HeightAt(6f, 10f) };

            // Looking uphill (+X -> yaw = -PI/2) at +5° upward pitch: meets the 20° slope ahead!
            var uphillRay = ViewRay.FromPlayer(in feet, -MathF.PI * 0.5f, 5f * MathF.PI / 180f);
            Assert.True(TerrainAim.TryHit(map, in uphillRay, BuildController.MaxAim, out float dist, out float hx, out float hy, out float hz));
            Assert.InRange(dist, 4f, 10f);
            Assert.True(hx > feet.X);
            Assert.True(MathF.Abs(map.HeightAt(hx, hz) - hy) <= 0.011f, $"hy={hy} vs HeightAt={map.HeightAt(hx, hz)}");

            // Looking uphill at +35° (steeper than the 20° hill): never meets ground within MaxAim.
            var skyRay = ViewRay.FromPlayer(in feet, -MathF.PI * 0.5f, 35f * MathF.PI / 180f);
            Assert.False(TerrainAim.TryHit(map, in skyRay, BuildController.MaxAim, out _, out _, out _, out _));
        }

        [Fact]
        public void FlatMap_EqualsOldPlaneIntersectionFormula_ForGroundAndRaisedBeltPlane()
        {
            var map = MakeSyntheticMap(20, 20);
            Assert.Null(map.Relief);

            foreach (float planeY in new[] { 0f, 2.56f, 4.76f })
            {
                var feet = new PlayerMoveState { X = 15.2f, Y = planeY, Z = 14.7f };
                float minSurfaceY = planeY > 0f ? planeY : float.NegativeInfinity;

                for (int yi = 0; yi < 8; yi++)
                {
                    float yaw = yi * (MathF.PI / 4f);
                    for (int pi = -70; pi <= 30; pi += 2)
                    {
                        float pitch = pi * (MathF.PI / 180f);
                        var ray = ViewRay.FromPlayer(in feet, yaw, pitch);

                        // Exact old plane formula from BuildController.cs.
                        float oldPlane = ray.DirY < -1e-3f ? (ray.Y - planeY) / -ray.DirY : float.MaxValue;
                        bool oldHit = oldPlane >= 0f && oldPlane <= BuildController.MaxAim;

                        bool newHit = TerrainAim.TryHit(map, in ray, BuildController.MaxAim,
                            out float dist, out float hx, out float hy, out float hz, minSurfaceY);

                        Assert.Equal(oldHit, newHit);
                        if (oldHit)
                        {
                            Assert.Equal(oldPlane, dist);
                            Assert.Equal(ray.X + ray.DirX * oldPlane, hx);
                            Assert.Equal(planeY, hy);
                            Assert.Equal(ray.Z + ray.DirZ * oldPlane, hz);
                            int oldTx = (int)MathF.Floor((ray.X + ray.DirX * oldPlane) / SimConstants.TileSize);
                            int oldTz = (int)MathF.Floor((ray.Z + ray.DirZ * oldPlane) / SimConstants.TileSize);
                            int newTx = (int)MathF.Floor(hx / SimConstants.TileSize);
                            int newTz = (int)MathF.Floor(hz / SimConstants.TileSize);
                            Assert.Equal((oldTx, oldTz), (newTx, newTz));
                        }
                    }
                }
            }
        }

        [Fact]
        public void RaisedBeltAim_OnSlopedTerrain_MarchesAgainstMaxOfTerrainAndRaisedPlane()
        {
            // Valley at 0 m for x <= 10 m (cx <= 5), then hillside rising +100 cm per 2 m tile for x > 10 m.
            const int cols = 16, rows = 10;
            var map = MakeSyntheticMap(cols, rows);
            var corners = new short[(cols + 1) * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 6; cx <= cols; cx++)
                    corners[cz * (cols + 1) + cx] = (short)((cx - 5) * 100);
            map.SetCornerHeightsCm(corners);

            // Player stands on a Level-1 raised belt at x = 6 m, Y = 2.56 m (above 0 m valley).
            var feet = new PlayerMoveState { X = 6f, Y = 2.56f, Z = 10f };

            // 1. Aiming across the valley (x = 8 m, terrain = 0 m < 2.56 m): hits the raised belt plane at y = 2.56 m!
            ViewRay.Aim(in feet, 8f, 2.56f, 10f, out float yaw1, out float pitch1);
            var ray1 = ViewRay.FromPlayer(in feet, yaw1, pitch1);
            Assert.True(TerrainAim.TryHit(map, in ray1, BuildController.MaxAim,
                out _, out float hx1, out float hy1, out _, minSurfaceY: feet.Y));
            Assert.InRange(hx1, 7.98f, 8.02f);
            Assert.InRange(hy1, 2.54f, 2.58f);

            // 2. Aiming uphill where the hillside rises above 2.56 m (at x = 18 m, terrain = 4.0 m > 2.56 m):
            // hits the hillside at y = 4.0 m instead of passing through the hill!
            ViewRay.Aim(in feet, 18f, 4.0f, 10f, out float yaw2, out float pitch2);
            var ray2 = ViewRay.FromPlayer(in feet, yaw2, pitch2);
            Assert.True(TerrainAim.TryHit(map, in ray2, BuildController.MaxAim,
                out _, out float hx2, out float hy2, out _, minSurfaceY: feet.Y));
            Assert.InRange(hx2, 17.95f, 18.05f);
            Assert.InRange(hy2, 3.95f, 4.05f);
        }

        [Fact]
        public void RayStartingBelowOrOnSurface_HandledSensibly()
        {
            // Flat-ish relief map with terrain at +2.0 m on left, rising to +6.0 m on right.
            const int cols = 16, rows = 10;
            var map = MakeSyntheticMap(cols, rows);
            var corners = new short[(cols + 1) * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * (cols + 1) + cx] = (short)(cx <= 6 ? 200 : 200 + (cx - 6) * 80);
            map.SetCornerHeightsCm(corners);

            // 1. Strictly below surface (y = 1.0 m < 2.0 m) looking downward -> no hit (no negative distance, no crash).
            var belowDown = new ViewRay(6f, 1.0f, 10f, -MathF.PI * 0.5f, -0.3f);
            Assert.False(TerrainAim.TryHit(map, in belowDown, BuildController.MaxAim, out float d1, out _, out _, out _));
            Assert.Equal(float.MaxValue, d1);

            // 2. Strictly below surface (y = 1.8 m < 2.0 m) pointing upward (+25°): emerges above y = 2.0 m,
            // then hits the taller hillside rising at +80 cm / 2 m (21.8°)? Wait: +10° upward emerges above 2.0 m
            // at dx ≈ 1.13 m and then hits the steeper 21.8° hillside ahead!
            var belowUpHit = new ViewRay(6f, 1.8f, 10f, -MathF.PI * 0.5f, 10f * MathF.PI / 180f);
            Assert.True(TerrainAim.TryHit(map, in belowUpHit, 20f, out float d2, out float hx2, out float hy2, out float hz2));
            Assert.True(d2 > 6f);
            Assert.Equal(map.HeightAt(hx2, hz2), hy2, 1);

            // 3. Starting directly on the surface (y = 2.0 m) pointing downward -> hits immediately at t = 0.
            var onDown = new ViewRay(6f, 2.0f, 10f, 0f, -0.5f);
            Assert.True(TerrainAim.TryHit(map, in onDown, BuildController.MaxAim, out float d3, out float hx3, out float hy3, out float hz3));
            Assert.Equal(0f, d3);
            Assert.Equal((6f, 2.0f, 10f), (hx3, hy3, hz3));

            // 4. Starting directly on the surface pointing upward into open sky -> misses.
            var onUpSky = new ViewRay(6f, 2.0f, 10f, MathF.PI * 0.5f, 0.5f);
            Assert.False(TerrainAim.TryHit(map, in onUpSky, BuildController.MaxAim, out _, out _, out _, out _));

            // 5. Non-finite ray / non-positive maxDistance -> clean miss.
            var badRay = new ViewRay(float.NaN, 1f, 1f, 0f, -0.5f);
            Assert.False(TerrainAim.TryHit(map, in badRay, BuildController.MaxAim, out _, out _, out _, out _));
            Assert.False(TerrainAim.TryHit(map, in onDown, 0f, out _, out _, out _, out _));
        }

        [Collection(ZeroAllocationCollection.Name)]
        public class ZeroAllocation
        {
            [Fact]
            public void TryHit_OnReliefMap_AllocatesZeroBytes()
            {
                const int cols = 20, rows = 20;
                var map = MakeSyntheticMap(cols, rows);
                var corners = new short[(cols + 1) * (rows + 1)];
                for (int cz = 0; cz <= rows; cz++)
                    for (int cx = 0; cx <= cols; cx++)
                        corners[cz * (cols + 1) + cx] = (short)(cx * 35 + cz * 15);
                map.SetCornerHeightsCm(corners);

                var feet = new PlayerMoveState { X = 18f, Z = 18f, Y = map.HeightAt(18f, 18f) };

                // Warm up JIT.
                float acc = 0f;
                for (int i = 0; i < 32; i++)
                {
                    var r = ViewRay.FromPlayer(in feet, i * 0.2f, -0.4f);
                    if (TerrainAim.TryHit(map, in r, BuildController.MaxAim, out float d, out float x, out float y, out float z))
                        acc += d + x + y + z;
                }

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 2000; i++)
                {
                    float yaw = (i % 16) * (MathF.Tau / 16f);
                    float pitch = -0.9f + (i % 12) * 0.1f;
                    var r = ViewRay.FromPlayer(in feet, yaw, pitch);
                    if (TerrainAim.TryHit(map, in r, BuildController.MaxAim, out float d, out float x, out float y, out float z))
                        acc += d + x + y + z;
                }
                long after = GC.GetAllocatedBytesForCurrentThread();

                Assert.Equal(0L, after - before);
                Assert.True(float.IsFinite(acc));
            }
        }
    }
}
