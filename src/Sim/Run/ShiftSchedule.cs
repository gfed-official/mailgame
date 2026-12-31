using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Content;

namespace PerformativeMail.Sim.Run
{
    /// <summary>
    /// Unbounded per-shift rules and formulas for endless Arcade runs (doc 01 §3.1, §5.1; doc 05 §3.2; doc 11;
    /// design choice 214). Every shift-indexed value uses deterministic integer arithmetic so server and clients
    /// agree bit-for-bit at any shift without clamping to a fixed 5-shift table.
    /// </summary>
    public static class ShiftSchedule
    {
        /// <summary>
        /// Wire safety ceiling: shifts, FirstShift, LastShift, SpawnShift and DeadlineShift (shift + up to 2)
        /// travel as bytes on the wire. Normal runs end far below this.
        /// </summary>
        public const int MaxShift = 250;

        /// <summary>Overflow guard for very high shift numbers.</summary>
        public const int QuotaCap = 100_000_000;

        /// <summary>
        /// Exact rounded millionths of n^0.65 for 1..10 players so playerScale uses pure integer math in gameplay
        /// (no cross-platform Math.Pow drift) and matches shifts 1..5 baselines to the cent.
        /// </summary>
        private static readonly long[] PlayerScaleMicro065 =
        {
            0,
            1_000_000, // 1^0.65
            1_569_168, // 2^0.65
            2_042_344, // 3^0.65
            2_462_289, // 4^0.65
            2_846_627, // 5^0.65
            3_204_781, // 6^0.65
            3_542_532, // 7^0.65
            3_863_745, // 8^0.65
            4_171_168, // 9^0.65
            4_466_836, // 10^0.65
        };

        /// <summary>Exact half-up integer multiply-divide: round(value * num / den).</summary>
        public static long MulDivRH(long value, long num, long den) => (value * num + den / 2) / den;

        /// <summary>
        /// Base solo quota for shift N (1-based): authored table for shifts 1..baseQuota.Length, then compounding
        /// geometrically by <c>baseQuotaGrowthPermille</c> (+20%/shift) per shift beyond the table.
        /// </summary>
        public static int BaseQuota(Balance balance, int shift)
        {
            double[] table = balance.GetArray("baseQuota");
            if (table.Length == 0) return 0;
            if (shift <= 1) return (int)Math.Round(table[0]);
            if (shift <= table.Length) return (int)Math.Round(table[shift - 1]);
            long q = (long)Math.Round(table[table.Length - 1]);
            int growth = balance.Has("baseQuotaGrowthPermille") ? balance.GetInt("baseQuotaGrowthPermille") : 1200;
            for (int s = table.Length + 1; s <= shift; s++)
            {
                q = MulDivRH(q, growth, 1000);
                if (q >= QuotaCap) return QuotaCap;
            }
            return (int)q;
        }

        /// <summary>quota(shift, n) = round(baseQuota(shift) × n^playerScaleExponent) in whole ¢.</summary>
        public static int Quota(Balance balance, int shift, int players)
        {
            if (players < 1) players = 1;
            long baseQuota = BaseQuota(balance, shift);
            double exp = balance.GetDouble("playerScaleExponent");
            long scaled;
            if (Math.Abs(exp - 0.65) < 1e-9 && players < PlayerScaleMicro065.Length)
                scaled = MulDivRH(baseQuota, PlayerScaleMicro065[players], 1_000_000);
            else
                scaled = (long)Math.Round(baseQuota * Math.Pow(players, exp));
            return (int)Math.Min(QuotaCap, Math.Max(0, scaled));
        }

        /// <summary>Prep duration for shift N (60 s shift 1, 90 s shift 2+).</summary>
        public static double PrepSeconds(Balance balance, int shift) => balance.GetForShift("prepSeconds", shift);

        /// <summary>Delivery duration for shift N (240 s shift 1, 270 s shifts 2..4, capped at 300 s shift 5+).</summary>
        public static double DeliverySeconds(Balance balance, int shift) => balance.GetForShift("deliverySeconds", shift);

        /// <summary>
        /// Raid baseBudget for shift N (1-based): authored table for shifts 1..baseBudget.Length (0 = no raid),
        /// then compounding by <c>budgetGrowthPermille</c> (+15%/shift) capped at <c>budgetCap</c>.
        /// </summary>
        public static double WaveBudget(WaveDef waves, int shift)
        {
            if (waves.BaseBudget.Length == 0 || shift < 1) return 0;
            if (shift <= waves.BaseBudget.Length) return waves.BaseBudget[shift - 1];
            long b = (long)Math.Round(waves.BaseBudget[waves.BaseBudget.Length - 1]);
            if (b <= 0) return 0;
            int growth = waves.BudgetGrowthPermille > 0 ? waves.BudgetGrowthPermille : 1000;
            long cap = waves.BudgetCap > 0 ? waves.BudgetCap : 10000;
            for (int s = waves.BaseBudget.Length + 1; s <= shift; s++)
            {
                b = MulDivRH(b, growth, 1000);
                if (b >= cap) return cap;
            }
            return b;
        }

