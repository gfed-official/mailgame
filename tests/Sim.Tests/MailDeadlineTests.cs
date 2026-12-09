using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>Per-mail shift-deadline timer display helper and stack deadline helpers (doc 03 §2.2, doc 09 §2.5).</summary>
    public class MailDeadlineTests
    {
        private static Balance Balance => TestContent.Db.Balance;

        [Fact]
        public void OnTimeInPrepDeliveryAndPayday_AddsRemainingPhasesOfCurrentShift()
        {
            // Shift 1: prep 60 s, delivery 240 s, payday 20 s.
            Assert.True(MailDeadline.TryGet(Balance, 1, RunPhase.Prep, 45.0, 1, out var prep));
            Assert.Equal(45.0 + 240.0 + 20.0, prep.SecondsLeft, 6);
            Assert.Equal(MailTimerState.OnTime, prep.State);
            Assert.Equal(1.0, prep.Fraction, 6);

            Assert.True(MailDeadline.TryGet(Balance, 1, RunPhase.Delivery, 100.0, 1, out var delivery));
            Assert.Equal(100.0 + 20.0, delivery.SecondsLeft, 6);
            Assert.Equal(MailTimerState.OnTime, delivery.State);
            Assert.Equal(120.0 / 240.0, delivery.Fraction, 6);

            Assert.True(MailDeadline.TryGet(Balance, 1, RunPhase.Payday, 15.0, 1, out var payday));
            Assert.Equal(15.0, payday.SecondsLeft, 6);
            Assert.Equal(MailTimerState.Warning, payday.State);
            Assert.Equal(15.0 / 240.0, payday.Fraction, 6);
        }

        [Fact]
        public void CargoNextShiftDeadline_AddsLaterShiftsPhases()
        {
            var cargo = TestContent.Mail("cargo", new AddressId(1, 1, 11), shift: 3);
            Assert.Equal(4, cargo.DeadlineShift);

            // Shift 3 delivery (100 s left) + shift 3 payday (20) + shift 4 prep (90) + delivery (270) + payday (20) = 500 s.
            Assert.True(MailDeadline.TryGet(Balance, 3, RunPhase.Delivery, 100.0, cargo.DeadlineShift, out var timer));
            Assert.Equal(100.0 + 20.0 + 90.0 + 270.0 + 20.0, timer.SecondsLeft, 6);
            Assert.Equal(MailTimerState.OnTime, timer.State);
            Assert.Equal(1.0, timer.Fraction, 6);

            // Spanning two future shifts past the 5-shift table (shifts 5 and 6 both use prep 90, delivery 300, payday 20).
            Assert.True(MailDeadline.TryGet(Balance, 4, RunPhase.Payday, 10.0, 6, out var multi));
            Assert.Equal(10.0 + (90.0 + 300.0 + 20.0) * 2.0, multi.SecondsLeft, 6);
            Assert.Equal(MailTimerState.OnTime, multi.State);
            Assert.Equal(1.0, multi.Fraction, 6);
        }

        [Fact]
        public void WarningBoundaryAtExactMailWarnSeconds()
        {
            double warn = Balance.GetDouble("mailWarnSeconds");
            Assert.Equal(60.0, warn, 6);

            // Shift 1 Delivery adds 20 s Payday, so phaseSecondsLeft == 40.0 lands on exactly 60.0 s.
            Assert.True(MailDeadline.TryGet(Balance, 1, RunPhase.Delivery, 40.0, 1, out var atEdge));
            Assert.Equal(60.0, atEdge.SecondsLeft, 6);
            Assert.Equal(MailTimerState.Warning, atEdge.State);

            Assert.True(MailDeadline.TryGet(Balance, 1, RunPhase.Delivery, 40.01, 1, out var justAbove));
            Assert.Equal(MailTimerState.OnTime, justAbove.State);

            Assert.True(MailDeadline.TryGet(Balance, 1, RunPhase.Delivery, 39.9, 1, out var justBelow));
            Assert.Equal(MailTimerState.Warning, justBelow.State);
        }

        [Fact]
        public void MissingMailWarnSecondsFallsBackToDefault()
        {
            var minimal = new Balance(new Dictionary<string, double[]>
            {
                ["prepSeconds"] = new[] { 60.0 },
                ["deliverySeconds"] = new[] { 240.0 },
                ["paydaySeconds"] = new[] { 20.0 },
            });
            Assert.Equal(MailDeadline.DefaultWarnSeconds, MailDeadline.WarnSeconds(minimal), 6);
            Assert.True(MailDeadline.TryGet(minimal, 1, RunPhase.Delivery, 40.0, 1, out var warn));
            Assert.Equal(MailTimerState.Warning, warn.State);
            Assert.True(MailDeadline.TryGet(minimal, 1, RunPhase.Delivery, 41.0, 1, out var ok));
            Assert.Equal(MailTimerState.OnTime, ok.State);
        }

        [Theory]
        [InlineData(RunPhase.Prep)]
        [InlineData(RunPhase.Delivery)]
        [InlineData(RunPhase.Payday)]
        public void LateWhenShiftExceedsDeadline(RunPhase phase)
        {
            Assert.True(MailDeadline.TryGet(Balance, 2, phase, 120.0, 1, out var timer));
            Assert.Equal(0.0, timer.SecondsLeft, 6);
            Assert.Equal(MailTimerState.Late, timer.State);
            Assert.Equal(0.0, timer.Fraction, 6);
        }

        [Theory]
        [InlineData(RunPhase.Lobby)]
        [InlineData(RunPhase.Generating)]
        [InlineData(RunPhase.Results)]
        public void NoTimerOutsideActiveShiftPhases(RunPhase phase)
        {
            Assert.False(MailDeadline.TryGet(Balance, 1, phase, 0.0, 1, out _));
            Assert.False(MailDeadline.TryGet(Balance, 3, phase, 0.0, 1, out _));
        }

        [Fact]
        public void FractionClampsToZeroOne()
        {
            // More than one delivery phase remaining clamps to 1.0.
            Assert.True(MailDeadline.TryGet(Balance, 1, RunPhase.Delivery, 240.0, 1, out var full));
            Assert.Equal(1.0, full.Fraction, 6);

            // Negative phase clock clamps to 0.0 seconds and 0.0 fraction.
            Assert.True(MailDeadline.TryGet(Balance, 1, RunPhase.Payday, -5.0, 1, out var empty));
            Assert.Equal(0.0, empty.SecondsLeft, 6);
            Assert.Equal(0.0, empty.Fraction, 6);
            Assert.Equal(MailTimerState.Warning, empty.State);
        }

        [Fact]
        public void ItemStackSoonestDeadlineAndLateCount_HandleMixedSingleAndNonMailStacks()
        {
            var itemStack = ItemStack.OfItem(TestContent.Db.Item("log"), 3);
            Assert.Equal(-1, itemStack.SoonestDeadline);
            Assert.Equal(0, itemStack.LateCount(2));

            var addr = new AddressId(1, 1, 1);
            var a = TestContent.Mail("letter", addr, id: 1, shift: 3); // deadline 3
            var b = TestContent.Mail("letter", addr, id: 2, shift: 1); // deadline 1
            var c = TestContent.Mail("letter", addr, id: 3, shift: 2); // deadline 2
            var d = TestContent.Mail("letter", addr, id: 4, shift: 1); // deadline 1
            var e = TestContent.Mail("letter", addr, id: 5, shift: 4); // deadline 4

            var stack = ItemStack.OfMail(a);
            Assert.Equal(3, stack.SoonestDeadline);
            Assert.Equal(0, stack.LateCount(3));
            Assert.Equal(1, stack.LateCount(4));

            // Stacking does not compare deadlines: all five merge cleanly.
            foreach (var extra in new[] { b, c, d, e })
            {
                var other = ItemStack.OfMail(extra);
                Assert.True(stack.CanStackWith(other));
                stack.Absorb(other, 1);
            }
            Assert.Equal(5, stack.Count);
            Assert.Equal(1, stack.SoonestDeadline);
            Assert.Equal(0, stack.LateCount(1));
            Assert.Equal(2, stack.LateCount(2));
            Assert.Equal(3, stack.LateCount(3));
            Assert.Equal(4, stack.LateCount(4));
            Assert.Equal(5, stack.LateCount(5));
        }
    }
}
