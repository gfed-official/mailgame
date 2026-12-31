using System;
using System.Globalization;
using Godot;
using PerformativeMail.Client.InputHandling;
using PerformativeMail.Client.Menu;
using PerformativeMail.Client.Meta;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim;
using PerformativeMail.Sim.World;
using PerformativeMail.Sim.Content;

namespace PerformativeMail.App
{
    /// <summary>
    /// Entry point (scenes/Main.tscn). "--server" is the dedicated server (<see cref="DedicatedServerNode"/>,
    /// its flags in <see cref="Server.Dedicated.DedicatedOptions"/>). A plain windowed launch with no flags
    /// (or explicit <c>--menu</c>) opens the Main Menu (doc 09 §2.1); every existing CLI flag and harness path
    /// bypasses the menu byte-for-byte, and headless/dedicated launches never show a menu.
    /// User arguments (after "--"): --menu (opt-in main menu; with --shots=DIR saves menu screenshots),
    /// --seed=N, --name=X, --world=island (host: the seed's generated Small Island town, doc 02; --map=ID for
    /// a map by id), --quick (skip Lobby and Prep), --debug-world (the showcase map of design choice 119,
    /// everything built and running, the debug toggles on; with --smoke its own smoke, with --shots=DIR a
    /// picture of each station's bookmark, then quit), --profile=FILE (instead of user://profile.json),
    /// --settings=FILE (instead of user://settings.json), --port=N (host: the UDP port to listen on, 0 = any
    /// free one), --solo (host: do not listen), --join=ADDRESS[:PORT] (join that host instead of hosting),
    /// --bot (a DeliveryBot plays this client; with --wait-players=N a hosting bot starts the run at N players,
    /// with --quit-after=SECONDS it ends with a verdict), --smoke, and with a window --shots=DIR to make
    /// the smoke save screenshots, --low (no lamp lights, shadows, bloom or anti-aliasing), --lookdev=DIR
    /// (pictures of the world from a tour of viewpoints, then quit; --lookdev-views=name:ex,ey,ez:tx,ty,tz[:night];…
    /// for views of one's own).
    /// For live checks, on a host and on a --join guest alike, and all off unless given:
    /// --playtest-no-timer (the shift clock stands while this player is in the game; the host's
    /// "go" key ends the shift), --playtest-mailbox (this player starts, and starts every shift,
    /// before a mailbox with mail for it), --shift=N (the run starts at shift N, with that shift's
    /// quota and raid), --no-quota (a missed quota does not end the run), --raid (the night raid
    /// comes five seconds into every shift, also in shift 1) and --playtest-package (this player
    /// has four Small Packages for the mail cannon when a shift starts and when they are back on
    /// their feet), --playtest-wallet=N (runs start with N gold in the team's wallet; asked for in a run
    /// under way, the wallet is topped up to it at once), --playtest-materials (this player's pockets are topped up
    /// to 20 Logs and 40 Stone when a shift's Prep or Delivery starts and when they are back on their feet),
    /// --playtest-stamps (as host, every tier of the Postage Stamps is open whatever the Postal Rank), --event=ID (as host, that
    /// run event of content/events comes in every shift it may, doc 10 §6). With --smoke they are not played with but checked:
    /// "--smoke --shift=2 --no-quota --raid --playtest-package" is the smoke of the raid playtest.
    /// </summary>
    public partial class Boot : Node
    {
        private const string DefaultName = "Postie";

        private ContentDb _content = null!;
        private MetaProfile _profile = null!;
        private IProfileStore _profileStore = null!;
        private SettingsTracker _settings = null!;

        private CanvasLayer? _menuLayer;
        private MainMenuController? _menuController;
        private MainMenuPanel? _menuPanel;
        private GameSession? _session;
        private GameScreen? _screen;

        private uint _seed = 1;
        private string? _shots, _join, _lookDev, _lookDevViews, _perfCapture, _forcedEvent;
        private string[]? _forcedPerks;
        private bool _smoke, _quick, _debugWorld, _solo, _bot, _low, _forceTips, _boatRoute, _menuShots, _beltShots, _perkDropShot, _perkChoiceShot, _perkChoiceGuest, _beltStreetShot, _beltStreetGuest, _buildMenuShot, _pickupTest, _pickupObserver, _windupShot, _exitShot, _beltRampShot, _constructPadShot, _v08Shots, _vehicleSlopeShots, _v12Shots, _watchShot, _watchGuest, _truckPayShot, _truckPayGuest, _nolimitsShot, _nolimitsGuest, _parcelShot, _parcelGuest, _ffaShot, _ffaGuest, _weaponsShot, _weaponsGuest;
        private bool _bossPlay, _fpsCapShot, _fpsCapCheck, _perkCodexShot;
        private string? _windupTwo, _boss, _bossWide;
        private int _bossFrom, _bossTo = int.MaxValue, _bossEvery = 1;
        private int? _port;
        private int _waitPlayers = 1, _startShift, _startWallet, _raidersAlive;
        private double _quitAfter, _netLatency, _netJitter, _netLoss, _perfSeconds = 60;
        private PlaytestFlags _playtest = PlaytestFlags.None;
        private string _mapId = "test_street";
        private FactoryPreset? _factory;

