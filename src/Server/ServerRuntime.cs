using System;
using System.Collections.Generic;
using System.Diagnostics;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Players;

namespace PerformativeMail.Server
{
    /// <summary>
    /// Owns the SimWorld and a transport (doc 07 §3): drains inputs and requests into the sim, runs
    /// the fixed 30 Hz tick, routes sim events and sends per-client snapshots. The same object serves
    /// a listen server (loopback) and a dedicated one.
    /// </summary>
    public sealed class ServerRuntime : IServerTransportHandler
    {
        /// <summary>Doc 06 §3: the global block rides every 6th snapshot (≈ 3.3 Hz at 20 Hz).</summary>
        private const int GlobalEverySnapshots = 6;
        /// <summary>
        /// Enemies ride every other snapshot: 10 Hz, one list every 3 ticks. Forty of them at 9
        /// bytes are then 29 kbps, inside the 40 kbps of doc 06 §8; clients interpolate.
        /// </summary>
        private const int EnemiesEverySnapshots = 2;
        private const int MaxCatchUpTicks = 5;
        private const int MaxNameLength = 24;

        private sealed class Client
        {
            public int Connection;
            public Player? Player;
            public int SnapshotCount;
            /// <summary>The wallet in the last global block sent to this client.</summary>
            public int WalletSent = int.MinValue;
            /// <summary>Sudden-death flag in the last global block sent to this client.</summary>
            public bool SuddenDeathSent;
            /// <summary>Perk choice flag in the last global block sent to this client.</summary>
            public bool PerkChoiceSent;
            /// <summary>The exit, its boss and the votes as last sent.</summary>
            public int ExitSent;
            /// <summary>Doc 06 §4.2: the newest snapshot it has decoded, and the newest with enemies in it (0: none).</summary>
            public uint AckTick, EnemyAckTick;
            public readonly List<SimEvent> Outbox = new List<SimEvent>();
            /// <summary>Payload bytes to it and from it (design choice 146: what doc 06 §4.2's budget counts).</summary>
            public readonly TrafficMeter Down, Up;
            public readonly uint ConnectedTick;
            public uint LeftTick;
            /// <summary>The server's <see cref="_ticksRun"/> when it last heard from it.</summary>
            public uint LastHeardTick;
            public Client(uint tick)
            {
                ConnectedTick = tick;
                Down = new TrafficMeter(tick);
                Up = new TrafficMeter(tick);
            }
            public string Name => Player?.Name ?? $"connection {Connection}";
            /// <summary>Doc 06 §4.1: the belt segments (by head tile) within this client's interest as of the last look.</summary>
            public bool[]? BeltInterest;
            /// <summary>Per-client pacing budget and deferred queue for bulk server-built constructs sent after the join window.</summary>
            public int ConstructBudget = ConstructBurstBytes;
            public readonly Queue<int> PendingConstructOrder = new Queue<int>();
            public readonly Dictionary<int, ConstructPlacedEvent> PendingConstructByTile = new Dictionary<int, ConstructPlacedEvent>();
        }

        public SimWorld World { get; }
        public uint ProtocolHash { get; private set; }
        /// <summary>
        /// After a hot reload of the content this server runs on (doc 07 §6): the sim reads its
        /// numbers again, and from now on only a client with the new content may join.
        /// </summary>
        public void ContentReloaded()
        {
            ProtocolHash = Protocol.Hash(World.Content);
            World.ContentReloaded();
        }

        public int ClientCount => _clients.Count;
        /// <summary>CPU time of the most recent tick, in milliseconds (sim step + replication).</summary>
        public double LastTickMs { get; private set; }
        public double MaxTickMs { get; private set; }
        /// <summary>Tick times after the warm-up: what the 2 ms budget of doc 12 is held against.</summary>
        public TickStats TickTimes { get; } = new TickStats();
        /// <summary>Ticks after the warm-up over the slow-tick line's 5 ms (only the first 40 get a line).</summary>
        public int SlowTicks { get; private set; }
        public Action<string>? Log;
        /// <summary>A benchmark's breakdown of every tick (tools/Bench); null in the game.</summary>
        public ServerTickProfile? Profile;

        private readonly IServerTransport _transport;
        private readonly Dictionary<int, Client> _clients = new Dictionary<int, Client>();
        private readonly List<Client> _clientList = new List<Client>();
        /// <summary>Who lost their connection and may still come back, for the log's last word on them.</summary>
        private readonly List<Player> _away = new List<Player>();
        /// <summary>Who has been here and gone, for the traffic report at the end of a run of the server.</summary>
        private readonly List<Client> _departed = new List<Client>();
        private readonly NetWriter _writer = new NetWriter(1024);
        private readonly SnapshotMsg _snapshot = new SnapshotMsg();
        private readonly Stopwatch _stopwatch = new Stopwatch();
        private double _accumulator;
        /// <summary>Ticks run, paused or not: how long a connection has been silent is counted in them.</summary>
        private uint _ticksRun;
        /// <summary>A client sends its inputs every tick; a second without a word from it is a dead connection.</summary>
        private const int SilentTicks = SimConstants.TickRate;

