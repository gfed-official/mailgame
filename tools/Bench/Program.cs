using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using PerformativeMail.Client;
using PerformativeMail.Client.Bot;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Tools.Bench
{
    /// <summary>
    /// The server benchmark of M5 story 3 (doc 07 §8, ADR-0006 §8): a SimWorld in a ServerRuntime over
    /// the loopback hub, 8 DeliveryBot clients in lockstep with it, the shift-5 finale on the Large
    /// Island with the load test's factory and a raid kept at 40, for a fixed number of ticks. No
    /// wall clock decides anything: the same arguments run the same ticks. It reports what each tick
    /// costs by part (the SimWorld.Step phases of doc 07 §4, and the snapshots' build, encode and
    /// send), what each part allocates, the collections and their pauses, and memory.
    ///   Bench [--ticks=8400] [--warmup=300] [--players=8] [--seed=1] [--world=large|island|test]
    ///         [--shift=5] [--factory=1500:5000|none] [--raiders=40] [--out=DIR] [--label=TEXT]
    /// </summary>
    public static class Program
    {
        [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "gettid")]
        private static extern int GetTid();

        private static long OsThreadId()
        {
            try { return GetTid(); }
            catch (Exception) { return 0; }
        }

        private sealed class PhaseClock : IStepObserver
        {
            public readonly long[] Time = new long[Enum.GetValues<StepPhase>().Length];
            public readonly long[] Bytes = new long[Enum.GetValues<StepPhase>().Length];
            public bool On;
            private long _at, _bytesAt;

            public void Phase(StepPhase ended)
            {
                long now = Stopwatch.GetTimestamp(), bytes = GC.GetAllocatedBytesForCurrentThread();
                if (On && ended != StepPhase.Start)
                {
                    Time[(int)ended] += now - _at;
                    Bytes[(int)ended] += bytes - _bytesAt;
                }
                _at = now;
                _bytesAt = bytes;
            }
        }

        /// <summary>The runtime's allocation samples (one about every 100 KB, with the type) by type: where the bytes go.</summary>
        private sealed class AllocationTypes : System.Diagnostics.Tracing.EventListener
        {
            public readonly Dictionary<string, long> Bytes = new Dictionary<string, long>();
            public volatile bool On;
            /// <summary>The OS thread whose samples count (the server's); 0 = every thread.</summary>
            public long Thread;

            protected override void OnEventSourceCreated(System.Diagnostics.Tracing.EventSource source)
            {
                if (source.Name == "Microsoft-Windows-DotNETRuntime")
                    EnableEvents(source, System.Diagnostics.Tracing.EventLevel.Verbose, (System.Diagnostics.Tracing.EventKeywords)0x1);
            }

            protected override void OnEventWritten(System.Diagnostics.Tracing.EventWrittenEventArgs e)
            {
                if (!On || e.EventName == null || !e.EventName.StartsWith("GCAllocationTick", StringComparison.Ordinal) || e.Payload == null) return;
                int typeAt = e.PayloadNames!.IndexOf("TypeName"), amountAt = e.PayloadNames.IndexOf("AllocationAmount64");
                if (typeAt < 0 || (Thread != 0 && e.OSThreadId != Thread)) return;
                string type = e.Payload[typeAt]?.ToString() ?? "?";
                long amount = amountAt >= 0 ? Convert.ToInt64(e.Payload[amountAt], CultureInfo.InvariantCulture) : 100_000;
                lock (Bytes) Bytes[type] = Bytes.TryGetValue(type, out long b) ? b + amount : amount;
            }
        }

        public static int Main(string[] args)
        {
            AllocationTypes? allocTypes = null;
            int ticks = 8400, warmup = 300, players = 8, shift = 5, raiders = 40;
            uint seed = 1;
            string map = LargeIslandGenerator.LargeIsland, factoryText = "1500:5000", outDir = "", label = "";
            foreach (string a in args)
            {
                string Val() => a.Substring(a.IndexOf('=') + 1);
                if (a.StartsWith("--ticks=")) ticks = int.Parse(Val(), CultureInfo.InvariantCulture);
                else if (a.StartsWith("--warmup=")) warmup = int.Parse(Val(), CultureInfo.InvariantCulture);
                else if (a.StartsWith("--players=")) players = int.Parse(Val(), CultureInfo.InvariantCulture);
                else if (a.StartsWith("--seed=")) seed = uint.Parse(Val(), CultureInfo.InvariantCulture);
                else if (a.StartsWith("--shift=")) shift = int.Parse(Val(), CultureInfo.InvariantCulture);
                else if (a.StartsWith("--raiders=")) raiders = int.Parse(Val(), CultureInfo.InvariantCulture);
                else if (a.StartsWith("--factory=")) factoryText = Val();
                else if (a.StartsWith("--out=")) outDir = Val();
                else if (a.StartsWith("--label=")) label = Val();
                else if (a == "--alloc-types") allocTypes = new AllocationTypes();
                else if (a == "--world=large") map = LargeIslandGenerator.LargeIsland;
                else if (a == "--world=island") map = WorldGenerator.SmallIsland;
                else if (a == "--world=test") map = "test_street";
                else { Console.Error.WriteLine($"bench: unknown argument {a}"); return 2; }
            }
            FactoryPreset? factory = null;
            if (factoryText != "none" && !FactoryPreset.TryParse(factoryText, out factory)) { Console.Error.WriteLine($"bench: --factory={factoryText}"); return 2; }

            string build =
#if DEBUG
                "Debug";
#else
                "Release";
#endif
            var content = ContentDb.LoadFromDirectoryTree(AppContext.BaseDirectory);
            var hub = new LoopbackHub();
            var server = new ServerRuntime(content, new SimSettings
            {
                Seed = seed, MapId = map, QuickStart = true, StartingKits = true, RunEvents = true, Factory = factory, RaidersAlive = raiders,
            }, hub);
            var clock = new PhaseClock();
            var profile = new ServerTickProfile();
            server.World.StepObserver = clock;
            server.Profile = profile;
            var playtest = shift > 1 ? PlaytestFlags.RaidNow | PlaytestFlags.NoQuota : PlaytestFlags.None;
            var clients = new List<ClientRuntime>();
            var bots = new List<DeliveryBot>();
            for (int i = 0; i < players; i++)
            {
                var c = new ClientRuntime(content, hub.CreateClient(), $"Bot{i + 1}", playtest, startShift: shift);
                clients.Add(c);
                bots.Add(new DeliveryBot(c));
            }

            // The clients (and their bots' path-finding) tick on a thread of their own, by turns with the server,
            // so what the server's thread allocates is the server's alone (same ticks in the same order: still deterministic).
            if (allocTypes != null) allocTypes.Thread = OsThreadId();
            var go = new System.Threading.SemaphoreSlim(0);
            var done = new System.Threading.SemaphoreSlim(0);
            bool stop = false;
            var worker = new System.Threading.Thread(() =>
            {
                while (true)
                {
                    go.Wait();
                    if (stop) break;
                    foreach (var b in bots) b.Tick();
                    foreach (var c in clients) c.Tick();
                    done.Release();
                }
            }) { Name = "clients", IsBackground = true };
            worker.Start();
            var samples = new double[ticks];
            long allocTotal = 0, allocStep = 0;
            int gen0 = 0, gen1 = 0, gen2 = 0;
            TimeSpan pause = TimeSpan.Zero;
            long peakManaged = 0;
            int peakEnemies = 0, peakItems = 0;
            long enemySum = 0;
            for (int t = 0; t < warmup + ticks; t++)
            {
                bool measured = t >= warmup;
                if (t == warmup)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    profile.Reset();
                    clock.On = true;
                    if (allocTypes != null) allocTypes.On = true;
                    gen0 = GC.CollectionCount(0);
                    gen1 = GC.CollectionCount(1);
                    gen2 = GC.CollectionCount(2);
                    pause = GC.GetTotalPauseDuration();
                }
                go.Release();
                done.Wait();
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                server.Tick();
                long end = Stopwatch.GetTimestamp();
                long after = GC.GetAllocatedBytesForCurrentThread();
                if (!measured) continue;
                samples[t - warmup] = (end - start) * 1000.0 / Stopwatch.Frequency;
                allocTotal += after - before;
                var w = server.World;
                peakEnemies = Math.Max(peakEnemies, w.Enemies.Count);
                enemySum += w.Enemies.Count;
                peakItems = Math.Max(peakItems, w.Belts.ItemCount);
                if (t % 300 == 0) peakManaged = Math.Max(peakManaged, GC.GetTotalMemory(false));
            }
            stop = true;
            go.Release();
            worker.Join();
            if (allocTypes != null) allocTypes.On = false;
            gen0 = GC.CollectionCount(0) - gen0;
            gen1 = GC.CollectionCount(1) - gen1;
            gen2 = GC.CollectionCount(2) - gen2;
            pause = GC.GetTotalPauseDuration() - pause;
            for (int i = 0; i < clock.Bytes.Length; i++) allocStep += clock.Bytes[i];
            peakManaged = Math.Max(peakManaged, GC.GetTotalMemory(false));

            var sorted = (double[])samples.Clone();
            Array.Sort(sorted);
            double Pct(double p) => sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1)];
            var world = server.World;
            var traffic = server.CurrentTraffic();
            double freq = Stopwatch.Frequency;
            var result = new Dictionary<string, object>
            {
                ["label"] = label,
                ["build"] = build,
                ["runtime"] = Environment.Version.ToString(),
                ["gc"] = "workstation, not concurrent; tiered compilation off",
                ["machine"] = $"{Environment.ProcessorCount} CPUs, load average {LoadAverage()}",
                ["scenario"] = $"{world.Map.Name}, shift {world.Run.Shift} {world.Run.Phase}, {players} bots, factory {factory?.ToString() ?? "none"} ({world.FactoryTiles} tiles, {world.FactoryRings} rings), raid kept at {raiders}",
                ["ticks"] = ticks,
                ["warmup"] = warmup,
                ["tickMeanMs"] = samples.Average(),
                ["tickP50Ms"] = Pct(0.50),
                ["tickP99Ms"] = Pct(0.99),
                ["tickMaxMs"] = sorted[^1],
                ["allocBytesPerTick"] = (double)allocTotal / ticks,
                ["allocBytesPerTickSimStep"] = (double)allocStep / ticks,
                ["gen0"] = gen0, ["gen1"] = gen1, ["gen2"] = gen2,
                ["gcPauseMs"] = pause.TotalMilliseconds,
                ["managedPeakMB"] = peakManaged / 1048576.0,
                ["workingSetMB"] = Environment.WorkingSet / 1048576.0,
                ["enemiesPeak"] = peakEnemies,
                ["enemiesMean"] = (double)enemySum / ticks,
                ["beltItemsPeak"] = peakItems,
                ["beltSegments"] = world.Belts.Segments.Count,
                ["constructs"] = world.Constructs.All.Count,
                ["beltCompiles"] = world.Belts.Compiles,
                ["bytesDownPerClientPerSecond"] = traffic.Count == 0 ? 0 : traffic.Average(c => (double)c.BytesDown) / (warmup + ticks) * 30,
            };
            var phases = new Dictionary<string, object>();
            foreach (StepPhase p in Enum.GetValues<StepPhase>())
            {
                if (p == StepPhase.Start) continue;
                phases[p.ToString().ToLowerInvariant()] = new Dictionary<string, double>
                {
                    ["ms"] = clock.Time[(int)p] * 1000.0 / freq / ticks,
                    ["bytesPerTick"] = (double)clock.Bytes[(int)p] / ticks,
                };
            }
            for (int i = 0; i < ServerTickProfile.Parts; i++)
            {
                if ((ServerTickProfile.Part)i == ServerTickProfile.Part.Step) continue;
                phases[ServerTickProfile.Names[i].Replace(' ', '_')] = new Dictionary<string, double> { ["ms"] = profile.Ms(i), ["bytesPerTick"] = profile.BytesPerTick(i) };
            }
            result["parts"] = phases;

            var text = new StringBuilder();
            text.AppendLine(FormattableString.Invariant($"bench {label} ({build} build, .NET {Environment.Version}): {result["scenario"]}"));
            text.AppendLine(FormattableString.Invariant($"  {ticks} ticks after {warmup} of warm-up; {result["machine"]}"));
            text.AppendLine(FormattableString.Invariant($"  server tick ({build}): mean {samples.Average():0.000} ms, p50 {Pct(0.5):0.000} ms, p99 {Pct(0.99):0.000} ms, max {sorted[^1]:0.00} ms"));
            text.AppendLine(FormattableString.Invariant($"  allocated per tick: {(double)allocTotal / ticks:0} B in all, {(double)allocStep / ticks:0} B in the sim step (ADR-0006 §8 wants 0 there)"));
            text.AppendLine(FormattableString.Invariant($"  collections over the run (the process: the server and the {players} clients on their thread): gen0 {gen0}, gen1 {gen1}, gen2 {gen2}, pauses {pause.TotalMilliseconds:0.0} ms"));
            text.AppendLine(FormattableString.Invariant($"  memory: managed peak {peakManaged / 1048576.0:0} MB, working set {Environment.WorkingSet / 1048576.0:0} MB (server and clients in one process)"));
            text.AppendLine(FormattableString.Invariant($"  world: raiders peak {peakEnemies} (mean {(double)enemySum / ticks:0.0}), belt items peak {peakItems}, {world.Belts.Segments.Count} belt segments, {world.Constructs.All.Count} constructs, {world.Belts.Compiles} belt compiles; {result["bytesDownPerClientPerSecond"]:0} B/s down a client"));
            text.AppendLine("  part                    ms/tick   B/tick");
            foreach (var kv in phases)
            {
                var d = (Dictionary<string, double>)kv.Value;
                text.AppendLine(FormattableString.Invariant($"  {kv.Key,-22} {d["ms"],8:0.0000} {d["bytesPerTick"],8:0}"));
            }
            text.AppendLine(FormattableString.Invariant($"  sent to a client, by what (B/s over the measured ticks, of {players} clients):"));
            var sentPerClient = new Dictionary<string, double>();
            foreach (var kv in profile.SentBytes.OrderByDescending(kv => kv.Value).Take(14))
            {
                double perSecond = kv.Value / (double)players / ticks * 30;
                sentPerClient[kv.Key] = perSecond;
                text.AppendLine(FormattableString.Invariant($"    {perSecond,10:0} B/s  {perSecond * 8 / 1000,6:0.0} kbps  {kv.Key}"));
            }
            double sentTotal = profile.SentBytes.Values.Sum() / (double)players / ticks * 30;
            text.AppendLine(FormattableString.Invariant($"    {sentTotal,10:0} B/s  {sentTotal * 8 / 1000,6:0.0} kbps  in all"));
            result["sentPerClientBytesPerSecond"] = sentPerClient;
            text.Append("  each client, kbps:");
            foreach (var kv in profile.SentByClient.OrderBy(kv => kv.Key)) text.Append(FormattableString.Invariant($" {kv.Value * 8.0 / 1000 / ticks * 30:0.0}"));
            text.AppendLine();
            result["sentPerClientKbps"] = sentTotal * 8 / 1000;
            if (allocTypes != null)
            {
                text.AppendLine("  allocated by type on the server's thread (sampled about every 100 KB):");
                lock (allocTypes.Bytes)
                    foreach (var kv in allocTypes.Bytes.OrderByDescending(kv => kv.Value).Take(25))
                        text.AppendLine(FormattableString.Invariant($"    {kv.Value / 1024.0 / ticks,10:0.00} KB/tick  {kv.Key}"));
            }
            Console.Write(text.ToString());
            if (outDir.Length > 0)
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, "bench.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                File.WriteAllText(Path.Combine(outDir, "bench.txt"), text.ToString());
            }
            return 0;
        }

        private static string LoadAverage()
        {
            try { return string.Join(' ', File.ReadAllText("/proc/loadavg").Split(' ').Take(3)); }
            catch (IOException) { return "?"; }
        }
    }
}
