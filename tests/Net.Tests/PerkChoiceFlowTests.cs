using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// End-to-end networked and codec tests for Perk choice mode (ML-50 part 1):
    /// m5.12 wire round-trips, Lobby toggle sync, rarity-only ground drops (including WelcomeMsg
    /// for late joiners), single-picker chooser opening, cancel/reopen, confirm + toast,
    /// nothing-eligible refusal, two-player race, death/disconnect/despawn auto-close, and
    /// <see cref="SummaryDismissPolicy"/> Esc/mouse routing.
    /// </summary>
    public class PerkChoiceFlowTests
    {
        private static void Pump(int ticks, ServerRuntime server, params ClientRuntime[] clients)
        {
            for (int i = 0; i < ticks; i++)
            {
                foreach (var c in clients) c.Tick();
                server.Tick();
            }
        }

        private static NetReader Body(NetWriter w, MsgType expected)
        {
            var r = new NetReader(w.ToArray());
            Assert.Equal(expected, (MsgType)r.U8());
            return r;
        }

        [Fact]
        public void CodecRoundTrip_LobbyFlag_Requests_PerkDroppedRarity_PerkChoiceOffer_AndWelcome()
        {
            Assert.Equal("m5.15", Protocol.Version);

            // 1. GlobalState.PerkChoice rides bit 64 at wire offset 33 across all modes and flags.
            foreach (RunMode mode in Enum.GetValues<RunMode>())
            {
                foreach (bool perkChoice in new[] { false, true })
                {
                    foreach (bool suddenDeath in new[] { false, true })
                    {
                        var g = new GlobalState
                        {
                            Shift = 2,
                            Phase = RunPhase.Lobby,
                            Host = new EntityId(EntityClass.Player, 1),
                            Mode = mode,
                            SuddenDeath = suddenDeath,
                            PerkChoice = perkChoice,
                        };
                        var w = new NetWriter();
                        GlobalCodec.Write(w, g);
                        byte[] bytes = w.ToArray();
                        Assert.Equal(47, bytes.Length);
                        Assert.Equal(perkChoice, (bytes[33] & 64) != 0);
                        Assert.Equal(g, GlobalCodec.Read(new NetReader(bytes)));
                    }
                }
            }

            // 2. SimRequest.SetPerkChoice and SimRequest.ChoosePerk round-trip cleanly.
            foreach (bool enabled in new[] { false, true })
            {
                var req = SimRequest.SetPerkChoice(101, enabled);
                var w = new NetWriter();
                RequestMsg.Write(w, req);
                var back = RequestMsg.Read(Body(w, MsgType.Request));
                Assert.Equal((101u, RequestKind.SetPerkChoice, (ushort)(enabled ? 1 : 0)), (back.RequestId, back.Kind, back.Count));
            }
            {
                var choose = SimRequest.ChoosePerk(102, 777u, 14);
                var w = new NetWriter();
                RequestMsg.Write(w, choose);
                var back = RequestMsg.Read(Body(w, MsgType.Request));
                Assert.Equal((102u, RequestKind.ChoosePerk, 777u, (ushort)14), (back.RequestId, back.Kind, back.EntryId, back.Count));
            }

            // 3. PerkDroppedEvent preserves Rarity and NoPerk choice sentinel.
            foreach (PerkRarity rarity in Enum.GetValues<PerkRarity>())
            {
                var choiceEv = new PerkDroppedEvent
                {
                    DropId = 500u + (uint)rarity,
                    Perk = PerkDroppedEvent.NoPerk,
                    Rarity = rarity,
                    X = 24.5f,
                    Z = 28.25f,
                    EnemyKind = 3,
                    Mega = true,
                    DespawnTick = 12345,
                };
                var w = new NetWriter();
                EventsMsg.Write(w, new List<SimEvent> { choiceEv });
                var back = Assert.IsType<PerkDroppedEvent>(EventsMsg.Read(Body(w, MsgType.Events)).Single());
                Assert.True(back.IsChoice);
                Assert.Equal(PerkDroppedEvent.NoPerk, back.Perk);
                Assert.Equal(rarity, back.Rarity);
                Assert.Equal((choiceEv.DropId, choiceEv.X, choiceEv.Z, choiceEv.EnemyKind, choiceEv.Mega, choiceEv.DespawnTick),
                    (back.DropId, back.X, back.Z, back.EnemyKind, back.Mega, back.DespawnTick));
            }

            // 4. PerkChoiceOfferEvent round-trips empty, single, and multi-perk lists.
            foreach (byte[] list in new[] { Array.Empty<byte>(), new byte[] { 8 }, new byte[] { 0, 1, 2, 17, 22 } })
            {
                var offer = new PerkChoiceOfferEvent { DropId = 888u, Rarity = PerkRarity.Uncommon };
                offer.Perks.AddRange(list);
                var w = new NetWriter();
                EventsMsg.Write(w, new List<SimEvent> { offer });
                var back = Assert.IsType<PerkChoiceOfferEvent>(EventsMsg.Read(Body(w, MsgType.Events)).Single());
                Assert.Equal((888u, PerkRarity.Uncommon), (back.DropId, back.Rarity));
                Assert.Equal(list, back.Perks);
            }
        }

        [Fact]
        public void LobbyToggle_SyncsPlateAndKeysToHostAndGuest_AndPersistsIntoRun()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 17, Raids = false }, hub);
            var host = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            var guest = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bob");
            Pump(12, server, host, guest);

            // OFF by default on both clients.
            Assert.False(host.World!.Global.PerkChoice);
            Assert.False(guest.World!.Global.PerkChoice);
            Assert.DoesNotContain("Perk choice", HudText.WorldTracker(host.World));
            Assert.Contains("[L] turn perk choice on", HudText.ModeKeys(host.World));
            Assert.DoesNotContain("[L] turn perk choice off", HudText.ModeKeys(host.World));

            // Guest cannot toggle.
            Assert.Equal(0u, guest.TogglePerkChoice());
            OpResult? guestRes = null;
            guest.RequestCompleted += (req, res) => { if (req.Kind == RequestKind.SetPerkChoice) guestRes = res; };
            guest.Send(SimRequest.SetPerkChoice(0, true));
            Pump(6, server, host, guest);
            Assert.Equal(OpResult.NotHost, guestRes);
            Assert.False(server.World.Run.PerkChoice);

            // Host toggles ON -> replicated to both clients immediately (plate + keys updated).
            Assert.NotEqual(0u, host.TogglePerkChoice());
            Pump(6, server, host, guest);
            foreach (var w in new[] { host.World, guest.World })
            {
                Assert.True(w.Global.PerkChoice);
                Assert.EndsWith(" · Perk choice", HudText.WorldTracker(w));
                Assert.Equal("Perk choice", HudText.ModeLine(w));
            }
            Assert.Contains("[L] turn perk choice off", HudText.ModeKeys(host.World));
            Assert.DoesNotContain("[L] turn perk choice on", HudText.ModeKeys(host.World));

            // Starting run keeps PerkChoice ON through Prep and Delivery.
            Assert.NotEqual(0u, host.StartRun());
            Pump(6, server, host, guest);
            Assert.Equal(RunPhase.Prep, host.World.Global.Phase);
            Assert.True(host.World.Global.PerkChoice);
            Assert.True(guest.World.Global.PerkChoice);
            Assert.Equal(0u, host.TogglePerkChoice()); // Cannot toggle outside Lobby
            host.SetReady(true);
            guest.SetReady(true);
            Pump(6, server, host, guest);
            Assert.Equal(RunPhase.Delivery, host.World.Global.Phase);
            Assert.True(server.World.Run.PerkChoice);
            Assert.True(host.World.Global.PerkChoice);
            Assert.True(guest.World.Global.PerkChoice);
            Assert.Equal(0, host.BadPackets + guest.BadPackets + host.ContainerDesyncs + guest.ContainerDesyncs);
        }

        [Fact]
        public void LobbyWorldPlate_HidesPerkChoiceSuffixInFfa_ShowsInOtherModes()
        {
            var hub = new LoopbackHub();
            var day = new DateTime(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 19, Raids = false, UtcNow = () => day }, hub);
            var host = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            var guest = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bob");
            Pump(12, server, host, guest);

            Assert.NotEqual(0u, host.TogglePerkChoice());
            Pump(6, server, host, guest);

            // Normal mode shows the suffix.
            Assert.EndsWith(" · Perk choice", HudText.WorldTracker(host.World!));
            Assert.EndsWith(" · Perk choice", HudText.WorldTracker(guest.World!));
            Assert.Contains("[L] turn perk choice off", HudText.ModeKeys(host.World!));

            // Practice mode shows the suffix.
            Assert.NotEqual(0u, host.TogglePractice());
            Pump(15, server, host, guest);
            Assert.Equal("Practice · 2 shifts, no raid, no XP · Perk choice", HudText.WorldTracker(host.World!));
            Assert.Equal("Practice · 2 shifts, no raid, no XP · Perk choice", HudText.WorldTracker(guest.World!));
            Assert.Equal("[P] leave practice · [O] daily · [I] FFA · [L] turn perk choice off", HudText.ModeKeys(host.World!));

            // Daily mode shows the suffix.
            Assert.NotEqual(0u, host.ToggleDaily());
            Pump(15, server, host, guest);
            Assert.Equal("Daily 2026-11-27 · Perk choice", HudText.WorldTracker(host.World!));
            Assert.Equal("Daily 2026-11-27 · Perk choice", HudText.WorldTracker(guest.World!));
            Assert.Equal("[P] practice · [O] leave daily · [I] FFA · [L] turn perk choice off", HudText.ModeKeys(host.World!));

            // FFA hides the plate suffix even when Perk choice is ON, while ModeKeys still reflects the toggle.
            Assert.NotEqual(0u, host.ToggleFfa());
            Pump(15, server, host, guest);
            foreach (var w in new[] { host.World!, guest.World! })
            {
                Assert.Equal(RunMode.Ffa, w.Global.Mode);
                Assert.True(w.Global.PerkChoice);
                Assert.Equal("Free-for-All · mail cannon", HudText.WorldTracker(w));
                Assert.DoesNotContain("Perk choice", HudText.WorldTracker(w));
                Assert.Equal("Free-for-All · mail cannon", HudText.ModeLine(w));
            }
            Assert.Equal("[P] practice · [O] daily · [I] leave FFA · [L] turn perk choice off", HudText.ModeKeys(host.World!));

            // Leaving FFA restores Normal mode with the suffix intact.
            Assert.NotEqual(0u, host.ToggleFfa());
            Pump(15, server, host, guest);
            Assert.Equal(RunMode.Normal, host.World!.Global.Mode);
            Assert.True(host.World!.Global.PerkChoice);
            Assert.EndsWith(" · Perk choice", HudText.WorldTracker(host.World!));
        }

        [Fact]
        public void EndToEnd_RarityOnlyDrop_ChooserForPickerOnly_CancelAndConfirm_AndLateJoinWelcome()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings
            {
                Seed = 29,
                Raids = false,
                QuickStart = true,
                PerkChoice = true,
                ForcedPerks = new[] { "postal_sprint" },
            }, hub);
            var ada = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            var bob = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bob");
            var adaToast = new PerkToast();
            var bobToast = new PerkToast();
            var adaFeed = new EventFeed();
            var bobFeed = new EventFeed();
            ada.EventReceived += ev => { adaToast.OnEvent(ada.World!, ev); adaFeed.OnEvent(ada.World!, ev); };
            bob.EventReceived += ev => { bobToast.OnEvent(bob.World!, ev); bobFeed.OnEvent(bob.World!, ev); };
            Pump(10, server, ada, bob);

            var sAda = server.World.GetPlayer(ada.World!.LocalId)!;
            var sBob = server.World.GetPlayer(bob.World!.LocalId)!;
            sAda.Move.X = 10f; sAda.Move.Z = 28f;
            sBob.Move.X = 10f; sBob.Move.Z = 28f;
            Pump(4, server, ada, bob);

            // Kill guaranteed-drop Horned Giant -> Rare choice drop on ground.
            var giant = server.World.SpawnEnemy(Shared.Content.Enemy("giant"), 26f, 28f)!;
            giant.GuaranteedPerkDrop = true;
            server.World.DamageEnemy(giant, 99999f, sAda);
            Pump(18, server, ada, bob);

            // Both clients see rarity-only drop (Perk == null, label == "RARE PERK", no concrete perk name).
            var adaDrop = Assert.Single(ada.World.PerkDrops.Values);
            var bobDrop = Assert.Single(bob.World!.PerkDrops.Values);
            Assert.True(adaDrop.IsChoice && bobDrop.IsChoice);
            Assert.Null(adaDrop.Perk);
            Assert.Null(bobDrop.Perk);
            Assert.Equal(PerkRarity.Rare, adaDrop.Rarity);
            Assert.Equal("RARE PERK", HudText.PerkDropLabel(adaDrop));
            Assert.Equal("RARE PERK", HudText.PerkDropLabel(bobDrop));

            // Late joiner receives active choice drop in WelcomeMsg with Perk == null and Rarity == Rare.
            var cara = new ClientRuntime(Shared.Content, hub.CreateClient(), "Cara");
            Pump(10, server, ada, bob, cara);
            var caraDrop = Assert.Single(cara.World!.PerkDrops.Values);
            Assert.True(caraDrop.IsChoice);
            Assert.Null(caraDrop.Perk);
            Assert.Equal(PerkRarity.Rare, caraDrop.Rarity);

            // Ada walks onto the drop -> ONLY Ada's chooser opens; Bob and Cara stay unaffected.
            sAda.Move.X = 26f; sAda.Move.Z = 28f;
            Pump(4, server, ada, bob, cara);
            Assert.True(ada.World.PerkChoiceOpen);
            Assert.False(bob.World.PerkChoiceOpen);
            Assert.False(cara.World.PerkChoiceOpen);
            var choice = ada.World.ActivePerkChoice!;
            Assert.Equal(adaDrop.Id, choice.DropId);
            Assert.Equal(PerkRarity.Rare, choice.Rarity);
            Assert.All(choice.Options, p => Assert.Equal(PerkRarity.Rare, p.Rarity));
            Assert.Contains(choice.Options, p => p.Id == "postal_sprint");

            // Cancel leaves drop on ground for everyone.
            Assert.True(ada.CancelPerkChoice());
            Assert.False(ada.World.PerkChoiceOpen);
            Pump(6, server, ada, bob, cara);
            Assert.Single(server.World.PerkDrops);
            Assert.Single(ada.World.PerkDrops);
            Assert.Single(bob.World.PerkDrops);

            // Ada steps out and back onto the drop -> chooser re-opens; select postal_sprint and confirm.
            sAda.Move.X = 10f; sAda.Move.Z = 28f;
            Pump(3, server, ada, bob, cara);
            sAda.Move.X = 26f; sAda.Move.Z = 28f;
            Pump(4, server, ada, bob, cara);
            Assert.True(ada.World.PerkChoiceOpen);
            int idx = ada.World.ActivePerkChoice!.Options.FindIndex(p => p.Id == "postal_sprint");
            Assert.True(idx >= 0);
            ada.World.ActivePerkChoice.SelectIndex(idx);
            Assert.NotEqual(0u, ada.ConfirmSelectedPerkChoice());
            Pump(6, server, ada, bob, cara);

            // Drop consumed on all clients; Ada has perk; normal pickup toast & feed shown on both clients.
            Assert.False(ada.World.PerkChoiceOpen);
            Assert.Empty(server.World.PerkDrops);
            Assert.Empty(ada.World.PerkDrops);
            Assert.Empty(bob.World.PerkDrops);
            Assert.Contains(Shared.Content.Perk("postal_sprint"), ada.World.LocalPerks);
            Assert.True(adaToast.Visible && !adaToast.Refused);
            Assert.True(bobToast.Visible && !bobToast.Refused);
            Assert.Equal("Ada picked up Rare: Postal Sprint", adaToast.Headline);
            Assert.Equal("Ada picked up Rare: Postal Sprint", bobToast.Headline);
            Assert.Contains(adaFeed.Entries, e => e.Good && e.Text == "You picked up Rare: Postal Sprint");
            Assert.Contains(bobFeed.Entries, e => e.Good && e.Text == "Ada picked up Rare: Postal Sprint");
            Assert.Equal(0, ada.BadPackets + bob.BadPackets + cara.BadPackets + ada.ContainerDesyncs + bob.ContainerDesyncs);
        }

        [Fact]
        public void EndToEnd_NothingEligible_ShowsRefusalToast_NoChooser_AndDropStaysForTeammate()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 37, Raids = false, QuickStart = true, PerkChoice = true }, hub);
            var ada = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            var bob = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bob");
            var adaToast = new PerkToast();
            var adaFeed = new EventFeed();
            ada.EventReceived += ev => { adaToast.OnEvent(ada.World!, ev); adaFeed.OnEvent(ada.World!, ev); };
            Pump(10, server, ada, bob);

            var sAda = server.World.GetPlayer(ada.World!.LocalId)!;
            var sBob = server.World.GetPlayer(bob.World!.LocalId)!;
            foreach (string id in new[] { "long_legs", "big_pockets", "quick_hands", "strong_back", "bunny_hop" })
                server.World.GrantPerk(sAda, Shared.Content.Perk(id));
            server.World.GrantPerk(sAda, Shared.Content.Perk("priority_post"));
            foreach (string id in new[] { "second_district", "militia_drill" })
                for (int i = 0; i < 100; i++) server.World.GrantPerk(sAda, Shared.Content.Perk(id));

            sAda.Move.X = 10f; sAda.Move.Z = 28f;
            sBob.Move.X = 10f; sBob.Move.Z = 28f;
            var drop = server.World.SpawnPerkChoiceDrop(PerkRarity.Rare, 26f, 28f);
            Pump(20, server, ada, bob);

            // Capped Ada walks onto Rare drop with all rank-1 Rare team perks already taken -> refusal toast, no chooser, drop stays.
            sAda.Move.X = 26f; sAda.Move.Z = 28f;
            Pump(4, server, ada, bob);
            Assert.False(ada.World.PerkChoiceOpen);
            Assert.Single(ada.World.PerkDrops);
            Assert.True(adaToast.Visible && adaToast.Refused);
            Assert.Contains("Personal perk cap (5/5)", adaToast.Headline);
            Assert.Contains(adaFeed.Entries, e => e.Bad && e.Text.Contains("Personal perk cap (5/5)"));

            // Uncapped Bob walks onto it -> Bob's chooser opens with postal_sprint & piercing_postage and Bob claims postal_sprint.
            sBob.Move.X = 26f; sBob.Move.Z = 28f;
            Pump(4, server, ada, bob);
            Assert.True(bob.World!.PerkChoiceOpen);
            Assert.Equal(new[] { "postal_sprint", "piercing_postage" }, bob.World.ActivePerkChoice!.Options.Select(p => p.Id));
            Assert.NotEqual(0u, bob.ConfirmSelectedPerkChoice());
            Pump(6, server, ada, bob);
            Assert.Empty(server.World.PerkDrops);
            Assert.False(bob.World.PerkChoiceOpen);
            Assert.Contains(Shared.Content.Perk("postal_sprint"), bob.World.LocalPerks);
            Assert.Equal(drop.Id, drop.Id);
        }

        [Fact]
        public void EndToEnd_TwoPlayerRace_SameTickAndCrossTick_ClosesLoserChooser()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 43, Raids = false, QuickStart = true, PerkChoice = true }, hub);
            var ada = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            var bob = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bob");
            var bobToast = new PerkToast();
            OpResult? adaResult = null, bobResult = null;
            ada.RequestCompleted += (r, res) => { if (r.Kind == RequestKind.ChoosePerk) adaResult = res; };
            bob.RequestCompleted += (r, res) => { if (r.Kind == RequestKind.ChoosePerk) bobResult = res; };
            bob.EventReceived += ev => bobToast.OnEvent(bob.World!, ev);
            Pump(10, server, ada, bob);

            var sAda = server.World.GetPlayer(ada.World!.LocalId)!;
            var sBob = server.World.GetPlayer(bob.World!.LocalId)!;

            // --- Case A: same-tick race (both send ChoosePerk before server ticks) ---
            sAda.Move.X = 26f; sAda.Move.Z = 28f;
            sBob.Move.X = 26f; sBob.Move.Z = 28f;
            server.World.SpawnPerkChoiceDrop(PerkRarity.Rare, 26f, 28f);
            Pump(20, server, ada, bob);
            Assert.True(ada.World.PerkChoiceOpen);
            Assert.True(bob.World!.PerkChoiceOpen);

            Assert.NotEqual(0u, ada.ConfirmPerkChoice(Shared.Content.Perk("postal_sprint")));
            Assert.NotEqual(0u, bob.ConfirmPerkChoice(Shared.Content.Perk("priority_post")));
            Pump(6, server, ada, bob);

            Assert.Equal(OpResult.Ok, adaResult);
            Assert.Equal(OpResult.UnknownEntry, bobResult);
            Assert.False(ada.World.PerkChoiceOpen);
            Assert.False(bob.World.PerkChoiceOpen);
            Assert.Contains(Shared.Content.Perk("postal_sprint"), ada.World.LocalPerks);
            Assert.DoesNotContain(Shared.Content.Perk("priority_post"), bob.World.TeamPerks);
            Assert.True(bobToast.Visible && bobToast.Refused);
            Assert.Equal("Perk drop is already gone", bobToast.Headline);

            // --- Case B: cross-tick race (Ada confirms while Bob is still browsing -> Bob's chooser auto-closes) ---
            server.World.SpawnPerkChoiceDrop(PerkRarity.Rare, 26f, 28f);
            Pump(20, server, ada, bob);
            Assert.True(ada.World.PerkChoiceOpen);
            Assert.True(bob.World.PerkChoiceOpen);

            Assert.NotEqual(0u, ada.ConfirmPerkChoice(Shared.Content.Perk("second_district")));
            Pump(6, server, ada, bob);
            Assert.False(ada.World.PerkChoiceOpen);
            Assert.False(bob.World.PerkChoiceOpen);
            Assert.Contains(Shared.Content.Perk("second_district"), bob.World.TeamPerks);
            Assert.Equal(0, ada.BadPackets + bob.BadPackets);
        }

        [Fact]
        public void EndToEnd_DeathDisconnectDespawn_AndEscapePolicy_CloseChooserCleanly()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 47, Raids = false, QuickStart = true, PerkChoice = true }, hub);
            var ada = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada", playtest: PlaytestFlags.NoTimer);
            var bob = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bob", playtest: PlaytestFlags.NoTimer);
            Pump(10, server, ada, bob);

            var sAda = server.World.GetPlayer(ada.World!.LocalId)!;
            var sBob = server.World.GetPlayer(bob.World!.LocalId)!;
            sAda.Move.X = 26f; sAda.Move.Z = 28f;
            sBob.Move.X = 26f; sBob.Move.Z = 28f;
            var drop = server.World.SpawnPerkChoiceDrop(PerkRarity.Common, 26f, 28f);
            Pump(20, server, ada, bob);
            Assert.True(ada.World.PerkChoiceOpen);
            Assert.True(bob.World!.PerkChoiceOpen);

            // 1. SummaryDismissPolicy: while chooser is open, mouse is held, summary confirm is suppressed, and Esc closes chooser (not Pause Menu).
            Assert.True(SummaryDismissPolicy.ShouldPanelHoldMouse(ada.World, inventoryOrShopOpen: false, pauseMenuOpen: false, perkChooserOpen: true));
            Assert.False(SummaryDismissPolicy.TryHandleSummaryConfirmKey(ada, pauseMenuOpen: false, inventoryOrShopOpen: false, mapOpen: false, out _, perkChooserOpen: true));
            Assert.Equal(EscapeAction.ClosePerkChooser, SummaryDismissPolicy.HandleEscape(ada, pauseMenu: null, inventoryOrShopOpen: false, mapOpen: false, buildActive: false, out _, perkChooserOpen: true));
            Assert.False(ada.World.PerkChoiceOpen);

            // Re-open Ada's chooser by walking out and back.
            sAda.Move.X = 10f; sAda.Move.Z = 28f;
            Pump(3, server, ada, bob);
            sAda.Move.X = 26f; sAda.Move.Z = 28f;
            Pump(4, server, ada, bob);
            Assert.True(ada.World.PerkChoiceOpen);

            // 2. Local death closes Ada's chooser automatically.
            server.World.DamagePlayer(sAda, 99999f);
            Pump(6, server, ada, bob);
            Assert.False(ada.World.PerkChoiceOpen);
            Assert.True(bob.World.PerkChoiceOpen);

            // 3. Drop despawn closes Bob's chooser automatically.
            while (server.World.Tick <= drop.DespawnTick) Pump(1, server, ada, bob);
            Pump(4, server, ada, bob);
            Assert.False(bob.World.PerkChoiceOpen);
            Assert.Empty(bob.World.PerkDrops);

            // 4. Client disconnect closes an open chooser immediately.
            server.World.SpawnPerkChoiceDrop(PerkRarity.Common, 26f, 28f);
            Pump(20, server, ada, bob);
            Assert.True(bob.World.PerkChoiceOpen);
            bob.Disconnect();
            Assert.False(bob.World.PerkChoiceOpen);
        }
    }
}
