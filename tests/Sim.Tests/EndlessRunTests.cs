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
    /// Evan's 2026-12-05 decision (design choice 214): endless Arcade runs (no shift-5 Victory; Practice keeps 2 shifts),
    /// formula-driven quota/waves/mail/clocks for shift N > 5, and bounded endless XP.
    /// </summary>
    public class EndlessRunTests
    {
        private uint _mailSeq = 1;
        private const int Tps = SimConstants.TickRate;
        private static ContentDb Db => TestContent.Db;

        private void DeliverQuota(SimWorld world, Player p, int value)
        {
            var dest = world.Map.Destinations[0];
            var item = TestContent.Mail("letter", dest.Address, 900000 + _mailSeq++, (byte)world.Run.Shift);
            item.Value = (ushort)Math.Min(ushort.MaxValue, value);
            Assert.True(world.Give(p.Hotbar, ItemStack.OfMail(item)));
            SimDriver.Teleport(p, dest.MailboxX, dest.MailboxZ);
            SimDriver.StepTicks(world, 15);
            uint entry = p.Hotbar.Entries.Last(e => e.Stack.Kind == StackKind.Mail).EntryId;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, p, SimRequest.Deliver(0, p.Hotbar.Id, entry, dest.Id)));
        }

        [Theory]
        [InlineData(1, 1, 480)]
        [InlineData(2, 1, 860)]
        [InlineData(3, 1, 1190)]
        [InlineData(4, 1, 1700)]
        [InlineData(5, 1, 2360)]
        [InlineData(6, 1, 2738)]
        [InlineData(7, 1, 3176)]
        [InlineData(10, 1, 4957)]
        [InlineData(15, 1, 10411)]
        [InlineData(20, 1, 21866)]
        [InlineData(1, 4, 1182)]
        [InlineData(3, 4, 2930)]
        [InlineData(5, 4, 5811)]
        [InlineData(6, 4, 6742)]
        [InlineData(9, 4, 10521)]
        [InlineData(12, 4, 16423)]
        [InlineData(20, 4, 53840)]
        [InlineData(1, 8, 1855)]
        [InlineData(5, 8, 9118)]
        [InlineData(10, 8, 19153)]
        public void Quota_UsesAuthoredShiftsOneToFive_AndCompoundsBySixteenPercentBeyondFive(int shift, int players, int expected)
        {
            int actual = QuotaFormula.Quota(Db.Balance, shift, players);
            Assert.Equal(expected, actual);
            // Deterministic across calls.
            Assert.Equal(expected, QuotaFormula.Quota(Db.Balance, shift, players));
        }

        [Fact]
        public void QuotaCurve_FollowsTheAuthoredTable_AndGrowsSixteenPercentBeyondFive()
        {
            // Evan 2026-12-09 (design choice 225): the slower curve, lowered again with the parcel values
            // (choice 241). Shifts 1-5 are the authored baseQuota table; endless growth compounds by
            // +16%/shift (1160 permille).
            double[] table = Db.Balance.GetArray("baseQuota");
            Assert.Equal(5, table.Length);
            for (int shift = 1; shift <= 5; shift++)
                Assert.Equal((int)table[shift - 1], QuotaFormula.Quota(Db.Balance, shift, 1));
            int shift5 = QuotaFormula.Quota(Db.Balance, 5, 1);

            int growthPermille = Db.Balance.GetInt("baseQuotaGrowthPermille");
            Assert.Equal(1160, growthPermille);
            int prev = shift5;
            for (int shift = 6; shift <= 15; shift++)
            {
                int expected = (int)ShiftSchedule.MulDivRH(prev, growthPermille, 1000);
                int actual = QuotaFormula.Quota(Db.Balance, shift, 1);
                Assert.Equal(expected, actual);
                prev = actual;
            }
        }

        /// <summary>
        /// The quota curve before the parcel cut (design choice 225), and the parcel base values before it
        /// (small 30, medium 70, large 160, cargo 600): the reference the rebalance is measured against.
        /// </summary>
        private static readonly int[] QuotaBeforeParcelCut = { 600, 1100, 1570, 2240, 3200 };

        private static readonly Dictionary<string, int> ParcelValuesBeforeCut = new Dictionary<string, int>
        {
            ["small"] = 30, ["medium"] = 70, ["large"] = 160, ["cargo"] = 600,
        };

        /// <summary>Pieces of mail in <paramref name="value"/> ¢ of a shift's spawn, by the mix's value shares.</summary>
        private static double PiecesIn(int shift, double value, Func<MailKindDef, double> baseValue)
        {
            Assert.True(ShiftSchedule.MailShares(Db.MailMix, shift, out var shares));
            double shiftMult = 1.0 + Db.MailMix.ShiftMultiplierPerShift * (shift - 1);
            double pieces = 0;
            foreach (var share in shares) pieces += value * share.Value / (baseValue(Db.MailKind(share.Key)) * shiftMult);
            return pieces;
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(8)]
        public void ParcelCut_KeepsThePiecesNeededToMeetQuota_AboutTheSame(int shift)
        {
            // Evan 2026-12-09: parcels pay a third; the quota comes down so shifts stay about as hard.
            // Expected income per unit of piece handling is the gold per piece of the spawned mix; the
            // quota is scaled by the same factor, so meeting it still takes about as many pieces.
            double quotaBefore = QuotaBeforeParcelCut[Math.Min(shift, 5) - 1];
            for (int n = 6; n <= shift; n++) quotaBefore = ShiftSchedule.MulDivRH((long)quotaBefore, Db.Balance.GetInt("baseQuotaGrowthPermille"), 1000);
            double before = PiecesIn(shift, quotaBefore,
                k => ParcelValuesBeforeCut.TryGetValue(k.Id, out int v) ? v : k.BaseValue);
            double after = PiecesIn(shift, ShiftSchedule.BaseQuota(Db.Balance, shift), k => k.BaseValue);
            Assert.InRange(after / before, 0.97, 1.03);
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
            var world = new SimWorld(Db, new SimSettings { Seed = 7, MapId = "small_island", Raids = true });
            var host = world.AddPlayer("host")!;
            host.MaxHp = host.Hp = 100000f;
            world.SetPlaytest(host, PlaytestFlags.None, 5);
            Assert.Equal(0, world.ShiftCount);

            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal((RunPhase.Prep, 5), (world.Run.Phase, world.Run.Shift));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal((RunPhase.Delivery, 5), (world.Run.Phase, world.Run.Shift));
            DeliverQuota(world, host, world.Run.Quota);

            // Finish shift 5 Delivery -> Payday (quota met) -> shift 6 Prep (NEVER Victory).
            world.Run.PhaseEndTick = world.Tick + 1;
            SimDriver.RunUntil(world, () => world.Run.Phase == RunPhase.Payday, 2);
            Assert.True(world.Run.LastSummary!.QuotaMet);
            Assert.Equal(6, world.LastMailForecast!.Shift);
            Assert.NotEmpty(world.LastMailForecast.Counts);

            world.Run.PhaseEndTick = world.Tick + 1;
            SimDriver.RunUntil(world, () => world.Run.Phase == RunPhase.Prep, 2);

            // Shift 6: quota 2738, 90 s prep, 300 s delivery, non-zero mail spawned, raid scheduled.
            Assert.Equal(6, world.Run.Shift);
            Assert.Equal(ShiftSchedule.Quota(Db.Balance, 6, 1), world.Run.Quota);
            Assert.Equal(2738, world.Run.Quota);
            Assert.Equal(90u * Tps, world.Run.PhaseEndTick - world.Run.PhaseStartTick);

            uint mailBefore = world.Spawner.MailSpawnedTotal;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal((RunPhase.Delivery, 6), (world.Run.Phase, world.Run.Shift));
            Assert.Equal(300u * Tps, world.Run.PhaseEndTick - world.Run.PhaseStartTick);
            Assert.True(world.RaidStartTick > world.Tick, "shift 6 must schedule a raid");

            // Step 20 seconds: shift 6 spawns mail (falling back to shift 5's mature mix).
            SimDriver.StepTicks(world, 20 * Tps);
            Assert.True(world.Spawner.MailSpawnedTotal > mailBefore, "shift 6 spawned no mail");

            // Miss quota on shift 6 -> RunOver (QuotaMissed), ShiftsCompleted == 1 (only shift 5 met).
            world.Run.PhaseEndTick = world.Tick + 1;
            SimDriver.RunUntil(world, () => world.Run.Phase == RunPhase.Payday, 2);
            Assert.False(world.Run.LastSummary!.QuotaMet);
            world.Run.PhaseEndTick = world.Tick + 1;
            SimDriver.RunUntil(world, () => world.Run.Phase == RunPhase.Results, 2);
            Assert.Equal(RunOutcome.QuotaMissed, world.Run.Outcome);
            Assert.Equal((byte)1, world.Run.Results!.ShiftsCompleted);
            Assert.Equal((byte)5, world.Run.Results.FirstShift);
            Assert.Equal((byte)6, world.Run.Results.LastShift);
        }

        [Fact]
        public void ShiftSixFinalePulse_AlwaysIncludesAMega()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 11 });
            var host = world.AddPlayer("host")!;
            host.MaxHp = host.Hp = 100000f;
            world.SetPlaytest(host, PlaytestFlags.NoTimer | PlaytestFlags.NoQuota | PlaytestFlags.RaidNow, 6);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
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
