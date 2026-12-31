using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// Prototype of the exit bosses (<c>--boss=giant|tank</c>), host only. The boss joins the first wave of
    /// the shift's raid, calls helpers at 2/3 and 1/3 health and speeds up at 1/3; it has the numbers of the
    /// balance experiments. A bot plays the carrier, one sim tick a frame, so a movie written at 30 fps is
    /// in real time.
    /// </summary>
    public partial class BossDriver : Node
    {
        public string Kind = "giant";
        /// <summary>Save drawn frames as JPEGs here; empty: only play.</summary>
        public string? Dir;
        /// <summary>A person plays (<c>--boss-play</c>): real time, their own controls, and the game stays open afterwards.</summary>
        public bool Play;
        private uint _startTick;
        private bool _named;
        public int From, To = int.MaxValue, Every = 1;
        /// <summary>Frames seen from the street instead of the carrier's eyes.</summary>
        public readonly List<(int From, int To)> Wide = new List<(int, int)>();
        private CharacterModel? _standIn;
        private float _wideX, _wideZ, _lastX, _lastZ, _angle;

        private const int RaidTicks = 30 * 95, IntroTicks = 30 * 5, OutroTicks = 30 * 5;
        private const int Helpers = 4;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private Enemy? _boss;
        private int _frame, _phase, _bossAt = -1, _doneAt = -1, _downs, _shown;
        private bool _built, _won, _wasDead;
        private float _shake, _bossX, _bossZ;
        private double _barHp = 1;
        private readonly Random _rng = new Random(7);
        private readonly List<(uint Tick, float X, float Z, float Reach)> _slams = new List<(uint, float, float, float)>();
        private readonly List<(MeshInstance3D Node, StandardMaterial3D Mat, Vector3 Vel, float Age, float Life, float Size, bool Ring)> _dust = new List<(MeshInstance3D, StandardMaterial3D, Vector3, float, float, float, bool)>();
        private Control _bar = null!, _title = null!;
        private ColorRect _fill = null!, _lag = null!;
        private Label _titleText = null!, _titleSub = null!;

        private bool Tank => Kind == "tank";
        private string BossName => Tank ? "TOLL TANK" : "TOLL GIANT";
        private float BossHp => Tank ? 8000f : 6000f;
        private const float BarWidth = 560f;

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            if (!Play) _session.FixedTicksPerFrame = 1;
            session.Client.EventReceived += OnEvent;
            if (!string.IsNullOrEmpty(Dir)) DirAccess.MakeDirRecursiveAbsolute(Dir);
            BuildUi();
        }

        public override void _ExitTree() { if (_session?.Client != null) _session.Client.EventReceived -= OnEvent; }

        private void OnEvent(SimEvent ev)
        {
            if (_boss != null && ev is EnemyWindupEvent w && w.Enemy == _boss.Id && w.Kind == EnemyWindupKind.Heavy)
                _slams.Add((w.StrikeTick, w.X, w.Z, w.Reach));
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
            StepBoss(server);
            if (!Play) Drive(server, world, me);
            StepEffects(world, dt);
            StepUi(_frame - before);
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
                _bar.Visible = _title.Visible = false;
                _screen.Camera.FreeLook = false;
                _screen.Camera.HOffset = _screen.Camera.VOffset = 0f;
                _screen.Hud.Visible = true;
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

        private void StepBoss(SimWorld server)
        {
            if (_boss == null)
            {
                if (_bossAt >= 0 || server.Enemies.Count == 0) return;
                var at = server.Enemies[0];
                _boss = server.SpawnEnemy(_session.Content.Enemy(Kind), at.X, at.Z, mega: true);
                if (_boss == null) return;
                _boss.MaxHp = _boss.Hp = BossHp;
                _bossAt = _frame;
                _screen.Enemies.SteadyId = (ushort)_boss.Id.Counter;
                GD.Print($"[boss] {BossName} at {at.X:0},{at.Z:0}, frame {_frame}, speed {_boss.Speed}, damage {_boss.Damage}");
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
            float share = _boss.Hp / _boss.MaxHp;
            if (_phase < 2 && share < (_phase == 0 ? 2f / 3f : 1f / 3f))
            {
                _phase++;
                var def = _session.Content.Enemy(_phase == 1 ? "swarmling" : "barbarian");
                for (int i = 0; i < Helpers; i++) server.SpawnEnemy(def, _boss.X + (i % 3 - 1) * 1.5f, _boss.Z + (i / 3 - 1) * 1.5f);
                if (_phase == 2) _boss.BaseSpeed = _boss.Speed *= 1.5f;
                Banner(_phase == 1 ? "IT CALLS FOR HELP" : "IT'S ANGRY", _phase == 1 ? "Swarmlings join the fight" : "Faster, with Raiders at its side", 75);
                _shake = MathF.Max(_shake, 0.12f);
                GD.Print($"[boss] phase {_phase} at frame {_frame}");
            }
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
            if (_boss != null && _boss.State == EnemyState.Windup && _boss.StateEndTick < server.Tick + 9 && bossD < _boss.Def.AttackRange + _boss.Radius + 1.0f)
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
            for (int i = _slams.Count - 1; i >= 0; i--)
            {
                var s = _slams[i];
                if (world.ServerTick < s.Tick) continue;
                _slams.RemoveAt(i);
                Slam(new Vector3(s.X, world.Map.HeightAt(s.X, s.Z), s.Z), s.Reach);
                float d = new Vector2(s.X - world.Local.X, s.Z - world.Local.Z).Length();
                _shake = MathF.Max(_shake, 0.16f * Mathf.Clamp(1.4f - d / 16f, 0f, 1f));
            }
            for (int i = _dust.Count - 1; i >= 0; i--)
            {
                var p = _dust[i];
                p.Age += dt;
                float t = p.Age / p.Life;
                if (t >= 1f) { p.Node.QueueFree(); _dust.RemoveAt(i); continue; }
                p.Node.Position += p.Vel * dt;
                p.Vel *= 0.92f;
                float size = p.Ring ? Mathf.Lerp(0.4f, p.Size, 1f - (1f - t) * (1f - t)) : p.Size * (0.5f + t);
                p.Node.Scale = p.Ring ? new Vector3(size, 1f, size) : Vector3.One * size;
                p.Mat.AlbedoColor = new Color(p.Mat.AlbedoColor, (p.Ring ? 0.8f : 0.55f) * (1f - t));
                _dust[i] = p;
            }
            _shake *= 0.86f;
            _screen.Camera.HOffset = _shake * ((float)_rng.NextDouble() * 2f - 1f);
            _screen.Camera.VOffset = _shake * ((float)_rng.NextDouble() * 2f - 1f);

            // The boss's entrance is seen from the street, then the carrier's own eyes take over.
            int since = _bossAt < 0 ? -1 : _frame - _bossAt;
            bool intro = since >= 0 && since < IntroTicks && _boss != null;
            if (intro)
            {
                float t = since / (float)IntroTicks, g = world.Map.HeightAt(_bossX, _bossZ);
                if (since == 0) { _bossX = _boss!.X; _bossZ = _boss.Z; }
                _screen.Camera.LookFrom(new Vector3(_bossX - 9f + 2.5f * t, g + 1.1f + 0.5f * t, _bossZ + 2.6f - 1.5f * t), new Vector3(_bossX, g + 2.7f, _bossZ));
                if (since >= 10 && !_named) { _named = true; Banner(BossName, "Beat it before the raid ends to open the exit", IntroTicks - 20); }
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
                if (cut) { _wideX = mx; _wideZ = mz; _angle = ClearAngle(world.Map, mx, mz); }
                _wideX += (mx - _wideX) * 0.05f; _wideZ += (mz - _wideZ) * 0.05f;
                _screen.Camera.LookFrom(new Vector3(_wideX + 11f * MathF.Cos(_angle), world.Map.HeightAt(_wideX, _wideZ) + 4.4f, _wideZ + 11f * MathF.Sin(_angle)), new Vector3(_wideX, world.Map.HeightAt(_wideX, _wideZ) + 1.7f, _wideZ));
            }
            else if (!intro && _screen.Camera.FreeLook) _screen.Camera.FreeLook = false;
            _screen.Hud.Visible = !intro && !wide;
        }

        /// <summary>The bearing nearest east with no building between the camera and the fight.</summary>
        private static float ClearAngle(WorldMap map, float x, float z)
        {
            foreach (float a in new[] { 0f, 0.3f, -0.3f, 0.6f, -0.6f, 0.9f, -0.9f, 1.3f, -1.3f, 1.8f, -1.8f, 2.4f, -2.4f, 3.1f })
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

        private void Slam(Vector3 at, float reach)
        {
            Add(MeshKit.Torus(0.9f, 1f), new Color(1f, 0.78f, 0.45f), at + new Vector3(0f, 0.12f, 0f), Vector3.Zero, 0.45f, reach * 1.25f, true);
            for (int i = 0; i < 18; i++)
            {
                float a = i * Mathf.Tau / 18f;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Add(new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 10, Rings = 5 }, new Color(0.72f, 0.62f, 0.5f), at + dir * reach * 0.6f + new Vector3(0f, 0.2f, 0f),
                    dir * (3.5f + 2f * (float)_rng.NextDouble()) + new Vector3(0f, 1.2f + 1.5f * (float)_rng.NextDouble(), 0f), 0.6f + 0.4f * (float)_rng.NextDouble(), 0.6f, false);
            }
        }

        private void Add(Mesh mesh, Color colour, Vector3 at, Vector3 velocity, float life, float size, bool ring)
        {
            var mat = new StandardMaterial3D { AlbedoColor = colour, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = ring ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel };
            var node = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = at, Scale = Vector3.One * 0.3f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _screen.AddChild(node);
            _dust.Add((node, mat, velocity, 0f, life, size, ring));
        }

        private void BuildUi()
        {
            var layer = new CanvasLayer { Name = "BossUi", Layer = 3 };
            AddChild(layer);
            Label Text(Control parent, int size, float y, Color colour)
            {
                var l = new Label { HorizontalAlignment = HorizontalAlignment.Center, Position = new Vector2(-500f, y), Size = new Vector2(1000f, size + 12f) };
                l.AddThemeFontSizeOverride("font_size", size);
                l.AddThemeColorOverride("font_color", colour);
                l.AddThemeColorOverride("font_outline_color", new Color(0.08f, 0.04f, 0.06f));
                l.AddThemeConstantOverride("outline_size", 10);
                parent.AddChild(l);
                return l;
            }
            _bar = new Control { AnchorLeft = 0.5f, AnchorRight = 0.5f, OffsetTop = 122f, Visible = false };
            layer.AddChild(_bar);
            Text(_bar, 20, 0f, new Color(1f, 0.93f, 0.82f)).Text = BossName;
            ColorRect Rect(float grow, Color c)
            {
                var r = new ColorRect { Color = c, Position = new Vector2(-BarWidth / 2f - grow, 32f - grow), Size = new Vector2(BarWidth + 2f * grow, 16f + 2f * grow) };
                _bar.AddChild(r);
                return r;
            }
            Rect(3f, new Color(0.08f, 0.04f, 0.06f, 0.9f));
            _lag = Rect(0f, new Color(1f, 0.85f, 0.55f));
            _fill = Rect(0f, new Color(0.85f, 0.16f, 0.14f));
            foreach (float at in new[] { 1f / 3f, 2f / 3f })
                _bar.AddChild(new ColorRect { Color = new Color(0.08f, 0.04f, 0.06f), Position = new Vector2(-BarWidth / 2f + BarWidth * at - 1f, 32f), Size = new Vector2(2f, 16f) });
            _title = new Control { AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.7f, AnchorBottom = 0.7f, Visible = false };
            layer.AddChild(_title);
            _titleText = Text(_title, 58, 0f, new Color(1f, 0.82f, 0.36f));
            _titleSub = Text(_title, 24, 76f, new Color(1f, 0.95f, 0.88f));
        }

        private int _bannerLeft;
        private bool _told;
        private string _foe = "";

        private void Banner(string title, string sub, int ticks)
        {
            _titleText.Text = title;
            _titleSub.Text = sub;
            _bannerLeft = ticks;
        }

        private void StepUi(int ticks)
        {
            if (_doneAt >= 0 && !_told)
            {
                _told = true;
                Banner(_won ? "EXIT OPEN" : "THE EXIT STAYS SHUT", _won ? $"{BossName} beaten in {(_doneAt - _bossAt) / 30f:0} seconds" : $"{BossName} got away. Next boss in 5 shifts", OutroTicks);
            }
            _title.Visible = _bannerLeft > 0;
            _bannerLeft -= ticks;
            _title.Modulate = new Color(1f, 1f, 1f, Mathf.Clamp(_bannerLeft / 10f, 0f, 1f));
            double share = _boss == null ? 1.0 : Math.Max(0.0, _boss.Hp / _boss.MaxHp);
            _barHp += (share - _barHp) * 0.08;
            _fill.Size = new Vector2(BarWidth * (float)share, 16f);
            _lag.Size = new Vector2(BarWidth * (float)Math.Max(share, _barHp), 16f);
            _bar.Visible = _bossAt >= 0 && _frame - _bossAt >= IntroTicks && (_doneAt < 0 || _frame < _doneAt + 45);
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
