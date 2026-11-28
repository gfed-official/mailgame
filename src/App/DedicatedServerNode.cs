using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Godot;
using PerformativeMail.App.Net;
using PerformativeMail.Server;
using PerformativeMail.Server.Dedicated;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Net;

namespace PerformativeMail.App
{
    /// <summary>
    /// "-- --server": the dedicated server process (doc 07 §3, doc 12 M5). No ClientRuntime, no
    /// local player, no profile, no scene or UI: content, a <see cref="DedicatedServer"/> on the ENet
    /// socket, and this node's <c>_Process</c> on the main thread to drive it (ADR-0002). SIGTERM and
    /// SIGINT only set a flag (their callback runs off the main thread); the stop happens here.
    /// </summary>
    public partial class DedicatedServerNode : Node
    {
        /// <summary>
        /// Headless frames are uncapped and would spin a core and skew the tick times; a 30 Hz tick
        /// needs no more than this, and twice the bots' 60 halves how late a tick may start.
        /// </summary>
        private const int MaxFps = 120;

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private DedicatedServer? _server;
        private EnetServerTransport? _enet;
        private IServerTransport? _transport;
        private ConditionedServerTransport? _conditioned;
        private PosixSignalRegistration? _sigterm, _sigint;
        private int _signal;
        private bool _done;

        private double Now => _clock.Elapsed.TotalSeconds;

        public override void _Ready()
        {
            Engine.MaxFps = MaxFps;
            if (!DedicatedOptions.TryParse(OS.GetCmdlineUserArgs(), out var options, out string? error))
            {
                GD.PrintErr($"[server] {error}");
                Quit(2);
                return;
            }
            ContentDb content;
            try
            {
                content = ContentDb.Load(new GodotContentSource());
            }
            catch (ContentException e)
            {
                foreach (string line in e.Errors) GD.PrintErr("[content] ", line);
                Quit(2);
                return;
            }
            if (options.ForcedEvent != null && !content.TryRunEvent(options.ForcedEvent, out _))
            {
                GD.PrintErr($"[server] --event={options.ForcedEvent}: no such run event (content/events)");
                Quit(2);
                return;
            }
            if (options.ForcedPerks != null)
                foreach (string id in options.ForcedPerks)
                    if (!content.TryPerk(id, out _))
                    {
                        GD.PrintErr($"[server] --playtest-perks: no such perk '{id}' (content/perks)");
                        Quit(2);
                        return;
                    }

            Enet.TimeoutSeconds = options.NetTimeoutSeconds;
            _enet = EnetServerTransport.Listen(options.Port, out var listenError);
            if (_enet == null)
            {
                GD.PrintErr($"[server] cannot listen on UDP port {options.Port} ({listenError})");
                Quit(3);
                return;
            }
            _transport = _enet;
            if (options.NetLatencyMs > 0 || options.NetJitterMs > 0 || options.NetLossPercent > 0)
            {
                // Doc 06 §9's conditioner on the server's end of the wire, above ENet (ADR-0011: the server sees a transport, no more).
                var clock = Stopwatch.StartNew();
                _transport = _conditioned = new ConditionedServerTransport(_enet,
                    new NetConditioner(options.NetLatencyMs, options.NetJitterMs, options.NetLossPercent, () => clock.Elapsed.TotalMilliseconds, seed: (int)options.Seed));
            }
            string crashDir = options.CrashDir ?? System.IO.Path.Combine(OS.GetUserDataDir(), "crash");
            SimWarmUp.Run(content, options.Seed);
            _server = new DedicatedServer(content, options, _transport, Now, crashDir, line => GD.Print(line), line => GD.PrintErr(line));
            // The knock goes round the conditioner: it is ENet's paths that are cold, and its 250 ms are no time for a delayed link.
            if (!EnetWarmUp.Run(_enet, _enet, _server.Server, _server.Server.ProtocolHash))
                GD.Print("[server] the ENet warm-up did not finish; the first join will cost a slow tick");
            // What throws outside the frame (a finaliser, a pool thread) still gets its dump before the process dies.
            AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
            _sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, OnSignal);
            _sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, OnSignal);
            _server.Started(_enet.Port);
        }

        private void OnSignal(PosixSignalContext context)
        {
            // Not the default kill: the main thread stops at its next frame, with the final line.
            context.Cancel = true;
            Interlocked.CompareExchange(ref _signal, context.Signal == PosixSignal.SIGTERM ? 15 : 2, 0);
        }

        private void OnUnhandled(object sender, UnhandledExceptionEventArgs e)
        {
            if (_server != null && e.ExceptionObject is Exception ex) _server.Crash("process", ex);
        }

        public override void _Process(double delta)
        {
            if (_done || _server == null) return;
            int? code;
            int signal = Volatile.Read(ref _signal);
            if (signal != 0) code = _server.Stop(signal == 15 ? "SIGTERM" : "SIGINT");
            else
            {
                code = _server.Frame(Now);
                // What this frame queued goes out now, not at the next frame's poll.
                if (code == null)
                {
                    try
                    {
                        _conditioned?.Pump();
                        _enet?.Flush();
                    }
                    catch (Exception e) { code = _server.Crash("transport", e); }
                }
            }
            if (code != null) Quit(code.Value);
        }

        private void Quit(int code)
        {
            _done = true;
            Close();
            GetTree().Quit(code);
        }

        private void Close()
        {
            _sigterm?.Dispose();
            _sigint?.Dispose();
            _sigterm = _sigint = null;
            AppDomain.CurrentDomain.UnhandledException -= OnUnhandled;
            // Every client is told at once, then the socket goes; nothing of ENet is left for the exit to report.
            _enet?.Close();
        }

        public override void _ExitTree() => Close();
    }
}