        /// <summary>A tick this slow after the warm-up is worth a log line (the first few only).</summary>
        private const double SlowTickMs = 5.0;
        private const int MaxSlowTicksLogged = 40;
        private int _slowTicksLogged;
        private TimeSpan _gcPauseAtLastSlowTick;

        public ServerRuntime(ContentDb content, SimSettings settings, IServerTransport transport)
        {
            World = new SimWorld(content, settings);
            _lookedAtMap = World.Map;
            ProtocolHash = Protocol.Hash(content);
            _transport = transport;
        }

        /// <summary>Real-time driver: runs as many fixed ticks as the elapsed time covers.</summary>
        public void Update(double deltaSeconds)
        {
            _accumulator += deltaSeconds;
            int ticks = 0;
            while (_accumulator >= SimConstants.TickDt)
            {
                _accumulator -= SimConstants.TickDt;
                if (ticks++ < MaxCatchUpTicks) Tick();
            }
        }

        /// <summary>One server tick: network in → sim step → events and snapshots out.</summary>
        public void Tick()
        {
            _ticksRun++;
            _stopwatch.Restart();
            Profile?.Begin();
            _transport.Poll(this);
            Profile?.Mark(ServerTickProfile.Part.Poll);
            double polled = _stopwatch.Elapsed.TotalMilliseconds;
            // Before the step: a segment come within a client's interest goes out whole ahead of this tick's moves and checksums of it.
            if ((World.Tick + 1) % InterestEveryTicks == 0) UpdateBeltInterest();
            World.Step();
            double stepped = _stopwatch.Elapsed.TotalMilliseconds;
            if (_away.Count > 0) LogWhoDidNotComeBack();
            Profile?.Mark(ServerTickProfile.Part.Step);
            // A new map (Lobby world switch) or full construct wipe resets belt interest and compile/clear tracking
            // before any newly-compiled belts are inspected (even if the new map is larger or reuses head tiles).
            bool mapChanged = !ReferenceEquals(World.Map, _lookedAtMap);
            if (mapChanged || World.Constructs.Clears != _lookedAtClears)
            {
                foreach (var c in _clientList)
                {
                    if (mapChanged) c.BeltInterest = null;
                    else if (c.BeltInterest != null) Array.Clear(c.BeltInterest, 0, c.BeltInterest.Length);
                    c.PendingConstructOrder.Clear();
                    c.PendingConstructByTile.Clear();
                }
                if (mapChanged)
                {
                    _lookedAtMap = World.Map;
                    _lookedAtCompiles = -1;
                    _beltBoxesCompile = -1;
                    _beltBoxesCount = -1;
                    _beltBoxes.Clear();
                }
                _lookedAtClears = World.Constructs.Clears;
            }
            // Compiled again this tick: the new segments' heads are looked at before their events go (their whole
            // state is among them already: a compile sends every changed segment).
            if (World.Belts.Compiles != _lookedAtCompiles)
            {
                int bulkConstructBytes = BulkConstructBytes(World.Events);
                foreach (var c in _clientList)
                {
                    if (c.Player == null) continue;
                    int available = Math.Min(ConstructBurstBytes, c.ConstructBudget + ConstructBytesPerTick);
                    bool deferring = c.PendingConstructByTile.Count > 0 || (IsPostJoin(c) && bulkConstructBytes > available);
                    LookAtBelts(c, BeltLook.Compiled, allowNew: !deferring);
                }
                _lookedAtCompiles = World.Belts.Compiles;
            }
            RouteEvents();
            Profile?.Mark(ServerTickProfile.Part.Events);
            // 20 Hz from a 30 Hz tick: two ticks out of three (doc 06 §3 "alternates 1/2 tick gaps").
            // A paused world has nothing new to show; the pause itself travels as a reliable event.
            if (!World.Paused && World.Tick % 3 != 0) SendSnapshots();
            Profile?.End();
            LastTickMs = _stopwatch.Elapsed.TotalMilliseconds;
            if (LastTickMs > MaxTickMs) MaxTickMs = LastTickMs;
            TickTimes.Add(LastTickMs);
            if (LastTickMs > SlowTickMs && TickTimes.Count > 0) SlowTicks++;
            if (LastTickMs > SlowTickMs && TickTimes.Count > 0 && _slowTicksLogged < MaxSlowTicksLogged)
            {
                // Where the time went, and how much of it the collector took: enough to tell the game's cost from the machine's.
                double gcMs = (GC.GetTotalPauseDuration() - _gcPauseAtLastSlowTick).TotalMilliseconds;
                _slowTicksLogged++;
                Log?.Invoke(FormattableString.Invariant($"slow tick {World.Tick}: {LastTickMs:0.0} ms = network in {polled:0.0} + sim {stepped - polled:0.0} + out {LastTickMs - stepped:0.0}")
                    + FormattableString.Invariant($" ({World.Run.Phase}, {_clients.Count} clients, GC pauses since the last slow tick {gcMs:0.0} ms)"));
            }
            if (LastTickMs > SlowTickMs) _gcPauseAtLastSlowTick = GC.GetTotalPauseDuration();
        }

