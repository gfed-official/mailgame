using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using PerformativeMail.Client.Menu;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim.Perks;

namespace PerformativeMail.App
{
    /// <summary>
    /// Opt-in harness <c>--menu --perk-codex-shot --shots=DIR</c>: verifies the Main Menu Home
    /// screen's Perks button, opens the Perk codex, asserts entry counts and per-rarity group counts
    /// against <see cref="MainMenuController.Content"/>, verifies vertical scrolling and entry/label
    /// bounds with no horizontal overflow, scrolls through top / 1/3 / 2/3 / end, presses Back, and
    /// verifies return to Home. Prints <c>[perkcodex] PERKCODEX OK</c> or <c>[perkcodex] PERKCODEX FAIL: ...</c>.
    /// </summary>
    public partial class PerkCodexShotDriver : Node
    {
        private enum Phase
        {
            WaitHome,
            OpenPerks,
            PerksTop,
            ScrollOneThird,
            ScrollTwoThirds,
            ScrollEnd,
            PressBack,
            FinishWait,
            Done,
        }

        public string ShotDir = "";
        public MainMenuController Menu = null!;
        public MainMenuPanel Panel = null!;

        private Phase _phase = Phase.WaitHome;
        private int _frames;
        private double _maxScroll;
        private int _scrollOneThird;
        private int _scrollTwoThirds;
        private ScrollContainer? _scroll;
        private readonly List<string> _failures = new List<string>();

