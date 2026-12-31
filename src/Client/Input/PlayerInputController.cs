using System;
using Godot;
using PerformativeMail.Client.Meta;
using PerformativeMail.Sim.Players;

namespace PerformativeMail.Client.InputHandling
{
    /// <summary>
    /// Turns Godot input into the client's per-tick input and interaction requests (doc 09 §4).
    /// First person: the mouse or right stick turns the view, and movement is relative to it.
    /// </summary>
    public partial class PlayerInputController : Node
    {
        private const float MouseSensitivity = 0.0035f;
        private const float StickLookSpeed = 2.6f;
        private const int HotbarSlots = 8;

        /// <summary>Raised when the inventory action is pressed and no external container is open.</summary>
        public event Action? InventoryToggled;
        /// <summary>Raised when the Free-for-All scoreboard hold state changes (Tab held in FFA match phases).</summary>
        public event Action<bool>? ScoreboardChanged;
        /// <summary>True while the Free-for-All scoreboard action is actively held in an FFA match phase.</summary>
        public bool ScoreboardHeld { get; private set; }
        /// <summary>Raised on pause/escape; the screen closes whatever is open.</summary>
        public event Action? Cancelled;
        /// <summary>Raised by the map key, and by Esc while the map is open.</summary>
        public event Action? MapToggled;
        /// <summary>F6 in a debug build: the content is to be read again (doc 07 §6).</summary>
        public event Action? ContentReloadAsked;
        /// <summary>The seed string was put on the clipboard (the shop's key in the Lobby and at Results).</summary>
        public event Action? SeedCopied;
        /// <summary>Ctrl+V in the Lobby: the feed's line of the pasted seed string.</summary>
        public event Action<string>? SeedPasted;
        /// <summary>The help key (H): the Lobby's "How to play" card, or the onboarding tip put away.</summary>
        public event Action? HelpPressed;
        /// <summary>The Lobby's look keys (U uniform, J cap, / carrier style; doc 10 §8).</summary>
        public event Action<PerformativeMail.Sim.Content.CosmeticKind>? LookPressed;
        /// <summary>A chip's key while the map is up (Z, X, V).</summary>
        public event Action<MapChip>? MapChipPressed;
        /// <summary>True while the map is up: Esc puts it down first.</summary>
        public Func<bool>? MapOpen;
        /// <summary>The ping key's controller (doc 09 §2.6): while its wheel is up the mouse points on it, not the view.</summary>
        public PingController? Ping;
        /// <summary>True while the debug world's free camera has the keys and the mouse: the carrier stands still.</summary>
        public Func<bool>? Suspended;
        /// <summary>True while the Pause Menu overlay is open: world inputs and hotkeys are suppressed.</summary>
        public Func<bool>? PauseMenuOpen;
        /// <summary>True while inventory, an external container, the shop, or construct filters are open.</summary>
        public Func<bool>? InventoryOrShopOpen;
        /// <summary>True while the Build catalog screen is open (doc 09 §2.7).</summary>
        public Func<bool>? BuildCatalogOpen;
        /// <summary>True while the Perk choice chooser panel is open (ML-50 part 1).</summary>
        public Func<bool>? PerkChooserOpen;
        /// <summary>Raised when Esc cancels the Perk choice chooser.</summary>
        public event Action? PerkChooserClosed;
        /// <summary>Raised when B enters Build mode so the screen opens the Build catalog.</summary>
        public event Action? BuildCatalogOpened;
        /// <summary>Raised when Tab / pad Y is pressed in Build mode to toggle the Build catalog.</summary>
        public event Action? BuildCatalogToggled;
        /// <summary>Raised when Esc or B closes the Build catalog.</summary>
        public event Action? BuildCatalogClosed;
        /// <summary>Raised on Esc when nothing else (panel/map/build/summary) handles it, or while the Pause Menu is open.</summary>
        public event Action? PauseMenuBack;
        /// <summary>Shared client settings for mouse sensitivity and Invert Y.</summary>
        public SettingsTracker? Settings;

        private ClientRuntime _client = null!;
        private InteractionController _interaction = null!;
        private BuildController? _build;
        private readonly HotbarAssist _assist = new HotbarAssist();
        private MouseCapture _mouse = null!;
        private bool _deliverAllQueued, _interactTapped, _attackSwallowed, _jumpSwallowed, _placeQueued, _wasPanelOpen;

