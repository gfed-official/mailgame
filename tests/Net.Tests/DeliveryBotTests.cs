using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Client.Bot;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>The load test's bot (M5 story 3): mail no house takes does not send it to and fro at the Intake.</summary>
    public class DeliveryBotTests
    {
        [Fact]
        public void MailForNoHouse_GoesBackIntoTheIntake_AndTheBotDoesNotOpenItAgainAndAgain()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 3, QuickStart = true, Raids = false }, hub);
            var client = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bot");
            var bot = new DeliveryBot(client);
            server.Profile = new ServerTickProfile();
            for (int t = 0; t < 30; t++) { bot.Tick(); client.Tick(); server.Tick(); }
            var w = server.World;
            var me = w.Players.Single();
            // A whole trip's worth of mail for an address the map has no house for.
            var kind = Shared.Content.MailKind("letter");
            for (uint i = 0; i < 8; i++)
                Assert.True(w.Give(me.Inventory, ItemStack.OfMail(new MailItem { Id = 970100 + i * 10, Kind = kind.Index, Address = new AddressId(9, 9, 900 + (int)i), Value = 1, SpawnShift = 1, DeadlineShift = 2 })));
            server.Profile.Reset();
            for (int t = 0; t < 30 * 20; t++) { bot.Tick(); client.Tick(); server.Tick(); }
            Assert.DoesNotContain(me.Inventory.Entries.Concat(me.Hotbar.Entries), e => e.Stack.Kind == StackKind.Mail && w.Map.FindDestination(e.Stack.Address) == null);
            // A few requests a trip (open, take, close, deliver), not an open and a close every few ticks.
            Assert.InRange(server.Profile.SentCount.GetValueOrDefault("RequestResultEvent"), 1, 100);
            Assert.True(bot.StacksDelivered > 0);
        }
    }
}
