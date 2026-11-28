using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Net;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// The conditioner of the real path (doc 06 §9, doc 12 M5) as a wrapper of the transport seam
    /// (ADR-0011), tested over the loopback hub with a fake clock like the hub's own conditioner:
    /// latency on every channel, loss on the unreliable one only, nothing reordered, a refusal's
    /// reason before the hang-up, and a whole game played through it at 100 ms / 2 %.
    /// </summary>
    public class NetConditionerTests
    {
        private sealed class Recorder : IServerTransportHandler, IClientTransportHandler
        {
            public readonly List<(string What, NetChannel Channel, byte Tag, double At)> Heard = new List<(string, NetChannel, byte, double)>();
            public System.Func<double> Clock = () => 0;
            public void OnClientConnected(int connectionId) => Heard.Add(("connect", default, 0, Clock()));
            public void OnClientDisconnected(int connectionId) => Heard.Add(("disconnect", default, 0, Clock()));
            public void OnClientData(int connectionId, NetChannel channel, byte[] data) => Heard.Add(("data", channel, data[0], Clock()));
            public void OnConnected() => Heard.Add(("connected", default, 0, Clock()));
            public void OnDisconnected() => Heard.Add(("disconnected", default, 0, Clock()));
            public void OnData(NetChannel channel, byte[] data) => Heard.Add(("data", channel, data[0], Clock()));
        }

        [Fact]
        public void LatencyHoldsEveryChannel_AndNothingIsReordered()
        {
            double now = 0;
            var hub = new LoopbackHub();
            var server = new ConditionedServerTransport(hub, new NetConditioner(100, 30, 0, () => now, seed: 5));
            var client = hub.CreateClient();
            var heard = new Recorder { Clock = () => now };
            for (byte i = 0; i < 40; i++) client.Send(i % 2 == 0 ? NetChannel.Unreliable : NetChannel.Reliable, new[] { i });
            // The hub hands the packets on at the first poll; the conditioner holds them for 70..130 ms each.
            for (; now <= 400; now += 5) server.Poll(heard);
            var data = heard.Heard.Where(h => h.What == "data").ToList();
            Assert.Equal(40, data.Count);
            Assert.Equal(Enumerable.Range(0, 40).Select(i => (byte)i), data.Select(d => d.Tag));
            Assert.All(data, d => Assert.True(d.At >= 70, $"packet {d.Tag} at {d.At} ms"));
            Assert.Equal("connect", heard.Heard[0].What);
            Assert.True(heard.Heard[0].At >= 70);
        }

        [Fact]
        public void LossDropsUnreliablePacketsOnly_AtAboutTheRate()
        {
            double now = 0;
            var hub = new LoopbackHub();
            var cond = new NetConditioner(0, 0, 10, () => now, seed: 9);
            var server = new ConditionedServerTransport(hub, cond);
            var client = hub.CreateClient();
            var heard = new Recorder();
            for (int i = 0; i < 2000; i++)
            {
                client.Send(NetChannel.Unreliable, new byte[] { 1 });
                client.Send(NetChannel.Reliable, new byte[] { 2 });
                client.Send(NetChannel.Bulk, new byte[] { 3 });
            }
            server.Poll(heard);
            int unreliable = heard.Heard.Count(h => h.What == "data" && h.Channel == NetChannel.Unreliable);
            Assert.Equal(2000, heard.Heard.Count(h => h.What == "data" && h.Channel == NetChannel.Reliable));
            Assert.Equal(2000, heard.Heard.Count(h => h.What == "data" && h.Channel == NetChannel.Bulk));
            Assert.InRange(unreliable, 1700, 1900);
            Assert.Equal(2000 - unreliable, cond.DroppedIn);
        }

        [Fact]
        public void TheServersSends_AreHeldToo_AndAHangUpComesAfterTheReasonBeforeIt()
        {
            double now = 0;
            var hub = new LoopbackHub();
            var server = new ConditionedServerTransport(hub, new NetConditioner(50, 0, 0, () => now));
            var client = hub.CreateClient();
            var heard = new Recorder { Clock = () => now };
            server.Poll(new Recorder());
            server.Send(1, NetChannel.Reliable, new byte[] { 7 });
            server.Disconnect(1);
            for (; now <= 45; now += 5) { server.Pump(); client.Poll(heard); }
            Assert.DoesNotContain(heard.Heard, h => h.What == "data");
            for (; now <= 100; now += 5) { server.Pump(); client.Poll(heard); }
            var order = heard.Heard.Select(h => h.What).ToList();
            Assert.Equal(new[] { "connected", "data", "disconnected" }, order);
        }

        [Fact]
        public void TheClientsEnd_HoldsWhatItSendsAndHears()
        {
            double now = 0;
            var hub = new LoopbackHub();
            var client = new ConditionedClientTransport(hub.CreateClient(), new NetConditioner(60, 0, 0, () => now));
            var heard = new Recorder { Clock = () => now };
            var serverSide = new Recorder { Clock = () => now };
            client.Send(NetChannel.Reliable, new byte[] { 4 });
            for (; now <= 55; now += 5) { client.Poll(heard); hub.Poll(serverSide); }
            Assert.Empty(heard.Heard);
            Assert.DoesNotContain(serverSide.Heard, h => h.What == "data");
            for (; now <= 130; now += 5) { client.Poll(heard); hub.Poll(serverSide); }
            Assert.Equal("connected", Assert.Single(heard.Heard).What);
            Assert.Contains(serverSide.Heard, h => h.What == "data" && h.Tag == 4);
        }

        [Fact]
        public void AGameThroughTheConditionerOnBothEnds_At100msAnd2Percent_HasNoDesync()
        {
            // The fake clock moves a tick's worth a step: both ends see 100 ms one way, 2 % unreliable loss.
            double now = 0;
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 3, QuickStart = true },
                new ConditionedServerTransport(hub, new NetConditioner(50, 10, 2, () => now, seed: 2)));
            var clients = new List<ClientRuntime>();
            var bots = new List<PerformativeMail.Client.Bot.DeliveryBot>();
            for (int i = 0; i < 3; i++)
            {
                var c = new ClientRuntime(Shared.Content, new ConditionedClientTransport(hub.CreateClient(), new NetConditioner(50, 10, 2, () => now, seed: 10 + i)), $"Bot{i}");
                clients.Add(c);
                bots.Add(new PerformativeMail.Client.Bot.DeliveryBot(c));
            }
            for (int t = 0; t < 60 * 30; t++)
            {
                foreach (var b in bots) b.Tick();
                foreach (var c in clients) c.Tick();
                server.Tick();
                now += 1000.0 / 30;
            }
            Assert.All(clients, c => Assert.Equal(ClientState.Joined, c.State));
            Assert.All(clients, c => Assert.Equal(0, c.ContainerDesyncs));
            Assert.All(clients, c => Assert.Equal(0, c.BadPackets));
            Assert.True(bots.Sum(b => b.StacksDelivered) > 0);
            // A snapshot every 50 ms less 2 %: well over 1000 in 60 s.
            Assert.All(clients, c => Assert.InRange(c.SnapshotsReceived, 1000, 1200));
        }
    }
}
