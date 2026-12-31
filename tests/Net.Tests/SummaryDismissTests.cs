using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Client.Menu;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// End-of-round (Payday) and end-of-run (Results) summary dismiss: host early close, guest
    /// refusal, cursor/panel policy, Esc-vs-PauseMenu routing, Enter/Space confirm keys, and HUD labels.
    /// </summary>
    public class SummaryDismissTests
    {
        private sealed class Harness : NetSession
        {
            private uint _nextMailId = 870000;

            public Harness(uint seed = 5) : base(new SimSettings { Seed = seed, Raids = false }) { }

            public void ReachPayday(ClientRuntime host, bool meetQuota)
            {
                Run(10);
                if (Server.World.Run.Phase == RunPhase.Lobby)
                {
                    Assert.NotEqual(0u, host.PressGo());
                    Run(5);
                }
                if (Server.World.Run.Phase == RunPhase.Prep)
                {
                    foreach (var c in Clients)
                        if (!c.World!.LocalReady) c.PressGo();
                    Run(5);
                }
                Assert.Equal(RunPhase.Delivery, Server.World.Run.Phase);

                if (meetQuota)
                {
                    var p = Truth(host);
                    var dest = Server.World.Map.Destinations[0];
                    var mail = new MailItem
                    {
                        Id = _nextMailId++,
                        Kind = Shared.Content.MailKind("letter").Index,
                        Address = dest.Address,
                        Value = (ushort)Server.World.Run.Quota,
                        SpawnShift = (byte)Server.World.Run.Shift,
                        DeadlineShift = (byte)Server.World.Run.Shift,
                    };
                    Assert.True(Server.World.Give(p.Hotbar, ItemStack.OfMail(mail)));
                    p.Move.X = dest.MailboxX;
                    p.Move.Z = dest.MailboxZ;
                    Run(15);
                    var entry = p.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Mail);
                    Assert.NotEqual(0u, host.Deliver(p.Hotbar.Id, entry.EntryId, dest.Id));
                    Run(5);
                    Assert.True(Server.World.Economy.ShiftEarnings >= Server.World.Run.Quota);
                }

                for (int i = 0; i < 30 * 320 && host.World!.Global.Phase != RunPhase.Payday; i++) Run(1);
                Run(5);
                Assert.Equal(RunPhase.Payday, host.World!.Global.Phase);
                Assert.NotNull(host.World.LastSummary);
            }

            public void ReachResults(ClientRuntime host, bool meetQuota = false)
            {
                ReachPayday(host, meetQuota);
                for (int i = 0; i < 30 * 25 && host.World!.Global.Phase != RunPhase.Results; i++) Run(1);
                Run(5);
                Assert.Equal(RunPhase.Results, host.World!.Global.Phase);
                Assert.NotNull(host.World.Results);
            }
        }

        [Fact]
        public void Results_HostDismissesViaButtonEscEnterSpaceOrGo_AndGuestCannot()
        {
            var h = new Harness(seed: 11);
            var host = h.Join("Ada", account: 101, settle: false);
            var guest = h.Join("Bo", account: 102, settle: false);

            // 1. Button / DismissSummary returns host & guest to Lobby; guest is refused.
            h.ReachResults(host);
            Assert.True(host.World!.CanDismissSummary);
            Assert.False(guest.World!.CanDismissSummary);
            Assert.Equal(0u, guest.DismissSummary());
            Assert.Equal(0u, guest.PressGo());
            Assert.False(SummaryDismissPolicy.TryHandleSummaryConfirmKey(guest, pauseMenuOpen: false, inventoryOrShopOpen: false, mapOpen: false, out uint guestReq));
            Assert.Equal(0u, guestReq);
            h.Run(5);
            Assert.Equal(RunPhase.Results, host.World.Global.Phase);

            Assert.NotEqual(0u, host.DismissSummary());
            h.Run(5);
            Assert.Equal(RunPhase.Lobby, host.World.Global.Phase);
            Assert.Equal(RunPhase.Lobby, guest.World.Global.Phase);

            // 2. Enter / Space confirm key returns to Lobby.
            h.ReachResults(host);
            Assert.True(SummaryDismissPolicy.TryHandleSummaryConfirmKey(host, pauseMenuOpen: false, inventoryOrShopOpen: false, mapOpen: false, out uint confirmReq));
            Assert.NotEqual(0u, confirmReq);
            h.Run(5);
            Assert.Equal(RunPhase.Lobby, host.World.Global.Phase);

            // 3. Esc dismisses Results and does NOT open the pause menu; guest Esc opens pause menu instead.
            h.ReachResults(host);
            using var hostPause = new PauseMenuController(host, isListenHost: true);
            using var guestPause = new PauseMenuController(guest, isListenHost: false);

            var guestEsc = SummaryDismissPolicy.HandleEscape(guest, guestPause, inventoryOrShopOpen: false, mapOpen: false, buildActive: false, out uint guestEscReq);
            Assert.Equal(EscapeAction.OpenPauseMenu, guestEsc);
            Assert.Equal(0u, guestEscReq);
            Assert.True(guestPause.IsOpen);
            h.Run(5);
            Assert.Equal(RunPhase.Results, host.World.Global.Phase);
            guestPause.Close();

            var hostEsc = SummaryDismissPolicy.HandleEscape(host, hostPause, inventoryOrShopOpen: false, mapOpen: false, buildActive: false, out uint hostEscReq);
            Assert.Equal(EscapeAction.DismissSummary, hostEsc);
            Assert.NotEqual(0u, hostEscReq);
            Assert.False(hostPause.IsOpen);
            Assert.False(h.Server.World.Paused);
            h.Run(5);
            Assert.Equal(RunPhase.Lobby, host.World.Global.Phase);

            // 4. Play again (same seed) and New seed still work; Practice has no New seed.
            h.ReachResults(host);
            Assert.NotEqual(0u, host.PlayAgain(newSeed: false));
            h.Run(10);
            Assert.Equal(RunPhase.Prep, host.World.Global.Phase);
            Assert.Equal(11u, host.World.Seed);

            h.ReachResults(host);
            Assert.NotEqual(0u, host.PlayAgain(newSeed: true));
            h.Run(10);
            Assert.Equal(RunPhase.Prep, host.World.Global.Phase);
            Assert.NotEqual(11u, host.World.Seed);

            // Practice mode: Play again works, New seed is refused and omitted from labels.
            h.ReachResults(host);
            Assert.NotEqual(0u, host.DismissSummary());
            h.Run(5);
            Assert.NotEqual(0u, host.TogglePractice());
            h.Run(10);
            Assert.Equal(RunMode.Practice, host.World.Global.Mode);
            h.ReachResults(host);
            Assert.Equal(HudText.ResultsPracticeAgainButton, HudText.SummaryPlayAgainButton(host.World));
            Assert.Equal("", HudText.SummaryNewSeedButton(host.World));
            Assert.Equal(0u, host.PlayAgain(newSeed: true));
            Assert.NotEqual(0u, host.PlayAgain(newSeed: false));
            h.Run(10);
            Assert.Equal(RunPhase.Prep, host.World.Global.Phase);
        }

        [Fact]
        public void Payday_HostDismissEntersRightNextPhase_AndDebouncesDoubleDismiss()
        {
            // Quota met -> next Prep (shift 2).
            var prepH = new Harness();
            var hostB = prepH.Join("Ada", settle: false);
            prepH.ReachPayday(hostB, meetQuota: true);
            Assert.True(SummaryDismissPolicy.TryHandleSummaryConfirmKey(hostB, pauseMenuOpen: false, inventoryOrShopOpen: false, mapOpen: false, out uint reqB));
            Assert.NotEqual(0u, reqB);
            prepH.Run(5);
            Assert.Equal((RunPhase.Prep, (byte)2), (hostB.World!.Global.Phase, hostB.World.Global.Shift));

            // Missed quota -> Results; rapid double-dismiss before Results arrives must NOT skip Results!
            var missedH = new Harness();
            var hostC = missedH.Join("Ada", settle: false);
            missedH.ReachPayday(hostC, meetQuota: false);
            Assert.NotEqual(0u, hostC.DismissSummary());
            Assert.Equal(0u, hostC.DismissSummary());
            Assert.Equal(0u, hostC.PressGo());
            missedH.Run(5);
            Assert.Equal((RunPhase.Results, RunOutcome.QuotaMissed), (hostC.World!.Global.Phase, hostC.World.Global.Outcome));

            // Arcade shift 5 (quota met) -> endless: the next Prep (shift 6), never Victory.
            var lastH = new Harness();
            var hostD = lastH.Join("Ada", startShift: 5, settle: false);
            lastH.ReachPayday(hostD, meetQuota: true);
            Assert.NotEqual(0u, hostD.DismissSummary());
            lastH.Run(5);
            Assert.Equal((RunPhase.Prep, (byte)6, RunOutcome.None), (hostD.World!.Global.Phase, hostD.World.Global.Shift, hostD.World.Global.Outcome));
        }

        [Fact]
        public void Payday_GuestCannotSkip_AndShopOpenBlocksSummaryDismiss()
        {
            var h = new Harness();
            var host = h.Join("Ada", account: 201, settle: false);
            var guest = h.Join("Bo", account: 202, settle: false);
            h.ReachPayday(host, meetQuota: true);

            // Guest cannot skip Payday.
            Assert.False(guest.World!.CanDismissSummary);
            Assert.Equal(0u, guest.DismissSummary());
            Assert.Equal(0u, guest.PressGo());
            Assert.False(SummaryDismissPolicy.TryHandleSummaryConfirmKey(guest, pauseMenuOpen: false, inventoryOrShopOpen: false, mapOpen: false, out _));
            h.Run(5);
            Assert.Equal(RunPhase.Payday, host.World!.Global.Phase);

            // Host opens Payday shop -> summary is hidden behind the shop; Esc closes shop, Enter/Space do NOT end Payday.
            Assert.True(host.OpenShop());
            Assert.True(host.World.ShopOpen);
            Assert.False(host.World.CanDismissSummary);
            Assert.Equal(0u, host.DismissSummary());
            Assert.False(SummaryDismissPolicy.TryHandleSummaryConfirmKey(host, pauseMenuOpen: false, inventoryOrShopOpen: true, mapOpen: false, out _));

            using var hostPause = new PauseMenuController(host, isListenHost: true);
            var escOnShop = SummaryDismissPolicy.HandleEscape(host, hostPause, inventoryOrShopOpen: true, mapOpen: false, buildActive: false, out uint shopEscReq);
            Assert.Equal(EscapeAction.CloseOverlay, escOnShop);
            Assert.Equal(0u, shopEscReq);
            Assert.False(hostPause.IsOpen);
            Assert.Equal(RunPhase.Payday, host.World.Global.Phase);

            // Closing the shop brings the summary back; now Esc dismisses Payday!
            host.CloseShop();
            Assert.True(host.World.CanDismissSummary);
            var escOnSummary = SummaryDismissPolicy.HandleEscape(host, hostPause, inventoryOrShopOpen: false, mapOpen: false, buildActive: false, out uint summaryEscReq);
            Assert.Equal(EscapeAction.DismissSummary, escOnSummary);
            Assert.NotEqual(0u, summaryEscReq);
            Assert.False(hostPause.IsOpen);
            h.Run(5);
            Assert.Equal((RunPhase.Prep, (byte)2), (host.World.Global.Phase, host.World.Global.Shift));
        }

        [Fact]
        public void SoloHost_EscOnSummaryDoesNotOpenPauseMenu_ReturnsToPauseAfterDismiss_AndCursorIsFree()
        {
            var h = new Harness();
            var host = h.Join("Ada", settle: false);
            using var pause = new PauseMenuController(host, isListenHost: true);
            var mouse = new MouseCapture();

            // Delivery: normal gameplay captures mouse.
            h.Run(10);
            host.PressGo(); // Lobby -> Prep
            h.Run(5);
            host.PressGo(); // Prep -> Delivery
            h.Run(5);
            mouse.SetPanelOpen(SummaryDismissPolicy.ShouldPanelHoldMouse(host.World, inventoryOrShopOpen: false, pauseMenuOpen: pause.IsOpen));
            Assert.True(mouse.Wanted);

            // Reach Payday (quota missed -> Results): cursor is visible/clickable (Wanted == false, PanelOpen == true).
            for (int i = 0; i < 30 * 250 && host.World!.Global.Phase != RunPhase.Payday; i++) h.Run(1);
            h.Run(5);
            Assert.Equal(RunPhase.Payday, host.World!.Global.Phase);

            mouse.SetPanelOpen(SummaryDismissPolicy.ShouldPanelHoldMouse(host.World, inventoryOrShopOpen: false, pauseMenuOpen: pause.IsOpen));
            Assert.True(mouse.PanelOpen);
            Assert.False(mouse.Wanted);

            // Esc on Payday closes Payday without opening PauseMenu or pausing the solo server!
            var paydayEsc = SummaryDismissPolicy.HandleEscape(host, pause, inventoryOrShopOpen: false, mapOpen: false, buildActive: false, out uint paydayReq);
            Assert.Equal(EscapeAction.DismissSummary, paydayEsc);
            Assert.NotEqual(0u, paydayReq);
            Assert.False(pause.IsOpen);
            pause.SyncPause();
            h.Run(5);
            Assert.False(h.Server.World.Paused);
            Assert.False(host.World.Paused);
            Assert.Equal(RunPhase.Results, host.World.Global.Phase);

            // On Results: cursor stays free/clickable (PanelOpen == true, Wanted == false).
            mouse.SetPanelOpen(SummaryDismissPolicy.ShouldPanelHoldMouse(host.World, inventoryOrShopOpen: false, pauseMenuOpen: pause.IsOpen));
            Assert.True(mouse.PanelOpen);
            Assert.False(mouse.Wanted);

            // Because Esc on Payday did not pause the server, Go still works on Results (not blocked by world.Paused).
            Assert.NotEqual(0u, host.PressGo());
            h.Run(5);
            Assert.Equal(RunPhase.Lobby, host.World.Global.Phase);

            // Back in Lobby: cursor is recaptured and Esc opens the Pause Menu (pausing solo) again!
            mouse.SetPanelOpen(SummaryDismissPolicy.ShouldPanelHoldMouse(host.World, inventoryOrShopOpen: false, pauseMenuOpen: pause.IsOpen));
            Assert.False(mouse.PanelOpen);
            Assert.True(mouse.Wanted);

            var lobbyEsc = SummaryDismissPolicy.HandleEscape(host, pause, inventoryOrShopOpen: false, mapOpen: false, buildActive: false, out uint lobbyReq);
            Assert.Equal(EscapeAction.OpenPauseMenu, lobbyEsc);
            Assert.Equal(0u, lobbyReq);
            Assert.True(pause.IsOpen);
            h.Run(5);
            Assert.True(h.Server.World.Paused);

            // When PauseMenu is already open, Esc closes PauseMenu first even if a summary is behind it.
            var closePauseEsc = SummaryDismissPolicy.HandleEscape(host, pause, inventoryOrShopOpen: false, mapOpen: false, buildActive: false, out _);
            Assert.Equal(EscapeAction.PauseMenuBack, closePauseEsc);
            Assert.False(pause.IsOpen);
            h.Run(5);
            Assert.False(h.Server.World.Paused);
        }

        [Fact]
        public void CursorPolicy_GuestMouseStaysCapturedOnSummaries_HostMouseStaysFreeAfterPaydayShopCloses()
        {
            var h = new Harness();
            var host = h.Join("Ada", account: 301, settle: false);
            var guest = h.Join("Bo", account: 302, settle: false);
            h.ReachPayday(host, meetQuota: true);

            var hostMouse = new MouseCapture();
            var guestMouse = new MouseCapture();

            hostMouse.SetPanelOpen(SummaryDismissPolicy.ShouldPanelHoldMouse(host.World, inventoryOrShopOpen: false, pauseMenuOpen: false));
            guestMouse.SetPanelOpen(SummaryDismissPolicy.ShouldPanelHoldMouse(guest.World, inventoryOrShopOpen: false, pauseMenuOpen: false));
            Assert.False(hostMouse.Wanted);
            Assert.True(guestMouse.Wanted);

            // Host opens and closes Payday shop: summary returns, so host mouse stays free for the summary's close button.
            Assert.True(host.OpenShop());
            hostMouse.SetPanelOpen(SummaryDismissPolicy.ShouldPanelHoldMouse(host.World, inventoryOrShopOpen: true, pauseMenuOpen: false));
            Assert.False(hostMouse.Wanted);
            host.CloseShop();
            hostMouse.SetPanelOpen(SummaryDismissPolicy.ShouldPanelHoldMouse(host.World, inventoryOrShopOpen: false, pauseMenuOpen: false));
            Assert.False(hostMouse.Wanted);

            // Once Payday is dismissed into Prep, host mouse is recaptured immediately.
            Assert.NotEqual(0u, host.DismissSummary());
            h.Run(5);
            Assert.Equal(RunPhase.Prep, host.World!.Global.Phase);
            hostMouse.SetPanelOpen(SummaryDismissPolicy.ShouldPanelHoldMouse(host.World, inventoryOrShopOpen: false, pauseMenuOpen: false));
            Assert.True(hostMouse.Wanted);
        }

        [Fact]
        public void HudText_NamesCloseControlOnPaydayAndResultsCards_ForHostOnly()
        {
            var h = new Harness();
            var host = h.Join("Ada", account: 401, settle: false);
            var guest = h.Join("Bo", account: 402, settle: false);

            // Payday (quota met, shift 1 -> shop also serves)
            h.ReachPayday(host, meetQuota: true);
            string hostPaydayHint = HudText.PhaseHint(host.World!);
            string guestPaydayHint = HudText.PhaseHint(guest.World!);
            Assert.Contains(HudText.SummaryCloseKeys, hostPaydayHint);
            Assert.Contains("continue", hostPaydayHint);
            Assert.EndsWith($"   ·   {HudText.ShopKey} shop", hostPaydayHint);
            Assert.DoesNotContain(HudText.SummaryCloseKeys, guestPaydayHint);
            Assert.EndsWith($"   ·   {HudText.ShopKey} shop", guestPaydayHint);
            Assert.Equal(HudText.PaydayContinueButton, HudText.SummaryCloseButton(host.World!));
            Assert.Equal("", HudText.SummaryCloseButton(guest.World!));
            Assert.Contains(HudText.SummaryCloseKeys, HudText.SummaryFooter(host.World!));
            Assert.Contains("Waiting for Ada", HudText.SummaryFooter(guest.World!));

            // Advance into shift 2 and miss quota -> Results
            Assert.NotEqual(0u, host.DismissSummary());
            h.Run(5);
            h.ReachResults(host, meetQuota: false);
            string hostResultsHint = HudText.PhaseHint(host.World!);
            string guestResultsHint = HudText.PhaseHint(guest.World!);
            Assert.Equal($"[R] play again (same seed)   ·   [N] new seed   ·   {HudText.SummaryCloseKeys} back to the lobby", hostResultsHint);
            Assert.Equal("Waiting for Ada to return to the lobby", guestResultsHint);
            Assert.Equal(HudText.ResultsBackToLobbyButton, HudText.SummaryCloseButton(host.World!));
            Assert.Equal(HudText.ResultsPlayAgainButton, HudText.SummaryPlayAgainButton(host.World!));
            Assert.Equal(HudText.ResultsNewSeedButton, HudText.SummaryNewSeedButton(host.World!));
            Assert.Equal("", HudText.SummaryCloseButton(guest.World!));
            Assert.Equal("", HudText.SummaryPlayAgainButton(guest.World!));
            Assert.Equal("", HudText.SummaryNewSeedButton(guest.World!));
            Assert.Contains(HudText.SummaryCloseKeys, HudText.SummaryFooter(host.World!));
            Assert.Equal("Waiting for Ada to return to the lobby", HudText.SummaryFooter(guest.World!));
        }
    }
}
