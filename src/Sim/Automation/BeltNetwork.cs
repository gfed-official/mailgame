using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim.Automation
{
    /// <summary>One piece of mail riding a belt (doc 04 §2.1).</summary>
    public struct BeltItem
    {
        public MailItem Mail;
        /// <summary>Metres of its front from the segment's start.</summary>
        public float Pos;
        /// <summary><see cref="BeltNetwork.LaneLeft"/>, <see cref="BeltNetwork.LaneRight"/> or <see cref="BeltNetwork.LaneBoth"/> (Cargo).</summary>
        public byte Lane;
        /// <summary>Metres of lane it takes behind its front (the kind's beltLength).</summary>
        public float Length;
    }

    public enum BeltEndKind : byte
    {
        /// <summary>Nothing takes what comes: it waits at the end, and the line backs up.</summary>
        None,
        /// <summary>The head of another segment (or its own, round a loop).</summary>
        Belt,
        /// <summary>A mailbox: what it accepts goes in at its insert rate.</summary>
        Mailbox,
        /// <summary>A splitter (doc 04 §2.3): to the first of its outputs with room, round-robin.</summary>
        Split,
        /// <summary>An Address Sorter's input (doc 04 §2.4): into its buffer while there is room.</summary>
        Sorter,
        /// <summary>A container belts feed directly (doc 04 §2.6: a Depot, on any side): into its grid while it has room.</summary>
        Container,
        /// <summary>A pipe inlet (doc 04 §2.2), from behind: into a capsule when it can send one.</summary>
        Inlet,
    }

    /// <summary>
    /// An Address Sorter in the belt network (doc 04 §2.4): the mail in its buffer, oldest first,
    /// and the segments its outputs feed. It keeps its buffer from one compile to the next.
    /// </summary>
    public sealed class SorterNode
    {
        public const int Front = 0, Left = 1, Right = 2, Overflow = 3, Ports = 4;

        public Construct Built { get; }
        private readonly WorldMap? _map;
        public readonly List<MailItem> Buffer = new List<MailItem>();
        /// <summary>The segment each port hands on to (front, left, right, overflow); null with no belt there.</summary>
        public readonly BeltSegment?[] Outs = new BeltSegment?[Ports];
        /// <summary>The first tick it looks at the next piece.</summary>
        public uint NextTick;
        /// <summary>This run: pieces it sent out by a filter, and to the overflow.</summary>
        public int Sorted, Overflowed;
        internal bool KeptInCompile;

        public SorterNode(Construct built, WorldMap? map = null) { Built = built; _map = map; }

        /// <summary>
        /// The port a piece goes out by: the first filtered output with a belt whose filters catch
        /// it, else the overflow; −1 if that has no belt either.
        /// </summary>
        public int PortFor(in MailItem mail)
        {
            var def = Built.Def;
            for (int o = 0; o < def.FilterOutputs; o++)
            {
                if (Outs[o] == null) continue;
                for (int k = 0; k < def.FilterSlots; k++)
                {
                    var filter = Built.Filter(o, k);
                    if (_map != null ? filter.Matches(_map, mail) : filter.Matches(mail)) return o;
                }
            }
            return Outs[Overflow] != null ? Overflow : -1;
        }

        /// <summary>
        /// Where a port is: the sorter's tile it leaves from (along, across from the one it was
        /// built on) and the way it goes out. The input comes into (0, 0) from behind.
        /// </summary>
        public static (int Along, int Across, int Dir) Port(int port, int facing)
        {
            int f = facing & 3;
            switch (port)
            {
                case Front: return (1, 0, f);
                case Left: return (1, 0, (f + 3) & 3);
                case Right: return (1, 1, (f + 1) & 3);
                default: return (0, 1, (f + 2) & 3);
            }
        }
    }

    /// <summary>
    /// A compiled run of belt tiles (doc 04 §2.1): from a head with no single feeder behind it,
    /// tile after tile while each is fed by the one before it alone, to an end. A 40-tile belt is
    /// one segment. Its id is its head tile, so the server and every client, compiling the same
    /// tiles, name it the same.
    /// </summary>
    public sealed class BeltSegment
    {
        /// <summary>Tile indices (z × cols + x), from the head.</summary>
        public readonly List<int> Tiles = new List<int>();
        /// <summary>Front first: in each lane the order never changes.</summary>
        public readonly List<BeltItem> Items = new List<BeltItem>();
        public int Head => Tiles[0];
        /// <summary>Centerline length in metres (equals <see cref="Tiles"/>.Count × 2 on straight segments).</summary>
        public float Length => LaneLength(BeltNetwork.LaneBoth);
        /// <summary>True if any tile on this segment is a curved corner.</summary>
        public bool HasCorners { get; internal set; }
        internal byte[] TileInDirs = Array.Empty<byte>();
        internal sbyte[] TileTurns = Array.Empty<sbyte>();
        internal float[] LaneStarts = Array.Empty<float>();
        /// <summary>m/s: the slowest belt on it (a change of tier starts a segment).</summary>
        public float Speed;
        public BeltEndKind End;
        public BeltSegment? Next;
        /// <summary>A mailbox end: the destination's id.</summary>
        public int DestId = -1;
        /// <summary>The Intake's outfeed is behind its head (doc 04 §2.6).</summary>
        public bool FromIntake;
        /// <summary>A mailbox end: the first tick it takes the next item.</summary>
        public uint NextInsertTick;
        /// <summary>The lane the next item put on at the head goes to.</summary>
        public byte NextLane;
        /// <summary>The <see cref="BeltNetwork.Compiles"/> that made it new or changed it (its whole state went out then); -1: none.</summary>
        public int ChangedIn = -1;

        /// <summary>A splitter: the segments it hands on to, front, left, right; the next to try.</summary>
        public readonly List<BeltSegment> Outs = new List<BeltSegment>();
        /// <summary>A splitter: the port of each of <see cref="Outs"/> (front 0, left 1, right 2), for its filters.</summary>
        public readonly List<int> OutPorts = new List<int>();
        /// <summary>A splitter: itself, for its filters.</summary>
        public Construct? Splitter;
        /// <summary>A sorter end: the sorter.</summary>
        public SorterNode? Sorter;
        /// <summary>A container end: the container's id.</summary>
        public uint ContainerId;
        public int NextOut;
        /// <summary>A filtered splitter: the turn of the outputs without a filter, kept apart so neither kind of mail skews the other's.</summary>
        public int NextOutRest;
        /// <summary>A merger: the segments that feed it; whose turn it is.</summary>
        public readonly List<BeltSegment> Ins = new List<BeltSegment>();
        public int NextIn;

        /// <summary>
        /// Ticks left of a carrier's push (doc 04 §2.1 "pushing a belt"): while above 0 the
        /// segment runs at <see cref="BeltNetwork.PushMultiplier"/> times its speed. Counted down
        /// by every step, on the server and on a client alike, so neither needs the other's tick.
        /// </summary>
        public int PushTicks;

        /// <summary>The tile the segment's last tile faces, as a tile index; −1 off the map.</summary>
        public int FrontTile = -1;
        internal bool ReusedInCompile;

        /// <summary>Total arc length in metres of <paramref name="lane"/> along this segment (inner corners shorter, outer longer).</summary>
        public float LaneLength(byte lane)
        {
            if (!HasCorners) return Tiles.Count * SimConstants.TileSize;
            int n = Tiles.Count;
            int li = lane <= BeltNetwork.LaneBoth ? lane : BeltNetwork.LaneBoth;
            return LaneStarts[li * (n + 1) + n];
        }

        /// <summary>Cumulative start position in metres of tile <paramref name="index"/> in <paramref name="lane"/>.</summary>
        public float TileStart(byte lane, int index)
        {
            if (!HasCorners) return index * SimConstants.TileSize;
            int li = lane <= BeltNetwork.LaneBoth ? lane : BeltNetwork.LaneBoth;
            return LaneStarts[li * (Tiles.Count + 1) + index];
        }

        /// <summary>Arc length in metres of tile <paramref name="index"/> in <paramref name="lane"/>.</summary>
        public float TileLength(byte lane, int index)
        {
            if (!HasCorners) return SimConstants.TileSize;
            int off = (lane <= BeltNetwork.LaneBoth ? lane : BeltNetwork.LaneBoth) * (Tiles.Count + 1) + index;
            return LaneStarts[off + 1] - LaneStarts[off];
        }

        /// <summary>Maps a lane position in metres to its tile index (0..N-1) and normalized fraction along that tile.</summary>
        public void Locate(float pos, byte lane, out int tileIndex, out float frac)
        {
            int n = Tiles.Count;
            if (!HasCorners)
            {
                const float tile = SimConstants.TileSize;
                if (pos <= 0f) { tileIndex = 0; frac = pos / tile; return; }
                float total = n * tile;
                if (pos >= total) { tileIndex = n - 1; frac = 1f + (pos - total) / tile; return; }
                int k = Math.Clamp((int)MathF.Floor(pos / tile), 0, n - 1);
                tileIndex = k;
                frac = (pos - k * tile) / tile;
                return;
            }
            int baseOff = (lane <= BeltNetwork.LaneBoth ? lane : BeltNetwork.LaneBoth) * (n + 1);
            if (pos <= 0f)
            {
                tileIndex = 0;
                frac = pos / (LaneStarts[baseOff + 1] - LaneStarts[baseOff]);
                return;
            }
            float len = LaneStarts[baseOff + n];
            if (pos >= len)
            {
                tileIndex = n - 1;
                frac = 1f + (pos - len) / (len - LaneStarts[baseOff + n - 1]);
                return;
            }
            int lo = 0, hi = n - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (LaneStarts[baseOff + mid] <= pos) lo = mid;
                else hi = mid - 1;
            }
            tileIndex = lo;
            float start = LaneStarts[baseOff + lo];
            frac = (pos - start) / (LaneStarts[baseOff + lo + 1] - start);
        }

        /// <summary>Cross-section progress (tile index + fraction in [0, 1]) used to order items across lanes consistently.</summary>
        public float TileProgress(float pos, byte lane)
        {
            if (!HasCorners) return pos / SimConstants.TileSize;
            Locate(pos, lane, out int k, out float u);
            return k + u;
        }

        /// <summary>Maps a cross-section position from <paramref name="fromLane"/> to the equivalent cross-section in <paramref name="toLane"/>.</summary>
        public float ConvertPos(float pos, byte fromLane, byte toLane)
        {
            if (!HasCorners || fromLane == toLane) return pos;
            if (pos <= 0f) return pos;
            float fromTotal = LaneLength(fromLane);
            if (pos >= fromTotal) return LaneLength(toLane) + (pos - fromTotal);
            Locate(pos, fromLane, out int k, out float u);
            return TileStart(toLane, k) + u * TileLength(toLane, k);
        }

        public bool HasRoom(byte lane, float length) => RearRoom(lane) >= length - 1e-4f;

        /// <summary>Metres free at the segment's start in a lane: to the rear of its last item there.</summary>
        public float RearRoom(byte lane)
        {
            float room = LaneLength(lane);
            foreach (var it in Items)
            {
                if (!BeltNetwork.SharesLane(it.Lane, lane)) continue;
                float rear = it.Pos - it.Length;
                if (it.Lane != lane) rear = ConvertPos(rear, it.Lane, lane);
                room = Math.Min(room, rear);
            }
            return room;
        }
    }

    /// <summary>What the server does at a segment's end; a client has none (only the server moves mail off a belt).</summary>
    public interface IBeltSink
    {
        /// <summary>The front item has reached a mailbox end; true if the mailbox took it.</summary>
        bool TryDeliver(BeltSegment segment, in BeltItem item);
        /// <summary>An item went from one segment's end onto the next one's head.</summary>
        void Moved(BeltSegment from, BeltSegment to, in BeltItem item);
        /// <summary>The front item has reached a container's side; true if the container took it.</summary>
        bool TryStore(BeltSegment segment, in BeltItem item);
        /// <summary>An item went off a segment's end into a sorter's buffer.</summary>
        void Took(BeltSegment from, in BeltItem item);
        /// <summary>The front item has reached an end with nothing built before it; true if a vehicle's loading face standing there took it.</summary>
        bool TryLoad(BeltSegment segment, in BeltItem item) => false;
        /// <summary>The front item has reached a pipe inlet; true if the inlet sent it on.</summary>
        bool TryInlet(BeltSegment segment, in BeltItem item) => false;
        /// <summary>A sorter put a piece out by a port onto the head of a segment.</summary>
        void Sorted(SorterNode sorter, int port, BeltSegment to, in BeltItem item);
    }

    /// <summary>
    /// Every belt of the map (doc 04 §2.1), compiled from the <see cref="ConstructField"/> into
    /// segments and advanced in one pass per segment, front to back (doc 07 §8: per-segment arrays,
    /// endpoints look at the front item only). Plain C#: the server runs it with a sink that moves
    /// mail from end to head and into mailboxes; a client runs the same code without one, for the
    /// look, and the server's events move its items between segments.
    /// </summary>
    /// <summary>
    /// Tracks whether the subset of constructs a network cares about (position, rotation, building) has changed since
    /// the last compile, ignoring HP-only field version bumps during raids without allocating strings.
    /// </summary>
    internal struct ConstructSignature
    {
        private int _layoutVersion;
        private int[]? _sig, _next;
        private int _length;

        public bool Changed(ConstructField field, Func<Construct, bool> match)
        {
            if (field.LayoutVersion == _layoutVersion && _sig != null) return false;
            _layoutVersion = field.LayoutVersion;
            _sig ??= Array.Empty<int>();
            _next ??= Array.Empty<int>();
            int len = 0;
            var all = field.AllList;
            int count = all.Count;
            for (int i = 0; i < count; i++)
            {
                var c = all[i];
                if (!match(c)) continue;
                if (_next.Length < len + 4) Array.Resize(ref _next, Math.Max(64, _next.Length * 2));
                _next[len++] = c.Tx;
                _next[len++] = c.Tz;
                _next[len++] = c.Rotation;
                _next[len++] = c.Def.Index;
            }
            if (len == _length && _next.AsSpan(0, len).SequenceEqual(_sig.AsSpan(0, len))) return false;
            (_sig, _next) = (_next, _sig);
            _length = len;
            return true;
        }

        public bool ChangedBeltParts(ConstructField field)
        {
            if (field.LayoutVersion == _layoutVersion && _sig != null) return false;
            _layoutVersion = field.LayoutVersion;
            _sig ??= Array.Empty<int>();
            _next ??= Array.Empty<int>();
            int len = 0;
            var all = field.AllList;
            int count = all.Count;
            for (int i = 0; i < count; i++)
            {
                var c = all[i];
                var def = c.Def;
                if (!def.Carries && def.Behaviour != BuildingBehaviour.Sorter && def.Behaviour != BuildingBehaviour.Inserter
                    && def.PipeRole != PipeRole.Inlet && def.PipeRole != PipeRole.Outlet) continue;
                if (_next.Length < len + 4) Array.Resize(ref _next, Math.Max(64, _next.Length * 2));
                _next[len++] = c.Tx;
                _next[len++] = c.Tz;
                _next[len++] = c.Rotation;
                _next[len++] = def.Index;
            }
            if (len == _length && _next.AsSpan(0, len).SequenceEqual(_sig.AsSpan(0, len))) return false;
            (_sig, _next) = (_next, _sig);
            _length = len;
            return true;
        }
    }

    public sealed class BeltNetwork
    {
        public const byte LaneLeft = 0, LaneRight = 1, LaneBoth = 2;
        /// <summary>Lateral distance in metres from the belt centerline to each lane.</summary>
        public const float LaneOffset = 0.45f;
        /// <summary>Corner turn classification for a belt tile: straight, left turn (CCW), or right turn (CW).</summary>
        public const sbyte TurnNone = 0, TurnLeft = -1, TurnRight = 1;
        /// <summary>Quarter-circle arc lengths (metres) for a 2 m corner tile: inner (r=0.55), center (r=1.00), outer (r=1.45).</summary>
        public const float CornerInnerLength = MathF.PI * 0.5f * (SimConstants.TileSize * 0.5f - LaneOffset);
        public const float CornerCenterLength = MathF.PI * 0.5f * (SimConstants.TileSize * 0.5f);
        public const float CornerOuterLength = MathF.PI * 0.5f * (SimConstants.TileSize * 0.5f + LaneOffset);
        /// <summary>Top of a belt's running surface above the ground: where the mail rides and a carrier on it stands.</summary>
        public const float SurfaceHeight = 0.36f;
        /// <summary>
        /// How much higher each elevated belt level runs (doc 04 §2.1; design choice 99: clear
        /// of a carrier's head and a bike's rider, so the street under it stays open).
        /// </summary>
        public const float LevelHeight = 2.2f;
        /// <summary>Highest belt level allowed (design choice 228: 8 levels = 17.6 m, well inside snapshot i16 ycm).</summary>
        public const int MaxLevel = 8;
        private const float Tile = SimConstants.TileSize;

        /// <summary>Rotation r faces (Dx, Dz)[r]: east, south, west, north — the order of <see cref="ConstructField"/>'s arms.</summary>
        public static readonly (int Dx, int Dz)[] Dirs = { (1, 0), (0, 1), (-1, 0), (0, -1) };

        /// <summary>Turn direction from incoming direction <paramref name="inDir"/> to outgoing direction <paramref name="outDir"/>.</summary>
        public static sbyte TurnOf(int inDir, int outDir)
        {
            int a = inDir & 3, b = outDir & 3;
            if (a == b) return TurnNone;
            if (b == ((a + 1) & 3)) return TurnRight;
            if (b == ((a + 3) & 3)) return TurnLeft;
            return TurnNone;
        }

        /// <summary>Arc length in metres of one belt tile for <paramref name="lane"/> given its <paramref name="turn"/>.</summary>
        public static float TileLaneLength(sbyte turn, byte lane)
        {
            if (turn == TurnNone) return Tile;
            if (lane == LaneBoth) return CornerCenterLength;
            bool inner = (turn == TurnLeft && lane == LaneLeft) || (turn == TurnRight && lane == LaneRight);
            return inner ? CornerInnerLength : CornerOuterLength;
        }

        private struct SegEndSnap
        {
            public BeltEndKind End;
            public int NextHead;
            public int DestId;
            public bool FromIntake;
            public int SorterKey;
            public uint ContainerId;
            public int OutsCount;
            public int Out0, Out1, Out2;
        }

        private readonly WorldMap _map;
        private readonly ConstructField _field;
        private readonly ContentDb _content;
        private readonly List<BeltSegment> _segments = new List<BeltSegment>();
        private readonly BeltSegment?[] _segOf;
        private readonly int[] _indexIn;
        private readonly int[] _inDir;
        private readonly byte[] _feeders;
        private readonly byte[] _feedDirs;
        private readonly int[] _from;
        private readonly int[] _feedsTo;
        private readonly BeltSegment?[] _oldByHead;
        private readonly List<BeltSegment> _oldSegments = new List<BeltSegment>();
        private readonly List<int> _belts = new List<int>();
        private readonly List<Construct> _sorterConstructs = new List<Construct>();
        private readonly List<Construct> _inserterConstructs = new List<Construct>();
        private readonly List<SorterNode> _nextSorters = new List<SorterNode>();
        private readonly List<int> _walkTiles = new List<int>();
        private bool[] _reusedFlags = Array.Empty<bool>();
        private SegEndSnap[] _reusedEndSnaps = Array.Empty<SegEndSnap>();
        private readonly Dictionary<int, int> _mailboxAt = new Dictionary<int, int>();
        private readonly List<SorterNode> _sorters = new List<SorterNode>();
        private readonly int _intakeTile;
        private ConstructSignature _signature;

        public IReadOnlyList<BeltSegment> Segments => _segments;
        /// <summary>Times the segments were compiled again (a benchmark's figure).</summary>
        public int Compiles { get; private set; }
        /// <summary>Goes up with every compile that changed the segments.</summary>
        public int Version { get; private set; }
        /// <summary>Items riding all belts.</summary>
        public int ItemCount { get; private set; }
        /// <summary>Every Address Sorter, in the order they were built.</summary>
        public IReadOnlyList<SorterNode> Sorters => _sorters;

        public SorterNode? SorterOf(Construct c)
        {
            foreach (var n in _sorters) if (n.Built == c) return n;
            return null;
        }

        /// <summary>Mail in the sorters' buffers.</summary>
        public int BufferedCount
        {
            get
            {
                int n = 0;
                foreach (var s in _sorters) n += s.Buffer.Count;
                return n;
            }
        }

        /// <summary>Doc 11 "operated belt multiplier": a pushed segment's speed, times its own.</summary>
        public float PushMultiplier { get; }
        /// <summary>How long one push lasts: a carrier holding the key pushes again before it runs out.</summary>
        public int PushTickCount { get; }

        public BeltNetwork(ContentDb content, WorldMap map, ConstructField field)
        {
            _content = content;
            var balance = content.Balance;
            PushMultiplier = balance.Has("beltPushMultiplier") ? balance.GetFloat("beltPushMultiplier") : 1.5f;
            PushTickCount = (int)SimConstants.SecondsToTicks(balance.Has("beltPushSeconds") ? balance.GetFloat("beltPushSeconds") : 0.7);
            _map = map;
            _field = field;
            int tileCount = map.Cols * map.Rows;
            _segOf = new BeltSegment?[tileCount];
            _indexIn = new int[tileCount];
            _inDir = new int[tileCount];
            _feeders = new byte[tileCount];
            _feedDirs = new byte[tileCount];
            _from = new int[tileCount];
            Array.Fill(_from, -1);
            _feedsTo = new int[tileCount];
            Array.Fill(_feedsTo, -1);
            _oldByHead = new BeltSegment?[tileCount];
            foreach (var d in map.Destinations)
            {
                int t = TileOf(d.MailboxX, d.MailboxZ);
                if (t >= 0 && !_mailboxAt.ContainsKey(t)) _mailboxAt[t] = d.Id;
            }
            _intakeTile = TileOf(map.PostOffice.IntakeX, map.PostOffice.IntakeZ);
        }

        private int TileOf(float x, float z)
        {
            int tx = (int)MathF.Floor(x / Tile), tz = (int)MathF.Floor(z / Tile);
            return _map.InBounds(tx, tz) ? tz * _map.Cols + tx : -1;
        }

        /// <summary>The Intake's tile.</summary>
        public int IntakeTile => _intakeTile;

        /// <summary>
        /// The way a belt on <see cref="OutfeedTile"/> faces to be fed by the Intake: north, away
        /// from the counter's north end (design choice 95: doc 10's east side is where the carriers
        /// stand at the counter and the pad's seats are).
        /// </summary>
        public const int OutfeedRotation = 3;

        /// <summary>The tile north of the Intake's, where its outfeed belt starts; −1 off the map.</summary>
        public int OutfeedTile => _intakeTile >= _map.Cols ? _intakeTile - _map.Cols : -1;

        public int OutfeedX => OutfeedTile % _map.Cols;
        public int OutfeedZ => OutfeedTile / _map.Cols;

        /// <summary>The segment the Intake's outfeed feeds, if a belt stands there the right way.</summary>
        public BeltSegment? Outfeed
        {
            get
            {
                foreach (var s in _segments) if (s.FromIntake) return s;
                return null;
            }
        }

        /// <summary>Whether a lane holder <paramref name="a"/> takes room in lane <paramref name="b"/>.</summary>
        public static bool SharesLane(byte a, byte b) => a == LaneBoth || b == LaneBoth || a == b;

        /// <summary>Anything mail rides through: a belt, a splitter, a merger.</summary>
        public static bool IsBelt(Construct? c) => c != null && c.Def.Carries;

        public BeltSegment? SegmentAt(int tx, int tz) => _map.InBounds(tx, tz) ? _segOf[tz * _map.Cols + tx] : null;
        public BeltSegment? SegmentByHead(int head) => (uint)head < (uint)_segOf.Length && _segOf[head] is { } s && s.Head == head ? s : null;
        public int IndexInSegment(int tx, int tz) => _map.InBounds(tx, tz) ? _indexIn[tz * _map.Cols + tx] : -1;

        /// <summary>Derived incoming flow direction (0..3) of the belt tile at (tx, tz); differs from rotation when auto-curved.</summary>
        public int InDirAt(int tx, int tz)
        {
            if (!_map.InBounds(tx, tz)) return 0;
            int idx = tz * _map.Cols + tx;
            var c = BeltOn(idx);
            return c == null ? 0 : _inDir[idx];
        }

        /// <summary>Derived corner turn (<see cref="TurnNone"/>, <see cref="TurnLeft"/>, <see cref="TurnRight"/>) of the belt at (tx, tz).</summary>
        public sbyte TurnAt(int tx, int tz)
        {
            if (!_map.InBounds(tx, tz)) return TurnNone;
            int idx = tz * _map.Cols + tx;
            var c = BeltOn(idx);
            if (c == null || c.Def.Behaviour != BuildingBehaviour.Belt || c.Def.Ramp) return TurnNone;
            return TurnOf(_inDir[idx], c.Rotation & 3);
        }

        /// <summary>
        /// Predicts the entry level (0..<see cref="MaxLevel"/>) a ghost belt-carrying construct at (tx, tz) turned
        /// <paramref name="rotation"/> would take from existing neighbours (and earlier tiles of <paramref name="line"/>
        /// during a drag), matching <see cref="BeltLevels.Solve"/>.
        /// </summary>
        public int PreviewInLevel(int tx, int tz, BuildingDef def, int rotation, IReadOnlyList<(int Tx, int Tz, OpResult State)>? line = null)
        {
            if (!def.Carries) return 0;
            bool up = !def.Ramp || rotation < 4;
            int defaultIn = def.Ramp ? (up ? 0 : 1) : Math.Clamp(def.Level, 0, MaxLevel);
            if (!_map.InBounds(tx, tz)) return defaultIn;
            if (line == null || line.Count <= 1) return PreviewSingleInLevel(tx, tz, def, rotation, null, default);
            Span<int> levels = line.Count <= 32 ? stackalloc int[line.Count] : new int[line.Count];
            PreviewLevels(line, def, rotation, levels);
            for (int i = 0; i < line.Count; i++)
                if (line[i].Tx == tx && line[i].Tz == tz) return levels[i];
            return PreviewSingleInLevel(tx, tz, def, rotation, null, default);
        }

        /// <summary>
        /// Predicts the entry level (0..<see cref="MaxLevel"/>) for each tile of a ghost drag <paramref name="line"/>
        /// in order, propagating raised levels along the drag from earlier tiles.
        /// </summary>
        public void PreviewLevels(IReadOnlyList<(int Tx, int Tz, OpResult State)> line, BuildingDef def, int rotation, Span<int> levelsOut)
        {
            int count = Math.Min(line.Count, levelsOut.Length);
            for (int i = 0; i < count; i++)
                levelsOut[i] = PreviewSingleInLevel(line[i].Tx, line[i].Tz, def, rotation, line, levelsOut.Slice(0, i));
        }

        /// <summary>
        /// Predicts the entry level for the next tile of a ghost drag line given the already-evaluated
        /// prefix <paramref name="priorLine"/> and its predicted <paramref name="priorLevels"/>.
        /// </summary>
        public int PreviewNextInLevel(int tx, int tz, BuildingDef def, int rotation,
            IReadOnlyList<(int Tx, int Tz, OpResult State)> priorLine, ReadOnlySpan<int> priorLevels)
            => !def.Carries ? 0 : PreviewSingleInLevel(tx, tz, def, rotation, priorLine, priorLevels);

        private int PreviewSingleInLevel(int tx, int tz, BuildingDef def, int rotation,
            IReadOnlyList<(int Tx, int Tz, OpResult State)>? line, ReadOnlySpan<int> priorLevels)
        {
            int outDir = rotation & 3;
            bool up = !def.Ramp || rotation < 4;
            int minIn = def.Ramp ? (up ? 0 : 1) : Math.Clamp(def.Level, 0, MaxLevel);
            int maxIn = def.Ramp && up ? MaxLevel - 1 : MaxLevel;
            if (!_map.InBounds(tx, tz)) return minIn;
            int tile = tz * _map.Cols + tx;

            bool hasRear = false, hasSide = false;
            int minRear = 0, minSide = 0;
            void Offer(int level, bool rear)
            {
                if (level < minIn || level > maxIn) return;
                if (rear) { if (!hasRear || level < minRear) { hasRear = true; minRear = level; } }
                else { if (!hasSide || level < minSide) { hasSide = true; minSide = level; } }
            }

            if (tile == OutfeedTile && outDir == OutfeedRotation
                && (_map.Relief == null || ConstructHeight.WithinLogisticsReach(
                    ConstructHeight.GroundPortCm(_map, _map.PostOffice.IntakeX, _map.PostOffice.IntakeZ),
                    ConstructHeight.BeltDeckCm(_map, tile, 0))))
                Offer(0, rear: true);

            for (int d = 0; d < 4; d++)
            {
                if (!BeltLevels.AcceptsDir(def, rotation, d)) continue;
                bool rear = d == outDir;
                int fx = tx - Dirs[d].Dx, fz = tz - Dirs[d].Dz;
                if (!_map.InBounds(fx, fz)) continue;
                int fromTile = fz * _map.Cols + fx;

                bool fromLine = false;
                if (line != null)
                {
                    for (int i = 0; i < priorLevels.Length; i++)
                    {
                        if (line[i].Tx != fx || line[i].Tz != fz || line[i].State != OpResult.Ok) continue;
                        fromLine = true;
                        if (outDir == d && ConstructHeight.TryBeltLevelShift(_map, fromTile, tile, def, out sbyte lineShift))
                            Offer(priorLevels[i] + lineShift, rear);
                        break;
                    }
                }
                if (fromLine) continue;

                var fromBelt = BeltOn(fromTile);
                if (fromBelt != null)
                {
                    if (!fromBelt.Def.Ramp || fromBelt.IndexOf(fx, fz) == fromBelt.Def.Length - 1)
                    {
                        Outputs(fromTile, _outs);
                        if (_outs.Contains(tile))
                        {
                            int outHalf = OutLevel(fromTile);
                            if ((outHalf & 1) == 0 && ConstructHeight.TryBeltLevelShift(_map, fromTile, tile, def, out sbyte shift))
                                Offer(outHalf / 2 + shift, rear);
                        }
                    }
                }
                else if (_field.At(fx, fz) is { Def.Behaviour: BuildingBehaviour.Sorter } sorter)
                {
                    if (_map.Relief == null || ConstructHeight.WithinLogisticsReach(
                        ConstructHeight.LogisticsPortCm(_map, sorter), ConstructHeight.BeltDeckCm(_map, tile, 0)))
                    {
                        for (int port = 0; port < SorterNode.Ports; port++)
                            if (PortTile(sorter, port) == tile && SorterNode.Port(port, sorter.Facing).Dir == d) Offer(0, rear);
                    }
                }
                else if (_field.At(fx, fz) is { } src && (src.Def.Behaviour == BuildingBehaviour.Inserter || src.Def.PipeRole == PipeRole.Outlet)
                    && src.Facing == d && Ahead(fromTile, src.Facing, src.Def.Reach) == tile)
                {
                    if (_map.Relief == null || ConstructHeight.WithinLogisticsReach(
                        ConstructHeight.LogisticsPortCm(_map, src), ConstructHeight.BeltDeckCm(_map, tile, 0)))
                        Offer(0, rear);
                }
            }

            // Long inserters reach two tiles ahead onto this tile at level 0.
            for (int d = 0; d < 4; d++)
            {
                if (!BeltLevels.AcceptsDir(def, rotation, d)) continue;
                int fx = tx - Dirs[d].Dx * 2, fz = tz - Dirs[d].Dz * 2;
                if (!_map.InBounds(fx, fz)) continue;
                if (_field.At(fx, fz) is { Def.Behaviour: BuildingBehaviour.Inserter, Def.Reach: 2 } ins && ins.Facing == d)
                {
                    if (_map.Relief == null || ConstructHeight.WithinLogisticsReach(
                        ConstructHeight.LogisticsPortCm(_map, ins), ConstructHeight.BeltDeckCm(_map, tile, 0)))
                        Offer(0, rear: d == outDir);
                }
            }

            return hasRear ? minRear : hasSide ? minSide : minIn;
        }

        /// <summary>
        /// Derives the entry direction a ghost belt at (tx, tz) facing <paramref name="rotation"/> would take from
        /// existing neighbours (and any earlier tiles of <paramref name="line"/> during a drag), using the same
        /// Factorio auto-corner rule as <see cref="Compile"/>.
        /// </summary>
        public int PreviewInDir(int tx, int tz, BuildingDef def, int rotation, IReadOnlyList<(int Tx, int Tz, OpResult State)>? line = null)
        {
            int outDir = rotation & 3;
            if (def.Behaviour != BuildingBehaviour.Belt || def.Ramp || !_map.InBounds(tx, tz)) return outDir;
            int tile = tz * _map.Cols + tx;
            int lvl = 2 * PreviewInLevel(tx, tz, def, rotation, line);
            int tileDeckCm = _map.Relief == null ? 0 : ConstructHeight.BeltDeckCm(_map, tile, lvl);
            int mask = 0;
            if (tile == OutfeedTile && outDir == OutfeedRotation
                && (_map.Relief == null ? lvl == 0 : ConstructHeight.WithinLogisticsReach(
                    ConstructHeight.GroundPortCm(_map, _map.PostOffice.IntakeX, _map.PostOffice.IntakeZ), tileDeckCm)))
                mask |= 1 << OutfeedRotation;
            for (int d = 0; d < 4; d++)
            {
                if (d == ((outDir + 2) & 3)) continue;
                int fx = tx - Dirs[d].Dx, fz = tz - Dirs[d].Dz;
                if (!_map.InBounds(fx, fz)) continue;
                int fromTile = fz * _map.Cols + fx;
                bool fromLine = false;
                if (line != null)
                {
                    for (int i = 0; i < line.Count; i++)
                    {
                        if (line[i].Tx != fx || line[i].Tz != fz || line[i].State != OpResult.Ok) continue;
                        fromLine = true;
                        if (outDir == d && (_map.Relief == null || Math.Abs(ConstructHeight.TileGroundCm(_map, fromTile) - ConstructHeight.TileGroundCm(_map, tile)) <= ConstructHeight.BeltMaxStepCm))
                            mask |= 1 << d;
                        break;
                    }
                }
                if (fromLine) continue;
                if (BeltOn(fromTile) != null)
                {
                    Outputs(fromTile, _outs);
                    if (_outs.Contains(tile))
                    {
                        int outLvl = OutLevel(fromTile);
                        bool connects = _map.Relief == null
                            ? outLvl == lvl
                            : ((outLvl | lvl) & 1) == 0 && Math.Abs(ConstructHeight.BeltDeckCm(_map, fromTile, outLvl) - tileDeckCm) <= ConstructHeight.BeltMaxStepCm;
                        if (connects) mask |= 1 << d;
                    }
                }
                else if (_field.At(fx, fz) is { Def.Behaviour: BuildingBehaviour.Sorter } sorter)
                {
                    bool reaches = _map.Relief == null
                        ? lvl == 0
                        : ConstructHeight.WithinLogisticsReach(ConstructHeight.LogisticsPortCm(_map, sorter), tileDeckCm);
                    if (reaches)
                    {
                        for (int port = 0; port < SorterNode.Ports; port++)
                            if (PortTile(sorter, port) == tile && SorterNode.Port(port, sorter.Facing).Dir == d) mask |= 1 << d;
                    }
                }
            }
            return ResolveInDir(outDir, mask);
        }

        private static int ResolveInDir(int outDir, int feedMask)
        {
            if ((feedMask & (1 << outDir)) != 0) return outDir;
            int leftIn = (outDir + 1) & 3, rightIn = (outDir + 3) & 3;
            bool leftFed = (feedMask & (1 << leftIn)) != 0;
            bool rightFed = (feedMask & (1 << rightIn)) != 0;
            if (leftFed && !rightFed) return leftIn;
            if (rightFed && !leftFed) return rightIn;
            return outDir;
        }

        /// <summary>The mailbox standing on a tile, −1 for none.</summary>
        public int MailboxOn(int tile) => _mailboxAt.TryGetValue(tile, out int d) ? d : -1;

        private int FrontOf(int tile, int rotation)
        {
            int tx = tile % _map.Cols + Dirs[rotation & 3].Dx, tz = tile / _map.Cols + Dirs[rotation & 3].Dz;
            return _map.InBounds(tx, tz) ? tz * _map.Cols + tx : -1;
        }

        private Construct? BeltOn(int tile) => tile < 0 ? null : _field.At(tile % _map.Cols, tile / _map.Cols) is { } c && IsBelt(c) ? c : null;

        /// <summary>
        /// The tiles a belt-like construct hands mail on to (doc 04 §2.3): the one it faces; a
        /// splitter also the ones to its left and right, front first, then left, then right.
        /// </summary>
        private void Outputs(int tile, List<int> outs)
        {
            outs.Clear();
            var a = BeltOn(tile);
            if (a == null) return;
            int r = a.Rotation & 3;
            outs.Add(FrontOf(tile, r));
            if (a.Def.Behaviour != BuildingBehaviour.Splitter) return;
            outs.Add(FrontOf(tile, (r + 3) & 3));
            outs.Add(FrontOf(tile, (r + 1) & 3));
        }

        /// <summary>Whether what stands on <paramref name="to"/> takes mail coming in going <paramref name="dir"/> at a height (half levels).</summary>
        private bool AcceptsFrom(int dir, int to, int level)
        {
            var b = BeltOn(to);
            if (b == null) return false;
            int r = b.Rotation & 3;
            bool way = b.Def.Behaviour == BuildingBehaviour.Splitter || b.Def.Ramp ? dir == r : dir != ((r + 2) & 3);
            return way && level == InLevel(to);
        }

        private int TileIndex(int tx, int tz) => _map.InBounds(tx, tz) ? tz * _map.Cols + tx : -1;

        /// <summary>The tile a sorter's port hands on to, −1 off the map.</summary>
        private int PortTile(Construct sorter, int port)
        {
            var (along, across, dir) = SorterNode.Port(port, sorter.Facing);
            var (x, z) = Construct.TileOf(sorter.Tx, sorter.Tz, sorter.Facing, along, across);
            return TileIndex(x + Dirs[dir].Dx, z + Dirs[dir].Dz);
        }

        /// <summary>
        /// The height mail comes onto a belt tile at, in half levels: 0 on the ground, 2 at level 1,
        /// 4 at level 2, ..., derived from the belt graph (design choice 228).
        /// </summary>
        public int InLevel(int tile) => _field.BeltInLevel(tile);

        /// <summary>The height mail leaves a belt tile at, in half levels.</summary>
        public int OutLevel(int tile) => _field.BeltOutLevel(tile);

        /// <summary>A ramp turned 0–3 runs up the way it faces, 4–7 down.</summary>
        public static bool RampUp(Construct c) => c.Rotation < 4;

        /// <summary>Metres above a belt's ordinary running surface at a point <paramref name="pos"/> metres along a segment.</summary>
        public float HeightAt(BeltSegment s, float pos, byte lane = LaneBoth)
        {
            s.Locate(Math.Clamp(pos, 0f, s.LaneLength(lane)), lane, out int k, out float t);
            t = Math.Clamp(t, 0f, 1f);
            int tile = s.Tiles[k];
            return (InLevel(tile) + (OutLevel(tile) - InLevel(tile)) * t) * 0.5f * LevelHeight;
        }

        /// <summary>
        /// World Y of the running belt deck surface at <paramref name="pos"/> metres along <paramref name="lane"/>
        /// of <paramref name="s"/>, smoothly interpolating across sloped belt tiles between tile centres.
        /// On flat maps this equals <see cref="SurfaceHeight"/> + <see cref="HeightAt(BeltSegment, float, byte)"/>.
        /// </summary>
        public float DeckSurfaceYAt(BeltSegment s, float pos, byte lane = LaneBoth)
        {
            if (_map.Relief == null) return SurfaceHeight + HeightAt(s, pos, lane);
            float clamped = Math.Clamp(pos, 0f, s.LaneLength(lane));
            s.Locate(clamped, lane, out int k, out float t);
            t = Math.Clamp(t, 0f, 1f);
            int tile = s.Tiles[k];
            int tx = tile % _map.Cols, tz = tile / _map.Cols;
            int inDir = s.HasCorners ? s.TileInDirs[k] : _inDir[tile];
            PointAt(s, clamped, lane, out float x, out float z, out _);
            return ConstructHeight.SampleBeltDeckY(_map, _field, tx, tz, inDir, t, x, z);
        }

        /// <summary>
        /// Pitch angle (radians, positive uphill along travel) of the belt deck at <paramref name="pos"/> metres
        /// along <paramref name="lane"/> of <paramref name="s"/>. Always 0 on flat ground level belts.
        /// </summary>
        public float DeckPitchAt(BeltSegment s, float pos, byte lane = LaneBoth)
        {
            float clamped = Math.Clamp(pos, 0f, s.LaneLength(lane));
            s.Locate(clamped, lane, out int k, out float t);
            t = Math.Clamp(t, 0f, 1f);
            int tile = s.Tiles[k];
            int tx = tile % _map.Cols, tz = tile / _map.Cols;
            int inDir = s.HasCorners ? s.TileInDirs[k] : _inDir[tile];
            ConstructHeight.BeltTileDeckY(_map, _field, tx, tz, inDir, out float yIn, out float yCenter, out float yOut);
            float dy = t <= 0.5f ? yCenter - yIn : yOut - yCenter;
            if (MathF.Abs(dy) < 1e-5f) return 0f;
            float run = s.TileLength(lane, k) * 0.5f;
            return run > 1e-4f ? MathF.Atan2(dy, run) : 0f;
        }

        /// <summary>The direction from one tile to its neighbour; −1 if they are not neighbours.</summary>
        private int DirTo(int from, int to)
        {
            if (from < 0 || to < 0) return -1;
            int dx = to % _map.Cols - from % _map.Cols, dz = to / _map.Cols - from / _map.Cols;
            for (int d = 0; d < 4; d++) if (Dirs[d].Dx == dx && Dirs[d].Dz == dz) return d;
            return -1;
        }

        private readonly List<int> _outs = new List<int>();

        private static bool AcceptsFromFast(Construct?[] tiles, int dir, int to, int level, bool allGround, byte[]? inHalf)
        {
            var b = tiles[to];
            if (b == null || !b.Def.Carries) return false;
            int r = b.Rotation & 3;
            bool way = b.Def.Behaviour == BuildingBehaviour.Splitter || b.Def.Ramp ? dir == r : dir != ((r + 2) & 3);
            return way && (allGround ? level == 0 : level == inHalf![to]);
        }

        private bool AcceptsFromEndpoint(Construct?[] tiles, int dir, int to, int srcPortCm, bool allGround, byte[]? inHalf)
        {
            var b = tiles[to];
            if (b == null || !b.Def.Carries) return false;
            int r = b.Rotation & 3;
            bool way = b.Def.Behaviour == BuildingBehaviour.Splitter || b.Def.Ramp ? dir == r : dir != ((r + 2) & 3);
            if (!way) return false;
            int inLvl = allGround ? 0 : inHalf![to];
            if (_map.Relief == null) return inLvl == 0;
            if ((inLvl & 1) != 0) return false;
            return ConstructHeight.WithinLogisticsReach(srcPortCm, ConstructHeight.BeltDeckCm(_map, to, inLvl));
        }

        private bool ReachesFromIntake(int tile, bool allGround, byte[]? inHalf)
        {
            int inLvl = allGround ? 0 : inHalf![tile];
            if (_map.Relief == null) return inLvl == 0;
            if ((inLvl & 1) != 0) return false;
            return ConstructHeight.WithinLogisticsReach(
                ConstructHeight.GroundPortCm(_map, _map.PostOffice.IntakeX, _map.PostOffice.IntakeZ),
                ConstructHeight.BeltDeckCm(_map, tile, inLvl));
        }

        private static int FrontOfFast(int tile, int rotation, int cols, int rows)
        {
            int tz = tile / cols, tx = tile - tz * cols;
            var (dx, dz) = Dirs[rotation & 3];
            int nx = tx + dx, nz = tz + dz;
            return (uint)nx < (uint)cols && (uint)nz < (uint)rows ? nz * cols + nx : -1;
        }

        private void EnsureSegScratch(int count)
        {
            if (_reusedFlags.Length >= count) return;
            int cap = Math.Max(64, _reusedFlags.Length * 2);
            while (cap < count) cap *= 2;
            Array.Resize(ref _reusedFlags, cap);
            Array.Resize(ref _reusedEndSnaps, cap);
        }

        private static SegEndSnap SnapshotEnd(BeltSegment s)
        {
            var outs = s.Outs;
            int oc = outs.Count;
            return new SegEndSnap
            {
                End = s.End,
                NextHead = s.Next?.Head ?? -1,
                DestId = s.DestId,
                FromIntake = s.FromIntake,
                SorterKey = s.Sorter != null ? s.Sorter.Built.Tx * 1000 + s.Sorter.Built.Tz : -1,
                ContainerId = s.ContainerId,
                OutsCount = oc,
                Out0 = oc > 0 ? outs[0].Head : -1,
                Out1 = oc > 1 ? outs[1].Head : -1,
                Out2 = oc > 2 ? outs[2].Head : -1,
            };
        }

        private static bool SameEnd(in SegEndSnap snap, BeltSegment s)
        {
            if (snap.End != s.End
                || snap.NextHead != (s.Next?.Head ?? -1)
                || snap.DestId != s.DestId
                || snap.FromIntake != s.FromIntake
                || snap.ContainerId != s.ContainerId)
                return false;
            int sk = s.Sorter != null ? s.Sorter.Built.Tx * 1000 + s.Sorter.Built.Tz : -1;
            if (snap.SorterKey != sk) return false;
            var outs = s.Outs;
            int oc = outs.Count;
            if (snap.OutsCount != oc) return false;
            if (oc > 0 && snap.Out0 != outs[0].Head) return false;
            if (oc > 1 && snap.Out1 != outs[1].Head) return false;
            if (oc > 2 && snap.Out2 != outs[2].Head) return false;
            return true;
        }

        private static bool SameKey(BeltSegment a, BeltSegment b)
        {
            if (a.End != b.End
                || (a.Next?.Head ?? -1) != (b.Next?.Head ?? -1)
                || a.DestId != b.DestId
                || a.Speed != b.Speed
                || a.FromIntake != b.FromIntake
                || a.ContainerId != b.ContainerId)
                return false;
            int aSorter = a.Sorter != null ? a.Sorter.Built.Tx * 1000 + a.Sorter.Built.Tz : -1;
            int bSorter = b.Sorter != null ? b.Sorter.Built.Tx * 1000 + b.Sorter.Built.Tz : -1;
            if (aSorter != bSorter) return false;
            var aOuts = a.Outs;
            var bOuts = b.Outs;
            if (aOuts.Count != bOuts.Count) return false;
            for (int i = 0; i < aOuts.Count; i++)
                if (aOuts[i].Head != bOuts[i].Head) return false;
            var aTiles = a.Tiles;
            var bTiles = b.Tiles;
            if (aTiles.Count != bTiles.Count) return false;
            for (int i = 0; i < aTiles.Count; i++)
                if (aTiles[i] != bTiles[i]) return false;
            if (a.HasCorners != b.HasCorners) return false;
            if (a.HasCorners)
            {
                var aTurns = a.TileTurns;
                var bTurns = b.TileTurns;
                if (aTurns.Length != bTurns.Length) return false;
                for (int i = 0; i < aTurns.Length; i++)
                    if (aTurns[i] != bTurns[i]) return false;
            }
            return true;
        }

        private static void ResetSegmentForReuse(BeltSegment s)
        {
            s.End = BeltEndKind.None;
            s.Next = null;
            s.DestId = -1;
            s.FromIntake = false;
            s.NextInsertTick = 0;
            s.NextLane = 0;
            s.ChangedIn = -1;
            s.Outs.Clear();
            s.OutPorts.Clear();
            s.Splitter = null;
            s.Sorter = null;
            s.ContainerId = 0;
            s.NextOut = 0;
            s.NextOutRest = 0;
            s.Ins.Clear();
            s.NextIn = 0;
            s.PushTicks = 0;
            s.FrontTile = -1;
        }

        /// <summary>
        /// Compiles the segments again if the belts changed since the last time (built, taken down,
        /// turned; damage alone does not). Items keep their place by tile; what lay on a tile that is
        /// gone goes to <paramref name="orphans"/>. <paramref name="changed"/> gets every segment that
        /// is not exactly as it was (its tiles, end or speed). True if anything was compiled.
        /// </summary>
        public bool Compile(List<BeltSegment>? changed = null, List<BeltItem>? orphans = null)
        {
            if (!_signature.ChangedBeltParts(_field)) return false;
            Compiles++;

            int cols = _map.Cols, rows = _map.Rows;
            var tiles = _field.Tiles;

            _oldSegments.Clear();
            for (int i = 0; i < _segments.Count; i++)
            {
                var os = _segments[i];
                os.ReusedInCompile = false;
                _oldSegments.Add(os);
                _oldByHead[os.Head] = os;
            }
            _segments.Clear();

            // Clear only previously occupied belt tile scratch entries (all writes stay strictly within _belts).
            for (int i = 0; i < _belts.Count; i++)
            {
                int bt = _belts[i];
                _segOf[bt] = null;
                _inDir[bt] = 0;
                _feeders[bt] = 0;
                _feedDirs[bt] = 0;
                _from[bt] = -1;
                _feedsTo[bt] = -1;
            }
            _belts.Clear();
            _sorterConstructs.Clear();
            _inserterConstructs.Clear();

            // Single pass over constructs to collect belts, sorters, and inserters/pipe outlets.
            var all = _field.AllList;
            int allCount = all.Count;
            for (int i = 0; i < allCount; i++)
            {
                var c = all[i];
                var def = c.Def;
                if (def.Carries)
                {
                    if (def.Length == 1)
                    {
                        int tx = c.Tx, tz = c.Tz;
                        if ((uint)tx < (uint)cols && (uint)tz < (uint)rows)
                        {
                            int t = tz * cols + tx;
                            if (tiles[t] == c) _belts.Add(t);
                        }
                    }
                    else
                    {
                        // A ramp's two tiles are both belt.
                        for (int k = 0; k < def.Length; k++)
                        {
                            var (x, z) = c.TileAt(k);
                            if ((uint)x < (uint)cols && (uint)z < (uint)rows)
                            {
                                int t = z * cols + x;
                                if (tiles[t] == c) _belts.Add(t);
                            }
                        }
                    }
                }
                else if (def.Behaviour == BuildingBehaviour.Sorter)
                {
                    _sorterConstructs.Add(c);
                }
                else if (def.Behaviour == BuildingBehaviour.Inserter || def.PipeRole == PipeRole.Outlet)
                {
                    _inserterConstructs.Add(c);
                }
            }
            _belts.Sort();
            int beltCount = _belts.Count;

            bool allGround = _field.EnsureBeltLevels(out byte[]? inHalf, out byte[]? outHalf);
            bool hasRelief = _map.Relief != null;

            // Compute feeders, directional feed masks, and primary output tile (_feedsTo) in one pass.
            for (int bi = 0; bi < beltCount; bi++)
            {
                int t = _belts[bi];
                var a = tiles[t]!;
                int tz = t / cols, tx = t - tz * cols;
                int r = a.Rotation & 3;
                int outLvl = allGround ? 0 : outHalf![t];
                int outCount = a.Def.Behaviour == BuildingBehaviour.Splitter ? 3 : 1;
                int firstTo = -1;
                for (int p = 0; p < outCount; p++)
                {
                    int dir = p == 0 ? r : (p == 1 ? (r + 3) & 3 : (r + 1) & 3);
                    int ox = tx + Dirs[dir].Dx, oz = tz + Dirs[dir].Dz;
                    if ((uint)ox >= (uint)cols || (uint)oz >= (uint)rows) continue;
                    int o = oz * cols + ox;
                    var b = tiles[o];
                    if (b == null || !b.Def.Carries) continue;
                    int br = b.Rotation & 3;
                    bool way = b.Def.Behaviour == BuildingBehaviour.Splitter || b.Def.Ramp ? dir == br : dir != ((br + 2) & 3);
                    if (!way) continue;
                    int inLvl = allGround ? 0 : inHalf![o];
                    if (!hasRelief)
                    {
                        if (!allGround && outLvl != inLvl) continue;
                    }
                    else if (!ConstructHeight.BeltsConnectVertically(_map, a, t, outLvl, b, o, inLvl))
                    {
                        continue;
                    }
                    if (_feeders[o] < byte.MaxValue) _feeders[o]++;
                    _feedDirs[o] |= (byte)(1 << dir);
                    if (firstTo < 0) firstTo = o;
                }
                _feedsTo[t] = firstTo;
            }

            // The sorters: those taken down give their buffers back; a belt a port feeds is a head.
            if (_sorterConstructs.Count > 0 || _sorters.Count > 0)
            {
                for (int i = 0; i < _sorters.Count; i++) _sorters[i].KeptInCompile = false;
                _nextSorters.Clear();
                for (int si = 0; si < _sorterConstructs.Count; si++)
                {
                    var c = _sorterConstructs[si];
                    var node = SorterOf(c) ?? new SorterNode(c, _map);
                    node.KeptInCompile = true;
                    Array.Clear(node.Outs, 0, node.Outs.Length);
                    _nextSorters.Add(node);
                    int srcCm = hasRelief ? ConstructHeight.LogisticsPortCm(_map, c) : 0;
                    for (int port = 0; port < SorterNode.Ports; port++)
                    {
                        var (along, across, dir) = SorterNode.Port(port, c.Facing);
                        var (sx, sz) = Construct.TileOf(c.Tx, c.Tz, c.Facing, along, across);
                        int ox = sx + Dirs[dir].Dx, oz = sz + Dirs[dir].Dz;
                        if ((uint)ox >= (uint)cols || (uint)oz >= (uint)rows) continue;
                        int o = oz * cols + ox;
                        if (AcceptsFromEndpoint(tiles, dir, o, srcCm, allGround, inHalf))
                        {
                            if (_feeders[o] < byte.MaxValue) _feeders[o]++;
                            _feedDirs[o] |= (byte)(1 << dir);
                        }
                    }
                }
                for (int i = 0; i < _sorters.Count; i++)
                {
                    var node = _sorters[i];
                    if (node.KeptInCompile) continue;
                    if (orphans != null)
                        for (int m = 0; m < node.Buffer.Count; m++) orphans.Add(new BeltItem { Mail = node.Buffer[m] });
                    node.Buffer.Clear();
                }
                _sorters.Clear();
                _sorters.AddRange(_nextSorters);
            }

            // An inserter (or a pipe outlet) puts mail on the head of the belt in front of it: that belt starts a segment.
            for (int ii = 0; ii < _inserterConstructs.Count; ii++)
            {
                var c = _inserterConstructs[ii];
                int dir = c.Facing;
                int ox = c.Tx + Dirs[dir].Dx * c.Def.Reach, oz = c.Tz + Dirs[dir].Dz * c.Def.Reach;
                if ((uint)ox >= (uint)cols || (uint)oz >= (uint)rows) continue;
                int o = oz * cols + ox;
                int srcCm = hasRelief ? ConstructHeight.LogisticsPortCm(_map, c) : 0;
                if (AcceptsFromEndpoint(tiles, dir, o, srcCm, allGround, inHalf) && _feeders[o] < byte.MaxValue) _feeders[o]++;
            }

            // The Intake outfeed feeds its tile from behind so a side belt cannot bend it away from the chute.
            int outfeedTile = OutfeedTile;
            if (outfeedTile >= 0 && tiles[outfeedTile] is { } outBelt && outBelt.Def.Carries
                && (outBelt.Rotation & 3) == OutfeedRotation && ReachesFromIntake(outfeedTile, allGround, inHalf))
                _feedDirs[outfeedTile] |= (byte)(1 << OutfeedRotation);

            // Derive each belt tile's entry direction (Factorio auto-corner rule) and segment continuation links (_from).
            for (int bi = 0; bi < beltCount; bi++)
            {
                int t = _belts[bi];
                var a = tiles[t]!;
                int outDir = a.Rotation & 3;
                var beh = a.Def.Behaviour;
                if (beh != BuildingBehaviour.Belt || a.Def.Ramp) _inDir[t] = outDir;
                else _inDir[t] = ResolveInDir(outDir, _feedDirs[t]);

                if (beh == BuildingBehaviour.Belt)
                {
                    int to = _feedsTo[t];
                    if (to >= 0 && _feeders[to] == 1 && a.Def == tiles[to]!.Def)
                        _from[to] = t;
                }
            }

            for (int bi = 0; bi < beltCount; bi++)
            {
                int t = _belts[bi];
                if (_from[t] < 0) Walk(t, tiles);
            }
            // What is left are loops: each one's head is its lowest tile.
            for (int bi = 0; bi < beltCount; bi++)
            {
                int t = _belts[bi];
                if (_segOf[t] == null) Walk(t, tiles);
            }

            int segCount = _segments.Count;
            for (int si = 0; si < segCount; si++)
            {
                var s = _segments[si];
                if (!_reusedFlags[si]) BuildGeometry(s, tiles);
                int lastTile = s.Tiles[s.Tiles.Count - 1];
                var last = tiles[lastTile]!;
                int frontTile = FrontOfFast(lastTile, last.Rotation, cols, rows);
                s.FrontTile = frontTile;
                if (last.Def.Behaviour == BuildingBehaviour.Splitter)
                {
                    // Doc 04 §2.3: up to three outputs, round-robin.
                    s.Splitter = last;
                    int r = last.Rotation & 3;
                    int ltz = lastTile / cols, ltx = lastTile - ltz * cols;
                    int outLvl = allGround ? 0 : outHalf![lastTile];
                    for (int port = 0; port < 3; port++)
                    {
                        int dir = port == 0 ? r : (port == 1 ? (r + 3) & 3 : (r + 1) & 3);
                        int ox = ltx + Dirs[dir].Dx, oz = ltz + Dirs[dir].Dz;
                        if ((uint)ox >= (uint)cols || (uint)oz >= (uint)rows) continue;
                        int o = oz * cols + ox;
                        bool connects;
                        if (!hasRelief)
                        {
                            connects = AcceptsFromFast(tiles, dir, o, outLvl, allGround, inHalf);
                        }
                        else
                        {
                            var ob = tiles[o];
                            int oIn = allGround ? 0 : inHalf![o];
                            connects = ob != null && ob.Def.Carries && BeltLevels.AcceptsDir(ob, dir)
                                && ConstructHeight.BeltsConnectVertically(_map, last, lastTile, outLvl, ob, o, oIn);
                        }
                        if (!connects || _segOf[o] is not { } outSeg) continue;
                        s.Outs.Add(outSeg);
                        s.OutPorts.Add(port);
                    }
                    if (s.Outs.Count > 0) s.End = BeltEndKind.Split;
                }
                else if (_feedsTo[lastTile] >= 0)
                {
                    int to = _feedsTo[lastTile];
                    s.End = BeltEndKind.Belt;
                    s.Next = _segOf[to];
                    // A merger takes its inputs in turn: it knows them, back, left, right.
                    if (s.Next != null && tiles[s.Next.Head]!.Def.Behaviour == BuildingBehaviour.Merger) s.Next.Ins.Add(s);
                }
                else if (frontTile >= 0 && (hasRelief ? ((allGround ? 0 : outHalf![lastTile]) & 1) == 0 : (allGround || outHalf![lastTile] == 0)))
                {
                    int lastOutLvl = allGround ? 0 : outHalf![lastTile];
                    int beltOutCm = hasRelief ? ConstructHeight.BeltDeckCm(_map, lastTile, lastOutLvl) : 0;
                    var front = tiles[frontTile];
                    // An Address Sorter takes it at its input: into the tile it was built on, from behind, within reach.
                    if (front != null && front.Def.Behaviour == BuildingBehaviour.Sorter
                        && front.Tz * cols + front.Tx == frontTile && (last.Rotation & 3) == front.Facing
                        && (!hasRelief || ConstructHeight.WithinLogisticsReach(beltOutCm, ConstructHeight.LogisticsPortCm(_map, front))))
                    {
                        s.End = BeltEndKind.Sorter;
                        s.Sorter = SorterOf(front);
                    }
                    // A Depot (doc 04 §2.6 "belts can feed directly on any side"), within vertical reach.
                    else if (front != null && front.ContainerId > 0 && front.Def.Container?.BeltAccess == "any_side"
                        && (!hasRelief || ConstructHeight.WithinLogisticsReach(beltOutCm, ConstructHeight.LogisticsPortCm(_map, front))))
                    {
                        s.End = BeltEndKind.Container;
                        s.ContainerId = front.ContainerId;
                    }
                    // A pipe inlet takes it from behind, within vertical reach (doc 04 §2.2).
                    else if (front != null && front.Def.PipeRole == PipeRole.Inlet && (last.Rotation & 3) == front.Facing
                        && (!hasRelief || ConstructHeight.WithinLogisticsReach(beltOutCm, ConstructHeight.LogisticsPortCm(_map, front))))
                    {
                        s.End = BeltEndKind.Inlet;
                    }
                    // A mailbox takes mail from a belt within vertical reach, not from one running over it.
                    else if (_mailboxAt.TryGetValue(frontTile, out int dest)
                        && (!hasRelief || (_map.GetDestination(dest) is { } md && ConstructHeight.WithinLogisticsReach(
                            beltOutCm, ConstructHeight.GroundPortCm(_map, md.MailboxX, md.MailboxZ)))))
                    {
                        s.End = BeltEndKind.Mailbox;
                        s.DestId = dest;
                    }
                }
                // The Intake's outfeed (doc 04 §2.6): a belt on its tile, facing away from the counter, is fed.
                int headTile = s.Head;
                var head = tiles[headTile]!;
                s.FromIntake = _feeders[headTile] == 0 && headTile == outfeedTile && (head.Rotation & 3) == OutfeedRotation
                    && ReachesFromIntake(headTile, allGround, inHalf);
            }

            for (int si = 0; si < _sorters.Count; si++)
            {
                var node = _sorters[si];
                var built = node.Built;
                int srcCm = hasRelief ? ConstructHeight.LogisticsPortCm(_map, built) : 0;
                for (int port = 0; port < SorterNode.Ports; port++)
                {
                    var (along, across, dir) = SorterNode.Port(port, built.Facing);
                    var (sx, sz) = Construct.TileOf(built.Tx, built.Tz, built.Facing, along, across);
                    int ox = sx + Dirs[dir].Dx, oz = sz + Dirs[dir].Dz;
                    if ((uint)ox >= (uint)cols || (uint)oz >= (uint)rows) continue;
                    int o = oz * cols + ox;
                    if (AcceptsFromEndpoint(tiles, dir, o, srcCm, allGround, inHalf)) node.Outs[port] = _segOf[o];
                }
            }

            // Items keep their tile and their proportional progress across it.
            // Reused segments own the exact same tiles (disjoint from all other old segments), so their items are handled in place below.
            ItemCount = 0;
            for (int oi = 0; oi < _oldSegments.Count; oi++)
            {
                var s = _oldSegments[oi];
                if (s.ReusedInCompile) continue;
                var oldItems = s.Items;
                for (int i = 0; i < oldItems.Count; i++)
                {
                    var it = oldItems[i];
                    s.Locate(it.Pos, it.Lane, out int k, out float frac);
                    int tile = s.Tiles[k];
                    var to = _segOf[tile];
                    if (to == null) { orphans?.Add(it); continue; }
                    int nk = _indexIn[tile];
                    var moved = it;
                    moved.Pos = to.TileStart(it.Lane, nk) + frac * to.TileLength(it.Lane, nk);
                    to.Items.Add(moved);
                }
            }

            for (int si = 0; si < segCount; si++)
            {
                var s = _segments[si];
                if (_reusedFlags[si])
                {
                    if (s.Items.Count > 0) MigrateAndClampReused(s, orphans);
                }
                else
                {
                    if (s.Items.Count > 0)
                    {
                        SortItems(s);
                        ClampItems(s, orphans);
                    }
                }
                ItemCount += s.Items.Count;
                if (changed != null)
                {
                    bool isChanged;
                    if (_reusedFlags[si])
                    {
                        isChanged = !SameEnd(_reusedEndSnaps[si], s);
                    }
                    else
                    {
                        var oldSeg = _oldByHead[s.Head];
                        isChanged = oldSeg == null || !SameKey(oldSeg, s);
                    }
                    if (isChanged)
                    {
                        s.ChangedIn = Compiles;
                        changed.Add(s);
                    }
                }
            }

            for (int oi = 0; oi < _oldSegments.Count; oi++) _oldByHead[_oldSegments[oi].Head] = null;
            _oldSegments.Clear();
            Version++;
            return true;
        }

        private static void MigrateAndClampReused(BeltSegment s, List<BeltItem>? orphans)
        {
            var items = s.Items;
            int count = items.Count;
            int n = s.Tiles.Count;
            if (!s.HasCorners)
            {
                const float tile = Tile;
                float total = n * tile;
                float prevPos = float.PositiveInfinity;
                bool needsSort = false;
                for (int i = 0; i < count; i++)
                {
                    var it = items[i];
                    float pos = it.Pos;
                    float movedPos;
                    if (pos <= 0f)
                    {
                        movedPos = (pos / tile) * tile;
                    }
                    else if (pos >= total)
                    {
                        movedPos = (n - 1) * tile + (1f + (pos - total) / tile) * tile;
                    }
                    else
                    {
                        int k = Math.Clamp((int)MathF.Floor(pos / tile), 0, n - 1);
                        movedPos = k * tile + ((pos - k * tile) / tile) * tile;
                    }
                    if (movedPos != pos) { it.Pos = movedPos; items[i] = it; }
                    if (movedPos > prevPos) needsSort = true;
                    prevPos = movedPos;
                }
                if (needsSort) SortItems(s);
                ClampItemsStraight(s, total, orphans);
                return;
            }

            int stride = n + 1;
            float[] ls = s.LaneStarts;
            int c0 = n - 1, c1 = n - 1, c2 = n - 1;
            float prevProg = float.PositiveInfinity;
            bool needsSortC = false;
            for (int i = 0; i < count; i++)
            {
                var it = items[i];
                byte lane = it.Lane;
                int li = lane <= LaneBoth ? lane : LaneBoth;
                int baseOff = li * stride;
                float pos = it.Pos;
                float total = ls[baseOff + n];
                if (pos <= 0f)
                {
                    float len0 = ls[baseOff + 1] - ls[baseOff];
                    float frac = pos / len0;
                    float newPos = ls[baseOff] + frac * len0;
                    if (newPos != pos) { it.Pos = newPos; items[i] = it; pos = newPos; }
                    float prog = pos <= 0f ? pos / len0 : s.TileProgress(pos, lane);
                    if (prog > prevProg) needsSortC = true;
                    prevProg = prog;
                    continue;
                }
                if (pos >= total)
                {
                    float startLast = ls[baseOff + n - 1];
                    float lenLast = total - startLast;
                    float frac = 1f + (pos - total) / lenLast;
                    float newPos = startLast + frac * lenLast;
                    if (newPos != pos) { it.Pos = newPos; items[i] = it; pos = newPos; }
                    float prog = pos >= total ? (n - 1) + (1f + (pos - total) / lenLast) : s.TileProgress(pos, lane);
                    if (prog > prevProg) needsSortC = true;
                    prevProg = prog;
                    continue;
                }
                ref int cur = ref (li == 0 ? ref c0 : ref (li == 1 ? ref c1 : ref c2));
                int k = cur;
                while (k > 0 && ls[baseOff + k] > pos) k--;
                while (k < n - 1 && ls[baseOff + k + 1] <= pos) k++;
                cur = k;
                float start = ls[baseOff + k];
                float nextStart = ls[baseOff + k + 1];
                float len = nextStart - start;
                float fracMid = (pos - start) / len;
                float movedPosMid = start + fracMid * len;
                float curProg;
                if (movedPosMid == pos)
                {
                    curProg = k + fracMid;
                }
                else
                {
                    it.Pos = movedPosMid;
                    items[i] = it;
                    if (movedPosMid >= start && movedPosMid < nextStart)
                        curProg = k + (movedPosMid - start) / len;
                    else
                        curProg = s.TileProgress(movedPosMid, lane);
                }
                if (curProg > prevProg) needsSortC = true;
                prevProg = curProg;
            }
            if (needsSortC) SortItems(s);
            ClampItemsCurved(s, ls, n, stride, orphans);
        }

        private static void ClampItems(BeltSegment s, List<BeltItem>? orphans)
        {
            if (!s.HasCorners) ClampItemsStraight(s, s.Tiles.Count * Tile, orphans);
            else ClampItemsCurved(s, s.LaneStarts, s.Tiles.Count, s.Tiles.Count + 1, orphans);
        }

        private static void ClampItemsStraight(BeltSegment s, float total, List<BeltItem>? orphans)
        {
            var items = s.Items;
            float f0 = total, f1 = total;
            bool clamped = false;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                byte lane = it.Lane;
                float limit = lane == LaneLeft ? f0 : (lane == LaneRight ? f1 : (f0 < f1 ? f0 : f1));
                float pos = it.Pos;
                bool modified = false;
                if (pos > limit) { pos = limit; it.Pos = pos; clamped = true; modified = true; }
                // Its rear may still hang behind the head (it has just come on); its front may not.
                if (pos < -1e-4f) { orphans?.Add(it); items.RemoveAt(i--); continue; }
                if (modified) items[i] = it;
                float rear = pos - it.Length;
                if (lane == LaneLeft) { if (rear < f0) f0 = rear; }
                else if (lane == LaneRight) { if (rear < f1) f1 = rear; }
                else
                {
                    if (rear < f0) f0 = rear;
                    if (rear < f1) f1 = rear;
                }
            }
            if (clamped) SortItems(s);
        }

        private static void ClampItemsCurved(BeltSegment s, float[] ls, int n, int stride, List<BeltItem>? orphans)
        {
            var items = s.Items;
            float f0 = ls[n];
            float f1 = ls[stride + n];
            bool clamped = false;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                byte lane = it.Lane;
                float limit;
                if (lane == LaneLeft) limit = f0;
                else if (lane == LaneRight) limit = f1;
                else
                {
                    float l0 = s.ConvertPos(f0, LaneLeft, LaneBoth);
                    float l1 = s.ConvertPos(f1, LaneRight, LaneBoth);
                    limit = Math.Min(ls[2 * stride + n], Math.Min(l0, l1));
                }
                float pos = it.Pos;
                bool modified = false;
                if (pos > limit) { pos = limit; it.Pos = pos; clamped = true; modified = true; }
                // Its rear may still hang behind the head (it has just come on); its front may not.
                if (pos < -1e-4f) { orphans?.Add(it); items.RemoveAt(i--); continue; }
                if (modified) items[i] = it;
                float rear = pos - it.Length;
                if (lane == LaneLeft) { if (rear < f0) f0 = rear; }
                else if (lane == LaneRight) { if (rear < f1) f1 = rear; }
                else
                {
                    float r0 = s.ConvertPos(rear, LaneBoth, LaneLeft);
                    float r1 = s.ConvertPos(rear, LaneBoth, LaneRight);
                    if (r0 < f0) f0 = r0;
                    if (r1 < f1) f1 = r1;
                }
            }
            if (clamped) SortItems(s);
        }

        private void BuildGeometry(BeltSegment s, Construct?[] tiles)
        {
            int n = s.Tiles.Count;
            bool anyCorner = false;
            for (int k = 0; k < n; k++)
            {
                int tile = s.Tiles[k];
                var c = tiles[tile];
                if (c != null && TurnOf(_inDir[tile], c.Rotation & 3) != TurnNone) { anyCorner = true; break; }
            }
            s.HasCorners = anyCorner;
            if (!anyCorner)
            {
                s.TileInDirs = Array.Empty<byte>();
                s.TileTurns = Array.Empty<sbyte>();
                s.LaneStarts = Array.Empty<float>();
                return;
            }
            s.TileInDirs = new byte[n];
            s.TileTurns = new sbyte[n];
            int stride = n + 1;
            s.LaneStarts = new float[3 * stride];
            for (int k = 0; k < n; k++)
            {
                int tile = s.Tiles[k];
                var c = tiles[tile];
                int outDir = c != null ? c.Rotation & 3 : 0;
                int inDir = _inDir[tile];
                sbyte turn = TurnOf(inDir, outDir);
                s.TileInDirs[k] = (byte)inDir;
                s.TileTurns[k] = turn;
                for (byte lane = 0; lane <= LaneBoth; lane++)
                    s.LaneStarts[lane * stride + k + 1] = s.LaneStarts[lane * stride + k] + TileLaneLength(turn, lane);
            }
        }

        private void Walk(int start, Construct?[] tiles)
        {
            float speed = tiles[start]!.Def.Speed;
            var oldSeg = _oldByHead[start];
            if (oldSeg != null && oldSeg.Speed == speed)
            {
                var oldTiles = oldSeg.Tiles;
                int oldCount = oldTiles.Count;
                bool oldHasCorners = oldSeg.HasCorners;
                var oldInDirs = oldSeg.TileInDirs;
                var oldTurns = oldSeg.TileTurns;

                _walkTiles.Clear();
                int t = start;
                int k = 0;
                bool anyCorner = false;
                bool match = true;
                while (t >= 0 && _segOf[t] == null)
                {
                    _segOf[t] = oldSeg;
                    _indexIn[t] = k;
                    _walkTiles.Add(t);
                    if (match)
                    {
                        if (k >= oldCount || oldTiles[k] != t)
                        {
                            match = false;
                        }
                        else
                        {
                            int inDir = _inDir[t];
                            int outDir = tiles[t]!.Rotation & 3;
                            sbyte turn = TurnOf(inDir, outDir);
                            if (turn != TurnNone) anyCorner = true;
                            if (oldHasCorners)
                            {
                                if (oldInDirs[k] != (byte)inDir || oldTurns[k] != turn) match = false;
                            }
                            else if (turn != TurnNone)
                            {
                                match = false;
                            }
                        }
                    }
                    k++;
                    int to = _feedsTo[t];
                    if (to < 0 || _from[to] != t) break;
                    t = to;
                }
                if (match && k == oldCount && anyCorner == oldHasCorners)
                {
                    int segIdx = _segments.Count;
                    EnsureSegScratch(segIdx + 1);
                    _reusedFlags[segIdx] = true;
                    _reusedEndSnaps[segIdx] = SnapshotEnd(oldSeg);
                    ResetSegmentForReuse(oldSeg);
                    oldSeg.ReusedInCompile = true;
                    _segments.Add(oldSeg);
                    return;
                }

                var fresh = new BeltSegment { Speed = speed };
                int cnt = _walkTiles.Count;
                if (fresh.Tiles.Capacity < cnt) fresh.Tiles.Capacity = cnt;
                for (int i = 0; i < cnt; i++)
                {
                    int wt = _walkTiles[i];
                    _segOf[wt] = fresh;
                    fresh.Tiles.Add(wt);
                }
                int idx = _segments.Count;
                EnsureSegScratch(idx + 1);
                _reusedFlags[idx] = false;
                _segments.Add(fresh);
                return;
            }

            var s = new BeltSegment { Speed = speed };
            int cur = start;
            while (cur >= 0 && _segOf[cur] == null)
            {
                _segOf[cur] = s;
                _indexIn[cur] = s.Tiles.Count;
                s.Tiles.Add(cur);
                int to = _feedsTo[cur];
                if (to < 0 || _from[to] != cur) break;
                cur = to;
            }
            int sIdx = _segments.Count;
            EnsureSegScratch(sIdx + 1);
            _reusedFlags[sIdx] = false;
            _segments.Add(s);
        }

        private static float LimitFor(BeltSegment s, Span<float> frontier, byte lane)
        {
            if (lane != LaneBoth) return frontier[lane];
            if (!s.HasCorners) return Math.Min(frontier[0], frontier[1]);
            float l0 = s.ConvertPos(frontier[0], LaneLeft, LaneBoth);
            float l1 = s.ConvertPos(frontier[1], LaneRight, LaneBoth);
            return Math.Min(s.LaneLength(LaneBoth), Math.Min(l0, l1));
        }

        private static void SetFrontierFor(BeltSegment s, Span<float> frontier, byte lane, float rear)
        {
            if (lane != LaneBoth)
            {
                frontier[lane] = Math.Min(frontier[lane], rear);
                return;
            }
            if (!s.HasCorners)
            {
                frontier[0] = Math.Min(frontier[0], rear);
                frontier[1] = Math.Min(frontier[1], rear);
                return;
            }
            frontier[0] = Math.Min(frontier[0], s.ConvertPos(rear, LaneBoth, LaneLeft));
            frontier[1] = Math.Min(frontier[1], s.ConvertPos(rear, LaneBoth, LaneRight));
        }

        private static float TileProgressCursor(float[] ls, int n, int stride, float pos, byte lane, ref int c0, ref int c1, ref int c2)
        {
            int li = lane <= LaneBoth ? lane : LaneBoth;
            int baseOff = li * stride;
            if (pos <= 0f) return pos / (ls[baseOff + 1] - ls[baseOff]);
            float len = ls[baseOff + n];
            if (pos >= len) return (n - 1) + (1f + (pos - len) / (len - ls[baseOff + n - 1]));
            ref int cur = ref (li == 0 ? ref c0 : ref (li == 1 ? ref c1 : ref c2));
            int k = cur;
            while (k > 0 && ls[baseOff + k] > pos) k--;
            while (k < n - 1 && ls[baseOff + k + 1] <= pos) k++;
            cur = k;
            float start = ls[baseOff + k];
            return k + (pos - start) / (ls[baseOff + k + 1] - start);
        }

        private static void SortItems(BeltSegment s)
        {
            // Nearly sorted already: an insertion sort, stable, front first (by cross-section progress across lanes).
            var items = s.Items;
            int count = items.Count;
            if (count <= 1) return;
            if (!s.HasCorners)
            {
                float prev = items[0].Pos;
                for (int i = 1; i < count; i++)
                {
                    float pos = items[i].Pos;
                    if (prev >= pos) { prev = pos; continue; }
                    var it = items[i];
                    int j = i - 1;
                    while (j >= 0 && items[j].Pos < pos) { items[j + 1] = items[j]; j--; }
                    items[j + 1] = it;
                }
                return;
            }
            int n = s.Tiles.Count;
            int stride = n + 1;
            float[] ls = s.LaneStarts;
            int c0 = n - 1, c1 = n - 1, c2 = n - 1;
            float prevProg = TileProgressCursor(ls, n, stride, items[0].Pos, items[0].Lane, ref c0, ref c1, ref c2);
            for (int i = 1; i < count; i++)
            {
                var it = items[i];
                float prog = TileProgressCursor(ls, n, stride, it.Pos, it.Lane, ref c0, ref c1, ref c2);
                if (prevProg >= prog) { prevProg = prog; continue; }
                int j = i - 1;
                while (j >= 0 && s.TileProgress(items[j].Pos, items[j].Lane) < prog) { items[j + 1] = items[j]; j--; }
                items[j + 1] = it;
            }
        }

        /// <summary>
        /// One tick: every item moves on at its segment's speed (times <paramref name="speedMult"/>)
        /// up to the one ahead in its lane or the segment's end. With a sink, the front items at an
        /// end then go on to the next segment or into the mailbox, if there is room.
        /// </summary>
        public void Step(float dt, IBeltSink? sink, uint tick = 0, float speedMult = 1f)
        {
            Span<float> frontier = stackalloc float[2];
            foreach (var s in _segments)
            {
                bool pushed = s.PushTicks > 0;
                if (pushed) s.PushTicks--;
                if (s.Items.Count == 0) continue;
                float step = s.Speed * speedMult * (pushed ? PushMultiplier : 1f) * dt;
                frontier[0] = s.LaneLength(LaneLeft);
                frontier[1] = s.LaneLength(LaneRight);
                var items = s.Items;
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    float limit = LimitFor(s, frontier, it.Lane);
                    if (it.Pos < limit) it.Pos = Math.Min(it.Pos + step, limit);
                    items[i] = it;
                    SetFrontierFor(s, frontier, it.Lane, it.Pos - it.Length);
                }
                SortItems(s);
            }
            if (sink == null)
            {
                // A client wraps a ring nothing else feeds as the server does: no event says so (design choice 204).
                foreach (var s in _segments)
                    if (IsRing(s)) WrapRing(s);
                return;
            }
            foreach (var s in _segments) HandOff(s, sink, tick);
            foreach (var node in _sorters) StepSorter(node, sink, tick);
        }

        /// <summary>
        /// Computes each item's sub-tick interpolated front position <paramref name="aheadSeconds"/> into the
        /// upcoming tick using the exact same per-lane frontier, speed multiplier, and push multiplier as
        /// <see cref="Step"/>. Resting items backed up behind the segment end or behind another resting item
        /// stay strictly stationary instead of extrapolating into the item ahead and snapping back at 30 Hz.
        /// </summary>
        public void PreviewFrontPositions(BeltSegment s, float aheadSeconds, float speedMult, Span<float> frontOut)
        {
            var items = s.Items;
            int count = Math.Min(items.Count, frontOut.Length);
            if (count == 0) return;
            float step = aheadSeconds > 0f
                ? s.Speed * speedMult * (s.PushTicks > 0 ? PushMultiplier : 1f) * aheadSeconds
                : 0f;
            Span<float> frontier = stackalloc float[2];
            frontier[0] = s.LaneLength(LaneLeft);
            frontier[1] = s.LaneLength(LaneRight);
            for (int i = 0; i < count; i++)
            {
                var it = items[i];
                float limit = LimitFor(s, frontier, it.Lane);
                float pos = step > 0f && it.Pos < limit ? Math.Min(it.Pos + step, limit) : it.Pos;
                frontOut[i] = pos;
                SetFrontierFor(s, frontier, it.Lane, pos - it.Length);
            }
        }

        /// <summary>The sorters' rate as a share of their defs' (doc 10 §4.2 Postmaster's Eye); the server sets it each tick.</summary>
        public float SorterThroughputMult { get; set; } = 1f;

        /// <summary>Doc 04 §2.4: one piece at a time, at the sorter's rate, out by the first filter it matches.</summary>
        private void StepSorter(SorterNode node, IBeltSink sink, uint tick)
        {
            if (node.Buffer.Count == 0 || tick < node.NextTick) return;
            var mail = node.Buffer[0];
            int port = node.PortFor(mail);
            // Its way out is full, or there is none: it waits, and the buffer fills behind it.
            if (port < 0 || !TryInsert(node.Outs[port]!, mail, out var item)) return;
            node.Buffer.RemoveAt(0);
            if (port == SorterNode.Overflow) node.Overflowed++;
            else node.Sorted++;
            node.NextTick = tick + Math.Max(1u, SimConstants.SecondsToTicks(1.0 / (node.Built.Def.Throughput * SorterThroughputMult)));
            sink.Sorted(node, port, node.Outs[port]!, item);
        }

        private static bool AtEnd(BeltSegment s, in BeltItem it) => it.Pos >= s.LaneLength(it.Lane) - 1e-4f;

        private void HandOff(BeltSegment s, IBeltSink sink, uint tick)
        {
            // At most one front item per lane is at the end; look at the first few.
            for (int i = 0; i < s.Items.Count && i < 2; i++)
            {
                var it = s.Items[i];
                if (!AtEnd(s, it)) break;
                bool gone = false;
                switch (s.End)
                {
                    case BeltEndKind.Belt when IsRing(s):
                        WrapRing(s);
                        return;
                    case BeltEndKind.Belt when s.Next != null:
                    {
                        var next = s.Next;
                        byte lane = EntryLane(s, next, it.Lane);
                        if (next == s && !RoomRound(s, i, lane)) break;
                        if (next != s && !next.HasRoom(lane, it.Length)) break;
                        // A merger (doc 04 §2.3) takes its inputs in turn: another's turn holds this one
                        // back if that one has mail waiting at its end.
                        int input = next.Ins.IndexOf(s);
                        if (input >= 0 && next.Ins.Count > 1)
                        {
                            var turn = next.Ins[next.NextIn % next.Ins.Count];
                            if (turn != s && Waiting(turn)) break;
                            next.NextIn = (input + 1) % next.Ins.Count;
                        }
                        Hand(s, i, it, next, lane, sink);
                        gone = true;
                        break;
                    }
                    case BeltEndKind.Sorter when s.Sorter != null:
                    {
                        var node = s.Sorter;
                        if (node.Buffer.Count >= node.Built.Def.BufferSize) break;
                        s.Items.RemoveAt(i);
                        ItemCount--;
                        node.Buffer.Add(it.Mail);
                        sink.Took(s, it);
                        gone = true;
                        break;
                    }
                    case BeltEndKind.Split:
                    {
                        // Round-robin over the outputs, skipping those with no room (doc 04 §2.3);
                        // with filters, over those that catch it, else over those that have none.
                        bool caught = Caught(s, it.Mail);
                        for (int k = 0; k < s.Outs.Count && !gone; k++)
                        {
                            int turn = caught || s.Splitter == null ? s.NextOut : s.NextOutRest;
                            int o = (turn + k) % s.Outs.Count;
                            if (!Takes(s, o, it.Mail, caught)) continue;
                            var next = s.Outs[o];
                            byte lane = EntryLane(s, next, it.Lane);
                            if (!next.HasRoom(lane, it.Length)) continue;
                            if (caught || s.Splitter == null) s.NextOut = (o + 1) % s.Outs.Count;
                            else s.NextOutRest = (o + 1) % s.Outs.Count;
                            Hand(s, i, it, next, lane, sink);
                            gone = true;
                        }
                        break;
                    }
                    case BeltEndKind.None:
                        // Doc 04 §3.1: a parked truck's rear on the tile in front loads from a belt within vertical reach.
                        if (s.FrontTile < 0) break;
                        int lastOut = OutLevel(s.Tiles[s.Tiles.Count - 1]);
                        if (_map.Relief == null ? lastOut != 0 : (lastOut & 1) != 0) break;
                        if (!sink.TryLoad(s, it)) break;
                        s.Items.RemoveAt(i);
                        ItemCount--;
                        gone = true;
                        break;
                    case BeltEndKind.Inlet:
                        if (!sink.TryInlet(s, it)) break;
                        s.Items.RemoveAt(i);
                        ItemCount--;
                        gone = true;
                        break;
                    case BeltEndKind.Container:
                        if (!sink.TryStore(s, it)) break;
                        s.Items.RemoveAt(i);
                        ItemCount--;
                        gone = true;
                        break;
                    case BeltEndKind.Mailbox:
                        if (tick < s.NextInsertTick) break;
                        if (!sink.TryDeliver(s, it)) break;
                        s.Items.RemoveAt(i);
                        ItemCount--;
                        gone = true;
                        break;
                }
                if (gone) i--;
            }
        }

        // --- inserters (doc 04 §2.5) ---------------------------------------------------------------

        /// <summary>The tile <paramref name="reach"/> tiles on from <paramref name="tile"/> the way <paramref name="rotation"/> faces; -1 off the map.</summary>
        private int Ahead(int tile, int rotation, int reach)
        {
            for (int i = 0; i < reach && tile >= 0; i++) tile = FrontOf(tile, rotation);
            return tile;
        }

        /// <summary>
        /// The segment an inserter or pipe outlet on (tx, tz) facing <paramref name="facing"/> puts mail on:
        /// the one headed at the tile it reaches in front (a Long Inserter's two on), within vertical reach,
        /// taking mail from that way; null for none.
        /// </summary>
        public BeltSegment? FedBy(int tx, int tz, int facing, int reach = 1)
        {
            int o = Ahead(TileIndex(tx, tz), facing, reach);
            if (o < 0) return null;
            var b = BeltOn(o);
            if (b == null || !BeltLevels.AcceptsDir(b, facing & 3)) return null;
            int inLvl = InLevel(o);
            if (_map.Relief == null)
            {
                if (inLvl != 0) return null;
            }
            else
            {
                if ((inLvl & 1) != 0) return null;
                var src = _field.At(tx, tz);
                int srcCm = src != null
                    ? ConstructHeight.LogisticsPortCm(_map, src)
                    : ConstructHeight.GroundPortCm(_map, Run.BuildRules.TileCentre(tx), Run.BuildRules.TileCentre(tz));
                if (!ConstructHeight.WithinLogisticsReach(srcCm, ConstructHeight.BeltDeckCm(_map, o, inLvl))) return null;
            }
            var s = _segOf[o];
            return s != null && s.Head == o ? s : null;
        }

        /// <summary>
        /// The segment whose end an inserter on (tx, tz) facing <paramref name="facing"/> takes
        /// from: the belt behind it running into it (or for a Long Inserter the belt two behind
        /// running into the tile between), within vertical reach.
        /// </summary>
        public BeltSegment? EndingAt(int tx, int tz, int facing, int reach = 1)
        {
            int self = TileIndex(tx, tz);
            int into = Ahead(self, (facing + 2) & 3, reach - 1);
            int back = Ahead(self, (facing + 2) & 3, reach);
            if (back < 0) return null;
            var s = _segOf[back];
            if (s == null || s.Tiles[s.Tiles.Count - 1] != back || s.FrontTile != into) return null;
            int outLvl = OutLevel(back);
            if (_map.Relief == null) return outLvl == 0 ? s : null;
            if ((outLvl & 1) != 0) return null;
            var src = _field.At(tx, tz);
            int srcCm = src != null
                ? ConstructHeight.LogisticsPortCm(_map, src)
                : ConstructHeight.GroundPortCm(_map, Run.BuildRules.TileCentre(tx), Run.BuildRules.TileCentre(tz));
            return ConstructHeight.WithinLogisticsReach(srcCm, ConstructHeight.BeltDeckCm(_map, back, outLvl)) ? s : null;
        }

        /// <summary>The piece waiting at a segment's very end, if one is.</summary>
        public static bool FrontWaiting(BeltSegment s, out BeltItem item)
        {
            item = default;
            if (!Waiting(s)) return false;
            item = s.Items[0];
            return true;
        }

        /// <summary>Takes a segment's front piece off it (an inserter's grab).</summary>
        public void TakeFront(BeltSegment s)
        {
            s.Items.RemoveAt(0);
            ItemCount--;
        }

        /// <summary>Takes the item at <paramref name="index"/> off a segment (a carrier picking mail off a belt).</summary>
        public void TakeAt(BeltSegment s, int index)
        {
            s.Items.RemoveAt(index);
            ItemCount--;
        }

        /// <summary>
        /// Finds the piece of mail to pick off belt tile <paramref name="tileIndex"/> of <paramref name="seg"/>:
        /// prefers items whose visual centre lies on that tile, falling back to items whose body overlaps it;
        /// picks the front-most piece (highest cross-section progress), breaking near-ties by world distance
        /// to (<paramref name="nearX"/>, <paramref name="nearZ"/>) and then lowest mail id.
        /// </summary>
        public bool FindItemOnTile(BeltSegment seg, int tileIndex, float nearX, float nearZ, out int itemIndex)
        {
            itemIndex = -1;
            if (tileIndex < 0 || tileIndex >= seg.Tiles.Count || seg.Items.Count == 0) return false;
            if (FindOnTilePass(seg, tileIndex, nearX, nearZ, byCenter: true, out itemIndex)) return true;
            return FindOnTilePass(seg, tileIndex, nearX, nearZ, byCenter: false, out itemIndex);
        }

        private bool FindOnTilePass(BeltSegment seg, int tileIndex, float nearX, float nearZ, bool byCenter, out int bestIndex)
        {
            bestIndex = -1;
            float bestProg = float.MinValue;
            float bestDistSq = float.MaxValue;
            uint bestId = uint.MaxValue;
            for (int i = 0; i < seg.Items.Count; i++)
            {
                var it = seg.Items[i];
                float center = MathF.Max(0f, it.Pos - it.Length * 0.5f);
                if (byCenter)
                {
                    seg.Locate(center, it.Lane, out int midTile, out _);
                    if (midTile != tileIndex) continue;
                }
                else
                {
                    float start = seg.TileStart(it.Lane, tileIndex);
                    float end = start + seg.TileLength(it.Lane, tileIndex);
                    float rear = it.Pos - it.Length;
                    if (it.Pos <= start + 1e-3f || rear >= end - 1e-3f) continue;
                }
                float prog = seg.TileProgress(it.Pos, it.Lane);
                PointAt(seg, center, it.Lane, out float ix, out float iz, out _);
                float dx = ix - nearX, dz = iz - nearZ;
                float distSq = dx * dx + dz * dz;
                bool better;
                if (bestIndex < 0) better = true;
                else if (prog > bestProg + 0.05f) better = true;
                else if (bestProg > prog + 0.05f) better = false;
                else if (distSq < bestDistSq - 1e-4f) better = true;
                else if (bestDistSq < distSq - 1e-4f) better = false;
                else better = it.Mail.Id < bestId;
                if (better)
                {
                    bestIndex = i;
                    bestProg = prog;
                    bestDistSq = distSq;
                    bestId = it.Mail.Id;
                }
            }
            return bestIndex >= 0;
        }

        /// <summary>A splitter: whether one of its outputs with a belt has a filter that catches the piece.</summary>
        private static bool Caught(BeltSegment s, in MailItem mail)
        {
            if (s.Splitter == null) return false;
            foreach (int port in s.OutPorts)
                if (s.Splitter.Filter(port, 0).Matches(mail)) return true;
            return false;
        }

        /// <summary>A splitter's output takes a piece: one its filter catches, or, when none does, one with no filter.</summary>
        private static bool Takes(BeltSegment s, int o, in MailItem mail, bool caught)
        {
            if (s.Splitter == null) return true;
            var filter = s.Splitter.Filter(s.OutPorts[o], 0);
            return caught ? filter.Matches(mail) : filter.IsEmpty;
        }

        private static void Hand(BeltSegment s, int i, BeltItem it, BeltSegment next, byte lane, IBeltSink sink)
        {
            s.Items.RemoveAt(i);
            it.Pos = 0f;
            it.Lane = lane;
            next.Items.Add(it);
            SortItems(next);
            sink.Moved(s, next, it);
        }

        /// <summary>A loop no other segment feeds (its head is no merger): both ends wrap its letters alike.</summary>
        private static bool IsRing(BeltSegment s) => s.Next == s && s.Ins.Count == 0 && s.End == BeltEndKind.Belt;

        /// <summary>
        /// Round a loop a letter stays where it is, its front now at the head: the rearmost of its lane must be clear
        /// of the head, not a letter's length past it (design choice 201: that let a ring's seam pass a letter only
        /// every 2 lengths, half a second at 2 m/s).
        /// </summary>
        private static bool RoomRound(BeltSegment s, int i, byte lane)
        {
            float rear = s.LaneLength(lane);
            for (int k = 0; k < s.Items.Count; k++)
            {
                if (k == i || !SharesLane(s.Items[k].Lane, lane)) continue;
                float r = s.Items[k].Pos - s.Items[k].Length;
                if (s.Items[k].Lane != lane) r = s.ConvertPos(r, s.Items[k].Lane, lane);
                rear = Math.Min(rear, r);
            }
            return rear >= -1e-4f;
        }

        /// <summary>A ring's front letters (one a lane at most) that have room round go on at its head, in their lanes.</summary>
        private static void WrapRing(BeltSegment s)
        {
            for (int i = 0; i < s.Items.Count && i < 2; i++)
            {
                var it = s.Items[i];
                if (!AtEnd(s, it)) break;
                if (!RoomRound(s, i, it.Lane)) continue;
                s.Items.RemoveAt(i--);
                it.Pos = 0f;
                s.Items.Add(it);
                SortItems(s);
            }
        }

        /// <summary>True if a segment has mail at its very end.</summary>
        private static bool Waiting(BeltSegment s) => s.Items.Count > 0 && AtEnd(s, s.Items[0]);

        /// <summary>
        /// The lane mail goes on at the next segment's head: its own coming in straight (or round a
        /// corner whose entry faces the feeder), the lane on the side it comes from when it comes in
        /// from the side of a straight belt (design choice 94). Cargo takes both lanes wherever it goes.
        /// </summary>
        public byte EntryLane(BeltSegment from, BeltSegment to, byte lane)
        {
            // Round a loop's seam it is the same run (design choice 201): its head is a corner, not a side feed.
            if (lane == LaneBoth || from == to) return lane;
            var head = BeltOn(to.Head);
            int f = DirTo(from.Tiles[from.Tiles.Count - 1], to.Head);
            if (head == null || f < 0) return lane;
            int d = _inDir[to.Head];
            if (d == f) return lane;
            // The feeder stands behind the head's tile, towards −f; the head's left is (Dz, −Dx).
            bool fromLeft = -Dirs[f].Dx == Dirs[d].Dz && -Dirs[f].Dz == -Dirs[d].Dx;
            return fromLeft ? LaneLeft : LaneRight;
        }

        /// <summary>The lane an item of a kind is put on at a segment's head; false if neither has room.</summary>
        public static bool PickLane(BeltSegment s, MailKindDef kind, out byte lane)
        {
            float length = kind.BeltLength;
            if (kind.BeltLanes >= 2)
            {
                lane = LaneBoth;
                return s.HasRoom(LaneBoth, length);
            }
            for (int k = 0; k < 2; k++)
            {
                lane = (byte)((s.NextLane + k) & 1);
                if (s.HasRoom(lane, length)) return true;
            }
            lane = 0;
            return false;
        }

        /// <summary>Puts a piece of mail on a segment's head; false (nothing done) without room.</summary>
        public bool TryInsert(BeltSegment s, in MailItem mail, out BeltItem item)
        {
            var kind = _content.MailKinds[mail.Kind];
            item = default;
            if (!PickLane(s, kind, out byte lane)) return false;
            item = new BeltItem { Mail = mail, Pos = 0f, Lane = lane, Length = kind.BeltLength };
            s.Items.Add(item);
            SortItems(s);
            if (lane != LaneBoth) s.NextLane = (byte)((lane + 1) & 1);
            ItemCount++;
            return true;
        }

        // --- the client's mirror ------------------------------------------------------------------

        /// <summary>A client: an item the server put on a segment.</summary>
        public void Add(BeltSegment s, in BeltItem item)
        {
            RemoveMail(item.Mail.Id);
            s.Items.Add(item);
            SortItems(s);
            ItemCount++;
        }

        /// <summary>A client: the server's whole state of a segment.</summary>
        public void SetItems(BeltSegment s, List<BeltItem> items)
        {
            foreach (var it in items) RemoveMail(it.Mail.Id);
            ItemCount -= s.Items.Count;
            s.Items.Clear();
            s.Items.AddRange(items);
            SortItems(s);
            ItemCount += s.Items.Count;
        }

        /// <summary>The item carrying a piece of mail, wherever it rides; null if on no belt.</summary>
        public BeltItem? Find(uint mailId)
        {
            foreach (var s in _segments)
                foreach (var it in s.Items)
                    if (it.Mail.Id == mailId) return it;
            return null;
        }

        /// <summary>Takes a piece of mail off whichever belt it is on; false if it is on none.</summary>
        public bool RemoveMail(uint mailId)
        {
            foreach (var s in _segments)
                for (int i = 0; i < s.Items.Count; i++)
                    if (s.Items[i].Mail.Id == mailId)
                    {
                        s.Items.RemoveAt(i);
                        ItemCount--;
                        return true;
                    }
            return false;
        }

        /// <summary>A carrier pushes the segment a tile is on (doc 04 §2.1): it runs faster for <see cref="PushTickCount"/> ticks; null without a belt there.</summary>
        public BeltSegment? Push(int tx, int tz)
        {
            var s = SegmentAt(tx, tz);
            if (s != null) s.PushTicks = Math.Max(s.PushTicks, PushTickCount);
            return s;
        }

        /// <summary>Everything off every belt (a run's end); the items are handed back.</summary>
        public List<BeltItem> Clear()
        {
            var all = new List<BeltItem>();
            foreach (var s in _segments)
            {
                all.AddRange(s.Items);
                s.Items.Clear();
            }
            foreach (var node in _sorters)
            {
                foreach (var mail in node.Buffer) all.Add(new BeltItem { Mail = mail });
                node.Buffer.Clear();
                node.Sorted = node.Overflowed = 0;
            }
            ItemCount = 0;
            return all;
        }

        /// <summary>
        /// What the server and a client compare (doc 06 §4 LaneChecksum): the count, and a hash of
        /// the items lane by lane in their order. Positions are left out: a client's lag behind the
        /// server's tick moves them, not which mail is where. Round a loop the order has no first:
        /// each lane is read from its lowest mail id on, so where the seam happens to be does not
        /// count (design choice 201).
        /// </summary>
        public static uint Checksum(BeltSegment s)
        {
            var h = Fnv32.Create();
            var items = s.Items;
            h.Add(items.Count);
            for (byte lane = 0; lane <= LaneBoth; lane++)
            {
                int start = 0;
                if (s.Next == s)
                {
                    uint lowest = uint.MaxValue;
                    for (int i = 0; i < items.Count; i++)
                        if (items[i].Lane == lane && items[i].Mail.Id < lowest) { lowest = items[i].Mail.Id; start = i; }
                }
                for (int k = 0; k < items.Count; k++)
                {
                    var it = items[(start + k) % items.Count];
                    if (it.Lane == lane) { h.Add((int)it.Mail.Id); h.Add(lane); }
                }
            }
            return h.Value;
        }

        /// <summary>
        /// The world position and continuous heading yaw (radians, Y-up where 0 faces East +X and −π/2 faces South +Z)
        /// of a point <paramref name="pos"/> metres along <paramref name="lane"/> of a segment, following smooth
        /// quarter-circle arcs around corner tiles.
        /// </summary>
        public void PointAt(BeltSegment s, float pos, byte lane, out float x, out float z, out float yaw)
        {
            float clamped = Math.Clamp(pos, 0f, s.LaneLength(lane));
            s.Locate(clamped, lane, out int k, out float t);
            t = Math.Clamp(t, 0f, 1f);
            int tile = s.Tiles[k];
            var c = BeltOn(tile);
            int outDir = c != null ? c.Rotation & 3 : 0;
            int inDir = s.HasCorners ? s.TileInDirs[k] : outDir;
            sbyte turn = s.HasCorners ? s.TileTurns[k] : TurnNone;
            float cx = (tile % _map.Cols + 0.5f) * Tile, cz = (tile / _map.Cols + 0.5f) * Tile;
            if (turn == TurnNone)
            {
                var (dx, dz) = Dirs[outDir];
                x = cx + dx * (t - 0.5f) * Tile;
                z = cz + dz * (t - 0.5f) * Tile;
                if (lane != LaneBoth)
                {
                    // Left of the way it runs is lane 0: (dz, −dx) turned from (dx, dz) on a y-up, z-south map.
                    float side = lane == LaneLeft ? 1f : -1f;
                    x += dz * LaneOffset * side;
                    z += -dx * LaneOffset * side;
                }
                yaw = MathF.Atan2(-dz, dx);
                return;
            }
            var (ux, uz) = Dirs[inDir];
            var (vx, vz) = Dirs[outDir];
            float h = Tile * 0.5f;
            float px = cx + (-ux + vx) * h, pz = cz + (-uz + vz) * h;
            float r = lane == LaneBoth ? h
                : ((turn == TurnLeft && lane == LaneLeft) || (turn == TurnRight && lane == LaneRight)) ? h - LaneOffset
                : h + LaneOffset;
            float theta = t * MathF.PI * 0.5f;
            float cos = MathF.Cos(theta), sin = MathF.Sin(theta);
            x = px + r * (-vx * cos + ux * sin);
            z = pz + r * (-vz * cos + uz * sin);
            float tx = ux * cos + vx * sin, tz = uz * cos + vz * sin;
            yaw = MathF.Atan2(-tz, tx);
        }
    }
}
