using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.App
{
    /// <summary>
    /// Flag-gated single- and two-client verification and screenshot driver for Perk choice mode (ML-50 part 1).
    /// Host (<c>--perk-choice-shot [--shots=DIR] [--port=N --wait-players=2] [--playtest-perks=ID]</c>):
    /// 1. Waits for <see cref="WaitPlayers"/> in Lobby, verifies Perk choice starts OFF, toggles it ON via
    ///    <see cref="ClientRuntime.TogglePerkChoice"/>, verifies Lobby plate + keys + zero tracker overflow
    ///    (<c>perk-choice-lobby.png</c>), starts the run, and readies into <see cref="RunPhase.Delivery"/>.
    /// 2. Places the host on open Larch Lane (and in two-client mode, places the guest at an angle clear of
    ///    the host's sightline), fells a Horned Giant ~4.2 m ahead with a guaranteed perk drop, verifies the
    ///    drop is rarity-only (<c>IsChoice == true</c>, <c>Perk == null</c>, visible 3D label <c>"RARE PERK"</c>
    ///    in front of the camera), and saves <c>perk-choice-drop.png</c>.
    /// 3. Walks the host onto the drop to open the real-time <see cref="PerkChooserPanel"/>, verifies all
    ///    listed options match the drop's rarity and the match tick keeps advancing (not paused), and saves
    ///    <c>perk-choice-chooser.png</c>. In two-client mode, waits for the guest to walk onto the same drop
    ///    and open their chooser too before confirming so the multiplayer race is exercised live.
    /// 4. Confirms a perk (<c>postal_sprint</c> by default), verifies the drop is consumed, the perk is granted,
    ///    the chooser closes (on both host and guest), and the HUD pickup toast is shown
    ///    (<c>perk-choice-toast.png</c>), then exits with <c>PERK CHOICE SHOTS OK</c>.
    /// Guest (<c>--perk-choice-guest --join=127.0.0.1:N [--shots=DIR]</c>):
    /// joins the host, readies through Prep, captures the rarity-only ground drop (<c>perk-choice-guest-drop.png</c>),
    /// walks onto the drop to open its own chooser (<c>perk-choice-guest-chooser.png</c>), verifies the chooser
    /// auto-closes when the host wins the race and shows the pickup toast (<c>perk-choice-guest-toast.png</c>),
    /// and exits with <c>PERK CHOICE GUEST OK</c>.
    /// </summary>
    public partial class PerkChoiceShotDriver : Node
    {
        private enum HostStep
        {
            WaitPlayers,
            WaitLobbyToggle,
            LobbyFlush,
            WaitDelivery,
            SpawnDrop,
            WaitDrop,
            DropAimFlush,
            DropFlush,
            WaitGuestDrop,
            WalkToDrop,
            ChooserFlush,
            WaitGuestChooser,
            WaitToast,
            ToastFlush,
            WaitGuestDone,
            Done,
        }

        private enum GuestStep
        {
            WaitLobbyReady,
            WaitDropReady,
            DropAimFlush,
            DropFlush,
            WaitOpenChooserSignal,
            WalkToChooser,
            ChooserFlush,
            WaitRaceResolved,
            ToastFlush,
            Done,
        }

        // Host, guest, and drop form an open triangle on cobblestone Larch Lane (z=26..30 m, open gap between 1/2 and 3/4):
        // both players stand ~4.2 m from the drop (> 2.5 m pickup range) and ~40° off each other's sightline so neither
        // player's body or name tag sits behind the crystal or its floating rarity label.
        private const float HostStandX = 27.3f, HostStandZ = 26.4f;
        private const float DropX = 30.5f, DropZ = 29.1f;
        private const float GuestStandX = 33.7f, GuestStandZ = 26.4f;
        private const int DropAimFrames = 24;
        private const int MaxStepFrames = 600;
        private const int MaxWaitFrames = 60 * 120;
        private const int FlushFrames = 4;

        private static readonly string[] SignalFiles =
        {
            "perk-choice-drop-ready",
            "perk-choice-guest-drop-done",
            "perk-choice-open-guest",
            "perk-choice-guest-chooser-open",
            "perk-choice-guest-done",
        };

        public string? ShotDir;
        public int WaitPlayers = 1;
        public bool Guest;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private readonly HudBounds _hudBounds = new HudBounds();

        private HostStep _hostStep = HostStep.WaitPlayers;
        private GuestStep _guestStep = GuestStep.WaitLobbyReady;
        private int _frames;
        private bool _toggleSent;
        private bool _startSent;
        private bool _readySent;
        private uint _dropId;
        private PerkRarity _dropRarity;
        private uint _chooserOpenedTick;
        private PerkDef? _chosenPerk;
        private bool _confirmSent;
        private string _effectiveShotDir = "";
        private EntityId _guestId;

        private bool TwoClient => WaitPlayers >= 2;

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            if (!TwoClient && !Guest) _session.FixedTicksPerFrame = 3;
            _effectiveShotDir = string.IsNullOrWhiteSpace(ShotDir) ? "/tmp/perk-choice-shots" : ShotDir;
            DirAccess.MakeDirRecursiveAbsolute(_effectiveShotDir);
            if (!Guest)
            {
                foreach (string name in SignalFiles) TryDelete(SignalPath(name));
            }
        }

        public override void _Ready() => GetTree().ProcessFrame += CheckHudBounds;

        public override void _ExitTree()
        {
            if (IsInsideTree() && GetTree() != null) GetTree().ProcessFrame -= CheckHudBounds;
        }

        private void CheckHudBounds()
        {
            bool done = Guest ? _guestStep == GuestStep.Done : _hostStep == HostStep.Done;
            var world = _session?.Client.World;
            if (done || world == null || !world.HasLocal || _screen == null || !_screen.IsInsideTree()
                || _screen.World.Map != world.Map || _screen.Hud == null || !_screen.Hud.IsInsideTree())
                return;
            if (_screen.Hud.GetParent() is Node uiLayer) _hudBounds.Check(uiLayer, _failures);
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { }
        }

        private string SignalPath(string name) => Path.Combine(_effectiveShotDir, name);
        private void WriteSignal(string name, string content = "ok") => File.WriteAllText(SignalPath(name), content);
        private bool HasSignal(string name) => File.Exists(SignalPath(name));

        private void Check(bool ok, string failure)
        {
            if (!ok) _failures.Add(failure);
        }

        private void AdvanceHost(HostStep next)
        {
            _hostStep = next;
            _frames = 0;
        }

        private void AdvanceGuest(GuestStep next)
        {
            _guestStep = next;
            _frames = 0;
        }

        private void SaveShot(string name)
        {
            string path = Path.Combine(_effectiveShotDir, name + ".png");
            if (DisplayServer.GetName() == "headless")
            {
                GD.Print($"[perk-choice] headless (no PNG rendered): {path}");
                return;
            }
            Harness.SaveFrame(this, path);
            GD.Print($"[perk-choice] saved {path}");
        }

        private void FailHostNow(string reason)
        {
            _failures.Add(reason);
            _hostStep = HostStep.Done;
            Harness.Finish(this, _failures, ok: "PERK CHOICE SHOTS OK", fail: "[perk-choice] FAIL ");
        }

        private void FailGuestNow(string reason)
        {
            _failures.Add(reason);
            _guestStep = GuestStep.Done;
            Harness.Finish(this, _failures, ok: "PERK CHOICE GUEST OK", fail: "[perk-choice] FAIL ");
        }

        public override void _Process(double delta)
        {
            if (Guest)
            {
                if (_guestStep == GuestStep.Done) return;
                GuestProcess();
            }
            else
            {
                if (_hostStep == HostStep.Done) return;
                HostProcess();
            }
        }

        // ---------------------------------------------------------------- host

        private void HostProcess()
        {
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal || _screen.World.Map != world.Map) return;
            var hud = _screen.Hud;
            hud.Refresh();
            _screen.PerkChooser.RefreshNow();

            int limit = _hostStep is HostStep.WaitPlayers or HostStep.WaitGuestDrop or HostStep.WaitGuestChooser or HostStep.WaitGuestDone
                ? MaxWaitFrames : MaxStepFrames;
            if (++_frames > limit)
            {
                FailHostNow($"host step {_hostStep} timed out (phase={world.Global.Phase}, perkChoice={world.Global.PerkChoice}, drops={world.PerkDrops.Count}, chooserOpen={world.PerkChoiceOpen}, toast=\"{hud.PerkToastText}\")");
                return;
            }

            switch (_hostStep)
            {
                case HostStep.WaitPlayers:
                {
                    if (world.Global.Phase != RunPhase.Lobby) return;
                    if (server.Players.Count < WaitPlayers || world.Players.Count < WaitPlayers) return;
                    if (_frames < 6) return;
                    if (TwoClient)
                    {
                        foreach (var p in server.Players)
                            if (p.Id != world.LocalId) { _guestId = p.Id; break; }
                    }
                    Check(!server.Run.PerkChoice && !world.Global.PerkChoice, "Perk choice should start OFF by default in Lobby");
                    if (!_toggleSent)
                    {
                        Check(client.TogglePerkChoice() != 0, "host TogglePerkChoice returned 0 in Lobby");
                        _toggleSent = true;
                    }
                    AdvanceHost(HostStep.WaitLobbyToggle);
                    return;
                }

                case HostStep.WaitLobbyToggle:
                {
                    if (!server.Run.PerkChoice || !world.Global.PerkChoice) return;
                    if (_frames < 4) return;
                    hud.Refresh();
                    Check(hud.WorldText.EndsWith(" · Perk choice", StringComparison.Ordinal),
                        $"expected Lobby plate to end with \" · Perk choice\", got \"{hud.WorldText}\"");
                    Check(hud.ModeKeysText.Contains("[L] turn perk choice off", StringComparison.Ordinal),
                        $"expected Lobby keys line to contain \"[L] turn perk choice off\", got \"{hud.ModeKeysText}\"");
                    var overflows = hud.TrackerOverflows.ToList();
                    Check(overflows.Count == 0, $"Lobby tracker overflow: {string.Join(" | ", overflows)}");
                    Check(hud.TrackerFits(HudText.WorldKeys), $"WorldKeys overflows tracker plate: \"{HudText.WorldKeys}\"");
                    Check(hud.TrackerFits(HudText.ModeKeys(world)), $"ModeKeys overflows tracker plate: \"{HudText.ModeKeys(world)}\"");
                    // Also verify worst-case Lobby plate & keys combinations fit inside TrackerWidth.
                    Check(hud.TrackerFits("[P] leave practice · [O] daily · [I] FFA · [L] turn perk choice off"),
                        "worst-case Practice + PerkChoice ModeKeys overflows tracker plate");
                    Check(hud.TrackerFits("Daily 2026-11-27 · Perk choice"),
                        "worst-case Daily + PerkChoice WorldTracker overflows tracker plate");
                    Check(hud.TrackerFits("Large Island · PM1-LARGE-FFFFFFFF · Perk choice"),
                        "worst-case Large Island + PerkChoice WorldTracker overflows tracker plate");
                    Check(hud.TrackerFits("Practice · 2 shifts, no raid, no XP · Perk choice"),
                        "worst-case Practice + PerkChoice WorldTracker overflows tracker plate");
                    Check(hud.TrackerFits("Test Street (M0) · PM1-TEST-FFFFFFFF · Perk choice"),
                        "worst-case Test Street + PerkChoice WorldTracker overflows tracker plate");
                    Check(FontCheck.MissingGlyphs(hud).Length == 0, $"missing Lobby HUD glyphs: {FontCheck.MissingGlyphs(hud)}");
                    SaveShot("perk-choice-lobby");
                    AdvanceHost(HostStep.LobbyFlush);
                    return;
                }

                case HostStep.LobbyFlush:
                {
                    if (_frames < FlushFrames) return;
                    if (!_startSent)
                    {
                        Check(client.StartRun() != 0, "StartRun returned 0");
                        _startSent = true;
                    }
                    AdvanceHost(HostStep.WaitDelivery);
                    return;
                }

                case HostStep.WaitDelivery:
                {
                    if (world.Global.Phase == RunPhase.Prep && !_readySent && !world.LocalReady)
                    {
                        client.SetReady(true);
                        _readySent = true;
                    }
                    if (world.Global.Phase != RunPhase.Delivery || server.Run.Phase != RunPhase.Delivery) return;
                    Check(server.Run.PerkChoice && world.Global.PerkChoice, "Perk choice flag was not copied into active run");
                    AdvanceHost(HostStep.SpawnDrop);
                    return;
                }

                case HostStep.SpawnDrop:
                {
                    if (_frames < 4) return;
                    var host = server.GetPlayer(world.LocalId);
                    if (host == null) { FailHostNow("host player missing on server"); return; }
                    host.Move.X = HostStandX;
                    host.Move.Z = HostStandZ;
                    host.Move.Y = server.Map.HeightAt(HostStandX, HostStandZ);
                    if (TwoClient && !_guestId.IsNone && server.GetPlayer(_guestId) is { } guest)
                    {
                        guest.Move.X = GuestStandX;
                        guest.Move.Z = GuestStandZ;
                        guest.Move.Y = server.Map.HeightAt(GuestStandX, GuestStandZ);
                    }

                    var giant = server.SpawnEnemy(_session.Content.Enemy("giant"), DropX, DropZ);
                    if (giant == null) { FailHostNow("could not spawn Horned Giant"); return; }
                    giant.GuaranteedPerkDrop = true;
                    server.DamageEnemy(giant, 99999f, host);
                    Check(server.PerkDrops.Count == 1, $"expected 1 perk drop on server, got {server.PerkDrops.Count}");
                    if (server.PerkDrops.Count == 0) { FailHostNow("guaranteed choice drop did not spawn"); return; }
                    var drop = server.PerkDrops[0];
                    _dropId = drop.Id;
                    _dropRarity = drop.Rarity;
                    Check(drop.IsChoice && drop.Perk == null, $"expected server choice drop with null Perk, got IsChoice={drop.IsChoice}, Perk={drop.Perk?.Id}");
                    AdvanceHost(HostStep.WaitDrop);
                    return;
                }

                case HostStep.WaitDrop:
                {
                    if (!world.PerkDrops.TryGetValue(_dropId, out var drop)) return;
                    AimAtDrop(client, world, drop);
                    if (_screen.Effects.PerkDropViewCount < 1 || !LocalSettledAt(world, HostStandX, HostStandZ)) return;
                    AdvanceHost(HostStep.DropAimFlush);
                    return;
                }

                case HostStep.DropAimFlush:
                {
                    if (!world.PerkDrops.TryGetValue(_dropId, out var drop)) { FailHostNow("drop vanished before host drop shot"); return; }
                    AimAtDrop(client, world, drop);
                    var label = _screen.Effects.PerkDropLabel(_dropId);
                    if (_frames < DropAimFrames || !DropPoppedIn(label) || (_frames < 45 && label != null && label.Shown < 0.95f)) return;

                    string wantLabel = HudText.PerkChoiceDropLabel(_dropRarity);
                    string actualLabel = _screen.Effects.PerkDropLabelText(_dropId);
                    Check(drop.IsChoice && drop.Perk == null && drop.Rarity == _dropRarity,
                        $"client drop should be rarity-only {_dropRarity}, got IsChoice={drop.IsChoice}, Perk={drop.Perk?.Id}, Rarity={drop.Rarity}");
                    Check(actualLabel == wantLabel, $"expected 3D ground label \"{wantLabel}\", got \"{actualLabel}\"");
                    foreach (var perkDef in world.Content.Perks)
                        Check(!actualLabel.Contains(perkDef.Name, StringComparison.OrdinalIgnoreCase),
                            $"ground choice drop label leaked perk name \"{perkDef.Name}\": \"{actualLabel}\"");
                    Check(!world.PerkChoiceOpen && !_screen.PerkChooser.Visible, "host chooser opened while standing outside pickup range");
                    CheckDropLabelVisible("host", world, drop);
                    Check(FontCheck.MissingGlyphs(hud).Length == 0, $"missing HUD glyphs at drop: {FontCheck.MissingGlyphs(hud)}");
                    SaveShot("perk-choice-drop");
                    AdvanceHost(HostStep.DropFlush);
                    return;
                }

                case HostStep.DropFlush:
                {
                    if (world.PerkDrops.TryGetValue(_dropId, out var drop)) AimAtDrop(client, world, drop);
                    if (_frames < FlushFrames) return;
                    if (TwoClient)
                    {
                        WriteSignal("perk-choice-drop-ready", _dropId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        AdvanceHost(HostStep.WaitGuestDrop);
                    }
                    else
                    {
                        AdvanceHost(HostStep.WalkToDrop);
                    }
                    return;
                }

                case HostStep.WaitGuestDrop:
                {
                    if (!HasSignal("perk-choice-guest-drop-done")) return;
                    AdvanceHost(HostStep.WalkToDrop);
                    return;
                }

                case HostStep.WalkToDrop:
                {
                    if (world.ActivePerkChoice == null)
                    {
                        if (world.PerkDrops.TryGetValue(_dropId, out var drop))
                        {
                            var to = new Vector2(drop.X - world.Local.X, drop.Z - world.Local.Z);
                            if (to.Length() > 0.2f)
                            {
                                to = to.Normalized();
                                client.Input.MoveX = to.X;
                                client.Input.MoveZ = to.Y;
                                client.Input.YawRadians = MathF.Atan2(-to.X, -to.Y);
                                client.Input.PitchRadians = 0f;
                            }
                        }
                        return;
                    }
                    client.Input.MoveX = 0f;
                    client.Input.MoveZ = 0f;
                    client.Input.Buttons = InputButtons.None;
                    _screen.PerkChooser.RefreshNow();
                    if (!_screen.PerkChooser.Visible) return;
                    _chooserOpenedTick = server.Tick;
                    AdvanceHost(HostStep.ChooserFlush);
                    return;
                }

                case HostStep.ChooserFlush:
                {
                    if (_frames < 8) return;
                    var choice = world.ActivePerkChoice;
                    Check(choice != null && _screen.PerkChooser.Visible, "PerkChooserPanel did not stay open");
                    if (choice == null) { FailHostNow("ActivePerkChoice disappeared before screenshot"); return; }
                    Check(!server.Paused && !world.Paused, "Perk chooser must not pause the game");
                    Check(server.Tick > _chooserOpenedTick, $"match tick did not advance while chooser was open ({_chooserOpenedTick} -> {server.Tick})");
                    Check(_screen.PerkChooser.TitleText == HudText.PerkChooserTitle(_dropRarity),
                        $"unexpected chooser title \"{_screen.PerkChooser.TitleText}\"");
                    Check(_screen.PerkChooser.OptionCount == choice.Options.Count && choice.Options.Count > 0,
                        $"chooser row count {_screen.PerkChooser.OptionCount} != options {choice.Options.Count}");
                    foreach (var opt in choice.Options)
                        Check(opt.Rarity == _dropRarity, $"chooser offered wrong rarity perk {opt.Id} ({opt.Rarity} != {_dropRarity})");
                    Check(FontCheck.MissingGlyphs(_screen.PerkChooser).Length == 0,
                        $"missing chooser glyphs: {FontCheck.MissingGlyphs(_screen.PerkChooser)}");
                    SaveShot("perk-choice-chooser");
                    if (TwoClient)
                    {
                        WriteSignal("perk-choice-open-guest");
                        AdvanceHost(HostStep.WaitGuestChooser);
                    }
                    else
                    {
                        ConfirmOnHost(choice);
                        AdvanceHost(HostStep.WaitToast);
                    }
                    return;
                }

                case HostStep.WaitGuestChooser:
                {
                    if (!HasSignal("perk-choice-guest-chooser-open")) return;
                    var choice = world.ActivePerkChoice;
                    if (choice == null) { FailHostNow("host chooser closed before confirming in two-client race"); return; }
                    ConfirmOnHost(choice);
                    AdvanceHost(HostStep.WaitToast);
                    return;
                }

                case HostStep.WaitToast:
                {
                    if (world.PerkChoiceOpen || _screen.PerkChooser.Visible) return;
                    if (world.PerkDrops.ContainsKey(_dropId) || server.PerkDrops.Count > 0) return;
                    if (hud.PerkToastText.Length == 0) return;
                    if (_frames < 6) return;
                    var chosen = _chosenPerk!;
                    bool hasPerk = chosen.Team ? world.TeamPerks.Contains(chosen) : world.LocalPerks.Contains(chosen);
                    Check(hasPerk, $"confirmed perk {chosen.Id} not present in client perks");
                    string wantToast = HudText.PerkToastHeadline(world, world.LocalId, chosen);
                    Check(hud.PerkToastText == wantToast, $"expected toast \"{wantToast}\", got \"{hud.PerkToastText}\"");
                    Check(FontCheck.MissingGlyphs(hud).Length == 0, $"missing HUD glyphs on toast: {FontCheck.MissingGlyphs(hud)}");
                    SaveShot("perk-choice-toast");
                    AdvanceHost(HostStep.ToastFlush);
                    return;
                }

                case HostStep.ToastFlush:
                {
                    if (_frames < FlushFrames) return;
                    if (TwoClient) AdvanceHost(HostStep.WaitGuestDone);
                    else
                    {
                        AdvanceHost(HostStep.Done);
                        Harness.Finish(this, _failures, ok: "PERK CHOICE SHOTS OK", fail: "[perk-choice] FAIL ");
                    }
                    return;
                }

                case HostStep.WaitGuestDone:
                {
                    if (!HasSignal("perk-choice-guest-done")) return;
                    AdvanceHost(HostStep.Done);
                    Harness.Finish(this, _failures, ok: "PERK CHOICE SHOTS OK", fail: "[perk-choice] FAIL ");
                    return;
                }
            }
        }

        private static void AimAtDrop(ClientRuntime client, ClientWorld world, ClientPerkDrop drop)
        {
            float y = world.Map.HeightAt(drop.X, drop.Z);
            ViewRay.Aim(world.Local, drop.X, y + 1.25f, drop.Z, out client.Input.YawRadians, out client.Input.PitchRadians);
        }

        private bool LocalSettledAt(ClientWorld world, float x, float z, float tol = 0.6f)
        {
            if (MathF.Abs(world.Local.X - x) > tol || MathF.Abs(world.Local.Z - z) > tol) return false;
            var view = _screen.Players.LocalView;
            return view != null && MathF.Abs(view.Position.X - x) <= tol && MathF.Abs(view.Position.Z - z) <= tol;
        }

        private static bool DropPoppedIn(PerformativeMail.Client.Presentation.SizedLabel3D? label) =>
            label != null && label.GetParent() is Node3D root && root.Scale.Y >= 0.99f;

        private void CheckDropLabelVisible(string who, ClientWorld world, ClientPerkDrop drop)
        {
            var camera = _screen.Camera;
            var label = _screen.Effects.PerkDropLabel(_dropId);
            Check(label != null && label.IsVisibleInTree(), $"{who}: PerkLabel node missing or not visible in tree");
            if (label == null) return;
            var rect = GetViewport().GetVisibleRect();
            var labelPos = label.GlobalPosition;
            bool labelInFront = !camera.IsPositionBehind(labelPos);
            Check(labelInFront, $"{who}: PerkLabel is behind the camera at {labelPos}");
            if (labelInFront)
            {
                var pt = camera.UnprojectPosition(labelPos);
                Check(rect.HasPoint(pt), $"{who}: PerkLabel projected off-screen at {pt} (viewport {rect.Size})");
            }
            Check(label.Target > 0.9f && label.Shown > 0.9f && label.Modulate.A > 0.9f,
                $"{who}: PerkLabel hidden or faded (target={label.Target:F2}, shown={label.Shown:F2}, alpha={label.Modulate.A:F2})");
            var crystalPos = new Vector3(drop.X, world.Map.HeightAt(drop.X, drop.Z) + 1.05f, drop.Z);
            bool crystalInFront = !camera.IsPositionBehind(crystalPos);
            Check(crystalInFront, $"{who}: perk drop crystal is behind the camera");
            if (crystalInFront)
            {
                var cpt = camera.UnprojectPosition(crystalPos);
                Check(rect.HasPoint(cpt), $"{who}: perk drop crystal projected off-screen at {cpt} (viewport {rect.Size})");
            }
        }

        private void ConfirmOnHost(ClientPerkChoice choice)
        {
            if (_confirmSent) return;
            _confirmSent = true;
            _chosenPerk = choice.Options.FirstOrDefault(p => p.Id == "postal_sprint") ?? choice.Options[0];
            uint req = _screen.PerkChooser.ConfirmByPerkId(_chosenPerk.Id);
            Check(req != 0, $"ConfirmByPerkId({_chosenPerk.Id}) returned 0");
        }

        // ---------------------------------------------------------------- guest

        private void GuestProcess()
        {
            var client = _session.Client;
            var world = client.World;
            if (world == null || !world.HasLocal || _screen.World.Map != world.Map) return;
            var hud = _screen.Hud;
            hud.Refresh();
            _screen.PerkChooser.RefreshNow();

            if (++_frames > MaxWaitFrames)
            {
                FailGuestNow($"guest step {_guestStep} timed out (phase={world.Global.Phase}, drops={world.PerkDrops.Count}, chooserOpen={world.PerkChoiceOpen}, toast=\"{hud.PerkToastText}\")");
                return;
            }

            switch (_guestStep)
            {
                case GuestStep.WaitLobbyReady:
                {
                    if (world.Global.Phase == RunPhase.Prep && !_readySent && !world.LocalReady)
                    {
                        client.SetReady(true);
                        _readySent = true;
                    }
                    if (world.Global.Phase != RunPhase.Delivery) return;
                    Check(world.Global.PerkChoice, "guest did not receive Global.PerkChoice == true");
                    AdvanceGuest(GuestStep.WaitDropReady);
                    return;
                }

                case GuestStep.WaitDropReady:
                {
                    if (!HasSignal("perk-choice-drop-ready")) return;
                    if (_dropId == 0 && uint.TryParse(File.ReadAllText(SignalPath("perk-choice-drop-ready")).Trim(), out uint parsed))
                        _dropId = parsed;
                    if (_dropId == 0 || !world.PerkDrops.TryGetValue(_dropId, out var drop)) return;
                    if (_screen.Effects.PerkDropViewCount < 1 || !LocalSettledAt(world, GuestStandX, GuestStandZ)) return;
                    AimAtDrop(client, world, drop);
                    AdvanceGuest(GuestStep.DropAimFlush);
                    return;
                }

                case GuestStep.DropAimFlush:
                {
                    if (!world.PerkDrops.TryGetValue(_dropId, out var drop)) { FailGuestNow("drop vanished before guest drop shot"); return; }
                    AimAtDrop(client, world, drop);
                    var label = _screen.Effects.PerkDropLabel(_dropId);
                    if (_frames < DropAimFrames || !DropPoppedIn(label) || (_frames < 45 && label != null && label.Shown < 0.95f)) return;

                    _dropRarity = drop.Rarity;
                    string wantLabel = HudText.PerkChoiceDropLabel(_dropRarity);
                    string actualLabel = _screen.Effects.PerkDropLabelText(_dropId);
                    Check(drop.IsChoice && drop.Perk == null, "guest saw concrete perk on choice drop");
                    Check(actualLabel == wantLabel, $"guest expected ground label \"{wantLabel}\", got \"{actualLabel}\"");
                    Check(!world.PerkChoiceOpen && !_screen.PerkChooser.Visible, "guest chooser opened while standing outside pickup range");
                    CheckDropLabelVisible("guest", world, drop);
                    SaveShot("perk-choice-guest-drop");
                    AdvanceGuest(GuestStep.DropFlush);
                    return;
                }

                case GuestStep.DropFlush:
                {
                    if (world.PerkDrops.TryGetValue(_dropId, out var drop)) AimAtDrop(client, world, drop);
                    if (_frames < FlushFrames) return;
                    WriteSignal("perk-choice-guest-drop-done");
                    AdvanceGuest(GuestStep.WaitOpenChooserSignal);
                    return;
                }

                case GuestStep.WaitOpenChooserSignal:
                {
                    // While only the host opened their chooser, the guest's must stay closed!
                    Check(!world.PerkChoiceOpen && !_screen.PerkChooser.Visible, "guest chooser opened when only host walked onto the drop");
                    if (!HasSignal("perk-choice-open-guest")) return;
                    AdvanceGuest(GuestStep.WalkToChooser);
                    return;
                }

                case GuestStep.WalkToChooser:
                {
                    if (world.ActivePerkChoice == null)
                    {
                        if (world.PerkDrops.TryGetValue(_dropId, out var drop))
                        {
                            var to = new Vector2(drop.X - world.Local.X, drop.Z - world.Local.Z);
                            if (to.Length() > 0.2f)
                            {
                                to = to.Normalized();
                                client.Input.MoveX = to.X;
                                client.Input.MoveZ = to.Y;
                                client.Input.YawRadians = MathF.Atan2(-to.X, -to.Y);
                                client.Input.PitchRadians = 0f;
                            }
                        }
                        return;
                    }
                    client.Input.MoveX = 0f;
                    client.Input.MoveZ = 0f;
                    client.Input.Buttons = InputButtons.None;
                    _screen.PerkChooser.RefreshNow();
                    if (!_screen.PerkChooser.Visible) return;
                    AdvanceGuest(GuestStep.ChooserFlush);
                    return;
                }

                case GuestStep.ChooserFlush:
                {
                    if (_frames < FlushFrames) return;
                    Check(_screen.PerkChooser.TitleText == HudText.PerkChooserTitle(_dropRarity),
                        $"guest chooser title \"{_screen.PerkChooser.TitleText}\"");
                    SaveShot("perk-choice-guest-chooser");
                    WriteSignal("perk-choice-guest-chooser-open");
                    AdvanceGuest(GuestStep.WaitRaceResolved);
                    return;
                }

                case GuestStep.WaitRaceResolved:
                {
                    // Host confirms the drop -> guest's chooser closes automatically and guest sees the pickup toast!
                    if (world.PerkChoiceOpen || _screen.PerkChooser.Visible) return;
                    if (world.PerkDrops.ContainsKey(_dropId)) return;
                    if (hud.PerkToastText.Length == 0) return;
                    if (_frames < 6) return;
                    SaveShot("perk-choice-guest-toast");
                    AdvanceGuest(GuestStep.ToastFlush);
                    return;
                }

                case GuestStep.ToastFlush:
                {
                    if (_frames < FlushFrames) return;
                    WriteSignal("perk-choice-guest-done");
                    AdvanceGuest(GuestStep.Done);
                    Harness.Finish(this, _failures, ok: "PERK CHOICE GUEST OK", fail: "[perk-choice] FAIL ");
                    return;
                }
            }
        }
    }
}
