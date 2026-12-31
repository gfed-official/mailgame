using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client.Menu;
using PerformativeMail.Client.Meta;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Perks;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Godot-free tests for the Main Menu Perk codex model (<see cref="PerkCodex"/>) and
    /// <see cref="MainMenuController"/> Perks navigation (doc 09 §2.1, §2.14).
    /// </summary>
    public class PerkCodexTests
    {
        private static ContentDb Content => Shared.Content;

        [Fact]
        public void Build_ContentDb_IncludesEveryPerkExactlyOnceAndIsDeterministic()
        {
            var first = PerkCodex.Build(Content);
            var second = PerkCodex.Build(Content);

            Assert.True(Content.Perks.Count > 0);
            Assert.Equal(Content.Perks.Count, first.Sum(g => g.Entries.Count));

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in first)
            {
                foreach (var entry in group.Entries)
                    Assert.True(seen.Add(entry.Id), $"duplicate perk '{entry.Id}' in codex");
            }

            Assert.Equal(Content.Perks.Count, seen.Count);
            foreach (var perk in Content.Perks)
                Assert.Contains(perk.Id, seen);

            // Two calls on the same ContentDb produce identical group and entry order.
            Assert.Equal(first.Count, second.Count);
            for (int g = 0; g < first.Count; g++)
            {
                Assert.Equal(first[g].Rarity, second[g].Rarity);
                Assert.Equal(first[g].Title, second[g].Title);
                Assert.Equal(
                    first[g].Entries.Select(e => e.Id).ToArray(),
                    second[g].Entries.Select(e => e.Id).ToArray());
            }
        }

        [Fact]
        public void Build_ContentDb_OrdersGroupsCommonUncommonRareWithMatchingRarities()
        {
            var groups = PerkCodex.Build(Content);

            Assert.Equal(
                new[] { PerkRarity.Common, PerkRarity.Uncommon, PerkRarity.Rare },
                groups.Select(g => g.Rarity).ToArray());
            Assert.Equal(
                new[] { "Common", "Uncommon", "Rare" },
                groups.Select(g => g.Title).ToArray());

            foreach (var group in groups)
            {
                int expectedCount = Content.Perks.Count(p => p.Rarity == group.Rarity);
                Assert.Equal(expectedCount, group.Entries.Count);
                Assert.All(group.Entries, entry => Assert.Equal(group.Rarity, entry.Rarity));
            }
        }

        [Fact]
        public void Build_ContentDb_SortsEntriesWithinEachGroupByNameIgnoreCaseThenId()
        {
            var groups = PerkCodex.Build(Content);

            foreach (var group in groups)
            {
                for (int i = 1; i < group.Entries.Count; i++)
                {
                    var prev = group.Entries[i - 1];
                    var curr = group.Entries[i];
                    int nameCmp = StringComparer.OrdinalIgnoreCase.Compare(prev.Name, curr.Name);
                    Assert.True(
                        nameCmp < 0 || (nameCmp == 0 && StringComparer.Ordinal.Compare(prev.Id, curr.Id) < 0),
                        $"group {group.Title} out of order: '{prev.Name}' ({prev.Id}) before '{curr.Name}' ({curr.Id})");
                }
            }
        }

        [Fact]
        public void Build_ContentDb_CopiesAllFieldsAndFormatsScopeStacksAndCounts()
        {
            var groups = PerkCodex.Build(Content);
            var byId = groups.SelectMany(g => g.Entries).ToDictionary(e => e.Id, StringComparer.Ordinal);

            foreach (var def in Content.Perks)
            {
                Assert.True(byId.TryGetValue(def.Id, out var entry), $"missing perk '{def.Id}'");
                Assert.Equal(def.Name, entry!.Name);
                Assert.Equal(def.Description, entry.Description);
                Assert.Equal(def.MaxStacks, entry.MaxStacks);
                Assert.Equal(def.Team, entry.Team);
                Assert.Equal(def.Team ? "Team" : "Personal", entry.Scope);
                Assert.Equal(def.Rarity, entry.Rarity);
            }

            // Spot-check stackable personal perk (long_legs).
            var longLegs = byId["long_legs"];
            Assert.Equal("Long Legs", longLegs.Name);
            Assert.Equal("+3% move speed per stack.", longLegs.Description);
            Assert.False(longLegs.Team);
            Assert.Equal("Personal", longLegs.Scope);
            Assert.Equal(100, longLegs.MaxStacks);
            Assert.Equal(PerkRarity.Common, longLegs.Rarity);
            Assert.Equal("Max stacks: 100", PerkCodex.StacksText(longLegs.MaxStacks));

            // Spot-check stackable team perk (express_lane) and rule team perk (insured).
            var expressLane = byId["express_lane"];
            Assert.Equal("Express Lane", expressLane.Name);
            Assert.Equal("Belt speed +12.5% per stack.", expressLane.Description);
            Assert.True(expressLane.Team);
            Assert.Equal("Team", expressLane.Scope);
            Assert.Equal(100, expressLane.MaxStacks);
            Assert.Equal(PerkRarity.Uncommon, expressLane.Rarity);
            Assert.Equal("Max stacks: 100", PerkCodex.StacksText(expressLane.MaxStacks));

            var insured = byId["insured"];
            Assert.Equal("Insured", insured.Name);
            Assert.Equal("Destroyed constructs rebuild free at the next Prep.", insured.Description);
            Assert.True(insured.Team);
            Assert.Equal("Team", insured.Scope);
            Assert.Equal(1, insured.MaxStacks);
            Assert.Equal(PerkRarity.Rare, insured.Rarity);
            Assert.Equal("Max stacks: 1", PerkCodex.StacksText(insured.MaxStacks));

            Assert.Equal("0 perks", PerkCodex.CountText(0));
            Assert.Equal("1 perk", PerkCodex.CountText(1));
            Assert.Equal("13 perks", PerkCodex.CountText(13));
        }

        [Fact]
        public void Build_CustomPerkList_DerivesFromInputOmitsEmptyRaritiesAndBreaksNameTiesById()
        {
            Assert.Empty(PerkCodex.Build(Array.Empty<PerkDef>()));

            var custom = new[]
            {
                new PerkDef { Id = "z_common", Name = "zebra stride", Description = "Fast feet.", Team = false, Rarity = PerkRarity.Common, MaxStacks = 4 },
                new PerkDef { Id = "tie_b", Name = "Twin Boost", Description = "Second twin.", Team = true, Rarity = PerkRarity.Common, MaxStacks = 1 },
                new PerkDef { Id = "tie_a", Name = "twin boost", Description = "First twin.", Team = false, Rarity = PerkRarity.Common, MaxStacks = 2 },
                new PerkDef { Id = "a_common", Name = "Anchor", Description = "Steady.", Team = true, Rarity = PerkRarity.Common, MaxStacks = 1 },
                new PerkDef { Id = "only_rare", Name = "Golden Stamp", Description = "Rare effect.", Team = true, Rarity = PerkRarity.Rare, MaxStacks = 1 },
            };

            var groups = PerkCodex.Build(custom);

            // Uncommon had no perks so only Common and Rare are returned.
            Assert.Equal(new[] { PerkRarity.Common, PerkRarity.Rare }, groups.Select(g => g.Rarity).ToArray());
            Assert.Equal(new[] { "Common", "Rare" }, groups.Select(g => g.Title).ToArray());

            Assert.Equal(
                new[] { "a_common", "tie_a", "tie_b", "z_common" },
                groups[0].Entries.Select(e => e.Id).ToArray());
            Assert.Single(groups[1].Entries);
            Assert.Equal("only_rare", groups[1].Entries[0].Id);
            Assert.Equal("Golden Stamp", groups[1].Entries[0].Name);
            Assert.Equal("Rare effect.", groups[1].Entries[0].Description);
            Assert.Equal("Team", groups[1].Entries[0].Scope);
            Assert.Equal(4, groups[0].Entries[3].MaxStacks);
        }

        [Fact]
        public void MainMenuController_OpenPerks_NavigatesClearsStatusNoticeAndExposesCodexGroups()
        {
            var profile = MetaProfile.Create("Postie");
            var store = new MemoryProfileStore();
            var menu = new MainMenuController(Content, profile, store);

            int stateChanges = 0;
            menu.StateChanged += () => stateChanges++;

            menu.OnReturnedFromSession("Disconnected from host");
            Assert.Equal("Disconnected from host", menu.StatusNotice);
            stateChanges = 0;

            menu.OpenPerks();
            Assert.Equal(MainMenuView.Perks, menu.View);
            Assert.Null(menu.StatusNotice);
            Assert.Equal(1, stateChanges);

            menu.Back();
            Assert.Equal(MainMenuView.Home, menu.View);
            Assert.Equal(2, stateChanges);

            menu.OpenPerks();
            Assert.Equal(MainMenuView.Perks, menu.View);
            menu.HandleEscape();
            Assert.Equal(MainMenuView.Home, menu.View);

            // Lazily cached once and identical to PerkCodex.Build(Content).
            var groups = menu.PerkCodexGroups;
            Assert.Same(groups, menu.PerkCodexGroups);
            var rebuilt = PerkCodex.Build(Content);
            Assert.Equal(rebuilt.Count, groups.Count);
            for (int g = 0; g < rebuilt.Count; g++)
            {
                Assert.Equal(rebuilt[g].Rarity, groups[g].Rarity);
                Assert.Equal(rebuilt[g].Title, groups[g].Title);
                Assert.Equal(rebuilt[g].Entries.Count, groups[g].Entries.Count);
                for (int i = 0; i < rebuilt[g].Entries.Count; i++)
                {
                    Assert.Equal(rebuilt[g].Entries[i].Id, groups[g].Entries[i].Id);
                    Assert.Equal(rebuilt[g].Entries[i].Name, groups[g].Entries[i].Name);
                    Assert.Equal(rebuilt[g].Entries[i].Scope, groups[g].Entries[i].Scope);
                    Assert.Equal(rebuilt[g].Entries[i].Description, groups[g].Entries[i].Description);
                    Assert.Equal(rebuilt[g].Entries[i].MaxStacks, groups[g].Entries[i].MaxStacks);
                    Assert.Equal(rebuilt[g].Entries[i].Rarity, groups[g].Entries[i].Rarity);
                }
            }
        }
    }
}
