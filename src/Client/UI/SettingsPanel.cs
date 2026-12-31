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
    /// runtime audio, display, and graphics settings.
    /// </summary>
    public partial class SettingsPanel : VBoxContainer
    {
        private SettingsTracker _tracker = null!;
        private bool _allowWindowMode = true;

        // General controls
        private HSlider _sensitivity = null!;
        private Label _sensitivityValue = null!;
        private CheckButton _invertY = null!;
        private HSlider _volume = null!;
        private Label _volumeValue = null!;
        private HSlider _music = null!, _effects = null!;
        private Label _musicValue = null!, _effectsValue = null!;
        private CheckButton _fullscreen = null!;
        private Label _fpsCapValue = null!;
        private Label _lowOverrideNote = null!;

        // Graphics controls
        private Label _rendererTag = null!;
        private Label _presetValue = null!;
        private Label _tonemapValue = null!;
        private CheckButton _sunShadows = null!;
        private CheckButton _skyAmbient = null!;
        private CheckButton _waterReflections = null!;
        private CheckButton _townPbrTextures = null!;
        private CheckButton _ssao = null!;
        private CheckButton _glow = null!;
        private CheckButton _ssr = null!;
        private CheckButton _ssil = null!;
        private CheckButton _volumetricFog = null!;
        private Label _ssrLabel = null!;
        private Label _ssilLabel = null!;
        private Label _volumetricFogLabel = null!;

        private Label _notice = null!;
        private bool _syncing;

        /// <summary>
        /// Applies audio volume, fullscreen mode, FPS cap, and live graphics settings to Godot immediately
        /// (skipped safely where appropriate in headless mode).
        /// The dedicated server never gets here: <c>Boot</c> hands "--server" to <c>DedicatedServerNode</c> first, which keeps its own 120.
        /// </summary>
        public static void ApplyRuntime(GameSettings settings, bool allowWindowMode = true)
        {
            bool headless = DisplayServer.GetName() == "headless";
            ApplyFpsCap(settings.FpsCap, headless);
            ApplyVolume("Master", settings.MasterVolume);
            ApplyVolume(GameAudio.MusicBus, settings.MusicVolume);
            ApplyVolume(GameAudio.EffectsBus, settings.EffectsVolume);
            if (allowWindowMode && !headless)
            {
                var want = settings.Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed;
                if (DisplayServer.WindowGetMode() != want) DisplayServer.WindowSetMode(want);
            }
            WorldView.ApplySettings(settings);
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
            _allowWindowMode = allowWindowMode;
            Name = "SettingsPanel";
            AddThemeConstantOverride("separation", 10);

            var heading = Hud.MakeDisplayLabel("Heading", 22, HorizontalAlignment.Center);
            heading.Text = "SETTINGS";
            heading.Modulate = MenuStyle.Cream;
            AddChild(heading);

            var columns = new HBoxContainer { Name = "Columns" };
            columns.AddThemeConstantOverride("separation", 12);
            AddChild(columns);

            BuildGeneralColumn(columns);
            BuildGraphicsColumn(columns);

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
                ApplyRuntime(_tracker.Settings, _allowWindowMode);
            };
            footer.AddChild(reset);

            var back = MenuStyle.MakeButton("BackButton", "Back", MenuButtonTone.Secondary, 16, 38f);
            back.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            back.Pressed += onBack;
            footer.AddChild(back);

            _tracker.Changed += OnSettingsChanged;
            RefreshFromTracker();
        }

        private void BuildGeneralColumn(HBoxContainer columns)
        {
            var box = MenuStyle.MakeInsetBox("OptionsBox");
            box.CustomMinimumSize = new Vector2(380f, 0f);
            box.SizeFlagsVertical = SizeFlags.ExpandFill;
            columns.AddChild(box);

            var rows = new VBoxContainer { Name = "Rows" };
            rows.AddThemeConstantOverride("separation", 10);
            box.AddChild(rows);

            var section = Hud.MakeLabel("GeneralHeading", 12, HorizontalAlignment.Left);
            section.Text = "GENERAL";
            section.Modulate = Palette.Gold;
            rows.AddChild(section);

            // Mouse sensitivity
            _sensitivity = MenuStyle.MakeSlider("SensitivitySlider", GameSettings.MinSensitivity, GameSettings.MaxSensitivity, 0.05);
            _sensitivity.CustomMinimumSize = new Vector2(140f, 24f);
            _sensitivityValue = Hud.MakeLabel("SensitivityValue", 14, HorizontalAlignment.Right);
            _sensitivityValue.CustomMinimumSize = new Vector2(52f, 0f);
            _sensitivityValue.Modulate = Palette.Gold;
            rows.AddChild(MakeRow("Mouse sensitivity", _sensitivity, _sensitivityValue, labelWidth: 132f));

            // Invert Y
            _invertY = MakeToggle("InvertYToggle");
            rows.AddChild(MakeRow("Invert Y-axis", _invertY, labelWidth: 132f));

            // Volumes: the whole game, then its two halves
            (_volume, _volumeValue) = AddVolume(rows, "Volume", "Master volume");
            (_music, _musicValue) = AddVolume(rows, "MusicVolume", "Music");
            (_effects, _effectsValue) = AddVolume(rows, "EffectsVolume", "Sound effects");

            // Fullscreen
            _fullscreen = MakeToggle("FullscreenToggle");
            rows.AddChild(MakeRow("Fullscreen", _fullscreen, labelWidth: 132f));

            // FPS cap: < value > cycling Unlimited, 30, 60, 120, 144, 240
            var fpsPicker = MakePicker("FpsCap", 86f, out _fpsCapValue, () => CycleFpsCap(-1), () => CycleFpsCap(1));
            rows.AddChild(MakeRow("FPS cap", fpsPicker, labelWidth: 132f));

            _lowOverrideNote = Hud.MakeLabel("LowOverrideNote", 13, HorizontalAlignment.Left);
            _lowOverrideNote.Text = "--low active: graphics forced to Low";
            _lowOverrideNote.Modulate = Palette.Amber;
            _lowOverrideNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _lowOverrideNote.CustomMinimumSize = new Vector2(340f, 0f);
            _lowOverrideNote.Visible = false;
            rows.AddChild(_lowOverrideNote);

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
            OnVolume(_volume, (s, v) => s.MasterVolume = v);
            OnVolume(_music, (s, v) => s.MusicVolume = v);
            OnVolume(_effects, (s, v) => s.EffectsVolume = v);
            _fullscreen.Toggled += on =>
            {
                if (_syncing) return;
                _tracker.Update(s => s.Fullscreen = on);
                ApplyRuntime(_tracker.Settings, _allowWindowMode);
            };
        }

        private static void ApplyVolume(string busName, float volume)
        {
            int bus = AudioServer.GetBusIndex(busName);
            if (bus < 0) return;
            bool muted = volume <= 0.001f;
            AudioServer.SetBusMute(bus, muted);
            AudioServer.SetBusVolumeDb(bus, muted ? -80f : Mathf.LinearToDb(volume));
        }

        private static (HSlider, Label) AddVolume(VBoxContainer rows, string name, string label)
        {
            var slider = MenuStyle.MakeSlider(name + "Slider", GameSettings.MinVolume, GameSettings.MaxVolume, 0.05);
            slider.CustomMinimumSize = new Vector2(140f, 24f);
            var value = Hud.MakeLabel(name + "Value", 14, HorizontalAlignment.Right);
            value.CustomMinimumSize = new Vector2(52f, 0f);
            value.Modulate = Palette.Gold;
            rows.AddChild(MakeRow(label, slider, value, labelWidth: 132f));
            return (slider, value);
        }

        private void OnVolume(HSlider slider, Action<GameSettings, float> set) => slider.ValueChanged += v =>
        {
            if (_syncing) return;
            _tracker.Update(s => set(s, (float)v));
            ApplyRuntime(_tracker.Settings, _allowWindowMode);
        };

        private static void ShowVolume(HSlider slider, Label value, float volume)
        {
            slider.Value = volume;
            value.Text = string.Create(CultureInfo.InvariantCulture, $"{Mathf.RoundToInt(volume * 100f)}%");
        }

        private void BuildGraphicsColumn(HBoxContainer columns)
        {
            var box = MenuStyle.MakeInsetBox("GraphicsBox");
            box.CustomMinimumSize = new Vector2(456f, 0f);
            columns.AddChild(box);

            var col = new VBoxContainer { Name = "GraphicsCol" };
            col.AddThemeConstantOverride("separation", 6);
            box.AddChild(col);

            var head = new HBoxContainer { Name = "GraphicsHeader" };
            head.AddThemeConstantOverride("separation", 8);
            col.AddChild(head);

            var section = Hud.MakeLabel("GraphicsHeading", 12, HorizontalAlignment.Left);
            section.Text = "GRAPHICS";
            section.Modulate = Palette.Gold;
            section.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            head.AddChild(section);

            _rendererTag = Hud.MakeLabel("RendererTag", 12, HorizontalAlignment.Right);
            _rendererTag.Modulate = MenuStyle.Muted;
            head.AddChild(_rendererTag);

            var scroll = new ScrollContainer
            {
                Name = "GraphicsScroll",
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
                CustomMinimumSize = new Vector2(428f, 344f),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill,
            };
            col.AddChild(scroll);

            var pad = new MarginContainer
            {
                Name = "GraphicsPad",
                MouseFilter = MouseFilterEnum.Pass,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            pad.AddThemeConstantOverride("margin_right", 6);
            scroll.AddChild(pad);

            var rows = new VBoxContainer
            {
                Name = "GraphicsRows",
                MouseFilter = MouseFilterEnum.Pass,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            rows.AddThemeConstantOverride("separation", 3);
            pad.AddChild(rows);

            // Quality preset: < Low / Medium / High / Ultra > (shows Custom when toggles diverge)
            var presetPicker = MakePicker("GraphicsPreset", 86f, out _presetValue, () => CyclePreset(-1), () => CyclePreset(1));
            rows.AddChild(MakeGraphicsRow("Quality preset", presetPicker, out _));

            // Tonemap: < AgX / Filmic >
            var tonemapPicker = MakePicker("Tonemap", 86f, out _tonemapValue, () => CycleTonemap(-1), () => CycleTonemap(1));
            rows.AddChild(MakeGraphicsRow("Tonemap", tonemapPicker, out _));

            rows.AddChild(MenuStyle.MakeDivider("GraphicsDivider"));

            _sunShadows = MakeToggle("SunShadowsToggle", 14);
            rows.AddChild(MakeGraphicsRow("Sun shadows", _sunShadows, out _));
            WireGraphicsToggle(_sunShadows, (g, on) => g.SunShadows = on);

            _skyAmbient = MakeToggle("SkyAmbientToggle", 14);
            rows.AddChild(MakeGraphicsRow("Sky ambient", _skyAmbient, out _));
            WireGraphicsToggle(_skyAmbient, (g, on) => g.SkyAmbient = on);

            _waterReflections = MakeToggle("WaterReflectionsToggle", 14);
            rows.AddChild(MakeGraphicsRow("Water reflections", _waterReflections, out _));
            WireGraphicsToggle(_waterReflections, (g, on) => g.WaterReflections = on);

            _townPbrTextures = MakeToggle("TownPbrTexturesToggle", 14);
            rows.AddChild(MakeGraphicsRow("Town PBR textures", _townPbrTextures, out _));
            WireGraphicsToggle(_townPbrTextures, (g, on) => g.TownPbrTextures = on);

            _ssao = MakeToggle("SsaoToggle", 14);
            rows.AddChild(MakeGraphicsRow("SSAO", _ssao, out _));
            WireGraphicsToggle(_ssao, (g, on) => g.Ssao = on);

            _glow = MakeToggle("GlowToggle", 14);
            rows.AddChild(MakeGraphicsRow("Glow / bloom", _glow, out _));
            WireGraphicsToggle(_glow, (g, on) => g.Glow = on);

            rows.AddChild(MenuStyle.MakeDivider("ForwardPlusDivider"));

            _ssr = MakeToggle("SsrToggle", 14);
            rows.AddChild(MakeGraphicsRow("SSR", _ssr, out _ssrLabel));
            WireGraphicsToggle(_ssr, (g, on) => g.Ssr = on);

            _ssil = MakeToggle("SsilToggle", 14);
            rows.AddChild(MakeGraphicsRow("SSIL", _ssil, out _ssilLabel));
            WireGraphicsToggle(_ssil, (g, on) => g.Ssil = on);

            _volumetricFog = MakeToggle("VolumetricFogToggle", 14);
            rows.AddChild(MakeGraphicsRow("Volumetric fog", _volumetricFog, out _volumetricFogLabel));
            WireGraphicsToggle(_volumetricFog, (g, on) => g.VolumetricFog = on);
        }

        private void WireGraphicsToggle(CheckButton toggle, Action<GraphicsSettings, bool> apply)
        {
            toggle.Toggled += on =>
            {
                if (_syncing) return;
                _tracker.Update(s => apply(s.Graphics, on));
                ApplyRuntime(_tracker.Settings, _allowWindowMode);
            };
        }

        private void CycleFpsCap(int direction)
        {
            _tracker.Update(s => s.FpsCap = GameSettings.NextFpsCap(s.FpsCap, direction));
            ApplyFpsCap(_tracker.Settings.FpsCap, DisplayServer.GetName() == "headless");
        }

        private void CyclePreset(int direction)
        {
            _tracker.Update(s => s.Graphics.ApplyPreset(GraphicsSettings.NextPreset(s.Graphics.Preset, direction)));
            ApplyRuntime(_tracker.Settings, _allowWindowMode);
        }

        private void CycleTonemap(int direction)
        {
            _tracker.Update(s => s.Graphics.Tonemap = GraphicsSettings.NextTonemap(s.Graphics.Tonemap, direction));
            ApplyRuntime(_tracker.Settings, _allowWindowMode);
        }

        private void OnSettingsChanged(GameSettings _) => RefreshFromTracker();

        public void RefreshFromTracker()
        {
            if (_tracker == null) return;
            _syncing = true;
            var s = _tracker.Settings;
            var g = s.Graphics;
            bool forwardPlus = WorldView.IsForwardPlus;

            _sensitivity.Value = s.MouseSensitivity;
            _sensitivityValue.Text = string.Create(CultureInfo.InvariantCulture, $"{s.MouseSensitivity:0.00}x");
            SetToggle(_invertY, s.InvertY);
            ShowVolume(_volume, _volumeValue, s.MasterVolume);
            ShowVolume(_music, _musicValue, s.MusicVolume);
            ShowVolume(_effects, _effectsValue, s.EffectsVolume);
            SetToggle(_fullscreen, s.Fullscreen);
            _fpsCapValue.Text = GameSettings.FpsCapLabel(s.FpsCap);
            _lowOverrideNote.Visible = WorldView.Cheap;

            _rendererTag.Text = forwardPlus ? "Forward+" : "Compatibility";
            _rendererTag.Modulate = forwardPlus ? Palette.Match : Palette.Amber;
            _presetValue.Text = GraphicsSettings.PresetLabel(g.Preset);
            _tonemapValue.Text = GraphicsSettings.TonemapLabel(g.Tonemap);

            SetToggle(_sunShadows, g.SunShadows);
            SetToggle(_skyAmbient, g.SkyAmbient);
            SetToggle(_waterReflections, g.WaterReflections);
            SetToggle(_townPbrTextures, g.TownPbrTextures);
            SetToggle(_ssao, g.Ssao);
            SetToggle(_glow, g.Glow);

            SetForwardPlusToggle(_ssr, _ssrLabel, "SSR", g.Ssr, forwardPlus);
            SetForwardPlusToggle(_ssil, _ssilLabel, "SSIL", g.Ssil, forwardPlus);
            SetForwardPlusToggle(_volumetricFog, _volumetricFogLabel, "Volumetric fog", g.VolumetricFog, forwardPlus);

            _notice.Visible = _tracker.SaveProblem != null;
            if (_tracker.SaveProblem != null) _notice.Text = $"Could not save settings: {_tracker.SaveProblem}";
            _syncing = false;
        }

        private static void SetToggle(CheckButton toggle, bool on)
        {
            toggle.ButtonPressed = on;
            toggle.Text = on ? "On" : "Off";
        }

        private static void SetForwardPlusToggle(CheckButton toggle, Label label, string baseCaption, bool savedOn, bool forwardPlus)
        {
            label.Text = forwardPlus ? baseCaption : $"{baseCaption} (Forward+ only)";
            label.Modulate = forwardPlus ? MenuStyle.Cream : new Color(MenuStyle.Muted, 0.72f);
            toggle.Disabled = !forwardPlus;
            toggle.MouseDefaultCursorShape = forwardPlus ? CursorShape.PointingHand : CursorShape.Arrow;
            SetToggle(toggle, forwardPlus && savedOn);
        }

        private static HBoxContainer MakePicker(string namePrefix, float valueWidth, out Label valueLabel, Action onPrev, Action onNext)
        {
            var prev = MakeCompactStepButton(namePrefix + "Prev", "<");
            valueLabel = Hud.MakeLabel(namePrefix + "Value", 14, HorizontalAlignment.Center);
            valueLabel.CustomMinimumSize = new Vector2(valueWidth, 0f);
            valueLabel.Modulate = Palette.Gold;
            var next = MakeCompactStepButton(namePrefix + "Next", ">");
            var picker = new HBoxContainer
            {
                Name = namePrefix + "Picker",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = BoxContainer.AlignmentMode.End,
            };
            picker.AddThemeConstantOverride("separation", 6);
            picker.AddChild(prev);
            picker.AddChild(valueLabel);
            picker.AddChild(next);
            prev.Pressed += onPrev;
            next.Pressed += onNext;
            return picker;
        }

        private static Button MakeCompactStepButton(string name, string text)
        {
            var button = MenuStyle.MakeButton(name, text, MenuButtonTone.Secondary, 13, 26f);
            button.CustomMinimumSize = new Vector2(32f, 26f);
            foreach (string state in new[] { "normal", "hover", "pressed", "disabled" })
            {
                if (button.GetThemeStylebox(state) is StyleBoxFlat box)
                {
                    var compact = (StyleBoxFlat)box.Duplicate();
                    compact.ContentMarginLeft = compact.ContentMarginRight = 8f;
                    compact.ContentMarginTop = compact.ContentMarginBottom = 2f;
                    button.AddThemeStyleboxOverride(state, compact);
                }
            }
            return button;
        }

        private static HBoxContainer MakeRow(string caption, Control control, Control? readout = null, float labelWidth = 150f)
        {
            var row = new HBoxContainer { Name = caption.Replace(" ", "") + "Row" };
            row.AddThemeConstantOverride("separation", 10);
            var label = Hud.MakeLabel("Label", 14, HorizontalAlignment.Left);
            label.Text = caption;
            label.CustomMinimumSize = new Vector2(labelWidth, 0f);
            label.Modulate = MenuStyle.Cream;
            row.AddChild(label);
            row.AddChild(control);
            if (readout != null) row.AddChild(readout);
            return row;
        }

        private static HBoxContainer MakeGraphicsRow(string caption, Control control, out Label label)
        {
            var row = new HBoxContainer
            {
                Name = caption.Replace(" ", "").Replace("/", "") + "Row",
                MouseFilter = MouseFilterEnum.Pass,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            row.AddThemeConstantOverride("separation", 8);
            label = Hud.MakeLabel("Label", 14, HorizontalAlignment.Left);
            label.Text = caption;
            label.CustomMinimumSize = new Vector2(236f, 0f);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            label.Modulate = MenuStyle.Cream;
            row.AddChild(label);
            row.AddChild(control);
            return row;
        }

        private static CheckButton MakeToggle(string name, int fontSize = 14)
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
            toggle.AddThemeFontSizeOverride("font_size", fontSize);
            toggle.AddThemeColorOverride("font_color", MenuStyle.Cream);
            toggle.AddThemeColorOverride("font_hover_color", Colors.White);
            toggle.AddThemeColorOverride("font_pressed_color", Palette.Gold);
            toggle.AddThemeColorOverride("font_disabled_color", new Color(MenuStyle.Muted, 0.55f));
            return toggle;
        }

        public override void _ExitTree()
        {
            if (_tracker != null) _tracker.Changed -= OnSettingsChanged;
        }
    }
}
