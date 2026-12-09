using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Client
{
    /// <summary>Another carrier visible inside the minimap window, already projected to widget pixels.</summary>
    public readonly struct MiniMapPlayer
    {
        public readonly EntityId Id;
        public readonly byte Slot;
        public readonly float Px, Py;
        public readonly bool Away, Dead;

        public MiniMapPlayer(EntityId id, byte slot, float px, float py, bool away, bool dead)
        {
            Id = id;
            Slot = slot;
            Px = px;
            Py = py;
            Away = away;
            Dead = dead;
        }
    }

    /// <summary>A destination visible inside the minimap window, with projected building/mailbox pixels and waiting mail count.</summary>
    public readonly struct MiniMapHouse
    {
        public readonly ushort DestId;
        public readonly float BuildingPx, BuildingPy;
        public readonly float MailboxPx, MailboxPy;
        public readonly int MailWaiting;
        public readonly bool IsDock, IsPoBoxBank;

        public MiniMapHouse(ushort destId, float buildingPx, float buildingPy, float mailboxPx, float mailboxPy, int mailWaiting, bool isDock, bool isPoBoxBank)
        {
            DestId = destId;
            BuildingPx = buildingPx;
            BuildingPy = buildingPy;
            MailboxPx = mailboxPx;
            MailboxPy = mailboxPy;
            MailWaiting = mailWaiting;
            IsDock = isDock;
            IsPoBoxBank = isPoBoxBank;
        }
    }

    /// <summary>A belt or pipe segment overlapping the minimap window, projected to widget pixels.</summary>
    public readonly struct MiniMapBelt
    {
        public readonly float X0, Y0, X1, Y1;
        public readonly MapBeltKind Kind;

        public MiniMapBelt(float x0, float y0, float x1, float y1, MapBeltKind kind)
        {
            X0 = x0;
            Y0 = y0;
            X1 = x1;
            Y1 = y1;
            Kind = kind;
        }
    }

    /// <summary>
    /// Clipped source (town texture texels) and destination (minimap widget pixels) rectangles so the
    /// minimap stays centred on the local player even near map edges without sampling outside the town texture.
    /// </summary>
    public readonly struct MiniMapSlice
    {
        public readonly bool Visible;
        public readonly float SrcX, SrcY, SrcW, SrcH;
        public readonly float DstX, DstY, DstW, DstH;

        public MiniMapSlice(bool visible, float srcX, float srcY, float srcW, float srcH, float dstX, float dstY, float dstW, float dstH)
        {
            Visible = visible;
            SrcX = srcX;
            SrcY = srcY;
            SrcW = srcW;
            SrcH = srcH;
            DstX = dstX;
            DstY = dstY;
            DstW = dstW;
            DstH = dstH;
        }
    }

    /// <summary>
    /// Godot-free logic for the Apple Watch corner minimap (bp_watch, doc 09 §2.6): unlock &amp; visibility
    /// rules, north-up world-to-pixel projection centred on the local player (60 m window in 180×180 px),
    /// edge padding for in-window dots, out-of-window hiding, clipped town-texture slicing, and reusable
    /// per-frame buffers for other players, houses/mailboxes, and belts.
    /// </summary>
    public sealed class MiniMapView
    {
        /// <summary>Shop blueprint id that unlocks the minimap for every carrier on the team.</summary>
        public const string BlueprintId = "bp_watch";
        /// <summary>Square widget size in pixels.</summary>
        public const float WidgetSize = 180f;
        /// <summary>Half-width of the square world window in metres (radius 30 m = 60 m across, 3 px/m at 180 px).</summary>
        public const float DefaultRadiusM = 30f;
        /// <summary>Inset from the widget edge in pixels so an in-window teammate dot never clips half-off the border.</summary>
        public const float DotPadPx = 5f;
        /// <summary>Minimum interval between redraws (~15 Hz).</summary>
        public const double RedrawIntervalSeconds = 1.0 / 15.0;

        public float RadiusM { get; set; } = DefaultRadiusM;
        public float CentreX { get; private set; }
        public float CentreZ { get; private set; }
        public float LocalPx { get; private set; }
        public float LocalPy { get; private set; }
        public float LocalYaw { get; private set; }
        public bool PostOfficeInWindow { get; private set; }
        public float PostOfficePx { get; private set; }
        public float PostOfficePy { get; private set; }
        public MiniMapSlice Slice { get; private set; }
        public int MailHousesCount { get; private set; }

        public List<MiniMapPlayer> Others { get; } = new List<MiniMapPlayer>();
        public List<MiniMapHouse> Houses { get; } = new List<MiniMapHouse>();
        public List<MiniMapBelt> Belts { get; } = new List<MiniMapBelt>();

        private readonly List<MapBelt> _rawBelts = new List<MapBelt>();
        private readonly Dictionary<ushort, int> _mailHouses = new Dictionary<ushort, int>();

        /// <summary>True when the team owns <c>bp_watch</c> or the map's debug Unlimited toggle is active.</summary>
        public static bool IsUnlocked(IReadOnlyList<ShopItemDef>? ownedShop, bool unlimited)
        {
            if (unlimited) return true;
            if (ownedShop == null) return false;
            for (int i = 0; i < ownedShop.Count; i++)
                if (ownedShop[i].Id == BlueprintId) return true;
            return false;
        }

        /// <summary>
        /// True when the corner minimap should be visible: unlocked for the team, local player present,
        /// not generating, and none of the blocking full/panel screens (Map, Shop/Inventory, Build catalog,
        /// Pause menu, Payday/Results overlay) are open.
        /// </summary>
        public static bool ShouldShow(
            IReadOnlyList<ShopItemDef>? ownedShop,
            bool unlimited,
            bool hasLocal,
            RunPhase phase,
            bool mapOpen,
            bool inventoryOrShopOpen,
            bool buildCatalogOpen,
            bool pauseMenuOpen,
            bool overlayOpen) =>
            hasLocal
            && phase != RunPhase.Generating
            && IsUnlocked(ownedShop, unlimited)
            && !mapOpen
            && !inventoryOrShopOpen
            && !buildCatalogOpen
            && !pauseMenuOpen
            && !overlayOpen;

        /// <summary>Top-right HUD screen box for the minimap inside <paramref name="margin"/>.</summary>
        public static ScreenBox PanelBox(float viewportWidth, float margin = 28f, float sizePx = WidgetSize) =>
            new ScreenBox(viewportWidth - margin - sizePx, margin, viewportWidth - margin, margin + sizePx);

        /// <summary>Minimap pixels per world metre for a square window of <c>2 * radiusM</c> in <paramref name="sizePx"/>.</summary>
        public static float PixelsPerMetre(float radiusM, float sizePx) =>
            radiusM > 0f ? sizePx / (2f * radiusM) : 0f;

        /// <summary>North-up world (x, z) to minimap local pixels, with (centreX, centreZ) mapped to (sizePx/2, sizePx/2).</summary>
        public static (float Px, float Py) WorldToPixel(float wx, float wz, float centreX, float centreZ, float radiusM, float sizePx)
        {
            float scale = PixelsPerMetre(radiusM, sizePx);
            return ((wx - centreX) * scale + sizePx * 0.5f, (wz - centreZ) * scale + sizePx * 0.5f);
        }

        /// <summary>True when world point (wx, wz) lies within the square minimap window around (centreX, centreZ).</summary>
        public static bool InWindow(float wx, float wz, float centreX, float centreZ, float radiusM) =>
            MathF.Abs(wx - centreX) <= radiusM && MathF.Abs(wz - centreZ) <= radiusM;

        /// <summary>Clamps an in-window pixel position inside [padPx, sizePx - padPx] so dots do not clip the frame.</summary>
        public static (float Px, float Py) ClampToInner(float px, float py, float sizePx, float padPx = DotPadPx)
        {
            float hi = MathF.Max(padPx, sizePx - padPx);
            return (Math.Clamp(px, padPx, hi), Math.Clamp(py, padPx, hi));
        }

        /// <summary>True when the axis-aligned bounding box of a segment overlaps the minimap world window.</summary>
        public static bool SegmentOverlapsWindow(float x0, float z0, float x1, float z1, float centreX, float centreZ, float radiusM)
        {
            float minX = MathF.Min(x0, x1), maxX = MathF.Max(x0, x1);
            float minZ = MathF.Min(z0, z1), maxZ = MathF.Max(z0, z1);
            return maxX >= centreX - radiusM && minX <= centreX + radiusM
                && maxZ >= centreZ - radiusM && minZ <= centreZ + radiusM;
        }

        /// <summary>
        /// Computes the clipped town-texture source rect (in texels) and widget destination rect (in pixels)
        /// for an un-clamped window centred on (centreX, centreZ).
        /// </summary>
        public static MiniMapSlice ComputeMapSlice(
            float mapWidthM,
            float mapDepthM,
            int texelsPerTile,
            float centreX,
            float centreZ,
            float radiusM,
            float sizePx)
        {
            if (mapWidthM <= 0f || mapDepthM <= 0f || radiusM <= 0f || sizePx <= 0f || texelsPerTile <= 0)
                return default;
            float wx0 = centreX - radiusM, wx1 = centreX + radiusM;
            float wz0 = centreZ - radiusM, wz1 = centreZ + radiusM;
            float vx0 = MathF.Max(0f, wx0), vx1 = MathF.Min(mapWidthM, wx1);
            float vz0 = MathF.Max(0f, wz0), vz1 = MathF.Min(mapDepthM, wz1);
            if (vx1 <= vx0 || vz1 <= vz0) return default;

            float tpm = texelsPerTile / SimConstants.TileSize;
            float ppm = PixelsPerMetre(radiusM, sizePx);
            return new MiniMapSlice(
                visible: true,
                srcX: vx0 * tpm,
                srcY: vz0 * tpm,
                srcW: (vx1 - vx0) * tpm,
                srcH: (vz1 - vz0) * tpm,
                dstX: (vx0 - wx0) * ppm,
                dstY: (vz0 - wz0) * ppm,
                dstW: (vx1 - vx0) * ppm,
                dstH: (vz1 - vz0) * ppm);
        }

        /// <summary>Rebuilds the minimap's projected elements from <paramref name="world"/> with no per-frame collection allocations.</summary>
        public void Update(ClientWorld world, float localYawRadians, float sizePx = WidgetSize, int texelsPerTile = 4)
        {
            Others.Clear();
            Houses.Clear();
            Belts.Clear();
            MailHousesCount = 0;

            if (!world.HasLocal)
            {
                Slice = default;
                PostOfficeInWindow = false;
                return;
            }

            float cx = CentreX = world.Local.X;
            float cz = CentreZ = world.Local.Z;
            float r = RadiusM;
            LocalPx = sizePx * 0.5f;
            LocalPy = sizePx * 0.5f;
            LocalYaw = localYawRadians;

            var map = world.Map;
            Slice = ComputeMapSlice(map.WidthM, map.DepthM, texelsPerTile, cx, cz, r, sizePx);

            var po = map.PostOffice.Rect;
            PostOfficeInWindow = InWindow(po.CenterX, po.CenterZ, cx, cz, r);
            if (PostOfficeInWindow)
                (PostOfficePx, PostOfficePy) = WorldToPixel(po.CenterX, po.CenterZ, cx, cz, r, sizePx);

            MapLayers.CollectMailHouses(world, _mailHouses);
            var destinations = map.Destinations;
            for (int i = 0; i < destinations.Count; i++)
            {
                var d = destinations[i];
                float bx = d.Building.CenterX, bz = d.Building.CenterZ;
                if (!InWindow(bx, bz, cx, cz, r) && !InWindow(d.MailboxX, d.MailboxZ, cx, cz, r)) continue;
                var (bpx, bpy) = WorldToPixel(bx, bz, cx, cz, r, sizePx);
                var (mpx, mpy) = WorldToPixel(d.MailboxX, d.MailboxZ, cx, cz, r, sizePx);
                int waiting = _mailHouses.TryGetValue(d.Id, out int count) ? count : 0;
                if (waiting > 0) MailHousesCount++;
                Houses.Add(new MiniMapHouse(d.Id, bpx, bpy, mpx, mpy, waiting, d.IsDock, d.IsPoBoxBank));
            }

            MapLayers.CollectBelts(world, _rawBelts);
            for (int i = 0; i < _rawBelts.Count; i++)
            {
                var b = _rawBelts[i];
                if (!SegmentOverlapsWindow(b.X0, b.Z0, b.X1, b.Z1, cx, cz, r)) continue;
                var (x0, y0) = WorldToPixel(b.X0, b.Z0, cx, cz, r, sizePx);
                var (x1, y1) = WorldToPixel(b.X1, b.Z1, cx, cz, r, sizePx);
                Belts.Add(new MiniMapBelt(x0, y0, x1, y1, b.Kind));
            }

            double tick = world.ServerTick - ClientRuntime.InterpolationDelayTicks;
            foreach (var p in world.Players.Values)
            {
                if (p.Id == world.LocalId || !p.Interpolate(tick, out float px, out _, out float pz, out _)) continue;
                if (!InWindow(px, pz, cx, cz, r)) continue;
                var (mx, my) = WorldToPixel(px, pz, cx, cz, r, sizePx);
                (mx, my) = ClampToInner(mx, my, sizePx, DotPadPx);
                Others.Add(new MiniMapPlayer(p.Id, p.Slot, mx, my, p.Away, p.Dead));
            }
        }
    }
}
