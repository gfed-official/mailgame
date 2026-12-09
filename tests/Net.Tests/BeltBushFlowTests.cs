using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// End-to-end client/server checks for building belts over bushes: placement preview validity,
    /// aiming / InteractionController hiding covered bushes, MapLayers Resources chip, client
    /// movement prediction, and late-joiner convergence using only existing ConstructField sync
    /// (zero new network messages or state).
    /// </summary>
    public class BeltBushFlowTests
    {
        private const double Dt = 1.0 / 30.0;

        private sealed class Session
        {
            public readonly LoopbackHub Hub = new LoopbackHub();
            public readonly ServerRuntime Server;
            public readonly List<ClientRuntime> Clients = new List<ClientRuntime>();
            public readonly ContentDb Content = Shared.Content;

            public Session(uint seed = 11)
            {
                Server = new ServerRuntime(Content, new SimSettings { MapId = WorldGenerator.SmallIsland, Seed = seed, Raids = false }, Hub);
            }

            public SimWorld Sim => Server.World;

            public ClientRuntime Join(string name)
            {
                var client = new ClientRuntime(Content, Hub.CreateClient(), name);
                Clients.Add(client);
                Run(10);
                return client;
            }

            public void Run(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    foreach (var c in Clients) c.Tick();
                    Server.Tick();
                }
            }

            public Player Truth(ClientRuntime client) => Sim.GetPlayer(client.World!.LocalId)!;

            public void ToPrep()
            {
                Assert.NotEqual(0u, Clients.Single(c => c.World!.IsHost).PressGo());
                Run(10);
                Assert.Equal(RunPhase.Prep, Sim.Run.Phase);
            }

            public void Put(ClientRuntime client, float x, float z)
            {
                var truth = Truth(client);
                truth.Move.X = x;
                truth.Move.Z = z;
                Run(10);
            }

            public void Give(ClientRuntime client, string item, int count)
            {
                Assert.True(Sim.Give(Truth(client).Inventory, ItemStack.OfItem(Content.Item(item), count)));
                Run(5);
            }
        }

        [Fact]
        public void ClientAndServerAgreeOnBushBelts_GhostAimMapLayersAndLateJoiner_WithNoNewNetworkState()
        {
            var s = new Session();
            var ada = s.Join("Ada");
            s.ToPrep();
            s.Give(ada, "plank", 10);
            s.Give(ada, "iron_ingot", 10);
            s.Give(ada, "log", 10);

            var map = s.Sim.Map;
            var beltRecipe = s.Content.Building("belt_mk1").Recipe;
            var wallRecipe = s.Content.Building("wall_wood").Recipe;

            // Find a clean bush-only tile whose west neighbour is open ground so Ada can stand beside it and aim cleanly.
            int bush = -1, tx = -1, tz = -1;
            for (int i = 0; i < map.Props.Count && bush < 0; i++)
            {
                if (map.Props[i].Kind != PropKind.Bush) continue;
                var p = map.Props[i];
                int cx = (int)MathF.Floor(p.X / SimConstants.TileSize), cz = (int)MathF.Floor(p.Z / SimConstants.TileSize);
                if (!map.IsBushOnlyBlocked(cx, cz) || map.BushesBlocking(cx, cz)?.Length != 1) continue;
                if (map.GetTile(cx, cz) == TileType.Street || map.IsWater(cx, cz) || HoldsFixture(map, cx, cz) || map.DockAt(cx, cz) != null) continue;
                if (map.IsNavBlocked(cx - 1, cz) || map.SolidPropsAt(cx - 1, cz) != null) continue;
                bush = i; tx = cx; tz = cz;
            }
            Assert.True(bush >= 0);
            var prop = map.Props[bush];

            // Stand on the open tile immediately west of the bush (off the belt tile itself) and aim at its AimBox.
            float standX = MathF.Min(prop.X - prop.Radius - 0.8f, tx * SimConstants.TileSize - 0.4f);
            s.Put(ada, standX, prop.Z);
            var interaction = new InteractionController(ada);
            var layers = new MapLayers();
            layers.Set(MapChip.Resources, true);

            var box = AimBox.Node(map, prop);
            ViewRay.Aim(ada.World!.Local, box.X, box.Y, box.Z, out ada.Input.YawRadians, out ada.Input.PitchRadians);
            interaction.Update(Dt, false, false);
            layers.Update(ada.World, Dt);

            // Before placing the belt: ghost accepts belt, refuses wall; drag preview across the bush tile
            // is Ok for belts and Blocked for walls; client aims at bush for Harvest; Resources chip lists it.
            Assert.Equal(OpResult.Ok, ada.World.PlaceState(beltRecipe, tx, tz, 0));
            Assert.Equal(OpResult.Blocked, ada.World.PlaceState(wallRecipe, tx, tz, 0));
            var lineStates = new List<(int Tx, int Tz, OpResult State)>();
            Assert.True(ada.World.LineStates(beltRecipe, tx - 1, tz, tx, tz, lineStates, 0));
            Assert.All(lineStates, t => Assert.Equal(OpResult.Ok, t.State));
            Assert.True(ada.World.LineStates(wallRecipe, tx - 1, tz, tx, tz, lineStates, 0));
            Assert.Equal(OpResult.Blocked, lineStates.Single(t => t.Tx == tx && t.Tz == tz).State);
            Assert.Equal(OpResult.Ok, ada.World.NodeState(bush, 0));
            Assert.Equal(InteractKind.Harvest, interaction.Prompt.Kind);
            Assert.Equal(bush, interaction.Prompt.NodeIndex);
            int nodesBefore = layers.Nodes.Count;
            Assert.Contains(layers.Nodes, n => MathF.Abs(n.X - prop.X) < 1e-3f && MathF.Abs(n.Z - prop.Z) < 1e-3f);

            // Place the belt through the real client->server request path.
            int coverBefore = ada.World.Constructs.BushCoverVersion;
            Assert.NotEqual(0u, ada.PlaceConstruct(beltRecipe, tx, tz, 0));
            s.Run(10);

            Assert.True(s.Sim.Constructs.BushCovered(bush));
            Assert.True(ada.World.Constructs.BushCovered(bush));
            Assert.True(ada.World.Constructs.BushCoverVersion > coverBefore);
            Assert.Equal(OpResult.Blocked, ada.World.NodeState(bush, 0));

            // Aiming at the same bush spot no longer offers Harvest, and MapLayers omits the covered bush.
            interaction.Update(Dt, false, false);
            Assert.NotEqual(InteractKind.Harvest, interaction.Prompt.Kind);
            layers.Update(ada.World, Dt);
            Assert.Equal(nodesBefore - 1, layers.Nodes.Count);
            Assert.DoesNotContain(layers.Nodes, n => MathF.Abs(n.X - prop.X) < 1e-3f && MathF.Abs(n.Z - prop.Z) < 1e-3f);

            // Client movement prediction walks right over the covered bush in lockstep with the server.
            ada.Input.MoveX = 1f;
            ada.Input.MoveZ = 0f;
            s.Run(25);
            ada.Input.MoveX = 0f;
            s.Run(5);
            Assert.True(ada.World.Local.X > prop.X + prop.Radius,
                $"client did not walk across covered bush: local.X={ada.World.Local.X:0.00} vs bush.X={prop.X:0.00}");
            Assert.InRange(MathF.Abs(ada.World.Local.X - s.Truth(ada).Move.X), 0f, 0.05f);

            // Late joiner derives identical bush coverage purely from WelcomeMsg's existing constructs + map.
            var bo = s.Join("Bo");
            Assert.True(bo.World!.Constructs.BushCovered(bush));
            Assert.Equal(OpResult.Blocked, bo.World.NodeState(bush, 0));
            var boLayers = new MapLayers();
            boLayers.Set(MapChip.Resources, true);
            boLayers.Update(bo.World, Dt);
            Assert.Equal(nodesBefore - 1, boLayers.Nodes.Count);

            // Return beside the bush and remove the belt: server, Ada and Bo all uncover the bush again.
            s.Put(ada, standX, prop.Z);
            var built = ada.World.Constructs.At(tx, tz)!;
            Assert.NotEqual(0u, ada.RemoveConstruct(built));
            s.Run(10);

            Assert.False(s.Sim.Constructs.BushCovered(bush));
            Assert.False(ada.World.Constructs.BushCovered(bush));
            Assert.False(bo.World.Constructs.BushCovered(bush));
            Assert.Equal(OpResult.Ok, ada.World.NodeState(bush, 0));
            ViewRay.Aim(ada.World.Local, box.X, box.Y, box.Z, out ada.Input.YawRadians, out ada.Input.PitchRadians);
            interaction.Update(Dt, false, false);
            Assert.Equal(InteractKind.Harvest, interaction.Prompt.Kind);
            Assert.Equal(bush, interaction.Prompt.NodeIndex);
            layers.Update(ada.World, Dt);
            Assert.Equal(nodesBefore, layers.Nodes.Count);
        }
    }
}
