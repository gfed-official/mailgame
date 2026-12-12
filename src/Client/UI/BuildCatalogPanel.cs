using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using PerformativeMail.Client.InputHandling;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;

namespace PerformativeMail.Client.UI
{
    /// <summary>
    /// Full-screen Build catalog overlay (doc 09 §2.7): dimmed backdrop, category-grouped
    /// scrollable grid of focusable building cards with lazily rendered 3D thumbnails (falling
    /// back to a category-coloured footprint silhouette headless), material have/need counts,
    /// unlock/blueprint status, and a detail footer strip on hover or focus. Picking a card
    /// selects that recipe on <see cref="BuildController"/> and closes the catalog into Build mode.
    /// </summary>
    public partial class BuildCatalogPanel : Control
    {
        private const int GridColumns = 7;
        private const float CardWidth = 152f;
        private const float CardHeight = 172f;
        private const int GridGap = 6;

        private static readonly Color PanelBg = new Color(0.20f, 0.14f, 0.09f, 0.94f);
        private static readonly Color SelectedBack = new Color(0.36f, 0.27f, 0.17f, 0.98f);
        private static readonly Color HoverBack = new Color(0.40f, 0.30f, 0.20f, 1.0f);
        private static readonly Color PressedBack = new Color(0.22f, 0.15f, 0.10f, 1.0f);
        private static readonly Color ShortCostColour = new Color("ffd099");

        private ClientRuntime _client = null!;
        private BuildController _build = null!;
        private BuildThumbnails _thumbnails = null!;
        private PanelContainer _cardPanel = null!;
        private Label _countLabel = null!;
        private Label _keysHint = null!;
        private ScrollContainer _scroll = null!;
        private HFlowContainer _categoryList = null!;
        private Label _footerName = null!;
        private Label _footerMeta = null!;
        private Label _footerCost = null!;
        private Label _footerState = null!;
        private Label _footerDesc = null!;

        private readonly List<BuildCatalogCard> _cards = new List<BuildCatalogCard>();
        private readonly Dictionary<string, List<BuildCatalogCard>> _cardsByBuilding = new Dictionary<string, List<BuildCatalogCard>>();
        private string _builtLayout = "";
        private RecipeDef? _detailRecipe;

        /// <summary>True while the Pause Menu overlay is open on top of the catalog.</summary>
        public Func<bool>? PauseMenuOpen;

        /// <summary>Raised when the catalog closes (by pick, Esc, Tab, B, or Build mode ending).</summary>
        public event Action? Closed;
        /// <summary>Raised when a recipe card or number key picks a recipe and closes the catalog.</summary>
        public event Action<RecipeDef>? Picked;
        /// <summary>Raised when the player presses B while the catalog is open to exit Build mode completely.</summary>
        public event Action? LeaveBuildRequested;

        /// <summary>The main dialog card inside the backdrop, for <see cref="Hud.KeepClear"/>.</summary>
        public Control CardPanel => _cardPanel;
        /// <summary>Total recipe cards currently listed in the catalog.</summary>
        public int CardCount => _cards.Count;
        /// <summary>True while any off-screen 3D thumbnails are still rendering.</summary>
        public bool ThumbnailsPending => _thumbnails != null && _thumbnails.IsPending;
        /// <summary>Number of 3D thumbnails cached for the session.</summary>
        public int RenderedThumbnails => _thumbnails?.CachedCount ?? 0;

        /// <summary>Category accent colour shared by category headers and headless footprint silhouettes.</summary>
        public static Color CategoryColour(string category) => category switch
        {
            BuildCatalog.BeltsAndLogistics => new Color("e0a526"),
            BuildCatalog.Sorting => new Color("4fd3e8"),
            BuildCatalog.Storage => new Color("c9a66b"),
            BuildCatalog.VehiclesAndBoats => new Color("5bc0eb"),
            BuildCatalog.Industry => new Color("e07a1f"),
            BuildCatalog.Defense => new Color("e0533f"),
            _ => new Color("9aa3ad"),
        };