        /// <param name="mouse">Whose the mouse is; the screen says when a panel is open, the keys and clicks here do the rest.</param>
        public void Setup(ClientRuntime client, InteractionController interaction, MouseCapture mouse, BuildController? build = null)
        {
            _client = client;
            _interaction = interaction;
            _build = build;
            _mouse = mouse;
        }

        /// <summary>Swallows the current attack/place press (e.g. the click that picked a Build catalog card).</summary>
        public void SwallowAttack()
        {
            _attackSwallowed = true;
            _jumpSwallowed = true;
            _placeQueued = false;
        }

        /// <summary>Turns the view: yaw wraps, pitch stops short of straight up and down.</summary>
        private void Look(float yawDelta, float pitchDelta)
        {
            ref var input = ref _client.Input;
            input.YawRadians = Mathf.Wrap(input.YawRadians + yawDelta, -Mathf.Pi, Mathf.Pi);
            input.PitchRadians = Mathf.Clamp(input.PitchRadians + pitchDelta, -ViewRay.MaxPitch, ViewRay.MaxPitch);
        }

        public override void _Ready() => ApplyMouseMode();

        /// <summary>Every frame, so that the mouse is the view's again with the frame a panel closes (issue (c) of the 25fbca5 playtest).</summary>
        public override void _Process(double delta) => ApplyMouseMode();

        public override void _Notification(int what)
        {
            // A grab does not outlive another window having had the pointer: back in front, the view takes it anew.
            if (what != NotificationApplicationFocusIn && what != NotificationWMWindowFocusIn) return;
            if (_mouse == null || !_mouse.Wanted || DisplayServer.GetName() == "headless") return;
            Godot.Input.MouseMode = Godot.Input.MouseModeEnum.Visible;
            Godot.Input.MouseMode = Godot.Input.MouseModeEnum.Captured;
        }

        public override void _ExitTree() => Godot.Input.MouseMode = Godot.Input.MouseModeEnum.Visible;

