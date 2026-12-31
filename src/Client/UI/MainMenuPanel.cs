using System.Globalization;
using Godot;
using PerformativeMail.Client.InputHandling;
using PerformativeMail.Client.Menu;
using PerformativeMail.Client.Meta;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Sim.Content;

namespace PerformativeMail.Client.UI
{
    /// <summary>
    /// Full-screen Main Menu (doc 09 §2.1): Play (Host Arcade, Join with address validation, Free Play
    /// locked), Profile (display name, rank/stats, unlocked cosmetics), Perks (codex of every perk in
    /// content grouped by rarity, doc 09 §2.14), Settings (shared with Pause Menu), Quit, and the
    /// version + protocol hash in the bottom-right corner. Driven by <see cref="MainMenuController"/>.
    /// </summary>
    public partial class MainMenuPanel : Control
    {
        private static readonly Color PersonalBadgeColour = new Color("7fd1b9");

        private MainMenuController _controller = null!;
        private Label _title = null!;
        private Label _subtitle = null!;
        private Label _version = null!;

        // Home view
        private VBoxContainer _homeView = null!;
        private PanelContainer _statusBox = null!;
        private Label _statusLabel = null!;
        private Label _signedInLabel = null!;

        // Play view
        private VBoxContainer _playView = null!;
        private LineEdit _joinInput = null!;
        private Label _joinError = null!;

        // Profile view
        private VBoxContainer _profileView = null!;
        private LineEdit _nameInput = null!;
        private Label _nameStatus = null!;
        private Label _rankLabel = null!;
        private Label _statsLabel = null!;
        private Panel _uniformSwatch = null!;
        private Label _uniformName = null!;
        private Label _uniformCount = null!;
        private Button _uniformPrev = null!, _uniformNext = null!;
        private Panel _capSwatch = null!;
        private Label _capName = null!;
        private Label _capCount = null!;
        private Button _capPrev = null!, _capNext = null!;
        private Label _cosmeticHint = null!;

        // Perks view
        private VBoxContainer _perksView = null!;
        private ScrollContainer _perksScroll = null!;

        // Settings view (shared with PauseMenuPanel)
        private SettingsPanel _settingsView = null!;

        // Credits view
        private VBoxContainer _creditsView = null!;
        private ScrollContainer _creditsScroll = null!;

        // Connecting view
        private VBoxContainer _connectingView = null!;
        private Label _connectingLabel = null!;

