using System.Linq;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>Pings (doc 09 §2.6; design choice 117): a mark on the map for everyone, for 10 s, at most two a second a carrier.</summary>
    public class PingTests
    {
        [Fact]
        public void APingIsForEveryone_ForTenSeconds_AtMostTwiceASecond_OnTheMap()
        {
            var world = new SimWorld(TestContent.Db, new SimSettings { Seed = 7, Raids = false, Draft = false });
            var host = world.AddPlayer("host")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Ping(0, 40.25f, 30.5f, PingKind.Danger)));
            var ping = world.Events.OfType<PingEvent>().LastOrDefault();
            Assert.NotNull(ping);
            Assert.True(ping!.Audience.IsNone);
            Assert.Equal((host.Id, 40.25f, 30.5f, PingKind.Danger), (ping.Player, ping.X, ping.Z, ping.Kind));
            Assert.InRange(ping.ExpiresTick - world.Tick, SimConstants.SecondsToTicks(SimWorld.PingSeconds) - 2, SimConstants.SecondsToTicks(SimWorld.PingSeconds));
            // Too soon after the last; off the map; no such kind.
            Assert.Equal(OpResult.TooFast, SimDriver.Request(world, host, SimRequest.Ping(0, 10f, 10f, PingKind.Here)));
            SimDriver.StepTicks(world, SimConstants.TickRate);
            Assert.Equal(OpResult.BadRequest, SimDriver.Request(world, host, SimRequest.Ping(0, world.Map.WidthM + 5f, 10f, PingKind.Here)));
            var bad = SimRequest.Ping(0, 10f, 10f, PingKind.Here);
            bad.Count = 9;
            Assert.Equal(OpResult.BadRequest, SimDriver.Request(world, host, bad));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Ping(0, 10f, 10f, PingKind.Materials)));
        }
    }
}
