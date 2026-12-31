using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>An exit's boss and vote as two clients see them (doc 01 §2.6, doc 05 §3.5).</summary>
    public class ExitFlowTests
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
        public void BossAndVote_ReachBothClients_AndBothLeaveWithTheWin()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 5 }, hub);
            var ada = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            var bob = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bob");
            Pump(12, server, ada, bob);
            var host = server.World.Players[0];
            host.Playtest = PlaytestFlags.RaidNow | PlaytestFlags.NoQuota;
            host.PlaytestShift = 10;
            ada.PressGo();
            Pump(6, server, ada, bob);
            Assert.Equal("Toll Giant", bob.World!.ShiftBoss!.Name);
            Assert.Contains("Toll Giant", HudText.BossAhead(bob.World));
            ada.PressGo();
            bob.PressGo();
            for (int i = 0; i < 300 && server.World.Boss == null; i++) Pump(1, server, ada, bob);
            Pump(12, server, ada, bob);

            var boss = server.World.Boss!;
            foreach (var w in new[] { ada.World!, bob.World! })
            {
                Assert.Equal((ushort)boss.Id.Counter, w.Boss!.Id);
                Assert.StartsWith("TOLL GIANT", HudText.BossBanner(w));
            }
            server.World.DamageEnemy(boss, 99999f, host);
            Pump(12, server, ada, bob);
            Assert.Null(bob.World.Boss);
            Assert.Equal("EXIT OPEN", HudText.BossBanner(bob.World));
            Assert.Equal(0u, bob.VoteExit(true)); // not before Payday

            server.World.Run.PhaseEndTick = server.World.Tick + 1;
            Pump(12, server, ada, bob);
            foreach (var c in new[] { ada, bob })
            {
                Assert.True(c.World!.ExitVoteVisible);
                Assert.False(c.World.CanDismissSummary);
                Assert.True(SummaryDismissPolicy.ShouldPanelHoldMouse(c.World, inventoryOrShopOpen: false, pauseMenuOpen: false));
                Assert.Equal(0u, c.DismissSummary());
            }
            Assert.Equal("0 cash out, 0 keep playing, 2 still to vote   ·   a tie keeps playing", HudText.ExitVotes(bob.World));
            Assert.True(bob.PressExitKey(0));
            Pump(6, server, ada, bob);
            Assert.Equal("1 cash out, 0 keep playing, 1 still to vote   ·   a tie keeps playing", HudText.ExitVotes(ada.World!));
            Assert.Equal("You: cash out   ·   1 cash out, 0 keep playing, 1 still to vote   ·   a tie keeps playing", HudText.ExitVotes(bob.World));
            Assert.False(ada.PressExitKey(2));
            Assert.NotEqual(0u, ada.VoteExit(true));
            Pump(12, server, ada, bob);

            foreach (var w in new[] { ada.World!, bob.World })
            {
                Assert.Equal((RunPhase.Results, RunOutcome.Victory), (w.Global.Phase, w.Global.Outcome));
                Assert.Equal("RESULTS   MADE IT OUT", HudText.ShiftAndPhase(w));
                Assert.StartsWith("YOU MADE IT OUT", HudText.ResultsHeadline(w, w.Results!));
                Assert.Equal(ExitVote.None, w.LocalExitVote);
            }
            Assert.Equal(0, ada.BadPackets + bob.BadPackets);
        }
    }
}