        public void Setup(MainMenuController controller, SettingsTracker settings, bool allowWindowMode = true)
        {
            _controller = controller;
            Name = "MainMenu";
            MouseFilter = MouseFilterEnum.Stop;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

            var backdrop = new SunsetBackdrop { Name = "Backdrop" };
            backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(backdrop);

            var center = new CenterContainer { Name = "Center", MouseFilter = MouseFilterEnum.Ignore };
            center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(center);

            var card = new PanelContainer
            {
                Name = "Card",
                CustomMinimumSize = new Vector2(540f, 0f),
                MouseFilter = MouseFilterEnum.Stop,
            };
            center.AddChild(card);

            var col = new VBoxContainer { Name = "Column" };
            col.AddThemeConstantOverride("separation", 12);
            card.AddChild(col);

            // Brand header
            var eyebrow = Hud.MakeLabel("Eyebrow", 12, HorizontalAlignment.Center);
            eyebrow.Text = "POSTAL SERVICE   ·   FRIENDS CO-OP";
            eyebrow.Modulate = Palette.Amber;
            col.AddChild(eyebrow);

            _title = Hud.MakeDisplayLabel("Title", 34, HorizontalAlignment.Center);
            _title.Text = "PERFORMATIVE MAIL";
            _title.Modulate = MenuStyle.Cream;
            col.AddChild(_title);

            _subtitle = Hud.MakeLabel("Subtitle", 14, HorizontalAlignment.Center);
            _subtitle.Text = "Deliver mail, automate the town, hold off the night raid";
            _subtitle.Modulate = MenuStyle.Muted;
            col.AddChild(_subtitle);

            var stripe = new ColorRect
            {
                Name = "PostalStripe",
                Color = Palette.PostalRed,
                CustomMinimumSize = new Vector2(0f, 3f),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            col.AddChild(stripe);

            BuildHomeView(col);
            BuildPlayView(col);
            BuildProfileView(col);
            BuildPerksView(col);

            _settingsView = new SettingsPanel { Visible = false };
            _settingsView.Setup(settings, _controller.Back, allowWindowMode);
            col.AddChild(_settingsView);

            BuildCreditsView(col);
            BuildConnectingView(col);

            // Bottom-right version + protocol hash (doc 09 §2.1), inside safe margins.
            _version = Hud.MakeLabel("Version", 13, HorizontalAlignment.Right);
            _version.Text = _controller.VersionLine;
            _version.Modulate = MenuStyle.Muted;
            _version.AnchorLeft = 0f;
            _version.AnchorRight = 1f;
            _version.AnchorTop = 1f;
            _version.AnchorBottom = 1f;
            _version.OffsetLeft = Hud.SafeMargin;
            _version.OffsetRight = -Hud.SafeMargin;
            _version.OffsetTop = -Hud.SafeMargin - 22f;
            _version.OffsetBottom = -Hud.SafeMargin + 4f;
            AddChild(_version);

            _controller.StateChanged += Refresh;
            Refresh();
        }

        private void BuildHomeView(VBoxContainer parent)
        {
            _homeView = new VBoxContainer { Name = "HomeView" };
            _homeView.AddThemeConstantOverride("separation", 10);
            parent.AddChild(_homeView);

            _statusBox = MenuStyle.MakeInsetBox("StatusBox", Palette.Amber);
            _statusBox.Visible = false;
            _statusLabel = Hud.MakeLabel("StatusText", 14, HorizontalAlignment.Center);
            _statusLabel.Modulate = Palette.Amber;
            _statusLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _statusLabel.CustomMinimumSize = new Vector2(460f, 0f);
            _statusBox.AddChild(_statusLabel);
            _homeView.AddChild(_statusBox);

            var play = MenuStyle.MakeButton("PlayButton", "Play", MenuButtonTone.Primary, 20, 48f);
            play.Pressed += _controller.OpenPlay;
            _homeView.AddChild(play);

            var profile = MenuStyle.MakeButton("ProfileButton", "Profile", MenuButtonTone.Secondary, 18, 42f);
            profile.Pressed += () =>
            {
                _nameStatus.Visible = false;
                _controller.OpenProfile();
            };
            _homeView.AddChild(profile);

            var perks = MenuStyle.MakeButton("PerksButton", "Perks", MenuButtonTone.Secondary, 18, 42f);
            perks.Pressed += _controller.OpenPerks;
            _homeView.AddChild(perks);

            var settings = MenuStyle.MakeButton("SettingsButton", "Settings", MenuButtonTone.Secondary, 18, 42f);
            settings.Pressed += _controller.OpenSettings;
            _homeView.AddChild(settings);

            var credits = MenuStyle.MakeButton("CreditsButton", "Credits", MenuButtonTone.Secondary, 18, 42f);
            credits.Pressed += _controller.OpenCredits;
            _homeView.AddChild(credits);

            var quit = MenuStyle.MakeButton("QuitButton", "Quit", MenuButtonTone.Danger, 18, 42f);
            quit.Pressed += _controller.RequestQuit;
            _homeView.AddChild(quit);

            _signedInLabel = Hud.MakeLabel("SignedIn", 13, HorizontalAlignment.Center);
            _signedInLabel.Modulate = MenuStyle.Muted;
            _homeView.AddChild(_signedInLabel);
        }

        private void BuildPlayView(VBoxContainer parent)
        {
            _playView = new VBoxContainer { Name = "PlayView", Visible = false };
            _playView.AddThemeConstantOverride("separation", 12);
            parent.AddChild(_playView);

            var heading = Hud.MakeDisplayLabel("PlayHeading", 22, HorizontalAlignment.Center);
            heading.Text = "PLAY";
            heading.Modulate = MenuStyle.Cream;
            _playView.AddChild(heading);

            // Host Arcade card
            var hostBox = MenuStyle.MakeInsetBox("HostBox", Palette.Gold);
            _playView.AddChild(hostBox);
            var hostCol = new VBoxContainer { Name = "HostCol" };
            hostCol.AddThemeConstantOverride("separation", 6);
            hostBox.AddChild(hostCol);

            var hostBtn = MenuStyle.MakeButton("HostArcadeButton", "Host Arcade", MenuButtonTone.Primary, 19, 44f);
            hostBtn.Pressed += _controller.RequestHostArcade;
            hostCol.AddChild(hostBtn);

            var hostDesc = Hud.MakeLabel("HostDesc", 13, HorizontalAlignment.Center);
            hostDesc.Text = "Start a 1-8 player Arcade lobby on UDP port 24565";
            hostDesc.Modulate = MenuStyle.Muted;
            hostCol.AddChild(hostDesc);

            // Join Game card
            var joinBox = MenuStyle.MakeInsetBox("JoinBox");
            _playView.AddChild(joinBox);
            var joinCol = new VBoxContainer { Name = "JoinCol" };
            joinCol.AddThemeConstantOverride("separation", 8);
            joinBox.AddChild(joinCol);

            var joinCaption = Hud.MakeLabel("JoinCaption", 13, HorizontalAlignment.Left);
            joinCaption.Text = "JOIN BY ADDRESS";
            joinCaption.Modulate = Palette.Gold;
            joinCol.AddChild(joinCaption);

            var joinRow = new HBoxContainer { Name = "JoinRow" };
            joinRow.AddThemeConstantOverride("separation", 8);
            joinCol.AddChild(joinRow);

            _joinInput = MenuStyle.MakeLineEdit("JoinAddressInput", "127.0.0.1 or 192.168.1.20:24565", 96);
            _joinInput.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _joinInput.TextSubmitted += text => _controller.TryRequestJoin(text);
            joinRow.AddChild(_joinInput);

            var joinBtn = MenuStyle.MakeButton("JoinButton", "Join", MenuButtonTone.Primary, 16, 38f);
            joinBtn.CustomMinimumSize = new Vector2(104f, 38f);
            joinBtn.Pressed += () => _controller.TryRequestJoin(_joinInput.Text);
            joinRow.AddChild(joinBtn);

            _joinError = Hud.MakeLabel("JoinError", 13, HorizontalAlignment.Left);
            _joinError.Modulate = Palette.Mismatch;
            _joinError.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _joinError.CustomMinimumSize = new Vector2(460f, 0f);
            _joinError.Visible = false;
            joinCol.AddChild(_joinError);

            // Free Play (locked in v1 build, doc 09 §2.1)
            var freeBox = MenuStyle.MakeInsetBox("FreePlayBox", new Color(MenuStyle.SoftRim, 0.45f));
            _playView.AddChild(freeBox);
            var freeCol = new VBoxContainer { Name = "FreeCol" };
            freeCol.AddThemeConstantOverride("separation", 4);
            freeBox.AddChild(freeCol);

            var freeHead = new HBoxContainer { Name = "FreeHead" };
            freeHead.AddThemeConstantOverride("separation", 10);
            freeCol.AddChild(freeHead);

            var freeTitle = Hud.MakeDisplayLabel("FreeTitle", 18, HorizontalAlignment.Left);
            freeTitle.Text = "Free Play";
            freeTitle.Modulate = new Color(MenuStyle.Cream, 0.5f);
            freeTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            freeHead.AddChild(freeTitle);

            freeHead.AddChild(MenuStyle.MakeBadge("LockedBadge", "LOCKED", Palette.Amber, out _));

            var freeDesc = Hud.MakeLabel("FreeDesc", 13, HorizontalAlignment.Left);
            freeDesc.Text = _controller.FreePlayNote + "   ·   Play Arcade mode above";
            freeDesc.Modulate = new Color(MenuStyle.Muted, 0.65f);
            freeCol.AddChild(freeDesc);

            var back = MenuStyle.MakeButton("PlayBackButton", "Back", MenuButtonTone.Secondary, 16, 38f);
            back.Pressed += _controller.Back;
            _playView.AddChild(back);
        }

        private void BuildProfileView(VBoxContainer parent)
        {
            _profileView = new VBoxContainer { Name = "ProfileView", Visible = false };
            _profileView.AddThemeConstantOverride("separation", 10);
            parent.AddChild(_profileView);

            var heading = Hud.MakeDisplayLabel("ProfileHeading", 22, HorizontalAlignment.Center);
            heading.Text = "PROFILE";
            heading.Modulate = MenuStyle.Cream;
            _profileView.AddChild(heading);

            // Display name
            var nameBox = MenuStyle.MakeInsetBox("NameBox");
            _profileView.AddChild(nameBox);
            var nameCol = new VBoxContainer { Name = "NameCol" };
            nameCol.AddThemeConstantOverride("separation", 6);
            nameBox.AddChild(nameCol);

            var nameCap = Hud.MakeLabel("NameCaption", 12, HorizontalAlignment.Left);
            nameCap.Text = "CARRIER NAME";
            nameCap.Modulate = Palette.Gold;
            nameCol.AddChild(nameCap);

            var nameRow = new HBoxContainer { Name = "NameRow" };
            nameRow.AddThemeConstantOverride("separation", 8);
            nameCol.AddChild(nameRow);

            _nameInput = MenuStyle.MakeLineEdit("DisplayNameInput", "Postie", MainMenuController.MaxDisplayNameLength);
            _nameInput.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _nameInput.TextSubmitted += _ => SaveDisplayName();
            nameRow.AddChild(_nameInput);

            var saveName = MenuStyle.MakeButton("SaveNameButton", "Save", MenuButtonTone.Primary, 15, 38f);
            saveName.CustomMinimumSize = new Vector2(92f, 38f);
            saveName.Pressed += SaveDisplayName;
            nameRow.AddChild(saveName);

            _nameStatus = Hud.MakeLabel("NameStatus", 13, HorizontalAlignment.Left);
            _nameStatus.Visible = false;
            nameCol.AddChild(_nameStatus);

            // Rank & stats
            var statsBox = MenuStyle.MakeInsetBox("StatsBox");
            _profileView.AddChild(statsBox);
            var statsCol = new VBoxContainer { Name = "StatsCol" };
            statsCol.AddThemeConstantOverride("separation", 4);
            statsBox.AddChild(statsCol);

            _rankLabel = Hud.MakeDisplayLabel("RankLabel", 17, HorizontalAlignment.Center);
            _rankLabel.Modulate = new Color("c3a6ff");
            statsCol.AddChild(_rankLabel);

            _statsLabel = Hud.MakeLabel("StatsLabel", 14, HorizontalAlignment.Center);
            _statsLabel.Modulate = MenuStyle.Cream;
            statsCol.AddChild(_statsLabel);

            // Cosmetics
            var lookBox = MenuStyle.MakeInsetBox("CosmeticsBox");
            _profileView.AddChild(lookBox);
            var lookCol = new VBoxContainer { Name = "CosmeticsCol" };
            lookCol.AddThemeConstantOverride("separation", 8);
            lookBox.AddChild(lookCol);

            var lookCap = Hud.MakeLabel("LookCaption", 12, HorizontalAlignment.Left);
            lookCap.Text = "COSMETICS";
            lookCap.Modulate = Palette.Gold;
            lookCol.AddChild(lookCap);

            lookCol.AddChild(MakeCosmeticRow("Uniform", CosmeticKind.Uniform, out _uniformSwatch, out _uniformName, out _uniformCount, out _uniformPrev, out _uniformNext));
            lookCol.AddChild(MakeCosmeticRow("Cap", CosmeticKind.Cap, out _capSwatch, out _capName, out _capCount, out _capPrev, out _capNext));

            _cosmeticHint = Hud.MakeLabel("CosmeticHint", 12, HorizontalAlignment.Center);
            _cosmeticHint.Text = "More uniforms and caps unlock from Postal Rank 15 and achievements";
            _cosmeticHint.Modulate = MenuStyle.Muted;
            lookCol.AddChild(_cosmeticHint);

            var back = MenuStyle.MakeButton("ProfileBackButton", "Back", MenuButtonTone.Secondary, 16, 38f);
            back.Pressed += _controller.Back;
            _profileView.AddChild(back);
        }

        private HBoxContainer MakeCosmeticRow(string title, CosmeticKind kind, out Panel swatch, out Label name, out Label count, out Button prev, out Button next)
        {
            var row = new HBoxContainer { Name = title + "Row" };
            row.AddThemeConstantOverride("separation", 8);

            var caption = Hud.MakeLabel("Caption", 15, HorizontalAlignment.Left);
            caption.Text = title;
            caption.CustomMinimumSize = new Vector2(82f, 0f);
            caption.Modulate = MenuStyle.Cream;
            row.AddChild(caption);

            swatch = new Panel { Name = "Swatch", CustomMinimumSize = new Vector2(24f, 24f), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            row.AddChild(swatch);

            name = Hud.MakeLabel("Name", 15, HorizontalAlignment.Left);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.Modulate = MenuStyle.Cream;
            row.AddChild(name);

            count = Hud.MakeLabel("Count", 12, HorizontalAlignment.Right);
            count.Modulate = MenuStyle.Muted;
            row.AddChild(count);

            prev = MenuStyle.MakeButton(title + "Prev", "<", MenuButtonTone.Secondary, 14, 30f);
            prev.CustomMinimumSize = new Vector2(36f, 30f);
            prev.Pressed += () => _controller.CycleCosmetic(kind, -1);
            row.AddChild(prev);

            next = MenuStyle.MakeButton(title + "Next", ">", MenuButtonTone.Secondary, 14, 30f);
            next.CustomMinimumSize = new Vector2(36f, 30f);
            next.Pressed += () => _controller.CycleCosmetic(kind, 1);
            row.AddChild(next);
            return row;
        }

        private void BuildPerksView(VBoxContainer parent)
        {
            _perksView = new VBoxContainer { Name = "PerksView", Visible = false };
            _perksView.AddThemeConstantOverride("separation", 8);
            parent.AddChild(_perksView);

            var heading = Hud.MakeDisplayLabel("PerksHeading", 22, HorizontalAlignment.Center);
            heading.Text = "PERKS";
            heading.Modulate = MenuStyle.Cream;
            _perksView.AddChild(heading);

            var caption = Hud.MakeLabel("PerksCaption", 13, HorizontalAlignment.Center);
            caption.Text = "Every perk in this build, by rarity";
            caption.Modulate = MenuStyle.Muted;
            _perksView.AddChild(caption);

            _perksScroll = new ScrollContainer
            {
                Name = "PerksScroll",
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
                CustomMinimumSize = new Vector2(520f, 400f),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill,
            };
            _perksView.AddChild(_perksScroll);

            var scrollPad = new MarginContainer
            {
                Name = "PerksPad",
                MouseFilter = MouseFilterEnum.Pass,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            scrollPad.AddThemeConstantOverride("margin_left", 2);
            scrollPad.AddThemeConstantOverride("margin_right", 8);
            scrollPad.AddThemeConstantOverride("margin_top", 2);
            scrollPad.AddThemeConstantOverride("margin_bottom", 4);
            _perksScroll.AddChild(scrollPad);

            var list = new VBoxContainer
            {
                Name = "PerksList",
                MouseFilter = MouseFilterEnum.Pass,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            list.AddThemeConstantOverride("separation", 12);
            scrollPad.AddChild(list);

            var groups = _controller.PerkCodexGroups;
            for (int g = 0; g < groups.Count; g++)
            {
                var group = groups[g];
                var rarityColour = Palette.PerkRarity(group.Rarity);

                var groupCol = new VBoxContainer
                {
                    Name = $"PerkGroup_{group.Rarity}",
                    MouseFilter = MouseFilterEnum.Pass,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                };
                groupCol.AddThemeConstantOverride("separation", 6);
                list.AddChild(groupCol);

                var headerRow = new HBoxContainer
                {
                    Name = "Header",
                    MouseFilter = MouseFilterEnum.Pass,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                };
                headerRow.AddThemeConstantOverride("separation", 8);
                groupCol.AddChild(headerRow);

                var accent = new ColorRect
                {
                    Name = "Accent",
                    Color = rarityColour,
                    CustomMinimumSize = new Vector2(4f, 18f),
                    SizeFlagsVertical = SizeFlags.ShrinkCenter,
                    MouseFilter = MouseFilterEnum.Ignore,
                };
                headerRow.AddChild(accent);

                var groupTitle = Hud.MakeDisplayLabel("Title", 16, HorizontalAlignment.Left);
                groupTitle.Text = group.Title.ToUpperInvariant();
                groupTitle.Modulate = rarityColour;
                headerRow.AddChild(groupTitle);

                var groupCount = Hud.MakeLabel("Count", 13, HorizontalAlignment.Right);
                groupCount.Text = PerkCodex.CountText(group.Entries.Count);
                groupCount.Modulate = MenuStyle.Muted;
                groupCount.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                headerRow.AddChild(groupCount);

                for (int e = 0; e < group.Entries.Count; e++)
                {
                    var entry = group.Entries[e];
                    var box = MenuStyle.MakeInsetBox($"PerkEntry_{entry.Id}", rarityColour);
                    box.MouseFilter = MouseFilterEnum.Pass;
                    box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                    groupCol.AddChild(box);

                    var entryCol = new VBoxContainer
                    {
                        Name = "Col",
                        MouseFilter = MouseFilterEnum.Pass,
                        SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    };
                    entryCol.AddThemeConstantOverride("separation", 4);
                    box.AddChild(entryCol);

                    var head = new HBoxContainer
                    {
                        Name = "Head",
                        MouseFilter = MouseFilterEnum.Pass,
                        SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    };
                    head.AddThemeConstantOverride("separation", 8);
                    entryCol.AddChild(head);

                    var nameLabel = Hud.MakeDisplayLabel("Name", 16, HorizontalAlignment.Left);
                    nameLabel.Text = entry.Name;
                    nameLabel.Modulate = rarityColour;
                    nameLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                    nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                    head.AddChild(nameLabel);

                    var scopeColour = entry.Team ? Palette.Amber : PersonalBadgeColour;
                    head.AddChild(MenuStyle.MakeBadge("ScopeBadge", entry.Scope.ToUpperInvariant(), scopeColour, out _));

                    var stacks = Hud.MakeLabel("Stacks", 12, HorizontalAlignment.Right);
                    stacks.Text = PerkCodex.StacksText(entry.MaxStacks);
                    stacks.Modulate = MenuStyle.Muted;
                    head.AddChild(stacks);

                    var desc = Hud.MakeLabel("Description", 14, HorizontalAlignment.Left);
                    desc.Text = entry.Description;
                    desc.Modulate = MenuStyle.Cream;
                    desc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    desc.CustomMinimumSize = new Vector2(420f, 0f);
                    desc.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                    entryCol.AddChild(desc);
                }
            }

            var back = MenuStyle.MakeButton("PerksBackButton", "Back", MenuButtonTone.Secondary, 16, 38f);
            back.Pressed += _controller.Back;
            _perksView.AddChild(back);
        }

        private void BuildCreditsView(VBoxContainer parent)
        {
            _creditsView = new VBoxContainer { Name = "CreditsView", Visible = false };
            _creditsView.AddThemeConstantOverride("separation", 12);
            parent.AddChild(_creditsView);

            var heading = Hud.MakeDisplayLabel("CreditsHeading", 22, HorizontalAlignment.Center);
            heading.Text = "CREDITS";
            heading.Modulate = MenuStyle.Cream;
            _creditsView.AddChild(heading);

            _creditsScroll = new ScrollContainer
            {
                Name = "CreditsScroll",
                CustomMinimumSize = new Vector2(500f, 380f),
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            };
            _creditsView.AddChild(_creditsScroll);
            var list = new VBoxContainer { Name = "CreditsList", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            list.AddThemeConstantOverride("separation", 6);
            _creditsScroll.AddChild(list);

            void Add(string title, string text, int size, Color colour)
            {
                var name = Hud.MakeLabel(title + "Title", 13, HorizontalAlignment.Left);
                name.Text = title;
                name.Modulate = Palette.Gold;
                list.AddChild(name);
                var body = Hud.MakeLabel(title + "Text", size, HorizontalAlignment.Left);
                body.Text = text;
                body.Modulate = colour;
                body.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                body.CustomMinimumSize = new Vector2(470f, 0f);
                list.AddChild(body);
            }
            Add("MUSIC", Credits.Music, 14, MenuStyle.Cream);
            Add("FONTS", Credits.Fonts, 14, MenuStyle.Cream);
            Add("ENGINE", "Godot Engine, godotengine.org (MIT licence)", 14, MenuStyle.Cream);
            Add("SOUNDFONT LICENCE", Credits.MitLicence, 12, MenuStyle.Muted);
            Add("GODOT LICENCE", Engine.GetLicenseText(), 12, MenuStyle.Muted);

            var back = MenuStyle.MakeButton("CreditsBackButton", "Back", MenuButtonTone.Secondary, 16, 38f);
            back.Pressed += _controller.Back;
            _creditsView.AddChild(back);
        }

        private void BuildConnectingView(VBoxContainer parent)
        {
            _connectingView = new VBoxContainer { Name = "ConnectingView", Visible = false };
            _connectingView.AddThemeConstantOverride("separation", 14);
            parent.AddChild(_connectingView);

            var heading = Hud.MakeDisplayLabel("ConnectingHeading", 24, HorizontalAlignment.Center);
            heading.Text = "CONNECTING...";
            heading.Modulate = Palette.Amber;
            _connectingView.AddChild(heading);

            _connectingLabel = Hud.MakeLabel("ConnectingTo", 16, HorizontalAlignment.Center);
            _connectingLabel.Modulate = MenuStyle.Cream;
            _connectingView.AddChild(_connectingLabel);

            var cancel = MenuStyle.MakeButton("CancelConnectButton", "Cancel", MenuButtonTone.Secondary, 16, 40f);
            cancel.Pressed += _controller.CancelConnect;
            _connectingView.AddChild(cancel);
        }

        private void SaveDisplayName()
        {
            if (_controller.TrySetDisplayName(_nameInput.Text, out string? error))
            {
                _nameStatus.Text = _controller.ProfileSaveProblem == null ? "Name saved" : $"Could not save: {_controller.ProfileSaveProblem}";
                _nameStatus.Modulate = _controller.ProfileSaveProblem == null ? Palette.Match : Palette.Mismatch;
            }
            else
            {
                _nameStatus.Text = error ?? "Invalid name";
                _nameStatus.Modulate = Palette.Mismatch;
            }
            _nameStatus.Visible = true;
        }

        /// <summary>Allows the screenshot driver to populate the Join field for clear visual capture.</summary>
        public void SetJoinPreviewText(string text)
        {
            _joinInput.Text = text;
            _controller.JoinInput = text;
        }

        public void Refresh()
        {
            if (_controller == null) return;
            var view = _controller.View;
            bool openingPerks = !_perksView.Visible && view == MainMenuView.Perks;
            _subtitle.Visible = view == MainMenuView.Home;
            _title.AddThemeFontSizeOverride("font_size", view == MainMenuView.Home ? 34 : 24);

            _homeView.Visible = view == MainMenuView.Home;
            _playView.Visible = view == MainMenuView.Play;
            _profileView.Visible = view == MainMenuView.Profile;
            _perksView.Visible = view == MainMenuView.Perks;
            _settingsView.Visible = view == MainMenuView.Settings;
            if (!_creditsView.Visible && view == MainMenuView.Credits) _creditsScroll.ScrollVertical = 0;
            _creditsView.Visible = view == MainMenuView.Credits;
            _connectingView.Visible = view == MainMenuView.Connecting;
            if (openingPerks) _perksScroll.ScrollVertical = 0;

            _statusBox.Visible = !string.IsNullOrEmpty(_controller.StatusNotice);
            if (_statusBox.Visible) _statusLabel.Text = _controller.StatusNotice!;
            _signedInLabel.Text = $"Carrier: {_controller.Profile.DisplayName}   ·   Postal Rank {_controller.Rank}";

            if (view == MainMenuView.Play)
            {
                if (_joinInput.Text != _controller.JoinInput && !_joinInput.HasFocus())
                    _joinInput.Text = _controller.JoinInput;
                _joinError.Visible = !string.IsNullOrEmpty(_controller.JoinError);
                if (_joinError.Visible) _joinError.Text = _controller.JoinError!;
            }
            else if (view == MainMenuView.Profile)
            {
                if (!_nameInput.HasFocus()) _nameInput.Text = _controller.Profile.DisplayName;
                _rankLabel.Text = _controller.RankLine;
                _statsLabel.Text = _controller.StatsLine;
                UpdateCosmetic(_controller.CurrentUniform, _controller.OpenUniformCount, _controller.Content.Uniforms.Count, _uniformSwatch, _uniformName, _uniformCount, _uniformPrev, _uniformNext, Palette.PlayerColour(0));
                UpdateCosmetic(_controller.CurrentCap, _controller.OpenCapCount, _controller.Content.Caps.Count, _capSwatch, _capName, _capCount, _capPrev, _capNext, Palette.PlayerColour(0).Darkened(0.25f));
                _cosmeticHint.Visible = _controller.OpenUniformCount <= 1 && _controller.OpenCapCount <= 1;
            }
            else if (view == MainMenuView.Settings)
            {
                _settingsView.RefreshFromTracker();
            }
            else if (view == MainMenuView.Connecting)
            {
                _connectingLabel.Text = $"Connecting to {_controller.ConnectingTo}...";
            }
        }

        private static void UpdateCosmetic(CosmeticDef worn, int openCount, int totalCount, Panel swatch, Label name, Label count, Button prev, Button next, Color defaultColour)
        {
            name.Text = worn.Name;
            count.Text = string.Create(CultureInfo.InvariantCulture, $"{openCount}/{totalCount}");
            bool canCycle = openCount > 1;
            prev.Disabled = !canCycle;
            next.Disabled = !canCycle;
            var colour = worn.Colour.Length > 0 ? new Color(worn.Colour) : defaultColour;
            var box = new StyleBoxFlat { BgColor = colour, BorderColor = MenuStyle.TanRim, AntiAliasing = true };
            box.SetCornerRadiusAll(5);
            box.SetBorderWidthAll(2);
            swatch.AddThemeStyleboxOverride("panel", box);
        }

        public override void _UnhandledInput(InputEvent ev)
        {
            if (!Visible || _controller == null) return;
            if (ev.IsActionPressed(InputActions.Pause))
            {
                _controller.HandleEscape();
                GetViewport()?.SetInputAsHandled();
            }
        }

        public override void _ExitTree()
        {
            if (_controller != null) _controller.StateChanged -= Refresh;
        }

        /// <summary>Warm golden-hour sunset sky matching the concept video's dusk palette (no textures, no DrawLine).</summary>
        private sealed partial class SunsetBackdrop : Control
        {
            private static readonly Color[] SkyStops =
            {
                new Color("221833"),
                new Color("47274c"),
                new Color("7c3c55"),
                new Color("b95d4c"),
                new Color("df8f55"),
                new Color("f0b76d"),
            };

            public SunsetBackdrop()
            {
                MouseFilter = MouseFilterEnum.Ignore;
            }

            public override void _Draw()
            {
                var size = Size;
                if (size.X <= 0f || size.Y <= 0f) return;
                const int bands = 120;
                float bandH = size.Y / bands;
                for (int i = 0; i < bands; i++)
                {
                    float t = i / (float)(bands - 1);
                    float scaled = t * (SkyStops.Length - 1);
                    int idx = Mathf.Clamp(Mathf.FloorToInt(scaled), 0, SkyStops.Length - 2);
                    Color c = SkyStops[idx].Lerp(SkyStops[idx + 1], scaled - idx);
                    DrawRect(new Rect2(0f, i * bandH, size.X, bandH + 1f), c);
                }
                // Warm low sunset disc & smooth radial glow behind the horizon.
                var sun = new Vector2(size.X * 0.79f, size.Y * 0.69f);
                const int glowSteps = 14;
                for (int i = glowSteps; i >= 1; i--)
                {
                    float f = i / (float)glowSteps;
                    float radius = size.Y * (0.06f + 0.22f * f * f);
                    float alpha = 0.032f * (1f - f * 0.85f);
                    DrawCircle(sun, radius, new Color(1f, 0.86f, 0.56f, alpha));
                }
                DrawCircle(sun, size.Y * 0.052f, new Color(1f, 0.95f, 0.80f, 0.72f));

                // Ground band & subtle dusk horizon silhouette at the bottom.
                float horizon = size.Y * 0.82f;
                DrawRect(new Rect2(0f, horizon - 14f, size.X, 16f), new Color(0.24f, 0.14f, 0.13f, 0.72f));
                DrawRect(new Rect2(0f, horizon, size.X, size.Y - horizon), new Color(0.14f, 0.09f, 0.08f, 0.96f));
            }
        }
    }
}