        public override void _Process(double delta)
        {
            if (_phase == Phase.Done) return;
            _frames++;

            switch (_phase)
            {
                case Phase.WaitHome:
                {
                    if (_frames < 30) return;
                    Check(Panel.Visible, "MainMenuPanel is not visible on boot");
                    Check(Menu.View == MainMenuView.Home, $"expected Home view on boot, got {Menu.View}");
                    var perksButton = FindNode<BaseButton>(Panel, "PerksButton");
                    Check(perksButton != null && perksButton.IsVisibleInTree(), "PerksButton not found or not visible on Home view");
                    CheckGlyphs("home");
                    GD.Print($"[perkcodex] home checked: view={Menu.View} perksButtonVisible={perksButton != null && perksButton.IsVisibleInTree()}");
                    Shot("01-home");
                    Advance(Phase.OpenPerks);
                    return;
                }

                case Phase.OpenPerks:
                {
                    if (_frames < 2) return;
                    Menu.OpenPerks();
                    Advance(Phase.PerksTop);
                    return;
                }

                case Phase.PerksTop:
                {
                    if (_frames < 10) return;
                    Check(Menu.View == MainMenuView.Perks, $"expected Perks view after OpenPerks, got {Menu.View}");
                    var perksView = FindNode<Control>(Panel, "PerksView");
                    Check(perksView != null && perksView.IsVisibleInTree(), "PerksView not found or not visible");
                    _scroll = FindNode<ScrollContainer>(Panel, "PerksScroll");
                    if (_scroll == null)
                    {
                        _failures.Add("PerksScroll not found under MainMenuPanel");
                        Finish();
                        return;
                    }
                    Check(_scroll.IsVisibleInTree(), "PerksScroll is not visible");
                    CheckGlyphs("perks");

                    // 1. Entry count and unique id coverage against ContentDb.Perks.
                    var entries = new List<Control>();
                    CollectPrefix(Panel, "PerkEntry_", entries);
                    int contentCount = Menu.Content.Perks.Count;
                    Check(entries.Count == contentCount, $"expected {contentCount} PerkEntry_* nodes, found {entries.Count}");

                    var entryNames = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < entries.Count; i++)
                    {
                        string name = entries[i].Name.ToString();
                        if (!entryNames.Add(name))
                            _failures.Add($"duplicate perk entry node name '{name}'");
                    }
                    for (int i = 0; i < contentCount; i++)
                    {
                        string expectedName = "PerkEntry_" + Menu.Content.Perks[i].Id;
                        if (!entryNames.Contains(expectedName))
                            _failures.Add($"missing codex entry node '{expectedName}'");
                    }

                    // 2. Per-rarity group entry counts match content.
                    var groupSummary = new List<string>();
                    var rarities = Enum.GetValues<PerkRarity>();
                    Array.Sort(rarities, static (a, b) => ((byte)a).CompareTo((byte)b));
                    for (int r = 0; r < rarities.Length; r++)
                    {
                        PerkRarity rarity = rarities[r];
                        int expected = 0;
                        for (int i = 0; i < contentCount; i++)
                            if (Menu.Content.Perks[i].Rarity == rarity) expected++;

                        var groupNode = FindNode<Control>(Panel, $"PerkGroup_{rarity}");
                        if (expected == 0)
                        {
                            Check(groupNode == null, $"empty rarity {rarity} should not render PerkGroup_{rarity}");
                        }
                        else if (groupNode == null)
                        {
                            _failures.Add($"missing group container PerkGroup_{rarity} (expected {expected} perks)");
                        }
                        else
                        {
                            var groupEntries = new List<Control>();
                            CollectPrefix(groupNode, "PerkEntry_", groupEntries);
                            Check(groupEntries.Count == expected, $"PerkGroup_{rarity} has {groupEntries.Count} entries, expected {expected}");
                            groupSummary.Add($"{rarity}={groupEntries.Count}");
                        }
                    }

                    // 3. Scrollbar can scroll.
                    var vbar = _scroll.GetVScrollBar();
                    Check(vbar != null, "PerksScroll vertical scrollbar not found");
                    double maxVal = vbar?.MaxValue ?? 0.0;
                    double page = vbar?.Page ?? 0.0;
                    Check(maxVal > page, string.Create(CultureInfo.InvariantCulture,
                        $"PerksScroll cannot scroll vertically: MaxValue={maxVal:0.##} <= Page={page:0.##}"));
                    _maxScroll = Math.Max(0.0, maxVal - page);

                    // 4. Every PerkEntry box lies within PerksScroll's right edge and no description label exceeds its entry.
                    var scrollRect = _scroll.GetGlobalRect();
                    float maxEntryRight = float.NegativeInfinity;
                    int descCount = 0;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        var box = entries[i];
                        var boxRect = box.GetGlobalRect();
                        if (boxRect.End.X > maxEntryRight) maxEntryRight = boxRect.End.X;
                        if (boxRect.End.X > scrollRect.End.X + 0.5f)
                        {
                            _failures.Add(string.Create(CultureInfo.InvariantCulture,
                                $"{box.Name} right edge {boxRect.End.X:0.#} exceeds PerksScroll right edge {scrollRect.End.X:0.#}"));
                        }
                        if (boxRect.Position.X < scrollRect.Position.X - 0.5f)
                        {
                            _failures.Add(string.Create(CultureInfo.InvariantCulture,
                                $"{box.Name} left edge {boxRect.Position.X:0.#} is left of PerksScroll left edge {scrollRect.Position.X:0.#}"));
                        }

                        var desc = FindNode<Label>(box, "Description");
                        if (desc == null)
                        {
                            _failures.Add($"{box.Name} is missing its Description label");
                        }
                        else
                        {
                            descCount++;
                            var descRect = desc.GetGlobalRect();
                            if (desc.Size.X > box.Size.X + 0.5f)
                            {
                                _failures.Add(string.Create(CultureInfo.InvariantCulture,
                                    $"{box.Name} Description width {desc.Size.X:0.#} exceeds entry width {box.Size.X:0.#}"));
                            }
                            if (descRect.End.X > boxRect.End.X + 0.5f)
                            {
                                _failures.Add(string.Create(CultureInfo.InvariantCulture,
                                    $"{box.Name} Description right edge {descRect.End.X:0.#} exceeds entry right edge {boxRect.End.X:0.#}"));
                            }
                        }
                    }

                    GD.Print(string.Create(CultureInfo.InvariantCulture,
                        $"[perkcodex] perks checked: entries={entries.Count}/{contentCount} descLabels={descCount} groups=[{string.Join(", ", groupSummary)}] scroll=(max={maxVal:0.#}, page={page:0.#}, right={scrollRect.End.X:0.#}) maxEntryRight={maxEntryRight:0.#}"));
                    Shot("02-perks-top");
                    Advance(Phase.ScrollOneThird);
                    return;
                }

                case Phase.ScrollOneThird:
                {
                    if (_frames == 2 && _scroll != null)
                        _scroll.ScrollVertical = (int)Math.Round(_maxScroll / 3.0);
                    if (_frames < 8) return;
                    _scrollOneThird = _scroll?.ScrollVertical ?? 0;
                    Check(_scrollOneThird > 0, $"expected ScrollVertical > 0 at 1/3, got {_scrollOneThird}");
                    GD.Print(string.Create(CultureInfo.InvariantCulture,
                        $"[perkcodex] scrolled 1/3: ScrollVertical={_scrollOneThird} (max={_maxScroll:0.#})"));
                    Shot("03-perks-common-uncommon");
                    Advance(Phase.ScrollTwoThirds);
                    return;
                }

