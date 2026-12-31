using System;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Client.Menu;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// End-to-end codex, Perk choice mode, HUD, and client-server stat-sync tests for story ML-52 part 2
    /// (10 new perks across Common/Uncommon/Rare and Personal/Team scopes).
    /// </summary>
    public class NewPerksFlowTests
    {
        private static void Pump(int ticks, ServerRuntime server, params ClientRuntime[] clients)
        {
            for (int i = 0; i < ticks; i++)
            {
                foreach (var c in clients) c.Tick();
                server.Tick();
            }
        }

        [Fact]
        public void PerkCodex_IncludesAllTenNewPerks_WithExpectedScopesDescriptionsMaxStacksAndRarityCounts()
        {
            var groups = PerkCodex.Build(Shared.Content);
            Assert.Equal(3, groups.Count);
            Assert.Equal(17, groups.Single(g => g.Rarity == PerkRarity.Common).Entries.Count);
            Assert.Equal(14, groups.Single(g => g.Rarity == PerkRarity.Uncommon).Entries.Count);
            Assert.Equal(8, groups.Single(g => g.Rarity == PerkRarity.Rare).Entries.Count);
            Assert.Equal(39, groups.Sum(g => g.Entries.Count));

            var byId = groups.SelectMany(g => g.Entries).ToDictionary(e => e.Id, StringComparer.Ordinal);

            var expected = new (string Id, string Name, PerkRarity Rarity, bool Team, int MaxStacks)[]
            {
                ("quick_draw", "Quick Draw", PerkRarity.Common, false, 100),
                ("thrifty_stamps", "Thrifty Stamps", PerkRarity.Common, false, 100),
                ("coffee_break", "Coffee Break", PerkRarity.Common, false, 100),
                ("good_pr", "Good PR", PerkRarity.Common, true, 100),
                ("scatter_shot", "Scatter Shot", PerkRarity.Uncommon, false, 100),
                ("field_mechanic", "Field Mechanic", PerkRarity.Uncommon, false, 100),
                ("express_fleet", "Express Fleet", PerkRarity.Uncommon, true, 100),
                ("piercing_postage", "Piercing Postage", PerkRarity.Rare, false, 100),
                ("militia_drill", "Militia Drill", PerkRarity.Rare, true, 100),
                ("hazard_pay", "Hazard Pay", PerkRarity.Rare, true, 100),
            };

            foreach (var (id, name, rarity, team, maxStacks) in expected)
            {
                Assert.True(byId.TryGetValue(id, out var entry), $"missing codex entry '{id}'");
                Assert.Equal(name, entry!.Name);
                Assert.Equal(rarity, entry.Rarity);
                Assert.Equal(team, entry.Team);
                Assert.Equal(team ? "Team" : "Personal", entry.Scope);
                Assert.Equal(maxStacks, entry.MaxStacks);
                Assert.Equal("Max stacks: 100", PerkCodex.StacksText(entry.MaxStacks));
                Assert.False(string.IsNullOrWhiteSpace(entry.Description));
                Assert.Contains("per stack", entry.Description, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Fact]
        public void NewWeaponAndTeamPerks_WorkThroughPerkChoice_SyncToAllClientsAndUpdateHudAmmoAndStats()
        {
            var hub = new LoopbackHub();
            var content = Shared.Content;
            var server = new ServerRuntime(content, new SimSettings { Seed = 52, Raids = false, QuickStart = true, PerkChoice = true }, hub);
            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada", rank: 20);
            var bob = new ClientRuntime(content, hub.CreateClient(), "Bob", rank: 20);
            var adaToast = new PerkToast();
            var bobToast = new PerkToast();
            ada.EventReceived += ev => adaToast.OnEvent(ada.World!, ev);
            bob.EventReceived += ev => bobToast.OnEvent(bob.World!, ev);
            Pump(10, server, ada, bob);

            var sAda = server.World.GetPlayer(ada.World!.LocalId)!;
            var sBob = server.World.GetPlayer(bob.World!.LocalId)!;
            sAda.Move.X = 26f; sAda.Move.Z = 28f;
            sBob.Move.X = 10f; sBob.Move.Z = 28f;

            // Give Ada a Stamp Shooter + 1 Stone -> 10 shots shown before Thrifty Stamps.
            var stamp = content.Item("stamp_shooter");
            Assert.True(server.World.Give(sAda.Hotbar, ItemStack.OfItem(stamp, 1)));
            Assert.True(server.World.Give(sAda.Inventory, ItemStack.OfItem(content.Item("stone"), 1)));
            Pump(6, server, ada, bob);
            Assert.Equal(10, ada.WeaponShots(stamp));

            // 1. Common choice drop: Ada chooses Quick Draw -> client & server WeaponFireRate == 1.125x.
            var quickDraw = content.Perk("quick_draw");
            server.World.SpawnPerkChoiceDrop(PerkRarity.Common, 26f, 28f);
            Pump(20, server, ada, bob);
            Assert.True(ada.World.PerkChoiceOpen);
            Assert.Contains(quickDraw, ada.World.ActivePerkChoice!.Options);
            Assert.NotEqual(0u, ada.ConfirmPerkChoice(quickDraw));
            Pump(6, server, ada, bob);
            Assert.Equal(1.125f, ada.World.LocalStat(Stat.WeaponFireRate, 1f), 4);
            Assert.Equal("Ada picked up Common: Quick Draw", bobToast.Headline);

            // 2. Grant 4 stacks of Thrifty Stamps to Ada -> client WeaponShots updates immediately from 10 to 15!
            var thrifty = content.Perk("thrifty_stamps");
            for (int i = 0; i < 4; i++) Assert.Equal(OpResult.Ok, server.World.GrantPerk(sAda, thrifty));
            Pump(6, server, ada, bob);
            Assert.Equal(1.5f, ada.World.LocalStat(Stat.AmmoEfficiency, 1f), 4);
            Assert.Equal(15, ada.WeaponShots(stamp));

            // 3. Rare team perk Militia Drill via choice drop + stacking: applies to Ada, Bob, AND late-joining Cara!
            var drill = content.Perk("militia_drill");
            server.World.SpawnPerkChoiceDrop(PerkRarity.Rare, 26f, 28f);
            Pump(20, server, ada, bob);
            Assert.True(ada.World.PerkChoiceOpen);
            Assert.Contains(drill, ada.World.ActivePerkChoice!.Options);
            Assert.NotEqual(0u, ada.ConfirmPerkChoice(drill));
            Pump(6, server, ada, bob);

            for (int i = 1; i < 4; i++) Assert.Equal(OpResult.Ok, server.World.GrantPerk(sBob, drill));
            Pump(8, server, ada, bob);

            var cara = new ClientRuntime(content, hub.CreateClient(), "Cara", rank: 20);
            Pump(10, server, ada, bob, cara);

            foreach (var w in new[] { ada.World, bob.World!, cara.World! })
            {
                Assert.Equal(4, drill.StacksIn(w.TeamPerks));
                Assert.Equal(1.30f, w.LocalStat(Stat.MeleeDamage, 1f), 4);
                Assert.Contains("Militia Drill x4", HudText.Perks(w));
            }
            // Ada has Militia Drill (4 stk = +30%) + Quick Draw (1 stk = +12.5%) = 1.425x WeaponFireRate;
            // Bob and Cara have Militia Drill alone = 1.30x WeaponFireRate.
            Assert.Equal(1.425f, ada.World.LocalStat(Stat.WeaponFireRate, 1f), 4);
            Assert.Equal(1.30f, bob.World!.LocalStat(Stat.WeaponFireRate, 1f), 4);
            Assert.Equal(1.30f, cara.World!.LocalStat(Stat.WeaponFireRate, 1f), 4);
            Assert.Equal(0, ada.BadPackets + bob.BadPackets + cara.BadPackets + ada.ContainerDesyncs + bob.ContainerDesyncs + cara.ContainerDesyncs);
        }
    }
}