        /// <summary>
        /// What an enemy's health is multiplied by on shift N: 1 up to <see cref="WaveDef.HpGrowthAfterShift"/>, then
        /// compounding by <c>hpGrowthPermille</c>. The factor stops at 1000, far beyond any run.
        /// </summary>
        public static float EnemyHpMult(WaveDef waves, int shift)
        {
            double mult = 1.0;
            for (int s = waves.HpGrowthAfterShift + 1; s <= shift && mult < 1000.0; s++) mult *= waves.HpGrowthPermille / 1000.0;
            return (float)Math.Min(mult, 1000.0);
        }

        /// <summary>Pre-stamp mega spawn probability for shift N, capped at <see cref="WaveDef.MegaChanceMax"/>.</summary>
        public static double MegaChance(WaveDef waves, int shift)
        {
            double chance = waves.MegaChanceBase + waves.MegaChancePerShift * Math.Max(0, shift);
            return waves.MegaChanceMax > 0 ? Math.Min(chance, waves.MegaChanceMax) : chance;
        }

        /// <summary>Whether pulse 6 (finale) guarantees at least one Mega on shift N (shift 5+ by default).</summary>
        public static bool GuaranteesMegaOnFinale(WaveDef waves, int shift) =>
            waves.GuaranteedMegaFromShift > 0 && shift >= waves.GuaranteedMegaFromShift;

        /// <summary>
        /// Mail value shares for shift N: uses the exact entry when defined, otherwise the highest defined shift
        /// at or below N (so shift 6+ reuses shift 5's mature mix).
        /// </summary>
        public static bool MailShares(MailMixDef mix, int shift, out IReadOnlyList<KeyValuePair<string, double>> shares)
        {
            if (mix.Shares.TryGetValue(shift, out shares!)) return true;
            int best = -1;
            IReadOnlyList<KeyValuePair<string, double>>? found = null;
            foreach (var kv in mix.Shares)
            {
                if (kv.Key <= shift && kv.Key > best)
                {
                    best = kv.Key;
                    found = kv.Value;
                }
            }
            if (found != null) { shares = found; return true; }
            shares = Array.Empty<KeyValuePair<string, double>>();
            return false;
        }

        /// <summary>
        /// Endless Postal Rank XP per player before stamp multiplier (doc 01 §5.1, doc 11 §11):
        /// 100 per shift for the first 5 completed shifts, 50 per shift beyond 5, +50 per 5-shift milestone,
        /// plus 5 × (teamDeliveries / players, min 1) capped at 2000; total base XP capped at 4000.
        /// </summary>
        public static int Xp(Balance balance, int shiftsCompleted, int teamDeliveries, int players)
        {
            int completed = Math.Max(0, shiftsCompleted);
            int fullCap = balance.Has("xpFullShifts") ? balance.GetInt("xpFullShifts") : 5;
            int perFull = balance.GetInt("xpPerShift");
            int perLate = balance.Has("xpLateShift") ? balance.GetInt("xpLateShift") : 50;
            int shiftXp = Math.Min(completed, fullCap) * perFull + Math.Max(0, completed - fullCap) * perLate;

            int milestoneEvery = balance.Has("xpMilestoneEvery") ? balance.GetInt("xpMilestoneEvery") : 5;
            int milestoneBonus = balance.Has("xpMilestoneBonus") ? balance.GetInt("xpMilestoneBonus") : 50;
            int milestoneXp = milestoneEvery > 0 ? (completed / milestoneEvery) * milestoneBonus : 0;

            int share = Math.Max(1, teamDeliveries / Math.Max(1, players));
            int deliveryXp = balance.GetInt("xpPerDelivery") * share;
            int deliveryCap = balance.Has("xpDeliveryCap") ? balance.GetInt("xpDeliveryCap") : 2000;
            if (deliveryCap > 0) deliveryXp = Math.Min(deliveryXp, deliveryCap);

            int baseXp = shiftXp + milestoneXp + deliveryXp;
            int maxBase = balance.Has("xpMaxBase") ? balance.GetInt("xpMaxBase") : 4000;
            if (maxBase > 0) baseXp = Math.Min(baseXp, maxBase);
            return baseXp;
        }
    }
}
