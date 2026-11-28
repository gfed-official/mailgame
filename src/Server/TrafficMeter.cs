using System;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Server
{
    /// <summary>
    /// Payload bytes over one direction of one connection: the total, and the busiest second by the
    /// server's own ticks (30 a second), so it reads the same on a loaded machine and allocates nothing.
    /// </summary>
    public sealed class TrafficMeter
    {
        /// <summary>
        /// The first seconds of a connection carry the join state (the Welcome, every belt's items):
        /// doc 07 §8 and doc 06 §5 budget that apart ("≤ 200 KB typical, ≤ 2 MB worst"), so it is
        /// counted in <see cref="JoinBytes"/> and kept out of <see cref="BusiestSecond"/>.
        /// </summary>
        public const int JoinTicks = 5 * SimConstants.TickRate;

        public long Bytes { get; private set; }
        /// <summary>Bytes in the connection's first <see cref="JoinTicks"/>.</summary>
        public long JoinBytes { get; private set; }
        /// <summary>The most bytes in any one second (ticks 30k … 30k+29) after the join's.</summary>
        public int BusiestSecond { get; private set; }
        private uint _second = uint.MaxValue;
        private int _thisSecond;
        private readonly uint _startTick;

        public TrafficMeter(uint startTick = 0) { _startTick = startTick; }

        public void Add(int bytes, uint tick)
        {
            Bytes += bytes;
            if (tick - _startTick < JoinTicks)
            {
                JoinBytes += bytes;
                return;
            }
            uint second = tick / (uint)SimConstants.TickRate;
            if (second != _second)
            {
                _second = second;
                _thisSecond = 0;
            }
            _thisSecond += bytes;
            if (_thisSecond > BusiestSecond) BusiestSecond = _thisSecond;
        }
    }

    /// <summary>One connection's traffic (<see cref="ServerRuntime.TrafficReport"/>): bytes each way, the busiest second, how long it was here.</summary>
    public readonly record struct ClientTraffic(int Connection, string Name, long BytesDown, long BytesUp, int BusiestSecondDown, int BusiestSecondUp, uint Ticks, long JoinBytesDown = 0)
    {
        public double Seconds => SimConstants.TicksToSeconds(Ticks);
        public double KbpsDown => Seconds <= 0 ? 0 : BytesDown * 8 / 1000.0 / Seconds;
        public double KbpsUp => Seconds <= 0 ? 0 : BytesUp * 8 / 1000.0 / Seconds;
        public double BusiestKbpsDown => BusiestSecondDown * 8 / 1000.0;
        public double BusiestKbpsUp => BusiestSecondUp * 8 / 1000.0;
    }
}
