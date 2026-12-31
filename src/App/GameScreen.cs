using System;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.InputHandling;
using PerformativeMail.Client.Menu;
using PerformativeMail.Client.Meta;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.App
{
    /// <summary>
    /// Everything the player sees for a joined session: the world, the players, the camera, the HUD
    /// and the inventory panel. Reads the ClientWorld; writes nothing but input and requests.
    /// </summary>
    public partial class GameScreen : Node
    {
        public WorldView World { get; private set; } = null!;
        public NodesView Nodes { get; private set; } = null!;
        public ConstructsView Constructs { get; private set; } = null!;
        public PingsView Pings { get; private set; } = null!;
        public PingWheel PingWheel { get; private set; } = null!;
        public BeltItemsView BeltItems { get; private set; } = null!;
        public PipeCapsulesView PipeCapsules { get; private set; } = null!;
        public PlayersView Players { get; private set; } = null!;
        public VehiclesView Vehicles { get; private set; } = null!;
        public ConstructHealthView ConstructHealth { get; private set; } = null!;
        public AttackMarker AttackMarker { get; private set; } = null!;
        /// <summary>Doc 10 §4.1 Local Knowledge: the marker to the mailbox of the mail in hand.</summary>
        public AttackMarker MailCompass { get; private set; } = null!;
        public EnemiesView Enemies { get; private set; } = null!;
        public CombatEffects Effects { get; private set; } = null!;
        /// <summary>The raid brings the night (as in the concept video); look-dev sets the hour itself.</summary>
        public bool DriveAtmosphere = true;
        public FirstPersonCamera Camera { get; private set; } = null!;
        public Hud Hud { get; private set; } = null!;
        public InventoryPanel Inventory { get; private set; } = null!;
        /// <summary>The full-screen Build catalog (doc 09 §2.7), opened by B or Tab in Build mode.</summary>
        public BuildCatalogPanel BuildCatalog { get; private set; } = null!;
        /// <summary>The real-time Perk choice chooser panel (ML-50 part 1), opened by walking over a choice drop.</summary>
        public PerkChooserPanel PerkChooser { get; private set; } = null!;
        /// <summary>The map overlay (doc 09 §2.6), M.</summary>
        public MapPanel Map { get; private set; } = null!;
        /// <summary>The corner minimap unlocked by bp_watch (doc 09 §2.6).</summary>
        public MiniMapPanel MiniMap { get; private set; } = null!;
        public LabelDeclutterer Labels { get; private set; } = null!;
        /// <summary>The debug world's keys and free camera (design choice 119); null on any other map.</summary>
        public DebugWorldController? Debug { get; private set; }
        /// <summary>Whose the mouse is: the view's, or the pointer's while a panel is open (or it was let go).</summary>
        public MouseCapture Mouse { get; } = new MouseCapture();
        /// <summary>Pause menu logic (doc 09 §2.12) and its overlay.</summary>
        public PauseMenuController? PauseController { get; private set; }
        public PauseMenuPanel? PauseMenu { get; private set; }
        /// <summary>Raised when the player confirms Leave in the Pause Menu.</summary>
        public event Action? LeaveRequested;

        private GameSession _session = null!;
        private PlayerInputController? _input;
        private bool _inventoryOpen;

        private bool _humanInput;

        /// <param name="humanInput">False when something else (the smoke's bot) drives the client.</param>
        public void Setup(GameSession session, bool humanInput)
        {
            _session = session;
            _humanInput = humanInput;
            Build();
        }

        // The host picked another world in the Lobby: everything drawn of the old one goes.
        public override void _EnterTree()
        {
            _session.Client.WorldReplaced += Rebuild;
            _session.Client.EventReceived += OnClientEvent;
            _session.Client.WorldDrawn = () => _framesDrawn >= DrawnFrames;
            _session.ContentReloaded += OnContentReloaded;
            if (_session.Settings != null) _session.Settings.Changed += OnSettingsChanged;
        }

        private static void OnSettingsChanged(GameSettings settings) => WorldView.ApplySettings(settings);

        private void OnClientEvent(SimEvent ev)
        {
            if (ev is PhaseChangedEvent { Phase: RunPhase.Lobby })
            {
                _inventoryOpen = false;
                if (Map != null && Map.Visible) Map.Visible = false;
            }
        }

        // A hot reload (F6): what is drawn from the balance's numbers reads them again.
        private void OnContentReloaded() => Effects.ContentReloaded();

        /// <summary>
        /// The world was replaced (doc 06 §5): the views of the old map are let go and made anew
        /// for the new one, out of the tree as the first time (controls placed by an anchor preset
        /// inside the tree would keep the rect they had), then the screen goes back where it stood.
        /// </summary>
        private void Rebuild()
        {
            var parent = GetParent();
            int index = GetIndex();
            parent.RemoveChild(this);
            _input = null;
            PauseController?.Dispose();
            PauseController = null;
            PauseMenu = null;
            foreach (var child in GetChildren())
            {
                RemoveChild(child);
                child.QueueFree();
            }
            _inventoryOpen = false;
            Build();
            parent.AddChild(this);
            parent.MoveChild(this, index);
        }

        /// <summary>Frames the world has been drawn since the screen was last built: the Generating phase's Ready waits for a couple.</summary>
        private int _framesDrawn;
        private const int DrawnFrames = 2;

        private void Build()
        {
            _framesDrawn = 0;
            var session = _session;
            bool humanInput = _humanInput;
            var client = session.Client;

            if (session.Settings != null) WorldView.ApplySettings(session.Settings.Settings);
            World = new WorldView { Name = "World" };
            World.Build(client.World!.Map, client.World.Nodes);
            AddChild(World);
            Nodes = new NodesView { Name = "Nodes" };
            AddChild(Nodes);
            Nodes.Setup(client);
            Constructs = new ConstructsView { Name = "Constructs" };
            AddChild(Constructs);
            Constructs.Setup(client, session.Build);
            BeltItems = new BeltItemsView { Name = "BeltItems" };
            AddChild(BeltItems);
            BeltItems.Setup(client);
            PipeCapsules = new PipeCapsulesView { Name = "PipeCapsules" };
            AddChild(PipeCapsules);
            PipeCapsules.Setup(client);

            Players = new PlayersView { Name = "Players" };
            AddChild(Players);
            Players.Setup(client);
            // After the players in the tree: a ridden bike goes where its rider was just drawn.
            Vehicles = new VehiclesView { Name = "Vehicles" };
            AddChild(Vehicles);
            Vehicles.Setup(client, Players);

            Enemies = new EnemiesView { Name = "Enemies" };
            AddChild(Enemies);
            Enemies.Setup(client);
            Effects = new CombatEffects { Name = "Effects" };
            AddChild(Effects);
            Effects.Setup(client, Players);
            Pings = new PingsView { Name = "Pings" };
            AddChild(Pings);
            Pings.Setup(client);

            // After the players in the tree, so each frame it sits on where the local view just moved to.
            Camera = new FirstPersonCamera { Name = "Camera", Target = Players.LocalView };
            AddChild(Camera);
            Camera.Setup(client);

            var layer = new CanvasLayer { Name = "UI" };
            AddChild(layer);
            Hud = new Hud();
            // Under the HUD: the map is an overlay, the clock and the plates stay on top of it.
            Map = new MapPanel { Name = "Map" };
            layer.AddChild(Map);
            Map.Setup(client);
            MiniMap = new MiniMapPanel { Name = "MiniMap" };
            layer.AddChild(MiniMap);
            MiniMap.Setup(client, Map);
            layer.AddChild(Hud);
            // Doc 05 §5: health bars and damage numbers over what is hit, the marker on the HUD.
            AttackMarker = new AttackMarker();
            // Off the shift's plate and the banner (playtest f32ea2e).
            AttackMarker.KeepClear = Hud.KeepClear;
            layer.AddChild(AttackMarker);
            // Doc 10 §4.1 Local Knowledge: the same marker in teal, to the mailbox of the mail in hand.
            MailCompass = new AttackMarker(MailCompassView.Teal, "MailCompass");
            MailCompass.KeepClear = Hud.KeepClear;
            layer.AddChild(MailCompass);
            var compass = new MailCompassView { Name = "MailCompassView" };
            AddChild(compass);
            compass.Setup(client, Camera, MailCompass);
            ConstructHealth = new ConstructHealthView { Name = "ConstructHealth" };
            AddChild(ConstructHealth);
            ConstructHealth.Setup(client, Camera, AttackMarker);
            PingWheel = new PingWheel { Name = "PingWheel" };
            layer.AddChild(PingWheel);
            PingWheel.Setup(session.Ping);
            Hud.Profile = session.Profile;
            Hud.Tips = session.Tips;
            Hud.Looks = session.Looks;
            Hud.Setup(client, session.Interaction, session.Feed);
            // Bars over raiders and constructs keep off the HUD's plates (the e5be644 playtest's N10).
            Enemies.Camera = Camera;
            Enemies.KeepClear = Hud.KeepClear;
            ConstructHealth.KeepClear = Hud.KeepClear;
            Hud.Build = session.Build;
            Hud.Mouse = Mouse;
            Inventory = new InventoryPanel();
            layer.AddChild(Inventory);
            Inventory.Setup(client);
            Hud.Panel = Inventory;
            BuildCatalog = new BuildCatalogPanel();
            BuildCatalog.Setup(client, session.Build);
            BuildCatalog.PauseMenuOpen = () => PauseController?.IsOpen == true;
            BuildCatalog.Picked += _ => OnBuildCatalogClosed();
            BuildCatalog.Closed += OnBuildCatalogClosed;
            BuildCatalog.LeaveBuildRequested += OnBuildCatalogClosed;
            layer.AddChild(BuildCatalog);
            Hud.BuildCatalog = BuildCatalog;
            PerkChooser = new PerkChooserPanel();
            PerkChooser.Setup(client);
            PerkChooser.PauseMenuOpen = () => PauseController?.IsOpen == true;
            PerkChooser.Closed += OnPerkChooserClosed;
            layer.AddChild(PerkChooser);
            Hud.PerkChooser = PerkChooser;
            Hud.MapOpen = () => Map.Visible;
            Hud.MapArea = Map.PanelArea;
            Map.BottomClear = () => Hud.FeedTop;
            Map.TopClear = () => Hud.HintBottom;

            PauseController = new PauseMenuController(client, session.IsHost, session.GetInviteInfo);
            PauseController.LeftSession += OnLeaveConfirmed;
            PauseMenu = new PauseMenuPanel();
            var settings = session.Settings ?? new SettingsTracker(GameSettings.Defaults(), new MemorySettingsStore());
            PauseMenu.Setup(PauseController, settings, allowWindowMode: session.Settings != null);
            layer.AddChild(PauseMenu);
            Hud.PausePanel = PauseMenu;
            Hud.MiniMap = MiniMap;
            MiniMap.MapOpen = () => Map.Visible;
            MiniMap.InventoryOrShopOpen = () => Inventory.Visible || InventoryOpen(client.World);
            MiniMap.BuildCatalogOpen = () => BuildCatalog.Visible;
            MiniMap.PerkChooserOpen = () => PerkChooser.Visible || client.World?.PerkChoiceOpen == true;
            MiniMap.PauseMenuOpen = () => PauseMenu != null && PauseMenu.Visible;
            MiniMap.OverlayOpen = () => Hud.Overlay.Visible;

            // World labels thin out with distance, give way to nearer ones and stay off the HUD.
            Labels = new LabelDeclutterer { Name = "Labels", KeepClear = Hud.KeepClear };
            AddChild(Labels);

            Debug = null;
            if (client.World.Map.Debug is { } debug)
            {
                Debug = new DebugWorldController { Name = "DebugWorld" };
                Debug.Setup(session, this, debug);
                AddChild(Debug);
            }

            if (!humanInput) return;
            _input = new PlayerInputController { Name = "Input" };
            if (Debug != null) _input.Suspended = () => Debug.FreeLook;
            _input.Settings = session.Settings;
            _input.PauseMenuOpen = () => PauseController?.IsOpen == true;
            _input.PauseMenuBack += () => PauseController?.HandleEscape();
            _input.InventoryOrShopOpen = () => InventoryOpen(client.World);
            _input.BuildCatalogOpen = () => BuildCatalog.Visible;
            _input.PerkChooserOpen = () => PerkChooser.Visible || client.World?.PerkChoiceOpen == true;
            _input.PerkChooserClosed += OnPerkChooserClosed;
            _input.Setup(client, session.Interaction, Mouse, session.Build);
            _input.InventoryToggled += () => _inventoryOpen = !_inventoryOpen;
            _input.ScoreboardChanged += held => Hud.ScoreboardHeld = held;
            _input.BuildCatalogOpened += OpenBuildCatalog;
            _input.BuildCatalogToggled += ToggleBuildCatalog;
            _input.BuildCatalogClosed += CloseBuildCatalog;
            _input.MapToggled += Map.Toggle;
            _input.MapChipPressed += Map.Layers.Toggle;
            _input.ContentReloadAsked += () => session.HotReload(new GodotContentSource());
            _input.MapOpen = () => Map.Visible;
            _input.Ping = session.Ping;
            _input.Cancelled += Cancel;
            _input.SeedCopied += () => { if (client.World != null) session.Feed.Add(HudText.SeedCopied(client.World)); };
            _input.SeedPasted += line => session.Feed.Add(line);
            _input.HelpPressed += () => Help(client);
            _input.LookPressed += kind => session.Looks.Next(kind);
            AddChild(_input);
            session.InputSource = _input.Sample;
        }

        /// <summary>The help key (doc 09 §6): in the Lobby the "How to play" card up or down, in a run the tip shown put away.</summary>
        public void Help(ClientRuntime client)
        {
            if (client.World?.Global.Phase == RunPhase.Lobby) Hud.HowToPlayOpen = !Hud.HowToPlayOpen;
            else _session.Tips.Dismiss();
        }

        /// <summary>Opens the Build catalog screen while Build mode is active (same path as B / Tab in Build mode).</summary>
        public void OpenBuildCatalog()
        {
            if (_session == null || !_session.Build.Active) return;
            var client = _session.Client;
            if (Map.Visible) Map.Toggle();
            _inventoryOpen = false;
            client.CloseContainer();
            client.CloseShop();
            client.CloseFilters();
            BuildCatalog.Open();
            SyncMouseCapture();
        }

        /// <summary>Closes the Build catalog screen without leaving Build mode.</summary>
        public void CloseBuildCatalog()
        {
            BuildCatalog.Close();
            SyncMouseCapture();
        }

        /// <summary>Toggles the Build catalog screen while Build mode is active (Tab / pad Y).</summary>
        public void ToggleBuildCatalog()
        {
            if (BuildCatalog.Visible) CloseBuildCatalog();
            else OpenBuildCatalog();
        }

        private void OnBuildCatalogClosed()
        {
            _input?.SwallowAttack();
            SyncMouseCapture();
        }

        private void OnPerkChooserClosed()
        {
            _input?.SwallowAttack();
            SyncMouseCapture();
        }

        private void SyncMouseCapture()
        {
            var world = _session?.Client.World;
            if (world == null) return;
            Mouse.SetPanelOpen(SummaryDismissPolicy.ShouldPanelHoldMouse(
                world,
                inventoryOrShopOpen: InventoryOpen(world),
                pauseMenuOpen: PauseController?.IsOpen == true,
                buildCatalogOpen: BuildCatalog.Visible,
                perkChooserOpen: PerkChooser.Visible || world.PerkChoiceOpen));
        }

        /// <summary>Esc with something open: closes the open chooser, container, shop, filter, or route editor.</summary>
        public void Cancel()
        {
            var client = _session.Client;
            if (PerkChooser.Visible || client.World?.PerkChoiceOpen == true) client.CancelPerkChoice();
            if (BuildCatalog.Visible) BuildCatalog.Close();
            if (Map.Editing) Map.Toggle();
            _inventoryOpen = false;
            client.CloseContainer();
            client.CloseShop();
            client.CloseFilters();
        }

        public override void _Process(double delta)
        {
            var world = _session?.Client.World;
            if (world == null) return;
            _framesDrawn++;
            Camera.Target = Players.LocalView;
            if (DriveAtmosphere)
            {
                World.Atmosphere.TargetNight = NightFor(world.Raid);
                World.Atmosphere.TargetFog = world.LiveRule(Sim.Content.RunEventRule.SeaFog) != null ? 1f : 0f;
            }
            World.ShowDistricts(world.Global.Shift, world.DistrictsEarly);
            World.ShowSeeps(world.Constructs);
            if (BuildCatalog.Visible && !_session!.Build.Active) BuildCatalog.Close();
            bool chooserOpen = PerkChooser.Visible || world.PerkChoiceOpen;
            if (chooserOpen)
            {
                if (BuildCatalog.Visible) BuildCatalog.Close();
                _inventoryOpen = false;
            }
            bool open = InventoryOpen(world);
            if (open && BuildCatalog.Visible) BuildCatalog.Close();
            // The route editor (doc 09 §2.6): the map over the console takes the clicks, the console's cards wait.
            Inventory.Visible = open && !Map.Editing && !chooserOpen;
            if (Inventory.Visible) Inventory.KeepBetween(Hud.HintLineBottom + 6f, Hud.HotbarTop - 6f);
            PauseController?.SyncPause();
            Mouse.SetPanelOpen(SummaryDismissPolicy.ShouldPanelHoldMouse(
                world,
                inventoryOrShopOpen: open,
                pauseMenuOpen: PauseController?.IsOpen == true,
                buildCatalogOpen: BuildCatalog.Visible,
                perkChooserOpen: chooserOpen));
        }

        private void OnLeaveConfirmed() => LeaveRequested?.Invoke();

        /// <summary>The shop's cards stand on the inventory screen, like an open chest.</summary>
        /// <summary>Which of the bag, the map and the build catalog are up, a bit each: turning one over makes a sound.</summary>
        public int Pages => (Inventory.Visible ? 1 : 0) | (Map.Visible ? 2 : 0) | (BuildCatalog.Visible ? 4 : 0);

        private bool InventoryOpen(ClientWorld? world) => _inventoryOpen || (world != null && (world.OpenContainerId != 0 || world.ShopOpen || world.FilterTarget != null));

        /// <summary>Dusk falls with the warning, night with the raiders, and the day is back when they are gone.</summary>
        public static float NightFor(RaidState raid) => raid == RaidState.None ? 0f : raid == RaidState.Warning ? 0.55f : 1f;

        public override void _ExitTree()
        {
            if (PauseController != null)
            {
                PauseController.LeftSession -= OnLeaveConfirmed;
                PauseController.Dispose();
                PauseController = null;
            }
            if (_session != null) _session.Client.WorldReplaced -= Rebuild;
            if (_session != null) _session.Client.EventReceived -= OnClientEvent;
            if (_session != null) _session.Client.WorldDrawn = null;
            if (_session != null) _session.ContentReloaded -= OnContentReloaded;
            if (_session?.Settings != null) _session.Settings.Changed -= OnSettingsChanged;
            if (_input != null && _session != null) _session.InputSource = null;
        }
    }
}
