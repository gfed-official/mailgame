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
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>Shared loopback ServerRuntime + ClientRuntime test session for Net.Tests.</summary>
    public class NetSession
    {
        public readonly LoopbackHub Hub = new LoopbackHub();
        public readonly ServerRuntime Server;
        public readonly List<ClientRuntime> Clients = new List<ClientRuntime>();
        public readonly ContentDb Content;

        public NetSession(SimSettings? settings = null, ContentDb? content = null, int delayPolls = 0, double unreliableLoss = 0)
        {
            Content = content ?? Shared.Content;
            Hub.DelayPolls = delayPolls;
            Hub.UnreliableLoss = unreliableLoss;
            Server = new ServerRuntime(Content, settings ?? new SimSettings { Seed = 3, Raids = false }, Hub);
        }

        public SimWorld Sim => Server.World;

        public ClientRuntime Join(string name, PlaytestFlags playtest = PlaytestFlags.None, int startShift = 0,
            ulong account = 0, int rank = 1, int startWallet = 0, bool settle = true)
        {
            var client = new ClientRuntime(Content, Hub.CreateClient(), name, playtest, startShift, account, rank, startWallet);
            Clients.Add(client);
            if (settle) Run(10 + Hub.DelayPolls * 2);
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

        public bool RunUntil(Func<bool> done, int maxSeconds)
        {
            for (int i = 0; i < maxSeconds * SimConstants.TickRate && !done(); i++) Run(1);
            return done();
        }

        public Player Truth(ClientRuntime client) => Sim.GetPlayer(client.World!.LocalId)!;

        public void ToPrep()
        {
            Assert.NotEqual(0u, Clients.Single(c => c.World!.IsHost).PressGo());
            Run(10 + Hub.DelayPolls * 2);
            Assert.Equal(RunPhase.Prep, Sim.Run.Phase);
        }

        public void Put(ClientRuntime client, float x, float z, int ticks = 10)
        {
            var truth = Truth(client);
            truth.Move.X = x;
            truth.Move.Z = z;
            Run(ticks);
        }

        public void Give(GridContainer container, string itemId, int count, bool settle = true)
        {
            Assert.True(Sim.Give(container, ItemStack.OfItem(Content.Item(itemId), count)));
            if (settle) Run(5 + Hub.DelayPolls * 2);
        }

        public void Give(ClientRuntime client, string itemId, int count) =>
            Give(Truth(client).Inventory, itemId, count);
    }
}