        // --- transport callbacks ----------------------------------------------------------------

        public void OnClientConnected(int connectionId)
        {
            var client = new Client(World.Tick) { Connection = connectionId };
            _clients[connectionId] = client;
            _clientList.Add(client);
        }

        public void OnClientDisconnected(int connectionId)
        {
            if (!_clients.TryGetValue(connectionId, out var client)) return;
            _clients.Remove(connectionId);
            _clientList.Remove(client);
            Depart(client);
            if (client.Player == null) return;
            // Doc 06 §6: out of a run under way nobody drops for good at once.
            if (World.Disconnect(client.Player.Id))
            {
                double seconds = SimConstants.TicksToSeconds((long)client.Player.AwayUntilTick - World.Tick);
                Log?.Invoke(FormattableString.Invariant($"{client.Player.Name} lost the connection: {seconds:0} s to come back as {client.Player.Id}"));
                if (!_away.Contains(client.Player)) _away.Add(client.Player);
            }
            else Log?.Invoke($"{client.Player.Name} left");
        }

        private void LogWhoDidNotComeBack()
        {
            for (int i = _away.Count - 1; i >= 0; i--)
            {
                var p = _away[i];
                bool gone = World.GetPlayer(p.Id) != p;
                if (!gone && p.Away) continue;
                _away.RemoveAt(i);
                if (gone) Log?.Invoke($"{p.Name} did not come back");
            }
        }

        public void OnClientData(int connectionId, NetChannel channel, byte[] data)
        {
            if (!_clients.TryGetValue(connectionId, out var client)) return;
            client.Up.Add(data.Length, World.Tick);
            client.LastHeardTick = _ticksRun;
            try
            {
                var r = new NetReader(data);
                var type = (MsgType)r.U8();
                switch (type)
                {
                    case MsgType.Hello:
                        HandleHello(client, HelloMsg.Read(r));
                        break;
                    case MsgType.Inputs:
                        if (client.Player == null) break;
                        var inputs = InputsMsg.Read(r);
                        // Acks ride the unreliable channel: the newest said counts; one from before is old news.
                        uint ack = SnapshotDelta.Expand(inputs.Ack, World.Tick), enemyAck = SnapshotDelta.Expand(inputs.EnemyAck, World.Tick);
                        if (ack > client.AckTick) client.AckTick = ack;
                        if (enemyAck > client.EnemyAckTick) client.EnemyAckTick = enemyAck;
                        foreach (var input in inputs.Inputs) World.QueueInput(client.Player.Id, input);
                        break;
                    case MsgType.Request:
                        if (client.Player == null || channel == NetChannel.Unreliable) break;
                        World.Submit(client.Player.Id, RequestMsg.Read(r));
                        break;
                    default:
                        throw new NetFormatException($"unexpected message type {(byte)type}");
                }
            }
            catch (NetFormatException e)
            {
                // A malformed packet is dropped; it never reaches the sim.
                Log?.Invoke($"dropped bad packet from connection {connectionId}: {e.Message}");
            }
        }

