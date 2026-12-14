using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;

namespace PerformativeMail.App
{
    /// <summary>
    /// Triggered by <c>--perk-drop-shot</c> (optionally with <c>--shots=DIR</c> and
    /// <c>--playtest-perks=ID</c>, defaulting to <c>postal_sprint</c>): places the host on Larch
    /// Lane in Delivery, fells a Horned Giant 3.8 m ahead with a guaranteed perk drop, captures
    /// <c>perk-drop.png</c> showing the glowing 3D pickup + rarity label, walks onto it to pick it
    /// up, captures <c>perk-toast.png</c> showing the HUD pickup toast + perk tracker, and exits
    /// with "SHOTS OK".
    /// </summary>
    public partial class PerkDropShotDriver : Node
    {
        private enum Step { Setup, WaitDrop, SaveDrop, WalkToDrop, WaitToast, SaveToast, Done }

        private const float StandX = 20f, StandZ = 28f;
        private const float DropX = 23.8f, DropZ = 28f;
        private const int MaxStepFrames = 300;

        public string? ShotDir;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private Step _step = Step.Setup;
        private int _frames;
        private uint _dropId;
        private PerkDef? _perk;
        private string _dropLabel = "";

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            _session.FixedTicksPerFrame = 3;
            if (!string.IsNullOrWhiteSpace(ShotDir)) DirAccess.MakeDirRecursiveAbsolute(ShotDir);
        }

        private void Check(bool ok, string failure)
        {
            if (!ok) _failures.Add(failure);
        }

        private void Advance(Step next)
        {
            _step = next;
            _frames = 0;
        }

        private void SaveShot(string name)
        {
            if (string.IsNullOrWhiteSpace(ShotDir)) return;
            string path = $"{ShotDir}/{name}.png";
            Harness.SaveFrame(this, path);
            GD.Print($"[perk-drop-shot] saved {path}");
        }

        public override void _Process(double delta)
        {
            if (_step == Step.Done) return;
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal) return;
            var hud = _screen.Hud;
            var player = server.GetPlayer(world.LocalId);
            if (player == null) return;
            hud.Refresh();

            if (++_frames > MaxStepFrames)
            {
                _failures.Add($"step {_step} timed out (drops {world.PerkDrops.Count}, views {_screen.Effects.PerkDropViewCount}, toast \"{hud.PerkToastText}\")");
                _step = Step.Done;
                Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                return;
            }

            switch (_step)
            {
                case Step.Setup:
                {
                    if (_frames < 4) return;
                    // Position the host on open Larch Lane looking east toward where the giant falls.
                    player.Move.X = StandX;
                    player.Move.Z = StandZ;
                    var giant = server.SpawnEnemy(_session.Content.Enemy("giant"), DropX, DropZ);
                    if (giant == null)
                    {
                        _failures.Add("could not spawn Horned Giant");
                        Advance(Step.Done);
                        Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                        return;
                    }
                    giant.GuaranteedPerkDrop = true;
                    server.DamageEnemy(giant, 99999f, player);
                    Check(server.PerkDrops.Count == 1, $"expected 1 perk drop on server, got {server.PerkDrops.Count}");
                    if (server.PerkDrops.Count > 0)
                    {
                        _dropId = server.PerkDrops[0].Id;
                        _perk = server.PerkDrops[0].Perk;
                        if (_perk != null) _dropLabel = HudText.PerkDropLabel(_perk);
                    }
                    Advance(Step.WaitDrop);
                    return;
                }

                case Step.WaitDrop:
                {
                    if (!world.PerkDrops.TryGetValue(_dropId, out var drop)) return;
                    float y = world.Map.HeightAt(drop.X, drop.Z);
                    ViewRay.Aim(world.Local, drop.X, y + 1.1f, drop.Z, out client.Input.YawRadians, out client.Input.PitchRadians);
                    // Wait for the drop pop-in animation and player teleport reconciliation to settle cleanly.
                    if (_screen.Effects.PerkDropViewCount < 1 || MathF.Abs(world.Local.X - StandX) > 0.5f || _frames < 18) return;
                    Check(FontCheck.MissingGlyphs(hud).Length == 0, $"missing HUD glyphs: {FontCheck.MissingGlyphs(hud)}");
                    SaveShot("perk-drop");
                    Advance(Step.SaveDrop);
                    return;
                }

                case Step.SaveDrop:
                    if (_frames < 2) return;
                    Advance(Step.WalkToDrop);
                    return;

                case Step.WalkToDrop:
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
                        return;
                    }
                    client.Input.MoveX = 0f;
                    client.Input.MoveZ = 0f;
                    client.Input.Buttons = InputButtons.None;
                    if (world.LocalPerks.Count + world.TeamPerks.Count < 1) return;
                    Advance(Step.WaitToast);
                    return;
                }

                case Step.WaitToast:
                {
                    if (_frames < 4) return;
                    hud.Refresh();
                    var perk = _perk!;
                    string wantToast = HudText.PerkToastHeadline(world, world.LocalId, perk);
                    Check(hud.PerkToastText == wantToast, $"HUD toast is \"{hud.PerkToastText}\", expected \"{wantToast}\"");
                    Check(hud.PerkToastDetail == perk.Description, $"HUD toast detail is \"{hud.PerkToastDetail}\", expected \"{perk.Description}\"");
                    Check(hud.PerksText.Length > 0 && hud.PerksText == HudText.PerkTracker(world), $"HUD perks row is \"{hud.PerksText}\"");
                    Check(_screen.Effects.PerkPickupsBurst >= 1, "perk pickup sparkle burst did not play");
                    Check(FontCheck.MissingGlyphs(hud).Length == 0, $"missing HUD glyphs: {FontCheck.MissingGlyphs(hud)}");
                    SaveShot("perk-toast");
                    Advance(Step.SaveToast);
                    return;
                }

                case Step.SaveToast:
                    if (_frames < 2) return;
                    GD.Print($"[perk-drop-shot] drop=\"{_dropLabel}\", toast=\"{hud.PerkToastText}\", tracker=\"{hud.PerksText}\"");
                    _step = Step.Done;
                    Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: 0.15);
                    return;
            }
        }
    }
}
