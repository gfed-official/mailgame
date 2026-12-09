using Godot;
using PerformativeMail.Client.Menu;
using PerformativeMail.Client.Meta;
using PerformativeMail.Client.Presentation;

namespace PerformativeMail.Client.UI
{
    /// <summary>
    /// Pause Menu overlay (doc 09 §2.12): Resume, Settings, Invite (join address + copy), and Leave
    /// (with a confirmation explaining the 120 s disconnect grace and inventory drop). Driven by the
    /// Godot-free <see cref="PauseMenuController"/>.
    /// </summary>
    public partial class PauseMenuPanel : Control
    {
        private PauseMenuController _controller = null!;
        private PanelContainer _card = null!;
        private Label _title = null!;
        private PanelContainer _statusBadge = null!;
        private Label _statusText = null!;

        private VBoxContainer _rootView = null!;
        private Button _restartButton = null!;
        private Label _restartHint = null!;
        private Button _leaveButton = null!;
        private SettingsPanel _settingsView = null!;

        private VBoxContainer _inviteView = null!;
        private Label _inviteAddress = null!;
        private Label _inviteHint = null!;
        private Label _inviteSeed = null!;
        private Button _copyButton = null!;
        private Label _copiedNote = null!;

        private VBoxContainer _leaveView = null!;
        private Label _leaveTitle = null!;
        private Label _leaveBody = null!;

        private VBoxContainer _restartView = null!;
        private Label _restartTitle = null!;
        private Label _restartBody = null!;

        /// <summary>The centered card panel, kept clear of world labels by <see cref="Hud.KeepClear"/>.</summary>
        public Control Card => _card;

