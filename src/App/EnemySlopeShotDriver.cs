using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Godot;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// Compact V-12 visual shot driver (<c>--v12-shots[=DIR]</c> or <c>MAILGAME_ENEMY_SLOPE_SHOT_DIR</c>):
    /// stages ground raiders and a hovering Bomb Balloon on a clearly sloped hillside with a carrier nearby
    /// for scale, and captures <c>hillside_overview.png</c>, <c>enemies_feet_closeup.png</c>, and
    /// <c>balloon_hillside.png</c>.
    /// </summary>
    public partial class EnemySlopeShotDriver : Node
    {
        private enum Step { Setup, WaitSync, ShotOverview, ShotFeet, ShotBalloon, Done }
        private readonly struct StagedEnemy
        {
            public readonly Enemy Enemy;
            public readonly float X, Z, Yaw;
            public StagedEnemy(Enemy enemy, float x, float z, float yaw) { Enemy = enemy; X = x; Z = z; Yaw = yaw; }
        }

        private const float Tile = SimConstants.TileSize;
        public string? ShotDir;
        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private readonly List<StagedEnemy> _staged = new List<StagedEnemy>();
        private Step _step = Step.Setup;
        private int _frames, _bx, _bz, _cam = 1;
        private bool _ns, _logged;
        private Vector3 _ovEye, _ovTgt, _feetEye, _feetTgt, _balEye, _balTgt;

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session; _screen = screen; _session.FixedTicksPerFrame = 4;
            if (!string.IsNullOrWhiteSpace(ShotDir)) DirAccess.MakeDirRecursiveAbsolute(ShotDir);
        }

        private static (int X, int Z) TileAt(bool ns, int bx, int bz, int along, int across) => ns ? (bx + across, bz + along) : (bx + along, bz + across);
        private static (float X, float Z) WorldAt(bool ns, int bx, int bz, float along, float across) =>
            ns ? ((bx + across + 0.5f) * Tile, (bz + along + 0.5f) * Tile) : ((bx + along + 0.5f) * Tile, (bz + across + 0.5f) * Tile);
        private void Advance(Step next) { _step = next; _frames = 0; }
        private void Quit(double delay = 0.0) { _step = Step.Done; Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: delay); }

        private void RunShot(string name, Vector3 eye, Vector3 tgt, Step next)
        {
            if (_frames == 1) _screen.Camera.LookFrom(eye, tgt);
            else if (_frames == 3 && !string.IsNullOrWhiteSpace(ShotDir)) { string p = Path.Combine(ShotDir, name + ".png"); Harness.SaveFrame(this, p); GD.Print($"[v12-shots] saved {p}"); }
            else if (_frames >= 4) Advance(next);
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
                if (!StageHillsideScene(server, world.LocalId)) { _failures.Add("no unobstructed sloped hillside found"); Quit(); return; }
                _screen.Hud.Visible = false; Advance(Step.WaitSync); return;
            }
            HoldStagedEnemies(server, world.LocalId);
            switch (_step)
            {
                case Step.WaitSync:
                    if (world.Enemies.Count < _staged.Count || _frames < 16) return;
                    _session.FixedTicksPerFrame = 1;
                    if (!_logged) { LogAndCheckEnemies(world.Map); _logged = true; }
                    Advance(Step.ShotOverview); return;
                case Step.ShotOverview: RunShot("hillside_overview", _ovEye, _ovTgt, Step.ShotFeet); return;
                case Step.ShotFeet: RunShot("enemies_feet_closeup", _feetEye, _feetTgt, Step.ShotBalloon); return;
                case Step.ShotBalloon:
                    RunShot("balloon_hillside", _balEye, _balTgt, Step.Done);
                    if (_step == Step.Done) Quit(0.05);
                    return;
            }
        }

        private void HoldStagedEnemies(SimWorld server, EntityId localId)
        {
            if (server.GetPlayer(localId) is { } me) me.Hp = me.MaxHp;
            for (int i = 0; i < _staged.Count; i++)
            {
                var s = _staged[i];
                s.Enemy.X = s.X; s.Enemy.Z = s.Z; s.Enemy.Yaw = s.Yaw;
                s.Enemy.Speed = 0f; s.Enemy.BaseSpeed = 0f; s.Enemy.State = EnemyState.Chase;
                s.Enemy.NextAttackTick = server.Tick + 600; s.Enemy.Target = EntityId.None;
            }
        }

        private void LogAndCheckEnemies(WorldMap map)
        {
            var inv = CultureInfo.InvariantCulture;
            for (int i = 0; i < _staged.Count; i++)
            {
                var e = _staged[i].Enemy; ushort id = (ushort)e.Id.Counter; float g = EnemyGrounding.GroundY(map, e.X, e.Z);
                if (!_screen.Enemies.TryGetPosition(id, out var pos)) { _failures.Add($"enemy {e.Def.Id} ({id}) missing from EnemiesView"); continue; }
                GD.Print(string.Format(inv, "[v12-shots] enemy kind={0} pos=({1:0.00},{2:0.00},{3:0.00}) ground={4:0.00} airborne={5}", e.Def.Id, pos.X, pos.Y, pos.Z, g, e.Def.Airborne));
                if (!e.Def.Airborne && MathF.Abs(pos.Y - g) > 0.08f) _failures.Add($"ground enemy {e.Def.Id} drawn at y={pos.Y:0.00} vs ground={g:0.00}");
                if (e.Def.Airborne && pos.Y < g + e.Def.Altitude - 0.3f) _failures.Add($"airborne {e.Def.Id} drawn at y={pos.Y:0.00} below clearance {g + e.Def.Altitude:0.00}");
            }
        }

        private static Vector3 CamEye(WorldMap map, bool ns, float cx, float cy, float cz, float dAlong, float oy, float dAcross, float minG)
        { float ex = cx + (ns ? dAcross : dAlong), ez = cz + (ns ? dAlong : dAcross); return new Vector3(ex, MathF.Max(cy + oy, map.HeightAt(ex, ez) + minG), ez); }

        private static bool NearBuilding(WorldMap map, float x, float z, float pad)
        {
            static bool In(TileRect r, float px, float pz, float m) =>
                r.W > 0 && r.H > 0 && px >= r.X * Tile - m && px <= (r.X + r.W) * Tile + m && pz >= r.Y * Tile - m && pz <= (r.Y + r.H) * Tile + m;
            if (In(map.PostOffice.Rect, x, z, pad)) return true;
            foreach (var d in map.Destinations) if (In(d.Building, x, z, pad)) return true;
            return false;
        }

        private static bool SightClear(WorldMap map, Vector3 eye, Vector3 tgt, float eyePad)
        {
            if (eye.X < Tile || eye.Z < Tile || eye.X > map.WidthM - Tile || eye.Z > map.DepthM - Tile) return false;
            if (map.IsSolid((int)(eye.X / Tile), (int)(eye.Z / Tile)) || NearBuilding(map, eye.X, eye.Z, eyePad)) return false;
            for (int i = 0; i <= 16; i++)
            {
                float t = 0.94f * i / 16f, x = eye.X + (tgt.X - eye.X) * t, y = eye.Y + (tgt.Y - eye.Y) * t, z = eye.Z + (tgt.Z - eye.Z) * t;
                int tx = (int)(x / Tile), tz = (int)(z / Tile);
                if (!map.InBounds(tx, tz) || map.IsSolid(tx, tz) || (i > 0 && NearBuilding(map, x, z, 2.2f)) || map.HeightAt(x, z) > y - 0.14f) return false;
                foreach (var p in map.Props)
                {
                    if (p.Kind == PropKind.Tree && p.Distance(x, z, out float nx, out float nz) < (i == 0 ? 3.5f : 2.0f) && y < map.HeightAt(nx, nz) + 9.0f) return false;
                    if ((p.Kind == PropKind.Bush || p.Kind == PropKind.Boulder) && p.Distance(x, z, out float bx, out float bz) < 1.5f && y < map.HeightAt(bx, bz) + 2.0f) return false;
                }
            }
            return true;
        }

        private bool StageHillsideScene(SimWorld server, EntityId localId)
        {
            var map = server.Map;
            int bestScore = int.MinValue, bestRise = 0;
            for (int axis = 0; axis < 2; axis++)
            {
                bool ns = axis == 1;
                for (int z = 4; z < map.Rows - (ns ? 8 : 6); z++)
                    for (int x = 4; x < map.Cols - (ns ? 6 : 8); x++)
                    {
                        bool ok = true;
                        for (int da = 0; da < 6 && ok; da++) for (int dc = 0; dc < 4 && ok; dc++)
                            { var (tx, tz) = TileAt(ns, x, z, da, dc); if (map.IsSolid(tx, tz) || map.IsWater(tx, tz) || map.IsNavBlocked(tx, tz) || map.IsCliff(tx, tz)) ok = false; }
                        if (!ok) continue;
                        var (a0x, a0z) = TileAt(ns, x, z, 0, 1); var (a5x, a5z) = TileAt(ns, x, z, 5, 1);
                        int rise = map.TileCenterHeightCm(a5x, a5z) - map.TileCenterHeightCm(a0x, a0z);
                        if (Math.Abs(rise) < 80) continue;
                        float down = rise < 0 ? 1f : -1f;
                        foreach (int cam in new[] { 1, -1 })
                        {
                            var (ovCx, ovCz) = WorldAt(ns, x, z, 2.7f, 1.6f); float ovG = map.HeightAt(ovCx, ovCz);
                            var ovTgt = new Vector3(ovCx, ovG + 2.6f, ovCz); var ovEye = CamEye(map, ns, ovCx, ovG, ovCz, down * 4.5f, 4.6f, cam * 11.8f, 1.8f);
                            var (ftCx, ftCz) = WorldAt(ns, x, z, 2.2f, 1.6f); float ftG = map.HeightAt(ftCx, ftCz);
                            var ftTgt = new Vector3(ftCx, ftG + 0.65f, ftCz); var ftEye = CamEye(map, ns, ftCx, ftG, ftCz, down * 0.6f, 0.85f, cam * 4.8f, 0.6f);
                            var (blCx, blCz) = WorldAt(ns, x, z, 2.8f, 1.7f); float blG = map.HeightAt(blCx, blCz);
                            var balTgt = new Vector3(blCx, blG + 3.8f, blCz); var balEye = CamEye(map, ns, blCx, blG, blCz, down * 3.2f, 4.6f, cam * 10.8f, 1.6f);
                            if (!SightClear(map, ovEye, ovTgt, 4.5f) || !SightClear(map, ftEye, ftTgt, 3.2f) || !SightClear(map, balEye, balTgt, 4.0f)) continue;
                            int score = Math.Abs(rise) * 10 + (cam > 0 ? 200 : 0);
                            if (score > bestScore)
                            { bestScore = score; bestRise = rise; _ns = ns; _bx = x; _bz = z; _cam = cam; _ovEye = ovEye; _ovTgt = ovTgt; _feetEye = ftEye; _feetTgt = ftTgt; _balEye = balEye; _balTgt = balTgt; }
                        }
                    }
            }
            if (bestScore == int.MinValue) return false;

            float faceCam = _ns ? (_cam > 0 ? -MathF.PI * 0.5f : MathF.PI * 0.5f) : (_cam > 0 ? MathF.PI : 0f);
            void Place(string kind, float along, float across)
            { var (wx, wz) = WorldAt(_ns, _bx, _bz, along, across); if (server.SpawnEnemy(_session.Content.Enemy(kind), wx, wz) is { } e) { e.Yaw = faceCam; _staged.Add(new StagedEnemy(e, wx, wz, faceCam)); } }
            Place("barbarian", 0.9f, 1.3f); Place("archer", 2.1f, 2.0f); Place("barbarian", 3.3f, 1.35f); Place("giant", 4.5f, 1.95f); Place("balloon", 2.8f, 1.7f);

            var (px, pz) = WorldAt(_ns, _bx, _bz, 0.5f, 2.35f); float py = map.HeightAt(px, pz);
            if (server.GetPlayer(localId) is { } me) { me.Move.X = px; me.Move.Z = pz; me.Move.Y = py; me.Move.VelY = 0f; me.Move.Grounded = true; }
            var standIn = Characters.Carrier(Palette.PlayerColour(0));
            standIn.Position = new Vector3(px, py, pz); standIn.Rotation = new Vector3(0f, faceCam, 0f);
            _screen.AddChild(standIn);
            HoldStagedEnemies(server, localId);
            GD.Print($"[v12-shots] hillside patch=({_bx},{_bz}) ns={_ns} cam={_cam} rise={bestRise}cm enemies={_staged.Count}");
            return _staged.Count >= 5;
        }
    }
}
