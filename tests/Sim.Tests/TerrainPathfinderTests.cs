using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Sim.Combat;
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
    /// V-09 slope-aware TilePathfinder &amp; symmetric cliff/step edge mask tests:
    /// allows smooth slopes up to 35° (|Δh| &lt;= 140 cm), blocks orthogonal edges with |Δh| &gt; 140 cm
    /// and cliff tiles (&gt; 140 cm), enforces symmetry and
    /// diagonal no-corner-cutting, routes around cliffs when a detour exists, keeps the 4-way component
    /// cache equivalent to brute-force BFS (with zero-allocation reuse and cache invalidation on relief
    /// changes), updates Reach, TerrainLineClear / SimWorld.Combat.LineClear, and SpawnEdges, and
    /// preserves bit-identical behaviour on flat maps.
    /// </summary>
    public class TerrainPathfinderTests
    {
        private static ContentDb Db => TestContent.Db;

        private static readonly (int Dx, int Dz)[] Steps =
        {
            (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1),
        };

        private static WorldMap MakeSyntheticMap(int cols, int rows, TileType[]? tiles = null)
        {
            if (tiles == null)
            {
                tiles = new TileType[cols * rows];
                for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Grass;
            }
            return new WorldMap
            {
                Id = $"synth_nav_{cols}x{rows}",
                Name = $"Synth Nav {cols}x{rows}",
                Cols = cols,
                Rows = rows,
                Tiles = tiles,
                TileDistrict = new byte[cols * rows],
                PostOffice = new PostOfficeDef
                {
                    Rect = new TileRect(1, 1, 2, 2),
                    IntakeX = TileCentre(1),
                    IntakeZ = TileCentre(1),
                    SpawnPadX = TileCentre(2),
                    SpawnPadZ = TileCentre(2),
                },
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

        /// <summary>
        /// Builds a relief with zero cliff tiles (every tile has <c>TileMaxSlopeCm &lt;= 140</c>)
        /// where every orthogonal X-edge between column <c>wallCol - 1</c> (centre height -1 cm)
        /// and column <c>wallCol</c> (centre height +140 cm) has <c>|Δh| == 141 &gt; WalkerMaxStepCm</c>.
        /// Isolates the <see cref="TilePathfinder.WalkerMaxStepCm"/> edge-block rule without setting any cliff bit.
        /// </summary>
        private static short[] MakeNonCliffStepWallX(int cols, int rows, int wallCol)
        {
            int stride = cols + 1;
            var corners = new short[stride * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
            {
                int zOff = (cz & 1) == 0 ? 0 : -1;
                for (int cx = 0; cx <= cols; cx++)
                {
                    int h = cx < wallCol ? -70 : (cx == wallCol ? 70 : 210);
                    corners[cz * stride + cx] = (short)(h + zOff);
                }
            }
            return corners;
        }

        private static void SetCorner(short[] corners, int cols, int cx, int cz, short hCm) =>
            corners[cz * (cols + 1) + cx] = hCm;

        /// <summary>Independent brute-force BFS using only public WorldMap terrain queries (IsCliff + TileCenterHeightCm).</summary>
        private static bool BruteForceFind(WorldMap map, float fromX, float fromZ, float toX, float toZ, List<(float X, float Z)> path,
            ConstructField? constructs = null, bool carrier = false, bool jumper = false, bool ignoreBuilt = false)
        {
            path.Clear();
            const float tile = SimConstants.TileSize;
            int sx = (int)MathF.Floor(fromX / tile), sz = (int)MathF.Floor(fromZ / tile);
            int gx = (int)MathF.Floor(toX / tile), gz = (int)MathF.Floor(toZ / tile);
            if (map.IsSolid(sx, sz) || map.IsSolid(gx, gz)) return false;
            if (sx == gx && sz == gz) { path.Add((toX, toZ)); return true; }
            if (map.IsCliff(gx, gz)) return false;

            static bool NavBlocked(WorldMap m, ConstructField? c, int x, int z, bool car, bool jmp, bool ign) =>
                (c != null ? c.NavBlocked(x, z) : m.IsNavBlocked(x, z))
                || (!ign && c != null && c.Blocks(x, z, car, jmp));

            int cols = map.Cols;
            var cameFrom = new int[cols * map.Rows];
            Array.Fill(cameFrom, -1);
            int start = sz * cols + sx, goal = gz * cols + gx;
            var q = new Queue<int>();
            q.Enqueue(start);
            cameFrom[start] = start;
            while (q.Count > 0 && cameFrom[goal] < 0)
            {
                int cur = q.Dequeue();
                int cx = cur % cols, cz = cur / cols;
                int ch = map.TileCenterHeightCm(cx, cz);
                foreach (var (dx, dz) in Steps)
                {
                    int nx = cx + dx, nz = cz + dz;
                    if (!map.InBounds(nx, nz) || map.IsCliff(nx, nz)) continue;
                    int next = nz * cols + nx;
                    if (next == goal ? map.IsSolid(nx, nz) : NavBlocked(map, constructs, nx, nz, carrier, jumper, ignoreBuilt)) continue;
                    if (dx == 0 || dz == 0)
                    {
                        if (Math.Abs(ch - map.TileCenterHeightCm(nx, nz)) > TilePathfinder.WalkerMaxStepCm) continue;
                    }
                    else
                    {
                        int ox1 = cx + dx, oz1 = cz, ox2 = cx, oz2 = cz + dz;
                        if (NavBlocked(map, constructs, ox1, oz1, carrier, jumper, ignoreBuilt) || map.IsCliff(ox1, oz1)) continue;
                        if (NavBlocked(map, constructs, ox2, oz2, carrier, jumper, ignoreBuilt) || map.IsCliff(ox2, oz2)) continue;
                        int oh1 = map.TileCenterHeightCm(ox1, oz1);
                        int oh2 = map.TileCenterHeightCm(ox2, oz2);
                        int nh = map.TileCenterHeightCm(nx, nz);
                        if (Math.Abs(ch - oh1) > TilePathfinder.WalkerMaxStepCm
                            || Math.Abs(ch - oh2) > TilePathfinder.WalkerMaxStepCm
                            || Math.Abs(oh1 - nh) > TilePathfinder.WalkerMaxStepCm
                            || Math.Abs(oh2 - nh) > TilePathfinder.WalkerMaxStepCm) continue;
                    }
                    if (cameFrom[next] >= 0) continue;
                    cameFrom[next] = cur;
                    q.Enqueue(next);
                }
            }
            if (cameFrom[goal] < 0) return false;
            for (int cur = goal; cur != start; cur = cameFrom[cur])
                path.Add(((cur % cols + 0.5f) * tile, (cur / cols + 0.5f) * tile));
            path.Reverse();
            if (path.Count > 0) path[^1] = (toX, toZ);
            else path.Add((toX, toZ));
            return true;
        }

        /// <summary>Asserts every tile step along <paramref name="path"/> (starting from <c>(fromX, fromZ)</c>) obeys V-09 cliff and 140 cm step rules.</summary>
        private static void AssertPathObeysTerrainRules(WorldMap map, float fromX, float fromZ, IReadOnlyList<(float X, float Z)> path)
        {
            const float tile = SimConstants.TileSize;
            int prevX = (int)MathF.Floor(fromX / tile), prevZ = (int)MathF.Floor(fromZ / tile);
            for (int i = 0; i < path.Count; i++)
            {
                int nx = (int)MathF.Floor(path[i].X / tile), nz = (int)MathF.Floor(path[i].Z / tile);
                if (nx == prevX && nz == prevZ) continue;
                Assert.False(map.IsCliff(nx, nz), $"waypoint[{i}] entered cliff tile ({nx},{nz})");
                int dx = nx - prevX, dz = nz - prevZ;
                Assert.InRange(Math.Abs(dx), 0, 1);
                Assert.InRange(Math.Abs(dz), 0, 1);
                int ch = map.TileCenterHeightCm(prevX, prevZ);
                int nh = map.TileCenterHeightCm(nx, nz);
                if (dx == 0 || dz == 0)
                {
                    Assert.True(Math.Abs(ch - nh) <= TilePathfinder.WalkerMaxStepCm,
                        $"step ({prevX},{prevZ})->({nx},{nz}) crossed |Δh|={Math.Abs(ch - nh)} cm > {TilePathfinder.WalkerMaxStepCm}");
                }
                else
                {
                    Assert.False(map.IsCliff(prevX + dx, prevZ), $"diagonal cut past cliff ({prevX + dx},{prevZ})");
                    Assert.False(map.IsCliff(prevX, prevZ + dz), $"diagonal cut past cliff ({prevX},{prevZ + dz})");
                    int oh1 = map.TileCenterHeightCm(prevX + dx, prevZ);
                    int oh2 = map.TileCenterHeightCm(prevX, prevZ + dz);
                    Assert.True(Math.Abs(ch - oh1) <= TilePathfinder.WalkerMaxStepCm);
                    Assert.True(Math.Abs(ch - oh2) <= TilePathfinder.WalkerMaxStepCm);
                    Assert.True(Math.Abs(oh1 - nh) <= TilePathfinder.WalkerMaxStepCm);
                    Assert.True(Math.Abs(oh2 - nh) <= TilePathfinder.WalkerMaxStepCm);
                }
                prevX = nx;
                prevZ = nz;
            }
        }

        [Fact]
        public void StepThreshold_AllowsUpTo140Cm_BlocksOver140Cm_Symmetrically_AndMatchesTileCenterHeight()
        {
            const int cols = 8, rows = 6;
            var path = new List<(float X, float Z)>();

            Assert.Equal(IslandTerrain.CliffSlopeCm, TilePathfinder.WalkerMaxStepCm);
            Assert.Equal(140, TilePathfinder.WalkerMaxStepCm);

            // 1. Smooth 100 cm/tile slope along X (~26.6°, in 61..140 cm): non-cliff and |Δh| == 100 <= 140 -> passable both ways.
            var midSlopeMap = MakeSyntheticMap(cols, rows);
            midSlopeMap.SetCornerHeightsCm(MakeUniformSlopeX(cols, rows, 100));
            Assert.False(midSlopeMap.HasTerrainBlocks);
            Assert.Equal(100, Math.Abs(midSlopeMap.TileCenterHeightCm(1, 3) - midSlopeMap.TileCenterHeightCm(2, 3)));
            Assert.True(TilePathfinder.Find(midSlopeMap, TileCentre(1), TileCentre(3), TileCentre(6), TileCentre(3), path));
            Assert.Equal(5, path.Count);
            AssertPathObeysTerrainRules(midSlopeMap, TileCentre(1), TileCentre(3), path);
            Assert.True(TilePathfinder.Find(midSlopeMap, TileCentre(6), TileCentre(3), TileCentre(1), TileCentre(3), path));
            Assert.Equal(5, path.Count);
            AssertPathObeysTerrainRules(midSlopeMap, TileCentre(6), TileCentre(3), path);

            // 2. Smooth 140 cm/tile slope along X (exact 35° WalkerMaxStepCm / CliffSlopeCm): non-cliff and |Δh| == 140 cm -> passable both ways.
            var okMap = MakeSyntheticMap(cols, rows);
            okMap.SetCornerHeightsCm(MakeUniformSlopeX(cols, rows, TilePathfinder.WalkerMaxStepCm));
            Assert.False(okMap.HasTerrainBlocks);
            for (int tz = 0; tz < rows; tz++)
                for (int tx = 0; tx < cols; tx++)
                    Assert.Equal(okMap.HeightCmAt(TileCentre(tx), TileCentre(tz)), okMap.TileCenterHeightCm(tx, tz));

            Assert.True(TilePathfinder.Find(okMap, TileCentre(1), TileCentre(3), TileCentre(6), TileCentre(3), path));
            Assert.Equal(5, path.Count);
            AssertPathObeysTerrainRules(okMap, TileCentre(1), TileCentre(3), path);
            Assert.True(TilePathfinder.Find(okMap, TileCentre(6), TileCentre(3), TileCentre(1), TileCentre(3), path));
            Assert.Equal(5, path.Count);
            AssertPathObeysTerrainRules(okMap, TileCentre(6), TileCentre(3), path);

            // 3. Non-cliff 141 cm step wall between x = 3 and x = 4: ZERO cliff tiles anywhere, but |Δh| == 141 > 140 -> blocked both ways!
            var stepWallMap = MakeSyntheticMap(cols, rows);
            stepWallMap.SetCornerHeightsCm(MakeNonCliffStepWallX(cols, rows, wallCol: 4));
            Assert.True(stepWallMap.HasTerrainBlocks);
            for (int tz = 0; tz < rows; tz++)
                for (int tx = 0; tx < cols; tx++)
                    Assert.False(stepWallMap.IsCliff(tx, tz), $"expected zero cliff tiles on non-cliff step map, got cliff at ({tx},{tz})");
            Assert.Equal(141, Math.Abs(stepWallMap.TileCenterHeightCm(3, 3) - stepWallMap.TileCenterHeightCm(4, 3)));

            // Uphill and downhill across the 141 cm step wall are both symmetrically blocked.
            Assert.False(TilePathfinder.Find(stepWallMap, TileCentre(3), TileCentre(3), TileCentre(4), TileCentre(3), path));
            Assert.False(TilePathfinder.Find(stepWallMap, TileCentre(4), TileCentre(3), TileCentre(3), TileCentre(3), path));
            Assert.False(TilePathfinder.Find(stepWallMap, TileCentre(1), TileCentre(3), TileCentre(6), TileCentre(3), path));
            // Walking along Z (constant height, |Δh| == 0) and on either side of the wall (|Δh| <= 70) still works cleanly!
            Assert.True(TilePathfinder.Find(stepWallMap, TileCentre(3), TileCentre(1), TileCentre(3), TileCentre(4), path));
            Assert.Equal(3, path.Count);
            AssertPathObeysTerrainRules(stepWallMap, TileCentre(3), TileCentre(1), path);
            Assert.True(TilePathfinder.Find(stepWallMap, TileCentre(1), TileCentre(3), TileCentre(3), TileCentre(3), path));
            Assert.True(TilePathfinder.Find(stepWallMap, TileCentre(4), TileCentre(3), TileCentre(6), TileCentre(3), path));

            // 4. Uniform 141 cm/tile slope along X (> WalkerMaxStepCm and > CliffSlopeCm): blocked both ways.
            var badMap = MakeSyntheticMap(cols, rows);
            badMap.SetCornerHeightsCm(MakeUniformSlopeX(cols, rows, TilePathfinder.WalkerMaxStepCm + 1));
            Assert.True(badMap.HasTerrainBlocks);
            Assert.Equal(141, Math.Abs(badMap.TileCenterHeightCm(1, 3) - badMap.TileCenterHeightCm(2, 3)));
            Assert.False(TilePathfinder.Find(badMap, TileCentre(1), TileCentre(3), TileCentre(2), TileCentre(3), path));
            Assert.False(TilePathfinder.Find(badMap, TileCentre(2), TileCentre(3), TileCentre(1), TileCentre(3), path));

            // 5. Verify symmetry across every adjacent non-cliff pair on both the non-cliff step-wall map (mix of open & blocked edges)
            //    and a seeded hilly map (edge A->B open iff B->A open).
            int sawBlockedNonCliff = 0, sawOpenNonCliff = 0;
            var randMap = MakeSyntheticMap(10, 8);
            var rng = new Random(777);
            var randCorners = new short[11 * 9];
            for (int i = 0; i < randCorners.Length; i++) randCorners[i] = (short)(rng.Next(-3, 4) * 45);
            randMap.SetCornerHeightsCm(randCorners);

            foreach (var testMap in new[] { stepWallMap, randMap })
            {
                for (int tz = 0; tz < testMap.Rows; tz++)
                    for (int tx = 0; tx < testMap.Cols; tx++)
                    {
                        if (testMap.IsCliff(tx, tz)) continue;
                        if (tx + 1 < testMap.Cols && !testMap.IsCliff(tx + 1, tz))
                        {
                            bool ab = TilePathfinder.TerrainLineClear(testMap, TileCentre(tx), TileCentre(tz), TileCentre(tx + 1), TileCentre(tz));
                            bool ba = TilePathfinder.TerrainLineClear(testMap, TileCentre(tx + 1), TileCentre(tz), TileCentre(tx), TileCentre(tz));
                            bool expectedOpen = Math.Abs(testMap.TileCenterHeightCm(tx, tz) - testMap.TileCenterHeightCm(tx + 1, tz)) <= TilePathfinder.WalkerMaxStepCm;
                            Assert.Equal(expectedOpen, ab);
                            Assert.Equal(ab, ba);
                            if (expectedOpen) sawOpenNonCliff++; else sawBlockedNonCliff++;
                        }
                        if (tz + 1 < testMap.Rows && !testMap.IsCliff(tx, tz + 1))
                        {
                            bool ab = TilePathfinder.TerrainLineClear(testMap, TileCentre(tx), TileCentre(tz), TileCentre(tx), TileCentre(tz + 1));
                            bool ba = TilePathfinder.TerrainLineClear(testMap, TileCentre(tx), TileCentre(tz + 1), TileCentre(tx), TileCentre(tz));
                            bool expectedOpen = Math.Abs(testMap.TileCenterHeightCm(tx, tz) - testMap.TileCenterHeightCm(tx, tz + 1)) <= TilePathfinder.WalkerMaxStepCm;
                            Assert.Equal(expectedOpen, ab);
                            Assert.Equal(ab, ba);
                            if (expectedOpen) sawOpenNonCliff++; else sawBlockedNonCliff++;
                        }
                    }
            }
            Assert.True(sawOpenNonCliff > 0 && sawBlockedNonCliff > 0);
        }

        [Fact]
        public void CliffTiles_NeverEnteredAsIntermediateOrGoal_WhileStartOnCliffFollowsDocumentedRule()
        {
            const int cols = 10, rows = 8;
            var map = MakeSyntheticMap(cols, rows);
            var corners = new short[(cols + 1) * (rows + 1)];
            // Raising a single corner (5, 4) to 141 cm makes the 4 adjacent tiles (4,3), (5,3), (4,4), (5,4)
            // cliffs (TileMaxSlopeCm = 141 > 140), while their tile-centre height is DivRH(141, 4) = 35 cm
            // so every surrounding edge has |Δh| = 35 <= 140 cm. This isolates the cliff-tile rule itself!
            SetCorner(corners, cols, 5, 4, (short)(IslandTerrain.CliffSlopeCm + 1));
            map.SetCornerHeightsCm(corners);

            Assert.True(map.IsCliff(4, 3) && map.IsCliff(5, 3) && map.IsCliff(4, 4) && map.IsCliff(5, 4));
            Assert.False(map.IsCliff(3, 3) || map.IsCliff(6, 4));
            Assert.Equal(35, Math.Abs(map.TileCenterHeightCm(3, 3) - map.TileCenterHeightCm(4, 3)));

            var path = new List<(float X, float Z)>();
            // 1. Path from west to east routes AROUND the 2x2 cliff patch and never enters any cliff tile.
            Assert.True(TilePathfinder.Find(map, TileCentre(2), TileCentre(3), TileCentre(7), TileCentre(4), path));
            AssertPathObeysTerrainRules(map, TileCentre(2), TileCentre(3), path);
            foreach (var (wx, wz) in path)
                Assert.False(map.IsCliff((int)(wx / SimConstants.TileSize), (int)(wz / SimConstants.TileSize)));

            // 2. Goal on a cliff tile (different from start) is unreachable.
            Assert.False(TilePathfinder.Find(map, TileCentre(2), TileCentre(3), TileCentre(4), TileCentre(3), path));
            Assert.False(TilePathfinder.Find(map, TileCentre(3), TileCentre(3), TileCentre(4), TileCentre(3), path));

            // 3. Start == goal on a cliff tile succeeds (returns exact goal point).
            Assert.True(TilePathfinder.Find(map, TileCentre(4), TileCentre(3), TileCentre(4) + 0.2f, TileCentre(3) - 0.1f, path));
            Assert.Single(path);
            Assert.Equal((TileCentre(4) + 0.2f, TileCentre(3) - 0.1f), path[0]);

            // 4. Starting on a cliff tile can step off across a <= 140 cm edge onto non-cliff open ground, never re-entering a cliff.
            Assert.True(TilePathfinder.Find(map, TileCentre(4), TileCentre(3), TileCentre(2), TileCentre(3), path));
            AssertPathObeysTerrainRules(map, TileCentre(4), TileCentre(3), path);
            // But cannot step from one cliff tile to another cliff tile as goal.
            Assert.False(TilePathfinder.Find(map, TileCentre(4), TileCentre(3), TileCentre(5), TileCentre(3), path));

            // 5. Starting on a cliff tile CANNOT step off onto a non-cliff neighbour across a > 140 cm edge.
            var dropMap = MakeSyntheticMap(cols, rows);
            var dropCorners = new short[(cols + 1) * (rows + 1)];
            SetCorner(dropCorners, cols, 5, 4, 600); // cliff tile (4,3) has centerH = 150 cm; non-cliff neighbours (3,3) & (4,2) have 0 cm.
            dropMap.SetCornerHeightsCm(dropCorners);
            Assert.True(dropMap.IsCliff(4, 3));
            Assert.False(dropMap.IsCliff(3, 3) || dropMap.IsCliff(4, 2));
            Assert.Equal(150, Math.Abs(dropMap.TileCenterHeightCm(4, 3) - dropMap.TileCenterHeightCm(3, 3)));
            Assert.False(TilePathfinder.Find(dropMap, TileCentre(4), TileCentre(3), TileCentre(3), TileCentre(3), path));
            Assert.False(TilePathfinder.Find(dropMap, TileCentre(4), TileCentre(3), TileCentre(2), TileCentre(3), path));
        }

        [Fact]
        public void DetourAroundCliffAndStepWall_FindsValidRoute_AndBlocksDiagonalCornerCutting()
        {
            const int cols = 14, rows = 12;
            var map = MakeSyntheticMap(cols, rows);
            var corners = new short[(cols + 1) * (rows + 1)];

            // East half (cx >= 7) sits on a +200 cm plateau, creating a steep scarp along column x = 6 (200 cm cliff).
            // Except at row z = 0..1 (corners cz = 0..2), build a smooth 2-tile 100 cm/tile ramp across cx = 5..7 (0, 100, 200).
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                {
                    if (cz <= 2)
                    {
                        int step = Math.Clamp(cx - 5, 0, 2);
                        SetCorner(corners, cols, cx, cz, (short)(step * 100));
                    }
                    else
                    {
                        SetCorner(corners, cols, cx, cz, cx >= 7 ? (short)200 : (short)0);
                    }
                }
            map.SetCornerHeightsCm(corners);

            // Confirm direct crossing at z = 7 is a cliff, while z = 1 has a smooth 100 cm/tile ramp (~26.6°, walkable).
            Assert.True(map.IsCliff(6, 7));
            Assert.False(map.IsCliff(5, 1) || map.IsCliff(6, 1) || map.IsCliff(7, 1));

            var path = new List<(float X, float Z)>();
            var expected = new List<(float X, float Z)>();
            Assert.True(TilePathfinder.Find(map, TileCentre(2), TileCentre(7), TileCentre(11), TileCentre(7), path));
            AssertPathObeysTerrainRules(map, TileCentre(2), TileCentre(7), path);
            Assert.True(path.Any(wp => wp.Z < TileCentre(3)), "expected detour north through the gentle ramp");
            Assert.True(BruteForceFind(map, TileCentre(2), TileCentre(7), TileCentre(11), TileCentre(7), expected));
            Assert.Equal(expected, path);

            // Reverse direction (downhill from plateau to lowland) also finds a valid detour.
            Assert.True(TilePathfinder.Find(map, TileCentre(11), TileCentre(7), TileCentre(2), TileCentre(7), path));
            AssertPathObeysTerrainRules(map, TileCentre(11), TileCentre(7), path);
            Assert.True(BruteForceFind(map, TileCentre(11), TileCentre(7), TileCentre(2), TileCentre(7), expected));
            Assert.Equal(expected, path);

            // Diagonal corner-cutting test: raise only tile (3, 3)'s far corners so (3,3) and (4,4) are flat at 0
            // while (4,3) is a cliff (or has >140 cm step) — direct diagonal (3,3)->(4,4) must be blocked.
            var diagMap = MakeSyntheticMap(6, 6);
            var diagCorners = new short[7 * 7];
            // Put a 150 cm spike at corner (5, 3): tiles (4,2),(5,2),(4,3),(5,3) become cliffs; (3,3),(3,4),(4,4) stay 0 cm.
            SetCorner(diagCorners, 6, 5, 3, 150);
            diagMap.SetCornerHeightsCm(diagCorners);
            Assert.False(diagMap.IsCliff(3, 3) || diagMap.IsCliff(3, 4) || diagMap.IsCliff(4, 4));
            Assert.True(diagMap.IsCliff(4, 3));
            Assert.True(TilePathfinder.Find(diagMap, TileCentre(3), TileCentre(3), TileCentre(4), TileCentre(4), path));
            // Must take 2 orthogonal steps via (3,4), NOT 1 direct diagonal step!
            Assert.Equal(2, path.Count);
            Assert.Equal((TileCentre(3), TileCentre(4)), path[0]);
            AssertPathObeysTerrainRules(diagMap, TileCentre(3), TileCentre(3), path);

            // Pure >140 cm edge diagonal corner-cutting test (no cliff tiles anywhere in the 2x2):
            // (3,3)->(4,3) has |Δh| == 141 > 140 while (3,3)->(3,4)->(4,4) stays <= 140 cm.
            var stepDiagMap = MakeSyntheticMap(6, 6);
            var stepDiagCorners = MakeNonCliffStepWallX(6, 6, wallCol: 4);
            for (int cx = 0; cx <= 6; cx++)
            {
                short h = cx <= 3 ? (short)0 : (short)70;
                for (int cz = 5; cz <= 6; cz++) SetCorner(stepDiagCorners, 6, cx, cz, h);
            }
            stepDiagMap.SetCornerHeightsCm(stepDiagCorners);
            Assert.False(stepDiagMap.IsCliff(3, 3) || stepDiagMap.IsCliff(4, 3) || stepDiagMap.IsCliff(3, 4) || stepDiagMap.IsCliff(4, 4));
            Assert.Equal(141, Math.Abs(stepDiagMap.TileCenterHeightCm(3, 3) - stepDiagMap.TileCenterHeightCm(4, 3)));
            Assert.True(TilePathfinder.Find(stepDiagMap, TileCentre(3), TileCentre(3), TileCentre(4), TileCentre(4), path));
            Assert.Equal(2, path.Count);
            Assert.Equal((TileCentre(3), TileCentre(4)), path[0]);
            AssertPathObeysTerrainRules(stepDiagMap, TileCentre(3), TileCentre(3), path);
        }

        [Collection(ZeroAllocationCollection.Name)]
        public class ZeroAllocation
        {
            [Fact]
            public void IsolatedPlateau_ComponentCacheMatchesBruteForce_InvalidatesOnReliefChange_AndAllocatesZeroBytes()
            {
                // 36x28 = 1008 tiles (> ComponentBuildThreshold 256) so unreachable searches build the 4-way component cache.
                const int cols = 36, rows = 28;
                var tiles = new TileType[cols * rows];
                for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Grass;
                // Add a few nav-blocked water/building patches to exercise mixed nav + terrain + construct component edges.
                tiles[10 * cols + 10] = TileType.Water;
                tiles[10 * cols + 11] = TileType.Water;
                var map = MakeSyntheticMap(cols, rows, tiles: tiles);

                // Isolated central plateau (cx in [15..24], cz in [9..18]) at +240 cm surrounded by cliff scarps.
                var corners = new short[(cols + 1) * (rows + 1)];
                for (int cz = 9; cz <= 18; cz++)
                    for (int cx = 15; cx <= 24; cx++)
                        SetCorner(corners, cols, cx, cz, 240);
                map.SetCornerHeightsCm(corners);

                var field = new ConstructField(map);
                var wall = Db.Building("wall_wood");
                var gate = Db.Building("gate");
                // Add a small walled pocket in the lowland too.
                for (int d = -1; d <= 1; d++)
                {
                    field.Add(d == 0 ? gate : wall, 5 + d, 20 - 1, 0, wall.Hp, 0);
                    field.Add(wall, 5 + d, 20 + 1, 0, wall.Hp, 0);
                }
                field.Add(wall, 4, 20, 1, wall.Hp, 0);
                field.Add(wall, 6, 20, 1, wall.Hp, 0);

                var scratch = new TilePathfinder.Scratch();
                var actual = new List<(float X, float Z)>(256);
                var expected = new List<(float X, float Z)>(256);

                // 1. Trigger unreachable miss from lowland (2, 12) to isolated plateau interior (19, 13) -> builds component cache!
                Assert.False(TilePathfinder.Find(map, TileCentre(2), TileCentre(12), TileCentre(19), TileCentre(13), actual, scratch, field));
                Assert.False(BruteForceFind(map, TileCentre(2), TileCentre(12), TileCentre(19), TileCentre(13), expected, field));

                // 2. Cross-check 80 seeded random queries (including nav-blocked start/goal tiles & all flag combos) against brute-force BFS.
                var rng = new Random(9090);
                for (int q = 0; q < 80; q++)
                {
                    int sx = rng.Next(cols), sz = rng.Next(rows);
                    int gx = rng.Next(cols), gz = rng.Next(rows);
                    float fx = TileCentre(sx), fz = TileCentre(sz), tx = TileCentre(gx), tz = TileCentre(gz);
                    bool carrier = (q & 1) != 0;
                    bool jumper = (q & 2) != 0;
                    bool ignoreBuilt = (q & 4) != 0;
                    var useField = (q % 5 == 0) ? null : field;

                    bool actOk = TilePathfinder.Find(map, fx, fz, tx, tz, actual, scratch, useField, carrier, jumper, ignoreBuilt);
                    bool expOk = BruteForceFind(map, fx, fz, tx, tz, expected, useField, carrier, jumper, ignoreBuilt);
                    Assert.Equal(expOk, actOk);
                    Assert.Equal(expected, actual);
                    if (actOk) AssertPathObeysTerrainRules(map, fx, fz, actual);
                }

                // 3. Zero-allocation check on a map WITH active terrain blocks (including component rebuild inside measured block!).
                Assert.True(map.HasTerrainBlocks);
                // Warm up all slots.
                Assert.False(TilePathfinder.Find(map, TileCentre(2), TileCentre(12), TileCentre(19), TileCentre(13), actual, scratch, field));
                Assert.True(TilePathfinder.Find(map, TileCentre(2), TileCentre(12), TileCentre(32), TileCentre(24), actual, scratch, field));
                Assert.True(TilePathfinder.Find(map, TileCentre(2), TileCentre(12), TileCentre(5), TileCentre(20), actual, scratch, field, ignoreBuilt: true));
                // Invalidate component slot by toggling a construct so BuildComponentsTerrain runs inside the measured block.
                field.Remove(6, 20);
                field.Add(wall, 6, 20, 1, wall.Hp, 0);

                long before = GC.GetAllocatedBytesForCurrentThread();
                Assert.False(TilePathfinder.Find(map, TileCentre(2), TileCentre(12), TileCentre(19), TileCentre(13), actual, scratch, field));
                Assert.False(TilePathfinder.Find(map, TileCentre(3), TileCentre(12), TileCentre(19), TileCentre(13), actual, scratch, field));
                Assert.False(TilePathfinder.Find(map, TileCentre(10), TileCentre(10), TileCentre(19), TileCentre(13), actual, scratch, field)); // nav-blocked start -> ComponentsConnectTerrain
                for (int i = 0; i < 12; i++)
                {
                    float sx = TileCentre(2 + (i & 1));
                    Assert.True(TilePathfinder.Find(map, sx, TileCentre(12), TileCentre(32), TileCentre(24), actual, scratch, field));
                    Assert.True(TilePathfinder.Find(map, sx, TileCentre(12), TileCentre(5), TileCentre(20), actual, scratch, field, ignoreBuilt: true));
                }
                long after = GC.GetAllocatedBytesForCurrentThread();
                Assert.Equal(0L, after - before);

                // 4. Mutate relief via SetCornerHeightsCm to carve a 2-step 120 cm/tile ramp up the west side of the plateau (rows cz = 12..14).
                // The SAME scratch must immediately invalidate its PathCache and Components cache!
                var ramped = (short[])corners.Clone();
                for (int cz = 12; cz <= 14; cz++)
                {
                    SetCorner(ramped, cols, 14, cz, 120);
                    SetCorner(ramped, cols, 15, cz, 240);
                }
                map.SetCornerHeightsCm(ramped);
                Assert.True(TilePathfinder.Find(map, TileCentre(2), TileCentre(12), TileCentre(19), TileCentre(13), actual, scratch, field));
                AssertPathObeysTerrainRules(map, TileCentre(2), TileCentre(12), actual);
                Assert.True(BruteForceFind(map, TileCentre(2), TileCentre(12), TileCentre(19), TileCentre(13), expected, field));
                Assert.Equal(expected, actual);

                // Restore the sheer cliff: cached reachable path must immediately become unreachable again!
                map.SetCornerHeightsCm(corners);
                Assert.False(TilePathfinder.Find(map, TileCentre(2), TileCentre(12), TileCentre(19), TileCentre(13), actual, scratch, field));
            }
        }

        [Fact]
        public void Reach_ExcludesCliffTilesAndIsolatedPlateau_AndMatchesFind()
        {
            const int cols = 16, rows = 14;
            var map = MakeSyntheticMap(cols, rows);
            var corners = new short[(cols + 1) * (rows + 1)];

            // Isolated plateau at x in [10..13], z in [4..9] (+220 cm).
            for (int cz = 4; cz <= 10; cz++)
                for (int cx = 10; cx <= 14; cx++)
                    SetCorner(corners, cols, cx, cz, 220);

            // Partial cliff wall at x = 5, z = 4..10 (detourable via z = 1..2).
            for (int cz = 4; cz <= 10; cz++)
                SetCorner(corners, cols, 5, cz, 160);

            map.SetCornerHeightsCm(corners);

            var reach = TilePathfinder.Reach(map, TileCentre(2), TileCentre(7));
            var path = new List<(float X, float Z)>();

            // Lowland on both sides of the partial cliff wall is reached via detour.
            Assert.True(reach[7 * cols + 2]);
            Assert.True(reach[7 * cols + 7]);

            // Plateau interior is excluded by Reach.
            Assert.False(reach[6 * cols + 11]);
            Assert.False(reach[7 * cols + 12]);

            // Every cliff tile is excluded, and Reach agrees with Find for every non-nav-blocked tile.
            for (int tz = 0; tz < rows; tz++)
                for (int tx = 0; tx < cols; tx++)
                {
                    if (map.IsCliff(tx, tz))
                        Assert.False(reach[tz * cols + tx], $"Reach included cliff tile ({tx},{tz})");
                    if (!map.IsNavBlocked(tx, tz))
                    {
                        bool canFind = TilePathfinder.Find(map, TileCentre(2), TileCentre(7), TileCentre(tx), TileCentre(tz), path);
                        Assert.Equal(canFind, reach[tz * cols + tx]);
                    }
                }
        }

        [Collection(ZeroAllocationCollection.Name)]
        public class LineClearZeroAllocation
        {
            [Fact]
            public void TerrainLineClear_RejectsCliffsBlockedEdgesAndDiagonalCornerCuts_ZeroAlloc()
            {
                const int cols = 12, rows = 10;
                var map = MakeSyntheticMap(cols, rows);

                // Flat map: clear across the whole map.
                Assert.True(TilePathfinder.TerrainLineClear(map, TileCentre(1), TileCentre(1), TileCentre(10), TileCentre(8)));
                Assert.False(TilePathfinder.TerrainLineClear(map, -1f, 1f, TileCentre(2), TileCentre(2)));
                Assert.False(TilePathfinder.TerrainLineClear(map, float.NaN, 1f, TileCentre(2), TileCentre(2)));

                // Smooth walkable slopes up to 140 cm/tile stay clear in both directions.
                foreach (int slopeCm in new[] { 100, TilePathfinder.WalkerMaxStepCm })
                {
                    map.SetCornerHeightsCm(MakeUniformSlopeX(cols, rows, slopeCm));
                    Assert.False(map.HasTerrainBlocks);
                    Assert.True(TilePathfinder.TerrainLineClear(map, TileCentre(1), TileCentre(4), TileCentre(10), TileCentre(4)));
                    Assert.True(TilePathfinder.TerrainLineClear(map, TileCentre(10), TileCentre(4), TileCentre(1), TileCentre(4)));
                }

                // Build a non-cliff 141 cm step at column x = 5 (zero cliffs, pure >140 cm edge between x=4 and x=5).
                map.SetCornerHeightsCm(MakeNonCliffStepWallX(cols, rows, wallCol: 5));
                Assert.False(map.IsCliff(4, 4) || map.IsCliff(5, 4));
                Assert.Equal(141, Math.Abs(map.TileCenterHeightCm(4, 4) - map.TileCenterHeightCm(5, 4)));

                // Orthogonal crossing blocked in both directions, including short 0.4 m segment straddling x = 10.0 m boundary!
                Assert.False(TilePathfinder.TerrainLineClear(map, TileCentre(3), TileCentre(4), TileCentre(7), TileCentre(4)));
                Assert.False(TilePathfinder.TerrainLineClear(map, TileCentre(7), TileCentre(4), TileCentre(3), TileCentre(4)));
                Assert.False(TilePathfinder.TerrainLineClear(map, 9.8f, TileCentre(4), 10.2f, TileCentre(4)));
                // Parallel to the step (no blocked edge crossed) stays clear.
                Assert.True(TilePathfinder.TerrainLineClear(map, TileCentre(3), TileCentre(1), TileCentre(3), TileCentre(8)));

                // Single cliff patch: diagonal line grazing past cliff corner (4, 3) from (3, 3) to (4, 4) must be rejected!
                var cliffCorners = new short[(cols + 1) * (rows + 1)];
                SetCorner(cliffCorners, cols, 5, 3, 150);
                map.SetCornerHeightsCm(cliffCorners);
                Assert.True(map.IsCliff(4, 3));
                Assert.False(map.IsCliff(3, 3) || map.IsCliff(3, 4) || map.IsCliff(4, 4));

                // Direct diagonal through the corner between (3,3) and (4,4) touches cliff (4,3) -> rejected.
                Assert.False(TilePathfinder.TerrainLineClear(map, TileCentre(3), TileCentre(3), TileCentre(4), TileCentre(4)));
                // Ending on a cliff tile from outside -> rejected.
                Assert.False(TilePathfinder.TerrainLineClear(map, TileCentre(3), TileCentre(3), TileCentre(4), TileCentre(3)));
                // Staying within the same tile -> clear.
                Assert.True(TilePathfinder.TerrainLineClear(map, TileCentre(3) - 0.2f, TileCentre(3), TileCentre(3) + 0.2f, TileCentre(3)));

                // Zero allocation check.
                bool ok = TilePathfinder.TerrainLineClear(map, TileCentre(1), TileCentre(1), TileCentre(1), TileCentre(8));
                Assert.True(ok);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 200; i++)
                {
                    Assert.True(TilePathfinder.TerrainLineClear(map, TileCentre(1), TileCentre(1), TileCentre(1), TileCentre(8)));
                    Assert.False(TilePathfinder.TerrainLineClear(map, TileCentre(3), TileCentre(3), TileCentre(4), TileCentre(4)));
                }
                long after = GC.GetAllocatedBytesForCurrentThread();
                Assert.Equal(0L, after - before);
            }
        }

        [Fact]
        public void SimWorldEnemy_LineClearRejectsCliffAndRoutesAroundIt()
        {
            // Fresh generated Small Island world with a controlled synthetic relief (flat except a 3-row cliff wall
            // between an enemy and a carrier on open ground) so shared static Db maps are never mutated.
            var world = new SimWorld(Db, new SimSettings { Seed = 7, MapId = WorldGenerator.SmallIsland, Raids = false });
            var host = world.AddPlayer("host")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));

            var map = world.Map;
            // Find an open 5x4 non-yard patch so a 2x2 cliff patch in the middle still leaves a clear detour on rows oz and oz+3.
            int ox = -1, oz = -1;
            for (int tz = 4; tz < map.Rows - 6 && ox < 0; tz++)
                for (int tx = 4; tx < map.Cols - 7 && ox < 0; tx++)
                {
                    bool open = true;
                    for (int dz = 0; dz < 4 && open; dz++)
                        for (int dx = 0; dx < 5 && open; dx++)
                            if (map.IsNavBlocked(tx + dx, tz + dz) || map.GetTile(tx + dx, tz + dz) == TileType.Yard) open = false;
                    if (open) { ox = tx; oz = tz; }
                }
            Assert.True(ox >= 0, "expected an open 5x4 patch on Small Island #7");

            // Raise single corner (ox + 2, oz + 2) to 200 cm: tiles (ox+1, oz+1), (ox+2, oz+1), (ox+1, oz+2), (ox+2, oz+2)
            // become sheer cliffs, while rows oz and oz+3 and endpoints (ox, oz+1) and (ox+4, oz+1) remain completely flat (0 cm).
            var corners = new short[map.CornerCols * map.CornerRows];
            SetCorner(corners, map.Cols, ox + 2, oz + 2, 200);
            map.SetCornerHeightsCm(corners);
            Assert.True(map.IsCliff(ox + 1, oz + 1) && map.IsCliff(ox + 2, oz + 1));
            Assert.False(map.IsCliff(ox, oz + 1) || map.IsCliff(ox + 4, oz + 1));
            Assert.False(TilePathfinder.TerrainLineClear(map, TileCentre(ox), TileCentre(oz + 1), TileCentre(ox + 4), TileCentre(oz + 1)));

            // Place carrier on the east side and spawn a barbarian on the west side (8 m apart, inside aggro range).
            SimDriver.Teleport(map, host, TileCentre(ox + 4), TileCentre(oz + 1));
            host.MaxHp = host.Hp = 1e6f;
            var raider = world.SpawnEnemy(Db.Enemy("barbarian"), TileCentre(ox), TileCentre(oz + 1));
            Assert.NotNull(raider);

            // Step a few ticks so the enemy acquires the carrier and runs FindPath (LineClear -> TilePathfinder.Find).
            SimDriver.StepTicks(world, 6);
            Assert.Equal(host.Id, raider!.Target);
            Assert.NotEmpty(raider.Path);
            AssertPathObeysTerrainRules(map, raider.X, raider.Z, raider.Path);
            foreach (var (wx, wz) in raider.Path)
                Assert.False(map.IsCliff((int)(wx / SimConstants.TileSize), (int)(wz / SimConstants.TileSize)));
        }

        [Fact]
        public void SpawnEdges_ExcludesCliffAndUnreachableTiles_OnGeneratedIslandsWithRelief()
        {
            var path = new List<(float X, float Z)>();

            // 1. Generated Small Island (organic water-bordered island -> BuildIslandEdges) with real relief,
            //    mutated to turn its shift-1 spawn mouth and surrounding headland into a cliff / cut it off by a cliff wall.
            var small = WorldGenerator.Generate(Db, 1);
            Assert.NotNull(small.Relief);
            Assert.NotEmpty(small.SpawnEdges);
            var origEdge0 = small.SpawnEdges[0];
            int origTx = (int)MathF.Floor(origEdge0.X / SimConstants.TileSize);
            int origTz = (int)MathF.Floor(origEdge0.Z / SimConstants.TileSize);

            var smallCorners = (short[])small.CornerCm!.Clone();
            // Raise a 9x9 patch around the original edge-0 mouth by +250 cm so its rim is sheer cliffs and the mouth itself is cut off.
            for (int cz = Math.Max(0, origTz - 4); cz <= Math.Min(small.Rows, origTz + 4); cz++)
                for (int cx = Math.Max(0, origTx - 4); cx <= Math.Min(small.Cols, origTx + 4); cx++)
                    smallCorners[cz * small.CornerCols + cx] = (short)(smallCorners[cz * small.CornerCols + cx] + 250);
            small.SetCornerHeightsCm(smallCorners);

            var rebuiltSmall = SpawnEdges.Build(small);
            Assert.NotEmpty(rebuiltSmall);
            var smallReach = TilePathfinder.Reach(small, small.PostOffice.SpawnPadX, small.PostOffice.SpawnPadZ);
            Assert.False(smallReach[origTz * small.Cols + origTx], "expected original edge-0 mouth to be cut off by cliffs");

            foreach (var e in rebuiltSmall)
            {
                int tx = (int)MathF.Floor(e.X / SimConstants.TileSize);
                int tz = (int)MathF.Floor(e.Z / SimConstants.TileSize);
                Assert.False(small.IsCliff(tx, tz), $"Small Island spawn edge {e.Index} placed on cliff ({tx},{tz})");
                Assert.True(smallReach[tz * small.Cols + tx], $"Small Island spawn edge {e.Index} unreachable from PO");
                Assert.True(TilePathfinder.Find(small, e.X, e.Z, small.PostOffice.SpawnPadX, small.PostOffice.SpawnPadZ, path),
                    $"Small Island spawn edge {e.Index} has no path to PO");
            }
            // Edge 0 must have moved away from the now-cut-off original mouth.
            Assert.True(MathF.Abs(rebuiltSmall[0].X - origEdge0.X) + MathF.Abs(rebuiltSmall[0].Z - origEdge0.Z) > 2f);

            // 2. Generated Large Island (land-bordered edges -> SpawnEdges.Build) mutated to cliff-seal the east end of street 0.
            var large = LargeIslandGenerator.Generate(Db, 1);
            Assert.NotNull(large.Relief);
            var origLarge0 = large.SpawnEdges[0];
            int ltx = (int)MathF.Floor(origLarge0.X / SimConstants.TileSize);
            int ltz = (int)MathF.Floor(origLarge0.Z / SimConstants.TileSize);

            var largeCorners = (short[])large.CornerCm!.Clone();
            for (int cz = Math.Max(0, ltz - 5); cz <= Math.Min(large.Rows, ltz + 5); cz++)
                for (int cx = Math.Max(0, ltx - 5); cx <= large.Cols; cx++)
                    largeCorners[cz * large.CornerCols + cx] = (short)(largeCorners[cz * large.CornerCols + cx] + 250);
            large.SetCornerHeightsCm(largeCorners);

            var rebuiltLarge = SpawnEdges.Build(large);
            Assert.NotEmpty(rebuiltLarge);
            var largeReach = TilePathfinder.Reach(large, large.PostOffice.SpawnPadX, large.PostOffice.SpawnPadZ);
            Assert.False(largeReach[ltz * large.Cols + ltx], "expected original Large Island edge-0 mouth to be cut off");

            foreach (var e in rebuiltLarge)
            {
                int tx = (int)MathF.Floor(e.X / SimConstants.TileSize);
                int tz = (int)MathF.Floor(e.Z / SimConstants.TileSize);
                Assert.False(large.IsCliff(tx, tz), $"Large Island spawn edge {e.Index} placed on cliff ({tx},{tz})");
                Assert.True(largeReach[tz * large.Cols + tx], $"Large Island spawn edge {e.Index} unreachable from PO");
                Assert.True(TilePathfinder.Find(large, e.X, e.Z, large.PostOffice.SpawnPadX, large.PostOffice.SpawnPadZ, path),
                    $"Large Island spawn edge {e.Index} has no path to PO");
            }
        }

        [Fact]
        public void FlatMapParity_SkipsTerrainMaskAndMatchesFlatPathsExactly()
        {
            var flat = WorldGenerator.Resolve(Db, "test_street", 1);
            Assert.Null(flat.Relief);
            Assert.False(flat.HasTerrainBlocks);

            var scratch = new TilePathfinder.Scratch();
            var actual = new List<(float X, float Z)>();
            var expected = new List<(float X, float Z)>();
            var po = flat.PostOffice;

            foreach (var d in flat.Destinations)
            {
                bool okA = TilePathfinder.Find(flat, po.SpawnPadX, po.SpawnPadZ, d.MailboxX, d.MailboxZ, actual, scratch);
                bool okE = BruteForceFind(flat, po.SpawnPadX, po.SpawnPadZ, d.MailboxX, d.MailboxZ, expected);
                Assert.True(okA);
                Assert.Equal(okE, okA);
                Assert.Equal(expected, actual);
            }

            // Synthetic maps with smooth walkable relief (<= 140 cm steps, 0 cliffs) also take the fast path (no terrain mask allocated)
            // and yield bit-identical paths to their flat twin.
            var synthFlat = MakeSyntheticMap(16, 12);
            var synthGentle = MakeSyntheticMap(16, 12);
            var pFlat = new List<(float X, float Z)>();
            var pGentle = new List<(float X, float Z)>();
            foreach (int slopeCm in new[] { 100, TilePathfinder.WalkerMaxStepCm })
            {
                synthGentle.SetCornerHeightsCm(MakeUniformSlopeX(16, 12, slopeCm));
                Assert.NotNull(synthGentle.Relief);
                Assert.False(synthGentle.HasTerrainBlocks);
                for (int i = 0; i < 10; i++)
                {
                    float fx = TileCentre(1), fz = TileCentre(1 + i);
                    float tx = TileCentre(14), tz = TileCentre(11 - i);
                    Assert.Equal(
                        TilePathfinder.Find(synthFlat, fx, fz, tx, tz, pFlat, scratch),
                        TilePathfinder.Find(synthGentle, fx, fz, tx, tz, pGentle, scratch));
                    Assert.Equal(pFlat, pGentle);
                }
            }

            // Clearing relief back to all zeros clears Relief and HasTerrainBlocks.
            synthGentle.SetCornerHeightsCm(new short[synthGentle.CornerCols * synthGentle.CornerRows]);
            Assert.Null(synthGentle.Relief);
            Assert.False(synthGentle.HasTerrainBlocks);
        }
    }
}
