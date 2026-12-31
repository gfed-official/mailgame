using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim
{
    public sealed class SimSettings
    {
        public uint Seed = 1;
        /// <summary>A map of content/maps, or <see cref="WorldGenerator.SmallIsland"/> for the seed's own town.</summary>
        public string MapId = "test_street";
        /// <summary>
        /// Nobody to wait for (tests, soak, bots): the run starts as soon as a player is present,
        /// Prep is skipped, Results returns to the Lobby by itself and players may join at any time.
        /// </summary>
        public bool QuickStart;
        /// <summary>Night raids (doc 05 §3). Off for tests and tools that want the shifts to themselves.</summary>
        public bool Raids = true;
        /// <summary>
        /// The starting kits (doc 03 §4.4): personal items into the pockets as the run starts, the
        /// host's team items into the chest by the Post Office and its vehicles by the counter. The
        /// game turns them on; tests and tools that count what is in the pockets leave them off.
        /// </summary>
        public bool StartingKits;
        /// <summary>
        /// The Generating phase (doc 01 §1) between the host's start and Prep, waiting for every
        /// client to have the world drawn. The game turns it on; tests and tools that start a run
        /// straight into Prep leave it off.
        /// </summary>
        public bool Generating;
        /// <summary>
        /// Doc 10 §6: run events are rolled for each shift from shift 2. The game turns them on; tests that count a
        /// shift's gold to the coin leave them off.
        /// </summary>
        public bool RunEvents;
        /// <summary>A playtest's or a test's event (its id): rolled for every shift it may come in, whatever the chance.</summary>
        public string? ForcedEvent;
        /// <summary>Playtest (--playtest-perks=id,id): these perks drop first when enemies drop perks, bypassing shift/rank pools as long as somebody could take them.</summary>
        public IReadOnlyList<string>? ForcedPerks;
        /// <summary>The server's clock, read only for the Daily Seed's UTC date (doc 01 §5.3); tests set their own.</summary>
        public Func<DateTime> UtcNow = () => DateTime.UtcNow;
        /// <summary>A load test's or benchmark's belt factory (<c>--playtest-factory</c>), put up as each run starts; null = none.</summary>
        public FactoryPreset? Factory;
        /// <summary>A load test's or benchmark's raid: at least this many raiders up through every Delivery (<c>--playtest-raiders</c>); 0 = the raid as it comes.</summary>
        public int RaidersAlive;
        /// <summary>A dedicated server's --max-players: at most this many players (0 = the content's maxPlayers).</summary>
        public int MaxPlayers;
        /// <summary>ML-50 part 1: host Lobby toggle for Perk choice mode (OFF by default); copied into <see cref="RunState.PerkChoice"/> at run start.</summary>
        public bool PerkChoice;
    }

    /// <summary>The small global block replicated at 5 Hz (doc 06 §4: wallet, complaint, quota progress).</summary>
    public struct GlobalState
    {
        public byte Shift;
        public RunPhase Phase;
        public uint PhaseEndTick;
        public int Quota;
        public int ShiftEarnings;
        public int Wallet;
        public byte Complaint;
        public ushort Backlog;
        public ushort Deliveries;
        public ushort Misdeliveries;
        public RunOutcome Outcome;
        public EntityId Host;
        public RaidState Raid;
        /// <summary>The raid's ways in (<see cref="SimWorld.RaidEdgeA"/>, <see cref="SimWorld.RaidEdgeB"/>), −1 for none.</summary>
        public sbyte RaidEdgeA, RaidEdgeB;
        /// <summary>Playtest nit 10: the Delivery clock stands (<see cref="SimWorld.ClockStopped"/>).</summary>
        public bool ClockStopped;
        /// <summary>Playtest nit 13: a missed quota does not end the run (<see cref="SimWorld.QuotaWaived"/>).</summary>
        public bool QuotaWaived;
        /// <summary>Doc 05 §5: the Post Office's health, whole numbers (its most is balance.postOfficeHp).</summary>
        public ushort PostOfficeHp;
        /// <summary>Doc 01 §6: the run's Postage Stamps, a bit per <see cref="Content.StampDef.Index"/>.</summary>
        public byte Stamps;
        /// <summary>Doc 10 §6: the run events live now, a bit per <see cref="Content.RunEventDef.Index"/>.</summary>
        public ushort Events;
        /// <summary>Street Festival's street while it is live (a street id), else 0.</summary>
        public byte EventStreet;
        /// <summary>The run's kind (doc 09 §6 practice, doc 01 §5.3 Daily Seed).</summary>
        public RunMode Mode;
        /// <summary>The Daily Seed's UTC day (<see cref="RunModes.Day"/>), 0 for another run.</summary>
        public ushort DailyDay;
        /// <summary>Free-for-All: match clock expired in a tie and sudden death is live.</summary>
        public bool SuddenDeath;
        /// <summary>ML-50 part 1: Perk choice mode is enabled for the Lobby / run.</summary>
        public bool PerkChoice;
        /// <summary>This shift's exit (doc 01 §2.6), its boss as the snapshot names enemies (0: not on the field), and the votes so far.</summary>
        public ExitState Exit;
        public ushort Boss;
        public byte VotesLeave, VotesStay;
    }

    /// <summary>
    /// The authoritative simulation (doc 07 §3). Plain C#, no engine types: the server hosts it,
    /// tests drive it directly. One <see cref="Step"/> = one 30 Hz tick.
    /// </summary>
    public sealed partial class SimWorld
    {
        private sealed class ContainerInfo
        {
            public GridContainer Container = null!;
            /// <summary>Owning player for body containers; None for world containers.</summary>
            public EntityId Owner;
            public float X, Y, Z;
            /// <summary>Metres more than the interact range it is reached from: a Depot's half width, its middle being far from its sides.</summary>
            public float Reach;
            /// <summary>The vehicle whose cargo it is: only its rider opens it.</summary>
            public Vehicles.Vehicle? Vehicle;
            public readonly List<EntityId> Viewers = new List<EntityId>();
        }

        private struct PendingRequest
        {
            public EntityId Player;
            public SimRequest Request;
        }

        public ContentDb Content { get; }
        public WorldMap Map { get; private set; }
        public SimSettings Settings { get; }
        public uint Tick { get; private set; }
        public Economy Economy { get; }
        public RunState Run { get; } = new RunState();
        /// <summary>Solo pause (doc 01 §1): the tick is frozen until the host resumes or somebody joins.</summary>
        public bool Paused { get; private set; }
        public MailSpawner Spawner { get; private set; }
        public GridContainer Intake { get; }
        /// <summary>The containers of the map's chests, in the order of <see cref="WorldMap.Chests"/>.</summary>
        public IReadOnlyList<GridContainer> MapChests => _mapChests;
        /// <summary>The map's resource nodes and what each has left.</summary>
        public NodeField Nodes { get; private set; }
        /// <summary>What the carriers have built this run.</summary>
        public ConstructField Constructs { get; private set; }
        public IReadOnlyList<Player> Players => _players;
        /// <summary>Events produced since the host last drained them.</summary>
        public List<SimEvent> Events { get; } = new List<SimEvent>();

        private readonly List<Player> _players = new List<Player>();
        private readonly List<GridContainer> _mapChests = new List<GridContainer>();
        private readonly Dictionary<uint, ContainerInfo> _containers = new Dictionary<uint, ContainerInfo>();
        private readonly List<PendingRequest> _requests = new List<PendingRequest>();
        private readonly EntityIdAllocator _entityIds = new EntityIdAllocator();
        private readonly EntryIdAllocator _entryIds = new EntryIdAllocator();
        // The balance's numbers as the sim uses them; read again after a hot reload (ContentReloaded).
        private MoveConstants _move;
        private int _maxPlayers;
        private float _serverInteractRange;
        private float _serverShopRange;
        private int _rewindTicks;
        private float _minInsertHold;
        private int _weightLight, _weightMedium, _weightHeavy;
        private float _weightPerPoint, _weightFloor;
        private MailKindDef? _cannonAmmoKind;
        private uint _nextContainerId = 1;

        public SimWorld(ContentDb content, SimSettings? settings = null)
        {
            Content = content;
            Settings = settings ?? new SimSettings();
            Run.PerkChoice = Settings.PerkChoice;
            Map = WorldGenerator.Resolve(content, Settings.MapId, Settings.Seed);
            var b = content.Balance;
            ReadTunables();
            ResetCombatRng();

            Economy = new Economy(b, content.MailKinds.Count);
            Intake = CreateContainer("po_intake", EntityId.None, Map.PostOffice.IntakeX, Map.PostOffice.IntakeZ).Container;
            Spawner = new MailSpawner(content, Map, Intake, _entryIds, Settings.Seed);
            foreach (var chest in Map.Chests)
                _mapChests.Add(CreateContainer(chest.Container.Id, EntityId.None, chest.X, chest.Z).Container);
            Nodes = new NodeField(content, Map);
            Constructs = new ConstructField(Map);
            _navScratch.EnsureCapacity(Map.Cols, Map.Rows, preallocCaches: true);
        }

        private void ReadTunables()
        {
            var b = Content.Balance;
            _move = MoveConstants.From(Content);
            _combat = new CombatTuning(b);
            PostOfficeHp = b.GetFloat("postOfficeHp");
            // A dedicated server's --max-players may take fewer than the content's 8, never more.
            _maxPlayers = Settings.MaxPlayers > 0 ? Math.Min(Settings.MaxPlayers, b.GetInt("maxPlayers")) : b.GetInt("maxPlayers");
            _serverInteractRange = b.GetFloat("serverInteractRange");
            _serverShopRange = b.GetFloat("serverShopRange");
            _serverBuildRange = b.GetFloat("serverBuildRange");
            _rewindTicks = (int)SimConstants.SecondsToTicks(b.GetDouble("interactRewindSeconds"));
            _weightLight = b.GetInt("weightPointsLight");
            _weightMedium = b.GetInt("weightPointsMedium");
            _weightHeavy = b.GetInt("weightPointsHeavy");
            _weightPerPoint = b.GetFloat("weightSpeedPerPoint");
            _weightFloor = b.GetFloat("weightSpeedFloor");

            // The hold is timed on the client; the server only refuses deliveries that come
            // implausibly fast (MinDeliverIntervalTicks).
            _minInsertHold = 0.4f;
            foreach (var t in Content.DestinationTypes) _minInsertHold = Math.Min(_minInsertHold, t.ManualInsertHold);
            _cannonAmmoKind = null;
            foreach (var k in Content.MailKinds)
                if (k.CannonAmmo) { _cannonAmmoKind = k; break; }
        }

        /// <summary>
        /// After <see cref="ContentDb.ReloadFrom"/> (hot reload, doc 07 §6): the balance's numbers
        /// are read again and the perks taken are applied again over them. A carrier's health
        /// keeps its share of the new maximum; what is under way (a Delivery's quota, a raid
        /// already scheduled) stays as it was sampled.
        /// </summary>
        public void ContentReloaded()
        {
            float oldMaxHp = _combat.PlayerHp;
            ReadTunables();
            Economy.Retune(Content.Balance);
            RebuildTeamSheet();
            foreach (var p in _players)
            {
                p.Stats.Clear();
                foreach (var perk in p.Perks) p.Stats.Apply(perk);
                if (p.MaxHp == oldMaxHp && oldMaxHp > 0f)
                {
                    float share = p.Hp / p.MaxHp;
                    p.MaxHp = _combat.PlayerHp;
                    if (!p.Dead) p.Hp = Math.Max(1f, MathF.Round(p.MaxHp * share, 2));
                }
                RecomputeWeight(p);
            }
        }

        public MoveConstants MoveConstants => _move;
        public bool IsFull => _players.Count >= _maxPlayers;

        public Player? GetPlayer(EntityId id)
        {
            foreach (var p in _players) if (p.Id == id) return p;
            return null;
        }

        public GridContainer? GetContainer(uint id) => _containers.TryGetValue(id, out var info) ? info.Container : null;

        // --- players --------------------------------------------------------------------------

        /// <summary>
        /// Adds a player on the spawn pad. Returns null if the server is full. The player takes the
        /// lowest free seat and the id that goes with it (seat 0 is Player#1), so whoever comes
        /// after a guest has left is Player#2 again (playtest nit 11).
        /// </summary>
        public Player? AddPlayer(string name, ulong account = 0)
        {
            if (IsFull) return null;
            byte slot = 0;
            while (SlotTaken(slot)) slot++;
            var id = new EntityId(EntityClass.Player, slot + 1u);

            SeatPosition(slot, out float px, out float pz);
            var hotbar = CreateContainer("hotbar", id, 0, 0);
            var inventory = CreateContainer("player_inventory", id, 0, 0);
            var backpack = CreateContainer(BackpackDefId, id, 0, 0);
            hotbar.Viewers.Add(id);
            inventory.Viewers.Add(id);
            backpack.Viewers.Add(id);

            var player = new Player(id, name, slot, hotbar.Container, inventory.Container, backpack.Container);
            if (RunModes.IsFfa(Run.Mode) && Run.Phase == RunPhase.Delivery) PickFfaSpawn(player, out px, out pz);
            player.Move = new PlayerMoveState
            {
                X = px, Z = pz, Y = Map.HeightAt(px, pz), Grounded = true, Yaw = PlayerInput.QuantizeYaw(Map.PostOffice.SpawnYaw),
            };
            player.Hp = player.MaxHp = _combat.PlayerHp;
            player.JoinOrder = _nextJoinOrder++;
            player.Account = account;
            player.Kit = Content.DefaultKit;
            _players.Add(player);
            UpdateHost();
            Events.Add(new PlayerJoinedEvent { Player = id, Name = name, Slot = slot });
            // Doc 06 §6: who joins in Prep spawns with the starting kit's personal items.
            if (Run.Phase != RunPhase.Lobby) GivePersonalKit(player);
            if (RunModes.IsFfa(Run.Mode) && Run.Phase == RunPhase.Delivery) GiveFfaAmmo(player, _combat.FfaStartAmmo);
            if (_players.Count != 1) SetPaused(false);
            return player;
        }

        /// <summary>
        /// Removes a player at once: who leaves the Lobby, and whoever the server lets go without
        /// the grace of <see cref="Disconnect"/>. No bag is dropped: mail on the body goes back to
        /// the Intake instead of being lost (the rule doc 03 §3.3 has for despawning world mail).
        /// </summary>
        public void RemovePlayer(EntityId id)
        {
            var player = GetPlayer(id);
            if (player == null) return;
            CloseExternal(player, notify: false);
            LetGoOfTurret(player);
            bool hasEconomy = RunModes.HasMailEconomy(Run.Mode);
            foreach (var c in new[] { player.Hotbar, player.Inventory, player.Backpack })
            {
                if (hasEconomy) ReturnMailToIntake(c);
                _containers.Remove(c.Id);
            }
            if (hasEconomy) CommitContainer(Intake.Id);
            _players.Remove(player);
            UpdateHost();
            _requests.RemoveAll(r => r.Player == id);
            // The id is free for the next to join: nothing of the fight may still name the one who left.
            ForgetInCombat(id);
            ForgetPlayerInPerks(player);
            Events.Add(new PlayerLeftEvent { Player = id });
            if (_players.Count != 1) SetPaused(false);
        }

        /// <summary>Buffers one input for the next ticks. Old or duplicate sequence numbers are ignored.</summary>
        public void QueueInput(EntityId playerId, in PlayerInput input)
        {
            var p = GetPlayer(playerId);
            if (p == null) return;
            if (p.LastQueuedSeq != 0 && input.Seq <= p.LastQueuedSeq) return;
            p.LastQueuedSeq = input.Seq;
            p.Inputs.Enqueue(input);
            while (p.Inputs.Count > Player.MaxQueuedInputs) p.Inputs.Dequeue();
        }

        /// <summary>Queues a reliable request; it is validated and applied in arrival order on the next tick.</summary>
        public void Submit(EntityId playerId, in SimRequest request) =>
            _requests.Add(new PendingRequest { Player = playerId, Request = request });

        public GlobalState GetGlobalState() => new GlobalState
        {
            Shift = (byte)Run.Shift,
            Phase = Run.Phase,
            PhaseEndTick = Run.PhaseEndTick,
            Quota = Run.Quota,
            ShiftEarnings = Economy.ShiftEarnings,
            Wallet = Economy.Wallet,
            Complaint = (byte)Economy.Complaint,
            Backlog = (ushort)Math.Min(ushort.MaxValue, Spawner.BacklogCount),
            Deliveries = (ushort)Math.Min(ushort.MaxValue, Economy.ShiftDeliveries),
            Misdeliveries = (ushort)Math.Min(ushort.MaxValue, Economy.ShiftMisdeliveries),
            Outcome = Run.Outcome,
            Host = Run.Host,
            Raid = Raid,
            RaidEdgeA = (sbyte)RaidEdgeA,
            RaidEdgeB = (sbyte)RaidEdgeB,
            ClockStopped = ClockStopped,
            QuotaWaived = QuotaWaived,
            PostOfficeHp = (ushort)Math.Clamp((int)MathF.Ceiling(PostOfficeHp), 0, ushort.MaxValue),
            Stamps = Stamps,
            Events = LiveEvents,
            EventStreet = (byte)(FestivalStreet + 1),
            Mode = Run.Mode,
            DailyDay = Run.DailyDay,
            SuddenDeath = Run.SuddenDeath,
            PerkChoice = Run.PerkChoice,
            Exit = Run.Exit,
            Boss = _boss != null ? (ushort)_boss.Id.Counter : (ushort)0,
            VotesLeave = CountVotes(ExitVote.Leave),
            VotesStay = CountVotes(ExitVote.Stay),
        };

        // --- tick -----------------------------------------------------------------------------

        /// <summary>
        /// Advances one tick in the order of doc 06 §3: requests and inputs → player movement →
        /// the fight → mail spawn → economy → run state. Events accumulate in <see cref="Events"/>. While
        /// <see cref="Paused"/> nothing advances, the tick counter included.
        /// </summary>
        public void Step()
        {
            if (Paused)
            {
                ApplyPauseRequests();
                if (Paused) return;
            }
            Tick++;
            int mark = Events.Count;
            var watch = StepObserver;
            watch?.Phase(StepPhase.Start);
            ApplyRequests();
            watch?.Phase(StepPhase.Inputs);
            StepPlayers();
            watch?.Phase(StepPhase.Players);
            StepVehicles();
            watch?.Phase(StepPhase.Vehicles);
            StepDrivers();
            StepDocks();
            StepTruckRiders();
            watch?.Phase(StepPhase.Drivers);
            StepPumps();
            watch?.Phase(StepPhase.Automation);
            if (Settings.RaidersAlive > 0) StepRaidFloor();
            StepCombat();
            watch?.Phase(StepPhase.Combat);
            StepRunEvents();
            watch?.Phase(StepPhase.Run);
            StepPipes();
            StepBelts();
            StepInserters();
            StepSorterViewers();
            watch?.Phase(StepPhase.Automation);
            StepMail();
            StepMailWaiting();
            watch?.Phase(StepPhase.Mail);
            StepAway();
            StepRun();
            if (Map.Debug != null) StepDebugWorld();
            Showcase?.Observe(this, Events, Math.Min(mark, Events.Count));
            watch?.Phase(StepPhase.Run);
        }

        /// <summary>A benchmark's look into each <see cref="Step"/> (tools/Bench): told as each phase ends. Null in the game.</summary>
        public IStepObserver? StepObserver;

        private void StepPlayers()
        {
            var closure = RoadClosure;
            foreach (var p in _players)
            {
                p.RecordPosition();
                if (p.BoostUntilTick != 0 && Tick >= p.BoostUntilTick)
                {
                    p.BoostUntilTick = 0;
                    RecomputeWeight(p);
                }
                if (p.Away)
                {
                    // Nobody steers them: they come to rest where they stood.
                    PlayerMovement.Step(ref p.Move, new PlayerInput { Yaw = p.Move.Yaw }, Map, p.SpeedMult, _move, Constructs, AirJumps(p), BikeMult(p), RoadMult, closure.Rect, closure.Mult, BoatMult);
                    continue;
                }

                // Inputs are spent from a credit that refills at 1.15 per tick: this is the
                // "maxSpeed × 1.15 × dt" clamp of doc 06 §7 for a server that simulates movement
                // itself. A late burst catches up; a client running fast is held to +15 %.
                p.InputCredit = Math.Min(p.InputCredit + 1.15f, 4f);
                int budget = Math.Min(3, (int)p.InputCredit);
                while (budget > 0 && p.Inputs.Count > 0)
                {
                    var input = p.Inputs.Dequeue();
                    PlayerMovement.Step(ref p.Move, input, Map, p.SpeedMult, _move, Constructs, AirJumps(p), BikeMult(p), RoadMult, closure.Rect, closure.Mult, BoatMult);
                    p.HeldSlot = input.HeldSlot < p.Hotbar.Cols ? input.HeldSlot : (byte)0;
                    _attackRewind = RewindTicks(input);
                    HandleAttackInput(p, input);
                    _attackRewind = 0;
                    p.LastProcessedSeq = input.Seq;
                    p.InputCredit -= 1f;
                    budget--;
                }

                if (p.OpenContainer != 0 && !InRange(p, _containers[p.OpenContainer]))
                    CloseExternal(p, notify: true);
            }
        }

        private void StepMail()
        {
            if (Run.Phase != RunPhase.Delivery || !RunModes.HasMailEconomy(Run.Mode)) return;
            uint before = Spawner.MailSpawnedTotal;
            int backlogComplaint = 0;
            int spawned = Spawner.Step(Tick, ref backlogComplaint);
            if (backlogComplaint > 0) Economy.AddComplaint(backlogComplaint);
            CommitContainer(Intake.Id);
            if (spawned > 0)
            {
                Events.Add(new MailSpawnedEvent
                {
                    FirstMailId = before + 1,
                    Count = (ushort)spawned,
                    Backlog = (ushort)Math.Min(ushort.MaxValue, Spawner.BacklogCount),
                });
            }
            Economy.StepDelivery(TeamStat(Stat.ComplaintDecay, 1f));
        }

        // --- containers -----------------------------------------------------------------------

        private ContainerInfo CreateContainer(string defId, EntityId owner, float x, float z)
        {
            var info = new ContainerInfo
            {
                Container = new GridContainer(_nextContainerId++, Content.Container(defId)) { MailStackMult = MailStackMult },
                Owner = owner, X = x, Y = owner.IsNone && Map.Relief != null ? Map.HeightAt(x, z) : 0f, Z = z,
            };
            _containers[info.Container.Id] = info;
            return info;
        }

        /// <summary>Adds a world container (tests and, later, constructs).</summary>
        public GridContainer AddWorldContainer(string defId, float x, float z) =>
            CreateContainer(defId, EntityId.None, x, z).Container;

        /// <summary>Places a loose stack into a container outside the request path (tests, kits).</summary>
        public bool Give(GridContainer container, ItemStack stack)
        {
            bool ok = InventoryOps.AutoPlace(Content, container, stack, _entryIds);
            CommitContainer(container.Id);
            return ok;
        }

        /// <summary>Closes a mutation: bumps the version and sends the delta to every viewer.</summary>
        private void CommitContainer(uint containerId)
        {
            if (!_containers.TryGetValue(containerId, out var info)) return;
            var delta = info.Container.Commit();
            if (delta == null) return;
            foreach (var viewer in info.Viewers)
                Events.Add(new ContainerDeltaEvent { Audience = viewer, Delta = delta });
            if (!info.Owner.IsNone)
            {
                var owner = GetPlayer(info.Owner);
                if (owner != null) RecomputeWeight(owner);
            }
        }

        /// <summary>Container def id of the player's backpack (doc 03 §3.1, rows 3–4).</summary>
        public const string BackpackDefId = "backpack";

        /// <summary>Equips the carrier's backpack (rows 3–4). False if already equipped.</summary>
        public bool EquipBackpack(Player p)
        {
            if (p.HasBackpack) return false;
            p.HasBackpack = true;
            Events.Add(new BackpackChangedEvent { Player = p.Id, Equipped = true });
            return true;
        }

        /// <summary>
        /// Unequips the carrier's backpack. Moves entries in deterministic EntryId order into Inventory then Hotbar;
        /// any remaining overflow drops into a lootable bag at their feet when <paramref name="dropOverflow"/> is true
        /// (mail is never lost, doc 03 §3.3), or is cleared when ending a run.
        /// </summary>
        public bool UnequipBackpack(Player p, bool dropOverflow = true)
        {
            if (!p.HasBackpack) return false;
            if (p.Backpack.EntryCount > 0)
            {
                var ids = new List<uint>(p.Backpack.EntryCount);
                foreach (var e in p.Backpack.Entries) ids.Add(e.EntryId);
                ids.Sort();
                var targets = new[] { p.Inventory, p.Hotbar };
                foreach (uint entryId in ids)
                    InventoryOps.QuickMove(Content, p.Backpack, entryId, targets);
                if (p.Backpack.EntryCount > 0)
                {
                    if (dropOverflow) DropBackpackOverflowBag(p);
                    else ClearMail(p.Backpack, everything: true);
                }
            }
            p.HasBackpack = false;
            CommitContainer(p.Backpack.Id);
            CommitContainer(p.Inventory.Id);
            CommitContainer(p.Hotbar.Id);
            RecomputeWeight(p);
            Events.Add(new BackpackChangedEvent { Player = p.Id, Equipped = false });
            return true;
        }

        /// <summary>The carrier's speed: what they carry slows them, their perks and a fresh delivery speed them up.</summary>
        private void RecomputeWeight(Player p)
        {
            int points = InventoryOps.WeightPoints(Content, p.Hotbar, _weightLight, _weightMedium, _weightHeavy)
                       + InventoryOps.WeightPoints(Content, p.Inventory, _weightLight, _weightMedium, _weightHeavy)
                       + (p.HasBackpack ? InventoryOps.WeightPoints(Content, p.Backpack, _weightLight, _weightMedium, _weightHeavy) : 0);
            float weight = Math.Clamp(1f - StatFor(p, Stat.WeightPenalty, _weightPerPoint * points), _weightFloor, 1f);
            float speed = StatFor(p, Stat.PlayerSpeed, 1f);
            if (Tick < p.BoostUntilTick) speed *= 1f + StatFor(p, Stat.DeliveryBoost, 0f);
            p.SpeedMult = weight * Math.Clamp(speed, 0f, StatCurves.MaxCombinedPlayerSpeedMult);
        }

        private bool InRange(Player p, ContainerInfo info)
        {
            if (!info.Owner.IsNone) return info.Owner == p.Id;
            // Doc 03 §2 Bike: the rider reaches the cargo from the saddle, and only the rider.
            if (info.Vehicle != null) return info.Vehicle.Rider == p.Id && p.Move.Riding;
            float dx = p.Move.X - info.X, dz = p.Move.Z - info.Z;
            float range = _serverInteractRange + info.Reach;
            if (Map.Relief == null) return dx * dx + dz * dz <= range * range;
            if (!TerrainCombat.InPickupVerticalReach(p.Move.Y, info.Y)) return false;
            float dy = p.Move.Y - info.Y;
            return dx * dx + dy * dy + dz * dz <= range * range;
        }

        private void CloseExternal(Player p, bool notify)
        {
            if (p.OpenContainer == 0) return;
            if (_containers.TryGetValue(p.OpenContainer, out var info)) info.Viewers.Remove(p.Id);
            if (notify) Events.Add(new ContainerClosedEvent { Audience = p.Id, ContainerId = p.OpenContainer });
            p.OpenContainer = 0;
        }

        private bool SlotTaken(byte slot)
        {
            foreach (var p in _players) if (p.Slot == slot) return true;
            return false;
        }
    }
}