        private void HandleHello(Client client, HelloMsg hello)
        {
            if (client.Player != null) return;
            if (hello.ProtocolHash != ProtocolHash) { Reject(client, RejectReason.ProtocolMismatch); return; }
            string name = hello.Name.Trim();
            if (name.Length == 0) { Reject(client, RejectReason.BadHello); return; }
            if (name.Length > MaxNameLength) name = name.Substring(0, MaxNameLength);
            // Somebody who lost their connection in this run is let back into any phase of it (doc 06 §6).
            var player = World.FindAway(hello.Account);
            // The rejoin race (design choice 203): a quick relaunch knocks before the server has noticed its old
            // connection is dead. Where the join would be refused, the seat of that account takes the new connection.
            if (player == null && !World.AcceptsPlayers && !World.Paused && hello.Account != 0)
            {
                foreach (var old in _clientList)
                {
                    // A connection still talking is somebody playing (a twin of the account is still turned away).
                    if (old == client || old.Player?.Account != hello.Account || _ticksRun - old.LastHeardTick < SilentTicks) continue;
                    Log?.Invoke($"{old.Player.Name} came back before the old connection was seen to drop: it is let go");
                    _transport.Disconnect(old.Connection);
                    OnClientDisconnected(old.Connection);
                    break;
                }
                player = World.FindAway(hello.Account);
            }
            bool back = player != null;
            if (player != null) World.Reconnect(player);
            else
            {
                if (!World.AcceptsPlayers) { Reject(client, RejectReason.RunInProgress); return; }
                player = World.AddPlayer(name, hello.Account);
                if (player == null) { Reject(client, RejectReason.ServerFull); return; }
            }
            client.Player = player;
            // Before the Welcome, so its containers and global state already show what was asked.
            World.SetPlaytest(player, hello.Playtest, hello.StartShift, (int)Math.Min(hello.StartWallet, (uint)PlaytestMask.MaxWallet));
            World.SetRank(player, hello.Rank);

            var welcome = new WelcomeMsg
            {
                PlayerId = player.Id,
                Tick = World.Tick,
                Seed = World.Settings.Seed,
                MapId = World.Map.Id,
                MapHash = World.Map.MapHash,
                IntakeContainerId = World.Intake.Id,
                RaidTick = World.RaidTick,
                RespawnTick = player.Dead ? player.RespawnTick : 0,
                ProtectedUntilTick = World.Protected(player) ? player.ProtectedUntilTick : 0,
                Global = World.GetGlobalState(),
                Hotbar = player.Hotbar.Snapshot(),
                Inventory = player.Inventory.Snapshot(),
                HasBackpack = player.HasBackpack,
                Backpack = player.Backpack.Snapshot(),
            };
            foreach (var chest in World.MapChests) welcome.ChestContainerIds.Add(chest.Id);
            foreach (var bag in World.Bags)
                welcome.Bags.Add(new BagInfo { ContainerId = bag.Id, Owner = bag.Owner, X = bag.X, Z = bag.Z, DespawnTick = bag.DespawnTick });
            foreach (var bundle in World.Loot)
            {
                var loot = new LootDroppedEvent
                {
                    LootId = bundle.Id, X = bundle.X, Z = bundle.Z, EnemyKind = bundle.EnemyKind, Mega = bundle.Mega,
                    Coins = (ushort)Math.Min(ushort.MaxValue, bundle.Coins),
                };
                loot.Items.AddRange(bundle.Items);
                welcome.Loot.Add(loot);
            }
            foreach (var p in World.Players)
                welcome.Players.Add(new PlayerInfo { Id = p.Id, Name = p.Name, Slot = p.Slot });
            foreach (var perk in World.TeamPerks) welcome.Perks.Add(new PerkInfo { Perk = perk.Index });
            foreach (var p in World.Players)
                foreach (var perk in p.Perks) welcome.Perks.Add(new PerkInfo { Holder = p.Id, Perk = perk.Index });
            foreach (var drop in World.PerkDrops)
                welcome.PerkDrops.Add(new PerkDroppedEvent
                {
                    DropId = drop.Id,
                    Perk = drop.IsChoice ? PerkDroppedEvent.NoPerk : drop.Perk!.Index,
                    Rarity = drop.Rarity,
                    X = drop.X,
                    Z = drop.Z,
                    EnemyKind = drop.EnemyKind,
                    Mega = drop.Mega,
                    DespawnTick = drop.DespawnTick,
                });
            foreach (var entry in World.ShopSpecials) welcome.ShopSpecials.Add(entry.Index);
            foreach (var entry in World.ShopOwned) welcome.ShopOwned.Add(entry.Index);
            for (int i = 0; i < World.Nodes.Count; i++)
                if (World.Nodes.Touched(i)) welcome.Nodes.Add(new NodeInfo { Node = (ushort)i, HitsLeft = (byte)World.Nodes.HitsLeft(i) });
            foreach (var built in World.Constructs.All)
            {
                welcome.Constructs.Add(new ConstructInfo
                {
                    Building = built.Def.Index, X = (ushort)built.Tx, Y = (ushort)built.Tz, Rotation = built.Rotation,
                    Hp = (ushort)built.Hp, ContainerId = built.ContainerId,
                    Filters = built.Filters.Length > 0 ? new List<ushort>(System.Linq.Enumerable.Select(built.Filters, f => f.Encode())) : null,
                });
            }
            // The ruins (doc 05 §5) go as constructs of 0 HP.
            foreach (var ruin in World.Constructs.Ruins)
                welcome.Constructs.Add(new ConstructInfo { Building = ruin.Def.Index, X = (ushort)ruin.Tx, Y = (ushort)ruin.Tz, Rotation = ruin.Rotation, Hp = 0 });
            foreach (var v in World.Vehicles)
            {
                welcome.Vehicles.Add(new VehicleInfo
                {
                    Id = v.Id, Def = v.Def.Index, X = v.X, Z = v.Z, Heading = v.Heading, CargoContainer = v.Cargo.Id, Rider = v.Rider,
                });
            }
            client.PerkChoiceSent = welcome.Global.PerkChoice;
            client.ExitSent = ExitKey(welcome.Global);
            _writer.Reset();
            welcome.Write(_writer);
            Send(client, NetChannel.Bulk);
            // What of the belts is in their interest is known before the segments go out whole: only those go (doc 06 §4.1).
            LookAtBelts(client, BeltLook.Join);
            World.SendBeltStates(player.Id);
            World.SendPipeStates(player.Id);
            World.SendVehicleFuel(player.Id);
            World.SendDrivers(player.Id);
            World.SendMailForecast(player.Id);
            World.SendMailWaiting(player.Id);
            Log?.Invoke(back ? $"{player.Name} is back as {player.Id}{PlaytestNote(player)}" : $"{name} joined as {player.Id}{PlaytestNote(player)}");
        }