        public override void _Ready()
        {
            string[] userArgs = OS.GetCmdlineUserArgs();
            // "--server": the dedicated server (doc 07 §3) — no theme, profile, input actions or views.
            if (Server.Dedicated.DedicatedOptions.Wanted(userArgs))
            {
                AddChild(new DedicatedServerNode { Name = "DedicatedServer" });
                return;
            }
            // The UI's faces into its theme before the first control is made (UI polish plan item 2).
            Client.UI.UiTheme.Load();

            string? name = null, profilePath = null, settingsPath = null;
            static bool Opt(string arg, string prefix, out string val)
            {
                bool ok = arg.StartsWith(prefix, StringComparison.Ordinal) && arg.Length > prefix.Length;
                val = ok ? arg.Substring(prefix.Length) : "";
                return ok;
            }
            static bool IntOpt(string arg, string prefix, out int val, int min = int.MinValue, int max = int.MaxValue) =>
                Opt(arg, prefix, out string s) && int.TryParse(s, out val) && val >= min && val <= max || (val = 0) != 0;
            static bool DoubleOpt(string arg, string prefix, out double val, double min = double.NegativeInfinity) =>
                Opt(arg, prefix, out string s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out val) && val >= min || (val = 0) != 0;

            bool explicitSeed = false;
            for (int ai = 0; ai < userArgs.Length; ai++)
            {
                string arg = userArgs[ai];
                if (arg == "--smoke") _smoke = true;
                else if (arg == "--playtest-no-timer") _playtest |= PlaytestFlags.NoTimer;
                else if (arg == "--playtest-mailbox") _playtest |= PlaytestFlags.AtMailbox;
                else if (arg == "--no-quota") _playtest |= PlaytestFlags.NoQuota;
                else if (arg == "--raid") _playtest |= PlaytestFlags.RaidNow;
                else if (arg == "--playtest-package") _playtest |= PlaytestFlags.Packages;
                else if (arg == "--playtest-materials") _playtest |= PlaytestFlags.Materials;
                else if (arg == "--playtest-stamps" || arg == "--playtest-unlocks") _playtest |= PlaytestFlags.AllUnlocks;
                else if (IntOpt(arg, "--shift=", out int n, 1, byte.MaxValue)) _startShift = n;
                // Gold, as the HUD shows it ("500"); the sim's amounts are one gold a unit (design choice 124).
                else if (Opt(arg, "--playtest-wallet=", out string walletText)
                    && int.TryParse(walletText, NumberStyles.None, CultureInfo.InvariantCulture, out int gold) && gold > 0)
                    _startWallet = Math.Min(PlaytestMask.MaxWallet, gold);
                else if (Opt(arg, "--event=", out string ev)) _forcedEvent = ev;
                else if (Opt(arg, "--playtest-perks=", out string perksText))
                    _forcedPerks = perksText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                // Doc 09 §6's onboarding tips on a profile that has played (design choice 173); the client's own, not the server's.
                else if (arg == "--playtest-tips") _forceTips = true;
                // Doc 11 §4's Motor Boat to the second town, smoked on its own (design choice 175).
                else if (arg == "--boat-route") _boatRoute = true;
                else if (arg == "--quick") _quick = true;
                // Design choice 119: the showcase map, everything built and running, the debug toggles on.
                else if (arg == "--debug-world") { _debugWorld = true; _mapId = "debug_world"; }
                else if (arg == "--belt-shots") _beltShots = true;
                else if (arg == "--perk-drop-shot") _perkDropShot = true;
                else if (arg == "--belt-street-shot") _beltStreetShot = true;
                else if (arg == "--belt-street-guest") _beltStreetGuest = true;
                else if (arg == "--build-menu-shot") _buildMenuShot = true;
                else if (arg == "--pickup-test") _pickupTest = true;
                else if (arg == "--pickup-observer") _pickupObserver = true;
                else if (arg == "--windup-shot") _windupShot = true;
                // Prototype of the exit bosses, played by a bot; --shots=DIR saves the frames of --boss-frames=FROM-TO.
                else if (Opt(arg, "--boss=", out string bossKind) && (bossKind == "giant" || bossKind == "tank"))
                {
                    _boss = bossKind;
                    _solo = _quick = true;
                    _playtest |= PlaytestFlags.NoQuota | PlaytestFlags.RaidNow | PlaytestFlags.Packages;
                    if (_startShift == 0) _startShift = bossKind == "giant" ? 10 : 15;
                }
                else if (Opt(arg, "--boss-frames=", out string bf) && bf.Split('-') is { Length: 2 } ft && int.TryParse(ft[0], out _bossFrom) && int.TryParse(ft[1], out _bossTo)) { }
                else if (IntOpt(arg, "--boss-every=", out int be, 1)) _bossEvery = be;
                // Fought by the person at the keyboard instead of the bot.
                else if (arg == "--boss-play") _bossPlay = true;
                else if (Opt(arg, "--boss-wide=", out string bw)) _bossWide = bw;
                else if (arg == "--exit-shot")
                {
                    _exitShot = true;
                    _playtest |= PlaytestFlags.NoQuota | PlaytestFlags.RaidNow;
                    if (_startShift == 0) _startShift = 10;
                }
                else if (Opt(arg, "--windup-two=", out string wt) && (wt == "host" || wt == "guest")) _windupTwo = wt;
                else if (arg == "--belt-ramp-shot") _beltRampShot = true;
                else if (arg == "--construct-pad-shot") { _constructPadShot = true; _playtest |= PlaytestFlags.NoTimer | PlaytestFlags.NoQuota; }
                else if (arg == "--v08-shots")
                {
                    _v08Shots = true;
                    _playtest |= PlaytestFlags.NoTimer | PlaytestFlags.NoQuota;
                    if (_mapId == "test_street") _mapId = WorldGenerator.SmallIsland;
                    if (ai + 1 < userArgs.Length && !userArgs[ai + 1].StartsWith("--", StringComparison.Ordinal)) _shots = userArgs[++ai];
                }
                else if (Opt(arg, "--v08-shots=", out string v08Dir))
                {
                    _v08Shots = true;
                    _shots = v08Dir;
                    _playtest |= PlaytestFlags.NoTimer | PlaytestFlags.NoQuota;
                    if (_mapId == "test_street") _mapId = WorldGenerator.SmallIsland;
                }
                else if (arg == "--v12-shots")
                {
                    _v12Shots = true;
                    _playtest |= PlaytestFlags.NoTimer | PlaytestFlags.NoQuota;
                    if (_mapId == "test_street") _mapId = WorldGenerator.SmallIsland;
                    if (ai + 1 < userArgs.Length && !userArgs[ai + 1].StartsWith("--", StringComparison.Ordinal)) _shots = userArgs[++ai];
                }
                else if (Opt(arg, "--v12-shots=", out string v12Dir))
                {
                    _v12Shots = true;
                    _shots = v12Dir;
                    _playtest |= PlaytestFlags.NoTimer | PlaytestFlags.NoQuota;
                    if (_mapId == "test_street") _mapId = WorldGenerator.SmallIsland;
                }
                else if (arg == "--watch-shot") _watchShot = true;
                else if (arg == "--watch-guest") _watchGuest = true;
                else if (arg == "--truckpay-shot") _truckPayShot = true;
                else if (arg == "--truckpay-guest") _truckPayGuest = true;
                else if (arg == "--nolimits-shot") _nolimitsShot = true;
                else if (arg == "--nolimits-guest") _nolimitsGuest = true;
                else if (arg == "--parcel-shot") _parcelShot = true;
                else if (arg == "--parcel-guest") _parcelGuest = true;
                else if (arg == "--ffa-shot") { _ffaShot = true; _playtest |= PlaytestFlags.NoTimer; }
                else if (arg == "--ffa-guest") _ffaGuest = true;
                else if (arg == "--weapons-shot") { _weaponsShot = true; _playtest |= PlaytestFlags.NoTimer; }
                else if (arg == "--weapons-guest") _weaponsGuest = true;
                else if (arg == "--perk-choice-shot") { _perkChoiceShot = true; _playtest |= PlaytestFlags.NoTimer; }
                else if (arg == "--perk-choice-guest") _perkChoiceGuest = true;
                // Doc 02: the seed's own Small Island town instead of the test street.
                else if (arg == "--world=island") _mapId = WorldGenerator.SmallIsland;
                else if (arg == "--world=large") _mapId = LargeIslandGenerator.LargeIsland;
                else if (Opt(arg, "--map=", out string mapArg)) _mapId = mapArg;
                else if (arg == "--solo") _solo = true;
                else if (arg == "--bot") _bot = true;
                else if (arg == "--low") _low = true;
                else if (IntOpt(arg, "--wait-players=", out int w)) _waitPlayers = w;
                else if (DoubleOpt(arg, "--quit-after=", out double q)) _quitAfter = q;
                else if (IntOpt(arg, "--port=", out int p, 0, 65535)) _port = p;
                else if (Opt(arg, "--join=", out string j)) _join = j;
                // Doc 06 §9's network conditioner on a guest's end of the wire (design choice 187).
                else if (DoubleOpt(arg, "--net-latency=", out double lat, 0)) _netLatency = Math.Min(lat, 2000);
                else if (DoubleOpt(arg, "--net-jitter=", out double jit, 0)) _netJitter = Math.Min(jit, 1000);
                else if (IntOpt(arg, "--net-timeout=", out int timeout, 0)) Net.Enet.TimeoutSeconds = Math.Min(timeout, 3600);
                else if (DoubleOpt(arg, "--net-loss=", out double loss, 0)) _netLoss = Math.Min(loss, 100);
                else if (Opt(arg, "--shots=", out string sh)) _shots = sh;
                else if (Opt(arg, "--lookdev=", out string ld)) _lookDev = ld;
                // M5 story 3c: the client's frame times in a bot-played finale (design choice 195).
                else if (Opt(arg, "--perf-capture=", out string pc)) _perfCapture = pc;
                else if (arg == "--no-belt-lod") Client.Presentation.BeltItemsView.LodEnabled = false;
                else if (DoubleOpt(arg, "--perf-seconds=", out double ps) && ps > 0) _perfSeconds = ps;
                // The load presets of design choices 188 and 191, for a host as for --server.
                else if (Opt(arg, "--playtest-factory=", out string fpText) && FactoryPreset.TryParse(fpText, out var fp)) _factory = fp;
                else if (IntOpt(arg, "--playtest-raiders=", out int ra, 0)) _raidersAlive = Math.Min(ra, 48);
                else if (Opt(arg, "--lookdev-views=", out string ldv)) _lookDevViews = ldv;
                else if (Opt(arg, "--seed=", out string seedText) && uint.TryParse(seedText, out uint s)) { _seed = s; explicitSeed = true; }
                else if (Opt(arg, "--name=", out string nm)) name = nm;
                else if (Opt(arg, "--profile=", out string pf)) profilePath = pf;
                else if (Opt(arg, "--settings=", out string sf)) settingsPath = sf;
                else if (arg == "--fps-cap-shot") _fpsCapShot = true;
                else if (arg == "--fps-cap-check") _fpsCapCheck = true;
                else if (arg == "--perk-codex-shot") _perkCodexShot = true;
            }

            string? vehicleSlopeShotDir = System.Environment.GetEnvironmentVariable("MAILGAME_VEHICLE_SLOPE_SHOT_DIR");
            if (!string.IsNullOrWhiteSpace(vehicleSlopeShotDir))
            {
                _vehicleSlopeShots = true;
                _shots = vehicleSlopeShotDir;
                _playtest |= PlaytestFlags.NoTimer | PlaytestFlags.NoQuota;
                if (_mapId == "test_street") _mapId = WorldGenerator.SmallIsland;
                if (!explicitSeed) _seed = 13;
            }
            if (!_v12Shots && System.Environment.GetEnvironmentVariable("MAILGAME_ENEMY_SLOPE_SHOT_DIR") is { Length: > 0 } envV12Dir)
            {
                _v12Shots = true;
                _shots = envV12Dir;
                _playtest |= PlaytestFlags.NoTimer | PlaytestFlags.NoQuota;
                if (_mapId == "test_street") _mapId = WorldGenerator.SmallIsland;
            }
            if (_v12Shots && !explicitSeed) _seed = 13;

            try
            {
                _content = ContentDb.Load(new GodotContentSource());
            }
            catch (ContentException e)
            {
                foreach (string error in e.Errors) GD.PrintErr("[content] ", error);
                GetTree().Quit(2);
                return;
            }

            bool isHeadless = DisplayServer.GetName() == "headless";
            bool showMenu = !_vehicleSlopeShots && !_v12Shots && LaunchPolicy.ShouldShowMainMenu(userArgs, isHeadless);
            _menuShots = !_vehicleSlopeShots && !_v12Shots && LaunchPolicy.ShouldRunMenuShots(userArgs, isHeadless, _shots);

            GD.Print($"[boot] content {_content.ContentHash:x8}, seed {_seed}, {(showMenu ? "menu" : _smoke ? "smoke" : _join != null ? $"join {_join}" : "host")}");

            // The smoke, bots, and shot runs never touch the player's own profile: they keep one in memory unless told a file.
            _profileStore = profilePath != null ? new FileProfileStore(profilePath)
                : _smoke || _bot || _boss != null || _menuShots || _perkDropShot || _perkChoiceShot || _perkChoiceGuest || _beltStreetShot || _beltStreetGuest || _buildMenuShot || _pickupTest || _pickupObserver || _windupShot || _exitShot || _windupTwo != null || _beltRampShot || _constructPadShot || _v08Shots || _vehicleSlopeShots || _v12Shots || _watchShot || _watchGuest || _truckPayShot || _truckPayGuest || _nolimitsShot || _nolimitsGuest || _ffaShot || _ffaGuest || _weaponsShot || _weaponsGuest ? new MemoryProfileStore()
                : new FileProfileStore(ProjectSettings.GlobalizePath("user://profile.json"));
            _profile = ProfileTracker.LoadOrCreate(_profileStore, DefaultName, out string? problem);
            if (problem != null) GD.PrintErr($"[profile] could not read the profile ({problem}); it was set aside and a new one started");
            if (name != null) _profile.DisplayName = name;
            else if (_profile.DisplayName.Length == 0) _profile.DisplayName = DefaultName;
            int perRank = _content.Balance.GetInt("rankXpPerRank");
            GD.Print($"[boot] profile {_profile.DisplayName}: rank {_profile.Rank(perRank)}, {_profile.RankXp} XP, {_profile.Runs} runs");

            // A software renderer (the smoke under xvfb) draws the full look at about a frame a second.
            // Set WorldView.Cheap before applying settings so --low overrides effective graphics without mutating saved settings.
            string adapter = RenderingServer.GetVideoAdapterName() ?? "";
            WorldView.Cheap = _low || ((_smoke || _menuShots || _perkDropShot || _perkChoiceShot || _perkChoiceGuest || _beltStreetShot || _beltStreetGuest || _buildMenuShot || _windupShot || _exitShot || _windupTwo != null || _beltRampShot || _constructPadShot || _watchShot || _watchGuest || _truckPayShot || _truckPayGuest || _nolimitsShot || _nolimitsGuest || _ffaShot || _ffaGuest || _weaponsShot || _weaponsGuest) && adapter.Contains("llvmpipe", StringComparison.OrdinalIgnoreCase));

            // Client settings (user://settings.json); automated runs keep settings in memory unless --settings is given.
            ISettingsStore settingsStore = settingsPath != null ? new FileSettingsStore(settingsPath)
                : _smoke || _bot || _boss != null || isHeadless || _lookDev != null || _perfCapture != null || _menuShots || _perkDropShot || _perkChoiceShot || _perkChoiceGuest || _beltStreetShot || _beltStreetGuest || _buildMenuShot || _windupShot || _exitShot || _windupTwo != null || _beltRampShot || _constructPadShot || _v08Shots || _vehicleSlopeShots || _v12Shots || _watchShot || _watchGuest || _truckPayShot || _truckPayGuest || _nolimitsShot || _nolimitsGuest || _parcelShot || _parcelGuest || _ffaShot || _ffaGuest || _weaponsShot || _weaponsGuest ? new MemorySettingsStore()
                : new FileSettingsStore(ProjectSettings.GlobalizePath("user://settings.json"));
            var loadedSettings = SettingsTracker.LoadOrDefault(settingsStore, out string? settingsProblem);
            if (settingsProblem != null) GD.PrintErr($"[settings] could not read settings ({settingsProblem}); using defaults");
            _settings = new SettingsTracker(loadedSettings, settingsStore);
            _settings.Changed += OnSettingsChanged;
            SettingsPanel.ApplyRuntime(_settings.Settings, allowWindowMode: !_smoke && !_bot && _lookDev == null && _perfCapture == null && !_menuShots && !_perkDropShot && !_perkChoiceShot && !_perkChoiceGuest && !_beltStreetShot && !_beltStreetGuest && !_buildMenuShot && !_windupShot && !_exitShot && _windupTwo == null && !_beltRampShot && !_constructPadShot && !_v08Shots && !_vehicleSlopeShots && !_v12Shots && !_watchShot && !_watchGuest && !_truckPayShot && !_truckPayGuest && !_ffaShot && !_ffaGuest && !_weaponsShot && !_weaponsGuest && !isHeadless);
            if (!isHeadless)
            {
                var gfx = WorldView.CurrentGraphics;
                GD.Print($"[settings] fps cap {GameSettings.FpsCapLabel(_settings.Settings.FpsCap)}, engine max fps {Engine.MaxFps}, graphics {GraphicsSettings.PresetLabel(_settings.Settings.Graphics.Preset)} (tier {GraphicsSettings.PresetLabel(gfx.QualityTier)}, tonemap {GraphicsSettings.TonemapLabel(gfx.Tonemap)}, {(gfx.IsForwardPlus ? "Forward+" : "Compatibility")}{(gfx.ForceLow ? ", --low" : "")})");
            }

            InputActions.Register();

            if (showMenu)
            {
                ShowMainMenu();
                if (_fpsCapShot && _shots != null)
                {
                    var fpsDriver = new FpsCapShotDriver { Name = "FpsCapShotDriver", ShotDir = _shots, CheckOnly = _fpsCapCheck, Settings = _settings, Menu = _menuController!, Panel = _menuPanel! };
                    AddChild(fpsDriver);
                }
                if (_perkCodexShot && _shots != null)
                {
                    var codexDriver = new PerkCodexShotDriver { Name = "PerkCodexShotDriver", ShotDir = _shots, Menu = _menuController!, Panel = _menuPanel! };
                    AddChild(codexDriver);
                }
                if (_menuShots && _shots != null && !_fpsCapShot && !_perkCodexShot)
                {
                    var shotDriver = new MenuShotDriver { Name = "MenuShotDriver" };
                    shotDriver.Setup(_shots, _menuController!, _menuPanel!, () => _session, () => _screen);
                    AddChild(shotDriver);
                }
                return;
            }

            StartSessionFromCli();
        }

