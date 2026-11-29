using System;
using System.Collections.Generic;
using System.Diagnostics;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Net;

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

        /// <summary>Payload bytes sent to all clients by what they carried: snapshots, and each kind of event (the Events message's header in "events header").</summary>
        public readonly Dictionary<string, long> SentBytes = new Dictionary<string, long>();
        /// <summary>How many of each kind went out (to all clients together).</summary>
        public readonly Dictionary<string, long> SentCount = new Dictionary<string, long>();
        private readonly NetWriter _scratch = new NetWriter(256);

        public void CountSnapshot(int bytes) => Add("snapshot", bytes);

        /// <summary>Each event written alone to learn its size (a benchmark's cost, never the game's).</summary>
        /// <summary>The same by client (its connection id): the busiest client's share.</summary>
        public readonly Dictionary<int, long> SentByClient = new Dictionary<int, long>();

        public void CountClient(int connection, int bytes) => SentByClient[connection] = (SentByClient.TryGetValue(connection, out long b) ? b : 0) + bytes;

        public void CountEvents(List<SimEvent> events)
        {
            Add("events header", 3);
            foreach (var ev in events)
            {
                _scratch.Reset();
                EventCodec.Write(_scratch, ev);
                Add(ev.GetType().Name, _scratch.Length);
            }
        }

        private void Add(string kind, long bytes)
        {
            SentBytes[kind] = (SentBytes.TryGetValue(kind, out long b) ? b : 0) + bytes;
            SentCount[kind] = (SentCount.TryGetValue(kind, out long n) ? n : 0) + 1;
        }

        public double Ms(int part) => Ticks == 0 ? 0 : Time[part] * 1000.0 / Stopwatch.Frequency / Ticks;
        public double BytesPerTick(int part) => Ticks == 0 ? 0 : (double)Bytes[part] / Ticks;

        public void Reset()
        {
            Array.Clear(Time, 0, Parts);
            Array.Clear(Bytes, 0, Parts);
            SentBytes.Clear();
            SentByClient.Clear();
            SentCount.Clear();
            Ticks = 0;
        }
    }
}
