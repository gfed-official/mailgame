using System;
using System.Globalization;
using Godot;
using PerformativeMail.Client.Meta;
using PerformativeMail.Client.Presentation;

namespace PerformativeMail.Client.UI
{
    /// <summary>
    /// Shared Settings view embedded in both the Main Menu and Pause Menu (doc 09 §2.1, §2.12).
    /// Edits <see cref="SettingsTracker"/> live, persists to <c>user://settings.json</c>, and applies
    /// runtime audio and display settings.
    /// </summary>
    public partial class SettingsPanel : VBoxContainer
    {
        private SettingsTracker _tracker = null!;
        private HSlider _sensitivity = null!;
        private Label _sensitivityValue = null!;
        private CheckButton _invertY = null!;
        private HSlider _volume = null!;
        private Label _volumeValue = null!;
        private CheckButton _fullscreen = null!;
        private Label _fpsCapValue = null!;
        private Label _notice = null!;
        private bool _syncing;

        /// <summary>
        /// Applies audio volume, fullscreen mode and the FPS cap to Godot immediately (skipped safely in headless mode).
        /// The dedicated server never gets here: <c>Boot</c> hands "--server" to <c>DedicatedServerNode</c> first, which keeps its own 120.
        /// </summary>
        public static void ApplyRuntime(GameSettings settings, bool allowWindowMode = true)
        {
            ApplyFpsCap(settings.FpsCap, DisplayServer.GetName() == "headless");
            if (AudioServer.BusCount > 0)
            {
                bool muted = settings.MasterVolume <= 0.001f;
                AudioServer.SetBusMute(0, muted);
                AudioServer.SetBusVolumeDb(0, muted ? -80f : Mathf.LinearToDb(settings.MasterVolume));
            }
            if (allowWindowMode && DisplayServer.GetName() != "headless")
            {
                var want = settings.Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed;
                if (DisplayServer.WindowGetMode() != want) DisplayServer.WindowSetMode(want);
            }
        }

        /// <summary>
        /// Sets <c>Engine.MaxFps</c> to the chosen cap (0 = Unlimited). Headless runs are left alone, and bots
        /// (60) and --perf-capture (uncapped) set their own value after boot.
        /// VSync is not touched: Godot's frame limiter sleeps on top of VSync, so a cap below the refresh rate
        /// still holds with VSync on, and there is no VSync setting in the game.
        /// </summary>
        public static void ApplyFpsCap(int fpsCap, bool headless)
        {
            if (headless) return;
            if (Engine.MaxFps != fpsCap) Engine.MaxFps = fpsCap;
        }

        public void Setup(SettingsTracker tracker, Action onBack, bool allowWindowMode = true)
        {
            _tracker = tracker;
            Name = "SettingsPanel";
            AddThemeConstantOverride("separation", 12);

            var heading = Hud.MakeDisplayLabel("Heading", 22, HorizontalAlignment.Center);
            heading.Text = "SETTINGS";
            heading.Modulate = MenuStyle.Cream;
            AddChild(heading);

            var box = MenuStyle.MakeInsetBox("OptionsBox");
            AddChild(box);
            var rows = new VBoxContainer { Name = "Rows" };
            rows.AddThemeConstantOverride("separation", 12);
            box.AddChild(rows);

            // Mouse sensitivity
            _sensitivity = MenuStyle.MakeSlider("SensitivitySlider", GameSettings.MinSensitivity, GameSettings.MaxSensitivity, 0.05);
            _sensitivityValue = Hud.MakeLabel("SensitivityValue", 15, HorizontalAlignment.Right);
            _sensitivityValue.CustomMinimumSize = new Vector2(58f, 0f);
            _sensitivityValue.Modulate = Palette.Gold;
            rows.AddChild(MakeRow("Mouse sensitivity", _sensitivity, _sensitivityValue));

            // Invert Y
            _invertY = MakeToggle("InvertYToggle");
            rows.AddChild(MakeRow("Invert Y-axis", _invertY));

            // Master volume
            _volume = MenuStyle.MakeSlider("VolumeSlider", GameSettings.MinVolume, GameSettings.MaxVolume, 0.05);
            _volumeValue = Hud.MakeLabel("VolumeValue", 15, HorizontalAlignment.Right);
            _volumeValue.CustomMinimumSize = new Vector2(58f, 0f);
            _volumeValue.Modulate = Palette.Gold;
            rows.AddChild(MakeRow("Master volume", _volume, _volumeValue));

            // Fullscreen
            _fullscreen = MakeToggle("FullscreenToggle");
            rows.AddChild(MakeRow("Fullscreen", _fullscreen));

            // FPS cap: < value > cycling Unlimited, 30, 60, 120, 144, 240
            var fpsPrev = MenuStyle.MakeButton("FpsCapPrev", "<", MenuButtonTone.Secondary, 14, 30f);
            fpsPrev.CustomMinimumSize = new Vector2(36f, 30f);
            _fpsCapValue = Hud.MakeLabel("FpsCapValue", 15, HorizontalAlignment.Center);
            _fpsCapValue.CustomMinimumSize = new Vector2(90f, 0f);
            _fpsCapValue.Modulate = Palette.Gold;
            var fpsNext = MenuStyle.MakeButton("FpsCapNext", ">", MenuButtonTone.Secondary, 14, 30f);
            fpsNext.CustomMinimumSize = new Vector2(36f, 30f);
            var fpsPicker = new HBoxContainer { Name = "FpsCapPicker", SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.End };
            fpsPicker.AddThemeConstantOverride("separation", 8);
            fpsPicker.AddChild(fpsPrev);
            fpsPicker.AddChild(_fpsCapValue);
            fpsPicker.AddChild(fpsNext);
            rows.AddChild(MakeRow("FPS cap", fpsPicker));
            fpsPrev.Pressed += () => CycleFpsCap(-1);
            fpsNext.Pressed += () => CycleFpsCap(1);

            _notice = Hud.MakeLabel("SaveNotice", 13, HorizontalAlignment.Center);
            _notice.Modulate = Palette.Mismatch;
            _notice.Visible = false;
            AddChild(_notice);

            var footer = new HBoxContainer { Name = "Footer", Alignment = BoxContainer.AlignmentMode.Center };
            footer.AddThemeConstantOverride("separation", 12);
            AddChild(footer);

            var reset = MenuStyle.MakeButton("ResetButton", "Reset Defaults", MenuButtonTone.Secondary, 15, 38f);
            reset.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            reset.Pressed += () =>
            {
                _tracker.ResetDefaults();
                ApplyRuntime(_tracker.Settings, allowWindowMode);
            };
            footer.AddChild(reset);

            var back = MenuStyle.MakeButton("BackButton", "Back", MenuButtonTone.Secondary, 16, 38f);
            back.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            back.Pressed += onBack;
            footer.AddChild(back);

            _sensitivity.ValueChanged += v =>
            {
                if (_syncing) return;
                _tracker.Update(s => s.MouseSensitivity = (float)v);
            };
            _invertY.Toggled += on =>
            {
                if (_syncing) return;
                _tracker.Update(s => s.InvertY = on);
            };
            _volume.ValueChanged += v =>
            {
                if (_syncing) return;
                _tracker.Update(s => s.MasterVolume = (float)v);
                ApplyRuntime(_tracker.Settings, allowWindowMode);
            };
            _fullscreen.Toggled += on =>
            {
                if (_syncing) return;
                _tracker.Update(s => s.Fullscreen = on);
                ApplyRuntime(_tracker.Settings, allowWindowMode);
            };

            _tracker.Changed += OnSettingsChanged;
            RefreshFromTracker();
        }

