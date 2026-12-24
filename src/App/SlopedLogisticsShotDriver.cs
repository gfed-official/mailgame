using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
namespace PerformativeMail.App
{
    /// <summary>
    /// Compact V-08 visual shot driver (<c>--v08-shots=DIR</c> or <c>--v08-shots DIR</c>, compatible with <c>--low</c>):
    /// spawns a sloped hillside showcase clear of houses/trees/bushes and captures <c>hillside_overview.png</c>,
    /// <c>belt_legs_closeup.png</c>, and <c>pipe_stands_closeup.png</c>.
    /// </summary>
    public partial class SlopedLogisticsShotDriver : Node
    {
        private enum Step { Setup, WaitSync, ShotOverview, ShotBeltLegs, ShotPipeStands, Done }
        private const float Tile = SimConstants.TileSize;
        public string? ShotDir;
        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private Step _step = Step.Setup;
        private int _frames, _bx, _bz, _placed, _cam = 1;
        private bool _ns;
        private float _down = 1f;
        private Vector3 _ovEye, _ovTgt, _beltEye, _beltTgt, _pipeEye, _pipeTgt;
        private uint _nextMail = 985000;
        private Construct? _depot;
        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session; _screen = screen; _session.FixedTicksPerFrame = 10;
            if (!string.IsNullOrWhiteSpace(ShotDir)) DirAccess.MakeDirRecursiveAbsolute(ShotDir);
        }
        private static int Row(int cam, int r) => cam > 0 ? r : 5 - r;
        private static (int X, int Z) TileAt(bool ns, int bx, int bz, int along, int across) => ns ? (bx + across, bz + along) : (bx + along, bz + across);
        private static (float X, float Z) WorldAt(bool ns, int bx, int bz, float along, float across) =>
            ns ? ((bx + across + 0.5f) * Tile, (bz + along + 0.5f) * Tile) : ((bx + along + 0.5f) * Tile, (bz + across + 0.5f) * Tile);
        private void Advance(Step next) { _step = next; _frames = 0; }
        private void Quit(double delay = 0.0) { _step = Step.Done; Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: delay); }
        private void RunShot(string name, Vector3 eye, Vector3 tgt, Step next)
        {
            if (_frames == 1) _screen.Camera.LookFrom(eye, tgt);
            else if (_frames == 2 && !string.IsNullOrWhiteSpace(ShotDir)) { string p = Path.Combine(ShotDir, name + ".png"); Harness.SaveFrame(this, p); GD.Print($"[v08-shots] saved {p}"); }
            else Advance(next);
        }
        public override void _Process(double delta)
        {
            if (_step == Step.Done) return;
            var world = _session.Client.World; var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal) return;
            if (++_frames > 300) { _failures.Add($"step {_step} timed out"); Quit(); return; }
            if (_step == Step.Setup)
            {
                if (_frames < 2) return;
                if (!BuildHillsideShowcase(server, world.LocalId)) { _failures.Add("no unobstructed sloped hillside patch found"); Quit(); return; }
                _screen.Hud.Visible = false; Advance(Step.WaitSync); return;
            }
            FeedLiveMail(server);
            switch (_step)
            {
                case Step.WaitSync:
                    if (world.Constructs.All.Count < _placed || world.Belts.ItemCount < 12 || world.Pipes.Capsules.Count < 2 || _frames < 14) return;
                    _session.FixedTicksPerFrame = 2; _screen.Constructs.Refresh(); _screen.BeltItems.Refresh(); _screen.PipeCapsules.Refresh();
                    Advance(Step.ShotOverview); return;
                case Step.ShotOverview: RunShot("hillside_overview", _ovEye, _ovTgt, Step.ShotBeltLegs); return;
                case Step.ShotBeltLegs: RunShot("belt_legs_closeup", _beltEye, _beltTgt, Step.ShotPipeStands); return;
                case Step.ShotPipeStands:
                    RunShot("pipe_stands_closeup", _pipeEye, _pipeTgt, Step.Done);
                    if (_step == Step.Done) { GD.Print($"[v08-shots] patch=({_bx},{_bz}) ns={_ns} cam={_cam} down={_down} drawn={_screen.Constructs.Drawn} beltItems={world.Belts.ItemCount} capsules={world.Pipes.Capsules.Count}"); Quit(0.05); }
                    return;
            }
        }
        private static Vector3 CamEye(WorldMap map, bool ns, float cx, float cy, float cz, float dAlong, float oy, float dAcross, float minG)
        { float ex = cx + (ns ? dAcross : dAlong), ez = cz + (ns ? dAlong : dAcross); return new Vector3(ex, MathF.Max(cy + oy, map.HeightAt(ex, ez) + minG), ez); }
        private static bool NearBuilding(WorldMap map, float x, float z, float pad)
        {
            static bool In(TileRect r, float px, float pz, float m) =>
                r.W > 0 && r.H > 0 && px >= r.X * Tile - m && px <= (r.X + r.W) * Tile + m && pz >= r.Y * Tile - m && pz <= (r.Y + r.H) * Tile + m;
            if (In(map.PostOffice.Rect, x, z, pad)) return true;
            foreach (var d in map.Destinations) if (In(d.Building, x, z, pad) || In(d.Lot, x, z, MathF.Max(0.8f, pad - 1.8f))) return true;
            return false;
        }
        private static bool SightClear(WorldMap map, Vector3 eye, Vector3 tgt, float eyePad, bool avoidBush = false)
        {
            if (eye.X < Tile || eye.Z < Tile || eye.X > map.WidthM - Tile || eye.Z > map.DepthM - Tile) return false;
            if (map.IsSolid((int)(eye.X / Tile), (int)(eye.Z / Tile)) || NearBuilding(map, eye.X, eye.Z, eyePad)) return false;
            for (int i = 0; i <= 16; i++)
            {
                float t = 0.94f * i / 16f, x = eye.X + (tgt.X - eye.X) * t, y = eye.Y + (tgt.Y - eye.Y) * t, z = eye.Z + (tgt.Z - eye.Z) * t;
                int tx = (int)(x / Tile), tz = (int)(z / Tile);
                if (!map.InBounds(tx, tz) || map.IsSolid(tx, tz) || (i > 0 && NearBuilding(map, x, z, 2.6f)) || map.HeightAt(x, z) > y - 0.14f) return false;
                foreach (var p in map.Props)
                {
                    if (p.Kind == PropKind.Tree && p.Distance(x, z, out float nx, out float nz) < (i == 0 ? 3.8f : 2.1f) && y < map.HeightAt(nx, nz) + 9.2f) return false;
                    if (avoidBush && (p.Kind == PropKind.Bush || p.Kind == PropKind.Boulder) && p.Distance(x, z, out float bx, out float bz) < 1.65f && y < map.HeightAt(bx, bz) + 2.2f) return false;
                }
            }
            return true;
        }
        private bool BuildHillsideShowcase(SimWorld server, EntityId localId)
        {
            var map = server.Map; var c = _session.Content;
            int bestScore = int.MinValue, bestSpread = 0, bestBeltD = 0, bestPipeD = 0;
            for (int axis = 0; axis < 2; axis++)
            {
                bool ns = axis == 1;
                for (int z = 4; z < map.Rows - (ns ? 10 : 9); z++)
                    for (int x = 4; x < map.Cols - (ns ? 9 : 10); x++)
                    {
                        int minH = int.MaxValue, maxH = int.MinValue, blocked = 0, bushes = 0; bool ok = true;
                        for (int da = -1; da <= 8 && ok; da++)
                            for (int dc = -1; dc <= 6 && ok; dc++)
                            {
                                var (tx, tz) = TileAt(ns, x, z, da, dc);
                                if (map.GetTile(tx, tz) == TileType.Building) { ok = false; break; }
                                if (da < 0 || da > 7 || dc < 0 || dc > 5) continue;
                                if (map.IsSolid(tx, tz) || map.IsWater(tx, tz) || map.GetTile(tx, tz) == TileType.Street
                                    || BuildRules.HoldsFixture(map, tx, tz) || server.Constructs.Taken(tx, tz) || map.IsCliff(tx, tz)
                                    || map.TileMaxSlopeCm(tx, tz) > BuildRules.BeltMaxSlopeCm) { ok = false; break; }
                                if (map.IsNavBlocked(tx, tz)) { if (map.IsBushOnlyBlocked(tx, tz)) bushes++; else blocked++; }
                                int h = ConstructHeight.TileGroundCm(map, tx, tz); minH = Math.Min(minH, h); maxH = Math.Max(maxH, h);
                            }
                        if (!ok || blocked > 0) continue;
                        foreach (int cam in new[] { 1, -1 })
                        {
                            int rBelt = Row(cam, 2), rPipe = Row(cam, 5), rDep0 = Math.Min(Row(cam, 1), rBelt);
                            bool depOk = true;
                            for (int a = 0; a < 2 && depOk; a++) for (int d = 0; d < 2 && depOk; d++)
                                { var (dx, dz) = TileAt(ns, x, z, a, rDep0 + d); if (map.TileMaxSlopeCm(dx, dz) > BuildRules.BuildingMaxSlopeCm) depOk = false; }
                            if (!depOk) continue;
                            var (b0x, b0z) = TileAt(ns, x, z, 2, rBelt); var (b1x, b1z) = TileAt(ns, x, z, 6, rBelt);
                            var (p0x, p0z) = TileAt(ns, x, z, 1, rPipe); var (p1x, p1z) = TileAt(ns, x, z, 6, rPipe);
                            int beltD = ConstructHeight.TileGroundCm(map, b1x, b1z) - ConstructHeight.TileGroundCm(map, b0x, b0z);
                            int pipeD = ConstructHeight.TileGroundCm(map, p1x, p1z) - ConstructHeight.TileGroundCm(map, p0x, p0z);
                            if (Math.Abs(beltD) < 75 || Math.Abs(pipeD) < 75 || Math.Sign(beltD) != Math.Sign(pipeD)) continue;
                            float down = beltD < 0 ? 1f : -1f;
                            var (ovCx, ovCz) = WorldAt(ns, x, z, 3.5f, 2.5f); float ovCy = map.HeightAt(ovCx, ovCz);
                            var ovTgt = new Vector3(ovCx, ovCy + 0.9f, ovCz); var ovEye = CamEye(map, ns, ovCx, ovCy, ovCz, down * 6.0f, 6.4f, cam * 11.2f, 2.8f);
                            var (bCx, bCz) = WorldAt(ns, x, z, 4.15f, rBelt); float bCy = map.HeightAt(bCx, bCz);
                            var bTgt = new Vector3(bCx, bCy + 0.42f, bCz); var bEye = CamEye(map, ns, bCx, bCy, bCz, down * 2.1f, 1.25f, cam * 4.65f, 0.85f);
                            var (pCx, pCz) = WorldAt(ns, x, z, 3.5f, rPipe); float pCy = map.HeightAt(pCx, pCz);
                            var pTgt = new Vector3(pCx, pCy + 0.55f, pCz); var pEye = CamEye(map, ns, pCx, pCy, pCz, down * 1.8f, 1.10f, cam * 5.6f, 0.85f);
                            var (pLx, pLz) = WorldAt(ns, x, z, 2f, rPipe); var pEndL = new Vector3(pLx, map.HeightAt(pLx, pLz) + 0.45f, pLz);
                            var (pRx, pRz) = WorldAt(ns, x, z, 5f, rPipe); var pEndR = new Vector3(pRx, map.HeightAt(pRx, pRz) + 0.45f, pRz);
                            if (!SightClear(map, ovEye, ovTgt, 5.8f) || !SightClear(map, bEye, bTgt, 3.8f, true)
                                || !SightClear(map, pEye, pTgt, 4.2f, true) || !SightClear(map, pEye, pEndL, 3.8f, true) || !SightClear(map, pEye, pEndR, 3.8f, true)) continue;
                            var (z0x, z0z) = TileAt(ns, x, z, 3, Row(cam, 0)); var (z1x, z1z) = TileAt(ns, x, z, 3, rPipe);
                            int crossDrop = ConstructHeight.TileGroundCm(map, z0x, z0z) - ConstructHeight.TileGroundCm(map, z1x, z1z);
                            int score = Math.Min(Math.Abs(beltD), Math.Abs(pipeD)) * 10 + Math.Abs(beltD) * 5 + Math.Abs(pipeD) * 5
                                + (cam > 0 ? 450 : 0) + Math.Clamp(crossDrop, -100, 200) * 2 - bushes * 180;
                            if (score > bestScore)
                            {
                                bestScore = score; bestSpread = maxH - minH; bestBeltD = beltD; bestPipeD = pipeD; _ns = ns; _bx = x; _bz = z; _cam = cam; _down = down;
                                _ovEye = ovEye; _ovTgt = ovTgt; _beltEye = bEye; _beltTgt = bTgt; _pipeEye = pEye; _pipeTgt = pTgt;
                            }
                        }
                    }
            }
            if (bestScore == int.MinValue) return false;
            int rot0 = _ns ? 1 : 0, turnDir = _ns ? (_cam > 0 ? 2 : 0) : (_cam > 0 ? 3 : 1);
            int rRamp = Row(_cam, 0), rMerge = Row(_cam, 1), rBeltZ = Row(_cam, 2), rPipeZ = Row(_cam, 5);
            Construct Put(string id, int along, int across, int rot) { var (tx, tz) = TileAt(_ns, _bx, _bz, along, across); return server.PutUp(c.Building(id), tx, tz, rot); }
            Put("belt_mk1_ramp", 0, rRamp, rot0);
            for (int a = 2; a <= 4; a++) Put("belt_mk1_elevated", a, rRamp, rot0);
            Put("belt_mk1_ramp", 5, rRamp, rot0 + 4);
            _depot = Put("depot", 0, Math.Min(rMerge, rBeltZ), 0);
            Put("inserter", 2, rBeltZ, rot0); Put("belt_mk1", 3, rBeltZ, rot0); Put("belt_mk1", 4, rBeltZ, rot0);
            Put("splitter", 5, rBeltZ, rot0); Put("belt_mk1", 6, rBeltZ, turnDir);
            Put("belt_mk1", 5, rMerge, rot0); Put("merger", 6, rMerge, rot0);
            Put("belt_mk1", 7, rMerge, rot0); Put("belt_mk1", 0, rPipeZ, rot0);
            Put("pipe_inlet", 1, rPipeZ, rot0);
            for (int a = 2; a <= 5; a++) Put("pipe", a, rPipeZ, rot0);
            Put("pipe_outlet", 6, rPipeZ, rot0); Put("chest", 7, rPipeZ, rot0);
            if (server.GetPlayer(localId) is { } me) { me.Move.X = _ovEye.X; me.Move.Z = _ovEye.Z; me.Move.Y = map.HeightAt(_ovEye.X, _ovEye.Z); me.Move.VelY = 0f; me.Move.Grounded = true; }
            server.Belts.Compile(); server.Pipes.Compile(); _placed = server.Constructs.All.Count;
            GD.Print($"[v08-shots] hillside patch=({_bx},{_bz}) ns={_ns} cam={_cam} beltD={bestBeltD}cm pipeD={bestPipeD}cm spread={bestSpread}cm constructs={_placed}");
            return true;
        }
        private void FeedLiveMail(SimWorld server)
        {
            if (server.Map.Destinations.Count == 0) return;
            var dests = server.Map.Destinations;
            MailItem Next(string id) { var k = _session.Content.MailKind(id); return new MailItem { Id = _nextMail++, Kind = k.Index, Address = dests[(int)(_nextMail % (uint)dests.Count)].Address, Value = (ushort)k.BaseValue, SpawnShift = 1, DeadlineShift = 3 }; }
            string beltKind = (_nextMail % 3) switch { 0 => "small", 1 => "medium", _ => "letter" }, pipeKind = (_nextMail & 1) == 0 ? "letter" : "small";
            if (_depot != null && server.GetContainer(_depot.ContainerId) is { } dep) server.Give(dep, ItemStack.OfMail(Next(beltKind)));
            var (b1x, b1z) = TileAt(_ns, _bx, _bz, 3, Row(_cam, 2)); if (server.Belts.SegmentAt(b1x, b1z) is { } s1) server.PutOnBelt(s1, Next(beltKind));
            var (b2x, b2z) = TileAt(_ns, _bx, _bz, 0, Row(_cam, 0)); if (server.Belts.SegmentAt(b2x, b2z) is { } s2) server.PutOnBelt(s2, Next(beltKind));
            var (bpx, bpz) = TileAt(_ns, _bx, _bz, 0, Row(_cam, 5)); if (server.Belts.SegmentAt(bpx, bpz) is { } sp) server.PutOnBelt(sp, Next(pipeKind));
        }
    }
}
