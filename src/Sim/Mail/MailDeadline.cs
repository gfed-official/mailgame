using System;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Sim.Mail
{
    public enum MailTimerState : byte { OnTime, Warning, Late }

    /// <summary>
    /// Client-side display snapshot of a mail item's shift deadline (doc 03 §2.2, doc 09 §2.5):
    /// estimated seconds until <c>Run.Shift</c> rolls past <see cref="MailItem.DeadlineShift"/>,
    /// its urgency state, and the radial fill fraction (0..1).
    /// </summary>
    public readonly struct MailTimer
    {
        public readonly double SecondsLeft;
        public readonly MailTimerState State;
        public readonly double Fraction;

        public MailTimer(double secondsLeft, MailTimerState state, double fraction)
        {
            SecondsLeft = secondsLeft;
            State = state;
            Fraction = fraction;
        }
    }

    /// <summary>
    /// Pure display helper for per-mail shift deadlines (doc 03 §2.2, doc 01 §2.2).
    /// Not used in the authoritative simulation step (may use doubles); clients derive every
    /// timer locally from the replicated phase clock with zero wire traffic.
    /// </summary>
    public static class MailDeadline
    {
        /// <summary>Fallback warning threshold when <c>mailWarnSeconds</c> is absent from balance.</summary>
        public const double DefaultWarnSeconds = 60.0;
        private const double DefaultPaydaySeconds = 20.0;

        public static double WarnSeconds(Balance balance) =>
            balance.Has("mailWarnSeconds") ? balance.GetDouble("mailWarnSeconds") : DefaultWarnSeconds;

        /// <summary>
        /// Computes the display timer for a piece of mail with <paramref name="deadlineShift"/>.
        /// Returns false in phases without an active shift clock (Lobby, Generating, Results).
        /// Future phase durations are read from <paramref name="balance"/> as estimates (stamps
        /// such as Rush Hour, Overtime events, or early Prep Ready can change actual durations).
        /// </summary>
        public static bool TryGet(Balance balance, int shift, RunPhase phase, double phaseSecondsLeft,
            int deadlineShift, out MailTimer timer)
        {
            if (phase != RunPhase.Prep && phase != RunPhase.Delivery && phase != RunPhase.Payday)
            {
                timer = default;
                return false;
            }
            if (shift > deadlineShift)
            {
                timer = new MailTimer(0.0, MailTimerState.Late, 0.0);
                return true;
            }

            // Run.Shift increments in EndPayday(), so mail stays on time until Payday of its deadlineShift ends.
            double seconds = Math.Max(0.0, phaseSecondsLeft);
            double payday = balance.Has("paydaySeconds") ? balance.GetDouble("paydaySeconds") : DefaultPaydaySeconds;
            if (phase == RunPhase.Prep)
                seconds += ShiftSchedule.DeliverySeconds(balance, shift) + payday;
            else if (phase == RunPhase.Delivery)
                seconds += payday;

            for (int k = shift + 1; k <= deadlineShift; k++)
                seconds += ShiftSchedule.PrepSeconds(balance, k) + ShiftSchedule.DeliverySeconds(balance, k) + payday;

            double warn = WarnSeconds(balance);
            var state = seconds <= warn ? MailTimerState.Warning : MailTimerState.OnTime;
            double window = ShiftSchedule.DeliverySeconds(balance, shift);
            double fraction = window > 0.0 ? Math.Clamp(seconds / window, 0.0, 1.0) : 0.0;
            timer = new MailTimer(seconds, state, fraction);
            return true;
        }
    }
}
