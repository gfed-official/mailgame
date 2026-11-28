using PerformativeMail.Server;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>The server's per-client byte counts (design choice 186): the join's first seconds apart, the busiest second by ticks.</summary>
    public class TrafficMeterTests
    {
        [Fact]
        public void TheJoinsBytes_AreCountedApart_AndTheBusiestSecondIsAfterThem()
        {
            var m = new TrafficMeter(startTick: 100);
            m.Add(150_000, 101);                                   // the Welcome and every belt's items
            m.Add(5_000, 100 + TrafficMeter.JoinTicks - 1);        // still the join
            for (uint t = 0; t < 90; t++)
            {
                m.Add(200, 300 + t);                                // three seconds of 30 packets of 200 B
                if (t == 30) m.Add(1_000, 300 + t);                 // the second one has a little more
            }
            Assert.Equal(155_000, m.JoinBytes);
            Assert.Equal(155_000 + 90 * 200 + 1_000, m.Bytes);
            Assert.Equal(30 * 200 + 1_000, m.BusiestSecond);
        }

        [Fact]
        public void ClientTraffic_GivesKbps_OverItsTicks()
        {
            var t = new ClientTraffic(1, "Ada", BytesDown: 150_000, BytesUp: 30_000, BusiestSecondDown: 6_000, BusiestSecondUp: 1_000, Ticks: 30 * 60);
            Assert.Equal(20.0, t.KbpsDown, 6);
            Assert.Equal(4.0, t.KbpsUp, 6);
            Assert.Equal(48.0, t.BusiestKbpsDown, 6);
        }
    }
}
