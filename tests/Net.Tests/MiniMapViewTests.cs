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
    }
}
