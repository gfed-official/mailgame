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
    /// End-to-end networked, HUD, and codex tests for story ML-51 (100-stack perk rebalance,
    /// team perk stacking + late-join Welcome sync, distinct 5-personal cap in chooser HUD,
    /// and rebalanced codex descriptions).
    /// </summary>
    public class PerkRebalanceFlowTests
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
        public void TeamPerkStacking_SyncsAcrossClientsAndLateJoinWelcome_WithPredictionParity()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 51, Raids = false, QuickStart = true }, hub);
            var ada = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            var bob = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bob");
            var adaToast = new PerkToast();
            var bobToast = new PerkToast();
            ada.EventReceived += ev => adaToast.OnEvent(ada.World!, ev);
            bob.EventReceived += ev => bobToast.OnEvent(bob.World!, ev);
            Pump(10, server, ada, bob);

            var sAda = server.World.GetPlayer(ada.World!.LocalId)!;
            var sBob = server.World.GetPlayer(bob.World!.LocalId)!;
            var expressLane = Shared.Content.Perk("express_lane");
            var unionRep = Shared.Content.Perk("union_rep");
            var bulkMailer = Shared.Content.Perk("bulk_mailer");

            // Grant 4 stacks each of 3 stackable team perks across both players.
            for (int i = 0; i < 2; i++)
            {
                Assert.Equal(OpResult.Ok, server.World.GrantPerk(sAda, expressLane));
                Assert.Equal(OpResult.Ok, server.World.GrantPerk(sBob, expressLane));
                Assert.Equal(OpResult.Ok, server.World.GrantPerk(sAda, unionRep));
                Assert.Equal(OpResult.Ok, server.World.GrantPerk(sBob, unionRep));
                Assert.Equal(OpResult.Ok, server.World.GrantPerk(sAda, bulkMailer));
                Assert.Equal(OpResult.Ok, server.World.GrantPerk(sBob, bulkMailer));
            }
            Pump(10, server, ada, bob);

            // Both connected clients see all 12 team stacks and match server stat values exactly.
            foreach (var w in new[] { ada.World, bob.World! })
            {
                Assert.Equal(12, w.TeamPerks.Count);
                Assert.Equal(4, expressLane.StacksIn(w.TeamPerks));
                Assert.Equal(4, unionRep.StacksIn(w.TeamPerks));
                Assert.Equal(4, bulkMailer.StacksIn(w.TeamPerks));
                Assert.Equal(1.5f, w.LocalStat(Stat.BeltSpeed, 1f), 4);
                Assert.Equal(0.9f, w.LocalStat(Stat.Quota, 1f), 4);
                Assert.Equal(2.0f, w.MailStackMult, 4);
                Assert.Contains("Express Lane x4", HudText.Perks(w));
                Assert.Contains("Union Rep x4", HudText.Perks(w));
                Assert.Contains("Bulk Mailer x4", HudText.Perks(w));
            }
            // Latest pickup toast reflects stack count (Bulk Mailer x4).
            Assert.Equal("Team perk: Bulk Mailer x4 — Uncommon (Bob)", adaToast.Headline);
            Assert.Equal("Team perk: Bulk Mailer x4 — Uncommon (Bob)", bobToast.Headline);

            // A 3rd late-joining client receives all 12 team stacks cleanly via WelcomeMsg (m5.12 List16).
            var cara = new ClientRuntime(Shared.Content, hub.CreateClient(), "Cara");
            Pump(10, server, ada, bob, cara);
            Assert.Equal(12, cara.World!.TeamPerks.Count);
            Assert.Equal(4, expressLane.StacksIn(cara.World.TeamPerks));
            Assert.Equal(1.5f, cara.World.LocalStat(Stat.BeltSpeed, 1f), 4);
            Assert.Equal(2.0f, cara.World.MailStackMult, 4);
            Assert.Equal(0, ada.BadPackets + bob.BadPackets + cara.BadPackets + ada.ContainerDesyncs + bob.ContainerDesyncs + cara.ContainerDesyncs);
        }

        [Fact]
        public void DistinctPersonalCap_AndChooserHudFormatting_ShowDistinctCountAndTeamStacks()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 61, Raids = false, QuickStart = true, PerkChoice = true }, hub);
            var ada = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            Pump(10, server, ada);

            var sAda = server.World.GetPlayer(ada.World!.LocalId)!;
            var legs = Shared.Content.Perk("long_legs");
            var unionRep = Shared.Content.Perk("union_rep");
            var grace = Shared.Content.Perk("grace_period");
            var bunny = Shared.Content.Perk("bunny_hop");

            // Give Ada 5 distinct personal perks, with 10 stacks of long_legs (14 total personal stacks, 5 distinct).
            foreach (string id in new[] { "big_pockets", "quick_hands", "strong_back", "bunny_hop" })
                Assert.Equal(OpResult.Ok, server.World.GrantPerk(sAda, Shared.Content.Perk(id)));
            for (int i = 0; i < 10; i++)
                Assert.Equal(OpResult.Ok, server.World.GrantPerk(sAda, legs));
            for (int i = 0; i < 3; i++)
                Assert.Equal(OpResult.Ok, server.World.GrantPerk(sAda, unionRep));
            Pump(8, server, ada);

            Assert.Equal(14, ada.World.LocalPerks.Count);
            Assert.Equal(5, PerkDef.DistinctCount(ada.World.LocalPerks));
            Assert.True(ada.World.AtPersonalCap(ada.World.Players[ada.World.LocalId]));

            // Chooser subtitle reports DISTINCT personal cap (5/5), not total stack count (14/5).
            string sub = HudText.PerkChooserSubtitle(ada.World, 4);
            Assert.Contains("Personal 5/5", sub);
            Assert.DoesNotContain("14/5", sub);

            // Scope badges show current/max stacks for both stackable team and stackable personal perks, and plain scope for maxStacks 1.
            Assert.Equal("Team (3/100)", HudText.PerkChooserScopeTag(ada.World, unionRep));
            Assert.Equal("Team", HudText.PerkChooserScopeTag(ada.World, grace));
            Assert.Equal("Personal (10/100)", HudText.PerkChooserScopeTag(ada.World, legs));
            Assert.Equal("Personal", HudText.PerkChooserScopeTag(ada.World, bunny));

            // Walking onto a Common choice drop opens chooser STILL offering owned long_legs (10/100) even at 5/5 distinct personal perks!
            sAda.Move.X = 26f; sAda.Move.Z = 28f;
            server.World.SpawnPerkChoiceDrop(PerkRarity.Common, 26f, 28f);
            Pump(20, server, ada);
            Assert.True(ada.World.PerkChoiceOpen);
            Assert.Contains(legs, ada.World.ActivePerkChoice!.Options);
            Assert.NotEqual(0u, ada.ConfirmPerkChoice(legs));
            Pump(6, server, ada);
            Assert.Equal(11, legs.StacksIn(ada.World.LocalPerks));
            Assert.Equal(0, ada.BadPackets + ada.ContainerDesyncs);
        }

        [Fact]
        public void PerkCodex_ShowsMaxStacks100AndPerStackDescriptions_WithoutStaleNumbers()
        {
            var groups = PerkCodex.Build(Shared.Content);
            var entries = groups.SelectMany(g => g.Entries).ToList();
            Assert.Equal(Shared.Content.Perks.Count, entries.Count);

            foreach (var entry in entries)
            {
                Assert.DoesNotContain("unique per run", entry.Description, System.StringComparison.OrdinalIgnoreCase);
                if (entry.MaxStacks == 100)
                {
                    Assert.Equal("Max stacks: 100", PerkCodex.StacksText(entry.MaxStacks));
                    Assert.Contains("per stack", entry.Description, System.StringComparison.OrdinalIgnoreCase);
                }
                else if (entry.Id == "big_pockets")
                {
                    Assert.Equal("Max stacks: 4", PerkCodex.StacksText(entry.MaxStacks));
                    Assert.Equal("+1 inventory row per stack (max +4).", entry.Description);
                }
                else
                {
                    Assert.Equal(1, entry.MaxStacks);
                    Assert.Equal("Max stacks: 1", PerkCodex.StacksText(entry.MaxStacks));
                }
            }

            // Spot-check that both personal and team stackables show 100 max stacks and rebalanced per-stack values.
            var byId = entries.ToDictionary(e => e.Id);
            Assert.Equal((100, "+3% move speed per stack."), (byId["long_legs"].MaxStacks, byId["long_legs"].Description));
            Assert.Equal((100, "Belt speed +12.5% per stack."), (byId["express_lane"].MaxStacks, byId["express_lane"].Description));
            Assert.Equal((100, "Quota -2.5% per stack."), (byId["union_rep"].MaxStacks, byId["union_rep"].Description));
            Assert.Equal((100, "Raid warning +5 s per stack."), (byId["early_warning"].MaxStacks, byId["early_warning"].Description));
            Assert.Equal((1, "Destroyed constructs rebuild free at the next Prep."), (byId["insured"].MaxStacks, byId["insured"].Description));
        }
    }
}
