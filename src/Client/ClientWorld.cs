using System;
using System.Collections.Generic;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client
{
    /// <summary>A player as the client knows it: identity plus a short buffer of snapshot samples to interpolate.</summary>
    public sealed class ClientPlayer
    {
        private const int BufferSize = 8;

        private struct Sample
        {
            public uint Tick;
            public float X, Y, Z;
            public ushort Yaw;
        }

        public EntityId Id { get; }
        public string Name { get; }
        public byte Slot { get; }
        public byte HeldSlot { get; private set; }
        /// <summary>The tool in their hand, as its item index + 1; 0 for none.</summary>
        public byte HeldTool { get; private set; }
        /// <summary>The starting kit picked in the Lobby, an index into ContentDb.Kits.</summary>
        public byte Kit { get; private set; }
        /// <summary>The look picked in the Lobby (doc 10 §8): uniform index | cap index &lt;&lt; 4 | style index &lt;&lt; 8.</summary>
        public ushort Look { get; private set; }
        public int Uniform => Look & 0x0F;
        public int Cap => Look >> 4 & 0x0F;
        public int Style => Look >> 8 & 0x0F;
        /// <summary>Ready flag of the Lobby and Prep, from the newest snapshot.</summary>
        public bool Ready { get; internal set; }
        /// <summary>Health in 255ths from the newest snapshot; 0 = down.</summary>
        public byte Hp { get; private set; } = 255;
        public bool Dead => Hp == 0;
        /// <summary>Stands protected after a respawn, as of the newest snapshot (nit 17).</summary>
        public bool Protected { get; private set; }
        /// <summary>Has lost their connection and stands where they stood (doc 06 §6), as of the newest snapshot or event.</summary>
        public bool Away { get; internal set; }
        /// <summary>While away: the tick they are gone for good by.</summary>
        public uint AwayUntilTick { get; internal set; }
        /// <summary>Server tick of the snapshot in which the health last dropped (the hit flash).</summary>
        public uint HurtTick { get; private set; }
        /// <summary>Server tick of this player's last hammer swing or cannon shot, and which it was.</summary>
        public uint AttackTick { get; internal set; }
        public Weapon AttackWeapon { get; internal set; }
        /// <summary>Tick the player stands up again, while down.</summary>
        public uint RespawnTick { get; internal set; }
        /// <summary>Their personal perks of the run, one entry per stack, in the order they were taken.</summary>
        public List<PerkDef> Perks { get; } = new List<PerkDef>();
        /// <summary>On foot 0; in a saddle the vehicle's index + 1, as of the newest snapshot.</summary>
        public byte Ride { get; private set; }
        /// <summary>The way the vehicle they ride points, a yaw, as of the newest snapshot.</summary>
        public float Heading { get; private set; }

        private readonly Sample[] _samples = new Sample[BufferSize];
        private int _head;
        private int _count;

        public ClientPlayer(EntityId id, string name, byte slot)
        {
            Id = id; Name = name; Slot = slot;
        }

        internal void ClearSamples() => _count = 0;

        public void Push(uint tick, in PlayerSnap snap)
        {
            // Snapshots are unreliable and unordered: keep only ones newer than the newest held.
            if (_count > 0 && tick <= _samples[(_head - 1 + BufferSize) % BufferSize].Tick) return;
            // A respawn is a jump to the Post Office, not a walk: nothing to interpolate from.
            if (Hp == 0 && snap.Hp != 0) _count = 0;
            if (snap.Hp < Hp) HurtTick = tick;
            Hp = snap.Hp;
            _samples[_head] = new Sample { Tick = tick, X = snap.X, Y = snap.Y, Z = snap.Z, Yaw = snap.Yaw };
            _head = (_head + 1) % BufferSize;
            if (_count < BufferSize) _count++;
            HeldSlot = snap.HeldSlot;
            HeldTool = snap.HeldTool;
            Kit = snap.Kit;
            Look = snap.Look;
            Ready = snap.Ready;
            Protected = snap.Protected;
            Away = snap.Away;
            Ride = snap.Ride;
            Heading = snap.Heading;
        }

        /// <summary>Interpolated pose at a (fractional) server tick; clamps to the oldest / newest sample.</summary>
        public bool Interpolate(double tick, out float x, out float y, out float z, out float yawRadians)
        {
            x = y = z = yawRadians = 0f;
            if (_count == 0) return false;
            Sample newer = _samples[(_head - 1 + BufferSize) % BufferSize];
            Sample older = newer;
            for (int i = 1; i <= _count; i++)
            {
                var s = _samples[(_head - i + BufferSize) % BufferSize];
                older = s;
                if (s.Tick <= tick) break;
                newer = s;
            }
            float t = newer.Tick == older.Tick ? 0f : (float)Math.Clamp((tick - older.Tick) / (newer.Tick - older.Tick), 0.0, 1.0);
            x = older.X + (newer.X - older.X) * t;
            y = older.Y + (newer.Y - older.Y) * t;
            z = older.Z + (newer.Z - older.Z) * t;
            // Shortest-arc yaw: the difference of two u16 angles wraps correctly as a signed 16-bit value.
            short dyaw = (short)(newer.Yaw - older.Yaw);
            yawRadians = PlayerInput.YawToRadians((ushort)(older.Yaw + (int)(dyaw * t)));
            return true;
        }
    }

    /// <summary>An enemy's active attack wind-up as told by a reliable <see cref="EnemyWindupEvent"/>.</summary>
    public struct EnemyWindup
    {
        public EnemyWindupKind Kind;
        public uint StartTick;
        public uint StrikeTick;
        public float X, Z, Reach;
    }

    /// <summary>An enemy as the client knows it: the newest snapshot's facts plus a few samples to interpolate.</summary>
    public sealed class ClientEnemy
    {
        private const int BufferSize = 6;

        private struct Sample
        {
            public uint Tick;
            public float X, Z, Yaw;
        }

        public ushort Id { get; }
        public EnemyDef Def { get; }
        public bool Mega { get; }
        public EnemyState State { get; private set; }
        /// <summary>Health in 255ths.</summary>
        public byte Hp { get; private set; } = 255;
        /// <summary>Server tick of the snapshot in which the health last dropped (the hit flash).</summary>
        public uint HurtTick { get; private set; }
        /// <summary>Server tick of the snapshot that first showed the current state (the windup's start).</summary>
        public uint StateTick { get; private set; }
        public uint LastTick { get; private set; }
        /// <summary>The newest known position, uninterpolated.</summary>
        public float X { get; private set; }
        public float Z { get; private set; }

        private readonly Sample[] _samples = new Sample[BufferSize];
        private int _head;
        private int _count;

        public ClientEnemy(ushort id, EnemyDef def, bool mega)
        {
            Id = id; Def = def; Mega = mega;
        }

        public void Push(uint tick, in EnemySnap snap)
        {
            if (_count > 0 && tick <= LastTick) return;
            if (_count > 0 && snap.Hp < Hp) HurtTick = tick;
            if (_count == 0 || snap.State != State) StateTick = tick;
            Hp = snap.Hp;
            State = snap.State;
            LastTick = tick;
            X = snap.X; Z = snap.Z;
            _samples[_head] = new Sample { Tick = tick, X = snap.X, Z = snap.Z, Yaw = snap.Yaw };
            _head = (_head + 1) % BufferSize;
            if (_count < BufferSize) _count++;
        }

        /// <summary>Interpolated pose at a (fractional) server tick; clamps to the oldest / newest sample.</summary>
        public void Interpolate(double tick, out float x, out float z, out float yawRadians)
        {
            Sample newer = _samples[(_head - 1 + BufferSize) % BufferSize];
            Sample older = newer;
            for (int i = 1; i <= _count; i++)
            {
                var s = _samples[(_head - i + BufferSize) % BufferSize];
                older = s;
                if (s.Tick <= tick) break;
                newer = s;
            }
            float t = newer.Tick == older.Tick ? 0f : (float)Math.Clamp((tick - older.Tick) / (newer.Tick - older.Tick), 0.0, 1.0);
            x = older.X + (newer.X - older.X) * t;
            z = older.Z + (newer.Z - older.Z) * t;
            float dyaw = MathF.IEEERemainder(newer.Yaw - older.Yaw, MathF.PI * 2f);
            yawRadians = older.Yaw + dyaw * t;
        }
    }

    /// <summary>Loot on the ground, from the drop event until it is taken or gone.</summary>
    public sealed class ClientLoot
    {
        public uint Id;
        public float X, Z;
        public byte EnemyKind;
        public bool Mega;
        public int Coins;
        public readonly List<LootItem> Items = new List<LootItem>();
        /// <summary>Server tick (the client's estimate) at which it fell.</summary>
        public double DroppedTick;
    }

    /// <summary>A glowing perk pickup on the ground, from the drop event until picked up or gone.</summary>
    public sealed class ClientPerkDrop
    {
        public uint Id;
        /// <summary>Concrete perk when Perk choice mode is off; null on a Perk choice drop.</summary>
        public PerkDef? Perk;
        /// <summary>Drop rarity (always populated; the only perk info sent for a choice drop).</summary>
        public PerkRarity Rarity;
        public bool IsChoice => Perk == null;
        public float X, Z;
        public byte EnemyKind;
        public bool Mega;
        public uint DespawnTick;
        /// <summary>Server tick (the client's estimate) at which it dropped.</summary>
        public double DroppedTick;
    }

    /// <summary>Active local Perk choice chooser state (ML-50 part 1): Godot-free so net tests can drive it directly.</summary>
    public sealed class ClientPerkChoice
    {
        public uint DropId { get; }
        public PerkRarity Rarity { get; }
        public List<PerkDef> Options { get; }
        public int SelectedIndex { get; private set; }
        public PerkDef? SelectedPerk => SelectedIndex >= 0 && SelectedIndex < Options.Count ? Options[SelectedIndex] : null;
        public bool PendingConfirm { get; internal set; }

        public ClientPerkChoice(uint dropId, PerkRarity rarity, List<PerkDef> options)
        {
            DropId = dropId;
            Rarity = rarity;
            Options = options;
            SelectedIndex = 0;
        }

        public void SelectIndex(int index)
        {
            if (Options.Count == 0) { SelectedIndex = 0; return; }
            SelectedIndex = Math.Clamp(index, 0, Options.Count - 1);
        }

        public void MoveSelection(int delta)
        {
            if (Options.Count == 0) { SelectedIndex = 0; return; }
            int n = Options.Count;
            SelectedIndex = ((SelectedIndex + delta) % n + n) % n;
        }
    }

    /// <summary>A death bag lying in the world (doc 01 §2.2): a container anyone in reach can open.</summary>
    public sealed class ClientBag
    {
        public uint ContainerId;
        /// <summary>Whose it was; None once they have left.</summary>
        public EntityId Owner;
        public float X, Z;
        public uint DespawnTick;
        /// <summary>A Lost Parcel lies in it (a Mega's or a run event's): it is marked from close by.</summary>
        public bool LostParcel;
    }

    /// <summary>
    /// A vehicle of the run (doc 04 §3.1) as the client knows it: where it was parked, or whose
    /// saddle it is under; a ridden one is drawn where its rider is.
    /// </summary>
    public sealed class ClientVehicle
    {
        public EntityId Id;
        public VehicleDef Def = null!;
        public float X, Z;
        /// <summary>The way it points while parked, a yaw (0 looks along −Z).</summary>
        public float Heading;
        public uint CargoContainer;
        /// <summary>Who rides it; None while it stands parked.</summary>
        public EntityId Rider;
        /// <summary>Seconds of driving in its tank as the server last said (counted down here while the local player drives it).</summary>
        public float Fuel;
        /// <summary>A depot's NPC driver drives it (doc 04 §3.2): where it is comes with every snapshot.</summary>
        public bool NpcDriving;
        /// <summary>A hired driver is in it: at the wheel, or beside a carrier who took it.</summary>
        public bool NpcAboard;
        public bool Ridden => !Rider.IsNone;
    }

    /// <summary>
    /// The client's presentation model (doc 07 §5): the subset of sim state this client knows.
    /// Written only by <see cref="ClientRuntime"/>; views and UI read it.
    /// </summary>
    public sealed class ClientWorld
    {
        public ContentDb Content { get; }
        public WorldMap Map { get; internal set; }
        public EntityId LocalId { get; internal set; }
        public uint Seed { get; internal set; }

        /// <summary>Every player in the game including the local one, and whoever is away and may come back.</summary>
        public Dictionary<EntityId, ClientPlayer> Players { get; } = new Dictionary<EntityId, ClientPlayer>();
        /// <summary>Whom the last <see cref="PlayerLeftEvent"/> took out of <see cref="Players"/>, for who tells of it.</summary>
        public ClientPlayer? LastLeft { get; internal set; }

        /// <summary>Predicted movement state of the local player.</summary>
        public PlayerMoveState Local;
        public bool HasLocal { get; internal set; }
        public float LocalSpeedMult { get; internal set; } = 1f;
        /// <summary>The local player's health, exact (other players' comes in 255ths).</summary>
        public float LocalHp { get; internal set; }
        public float LocalMaxHp { get; private set; }
        /// <summary>Server tick of the snapshot in which the local health last dropped.</summary>
        public uint LocalHurtTick { get; internal set; }
        /// <summary>While the local player is down: the tick they stand up again.</summary>
        public uint LocalRespawnTick { get; internal set; }
        public double RespawnSecondsLeft =>
            Local.Dead ? Math.Max(0.0, SimConstants.TicksToSeconds((long)LocalRespawnTick - (long)Math.Floor(ServerTick))) : 0.0;

        /// <summary>The tick the local player's protection after a respawn ends by (their own first blow ends it sooner).</summary>
        public uint LocalProtectedUntilTick { get; internal set; }
        /// <summary>Where a playtest last parked the local player before their mailbox (<see cref="HasPark"/>).</summary>
        public float ParkX { get; internal set; }
        public float ParkZ { get; internal set; }
        public bool HasPark { get; internal set; }
        /// <summary>True while the local player stands where the playtest parked them (the server's guard around it).</summary>
        public bool LocalAtPark
        {
            get
            {
                if (!HasPark || !HasLocal) return false;
                float dx = Local.X - ParkX, dz = Local.Z - ParkZ;
                return dx * dx + dz * dz <= PlaytestSpot.GuardRadius * PlaytestSpot.GuardRadius;
            }
        }
        /// <summary>True while nothing hurts the local player and no raider goes for them.</summary>
        public bool LocalProtected => HasLocal && !Local.Dead && Players.TryGetValue(LocalId, out var me) && me.Protected;
        public double ProtectedSecondsLeft =>
            LocalProtected ? Math.Max(0.0, SimConstants.TicksToSeconds((long)LocalProtectedUntilTick - (long)Math.Floor(ServerTick))) : 0.0;

        /// <summary>How many of the enemies stand within an Alarm Post's reach (doc 05 §4): marked for everybody.</summary>
        public int MarkedEnemies
        {
            get
            {
                int n = 0;
                if (Constructs.All.Count == 0) return 0;
                foreach (var e in Enemies.Values)
                    if (RaidRules.Revealed(Constructs, e.X, e.Z)) n++;
                return n;
            }
        }

        /// <summary>Enemies of the newest enemy list, by the low 16 bits of their id.</summary>
        public Dictionary<ushort, ClientEnemy> Enemies { get; } = new Dictionary<ushort, ClientEnemy>();
        /// <summary>Active enemy attack wind-ups keyed by the low 16 bits of their id, driven by reliable <see cref="EnemyWindupEvent"/>s.</summary>
        public Dictionary<ushort, EnemyWindup> EnemyWindups { get; } = new Dictionary<ushort, EnemyWindup>();
        /// <summary>Server tick of the newest enemy-list snapshot applied to <see cref="Enemies"/>.</summary>
        public uint EnemiesTick { get; internal set; }
        /// <summary>Loot bundles on the ground.</summary>
        public Dictionary<uint, ClientLoot> Loot { get; } = new Dictionary<uint, ClientLoot>();
        /// <summary>Glowing perk pickups on the ground.</summary>
        public Dictionary<uint, ClientPerkDrop> PerkDrops { get; } = new Dictionary<uint, ClientPerkDrop>();
        /// <summary>Death bags lying about, by container id.</summary>
        public Dictionary<uint, ClientBag> Bags { get; } = new Dictionary<uint, ClientBag>();
        /// <summary>The vehicles of the run, by id.</summary>
        public Dictionary<EntityId, ClientVehicle> Vehicles { get; } = new Dictionary<EntityId, ClientVehicle>();

        /// <summary>The vehicle the local player sits on, null on foot.</summary>
        public ClientVehicle? LocalRide
        {
            get
            {
                if (!Local.Riding) return null;
                foreach (var v in Vehicles.Values) if (v.Rider == LocalId) return v;
                return null;
            }
        }
        public RaidState Raid => Global.Raid;
        /// <summary>Warning: the tick of the first spawn. Fleeing: the tick the last raider is gone by.</summary>
        public uint RaidTick { get; internal set; }
        /// <summary>Seconds until the raid's first pulse, while the warning is up.</summary>
        public double RaidSecondsLeft =>
            Raid == RaidState.Warning ? Math.Max(0.0, SimConstants.TicksToSeconds((long)RaidTick - (long)Math.Floor(ServerTick))) : 0.0;
        /// <summary>Kills and looted coins of the local player this run (from the events).</summary>
        public int LocalKills { get; internal set; }
        public int LocalLootCoins { get; internal set; }

        /// <summary>
        /// Live per-player Free-for-All kill counts tallied client-side from <see cref="PlayerDiedEvent.KillerPlayer"/>
        /// (reset on Welcome, WorldChanged, and Lobby/Prep/Delivery-start; replaced by authoritative
        /// <see cref="PlayerResult.Kills"/> at Results). Because wire m5.11 carries no mid-match kill snapshot in
        /// Welcome, a client reconnecting mid-match via Account (new joins mid-Delivery are rejected by
        /// <see cref="SimWorld.AcceptsPlayers"/>) only counts kills seen after rejoining until Results.
        /// </summary>
        private readonly Dictionary<EntityId, int> _ffaKills = new Dictionary<EntityId, int>();
        public IReadOnlyDictionary<EntityId, int> FfaKills => _ffaKills;
        /// <summary>Bumped whenever <see cref="FfaKills"/> changes, resets, or is replaced by authoritative Results.</summary>
        public int FfaKillsRevision { get; private set; }
        /// <summary>Live Free-for-All kills tallied for <paramref name="player"/> in the current match.</summary>
        public int FfaKillsOf(EntityId player) => _ffaKills.TryGetValue(player, out int kills) ? kills : 0;
        /// <summary>Live Free-for-All kills tallied for the local player in the current match.</summary>
        public int LocalFfaKills => FfaKillsOf(LocalId);

        internal void RecordFfaKill(EntityId killer)
        {
            if (killer.IsNone) return;
            _ffaKills.TryGetValue(killer, out int current);
            if (current < int.MaxValue) _ffaKills[killer] = current + 1;
            FfaKillsRevision++;
        }

        internal void ResetFfaKills()
        {
            if (_ffaKills.Count > 0) _ffaKills.Clear();
            FfaKillsRevision++;
        }

        internal void ApplyFfaResults(RunResults results)
        {
            _ffaKills.Clear();
            for (int i = 0; i < results.Players.Count; i++)
            {
                var row = results.Players[i];
                _ffaKills[row.Player] = row.Kills;
            }
            FfaKillsRevision++;
        }

        /// <summary>
        /// Confirmed mirrors of the containers this client is allowed to see: body containers plus the
        /// open one. They change only by server deltas and are hash-checked on every version.
        /// </summary>
        public Dictionary<uint, GridContainer> Containers { get; } = new Dictionary<uint, GridContainer>();
        /// <summary>Requests on their way, shown as if they had already succeeded.</summary>
        public InventoryPrediction Prediction { get; }
        public uint HotbarId { get; internal set; }
        public uint InventoryId { get; internal set; }
        public uint BackpackId { get; internal set; }
        public bool HasBackpack { get; internal set; }
        /// <summary>The hotbar as the player sees it: confirmed state plus the moves still on their way.</summary>
        public GridContainer Hotbar => Prediction.View(HotbarId)!;
        public GridContainer Inventory => Prediction.View(InventoryId)!;
        /// <summary>The backpack container as the player sees it (rows 3–4 when <see cref="HasBackpack"/> is true).</summary>
        public GridContainer? Backpack => BackpackId != 0 ? Prediction.View(BackpackId) : null;
        /// <summary>The backpack when equipped; null otherwise.</summary>
        public GridContainer? ActiveBackpack => HasBackpack ? Backpack : null;
        public bool OwnsContainer(uint containerId) =>
            containerId == HotbarId || containerId == InventoryId || (HasBackpack && containerId == BackpackId);
        public uint IntakeContainerId { get; internal set; }
        /// <summary>The containers of the map's chests, in the order of <see cref="WorldMap.Chests"/>.</summary>
        public IReadOnlyList<uint> ChestContainerIds { get; internal set; } = Array.Empty<uint>();
        /// <summary>The external container being viewed, 0 if none.</summary>
        public uint OpenContainerId { get; internal set; }

        public GlobalState Global
        {
            get => _global;
            internal set
            {
                byte was = _global.Stamps;
                ushort wasEvents = _global.Events;
                _global = value;
                // Doc 01 §6: the stamps' numbers lie on the team's sheet with its perks; doc 10 §6: so do the live events'.
                if (value.Stamps != was || value.Events != wasEvents) RebuildTeamSheet();
            }
        }
        private GlobalState _global;
        /// <summary>The phase immediately before the last <see cref="PhaseChangedEvent"/> (client-local, for feed messaging).</summary>
        public RunPhase PreviousPhase { get; internal set; }
        /// <summary>The server tick <see cref="Global"/>'s phase clock was last read at.</summary>
        public uint GlobalTick { get; internal set; }
        /// <summary>Estimated current server tick (fractional), advanced locally between snapshots.</summary>
        public double ServerTick { get; internal set; }

        public ClientWorld(ContentDb content, WorldMap map)
        {
            Content = content;
            Map = map;
            LocalHp = LocalMaxHp = content.Balance.GetFloat("playerHp");
            Prediction = new InventoryPrediction(content, this);
            Nodes = new NodeField(content, map);
            Constructs = new ConstructField(map);
        }

        public GridContainer? OpenContainer => OpenContainerId != 0 ? Prediction.View(OpenContainerId) : null;

        /// <summary>
        /// The host picked another world in the Lobby: this map and seed from now on, its nodes
        /// whole, nothing built, nothing parked or lying about, its chests the containers named.
        /// </summary>
        internal void ReplaceMap(WorldMap map, uint seed, IReadOnlyList<uint> chestContainerIds)
        {
            foreach (uint id in ChestContainerIds) Containers.Remove(id);
            Map = map;
            Seed = seed;
            ChestContainerIds = new List<uint>(chestContainerIds).ToArray();
            Nodes = new NodeField(Content, map);
            Constructs = new ConstructField(map);
            Vehicles.Clear();
            Bags.Clear();
            Loot.Clear();
            PerkDrops.Clear();
            ClosePerkChoice();
            Enemies.Clear();
            EnemyWindups.Clear();
            ResetFfaKills();
        }

        /// <summary>Seconds until a bag is gone and its mail back in the Intake.</summary>
        public double BagSecondsLeft(ClientBag bag) =>
            Math.Max(0.0, SimConstants.TicksToSeconds((long)bag.DespawnTick - (long)Math.Floor(ServerTick)));

        /// <summary>The local player's own bag, the one with the least time left; null if none lies about.</summary>
        public ClientBag? LocalBag
        {
            get
            {
                ClientBag? first = null;
                foreach (var bag in Bags.Values)
                    if (bag.Owner == LocalId && (first == null || bag.DespawnTick < first.DespawnTick)) first = bag;
                return first;
            }
        }

        /// <summary>
        /// Seconds left on the phase clock, derived from ticks (doc 07 §4.1). A stopped shift clock
        /// (playtest nit 10) keeps what it had when the server last said so.
        /// </summary>
        public double PhaseSecondsLeft =>
            Math.Max(0.0, SimConstants.TicksToSeconds((long)Global.PhaseEndTick - (ClockStopped ? GlobalTick : (long)Math.Floor(ServerTick))));

        /// <summary>The Delivery clock stands because a player asked for it (<see cref="PlaytestFlags.NoTimer"/>).</summary>
        public bool ClockStopped => Global.ClockStopped && Global.Phase == RunPhase.Delivery;
        /// <summary>A missed quota does not end the run because a player asked for it (<see cref="PlaytestFlags.NoQuota"/>).</summary>
        public bool QuotaWaived => Global.QuotaWaived;

        /// <summary>False in the phases that wait for people instead of a clock (Lobby, Results).</summary>
        public bool PhaseHasClock => Global.PhaseEndTick != 0;

        /// <summary>The newest Payday summary of the current run; null in the Lobby.</summary>
        public ShiftSummary? LastSummary { get; internal set; }
        /// <summary>The run's results while in Results; null otherwise.</summary>
        public RunResults? Results { get; internal set; }

        /// <summary>True while a Payday or Results summary card is shown (not hidden under the Payday shop).</summary>
        public bool SummaryVisible =>
            !ShopOpen
            && ((Global.Phase == RunPhase.Payday && LastSummary != null)
                || (Global.Phase == RunPhase.Results && Results != null));

        /// <summary>
        /// True while a Payday or Results summary card that the local player can dismiss is showing (host only).
        /// Used for cursor/panel capture and Esc / Enter / Space dismiss routing.
        /// </summary>
        public bool CanDismissSummary => IsHost && SummaryVisible && !ExitVoteOpen;

        // --- exits (doc 01 §2.6) ----------------------------------------------------------------

        /// <summary>Payday at an open exit: the team votes to leave with the win or keep playing.</summary>
        public bool ExitVoteOpen =>
            Global.Phase == RunPhase.Payday && Global.Exit == ExitState.Open && LastSummary is { } s && (s.QuotaMet || QuotaWaived);
        /// <summary>The vote is on the screen and takes clicks and keys.</summary>
        public bool ExitVoteVisible => ExitVoteOpen && SummaryVisible;
        /// <summary>What the local player voted this Payday.</summary>
        public ExitVote LocalExitVote { get; internal set; }
        /// <summary>The shift's exit boss, null on a shift without one.</summary>
        public BossDef? ShiftBoss => RunModes.HasRaids(Global.Mode) ? Content.Waves.Exits.BossOf(Global.Shift) : null;
        /// <summary>The boss as the snapshots show it; null while it is not on the field.</summary>
        public ClientEnemy? Boss => Global.Boss != 0 && Enemies.TryGetValue(Global.Boss, out var e) ? e : null;
        /// <summary>The boss's last news and when it came, for the banner.</summary>
        public BossEvent? BossNews { get; internal set; }
        public uint BossNewsTick { get; internal set; }

        // --- perks (doc 01 §2.5, §4) ------------------------------------------------------------

        /// <summary>The team perks of the run, in the order they were taken.</summary>
        public List<PerkDef> TeamPerks { get; } = new List<PerkDef>();
        /// <summary>Local Perk choice chooser currently open (ML-50 part 1); null when closed.</summary>
        public ClientPerkChoice? ActivePerkChoice { get; internal set; }
        public bool PerkChoiceOpen => ActivePerkChoice != null;
        /// <summary>Bumped whenever <see cref="ActivePerkChoice"/> opens, changes options, or closes.</summary>
        public int PerkChoiceRevision { get; internal set; }

        internal void OpenPerkChoice(uint dropId, PerkRarity rarity, List<PerkDef> options)
        {
            ActivePerkChoice = new ClientPerkChoice(dropId, rarity, options);
            PerkChoiceRevision++;
        }

        internal bool ClosePerkChoice()
        {
            if (ActivePerkChoice == null) return false;
            ActivePerkChoice = null;
            PerkChoiceRevision++;
            return true;
        }

        internal void RefreshPerkChoiceEligibility()
        {
            var choice = ActivePerkChoice;
            if (choice == null || !Players.TryGetValue(LocalId, out var me)) return;
            for (int i = choice.Options.Count - 1; i >= 0; i--)
            {
                if (CanTake(me, choice.Options[i]) != OpResult.Ok)
                    choice.Options.RemoveAt(i);
            }
            if (choice.Options.Count == 0)
            {
                ClosePerkChoice();
                return;
            }
            choice.SelectIndex(choice.SelectedIndex);
            // Always bump revision so stack badges (e.g. "Team (1/100)") stay current when a teammate picks another perk.
            PerkChoiceRevision++;
        }

        private static readonly List<PerkDef> NoPerks = new List<PerkDef>();
        private readonly StatSheet _teamStats = new StatSheet();
        private readonly StatSheet _localStats = new StatSheet();

        /// <summary>The local player's personal perks.</summary>
        public IReadOnlyList<PerkDef> LocalPerks => Players.TryGetValue(LocalId, out var me) ? me.Perks : NoPerks;

        /// <summary>A stat as the local player has it: the team's perks and their own over the base, as the server reckons it.</summary>
        public float LocalStat(Stat stat, float baseValue) => _teamStats.Resolve(stat, baseValue, _localStats);

        /// <summary>Shifts before the map's that its districts open (doc 10 §4.3 Zoning Board), as the server reckons it.</summary>
        public int DistrictsEarly => StatCurves.FloorInt(_teamStats.Resolve(Stat.DistrictsEarly, 0f));

        /// <summary>Jumps off the ground the local player may make, as the server reckons it (Bunny Hop).</summary>
        public int LocalAirJumps => Math.Max(0, (int)MathF.Round(LocalStat(Stat.AirJumps, 0f)));

        /// <summary>The speed of a vehicle the local player pedals on land, as a share (Bike Courier).</summary>
        public float LocalBikeMult => LocalStat(Stat.BikeSpeed, 1f);

        /// <summary>The filter slots of an output of a building of this def the local player may set (doc 10 §4.2 Extra Labels).</summary>
        public int FilterSlotsOpen(BuildingDef def) =>
            Math.Clamp((int)MathF.Round(_teamStats.Resolve(Stat.SorterFilterSlots, def.FilterSlotsOpen)), 1, def.FilterSlots);

        /// <summary>A perk of the team's or of the local player's own holds the rule flag.</summary>
        public bool LocalHas(RuleFlag flag) => _teamStats.Has(flag) || _localStats.Has(flag);

        /// <summary>The team's sheet anew: the run's stamps' modifiers, then its team perks (as SimWorld.RebuildTeamSheet).</summary>
        private void RebuildTeamSheet()
        {
            _teamStats.Clear();
            foreach (var s in Content.Stamps)
                if ((_global.Stamps & (1 << s.Index)) != 0) _teamStats.Apply(s.Modifiers);
            foreach (var perk in TeamPerks) _teamStats.Apply(perk);
            foreach (var e in Content.RunEvents)
                if (EventLive(e)) _teamStats.Apply(e.Modifiers);
            TeamStatsChanged();
        }

        /// <summary>The run event that began last, for the banner, and the server tick it began on.</summary>
        public RunEventDef? BannerEvent { get; internal set; }
        public uint BannerEventTick { get; internal set; }

        /// <summary>Doc 10 §6: the run event is live now (the global block's word).</summary>
        public bool EventLive(RunEventDef e) => (_global.Events & (1 << e.Index)) != 0;

        /// <summary>The first live run event with the rule; null for none.</summary>
        public RunEventDef? LiveRule(RunEventRule rule)
        {
            if (_global.Events == 0) return null;
            foreach (var e in Content.RunEvents)
                if (EventLive(e) && e.Has(rule)) return e;
            return null;
        }

        /// <summary>Street Festival's street while it is live; null for none.</summary>
        public StreetDef? FestivalStreet => _global.EventStreet > 0 && LiveRule(RunEventRule.StreetFestival) != null ? Map.GetStreet(_global.EventStreet - 1) : null;

        /// <summary>The street a land vehicle only crawls over and how fast (as SimWorld.RoadClosure), for the prediction.</summary>
        public (TileRect Rect, float Mult) RoadClosure =>
            FestivalStreet is { } street && LiveRule(RunEventRule.StreetFestival) is { } e ? (street.Rect, (float)e.Param("vehicleSpeed", 0.2)) : (default(TileRect), 1f);

        /// <summary>A team perk of the run holds the rule flag.</summary>
        public bool TeamHas(RuleFlag flag) => _teamStats.Has(flag);

        /// <summary>What the team's stats set that the world keeps: the constructs' most HP (their HP is the server's word).</summary>
        private void TeamStatsChanged()
        {
            Constructs.Rescale(_teamStats.Resolve(Stat.ConstructHp, 1f), scaleHp: false);
            foreach (var c in Containers.Values) c.MailStackMult = MailStackMult;
        }

        /// <summary>Doc 10 §4.3 Bulk Mailer: a stack of letters or postcards holds this many times its kind's, as the server reckons it.</summary>
        public float MailStackMult => MathF.Max(1f, _teamStats.Resolve(Stat.PaperMailStack, 1f));

        /// <summary>Whether a player may take the perk, by the rules of the server's SimWorld.CanTake.</summary>
        public OpResult CanTake(ClientPlayer player, PerkDef perk)
        {
            if (perk.Team)
            {
                int held = perk.StacksIn(TeamPerks);
                if (held >= perk.MaxStacks)
                    return perk.MaxStacks == 1 ? OpResult.PerkTaken : OpResult.PerkMaxed;
                foreach (var other in Players.Values)
                    if (perk.ConflictsWithAny(other.Perks)) return OpResult.PerkExcluded;
            }
            else
            {
                int held = perk.StacksIn(player.Perks);
                if (held >= perk.MaxStacks) return OpResult.PerkMaxed;
                if (perk.ConflictsWithAny(player.Perks)) return OpResult.PerkExcluded;
                if (held == 0 && AtPersonalCap(player)) return OpResult.PerkCapped;
            }
            return perk.ConflictsWithAny(TeamPerks) ? OpResult.PerkExcluded : OpResult.Ok;
        }

        /// <summary>Doc 01 §4.2: the player holds as many distinct personal perks as the cap allows.</summary>
        public bool AtPersonalCap(ClientPlayer player) => PerkDef.DistinctCount(player.Perks) >= Content.Balance.GetInt("personalPerkCap");

        /// <summary>After a hot reload: the most health from the balance again, the perks' sheets from their new values.</summary>
        internal void ContentReloaded()
        {
            LocalMaxHp = Content.Balance.GetFloat("playerHp");
            RebuildTeamSheet();
            _localStats.Clear();
            foreach (var perk in LocalPerks) _localStats.Apply(perk);
        }

        internal void AddPerk(EntityId holder, PerkDef perk)
        {
            if (perk.Team)
            {
                if (perk.StacksIn(TeamPerks) >= perk.MaxStacks) return;
                TeamPerks.Add(perk);
                _teamStats.Apply(perk);
                TeamStatsChanged();
                return;
            }
            if (!Players.TryGetValue(holder, out var player)) return;
            player.Perks.Add(perk);
            if (holder == LocalId) _localStats.Apply(perk);
        }

        /// <summary>A run ends without perks.</summary>
        internal void ClearPerks()
        {
            TeamPerks.Clear();
            RebuildTeamSheet();
            _localStats.Clear();
            foreach (var p in Players.Values) p.Perks.Clear();
            PerkDrops.Clear();
            ClosePerkChoice();
        }

        // --- the shop (doc 03 §4.4, doc 09 §2.8) --------------------------------------------------

        /// <summary>The shift's specials, in the order of the catalogue.</summary>
        public List<ShopItemDef> ShopSpecials { get; } = new List<ShopItemDef>();
        /// <summary>What the team has bought of the entries sold once per run.</summary>
        public List<ShopItemDef> ShopOwned { get; } = new List<ShopItemDef>();
        /// <summary>The free mail forecast the server last sent (design choice 177): a shift's mail by kind and district.</summary>
        public MailForecastEvent? MailForecast { get; internal set; }
        /// <summary>The services sold once a shift, and the shift each was last bought in (doc 10 §3 "per shift").</summary>
        public Dictionary<ShopItemDef, int> ShopBoughtShift { get; } = new Dictionary<ShopItemDef, int>();

        public bool BoughtThisShift(ShopItemDef def) => def.OncePerShift && ShopBoughtShift.TryGetValue(def, out int at) && at == Global.Shift;
        /// <summary>The local player stands at the counter with its cards up. Theirs alone: the server keeps no such state.</summary>
        public bool ShopOpen { get; internal set; }
        /// <summary>Purchases on their way: the card waits for the server's word.</summary>
        internal List<ShopItemDef> ShopPending { get; } = new List<ShopItemDef>();

        private readonly List<ShopItemDef> _shelf = new List<ShopItemDef>();

        /// <summary>The counter serves right now: the map has one, and it is Prep or Payday.</summary>
        public bool ShopServes => RunModes.HasMailEconomy(Global.Mode) && Map.PostOffice.HasShop && ShopRules.IsOpen(Global.Phase);

        /// <summary>
        /// What lies on the counter this shift: the fixed stock in the order of the catalogue, then
        /// the rotating entries among the specials. The card's number key is its place here, so a
        /// fixed entry keeps its key from shift to shift, Payday to Prep (the 0e940bc playtest).
        /// </summary>
        public IReadOnlyList<ShopItemDef> ShopShelf
        {
            get
            {
                _shelf.Clear();
                foreach (var def in Content.ShopItems)
                    if (!def.KitOnly && !def.Rotating) _shelf.Add(def);
                foreach (var def in Content.ShopItems)
                    if (!def.KitOnly && def.Rotating && ShopSpecials.Contains(def)) _shelf.Add(def);
                return _shelf;
            }
        }

        public bool IsSpecial(ShopItemDef def) => ShopSpecials.Contains(def);
        public bool IsBuying(ShopItemDef def) => ShopPending.Contains(def);

        /// <summary>What the entry costs this shift, as the server reckons it.</summary>
        public int ShopPrice(ShopItemDef def) => ShopRules.Price(def, IsSpecial(def), ShopRules.DiscountPermille(Content.Balance));

        /// <summary>
        /// What stands between the local player and an entry, by the rules of the server's BuyOp:
        /// Ok means a request to buy it would be granted as things stand.
        /// </summary>
        public OpResult ShopState(ShopItemDef def)
        {
            if (!ShopServes) return OpResult.WrongPhase;
            var verdict = ShopRules.Check(def, Global.Shift, IsSpecial(def), ShopOwned.Contains(def) || BoughtThisShift(def));
            if (verdict != OpResult.Ok) return verdict;
            if (def.Kind == ShopKind.Backpack && HasBackpack) return OpResult.AlreadyOwned;
            verdict = ShopRules.ServiceCheck(def, Global.Phase, Global.Shift, HudText.ShiftCount(this), PostOfficeHp, PostOfficeMaxHp);
            if (verdict != OpResult.Ok) return verdict;
            if (def.Requires != null && !ShopOwned.Contains(def.Requires)) return OpResult.NeedsBlueprint;
            if (Global.Wallet < ShopPrice(def)) return OpResult.CantAfford;
            if (def.Kind != ShopKind.Item || def.Items.Count == 0 || HotbarId == 0) return OpResult.Ok;
            return ShopRules.Fits(Content, Hotbar, Inventory, def.Items, ActiveBackpack) ? OpResult.Ok : OpResult.DoesNotFit;
        }

        /// <summary>
        /// The stack in a hotbar slot when it is something to use (doc 05 §1.1: a Bandage, Berries)
        /// and the server knows it by name already; else null.
        /// </summary>
        public GridEntry? UsableAt(int slot)
        {
            if (HotbarId == 0 || slot <= 0) return null;
            var hotbar = Hotbar;
            var entry = slot < hotbar.Cols ? hotbar.EntryAt(slot, 0) : null;
            if (entry == null || entry.Stack.Kind != StackKind.Item || InventoryPrediction.IsPrivate(entry)) return null;
            return Content.Items[entry.Stack.DefIndex].Heal > 0 ? entry : null;
        }

        /// <summary>A run ends owning nothing, and the next draws its own specials.</summary>
        internal void ClearShop()
        {
            ShopSpecials.Clear();
            ShopOwned.Clear();
            ShopBoughtShift.Clear();
            ShopPending.Clear();
            ShopOpen = false;
        }

        // --- the filters of sorters and splitters (doc 04 §2.3, §2.4, doc 09 §2.7) -----------------

        /// <summary>When each inserter last moved a piece (doc 04 §2.5), by tile index, as a server tick: its arm swings from it.</summary>
        public Dictionary<int, (double Tick, ushort Kind)> InserterSwings { get; } = new Dictionary<int, (double, ushort)>();

        /// <summary>When each turret last fired (doc 05 §4), by tile index, as a server tick, and where it aimed: its gun turns there and the shot is drawn.</summary>
        public Dictionary<int, (double Tick, float X, float Z)> TurretShots { get; } = new Dictionary<int, (double, float, float)>();

        /// <summary>Who holds the controls of each turret (doc 05 §4 "Player-operated"), by tile index; a turret not in it fires by itself.</summary>
        public Dictionary<int, EntityId> TurretOperators { get; } = new Dictionary<int, EntityId>();

        /// <summary>The turret whose controls the local player holds; null: none.</summary>
        public Construct? LocalTurret
        {
            get
            {
                if (!HasLocal || TurretOperators.Count == 0) return null;
                foreach (var (tile, who) in TurretOperators)
                    if (who == LocalId) return Constructs.At(tile % Map.Cols, tile / Map.Cols);
                return null;
            }
        }

        /// <summary>What each Vehicle Depot's driver does, as the server last said, by the depot's tile index.</summary>
        public Dictionary<int, DriverEvent> Drivers { get; } = new Dictionary<int, DriverEvent>();

        /// <summary>The team's pings standing now (doc 09 §2.6), oldest first; gone by their expiry tick.</summary>
        public List<PingEvent> Pings { get; } = new List<PingEvent>();
        /// <summary>A ping a carrier keeps at most at once: a fourth takes the place of their oldest.</summary>
        public const int PingsEach = 3;

        /// <summary>Drops the pings whose time is up.</summary>
        public void PrunePings() => Pings.RemoveAll(p => ServerTick >= p.ExpiresTick);

        /// <summary>Doc 05 §5: how long a construct's health bar stays up after a blow, and how long it counts as under attack.</summary>
        public const double HitShownSeconds = 8.0, UnderAttackSeconds = 3.0;

        /// <summary>Blows that took health off what the carriers built, the newest last, kept for <see cref="HitShownSeconds"/>.</summary>
        public List<ConstructHit> ConstructHits { get; } = new List<ConstructHit>();

        /// <summary>A blow took <paramref name="amount"/> health off a construct (its last, if it broke).</summary>
        public void NoteConstructHit(Construct c, int amount, bool broke)
        {
            if (amount <= 0) return;
            PruneConstructHits();
            ConstructHits.Add(new ConstructHit
            {
                Tx = c.Tx,
                Tz = c.Tz,
                Def = c.Def,
                TopOverride = Constructs.TopHeight(c),
                HasBaseY = true,
                BaseY = ConstructSeating.ConstructBaseY(Map, c),
                X = c.CentreX,
                Z = c.CentreZ,
                Tick = ServerTick,
                Amount = amount,
                Broke = broke,
            });
        }

        /// <summary>The Post Office's roof ridge over the ground, near enough: where its numbers and marker stand.</summary>
        public const float PostOfficeTop = 6.5f;

        /// <summary>The Post Office's health as the last word of it said (a blow's event, or the snapshot's global block).</summary>
        public int PostOfficeHp => _postOfficeHeard >= 0 ? _postOfficeHeard : Global.PostOfficeHp;
        public int PostOfficeMaxHp => (int)Content.Balance.GetFloat("postOfficeHp");
        private int _postOfficeHeard = -1;
        private double _postOfficeHeardTick;

        internal void ResetPostOffice() => _postOfficeHeard = -1;

        /// <summary>A blow on the Post Office (doc 05 §5) left it <paramref name="hp"/>; counted as a construct's is.</summary>
        public void NotePostOfficeHit(int hp)
        {
            int amount = PostOfficeHp - hp;
            _postOfficeHeard = hp;
            _postOfficeHeardTick = ServerTick;
            if (amount <= 0) return;
            PruneConstructHits();
            var po = Map.PostOffice.Rect;
            float poBaseY = Map.Relief != null && Map.PostOffice.Solid.Count > 0
                ? BuildingSeating.ComputeBuildingPad(Map, Map.PostOffice.Solid[0], BuildingSeating.PostOfficeFoundation).PadY
                : Map.HeightAt(po.CenterX, po.CenterZ);
            ConstructHits.Add(new ConstructHit { Tx = -1, Tz = -1, HasBaseY = true, BaseY = poBaseY, X = po.CenterX, Z = po.CenterZ, Tick = ServerTick, Amount = amount, Broke = hp <= 0 });
        }

        /// <summary>
        /// A snapshot's global block came: once it has caught up with the last blow heard (or outside
        /// Delivery, where it mends in Prep), or half a second on (the Repair Hammer mends it in
        /// Delivery too), it is the word on the Post Office's health again.
        /// </summary>
        public void GlobalCameForPostOffice()
        {
            if (_postOfficeHeard >= 0 && (Global.PostOfficeHp <= _postOfficeHeard || Global.Phase != Sim.Run.RunPhase.Delivery
                || ServerTick - _postOfficeHeardTick > SimConstants.TickRate / 2)) _postOfficeHeard = -1;
        }

        public void PruneConstructHits() =>
            ConstructHits.RemoveAll(h => ServerTick - h.Tick > HitShownSeconds * SimConstants.TickRate);

        /// <summary>Whether the construct standing at its tile has been hit within <paramref name="seconds"/>.</summary>
        public bool HitWithin(Construct c, double seconds)
        {
            for (int i = ConstructHits.Count - 1; i >= 0; i--)
            {
                var h = ConstructHits[i];
                if (ServerTick - h.Tick > seconds * SimConstants.TickRate) break;
                if (h.Tx == c.Tx && h.Tz == c.Tz && h.Def == c.Def) return true;
            }
            return false;
        }

        /// <summary>The HUD's marker (doc 05 §5): of what was hit within <see cref="UnderAttackSeconds"/>, the nearest to a point; null if nothing was.</summary>
        public ConstructHit? UnderAttack(float x, float z)
        {
            ConstructHit? best = null;
            float bestSq = float.MaxValue;
            foreach (var h in ConstructHits)
            {
                if (ServerTick - h.Tick > UnderAttackSeconds * SimConstants.TickRate) continue;
                float dx = h.X - x, dz = h.Z - z, sq = dx * dx + dz * dz;
                if (sq < bestSq) { bestSq = sq; best = h; }
            }
            return best;
        }

        public void AddPing(PingEvent e)
        {
            int mine = 0;
            foreach (var p in Pings) if (p.Player == e.Player) mine++;
            if (mine >= PingsEach) Pings.Remove(Pings.Find(p => p.Player == e.Player)!);
            Pings.Add(e);
        }

        /// <summary>The map's Mail chip: pieces waiting for each house in the Intake and the storage, as the server last said.</summary>
        public Dictionary<ushort, int> MailWaiting { get; } = new Dictionary<ushort, int>();

        public DriverEvent? DriverAt(Construct depot) =>
            Drivers.TryGetValue(depot.Tz * Map.Cols + depot.Tx, out var d) && d.State != DriverState.None ? d : null;

        /// <summary>The sorter or splitter whose filters the local player has up; null for none.</summary>
        public Construct? FilterTarget { get; internal set; }
        /// <summary>What the server last said of it (while the filters are up); null before the first word.</summary>
        public SorterStatusEvent? FilterStatus { get; internal set; }
        /// <summary>Filters asked for and not yet confirmed: output × slot → the filter.</summary>
        internal Dictionary<int, MailFilter> FilterPending { get; } = new Dictionary<int, MailFilter>();
        /// <summary>Two-level street → house picker state when choosing a single address for a sorter or pipe outlet.</summary>
        public FilterHousePicker HousePicker { get; } = new FilterHousePicker();

        /// <summary>
        /// Destinations unlocked by <paramref name="shift"/> (defaults to the current shift), grouped
        /// by street name in map street order and sorted by house number then destination id.
        /// </summary>
        public List<DestinationDef> UnlockedAddresses(int shift = -1)
        {
            int now = shift > 0 ? shift : Math.Max(1, (int)Global.Shift);
            var streetOrder = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < Map.Streets.Count; i++)
                if (!streetOrder.ContainsKey(Map.Streets[i].Name)) streetOrder[Map.Streets[i].Name] = i;

            var list = new List<DestinationDef>();
            foreach (var d in Map.Destinations)
                if (Map.OpensAt(d, DistrictsEarly) <= now) list.Add(d);
            list.Sort((a, b) =>
            {
                int sa = streetOrder.TryGetValue(a.Street.Name, out int oa) ? oa : int.MaxValue;
                int sb = streetOrder.TryGetValue(b.Street.Name, out int ob) ? ob : int.MaxValue;
                int c = sa.CompareTo(sb);
                if (c != 0) return c;
                c = a.Address.Number.CompareTo(b.Address.Number);
                return c != 0 ? c : a.Id.CompareTo(b.Id);
            });
            return list;
        }

        /// <summary>
        /// What an output of <paramref name="built"/> may be set to, in the order the panel steps
        /// through them (doc 04 §2.4: "a UI listing only unlocked addresses"): nothing, then for a
        /// sorter or a pipe outlet the streets, houses/destinations, and districts open by this shift,
        /// then the kinds of mail; a splitter and an inserter filter by kind only.
        /// </summary>
        public List<MailFilter> FilterChoices(Construct built)
        {
            var choices = new List<MailFilter> { MailFilter.Empty };
            if (built.Def.IsPort)
            {
                // A captain's stops (doc 04 §3.3): the destinations a boat can lie at — the docks — open by this shift.
                int now = Math.Max(1, (int)Global.Shift);
                float reach = Content.Balance.GetFloat("dockZoneReach");
                foreach (var d in Map.Destinations)
                    if (Map.OpensAt(d, DistrictsEarly) <= now && WaterNav.Berth(Map, Constructs, d, reach, out _, out _)) choices.Add(new MailFilter(FilterKind.Address, d.Id));
                // The streets and districts the team's other Small Ports are nearest (design choice 175): the boat lies there for them.
                var streets = new List<int>();
                var districts = new List<int>();
                foreach (var d in Map.Destinations)
                {
                    if (Map.OpensAt(d, DistrictsEarly) > now || Sim.Vehicles.SeaRoute.PortFor(Constructs, built, d) == null) continue;
                    if (WaterNav.Berth(Map, Constructs, d, reach, out _, out _)) continue;
                    if (!streets.Contains(d.Address.Street)) streets.Add(d.Address.Street);
                    if (!districts.Contains(d.Address.District)) districts.Add(d.Address.District);
                }
                foreach (var street in Map.Streets)
                    if (streets.Contains(street.Id)) choices.Add(new MailFilter(FilterKind.Street, street.Id));
                foreach (var d in Map.Districts)
                    if (districts.Contains(d.Id)) choices.Add(new MailFilter(FilterKind.District, d.Id));
                return choices;
            }
            if (built.Def.HasConsole)
            {
                // A route's stops (doc 04 §3.2): the houses open by this shift, then their streets and districts.
                int open = Math.Max(1, (int)Global.Shift);
                foreach (var d in Map.Destinations)
                    if (DistrictOpen(d.Address.District, open)) choices.Add(new MailFilter(FilterKind.Address, d.Id));
                foreach (var street in Map.Streets)
                    if (DistrictOpen(street.District, open)) choices.Add(new MailFilter(FilterKind.Street, street.Id));
                foreach (var d in Map.Districts)
                    if (WorldMap.DistrictOpensAt(d, DistrictsEarly) <= open) choices.Add(new MailFilter(FilterKind.District, d.Id));
                return choices;
            }
            if (built.Def.FiltersAddresses)
            {
                int shift = Math.Max(1, (int)Global.Shift);
                foreach (var street in Map.Streets)
                    if (DistrictOpen(street.District, shift)) choices.Add(new MailFilter(FilterKind.Street, street.Id));
                foreach (var dest in UnlockedAddresses(shift))
                    choices.Add(new MailFilter(FilterKind.Address, dest.Id));
                foreach (var d in Map.Districts)
                    if (WorldMap.DistrictOpensAt(d, DistrictsEarly) <= shift) choices.Add(new MailFilter(FilterKind.District, d.Id));
            }
            foreach (var kind in Content.MailKinds) choices.Add(new MailFilter(FilterKind.Kind, kind.Index));
            return choices;
        }

        private bool DistrictOpen(int district, int shift)
        {
            foreach (var d in Map.Districts)
                if (d.Id == district) return WorldMap.DistrictOpensAt(d, DistrictsEarly) <= shift;
            // A map without districts has every street open.
            return true;
        }

        /// <summary>An output's filter as the panel shows it: the one on its way, else the confirmed one.</summary>
        public MailFilter ShownFilter(Construct built, int output, int slot) =>
            FilterPending.TryGetValue(output * 16 + slot, out var pending) ? pending : built.Filter(output, slot);

        // --- resource nodes (doc 02 §3.9) --------------------------------------------------------

        /// <summary>What the map's trees, bushes and boulders have left, as the server last said.</summary>
        public NodeField Nodes { get; private set; }

        /// <summary>
        /// What stands between the local player and a hit on a node with the selected hotbar slot
        /// in the hand, by the rules of the server's HarvestOp, distance aside: Ok means a swing
        /// would land as things stand.
        /// </summary>
        public OpResult NodeState(int node, int heldSlot)
        {
            var def = Nodes.Def(node);
            if (def == null || HotbarId == 0) return OpResult.BadRequest;
            if (!HarvestRules.IsOpen(Global.Phase)) return OpResult.WrongPhase;
            if (Constructs.BushCovered(node)) return OpResult.Blocked;
            return HarvestRules.Check(Content, def, Nodes.HitsLeft(node), HarvestRules.Held(Content, Hotbar, heldSlot), Hotbar, Inventory, ActiveBackpack);
        }

        // --- building by hand (doc 04 §1) ---------------------------------------------------------

        /// <summary>What the carriers have built, as the server last said.</summary>
        public ConstructField Constructs { get; private set; }

        /// <summary>
        /// The belts as this client sees them (doc 07 §8 visual belt sim): compiled from
        /// <see cref="Constructs"/> as the server compiles them, the items moved here each tick and
        /// handed on or taken off only by the server's events.
        /// </summary>
        public Sim.Automation.BeltNetwork Belts
        {
            get
            {
                if (_belts == null || !ReferenceEquals(_beltsField, Constructs))
                {
                    _belts = new Sim.Automation.BeltNetwork(Content, Map, Constructs);
                    _beltsField = Constructs;
                }
                _belts.Compile();
                return _belts;
            }
        }

        private Sim.Automation.BeltNetwork? _belts;
        private ConstructField? _beltsField;

        /// <summary>
        /// The pipes as this client sees them: compiled from <see cref="Constructs"/> as the server
        /// compiles them, capsules sent and taken off by the server's events, moved here each tick.
        /// </summary>
        public Sim.Automation.PipeNetwork Pipes
        {
            get
            {
                if (_pipes == null || !ReferenceEquals(_pipesField, Constructs))
                {
                    _pipes = new Sim.Automation.PipeNetwork(Content, Map, Constructs);
                    _pipesField = Constructs;
                }
                _pipes.Compile();
                return _pipes;
            }
        }

        private Sim.Automation.PipeNetwork? _pipes;
        private ConstructField? _pipesField;
        /// <summary>Capsules the server sent that this client's pipes had no way for.</summary>
        public int PipeMismatches { get; internal set; }
        /// <summary>Checksums of the server's that did not match this client's segments, and the resyncs asked for.</summary>
        public int BeltMismatches { get; internal set; }

        /// <summary>A belt item as the server sent it.</summary>
        public Sim.Automation.BeltItem BeltItemOf(in BeltItemInfo info)
        {
            var mail = new Sim.Mail.MailItem { Id = info.MailId, Kind = info.Kind, Address = new AddressId(info.AddressKey, info.Unit) };
            float length = info.Kind < Content.MailKinds.Count ? Content.MailKinds[info.Kind].BeltLength : 0.5f;
            return new Sim.Automation.BeltItem { Mail = mail, Lane = info.Lane, Pos = info.Pos, Length = length };
        }

        /// <summary>What stood on the tile of the last ConstructRemoved, for whoever hears of it after it is gone.</summary>
        public Construct? LastRemoved { get; internal set; }

        /// <summary>
        /// What stands between the local player and a recipe, wherever they would build it, by the
        /// rules of the server's PlaceConstructOp: Ok means the team may build it and the pockets
        /// hold what it takes.
        /// </summary>
        public OpResult RecipeState(RecipeDef recipe)
        {
            if (HotbarId == 0) return OpResult.BadRequest;
            if (!BuildRules.IsOpen(Global.Phase)) return OpResult.WrongPhase;
            var verdict = BuildRules.CheckRecipe(recipe, Global.Shift, recipe.Blueprint == null || ShopOwned.Contains(recipe.Blueprint) || Unlimited);
            if (verdict != OpResult.Ok) return verdict;
            return Unlimited || BuildBlind || BuildRules.HasMaterials(recipe, Hotbar, Inventory, BuildDepot, ActiveBackpack) ? OpResult.Ok : OpResult.MissingMaterials;
        }

        /// <summary>Units of <paramref name="item"/> available to build with: hotbar, inventory, active backpack, and Shared Build depot.</summary>
        public int BuildHave(ItemDef item) =>
            HotbarId == 0 ? 0 : BuildRules.Have(Hotbar, Inventory, item, BuildDepot, ActiveBackpack);

        /// <summary>Doc 10 §4.2 Shared Build: the Post Office's depot (the map's chest by it) as this client mirrors it; null without the perk or the mirror.</summary>
        public GridContainer? BuildDepot =>
            TeamHas(RuleFlag.SharedBuild) && ChestContainerIds.Count > 0 && Containers.TryGetValue(ChestContainerIds[0], out var depot) ? depot : null;

        /// <summary>
        /// With Shared Build and the depot not mirrored here (it is only while open), what it holds is the server's to
        /// count: the recipe reads as open and the server's verdict says if the materials fall short.
        /// </summary>
        public bool BuildBlind => TeamHas(RuleFlag.SharedBuild) && ChestContainerIds.Count > 0 && BuildDepot == null;

        /// <summary>Whether <paramref name="c"/> is a ruin (doc 05 §5) rather than something standing.</summary>
        public bool IsRuin(Construct c) => Constructs.RuinAt(c.Tx, c.Tz) == c;

        /// <summary>
        /// What stands between the local player and rebuilding a ruin, as the server asks: Prep,
        /// the recipe open, and half its materials in the pockets.
        /// </summary>
        public OpResult RebuildState(Construct ruin)
        {
            if (HotbarId == 0) return OpResult.BadRequest;
            if (Global.Phase != RunPhase.Prep) return OpResult.WrongPhase;
            var recipe = ruin.Def.Recipe;
            var verdict = BuildRules.CheckRecipe(recipe, Global.Shift, recipe.Blueprint == null || ShopOwned.Contains(recipe.Blueprint) || Unlimited);
            if (verdict != OpResult.Ok) return verdict;
            return Unlimited || BuildBlind || BuildRules.HasRuinMaterials(ruin.Def, Hotbar, Inventory, BuildDepot, ActiveBackpack) ? OpResult.Ok : OpResult.MissingMaterials;
        }

        /// <summary>The debug world's toggle (design choice 119): every blueprint owned, no materials taken, as on the server.</summary>
        public bool Unlimited => Map.Debug is { Unlimited: true };

        /// <summary>
        /// What stands between the local player and a recipe built on a tile, in the order the
        /// server asks: Ok means a request to build it there would be granted as things stand.
        /// </summary>
        public OpResult PlaceState(RecipeDef recipe, int tx, int tz, int rotation = 0)
            => PlaceStateCore(recipe, tx, tz, rotation, previewBeltLevel: -1);

        private OpResult PlaceStateCore(RecipeDef recipe, int tx, int tz, int rotation, int previewBeltLevel)
        {
            var state = RecipeState(recipe);
            if (state != OpResult.Ok && state != OpResult.MissingMaterials) return state;
            var def = recipe.Building;
            var tile = BuildRules.CheckPlacement(Map, Constructs, def, tx, tz, rotation);
            if (tile != OpResult.Ok) return tile;
            if (!BuildRules.InRange(tx, tz, Local.X, Local.Z, Content.Balance.GetFloat("buildRange"))) return OpResult.OutOfRange;
            float deckOffsetY = BuildRules.BeltDeckOffsetY(Belts, def, tx, tz, rotation, previewBeltLevel);
            if (!BuildRules.InVerticalRange(Map, tx, tz, Local.Y, deckOffsetY)) return OpResult.OutOfRange;
            var existing = Constructs.At(tx, tz);
            if (BuildRules.CanReplaceBelt(def, existing))
            {
                if (existing!.Def == def || Unlimited) return OpResult.Ok;
                var take = new List<(ItemDef Item, int Count)>();
                var give = new List<(ItemDef Item, int Count)>();
                BuildRules.ReplaceDelta(def, existing, RefundRatio, take, give);
                if (!BuildBlind)
                    foreach (var (item, count) in take)
                        if (BuildRules.Have(Hotbar, Inventory, item, BuildDepot, ActiveBackpack) < count) return OpResult.MissingMaterials;
                if (give.Count > 0 && !BuildRules.ItemsFit(Content, give, Inventory, Hotbar)) return OpResult.DoesNotFit;
                return OpResult.Ok;
            }
            // What lies flat is laid under the feet.
            if (def.Solid)
                for (int i = 0; i < def.TileCount; i++)
                {
                    var (x, z) = Construct.TileOf(tx, tz, rotation, i % def.Length, i / def.Length);
                    if (TileOccupied(x, z)) return OpResult.Occupied;
                }
            return state;
        }

        /// <summary>
        /// A drag line's tiles (doc 04 §1.1) and what each would come to, as the server's
        /// PlaceLineOp goes: every tile by itself, and the materials spent from the start of the
        /// line on, so the tiles past what the pockets hold are MissingMaterials. False (no tiles)
        /// for a line that is no row or column, or too long.
        /// </summary>
        public bool LineStates(RecipeDef recipe, int x0, int z0, int x1, int z1, List<(int Tx, int Tz, OpResult State)> states, int rotation = 0)
        {
            states.Clear();
            var tiles = new List<(int, int)>();
            if (!BuildRules.LineTiles(x0, z0, x1, z1, tiles)) return false;
            bool trackMaterials = HotbarId != 0 && !Unlimited && !BuildBlind;
            Dictionary<ItemDef, int>? remaining = trackMaterials ? new Dictionary<ItemDef, int>() : null;
            int HaveLeft(ItemDef item)
            {
                if (!remaining!.TryGetValue(item, out int have))
                    remaining[item] = have = BuildRules.Have(Hotbar, Inventory, item, BuildDepot, ActiveBackpack);
                return have;
            }
            var take = new List<(ItemDef Item, int Count)>();
            var give = new List<(ItemDef Item, int Count)>();
            bool stoppedForMaterials = false;
            var def = recipe.Building;
            Span<int> dragLevels = def.Carries ? stackalloc int[tiles.Count] : default;
            for (int i = 0; i < tiles.Count; i++)
            {
                var (tx, tz) = tiles[i];
                int previewLevel = def.Carries ? Belts.PreviewNextInLevel(tx, tz, def, rotation, states, dragLevels.Slice(0, i)) : -1;
                if (def.Carries) dragLevels[i] = previewLevel;
                var state = PlaceStateCore(recipe, tx, tz, rotation, previewLevel);
                if (state == OpResult.MissingMaterials) stoppedForMaterials = true;
                else if (state == OpResult.Ok && stoppedForMaterials) state = OpResult.MissingMaterials;
                else if (state == OpResult.Ok && trackMaterials)
                {
                    var existing = Constructs.At(tx, tz);
                    if (BuildRules.CanReplaceBelt(def, existing))
                    {
                        BuildRules.ReplaceDelta(def, existing!, RefundRatio, take, give);
                        foreach (var (item, count) in take)
                            if (HaveLeft(item) < count) { state = OpResult.MissingMaterials; stoppedForMaterials = true; break; }
                        if (state == OpResult.Ok)
                        {
                            foreach (var (item, count) in take) remaining![item] = HaveLeft(item) - count;
                            foreach (var (item, count) in give) remaining![item] = HaveLeft(item) + count;
                        }
                    }
                    else
                    {
                        foreach (var input in recipe.Inputs)
                            if (HaveLeft(input.Item) < input.Count) { state = OpResult.MissingMaterials; stoppedForMaterials = true; break; }
                        if (state == OpResult.Ok)
                            foreach (var input in recipe.Inputs) remaining![input.Item] = HaveLeft(input.Item) - input.Count;
                    }
                }
                states.Add((tx, tz, state));
            }
            return true;
        }

        /// <summary>Net materials required across all Ok tiles of a drag line (free belt re-orients add nothing).</summary>
        public List<(ItemDef Item, int Count)> LineTakeCosts(RecipeDef recipe, IReadOnlyList<(int Tx, int Tz, OpResult State)> line)
        {
            var totals = new List<(ItemDef Item, int Count)>();
            var take = new List<(ItemDef Item, int Count)>();
            var give = new List<(ItemDef Item, int Count)>();
            void Add(ItemDef item, int count)
            {
                for (int i = 0; i < totals.Count; i++)
                    if (totals[i].Item == item) { totals[i] = (item, totals[i].Count + count); return; }
                totals.Add((item, count));
            }
            foreach (var (tx, tz, state) in line)
            {
                if (state != OpResult.Ok) continue;
                var existing = Constructs.At(tx, tz);
                if (BuildRules.CanReplaceBelt(recipe.Building, existing))
                {
                    BuildRules.ReplaceDelta(recipe.Building, existing!, RefundRatio, take, give);
                    foreach (var (item, count) in take) Add(item, count);
                }
                else
                    foreach (var input in recipe.Inputs) Add(input.Item, input.Count);
            }
            return totals;
        }

        /// <summary>True if a carrier or a raider this client knows of stands on the tile or reaches onto it.</summary>
        private bool TileOccupied(int tx, int tz)
        {
            float radius = Content.Balance.GetFloat("playerRadius");
            if (!Local.Dead && BuildRules.Touches(tx, tz, Local.X, Local.Z, radius)) return true;
            foreach (var p in Players.Values)
            {
                if (p.Id == LocalId || p.Dead || !p.Interpolate(ServerTick, out float x, out _, out float z, out _)) continue;
                if (BuildRules.Touches(tx, tz, x, z, radius)) return true;
            }
            foreach (var e in Enemies.Values)
                if (BuildRules.Touches(tx, tz, e.X, e.Z, Content.Waves.BodyRadius(e.Def, e.Mega))) return true;
            return false;
        }

        /// <summary>The part of its materials a construct would give back if it were taken down now.</summary>
        public double RefundRatio => BuildRules.RefundRatio(Content.Balance, Global.Phase);

        /// <summary>
        /// What stands between the local player and taking a construct down, by the rules of the
        /// server's RemoveConstructOp. What a chest nobody has open holds is the server's to say.
        /// </summary>
        public OpResult RemoveState(Construct built)
        {
            if (HotbarId == 0) return OpResult.BadRequest;
            if (!BuildRules.IsOpen(Global.Phase)) return OpResult.WrongPhase;
            if (!BuildRules.InRange(built.Tx, built.Tz, Local.X, Local.Z, Content.Balance.GetFloat("buildRange"))) return OpResult.OutOfRange;
            // A ruin is cleared away for nothing (doc 05 §5).
            if (IsRuin(built)) return OpResult.Ok;
            if (built.ContainerId != 0 && Containers.TryGetValue(built.ContainerId, out var chest) && chest.EntryCount > 0) return OpResult.NotEmpty;
            return BuildRules.RefundFits(Content, built.Def.Recipe, RefundRatio, built.Hp, Inventory, Hotbar, ActiveBackpack) ? OpResult.Ok : OpResult.DoesNotFit;
        }

        /// <summary>Solo pause (doc 01 §1): the server's tick, and with it this client's, stands still.</summary>
        public bool Paused { get; internal set; }

        public bool IsHost => !LocalId.IsNone && Global.Host == LocalId;
        /// <summary>Only the host of a solo run can pause it.</summary>
        public bool CanPause => IsHost && Players.Count == 1;
        public bool LocalReady => Players.TryGetValue(LocalId, out var p) && p.Ready;

        public int ReadyCount
        {
            get
            {
                int n = 0;
                foreach (var p in Players.Values) if (p.Ready) n++;
                return n;
            }
        }

        /// <summary>The players who are connected: the ones Prep waits for.</summary>
        public int PresentCount
        {
            get
            {
                int n = 0;
                foreach (var p in Players.Values) if (!p.Away) n++;
                return n;
            }
        }
    }

    /// <summary>A blow on a construct as this client heard it (doc 05 §5: damage numbers, health bars, the under-attack marker).</summary>
    public sealed class ConstructHit
    {
        public int Tx, Tz;
        /// <summary>What was built; null for a blow on the Post Office.</summary>
        public BuildingDef? Def;
        public string Name => Def?.Name ?? "Post Office";
        /// <summary>Derived top height for multi-level belts (0 = fall back to Def.Height).</summary>
        public float TopOverride;
        /// <summary>True when <see cref="BaseY"/> holds the construct's deterministic pad base height at hit time.</summary>
        public bool HasBaseY;
        /// <summary>Deterministic world base elevation of the construct (or Post Office pad) when hit.</summary>
        public float BaseY;
        /// <summary>How high its top is over the base (the numbers and the marker go over it).</summary>
        public float Top => TopOverride > 0f ? TopOverride : Def == null ? ClientWorld.PostOfficeTop : Def.Height > 0f ? Def.Height : 1.2f;
        public float X, Z;
        public double Tick;
        public int Amount;
        /// <summary>It broke under this one.</summary>
        public bool Broke;
    }
}
