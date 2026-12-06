using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Evan's 2026-12-05 decision (design choice 213): endless Arcade runs (no shift-5 Victory; Practice keeps 2 shifts),
    /// formula-driven quota/waves/mail/clocks for shift N > 5, perk-pool exhaustion skipping Draft, and bounded endless XP.
    /// </summary>
    public class EndlessRunTests
    {
        private uint _nextRequest = 1;
        private const int Tps = SimConstants.TickRate;
        private static ContentDb Db => TestContent.Db;

        private OpResult Request(SimWorld world, Player p, SimRequest request)
        {
            world.Events.Clear();
            request.RequestId = _nextRequest++;
            world.Submit(p.Id, request);
            world.Step();
            return world.Events.OfType<RequestResultEvent>().Last(e => e.RequestId == request.RequestId).Result;
        }

        private static void RunUntil(SimWorld world, Func<bool> stop, int maxSeconds)
        {
            for (int i = 0; i < maxSeconds * Tps && !stop(); i++) world.Step();
            Assert.True(stop(), $"condition not met within {maxSeconds}s (phase={world.Run.Phase}, shift={world.Run.Shift})");
        }

        private void DeliverQuota(SimWorld world, Player p, int value)
        {
            var dest = world.Map.Destinations[0];
            var item = TestContent.Mail("letter", dest.Address, 900000 + _nextRequest, (byte)world.Run.Shift);
            item.Value = (ushort)Math.Min(ushort.MaxValue, value);
            Assert.True(world.Give(p.Hotbar, ItemStack.OfMail(item)));
            SimDriver.Teleport(p, dest.MailboxX, dest.MailboxZ);
            SimDriver.StepTicks(world, 15);
            uint entry = p.Hotbar.Entries.Last(e => e.Stack.Kind == StackKind.Mail).EntryId;
            Assert.Equal(OpResult.Ok, Request(world, p, SimRequest.Deliver(0, p.Hotbar.Id, entry, dest.Id)));
        }

        [Theory]
        [InlineData(1, 1, 600)]
        [InlineData(2, 1, 1100)]
        [InlineData(3, 1, 1800)]
        [InlineData(4, 1, 2700)]
        [InlineData(5, 1, 4000)]
        [InlineData(6, 1, 4800)]
        [InlineData(7, 1, 5760)]
        [InlineData(10, 1, 9953)]
        [InlineData(15, 1, 24768)]
        [InlineData(20, 1, 61631)]
        [InlineData(1, 4, 1477)]
        [InlineData(5, 4, 9849)]
        [InlineData(6, 4, 11819)]
        [InlineData(12, 4, 35292)]
        [InlineData(20, 4, 151753)]
        [InlineData(1, 8, 2318)]
        [InlineData(5, 8, 15455)]
        [InlineData(10, 8, 38456)]
        public void Quota_PreservesShiftsOneToFive_AndCompoundsByTwentyPercentBeyondFive(int shift, int players, int expected)
        {
            int actual = QuotaFormula.Quota(Db.Balance, shift, players);
            Assert.Equal(expected, actual);
            // Deterministic across calls.
            Assert.Equal(expected, QuotaFormula.Quota(Db.Balance, shift, players));
        }

        [Fact]
        public void Quota_IsStrictlyIncreasingAcrossShiftsOneToTwenty()
        {
            for (int players = 1; players <= 8; players++)
            {
                int prev = 0;
                for (int shift = 1; shift <= 20; shift++)
                {
                    int q = QuotaFormula.Quota(Db.Balance, shift, players);
                    Assert.True(q > prev, $"shift {shift} ({players}p): {q} <= {prev}");
                    prev = q;
                }
            }
        }

        [Fact]
        public void WaveBudget_PreservesShiftsOneToFive_AndScalesFifteenPercentBeyondFive()
        {
            var waves = Db.Waves;
            Assert.Equal(0, waves.BudgetFor(1));
            Assert.Equal(120, waves.BudgetFor(2));
            Assert.Equal(150, waves.BudgetFor(3));
            Assert.Equal(250, waves.BudgetFor(4));
            Assert.Equal(360, waves.BudgetFor(5));
            Assert.Equal(414, waves.BudgetFor(6));
            Assert.Equal(476, waves.BudgetFor(7));
            Assert.Equal(723, waves.BudgetFor(10));
            Assert.Equal(1454, waves.BudgetFor(15));
            Assert.Equal(2924, waves.BudgetFor(20));
            // Extremely late shifts stay capped at budgetCap (10000).
            Assert.Equal(10000, waves.BudgetFor(60));
            // Shift 6+ reuses shift 5's enemy weights, Tank cap, and leads.
            Assert.Equal(waves.WeightsFor(5), waves.WeightsFor(6));
            Assert.Equal(waves.MaxFor(5, Db.Enemy("tank")), waves.MaxFor(10, Db.Enemy("tank")));
            Assert.Equal(waves.LeadsFor(5), waves.LeadsFor(10));
        }

        [Fact]
        public void ShiftFiveMet_ContinuesToShiftSix_WithMailClockForecastAndRaid_ThenMissedQuotaEndsRun()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, MapId = "small_island", Raids = true, Draft = true });
            var host = world.AddPlayer("host")!;
            host.MaxHp = host.Hp = 100000f;
            world.SetPlaytest(host, PlaytestFlags.None, 5);
            Assert.Equal(0, world.ShiftCount);

            Assert.Equal(OpResult.Ok, Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal((RunPhase.Prep, 5), (world.Run.Phase, world.Run.Shift));
            Assert.Equal(OpResult.Ok, Request(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal((RunPhase.Delivery, 5), (world.Run.Phase, world.Run.Shift));
            DeliverQuota(world, host, world.Run.Quota);

            // Finish shift 5 Delivery -> Payday (quota met) -> Draft -> shift 6 Prep (NEVER Victory).
            world.Run.PhaseEndTick = world.Tick + 1;
            RunUntil(world, () => world.Run.Phase == RunPhase.Payday, 2);
            Assert.True(world.Run.LastSummary!.QuotaMet);
            Assert.Equal(6, world.LastMailForecast!.Shift);
            Assert.NotEmpty(world.LastMailForecast.Counts);

            world.Run.PhaseEndTick = world.Tick + 1;
            RunUntil(world, () => world.Run.Phase == RunPhase.Draft, 2);
            Assert.Equal(OpResult.Ok, Request(world, host, SimRequest.PickPerk(0, 0)));
            RunUntil(world, () => world.Run.Phase == RunPhase.Prep, 2);

            // Shift 6: quota 4800, 90 s prep, 300 s delivery, non-zero mail spawned, raid scheduled.
            Assert.Equal(6, world.Run.Shift);
            Assert.Equal(4800, world.Run.Quota);
            Assert.Equal(90u * Tps, world.Run.PhaseEndTick - world.Run.PhaseStartTick);

            uint mailBefore = world.Spawner.MailSpawnedTotal;
            Assert.Equal(OpResult.Ok, Request(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal((RunPhase.Delivery, 6), (world.Run.Phase, world.Run.Shift));
            Assert.Equal(300u * Tps, world.Run.PhaseEndTick - world.Run.PhaseStartTick);
            Assert.True(world.RaidStartTick > world.Tick, "shift 6 must schedule a raid");

            // Step 20 seconds: shift 6 spawns mail (falling back to shift 5's mature mix).
            SimDriver.StepTicks(world, 20 * Tps);
            Assert.True(world.Spawner.MailSpawnedTotal > mailBefore, "shift 6 spawned no mail");

            // Miss quota on shift 6 -> RunOver (QuotaMissed), ShiftsCompleted == 1 (only shift 5 met).
            world.Run.PhaseEndTick = world.Tick + 1;
            RunUntil(world, () => world.Run.Phase == RunPhase.Payday, 2);
            Assert.False(world.Run.LastSummary!.QuotaMet);
            world.Run.PhaseEndTick = world.Tick + 1;
            RunUntil(world, () => world.Run.Phase == RunPhase.Results, 2);
            Assert.Equal(RunOutcome.QuotaMissed, world.Run.Outcome);
            Assert.Equal((byte)1, world.Run.Results!.ShiftsCompleted);
            Assert.Equal((byte)5, world.Run.Results.FirstShift);
            Assert.Equal((byte)6, world.Run.Results.LastShift);
        }

        [Fact]
        public void ShiftSixFinalePulse_AlwaysIncludesAMega()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 11, Draft = false });
            var host = world.AddPlayer("host")!;
            host.MaxHp = host.Hp = 100000f;
            world.SetPlaytest(host, PlaytestFlags.NoTimer | PlaytestFlags.NoQuota | PlaytestFlags.RaidNow, 6);
            Assert.Equal(OpResult.Ok, Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(OpResult.Ok, Request(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal(6, world.Run.Shift);

            int megas = 0;
            for (int t = 0; t < 120 * Tps && world.RaidPulsesSpawned < Db.Waves.Pulses && world.Run.Phase == RunPhase.Delivery; t++)
            {
                world.Events.Clear();
                world.Step();
                megas += world.Events.OfType<MegaSightedEvent>().Count();
            }
            Assert.Equal(Db.Waves.Pulses, world.RaidPulsesSpawned);
            Assert.True(megas >= 1, "shift 6 pulse 6 must guarantee at least one Mega");
        }

        [Fact]
        public void PerkPoolExhaustion_SkipsDraftCleanlyIntoNextPrep()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 3, Raids = false, Draft = true });
            var host = world.AddPlayer("host")!;
            world.SetPlaytest(host, PlaytestFlags.NoQuota, 6);
            Assert.Equal(OpResult.Ok, Request(world, host, SimRequest.StartRun(0)));
            // Exhaust every eligible perk for host (re-looping once team perks are exhausted and the personal cap lifts).
            bool granted;
            do
            {
                granted = false;
                foreach (var perk in Db.Perks)
                    while (world.CanTake(host, perk) == OpResult.Ok)
                    {
                        Assert.Equal(OpResult.Ok, world.GrantPerk(host, perk));
                        granted = true;
                    }
            } while (granted);
            Assert.Equal(OpResult.Ok, Request(world, host, SimRequest.SetReady(0, true)));
            world.Run.PhaseEndTick = world.Tick + 1;
            RunUntil(world, () => world.Run.Phase == RunPhase.Payday, 2);
            world.Events.Clear();
            world.Run.PhaseEndTick = world.Tick + 1;
            RunUntil(world, () => world.Run.Phase == RunPhase.Prep, 2);
            Assert.Equal(7, world.Run.Shift);
            Assert.Empty(world.Events.OfType<DraftOfferEvent>());
        }

        [Theory]
        [InlineData(0, 1, 1, 5)]       // shift 1 fail, 1 delivery -> 5 XP
        [InlineData(5, 400, 1, 2550)]  // shift 5 checkpoint -> 500 + 50 milestone + 2000 = 2550 (~5 ranks)
        [InlineData(5, 5, 1, 575)]     // shift 5 met, 5 deliveries -> 500 + 50 + 25 = 575
        [InlineData(6, 0, 1, 605)]     // shift 6 -> 500 + 50 (diminishing) + 50 (1 milestone) + 5 (min 1 share)
        [InlineData(10, 400, 1, 2850)] // shift 10 -> 500 + 250 + 100 (2 milestones) + 2000
        [InlineData(15, 2000, 1, 3150)] // shift 15 -> 500 + 500 + 150 + 2000 (delivery capped at 2000)
        [InlineData(50, 5000, 1, 4000)] // very deep run capped at xpMaxBase = 4000
        public void EndlessXp_UsesDiminishingShiftXp_MilestonesAndCaps(int shiftsCompleted, int deliveries, int players, int expected)
        {
            Assert.Equal(expected, ShiftSchedule.Xp(Db.Balance, shiftsCompleted, deliveries, players));
            Assert.Equal(expected, QuotaFormula.Xp(Db.Balance, shiftsCompleted, deliveries, players));
        }

        [Fact]
        public void MegaChance_ScalesPerShiftAndCapsAtFiftyPercent()
        {
            Assert.Equal(0.05 + 0.02 * 2, ShiftSchedule.MegaChance(Db.Waves, 2), 6);
            Assert.Equal(0.05 + 0.02 * 5, ShiftSchedule.MegaChance(Db.Waves, 5), 6);
            Assert.Equal(0.50, ShiftSchedule.MegaChance(Db.Waves, 30), 6);
            Assert.False(ShiftSchedule.GuaranteesMegaOnFinale(Db.Waves, 4));
            Assert.True(ShiftSchedule.GuaranteesMegaOnFinale(Db.Waves, 5));
            Assert.True(ShiftSchedule.GuaranteesMegaOnFinale(Db.Waves, 12));
        }

        [Fact]
        public void ExtendedForecast_WorksAtShiftFivePaydayInEndless_AndRefusesAtPracticeShiftTwoPayday()
        {
            var forecast = Db.ShopItem("forecast");
            Assert.Equal(OpResult.Ok, ShopRules.ServiceCheck(forecast, RunPhase.Payday, 5, RunModes.ShiftCount(Db, RunMode.Normal), 3000, 3000));
            Assert.Equal(OpResult.WrongPhase, ShopRules.ServiceCheck(forecast, RunPhase.Payday, 2, RunModes.ShiftCount(Db, RunMode.Practice), 3000, 3000));
        }

        [Theory]
        [InlineData("wall_wood", "log:2")]
        [InlineData("chest", "log:3")]
        [InlineData("wall_stone", "stone:3")]
        [InlineData("spike_strip", "iron_ingot:1")]
        [InlineData("gate", "log:3,iron_ingot:1")]
        [InlineData("alarm_post", "log:1,iron_ingot:1")]
        [InlineData("belt_mk1", "plank:1,iron_ingot:1")]
        [InlineData("splitter", "iron_ingot:1,plank:1")]
        [InlineData("merger", "iron_ingot:1,plank:1")]
        [InlineData("belt_mk2", "plank:1,iron_ingot:2")]
        [InlineData("belt_mk1_ramp", "plank:3,iron_ingot:1")]
        [InlineData("belt_mk1_elevated", "plank:2,iron_ingot:1")]
        [InlineData("address_sorter_mk1", "iron_ingot:3,stone:4")]
        [InlineData("inserter", "iron_ingot:1,plank:1")]
        [InlineData("inserter_long", "iron_ingot:2,plank:1")]
        [InlineData("depot", "stone:5,iron_ingot:3")]
        [InlineData("vehicle_depot", "plank:8,stone:5,iron_ingot:3")]
        [InlineData("pipe", "iron_ingot:1,glass:1")]
        [InlineData("pipe_underground", "iron_ingot:1,glass:2")]
        [InlineData("pipe_junction", "iron_ingot:1,glass:1")]
        [InlineData("pipe_inlet", "iron_ingot:2,glass:1")]
        [InlineData("pipe_outlet", "iron_ingot:1")]
        [InlineData("pier", "log:4")]
        [InlineData("rowboat_build", "log:5,rope:1")]
        [InlineData("small_port", "plank:11,stone:7,iron_ingot:4")]
        [InlineData("oil_pump", "iron_ingot:4,glass:1")]
        [InlineData("turret", "iron_ingot:4,stone:1")]
        public void BuildRecipes_ReflectThirtyThreePercentCostCut_MinOneAndTierOrdered(string buildingId, string expected)
        {
            var recipe = Db.Building(buildingId).Recipe!;
            string actual = string.Join(",", recipe.Inputs.Select(i => $"{i.Item.Id}:{i.Count}"));
            Assert.Equal(expected, actual);
            Assert.All(recipe.Inputs, i => Assert.True(i.Count >= 1));
        }
    }
}
