using System;
using System.Collections.Generic;

namespace PerformativeMail.Sim.Perks
{
    public enum PerkCategory : byte { Carrier = 0, Facility = 1, Postal = 2, Defense = 3 }

    public enum PerkRarity : byte { Common = 0, Uncommon = 1, Rare = 2 }

    public enum ModifierOp : byte { Mul = 0, Add = 1 }

    public readonly struct StatModifier
    {
        public readonly Stat Stat;
        public readonly ModifierOp Op;
        public readonly float Value;

        public StatModifier(Stat stat, ModifierOp op, float value) { Stat = stat; Op = op; Value = value; }
    }

    /// <summary>Perk definition (doc 08 §2.9). Immutable after load.</summary>
    public sealed class PerkDef
    {
        public string Id { get; init; } = "";
        /// <summary>Position in ContentDb.Perks; what the wire carries.</summary>
        public byte Index { get; init; }
        public string Name { get; init; } = "";
        public string Description { get; init; } = "";
        public PerkCategory Category { get; init; }
        /// <summary>Team: shared across the whole team, stacking up to <see cref="MaxStacks"/>. Personal: its holder's, stacking up to <see cref="MaxStacks"/>.</summary>
        public bool Team { get; init; }
        public PerkRarity Rarity { get; init; }
        public IReadOnlyList<StatModifier> Modifiers { get; init; } = Array.Empty<StatModifier>();
        /// <summary>What it switches on (doc 08 §2.9 "rules").</summary>
        public IReadOnlyList<RuleFlag> Rules { get; init; } = Array.Empty<RuleFlag>();
        /// <summary>Doc 01 §2.5: offered only once the team owns one of these blueprints (shop ids); empty: no such need.</summary>
        public IReadOnlyList<string> BlueprintAny { get; init; } = Array.Empty<string>();
        /// <summary>Offered only while one of these vehicles (vehicle def ids) is in the world ("Prereq: bike exists").</summary>
        public IReadOnlyList<string> VehicleAny { get; init; } = Array.Empty<string>();
        /// <summary>Offered only while one of these buildings (building def ids) stands (doc 08 §2.9 "builtAny").</summary>
        public IReadOnlyList<string> BuiltAny { get; init; } = Array.Empty<string>();
        /// <summary>Offered only for a shift of at least this number.</summary>
        public int ShiftMin { get; init; } = 1;
        /// <summary>Offered only from this Postal Rank.</summary>
        public int RankMin { get; init; } = 1;
        /// <summary>Perk ids this one never shares a run with.</summary>
        public IReadOnlyList<string> Excludes { get; init; } = Array.Empty<string>();
        public int MaxStacks { get; init; } = 1;
        public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();

        public bool ExcludesPerk(PerkDef other)
        {
            for (int i = 0; i < Excludes.Count; i++)
                if (Excludes[i] == other.Id) return true;
            return false;
        }

        /// <summary>Exclusion holds in both directions, whichever of the two names the other.</summary>
        public bool ConflictsWith(PerkDef other) => ExcludesPerk(other) || other.ExcludesPerk(this);

        /// <summary>True if any other perk of <paramref name="held"/> and this one exclude each other.</summary>
        public bool ConflictsWithAny(IReadOnlyList<PerkDef> held)
        {
            for (int i = 0; i < held.Count; i++)
                if (!ReferenceEquals(held[i], this) && ConflictsWith(held[i])) return true;
            return false;
        }

        /// <summary>How often this perk is among <paramref name="held"/>.</summary>
        public int StacksIn(IReadOnlyList<PerkDef> held)
        {
            int n = 0;
            for (int i = 0; i < held.Count; i++)
                if (ReferenceEquals(held[i], this)) n++;
            return n;
        }

        /// <summary>How many distinct perks are among <paramref name="held"/> (0 B allocated).</summary>
        public static int DistinctCount(IReadOnlyList<PerkDef> held)
        {
            int n = held.Count;
            if (n <= 1) return n;
            Span<int> seen = stackalloc int[32];
            int count = 0;
            for (int i = 0; i < n; i++)
            {
                var p = held[i];
                bool dup = false;
                if (count < seen.Length)
                {
                    for (int k = 0; k < count; k++)
                        if (ReferenceEquals(held[seen[k]], p)) { dup = true; break; }
                    if (!dup) seen[count++] = i;
                }
                else
                {
                    for (int j = 0; j < i; j++)
                        if (ReferenceEquals(held[j], p)) { dup = true; break; }
                    if (!dup) count++;
                }
            }
            return count;
        }
    }
}
