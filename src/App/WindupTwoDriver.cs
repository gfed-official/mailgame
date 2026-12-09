using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Players;

namespace PerformativeMail.App
{
    /// <summary>
    /// Two-client check of the enemy wind-ups, <c>--windup-two=host</c> (a listening host that scripts the
    /// fights on the server) and <c>--windup-two=guest</c> (a remote client joined with <c>--join</c>). Both
    /// roles log, with their own server-tick clock, every <see cref="EnemyWindupEvent"/> and enemy shot they
    /// receive and every drop of their own health, aim at the fight and save a still mid-wind-up; the host
    /// runs five fights: a Raider hits a player who stands, a Raider misses a player who steps out, a Wall
    /// Breaker's fuse goes off, a Wall Breaker killed mid-fuse does not, an Archer's arrow flies and lands.
    /// </summary>
    public partial class WindupTwoDriver : Node
    {
        public bool Host;
        public string? ShotDir;

        private const float LaneZ = 28f, GuestX = 26f, HostX = 6f;
        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly string _role;
        private readonly List<string> _failures = new List<string>();
        private readonly HashSet<string> _shots = new HashSet<string>();
        private float _aimX, _aimZ = LaneZ, _aimY = 1.2f;
        private double _aimUntil;
        private float _lastHp = -1f;
        private int _frames, _blasts, _arrows, _lastArrowsDrawn;
        private int _arrowShotFrame = -1;
        private bool _done;

        // Host script.
        private int _step, _stepFrames;
        private Player? _guest, _me;
        private Enemy? _enemy;
        private ushort _enemyId;
        private uint _windupSeen;
        private float _hpAtStart;
        private int _blastsAtStart;

        public WindupTwoDriver() => _role = "?";
        public WindupTwoDriver(bool host) { Host = host; _role = host ? "host" : "guest"; }

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            if (!string.IsNullOrWhiteSpace(ShotDir)) DirAccess.MakeDirRecursiveAbsolute(ShotDir);
            session.Client.EventReceived += OnEvent;
            Log($"driver up; map {session.Client.World!.Map.WidthM:0}x{session.Client.World.Map.Rows * Sim.Core.SimConstants.TileSize:0} m");
        }

        private void Log(string text) => GD.Print($"[wt-{_role}] t={_session.Client.World?.ServerTick:0.00} {text}");

        private void OnEvent(SimEvent ev)
        {
            var world = _session.Client.World!;
            switch (ev)
            {
                case EnemyWindupEvent w:
                    Log($"EVENT windup enemy={w.Enemy.Counter} kind={w.Kind} strikeTick={w.StrikeTick} ticksLeft={(long)w.StrikeTick - (long)Math.Floor(world.ServerTick)} at=({w.X:0.0},{w.Z:0.0}) reach={w.Reach:0.00}");
                    _aimX = w.X; _aimZ = w.Z; _aimY = w.Kind == EnemyWindupKind.Fuse ? 0.9f : 1.2f; _aimUntil = Time.GetTicksMsec() + 2500;
                    _windupSeen = w.StrikeTick;
                    break;
                case EnemyShotEvent s:
                    if (s.Kind == EnemyShotKind.Blast) _blasts++;
                    if (s.Kind == EnemyShotKind.Arrow) { _arrows++; _arrowShotFrame = _frames; _aimX = (s.FromX + s.ToX) * 0.5f; _aimZ = (s.FromZ + s.ToZ) * 0.5f; _aimUntil = Time.GetTicksMsec() + 2500; }
                    Log($"EVENT shot {s.Kind} from=({s.FromX:0.0},{s.FromZ:0.0}) to=({s.ToX:0.0},{s.ToZ:0.0})");
                    break;
            }
        }

        private void Shot(string name)
        {
            if (string.IsNullOrWhiteSpace(ShotDir) || !_shots.Add(name)) return;
            string path = $"{ShotDir}/{_role}-{name}.png";
            Harness.SaveFrame(this, path);
            Log($"saved {path}");
        }

