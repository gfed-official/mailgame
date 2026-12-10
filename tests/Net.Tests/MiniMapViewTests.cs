using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Godot-free tests for the Apple Watch minimap model (<see cref="MiniMapView"/>): unlock rules,
    /// overlay hiding, north-up world-to-pixel projection, edge padding, town-texture slicing near map
    /// borders, HUD non-overlap, and live filtering of other players, houses/mailboxes, and belts.
    /// </summary>
    public class MiniMapViewTests
    {
        [Fact]
        public void UnlockAndVisibility_RespectBpWatch_Unlimited_AndBlockingPanels()
        {
            var watch = Shared.Content.ShopItem("bp_watch");
            var fortify = Shared.Content.ShopItem("bp_defense");

            Assert.False(MiniMapView.IsUnlocked(null, unlimited: false));
            Assert.False(MiniMapView.IsUnlocked(new List<ShopItemDef>(), unlimited: false));
            Assert.False(MiniMapView.IsUnlocked(new List<ShopItemDef> { fortify }, unlimited: false));
            Assert.True(MiniMapView.IsUnlocked(new List<ShopItemDef> { watch }, unlimited: false));
            Assert.True(MiniMapView.IsUnlocked(new List<ShopItemDef>(), unlimited: true));

            var owned = new List<ShopItemDef> { watch };
            Assert.True(MiniMapView.ShouldShow(owned, false, hasLocal: true, RunPhase.Prep, false, false, false, false, false));
            Assert.True(MiniMapView.ShouldShow(owned, false, hasLocal: true, RunPhase.Delivery, false, false, false, false, false));
            Assert.True(MiniMapView.ShouldShow(new List<ShopItemDef>(), unlimited: true, hasLocal: true, RunPhase.Delivery, false, false, false, false, false));

            // Hidden before purchase, without local player, during Generating, or under any modal/panel screen.
            Assert.False(MiniMapView.ShouldShow(new List<ShopItemDef>(), false, hasLocal: true, RunPhase.Prep, false, false, false, false, false));
            Assert.False(MiniMapView.ShouldShow(owned, false, hasLocal: false, RunPhase.Prep, false, false, false, false, false));
            Assert.False(MiniMapView.ShouldShow(owned, false, hasLocal: true, RunPhase.Generating, false, false, false, false, false));
            Assert.False(MiniMapView.ShouldShow(owned, false, hasLocal: true, RunPhase.Delivery, mapOpen: true, false, false, false, false));
            Assert.False(MiniMapView.ShouldShow(owned, false, hasLocal: true, RunPhase.Prep, false, inventoryOrShopOpen: true, false, false, false));
            Assert.False(MiniMapView.ShouldShow(owned, false, hasLocal: true, RunPhase.Prep, false, false, buildCatalogOpen: true, false, false));
            Assert.False(MiniMapView.ShouldShow(owned, false, hasLocal: true, RunPhase.Delivery, false, false, false, pauseMenuOpen: true, false));
            Assert.False(MiniMapView.ShouldShow(owned, false, hasLocal: true, RunPhase.Payday, false, false, false, false, overlayOpen: true));
        }

        [Fact]
        public void WorldToPixel_IsNorthUpCentred_AndClampsDotsInsideBorder()
        {
            const float size = 180f, radius = 30f; // 3 px/m
            Assert.Equal(3f, MiniMapView.PixelsPerMetre(radius, size), 4);

            // Centre maps to (90, 90).
            var (cx, cy) = MiniMapView.WorldToPixel(40f, 28f, 40f, 28f, radius, size);
            Assert.Equal((90f, 90f), (cx, cy));

            // North (-Z) is up (-Y), East (+X) is right (+X).
            var (nx, ny) = MiniMapView.WorldToPixel(40f, 18f, 40f, 28f, radius, size);
            Assert.Equal((90f, 60f), (nx, ny));
            var (ex, ey) = MiniMapView.WorldToPixel(50f, 28f, 40f, 28f, radius, size);
            Assert.Equal((120f, 90f), (ex, ey));

            // Window edges & outside check.
            Assert.True(MiniMapView.InWindow(70f, 58f, 40f, 28f, radius));
            Assert.True(MiniMapView.InWindow(10f, -2f, 40f, 28f, radius));
            Assert.False(MiniMapView.InWindow(70.1f, 28f, 40f, 28f, radius));
            Assert.False(MiniMapView.InWindow(40f, 58.1f, 40f, 28f, radius));

            // Edge clamping keeps an in-window dot near the rim from clipping the border.
            Assert.Equal((5f, 175f), MiniMapView.ClampToInner(0f, 180f, size, 5f));
            Assert.Equal((90f, 90f), MiniMapView.ClampToInner(90f, 90f, size, 5f));
        }

        [Fact]
        public void ComputeMapSlice_ClipsCleanlyAtMapEdges_KeepingCentreOnPlayer()
        {
            // test_street is 92 m x 68 m, 4 texels/tile = 2 texels/m.
            // Player at (46, 34): whole 60 m window [16..76, 4..64] lies inside the map.
            var full = MiniMapView.ComputeMapSlice(92f, 68f, 4, 46f, 34f, 30f, 180f);
            Assert.True(full.Visible);
            Assert.Equal((32f, 8f, 120f, 120f), (full.SrcX, full.SrcY, full.SrcW, full.SrcH));
            Assert.Equal((0f, 0f, 180f, 180f), (full.DstX, full.DstY, full.DstW, full.DstH));

            // Player near northwest corner at (10, 10): window is [-20..40, -20..40], visible map is [0..40, 0..40].
            // Visible map starts 20 m right/down of window origin -> DstX = 60 px, DstY = 60 px, DstW/H = 120 px.
            var edge = MiniMapView.ComputeMapSlice(92f, 68f, 4, 10f, 10f, 30f, 180f);
            Assert.True(edge.Visible);
            Assert.Equal((0f, 0f, 80f, 80f), (edge.SrcX, edge.SrcY, edge.SrcW, edge.SrcH));
            Assert.Equal((60f, 60f, 120f, 120f), (edge.DstX, edge.DstY, edge.DstW, edge.DstH));

            // Completely outside the map -> not visible.
            Assert.False(MiniMapView.ComputeMapSlice(92f, 68f, 4, 200f, 200f, 30f, 180f).Visible);
        }

        [Fact]
        public void TopRightCorner_NeverOverlapsTopPlate_Hint_OrBottomRightTrackersAt720p()
        {
            const float width = 1280f, height = 720f, margin = 28f;
            var mini = MiniMapView.PanelBox(width, margin, MiniMapView.WidgetSize);
            Assert.Equal((1072f, 28f, 1252f, 208f), (mini.X0, mini.Y0, mini.X1, mini.Y1));

            // Top-left plate.
            var (plateTop, plateBottom) = TopCorner.Plate(quota: true);
            var topPlate = new ScreenBox(margin - TopCorner.PlatePad, margin + plateTop, TopCorner.PlateRight(margin), margin + plateBottom);
            Assert.False(mini.Overlaps(topPlate));

            // Centred top hint (max span from TopCorner.HintRoom).
            float hintRoom = TopCorner.HintRoom(width, margin, mini.X0);
            Assert.Equal(680f, hintRoom, 1);
            var hintBox = ScreenBox.Around(width * 0.5f, margin + 10f, hintRoom, 28f);
            Assert.False(mini.Overlaps(hintBox));

            // Bottom-right trackers (up to 5 gameplay rows: Perks, RunEvent, Raid, Bag, PostOffice).
            float trackersTall = 5 * 28f + 4 * 6f;
            var trackersBox = new ScreenBox(width - margin - 330f, height - margin - trackersTall, width - margin, height - margin);
            Assert.False(mini.Overlaps(trackersBox));
        }

        [Fact]
        public void Update_FiltersOtherPlayers_HousesMailWaiting_AndBeltsByWindow()
        {
            var hub = new LoopbackHub();
            var content = Shared.Content;
            var server = new ServerRuntime(content, new SimSettings { Seed = 3, MapId = "test_street", Raids = false }, hub);
            var host = new ClientRuntime(content, hub.CreateClient(), "Ada");
            var guest = new ClientRuntime(content, hub.CreateClient(), "Bo");
            void Run(int ticks)
            {
                for (int i = 0; i < ticks; i++) { host.Tick(); guest.Tick(); server.Tick(); }
            }
            Run(15);
            Assert.NotEqual(0u, host.PressGo());
            Run(15);
            Assert.Equal(RunPhase.Prep, server.World.Run.Phase);

            var sim = server.World;
            var hostTruth = sim.GetPlayer(host.World!.LocalId)!;
            var guestTruth = sim.GetPlayer(guest.World!.LocalId)!;

            // Place a letter in Intake for 3 Larch Lane (building centre 37, 18) and one for 10 Larch Lane (building centre 79, 38).
            var house3 = sim.Map.Destinations.Single(d => d.Label == "3 Larch Lane");
            var house10 = sim.Map.Destinations.Single(d => d.Label == "10 Larch Lane");
            var letter = content.MailKind("letter");
            Assert.True(sim.Give(sim.Intake, ItemStack.OfMail(new MailItem { Id = 880001, Kind = letter.Index, Address = house3.Address, Value = 8, SpawnShift = 1, DeadlineShift = 1 })));
            Assert.True(sim.Give(sim.Intake, ItemStack.OfMail(new MailItem { Id = 880002, Kind = letter.Index, Address = house10.Address, Value = 8, SpawnShift = 1, DeadlineShift = 1 })));

            // Place a belt near (19, 13) -> world (39, 27), and a far belt at (40, 13) -> world (81, 27).
            var beltRecipe = content.Recipes.Single(r => r.Building.Id == "belt_mk1");
            Assert.True(sim.Give(hostTruth.Inventory, ItemStack.OfItem(content.Item("plank"), 20)));
            Assert.True(sim.Give(hostTruth.Inventory, ItemStack.OfItem(content.Item("iron_ingot"), 20)));
            hostTruth.Move.X = 38f; hostTruth.Move.Z = 28f;
            Run(10);
            Assert.NotEqual(0u, host.PlaceConstruct(beltRecipe, 19, 13, 0));
            Run(10);
            hostTruth.Move.X = 80f; hostTruth.Move.Z = 28f;
            Run(10);
            Assert.NotEqual(0u, host.PlaceConstruct(beltRecipe, 40, 13, 0));
            Run(10);

            // Near geometry: host at (38, 28), guest at (52, 31) -> 14.3 m apart (inside 30 m radius).
            hostTruth.Move.X = 38f; hostTruth.Move.Z = 28f;
            guestTruth.Move.X = 52f; guestTruth.Move.Z = 31f;
            Run(40); // > 30 ticks so MailWaitingEvent fires and snapshots interpolate

            var view = new MiniMapView();
            view.Update(host.World, localYawRadians: 0.5f);
            Assert.Equal((38f, 28f), (view.CentreX, view.CentreZ));
            Assert.Equal((90f, 90f), (view.LocalPx, view.LocalPy));
            Assert.True(view.PostOfficeInWindow);
            // Guest is inside the window, mapped to east-southeast of centre.
            var other = Assert.Single(view.Others);
            Assert.Equal(guest.World!.LocalId, other.Id);
            Assert.True(other.Px > 90f && other.Py > 90f);
            // House 3 (37, 18) is in window with waiting mail; House 10 (79, 38) is outside.
            Assert.Contains(view.Houses, h => h.DestId == house3.Id && h.MailWaiting == 1);
            Assert.DoesNotContain(view.Houses, h => h.DestId == house10.Id);
            Assert.Equal(1, view.MailHousesCount);
            // Only the near belt (39, 27) overlaps the window; the far belt (81, 27) does not.
            Assert.Single(view.Belts);

            // Far geometry: host at (22, 28), guest at (78, 28) -> 56 m apart (outside 30 m radius).
            hostTruth.Move.X = 22f; hostTruth.Move.Z = 28f;
            guestTruth.Move.X = 78f; guestTruth.Move.Z = 28f;
            Run(30);
            view.Update(host.World, localYawRadians: 0f);
            Assert.Empty(view.Others);
            Assert.True(view.Houses.Count >= 4);
            Assert.Contains(view.Houses, h => h.DestId == house3.Id && h.MailWaiting == 1);
            Assert.DoesNotContain(view.Houses, h => h.DestId == house10.Id);
        }

        [Fact]
        public void ClipSegment_ClipsToWindowRect_ForInsideOutsideEdgeCrossingCornerAndDegenerate()
        {
            const float min = 0f, max = 180f;

            // Fully inside: endpoints unchanged.
            Assert.True(MiniMapView.ClipSegment(20f, 30f, 150f, 140f, min, min, max, max, out float x0, out float y0, out float x1, out float y1));
            Assert.Equal(20f, x0, 3);
            Assert.Equal(30f, y0, 3);
            Assert.Equal(150f, x1, 3);
            Assert.Equal(140f, y1, 3);

            // Fully outside: rejected (left, parallel right, diagonal missing top-left corner).
            Assert.False(MiniMapView.ClipSegment(-50f, 20f, -10f, 100f, min, min, max, max, out _, out _, out _, out _));
            Assert.False(MiniMapView.ClipSegment(200f, 10f, 200f, 170f, min, min, max, max, out _, out _, out _, out _));
            Assert.False(MiniMapView.ClipSegment(-10f, 10f, 10f, -20f, min, min, max, max, out _, out _, out _, out _));

            // Crossing one edge (right edge and top edge).
            Assert.True(MiniMapView.ClipSegment(90f, 90f, 270f, 90f, min, min, max, max, out x0, out y0, out x1, out y1));
            Assert.Equal((90f, 90f, 180f, 90f), (x0, y0, x1, y1));

            Assert.True(MiniMapView.ClipSegment(45f, 50f, 45f, -40f, min, min, max, max, out x0, out y0, out x1, out y1));
            Assert.Equal((45f, 50f, 45f, 0f), (x0, y0, x1, y1));

            // Crossing two edges: passing through the window with both ends outside.
            Assert.True(MiniMapView.ClipSegment(-90f, 0f, 270f, 180f, min, min, max, max, out x0, out y0, out x1, out y1));
            Assert.Equal(0f, x0, 3);
            Assert.Equal(45f, y0, 3);
            Assert.Equal(180f, x1, 3);
            Assert.Equal(135f, y1, 3);

            Assert.True(MiniMapView.ClipSegment(30f, -60f, 150f, 240f, min, min, max, max, out x0, out y0, out x1, out y1));
            Assert.Equal(54f, x0, 3);
            Assert.Equal(0f, y0, 3);
            Assert.Equal(126f, x1, 3);
            Assert.Equal(180f, y1, 3);

            // Corner touches: grazing (0,0) and (180,180), and entering through (0,0).
            Assert.True(MiniMapView.ClipSegment(-10f, 10f, 10f, -10f, min, min, max, max, out x0, out y0, out x1, out y1));
            Assert.Equal((0f, 0f, 0f, 0f), (x0, y0, x1, y1));

            Assert.True(MiniMapView.ClipSegment(170f, 190f, 190f, 170f, min, min, max, max, out x0, out y0, out x1, out y1));
            Assert.Equal((180f, 180f, 180f, 180f), (x0, y0, x1, y1));

            Assert.True(MiniMapView.ClipSegment(-10f, -10f, 90f, 90f, min, min, max, max, out x0, out y0, out x1, out y1));
            Assert.Equal(0f, x0, 3);
            Assert.Equal(0f, y0, 3);
            Assert.Equal(90f, x1, 3);
            Assert.Equal(90f, y1, 3);

            // Degenerate zero-length: inside stays finite at the point; outside is rejected.
            Assert.True(MiniMapView.ClipSegment(90f, 90f, 90f, 90f, min, min, max, max, out x0, out y0, out x1, out y1));
            Assert.Equal((90f, 90f, 90f, 90f), (x0, y0, x1, y1));
            Assert.False(MiniMapView.ClipSegment(-5f, 90f, -5f, 90f, min, min, max, max, out _, out _, out _, out _));

            // Inverted rectangle rejected.
            Assert.False(MiniMapView.ClipSegment(10f, 10f, 20f, 20f, 50f, 0f, 10f, 100f, out _, out _, out _, out _));
        }

        [Fact]
        public void ProjectTarget_DistinguishesInWindowFromPinned_OnAllFourSidesAndCorners()
        {
            const float cx = 40f, cz = 28f, radius = 30f, size = 180f, pad = MiniMapView.DotPadPx;

            // Inside window: not pinned, exact WorldToPixel.
            var inside = MiniMapView.ProjectTarget(50f, 25f, cx, cz, radius, size, pad);
            Assert.True(inside.InWindow);
            Assert.Equal(120f, inside.Px, 3);
            Assert.Equal(81f, inside.Py, 3);

            // Outside North (-Z): pinned to top edge.
            var north = MiniMapView.ProjectTarget(40f, -20f, cx, cz, radius, size, pad);
            Assert.False(north.InWindow);
            Assert.Equal(90f, north.Px, 3);
            Assert.Equal(pad, north.Py, 3);

            // Outside South (+Z): pinned to bottom edge.
            var south = MiniMapView.ProjectTarget(40f, 80f, cx, cz, radius, size, pad);
            Assert.False(south.InWindow);
            Assert.Equal(90f, south.Px, 3);
            Assert.Equal(size - pad, south.Py, 3);

            // Outside West (-X): pinned to left edge.
            var west = MiniMapView.ProjectTarget(-10f, 28f, cx, cz, radius, size, pad);
            Assert.False(west.InWindow);
            Assert.Equal(pad, west.Px, 3);
            Assert.Equal(90f, west.Py, 3);

            // Outside East (+X): pinned to right edge.
            var east = MiniMapView.ProjectTarget(90f, 28f, cx, cz, radius, size, pad);
            Assert.False(east.InWindow);
            Assert.Equal(size - pad, east.Px, 3);
            Assert.Equal(90f, east.Py, 3);

            // Outside corners (NE and SW): pinned to the corresponding inner corners.
            var ne = MiniMapView.ProjectTarget(100f, -30f, cx, cz, radius, size, pad);
            Assert.False(ne.InWindow);
            Assert.Equal(size - pad, ne.Px, 3);
            Assert.Equal(pad, ne.Py, 3);

            var sw = MiniMapView.ProjectTarget(-20f, 90f, cx, cz, radius, size, pad);
            Assert.False(sw.InWindow);
            Assert.Equal(pad, sw.Px, 3);
            Assert.Equal(size - pad, sw.Py, 3);
        }

        [Fact]
        public void ShouldRecomputeRoute_ThrottlesByInterval_AndHonoursForce()
        {
            Assert.Equal(0.25, MiniMapView.RouteIntervalSeconds, 6);
            Assert.False(MiniMapView.ShouldRecomputeRoute(0.0, force: false));
            Assert.False(MiniMapView.ShouldRecomputeRoute(0.10, force: false));
            Assert.False(MiniMapView.ShouldRecomputeRoute(0.249, force: false));
            Assert.True(MiniMapView.ShouldRecomputeRoute(0.25, force: false));
            Assert.True(MiniMapView.ShouldRecomputeRoute(0.50, force: false));

            // Becoming visible forces an immediate recompute even at 0 elapsed seconds.
            Assert.True(MiniMapView.ShouldRecomputeRoute(0.0, force: true));
            Assert.True(MiniMapView.ShouldRecomputeRoute(0.01, force: true));
        }

        [Fact]
        public void UpdateRoute_ProjectsClippedRouteAndTarget_ReprojectsWithoutRecompute_AndClearsState()
        {
            var hub = new LoopbackHub();
            var content = Shared.Content;
            var server = new ServerRuntime(content, new SimSettings { Seed = 3, MapId = "test_street", Raids = false }, hub);
            var client = new ClientRuntime(content, hub.CreateClient(), "Ada");
            void Run(int ticks)
            {
                for (int i = 0; i < ticks; i++) { client.Tick(); server.Tick(); }
            }
            Run(15);
            Assert.NotEqual(0u, client.PressGo());
            Run(15);

            var sim = server.World;
            var world = client.World!;
            var me = sim.GetPlayer(world.LocalId)!;
            me.Move.X = 38f;
            me.Move.Z = 27.2f;
            Run(15);

            var guide = new MapGuide();
            var view = new MiniMapView();

            // No mail in hotbar -> no route and no target marker.
            view.Update(world, localYawRadians: 0f, guide: guide, heldSlot: 0, recomputeRoute: true);
            Assert.Empty(view.RouteSegments);
            Assert.False(view.TargetVisible);
            Assert.False(view.TargetInWindow);
            Assert.False(view.TargetPinned);

            // Mail for an in-window house (5 Larch Lane, mailbox at (52, 25)): route segments & unpinned target.
            var house5 = sim.Map.Destinations.Single(d => d.Label == "5 Larch Lane");
            var house10 = sim.Map.Destinations.Single(d => d.Label == "10 Larch Lane");
            var house1 = sim.Map.Destinations.Single(d => d.Label == "1 Larch Lane");
            var letter = content.MailKind("letter");
            Assert.True(sim.Give(me.Hotbar, ItemStack.OfMail(new MailItem { Id = 881001, Kind = letter.Index, Address = house5.MailAddress, Value = 8, SpawnShift = 1, DeadlineShift = 1 })));
            Run(10);

            int nearSlot = Enumerable.Range(0, world.Hotbar.Cols).First(x => world.Hotbar.EntryAt(x, 0)?.Stack.Address == house5.MailAddress);
            view.Update(world, localYawRadians: 0f, guide: guide, heldSlot: nearSlot, recomputeRoute: true);
            Assert.NotEmpty(view.RouteSegments);
            foreach (var seg in view.RouteSegments)
            {
                Assert.InRange(seg.X0, 0f, MiniMapView.WidgetSize);
                Assert.InRange(seg.Y0, 0f, MiniMapView.WidgetSize);
                Assert.InRange(seg.X1, 0f, MiniMapView.WidgetSize);
                Assert.InRange(seg.Y1, 0f, MiniMapView.WidgetSize);
            }
            Assert.True(view.TargetVisible);
            Assert.True(view.TargetInWindow);
            Assert.False(view.TargetPinned);
            var (expectedTx, expectedTy) = MiniMapView.WorldToPixel(house5.MailboxX, house5.MailboxZ, world.Local.X, world.Local.Z, view.RadiusM, MiniMapView.WidgetSize);
            Assert.Equal(expectedTx, view.TargetPx, 2);
            Assert.Equal(expectedTy, view.TargetPy, 2);

            // Moving without recomputeRoute keeps guide.Points untouched, re-projects existing waypoints,
            // and anchors the first clipped segment at the live window centre (size/2, size/2) so the route never lags the arrow.
            var startBeforeMove = guide.Points[0];
            float targetPxBefore = view.TargetPx;
            me.Move.X = 36f;
            me.Move.Z = 28.5f;
            Run(15);
            view.Update(world, localYawRadians: 0f, guide: guide, heldSlot: nearSlot, recomputeRoute: false);
            Assert.Equal(startBeforeMove, guide.Points[0]);
            Assert.NotEmpty(view.RouteSegments);
            float half = MiniMapView.WidgetSize * 0.5f;
            Assert.Equal(half, view.RouteSegments[0].X0, 2);
            Assert.Equal(half, view.RouteSegments[0].Y0, 2);
            Assert.True(view.TargetPx > targetPxBefore + 5f); // player moved 2 m west -> target shifted +6 px east

            // Recompute refreshes the guide's start point to the new position.
            view.Update(world, localYawRadians: 0f, guide: guide, heldSlot: nearSlot, recomputeRoute: true);
            Assert.Equal(world.Local.X, guide.Points[0].X, 2);
            Assert.Equal(world.Local.Z, guide.Points[0].Z, 2);

            // Mail for an out-of-window house (10 Larch Lane, mailbox at (80, 31)): clipped route & pinned marker.
            Assert.True(sim.Give(me.Hotbar, ItemStack.OfMail(new MailItem { Id = 881002, Kind = letter.Index, Address = house10.MailAddress, Value = 8, SpawnShift = 1, DeadlineShift = 1 })));
            Run(10);
            int farSlot = Enumerable.Range(0, world.Hotbar.Cols).First(x => world.Hotbar.EntryAt(x, 0)?.Stack.Address == house10.MailAddress);
            view.Update(world, localYawRadians: 0f, guide: guide, heldSlot: farSlot, recomputeRoute: true);
            Assert.NotEmpty(view.RouteSegments);
            Assert.Contains(view.RouteSegments, s => MathF.Abs(s.X1 - MiniMapView.WidgetSize) < 0.01f || MathF.Abs(s.X0 - MiniMapView.WidgetSize) < 0.01f);
            foreach (var seg in view.RouteSegments)
            {
                Assert.InRange(seg.X0, 0f, MiniMapView.WidgetSize);
                Assert.InRange(seg.Y0, 0f, MiniMapView.WidgetSize);
                Assert.InRange(seg.X1, 0f, MiniMapView.WidgetSize);
                Assert.InRange(seg.Y1, 0f, MiniMapView.WidgetSize);
            }
            Assert.True(view.TargetVisible);
            Assert.False(view.TargetInWindow);
            Assert.True(view.TargetPinned);
            Assert.Equal(MiniMapView.WidgetSize - MiniMapView.DotPadPx, view.TargetPx, 2);

            // ClearRoute (called when the panel hides or is locked) empties view route state without clearing the shared MapGuide.
            view.ClearRoute();
            Assert.Empty(view.RouteSegments);
            Assert.False(view.TargetVisible);
            Assert.False(view.TargetInWindow);
            Assert.False(view.TargetPinned);
            Assert.Equal((0f, 0f), (view.TargetPx, view.TargetPy));
            Assert.NotNull(guide.Target);

            // Move all hotbar mail to inventory and also place a letter in an equipped backpack:
            // route clears (hotbar empty) while MapGuide.Carried still tracks Inventory and ActiveBackpack.
            Assert.True(sim.EquipBackpack(me));
            Assert.True(sim.Give(me.Backpack, ItemStack.OfMail(new MailItem { Id = 881003, Kind = letter.Index, Address = house1.MailAddress, Value = 8, SpawnShift = 1, DeadlineShift = 1 })));
            foreach (var entry in world.Hotbar.Entries.Where(e => e.Stack.Kind == StackKind.Mail).ToList())
                Assert.NotEqual(0u, client.QuickMove(world.HotbarId, entry.EntryId));
            Run(15);

            view.Update(world, localYawRadians: 0f, guide: guide, heldSlot: 0, recomputeRoute: true);
            Assert.Empty(view.RouteSegments);
            Assert.False(view.TargetVisible);
            Assert.Null(guide.Target);
            Assert.Contains(house5.Address, guide.Carried);
            Assert.Contains(house10.Address, guide.Carried);
            Assert.Contains(house1.Address, guide.Carried);
        }
    }
}