        /// <summary>What the server granted of a Hello's playtest wishes, for the log; empty for a player without any.</summary>
        private static string PlaytestNote(Player player)
        {
            if (player.Playtest == PlaytestFlags.None && player.PlaytestShift == 0 && player.PlaytestWallet == 0) return "";
            string shift = player.PlaytestShift == 0 ? "" : $"shift {player.PlaytestShift}";
            if (player.PlaytestWallet != 0) shift += $"{(shift.Length > 0 ? ", " : "")}wallet {player.PlaytestWallet} g";
            string flags = player.Playtest == PlaytestFlags.None ? "" : player.Playtest.ToString();
            return $" (playtest: {flags}{(flags.Length > 0 && shift.Length > 0 ? ", " : "")}{shift})";
        }

        private void Reject(Client client, RejectReason reason)
        {
            _writer.Reset();
            RejectMsg.Write(_writer, reason);
            Send(client, NetChannel.Reliable);
            _transport.Disconnect(client.Connection);
            _clients.Remove(client.Connection);
            _clientList.Remove(client);
            Depart(client);
            Log?.Invoke($"rejected connection {client.Connection}: {reason}");
        }

        /// <summary>What <see cref="_writer"/> holds goes to the client, counted.</summary>
        private void Send(Client client, NetChannel channel)
        {
            byte[] data = _writer.ToArray();
            client.Down.Add(data.Length, World.Tick);
            Profile?.CountClient(client.Connection, data.Length);
            _transport.Send(client.Connection, channel, data);
        }

        private void Depart(Client client)
        {
            client.LeftTick = World.Tick;
            // A refused knock (the ENet warm-up, a wrong hash) said nothing worth a line of the report.
            if (client.Player != null) _departed.Add(client);
        }

        /// <summary>Connections with a player now and before (who left), with their traffic: the bandwidth report of a server's run.</summary>
        public List<ClientTraffic> TrafficReport()
        {
            var report = new List<ClientTraffic>(_departed.Count + _clientList.Count);
            foreach (var c in _departed) report.Add(Traffic(c, c.LeftTick));
            foreach (var c in _clientList) if (c.Player != null) report.Add(Traffic(c, World.Tick));
            return report;
        }

        /// <summary>The traffic of the clients here now with a player, in the order they connected.</summary>
        public List<ClientTraffic> CurrentTraffic()
        {
            var report = new List<ClientTraffic>(_clientList.Count);
            foreach (var c in _clientList) if (c.Player != null) report.Add(Traffic(c, World.Tick));
            return report;
        }

        /// <summary>Clients that said Hello and were let in, here now.</summary>
        public int PlayerCount
        {
            get
            {
                int n = 0;
                foreach (var c in _clientList) if (c.Player != null) n++;
                return n;
            }
        }

        private static ClientTraffic Traffic(Client c, uint until) => new ClientTraffic(
            c.Connection, c.Name, c.Down.Bytes, c.Up.Bytes, c.Down.BusiestSecond, c.Up.BusiestSecond, until > c.ConnectedTick ? until - c.ConnectedTick : 0, c.Down.JoinBytes);

        // --- replication ------------------------------------------------------------------------

        // --- belt interest (doc 06 §4.1) -------------------------------------------------------------

        /// <summary>Doc 06 §4.1: "entities within 150 m of its player"; "interest updates are evaluated every 0.5 s per client".</summary>
        public const float InterestMetres = 150f;
        private const int InterestEveryTicks = 15;
        /// <summary>
        /// Letters of segments come within a client's interest sent whole at one look, at most (design choice 200):
        /// walking into a factory sends its rings over a few looks, the nearest first, not ~10 KB in one second.
        /// At least one segment goes each look; the rest stay out of interest (none of their events go) until a
        /// later look sends them.
        /// </summary>
        private const int BeltEnterItemsPerLook = 64;
        /// <summary>
        /// Wire size of <see cref="ConstructPlacedEvent"/> and the post-join pacing budget for bulk server-built
        /// constructs (e.g. a factory raised in Generating or on run restart): a small burst (45 constructs) goes
        /// at once so debug worlds and normal edits see no delay; larger batches stream at 6 constructs/tick (~24.5 kbps)
        /// and hold belt interest entry until the layout finishes streaming.
        /// </summary>
        private const int ConstructEventBytes = 17;
        private const int ConstructBurstBytes = 45 * ConstructEventBytes;
        private const int ConstructBytesPerTick = 6 * ConstructEventBytes;

        private enum BeltLook
        {
            /// <summary>Every half second: a segment come within interest goes whole, within <see cref="BeltEnterItemsPerLook"/>.</summary>
            Enter,
            /// <summary>The join: every segment within it goes whole right after (<see cref="SimWorld.SendBeltStates"/>).</summary>
            Join,
            /// <summary>After a compile: only a changed segment (its whole state is among the compile's events) comes in.</summary>
            Compiled,
        }
        /// <summary>Each segment's ground box, kept until the belts are compiled again.</summary>
        private readonly List<(int Head, float X0, float Z0, float X1, float Z1)> _beltBoxes = new List<(int, float, float, float, float)>();
        private int _beltBoxesCompile = -1;
        private int _beltBoxesCount = -1;
        private int _lookedAtCompiles = -1;
        private int _lookedAtClears;
        private Sim.World.WorldMap? _lookedAtMap;

        private bool IsPostJoin(Client c) => World.Tick - c.ConnectedTick >= TrafficMeter.JoinTicks;