        public override void _UnhandledInput(InputEvent ev)
        {
            if (PauseMenuOpen?.Invoke() == true)
            {
                if (ev.IsActionPressed(InputActions.Pause))
                {
                    PauseMenuBack?.Invoke();
                    GetViewport()?.SetInputAsHandled();
                }
                return;
            }
            if (PerkChooserOpen?.Invoke() == true)
            {
                if (ev.IsActionPressed(InputActions.Pause))
                {
                    _client.CancelPerkChoice();
                    PerkChooserClosed?.Invoke();
                    GetViewport()?.SetInputAsHandled();
                }
                return;
            }

            switch (ev)
            {
                case InputEventMouseMotion motion when Captured && Ping?.WheelOpen == true:
                    Ping.Steer(motion.Relative.X, motion.Relative.Y);
                    return;
                case InputEventMouseMotion when Suspended?.Invoke() == true:
                    return;
                case InputEventMouseMotion motion when Captured:
                    float sens = MouseSensitivity * (Settings?.Settings.MouseSensitivity ?? 1f);
                    float ySign = Settings?.Settings.InvertY == true ? 1f : -1f;
                    Look(-motion.Relative.X * sens, ySign * motion.Relative.Y * sens);
                    return;

                case InputEventMouseButton button when button.Pressed:
                    if (button.ButtonIndex == MouseButton.Left && _mouse.Click())
                    {
                        // The click that takes the mouse back is not a swing of the hammer.
                        _attackSwallowed = true;
                        ApplyMouseMode();
                    }
                    else if (button.ButtonIndex == MouseButton.Left && !UiOpen && Building) _placeQueued = true;
                    // A click can start and end between two frames, where polling never sees it held (the
                    // e36633c playtest's Slingshot at ~10 FPS): the press is the next tick's attack all the same.
                    else if (button.ButtonIndex == MouseButton.Left && !UiOpen && Captured && Suspended?.Invoke() != true) _client.Input.Tapped |= InputButtons.Attack;
                    // In Build mode the wheel steps through the variants of a recipe (doc 09 §2.7: belt tiers).
                    else if (!UiOpen && Building && button.ButtonIndex == MouseButton.WheelUp) _build!.Cycle(-1);
                    else if (!UiOpen && Building && button.ButtonIndex == MouseButton.WheelDown) _build!.Cycle(1);
                    else if (!UiOpen && button.ButtonIndex == MouseButton.WheelUp) CycleSlot(-1);
                    else if (!UiOpen && button.ButtonIndex == MouseButton.WheelDown) CycleSlot(1);
                    return;

                case InputEventKey key when key.Pressed && !key.Echo:
                    // Enter / Space dismiss an active host-dismissable Payday or Results summary instead of chat / jump.
                    if (key.PhysicalKeycode == Key.Enter || key.PhysicalKeycode == Key.KpEnter || key.PhysicalKeycode == Key.Space
                        || key.Keycode == Key.Enter || key.Keycode == Key.KpEnter || key.Keycode == Key.Space)
                    {
                        if (SummaryDismissPolicy.TryHandleSummaryConfirmKey(
                                _client,
                                pauseMenuOpen: false,
                                inventoryOrShopOpen: HasInventoryOrShopOpen,
                                mapOpen: MapOpen?.Invoke() == true,
                                out _,
                                buildCatalogOpen: BuildCatalogOpen?.Invoke() == true,
                                perkChooserOpen: PerkChooserOpen?.Invoke() == true))
                        {
                            GetViewport()?.SetInputAsHandled();
                            return;
                        }
                    }
                    // 1–9, 0 for the tenth, and the minus and equals keys beside it for the eleventh and twelfth (cards of the shop).
                    int digit = key.PhysicalKeycode == Key.Key0 ? 9 : key.PhysicalKeycode == Key.Minus ? 10 : key.PhysicalKeycode == Key.Equal ? 11
                        : key.PhysicalKeycode >= Key.Key1 && key.PhysicalKeycode <= Key.Key9 ? (int)key.PhysicalKeycode - (int)Key.Key1 : -1;
                    // At the shop's counter the numbers are its cards.
                    if (_client.PressShopKey(digit)) return;
                    // At an open exit [1] and [2] are the vote.
                    if (_client.PressExitKey(digit)) return;
                    // House picker navigation while a sorter / pipe outlet filter panel is open.
                    if (_client.World?.FilterTarget != null)
                    {
                        if (_client.World.HousePicker.Active)
                        {
                            if (key.PhysicalKeycode == Key.Backspace) { _client.CloseHousePicker(); return; }
                            if (key.PhysicalKeycode == Key.Left || key.PhysicalKeycode == Key.Pageup) { _client.StepHousePickerPage(-1); return; }
                            if (key.PhysicalKeycode == Key.Right || key.PhysicalKeycode == Key.Pagedown) { _client.StepHousePickerPage(1); return; }
                        }
                        else if (_client.World.FilterTarget.Def.FiltersAddresses && key.PhysicalKeycode == Key.F)
                        {
                            int openSlots = _client.World.FilterSlotsOpen(_client.World.FilterTarget.Def);
                            int slot = key.CtrlPressed && openSlots > 2 ? 2 : key.ShiftPressed && openSlots > 1 ? 1 : 0;
                            if (_client.OpenHousePicker(0, slot)) return;
                        }
                    }
                    // With the filters of a sorter up, a key steps its output's filter on (or picks a street/house).
                    if (_client.PressFilterKey(digit)) return;
                    // In Build mode they are the recipes.
                    if (!UiOpen && _build != null && _build.PressKey(digit)) return;
                    if (digit >= 0 && digit < HotbarSlots)
                    {
                        _client.Input.HeldSlot = (byte)digit;
                        return;
                    }
                    break;
            }

            bool ffaMatch = HudText.IsFfaMatchPhase(_client.World);
            bool inventoryPressed = ffaMatch
                ? ev.IsActionPressed(InputActions.FfaInventory)
                    || (ev.IsActionPressed(InputActions.Inventory) && !(ev is InputEventKey))
                : ev.IsActionPressed(InputActions.Inventory);
            if (ffaMatch && ev is InputEventKey && ev.IsActionPressed(InputActions.Scoreboard))
            {
                // Tab holds the live FFA scoreboard (polled in Sample); consume so GUI focus navigation does not steal it.
                GetViewport()?.SetInputAsHandled();
                return;
            }
            if (inventoryPressed)
            {
                if (BuildCatalogOpen?.Invoke() == true) BuildCatalogToggled?.Invoke();
                else if (_client.World != null && _client.World.OpenContainerId != 0) _client.CloseContainer();
                else if (_client.World != null && _client.World.ShopOpen) _client.CloseShop();
                else if (_client.World?.FilterTarget != null) _client.CloseFilters();
                else if (InventoryOrShopOpen?.Invoke() == true) InventoryToggled?.Invoke();
                else if (Building) BuildCatalogToggled?.Invoke();
                else InventoryToggled?.Invoke();
            }
            else if (ev.IsActionPressed(InputActions.Pause))
            {
                if (_client.World?.HousePicker.Active == true)
                {
                    _client.CloseHousePicker();
                    GetViewport()?.SetInputAsHandled();
                    return;
                }
                var action = SummaryDismissPolicy.ResolveEscape(
                    _client.World,
                    pauseMenuOpen: false,
                    inventoryOrShopOpen: HasInventoryOrShopOpen,
                    mapOpen: MapOpen?.Invoke() == true,
                    buildActive: Building,
                    buildCatalogOpen: BuildCatalogOpen?.Invoke() == true,
                    perkChooserOpen: PerkChooserOpen?.Invoke() == true);
                switch (action)
                {
                    case EscapeAction.ClosePerkChooser:
                        _client.CancelPerkChoice();
                        PerkChooserClosed?.Invoke();
                        GetViewport()?.SetInputAsHandled();
                        break;
                    case EscapeAction.CloseBuildCatalog:
                        BuildCatalogClosed?.Invoke();
                        break;
                    case EscapeAction.CloseOverlay:
                        Cancelled?.Invoke();
                        break;
                    case EscapeAction.CloseMap:
                        MapToggled?.Invoke();
                        break;
                    case EscapeAction.LeaveBuild:
                        _build!.Leave();
                        break;
                    case EscapeAction.DismissSummary:
                        _client.DismissSummary();
                        GetViewport()?.SetInputAsHandled();
                        break;
                    case EscapeAction.OpenPauseMenu:
                        if (PauseMenuBack != null) PauseMenuBack.Invoke();
                        else
                        {
                            _mouse.Toggle();
                            ApplyMouseMode();
                        }
                        break;
                }
            }
            else if (ev.IsActionPressed(InputActions.DeliverAll)) _deliverAllQueued = true;
            // A tap can start and end between two frames, where polling never sees it held.
            else if (ev.IsActionPressed(InputActions.Interact)) _interactTapped = true;
            else if (ev.IsActionPressed(InputActions.Jump) && !UiOpen && !_jumpSwallowed) _client.Input.Tapped |= InputButtons.Jump;
            else if (ev.IsActionPressed(InputActions.Go) && !Paused) _client.PressGo();
            else if (ev.IsActionPressed(InputActions.Build) && !Paused && _build != null && (!UiOpen || BuildCatalogOpen?.Invoke() == true))
            {
                if (BuildCatalogOpen?.Invoke() == true)
                {
                    BuildCatalogClosed?.Invoke();
                    _build.Leave();
                }
                else if (_build.Toggle())
                {
                    BuildCatalogOpened?.Invoke();
                }
            }
            else if (ev.IsActionPressed(InputActions.Rotate) && Building) _build!.Rotate();
            // At Results the host's R plays the run again on the same seed, N on a new one (doc 09 §2.11).
            else if (ev.IsActionPressed(InputActions.Rotate) && _client.World?.Global.Phase == PerformativeMail.Sim.Run.RunPhase.Results) _client.PlayAgain(false);
            else if (ev.IsActionPressed(InputActions.Seed) && _client.World?.Global.Phase == PerformativeMail.Sim.Run.RunPhase.Results) _client.PlayAgain(true);
            // A pad's trigger builds as the left button does (that one is taken with the mouse above).
            else if (Building && ev is InputEventJoypadMotion && ev.IsActionPressed(InputActions.Attack)) _placeQueued = true;
            else if (ev.IsActionPressed(InputActions.Use) && Building) _build!.Pipette();
            else if (ev.IsActionPressed(InputActions.Use) && !UiOpen) _client.UseHeld();
            else if (ev.IsActionPressed(InputActions.Shop) && !Paused)
            {
                if (_client.SeedToCopy() is { } seed)
                {
                    DisplayServer.ClipboardSet(seed);
                    SeedCopied?.Invoke();
                }
                else _client.ToggleShop();
            }
            else if (ev.IsActionPressed(InputActions.Map)) MapToggled?.Invoke();
            // While the map is up Z, X and V are its chips (V is the world's key only in the Lobby, with the map down).
            else if (MapOpen?.Invoke() == true && ev.IsActionPressed(InputActions.MapMail)) MapChipPressed?.Invoke(MapChip.Mail);
            else if (MapOpen?.Invoke() == true && ev.IsActionPressed(InputActions.MapRoutes)) MapChipPressed?.Invoke(MapChip.Routes);
            else if (MapOpen?.Invoke() == true && ev.IsActionPressed(InputActions.MapResources)) MapChipPressed?.Invoke(MapChip.Resources);
            else if (ev.IsActionPressed(InputActions.Kit) && !UiOpen) _client.CycleKit();
            else if (ev is InputEventKey { Pressed: true, Echo: false, CtrlPressed: true, PhysicalKeycode: Key.V } && !UiOpen
                && _client.World?.Global.Phase == PerformativeMail.Sim.Run.RunPhase.Lobby)
                SeedPasted?.Invoke(_client.PasteSeed(DisplayServer.ClipboardGet()));
            else if (ev.IsActionPressed(InputActions.World) && !UiOpen) _client.CycleWorld();
            else if (ev.IsActionPressed(InputActions.Seed) && !UiOpen) _client.NewSeed();
            else if (ev.IsActionPressed(InputActions.Stamps) && !UiOpen) _client.NextStamp();
            else if (ev.IsActionPressed(InputActions.StampToggle) && !UiOpen) _client.ToggleStamp();
            else if (ev.IsActionPressed(InputActions.Practice) && !UiOpen) _client.TogglePractice();
            else if (ev.IsActionPressed(InputActions.Daily) && !UiOpen) _client.ToggleDaily();
            else if (ev.IsActionPressed(InputActions.Ffa) && !UiOpen) _client.ToggleFfa();
            else if (ev.IsActionPressed(InputActions.PerkChoice) && !UiOpen) _client.TogglePerkChoice();
            else if (ev.IsActionPressed(InputActions.Help)) HelpPressed?.Invoke();
            else if (ev.IsActionPressed(InputActions.UniformLook) && !UiOpen) LookPressed?.Invoke(PerformativeMail.Sim.Content.CosmeticKind.Uniform);
            else if (ev.IsActionPressed(InputActions.CapLook) && !UiOpen) LookPressed?.Invoke(PerformativeMail.Sim.Content.CosmeticKind.Cap);
            else if (ev.IsActionPressed(InputActions.StyleLook) && !UiOpen) LookPressed?.Invoke(PerformativeMail.Sim.Content.CosmeticKind.Style);
            else if (ev.IsActionPressed(InputActions.ReloadContent) && OS.IsDebugBuild()) ContentReloadAsked?.Invoke();
        }