        public override void _Process(double delta)
        {
            if (_done) return;
            var client = _session.Client;
            var world = client.World;
            if (world == null) { Quit("lost the world"); return; }
            if (!world.HasLocal) return;
            _frames++;

            if (world.LocalHp < _lastHp - 0.01f) Log($"OWN HP {_lastHp:0} -> {world.LocalHp:0}");
            _lastHp = world.LocalHp;

            // Look at the fight, if there is one.
            if (Time.GetTicksMsec() < _aimUntil)
                ViewRay.Aim(world.Local, _aimX, world.Map.HeightAt(_aimX, _aimZ) + _aimY, _aimZ, out client.Input.YawRadians, out client.Input.PitchRadians);

            // A still of each kind of wind-up about two thirds in, and of an arrow in the air.
            foreach (var kv in world.EnemyWindups)
            {
                var w = kv.Value;
                double span = Math.Max(1.0, w.StrikeTick - w.StartTick), progress = (world.ServerTick + client.TickFraction - w.StartTick) / span;
                if (progress >= 0.55 && progress <= 0.85) Shot($"{w.Kind}-windup");
            }
            if (_screen.Effects.ArrowsDrawn > _lastArrowsDrawn) { _lastArrowsDrawn = _screen.Effects.ArrowsDrawn; _arrowShotFrame = _frames; }
            if (_arrowShotFrame >= 0 && _frames >= _arrowShotFrame + 2 && _frames <= _arrowShotFrame + 4) Shot("arrow-flight");

            if (!Host)
            {
                if (_frames > 60 * 120 * 3) Quit("guest timeout");
                return;
            }
            Script(world);
        }

        private void Quit(string why)
        {
            _done = true;
            Log($"DONE: {why}; failures={_failures.Count}");
            foreach (string f in _failures) GD.PrintErr($"[wt-{_role}] FAIL: {f}");
            GetTree().CreateTimer(1.0).Timeout += () => GetTree().Quit(_failures.Count == 0 ? 0 : 1);
        }

        private void Check(bool ok, string pass, string fail)
        {
            if (ok) Log($"CHECK OK: {pass}");
            else { _failures.Add(fail); Log($"CHECK FAIL: {fail}"); }
        }

        private void Next() { _step++; _stepFrames = 0; }

        private void Clear(SimWorld server)
        {
            if (_enemy != null && _enemy.Hp > 0f) server.DamageEnemy(_enemy, 99999f, null);
            _enemy = null;
            _guest!.Hp = _guest.MaxHp;
            _me!.Hp = _me.MaxHp;
        }

        private Enemy? Spawn(SimWorld server, string id, float x, float z)
        {
            var e = server.SpawnEnemy(_session.Content.Enemy(id), x, z);
            if (e == null) { _failures.Add($"could not spawn {id}"); Quit("spawn failed"); return null; }
            _enemyId = (ushort)e.Id.Counter;
            _blastsAtStart = _blasts;
            return e;
        }

