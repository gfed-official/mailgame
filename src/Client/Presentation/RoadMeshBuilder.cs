using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// Builds static, chunk-batched, terrain-conforming 3D road/cobblestone surfaces, beveled road
    /// shoulders, retaining stone curbs with walkway/driveway breaks, flagstone walkways, and stone
    /// steps/ramps once at map load (ADR-0019: zero steady-state node instantiation or per-frame work).
    /// </summary>
    public static class RoadMeshBuilder
    {
        private const float Tile = SimConstants.TileSize;
        private const float ChunkSize = 48f;

        private sealed class ChunkAccumulator
        {
            public readonly MeshBuilder Builder = new MeshBuilder();
            public readonly Dictionary<(int Cx, int Cz), int> RoadCorners = new Dictionary<(int, int), int>();
            public bool HasGeometry;
        }

        /// <summary>Builds all static road, curb, walkway, ramp, and stair meshes under <paramref name="parent"/>.</summary>
        public static void Build(Node3D parent, WorldMap map)
        {
            if (map.Cols <= 0 || map.Rows <= 0) return;

            bool cheap = WorldView.Cheap;
            var roadChunks = new Dictionary<(int, int), ChunkAccumulator>();
            var curbChunks = new Dictionary<(int, int), ChunkAccumulator>();
            var walkwayChunks = new Dictionary<(int, int), ChunkAccumulator>();

            BuildRoadDeckAndShoulders(map, roadChunks, curbChunks, cheap);

            var walkways = RoadGeometry.CollectWalkways(map);
            var curbs = RoadGeometry.CollectCurbs(map, walkways);

            BuildCurbs(map, curbs, curbChunks, cheap);
            BuildWalkwaysAndSteps(map, walkways, walkwayChunks, curbChunks, cheap);

            var roadMat = Shaders.StoneMasonry(new Color("cdc4b8"), wet: false, desaturate: 0.25f, tile: 2.4f);
            var curbMat = Shaders.StoneMasonry(new Color("b6b0aa"), wet: false, desaturate: 0.45f, tile: 1.5f);
            var walkwayMat = Shaders.StoneMasonry(new Color("d6cec2"), wet: false, desaturate: 0.30f, tile: 1.8f);

            var solidShadows = cheap
                ? GeometryInstance3D.ShadowCastingSetting.Off
                : GeometryInstance3D.ShadowCastingSetting.On;

            // Road surface lies just above terrain (3.6 cm) so it receives shadows without casting self-shadow acne.
            FlushChunks(parent, roadChunks, "Road", roadMat, GeometryInstance3D.ShadowCastingSetting.Off);
            FlushChunks(parent, curbChunks, "Curb", curbMat, solidShadows);
            FlushChunks(parent, walkwayChunks, "Walkway", walkwayMat, solidShadows);
        }

        private static ChunkAccumulator GetChunk(Dictionary<(int, int), ChunkAccumulator> map, float wx, float wz)
        {
            var key = (Mathf.FloorToInt(wx / ChunkSize), Mathf.FloorToInt(wz / ChunkSize));
            if (!map.TryGetValue(key, out var acc))
                map[key] = acc = new ChunkAccumulator();
            return acc;
        }

        private static void FlushChunks(
            Node3D parent,
            Dictionary<(int, int), ChunkAccumulator> chunks,
            string prefix,
            Material material,
            GeometryInstance3D.ShadowCastingSetting castShadow)
        {
            foreach (var ((cx, cz), acc) in chunks)
            {
                if (!acc.HasGeometry) continue;
                // Vertices live in world coordinates with node Position = Zero so TriplanarPbrCode stays
                // 100% seamless across chunk boundaries while Godot frustum-culls each chunk's tight AABB.
                parent.AddChild(new MeshInstance3D
                {
                    Name = $"{prefix}_{cx}_{cz}",
                    Mesh = acc.Builder.Build(),
                    MaterialOverride = material,
                    Position = Vector3.Zero,
                    CastShadow = castShadow,
                });
            }
        }

        private static Vector3 ToGodotNormal((float X, float Y, float Z) n) => new Vector3(n.X, n.Y, n.Z);

        private static void BuildRoadDeckAndShoulders(
            WorldMap map,
            Dictionary<(int, int), ChunkAccumulator> roadChunks,
            Dictionary<(int, int), ChunkAccumulator> curbChunks,
            bool cheap)
        {
            int GetRoadCorner(ChunkAccumulator acc, int cx, int cz)
            {
                if (acc.RoadCorners.TryGetValue((cx, cz), out int idx)) return idx;
                float wx = cx * Tile, wz = cz * Tile;
                float wy = map.HeightAt(wx, wz) + RoadGeometry.RoadLift;
                idx = acc.Builder.Add(new Vector3(wx, wy, wz), WorldView.CornerNormal(map, cx, cz), new Vector2(wx / 2.4f, wz / 2.4f));
                acc.RoadCorners[(cx, cz)] = idx;
                return idx;
            }

            for (int tz = 0; tz < map.Rows; tz++)
            {
                float z0 = tz * Tile, z1 = (tz + 1) * Tile;
                for (int tx = 0; tx < map.Cols; tx++)
                {
                    if (map.GetTile(tx, tz) != TileType.Street) continue;
                    float x0 = tx * Tile, x1 = (tx + 1) * Tile;
                    var acc = GetChunk(roadChunks, (x0 + x1) * 0.5f, (z0 + z1) * 0.5f);

                    float h00 = map.HeightAt(x0, z0);
                    float h10 = map.HeightAt(x1, z0);
                    float h01 = map.HeightAt(x0, z1);
                    float h11 = map.HeightAt(x1, z1);
                    bool split00To11 = Mathf.Abs(h00 - h11) <= Mathf.Abs(h10 - h01);

                    int v00 = GetRoadCorner(acc, tx, tz);
                    int v10 = GetRoadCorner(acc, tx + 1, tz);
                    int v01 = GetRoadCorner(acc, tx, tz + 1);
                    int v11 = GetRoadCorner(acc, tx + 1, tz + 1);
                    if (split00To11) acc.Builder.Quad(v00, v10, v11, v01);
                    else acc.Builder.Quad(v10, v11, v01, v00);
                    acc.HasGeometry = true;

                    bool stN = map.InBounds(tx, tz - 1) && map.GetTile(tx, tz - 1) == TileType.Street;
                    bool stS = map.InBounds(tx, tz + 1) && map.GetTile(tx, tz + 1) == TileType.Street;
                    bool stW = map.InBounds(tx - 1, tz) && map.GetTile(tx - 1, tz) == TileType.Street;
                    bool stE = map.InBounds(tx + 1, tz) && map.GetTile(tx + 1, tz) == TileType.Street;

                    // Beveled / grounded road shoulders along every non-street tile edge so roads never float.
                    if (!stN) AddRoadShoulder(acc, map, x0, z0, h00, x1, z0, h10, 0, -1, tx, tz - 1);
                    if (!stS) AddRoadShoulder(acc, map, x1, z1, h11, x0, z1, h01, 0, 1, tx, tz + 1);
                    if (!stW) AddRoadShoulder(acc, map, x0, z1, h01, x0, z0, h00, -1, 0, tx - 1, tz);
                    if (!stE) AddRoadShoulder(acc, map, x1, z0, h10, x1, z1, h11, 1, 0, tx + 1, tz);

                    // Watertight convex corner bevel caps where two non-street land edges meet.
                    if (!stN && !stW) AddCornerShoulderCap(acc, map, x0, z0, h00, -1, -1, tx - 1, tz, tx, tz - 1);
                    if (!stN && !stE) AddCornerShoulderCap(acc, map, x1, z0, h10, 1, -1, tx + 1, tz, tx, tz - 1);
                    if (!stS && !stW) AddCornerShoulderCap(acc, map, x0, z1, h01, -1, 1, tx - 1, tz, tx, tz + 1);
                    if (!stS && !stE) AddCornerShoulderCap(acc, map, x1, z1, h11, 1, 1, tx + 1, tz, tx, tz + 1);

                    // Steep street tile (> ~10% grade): add transverse stone waterbar / ramp traction ribs.
                    if (!cheap && RoadGeometry.IsSteepStreetRamp(map, tx, tz))
                        AddSteepStreetRampRibs(GetChunk(curbChunks, (x0 + x1) * 0.5f, (z0 + z1) * 0.5f), map, tx, tz);
                }
            }
        }

        private static float SampleEdgeOutsideY(WorldMap map, float wx, float wz)
        {
            if (wx < 0f || wz < 0f || wx > map.WidthM || wz > map.DepthM)
                return IslandView.Height(map, wx, wz);
            return RoadGeometry.SurfaceMinY(map, wx, wz);
        }

        private static void AddRoadShoulder(
            ChunkAccumulator acc, WorldMap map,
            float ax, float az, float ha, float bx, float bz, float hb,
            int dx, int dz, int ntx, int ntz)
        {
            bool water = map.InBounds(ntx, ntz) && map.IsWater(ntx, ntz);
            float outDist = water ? 0f : RoadGeometry.ShoulderOut;
            float axOut = ax + dx * outDist, azOut = az + dz * outDist;
            float bxOut = bx + dx * outDist, bzOut = bz + dz * outDist;

            float yTopA = ha + RoadGeometry.RoadLift;
            float yTopB = hb + RoadGeometry.RoadLift;
            float yBotA = water ? ha - 0.16f : Mathf.Min(ha, SampleEdgeOutsideY(map, axOut, azOut)) - RoadGeometry.ShoulderSink;
            float yBotB = water ? hb - 0.16f : Mathf.Min(hb, SampleEdgeOutsideY(map, bxOut, bzOut)) - RoadGeometry.ShoulderSink;

            var outNormal = water
                ? new Vector3(dx, 0f, dz)
                : new Vector3(dx * 0.78f, 0.62f, dz * 0.78f).Normalized();

            var b = acc.Builder;
            int i0 = b.Add(new Vector3(ax, yTopA, az), outNormal, new Vector2(ax / 2.4f, az / 2.4f));
            int i1 = b.Add(new Vector3(bx, yTopB, bz), outNormal, new Vector2(bx / 2.4f, bz / 2.4f));
            int i2 = b.Add(new Vector3(bxOut, yBotB, bzOut), outNormal, new Vector2(bxOut / 2.4f, bzOut / 2.4f));
            int i3 = b.Add(new Vector3(axOut, yBotA, azOut), outNormal, new Vector2(axOut / 2.4f, azOut / 2.4f));
            b.Quad(i0, i1, i2, i3);
            acc.HasGeometry = true;
        }

        private static void AddCornerShoulderCap(
            ChunkAccumulator acc, WorldMap map,
            float cx, float cz, float hc, int sx, int sz,
            int ntxX, int ntzX, int ntxZ, int ntzZ)
        {
            bool waterX = map.InBounds(ntxX, ntzX) && map.IsWater(ntxX, ntzX);
            bool waterZ = map.InBounds(ntxZ, ntzZ) && map.IsWater(ntxZ, ntzZ);
            if (waterX || waterZ) return;

            float o = RoadGeometry.ShoulderOut;
            float yTop = hc + RoadGeometry.RoadLift;
            float yBotX = Mathf.Min(hc, SampleEdgeOutsideY(map, cx + sx * o, cz)) - RoadGeometry.ShoulderSink;
            float yBotZ = Mathf.Min(hc, SampleEdgeOutsideY(map, cx, cz + sz * o)) - RoadGeometry.ShoulderSink;
            float yBotDiag = Mathf.Min(hc, SampleEdgeOutsideY(map, cx + sx * o, cz + sz * o)) - RoadGeometry.ShoulderSink;

            var n = new Vector3(sx * 0.56f, 0.61f, sz * 0.56f).Normalized();
            var b = acc.Builder;
            int iTop = b.Add(new Vector3(cx, yTop, cz), n, new Vector2(cx / 2.4f, cz / 2.4f));
            int iX = b.Add(new Vector3(cx + sx * o, yBotX, cz), n, new Vector2((cx + sx * o) / 2.4f, cz / 2.4f));
            int iD = b.Add(new Vector3(cx + sx * o, yBotDiag, cz + sz * o), n, new Vector2((cx + sx * o) / 2.4f, (cz + sz * o) / 2.4f));
            int iZ = b.Add(new Vector3(cx, yBotZ, cz + sz * o), n, new Vector2(cx / 2.4f, (cz + sz * o) / 2.4f));
            b.Quad(iTop, iX, iD, iZ);
            acc.HasGeometry = true;
        }

        private static void AddSteepStreetRampRibs(ChunkAccumulator acc, WorldMap map, int tx, int tz)
        {
            float x0 = tx * Tile, x1 = (tx + 1) * Tile;
            float z0 = tz * Tile, z1 = (tz + 1) * Tile;
            float dhX = Mathf.Abs(map.HeightAt(x1, (z0 + z1) * 0.5f) - map.HeightAt(x0, (z0 + z1) * 0.5f));
            float dhZ = Mathf.Abs(map.HeightAt((x0 + x1) * 0.5f, z1) - map.HeightAt((x0 + x1) * 0.5f, z0));
            bool alongX = dhX >= dhZ;

            // Place 3 low beveled stone traction ribs perpendicular to the slope direction.
            const float ribHalf = 0.055f;
            const float ribLift = 0.024f;
            for (int r = 0; r < 3; r++)
            {
                float u = (r + 0.5f) / 3f;
                if (alongX)
                {
                    float rx = x0 + u * Tile;
                    AddGroundedPrismStrip(acc, map,
                        rx - ribHalf, z0 + 0.08f, rx - ribHalf, z1 - 0.08f,
                        rx + ribHalf, z0 + 0.08f, rx + ribHalf, z1 - 0.08f,
                        RoadGeometry.RoadLift + ribLift, 0.06f);
                }
                else
                {
                    float rz = z0 + u * Tile;
                    AddGroundedPrismStrip(acc, map,
                        x0 + 0.08f, rz - ribHalf, x1 - 0.08f, rz - ribHalf,
                        x0 + 0.08f, rz + ribHalf, x1 - 0.08f, rz + ribHalf,
                        RoadGeometry.RoadLift + ribLift, 0.06f);
                }
            }
        }

        private static void AddGroundedPrismStrip(
            ChunkAccumulator acc, WorldMap map,
            float ax0, float az0, float ax1, float az1,
            float bx0, float bz0, float bx1, float bz1,
            float topOffset, float sink)
        {
            float ya0 = RoadGeometry.SurfaceMaxY(map, ax0, az0) + topOffset;
            float ya1 = RoadGeometry.SurfaceMaxY(map, ax1, az1) + topOffset;
            float yb0 = RoadGeometry.SurfaceMaxY(map, bx0, bz0) + topOffset;
            float yb1 = RoadGeometry.SurfaceMaxY(map, bx1, bz1) + topOffset;

            float ba0 = RoadGeometry.SurfaceMinY(map, ax0, az0) - sink;
            float ba1 = RoadGeometry.SurfaceMinY(map, ax1, az1) - sink;
            float bb0 = RoadGeometry.SurfaceMinY(map, bx0, bz0) - sink;
            float bb1 = RoadGeometry.SurfaceMinY(map, bx1, bz1) - sink;

            var pA0 = new Vector3(ax0, ya0, az0);
            var pA1 = new Vector3(ax1, ya1, az1);
            var pB0 = new Vector3(bx0, yb0, bz0);
            var pB1 = new Vector3(bx1, yb1, bz1);
            var qA0 = new Vector3(ax0, ba0, az0);
            var qA1 = new Vector3(ax1, ba1, az1);
            var qB0 = new Vector3(bx0, bb0, bz0);
            var qB1 = new Vector3(bx1, bb1, bz1);

            var nTop = ToGodotNormal(RoadGeometry.SmoothNormalAt(map, (ax0 + bx1) * 0.5f, (az0 + bz1) * 0.5f));
            var sideA = new Vector3(ax0 - bx0, 0f, az0 - bz0).Normalized();
            var sideB = -sideA;
            var end0 = new Vector3(ax0 - ax1, 0f, az0 - az1).Normalized();
            var end1 = -end0;

            AddFlatQuad(acc, pA0, pA1, pB1, pB0, nTop);
            AddFlatQuad(acc, pA0, pA1, qA1, qA0, sideA);
            AddFlatQuad(acc, pB1, pB0, qB0, qB1, sideB);
            AddFlatQuad(acc, pB0, pA0, qA0, qB0, end0);
            AddFlatQuad(acc, pA1, pB1, qB1, qA1, end1);
        }

        private static void BuildCurbs(
            WorldMap map,
            IReadOnlyList<RoadGeometry.CurbSpan> curbs,
            Dictionary<(int, int), ChunkAccumulator> curbChunks,
            bool cheap)
        {
            float maxStep = cheap ? 1.0f : 0.50f;
            const float chamfer = 0.025f;

            for (int c = 0; c < curbs.Count; c++)
            {
                var span = curbs[c];
                float edgeCoord = span.GridLine * Tile;
                // Split curb spans across 48 m chunk boundaries so every chunk AABB stays tight.
                int chunkStart = Mathf.FloorToInt(span.Start / ChunkSize);
                int chunkEnd = Mathf.FloorToInt((span.End - 1e-4f) / ChunkSize);
                for (int ci = chunkStart; ci <= chunkEnd; ci++)
                {
                    float subS0 = Mathf.Max(span.Start, ci * ChunkSize);
                    float subS1 = Mathf.Min(span.End, (ci + 1) * ChunkSize);
                    if (subS1 - subS0 < 0.02f) continue;

                    bool subTaperStart = span.TaperStart && Mathf.Abs(subS0 - span.Start) < 1e-3f;
                    bool subTaperEnd = span.TaperEnd && Mathf.Abs(subS1 - span.End) < 1e-3f;

                    float midAlong = 0.5f * (subS0 + subS1);
                    float midX = span.Horizontal ? midAlong : edgeCoord;
                    float midZ = span.Horizontal ? edgeCoord : midAlong;
                    var acc = GetChunk(curbChunks, midX, midZ);

                    var stations = BuildCurbStations(subS0, subS1, subTaperStart, subTaperEnd, maxStep);
                    EmitCurbMesh(acc, map, span.Horizontal, edgeCoord, span.OutSign, stations, subS0, subS1, subTaperStart, subTaperEnd, cheap, chamfer);
                }
            }
        }

        private static List<float> BuildCurbStations(float s0, float s1, bool taperStart, bool taperEnd, float maxStep)
        {
            var pts = new List<float>();
            void AddSorted(float v)
            {
                if (v < s0 - 1e-4f || v > s1 + 1e-4f) return;
                v = Mathf.Clamp(v, s0, s1);
                for (int i = 0; i < pts.Count; i++)
                    if (Mathf.Abs(pts[i] - v) < 0.015f) return;
                pts.Add(v);
            }

            AddSorted(s0);
            AddSorted(s1);
            if (taperStart && s0 + RoadGeometry.CurbBreakTaper < s1 - 0.02f)
                AddSorted(s0 + RoadGeometry.CurbBreakTaper);
            if (taperEnd && s1 - RoadGeometry.CurbBreakTaper > s0 + 0.02f)
                AddSorted(s1 - RoadGeometry.CurbBreakTaper);

            pts.Sort();
            var dense = new List<float>(pts.Count * 2);
            dense.Add(pts[0]);
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                float a = pts[i], b = pts[i + 1];
                int segs = Mathf.Max(1, Mathf.CeilToInt((b - a) / maxStep));
                for (int k = 1; k <= segs; k++)
                    dense.Add(a + (b - a) * k / segs);
            }
            return dense;
        }

        private static void EmitCurbMesh(
            ChunkAccumulator acc, WorldMap map,
            bool horiz, float edgeCoord, int outSign,
            List<float> stations, float spanS0, float spanS1,
            bool taperStart, bool taperEnd, bool cheap, float chamfer)
        {
            int n = stations.Count;
            if (n < 2) return;

            float inCoord = edgeCoord - outSign * RoadGeometry.CurbIn;
            float outCoord = edgeCoord + outSign * RoadGeometry.CurbOut;
            float inCapCoord = inCoord + outSign * chamfer;
            float outCapCoord = outCoord - outSign * chamfer;

            var outNormal = horiz ? new Vector3(0f, 0f, outSign) : new Vector3(outSign, 0f, 0f);
            var inNormal = -outNormal;
            var inBevelN = (inNormal + Vector3.Up).Normalized();
            var outBevelN = (outNormal + Vector3.Up).Normalized();
            var startCapN = horiz ? new Vector3(-1f, 0f, 0f) : new Vector3(0f, 0f, -1f);
            var endCapN = -startCapN;

            // Sample profile at every station.
            var topY = new float[n];
            var inBotY = new float[n];
            var outBotY = new float[n];
            var topNormals = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                float s = stations[i];
                float taper = 1f;
                if (taperStart) taper = Mathf.Min(taper, Mathf.Clamp((s - spanS0) / RoadGeometry.CurbBreakTaper, 0f, 1f));
                if (taperEnd) taper = Mathf.Min(taper, Mathf.Clamp((spanS1 - s) / RoadGeometry.CurbBreakTaper, 0f, 1f));
                RoadGeometry.SampleCurbProfile(map, horiz, edgeCoord, outSign, s, taper,
                    out topY[i], out inBotY[i], out outBotY[i], out _, out _);
                float wx = horiz ? s : edgeCoord;
                float wz = horiz ? edgeCoord : s;
                topNormals[i] = ToGodotNormal(RoadGeometry.SmoothNormalAt(map, wx, wz));
            }

            Vector3 Pt(float along, float perp, float y) => horiz ? new Vector3(along, y, perp) : new Vector3(perp, y, along);

            for (int i = 0; i + 1 < n; i++)
            {
                float sA = stations[i], sB = stations[i + 1];
                float tA = topY[i], tB = topY[i + 1];
                float ibA = inBotY[i], ibB = inBotY[i + 1];
                float obA = outBotY[i], obB = outBotY[i + 1];

                if (cheap)
                {
                    var pInTopA = Pt(sA, inCoord, tA);
                    var pInTopB = Pt(sB, inCoord, tB);
                    var pOutTopA = Pt(sA, outCoord, tA);
                    var pOutTopB = Pt(sB, outCoord, tB);
                    var pInBotA = Pt(sA, inCoord, ibA);
                    var pInBotB = Pt(sB, inCoord, ibB);
                    var pOutBotA = Pt(sA, outCoord, obA);
                    var pOutBotB = Pt(sB, outCoord, obB);

                    AddSmoothTopQuad(acc, pInTopA, pInTopB, pOutTopB, pOutTopA, topNormals[i], topNormals[i + 1]);
                    AddFlatQuad(acc, pInTopA, pInTopB, pInBotB, pInBotA, inNormal);
                    AddFlatQuad(acc, pOutTopB, pOutTopA, pOutBotA, pOutBotB, outNormal);
                }
                else
                {
                    float bevelDropA = Mathf.Min(chamfer, Mathf.Max(0.005f, (tA - ibA) * 0.25f));
                    float bevelDropB = Mathf.Min(chamfer, Mathf.Max(0.005f, (tB - ibB) * 0.25f));

                    var pInBotA = Pt(sA, inCoord, ibA);
                    var pInBotB = Pt(sB, inCoord, ibB);
                    var pInLipA = Pt(sA, inCoord, tA - bevelDropA);
                    var pInLipB = Pt(sB, inCoord, tB - bevelDropB);
                    var pInCapA = Pt(sA, inCapCoord, tA);
                    var pInCapB = Pt(sB, inCapCoord, tB);
                    var pOutCapA = Pt(sA, outCapCoord, tA);
                    var pOutCapB = Pt(sB, outCapCoord, tB);
                    var pOutLipA = Pt(sA, outCoord, tA - bevelDropA);
                    var pOutLipB = Pt(sB, outCoord, tB - bevelDropB);
                    var pOutBotA = Pt(sA, outCoord, obA);
                    var pOutBotB = Pt(sB, outCoord, obB);

                    AddFlatQuad(acc, pInLipA, pInLipB, pInBotB, pInBotA, inNormal);
                    AddFlatQuad(acc, pInCapA, pInCapB, pInLipB, pInLipA, inBevelN);
                    AddSmoothTopQuad(acc, pInCapA, pInCapB, pOutCapB, pOutCapA, topNormals[i], topNormals[i + 1]);
                    AddFlatQuad(acc, pOutLipA, pOutLipB, pOutCapB, pOutCapA, outBevelN);
                    AddFlatQuad(acc, pOutLipB, pOutLipA, pOutBotA, pOutBotB, outNormal);
                }
            }

            // Solid end caps at s0 and s1 so curb break ends and corners are completely closed.
            AddFlatQuad(acc,
                Pt(stations[0], inCoord, topY[0]),
                Pt(stations[0], outCoord, topY[0]),
                Pt(stations[0], outCoord, outBotY[0]),
                Pt(stations[0], inCoord, inBotY[0]),
                startCapN);
            AddFlatQuad(acc,
                Pt(stations[n - 1], outCoord, topY[n - 1]),
                Pt(stations[n - 1], inCoord, topY[n - 1]),
                Pt(stations[n - 1], inCoord, inBotY[n - 1]),
                Pt(stations[n - 1], outCoord, outBotY[n - 1]),
                endCapN);
        }

        private static void BuildWalkwaysAndSteps(
            WorldMap map,
            IReadOnlyList<RoadGeometry.WalkwaySpan> walkways,
            Dictionary<(int, int), ChunkAccumulator> walkwayChunks,
            Dictionary<(int, int), ChunkAccumulator> curbChunks,
            bool cheap)
        {
            float maxStep = cheap ? 0.80f : 0.45f;

            for (int i = 0; i < walkways.Count; i++)
            {
                var walk = walkways[i];
                float midX = (walk.X0 + walk.X1) * 0.5f, midZ = (walk.Z0 + walk.Z1) * 0.5f;
                var walkAcc = GetChunk(walkwayChunks, midX, midZ);
                var curbAcc = GetChunk(curbChunks, midX, midZ);

                var sections = RoadGeometry.PlanWalkwaySections(map, walk);
                for (int s = 0; s < sections.Count; s++)
                {
                    var sec = sections[s];
                    if (sec.IsStairs && sec.Steps.Length > 0)
                        EmitWalkwayStairs(walkAcc, curbAcc, map, walk, sec.Steps, cheap);
                    else
                        EmitConformingWalkwayStrip(walkAcc, map, walk, sec.T0, sec.T1, maxStep, s == sections.Count - 1 && walk.MeetsStreet);
                }
            }
        }

        private static void EmitConformingWalkwayStrip(
            ChunkAccumulator acc, WorldMap map, in RoadGeometry.WalkwaySpan walk,
            float t0, float t1, float maxStep, bool flaresToStreet)
        {
            float len = t1 - t0;
            if (len < 0.08f) return;

            int segs = Mathf.Max(1, Mathf.CeilToInt(len / maxStep));
            float perpX = -walk.DirZ, perpZ = walk.DirX;
            var leftOutN = new Vector3(-perpX, 0f, -perpZ);
            var rightOutN = new Vector3(perpX, 0f, perpZ);
            var startN = new Vector3(-walk.DirX, 0f, -walk.DirZ);
            var endN = new Vector3(walk.DirX, 0f, walk.DirZ);

            var pL = new Vector3[segs + 1];
            var pC = new Vector3[segs + 1];
            var pR = new Vector3[segs + 1];
            var nL = new Vector3[segs + 1];
            var nC = new Vector3[segs + 1];
            var nR = new Vector3[segs + 1];
            var bL = new Vector3[segs + 1];
            var bR = new Vector3[segs + 1];

            for (int k = 0; k <= segs; k++)
            {
                float t = t0 + len * k / segs;
                float distToStreet = flaresToStreet ? Mathf.Max(0f, t1 - t) : 99f;
                float apronBlend = flaresToStreet ? 1f - Mathf.Clamp(distToStreet / 0.35f, 0f, 1f) : 0f;
                float halfW = RoadGeometry.WalkwayHalfWidth + apronBlend * 0.12f;
                float lift = Mathf.Lerp(RoadGeometry.WalkwayLift, RoadGeometry.RoadLift + 0.004f, apronBlend);

                float cx = walk.X0 + walk.DirX * t;
                float cz = walk.Z0 + walk.DirZ * t;
                float lx = cx - perpX * halfW, lz = cz - perpZ * halfW;
                float rx = cx + perpX * halfW, rz = cz + perpZ * halfW;

                float yL = RoadGeometry.SurfaceMaxY(map, lx, lz) + lift;
                float yC = RoadGeometry.SurfaceMaxY(map, cx, cz) + lift;
                float yR = RoadGeometry.SurfaceMaxY(map, rx, rz) + lift;

                pL[k] = new Vector3(lx, yL, lz);
                pC[k] = new Vector3(cx, yC, cz);
                pR[k] = new Vector3(rx, yR, rz);

                nL[k] = ToGodotNormal(RoadGeometry.SmoothNormalAt(map, lx, lz));
                nC[k] = ToGodotNormal(RoadGeometry.SmoothNormalAt(map, cx, cz));
                nR[k] = ToGodotNormal(RoadGeometry.SmoothNormalAt(map, rx, rz));

                bL[k] = new Vector3(lx, RoadGeometry.SurfaceMinY(map, lx, lz) - RoadGeometry.WalkwaySkirtSink, lz);
                bR[k] = new Vector3(rx, RoadGeometry.SurfaceMinY(map, rx, rz) - RoadGeometry.WalkwaySkirtSink, rz);
            }

            var b = acc.Builder;
            for (int k = 0; k < segs; k++)
            {
                // Two top flagstone lanes across the width so cross-slopes stay 100% conforming.
                int iL0 = b.Add(pL[k], nL[k], new Vector2(pL[k].X / 1.8f, pL[k].Z / 1.8f));
                int iC0 = b.Add(pC[k], nC[k], new Vector2(pC[k].X / 1.8f, pC[k].Z / 1.8f));
                int iR0 = b.Add(pR[k], nR[k], new Vector2(pR[k].X / 1.8f, pR[k].Z / 1.8f));
                int iL1 = b.Add(pL[k + 1], nL[k + 1], new Vector2(pL[k + 1].X / 1.8f, pL[k + 1].Z / 1.8f));
                int iC1 = b.Add(pC[k + 1], nC[k + 1], new Vector2(pC[k + 1].X / 1.8f, pC[k + 1].Z / 1.8f));
                int iR1 = b.Add(pR[k + 1], nR[k + 1], new Vector2(pR[k + 1].X / 1.8f, pR[k + 1].Z / 1.8f));
                b.Quad(iL0, iL1, iC1, iC0);
                b.Quad(iC0, iC1, iR1, iR0);

                // Grounded left & right vertical stone skirts sunk into terrain.
                AddFlatQuad(acc, pL[k], pL[k + 1], bL[k + 1], bL[k], leftOutN);
                AddFlatQuad(acc, pR[k + 1], pR[k], bR[k], bR[k + 1], rightOutN);
            }

            // Closed start and end aprons sunk cleanly into terrain / street threshold.
            AddFlatQuad(acc, pR[0], pL[0], bL[0], bR[0], startN);
            if (flaresToStreet)
            {
                // Beveled 5 cm stone apron lip transitioning smoothly onto the cobblestone road edge.
                var lipN = (endN * 0.7f + Vector3.Up * 0.7f).Normalized();
                var pLipL = new Vector3(pL[segs].X + walk.DirX * 0.05f, pL[segs].Y - 0.015f, pL[segs].Z + walk.DirZ * 0.05f);
                var pLipR = new Vector3(pR[segs].X + walk.DirX * 0.05f, pR[segs].Y - 0.015f, pR[segs].Z + walk.DirZ * 0.05f);
                AddFlatQuad(acc, pL[segs], pR[segs], pLipR, pLipL, lipN);
                AddFlatQuad(acc, pLipL, pLipR, bR[segs], bL[segs], endN);
            }
            else
            {
                AddFlatQuad(acc, pL[segs], pR[segs], bR[segs], bL[segs], endN);
            }
            acc.HasGeometry = true;
        }

        private static void EmitWalkwayStairs(
            ChunkAccumulator treadAcc,
            ChunkAccumulator riserAcc,
            WorldMap map,
            in RoadGeometry.WalkwaySpan walk,
            RoadGeometry.StairStep[] steps,
            bool cheap)
        {
            float perpX = -walk.DirZ, perpZ = walk.DirX;
            var leftN = new Vector3(-perpX, 0f, -perpZ);
            var rightN = new Vector3(perpX, 0f, perpZ);
            var backN = new Vector3(-walk.DirX, 0f, -walk.DirZ);
            var fwdN = new Vector3(walk.DirX, 0f, walk.DirZ);

            const float treadThick = 0.055f;
            float hw = RoadGeometry.WalkwayHalfWidth;
            float wx0 = walk.X0, wz0 = walk.Z0, wdx = walk.DirX, wdz = walk.DirZ;

            Vector3 WPt(float t, float side, float y) =>
                new Vector3(wx0 + wdx * t + perpX * side, y, wz0 + wdz * t + perpZ * side);

            for (int k = 0; k < steps.Length; k++)
            {
                var st = steps[k];
                float yTop = st.TreadY;
                float yUnderTread = yTop - treadThick;
                float yBot = Mathf.Min(st.RiserBottomY, yUnderTread - 0.12f);

                // Horizontal flagstone tread cap.
                var tL0 = WPt(st.T0, -hw, yTop);
                var tR0 = WPt(st.T0, hw, yTop);
                var tL1 = WPt(st.T1, -hw, yTop);
                var tR1 = WPt(st.T1, hw, yTop);
                var uL0 = WPt(st.T0, -hw, yUnderTread);
                var uR0 = WPt(st.T0, hw, yUnderTread);
                var uL1 = WPt(st.T1, -hw, yUnderTread);
                var uR1 = WPt(st.T1, hw, yUnderTread);

                AddFlatQuad(treadAcc, tL0, tL1, tR1, tR0, Vector3.Up);
                AddFlatQuad(treadAcc, tL1, tR1, uR1, uL1, fwdN);
                AddFlatQuad(treadAcc, tR0, tL0, uL0, uR0, backN);
                AddFlatQuad(treadAcc, tL0, tL1, uL1, uL0, leftN);
                AddFlatQuad(treadAcc, tR1, tR0, uR0, uR1, rightN);

                // Grounded stone riser & side cheeks extending deep below terrain.
                var bL0 = WPt(st.T0, -hw, yBot);
                var bR0 = WPt(st.T0, hw, yBot);
                var bL1 = WPt(st.T1, -hw, yBot);
                var bR1 = WPt(st.T1, hw, yBot);
                AddFlatQuad(riserAcc, uL1, uR1, bR1, bL1, fwdN);
                AddFlatQuad(riserAcc, uR0, uL0, bL0, bR0, backN);
                AddFlatQuad(riserAcc, uL0, uL1, bL1, bL0, leftN);
                AddFlatQuad(riserAcc, uR1, uR0, bR0, bR1, rightN);
            }

            // Flanking low stone cheek curbs / stringers along both sides of the stair flight (per step so curved hills stay grounded).
            if (!cheap)
            {
                const float stringerW = 0.14f;
                const float stringerAbove = 0.085f;

                for (int sideSign = -1; sideSign <= 1; sideSign += 2)
                {
                    float sIn = sideSign * hw;
                    float sOut = sideSign * (hw + stringerW);
                    var sideDir = new Vector3(perpX * sideSign, 0f, perpZ * sideSign);

                    for (int k = 0; k < steps.Length; k++)
                    {
                        var st = steps[k];
                        float y0 = (k > 0 ? Mathf.Max(steps[k - 1].TreadY, st.TreadY) : st.TreadY) + stringerAbove;
                        float y1 = (k + 1 < steps.Length ? Mathf.Max(st.TreadY, steps[k + 1].TreadY) : st.TreadY) + stringerAbove;
                        float b0 = Mathf.Min(st.RiserBottomY,
                            RoadGeometry.SurfaceMinY(map, walk.X0 + walk.DirX * st.T0 + perpX * sOut, walk.Z0 + walk.DirZ * st.T0 + perpZ * sOut) - RoadGeometry.CurbRetainingSink);
                        float b1 = Mathf.Min(st.RiserBottomY,
                            RoadGeometry.SurfaceMinY(map, walk.X0 + walk.DirX * st.T1 + perpX * sOut, walk.Z0 + walk.DirZ * st.T1 + perpZ * sOut) - RoadGeometry.CurbRetainingSink);

                        var pIn0 = WPt(st.T0, sIn, y0);
                        var pIn1 = WPt(st.T1, sIn, y1);
                        var pOut0 = WPt(st.T0, sOut, y0);
                        var pOut1 = WPt(st.T1, sOut, y1);
                        var qIn0 = WPt(st.T0, sIn, b0);
                        var qIn1 = WPt(st.T1, sIn, b1);
                        var qOut0 = WPt(st.T0, sOut, b0);
                        var qOut1 = WPt(st.T1, sOut, b1);

                        var slopeVec = (pIn1 - pIn0).Normalized();
                        var capN = sideDir.Cross(slopeVec);
                        if (capN.Y < 0f) capN = -capN;
                        capN = capN.LengthSquared() > 1e-6f ? capN.Normalized() : Vector3.Up;

                        AddFlatQuad(riserAcc, pIn0, pIn1, pOut1, pOut0, capN);
                        AddFlatQuad(riserAcc, pOut0, pOut1, qOut1, qOut0, sideDir);
                        AddFlatQuad(riserAcc, pIn1, pIn0, qIn0, qIn1, -sideDir);
                        if (k == 0) AddFlatQuad(riserAcc, pOut0, pIn0, qIn0, qOut0, backN);
                        if (k == steps.Length - 1) AddFlatQuad(riserAcc, pIn1, pOut1, qOut1, qIn1, fwdN);
                    }
                }
            }
        }

        private static void AddSmoothTopQuad(ChunkAccumulator acc, Vector3 a, Vector3 bPt, Vector3 c, Vector3 d, Vector3 nA, Vector3 nB)
        {
            var b = acc.Builder;
            int i0 = b.Add(a, nA, new Vector2(a.X / 1.5f, a.Z / 1.5f));
            int i1 = b.Add(bPt, nB, new Vector2(bPt.X / 1.5f, bPt.Z / 1.5f));
            int i2 = b.Add(c, nB, new Vector2(c.X / 1.5f, c.Z / 1.5f));
            int i3 = b.Add(d, nA, new Vector2(d.X / 1.5f, d.Z / 1.5f));
            b.Quad(i0, i1, i2, i3);
            acc.HasGeometry = true;
        }

        private static void AddFlatQuad(ChunkAccumulator acc, Vector3 a, Vector3 bPt, Vector3 c, Vector3 d, Vector3 normal)
        {
            var b = acc.Builder;
            int i0 = b.Add(a, normal, new Vector2(a.X + a.Z, a.Y));
            int i1 = b.Add(bPt, normal, new Vector2(bPt.X + bPt.Z, bPt.Y));
            int i2 = b.Add(c, normal, new Vector2(c.X + c.Z, c.Y));
            int i3 = b.Add(d, normal, new Vector2(d.X + d.Z, d.Y));
            b.Quad(i0, i1, i2, i3);
            acc.HasGeometry = true;
        }
    }
}