        private static void OnSettingsChanged(GameSettings settings) => WorldView.ApplySettings(settings);

        public override void _ExitTree()
        {
            if (_settings != null) _settings.Changed -= OnSettingsChanged;
        }

        private void EnsureMainMenu()
        {
            if (_menuPanel != null) return;
            _menuController = new MainMenuController(_content, _profile, _profileStore, GameSession.DefaultPort);
            _menuController.HostArcadeRequested += OnMenuHostArcade;
            _menuController.JoinRequested += OnMenuJoin;
            _menuController.CancelConnectRequested += OnMenuCancelConnect;
            _menuController.QuitRequested += () => GetTree().Quit(0);

            _menuLayer = new CanvasLayer { Name = "MenuLayer", Layer = 2 };
            AddChild(_menuLayer);
            _menuPanel = new MainMenuPanel();
            _menuPanel.Setup(_menuController, _settings, allowWindowMode: !_menuShots);
            _menuLayer.AddChild(_menuPanel);
        }

        private void ShowMainMenu(string? notice = null)
        {
            EnsureMainMenu();
            if (DisplayServer.GetName() != "headless") Godot.Input.MouseMode = Godot.Input.MouseModeEnum.Visible;
            _menuController!.OnReturnedFromSession(notice);
            _menuPanel!.Visible = true;
            _menuPanel.Refresh();
        }

