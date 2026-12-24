using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Sim.World
{
    /// <summary>Something a carrier built (doc 04 §1): one building on its tile (a Belt Ramp on two, an Address Sorter on four).</summary>
    public sealed class Construct
    {
        public BuildingDef Def { get; }
        public int Tx { get; }
        public int Tz { get; }
        /// <summary>Quarter turns, below the building's <see cref="BuildingDef.Rotations"/>.</summary>
        public byte Rotation { get; }
        public int Hp { get; internal set; }
        /// <summary>Its most HP: its def's, times the team's construct HP (doc 10 §4.4 Reinforced).</summary>
        public int MaxHp { get; internal set; }
        /// <summary>The container of a chest; 0 for what holds nothing.</summary>
        public uint ContainerId { get; }

        /// <summary>The middle of its tile (the one it was built on).</summary>
        public float X => (Tx + 0.5f) * SimConstants.TileSize;
        public float Z => (Tz + 0.5f) * SimConstants.TileSize;

        /// <summary>The middle of all its tiles: where a sorter's round body stands.</summary>
        public float CentreX
        {
            get
            {
                var (fx, _) = TileAt(Def.TileCount - 1);
                return (Tx + fx + 1) * 0.5f * SimConstants.TileSize;
            }
        }

        public float CentreZ
        {
            get
            {
                var (_, fz) = TileAt(Def.TileCount - 1);
                return (Tz + fz + 1) * 0.5f * SimConstants.TileSize;
            }
        }

        /// <summary>
        /// A sorter's or a splitter's filters (doc 04 §2.3, §2.4): slot by slot, each output's first slot, then each
        /// output's second, and so on (<see cref="BuildingDef.FilterSlots"/> of them); empty for what sorts nothing.
        /// The first slots lead, so a list of one filter an output (a route, the debug world's) is a whole setting.
        /// </summary>
        public MailFilter[] Filters { get; }

        public MailFilter Filter(int output, int slot) => Filters[FilterIndex(Def, output, slot)];

        /// <summary>Where the filter of a slot of an output stands in <see cref="Filters"/>.</summary>
        public static int FilterIndex(BuildingDef def, int output, int slot) => slot * def.FilterOutputs + output;
        /// <summary>A wall runs along X (false) or along Z (true).</summary>
        public bool AlongZ => (Rotation & 1) != 0;

        /// <summary>The way it faces: east, south, west, north (a ramp's up or down aside).</summary>
        public int Facing => Rotation & 3;

        /// <summary>
        /// Its <paramref name="i"/>-th tile, from 0 for the one it was built on to
        /// <see cref="BuildingDef.TileCount"/> − 1: on in the way it faces, then (a sorter) the
        /// same again one tile to the right of that way.
        /// </summary>
        public (int Tx, int Tz) TileAt(int i) => TileOf(Tx, Tz, Facing, i % Def.Length, i / Def.Length);

        /// <summary>The tile <paramref name="along"/> on and <paramref name="across"/> to the right of a building's own, turned so.</summary>
        public static (int Tx, int Tz) TileOf(int tx, int tz, int facing, int along, int across)
        {
            int f = facing & 3, r = (f + 1) & 3;
            return (tx + FacingDx[f] * along + FacingDx[r] * across, tz + FacingDz[f] * along + FacingDz[r] * across);
        }

        private static readonly int[] FacingDx = { 1, 0, -1, 0 }, FacingDz = { 0, 1, 0, -1 };

        /// <summary>Which of its tiles (tx, tz) is, −1 for none of them.</summary>
        public int IndexOf(int tx, int tz)
        {
            for (int i = 0; i < Def.TileCount; i++)
                if (TileAt(i) == (tx, tz)) return i;
            return -1;
        }

        public Construct(BuildingDef def, int tx, int tz, int rotation, int hp, uint containerId)
        {
            Def = def; Tx = tx; Tz = tz; Rotation = (byte)rotation; Hp = hp; ContainerId = containerId;
            Filters = def.FilterOutputs > 0 ? new MailFilter[def.FilterOutputs * def.FilterSlots] : Array.Empty<MailFilter>();
        }
    }

    /// <summary>
    /// What the carriers have built on a map, by tile. The server holds one, and every client
    /// mirrors it; the <see cref="WorldMap"/> itself (which a host's server and client share)
    /// never changes.
    ///
    /// A wall is two arms from the middle of its tile to the tile's edges, along the way it was
    /// turned; it grows a third or fourth arm towards a neighbouring wall that runs at it, so a
    /// corner and a T close by themselves. A chest is a round body in the middle of its tile.
    /// Whatever stands on a tile, the raiders' tile paths keep off it — but for spikes, which
    /// lie flat for everybody to walk over.
    /// </summary>
    public sealed class ConstructField
    {
        /// <summary>Arm bits of <see cref="Arms"/>: towards +X, +Z, −X, −Z.</summary>
        public const int ArmEast = 1, ArmSouth = 2, ArmWest = 4, ArmNorth = 8;

        private static readonly (int Dx, int Dz)[] ArmDirs = { (1, 0), (0, 1), (-1, 0), (0, -1) };

        private readonly WorldMap _map;
        private readonly Construct?[] _tiles;
        private readonly List<Construct> _all = new List<Construct>();
        private readonly Construct?[] _ruinTiles;
        private readonly List<Construct> _ruins = new List<Construct>();
        /// <summary>Per prop index: how many footprint tiles of that bush currently hold a standing belt.</summary>
        private readonly int[] _bushCovers;
        private readonly int _navStride;
        private readonly byte[] _navMask;
        private int _navMapVersion;
        private int _solidTileCount;

        /// <summary>In the order they were built.</summary>
        public IReadOnlyList<Construct> All => _all;
        internal List<Construct> AllList => _all;
        internal Construct?[] Tiles => _tiles;
        internal int LayoutVersion => _layout;

        /// <summary>Bumped when something is built or taken down (not when it is hit): what <see cref="OfClass"/> and belt levels are kept against.</summary>
        private int _layout;
        private readonly List<Construct>?[] _ofClass = new List<Construct>?[16];
        private readonly int[] _ofClassLayout = new int[16];
        private byte[]? _beltInHalf;
        private byte[]? _beltOutHalf;
        private int _beltLayout;
        private int _beltLevelLayout = -1;
        private int _raisedOrRampCount;
        private bool _beltLevelsAllZero = true;
        private BeltLevels.Scratch? _beltLevelsScratch;

        /// <summary>A construct that belt levels depend on (a belt, or what feeds one at ground level); the rest leave them as they are.</summary>
        private static bool FeedsBeltLevels(Construct c) =>
            BeltNetwork.IsBelt(c) || c.Def.Behaviour == BuildingBehaviour.Sorter || c.Def.Behaviour == BuildingBehaviour.Inserter || c.Def.PipeRole == PipeRole.Outlet;

        private static bool IsRaisedOrRamp(Construct c) => c.Def.Carries && (c.Def.Ramp || c.Def.Level > 0);

        private void EnsureBeltLevels()
        {
            if (_beltLevelLayout == _beltLayout && _beltInHalf != null) return;
            int n = _map.Cols * _map.Rows;
            if (_beltInHalf == null)
            {
                _beltInHalf = new byte[n];
                _beltOutHalf = new byte[n];
                _beltLevelsAllZero = true;
            }
            if (_raisedOrRampCount == 0)
            {
                if (!_beltLevelsAllZero)
                {
                    Array.Clear(_beltInHalf, 0, n);
                    Array.Clear(_beltOutHalf!, 0, n);
                    _beltLevelsAllZero = true;
                }
            }
            else
            {
                _beltLevelsScratch ??= new BeltLevels.Scratch(n);
                BeltLevels.Solve(_map, this, _beltInHalf, _beltOutHalf!, _beltLevelsScratch);
                _beltLevelsAllZero = false;
            }
            _beltLevelLayout = _beltLayout;
        }

        /// <summary>Ensures belt levels are up to date; returns true when every belt tile is at ground level (0).</summary>
        internal bool EnsureBeltLevels(out byte[]? inHalf, out byte[]? outHalf)
        {
            if (_raisedOrRampCount == 0 && _beltLevelsAllZero)
            {
                inHalf = null;
                outHalf = null;
                return true;
            }
            EnsureBeltLevels();
            if (_beltLevelsAllZero)
            {
                inHalf = null;
                outHalf = null;
                return true;
            }
            inHalf = _beltInHalf;
            outHalf = _beltOutHalf;
            return false;
        }

        /// <summary>Height mail enters the belt tile at (tx, tz), in half-levels (0 ground, 2 level 1, 4 level 2, ...); 0 if no belt stands there.</summary>
        public int BeltInLevel(int tx, int tz)
        {
            if (!_map.InBounds(tx, tz)) return 0;
            if (_raisedOrRampCount == 0 && _beltLevelsAllZero) return 0;
            EnsureBeltLevels();
            return _beltInHalf![tz * _map.Cols + tx];
        }

        /// <summary>Height mail leaves the belt tile at (tx, tz), in half-levels; 0 if no belt stands there.</summary>
        public int BeltOutLevel(int tx, int tz)
        {
            if (!_map.InBounds(tx, tz)) return 0;
            if (_raisedOrRampCount == 0 && _beltLevelsAllZero) return 0;
            EnsureBeltLevels();
            return _beltOutHalf![tz * _map.Cols + tx];
        }

        /// <summary>Height mail enters tile index <paramref name="tile"/>, in half-levels.</summary>
        public int BeltInLevel(int tile)
        {
            if (tile < 0 || tile >= _tiles.Length) return 0;
            if (_raisedOrRampCount == 0 && _beltLevelsAllZero) return 0;
            EnsureBeltLevels();
            return _beltInHalf![tile];
        }

        /// <summary>Height mail leaves tile index <paramref name="tile"/>, in half-levels.</summary>
        public int BeltOutLevel(int tile)
        {
            if (tile < 0 || tile >= _tiles.Length) return 0;
            if (_raisedOrRampCount == 0 && _beltLevelsAllZero) return 0;
            EnsureBeltLevels();
            return _beltOutHalf![tile];
        }

        /// <summary>
        /// Whole base level (0..<see cref="BeltNetwork.MaxLevel"/>) of a belt construct: for a flat belt,
        /// splitter, or merger its deck level; for a ramp its low end's level (so a 1→2 or 2→1 ramp returns 1).
        /// </summary>
        public int BeltBaseLevel(Construct c)
        {
            if (!c.Def.Carries) return 0;
            if (!c.Def.Ramp) return BeltInLevel(c.Tx, c.Tz) / 2;
            var (x1, z1) = c.TileAt(c.Def.Length - 1);
            int a = BeltInLevel(c.Tx, c.Tz);
            int b = _map.InBounds(x1, z1) ? BeltOutLevel(x1, z1) : a;
            return Math.Min(a, b) / 2;
        }

        /// <summary>Top height above terrain of <paramref name="c"/>, accounting for multi-level belts and ramps.</summary>
        public float TopHeight(Construct c)
        {
            if (!c.Def.Carries) return c.Def.Height > 0f ? c.Def.Height : 1.2f;
            int highLevel = c.Def.Ramp ? BeltBaseLevel(c) + 1 : BeltBaseLevel(c);
            float deck = highLevel * BeltNetwork.LevelHeight;
            return deck + (c.Def.Behaviour == BuildingBehaviour.Belt ? BeltNetwork.SurfaceHeight + 0.15f : MathF.Max(c.Def.Height, 0.95f));
        }

        /// <summary>
        /// What stands of a raider's target class (doc 05 §2 targetPriority), in the order of <see cref="All"/>,
        /// so a nearest-of-class search finds the same one, ties and all, without passing every construct.
        /// Kept until the next build or take-down.
        /// </summary>
        public List<Construct> OfClass(EnemyTarget target)
        {
            int i = (int)target;
            var list = _ofClass[i] ??= new List<Construct>();
            if (_ofClassLayout[i] == _layout + 1) return list;
            list.Clear();
            foreach (var c in _all) if (EnemyDef.IsOf(target, c.Def)) list.Add(c);
            _ofClassLayout[i] = _layout + 1;
            return list;
        }
        /// <summary>Goes up with everything a view would draw differently: built, gone, damaged.</summary>
        public int Version { get; private set; }
        /// <summary>Goes up whenever a bush becomes covered by a standing belt or uncovered again: what node views redraw by.</summary>
        public int BushCoverVersion { get; private set; }
        /// <summary>How many times <see cref="Clear"/> has wiped constructs or ruins: tells replication to drop old belt interest.</summary>
        public int Clears { get; private set; }
        /// <summary>Bumped whenever any tile's effective pathfinding mask changes (solid construct or bush cover change).</summary>
        internal int NavMaskVersion { get; private set; }
        /// <summary>Bumped only when a tile's static/bush nav-blocked bit (<see cref="TilePathfinder.MaskNav"/>) changes.</summary>
        internal int NavOnlyVersion { get; private set; }
        internal WorldMap Map => _map;
        internal int NavStride => _navStride;
        internal bool HasSolidConstructs => _solidTileCount > 0;

        public ConstructField(WorldMap map)
        {
            _map = map;
            _tiles = new Construct?[map.Cols * map.Rows];
            _ruinTiles = new Construct?[map.Cols * map.Rows];
            _bushCovers = new int[map.Props.Count];
            _navStride = map.Cols + 2;
            _navMask = new byte[_navStride * (map.Rows + 2)];
            ResetNavMask();
        }

        internal byte[] GetNavMask()
        {
            if (_navMapVersion != _map.NavVersion) RebuildNavMask();
            return _navMask;
        }

        private void ResetNavMask()
        {
            _navMapVersion = _map.NavVersion;
            _solidTileCount = 0;
            var mapMask = _map.PaddedNavMask;
            if (mapMask.Length == _navMask.Length)
            {
                Array.Copy(mapMask, _navMask, _navMask.Length);
            }
            else
            {
                for (int i = 0; i < _navMask.Length; i++) _navMask[i] = TilePathfinder.MaskNav;
                int cols = _map.Cols, rows = _map.Rows;
                for (int tz = 0; tz < rows; tz++)
                {
                    int dstRow = (tz + 1) * _navStride + 1;
                    for (int tx = 0; tx < cols; tx++)
                        _navMask[dstRow + tx] = _map.IsNavBlocked(tx, tz) ? TilePathfinder.MaskNav : (byte)0;
                }
            }
            NavMaskVersion++;
            NavOnlyVersion++;
        }

        private void RebuildNavMask()
        {
            ResetNavMask();
            int cols = _map.Cols, rows = _map.Rows;
            for (int tz = 0; tz < rows; tz++)
                for (int tx = 0; tx < cols; tx++)
                    UpdateNavMaskTile(tx, tz);
        }

        private byte ComputeNavMaskTile(int tx, int tz)
        {
            byte mask = NavBlocked(tx, tz) ? TilePathfinder.MaskNav : (byte)0;
            var c = _tiles[tz * _map.Cols + tx];
            if (c != null && c.Def.Solid)
            {
                bool isGate = c.Def.Behaviour == BuildingBehaviour.Gate;
                bool joins = c.Def.Joins;
                if (!isGate && !joins) mask |= TilePathfinder.MaskSolid;
                else if (!isGate) mask |= TilePathfinder.MaskJoins;
                else if (!joins) mask |= TilePathfinder.MaskGate;
                else mask |= TilePathfinder.MaskGateJoins;
            }
            return mask;
        }

        private void UpdateNavMaskTile(int tx, int tz)
        {
            int p = (tz + 1) * _navStride + (tx + 1);
            byte oldMask = _navMask[p];
            byte newMask = ComputeNavMaskTile(tx, tz);
            if (oldMask == newMask) return;
            bool wasSolid = (oldMask & TilePathfinder.MaskAnyConstruct) != 0;
            bool isSolid = (newMask & TilePathfinder.MaskAnyConstruct) != 0;
            if (wasSolid != isSolid) _solidTileCount += isSolid ? 1 : -1;
            _navMask[p] = newMask;
            NavMaskVersion++;
            if (((oldMask ^ newMask) & TilePathfinder.MaskNav) != 0) NavOnlyVersion++;
        }

        /// <summary>
        /// True while the bush at <paramref name="propIndex"/> has a standing (non-ruin) belt on any
        /// tile of its footprint: while covered it is hidden, non-solid and unharvestable.
        /// </summary>
        public bool BushCovered(int propIndex) => (uint)propIndex < (uint)_bushCovers.Length && _bushCovers[propIndex] > 0;

        /// <summary>
        /// True for a tile a walker's tile path may not use right now: static nav-blocks of the map,
        /// except tiles nav-blocked solely by bushes that are all currently covered by standing belts.
        /// </summary>
        public bool NavBlocked(int tx, int tz)
        {
            if (!_map.IsNavBlocked(tx, tz)) return false;
            if (!_map.IsBushOnlyBlocked(tx, tz)) return true;
            var bushes = _map.BushesBlocking(tx, tz);
            if (bushes == null) return true;
            for (int i = 0; i < bushes.Length; i++)
                if (_bushCovers[bushes[i]] == 0) return true;
            return false;
        }

        /// <summary>True if a walker on this tile can touch any solid prop that is not a currently covered bush.</summary>
        public bool HasSolidProp(int tx, int tz)
        {
            var props = _map.SolidPropsAt(tx, tz);
            if (props == null) return false;
            for (int i = 0; i < props.Length; i++)
                if (!BushCovered(props[i])) return true;
            return false;
        }

        private void AdjustBushes(int tx, int tz, int delta)
        {
            var bushes = _map.BushesBlocking(tx, tz);
            if (bushes == null) return;
            for (int i = 0; i < bushes.Length; i++)
            {
                int b = bushes[i];
                int before = _bushCovers[b];
                int after = before + delta;
                _bushCovers[b] = after;
                if ((before == 0) != (after == 0))
                {
                    BushCoverVersion++;
                    var fp = _map.BushFootprint(b);
                    if (fp != null)
                        for (int j = 0; j < fp.Length; j++)
                            UpdateNavMaskTile(fp[j].Tx, fp[j].Tz);
                }
            }
        }

        public Construct? At(int tx, int tz) => _map.InBounds(tx, tz) ? _tiles[tz * _map.Cols + tx] : null;

        /// <summary>
        /// Doc 05 §5: what is left of a construct broken at 0 HP — a ghost on its tiles that does
        /// nothing and stops nobody, but holds the ground (and its configuration) until it is
        /// rebuilt or cleared. In the order they fell.
        /// </summary>
        public IReadOnlyList<Construct> Ruins => _ruins;

        public Construct? RuinAt(int tx, int tz) => _map.InBounds(tx, tz) ? _ruinTiles[tz * _map.Cols + tx] : null;

        /// <summary>True for a tile something built or a ruin holds: nothing else is built there.</summary>
        public bool Taken(int tx, int tz) => At(tx, tz) != null || RuinAt(tx, tz) != null;

        /// <summary>Leaves the ruin of <paramref name="c"/> (gone from the field already, or never in it) on its tiles.</summary>
        public void AddRuin(Construct c)
        {
            for (int i = 0; i < c.Def.TileCount; i++)
            {
                var (x, z) = c.TileAt(i);
                if (!_map.InBounds(x, z)) continue;
                RemoveRuin(x, z);
                _ruinTiles[z * _map.Cols + x] = c;
            }
            c.MaxHp = MaxHpOf(c.Def);
            _ruins.Add(c);
            Version++;
        }

        /// <summary>Clears the ruin on the tile from all of its tiles; the ruin, or null if there was none.</summary>
        public Construct? RemoveRuin(int tx, int tz)
        {
            var c = RuinAt(tx, tz);
            if (c == null) return null;
            for (int i = 0; i < c.Def.TileCount; i++)
            {
                var (x, z) = c.TileAt(i);
                if (_map.InBounds(x, z) && _ruinTiles[z * _map.Cols + x] == c) _ruinTiles[z * _map.Cols + x] = null;
            }
            _ruins.Remove(c);
            Version++;
            return c;
        }

        /// <summary>
        /// True for a tile a tile path keeps off because of what is built there: anything but
        /// spikes, for a carrier's path anything but spikes and gates, and for a raider that jumps
        /// walls (doc 05 §2 Hog Rider) anything but spikes, walls and gates.
        /// </summary>
        public bool Blocks(int tx, int tz, bool carrier = false, bool jumper = false) =>
            At(tx, tz) is { Def.Solid: true } c && !(carrier && c.Def.Behaviour == BuildingBehaviour.Gate) && !(jumper && c.Def.Joins);

        /// <summary>Builds on the tile, and on as many more as its length takes (on the map); what stood on them goes.</summary>
        public Construct Add(BuildingDef def, int tx, int tz, int rotation, int hp, uint containerId)
        {
            var c = new Construct(def, tx, tz, rotation % Math.Max(1, def.Rotations), Math.Clamp(hp, 1, MaxHpOf(def)), containerId);
            c.MaxHp = MaxHpOf(def);
            for (int i = 0; i < def.TileCount; i++)
            {
                var (x, z) = c.TileAt(i);
                if (!_map.InBounds(x, z)) continue;
                Remove(x, z);
                _tiles[z * _map.Cols + x] = c;
                if (def.Carries) AdjustBushes(x, z, +1);
                UpdateNavMaskTile(x, z);
            }
            _all.Add(c);
            _layout++;
            if (FeedsBeltLevels(c)) _beltLayout++;
            if (IsRaisedOrRamp(c)) _raisedOrRampCount++;
            Version++;
            return c;
        }

        /// <summary>Takes down what stands on the tile, from all of its tiles.</summary>
        public bool Remove(int tx, int tz)
        {
            var c = At(tx, tz);
            if (c == null) return false;
            for (int i = 0; i < c.Def.TileCount; i++)
            {
                var (x, z) = c.TileAt(i);
                if (_map.InBounds(x, z) && _tiles[z * _map.Cols + x] == c)
                {
                    _tiles[z * _map.Cols + x] = null;
                    if (c.Def.Carries) AdjustBushes(x, z, -1);
                    UpdateNavMaskTile(x, z);
                }
            }
            _all.Remove(c);
            _layout++;
            if (FeedsBeltLevels(c)) _beltLayout++;
            if (IsRaisedOrRamp(c)) _raisedOrRampCount--;
            Version++;
            return true;
        }

        public void Clear()
        {
            if (_all.Count == 0 && _ruins.Count == 0) return;
            Array.Clear(_tiles, 0, _tiles.Length);
            _all.Clear();
            _layout++;
            _beltLayout++;
            _raisedOrRampCount = 0;
            bool uncovered = false;
            for (int i = 0; i < _bushCovers.Length; i++)
            {
                if (_bushCovers[i] == 0) continue;
                _bushCovers[i] = 0;
                uncovered = true;
            }
            if (uncovered) BushCoverVersion++;
            ResetNavMask();
            Array.Clear(_ruinTiles, 0, _ruinTiles.Length);
            _ruins.Clear();
            Clears++;
            Version++;
        }

        /// <summary>A sorter's or a splitter's filters as they are now (the server's word, or a client told of it).</summary>
        public void SetFilters(Construct c, IReadOnlyList<MailFilter> filters)
        {
            bool same = true;
            for (int i = 0; i < c.Filters.Length; i++)
            {
                var f = i < filters.Count ? filters[i] : MailFilter.Empty;
                if (c.Filters[i] != f) same = false;
                c.Filters[i] = f;
            }
            if (!same) Version++;
        }

        /// <summary>The share of its def's HP a construct has at most (the team's ConstructHp stat); 1 without a perk.</summary>
        public float HpScale { get; private set; } = 1f;

        /// <summary>The most HP a construct of the def has at <see cref="HpScale"/>.</summary>
        public int MaxHpOf(BuildingDef def) => Math.Max(1, (int)MathF.Round(def.Hp * HpScale));

        /// <summary>
        /// A new <see cref="HpScale"/>: every construct's most HP follows, and what it has grows (or shrinks) with it in
        /// proportion, rounded (on a client, with <paramref name="scaleHp"/> false, it is only held to the new most). Returns
        /// those whose HP changed, with their new HP.
        /// </summary>
        public List<(Construct, int)> Rescale(float scale, bool scaleHp = true)
        {
            var changed = new List<(Construct, int)>();
            HpScale = scale;
            foreach (var c in _all)
            {
                int max = MaxHpOf(c.Def);
                if (max == c.MaxHp) continue;
                // A client keeps what the server says it has: the server's word on the new HP follows.
                int hp = scaleHp ? Math.Clamp((int)MathF.Round(c.Hp * (max / (float)c.MaxHp)), 1, max) : Math.Min(c.Hp, max);
                c.MaxHp = max;
                if (hp != c.Hp) { c.Hp = hp; changed.Add((c, hp)); }
                Version++;
            }
            foreach (var r in _ruins) r.MaxHp = MaxHpOf(r.Def);
            return changed;
        }

        public void SetHp(Construct c, int hp)
        {
            hp = Math.Clamp(hp, 0, c.MaxHp);
            if (c.Hp == hp) return;
            c.Hp = hp;
            Version++;
        }

        /// <summary>
        /// Which ways the construct reaches from the middle of its tile: a wall's own two, and one
        /// more towards every neighbouring wall or gate that runs at it. 0 for a chest.
        /// </summary>
        public int Arms(Construct c)
        {
            if (!c.Def.Joins) return 0;
            int arms = c.AlongZ ? ArmSouth | ArmNorth : ArmEast | ArmWest;
            for (int d = 0; d < 4; d++)
            {
                if ((arms & (1 << d)) != 0) continue;
                var n = At(c.Tx + ArmDirs[d].Dx, c.Tz + ArmDirs[d].Dz);
                if (n != null && n.Def.Joins && n.AlongZ == (ArmDirs[d].Dz != 0)) arms |= 1 << d;
            }
            return arms;
        }

        /// <summary>
        /// How far a point is from the construct's centre line (a chest's middle, a wall's arms),
        /// and the nearest point of that. Its body is <see cref="BuildingDef.Radius"/> around it.
        /// </summary>
        public float Distance(Construct c, float x, float z, out float nearX, out float nearZ)
        {
            float cx = c.CentreX, cz = c.CentreZ;
            nearX = cx; nearZ = cz;
            float dx = x - cx, dz = z - cz;
            float best = dx * dx + dz * dz;
            int arms = Arms(c);
            if (arms != 0)
            {
                // An arm ends where its round end touches the tile's edge.
                float length = SimConstants.TileSize * 0.5f - c.Def.Radius;
                for (int d = 0; d < 4; d++)
                {
                    if ((arms & (1 << d)) == 0) continue;
                    float t = Math.Clamp(dx * ArmDirs[d].Dx + dz * ArmDirs[d].Dz, 0f, length);
                    float px = cx + ArmDirs[d].Dx * t, pz = cz + ArmDirs[d].Dz * t;
                    float sq = (x - px) * (x - px) + (z - pz) * (z - pz);
                    if (sq >= best) continue;
                    best = sq; nearX = px; nearZ = pz;
                }
            }
            return MathF.Sqrt(best);
        }

        /// <summary>
        /// Pushes a walker's circle out of what is built. A carrier walks through a gate, a raider
        /// does not; what is lower than the walker's feet is passed over, and a raider that jumps
        /// walls goes over walls and gates. True if it moved.
        /// </summary>
        public bool Push(ref float x, ref float z, float feetY, float r, bool carrier, bool jumper = false)
        {
            if (_all.Count == 0) return false;
            const float tile = SimConstants.TileSize;
            bool pushed = false;
            // Nothing built reaches past its own tile.
            int minTx = (int)MathF.Floor((x - r) / tile), maxTx = (int)MathF.Floor((x + r) / tile);
            int minTz = (int)MathF.Floor((z - r) / tile), maxTz = (int)MathF.Floor((z + r) / tile);
            for (int tz = minTz; tz <= maxTz; tz++)
            {
                for (int tx = minTx; tx <= maxTx; tx++)
                {
                    var c = At(tx, tz);
                    if (c == null || !c.Def.Solid) continue;
                    if (carrier && c.Def.Behaviour == BuildingBehaviour.Gate) continue;
                    if (jumper && c.Def.Joins) continue;
                    float reach = c.Def.Radius + r;
                    float dist = Distance(c, x, z, out float nearX, out float nearZ);
                    if (dist >= reach) continue;
                    float baseY = ConstructHeight.ConstructBaseY(_map, c);
                    if (feetY >= baseY + c.Def.Height) continue;
                    if (dist > 1e-5f)
                    {
                        float push = (reach - dist) / dist;
                        x += (x - nearX) * push;
                        z += (z - nearZ) * push;
                    }
                    else if (c.Def.Joins && !c.AlongZ) z = nearZ + reach;
                    else x = nearX + reach;
                    pushed = true;
                }
            }
            return pushed;
        }

        /// <summary>
        /// What a raider walking in a direction is up against: the nearest construct whose body is
        /// within <paramref name="reach"/> of the point and lies ahead (within 60° of the way it
        /// walks) rather than beside or behind it. A raider that jumps walls is up against no wall or gate.
        /// </summary>
        public Construct? Ahead(float x, float z, float dirX, float dirZ, float reach, bool jumper = false)
        {
            if (_all.Count == 0) return null;
            const float tile = SimConstants.TileSize;
            float span = reach + 0.5f;
            int minTx = (int)MathF.Floor((x - span) / tile), maxTx = (int)MathF.Floor((x + span) / tile);
            int minTz = (int)MathF.Floor((z - span) / tile), maxTz = (int)MathF.Floor((z + span) / tile);
            bool relief = _map.Relief != null;
            float feetY = relief ? _map.HeightAt(x, z) : 0f;
            Construct? best = null;
            float bestDist = float.MaxValue;
            for (int tz = minTz; tz <= maxTz; tz++)
            {
                for (int tx = minTx; tx <= maxTx; tx++)
                {
                    var c = At(tx, tz);
                    if (c == null || !c.Def.Solid || (jumper && c.Def.Joins)) continue;
                    float line = Distance(c, x, z, out float nearX, out float nearZ);
                    float dist = line - c.Def.Radius;
                    if (relief)
                    {
                        float baseY = ConstructHeight.ConstructBaseY(_map, c);
                        if (feetY >= baseY + c.Def.Height) continue;
                        float h = MathF.Max(0f, dist);
                        float dy = baseY - feetY;
                        dist = MathF.Sqrt(h * h + dy * dy);
                    }
                    if (dist > reach || dist >= bestDist) continue;
                    if ((nearX - x) * dirX + (nearZ - z) * dirZ < 0.5f * line) continue;
                    best = c;
                    bestDist = dist;
                }
            }
            return best;
        }

        /// <summary>
        /// Default vertical offset above feet (torso/chest strike level, in metres) used by height-aware
        /// cover checks (<see cref="Between(float, float, float, float)"/>) on relief maps.
        /// </summary>
        public const float CoverStrikeHeight = 1.0f;

        /// <summary>
        /// The first wall or gate a straight line between two points goes through; null if none
        /// stands between them. A chest is no cover. On flat maps (<see cref="WorldMap.Relief"/> == null)
        /// this is a pure 2D walk; on relief maps it samples ground-based strike heights
        /// (<c>HeightAt + CoverStrikeHeight</c>) and requires the strike line to intersect the wall's
        /// vertical span <c>[ConstructBaseY, ConstructBaseY + Def.Height]</c>.
        /// </summary>
        public Construct? Between(float x0, float z0, float x1, float z1)
        {
            if (_all.Count == 0) return null;
            if (_map.Relief != null)
            {
                return Between(
                    x0, _map.HeightAt(x0, z0) + CoverStrikeHeight, z0,
                    x1, _map.HeightAt(x1, z1) + CoverStrikeHeight, z1);
            }
            const float tile = SimConstants.TileSize;
            float dx = x1 - x0, dz = z1 - z0;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            int steps = Math.Max(1, (int)MathF.Ceiling(dist / 0.15f));
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                float x = x0 + dx * t, z = z0 + dz * t;
                var c = At((int)MathF.Floor(x / tile), (int)MathF.Floor(z / tile));
                if (c == null || !c.Def.Joins) continue;
                if (Distance(c, x, z, out _, out _) <= c.Def.Radius) return c;
            }
            return null;
        }

        /// <summary>
        /// Height-aware cover check along the 3D segment from <c>(x0, y0, z0)</c> to <c>(x1, y1, z1)</c>:
        /// returns the first wall or gate whose horizontal body and vertical span
        /// <c>[ConstructBaseY, ConstructBaseY + Def.Height]</c> intersect the line, or null if none does.
        /// </summary>
        public Construct? Between(float x0, float y0, float z0, float x1, float y1, float z1)
        {
            if (_all.Count == 0) return null;
            const float tile = SimConstants.TileSize;
            float dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            float span = MathF.Max(dist, MathF.Abs(dy));
            int steps = Math.Max(1, (int)MathF.Ceiling(span / 0.15f));
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                float x = x0 + dx * t, y = y0 + dy * t, z = z0 + dz * t;
                var c = At((int)MathF.Floor(x / tile), (int)MathF.Floor(z / tile));
                if (c == null || !c.Def.Joins) continue;
                if (Distance(c, x, z, out _, out _) > c.Def.Radius) continue;
                float baseY = ConstructHeight.ConstructBaseY(_map, c);
                if (y >= baseY && y <= baseY + c.Def.Height) return c;
            }
            return null;
        }
    }
}
