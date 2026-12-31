using System.Collections.Generic;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Sim.Net
{
    public enum EventType : byte
    {
        PlayerJoined = 1,
        PlayerLeft = 2,
        ContainerState = 3,
        ContainerDelta = 4,
        ContainerClosed = 5,
        RequestResult = 6,
        MailSpawned = 7,
        Delivered = 8,
        Misdelivered = 9,
        PhaseChanged = 10,
        ShiftSummary = 11,
        RunResults = 12,
        PausedChanged = 13,
        Attack = 14,
        Blast = 15,
        EnemyDied = 16,
        LootDropped = 17,
        LootTaken = 18,
        LootGone = 19,
        RaidChanged = 20,
        PlayerDied = 21,
        PlayerRespawned = 22,
        PlayerParked = 23,
        BagDropped = 24,
        BagGone = 25,
        PlayerAway = 26,
        PlayerBack = 27,
        PerkPicked = 29,
        ShopOffer = 30,
        ShopBought = 31,
        ShopSold = 32,
        NodeHarvested = 33,
        NodesRegrown = 34,
        ConstructPlaced = 35,
        ConstructRemoved = 36,
        ConstructDamaged = 37,
        ConstructsCleared = 38,
        VehicleAdded = 39,
        VehicleMounted = 40,
        VehicleParked = 41,
        VehiclesCleared = 42,
        KitGiven = 43,
        WorldChanged = 44,
        BeltState = 45,
        BeltItemAdded = 46,
        BeltItemMoved = 47,
        BeltItemRemoved = 48,
        BeltChecksum = 49,
        BeltPushed = 50,
        ConstructConfigured = 51,
        SorterStatus = 52,
        InserterSwung = 53,
        PipeCapsule = 54,
        PipeCapsuleRemoved = 55,
        VehicleFuel = 56,
        VehicleRemoved = 57,
        Driver = 58,
        Ping = 59,
        MailWaiting = 60,
        TurretFired = 61,
        TurretOperated = 62,
        Ruin = 63,
        EnemyShot = 64,
        ConstructPushed = 65,
        PostOfficeDamaged = 66,
        Repaired = 67,
        CursedRaid = 68,
        MegaSighted = 69,
        LostParcel = 70,
        SlingshotFired = 71,
        Forecast = 72,
        RunEvent = 73,
        MailForecast = 74,
        BackpackChanged = 75,
        PerkDropped = 76,
        PerkDropGone = 77,
        PerkPickupRefused = 78,
        EnemyWindup = 79,
        PerkChoiceOffer = 80,
        WeaponFired = 81,
        Boomerang = 82,
        Boss = 83,
    }

    /// <summary>
    /// Wire format of reliable sim events: a type byte, then the event's own <see cref="SimEvent.Io"/> (design
    /// choice 205: each layout is stated once, for writing and reading). The audience is not sent: the server routes by it.
    /// </summary>
    public static class EventCodec
    {
        private static SimEvent? New(EventType type) => type switch
        {
            EventType.PlayerJoined => new PlayerJoinedEvent(),
            EventType.PlayerLeft => new PlayerLeftEvent(),
            EventType.ContainerState => new ContainerStateEvent(),
            EventType.ContainerDelta => new ContainerDeltaEvent(),
            EventType.ContainerClosed => new ContainerClosedEvent(),
            EventType.RequestResult => new RequestResultEvent(),
            EventType.MailSpawned => new MailSpawnedEvent(),
            EventType.Delivered => new DeliveredEvent(),
            EventType.Misdelivered => new MisdeliveredEvent(),
            EventType.PhaseChanged => new PhaseChangedEvent(),
            EventType.ShiftSummary => new ShiftSummaryEvent(),
            EventType.RunResults => new RunResultsEvent(),
            EventType.PausedChanged => new PausedChangedEvent(),
            EventType.Attack => new AttackEvent(),
            EventType.Blast => new BlastEvent(),
            EventType.EnemyDied => new EnemyDiedEvent(),
            EventType.LootDropped => new LootDroppedEvent(),
            EventType.LootTaken => new LootTakenEvent(),
            EventType.LootGone => new LootGoneEvent(),
            EventType.RaidChanged => new RaidChangedEvent(),
            EventType.PlayerDied => new PlayerDiedEvent(),
            EventType.PlayerRespawned => new PlayerRespawnedEvent(),
            EventType.PlayerParked => new PlayerParkedEvent(),
            EventType.BagDropped => new BagDroppedEvent(),
            EventType.BagGone => new BagGoneEvent(),
            EventType.PlayerAway => new PlayerAwayEvent(),
            EventType.PlayerBack => new PlayerBackEvent(),
            EventType.PerkPicked => new PerkPickedEvent(),
            EventType.ShopOffer => new ShopOfferEvent(),
            EventType.ShopBought => new ShopBoughtEvent(),
            EventType.ShopSold => new ShopSoldEvent(),
            EventType.NodeHarvested => new NodeHarvestedEvent(),
            EventType.NodesRegrown => new NodesRegrownEvent(),
            EventType.ConstructPlaced => new ConstructPlacedEvent(),
            EventType.ConstructRemoved => new ConstructRemovedEvent(),
            EventType.ConstructDamaged => new ConstructDamagedEvent(),
            EventType.ConstructsCleared => new ConstructsClearedEvent(),
            EventType.VehicleAdded => new VehicleAddedEvent(),
            EventType.VehicleMounted => new VehicleMountedEvent(),
            EventType.VehicleParked => new VehicleParkedEvent(),
            EventType.VehiclesCleared => new VehiclesClearedEvent(),
            EventType.KitGiven => new KitGivenEvent(),
            EventType.WorldChanged => new WorldChangedEvent(),
            EventType.BeltState => new BeltStateEvent(),
            EventType.BeltItemAdded => new BeltItemAddedEvent(),
            EventType.BeltItemMoved => new BeltItemMovedEvent(),
            EventType.BeltItemRemoved => new BeltItemRemovedEvent(),
            EventType.BeltChecksum => new BeltChecksumEvent(),
            EventType.BeltPushed => new BeltPushedEvent(),
            EventType.ConstructConfigured => new ConstructConfiguredEvent(),
            EventType.SorterStatus => new SorterStatusEvent(),
            EventType.InserterSwung => new InserterSwungEvent(),
            EventType.PipeCapsule => new PipeCapsuleEvent(),
            EventType.PipeCapsuleRemoved => new PipeCapsuleRemovedEvent(),
            EventType.VehicleFuel => new VehicleFuelEvent(),
            EventType.VehicleRemoved => new VehicleRemovedEvent(),
            EventType.Driver => new DriverEvent(),
            EventType.Ping => new PingEvent(),
            EventType.MailWaiting => new MailWaitingEvent(),
            EventType.TurretFired => new TurretFiredEvent(),
            EventType.TurretOperated => new TurretOperatedEvent(),
            EventType.Ruin => new RuinEvent(),
            EventType.EnemyShot => new EnemyShotEvent(),
            EventType.ConstructPushed => new ConstructPushedEvent(),
            EventType.PostOfficeDamaged => new PostOfficeDamagedEvent(),
            EventType.Repaired => new RepairedEvent(),
            EventType.CursedRaid => new CursedRaidEvent(),
            EventType.MegaSighted => new MegaSightedEvent(),
            EventType.LostParcel => new LostParcelEvent(),
            EventType.SlingshotFired => new SlingshotFiredEvent(),
            EventType.Forecast => new ForecastEvent(),
            EventType.RunEvent => new RunEventEvent(),
            EventType.MailForecast => new MailForecastEvent(),
            EventType.BackpackChanged => new BackpackChangedEvent(),
            EventType.PerkDropped => new PerkDroppedEvent(),
            EventType.PerkDropGone => new PerkDropGoneEvent(),
            EventType.PerkPickupRefused => new PerkPickupRefusedEvent(),
            EventType.EnemyWindup => new EnemyWindupEvent(),
            EventType.PerkChoiceOffer => new PerkChoiceOfferEvent(),
            EventType.WeaponFired => new WeaponFiredEvent(),
            EventType.Boomerang => new BoomerangEvent(),
            EventType.Boss => new BossEvent(),
            _ => null,
        };

        private static readonly Dictionary<System.Type, EventType> Types = TypesOf();

        private static Dictionary<System.Type, EventType> TypesOf()
        {
            var types = new Dictionary<System.Type, EventType>();
            for (int t = 0; t <= byte.MaxValue; t++)
                if (New((EventType)t) is { } ev) types[ev.GetType()] = (EventType)t;
            return types;
        }

        public static void Write(NetWriter w, SimEvent ev)
        {
            if (!Types.TryGetValue(ev.GetType(), out var type)) throw new System.ArgumentException($"no wire format for {ev.GetType().Name}");
            w.U8((byte)type);
            ev.Io(new NetIo(w));
        }

        public static SimEvent Read(NetReader r)
        {
            var type = (EventType)r.U8();
            var ev = New(type) ?? throw new NetFormatException($"unknown event type {(byte)type}");
            ev.Io(new NetIo(r));
            return ev;
        }

        public static readonly NetIo.Item<BeltItemInfo> BeltItem = (NetIo io, ref BeltItemInfo it) =>
            io.U32(ref it.MailId).U16(ref it.Kind).U32(ref it.AddressKey).U8(ref it.Unit).U8(ref it.Lane).F32(ref it.Pos);

        public static readonly NetIo.Item<LootItem> Loot = (NetIo io, ref LootItem i) => io.U16(ref i.Item).U8(ref i.Count);

        public static readonly NetIo.Item<WeaponRay> Ray = (NetIo io, ref WeaponRay r) => io.F32(ref r.ToX).F32(ref r.ToZ).E8(ref r.Hit);

        private static readonly NetIo.Item<PlayerResult> PlayerResultIo = (NetIo io, ref PlayerResult p) =>
            io.Id(ref p.Player).U16(ref p.Deliveries).U16(ref p.Misdeliveries).I32(ref p.Earned).I32(ref p.Xp).U16(ref p.Kills).U16(ref p.Built).I32(ref p.Damage);

        public static ShiftSummary Summary(NetIo io, ShiftSummary? s)
        {
            s ??= new ShiftSummary();
            io.U8(ref s.Shift).I32(ref s.Earned).I32(ref s.Quota).Bool(ref s.QuotaMet).I32(ref s.Bonus).Array8(ref s.DeliveriesByKind, NetIo.UShort);
            io.U16(ref s.Misdeliveries).U16(ref s.LateDeliveries).Id(ref s.Mvp).U16(ref s.MvpDeliveries)
                .Id(ref s.MvpDamage).U16(ref s.MvpDamageDealt).Id(ref s.MvpBuilt).U16(ref s.MvpBuiltCount).U16(ref s.ConstructsLost);
            byte wrong = (byte)s.MisdeliveredAt.Length;
            io.U8(ref wrong);
            if (io.Reading)
            {
                wrong = (byte)System.Math.Min((int)wrong, ShiftSummary.MaxMisdeliveredAt);
                s.MisdeliveredAt = new ushort[wrong];
                s.MisdeliveredCounts = new ushort[wrong];
            }
            for (int i = 0; i < wrong; i++) io.U16(ref s.MisdeliveredAt[i]).U16(ref s.MisdeliveredCounts[i]);
            return s;
        }

        public static RunResults Results(NetIo io, RunResults? s)
        {
            s ??= new RunResults();
            io.E8(ref s.Outcome).U8(ref s.ShiftsCompleted).U8(ref s.FirstShift).U8(ref s.LastShift).Bool(ref s.QuotaWaived)
                .I32(ref s.TotalEarned).I32(ref s.Score).I32(ref s.Deliveries).I32(ref s.Misdeliveries).I32(ref s.ConstructsLost)
                .Id(ref s.Winner)
                .List8(s.Players, PlayerResultIo);
            return s;
        }
    }
}
