using System;
using System.Collections.Generic;
using System.Text;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Server.Dedicated
{
    /// <summary>
    /// The dedicated server (doc 07 §3 "Dedicated process: ServerRuntime only, headless", doc 06 §6,
    /// doc 12 M5) without the engine: a ServerRuntime on a transport, driven by one call a frame on
    /// the caller's thread (ADR-0002: the main thread, whole 1/30 s ticks), with the status line
    /// every 10 s, the idle shutdown, the Payday RunSnapshot and the crash dump. The Godot node
    /// that owns it only feeds it a monotonic clock, flushes the socket and quits with its code.
    /// </summary>
    public sealed class DedicatedServer
    {
        /// <summary>The exit status after a crash (EX_SOFTWARE): not 0, not the 1–3 the game's own failures use.</summary>
        public const int CrashExitCode = 70;
        public const double StatusEverySeconds = 10.0;
        /// <summary>No frame is taken to cover more than this; the ServerRuntime drops what it cannot catch up (ADR-0002 §1).</summary>
        private const double MaxFrameSeconds = 1.0;
        /// <summary>Frames this far apart are a stall of the process, logged as such.</summary>
        private const double StallSeconds = 0.5;
        /// <summary>Frames more than half a second apart since boot.</summary>
        public int Stalls { get; private set; }

        public ServerRuntime Server { get; }
        public DedicatedOptions Options { get; }
        /// <summary>The exit status once the server is to stop (0 for idle, quit-after or a signal), else null.</summary>
        public int? ExitCode { get; private set; }
        /// <summary>Why it stopped, for the last line.</summary>
        public string? StopReason { get; private set; }
        /// <summary>The crash dump written, if any.</summary>
        public string? CrashPath { get; private set; }
        public RunSnapshot LastPayday { get; private set; }
        /// <summary>The clock the crash file's name is taken from; tests set their own.</summary>
        public Func<DateTime> UtcNow = () => DateTime.UtcNow;

        private readonly ContentDb _content;
        private readonly IdleShutdown _idle;
        private readonly LogRing _ring = new LogRing(50);
        private readonly Action<string> _out;
        private readonly Action<string> _err;
        private readonly string _crashDir;
        private readonly double _bootTime;
        private readonly Dictionary<int, (long Down, long Up)> _lastTotals = new Dictionary<int, (long, long)>();
        private double _lastFrame, _nextStatus;
        private RunPhase _phase;
        /// <summary>Until <see cref="Started"/>: the ENet warm-up's refused knock is not news.</summary>
        private bool _quiet = true;
        private bool _factoryLogged = true;

        /// <param name="transport">The socket (or the conditioner over it); the server knows nothing of what is under it (ADR-0011).</param>
        /// <param name="bootTime">The monotonic clock's reading now, in seconds; every <see cref="Frame"/> reads the same clock.</param>
        /// <param name="output">Where log lines go ("[server] …" is added here).</param>
        public DedicatedServer(ContentDb content, DedicatedOptions options, IServerTransport transport, double bootTime, string crashDir,
            Action<string> output, Action<string>? error = null)
        {
            _content = content;
            Options = options;
            _crashDir = crashDir;
            _out = output;
            _err = error ?? output;
            _bootTime = _lastFrame = bootTime;
            _nextStatus = bootTime + StatusEverySeconds;
            _idle = new IdleShutdown(options.IdleShutdownSeconds, bootTime);
            Server = new ServerRuntime(content, new SimSettings
            {
                Seed = options.Seed, QuickStart = options.Quick, MapId = options.MapId, StartingKits = true, Generating = true, RunEvents = true,
                ForcedEvent = options.ForcedEvent, ForcedPerks = options.ForcedPerks, MaxPlayers = options.MaxPlayers,
                Factory = options.Factory, RaidersAlive = options.RaidersAlive,
                PerkChoice = options.ForcedPerks == null, // as in a hosted game; --playtest-perks names its perks
            }, transport);
            Server.Log = Log;
            _phase = Server.World.Run.Phase;
            if (options.Factory != null) _factoryLogged = false;
            LastPayday = RunSnapshot.Capture(Server.World, "boot", options.MaxPlayers);
        }

        /// <summary>Says what the server is and that it waits, once the socket is up.</summary>
        public void Started(int port)
        {
            _quiet = false;
            Log($"dedicated server on UDP port {port}: {Options}; {Server.World.Map.Name}, content {_content.ContentHash:x8}, protocol {Protocol.Version} ({Server.ProtocolHash:x8})");
            if (_idle.Enabled) Log(FormattableString.Invariant($"nobody here yet: shutting down in {_idle.SecondsLeft(_lastFrame):0} s unless somebody joins"));
        }

        /// <summary>
        /// One frame at <paramref name="now"/> (seconds, the boot time's clock): the ticks it covers,
        /// then the log, the idle countdown and quit-after. Returns the exit status once the server is
        /// to stop. A throw in the tick or the transport is caught here — Godot would swallow it and
        /// tick on half-broken — and ends in a crash dump and <see cref="CrashExitCode"/>.
        /// </summary>
        public int? Frame(double now)
        {
            if (ExitCode != null) return ExitCode;
            try
            {
                double gap = now - _lastFrame;
                // The process was not run (a loaded machine) or the main thread was held: not a tick's cost, so said apart.
                if (gap > StallSeconds)
                {
                    Stalls++;
                    Log(FormattableString.Invariant($"stall: {gap:0.0} s between two frames (ticks dropped past 1 s; clients may have timed out)"));
                }
                double delta = Math.Clamp(gap, 0, MaxFrameSeconds);
                _lastFrame = now;
                if (Options.DebugCrashAfterSeconds > 0 && now - _bootTime >= Options.DebugCrashAfterSeconds)
                    throw new InvalidOperationException("--debug-crash-after: the crash asked for on the command line");
                Server.Update(delta);
                var phase = Server.World.Run.Phase;
                if (phase != _phase)
                {
                    _phase = phase;
                    Log($"phase {phase} of shift {Server.World.Run.Shift}, {Server.PlayerCount} players");
                    if (phase == RunPhase.Payday) LastPayday = RunSnapshot.Capture(Server.World, "payday", Options.MaxPlayers);
                    if (!_factoryLogged && Server.World.FactoryTiles > 0)
                    {
                        _factoryLogged = true;
                        Log($"factory: {Server.World.FactoryTiles} belt tiles in {Server.World.FactoryRings} rings, {Server.World.FactoryItemsTarget} items (asked {Options.Factory})");
                    }
                }
            }
            catch (Exception e)
            {
                return Crash("tick", e);
            }

            if (now >= _nextStatus)
            {
                _nextStatus = now + StatusEverySeconds;
                Log(StatusLine(now));
            }
            switch (_idle.Update(Server.ClientCount, now))
            {
                case IdleShutdown.Change.Started:
                    Log(FormattableString.Invariant($"the last player left: shutting down in {_idle.SecondsLeft(now):0} s unless somebody joins"));
                    break;
                case IdleShutdown.Change.Cancelled:
                    Log("somebody is connecting: the idle shutdown is off");
                    break;
                case IdleShutdown.Change.Due:
                    return Stop(FormattableString.Invariant($"nobody here for {Options.IdleShutdownSeconds:0.#} s"));
            }
            if (Options.QuitAfterSeconds > 0 && now - _bootTime >= Options.QuitAfterSeconds)
                return Stop(FormattableString.Invariant($"--quit-after={Options.QuitAfterSeconds:0.#}"));
            return null;
        }

        /// <summary>A clean stop (idle, quit-after, SIGTERM / SIGINT): the final lines, exit 0.</summary>
        public int Stop(string reason)
        {
            if (ExitCode != null) return ExitCode.Value;
            StopReason = reason;
            ExitCode = 0;
            Log(FinalLine(reason));
            foreach (var t in Server.TrafficReport()) Log(TrafficLine(t));
            return 0;
        }

        /// <summary>
        /// The tick, the transport or the runtime threw: the dump is written, the path logged, and
        /// the status is <see cref="CrashExitCode"/> (fail fast: no half-broken server stays up).
        /// </summary>
        public int Crash(string where, Exception e)
        {
            if (ExitCode == CrashExitCode) return CrashExitCode;
            ExitCode = CrashExitCode;
            StopReason = $"crash in the {where}";
            _err($"[server] CRASH in the {where}: {e}");
            RunSnapshot? atCrash = null;
            string? problem = null;
            // The world may be what broke; what can still be read of it is a bonus.
            try { atCrash = RunSnapshot.Capture(Server.World, "crash", Options.MaxPlayers); }
            catch (Exception again) { problem = $"{again.GetType().Name}: {again.Message}"; }
            var report = new CrashDump.Report
            {
                WrittenUtc = UtcNow().ToString("o", System.Globalization.CultureInfo.InvariantCulture),
                Where = where,
                ExceptionType = e.GetType().FullName ?? e.GetType().Name,
                Message = e.Message,
                StackTrace = e.StackTrace ?? "",
                Inner = e.InnerException?.ToString(),
                ContentHash = $"{_content.ContentHash:x8}",
                ProtocolVersion = Protocol.Version,
                ProtocolHash = $"{Server.ProtocolHash:x8}",
                Options = Options.ToString(),
                UptimeSeconds = _lastFrame - _bootTime,
                LastPayday = LastPayday,
                AtCrash = atCrash,
                AtCrashProblem = problem,
                LastLog = _ring.Lines(),
            };
            try
            {
                CrashPath = CrashDump.Write(_crashDir, report, UtcNow());
                _err($"[server] crash dump written to {CrashPath}");
            }
            catch (Exception io)
            {
                _err($"[server] the crash dump could not be written to {_crashDir}: {io.Message}");
            }
            return CrashExitCode;
        }

        private void Log(string line)
        {
            _ring.Add(line);
            if (!_quiet) _out("[server] " + line);
        }

        private string StatusLine(double now)
        {
            var w = Server.World;
            var sb = new StringBuilder();
            sb.Append(FormattableString.Invariant($"status {now - _bootTime:0} s, tick {w.Tick}: {Server.TickTimes}; "));
            sb.Append(FormattableString.Invariant($"{Server.PlayerCount} players ({Server.ClientCount} connections), {w.Run.Phase} of shift {w.Run.Shift}, {w.Enemies.Count} raiders, {w.Belts.ItemCount} belt items in {w.Belts.Segments.Count} segments"));
            var traffic = Server.CurrentTraffic();
            foreach (var t in traffic)
            {
                _lastTotals.TryGetValue(t.Connection, out var last);
                sb.Append(FormattableString.Invariant($"; {t.Name} {t.BytesDown - last.Down} B down / {t.BytesUp - last.Up} B up"));
                _lastTotals[t.Connection] = (t.BytesDown, t.BytesUp);
            }
            if (traffic.Count > 0) sb.Append(FormattableString.Invariant($" in the last {StatusEverySeconds:0} s"));
            return sb.ToString();
        }

        /// <summary>The run of the server in one line: the tick times (doc 07 §8) and why it stops. tools/loadtest.sh reads it.</summary>
        public string FinalLine(string reason)
        {
            var t = Server.TickTimes;
            return FormattableString.Invariant(
                $"final: stopped ({reason}) after {_lastFrame - _bootTime:0} s at tick {Server.World.Tick}; ticks mean {t.MeanMs:0.000} ms, p50 {t.PercentileMs(0.5):0.00} ms, p99 {t.PercentileMs(0.99):0.00} ms, max {t.MaxMs:0.00} ms over {t.Count} ticks; {Server.SlowTicks} slow ticks, {Stalls} stalls");
        }

        public static string TrafficLine(ClientTraffic t) => FormattableString.Invariant(
            $"traffic {t.Name}: down {t.BytesDown} B, {t.KbpsDown:0.0} kbps mean, {t.BusiestKbpsDown:0.0} kbps busiest second after the join's {t.JoinBytesDown} B; up {t.BytesUp} B, {t.KbpsUp:0.0} kbps mean, {t.BusiestKbpsUp:0.0} kbps busiest second; over {t.Seconds:0} s");
    }
}
