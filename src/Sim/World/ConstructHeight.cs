using System;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Sim.World
{
    /// <summary>
    /// Shared, pure deterministic whole-centimetre height, slope-connection, and vertical logistics
    /// reach helpers (ADR-0006). Used by both Sim (belts, pipes, inserters, sorters, depots, vehicle
    /// depots, player belt-riding) and Client (<c>ConstructSeating</c>, sloped belt/pipe rendering)
    /// so server and client agree to the centimetre on every construct pad, belt deck, and pipe axis.
    /// </summary>
    public static class ConstructHeight
    {
        /// <summary>Top of a belt's running surface above its tile base in whole cm (0.36 m, matching <see cref="BeltNetwork.SurfaceHeight"/>).</summary>
        public const int BeltSurfaceCm = 36;

        /// <summary>Vertical height of one elevated belt level in whole cm (2.20 m, matching <see cref="BeltNetwork.LevelHeight"/>).</summary>
        public const int BeltLevelCm = 220;

        /// <summary>Vertical height of one half-level step in whole cm (1.10 m).</summary>
        public const int BeltHalfLevelCm = 110;

        /// <summary>Centre axis height of a pneumatic pipe above its tile base in whole cm (0.50 m).</summary>
        public const int PipeAxisCm = 50;

        /// <summary>Pipe axis height in metres (<see cref="PipeAxisCm"/> / 100).</summary>
        public const float PipeAxis = PipeAxisCm / 100f;

        /// <summary>
        /// Maximum vertical delta in whole cm between adjacent ground/sloped belt decks to connect
        /// directly (~20° over a 2 m tile, matching <see cref="BuildRules.BeltMaxSlopeCm"/> = 73 cm).
        /// </summary>
        public const int BeltMaxStepCm = BuildRules.BeltMaxSlopeCm;

        /// <summary>
        /// Maximum vertical delta in whole cm between adjacent pipe tiles to join
        /// (~35° over a 2 m tile, matching <see cref="IslandTerrain.CliffSlopeCm"/> = 140 cm).
        /// </summary>
        public const int PipeMaxStepCm = IslandTerrain.CliffSlopeCm;

        /// <summary>
        /// Maximum vertical delta in whole cm for logistics endpoint handoffs (inserters, pipe outlets,
        /// pipe inlets, Address Sorter inputs/outputs, Depots, Vehicle Depot / Small Port bays,
        /// mailboxes, and Intake outfeed). Covers gentle slopes and 2-tile long inserters while
        /// rejecting elevated level-1 belts (+220 cm) on flat ground and steep cliffs.
        /// </summary>
        public const int LogisticsReachCm = 125;

        /// <summary>
        /// True for solid and multi-tile land constructs seated on a deterministic pad (sorters, depots,
        /// vehicle depots, turrets, inserters, solid 1×1s, walls/gates, and Small Port land quay rows).
        /// False for belts, splitters/mergers, straight/underground pipes, piers, and boats.
        /// </summary>
        public static bool UsesPad(BuildingDef def)
        {
            if (def.Carries || def.OnWater) return false;
            if (def.PipeRole == PipeRole.Pipe || def.PipeRole == PipeRole.Underground) return false;
            return true;
        }

        /// <summary>
        /// Computes the rotation-aware axis-aligned tile bounds of a construct's pad footprint using
        /// <see cref="Construct.TileOf"/>. For a Small Port only the land quay rows
        /// (<see cref="BuildRules.PortQuayRows"/>) are included; deep-water rows are excluded.
        /// </summary>
        public static void GetPadTileBounds(
            BuildingDef def, int tx, int tz, int rotation,
            out int minTx, out int maxTx, out int minTz, out int maxTz)
        {
            int length = def.IsPort ? Math.Min(def.Length, BuildRules.PortQuayRows) : Math.Max(1, def.Length);
            int width = Math.Max(1, def.Width);
            minTx = int.MaxValue;
            maxTx = int.MinValue;
            minTz = int.MaxValue;
            maxTz = int.MinValue;
            for (int across = 0; across < width; across++)
            {
                for (int along = 0; along < length; along++)
                {
                    var (x, z) = Construct.TileOf(tx, tz, rotation, along, across);
                    if (x < minTx) minTx = x;
                    if (x > maxTx) maxTx = x;
                    if (z < minTz) minTz = z;
                    if (z > maxTz) maxTz = z;
                }
            }
        }

        /// <summary>
        /// Samples all unique heightfield grid corners covering a construct's pad footprint and
        /// computes the unclamped rounded mean in whole centimetres via <see cref="PlayableRelief.DivRH"/>
        /// (ADR-0006).
        /// </summary>
        public static void SamplePadCornersCm(
            WorldMap map, BuildingDef def, int tx, int tz, int rotation,
            out int padCm, out int minCm, out int maxCm)
        {
            if (map.Relief == null || map.Cols <= 0 || map.Rows <= 0)
            {
                padCm = 0;
                minCm = 0;
                maxCm = 0;
                return;
            }

            GetPadTileBounds(def, tx, tz, rotation, out int minTx, out int maxTx, out int minTz, out int maxTz);
            int cx0 = Math.Clamp(minTx, 0, map.Cols);
            int cx1 = Math.Clamp(maxTx + 1, 0, map.Cols);
            int cz0 = Math.Clamp(minTz, 0, map.Rows);
            int cz1 = Math.Clamp(maxTz + 1, 0, map.Rows);

            long sum = 0;
            long count = 0;
            int lo = int.MaxValue;
            int hi = int.MinValue;
            for (int cz = cz0; cz <= cz1; cz++)
            {
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    int h = map.CornerHeightCm(cx, cz);
                    sum += h;
                    count++;
                    if (h < lo) lo = h;
                    if (h > hi) hi = h;
                }
            }

            if (count == 0)
            {
                padCm = 0;
                minCm = 0;
                maxCm = 0;
                return;
            }

            padCm = (int)PlayableRelief.DivRH(sum, count);
            minCm = lo;
            maxCm = hi;
        }

        /// <summary>Terrain ground height at the centre of tile (<paramref name="tx"/>, <paramref name="tz"/>) in whole cm (0 on flat maps).</summary>
        public static int TileGroundCm(WorldMap map, int tx, int tz) =>
            map.Relief == null ? 0 : map.HeightCmAt(BuildRules.TileCentre(tx), BuildRules.TileCentre(tz));

        /// <summary>Terrain ground height at the centre of flat tile index <paramref name="tile"/> in whole cm (0 on flat maps).</summary>
        public static int TileGroundCm(WorldMap map, int tile) =>
            map.Relief == null || tile < 0 || map.Cols <= 0
                ? 0
                : map.HeightCmAt(BuildRules.TileCentre(tile % map.Cols), BuildRules.TileCentre(tile / map.Cols));

        /// <summary>
        /// Deterministic base height in whole centimetres for a construct at (<paramref name="tx"/>, <paramref name="tz"/>).
        /// Solid/multi-tile constructs sit at their unclamped footprint corner mean; boats return 0 datum;
        /// belts, splitters, mergers, straight/underground pipes, and piers sit at tile-centre ground height
        /// (which for 1×1 tiles also equals the 4-corner rounded mean).
        /// </summary>
        public static int ConstructBaseCm(WorldMap map, BuildingDef def, int tx, int tz, int rotation)
        {
            if (def.Behaviour == BuildingBehaviour.Boat) return 0;
            if (map.Relief == null || map.Cols <= 0 || map.Rows <= 0) return 0;
            if (UsesPad(def))
            {
                SamplePadCornersCm(map, def, tx, tz, rotation, out int padCm, out _, out _);
                return padCm;
            }
            return map.HeightCmAt(BuildRules.TileCentre(tx), BuildRules.TileCentre(tz));
        }

        /// <inheritdoc cref="ConstructBaseCm(WorldMap, BuildingDef, int, int, int)"/>
        public static int ConstructBaseCm(WorldMap map, Construct c) =>
            ConstructBaseCm(map, c.Def, c.Tx, c.Tz, c.Rotation);

        /// <summary>Deterministic base height in metres for a construct placement.</summary>
        public static float ConstructBaseY(WorldMap map, BuildingDef def, int tx, int tz, int rotation) =>
            ConstructBaseCm(map, def, tx, tz, rotation) / 100f;

        /// <summary>Deterministic base height in metres for a built construct.</summary>
        public static float ConstructBaseY(WorldMap map, Construct c) =>
            ConstructBaseCm(map, c.Def, c.Tx, c.Tz, c.Rotation) / 100f;

        /// <summary>Deck height in whole cm of a belt tile at half-level <paramref name="halfLevel"/>.</summary>
        public static int BeltDeckCm(WorldMap map, int tx, int tz, int halfLevel) =>
            TileGroundCm(map, tx, tz) + halfLevel * BeltHalfLevelCm + BeltSurfaceCm;

        /// <summary>Deck height in whole cm of a belt tile index at half-level <paramref name="halfLevel"/>.</summary>
        public static int BeltDeckCm(WorldMap map, int tile, int halfLevel) =>
            TileGroundCm(map, tile) + halfLevel * BeltHalfLevelCm + BeltSurfaceCm;

        /// <summary>Entry deck height in whole cm of belt tile <paramref name="tile"/>.</summary>
        public static int BeltInDeckCm(WorldMap map, ConstructField field, int tile) =>
            BeltDeckCm(map, tile, field.BeltInLevel(tile));

        /// <summary>Exit deck height in whole cm of belt tile <paramref name="tile"/>.</summary>
        public static int BeltOutDeckCm(WorldMap map, ConstructField field, int tile) =>
            BeltDeckCm(map, tile, field.BeltOutLevel(tile));

        /// <summary>Entry deck height in whole cm of belt tile (<paramref name="tx"/>, <paramref name="tz"/>).</summary>
        public static int BeltInDeckCm(WorldMap map, ConstructField field, int tx, int tz) =>
            BeltDeckCm(map, tx, tz, field.BeltInLevel(tx, tz));

        /// <summary>Exit deck height in whole cm of belt tile (<paramref name="tx"/>, <paramref name="tz"/>).</summary>
        public static int BeltOutDeckCm(WorldMap map, ConstructField field, int tx, int tz) =>
            BeltDeckCm(map, tx, tz, field.BeltOutLevel(tx, tz));

        /// <summary>Pipe axis height in whole cm at the centre of tile (<paramref name="tx"/>, <paramref name="tz"/>).</summary>
        public static int PipeAxisCmAt(WorldMap map, int tx, int tz) => TileGroundCm(map, tx, tz) + PipeAxisCm;

        /// <summary>Pipe axis height in whole cm at the centre of flat tile index <paramref name="tile"/>.</summary>
        public static int PipeAxisCmAt(WorldMap map, int tile) => TileGroundCm(map, tile) + PipeAxisCm;

        /// <summary>Pipe axis height in metres at the centre of tile (<paramref name="tx"/>, <paramref name="tz"/>).</summary>
        public static float PipeAxisYAt(WorldMap map, int tx, int tz) => PipeAxisCmAt(map, tx, tz) / 100f;

        /// <summary>Pipe axis height in metres at the centre of flat tile index <paramref name="tile"/>.</summary>
        public static float PipeAxisYAt(WorldMap map, int tile) => PipeAxisCmAt(map, tile) / 100f;

        /// <summary>
        /// Deterministic logistics port height in whole cm for a non-belt construct (Depot, Address Sorter,
        /// Chest, Inserter, Pipe Inlet/Outlet, Vehicle Depot, Small Port, Oil Pump): pad base height plus
        /// <see cref="PipeAxisCm"/> for pipe endpoints or <see cref="BeltSurfaceCm"/> for ground-level
        /// belt/container/inserter endpoints.
        /// </summary>
        public static int LogisticsPortCm(WorldMap map, Construct c)
        {
            int offset = c.Def.Behaviour == BuildingBehaviour.Pipe ? PipeAxisCm : BeltSurfaceCm;
            return ConstructBaseCm(map, c) + offset;
        }

        /// <summary>Deterministic logistics port height in whole cm for a ground fixture (mailbox, Intake, free-standing vehicle).</summary>
        public static int GroundPortCm(WorldMap map, float x, float z) =>
            (map.Relief == null ? 0 : map.HeightCmAt(x, z)) + BeltSurfaceCm;

        /// <summary>True when two logistics endpoints are within vertical reach (<see cref="LogisticsReachCm"/>).</summary>
        public static bool WithinLogisticsReach(int aCm, int bCm) =>
            Math.Abs(aCm - bCm) <= LogisticsReachCm;

        /// <summary>
        /// Computes the whole-level shift <paramref name="levelShift"/> between exit tile <paramref name="fromTile"/>
        /// of construct <paramref name="fromC"/> and entry tile <paramref name="toTile"/> of construct <paramref name="toC"/>
        /// for <see cref="BeltLevels.Solve"/>. Returns false when no integer level assignment can bring their
        /// decks within <see cref="BeltMaxStepCm"/> (73 cm), or when a ground-level step would silently lift a
        /// plain ground belt off a cliff without a raised-belt or ramp piece.
        /// </summary>
        public static bool TryBeltLevelShift(
            WorldMap map, int fromTile, int toTile, BuildingDef toDef, out sbyte levelShift)
        {
            if (map.Relief == null)
            {
                levelShift = 0;
                return true;
            }
            int diffCm = TileGroundCm(map, fromTile) - TileGroundCm(map, toTile);
            int shift = (int)PlayableRelief.DivRH(diffCm, BeltLevelCm);
            int residual = Math.Abs(diffCm - shift * BeltLevelCm);
            if (residual > BeltMaxStepCm)
            {
                levelShift = 0;
                return false;
            }
            // A downward terrain jump (shift > 0) may raise a ramp or elevated belt onto its natural level,
            // but must never silently lift an ordinary ground belt (Level == 0, non-ramp) off a cliff.
            if (shift > 0 && !toDef.Ramp && toDef.Level == 0)
            {
                levelShift = 0;
                return false;
            }
            if (shift < sbyte.MinValue || shift > sbyte.MaxValue)
            {
                levelShift = 0;
                return false;
            }
            levelShift = (sbyte)shift;
            return true;
        }

        /// <summary>
        /// Deterministic vertical belt-to-belt connection check between tile <paramref name="fromTile"/>
        /// (at <paramref name="outHalf"/>) and adjacent tile <paramref name="toTile"/> (at <paramref name="inHalf"/>).
        /// On flat maps this is exact equality <c>outHalf == inHalf</c>; on relief maps distinct belt
        /// constructs connect iff both endpoints are whole-level (even half-levels) and their tile-centre
        /// deck height delta is within <see cref="BeltMaxStepCm"/> (73 cm, ~20°).
        /// </summary>
        public static bool BeltsConnectVertically(
            WorldMap map, Construct a, int fromTile, int outHalf, Construct b, int toTile, int inHalf)
        {
            if (ReferenceEquals(a, b)) return outHalf == inHalf;
            if (map.Relief == null) return outHalf == inHalf;
            if (((outHalf | inHalf) & 1) != 0) return false;
            int outCm = BeltDeckCm(map, fromTile, outHalf);
            int inCm = BeltDeckCm(map, toTile, inHalf);
            return Math.Abs(outCm - inCm) <= BeltMaxStepCm;
        }

        /// <summary>
        /// Deterministic vertical pipe-to-pipe join check between adjacent tiles <paramref name="fromTile"/>
        /// and <paramref name="toTile"/>. Returns true immediately on flat maps; on relief maps blocks joins
        /// across cliff tiles or height deltas exceeding <see cref="PipeMaxStepCm"/> (140 cm).
        /// </summary>
        public static bool PipesConnectVertically(WorldMap map, int fromTile, int toTile)
        {
            if (map.Relief == null) return true;
            int cols = map.Cols;
            int ax = fromTile % cols, az = fromTile / cols;
            int bx = toTile % cols, bz = toTile / cols;
            if (map.IsCliff(ax, az) || map.IsCliff(bx, bz)) return false;
            int delta = Math.Abs(PipeAxisCmAt(map, ax, az) - PipeAxisCmAt(map, bx, bz));
            return delta <= PipeMaxStepCm;
        }

        /// <summary>True if <paramref name="def"/> is a splitter or merger (level pad across all ports).</summary>
        public static bool IsBeltPad(BuildingDef def) =>
            def.Behaviour == BuildingBehaviour.Splitter || def.Behaviour == BuildingBehaviour.Merger;

        /// <summary>
        /// Derives the entry flow direction (0..3) of belt tile (<paramref name="tx"/>, <paramref name="tz"/>)
        /// purely from <see cref="ConstructField"/> and <see cref="WorldMap"/>, matching <see cref="BeltNetwork"/>.
        /// </summary>
        public static int DeriveBeltInDir(WorldMap map, ConstructField field, int tx, int tz)
        {
            var c = field.At(tx, tz);
            if (c == null || !c.Def.Carries) return 0;
            int outDir = c.Rotation & 3;
            if (c.Def.Behaviour != BuildingBehaviour.Belt || c.Def.Ramp) return outDir;
            int cols = map.Cols;
            int tile = tz * cols + tx;
            int inHalf = field.BeltInLevel(tile);
            int mask = 0;
            int intakeTx = (int)MathF.Floor(map.PostOffice.IntakeX / SimConstants.TileSize);
            int intakeTz = (int)MathF.Floor(map.PostOffice.IntakeZ / SimConstants.TileSize);
            if (tx == intakeTx && tz == intakeTz - 1 && outDir == BeltNetwork.OutfeedRotation
                && (inHalf & 1) == 0
                && WithinLogisticsReach(BeltDeckCm(map, tx, tz, inHalf), GroundPortCm(map, map.PostOffice.IntakeX, map.PostOffice.IntakeZ)))
            {
                mask |= 1 << BeltNetwork.OutfeedRotation;
            }
            for (int d = 0; d < 4; d++)
            {
                if (d == ((outDir + 2) & 3)) continue;
                int fx = tx - BeltNetwork.Dirs[d].Dx;
                int fz = tz - BeltNetwork.Dirs[d].Dz;
                if (!map.InBounds(fx, fz)) continue;
                var prev = field.At(fx, fz);
                if (prev == null) continue;
                if (prev.Def.Carries)
                {
                    if (OutputsToward(prev, fx, fz, d)
                        && BeltsConnectVertically(map, prev, fz * cols + fx, field.BeltOutLevel(fx, fz), c, tile, inHalf))
                        mask |= 1 << d;
                }
                else if (prev.Def.Behaviour == BuildingBehaviour.Sorter && (inHalf & 1) == 0)
                {
                    for (int port = 0; port < SorterNode.Ports; port++)
                    {
                        var (along, across, pdir) = SorterNode.Port(port, prev.Facing);
                        if (pdir != d) continue;
                        var (sx, sz) = Construct.TileOf(prev.Tx, prev.Tz, prev.Facing, along, across);
                        if (sx == fx && sz == fz && WithinLogisticsReach(LogisticsPortCm(map, prev), BeltDeckCm(map, tx, tz, inHalf)))
                            mask |= 1 << d;
                    }
                }
            }
            if ((mask & (1 << outDir)) != 0) return outDir;
            int leftIn = (outDir + 1) & 3, rightIn = (outDir + 3) & 3;
            bool leftFed = (mask & (1 << leftIn)) != 0;
            bool rightFed = (mask & (1 << rightIn)) != 0;
            if (leftFed && !rightFed) return leftIn;
            if (rightFed && !leftFed) return rightIn;
            return outDir;
        }

        private static bool OutputsToward(Construct c, int tx, int tz, int dir)
        {
            int r = c.Rotation & 3;
            if (c.Def.Ramp) return dir == r && c.IndexOf(tx, tz) == c.Def.Length - 1;
            if (c.Def.Behaviour == BuildingBehaviour.Splitter)
                return dir == r || dir == ((r + 3) & 3) || dir == ((r + 1) & 3);
            return dir == r;
        }

        private static bool AcceptsFromDir(Construct c, int tx, int tz, int dir)
        {
            if (c.Def.Ramp) return dir == (c.Rotation & 3) && c.IndexOf(tx, tz) == 0;
            return BeltLevels.AcceptsDir(c, dir);
        }

        /// <summary>
        /// Computes the continuous running-surface Y heights (<paramref name="yIn"/> at entry edge,
        /// <paramref name="yCenter"/> at tile centre, <paramref name="yOut"/> at exit edge) for a
        /// belt-carrying construct on tile (<paramref name="tx"/>, <paramref name="tz"/>).
        /// Shared by <see cref="Players.PlayerMovement"/>, <see cref="BeltNetwork"/>, and Client rendering
        /// so riders, belt items, and sloped belt geometry all follow the exact same deck surface.
        /// </summary>
        public static void BeltTileDeckY(
            WorldMap map, ConstructField field, int tx, int tz, int inDir,
            out float yIn, out float yCenter, out float yOut)
        {
            int inHalf = field.BeltInLevel(tx, tz);
            int outHalf = field.BeltOutLevel(tx, tz);
            if (map.Relief == null)
            {
                yIn = BeltNetwork.SurfaceHeight + inHalf * 0.5f * BeltNetwork.LevelHeight;
                yOut = BeltNetwork.SurfaceHeight + outHalf * 0.5f * BeltNetwork.LevelHeight;
                yCenter = 0.5f * (yIn + yOut);
                return;
            }

            var c = field.At(tx, tz);
            if (c == null || !c.Def.Carries)
            {
                yIn = yCenter = yOut = map.HeightAt(BuildRules.TileCentre(tx), BuildRules.TileCentre(tz)) + BeltNetwork.SurfaceHeight;
                return;
            }

            // Splitters & mergers sit on a level deterministic pad so all ports share one deck height.
            if (IsBeltPad(c.Def))
            {
                float padY = BeltDeckCm(map, tx, tz, inHalf) / 100f;
                yIn = yCenter = yOut = padY;
                return;
            }

            // 2-tile Belt Ramp: continuous linear slope from entry seam of tile 0 to exit seam of tile 1.
            if (c.Def.Ramp)
            {
                RampDeckEndpointsY(map, field, c, out float rampStartY, out float rampEndY);
                float rampMidY = 0.5f * (rampStartY + rampEndY);
                if (c.IndexOf(tx, tz) == 0)
                {
                    yIn = rampStartY;
                    yOut = rampMidY;
                    yCenter = 0.5f * (yIn + yOut);
                }
                else
                {
                    yIn = rampMidY;
                    yOut = rampEndY;
                    yCenter = 0.5f * (yIn + yOut);
                }
                return;
            }

            // Regular belt tile (ground or elevated): tile centre at ground + surface + level, seams
            // smoothly joined to connected neighbours (or level pad height at splitter/merger edges).
            const float half = SimConstants.TileSize * 0.5f;
            float cx = BuildRules.TileCentre(tx), cz = BuildRules.TileCentre(tz);
            int cols = map.Cols;
            int tile = tz * cols + tx;
            int outDir = c.Rotation & 3;
            int entryDir = inDir & 3;
            yCenter = BeltDeckCm(map, tx, tz, inHalf) / 100f;

            // Entry edge (facing -entryDir from tile centre).
            var (idx, idz) = BeltNetwork.Dirs[entryDir];
            int px = tx - idx, pz = tz - idz;
            if (map.InBounds(px, pz) && field.At(px, pz) is { } prev && prev.Def.Carries
                && OutputsToward(prev, px, pz, entryDir)
                && BeltsConnectVertically(map, prev, pz * cols + px, field.BeltOutLevel(px, pz), c, tile, inHalf))
            {
                float prevOutY = BeltDeckCm(map, px, pz, field.BeltOutLevel(px, pz)) / 100f;
                yIn = IsBeltPad(prev.Def) ? prevOutY : 0.5f * (prevOutY + yCenter);
            }
            else
            {
                yIn = map.HeightAt(cx - idx * half, cz - idz * half) + BeltNetwork.SurfaceHeight + inHalf * 0.5f * BeltNetwork.LevelHeight;
            }

            // Exit edge (facing +outDir from tile centre).
            var (odx, odz) = BeltNetwork.Dirs[outDir];
            int nx = tx + odx, nz = tz + odz;
            if (map.InBounds(nx, nz) && field.At(nx, nz) is { } next && next.Def.Carries
                && AcceptsFromDir(next, nx, nz, outDir)
                && BeltsConnectVertically(map, c, tile, outHalf, next, nz * cols + nx, field.BeltInLevel(nx, nz)))
            {
                float nextInY = BeltDeckCm(map, nx, nz, field.BeltInLevel(nx, nz)) / 100f;
                yOut = IsBeltPad(next.Def) ? nextInY : 0.5f * (yCenter + nextInY);
            }
            else
            {
                yOut = map.HeightAt(cx + odx * half, cz + odz * half) + BeltNetwork.SurfaceHeight + outHalf * 0.5f * BeltNetwork.LevelHeight;
            }
        }

        /// <summary>Computes the world Y at the entry edge (back of tile 0) and exit edge (front of last tile) of a Belt Ramp.</summary>
        public static void RampDeckEndpointsY(WorldMap map, ConstructField field, Construct ramp, out float startY, out float endY)
        {
            int t0x = ramp.Tx, t0z = ramp.Tz;
            var (t1x, t1z) = ramp.TileAt(ramp.Def.Length - 1);
            int inHalf = field.BeltInLevel(t0x, t0z);
            int outHalf = field.BeltOutLevel(t1x, t1z);
            if (map.Relief == null)
            {
                startY = BeltNetwork.SurfaceHeight + inHalf * 0.5f * BeltNetwork.LevelHeight;
                endY = BeltNetwork.SurfaceHeight + outHalf * 0.5f * BeltNetwork.LevelHeight;
                return;
            }
            const float half = SimConstants.TileSize * 0.5f;
            int cols = map.Cols;
            int dir = ramp.Facing;
            var (dx, dz) = BeltNetwork.Dirs[dir];
            float entryBaseY = BeltDeckCm(map, t0x, t0z, inHalf) / 100f;
            float exitBaseY = BeltDeckCm(map, t1x, t1z, outHalf) / 100f;

            int px = t0x - dx, pz = t0z - dz;
            if (map.InBounds(px, pz) && field.At(px, pz) is { } prev && prev.Def.Carries
                && OutputsToward(prev, px, pz, dir)
                && BeltsConnectVertically(map, prev, pz * cols + px, field.BeltOutLevel(px, pz), ramp, t0z * cols + t0x, inHalf))
            {
                float prevOutY = BeltDeckCm(map, px, pz, field.BeltOutLevel(px, pz)) / 100f;
                startY = IsBeltPad(prev.Def) ? prevOutY : 0.5f * (prevOutY + entryBaseY);
            }
            else
            {
                startY = map.HeightAt(BuildRules.TileCentre(t0x) - dx * half, BuildRules.TileCentre(t0z) - dz * half)
                    + BeltNetwork.SurfaceHeight + inHalf * 0.5f * BeltNetwork.LevelHeight;
            }

            int nx = t1x + dx, nz = t1z + dz;
            if (map.InBounds(nx, nz) && field.At(nx, nz) is { } next && next.Def.Carries
                && AcceptsFromDir(next, nx, nz, dir)
                && BeltsConnectVertically(map, ramp, t1z * cols + t1x, outHalf, next, nz * cols + nx, field.BeltInLevel(nx, nz)))
            {
                float nextInY = BeltDeckCm(map, nx, nz, field.BeltInLevel(nx, nz)) / 100f;
                endY = IsBeltPad(next.Def) ? nextInY : 0.5f * (exitBaseY + nextInY);
            }
            else
            {
                endY = map.HeightAt(BuildRules.TileCentre(t1x) + dx * half, BuildRules.TileCentre(t1z) + dz * half)
                    + BeltNetwork.SurfaceHeight + outHalf * 0.5f * BeltNetwork.LevelHeight;
            }
        }

        /// <summary>
        /// Evaluates the interpolated belt deck surface Y at normalized travel fraction <paramref name="t"/> ∈ [0, 1]
        /// along tile (<paramref name="tx"/>, <paramref name="tz"/>) (for both straight belts and helical corner arcs).
        /// </summary>
        public static float SampleBeltDeckY(
            WorldMap map, ConstructField field, int tx, int tz, int inDir, float t, float x, float z)
        {
            BeltTileDeckY(map, field, tx, tz, inDir, out float yIn, out float yCenter, out float yOut);
            float u = Math.Clamp(t, 0f, 1f);
            return u <= 0.5f
                ? yIn + (yCenter - yIn) * (u * 2f)
                : yCenter + (yOut - yCenter) * ((u - 0.5f) * 2f);
        }

        /// <summary>
        /// Evaluates the interpolated running-surface world Y of a belt construct at world point
        /// (<paramref name="x"/>, <paramref name="z"/>) on tile (<paramref name="tx"/>, <paramref name="tz"/>).
        /// </summary>
        public static float BeltSurfaceYAtPoint(WorldMap map, ConstructField field, Construct c, int tx, int tz, float x, float z)
        {
            const float tile = SimConstants.TileSize;
            int outDir = c.Rotation & 3;
            int inDir = map.Relief == null ? outDir : DeriveBeltInDir(map, field, tx, tz);
            float t;
            if (c.Def.Behaviour == BuildingBehaviour.Belt && !c.Def.Ramp && BeltNetwork.TurnOf(inDir, outDir) != BeltNetwork.TurnNone)
            {
                const float half = tile * 0.5f;
                var (ux, uz) = BeltNetwork.Dirs[inDir & 3];
                var (vx, vz) = BeltNetwork.Dirs[outDir];
                float px = BuildRules.TileCentre(tx) + (-ux + vx) * half;
                float pz = BuildRules.TileCentre(tz) + (-uz + vz) * half;
                float rx = x - px, rz = z - pz;
                float alongEntry = rx * (-vx) + rz * (-vz);
                float alongExit = rx * ux + rz * uz;
                t = alongEntry <= 0f && alongExit <= 0f
                    ? 0.5f
                    : Math.Clamp(MathF.Atan2(MathF.Max(0f, alongExit), MathF.Max(0f, alongEntry)) / (MathF.PI * 0.5f), 0f, 1f);
            }
            else
            {
                float fx = Math.Clamp((x - tx * tile) / tile, 0f, 1f);
                float fz = Math.Clamp((z - tz * tile) / tile, 0f, 1f);
                t = outDir switch
                {
                    0 => fx,
                    1 => fz,
                    2 => 1f - fx,
                    _ => 1f - fz,
                };
            }
            return SampleBeltDeckY(map, field, tx, tz, inDir, t, x, z);
        }
    }
}
