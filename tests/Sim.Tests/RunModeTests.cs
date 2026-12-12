using System;
using System.Linq;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// The practice run (doc 09 §6: a fixed seed, two shifts, no raid, no XP) and the Daily Seed (doc 01 §5.3: the UTC
    /// date hashed, a fixed stamp set), both chosen by the host in the Lobby (design choice 165).
    /// </summary>
    public class RunModeTests
    {
        private const int Tps = 30;
        private static ContentDb Db => TestContent.Db;
        private static readonly DateTime Today = new DateTime(2026, 11, 27, 23, 30, 0, DateTimeKind.Utc);
        private uint _nextMailId = 960000;

        private static SimWorld NewWorld(DateTime? now = null) =>
            new SimWorld(Db, new SimSettings { Seed = 7, Raids = true, RunEvents = true, UtcNow = () => now ?? Today });

        private static byte Mask(params string[] ids) => (byte)ids.Aggregate(0, (m, id) => m | 1 << Db.Stamp(id).Index);

        /// <summary>Plays the shift at hand to its quota and through its Payday.</summary>
        private void PlayShift(SimWorld world, Player carrier, Action eachTick)
        {
            if (world.Run.Phase == RunPhase.Prep) Assert.Equal(OpResult.Ok, SimDriver.Request(world, carrier, SimRequest.SetReady(0, true), keepEvents: true));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            var home = world.Map.Destinations[0];
            var item = TestContent.Mail("letter", home.Address, _nextMailId++, world.Run.Shift);
            item.Value = (ushort)world.Run.Quota;
            Assert.True(world.Give(carrier.Hotbar, ItemStack.OfMail(item)));
            SimDriver.Teleport(carrier, home.MailboxX, home.MailboxZ);
            SimDriver.StepTicks(world, 15);
            var entry = carrier.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Mail);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, carrier, SimRequest.Deliver(0, carrier.Hotbar.Id, entry.EntryId, home.Id), keepEvents: true));
            SimDriver.RunUntil(world, () => world.Run.Phase == RunPhase.Payday, 400, eachTick);
            SimDriver.RunUntil(world, () => world.Run.Phase != RunPhase.Payday, 30, eachTick);
        }

        [Fact]
        public void Practice_IsTheTestStreetFromItsSeed_TwoShifts_NoRaid_NoXp()
        {
            var world = NewWorld();
            var host = world.AddPlayer("host")!;
            host.MaxHp = host.Hp = 100000f;
            world.SetStamps(Mask("cursed_mail", "rush_hour"));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 1, 99, RunMode.Practice), keepEvents: true));
            Assert.Equal((RunMode.Practice, "test_street", (uint)Db.Balance.GetInt("practiceSeed"), (byte)0),
                (world.Run.Mode, world.Map.Id, world.Settings.Seed, world.Stamps));
            Assert.Equal(RunMode.Practice, world.GetGlobalState().Mode);
            Assert.Equal(2, world.ShiftCount);
            // No stamps go on a practice run.
            Assert.Equal(OpResult.NotAllowed, SimDriver.Request(world, host, SimRequest.SetStamps(0, Mask("rush_hour")), keepEvents: true));

            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            bool raid = false;
            void Watch() => raid |= world.Raid != RaidState.None || world.LiveEvents != 0;
            PlayShift(world, host, Watch);
            Assert.Equal((RunPhase.Prep, 2), (world.Run.Phase, world.Run.Shift));
            PlayShift(world, host, Watch);
            Assert.False(raid, "a raid or a run event came in practice");
            Assert.Equal((RunPhase.Results, RunOutcome.Victory), (world.Run.Phase, world.Run.Outcome));
            Assert.Equal(0, world.Run.Results!.Players.Single().Xp);
            // Back in the Lobby the next run is a practice run again, until the host chooses otherwise.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.ContinueRun(0), keepEvents: true));
            Assert.Equal(RunMode.Practice, world.Run.Mode);
        }

        [Fact]
        public void ANormalRun_IsEndless()
        {
            var world = NewWorld();
            var host = world.AddPlayer("host")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            PlayShift(world, host, () => { });
            Assert.Equal(RunModes.Endless, world.ShiftCount);
            Assert.True(world.IsEndless);
            Assert.Equal((RunPhase.Prep, 2), (world.Run.Phase, world.Run.Shift));
        }

        [Fact]
        public void AnotherWorldOrSeed_LeavesPractice_AndOnlyTheHostChooses()
        {
            var world = NewWorld();
            var host = world.AddPlayer("host")!;
            var guest = world.AddPlayer("guest")!;
            Assert.Equal(OpResult.NotHost, SimDriver.Request(world, guest, SimRequest.SetWorld(0, 0, 0, RunMode.Practice), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 0, RunMode.Practice), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 1234), keepEvents: true));
            Assert.Equal((RunMode.Normal, 1234u), (world.Run.Mode, world.Settings.Seed));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetStamps(0, Mask("rush_hour")), keepEvents: true));
            Assert.Equal(OpResult.BadRequest, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 0, (RunMode)9), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal(OpResult.WrongPhase, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 0, RunMode.Practice), keepEvents: true));
        }

        [Fact]
        public void TheDailySeed_IsTheUtcDatesHash_OnTheSmallIsland_WithTheDailyStamps()
        {
            var a = NewWorld();
            var ah = a.AddPlayer("host")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(a, ah, SimRequest.SetWorld(0, 0, 55, RunMode.Daily), keepEvents: true));
            ushort day = RunModes.Day(Today);
            Assert.Equal("2026-11-27", RunModes.DayText(day));
            Assert.Equal((RunMode.Daily, WorldGenerator.SmallIsland, RunModes.DailySeed(day), Mask("rush_hour", "heavy_load"), day),
                (a.Run.Mode, a.Map.Id, a.Settings.Seed, a.Stamps, a.Run.DailyDay));
            Assert.Equal(day, a.GetGlobalState().DailyDay);
            // The stamps are the day's whatever the host's rank, and stay so.
            Assert.Equal(OpResult.NotAllowed, SimDriver.Request(a, ah, SimRequest.SetStamps(0, 0), keepEvents: true));

            // Somebody else on the same UTC day (later, elsewhere) gets the same; the next day another.
            var b = NewWorld(Today.AddMinutes(-60 * 23));
            var bh = b.AddPlayer("host")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(b, bh, SimRequest.SetWorld(0, 0, 0, RunMode.Daily), keepEvents: true));
            Assert.Equal(a.Settings.Seed, b.Settings.Seed);
            Assert.Equal(a.Map.MapHash, b.Map.MapHash);
            Assert.NotEqual(RunModes.DailySeed(day), RunModes.DailySeed((ushort)(day + 1)));
            Assert.Equal(RunModes.Endless, a.ShiftCount);

            // A new seed is a run of the host's own again: the day's stamps come off.
            Assert.Equal(OpResult.Ok, SimDriver.Request(a, ah, SimRequest.SetWorld(0, 1, 77), keepEvents: true));
            Assert.Equal((RunMode.Normal, (byte)0, (ushort)0), (a.Run.Mode, a.Stamps, a.Run.DailyDay));
        }

        [Fact]
        public void EveryStampHasItsOwnCode_AndTheDailyStampsAreTierOne()
        {
            Assert.Equal(new[] { "CM", "RH", "HL", "DR", "NR", "PA", "MM", "SC" }, Db.Stamps.Select(s => s.Code));
            Assert.All(Db.Stamps.Where(s => s.Daily), s => Assert.Equal(1, s.Tier));
            Assert.Equal(Mask("rush_hour", "heavy_load"), RunModes.DailyStamps(Db));
        }

        [Theory]
        [InlineData("test_street", 1u, 0, "PM1-TEST-00000001")]
        [InlineData("small_island", 0x7F3A9C21u, 0b1001, "PM1-SMALL-7F3A9C21-CM.DR")]
        [InlineData("small_island", 0xABCu, 0b0110, "PM1-SMALL-00000ABC-RH.HL")]
        public void TheSeedString_IsWrittenAsDoc01Says_AndReadsBack(string mapId, uint seed, int stamps, string text)
        {
            Assert.Equal(text, SeedStrings.Format(Db, mapId, seed, stamps));
            Assert.True(SeedStrings.TryParse(Db, "  " + text.ToLowerInvariant() + "\n", out int choice, out uint back, out byte mask, out string error), error);
            Assert.Equal((mapId, seed, (byte)stamps), (SimWorld.WorldChoices[choice], back, mask));
        }

        [Theory]
        [InlineData("", "not a seed string")]
        [InlineData("hello", "not a seed string")]
        [InlineData("PM2-TEST-00000001", "not a seed string")]
        [InlineData("PM1-HUGE-00000001", "no world 'HUGE'")]
        [InlineData("PM1-SMALL-XYZ", "'XYZ' is no seed")]
        [InlineData("PM1-SMALL-123456789", "'123456789' is no seed")]
        [InlineData("PM1-SMALL-00000000", "'00000000' is no seed")]
        [InlineData("PM1-SMALL-0000002A-CM.ZZ", "no stamp 'ZZ'")]
        [InlineData("PM1-SMALL-0000002A-CM.CM", "no stamp 'CM'")]
        [InlineData("PM1-SMALL-0000002A-CM-DR", "not a seed string")]
        public void ASeedStringThatIsNone_SaysWhatIsWrong(string text, string want)
        {
            Assert.False(SeedStrings.TryParse(Db, text, out _, out _, out _, out string error));
            Assert.StartsWith(want, error);
        }

        [Fact]
        public void Ffa_LobbySelection_IsHostOnly_LobbyOnly_UsesSmallIslandAndSeed_AndNormalLeavesIt()
        {
            var world = NewWorld();
            var host = world.AddPlayer("host")!;
            var guest = world.AddPlayer("guest")!;
            world.SetStamps(Mask("rush_hour"));

            // Non-host is rejected.
            Assert.Equal(OpResult.NotHost, SimDriver.Request(world, guest, SimRequest.SetWorld(0, 0, 0, RunMode.Ffa), keepEvents: true));
            Assert.Equal(RunMode.Normal, world.Run.Mode);

            // Host toggles FFA with seed 0 -> keeps current Settings.Seed (7), Small Island, stamps 0, DailyDay 0.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 0, RunMode.Ffa), keepEvents: true));
            Assert.Equal((RunMode.Ffa, WorldGenerator.SmallIsland, 7u, (byte)0, (ushort)0),
                (world.Run.Mode, world.Map.Id, world.Settings.Seed, world.Stamps, world.Run.DailyDay));
            Assert.Equal(RunMode.Ffa, world.GetGlobalState().Mode);
            Assert.Equal(1, world.ShiftCount);
            Assert.False(world.IsEndless);
            Assert.True(RunModes.IsFfa(RunMode.Ffa));
            Assert.False(RunModes.HasMailEconomy(RunMode.Ffa));
            Assert.False(RunModes.HasRaids(RunMode.Ffa));
            Assert.False(RunModes.HasRunEvents(RunMode.Ffa));
            Assert.False(RunModes.AwardsXp(RunMode.Ffa));
            Assert.Equal(5.0, RunModes.FfaCountdownSeconds(Db));
            Assert.Equal(480.0, RunModes.FfaMatchSeconds(Db));

            // Stamps are disallowed in FFA.
            Assert.Equal(OpResult.NotAllowed, SimDriver.Request(world, host, SimRequest.SetStamps(0, Mask("rush_hour")), keepEvents: true));

            // Nonzero seed in FFA request sets that seed on Small Island.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 4242u, RunMode.Ffa), keepEvents: true));
            Assert.Equal((RunMode.Ffa, WorldGenerator.SmallIsland, 4242u, (byte)0, (ushort)0),
                (world.Run.Mode, world.Map.Id, world.Settings.Seed, world.Stamps, world.Run.DailyDay));

            // Picking a Normal world/seed leaves FFA and re-enables stamps.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 99u), keepEvents: true));
            Assert.Equal((RunMode.Normal, "test_street", 99u), (world.Run.Mode, world.Map.Id, world.Settings.Seed));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetStamps(0, Mask("rush_hour")), keepEvents: true));

            // Re-enter FFA, verify non-host StartRun rejected, host StartRun works, and SetWorld rejected out of Lobby.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 0, RunMode.Ffa), keepEvents: true));
            Assert.Equal(OpResult.NotHost, SimDriver.Request(world, guest, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal(OpResult.WrongPhase, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 0, RunMode.Ffa), keepEvents: true));
            Assert.Equal(OpResult.WrongPhase, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 12u), keepEvents: true));
        }

        [Fact]
        public void Ffa_Lifecycle_GeneratingToCountdownToMatchToResults_NoMailRaidQuotaPaydayOrXp()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 11, Generating = true, Raids = true, RunEvents = true, UtcNow = () => Today });
            var host = world.AddPlayer("host")!;
            // Even with RaidNow and StartShift=3 playtest flags, FFA stays single-match with no raid.
            world.SetPlaytest(host, PlaytestFlags.RaidNow, startShift: 3, startWallet: 500);

            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 77u, RunMode.Ffa), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal((RunPhase.Generating, 1, 0), (world.Run.Phase, world.Run.Shift, world.Economy.Wallet));

            // Client reports world drawn -> transitions to 5 s countdown (reusing RunPhase.Prep).
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.WorldDrawn(0), keepEvents: true));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            Assert.Equal(world.Tick + SimConstants.SecondsToTicks(RunModes.FfaCountdownSeconds(Db)), world.Run.PhaseEndTick);
            Assert.Equal(0, world.Run.Quota);
            Assert.Null(world.LastForecast);
            Assert.Null(world.LastMailForecast);
            Assert.Empty(world.ShopSpecials);
            // Fixed countdown cannot be skipped by SetReady.
            Assert.Equal(OpResult.WrongPhase, SimDriver.Request(world, host, SimRequest.SetReady(0, true), keepEvents: true));

            // Step through remaining 5 s countdown into 480 s match (reusing RunPhase.Delivery).
            int remainingCountdown = (int)(world.Run.PhaseEndTick - world.Tick);
            Assert.True(remainingCountdown > 0);
            SimDriver.StepTicks(world, remainingCountdown - 1);
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            SimDriver.StepTicks(world, 1);
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            uint matchTicks = SimConstants.SecondsToTicks(RunModes.FfaMatchSeconds(Db));
            Assert.Equal(world.Tick + matchTicks, world.Run.PhaseEndTick);
            Assert.Equal(0, world.Run.Quota);
            Assert.Equal(0u, world.RaidStartTick);

            // Run the entire 480 s match tick by tick: no mail, no raid, no run events, never Payday.
            bool sawPayday = false, sawRaid = false, sawEvent = false;
            for (int t = 0; t < (int)matchTicks; t++)
            {
                world.Step();
                world.Events.Clear();
                sawPayday |= world.Run.Phase == RunPhase.Payday;
                sawRaid |= world.Raid != RaidState.None || world.EnemiesSpawnedTotal > 0;
                sawEvent |= world.LiveEvents != 0;
            }
            Assert.False(sawPayday, "FFA must never enter Payday");
            Assert.False(sawRaid, "FFA must never schedule or spawn raids");
            Assert.False(sawEvent, "FFA must never fire random run events");
            Assert.Equal(0u, world.Spawner.MailSpawnedTotal);
            Assert.Equal(0, world.Intake.EntryCount);
            Assert.Null(world.Run.LastSummary);

            // Match clock ended -> straight to Results with 0 XP.
            Assert.Equal(RunPhase.Results, world.Run.Phase);
            Assert.NotNull(world.Run.Results);
            Assert.Equal(0, world.Run.Results!.Players.Single().Xp);

            // ContinueRun returns to Lobby preserving FFA mode.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.ContinueRun(0), keepEvents: true));
            Assert.Equal((RunPhase.Lobby, RunMode.Ffa), (world.Run.Phase, world.Run.Mode));
            Assert.Null(world.Run.Results);
        }

        [Fact]
        public void Ffa_RestartFromAnyPhase_LeavesWorldReusableForSecondFfaAndNormalRun()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 21, Generating = true, Raids = true, RunEvents = true, UtcNow = () => Today });
            var host = world.AddPlayer("host")!;
            host.MaxHp = host.Hp = 100000f;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 55u, RunMode.Ffa), keepEvents: true));

            // Restart from Generating.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal(RunPhase.Generating, world.Run.Phase);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RestartRun(0), keepEvents: true));
            Assert.Equal((RunPhase.Lobby, RunMode.Ffa), (world.Run.Phase, world.Run.Mode));

            // Restart from countdown (Prep).
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.WorldDrawn(0), keepEvents: true));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RestartRun(0), keepEvents: true));
            Assert.Equal((RunPhase.Lobby, RunMode.Ffa), (world.Run.Phase, world.Run.Mode));

            // Restart from match (Delivery).
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.WorldDrawn(0), keepEvents: true));
            SimDriver.RunUntil(world, () => world.Run.Phase == RunPhase.Delivery, 10);
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RestartRun(0), keepEvents: true));
            Assert.Equal((RunPhase.Lobby, RunMode.Ffa), (world.Run.Phase, world.Run.Mode));

            // Second FFA run starts cleanly and transitions through countdown into match.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.WorldDrawn(0), keepEvents: true));
            SimDriver.RunUntil(world, () => world.Run.Phase == RunPhase.Delivery, 10);
            Assert.Equal((RunPhase.Delivery, 0, 0u), (world.Run.Phase, world.Run.Quota, world.Spawner.MailSpawnedTotal));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RestartRun(0), keepEvents: true));

            // Switch back to Normal and confirm a full Normal shift still spawns mail, checks quota, and reaches Payday -> shift 2.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 77u), keepEvents: true));
            Assert.Equal((RunMode.Normal, "test_street"), (world.Run.Mode, world.Map.Id));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.WorldDrawn(0), keepEvents: true));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            Assert.True(world.Run.Quota > 0);
            Assert.NotNull(world.LastMailForecast);
            PlayShift(world, host, () => { });
            Assert.True(world.Spawner.MailSpawnedTotal > 0);
            Assert.Equal((RunPhase.Prep, 2), (world.Run.Phase, world.Run.Shift));
        }

        [Fact]
        public void Practice_SetPlaytestStartShiftAboveTwo_HonoursShiftInGeneratingAndPrep_WhileFfaCapsAtOne()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, Generating = true, Raids = true, RunEvents = true, UtcNow = () => Today });
            var host = world.AddPlayer("host")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 0, RunMode.Practice), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal((RunPhase.Generating, 1), (world.Run.Phase, world.Run.Shift));

            // During Generating, Practice honours player.PlaytestShift directly (past its 2-shift count), as before FFA.
            world.SetPlaytest(host, PlaytestFlags.None, startShift: 4);
            Assert.Equal((RunPhase.Generating, 4), (world.Run.Phase, world.Run.Shift));

            // Transition to Prep keeps shift 4; SetPlaytest during Prep raises it further and re-runs BeginPrep.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.WorldDrawn(0), keepEvents: true));
            Assert.Equal((RunPhase.Prep, 4), (world.Run.Phase, world.Run.Shift));
            world.SetPlaytest(host, PlaytestFlags.None, startShift: 5);
            Assert.Equal((RunPhase.Prep, 5), (world.Run.Phase, world.Run.Shift));
            Assert.Equal(ShiftSchedule.Quota(Db.Balance, 5, 1), world.Run.Quota);

            // In FFA, SetPlaytest during Generating or Prep still caps at 1.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RestartRun(0), keepEvents: true));
            world.SetPlaytest(host, PlaytestFlags.None, startShift: 0);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 0, RunMode.Ffa), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal((RunPhase.Generating, 1), (world.Run.Phase, world.Run.Shift));
            world.SetPlaytest(host, PlaytestFlags.None, startShift: 5);
            Assert.Equal((RunPhase.Generating, 1), (world.Run.Phase, world.Run.Shift));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.WorldDrawn(0), keepEvents: true));
            Assert.Equal((RunPhase.Prep, 1), (world.Run.Phase, world.Run.Shift));
            world.SetPlaytest(host, PlaytestFlags.None, startShift: 6);
            Assert.Equal((RunPhase.Prep, 1), (world.Run.Phase, world.Run.Shift));
        }

        [Fact]
        public void RaidFloor_WalksRaidersInDuringPracticeDelivery_ButNotDuringFfaDelivery()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, Raids = true, RaidersAlive = 5, UtcNow = () => Today });
            var host = world.AddPlayer("host")!;
            host.MaxHp = host.Hp = 100000f;

            // Practice Delivery keeps the --playtest-raiders floor active.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 0, RunMode.Practice), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true), keepEvents: true));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            SimDriver.StepTicks(world, 15);
            Assert.Equal(5, world.Enemies.Count);

            // FFA Delivery skips the raid floor even when Settings.RaidersAlive > 0.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RestartRun(0), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, 0, RunMode.Ffa), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            SimDriver.RunUntil(world, () => world.Run.Phase == RunPhase.Delivery, 10);
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            int spawnedBeforeFfa = world.EnemiesSpawnedTotal;
            SimDriver.StepTicks(world, 15);
            Assert.Empty(world.Enemies);
            Assert.Equal(spawnedBeforeFfa, world.EnemiesSpawnedTotal);
        }
    }
}
