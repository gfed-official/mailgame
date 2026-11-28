using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Client.Bot;
using PerformativeMail.Server.Dedicated;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// The dedicated server of doc 07 §3 / doc 12 M5 without Godot: a server with no local client,
    /// guests over the loopback hub, the idle shutdown of doc 06 §6 on a fake clock, the lobby's
    /// host handed on, --max-players, and the crash dump of doc 07 §7.2.
    /// </summary>
    public class DedicatedServerTests
    {
        /// <summary>Lets a test make the tick throw: the transport's poll is the first thing a tick does.</summary>
        private sealed class FaultyTransport : IServerTransport
        {
            public readonly LoopbackHub Hub = new LoopbackHub();
            public bool Throw;
            public void Poll(IServerTransportHandler handler)
            {
                if (Throw) throw new InvalidOperationException("injected transport fault");
                Hub.Poll(handler);
            }
            public void Send(int connectionId, NetChannel channel, byte[] data) => Hub.Send(connectionId, channel, data);
            public void Disconnect(int connectionId) => Hub.Disconnect(connectionId);
        }

        private sealed class Rig
        {
            public readonly FaultyTransport Transport = new FaultyTransport();
            public readonly DedicatedServer Dedicated;
            public readonly List<ClientRuntime> Clients = new List<ClientRuntime>();
            public readonly List<(ClientRuntime Client, DeliveryBot Bot)> Bots = new List<(ClientRuntime, DeliveryBot)>();
            public readonly List<string> Log = new List<string>();
            public readonly string CrashDir = Path.Combine(Path.GetTempPath(), "pm-crash-" + Guid.NewGuid().ToString("N"));
            /// <summary>The fake monotonic clock, seconds: one tick's worth a step, so a step is exactly one tick.</summary>
            public double Now = 100.0;
            public int? Exit;

            public Rig(DedicatedOptions options)
            {
                Dedicated = new DedicatedServer(Shared.Content, options, Transport, Now, CrashDir, Log.Add)
                {
                    UtcNow = () => new DateTime(2026, 11, 28, 9, 30, 15, 250, DateTimeKind.Utc),
                };
                Dedicated.Started(24565);
            }

            public ClientRuntime Join(string name, bool bot = false, ulong account = 0)
            {
                var c = new ClientRuntime(Shared.Content, Transport.Hub.CreateClient(), name, account: account);
                Clients.Add(c);
                if (bot) Bots.Add((c, new DeliveryBot(c)));
                return c;
            }

            public void Leave(ClientRuntime c)
            {
                c.Disconnect();
                Clients.Remove(c);
                Bots.RemoveAll(b => b.Client == c);
            }

            public void Step(int ticks = 1)
            {
                for (int i = 0; i < ticks && Exit == null; i++)
                {
                    foreach (var b in Bots) b.Bot.Tick();
                    foreach (var c in Clients) c.Tick();
                    Now += SimConstants.TickDt;
                    Exit = Dedicated.Frame(Now);
                }
            }

            public void Seconds(double s) => Step((int)Math.Round(s * SimConstants.TickRate));
        }

        private static DedicatedOptions Options(double idle = 60, int maxPlayers = 8, bool quick = false) =>
            new DedicatedOptions { IdleShutdownSeconds = idle, MaxPlayers = maxPlayers, Quick = quick };

        [Fact]
        public void TheServerHasNoPlayerOfItsOwn_AGuestJoinsTheLobbyAsHost_AndLeaves()
        {
            var rig = new Rig(Options());
            rig.Seconds(1);
            Assert.Empty(rig.Dedicated.Server.World.Players);
            Assert.Equal(RunPhase.Lobby, rig.Dedicated.Server.World.Run.Phase);

            var ada = rig.Join("Ada");
            rig.Seconds(1);
            Assert.Equal(ClientState.Joined, ada.State);
            Assert.Single(rig.Dedicated.Server.World.Players);
            Assert.True(ada.World!.IsHost);
            Assert.Equal(1, rig.Dedicated.Server.PlayerCount);
            Assert.Contains(rig.Log, l => l.Contains("Ada joined as"));

            rig.Leave(ada);
            rig.Seconds(1);
            Assert.Empty(rig.Dedicated.Server.World.Players);
            Assert.Equal(0, rig.Dedicated.Server.ClientCount);
            Assert.Contains(rig.Log, l => l.Contains("the last player left: shutting down in 60 s"));
            Assert.Null(rig.Exit);
        }

        [Fact]
        public void WithNobodyEver_TheServerExitsZero_IdleSecondsAfterBoot()
        {
            var rig = new Rig(Options(idle: 5));
            rig.Seconds(4.9);
            Assert.Null(rig.Exit);
            rig.Seconds(0.2);
            Assert.Equal(0, rig.Exit);
            Assert.Contains(rig.Log, l => l.Contains("final: stopped (nobody here for 5 s)"));
        }

        [Fact]
        public void TheCountdownStartsWhenTheLastLeaves_AndAJoinerCallsItOff()
        {
            var rig = new Rig(Options(idle: 5));
            rig.Seconds(3);
            var ada = rig.Join("Ada");
            rig.Seconds(5);
            Assert.Null(rig.Exit);   // 8 s after boot, but somebody is here
            rig.Leave(ada);
            rig.Seconds(4);
            Assert.Null(rig.Exit);
            // A joiner in the countdown's last second calls it off.
            var bo = rig.Join("Bo");
            rig.Seconds(3);
            Assert.Null(rig.Exit);
            Assert.Contains(rig.Log, l => l.Contains("the idle shutdown is off"));
            rig.Leave(bo);
            rig.Seconds(4.9);
            Assert.Null(rig.Exit);
            rig.Seconds(0.2);
            Assert.Equal(0, rig.Exit);
            // Who came and went is in the traffic report at the end.
            Assert.Contains(rig.Log, l => l.StartsWith("[server] traffic Ada: down "));
            Assert.Contains(rig.Log, l => l.StartsWith("[server] traffic Bo: down "));
        }

        [Fact]
        public void IdleShutdownZero_NeverExits()
        {
            var rig = new Rig(Options(idle: 0));
            rig.Seconds(120);
            Assert.Null(rig.Exit);
        }

        [Fact]
        public void TheEmptyRunReturnsToTheLobby_WithoutTouchingTheCountdown_AndAJoinerFindsASaneLobby()
        {
            double grace = Shared.Content.Balance.GetDouble("emptyServerGraceSeconds");
            var rig = new Rig(Options(idle: grace + 30, quick: true));
            var ada = rig.Join("Ada", bot: true);
            rig.Seconds(20);
            var world = rig.Dedicated.Server.World;
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);

            // Mid-run the connection goes: the carrier is away (doc 06 §6), the run waits out its grace.
            rig.Leave(ada);
            rig.Seconds(grace - 1);
            Assert.NotEqual(RunPhase.Lobby, world.Run.Phase);
            rig.Seconds(2);
            Assert.Equal(RunPhase.Lobby, world.Run.Phase);
            Assert.Null(rig.Exit);

            // The countdown still runs from the leave, not from the return to the Lobby.
            rig.Seconds(30 - 1 - 0.5);
            Assert.Null(rig.Exit);
            var bo = rig.Join("Bo");
            rig.Seconds(1);
            Assert.Null(rig.Exit);
            Assert.Equal(ClientState.Joined, bo.State);
            // QuickStart starts at once with somebody here; it is a new run, not the old one's leftovers.
            Assert.True(bo.World!.IsHost);
            Assert.Single(world.Players);
            Assert.Equal(1, world.Run.Shift);
            Assert.Equal(0, bo.ContainerDesyncs);
        }

        [Fact]
        public void TheLobbyHostLeaves_TheNextLongestPresentTakesOver_AndCanStartTheRun()
        {
            var rig = new Rig(Options());
            var ada = rig.Join("Ada");
            rig.Seconds(0.5);
            var bo = rig.Join("Bo");
            var cy = rig.Join("Cy");
            rig.Seconds(1);
            Assert.True(ada.World!.IsHost);
            Assert.False(bo.World!.IsHost);
            // Only the host may start (doc 06 §5).
            bo.PressGo();
            rig.Seconds(0.5);
            Assert.Equal(RunPhase.Lobby, rig.Dedicated.Server.World.Run.Phase);

            rig.Leave(ada);
            rig.Seconds(1);
            Assert.True(bo.World.IsHost);
            Assert.False(cy.World!.IsHost);
            Assert.NotEqual(0u, bo.PressGo());
            rig.Seconds(1);
            Assert.NotEqual(RunPhase.Lobby, rig.Dedicated.Server.World.Run.Phase);
            Assert.Null(rig.Exit);
        }

        [Fact]
        public void MaxPlayers_TurnsTheNextAway_AsServerFull()
        {
            var rig = new Rig(Options(maxPlayers: 2));
            var a = rig.Join("Ada");
            var b = rig.Join("Bo");
            rig.Seconds(1);
            var c = rig.Join("Cy");
            rig.Seconds(1);
            Assert.Equal(ClientState.Joined, a.State);
            Assert.Equal(ClientState.Joined, b.State);
            Assert.Equal(ClientState.Rejected, c.State);
            Assert.Equal(RejectReason.ServerFull, c.RejectReason);
            Assert.Equal(2, rig.Dedicated.Server.World.Players.Count);
        }

        [Fact]
        public void ATickThatThrows_WritesTheCrashDump_AndExitsNonZero()
        {
            var rig = new Rig(Options(quick: true));
            var ada = rig.Join("Ada", bot: true);
            rig.Seconds(12);
            Assert.Null(rig.Exit);
            rig.Transport.Throw = true;
            rig.Step();
            Assert.Equal(DedicatedServer.CrashExitCode, rig.Exit);
            // Fail fast: a crashed server does not tick on.
            uint tick = rig.Dedicated.Server.World.Tick;
            Assert.Equal(DedicatedServer.CrashExitCode, rig.Dedicated.Frame(rig.Now + 1));
            Assert.Equal(tick, rig.Dedicated.Server.World.Tick);

            string path = rig.Dedicated.CrashPath!;
            Assert.Equal(Path.Combine(rig.CrashDir, "crash-20261128T093015.250Z.json"), path);
            var dump = CrashDump.Read(path);
            Assert.Equal("tick", dump.Where);
            Assert.Equal(typeof(InvalidOperationException).FullName, dump.ExceptionType);
            Assert.Equal("injected transport fault", dump.Message);
            Assert.Contains("FaultyTransport.Poll", dump.StackTrace);
            Assert.Equal($"{Shared.Content.ContentHash:x8}", dump.ContentHash);
            Assert.Equal(Protocol.Version, dump.ProtocolVersion);
            Assert.Equal($"{Protocol.Hash(Shared.Content):x8}", dump.ProtocolHash);
            Assert.Equal("boot", dump.LastPayday!.Taken);
            Assert.Equal("test_street", dump.LastPayday.World);
            Assert.Equal("crash", dump.AtCrash!.Taken);
            Assert.Equal(RunPhase.Delivery.ToString(), dump.AtCrash.Phase);
            var player = Assert.Single(dump.AtCrash.Players);
            Assert.Equal("Ada", player.Name);
            Assert.Contains("mail", player.Carried);
            Assert.Contains(dump.LastLog, l => l.Contains("Ada joined as"));
            Assert.True(dump.LastLog.Count <= 50);
            Assert.Contains(rig.Log, l => l.Contains("crash dump written to " + path));
            Directory.Delete(rig.CrashDir, recursive: true);
        }

        [Fact]
        public void TheRunSnapshot_IsTakenAgainAtPayday()
        {
            var rig = new Rig(Options(quick: true));
            rig.Join("Ada", bot: true);
            double delivery = 240;
            for (int i = 0; i < (delivery + 30) * SimConstants.TickRate && rig.Dedicated.Server.World.Run.Phase != RunPhase.Payday; i++) rig.Step();
            Assert.Equal(RunPhase.Payday, rig.Dedicated.Server.World.Run.Phase);
            var snap = rig.Dedicated.LastPayday;
            Assert.Equal("payday", snap.Taken);
            Assert.Equal(1, snap.Shift);
            Assert.Equal(rig.Dedicated.Server.World.GetGlobalState().Wallet, snap.Wallet);
            Assert.True(snap.Quota > 0);
            Assert.Equal("Ada", Assert.Single(snap.Players).Name);
        }

        [Fact]
        public void BotsJoiningAQuickRunUnderWay_SeeNoDesync()
        {
            var rig = new Rig(Options(quick: true));
            var bots = new List<ClientRuntime>();
            for (int i = 0; i < 3; i++)
            {
                bots.Add(rig.Join($"Bot{i + 1}", bot: true));
                rig.Seconds(0.5);
            }
            rig.Seconds(40);
            Assert.All(bots, b => Assert.Equal(ClientState.Joined, b.State));
            Assert.All(bots, b => Assert.True(b.ContainerDesyncs == 0, $"{b.Name}: {b.ContainerDesyncs} desyncs, the last {b.LastDesync}"));
        }

        [Fact]
        public void AGuestJoiningInPrep_GetsTheKitsItems_WithoutADesync()
        {
            var rig = new Rig(Options());
            var ada = rig.Join("Ada");
            rig.Seconds(1);
            Assert.NotEqual(0u, ada.PressGo());
            for (int i = 0; i < 30 * 30 && rig.Dedicated.Server.World.Run.Phase != RunPhase.Prep; i++) rig.Step();
            Assert.Equal(RunPhase.Prep, rig.Dedicated.Server.World.Run.Phase);
            // Doc 06 §6: who joins in Prep spawns with the starting kit's personal items, handed out as they are let in.
            var bo = rig.Join("Bo");
            rig.Seconds(2);
            Assert.Equal(ClientState.Joined, bo.State);
            var player = rig.Dedicated.Server.World.Players.Single(p => p.Name == "Bo");
            Assert.True(player.Hotbar.Version > 1 || player.Inventory.Version > 1, "no kit was handed out");
            Assert.True(bo.ContainerDesyncs == 0, $"{bo.ContainerDesyncs} desyncs, the last {bo.LastDesync}");
            Assert.True(bo.ContainerVersionsVerified > 0);
        }

        [Fact]
        public void TheCommandLine_IsReadStrictly()
        {
            Assert.True(DedicatedOptions.Wanted(new[] { "--seed=3", "--server" }));
            Assert.False(DedicatedOptions.Wanted(new[] { "--bot" }));
            Assert.True(DedicatedOptions.TryParse(new[] { "--server", "--port=24600", "--world=large", "--seed=7", "--max-players=4", "--idle-shutdown=5", "--quit-after=90", "--crash-dir=/tmp/x", "--quick", "--net-latency=100", "--net-loss=2" },
                out var o, out string? error), error);
            Assert.Equal(24600, o.Port);
            Assert.Equal("large_island", o.MapId);
            Assert.Equal(7u, o.Seed);
            Assert.Equal(4, o.MaxPlayers);
            Assert.Equal(5, o.IdleShutdownSeconds);
            Assert.Equal(90, o.QuitAfterSeconds);
            Assert.Equal("/tmp/x", o.CrashDir);
            Assert.True(o.Quick);
            Assert.Equal(100, o.NetLatencyMs);
            Assert.Equal(2, o.NetLossPercent);

            Assert.True(DedicatedOptions.TryParse(new[] { "--server" }, out var d, out _));
            Assert.Equal(DedicatedOptions.DefaultPort, d.Port);
            Assert.Equal("test_street", d.MapId);
            Assert.Equal(8, d.MaxPlayers);
            Assert.Equal(60, d.IdleShutdownSeconds);
            Assert.True(DedicatedOptions.TryParse(new[] { "--server", "--world=island" }, out var i, out _));
            Assert.Equal("small_island", i.MapId);

            foreach (string bad in new[] { "--max-players=9", "--max-players=0", "--port=70000", "--port=x", "--idle-shutdown=-1", "--world=moon", "--net-loss=150" })
            {
                Assert.False(DedicatedOptions.TryParse(new[] { "--server", bad }, out _, out string? why));
                Assert.StartsWith(bad, why);
            }
        }
    }
}
