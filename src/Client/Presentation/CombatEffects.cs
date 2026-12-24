using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// What a fight looks like in the concept video, played from the server's events: the package
    /// leaving the cannon, the orange blast with its smoke and embers, the spark of a hammer that
    /// connects, the dust where an enemy fell, and the glowing coins it left, which fly to whoever
    /// walks up to them. Nothing here feeds back into the game.
    /// </summary>
    public partial class CombatEffects : Node3D
    {
        private const float CoinFlySeconds = 0.4f;
        private const double BagHurrySeconds = 8.0;
        private static readonly Color Gold = new Color("ffc93c");
        private static readonly Color Fire = new Color("ff8a2a");

        private struct Particle
        {
            public Node3D Node;
            public Vector3 Velocity;
            public float Age, Life, Gravity, Drag, StartScale, EndScale;
        }

        private sealed class Shot
        {
            public Node3D Node = null!;
            public Vector3 Velocity;
            public float Age, Life, Trail;
        }

        private sealed class Flash
        {
            public MeshInstance3D Node = null!;
            public StandardMaterial3D Material = null!;
            public OmniLight3D? Light;
            public float Age, Life, Radius;
        }

        private sealed class LootView
        {
            public Node3D Root = null!;
            public Node3D Coins = null!;
            public int CoinCount, ItemCount;
            public float Age;
        }

        private sealed class PerkDropView
        {
            public Node3D Root = null!;
            public Node3D Crystal = null!;
            public Node3D Halo = null!;
            public OmniLight3D? Light;
            public Color Colour;
            public float Age;
        }

        private sealed class FlyingCoin
        {
            public Node3D Node = null!;
            public Vector3 From;
            public EntityId To;
            public float Age, Delay;
        }

        /// <summary>Blasts played so far (the smoke test looks for the one it fired).</summary>
        public int Blasts { get; private set; }
        /// <summary>Those of them that hurt at least one raider.</summary>
        public int BlastsThatHit { get; private set; }
        public int LootViewCount => _loot.Count;
        /// <summary>Glowing perk pickups drawn in the world right now.</summary>
        public int PerkDropViewCount => _perkDrops.Count;
        /// <summary>The 3D label node currently rendered above perk drop <paramref name="dropId"/>, or null if absent.</summary>
        public SizedLabel3D? PerkDropLabel(uint dropId) =>
            _perkDrops.TryGetValue(dropId, out var view) ? view.Root.GetNodeOrNull<SizedLabel3D>("PerkLabel") : null;
        /// <summary>The 3D label text currently rendered above perk drop <paramref name="dropId"/>, or empty if absent.</summary>
        public string PerkDropLabelText(uint dropId) => PerkDropLabel(dropId)?.Text ?? "";
        /// <summary>Sparkle bursts played when a perk pickup was collected.</summary>
        public int PerkPickupsBurst { get; private set; }
        /// <summary>Raiders' arrows drawn so far (doc 05 §2 Archer).</summary>
        public int ArrowsDrawn { get; private set; }
        /// <summary>Stones loosed from a Slingshot drawn so far, and those that struck a raider (doc 05 §1.2).</summary>
        public int SlingStonesDrawn { get; private set; }
        public int SlingStonesThatHit { get; private set; }
        /// <summary>Data-driven shop weapon effects played so far (ML-52).</summary>
        public int WeaponEffectsPlayed { get; private set; }
        /// <summary>Active spinning Boomerang Parcel flight meshes currently drawn.</summary>
        public int BoomerangsActive => _boomerangs.Count;
        /// <summary>Position and return state of the active visual boomerang matching <paramref name="boomerangId"/> (or first active if 0).</summary>
        public bool TryGetBoomerangVisual(uint boomerangId, out Vector3 position, out bool returning)
        {
            for (int i = 0; i < _boomerangs.Count; i++)
            {
                var b = _boomerangs[i];
                if (boomerangId != 0 && b.BoomerangId != boomerangId) continue;
                position = b.Root.Position;
                returning = b.Returning;
                return true;
            }
            position = Vector3.Zero;
            returning = false;
            return false;
        }
        /// <summary>Boomerang throws, return reversals, and target impacts drawn so far.</summary>
        public int BoomerangsThrown { get; private set; }
        public int BoomerangReturnsSeen { get; private set; }
        public int BoomerangHitsSeen { get; private set; }
        /// <summary>Wall Breakers seen going off.</summary>
        public int WallBreakerBlasts { get; private set; }
        /// <summary>Of them, those that went off at something built; and where the last one went off.</summary>
        public int WallBreakerBlastsAtConstructs { get; private set; }
        public Vector3 LastWallBreakerBlast { get; private set; }
        /// <summary>Balloons' bombs dropped so far, those still falling, those that went off at something built, and where the last one fell.</summary>
        public int BombsDropped { get; private set; }
        public int BombsFalling => _bombs.Count;
        public int BombsAtConstructs { get; private set; }
        public Vector3 LastBomb { get; private set; }

        /// <summary>An arrow from an Archer, flying to where the server says it struck.</summary>
        private sealed class Arrow
        {
            public Node3D Node = null!;
            public Vector3 From, To;
            public float Age, Life;
            /// <summary>A Slingshot's Stone: no arc to speak of, and a spark only where it struck.</summary>
            public bool Stone, Spark = true;
        }

        /// <summary>A Balloon's bomb falling from its basket to where the server says it will explode.</summary>
        private sealed class Bomb
        {
            public Node3D Node = null!;
            public Node3D? Ring;
            public MeshInstance3D? Fill;
            public Vector3 From, To;
            public float Age, Life, TelegraphRadius;
        }

        private readonly List<Bomb> _bombs = new List<Bomb>();
        private float _bombFallSeconds = 0.5f;
        private float _bombDrop = 6f;
        private float _balloonBombRadius = 2f;
        private float _wallBreakerBlastRadius = 1.5f;
        private float _playerRadius = 0.4f;
        private float _arrowSpeed = 24f;
        private readonly List<Arrow> _arrows = new List<Arrow>();
        /// <summary>Death bags drawn in the world right now.</summary>
        public int BagViewCount => _bags.Count;

        /// <summary>A pooled glowing beam/streak (Letter Opener stab/arc, Stamp Shooter tracer, Bulk Mailer envelope rays).</summary>
        private sealed class BeamFx
        {
            public MeshInstance3D Node = null!;
            public StandardMaterial3D Material = null!;
            public Color BaseColor;
            public float Width, Height, Length, Age, Life;
        }

        /// <summary>A pooled postage-stamp square impact flash for the Stamp Shooter.</summary>
        private sealed class StampFx
        {
            public Node3D Root = null!;
            public StandardMaterial3D OuterMat = null!;
            public StandardMaterial3D InnerMat = null!;
            public float Age, Life;
        }

        /// <summary>A pooled particle sphere (Bulk Mailer muzzle puff, weapon hit sparks, boomerang trail).</summary>
        private sealed class PooledPuff
        {
            public MeshInstance3D Node = null!;
            public StandardMaterial3D Material = null!;
            public Vector3 Velocity;
            public Color BaseColor;
            public float Age, Life, Gravity, Drag, StartScale, EndScale;
        }

        /// <summary>A pooled spinning Boomerang Parcel flying out and homing back to its thrower.</summary>
        private sealed class BoomerangFx
        {
            public uint BoomerangId;
            public EntityId Owner;
            public Node3D Root = null!;
            public Node3D TiltNode = null!;
            public Node3D SpinNode = null!;
            public MeshInstance3D[] OuterTrail = null!;
            public MeshInstance3D[] InnerTrail = null!;
            public float X, Z, DirX, DirZ, Speed, Range, Travelled, ReturnTravelled, Spin;
            public float ReturnX, ReturnZ;
            public bool Returning;
        }

        private const int MaxBeamPool = 64;
        private const int MaxStampPool = 16;
        private const int MaxPuffPool = 64;
        private const int MaxBoomerangFxPool = 16;
        private const int BoomerangTrailSegments = 5;

        private readonly List<BeamFx> _beams = new List<BeamFx>(24);
        private readonly Stack<BeamFx> _beamPool = new Stack<BeamFx>(24);
        private readonly List<StampFx> _stamps = new List<StampFx>(8);
        private readonly Stack<StampFx> _stampPool = new Stack<StampFx>(8);
        private readonly List<PooledPuff> _puffs = new List<PooledPuff>(32);
        private readonly Stack<PooledPuff> _puffPool = new Stack<PooledPuff>(32);
        private readonly List<BoomerangFx> _boomerangs = new List<BoomerangFx>(8);
        private readonly Stack<BoomerangFx> _boomerangPool = new Stack<BoomerangFx>(8);
        private BoxMesh? _beamMesh;
        private SphereMesh? _puffMesh;
        private QuadMesh? _stampOuterMesh;
        private QuadMesh? _stampInnerMesh;

        private readonly List<Particle> _particles = new List<Particle>();
        private readonly List<Shot> _shots = new List<Shot>();
        private readonly List<Flash> _flashes = new List<Flash>();
        private readonly List<FlyingCoin> _flying = new List<FlyingCoin>();
        private readonly Dictionary<uint, LootView> _loot = new Dictionary<uint, LootView>();
        private readonly Dictionary<uint, PerkDropView> _perkDrops = new Dictionary<uint, PerkDropView>();
        private readonly Dictionary<uint, Node3D> _bags = new Dictionary<uint, Node3D>();
        private readonly List<uint> _gone = new List<uint>();
        private readonly Random _random = new Random(7);
        private ClientRuntime _client = null!;
        private PlayersView _players = null!;
        private float _cannonSpeed, _cannonRange, _blastRadius, _hammerRange;

        public void Setup(ClientRuntime client, PlayersView players)
        {
            _client = client;
            _players = players;
            ContentReloaded();
            client.EventReceived += OnEvent;
        }

        /// <summary>The balance's numbers for the shots and swings drawn; read again after a hot reload.</summary>
        public void ContentReloaded()
        {
            var balance = _client.World!.Content.Balance;
            _cannonSpeed = balance.GetFloat("cannonSpeed");
            _cannonRange = balance.GetFloat("cannonRange");
            _blastRadius = balance.GetFloat("cannonBlastRadius");
            _hammerRange = balance.GetFloat("hammerRange");
            _arrowSpeed = balance.GetFloat("enemyArrowSpeed");
            _bombFallSeconds = balance.GetFloat("enemyBombFallSeconds");
            _playerRadius = balance.GetFloat("playerRadius");
            _bombDrop = 6f;
            _balloonBombRadius = 2f;
            _wallBreakerBlastRadius = 1.5f;
            foreach (var def in _client.World.Content.Enemies)
            {
                if (def.Airborne) { _bombDrop = def.Altitude; _balloonBombRadius = def.BombRadius; }
                if (def.Suicide) _wallBreakerBlastRadius = def.BlastRadius;
            }
        }

        public override void _ExitTree()
        {
            if (_client != null) _client.EventReceived -= OnEvent;
        }

        private void OnEvent(SimEvent ev)
        {
            var map = _client.World?.Map;
            switch (ev)
            {
                case AttackEvent e:
                {
                    float yaw = PlayerInput.YawToRadians(e.Yaw);
                    var forward = new Vector3(-Mathf.Sin(yaw), 0f, -Mathf.Cos(yaw));
                    if (e.Weapon == Weapon.Cannon)
                        Shoot(new Vector3(e.X + forward.X * 0.7f, TerrainCombat.CannonMuzzleY(map, e.X, e.Z), e.Z + forward.Z * 0.7f), forward);
                    else if (e.Hits > 0)
                        Spark(new Vector3(e.X + forward.X * (_hammerRange * 0.6f), TerrainCombat.HammerSparkY(map, e.X, e.Z), e.Z + forward.Z * (_hammerRange * 0.6f)));
                    break;
                }
                case SlingshotFiredEvent e:
                {
                    float toY = e.Hit == SlingHit.Air ? TerrainCombat.AirHitY(map, e.ToX, e.ToZ, _bombDrop) : Height(e.ToX, e.ToZ) + (e.Hit == SlingHit.Ground ? 1.1f : 0.1f);
                    Loose(new Vector3(e.FromX, Height(e.FromX, e.FromZ) + 1.4f, e.FromZ), new Vector3(e.ToX, toY, e.ToZ), stone: true, spark: e.Hit != SlingHit.None);
                    SlingStonesDrawn++;
                    if (e.Hit != SlingHit.None) SlingStonesThatHit++;
                    break;
                }
                case WeaponFiredEvent e:
                    PlayWeaponFired(e);
                    break;
                case BoomerangEvent e:
                    PlayBoomerangEvent(e);
                    break;
                case BlastEvent e:
                    Blast(new Vector3(e.X, TerrainCombat.CannonBlastY(map, e.X, e.Z), e.Z), cannon: true, _blastRadius);
                    if (e.Hits > 0) BlastsThatHit++;
                    break;
                case EnemyShotEvent e when e.Kind == EnemyShotKind.Arrow:
                    Loose(new Vector3(e.FromX, Height(e.FromX, e.FromZ) + 1.45f, e.FromZ), new Vector3(e.ToX, Height(e.ToX, e.ToZ) + (e.AtConstruct ? 0.9f : 1.25f), e.ToZ));
                    break;
                case EnemyShotEvent e when e.Kind == EnemyShotKind.Blast:
                    Blast(new Vector3(e.ToX, TerrainCombat.CannonBlastY(map, e.ToX, e.ToZ), e.ToZ), cannon: false, _wallBreakerBlastRadius);
                    WallBreakerBlasts++;
                    if (e.AtConstruct) WallBreakerBlastsAtConstructs++;
                    LastWallBreakerBlast = new Vector3(e.ToX, TerrainCombat.GroundEffectY(map, e.ToX, e.ToZ), e.ToZ);
                    break;
                case EnemyShotEvent e when e.Kind == EnemyShotKind.Bomb:
                    Drop(new Vector3(e.ToX, TerrainCombat.GroundEffectY(map, e.ToX, e.ToZ), e.ToZ));
                    BombsDropped++;
                    if (e.AtConstruct) BombsAtConstructs++;
                    LastBomb = new Vector3(e.ToX, TerrainCombat.GroundEffectY(map, e.ToX, e.ToZ), e.ToZ);
                    break;
                case EnemyDiedEvent e:
                    Puff(new Vector3(e.X, TerrainCombat.EnemyDeathPuffY(map, e.X, e.Z), e.Z), e.Mega ? 9 : 5, new Color("b9a892"), 0.45f);
                    break;
                case LootTakenEvent e:
                    if (e.Coins > 0 && _loot.TryGetValue(e.LootId, out var loot)) FlyCoins(loot.Root.Position, e.Player, e.Coins);
                    break;
                case PerkPickedEvent e when e.DropId != 0:
                    if (_perkDrops.TryGetValue(e.DropId, out var picked))
                    {
                        PerkBurst(picked.Root.Position + Vector3.Up * 1.05f, picked.Colour);
                        PerkPickupsBurst++;
                    }
                    break;
            }
        }

        public override void _Process(double delta)
        {
            var world = _client?.World;
            if (world == null) return;
            float dt = (float)delta;
            SyncLoot(world, dt);
            SyncPerkDrops(world, dt);
            SyncBags(world);
            StepShots(dt);
            StepArrows(dt, world);
            StepBombs(dt, world.Paused);
            StepFlashes(dt);
            StepParticles(dt);
            float vfxDt = Mathf.Min(dt, 0.05f);
            StepBeams(vfxDt);
            StepStamps(vfxDt);
            StepPooledPuffs(vfxDt);
            StepBoomerangs(Mathf.Min(dt, 5f * SimConstants.TickDt), world);
            StepCoins(dt);
        }

        // --- arrows -------------------------------------------------------------------------------

        private float Height(float x, float z) => _client.World?.Map.HeightAt(x, z) ?? 0f;

        private const float StoneSpeed = 45f;

        private void Loose(Vector3 from, Vector3 to, bool stone, bool spark)
        {
            var pebble = new Node3D { Name = "Sling Stone" };
            pebble.AddChild(MeshKit.Instance(MeshKit.Sphere(0.06f, 8), MeshKit.Mat(new Color("8d8a83"), MeshKit.MatteRough), Vector3.Zero));
            pebble.Position = from;
            AddChild(pebble);
            _arrows.Add(new Arrow { Node = pebble, From = from, To = to, Life = Mathf.Max(0.08f, from.DistanceTo(to) / StoneSpeed), Stone = stone, Spark = spark });
        }

        private void Loose(Vector3 from, Vector3 to)
        {
            var arrow = new Node3D { Name = "Arrow" };
            var wood = MeshKit.Mat(new Color("8a5a32"), MeshKit.SatinSoft);
            arrow.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.03f, 0.03f, 0.75f)), wood, Vector3.Zero));
            arrow.AddChild(MeshKit.Instance(MeshKit.Cone(0.035f, 0.1f, 6), MeshKit.Mat(new Color("8b9099"), MeshKit.Steel), new Vector3(0f, 0f, -0.42f), new Vector3(-90f, 0f, 0f)));
            arrow.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.01f, 0.08f, 0.14f)), MeshKit.Mat(new Color("e9dfc8"), MeshKit.Matte), new Vector3(0f, 0f, 0.33f)));
            arrow.Position = from;
            AddChild(arrow);
            // Match the sim's horizontal speed (enemyArrowSpeed) exactly so flight and impact align.
            float horiz = new Vector2(to.X - from.X, to.Z - from.Z).Length();
            _arrows.Add(new Arrow { Node = arrow, From = from, To = to, Life = Mathf.Max(0.02f, horiz / _arrowSpeed) });
            ArrowsDrawn++;
        }

        private void StepArrows(float dt, ClientWorld world)
        {
            float hitR = _playerRadius + SimWorld.EnemyArrowHitRadius;
            float hitRSq = hitR * hitR;
            for (int i = _arrows.Count - 1; i >= 0; i--)
            {
                var a = _arrows[i];
                if (!a.Stone && world.Paused) continue;
                a.Age += dt;
                if (a.Age >= a.Life)
                {
                    if (a.Spark) Spark(a.To);
                    a.Node.QueueFree();
                    _arrows.RemoveAt(i);
                    continue;
                }
                // A low arc, pointing along its flight; a Stone's flatter.
                float t = a.Age / a.Life, rise = a.From.DistanceTo(a.To) * (a.Stone ? 0.02f : 0.06f);
                var at = a.From.Lerp(a.To, t) + Vector3.Up * (4f * rise * t * (1f - t));
                if (!a.Stone && a.Age >= 0.03f && ArrowHitPlayer(world, at, hitRSq))
                {
                    Spark(at);
                    a.Node.QueueFree();
                    _arrows.RemoveAt(i);
                    continue;
                }
                var ahead = a.From.Lerp(a.To, Mathf.Min(1f, t + 0.05f)) + Vector3.Up * (4f * rise * (t + 0.05f) * (1f - t - 0.05f));
                a.Node.Position = at;
                if (ahead.DistanceSquaredTo(at) > 1e-6f) a.Node.LookAt(ahead, Vector3.Up);
            }
        }

        private bool ArrowHitPlayer(ClientWorld world, Vector3 at, float hitRSq)
        {
            foreach (var p in world.Players.Values)
            {
                if (p.Dead || p.Away || p.Protected) continue;
                if (!_players.TryGetPosition(p.Id, out var feet)) continue;
                float dx = feet.X - at.X, dz = feet.Z - at.Z;
                if (dx * dx + dz * dz <= hitRSq
                    && (world.Map.Relief == null || TerrainCombat.OverlapsSpan(at.Y, feet.Y, feet.Y + TerrainCombat.PlayerBodyHeight)))
                    return true;
            }
            return false;
        }

        // --- bombs ------------------------------------------------------------------------------

        /// <summary>A round black bomb with a lit fuse and ground blast ring, falling for enemyBombFallSeconds.</summary>
        private void Drop(Vector3 ground)
        {
            var bomb = new Node3D { Name = "Bomb" };
            bomb.AddChild(MeshKit.Instance(MeshKit.Sphere(0.26f, 14), MeshKit.Mat(new Color("1f1d22"), MeshKit.Iron), Vector3.Zero));
            bomb.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.08f, 0.08f, 0.1f, 10), MeshKit.Mat(new Color("8b9099"), MeshKit.Steel), new Vector3(0f, 0.27f, 0f)));
            bomb.AddChild(MeshKit.Instance(MeshKit.Sphere(0.06f, 8), MeshKit.Glow(Fire, 5f), new Vector3(0f, 0.38f, 0f)));
            var from = ground + Vector3.Up * (_bombDrop - 0.3f);
            bomb.Position = from;
            AddChild(bomb);

            float telegraphRadius = _balloonBombRadius + _playerRadius;
            var ring = new Node3D { Name = "BombTelegraph", Position = ground + Vector3.Up * 0.05f };
            var rimMat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                AlbedoColor = new Color(1f, 0.24f, 0.12f, 0.9f),
            };
            var fillMat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                AlbedoColor = new Color(1f, 0.28f, 0.12f, 0.28f),
            };
            var rim = MeshKit.Instance(MeshKit.Torus(0.93f, 1.0f), rimMat, Vector3.Zero);
            rim.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            rim.Scale = new Vector3(telegraphRadius, 1f, telegraphRadius);
            var fill = MeshKit.Instance(MeshKit.Cylinder(1f, 1f, 0.015f, 24), fillMat, Vector3.Zero);
            fill.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            fill.Scale = new Vector3(telegraphRadius * 0.15f, 1f, telegraphRadius * 0.15f);
            ring.AddChild(rim);
            ring.AddChild(fill);
            AddChild(ring);

            _bombs.Add(new Bomb { Node = bomb, Ring = ring, Fill = fill, From = from, To = ground + Vector3.Up * 0.3f, Life = _bombFallSeconds, TelegraphRadius = telegraphRadius });
        }

        private void StepBombs(float dt, bool paused)
        {
            if (paused) return;
            for (int i = _bombs.Count - 1; i >= 0; i--)
            {
                var b = _bombs[i];
                b.Age += dt;
                if (b.Age >= b.Life)
                {
                    Blast(b.To + Vector3.Up * 0.4f, cannon: false, _balloonBombRadius);
                    b.Node.QueueFree();
                    b.Ring?.QueueFree();
                    _bombs.RemoveAt(i);
                    continue;
                }
                // Falling, faster and faster, as the ground fill expands to the exact hit edge.
                float t = b.Age / b.Life;
                b.Node.Position = b.From.Lerp(b.To, t * t);
                b.Node.Rotation = new Vector3(t * 2f, 0f, t * 1.3f);
                if (b.Fill != null)
                {
                    float r = b.TelegraphRadius * Mathf.Lerp(0.15f, 1f, t);
                    b.Fill.Scale = new Vector3(r, 1f, r);
                }
            }
        }

        // --- the cannon -------------------------------------------------------------------------

        private void Shoot(Vector3 from, Vector3 forward)
        {
            var parcel = WeaponModels.Parcel(0.3f);
            parcel.Position = from;
            AddChild(parcel);
            _shots.Add(new Shot { Node = parcel, Velocity = forward * _cannonSpeed, Life = _cannonRange / _cannonSpeed + 0.1f });
            // The muzzle's cough.
            Puff(from, 3, new Color("e9e2d6"), 0.2f);
        }

        private void StepShots(float dt)
        {
            for (int i = _shots.Count - 1; i >= 0; i--)
            {
                var shot = _shots[i];
                shot.Age += dt;
                shot.Node.Position += shot.Velocity * dt;
                shot.Node.Rotation += new Vector3(9f, 4f, 0f) * dt;
                if ((shot.Trail -= dt) <= 0f)
                {
                    shot.Trail = 0.035f;
                    Emit(MeshKit.Sphere(0.5f, 8), MeshKit.Mat(new Color("e9e2d6"), MeshKit.MatteRough), shot.Node.Position, Vector3.Up * 0.4f, 0.45f, 0.18f, 0.02f, 0f, 2f);
                }
                if (shot.Age < shot.Life) continue;
                shot.Node.QueueFree();
                _shots.RemoveAt(i);
            }
        }

        /// <summary>A cannon package going off (counted in <see cref="Blasts"/>, its parcel taken out of the air), a Wall Breaker's keg, or a Balloon's bomb.</summary>
        private void Blast(Vector3 at, bool cannon, float radius)
        {
            if (cannon) Blasts++;
            // The package that got there is the one closest to where the server says it went off.
            int nearest = cannon ? -1 : int.MinValue;
            float best = 36f;
            for (int i = 0; i < _shots.Count && nearest != int.MinValue; i++)
            {
                float d = _shots[i].Node.Position.DistanceSquaredTo(at);
                if (d >= best) continue;
                best = d;
                nearest = i;
            }
            if (nearest >= 0)
            {
                _shots[nearest].Node.QueueFree();
                _shots.RemoveAt(nearest);
            }

            var material = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = new Color(1f, 0.72f, 0.3f, 0.9f),
            };
            var ball = MeshKit.Instance(MeshKit.Sphere(1f, 20), material, at);
            ball.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            AddChild(ball);
            var flash = new Flash { Node = ball, Material = material, Life = 0.28f, Radius = radius };
            if (!WorldView.Cheap)
            {
                flash.Light = new OmniLight3D { LightColor = Fire, LightEnergy = 7f, OmniRange = radius * 5f, Position = at + Vector3.Up * 0.5f };
                AddChild(flash.Light);
            }
            _flashes.Add(flash);

            int smoke = WorldView.Cheap ? 4 : 8, embers = WorldView.Cheap ? 6 : 16;
            var dark = MeshKit.Mat(new Color("3a3540"), MeshKit.MatteRough);
            for (int i = 0; i < smoke; i++)
            {
                var push = Ring(1.6f) + Vector3.Up * Range(1.2f, 3f);
                Emit(MeshKit.Blob(0.5f, 0.22f, 2.4f, 1 + i % 3, Vector3.One, 6), dark, at + Ring(0.5f), push, Range(1.1f, 1.8f), 0.5f, Range(1.6f, 2.4f), -0.4f, 1.6f);
            }
            var ember = MeshKit.Glow(Fire, 3.5f);
            for (int i = 0; i < embers; i++)
                Emit(MeshKit.Sphere(0.06f, 8), ember, at, Ring(Range(2.5f, 6.5f)) + Vector3.Up * Range(3f, 7.5f), Range(0.7f, 1.3f), 1f, 0.3f, 13f, 0.3f);
        }

        private void StepFlashes(float dt)
        {
            for (int i = _flashes.Count - 1; i >= 0; i--)
            {
                var flash = _flashes[i];
                flash.Age += dt;
                float t = Mathf.Clamp(flash.Age / flash.Life, 0f, 1f);
                flash.Node.Scale = Vector3.One * Mathf.Lerp(0.25f, 1f, Mathf.Ease(t, 0.4f)) * flash.Radius;
                var colour = flash.Material.AlbedoColor;
                colour.A = 0.9f * (1f - t) * (1f - t);
                flash.Material.AlbedoColor = colour;
                if (flash.Light != null) flash.Light.LightEnergy = 7f * (1f - t);
                if (t < 1f) continue;
                flash.Node.QueueFree();
                flash.Light?.QueueFree();
                _flashes.RemoveAt(i);
            }
        }

        // --- hits and falls ---------------------------------------------------------------------

        private void Spark(Vector3 at)
        {
            var spark = MeshKit.Glow(new Color("ffe9a8"), 3f);
            for (int i = 0; i < (WorldView.Cheap ? 4 : 8); i++)
                Emit(MeshKit.Sphere(0.045f, 8), spark, at, Ring(Range(1.5f, 4f)) + Vector3.Up * Range(0.5f, 3.5f), Range(0.25f, 0.45f), 1f, 0.2f, 9f, 0.5f);
            Emit(MeshKit.Sphere(0.5f, 12), spark, at, Vector3.Zero, 0.12f, 0.3f, 0.7f, 0f, 0f);
        }

        private void Puff(Vector3 at, int count, Color colour, float size)
        {
            var material = MeshKit.Mat(colour, MeshKit.MatteRough);
            for (int i = 0; i < count; i++)
                Emit(MeshKit.Sphere(0.5f, 10), material, at + Ring(size * 0.6f), Ring(0.9f) + Vector3.Up * Range(0.4f, 1.3f), Range(0.5f, 0.9f), size, size * 2.2f, -0.2f, 1.8f);
        }

        /// <summary>One mesh that flies, grows or shrinks from one size to another, and is gone at the end of its life.</summary>
        private void Emit(Mesh mesh, Material material, Vector3 at, Vector3 velocity, float life, float startScale, float endScale, float gravity, float drag)
        {
            var node = MeshKit.Instance(mesh, material, at);
            node.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            node.Scale = Vector3.One * startScale;
            AddChild(node);
            _particles.Add(new Particle { Node = node, Velocity = velocity, Life = life, Gravity = gravity, Drag = drag, StartScale = startScale, EndScale = endScale });
        }

        private void StepParticles(float dt)
        {
            var map = _client.World?.Map;
            for (int i = _particles.Count - 1; i >= 0; i--)
            {
                var p = _particles[i];
                p.Age += dt;
                if (p.Age >= p.Life)
                {
                    p.Node.QueueFree();
                    _particles.RemoveAt(i);
                    continue;
                }
                p.Velocity.Y -= p.Gravity * dt;
                p.Velocity *= Mathf.Exp(-p.Drag * dt);
                var position = p.Node.Position + p.Velocity * dt;
                // Embers bounce once and lie still on local terrain.
                float floorY = TerrainCombat.EmberFloorY(map, position.X, position.Z);
                if (position.Y < floorY && p.Gravity > 0f)
                {
                    position.Y = floorY;
                    p.Velocity = new Vector3(p.Velocity.X * 0.4f, -p.Velocity.Y * 0.3f, p.Velocity.Z * 0.4f);
                }
                p.Node.Position = position;
                float t = p.Age / p.Life;
                // Grows to its size, then shrinks away over the last third.
                float fade = 1f - Mathf.SmoothStep(0.66f, 1f, t);
                p.Node.Scale = Vector3.One * Mathf.Max(0.001f, Mathf.Lerp(p.StartScale, p.EndScale, Mathf.Ease(t, 0.5f)) * fade);
                _particles[i] = p;
            }
        }

        // --- loot -------------------------------------------------------------------------------

        private void SyncLoot(ClientWorld world, float dt)
        {
            foreach (var loot in world.Loot.Values)
            {
                if (!_loot.TryGetValue(loot.Id, out var view))
                {
                    view = new LootView { Root = new Node3D { Name = $"Loot{loot.Id}", Position = new Vector3(loot.X, TerrainCombat.LootGroundY(world.Map, loot.X, loot.Z), loot.Z) }, CoinCount = -1 };
                    AddChild(view.Root);
                    _loot[loot.Id] = view;
                }
                if (view.CoinCount != loot.Coins || view.ItemCount != loot.Items.Count) Rebuild(view, loot);
                view.Age += dt;
                // Out of the body with a hop, then turning and bobbing in place.
                float pop = Mathf.Clamp(view.Age / 0.35f, 0f, 1f);
                view.Root.Scale = Vector3.One * Mathf.Max(0.001f, Mathf.Ease(pop, 0.4f));
                view.Coins.Position = new Vector3(0f, 0.45f + Mathf.Sin(pop * Mathf.Pi) * 0.5f + Mathf.Sin(view.Age * 2.4f) * 0.07f, 0f);
                view.Coins.Rotation = new Vector3(0f, view.Age * 2.2f, 0f);
            }
            if (_loot.Count == world.Loot.Count) return;
            _gone.Clear();
            foreach (uint id in _loot.Keys)
                if (!world.Loot.ContainsKey(id)) _gone.Add(id);
            foreach (uint id in _gone)
            {
                _loot[id].Root.QueueFree();
                _loot.Remove(id);
            }
        }

        private void Rebuild(LootView view, ClientLoot loot)
        {
            foreach (var child in view.Root.GetChildren()) child.QueueFree();
            view.CoinCount = loot.Coins;
            view.ItemCount = loot.Items.Count;
            view.Coins = new Node3D { Name = "Coins" };
            view.Root.AddChild(view.Coins);
            float size = loot.Mega ? 1.35f : 1f;
            int coins = loot.Coins <= 0 ? 0 : Math.Clamp(1 + loot.Coins / 4, 1, 5);
            for (int i = 0; i < coins; i++)
            {
                float a = i * Mathf.Tau / Math.Max(1, coins);
                var at = coins == 1 ? Vector3.Zero : new Vector3(Mathf.Cos(a) * 0.28f, (i % 2) * 0.12f, Mathf.Sin(a) * 0.28f);
                var coin = Coin(size);
                coin.Position = at;
                coin.Rotation = new Vector3(0f, a, 0f);
                view.Coins.AddChild(coin);
            }
            if (loot.Items.Count == 0) return;
            var parcel = WeaponModels.Parcel(0.34f * size);
            parcel.Position = new Vector3(0f, 0.13f * size, 0f);
            parcel.Rotation = new Vector3(0f, loot.Id * 1.3f, 0f);
            view.Root.AddChild(parcel);
        }

        // --- perk pickups (doc 09 §2.10) --------------------------------------------------------

        private void SyncPerkDrops(ClientWorld world, float dt)
        {
            foreach (var drop in world.PerkDrops.Values)
            {
                if (!_perkDrops.TryGetValue(drop.Id, out var view))
                {
                    view = BuildPerkDrop(world, drop);
                    AddChild(view.Root);
                    _perkDrops[drop.Id] = view;
                }
                view.Age += dt;
                float pop = Mathf.Clamp(view.Age / 0.35f, 0f, 1f);
                view.Root.Scale = Vector3.One * Mathf.Max(0.001f, Mathf.Ease(pop, 0.4f));
                float y = 1.05f + Mathf.Sin(pop * Mathf.Pi) * 0.45f + Mathf.Sin(view.Age * 2.8f) * 0.12f;
                view.Crystal.Position = new Vector3(0f, y, 0f);
                view.Crystal.Rotation = new Vector3(0f, view.Age * 1.9f, 0f);
                view.Halo.Position = new Vector3(0f, y, 0f);
                view.Halo.Rotation = new Vector3(Mathf.DegToRad(28f), -view.Age * 1.4f, 0f);
                if (view.Light != null) view.Light.LightEnergy = 2.4f + 0.4f * Mathf.Sin(view.Age * 4.5f);
            }
            if (_perkDrops.Count == world.PerkDrops.Count) return;
            _gone.Clear();
            foreach (uint id in _perkDrops.Keys)
                if (!world.PerkDrops.ContainsKey(id)) _gone.Add(id);
            foreach (uint id in _gone)
            {
                _perkDrops[id].Root.QueueFree();
                _perkDrops.Remove(id);
            }
        }

        private static PerkDropView BuildPerkDrop(ClientWorld world, ClientPerkDrop drop)
        {
            var colour = Palette.PerkRarity(drop.Rarity);
            var root = new Node3D
            {
                Name = $"PerkDrop{drop.Id}",
                Position = new Vector3(drop.X, world.Map.HeightAt(drop.X, drop.Z), drop.Z),
            };

            // Glowing double-pyramid crystal core tinted by rarity (Common / Uncommon / Rare).
            var crystal = new Node3D { Name = "Crystal", Position = new Vector3(0f, 1.05f, 0f) };
            var coreMat = MeshKit.Glow(colour, 2.8f);
            var top = MeshKit.Instance(MeshKit.Cone(0.24f, 0.34f, 6), coreMat, new Vector3(0f, 0.17f, 0f));
            top.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            var bottom = MeshKit.Instance(MeshKit.Cone(0.24f, 0.34f, 6), coreMat, new Vector3(0f, -0.17f, 0f), new Vector3(180f, 0f, 0f));
            bottom.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            crystal.AddChild(top);
            crystal.AddChild(bottom);
            root.AddChild(crystal);

            // Orbiting rarity halo ring around the crystal.
            var halo = new Node3D { Name = "Halo", Position = new Vector3(0f, 1.05f, 0f) };
            var ring = MeshKit.Instance(MeshKit.Torus(0.36f, 0.42f), MeshKit.Glow(colour, 2.0f), Vector3.Zero);
            ring.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            halo.AddChild(ring);
            root.AddChild(halo);

            // Ground ring and soft vertical beacon column so the drop reads clearly across the street.
            var groundMat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                AlbedoColor = new Color(colour, 0.65f),
            };
            var groundRing = MeshKit.Instance(MeshKit.Torus(0.45f, 0.56f), groundMat, new Vector3(0f, 0.05f, 0f));
            groundRing.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            root.AddChild(groundRing);

            var beamMat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                AlbedoColor = new Color(colour, 0.22f),
            };
            var beam = MeshKit.Instance(MeshKit.Cylinder(0.22f, 0.08f, 2.8f, 12), beamMat, new Vector3(0f, 1.4f, 0f));
            beam.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            root.AddChild(beam);

            OmniLight3D? light = null;
            if (!WorldView.Cheap)
            {
                light = new OmniLight3D { LightColor = colour, LightEnergy = 2.6f, OmniRange = 5.5f, Position = new Vector3(0f, 1.15f, 0f) };
                root.AddChild(light);
            }

            root.AddChild(new SizedLabel3D
            {
                Name = "PerkLabel",
                Text = HudText.PerkDropLabel(drop),
                Position = new Vector3(0f, 2.15f, 0f),
                FontSize = 36,
                PixelSize = 0.01f,
                OutlineSize = 8,
                Modulate = colour,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                FadeStart = 18f,
                FadeEnd = 28f,
                // A perk drop matters more than a house address behind it; against a teammate's name, the nearer wins.
                Rank = 2,
            });

            return new PerkDropView { Root = root, Crystal = crystal, Halo = halo, Light = light, Colour = colour };
        }

        private void PerkBurst(Vector3 at, Color colour)
        {
            var glow = MeshKit.Glow(colour, 3.2f);
            int count = WorldView.Cheap ? 6 : 12;
            for (int i = 0; i < count; i++)
                Emit(MeshKit.Sphere(0.06f, 8), glow, at, Ring(Range(1.4f, 3.8f)) + Vector3.Up * Range(1.8f, 4.5f), Range(0.45f, 0.8f), 1.1f, 0.2f, 7f, 0.8f);
        }

        // --- death bags -------------------------------------------------------------------------

        /// <summary>Bags marked as holding a Lost Parcel, since the view began.</summary>
        public int LostParcelsMarked { get; private set; }

        /// <summary>How near a Lost Parcel's mark is read: the Lost Parcels event's metres (30), else 30.</summary>
        private static float LostParcelMarkMetres(ClientWorld world)
        {
            foreach (var e in world.Content.RunEvents)
                if (e.Has(Sim.Content.RunEventRule.LostParcels)) return (float)e.Param("markMetres", 30);
            return 30f;
        }

        private void SyncBags(ClientWorld world)
        {
            foreach (var bag in world.Bags.Values)
            {
                if (!_bags.TryGetValue(bag.ContainerId, out var view))
                {
                    view = Satchel();
                    view.Name = $"Bag{bag.ContainerId}";
                    view.Position = new Vector3(bag.X, world.Map.HeightAt(bag.X, bag.Z), bag.Z);
                    view.Rotation = new Vector3(0f, bag.ContainerId * 1.9f, 0f);
                    AddChild(view);
                    _bags[bag.ContainerId] = view;
                }
                // Doc 10 §6 Lost Parcels "marked at ≤ 30 m": a world label over a bag with one, read from close by only.
                if (bag.LostParcel && view.GetNodeOrNull("LostParcel") == null)
                {
                    float mark = LostParcelMarkMetres(world);
                    view.AddChild(new SizedLabel3D
                    {
                        Name = "LostParcel", Text = "LOST PARCEL", Position = new Vector3(0f, 1.1f, 0f), FontSize = 40, PixelSize = 0.01f,
                        OutlineSize = 7, Modulate = Gold, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                        FadeStart = Mathf.Max(0f, mark - 5f), FadeEnd = mark,
                    });
                    LostParcelsMarked++;
                }
                // The last seconds it throbs: whoever means to fetch it has to go now.
                double left = world.BagSecondsLeft(bag);
                float throb = left < BagHurrySeconds ? 1f + 0.08f * Mathf.Sin((float)left * Mathf.Tau * 2f) : 1f;
                view.Scale = Vector3.One * throb;
            }
            if (_bags.Count == world.Bags.Count) return;
            _gone.Clear();
            foreach (uint id in _bags.Keys)
                if (!world.Bags.ContainsKey(id)) _gone.Add(id);
            foreach (uint id in _gone)
            {
                Puff(_bags[id].Position + Vector3.Up * 0.3f, 4, new Color("b9a892"), 0.3f);
                _bags[id].QueueFree();
                _bags.Remove(id);
            }
        }

        /// <summary>A carrier's satchel lying on its back: body, flap, buckle and the strap beside it.</summary>
        private static Node3D Satchel()
        {
            var root = new Node3D();
            var leather = MeshKit.Mat(new Color("7a4a2b"), MeshKit.Matte);
            var flap = MeshKit.Mat(new Color("5e3620"), MeshKit.Matte);
            var brass = MeshKit.Mat(new Color("d9a441"), MeshKit.Brass);
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.62f, 0.3f, 0.46f), 0.1f), leather, new Vector3(0f, 0.15f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.66f, 0.07f, 0.34f), 0.03f), flap, new Vector3(0f, 0.3f, -0.07f), new Vector3(-6f, 0f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.1f, 0.04f, 0.08f), 0.015f), brass, new Vector3(0f, 0.325f, 0.08f)));
            root.AddChild(MeshKit.Instance(MeshKit.Torus(0.2f, 0.24f), leather, new Vector3(0.36f, 0.03f, 0.1f)));
            // An envelope half out of it: the bag is where the mail is.
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.3f, 0.02f, 0.2f), 0.008f), MeshKit.Mat(new Color("f3ead6"), MeshKit.Matte), new Vector3(-0.12f, 0.31f, 0.2f), new Vector3(14f, 20f, 0f)));
            return root;
        }

        /// <summary>A glowing gold disc on its edge, as on the path in the video.</summary>
        private static Node3D Coin(float size)
        {
            var coin = new Node3D { Name = "Coin" };
            var disc = MeshKit.Instance(MeshKit.Cylinder(0.15f * size, 0.15f * size, 0.035f * size, 18), MeshKit.Glow(Gold, 1.6f), Vector3.Zero, new Vector3(90f, 0f, 0f));
            disc.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            coin.AddChild(disc);
            return coin;
        }

        private void FlyCoins(Vector3 from, EntityId to, int coins)
        {
            int count = Math.Clamp(1 + coins / 4, 1, 6);
            for (int i = 0; i < count; i++)
            {
                var coin = Coin(0.7f);
                coin.Position = from + Vector3.Up * 0.5f;
                coin.Visible = false;
                AddChild(coin);
                _flying.Add(new FlyingCoin { Node = coin, From = from + Vector3.Up * 0.5f + Ring(0.25f), To = to, Delay = i * 0.05f });
            }
        }

        private void StepCoins(float dt)
        {
            for (int i = _flying.Count - 1; i >= 0; i--)
            {
                var coin = _flying[i];
                if ((coin.Delay -= dt) > 0f) continue;
                coin.Age += dt;
                float t = Mathf.Clamp(coin.Age / CoinFlySeconds, 0f, 1f);
                if (t >= 1f || !_players.TryGetPosition(coin.To, out var feet))
                {
                    coin.Node.QueueFree();
                    _flying.RemoveAt(i);
                    continue;
                }
                // Up in an arc and into the satchel.
                var to = feet + Vector3.Up * 1.0f;
                var at = coin.From.Lerp(to, t * t);
                at.Y += Mathf.Sin(t * Mathf.Pi) * 0.6f;
                coin.Node.Visible = true;
                coin.Node.Position = at;
                coin.Node.Rotation = new Vector3(0f, coin.Age * 14f, 0f);
                coin.Node.Scale = Vector3.One * (1f - 0.5f * t);
            }
        }

        // --- shop weapons (ML-52, pooled, zero steady-state heap allocations) -------------------

        private void EnsureWeaponMeshes()
        {
            if (_beamMesh != null) return;
            _beamMesh = new BoxMesh { Size = Vector3.One };
            _puffMesh = new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 8, Rings = 5 };
            _stampOuterMesh = new QuadMesh { Size = new Vector2(0.52f, 0.52f) };
            _stampInnerMesh = new QuadMesh { Size = new Vector2(0.36f, 0.36f) };
        }

        private void PlayWeaponFired(WeaponFiredEvent e)
        {
            var world = _client?.World;
            if (world == null || e.Item >= world.Content.Items.Count) return;
            var w = world.Content.Items[e.Item].Weapon;
            if (w == null) return;
            WeaponEffectsPlayed++;

            float yaw = PlayerInput.YawToRadians(e.Yaw);
            var forward = new Vector3(-Mathf.Sin(yaw), 0f, -Mathf.Cos(yaw));
            var right = new Vector3(Mathf.Cos(yaw), 0f, -Mathf.Sin(yaw));
            float groundY = Height(e.FromX, e.FromZ);
            var origin = new Vector3(e.FromX, groundY, e.FromZ);

            switch (w.Kind)
            {
                case WeaponKind.Melee:
                {
                    // Letter Opener: crisp, short silver stab streak and tapered crescent arc in front of the crosshair (no blobs).
                    var stabStart = origin + forward * 0.48f + right * 0.12f + Vector3.Up * 1.40f;
                    var stabTip = origin + forward * Mathf.Min(1.14f, w.Range * 0.64f) - right * 0.01f + Vector3.Up * 1.48f;
                    SpawnBeam(stabStart, stabTip, width: 0.020f, height: 0.010f, new Color(0.97f, 0.99f, 1.0f, 0.98f), life: 0.18f);
                    SpawnBeam(stabStart + Vector3.Up * 0.005f, stabTip, width: 0.038f, height: 0.006f, new Color(0.76f, 0.86f, 0.96f, 0.62f), life: 0.15f);

                    // Crisp tapered silver crescent arc curving cleanly across the front of the crosshair (inner edge meets tips).
                    float arcR = Mathf.Min(0.96f, w.Range * 0.54f);
                    float halfArc = w.HalfArcRadians * 0.88f;
                    const int segs = 8;
                    Vector3 prevOuter = default, prevInner = default;
                    for (int s = 0; s <= segs; s++)
                    {
                        float f = s / (float)segs;
                        float a = yaw + Mathf.Lerp(-halfArc, halfArc, f);
                        float curve = Mathf.Sin(f * Mathf.Pi);
                        float rOut = arcR + curve * 0.13f;
                        float rIn = rOut - 0.032f * curve;
                        float dy = (f - 0.5f) * 0.14f;
                        float sx = -Mathf.Sin(a), sz = -Mathf.Cos(a);
                        var ptOut = origin + new Vector3(sx * rOut, 1.46f + dy, sz * rOut);
                        var ptIn = origin + new Vector3(sx * rIn, 1.456f + dy, sz * rIn);
                        if (s > 0)
                        {
                            float taper = Mathf.Sin(((s - 0.5f) / segs) * Mathf.Pi);
                            SpawnBeam(prevOuter, ptOut, width: 0.006f + 0.022f * taper, height: 0.006f + 0.010f * taper,
                                new Color(0.95f, 0.98f, 1.0f, 0.96f), life: 0.20f);
                            SpawnBeam(prevInner, ptIn, width: 0.004f + 0.014f * taper, height: 0.004f + 0.007f * taper,
                                new Color(0.70f, 0.82f, 0.94f, 0.58f), life: 0.16f);
                        }
                        prevOuter = ptOut;
                        prevInner = ptIn;
                    }

                    // Short crisp metallic cross-glint needles at impact (no round puffs).
                    if (e.Hits > 0)
                    {
                        var hitPos = origin + forward * Mathf.Min(1.06f, w.Range * 0.60f) + Vector3.Up * 1.46f;
                        var up = Vector3.Up;
                        var glintBright = new Color(1.0f, 0.99f, 0.95f, 0.96f);
                        var glintSilver = new Color(0.82f, 0.90f, 0.99f, 0.88f);
                        var d1 = (right * 0.85f + up * 0.52f).Normalized() * 0.105f;
                        var d2 = (right * 0.52f - up * 0.85f).Normalized() * 0.095f;
                        SpawnBeam(hitPos - d1, hitPos + d1, width: 0.009f, height: 0.009f, glintBright, life: 0.16f);
                        SpawnBeam(hitPos - d2, hitPos + d2, width: 0.008f, height: 0.008f, glintSilver, life: 0.15f);
                    }
                    break;
                }
                case WeaponKind.Hitscan:
                {
                    // Stamp Shooter: thin bright tracer + small square stamp impact flash in front of target body.
                    var muzzle = origin + forward * 0.58f + right * 0.16f + Vector3.Up * 1.24f;
                    var tracerColor = new Color(1.0f, 0.92f, 0.36f, 0.96f);
                    for (int i = 0; i < e.Rays.Count; i++)
                    {
                        var ray = e.Rays[i];
                        float toY = ray.Hit == SlingHit.Air ? TerrainCombat.AirHitY(world.Map, ray.ToX, ray.ToZ, _bombDrop) : Height(ray.ToX, ray.ToZ) + (ray.Hit == SlingHit.Ground ? 1.18f : 0.95f);
                        var to = new Vector3(ray.ToX, toY, ray.ToZ);
                        var delta = to - muzzle;
                        float len = delta.Length();
                        var surface = ray.Hit != SlingHit.None && len > 0.6f ? to - delta / len * 0.48f : to;
                        SpawnBeam(muzzle, surface, width: 0.044f, height: 0.044f, tracerColor, life: 0.24f);
                        if (ray.Hit != SlingHit.None)
                        {
                            SpawnStampFlash(surface, life: 0.32f);
                            WeaponSparkBurst(surface, new Color(1.0f, 0.95f, 0.6f, 0.95f), new Color(0.95f, 0.3f, 0.25f, 0.92f), WorldView.Cheap ? 3 : 5);
                        }
                    }
                    // Quick tiny muzzle glint.
                    SpawnPooledPuff(muzzle, forward * 1.2f, new Color(1.0f, 0.95f, 0.65f, 0.85f), 0.12f, 0.12f, 0.04f, 0f, 3f);
                    break;
                }
                case WeaponKind.Spread:
                {
                    // Bulk Mailer: 5 envelope-white tracers in a fan + crisp muzzle puff.
                    var muzzle = origin + forward * 0.82f + right * 0.18f + Vector3.Up * 1.20f;
                    int puffCount = WorldView.Cheap ? 4 : 6;
                    for (int p = 0; p < puffCount; p++)
                    {
                        var vel = forward * Range(1.4f, 3.2f) + Ring(Range(0.5f, 1.3f)) + Vector3.Up * Range(0.15f, 0.8f);
                        SpawnPooledPuff(muzzle + Ring(0.06f), vel, new Color(0.95f, 0.92f, 0.84f, 0.64f), Range(0.24f, 0.38f), 0.10f, 0.26f, -0.3f, 2.8f);
                    }
                    SpawnPooledPuff(muzzle, forward * 0.8f, new Color(1.0f, 0.96f, 0.82f, 0.82f), 0.12f, 0.15f, 0.04f, 0f, 2f);
                    var envelopeWhite = new Color(0.99f, 0.97f, 0.91f, 0.95f);
                    for (int i = 0; i < e.Rays.Count; i++)
                    {
                        var ray = e.Rays[i];
                        float toY = ray.Hit == SlingHit.Air ? TerrainCombat.AirHitY(world.Map, ray.ToX, ray.ToZ, _bombDrop) : Height(ray.ToX, ray.ToZ) + (ray.Hit == SlingHit.Ground ? 1.16f : 1.02f);
                        var to = new Vector3(ray.ToX, toY, ray.ToZ);
                        var delta = to - muzzle;
                        float len = delta.Length();
                        var surface = ray.Hit != SlingHit.None && len > 0.6f ? to - delta / len * 0.44f : to;
                        SpawnBeam(muzzle, surface, width: 0.085f, height: 0.030f, envelopeWhite, life: 0.30f);
                        if (ray.Hit != SlingHit.None)
                            WeaponSparkBurst(surface, envelopeWhite, new Color(1.0f, 0.86f, 0.45f, 0.95f), 2);
                    }
                    break;
                }
            }
        }

        private void PlayBoomerangEvent(BoomerangEvent e)
        {
            var world = _client?.World;
            if (world == null) return;
            switch (e.Stage)
            {
                case BoomerangStage.Thrown:
                {
                    WeaponEffectsPlayed++;
                    BoomerangsThrown++;
                    // Remove any stale visual with the same id before spawning.
                    RecycleBoomerangById(e.BoomerangId);
                    var fx = AcquireBoomerang();
                    float speed = 18f, range = 18f;
                    if (e.Item < world.Content.Items.Count && world.Content.Items[e.Item].Weapon is { } w)
                    {
                        if (w.Speed > 0f) speed = w.Speed;
                        if (w.Range > 0f) range = w.Range;
                    }
                    float yaw = PlayerInput.YawToRadians(e.Yaw);
                    fx.BoomerangId = e.BoomerangId;
                    fx.Owner = e.Owner;
                    fx.X = e.X;
                    fx.Z = e.Z;
                    fx.DirX = -Mathf.Sin(yaw);
                    fx.DirZ = -Mathf.Cos(yaw);
                    fx.Speed = speed;
                    fx.Range = range;
                    fx.Travelled = 0f;
                    fx.ReturnTravelled = 0f;
                    fx.Spin = 0.45f;
                    fx.Returning = false;
                    if (_players.TryGetPosition(e.Owner, out var ownerPos))
                    {
                        fx.ReturnX = ownerPos.X;
                        fx.ReturnZ = ownerPos.Z;
                    }
                    else
                    {
                        fx.ReturnX = e.X;
                        fx.ReturnZ = e.Z;
                    }
                    UpdateBoomerangVisual(fx);
                    fx.Root.Visible = true;
                    _boomerangs.Add(fx);
                    break;
                }
                case BoomerangStage.Return:
                {
                    BoomerangReturnsSeen++;
                    for (int i = 0; i < _boomerangs.Count; i++)
                    {
                        var fx = _boomerangs[i];
                        if (fx.BoomerangId != e.BoomerangId) continue;
                        fx.X = e.X;
                        fx.Z = e.Z;
                        fx.Returning = true;
                        fx.ReturnTravelled = 0f;
                        UpdateBoomerangVisual(fx);
                        SpawnPooledPuff(fx.Root.Position, Vector3.Up * 0.4f, new Color(0.86f, 0.54f, 0.20f, 0.72f), 0.22f, 0.20f, 0.42f, 0f, 2f);
                        break;
                    }
                    break;
                }
                case BoomerangStage.Hit:
                {
                    BoomerangHitsSeen++;
                    float y = e.Hit == SlingHit.Air ? TerrainCombat.AirHitY(world.Map, e.X, e.Z, _bombDrop) : Height(e.X, e.Z) + 1.18f;
                    WeaponSparkBurst(new Vector3(e.X, y, e.Z), new Color(0.95f, 0.72f, 0.30f, 0.95f), new Color(0.80f, 0.48f, 0.18f, 0.92f), WorldView.Cheap ? 4 : 6);
                    break;
                }
                case BoomerangStage.Gone:
                    RecycleBoomerangById(e.BoomerangId);
                    break;
            }
        }

        private void WeaponSparkBurst(Vector3 at, Color primary, Color accent, int count)
        {
            SpawnPooledPuff(at, Vector3.Zero, primary, 0.16f, 0.24f, 0.52f, 0f, 0f);
            for (int i = 0; i < count; i++)
            {
                var vel = Ring(Range(1.4f, 3.6f)) + Vector3.Up * Range(0.4f, 2.6f);
                SpawnPooledPuff(at, vel, (i & 1) == 0 ? primary : accent, Range(0.20f, 0.34f), 0.12f, 0.03f, 8f, 0.8f);
            }
        }

        private void SpawnBeam(Vector3 from, Vector3 to, float width, float height, Color colour, float life)
        {
            var delta = to - from;
            float len = delta.Length();
            if (len < 0.02f) return;
            EnsureWeaponMeshes();

            BeamFx fx;
            if (_beamPool.Count > 0)
            {
                fx = _beamPool.Pop();
            }
            else if (_beams.Count < MaxBeamPool)
            {
                var mat = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                    NoDepthTest = false,
                };
                var node = new MeshInstance3D { Name = "WeaponBeam", Mesh = _beamMesh, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(node);
                fx = new BeamFx { Node = node, Material = mat };
            }
            else
            {
                // Recycle the oldest active beam when at capacity.
                fx = _beams[0];
                _beams.RemoveAt(0);
            }

            var dir = delta / len;
            var up = Mathf.Abs(dir.Y) > 0.98f ? Vector3.Right : Vector3.Up;
            fx.BaseColor = colour;
            fx.Width = width;
            fx.Height = height;
            fx.Length = len;
            fx.Age = 0f;
            fx.Life = life;
            fx.Material.AlbedoColor = colour;
            fx.Node.Position = (from + to) * 0.5f;
            fx.Node.Basis = Basis.LookingAt(dir, up);
            fx.Node.Scale = new Vector3(width, height, len);
            fx.Node.Visible = true;
            _beams.Add(fx);
        }

        private void StepBeams(float dt)
        {
            for (int i = _beams.Count - 1; i >= 0; i--)
            {
                var fx = _beams[i];
                fx.Age += dt;
                if (fx.Age >= fx.Life)
                {
                    fx.Node.Visible = false;
                    _beams.RemoveAt(i);
                    _beamPool.Push(fx);
                    continue;
                }
                float t = fx.Age / fx.Life;
                float fade = 1f - t;
                var c = fx.BaseColor;
                c.A = fx.BaseColor.A * fade;
                fx.Material.AlbedoColor = c;
                float thin = Mathf.Lerp(1f, 0.25f, t);
                fx.Node.Scale = new Vector3(fx.Width * thin, fx.Height * thin, fx.Length);
            }
        }

        private void SpawnStampFlash(Vector3 at, float life)
        {
            EnsureWeaponMeshes();
            StampFx fx;
            if (_stampPool.Count > 0)
            {
                fx = _stampPool.Pop();
            }
            else if (_stamps.Count < MaxStampPool)
            {
                var root = new Node3D { Name = "StampImpact" };
                var outerMat = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                    BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
                    BillboardKeepScale = true,
                    RenderPriority = 1,
                };
                var innerMat = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                    BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
                    BillboardKeepScale = true,
                    RenderPriority = 2,
                };
                var outer = new MeshInstance3D { Mesh = _stampOuterMesh, MaterialOverride = outerMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                var inner = new MeshInstance3D { Mesh = _stampInnerMesh, MaterialOverride = innerMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                root.AddChild(outer);
                root.AddChild(inner);
                AddChild(root);
                fx = new StampFx { Root = root, OuterMat = outerMat, InnerMat = innerMat };
            }
            else
            {
                fx = _stamps[0];
                _stamps.RemoveAt(0);
            }

            fx.Age = 0f;
            fx.Life = life;
            fx.OuterMat.AlbedoColor = new Color(0.98f, 0.94f, 0.82f, 0.96f);
            fx.InnerMat.AlbedoColor = new Color(0.90f, 0.22f, 0.22f, 0.98f);
            fx.Root.Position = at;
            fx.Root.Scale = Vector3.One * 0.7f;
            fx.Root.Visible = true;
            _stamps.Add(fx);
        }

        private void StepStamps(float dt)
        {
            for (int i = _stamps.Count - 1; i >= 0; i--)
            {
                var fx = _stamps[i];
                fx.Age += dt;
                if (fx.Age >= fx.Life)
                {
                    fx.Root.Visible = false;
                    _stamps.RemoveAt(i);
                    _stampPool.Push(fx);
                    continue;
                }
                float t = fx.Age / fx.Life;
                float pop = t < 0.3f ? Mathf.Lerp(0.65f, 1.25f, t / 0.3f) : Mathf.Lerp(1.25f, 0.85f, (t - 0.3f) / 0.7f);
                fx.Root.Scale = Vector3.One * pop;
                float alpha = 1f - t * t;
                var o = fx.OuterMat.AlbedoColor; o.A = 0.96f * alpha; fx.OuterMat.AlbedoColor = o;
                var n = fx.InnerMat.AlbedoColor; n.A = 0.98f * alpha; fx.InnerMat.AlbedoColor = n;
            }
        }

        private void SpawnPooledPuff(Vector3 at, Vector3 velocity, Color colour, float life, float startScale, float endScale, float gravity, float drag)
        {
            EnsureWeaponMeshes();
            PooledPuff p;
            if (_puffPool.Count > 0)
            {
                p = _puffPool.Pop();
            }
            else if (_puffs.Count < MaxPuffPool)
            {
                var mat = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                };
                var node = new MeshInstance3D { Name = "WeaponPuff", Mesh = _puffMesh, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(node);
                p = new PooledPuff { Node = node, Material = mat };
            }
            else
            {
                p = _puffs[0];
                _puffs.RemoveAt(0);
            }

            p.Velocity = velocity;
            p.BaseColor = colour;
            p.Age = 0f;
            p.Life = life;
            p.Gravity = gravity;
            p.Drag = drag;
            p.StartScale = startScale;
            p.EndScale = endScale;
            p.Material.AlbedoColor = colour;
            p.Node.Position = at;
            p.Node.Scale = Vector3.One * startScale;
            p.Node.Visible = true;
            _puffs.Add(p);
        }

        private void StepPooledPuffs(float dt)
        {
            for (int i = _puffs.Count - 1; i >= 0; i--)
            {
                var p = _puffs[i];
                p.Age += dt;
                if (p.Age >= p.Life)
                {
                    p.Node.Visible = false;
                    _puffs.RemoveAt(i);
                    _puffPool.Push(p);
                    continue;
                }
                p.Velocity.Y -= p.Gravity * dt;
                p.Velocity *= Mathf.Exp(-p.Drag * dt);
                p.Node.Position += p.Velocity * dt;
                float t = p.Age / p.Life;
                float scale = Mathf.Max(0.005f, Mathf.Lerp(p.StartScale, p.EndScale, t));
                p.Node.Scale = Vector3.One * scale;
                var c = p.BaseColor;
                c.A = p.BaseColor.A * (1f - t);
                p.Material.AlbedoColor = c;
            }
        }

        private BoomerangFx AcquireBoomerang()
        {
            if (_boomerangPool.Count > 0) return _boomerangPool.Pop();
            if (_boomerangs.Count >= MaxBoomerangFxPool)
            {
                var oldest = _boomerangs[0];
                _boomerangs.RemoveAt(0);
                return oldest;
            }
            EnsureWeaponMeshes();
            var root = new Node3D { Name = "BoomerangFlight" };
            var tiltNode = new Node3D { Name = "Tilt" };
            var spinNode = new Node3D { Name = "Spin" };
            // ~0.67 m span kraft-brown parcel boomerang with darker string band and red stamp.
            var parcel = WeaponModels.BoomerangParcel(scale: 1.60f, flat: true);
            spinNode.AddChild(parcel);
            tiltNode.AddChild(spinNode);
            root.AddChild(tiltNode);

            // Pooled sleek tapered warm kraft/amber wake ribbon behind the parcel (outer kraft + inner warm amber core, zero white).
            var outerTrail = new MeshInstance3D[BoomerangTrailSegments];
            var innerTrail = new MeshInstance3D[BoomerangTrailSegments];
            Color[] outerColors =
            {
                new Color(0.80f, 0.46f, 0.16f, 0.74f),
                new Color(0.76f, 0.43f, 0.15f, 0.60f),
                new Color(0.72f, 0.39f, 0.14f, 0.44f),
                new Color(0.67f, 0.36f, 0.13f, 0.28f),
                new Color(0.60f, 0.31f, 0.11f, 0.14f),
            };
            Color[] innerColors =
            {
                new Color(0.96f, 0.68f, 0.26f, 0.90f),
                new Color(0.92f, 0.61f, 0.22f, 0.74f),
                new Color(0.86f, 0.54f, 0.19f, 0.54f),
                new Color(0.79f, 0.47f, 0.16f, 0.34f),
                new Color(0.72f, 0.40f, 0.14f, 0.16f),
            };
            for (int k = 0; k < BoomerangTrailSegments; k++)
            {
                var matOut = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                    AlbedoColor = outerColors[k],
                };
                var segOut = new MeshInstance3D
                {
                    Name = $"TrailOuter{k}",
                    Mesh = _beamMesh,
                    MaterialOverride = matOut,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Visible = false,
                };
                root.AddChild(segOut);
                outerTrail[k] = segOut;

                var matIn = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                    AlbedoColor = innerColors[k],
                };
                var segIn = new MeshInstance3D
                {
                    Name = $"TrailInner{k}",
                    Mesh = _beamMesh,
                    MaterialOverride = matIn,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Visible = false,
                };
                root.AddChild(segIn);
                innerTrail[k] = segIn;
            }

            AddChild(root);
            return new BoomerangFx
            {
                Root = root,
                TiltNode = tiltNode,
                SpinNode = spinNode,
                OuterTrail = outerTrail,
                InnerTrail = innerTrail,
            };
        }

        private void UpdateBoomerangVisual(BoomerangFx b)
        {
            float y = Height(b.X, b.Z) + 1.12f;
            b.Root.Position = new Vector3(b.X, y, b.Z);

            // Orient root -Z along current travel direction so local +Z always extends behind the parcel.
            float vx = b.DirX, vz = b.DirZ;
            if (b.Returning)
            {
                float dx = b.ReturnX - b.X, dz = b.ReturnZ - b.Z;
                float dist = Mathf.Sqrt(dx * dx + dz * dz);
                if (dist > 0.05f)
                {
                    vx = dx / dist;
                    vz = dz / dist;
                }
                else
                {
                    vx = -b.DirX;
                    vz = -b.DirZ;
                }
            }
            if (vx * vx + vz * vz > 1e-4f)
                b.Root.Basis = Basis.LookingAt(new Vector3(vx, 0f, vz), Vector3.Up);

            // Bank the spinning parcel so its kraft-paper face, dark string band, and red stamp read clearly at 6-18 m.
            b.TiltNode.RotationDegrees = b.Returning
                ? new Vector3(-22f, 0f, -14f)
                : new Vector3(22f, 0f, 16f);
            b.SpinNode.Rotation = new Vector3(0f, b.Spin, 0f);

            // Update the pooled sleek tapered kraft/amber trail strictly behind the parcel along local +Z.
            float legDist = b.Returning ? b.ReturnTravelled : b.Travelled;
            float trailLen = Mathf.Min(2.45f, legDist);
            bool showTrail = trailLen >= 0.08f;
            const float zStart = 0.34f;
            float segLen = trailLen / BoomerangTrailSegments;
            float rollRad = Mathf.DegToRad(b.Returning ? -10f : 10f);

            for (int k = 0; k < BoomerangTrailSegments; k++)
            {
                var segOut = b.OuterTrail[k];
                var segIn = b.InnerTrail[k];
                segOut.Visible = showTrail;
                segIn.Visible = showTrail;
                if (!showTrail) continue;
                float f = (k + 0.5f) / BoomerangTrailSegments;
                float taper = 1f - f * f;
                float zMid = zStart + (k + 0.5f) * segLen;
                float yOff = b.Returning ? 0.01f * f : -0.04f - 0.025f * f;

                segOut.Position = new Vector3(0f, yOff, zMid);
                segOut.Rotation = new Vector3(0f, 0f, rollRad);
                segOut.Scale = new Vector3(0.06f + 0.36f * taper, 0.012f + 0.020f * taper, segLen * 1.05f);

                segIn.Position = new Vector3(0f, yOff + 0.010f, zMid);
                segIn.Rotation = new Vector3(0f, 0f, rollRad);
                segIn.Scale = new Vector3(0.03f + 0.16f * taper, 0.010f + 0.016f * taper, segLen * 1.05f);
            }
        }

        private void RecycleBoomerangById(uint id)
        {
            for (int i = _boomerangs.Count - 1; i >= 0; i--)
            {
                if (_boomerangs[i].BoomerangId != id) continue;
                var fx = _boomerangs[i];
                fx.Root.Visible = false;
                _boomerangs.RemoveAt(i);
                _boomerangPool.Push(fx);
            }
        }

        private void StepBoomerangs(float dt, ClientWorld world)
        {
            if (_boomerangs.Count == 0) return;
            if (world.Global.Phase == RunPhase.Lobby)
            {
                for (int i = _boomerangs.Count - 1; i >= 0; i--)
                {
                    var fx = _boomerangs[i];
                    fx.Root.Visible = false;
                    _boomerangs.RemoveAt(i);
                    _boomerangPool.Push(fx);
                }
                return;
            }
            if (world.Paused) return;
            for (int i = 0; i < _boomerangs.Count; i++)
            {
                var b = _boomerangs[i];
                b.Spin += dt * 22f;
                if (!b.Returning)
                {
                    float step = Mathf.Min(b.Speed * dt, Mathf.Max(0f, b.Range - b.Travelled));
                    b.X += b.DirX * step;
                    b.Z += b.DirZ * step;
                    b.Travelled += step;
                }
                else
                {
                    if (_players.TryGetPosition(b.Owner, out var ownerPos))
                    {
                        b.ReturnX = ownerPos.X;
                        b.ReturnZ = ownerPos.Z;
                    }
                    float dx = b.ReturnX - b.X, dz = b.ReturnZ - b.Z;
                    float dist = Mathf.Sqrt(dx * dx + dz * dz);
                    if (dist > 0.05f)
                    {
                        float step = Mathf.Min(b.Speed * dt, dist);
                        b.X += dx / dist * step;
                        b.Z += dz / dist * step;
                        b.ReturnTravelled += step;
                    }
                }
                UpdateBoomerangVisual(b);
            }
        }

        // --- chance -----------------------------------------------------------------------------

        private float Range(float from, float to) => from + (float)_random.NextDouble() * (to - from);

        /// <summary>A random horizontal direction, <paramref name="length"/> long.</summary>
        private Vector3 Ring(float length)
        {
            float a = Range(0f, Mathf.Tau);
            return new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * length;
        }
    }
}
