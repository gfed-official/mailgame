using System;

namespace PerformativeMail.Sim.Perks
{
    /// <summary>
    /// What a set of perks does to the stats (doc 07 §6, doc 08 §2.9, ML-51): accumulates per-stat
    /// multipliers (both raw product for stamps/events and exact integer millionths of linear deltas
    /// for diminishing-returns perk curves in <see cref="StatCurves"/> so repeated stacks like
    /// 10 × 1.025 or 10 × 0.95 never drift by a float32 ULP) and adders. Defs are never changed;
    /// the sheet lies over them. The team has one sheet and every carrier their own.
    /// </summary>
    public sealed class StatSheet
    {
        private const double MicroScale = 1_000_000.0;
        private const float MicroDiv = 1_000_000f;

        private readonly float[] _mul = new float[Stats.Count];
        private readonly long[] _mulUpMicros = new long[Stats.Count];
        private readonly long[] _mulDownMicros = new long[Stats.Count];
        private readonly bool[] _zeroed = new bool[Stats.Count];
        private readonly long[] _addMicros = new long[Stats.Count];
        private readonly int[] _flags = new int[RuleFlags.Count];

        public StatSheet() => Clear();

        public void Clear()
        {
            for (int i = 0; i < _mul.Length; i++)
            {
                _mul[i] = 1f;
                _mulUpMicros[i] = 0;
                _mulDownMicros[i] = 0;
                _zeroed[i] = false;
                _addMicros[i] = 0;
            }
            Array.Clear(_flags, 0, _flags.Length);
        }

        /// <summary>One more stack of a perk.</summary>
        public void Apply(PerkDef perk)
        {
            Apply(perk.Modifiers);
            for (int i = 0; i < perk.Rules.Count; i++) _flags[(int)perk.Rules[i]]++;
        }

        /// <summary>Modifiers from elsewhere than a perk: a Postage Stamp's (doc 01 §6).</summary>
        public void Apply(System.Collections.Generic.IReadOnlyList<StatModifier> modifiers)
        {
            for (int i = 0; i < modifiers.Count; i++)
            {
                var m = modifiers[i];
                int idx = (int)m.Stat;
                if (m.Op == ModifierOp.Mul)
                {
                    _mul[idx] *= m.Value;
                    if (m.Value == 0f) _zeroed[idx] = true;
                    else if (m.Value > 1f) _mulUpMicros[idx] += (long)Math.Round(((double)m.Value - 1.0) * MicroScale);
                    else if (m.Value < 1f) _mulDownMicros[idx] += (long)Math.Round((1.0 - (double)m.Value) * MicroScale);
                }
                else
                {
                    _addMicros[idx] += (long)Math.Round((double)m.Value * MicroScale);
                }
            }
        }

        /// <summary>A perk of this sheet holds the flag.</summary>
        public bool Has(RuleFlag flag) => _flags[(int)flag] > 0;

        public float Resolve(Stat stat, float baseValue)
        {
            int i = (int)stat;
            return StatCurves.Resolve(
                stat,
                baseValue,
                _mul[i],
                _mulUpMicros[i] / MicroDiv,
                _mulDownMicros[i] / MicroDiv,
                _zeroed[i],
                _addMicros[i] / MicroDiv);
        }

        /// <summary>This sheet and another over the same base: the team's and a carrier's own.</summary>
        public float Resolve(Stat stat, float baseValue, StatSheet other)
        {
            int i = (int)stat;
            return StatCurves.Resolve(
                stat,
                baseValue,
                _mul[i] * other._mul[i],
                (_mulUpMicros[i] + other._mulUpMicros[i]) / MicroDiv,
                (_mulDownMicros[i] + other._mulDownMicros[i]) / MicroDiv,
                _zeroed[i] || other._zeroed[i],
                (_addMicros[i] + other._addMicros[i]) / MicroDiv);
        }
    }
}