        private void UpdateBeltInterest()
        {
            foreach (var c in _clientList)
                if (c.Player != null && c.PendingConstructByTile.Count == 0) LookAtBelts(c, BeltLook.Enter);
        }

        /// <summary>
        /// Which segments have a part within 150 m of the client's carrier: their events go to it, the rest's do
        /// not. A segment that has come within it is sent whole (doc 06 §4.1 "entering interest triggers a
        /// LaneState full send"); one gone out of it is left as the client last saw it, and it is drawn far
        /// (doc 07 §5) long before it is out. Only what goes over the wire changes; the client's belts work as before.
        /// </summary>
        private void LookAtBelts(Client c, BeltLook look, bool allowNew = true)
        {
            var belts = World.Belts;
            var map = World.Map;
            if (c.Player == null) return;
            int tileCount = map.Cols * map.Rows;
            if (c.BeltInterest == null || c.BeltInterest.Length != tileCount) c.BeltInterest = new bool[tileCount];
            if (_beltBoxesCompile != belts.Compiles || _beltBoxesCount != belts.Segments.Count)
            {
                _beltBoxesCompile = belts.Compiles;
                _beltBoxesCount = belts.Segments.Count;
                _beltBoxes.Clear();
                foreach (var seg in belts.Segments)
                {
                    float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
                    foreach (int t in seg.Tiles)
                    {
                        float x = t % map.Cols * SimConstants.TileSize, z = t / map.Cols * SimConstants.TileSize;
                        x0 = Math.Min(x0, x); z0 = Math.Min(z0, z);
                        x1 = Math.Max(x1, x + SimConstants.TileSize); z1 = Math.Max(z1, z + SimConstants.TileSize);
                    }
                    _beltBoxes.Add((seg.Head, x0, z0, x1, z1));
                }
            }
            float px = c.Player.Move.X, pz = c.Player.Move.Z;
            _entering.Clear();
            for (int i = 0; i < _beltBoxes.Count; i++)
            {
                var (head, x0, z0, x1, z1) = _beltBoxes[i];
                float dx = Math.Max(0f, Math.Max(x0 - px, px - x1)), dz = Math.Max(0f, Math.Max(z0 - pz, pz - z1));
                float d2 = dx * dx + dz * dz;
                bool inside = d2 <= InterestMetres * InterestMetres;
                if (inside && !c.BeltInterest[head])
                {
                    if (look == BeltLook.Compiled)
                    {
                        if (allowNew && belts.Segments[i].ChangedIn > _lookedAtCompiles)
                        {
                            if (IsPostJoin(c)) { _entering.Add((d2, i)); inside = false; }
                        }
                        else inside = false;
                    }
                    // Sent below, the nearest first, as many as the budget takes.
                    else if (look == BeltLook.Enter) { _entering.Add((d2, i)); inside = false; }
                }
                c.BeltInterest[head] = inside;
            }
            if (_entering.Count == 0) return;
            _entering.Sort(NearerFirst);
            int budget = BeltEnterItemsPerLook;
            foreach (var (_, i) in _entering)
            {
                if (budget <= 0) break;
                var seg = belts.Segments[i];
                budget -= Math.Max(1, seg.Items.Count);
                if (look == BeltLook.Enter) World.SendBeltState(seg, c.Player.Id);
                c.BeltInterest[seg.Head] = true;
            }
        }

        private readonly List<(float D2, int Segment)> _entering = new List<(float, int)>();
        private static readonly Comparison<(float D2, int Segment)> NearerFirst = (a, b) => a.D2 != b.D2 ? a.D2.CompareTo(b.D2) : a.Segment.CompareTo(b.Segment);

        /// <summary>Whether a belt event is for this client: a segment's (by its head) only while it is within the client's interest.</summary>
        private static bool BeltEventFor(Client c, SimEvent ev, int cols)
        {
            var interest = c.BeltInterest;
            if (interest == null) return true;
            bool In(int x, int y)
            {
                int idx = y * cols + x;
                return (uint)idx < (uint)interest.Length && interest[idx];
            }
            switch (ev)
            {
                case BeltChecksumEvent e: return In(e.X, e.Y);
                case BeltItemAddedEvent e: return In(e.X, e.Y);
                case BeltStateEvent e: return In(e.X, e.Y);
                // Out of one segment and into another: for whoever sees either, so neither's picture is left wrong.
                case BeltItemMovedEvent e: return In(e.X, e.Y) || In(e.FromX, e.FromY);
                default: return true;
            }
        }

        private static bool IsDeferrableConstruct(SimEvent ev) =>
            ev is ConstructPlacedEvent e && e.Player.IsNone && e.ContainerId == 0;

        private static int BulkConstructBytes(List<SimEvent> events)
        {
            int bytes = 0;
            foreach (var ev in events)
                if (IsDeferrableConstruct(ev)) bytes += ConstructEventBytes;
            return bytes;
        }

        private static void FlushPendingConstruct(Client c, int key)
        {
            if (c.PendingConstructByTile.Remove(key, out var placed)) c.Outbox.Add(placed);
        }

