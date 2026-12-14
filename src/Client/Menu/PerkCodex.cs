using System;
using System.Collections.Generic;
using System.Globalization;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Perks;

namespace PerformativeMail.Client.Menu
{
    /// <summary>One perk entry displayed in the Main Menu's Perk codex (doc 09 §2.14).</summary>
    public sealed class PerkCodexEntry
    {
        public string Id { get; }
        public string Name { get; }
        public string Scope { get; }
        public bool Team { get; }
        public string Description { get; }
        public int MaxStacks { get; }
        public PerkRarity Rarity { get; }

        public PerkCodexEntry(string id, string name, bool team, string description, int maxStacks, PerkRarity rarity)
        {
            Id = id;
            Name = name;
            Team = team;
            Scope = PerkCodex.ScopeText(team);
            Description = description;
            MaxStacks = maxStacks;
            Rarity = rarity;
        }
    }

    /// <summary>One rarity section of the Perk codex (Common, Uncommon, Rare).</summary>
    public sealed class PerkCodexGroup
    {
        public PerkRarity Rarity { get; }
        public string Title { get; }
        public IReadOnlyList<PerkCodexEntry> Entries { get; }

        public PerkCodexGroup(PerkRarity rarity, string title, IReadOnlyList<PerkCodexEntry> entries)
        {
            Rarity = rarity;
            Title = title;
            Entries = entries;
        }
    }

    /// <summary>
    /// Godot-free model for the Main Menu's Perk codex (doc 09 §2.14): reads every perk from
    /// <see cref="ContentDb.Perks"/>, groups them by <see cref="PerkRarity"/> in enum order
    /// (Common, Uncommon, Rare; omitting empty rarities), and sorts entries deterministically by
    /// name (ordinal, case-insensitive) then id.
    /// </summary>
    public static class PerkCodex
    {
        private static readonly PerkRarity[] OrderedRarities = BuildOrderedRarities();

        private static PerkRarity[] BuildOrderedRarities()
        {
            var values = Enum.GetValues<PerkRarity>();
            Array.Sort(values, static (a, b) => ((byte)a).CompareTo((byte)b));
            return values;
        }

        /// <summary>Display scope text ("Team" or "Personal").</summary>
        public static string ScopeText(bool team) => team ? "Team" : "Personal";

        /// <summary>Display title for a rarity section ("Common", "Uncommon", "Rare").</summary>
        public static string RarityTitle(PerkRarity rarity) => rarity switch
        {
            PerkRarity.Common => "Common",
            PerkRarity.Uncommon => "Uncommon",
            PerkRarity.Rare => "Rare",
            _ => rarity.ToString(),
        };

        /// <summary>Display stacks text for a codex entry (e.g. "Max stacks: 100" for stackable perks or "Max stacks: 1" for rule/unlock perks).</summary>
        public static string StacksText(int maxStacks) =>
            string.Create(CultureInfo.InvariantCulture, $"Max stacks: {maxStacks}");

        /// <summary>Display perk count text for a rarity group (e.g. "13 perks" or "1 perk").</summary>
        public static string CountText(int count) =>
            count == 1 ? "1 perk" : string.Create(CultureInfo.InvariantCulture, $"{count} perks");

        /// <summary>Builds the codex groups from <paramref name="content"/>'s loaded perks.</summary>
        public static IReadOnlyList<PerkCodexGroup> Build(ContentDb content)
        {
            ArgumentNullException.ThrowIfNull(content);
            return Build(content.Perks);
        }

        /// <summary>Builds the codex groups from an arbitrary list of perk definitions.</summary>
        public static IReadOnlyList<PerkCodexGroup> Build(IReadOnlyList<PerkDef> perks)
        {
            ArgumentNullException.ThrowIfNull(perks);
            var groups = new List<PerkCodexGroup>(OrderedRarities.Length);
            for (int r = 0; r < OrderedRarities.Length; r++)
            {
                PerkRarity rarity = OrderedRarities[r];
                var entries = new List<PerkCodexEntry>();
                for (int i = 0; i < perks.Count; i++)
                {
                    var p = perks[i];
                    if (p.Rarity != rarity) continue;
                    entries.Add(new PerkCodexEntry(p.Id, p.Name, p.Team, p.Description, p.MaxStacks, p.Rarity));
                }
                if (entries.Count == 0) continue;
                entries.Sort(CompareEntries);
                groups.Add(new PerkCodexGroup(rarity, RarityTitle(rarity), entries));
            }
            return groups;
        }

        private static int CompareEntries(PerkCodexEntry a, PerkCodexEntry b)
        {
            int cmp = StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Id, b.Id);
        }
    }
}