        public void Setup(PauseMenuController controller, SettingsTracker settings, bool allowWindowMode = true)
        {
            _controller = controller;
            Name = "PauseMenu";
            Visible = false;
            ZIndex = 10;
            MouseFilter = MouseFilterEnum.Stop;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

            var scrim = new ColorRect { Name = "Scrim", Color = MenuStyle.Scrim, MouseFilter = MouseFilterEnum.Stop };
            scrim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(scrim);

            var center = new CenterContainer { Name = "Center", MouseFilter = MouseFilterEnum.Ignore };
            center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(center);

            _card = new PanelContainer
            {
                Name = "Card",
                CustomMinimumSize = new Vector2(470f, 0f),
                MouseFilter = MouseFilterEnum.Stop,
            };
            center.AddChild(_card);

            var col = new VBoxContainer { Name = "Column" };
            col.AddThemeConstantOverride("separation", 12);
            _card.AddChild(col);

            _title = Hud.MakeDisplayLabel("Title", 30, HorizontalAlignment.Center);
            _title.Modulate = MenuStyle.Cream;
            col.AddChild(_title);

            _statusBadge = MenuStyle.MakeBadge("StatusBadge", "Game paused (solo)", Palette.Match, out _statusText);
            col.AddChild(_statusBadge);
            col.AddChild(MenuStyle.MakeDivider());

            // Root view
            _rootView = new VBoxContainer { Name = "RootView" };
            _rootView.AddThemeConstantOverride("separation", 10);
            col.AddChild(_rootView);

            var resume = MenuStyle.MakeButton("ResumeButton", "Resume", MenuButtonTone.Primary, 19, 44f);
            resume.Pressed += _controller.Resume;
            _rootView.AddChild(resume);

            var settingsBtn = MenuStyle.MakeButton("SettingsButton", "Settings", MenuButtonTone.Secondary, 17, 40f);
            settingsBtn.Pressed += _controller.OpenSettings;
            _rootView.AddChild(settingsBtn);

            var inviteBtn = MenuStyle.MakeButton("InviteButton", "Invite", MenuButtonTone.Secondary, 17, 40f);
            inviteBtn.Pressed += () =>
            {
                _copiedNote.Visible = false;
                _controller.OpenInvite();
            };
            _rootView.AddChild(inviteBtn);

            _restartButton = MenuStyle.MakeButton("RestartButton", _controller.RestartButtonLabel, MenuButtonTone.Secondary, 17, 40f);
            _restartButton.Pressed += () => _controller.RequestRestart();
            _rootView.AddChild(_restartButton);

            _restartHint = Hud.MakeLabel("RestartHint", 13, HorizontalAlignment.Center);
            _restartHint.Modulate = MenuStyle.Muted;
            _restartHint.Visible = false;
            _rootView.AddChild(_restartHint);

            _leaveButton = MenuStyle.MakeButton("LeaveButton", "Leave Run", MenuButtonTone.Danger, 17, 40f);
            _leaveButton.Pressed += _controller.RequestLeave;
            _rootView.AddChild(_leaveButton);

            var escHint = Hud.MakeLabel("EscHint", 13, HorizontalAlignment.Center);
            escHint.Text = "Press [Esc] to resume";
            escHint.Modulate = MenuStyle.Muted;
            _rootView.AddChild(escHint);

            // Settings subview (shared with Main Menu)
            _settingsView = new SettingsPanel { Visible = false };
            _settingsView.Setup(settings, _controller.HandleEscape, allowWindowMode);
            col.AddChild(_settingsView);

            // Invite subview
            _inviteView = new VBoxContainer { Name = "InviteView", Visible = false };
            _inviteView.AddThemeConstantOverride("separation", 10);
            col.AddChild(_inviteView);

            var inviteTitle = Hud.MakeDisplayLabel("InviteTitle", 22, HorizontalAlignment.Center);
            inviteTitle.Text = "INVITE";
            inviteTitle.Modulate = Palette.Amber;
            _inviteView.AddChild(inviteTitle);

            var addrBox = MenuStyle.MakeInsetBox("AddressBox", Palette.Amber);
            _inviteView.AddChild(addrBox);
            var addrCol = new VBoxContainer { Name = "AddrCol" };
            addrCol.AddThemeConstantOverride("separation", 4);
            addrBox.AddChild(addrCol);

            var addrCaption = Hud.MakeLabel("AddressCaption", 12, HorizontalAlignment.Center);
            addrCaption.Text = "JOIN ADDRESS";
            addrCaption.Modulate = MenuStyle.Muted;
            addrCol.AddChild(addrCaption);

            _inviteAddress = Hud.MakeDisplayLabel("AddressText", 20, HorizontalAlignment.Center);
            _inviteAddress.Modulate = Palette.Gold;
            addrCol.AddChild(_inviteAddress);

            _inviteSeed = Hud.MakeLabel("SeedText", 13, HorizontalAlignment.Center);
            _inviteSeed.Modulate = MenuStyle.Muted;
            addrCol.AddChild(_inviteSeed);

            _inviteHint = Hud.MakeLabel("InviteHint", 14, HorizontalAlignment.Center);
            _inviteHint.Modulate = MenuStyle.Cream;
            _inviteHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _inviteHint.CustomMinimumSize = new Vector2(410f, 0f);
            _inviteView.AddChild(_inviteHint);

            _copiedNote = Hud.MakeLabel("CopiedNote", 13, HorizontalAlignment.Center);
            _copiedNote.Text = "Copied address to clipboard";
            _copiedNote.Modulate = Palette.Match;
            _copiedNote.Visible = false;
            _inviteView.AddChild(_copiedNote);

            var inviteButtons = new HBoxContainer { Name = "InviteButtons" };
            inviteButtons.AddThemeConstantOverride("separation", 10);
            _inviteView.AddChild(inviteButtons);

            _copyButton = MenuStyle.MakeButton("CopyAddressButton", "Copy Address", MenuButtonTone.Primary, 16, 38f);
            _copyButton.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _copyButton.Pressed += OnCopyAddress;
            inviteButtons.AddChild(_copyButton);

            var inviteBack = MenuStyle.MakeButton("InviteBackButton", "Back", MenuButtonTone.Secondary, 16, 38f);
            inviteBack.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            inviteBack.Pressed += _controller.HandleEscape;
            inviteButtons.AddChild(inviteBack);

            // Leave confirmation subview
            _leaveView = new VBoxContainer { Name = "LeaveConfirmView", Visible = false };
            _leaveView.AddThemeConstantOverride("separation", 12);
            col.AddChild(_leaveView);

            _leaveTitle = Hud.MakeDisplayLabel("LeaveTitle", 22, HorizontalAlignment.Center);
            _leaveTitle.Modulate = Palette.Mismatch;
            _leaveView.AddChild(_leaveTitle);

            var warnBox = MenuStyle.MakeInsetBox("WarningBox", new Color(Palette.Mismatch, 0.7f));
            _leaveView.AddChild(warnBox);

            _leaveBody = Hud.MakeLabel("LeaveBody", 15, HorizontalAlignment.Center);
            _leaveBody.Modulate = MenuStyle.Cream;
            _leaveBody.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _leaveBody.CustomMinimumSize = new Vector2(400f, 0f);
            warnBox.AddChild(_leaveBody);

            var leaveButtons = new HBoxContainer { Name = "LeaveButtons" };
            leaveButtons.AddThemeConstantOverride("separation", 10);
            _leaveView.AddChild(leaveButtons);

            var cancelLeave = MenuStyle.MakeButton("CancelLeaveButton", "Cancel", MenuButtonTone.Secondary, 16, 40f);
            cancelLeave.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            cancelLeave.Pressed += _controller.CancelLeave;
            leaveButtons.AddChild(cancelLeave);

            var confirmLeave = MenuStyle.MakeButton("ConfirmLeaveButton", "Confirm Leave", MenuButtonTone.Danger, 16, 40f);
            confirmLeave.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            confirmLeave.Pressed += () => _controller.ConfirmLeave();
            leaveButtons.AddChild(confirmLeave);

            // Restart confirmation subview
            _restartView = new VBoxContainer { Name = "RestartConfirmView", Visible = false };
            _restartView.AddThemeConstantOverride("separation", 12);
            col.AddChild(_restartView);

            _restartTitle = Hud.MakeDisplayLabel("RestartTitle", 22, HorizontalAlignment.Center);
            _restartTitle.Modulate = Palette.Amber;
            _restartView.AddChild(_restartTitle);

            var restartWarnBox = MenuStyle.MakeInsetBox("RestartWarningBox", new Color(Palette.Amber, 0.7f));
            _restartView.AddChild(restartWarnBox);

            _restartBody = Hud.MakeLabel("RestartBody", 15, HorizontalAlignment.Center);
            _restartBody.Modulate = MenuStyle.Cream;
            _restartBody.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _restartBody.CustomMinimumSize = new Vector2(400f, 0f);
            restartWarnBox.AddChild(_restartBody);

            var restartButtons = new HBoxContainer { Name = "RestartButtons" };
            restartButtons.AddThemeConstantOverride("separation", 10);
            _restartView.AddChild(restartButtons);

            var cancelRestart = MenuStyle.MakeButton("CancelRestartButton", "Cancel", MenuButtonTone.Secondary, 16, 40f);
            cancelRestart.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            cancelRestart.Pressed += _controller.CancelRestart;
            restartButtons.AddChild(cancelRestart);

            var confirmRestart = MenuStyle.MakeButton("ConfirmRestartButton", "Confirm Restart", MenuButtonTone.Danger, 16, 40f);
            confirmRestart.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            confirmRestart.Pressed += () => _controller.ConfirmRestart();
            restartButtons.AddChild(confirmRestart);

            _controller.StateChanged += Refresh;
            Refresh();
        }

