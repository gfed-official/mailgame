using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// Plays and films an exit boss of the game (<c>--boss=giant|tank</c>), host only: the shift and its raid
    /// are set up with the turrets a solo carrier has by then, and a bot plays the carrier, one sim tick a
    /// frame, so a movie written at 30 fps is in real time.
    /// </summary>
    public partial class BossDriver : Node
    {
        public string Kind = "giant";
        /// <summary>Save drawn frames as JPEGs here; empty: only play.</summary>
        public string? Dir;
        /// <summary>A person plays (<c>--boss-play</c>): real time, their own controls, and the game stays open afterwards.</summary>
        public bool Play;
        private uint _startTick;
        public int From, To = int.MaxValue, Every = 1;
        /// <summary>Frames seen from the street instead of the carrier's eyes.</summary>
        public readonly List<(int From, int To)> Wide = new List<(int, int)>();
        private CharacterModel? _standIn;
        private float _wideX, _wideZ, _lastX, _lastZ, _angle;

        private const int RaidTicks = 30 * 95, IntroTicks = 30 * 5, OutroTicks = 30 * 5;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private Enemy? _boss;
        private int _frame, _bossAt = -1, _doneAt = -1, _downs, _shown;
        private string _foe = "";
        private bool _built, _won, _wasDead;
        private float _bossX, _bossZ;


        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            if (!Play) _session.FixedTicksPerFrame = 1;
            if (!string.IsNullOrEmpty(Dir)) DirAccess.MakeDirRecursiveAbsolute(Dir);
        }

        public override void _Process(double delta)
        {
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal) return;
            var me = server.GetPlayer(world.LocalId);
            if (me == null) return;
            if (server.Run.Phase != RunPhase.Delivery) { if (_built) Quit("the shift ended"); return; }
            float dt = Play ? (float)delta : 1f / 30f;
            if (!_built) { _built = true; _startTick = server.Tick; Prepare(server); me.Move.X = 24f; me.Move.Z = 28f; }
            // Counted in sim ticks: with the bot that is one a frame.
            int before = _frame;
            _frame = Play ? (int)(server.Tick - _startTick) : _frame + 1;

            if (me.Dead != _wasDead) GD.Print($"[boss] {(me.Dead ? "down" : "up")} at frame {_frame}");
            if (me.Dead && !_wasDead) _downs++;
            _wasDead = me.Dead;
            StepBoss(server, me);
            if (!Play) Drive(server, world, me);
            StepEffects(world, dt);
            Film();
            if (_frame % 150 == 0 && _frame != before) GD.Print(Line(server, me));
            if (_doneAt >= 0 && _frame > _doneAt + OutroTicks) Quit(_won ? "WON" : "LOST");
            else if (_frame > RaidTicks + 300) Quit("TIMEOUT");
        }

        private string Line(SimWorld server, Player me) =>
            $"[boss] {_frame / 30f:0}s boss {(_boss == null ? "-" : $"{_boss.Hp:0} at {_boss.X:0},{_boss.Z:0} {_boss.State}")} raiders {server.Enemies.Count} me {me.Hp:0} at {me.Move.X:0},{me.Move.Z:0} downs {_downs} turrets {server.Constructs.All.Count(c => c.Def.IsTurret)} po {server.PostOfficeHp:0} foe {_foe}";

        private void Quit(string how)
        {
            GD.Print($"[boss] {how} after {(_doneAt - _bossAt) / 30f:0.0}s of the fight; frame {_frame}, boss came at {_bossAt}, downs {_downs}, PO {_session.Server!.World.PostOfficeHp:0}, turrets {_session.Server.World.Constructs.All.Count(c => c.Def.IsTurret)}");
            SetProcess(false);
            if (Play)
            {
                _screen.Camera.FreeLook = false;
                return;
            }
            GetTree().Quit(0);
        }

        /// <summary>The defences the experiments gave a solo carrier: one turret a shift since shift 3, round the Post Office.</summary>
        private void Prepare(SimWorld server)
        {
            server.Run.PhaseEndTick = server.Tick + RaidTicks + OutroTicks + 60;
            var turret = _session.Content.Buildings.First(b => b.Id == "turret");
            int want = server.Run.Shift - 2, have = 0;
            int px = (int)(server.Map.PostOffice.SpawnPadX / SimConstants.TileSize), pz = (int)(server.Map.PostOffice.SpawnPadZ / SimConstants.TileSize);
            for (int r = 3; r < 12 && have < want; r++)
                for (int a = 0; a < 16 && have < want; a++)
                {
                    int x = px + (int)Math.Round(r * Math.Cos(a * 2.4)), z = pz + (int)Math.Round(r * Math.Sin(a * 2.4));
                    // Beside the street, where the camera can see the fight; the experiments also used the back yards.
                    if (z < 11 || z > 17 || Math.Abs(x * 2 - 24) + Math.Abs(z * 2 - 28) < 5) continue;
                    if (BuildRules.CheckPlacement(server.Map, server.Constructs, turret, x, z, 0) != OpResult.Ok) continue;
                    server.PutUp(turret, x, z);
                    have++;
                }
            GD.Print($"[boss] shift {server.Run.Shift}, {have} turrets");
        }

        private uint _windup;

        private void StepBoss(SimWorld server, Player me)
        {
            if (_boss == null)
            {
                _boss = server.Boss;
                if (_boss == null) return;
                _bossAt = _frame;
                GD.Print($"[boss] {_boss.Boss!.Name} with {_boss.Hp} at {_boss.X:0},{_boss.Z:0}, frame {_frame}");
                return;
            }
            if (_doneAt >= 0) return;
            _bossX = _boss.X; _bossZ = _boss.Z;
            if (_boss.Hp <= 0f || _boss.State == EnemyState.Flee || server.GetEnemy(_boss.Id) == null || _frame >= RaidTicks)
            {
                _won = _boss.Hp <= 0f;
                _doneAt = _frame;
                return;
            }
            if (_boss.State == EnemyState.Windup && _boss.StateEndTick != _windup) { _windup = _boss.StateEndTick; if (_boss.BossStrike) GD.Print($"[boss] own attack at frame {_frame}, me {me.Hp:0}"); }
        }

        // --- the carrier ------------------------------------------------------------------------

        private void Drive(SimWorld server, ClientWorld world, Player me)
        {
            var input = _session.Client.Input;
            input.MoveX = input.MoveZ = 0f;
            input.Buttons = InputButtons.None;
            _session.Client.Input = input;
            float x = world.Local.X, z = world.Local.Z;

            ClientEnemy? near = null, boss = null;
            float nearD = float.MaxValue, bossD = float.MaxValue;
            foreach (var e in world.Enemies.Values)
            {
                if (e.State == EnemyState.Flee) continue;
                float d = MathF.Sqrt((e.X - x) * (e.X - x) + (e.Z - z) * (e.Z - z));
                if (_boss != null && e.Id == (ushort)_boss.Id.Counter) { boss = e; bossD = d; continue; }
                if (e.Def.Airborne) continue;
                if (d < nearD) { near = e; nearD = d; }
            }
            // Raiders in the face first, else the boss once it is on this end of the street, else whoever comes.
            var foe = near != null && nearD < (bossD < 5f ? 2.2f : 7f) ? near : boss != null && bossD < 24f && boss.X < 33f ? boss : near;
            _foe = foe == null ? $"none (boss seen {boss != null}, {bossD:0.0})" : $"{foe.Def.Id} {foe.X:0.0},{foe.Z:0.0} yaw {input.YawRadians:0.00}";
            float dist = foe == boss ? bossD : nearD;
            var pad = server.Map.PostOffice;
            float homeX = pad.SpawnPadX + 8f, homeZ = 28f;

            float lookX = 70f, lookZ = 28f, lookY = 1.2f;
            if (foe != null) { lookX = foe.X; lookZ = foe.Z; lookY = world.Map.HeightAt(foe.X, foe.Z) + (foe == boss ? 2.6f : 0.9f); }
            Look(world, lookX, lookY, lookZ);
            input.YawRadians = _session.Client.Input.YawRadians;
            input.PitchRadians = _session.Client.Input.PitchRadians;
            if (me.Dead) return;

            float mx = 0f, mz = 0f;
            bool sprint = false;
            float left = _boss == null ? 0f : (float)_boss.StateEndTick - server.Tick;
            var own = _boss != null && _boss.BossStrike && _boss.State == EnemyState.Windup ? _boss.Boss!.Attack : null;
            if (own != null && own.Kind == BossAttackKind.Shockwave && left < 26 && bossD < own.Reach + 1f)
            {
                // Out of the ring, or over the wave if it is too wide.
                mx = (x - _boss!.X) / MathF.Max(bossD, 0.1f); mz = (z - _boss.Z) / MathF.Max(bossD, 0.1f); sprint = true;
                if (left < 7) input.Buttons |= InputButtons.Jump;
            }
            else if (own != null && own.Kind == BossAttackKind.Charge && left < 24 && bossD < own.Reach + 1f)
            {
                float fx = -MathF.Sin(_boss!.Yaw), fz = -MathF.Cos(_boss.Yaw), side = (x - _boss.X) * -fz + (z - _boss.Z) * fx;
                float way = side >= 0f ? 1f : -1f;
                if (MathF.Abs(side) < 3.2f) { mx = -fz * way; mz = fx * way; sprint = true; }
            }
            else if (_boss != null && _boss.State == EnemyState.Windup && _boss.StateEndTick < server.Tick + 9 && bossD < _boss.Def.AttackRange + _boss.Radius + 1.0f)
            {
                // The ring is up: out of it.
                mx = (x - _boss.X) / MathF.Max(bossD, 0.1f); mz = (z - _boss.Z) / MathF.Max(bossD, 0.1f); sprint = true;
                // Towards the turrets rather than away from them.
                float hx = homeX - 4f - x, hz = homeZ - z, h = MathF.Max(1f, MathF.Sqrt(hx * hx + hz * hz));
                mx += 0.7f * hx / h; mz += 0.7f * hz / h;
            }
            else if (foe != null && dist < 16f)
            {
                float reach = 2.2f + (foe == boss ? _boss!.Radius : 0f);
                if (dist > reach + 0.2f) { mx = foe.X - x; mz = foe.Z - z; sprint = dist > 6f; }
            }
            else if (MathF.Abs(homeX - x) + MathF.Abs(homeZ - z) > 1.5f) { mx = homeX - x; mz = homeZ - z; sprint = true; }
            float len = MathF.Sqrt(mx * mx + mz * mz);
            if (len > 1e-3f) { input.MoveX = mx / len; input.MoveZ = mz / len; }
            if (sprint) input.Buttons |= InputButtons.Sprint;
            if (foe != null && dist < 2.5f + (foe == boss ? _boss!.Radius : foe.Def.Radius)) input.Buttons |= InputButtons.Attack;
            else if (foe == boss && boss != null && dist > 7f && dist < 24f && server.HasAmmo(me)) input.Buttons |= InputButtons.AltAttack;
            _session.Client.Input = input;
        }

        /// <summary>Turns the view as a hand on a mouse would: quick, not at once.</summary>
        private void Look(ClientWorld world, float x, float y, float z)
        {
            var input = _session.Client.Input;
            ViewRay.Aim(world.Local, x, y, z, out float yaw, out float pitch);
            input.YawRadians += Mathf.Clamp(Mathf.AngleDifference(input.YawRadians, yaw) * 0.22f, -0.3f, 0.3f);
            input.PitchRadians += (Mathf.Clamp(pitch, -0.6f, 0.45f) - input.PitchRadians) * 0.15f;
            _session.Client.Input = input;
        }

        // --- what is seen -----------------------------------------------------------------------

        private void StepEffects(ClientWorld world, float dt)
        {
            // The boss's entrance is seen from the street, then the carrier's own eyes take over.
            int since = _bossAt < 0 ? -1 : _frame - _bossAt;
            bool intro = since >= 0 && since < IntroTicks && _boss != null;
            if (intro)
            {
                float t = since / (float)IntroTicks, g = world.Map.HeightAt(_bossX, _bossZ);
                if (since == 0) { _bossX = _boss!.X; _bossZ = _boss.Z; }
                _screen.Camera.LookFrom(new Vector3(_bossX - 9f + 2.5f * t, g + 1.1f + 0.5f * t, _bossZ + 2.6f - 1.5f * t), new Vector3(_bossX, g + 2.7f, _bossZ));
            }
            bool wide = !intro && Wide.Any(w => _frame >= w.From && _frame < w.To);
            _standIn ??= MakeStandIn();
            var feet = _screen.Players.LocalView!.Position;
            _standIn.Visible = wide;
            _standIn.Position = feet;
            _standIn.Rotation = new Vector3(0f, _session.Client.Input.YawRadians, 0f);
            _standIn.Animate(dt, new Vector2(world.Local.X - _lastX, world.Local.Z - _lastZ).Length() / dt, windup: _session.Client.Input.Buttons.HasFlag(InputButtons.Attack) && _frame % 21 < 10, down: _wasDead);
            _lastX = world.Local.X; _lastZ = world.Local.Z;
            if (wide)
            {
                // Follows the middle of the two slowly, from the east so the Post Office is behind them.
                bool cut = Wide.Any(w => w.From == _frame);
                float mx = _bossX * 0.65f + feet.X * 0.35f, mz = _bossZ * 0.65f + feet.Z * 0.35f;
                if (cut) { _wideX = mx; _wideZ = mz; _angle = ClearAngle(world.Map, mx, mz, Kind == "tank"); }
                _wideX += (mx - _wideX) * 0.05f; _wideZ += (mz - _wideZ) * 0.05f;
                _screen.Camera.LookFrom(new Vector3(_wideX + 11f * MathF.Cos(_angle), world.Map.HeightAt(_wideX, _wideZ) + 4.4f, _wideZ + 11f * MathF.Sin(_angle)), new Vector3(_wideX, world.Map.HeightAt(_wideX, _wideZ) + 1.7f, _wideZ));
            }
            else if (!intro && _screen.Camera.FreeLook) _screen.Camera.FreeLook = false;
        }

        /// <summary>The bearing nearest east with no building between the camera and the fight.</summary>
        private static float ClearAngle(WorldMap map, float x, float z, bool front)
        {
            // The Tank from the front: its ram, and the lane it is about to run.
            foreach (float a in new[] { front ? 2.7f : 0f, front ? -2.7f : 0f, front ? 2.2f : 0f, front ? -2.2f : 0f, 0.3f, -0.3f, 0.6f, -0.6f, 0.9f, -0.9f, 1.3f, -1.3f, 1.8f, -1.8f, 2.4f, -2.4f, 3.1f })
            {
                bool clear = true;
                for (float d = 2f; d <= 13f && clear; d += 1f)
                    clear = !map.IsSolid((int)((x + d * MathF.Cos(a)) / SimConstants.TileSize), (int)((z + d * MathF.Sin(a)) / SimConstants.TileSize));
                if (clear) return a;
            }
            return 0f;
        }

        private CharacterModel MakeStandIn()
        {
            var model = Characters.Carrier(Palette.PlayerColour(0));
            _screen.AddChild(model);
            return model;
        }

        private void Film()
        {
            if (string.IsNullOrEmpty(Dir)) return;
            bool on = _frame >= From && _frame < To;
            // Undrawn frames cost nothing: needs --fixed-fps, and no GPU particles.
            RenderingServer.RenderLoopEnabled = _frame >= From - 3 && _frame < To && (Every == 1 || _frame % Every == 0 || _frame % Every > Every - 3);
            if (_frame >= To) { SetProcess(false); GetTree().Quit(0); return; }
            if (!on || _frame % Every != 0) return;
            string path = $"{Dir}/{_frame:00000}.jpg";
            Action? save = null;
            save = () =>
            {
                RenderingServer.FramePostDraw -= save;
                GetViewport().GetTexture().GetImage().SaveJpg(path, 0.93f);
                if (_shown++ == 0) GD.Print($"[boss] filming from frame {_frame}");
            };
            RenderingServer.FramePostDraw += save;
        }
    }
}