        private void HideMainMenu()
        {
            if (_menuPanel != null) _menuPanel.Visible = false;
        }

        private void OnMenuHostArcade()
        {
            TeardownSession();
            HideMainMenu();
            int listen = _solo ? -1 : _port ?? (_menuShots ? 0 : GameSession.DefaultPort);
            StartHostedSession(listen, quickStart: _quick || _debugWorld, fromMenu: true);
        }

        private void OnMenuJoin(string address, int port)
        {
            TeardownSession();
            StartRemoteSession(address, port, fromMenu: true);
        }

        private void OnMenuCancelConnect() => TeardownSession();

        private void StartSessionFromCli()
        {
            // The smoke without playtest flags checks the game as it ships; with them, the flags themselves.
            bool playtesting = _playtest != PlaytestFlags.None || _startShift != 0 || _startWallet != 0;
            if (playtesting) GD.Print($"[boot] playtest: {_playtest}{(_startShift != 0 ? $", shift {_startShift}" : "")}{(_startWallet != 0 ? $", wallet {_startWallet} g" : "")}");

            if (_join != null && !_smoke)
            {
                ParseAddress(_join, out string address, out int joinPort);
                StartRemoteSession(address, joinPort, fromMenu: false);
                return;
            }

            // The smoke takes any free port, so two of them can run side by side.
            int listen = _solo ? -1 : _port ?? ((_perkDropShot || _perkChoiceShot || _beltStreetShot || _buildMenuShot || _windupShot || _exitShot || _beltRampShot || _constructPadShot || _v08Shots || _vehicleSlopeShots || _v12Shots || _watchShot || _truckPayShot || _parcelShot || _ffaShot || _weaponsShot) && _waitPlayers <= 1 ? -1 : _smoke ? 0 : GameSession.DefaultPort);
            if (_forcedEvent != null && !_content.TryRunEvent(_forcedEvent, out _))
            {
                GD.PrintErr($"[boot] --event={_forcedEvent}: no such run event (content/events)");
                GetTree().Quit(2);
                return;
            }
            if (_forcedEvent != null) GD.Print($"[boot] playtest: the run event {_forcedEvent} in every shift it may come");
            if ((_perkDropShot || _perkChoiceShot) && _forcedPerks == null) _forcedPerks = new[] { "postal_sprint" };
            if (_forcedPerks != null)
            {
                foreach (string id in _forcedPerks)
                    if (!_content.TryPerk(id, out _))
                    {
                        GD.PrintErr($"[boot] --playtest-perks: no such perk '{id}' (content/perks)");
                        GetTree().Quit(2);
                        return;
                    }
                GD.Print($"[boot] playtest: enemy perk drops yield {string.Join(", ", _forcedPerks)} first");
            }
            if (_factory != null) GD.Print($"[boot] playtest: a factory of {_factory}");
            if (_raidersAlive > 0) GD.Print($"[boot] playtest: {_raidersAlive} raiders kept up through every Delivery");
            if ((_constructPadShot || _v08Shots) && _startShift == 0) _startShift = 5;
            StartHostedSession(listen, quickStart: (_quick && !_smoke) || _debugWorld || _perkDropShot || _beltStreetShot || _buildMenuShot || _windupShot || _exitShot || _windupTwo == "host" || _beltRampShot || _constructPadShot || _v08Shots || _vehicleSlopeShots || _v12Shots, fromMenu: false);
        }