        /// <summary>The scripted fights; one step per phase, every wait bounded.</summary>
        private void Script(ClientWorld world)
        {
            var server = _session.Server!.World;
            _stepFrames++;
            _me ??= server.GetPlayer(world.LocalId);
            foreach (var p in server.Players) if (p != _me) _guest = p;
            if (_me == null) return;
            if (_step == 0)
            {
                if (_guest == null || _stepFrames < 90) return;
                Log($"guest joined as {_guest.Id}; players {server.Players.Count}");
                _guest.Move.X = GuestX; _guest.Move.Z = LaneZ;
                _me.Move.X = HostX; _me.Move.Z = LaneZ;
                Next();
                return;
            }
            if (_guest == null) { Quit("guest left"); return; }
            if (_stepFrames > 60 * 30) { _failures.Add($"step {_step} timed out"); Log($"step {_step} timed out"); Clear(server); _step = 99; }

            switch (_step)
            {
                // 1. A Raider swings at a guest who stands still: windup event first, damage on its strike tick.
                case 1:
                    if (_stepFrames < 60) return;
                    _guest.Hp = _guest.MaxHp; _hpAtStart = _guest.Hp;
                    _enemy = Spawn(server, "barbarian", GuestX + 1.5f, LaneZ);
                    Log($"STEP 1 raider spawned at the standing guest, server tick {server.Tick}");
                    Next();
                    return;
                case 2:
                    if (_guest.Hp < _hpAtStart)
                    {
                        Log($"server: guest hit at tick {server.Tick} (last windup strikeTick {_windupSeen})");
                        Check(_windupSeen != 0 && server.Tick >= _windupSeen && server.Tick <= _windupSeen + 8, "the standing guest was hit no earlier than the strike tick (polled once per frame, so up to a few ticks late)", $"standing guest hit at tick {server.Tick}, strike tick {_windupSeen}");
                        Clear(server); Next();
                    }
                    return;
                // 2. A Raider winds up at the host, who steps out of reach.
                case 3:
                    if (_stepFrames < 90) return;
                    _windupSeen = 0;
                    _me.Hp = _me.MaxHp; _hpAtStart = _me.Hp;
                    _me.Move.X = HostX; _me.Move.Z = LaneZ;
                    _enemy = Spawn(server, "barbarian", HostX + 1.5f, LaneZ);
                    Log($"STEP 2 raider spawned at the host, server tick {server.Tick}");
                    Next();
                    return;
                case 4:
                    if (_windupSeen == 0 || !world.EnemyWindups.ContainsKey(_enemyId)) return;
                    _me.Move.X = HostX - 3f;
                    Log($"host steps out (3 m back) at server tick {server.Tick}, strike at {_windupSeen}");
                    Next();
                    return;
                case 5:
                    if (server.Tick < _windupSeen + 20) return;
                    Check(_me.Hp >= _hpAtStart, "the host who stepped out took no damage", $"stepped-out host lost health ({_me.Hp:0}/{_hpAtStart:0})");
                    Clear(server); Next();
                    return;
                // 3. A Wall Breaker's fuse runs out against a guest who stays.
                case 6:
                    if (_stepFrames < 60) return;
                    _windupSeen = 0; _me.Move.X = HostX; _guest.Move.X = GuestX;
                    _guest.Hp = _guest.MaxHp; _hpAtStart = _guest.Hp;
                    _enemy = Spawn(server, "wall_breaker", GuestX + 4f, LaneZ);
                    Log($"STEP 3 wall breaker spawned, server tick {server.Tick}");
                    Next();
                    return;
                case 7:
                    if (_blasts <= _blastsAtStart) return;
                    Log($"blast event on the host client; guest hp {_guest.Hp:0}/{_hpAtStart:0}, windup strike tick {_windupSeen}, server tick {server.Tick}");
                    Check(_guest.Hp < _hpAtStart, "the fuse ran out and the blast hurt the guest", "the wall breaker blast did no damage to the standing guest");
                    Clear(server); Next();
                    return;
                // 4. A Wall Breaker killed mid-fuse never goes off.
                case 8:
                    if (_stepFrames < 90) return;
                    _windupSeen = 0; _guest.Hp = _guest.MaxHp; _hpAtStart = _guest.Hp;
                    _enemy = Spawn(server, "wall_breaker", GuestX + 4f, LaneZ);
                    Log($"STEP 4 wall breaker spawned, server tick {server.Tick}");
                    Next();
                    return;
                case 9:
                    if (_windupSeen == 0 || server.Tick < _windupSeen - 6) return;
                    Log($"killing the wall breaker mid-fuse at server tick {server.Tick}, strike was {_windupSeen}");
                    server.DamageEnemy(_enemy!, 99999f, null);
                    _enemy = null; _blastsAtStart = _blasts;
                    Next();
                    return;
                case 10:
                    if (server.Tick < _windupSeen + 20) return;
                    Check(_blasts == _blastsAtStart && _guest.Hp >= _hpAtStart, "the killed wall breaker did not blast and the guest is unharmed", $"blast after the kill (blasts +{_blasts - _blastsAtStart}, guest hp {_guest.Hp:0}/{_hpAtStart:0})");
                    Clear(server); Next();
                    return;
                // 5. An Archer's arrow is seen in the air and lands.
                case 11:
                    if (_stepFrames < 90) return;
                    _windupSeen = 0; _arrows = 0; _guest.Hp = _guest.MaxHp; _hpAtStart = _guest.Hp;
                    _enemy = Spawn(server, "archer", GuestX + 12f, LaneZ);
                    Log($"STEP 5 archer spawned 12 m off, server tick {server.Tick}");
                    Next();
                    return;
                case 12:
                    if (_arrows == 0) return;
                    Log($"arrow loosed at server tick {server.Tick}; guest hp {_guest.Hp:0}");
                    Next();
                    return;
                case 13:
                    if (_stepFrames < 90) return;
                    Log($"after the flight: guest hp {_guest.Hp:0}/{_hpAtStart:0}");
                    Check(_arrows > 0, "an arrow shot reached the clients", "no arrow shot event");
                    Clear(server); Next();
                    return;
                default:
                    Quit("script finished");
                    return;
            }
        }
    }
}