        private void CycleFpsCap(int direction)
        {
            _tracker.Update(s => s.FpsCap = GameSettings.NextFpsCap(s.FpsCap, direction));
            ApplyFpsCap(_tracker.Settings.FpsCap, DisplayServer.GetName() == "headless");
        }

        private void OnSettingsChanged(GameSettings _) => RefreshFromTracker();

        public void RefreshFromTracker()
        {
            if (_tracker == null) return;
            _syncing = true;
            var s = _tracker.Settings;
            _sensitivity.Value = s.MouseSensitivity;
            _sensitivityValue.Text = string.Create(CultureInfo.InvariantCulture, $"{s.MouseSensitivity:0.00}x");
            _invertY.ButtonPressed = s.InvertY;
            _invertY.Text = s.InvertY ? "On" : "Off";
            _volume.Value = s.MasterVolume;
            _volumeValue.Text = string.Create(CultureInfo.InvariantCulture, $"{Mathf.RoundToInt(s.MasterVolume * 100f)}%");
            _fullscreen.ButtonPressed = s.Fullscreen;
            _fullscreen.Text = s.Fullscreen ? "On" : "Off";
            _fpsCapValue.Text = GameSettings.FpsCapLabel(s.FpsCap);
            _notice.Visible = _tracker.SaveProblem != null;
            if (_tracker.SaveProblem != null) _notice.Text = $"Could not save settings: {_tracker.SaveProblem}";
            _syncing = false;
        }

        private static HBoxContainer MakeRow(string caption, Control control, Control? readout = null)
        {
            var row = new HBoxContainer { Name = caption.Replace(" ", "") + "Row" };
            row.AddThemeConstantOverride("separation", 12);
            var label = Hud.MakeLabel("Label", 15, HorizontalAlignment.Left);
            label.Text = caption;
            label.CustomMinimumSize = new Vector2(150f, 0f);
            label.Modulate = MenuStyle.Cream;
            row.AddChild(label);
            row.AddChild(control);
            if (readout != null) row.AddChild(readout);
            return row;
        }

        private static CheckButton MakeToggle(string name)
        {
            var toggle = new CheckButton
            {
                Name = name,
                Text = "Off",
                FocusMode = FocusModeEnum.None,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Right,
                MouseDefaultCursorShape = CursorShape.PointingHand,
            };
            toggle.AddThemeFontSizeOverride("font_size", 15);
            toggle.AddThemeColorOverride("font_color", MenuStyle.Cream);
            toggle.AddThemeColorOverride("font_hover_color", Colors.White);
            toggle.AddThemeColorOverride("font_pressed_color", Palette.Gold);
            return toggle;
        }

        public override void _ExitTree()
        {
            if (_tracker != null) _tracker.Changed -= OnSettingsChanged;
        }
    }
}
