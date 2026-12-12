using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Story FFA-003 end-to-end loopback tests: kill-limit win to Results (winner, ranking lines,
    /// headline, event feed, PlayerDiedEvent.KillerPlayer replication), time-up tie -> sudden death
    /// -> tie-breaking win (with 3-player non-leader kill and stable tiebreak), and sudden-death
    /// timeout draw with zero desyncs/bad packets.
    /// </summary>
    public class FfaFlowTests
    {
        private static ContentDb LoadWithBalance(Func<string, string> transform)
        {
            string root = DirectoryContentSource.FindContentRoot(AppContext.BaseDirectory)!;
            var real = new DirectoryContentSource(root);
            string balance = transform(real.ReadText("balance.json")!);
            var db = ContentDb.TryLoad(new OverrideBalanceSource(real, balance), out var errors);
            Assert.Empty(errors);
            return db;
        }

        private static void Pump(int ticks, ServerRuntime server, params ClientRuntime[] clients)
        {
            for (int i = 0; i < ticks; i++)
            {
                foreach (var c in clients) c.Tick();
                server.Tick();
            }
        }

        private static void ClearProtectionAndRespawn(SimWorld sim, Player p, ServerRuntime server, params ClientRuntime[] clients)
        {
            if (p.Dead)
            {
                int left = (int)(p.RespawnTick - sim.Tick);
                if (left > 0) Pump(left + 1, server, clients);
            }
            if (sim.Protected(p))
            {
                int left = (int)(p.ProtectedUntilTick - sim.Tick);
                if (left > 0) Pump(left + 1, server, clients);
            }
            Assert.False(p.Dead);
            Assert.False(sim.Protected(p));
        }

        [Fact]
        public void KillLimitWin_ReplicatesKillerPlayer_EndsMatchToResults_WithWinnerRankingAndFeedOnBothClients()
        {
            var content = LoadWithBalance(s => s
                .Replace("\"ffaCountdownSeconds\": 5", "\"ffaCountdownSeconds\": 1")
                .Replace("\"ffaKillLimit\": 20", "\"ffaKillLimit\": 3"));

            var hub = new LoopbackHub();
            var server = new ServerRuntime(content, new SimSettings { Seed = 23, Raids = false, StartingKits = false }, hub);
            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada");
            var bob = new ClientRuntime(content, hub.CreateClient(), "Bob");
            var adaFeed = new EventFeed();
            var bobFeed = new EventFeed();
            var adaDeaths = new List<PlayerDiedEvent>();
            var bobDeaths = new List<PlayerDiedEvent>();

            ada.EventReceived += e =>
            {
                adaFeed.OnEvent(ada.World!, e);
                if (e is PlayerDiedEvent d) adaDeaths.Add(d);
            };
            bob.EventReceived += e =>
            {
                bobFeed.OnEvent(bob.World!, e);
                if (e is PlayerDiedEvent d) bobDeaths.Add(d);
            };

            Pump(12, server, ada, bob);
            Assert.NotEqual(0u, ada.ToggleFfa());
            Pump(15, server, ada, bob);
            Assert.NotEqual(0u, ada.StartRun());
            Pump((int)SimConstants.SecondsToTicks(RunModes.FfaCountdownSeconds(content)) + 15, server, ada, bob);

            Assert.Equal(RunPhase.Delivery, ada.World!.Global.Phase);
            Assert.Equal(RunPhase.Delivery, bob.World!.Global.Phase);

            var simAda = server.World.GetPlayer(ada.World.LocalId)!;
            var simBob = server.World.GetPlayer(bob.World.LocalId)!;

            // Unattributed environmental knockout -> KillerPlayer arrives as EntityId.None on both clients.
            server.World.DamagePlayer(simBob, 200f);
            Pump(6, server, ada, bob);
            Assert.Equal((simBob.Id, EntityId.None), (adaDeaths[^1].Player, adaDeaths[^1].KillerPlayer));
            Assert.Equal((simBob.Id, EntityId.None), (bobDeaths[^1].Player, bobDeaths[^1].KillerPlayer));
            ClearProtectionAndRespawn(server.World, simBob, server, ada, bob);

            // Kill 1 for Bob (direct attacker).
            server.World.DamagePlayer(simAda, 200f, attacker: simBob);
            Pump(6, server, ada, bob);
            Assert.Equal((simAda.Id, simBob.Id), (adaDeaths[^1].Player, adaDeaths[^1].KillerPlayer));
            Assert.Equal((simAda.Id, simBob.Id), (bobDeaths[^1].Player, bobDeaths[^1].KillerPlayer));
            ClearProtectionAndRespawn(server.World, simAda, server, ada, bob);

            // Kill 1 for Ada via LastAttacker fallback (wounded by Ada, knocked out with no direct attacker).
            server.World.DamagePlayer(simBob, 40f, attacker: simAda);
            server.World.DamagePlayer(simBob, 200f);
            Pump(6, server, ada, bob);
            Assert.Equal((simBob.Id, simAda.Id), (adaDeaths[^1].Player, adaDeaths[^1].KillerPlayer));
            Assert.Equal((simBob.Id, simAda.Id), (bobDeaths[^1].Player, bobDeaths[^1].KillerPlayer));
            ClearProtectionAndRespawn(server.World, simBob, server, ada, bob);

            // Kill 2 for Ada.
            server.World.DamagePlayer(simBob, 200f, attacker: simAda);
            Pump(6, server, ada, bob);
            Assert.Equal(RunPhase.Delivery, ada.World.Global.Phase);
            ClearProtectionAndRespawn(server.World, simBob, server, ada, bob);

            // Kill 3 for Ada hits ffaKillLimit -> immediate transition to Results on both clients.
            server.World.DamagePlayer(simBob, 200f, attacker: simAda);
            Pump(10, server, ada, bob);

            Assert.Equal((simBob.Id, simAda.Id), (adaDeaths[^1].Player, adaDeaths[^1].KillerPlayer));
            Assert.Equal((simBob.Id, simAda.Id), (bobDeaths[^1].Player, bobDeaths[^1].KillerPlayer));

            foreach (var (client, feed) in new[] { (ada, adaFeed), (bob, bobFeed) })
            {
                var w = client.World!;
                Assert.Equal(RunPhase.Results, w.Global.Phase);
                Assert.False(w.Global.SuddenDeath);
                Assert.NotNull(w.Results);
                var r = w.Results!;
                Assert.Equal(simAda.Id, r.Winner);
                Assert.All(r.Players, p => Assert.Equal(0, p.Xp));
                Assert.Equal("Ada wins the Free-for-All", HudText.ResultsHeadline(w, r));
                var ranking = HudText.FfaRankingLines(w, r);
                Assert.Equal(2, ranking.Count);
                Assert.Equal($"#1  Ada{HudText.Dot}3 kills{HudText.Dot}WINNER", ranking[0]);
                Assert.Equal($"#2  Bob{HudText.Dot}1 kill", ranking[1]);
                var lines = HudText.ResultsLines(w, r);
                Assert.Equal("Ada wins the Free-for-All", lines[0]);
                Assert.Equal(ranking[0], lines[1]);
                Assert.Equal(ranking[1], lines[2]);
                Assert.Contains("Match over — Ada wins", feed.Entries.Select(e => e.Text));
            }

            Assert.Equal(0, ada.ContainerDesyncs + ada.BadPackets + bob.ContainerDesyncs + bob.BadPackets);
        }

        [Fact]
        public void TimeUpTie_EntersSuddenDeathVisibleToAllClients_ThenSoleLeaderKillWinsWithStableRanking()
        {
            var content = LoadWithBalance(s => s
                .Replace("\"ffaCountdownSeconds\": 5", "\"ffaCountdownSeconds\": 1")
                .Replace("\"ffaMatchSeconds\": 480", "\"ffaMatchSeconds\": 15")
                .Replace("\"ffaSuddenDeathSeconds\": 60", "\"ffaSuddenDeathSeconds\": 15"));

            var hub = new LoopbackHub();
            var server = new ServerRuntime(content, new SimSettings { Seed = 29, Raids = false, StartingKits = false }, hub);
            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada");
            var bob = new ClientRuntime(content, hub.CreateClient(), "Bob");
            var cy = new ClientRuntime(content, hub.CreateClient(), "Cy");
            var adaFeed = new EventFeed();
            var bobFeed = new EventFeed();
            var cyFeed = new EventFeed();
            ada.EventReceived += e => adaFeed.OnEvent(ada.World!, e);
            bob.EventReceived += e => bobFeed.OnEvent(bob.World!, e);
            cy.EventReceived += e => cyFeed.OnEvent(cy.World!, e);

            Pump(15, server, ada, bob, cy);
            Assert.NotEqual(0u, ada.ToggleFfa());
            Pump(15, server, ada, bob, cy);
            Assert.NotEqual(0u, ada.StartRun());
            Pump((int)SimConstants.SecondsToTicks(RunModes.FfaCountdownSeconds(content)) + 15, server, ada, bob, cy);

            var simAda = server.World.GetPlayer(ada.World!.LocalId)!;
            var simBob = server.World.GetPlayer(bob.World!.LocalId)!;
            var simCy = server.World.GetPlayer(cy.World!.LocalId)!;

            // Tie Ada=1, Bob=1, Cy=0 before match clock expires.
            server.World.DamagePlayer(simCy, 200f, attacker: simAda);
            ClearProtectionAndRespawn(server.World, simCy, server, ada, bob, cy);
            server.World.DamagePlayer(simCy, 200f, attacker: simBob);
            ClearProtectionAndRespawn(server.World, simCy, server, ada, bob, cy);
            Assert.Equal((1, 1, 0), (simAda.FfaKills, simBob.FfaKills, simCy.FfaKills));
            Assert.Equal(RunPhase.Delivery, server.World.Run.Phase);

            uint matchEndTick = server.World.Run.PhaseEndTick;
            int ticksLeft = (int)(matchEndTick - server.World.Tick);
            Assert.True(ticksLeft > 0);
            Pump(ticksLeft + 8, server, ada, bob, cy);

            // Sudden death is visible to all three clients with extended PhaseEndTick.
            foreach (var c in new[] { ada, bob, cy })
            {
                Assert.Equal(RunPhase.Delivery, c.World!.Global.Phase);
                Assert.True(c.World.Global.SuddenDeath);
                Assert.True(c.World.Global.PhaseEndTick > matchEndTick);
            }

            // Non-leader Cy scores -> 1-1-1 tie -> sudden death continues.
            server.World.DamagePlayer(simAda, 200f, attacker: simCy);
            Pump(8, server, ada, bob, cy);
            Assert.Equal(RunPhase.Delivery, ada.World.Global.Phase);
            Assert.True(ada.World.Global.SuddenDeath);
            ClearProtectionAndRespawn(server.World, simAda, server, ada, bob, cy);

            // Tied leader Bob scores -> Bob=2 sole leader -> immediate win -> Results on all clients.
            server.World.DamagePlayer(simAda, 200f, attacker: simBob);
            Pump(10, server, ada, bob, cy);

            foreach (var (client, feed) in new[] { (ada, adaFeed), (bob, bobFeed), (cy, cyFeed) })
            {
                var w = client.World!;
                Assert.Equal(RunPhase.Results, w.Global.Phase);
                Assert.False(w.Global.SuddenDeath);
                var r = w.Results!;
                Assert.Equal(simBob.Id, r.Winner);
                Assert.Equal("Bob wins the Free-for-All", HudText.ResultsHeadline(w, r));
                var ranking = HudText.FfaRankingLines(w, r);
                // Ada joined before Cy -> stable join-order tiebreak places Ada before Cy at #2.
                Assert.Equal(new[]
                {
                    $"#1  Bob{HudText.Dot}2 kills{HudText.Dot}WINNER",
                    $"#2  Ada{HudText.Dot}1 kill",
                    $"#2  Cy{HudText.Dot}1 kill",
                }, ranking);
                Assert.Contains("Match over — Bob wins", feed.Entries.Select(e => e.Text));
            }

            Assert.Equal(0, ada.ContainerDesyncs + ada.BadPackets + bob.ContainerDesyncs + bob.BadPackets + cy.ContainerDesyncs + cy.BadPackets);
        }

        [Fact]
        public void SuddenDeathTimeout_ReplicatesDrawToBothClients_AndNewMatchResetsScores()
        {
            var content = LoadWithBalance(s => s
                .Replace("\"ffaCountdownSeconds\": 5", "\"ffaCountdownSeconds\": 1")
                .Replace("\"ffaMatchSeconds\": 480", "\"ffaMatchSeconds\": 8")
                .Replace("\"ffaSuddenDeathSeconds\": 60", "\"ffaSuddenDeathSeconds\": 3"));

            var hub = new LoopbackHub();
            var server = new ServerRuntime(content, new SimSettings { Seed = 37, Raids = false, StartingKits = false }, hub);
            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada");
            var bob = new ClientRuntime(content, hub.CreateClient(), "Bob");
            var adaFeed = new EventFeed();
            var bobFeed = new EventFeed();
            ada.EventReceived += e => adaFeed.OnEvent(ada.World!, e);
            bob.EventReceived += e => bobFeed.OnEvent(bob.World!, e);

            Pump(12, server, ada, bob);
            Assert.NotEqual(0u, ada.ToggleFfa());
            Pump(15, server, ada, bob);
            Assert.NotEqual(0u, ada.StartRun());
            Pump((int)SimConstants.SecondsToTicks(RunModes.FfaCountdownSeconds(content)) + 15, server, ada, bob);

            var simAda = server.World.GetPlayer(ada.World!.LocalId)!;
            var simBob = server.World.GetPlayer(bob.World!.LocalId)!;

            // Tie 1-1.
            server.World.DamagePlayer(simBob, 200f, attacker: simAda);
            ClearProtectionAndRespawn(server.World, simBob, server, ada, bob);
            server.World.DamagePlayer(simAda, 200f, attacker: simBob);
            Assert.Equal((1, 1), (simAda.FfaKills, simBob.FfaKills));
            Assert.Equal(RunPhase.Delivery, server.World.Run.Phase);

            // Match clock expires -> sudden death visible on both clients.
            int toMatchEnd = (int)(server.World.Run.PhaseEndTick - server.World.Tick);
            if (toMatchEnd > 0) Pump(toMatchEnd + 6, server, ada, bob);
            Assert.Equal(RunPhase.Delivery, ada.World.Global.Phase);
            Assert.True(ada.World.Global.SuddenDeath);
            Assert.True(bob.World.Global.SuddenDeath);

            // Sudden death expires still tied -> Draw Results on both clients.
            int toSdEnd = (int)(server.World.Run.PhaseEndTick - server.World.Tick);
            if (toSdEnd > 0) Pump(toSdEnd + 10, server, ada, bob);

            foreach (var (client, feed) in new[] { (ada, adaFeed), (bob, bobFeed) })
            {
                var w = client.World!;
                Assert.Equal(RunPhase.Results, w.Global.Phase);
                Assert.False(w.Global.SuddenDeath);
                var r = w.Results!;
                Assert.Equal(EntityId.None, r.Winner);
                Assert.Equal("Draw — Free-for-All", HudText.ResultsHeadline(w, r));
                Assert.Equal(new[]
                {
                    $"#1  Ada{HudText.Dot}1 kill{HudText.Dot}TIED",
                    $"#1  Bob{HudText.Dot}1 kill{HudText.Dot}TIED",
                }, HudText.FfaRankingLines(w, r));
                Assert.All(r.Players, p => Assert.Equal(0, p.Xp));
                Assert.Contains("Match over — Draw", feed.Entries.Select(e => e.Text));
            }

            // Back to lobby and start another match: scores reset to 0.
            Assert.NotEqual(0u, ada.PressGo());
            Pump(15, server, ada, bob);
            Assert.Equal(RunPhase.Lobby, ada.World.Global.Phase);
            Assert.Equal((0, 0), (simAda.FfaKills, simBob.FfaKills));
            Assert.Equal(0, ada.ContainerDesyncs + ada.BadPackets + bob.ContainerDesyncs + bob.BadPackets);
        }

        private sealed class OverrideBalanceSource : IContentSource
        {
            private readonly IContentSource _inner;
            private readonly string _balance;
            public OverrideBalanceSource(IContentSource inner, string balance) { _inner = inner; _balance = balance; }
            public string? ReadText(string relativePath) => relativePath == "balance.json" ? _balance : _inner.ReadText(relativePath);
            public IReadOnlyList<string> ListJson(string relativeDir) => _inner.ListJson(relativeDir);
        }
    }
}