        public void Setup(ClientRuntime client, BuildController build)
        {
            _client = client;
            _build = build;
            Name = "BuildCatalog";
            Visible = false;
            ZIndex = 5;
            MouseFilter = MouseFilterEnum.Stop;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

            var scrim = new ColorRect { Name = "Scrim", Color = MenuStyle.Scrim, MouseFilter = MouseFilterEnum.Stop };
            scrim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(scrim);

            // Leave the top-left Shift/Clock/Wallet/Quota plate and top banners visible above the catalog (doc 09 §1).
            var frameMargin = new MarginContainer { Name = "FrameMargin", MouseFilter = MouseFilterEnum.Ignore };
            frameMargin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            frameMargin.AddThemeConstantOverride("margin_left", 32);
            frameMargin.AddThemeConstantOverride("margin_right", 32);
            frameMargin.AddThemeConstantOverride("margin_top", 108);
            frameMargin.AddThemeConstantOverride("margin_bottom", 24);
            AddChild(frameMargin);

            _cardPanel = new PanelContainer
            {
                Name = "CatalogCard",
                MouseFilter = MouseFilterEnum.Stop,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill,
            };
            var cardBox = new StyleBoxFlat
            {
                BgColor = PanelBg,
                BorderColor = MenuStyle.TanRim,
                AntiAliasing = true,
            };
            cardBox.SetCornerRadiusAll(10);
            cardBox.SetBorderWidthAll(2);
            cardBox.BorderWidthTop = 4;
            cardBox.SetContentMarginAll(14f);
            _cardPanel.AddThemeStyleboxOverride("panel", cardBox);
            frameMargin.AddChild(_cardPanel);

            var rootCol = new VBoxContainer
            {
                Name = "RootCol",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill,
            };
            rootCol.AddThemeConstantOverride("separation", 8);
            _cardPanel.AddChild(rootCol);

            // Header bar
            var header = new HBoxContainer { Name = "Header", Alignment = BoxContainer.AlignmentMode.Begin };
            header.AddThemeConstantOverride("separation", 12);
            rootCol.AddChild(header);

            var title = Hud.MakeDisplayLabel("Title", 26, HorizontalAlignment.Left);
            title.Text = "Build";
            title.Modulate = MenuStyle.Cream;
            header.AddChild(title);

            _countLabel = Hud.MakeLabel("Count", 13, HorizontalAlignment.Left);
            _countLabel.Modulate = MenuStyle.Muted;
            _countLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            header.AddChild(_countLabel);

            _keysHint = Hud.MakeLabel("KeysHint", 13, HorizontalAlignment.Right);
            _keysHint.Text = HudText.BuildCatalogKeys;
            _keysHint.Modulate = Palette.Amber;
            header.AddChild(_keysHint);

            var closeButton = MenuStyle.MakeButton("CloseButton", "Close", MenuButtonTone.Secondary, 14, 30f);
            closeButton.FocusMode = FocusModeEnum.None;
            closeButton.Pressed += Close;
            header.AddChild(closeButton);

            rootCol.AddChild(MenuStyle.MakeDivider("TopDivider"));

            // Scrollable category list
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

            _categoryList = new HFlowContainer
            {
                Name = "Categories",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            _categoryList.AddThemeConstantOverride("h_separation", 16);
            _categoryList.AddThemeConstantOverride("v_separation", 12);
            _scroll.AddChild(_categoryList);

            rootCol.AddChild(MenuStyle.MakeDivider("BottomDivider"));

            // Footer detail strip (updated on mouse hover or gamepad/keyboard focus)
            var footer = MenuStyle.MakeInsetBox("Footer", MenuStyle.SoftRim);
            footer.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            rootCol.AddChild(footer);

            var footerCol = new VBoxContainer { Name = "FooterCol", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            footerCol.AddThemeConstantOverride("separation", 3);
            footer.AddChild(footerCol);

            var footerTop = new HBoxContainer { Name = "FooterTop", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            footerTop.AddThemeConstantOverride("separation", 12);
            footerCol.AddChild(footerTop);

            _footerName = Hud.MakeDisplayLabel("FooterName", 16, HorizontalAlignment.Left);
            _footerName.Modulate = MenuStyle.Cream;
            footerTop.AddChild(_footerName);

            _footerMeta = Hud.MakeLabel("FooterMeta", 12, HorizontalAlignment.Left);
            _footerMeta.Modulate = MenuStyle.Muted;
            _footerMeta.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            footerTop.AddChild(_footerMeta);

            _footerCost = Hud.MakeLabel("FooterCost", 12, HorizontalAlignment.Right);
            _footerCost.Modulate = MenuStyle.Cream;
            footerTop.AddChild(_footerCost);

            _footerState = Hud.MakeLabel("FooterState", 12, HorizontalAlignment.Right);
            footerTop.AddChild(_footerState);

            _footerDesc = Hud.MakeLabel("FooterDesc", 13, HorizontalAlignment.Left);
            _footerDesc.Modulate = MenuStyle.Muted;
            _footerDesc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _footerDesc.MaxLinesVisible = 2;
            _footerDesc.ClipText = true;
            _footerDesc.CustomMinimumSize = new Vector2(0f, 20f);
            _footerDesc.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            footerCol.AddChild(_footerDesc);

            // Off-screen 3D thumbnail renderer (not a Control, so invisible and ignored by HudBounds)
            _thumbnails = new BuildThumbnails { Name = "Thumbnails" };
            _thumbnails.ThumbnailReady += OnThumbnailReady;
            AddChild(_thumbnails);
        }

        /// <summary>Opens the catalog while Build mode is active, queues lazy 3D thumbnails, and focuses the selected card.</summary>
        public void Open()
        {
            if (_build == null || !_build.Active || _client?.World == null) return;
            RebuildIfNeeded(_client.World);
            QueueThumbnails(_client.World);
            string keysText = HudText.BuildCatalogKeysFor(_client.World);
            if (_keysHint.Text != keysText) _keysHint.Text = keysText;
            Visible = true;
            RefreshCards(_client.World);
            var initial = _build.Recipe ?? (_cards.Count > 0 ? _cards[0].Recipe : null);
            if (initial != null) ShowDetail(initial);
            Callable.From(FocusSelectedCard).CallDeferred();
        }

        /// <summary>Closes the catalog without changing selection, keeping Build mode active.</summary>
        public void Close()
        {
            if (!Visible) return;
            Visible = false;
            Closed?.Invoke();
        }

        /// <summary>Opens the catalog when closed, or closes it when open (Tab / pad Y in Build mode).</summary>
        public void Toggle()
        {
            if (Visible) Close();
            else Open();
        }

        /// <summary>True when a card for <paramref name="recipeId"/> is listed in the catalog.</summary>
        public bool HasRecipe(string recipeId)
        {
            for (int i = 0; i < _cards.Count; i++)
                if (_cards[i].Recipe.Id == recipeId) return true;
            return false;
        }

        /// <summary>Selects <paramref name="recipe"/> through the card pick path and closes the catalog.</summary>
        public bool Pick(RecipeDef recipe)
        {
            if (!BuildCatalog.Pick(_build, recipe)) return false;
            Close();
            Picked?.Invoke(recipe);
            return true;
        }

        /// <summary>Finds the card for <paramref name="recipeId"/> and invokes its pick path (used by smoke and shot drivers).</summary>
        public bool PickByRecipeId(string recipeId)
        {
            for (int i = 0; i < _cards.Count; i++)
            {
                if (_cards[i].Recipe.Id == recipeId)
                    return Pick(_cards[i].Recipe);
            }
            return false;
        }

        public override void _Process(double delta)
        {
            if (!Visible) return;
            var world = _client?.World;
            if (world == null || _build == null || !_build.Active)
            {
                Close();
                return;
            }
            RebuildIfNeeded(world);
            RefreshCards(world);
        }

        public override void _Input(InputEvent ev)
        {
            if (!Visible || PauseMenuOpen?.Invoke() == true) return;

            // Handle Tab / pad Y (or I in FFA match phases where Tab holds the scoreboard) before GUI focus navigation consumes Tab.
            bool closeByInventoryKey = HudText.IsFfaMatchPhase(_client?.World)
                ? ev.IsActionPressed(InputActions.FfaInventory) || (ev.IsActionPressed(InputActions.Inventory) && !(ev is InputEventKey))
                : ev.IsActionPressed(InputActions.Inventory);
            if (closeByInventoryKey)
            {
                Close();
                GetViewport()?.SetInputAsHandled();
                return;
            }
            // B / pad LB while the catalog is open closes it and leaves Build mode.
            if (ev.IsActionPressed(InputActions.Build))
            {
                Close();
                _build?.Leave();
                LeaveBuildRequested?.Invoke();
                GetViewport()?.SetInputAsHandled();
                return;
            }
            // Esc / pad B / ui_cancel closes the catalog without leaving Build mode.
            if (ev.IsActionPressed(InputActions.Pause) || ev.IsActionPressed("ui_cancel"))
            {
                Close();
                GetViewport()?.SetInputAsHandled();
                return;
            }
            // Number keys (1-9, 0, -, =) quick-pick that key's recipe and close the catalog.
            if (ev is InputEventKey { Pressed: true, Echo: false } key)
            {
                int digit = key.PhysicalKeycode == Key.Key0 ? 9
                    : key.PhysicalKeycode == Key.Minus ? 10
                    : key.PhysicalKeycode == Key.Equal ? 11
                    : key.PhysicalKeycode >= Key.Key1 && key.PhysicalKeycode <= Key.Key9
                        ? (int)key.PhysicalKeycode - (int)Key.Key1
                        : -1;
                if (digit >= 0 && _build != null && _build.PressKey(digit))
                {
                    var picked = _build.Recipe;
                    Close();
                    if (picked != null) Picked?.Invoke(picked);
                    GetViewport()?.SetInputAsHandled();
                }
            }
        }

        public override void _ExitTree()
        {
            if (_thumbnails != null) _thumbnails.ThumbnailReady -= OnThumbnailReady;
        }

        private void FocusSelectedCard()
        {
            if (!Visible || !IsInsideTree() || _cards.Count == 0) return;
            // Opens at the top with the first card focused, so every category is reachable by scrolling down and
            // gamepad focus starts on a visible card (focusing the selected recipe, often further down, scrolled the
            // first categories out of view). The selected recipe keeps its outline.
            BuildCatalogCard target = _cards[0];
            _scroll.FollowFocus = false;
            target.GrabFocus();
            _scroll.ScrollVertical = 0;
            Callable.From(() =>
            {
                if (!IsInstanceValid(_scroll)) return;
                _scroll.ScrollVertical = 0;
                _scroll.FollowFocus = true;
            }).CallDeferred();
            ShowDetail(target.Recipe);
        }

        private void RebuildIfNeeded(ClientWorld world)
        {
            string layout = "";
            var recipes = world.Content.Recipes;
            for (int i = 0; i < recipes.Count; i++) layout += recipes[i].Id + ",";
            if (layout == _builtLayout) return;
            _builtLayout = layout;

            foreach (var child in _categoryList.GetChildren())
            {
                _categoryList.RemoveChild(child);
                child.QueueFree();
            }
            _cards.Clear();
            _cardsByBuilding.Clear();

            var groups = BuildCatalog.Groups(world.Content);
            foreach (var (category, list) in groups)
            {
                var catColour = CategoryColour(category);
                var section = new VBoxContainer { Name = category.Replace(' ', '_') };
                section.AddThemeConstantOverride("separation", 4);
                _categoryList.AddChild(section);

                var headerRow = new HBoxContainer { Name = "Header", Alignment = BoxContainer.AlignmentMode.Begin };
                headerRow.AddThemeConstantOverride("separation", 8);
                section.AddChild(headerRow);

                var pill = new ColorRect
                {
                    Name = "Accent",
                    Color = catColour,
                    CustomMinimumSize = new Vector2(6f, 18f),
                    SizeFlagsVertical = SizeFlags.ShrinkCenter,
                    MouseFilter = MouseFilterEnum.Ignore,
                };
                headerRow.AddChild(pill);

                var catLabel = Hud.MakeDisplayLabel("Title", 15, HorizontalAlignment.Left);
                catLabel.Text = category;
                catLabel.Modulate = catColour.Lightened(0.22f);
                headerRow.AddChild(catLabel);

                var catCount = Hud.MakeLabel("Count", 12, HorizontalAlignment.Left);
                catCount.Text = $"({list.Count.ToString(CultureInfo.InvariantCulture)})";
                catCount.Modulate = MenuStyle.Muted;
                headerRow.AddChild(catCount);

                var grid = new Godot.GridContainer
                {
                    Name = "Grid",
                    Columns = Math.Max(1, Math.Min(list.Count, GridColumns)),
                };
                grid.AddThemeConstantOverride("h_separation", GridGap);
                grid.AddThemeConstantOverride("v_separation", GridGap);
                section.AddChild(grid);

                for (int i = 0; i < list.Count; i++)
                {
                    var recipe = list[i];
                    var card = new BuildCatalogCard(recipe, catColour, CardWidth, CardHeight)
                    {
                        Name = $"Card_{recipe.Id}",
                    };
                    var captured = recipe;
                    card.Pressed += () => Pick(captured);
                    card.MouseEntered += () => ShowDetail(captured);
                    card.FocusEntered += () => ShowDetail(captured);
                    if (BuildThumbnails.GetCached(recipe.Building.Id) is { } cached)
                        card.SetThumbnail(cached);
                    grid.AddChild(card);
                    _cards.Add(card);
                    if (!_cardsByBuilding.TryGetValue(recipe.Building.Id, out var byId))
                        _cardsByBuilding[recipe.Building.Id] = byId = new List<BuildCatalogCard>();
                    byId.Add(card);
                }
            }

            _countLabel.Text = $"{recipes.Count.ToString(CultureInfo.InvariantCulture)} buildings";
        }

        private void QueueThumbnails(ClientWorld world)
        {
            var defs = new List<BuildingDef>(_cards.Count);
            for (int i = 0; i < _cards.Count; i++) defs.Add(_cards[i].Recipe.Building);
            _thumbnails.EnsureQueued(defs);
        }

        private void OnThumbnailReady(string buildingId, ImageTexture texture)
        {
            if (!_cardsByBuilding.TryGetValue(buildingId, out var list)) return;
            for (int i = 0; i < list.Count; i++) list[i].SetThumbnail(texture);
        }

        private void RefreshCards(ClientWorld world)
        {
            var selected = _build?.Recipe;
            for (int i = 0; i < _cards.Count; i++)
            {
                var card = _cards[i];
                var recipe = card.Recipe;
                var state = world.RecipeState(recipe);
                string keyHint = BuildCatalog.QuickKeyHint(world.Content, recipe);
                string footprint = BuildCatalog.Footprint(recipe.Building);
                string cost = BuildCatalog.CardCost(world, recipe);
                string stateText = HudText.CatalogState(recipe, state);
                bool isSelected = recipe == selected;
                card.UpdateState(keyHint, footprint, cost, stateText, state, isSelected);
                card.TooltipText = HudText.CatalogTooltip(world, recipe);
            }
            if (_detailRecipe != null) RefreshDetail(world, _detailRecipe);
        }

        private void ShowDetail(RecipeDef recipe)
        {
            _detailRecipe = recipe;
            if (_client?.World is { } world) RefreshDetail(world, recipe);
        }

        private void RefreshDetail(ClientWorld world, RecipeDef recipe)
        {
            var def = recipe.Building;
            var state = world.RecipeState(recipe);
            _footerName.Text = def.Name;
            _footerMeta.Text = $"{BuildCatalog.Footprint(def)}   ·   Key {BuildCatalog.QuickKeyHint(world.Content, recipe)}";
            _footerCost.Text = BuildCatalog.CardCost(world, recipe);
            _footerCost.Modulate = state == OpResult.MissingMaterials ? ShortCostColour : MenuStyle.Cream;
            _footerState.Text = HudText.CatalogState(recipe, state);
            _footerState.Modulate = StateColour(state);
            _footerDesc.Text = HudText.BuildingDescription(def);
        }

        internal static Color StateColour(OpResult state) => state switch
        {
            OpResult.Ok => Palette.Match,
            OpResult.MissingMaterials => Palette.Amber,
            OpResult.RecipeLocked => Palette.Amber,
            _ => Palette.Mismatch,
        };

        internal static StyleBoxFlat MakeCardStyle(Color bg, Color border, int borderWidth)
        {
            var box = new StyleBoxFlat { BgColor = bg, BorderColor = border, AntiAliasing = true };
            box.SetCornerRadiusAll(8);
            box.SetBorderWidthAll(borderWidth);
            box.SetContentMarginAll(0f);
            return box;
        }

        internal static readonly StyleBoxFlat HoverCardStyle = MakeCardStyle(HoverBack, Palette.Gold, 2);
        internal static readonly StyleBoxFlat FocusCardStyle = MakeCardStyle(HoverBack, Palette.Gold, 3);
        internal static readonly StyleBoxFlat PressedCardStyle = MakeCardStyle(PressedBack, Palette.Gold, 2);
        internal static readonly StyleBoxFlat NormalCardStyle = MakeCardStyle(MenuStyle.CardBack, MenuStyle.SoftRim, 1);
        internal static readonly StyleBoxFlat SelectedReadyStyle = MakeCardStyle(SelectedBack, Palette.Match, 3);
        internal static readonly StyleBoxFlat SelectedWarnStyle = MakeCardStyle(SelectedBack, Palette.Amber, 3);
    }

    /// <summary>
    /// Focusable building card inside <see cref="BuildCatalogPanel"/>: thumbnail + key/footprint
    /// badges, building name, have/need material cost, and unlock/availability state.
    /// </summary>
    internal partial class BuildCatalogCard : Button
    {
        private readonly BuildThumbControl _thumb;
        private readonly Label _nameLabel;
        private readonly Label _costLabel;
        private readonly Label _stateLabel;

        private string _lastKey = "", _lastFootprint = "", _lastCost = "", _lastState = "";
        private OpResult _lastVerdict = (OpResult)255;
        private bool _lastSelected;

        public RecipeDef Recipe { get; }

        public BuildCatalogCard(RecipeDef recipe, Color categoryColour, float width, float height)
        {
            Recipe = recipe;
            FocusMode = FocusModeEnum.All;
            ClipContents = true;
            CustomMinimumSize = new Vector2(width, height);
            MouseDefaultCursorShape = CursorShape.PointingHand;

            AddThemeStyleboxOverride("normal", BuildCatalogPanel.NormalCardStyle);
            AddThemeStyleboxOverride("hover", BuildCatalogPanel.HoverCardStyle);
            AddThemeStyleboxOverride("pressed", BuildCatalogPanel.PressedCardStyle);
            AddThemeStyleboxOverride("focus", BuildCatalogPanel.FocusCardStyle);

            var pad = new MarginContainer { Name = "Pad", MouseFilter = MouseFilterEnum.Ignore };
            pad.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            pad.AddThemeConstantOverride("margin_left", 6);
            pad.AddThemeConstantOverride("margin_right", 6);
            pad.AddThemeConstantOverride("margin_top", 5);
            pad.AddThemeConstantOverride("margin_bottom", 5);
            AddChild(pad);

            var col = new VBoxContainer { Name = "Col", MouseFilter = MouseFilterEnum.Ignore };
            col.AddThemeConstantOverride("separation", 2);
            pad.AddChild(col);

            _thumb = new BuildThumbControl(recipe.Building, categoryColour)
            {
                Name = "Thumb",
                CustomMinimumSize = new Vector2(width - 12f, 70f),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            col.AddChild(_thumb);

            _nameLabel = Hud.MakeDisplayLabel("Name", 13, HorizontalAlignment.Center);
            _nameLabel.Text = recipe.Building.Name;
            _nameLabel.Modulate = MenuStyle.Cream;
            _nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            _nameLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            col.AddChild(_nameLabel);

            _costLabel = Hud.MakeLabel("Cost", 11, HorizontalAlignment.Center);
            _costLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _costLabel.MaxLinesVisible = 2;
            _costLabel.ClipText = true;
            // Two lines: a three-material cost ("Plank 8/8, Stone 5/5, Iron Ingot 3/3") wraps.
            _costLabel.CustomMinimumSize = new Vector2(width - 14f, 30f);
            _costLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            col.AddChild(_costLabel);

            _stateLabel = Hud.MakeLabel("State", 10, HorizontalAlignment.Center);
            _stateLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _stateLabel.MaxLinesVisible = 2;
            _stateLabel.ClipText = true;
            // Two lines for "Needs blueprint: <name>".
            _stateLabel.CustomMinimumSize = new Vector2(width - 14f, 28f);
            _stateLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            col.AddChild(_stateLabel);
        }

        public void SetThumbnail(ImageTexture texture) => _thumb.SetTexture(texture);

        public void UpdateState(string keyHint, string footprint, string cost, string stateText, OpResult verdict, bool selected)
        {
            if (keyHint == _lastKey && footprint == _lastFootprint && cost == _lastCost
                && stateText == _lastState && verdict == _lastVerdict && selected == _lastSelected)
                return;
            _lastKey = keyHint;
            _lastFootprint = footprint;
            _lastCost = cost;
            _lastState = stateText;
            _lastVerdict = verdict;
            _lastSelected = selected;

            _thumb.SetBadges(keyHint, footprint);
            _costLabel.Text = cost;
            _costLabel.Modulate = verdict == OpResult.MissingMaterials ? new Color("ffd099") : MenuStyle.Cream;
            _stateLabel.Text = stateText;
            _stateLabel.Modulate = BuildCatalogPanel.StateColour(verdict);

            var tone = BuildCatalog.StateTone(verdict);
            Modulate = tone switch
            {
                CatalogStateTone.Ready => Colors.White,
                CatalogStateTone.Missing => new Color(1f, 1f, 1f, 0.86f),
                _ => new Color(1f, 1f, 1f, 0.52f),
            };

            AddThemeStyleboxOverride("normal", selected
                ? (verdict == OpResult.Ok ? BuildCatalogPanel.SelectedReadyStyle : BuildCatalogPanel.SelectedWarnStyle)
                : BuildCatalogPanel.NormalCardStyle);
        }
    }

    /// <summary>
    /// Picture box on a <see cref="BuildCatalogCard"/>: shows the rendered 3D model texture when
    /// ready, or falls back to a category-coloured tile footprint silhouette with a monogram
    /// (headless / before render). Draws only StyleBoxes, rects, textures, and strings (ADR-0018).
    /// </summary>
    internal partial class BuildThumbControl : Control
    {
        private static readonly StyleBoxFlat StageBox = MakeBox(MenuStyle.InsetBack, new Color(MenuStyle.SoftRim, 0.45f), 6, 1);
        private static readonly StyleBoxFlat BadgeBox = MakeBox(new Color(0.06f, 0.08f, 0.12f, 0.88f), new Color(MenuStyle.SoftRim, 0.5f), 4, 1);

        private readonly BuildingDef _def;
        private readonly Color _categoryColour;
        private readonly string _monogram;
        private readonly StyleBoxFlat _tileBox;
        private readonly Label _keyBadge;
        private readonly Label _footprintBadge;
        private ImageTexture? _texture;

        public BuildThumbControl(BuildingDef def, Color categoryColour)
        {
            _def = def;
            _categoryColour = categoryColour;
            _monogram = HudText.Monogram(def.Name);
            _tileBox = MakeBox(new Color(categoryColour, 0.82f), categoryColour.Lightened(0.32f), 4, 1);
            MouseFilter = MouseFilterEnum.Ignore;
            ClipContents = true;

            _keyBadge = AddCornerBadge("KeyBadge", topRight: false);
            _footprintBadge = AddCornerBadge("FootprintBadge", topRight: true);
        }

        public void SetTexture(ImageTexture texture)
        {
            if (ReferenceEquals(_texture, texture)) return;
            _texture = texture;
            QueueRedraw();
        }

        public void SetBadges(string keyHint, string footprint)
        {
            _keyBadge.Text = keyHint;
            _footprintBadge.Text = footprint;
        }

        private Label AddCornerBadge(string name, bool topRight)
        {
            var box = new PanelContainer
            {
                Name = name,
                MouseFilter = MouseFilterEnum.Ignore,
                AnchorTop = 0f,
                AnchorBottom = 0f,
                AnchorLeft = topRight ? 1f : 0f,
                AnchorRight = topRight ? 1f : 0f,
                OffsetTop = 3f,
                OffsetBottom = 3f,
                OffsetLeft = topRight ? -3f : 3f,
                OffsetRight = topRight ? -3f : 3f,
                GrowHorizontal = topRight ? GrowDirection.Begin : GrowDirection.End,
                GrowVertical = GrowDirection.End,
            };
            var style = (StyleBoxFlat)BadgeBox.Duplicate();
            style.ContentMarginLeft = style.ContentMarginRight = 5f;
            style.ContentMarginTop = style.ContentMarginBottom = 1f;
            box.AddThemeStyleboxOverride("panel", style);
            var label = Hud.MakeLabel("Text", 10, HorizontalAlignment.Center);
            label.Modulate = MenuStyle.Cream;
            box.AddChild(label);
            AddChild(box);
            return label;
        }

        public override void _Draw()
        {
            var rect = new Rect2(Vector2.Zero, Size);
            DrawStyleBox(StageBox, rect);

            if (_texture != null)
            {
                float side = Mathf.Min(Size.X - 6f, Size.Y - 4f);
                var dst = new Rect2((Size.X - side) * 0.5f, (Size.Y - side) * 0.5f, side, side);
                DrawTextureRect(_texture, dst, tile: false);
                return;
            }

            // Headless / pre-render fallback: footprint tiles in the category colour + building monogram.
            int cols = Math.Max(1, _def.Width);
            int rows = Math.Max(1, _def.Length);
            float availW = Size.X - 24f;
            float availH = Size.Y - 22f;
            const float gap = 3f;
            float tile = Mathf.Min((availW - (cols - 1) * gap) / cols, (availH - (rows - 1) * gap) / rows);
            tile = Mathf.Clamp(tile, 8f, 34f);
            float gridW = cols * tile + (cols - 1) * gap;
            float gridH = rows * tile + (rows - 1) * gap;
            float startX = (Size.X - gridW) * 0.5f;
            float startY = 14f + (Size.Y - 16f - gridH) * 0.5f;

            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    var cell = new Rect2(startX + c * (tile + gap), startY + r * (tile + gap), tile, tile);
                    DrawStyleBox(_tileBox, cell);
                }
            }

            var font = UiTheme.DisplayFont ?? GetThemeDefaultFont();
            const int fontSize = 18;
            var textSize = font.GetStringSize(_monogram, HorizontalAlignment.Left, -1f, fontSize);
            var baseline = new Vector2((Size.X - textSize.X) * 0.5f, startY + gridH * 0.5f + fontSize * 0.36f);
            DrawStringOutline(font, baseline, _monogram, HorizontalAlignment.Left, -1f, fontSize, 4, new Color(0f, 0f, 0f, 0.85f));
            DrawString(font, baseline, _monogram, HorizontalAlignment.Left, -1f, fontSize, MenuStyle.Cream);
        }

        private static StyleBoxFlat MakeBox(Color bg, Color border, int radius, int borderWidth)
        {
            var box = new StyleBoxFlat { BgColor = bg, BorderColor = border, AntiAliasing = true };
            box.SetCornerRadiusAll(radius);
            box.SetBorderWidthAll(borderWidth);
            return box;
        }
    }
}