        private void RouteEventToClient(Client c, SimEvent ev, int cols)
        {
            switch (ev)
            {
                case ConstructsClearedEvent:
                case WorldChangedEvent:
                    c.PendingConstructOrder.Clear();
                    c.PendingConstructByTile.Clear();
                    c.Outbox.Add(ev);
                    break;
                case ConstructPlacedEvent e:
                {
                    int key = e.Y * cols + e.X;
                    if (IsDeferrableConstruct(ev) && IsPostJoin(c))
                    {
                        if (c.PendingConstructByTile.Count == 0 && c.ConstructBudget >= ConstructEventBytes)
                        {
                            c.Outbox.Add(e);
                            c.ConstructBudget -= ConstructEventBytes;
                        }
                        else
                        {
                            if (!c.PendingConstructByTile.ContainsKey(key)) c.PendingConstructOrder.Enqueue(key);
                            c.PendingConstructByTile[key] = e;
                        }
                    }
                    else
                    {
                        c.PendingConstructByTile.Remove(key);
                        c.Outbox.Add(e);
                    }
                    break;
                }
                case ConstructRemovedEvent e:
                    if (!c.PendingConstructByTile.Remove(e.Y * cols + e.X)) c.Outbox.Add(e);
                    break;
                case ConstructDamagedEvent e:
                {
                    int key = e.Y * cols + e.X;
                    if (c.PendingConstructByTile.TryGetValue(key, out var pending))
                    {
                        c.PendingConstructByTile[key] = new ConstructPlacedEvent
                        {
                            Player = pending.Player, Building = pending.Building, X = pending.X, Y = pending.Y,
                            Rotation = pending.Rotation, Hp = e.Hp, ContainerId = pending.ContainerId,
                        };
                    }
                    else c.Outbox.Add(e);
                    break;
                }
                case ConstructConfiguredEvent e:
                    FlushPendingConstruct(c, e.Y * cols + e.X);
                    c.Outbox.Add(e);
                    break;
                case ConstructPushedEvent e:
                    FlushPendingConstruct(c, e.FromY * cols + e.FromX);
                    c.Outbox.Add(e);
                    break;
                default:
                    c.Outbox.Add(ev);
                    break;
            }
        }

        private void RouteEvents()
        {
            var events = World.Events;
            int cols = World.Map.Cols;
            foreach (var c in _clientList)
                if (c.Player != null) c.ConstructBudget = Math.Min(ConstructBurstBytes, c.ConstructBudget + ConstructBytesPerTick);
            if (events.Count > 0)
            {
                foreach (var ev in events)
                {
                    foreach (var c in _clientList)
                    {
                        if (c.Player == null) continue;
                        if ((ev.Audience.IsNone || ev.Audience == c.Player.Id) && BeltEventFor(c, ev, cols))
                            RouteEventToClient(c, ev, cols);
                    }
                }
                events.Clear();
            }
            foreach (var c in _clientList)
            {
                if (c.Player == null) continue;
                while (c.PendingConstructOrder.Count > 0 && c.ConstructBudget >= ConstructEventBytes)
                {
                    int key = c.PendingConstructOrder.Dequeue();
                    if (!c.PendingConstructByTile.Remove(key, out var placed)) continue;
                    c.Outbox.Add(placed);
                    c.ConstructBudget -= ConstructEventBytes;
                }
                if (c.PendingConstructByTile.Count == 0) c.PendingConstructOrder.Clear();
                if (c.Outbox.Count == 0) continue;
                _writer.Reset();
                EventsMsg.Write(_writer, c.Outbox);
                Profile?.CountEvents(c.Outbox);
                Send(c, NetChannel.Reliable);
                c.Outbox.Clear();
            }
        }

        /// <summary>Doc 06 §4.2: what was sent at each of the last snapshots' ticks.</summary>
        private readonly Dictionary<uint, (Dictionary<uint, PlayerQ> Players, Dictionary<ushort, EnemyQ> Enemies)> _sent =
            new Dictionary<uint, (Dictionary<uint, PlayerQ>, Dictionary<ushort, EnemyQ>)>();
        private readonly Queue<uint> _sentTicks = new Queue<uint>();
        private readonly Stack<Dictionary<uint, PlayerQ>> _freePlayers = new Stack<Dictionary<uint, PlayerQ>>();
        private readonly Stack<Dictionary<ushort, EnemyQ>> _freeEnemies = new Stack<Dictionary<ushort, EnemyQ>>();

        private void Free((Dictionary<uint, PlayerQ> Players, Dictionary<ushort, EnemyQ> Enemies) sent)
        {
            sent.Players.Clear();
            sent.Enemies.Clear();
            _freePlayers.Push(sent.Players);
            _freeEnemies.Push(sent.Enemies);
        }

        private static int ExitKey(in GlobalState g) => (int)g.Exit | g.VotesLeave << 2 | g.VotesStay << 7 | g.Boss << 12;

        /// <summary>A tick's sent lists, if still kept and nameable on the wire (its low 16 bits are not 0, which says none).</summary>
        private bool Baseline(uint tick, out (Dictionary<uint, PlayerQ> Players, Dictionary<ushort, EnemyQ> Enemies) sent)
        {
            sent = default;
            return tick != 0 && (ushort)tick != 0 && _sent.TryGetValue(tick, out sent);
        }