        /// <summary>Fills the client's input for the ticks of this frame; hooked to <c>GameSession.InputSource</c>.</summary>
        public void Sample(double delta)
        {
            bool pauseMenuOpen = PauseMenuOpen?.Invoke() == true;
            bool anyPanelOpen = pauseMenuOpen || UiOpen;
            if (_wasPanelOpen && !anyPanelOpen)
            {
                _attackSwallowed = true;
                _jumpSwallowed = true;
                _placeQueued = false;
            }
            _wasPanelOpen = anyPanelOpen;
            bool suspended = Suspended?.Invoke() == true;
            bool scoreboardHeld = HudText.IsFfaMatchPhase(_client.World)
                && !anyPanelOpen && !suspended
                && MapOpen?.Invoke() != true
                && Godot.Input.IsActionPressed(InputActions.Scoreboard);
            if (scoreboardHeld != ScoreboardHeld)
            {
                ScoreboardHeld = scoreboardHeld;
                ScoreboardChanged?.Invoke(scoreboardHeld);
            }
            Ping?.Update(delta, !UiOpen && !Paused && Godot.Input.IsActionPressed(InputActions.Ping));
            var move = UiOpen || suspended
                ? Vector2.Zero
                : Godot.Input.GetVector(InputActions.MoveLeft, InputActions.MoveRight, InputActions.MoveForward, InputActions.MoveBack);

            if (!UiOpen)
            {
                float lookX = Godot.Input.GetJoyAxis(0, JoyAxis.RightX), lookY = Godot.Input.GetJoyAxis(0, JoyAxis.RightY);
                if (Mathf.Abs(lookX) > 0.2f || Mathf.Abs(lookY) > 0.2f)
                    Look(-lookX * StickLookSpeed * (float)delta, -lookY * StickLookSpeed * (float)delta);
            }

            // Yaw 0 looks along −Z: forward = (−sin, −cos), right = (cos, −sin). The body turns with the view.
            float yaw = _client.Input.YawRadians;
            float sin = Mathf.Sin(yaw), cos = Mathf.Cos(yaw);
            float forward = -move.Y;
            _client.Input.MoveX = move.X * cos - forward * sin;
            _client.Input.MoveZ = -move.X * sin - forward * cos;

            var buttons = InputButtons.None;
            bool interact = !UiOpen && Godot.Input.IsActionPressed(InputActions.Interact);
            bool jump = Godot.Input.IsActionPressed(InputActions.Jump);
            if (!jump) _jumpSwallowed = false;
            if (!UiOpen && Godot.Input.IsActionPressed(InputActions.Sprint)) buttons |= InputButtons.Sprint;
            if (!UiOpen && jump && !_jumpSwallowed) buttons |= InputButtons.Jump;
            if (interact) buttons |= InputButtons.Interact;
            // The weapons are in the hands only while the view is the player's: not under a panel, not with the mouse let go.
            bool attack = Godot.Input.IsActionPressed(InputActions.Attack);
            if (!attack) _attackSwallowed = false;
            // In Build mode the buttons build and take down instead.
            bool armed = !UiOpen && !Building && (Captured || DisplayServer.GetName() == "headless");
            if (armed && attack && !_attackSwallowed) buttons |= InputButtons.Attack;
            if (armed && Godot.Input.IsActionPressed(InputActions.AltAttack)) buttons |= InputButtons.AltAttack;
            _client.Input.Buttons = suspended ? InputButtons.None : buttons;
            if (suspended || UiOpen) _client.Input.Tapped = InputButtons.None;

            // The Intake closes with the same key that opened it, so interact stays live under the panel (not under Pause Menu).
            bool interactKey = !suspended && !pauseMenuOpen && Godot.Input.IsActionPressed(InputActions.Interact);
            _assist.Update(_client);
            _interaction.Update(delta, interactKey, _deliverAllQueued && !UiOpen, _interactTapped);
            _deliverAllQueued = false;
            _interactTapped = false;
            bool live = !UiOpen && !suspended && (Captured || DisplayServer.GetName() == "headless");
            bool placeLive = live && !_attackSwallowed;
            _build?.Update(delta, _placeQueued && placeLive, live && Godot.Input.IsActionPressed(InputActions.AltAttack), placeLive && Godot.Input.IsActionPressed(InputActions.Attack));
            _placeQueued = false;
        }

        private bool HasInventoryOrShopOpen =>
            InventoryOrShopOpen?.Invoke() == true
            || (_client.World is { } w && (w.OpenContainerId != 0 || w.ShopOpen || w.FilterTarget != null));

        private bool Building => _build != null && _build.Active;

        private bool Paused => _client.World != null && _client.World.Paused;

        /// <summary>While a panel is open the character stands still and the mouse is free.</summary>
        private bool UiOpen => _mouse.PanelOpen;

        private bool Captured => Godot.Input.MouseMode == Godot.Input.MouseModeEnum.Captured;

        private void CycleSlot(int step)
        {
            int slot = (_client.Input.HeldSlot + step) % HotbarSlots;
            _client.Input.HeldSlot = (byte)(slot < 0 ? slot + HotbarSlots : slot);
        }

        private void ApplyMouseMode()
        {
            // No pointer to grab without a window.
            if (DisplayServer.GetName() == "headless") return;
            var mode = _mouse.Wanted ? Godot.Input.MouseModeEnum.Captured : Godot.Input.MouseModeEnum.Visible;
            if (Godot.Input.MouseMode != mode) Godot.Input.MouseMode = mode;
        }
    }
}
