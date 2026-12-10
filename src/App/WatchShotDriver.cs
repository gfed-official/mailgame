using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// Flag-gated two-client verification and screenshot driver for the Apple Watch blueprint (<c>bp_watch</c>)
    /// and corner minimap (design choices 237 and 242).
    /// Host (<c>--watch-shot [--port=N --wait-players=2] --shots=DIR</c>, default map <c>test_street</c>):
    /// 1. waits for <c>WaitPlayers</c> in Lobby and starts Shift 1 Prep (shop open, <c>Unlimited</c> off);
    /// 2. verifies the minimap is hidden before purchase, prints <c>[watch] host minimap hidden</c>,
    ///    saves <c>host-before.png</c>, writes <c>host-pre-buy</c>, and waits for <c>guest-pre-buy</c>;
    /// 3. buys <c>bp_watch</c> at the Post Office counter through the real shop request path
    ///    (<see cref="ClientRuntime.PressShopKey"/>), confirms the minimap stays hidden while the shop is open,
    ///    then closes the shop and drops waiting mail in the Intake so mail-waiting highlights appear;
    /// 4. positions host on Larch Lane (38.0, 27.2) and guest 14.1 m away (52.0, 28.8) — inside the 30 m window —
    ///    verifies <see cref="MiniMapPanel"/> is visible with the guest dot and houses drawn and local arrow
    ///    centred, prints <c>[watch] host minimap shown, centre (x,z), others in window N, houses N</c>,
    ///    saves <c>host-minimap.png</c>, writes <c>host-bought</c>, and waits for <c>guest-near-done</c>;
    /// 5. exercises the minimap guide route while standing on Larch Lane (38.0, 27.2): puts a letter for an in-window
    ///    house (5 Larch Lane) in the host's hotbar, verifies <c>RouteSegmentsDrawn &gt;= 1</c> and an unpinned target
    ///    marker, prints <c>[watch] host minimap route, N segments, target at (px,py) pinned=B</c>, saves
    ///    <c>host-minimap-route.png</c>, checks hiding/recomputing across a <see cref="MapPanel"/> toggle, then swaps
    ///    to a letter for an out-of-window house (10 Larch Lane), verifies the clipped route and pinned marker,
    ///    prints the route line and saves <c>host-minimap-route-pinned.png</c>, then moves the mail out of the hotbar
    ///    and verifies <c>RouteSegmentsDrawn == 0</c> and the marker clears;
    /// 6. moves host to (22.0, 27.5) and guest to (78.0, 28.5) — 56 m apart, outside the 30 m window — checks that
    ///    the full M-key <see cref="MapPanel"/> hides the minimap and closing it restores it, checks
    ///    <c>OthersDrawn == 0</c>, prints <c>[watch] host minimap far, ...</c>, saves <c>host-minimap-far.png</c>,
    ///    writes <c>host-done</c>, waits for <c>guest-done</c>, and exits <c>SHOTS OK</c>.
    /// Guest (<c>--watch-guest --join=127.0.0.1:N --shots=DIR</c>):
    /// verifies hidden before buy (<c>guest-before.png</c> -> <c>guest-pre-buy</c>), verifies mirrored
    /// <c>ShopOwned</c> and visible minimap with host dot inside window (<c>guest-minimap.png</c> ->
    /// <c>guest-near-done</c>), verifies far view with 0 others (<c>guest-minimap-far.png</c> ->
    /// <c>guest-done</c>), and exits <c>GUEST OK</c>.
    /// </summary>
    public partial class WatchShotDriver : Node
    {
        private enum HostStep
        {
            WaitPlayers,
            StartRun,
            PreBuyPosition,
            PreBuyFlush,
            WaitGuestPreBuy,
            MoveToShop,
            BuyWatch,
            WaitBought,
            CloseShop,
            NearPosition,
            NearFlush,
            WaitGuestNear,
            RouteNearGive,
            RouteNearCheck,
            RouteNearFlush,
            RoutePinnedGive,
            RoutePinnedCheck,
            RoutePinnedFlush,
            RouteClear,
            FarPosition,
            FarCheckMapToggle,
            FarFlush,
            WaitGuestDone,
            Done,
        }

        private enum GuestStep
        {
            WaitHostPreBuy,
            PreBuyCheck,
            PreBuyFlush,
            WaitHostBought,
            NearCheck,
            NearFlush,
            WaitHostDone,
            FarCheck,
            FarFlush,
            Done,
        }

        private const int MaxStepFrames = 1800;
        private const int MaxWaitFrames = 60 * 180;
        private const int SettleFrames = 20;
        private const int FlushFrames = 4;

        // Larch Lane street tiles on test_street (z=26..30 m, flat clear road; houses at x=23, 37, 51, 65, 79).
        private const float HostNearX = 38.0f, HostNearZ = 27.2f;
        private const float GuestNearX = 52.0f, GuestNearZ = 28.8f;
        private const float HostFarX = 22.0f, HostFarZ = 27.5f;
        private const float GuestFarX = 78.0f, GuestFarZ = 28.5f;
        private const float ShopStandOff = 1.0f;
        private const uint RouteNearMailId = 0xAA000101u;
        private const uint RouteFarMailId = 0xAA000102u;

        private static readonly string[] SignalFiles =
        {
            "host-pre-buy",
            "guest-pre-buy",
            "host-bought",
            "guest-near-done",
            "host-done",
            "guest-done",
        };

        public string? ShotDir;
        public int WaitPlayers = 1;
        public bool Guest;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private readonly HudBounds _hudBounds = new HudBounds();

        private HostStep _hostStep = HostStep.WaitPlayers;
        private GuestStep _guestStep = GuestStep.WaitHostPreBuy;
        private int _frames;
        private int _settled;
        private bool _runStarted;
        private bool _buySent;
        private bool _mailSeeded;
        private bool _routeSwapSent;
        private bool _routeClearSent;

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            if (!Guest && WaitPlayers <= 1) _session.FixedTicksPerFrame = 3;
            if (!string.IsNullOrWhiteSpace(ShotDir))
            {
                DirAccess.MakeDirRecursiveAbsolute(ShotDir);
                if (!Guest)
                {
                    foreach (string name in SignalFiles) TryDelete(SignalPath(name));
                }
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { }
        }

        private string SignalPath(string name) =>
            System.IO.Path.Combine(string.IsNullOrWhiteSpace(ShotDir) ? "/tmp" : ShotDir, name);

        private void WriteSignal(string name, string content = "ok")
        {
            File.WriteAllText(SignalPath(name), content);
        }

        private bool HasSignal(string name) => File.Exists(SignalPath(name));

        private void Check(bool ok, string failure)
        {
            if (!ok) _failures.Add(failure);
        }

        private void SaveShot(string name)
        {
            if (string.IsNullOrWhiteSpace(ShotDir)) return;
            string path = System.IO.Path.Combine(ShotDir, name + ".png");
            Harness.SaveFrame(this, path);
            GD.Print($"[watch] saved {path}");
        }

        private static bool ClientNear(ClientWorld world, float x, float z, float tol = 0.35f) =>
            MathF.Abs(world.Local.X - x) <= tol && MathF.Abs(world.Local.Z - z) <= tol;

        private static void Teleport(Player p, float x, float z)
        {
            p.Move.X = x;
            p.Move.Z = z;
        }

        private void CheckMinimapGeometry(MiniMapPanel mm, string who)
        {
            var size = mm.Size;
            float cx = (size.X > 1f ? size.X : MiniMapView.WidgetSize) * 0.5f;
            float cy = (size.Y > 1f ? size.Y : MiniMapView.WidgetSize) * 0.5f;
            Check(MathF.Abs(mm.LocalArrowPos.X - cx) < 1f && MathF.Abs(mm.LocalArrowPos.Y - cy) < 1f,
                $"{who}: local arrow at {mm.LocalArrowPos}, expected centre ({cx:0.0}, {cy:0.0})");
            Check(FontCheck.MissingGlyphs(_screen.Hud).Length == 0, $"{who}: missing HUD glyphs: {FontCheck.MissingGlyphs(_screen.Hud)}");
            if (_screen.Hud.GetParent() is Node uiLayer) _hudBounds.Check(uiLayer, _failures);
        }

        private static string FormatShownLine(string role, string tag, MiniMapPanel mm) =>
            string.Format(
                CultureInfo.InvariantCulture,
                "[watch] {0} minimap {1}, centre ({2:0.0},{3:0.0}), others in window {4}, houses {5}",
                role, tag, mm.CentreWorld.X, mm.CentreWorld.Y, mm.OthersDrawn, mm.HousesDrawn);

        private static string FormatRouteLine(MiniMapPanel mm) =>
            string.Format(
                CultureInfo.InvariantCulture,
                "[watch] host minimap route, {0} segments, target at ({1:0.0},{2:0.0}) pinned={3}",
                mm.RouteSegmentsDrawn, mm.View.TargetPx, mm.View.TargetPy, mm.View.TargetPinned);

        public override void _Process(double delta)
        {
            if (Guest)
            {
                if (_guestStep == GuestStep.Done) return;
                GuestProcess();
            }
            else
            {
                if (_hostStep == HostStep.Done) return;
                HostProcess();
            }
        }

        private void AdvanceHost(HostStep next)
        {
            _hostStep = next;
            _frames = 0;
            _settled = 0;
        }

        private void AdvanceGuest(GuestStep next)
        {
            _guestStep = next;
            _frames = 0;
            _settled = 0;
        }

        // ---------------------------------------------------------------- guest

        private void GuestProcess()
        {
            var client = _session.Client;
            var world = client.World;
            if (world == null || !world.HasLocal) return;
            var mm = _screen.MiniMap;
            _screen.Hud.Refresh();

            int limit = _guestStep is GuestStep.WaitHostPreBuy or GuestStep.WaitHostBought or GuestStep.WaitHostDone
                ? MaxWaitFrames : MaxStepFrames;
            if (++_frames > limit)
            {
                _failures.Add($"guest timed out at {_guestStep} (phase={world.Global.Phase}, owned={world.ShopOwned.Count}, visible={mm.Visible}, others={mm.OthersDrawn}, houses={mm.HousesDrawn})");
                _guestStep = GuestStep.Done;
                Harness.Finish(this, _failures, ok: "GUEST OK", fail: "GUEST FAIL: ");
                return;
            }

            var watch = world.Content.ShopItem(MiniMapView.BlueprintId);

            switch (_guestStep)
            {
                case GuestStep.WaitHostPreBuy:
                    if (!HasSignal("host-pre-buy") || world.Global.Phase != RunPhase.Prep) return;
                    client.Input.YawRadians = MathF.PI * 0.5f;
                    client.Input.PitchRadians = -0.08f;
                    AdvanceGuest(GuestStep.PreBuyCheck);
                    return;

                case GuestStep.PreBuyCheck:
                    if (!ClientNear(world, GuestNearX, GuestNearZ) && _frames < 120) return;
                    if (++_settled < 8) return;
                    mm.RefreshNow();
                    Check(!world.ShopOwned.Contains(watch), "guest already owned bp_watch before host purchase");
                    Check(!mm.Visible, "guest minimap was visible before bp_watch was purchased");
                    GD.Print("[watch] guest minimap hidden");
                    SaveShot("guest-before");
                    AdvanceGuest(GuestStep.PreBuyFlush);
                    return;

                case GuestStep.PreBuyFlush:
                    if (_frames < FlushFrames) return;
                    WriteSignal("guest-pre-buy");
                    AdvanceGuest(GuestStep.WaitHostBought);
                    return;

                case GuestStep.WaitHostBought:
                    if (!HasSignal("host-bought")) return;
                    client.Input.YawRadians = MathF.PI * 0.5f;
                    client.Input.PitchRadians = -0.08f;
                    AdvanceGuest(GuestStep.NearCheck);
                    return;

                case GuestStep.NearCheck:
                    mm.RefreshNow();
                    if (!world.ShopOwned.Contains(watch) || !mm.Visible || !ClientNear(world, GuestNearX, GuestNearZ) || mm.OthersDrawn < 1 || mm.HousesDrawn < 4)
                        return;
                    if (world.MailWaiting.Count == 0 && _frames < 90) return;
                    if (++_settled < SettleFrames) return;
                    mm.RefreshNow();
                    Check(world.ShopOwned.Contains(watch), "guest ShopOwned did not mirror bp_watch");
                    Check(mm.Visible, "guest minimap not visible after bp_watch purchase");
                    Check(mm.OthersDrawn == 1, $"guest near shot expected 1 other in window, got {mm.OthersDrawn}");
                    Check(mm.HousesDrawn >= 4, $"guest near shot expected >= 4 houses, got {mm.HousesDrawn}");
                    Check(mm.MailHousesDrawn >= 1, $"guest near shot expected >= 1 mail-waiting house, got {mm.MailHousesDrawn}");
                    CheckMinimapGeometry(mm, "guest-near");
                    GD.Print(FormatShownLine("guest", "shown", mm));
                    SaveShot("guest-minimap");
                    AdvanceGuest(GuestStep.NearFlush);
                    return;

                case GuestStep.NearFlush:
                    if (_frames < FlushFrames) return;
                    WriteSignal("guest-near-done");
                    AdvanceGuest(GuestStep.WaitHostDone);
                    return;

                case GuestStep.WaitHostDone:
                    if (!HasSignal("host-done")) return;
                    client.Input.YawRadians = MathF.PI * 0.5f;
                    client.Input.PitchRadians = -0.08f;
                    AdvanceGuest(GuestStep.FarCheck);
                    return;

                case GuestStep.FarCheck:
                    mm.RefreshNow();
                    if (!ClientNear(world, GuestFarX, GuestFarZ) || mm.OthersDrawn != 0) return;
                    if (++_settled < SettleFrames) return;
                    mm.RefreshNow();
                    Check(mm.Visible, "guest minimap not visible in far shot");
                    Check(mm.OthersDrawn == 0, $"guest far shot expected 0 others in window, got {mm.OthersDrawn}");
                    Check(mm.HousesDrawn >= 4, $"guest far shot expected >= 4 houses, got {mm.HousesDrawn}");
                    CheckMinimapGeometry(mm, "guest-far");
                    GD.Print(FormatShownLine("guest", "far", mm));
                    SaveShot("guest-minimap-far");
                    AdvanceGuest(GuestStep.FarFlush);
                    return;

                case GuestStep.FarFlush:
                    if (_frames < FlushFrames) return;
                    WriteSignal("guest-done");
                    _guestStep = GuestStep.Done;
                    Harness.Finish(this, _failures, ok: "GUEST OK", fail: "GUEST FAIL: ", delaySeconds: 0.5);
                    return;
            }
        }

        // ---------------------------------------------------------------- host

        private void HostProcess()
        {
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal) return;
            var hostPlayer = server.GetPlayer(world.LocalId);
            if (hostPlayer == null) return;
            var mm = _screen.MiniMap;
            _screen.Hud.Refresh();

            // Keep Prep open for the duration of the shot sequence even under slow software rendering.
            if (server.Run.Phase == RunPhase.Prep && server.Run.PhaseEndTick < server.Tick + 30 * 120)
                server.Run.PhaseEndTick = server.Tick + 30 * 300;

            int limit = _hostStep is HostStep.WaitPlayers or HostStep.WaitGuestPreBuy or HostStep.WaitGuestNear or HostStep.WaitGuestDone
                ? MaxWaitFrames : MaxStepFrames;
            if (++_frames > limit)
            {
                _failures.Add($"host timed out at {_hostStep} (phase={server.Run.Phase}/{world.Global.Phase}, players={_session.Server!.PlayerCount}/{world.Players.Count}, owned={world.ShopOwned.Count}, visible={mm.Visible}, others={mm.OthersDrawn}, houses={mm.HousesDrawn}, route={mm.RouteSegmentsDrawn})");
                _hostStep = HostStep.Done;
                Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                return;
            }

            var watch = world.Content.ShopItem(MiniMapView.BlueprintId);
            int expectedOthers = WaitPlayers > 1 ? 1 : 0;

            void PlacePlayers(float hx, float hz, float gx, float gz)
            {
                Teleport(hostPlayer, hx, hz);
                foreach (var p in server.Players)
                    if (p.Id != hostPlayer.Id) Teleport(p, gx, gz);
            }

            switch (_hostStep)
            {
                case HostStep.WaitPlayers:
                    if (_session.Server!.PlayerCount < WaitPlayers || world.Players.Count < WaitPlayers)
                    {
                        if (_frames % 60 == 0) GD.Print($"[watch] host waiting for {WaitPlayers} players: server={_session.Server.PlayerCount} client={world.Players.Count}");
                        return;
                    }
                    Check(!world.Unlimited, "watch-shot expects Unlimited off so pre-buy minimap starts hidden");
                    GD.Print($"[watch] {world.Players.Count} players connected on {world.Map.Id}; starting Prep");
                    _runStarted = false;
                    AdvanceHost(HostStep.StartRun);
                    return;

                case HostStep.StartRun:
                    if (server.Run.Phase == RunPhase.Lobby && !_runStarted && client.PendingRequestCount == 0)
                    {
                        uint req = client.PressGo();
                        if (req != 0) _runStarted = true;
                        return;
                    }
                    if (server.Run.Phase != RunPhase.Prep || world.Global.Phase != RunPhase.Prep) return;
                    PlacePlayers(HostNearX, HostNearZ, GuestNearX, GuestNearZ);
                    client.Input.YawRadians = -MathF.PI * 0.25f;
                    client.Input.PitchRadians = -0.08f;
                    AdvanceHost(HostStep.PreBuyPosition);
                    return;

                case HostStep.PreBuyPosition:
                    if (!ClientNear(world, HostNearX, HostNearZ)) return;
                    if (++_settled < 10) return;
                    mm.RefreshNow();
                    Check(!world.ShopOwned.Contains(watch) && !server.OwnsBlueprint(MiniMapView.BlueprintId),
                        "host already owned bp_watch before purchase");
                    Check(!mm.Visible, "host minimap was visible before bp_watch was purchased");
                    GD.Print("[watch] host minimap hidden");
                    SaveShot("host-before");
                    AdvanceHost(HostStep.PreBuyFlush);
                    return;

                case HostStep.PreBuyFlush:
                    if (_frames < FlushFrames) return;
                    WriteSignal("host-pre-buy");
                    AdvanceHost(WaitPlayers > 1 ? HostStep.WaitGuestPreBuy : HostStep.MoveToShop);
                    return;

                case HostStep.WaitGuestPreBuy:
                    if (!HasSignal("guest-pre-buy")) return;
                    AdvanceHost(HostStep.MoveToShop);
                    return;

                case HostStep.MoveToShop:
                {
                    var po = server.Map.PostOffice;
                    if (_frames == 1)
                    {
                        if (server.Economy.Wallet < watch.Price + 100)
                            server.Economy.AddLoot(watch.Price + 100 - server.Economy.Wallet);
                        Teleport(hostPlayer, po.ShopX + ShopStandOff, po.ShopZ);
                        client.Input.YawRadians = MathF.PI * 0.5f;
                        client.Input.PitchRadians = -0.2f;
                        return;
                    }
                    if (!ClientNear(world, po.ShopX + ShopStandOff, po.ShopZ) || world.Global.Wallet < watch.Price) return;
                    _buySent = false;
                    AdvanceHost(HostStep.BuyWatch);
                    return;
                }

                case HostStep.BuyWatch:
                    if (!world.ShopOpen)
                    {
                        Check(client.OpenShop(), "host could not open shop at PO counter");
                        return;
                    }
                    if (!_screen.Inventory.Visible || !_screen.Inventory.Shop.Visible) return;
                    if (!_buySent)
                    {
                        mm.RefreshNow();
                        Check(!mm.Visible, "minimap showed while shop was open before buy");
                        int place = world.ShopShelf.ToList().IndexOf(watch);
                        Check(place >= 0 && world.ShopState(watch) == OpResult.Ok,
                            $"bp_watch not buyable at shelf place {place}: state={world.ShopState(watch)}");
                        Check(client.PressShopKey(place), $"PressShopKey({place}) failed for bp_watch");
                        _buySent = true;
                        AdvanceHost(HostStep.WaitBought);
                    }
                    return;

                case HostStep.WaitBought:
                    if (!world.ShopOwned.Contains(watch) || !server.OwnsBlueprint(MiniMapView.BlueprintId) || client.PendingRequestCount > 0)
                        return;
                    mm.RefreshNow();
                    Check(!mm.Visible, "minimap showed while shop panel was still open after buying bp_watch");
                    client.CloseShop();
                    if (!_mailSeeded)
                    {
                        SeedWaitingMail(server);
                        _mailSeeded = true;
                    }
                    AdvanceHost(HostStep.CloseShop);
                    return;

                case HostStep.CloseShop:
                    if (world.ShopOpen || _screen.Inventory.Visible) return;
                    PlacePlayers(HostNearX, HostNearZ, GuestNearX, GuestNearZ);
                    client.Input.YawRadians = -MathF.PI * 0.25f;
                    client.Input.PitchRadians = -0.08f;
                    AdvanceHost(HostStep.NearPosition);
                    return;

                case HostStep.NearPosition:
                    mm.RefreshNow();
                    if (!ClientNear(world, HostNearX, HostNearZ) || !mm.Visible || mm.OthersDrawn != expectedOthers || mm.HousesDrawn < 4)
                        return;
                    if (world.MailWaiting.Count == 0 && _frames < 90) return;
                    if (++_settled < SettleFrames) return;
                    mm.RefreshNow();
                    Check(mm.Visible, "host minimap not visible after closing shop");
                    Check(mm.OthersDrawn == expectedOthers, $"host near shot expected {expectedOthers} others in window, got {mm.OthersDrawn}");
                    Check(mm.HousesDrawn >= 4, $"host near shot expected >= 4 houses, got {mm.HousesDrawn}");
                    Check(mm.MailHousesDrawn >= 1, $"host near shot expected >= 1 mail-waiting house, got {mm.MailHousesDrawn}");
                    CheckMinimapGeometry(mm, "host-near");
                    GD.Print(FormatShownLine("host", "shown", mm));
                    SaveShot("host-minimap");
                    AdvanceHost(HostStep.NearFlush);
                    return;

                case HostStep.NearFlush:
                    if (_frames < FlushFrames) return;
                    WriteSignal("host-bought");
                    AdvanceHost(WaitPlayers > 1 ? HostStep.WaitGuestNear : HostStep.RouteNearGive);
                    return;

                case HostStep.WaitGuestNear:
                    if (!HasSignal("guest-near-done")) return;
                    AdvanceHost(HostStep.RouteNearGive);
                    return;

                case HostStep.RouteNearGive:
                {
                    var nearDest = server.Map.Destinations.FirstOrDefault(d => d.Label == "5 Larch Lane")
                        ?? server.Map.Destinations.FirstOrDefault(d =>
                            MiniMapView.InWindow(d.MailboxX, d.MailboxZ, HostNearX, HostNearZ, MiniMapView.DefaultRadiusM)
                            && MathF.Abs(d.MailboxX - HostNearX) + MathF.Abs(d.MailboxZ - HostNearZ) >= 6f)
                        ?? server.Map.Destinations.First(d =>
                            MiniMapView.InWindow(d.MailboxX, d.MailboxZ, HostNearX, HostNearZ, MiniMapView.DefaultRadiusM));
                    Check(GiveRouteLetter(server, hostPlayer, nearDest, RouteNearMailId), "host could not place near route mail in hotbar");
                    AdvanceHost(HostStep.RouteNearCheck);
                    return;
                }

                case HostStep.RouteNearCheck:
                {
                    var entry = world.Hotbar.Entries.FirstOrDefault(e => e.Stack.Kind == StackKind.Mail && e.Stack.Mail.Any(m => m.Id == RouteNearMailId));
                    if (entry == null || client.PendingRequestCount > 0) return;
                    client.Input.HeldSlot = (byte)entry.X;
                    mm.RefreshNow();
                    if (!mm.Visible || mm.RouteSegmentsDrawn < 1 || !mm.View.TargetVisible) return;
                    if (++_settled < 6) return;
                    mm.RefreshNow();
                    Check(mm.Visible, "host minimap not visible during near route check");
                    Check(mm.RouteSegmentsDrawn >= 1, $"host minimap near route expected >= 1 segment, got {mm.RouteSegmentsDrawn}");
                    Check(mm.View.TargetVisible, "host minimap near route target marker not visible");
                    Check(mm.View.TargetInWindow && !mm.View.TargetPinned,
                        $"host minimap near route expected in-window target, got inWindow={mm.View.TargetInWindow} pinned={mm.View.TargetPinned}");
                    CheckMinimapGeometry(mm, "host-route");
                    GD.Print(FormatRouteLine(mm));
                    SaveShot("host-minimap-route");
                    AdvanceHost(HostStep.RouteNearFlush);
                    return;
                }

                case HostStep.RouteNearFlush:
                    if (_frames < FlushFrames) return;
                    // Verify opening the shared-MapGuide M-key MapPanel hides and clears the minimap route, and closing restores it immediately.
                    _screen.Map.Toggle();
                    mm.RefreshNow();
                    Check(_screen.Map.Visible && !mm.Visible && mm.RouteSegmentsDrawn == 0 && !mm.View.TargetVisible,
                        $"minimap route did not clear while MapPanel was open (visible={mm.Visible}, segments={mm.RouteSegmentsDrawn}, target={mm.View.TargetVisible})");
                    _screen.Map.Toggle();
                    mm.RefreshNow();
                    Check(!_screen.Map.Visible && mm.Visible && mm.RouteSegmentsDrawn >= 1 && mm.View.TargetVisible && !mm.View.TargetPinned,
                        $"minimap route did not recompute immediately on closing MapPanel (visible={mm.Visible}, segments={mm.RouteSegmentsDrawn}, target={mm.View.TargetVisible})");
                    _routeSwapSent = false;
                    AdvanceHost(HostStep.RoutePinnedGive);
                    return;

                case HostStep.RoutePinnedGive:
                {
                    if (!_routeSwapSent)
                    {
                        foreach (var entry in world.Hotbar.Entries.Where(e => e.Stack.Kind == StackKind.Mail).ToList())
                            Check(client.QuickMove(world.HotbarId, entry.EntryId) != 0, "could not move near route mail out of hotbar");
                        _routeSwapSent = true;
                        return;
                    }
                    if (client.PendingRequestCount > 0 || world.Hotbar.Entries.Any(e => e.Stack.Kind == StackKind.Mail)) return;
                    var farDest = server.Map.Destinations.FirstOrDefault(d => d.Label == "10 Larch Lane")
                        ?? server.Map.Destinations.First(d =>
                            !MiniMapView.InWindow(d.MailboxX, d.MailboxZ, HostNearX, HostNearZ, MiniMapView.DefaultRadiusM));
                    Check(GiveRouteLetter(server, hostPlayer, farDest, RouteFarMailId), "host could not place far route mail in hotbar");
                    AdvanceHost(HostStep.RoutePinnedCheck);
                    return;
                }

                case HostStep.RoutePinnedCheck:
                {
                    var entry = world.Hotbar.Entries.FirstOrDefault(e => e.Stack.Kind == StackKind.Mail && e.Stack.Mail.Any(m => m.Id == RouteFarMailId));
                    if (entry == null || client.PendingRequestCount > 0) return;
                    client.Input.HeldSlot = (byte)entry.X;
                    mm.RefreshNow();
                    if (!mm.Visible || mm.RouteSegmentsDrawn < 1 || !mm.View.TargetVisible) return;
                    if (++_settled < 6) return;
                    mm.RefreshNow();
                    Check(mm.Visible, "host minimap not visible during pinned route check");
                    Check(mm.RouteSegmentsDrawn >= 1, $"host minimap pinned route expected >= 1 segment, got {mm.RouteSegmentsDrawn}");
                    Check(mm.View.TargetVisible, "host minimap pinned route target marker not visible");
                    Check(!mm.View.TargetInWindow && mm.View.TargetPinned,
                        $"host minimap pinned route expected pinned target, got inWindow={mm.View.TargetInWindow} pinned={mm.View.TargetPinned}");
                    CheckMinimapGeometry(mm, "host-route-pinned");
                    GD.Print(FormatRouteLine(mm));
                    SaveShot("host-minimap-route-pinned");
                    AdvanceHost(HostStep.RoutePinnedFlush);
                    return;
                }

                case HostStep.RoutePinnedFlush:
                    if (_frames < FlushFrames) return;
                    _routeClearSent = false;
                    AdvanceHost(HostStep.RouteClear);
                    return;

                case HostStep.RouteClear:
                {
                    if (!_routeClearSent)
                    {
                        foreach (var entry in world.Hotbar.Entries.Where(e => e.Stack.Kind == StackKind.Mail).ToList())
                            Check(client.QuickMove(world.HotbarId, entry.EntryId) != 0, "could not remove far route mail from hotbar");
                        client.Input.HeldSlot = 0;
                        _routeClearSent = true;
                        return;
                    }
                    if (client.PendingRequestCount > 0 || world.Hotbar.Entries.Any(e => e.Stack.Kind == StackKind.Mail)) return;
                    mm.RefreshNow();
                    Check(mm.RouteSegmentsDrawn == 0, $"host minimap after removing mail expected 0 route segments, got {mm.RouteSegmentsDrawn}");
                    Check(!mm.View.TargetVisible && !mm.View.TargetInWindow && !mm.View.TargetPinned,
                        $"host minimap target marker did not clear after removing mail (visible={mm.View.TargetVisible}, inWindow={mm.View.TargetInWindow}, pinned={mm.View.TargetPinned})");
                    PlacePlayers(HostFarX, HostFarZ, GuestFarX, GuestFarZ);
                    client.Input.YawRadians = -MathF.PI * 0.5f;
                    client.Input.PitchRadians = -0.08f;
                    AdvanceHost(HostStep.FarPosition);
                    return;
                }

                case HostStep.FarPosition:
                    mm.RefreshNow();
                    if (!ClientNear(world, HostFarX, HostFarZ) || mm.OthersDrawn != 0) return;
                    if (++_settled < SettleFrames) return;
                    // Verify M-key MapPanel hides the minimap and closing MapPanel restores it.
                    _screen.Map.Toggle();
                    mm.RefreshNow();
                    Check(_screen.Map.Visible && !mm.Visible, "minimap stayed visible while M-key MapPanel was open");
                    _screen.Map.Toggle();
                    mm.RefreshNow();
                    Check(!_screen.Map.Visible && mm.Visible, "minimap did not return after closing M-key MapPanel");
                    AdvanceHost(HostStep.FarCheckMapToggle);
                    return;

                case HostStep.FarCheckMapToggle:
                    if (_frames < 3) return;
                    mm.RefreshNow();
                    Check(mm.Visible, "host minimap not visible in far shot");
                    Check(mm.OthersDrawn == 0, $"host far shot expected 0 others in window, got {mm.OthersDrawn}");
                    Check(mm.HousesDrawn >= 4, $"host far shot expected >= 4 houses, got {mm.HousesDrawn}");
                    CheckMinimapGeometry(mm, "host-far");
                    GD.Print(FormatShownLine("host", "far", mm));
                    SaveShot("host-minimap-far");
                    AdvanceHost(HostStep.FarFlush);
                    return;

                case HostStep.FarFlush:
                    if (_frames < FlushFrames) return;
                    WriteSignal("host-done");
                    if (WaitPlayers <= 1)
                    {
                        _hostStep = HostStep.Done;
                        Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: 0.25);
                        return;
                    }
                    AdvanceHost(HostStep.WaitGuestDone);
                    return;

                case HostStep.WaitGuestDone:
                    if (!HasSignal("guest-done")) return;
                    _hostStep = HostStep.Done;
                    Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: 0.5);
                    return;
            }
        }

        private static bool GiveRouteLetter(SimWorld server, Player hostPlayer, DestinationDef dest, uint mailId)
        {
            var letter = server.Content.MailKind("letter");
            return server.Give(hostPlayer.Hotbar, ItemStack.OfMail(new MailItem
            {
                Id = mailId,
                Kind = letter.Index,
                Address = dest.MailAddress,
                Value = (ushort)letter.BaseValue,
                SpawnShift = (byte)server.Run.Shift,
                DeadlineShift = (byte)server.Run.Shift,
            }));
        }

        /// <summary>Puts waiting letters for nearby houses into the Intake so mail-waiting rings show on both minimaps.</summary>
        private void SeedWaitingMail(SimWorld server)
        {
            var letter = server.Content.MailKind("letter");
            uint id = 0xAA000001u;
            foreach (string label in new[] { "3 Larch Lane", "6 Larch Lane" })
            {
                var dest = server.Map.Destinations.FirstOrDefault(d => d.Label == label);
                if (dest == null) continue;
                server.Give(server.Intake, ItemStack.OfMail(new MailItem
                {
                    Id = id++,
                    Kind = letter.Index,
                    Address = dest.Address,
                    Value = (ushort)letter.BaseValue,
                    SpawnShift = (byte)server.Run.Shift,
                    DeadlineShift = (byte)server.Run.Shift,
                }));
            }
        }
    }
}
