using System.Collections.Generic;
using Godot;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Sim.Content;

namespace PerformativeMail.Client.UI
{
    /// <summary>
    /// The filters of an Address Sorter or a splitter (doc 09 §2.7 "configure"): on the right of the
    /// inventory screen, where an open chest would be, a card for each way out with its key, its
    /// filter and how much of the Intake's mail it would take now; a sorter's overflow last. A
    /// click or the output's number key steps its filter on, a right click back. Every string comes
    /// from <see cref="HudText"/>.
    /// </summary>
    public partial class FilterPanel : VBoxContainer
    {
        private const float CardWidth = 300f;
        private static readonly Color CardBack = new Color(0.11f, 0.19f, 0.29f, 0.96f);
        private static readonly Color FilterFrame = new Color("6f8296");
        private static readonly Color SetColour = new Color("ffd24a");

        private sealed class Card
        {
            public PanelContainer Panel = null!;
            public StyleBoxFlat Frame = null!;
            public Label[] Lines = null!;
            public Button PickHouse = null!;
        }

        private static readonly int[] FontSizes = { 15, 17, 12 };

        private ClientRuntime _client = null!;
        private readonly List<Card> _cards = new List<Card>();
        private Label _title = null!, _status = null!, _hint = null!;
        private HBoxContainer _pickerNav = null!;
        private Button _backButton = null!, _prevPage = null!, _nextPage = null!;

        /// <summary>Everything the panel says, top to bottom; empty while it is not shown.</summary>
        public string Text
        {
            get
            {
                if (!IsVisibleInTree()) return "";
                var lines = new List<string> { _title.Text };
                if (_status.Visible) lines.Add(_status.Text);
                foreach (var card in _cards)
                {
                    if (!card.Panel.Visible) continue;
                    foreach (var line in card.Lines) if (line.Visible) lines.Add(line.Text);
                }
                lines.Add(_hint.Text);
                return string.Join("\n", lines);
            }
        }

        public int CardCount { get; private set; }
        public Control CardAt(int card) => _cards[card].Panel;
        /// <summary>The request the last click on a card sent; 0 if it sent none.</summary>
        public uint LastRequestId { get; private set; }

        public void Setup(ClientRuntime client)
        {
            _client = client;
            Name = "Filters";
            Visible = false;
            AddThemeConstantOverride("separation", 8);
            _title = Hud.MakeDisplayLabel("Title", 20, HorizontalAlignment.Left);
            _title.Modulate = Palette.Amber;
            AddChild(_title);
            _status = Hud.MakeLabel("Status", 13, HorizontalAlignment.Left);
            AddChild(_status);

            _pickerNav = new HBoxContainer { Name = "HousePickerNav", Visible = false };
            _pickerNav.AddThemeConstantOverride("separation", 6);
            _backButton = MakeNavButton("BackButton", "← Back", () => _client?.CloseHousePicker());
            _prevPage = MakeNavButton("PrevPageButton", "< Prev", () => _client?.StepHousePickerPage(-1));
            _nextPage = MakeNavButton("NextPageButton", "Next >", () => _client?.StepHousePickerPage(1));
            _pickerNav.AddChild(_backButton);
            _pickerNav.AddChild(_prevPage);
            _pickerNav.AddChild(_nextPage);
            AddChild(_pickerNav);

            _hint = Hud.MakeLabel("Hint", 12, HorizontalAlignment.Left);
            _hint.Modulate = new Color(1f, 1f, 1f, 0.7f);
            _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _hint.CustomMinimumSize = new Vector2(CardWidth, 0f);
            _hint.Text = HudText.FilterHint;
            AddChild(_hint);
        }

        private static Button MakeNavButton(string name, string text, System.Action action)
        {
            var button = new Button { Name = name, Text = text, FocusMode = FocusModeEnum.None };
            button.AddThemeFontSizeOverride("font_size", 12);
            button.Pressed += action;
            return button;
        }

