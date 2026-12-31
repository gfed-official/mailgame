using System;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Sim.Perks
{
    /// <summary>
    /// Deterministic stat curves and clamps (ML-51; doc 10 §4.6). Applied inside
    /// <see cref="StatSheet.Resolve(Stat, float)"/> so both server simulation and client prediction
    /// compute identical bounded values with zero heap allocations.
    ///
    /// Three curve families keep the first stacks exact (up to the old full 1-stack strength, reached at 4 stacks; 10 for Hot Barrels)
    /// while smoothly preventing runaway scaling up to 100 stacks:
    /// <list type="bullet">
    /// <item><description><b>C¹ upward soft-cap</b> (<see cref="SoftCapUp"/>): exact <c>1 + x</c> up to <c>knee</c>,
    /// then hyperbolic diminishing returns <c>1 + knee + rem * (1 - 1 / (1 + (x - knee) / rem))</c>
    /// approaching <c>1 + maxBonus</c> asymptotically (<c>rem = maxBonus - knee</c>).</description></item>
    /// <item><description><b>C¹ downward soft-cap</b> (<see cref="SoftCapDown"/>): exact <c>1 - r</c> up to <c>kneeRed</c>,
    /// then hyperbolic diminishing returns toward floor <c>1 - maxRed</c>, never reaching 0.</description></item>
    /// <item><description><b>C¹ additive soft-cap</b> (<see cref="SoftCapAdd"/>) and <b>hard clamps</b>
    /// for integer rows/slots, ratios, and floors.</description></item>
    /// </list>
    /// </summary>
    public static class StatCurves
    {
        /// <summary>Maximum combined movement speed multiplier (Long Legs × Postal Sprint) to prevent physics tunnelling.</summary>
        public const float MaxCombinedPlayerSpeedMult = 3.0f;

        /// <summary>Tiny positive bias added before <see cref="MathF.Floor"/> on fractional row/shift sums (e.g. 10 × 0.1f).</summary>
        public const float FloorBias = 1e-4f;

        /// <summary>
        /// Minimum server anti-spam interval between manual mailbox deliveries in ticks (ML-51b:
        /// 2 ticks ≈ 0.067 s at 30 Hz, bounded above by the carrier's own effective hold in ticks).
        /// </summary>
        public const uint MinDeliverIntervalFloorTicks = 2;

        /// <summary>Network jitter slack subtracted from the carrier's effective <see cref="Stat.InsertHold"/> before rounding to ticks.</summary>
        public const double DeliverNetworkSlackSeconds = 0.1;

        /// <summary>
        /// Resolves a stat from accumulated raw modifiers on one or two <see cref="StatSheet"/>s.
        /// Pure deterministic float32 math; 0 bytes allocated.
        /// </summary>
        public static float Resolve(Stat stat, float baseValue, float rawMul, float mulUp, float mulDown, bool zeroed, float add)
        {
            switch (stat)
            {
                // --- Upward multiplicative stats: C¹ soft-cap (linear to 10-stack knee, hyperbolic DR to ceiling) ---
                case Stat.PlayerSpeed:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.25f, maxBonus: 1.50f);
                case Stat.BikeSpeed:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.40f, maxBonus: 1.50f);
                case Stat.BeltSpeed:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.50f, maxBonus: 3.00f);
                case Stat.InserterRate:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 1.00f, maxBonus: 4.00f);
                case Stat.StorageRows:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.50f, maxBonus: 1.00f);
                case Stat.SorterThroughput:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 1.00f, maxBonus: 4.00f);
                case Stat.PaperMailValue:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.25f, maxBonus: 3.00f);
                case Stat.PaperMailStack:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 1.00f, maxBonus: 4.00f);
                case Stat.SpawnValue:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.15f, maxBonus: 1.50f);
                case Stat.MeleeDamage:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.50f, maxBonus: 4.00f);
                case Stat.MeleeKnockback:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 1.00f, maxBonus: 2.50f);
                case Stat.ConstructHp:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.40f, maxBonus: 4.00f);
                case Stat.TurretDamage:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.50f, maxBonus: 4.00f);
                case Stat.WeaponFireRate:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.50f, maxBonus: 3.00f);
                case Stat.AmmoEfficiency:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.50f, maxBonus: 3.00f);
                case Stat.HealthRegen:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.50f, maxBonus: 3.00f);
                case Stat.RepairSpeed:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.50f, maxBonus: 3.00f);
                case Stat.LootCoins:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.50f, maxBonus: 3.00f);
                case Stat.ComplaintDecay:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.50f, maxBonus: 3.00f);
                case Stat.VehicleRoadSpeed:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.30f, maxBonus: 0.80f);
                case Stat.BoatSpeed:
                    return ResolveUpMul(baseValue, mulUp, mulDown, zeroed, add, knee: 0.30f, maxBonus: 0.80f);

                // --- Downward multiplicative stats: C¹ soft-cap reduction above non-zero floor ---
                case Stat.InsertHold:
                    return ResolveDownMul(baseValue, mulUp, mulDown, zeroed, add, kneeRed: 0.50f, maxRed: 0.70f);
                case Stat.WeightPenalty:
                    return ResolveDownMul(baseValue, mulUp, mulDown, zeroed, add, kneeRed: 0.50f, maxRed: 0.85f);
                case Stat.Quota:
                    return ResolveDownMul(baseValue, mulUp, mulDown, zeroed, add, kneeRed: 0.10f, maxRed: 0.50f);
                case Stat.MisdeliveryPenalty:
                    return ResolveDownMul(baseValue, mulUp, mulDown, zeroed, add, kneeRed: 0.50f, maxRed: 0.85f);
                case Stat.MisdeliveryComplaint:
                    return ResolveDownMul(baseValue, mulUp, mulDown, zeroed, add, kneeRed: 0.50f, maxRed: 0.85f);

                // --- Additive stats with C¹ soft-cap ---
                case Stat.DeliveryBoost:
                    return baseValue * (zeroed ? 0f : rawMul) + SoftCapAdd(add, knee: 0.30f, maxAdd: 0.90f);
                case Stat.DeliveryBoostSeconds:
                    return baseValue * (zeroed ? 0f : rawMul) + SoftCapAdd(add, knee: 4.0f, maxAdd: 12.0f);
                case Stat.RaidWarningSeconds:
                    return baseValue * (zeroed ? 0f : rawMul) + SoftCapAdd(add, knee: 20.0f, maxAdd: 45.0f);

                // --- Hard-clamped integer rows, slots, ratios, and duration floors ---
                case Stat.InventoryRows:
                    return Math.Clamp(baseValue * (zeroed ? 0f : rawMul) + add, 0f, 4f);
                case Stat.BikeCargoRows:
                    return Math.Clamp(baseValue * (zeroed ? 0f : rawMul) + add, 0f, 4f);
                case Stat.DistrictsEarly:
                    return Math.Clamp(baseValue * (zeroed ? 0f : rawMul) + add, 0f, 4f);
                case Stat.AirJumps:
                    return Math.Clamp(baseValue * (zeroed ? 0f : rawMul) + add, 0f, 1f);
                case Stat.SorterFilterSlots:
                    return Math.Clamp(baseValue * (zeroed ? 0f : rawMul) + add, 1f, 3f);
                case Stat.LateValueRatio:
                    return Math.Clamp(baseValue * (zeroed ? 0f : rawMul) + add, 0f, 1f);
                case Stat.RespawnSeconds:
                    return MathF.Max(1f, baseValue * (zeroed ? 0f : rawMul) + add);
                case Stat.WeaponPierce:
                    return Math.Clamp(baseValue * (zeroed ? 0f : rawMul) + add, 0f, 5f);
                case Stat.SpreadPellets:
                    return Math.Clamp(baseValue * (zeroed ? 0f : rawMul) + add, 0f, 5f);

                // --- Uncurved stats (stamps, run events, switches) ---
                default:
                    return baseValue * (zeroed ? 0f : rawMul) + add;
            }
        }

        private static float ResolveUpMul(float baseValue, float mulUp, float mulDown, bool zeroed, float add, float knee, float maxBonus)
        {
            if (zeroed) return add;
            float eff = SoftCapUp(mulUp, knee, maxBonus);
            if (mulDown > 0f) eff *= MathF.Max(0f, 1f - mulDown);
            return baseValue * eff + add;
        }

        private static float ResolveDownMul(float baseValue, float mulUp, float mulDown, bool zeroed, float add, float kneeRed, float maxRed)
        {
            if (zeroed) return add;
            float eff = SoftCapDown(mulDown, kneeRed, maxRed);
            if (mulUp > 0f) eff *= 1f + mulUp;
            return baseValue * eff + add;
        }

        /// <summary>
        /// Upward C¹ diminishing-returns multiplier: exact <c>1 + x</c> for <c>x &lt;= knee</c>,
        /// smoothly approaching <c>1 + maxBonus</c> via <c>rem * (1 - 1 / (1 + (x - knee) / rem))</c>.
        /// </summary>
        public static float SoftCapUp(float x, float knee, float maxBonus)
        {
            if (x <= 0f) return 1f;
            if (x <= knee) return 1f + x;
            float rem = maxBonus - knee;
            float dx = x - knee;
            return 1f + knee + rem * (1f - 1f / (1f + dx / rem));
        }

        /// <summary>
        /// Downward C¹ diminishing-returns multiplier: exact <c>1 - r</c> for <c>r &lt;= kneeRed</c>,
        /// smoothly approaching floor <c>1 - maxRed</c> via <c>rem * (1 - 1 / (1 + (r - kneeRed) / rem))</c>.
        /// </summary>
        public static float SoftCapDown(float r, float kneeRed, float maxRed)
        {
            if (r <= 0f) return 1f;
            if (r <= kneeRed) return 1f - r;
            float rem = maxRed - kneeRed;
            float dr = r - kneeRed;
            float reduction = kneeRed + rem * (1f - 1f / (1f + dr / rem));
            return 1f - reduction;
        }

        /// <summary>
        /// Additive C¹ diminishing-returns bonus: exact <c>add</c> for <c>add &lt;= knee</c>,
        /// smoothly approaching <c>maxAdd</c> via <c>rem * (1 - 1 / (1 + (add - knee) / rem))</c>.
        /// </summary>
        public static float SoftCapAdd(float add, float knee, float maxAdd)
        {
            if (add <= knee) return add;
            float rem = maxAdd - knee;
            float dx = add - knee;
            return knee + rem * (1f - 1f / (1f + dx / rem));
        }

        /// <summary>Integer floor with small float-sum tolerance (so 10 × 0.1f = 1, 30 × 0.1f = 3).</summary>
        public static int FloorInt(float value) => Math.Max(0, (int)MathF.Floor(value + FloorBias));

        /// <summary>
        /// Server anti-spam minimum interval (in ticks) between consecutive manual deliveries for an
        /// effective <see cref="Stat.InsertHold"/> duration (ML-51b; doc 10 §4.6). Preserves the
        /// slack-adjusted interval at low stacks while enforcing a floor of
        /// <see cref="MinDeliverIntervalFloorTicks"/> ticks, capped by the carrier's own hold in ticks
        /// (<c>max(1, floor(hold * TickRate))</c>) so an honest client holding for the full
        /// <see cref="Stat.InsertHold"/> is never refused. Pure deterministic math; 0 bytes allocated.
        /// </summary>
        public static uint MinDeliverIntervalTicks(double holdSeconds)
        {
            double hold = holdSeconds > 0.0 ? holdSeconds : 0.0;
            uint interval = SimConstants.SecondsToTicks(Math.Max(0.0, hold - DeliverNetworkSlackSeconds));
            uint floorTicks = (uint)Math.Min((double)MinDeliverIntervalFloorTicks, Math.Max(1.0, Math.Floor(hold * SimConstants.TickRate)));
            return Math.Max(interval, floorTicks);
        }
    }
}
