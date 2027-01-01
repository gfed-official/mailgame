using System.Collections.Generic;
using Godot;
using PerformativeMail.Client.Meta;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// What lies around the playable map in the concept video: the town sits on an island of rolling
    /// grass and cliffs above the sea, with a harbour dock of crates, mail trucks and boats, a
    /// conveyor climbing to a wooden tower, and a spiked palisade with a gate and watch towers
    /// where the street leaves town. None of it can be walked on. A generated town's island is the
    /// sim's (<see cref="IslandTerrain"/>): its heights, its coast, its biomes and the bay under the
    /// town's beach, where the harbour lies; the test street keeps the island drawn for it.
    /// </summary>
    public static class IslandView
    {
        public const float SeaLevel = -3.5f;
        private const float DockTop = -2.6f;
        private const float Step = 4f;
        private const float Tile = SimConstants.TileSize;
        private const float TruckGroundOffset = -0.006f;
        private const float MotorboatWaterlineOffset = -0.26f;

        private static readonly Vector2 Harbour = new Vector2(-40f, 36f);

        private static float Fbm(float x, float z)
        {
            float sum = 0f, amplitude = 0.5f;
            var p = new Vector3(x, 0.37f, z);
            for (int i = 0; i < 4; i++)
            {
                sum += amplitude * MeshKit.Noise3(p);
                p = p * 2.03f + new Vector3(17f, 0f, 9f);
                amplitude *= 0.5f;
            }
            return sum;
        }

        /// <summary>How far a point is outside the map's rectangle (0 inside).</summary>
        private static float Outside(WorldMap map, float x, float z)
        {
            float dx = Mathf.Max(0f, Mathf.Max(-x, x - map.WidthM)), dz = Mathf.Max(0f, Mathf.Max(-z, z - map.DepthM));
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>The street an edge point continues: the road runs on past the map to the harbour and out of the gate.</summary>
        private static float RoadWeight(WorldMap map, float x, float z)
        {
            float best = 0f;
            foreach (var street in map.Streets)
            {
                var r = street.Rect;
                // Only a street that leaves the map runs on past it (a back street of a generated town ends in town).
                if (r.W < r.H || (r.X > 0 && r.X + r.W < map.Cols)) continue;
                float z0 = r.Y * Tile, z1 = (r.Y + r.H) * Tile;
                float off = Mathf.Max(0f, Mathf.Max(z0 - z, z - z1));
                best = Mathf.Max(best, 1f - Mathf.SmoothStep(1.5f, 6f, off));
            }
            return best;
        }

        /// <summary>The water of the map's own harbour basin (doc 02 §3.2), a little under the quay: boats float on it.</summary>
        public const float BasinLevel = -0.45f;

        /// <summary>
        /// The map's water — along its south edge, and a Large Island's inlet through it: a stone quay wherever the land
        /// meets it, sand under the shallow water and a darker bed under the deep, a sea wall where it meets the map's
        /// edge, and the water over them (design choice 111).
        /// </summary>
        public static void Basin(Node3D parent, WorldMap map)
        {
            if (!map.HasWater) return;
            var sand = MeshKit.Mat(new Color("b9a57a"), MeshKit.MatteRough);
            var deep = MeshKit.Mat(new Color("3c5560"), MeshKit.MatteRough);
            var stone = Shaders.StoneMasonry(new Color("c4c0b6"), wet: true, desaturate: 0.20f, tile: 2.0f);
            var cap = Shaders.StoneMasonry(new Color("d6d2c8"), wet: false, desaturate: 0.45f, tile: 2.2f);
            int top = map.Rows, left = map.Cols, right = 0;
            // The bed a run of a row at a time.
            for (int tz = 0; tz < map.Rows; tz++)
                for (int tx = 0; tx < map.Cols;)
                {
                    bool shallow = map.IsShallowWater(tx, tz);
                    int end = tx + 1;
                    while (end < map.Cols && map.IsShallowWater(end, tz) == shallow && map.IsWater(end, tz) == map.IsWater(tx, tz)) end++;
                    if (map.IsWater(tx, tz))
                    {
                        parent.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3((end - tx) * Tile, 0.2f, Tile)), shallow ? sand : deep,
                            new Vector3((tx + end) * 0.5f * Tile, shallow ? -1.5f : -3.2f, (tz + 0.5f) * Tile)));
                        top = Mathf.Min(top, tz);
                        left = Mathf.Min(left, tx);
                        right = Mathf.Max(right, end);
                    }
                    tx = end;
                }
            // The quay along the land, its coping following the actual land-side terrain height cleanly
            // (and extending downward well below BasinLevel), offset +0.02 m seaward of WorldView's bluff
            // skirt so elevated shores never float coping, clip into bluffs, or z-fight (ADR-0019: 2 static meshes).
            var quayBuilder = new MeshBuilder();
            var copingBuilder = new MeshBuilder();
            bool hasQuay = false;

            for (int tz = 0; tz <= map.Rows; tz++)
                for (int tx = 0; tx < map.Cols;)
                {
                    int side = Shore(map, tx, tz - 1, tx, tz);
                    int end = tx + 1;
                    while (end < map.Cols && Shore(map, end, tz - 1, end, tz) == side) end++;
                    if (side != 0)
                    {
                        float zLine = tz * Tile;
                        var outDir = new Vector3(0f, 0f, side);
                        if (map.Relief == null)
                        {
                            EmitQuaySegment(quayBuilder, copingBuilder,
                                new Vector3(tx * Tile, 0f, zLine), new Vector3(end * Tile, 0f, zLine),
                                outDir, zAxisOffset: false, capStart: true, capEnd: true);
                        }
                        else
                        {
                            for (int segStart = tx; segStart < end;)
                            {
                                float h0 = map.HeightAt(segStart * Tile, zLine);
                                float h1 = map.HeightAt((segStart + 1) * Tile, zLine);
                                int segEnd = segStart + 1;
                                if (Mathf.IsEqualApprox(h0, h1))
                                {
                                    while (segEnd < end && Mathf.IsEqualApprox(map.HeightAt((segEnd + 1) * Tile, zLine), h0))
                                        segEnd++;
                                    h1 = h0;
                                }
                                EmitQuaySegment(quayBuilder, copingBuilder,
                                    new Vector3(segStart * Tile, h0, zLine), new Vector3(segEnd * Tile, h1, zLine),
                                    outDir, zAxisOffset: false, capStart: segStart == tx, capEnd: segEnd == end);
                                segStart = segEnd;
                            }
                        }
                        hasQuay = true;
                    }
                    tx = end;
                }
            for (int tx = 0; tx <= map.Cols; tx++)
                for (int tz = 0; tz < map.Rows;)
                {
                    int side = Shore(map, tx - 1, tz, tx, tz);
                    int end = tz + 1;
                    while (end < map.Rows && Shore(map, tx - 1, end, tx, end) == side) end++;
                    if (side != 0)
                    {
                        float xLine = tx * Tile;
                        var outDir = new Vector3(side, 0f, 0f);
                        if (map.Relief == null)
                        {
                            EmitQuaySegment(quayBuilder, copingBuilder,
                                new Vector3(xLine, 0f, tz * Tile), new Vector3(xLine, 0f, end * Tile),
                                outDir, zAxisOffset: true, capStart: true, capEnd: true);
                        }
                        else
                        {
                            for (int segStart = tz; segStart < end;)
                            {
                                float h0 = map.HeightAt(xLine, segStart * Tile);
                                float h1 = map.HeightAt(xLine, (segStart + 1) * Tile);
                                int segEnd = segStart + 1;
                                if (Mathf.IsEqualApprox(h0, h1))
                                {
                                    while (segEnd < end && Mathf.IsEqualApprox(map.HeightAt(xLine, (segEnd + 1) * Tile), h0))
                                        segEnd++;
                                    h1 = h0;
                                }
                                EmitQuaySegment(quayBuilder, copingBuilder,
                                    new Vector3(xLine, h0, segStart * Tile), new Vector3(xLine, h1, segEnd * Tile),
                                    outDir, zAxisOffset: true, capStart: segStart == tz, capEnd: segEnd == end);
                                segStart = segEnd;
                            }
                        }
                        hasQuay = true;
                    }
                    tz = end;
                }

            if (hasQuay)
            {
                parent.AddChild(MeshKit.Instance(quayBuilder.Build(), stone, Vector3.Zero, name: "Quay"));
                parent.AddChild(MeshKit.Instance(copingBuilder.Build(), cap, Vector3.Zero, name: "QuayCoping"));
            }
            // Where the water meets the map's edge: a sea wall the basin is closed by — only on flat maps or
            // where dry land lies immediately outside the edge (never across open ocean on an irregular coastline).
            float sea = SeaLevelOf(map);
            bool NeedsSeaWall(float outX, float outZ) => map.Relief == null || Height(map, outX, outZ) > sea + 0.15f;
            for (int tx = 0; tx < map.Cols; tx++)
            {
                float cx = (tx + 0.5f) * Tile;
                if (map.IsWater(tx, map.Rows - 1) && NeedsSeaWall(cx, map.DepthM + Tile * 0.5f))
                    parent.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(Tile + 0.02f, 4f, 0.6f)), stone, new Vector3(cx, -1.4f, map.DepthM + 0.3f)));
                if (map.IsWater(tx, 0) && NeedsSeaWall(cx, -Tile * 0.5f))
                    parent.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(Tile + 0.02f, 4f, 0.6f)), stone, new Vector3(cx, -1.4f, -0.3f)));
            }
            for (int tz = 0; tz < map.Rows; tz++)
            {
                float cz = (tz + 0.5f) * Tile;
                if (map.IsWater(0, tz) && NeedsSeaWall(-Tile * 0.5f, cz))
                    parent.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.6f, 4f, Tile + 0.02f)), stone, new Vector3(-0.3f, -1.4f, cz)));
                if (map.IsWater(map.Cols - 1, tz) && NeedsSeaWall(map.WidthM + Tile * 0.5f, cz))
                    parent.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.6f, 4f, Tile + 0.02f)), stone, new Vector3(map.WidthM + 0.3f, -1.4f, cz)));
            }
            // One sheet of water over all of it, under the ground (which covers it where there is land).
            float x0 = left * Tile, x1 = right * Tile, z0 = top * Tile;
            parent.AddChild(new MeshInstance3D
            {
                Name = "BasinWater",
                Mesh = new PlaneMesh { Size = new Vector2(x1 - x0, map.DepthM - z0) },
                MaterialOverride = Shaders.Water(),
                Position = new Vector3((x0 + x1) * 0.5f, BasinLevel, (z0 + map.DepthM) * 0.5f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }

        /// <summary>
        /// Between two side-by-side tiles (a above or west of b): +1 if a is land and b water (the quay stands on b's side),
        /// −1 if a is water and b land, 0 if neither; off the map counts as neither.
        /// </summary>
        private static int Shore(WorldMap map, int ax, int az, int bx, int bz)
        {
            if (!map.InBounds(ax, az) || !map.InBounds(bx, bz)) return 0;
            bool aw = map.IsWater(ax, az), bw = map.IsWater(bx, bz);
            return aw == bw ? 0 : aw ? -1 : 1;
        }

        private static void EmitQuaySegment(
            MeshBuilder quayBuilder, MeshBuilder copingBuilder,
            Vector3 p0, Vector3 p1, Vector3 outDir,
            bool zAxisOffset, bool capStart, bool capEnd)
        {
            var prof = BuildingSeating.ComputeQuayProfile(p0.Y, p1.Y, BasinLevel, zAxisOffset);
            var alongVec = new Vector3(p1.X - p0.X, 0f, p1.Z - p0.Z);
            if (alongVec.LengthSquared() < 1e-6f) return;
            var along = alongVec.Normalized();

            var slopeEdge = new Vector3(p1.X - p0.X, prof.CopingTop1 - prof.CopingTop0, p1.Z - p0.Z);
            var topN = outDir.Cross(slopeEdge);
            if (topN.Y < 0f) topN = -topN;
            topN = topN.LengthSquared() > 1e-8f ? topN.Normalized() : Vector3.Up;

            // Quay retaining wall: offset +0.02..+0.50 m seaward so its landward face never z-fights with WorldView's bluff skirt at 0.00 m.
            var wi0 = new Vector3(p0.X, prof.WallTop0, p0.Z) + outDir * 0.02f;
            var wi1 = new Vector3(p1.X, prof.WallTop1, p1.Z) + outDir * 0.02f;
            var wo0 = new Vector3(p0.X, prof.WallTop0, p0.Z) + outDir * 0.50f;
            var wo1 = new Vector3(p1.X, prof.WallTop1, p1.Z) + outDir * 0.50f;
            var bi0 = new Vector3(wi0.X, prof.WallBottom, wi0.Z);
            var bi1 = new Vector3(wi1.X, prof.WallBottom, wi1.Z);
            var bo0 = new Vector3(wo0.X, prof.WallBottom, wo0.Z);
            var bo1 = new Vector3(wo1.X, prof.WallBottom, wo1.Z);

            AddQuayQuad(quayBuilder, wo0, wo1, bo1, bo0, outDir);
            AddQuayQuad(quayBuilder, wi1, wi0, bi0, bi1, -outDir);
            AddQuayQuad(quayBuilder, wi0, wi1, wo1, wo0, topN);
            if (capStart) AddQuayQuad(quayBuilder, wo0, wi0, bi0, bo0, -along);
            if (capEnd) AddQuayQuad(quayBuilder, wi1, wo1, bo1, bi1, along);

            // Quay coping: -0.02..+0.60 m across the shore edge, flush with land-side terrain height and overlapping the quay wall.
            var ci0 = new Vector3(p0.X, prof.CopingTop0, p0.Z) - outDir * 0.02f;
            var ci1 = new Vector3(p1.X, prof.CopingTop1, p1.Z) - outDir * 0.02f;
            var co0 = new Vector3(p0.X, prof.CopingTop0, p0.Z) + outDir * 0.60f;
            var co1 = new Vector3(p1.X, prof.CopingTop1, p1.Z) + outDir * 0.60f;
            var di0 = new Vector3(ci0.X, prof.CopingBottom0, ci0.Z);
            var di1 = new Vector3(ci1.X, prof.CopingBottom1, ci1.Z);
            var do0 = new Vector3(co0.X, prof.CopingBottom0, co0.Z);
            var do1 = new Vector3(co1.X, prof.CopingBottom1, co1.Z);

            AddQuayQuad(copingBuilder, ci0, ci1, co1, co0, topN);
            AddQuayQuad(copingBuilder, co0, co1, do1, do0, outDir);
            AddQuayQuad(copingBuilder, ci1, ci0, di0, di1, -outDir);
            AddQuayQuad(copingBuilder, do0, do1, di1, di0, -topN);
            if (capStart) AddQuayQuad(copingBuilder, co0, ci0, di0, do0, -along);
            if (capEnd) AddQuayQuad(copingBuilder, ci1, co1, do1, di1, along);
        }

        private static void AddQuayQuad(MeshBuilder b, Vector3 a, Vector3 bPt, Vector3 c, Vector3 d, Vector3 normal)
        {
            int i0 = b.Add(a, normal, new Vector2(a.X + a.Z, a.Y));
            int i1 = b.Add(bPt, normal, new Vector2(bPt.X + bPt.Z, bPt.Y));
            int i2 = b.Add(c, normal, new Vector2(c.X + c.Z, c.Y));
            int i3 = b.Add(d, normal, new Vector2(d.X + d.Z, d.Y));
            b.Quad(i0, i1, i2, i3);
        }

        /// <summary>Where the sea stands: under a generated town by the island's level, else the test street's.</summary>
        public static float SeaLevelOf(WorldMap map) => map.Terrain != null ? -IslandTerrain.TownLevelCm / 100f : SeaLevel;

        /// <summary>True if the map boundary at clamped <c>(edgeX, edgeZ)</c> touches any non-water playable tile.</summary>
        private static bool BorderHasLand(WorldMap map, float edgeX, float edgeZ)
        {
            if (map.Cols <= 0 || map.Rows <= 0) return false;
            float fx = edgeX / Tile, fz = edgeZ / Tile;
            int tx0 = Mathf.Clamp(Mathf.FloorToInt(fx - 1e-3f), 0, map.Cols - 1);
            int tx1 = Mathf.Clamp(Mathf.FloorToInt(fx + 1e-3f), 0, map.Cols - 1);
            int tz0 = Mathf.Clamp(Mathf.FloorToInt(fz - 1e-3f), 0, map.Rows - 1);
            int tz1 = Mathf.Clamp(Mathf.FloorToInt(fz + 1e-3f), 0, map.Rows - 1);
            for (int tz = tz0; tz <= tz1; tz++)
                for (int tx = tx0; tx <= tx1; tx++)
                    if (!map.IsWater(tx, tz)) return true;
            return false;
        }

        /// <summary>
        /// Height of the island's ground. Inside the playable map bounds it returns <see cref="WorldMap.HeightAt"/>;
        /// outside, it blends smoothly from the playable boundary elevation and outbound roads into the surrounding island.
        /// </summary>
        public static float Height(WorldMap map, float x, float z)
        {
            float d = Outside(map, x, z);
            if (d <= 0f) return map.HeightAt(x, z);

            float edgeX = Mathf.Clamp(x, 0f, map.WidthM);
            float edgeZ = Mathf.Clamp(z, 0f, map.DepthM);
            bool landEdge = BorderHasLand(map, edgeX, edgeZ);
            float edgeY = landEdge ? map.HeightAt(edgeX, edgeZ) : 0f;

            if (map.Terrain is IslandTerrain island)
            {
                float ground = island.MetresAboveTown(x, z);
                if (!landEdge) return ground;
                // Outbound streets leave at the exact map-edge elevation, then grade smoothly into the island.
                float off = x < 0f ? -x : x > map.WidthM ? x - map.WidthM : 0f;
                if (off > 0f) ground = Mathf.Lerp(ground, edgeY, RoadWeight(map, x, z) * (1f - Mathf.SmoothStep(30f, 60f, off)));
                // Smoothly blend any sub-tile step between WorldView's corner mesh and IslandTerrain's tile centres.
                float border = 1f - Mathf.SmoothStep(0f, 10f, d);
                return Mathf.Lerp(ground, edgeY, border);
            }
            float cx = map.WidthM * 0.5f, cz = map.DepthM * 0.5f;
            float ex = (x - cx) / (cx + 72f), ez = (z - cz) / (cz + 62f);
            float r = Mathf.Sqrt(ex * ex + ez * ez) + (Fbm(x * 0.021f, z * 0.021f) - 0.5f) * 0.28f;

            // Rolling ground that rises away from town, most of all to the north.
            float h = edgeY + Mathf.SmoothStep(5f, 32f, d) * (Fbm(x * 0.034f + 5f, z * 0.034f) * 10f - 2.4f);
            h += Mathf.SmoothStep(10f, 44f, -z) * 4.5f;
            h = Mathf.Max(h, edgeY - 0.4f);

            // The road west drops to the dock; the road east leaves level through the gate.
            float road = RoadWeight(map, x, z);
            if (x < 0f) h = Mathf.Lerp(h, Mathf.Lerp(edgeY, DockTop, Mathf.SmoothStep(3f, 24f, -x)), road * (1f - Mathf.SmoothStep(26f, 34f, -x)));
            else if (x > map.WidthM) h = Mathf.Lerp(h, edgeY, road * (1f - Mathf.SmoothStep(20f, 40f, x - map.WidthM)));

            // The harbour bay, then the cliffs all round.
            float bay = 1f - Mathf.SmoothStep(15f, 30f, new Vector2(x, z).DistanceTo(Harbour));
            h = Mathf.Lerp(h, -6f, bay);
            return Mathf.Lerp(h, -8f, Mathf.SmoothStep(0.84f, 0.97f, r));
        }

        /// <returns>Lights for the night: the torches at the gate.</returns>
        public static List<Vector3> Build(Node3D parent, MeshBatch batch, WorldMap map, ShaderMaterial ground)
        {
            parent.AddChild(new MeshInstance3D { Name = "Terrain", Mesh = Terrain(map), MaterialOverride = ground });
            parent.AddChild(new MeshInstance3D
            {
                Name = "Sea",
                Mesh = new PlaneMesh { Size = new Vector2(2400f, 2400f) },
                MaterialOverride = Shaders.Water(),
                Position = new Vector3(map.WidthM * 0.5f, SeaLevelOf(map), map.DepthM * 0.5f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            Islets(batch, map);
            if (map.Terrain is IslandTerrain island) IslandGreenery(batch, map, island);
            else Greenery(batch, map);
            Hedges(batch, map);
            if (map.Terrain != null)
            {
                // The harbour in the bay under the town's beach, its deck level with the shore.
                float sea = SeaLevelOf(map);
                Dock(parent, batch, map, new Vector2(map.WidthM * 0.3f, map.DepthM + 14f), sea + 0.9f, sea, tower: false);
            }
            else Dock(parent, batch, map, Harbour, DockTop, SeaLevel, tower: true);
            WestVergeCar(parent, map);
            return Palisade(batch, map);
        }

        private static float[] BuildAxisCoords(float minVal, float maxVal, float edge0, float edge1)
        {
            var coords = new List<float>();
            int i0 = Mathf.FloorToInt(minVal / Step), i1 = Mathf.CeilToInt(maxVal / Step);
            for (int i = i0; i <= i1; i++) coords.Add(i * Step);
            void Ensure(float v)
            {
                for (int k = 0; k < coords.Count; k++)
                    if (Mathf.Abs(coords[k] - v) < 0.01f) return;
                coords.Add(v);
            }
            Ensure(edge0);
            Ensure(edge1);
            coords.Sort();
            return coords.ToArray();
        }

        /// <summary>
        /// Vertex elevation for <see cref="Terrain"/>: matches <see cref="WorldMap.HeightAt"/> on land boundaries
        /// and keeps water boundaries underwater so the surrounding seabed never pokes up at the map edge.
        /// </summary>
        private static float TerrainVertexY(WorldMap map, float x, float z)
        {
            if (Outside(map, x, z) <= 0f)
            {
                if (BorderHasLand(map, x, z)) return map.HeightAt(x, z);
                return map.Terrain is IslandTerrain island ? island.MetresAboveTown(x, z) : SeaLevelOf(map) - 2f;
            }
            return Height(map, x, z);
        }

        private static Mesh Terrain(WorldMap map)
        {
            var b = new MeshBuilder();
            // The whole of a generated island (the town's site is searched for, so not always in
            // its middle); round the test street what the camera can see.
            IslandCentre(map, out float cx, out float cz);
            float rx = 176f, rz = 136f;
            if (map.Terrain is IslandTerrain island) { rx = island.Cols * Tile * 0.5f; rz = island.Rows * Tile * 0.5f; }
            float[] xs = BuildAxisCoords(cx - rx, cx + rx, 0f, map.WidthM);
            float[] zs = BuildAxisCoords(cz - rz, cz + rz, 0f, map.DepthM);
            var index = new int[xs.Length, zs.Length];
            for (int i = 0; i < xs.Length; i++)
                for (int j = 0; j < zs.Length; j++)
                    index[i, j] = b.Add(new Vector3(xs[i], TerrainVertexY(map, xs[i], zs[j]), zs[j]), Vector3.Up);

            const float Eps = 0.01f;
            for (int i = 0; i < xs.Length - 1; i++)
            {
                float xa = xs[i], xb = xs[i + 1], mx = (xa + xb) * 0.5f;
                for (int j = 0; j < zs.Length - 1; j++)
                {
                    float za = zs[j], zb = zs[j + 1], mz = (za + zb) * 0.5f;
                    // The map's own ground is drawn by WorldView's chunked terrain mesh; IslandView starts at its edge.
                    if (mx > 0f && mx < map.WidthM && mz > 0f && mz < map.DepthM) continue;

                    int v00 = index[i, j], v10 = index[i + 1, j], v11 = index[i + 1, j + 1], v01 = index[i, j + 1];

                    // Watertight 2 m stitch along map land edges so 4 m IslandView quads match WorldView's 2 m border vertices
                    // with zero T-junction cracks or vertical tears.
                    bool onNorthBorder = Mathf.Abs(zb) < Eps && xa >= -Eps && xb <= map.WidthM + Eps && (xb - xa) > Tile + Eps;
                    bool onSouthBorder = Mathf.Abs(za - map.DepthM) < Eps && xa >= -Eps && xb <= map.WidthM + Eps && (xb - xa) > Tile + Eps;
                    bool onWestBorder = Mathf.Abs(xb) < Eps && za >= -Eps && zb <= map.DepthM + Eps && (zb - za) > Tile + Eps;
                    bool onEastBorder = Mathf.Abs(xa - map.WidthM) < Eps && za >= -Eps && zb <= map.DepthM + Eps && (zb - za) > Tile + Eps;

                    if (onNorthBorder && BorderHasLand(map, mx, zb))
                    {
                        int vm = b.Add(new Vector3(mx, TerrainVertexY(map, mx, zb), zb), Vector3.Up);
                        b.Tri(v00, v10, vm);
                        b.Tri(v10, v11, vm);
                        b.Tri(vm, v01, v00);
                    }
                    else if (onSouthBorder && BorderHasLand(map, mx, za))
                    {
                        int vm = b.Add(new Vector3(mx, TerrainVertexY(map, mx, za), za), Vector3.Up);
                        b.Tri(v00, vm, v01);
                        b.Tri(vm, v10, v11);
                        b.Tri(vm, v11, v01);
                    }
                    else if (onWestBorder && BorderHasLand(map, xb, mz))
                    {
                        int vm = b.Add(new Vector3(xb, TerrainVertexY(map, xb, mz), mz), Vector3.Up);
                        b.Tri(v00, v10, vm);
                        b.Tri(vm, v11, v01);
                        b.Tri(v00, vm, v01);
                    }
                    else if (onEastBorder && BorderHasLand(map, xa, mz))
                    {
                        int vm = b.Add(new Vector3(xa, TerrainVertexY(map, xa, mz), mz), Vector3.Up);
                        b.Tri(v00, v10, vm);
                        b.Tri(v10, v11, vm);
                        b.Tri(vm, v11, v01);
                    }
                    else
                    {
                        b.Quad(v00, v10, v11, v01);
                    }
                }
            }
            b.SmoothNormals();
            return b.Build();
        }

        private static void Islets(MeshBatch batch, WorldMap map)
        {
            var rock = MeshKit.Mat(new Color("4f4a63"), MeshKit.MatteRough);
            var mesh = MeshKit.Blob(1f, 0.22f, 1.4f, 41, new Vector3(1f, 0.5f, 1f), 10);
            IslandCentre(map, out float cx, out float cz);
            var centre = new Vector3(cx, SeaLevel, cz);
            // Out past the island's coast: a Large Island is 1000 m across, not 600.
            float reach = map.Terrain is IslandTerrain t ? t.Cols / (float)IslandTerrain.Size : 1f;
            (float Angle, float Distance, float Size)[] islets = { (0.5f, 330f, 60f), (1.9f, 420f, 90f), (2.8f, 300f, 45f), (4.1f, 380f, 70f), (5.3f, 460f, 110f) };
            foreach (var (angle, distance, size) in islets)
                batch.Add(mesh, rock, new Transform3D(Basis.Identity.Scaled(new Vector3(size, size * 0.5f, size * 0.8f)), centre + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * distance * reach));
        }

        /// <summary>
        /// No rocks this near past the town's hedge (the f40acb7 playtest: the boulders over the hedge by the yard
        /// look like the town's own, which a Pickaxe mines, and cannot be reached). Trees and bushes stay.
        /// </summary>
        private const float RocksOff = 15f;

        private static void Greenery(MeshBatch batch, WorldMap map)
        {
            const float cell = 7f;
            float cx = map.WidthM * 0.5f, cz = map.DepthM * 0.5f;
            for (float gz = cz - 130f; gz < cz + 130f; gz += cell)
            {
                for (float gx = cx - 170f; gx < cx + 170f; gx += cell)
                {
                    var seed = new Vector3(gx * 0.713f, 3.1f, gz * 0.531f);
                    float x = gx + (MeshKit.Noise3(seed) - 0.5f) * cell * 1.6f, z = gz + (MeshKit.Noise3(seed + new Vector3(9f, 0f, 0f)) - 0.5f) * cell * 1.6f;
                    if (Outside(map, x, z) < 3.5f || RoadWeight(map, x, z) > 0.2f) continue;
                    float h = Height(map, x, z);
                    if (h < -1.2f) continue;
                    float slope = Mathf.Abs(Height(map, x + 2f, z) - Height(map, x - 2f, z)) + Mathf.Abs(Height(map, x, z + 2f) - Height(map, x, z - 2f));
                    float roll = MeshKit.Noise3(seed * 3.7f + new Vector3(0f, 5f, 0f)) * 100f;
                    float scale = 0.9f + MeshKit.Noise3(seed * 5.3f) * 0.8f, yaw = roll * 0.7f;
                    int variant = (int)(MeshKit.Noise3(seed * 7.9f) * 2.99f);
                    var at = new Vector3(x, h - 0.05f, z);
                    float distOut = Outside(map, x, z);
                    bool rocks = distOut > RocksOff;
                    bool nearTown = distOut <= 20f;
                    Biome biome = slope > 1.3f ? Biome.Rocky : (nearTown ? Biome.Grassland : Biome.Forest);
                    if (slope > 2.2f)
                    {
                        if (roll < 30f && rocks) SceneryView.Boulder(batch, at, yaw, scale * 2.2f, variant);
                    }
                    else if (roll < 46f)
                    {
                        SceneryView.Tree(batch, at, yaw, scale * 1.15f, variant, biome, nearTown, map.SceneryKey);
                        if (biome == Biome.Forest)
                            SceneryView.UnderstoryFerns(batch, at, scale * 1.15f, variant, map.SceneryKey, (fx, fz) => Height(map, fx, fz) - 0.05f);
                    }
                    else if (roll < 60f) SceneryView.Bush(batch, at, yaw, scale * 1.2f, variant, biome, nearTown, map.SceneryKey);
                    else if (roll < 68f && rocks) SceneryView.Boulder(batch, at, yaw, scale * 1.4f, variant);
                }
            }
        }

        /// <summary>
        /// The island's own growth, by the sim's biome under it (doc 02 §3.2): woods in the
        /// forest, boulders on rocky ground, a tree or a bush here and there on the grassland,
        /// nothing on the beach and in the water. Scenery only: none of it is a node.
        /// </summary>
        /// <summary>The middle of the island in the town's frame: the town's own middle on the test street.</summary>
        private static void IslandCentre(WorldMap map, out float x, out float z)
        {
            x = map.WidthM * 0.5f;
            z = map.DepthM * 0.5f;
            if (map.Terrain is not IslandTerrain island) return;
            x = (island.Cols * 0.5f - island.TownX) * Tile;
            z = (island.Rows * 0.5f - island.TownZ) * Tile;
        }

        private static void IslandGreenery(MeshBatch batch, WorldMap map, IslandTerrain island)
        {
            const float cell = 8f;
            float sea = SeaLevelOf(map);
            float left = -island.TownX * Tile, top = -island.TownZ * Tile;
            float right = left + island.Cols * Tile, bottom = top + island.Rows * Tile;
            for (float gz = top + cell * 0.5f; gz < bottom; gz += cell)
            {
                for (float gx = left + cell * 0.5f; gx < right; gx += cell)
                {
                    var seed = new Vector3(gx * 0.713f, 3.1f, gz * 0.531f);
                    float x = gx + (MeshKit.Noise3(seed) - 0.5f) * cell * 1.4f, z = gz + (MeshKit.Noise3(seed + new Vector3(9f, 0f, 0f)) - 0.5f) * cell * 1.4f;
                    if (Outside(map, x, z) < 3.5f || RoadWeight(map, x, z) > 0.2f) continue;
                    float h = Height(map, x, z);
                    if (h < sea + 0.5f) continue;
                    var biome = island.BiomeAt(Mathf.FloorToInt(x / Tile) + island.TownX, Mathf.FloorToInt(z / Tile) + island.TownZ);
                    float roll = MeshKit.Noise3(seed * 3.7f + new Vector3(0f, 5f, 0f)) * 100f;
                    float scale = 0.9f + MeshKit.Noise3(seed * 5.3f) * 0.8f, yaw = roll * 0.7f;
                    int variant = (int)(MeshKit.Noise3(seed * 7.9f) * 2.99f);
                    var at = new Vector3(x, h - 0.05f, z);
                    float distOut = Outside(map, x, z);
                    bool nearTown = distOut <= 22f;
                    bool onCliff = TerrainCliffRock.IsCliffSlope(
                        h,
                        Height(map, x + Tile, z), Height(map, x - Tile, z),
                        Height(map, x, z + Tile), Height(map, x, z - Tile),
                        Tile);
                    if (onCliff)
                    {
                        if (biome == Biome.Rocky && roll < 40f && distOut > RocksOff)
                            SceneryView.Boulder(batch, at, yaw, scale * 2.0f, variant);
                        continue;
                    }
                    switch (biome)
                    {
                        case Biome.Forest:
                            if (roll < 72f)
                            {
                                SceneryView.Tree(batch, at, yaw, scale * 1.2f, variant, Biome.Forest, nearTown, map.SceneryKey);
                                SceneryView.UnderstoryFerns(batch, at, scale * 1.2f, variant, map.SceneryKey, (fx, fz) => Height(map, fx, fz) - 0.05f);
                            }
                            else if (roll < 84f) SceneryView.Bush(batch, at, yaw, scale * 1.2f, variant, Biome.Forest, nearTown, map.SceneryKey);
                            break;
                        case Biome.Rocky:
                            if (roll < 40f && distOut > RocksOff) SceneryView.Boulder(batch, at, yaw, scale * 2.0f, variant);
                            else if (roll < 46f) SceneryView.Tree(batch, at, yaw, scale, variant, Biome.Rocky, nearTown, map.SceneryKey);
                            break;
                        case Biome.Grassland:
                            if (roll < 12f) SceneryView.Tree(batch, at, yaw, scale * 1.1f, variant, Biome.Grassland, nearTown, map.SceneryKey);
                            else if (roll < 26f) SceneryView.Bush(batch, at, yaw, scale * 1.2f, variant, Biome.Grassland, nearTown, map.SceneryKey);
                            else if (roll < 29f && distOut > RocksOff) SceneryView.Boulder(batch, at, yaw, scale * 1.3f, variant);
                            break;
                    }
                }
            }
        }

        /// <summary>
        /// True when <c>(x, z)</c> sits on dry inland ground well above the sea (neither water nor beach
        /// on the surrounding island terrain or the nearest playable map tile).
        /// </summary>
        private static bool IsDryInland(WorldMap map, float x, float z, float sea)
        {
            if (Height(map, x, z) <= sea + 0.35f) return false;

            if (map.Terrain is IslandTerrain island)
            {
                int ix = island.TownX + Mathf.FloorToInt(x / Tile);
                int iz = island.TownZ + Mathf.FloorToInt(z / Tile);
                if (!island.InBounds(ix, iz)) return false;
                var biome = island.BiomeAt(ix, iz);
                if (IslandTerrain.IsWater(biome) || biome == Biome.Beach || island.Height(ix, iz) <= 35) return false;
            }

            if (map.Cols > 0 && map.Rows > 0)
            {
                int tx = Mathf.Clamp(Mathf.FloorToInt(x / Tile), 0, map.Cols - 1);
                int tz = Mathf.Clamp(Mathf.FloorToInt(z / Tile), 0, map.Rows - 1);
                if (map.IsWater(tx, tz) || map.GetTile(tx, tz) == TileType.Beach) return false;
            }

            return true;
        }

        /// <summary>A hedge marks the edge of town on the three sides without a wall.</summary>
        private static void Hedges(MeshBatch batch, WorldMap map)
        {
            var leaf = Shaders.Foliage(new Color("2c5f22"), new Color("86ad3a"), -0.6f, 1.2f);
            var mesh = MeshKit.RoundedBox(new Vector3(4.3f, 1.25f, 1.1f), 0.42f, 4);
            float sea = SeaLevelOf(map);
            void Run(Vector3 from, Vector3 to)
            {
                float dx = to.X - from.X, dz = to.Z - from.Z;
                float totalLen = Mathf.Sqrt(dx * dx + dz * dz);
                if (totalLen < 0.2f) return;
                int count = Mathf.Max(1, Mathf.RoundToInt(totalLen / 4f));
                var along = new Vector3(dx / count, 0f, dz / count);
                float segLen = totalLen / count;
                float yaw = Mathf.Atan2(-along.Z, along.X);
                float perpX = -along.Z / segLen, perpZ = along.X / segLen;
                for (int i = 0; i < count; i++)
                {
                    var p0 = from + along * i;
                    var mid = from + along * (i + 0.5f);
                    var p1 = from + along * (i + 1);
                    if (!IsDryInland(map, p0.X, p0.Z, sea)
                        || !IsDryInland(map, mid.X, mid.Z, sea)
                        || !IsDryInland(map, p1.X, p1.Z, sea)) continue;
                    float h0 = Height(map, p0.X, p0.Z);
                    float hMid = Height(map, mid.X, mid.Z);
                    float h1 = Height(map, p1.X, p1.Z);

                    float hSideA = Height(map, mid.X + perpX * 0.55f, mid.Z + perpZ * 0.55f);
                    float hSideB = Height(map, mid.X - perpX * 0.55f, mid.Z - perpZ * 0.55f);
                    float hSideMin = Mathf.Min(hSideA, hSideB);
                    float grow = 0.85f + 0.35f * MeshKit.Noise3(new Vector3(mid.X, 0f, mid.Z) * 0.9f);

                    RoadGeometry.ComputeHedgeBlock(segLen, h0, hMid, h1, hSideMin, grow,
                        out float pitchRad, out float centerY, out float scaleY, out float scaleX);

                    var basis = (new Basis(Vector3.Up, yaw) * new Basis(Vector3.Back, pitchRad))
                        * Basis.FromScale(new Vector3(scaleX, scaleY, 1f));
                    batch.Add(mesh, leaf, new Transform3D(basis, new Vector3(mid.X, centerY, mid.Z)));
                }
            }
            const float off = 0.75f;
            // Along the north edge, broken where an inlet runs out through it to the sea (a Large Island's).
            for (int tx = 0; tx < map.Cols; )
            {
                int end = tx + 1;
                while (end < map.Cols && map.IsWater(end, 0) == map.IsWater(tx, 0)) end++;
                if (!map.IsWater(tx, 0)) Run(new Vector3(tx == 0 ? -off : tx * Tile + off, 0f, -off), new Vector3(end == map.Cols ? map.WidthM : end * Tile - off, 0f, -off));
                tx = end;
            }
            Run(new Vector3(-off, 0f, map.DepthM + off), new Vector3(map.WidthM, 0f, map.DepthM + off));
            // The west side, with gaps where streets leave: a striped barrier closes each (the district beyond is not open yet).
            float z = -off;
            var red = MeshKit.Mat(new Color("c0392b"), MeshKit.Satin);
            var white = MeshKit.Mat(new Color("f6f0e4"), MeshKit.Satin);
            var wood = Shaders.TrimWood(vertical: true);
            var barrierPostMesh = MeshKit.RoundedBox(new Vector3(0.7f, 1f, 0.1f), 0.03f);
            foreach (var street in map.Streets)
            {
                var r = street.Rect;
                if (r.W < r.H || r.X > 0) continue;
                float z0 = r.Y * Tile, z1 = (r.Y + r.H) * Tile;
                Run(new Vector3(-off, 0f, z), new Vector3(-off, 0f, z0 - 0.4f));
                if (IsDryInland(map, -0.7f, (z0 + z1) * 0.5f, sea))
                {
                    float width = (z1 - z0) / 8f;
                    var plankMesh = MeshKit.RoundedBox(new Vector3(0.08f, 0.26f, width), 0.02f);
                    for (int i = 0; i < 8; i++)
                    {
                        float za = z0 + i * width;
                        float zb = za + width;
                        float zm = (za + zb) * 0.5f;
                        float ha = Height(map, -0.7f, za);
                        float hb = Height(map, -0.7f, zb);
                        float hm = Height(map, -0.7f, zm);
                        float plankPitch = Mathf.Atan2(hb - ha, width);
                        float plankLen = Mathf.Sqrt(width * width + (hb - ha) * (hb - ha));
                        var plankBasis = new Basis(Vector3.Right, -plankPitch) * Basis.FromScale(new Vector3(1f, 1f, plankLen / width));
                        batch.Add(plankMesh, i % 2 == 0 ? red : white, new Transform3D(plankBasis, new Vector3(-0.7f, hm + 0.95f, zm)));
                    }
                    for (int side = 0; side < 2; side++)
                    {
                        float pz = side == 0 ? z0 + 0.3f : z1 - 0.3f;
                        float hPost = Height(map, -0.7f, pz);
                        float hMin = Mathf.Min(hPost, Mathf.Min(Height(map, -1.05f, pz), Height(map, -0.35f, pz)));
                        float topY = hPost + 1.1f;
                        float botY = hMin - RoadGeometry.BarrierPostSink;
                        float postH = Mathf.Max(1.1f, topY - botY);
                        batch.Add(barrierPostMesh, wood, new Transform3D(Basis.FromScale(new Vector3(1f, postH, 1f)), new Vector3(-0.7f, (topY + botY) * 0.5f, pz)));
                    }
                }
                z = z1 + 0.4f;
            }
            Run(new Vector3(-off, 0f, z), new Vector3(-off, 0f, map.DepthM + off));
        }

        private static void Dock(Node3D parent, MeshBatch batch, WorldMap map, Vector2 harbourAt, float deck, float sea, bool tower)
        {
            var plank = Shaders.DockWood(alongZ: true, tile: 2.4f);
            var plankDark = Shaders.DockWood(new Color("cfbeb0"), alongZ: true, tile: 2.4f);
            var pile = Shaders.DockWood(new Color("9e8a7c"), vertical: true, tile: 2.0f);
            float x0 = harbourAt.X - 16f, x1 = harbourAt.X + 16f, z0 = harbourAt.Y - 13f, z1 = harbourAt.Y + 11f;
            // The deck: long planks side by side, on piles standing in the water.
            int index = 0;
            for (float x = x0; x < x1; x += 1.0f, index++)
                batch.Box(new Vector3(x + 0.5f, deck - 0.1f, (z0 + z1) * 0.5f), new Vector3(0.96f, 0.2f, z1 - z0), index % 3 == 0 ? plankDark : plank, 0.03f);
            for (float x = x0 + 1f; x <= x1; x += 6f)
                for (float z = z0 + 1f; z <= z1; z += 5.5f)
                    batch.Add(MeshKit.Cylinder(0.22f, 0.22f, 5f, 10), pile, new Vector3(x, deck - 2.4f, z));
            // Two jetties out to the south, boats tied alongside.
            for (int j = 0; j < 2; j++)
            {
                float jx = x0 + 8f + j * 14f;
                batch.Box(new Vector3(jx, deck - 0.1f, z1 + 7f), new Vector3(2.4f, 0.2f, 14f), plank, 0.03f);
                for (float z = z1 + 2f; z <= z1 + 14f; z += 4f)
                    for (int side = -1; side <= 1; side += 2)
                        batch.Add(MeshKit.Cylinder(0.16f, 0.16f, 5.6f, 8), pile, new Vector3(jx + side * 1.1f, deck - 2.2f, z));
                PlaceBoat(parent, batch, new Vector3(jx + 3.6f, sea, z1 + 6f + j * 3f), 0.1f + j * 0.2f, $"HarbourBoat{j * 2}");
                if (j == 0) PlaceBoat(parent, batch, new Vector3(jx - 3.8f, sea, z1 + 10f), 3.3f, "HarbourBoat1");
            }

            // Crates of mail, stacked where the trucks unload.
            var crateColours = new Material[]
            {
                Shaders.TrimWood(new Color("edd8be"), tile: 1.6f),
                Shaders.TrimWood(new Color("d4c0a8"), tile: 1.6f),
                Shaders.TrimWood(new Color("f5e2c8"), tile: 1.6f),
            };
            var band = Shaders.TrimWood(new Color("9c8674"), tile: 1.6f);
            for (int i = 0; i < 46; i++)
            {
                var seed = new Vector3(i * 1.37f, 0.5f, i * 2.11f);
                float x = Mathf.Lerp(x0 + 2f, x1 - 2f, MeshKit.Noise3(seed)), z = Mathf.Lerp(z0 + 2f, z1 - 2f, MeshKit.Noise3(seed + new Vector3(40f, 0f, 0f)));
                float size = 0.8f + 0.6f * MeshKit.Noise3(seed * 2.3f);
                int stack = 1 + (int)(MeshKit.Noise3(seed * 4.1f) * 2.4f);
                for (int level = 0; level < stack; level++)
                {
                    var at = new Vector3(x, deck + size * (level + 0.5f), z);
                    var turn = new Vector3(0f, MeshKit.Noise3(seed * 6.7f + new Vector3(level, 0f, 0f)) * 90f, 0f);
                    batch.Box(at, new Vector3(size, size, size), crateColours[(i + level) % crateColours.Length], 0.05f, turn);
                    batch.Box(at, new Vector3(size + 0.03f, size * 0.16f, size + 0.03f), band, 0.02f, turn);
                }
            }
            // Sheds, trucks, parked town cars, and the conveyor that carries parcels up to the sorting tower.
            Shed(batch, new Vector3(x0 + 5f, deck, z0 + 4f), 0.2f);
            Shed(batch, new Vector3(x1 - 6f, deck, z0 + 3.5f), -0.15f);
            PlaceTruck(parent, batch, new Vector3(x1 - 5f, deck, z1 - 5f), 2.2f, "HarbourTruck0");
            PlaceTruck(parent, batch, new Vector3(harbourAt.X + 1f, deck, z1 - 2.5f), 1.2f, "HarbourTruck1");
            TryPlaceVehicle(parent, "vehicle.town_car_01", "HarbourCar0", new Vector3(x1 - 3.5f, deck, harbourAt.Y - 1.5f), 0.2f);
            TryPlaceVehicle(parent, "vehicle.town_car_01", "HarbourCar1", new Vector3(x0 + 4f, deck, harbourAt.Y + 2.5f), Mathf.Pi - 0.3f);
            if (!tower) return;
            PlaceTruck(parent, batch, new Vector3(-14f, Height(map, -14f, 28f), 28.5f), -Mathf.Pi * 0.5f, "HarbourTruck2");

            var towerAt = new Vector3(-58f, 0f, -22f);
            towerAt.Y = Height(map, towerAt.X, towerAt.Z);
            Tower(batch, towerAt, 6.5f, true);
            Conveyor(batch, map, new Vector3(x0 + 9f, deck + 1.0f, z0 + 6f), new Vector3(-50f, towerAt.Y + 0.5f, -4f));
            Conveyor(batch, map, new Vector3(-50f, towerAt.Y + 0.5f, -4f), towerAt + new Vector3(0f, 6.5f, 1.5f));
        }

        private static void WestVergeCar(Node3D parent, WorldMap map)
        {
            float sea = SeaLevelOf(map);
            foreach (var street in map.Streets)
            {
                var r = street.Rect;
                if (r.W < r.H || r.X > 0) continue;
                float z0 = r.Y * Tile, z1 = (r.Y + r.H) * Tile;
                const float x = -5.5f;
                foreach (float z in new[] { z0 - 3.2f, z1 + 3.2f })
                {
                    float y = Height(map, x, z);
                    if (y < sea + 0.5f) continue;
                    if (Mathf.Abs(Height(map, x + 2f, z) - Height(map, x - 2f, z)) > 0.6f) continue;
                    if (Mathf.Abs(Height(map, x, z + 1f) - Height(map, x, z - 1f)) > 0.4f) continue;
                    TryPlaceVehicle(parent, "vehicle.town_car_01", "WestVergeCar", new Vector3(x, y, z), -Mathf.Pi * 0.5f + 0.06f);
                    return;
                }
            }
        }

        private static void PlaceTruck(Node3D parent, MeshBatch batch, Vector3 at, float yaw, string name)
        {
            // Procedural Truck() faces +Z while mail_truck.glb faces -Z: add pi so imported trucks face the same way.
            if (!TryPlaceVehicle(parent, "vehicle.mail_truck", name, new Vector3(at.X, at.Y + TruckGroundOffset, at.Z), yaw + Mathf.Pi))
                Truck(batch, at, yaw);
        }

        private static void PlaceBoat(Node3D parent, MeshBatch batch, Vector3 at, float yaw, string name)
        {
            if (!TryPlaceVehicle(parent, "vehicle.motorboat", name, new Vector3(at.X, at.Y + MotorboatWaterlineOffset, at.Z), yaw))
                Boat(batch, at, yaw);
        }

        private static bool TryPlaceVehicle(Node3D parent, string viewId, string name, Vector3 position, float yaw)
        {
            if (AssetLibrary.Default.TryInstantiate(viewId) is not Node3D vehicle) return false;
            vehicle.Name = name;
            vehicle.Position = position;
            vehicle.Rotation = new Vector3(0f, yaw, 0f);
            ApplyLowDetail(vehicle);
            parent.AddChild(vehicle);
            return true;
        }

        private static void ApplyLowDetail(Node root)
        {
            if (!MeshKit.LowDetail) return;
            if (root is GeometryInstance3D geo) geo.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            int count = root.GetChildCount();
            for (int i = 0; i < count; i++) ApplyLowDetail(root.GetChild(i));
        }

        private static void Boat(MeshBatch batch, Vector3 at, float yaw)
        {
            var saved = batch.Frame;
            batch.Frame = saved * new Transform3D(new Basis(Vector3.Up, yaw), at);
            batch.Add(MeshKit.Blob(1f, 0.02f, 1f, 3, new Vector3(1.25f, 0.8f, 3.4f), 8), MeshKit.Mat(new Color("b8312c"), MeshKit.Satin), new Vector3(0f, 0.15f, 0f));
            batch.Box(new Vector3(0f, 0.7f, 0f), new Vector3(2.0f, 0.2f, 5.4f), MeshKit.Mat(new Color("efe6d6"), MeshKit.Satin), 0.08f);
            batch.Box(new Vector3(0f, 1.35f, -0.6f), new Vector3(1.5f, 1.2f, 1.8f), MeshKit.Mat(new Color("f6f0e4"), MeshKit.Satin), 0.1f);
            batch.Box(new Vector3(0f, 1.5f, -0.6f), new Vector3(1.54f, 0.45f, 1.5f), MeshKit.Mat(new Color("162636"), MeshKit.Glass), 0.05f);
            batch.Box(new Vector3(0f, 2.02f, -0.6f), new Vector3(1.8f, 0.14f, 2.1f), MeshKit.Mat(new Color("b8312c"), MeshKit.Satin), 0.05f);
            batch.Add(MeshKit.Cylinder(0.05f, 0.04f, 1.6f, 8), MeshKit.Mat(new Color("f6f0e4"), MeshKit.Satin), new Vector3(0f, 2.8f, -0.9f));
            batch.Frame = saved;
        }

        /// <summary>A mail truck: red cab, white box, as on the dock in the video.</summary>
        public static void Truck(MeshBatch batch, Vector3 at, float yaw)
        {
            var saved = batch.Frame;
            batch.Frame = saved * new Transform3D(new Basis(Vector3.Up, yaw), at);
            var red = MeshKit.Mat(new Color("c5342c"), MeshKit.PaintedMetal);
            var white = MeshKit.Mat(new Color("f4eee2"), MeshKit.PaintedMetal);
            var dark = MeshKit.Mat(new Color("1f1d24"), MeshKit.MatteRough);
            batch.Box(new Vector3(0f, 1.55f, -0.75f), new Vector3(2.1f, 2.0f, 3.3f), white, 0.12f);
            batch.Box(new Vector3(0f, 1.0f, -0.75f), new Vector3(2.13f, 0.3f, 3.33f), red, 0.06f);
            batch.Box(new Vector3(0f, 1.25f, 1.65f), new Vector3(2.0f, 1.5f, 1.5f), red, 0.22f);
            batch.Box(new Vector3(0f, 1.55f, 2.2f), new Vector3(1.7f, 0.6f, 0.5f), MeshKit.Mat(new Color("162636"), MeshKit.Glass), 0.08f);
            batch.Box(new Vector3(0f, 0.55f, 0.3f), new Vector3(1.9f, 0.3f, 5.2f), dark, 0.08f);
            for (int side = -1; side <= 1; side += 2)
            {
                foreach (float z in new[] { -1.6f, 1.6f })
                    batch.Add(MeshKit.Cylinder(0.42f, 0.42f, 0.34f, 16), dark, new Vector3(side * 0.95f, 0.42f, z), new Vector3(0f, 0f, 90f));
                batch.Add(MeshKit.Sphere(0.11f, 10), MeshKit.Glow(new Color("ffe9b0"), 1.5f), new Vector3(side * 0.7f, 0.95f, 2.4f));
            }
            batch.Frame = saved;
        }

        private static void Shed(MeshBatch batch, Vector3 at, float yaw)
        {
            var saved = batch.Frame;
            var frame = saved * new Transform3D(new Basis(Vector3.Up, yaw), at);
            batch.Frame = frame;
            var red = Shaders.Clapboard(new Color("b23a34"));
            var trim = Shaders.TrimWood(vertical: true);
            batch.Add(MeshKit.Box(new Vector3(5f, 2.6f, 3.4f)), red, new Vector3(0f, 1.3f, 0f));
            batch.Box(new Vector3(0f, 2.75f, 0f), new Vector3(5.5f, 0.3f, 3.9f), Shaders.Shingles(new Color("2d2a3c")), 0.1f);
            batch.Box(new Vector3(0f, 1.1f, 1.72f), new Vector3(1.8f, 2.1f, 0.1f), trim, 0.03f);
            batch.Box(new Vector3(0f, 1.05f, 1.75f), new Vector3(1.5f, 1.9f, 0.1f), Shaders.PaintedWood(new Color("5a2e22"), vertical: true), 0.03f);
            HouseBuilder.Window(batch, frame, new Vector3(1.8f, 1.5f, 1.7f), 0f, 0.8f, 0.8f, true);
            batch.Frame = saved;
        }

        /// <summary>A wooden tower on legs under a pointed roof: the sorting tower on the hill, the watch towers at the gate.</summary>
        private static void Tower(MeshBatch batch, Vector3 at, float platform, bool cabin, float legSink = 0f)
        {
            var saved = batch.Frame;
            batch.Frame = saved * new Transform3D(Basis.Identity, at);
            var woodV = Shaders.TrimWood(vertical: true, tile: 2.2f);
            var woodH = Shaders.TrimWood(vertical: false, tile: 2.2f);
            var dark = Shaders.TrimWood(new Color("bfb0a2"), vertical: false, tile: 2.2f);
            const float half = 1.5f;
            float legLen = platform + 2.6f + legSink;
            float legCenterY = (platform + 2.6f - legSink) * 0.5f;
            var legMesh = MeshKit.Cylinder(0.2f, 0.16f, 1f, 10);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    batch.Add(legMesh, woodV, new Transform3D(Basis.FromScale(new Vector3(1f, legLen, 1f)), new Vector3(sx * half, legCenterY, sz * half)));
                    // Cross braces between the legs.
                    batch.Box(new Vector3(sx * half, platform * 0.5f, 0f), new Vector3(0.1f, 0.12f, half * 2.6f), dark, 0.03f, new Vector3(sz * 48f, 0f, 0f));
                }
            }
            batch.Box(new Vector3(0f, platform, 0f), new Vector3(half * 2f + 0.9f, 0.22f, half * 2f + 0.9f), woodH, 0.05f);
            for (int side = 0; side < 4; side++)
            {
                var turn = new Basis(Vector3.Up, side * Mathf.Pi * 0.5f);
                batch.Add(MeshKit.RoundedBox(new Vector3(half * 2f + 0.8f, cabin ? 2.2f : 0.14f, 0.12f), 0.03f), cabin ? Shaders.Clapboard(new Color("7c3a30")) : dark,
                    new Transform3D(turn, turn * new Vector3(0f, platform + (cabin ? 1.2f : 1.0f), half + 0.35f)));
            }
            batch.Add(MeshKit.Cone(half * 2f + 0.5f, 2.1f, 4), Shaders.Shingles(new Color("2f2330")), new Vector3(0f, platform + 3.6f, 0f), new Vector3(0f, 45f, 0f));
            batch.Frame = saved;
        }

        /// <summary>A belt on trestles from one point up to another, parcels riding it.</summary>
        private static void Conveyor(MeshBatch batch, WorldMap map, Vector3 from, Vector3 to)
        {
            var along = to - from;
            float length = along.Length();
            var dir = along / length;
            float yaw = Mathf.Atan2(-dir.Z, dir.X), pitch = Mathf.Asin(dir.Y);
            var basis = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Back, pitch);
            var mid = (from + to) * 0.5f;
            batch.Add(MeshKit.RoundedBox(new Vector3(length, 0.14f, 1.1f), 0.04f), MeshKit.Mat(new Color("2b2a33"), MeshKit.MatteRough), new Transform3D(basis, mid));
            for (int side = -1; side <= 1; side += 2)
                batch.Add(MeshKit.RoundedBox(new Vector3(length, 0.3f, 0.1f), 0.03f), MeshKit.Mat(new Color("b23a34"), MeshKit.PaintedMetal), new Transform3D(basis, mid + basis * new Vector3(0f, 0.08f, side * 0.6f)));
            var wood = Shaders.TrimWood(vertical: true, tile: 2.2f);
            var parcel = MeshKit.Mat(new Color("c89a62"), MeshKit.Matte);
            for (float t = 3f; t < length - 1f; t += 6f)
            {
                var p = from + dir * t;
                float ground = Mathf.Max(Height(map, p.X, p.Z), SeaLevelOf(map) - 1.5f);
                float leg = p.Y - ground;
                if (leg > 0.3f)
                    for (int side = -1; side <= 1; side += 2)
                        batch.Add(MeshKit.Cylinder(0.12f, 0.12f, 1f, 8), wood, new Transform3D(Basis.Identity.Scaled(new Vector3(1f, leg, 1f)), p + new Basis(Vector3.Up, yaw) * new Vector3(0f, -leg * 0.5f, side * 0.5f)));
                batch.Add(MeshKit.RoundedBox(new Vector3(0.6f, 0.45f, 0.6f), 0.05f), parcel, new Transform3D(basis, p + dir * 2.2f + basis * new Vector3(0f, 0.3f, 0f)));
            }
        }

        /// <summary>The spiked log wall across the east end of town, open at each street, a watch tower either side of the gate.</summary>
        private static List<Vector3> Palisade(MeshBatch batch, WorldMap map)
        {
            var torches = new List<Vector3>();
            var log = Shaders.TrimWood(vertical: true, tile: 2.2f);
            var logDark = Shaders.TrimWood(new Color("c4b4a6"), vertical: true, tile: 2.2f);
            var beamDark = Shaders.TrimWood(new Color("b8a89a"), vertical: false, tile: 2.2f);
            float sea = SeaLevelOf(map);
            var gates = new List<(float Z0, float Z1)>();
            foreach (var street in map.Streets)
            {
                var r = street.Rect;
                if (r.W >= r.H && r.X + r.W >= map.Cols) gates.Add((r.Y * Tile - 0.5f, (r.Y + r.H) * Tile + 0.5f));
            }
            float wallX = map.WidthM + 0.75f;
            const float logSink = 0.25f;
            var logMesh = MeshKit.Cylinder(0.25f, 0.23f, 1f, 9);
            var spikeMesh = MeshKit.Cone(0.23f, 0.6f, 9);
            var runs = new List<(float Z0, float Z1)>();
            bool inRun = false;
            float runStart = 0f, runEnd = 0f;
            int index = 0;
            for (float z = -1.5f; z <= map.DepthM + 1.5f; z += 0.47f, index++)
            {
                bool open = false;
                foreach (var gate in gates) open |= z > gate.Z0 && z < gate.Z1;
                if (open || !IsDryInland(map, wallX, z, sea))
                {
                    if (inRun) { runs.Add((runStart, runEnd)); inRun = false; }
                    continue;
                }
                if (!inRun) { runStart = z; inRun = true; }
                runEnd = z;

                float gy = Height(map, wallX, z);
                float height = 3.3f + 0.5f * MeshKit.Noise3(new Vector3(z * 1.9f, 0f, 4f));
                float totalHeight = height + logSink;
                var mat = index % 2 == 0 ? log : logDark;
                batch.Add(logMesh, mat, new Transform3D(Basis.FromScale(new Vector3(1f, totalHeight, 1f)), new Vector3(wallX, gy + (height - logSink) * 0.5f, z)));
                batch.Add(spikeMesh, mat, new Vector3(wallX, gy + height + 0.3f, z));
            }
            if (inRun) runs.Add((runStart, runEnd));

            var beamMesh = MeshKit.RoundedBox(new Vector3(0.16f, 0.22f, 1f), 0.02f);
            foreach (var (zStart, zEnd) in runs)
            {
                float span = zEnd - zStart;
                if (span < 0.4f) continue;
                int segs = Mathf.Max(1, Mathf.CeilToInt(span / 3f));
                float stepZ = span / segs;
                for (int i = 0; i < segs; i++)
                {
                    float za = zStart + i * stepZ;
                    float zb = za + stepZ;
                    float zm = (za + zb) * 0.5f;
                    float ha = Height(map, wallX, za);
                    float hb = Height(map, wallX, zb);
                    float dh = hb - ha;
                    float pitch = Mathf.Atan2(dh, stepZ);
                    float beamLen = Mathf.Sqrt(stepZ * stepZ + dh * dh) + 0.04f;
                    var basis = new Basis(Vector3.Right, -pitch) * Basis.FromScale(new Vector3(1f, 1f, beamLen));
                    float baseY = (ha + hb) * 0.5f;
                    foreach (float y in new[] { 1.1f, 2.5f })
                        batch.Add(beamMesh, beamDark, new Transform3D(basis, new Vector3(wallX - 0.28f, baseY + y, zm)));
                }
            }

            var flame = MeshKit.Glow(new Color(1.0f, 0.55f, 0.15f), 5f);
            var postMesh = MeshKit.Cylinder(0.34f, 0.3f, 1f, 10);
            foreach (var gate in gates)
            {
                if (!IsDryInland(map, wallX, gate.Z0, sea) || !IsDryInland(map, wallX, gate.Z1, sea)) continue;
                float gy0 = Height(map, wallX, gate.Z0);
                float gy1 = Height(map, wallX, gate.Z1);
                float gyMid = Height(map, wallX, (gate.Z0 + gate.Z1) * 0.5f);
                float gateTopRef = Mathf.Max(Mathf.Max(gy0, gy1), gyMid);
                for (int side = -1; side <= 1; side += 2)
                {
                    float edge = side < 0 ? gate.Z0 : gate.Z1;
                    float gyEdge = side < 0 ? gy0 : gy1;
                    // Gate posts, the leaves swung open outwards, a tower behind the wall and a torch on it.
                    float postBot = gyEdge - logSink;
                    float postTop = gateTopRef + 4.6f;
                    float postH = postTop - postBot;
                    batch.Add(postMesh, logDark,
                        new Transform3D(Basis.FromScale(new Vector3(1f, postH, 1f)), new Vector3(wallX, (postBot + postTop) * 0.5f, edge)));

                    float leafX = wallX + 1.2f, leafZ = edge + side * 0.5f;
                    float gyLeaf = Height(map, leafX, leafZ);
                    batch.Box(new Vector3(leafX, gyLeaf + 1.7f, leafZ), new Vector3(2.5f, 3.2f, 0.18f), log, 0.04f, new Vector3(0f, side * 20f, 0f));

                    float towerX = wallX + 2.4f, towerZ = edge + side * 3.2f;
                    if (IsDryInland(map, towerX, towerZ, sea))
                    {
                        float gyTower = Height(map, towerX, towerZ);
                        float minLegY = gyTower;
                        for (int sx = -1; sx <= 1; sx += 2)
                            for (int sz = -1; sz <= 1; sz += 2)
                                minLegY = Mathf.Min(minLegY, Height(map, towerX + sx * 1.5f, towerZ + sz * 1.5f));
                        float legSink = Mathf.Max(logSink, gyTower - minLegY + logSink);
                        Tower(batch, new Vector3(towerX, gyTower, towerZ), 4.3f, false, legSink);
                    }

                    float torchX = wallX - 0.45f, torchZ = edge + side * 1.2f;
                    float gyTorch = Height(map, torchX, torchZ);
                    var torch = new Vector3(torchX, gyTorch + 3.0f, torchZ);
                    batch.Add(MeshKit.Cylinder(0.05f, 0.04f, 0.7f, 6), logDark, torch + new Vector3(0f, -0.45f, 0f), new Vector3(0f, 0f, 20f));
                    batch.Add(MeshKit.Blob(0.16f, 0.3f, 2f, 9, new Vector3(1f, 1.5f, 1f), 5), flame, torch);
                    torches.Add(torch);
                }
                batch.Box(new Vector3(wallX, gateTopRef + 4.45f, (gate.Z0 + gate.Z1) * 0.5f), new Vector3(0.4f, 0.4f, gate.Z1 - gate.Z0 + 0.8f), beamDark, 0.08f);
            }
            return torches;
        }
    }
}