        private void SendSnapshots()
        {
            if (_clientList.Count == 0) return;
            // Interest management stub (M0): every player is global, so the player list is shared.
            _snapshot.Players.Clear();
            foreach (var p in World.Players)
            {
                _snapshot.Players.Add(new PlayerSnap
                {
                    Id = p.Id, X = p.Move.X, Y = p.Move.Y, Z = p.Move.Z, Yaw = p.Move.Yaw, HeldSlot = p.HeldSlot, HeldTool = World.HeldTool(p), Ready = p.Ready,
                    Hp = p.HpByte, Protected = World.Protected(p), Away = p.Away,
                    Ride = p.Move.Ride, Heading = Sim.Vehicles.Vehicle.YawOf(p.Move.HeadX, p.Move.HeadZ, 0f), Kit = p.Kit?.Index ?? 0, Look = p.Look,
                });
            }
            _snapshot.Enemies.Clear();
            foreach (var e in World.Enemies)
            {
                _snapshot.Enemies.Add(new EnemySnap
                {
                    Id = (ushort)e.Id.Counter, Kind = e.Def.Index, Mega = e.Mega, State = e.State, X = e.X, Z = e.Z, Yaw = e.Yaw, Hp = e.HpByte,
                });
            }
            _snapshot.NpcVehicles.Clear();
            foreach (var v in World.Vehicles)
                if (v.NpcDriving) _snapshot.NpcVehicles.Add((v.Id.Value, v.X, v.Z, v.Heading));
            _snapshot.Tick = World.Tick;
            var global = World.GetGlobalState();
            // What every client is sent this tick, as the wire has it: the baselines of later snapshots.
            // The ring's dictionaries are used again once they fall off its end: a snapshot builds none.
            var sentPlayers = _freePlayers.Count > 0 ? _freePlayers.Pop() : new Dictionary<uint, PlayerQ>(_snapshot.Players.Count);
            foreach (var p in _snapshot.Players) { var q = SnapshotMsg.Quantise(p); sentPlayers[q.Id] = q; }
            var sentEnemies = _freeEnemies.Count > 0 ? _freeEnemies.Pop() : new Dictionary<ushort, EnemyQ>(_snapshot.Enemies.Count);
            foreach (var e in _snapshot.Enemies) { var q = SnapshotMsg.Quantise(e); sentEnemies[q.Id] = q; }
            if (!_sent.ContainsKey(World.Tick)) _sentTicks.Enqueue(World.Tick);
            else Free(_sent[World.Tick]);
            _sent[World.Tick] = (sentPlayers, sentEnemies);
            while (_sentTicks.Count > SnapshotDelta.RingLength)
            {
                uint old = _sentTicks.Dequeue();
                if (_sent.Remove(old, out var gone)) Free(gone);
            }
            Profile?.Mark(ServerTickProfile.Part.SnapshotBuild);

            foreach (var c in _clientList)
            {
                var player = c.Player;
                if (player == null) continue;
                _snapshot.AckSeq = player.LastProcessedSeq;
                _snapshot.HasOwn = true;
                _snapshot.Own = player.Move;
                _snapshot.OwnSpeedMult = player.SpeedMult;
                _snapshot.OwnHp = player.Hp;
                _snapshot.HasEnemies = c.SnapshotCount % EnemiesEverySnapshots == 0;
                // Money spent or taken at the shop's counter, FFA sudden death, and Lobby Perk choice toggle are on clients at once, not a third of a second later.
                _snapshot.HasGlobal = c.SnapshotCount++ % GlobalEverySnapshots == 0 || global.Wallet != c.WalletSent || global.SuddenDeath != c.SuddenDeathSent || global.PerkChoice != c.PerkChoiceSent || ExitKey(global) != c.ExitSent;
                _snapshot.Global = global;
                if (_snapshot.HasGlobal)
                {
                    c.WalletSent = global.Wallet;
                    c.SuddenDeathSent = global.SuddenDeath;
                    c.PerkChoiceSent = global.PerkChoice;
                    c.ExitSent = ExitKey(global);
                }
                // Delta-coded against what it says it has (doc 06 §4.2), whole while it has nothing we still keep.
                _snapshot.PlayerBase = Baseline(c.AckTick, out var pb) ? pb.Players : null;
                _snapshot.PlayerBaseTick = _snapshot.PlayerBase != null ? c.AckTick : 0;
                _snapshot.EnemyBase = Baseline(c.EnemyAckTick, out var eb) ? eb.Enemies : null;
                _snapshot.EnemyBaseTick = _snapshot.EnemyBase != null ? c.EnemyAckTick : 0;
                _writer.Reset();
                _snapshot.Write(_writer);
                Profile?.Mark(ServerTickProfile.Part.SnapshotEncode);
                Profile?.CountSnapshot(_writer.Length);
                Send(c, NetChannel.Unreliable);
                Profile?.Mark(ServerTickProfile.Part.SnapshotSend);
            }
        }
    }
}
