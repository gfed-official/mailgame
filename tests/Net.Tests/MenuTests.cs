using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Client.Menu;
using PerformativeMail.Client.Meta;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Unit and flow tests for the Main Menu, Pause Menu, CLI flag bypass, Join address validation,
    /// solo-only pause rule, and Leave confirmation reusing the existing 120 s disconnect grace.
    /// </summary>
    public class MenuTests
    {
        private static ContentDb Content => Shared.Content;

        // --- Flag bypass (LaunchPolicy) ----------------------------------------------------------

        [Fact]
        public void PlainLaunchAndExplicitMenuFlag_ShowMenu_WhileHeadlessAndDedicatedNeverDo()
        {
            // Plain windowed launch with no flags shows the main menu.
            Assert.True(LaunchPolicy.ShouldShowMainMenu(Array.Empty<string>(), isHeadless: false));
            // Explicit opt-in --menu shows the main menu (including alongside --shots).
            Assert.True(LaunchPolicy.ShouldShowMainMenu(new[] { "--menu" }, isHeadless: false));
            Assert.True(LaunchPolicy.ShouldShowMainMenu(new[] { "--menu", "--shots=/tmp/shots", "--low" }, isHeadless: false));
            Assert.True(LaunchPolicy.ShouldRunMenuShots(new[] { "--menu", "--shots=/tmp/shots" }, isHeadless: false, "/tmp/shots"));

            // Plain launch without --menu does not trigger automated menu shots.
            Assert.False(LaunchPolicy.ShouldRunMenuShots(Array.Empty<string>(), isHeadless: false, "/tmp/shots"));
            Assert.False(LaunchPolicy.ShouldRunMenuShots(new[] { "--menu" }, isHeadless: false, null));

            // Headless and dedicated modes NEVER show a menu, even with no flags or with --menu.
            Assert.False(LaunchPolicy.ShouldShowMainMenu(Array.Empty<string>(), isHeadless: true));
            Assert.False(LaunchPolicy.ShouldShowMainMenu(new[] { "--menu" }, isHeadless: true));
            Assert.False(LaunchPolicy.ShouldShowMainMenu(new[] { "--server" }, isHeadless: false));
            Assert.False(LaunchPolicy.ShouldShowMainMenu(new[] { "--server", "--menu" }, isHeadless: false));
            Assert.False(LaunchPolicy.ShouldShowMainMenu(new[] { "--server", "--port=24565", "--quick" }, isHeadless: true));
            // --smoke always bypasses, even if someone combined it with --menu.
            Assert.False(LaunchPolicy.ShouldShowMainMenu(new[] { "--smoke", "--menu" }, isHeadless: false));
        }

        public static IEnumerable<object[]> HarnessFlagCombinations()
        {
            // Every harness and CLI flag combination listed in Boot.cs and PROGRESS.md Commands.
            yield return new object[] { new[] { "--smoke" } };
            yield return new object[] { new[] { "--smoke", "--seed=1" } };
            yield return new object[] { new[] { "--smoke", "--shots=/tmp/shots" } };
            yield return new object[] { new[] { "--smoke", "--seed=1", "--shift=2", "--no-quota", "--raid", "--playtest-package" } };
            yield return new object[] { new[] { "--smoke", "--debug-world" } };
            yield return new object[] { new[] { "--smoke", "--world=large", "--shift=4", "--boat-route" } };
            yield return new object[] { new[] { "--debug-world" } };
            yield return new object[] { new[] { "--debug-world", "--solo", "--shots=/tmp/dbg" } };
            yield return new object[] { new[] { "--seed=7", "--name=Ada" } };
            yield return new object[] { new[] { "--quick" } };
            yield return new object[] { new[] { "--world=island", "--seed=7" } };
            yield return new object[] { new[] { "--world=large", "--seed=7" } };
            yield return new object[] { new[] { "--map=test_street" } };
            yield return new object[] { new[] { "--profile=/tmp/p.json" } };
            yield return new object[] { new[] { "--low" } };
            yield return new object[] { new[] { "--solo" } };
            yield return new object[] { new[] { "--solo", "--lookdev=/tmp/look" } };
            yield return new object[] { new[] { "--solo", "--lookdev=/tmp/look", "--lookdev-views=street:17,1.6,28.5:40,2.2,27" } };
            yield return new object[] { new[] { "--port=24600" } };
            yield return new object[] { new[] { "--join=192.168.1.20" } };
            yield return new object[] { new[] { "--join=127.0.0.1:24565", "--raid", "--playtest-package", "--playtest-mailbox" } };
            yield return new object[] { new[] { "--join=192.168.1.20", "--raid", "--playtest-no-timer" } };
            yield return new object[] { new[] { "--bot", "--wait-players=2" } };
            yield return new object[] { new[] { "--bot", "--join=127.0.0.1", "--quit-after=60" } };
            yield return new object[] { new[] { "--playtest-no-timer" } };
            yield return new object[] { new[] { "--playtest-mailbox" } };
            yield return new object[] { new[] { "--shift=2", "--no-quota", "--raid" } };
            yield return new object[] { new[] { "--raid", "--playtest-package" } };
            yield return new object[] { new[] { "--playtest-wallet=500" } };
            yield return new object[] { new[] { "--playtest-materials" } };
            yield return new object[] { new[] { "--playtest-stamps" } };
            yield return new object[] { new[] { "--playtest-unlocks" } };
            yield return new object[] { new[] { "--playtest-perks=big_pockets,express_lane" } };
            yield return new object[] { new[] { "--playtest-tips" } };
            yield return new object[] { new[] { "--event=fog" } };
            yield return new object[] { new[] { "--server", "--port=24565", "--world=large", "--seed=1", "--max-players=8", "--idle-shutdown=60", "--quick" } };
            yield return new object[] { new[] { "--join=127.0.0.1", "--net-latency=50", "--net-jitter=10", "--net-loss=2", "--net-timeout=120" } };
            yield return new object[] { new[] { "--perf-capture=/tmp/perf", "--bot", "--quick", "--solo", "--world=large", "--seed=1", "--shift=5", "--raid", "--no-quota", "--playtest-factory=1500:5000", "--playtest-raiders=40", "--perf-seconds=60", "--no-belt-lod" } };
        }

        [Theory]
        [MemberData(nameof(HarnessFlagCombinations))]
        public void EveryHarnessFlagCombination_SkipsTheMainMenu(string[] args)
        {
            Assert.False(LaunchPolicy.ShouldShowMainMenu(args, isHeadless: false));
            Assert.False(LaunchPolicy.ShouldShowMainMenu(args, isHeadless: true));
        }

        // --- Join address validation -------------------------------------------------------------

        [Theory]
        [InlineData("127.0.0.1", "127.0.0.1", 24565)]
        [InlineData(" 192.168.1.20:24600 ", "192.168.1.20", 24600)]
        [InlineData("localhost", "localhost", 24565)]
        [InlineData("mail-host.local:1", "mail-host.local", 1)]
        [InlineData("server.example.com:65535", "server.example.com", 65535)]
        [InlineData("[::1]:24600", "::1", 24600)]
        [InlineData("[::1]", "::1", 24565)]
        [InlineData("::1", "::1", 24565)]
        public void ValidJoinAddresses_ParseHostAndPort(string raw, string expectedHost, int expectedPort)
        {
            Assert.True(JoinAddress.TryParse(raw, JoinAddress.DefaultPort, out string host, out int port, out string? error));
            Assert.Null(error);
            Assert.Equal(expectedHost, host);
            Assert.Equal(expectedPort, port);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("127.0.0.1 24565")]
        [InlineData("127.0.0.1:")]
        [InlineData("127.0.0.1:0")]
        [InlineData("127.0.0.1:65536")]
        [InlineData("127.0.0.1:-5")]
        [InlineData("127.0.0.1:abc")]
        [InlineData(":24565")]
        [InlineData("999.999.999.999")]
        [InlineData("127.0.0.1.5")]
        [InlineData("[::1")]
        [InlineData("[::1]:0")]
        [InlineData("[not-ipv6]:24565")]
        [InlineData("http://127.0.0.1")]
        [InlineData(".example.com")]
        [InlineData("example..com")]
        [InlineData("-badhost")]
        public void InvalidJoinAddresses_AreRejectedWithAnError(string? raw)
        {
            Assert.False(JoinAddress.TryParse(raw, JoinAddress.DefaultPort, out _, out _, out string? error));
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        // --- Invite address formatting -----------------------------------------------------------

        [Fact]
        public void InviteAddress_PrefersLanIpv4AndFormatsHostSoloAndGuestModes()
        {
            Assert.Equal("192.168.1.42", InviteAddress.PickLocalIp(new[] { "127.0.0.1", "169.254.1.2", "::1", "192.168.1.42", "10.0.0.5" }));
            Assert.Equal("127.0.0.1", InviteAddress.PickLocalIp(new[] { "127.0.0.1", "::1" }));

            var hosted = InviteAddress.ForSession(isHost: true, listenPort: 24565, remoteAddress: null, remotePort: 0, localIp: "192.168.1.42", seedCode: "PM1-TEST-00000001");
            Assert.Equal("192.168.1.42:24565", hosted.Display);
            Assert.Equal("192.168.1.42:24565", hosted.CopyValue);
            Assert.Equal("PM1-TEST-00000001", hosted.SeedCode);

            var solo = InviteAddress.ForSession(isHost: true, listenPort: 0, remoteAddress: null, remotePort: 0, localIp: "192.168.1.42");
            Assert.Null(solo.CopyValue);
            Assert.Contains("Solo", solo.Display, StringComparison.OrdinalIgnoreCase);

            var guest = InviteAddress.ForSession(isHost: false, listenPort: 0, remoteAddress: "10.0.0.9", remotePort: 24600, localIp: null);
            Assert.Equal("10.0.0.9:24600", guest.Display);
            Assert.Equal("10.0.0.9:24600", guest.CopyValue);
        }

        // --- Main menu state machine & profile/cosmetics -----------------------------------------

        [Fact]
        public void MainMenuFlow_HandlesNavigationJoinValidationVersionAndProfileEdits()
        {
            var profile = MetaProfile.Create("Postie");
            profile.RankXp = 15 * 500; // rank 16: opens Post Red uniform and Red cap
            var store = new MemoryProfileStore();
            var menu = new MainMenuController(Content, profile, store);

            Assert.Equal(MainMenuView.Home, menu.View);
            Assert.True(menu.FreePlayLocked);
            Assert.Contains(Protocol.Version, menu.VersionLine);
            Assert.Contains($"{Protocol.Hash(Content):x8}", menu.VersionLine);

            // Play -> invalid join stays on Play with error, never fires JoinRequested.
            menu.OpenPlay();
            Assert.Equal(MainMenuView.Play, menu.View);
            string? joinedHost = null;
            int joinedPort = 0;
            menu.JoinRequested += (h, p) => { joinedHost = h; joinedPort = p; };
            Assert.False(menu.TryRequestJoin("bad:99999"));
            Assert.NotNull(menu.JoinError);
            Assert.Equal(MainMenuView.Play, menu.View);
            Assert.Null(joinedHost);

            // Valid join moves to Connecting and fires JoinRequested; failure returns to Play with reason.
            Assert.True(menu.TryRequestJoin("192.168.1.10:24600"));
            Assert.Equal(MainMenuView.Connecting, menu.View);
            Assert.Equal(("192.168.1.10", 24600), (joinedHost, joinedPort));
            menu.OnConnectionFailed("Could not join: no answer from the host");
            Assert.Equal(MainMenuView.Play, menu.View);
            Assert.Equal("Could not join: no answer from the host", menu.JoinError);

            // Esc returns to Home.
            menu.HandleEscape();
            Assert.Equal(MainMenuView.Home, menu.View);

            // Profile name edit and cosmetics persist to the profile store.
            menu.OpenProfile();
            Assert.False(menu.TrySetDisplayName("   ", out string? nameErr));
            Assert.NotNull(nameErr);
            Assert.True(menu.TrySetDisplayName("Ada Lovelace", out nameErr));
            Assert.Null(nameErr);
            Assert.Equal("Ada Lovelace", profile.DisplayName);
            Assert.Equal("Ada Lovelace", MetaProfile.FromJson(store.Json!).DisplayName);

            Assert.True(menu.CycleCosmetic(CosmeticKind.Uniform));
            Assert.Equal("uniform_post_red", profile.Uniform);
            Assert.True(menu.CycleCosmetic(CosmeticKind.Cap));
            Assert.Equal("cap_red", profile.Cap);
            Assert.Equal(("uniform_post_red", "cap_red"), (MetaProfile.FromJson(store.Json!).Uniform, MetaProfile.FromJson(store.Json!).Cap));
        }

        // --- Pause menu: solo-only pause rule & Leave confirmation -------------------------------

        private sealed class LoopSession
        {
            public readonly LoopbackHub Hub = new LoopbackHub();
            public readonly ServerRuntime Server;
            public readonly List<ClientRuntime> Clients = new List<ClientRuntime>();

            public LoopSession(uint seed = 7)
            {
                Server = new ServerRuntime(Content, new SimSettings { Seed = seed, Raids = false }, Hub);
            }

            public ClientRuntime Join(string name, ulong account = 0)
            {
                var client = new ClientRuntime(Content, Hub.CreateClient(), name, account: account);
                Clients.Add(client);
                return client;
            }

            public void Step(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    foreach (var c in Clients) c.Tick();
                    Server.Tick();
                }
            }
        }

        [Fact]
        public void PauseMenu_PausesOnlyInSolo_AndNeverPausesInMultiplayer()
        {
            var s = new LoopSession();
            var host = s.Join("Ada", account: 101);
            s.Step(10);
            host.PressGo(); // Lobby -> Prep
            s.Step(5);
            host.PressGo(); // Prep -> Delivery
            s.Step(5);
            Assert.Equal(RunPhase.Delivery, host.World!.Global.Phase);

            using var hostMenu = new PauseMenuController(host, isListenHost: true);
            Assert.False(hostMenu.IsOpen);
            Assert.True(hostMenu.CanPauseWorld);

            // Solo: opening the pause menu pauses the server and freezes the tick.
            hostMenu.Open();
            Assert.Equal(PauseMenuView.Root, hostMenu.View);
            Assert.True(hostMenu.ShouldPauseWorld);
            s.Step(5);
            Assert.True(s.Server.World.Paused);
            Assert.True(host.World.Paused);
            uint pausedTick = s.Server.World.Tick;
            s.Step(30);
            Assert.Equal(pausedTick, s.Server.World.Tick);

            // Navigating into Settings and back via Esc keeps solo paused; Esc from Root resumes.
            hostMenu.OpenSettings();
            Assert.Equal(PauseMenuView.Settings, hostMenu.View);
            s.Step(10);
            Assert.Equal(pausedTick, s.Server.World.Tick);

            hostMenu.HandleEscape();
            Assert.Equal(PauseMenuView.Root, hostMenu.View);
            Assert.True(s.Server.World.Paused);

            hostMenu.HandleEscape();
            Assert.Equal(PauseMenuView.Closed, hostMenu.View);
            s.Step(10);
            hostMenu.SyncPause();
            Assert.False(s.Server.World.Paused);
            Assert.False(host.World.Paused);
            Assert.True(s.Server.World.Tick > pausedTick);

            // Rapid open + close before the pause request round-trips never leaves the server stuck paused.
            hostMenu.Open();
            hostMenu.Close();
            for (int i = 0; i < 10; i++) { hostMenu.SyncPause(); s.Step(1); }
            Assert.False(s.Server.World.Paused);
            Assert.False(host.World.Paused);

            // A closed pause menu never cancels a direct client.TogglePause() call (e.g. headless smoke).
            Assert.NotEqual(0u, host.TogglePause());
            for (int i = 0; i < 6; i++) { hostMenu.SyncPause(); s.Step(1); }
            Assert.True(s.Server.World.Paused);
            Assert.NotEqual(0u, host.TogglePause());
            s.Step(5);
            Assert.False(s.Server.World.Paused);

            // Now add a second player in the Lobby: pause menu shows as overlay and world keeps running!
            var mp = new LoopSession();
            var mpHost = mp.Join("Ada", account: 201);
            var mpGuest = mp.Join("Bo", account: 202);
            mp.Step(15);
            mpHost.PressGo(); // Lobby -> Prep
            mp.Step(5);
            mpHost.PressGo();
            mpGuest.PressGo(); // Prep -> Delivery
            mp.Step(5);
            Assert.Equal(RunPhase.Delivery, mpHost.World!.Global.Phase);

            using var mpHostMenu = new PauseMenuController(mpHost, isListenHost: true);
            using var mpGuestMenu = new PauseMenuController(mpGuest, isListenHost: false);
            Assert.False(mpHostMenu.CanPauseWorld);
            Assert.False(mpGuestMenu.CanPauseWorld);

            uint tickBefore = mp.Server.World.Tick;
            mpHostMenu.Open();
            mpGuestMenu.Open();
            Assert.True(mpHostMenu.IsOpen);
            Assert.True(mpGuestMenu.IsOpen);
            Assert.False(mpHostMenu.ShouldPauseWorld);
            Assert.False(mpGuestMenu.ShouldPauseWorld);
            mp.Step(20);
            Assert.False(mp.Server.World.Paused);
            Assert.False(mpHost.World.Paused);
            Assert.False(mpGuest.World!.Paused);
            Assert.Equal(tickBefore + 20, mp.Server.World.Tick);

            // Solo paused -> second player joins in Prep -> server unpauses while menu stays open.
            var joinMid = new LoopSession();
            var jHost = joinMid.Join("Ada", account: 301);
            joinMid.Step(10);
            jHost.PressGo(); // Lobby -> Prep
            joinMid.Step(5);
            using var jMenu = new PauseMenuController(jHost, isListenHost: true);
            jMenu.Open();
            joinMid.Step(5);
            Assert.True(joinMid.Server.World.Paused);

            var lateGuest = joinMid.Join("Bo", account: 302);
            joinMid.Step(15);
            jMenu.SyncPause();
            joinMid.Step(5);
            Assert.True(jMenu.IsOpen);
            Assert.False(jMenu.CanPauseWorld);
            Assert.False(joinMid.Server.World.Paused);
            Assert.Equal(ClientState.Joined, lateGuest.State);
        }

        [Fact]
        public void PauseMenuLeaveConfirm_CancelDoesNothing_ConfirmUsesExisting120sDisconnectGrace()
        {
            var s = new LoopSession();
            var host = s.Join("Ada", account: 401);
            var guest = s.Join("Bo", account: 402);
            s.Step(15);
            host.PressGo(); // Lobby -> Prep
            s.Step(5);
            host.PressGo();
            guest.PressGo(); // Prep -> Delivery
            s.Step(5);

            // Give the guest a letter so we can observe the 120 s disconnect grace and inventory drop.
            var serverGuest = s.Server.World.GetPlayer(guest.World!.LocalId)!;
            var dest = s.Server.World.Map.Destinations[0];
            var letter = new MailItem
            {
                Id = 900100,
                Kind = Content.MailKind("letter").Index,
                Address = dest.Address,
                Value = 8,
                SpawnShift = 1,
                DeadlineShift = 1,
            };
            Assert.True(s.Server.World.Give(serverGuest.Hotbar, ItemStack.OfMail(letter)));
            s.Step(5);

            using var menu = new PauseMenuController(guest, isListenHost: false);
            int leftEvents = 0;
            menu.LeftSession += () => leftEvents++;

            menu.Open();
            menu.RequestLeave();
            Assert.Equal(PauseMenuView.ConfirmLeave, menu.View);
            Assert.Contains("120 s", menu.LeaveConfirmBody, StringComparison.Ordinal);
            Assert.Contains("inventory", menu.LeaveConfirmBody, StringComparison.OrdinalIgnoreCase);

            // Cancel leaves nothing disconnected and returns to Root.
            menu.CancelLeave();
            Assert.Equal(PauseMenuView.Root, menu.View);
            s.Step(5);
            Assert.Equal(ClientState.Joined, guest.State);
            Assert.False(serverGuest.Away);
            Assert.Equal(0, leftEvents);
            Assert.Equal(2, s.Server.World.PresentCount);

            // Confirming outside ConfirmLeave does nothing.
            Assert.False(menu.ConfirmLeave());
            Assert.Equal(ClientState.Joined, guest.State);

            // RequestLeave -> ConfirmLeave disconnects via ClientRuntime.Disconnect -> server 120 s away grace!
            menu.RequestLeave();
            uint leaveTick = s.Server.World.Tick;
            Assert.True(menu.ConfirmLeave());
            Assert.Equal(PauseMenuView.Closed, menu.View);
            Assert.Equal(1, leftEvents);
            Assert.Equal(ClientState.Disconnected, guest.State);

            s.Step(3);
            Assert.True(serverGuest.Away);
            Assert.Equal(1, s.Server.World.PresentCount);
            Assert.Equal(2, s.Server.World.Players.Count); // seat held during 120 s grace
            Assert.InRange(serverGuest.AwayUntilTick, leaveTick + 120u * 30u, leaveTick + 120u * 30u + 5u);
            Assert.Empty(s.Server.World.Bags); // inventory stays on the body until 120 s expire

            // After 120 s without reconnecting, the existing disconnect grace drops the inventory as a death bag.
            s.Step(120 * 30 + 5);
            Assert.Single(s.Server.World.Players);
            Assert.Single(s.Server.World.Bags);

            // Reconnecting with the same account before 120 s resumes the body with inventory intact.
            var s2 = new LoopSession();
            var host2 = s2.Join("Ada", account: 601);
            var guest2 = s2.Join("Bo", account: 602);
            s2.Step(15);
            host2.PressGo();
            s2.Step(5);
            host2.PressGo();
            guest2.PressGo();
            s2.Step(5);
            var serverGuest2 = s2.Server.World.GetPlayer(guest2.World!.LocalId)!;
            Assert.True(s2.Server.World.Give(serverGuest2.Hotbar, ItemStack.OfMail(letter)));
            s2.Step(5);
            using var menu2 = new PauseMenuController(guest2, isListenHost: false);
            menu2.Open();
            menu2.RequestLeave();
            Assert.True(menu2.ConfirmLeave());
            s2.Step(30); // 1 s away, well inside 120 s grace
            Assert.True(serverGuest2.Away);
            var back = s2.Join("Bo", account: 602);
            s2.Step(15);
            Assert.Equal(ClientState.Joined, back.State);
            Assert.False(serverGuest2.Away);
            Assert.Equal(serverGuest2.Id, back.World!.LocalId);
            Assert.NotEmpty(back.World.Hotbar.Entries);
            Assert.Empty(s2.Server.World.Bags);
        }

        [Fact]
        public void PauseMenuLeaveInLobby_RemovesPlayerImmediately()
        {
            var s = new LoopSession();
            var host = s.Join("Ada", account: 501);
            var guest = s.Join("Bo", account: 502);
            s.Step(15);
            Assert.Equal(RunPhase.Lobby, guest.World!.Global.Phase);

            using var menu = new PauseMenuController(guest, isListenHost: false);
            bool left = false;
            menu.LeftSession += () => left = true;
            menu.Open();
            menu.RequestLeave();
            Assert.Equal("Leave Lobby?", menu.LeaveConfirmTitle);
            Assert.True(menu.ConfirmLeave());
            s.Step(5);

            Assert.True(left);
            Assert.Equal(ClientState.Disconnected, guest.State);
            Assert.Single(s.Server.World.Players);
            Assert.Equal(host.World!.LocalId, s.Server.World.Players[0].Id);
        }

        [Fact]
        public void PauseMenuRestart_EnabledOnlyForHostInRun_ConfirmSendsRequest_CancelDoesNot()
        {
            var s = new LoopSession();
            var host = s.Join("Ada", account: 701);
            var guest = s.Join("Bo", account: 702);
            s.Step(15);

            using var hostMenu = new PauseMenuController(host, isListenHost: true);
            using var guestMenu = new PauseMenuController(guest, isListenHost: false);

            // In Lobby: Restart is hidden and disabled for everyone.
            Assert.False(hostMenu.InRun);
            Assert.False(hostMenu.ShowRestartButton);
            Assert.False(hostMenu.CanRestart);
            Assert.Equal("", hostMenu.RestartDisabledHint);
            Assert.False(guestMenu.ShowRestartButton);
            Assert.False(guestMenu.CanRestart);
            Assert.Equal("", guestMenu.RestartDisabledHint);

            hostMenu.Open();
            Assert.False(hostMenu.RequestRestart());
            Assert.Equal(PauseMenuView.Root, hostMenu.View);
            hostMenu.Close();

            // Start run -> Prep -> Delivery.
            host.PressGo();
            s.Step(5);
            host.PressGo();
            guest.PressGo();
            s.Step(5);
            Assert.Equal(RunPhase.Delivery, host.World!.Global.Phase);
            Assert.Equal(RunPhase.Delivery, guest.World!.Global.Phase);

            // Non-host in run: button visible, disabled, with "Only the host can restart" hint; cannot open confirm.
            Assert.True(guestMenu.ShowRestartButton);
            Assert.False(guestMenu.CanRestart);
            Assert.Equal("Only the host can restart", guestMenu.RestartDisabledHint);
            guestMenu.Open();
            Assert.False(guestMenu.RequestRestart());
            Assert.Equal(PauseMenuView.Root, guestMenu.View);
            Assert.False(guestMenu.ConfirmRestart());
            s.Step(5);
            Assert.Equal(RunPhase.Delivery, s.Server.World.Run.Phase);

            // Host in run: button visible and enabled with no disabled hint.
            Assert.True(hostMenu.ShowRestartButton);
            Assert.True(hostMenu.CanRestart);
            Assert.Equal("", hostMenu.RestartDisabledHint);
            int restartEvents = 0;
            hostMenu.RestartRequested += () => restartEvents++;

            // Open -> RequestRestart -> CancelRestart does NOT send anything; run continues.
            hostMenu.Open();
            Assert.True(hostMenu.RequestRestart());
            Assert.Equal(PauseMenuView.ConfirmRestart, hostMenu.View);
            Assert.Contains("lobby", hostMenu.RestartConfirmBody, StringComparison.OrdinalIgnoreCase);
            hostMenu.CancelRestart();
            Assert.Equal(PauseMenuView.Root, hostMenu.View);
            s.Step(5);
            Assert.Equal(0, restartEvents);
            Assert.Equal(RunPhase.Delivery, s.Server.World.Run.Phase);

            // Escape from ConfirmRestart also cancels back to Root without sending.
            Assert.True(hostMenu.RequestRestart());
            Assert.Equal(PauseMenuView.ConfirmRestart, hostMenu.View);
            hostMenu.HandleEscape();
            Assert.Equal(PauseMenuView.Root, hostMenu.View);
            Assert.False(hostMenu.ConfirmRestart());
            s.Step(5);
            Assert.Equal(0, restartEvents);
            Assert.Equal(RunPhase.Delivery, s.Server.World.Run.Phase);

            // RequestRestart -> ConfirmRestart closes menu, sends RestartRun, returns both clients to Lobby.
            Assert.True(hostMenu.RequestRestart());
            Assert.True(hostMenu.ConfirmRestart());
            Assert.Equal(PauseMenuView.Closed, hostMenu.View);
            Assert.Equal(1, restartEvents);

            s.Step(10);
            Assert.Equal(RunPhase.Lobby, s.Server.World.Run.Phase);
            Assert.Equal(RunPhase.Lobby, host.World.Global.Phase);
            Assert.Equal(RunPhase.Lobby, guest.World.Global.Phase);
            Assert.Equal(ClientState.Joined, host.State);
            Assert.Equal(ClientState.Joined, guest.State);
            Assert.False(hostMenu.ShowRestartButton);
            Assert.False(guestMenu.ShowRestartButton);
        }

        [Fact]
        public void PauseMenuRestart_SoloPausedAndHostHandover_WorkCleanly()
        {
            // Solo host paused -> confirm restart unpauses server and returns to Lobby.
            var solo = new LoopSession();
            var sHost = solo.Join("Ada", account: 801);
            solo.Step(10);
            sHost.PressGo();
            solo.Step(5);
            sHost.PressGo();
            solo.Step(5);
            Assert.Equal(RunPhase.Delivery, sHost.World!.Global.Phase);

            using var soloMenu = new PauseMenuController(sHost, isListenHost: true);
            soloMenu.Open();
            solo.Step(5);
            Assert.True(solo.Server.World.Paused);

            Assert.True(soloMenu.RequestRestart());
            Assert.True(soloMenu.ConfirmRestart());
            Assert.Equal(PauseMenuView.Closed, soloMenu.View);
            for (int i = 0; i < 10; i++) { soloMenu.SyncPause(); solo.Step(1); }
            Assert.False(solo.Server.World.Paused);
            Assert.False(sHost.World.Paused);
            Assert.Equal(RunPhase.Lobby, solo.Server.World.Run.Phase);
            Assert.Equal(RunPhase.Lobby, sHost.World.Global.Phase);

            // Rapid open + confirm before SetPaused(true) round-trips never gets stuck paused!
            sHost.StartRun();
            solo.Step(5);
            Assert.Equal(RunPhase.Prep, sHost.World.Global.Phase);
            soloMenu.Open();
            Assert.True(soloMenu.RequestRestart());
            Assert.True(soloMenu.ConfirmRestart());
            for (int i = 0; i < 10; i++) { soloMenu.SyncPause(); solo.Step(1); }
            Assert.False(solo.Server.World.Paused);
            Assert.Equal(RunPhase.Lobby, solo.Server.World.Run.Phase);

            // Host handover: guest starts disabled, becomes host when original host disconnects, then restarts.
            var mp = new LoopSession();
            var h1 = mp.Join("Ada", account: 811);
            var h2 = mp.Join("Bo", account: 812);
            mp.Step(15);
            h1.PressGo();
            mp.Step(5);
            Assert.Equal(RunPhase.Prep, h2.World!.Global.Phase);

            using var gMenu = new PauseMenuController(h2, isListenHost: false);
            gMenu.Open();
            Assert.False(gMenu.CanRestart);
            Assert.Equal("Only the host can restart", gMenu.RestartDisabledHint);

            h1.Disconnect();
            mp.Step(15);
            Assert.True(h2.World.IsHost);
            Assert.True(gMenu.CanRestart);
            Assert.Equal("", gMenu.RestartDisabledHint);
            Assert.True(gMenu.RequestRestart());
            Assert.True(gMenu.ConfirmRestart());
            mp.Step(10);
            Assert.Equal(RunPhase.Lobby, mp.Server.World.Run.Phase);
            Assert.Equal(RunPhase.Lobby, h2.World.Global.Phase);
        }
    }
}
