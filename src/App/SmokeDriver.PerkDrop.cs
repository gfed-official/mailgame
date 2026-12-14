using System;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim.Perks;

namespace PerformativeMail.App
{
    /// <summary>
    /// Enemy perk drop smoke check (Evan 2026-12-06, doc 01 §4, doc 09 §2.10): after the Lobby bag
    /// check, fells a Horned Giant guaranteed to drop a perk, checks the glowing 3D pickup view,
    /// walks onto it, and checks the stat grant, sparkle burst, HUD toast, HUD perk tracker and
    /// event feed.
    /// </summary>
    public partial class SmokeDriver
    {
        private const int PerkDropStepFrames = 300;
        private int _perkStep, _perkFrames;
        private uint _perkDropId;
        private PerkDef? _perkDropped;
        private bool _perkSawView;
        private int _perkBurstsBefore;

        private void StartPerkDrop()
        {
            _perkStep = 0;
            _perkFrames = 0;
            _perkDropId = 0;
            _perkDropped = null;
            _perkSawView = false;
            _perkBurstsBefore = _screen.Effects.PerkPickupsBurst;
            Enter(Stage.PerkDrop);
        }

        private void StepPerkDrop()
        {
            var client = _session.Client;
            var world = client.World!;
            var server = _session.Server!.World;
            var hud = _screen.Hud;
            var player = server.GetPlayer(world.LocalId);
            if (player == null) { Fail("the server has no player for the host"); return; }
            hud.Refresh();
            foreach (char c in FontCheck.MissingGlyphs(hud))
                if (_missingGlyphs.IndexOf(c) < 0) _missingGlyphs += c;

            if (++_perkFrames > PerkDropStepFrames)
            {
                Fail($"perk drop step {_perkStep} timed out: server drops {server.PerkDrops.Count}, client drops {world.PerkDrops.Count}, "
                    + $"views {_screen.Effects.PerkDropViewCount}, perks {world.LocalPerks.Count + world.TeamPerks.Count}, toast \"{hud.PerkToastText}\"");
                return;
            }

            switch (_perkStep)
            {
                case 0:
                {
                    if (!ClearLine(server, player.Move.X, player.Move.Z, 3.6f, out float x, out float z))
                    {
                        Fail("no clear ground beside the host for the perk-drop giant");
                        return;
                    }
                    var giant = server.SpawnEnemy(_session.Content.Enemy("giant"), x, z);
                    if (giant == null) { Fail("the server would not spawn a giant for the perk drop check"); return; }
                    giant.GuaranteedPerkDrop = true;
                    server.DamageEnemy(giant, 99999f, player);
                    Check(server.PerkDrops.Count == 1, $"killing a guaranteed-drop giant left {server.PerkDrops.Count} perk drops on the server");
                    if (server.PerkDrops.Count == 0) { Fail("guaranteed perk drop did not spawn"); return; }
                    _perkDropId = server.PerkDrops[0].Id;
                    _perkDropped = server.PerkDrops[0].Perk;
                    _perkStep = 1;
                    _perkFrames = 0;
                    break;
                }

                case 1:
                {
                    if (!world.PerkDrops.TryGetValue(_perkDropId, out var drop)) break;
                    ViewRay.Aim(world.Local, drop.X, world.Map.HeightAt(drop.X, drop.Z) + 1.15f, drop.Z, out client.Input.YawRadians, out client.Input.PitchRadians);
                    if (_screen.Effects.PerkDropViewCount >= 1) _perkSawView = true;
                    if (!_perkSawView || _perkFrames < 6) break;
                    Check(drop.Perk == _perkDropped, $"client sees perk drop {drop.Perk?.Id ?? "(choice)"}, server dropped {_perkDropped!.Id}");
                    Shot("perk-drop");
                    _perkStep = 2;
                    _perkFrames = 0;
                    break;
                }

                case 2:
                {
                    if (world.PerkDrops.TryGetValue(_perkDropId, out var drop))
                    {
                        var to = new Vector2(drop.X - world.Local.X, drop.Z - world.Local.Z);
                        if (to.Length() > 0.25f)
                        {
                            to = to.Normalized();
                            client.Input.MoveX = to.X;
                            client.Input.MoveZ = to.Y;
                        }
                        break;
                    }
                    client.Input.MoveX = 0f;
                    client.Input.MoveZ = 0f;
                    if (server.PerkDrops.Count > 0 || _screen.Effects.PerkDropViewCount > 0) break;
                    // Also clear the giant's normal loot bundle if still nearby.
                    if (world.Loot.Count > 0 || server.Loot.Count > 0)
                    {
                        WalkToLoot(world);
                        break;
                    }
                    hud.Refresh();
                    var perk = _perkDropped!;
                    bool heldServer = perk.Team ? server.TeamPerks.Contains(perk) : player.Perks.Contains(perk);
                    bool heldClient = perk.Team ? world.TeamPerks.Contains(perk) : world.LocalPerks.Contains(perk);
                    Check(heldServer && heldClient, $"picked up {perk.Id}: server={heldServer}, client={heldClient}");
                    Check(_screen.Effects.PerkPickupsBurst > _perkBurstsBefore, "picking up the perk drop played no sparkle burst");
                    string wantToast = HudText.PerkToastHeadline(world, world.LocalId, perk);
                    Check(hud.PerkToastText == wantToast, $"after perk pickup HUD toast is \"{hud.PerkToastText}\", expected \"{wantToast}\"");
                    Check(hud.PerkToastDetail == perk.Description, $"after perk pickup HUD toast detail is \"{hud.PerkToastDetail}\", expected \"{perk.Description}\"");
                    string wantTracker = HudText.PerkTracker(world);
                    Check(wantTracker.Length > 0 && hud.PerksText == wantTracker, $"after perk pickup HUD perks row is \"{hud.PerksText}\", expected \"{wantTracker}\"");
                    string wantFeed = HudText.PerkPicked(world, world.LocalId, perk);
                    Check(_session.Feed.Entries.Any(e => e.Text == wantFeed), $"the feed does not contain \"{wantFeed}\"");
                    Check(_missingGlyphs.Length == 0, $"the UI font has no glyph for: {_missingGlyphs}");
                    Shot("perk-toast");
                    GD.Print($"[smoke] perk drop: {perk.Name} ({HudText.RarityName(perk.Rarity)}) dropped by enemy, glowing pickup drawn, picked up on foot, toast \"{hud.PerkToastText}\"");
                    StartRemote();
                    break;
                }
            }
        }
    }
}
