using System;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client
{
    /// <summary>
    /// Pure, Godot-free terrain seating geometry for V-05 town buildings, porches/steps, apartments,
    /// Post Office halls/counters/spawn pad, Business Docks, mailboxes, floating labels, and harbour
    /// quay walls. Shared by presentation builders (<c>HouseBuilder</c>, <c>ApartmentBuilder</c>,
    /// <c>DockBuilder</c>, <c>WorldView</c>, <c>IslandView</c>) and covered directly by unit tests.
    /// </summary>
    public static class BuildingSeating
    {
        public const float Tile = SimConstants.TileSize;

        /// <summary>Foundation skirt depth below the lowest terrain corner under a footprint/porch (&gt;= 0.60 m).</summary>
        public const float PlinthSink = 0.65f;

        /// <summary>Stone/concrete step plinth depth below local terrain under porch/entrance steps.</summary>
        public const float StepPlinthSink = 0.50f;

        /// <summary>Mailbox post burial depth below local ground on sloped verges.</summary>
        public const float MailboxPostSink = 0.35f;

        /// <summary>Mail-room box bank stone plinth burial depth below local ground.</summary>
        public const float MailRoomPlinthSink = 0.40f;

        /// <summary>Maximum vertical rise per porch/entrance step (metres).</summary>
        public const float MaxStepRise = 0.22f;

        public const float DefaultSingleStepDepth = 0.42f;
        public const float MultiStepDepth = 0.34f;
        public const float MinStepDepth = 0.26f;
        public const int MaxSteps = 8;

        public const float HouseFoundation = 0.25f;
        public const float HouseWallHeight = 3.0f;
        public const float HousePorchDepth = 1.3f;
        public const float HousePorchDeckTop = 0.24f;
        public const float HousePorchWidthFactor = 0.84f;
        public const float HouseStepWidth = 1.5f;

        public const float ApartmentFoundation = 0.30f;
        public const float ApartmentStorey = 3.0f;
        public const int ApartmentStoreys = 3;
        public const float ApartmentHeight = ApartmentFoundation + ApartmentStorey * ApartmentStoreys;
        public const float ApartmentEntranceWidth = 2.6f;
        public const float ApartmentEntranceDepth = 1.8f;
        public const float ApartmentEntranceTop = 0.20f;
        public const float ApartmentStepWidth = 2.2f;

        public const float PostOfficeFoundation = 0.30f;

        public const float DockFoundation = 0.30f;
        public const float DockDeckThickness = 0.06f;
        public const float DockBasinLevel = -0.45f;
        public const float DockWaterSkirtBottom = DockBasinLevel - 0.60f;

        public const float QuayWallBottom = -3.25f;
        public const float QuayWallTopOffset = -0.05f;
        public const float QuayCopingHalfHeight = 0.06f;
        public const float QuayZAxisBias = 0.002f;

        public const float HouseNumberAboveRidge = 0.9f;
        public const float ApartmentSignAboveRoof = 2.1f;
        public const float MailboxLabelOffset = 1.75f;
        public const float MailRoomLabelOffset = 2.0f;
        public const float DockSignHeight = 5.9f;
        public const float DockCargoLabelOffset = 1.6f;
        public const float PostOfficeWallSignHeight = 3.75f;
        public const float PostOfficeLandmarkAboveRidge = 1.2f;
        public const float CounterLabelOffset = 1.7f;

        /// <summary>Maximum extra upward pad shift allowed for an uphill porch/entrance outside the main building footprint.</summary>
        private const float MaxApronLift = 0.80f;

        /// <summary>Minimum vertical clearance between a porch/entrance deck top and the highest terrain point beneath it.</summary>
        private const float DeckTerrainClearance = 0.06f;

        /// <summary>Deterministic vertical pad and foundation plinth extents for a seated building.</summary>
        public readonly struct BuildingPad
        {
            public readonly float PadY;
            public readonly float MinGroundY;
            public readonly float MaxGroundY;
            public readonly float PlinthBottomY;
            public readonly float FoundationTopY;

            public BuildingPad(float padY, float minGroundY, float maxGroundY, float plinthBottomY, float foundationTopY)
            {
                PadY = padY;
                MinGroundY = minGroundY;
                MaxGroundY = maxGroundY;
                PlinthBottomY = plinthBottomY;
                FoundationTopY = foundationTopY;
            }
        }

        /// <summary>One grounded porch or entrance step in building-local Z with world-space vertical bounds.</summary>
        public readonly struct StepSpec
        {
            public readonly float LocalZ;
            public readonly float Depth;
            public readonly float TopY;
            public readonly float PlinthBottomY;

            public StepSpec(float localZ, float depth, float topY, float plinthBottomY)
            {
                LocalZ = localZ;
                Depth = depth;
                TopY = topY;
                PlinthBottomY = plinthBottomY;
            }
        }

        /// <summary>Deterministic seating for a Business Dock (yard decking, warehouse pad, unloading zone, and plinth).</summary>
        public readonly struct DockPad
        {
            public readonly float PadY;
            public readonly float YardY;
            public readonly float ZoneY;
            public readonly float MinGroundY;
            public readonly float MaxGroundY;
            public readonly float PlinthBottomY;
            public readonly float FoundationTopY;

            public DockPad(float padY, float yardY, float zoneY, float minGroundY, float maxGroundY, float plinthBottomY, float foundationTopY)
            {
                PadY = padY;
                YardY = yardY;
                ZoneY = zoneY;
                MinGroundY = minGroundY;
                MaxGroundY = maxGroundY;
                PlinthBottomY = plinthBottomY;
                FoundationTopY = foundationTopY;
            }
        }

        /// <summary>Deterministic terrain seating for a single house mailbox or a multi-unit mail-room box bank.</summary>
        public readonly struct MailboxSeating
        {
            public readonly float GroundY;
            public readonly float MinGroundY;
            public readonly float MaxGroundY;
            public readonly float PostBottomY;
            public readonly float PlinthTopY;
            public readonly float PlinthBottomY;
            public readonly float LabelY;

            public MailboxSeating(
                float groundY, float minGroundY, float maxGroundY,
                float postBottomY, float plinthTopY, float plinthBottomY, float labelY)
            {
                GroundY = groundY;
                MinGroundY = minGroundY;
                MaxGroundY = maxGroundY;
                PostBottomY = postBottomY;
                PlinthTopY = plinthTopY;
                PlinthBottomY = plinthBottomY;
                LabelY = labelY;
            }
        }

        /// <summary>Deterministic terrain seating for a Post Office counter (Intake or Shop).</summary>
        public readonly struct CounterSeating
        {
            public readonly float BaseY;
            public readonly float MinGroundY;
            public readonly float MaxGroundY;
            public readonly float PlinthBottomY;
            public readonly float LabelY;

            public CounterSeating(float baseY, float minGroundY, float maxGroundY, float plinthBottomY, float labelY)
            {
                BaseY = baseY;
                MinGroundY = minGroundY;
                MaxGroundY = maxGroundY;
                PlinthBottomY = plinthBottomY;
                LabelY = labelY;
            }
        }

        /// <summary>Deterministic terrain seating for the Post Office spawn pad disc.</summary>
        public readonly struct SpawnPadSeating
        {
            public readonly float BaseY;
            public readonly float MinGroundY;
            public readonly float MaxGroundY;
            public readonly float PlinthBottomY;
            public readonly bool NeedsSkirt;

            public SpawnPadSeating(float baseY, float minGroundY, float maxGroundY, float plinthBottomY, bool needsSkirt)
            {
                BaseY = baseY;
                MinGroundY = minGroundY;
                MaxGroundY = maxGroundY;
                PlinthBottomY = plinthBottomY;
                NeedsSkirt = needsSkirt;
            }
        }

        /// <summary>Vertical profile of one shoreline quay wall and coping segment between endpoints 0 and 1.</summary>
        public readonly struct QuayProfile
        {
            public readonly float WallTop0;
            public readonly float WallTop1;
            public readonly float WallBottom;
            public readonly float CopingTop0;
            public readonly float CopingTop1;
            public readonly float CopingBottom0;
            public readonly float CopingBottom1;

            public QuayProfile(
                float wallTop0, float wallTop1, float wallBottom,
                float copingTop0, float copingTop1, float copingBottom0, float copingBottom1)
            {
                WallTop0 = wallTop0;
                WallTop1 = wallTop1;
                WallBottom = wallBottom;
                CopingTop0 = copingTop0;
                CopingTop1 = copingTop1;
                CopingBottom0 = copingBottom0;
                CopingBottom1 = copingBottom1;
            }
        }

        /// <summary>
        /// Converts building-local <c>(lx, lz)</c> (+Z out of the front door) to world <c>(wx, wz)</c>,
        /// matching Godot's <c>Basis(Vector3.Up, Atan2(fx, fz))</c> identically for cardinal <c>(fx, fz)</c>.
        /// </summary>
        public static void LocalToWorld(
            float originX, float originZ, int fx, int fz, float lx, float lz, out float wx, out float wz)
        {
            wx = originX + fz * lx + fx * lz;
            wz = originZ - fx * lx + fz * lz;
        }

        /// <summary>House front door local X offset matching <c>HouseBuilder.Build</c>.</summary>
        public static float HouseDoorLocalX(int variant, float width)
        {
            int m = ((variant % 3) + 3) % 3;
            return m == 0 ? -width * 0.2f : m == 1 ? 0f : width * 0.2f;
        }

        /// <summary>Ridge height above a house frame's Y origin for a house of width <paramref name="width"/>.</summary>
        public static float HouseRidgeHeight(float width) => HouseFoundation + HouseWallHeight + width * 0.5f * 1.05f;

        /// <summary>
        /// Samples minimum and maximum terrain height across all grid corners of <paramref name="rect"/>
        /// plus a small outward foundation margin (clamped to map bounds).
        /// </summary>
        public static void SampleFootprintRange(WorldMap map, TileRect rect, float marginM, out float minY, out float maxY)
        {
            if (map.Relief == null || map.Cols <= 0 || map.Rows <= 0)
            {
                minY = 0f;
                maxY = 0f;
                return;
            }

            minY = float.PositiveInfinity;
            maxY = float.NegativeInfinity;

            int cx0 = Math.Clamp(rect.X, 0, map.Cols);
            int cx1 = Math.Clamp(rect.X + rect.W, 0, map.Cols);
            int cz0 = Math.Clamp(rect.Y, 0, map.Rows);
            int cz1 = Math.Clamp(rect.Y + rect.H, 0, map.Rows);

            for (int cz = cz0; cz <= cz1; cz++)
            {
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    float h = map.CornerHeightCm(cx, cz) * 0.01f;
                    if (h < minY) minY = h;
                    if (h > maxY) maxY = h;
                }
            }

            if (marginM > 0f)
            {
                float x0 = Math.Clamp(rect.X * Tile - marginM, 0f, map.WidthM);
                float x1 = Math.Clamp((rect.X + rect.W) * Tile + marginM, 0f, map.WidthM);
                float z0 = Math.Clamp(rect.Y * Tile - marginM, 0f, map.DepthM);
                float z1 = Math.Clamp((rect.Y + rect.H) * Tile + marginM, 0f, map.DepthM);
                float xm = 0.5f * (x0 + x1);
                float zm = 0.5f * (z0 + z1);
                SamplePointRange(map, x0, z0, ref minY, ref maxY);
                SamplePointRange(map, x1, z0, ref minY, ref maxY);
                SamplePointRange(map, x0, z1, ref minY, ref maxY);
                SamplePointRange(map, x1, z1, ref minY, ref maxY);
                SamplePointRange(map, xm, z0, ref minY, ref maxY);
                SamplePointRange(map, xm, z1, ref minY, ref maxY);
                SamplePointRange(map, x0, zm, ref minY, ref maxY);
                SamplePointRange(map, x1, zm, ref minY, ref maxY);
            }

            if (!float.IsFinite(minY)) { minY = 0f; maxY = 0f; }
        }

        /// <summary>
        /// Samples minimum and maximum terrain height across a building-local rectangle
        /// <c>[lx0, lx1] × [lz0, lz1]</c>, including all 3×3 interior/boundary points and any
        /// heightfield grid corners that fall inside the rectangle.
        /// </summary>
        public static void SampleLocalRectRange(
            WorldMap map, float originX, float originZ, int fx, int fz,
            float lx0, float lx1, float lz0, float lz1,
            out float minY, out float maxY)
        {
            if (map.Relief == null || map.Cols <= 0 || map.Rows <= 0)
            {
                minY = 0f;
                maxY = 0f;
                return;
            }

            minY = float.PositiveInfinity;
            maxY = float.NegativeInfinity;

            float minWx = float.PositiveInfinity, maxWx = float.NegativeInfinity;
            float minWz = float.PositiveInfinity, maxWz = float.NegativeInfinity;

            for (int ix = 0; ix <= 2; ix++)
            {
                float lx = lx0 + (lx1 - lx0) * (ix * 0.5f);
                for (int iz = 0; iz <= 2; iz++)
                {
                    float lz = lz0 + (lz1 - lz0) * (iz * 0.5f);
                    LocalToWorld(originX, originZ, fx, fz, lx, lz, out float wx, out float wz);
                    if (wx < minWx) minWx = wx;
                    if (wx > maxWx) maxWx = wx;
                    if (wz < minWz) minWz = wz;
                    if (wz > maxWz) maxWz = wz;
                    SamplePointRange(map, wx, wz, ref minY, ref maxY);
                }
            }

            // Also include any grid corners strictly inside the world AABB so interior hill crests/valleys are never missed.
            int cx0 = Math.Clamp((int)MathF.Ceiling(minWx / Tile), 0, map.Cols);
            int cx1 = Math.Clamp((int)MathF.Floor(maxWx / Tile), 0, map.Cols);
            int cz0 = Math.Clamp((int)MathF.Ceiling(minWz / Tile), 0, map.Rows);
            int cz1 = Math.Clamp((int)MathF.Floor(maxWz / Tile), 0, map.Rows);
            for (int cz = cz0; cz <= cz1; cz++)
            {
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    float h = map.CornerHeightCm(cx, cz) * 0.01f;
                    if (h < minY) minY = h;
                    if (h > maxY) maxY = h;
                }
            }

            if (!float.IsFinite(minY)) { minY = 0f; maxY = 0f; }
        }

        private static void SamplePointRange(WorldMap map, float wx, float wz, ref float minY, ref float maxY)
        {
            float lo = RoadGeometry.SurfaceMinY(map, wx, wz);
            float hi = RoadGeometry.SurfaceMaxY(map, wx, wz);
            if (lo < minY) minY = lo;
            if (hi > maxY) maxY = hi;
        }

        private static float ApplyUnclampedSimPad(WorldMap map, TileRect footprint, float minFootprintY, float maxFootprintY, float padY)
        {
            // WorldMap.BuildingPadCm clamps its rounded mean to [-100, +100] cm. Incorporate it when it lies
            // within the footprint's real elevation range (e.g., flat or near-datum pads) without ever letting
            // the ±1 m clamp bury hillside buildings (> 1 m) or float deep-basin buildings (< -1 m).
            float simPadY = map.BuildingPadCm(footprint) * 0.01f;
            if (simPadY >= minFootprintY - 1e-4f && simPadY <= maxFootprintY + 1e-4f)
                padY = MathF.Max(padY, simPadY);
            return padY;
        }

        /// <summary>
        /// Computes deterministic pad elevation and foundation plinth bottom for an axis-aligned
        /// building footprint (such as a Post Office hall rect).
        /// </summary>
        public static BuildingPad ComputeBuildingPad(WorldMap map, TileRect building, float foundationHeight, float footprintMargin = 0.12f)
        {
            if (map.Relief == null || map.Cols <= 0 || map.Rows <= 0)
                return new BuildingPad(0f, 0f, 0f, -PlinthSink, foundationHeight);

            SampleFootprintRange(map, building, footprintMargin, out float minY, out float maxY);
            float padY = ApplyUnclampedSimPad(map, building, minY, maxY, maxY);
            float plinthBottomY = minY - PlinthSink;
            return new BuildingPad(padY, minY, maxY, plinthBottomY, padY + foundationHeight);
        }

        /// <summary>
        /// Computes deterministic pad elevation and foundation plinth bottom for a house, covering
        /// both the main building footprint and its front porch so neither uphill wall nor porch buries
        /// and the foundation plinth extends &gt;= 0.65 m below the lowest terrain corner.
        /// </summary>
        public static BuildingPad ComputeHousePad(WorldMap map, DestinationDef dest, out float width, out float depth)
        {
            Scenery.Front(dest, out int fx, out int fz);
            var b = dest.Building;
            width = (fz != 0 ? b.W : b.H) * Tile;
            depth = (fz != 0 ? b.H : b.W) * Tile;

            if (map.Relief == null || map.Cols <= 0 || map.Rows <= 0)
                return new BuildingPad(0f, 0f, 0f, -PlinthSink, HouseFoundation);

            SampleFootprintRange(map, b, 0.12f, out float minB, out float maxB);

            float pwHalf = width * HousePorchWidthFactor * 0.5f;
            float hd = depth * 0.5f;
            SampleLocalRectRange(map, b.CenterX, b.CenterZ, fx, fz, -pwHalf, pwHalf, hd, hd + HousePorchDepth,
                out float minP, out float maxP);

            float minY = MathF.Min(minB, minP);
            float maxY = MathF.Max(maxB, maxP);
            float porchRequiredPad = MathF.Min(maxP - (HousePorchDeckTop - DeckTerrainClearance), maxB + MaxApronLift);
            float padY = MathF.Max(maxB, porchRequiredPad);
            padY = ApplyUnclampedSimPad(map, b, minB, maxB, padY);
            float plinthBottomY = minY - PlinthSink;
            return new BuildingPad(padY, minY, maxY, plinthBottomY, padY + HouseFoundation);
        }

        /// <summary>
        /// Computes deterministic pad elevation and foundation plinth bottom for an Apartment Complex,
        /// covering both its building footprint and front entrance slab.
        /// </summary>
        public static BuildingPad ComputeApartmentPad(WorldMap map, DestinationDef dest, out float width, out float depth)
        {
            Scenery.Front(dest, out int fx, out int fz);
            var b = dest.Building;
            width = (fz != 0 ? b.W : b.H) * Tile;
            depth = (fz != 0 ? b.H : b.W) * Tile;

            if (map.Relief == null || map.Cols <= 0 || map.Rows <= 0)
                return new BuildingPad(0f, 0f, 0f, -PlinthSink, ApartmentFoundation);

            SampleFootprintRange(map, b, 0.14f, out float minB, out float maxB);

            float ewHalf = ApartmentEntranceWidth * 0.5f;
            float hd = depth * 0.5f;
            SampleLocalRectRange(map, b.CenterX, b.CenterZ, fx, fz, -ewHalf, ewHalf, hd, hd + ApartmentEntranceDepth,
                out float minE, out float maxE);

            float minY = MathF.Min(minB, minE);
            float maxY = MathF.Max(maxB, maxE);
            float entranceRequiredPad = MathF.Min(maxE - (ApartmentEntranceTop - DeckTerrainClearance), maxB + MaxApronLift);
            float padY = MathF.Max(maxB, entranceRequiredPad);
            padY = ApplyUnclampedSimPad(map, b, minB, maxB, padY);
            float plinthBottomY = minY - PlinthSink;
            return new BuildingPad(padY, minY, maxY, plinthBottomY, padY + ApartmentFoundation);
        }

        /// <summary>
        /// Computes deterministic pad, yard decking, unloading zone, and foundation plinth seating for a
        /// Business Dock, extending the plinth below both the lowest terrain corner and basin water level.
        /// </summary>
        public static DockPad ComputeDockPad(WorldMap map, DestinationDef dest, out float width, out float depth)
        {
            Scenery.Front(dest, out int fx, out int fz);
            var b = dest.Building;
            width = (fz != 0 ? b.W : b.H) * Tile;
            depth = (fz != 0 ? b.H : b.W) * Tile;

            if (map.Relief == null || map.Cols <= 0 || map.Rows <= 0)
                return new DockPad(0f, 0f, 0f, 0f, 0f, MathF.Min(-PlinthSink, DockWaterSkirtBottom), DockFoundation);

            SampleFootprintRange(map, b, 0.14f, out float minB, out float maxB);
            SampleFootprintRange(map, dest.Lot, 0.05f, out float minL, out float maxL);

            float minY = MathF.Min(minB, minL);
            float maxY = MathF.Max(maxB, maxL);
            float padY = ApplyUnclampedSimPad(map, b, minB, maxB, maxY);
            float zoneGroundY = RoadGeometry.SurfaceMaxY(map, dest.MailboxX, dest.MailboxZ);
            float zoneY = MathF.Max(padY, zoneGroundY);
            float plinthBottomY = MathF.Min(minY - PlinthSink, DockWaterSkirtBottom);
            return new DockPad(padY, padY, zoneY, minY, maxY, plinthBottomY, padY + DockFoundation);
        }

        /// <summary>
        /// Dispatches deterministic pad seating for any destination building (house, apartment, or dock),
        /// guaranteeing frames and floating signs always compute the identical Y origin.
        /// </summary>
        public static BuildingPad ComputeDestinationPad(WorldMap map, DestinationDef dest, out float width, out float depth)
        {
            if (dest.IsDock)
            {
                var dock = ComputeDockPad(map, dest, out width, out depth);
                return new BuildingPad(dock.PadY, dock.MinGroundY, dock.MaxGroundY, dock.PlinthBottomY, dock.FoundationTopY);
            }
            if (dest.IsApartment)
                return ComputeApartmentPad(map, dest, out width, out depth);
            return ComputeHousePad(map, dest, out width, out depth);
        }

        /// <summary>
        /// Computes grounded base Y and support plinth bottom for a dock fixture (bollard or crane mast)
        /// at world position <c>(wx, wz)</c>, handling points on the timber deck, adjacent land, or over water.
        /// </summary>
        public static float ComputeDockFixtureBaseY(
            WorldMap map, in DockPad dockPad, DestinationDef dest, float wx, float wz, out float plinthBottomY)
        {
            var lot = dest.Lot;
            float x0 = lot.X * Tile - 0.05f, x1 = (lot.X + lot.W) * Tile + 0.05f;
            float z0 = lot.Y * Tile - 0.05f, z1 = (lot.Y + lot.H) * Tile + 0.05f;
            if (wx >= x0 && wx <= x1 && wz >= z0 && wz <= z1)
            {
                plinthBottomY = dockPad.PlinthBottomY;
                return dockPad.YardY;
            }

            int tx = (int)MathF.Floor(wx / Tile);
            int tz = (int)MathF.Floor(wz / Tile);
            if (!map.InBounds(tx, tz) || map.IsWater(tx, tz))
            {
                plinthBottomY = MathF.Min(dockPad.PlinthBottomY, DockBasinLevel - 1.2f);
                return dockPad.YardY;
            }

            float groundTop = RoadGeometry.SurfaceMaxY(map, wx, wz);
            float groundMin = RoadGeometry.SurfaceMinY(map, wx, wz);
            plinthBottomY = groundMin - StepPlinthSink;
            return groundTop;
        }

        /// <summary>Plans grounded porch steps for a house from its porch deck down (or up) to terrain.</summary>
        public static StepSpec[] PlanHousePorchSteps(
            WorldMap map, DestinationDef dest, in BuildingPad pad, float width, float depth)
        {
            Scenery.Front(dest, out int fx, out int fz);
            float doorX = HouseDoorLocalX(dest.Variant, width);
            float porchFrontZ = depth * 0.5f + HousePorchDepth;
            float deckTopY = pad.PadY + HousePorchDeckTop;
            return PlanSteps(map, dest.Building.CenterX, dest.Building.CenterZ, fx, fz,
                doorX, porchFrontZ, deckTopY, HouseStepWidth, alwaysAtLeastOneStep: true);
        }

        /// <summary>Plans grounded stone entrance steps for an apartment when terrain drops below its entrance slab.</summary>
        public static StepSpec[] PlanApartmentEntranceSteps(
            WorldMap map, DestinationDef dest, in BuildingPad pad, float width, float depth)
        {
            Scenery.Front(dest, out int fx, out int fz);
            float slabFrontZ = depth * 0.5f + ApartmentEntranceDepth;
            float slabTopY = pad.PadY + ApartmentEntranceTop;
            return PlanSteps(map, dest.Building.CenterX, dest.Building.CenterZ, fx, fz,
                0f, slabFrontZ, slabTopY, ApartmentStepWidth, alwaysAtLeastOneStep: false);
        }

        /// <summary>
        /// Generates 1..N (or 0 when already within <see cref="MaxStepRise"/> and <paramref name="alwaysAtLeastOneStep"/>
        /// is false) horizontal steps with rise &lt;= 0.22 m meeting actual <see cref="WorldMap.HeightAt"/> at the
        /// landing and a solid stone/concrete plinth extending below ground under every step.
        /// </summary>
        public static StepSpec[] PlanSteps(
            WorldMap map, float originX, float originZ, int fx, int fz,
            float localDoorX, float porchFrontZ, float deckTopY, float stepWidth, bool alwaysAtLeastOneStep)
        {
            float halfW = stepWidth * 0.5f;

            // Measure horizontal clearance ahead of the porch so steps never spill onto a Street or Water tile.
            float availableRun = 3.0f;
            for (float t = 0.20f; t <= 3.0f; t += 0.20f)
            {
                LocalToWorld(originX, originZ, fx, fz, localDoorX, porchFrontZ + t, out float px, out float pz);
                int tx = (int)MathF.Floor(px / Tile);
                int tz = (int)MathF.Floor(pz / Tile);
                if (!map.InBounds(tx, tz) || map.GetTile(tx, tz) == TileType.Street || map.IsWater(tx, tz))
                {
                    availableRun = MathF.Max(DefaultSingleStepDepth, t - 0.15f);
                    break;
                }
            }

            LocalToWorld(originX, originZ, fx, fz, localDoorX, porchFrontZ + DefaultSingleStepDepth, out float firstX, out float firstZ);
            float firstGroundY = map.HeightAt(firstX, firstZ);
            float firstDrop = deckTopY - firstGroundY;

            // Flat or gentle downhill already within a single comfortable riser (<= 0.22 m).
            if (firstDrop > 0.04f && firstDrop <= MaxStepRise + 1e-4f)
            {
                if (!alwaysAtLeastOneStep) return Array.Empty<StepSpec>();

                SampleLocalRectRange(map, originX, originZ, fx, fz,
                    localDoorX - halfW, localDoorX + halfW, porchFrontZ, porchFrontZ + DefaultSingleStepDepth,
                    out float sMin, out float sMax);
                float topY = MathF.Max(firstGroundY + firstDrop * 0.5f, sMax + 0.03f);
                topY = MathF.Min(topY, deckTopY - 0.02f);
                float botY = MathF.Min(sMin, firstGroundY) - StepPlinthSink;
                return new[] { new StepSpec(porchFrontZ + DefaultSingleStepDepth * 0.5f, DefaultSingleStepDepth, topY, botY) };
            }

            // Downhill slope (or flat house porch with 0.24 m deck > 0.22 m): generate 1..N descending steps.
            if (firstDrop > MaxStepRise + 1e-4f)
            {
                int chosenN = MaxSteps;
                float chosenDepth = MinStepDepth;
                float chosenLandingY = firstGroundY;

                for (int n = 1; n <= MaxSteps; n++)
                {
                    float depth = n == 1
                        ? DefaultSingleStepDepth
                        : Math.Clamp(availableRun / n, MinStepDepth, MultiStepDepth);
                    float endZ = porchFrontZ + n * depth;
                    LocalToWorld(originX, originZ, fx, fz, localDoorX, endZ, out float ex, out float ez);
                    float landingY = map.HeightAt(ex, ez);
                    float drop = deckTopY - landingY;
                    float riser = drop / (n + 1);
                    chosenN = n;
                    chosenDepth = depth;
                    chosenLandingY = landingY;
                    if (riser <= MaxStepRise + 1e-4f) break;
                }

                float totalDrop = MathF.Max(0.06f, deckTopY - chosenLandingY);
                float stepRiser = totalDrop / (chosenN + 1);
                var steps = new StepSpec[chosenN];
                for (int k = 0; k < chosenN; k++)
                {
                    float z0 = porchFrontZ + k * chosenDepth;
                    float z1 = z0 + chosenDepth;
                    SampleLocalRectRange(map, originX, originZ, fx, fz,
                        localDoorX - halfW, localDoorX + halfW, z0, z1,
                        out float sMin, out float sMax);
                    float idealTop = deckTopY - (k + 1) * stepRiser;
                    float prevTop = k == 0 ? deckTopY : steps[k - 1].TopY;
                    float topY = MathF.Max(idealTop, sMax + 0.025f);
                    topY = MathF.Min(topY, prevTop - 0.02f);
                    float botY = MathF.Min(sMin, chosenLandingY) - StepPlinthSink;
                    steps[k] = new StepSpec(0.5f * (z0 + z1), chosenDepth, topY, botY);
                }
                return steps;
            }

            // Uphill or flush landing (terrain at porch front >= deckTopY - 0.04 m).
            float uphillRise = firstGroundY - deckTopY;
            if (uphillRise <= 0.04f)
            {
                if (!alwaysAtLeastOneStep) return Array.Empty<StepSpec>();

                SampleLocalRectRange(map, originX, originZ, fx, fz,
                    localDoorX - halfW, localDoorX + halfW, porchFrontZ, porchFrontZ + DefaultSingleStepDepth,
                    out float sMin, out float sMax);
                float topY = MathF.Max(deckTopY - 0.04f, sMax + 0.03f);
                float botY = MathF.Min(sMin, firstGroundY) - StepPlinthSink;
                return new[] { new StepSpec(porchFrontZ + DefaultSingleStepDepth * 0.5f, DefaultSingleStepDepth, topY, botY) };
            }

            // Terrain rises noticeably above deck: generate 1..4 ascending steps meeting the rising walkway.
            int upN = 1;
            float upDepth = DefaultSingleStepDepth;
            float upEndY = firstGroundY;
            for (int n = 1; n <= 4; n++)
            {
                float depth = n == 1
                    ? DefaultSingleStepDepth
                    : Math.Clamp(availableRun / n, MinStepDepth, MultiStepDepth);
                LocalToWorld(originX, originZ, fx, fz, localDoorX, porchFrontZ + n * depth, out float ux, out float uz);
                float endY = MathF.Max(firstGroundY, map.HeightAt(ux, uz));
                upN = n;
                upDepth = depth;
                upEndY = endY;
                if ((endY - deckTopY) / (n + 1) <= MaxStepRise + 1e-4f) break;
            }
            float upTotal = MathF.Max(0.04f, upEndY - deckTopY);
            float upRiser = upTotal / (upN + 1);
            var upSteps = new StepSpec[upN];
            for (int k = 0; k < upN; k++)
            {
                float z0 = porchFrontZ + k * upDepth;
                float z1 = z0 + upDepth;
                SampleLocalRectRange(map, originX, originZ, fx, fz,
                    localDoorX - halfW, localDoorX + halfW, z0, z1,
                    out float sMin, out float sMax);
                float prevTop = k == 0 ? deckTopY : upSteps[k - 1].TopY;
                float topY = MathF.Max(deckTopY + (k + 1) * upRiser, MathF.Max(sMax + 0.03f, prevTop + 0.02f));
                float botY = MathF.Min(sMin, deckTopY) - StepPlinthSink;
                upSteps[k] = new StepSpec(0.5f * (z0 + z1), upDepth, topY, botY);
            }
            return upSteps;
        }

        /// <summary>
        /// Computes grounded terrain seating for a mailbox or multi-unit mail-room box bank, extending
        /// posts &gt;= 0.35 m below local ground and lifting labels above <see cref="WorldMap.HeightAt"/>.
        /// </summary>
        public static MailboxSeating ComputeMailboxSeating(WorldMap map, DestinationDef dest)
        {
            float groundY = map.HeightAt(dest.MailboxX, dest.MailboxZ);

            if (dest.IsApartment || dest.IsPoBoxBank)
            {
                int units = Math.Max(1, dest.Units);
                int cols = (units + 1) / 2;
                float width = 0.26f * cols + 0.1f;
                Scenery.Front(dest, out int fx, out int fz);
                SampleLocalRectRange(map, dest.MailboxX, dest.MailboxZ, fx, fz,
                    -width * 0.5f - 0.08f, width * 0.5f + 0.08f, -0.25f, 0.25f,
                    out float minY, out float maxY);
                float lo = MathF.Min(groundY, minY);
                float hi = MathF.Max(groundY, maxY);
                float postBottomY = lo - MailboxPostSink;
                float plinthTopY = MathF.Max(groundY + 0.06f, hi + 0.04f);
                float plinthBottomY = lo - MailRoomPlinthSink;
                return new MailboxSeating(groundY, lo, hi, postBottomY, plinthTopY, plinthBottomY, groundY + MailRoomLabelOffset);
            }

            float mbMin = groundY, mbMax = groundY;
            if (map.Relief != null)
            {
                const float r = 0.15f;
                SamplePointRange(map, dest.MailboxX, dest.MailboxZ, ref mbMin, ref mbMax);
                SamplePointRange(map, dest.MailboxX - r, dest.MailboxZ, ref mbMin, ref mbMax);
                SamplePointRange(map, dest.MailboxX + r, dest.MailboxZ, ref mbMin, ref mbMax);
                SamplePointRange(map, dest.MailboxX, dest.MailboxZ - r, ref mbMin, ref mbMax);
                SamplePointRange(map, dest.MailboxX, dest.MailboxZ + r, ref mbMin, ref mbMax);
            }
            float mbPostBottom = mbMin - MailboxPostSink;
            return new MailboxSeating(groundY, mbMin, mbMax, mbPostBottom, groundY, mbPostBottom, groundY + MailboxLabelOffset);
        }

        /// <summary>Computes terrain seating and plinth depth for a Post Office Intake or Shop counter.</summary>
        public static CounterSeating ComputeCounterSeating(
            WorldMap map, float x, float z, float yawRad, float width, float depth)
        {
            float centerY = map.HeightAt(x, z);
            if (map.Relief == null || map.Cols <= 0 || map.Rows <= 0)
                return new CounterSeating(0f, 0f, 0f, -PlinthSink, CounterLabelOffset);

            float minY = centerY, maxY = centerY;
            SamplePointRange(map, x, z, ref minY, ref maxY);

            float cos = MathF.Cos(yawRad), sin = MathF.Sin(yawRad);
            float hw = width * 0.5f, hd = depth * 0.5f;
            for (int ix = -1; ix <= 1; ix++)
            {
                for (int iz = -1; iz <= 1; iz++)
                {
                    if (ix == 0 && iz == 0) continue;
                    float lx = ix * hw, lz = iz * hd;
                    float wx = x + cos * lx + sin * lz;
                    float wz = z - sin * lx + cos * lz;
                    SamplePointRange(map, wx, wz, ref minY, ref maxY);
                }
            }

            float baseY = MathF.Max(centerY, maxY);
            float plinthBottomY = minY - PlinthSink;
            return new CounterSeating(baseY, minY, maxY, plinthBottomY, baseY + CounterLabelOffset);
        }

        /// <summary>Computes terrain seating for the circular Post Office spawn pad.</summary>
        public static SpawnPadSeating ComputeSpawnPadSeating(WorldMap map, float x, float z, float radius = 1.4f)
        {
            if (map.Relief == null || map.Cols <= 0 || map.Rows <= 0)
                return new SpawnPadSeating(0f, 0f, 0f, -PlinthSink, needsSkirt: false);

            float centerY = map.HeightAt(x, z);
            float minY = centerY, maxY = centerY;
            SamplePointRange(map, x, z, ref minY, ref maxY);
            for (int i = 0; i < 8; i++)
            {
                float a = i * (MathF.PI * 0.25f);
                SamplePointRange(map, x + MathF.Cos(a) * radius, z + MathF.Sin(a) * radius, ref minY, ref maxY);
            }
            bool needsSkirt = (maxY - minY) > 0.005f;
            return new SpawnPadSeating(maxY, minY, maxY, minY - PlinthSink, needsSkirt);
        }

        /// <summary>
        /// Computes vertical heights for a shoreline quay wall and coping segment spanning endpoints
        /// with land-side heights <paramref name="h0"/> and <paramref name="h1"/>.
        /// </summary>
        public static QuayProfile ComputeQuayProfile(float h0, float h1, float basinLevel = DockBasinLevel, bool zAxisOffset = false)
        {
            float bias = zAxisOffset ? QuayZAxisBias : 0f;
            float minH = MathF.Min(h0, h1);
            float wallBottom = MathF.Min(QuayWallBottom, MathF.Min(basinLevel - 1.5f, minH - 1.5f));
            return new QuayProfile(
                wallTop0: h0 + QuayWallTopOffset,
                wallTop1: h1 + QuayWallTopOffset,
                wallBottom: wallBottom,
                copingTop0: h0 + QuayCopingHalfHeight + bias,
                copingTop1: h1 + QuayCopingHalfHeight + bias,
                copingBottom0: h0 - QuayCopingHalfHeight + bias,
                copingBottom1: h1 - QuayCopingHalfHeight + bias);
        }

        /// <summary>Expected world Y of a house number label above its front gable.</summary>
        public static float HouseNumberWorldY(WorldMap map, DestinationDef dest)
        {
            var pad = ComputeHousePad(map, dest, out float w, out _);
            return pad.PadY + HouseRidgeHeight(w) + HouseNumberAboveRidge;
        }

        /// <summary>Expected world Y of an apartment complex's sign above its roof.</summary>
        public static float ApartmentSignWorldY(WorldMap map, DestinationDef dest)
        {
            var pad = ComputeApartmentPad(map, dest, out _, out _);
            return pad.PadY + ApartmentHeight + ApartmentSignAboveRoof;
        }

        /// <summary>Expected world Y of a Business Dock's "BUSINESS DOCK" sign above its door.</summary>
        public static float DockSignWorldY(WorldMap map, DestinationDef dest)
        {
            var pad = ComputeDockPad(map, dest, out _, out _);
            return pad.PadY + DockSignHeight;
        }

        /// <summary>Expected world Y of a Business Dock's cargo address label above its unloading zone.</summary>
        public static float DockCargoLabelWorldY(WorldMap map, DestinationDef dest)
        {
            var pad = ComputeDockPad(map, dest, out _, out _);
            return pad.ZoneY + DockCargoLabelOffset;
        }
    }
}