        /// <summary>
        /// A click on the card of an output: its filter one on (<paramref name="step"/> 1), or one back (−1); with
        /// Extra Labels, Shift steps its second label and Ctrl its third (<paramref name="slot"/>).
        /// </summary>
        public void Click(int output, int step = 1, int slot = 0)
        {
            LastRequestId = 0;
            if (_client?.World?.FilterTarget == null) return;
            LastRequestId = _client.StepFilter(output, step, slot);
        }

        public void Refresh(ClientWorld world)
        {
            var built = world.FilterTarget;
            Visible = built != null;
            if (built == null) return;
            if (world.HousePicker.Active)
            {
                RefreshHousePicker(world, built);
                return;
            }
            _pickerNav.Visible = false;
            _title.Text = HudText.FilterTitle(built);
            _status.Text = HudText.FilterStatusLine(world, built, world.FilterStatus);
            _hint.Text = HudText.FilterHintFor(built, world.FilterSlotsOpen(built.Def));
            _status.Visible = _status.Text.Length > 0;
            int rows = HudText.FilterRows(built);
            while (_cards.Count < rows) AddCard();
            for (int i = 0; i < _cards.Count; i++)
            {
                var card = _cards[i];
                card.Panel.Visible = i < rows;
                if (!card.Panel.Visible) continue;
                string[] lines = HudText.FilterRow(world, built, i);
                for (int l = 0; l < card.Lines.Length; l++)
                {
                    card.Lines[l].Visible = l < lines.Length;
                    if (l < lines.Length) card.Lines[l].Text = lines[l];
                }
                bool output = i < built.Def.FilterOutputs;
                card.PickHouse.Visible = built.Def.FiltersAddresses && output;
                bool set = output && !world.ShownFilter(built, i, 0).IsEmpty;
                // A depot's card is two lines: what the stop is stands in the first.
                card.Lines[0].Modulate = Colors.White;
                card.Lines[1].Modulate = Colors.White;
                card.Lines[2].Modulate = new Color(1f, 1f, 1f, 0.75f);
                var what = lines.Length > 2 ? card.Lines[1] : card.Lines[0];
                what.Modulate = set ? SetColour : new Color(1f, 1f, 1f, lines.Length > 2 ? 0.7f : 1f);
                card.Frame.BorderColor = set ? Palette.Amber : FilterFrame;
                card.Panel.MouseDefaultCursorShape = output || built.Def.HasConsole ? CursorShape.PointingHand : CursorShape.Arrow;
            }
            CardCount = rows;
        }

        private void RefreshHousePicker(ClientWorld world, Sim.World.Construct built)
        {
            var picker = world.HousePicker;
            _title.Text = HudText.HousePickerTitle(built, picker);
            _status.Text = HudText.HousePickerStatus(world, picker);
            _status.Visible = _status.Text.Length > 0;
            _hint.Text = HudText.HousePickerHint;
            _pickerNav.Visible = true;
            bool multiPage = picker.PageCount(world) > 1;
            _prevPage.Visible = multiPage;
            _nextPage.Visible = multiPage;

            var entries = picker.VisibleEntries(world);
            while (_cards.Count < entries.Count) AddCard();
            for (int i = 0; i < _cards.Count; i++)
            {
                var card = _cards[i];
                card.Panel.Visible = i < entries.Count;
                if (!card.Panel.Visible) continue;
                card.PickHouse.Visible = false;
                string[] lines = HudText.HousePickerRow(entries[i], i);
                for (int l = 0; l < card.Lines.Length; l++)
                {
                    card.Lines[l].Visible = l < lines.Length;
                    if (l < lines.Length) card.Lines[l].Text = lines[l];
                }
                bool current = entries[i].IsCurrent;
                card.Lines[0].Modulate = current ? SetColour : Colors.White;
                card.Lines[1].Modulate = new Color(1f, 1f, 1f, 0.75f);
                card.Frame.BorderColor = current ? Palette.Amber : FilterFrame;
                card.Panel.MouseDefaultCursorShape = CursorShape.PointingHand;
            }
            CardCount = entries.Count;
        }

