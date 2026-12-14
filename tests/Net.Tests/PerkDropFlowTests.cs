using System.Linq;
using PerformativeMail.Client;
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
    /// End-to-end multiplayer loopback tests for enemy perk drops, walk-over pickup, 5-perk cap refusal,
    /// team perks, HUD toast &amp; EventFeed, late-join Welcome sync, and Lobby reset (Evan 2026-12-06).
    /// </summary>
    public class PerkDropFlowTests
    {
        private static void Step(ServerRuntime server, params ClientRuntime[] clients)
        {
            for (int i = 0; i < clients.Length; i++) clients[i].Tick();
            server.Tick();
        }

        private static void Pump(int ticks, ServerRuntime server, params ClientRuntime[] clients)
        {
            for (int i = 0; i < ticks; i++) Step(server, clients);
        }

        [Fact]
        public void EnemyPerkDrop_SyncsToAllClients_RespectsCap_ShowsToastAndFeed_AndClearsOnLobby()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 11, Raids = false, ForcedPerks = new[] { "postal_sprint", "union_rep" } }, hub);
            var ada = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            var bob = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bob");

            var adaToast = new PerkToast();
            var bobToast = new PerkToast();
            var adaFeed = new EventFeed { Content = Shared.Content };
            var bobFeed = new EventFeed { Content = Shared.Content };
            ada.EventReceived += ev => { adaToast.OnEvent(ada.World!, ev); adaFeed.OnEvent(ada.World!, ev); };
            bob.EventReceived += ev => { bobToast.OnEvent(bob.World!, ev); bobFeed.OnEvent(bob.World!, ev); };

            Pump(10, server, ada, bob);
            ada.PressGo();
            Pump(6, server, ada, bob);
            ada.PressGo();
            bob.PressGo();
            Pump(6, server, ada, bob);
            Assert.Equal(RunPhase.Delivery, server.World.Run.Phase);

            var sAda = server.World.GetPlayer(ada.World!.LocalId)!;
            var sBob = server.World.GetPlayer(bob.World!.LocalId)!;

            // Cap Ada at 5 personal perks (3x long_legs + 2x big_pockets).
            for (int i = 0; i < 3; i++) Assert.Equal(OpResult.Ok, server.World.GrantPerk(sAda, Shared.Content.Perk("long_legs")));
            for (int i = 0; i < 2; i++) Assert.Equal(OpResult.Ok, server.World.GrantPerk(sAda, Shared.Content.Perk("big_pockets")));
            Pump(4, server, ada, bob);
            Assert.Equal(5, ada.World.LocalPerks.Count);

            // Keep both players away from (26, 28), spawn & kill a guaranteed-drop Horned Giant -> drops Rare Postal Sprint.
            sAda.Move.X = 10f; sAda.Move.Z = 28f;
            sBob.Move.X = 10f; sBob.Move.Z = 28f;
            Pump(4, server, ada, bob);

            var giant = server.World.SpawnEnemy(Shared.Content.Enemy("giant"), 26f, 28f)!;
            giant.GuaranteedPerkDrop = true;
            server.World.DamageEnemy(giant, 99999f, sAda);
            Pump(16, server, ada, bob);

            // Both clients see the exact same perk drop on the ground.
            var adaDrop = Assert.Single(ada.World.PerkDrops.Values);
            var bobDrop = Assert.Single(bob.World.PerkDrops.Values);
            Assert.Equal(adaDrop.Id, bobDrop.Id);
            Assert.Equal("postal_sprint", adaDrop.Perk!.Id);
            Assert.Equal("postal_sprint", bobDrop.Perk!.Id);
            Assert.Equal("RARE · Postal Sprint", HudText.PerkDropLabel(adaDrop.Perk!));

            // Capped Ada walks onto the drop -> refused; Ada sees refusal toast & feed; drop remains for both clients.
            sAda.Move.X = 26f; sAda.Move.Z = 28f;
            Pump(4, server, ada, bob);
            Assert.Single(ada.World.PerkDrops);
            Assert.Single(bob.World.PerkDrops);
            Assert.True(adaToast.Visible && adaToast.Refused);
            Assert.Contains("Personal perk cap (5/5)", adaToast.Headline);
            Assert.Contains(adaFeed.Entries, e => e.Bad && e.Text.Contains("Personal perk cap (5/5)"));

            // Uncapped Bob walks onto the drop -> picked up! Both clients remove the ground drop and show pickup toast.
            sBob.Move.X = 26f; sBob.Move.Z = 28f;
            Pump(6, server, ada, bob);
            Assert.Empty(ada.World.PerkDrops);
            Assert.Empty(bob.World.PerkDrops);
            Assert.Contains(Shared.Content.Perk("postal_sprint"), bob.World.LocalPerks);
            Assert.DoesNotContain(Shared.Content.Perk("postal_sprint"), ada.World.LocalPerks);
            Assert.True(adaToast.Visible && !adaToast.Refused);
            Assert.True(bobToast.Visible && !bobToast.Refused);
            Assert.Equal("Bob picked up Rare: Postal Sprint", adaToast.Headline);
            Assert.Equal("Bob picked up Rare: Postal Sprint", bobToast.Headline);
            Assert.Equal(Shared.Content.Perk("postal_sprint").Description, adaToast.Detail);
            Assert.Contains(adaFeed.Entries, e => e.Good && e.Text == "Bob picked up Rare: Postal Sprint");
            Assert.Contains(bobFeed.Entries, e => e.Good && e.Text == "You picked up Rare: Postal Sprint");
            Assert.Equal("Perks   ·   team 0   ·   yours 1", HudText.PerkTracker(bob.World));
            Assert.Contains("Postal Sprint", HudText.Perks(bob.World));

            // Second forced drop is team perk Union Rep: capped Ada CAN pick it up and BOTH clients receive it.
            sAda.Move.X = 10f; sAda.Move.Z = 28f;
            sBob.Move.X = 10f; sBob.Move.Z = 28f;
            Pump(4, server, ada, bob);

            var giant2 = server.World.SpawnEnemy(Shared.Content.Enemy("giant"), 26f, 28f)!;
            giant2.GuaranteedPerkDrop = true;
            server.World.DamageEnemy(giant2, 99999f, sBob);
            Pump(16, server, ada, bob);

            var teamDrop = Assert.Single(ada.World.PerkDrops.Values);
            Assert.Equal("union_rep", teamDrop.Perk!.Id);
            Assert.Equal("TEAM · UNCOMMON · Union Rep", HudText.PerkDropLabel(teamDrop.Perk!));

            sAda.Move.X = 26f; sAda.Move.Z = 28f;
            Pump(6, server, ada, bob);

            Assert.Empty(ada.World.PerkDrops);
            Assert.Empty(bob.World.PerkDrops);
            Assert.Single(ada.World.TeamPerks);
            Assert.Single(bob.World.TeamPerks);
            Assert.Equal("union_rep", ada.World.TeamPerks[0].Id);
            Assert.Equal("union_rep", bob.World.TeamPerks[0].Id);
            Assert.True(adaToast.Team && bobToast.Team);
            Assert.Equal("Team perk: Union Rep — Uncommon (Ada)", adaToast.Headline);
            Assert.Equal("Team perk: Union Rep — Uncommon (Ada)", bobToast.Headline);
            Assert.Equal("Perks   ·   team 1   ·   yours 5", HudText.PerkTracker(ada.World));
            Assert.Equal("Perks   ·   team 1   ·   yours 1", HudText.PerkTracker(bob.World));
            Assert.Contains("Union Rep", HudText.Perks(ada.World));
            Assert.Contains("Union Rep", HudText.Perks(bob.World));

            // Toast expires cleanly after PickupSeconds.
            adaToast.Update(PerkToast.PickupSeconds + 0.1);
            Assert.False(adaToast.Visible);

            // Returning to Lobby (via Results -> ContinueRun) clears all perks, drops, and active toast.
            server.World.SpawnPerkDrop(Shared.Content.Perk("long_legs"), 30f, 28f);
            Pump(4, server, ada, bob);
            Assert.Single(ada.World.PerkDrops);
            server.World.DamagePostOffice(99999f);
            Pump(6, server, ada, bob);
            Assert.Equal(RunPhase.Results, ada.World.Global.Phase);
            ada.PressGo();
            Pump(8, server, ada, bob);
            Assert.Equal(RunPhase.Lobby, ada.World.Global.Phase);
            Assert.Empty(ada.World.LocalPerks);
            Assert.Empty(ada.World.TeamPerks);
            Assert.Empty(ada.World.PerkDrops);
            Assert.False(bobToast.Visible);
            Assert.Equal(0, ada.BadPackets + bob.BadPackets + ada.ContainerDesyncs + bob.ContainerDesyncs);
        }

        [Fact]
        public void LateJoiner_ReceivesActiveGroundPerkDropsInWelcome()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 22, Raids = false, QuickStart = true, ForcedPerks = new[] { "postal_sprint" } }, hub);
            var host = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            Pump(10, server, host);

            var sHost = server.World.GetPlayer(host.World!.LocalId)!;
            sHost.Move.X = 10f; sHost.Move.Z = 28f;
            var drop = server.World.SpawnPerkDrop(Shared.Content.Perk("postal_sprint"), 28f, 28f);
            Pump(4, server, host);
            Assert.Single(host.World.PerkDrops);

            // A guest joins AFTER the perk drop spawned -> WelcomeMsg delivers the ground drop.
            var guest = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bob");
            Pump(10, server, host, guest);
            var seen = Assert.Single(guest.World!.PerkDrops.Values);
            Assert.Equal(drop.Id, seen.Id);
            Assert.Equal("postal_sprint", seen.Perk!.Id);
            Assert.Equal(28f, seen.X, 2);
            Assert.Equal(28f, seen.Z, 2);
            Assert.Equal(0, guest.BadPackets + guest.ContainerDesyncs);
        }
    }
}