        private void OnCopyAddress()
        {
            var invite = _controller.CurrentInvite;
            if (string.IsNullOrEmpty(invite.CopyValue)) return;
            DisplayServer.ClipboardSet(invite.CopyValue);
            _copiedNote.Visible = true;
        }

        public override void _Process(double delta)
        {
            if (_controller == null || !_controller.IsOpen) return;
            RefreshDynamicText();
        }

        public void Refresh()
        {
            if (_controller == null) return;
            Visible = _controller.IsOpen;
            if (!Visible) return;

            var view = _controller.View;
            _rootView.Visible = view == PauseMenuView.Root;
            _settingsView.Visible = view == PauseMenuView.Settings;
            _inviteView.Visible = view == PauseMenuView.Invite;
            _leaveView.Visible = view == PauseMenuView.ConfirmLeave;
            _restartView.Visible = view == PauseMenuView.ConfirmRestart;

            if (view == PauseMenuView.Settings) _settingsView.RefreshFromTracker();
            if (view == PauseMenuView.Invite)
            {
                var invite = _controller.CurrentInvite;
                _inviteAddress.Text = invite.Display;
                _inviteHint.Text = invite.Hint;
                _inviteHint.Visible = invite.Hint.Length > 0;
                _inviteSeed.Text = string.IsNullOrEmpty(invite.SeedCode) ? "" : $"Seed: {invite.SeedCode}";
                _inviteSeed.Visible = _inviteSeed.Text.Length > 0;
                _copyButton.Disabled = string.IsNullOrEmpty(invite.CopyValue);
            }
            RefreshDynamicText();
        }

        private void RefreshDynamicText()
        {
            _title.Text = _controller.HeaderTitle;
            string status = _controller.StatusLine;
            if (_statusText.Text != status)
            {
                _statusText.Text = status;
                var colour = _controller.WorldIsPaused ? Palette.Match : Palette.Amber;
                _statusText.Modulate = colour;
                if (_statusBadge.GetThemeStylebox("panel") is StyleBoxFlat box)
                {
                    box.BgColor = new Color(colour, 0.16f);
                    box.BorderColor = new Color(colour, 0.78f);
                }
            }
            bool showRestart = _controller.ShowRestartButton;
            bool canRestart = _controller.CanRestart;
            _restartButton.Visible = showRestart;
            _restartButton.Text = _controller.RestartButtonLabel;
            _restartButton.Disabled = !canRestart;
            _restartButton.MouseDefaultCursorShape = canRestart ? CursorShape.PointingHand : CursorShape.Arrow;
            string restartHint = _controller.RestartDisabledHint;
            _restartButton.TooltipText = restartHint;
            _restartHint.Text = restartHint;
            _restartHint.Visible = showRestart && restartHint.Length > 0;
            _leaveButton.Text = _controller.LeaveButtonLabel;
            if (_leaveView.Visible)
            {
                _leaveTitle.Text = _controller.LeaveConfirmTitle;
                _leaveBody.Text = _controller.LeaveConfirmBody;
            }
            if (_restartView.Visible)
            {
                _restartTitle.Text = _controller.RestartConfirmTitle;
                _restartBody.Text = _controller.RestartConfirmBody;
            }
        }

        public override void _ExitTree()
        {
            if (_controller != null) _controller.StateChanged -= Refresh;
        }
    }
}
