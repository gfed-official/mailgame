using System;
using System.Collections.Generic;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Client.Audio
{
    /// <summary>One sound to play: at a point of the map, or (<see cref="Placed"/> false) in the player's own ears.</summary>
    public readonly record struct SoundCue(string Name)
    {
        /// <summary>Which take, from 1; 0 picks one at random.</summary>
        public int Variant { get; init; }
        public float Pitch { get; init; } = 1f;
        public float VolumeDb { get; init; }
        public bool Placed { get; init; }
        public float X { get; init; }
        public float Z { get; init; }
        /// <summary>Seconds to wait first.</summary>
        public double Delay { get; init; }
        /// <summary>Seconds into the file to start at.</summary>
        public double From { get; init; }
    }

    /// <summary>
    /// Doc 13 §3: what is heard when. Turns the server's events and the player's own state into
    /// <see cref="SoundCue"/>s and knows no audio engine. What the player does is heard at full volume in their own
    /// ears; what anyone else does, from where they do it. Machines deliver in silence.
    /// </summary>
    public sealed class SoundDirector
    {
        /// <summary>Deliveries closer together than this climb the bell's four notes.</summary>
        public const double StreakSeconds = 4.0;
        private const float OthersDb = -6f;
        private const float StrideWalk = 1.9f;
        private const float LowHealth = 0.3f;
        /// <summary>Less than this at once is the body mending by itself, not a bandage.</summary>
        private const float HealStep = 5f;
        private const float BeltHeardWithin = 14f;

        private readonly Action<SoundCue> _play;
        private readonly Random _random = new Random();
        private readonly Dictionary<string, double> _last = new Dictionary<string, double>();
        private ClientWorld? _world;
        private double _now;
        private double _alarmUntil;
        private int _alarmRank;

        private int _streak;
        private double _streakAt = double.MinValue;
        private float _hp;
        private double _heartAt;
        private int _letters, _parcels;
        private int _clockBeat = -1;
        private float _x, _z, _walked;
        private double _airborne;
        private bool _lossHeard;
        private double _beltLookAt;

        /// <summary>The loop of what the player rides, null on foot; and how fast it goes, 0 to 1.</summary>
        public string? RideLoop { get; private set; }
        public float RideEffort { get; private set; }
        /// <summary>The nearest belt within earshot.</summary>
        public (float X, float Z)? Belt { get; private set; }

        public SoundDirector(Action<SoundCue> play) => _play = play;

        /// <summary>A key or click of the player's own: menus, the bag, the map.</summary>
        public void Interface(string name) => Play(new SoundCue(name));

        /// <summary>
        /// The war drums start now and strike in <paramref name="beatIn"/> seconds: the town's bell is rung along with them,
        /// beat for beat. Its file opens as far before the first strike as theirs does, so both start at once.
        /// </summary>
        public void RaidBegins(double beatIn) => Play(new SoundCue("raid_bell") { From = MusicDirector.Lookahead - beatIn });

        public void Forget()
        {
            _world = null;
            RideLoop = null;
            Belt = null;
        }

        /// <summary>Once a frame.</summary>
        public void Frame(ClientWorld? world, double seconds)
        {
            _now += seconds;
            if (world == null || !world.HasLocal) { Forget(); return; }
            if (!ReferenceEquals(world, _world)) Begin(world);
            Health(world);
            Carried(world);
            Clock(world);
            Feet(world, seconds);
            Loops(world);
        }

        private void Begin(ClientWorld world)
        {
            _world = world;
            _hp = world.LocalHp;
            (_letters, _parcels) = Count(world);
            (_x, _z) = (world.Local.X, world.Local.Z);
            _walked = 0;
            _airborne = 0;
            _clockBeat = -1;
            _lossHeard = false;
            _beltLookAt = 0;
        }

        private void Health(ClientWorld world)
        {
            float hp = world.LocalHp, max = Math.Max(1f, world.LocalMaxHp);
            if (hp < _hp - 0.01f && hp > 0f) Play(new SoundCue("hurt"));
            else if (_hp > 0f && hp >= _hp + HealStep) Play(new SoundCue("heal"));
            _hp = hp;
            if (hp <= 0f || hp > max * LowHealth || world.Paused || world.Global.Phase == RunPhase.Results) return;
            if (_now < _heartAt) return;
            _heartAt = _now + 0.7 + 0.6 * (hp / (max * LowHealth)); // faster, the worse it is
            Play(new SoundCue("heart"));
        }

        private void Carried(ClientWorld world)
        {
            var (letters, parcels) = Count(world);
            if (parcels > _parcels) Play(new SoundCue("parcel"));
            else if (letters > _letters) Play(new SoundCue("letter"));
            (_letters, _parcels) = (letters, parcels);
        }

        private static (int Letters, int Parcels) Count(ClientWorld world)
        {
            int letters = 0, parcels = 0;
            Add(world.Prediction.View(world.HotbarId));
            Add(world.Prediction.View(world.InventoryId));
            Add(world.ActiveBackpack);
            return (letters, parcels);

            void Add(GridContainer? grid)
            {
                if (grid == null) return;
                foreach (var entry in grid.Entries)
                {
                    if (entry.Stack.Kind != StackKind.Mail) continue;
                    if (entry.W * entry.H > 1) parcels += entry.Stack.Count;
                    else letters += entry.Stack.Count;
                }
            }
        }

        private void Clock(ClientWorld world)
        {
            bool ffa = RunModes.IsFfa(world.Global.Mode);
            double left = world.PhaseSecondsLeft;
            int beat = -1;
            if (world.Global.Phase == RunPhase.Delivery && world.PhaseHasClock && !world.Paused && !world.ClockStopped && left > 0)
                beat = left <= (ffa ? 4 : 10) ? (int)Math.Ceiling(left / 2) : -1;
            if (beat >= 0 && beat != _clockBeat) Play(new SoundCue("clock"));
            _clockBeat = beat;
        }

        private void Feet(ClientWorld world, double seconds)
        {
            var me = world.Local;
            float moved = MathF.Sqrt((me.X - _x) * (me.X - _x) + (me.Z - _z) * (me.Z - _z));
            (_x, _z) = (me.X, me.Z);
            if (me.Dead || me.Riding || moved > 2f) { _walked = 0; _airborne = 0; return; }
            if (!me.Grounded) { _airborne += seconds; return; }
            if (_airborne > 0.25) { Play(new SoundCue("step") { VolumeDb = 4f, Pitch = 0.85f }); _walked = 0; }
            _airborne = 0;
            _walked += moved;
            if (_walked < StrideWalk) return;
            _walked %= StrideWalk;
            Play(new SoundCue("step"));
        }

        private void Loops(ClientWorld world)
        {
            RideLoop = null;
            if (world.LocalRide is { } ride)
            {
                float top = ride.Def.OnWater ? ride.Def.WaterSpeed : ride.Def.RoadSpeed;
                RideEffort = Math.Clamp(MathF.Abs(world.Local.RideSpeed) / Math.Max(0.1f, top), 0f, 1f);
                bool engine = ride.Def.FuelSecondsPerCan > 0f;
                if (engine) RideLoop = "engine_loop";
                else if (RideEffort > 0.05f) RideLoop = ride.Def.OnWater ? "row_loop" : "bike_loop";
            }
            if (_now < _beltLookAt) return;
            _beltLookAt = _now + 0.25;
            Belt = null;
            float best = BeltHeardWithin * BeltHeardWithin;
            int reach = (int)(BeltHeardWithin / SimConstants.TileSize) + 1;
            int tx = (int)(world.Local.X / SimConstants.TileSize), tz = (int)(world.Local.Z / SimConstants.TileSize);
            for (int z = tz - reach; z <= tz + reach; z++)
                for (int x = tx - reach; x <= tx + reach; x++)
                {
                    if (world.Constructs.At(x, z) is not { } c || !c.Def.Carries) continue;
                    float dx = c.CentreX - world.Local.X, dz = c.CentreZ - world.Local.Z, sq = dx * dx + dz * dz;
                    if (sq < best) (best, Belt) = (sq, (c.CentreX, c.CentreZ));
                }
        }

        /// <summary>An answer to something the player asked for.</summary>
        public void Answered(SimRequest request, OpResult result)
        {
            if (result is OpResult.Ok or OpResult.TooFast or OpResult.RateLimited) return;
            switch (request.Kind)
            {
                case RequestKind.Deliver:
                case RequestKind.Move:
                case RequestKind.QuickMove:
                case RequestKind.Buy:
                case RequestKind.Sell:
                case RequestKind.Use:
                case RequestKind.PlaceConstruct:
                case RequestKind.PlaceLine:
                case RequestKind.RemoveConstruct:
                case RequestKind.Mount:
                case RequestKind.Refuel:
                case RequestKind.PushBelt:
                    Play(new SoundCue("refused"));
                    break;
            }
        }

        /// <summary>The server's events, after the world has taken them in.</summary>
        public void Heard(ClientWorld world, SimEvent ev)
        {
            var me = world.LocalId;
            switch (ev)
            {
                case MailSpawnedEvent: Play(new SoundCue("mail_in")); break;
                case DeliveredEvent e when e.Machine == DeliveryMachine.Hand: Delivered(world, e); break;
                case MisdeliveredEvent e: By(world, e.Player, "misdeliver"); break;
                case PerkPickedEvent e: By(world, e.Player, "perk"); break;
                case PerkDroppedEvent e: At("glow", e.X, e.Z); break;

                case PhaseChangedEvent e:
                    if (e.Phase == RunPhase.Prep) _lossHeard = false;
                    else if (e.Phase != RunPhase.Results) break;
                    else if (RunModes.IsFfa(world.Global.Mode)) Play(new SoundCue("quota_met"));
                    else if (e.Outcome != RunOutcome.Victory) Lost();
                    break;
                case ShiftSummaryEvent e when e.Summary.QuotaMet: Play(new SoundCue("quota_met")); break;
                case ShiftSummaryEvent when !world.QuotaWaived: Lost(); break;

                case RaidChangedEvent e when e.Raid == RaidState.Warning: Play(new SoundCue("warn")); break;
                case MegaSightedEvent or CursedRaidEvent: Play(new SoundCue("warn")); break;
                case PostOfficeDamagedEvent: Play(new SoundCue("po_damaged")); break;
                case BossEvent e:
                    if (e.Stage == BossStage.Arrived) Play(new SoundCue("windup") { Pitch = 0.8f });
                    else if (e.Stage == BossStage.CalledHelp) Play(new SoundCue("raid_horn"));
                    else if (e.Stage == BossStage.Raging) Play(new SoundCue("slam"));
                    else if (e.Stage == BossStage.Felled) Play(new SoundCue("quota_met"));
                    break;

                case EnemyWindupEvent e: WindUp(world, e); break;
                case EnemyShotEvent e:
                    if (e.Kind == EnemyShotKind.Arrow) At("arrow", e.FromX, e.FromZ);
                    else At("blast", e.ToX, e.ToZ);
                    break;
                case BlastEvent e: At("blast", e.X, e.Z); break;
                case TurretFiredEvent e: AtTile("turret", e.X, e.Y); break;
                case EnemyDiedEvent e:
                {
                    float size = e.Kind < world.Content.Enemies.Count ? world.Content.Enemies[e.Kind].Hp : 60f;
                    At("fall", e.X, e.Z, e.Mega ? 0.65f : size >= 300f ? 0.75f : size <= 25f ? 1.25f : 1f);
                    break;
                }

                case AttackEvent e:
                    if (e.Weapon == Weapon.Cannon) By(world, e.Player, "cannon", e.X, e.Z);
                    else By(world, e.Player, e.Hits > 0 ? "hammer" : "swing", e.X, e.Z);
                    break;
                case WeaponFiredEvent e: Fired(world, e); break;
                case SlingshotFiredEvent e:
                    By(world, e.Player, "shot", e.FromX, e.FromZ);
                    if (e.Hit == SlingHit.Air) At("hit", e.ToX, e.ToZ);
                    break;
                case BoomerangEvent e:
                    if (e.Stage == BoomerangStage.Thrown) By(world, e.Owner, "throw", e.X, e.Z);
                    else if (e.Stage == BoomerangStage.Hit) At("hit", e.X, e.Z);
                    break;

                case PlayerDiedEvent e: By(world, e.Player, "down"); break;
                case PlayerRespawnedEvent e when e.Player == me: Play(new SoundCue("up")); break;
                case LootTakenEvent e when e.Player == me: Play(new SoundCue(e.Coins > 0 ? "coin" : "pocket")); break;

                case NodeHarvestedEvent e when world.Nodes.Def(e.Node) is { } node:
                    By(world, e.Player, node.Verb switch { "mine" => "mine", "dig" => "dig", "pick" => "pick", _ => "chop" });
                    break;
                case ConstructPlacedEvent e when !e.Player.IsNone: ByAtTile(world, e.Player, "build", e.X, e.Y); break;
                case ConstructRemovedEvent e when e.Destroyed: AtTile("break", e.X, e.Y); break;
                case ConstructRemovedEvent e when !e.Player.IsNone: ByAtTile(world, e.Player, "remove", e.X, e.Y); break;
                case ConstructDamagedEvent e:
                {
                    var c = world.Constructs.At(e.X, e.Y) ?? world.Constructs.RuinAt(e.X, e.Y);
                    AtTile(c == null || world.HitWithin(c, 0.05) ? "crack" : "repair", e.X, e.Y);
                    break;
                }
                case RepairedEvent e: By(world, e.Player, "build"); break;
                case ShopBoughtEvent e: By(world, e.Player, "till"); break;
                case ShopSoldEvent e: By(world, e.Player, "till"); break;
                case VehicleMountedEvent e: By(world, e.Player, "mount"); break;
                case PingEvent: Play(new SoundCue("ping")); break;
            }
        }

        private void Lost()
        {
            if (_lossHeard) return;
            _lossHeard = true;
            Play(new SoundCue("run_over"));
        }

        private void Delivered(ClientWorld world, DeliveredEvent e)
        {
            if (e.Player == world.LocalId)
            {
                // One press can post a whole stack: that is one step of the streak, and one bell.
                if (!Ready("deliver")) return;
                _streak = _now - _streakAt <= StreakSeconds ? Math.Min(_streak + 1, SoundTable.All["deliver"].Variants) : 1;
                _streakAt = _now;
                Play(new SoundCue("deliver") { Variant = _streak });
            }
            else if (e.DestId < world.Map.Destinations.Count)
            {
                var d = world.Map.Destinations[e.DestId];
                Play(new SoundCue("deliver") { Variant = 1, Placed = true, X = d.MailboxX, Z = d.MailboxZ, VolumeDb = OthersDb });
            }
        }

        private void Fired(ClientWorld world, WeaponFiredEvent e)
        {
            var weapon = e.Item < world.Content.Items.Count ? world.Content.Items[e.Item].Weapon : null;
            By(world, e.Player, weapon?.Kind switch { WeaponKind.Melee => "swing", WeaponKind.Spread => "cannon", _ => "shot" }, e.FromX, e.FromZ,
                weapon?.Kind == WeaponKind.Spread ? 1.2f : 1f);
            if (e.Hits > 0) By(world, e.Player, "hit", e.FromX, e.FromZ);
        }

        private void WindUp(ClientWorld world, EnemyWindupEvent e)
        {
            double until = Math.Max(0, (e.StrikeTick - world.ServerTick) / SimConstants.TickRate);
            if (e.Kind == EnemyWindupKind.Heavy)
            {
                At("windup", e.X, e.Z);
                At("slam", e.X, e.Z, delay: until);
            }
            else if (e.Kind == EnemyWindupKind.Melee) At("swing", e.X, e.Z, 0.85f, until);
        }

        private void By(ClientWorld world, EntityId player, string name)
        {
            if (player == world.LocalId) Play(new SoundCue(name));
            else if (world.Players.TryGetValue(player, out var other) && other.Interpolate(world.ServerTick, out float x, out _, out float z, out _))
                Play(new SoundCue(name) { Placed = true, X = x, Z = z, VolumeDb = OthersDb });
        }

        private void By(ClientWorld world, EntityId player, string name, float x, float z, float pitch = 1f)
        {
            if (player == world.LocalId) Play(new SoundCue(name) { Pitch = pitch });
            else Play(new SoundCue(name) { Placed = true, X = x, Z = z, VolumeDb = OthersDb, Pitch = pitch });
        }

        private void ByAtTile(ClientWorld world, EntityId player, string name, int tx, int tz) =>
            By(world, player, name, (tx + 0.5f) * SimConstants.TileSize, (tz + 0.5f) * SimConstants.TileSize);

        private void At(string name, float x, float z, float pitch = 1f, double delay = 0) =>
            Play(new SoundCue(name) { Placed = true, X = x, Z = z, Pitch = pitch, Delay = delay });

        private void AtTile(string name, int tx, int tz) =>
            At(name, (tx + 0.5f) * SimConstants.TileSize, (tz + 0.5f) * SimConstants.TileSize);

        private bool Ready(string name) => !_last.TryGetValue(name, out double at) || _now - at >= SoundTable.All[name].Gap;

        /// <summary>The rules every sound passes: not twice within its gap, one alarm at a time, no two takes quite alike.</summary>
        private void Play(SoundCue cue)
        {
            var def = SoundTable.All[cue.Name];
            // Near and far are told apart, so a teammate's hammer never swallows the player's own.
            string key = cue.Placed ? cue.Name + "@" : cue.Name;
            double when = _now + cue.Delay;
            if (_last.TryGetValue(key, out double at) && Math.Abs(when - at) < def.Gap) return;
            if (def.Rank > 0 && cue.Delay <= 0)
            {
                if (_now < _alarmUntil && def.Rank < _alarmRank) return;
                (_alarmUntil, _alarmRank) = (_now + 1.0, def.Rank);
            }
            _last[key] = when;
            _play(cue with
            {
                Variant = cue.Variant > 0 ? cue.Variant : _random.Next(def.Variants) + 1,
                Pitch = cue.Pitch * (1f + def.Vary * (2f * _random.NextSingle() - 1f)),
            });
        }
    }
}
