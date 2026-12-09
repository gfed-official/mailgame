using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// Triggered by <c>--belt-street-shot</c> (with <c>--shots=DIR</c>): places a 6-tile ground
    /// Conveyor Belt run along Larch Lane on the test map, feeds mail onto it, checks that a belt
    /// along the street is allowed, across is refused with <see cref="OpResult.AcrossStreet"/>, and
    /// a carrier standing on the street belt is not carried, saves <c>belt-street.png</c>, and exits
    /// with "SHOTS OK".
    /// </summary>
    public partial class BeltStreetShotDriver : Node
    {
        private enum Step { Setup, WaitBelts, FeedMail, WaitMail, SaveShot, Done }

        private const int StartX = 11, BeltCount = 6, StreetZ = 13, MailCount = 4;
        private const int MaxStepFrames = 300;

        public string? ShotDir;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private Step _step = Step.Setup;
        private int _frames;
        private float _standX, _standZ, _standStartX, _standStartZ;
        private uint _feedTick0;
        private int _fed;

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
            GD.Print($"[belt-street-shot] saved {path}");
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
                var cSeg = world.Belts.SegmentAt(StartX, StreetZ);
                _failures.Add($"step {_step} timed out (seg tiles={cSeg?.Tiles.Count ?? 0}, items={cSeg?.Items.Count ?? 0}, drawn={_screen.BeltItems.Drawn})");
                _step = Step.Done;
                Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                return;
            }

            switch (_step)
            {
                case Step.Setup:
                {
                    if (_frames < 4) return;
                    var belt = _session.Content.Building("belt_mk1");
                    var wall = _session.Content.Building("wall_wood");
                    Check(server.Map.GetTile(StartX, StreetZ) == TileType.Street, $"({StartX}, {StreetZ}) is not a street tile");
                    Check(BuildRules.CheckPlacement(server.Map, server.Constructs, belt, StartX, StreetZ, 0) == OpResult.Ok,
                        $"ground belt along street was {BuildRules.CheckPlacement(server.Map, server.Constructs, belt, StartX, StreetZ, 0)}");
                    Check(BuildRules.CheckPlacement(server.Map, server.Constructs, belt, StartX, StreetZ, 1) == OpResult.AcrossStreet,
                        $"ground belt across street was {BuildRules.CheckPlacement(server.Map, server.Constructs, belt, StartX, StreetZ, 1)}");
                    Check(BuildRules.CheckPlacement(server.Map, server.Constructs, wall, StartX, StreetZ, 0) == OpResult.OnStreet,
                        $"wall on street was {BuildRules.CheckPlacement(server.Map, server.Constructs, wall, StartX, StreetZ, 0)}");

                    for (int i = 0; i < BeltCount; i++)
                        server.PutUp(belt, StartX + i, StreetZ, 0);

                    // Stand the carrier on the street belt to verify it does not carry walkers and stays in belt interest range.
                    _standX = BuildRules.TileCentre(StartX + 1);
                    _standZ = BuildRules.TileCentre(StreetZ);
                    player.Move.X = _standX;
                    player.Move.Z = _standZ;
                    _screen.Camera.LookFrom(new Vector3(20.5f, 4.6f, 29.8f), new Vector3(29.0f, 0.5f, 27.0f));
                    Advance(Step.WaitBelts);
                    return;
                }

                case Step.WaitBelts:
                {
                    var sSeg = server.Belts.SegmentAt(StartX, StreetZ);
                    var cSeg = world.Belts.SegmentAt(StartX, StreetZ);
                    if (sSeg == null || cSeg == null || sSeg.Tiles.Count != BeltCount || cSeg.Tiles.Count != BeltCount) return;
                    if (MathF.Abs(world.Local.X - _standX) > 0.1f || MathF.Abs(world.Local.Z - _standZ) > 0.1f || _frames < 6) return;
                    _standStartX = world.Local.X;
                    _standStartZ = world.Local.Z;
                    _feedTick0 = server.Tick;
                    _fed = 0;
                    Advance(Step.FeedMail);
                    return;
                }

                case Step.FeedMail:
                {
                    var sSeg = server.Belts.SegmentAt(StartX, StreetZ);
                    if (sSeg == null) return;
                    while (_fed < MailCount && server.Tick >= _feedTick0 + (uint)(_fed * 20))
                    {
                        var dest = server.Map.Destinations[_fed % Math.Min(4, server.Map.Destinations.Count)];
                        var kind = server.Content.MailKind(_fed % 2 == 0 ? "small" : "letter");
                        var mail = new MailItem
                        {
                            Id = 0xB5000001u + (uint)_fed,
                            Kind = kind.Index,
                            Address = dest.Address,
                            Value = (ushort)kind.BaseValue,
                            SpawnShift = (byte)server.Run.Shift,
                            DeadlineShift = (byte)(server.Run.Shift + kind.DeadlineOffsetShifts),
                        };
                        Check(server.PutOnBelt(sSeg, mail), $"could not put street-belt mail {_fed + 1}");
                        _fed++;
                    }
                    if (_fed < MailCount || server.Tick < _feedTick0 + 110) return;
                    Advance(Step.WaitMail);
                    return;
                }

                case Step.WaitMail:
                {
                    _screen.Constructs.Refresh();
                    _screen.BeltItems.Refresh();
                    var cSeg = world.Belts.SegmentAt(StartX, StreetZ);
                    if (cSeg == null || cSeg.Items.Count < MailCount || _screen.BeltItems.Drawn < MailCount || _frames < 6) return;
                    float driftX = MathF.Abs(world.Local.X - _standStartX);
                    float driftZ = MathF.Abs(world.Local.Z - _standStartZ);
                    Check(driftX < 0.05f && driftZ < 0.05f, $"carrier on street belt moved by ({driftX:0.000}, {driftZ:0.000}) m");
                    Check(FontCheck.MissingGlyphs(hud).Length == 0, $"missing HUD glyphs: {FontCheck.MissingGlyphs(hud)}");
                    SaveShot("belt-street");
                    Advance(Step.SaveShot);
                    return;
                }

                case Step.SaveShot:
                    if (_frames < 2) return;
                    GD.Print($"[belt-street-shot] tiles={BeltCount} items={world.Belts.SegmentAt(StartX, StreetZ)?.Items.Count ?? 0} drawn={_screen.BeltItems.Drawn} walkerDrift={MathF.Abs(world.Local.X - _standStartX):0.000}m");
                    _step = Step.Done;
                    Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: 0.15);
                    return;
            }
        }
    }
}
