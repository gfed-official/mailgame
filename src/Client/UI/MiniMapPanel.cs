using System;
using Godot;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client.UI
{
    /// <summary>
    /// Corner minimap widget unlocked for every player on the team by the Apple Watch blueprint
    /// (<c>bp_watch</c>, or <see cref="ClientWorld.Unlimited"/> in the debug world; doc 09 §2.6):
    /// sits in the top-right HUD corner inside <see cref="Hud.SafeMargin"/> (180×180 px, north up,
    /// ~60 m window centred on the local player), reuses <see cref="MapPanel.EnsureTownTexture"/>
    /// and <see cref="MapLayers"/>' belt / mail-waiting helpers, throttles redraws to ~15 Hz, and
    /// hides whenever the full MapPanel, Shop/Inventory, Build catalog, Pause menu, or summary
    /// overlay is up.
    /// </summary>
    public partial class MiniMapPanel : Control
    {
        private static readonly Color Back = new Color(0.07f, 0.10f, 0.14f, 0.85f);
        private static readonly Color Border = new Color(0.84f, 0.74f, 0.56f, 0.90f);
        private static readonly Color NorthBadgeBg = new Color(0.06f, 0.09f, 0.13f, 0.85f);
        private static readonly Color RouteOutline = new Color(0f, 0f, 0f, 0.6f);

        private ClientRuntime? _client;
        private MapPanel? _townSource;
        private MapGuide? _ownGuide;
        private ImageTexture? _ownTexture;
        private WorldMap? _ownMap;
        private int _ownShift = -1;
        private double _accum;
        private bool _dirty = true;
        private double _routeAccum;
        private bool _routeDirty = true;

        /// <summary>Pure Godot-free model behind this control.</summary>
        public MiniMapView View { get; } = new MiniMapView();

        /// <summary>Visibility checks wired by <see cref="App.GameScreen"/> so the minimap hides under panels.</summary>
        public Func<bool>? MapOpen;
        public Func<bool>? InventoryOrShopOpen;
        public Func<bool>? BuildCatalogOpen;
        public Func<bool>? PerkChooserOpen;
        public Func<bool>? PauseMenuOpen;
        public Func<bool>? OverlayOpen;

        /// <summary>World (x, z) centre of the last minimap update.</summary>
        public Vector2 CentreWorld { get; private set; }
        /// <summary>Widget-local pixel position of the local player's arrow (centre of the square).</summary>
        public Vector2 LocalArrowPos { get; private set; }
        /// <summary>Number of other players inside the window drawn as dots.</summary>
        public int OthersDrawn { get; private set; }
        /// <summary>Number of map houses/destinations inside the minimap window.</summary>
        public int HousesDrawn { get; private set; }
        /// <summary>Number of houses inside the window highlighted for waiting mail.</summary>
        public int MailHousesDrawn { get; private set; }
        /// <summary>Number of belt/pipe segments inside the window drawn.</summary>
        public int BeltsDrawn { get; private set; }
        /// <summary>Number of clipped guide route segments inside the window drawn.</summary>
        public int RouteSegmentsDrawn { get; private set; }

        public void Setup(ClientRuntime client, MapPanel? townSource = null)
        {
            _client = client;
            _townSource = townSource;
            Name = "MiniMap";
            Visible = false;
            MouseFilter = MouseFilterEnum.Ignore;
            ClipContents = true;

            float m = Hud.SafeMargin;
            float side = MiniMapView.WidgetSize;
            AnchorLeft = 1f;
            AnchorRight = 1f;
            AnchorTop = 0f;
            AnchorBottom = 0f;
            OffsetLeft = -m - side;
            OffsetRight = -m;
            OffsetTop = m;
            OffsetBottom = m + side;
            CustomMinimumSize = new Vector2(side, side);
        }

        public override void _Process(double delta)
        {
            if (!SyncVisibility()) return;
            _accum += delta;
            _routeAccum += delta;
            if (!_dirty && _accum < MiniMapView.RedrawIntervalSeconds) return;
            _accum = 0.0;
            _dirty = false;
            bool recomputeRoute = MiniMapView.ShouldRecomputeRoute(_routeAccum, _routeDirty);
            if (recomputeRoute)
            {
                _routeAccum = 0.0;
                _routeDirty = false;
            }
            UpdateFromWorld(recomputeRoute);
        }

        /// <summary>Forces an immediate visibility and data refresh (used by smoke and shot drivers before inspecting counts).</summary>
        public void RefreshNow()
        {
            if (!SyncVisibility()) return;
            _accum = 0.0;
            _dirty = false;
            _routeAccum = 0.0;
            _routeDirty = false;
            UpdateFromWorld(recomputeRoute: true);
        }

        private bool SyncVisibility()
        {
            var world = _client?.World;
            bool show = world != null && MiniMapView.ShouldShow(
                world.ShopOwned,
                world.Unlimited,
                world.HasLocal,
                world.Global.Phase,
                mapOpen: MapOpen?.Invoke() == true,
                inventoryOrShopOpen: InventoryOrShopOpen?.Invoke() == true,
                buildCatalogOpen: BuildCatalogOpen?.Invoke() == true,
                pauseMenuOpen: PauseMenuOpen?.Invoke() == true,
                overlayOpen: OverlayOpen?.Invoke() == true,
                perkChooserOpen: PerkChooserOpen?.Invoke() == true);

            if (!show)
            {
                if (Visible) Visible = false;
                _dirty = true;
                _routeDirty = true;
                _accum = 0.0;
                _routeAccum = 0.0;
                View.ClearRoute();
                OthersDrawn = HousesDrawn = MailHousesDrawn = BeltsDrawn = RouteSegmentsDrawn = 0;
                return false;
            }
            if (!Visible)
            {
                Visible = true;
                _dirty = true;
                _routeDirty = true;
                _routeAccum = 0.0;
            }
            return true;
        }

        private MapGuide GetGuide()
        {
            if (_townSource != null && GodotObject.IsInstanceValid(_townSource))
                return _townSource.Guide;
            return _ownGuide ??= new MapGuide();
        }

        private void UpdateFromWorld(bool recomputeRoute)
        {
            var world = _client?.World;
            if (world == null || !world.HasLocal) return;
            float side = Size.X > 1f ? Size.X : MiniMapView.WidgetSize;
            View.Update(world, _client!.Input.YawRadians, side, MapPanel.TexelsPerTile, GetGuide(), _client.Input.HeldSlot, recomputeRoute);
            CentreWorld = new Vector2(View.CentreX, View.CentreZ);
            LocalArrowPos = new Vector2(View.LocalPx, View.LocalPy);
            OthersDrawn = View.Others.Count;
            HousesDrawn = View.Houses.Count;
            MailHousesDrawn = View.MailHousesCount;
            BeltsDrawn = View.Belts.Count;
            RouteSegmentsDrawn = View.RouteSegments.Count;
            QueueRedraw();
        }

        private ImageTexture? GetTownTexture(WorldMap map, int shift)
        {
            if (_townSource != null && GodotObject.IsInstanceValid(_townSource))
                return _townSource.EnsureTownTexture(map, shift);
            if (_ownTexture == null || _ownMap != map || _ownShift != shift || !GodotObject.IsInstanceValid(_ownTexture))
            {
                _ownTexture?.Dispose();
                _ownTexture = MapPanel.BuildTownTexture(map, shift);
                _ownMap = map;
                _ownShift = shift;
            }
            return _ownTexture;
        }

        public override void _ExitTree()
        {
            _ownTexture?.Dispose();
            _ownTexture = null;
        }

        public override void _Draw()
        {
            var world = _client?.World;
            if (world == null || !world.HasLocal) return;

            var rect = new Rect2(Vector2.Zero, Size);
            DrawRect(rect, Back);

            int shift = Math.Max(1, (int)world.Global.Shift);
            var tex = GetTownTexture(world.Map, shift);
            if (tex != null && GodotObject.IsInstanceValid(tex) && View.Slice.Visible)
            {
                var s = View.Slice;
                DrawTextureRectRegion(tex, new Rect2(s.DstX, s.DstY, s.DstW, s.DstH), new Rect2(s.SrcX, s.SrcY, s.SrcW, s.SrcH));
            }

            // Belts & pipes inside the window as thin coloured lines matching MapPanel.
            var belts = View.Belts;
            for (int i = 0; i < belts.Count; i++)
            {
                var b = belts[i];
                var col = b.Kind switch
                {
                    MapBeltKind.Fast => MapPanel.FastCol,
                    MapBeltKind.Raised => MapPanel.RaisedCol,
                    MapBeltKind.Pipe => MapPanel.PipeCol,
                    _ => MapPanel.BeltCol,
                };
                DrawLine(new Vector2(b.X0, b.Y0), new Vector2(b.X1, b.Y1), col, b.Kind == MapBeltKind.Pipe ? 1.5f : 2f);
            }

            // Highlight houses/mailboxes with mail waiting (reusing MapLayers' MailHouses data).
            var houses = View.Houses;
            for (int i = 0; i < houses.Count; i++)
            {
                var h = houses[i];
                if (h.MailWaiting <= 0) continue;
                var ringAt = h.IsPoBoxBank ? new Vector2(h.MailboxPx, h.MailboxPy) : new Vector2(h.BuildingPx, h.BuildingPy);
                DrawArc(ringAt, 6.5f, 0f, Mathf.Tau, 20, new Color(MapPanel.MailCol, 0.95f), 2f);
                DrawCircle(new Vector2(h.MailboxPx, h.MailboxPy), 2.2f, MapPanel.MailCol);
            }

            var font = GetThemeDefaultFont();
            if (View.PostOfficeInWindow)
            {
                var poAt = new Vector2(View.PostOfficePx, View.PostOfficePy);
                DrawStringOutline(font, poAt + new Vector2(-12f, 4f), "PO", HorizontalAlignment.Center, 24f, 10, 3, new Color(0f, 0f, 0f, 0.85f));
                DrawString(font, poAt + new Vector2(-12f, 4f), "PO", HorizontalAlignment.Center, 24f, 10, MapPanel.Ink);
            }

            // Guide route for the mail in hand (shared MapGuide with MapPanel): outline pass then colour pass.
            var route = View.RouteSegments;
            if (route.Count > 0)
            {
                for (int i = 0; i < route.Count; i++)
                {
                    var seg = route[i];
                    DrawLine(new Vector2(seg.X0, seg.Y0), new Vector2(seg.X1, seg.Y1), RouteOutline, 3.5f, true);
                }
                for (int i = 0; i < route.Count; i++)
                {
                    var seg = route[i];
                    DrawLine(new Vector2(seg.X0, seg.Y0), new Vector2(seg.X1, seg.Y1), MapPanel.Route, 2f, true);
                }
            }
            if (View.TargetVisible)
            {
                var target = new Vector2(View.TargetPx, View.TargetPy);
                if (View.TargetInWindow)
                {
                    DrawCircle(target, 4.5f, RouteOutline);
                    DrawCircle(target, 3.5f, MapPanel.Route);
                    DrawArc(target, 6.5f, 0f, Mathf.Tau, 20, RouteOutline, 2.5f, true);
                    DrawArc(target, 6.5f, 0f, Mathf.Tau, 20, MapPanel.Route, 1.5f, true);
                }
                else
                {
                    DrawArc(target, 4.5f, 0f, Mathf.Tau, 18, RouteOutline, 3f, true);
                    DrawArc(target, 4.5f, 0f, Mathf.Tau, 18, MapPanel.Route, 1.8f, true);
                }
            }

            // Other players inside the window as coloured dots matching MapPanel's carrier colours.
            var others = View.Others;
            for (int i = 0; i < others.Count; i++)
            {
                var other = others[i];
                var at = new Vector2(other.Px, other.Py);
                var col = Palette.PlayerColour(other.Slot);
                if (other.Away || other.Dead) col = new Color(col, 0.55f);
                DrawCircle(at, 4.5f, col);
                DrawArc(at, 4.5f, 0f, Mathf.Tau, 16, new Color(0f, 0f, 0f, 0.85f), 1.5f);
            }

            // Local player at exact centre: bright white arrow pointing along facing yaw (0 = north / -Z = up).
            var me = new Vector2(View.LocalPx, View.LocalPy);
            LocalArrowPos = me;
            float yaw = View.LocalYaw;
            var forward = new Vector2(-Mathf.Sin(yaw), -Mathf.Cos(yaw));
            var right = new Vector2(-forward.Y, forward.X);
            var arrow = new[] { me + forward * 8f, me - forward * 4.5f + right * 5.5f, me - forward * 2f, me - forward * 4.5f - right * 5.5f };
            DrawColoredPolygon(arrow, Colors.White);
            DrawPolyline(new[] { arrow[0], arrow[1], arrow[2], arrow[3], arrow[0] }, new Color(0f, 0f, 0f, 0.85f), 1.5f, true);

            // Subtle north badge and crisp border on top so clipped map content stays cleanly framed.
            var northBox = new Rect2(Size.X * 0.5f - 8f, 3f, 16f, 13f);
            DrawRect(northBox, NorthBadgeBg);
            DrawString(font, new Vector2(northBox.Position.X, northBox.Position.Y + 10.5f), "N", HorizontalAlignment.Center, northBox.Size.X, 10, MapPanel.Ink);
            DrawRect(new Rect2(1f, 1f, Size.X - 2f, Size.Y - 2f), Border, filled: false, width: 2f);
        }
    }
}
