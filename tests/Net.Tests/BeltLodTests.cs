using PerformativeMail.Client;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>Doc 07 §5's belt far-rendering: the 60 m switch with its band, so a belt at the edge does not flicker.</summary>
    public class BeltLodTests
    {
        [Theory]
        [InlineData(false, 10f, false)]
        [InlineData(false, 60f, false)]
        [InlineData(false, 63.9f, false)]
        [InlineData(false, 64.1f, true)]
        [InlineData(true, 64.1f, true)]
        [InlineData(true, 60f, true)]
        [InlineData(true, 56.1f, true)]
        [InlineData(true, 55.9f, false)]
        [InlineData(true, 200f, true)]
        public void TheSwitch_HasABandEitherSideOf60m(bool wasFar, float distance, bool far) =>
            Assert.Equal(far, BeltLod.Far(wasFar, distance));

        [Fact]
        public void ACameraHangingAbout60m_DoesNotFlipTheMode()
        {
            bool far = false;
            int flips = 0;
            for (int frame = 0; frame < 600; frame++)
            {
                float d = 60f + 3.5f * System.MathF.Sin(frame * 0.37f);
                bool now = BeltLod.Far(far, d);
                if (now != far) flips++;
                far = now;
            }
            Assert.Equal(0, flips);
        }

        [Fact]
        public void TheDistance_IsToTheNearestPointOfTheSegment()
        {
            Assert.Equal(0f, BeltLod.Distance(5f, 0f, 5f, 0f, 0f, 10f, 10f));
            Assert.Equal(5f, BeltLod.Distance(15f, 0f, 5f, 0f, 0f, 10f, 10f), 3);
            Assert.Equal(5f, BeltLod.Distance(13f, 0f, 14f, 0f, 0f, 10f, 10f), 3);
            Assert.Equal(1.6f, BeltLod.Distance(5f, 1.6f, 5f, 0f, 0f, 10f, 10f), 3);
        }
    }
}
