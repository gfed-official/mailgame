using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using PerformativeMail.Client.Meta;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Client.UI
{
    /// <summary>
    /// The HUD (doc 09 §2.4) in the layout of the concept video: the shift, the clock, the gold and the
    /// quota small in the top left corner (design choice 168), the hint centred on the top row, health and
    /// stamina at the bottom left, the hotbar in the middle with the loot cards over it, the trackers
    /// (the raid, the Post Office, perks, the Lobby's plates) at the bottom right, a ring for a crosshair. Every string comes from <see cref="HudText"/>.
    /// </summary>
    public partial class Hud : Control
    {
        private const double AmberSeconds = 60.0;
        private const double RedSeconds = 15.0;
        /// <summary>
        /// Nothing sits closer to the screen edge than this: a window's title bar, rounded corners
        /// or a TV's overscan can eat the outermost pixels.
        /// </summary>
        public const float SafeMargin = 28f;
        /// <summary>Width of every bottom-right / top-right tracker plate (44 px horizontal label insets -> 316 px text area).</summary>
        public const float TrackerWidth = 360f;
        private static readonly Color QuotaColour = new Color("f0a020");
        private static readonly Color HealthColour = new Color("e5484d");
        private static readonly Color BagColour = new Color("c98a4b");
        private static readonly Color PerkColour = new Color("e58fd0");

        public string PhaseText => _phase.Text;
        public string QuotaText => _quota.Text;
        public string WalletText => _wallet.Text;
        /// <summary>Whether the top-left gold readout is visible (hidden in Free-for-All).</summary>
        public bool WalletVisible => _wallet.Visible;
        public string PromptText => _card.Text;
        /// <summary>The line over the hotbar: what is in the hand.</summary>
        public string HeldText => _held.Visible ? _held.Text : "";
        /// <summary>Where the held stack's name (or Build mode's keys) stands on screen.</summary>
        public Rect2 HeldRect => _held.GetGlobalRect();
        /// <summary>How wide the held line's words are drawn (the label itself is as wide as the screen, its words in the middle).</summary>
        public float HeldTextWidth => _held.GetThemeFont("font").GetStringSize(_held.Text, HorizontalAlignment.Left, -1, _held.GetThemeFontSize("font_size")).X;
        /// <summary>The lowest point of the event feed's lines on screen.</summary>
        public float FeedBottom => _feedLines[_feedLines.Length - 1].GetGlobalRect().End.Y;
        /// <summary>Where the feed's shown lines have their words on screen.</summary>
        public IEnumerable<Rect2> FeedWordRects
        {
            get
            {
                foreach (var line in _feedLines)
                {
                    if (!line.Visible || line.Text.Length == 0 || line.SelfModulate.A <= 0.05f) continue;
                    var at = line.GetGlobalRect();
                    yield return new Rect2(at.Position, new Vector2(TextWidth(line), at.Size.Y));
                }
            }
        }
        /// <summary>The top of the event feed's first line.</summary>
        public float FeedTop => _feedLines[0].GetGlobalRect().Position.Y;
        /// <summary>Visible non-empty event-feed lines currently drawn on screen, newline-separated.</summary>
        public string FeedText
        {
            get
            {
                _feedTextSb.Clear();
                for (int i = 0; i < _feedLines.Length; i++)
                {
                    var line = _feedLines[i];
                    if (!line.Visible || line.Text.Length == 0 || line.SelfModulate.A <= 0.05f) continue;
                    if (_feedTextSb.Length > 0) _feedTextSb.Append('\n');
                    _feedTextSb.Append(line.Text);
                }
                return _feedTextSb.ToString();
            }
        }
        /// <summary>True while the map is up: the interact prompt keeps off it.</summary>
        public Func<bool>? MapOpen;
        /// <summary>Where the map is drawn while it is up: kept clear of world labels like the HUD's panels.</summary>
        public Func<Rect2>? MapArea;
        public string HintText => _hint.Text;
        /// <summary>The playtest's note in the top left corner ("Playtest: the shift clock is stopped · [G] ends the shift").</summary>
        public string PlaytestTagText => _playtestTag.Visible ? _playtestTag.Text : "";
        /// <summary>The big PAUSED line while a solo run is paused, else empty.</summary>
        public string PausedText => _paused.Visible ? _paused.Text : "";
        /// <summary>The Postal Rank line (between runs, except Free-for-All Results), else empty.</summary>
        public string RankText => _rank.Visible ? _rank.Text : "";
        /// <summary>Whether the bottom-right Postal Rank tracker is visible (hidden during runs and on Free-for-All Results).</summary>
        public bool RankVisible => _rank.Visible;
        /// <summary>The line across the view: the raid warning, or the countdown while down; else empty.</summary>
        public string BannerText => _banner.Visible ? _banner.Text : "";
        /// <summary>The number beside the health bar.</summary>
        public string HealthText => _hp.Text;
        /// <summary>How full the health and stamina bars are drawn, 0..1.</summary>
        public float HealthShown => _healthBar.Value;
        /// <summary>The raid's tracker row while there is a raid, else empty.</summary>
        public string RaidText => _raid.Visible ? _raid.Text : "";
        public string PostOfficeText => _postOffice.Visible ? _postOffice.Text : "";
        /// <summary>The Post Office row's HP bar, 0..1; below 0 while it has none.</summary>
        public float PostOfficeBar => ((TrackerRow)_postOffice.GetParent()).Bar;
        /// <summary>The words of every tracker row shown at the bottom right.</summary>
        public IEnumerable<string> TrackerTexts => _trackerRows.OfType<TrackerRow>().Where(r => r.Visible && r.Line.Visible && r.Line.Text.Length > 0).Select(r => r.Line.Text);
        /// <summary>The tracker row of the local player's own bag while it lies in the world, else empty.</summary>
        public string BagText => _bag.Visible ? _bag.Text : "";
        /// <summary>What the hammer and the cannon are bound to, while there is something to hit; else empty.</summary>
        public string WeaponsText => _weapons.Visible ? _weapons.Text : "";
        /// <summary>The cards of what was just picked up.</summary>
        public LootPanel Loot => _loot;
        /// <summary>The local player's profile; without one the HUD shows no rank.</summary>
        public ProfileTracker? Profile;
        /// <summary>The onboarding tips (doc 09 §6); without them the hint's line shows none.</summary>
        public TipTracker? Tips;
        /// <summary>The Lobby's "How to play" card is asked for (the help key); it shows while the run is in the Lobby.</summary>
        public bool HowToPlayOpen;
        /// <summary>True while the Free-for-All scoreboard key (Tab) is held in FFA match phases (Prep / Delivery).</summary>
        public bool ScoreboardHeld;
        /// <summary>The onboarding tip on the hint's line this frame, else empty.</summary>
        public string TipText { get; private set; } = "";
        /// <summary>The lines of the Payday summary / Results panel while it is shown, else empty.</summary>
        public string OverlayText => _overlay.Visible ? _overlayText : "";
        /// <summary>The text of the summary card's primary close/continue button while visible, else empty.</summary>
        public string OverlayCloseButtonText => _overlay.Visible && _overlayCloseButton != null && _overlayCloseButton.Visible ? _overlayCloseButton.Text : "";
        public Control Overlay => _overlay;
        /// <summary>HUD toast state for perk pickups and ineligible-pickup notices (doc 09 §2.10).</summary>
        public PerkToast PerkToast { get; } = new PerkToast();
        /// <summary>Headline of the perk pickup toast while it is visible, else empty.</summary>
        public string PerkToastText => _perkToastPanel.Visible ? _perkToastHeadline.Text : "";
        /// <summary>Description line of the perk pickup toast while visible, else empty.</summary>
        public string PerkToastDetail => _perkToastPanel.Visible && _perkToastDetail.Visible ? _perkToastDetail.Text : "";
        public Control PerkToastPanel => _perkToastPanel;
        /// <summary>The loading screen of the Generating phase.</summary>
        public GeneratingPanel Generating => _generating;
        /// <summary>Whose the mouse is; without it the HUD says nothing about a mouse let go.</summary>
        public MouseCapture? Mouse;
        /// <summary>The line that says the mouse was let go and how to take it back; empty while the view has it, a panel is open or the run is paused.</summary>
        public string MouseText => _mouseNote.Visible ? _mouseNote.Text : "";
        /// <summary>The inventory screen: while it is open no world label is drawn on it.</summary>
        public Control? Panel;
        /// <summary>The pause menu overlay: while it is open world labels, crosshair and duplicate PAUSED text wait.</summary>
        public PauseMenuPanel? PausePanel;
        /// <summary>The Build catalog overlay (doc 09 §2.7): while it is open world labels and crosshair wait.</summary>
        public BuildCatalogPanel? BuildCatalog;
        /// <summary>The Perk choice chooser overlay (ML-50 part 1): while it is open world labels and crosshair wait.</summary>
        public PerkChooserPanel? PerkChooser;
        /// <summary>The corner minimap widget (bp_watch): while visible, world labels, edge markers and narrow-screen hints keep clear of it.</summary>
        public Control? MiniMap;
        /// <summary>The Build catalog hint near the recipe bar while shown, else empty.</summary>
        public string BuildCatalogHintText => _catalogHint != null && _catalogHint.Visible ? _catalogHint.Text : "";
        /// <summary>The tracker row of the run's perks once there are any, else empty.</summary>
        public string PerksText => _perks.Visible ? _perks.Text : "";
        /// <summary>The tick (Match) or cross (Mismatch) drawn beside the prompt right now; Neutral when there is none.</summary>
        public PromptTone PromptMark => _mark.Tone;
        /// <summary>How far the bar under a held prompt is filled right now; 0 when it is not shown.</summary>
        public float HoldShown => _hold.Visible ? (float)_hold.Value : 0f;
        /// <summary>Build mode; without it the HUD shows none.</summary>
        public BuildController? Build;
        /// <summary>The recipes on the bar where the hotbar is while Build mode is up, one a line; else empty.</summary>
        public string RecipeBarText => _recipeBar.Visible ? string.Join("\n", RecipeCards()) : "";
        /// <summary>The bar of recipes, for the smoke's "nothing on anything else" check.</summary>
        public Control RecipeBar => _recipeBar;
        /// <summary>The key of the bar that is selected, -1 while the bar is down.</summary>
        public int RecipeShown { get; private set; } = -1;

        private IEnumerable<string> RecipeCards()
        {
            foreach (var child in _recipeBar.GetChildren())
                if (child is Label label) yield return label.Text;
        }

        /// <summary>The lines along the edges, for the smoke's "nothing is clipped" check.</summary>
        public Control[] TopRow => new Control[] { _phase, _quota, _wallet, _rank };
        /// <summary>The top left group from the top down, as far as it is shown: the shift's line, clock bar, gold, quota line and bar. No two of them may touch (nit 14).</summary>
        public Control[] TopStack => new Control[] { _phase, _timeBar, _wallet, _quota, _quotaBar }.Where(c => c.Visible).ToArray();
        /// <summary>The shift's line on the top plate.</summary>
        public Control PhaseLine => _phase;
        public Control TopPlate => _topPlate;
        /// <summary>The faces the prompt and the shift's line are drawn in, for the smoke's check of the theme.</summary>
        public (Font Body, Font Display) Faces => (_card.BodyFont, _phase.GetThemeFont("font"));

        /// <summary>
        /// Where no world label may be drawn (nit 14): the top plate and the hint under it, the
        /// perk toast, and the banner while it says something. Not the ring in the middle: the
        /// address of the mailbox being looked at stands right over it. And every panel that is
        /// up: the Payday summary and the Results, the inventory screen.
        /// </summary>
        public IReadOnlyList<ScreenBox> KeepClear()
        {
            _keepClear.Clear();
            var top = _topPlate.GetGlobalRect();
            _keepClear.Add(new ScreenBox(top.Position.X, 0f, top.End.X, top.End.Y));
            // The hint as wide as its words too ("Playtest: the shift clock is stopped · [G] ends the shift").
            if (_hint.Visible && _hint.Text.Length > 0) AddClear(_hint, Mathf.Max(HintClearWidth, TextWidth(_hint) + 2f * BannerClearMargin));
            // As wide as its words, at least: "PROTECTED in the yard   ·   until you leave it …" is wider
            // than the raid's banner, and the under-attack marker stood on its ends (the 0e940bc playtest).
            if (_banner.Visible) AddClear(_banner, Mathf.Max(BannerClearWidth, BannerTextWidth + 2f * BannerClearMargin));
            if (_playtestTag.Visible)
            {
                var tag = _playtestTag.GetGlobalRect();
                _keepClear.Add(new ScreenBox(tag.Position.X, tag.Position.Y, tag.Position.X + TextWidth(_playtestTag) + 8f, tag.End.Y));
            }
            // The feed's lines while they say something: an edge marker stood on them (the Local Knowledge marker at the left edge).
            for (int i = 0; i < _feedLines.Length; i++)
            {
                var line = _feedLines[i];
                if (!line.Visible || line.Text.Length == 0 || line.SelfModulate.A <= 0.05f) continue;
                var at = line.GetGlobalRect();
                _keepClear.Add(new ScreenBox(at.Position.X, at.Position.Y, at.Position.X + TextWidth(line), at.End.Y));
            }
            AddPanel(_perkToastPanel);
            AddPanel(_generating);
            AddPanel(_overlay);
            AddPanel(Panel);
            AddPanel(BuildCatalog);
            if (PerkChooser != null && PerkChooser.Visible) AddPanel(PerkChooser.CardPanel);
            AddPanel(MiniMap);
            if (PausePanel != null && PausePanel.Visible) AddPanel(PausePanel.Card);
            if (MapOpen?.Invoke() == true && MapArea != null)
            {
                var map = MapArea();
                _keepClear.Add(new ScreenBox(map.Position.X, map.Position.Y, map.End.X, map.End.Y));
            }
            return _keepClear;
        }

        private void AddPanel(Control? panel)
        {
            if (panel == null || !panel.Visible) return;
            var rect = panel.GetGlobalRect();
            _keepClear.Add(new ScreenBox(rect.Position.X, rect.Position.Y, rect.End.X, rect.End.Y));
        }

        /// <summary>A centred line of text keeps <paramref name="width"/> of its row clear, not the whole row it is laid out in.</summary>
        private void AddClear(Control line, float width)
        {
            var rect = line.GetGlobalRect();
            _keepClear.Add(ScreenBox.Around(rect.GetCenter().X, rect.GetCenter().Y, width, rect.Size.Y));
        }

        /// <summary>
        /// The prompt stays on the screen: a long card ("MAILBOX · … · WRONG ADDRESS" over "Deliver Cursed 1
        /// Postcard for …") is drawn smaller, down to 12 px, until its widest line fits beside the mark (the
        /// 0e940bc playtest's line ran off the right edge at 1280×720).
        /// </summary>
        private void FitPrompt()
        {
            // Out of the tree (the Results → Lobby rebuild) there is no viewport to fit to: next frame.
            if (!IsInsideTree()) return;
            _card.Fit(GetViewportRect().Size.X - 2f * SafeMargin - _mark.CustomMinimumSize.X - 10f - 2f * 6f);
        }

        /// <summary>Where the prompt's words are drawn on screen, for the smoke's "on the screen" check.</summary>
        /// Worked out from the card's size for its text rather than read from its laid-out rect, which lags a frame
        /// behind a change of text: the row centres the mark, a gap and the card as one, from the row's top.
        public Rect2 PromptTextRect
        {
            get
            {
                if (!IsInsideTree() || _card.Text.Length == 0 || !_promptRow.Visible) return new Rect2();
                var size = _card.GetCombinedMinimumSize();
                float lead = _mark.CustomMinimumSize.X + 10f;
                var row = _promptRow.GetGlobalRect();
                float x = row.GetCenter().X - (lead + size.X) * 0.5f + lead;
                return new Rect2(x, row.Position.Y, size);
            }
        }

        /// <summary>Where the hold bar stands (shown or not), under the crosshair.</summary>
        public Rect2 HoldBarRect => _hold.GetGlobalRect();

        /// <summary>The prompt card's keycaps, top row first ("E", "HOLD E", "F").</summary>
        public IEnumerable<string> PromptKeycaps => _card.Keycaps;

        private const float HintClearWidth = 560f, BannerClearWidth = 640f, BannerClearMargin = 24f;

        /// <summary>Where the banner's words are drawn on screen (centred on its line).</summary>
        public Rect2 BannerTextRect
        {
            get
            {
                var rect = _banner.GetGlobalRect();
                float w = BannerTextWidth;
                return new Rect2(rect.GetCenter().X - w * 0.5f, rect.Position.Y, w, rect.Size.Y);
            }
        }

        /// <summary>The top of the banner's own line, where it stands with nothing to dodge, px.</summary>
        public float BannerHome => _bannerTop;
        /// <summary>Where the playtest's tag's words are drawn under the plate (left-aligned).</summary>
        public Rect2 PlaytestTagRect
        {
            get
            {
                var rect = _playtestTag.GetGlobalRect();
                return new Rect2(rect.Position, new Vector2(TextWidth(_playtestTag), rect.Size.Y));
            }
        }

        /// <summary>How wide the banner's words are drawn, px.</summary>
        public float BannerTextWidth => TextWidth(_banner);

        private static float TextWidth(Label line) =>
            line.GetThemeFont("font").GetStringSize(line.Text, HorizontalAlignment.Left, -1, line.GetThemeFontSize("font_size")).X;
        private readonly List<ScreenBox> _keepClear = new List<ScreenBox>();
        private Panel _topPlate = null!;

        private ClientRuntime _client = null!;
        private InteractionController _interaction = null!;
        private EventFeed _feed = null!;

        private Label _postOffice = null!;
        private Label _earnPop = null!;
        private Label _phase = null!, _quota = null!, _wallet = null!, _rank = null!, _raid = null!, _bag = null!, _perks = null!, _event = null!;
        /// <summary>The live run events' tracker row (doc 10 §6), else empty.</summary>
        public string EventTrackerText => _event.Visible ? _event.Text : "";
        /// <summary>The Lobby's plates (doc 09 §2.2): the world and its seed, the kit, the host's keys for them.</summary>
        private Label _look = null!;
        /// <summary>The look's Lobby line (doc 10 §8), else empty.</summary>
        public string LookText => _look.Visible ? _look.Text : "";
        /// <summary>The cosmetics picked in the Lobby; without them the Lobby shows no look line.</summary>
        public Looks? Looks;
        private Label _world = null!, _kit = null!, _worldKeys = null!, _stamps = null!, _stampPick = null!, _modeKeys = null!;
        /// <summary>The Lobby's Postage Stamps plate (doc 01 §6).</summary>
        public string StampsText => _stamps.Visible ? _stamps.Text : "";
        public string WorldText => _world.Visible ? _world.Text : "";
        public string KitText => _kit.Visible ? _kit.Text : "";
        public string WorldKeysText => _worldKeys.Visible ? _worldKeys.Text : "";
        /// <summary>The host's pointer among the Postage Stamps in the Lobby ("[T] Rush Hour ×1.1 · [Y] on"); empty when hidden.</summary>
        public string StampPickText => _stampPick.Visible ? _stampPick.Text : "";
        public string ModeKeysText => _modeKeys.Visible ? _modeKeys.Text : "";
        private PanelContainer _perkToastPanel = null!;
        private StyleBoxFlat _perkToastBox = null!;
        private Label _perkToastHeadline = null!, _perkToastDetail = null!;
        private int _perkToastRevision = -1;
        private GeneratingPanel _generating = null!;
        private MeterBar _repairBar = null!;
        /// <summary>The Repair Hammer's target bar under the crosshair: -1 while it is down, else what it shows.</summary>
        public float RepairBarValue => _repairBar.Visible ? _repairBar.Value : -1f;
        private PromptCard _card = null!;
        private RingCrosshair _crosshair = null!;
        /// <summary>The ring in the middle of the view is drawn (not while the Payday / Results card is up).</summary>
        public bool CrosshairShown => _crosshair.Visible;
        /// <summary>The prompt's row is drawn: false while no spot clear of the open panel is left for it.</summary>
        public bool PromptShown => _promptRow.Visible;
        /// <summary>The lowest of the corner's plate and the hint's line, whether or not the hint waits under a panel: what the inventory screen keeps under.</summary>
        public float HintLineBottom => Mathf.Max(_topPlate.GetGlobalRect().End.Y, _hint.Text.Length > 0 ? _hint.GetGlobalRect().End.Y : 0f);
        /// <summary>The top of the hotbar at the screen's foot.</summary>
        public float HotbarTop => _hotbar.GetGlobalRect().Position.Y;
        /// <summary>The lowest of the corner's plate and the hint while it says something: what the map, the banner and the prompt keep under.</summary>
        public float HintBottom => Mathf.Max(Mathf.Max(_topPlate.GetGlobalRect().End.Y, _hint.Visible && _hint.Text.Length > 0 ? _hint.GetGlobalRect().End.Y : 0f),
            // The 24cbd0a playtest's N17: the playtest's tag under the plate is kept clear as the plate is.
            _playtestTag.Visible ? _playtestTag.GetGlobalRect().End.Y : 0f);
        private HBoxContainer _promptRow = null!;
        private Label _playtestTag = null!;
        private Label _held = null!, _hint = null!, _paused = null!, _mouseNote = null!, _banner = null!, _hp = null!, _weapons = null!;
        private MeterBar _quotaBar = null!, _timeBar = null!, _healthBar = null!, _staminaBar = null!;
        private ColorRect _hurt = null!;
        private LootPanel _loot = null!;
        private PanelContainer _overlay = null!;
        private VBoxContainer _overlayLines = null!;
        private object? _overlaySource;
        private bool _overlayIsHost, _overlayShopServes;
        private RunMode _overlayMode;
        private RunPhase _overlayPhase;
        private bool _overlaySuddenDeath;
        private EntityId _overlayLocalId;
        private int _overlayFfaKillsRev = -1;
        private int _overlayFfaPlayerCount = -1;
        private ulong _overlayFfaPlayersHash;
        private readonly List<string> _scoreboardLines = new List<string>();
        private readonly List<(ClientPlayer Player, int Kills)> _scoreboardScratch = new List<(ClientPlayer Player, int Kills)>();
        private readonly StringBuilder _overlaySb = new StringBuilder(256);
        private readonly StringBuilder _feedTextSb = new StringBuilder(256);
        private Button? _overlayCloseButton;
        private string _overlayText = "";
        private bool _phaseCacheValid;
        private RunMode _phaseCacheMode;
        private RunPhase _phaseCachePhase;
        private byte _phaseCacheShift;
        private RunOutcome _phaseCacheOutcome;
        private bool _phaseCacheSuddenDeath, _phaseCacheHasClock, _phaseCacheClockStopped;
        private int _phaseCacheClockSec, _phaseCacheFfaKills, _phaseCacheFfaLimit, _phaseCacheBestShift;
        private float _phaseCacheFitWidth;
        private Font? _phaseFitFont;
        private readonly Func<int, float> _measurePhaseWidth;
        private bool _walletCacheValid;
        private RunMode _walletCacheMode;
        private int _walletCacheAmount;
        private bool _rankCacheValid, _rankCacheHasProfile;
        private RunMode _rankCacheMode;
        private RunPhase _rankCachePhase;
        private int _rankCacheXp;
        private ContentDb? _rankCacheContent;
        private bool _downCacheValid, _downCacheDead;
        private RunMode _downCacheMode;
        private int _downCacheSec;
        private string _downCacheText = "";
        private bool _protCacheValid, _protCacheActive, _protCacheAtPark;
        private RunMode _protCacheMode;
        private int _protCacheSec;
        private string _protCacheText = "";
        private string _postOfficeCache = "";
        private bool _clockSuddenDeath;

        public Hud()
        {
            _measurePhaseWidth = size => _phaseFitFont!.GetStringSize(_phase.Text, HorizontalAlignment.Left, -1, size).X;
        }
        private ProgressBar _hold = null!;
        private MatchMark _mark = null!;
        private GridView _hotbar = null!;
        /// <summary>The font the hotbar draws its stacks in (the smoke checks the mail tags fit).</summary>
        public Font HotbarFont => _hotbar.GetThemeDefaultFont();
        private HFlowContainer _recipeBar = null!;
        private Label _catalogHint = null!;
        private const float RecipeBarHalfWidth = 280f, RecipeBarHeight = 94f;
        /// <summary>A recipe card's width: half the bar, less the gap between two.</summary>
        public const float RecipeCardWidth = RecipeBarHalfWidth - RecipeCardGap * 0.5f;
        private const float RecipeCardGap = 18f;
        /// <summary>How far the feed goes up while Build mode is up, for the recipe bar's fifth row and the keys line over it.</summary>
        private const float FeedLiftBuilding = 36f;
        private readonly Label[] _feedLines = new Label[EventFeed.VisibleRows];
        private int _feedRevision = -1;
        private RunPhase _clockPhase;
        private int _clockShift;
        private double _clockTotal;
        private uint _hurtTick;
        private float _hurtFlash;

        public void Setup(ClientRuntime client, InteractionController interaction, EventFeed feed)
        {
            _client = client;
            _interaction = interaction;
            _feed = feed;
            Name = "Hud";
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

            const float m = SafeMargin;

            // Being hit reddens the whole view for a moment; being down keeps it dim.
            _hurt = new ColorRect { Name = "Hurt", Color = new Color(0.75f, 0.04f, 0.04f, 0f), MouseFilter = MouseFilterEnum.Ignore };
            _hurt.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            AddChild(_hurt);

            // Top left (Evan, 2026-11-27; design choice 168): the shift and its phase and the time left, the clock's
            // thin bar, the team's gold, what the shift has earned of its quota with its bar, small, on a plate of their
            // own so that the world behind cannot be read into them (nit 14).
            _topPlate = new Panel { Name = "TopPlate", MouseFilter = MouseFilterEnum.Ignore };
            var plate = new StyleBoxFlat { BgColor = new Color(0.06f, 0.1f, 0.16f, 0.6f), AntiAliasing = true };
            plate.SetCornerRadiusAll(8);
            _topPlate.AddThemeStyleboxOverride("panel", plate);
            AddChild(_topPlate);
            _phase = AddCornerLabel("Phase", TopCorner.PhaseSize, TopCorner.Phase, display: true);
            _timeBar = AddBar("TimeBar", 0f, 0f, m, m + TopCorner.Clock.Top, m + TopCorner.Width, m + TopCorner.Clock.Bottom, Colors.White);
            _wallet = AddCornerLabel("Wallet", TopCorner.WalletSize, TopCorner.Wallet, display: true);
            // "+17 g" beside the number for a moment after it changes.
            _earnPop = AddLabel("EarnPop", TopCorner.EarnPopSize, 0f, 0f, m, m, m + 140f, m + 22f, HorizontalAlignment.Left, display: true);
            _earnPop.Visible = false;
            _quota = AddCornerLabel("Quota", TopCorner.QuotaSize, TopCorner.Quota);
            _quotaBar = AddBar("QuotaBar", 0f, 0f, m, m + TopCorner.QuotaBar.Top, m + TopCorner.Width, m + TopCorner.QuotaBar.Bottom, QuotaColour);

            // What the run waits for and what the "go" key does, centred on the top row beside the plate.
            _hint = AddLabel("Hint", TopCorner.HintSize, 0.5f, 0f, -520f, 0f, 520f, 0f, HorizontalAlignment.Center);
            _hint.Modulate = Palette.Amber;
            // Under the corner's plate.
            _playtestTag = AddLabel("PlaytestTag", 13, 0f, 0f, m, 0f, m + 420f, 0f, HorizontalAlignment.Left);
            _playtestTag.Modulate = Palette.Amber;
            _playtestTag.Visible = false;

            // The raid warning and the countdown while down: across the view, above the crosshair.
            _banner = AddLabel("Banner", 28, 0.5f, 0.25f, -520f, -20f, 520f, 20f, HorizontalAlignment.Center, display: true);
            _banner.Visible = false;

            _bossBar = new BossBar();
            AddChild(_bossBar);

            // Below the crosshair, clear of the Payday / Results panel a pause can sit on top of.
            _paused = AddLabel("Paused", 44, 0.5f, 0.6f, -300f, -32f, 300f, 32f, HorizontalAlignment.Center, display: true);
            _paused.Text = HudText.PausedTitle;
            _paused.Visible = false;
            // Where PAUSED stands in a solo run: with others in the run Esc only lets the mouse go, and the screen has to say so.
            _mouseNote = AddLabel("MouseNote", 20, 0.5f, 0.6f, -400f, -16f, 400f, 16f, HorizontalAlignment.Center);
            _mouseNote.Text = HudText.MouseReleased;
            _mouseNote.Modulate = Palette.Amber;
            _mouseNote.Visible = false;

            // Payday summary / run results: a panel that sizes itself to its lines, upper middle of the screen.
            _overlay = new PanelContainer
            {
                Name = "Overlay",
                Visible = false,
                MouseFilter = MouseFilterEnum.Ignore,
                AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.2f, AnchorBottom = 0.2f,
                GrowHorizontal = GrowDirection.Both,
                GrowVertical = GrowDirection.End,
            };
            // Its plate is the theme's PanelContainer panel (content/ui/theme.tres).
            _overlayLines = new VBoxContainer { Name = "Lines", MouseFilter = MouseFilterEnum.Ignore };
            _overlayLines.AddThemeConstantOverride("separation", 6);
            _overlay.AddChild(_overlayLines);
            AddChild(_overlay);

            // Perk pickup / refusal toast (doc 09 §2.10): top-centre, below the hint row and clear of banners and overlays.
            _perkToastBox = new StyleBoxFlat
            {
                BgColor = new Color(0.08f, 0.13f, 0.21f, 0.94f),
                BorderColor = Palette.PerkRarity(Sim.Perks.PerkRarity.Common),
                ShadowSize = 8,
                AntiAliasing = true,
            };
            _perkToastBox.SetCornerRadiusAll(8);
            _perkToastBox.SetBorderWidthAll(2);
            _perkToastBox.BorderWidthLeft = 5;
            _perkToastBox.ContentMarginLeft = _perkToastBox.ContentMarginRight = 16f;
            _perkToastBox.ContentMarginTop = _perkToastBox.ContentMarginBottom = 7f;
            _perkToastPanel = new PanelContainer
            {
                Name = "PerkToast",
                Visible = false,
                MouseFilter = MouseFilterEnum.Ignore,
                ZIndex = 2,
                AnchorLeft = 0.5f,
                AnchorRight = 0.5f,
                AnchorTop = 0f,
                AnchorBottom = 0f,
                GrowHorizontal = GrowDirection.Both,
                GrowVertical = GrowDirection.End,
            };
            _perkToastPanel.AddThemeStyleboxOverride("panel", _perkToastBox);
            var toastCol = new VBoxContainer { Name = "Lines", MouseFilter = MouseFilterEnum.Ignore };
            toastCol.AddThemeConstantOverride("separation", 2);
            _perkToastHeadline = MakeDisplayLabel("Headline", 18, HorizontalAlignment.Center);
            _perkToastDetail = MakeLabel("Detail", 14, HorizontalAlignment.Center);
            _perkToastDetail.Modulate = CardTitle;
            toastCol.AddChild(_perkToastHeadline);
            toastCol.AddChild(_perkToastDetail);
            _perkToastPanel.AddChild(toastCol);
            AddChild(_perkToastPanel);

            // The panels hang from under the corner's plate and the hint.
            _topLayout = -1;
            LayoutTop(quota: true, hintLow: false);
            _generating = new GeneratingPanel();
            AddChild(_generating);

            // First person: the ring marks the exact point the interact ray leaves from.
            var crosshair = _crosshair = new RingCrosshair
            {
                Name = "Crosshair",
                AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
                OffsetLeft = -12f, OffsetRight = 12f, OffsetTop = -12f, OffsetBottom = 12f,
            };
            AddChild(crosshair);

            // The prompt line: the match mark, then the text, centred as one.
            var promptRow = _promptRow = new HBoxContainer
            {
                Name = "PromptRow",
                Alignment = BoxContainer.AlignmentMode.Center,
                MouseFilter = MouseFilterEnum.Ignore,
                // Under the hold bar, which stands right under the crosshair: a card of three rows ends clear of the
                // loot cards over the hotbar at 1280×720 (UI polish plan item 5).
                AnchorLeft = 0f, AnchorRight = 1f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
                OffsetLeft = m, OffsetRight = -m, OffsetTop = PromptRowTop, OffsetBottom = PromptRowTop + PromptRowHeight,
            };
            promptRow.AddThemeConstantOverride("separation", 10);
            AddChild(promptRow);
            _mark = new MatchMark { Name = "Mark", CustomMinimumSize = new Vector2(30f, 30f), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            promptRow.AddChild(_mark);
            _card = new PromptCard();
            promptRow.AddChild(_card);
            _hold = new ProgressBar
            {
                Name = "Hold",
                MinValue = 0.0,
                MaxValue = 1.0,
                Step = 0.0,
                ShowPercentage = false,
                Visible = false,
                MouseFilter = MouseFilterEnum.Ignore,
                AnchorLeft = 0.5f,
                AnchorRight = 0.5f,
                AnchorTop = 0.5f,
                AnchorBottom = 0.5f,
                OffsetLeft = -130f,
                OffsetRight = 130f,
                OffsetTop = 22f,
                OffsetBottom = 34f,
            };
            AddChild(_hold);
            // Doc 09 §3 "Repair hammer shows a target health bar": under the crosshair, where the hold
            // bar stands (no hold goes with the hammer). The bar over the construct itself stands above
            // a first-person view this close (the 0e940bc playtest saw it in no shot).
            _repairBar = AddBar("RepairTarget", 0.5f, 0.5f, -130f, 22f, 130f, 32f, HealthColour);
            _repairBar.Visible = false;

            // Bottom left: health in red with its number, stamina in five blocks; the feed above them.
            _healthBar = AddBar("Health", 0f, 1f, m, -m - 40f, m + 180f, -m - 28f, HealthColour);
            _hp = AddLabel("HealthNumber", 14, 0f, 1f, m + 188f, -m - 46f, m + 260f, -m - 22f, HorizontalAlignment.Left, display: true);
            _staminaBar = AddBar("Stamina", 0f, 1f, m, -m - 16f, m + 180f, -m - 4f, Colors.White);
            _staminaBar.Segments = 5;
            _weapons = AddLabel("Weapons", 14, 0f, 1f, m, -m - 74f, m + 560f, -m - 50f, HorizontalAlignment.Left);
            _weapons.Visible = false;
            for (int i = 0; i < _feedLines.Length; i++)
            {
                float top = -m - 82f - (_feedLines.Length - i) * 24f;
                _feedLines[i] = AddLabel($"Feed{i}", 15, 0f, 1f, m, top, 620f, top + 24f, HorizontalAlignment.Left);
            }

            // Bottom right: the trackers, one plate a line, from the bottom up.
            // (The gold and the quota are on the top plate, UI polish plan item 3.)
            // Between runs the rank is the bottom row.
            // Only what is urgent (UI polish plan item 4; ref Valheim, Peak): the shift's tallies are on the
            // inventory screen's head and the Payday card, the Post Office only when hurt, the raid only in one.
            _rank = AddTracker("Rank", 0, new Color("c3a6ff"));
            _perks = AddTracker("Perks", 0, PerkColour);
            _event = AddTracker("RunEvent", 0, Palette.Gold);
            _raid = AddTracker("Raid", 1, HealthColour);
            _bag = AddTracker("Bag", 2, BagColour);
            _postOffice = AddTracker("PostOffice", 3, new Color("e5383b"));
            // In the Lobby, where the shift's plates are empty.
            _world = AddTracker("World", 1, new Color("7fd1b9"));
            _kit = AddTracker("Kit", 2, new Color("f4a261"));
            _look = AddTracker("Look", 2, new Color("e9765e"));
            _worldKeys = AddTracker("WorldKeys", 3, new Color("b8c4d0"));
            _stamps = AddTracker("Stamps", 4, Palette.Cursed);
            _stampPick = AddTracker("StampPick", 5, Palette.Cursed);
            _modeKeys = AddTracker("ModeKeys", 6, new Color("b8c4d0"));

            _hotbar = new GridView { Name = "Hotbar", ShowSlotNumbers = true, HotbarStyle = true, MouseFilter = MouseFilterEnum.Ignore };
            // The Slingshot's shots left as a badge on it (UI polish plan item 8).
            _hotbar.Badge = stack =>
            {
                var world = client.World;
                if (world == null || stack.Kind != StackKind.Item) return "";
                var def = world.Content.Items[stack.DefIndex];
                if (def.Shoots && def.Ammo != null)
                    return SlingRules.Shots(def, client.SlingLoaded, world.Hotbar, world.Inventory, world.ActiveBackpack, world.LocalStat(Stat.AmmoEfficiency, 1f)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (def.Weapon is { Ammo: not null } w)
                    return WeaponRules.Shots(w, client.WeaponLoaded(def), world.Hotbar, world.Inventory, world.ActiveBackpack, world.LocalStat(Stat.AmmoEfficiency, 1f)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                return "";
            };
            _hotbar.Setup(client, world => world.Hotbar);
            float half = _hotbar.CustomMinimumSize.X * 0.5f;
            _hotbar.AnchorLeft = _hotbar.AnchorRight = 0.5f;
            _hotbar.AnchorTop = _hotbar.AnchorBottom = 1f;
            _hotbar.OffsetLeft = -half;
            _hotbar.OffsetRight = half;
            _hotbar.OffsetTop = -GridView.Cell - m;
            _hotbar.OffsetBottom = -m;
            AddChild(_hotbar);

            _held = AddLabel("Held", 16, 0f, 1f, 0f, -GridView.Cell - m - 30f, 0f, -GridView.Cell - m - 4f, HorizontalAlignment.Center);
            _held.AnchorRight = 1f;

            // Build mode's recipes (doc 09 §2.7), a card each, where the hotbar is (the hands are on
            // the tools of building then), in as many rows as they take, clear of the feed and the trackers.
            _recipeBar = new HFlowContainer
            {
                Name = "RecipeBar",
                Alignment = FlowContainer.AlignmentMode.Center,
                MouseFilter = MouseFilterEnum.Ignore,
                Visible = false,
            };
            _recipeBar.AddThemeConstantOverride("h_separation", (int)RecipeCardGap);
            _recipeBar.AddThemeConstantOverride("v_separation", 1);
            // Five rows of the small font fit between the feed (lifted while building) and the bottom edge, the keys over them.
            Place(_recipeBar, 0.5f, 1f, -RecipeBarHalfWidth, -m - RecipeBarHeight, RecipeBarHalfWidth, -m);
            AddChild(_recipeBar);

            _catalogHint = AddLabel("BuildCatalogHint", 12, 0.5f, 1f, -RecipeBarHalfWidth, -m + 2f, RecipeBarHalfWidth, -m + 20f, HorizontalAlignment.Center);
            _catalogHint.Text = HudText.BuildCatalogBarHint;
            _catalogHint.Modulate = new Color(Palette.Amber, 0.9f);
            _catalogHint.Visible = false;

            // What was just picked up takes the place of the held stack's name for a few seconds.
            _loot = new LootPanel { Lift = m + GridView.Cell + 10f };
            AddChild(_loot);
            client.EventReceived += OnLootEvent;

            Refresh();
        }

        private void OnLootEvent(SimEvent ev)
        {
            if (_client.World == null) return;
            _loot.Cards.OnEvent(_client.World, ev);
            PerkToast.OnEvent(_client.World, ev);
        }

        /// <summary>A HUD let go (the world replaced in the Lobby) hears no more of the client.</summary>
        public override void _ExitTree()
        {
            if (_client != null) _client.EventReceived -= OnLootEvent;
        }

        public override void _Process(double delta)
        {
            PerkToast.Update(delta);
            Refresh();
            StepEarnPop((float)delta);
            StepOverlay((float)delta);
            _heldAge += (float)delta;
            _held.SelfModulate = new Color(1f, 1f, 1f, HeldAlpha);
            var world = _client?.World;
            if (world == null || !world.HasLocal) return;
            _hurtFlash = Mathf.MoveToward(_hurtFlash, 0f, (float)delta * 2.5f);
            float dim = world.Local.Dead ? 0.3f : 0f;
            _hurt.Color = new Color(_hurt.Color, Mathf.Max(dim, _hurtFlash * 0.38f));
        }

        /// <summary>Pulls the current state into the widgets; also called by the smoke before it reads them.</summary>
        public void Refresh()
        {
            var world = _client?.World;
            if (world == null || !world.HasLocal) return;
            var global = world.Global;
            bool between = global.Phase == RunPhase.Lobby || global.Phase == RunPhase.Generating || global.Phase == RunPhase.Results;
            bool isFfa = RunModes.IsFfa(global.Mode);
            bool wideFfa = isFfa && global.Phase == RunPhase.Delivery;
            float cornerWidth = wideFfa ? TopCorner.FfaMatchWidth : TopCorner.Width;
            double left = world.PhaseSecondsLeft;
            int clockSec = world.PhaseHasClock ? (int)Math.Ceiling(Math.Max(0.0, left)) : -1;
            int bestShift = Profile?.Profile.BestShift ?? 0;
            int ffaKills = isFfa ? world.LocalFfaKills : 0;
            int ffaLimit = isFfa ? RunModes.FfaKillLimit(world.Content) : 0;

            if (!_phaseCacheValid
                || _phaseCacheMode != global.Mode
                || _phaseCachePhase != global.Phase
                || _phaseCacheShift != global.Shift
                || _phaseCacheOutcome != global.Outcome
                || _phaseCacheSuddenDeath != global.SuddenDeath
                || _phaseCacheHasClock != world.PhaseHasClock
                || _phaseCacheClockStopped != world.ClockStopped
                || _phaseCacheClockSec != clockSec
                || _phaseCacheFfaKills != ffaKills
                || _phaseCacheFfaLimit != ffaLimit
                || _phaseCacheBestShift != bestShift
                || _phaseCacheFitWidth != cornerWidth)
            {
                _phaseCacheValid = true;
                _phaseCacheMode = global.Mode;
                _phaseCachePhase = global.Phase;
                _phaseCacheShift = global.Shift;
                _phaseCacheOutcome = global.Outcome;
                _phaseCacheSuddenDeath = global.SuddenDeath;
                _phaseCacheHasClock = world.PhaseHasClock;
                _phaseCacheClockStopped = world.ClockStopped;
                _phaseCacheClockSec = clockSec;
                _phaseCacheFfaKills = ffaKills;
                _phaseCacheFfaLimit = ffaLimit;
                _phaseCacheBestShift = bestShift;
                _phaseCacheFitWidth = cornerWidth;
                _phase.Text = HudText.ShiftAndPhase(world, bestShift);
                if (_phase.GetThemeFont("font") is { } phaseFont)
                {
                    _phaseFitFont = phaseFont;
                    int fit = TopCorner.PhaseFit(_measurePhaseWidth, cornerWidth);
                    _phase.AddThemeFontSizeOverride("font_size", fit);
                }
            }
            bool timed = global.Phase == RunPhase.Delivery;
            var urgency = timed && left < RedSeconds ? Palette.Mismatch
                : timed && (left < AmberSeconds || global.SuddenDeath) ? Palette.Amber
                : Colors.White;
            _phase.Modulate = urgency;
            // The clock as a bar: full when the phase began (or when this client first saw it, or when sudden death begins).
            if (global.Phase != _clockPhase || global.Shift != _clockShift || global.SuddenDeath != _clockSuddenDeath)
            {
                _clockPhase = global.Phase;
                _clockShift = global.Shift;
                _clockSuddenDeath = global.SuddenDeath;
                _clockTotal = 0.0;
            }
            if (left > _clockTotal) _clockTotal = left;
            _timeBar.Visible = world.PhaseHasClock;
            _timeBar.Value = _clockTotal > 0.0 ? (float)(left / _clockTotal) : 0f;
            _timeBar.Fill = urgency;
            bool showWallet = RunModes.HasMailEconomy(global.Mode);
            bool showQuota = !between && showWallet;
            _quota.Visible = showQuota;
            _quotaBar.Visible = showQuota;
            _quotaBar.Value = global.Quota > 0 ? global.ShiftEarnings / (float)global.Quota : 0f;
            _quotaBar.Fill = global.ShiftEarnings >= global.Quota && global.Phase != RunPhase.Prep ? Palette.Match : QuotaColour;

            _quota.Text = HudText.Quota(global);
            _quota.Modulate = global.ShiftEarnings >= global.Quota ? Palette.Match : Colors.White;
            _wallet.Visible = showWallet;
            if (!_walletCacheValid || _walletCacheMode != global.Mode || _walletCacheAmount != global.Wallet)
            {
                _walletCacheValid = true;
                _walletCacheMode = global.Mode;
                _walletCacheAmount = global.Wallet;
                _wallet.Text = HudText.Wallet(global);
            }
            _wallet.Modulate = global.Wallet < 0 ? Palette.Mismatch : Palette.Gold;
            if (!showWallet) _earnPop.Visible = false;
            NoteWallet(global.Wallet, between || !showWallet);
            bool hasProfile = Profile != null;
            int rankXp = hasProfile ? Profile!.Profile.RankXp : -1;
            if (!_rankCacheValid
                || _rankCacheHasProfile != hasProfile
                || _rankCacheXp != rankXp
                || _rankCacheMode != global.Mode
                || _rankCachePhase != global.Phase
                || !ReferenceEquals(_rankCacheContent, world.Content))
            {
                _rankCacheValid = true;
                _rankCacheHasProfile = hasProfile;
                _rankCacheXp = rankXp;
                _rankCacheMode = global.Mode;
                _rankCachePhase = global.Phase;
                _rankCacheContent = world.Content;
                string rankText = HudText.RankTracker(world, Profile?.Profile);
                if (_rank.Text != rankText) _rank.Text = rankText;
            }
            _rank.Visible = _rank.Text.Length > 0;
            bool lobby = global.Phase == RunPhase.Lobby;
            _world.Visible = _kit.Visible = _stamps.Visible = lobby;
            _look.Visible = lobby && Looks != null;
            if (_look.Visible) _look.Text = HudText.LookTracker(world.Content, Looks!);
            _worldKeys.Visible = _stampPick.Visible = _modeKeys.Visible = lobby && world.IsHost;
            if (lobby)
            {
                _world.Text = HudText.WorldTracker(world);
                _kit.Text = HudText.KitTracker(world);
                _worldKeys.Text = HudText.WorldKeys;
                _stamps.Text = HudText.StampsTracker(world);
                if (_client != null) _stampPick.Text = HudText.StampPick(world, _client.StampCursor, _client.StampTierOpen);
                _modeKeys.Text = HudText.ModeKeys(world);
            }
            _perks.Text = HudText.PerkTracker(world);
            _perks.Visible = _perks.Text.Length > 0;
            _event.Text = HudText.EventTracker(world);
            _event.Visible = _event.Text.Length > 0;
            _raid.Text = HudText.RaidTracker(world);
            _raid.Visible = _raid.Text.Length > 0;
            _bag.Text = HudText.BagTracker(world);
            _bag.Visible = _bag.Text.Length > 0;
            string poText = HudText.PostOfficeTracker(world);
            if (_postOfficeCache != poText)
            {
                _postOfficeCache = poText;
                _postOffice.Text = poText;
            }
            _postOffice.Visible = poText.Length > 0;
            var poRow = (TrackerRow)_postOffice.GetParent();
            poRow.Bar = _postOffice.Visible && world.PostOfficeMaxHp > 0 ? Mathf.Clamp(world.PostOfficeHp / (float)world.PostOfficeMaxHp, 0f, 1f) : -1f;
            poRow.Pulse = _postOffice.Visible && poText.EndsWith(HudText.UnderAttackTag, StringComparison.Ordinal);
            foreach (var row in _trackerRows) row.Visible = !world.ShopOpen;
            // The card's lines first, so that its first frame is dodged too (PROGRESS §5h's known first frame).
            RefreshOverlay(world);
            if (_exitVotes != null) _exitVotes.Text = HudText.ExitVotes(world);
            _bossBar.Refresh(world, hidden: _overlay.Visible || (Panel != null && Panel.Visible) || MapOpen?.Invoke() == true, (float)GetProcessDeltaTime());
            bool pauseMenuUp = PausePanel != null && PausePanel.Visible;
            bool catalogUp = BuildCatalog != null && BuildCatalog.Visible;
            bool chooserUp = PerkChooser != null && PerkChooser.Visible;
            // The e5be644 playtest's N3: the ring stood on the card's words.
            // The 24cbd0a playtest's N19: nor on the map. Nor over the pause menu, Build catalog, or Perk chooser.
            _crosshair.Visible = !_overlay.Visible && !pauseMenuUp && !catalogUp && !chooserUp && MapOpen?.Invoke() != true;
            var panel = PanelBox();
            LayoutTrackers(panel);
            HideTrackersUnderMap();
            // A lost host freezes the world where it stood (doc 06 §5); the banner says why nothing moves.
            bool lost = _client!.State == ClientState.Disconnected;
            string hint = lost ? HudText.HostLostHint : HudText.PhaseHint(world);
            // A playtest's note is a small tag in the top left corner, not a line competing with the banners (UI polish plan item 9).
            bool playtest = !lost && HudText.IsPlaytestHint(world);
            _hint.Text = playtest ? "" : hint;
            // Doc 09 §6: a first run's tip stands where the hint does, while the run has nothing else to say there.
            string? tip = lost || _hint.Text.Length > 0 ? null : Tips?.Current;
            TipText = tip != null ? HudText.Tip(world, tip) : "";
            if (TipText.Length > 0) _hint.Text = TipText;
            // The e5be644 playtest's N11: the shop's head stands where the hint does; under it, the hint waits.
            _hint.Visible = !(panel is { } covering && _hint.Text.Length > 0 && TextBox(_hint).Overlaps(covering));
            FitHint(cornerWidth);
            LayoutTop(quota: showQuota, hintLow: _hintLow, tag: playtest, wallet: showWallet, clock: world.PhaseHasClock, wideFfa: wideFfa);
            _playtestTag.Text = playtest ? hint : "";
            _playtestTag.Visible = playtest;
            _paused.Visible = (world.Paused || lost) && !pauseMenuUp;
            _paused.Text = lost ? HudText.HostLostTitle : HudText.PausedTitle;
            _mouseNote.Visible = Mouse != null && Mouse.Released && !Mouse.PanelOpen && !_paused.Visible;
            _generating.Refresh(world);

            // Health, stamina, and what the fight asks of the player.
            _healthBar.Value = world.LocalMaxHp > 0f ? world.LocalHp / world.LocalMaxHp : 0f;
            _hp.Text = HudText.Health(world.LocalHp);
            _staminaBar.Value = world.Local.Stamina;
            _staminaBar.Fill = world.Local.Winded ? Palette.Amber : Colors.White;
            if (world.LocalHurtTick != _hurtTick)
            {
                _hurtTick = world.LocalHurtTick;
                _hurtFlash = 1f;
            }
            bool dead = world.Local.Dead;
            int downSec = dead ? (int)Math.Ceiling(world.RespawnSecondsLeft) : -1;
            if (!_downCacheValid || _downCacheDead != dead || _downCacheMode != global.Mode || _downCacheSec != downSec)
            {
                _downCacheValid = true;
                _downCacheDead = dead;
                _downCacheMode = global.Mode;
                _downCacheSec = downSec;
                _downCacheText = HudText.Down(world);
            }
            string down = _downCacheText;
            bool prot = world.LocalProtected;
            int protSec = prot ? (int)Math.Ceiling(world.ProtectedSecondsLeft) : -1;
            bool atPark = world.LocalAtPark;
            if (!_protCacheValid || _protCacheActive != prot || _protCacheMode != global.Mode || _protCacheSec != protSec || _protCacheAtPark != atPark)
            {
                _protCacheValid = true;
                _protCacheActive = prot;
                _protCacheMode = global.Mode;
                _protCacheSec = protSec;
                _protCacheAtPark = atPark;
                _protCacheText = HudText.Protected(world);
            }
            string safe = _protCacheText;
            // An exit boss's news, over the raid's own line (doc 05 §3.5).
            string bossLine = HudText.BossBanner(world);
            string raidLine = bossLine.Length > 0 ? bossLine : HudText.RaidBanner(world);
            // Doc 10 §6: a run event's name for a few seconds as it begins, under everything more urgent.
            string eventLine = HudText.RunEventBanner(world);
            _banner.Text = down.Length > 0 ? down : safe.Length > 0 ? safe : raidLine.Length > 0 ? raidLine : eventLine;
            // The Payday and Results panel stands where the banner does; the tracker still says the raiders flee.
            _banner.Visible = _banner.Text.Length > 0 && !Overlay.Visible;
            _bannerWanted = _banner.Visible;
            _banner.Modulate = down.Length > 0 ? Palette.Mismatch : safe.Length > 0 ? Palette.Match : raidLine.Length == 0 || (bossLine.Length > 0 && world.Global.Exit == ExitState.Open) ? Palette.Gold : bossLine.Length > 0 ? Palette.Mismatch : world.Raid == RaidState.Warning ? Palette.Mismatch : Palette.Amber;
            RefreshPerkToast(pauseMenuUp);
            var manned = world.LocalTurret;
            var mender = RepairRules.Hammer(world.Content, world.Hotbar, _client!.Input.HeldSlot);
            var sling = SlingRules.Held(world.Content, world.Hotbar, _client.Input.HeldSlot);
            var weapon = WeaponRules.Held(world.Content, world.Hotbar, _client.Input.HeldSlot);
            _weapons.Visible = !world.Local.Dead && (world.Raid != RaidState.None || world.Enemies.Count > 0 || manned != null || mender != null || sling != null || weapon != null);
            if (_weapons.Visible)
                _weapons.Text = manned != null ? HudText.TurretWeapons(manned.Def)
                    : mender != null ? HudText.RepairWeapons(mender, _client.CannonAmmo)
                    : sling != null ? HudText.SlingWeapons(_client.SlingShots, _client.CannonAmmo)
                    : weapon != null ? HudText.HeldWeapon(weapon, _client.WeaponShots(weapon), _client.LocalBoomerangOut, _client.CannonAmmo)
                    : HudText.Weapons(_client.CannonAmmo);

            var prompt = _interaction.Prompt;
            bool building = Build != null && Build.Active;
            float holdProgress = prompt.HoldProgress;
            PromptTone tone;
            string text;
            // In Build mode the line is the ghost's, but a panel that is open still says how to close it.
            bool closing = prompt.Kind == InteractKind.CloseChest || prompt.Kind == InteractKind.CloseIntake || prompt.Kind == InteractKind.CloseBag || prompt.Kind == InteractKind.CloseShop;
            if (building && !closing)
            {
                var ghost = Build!.Ghost;
                text = HudText.BuildPrompt(world, ghost, out tone);
                holdProgress = ghost.HoldProgress;
            }
            // Nothing to interact with (or a closed counter): the Repair Hammer's line at what is hurt before it (doc 05 §4, doc 09 §3 "a target health bar").
            else text = HudText.FocusPrompt(world, prompt, _client.Input.HeldSlot, out tone);
            if (MapOpen?.Invoke() == true)
            {
                text = "";
                tone = PromptTone.Neutral;
                holdProgress = 0f;
            }
            _card.SetText(text);
            FitPrompt();
            DodgePrompt(panel);
            DodgeBanner(panel);
            _card.SetTone(tone == PromptTone.Match ? Palette.Match : tone == PromptTone.Mismatch ? Palette.Mismatch : Colors.White);
            _mark.Tone = text.Length > 0 ? tone : PromptTone.Neutral;
            float mendHealth = building || MapOpen?.Invoke() == true ? -1f : HudText.RepairTargetHealth(world, _client!.Input.HeldSlot);
            _repairBar.Visible = mendHealth >= 0f && holdProgress <= 0f && panel == null;
            if (_repairBar.Visible) _repairBar.Value = mendHealth;
            _hold.Visible = holdProgress > 0f;
            _hold.Value = holdProgress;
            RefreshRecipeBar(world, building);

            int slot = _client!.Input.HeldSlot;
            _hotbar.SelectedColumn = slot;
            var held = slot > 0 ? world.Hotbar.EntryAt(slot, 0) : null;
            _held.Text = held == null ? "" : HudText.Held(world, held.Stack);
            var heldDest = held != null && held.Stack.Kind == StackKind.Mail ? world.Map.FindDestination(held.Stack.Address) : null;
            _held.Modulate = heldDest != null ? Palette.HouseColour(heldDest.Variant).Lightened(0.35f) : Colors.White;
            _held.Visible = !_loot.Cards.Visible;
            // Over the hotbar, or over the recipe bar's rows while Build mode is up.
            float m = SafeMargin;
            // The 16e094f playtest: the red "Postal Inspector…" line ran into a tall prompt card; the card's words win.
            ScreenBox? promptBox = null;
            if (IsInsideTree() && _promptRow.Visible && _card.Text.Length > 0)
            {
                var words = PromptTextRect;
                promptBox = new ScreenBox(words.Position.X - _mark.CustomMinimumSize.X - 10f, words.Position.Y - 2f, words.End.X, words.End.Y + 2f);
            }
            float buildShift = building ? RecipeBarShift() : 0f;
            _held.AnchorLeft = building ? 0.5f : 0f;
            _held.AnchorRight = building ? 0.5f : 1f;
            _held.OffsetLeft = building ? -RecipeBarHalfWidth + buildShift : 0f;
            _held.OffsetRight = building ? RecipeBarHalfWidth + buildShift : 0f;
            _held.OffsetTop = building ? -m - RecipeBarHeight - 24f : -GridView.Cell - m - 30f;
            for (int i = 0; i < _feedLines.Length; i++)
            {
                float top = -m - 82f - (_feedLines.Length - i) * 24f - (building ? FeedLiftBuilding : 0f);
                _feedLines[i].OffsetTop = top;
                _feedLines[i].OffsetBottom = top + 24f;
                // Lifted over the recipe bar's rows, the oldest line would run into the prompt: it waits.
                // Nor is a line drawn against an open panel (the e5be644 playtest's N8: old lines on the shop's foot).
                _feedLines[i].Visible = !(building && i == 0) && !(panel is { } over && FeedBox(i, top).Overlaps(over))
                    && !(promptBox is { } card && FeedBox(i, top).Overlaps(card));
            }
            _held.OffsetBottom = building ? -m - RecipeBarHeight : -GridView.Cell - m - 4f;
            if (building)
            {
                _held.Text = HudText.BuildKeys;
                _held.Modulate = Palette.Amber;
                _held.Visible = true;
            }
            // UI polish plan item 8 (ref Valheim): the name of what is in the hand shows for a moment after a switch, then fades.
            string heldKey = building ? "" : $"{slot}|{_held.Text}";
            if (heldKey != _heldKey)
            {
                _heldKey = heldKey;
                _heldAge = 0f;
            }
            // The keys of Build mode fit over the recipe bar, clear of the trackers beside it.
            _held.AddThemeFontSizeOverride("font_size", building ? 14 : 16);

            if (_feedRevision != _feed.Revision)
            {
                _feedRevision = _feed.Revision;
                // Newest line at the bottom.
                int offset = _feedLines.Length - _feed.Entries.Count;
                for (int i = 0; i < _feedLines.Length; i++)
                {
                    var entry = i >= offset ? _feed.Entries[i - offset] : null;
                    _feedLines[i].Text = entry?.Text ?? "";
                    // Only bad news is red; good news is green (UI polish plan item 9).
                    _feedLines[i].Modulate = entry == null ? Colors.White : entry.Bad ? Palette.Mismatch : entry.Good ? FeedGood : Colors.White;
                }
            }
            // The last second and a half of a line's six, it fades.
            int first = _feedLines.Length - _feed.Entries.Count;
            for (int i = 0; i < _feedLines.Length; i++)
            {
                var entry = i >= first ? _feed.Entries[i - first] : null;
                float alpha = entry == null ? 1f : Mathf.Clamp((float)((EventFeed.EntrySeconds - entry.Age) / FeedFadeSeconds), 0f, 1f);
                _feedLines[i].SelfModulate = new Color(1f, 1f, 1f, alpha);
            }
        }

        /// <summary>Shifts the Build recipe bar left on narrow (e.g. 1280 px) viewports so it stays clear of the widened right-hand trackers.</summary>
        private float RecipeBarShift() => IsInsideTree()
            ? Mathf.Min(0f, GetViewportRect().Size.X * 0.5f - SafeMargin - TrackerWidth - 8f - RecipeBarHalfWidth)
            : 0f;

        /// <summary>The recipe cards while Build mode is up: the selected one green, one the pockets cannot pay for red.</summary>
        private void RefreshRecipeBar(ClientWorld world, bool building)
        {
            _recipeBar.Visible = building;
            _catalogHint.Visible = building && !(BuildCatalog != null && BuildCatalog.Visible);
            if (building)
            {
                float shift = RecipeBarShift();
                _recipeBar.OffsetLeft = -RecipeBarHalfWidth + shift;
                _recipeBar.OffsetRight = RecipeBarHalfWidth + shift;
                _catalogHint.OffsetLeft = -RecipeBarHalfWidth + shift;
                _catalogHint.OffsetRight = RecipeBarHalfWidth + shift;
            }
            if (_catalogHint.Visible)
            {
                string catalogHint = HudText.BuildCatalogBarHintFor(world);
                if (_catalogHint.Text != catalogHint) _catalogHint.Text = catalogHint;
            }
            _hotbar.Visible = !building;
            if (!building)
            {
                RecipeShown = -1;
                return;
            }
            var keys = world.Content.RecipeKeys;
            if (_recipeBar.GetChildCount() != keys.Count)
            {
                foreach (var child in _recipeBar.GetChildren())
                {
                    _recipeBar.RemoveChild(child);
                    child.QueueFree();
                }
                for (int i = 0; i < keys.Count; i++)
                {
                    // Two to a row, each its half of the bar: a long one is cut short rather than taking a row of its own.
                    var card = MakeLabel($"Recipe{i}", 12, HorizontalAlignment.Center);
                    card.CustomMinimumSize = new Vector2(RecipeCardWidth, 0f);
                    card.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                    _recipeBar.AddChild(card);
                }
            }
            RecipeShown = Build!.Recipe?.Key ?? -1;
            for (int i = 0; i < keys.Count; i++)
            {
                var label = (Label)_recipeBar.GetChild(i);
                var recipe = Build.Chosen(i);
                var state = world.RecipeState(recipe);
                label.Text = HudText.RecipeCard(recipe, i, keys[i]);
                label.Modulate = i == RecipeShown ? (state == OpResult.Ok ? Palette.Match : Palette.Amber)
                    : state == OpResult.Ok ? Colors.White : new Color(Palette.Mismatch, 0.8f);
                label.AddThemeConstantOverride("outline_size", i == RecipeShown ? 10 : 6);
            }
        }

        /// <summary>Payday shows the shift summary, Results the run results, Tab in FFA the live scoreboard; rebuilt only when inputs change.</summary>
        private void RefreshOverlay(ClientWorld world)
        {
            if (world.Global.Phase != RunPhase.Lobby) HowToPlayOpen = false;
            bool ffaMatch = HudText.IsFfaMatchPhase(world);
            if (!ffaMatch) ScoreboardHeld = false;
            bool blockingPanel = (Panel != null && Panel.Visible)
                || (PausePanel != null && PausePanel.Visible)
                || (BuildCatalog != null && BuildCatalog.Visible)
                || MapOpen?.Invoke() == true;
            object? source = world.Global.Phase == RunPhase.Payday ? world.LastSummary
                : world.Global.Phase == RunPhase.Results ? world.Results
                : HowToPlayOpen ? HowToPlay
                : (ScoreboardHeld && ffaMatch && !blockingPanel) ? FfaScoreboard
                : null;
            // At Payday's counter the shop's cards stand where the summary does.
            _overlay.Visible = source != null && !world.ShopOpen;
            bool vote = world.ExitVoteOpen;
            _overlay.MouseFilter = world.CanDismissSummary || vote ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
            bool canShop = source is ShiftSummary s0 && !HudText.IsLastShift(world, s0.Shift) && (s0.QuotaMet || world.QuotaWaived) && world.ShopServes;
            ulong ffaPlayersHash = source == FfaScoreboard ? HashFfaPlayers(world) : 0UL;
            if (ReferenceEquals(source, _overlaySource)
                && _overlayIsHost == world.IsHost
                && _overlayMode == world.Global.Mode
                && _overlayShopServes == canShop
                && _overlayVote == vote
                && (source != FfaScoreboard
                    || (_overlayFfaKillsRev == world.FfaKillsRevision
                        && _overlayFfaPlayerCount == world.Players.Count
                        && _overlayFfaPlayersHash == ffaPlayersHash
                        && _overlayPhase == world.Global.Phase
                        && _overlaySuddenDeath == world.Global.SuddenDeath
                        && _overlayLocalId == world.LocalId)))
                return;
            _overlaySource = source;
            _overlayIsHost = world.IsHost;
            _overlayMode = world.Global.Mode;
            _overlayShopServes = canShop;
            _overlayVote = vote;
            _overlayPhase = world.Global.Phase;
            _overlaySuddenDeath = world.Global.SuddenDeath;
            _overlayLocalId = world.LocalId;
            _overlayFfaKillsRev = world.FfaKillsRevision;
            _overlayFfaPlayerCount = world.Players.Count;
            _overlayFfaPlayersHash = ffaPlayersHash;

            // Out of the box at once, not at the frame's end, so the card's size this frame is the new lines'.
            foreach (var child in _overlayLines.GetChildren())
            {
                _overlayLines.RemoveChild(child);
                child.QueueFree();
            }
            _overlayText = "";
            _overlayCloseButton = null;
            _exitVotes = null;
            _earnedLabel = null;
            _xpBar = null;
            _stamp = null;
            _overlayAge = 0f;
            if (source == null) return;
            if (source == FfaScoreboard)
            {
                HudText.FillFfaScoreboardLines(world, _scoreboardLines, _scoreboardScratch);
                int last = _scoreboardLines.Count - 1;
                _overlaySb.Clear();
                for (int i = 0; i < _scoreboardLines.Count; i++)
                {
                    string lineText = _scoreboardLines[i];
                    if (i > 0) _overlaySb.Append('\n');
                    _overlaySb.Append(lineText);
                    int size = i == 0 ? 28 : i == 1 ? 15 : i == last ? 13 : 18;
                    var label = i == 0
                        ? MakeDisplayLabel($"Line{i}", size, HorizontalAlignment.Center)
                        : MakeLabel($"Line{i}", size, HorizontalAlignment.Center);
                    label.Text = lineText;
                    if (i == 0) label.Modulate = CardTitle;
                    else if (i == 1) label.Modulate = world.Global.SuddenDeath ? Palette.Amber : MenuStyle.Muted;
                    else if (i == last) label.Modulate = MenuStyle.Muted;
                    else if (lineText.Contains(HudText.FfaLocalTag, StringComparison.Ordinal)) label.Modulate = Palette.Gold;
                    _overlayLines.AddChild(label);
                    if (i != 0) FitCardLine(label, size);
                }
                _overlayText = _overlaySb.ToString();
                return;
            }
            if (source == HowToPlay)
            {
                // The Lobby's card (doc 09 §6): the title as on the Payday card, the loop in plain lines.
                var howTo = HudText.HowToPlayLines(world);
                for (int i = 0; i < howTo.Count; i++)
                {
                    var line = i == 0 ? MakeDisplayLabel($"Line{i}", 28, HorizontalAlignment.Center) : MakeLabel($"Line{i}", 18, HorizontalAlignment.Center);
                    line.Text = howTo[i];
                    if (i == 0) line.Modulate = CardTitle;
                    if (i == howTo.Count - 1) line.Modulate = Palette.Amber;
                    _overlayLines.AddChild(line);
                }
                _overlayText = string.Join("\n", howTo);
                return;
            }
            if (source is RunResults ffaResults && RunModes.IsFfa(world.Global.Mode))
            {
                var ffaLines = HudText.ResultsLines(world, ffaResults);
                for (int i = 0; i < ffaLines.Count; i++)
                {
                    var label = i == 0
                        ? MakeDisplayLabel($"Line{i}", 28, HorizontalAlignment.Center)
                        : MakeLabel($"Line{i}", 18, HorizontalAlignment.Center);
                    label.Text = ffaLines[i];
                    if (i == 0) label.Modulate = CardTitle;
                    else if (ffaLines[i].EndsWith(HudText.FfaWinnerTag, StringComparison.Ordinal)) label.Modulate = Palette.Gold;
                    else if (ffaLines[i].EndsWith(HudText.FfaTiedTag, StringComparison.Ordinal)) label.Modulate = Palette.Amber;
                    _overlayLines.AddChild(label);
                    if (i != 0) FitCardLine(label, 18);
                }
                AddSummaryActions(world, isPayday: false, canShop: false);
                _overlayText = string.Join("\n", ffaLines);
                StepOverlay(0f);
                return;
            }
            var lines = source is ShiftSummary summary
                ? HudText.SummaryLines(world, summary)
                : HudText.ResultsLines(world, (RunResults)source, Profile?.Profile, Profile?.LastGain);
            HudText.StampTone tone;
            if (source is ShiftSummary ss)
            {
                HudText.SummaryStamp(world, ss, out tone);
                _earnedTarget = ss.Earned;
                _earnedQuota = ss.Quota;
            }
            else HudText.ResultsStamp((RunResults)source, out tone);
            var toneColour = tone == HudText.StampTone.Good ? Palette.Match : tone == HudText.StampTone.Bad ? Palette.Mismatch : StampGrey;
            for (int i = 0; i < lines.Count; i++)
            {
                if (i == HudText.GradeLineIndex) continue;
                if (i == HudText.StampLine)
                {
                    _overlayLines.AddChild(StampRow(lines[i], lines[HudText.GradeLineIndex], toneColour));
                    continue;
                }
                bool earned = source is ShiftSummary && i == HudText.EarnedLine;
                var label = i == 0 ? MakeDisplayLabel($"Line{i}", 28, HorizontalAlignment.Center)
                    : earned ? MakeDisplayLabel($"Line{i}", 24, HorizontalAlignment.Center)
                    : MakeLabel($"Line{i}", 18, HorizontalAlignment.Center);
                label.Text = lines[i];
                // The card's title in cream on the kraft (UI polish plan item 11): the stamp's colour says how it went.
                if (i == 0) label.Modulate = CardTitle;
                if (earned)
                {
                    // Counted up from nothing (UI polish plan item 7; ref R.E.P.O.).
                    label.Modulate = Palette.Gold;
                    label.Text = HudText.Earned(0, _earnedQuota);
                    _earnedLabel = label;
                }
                _overlayLines.AddChild(label);
                if (!earned && i != 0) FitCardLine(label, 18);
                // The Results' rank line has the XP towards the next rank as a bar under it, filling.
                if (source is RunResults && Profile != null && i == lines.Count - 1 && lines[i].Contains("Postal Rank", StringComparison.Ordinal))
                {
                    int perRank = HudText.RankXpPerRank(world.Content);
                    _xpTarget = perRank > 0 ? Mathf.Clamp(Profile.Profile.XpIntoRank(perRank) / (float)perRank, 0f, 1f) : 0f;
                    _xpBar = new MeterBar { Name = "XpBar", Fill = new Color("c3a6ff"), CustomMinimumSize = new Vector2(360f, 8f), SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
                    _overlayLines.AddChild(_xpBar);
                }
            }
            AddSummaryActions(world, source is ShiftSummary, canShop);
            _overlayText = string.Join("\n", lines);
            StepOverlay(0f);
        }

        /// <summary>The open exit's question (doc 01 §2.6), everybody's: cash out or keep playing, and the votes so far.</summary>
        private void AddExitVote(ClientWorld world, bool canShop)
        {
            var title = MakeDisplayLabel("ExitTitle", 24, HorizontalAlignment.Center);
            title.Text = HudText.ExitTitle;
            title.Modulate = Palette.Gold;
            _overlayLines.AddChild(title);
            var actions = new HBoxContainer { Name = "SummaryActions", Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
            actions.AddThemeConstantOverride("separation", 10);
            if (canShop && world.IsHost)
            {
                var shop = MenuStyle.MakeButton("SummaryShopButton", HudText.PaydayShopButton, MenuButtonTone.Secondary, 15, 36f);
                shop.Pressed += () => _client.ToggleShop();
                actions.AddChild(shop);
            }
            var leave = MenuStyle.MakeButton("ExitLeaveButton", HudText.ExitLeaveButton(world), MenuButtonTone.Primary, 16, 38f);
            leave.Pressed += () => _client.VoteExit(true);
            actions.AddChild(leave);
            var stay = MenuStyle.MakeButton("ExitStayButton", HudText.ExitStayButton, MenuButtonTone.Secondary, 16, 38f);
            stay.Pressed += () => _client.VoteExit(false);
            actions.AddChild(stay);
            _overlayLines.AddChild(actions);
            _exitVotes = MakeLabel("ExitVotes", 15, HorizontalAlignment.Center);
            _exitVotes.Text = HudText.ExitVotes(world);
            _overlayLines.AddChild(_exitVotes);
        }

        /// <summary>Adds the clickable close/continue controls (host only) and key/waiting footer to Payday and Results cards.</summary>
        private void AddSummaryActions(ClientWorld world, bool isPayday, bool canShop)
        {
            _overlayLines.AddChild(MenuStyle.MakeDivider("SummaryDivider"));
            if (world.ExitVoteOpen) AddExitVote(world, canShop);
            else if (world.IsHost)
            {
                var actions = new HBoxContainer
                {
                    Name = "SummaryActions",
                    Alignment = BoxContainer.AlignmentMode.Center,
                    MouseFilter = MouseFilterEnum.Ignore,
                };
                actions.AddThemeConstantOverride("separation", 10);
                if (isPayday)
                {
                    if (canShop)
                    {
                        var shopBtn = MenuStyle.MakeButton("SummaryShopButton", HudText.PaydayShopButton, MenuButtonTone.Secondary, 15, 36f);
                        shopBtn.Pressed += () => _client.ToggleShop();
                        actions.AddChild(shopBtn);
                    }
                    var closeBtn = MenuStyle.MakeButton("SummaryCloseButton", HudText.PaydayContinueButton, MenuButtonTone.Primary, 16, 38f);
                    closeBtn.Pressed += () => _client.DismissSummary();
                    _overlayCloseButton = closeBtn;
                    actions.AddChild(closeBtn);
                }
                else
                {
                    string playAgainLabel = HudText.SummaryPlayAgainButton(world);
                    if (playAgainLabel.Length > 0)
                    {
                        var playAgainBtn = MenuStyle.MakeButton("SummaryPlayAgainButton", playAgainLabel, MenuButtonTone.Secondary, 15, 36f);
                        playAgainBtn.Pressed += () => _client.PlayAgain(false);
                        actions.AddChild(playAgainBtn);
                    }
                    string newSeedLabel = HudText.SummaryNewSeedButton(world);
                    if (newSeedLabel.Length > 0)
                    {
                        var newSeedBtn = MenuStyle.MakeButton("SummaryNewSeedButton", newSeedLabel, MenuButtonTone.Secondary, 15, 36f);
                        newSeedBtn.Pressed += () => _client.PlayAgain(true);
                        actions.AddChild(newSeedBtn);
                    }
                    var backBtn = MenuStyle.MakeButton("SummaryCloseButton", HudText.ResultsBackToLobbyButton, MenuButtonTone.Primary, 16, 38f);
                    backBtn.Pressed += () => _client.DismissSummary();
                    _overlayCloseButton = backBtn;
                    actions.AddChild(backBtn);
                }
                _overlayLines.AddChild(actions);
            }
            string footerText = HudText.SummaryFooter(world);
            if (footerText.Length > 0)
            {
                var footer = MakeLabel("SummaryFooter", 13, HorizontalAlignment.Center);
                footer.Text = footerText;
                footer.Modulate = MenuStyle.Muted;
                _overlayLines.AddChild(footer);
                FitCardLine(footer, 13);
            }
        }

        /// <summary>
        /// A line of the Payday / Results card at 18 px, smaller down to 12 until the card stays inside the screen's safe
        /// margins (the 5b33eb0 playtest's N25: a Large Island's forecast line stretched the card off both edges at 1280×720).
        /// </summary>
        private void FitCardLine(Label label, int size)
        {
            if (!IsInsideTree()) return;
            var font = label.GetThemeFont("font");
            float room = GetViewportRect().Size.X - 2f * SafeMargin - _overlay.GetThemeStylebox("panel").GetMinimumSize().X;
            while (size > 12 && font.GetStringSize(label.Text, HorizontalAlignment.Left, -1f, size).X > room) size--;
            label.AddThemeFontSizeOverride("font_size", size);
        }

        /// <summary>The overlay's source while it is the Lobby's "How to play" card.</summary>
        private static readonly object HowToPlay = new object();
        /// <summary>The overlay's source while Tab is held in a Free-for-All match.</summary>
        private static readonly object FfaScoreboard = new object();

        /// <summary>Order-independent allocation-free hash of player identities/names/slots for live scoreboard cache checks.</summary>
        private static ulong HashFfaPlayers(ClientWorld world)
        {
            ulong sum = 0UL;
            foreach (var p in world.Players.Values)
            {
                ulong h = 14695981039346656037UL;
                h = (h ^ p.Id.Value) * 1099511628211UL;
                h = (h ^ p.Slot) * 1099511628211UL;
                h = (h ^ (ulong)(uint)p.Name.GetHashCode(StringComparison.Ordinal)) * 1099511628211UL;
                sum ^= h;
            }
            return sum;
        }
        private static readonly Color StampGrey = new Color("b8c4d0");
        private static readonly Color CardTitle = new Color("f6f0e4");
        private static readonly Color FeedGood = new Color("a8f0b0");
        private const float FeedFadeSeconds = 1.5f;
        private string _heldKey = "";
        private float _heldAge;
        /// <summary>How long the held stack's name stays after a switch, then how long it takes to fade, s.</summary>
        public const float HeldShowSeconds = 1.5f, HeldFadeSeconds = 0.4f;
        /// <summary>How much of the held stack's name is drawn this frame: 1 after a switch, 0 once faded (Build mode's keys stay).</summary>
        public float HeldAlpha => _heldKey.Length == 0 ? 1f : Mathf.Clamp(1f - (_heldAge - HeldShowSeconds) / HeldFadeSeconds, 0f, 1f);
        /// <summary>How long the earned gold and the XP bar take to count up, s; the stamp's thump.</summary>
        private const float CountUpSeconds = 1.2f, StampSeconds = 0.25f;
        private Label? _earnedLabel;
        private MeterBar? _xpBar;
        private Control? _stamp;
        private int _earnedTarget, _earnedQuota;
        private float _xpTarget, _overlayAge;

        /// <summary>What the Payday card's earned line reads this frame (it counts up), for the smoke.</summary>
        public string EarnedShown => _earnedLabel?.Text ?? "";
        /// <summary>The stamp's words and its turn, while the card is up.</summary>
        public (string Text, float Degrees) StampShown => _stamp is { } st && st.GetChildCount() > 0 && st.GetChild(0) is Label l ? (l.Text, Mathf.RadToDeg(st.Rotation)) : ("", 0f);

        /// <summary>
        /// The stamp, a word in a rimmed plate turned 8° as if pressed by hand (a rotated Label in a PanelContainer, no
        /// texture), beside the postal grade in a ring.
        /// </summary>
        private Control StampRow(string stamp, string grade, Color colour)
        {
            var row = new HBoxContainer { Name = "StampRow", Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 28);
            var plate = new StyleBoxFlat { BgColor = new Color(colour, 0.08f), BorderColor = colour, AntiAliasing = true };
            plate.SetBorderWidthAll(4);
            plate.SetCornerRadiusAll(6);
            plate.SetContentMarginAll(8f);
            plate.ContentMarginLeft = plate.ContentMarginRight = 16f;
            var stampBox = new PanelContainer { Name = "Stamp", MouseFilter = MouseFilterEnum.Ignore };
            stampBox.AddThemeStyleboxOverride("panel", plate);
            var word = MakeDisplayLabel("Word", 30, HorizontalAlignment.Center);
            word.Text = stamp;
            word.Modulate = colour;
            stampBox.AddChild(word);
            // The holder keeps the row's room; the plate turns inside it about its middle.
            var holder = new Control { Name = "StampHolder", MouseFilter = MouseFilterEnum.Ignore };
            // Measured from the face, not the plate: out of the tree the theme is not on it yet.
            var face = UiTheme.DisplayFont ?? GetThemeDefaultFont();
            var size = face.GetStringSize(stamp, HorizontalAlignment.Left, -1f, 30) + new Vector2(2f * 16f + 8f, 2f * 8f + 8f);
            // Room for the turn: a plate turned 8° reaches out by its height's share at each end.
            holder.CustomMinimumSize = size + new Vector2(16f + size.Y * 0.3f, 18f + size.X * 0.14f);
            stampBox.Position = (holder.CustomMinimumSize - size) * 0.5f;
            stampBox.Size = size;
            stampBox.PivotOffset = size * 0.5f;
            stampBox.Rotation = Mathf.DegToRad(StampDegrees);
            holder.AddChild(stampBox);
            row.AddChild(holder);
            _stamp = stampBox;

            var ring = new StyleBoxFlat { BgColor = new Color(0f, 0f, 0f, 0.25f), BorderColor = colour, AntiAliasing = true };
            ring.SetBorderWidthAll(3);
            ring.SetCornerRadiusAll(32);
            var gradeBox = new PanelContainer { Name = "Grade", MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(64f, 64f), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            gradeBox.AddThemeStyleboxOverride("panel", ring);
            var letter = MakeDisplayLabel("Letter", 34, HorizontalAlignment.Center);
            letter.Text = grade.Substring(grade.LastIndexOf(' ') + 1);
            gradeBox.AddChild(letter);
            var gradeCol = new VBoxContainer { Name = "GradeColumn", MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
            var caption = MakeLabel("Caption", 12, HorizontalAlignment.Center);
            caption.Text = "GRADE";
            caption.Modulate = new Color(1f, 1f, 1f, 0.7f);
            gradeCol.AddChild(gradeBox);
            gradeCol.AddChild(caption);
            row.AddChild(gradeCol);
            return row;
        }

        /// <summary>The stamp's turn, degrees (anticlockwise, as a right hand presses it).</summary>
        public const float StampDegrees = -8f;

        /// <summary>The card's count-up and the stamp's thump, a frame at a time.</summary>
        private void StepOverlay(float delta)
        {
            if (_earnedLabel == null && _xpBar == null && _stamp == null) return;
            _overlayAge += delta;
            float t = Mathf.Clamp(_overlayAge / CountUpSeconds, 0f, 1f);
            float eased = 1f - (1f - t) * (1f - t) * (1f - t);
            if (_earnedLabel != null)
            {
                string text = HudText.Earned(Mathf.RoundToInt(_earnedTarget * eased), _earnedQuota);
                if (_earnedLabel.Text != text) _earnedLabel.Text = text;
            }
            if (_xpBar != null) _xpBar.Value = _xpTarget * eased;
            if (_stamp != null)
            {
                float k = Mathf.Clamp(_overlayAge / StampSeconds, 0f, 1f);
                float scale = 1f + 0.6f * (1f - k) * (1f - k);
                _stamp.Scale = new Vector2(scale, scale);
            }
        }

        private const float PerkToastFadeSeconds = 0.6f;

        private void RefreshPerkToast(bool pauseMenuUp)
        {
            if (_perkToastRevision != PerkToast.Revision)
            {
                _perkToastRevision = PerkToast.Revision;
                _perkToastHeadline.Text = PerkToast.Headline;
                _perkToastDetail.Text = PerkToast.Detail;
                _perkToastDetail.Visible = PerkToast.Detail.Length > 0;
                var accent = PerkToast.Refused ? Palette.Mismatch : Palette.PerkRarity(PerkToast.Rarity);
                _perkToastBox.BorderColor = accent;
                _perkToastBox.ShadowColor = new Color(accent, 0.35f);
                _perkToastHeadline.Modulate = accent;
            }
            bool show = PerkToast.Visible && !pauseMenuUp && MapOpen?.Invoke() != true;
            _perkToastPanel.Visible = show;
            if (!show) return;
            float alpha = Mathf.Clamp((float)((PerkToast.Duration - PerkToast.Age) / PerkToastFadeSeconds), 0f, 1f);
            _perkToastPanel.Modulate = new Color(1f, 1f, 1f, alpha);
        }

        /// <summary>The box of what covers the middle of the screen: the inventory screen (the Intake, a chest, the bag) or the Payday / Results card; else null.</summary>
        private ScreenBox? PanelBox()
        {
            // The Perk chooser, inventory screen, else the Payday / Results card (the 720p Results had a pump's prompt on it).
            Control? up = PerkChooser != null && PerkChooser.Visible && PerkChooser.IsInsideTree() ? PerkChooser.CardPanel
                : Panel != null && Panel.Visible && Panel.IsInsideTree() ? Panel
                : _overlay.Visible && _overlay.IsInsideTree() ? _overlay : null;
            if (up == null) return null;
            if (up == _overlay) return LaidOutBox(up);
            var rect = up.GetGlobalRect();
            return new ScreenBox(rect.Position.X, rect.Position.Y, rect.End.X, rect.End.Y);
        }

        /// <summary>
        /// Where a child of the HUD stands once laid out, from its anchors, offsets and the size its lines ask: on the
        /// card's first frame its rect is still last frame's, before the container has sized itself to the new lines.
        /// </summary>
        private ScreenBox LaidOutBox(Control c)
        {
            var screen = GetViewportRect().Size;
            var min = c.GetCombinedMinimumSize();
            static int Grow(GrowDirection g) => g == GrowDirection.Begin ? -1 : g == GrowDirection.End ? 1 : 0;
            var (x0, x1) = PanelDodge.LaidOut(c.AnchorLeft, c.AnchorRight, c.OffsetLeft, c.OffsetRight, screen.X, min.X, Grow(c.GrowHorizontal));
            var (y0, y1) = PanelDodge.LaidOut(c.AnchorTop, c.AnchorBottom, c.OffsetTop, c.OffsetBottom, screen.Y, min.Y, Grow(c.GrowVertical));
            return new ScreenBox(x0, y0, x1, y1);
        }

        /// <summary>The Payday / Results card's box as the prompt and the trackers dodge it this frame; null while it is down.</summary>
        public ScreenBox? OverlayDodgeBox => _overlay.Visible && _overlay.IsInsideTree() ? LaidOutBox(_overlay) : null;
        /// <summary>Where the hint's words are drawn while it is shown; null while it is hidden or says nothing.</summary>
        public ScreenBox? HintTextBox => _hint.Visible && _hint.Text.Length > 0 ? TextBox(_hint) : null;

        /// <summary>
        /// The rows that say something, from the bottom right up with no gaps; from the top right down while an open
        /// panel would cover them there (the f40acb7 playtest: the Intake over the Post Office's HP row).
        /// </summary>
        private void LayoutTrackers(ScreenBox? panel)
        {
            int shown = 0;
            foreach (var row in _trackerRows)
                if (row.Visible && row is TrackerRow t && t.Line.Visible && t.Line.Text.Length > 0) shown++;
            if (!IsInsideTree()) return;
            var screen = GetViewportRect().Size;
            const float m = SafeMargin, step = TrackerRow.RowHeight + 6f;
            bool fromTop = PanelDodge.TrackersFromTop(shown, screen.X - m - TrackerWidth, screen.X - m, screen.Y, m, TrackerRow.RowHeight, 6f, panel);
            TrackersFromTop = fromTop;
            _trackersShown = shown;
            int k = 0;
            foreach (var row in _trackerRows)
            {
                if (!(row.Visible && row is TrackerRow t && t.Line.Visible && t.Line.Text.Length > 0)) continue;
                if (fromTop) Place(row, 1f, 0f, -m - TrackerWidth, m + k * step, -m, m + k * step + TrackerRow.RowHeight);
                else Place(row, 1f, 1f, -m - TrackerWidth, -m - k * step - TrackerRow.RowHeight, -m, -m - k * step);
                t.FitText();
                k++;
            }
        }

        /// <summary>
        /// The open map is over the trackers that stand on it (the ec62063 playtest's N22: the Lobby's rows covered the
        /// Large Island's east district and its dock); they are back once it is closed.
        /// </summary>
        private void HideTrackersUnderMap()
        {
            if (MapOpen?.Invoke() != true || MapArea == null || !IsInsideTree()) return;
            var map = MapArea();
            foreach (var row in _trackerRows)
                if (row.Visible && row.GetGlobalRect().Intersects(map)) row.Visible = false;
        }

        /// <summary>The shown tracker lines whose words run past their plate.</summary>
        public IEnumerable<string> TrackerOverflows => _trackerRows.OfType<TrackerRow>().Where(r => r.Visible && r.Line.Visible && r.Line.Text.Length > 0 && !r.TextFits).Select(r => r.Line.Text);

        /// <summary>These words would fit a tracker plate (at its smallest size).</summary>
        public bool TrackerFits(string text) => ((TrackerRow)_stamps.GetParent()).Fits(text);

        /// <summary>Where the tracker rows that say something stand on screen.</summary>

        public IEnumerable<Rect2> TrackerRects => _trackerRows.OfType<TrackerRow>().Where(r => r.Visible && r.Line.Visible && r.Line.Text.Length > 0).Select(r => r.GetGlobalRect());

        /// <summary>Whether the trackers stand from the top right this frame, out of an open panel's way.</summary>
        public bool TrackersFromTop { get; private set; }
        private int _trackersShown;

        /// <summary>The prompt under the crosshair, or out of the way of an open panel that covers it ("Close Intake [E]").</summary>
        private void DodgePrompt(ScreenBox? panel)
        {
            if (!IsInsideTree()) return;
            var screen = GetViewportRect().Size;
            float mid = screen.Y * 0.5f;
            // Under the hint at the top, over the held stack's name at the foot.
            float ceiling = HintBottom + 4f, floor = screen.Y - SafeMargin - GridView.Cell - 34f;
            _card.Compact = false;
            var row = PromptRow(panel, mid, ceiling, floor, screen);
            // The e5be644 playtest's N11: no room left by the open shop, the card was pressed up onto its foot. Then the card
            // goes without its noun line, down to the hotbar's top; and if even that is on the panel, it waits.
            if (panel is { } p && row.Overlaps(p))
            {
                _card.Compact = true;
                row = PromptRow(panel, mid, ceiling, screen.Y - SafeMargin - GridView.Cell - 4f, screen);
            }
            _promptRow.Visible = !(panel is { } q && row.Overlaps(q));
            _promptRow.OffsetLeft = row.X0;
            _promptRow.OffsetRight = row.X1 - screen.X;
            _promptRow.OffsetTop = row.Y0 - mid;
            _promptRow.OffsetBottom = row.Y1 - mid;
        }

        private ScreenBox PromptRow(ScreenBox? panel, float mid, float ceiling, float floor, Vector2 screen)
        {
            var card = _card.GetCombinedMinimumSize();
            float tall = Mathf.Max(PromptRowHeight, card.Y);
            return PanelDodge.Prompt(mid + PromptRowTop, tall, card.X + _mark.CustomMinimumSize.X + 10f, panel, ceiling, floor, screen.X, SafeMargin);
        }

        private bool _bannerWanted;
        private float _bannerTop;
        private readonly List<ScreenBox> _bannerAvoid = new List<ScreenBox>();

        /// <summary>
        /// The banner keeps off the open inventory screen, the map and the prompt (the e5be644 playtest's N9: PROTECTED
        /// across the inventory's and the map's heads): under or over them where there is room, else it waits.
        /// </summary>
        private void DodgeBanner(ScreenBox? panel)
        {
            if (!IsInsideTree()) return;
            var screen = GetViewportRect().Size;
            const float tall = 40f;
            _bannerAvoid.Clear();
            if (panel is { } p) _bannerAvoid.Add(p);
            if (MapOpen?.Invoke() == true && MapArea != null)
            {
                var map = MapArea();
                _bannerAvoid.Add(new ScreenBox(map.Position.X, map.Position.Y, map.End.X, map.End.Y));
            }
            if (_promptRow.Visible && _card.Text.Length > 0)
                _bannerAvoid.Add(new ScreenBox(_promptRow.OffsetLeft, screen.Y * 0.5f + _promptRow.OffsetTop, screen.X + _promptRow.OffsetRight, screen.Y * 0.5f + _promptRow.OffsetBottom));
            float? y = _bannerAvoid.Count == 0 ? _bannerTop
                : PanelDodge.Banner(_bannerTop, tall, BannerTextWidth + 2f * BannerClearMargin, screen.X * 0.5f, _bannerAvoid,
                    HintBottom + 4f, screen.Y - SafeMargin - GridView.Cell - 34f);
            _banner.Visible = _bannerWanted && y != null;
            float top = y ?? _bannerTop;
            _banner.OffsetTop = top;
            _banner.OffsetBottom = top + tall;
        }

        /// <summary>Where a centred line's words are drawn.</summary>
        private static ScreenBox TextBox(Label line)
        {
            var rect = line.GetGlobalRect();
            return ScreenBox.Around(rect.GetCenter().X, rect.GetCenter().Y, TextWidth(line), rect.Size.Y);
        }

        /// <summary>Where the feed's line <paramref name="i"/> has its words, its top <paramref name="top"/> px over the screen's foot.</summary>
        private ScreenBox FeedBox(int i, float top)
        {
            float y = GetViewportRect().Size.Y + top;
            return new ScreenBox(SafeMargin, y, SafeMargin + TextWidth(_feedLines[i]), y + 24f);
        }

        private const float PromptRowTop = 40f, PromptRowHeight = 34f;

        /// <summary>
        /// The corner's plate with its quota rows (in a run) or without (between runs, or compact in FFA without wallet),
        /// the hint on the top row or, when its words fit there at no size, under the plate; the playtest's tag under the
        /// plate; the perk toast below the hint; the banner and the Payday / Results card under all of them.
        /// </summary>
        private void LayoutTop(bool quota, bool hintLow, bool tag = false, bool wallet = true, bool clock = true, bool wideFfa = false)
        {
            int layout = (quota ? 1 : 0) | (hintLow ? 2 : 0) | (tag ? 4 : 0) | (wallet ? 8 : 0) | (clock ? 16 : 0) | (wideFfa ? 32 : 0);
            if (_topLayout == layout) return;
            _topLayout = layout;
            const float m = SafeMargin;
            float width = wideFfa ? TopCorner.FfaMatchWidth : TopCorner.Width;
            _phase.OffsetRight = m + width;
            _timeBar.OffsetRight = m + width;
            var (plateTop, plateBottom) = TopCorner.Plate(quota, wallet, clock);
            Place(_topPlate, 0f, 0f, m - TopCorner.PlatePad, m + plateTop, TopCorner.PlateRight(m, width), m + plateBottom);
            float hintTop = hintLow ? m + plateBottom + 6f : m + TopCorner.Hint.Top;
            float hintBottom = hintTop + TopCorner.Hint.Bottom - TopCorner.Hint.Top;
            Place(_hint, 0.5f, 0f, -520f, hintTop, 520f, hintBottom);
            Place(_playtestTag, 0f, 0f, m, m + plateBottom + 4f, m + 420f, m + plateBottom + 22f);
            float under = Mathf.Max(m + plateBottom, hintBottom);
            // The 24cbd0a playtest's N17: the banner ("PROTECTED at the mailbox") lay on the playtest's tag under the plate.
            if (tag) under = Mathf.Max(under, m + plateBottom + 22f);
            _bannerTop = under + 8f;
            Place(_banner, 0.5f, 0f, -520f, _bannerTop, 520f, _bannerTop + 40f);
            float panelTop = under + 10f;
            _overlay.AnchorTop = _overlay.AnchorBottom = 0f;
            _overlay.OffsetTop = _overlay.OffsetBottom = panelTop;
            _bossBar.OffsetTop = _bannerTop + 48f;
            _bossBar.OffsetBottom = _bossBar.OffsetTop + 44f;
            // The perk toast sits cleanly below the top-centre hint row (clear of TopPlate on the left and Overlay/Banner below).
            float toastTop = hintLow ? _bannerTop + 44f : hintBottom + 6f;
            _perkToastPanel.AnchorTop = _perkToastPanel.AnchorBottom = 0f;
            _perkToastPanel.OffsetTop = _perkToastPanel.OffsetBottom = toastTop;
        }

        private BossBar _bossBar = null!;
        public BossBar BossBar => _bossBar;
        private Label? _exitVotes;
        private bool _overlayVote;
        private int _topLayout = -1;
        private string _hintFitText = "";
        private float _hintFitRoom = -1f;
        private bool _hintLow;

        /// <summary>
        /// The hint's words shrink from 18 px to 13 until they fit the top row between the plate and the right edge (or
        /// the trackers while they stand from the top right); if not even then, the hint goes under the plate.
        /// </summary>
        private void FitHint(float plateWidth = TopCorner.Width)
        {
            if (!IsInsideTree()) return;
            float width = GetViewportRect().Size.X;
            float right = TrackersFromTop && _trackersShown > 0 ? width - SafeMargin - TrackerWidth : width - SafeMargin;
            if (MiniMap != null && MiniMap.Visible)
                right = Mathf.Min(right, width - SafeMargin - Mathf.Max(MiniMap.Size.X, MiniMap.CustomMinimumSize.X));
            float room = TopCorner.HintRoom(width, SafeMargin, right, plateWidth);
            if (_hint.Text == _hintFitText && room == _hintFitRoom) return;
            _hintFitText = _hint.Text;
            _hintFitRoom = room;
            var font = _hint.GetThemeFont("font");
            string text = _hint.Text;
            int size = TopCorner.HintFit(s => font.GetStringSize(text, HorizontalAlignment.Left, -1, s).X, room);
            _hintLow = size < 0 && text.Length > 0;
            _hint.AddThemeFontSizeOverride("font_size", size < 0 ? TopCorner.HintSize : size);
        }

        private const float EarnPopSeconds = 1.1f, EarnPopRise = 10f;
        private int _shownWallet;
        private bool _walletSeen;
        private int _popAmount;
        private float _popAge = EarnPopSeconds;

        /// <summary>What the gold's pop says while it is up ("+17 g"), else empty.</summary>
        public string EarnPopText => _earnPop.Visible ? _earnPop.Text : "";

        /// <summary>The wallet moved: the pop says by how much, adding up what comes while it is still up.</summary>
        private void NoteWallet(int wallet, bool between)
        {
            if (!_walletSeen || between)
            {
                _walletSeen = true;
                _shownWallet = wallet;
                if (between) { _popAmount = 0; _popAge = EarnPopSeconds; }
                return;
            }
            if (wallet == _shownWallet) return;
            _popAmount = _popAge < EarnPopSeconds ? _popAmount + wallet - _shownWallet : wallet - _shownWallet;
            _shownWallet = wallet;
            _popAge = 0f;
            _earnPop.Text = HudText.EarnPop(_popAmount);
            _earnPop.Modulate = _popAmount >= 0 ? Palette.Match : Palette.Mismatch;
        }

        /// <summary>The pop rises and fades over a second, beside the number (no allocation a frame).</summary>
        private void StepEarnPop(float delta)
        {
            _popAge = Mathf.Min(EarnPopSeconds, _popAge + delta);
            float t = _popAge / EarnPopSeconds;
            _earnPop.Visible = t < 1f && _wallet.Visible && _popAmount != 0;
            if (!_earnPop.Visible) return;
            float x = SafeMargin + TextWidth(_wallet) + 10f;
            float y = SafeMargin + TopCorner.Wallet.Top + 2f;
            float rise = EarnPopRise * t;
            // Rising beside the gold, within the plate's rows above it, not out over its top edge (the e5be644 playtest's N11).
            Place(_earnPop, 0f, 0f, x, y - rise, x + 140f, y + 22f - rise);
            _earnPop.Modulate = new Color(_earnPop.Modulate, 1f - t * t);
        }

        /// <summary>A label anchored at (<paramref name="anchorX"/>, <paramref name="anchorY"/>) with pixel offsets from that point.</summary>
        private Label AddLabel(string name, int fontSize, float anchorX, float anchorY, float left, float top, float right, float bottom, HorizontalAlignment align, bool display = false)
        {
            var label = display ? MakeDisplayLabel(name, fontSize, align) : MakeLabel(name, fontSize, align);
            Place(label, anchorX, anchorY, left, top, right, bottom);
            AddChild(label);
            return label;
        }

        /// <summary>A line of the top left corner, its row <paramref name="row"/> px down from the safe margin.</summary>
        private Label AddCornerLabel(string name, int fontSize, (float Top, float Bottom) row, bool display = false) =>
            AddLabel(name, fontSize, 0f, 0f, SafeMargin, SafeMargin + row.Top, SafeMargin + TopCorner.Width, SafeMargin + row.Bottom, HorizontalAlignment.Left, display);

        private MeterBar AddBar(string name, float anchorX, float anchorY, float left, float top, float right, float bottom, Color fill)
        {
            var bar = new MeterBar { Name = name, Fill = fill };
            Place(bar, anchorX, anchorY, left, top, right, bottom);
            AddChild(bar);
            return bar;
        }

        /// <summary>A tracker plate at the bottom right, <paramref name="slot"/> rows up; returns its line.</summary>
        private Label AddTracker(string name, int slot, Color mark)
        {
            var row = new TrackerRow(MakeLabel(name, TrackerRow.FontSize, HorizontalAlignment.Left)) { Name = name + "Row", Mark = mark };
            float bottom = -SafeMargin - slot * (TrackerRow.RowHeight + 6f);
            Place(row, 1f, 1f, -SafeMargin - TrackerWidth, bottom - TrackerRow.RowHeight, -SafeMargin, bottom);
            AddChild(row);
            _trackerRows.Add(row);
            return row.Line;
        }

        /// <summary>The tracker plates; the shop's cards take their corner while they are up (the wallet is on the cards' title).</summary>
        private readonly System.Collections.Generic.List<Control> _trackerRows = new System.Collections.Generic.List<Control>();

        private static void Place(Control control, float anchorX, float anchorY, float left, float top, float right, float bottom)
        {
            control.AnchorLeft = anchorX;
            control.AnchorRight = anchorX;
            control.AnchorTop = anchorY;
            control.AnchorBottom = anchorY;
            control.OffsetLeft = left;
            control.OffsetTop = top;
            control.OffsetRight = right;
            control.OffsetBottom = bottom;
        }

        internal static Label MakeLabel(string name, int fontSize, HorizontalAlignment align)
        {
            var label = new Label
            {
                Name = name,
                HorizontalAlignment = align,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore,
                ThemeTypeVariation = UiTheme.Hud,
            };
            label.AddThemeFontSizeOverride("font_size", fontSize);
            return label;
        }

        /// <summary>A number, a title or a banner: <see cref="MakeLabel"/> in the display face.</summary>
        internal static Label MakeDisplayLabel(string name, int fontSize, HorizontalAlignment align)
        {
            var label = MakeLabel(name, fontSize, align);
            label.ThemeTypeVariation = UiTheme.Display;
            return label;
        }
    }
}
