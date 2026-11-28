using System;
using System.Collections.Generic;
using System.Globalization;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Server.Dedicated
{
    /// <summary>
    /// The dedicated server's command line (doc 12 M5 "CLI settings"): everything after Godot's "--"
    /// once "--server" is among it. Parsed here, without Godot, so the rules are unit-tested.
    /// </summary>
    public sealed class DedicatedOptions
    {
        /// <summary>The port a host listens on too (GameSession.DefaultPort).</summary>
        public const int DefaultPort = 24565;
        public const int DefaultIdleShutdownSeconds = 60;

        public int Port = DefaultPort;
        public string MapId = "test_street";
        public uint Seed = 1;
        /// <summary>1–8 (doc 06 §2).</summary>
        public int MaxPlayers = 8;
        /// <summary>Doc 06 §6: seconds after the last player left (or after boot, with nobody yet) until the process exits; 0 = never.</summary>
        public double IdleShutdownSeconds = DefaultIdleShutdownSeconds;
        /// <summary>0 = run until stopped or idle.</summary>
        public double QuitAfterSeconds;
        /// <summary>Where a crash dump goes; null = the host's default (the user data folder's crash/).</summary>
        public string? CrashDir;
        /// <summary><c>--quick</c>: <see cref="Sim.SimSettings.QuickStart"/>, for bots.</summary>
        public bool Quick;
        public string? ForcedEvent;
        public string[]? ForcedPerks;
        /// <summary><c>--playtest-factory=TILES[:ITEMS]</c>: the load test's belt factory (design choice 188).</summary>
        public Sim.FactoryPreset? Factory;
        /// <summary><c>--playtest-raiders=N</c>: at least N raiders up through every Delivery (design choice 191).</summary>
        public int RaidersAlive;
        /// <summary><c>--debug-crash-after=SECONDS</c>: the tick throws then, to prove the crash dump and the exit status end to end (the smoke).</summary>
        public double DebugCrashAfterSeconds;
        /// <summary>The network conditioner on this end of the wire (<c>--net-latency=MS</c>, <c>--net-jitter=MS</c>, <c>--net-loss=PCT</c>).</summary>
        public double NetLatencyMs, NetJitterMs, NetLossPercent;
        /// <summary><c>--net-timeout=SECONDS</c>: how long a silent client is waited for (0 = ENet's own); load tests on a shared machine.</summary>
        public int NetTimeoutSeconds;

        /// <summary>True when the arguments ask for a dedicated server at all.</summary>
        public static bool Wanted(IEnumerable<string> args)
        {
            foreach (string a in args) if (a == "--server") return true;
            return false;
        }

        /// <summary>
        /// Reads the arguments; false with <paramref name="error"/> for a value out of range or not a
        /// number (a server that silently took the default port would be hard to find). Arguments the
        /// dedicated server does not know are ignored, as the game's own flags are.
        /// </summary>
        public static bool TryParse(IEnumerable<string> args, out DedicatedOptions options, out string? error)
        {
            var o = options = new DedicatedOptions();
            error = null;
            foreach (string arg in args)
            {
                if (arg == "--server") continue;
                if (arg == "--quick") o.Quick = true;
                else if (arg == "--world=island") o.MapId = WorldGenerator.SmallIsland;
                else if (arg == "--world=large") o.MapId = LargeIslandGenerator.LargeIsland;
                else if (arg.StartsWith("--world=", StringComparison.Ordinal)) error = $"{arg}: the worlds are island and large (or --map=ID)";
                else if (Value(arg, "--map=", out string map) && map.Length > 0) o.MapId = map;
                else if (Value(arg, "--port=", out string port)) { if (!Int(port, 0, 65535, out o.Port)) error = $"{arg}: a UDP port 0-65535"; }
                else if (Value(arg, "--seed=", out string seed)) { if (!uint.TryParse(seed, NumberStyles.None, CultureInfo.InvariantCulture, out o.Seed)) error = $"{arg}: a seed 0-{uint.MaxValue}"; }
                else if (Value(arg, "--max-players=", out string max)) { if (!Int(max, 1, 8, out o.MaxPlayers)) error = $"{arg}: 1-8 players"; }
                else if (Value(arg, "--idle-shutdown=", out string idle)) { if (!Seconds(idle, out o.IdleShutdownSeconds)) error = $"{arg}: seconds, 0 or more"; }
                else if (Value(arg, "--quit-after=", out string quit)) { if (!Seconds(quit, out o.QuitAfterSeconds)) error = $"{arg}: seconds, 0 or more"; }
                else if (Value(arg, "--playtest-factory=", out string factory)) { if (!Sim.FactoryPreset.TryParse(factory, out var f)) error = $"{arg}: TILES (4-5000) or TILES:ITEMS"; else o.Factory = f; }
                else if (Value(arg, "--playtest-raiders=", out string raiders)) { if (!Int(raiders, 0, 48, out o.RaidersAlive)) error = $"{arg}: 0-48 raiders"; }
                else if (Value(arg, "--debug-crash-after=", out string crash)) { if (!Seconds(crash, out o.DebugCrashAfterSeconds)) error = $"{arg}: seconds, 0 or more"; }
                else if (Value(arg, "--crash-dir=", out string dir)) { if (dir.Length == 0) error = $"{arg}: a folder"; else o.CrashDir = dir; }
                else if (Value(arg, "--event=", out string ev) && ev.Length > 0) o.ForcedEvent = ev;
                else if (Value(arg, "--playtest-perks=", out string perks) && perks.Length > 0)
                    o.ForcedPerks = perks.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                else if (Value(arg, "--net-latency=", out string lat)) { if (!Seconds(lat, out o.NetLatencyMs) || o.NetLatencyMs > 2000) error = $"{arg}: milliseconds 0-2000"; }
                else if (Value(arg, "--net-jitter=", out string jit)) { if (!Seconds(jit, out o.NetJitterMs) || o.NetJitterMs > 1000) error = $"{arg}: milliseconds 0-1000"; }
                else if (Value(arg, "--net-timeout=", out string nt)) { if (!Int(nt, 0, 3600, out o.NetTimeoutSeconds)) error = $"{arg}: seconds 0-3600"; }
                else if (Value(arg, "--net-loss=", out string loss)) { if (!Seconds(loss, out o.NetLossPercent) || o.NetLossPercent > 100) error = $"{arg}: a percentage 0-100"; }
                if (error != null) return false;
            }
            return true;
        }

        private static bool Value(string arg, string prefix, out string value)
        {
            value = arg.StartsWith(prefix, StringComparison.Ordinal) ? arg.Substring(prefix.Length) : "";
            return arg.StartsWith(prefix, StringComparison.Ordinal);
        }

        private static bool Int(string text, int min, int max, out int value) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;

        private static bool Seconds(string text, out double value) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value >= 0 && !double.IsInfinity(value);

        /// <summary>The settings as one line for the boot log.</summary>
        public override string ToString() => FormattableString.Invariant(
            $"port {Port}, map {MapId}, seed {Seed}, max {MaxPlayers} players, idle shutdown {(IdleShutdownSeconds > 0 ? $"{IdleShutdownSeconds:0.#} s" : "off")}")
            + (Quick ? ", quick start" : "")
            + (Factory != null ? $", factory of {Factory}" : "")
            + (RaidersAlive > 0 ? $", {RaidersAlive} raiders kept up" : "")
            + (QuitAfterSeconds > 0 ? FormattableString.Invariant($", quit after {QuitAfterSeconds:0.#} s") : "")
            + (NetLatencyMs > 0 || NetJitterMs > 0 || NetLossPercent > 0 ? FormattableString.Invariant($", conditioner {NetLatencyMs:0} ms ± {NetJitterMs:0} ms, {NetLossPercent:0.#} % loss") : "");
    }
}
