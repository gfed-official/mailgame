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
        public long Bytes { get; private set; }
        /// <summary>The most bytes in any one second (ticks 30k … 30k+29).</summary>
        public int BusiestSecond { get; private set; }
        private uint _second = uint.MaxValue;
        private int _thisSecond;

        public void Add(int bytes, uint tick)
        {
            uint second = tick / (uint)SimConstants.TickRate;
            if (second != _second)
            {
                _second = second;
                _thisSecond = 0;
            }
            Bytes += bytes;
            _thisSecond += bytes;
            if (_thisSecond > BusiestSecond) BusiestSecond = _thisSecond;
        }
    }

    /// <summary>One connection's traffic (<see cref="ServerRuntime.TrafficReport"/>): bytes each way, the busiest second, how long it was here.</summary>
    public readonly record struct ClientTraffic(int Connection, string Name, long BytesDown, long BytesUp, int BusiestSecondDown, int BusiestSecondUp, uint Ticks)
    {
        public double Seconds => SimConstants.TicksToSeconds(Ticks);
        public double KbpsDown => Seconds <= 0 ? 0 : BytesDown * 8 / 1000.0 / Seconds;
        public double KbpsUp => Seconds <= 0 ? 0 : BytesUp * 8 / 1000.0 / Seconds;
        public double BusiestKbpsDown => BusiestSecondDown * 8 / 1000.0;
        public double BusiestKbpsUp => BusiestSecondUp * 8 / 1000.0;
    }
}