                case Phase.ScrollTwoThirds:
                {
                    if (_frames == 2 && _scroll != null)
                        _scroll.ScrollVertical = (int)Math.Round(_maxScroll * 2.0 / 3.0);
                    if (_frames < 8) return;
                    _scrollTwoThirds = _scroll?.ScrollVertical ?? 0;
                    Check(_scrollTwoThirds > _scrollOneThird, $"expected ScrollVertical at 2/3 ({_scrollTwoThirds}) > 1/3 ({_scrollOneThird})");
                    GD.Print(string.Create(CultureInfo.InvariantCulture,
                        $"[perkcodex] scrolled 2/3: ScrollVertical={_scrollTwoThirds} (max={_maxScroll:0.#})"));
                    Shot("04-perks-uncommon");
                    Advance(Phase.ScrollEnd);
                    return;
                }

                case Phase.ScrollEnd:
                {
                    if (_frames == 2 && _scroll != null)
                        _scroll.ScrollVertical = (int)Math.Ceiling(_maxScroll);
                    if (_frames < 8) return;
                    int scrollEnd = _scroll?.ScrollVertical ?? 0;
                    Check(scrollEnd > _scrollTwoThirds, $"expected ScrollVertical at end ({scrollEnd}) > 2/3 ({_scrollTwoThirds})");
                    GD.Print(string.Create(CultureInfo.InvariantCulture,
                        $"[perkcodex] scrolled end: ScrollVertical={scrollEnd} (max={_maxScroll:0.#})"));
                    Shot("05-perks-rare-end");
                    Advance(Phase.PressBack);
                    return;
                }

                case Phase.PressBack:
                {
                    if (_frames == 2)
                    {
                        var backButton = FindNode<BaseButton>(Panel, "PerksBackButton");
                        if (backButton == null || !backButton.IsVisibleInTree())
                        {
                            _failures.Add("PerksBackButton not found or not visible");
                            Finish();
                            return;
                        }
                        backButton.EmitSignal(BaseButton.SignalName.Pressed);
                    }
                    if (_frames < 8) return;
                    Check(Menu.View == MainMenuView.Home, $"expected Home view after PerksBackButton, got {Menu.View}");
                    var perksView = FindNode<Control>(Panel, "PerksView");
                    Check(perksView != null && !perksView.Visible, "PerksView remained visible after pressing Back");
                    GD.Print($"[perkcodex] back checked: view={Menu.View}");
                    Shot("06-home-after-back");
                    Advance(Phase.FinishWait);
                    return;
                }

                case Phase.FinishWait:
                {
                    if (_frames < 4) return;
                    Finish();
                    return;
                }
            }
        }

        private void Advance(Phase next)
        {
            _phase = next;
            _frames = 0;
        }

        private void Check(bool ok, string failure)
        {
            if (!ok) _failures.Add(failure);
        }

        private void CheckGlyphs(string screenName)
        {
            string missing = FontCheck.MissingGlyphs(Panel);
            Check(missing.Length == 0, $"{screenName}: missing glyphs \"{missing}\"");
        }

        private void Shot(string name)
        {
            DirAccess.MakeDirRecursiveAbsolute(ShotDir);
            string path = $"{ShotDir}/{name}.png";
            Harness.SaveFrame(this, path);
            GD.Print($"[perkcodex] saved {path}");
        }

        private void Finish()
        {
            _phase = Phase.Done;
            if (_failures.Count == 0) GD.Print("[perkcodex] PERKCODEX OK");
            else foreach (string f in _failures) GD.PrintErr("[perkcodex] PERKCODEX FAIL: " + f);
            GetTree().Quit(_failures.Count == 0 ? 0 : 1);
        }

        private static T? FindNode<T>(Node root, string name) where T : Node
        {
            foreach (Node child in root.GetChildren())
            {
                if (child is T typed && child.Name == name) return typed;
                var found = FindNode<T>(child, name);
                if (found != null) return found;
            }
            return null;
        }

        private static void CollectPrefix(Node root, string prefix, List<Control> results)
        {
            foreach (Node child in root.GetChildren())
            {
                if (child is Control ctrl && child.Name.ToString().StartsWith(prefix, StringComparison.Ordinal))
                    results.Add(ctrl);
                CollectPrefix(child, prefix, results);
            }
        }
    }
}
