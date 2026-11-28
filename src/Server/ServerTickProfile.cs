using System;
using System.Diagnostics;

namespace PerformativeMail.Server
{
    /// <summary>
    /// Where a server tick's time and allocations go (tools/Bench, story 3 of M5): the transport's
    /// poll, the sim step, the events routed out, and the snapshots' build, encode and send. Each part
    /// is summed over every tick it is marked in; nothing is allocated to keep it.
    /// </summary>
    public sealed class ServerTickProfile
    {
        public enum Part { Poll, Step, Events, SnapshotBuild, SnapshotEncode, SnapshotSend }
        public const int Parts = 6;
        public static readonly string[] Names = { "network in (poll)", "sim step", "events out", "snapshot build", "snapshot encode", "snapshot send" };

        /// <summary>Stopwatch ticks and bytes allocated on this thread, per part.</summary>
        public readonly long[] Time = new long[Parts], Bytes = new long[Parts];
        public long Ticks { get; private set; }
        private long _at, _bytesAt;

        public void Begin()
        {
            _at = Stopwatch.GetTimestamp();
            _bytesAt = GC.GetAllocatedBytesForCurrentThread();
        }

        public void Mark(Part part)
        {
            long now = Stopwatch.GetTimestamp(), bytes = GC.GetAllocatedBytesForCurrentThread();
            Time[(int)part] += now - _at;
            Bytes[(int)part] += bytes - _bytesAt;
            _at = now;
            _bytesAt = bytes;
        }

        public void End() => Ticks++;

        public double Ms(int part) => Ticks == 0 ? 0 : Time[part] * 1000.0 / Stopwatch.Frequency / Ticks;
        public double BytesPerTick(int part) => Ticks == 0 ? 0 : (double)Bytes[part] / Ticks;

        public void Reset()
        {
            Array.Clear(Time, 0, Parts);
            Array.Clear(Bytes, 0, Parts);
            Ticks = 0;
        }
    }
}
