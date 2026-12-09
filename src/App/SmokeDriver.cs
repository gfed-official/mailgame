using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using PerformativeMail.App.Net;
using PerformativeMail.Client;
using PerformativeMail.Client.Bot;
using PerformativeMail.Client.Meta;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// Headless smoke (run with "-- --smoke"): a DeliveryBot plays the real client inside the Godot
    /// host through one whole run. Lobby → Prep → Delivery, where the driver checks spawn → pickup →
    /// deliver → wallet on both ends and on the screen; then the rest of the run fast-forwarded,
    /// checking every Payday summary and the Results panel, and back to the Lobby; there the
    /// inventory screen, a fight with the hammer and the mail cannon, and a guest over ENet. Prints
    /// "SMOKE OK" and exits 0, or "SMOKE FAIL: …" and exits 1. Started with playtest flags it plays
    /// the raid playtest instead (SmokeDriver.Playtest.cs).
    /// </summary>
    public partial class SmokeDriver : Node
    {
        private enum Stage { Lobby, Prep, Pause, Deliver, RealTime, RunOut, BackToLobby, World, Inventory, Combat, Bag, Remote, Playtest, Done }

        private const int TicksPerFrame = 3;
        /// <summary>Once the close-up checks are done the remaining shifts run at one second per frame.</summary>
        private const int RunOutTicksPerFrame = 30;
        private const int BootFrames = 3;
        /// <summary>The Lobby's frames for the "How to play" card, before the driver presses "go".</summary>
        private const int LobbyHelpFrames = 8;
        private const int TimeoutTicks = 5400;
        /// <summary>Longer than five full shifts with their Prep and Payday.</summary>
        private const int RunTimeoutTicks = 70000;
        private const int WantDelivered = 3;
        private const int WantMisdelivered = 1;
        private const double RealTimeSeconds = 1.0;
        private const int WatchdogPeriodMsec = 10000, WatchdogStalls = 6;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private DeliveryBot _bot = null!;
        private Action _botTick = null!;
        private Stage _stage = Stage.Lobby;
        private int _stageFrames, _goCooldown;
        private uint _pausedAtTick;
        private string _pausedPhaseText = "";
        private uint _runOutStartTick;
        private int _checkedSummaryShift;
        private bool _checkedResults;
        private RunResults? _results;
        private readonly List<RunPhase> _phases = new List<RunPhase>();
        private bool _sawGenerating, _shotGenerating;
        private readonly List<ShiftSummary> _summaries = new List<ShiftSummary>();

        /// <summary>With a window (not headless), PNGs of the boot view and each prompt are saved here.</summary>
        public string? ShotDir;

        private readonly List<string> _failures = new List<string>();
        private readonly HudBounds _hudBounds = new HudBounds();
        private readonly HashSet<string> _shots = new HashSet<string>();
        private int _startWallet, _paid, _penalties, _deliveredEvents, _misdeliveredEvents, _mailArrived;
        private int _framesSinceInventoryShown;
        private bool _sawFourRows;
        private readonly HashSet<string> _tipsSeen = new HashSet<string>();
        private bool _sawIntakePrompt, _sawMailboxPrompt, _sawManifest, _sawCarriedMail, _sawMatchMark, _sawMismatchMark;
        private int _overlayFrames, _overlayChecks;
        private string? _overlaySeen;
        private float _spawnDistance, _maxEyeOffset, _maxAimOffset, _maxLabelOver, _maxPhaseWidth;
        private bool _themeChecked, _sawEarnPop;
        private string _missingGlyphs = "", _biggestLabel = "", _farLabel = "", _hudLabel = "";
        private int _maxLabelsHidden, _maxLabelsDrawn;
        private string _stackedLabels = "";
        private readonly List<(ScreenBox Box, string Text)> _drawnLabels = new List<(ScreenBox, string)>();
        private long _labels;
        private int _startXp, _startRuns, _startDeliveries, _ownDeliveries;
        private int _frames;
        private uint _startTick, _realTimeStartTick;
        private double _realTime;
        // A smoke that stops making frames says where it stood, instead of sitting silent until the shell's timeout.
        private System.Threading.Timer? _watchdog;
        private volatile int _beat;
        private int _beatSeen, _stalls;

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            var client = session.Client;
            var world = client.World!;

            var pad = world.Map.PostOffice;
            _spawnDistance = new Vector2(world.Local.X - pad.SpawnPadX, world.Local.Z - pad.SpawnPadZ).Length();
            CheckBootView();

            var profile = session.Profile.Profile;
            (_startXp, _startRuns, _startDeliveries) = (profile.RankXp, profile.Runs, profile.Deliveries);
            client.EventReceived += OnEvent;
            // The driver presses "go" itself, so each phase stays on screen long enough to be checked.
            _bot = new DeliveryBot(client) { MisdeliverEvery = 4, AutoRun = false };
            // The bot waits a few frames, so the boot view is drawn (and can be pictured) untouched.
            _botTick = () => { if (_frames >= BootFrames) _bot.Tick(); };
            client.TickStarting += _botTick;
            session.FixedTicksPerFrame = TicksPerFrame;
            // Checks run once everything else has moved this frame (the camera, the labels that fit to it).
            ProcessPriority = 1000;
            _watchdog = new System.Threading.Timer(_ => Watch(), null, WatchdogPeriodMsec, WatchdogPeriodMsec);
            // Started with playtest flags, the smoke checks what they promise instead of the plain run.
            if (session.Playtest != PlaytestFlags.None || session.StartShift != 0) StartPlaytest();
        }

        private void Watch()
        {
            int beat = _beat;
            if (beat != _beatSeen)
            {
                _beatSeen = beat;
                _stalls = 0;
                return;
            }
            if (++_stalls < WatchdogStalls) return;
            Console.Error.WriteLine($"SMOKE FAIL: no frame for {WatchdogStalls * WatchdogPeriodMsec / 1000} s in stage {_stage} "
                + $"(frame {beat}, stage frame {_stageFrames}, server tick {_session.Server?.World.Tick})");
            System.Environment.Exit(3);
        }

        private void OnEvent(SimEvent ev)
        {
            switch (ev)
            {
                case DeliveredEvent e:
                    if (e.Player.IsNone) _beltDelivered++;
                    if (e.Machine == DeliveryMachine.Driver) _driverDelivered++;
                    _paid += e.Paid;
                    _deliveredEvents++;
                    if (e.Player == _session.Client.World!.LocalId) _ownDeliveries++;
                    break;
                case MisdeliveredEvent e: _penalties += e.Penalty; _misdeliveredEvents++; break;
                case MailSpawnedEvent e: _mailArrived += e.Count; break;
                case PhaseChangedEvent e: _phases.Add(e.Phase); break;
                case ShiftSummaryEvent e: _summaries.Add(e.Summary); break;
                case RunEventEvent e:
                {
                    string line = HudText.RunEventLine(_session.Client.World!, e, out _);
                    if (line.Length > 0) _runEventLines.Add((line, 0));
                    break;
                }
            }
        }

        /// <summary>Doc 10 §6: the run events' lines the feed must say, and for how many frames it has not yet.</summary>
        private readonly List<(string Line, int Frames)> _runEventLines = new List<(string, int)>();

        /// <summary>A run event's line is in the feed within a few frames; while one is live, its tracker row says so.</summary>
        private void CheckRunEvents()
        {
            var world = _session.Client.World!;
            for (int i = _runEventLines.Count - 1; i >= 0; i--)
            {
                var (line, frames) = _runEventLines[i];
                if (_session.Feed.Entries.Any(e => e.Text.StartsWith(line, StringComparison.Ordinal)))
                {
                    GD.Print($"[smoke] run event: \"{line}\" in the feed");
                    _runEventLines.RemoveAt(i);
                }
                else if (frames > 10)
                {
                    _failures.Add($"the run event's line \"{line}\" is not in the feed");
                    _runEventLines.RemoveAt(i);
                }
                else _runEventLines[i] = (line, frames + 1);
            }
            if (world.Global.Events != 0 && !world.ShopOpen)
                Check(_screen.Hud.EventTrackerText == HudText.EventTracker(world) && _screen.Hud.EventTrackerText.Length > 0,
                    $"with a run event live the tracker reads \"{_screen.Hud.EventTrackerText}\"");
        }

        /// <summary>
        /// The first frame must be the player's own view of the street: the camera at the eyes,
        /// in the open, looking where the map says a fresh spawn looks.
        /// </summary>
        private void CheckBootView()
        {
            var world = _session.Client.World!;
            var map = world.Map;
            var camera = _screen.Camera;
            var eye = FirstPersonCamera.EyePosition(new Vector3(world.Local.X, world.Local.Y, world.Local.Z));
            float off = camera.GlobalPosition.DistanceTo(eye);
            Check(off <= 0.01f, $"at boot the camera is {off:0.00} m from the player's eyes");
            int tx = Mathf.FloorToInt(camera.GlobalPosition.X / SimConstants.TileSize), tz = Mathf.FloorToInt(camera.GlobalPosition.Z / SimConstants.TileSize);
            Check(!map.IsSolid(tx, tz), $"at boot the camera is inside a wall (tile {tx},{tz})");

            var forward = -camera.GlobalTransform.Basis.Z;
            float yaw = map.PostOffice.SpawnYaw;
            var want = new Vector3(-Mathf.Sin(yaw), 0f, -Mathf.Cos(yaw));
            Check(forward.Dot(want) >= 0.99f, $"at boot the camera looks along {forward}, the map's spawn view is {want}");
            // The view must be clear for a few metres: no wall right in front of the lens.
            for (float d = 1f; d <= 8f; d += 1f)
            {
                int sx = Mathf.FloorToInt((eye.X + want.X * d) / SimConstants.TileSize), sz = Mathf.FloorToInt((eye.Z + want.Z * d) / SimConstants.TileSize);
                if (!map.IsSolid(sx, sz)) continue;
                _failures.Add($"at boot a wall blocks the view {d:0} m ahead (tile {sx},{sz})");
                break;
            }
        }

        /// <summary>Every frame the camera must be the local player's eyes: same place, same aim as the interact ray.</summary>
        private void TrackCamera()
        {
            var view = _screen.Players.LocalView;
            if (view == null) return;
            var camera = _screen.Camera;
            var input = _session.Client.Input;
            // A picture the smoke takes from a view of its own (the cursed mail's mini-raid) is no stray.
            if (!camera.FreeLook)
            {
                _maxEyeOffset = Mathf.Max(_maxEyeOffset, camera.GlobalPosition.DistanceTo(FirstPersonCamera.EyePosition(view.GlobalPosition, _session.Client.World)));
                var ray = new ViewRay(0f, 0f, 0f, input.YawRadians, input.PitchRadians);
                var forward = -camera.GlobalTransform.Basis.Z;
                _maxAimOffset = Mathf.Max(_maxAimOffset, forward.DistanceTo(new Vector3(ray.DirX, ray.DirY, ray.DirZ)));
            }
            // World labels (house numbers, signs) are capped on screen however close the player stands.
            // And from far away they are gone (nit 15), as is any that would lie on the HUD (nit 14).
            _screen.Labels.Step(0f);
            _maxLabelsHidden = Math.Max(_maxLabelsHidden, _screen.Labels.Hidden);
            var keepClear = _screen.Hud.KeepClear();
            float screenHeight = GetViewport().GetVisibleRect().Size.Y;
            foreach (var label in SizedLabel3D.Live)
            {
                _labels++;
                float over = label.ScreenFraction(camera) / label.MaxScreenFraction;
                if (over > _maxLabelOver)
                {
                    _maxLabelOver = over;
                    _biggestLabel = label.Text;
                }
                if (camera.IsPositionBehind(label.GlobalPosition) || label.Target <= 0f) continue;
                float distance = camera.GlobalPosition.DistanceTo(label.GlobalPosition);
                if (label.FadeEnd > 0f && distance > label.FadeEnd && _farLabel.Length == 0) _farLabel = $"\"{label.Text}\" at {distance:0} m";
                var at = camera.UnprojectPosition(label.GlobalPosition);
                float tall = label.ScreenFraction(camera) * screenHeight;
                var box = ScreenBox.Around(at.X, at.Y + label.SlidY, tall * label.Aspect, tall);
                foreach (var clear in keepClear)
                    if (box.Overlaps(clear) && _hudLabel.Length == 0) _hudLabel = $"\"{label.Text}\" at {at}";
                // Nor may two of them be drawn on each other (issue (b) of the a5d987e playtest: the street's addresses in one pile).
                foreach (var (other, text) in _drawnLabels)
                    if (box.Overlaps(other) && _stackedLabels.Length == 0) _stackedLabels = $"\"{label.Text}\" on \"{text}\" at {at}";
                _drawnLabels.Add((box, label.Text));
                _maxLabelsDrawn = Math.Max(_maxLabelsDrawn, _drawnLabels.Count);
            }
            _drawnLabels.Clear();
            var phase = _screen.Hud.PhaseLine;
            _maxPhaseWidth = Mathf.Max(_maxPhaseWidth, phase.GetCombinedMinimumSize().X);
        }

        private void Shot(string name)
        {
            if (ShotDir == null || DisplayServer.GetName() == "headless" || !_shots.Add(name)) return;
            if (_shots.Count == 1) DirAccess.MakeDirRecursiveAbsolute(ShotDir);
            // Once this frame is drawn, so the picture shows exactly the state that asked for it.
            Harness.SaveFrame(this, $"{ShotDir}/{name}.png");
        }

        public override void _Ready() => GetTree().ProcessFrame += CheckHudBounds;

        /// <summary>At the frame's start, when the last frame's layout is settled as it was drawn.</summary>
        private void CheckHudBounds()
        {
            if (_stage != Stage.Done) _hudBounds.Check(_screen.Hud.GetParent(), _failures);
        }

        public override void _Process(double delta)
        {
            _beat++;
            if (_stage == Stage.Done) return;
            var client = _session.Client;
            var world = client.World!;
            var server = _session.Server!.World;
            var hud = _screen.Hud;
            if (_goCooldown > 0) _goCooldown--;

            switch (_stage)
            {
                case Stage.Lobby:
                    // The game boots into the Lobby: nothing runs until the host presses "go".
                    hud.Refresh();
                    if (_frames > 0) TrackCamera();
                    if (_frames == 1) Shot("boot");
                    // Doc 09 §6: the help key puts the "How to play" card up in the Lobby, clear of the corner's plate, the
                    // hint and the Lobby's plates (at 1280 x 720 too), and down again.
                    if (_frames == BootFrames) _screen.Help(client);
                    if (_frames == BootFrames + 4)
                    {
                        Check(hud.OverlayText == string.Join("\n", HudText.HowToPlayLines(world)), $"the help key in the Lobby put up \"{hud.OverlayText}\"");
                        var card = hud.Overlay.GetGlobalRect();
                        var box = new ScreenBox(card.Position.X, card.Position.Y, card.End.X, card.End.Y);
                        var corner = hud.TopPlate.GetGlobalRect();
                        Check(!box.Overlaps(new ScreenBox(corner.Position.X, corner.Position.Y, corner.End.X, corner.End.Y)), $"the How to play card {card} is on the corner's plate {corner}");
                        if (hud.HintTextBox is { } hintAt) Check(!box.Overlaps(hintAt), $"the How to play card {card} is on the hint \"{hud.HintText}\"");
                        foreach (var row in hud.TrackerRects)
                            Check(!box.Overlaps(new ScreenBox(row.Position.X, row.Position.Y, row.End.X, row.End.Y)), $"the How to play card {card} is on a Lobby plate at {row}");
                        Shot("how-to-play");
                    }
                    if (_frames == BootFrames + 5) _screen.Help(client);
                    if (_frames == BootFrames + 7) Check(hud.OverlayText.Length == 0, $"the help key left the How to play card up: \"{hud.OverlayText}\"");
                    if (_frames == BootFrames + LobbyHelpFrames)
                    {
                        Check(server.Run.Phase == RunPhase.Lobby && world.Global.Phase == RunPhase.Lobby, $"booted into {server.Run.Phase}, not the Lobby");
                        Check(world.IsHost, "the hosting player is not the host");
                        Check(hud.PhaseText == "LOBBY", $"in the Lobby the HUD phase line is \"{hud.PhaseText}\"");
                        Check(hud.HintText.Contains($"Press {HudText.GoKey} to start", StringComparison.Ordinal), $"in the Lobby the HUD hint is \"{hud.HintText}\"");
                        Check(hud.QuotaText.Length == 0, $"in the Lobby the HUD shows a quota: \"{hud.QuotaText}\"");
                        // At Postal Rank 1 the Land kit is the one open: the hint names it, K finds no other.
                        Check(hud.HintText.Contains($"{HudText.KitKey} kit: Land", StringComparison.Ordinal), $"in the Lobby the HUD hint does not name the kit: \"{hud.HintText}\"");
                        Check(client.CycleKit() == 0, "at rank 1 the kit key asked for another kit than Land");
                        // Doc 10 §8: the look's line; at rank 1 only the defaults are open, and it says when more come.
                        Check(hud.LookText == HudText.LookTracker(world.Content, _session.Looks) && hud.LookText.StartsWith("Look: team colour", StringComparison.Ordinal),
                            $"in the Lobby the look's line reads \"{hud.LookText}\"");
                        Check(!_session.Looks.Next(PerformativeMail.Sim.Content.CosmeticKind.Uniform), "at rank 1 the uniform key found another uniform than the team colour");
                        Check(_mailArrived == 0 && server.Intake.EntryCount == 0, "mail arrived before the run started");
                        // As if the screen were still drawing a new world: the Generating phase waits a few frames for it.
                        var drawn = client.WorldDrawn;
                        int from = _frames;
                        client.WorldDrawn = () => _frames > from + 5 && (drawn?.Invoke() ?? true);
                        Go();
                    }
                    _frames++;
                    // Doc 01 §1: the start goes through Generating, its loading panel up, to Prep once the screen has drawn the world.
                    if (world.Global.Phase == RunPhase.Generating)
                    {
                        _sawGenerating = true;
                        Check(hud.Generating.Visible && hud.Generating.Text == string.Join("\n", HudText.GeneratingLines(world)),
                            $"in Generating the loading panel reads \"{hud.Generating.Text}\"");
                        Check(hud.PhaseText == "GENERATING", $"in Generating the HUD phase line is \"{hud.PhaseText}\"");
                        Check(Mathf.IsEqualApprox(hud.Generating.Progress, HudText.GeneratingProgress(world)), $"the loading bar is {hud.Generating.Progress:0.00} full");
                        if (!_shotGenerating) { Shot("generating"); _shotGenerating = true; }
                    }
                    if (world.Global.Phase == RunPhase.Prep)
                    {
                        Check(_sawGenerating, "the run went to Prep without a Generating phase on screen");
                        Check(!hud.Generating.Visible, "the loading panel stayed up in Prep");
                        Enter(Stage.Prep);
                    }
                    else if (_frames > BootFrames + LobbyHelpFrames + 90) Fail($"the run did not leave the Lobby after the host pressed go ({world.Global.Phase})");
                    break;

                case Stage.Prep:
                    hud.Refresh();
                    TrackCamera();
                    // The first Prep starts with the starting kit (doc 03 §4.4).
                    if (StepKit()) break;
                    if (_stageFrames == 2)
                    {
                        Check(hud.PhaseText.Contains("PREP", StringComparison.Ordinal), $"in Prep the HUD phase line is \"{hud.PhaseText}\"");
                        Check(hud.QuotaText == HudText.Quota(world.Global) && hud.QuotaText.StartsWith("quota ", StringComparison.Ordinal) && hud.QuotaText.EndsWith(" " + HudText.GoldUnit, StringComparison.Ordinal), $"in Prep the HUD quota line is \"{hud.QuotaText}\"");
                        Check(hud.HintText.Contains("ready", StringComparison.Ordinal), $"in Prep the HUD hint is \"{hud.HintText}\"");
                        Check(server.Intake.EntryCount == 0, "mail arrived during Prep");
                        Shot("prep");
                        CheckHotReload();
                        // A solo host may stop the clock (doc 01 §1); Prep goes on once that is checked.
                        if (client.TogglePause() == 0) Fail("the solo host could not ask for a pause");
                        else Enter(Stage.Pause);
                        break;
                    }
                    // Ready ends Prep early (doc 01 §1).
                    if (_stageFrames >= 2 && !world.LocalReady) Go();
                    _stageFrames++;
                    if (world.Global.Phase == RunPhase.Delivery)
                    {
                        _startWallet = server.Economy.Wallet;
                        _startTick = server.Tick;
                        Enter(Stage.Deliver);
                    }
                    else if (_stageFrames > 80) Fail("Prep did not end after the only player readied up");
                    break;

                case Stage.Pause:
                    hud.Refresh();
                    TrackCamera();
                    _stageFrames++;
                    if (_pausedAtTick == 0)
                    {
                        if (world.Paused && server.Paused)
                        {
                            _pausedAtTick = server.Tick;
                            _pausedPhaseText = hud.PhaseText;
                            _stageFrames = 0;
                        }
                        else if (_stageFrames > 30) Fail("the solo host's pause never took effect");
                    }
                    else if (_stageFrames == 10)
                    {
                        // Thirty ticks' worth of frames later nothing has moved, and the screen says why.
                        Check(server.Tick == _pausedAtTick, $"the paused server went from tick {_pausedAtTick} to {server.Tick}");
                        Check(world.ServerTick == _pausedAtTick, $"the paused client's clock is at tick {world.ServerTick:0.0}, the server stands on {_pausedAtTick}");
                        Check(hud.PhaseText == _pausedPhaseText, $"the paused HUD clock went from \"{_pausedPhaseText}\" to \"{hud.PhaseText}\"");
                        Check(hud.PausedText == HudText.PausedTitle, $"the paused HUD shows \"{hud.PausedText}\", expected \"{HudText.PausedTitle}\"");
                        Check(hud.HintText.Contains($"{HudText.PauseKey} resume", StringComparison.Ordinal), $"the paused HUD hint is \"{hud.HintText}\"");
                        Shot("paused");
                        if (client.TogglePause() == 0) Fail("the host could not ask to resume");
                    }
                    else if (_stageFrames > 10 && !world.Paused && !server.Paused)
                    {
                        Check(hud.PausedText.Length == 0, "the HUD still says PAUSED after the resume");
                        _stage = Stage.Prep;
                        _stageFrames = 3;
                    }
                    else if (_stageFrames > 50) Fail("the pause did not end after the host resumed");
                    break;

                case Stage.Deliver:
                    StepDeliver(delta);
                    break;

                case Stage.RealTime:
                    _realTime += delta;
                    if (_realTime < RealTimeSeconds) break;
                    Verify();
                    if (_failures.Count > 0) { Finish(); break; }
                    // The rest of the run, fast: the bot delivers flat out, the driver presses "go".
                    _bot.MisdeliverEvery = 0;
                    client.TickStarting += _botTick;
                    _session.FixedTicksPerFrame = RunOutTicksPerFrame;
                    _runOutStartTick = server.Tick;
                    Enter(Stage.RunOut);
                    break;

                case Stage.RunOut:
                    StepRunOut();
                    break;

                case Stage.BackToLobby:
                    hud.Refresh();
                    _stageFrames++;
                    if (world.Global.Phase != RunPhase.Lobby)
                    {
                        if (_stageFrames > 60) Fail("the run did not return to the Lobby after the host continued");
                        break;
                    }
                    if (world.Global.Wallet != 0 && _stageFrames <= 60) break; // the global block follows within a few ticks
                    VerifyRun();
                    Enter(Stage.World);
                    break;

                case Stage.World:
                    StepWorld();
                    break;

                case Stage.Inventory:
                    StepInventory(delta);
                    break;

                case Stage.Combat:
                    StepCombat();
                    break;

                case Stage.Bag:
                    StepBag(delta);
                    break;

                case Stage.Remote:
                    StepRemote();
                    break;

                case Stage.Playtest:
                    StepPlaytest();
                    break;
            }
        }

        // --- ENet (doc 06 §2): a second client joins the host's socket, a stale build is turned away ---

        private const string RemoteName = "Remote";
        /// <summary>The guest's look: Post Red (uniform 1) and the Gold cap (cap 5).</summary>
        private const int GuestUniform = 1, GuestCap = 5;
        private const int RemoteStartShift = 3;
        private const int RemoteWalkTicks = 30;
        private const ulong RemoteTimeoutMsec = 10000;
        private const ulong RemoteAccount = 0xA11CE;

        /// <summary>A build with another protocol: says Hello with a wrong hash and notes the answer.</summary>
        private sealed class StaleClient : IClientTransportHandler
        {
            public EnetClientTransport Transport = null!;
            public uint Hash;
            public RejectReason? Rejected;
            public bool Disconnected;

            public void OnConnected()
            {
                var w = new NetWriter();
                new HelloMsg { ProtocolHash = Hash, Name = "old build" }.Write(w);
                Transport.Send(NetChannel.Reliable, w.ToArray());
            }

            public void OnDisconnected() => Disconnected = true;

            public void OnData(NetChannel channel, byte[] data)
            {
                var r = new NetReader(data);
                if ((MsgType)r.U8() == MsgType.Reject) Rejected = RejectMsg.Read(r);
            }
        }

        private EnetClientTransport? _remoteTransport;
        private ClientRuntime _remote = null!;
        private readonly StaleClient _stale = new StaleClient();
        private ulong _remoteDeadline;
        private int _remoteStep, _remoteWalked, _remoteWaypoint;
        private float _remoteStartX, _remoteStartZ;
        private EntityId _awayId;
        private readonly List<(float X, float Z)> _remotePath = new List<(float, float)>();

        private void StartRemote()
        {
            int port = _session.ListenPort;
            if (port <= 0) { Fail("the host is not listening for remote clients"); return; }
            _remoteTransport = EnetClientTransport.Connect("127.0.0.1", port, out var error);
            var stale = EnetClientTransport.Connect("127.0.0.1", port, out var staleError);
            if (_remoteTransport == null || stale == null) { Fail($"no ENet client socket ({error}, {staleError})"); return; }
            // The guest asks for the playtest help (nit 10): it must cross the socket like the rest of the Hello.
            _remote = new ClientRuntime(_session.Content, _remoteTransport, RemoteName, PlaytestMask.All, RemoteStartShift);
            _stale.Transport = stale;
            _stale.Hash = _session.Server!.ProtocolHash ^ 1;
            _remoteDeadline = Time.GetTicksMsec() + RemoteTimeoutMsec;
            // One tick of each end per frame: the remote client is driven from here, a frame at a time.
            _session.FixedTicksPerFrame = 1;
            Enter(Stage.Remote);
        }

        /// <summary>Heads the remote player down the street toward the first mailbox, or stops it.</summary>
        private void SteerRemote(ClientWorld remoteWorld, bool walk)
        {
            _remote.Input.MoveX = 0f;
            _remote.Input.MoveZ = 0f;
            if (!walk) return;
            float px = remoteWorld.Local.X, pz = remoteWorld.Local.Z;
            var goal = remoteWorld.Map.Destinations[0];
            if (_remotePath.Count == 0 && !TilePathfinder.Find(remoteWorld.Map, px, pz, goal.MailboxX, goal.MailboxZ, _remotePath)) return;
            while (true)
            {
                var to = new Vector2(_remotePath[_remoteWaypoint].X - px, _remotePath[_remoteWaypoint].Z - pz);
                if (to.Length() < 0.6f && _remoteWaypoint < _remotePath.Count - 1) { _remoteWaypoint++; continue; }
                if (to.Length() < 0.05f) return;
                to = to.Normalized();
                _remote.Input.MoveX = to.X;
                _remote.Input.MoveZ = to.Y;
                return;
            }
        }

        /// <summary>Playtest nit 10 for a guest: the server took both flags and put the guest before the mailbox of its seat.</summary>
        private void CheckRemoteParked(ClientWorld remoteWorld)
        {
            var server = _session.Server!.World;
            var truth = server.GetPlayer(remoteWorld.LocalId);
            if (truth == null) { Fail("the server does not know the remote player"); return; }
            Check(truth.Playtest == PlaytestMask.All, $"the guest asked for {PlaytestMask.All}, the server noted {truth.Playtest}");
            Check(truth.PlaytestShift == RemoteStartShift && server.StartShift == RemoteStartShift, $"the guest asked for shift {RemoteStartShift}, the server noted {truth.PlaytestShift} and would start at {server.StartShift}");
            Check(server.QuotaWaived && remoteWorld.QuotaWaived && server.RaidsAtShiftStart, "the guest's --no-quota and --raid did not reach the server");
            Check(server.ClockStopped && remoteWorld.Global.ClockStopped, "the guest's --playtest-no-timer did not stop the clock");
            var dest = PlaytestSpot.Mailbox(remoteWorld.Map, truth.Slot);
            PlaytestSpot.Stand(remoteWorld.Map, dest, MoveConstants.From(_session.Content.Balance).Radius, out float x, out float z);
            float onServer = new Vector2(truth.Move.X - x, truth.Move.Z - z).Length();
            float onClient = new Vector2(remoteWorld.Local.X - x, remoteWorld.Local.Z - z).Length();
            Check(onServer < 0.05f && onClient < 0.05f, $"the guest stands {onServer:0.00} m (server) and {onClient:0.00} m (its client) from its place at {dest.Label}");
            var box = AimBox.Mailbox(remoteWorld.Map, dest);
            ViewRay.Aim(remoteWorld.Local, box.X, box.Y, box.Z, out float yaw, out float pitch);
            Check(Mathf.Abs(Mathf.AngleDifference(yaw, _remote.Input.YawRadians)) < 0.01f && Mathf.Abs(pitch - _remote.Input.PitchRadians) < 0.01f,
                $"the guest does not look at the mailbox of {dest.Label}");
            GD.Print($"[smoke] playtest: {RemoteName} joined with {truth.Playtest} and shift {truth.PlaytestShift}, parked at {dest.Label}, clock stopped");
        }

        private void StepRemote()
        {
            var world = _session.Client.World!;
            var server = _session.Server!;
            _remote.Tick();
            _remoteTransport!.Flush();
            _stale.Transport.Poll(_stale);
            _stale.Transport.Flush();

            if (Time.GetTicksMsec() > _remoteDeadline)
            {
                Fail($"ENet step {_remoteStep} timed out: remote client {_remote.State} ({_remote.RejectReason}), server has {server.ClientCount} clients, "
                    + $"the host sees {world.Players.Count} players, stale build rejected with {_stale.Rejected?.ToString() ?? "nothing"}, disconnected {_stale.Disconnected}");
                return;
            }

            switch (_remoteStep)
            {
                case 0:
                {
                    // Joined over the socket: both ends and the host's screen know two players.
                    if (_remote.State != ClientState.Joined || !_remote.World!.HasLocal || _remote.World.Players.Count != 2) break;
                    if (world.Players.Count != 2 || _screen.Players.ViewCount != 2) break;
                    if (_stale.Rejected == null || !_stale.Disconnected) break;
                    if (!world.Global.ClockStopped) break; // the global block follows within a few ticks
                    var remoteWorld = _remote.World;
                    CheckRemoteParked(remoteWorld);
                    Check(_stale.Rejected == RejectReason.ProtocolMismatch, $"a client with another protocol hash was rejected with {_stale.Rejected}");
                    Check(server.ClientCount == 2 && server.World.Players.Count == 2, $"the server has {server.ClientCount} clients and {server.World.Players.Count} players");
                    Check(remoteWorld.Players[remoteWorld.LocalId].Name == RemoteName, "the remote client does not know its own name");
                    Check(world.Players.TryGetValue(remoteWorld.LocalId, out var seen) && seen.Name == RemoteName, "the host does not see the remote player by name");
                    Check(world.IsHost && !remoteWorld.IsHost, "the remote client took the host role");
                    Check(remoteWorld.Global.Phase == RunPhase.Lobby, $"the remote client joined into {remoteWorld.Global.Phase}");
                    _screen.Hud.Refresh();
                    Check(_screen.Hud.HintText.Contains("2 players", StringComparison.Ordinal), $"with a guest in the Lobby the HUD hint is \"{_screen.Hud.HintText}\"");
                    (_remoteStartX, _remoteStartZ) = (remoteWorld.Local.X, remoteWorld.Local.Z);
                    _remoteStep = 1;
                    break;
                }

                case 1:
                {
                    // The remote player walks: its inputs cross the socket, the server moves it, the host sees it move.
                    var remoteWorld = _remote.World!;
                    SteerRemote(remoteWorld, _remoteWalked < RemoteWalkTicks);
                    if (++_remoteWalked < RemoteWalkTicks + 20) break;
                    var truth = server.World.GetPlayer(remoteWorld.LocalId);
                    if (truth == null) { Fail("the server lost the remote player"); return; }
                    float walked = new Vector2(truth.Move.X - _remoteStartX, truth.Move.Z - _remoteStartZ).Length();
                    float predicted = new Vector2(truth.Move.X - remoteWorld.Local.X, truth.Move.Z - remoteWorld.Local.Z).Length();
                    Check(walked > 0.5f, $"the remote player walked {walked:0.00} m on the server");
                    Check(predicted < 0.1f, $"the remote client predicts itself {predicted:0.00} m from the server's position");
                    Check(_remote.SnapshotsReceived > 10, $"only {_remote.SnapshotsReceived} snapshots crossed the socket");
                    Check(_remote.ContainerDesyncs == 0 && _remote.BadPackets == 0, $"remote client: {_remote.ContainerDesyncs} desyncs, {_remote.BadPackets} bad packets");
                    GD.Print($"[smoke] enet: {RemoteName} joined on port {_session.ListenPort}, walked {walked:0.00} m, {_remote.SnapshotsReceived} snapshots, "
                        + $"prediction rms {_remote.PredictionErrorRms:0.000} m; stale build rejected ({_stale.Rejected})");
                    _remote.Disconnect();
                    _remoteStep = 2;
                    break;
                }

                case 2:
                    // Leaving is seen by the server at once and by the host's client a snapshot later.
                    if (server.ClientCount != 1 || server.World.Players.Count != 1 || world.Players.Count != 1) break;
                    // The clock the guest had stopped is the host's again.
                    if (world.Global.ClockStopped) break;
                    Check(!server.World.ClockStopped, "the shift clock stays stopped after the guest who asked for it left");
                    Check(!server.World.QuotaWaived && !server.World.RaidsAtShiftStart && server.World.StartShift == 1, "the guest's playtest flags outlived the guest");
                    Check(_screen.Players.ViewCount <= 2, "player views pile up after a guest left");
                    _remoteDeadline = Time.GetTicksMsec() + RemoteTimeoutMsec;
                    _remoteStep = 3;
                    break;

                case 3:
                    // The run starts; a guest joins in Prep, this time with an account to be known by.
                    if (world.Global.Phase != RunPhase.Prep) { Go(); break; }
                    if (!JoinRemote()) return;
                    _remoteStep = 4;
                    break;

                case 4:
                {
                    if (_remote.State != ClientState.Joined || !_remote.World!.HasLocal || world.Players.Count != 2) break;
                    _awayId = _remote.World.LocalId;
                    if (_screen.Players.NameTagOf(_awayId) != RemoteName) break;
                    // The socket closes mid-run: the same thing to the server as a cable pulled (doc 06 §6).
                    _remote.Disconnect();
                    _remoteStep = 5;
                    break;
                }

                case 5:
                {
                    // Their seat and their body stay, and the host's screen says so.
                    if (server.ClientCount != 1 || !world.Players.TryGetValue(_awayId, out var away) || !away.Away) break;
                    string awayTag = HudText.NameTag(away);
                    if (_screen.Players.NameTagOf(_awayId) != awayTag) break;
                    var truth = server.World.GetPlayer(_awayId);
                    Check(awayTag == $"{RemoteName} (away)", $"the name tag of one who is away reads \"{awayTag}\"");
                    Check(truth != null && truth.Away && server.World.Players.Count == 2, "the server did not keep the seat of the guest who lost the connection");
                    string lost = $"{RemoteName} lost the connection — 02:00 to come back";
                    Check(_session.Feed.Entries.Any(e => e.Text == lost), $"the feed does not say \"{lost}\"");
                    _screen.Hud.Refresh();
                    Check(_screen.Hud.HintText.Contains("0 / 1", StringComparison.Ordinal), $"with the guest away the Prep hint is \"{_screen.Hud.HintText}\"");
                    if (!JoinRemote()) return;
                    _remoteStep = 6;
                    break;
                }

                case 6:
                {
                    if (_remote.State == ClientState.Rejected) { Fail($"the guest who came back was turned away ({_remote.RejectReason})"); return; }
                    if (_remote.State != ClientState.Joined || !_remote.World!.HasLocal) break;
                    if (!world.Players.TryGetValue(_awayId, out var back) || back.Away || _screen.Players.NameTagOf(_awayId) != RemoteName) break;
                    // The same account within the grace is the same player, not a second one.
                    Check(_remote.World.LocalId == _awayId, $"the guest left as {_awayId} and came back as {_remote.World.LocalId}");
                    Check(server.ClientCount == 2 && server.World.Players.Count == 2 && world.Players.Count == 2,
                        $"after the return the server has {server.ClientCount} clients and {server.World.Players.Count} players, the host sees {world.Players.Count}");
                    Check(_session.Feed.Entries.Any(e => e.Text == $"{RemoteName} is back"), "the feed does not say the guest is back");
                    Check(_remote.ContainerDesyncs == 0 && _remote.BadPackets == 0, $"returned client: {_remote.ContainerDesyncs} desyncs, {_remote.BadPackets} bad packets");
                    GD.Print($"[smoke] away: {RemoteName} dropped in {world.Global.Phase}, stood as \"{RemoteName} (away)\", came back as {_awayId}");
                    // Doc 10 §8: the guest wears the Post Red uniform and the Gold cap (its profile is the test's), for all to see.
                    _remote.Send(SimRequest.SetLook(0, GuestUniform, GuestCap));
                    _remoteStep = 7;
                    _remoteWalked = 0;
                    break;
                }

                case 7:
                {
                    // The a5d987e playtest: a guest right before the host, and their name over the top lines of the HUD.
                    var truth = server.World.GetPlayer(_awayId);
                    if (truth == null) { Fail("the server lost the guest who came back"); return; }
                    _session.Client.Input.PitchRadians = 0f;
                    float yaw = _session.Client.Input.YawRadians;
                    truth.Move.X = world.Local.X - MathF.Sin(yaw) * NameTagMetres;
                    truth.Move.Z = world.Local.Z - MathF.Cos(yaw) * NameTagMetres;
                    if (++_remoteWalked < 30) break;
                    CheckNameTag();
                    byte look = (byte)(GuestUniform | GuestCap << 4);
                    Check(world.Players[_awayId].Look == look && _screen.Players.LookOf(_awayId) == look,
                        $"the guest's look is {world.Players[_awayId].Look:x2} at the host, drawn in {_screen.Players.LookOf(_awayId):x2}, not {look:x2}");
                    Shot("nametag");
                    _remoteStep = 8;
                    _remoteWalked = 0;
                    break;
                }

                case 8:
                    if (++_remoteWalked < 3) break;
                    _remote.Disconnect();
                    Finish();
                    break;
            }
        }

        /// <summary>How far before the host the guest stands for the name tag's check: close enough for the name to stand on the hint centred on the top row (design choice 168).</summary>
        private const float NameTagMetres = 0.9f;

        /// <summary>A name that would stand on the HUD is drawn under it, in full (playtest issue (a) of the a5d987e report).</summary>
        private void CheckNameTag()
        {
            var camera = _screen.Camera;
            var tag = SizedLabel3D.Live.FirstOrDefault(l => l.Slides && l.Text == RemoteName && l.IsVisibleInTree());
            if (tag == null) { Check(false, "the guest before the host has no name tag"); return; }
            var size = GetViewport().GetVisibleRect().Size;
            var at = camera.UnprojectPosition(tag.GlobalPosition);
            float tall = tag.ScreenFraction(camera) * size.Y;
            var stands = ScreenBox.Around(at.X, at.Y, tall * tag.Aspect, tall);
            var drawn = ScreenBox.Around(at.X, at.Y + tag.SlidY, tall * tag.Aspect, tall);
            var keepClear = _screen.Hud.KeepClear();
            Check(keepClear.Any(clear => stands.Overlaps(clear)), $"the name of a guest {NameTagMetres} m before the host stands at {at}, clear of the HUD: the check checks nothing");
            Check(tag.Target > 0f && tag.Shown > 0.9f, $"the name of the guest before the host is not drawn (target {tag.Target:0.0}, shown {tag.Shown:0.0})");
            Check(tag.SlidY > 0f && !keepClear.Any(clear => drawn.Overlaps(clear)), $"the name of the guest before the host is drawn {tag.SlidY:0} px lower, at y {drawn.Y0:0}..{drawn.Y1:0}, on the HUD");
            Check(drawn.Y1 < size.Y * 0.5f && drawn.X0 > 0f && drawn.X1 < size.X, $"the name of the guest before the host is drawn at {drawn.X0:0},{drawn.Y0:0}..{drawn.X1:0},{drawn.Y1:0}");
            GD.Print($"[smoke] name tag: \"{RemoteName}\" {NameTagMetres} m before the host would stand at y {stands.Y0:0}..{stands.Y1:0} on the HUD's top lines, is drawn {tag.SlidY:0} px lower at y {drawn.Y0:0}..{drawn.Y1:0}");
        }

        /// <summary>A guest's socket to the host, saying who they are; the one before it is closed.</summary>
        private bool JoinRemote()
        {
            _remoteTransport = EnetClientTransport.Connect("127.0.0.1", _session.ListenPort, out var error);
            if (_remoteTransport == null) { Fail($"no ENet client socket ({error})"); return false; }
            _remote = new ClientRuntime(_session.Content, _remoteTransport, RemoteName, account: RemoteAccount);
            return true;
        }

        private void Enter(Stage stage)
        {
            _stage = stage;
            _stageFrames = 0;
        }

        private void Fail(string failure)
        {
            _failures.Add(failure);
            Finish();
        }

        /// <summary>The "go" key (start / ready / continue), at most once every few frames so the answer can arrive.</summary>
        private void Go()
        {
            if (_goCooldown > 0 || _session.Client.PendingRequestCount > 0) return;
            if (_session.Client.PressGo() != 0) _goCooldown = 6;
        }

        private void StepDeliver(double delta)
        {
            var client = _session.Client;
            var world = client.World!;
            var server = _session.Server!.World;

            // The bot sends its requests itself; the controller only computes the prompt the HUD shows.
            _session.Interaction.Update(delta, false, false);
            _screen.Hud.Refresh();
            var prompt = _session.Interaction.Prompt;
            bool shown = _screen.Hud.PromptText.Length > 0;
            if (shown && (prompt.Kind == InteractKind.OpenIntake || prompt.Kind == InteractKind.CloseIntake)) _sawIntakePrompt = true;
            if (shown && prompt.Kind == InteractKind.Deliver) _sawMailboxPrompt = true;
            if (_screen.Hud.PromptMark == PromptTone.Match && prompt.Kind == InteractKind.Deliver && prompt.AddressMatches) _sawMatchMark = true;
            if (_screen.Hud.PromptMark == PromptTone.Mismatch && prompt.Kind == InteractKind.Deliver && !prompt.AddressMatches) _sawMismatchMark = true;
            _framesSinceInventoryShown = _screen.Inventory.Visible ? _framesSinceInventoryShown + 1 : 0;
            if (_screen.Inventory.Visible && _screen.Inventory.ManifestRows > 0)
            {
                _sawManifest = true;
                // UI polish plan item 4: the shift's tallies head the inventory screen, not the HUD's corner.
                Check(_screen.Inventory.TallyText == HudText.ShiftTally(world.Global) && _screen.Inventory.TallyText.StartsWith("Delivered ", StringComparison.Ordinal),
                    $"in Delivery the inventory screen's head reads \"{_screen.Inventory.TallyText}\"");
                // The f40acb7 playtest: the open Intake covered "Close Intake [E]" and the Post Office's row.
                var panel = _screen.Inventory.GetGlobalRect();
                var promptAt = _screen.Hud.PromptTextRect;
                if (_screen.Hud.PromptText.Length > 0) Check(!panel.Intersects(promptAt), $"the prompt \"{_screen.Hud.PromptText}\" at {promptAt} is under the open inventory screen {panel}");
                foreach (var row in _screen.Hud.TrackerRects)
                    Check(!panel.Intersects(row), $"a tracker row at {row} is under the open inventory screen {panel}");
                // The d0c338e playtest's N14: the screen keeps under the hint's line while it fits over the hotbar.
                float top = _screen.Hud.HintLineBottom, foot = _screen.Hud.HotbarTop;
                if (panel.Size.Y <= foot - top - 12f && _framesSinceInventoryShown > 1)
                    Check(panel.Position.Y >= top, $"the open inventory screen {panel} ({world.Inventory.Def.Rows + world.Inventory.ExtraRows} rows) starts on the hint's line (to {top:0})");
                if (world.Inventory.ExtraRows == 2 && panel.Position.Y >= top && !_sawFourRows)
                {
                    Check(world.HasBackpack && _screen.Inventory.BackpackGrid.IsVisibleInTree(), "with Big Pockets and a kit backpack, the backpack grid is not visible under the divider");
                    Check(_screen.Inventory.TakeAllButton.IsVisibleInTree(), "on the Intake manifest the Take-all button is not visible");
                    _sawFourRows = true;
                    Shot("inventory-four-rows");
                }
            }
            // The d0c338e playtest's N15: "under attack" ran past the Post Office's plate.
            foreach (string tracker in _screen.Hud.TrackerOverflows)
                Check(false, $"the tracker line \"{tracker}\" runs past its plate");
            // The 16e094f playtest: a feed line ran into the prompt card's words.
            if (_screen.Hud.PromptText.Length > 0 && _screen.Hud.PromptShown)
                foreach (var feedAt in _screen.Hud.FeedWordRects)
                    Check(!feedAt.Grow(-2f).Intersects(_screen.Hud.PromptTextRect), $"a feed line at {feedAt} runs into the prompt \"{_screen.Hud.PromptText}\" at {_screen.Hud.PromptTextRect}");
            // The 16e094f playtest's "white pills": no keycap is drawn while there is no prompt.
            if (_screen.Hud.PromptText.Length == 0)
                Check(!_screen.Hud.PromptKeycaps.Any(), $"{_screen.Hud.PromptKeycaps.Count()} empty keycaps drawn with no prompt");
            // The 24cbd0a playtest's N17: the banner ("PROTECTED at the mailbox") lay on the playtest's tag under the plate.
            // Its line stands under the tag while the tag is up, whether it says something or not.
            if (_screen.Hud.PlaytestTagText.Length > 0)
            {
                Check(_screen.Hud.BannerTextRect.Position.Y >= _screen.Hud.PlaytestTagRect.End.Y,
                    $"the banner's line at {_screen.Hud.BannerTextRect} (\"{_screen.Hud.BannerText}\") is on the playtest tag at {_screen.Hud.PlaytestTagRect}");
            }
            // Design choice 168: the hint on the top row keeps off the corner's plate and the trackers standing from the top right.
            if (_screen.Hud.HintTextBox is { } hintWords)
            {
                var corner = _screen.Hud.TopPlate.GetGlobalRect();
                Check(!hintWords.Overlaps(new ScreenBox(corner.Position.X, corner.Position.Y, corner.End.X, corner.End.Y)), $"the hint \"{_screen.Hud.HintText}\" at {hintWords.X0:0}-{hintWords.X1:0} is on the corner's plate {corner}");
                foreach (var row in _screen.Hud.TrackerRects)
                    Check(!hintWords.Overlaps(new ScreenBox(row.Position.X, row.Position.Y, row.End.X, row.End.Y)), $"the hint \"{_screen.Hud.HintText}\" is on a tracker row at {row}");
            }
            foreach (string tracker in _screen.Hud.TrackerTexts)
                Check(!tracker.StartsWith("Delivered", StringComparison.Ordinal) && !tracker.StartsWith("Backlog", StringComparison.Ordinal),
                    $"the HUD's corner still shows \"{tracker}\"");
            if (world.Hotbar.EntryCount + world.Inventory.EntryCount + (world.ActiveBackpack?.EntryCount ?? 0) > 0) _sawCarriedMail = true;
            // Doc 09 §6: a first run's tips stand on the hint's line (the per-frame checks above keep it off the plate and trackers).
            if (_screen.Hud.TipText.Length > 0)
            {
                Check(_screen.Hud.HintText == _screen.Hud.TipText && world.Global.Phase == RunPhase.Delivery, $"the tip \"{_screen.Hud.TipText}\" is not the hint (\"{_screen.Hud.HintText}\") in Delivery");
                if (_tipsSeen.Add(_screen.Hud.TipText) && _tipsSeen.Count == 1) Shot("tip");
            }
            StepCompass(world, server);
            TrackCamera();
            StepMap();
            foreach (char c in FontCheck.MissingGlyphs(_screen.Hud) + FontCheck.MissingGlyphs(_screen.Inventory))
                if (_missingGlyphs.IndexOf(c) < 0) _missingGlyphs += c;
            if (_screen.Hud.EarnPopText.StartsWith("+", StringComparison.Ordinal) && _screen.Hud.EarnPopText.EndsWith(" " + HudText.GoldUnit, StringComparison.Ordinal)) _sawEarnPop = true;
            if (!_themeChecked)
            {
                // UI polish plan item 2: one theme, its two faces, and the marks both can draw.
                _themeChecked = true;
                var (body, display) = _screen.Hud.Faces;
                Check(UiTheme.Body != null && body == UiTheme.Body, $"the prompt is drawn in {body.GetFontName()}, not the theme's body face");
                Check(UiTheme.DisplayFont != null && display == UiTheme.DisplayFont, $"the shift's line is drawn in {display.GetFontName()}, not the theme's display face");
                foreach (char c in "✓✕✗·—×")
                    Check(body.HasChar(c) && display.HasChar(c), $"the theme's faces cannot draw '{c}'");
                GD.Print($"[smoke] theme: the prompt in {body.GetFontName()}, the shift's line in {display.GetFontName()}; both draw ✓ ✕ ✗ · — ×");
            }

            if (_sawIntakePrompt) Shot("intake");
            if (_sawManifest) Shot("manifest");
            if (_sawMatchMark) Shot("match");
            if (_sawMismatchMark) Shot("mismatch");

            if (_bot.StacksDelivered >= WantDelivered && _bot.StacksMisdelivered >= WantMisdelivered && client.PendingRequestCount == 0)
            {
                Check(_mapStep == 3, "the map was never put up and down in the first Delivery");
                client.TickStarting -= _botTick;
                client.Input.MoveX = 0f;
                client.Input.MoveZ = 0f;
                client.Input.Buttons = 0;
                // Back to the frame clock: the same loop a player gets.
                _session.FixedTicksPerFrame = 0;
                _realTimeStartTick = server.Tick;
                Enter(Stage.RealTime);
            }
            else if (server.Tick - _startTick > TimeoutTicks)
            {
                Fail($"timed out after {TimeoutTicks} ticks: delivered {_bot.StacksDelivered}/{WantDelivered}, misdelivered {_bot.StacksMisdelivered}/{WantMisdelivered}, "
                    + $"rejected {_bot.RequestsRejected} (last {_bot.LastRejection}), mail arrived {_mailArrived}");
            }
        }

        /// <summary>
        /// Delivery → Payday → next Prep … → Results. At each Payday and at Results the panel on
        /// screen must show exactly what the server decided.
        /// </summary>
        private void StepRunOut()
        {
            var client = _session.Client;
            var world = client.World!;
            var server = _session.Server!.World;
            var hud = _screen.Hud;
            hud.Refresh();
            foreach (char c in FontCheck.MissingGlyphs(hud))
                if (_missingGlyphs.IndexOf(c) < 0) _missingGlyphs += c;
            TrackAlarm();
            TrackDriver();
            CheckCardDodge();
            CheckRunEvents();
            if (!_beltFeedSeen && _session.Feed.Entries.Any(e => e.Text.StartsWith("A belt delivered", StringComparison.Ordinal))) _beltFeedSeen = true;

            switch (world.Global.Phase)
            {
                case RunPhase.Prep:
                    CheckDraftPick();
                    // Once in the run the host works the land and goes shopping before readying up.
                    if (StepHarvest() || StepBuild() || StepShop() || StepHeal() || StepFortify() || StepDefences() || StepBelts() || StepBike() || StepBoat()) break;
                    if (!world.LocalReady) Go();
                    break;

                case RunPhase.Draft:
                    StepDraft();
                    break;

                case RunPhase.Payday:
                {
                    var summary = world.LastSummary;
                    if (summary == null) break;
                    if (summary.Shift == _checkedSummaryShift)
                    {
                        // Once in the run the host shops from where the shift left them.
                        StepPaydayShop();
                        break;
                    }
                    _checkedSummaryShift = summary.Shift;
                    var truth = server.Run.LastSummary;
                    Check(truth != null && truth.Shift == summary.Shift && truth.Earned == summary.Earned && truth.Quota == summary.Quota
                        && truth.QuotaMet == summary.QuotaMet && truth.Bonus == summary.Bonus && truth.Deliveries == summary.Deliveries,
                        $"the client's summary of shift {summary.Shift} differs from the server's");
                    Check(summary.QuotaMet == (summary.Earned >= summary.Quota), $"shift {summary.Shift}: earned {summary.Earned} of {summary.Quota} but QuotaMet is {summary.QuotaMet}");
                    string want = string.Join("\n", HudText.SummaryLines(world, summary));
                    Check(hud.Overlay.Visible && hud.OverlayText == want, $"at Payday of shift {summary.Shift} the panel shows \"{hud.OverlayText}\", expected \"{want}\"");
                    Check(hud.PhaseText.Contains("PAYDAY", StringComparison.Ordinal), $"at Payday the HUD phase line is \"{hud.PhaseText}\"");
                    // UI polish plan item 7: a stamp turned as if pressed by hand, and the earned gold counting up to the line.
                    var lines = HudText.SummaryLines(world, summary);
                    // Doc 09 §2.9: where the wrong mail went, by the mailboxes' addresses.
                    if (summary.Misdeliveries > 0)
                        Check(summary.MisdeliveredAt.Length > 0 && lines.Any(l => l.StartsWith($"Misdelivered {summary.Misdeliveries} ({summary.MisdeliveredCounts[0]} at {world.Map.GetDestination(summary.MisdeliveredAt[0])!.Label}", StringComparison.Ordinal)),
                            $"at Payday of shift {summary.Shift} the misdeliveries name no mailbox: \"{string.Join(" / ", lines)}\"");
                    var (stamp, degrees) = hud.StampShown;
                    Check(stamp == lines[HudText.StampLine] && Mathf.Abs(degrees - Hud.StampDegrees) < 0.5f, $"at Payday the stamp reads \"{stamp}\" turned {degrees:0.0}°, expected \"{lines[HudText.StampLine]}\"");
                    Check(hud.EarnedShown.StartsWith("Earned ", StringComparison.Ordinal) && hud.EarnedShown.EndsWith($" of {HudText.Gold(summary.Quota)}", StringComparison.Ordinal),
                        $"at Payday the earned line reads \"{hud.EarnedShown}\"");
                    Check(hud.HintText.Contains(summary.QuotaMet ? "uota met" : "Quota missed", StringComparison.Ordinal), $"at Payday the HUD hint is \"{hud.HintText}\"");
                    // Doc 09 §2.9's mail forecast for the next shift (design choice 177), on the card whenever a shift follows.
                    bool follows = !HudText.IsLastShift(world, summary.Shift) && (summary.QuotaMet || world.QuotaWaived);
                    Check(!follows || hud.OverlayText.Contains("\nMail next shift: ~", StringComparison.Ordinal), $"at Payday of shift {summary.Shift} the card has no mail forecast for the next shift: \"{hud.OverlayText}\"");
                    if (follows && _forecastSeen++ == 0) GD.Print($"[smoke] payday: the card's mail forecast \"{lines[^1]}\"");
                    Check(hud.OverlayCloseButtonText == HudText.PaydayContinueButton, $"at Payday the card has close button \"{hud.OverlayCloseButtonText}\", expected \"{HudText.PaydayContinueButton}\"");
                    Check(!_screen.Mouse.Wanted && _screen.Mouse.PanelOpen, "at Payday the mouse is not free for the summary's close button");
                    Shot($"payday{summary.Shift}");
                    break;
                }

                case RunPhase.Results:
                {
                    var results = world.Results;
                    if (results == null) break;
                    if (!_checkedResults)
                    {
                        _checkedResults = true;
                        _results = results;
                        var truth = server.Run.Results;
                        Check(truth != null && truth.Outcome == results.Outcome && truth.Score == results.Score && truth.ShiftsCompleted == results.ShiftsCompleted
                            && truth.Deliveries == results.Deliveries && truth.Players.Count == results.Players.Count,
                            "the client's run results differ from the server's");
                        var tracker = _session.Profile;
                        string want = string.Join("\n", HudText.ResultsLines(world, results, tracker.Profile, tracker.LastGain));
                        Check(hud.Overlay.Visible && hud.OverlayText == want, $"at Results the panel shows \"{hud.OverlayText}\", expected \"{want}\"");
                        Check(hud.StampShown.Text == HudText.ResultsStamp(results, out _), $"at Results the stamp reads \"{hud.StampShown.Text}\"");
                        // Doc 09 §2.11: the seed string on the card, and the shop's key copies it.
                        Check(hud.OverlayText.Contains(HudText.SeedLine(world), StringComparison.Ordinal) && client.SeedToCopy() == HudText.ShareString(world),
                            $"at Results the seed line or its copy is missing (\"{client.SeedToCopy()}\")");
                        CheckProfile(world, results);
                        Check(hud.PhaseText.StartsWith("RESULTS", StringComparison.Ordinal), $"at Results the HUD phase line is \"{hud.PhaseText}\"");
                        // Doc 09 §2.11: "Play again (same seed)", "New seed", "Back to lobby" on the host's keys.
                        Check(hud.HintText == $"{HudText.RerollKey} play again (same seed)   ·   {HudText.SeedKey} new seed   ·   {HudText.SummaryCloseKeys} back to the lobby",
                            $"at Results the HUD hint is \"{hud.HintText}\"");
                        Check(hud.OverlayCloseButtonText == HudText.ResultsBackToLobbyButton, $"at Results the card has close button \"{hud.OverlayCloseButtonText}\", expected \"{HudText.ResultsBackToLobbyButton}\"");
                        Check(!_screen.Mouse.Wanted && _screen.Mouse.PanelOpen, "at Results the mouse is not free for the summary's buttons");
                        Shot("results");
                        // A slower clock again, so the picture is taken before the host leaves the screen.
                        _session.FixedTicksPerFrame = TicksPerFrame;
                        _stageFrames = 0;
                    }
                    else if (++_stageFrames >= 3)
                    {
                        Go();
                        if (_goCooldown > 0)
                        {
                            client.TickStarting -= _botTick;
                            Enter(Stage.BackToLobby);
                        }
                    }
                    break;
                }
            }

            if (_stage == Stage.RunOut && server.Tick - _runOutStartTick > RunTimeoutTicks)
                Fail($"the run did not reach Results within {RunTimeoutTicks} ticks (shift {server.Run.Shift}, {server.Run.Phase}; saw {string.Join(", ", _phases)})");
        }

        /// <summary>At Results the run's XP is in the profile, on the HUD and in the profile's store (doc 07 §7.1).</summary>
        private void CheckProfile(ClientWorld world, RunResults results)
        {
            var tracker = _session.Profile;
            var profile = tracker.Profile;
            var hud = _screen.Hud;
            int xp = -1;
            foreach (var p in results.Players)
                if (p.Player == world.LocalId) xp = p.Xp;
            Check(xp > 0, $"the results give the local player {xp} XP");
            Check(tracker.LastGain != null && tracker.LastGain.Value.Xp == xp, "the profile did not take the run's XP");
            Check(profile.RankXp == _startXp + xp, $"the profile has {profile.RankXp} XP, expected {_startXp} + {xp}");
            Check(profile.Runs == _startRuns + 1, $"the profile counts {profile.Runs} runs, expected {_startRuns + 1}");
            Check(profile.Deliveries == _startDeliveries + _ownDeliveries, $"the profile counts {profile.Deliveries} deliveries, expected {_startDeliveries} + {_ownDeliveries}");
            Check(profile.RecentRuns.Count > 0 && profile.RecentRuns[0].Score == results.Score && profile.RecentRuns[0].ShiftsCompleted == results.ShiftsCompleted,
                "the newest recent run in the profile is not this run");
            int perRank = HudText.RankXpPerRank(world.Content);
            Check(hud.RankText == HudText.Rank(profile, perRank), $"at Results the HUD rank line is \"{hud.RankText}\", expected \"{HudText.Rank(profile, perRank)}\"");
            Check(hud.OverlayText.Contains($"Postal Rank {profile.Rank(perRank)}", StringComparison.Ordinal), "the results panel does not show the Postal Rank");

            Check(tracker.SaveProblem == null, $"saving the profile failed: {tracker.SaveProblem}");
            // One save per Payday and one at Results, and what is stored reads back as the same profile.
            string? stored = tracker.Store.Read();
            if (stored == null) _failures.Add("no profile was stored at Results");
            else
            {
                var read = MetaProfile.FromJson(stored);
                Check(read.ProfileId == profile.ProfileId && read.RankXp == profile.RankXp && read.Runs == profile.Runs && read.BestShift == profile.BestShift
                    && read.Deliveries == profile.Deliveries && read.RecentRuns.Count == profile.RecentRuns.Count, "the stored profile differs from the one in memory");
                // Doc 08 §3.8: the unlocks of the rank, filled (design choice 167).
                var want = RankUnlocks.For(world.Content, profile.Rank(perRank));
                Check(read.Unlocks.Kits.SequenceEqual(want.Kits) && read.Unlocks.Kits.Contains("land") && read.Unlocks.StampTiers == want.StampTiers
                    && read.Unlocks.PerkPools.SequenceEqual(want.PerkPools), $"the stored unlocks are kits {string.Join(",", read.Unlocks.Kits)}, tiers {read.Unlocks.StampTiers}, pools {string.Join(",", read.Unlocks.PerkPools)}");
            }
            GD.Print($"[smoke] profile: +{xp} XP, {HudText.Rank(profile, perRank)}, {profile.Runs} runs, {profile.Deliveries} deliveries");
        }

        private int _compassFrames = -1;
        private string _compassSeen = "";

        /// <summary>
        /// Doc 10 §4.1 Local Knowledge: with mail in the hotbar the host is given the perk; the teal marker then names
        /// the house of the mail in hand. Once seen, the perk stays for the rest of the run (a personal perk).
        /// </summary>
        private void StepCompass(ClientWorld world, SimWorld server)
        {
            if (_compassSeen.Length > 0) return;
            var held = MapGuide.MailInHand(world, _session.Client.Input.HeldSlot);
            if (_compassFrames < 0)
            {
                Check(!_screen.MailCompass.Visible, "the mail compass is up without Local Knowledge");
                if (held == null || world.Local.Dead) return;
                var truth = server.GetPlayer(world.LocalId)!;
                Check(server.GrantPerk(truth, server.Content.Perk("local_knowledge")) == OpResult.Ok, "Local Knowledge was not granted");
                // The d0c338e playtest's N14: Big Pockets twice, so the Intake's screen below has four inventory rows to keep under the hint.
                for (int i = 0; i < 2; i++)
                    Check(server.GrantPerk(truth, server.Content.Perk("big_pockets")) == OpResult.Ok, "Big Pockets was not granted");
                _compassFrames = 0;
                return;
            }
            if (held == null || ++_compassFrames < 6) return;
            var dest = world.Map.FindDestination(held.Stack.Address);
            if (dest == null) return;
            string want = $"Mail for {world.Map.FormatAddress(dest.Address)}";
            if (_screen.MailCompass.Visible && _screen.MailCompass.Text == want && _screen.MailCompass.Tag.StartsWith($"#{dest.Address.Number}  ", StringComparison.Ordinal))
            {
                _compassSeen = $"{_screen.MailCompass.Tag} / {_screen.MailCompass.Text}";
                GD.Print($"[smoke] local knowledge: the teal marker points to the mail's mailbox, \"{_compassSeen}\"");
            }
            else if (_compassFrames > 120) Fail($"with Local Knowledge the mail compass reads \"{_screen.MailCompass.Tag} / {_screen.MailCompass.Text}\" (up: {_screen.MailCompass.Visible}), not for {want}");
        }

        /// <summary>PROGRESS §5h: the Payday / Results card is dodged from its first frame on.</summary>
        private void CheckCardDodge()
        {
            // The e5be644 playtest's N6: the Intake's prompt behind the Draft's "[R] New cards"; N3: the ring on the cards' words.
            if (_screen.Hud.DraftDodgeBox is { } draft)
            {
                Check(!_screen.Hud.CrosshairShown, "the crosshair is drawn over the Draft's cards");
                var promptAt = _screen.Hud.PromptTextRect;
                if (_screen.Hud.PromptText.Length > 0 && _screen.Hud.PromptShown)
                    Check(!draft.Overlaps(new ScreenBox(promptAt.Position.X, promptAt.Position.Y, promptAt.End.X, promptAt.End.Y)),
                        $"the prompt \"{_screen.Hud.PromptText}\" at {promptAt} is on the Draft ({draft.X0:0},{draft.Y0:0})-({draft.X1:0},{draft.Y1:0})");
            }
            if (_screen.Hud.OverlayDodgeBox is { } card)
            {
                Check(!_screen.Hud.CrosshairShown, "the crosshair is drawn over the Payday / Results card");
                // PROGRESS §5h: the card's first frame too. The box dodged is the laid-out card, and the prompt stays off it.
                var promptAt = _screen.Hud.PromptTextRect;
                if (_screen.Hud.PromptText.Length > 0)
                    Check(!card.Overlaps(new ScreenBox(promptAt.Position.X, promptAt.Position.Y, promptAt.End.X, promptAt.End.Y)),
                        $"the prompt \"{_screen.Hud.PromptText}\" at {promptAt} is on the Payday / Results card ({card.X0:0},{card.Y0:0})-({card.X1:0},{card.Y1:0}) on its frame {_overlayFrames}");
                if (_overlayFrames > 0 && _overlayFrames < 4 && ReferenceEquals(_overlaySeen, _screen.Hud.OverlayText))
                {
                    var rect = _screen.Hud.Overlay.GetGlobalRect();
                    Check(MathF.Abs(rect.Position.X - card.X0) < 2f && MathF.Abs(rect.Position.Y - card.Y0) < 2f && MathF.Abs(rect.End.X - card.X1) < 2f && MathF.Abs(rect.End.Y - card.Y1) < 2f,
                        $"the card dodged at ({card.X0:0},{card.Y0:0})-({card.X1:0},{card.Y1:0}) is not where it is laid out, {rect}");
                    _overlayChecks++;
                }
                if (!ReferenceEquals(_overlaySeen, _screen.Hud.OverlayText)) { _overlaySeen = _screen.Hud.OverlayText; _overlayFrames = 0; }
                _overlayFrames++;
            }
            else _overlaySeen = null;
        }

        /// <summary>After Results → Lobby: the whole run as the client saw it.</summary>
        private void VerifyRun()
        {
            var client = _session.Client;
            var world = client.World!;
            var server = _session.Server!.World;
            var hud = _screen.Hud;
            hud.Refresh();

            string seen = string.Join(", ", _phases);
            Check(_phases.Count >= 6 && _phases[0] == RunPhase.Generating && _phases[1] == RunPhase.Prep && _phases[2] == RunPhase.Delivery && _phases[3] == RunPhase.Payday
                && _phases[_phases.Count - 2] == RunPhase.Results && _phases[_phases.Count - 1] == RunPhase.Lobby,
                $"the phases the client saw were: {seen}");
            Check(_overlayChecks > 0, "the Payday / Results card's dodged box was never checked against where it was laid out");
            Check(_summaries.Count >= 1 && _results != null, $"{_summaries.Count} shift summaries and {(_results == null ? "no" : "the")} run results reached the client");
            if (_results != null)
            {
                int met = 0, earned = 0;
                foreach (var s in _summaries) { if (s.QuotaMet) met++; earned += s.Earned + s.Bonus; }
                Check(_results.ShiftsCompleted == met, $"results say {_results.ShiftsCompleted} shifts completed, the summaries say {met}");
                Check(_results.TotalEarned == earned, $"results say {_results.TotalEarned} earned, the summaries add up to {earned}");
                var wantOutcome = world.Global.Mode == RunMode.Practice && met == HudText.ShiftCount(world) ? RunOutcome.Victory : RunOutcome.QuotaMissed;
                Check(_results.Outcome == wantOutcome, $"the run ended as {_results.Outcome} after {met} of {_summaries.Count} quotas");
            }
            VerifyDrafts();
            VerifyShop();
            VerifyHarvest();
            VerifyBuild();
            VerifyHeal();
            VerifyFortify();
            VerifyDefences();
            VerifyBelts();
            VerifyBike();
            VerifyBoat();

            Check(server.Run.Phase == RunPhase.Lobby && server.Run.RunNumber == 1, $"the server is in {server.Run.Phase} of run {server.Run.RunNumber}");
            Check(hud.PhaseText == "LOBBY", $"back in the Lobby the HUD phase line is \"{hud.PhaseText}\"");
            Check(!hud.Overlay.Visible, "the results panel is still shown in the Lobby");
            string rank = HudText.Rank(_session.Profile.Profile, HudText.RankXpPerRank(world.Content));
            Check(hud.RankText == rank, $"back in the Lobby the HUD rank line is \"{hud.RankText}\", expected \"{rank}\"");
            Check(_session.Profile.LastGain == null, "the last run's XP gain is still pending in the Lobby");
            Check(world.Global.Wallet == 0 && server.Economy.Wallet == 0, $"a new run starts with wallet {world.Global.Wallet} (server {server.Economy.Wallet})");
            Check(world.Hotbar.EntryCount + world.Inventory.EntryCount + (world.Backpack?.EntryCount ?? 0) == 0 && !world.HasBackpack, "mail or backpack from the finished run is still carried in the Lobby");
            Check(client.ContainerDesyncs == 0, $"{client.ContainerDesyncs} container desyncs");
            Check(client.BadPackets == 0, $"{client.BadPackets} bad packets");
            Check(_bot.RequestsRejected == 0, $"{_bot.RequestsRejected} bot requests rejected (last {_bot.LastRejection})");
            Check(_missingGlyphs.Length == 0, $"the UI font has no glyph for: {_missingGlyphs}");

            var book = new List<string>();
            foreach (var s in _summaries) book.Add($"{HudText.Gold(s.Earned)}/{HudText.Gold(s.Quota)}");
            GD.Print($"[smoke] run: {seen}; shifts {string.Join(" ", book)}; {(_results == null ? "no results" : $"{_results.Outcome}, score {HudText.Gold(_results.Score)}")}; {server.Tick} ticks");
        }

        private void Verify()
        {
            var client = _session.Client;
            var world = client.World!;
            var server = _session.Server!.World;
            var global = world.Global;
            _screen.Hud.Refresh();

            Check(_spawnDistance <= 3f, $"spawned {_spawnDistance:0.0} m from the spawn pad");
            Check(_mailArrived > 0, "no mail arrived at the Intake");
            Check(_sawIntakePrompt, "the Intake prompt never showed");
            Check(_sawManifest, "the Intake manifest never listed mail");
            Check(_sawFourRows, "the Intake's screen was never seen with four inventory rows (Big Pockets twice) under the hint");
            Check(_sawCarriedMail, "no mail was ever carried");
            // The smoke's profile has no run: shift 1 shows the Intake's tip, and taking mail puts it away for good.
            if (_session.StartShift <= 1 && _startRuns == 0 && _session.Playtest == PlaytestFlags.None)
            {
                Check(_tipsSeen.Contains(HudText.Tip(world, TipTracker.Intake)), $"shift 1 of a first run showed no Intake tip (saw {string.Join(" | ", _tipsSeen)})");
                Check(_session.Profile.Profile.TipsDone.Contains(TipTracker.Intake) && _session.Profile.Profile.TipsDone.Contains(TipTracker.Address),
                    $"the tips done are [{string.Join(", ", _session.Profile.Profile.TipsDone)}] after the bot took and delivered mail");
            }
            Check(_compassSeen.Length > 0, "the Local Knowledge marker was never seen");
            Check(_sawMailboxPrompt, "the mailbox prompt never showed");
            Check(_deliveredEvents > 0 && _paid > 0, "no paid delivery event reached the client");
            Check(_misdeliveredEvents > 0 && _penalties > 0, "no misdelivery penalty event reached the client");

            int expected = _startWallet + _paid - _penalties;
            Check(server.Economy.Wallet == expected, $"server wallet {server.Economy.Wallet}, events add up to {expected}");
            Check(global.Wallet == server.Economy.Wallet, $"client wallet {global.Wallet}, server wallet {server.Economy.Wallet}");
            Check(global.ShiftEarnings == server.Economy.ShiftEarnings, $"client earnings {global.ShiftEarnings}, server {server.Economy.ShiftEarnings}");
            Check(_screen.Hud.WalletText == HudText.Wallet(global), $"HUD shows \"{_screen.Hud.WalletText}\", expected \"{HudText.Wallet(global)}\"");
            Check(_screen.Hud.QuotaText == HudText.Quota(global), $"HUD shows \"{_screen.Hud.QuotaText}\", expected \"{HudText.Quota(global)}\"");
            Check(_screen.Hud.PhaseText.Contains("DELIVERY", StringComparison.Ordinal), $"HUD phase line is \"{_screen.Hud.PhaseText}\"");
            // Design choice 124: gold, "600 g", never dollars or cents.
            foreach (string money in new[] { _screen.Hud.WalletText, _screen.Hud.QuotaText })
                Check(money.EndsWith(" " + HudText.GoldUnit, StringComparison.Ordinal) && money.IndexOfAny(new[] { '$', '¢' }) < 0, $"the HUD shows money as \"{money}\", not in gold");

            Check(client.ContainerDesyncs == 0, $"{client.ContainerDesyncs} container desyncs");
            Check(client.BadPackets == 0, $"{client.BadPackets} bad packets");
            Check(server.Tick - _realTimeStartTick >= 10, $"server advanced only {server.Tick - _realTimeStartTick} ticks in {_realTime:0.00} s of real time");

            Check(_screen.World.MailboxCount == world.Map.Destinations.Count, $"{_screen.World.MailboxCount} mailboxes drawn for {world.Map.Destinations.Count} destinations");
            // The test street's Business Dock at the east end of the quay, drawn with its sign, shut in shift 1.
            foreach (var dock in world.Map.Destinations.Where(d => d.IsDock))
            {
                var sign = _screen.World.GetNodeOrNull<Label3D>($"Dock{dock.Address.Number}");
                Check(sign != null && sign.Text.Contains(HudText.OpensInShift(world.Map.OpensAt(dock)), StringComparison.Ordinal), $"the dock's sign reads \"{sign?.Text}\"");
            }
            Check(_screen.Players.ViewCount == world.Players.Count, $"{_screen.Players.ViewCount} player views for {world.Players.Count} players");
            Check(GetViewport().GetCamera3D() == _screen.Camera, "the first-person camera is not the active camera");
            var view = _screen.Players.LocalView;
            var player = server.GetPlayer(world.LocalId);
            if (view == null || player == null) _failures.Add("no local player view or server player");
            else
            {
                // First person: the camera sits at the player's eye position, and the player's body is not drawn.
                var eye = FirstPersonCamera.EyePosition(new Vector3(player.Move.X, player.Move.Y, player.Move.Z));
                float off = _screen.Camera.GlobalPosition.DistanceTo(eye);
                Check(off <= 0.05f, $"the camera is {off:0.00} m from the server player's eye position {eye}");
                Check(Mathf.IsEqualApprox(_screen.Camera.GlobalPosition.Y - player.Move.Y, SimConstants.EyeHeight), $"the camera is {_screen.Camera.GlobalPosition.Y - player.Move.Y:0.00} m above the feet, eye height is {SimConstants.EyeHeight}");
                Check(_maxEyeOffset <= 0.001f, $"the camera strayed {_maxEyeOffset:0.000} m from the local player's eyes");
                Check(_maxAimOffset <= 0.001f, $"the camera's aim strayed {_maxAimOffset:0.000} from the interact ray");
                Check(view.Bodiless && view.GetChildCount() == 0, "the local player's body is drawn in first person");
            }
            Check(_labels > 0, "no world labels were checked");
            Check(_maxLabelOver <= 1.001f, $"the world label \"{_biggestLabel}\" grew to {_maxLabelOver:0.00} times its screen cap");
            Check(_farLabel.Length == 0, $"the world label {_farLabel} was still drawn past its fade distance");
            Check(_hudLabel.Length == 0, $"the world label {_hudLabel} was drawn on the HUD");
            Check(_maxLabelsHidden > 0, "no world label was ever hidden: the street's far labels pile up");
            Check(_stackedLabels.Length == 0, $"two world labels were drawn on each other: {_stackedLabels}");
            Check(_maxLabelsDrawn >= 3, $"never more than {_maxLabelsDrawn} world labels were drawn at once: the pile-up check saw no street");

            Check(_sawMatchMark, "the HUD never drew the match tick for a stack at its own mailbox");
            Check(_sawMismatchMark, "the HUD never drew the mismatch cross for a stack at a wrong mailbox");
            Check(_missingGlyphs.Length == 0, $"the UI font has no glyph for: {_missingGlyphs}");
            var screenRect = GetViewport().GetVisibleRect().Grow(-8f);
            foreach (var control in _screen.Hud.TopRow)
            {
                var rect = control.GetGlobalRect();
                Check(screenRect.Encloses(rect), $"HUD {control.Name} at {rect} is not fully inside the screen {screenRect}");
                var min = control.GetCombinedMinimumSize();
                Check(rect.Size.Y >= min.Y && rect.Size.X >= min.X, $"HUD {control.Name} is {rect.Size}, its text needs {min}");
            }

            // The top left group (nit 14; design choice 168): the shift's line, clock bar, gold, quota line and bar, each
            // clear of the next, on their small plate in the corner, the hint beside it on the top row.
            var stack = _screen.Hud.TopStack;
            for (int i = 0; i + 1 < stack.Length; i++)
            {
                Rect2 upper = stack[i].GetGlobalRect(), lower = stack[i + 1].GetGlobalRect();
                Check(upper.End.Y + 2f <= lower.Position.Y, $"HUD {stack[i].Name} (down to {upper.End.Y:0}) touches {stack[i + 1].Name} (from {lower.Position.Y:0})");
            }
            var plate = _screen.Hud.TopPlate.GetGlobalRect();
            for (int i = 0; i < stack.Length; i++)
            {
                var rect = stack[i].GetGlobalRect();
                Check(plate.Encloses(rect), $"HUD {stack[i].Name} at {rect} is not on the top plate {plate}");
                Check(rect.Size.Y >= stack[i].GetCombinedMinimumSize().Y, $"HUD {stack[i].Name} is {rect.Size.Y:0} high, its text needs {stack[i].GetCombinedMinimumSize().Y:0}");
            }
            Check(stack.Length == 5 && stack[0].Name == "Phase" && stack[2].Name == "Wallet" && stack[3].Name == "Quota", $"in Delivery the top plate holds {string.Join(", ", stack.Select(c => c.Name.ToString()))}");
            // Evan's "smaller elements in the top left": the corner, inside the safe area, far smaller than the old top-centre plate (448 × 160).
            Check(plate.Position.X >= Hud.SafeMargin - TopCorner.PlatePad - 0.5f && plate.Position.X + plate.Size.X * 0.5f < GetViewport().GetVisibleRect().Size.X * 0.3f
                    && plate.Size.X <= 280f && plate.End.Y <= Hud.SafeMargin + 90f,
                $"the top plate {plate} is not a small group in the top left corner");
            Check(_sawEarnPop, "no \"+… g\" rose beside the gold for a paid delivery");
            Check(_maxPhaseWidth > 0f && _maxPhaseWidth <= plate.Size.X - 16f, $"the shift's line grew to {_maxPhaseWidth:0} wide, the top plate is {plate.Size.X:0}");

            GD.Print($"[smoke] delivered {_bot.StacksDelivered} stacks ({_deliveredEvents} items, +{HudText.Gold(_paid)}), "
                + $"misdelivered {_bot.StacksMisdelivered} ({_misdeliveredEvents} items, -{HudText.Gold(_penalties)}), "
                + $"rejected {_bot.RequestsRejected}; {_screen.Hud.WalletText}; {_screen.Hud.QuotaText}; "
                + $"{server.Tick - _startTick} ticks, prediction rms {client.PredictionErrorRms:0.000} m");
        }

        private int _forecastSeen;

        private void Check(bool ok, string failure)
        {
            if (!ok) _failures.Add(failure);
        }

        private void Finish()
        {
            _stage = Stage.Done;
            _watchdog?.Dispose();
            Harness.Finish(this, _failures);
        }
    }
}