        private void AddCard()
        {
            int output = _cards.Count;
            var card = new Card
            {
                Panel = new PanelContainer { Name = $"Card{output}", CustomMinimumSize = new Vector2(CardWidth, 0f), MouseFilter = MouseFilterEnum.Stop },
                Frame = new StyleBoxFlat { BgColor = CardBack, AntiAliasing = true },
                Lines = new Label[3],
            };
            card.Frame.SetCornerRadiusAll(7);
            card.Frame.SetContentMarginAll(8f);
            card.Frame.SetBorderWidthAll(1);
            card.Panel.AddThemeStyleboxOverride("panel", card.Frame);
            card.Panel.GuiInput += ev =>
            {
                if (ev is InputEventMouseButton { Pressed: true } button)
                {
                    if (_client?.World?.HousePicker.Active == true)
                    {
                        if (button.ButtonIndex == MouseButton.Left)
                        {
                            _client.SelectHousePickerEntry(output, out uint reqId);
                            LastRequestId = reqId;
                        }
                        else if (button.ButtonIndex == MouseButton.Right) _client.CloseHousePicker();
                        else if (button.ButtonIndex == MouseButton.WheelUp) _client.StepHousePickerPage(-1);
                        else if (button.ButtonIndex == MouseButton.WheelDown) _client.StepHousePickerPage(1);
                        return;
                    }
                    int slot = button.CtrlPressed ? 2 : button.ShiftPressed ? 1 : 0;
                    if (button.ButtonIndex == MouseButton.Left) Click(output, 1, slot);
                    else if (button.ButtonIndex == MouseButton.Right) Click(output, -1, slot);
                }
            };
            var lines = new VBoxContainer { Name = "Lines", MouseFilter = MouseFilterEnum.Ignore };
            lines.AddThemeConstantOverride("separation", 2);
            card.Panel.AddChild(lines);

            var header = new HBoxContainer { Name = "Header", MouseFilter = MouseFilterEnum.Ignore };
            header.AddThemeConstantOverride("separation", 6);
            var firstLine = Hud.MakeLabel("Line0", FontSizes[0], HorizontalAlignment.Left);
            firstLine.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            card.Lines[0] = firstLine;
            header.AddChild(firstLine);

            card.PickHouse = new Button { Name = "PickHouse", Text = "House…", FocusMode = FocusModeEnum.None, Visible = false };
            card.PickHouse.AddThemeFontSizeOverride("font_size", 12);
            card.PickHouse.Pressed += () =>
            {
                var world = _client?.World;
                var built = world?.FilterTarget;
                if (world == null || built == null) return;
                int openSlots = world.FilterSlotsOpen(built.Def);
                int slot = Godot.Input.IsKeyPressed(Key.Ctrl) && openSlots > 2 ? 2
                    : Godot.Input.IsKeyPressed(Key.Shift) && openSlots > 1 ? 1 : 0;
                _client!.OpenHousePicker(output, slot);
            };
            header.AddChild(card.PickHouse);
            lines.AddChild(header);

            for (int l = 1; l < card.Lines.Length; l++)
            {
                var label = Hud.MakeLabel($"Line{l}", FontSizes[l], HorizontalAlignment.Left);
                label.CustomMinimumSize = new Vector2(CardWidth - 16f, 0f);
                if (l == 2) label.Modulate = new Color(1f, 1f, 1f, 0.75f);
                card.Lines[l] = label;
                lines.AddChild(label);
            }
            _cards.Add(card);
            // Before the hint, under the others.
            AddChild(card.Panel);
            MoveChild(card.Panel, _hint.GetIndex());
        }
    }
}
