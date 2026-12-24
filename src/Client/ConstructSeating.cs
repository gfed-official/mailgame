using System;
using System.Collections.Generic;
using System.Text;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client
{
    /// <summary>
    /// Pure, Godot-free terrain seating geometry for V-07 player-built constructs: deterministic
    /// unclamped footprint pads (rounded corner mean in whole centimetres per ADR-0006), concrete
    /// foundation skirts, stepped wall/gate base coverage, ghost height/skirt cache keys, and
    /// consistent <see cref="ConstructBaseY(WorldMap, Construct)"/> alignment for aim boxes, health
    /// bars, hit markers, turret seats, muzzles, and tracers.
    /// </summary>
    public static class ConstructSeating
    {
        public const float Tile = SimConstants.TileSize;

        /// <summary>Minimum required burial depth of a foundation skirt or stepped wall base below the lowest terrain corner (0.15 m).</summary>
        public const int MinSkirtSinkCm = 15;
        public const float MinSkirtSink = MinSkirtSinkCm / 100f;

        /// <summary>Concrete foundation skirt burial depth below the lowest terrain corner under a sloped footprint (0.25 m &gt;= 0.15 m).</summary>
        public const int SkirtSinkCm = 25;
        public const float SkirtSink = SkirtSinkCm / 100f;

        /// <summary>Stepped wall/gate base burial depth below the lowest terrain corner of a sloped wall tile (0.20 m &gt;= 0.15 m).</summary>
        public const int WallBaseSinkCm = 20;
        public const float WallBaseSink = WallBaseSinkCm / 100f;

        /// <summary>Small upward overlap into opaque built base plates so skirts never leave a hairline crack.</summary>
        public const float SkirtTopOverlap = 0.02f;

        /// <summary>Height of a turret's rotating head/muzzle pivot above its pad base (matches <c>ConstructsView.TurretHeadHeight</c>).</summary>
        public const float TurretHeadHeight = 1.45f;

        /// <summary>Vertical offset of a turret tracer's target point above ground or construct pad.</summary>
        public const float TracerTargetOffsetY = 1.1f;

        /// <summary>Vertical offsets above a construct's top for health bars, damage numbers, and attack markers (matches <c>ConstructHealthView</c>).</summary>
        public const float HealthBarOffsetY = 0.45f;
        public const float DamageNumberOffsetY = 0.2f;
        public const float AttackMarkerOffsetY = 1.7f;

        /// <summary>Deterministic vertical pad, skirt, and wall-base seating for a single construct or ghost tile.</summary>
        public readonly struct SeatingSpec
        {
            public readonly int BaseCm;
            public readonly int MinGroundCm;
            public readonly int MaxGroundCm;
            public readonly bool HasSkirt;
            public readonly int SkirtBottomCm;
            public readonly float SkirtCenterX;
            public readonly float SkirtCenterZ;
            public readonly float SkirtSizeX;
            public readonly float SkirtSizeZ;
            public readonly bool HasWallBase;
            public readonly int WallBaseBottomCm;

            public float BaseY => BaseCm / 100f;
            public float MinGroundY => MinGroundCm / 100f;
            public float MaxGroundY => MaxGroundCm / 100f;
            public float SkirtBottomY => SkirtBottomCm / 100f;
            public int SkirtDepthCm => HasSkirt ? BaseCm - SkirtBottomCm : 0;
            public float WallBaseBottomY => WallBaseBottomCm / 100f;
            public int BaseDropCm => HasWallBase ? BaseCm - WallBaseBottomCm : 0;
            public float BaseDrop => BaseDropCm / 100f;

            public SeatingSpec(
                int baseCm, int minGroundCm, int maxGroundCm,
                bool hasSkirt, int skirtBottomCm,
                float skirtCenterX, float skirtCenterZ, float skirtSizeX, float skirtSizeZ,
                bool hasWallBase, int wallBaseBottomCm)
            {
                BaseCm = baseCm;
                MinGroundCm = minGroundCm;
                MaxGroundCm = maxGroundCm;
                HasSkirt = hasSkirt;
                SkirtBottomCm = skirtBottomCm;
                SkirtCenterX = skirtCenterX;
                SkirtCenterZ = skirtCenterZ;
                SkirtSizeX = skirtSizeX;
                SkirtSizeZ = skirtSizeZ;
                HasWallBase = hasWallBase;
                WallBaseBottomCm = wallBaseBottomCm;
            }
        }

        /// <summary>
        /// True for solid and multi-tile land constructs seated on a deterministic pad (sorters, depots,
        /// vehicle depots, turrets, inserters, solid 1×1s, walls/gates, and Small Port land quay rows).
        /// False for belts, straight/underground pipes (V-08 scope), piers, and boats (water-anchored).
        /// </summary>
        public static bool UsesPad(BuildingDef def)
        {
            if (def.Carries || def.OnWater) return false;
            if (def.PipeRole == PipeRole.Pipe || def.PipeRole == PipeRole.Underground) return false;
            return true;
        }

        /// <summary>True for pad-seated constructs that receive a concrete/stone foundation skirt on sloped terrain.</summary>
        public static bool UsesFoundationSkirt(BuildingDef def) => UsesPad(def) && !def.Joins;

        /// <summary>True for wall and gate constructs whose bases step per tile and extend below the lowest tile corner.</summary>
        public static bool UsesSteppedWallBase(BuildingDef def) => def.Joins;

        /// <summary>
        /// Computes the rotation-aware axis-aligned tile bounds of the construct's pad footprint using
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
        /// Samples all unique heightfield grid corners covering the construct's pad footprint and
        /// computes the unclamped rounded mean in whole centimetres via <see cref="PlayableRelief.DivRH"/>
        /// (ADR-0006). Unlike <see cref="WorldMap.BuildingPadCm(TileRect)"/>, this is not clamped to ±1 m.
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

        /// <summary>
        /// Deterministic base height in whole centimetres for a construct at (<paramref name="tx"/>, <paramref name="tz"/>).
        /// Solid/multi-tile constructs sit at their unclamped footprint corner mean; boats return 0 datum
        /// (so <c>RowboatHull</c>'s <c>BasinLevel</c> offset keeps them on the water); belts, straight/underground
        /// pipes, and piers keep tile-centre <see cref="WorldMap.HeightCmAt"/>.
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
        public static float ConstructBaseY(WorldMap map, BuildingDef def, int tx, int tz, int rotation) =>
            ConstructBaseCm(map, def, tx, tz, rotation) / 100f;

        /// <inheritdoc cref="ConstructBaseCm(WorldMap, BuildingDef, int, int, int)"/>
        public static int ConstructBaseCm(WorldMap map, Construct c) =>
            ConstructBaseCm(map, c.Def, c.Tx, c.Tz, c.Rotation);

        /// <summary>Deterministic base height in metres for a built construct or ruin.</summary>
        public static float ConstructBaseY(WorldMap map, Construct c) =>
            ConstructBaseCm(map, c.Def, c.Tx, c.Tz, c.Rotation) / 100f;

        /// <summary>Computes full deterministic pad, foundation skirt, and wall-base seating for a construct.</summary>
        public static SeatingSpec Compute(WorldMap map, Construct c) =>
            Compute(map, c.Def, c.Tx, c.Tz, c.Rotation);

        /// <summary>Computes full deterministic pad, foundation skirt, and wall-base seating for a construct placement.</summary>
        public static SeatingSpec Compute(WorldMap map, BuildingDef def, int tx, int tz, int rotation)
        {
            if (def.Behaviour == BuildingBehaviour.Boat)
                return new SeatingSpec(0, 0, 0, false, 0, 0f, 0f, 0f, 0f, false, 0);

            if (map.Relief == null || map.Cols <= 0 || map.Rows <= 0)
                return new SeatingSpec(0, 0, 0, false, 0, 0f, 0f, 0f, 0f, false, 0);

            if (!UsesPad(def))
            {
                int groundCm = map.HeightCmAt(BuildRules.TileCentre(tx), BuildRules.TileCentre(tz));
                return new SeatingSpec(groundCm, groundCm, groundCm, false, groundCm, 0f, 0f, 0f, 0f, false, groundCm);
            }

            SamplePadCornersCm(map, def, tx, tz, rotation, out int padCm, out int minCm, out int maxCm);
            bool sloped = maxCm > minCm;

            if (UsesSteppedWallBase(def))
            {
                int wallBotCm = sloped ? minCm - WallBaseSinkCm : padCm;
                return new SeatingSpec(padCm, minCm, maxCm, false, padCm, 0f, 0f, 0f, 0f, sloped, wallBotCm);
            }

            if (!sloped)
                return new SeatingSpec(padCm, minCm, maxCm, false, padCm, 0f, 0f, 0f, 0f, false, padCm);

            ComputeSkirtFootprint(def, tx, tz, rotation, out float cx, out float cz, out float sx, out float sz);
            int skirtBotCm = minCm - SkirtSinkCm;
            return new SeatingSpec(padCm, minCm, maxCm, true, skirtBotCm, cx, cz, sx, sz, false, padCm);
        }

        private static void ComputeSkirtFootprint(
            BuildingDef def, int tx, int tz, int rotation,
            out float cx, out float cz, out float sx, out float sz)
        {
            GetPadTileBounds(def, tx, tz, rotation, out int minTx, out int maxTx, out int minTz, out int maxTz);
            cx = (minTx + maxTx + 1) * 0.5f * Tile;
            cz = (minTz + maxTz + 1) * 0.5f * Tile;

            switch (def.Behaviour)
            {
                case BuildingBehaviour.Sorter:
                    sx = sz = 2f * Tile - 0.24f;
                    return;
                case BuildingBehaviour.Container when def.Width > 1:
                    sx = sz = 2f * Tile - 0.19f;
                    return;
                case BuildingBehaviour.VehicleDepot:
                    sx = sz = 3f * Tile - 0.16f;
                    return;
                case BuildingBehaviour.Port:
                {
                    int tilesX = maxTx - minTx + 1;
                    sx = tilesX == BuildRules.PortQuayRows ? 2f * Tile - 0.10f : 3f * Tile - 0.14f;
                    sz = tilesX == BuildRules.PortQuayRows ? 3f * Tile - 0.14f : 2f * Tile - 0.10f;
                    return;
                }
                case BuildingBehaviour.Turret:
                    sx = sz = 1.76f;
                    return;
                case BuildingBehaviour.Pump:
                    sx = sz = 1.86f;
                    return;
                case BuildingBehaviour.Inserter:
                    sx = sz = 1.26f;
                    return;
                case BuildingBehaviour.Spikes:
                    sx = sz = Tile - 0.29f;
                    return;
                case BuildingBehaviour.Alarm:
                    sx = sz = 0.56f;
                    return;
                case BuildingBehaviour.Container:
                {
                    bool alongX = (rotation & 1) == 0;
                    sx = alongX ? 0.94f : 0.64f;
                    sz = alongX ? 0.64f : 0.94f;
                    return;
                }
                case BuildingBehaviour.Pipe when def.PipeRole is PipeRole.Inlet or PipeRole.Outlet:
                {
                    int facing = rotation & 3;
                    int tubeSide = def.PipeRole == PipeRole.Inlet ? facing : (facing + 2) & 3;
                    int dx = tubeSide == 0 ? 1 : tubeSide == 2 ? -1 : 0;
                    int dz = tubeSide == 1 ? 1 : tubeSide == 3 ? -1 : 0;
                    cx -= dx * 0.25f;
                    cz -= dz * 0.25f;
                    sx = sz = 1.01f;
                    return;
                }
                case BuildingBehaviour.Pipe when def.PipeRole == PipeRole.Junction:
                    sx = sz = 0.34f;
                    return;
                default:
                    sx = (maxTx - minTx + 1) * Tile - 0.14f;
                    sz = (maxTz - minTz + 1) * Tile - 0.14f;
                    return;
            }
        }

        /// <summary>
        /// Deterministic world Y of the 4 cm footprint pad box drawn beneath tile index <paramref name="footprintIndex"/>
        /// of a ghost at (<paramref name="tx"/>, <paramref name="tz"/>). Pad-seated constructs place their land
        /// tile pads on the deterministic pad height (Small Port water rows stay at water datum 0); non-pad
        /// constructs (belts, ramps, straight/underground pipes) seat each footprint tile on its own ground height.
        /// </summary>
        public static int GhostFootprintPadCm(
            WorldMap map, BuildingDef def, int tx, int tz, int rotation, int footprintIndex, in SeatingSpec seating)
        {
            if (def.Behaviour == BuildingBehaviour.Boat) return 0;
            int along = footprintIndex % Math.Max(1, def.Length);
            int across = footprintIndex / Math.Max(1, def.Length);
            if (def.IsPort && along >= BuildRules.PortQuayRows) return 0;
            if (UsesPad(def)) return seating.BaseCm;
            if (map.Relief == null) return 0;
            var (ftx, ftz) = Construct.TileOf(tx, tz, rotation, along, across);
            return map.HeightCmAt(BuildRules.TileCentre(ftx), BuildRules.TileCentre(ftz));
        }

        /// <summary>
        /// Builds the geometry-dependent cache key for <c>ConstructsView.RefreshGhost</c>, encoding
        /// relative tile offsets, validity states, belt directions/levels, per-tile base height deltas,
        /// skirt/wall-base depths, and multi-tile footprint pad height deltas in whole centimetres.
        /// Moving a ghost across flat terrain produces an identical key (zero rebuilds); moving onto
        /// or between different slopes changes the key and triggers an exact mesh rebuild.
        /// </summary>
        public static string BuildGhostCacheKey(
            WorldMap map,
            BuildingDef def,
            int anchorTx,
            int anchorTz,
            int rotation,
            IReadOnlyList<(int Tx, int Tz, OpResult State)> tiles,
            IReadOnlyList<int> inDirs,
            IReadOnlyList<int> levels,
            IReadOnlyList<SeatingSpec> seatings)
        {
            var sb = new StringBuilder(tiles.Count * 28);
            int anchorCm = seatings.Count > 0 ? seatings[0].BaseCm : 0;
            int tileCount = Math.Max(1, def.TileCount);
            bool needPerFootprintY = !UsesPad(def) && tileCount > 1;

            for (int k = 0; k < tiles.Count; k++)
            {
                if (k > 0) sb.Append(';');
                var (tx, tz, state) = tiles[k];
                var s = seatings[k];
                sb.Append(tx - anchorTx).Append(',')
                  .Append(tz - anchorTz).Append(',')
                  .Append(state == OpResult.Ok ? '1' : '0').Append(',')
                  .Append(inDirs[k]).Append(',')
                  .Append(levels[k]).Append(',')
                  .Append(s.BaseCm - anchorCm).Append(',')
                  .Append(s.SkirtDepthCm).Append(',')
                  .Append(s.BaseDropCm);
                if (def.IsPort)
                    sb.Append(',').Append(-s.BaseCm);
                else if (needPerFootprintY)
                {
                    for (int i = 0; i < tileCount; i++)
                        sb.Append(',').Append(GhostFootprintPadCm(map, def, tx, tz, rotation, i, in s) - anchorCm);
                }
            }
            return sb.ToString();
        }

        // --- Consistent UI, aim, camera, and tracer height hooks ------------------------------------

        /// <summary>Base world Y for a recorded construct or Post Office hit (uses stored pad Y when recorded).</summary>
        public static float HitBaseY(WorldMap map, ConstructHit hit) =>
            hit.HasBaseY ? hit.BaseY : map.HeightAt(hit.X, hit.Z);

        /// <summary>World Y of a construct's floating health bar.</summary>
        public static float HealthBarY(WorldMap map, ConstructField constructs, Construct c) =>
            ConstructBaseY(map, c) + constructs.TopHeight(c) + HealthBarOffsetY;

        /// <summary>Initial world Y of a rising damage number over a hit construct or Post Office.</summary>
        public static float DamageNumberY(WorldMap map, ConstructHit hit) =>
            HitBaseY(map, hit) + hit.Top + DamageNumberOffsetY;

        /// <summary>World Y anchor of the under-attack HUD marker over a hit construct or Post Office.</summary>
        public static float AttackMarkerY(WorldMap map, ConstructHit hit) =>
            HitBaseY(map, hit) + hit.Top + AttackMarkerOffsetY;

        /// <summary>World Y of a manned turret's gunner eye seat.</summary>
        public static float TurretSeatY(WorldMap map, Construct turret) =>
            ConstructBaseY(map, turret) + TurretSight.SeatHeight;

        /// <summary>World Y of a turret's gun head / muzzle bearing pivot.</summary>
        public static float TurretMuzzleY(WorldMap map, Construct turret) =>
            ConstructBaseY(map, turret) + TurretHeadHeight;

        /// <summary>
        /// World Y of a turret tracer's target point: terrain-based at (<paramref name="targetX"/>,
        /// <paramref name="targetZ"/>) for enemies and open ground, or routed through
        /// <see cref="ConstructBaseY(WorldMap, Construct)"/> when the target point lands on a
        /// pad-seated construct.
        /// </summary>
        public static float TracerTargetY(WorldMap map, ConstructField? constructs, float targetX, float targetZ)
        {
            if (constructs != null && map.Cols > 0 && map.Rows > 0)
            {
                int tx = (int)MathF.Floor(targetX / Tile);
                int tz = (int)MathF.Floor(targetZ / Tile);
                if (map.InBounds(tx, tz) && constructs.At(tx, tz) is { } hit && UsesPad(hit.Def))
                    return ConstructBaseY(map, hit) + TracerTargetOffsetY;
            }
            return map.HeightAt(targetX, targetZ) + TracerTargetOffsetY;
        }
    }
}
