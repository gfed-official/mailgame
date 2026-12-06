using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// End-to-end "Take all mail for this district" over the loopback wire: optimistic prediction,
    /// server authority, partial takes, refusal snap-back, and multi-district current-district resolution.
    /// </summary>
    public class TakeAllDistrictFlowTests
    {
        private uint _nextMailId = 920000;

        private MailItem Mail(string kindId, AddressId address)
        {
            var kind = Shared.Content.MailKind(kindId);
            return new MailItem { Id = _nextMailId++, Kind = kind.Index, Address = address, Value = (ushort)kind.BaseValue, SpawnShift = 1, DeadlineShift = 2 };
        }

        [Fact]
        public void TakeAllDistrict_OptimisticallyPredictsAcrossAllThreePockets_AndMatchesServerHashWithZeroDesyncs()
        {
            var hub = new LoopbackHub();
            var content = Shared.Content;
            var server = new ServerRuntime(content, new SimSettings { MapId = WorldGenerator.SmallIsland, Seed = 7, Raids = false, Draft = false, QuickStart = true, StartingKits = true }, hub);
            var map = server.World.Map;
            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada");
            void Run(int ticks) { for (int i = 0; i < ticks; i++) { ada.Tick(); server.Tick(); } }

            Run(10);
            var world = ada.World!;
            var serverAda = server.World.GetPlayer(world.LocalId)!;
            Assert.True(world.HasBackpack);

            var d1 = map.Destinations.First(d => d.Address.District == 1 && !d.IsDock);
            var d2 = map.Destinations.First(d => d.Address.District == 2 && !d.IsDock);
            var chest = server.World.MapChests[0];
            // Clear kit items from chest and add District 1 + District 2 mail.
            foreach (var e in chest.Entries.ToList()) chest.Remove(e.EntryId);
            chest.Commit();
            Assert.True(server.World.Give(chest, ItemStack.OfMail(Mail("letter", d1.MailAddress))));
            Assert.True(server.World.Give(chest, ItemStack.OfMail(Mail("small", d1.MailAddress))));
            Assert.True(server.World.Give(chest, ItemStack.OfMail(Mail("letter", d2.MailAddress))));

            serverAda.Move.X = map.Chests[0].X;
            serverAda.Move.Z = map.Chests[0].Z;
            Run(10);
            Assert.NotEqual(0u, ada.OpenContainer(chest.Id));
            Run(10);
            Assert.Equal(3, world.OpenContainer!.EntryCount);

            // Button label matches District 1 at the PO yard.
            int currentDistrict = world.Map.DistrictAt(world.Local.X, world.Local.Z);
            Assert.Equal(1, currentDistrict);
            Assert.Equal("Take all mail for Post Office District", HudText.TakeAllDistrict(world.Map, currentDistrict));

            // Fire TakeAllForDistrict: prediction immediately removes the 2 District 1 entries and leaves District 2 in the chest.
            Assert.NotEqual(0u, ada.TakeAllForDistrict(chest.Id, currentDistrict));
            Assert.Equal(1, world.OpenContainer.EntryCount);
            Assert.Equal(2, world.OpenContainer.Entries.Single().Stack.Address.District);
            Assert.Equal(3, world.Containers[chest.Id].EntryCount); // confirmed mirror untouched yet

            uint predictedChestHash = world.OpenContainer.ComputeHash();
            Run(10);
            Assert.Equal(0, world.Prediction.PendingCount);
            Assert.Equal(predictedChestHash, chest.ComputeHash());
            Assert.Equal(chest.ComputeHash(), world.OpenContainer.ComputeHash());
            Assert.Equal(serverAda.Hotbar.ComputeHash(), world.Hotbar.ComputeHash());
            Assert.Equal(serverAda.Inventory.ComputeHash(), world.Inventory.ComputeHash());
            Assert.Equal(serverAda.Backpack.ComputeHash(), world.Backpack!.ComputeHash());
            Assert.Equal(0, ada.ContainerDesyncs);
            Assert.Equal(0, ada.BadPackets);
        }

        [Fact]
        public void TakeAllDistrict_RefusalSnapsBackCleanly_WithHudTextMessages()
        {
            var hub = new LoopbackHub();
            var content = Shared.Content;
            var server = new ServerRuntime(content, new SimSettings { MapId = WorldGenerator.SmallIsland, Seed = 7, Raids = false, Draft = false, QuickStart = true, StartingKits = false }, hub);
            var map = server.World.Map;
            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada");
            void Run(int ticks) { for (int i = 0; i < ticks; i++) { ada.Tick(); server.Tick(); } }

            Run(10);
            var world = ada.World!;
            var serverAda = server.World.GetPlayer(world.LocalId)!;
            var chest = server.World.MapChests[0];
            serverAda.Move.X = map.Chests[0].X;
            serverAda.Move.Z = map.Chests[0].Z;
            Run(10);
            Assert.NotEqual(0u, ada.OpenContainer(chest.Id));
            Run(10);

            OpResult lastResult = OpResult.Ok;
            ada.RequestCompleted += (req, res) => { if (req.Kind == RequestKind.TakeAllDistrict) lastResult = res; };

            // Empty chest -> server replies NotMail, HudText explains cleanly.
            Assert.NotEqual(0u, ada.TakeAllForDistrict(chest.Id, district: 1));
            Run(10);
            Assert.Equal(OpResult.NotMail, lastResult);
            Assert.Equal("No mail for this district here", HudText.MoveRefused(lastResult));
            Assert.Equal(0, ada.ContainerDesyncs);
        }

        [Fact]
        public void TakeAllDistrict_DefaultDistrictZero_UsesCarriersCurrentDistrictOnMultiDistrictMap()
        {
            var hub = new LoopbackHub();
            var content = Shared.Content;
            var server = new ServerRuntime(content, new SimSettings { MapId = WorldGenerator.SmallIsland, Seed = 7, Raids = false, Draft = false, QuickStart = true, StartingKits = false }, hub);
            var map = server.World.Map;
            var ada = new ClientRuntime(content, hub.CreateClient(), "Ada");
            void Run(int ticks) { for (int i = 0; i < ticks; i++) { ada.Tick(); server.Tick(); } }

            Run(10);
            var world = ada.World!;
            var serverAda = server.World.GetPlayer(world.LocalId)!;

            // Place a built chest in District 2 and move Ada beside it.
            var d2Street = map.Streets.First(s => s.District == 2);
            var d1 = map.Destinations.First(d => d.Address.District == 1 && !d.IsDock);
            var d2 = map.Destinations.First(d => d.Address.District == 2 && !d.IsDock);
            var chestDef = content.Building("chest");
            // Find a buildable tile in District 2.
            int tx = -1, tz = -1;
            for (int z = 0; z < map.Rows && tx < 0; z++)
                for (int x = 0; x < map.Cols && tx < 0; x++)
                    if (map.TileDistrict[z * map.Cols + x] == 2 && map.GetTile(x, z) == TileType.Lot && !map.IsNavBlocked(x, z))
                    { tx = x; tz = z; }
            Assert.True(tx >= 0, $"could not find a District 2 lot tile near {d2Street.Name}");

            var built = server.World.PutUp(chestDef, tx, tz);
            var d2Chest = server.World.GetContainer(built.ContainerId)!;
            Assert.True(server.World.Give(d2Chest, ItemStack.OfMail(Mail("letter", d1.MailAddress))));
            Assert.True(server.World.Give(d2Chest, ItemStack.OfMail(Mail("letter", d2.MailAddress))));

            serverAda.Move.X = built.X;
            serverAda.Move.Z = built.Z;
            Run(10);
            Assert.Equal(2, map.DistrictAt(world.Local.X, world.Local.Z));
            Assert.NotEqual(0u, ada.OpenContainer(d2Chest.Id));
            Run(10);

            // district = 0 defaults to server & client DistrictAt(player) == 2.
            Assert.NotEqual(0u, ada.TakeAllForDistrict(d2Chest.Id, district: 0));
            Run(10);
            Assert.Equal(1, d2Chest.EntryCount);
            Assert.Equal(1, d2Chest.Entries.Single().Stack.Address.District);
            Assert.Equal(2, serverAda.Hotbar.Entries.Single().Stack.Address.District);
            Assert.Equal(0, ada.ContainerDesyncs);
        }
    }
}
