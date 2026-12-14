using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using PerformativeMail.Client.InputHandling;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Sim.Perks;

namespace PerformativeMail.Client.UI
{
    /// <summary>
    /// Real-time Perk choice chooser overlay (ML-50 part 1; doc 09 §2.10): opens locally when the
    /// player walks onto a Perk choice drop, listing every eligible perk of exactly that drop's
    /// rarity. Does not pause the match; supports mouse clicks, keyboard (Up/Down/W/S + Enter/Space
    /// or 1-9 quick-pick + Esc), and gamepad (D-pad / Left Stick + A confirm + B cancel).
    /// </summary>
    public partial class PerkChooserPanel : Control
    {
        private static readonly Color PanelBg = new Color(0.20f, 0.14f, 0.09f, 0.95f);
        private static readonly Color RowNormalBg = new Color(0.14f, 0.10f, 0.07f, 0.92f);
        private static readonly Color RowSelectedBg = new Color(0.36f, 0.26f, 0.16f, 0.98f);
        private static readonly Color RowHoverBg = new Color(0.32f, 0.23f, 0.14f, 0.96f);
        private static readonly Color RowPressedBg = new Color(0.22f, 0.16f, 0.10f, 1.0f);
        private static readonly Color TeamTagColour = new Color("66c7e8");
        private static readonly Color PersonalTagColour = new Color("d9c098");
        private static readonly Color LightScrim = new Color(0.05f, 0.04f, 0.03f, 0.38f);

        private sealed class OptionRow
        {
            public PerkDef Perk = null!;
            public Button Button = null!;
            public Label KeyLabel = null!;
            public Label NameLabel = null!;
            public StyleBoxFlat NormalBox = null!;
            public StyleBoxFlat HoverBox = null!;
        }

        private ClientRuntime? _client;
        private PanelContainer _cardPanel = null!;
        private StyleBoxFlat _cardBox = null!;
        private Label _title = null!;
        private Label _subtitle = null!;
        private ScrollContainer _scroll = null!;
        private VBoxContainer _list = null!;
        private Button _confirmButton = null!;
        private Button _cancelButton = null!;
        private readonly List<OptionRow> _rows = new List<OptionRow>();
        private int _shownRevision = -1;
        private int _shownSelected = -1;
        private PerkRarity _accentRarity;
        private double _stickRepeatCooldown;

        /// <summary>True while the Pause Menu overlay is open on top of the chooser.</summary>
        public Func<bool>? PauseMenuOpen;

        /// <summary>Raised whenever the chooser transitions from visible to hidden.</summary>
        public event Action? Closed;

        /// <summary>The centered chooser card inside the backdrop, for <see cref="Hud.KeepClear"/>.</summary>
        public Control CardPanel => _cardPanel;
        /// <summary>Header text currently drawn ("CHOOSE RARE PERK").</summary>
        public string TitleText => _title.Text;
        /// <summary>Number of perk option rows currently listed.</summary>
        public int OptionCount => _rows.Count;
        /// <summary>Index of the currently highlighted perk option, or -1 while closed.</summary>
        public int SelectedIndex => _client?.World?.ActivePerkChoice?.SelectedIndex ?? -1;
        /// <summary>Currently highlighted perk, or null while closed.</summary>
        public PerkDef? SelectedPerk => _client?.World?.ActivePerkChoice?.SelectedPerk;

