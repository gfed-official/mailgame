using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Dedicated;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// End-to-end networked tests for RequestKind.RestartRun (protocol m5.7): loopback multi-client
    /// host restart, non-host refusal, client-side run-state cleanup (perks, perk drops, toasts,
    /// loot cards, filters, containers, feed), dedicated server restart &amp; host handover, and wire round-trip.
    /// </summary>
    public class RestartRunFlowTests
    {
        private static void Pump(int ticks, ServerRuntime server, params ClientRuntime[] clients)
        {
            for (int i = 0; i < ticks; i++)
            {
                foreach (var c in clients) c.Tick();
                server.Tick();
            }
        }

        [Fact]
        public void ProtocolVersion_CarriesRestartRun_AndRestartRunRequestRoundTrips()
        {
            // m5.7 added restartRun; later steps (m5.8 pickBeltItem, m5.9 enemyWindup, m5.10 Ffa, m5.11 Ffa scoring, m5.12 Perk choice, m5.13 New weapons) sit on top of it.
            Assert.Equal("m5.13", Protocol.Version);
            Assert.Equal(32, (int)RequestKind.RestartRun);
            var req = SimRequest.RestartRun(42);
            Assert.Equal(RequestKind.RestartRun, req.Kind);

            var w = new NetWriter(64);
            RequestMsg.Write(w, req);
            var r = new NetReader(w.ToArray());
            Assert.Equal(MsgType.Request, (MsgType)r.U8());
            var decoded = RequestMsg.Read(r);
            Assert.Equal(42u, decoded.RequestId);
            Assert.Equal(RequestKind.RestartRun, decoded.Kind);
        }

        [Fact]
        public void HostRestartMidRun_ReturnsAllClientsToLobby_KeepsSettings_WipesClientState_AndStartsFreshRun()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 15, Raids = false }, hub);
            var host = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada", rank: 20, startWallet: 2000);
            var guest = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bo");

            var hostFeed = new EventFeed();
            var guestFeed = new EventFeed();
            var hostToast = new PerkToast();
            var guestToast = new PerkToast();
            var hostLootCards = new LootCards();

            host.EventReceived += ev =>
            {
                if (host.World == null) return;
                hostFeed.OnEvent(host.World, ev);
                hostToast.OnEvent(host.World, ev);
                hostLootCards.OnEvent(host.World, ev);
            };
            guest.EventReceived += ev =>
            {
                if (guest.World == null) return;
                guestFeed.OnEvent(guest.World, ev);
                guestToast.OnEvent(guest.World, ev);
            };
            guest.RequestCompleted += guestFeed.OnRequest;

            Pump(15, server, host, guest);
            Assert.Equal(ClientState.Joined, host.State);
            Assert.Equal(ClientState.Joined, guest.State);
            Assert.True(host.World!.IsHost);
            Assert.False(guest.World!.IsHost);

            // Configure lobby settings: Small Island + custom seed + stamp.
            Assert.NotEqual(0u, host.ChooseWorld(1, 7777u));
            Pump(10, server, host, guest);
            Assert.NotEqual(0u, host.ToggleStamp());
            Pump(10, server, host, guest);
            byte chosenStamps = server.World.Stamps;
            Assert.NotEqual((byte)0, chosenStamps);
            Assert.Equal(WorldGenerator.SmallIsland, host.World.Map.Id);
            Assert.Equal(WorldGenerator.SmallIsland, guest.World.Map.Id);
            Assert.Equal(7777u, guest.World.Seed);

            // Start run -> Prep -> Delivery.
            Assert.NotEqual(0u, host.PressGo());
            Pump(10, server, host, guest);
            Assert.Equal(RunPhase.Prep, host.World.Global.Phase);
            Assert.Equal(RunPhase.Prep, guest.World.Global.Phase);

            // Place a sorter and open its filters on guest, plus buy backpack and spawn perk drop/perk/loot.
            var sHost = server.World.GetPlayer(host.World.LocalId)!;
            var sGuest = server.World.GetPlayer(guest.World.LocalId)!;
            var sorterDef = Shared.Content.Buildings.First(b => b.FilterOutputs > 0);
            int tx = (int)(sGuest.Move.X / 2f) + 1;
            int tz = (int)(sGuest.Move.Z / 2f);
            server.World.PutUp(sorterDef, tx, tz);
            Assert.Equal(OpResult.Ok, server.World.GrantPerk(sHost, Shared.Content.Perk("union_rep")));
            server.World.SpawnPerkDrop(Shared.Content.Perk("long_legs"), sHost.Move.X + 10f, sHost.Move.Z);
            server.World.EquipBackpack(sHost);
            Pump(8, server, host, guest);

            var clientSorter = guest.World.Constructs.At(tx, tz);
            Assert.NotNull(clientSorter);
            Assert.NotEqual(0u, guest.OpenFilters(clientSorter!));
            Pump(6, server, host, guest);
            Assert.NotNull(guest.World.FilterTarget);
            Assert.True(hostToast.Visible);
            Assert.Single(guest.World.PerkDrops);
            Assert.Single(guest.World.TeamPerks);

            // Advance into Delivery and generate a loot pickup + loot cards on host.
            host.PressGo();
            guest.PressGo();
            Pump(10, server, host, guest);
            Assert.Equal(RunPhase.Delivery, host.World.Global.Phase);
            Assert.Equal(RunPhase.Delivery, guest.World.Global.Phase);

            var raider = server.World.SpawnEnemy(Shared.Content.Enemy("tank"), sHost.Move.X, sHost.Move.Z)!;
            server.World.DamageEnemy(raider, 99999f, sHost);
            Pump(25, server, host, guest);
            Assert.True(hostLootCards.Visible);

            // Non-host tries RestartRun -> refused with NotHost; run continues untouched.
            OpResult? guestResult = null;
            guest.RequestCompleted += (req, res) => { if (req.Kind == RequestKind.RestartRun) guestResult = res; };
            Assert.NotEqual(0u, guest.RestartRun());
            Pump(8, server, host, guest);
            Assert.Equal(OpResult.NotHost, guestResult);
            Assert.Equal(RunPhase.Delivery, host.World.Global.Phase);
            Assert.Equal(RunPhase.Delivery, guest.World.Global.Phase);
            Assert.Contains(guestFeed.Entries, e => e.Bad && e.Text == "Only the host can restart");

            // Host restarts mid-Delivery -> both clients return to Lobby with settings & connections intact.
            OpResult? hostResult = null;
            host.RequestCompleted += (req, res) => { if (req.Kind == RequestKind.RestartRun) hostResult = res; };
            Assert.NotEqual(0u, host.RestartRun());
            Pump(12, server, host, guest);

            Assert.Equal(OpResult.Ok, hostResult);
            Assert.Equal(ClientState.Joined, host.State);
            Assert.Equal(ClientState.Joined, guest.State);
            Assert.Equal(RunPhase.Lobby, server.World.Run.Phase);
            Assert.Equal(RunPhase.Lobby, host.World.Global.Phase);
            Assert.Equal(RunPhase.Lobby, guest.World.Global.Phase);

            // Settings kept across restart.
            Assert.Equal(WorldGenerator.SmallIsland, host.World.Map.Id);
            Assert.Equal(WorldGenerator.SmallIsland, guest.World.Map.Id);
            Assert.Equal(7777u, host.World.Seed);
            Assert.Equal(7777u, guest.World.Seed);
            Assert.Equal(chosenStamps, host.World.Global.Stamps);
            Assert.Equal(chosenStamps, guest.World.Global.Stamps);

            // Client-side run state wiped cleanly on both host and guest.
            foreach (var c in new[] { host, guest })
            {
                var w = c.World!;
                Assert.Empty(w.TeamPerks);
                Assert.Empty(w.LocalPerks);
                Assert.Empty(w.PerkDrops);
                Assert.Empty(w.Loot);
                Assert.Empty(w.Bags);
                Assert.Empty(w.Enemies);
                Assert.Empty(w.Constructs.All);
                Assert.Empty(w.Vehicles);
                Assert.Empty(w.ShopSpecials);
                Assert.Empty(w.ShopOwned);
                Assert.False(w.HasBackpack);
                Assert.Equal(0u, w.OpenContainerId);
                Assert.Null(w.FilterTarget);
                Assert.Null(w.MailForecast);
                Assert.Equal(0, w.Global.Wallet);
                Assert.Equal((byte)1, w.Global.Shift);
                Assert.Equal(RaidState.None, w.Raid);
                Assert.Equal(0, c.ContainerDesyncs);
                Assert.Equal(0, c.BadPackets);
            }
            Assert.False(hostToast.Visible);
            Assert.False(guestToast.Visible);
            Assert.False(hostLootCards.Visible);
            Assert.Contains(hostFeed.Entries, e => e.Text == "Host restarted the run");
            Assert.Contains(guestFeed.Entries, e => e.Text == "Host restarted the run");

            // Host can immediately start a clean second run from the Lobby.
            Assert.NotEqual(0u, host.StartRun());
            Pump(10, server, host, guest);
            Assert.Equal(RunPhase.Prep, host.World.Global.Phase);
            Assert.Equal(RunPhase.Prep, guest.World.Global.Phase);
            Assert.Equal(2, server.World.Run.RunNumber);
            Assert.Equal(1, server.World.Run.Shift);
            Assert.Equal(0, host.ContainerDesyncs + guest.ContainerDesyncs);
            Assert.Equal(0, host.BadPackets + guest.BadPackets);
        }

        [Fact]
        public void DedicatedServer_HostRestartAndHandover_ReturnsClientsToLobbyAndAllowsNewRun()
        {
            var hub = new LoopbackHub();
            double now = 100.0;
            var log = new List<string>();
            string crashDir = Path.Combine(Path.GetTempPath(), "pm-restart-test-" + Guid.NewGuid().ToString("N"));
            var options = new DedicatedOptions { IdleShutdownSeconds = 60, MaxPlayers = 4, Seed = 99 };
            var dedicated = new DedicatedServer(Shared.Content, options, hub, now, crashDir, log.Add);
            dedicated.Started(24565);

            var clients = new List<ClientRuntime>();
            ClientRuntime Join(string name, ulong account)
            {
                var c = new ClientRuntime(Shared.Content, hub.CreateClient(), name, account: account);
                clients.Add(c);
                return c;
            }
            void Step(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    foreach (var c in clients) c.Tick();
                    now += SimConstants.TickDt;
                    Assert.Null(dedicated.Frame(now));
                }
            }

            var ada = Join("Ada", 5001);
            Step(5);
            var bo = Join("Bo", 5002);
            Step(15);

            Assert.True(ada.World!.IsHost);
            Assert.False(bo.World!.IsHost);

            // Start run (Generating -> Prep -> Delivery).
            ada.StartRun();
            Step(15);
            Assert.Equal(RunPhase.Prep, ada.World.Global.Phase);
            ada.PressGo();
            bo.PressGo();
            Step(15);
            Assert.Equal(RunPhase.Delivery, ada.World.Global.Phase);
            Assert.Equal(RunPhase.Delivery, bo.World.Global.Phase);

            // Non-host Bo cannot restart on dedicated server.
            OpResult? boVerdict = null;
            bo.RequestCompleted += (req, res) => { if (req.Kind == RequestKind.RestartRun) boVerdict = res; };
            bo.RestartRun();
            Step(10);
            Assert.Equal(OpResult.NotHost, boVerdict);
            Assert.Equal(RunPhase.Delivery, dedicated.Server.World.Run.Phase);

            // Host Ada restarts -> both clients return to Lobby and stay connected.
            ada.RestartRun();
            Step(15);
            Assert.Equal(RunPhase.Lobby, dedicated.Server.World.Run.Phase);
            Assert.Equal(RunPhase.Lobby, ada.World.Global.Phase);
            Assert.Equal(RunPhase.Lobby, bo.World.Global.Phase);
            Assert.Equal(2, dedicated.Server.PlayerCount);

            // Start second run, then Ada leaves -> Bo becomes host and can restart the run!
            ada.StartRun();
            Step(15);
            Assert.Equal(RunPhase.Prep, bo.World.Global.Phase);
            ada.Disconnect();
            clients.Remove(ada);
            Step(15);
            Assert.True(bo.World.IsHost);

            OpResult? boRestart = null;
            bo.RequestCompleted += (req, res) => { if (req.Kind == RequestKind.RestartRun) boRestart = res; };
            bo.RestartRun();
            Step(15);
            Assert.Equal(OpResult.Ok, boRestart);
            Assert.Equal(RunPhase.Lobby, dedicated.Server.World.Run.Phase);
            Assert.Equal(RunPhase.Lobby, bo.World.Global.Phase);
            // Away Ada was cleaned up by ReturnToLobby.
            Assert.Single(dedicated.Server.World.Players);
            Assert.Equal(0, bo.ContainerDesyncs + bo.BadPackets);
        }
    }
}
