using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Client.Meta;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Client-side endless mode coverage (Evan 2026-12-05, design choice 206):
    /// HUD shift/best formatting, TopCorner phase-width fit, MetaProfile.BestShift persistence and legacy save
    /// migration, Results NEW BEST! / no-Victory text, endless cosmetic achievements, and shift-1 raid tip.
    /// </summary>
    public class EndlessClientTests
    {
        private static ContentDb Content => Shared.Content;

        [Fact]
        public void MetaProfile_MigratesMissingBestShiftFromRecentRuns_AndRoundTripsBestShift()
        {
            // Legacy pre-endless profile: has stats.wins and recentRuns[].victory = true, NO stats.bestShift.
            const string legacyJson = """
            {
              "profileId": "local:legacy123",
              "displayName": "Ada",
              "rankXp": 2550,
              "stats": { "runs": 4, "wins": 2, "deliveries": 520, "misdeliveries": 7, "bestScore": 9800 },
              "recentRuns": [
                { "seedString": "1", "shiftsCompleted": 3, "victory": false, "score": 3100, "players": 1, "date": "2026-11-30" },
                { "seedString": "2", "shiftsCompleted": 5, "victory": true, "score": 9800, "players": 2, "date": "2026-12-01" }
              ]
            }
            """;
            var migrated = MetaProfile.FromJson(legacyJson);
            Assert.Equal(5, migrated.BestShift);
            Assert.Equal(2, migrated.Wins);
            Assert.True(migrated.RecentRuns[1].Victory);

            // Round-trip writes stats.bestShift explicitly and preserves wins/recentRuns.
            migrated.BestShift = 11;
            string saved = migrated.ToJson();
            Assert.Contains("\"bestShift\": 11", saved);
            var reloaded = MetaProfile.FromJson(saved);
            Assert.Equal(11, reloaded.BestShift);
            Assert.Equal(2, reloaded.Wins);

            // An explicit bestShift=0 in stats stays 0 (not overwritten by recentRuns).
            const string explicitZero = """
            {
              "profileId": "local:zero",
              "displayName": "Bo",
              "stats": { "runs": 1, "wins": 0, "bestShift": 0, "deliveries": 5, "misdeliveries": 0, "bestScore": 40 },
              "recentRuns": [ { "seedString": "1", "shiftsCompleted": 3, "victory": false, "score": 40, "players": 1, "date": "2026-12-05" } ]
            }
            """;
            Assert.Equal(0, MetaProfile.FromJson(explicitZero).BestShift);
        }

        [Fact]
        public void HudShiftAndPhase_ShowsEndlessShiftAndBest_AndPracticeDenominator()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Content, new SimSettings { Seed = 7, Raids = false, Draft = false }, hub);
            var client = new ClientRuntime(Content, hub.CreateClient(), "Ada", PlaytestFlags.None, startShift: 7);
            void Step(int ticks) { for (int i = 0; i < ticks; i++) { client.Tick(); server.Tick(); } }

            Step(10);
            Assert.NotEqual(0u, client.PressGo());
            Step(10);
            var world = client.World!;
            Assert.Equal((RunPhase.Prep, (byte)7), (world.Global.Phase, world.Global.Shift));
            Assert.StartsWith("Shift 7   PREP 01:", HudText.ShiftAndPhase(world));
            Assert.StartsWith("Shift 7 · best 9   PREP 01:", HudText.ShiftAndPhase(world, bestShift: 9));
            Assert.DoesNotContain(" / ", HudText.ShiftAndPhase(world, bestShift: 9));

            Assert.NotEqual(0u, client.PressGo());
            Step(10);
            Assert.StartsWith("Shift 7   DELIVERY 05:00", HudText.ShiftAndPhase(world));
            Assert.StartsWith("Shift 7 · best 9   DELIVERY 05:00", HudText.ShiftAndPhase(world, bestShift: 9));

            // Practice mode still shows the "/ 2" denominator.
            var pHub = new LoopbackHub();
            var pServer = new ServerRuntime(Content, new SimSettings { Seed = 1, Raids = false, Draft = false }, pHub);
            var pClient = new ClientRuntime(Content, pHub.CreateClient(), "Ada");
            void PStep(int ticks) { for (int i = 0; i < ticks; i++) { pClient.Tick(); pServer.Tick(); } }
            PStep(10);
            Assert.NotEqual(0u, pClient.TogglePractice());
            PStep(10);
            Assert.NotEqual(0u, pClient.PressGo());
            PStep(10);
            Assert.StartsWith("Shift 1 / 2   PREP", HudText.ShiftAndPhase(pClient.World!, bestShift: 9));
        }

        [Fact]
        public void ProfileTrackerAndResults_TrackBestShift_ShowNewBest_AndNeverShowArcadeVictory()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Content, new SimSettings { Seed = 7, Raids = false, Draft = false }, hub);
            var client = new ClientRuntime(Content, hub.CreateClient(), "Ada", PlaytestFlags.None, startShift: 5);
            var store = new MemoryProfileStore();
            var profile = MetaProfile.Create("Ada");
            profile.BestShift = 0;
            var tracker = new ProfileTracker(client, profile, store);
            void Step(int ticks) { for (int i = 0; i < ticks; i++) { client.Tick(); server.Tick(); } }

            Step(10);
            Assert.NotEqual(0u, client.PressGo()); // Lobby -> shift 5 Prep
            Step(10);
            Assert.NotEqual(0u, client.PressGo()); // Prep -> shift 5 Delivery
            Step(10);

            // Meet shift 5 quota so ShiftsCompleted = 1 (beats BestShift = 0).
            var sim = server.World;
            var host = sim.GetPlayer(client.World!.LocalId)!;
            var dest = sim.Map.Destinations[0];
            var item = new Sim.Mail.MailItem
            {
                Id = 777001, Kind = Content.MailKind("letter").Index, Address = dest.Address,
                Value = (ushort)sim.Run.Quota, SpawnShift = 5, DeadlineShift = 5,
            };
            Assert.True(sim.Give(host.Hotbar, ItemStack.OfMail(item)));
            host.Move.X = dest.MailboxX;
            host.Move.Z = dest.MailboxZ;
            Step(15);
            uint entry = host.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Mail).EntryId;
            sim.Submit(host.Id, SimRequest.Deliver(999, host.Hotbar.Id, entry, dest.Id));
            Step(5);
            sim.Run.PhaseEndTick = sim.Tick + 1;
            Step(10); // Payday of shift 5
            sim.Run.PhaseEndTick = sim.Tick + 1;
            Step(10); // Shift 6 Prep
            Assert.Equal((RunPhase.Prep, 6), (sim.Run.Phase, sim.Run.Shift));

            // Miss shift 6 quota -> Results (QuotaMissed on shift 6, 1 shift completed -> NEW BEST!).
            Assert.NotEqual(0u, client.PressGo());
            Step(10);
            sim.Run.PhaseEndTick = sim.Tick + 1;
            Step(10); // Payday of shift 6
            sim.Run.PhaseEndTick = sim.Tick + 1;
            Step(10); // Results

            var world = client.World!;
            Assert.Equal(RunPhase.Results, world.Global.Phase);
            Assert.Equal("RESULTS   RUN OVER", HudText.ShiftAndPhase(world, profile.BestShift));
            Assert.Equal(1, profile.BestShift);
            Assert.True(tracker.LastGain!.Value.NewBestShift);

            var lines = HudText.ResultsLines(world, world.Results!, profile, tracker.LastGain);
            Assert.Equal("RUN OVER — quota missed on shift 6", lines[0]);
            Assert.StartsWith("Shifts completed 1 (NEW BEST!)   ·   Score ", lines[3]);
            Assert.DoesNotContain(lines, l => l.Contains("VICTORY", StringComparison.Ordinal));

            // When a later run does NOT beat bestShift, Results shows "(best M)" instead of "(NEW BEST!)".
            var notBeaten = new ProfileGain { Xp = 5, RankBefore = 1, RankAfter = 1, BestShiftBefore = 9, BestShiftAfter = 9 };
            profile.BestShift = 9;
            Assert.Equal("Shifts completed 1 (best 9)", HudText.ShiftsLine(world, world.Results!, profile, notBeaten));
        }

        [Fact]
        public void EndlessCosmeticAchievements_UnlockAtFiveCompletedShifts_WithoutVictoryOutcome()
        {
            var profile = MetaProfile.Create("Ada");
            var fourShifts = new RunResults { Outcome = RunOutcome.QuotaMissed, ShiftsCompleted = 4, Deliveries = 80, Misdeliveries = 1 };
            Assert.Empty(Looks.Earned(fourShifts, RunMode.Normal, 0b111, profile));

            var fiveShifts = new RunResults { Outcome = RunOutcome.QuotaMissed, ShiftsCompleted = 5, Deliveries = 100, Misdeliveries = 1 };
            Assert.Equal(new[] { CosmeticDef.FirstVictory, CosmeticDef.StampedVictory }, Looks.Earned(fiveShifts, RunMode.Normal, 0b111, profile));
            Assert.Equal(new[] { CosmeticDef.FirstVictory }, Looks.Earned(fiveShifts, RunMode.Normal, 0b11, profile));
            Assert.Empty(Looks.Earned(fiveShifts, RunMode.Practice, 0b111, profile));
            Assert.Equal("completing 5 shifts", Looks.AchievementName(CosmeticDef.FirstVictory));
            Assert.Equal("completing 5 shifts with 3 stamps", Looks.AchievementName(CosmeticDef.StampedVictory));
        }

        [Fact]
        public void TopCornerPhaseFit_ShrinksLongEndlessPhaseLineToFitPlate()
        {
            // Simulated proportional font width: ~0.6 * size * chars.
            const string longPhase = "Shift 12 · best 15   DELIVERY 05:00 (stopped)";
            int size = TopCorner.PhaseFit(s => longPhase.Length * s * 0.55f, TopCorner.Width);
            Assert.InRange(size, TopCorner.PhaseMinSize, TopCorner.PhaseSize);
            Assert.True(size < TopCorner.PhaseSize, "long endless phase line should shrink below default 14 px");

            const string shortPhase = "Shift 7   DELIVERY 04:59";
            Assert.Equal(TopCorner.PhaseSize, TopCorner.PhaseFit(s => shortPhase.Length * s * 0.55f, TopCorner.Width));
        }

        [Fact]
        public void TipTracker_StillShowsRaidsTipInShiftOneOfEndlessMode()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Content, new SimSettings { Seed = 7, Raids = false, Draft = false }, hub);
            var client = new ClientRuntime(Content, hub.CreateClient(), "Ada");
            var profile = MetaProfile.Create("Ada");
            profile.TipsDone.AddRange(new[] { TipTracker.Intake, TipTracker.Address, TipTracker.Belt });
            var tracker = new ProfileTracker(client, profile, new MemoryProfileStore());
            var tips = new TipTracker(client, tracker, forced: false);
            void Step(int ticks) { for (int i = 0; i < ticks; i++) { client.Tick(); server.Tick(); } }

            Step(10);
            Assert.NotEqual(0u, client.PressGo()); // Lobby -> Prep
            Step(10);
            Assert.NotEqual(0u, client.PressGo()); // Prep -> Delivery shift 1
            Step(10);
            Assert.Equal(TipTracker.Raids, tips.Current);
        }
    }
}
