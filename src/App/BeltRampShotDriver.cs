using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.App
{
    /// <summary>
    /// Triggered by <c>--belt-ramp-shot</c> (with <c>--shots=DIR</c>): builds a 2-level belt ramp crossing
    /// over Larch Lane (ramp 0→1, level-1 elevated belts over the street, ramp 1→2, level-2 elevated belts)
    /// with live mail riding up both ramps, walks the host up onto the level-2 belt, captures
    /// <c>belt-ramps.png</c> (first-person view standing on level 2 looking down the ramps) and
    /// <c>belt-ramps-side.png</c> (3/4 side elevation showing the 2-level trestles and mail), and exits with "SHOTS OK".
    /// </summary>
    public partial class BeltRampShotDriver : Node
    {
        private enum Step { Setup, WalkUp, WaitTop, SaveTop, SideView, StreetView, Finish, Done }

        private const int MaxStepFrames = 300;

        public string? ShotDir;
        /// <summary>Two-client runs (<c>--wait-players=2</c>): the build starts once this many players are in, so a guest sees the same line.</summary>
        public int WaitPlayers = 1;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private Step _step = Step.Setup;
        private int _frames;
        private int _col = -1;
        private bool _walking;
        private int _midFrames = -1;
        private uint _nextMailId = 980100;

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
            GD.Print($"[belt-ramp-shot] saved {path}");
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

            if (_step == Step.Setup && _session.Server!.PlayerCount < WaitPlayers)
            {
                if (_frames % 60 == 0) GD.Print($"[belt-ramp-shot] waiting for {WaitPlayers} players: {_session.Server!.PlayerCount} in");
                return;
            }

            if (++_frames > MaxStepFrames)
            {
                _failures.Add($"step {_step} timed out (col={_col}, local=({world.Local.X:0.00},{world.Local.Y:0.00},{world.Local.Z:0.00}), grounded={world.Local.Grounded})");
                _step = Step.Done;
                Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                return;
            }

            switch (_step)
            {
                case Step.Setup:
                {
                    if (_frames < 4) return;
                    var map = world.Map;
                    var ramp = _session.Content.Building("belt_mk1_ramp");
                    var elevated = _session.Content.Building("belt_mk1_elevated");
                    for (int cx = 14; cx < map.Cols - 2; cx++)
                    {
                        if (BuildRules.CheckTile(map, server.Constructs, cx, 10) != OpResult.Ok) continue;
                        if (BuildRules.CheckPlacement(map, server.Constructs, ramp, cx, 11, 1) != OpResult.Ok) continue;
                        if (BuildRules.CheckTile(map, server.Constructs, cx, 13, onStreet: true) != OpResult.Ok) continue;
                        if (BuildRules.CheckTile(map, server.Constructs, cx, 14, onStreet: true) != OpResult.Ok) continue;
                        if (BuildRules.CheckPlacement(map, server.Constructs, ramp, cx, 15, 1) != OpResult.Ok) continue;
                        if (BuildRules.CheckTile(map, server.Constructs, cx, 17, onStreet: true) != OpResult.Ok) continue;
                        if (BuildRules.CheckTile(map, server.Constructs, cx, 18, onStreet: true) != OpResult.Ok) continue;
                        _col = cx;
                        break;
                    }
                    if (_col < 0)
                    {
                        _failures.Add("no open column across Larch Lane for 2-level belt ramp shot");
                        Advance(Step.Done);
                        Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                        return;
                    }

                    server.PutUp(ramp, _col, 11, 1);     // 11..12: 0 -> 1
                    server.PutUp(elevated, _col, 13, 1); // 13: level 1 (Larch Lane)
                    server.PutUp(elevated, _col, 14, 1); // 14: level 1 (Larch Lane)
                    server.PutUp(ramp, _col, 15, 1);     // 15..16: 1 -> 2
                    server.PutUp(elevated, _col, 17, 1); // 17: level 2
                    server.PutUp(elevated, _col, 18, 1); // 18: level 2
                    server.Belts.Compile();

                    // Place live mail pieces across the line so letters and parcels are riding up both ramps.
                    FeedMail(server, map);

                    // Stand the host on the ground approach before Ramp 1 to walk all the way up to level 2.
                    player.Move.X = BuildRules.TileCentre(_col);
                    player.Move.Z = BuildRules.TileCentre(10);
                    player.Move.Y = map.HeightAt(player.Move.X, player.Move.Z);
                    player.Move.VelY = 0f;
                    player.Move.Grounded = true;
                    _walking = false;
                    Advance(Step.WalkUp);
                    return;
                }

                case Step.WalkUp:
                {
                    if (!_walking)
                    {
                        if (world.Constructs.BeltInLevel(_col, 18) != 4
                            || MathF.Abs(world.Local.Z - BuildRules.TileCentre(10)) > 0.3f
                            || _frames < 6) return;
                        _walking = true;
                    }
                    client.Input.MoveX = 0f;
                    client.Input.MoveZ = 1f;
                    client.Input.YawRadians = MathF.PI;
                    client.Input.PitchRadians = -0.15f;
                    if (_frames % 12 == 0) FeedMail(server, world.Map);
                    // Halfway up the first ramp the host stops and stands on the slope for a picture.
                    if (_midFrames < 0 && world.Local.Z >= BuildRules.TileCentre(12)) _midFrames = 0;
                    if (_midFrames >= 0 && _midFrames < 20)
                    {
                        client.Input.MoveZ = 0f;
                        _frames--;
                        if (++_midFrames == 20)
                        {
                            _screen.Constructs.Refresh();
                            _screen.BeltItems.Refresh();
                            float ground = world.Map.HeightAt(world.Local.X, world.Local.Z);
                            Check(world.Local.Grounded && player.Move.Grounded && world.Local.Y > ground + BeltNetwork.SurfaceHeight + 0.2f && world.Local.Y < ground + BeltNetwork.SurfaceHeight + BeltNetwork.LevelHeight
                                && MathF.Abs(world.Local.Y - player.Move.Y) < 0.05f,
                                $"standing on the ramp: client y {world.Local.Y:0.00}, server y {player.Move.Y:0.00}, ground {ground:0.00}, grounded {world.Local.Grounded}/{player.Move.Grounded}");
                        }
                        return;
                    }
                    // From the side of the slope, so the host is seen standing on the ramp (after the pause, so the view has moved).
                    if (_midFrames == 20)
                    {
                        _midFrames = 21;
                        float mx = BuildRules.TileCentre(_col);
                        _screen.Camera.LookFrom(new Vector3(mx - 5.0f, 2.6f, BuildRules.TileCentre(9)), new Vector3(mx, 1.0f, BuildRules.TileCentre(12)));
                        _frames = 0;
                        return;
                    }
                    if (_midFrames == 21 && _frames >= 3)
                    {
                        _midFrames = 22;
                        SaveShot("belt-ramp-standing");
                        _screen.Camera.FreeLook = false;
                        return;
                    }
                    if (world.Local.Z >= BuildRules.TileCentre(18))
                    {
                        client.Input.MoveZ = 0f;
                        _walking = false;
                        Advance(Step.WaitTop);
                    }
                    return;
                }

                case Step.WaitTop:
                {
                    client.Input.MoveX = 0f;
                    client.Input.MoveZ = 0f;
                    // Look back north down the entire 2-level ramp staircase and across Larch Lane.
                    ViewRay.Aim(world.Local, BuildRules.TileCentre(_col), BeltNetwork.LevelHeight * 0.8f, BuildRules.TileCentre(13),
                        out client.Input.YawRadians, out client.Input.PitchRadians);
                    if (_frames < 12) return;
                    _screen.Constructs.Refresh();
                    _screen.BeltItems.Refresh();
                    float wantY = world.Map.HeightAt(world.Local.X, world.Local.Z) + BeltNetwork.SurfaceHeight + 2f * BeltNetwork.LevelHeight;
                    Check(server.Constructs.BeltInLevel(_col, 18) == 4 && world.Constructs.BeltInLevel(_col, 18) == 4,
                        $"expected level 2 (half-level 4) on ({_col}, 18), got server {server.Constructs.BeltInLevel(_col, 18)} / client {world.Constructs.BeltInLevel(_col, 18)}");
                    Check(world.Local.Grounded && player.Move.Grounded, $"expected grounded on level 2 (client={world.Local.Grounded}, server={player.Move.Grounded})");
                    Check(MathF.Abs(world.Local.Y - wantY) < 0.05f && MathF.Abs(player.Move.Y - wantY) < 0.05f,
                        $"expected y={wantY:0.00}, got client={world.Local.Y:0.00} server={player.Move.Y:0.00}");
                    Check(FontCheck.MissingGlyphs(hud).Length == 0, $"missing HUD glyphs: {FontCheck.MissingGlyphs(hud)}");
                    SaveShot("belt-ramps");
                    Advance(Step.SaveTop);
                    return;
                }

                case Step.SaveTop:
                {
                    if (_frames < 2) return;
                    // 3/4 side-elevation camera down the open Larch Lane corridor showing the full 2-level ramp crossing.
                    float cx = BuildRules.TileCentre(_col);
                    _screen.Camera.LookFrom(new Vector3(cx + 13.0f, 5.8f, 29.0f), new Vector3(cx, 2.6f, 30.0f));
                    Advance(Step.SideView);
                    return;
                }

                case Step.SideView:
                {
                    if (_frames < 3) return;
                    SaveShot("belt-ramps-side");
                    // From the street itself: Larch Lane under the raised crossing.
                    float sx = BuildRules.TileCentre(_col);
                    _screen.Camera.LookFrom(new Vector3(sx + 9.0f, 1.7f, 29.0f), new Vector3(sx - 1.0f, 3.4f, 29.0f));
                    client.Input.PitchRadians = 0.3f;
                    Advance(Step.StreetView);
                    return;
                }

                case Step.StreetView:
                {
                    if (_frames < 3) return;
                    SaveShot("belt-ramps-street");
                    Advance(Step.Finish);
                    return;
                }

                case Step.Finish:
                {
                    if (_frames < 2) return;
                    GD.Print($"[belt-ramp-shot] col={_col}, level2Y={world.Local.Y:0.00} m (server {player.Move.Y:0.00} m), beltItems={world.Belts.ItemCount}");
                    _step = Step.Done;
                    Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: 0.15);
                    return;
                }
            }
        }

        private void FeedMail(PerformativeMail.Sim.SimWorld server, PerformativeMail.Sim.World.WorldMap map)
        {
            var dests = map.Destinations;
            if (dests.Count == 0) return;
            var letterKind = _session.Content.MailKind("letter");
            var smallKind = _session.Content.MailKind("small");
            foreach (int segZ in new[] { 11, 13, 15 })
            {
                var seg = server.Belts.SegmentAt(_col, segZ);
                if (seg == null) continue;
                for (int k = 0; k < 2; k++)
                {
                    var kind = ((_nextMailId + (uint)k) & 1) == 0 ? letterKind : smallKind;
                    var addr = dests[(int)(_nextMailId % (uint)dests.Count)].Address;
                    if (server.PutOnBelt(seg, new MailItem
                    {
                        Id = _nextMailId, Kind = kind.Index, Address = addr,
                        Value = (ushort)kind.BaseValue, SpawnShift = 1, DeadlineShift = 2,
                    }))
                    {
                        _nextMailId++;
                    }
                }
            }
        }
    }
}
