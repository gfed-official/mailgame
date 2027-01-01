using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    public class TilePathfinderTests
    {
        private static ContentDb Db => TestContent.Db;

        private static readonly (int Dx, int Dz)[] RefSteps =
        {
            (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1),
        };

        /// <summary>
        /// Straightforward reference implementation of TilePathfinder.Find BFS
        /// (exact neighbour order, tie-breaking, corner rule, start/goal special cases,
        /// and V-09 cliff/140 cm step rules queried directly from WorldMap without using PaddedTerrainMask).
        /// </summary>
        private static bool ReferenceFind(WorldMap map, float fromX, float fromZ, float toX, float toZ, List<(float X, float Z)> path,
            ConstructField? constructs = null, bool carrier = false, bool jumper = false, bool ignoreBuilt = false)
        {
            path.Clear();
            const float tile = SimConstants.TileSize;
            int sx = (int)MathF.Floor(fromX / tile), sz = (int)MathF.Floor(fromZ / tile);
            int gx = (int)MathF.Floor(toX / tile), gz = (int)MathF.Floor(toZ / tile);
            if (map.IsSolid(sx, sz) || map.IsSolid(gx, gz)) return false;
            if (sx == gx && sz == gz)
            {
                path.Add((toX, toZ));
                return true;
            }
            if (map.IsCliff(gx, gz)) return false;

            int cols = map.Cols;
            var cameFrom = new int[map.Cols * map.Rows];
            for (int i = 0; i < cameFrom.Length; i++) cameFrom[i] = -1;
            int start = sz * cols + sx, goal = gz * cols + gx;
            var queue = new Queue<int>();
            queue.Enqueue(start);
            cameFrom[start] = start;
            while (queue.Count > 0 && cameFrom[goal] < 0)
            {
                int cur = queue.Dequeue();
                int cx = cur % cols, cz = cur / cols;
                int ch = map.TileCenterHeightCm(cx, cz);
                foreach (var (dx, dz) in RefSteps)
                {
                    int nx = cx + dx, nz = cz + dz;
                    if (!map.InBounds(nx, nz)) continue;
                    int next = nz * cols + nx;
                    if (map.IsCliff(nx, nz)) continue;
                    if (next == goal ? map.IsSolid(nx, nz) : ReferenceBlocked(map, constructs, nx, nz, carrier, jumper, ignoreBuilt)) continue;
                    if (dx == 0 || dz == 0)
                    {
                        if (Math.Abs(ch - map.TileCenterHeightCm(nx, nz)) > TilePathfinder.WalkerMaxStepCm) continue;
                    }
                    else
                    {
                        int ox1 = cx + dx, oz1 = cz;
                        int ox2 = cx, oz2 = cz + dz;
                        if (ReferenceBlocked(map, constructs, ox1, oz1, carrier, jumper, ignoreBuilt) || map.IsCliff(ox1, oz1)) continue;
                        if (ReferenceBlocked(map, constructs, ox2, oz2, carrier, jumper, ignoreBuilt) || map.IsCliff(ox2, oz2)) continue;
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
                    queue.Enqueue(next);
                }
            }
            if (cameFrom[goal] < 0) return false;

            for (int cur = goal; cur != start; cur = cameFrom[cur])
                path.Add(((cur % cols + 0.5f) * tile, (cur / cols + 0.5f) * tile));
            path.Reverse();
            if (path.Count > 0) path[path.Count - 1] = (toX, toZ);
            else path.Add((toX, toZ));
            return true;
        }

        private static bool ReferenceBlocked(WorldMap map, ConstructField? constructs, int tx, int tz, bool carrier, bool jumper, bool ignoreBuilt) =>
            (constructs != null ? constructs.NavBlocked(tx, tz) : map.IsNavBlocked(tx, tz))
            || (!ignoreBuilt && constructs != null && constructs.Blocks(tx, tz, carrier, jumper));

        private static void AssertEquivalent(
            WorldMap map, float fromX, float fromZ, float toX, float toZ,
            TilePathfinder.Scratch? scratch, ConstructField? constructs,
            bool carrier, bool jumper, bool ignoreBuilt,
            List<(float X, float Z)> actual, List<(float X, float Z)> expected, string context)
        {
            // Seed both lists with stale data so Clear() behaviour is verified too.
            actual.Add((-999f, -999f));
            expected.Add((-999f, -999f));

            bool expOk = ReferenceFind(map, fromX, fromZ, toX, toZ, expected, constructs, carrier, jumper, ignoreBuilt);
            bool actOk = TilePathfinder.Find(map, fromX, fromZ, toX, toZ, actual, scratch, constructs, carrier, jumper, ignoreBuilt);

            Assert.True(expOk == actOk, $"{context}: bool mismatch (expected {expOk}, got {actOk})");
            Assert.Equal(expected.Count, actual.Count);
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.True(expected[i] == actual[i],
                    $"{context}: waypoint[{i}] mismatch (expected {expected[i]}, got {actual[i]})");
            }
        }

        private static WorldMap MakeSyntheticMap(Random rng, int cols, int rows, double buildingRate, double waterRate)
        {
            var tiles = new TileType[cols * rows];
            for (int i = 0; i < tiles.Length; i++)
            {
                double r = rng.NextDouble();
                if (r < buildingRate) tiles[i] = TileType.Building;
                else if (r < buildingRate + waterRate) tiles[i] = rng.Next(2) == 0 ? TileType.Water : TileType.DeepWater;
                else tiles[i] = TileType.Grass;
            }
            return new WorldMap
            {
                Id = $"synth_{cols}x{rows}",
                Name = $"Synth {cols}x{rows}",
                Cols = cols,
                Rows = rows,
                Tiles = tiles,
                TileDistrict = new byte[cols * rows],
                Bare = true,
            };
        }

        private static BuildingDef[] ConstructKinds()
        {
            var list = new List<BuildingDef>();
            foreach (var b in Db.Buildings) list.Add(b);
            return list.ToArray();
        }

        private static void PopulateRandomConstructs(Random rng, WorldMap map, ConstructField field, BuildingDef[] kinds, int count)
        {
            for (int i = 0; i < count; i++)
            {
                var def = kinds[rng.Next(kinds.Length)];
                int tx = rng.Next(map.Cols), tz = rng.Next(map.Rows);
                int rot = rng.Next(Math.Max(1, def.Rotations));
                field.Add(def, tx, tz, rot, def.Hp, 0);
            }
        }

        [Fact]
        public void Find_MatchesReference_OnSeededRandomMapsAndConstructs()
        {
            var kinds = ConstructKinds();
            var sharedScratch = new TilePathfinder.Scratch();
            var actual = new List<(float X, float Z)>();
            var expected = new List<(float X, float Z)>();

            // Include tiny edge-case grids, narrow corridors, and larger grids that trigger connected-component caching (>= 256 tiles).
            (int Cols, int Rows, double BuildRate, double WaterRate)[] shapes =
            {
                (1, 1, 0.0, 0.0),
                (1, 1, 1.0, 0.0),
                (2, 1, 0.0, 0.0),
                (1, 5, 0.2, 0.2),
                (5, 1, 0.2, 0.2),
                (8, 8, 0.15, 0.10),
                (12, 10, 0.25, 0.15),
                (16, 16, 0.30, 0.10),
                (24, 24, 0.18, 0.12),
                (36, 24, 0.12, 0.15),
                (40, 28, 0.22, 0.10),
            };

            const float tile = SimConstants.TileSize;
            for (int m = 0; m < shapes.Length; m++)
            {
                var shape = shapes[m];
                for (int trial = 0; trial < 3; trial++)
                {
                    int seed = 4200 + m * 100 + trial;
                    var rng = new Random(seed);
                    var map = MakeSyntheticMap(rng, shape.Cols, shape.Rows, shape.BuildRate, shape.WaterRate);

                    // Add a vertical barrier on larger grids to guarantee unreachable & tight-chokepoint queries.
                    if (shape.Cols >= 24 && shape.Rows >= 20)
                    {
                        int wallX = shape.Cols / 2;
                        for (int z = 0; z < shape.Rows; z++)
                            map.Tiles[z * shape.Cols + wallX] = TileType.Water;
                    }

                    var field = new ConstructField(map);
                    int constructCount = Math.Max(1, (shape.Cols * shape.Rows) / 10);
                    PopulateRandomConstructs(rng, map, field, kinds, constructCount);

                    for (int q = 0; q < 24; q++)
                    {
                        // Mix in-bounds, edge, out-of-bounds, same-tile, and adjacent coordinates.
                        int sx, sz, gx, gz;
                        if (q == 0)
                        {
                            sx = -1; sz = 0; gx = 0; gz = 0;
                        }
                        else if (q == 1)
                        {
                            sx = 0; sz = 0; gx = shape.Cols; gz = shape.Rows - 1;
                        }
                        else if (q == 2)
                        {
                            sx = rng.Next(shape.Cols); sz = rng.Next(shape.Rows);
                            gx = sx; gz = sz;
                        }
                        else if (q < 6)
                        {
                            sx = rng.Next(shape.Cols); sz = rng.Next(shape.Rows);
                            gx = Math.Clamp(sx + rng.Next(-1, 2), 0, shape.Cols - 1);
                            gz = Math.Clamp(sz + rng.Next(-1, 2), 0, shape.Rows - 1);
                        }
                        else
                        {
                            sx = rng.Next(shape.Cols); sz = rng.Next(shape.Rows);
                            gx = rng.Next(shape.Cols); gz = rng.Next(shape.Rows);
                        }

                        float fromX = (sx + (float)rng.NextDouble() * 0.9f + 0.05f) * tile;
                        float fromZ = (sz + (float)rng.NextDouble() * 0.9f + 0.05f) * tile;
                        float toX = (gx + (float)rng.NextDouble() * 0.9f + 0.05f) * tile;
                        float toZ = (gz + (float)rng.NextDouble() * 0.9f + 0.05f) * tile;

                        // Test all 8 (carrier, jumper, ignoreBuilt) combinations with both null and non-null constructs.
                        for (int flags = 0; flags < 8; flags++)
                        {
                            bool carrier = (flags & 1) != 0;
                            bool jumper = (flags & 2) != 0;
                            bool ignoreBuilt = (flags & 4) != 0;
                            var useConstructs = (q & 3) == 3 ? null : field;
                            var useScratch = (flags & 1) == 0 ? sharedScratch : null;

                            AssertEquivalent(map, fromX, fromZ, toX, toZ, useScratch, useConstructs, carrier, jumper, ignoreBuilt,
                                actual, expected, $"seed={seed} q={q} flags={flags} c={(useConstructs != null)}");
                        }

                        // Re-query the same tile pair with different fractional goal coordinates to verify PathCache keeps exact (toX, toZ).
                        float toX2 = (gx + (float)rng.NextDouble() * 0.9f + 0.05f) * tile;
                        float toZ2 = (gz + (float)rng.NextDouble() * 0.9f + 0.05f) * tile;
                        AssertEquivalent(map, fromX, fromZ, toX2, toZ2, sharedScratch, field, false, false, false,
                            actual, expected, $"seed={seed} q={q} cache-hit-exact-goal");

                        // Mutate constructs mid-stream to exercise cache invalidation.
                        if (q == 8)
                            PopulateRandomConstructs(rng, map, field, kinds, Math.Max(1, constructCount / 3));
                        else if (q == 14)
                        {
                            for (int r = 0; r < Math.Max(1, constructCount / 2); r++)
                                field.Remove(rng.Next(shape.Cols), rng.Next(shape.Rows));
                        }
                        else if (q == 20)
                            field.Clear();
                    }
                }
            }
        }

        [Fact]
        public void Find_MatchesReference_OnGeneratedIslandsWithConstructsAndBushes()
        {
            var kinds = ConstructKinds();
            var belt = Db.Building("belt_mk1");
            var wall = Db.Building("wall_stone");
            var gate = Db.Building("gate");
            var sharedScratch = new TilePathfinder.Scratch();
            var actual = new List<(float X, float Z)>();
            var expected = new List<(float X, float Z)>();

            var maps = new[]
            {
                WorldGenerator.Resolve(Db, "test_street", 1),
                WorldGenerator.Generate(Db, 1),
                WorldGenerator.Generate(Db, 2),
                LargeIslandGenerator.Generate(Db, 1),
                LargeIslandGenerator.Generate(Db, 2),
            };

            const float tile = SimConstants.TileSize;
            for (int m = 0; m < maps.Length; m++)
            {
                var map = maps[m];
                var rng = new Random(9000 + m);
                var field = new ConstructField(map);

                // Collect bush-only tiles so we explicitly cover/uncover bushes with belts.
                var bushTiles = new List<(int Tx, int Tz)>();
                for (int tz = 0; tz < map.Rows; tz++)
                    for (int tx = 0; tx < map.Cols; tx++)
                        if (map.IsBushOnlyBlocked(tx, tz)) bushTiles.Add((tx, tz));

                // Place random constructs + belts on some bushes.
                PopulateRandomConstructs(rng, map, field, kinds, 80);
                for (int i = 0; i < Math.Min(25, bushTiles.Count); i++)
                {
                    var (bx, bz) = bushTiles[rng.Next(bushTiles.Count)];
                    field.Add(belt, bx, bz, 0, belt.Hp, 0);
                }

                // Seal a 5x5 ring of walls + 1 gate around an interior tile near the Post Office.
                int cx = Math.Clamp((int)MathF.Floor(map.PostOffice.SpawnPadX / tile), 3, map.Cols - 4);
                int cz = Math.Clamp((int)MathF.Floor(map.PostOffice.SpawnPadZ / tile), 3, map.Rows - 4);
                for (int d = -2; d <= 2; d++)
                {
                    field.Add(d == 0 ? gate : wall, cx + d, cz - 2, 0, wall.Hp, 0);
                    field.Add(wall, cx + d, cz + 2, 0, wall.Hp, 0);
                    if (d > -2 && d < 2)
                    {
                        field.Add(wall, cx - 2, cz + d, 1, wall.Hp, 0);
                        field.Add(wall, cx + 2, cz + d, 1, wall.Hp, 0);
                    }
                }

                // Queries: into the walled ring (unreachable for normal raider, reachable for carrier/jumper/ignoreBuilt),
                // across the island (including across Large Island inlet if present), and across covered bush tiles.
                var queries = new List<(float Fx, float Fz, float Tx, float Tz)>
                {
                    (BuildRules.TileCentre(cx - 3), BuildRules.TileCentre(cz), BuildRules.TileCentre(cx), BuildRules.TileCentre(cz)),
                    (BuildRules.TileCentre(cx), BuildRules.TileCentre(cz), BuildRules.TileCentre(cx - 3), BuildRules.TileCentre(cz)),
                    (map.PostOffice.SpawnPadX, map.PostOffice.SpawnPadZ, BuildRules.TileCentre(cx + 3), BuildRules.TileCentre(cz + 3)),
                };
                if (map.Destinations.Count > 0)
                {
                    var first = map.Destinations[0];
                    var last = map.Destinations[map.Destinations.Count - 1];
                    queries.Add((map.PostOffice.SpawnPadX, map.PostOffice.SpawnPadZ, first.MailboxX, first.MailboxZ));
                    queries.Add((map.PostOffice.SpawnPadX, map.PostOffice.SpawnPadZ, last.MailboxX, last.MailboxZ));
                }
                for (int i = 0; i < 12; i++)
                {
                    queries.Add((
                        (rng.Next(map.Cols) + 0.35f) * tile, (rng.Next(map.Rows) + 0.65f) * tile,
                        (rng.Next(map.Cols) + 0.72f) * tile, (rng.Next(map.Rows) + 0.28f) * tile));
                }

                foreach (var (fx, fz, tx, tz) in queries)
                {
                    for (int flags = 0; flags < 8; flags++)
                    {
                        bool carrier = (flags & 1) != 0;
                        bool jumper = (flags & 2) != 0;
                        bool ignoreBuilt = (flags & 4) != 0;
                        AssertEquivalent(map, fx, fz, tx, tz, sharedScratch, field, carrier, jumper, ignoreBuilt,
                            actual, expected, $"map={map.Id} with-constructs flags={flags}");
                    }
                    AssertEquivalent(map, fx, fz, tx, tz, sharedScratch, null, false, false, false,
                        actual, expected, $"map={map.Id} null-constructs");
                }

                // Breach the ring wall and uncover bushes; re-run the walled-ring queries with the SAME scratch.
                field.Remove(cx, cz + 2);
                foreach (var (bx, bz) in bushTiles)
                    if (field.At(bx, bz)?.Def.Carries == true) field.Remove(bx, bz);

                for (int i = 0; i < 3; i++)
                {
                    var (fx, fz, tx, tz) = queries[i];
                    for (int flags = 0; flags < 8; flags++)
                    {
                        AssertEquivalent(map, fx, fz, tx, tz, sharedScratch, field, (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0,
                            actual, expected, $"map={map.Id} after-breach q={i} flags={flags}");
                    }
                }
            }
        }

        [Fact]
        public void Find_SeesConstructAndBushChangesBetweenCachedSearches()
        {
            var map = WorldGenerator.Generate(Db, 1);
            var field = new ConstructField(map);
            var scratch = new TilePathfinder.Scratch();
            var actual = new List<(float X, float Z)>();
            var expected = new List<(float X, float Z)>();

            var wall = Db.Building("wall_wood");
            var gate = Db.Building("gate");
            var belt = Db.Building("belt_mk1");

            // Find an open 5x5 patch (plus start tile 3 west of centre) on the map so we can build a sealed ring around its centre.
            int cx = -1, cz = -1;
            for (int tz = 3; tz < map.Rows - 3 && cx < 0; tz++)
            {
                for (int tx = 4; tx < map.Cols - 3; tx++)
                {
                    bool open = !map.IsNavBlocked(tx - 3, tz);
                    for (int dz = -2; dz <= 2 && open; dz++)
                        for (int dx = -2; dx <= 2 && open; dx++)
                            if (map.IsNavBlocked(tx + dx, tz + dz)) open = false;
                    if (open) { cx = tx; cz = tz; break; }
                }
            }
            Assert.True(cx >= 0, "expected an open 5x5 patch on Small Island #1");

            float startX = BuildRules.TileCentre(cx - 3), startZ = BuildRules.TileCentre(cz);
            float goalX = BuildRules.TileCentre(cx), goalZ = BuildRules.TileCentre(cz);

            // 1. Open ground: direct path cached in scratch.
            Assert.True(TilePathfinder.Find(map, startX, startZ, goalX, goalZ, actual, scratch, field));
            Assert.Equal(3, actual.Count);
            AssertEquivalent(map, startX, startZ, goalX, goalZ, scratch, field, false, false, false, actual, expected, "open");

            // 2. Place a single wall right in front of the goal: path must immediately route around it.
            field.Add(wall, cx - 1, cz, 1, wall.Hp, 0);
            Assert.True(TilePathfinder.Find(map, startX, startZ, goalX, goalZ, actual, scratch, field));
            Assert.DoesNotContain((BuildRules.TileCentre(cx - 1), BuildRules.TileCentre(cz)), actual);
            AssertEquivalent(map, startX, startZ, goalX, goalZ, scratch, field, false, false, false, actual, expected, "single-wall");

            // 3. Seal the entire ring around (cx, cz): normal raider and carrier are now blocked (populates component & path cache).
            for (int d = -1; d <= 1; d++)
            {
                field.Add(wall, cx + d, cz - 1, 0, wall.Hp, 0);
                field.Add(wall, cx + d, cz + 1, 0, wall.Hp, 0);
            }
            field.Add(wall, cx - 1, cz, 1, wall.Hp, 0);
            field.Add(wall, cx + 1, cz, 1, wall.Hp, 0);

            Assert.False(TilePathfinder.Find(map, startX, startZ, goalX, goalZ, actual, scratch, field, carrier: false, jumper: false));
            Assert.False(TilePathfinder.Find(map, startX, startZ, goalX, goalZ, actual, scratch, field, carrier: false, jumper: false));
            Assert.False(TilePathfinder.Find(map, startX, startZ, goalX, goalZ, actual, scratch, field, carrier: true, jumper: false));
            Assert.True(TilePathfinder.Find(map, startX, startZ, goalX, goalZ, actual, scratch, field, carrier: false, jumper: true));
            Assert.True(TilePathfinder.Find(map, startX, startZ, goalX, goalZ, actual, scratch, field, ignoreBuilt: true));

            // 4. Replace west wall with a gate: carrier now gets through while raider stays blocked.
            field.Add(gate, cx - 1, cz, 1, gate.Hp, 0);
            Assert.True(TilePathfinder.Find(map, startX, startZ, goalX, goalZ, actual, scratch, field, carrier: true, jumper: false));
            Assert.False(TilePathfinder.Find(map, startX, startZ, goalX, goalZ, actual, scratch, field, carrier: false, jumper: false));
            AssertEquivalent(map, startX, startZ, goalX, goalZ, scratch, field, true, false, false, actual, expected, "gate-carrier");
            AssertEquivalent(map, startX, startZ, goalX, goalZ, scratch, field, false, false, false, actual, expected, "gate-raider");

            // 5. Remove the gate: raider immediately sees the ring open again.
            field.Remove(cx - 1, cz);
            Assert.True(TilePathfinder.Find(map, startX, startZ, goalX, goalZ, actual, scratch, field, carrier: false, jumper: false));
            Assert.Equal(3, actual.Count);
            AssertEquivalent(map, startX, startZ, goalX, goalZ, scratch, field, false, false, false, actual, expected, "reopened");

            // 6. Rebuild wall and call Clear(): path immediately opens again.
            field.Add(wall, cx - 1, cz, 1, wall.Hp, 0);
            Assert.False(TilePathfinder.Find(map, startX, startZ, goalX, goalZ, actual, scratch, field));
            field.Clear();
            Assert.True(TilePathfinder.Find(map, startX, startZ, goalX, goalZ, actual, scratch, field));
            Assert.Equal(3, actual.Count);

            // 7. Bush covered and uncovered by a belt between cached searches.
            int btx = -1, btz = -1;
            for (int tz = 2; tz < map.Rows - 2 && btx < 0; tz++)
            {
                for (int tx = 2; tx < map.Cols - 2; tx++)
                {
                    if (map.IsBushOnlyBlocked(tx, tz) && !map.IsNavBlocked(tx - 1, tz) && !map.IsNavBlocked(tx + 1, tz))
                    {
                        btx = tx; btz = tz; break;
                    }
                }
            }
            Assert.True(btx >= 0, "expected a bush-only tile with open east/west neighbours");
            float bx0 = BuildRules.TileCentre(btx - 1), bx1 = BuildRules.TileCentre(btx + 1), bz = BuildRules.TileCentre(btz);
            AssertEquivalent(map, bx0, bz, bx1, bz, scratch, field, false, false, false, actual, expected, "bush-before-belt");
            Assert.DoesNotContain((BuildRules.TileCentre(btx), bz), actual);

            field.Add(belt, btx, btz, 0, belt.Hp, 0);
            AssertEquivalent(map, bx0, bz, bx1, bz, scratch, field, false, false, false, actual, expected, "bush-covered");
            Assert.Contains((BuildRules.TileCentre(btx), bz), actual);

            field.Remove(btx, btz);
            AssertEquivalent(map, bx0, bz, bx1, bz, scratch, field, false, false, false, actual, expected, "bush-uncovered");
            Assert.DoesNotContain((BuildRules.TileCentre(btx), bz), actual);
        }

        [Fact]
        public void Find_HandlesGenerationAndPathPoolWraparound()
        {
            // 1. Generation stamp wraparound (> ushort.MaxValue BFS calls without hitting the path cache).
            var small = MakeSyntheticMap(new Random(7), 6, 4, 0.0, 0.0);
            var scratch = new TilePathfinder.Scratch();
            var path = new List<(float X, float Z)>();
            var expected = new List<(float X, float Z)>();
            float x0 = BuildRules.TileCentre(0), z0 = BuildRules.TileCentre(0);
            float x1 = BuildRules.TileCentre(5), z1 = BuildRules.TileCentre(3);
            Assert.True(ReferenceFind(small, x0, z0, x1, z1, expected));
            for (int i = 0; i <= ushort.MaxValue + 8; i++)
            {
                bool ok = TilePathfinder.Find(small, x0, z0, x1, z1, path, scratch);
                Assert.True(ok);
                if (i == 0 || i == ushort.MaxValue || i == ushort.MaxValue + 1 || i == ushort.MaxValue + 8)
                    Assert.Equal(expected, path);
            }

            // 2. PathPool epoch wraparound (> PathPoolCapacity cached waypoints stored in one Scratch).
            var big = WorldGenerator.Generate(Db, 1);
            var bigField = new ConstructField(big);
            var bigScratch = new TilePathfinder.Scratch();
            var rng = new Random(12345);
            var walkable = new List<(int Tx, int Tz)>();
            for (int tz = 0; tz < big.Rows; tz++)
                for (int tx = 0; tx < big.Cols; tx++)
                    if (!big.IsNavBlocked(tx, tz)) walkable.Add((tx, tz));
            int totalStored = 0;
            for (int i = 0; i < 600; i++)
            {
                var from = walkable[rng.Next(walkable.Count)];
                var to = walkable[rng.Next(walkable.Count)];
                float fx = BuildRules.TileCentre(from.Tx);
                float fz = BuildRules.TileCentre(from.Tz);
                float tx = BuildRules.TileCentre(to.Tx);
                float tz = BuildRules.TileCentre(to.Tz);
                bool ok = TilePathfinder.Find(big, fx, fz, tx, tz, path, bigScratch, bigField);
                if (ok) totalStored += Math.Max(0, path.Count - 1);
                if (i % 25 == 0 || totalStored > 17000)
                {
                    AssertEquivalent(big, fx, fz, tx, tz, bigScratch, bigField, false, false, false, path, expected, $"wraparound i={i}");
                    if (totalStored > 17000 && i > 400) break;
                }
            }
            Assert.True(totalStored > 16384, $"expected PathPool wraparound (stored {totalStored})");
        }

        [Collection(ZeroAllocationCollection.Name)]
        public class ZeroAllocation
        {
            [Fact]
            public void Find_WithReusableScratch_AllocatesZeroBytes()
            {
                var map = LargeIslandGenerator.Generate(Db, 1);
                var field = new ConstructField(map);
                var wall = Db.Building("wall_stone");
                var scratch = new TilePathfinder.Scratch();
                var path = new List<(float X, float Z)>(512);

                // Pick an open patch reachable from the Post Office so we can seal a 3x3 ring around its centre.
                int cx = -1, cz = -1;
                for (int tz = 4; tz < map.Rows - 4 && cx < 0; tz++)
                {
                    for (int tx = 6; tx < map.Cols - 4; tx++)
                    {
                        bool open = true;
                        for (int dz = -2; dz <= 2 && open; dz++)
                            for (int dx = -4; dx <= 2 && open; dx++)
                                if (map.IsNavBlocked(tx + dx, tz + dz)) open = false;
                        if (open && TilePathfinder.Find(map, BuildRules.TileCentre(tx - 3), BuildRules.TileCentre(tz), map.PostOffice.SpawnPadX, map.PostOffice.SpawnPadZ, path, scratch))
                        {
                            cx = tx; cz = tz; break;
                        }
                    }
                }
                Assert.True(cx >= 0, "expected an open reachable patch on Large Island #1");

                for (int d = -1; d <= 1; d++)
                {
                    field.Add(wall, cx + d, cz - 1, 0, wall.Hp, 0);
                    field.Add(wall, cx + d, cz + 1, 0, wall.Hp, 0);
                }
                field.Add(wall, cx - 1, cz, 1, wall.Hp, 0);
                field.Add(wall, cx + 1, cz, 1, wall.Hp, 0);

                float outX = BuildRules.TileCentre(cx - 3), outZ = BuildRules.TileCentre(cz);
                float inX = BuildRules.TileCentre(cx), inZ = BuildRules.TileCentre(cz);
                float farX = map.PostOffice.SpawnPadX, farZ = map.PostOffice.SpawnPadZ;

                // Warm up all buffers (CameFrom, Visited, Queue, PathCache, PathPool, Components[1] & Components[0]).
                Assert.False(TilePathfinder.Find(map, outX, outZ, inX, inZ, path, scratch, field));
                Assert.True(TilePathfinder.Find(map, outX, outZ, farX, farZ, path, scratch, field));
                Assert.True(TilePathfinder.Find(map, outX, outZ, inX, inZ, path, scratch, field, ignoreBuilt: true));

                // Remove and re-add one wall before measuring so component slot is invalidated and must rebuild inside the measured block.
                field.Remove(cx + 1, cz);
                field.Add(wall, cx + 1, cz, 1, wall.Hp, 0);

                long before = GC.GetAllocatedBytesForCurrentThread();
                // 1. Unreachable cache miss -> full BFS + BuildComponents (must reuse preallocated arrays).
                Assert.False(TilePathfinder.Find(map, outX, outZ, inX, inZ, path, scratch, field));
                // 2. Unreachable cache hit & component rejection on distinct start tile.
                Assert.False(TilePathfinder.Find(map, outX, outZ, inX, inZ, path, scratch, field));
                Assert.False(TilePathfinder.Find(map, BuildRules.TileCentre(cx - 4), outZ, inX, inZ, path, scratch, field));
                // 3. Reachable cache misses and hits across distinct start tiles.
                for (int i = 0; i < 16; i++)
                {
                    float sx = BuildRules.TileCentre(cx - 3 - (i & 1));
                    Assert.True(TilePathfinder.Find(map, sx, outZ, farX, farZ, path, scratch, field));
                    Assert.True(TilePathfinder.Find(map, sx, outZ, inX, inZ, path, scratch, field, ignoreBuilt: true));
                }
                long after = GC.GetAllocatedBytesForCurrentThread();
                Assert.Equal(0L, after - before);
            }
        }
    }
}