        /// <summary>A person plays: no smoke, bot or screenshot driver holds the controls.</summary>
        private bool HumanInput => !_smoke && !_bot && (_boss == null || _bossPlay) && !_beltShots && _lookDev == null && !_menuShots && !_perkDropShot && !_perkChoiceShot && !_perkChoiceGuest && !_beltStreetShot && !_beltStreetGuest && !_buildMenuShot && !_pickupTest && !_pickupObserver && !_windupShot && !_exitShot && _windupTwo == null && !_beltRampShot && !_constructPadShot && !_v08Shots && !_vehicleSlopeShots && !_v12Shots && !_watchShot && !_watchGuest && !_truckPayShot && !_truckPayGuest && !_ffaShot && !_ffaGuest && !_weaponsShot && !_weaponsGuest;

        private void StartHostedSession(int listenPort, bool quickStart, bool fromMenu)
        {
            var session = CreateSession();
            session.StartHost(_content, _seed, _profile, _profileStore, quickStart: quickStart, listenPort: listenPort, mapId: _mapId,
                forcedEvent: _forcedEvent, forcedPerks: _forcedPerks, factory: _factory, raidersAlive: _raidersAlive,
                // On for people; the drivers walk over their drops and pick nothing, and --playtest-perks names its perks.
                perkChoice: HumanInput && _forcedPerks == null);
            AttachSession(session, fromMenu);
        }

