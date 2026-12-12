using System;
using System.Globalization;
using PerformativeMail.Sim.Content;

namespace PerformativeMail.Sim.Run
{
    /// <summary>What kind of run the host has chosen in the Lobby (doc 01 §5.3, doc 09 §6).</summary>
    public enum RunMode : byte
    {
        /// <summary>Any world and seed, the stamps the host puts on.</summary>
        Normal = 0,
        /// <summary>Doc 09 §6: the test street from a fixed seed, two shifts, no raid, no XP.</summary>
        Practice = 1,
        /// <summary>Doc 01 §5.3: the Small Island from the UTC date's seed, with a fixed stamp set.</summary>
        Daily = 2,
        /// <summary>Free-for-All mail cannon match on the Small Island: 5 s countdown, 8 min match, no mail, no raids, no XP.</summary>
        Ffa = 3,
    }

    /// <summary>The practice run's, Daily Seed's and Free-for-All's numbers, as the server and the clients reckon them.</summary>
    public static class RunModes
    {
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>Returned by <see cref="ShiftCount"/> for endless modes (Arcade Normal and Daily).</summary>
        public const int Endless = 0;

        /// <summary>Pre-match countdown duration in Free-for-All (s), reusing <see cref="RunPhase.Prep"/>.</summary>
        public static double FfaCountdownSeconds(ContentDb content) => content.Balance.GetDouble("ffaCountdownSeconds");

        /// <summary>Match duration in Free-for-All (s), reusing <see cref="RunPhase.Delivery"/>.</summary>
        public static double FfaMatchSeconds(ContentDb content) => content.Balance.GetDouble("ffaMatchSeconds");

        /// <summary>Sudden-death overtime duration in Free-for-All (s) when the match clock expires in a tie.</summary>
        public static double FfaSuddenDeathSeconds(ContentDb content) => content.Balance.GetDouble("ffaSuddenDeathSeconds");

        /// <summary>First-to kill target in Free-for-All; reaching it wins the match immediately.</summary>
        public static int FfaKillLimit(ContentDb content) => Math.Max(1, content.Balance.GetInt("ffaKillLimit"));

        /// <summary>True when <paramref name="mode"/> is Free-for-All.</summary>
        public static bool IsFfa(RunMode mode) => mode == RunMode.Ffa;

        /// <summary>True for co-op mail runs (Normal, Practice, Daily); false for Free-for-All (no mail, quota, shop or payday).</summary>
        public static bool HasMailEconomy(RunMode mode) => mode != RunMode.Ffa;

        /// <summary>True for modes that spawn night raids (Normal and Daily; false for Practice and Free-for-All).</summary>
        public static bool HasRaids(RunMode mode) => mode != RunMode.Practice && mode != RunMode.Ffa;

        /// <summary>True for modes that roll random run events (Normal and Daily; false for Practice and Free-for-All).</summary>
        public static bool HasRunEvents(RunMode mode) => mode != RunMode.Practice && mode != RunMode.Ffa;

        /// <summary>True for modes that award Postal Rank XP and profile progression (Normal and Daily; false for Practice and Free-for-All).</summary>
        public static bool AwardsXp(RunMode mode) => mode != RunMode.Practice && mode != RunMode.Ffa;

        /// <summary>
        /// Fixed shift limit of a run mode: <c>practiceShifts</c> (2) for Practice, 1 for a single-match Free-for-All,
        /// and <see cref="Endless"/> (0) for endless Arcade runs (Normal and Daily; Evan 2026-12-05, design choice 214).
        /// </summary>
        public static int ShiftCount(ContentDb content, RunMode mode) => mode switch
        {
            RunMode.Practice => Math.Clamp(content.Balance.GetInt("practiceShifts"), 1, ShiftSchedule.MaxShift),
            RunMode.Ffa => 1,
            _ => Endless,
        };

        /// <summary>Whether this mode runs endlessly without a fixed final shift.</summary>
        public static bool IsEndless(ContentDb content, RunMode mode) => ShiftCount(content, mode) <= 0;

        /// <summary>Whether <paramref name="shift"/> is the final shift of <paramref name="mode"/> (always false in Arcade below the wire cap).</summary>
        public static bool IsLastShift(ContentDb content, RunMode mode, int shift)
        {
            int count = ShiftCount(content, mode);
            return count > 0 ? shift >= count : shift >= ShiftSchedule.MaxShift;
        }

        /// <summary>Highest shift a run in <paramref name="mode"/> may start on (via --shift=N or debug world).</summary>
        public static int MaxStartShift(ContentDb content, RunMode mode)
        {
            int count = ShiftCount(content, mode);
            return count > 0 ? count : ShiftSchedule.MaxShift;
        }

        public static uint PracticeSeed(ContentDb content) => (uint)Math.Max(1, content.Balance.GetInt("practiceSeed"));

        /// <summary>The UTC day a moment falls on, counted from 1970-01-01.</summary>
        public static ushort Day(DateTime utc) => (ushort)Math.Clamp((utc.ToUniversalTime().Date - Epoch).Days, 0, ushort.MaxValue);

        /// <summary>"2026-11-27".</summary>
        public static string DayText(ushort day) => Epoch.AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        /// <summary>
        /// The Daily Seed (doc 01 §5.3 "UTC date hashed"): FNV-1a of "PM1-DAILY-2026-11-27", never 0, so everybody
        /// who plays the same day plays the same seed.
        /// </summary>
        public static uint DailySeed(ushort day)
        {
            uint h = 2166136261;
            foreach (char c in "PM1-DAILY-" + DayText(day))
            {
                h ^= c;
                h *= 16777619;
            }
            return h == 0 ? 1u : h;
        }

        /// <summary>The Daily Seed's fixed stamps (their <c>"daily"</c> in the content), a bit per stamp.</summary>
        public static byte DailyStamps(ContentDb content)
        {
            int mask = 0;
            foreach (var s in content.Stamps)
                if (s.Daily) mask |= 1 << s.Index;
            return (byte)mask;
        }
    }
}