        public void Setup(ClientRuntime client)
        {
            _client = client;
            Name = "PerkChooser";
            Visible = false;
            ZIndex = 6;
            MouseFilter = MouseFilterEnum.Stop;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

            var scrim = new ColorRect { Name = "Scrim", Color = LightScrim, MouseFilter = MouseFilterEnum.Stop };
            scrim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(scrim);

            _cardPanel = new PanelContainer
            {
                Name = "PerkChooserCard",
                MouseFilter = MouseFilterEnum.Stop,
                AnchorLeft = 0.5f,
                AnchorRight = 0.5f,
                AnchorTop = 0f,
                AnchorBottom = 1f,
                OffsetLeft = -320f,
                OffsetRight = 320f,
                OffsetTop = 116f,
                OffsetBottom = -112f,
            };
            _cardBox = new StyleBoxFlat
            {
                BgColor = PanelBg,
                BorderColor = MenuStyle.TanRim,
                AntiAliasing = true,
            };
            _cardBox.SetCornerRadiusAll(10);
            _cardBox.SetBorderWidthAll(2);
            _cardBox.BorderWidthTop = 4;
            _cardBox.SetContentMarginAll(16f);
            _cardPanel.AddThemeStyleboxOverride("panel", _cardBox);
            AddChild(_cardPanel);

            var rootCol = new VBoxContainer
            {
                Name = "RootCol",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill,
            };
            rootCol.AddThemeConstantOverride("separation", 10);
            _cardPanel.AddChild(rootCol);

            // Header bar
            var header = new HBoxContainer { Name = "Header", Alignment = BoxContainer.AlignmentMode.Begin };
            header.AddThemeConstantOverride("separation", 12);
            rootCol.AddChild(header);

            var titleCol = new VBoxContainer { Name = "TitleCol", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            titleCol.AddThemeConstantOverride("separation", 2);
            header.AddChild(titleCol);

            _title = Hud.MakeDisplayLabel("Title", 24, HorizontalAlignment.Left);
            _title.Modulate = MenuStyle.Cream;
            titleCol.AddChild(_title);

            _subtitle = Hud.MakeLabel("Subtitle", 13, HorizontalAlignment.Left);
            _subtitle.Modulate = MenuStyle.Muted;
            titleCol.AddChild(_subtitle);

            _cancelButton = MenuStyle.MakeButton("CancelButton", "Cancel [Esc]", MenuButtonTone.Secondary, 14, 34f);
            _cancelButton.Pressed += Cancel;
            header.AddChild(_cancelButton);

            rootCol.AddChild(MenuStyle.MakeDivider("TopDivider"));

            // Scrollable eligible perk list
            _scroll = new ScrollContainer
            {
                Name = "Scroll",
                FollowFocus = true,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill,
            };
            rootCol.AddChild(_scroll);

            _list = new VBoxContainer
            {
                Name = "PerkList",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            _list.AddThemeConstantOverride("separation", 8);
            _scroll.AddChild(_list);

            rootCol.AddChild(MenuStyle.MakeDivider("BottomDivider"));

            // Footer controls + confirm button
            var footer = new HBoxContainer { Name = "Footer", Alignment = BoxContainer.AlignmentMode.Begin };
            footer.AddThemeConstantOverride("separation", 12);
            rootCol.AddChild(footer);

            var keys = Hud.MakeLabel("KeysHint", 13, HorizontalAlignment.Left);
            keys.Text = HudText.PerkChooserKeys;
            keys.Modulate = Palette.Amber;
            keys.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            keys.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            footer.AddChild(keys);

            _confirmButton = MenuStyle.MakeButton("ConfirmButton", "Take [Enter]", MenuButtonTone.Primary, 15, 36f);
            _confirmButton.Pressed += () => ConfirmSelected();
            footer.AddChild(_confirmButton);
        }

        /// <summary>Synchronizes the panel immediately with <see cref="ClientWorld.ActivePerkChoice"/>.</summary>
        public void RefreshNow() => SyncFromWorld();

        public void MoveSelection(int delta)
        {
            var choice = _client?.World?.ActivePerkChoice;
            if (choice == null || choice.Options.Count == 0) return;
            choice.MoveSelection(delta);
            ApplySelectionStyle(choice, scrollIntoView: true);
        }

        public uint ConfirmSelected() => _client?.ConfirmSelectedPerkChoice() ?? 0;

        public uint ConfirmByPerkId(string perkId)
        {
            var choice = _client?.World?.ActivePerkChoice;
            if (_client == null || choice == null) return 0;
            for (int i = 0; i < choice.Options.Count; i++)
            {
                if (choice.Options[i].Id != perkId) continue;
                choice.SelectIndex(i);
                ApplySelectionStyle(choice, scrollIntoView: true);
                return _client.ConfirmPerkChoice(choice.Options[i]);
            }
            return 0;
        }

        public void Cancel()
        {
            if (_client == null) return;
            if (_client.CancelPerkChoice()) SyncFromWorld();
        }

        public override void _Process(double delta)
        {
            SyncFromWorld();
            if (!Visible || PauseMenuOpen?.Invoke() == true) return;
            StepGamepadStick(delta);
        }

        private void StepGamepadStick(double delta)
        {
            if (_stickRepeatCooldown > 0.0) _stickRepeatCooldown = Math.Max(0.0, _stickRepeatCooldown - delta);
            float axis = Godot.Input.GetJoyAxis(0, JoyAxis.LeftY);
            if (Mathf.Abs(axis) < 0.55f)
            {
                _stickRepeatCooldown = 0.0;
                return;
            }
            if (_stickRepeatCooldown > 0.0) return;
            MoveSelection(axis > 0f ? 1 : -1);
            _stickRepeatCooldown = 0.22;
        }

        public override void _Input(InputEvent ev)
        {
            if (!Visible || PauseMenuOpen?.Invoke() == true) return;
            var choice = _client?.World?.ActivePerkChoice;
            if (choice == null) return;

            if (ev.IsActionPressed(InputActions.Pause) || ev.IsActionPressed("ui_cancel"))
            {
                Cancel();
                GetViewport()?.SetInputAsHandled();
                return;
            }
            if (ev is InputEventJoypadButton { Pressed: true } pad)
            {
                if (pad.ButtonIndex == JoyButton.B)
                {
                    Cancel();
                    GetViewport()?.SetInputAsHandled();
                }
                else if (pad.ButtonIndex == JoyButton.A)
                {
                    ConfirmSelected();
                    GetViewport()?.SetInputAsHandled();
                }
                else if (pad.ButtonIndex == JoyButton.DpadUp)
                {
                    MoveSelection(-1);
                    GetViewport()?.SetInputAsHandled();
                }
                else if (pad.ButtonIndex == JoyButton.DpadDown)
                {
                    MoveSelection(1);
                    GetViewport()?.SetInputAsHandled();
                }
                return;
            }
            if (ev is InputEventKey { Pressed: true } key)
            {
                if (key.PhysicalKeycode == Key.Up || key.Keycode == Key.Up || key.PhysicalKeycode == Key.W)
                {
                    MoveSelection(-1);
                    GetViewport()?.SetInputAsHandled();
                    return;
                }
                if (key.PhysicalKeycode == Key.Down || key.Keycode == Key.Down || key.PhysicalKeycode == Key.S)
                {
                    MoveSelection(1);
                    GetViewport()?.SetInputAsHandled();
                    return;
                }
                if (key.Echo) return;
                if (key.PhysicalKeycode == Key.Enter || key.PhysicalKeycode == Key.KpEnter || key.PhysicalKeycode == Key.Space
                    || key.Keycode == Key.Enter || key.Keycode == Key.KpEnter || key.Keycode == Key.Space)
                {
                    ConfirmSelected();
                    GetViewport()?.SetInputAsHandled();
                    return;
                }
                if (key.PhysicalKeycode >= Key.Key1 && key.PhysicalKeycode <= Key.Key9)
                {
                    int idx = (int)key.PhysicalKeycode - (int)Key.Key1;
                    if (idx >= 0 && idx < choice.Options.Count)
                    {
                        choice.SelectIndex(idx);
                        ApplySelectionStyle(choice, scrollIntoView: true);
                        ConfirmSelected();
                        GetViewport()?.SetInputAsHandled();
                    }
                }
            }
        }

        private void SyncFromWorld()
        {
            var world = _client?.World;
            var choice = world?.ActivePerkChoice;
            if (world == null || choice == null || choice.Options.Count == 0)
            {
                if (Visible)
                {
                    Visible = false;
                    _shownRevision = -1;
                    _shownSelected = -1;
                    ClearRows();
                    Closed?.Invoke();
                }
                return;
            }

            bool justOpened = !Visible;
            if (justOpened || _shownRevision != world.PerkChoiceRevision)
            {
                _shownRevision = world.PerkChoiceRevision;
                _shownSelected = -1;
                Rebuild(world, choice);
                Visible = true;
            }
            if (_shownSelected != choice.SelectedIndex)
                ApplySelectionStyle(choice, scrollIntoView: justOpened);
            _confirmButton.Disabled = choice.PendingConfirm || choice.SelectedPerk == null;
        }

        private void ClearRows()
        {
            foreach (var child in _list.GetChildren())
            {
                _list.RemoveChild(child);
                child.QueueFree();
            }
            _rows.Clear();
        }

        private void Rebuild(ClientWorld world, ClientPerkChoice choice)
        {
            ClearRows();
            _accentRarity = choice.Rarity;
            var accent = Palette.PerkRarity(choice.Rarity);
            _cardBox.BorderColor = accent;
            _title.Text = HudText.PerkChooserTitle(choice.Rarity);
            _title.Modulate = accent;
            _subtitle.Text = HudText.PerkChooserSubtitle(world, choice.Options.Count);

            for (int i = 0; i < choice.Options.Count; i++)
            {
                int index = i;
                var perk = choice.Options[i];
                var row = BuildRow(world, perk, index, accent);
                _rows.Add(row);
                _list.AddChild(row.Button);
            }
            ApplySelectionStyle(choice, scrollIntoView: true);
        }

        private OptionRow BuildRow(ClientWorld world, PerkDef perk, int index, Color accent)
        {
            var normalBox = MakeRowBox(RowNormalBg, MenuStyle.SoftRim, 1);
            var hoverBox = MakeRowBox(RowHoverBg, accent, 2);
            var pressedBox = MakeRowBox(RowPressedBg, accent, 2);

            var button = new Button
            {
                Name = $"PerkOption_{perk.Id}",
                Text = "",
                CustomMinimumSize = new Vector2(0f, 64f),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                FocusMode = FocusModeEnum.None,
                MouseDefaultCursorShape = CursorShape.PointingHand,
            };
            button.AddThemeStyleboxOverride("normal", normalBox);
            button.AddThemeStyleboxOverride("hover", hoverBox);
            button.AddThemeStyleboxOverride("pressed", pressedBox);
            button.AddThemeStyleboxOverride("focus", hoverBox);

            var margin = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
            margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            margin.AddThemeConstantOverride("margin_left", 14);
            margin.AddThemeConstantOverride("margin_right", 14);
            margin.AddThemeConstantOverride("margin_top", 8);
            margin.AddThemeConstantOverride("margin_bottom", 8);
            button.AddChild(margin);

            var col = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            col.AddThemeConstantOverride("separation", 3);
            margin.AddChild(col);

            var top = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            top.AddThemeConstantOverride("separation", 10);
            col.AddChild(top);

            var keyLabel = Hud.MakeLabel("Key", 13, HorizontalAlignment.Left);
            keyLabel.Text = index < 9 ? $"[{(index + 1).ToString(CultureInfo.InvariantCulture)}]" : "";
            keyLabel.Modulate = Palette.Amber;
            keyLabel.Visible = index < 9;
            top.AddChild(keyLabel);

            var nameLabel = Hud.MakeDisplayLabel("Name", 17, HorizontalAlignment.Left);
            nameLabel.Text = perk.Name;
            nameLabel.Modulate = MenuStyle.Cream;
            nameLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            top.AddChild(nameLabel);

            var tag = Hud.MakeLabel("Tag", 12, HorizontalAlignment.Right);
            string category = HudText.Capitalised(perk.Category.ToString());
            tag.Text = $"{HudText.PerkChooserScopeTag(world, perk)}  ·  {category}";
            tag.Modulate = perk.Team ? TeamTagColour : PersonalTagColour;
            top.AddChild(tag);

            var desc = Hud.MakeLabel("Desc", 13, HorizontalAlignment.Left);
            desc.Text = perk.Description;
            desc.Modulate = MenuStyle.Muted;
            desc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            desc.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            col.AddChild(desc);

            button.MouseEntered += () =>
            {
                var active = _client?.World?.ActivePerkChoice;
                if (active == null) return;
                active.SelectIndex(index);
                ApplySelectionStyle(active, scrollIntoView: false);
            };
            button.Pressed += () =>
            {
                var active = _client?.World?.ActivePerkChoice;
                if (active == null) return;
                active.SelectIndex(index);
                ApplySelectionStyle(active, scrollIntoView: false);
                _client?.ConfirmPerkChoice(perk);
            };

            return new OptionRow
            {
                Perk = perk,
                Button = button,
                KeyLabel = keyLabel,
                NameLabel = nameLabel,
                NormalBox = normalBox,
                HoverBox = hoverBox,
            };
        }

        private void ApplySelectionStyle(ClientPerkChoice choice, bool scrollIntoView)
        {
            _shownSelected = choice.SelectedIndex;
            var accent = Palette.PerkRarity(_accentRarity);
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                bool selected = i == choice.SelectedIndex;
                row.NormalBox.BgColor = selected ? RowSelectedBg : RowNormalBg;
                row.NormalBox.BorderColor = selected ? accent : MenuStyle.SoftRim;
                row.NormalBox.SetBorderWidthAll(selected ? 2 : 1);
                row.NormalBox.BorderWidthLeft = selected ? 5 : 1;
                row.NameLabel.Modulate = selected ? Colors.White : MenuStyle.Cream;
                if (selected && scrollIntoView && IsInsideTree())
                    _scroll.EnsureControlVisible(row.Button);
            }
        }

        private static StyleBoxFlat MakeRowBox(Color bg, Color border, int borderWidth)
        {
            var box = new StyleBoxFlat
            {
                BgColor = bg,
                BorderColor = border,
                AntiAliasing = true,
            };
            box.SetCornerRadiusAll(8);
            box.SetBorderWidthAll(borderWidth);
            return box;
        }
    }
}
