using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Client.Meta;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Story FFA-004 HUD tests: FFA top plate (clock, score/limit, sudden death), hidden wallet/quota/tally,
    /// event feed kill/suicide/environmental/you-variant lines, live Tab scoreboard ranking &amp; stable tiebreak,
    /// respawn countdown ticking down by whole seconds, client-side kill tally lifecycle, and non-FFA invariance.
    /// </summary>
    public class FfaHudTests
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
        public void FfaTopPlate_ShowsClock_ScoreOutOfLimit_SuddenDeath_AndHidesWalletAndTally()
        {
            var content = LoadWithBalance(s => s
                .Replace("\"ffaCountdownSeconds\": 5", "\"ffaCountdownSeconds\": 1")
                .Replace("\"ffaMatchSeconds\": 480", "\"ffaMatchSeconds\": 12")
                .Replace("\"ffaSuddenDeathSeconds\": 60", "\"ffaSuddenDeathSeconds\": 12"));

            var hub = new LoopbackHub();
            var server = new ServerRuntime(content, new SimSettings { Seed = 41, Raids = false, StartingKits = false }, hub);
            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada");
            var bob = new ClientRuntime(content, hub.CreateClient(), "Bob");

            Pump(12, server, ada, bob);
            Assert.NotEqual(0u, ada.ToggleFfa());
            Pump(15, server, ada, bob);

            // Lobby: wallet/quota/tally empty, not a match phase, HowToPlay mentions Tab and I.
            var aw = ada.World!;
            var bw = bob.World!;
            Assert.Equal("LOBBY", HudText.ShiftAndPhase(aw));
            Assert.Equal("", HudText.Wallet(aw.Global));
            Assert.Equal("", HudText.Quota(aw.Global));
            Assert.Equal("", HudText.ShiftTally(aw.Global));
            Assert.False(HudText.IsFfaMatchPhase(aw));
            Assert.Equal(HudText.BuildCatalogBarHint, HudText.BuildCatalogBarHintFor(aw));
            var howTo = HudText.HowToPlayLines(aw);
            Assert.Contains(howTo, l => l.Contains(HudText.ScoreboardKey) && l.Contains(HudText.FfaInventoryKey));

            // Prep countdown: countdown clock shown, wallet hidden, match phase active, Prep hint documents Tab & I.
            Assert.NotEqual(0u, ada.StartRun());
            Pump(6, server, ada, bob);
            Assert.Equal(RunPhase.Prep, aw.Global.Phase);
            Assert.StartsWith("FREE-FOR-ALL   COUNTDOWN 00:", HudText.ShiftAndPhase(aw));
            Assert.Equal("", HudText.Wallet(aw.Global));
            Assert.Equal("", HudText.ShiftTally(aw.Global));
            Assert.True(HudText.IsFfaMatchPhase(aw));
            Assert.Contains(HudText.ScoreboardKey, HudText.PhaseHint(aw));
            Assert.Contains(HudText.FfaInventoryKey, HudText.PhaseHint(aw));
            Assert.Equal(HudText.FfaBuildCatalogBarHint, HudText.BuildCatalogBarHintFor(aw));
            Assert.Equal(HudText.FfaBuildCatalogKeys, HudText.BuildCatalogKeysFor(aw));

            // Match Delivery: shows clock + local score / kill limit (default 20), wallet still hidden.
            Pump((int)SimConstants.SecondsToTicks(RunModes.FfaCountdownSeconds(content)) + 6, server, ada, bob);
            Assert.Equal(RunPhase.Delivery, aw.Global.Phase);
            Assert.True(HudText.IsFfaMatchPhase(aw));
            Assert.Equal("", HudText.Wallet(aw.Global));
            Assert.Equal("", HudText.Quota(aw.Global));
            Assert.Equal("", HudText.ShiftTally(aw.Global));
            Assert.Matches(@"^FREE-FOR-ALL   MATCH 00:\d\d  ·  0 / 20 kills$", HudText.ShiftAndPhase(aw));
            Assert.Matches(@"^FREE-FOR-ALL   MATCH 00:\d\d  ·  0 / 20 kills$", HudText.ShiftAndPhase(bw));

            // Mid-match brand-new join is impossible in FFA Delivery (SimWorld.AcceptsPlayers == false).
            Assert.False(server.World.AcceptsPlayers);
            var late = new ClientRuntime(content, hub.CreateClient(), "Late");
            Pump(8, server, ada, bob, late);
            Assert.Equal(ClientState.Rejected, late.State);
            Assert.Equal(RejectReason.RunInProgress, late.RejectReason);

            // Ada scores 1, Bob scores 1 -> each sees their own 1 / 20 kills.
            var simAda = server.World.GetPlayer(aw.LocalId)!;
            var simBob = server.World.GetPlayer(bw.LocalId)!;
            server.World.DamagePlayer(simBob, 200f, attacker: simAda);
            Pump(6, server, ada, bob);
            Assert.EndsWith("  ·  1 / 20 kills", HudText.ShiftAndPhase(aw));
            Assert.EndsWith("  ·  0 / 20 kills", HudText.ShiftAndPhase(bw));
            ClearProtectionAndRespawn(server.World, simBob, server, ada, bob);

            server.World.DamagePlayer(simAda, 200f, attacker: simBob);
            Pump(6, server, ada, bob);
            Assert.EndsWith("  ·  1 / 20 kills", HudText.ShiftAndPhase(aw));
            Assert.EndsWith("  ·  1 / 20 kills", HudText.ShiftAndPhase(bw));
            ClearProtectionAndRespawn(server.World, simAda, server, ada, bob);

            // Match clock expires tied 1-1 -> Sudden Death preserves tally and switches plate to SUDDEN DEATH.
            int toEnd = (int)(server.World.Run.PhaseEndTick - server.World.Tick);
            if (toEnd > 0) Pump(toEnd + 8, server, ada, bob);
            Assert.True(aw.Global.SuddenDeath);
            Assert.Matches(@"^FREE-FOR-ALL   SUDDEN DEATH 00:\d\d  ·  1 / 20 kills$", HudText.ShiftAndPhase(aw));
            Assert.Matches(@"^FREE-FOR-ALL   SUDDEN DEATH 00:\d\d  ·  1 / 20 kills$", HudText.ShiftAndPhase(bw));

            // Ada breaks tie -> Results: match over plate, wallet still empty, IsFfaMatchPhase false.
            server.World.DamagePlayer(simBob, 200f, attacker: simAda);
            Pump(10, server, ada, bob);
            Assert.Equal(RunPhase.Results, aw.Global.Phase);
            Assert.Equal("RESULTS   MATCH OVER", HudText.ShiftAndPhase(aw));
            Assert.Equal("", HudText.Wallet(aw.Global));
            Assert.False(HudText.IsFfaMatchPhase(aw));
        }

        [Fact]
        public void FfaKnockoutFeedLines_FormatKills_YouVariants_Suicide_AndEnvironment()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 43, Raids = false, StartingKits = false }, hub);
            var ada = new ClientRuntime(Shared.Content, hub.CreateClient(), "Alice");
            var bob = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bob");
            var cy = new ClientRuntime(Shared.Content, hub.CreateClient(), "Cy");
            var adaFeed = new EventFeed();
            var bobFeed = new EventFeed();
            var cyFeed = new EventFeed();
            ada.EventReceived += e => adaFeed.OnEvent(ada.World!, e);
            bob.EventReceived += e => bobFeed.OnEvent(bob.World!, e);
            cy.EventReceived += e => cyFeed.OnEvent(cy.World!, e);

            Pump(12, server, ada, bob, cy);
            Assert.NotEqual(0u, ada.ToggleFfa());
            Pump(15, server, ada, bob, cy);
            Assert.NotEqual(0u, ada.StartRun());
            Pump((int)SimConstants.SecondsToTicks(RunModes.FfaCountdownSeconds(Shared.Content)) + 15, server, ada, bob, cy);

            var aw = ada.World!;
            var bw = bob.World!;
            var cw = cy.World!;
            var simAda = server.World.GetPlayer(aw.LocalId)!;
            var simBob = server.World.GetPlayer(bw.LocalId)!;
            var simCy = server.World.GetPlayer(cw.LocalId)!;

            // Live kill: Alice knocks out Bob -> "You knocked out Bob" (good), "Alice knocked out you" (bad), "Alice knocked out Bob" (neutral).
            server.World.DamagePlayer(simBob, 200f, attacker: simAda);
            Pump(6, server, ada, bob, cy);
            Assert.Contains(adaFeed.Entries, e => e.Text == "You knocked out Bob" && e.Good && !e.Bad);
            Assert.Contains(bobFeed.Entries, e => e.Text == "Alice knocked out you" && e.Bad && !e.Good);
            Assert.Contains(cyFeed.Entries, e => e.Text == "Alice knocked out Bob" && !e.Bad && !e.Good);
            ClearProtectionAndRespawn(server.World, simBob, server, ada, bob, cy);

            // Environmental / unattributed death: Bob falls with KillerPlayer == None.
            server.World.DamagePlayer(simBob, 200f);
            Pump(6, server, ada, bob, cy);
            Assert.Contains(adaFeed.Entries, e => e.Text == "Bob was knocked out" && !e.Bad && !e.Good);
            Assert.Contains(bobFeed.Entries, e => e.Text == "You were knocked out" && e.Bad && !e.Good);
            Assert.Contains(cyFeed.Entries, e => e.Text == "Bob was knocked out" && !e.Bad && !e.Good);

            // Direct HudText.FfaKnockout checks for suicide (killer == victim) on both local and remote views.
            var adaSuicide = new PlayerDiedEvent { Player = simAda.Id, KillerPlayer = simAda.Id };
            var bobSuicide = new PlayerDiedEvent { Player = simBob.Id, KillerPlayer = simBob.Id };
            Assert.Equal("You knocked yourself out", HudText.FfaKnockout(aw, adaSuicide));
            Assert.Equal("Alice knocked themselves out", HudText.FfaKnockout(bw, adaSuicide));
            Assert.Equal("Bob knocked themselves out", HudText.FfaKnockout(aw, bobSuicide));
            Assert.Equal("You knocked yourself out", HudText.FfaKnockout(bw, bobSuicide));

            // Feed handling of synthetic suicide event: red for local victim, neutral for onlookers, never green.
            adaFeed.OnEvent(aw, adaSuicide);
            bobFeed.OnEvent(bw, adaSuicide);
            Assert.Contains(adaFeed.Entries, e => e.Text == "You knocked yourself out" && e.Bad && !e.Good);
            Assert.Contains(bobFeed.Entries, e => e.Text == "Alice knocked themselves out" && !e.Bad && !e.Good);
        }

        [Fact]
        public void FfaRespawnCountdown_TicksDownEachSecond_AndHandsOffToProtected()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 47, Raids = false, StartingKits = false }, hub);
            var ada = new ClientRuntime(Shared.Content, hub.CreateClient(), "Alice");
            var bob = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bob");

            Pump(12, server, ada, bob);
            Assert.NotEqual(0u, ada.ToggleFfa());
            Pump(15, server, ada, bob);
            Assert.NotEqual(0u, ada.StartRun());
            Pump((int)SimConstants.SecondsToTicks(RunModes.FfaCountdownSeconds(Shared.Content)) + 15, server, ada, bob);

            var simAda = server.World.GetPlayer(ada.World!.LocalId)!;
            var simBob = server.World.GetPlayer(bob.World!.LocalId)!;
            var bw = bob.World!;

            Assert.Equal("", HudText.Down(bw));
            server.World.DamagePlayer(simBob, 200f, attacker: simAda);

            var seenBanners = new List<string>();
            for (int t = 0; t < SimConstants.TickRate * 4; t++)
            {
                Pump(1, server, ada, bob);
                string banner = HudText.Down(bw);
                if (banner.Length > 0 && (seenBanners.Count == 0 || seenBanners[^1] != banner))
                    seenBanners.Add(banner);
                if (seenBanners.Count > 0 && !bw.Local.Dead) break;
            }

            Assert.Contains("KNOCKED OUT  ·  back in 3", seenBanners);
            Assert.Contains("KNOCKED OUT  ·  back in 2", seenBanners);
            Assert.Contains("KNOCKED OUT  ·  back in 1", seenBanners);
            Assert.True(seenBanners.IndexOf("KNOCKED OUT  ·  back in 3") < seenBanners.IndexOf("KNOCKED OUT  ·  back in 2"));
            Assert.True(seenBanners.IndexOf("KNOCKED OUT  ·  back in 2") < seenBanners.IndexOf("KNOCKED OUT  ·  back in 1"));

            // Once respawned: Down banner clears and FFA PROTECTED banner takes over.
            Assert.False(bw.Local.Dead);
            Assert.Equal("", HudText.Down(bw));
            Assert.True(bw.LocalProtected);
            Assert.Matches(@"^PROTECTED   ·   [12] s$", HudText.Protected(bw));
        }

        [Fact]
        public void FfaLiveScoreboardAndKillTally_RankWithStableTiebreak_ReplaceAtResults_AndResetOnNewMatch()
        {
            var content = LoadWithBalance(s => s
                .Replace("\"ffaCountdownSeconds\": 5", "\"ffaCountdownSeconds\": 1")
                .Replace("\"ffaKillLimit\": 20", "\"ffaKillLimit\": 3"));

            var hub = new LoopbackHub();
            var server = new ServerRuntime(content, new SimSettings { Seed = 53, Raids = false, StartingKits = false }, hub);
            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada");
            var bob = new ClientRuntime(content, hub.CreateClient(), "Bob");
            var cy = new ClientRuntime(content, hub.CreateClient(), "Cy");

            Pump(12, server, ada, bob, cy);
            Assert.NotEqual(0u, ada.ToggleFfa());
            Pump(15, server, ada, bob, cy);
            Assert.NotEqual(0u, ada.StartRun());
            Pump((int)SimConstants.SecondsToTicks(RunModes.FfaCountdownSeconds(content)) + 15, server, ada, bob, cy);

            var aw = ada.World!;
            var bw = bob.World!;
            var cw = cy.World!;
            var simAda = server.World.GetPlayer(aw.LocalId)!;
            var simBob = server.World.GetPlayer(bw.LocalId)!;
            var simCy = server.World.GetPlayer(cw.LocalId)!;

            // Initial 0-0-0 tie: stable slot order Ada, Bob, Cy, each client marking its own "(you)".
            Assert.Equal(new[]
            {
                "#1  Ada (you)  ·  0 kills",
                "#1  Bob  ·  0 kills",
                "#1  Cy  ·  0 kills",
            }, HudText.FfaLiveRankingLines(aw));
            Assert.Equal(new[]
            {
                "#1  Ada  ·  0 kills",
                "#1  Bob (you)  ·  0 kills",
                "#1  Cy  ·  0 kills",
            }, HudText.FfaLiveRankingLines(bw));

            // Environmental death does not increment any kill tally.
            server.World.DamagePlayer(simCy, 200f);
            Pump(6, server, ada, bob, cy);
            Assert.Equal((0, 0, 0), (aw.FfaKillsOf(simAda.Id), aw.FfaKillsOf(simBob.Id), aw.FfaKillsOf(simCy.Id)));
            ClearProtectionAndRespawn(server.World, simCy, server, ada, bob, cy);

            // Bob=2, Ada=1, Cy=1 -> Bob #1, Ada #2 before Cy #2 (stable join-order tiebreak).
            server.World.DamagePlayer(simCy, 200f, attacker: simBob);
            ClearProtectionAndRespawn(server.World, simCy, server, ada, bob, cy);
            server.World.DamagePlayer(simCy, 200f, attacker: simBob);
            ClearProtectionAndRespawn(server.World, simCy, server, ada, bob, cy);
            server.World.DamagePlayer(simCy, 200f, attacker: simAda);
            ClearProtectionAndRespawn(server.World, simCy, server, ada, bob, cy);
            server.World.DamagePlayer(simAda, 200f, attacker: simCy);
            Pump(6, server, ada, bob, cy);

            Assert.Equal((1, 2, 1), (aw.FfaKillsOf(simAda.Id), aw.FfaKillsOf(simBob.Id), aw.FfaKillsOf(simCy.Id)));
            Assert.Equal((1, 2, 1), (bw.FfaKillsOf(simAda.Id), bw.FfaKillsOf(simBob.Id), bw.FfaKillsOf(simCy.Id)));
            Assert.Equal(2, bw.LocalFfaKills);

            Assert.Equal(new[]
            {
                "#1  Bob  ·  2 kills",
                "#2  Ada (you)  ·  1 kill",
                "#2  Cy  ·  1 kill",
            }, HudText.FfaLiveRankingLines(aw));

            var board = HudText.FfaScoreboardLines(bw);
            Assert.Equal("FREE-FOR-ALL", board[0]);
            Assert.Equal("First to 3 kills", board[1]);
            Assert.Equal("#1  Bob (you)  ·  2 kills", board[2]);
            Assert.Equal("#2  Ada  ·  1 kill", board[3]);
            Assert.Equal("#2  Cy  ·  1 kill", board[4]);
            Assert.Equal("Release [Tab] to close  ·  [I] inventory", board[5]);

            // Reusable buffer overload matches returning overload exactly.
            var reused = new List<string>();
            var scratch = new List<(ClientPlayer Player, int Kills)>();
            HudText.FillFfaScoreboardLines(bw, reused, scratch);
            Assert.Equal(board, reused);

            // Bob hits kill limit (3) -> Results arrives and authoritative PlayerResult.Kills replaces tally.
            ClearProtectionAndRespawn(server.World, simAda, server, ada, bob, cy);
            server.World.DamagePlayer(simAda, 200f, attacker: simBob);
            Pump(10, server, ada, bob, cy);
            Assert.Equal(RunPhase.Results, aw.Global.Phase);
            Assert.Equal((1, 3, 1), (aw.FfaKillsOf(simAda.Id), aw.FfaKillsOf(simBob.Id), aw.FfaKillsOf(simCy.Id)));

            // Back to Lobby resets tally on all clients, and starting match 2 starts cleanly at 0.
            Assert.NotEqual(0u, ada.PressGo());
            Pump(15, server, ada, bob, cy);
            Assert.Equal(RunPhase.Lobby, aw.Global.Phase);
            Assert.Equal((0, 0, 0), (aw.FfaKillsOf(simAda.Id), aw.FfaKillsOf(simBob.Id), aw.FfaKillsOf(simCy.Id)));
            Assert.Equal((0, 0, 0), (bw.FfaKillsOf(simAda.Id), bw.FfaKillsOf(simBob.Id), bw.FfaKillsOf(simCy.Id)));

            Assert.NotEqual(0u, ada.StartRun());
            Pump((int)SimConstants.SecondsToTicks(RunModes.FfaCountdownSeconds(content)) + 15, server, ada, bob, cy);
            Assert.Equal(RunPhase.Delivery, aw.Global.Phase);
            Assert.Equal(0, aw.LocalFfaKills);
            Assert.Equal(0, bw.LocalFfaKills);
            Assert.Equal(0, ada.ContainerDesyncs + ada.BadPackets + bob.ContainerDesyncs + bob.BadPackets + cy.ContainerDesyncs + cy.BadPackets);
        }

        [Fact]
        public void FfaReconnectMidMatch_CountsPostJoinKills_ThenAuthoritativeResultsReplacesTally()
        {
            var content = LoadWithBalance(s => s
                .Replace("\"ffaCountdownSeconds\": 5", "\"ffaCountdownSeconds\": 1")
                .Replace("\"ffaKillLimit\": 20", "\"ffaKillLimit\": 2"));

            var hub = new LoopbackHub();
            var server = new ServerRuntime(content, new SimSettings { Seed = 61, Raids = false, StartingKits = false }, hub);
            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada", account: 1001UL);
            var bob = new ClientRuntime(content, hub.CreateClient(), "Bob", account: 2002UL);
            var cy = new ClientRuntime(content, hub.CreateClient(), "Cy", account: 3003UL);

            Pump(12, server, ada, bob, cy);
            Assert.NotEqual(0u, ada.ToggleFfa());
            Pump(15, server, ada, bob, cy);
            Assert.NotEqual(0u, ada.StartRun());
            Pump((int)SimConstants.SecondsToTicks(RunModes.FfaCountdownSeconds(content)) + 15, server, ada, bob, cy);

            var simAda = server.World.GetPlayer(ada.World!.LocalId)!;
            var simBob = server.World.GetPlayer(bob.World!.LocalId)!;
            var simCy = server.World.GetPlayer(cy.World!.LocalId)!;

            // Kill 1 happens while Cy is disconnected: Cy will not receive that event.
            cy.Disconnect();
            Pump(5, server, ada, bob);
            server.World.DamagePlayer(simBob, 200f, attacker: simAda);
            Pump(6, server, ada, bob);
            Assert.Equal(1, ada.World.LocalFfaKills);
            ClearProtectionAndRespawn(server.World, simBob, server, ada, bob);

            // Cy reconnects mid-match with the same Account -> Welcome has no kill tally, so Cy sees 0 for Ada until new kills or Results.
            var cyBack = new ClientRuntime(content, hub.CreateClient(), "Cy", account: 3003UL);
            Pump(10, server, ada, bob, cyBack);
            Assert.Equal(ClientState.Joined, cyBack.State);
            Assert.Equal(0, cyBack.World!.FfaKillsOf(simAda.Id));

            // Kill 2 hits kill limit (2) -> Cy receives the 2nd PlayerDiedEvent (+1) AND authoritative Results (replaces with 2!).
            server.World.DamagePlayer(simBob, 200f, attacker: simAda);
            Pump(10, server, ada, bob, cyBack);
            Assert.Equal(RunPhase.Results, cyBack.World.Global.Phase);
            Assert.Equal(2, cyBack.World.FfaKillsOf(simAda.Id));
            Assert.Equal(0, cyBack.World.FfaKillsOf(simBob.Id));
        }

        [Theory]
        [InlineData(RunMode.Normal)]
        [InlineData(RunMode.Practice)]
        [InlineData(RunMode.Daily)]
        public void CoopModes_KeepWalletQuotaDownBannerAndTabInventoryUnchanged(RunMode mode)
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 59, Raids = false, StartingKits = false }, hub);
            var host = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            var feed = new EventFeed();
            host.EventReceived += e => feed.OnEvent(host.World!, e);

            Pump(10, server, host);
            if (mode == RunMode.Practice) Assert.NotEqual(0u, host.TogglePractice());
            else if (mode == RunMode.Daily) Assert.NotEqual(0u, host.ToggleDaily());
            Pump(15, server, host);
            Assert.NotEqual(0u, host.StartRun());
            Pump(10, server, host);
            Assert.NotEqual(0u, host.SetReady(true));
            Pump(10, server, host);

            var w = host.World!;
            Assert.Equal(mode, w.Global.Mode);
            Assert.Equal(RunPhase.Delivery, w.Global.Phase);
            Assert.False(HudText.IsFfaMatchPhase(w));
            Assert.Equal(HudText.Gold(w.Global.Wallet), HudText.Wallet(w.Global));
            Assert.NotEqual("", HudText.Quota(w.Global));
            Assert.NotEqual("", HudText.ShiftTally(w.Global));
            Assert.Equal(HudText.BuildCatalogBarHint, HudText.BuildCatalogBarHintFor(w));
            Assert.Equal(HudText.BuildCatalogKeys, HudText.BuildCatalogKeysFor(w));

            var simHost = server.World.GetPlayer(w.LocalId)!;
            server.World.DamagePlayer(simHost, 999f, (byte)Shared.Content.Enemy("barbarian").Index);
            Pump(6, server, host);
            Assert.StartsWith("DOWN   ·   back on your feet in ", HudText.Down(w));
            Assert.Contains("You went down to a Raider", feed.Entries.Select(e => e.Text));
            Assert.Equal(0, w.LocalFfaKills);
        }

        [Fact]
        public void FfaResults_HidesPostOfficeRankAndGold_WhileOtherPhasesStayUnchanged()
        {
            var content = LoadWithBalance(s => s
                .Replace("\"ffaCountdownSeconds\": 5", "\"ffaCountdownSeconds\": 1")
                .Replace("\"ffaKillLimit\": 20", "\"ffaKillLimit\": 1"));

            var profile = MetaProfile.Create("Alice");
            profile.RankXp = 120;
            string expectedRank = HudText.Rank(profile, HudText.RankXpPerRank(content));
            Assert.Equal("Postal Rank 1   ·   120 / 500 XP", expectedRank);

            // FFA: Post Office tracker hidden in Lobby/Prep/Delivery(whole)/Results (non-Results damaged unchanged);
            // Postal Rank tracker stays shown in Lobby and Generating, hidden in Prep/Delivery/Results;
            // gold readout stays hidden across all FFA phases (including Results).
            var ffaHub = new LoopbackHub();
            var ffaServer = new ServerRuntime(content, new SimSettings { Seed = 67, Raids = false, StartingKits = false, Generating = true }, ffaHub);
            var alice = new ClientRuntime(content, ffaHub.CreateClient(), "Alice");
            var bob = new ClientRuntime(content, ffaHub.CreateClient(), "Bob");
            bool bobDrawn = false;
            bob.WorldDrawn = () => bobDrawn;

            Pump(12, ffaServer, alice, bob);
            Assert.NotEqual(0u, alice.ToggleFfa());
            Pump(15, ffaServer, alice, bob);
            var aw = alice.World!;
            var bw = bob.World!;
            Assert.Equal(RunPhase.Lobby, aw.Global.Phase);
            Assert.Equal("", HudText.PostOfficeTracker(aw));
            Assert.Equal("", HudText.PostOfficeTracker(bw));
            Assert.Equal(expectedRank, HudText.RankTracker(aw, profile));
            Assert.Equal(expectedRank, HudText.RankTracker(bw, profile));
            Assert.Equal("", HudText.RankTracker(aw, null));
            Assert.Equal("", HudText.Wallet(aw.Global));
            Assert.Equal("", HudText.Wallet(bw.Global));
            Assert.False(RunModes.HasMailEconomy(aw.Global.Mode));

            // Generating: Rank tracker still shown as between runs; Post Office and gold hidden.
            Assert.NotEqual(0u, alice.StartRun());
            Pump(6, ffaServer, alice, bob);
            Assert.Equal(RunPhase.Generating, aw.Global.Phase);
            Assert.Equal("", HudText.PostOfficeTracker(aw));
            Assert.Equal(expectedRank, HudText.RankTracker(aw, profile));
            Assert.Equal("", HudText.Wallet(aw.Global));

            // Prep countdown: all three hidden.
            bobDrawn = true;
            Pump(8, ffaServer, alice, bob);
            Assert.Equal(RunPhase.Prep, aw.Global.Phase);
            Assert.Equal("", HudText.PostOfficeTracker(aw));
            Assert.Equal("", HudText.RankTracker(aw, profile));
            Assert.Equal("", HudText.Wallet(aw.Global));

            // Match Delivery: intact Post Office, Rank, and gold all hidden.
            Pump((int)SimConstants.SecondsToTicks(RunModes.FfaCountdownSeconds(content)) + 6, ffaServer, alice, bob);
            Assert.Equal(RunPhase.Delivery, aw.Global.Phase);
            Assert.Equal("", HudText.PostOfficeTracker(aw));
            Assert.Equal("", HudText.RankTracker(aw, profile));
            Assert.Equal("", HudText.Wallet(aw.Global));

            // Reaching FFA Results with intact Post Office (3000 / 3000 HP) hides all three on both host and guest.
            var simAlice = ffaServer.World.GetPlayer(aw.LocalId)!;
            var simBob = ffaServer.World.GetPlayer(bw.LocalId)!;
            ffaServer.World.DamagePlayer(simBob, 200f, attacker: simAlice);
            Pump(10, ffaServer, alice, bob);
            Assert.Equal(RunPhase.Results, aw.Global.Phase);
            Assert.Equal(RunPhase.Results, bw.Global.Phase);
            Assert.Equal((3000, 3000), (aw.PostOfficeHp, aw.PostOfficeMaxHp));
            Assert.Equal("", HudText.PostOfficeTracker(aw));
            Assert.Equal("", HudText.PostOfficeTracker(bw));
            Assert.Equal("", HudText.RankTracker(aw, profile));
            Assert.Equal("", HudText.RankTracker(bw, profile));
            Assert.Equal("", HudText.Wallet(aw.Global));
            Assert.Equal("", HudText.Wallet(bw.Global));
            Assert.False(RunModes.HasMailEconomy(aw.Global.Mode));
            Assert.False(RunModes.HasMailEconomy(bw.Global.Mode));

            // Back to FFA Lobby: Postal Rank tracker returns, gold stays hidden.
            Assert.NotEqual(0u, alice.PressGo());
            Pump(12, ffaServer, alice, bob);
            Assert.Equal(RunPhase.Lobby, aw.Global.Phase);
            Assert.Equal(expectedRank, HudText.RankTracker(aw, profile));
            Assert.Equal(expectedRank, HudText.RankTracker(bw, profile));
            Assert.Equal("", HudText.Wallet(aw.Global));

            // Match 2: non-Results phases in FFA still report damaged PO unchanged,
            // while FFA Results hides all three even if the Post Office was damaged.
            Assert.NotEqual(0u, alice.StartRun());
            Pump((int)SimConstants.SecondsToTicks(RunModes.FfaCountdownSeconds(content)) + 20, ffaServer, alice, bob);
            Assert.Equal(RunPhase.Delivery, aw.Global.Phase);
            ffaServer.World.DamagePostOffice(40f);
            Pump(4, ffaServer, alice, bob);
            Assert.Equal("Post Office   2960 / 3000 HP   ·   under attack", HudText.PostOfficeTracker(aw));
            Assert.Equal("", HudText.RankTracker(aw, profile));
            Assert.Equal("", HudText.Wallet(aw.Global));
            ffaServer.World.DamagePlayer(simBob, 200f, attacker: simAlice);
            Pump(10, ffaServer, alice, bob);
            Assert.Equal(RunPhase.Results, aw.Global.Phase);
            Assert.Equal("", HudText.PostOfficeTracker(aw));
            Assert.Equal("", HudText.PostOfficeTracker(bw));
            Assert.Equal("", HudText.RankTracker(aw, profile));
            Assert.Equal("", HudText.RankTracker(bw, profile));
            Assert.Equal("", HudText.Wallet(aw.Global));
            Assert.Equal("", HudText.Wallet(bw.Global));
        }

        [Theory]
        [InlineData(RunMode.Normal)]
        [InlineData(RunMode.Practice)]
        [InlineData(RunMode.Daily)]
        public void CoopResults_StillShowPostOfficeRankAndGold(RunMode mode)
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 71, Raids = false, StartingKits = false }, hub);
            var host = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada", PlaytestFlags.NoTimer);

            var profile = MetaProfile.Create("Ada");
            profile.RankXp = 120;
            string expectedRank = HudText.Rank(profile, HudText.RankXpPerRank(Shared.Content));

            Pump(12, server, host);
            if (mode == RunMode.Practice) Assert.NotEqual(0u, host.TogglePractice());
            else if (mode == RunMode.Daily) Assert.NotEqual(0u, host.ToggleDaily());
            Pump(15, server, host);

            var w = host.World!;
            Assert.Equal(mode, w.Global.Mode);
            Assert.Equal(RunPhase.Lobby, w.Global.Phase);
            Assert.Equal("", HudText.PostOfficeTracker(w));
            Assert.Equal(expectedRank, HudText.RankTracker(w, profile));
            Assert.Equal(HudText.Gold(w.Global.Wallet), HudText.Wallet(w.Global));
            Assert.True(RunModes.HasMailEconomy(w.Global.Mode));

            Assert.NotEqual(0u, host.StartRun());
            Pump(10, server, host);
            Assert.Equal(RunPhase.Prep, w.Global.Phase);
            Assert.Equal("", HudText.RankTracker(w, profile));
            Assert.Equal(HudText.Gold(w.Global.Wallet), HudText.Wallet(w.Global));

            Assert.NotEqual(0u, host.SetReady(true));
            Pump(10, server, host);
            Assert.Equal(RunPhase.Delivery, w.Global.Phase);
            Assert.Equal("", HudText.PostOfficeTracker(w));
            Assert.Equal("", HudText.RankTracker(w, profile));
            Assert.Equal(HudText.Gold(w.Global.Wallet), HudText.Wallet(w.Global));

            // End shift with missed quota (0 earned) -> Payday -> Results with intact Post Office.
            Assert.NotEqual(0u, host.PressGo());
            Pump(10, server, host);
            Assert.Equal(RunPhase.Payday, w.Global.Phase);
            Assert.Equal("", HudText.RankTracker(w, profile));
            Assert.Equal(HudText.Gold(w.Global.Wallet), HudText.Wallet(w.Global));

            Assert.NotEqual(0u, host.PressGo());
            Pump(10, server, host);
            Assert.Equal(RunPhase.Results, w.Global.Phase);
            Assert.Equal("Post Office   3000 / 3000 HP", HudText.PostOfficeTracker(w));
            Assert.Equal(expectedRank, HudText.RankTracker(w, profile));
            Assert.Equal("", HudText.RankTracker(w, null));
            Assert.Equal(HudText.Gold(w.Global.Wallet), HudText.Wallet(w.Global));
            Assert.NotEqual("", HudText.Wallet(w.Global));
            Assert.True(RunModes.HasMailEconomy(w.Global.Mode));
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
