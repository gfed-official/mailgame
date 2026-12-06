using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// End-to-end backpack flows over the loopback wire: kit equip sync, shop buy &amp; EQUIPPED state,
    /// optimistic prediction on the backpack grid, F deliver-all from backpack, and 120 s rejoin grace.
    /// </summary>
    public class BackpackFlowTests
    {
        private const ulong AdaAccount = 0xADA01, BoAccount = 0xB002;
        private uint _nextMailId = 940000;

        [Fact]
        public void KitBackpack_SyncsToClient_ShopShowsEquipped_AndPredictionWorksAcrossAllThreePockets()
        {
            var hub = new LoopbackHub();
            var content = Shared.Content;
            var server = new ServerRuntime(content, new SimSettings { Seed = 3, Raids = false, Draft = false, StartingKits = true }, hub);
            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada", account: AdaAccount);
            void Run(int ticks) { for (int i = 0; i < ticks; i++) { ada.Tick(); server.Tick(); } }

            Run(10);
            Assert.Equal(ClientState.Joined, ada.State);
            var world = ada.World!;
            Assert.False(world.HasBackpack);

            // Start run: Land kit equips backpack on both server and client.
            Assert.NotEqual(0u, ada.PressGo());
            Run(10);
            Assert.Equal(RunPhase.Prep, server.World.Run.Phase);
            Assert.True(world.HasBackpack);
            Assert.NotNull(world.ActiveBackpack);

            // Shop tile shows backpack as AlreadyOwned / EQUIPPED.
            var bpShop = content.ShopItem("backpack");
            Assert.Equal(OpResult.AlreadyOwned, world.ShopState(bpShop));
            Assert.Equal("EQUIPPED", HudText.ShopTag(world, bpShop));
            Assert.Equal("Equipped", HudText.ShopNote(world, bpShop));
            Assert.Equal(HudText.ShopSection.Tools, HudText.ShopSectionOf(bpShop));

            // Optimistic drag/move from Inventory into Backpack shows pending immediately and confirms with zero desyncs.
            var axe = world.Inventory.Entries.First();
            uint req = ada.Move(world.InventoryId, axe.EntryId, world.BackpackId, 2, 0);
            Assert.NotEqual(0u, req);
            Assert.NotNull(world.Backpack!.Get(axe.EntryId));
            Assert.True(world.Prediction.IsPending(world.BackpackId, world.Backpack.Get(axe.EntryId)!));
            Assert.Null(world.Containers[world.BackpackId].Get(axe.EntryId));

            Run(10);
            Assert.Equal(0, world.Prediction.PendingCount);
            var serverAda = server.World.GetPlayer(world.LocalId)!;
            Assert.Equal(serverAda.Backpack.ComputeHash(), world.Backpack.ComputeHash());
            Assert.Equal((2, 0), (world.Backpack.Get(axe.EntryId)!.X, world.Backpack.Get(axe.EntryId)!.Y));

            // QuickMove from Backpack moves into Hotbar (when no external container is open).
            Assert.NotEqual(0u, ada.QuickMove(world.BackpackId, axe.EntryId));
            Assert.NotNull(world.Hotbar.Get(axe.EntryId));
            Run(10);
            Assert.NotNull(serverAda.Hotbar.Get(axe.EntryId));
            Assert.Equal(0, ada.ContainerDesyncs);
            Assert.Equal(0, ada.BadPackets);
        }

        [Fact]
        public void PlayerWithoutKit_BuysBackpackAtShop_AndDeliversAllFromBackpackWithF()
        {
            var hub = new LoopbackHub();
            var content = Shared.Content;
            var server = new ServerRuntime(content, new SimSettings { Seed = 7, Raids = false, Draft = false, StartingKits = false }, hub);
            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada", account: AdaAccount);
            void Run(int ticks) { for (int i = 0; i < ticks; i++) { ada.Tick(); server.Tick(); } }

            Run(10);
            Assert.NotEqual(0u, ada.PressGo());
            Run(10);
            var world = ada.World!;
            var serverAda = server.World.GetPlayer(world.LocalId)!;
            Assert.False(world.HasBackpack);

            // Walk to shop with 200 g and buy Backpack.
            server.World.Economy.AddLoot(200);
            serverAda.Move.X = world.Map.PostOffice.ShopX + 1.0f;
            serverAda.Move.Z = world.Map.PostOffice.ShopZ;
            Run(15);

            var bpShop = content.ShopItem("backpack");
            Assert.Equal(OpResult.Ok, world.ShopState(bpShop));
            Assert.True(ada.ToggleShop());
            Assert.NotEqual(0u, ada.Buy(bpShop));
            Run(10);
            Assert.True(serverAda.HasBackpack && world.HasBackpack);
            Assert.Equal(50, server.World.Economy.Wallet);
            Assert.True(ada.ToggleShop());

            // Enter Delivery and put matching mail in Backpack; [F] deliver-all counts & delivers it.
            Assert.NotEqual(0u, ada.PressGo());
            Run(10);
            Assert.Equal(RunPhase.Delivery, server.World.Run.Phase);

            var dest = world.Map.Destinations[0];
            var letter = new PerformativeMail.Sim.Mail.MailItem
            {
                Id = _nextMailId++, Kind = content.MailKind("letter").Index, Address = dest.MailAddress,
                Value = (ushort)content.MailKind("letter").BaseValue, SpawnShift = 1, DeadlineShift = 2,
            };
            Assert.True(server.World.Give(serverAda.Backpack, ItemStack.OfMail(letter)));
            serverAda.Move.X = dest.MailboxX;
            serverAda.Move.Z = dest.MailboxZ + 1.2f;
            Run(15);

            var interact = new InteractionController(ada);
            var box = AimBox.Mailbox(world.Map, dest);
            ViewRay.Aim(world.Local, box.X, box.Y, box.Z, out ada.Input.YawRadians, out ada.Input.PitchRadians);
            interact.Update(1.0 / 30.0, false, deliverAllPressed: true);
            Assert.Equal(InteractKind.Deliver, interact.Prompt.Kind);
            Assert.Equal(1, interact.Prompt.MatchingStacks);

            for (int i = 0; i < 60 && serverAda.Backpack.EntryCount > 0; i++)
            {
                interact.Update(1.0 / 30.0, false, false);
                Run(1);
            }
            Assert.Empty(serverAda.Backpack.Entries);
            Assert.Equal(1, serverAda.Deliveries);
            Assert.Equal(0, ada.ContainerDesyncs);
        }

        [Fact]
        public void DisconnectAndReconnectWithinGrace_RestoresBackpackAndItemsWithMatchingHashes()
        {
            var hub = new LoopbackHub();
            var content = Shared.Content;
            var server = new ServerRuntime(content, new SimSettings { Seed = 5, Raids = false, Draft = false, StartingKits = true }, hub);
            var clients = new List<ClientRuntime>();
            void Run(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    foreach (var c in clients) c.Tick();
                    server.Tick();
                }
            }

            var adaTransport = hub.CreateClient();
            var ada = new ClientRuntime(content, adaTransport, "Ada", account: AdaAccount);
            var bo = new ClientRuntime(content, hub.CreateClient(), "Bo", account: BoAccount);
            clients.Add(ada);
            clients.Add(bo);
            Run(10);

            Assert.NotEqual(0u, ada.PressGo());
            Run(10);
            var serverAda = server.World.GetPlayer(ada.World!.LocalId)!;
            Assert.True(serverAda.HasBackpack);
            Assert.True(server.World.Give(serverAda.Backpack, ItemStack.OfItem(content.Item("stone"), 7)));
            Run(10);
            uint hashBefore = serverAda.Backpack.ComputeHash();
            Assert.Equal(hashBefore, ada.World.Backpack!.ComputeHash());

            // Ada drops connection during Prep, stays away for 5 s, then reconnects with same Account.
            adaTransport.Close();
            clients.Remove(ada);
            Run(150);
            Assert.True(serverAda.Away);

            var adaBack = new ClientRuntime(content, hub.CreateClient(), "Ada", account: AdaAccount);
            clients.Add(adaBack);
            Run(15);

            Assert.Equal(ClientState.Joined, adaBack.State);
            Assert.True(adaBack.World!.HasBackpack);
            Assert.Equal(serverAda.Backpack.Id, adaBack.World.BackpackId);
            Assert.Equal(hashBefore, adaBack.World.Backpack!.ComputeHash());
            Assert.Equal(7, adaBack.World.Backpack.Entries.Single().Stack.Count);
            Assert.Equal(0, adaBack.ContainerDesyncs);
        }

        [Fact]
        public void DisconnectGraceExpiry_DropsBackpackItemsIntoUnclaimedBagLootableByTeammate()
        {
            var hub = new LoopbackHub();
            var content = Shared.Content;
            var server = new ServerRuntime(content, new SimSettings { Seed = 11, Raids = false, Draft = false, StartingKits = true }, hub);
            var clients = new List<ClientRuntime>();
            void Run(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    foreach (var c in clients) c.Tick();
                    server.Tick();
                }
            }

            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada", account: AdaAccount);
            var boTransport = hub.CreateClient();
            var bo = new ClientRuntime(content, boTransport, "Bo", account: BoAccount);
            clients.Add(ada);
            clients.Add(bo);
            Run(10);
            Assert.NotEqual(0u, ada.PressGo());
            Run(10);

            var serverBo = server.World.GetPlayer(bo.World!.LocalId)!;
            Assert.True(server.World.Give(serverBo.Backpack, ItemStack.OfItem(content.Item("glass"), 4)));
            Run(5);

            // Bo drops connection and grace (120 s) expires.
            boTransport.Close();
            clients.Remove(bo);
            int graceTicks = (int)(content.Balance.GetDouble("disconnectGraceSeconds") * 30) + 15;
            Run(graceTicks);

            var bag = Assert.Single(ada.World!.Bags.Values);
            Assert.True(bag.Owner.IsNone);

            // Ada walks beside the unclaimed bag, opens it, and quick-moves Bo's glass into her own pockets.
            var serverAda = server.World.GetPlayer(ada.World.LocalId)!;
            serverAda.Move.X = bag.X;
            serverAda.Move.Z = bag.Z;
            Run(5);
            Assert.NotEqual(0u, ada.OpenContainer(bag.ContainerId));
            Run(10);
            var glass = ada.World.OpenContainer!.Entries.Single(e => e.Stack.Kind == StackKind.Item && content.Items[e.Stack.DefIndex].Id == "glass");
            Assert.NotEqual(0u, ada.QuickMove(bag.ContainerId, glass.EntryId));
            Run(10);

            int adaGlass = serverAda.Hotbar.Entries.Concat(serverAda.Inventory.Entries).Concat(serverAda.Backpack.Entries)
                .Where(e => e.Stack.Kind == StackKind.Item && content.Items[e.Stack.DefIndex].Id == "glass")
                .Sum(e => e.Stack.Count);
            Assert.Equal(4, adaGlass);
            Assert.Equal(0, ada.ContainerDesyncs);
        }
    }
}