        private void StartRemoteSession(string address, int port, bool fromMenu)
        {
            var session = CreateSession();
            if (_netLatency > 0 || _netJitter > 0 || _netLoss > 0)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                session.Conditioner = new Server.Transport.NetConditioner(_netLatency, _netJitter, _netLoss, () => clock.Elapsed.TotalMilliseconds, seed: System.Environment.ProcessId);
            }
            if (!session.StartRemote(_content, address, port, _profile, _profileStore))
            {
                session.QueueFree();
                if (fromMenu && _menuController != null)
                {
                    _menuPanel!.Visible = true;
                    _menuController.OnConnectionFailed($"Could not connect to {JoinAddress.Format(address, port)}");
                }
                else GetTree().Quit(3);
                return;
            }
            GD.Print($"[boot] joining {address}:{port}");
            AttachSession(session, fromMenu);
        }

        private GameSession CreateSession() => new GameSession
        {
            Name = "Session",
            Playtest = _playtest,
            StartShift = _startShift,
            StartWallet = _startWallet,
            ForceTips = _forceTips,
            Settings = _settings,
        };

        private void AttachSession(GameSession session, bool fromMenu)
        {
            _session = session;
            AddChild(session);
            BotDriver? botDriver = null;

            session.ConnectionEnded += reason =>
            {
                if (session.IntentionalLeave) return;
                GD.Print($"[boot] {reason}");
                if (botDriver != null) botDriver.Finish(reason);
                // After joining, the HUD carries the "Host lost" banner over the frozen world (and Esc -> Leave returns to the menu).
                else if (session.HasJoined) return;
                else if (fromMenu && _menuController != null)
                {
                    TeardownSession();
                    if (DisplayServer.GetName() != "headless") Godot.Input.MouseMode = Godot.Input.MouseModeEnum.Visible;
                    _menuPanel!.Visible = true;
                    _menuController.OnConnectionFailed(reason);
                }
                else if (DisplayServer.GetName() == "headless") GetTree().Quit(3);
                else ShowNotice(reason);
            };

            session.Joined += () =>
            {
                GD.Print($"[boot] joined as {session.Client.World!.LocalId} on {session.Client.World.Map.Name}");
                if (fromMenu) HideMainMenu();
                var screen = new GameScreen { Name = "Screen" };
                screen.Setup(session, humanInput: HumanInput);
                screen.LeaveRequested += OnSessionLeaveRequested;
                _screen = screen;
                AddChild(screen);

                if (fromMenu) return;

                if (_perfCapture != null && !_smoke)
                {
                    var capture = new PerfCapture { Name = "PerfCapture", Dir = _perfCapture, Seconds = _perfSeconds, Server = session.Server?.World };
                    capture.Setup(screen);
                    AddChild(capture);
                }
                if (_lookDev != null && !_smoke)
                {
                    var tour = new LookDev { Name = "LookDev", Dir = _lookDev, Extra = _lookDevViews, Server = session.Server?.World };
                    AddChild(tour);
                    tour.Setup(screen);
                    return;
                }
                if (_bot && !_smoke)
                {
                    botDriver = new BotDriver { Name = "Bot", QuitAfterSeconds = _quitAfter };
                    botDriver.Setup(session, _waitPlayers);
                    AddChild(botDriver);
                }
                if (_debugWorld && !_beltStreetShot && !_beltStreetGuest && !_watchShot && !_watchGuest && !_truckPayShot && !_truckPayGuest && !_ffaShot && !_ffaGuest && !_weaponsShot && !_weaponsGuest && !_perkChoiceShot && !_perkChoiceGuest && (_smoke || _shots != null || _beltShots))
                {
                    var tourer = new DebugWorldDriver { Name = "DebugWorldDriver", ShotDir = _shots, Smoke = _smoke, BeltShots = _beltShots };
                    tourer.Setup(session, screen);
                    AddChild(tourer);
                    return;
                }
                if (_pickupTest)
                {
                    var test = new PickupTestDriver { Name = "PickupTest", ShotDir = _shots };
                    test.Setup(session, screen);
                    AddChild(test);
                    return;
                }
                if (_pickupObserver)
                {
                    var observer = new PickupObserver { Name = "PickupObserver", QuitAfterSeconds = _quitAfter > 0 ? _quitAfter : 240 };
                    observer.Setup(session);
                    AddChild(observer);
                    return;
                }
                if (_perkDropShot)
                {
                    var shot = new PerkDropShotDriver { Name = "PerkDropShot", ShotDir = _shots };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_perkChoiceShot || _perkChoiceGuest)
                {
                    var shot = new PerkChoiceShotDriver { Name = "PerkChoiceShot", ShotDir = _shots, WaitPlayers = _waitPlayers, Guest = _perkChoiceGuest };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_windupTwo != null)
                {
                    var two = new WindupTwoDriver(_windupTwo == "host") { Name = "WindupTwo", ShotDir = _shots };
                    two.Setup(session, screen);
                    AddChild(two);
                    return;
                }
                if (_exitShot)
                {
                    var shot = new ExitShotDriver { Name = "ExitShot", ShotDir = _shots };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_boss != null)
                {
                    var boss = new BossDriver { Name = "Boss", Kind = _boss, Play = _bossPlay, Dir = _shots, From = _bossFrom, To = _bossTo, Every = _bossEvery };
                    foreach (string part in (_bossWide ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string[] at = part.Split('-');
                        boss.Wide.Add((int.Parse(at[0], CultureInfo.InvariantCulture), int.Parse(at[1], CultureInfo.InvariantCulture)));
                    }
                    boss.Setup(session, screen);
                    AddChild(boss);
                    return;
                }
                if (_windupShot)
                {
                    var shot = new WindupShotDriver { Name = "WindupShot", ShotDir = _shots };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_beltStreetShot || _beltStreetGuest)
                {
                    var shot = new BeltStreetShotDriver { Name = "BeltStreetShot", ShotDir = _shots, WaitPlayers = _waitPlayers, Guest = _beltStreetGuest };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_beltRampShot)
                {
                    var shot = new BeltRampShotDriver { Name = "BeltRampShot", ShotDir = _shots, WaitPlayers = _waitPlayers };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_constructPadShot)
                {
                    var shot = new ConstructPadShotDriver { Name = "ConstructPadShot", ShotDir = _shots };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_v08Shots)
                {
                    var shot = new SlopedLogisticsShotDriver { Name = "SlopedLogisticsShot", ShotDir = _shots };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_vehicleSlopeShots)
                {
                    var shot = new VehicleSlopeShotDriver { Name = "VehicleSlopeShot", ShotDir = _shots };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_v12Shots)
                {
                    var shot = new EnemySlopeShotDriver { Name = "EnemySlopeShot", ShotDir = _shots };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_buildMenuShot)
                {
                    var shot = new BuildMenuShotDriver { Name = "BuildMenuShot", ShotDir = _shots, WaitPlayers = _waitPlayers };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_truckPayShot || _truckPayGuest)
                {
                    var shot = new TruckPayShotDriver { Name = "TruckPayShot", ShotDir = _shots, WaitPlayers = _waitPlayers, Guest = _truckPayGuest };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_nolimitsShot || _nolimitsGuest)
                {
                    var shot = new NoLimitsShotDriver { Name = "NoLimitsShot", ShotDir = _shots, WaitPlayers = _waitPlayers, Guest = _nolimitsGuest };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_watchShot || _watchGuest)
                {
                    var shot = new WatchShotDriver { Name = "WatchShot", ShotDir = _shots, WaitPlayers = _waitPlayers, Guest = _watchGuest };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_parcelShot || _parcelGuest)
                {
                    var shot = new ParcelValueShotDriver { Name = "ParcelValueShot", ShotDir = _shots, WaitPlayers = _waitPlayers, Guest = _parcelGuest };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_ffaShot || _ffaGuest)
                {
                    var shot = new FfaShotDriver { Name = "FfaShot", ShotDir = _shots, WaitPlayers = _waitPlayers, Guest = _ffaGuest };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (_weaponsShot || _weaponsGuest)
                {
                    var shot = new WeaponsShotDriver { Name = "WeaponsShot", ShotDir = _shots, WaitPlayers = _waitPlayers, Guest = _weaponsGuest };
                    shot.Setup(session, screen);
                    AddChild(shot);
                    return;
                }
                if (!_smoke) return;
                if (_boatRoute)
                {
                    var route = new BoatRouteSmoke { Name = "BoatRouteSmoke" };
                    route.Setup(session, screen);
                    AddChild(route);
                    return;
                }
                var driver = new SmokeDriver { Name = "Smoke", ShotDir = _shots };
                driver.Setup(session, screen);
                AddChild(driver);
            };
        }

        private void OnSessionLeaveRequested()
        {
            TeardownSession(intentionalLeave: true);
            ShowMainMenu();
        }

        private void TeardownSession(bool intentionalLeave = false)
        {
            if (_screen != null)
            {
                _screen.LeaveRequested -= OnSessionLeaveRequested;
                if (_screen.GetParent() == this) RemoveChild(_screen);
                _screen.QueueFree();
                _screen = null;
            }
            if (_session != null)
            {
                _session.Shutdown(intentionalLeave);
                if (_session.GetParent() == this) RemoveChild(_session);
                _session.QueueFree();
                _session = null;
            }
        }

        /// <summary>"host", "host:port" or "[v6]:port"; without a port, the default one.</summary>
        private static void ParseAddress(string text, out string address, out int port)
        {
            if (JoinAddress.TryParse(text, GameSession.DefaultPort, out address, out port, out _)) return;
            address = text;
            port = GameSession.DefaultPort;
            int colon = text.LastIndexOf(':');
            // More than one colon and no brackets is a bare IPv6 address, not host:port.
            bool bare6 = colon >= 0 && text.IndexOf(':') != colon && !text.StartsWith('[');
            if (colon > 0 && !bare6 && int.TryParse(text.Substring(colon + 1), out int p) && p > 0 && p <= 65535)
            {
                address = text.Substring(0, colon);
                port = p;
            }
            address = address.TrimStart('[').TrimEnd(']');
        }

        /// <summary>A line in the middle of an otherwise empty window.</summary>
        private void ShowNotice(string text)
        {
            var layer = new CanvasLayer { Name = "Notice" };
            AddChild(layer);
            var label = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            label.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            label.AddThemeFontSizeOverride("font_size", 28);
            layer.AddChild(label);
        }
    }

    /// <summary>Shared screenshot capture and verdict exit helpers for the in-engine smoke/capture drivers.</summary>
    internal static class Harness
    {
        public static void SaveFrame(Node node, string path)
        {
            Action? save = null;
            save = () =>
            {
                RenderingServer.FramePostDraw -= save;
                node.GetViewport().GetTexture().GetImage().SavePng(path);
            };
            RenderingServer.FramePostDraw += save;
        }

        public static void Finish(Node node, System.Collections.Generic.IReadOnlyList<string> failures, string ok = "SMOKE OK", string fail = "SMOKE FAIL: ", double delaySeconds = 0.0)
        {
            if (failures.Count == 0) GD.Print(ok);
            else foreach (string failure in failures) GD.PrintErr(fail, failure);
            int code = failures.Count == 0 ? 0 : 1;
            if (delaySeconds > 0.0) node.GetTree().CreateTimer(delaySeconds).Timeout += () => node.GetTree().Quit(code);
            else node.GetTree().Quit(code);
        }
    }
}
