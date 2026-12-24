using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Sim.World
{
    public enum TileType : byte
    {
        Grass = 0,
        Street = 1,
        /// <summary>Solid: blocks movement.</summary>
        Building = 2,
        /// <summary>Residential lot ground (walkable).</summary>
        Lot = 3,
        /// <summary>Post Office yard (walkable).</summary>
        Yard = 4,
        /// <summary>Sand by the water (doc 02 §3.2 Beach): walkable and open ground, where the sand piles lie.</summary>
        Beach = 5,
        /// <summary>Doc 02 §3.2 shallow water (depth &lt; 2 m): rowed over, a Pier is built on it; nobody walks it.</summary>
        Water = 6,
        /// <summary>Doc 02 §3.2 deep water: rowed over too; a Small Port wants it.</summary>
        DeepWater = 7,
    }

    /// <summary>Orientation of a <see cref="TileType.Street"/> tile derived from contiguous street runs through it.</summary>
    public enum StreetAxisKind : byte
    {
        /// <summary>Not a street tile (or out of bounds).</summary>
        None = 0,
        /// <summary>Straight east-west street (rotations 0 and 2 run along it).</summary>
        EastWest = 1,
        /// <summary>Straight north-south street (rotations 1 and 3 run along it).</summary>
        NorthSouth = 2,
        /// <summary>Intersection, T-junction, corner/bend, or ambiguous street shape (no single axis).</summary>
        Junction = 3,
    }

    /// <summary>Tile rectangle [x, y, w, h] in tiles.</summary>
    public readonly struct TileRect
    {
        public readonly int X, Y, W, H;
        public TileRect(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; }
        public bool Contains(int tx, int ty) => tx >= X && ty >= Y && tx < X + W && ty < Y + H;
        public float CenterX => (X + W * 0.5f) * SimConstants.TileSize;
        public float CenterZ => (Y + H * 0.5f) * SimConstants.TileSize;
    }

    public sealed class DistrictDef
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";
        public int UnlockShift { get; init; } = 1;
    }

    public sealed class StreetDef
    {
        public int Id { get; init; }
        public string Name { get; init; } = "";
        public int District { get; init; }
        public TileRect Rect { get; init; }
    }

    /// <summary>A building that accepts mail. In M0 every destination is a house with one mailbox.</summary>
    public sealed class DestinationDef
    {
        /// <summary>Index into <see cref="WorldMap.Destinations"/>; the wire id of the destination.</summary>
        public ushort Id { get; init; }
        public DestinationTypeDef Type { get; init; } = null!;
        public AddressId Address { get; init; }
        public StreetDef Street { get; init; } = null!;
        public TileRect Lot { get; init; }
        public TileRect Building { get; init; }
        public float MailboxX { get; init; }
        public float MailboxZ { get; init; }
        public int Variant { get; init; }
        /// <summary>
        /// Doc 02 §3.5–§3.6: an Apartment Complex's units (6–12) or a PO Box Bank's boxes (8–16) behind its one interaction
        /// point, mail addressed to "Unit 1".."Unit N" of its address; 0 for a house or a dock.
        /// </summary>
        public int Units { get; init; }

        /// <summary>An address mail for it can have: its own, or its first unit's.</summary>
        public AddressId MailAddress => Units == 0 ? Address : new AddressId(Address.Key, 1);

        /// <summary>True for mail addressed here: this address, or one of its units (doc 03 §2.2 rule 2).</summary>
        public bool Takes(AddressId mail) => Units == 0 ? mail == Address : mail.Key == Address.Key && mail.Unit >= 1 && mail.Unit <= Units;

        /// <summary>An Apartment Complex's Mail Room (doc 03 §2.1): all non-Cargo kinds for any unit, one interaction point.</summary>
        public bool IsApartment => Type.Id == "apartment";
        /// <summary>A PO Box Bank (doc 02 §3.5): letters and postcards for its numbered boxes.</summary>
        public bool IsPoBoxBank => Type.Id == "pobox";

        /// <summary>The shift it takes mail from when later than its district's (doc 02 §3.5: a Small Island's Business Dock from shift 4); 0 for its district's.</summary>
        public int UnlockShift { get; init; }

        /// <summary>
        /// Doc 02 §3.5 Business Dock: a warehouse on the coast that takes Cargo from a vehicle
        /// standing in its unloading zone or from a belt's end, never from the hand. Its "mailbox"
        /// is the middle of that zone, at the quay's edge.
        /// </summary>
        public bool IsDock => Type.RequiresVehicleZone;
        /// <summary>The ground a dock's lot was laid on (grass or a beach): what the scenery grows as if it were not there.</summary>
        public TileType LaidOn { get; init; } = TileType.Grass;

        /// <summary>Delivery label text: "{number} {street}".</summary>
        public string Label => $"{Address.Number} {Street.Name}";
    }

    public sealed class PostOfficeDef
    {
        public TileRect Rect { get; init; }
        public IReadOnlyList<TileRect> Solid { get; init; } = Array.Empty<TileRect>();
        public float IntakeX { get; init; }
        public float IntakeZ { get; init; }
        public float SpawnPadX { get; init; }
        public float SpawnPadZ { get; init; }
        /// <summary>Facing of a freshly spawned player in radians (0 looks along −Z), from the map's <c>spawnLookAt</c>.</summary>
        public float SpawnYaw { get; init; }
        /// <summary>The shop counter (doc 02 §3.6), if the map has one: buying and selling happens within reach of it.</summary>
        public bool HasShop { get; init; }
        public float ShopX { get; init; }
        public float ShopZ { get; init; }

        /// <summary>Seats there are around the pad: one for each carrier a server can hold.</summary>
        public const int Seats = 8;

        /// <summary>Where the carrier of a slot stands up: the seats fan out around the pad so nobody spawns inside another.</summary>
        public void Seat(int slot, out float x, out float z)
        {
            x = SpawnPadX + (slot % 2) * 1.0f - 0.5f;
            z = SpawnPadZ + (slot / 2) * 1.0f - 1.5f;
        }
    }

    /// <summary>
    /// Doc 02 §3.8: where no walk joins two towns (an inlet cuts the island in two), a ferry lane is marked between the
    /// two nearest beaches, from the shore that can be walked to from the Post Office (A) to the far one (B). Rowed by
    /// the team's ferry boat or any boat; nothing runs it on its own.
    /// </summary>
    public readonly struct FerryLane
    {
        public readonly float AX, AZ, BX, BZ;
        public FerryLane(float ax, float az, float bx, float bz) { AX = ax; AZ = az; BX = bx; BZ = bz; }
        public float Length => MathF.Sqrt((BX - AX) * (BX - AX) + (BZ - AZ) * (BZ - AZ));
    }

    /// <summary>A storage container that stands in the map from the start (playtest nit 9: a chest by the Post Office).</summary>
    public sealed class MapChestDef
    {
        /// <summary>Index into <see cref="WorldMap.Chests"/>.</summary>
        public int Id { get; init; }
        public ContainerDef Container { get; init; } = null!;
        public float X { get; init; }
        public float Z { get; init; }
        /// <summary>Which way its front looks, in radians (0 looks along −Z).</summary>
        public float Yaw { get; init; }

        /// <summary>The solid part: a round body a carrier walks around or jumps onto.</summary>
        public const float Radius = 0.45f;
        public const float Height = 0.8f;
    }

    /// <summary>
    /// Runtime world representation (doc 02 §4): tile grid, lots/destinations, addresses.
    /// In M0 it is loaded from a hand-authored static file instead of being generated from a seed.
    /// </summary>
    public sealed class WorldMap
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public int Cols { get; init; }
        public int Rows { get; init; }
        public TileType[] Tiles { get; init; } = Array.Empty<TileType>();
        public byte[] TileDistrict { get; init; } = Array.Empty<byte>();
        public IReadOnlyList<DistrictDef> Districts { get; init; } = Array.Empty<DistrictDef>();
        public IReadOnlyList<StreetDef> Streets { get; init; } = Array.Empty<StreetDef>();
        public IReadOnlyList<DestinationDef> Destinations { get; init; } = Array.Empty<DestinationDef>();
        /// <summary>
        /// Oil seeps (doc 02 §3.9 "Oil · Seep · Requires Pump"; design choice 116): tiles of open
        /// ground where an Oil Pump draws oil. Nothing grows on them.
        /// </summary>
        public IReadOnlyList<(int X, int Z)> OilSeeps { get; init; } = Array.Empty<(int, int)>();

        /// <summary>Doc 02 §3.8's ferry lanes, where an inlet leaves no walk between towns; none on most maps.</summary>
        public IReadOnlyList<FerryLane> FerryLanes { get; init; } = Array.Empty<FerryLane>();

        public bool IsSeep(int tx, int tz)
        {
            foreach (var (x, z) in OilSeeps) if (x == tx && z == tz) return true;
            return false;
        }

        private List<DestinationDef>? _houses;
        /// <summary>The destinations that take mail by hand (every one but the Business Docks), in their order.</summary>
        public IReadOnlyList<DestinationDef> Houses => _houses ??= new List<DestinationDef>(System.Linq.Enumerable.Where(Destinations, d => !d.IsDock));
        public PostOfficeDef PostOffice { get; init; } = new PostOfficeDef();
        public IReadOnlyList<MapChestDef> Chests { get; init; } = Array.Empty<MapChestDef>();
        /// <summary>A map file's <c>"bare": true</c>: no scenery and no resource nodes grow on it (the debug world).</summary>
        public bool Bare { get; init; }
        /// <summary>The debug world's showcase and toggles (<see cref="DebugWorldDef"/>); null on every other map.</summary>
        public DebugWorldDef? Debug { get; init; }
        /// <summary>The island around a generated town (doc 02 §3.1–§3.2); null for a map from a file.</summary>
        public IslandTerrain? Terrain { get; init; }
        /// <summary>Playable corner heightfield over the tile grid; null when flat (all zeros).</summary>
        public PlayableRelief? Relief { get; private set; }
        /// <summary>Row-major corner heights in cm (<c>(Cols + 1) × (Rows + 1)</c>); null when flat (all zeros).</summary>
        public short[]? CornerCm => Relief?.CornerCm;
        /// <summary>Number of corner heightfield vertices along X (<c>Cols + 1</c>).</summary>
        public int CornerCols => Cols + 1;
        /// <summary>Number of corner heightfield vertices along Z (<c>Rows + 1</c>).</summary>
        public int CornerRows => Rows + 1;
        /// <summary>Street furniture and greenery, derived from the map itself (<see cref="Scenery"/>).</summary>
        public IReadOnlyList<Prop> Props { get; private set; } = Array.Empty<Prop>();
        /// <summary>The streets as a graph (doc 02 §3.8): routes, lengths, the map's ways in.</summary>
        public RoutingGraph Routes { get; private set; } = new RoutingGraph();
        /// <summary>The raiders' ways in (doc 02 §3.10); the first is the east end of the first street, open from shift 1.</summary>
        public IReadOnlyList<SpawnEdge> SpawnEdges { get; private set; } = Array.Empty<SpawnEdge>();

        /// <summary>FNV-1a 64 of the tile and address tables and the chests; the M0 stand-in for worldHash (doc 02 §2).</summary>
        public ulong MapHash { get; private set; }
        /// <summary>The hash of everything but the water: what the sand piles are grown from.</summary>
        public ulong LandHash { get; private set; }
        /// <summary>
        /// The hash of the ground alone (tiles, streets, destinations, Post Office): what the scenery
        /// is grown from, so putting a chest into a map does not move its trees.
        /// </summary>
        public ulong SceneryKey { get; private set; }

        public float WidthM => Cols * SimConstants.TileSize;

        /// <summary>The rows down to the last that holds any land: the water along the south edge (doc 02 §3.2) lies beyond them.</summary>
        public int LandRows
        {
            get
            {
                for (int z = Rows - 1; z >= 0; z--)
                    for (int x = 0; x < Cols; x++)
                        if (Tiles[z * Cols + x] is not (TileType.Water or TileType.DeepWater)) return z + 1;
                return 0;
            }
        }
        public float DepthM => Rows * SimConstants.TileSize;

        public bool InBounds(int tx, int tz) => tx >= 0 && tz >= 0 && tx < Cols && tz < Rows;

        public TileType GetTile(int tx, int tz) => InBounds(tx, tz) ? Tiles[tz * Cols + tx] : TileType.Building;

        /// <summary>Standard width of a street in tiles; a contiguous run strictly longer than this establishes a road axis.</summary>
        public const int StreetWidth = 2;

        /// <summary>
        /// Classifies a <see cref="TileType.Street"/> tile from the lengths of the contiguous east-west and north-south
        /// street runs passing through it: a straight road of width ≤ <see cref="StreetWidth"/> has a run &gt; <see cref="StreetWidth"/>
        /// along its axis and ≤ <see cref="StreetWidth"/> across it; junctions, corners/bends (both runs &gt; <see cref="StreetWidth"/>)
        /// and short ambiguous shapes (neither run &gt; <see cref="StreetWidth"/>) return <see cref="StreetAxisKind.Junction"/>.
        /// </summary>
        public StreetAxisKind StreetAxis(int tx, int tz)
        {
            if (!InBounds(tx, tz) || Tiles[tz * Cols + tx] != TileType.Street) return StreetAxisKind.None;
            int ew = 1;
            for (int x = tx - 1; x >= 0 && ew <= StreetWidth && Tiles[tz * Cols + x] == TileType.Street; x--) ew++;
            for (int x = tx + 1; x < Cols && ew <= StreetWidth && Tiles[tz * Cols + x] == TileType.Street; x++) ew++;
            int ns = 1;
            for (int z = tz - 1; z >= 0 && ns <= StreetWidth && Tiles[z * Cols + tx] == TileType.Street; z--) ns++;
            for (int z = tz + 1; z < Rows && ns <= StreetWidth && Tiles[z * Cols + tx] == TileType.Street; z++) ns++;
            bool alongEW = ew > StreetWidth;
            bool alongNS = ns > StreetWidth;
            if (alongEW && !alongNS) return StreetAxisKind.EastWest;
            if (alongNS && !alongEW) return StreetAxisKind.NorthSouth;
            return StreetAxisKind.Junction;
        }

        /// <summary>Out-of-bounds counts as solid so the map edge is a wall.</summary>
        public bool IsSolid(int tx, int tz) => !InBounds(tx, tz) || Tiles[tz * Cols + tx] == TileType.Building;

        /// <summary>Doc 02 §3.2: water of either depth, where boats go and walkers do not.</summary>
        public bool IsWater(int tx, int tz) => InBounds(tx, tz) && Tiles[tz * Cols + tx] is TileType.Water or TileType.DeepWater;

        public bool IsShallowWater(int tx, int tz) => InBounds(tx, tz) && Tiles[tz * Cols + tx] == TileType.Water;

        /// <summary>True if the map has any water at all.</summary>
        public bool HasWater
        {
            get
            {
                foreach (var t in Tiles) if (t is TileType.Water or TileType.DeepWater) return true;
                return false;
            }
        }

        /// <summary>
        /// Corner height in whole centimetres at corner vertex <c>(cx, cz)</c>, clamping out-of-range
        /// indices to the map edges. Returns 0 when flat.
        /// </summary>
        public short CornerHeightCm(int cx, int cz) => Relief != null ? Relief.CornerHeightCm(cx, cz) : (short)0;

        /// <summary>
        /// Sets the playable corner heightfield from a row-major array of length
        /// <c>(Cols + 1) * (Rows + 1)</c> in whole centimetres. Copies the input array; an all-zero
        /// array clears the relief back to null (flat). Recomputes map hashes if already hashed.
        /// </summary>
        public void SetCornerHeightsCm(short[] corners)
        {
            if (corners == null) throw new ArgumentNullException(nameof(corners));
            if (Cols < 0 || Rows < 0)
                throw new InvalidOperationException("Map dimensions must be non-negative.");
            int expected = checked((Cols + 1) * (Rows + 1));
            if (corners.Length != expected)
                throw new ArgumentException($"Expected {expected} corner heights for {Cols}x{Rows} map, got {corners.Length}.", nameof(corners));

            bool anyNonZero = false;
            for (int i = 0; i < expected; i++)
            {
                if (corners[i] != 0) { anyNonZero = true; break; }
            }

            if (!anyNonZero)
            {
                Relief = null;
            }
            else
            {
                var copy = new short[expected];
                Array.Copy(corners, copy, expected);
                Relief = new PlayableRelief(Cols, Rows, copy, owned: true);
            }

            RebuildTerrainMask();
            if (_hashed) UpdateHashes();
        }

        /// <summary>Terrain height in whole centimetres at a world position (0 when flat, NaN, or Infinity).</summary>
        public int HeightCmAt(float x, float z) => Relief != null ? Relief.HeightCmAt(x, z) : 0;

        /// <summary>Terrain height in metres at a world position (0f when flat, NaN, or Infinity).</summary>
        public float HeightAt(float x, float z) => Relief != null ? Relief.HeightAt(x, z) : 0f;

        /// <summary>
        /// Analytic bilinear slope magnitude as dimensionless rise/run (<c>tan(angle)</c>) at a
        /// world position (0f when flat, NaN, or Infinity).
        /// </summary>
        public float SlopeAt(float x, float z) => Relief != null ? Relief.SlopeAt(x, z) : 0f;

        /// <summary>
        /// Unit upward surface normal from the analytic bilinear gradient at a world position
        /// (<c>(0, 1, 0)</c> when flat, NaN, or Infinity).
        /// </summary>
        public (float X, float Y, float Z) NormalAt(float x, float z) => Relief != null ? Relief.NormalAt(x, z) : (0f, 1f, 0f);

        /// <summary>
        /// Tile-centre height in whole centimetres for tile <c>(tx, tz)</c> (integer mean of its 4
        /// corners rounded half away from zero, equal to <see cref="HeightCmAt"/> at tile centre).
        /// Returns 0 when flat or out of bounds.
        /// </summary>
        public int TileCenterHeightCm(int tx, int tz) => Relief != null ? Relief.TileCenterHeightCm(tx, tz) : 0;

        /// <summary>
        /// Largest absolute height difference in centimetres across the four 2 m edges of tile
        /// <c>(tx, tz)</c> (0 when flat or out of bounds).
        /// </summary>
        public int TileMaxSlopeCm(int tx, int tz) => Relief != null ? Relief.TileMaxSlopeCm(tx, tz) : 0;

        /// <summary>
        /// True iff tile <c>(tx, tz)</c> is in bounds and <see cref="TileMaxSlopeCm"/> exceeds
        /// <see cref="IslandTerrain.CliffSlopeCm"/> (140 cm, 35°). False on flat maps or out of bounds.
        /// </summary>
        public bool IsCliff(int tx, int tz) => Relief != null && Relief.IsCliff(tx, tz);

        /// <summary>
        /// Deterministic building-pad height in whole centimetres: mean of the corner heights over
        /// <paramref name="footprint"/>'s <c>(W + 1) × (H + 1)</c> corners (clamped to the map),
        /// rounded half away from zero and clamped to <c>[-100, +100]</c> cm (±1 m). 0 when flat.
        /// </summary>
        public int BuildingPadCm(TileRect footprint) => Relief != null ? Relief.BuildingPadCm(footprint) : 0;

        /// <inheritdoc cref="BuildingPadCm(TileRect)"/>
        public int BuildingPadCm(int tx, int tz, int w, int h) => Relief != null ? Relief.BuildingPadCm(tx, tz, w, h) : 0;

        /// <summary>
        /// The biome of a tile of the map: the island's where there is one; on a map from a file its
        /// beach is beach and the rest grassland.
        /// </summary>
        public Biome BiomeAt(int tx, int tz) =>
            Terrain != null ? Terrain.TownBiome(tx, tz) : GetTile(tx, tz) == TileType.Beach ? Biome.Beach : Biome.Grassland;

        public DestinationDef? GetDestination(int id) =>
            id >= 0 && id < Destinations.Count ? Destinations[id] : null;

        /// <summary>The destination mail of this address goes to: the house, or the complex or bank of its unit.</summary>
        public DestinationDef? FindDestination(AddressId address)
        {
            for (int i = 0; i < Destinations.Count; i++)
                if (Destinations[i].Takes(address)) return Destinations[i];
            return null;
        }

        /// <summary>
        /// The first street (lowest id) of the map with this one's name: a street that cross streets cut into pieces is
        /// several ids under one name (Large Island), and what a player reads is the name.
        /// </summary>
        public int FirstStreetNamed(StreetDef street)
        {
            int id = street.Id;
            foreach (var s in Streets)
                if (s.Id < id && s.Name == street.Name) id = s.Id;
            return id;
        }

        public StreetDef? GetStreet(int id)
        {
            for (int i = 0; i < Streets.Count; i++)
                if (Streets[i].Id == id) return Streets[i];
            return null;
        }

        public DistrictDef? GetDistrict(int id)
        {
            for (int i = 0; i < Districts.Count; i++)
                if (Districts[i].Id == id) return Districts[i];
            return null;
        }

        /// <summary>
        /// The district a world position belongs to (doc 09 §2.5/§3.2): the tile's district when set,
        /// falling back to the nearest street's district (deterministic tie-break by lowest district id)
        /// for Post Office yard and open ground where <see cref="TileDistrict"/> is 0.
        /// </summary>
        public int DistrictAt(float x, float z)
        {
            const float tile = SimConstants.TileSize;
            int tx = (int)MathF.Floor(x / tile), tz = (int)MathF.Floor(z / tile);
            if (InBounds(tx, tz))
            {
                int idx = tz * Cols + tx;
                if (idx < TileDistrict.Length)
                {
                    int d = TileDistrict[idx];
                    if (d > 0 && GetDistrict(d) != null) return d;
                }
            }
            int bestDistrict = 0;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < Streets.Count; i++)
            {
                var s = Streets[i];
                if (s.District <= 0 || GetDistrict(s.District) == null) continue;
                float cx = Math.Clamp(x, s.Rect.X * tile, (s.Rect.X + s.Rect.W) * tile);
                float cz = Math.Clamp(z, s.Rect.Y * tile, (s.Rect.Y + s.Rect.H) * tile);
                float dx = x - cx, dz = z - cz;
                float distSq = dx * dx + dz * dz;
                if (distSq < bestDistSq - 1e-4f || (MathF.Abs(distSq - bestDistSq) <= 1e-4f && (bestDistrict == 0 || s.District < bestDistrict)))
                {
                    bestDistSq = distSq;
                    bestDistrict = s.District;
                }
            }
            if (bestDistrict > 0) return bestDistrict;
            return Districts.Count > 0 ? Districts[0].Id : 0;
        }

        /// <summary>"13 Larch Lane" for a known address, or the canonical id if the street is unknown.</summary>
        /// <summary>The Business Dock whose lot takes in a tile; null for none.</summary>
        public DestinationDef? DockAt(int tx, int tz)
        {
            foreach (var d in Destinations)
                if (d.IsDock && tx >= d.Lot.X && tx < d.Lot.X + d.Lot.W && tz >= d.Lot.Y && tz < d.Lot.Y + d.Lot.H) return d;
            return null;
        }

        /// <summary>
        /// The shift a destination first takes mail: its district's, or its own if later (a Business Dock's). A district
        /// opens <paramref name="early"/> shifts before the map says, never before shift 1 (doc 10 §4.3 Zoning Board).
        /// </summary>
        public int OpensAt(DestinationDef d, int early = 0)
        {
            int at = int.MaxValue;
            foreach (var district in Districts)
                if (district.Id == d.Address.District) { at = DistrictOpensAt(district, early); break; }
            return Math.Max(at, d.UnlockShift);
        }

        /// <summary>The shift a district opens, <paramref name="early"/> shifts before its own and never before shift 1.</summary>
        public static int DistrictOpensAt(DistrictDef district, int early) => Math.Max(1, district.UnlockShift - early);

        public string FormatAddress(AddressId address)
        {
            var street = GetStreet(address.Street);
            if (street == null) return address.ToString();
            if (address.Unit == 0) return $"{address.Number} {street.Name}";
            // A PO Box Bank's boxes are boxes, not units (doc 02 §3.5).
            var at = FindDestination(address);
            return at != null && at.IsPoBoxBank ? $"PO Box {address.Unit}, {address.Number} {street.Name}" : $"{address.Number} {street.Name}, Unit {address.Unit}";
        }

        private bool _hashed;

        internal void ComputeHash()
        {
            _hashed = true;
            UpdateHashes();
            Props = Scenery.Generate(this);
            Routes = RoutingGraph.Build(this);
            IndexProps();
            SpawnEdges = World.SpawnEdges.Build(this);
        }

        private void UpdateHashes()
        {
            var h = Fnv64.Create();
            h.Add(Id);
            h.Add(Cols);
            // Water laid along the south edge does not move the trees either: the scenery key is the land's.
            h.Add(LandRows);
            // A beach is grass to the scenery's key, so laying one down does not move the street's trees.
            // A Business Dock is not in the key either: putting one on the coast does not move the trees (its lot keeps them off itself).
            var dockTile = new bool[Tiles.Length];
            var dockBeach = new bool[Tiles.Length];
            foreach (var d in Destinations)
                if (d.IsDock)
                    for (int z = d.Lot.Y; z < d.Lot.Y + d.Lot.H; z++)
                        for (int x = d.Lot.X; x < d.Lot.X + d.Lot.W; x++)
                            if (InBounds(x, z)) { dockTile[z * Cols + x] = true; dockBeach[z * Cols + x] = d.LaidOn == TileType.Beach; }
            for (int i = 0; i < LandRows * Cols; i++)
            {
                h.Add((byte)(Tiles[i] == TileType.Beach || dockTile[i] ? TileType.Grass : Tiles[i]));
                h.Add(dockTile[i] ? (byte)0 : TileDistrict[i]);
            }
            foreach (var s in Streets) { h.Add(s.Id); h.Add(s.Name); h.Add(s.District); }
            foreach (var d in Destinations)
            {
                if (d.IsDock) continue;
                h.Add(d.Id);
                h.Add(d.Type.Id);
                h.Add(d.Address.Key);
                h.Add(d.Address.Unit);
                if (d.Units > 0) h.Add(d.Units);
                h.Add((int)MathF.Round(d.MailboxX * 100f));
                h.Add((int)MathF.Round(d.MailboxZ * 100f));
            }
            h.Add((int)MathF.Round(PostOffice.IntakeX * 100f));
            h.Add((int)MathF.Round(PostOffice.IntakeZ * 100f));
            h.Add((int)MathF.Round(PostOffice.SpawnPadX * 100f));
            h.Add((int)MathF.Round(PostOffice.SpawnPadZ * 100f));
            h.Add((int)MathF.Round(PostOffice.SpawnYaw * 1000f));
            SceneryKey = h.Value;
            Terrain?.AddTo(ref h);
            Relief?.AddTo(ref h);
            for (int i = 0; i < Tiles.Length; i++)
                if (Tiles[i] == TileType.Beach || dockBeach[i]) h.Add(i);
            if (PostOffice.HasShop)
            {
                h.Add((int)MathF.Round(PostOffice.ShopX * 100f));
                h.Add((int)MathF.Round(PostOffice.ShopZ * 100f));
            }
            foreach (var c in Chests)
            {
                h.Add(c.Container.Id);
                h.Add((int)MathF.Round(c.X * 100f));
                h.Add((int)MathF.Round(c.Z * 100f));
                h.Add((int)MathF.Round(c.Yaw * 1000f));
            }
            // The sand piles grow from the land's hash: water laid down after does not move them.
            LandHash = h.Value;
            foreach (var (sx, sz) in OilSeeps) { h.Add(sx); h.Add(sz); }
            foreach (var lane in FerryLanes)
            {
                h.Add((int)MathF.Round(lane.AX * 100f)); h.Add((int)MathF.Round(lane.AZ * 100f));
                h.Add((int)MathF.Round(lane.BX * 100f)); h.Add((int)MathF.Round(lane.BZ * 100f));
            }
            foreach (var d in Destinations)
            {
                if (!d.IsDock) continue;
                h.Add(d.Id);
                h.Add(d.Type.Id);
                h.Add(d.Address.Key);
                h.Add(d.UnlockShift);
                h.Add((int)MathF.Round(d.MailboxX * 100f));
                h.Add((int)MathF.Round(d.MailboxZ * 100f));
                h.Add(d.Building.X); h.Add(d.Building.Y); h.Add(d.Building.W); h.Add(d.Building.H);
                h.Add(d.Lot.X); h.Add(d.Lot.Y); h.Add(d.Lot.W); h.Add(d.Lot.H);
            }
            if (Rows != LandRows || HasWater)
            {
                h.Add(Rows);
                for (int i = 0; i < Tiles.Length; i++)
                    if (Tiles[i] is TileType.Water or TileType.DeepWater) { h.Add(i); h.Add((byte)Tiles[i]); }
            }
            MapHash = h.Value;
        }

        /// <summary>How far past a prop's own radius a walker's body can reach: the widest walker's radius.</summary>
        public const float WalkerReach = 0.5f;
        /// <summary>The radius the tile paths are planned for (a carrier; no enemy that paths is wider).</summary>
        private const float NavRadius = 0.42f;

        private int[]?[] _tileProps = Array.Empty<int[]?>();
        private bool[] _navBlocked = Array.Empty<bool>();
        private bool[] _nonBushNavBlocked = Array.Empty<bool>();
        private byte[] _paddedNavMask = Array.Empty<byte>();
        private byte[] _paddedTerrainMask = Array.Empty<byte>();
        private bool _hasTerrainBlocks;
        private int[]?[] _tileBushes = Array.Empty<int[]?>();
        private (int Tx, int Tz)[]?[] _bushFootprints = Array.Empty<(int, int)[]?>();

        /// <summary>1-tile padded static nav-blocked mask (<see cref="TilePathfinder.MaskNav"/>); empty if <see cref="IndexProps"/> has not run.</summary>
        internal byte[] PaddedNavMask => _paddedNavMask;
        /// <summary>Bumped whenever <see cref="PaddedNavMask"/> is rebuilt.</summary>
        internal int NavVersion { get; private set; }
        /// <summary>
        /// 1-tile padded symmetric terrain edge and cliff mask (<see cref="TilePathfinder.TerrainBlockE"/> etc.);
        /// empty on flat maps or maps with no cliff tiles and no adjacent tile-centre steps exceeding
        /// <see cref="TilePathfinder.WalkerMaxStepCm"/>.
        /// </summary>
        internal byte[] PaddedTerrainMask => _paddedTerrainMask;
        /// <summary>True when <see cref="PaddedTerrainMask"/> contains at least one cliff tile or blocked terrain edge.</summary>
        public bool HasTerrainBlocks => _hasTerrainBlocks;
        /// <summary>Bumped whenever <see cref="Relief"/> / <see cref="PaddedTerrainMask"/> changes.</summary>
        internal int TerrainVersion { get; private set; }

        /// <summary>Indices into <see cref="Props"/> of the solid props a walker standing on this tile can touch.</summary>
        public int[]? SolidPropsAt(int tx, int tz) => InBounds(tx, tz) && _tileProps.Length > 0 ? _tileProps[tz * Cols + tx] : null;

        /// <summary>
        /// True for a tile a tile path may not use: solid, or with a solid prop close enough that a
        /// walker crossing the tile anywhere could bump into it. Streets are never blocked
        /// (<see cref="Scenery"/> keeps its props back from them).
        /// </summary>
        public bool IsNavBlocked(int tx, int tz) => !InBounds(tx, tz) || (_navBlocked.Length > 0 ? _navBlocked[tz * Cols + tx] : Tiles[tz * Cols + tx] is TileType.Building or TileType.Water or TileType.DeepWater);

        /// <summary>
        /// True for a tile nav-blocked solely by one or more bushes (not a building, water, or any
        /// non-bush solid prop): belts may be built on it, hiding those bushes while they stand.
        /// </summary>
        public bool IsBushOnlyBlocked(int tx, int tz) =>
            InBounds(tx, tz) && _navBlocked.Length > 0 && _navBlocked[tz * Cols + tx] && !_nonBushNavBlocked[tz * Cols + tx];

        /// <summary>Indices into <see cref="Props"/> of the bushes that nav-block this tile; null if none.</summary>
        public int[]? BushesBlocking(int tx, int tz) => InBounds(tx, tz) && _tileBushes.Length > 0 ? _tileBushes[tz * Cols + tx] : null;

        /// <summary>Tiles nav-blocked by the bush at <paramref name="propIndex"/>; null for a non-bush or out-of-range index.</summary>
        public (int Tx, int Tz)[]? BushFootprint(int propIndex) =>
            (uint)propIndex < (uint)_bushFootprints.Length ? _bushFootprints[propIndex] : null;

        private void IndexProps()
        {
            const float tile = SimConstants.TileSize;
            var buckets = new List<int>?[Cols * Rows];
            var tileBushes = new List<int>?[Cols * Rows];
            var bushFootprints = new List<(int, int)>?[Props.Count];
            _navBlocked = new bool[Cols * Rows];
            _nonBushNavBlocked = new bool[Cols * Rows];
            for (int i = 0; i < _navBlocked.Length; i++)
            {
                bool solidTile = Tiles[i] is TileType.Building or TileType.Water or TileType.DeepWater;
                _navBlocked[i] = solidTile;
                _nonBushNavBlocked[i] = solidTile;
            }
            for (int i = 0; i < Props.Count; i++)
            {
                var p = Props[i];
                if (!p.Solid) continue;
                float reach = p.Radius + WalkerReach;
                int tx0 = (int)MathF.Floor((MathF.Min(p.X, p.X2) - reach) / tile), tx1 = (int)MathF.Floor((MathF.Max(p.X, p.X2) + reach) / tile);
                int tz0 = (int)MathF.Floor((MathF.Min(p.Z, p.Z2) - reach) / tile), tz1 = (int)MathF.Floor((MathF.Max(p.Z, p.Z2) + reach) / tile);
                for (int tz = Math.Max(tz0, 0); tz <= Math.Min(tz1, Rows - 1); tz++)
                {
                    for (int tx = Math.Max(tx0, 0); tx <= Math.Min(tx1, Cols - 1); tx++)
                    {
                        int t = tz * Cols + tx;
                        (buckets[t] ??= new List<int>()).Add(i);
                        // Nearest point of the tile's square to the prop's centre line.
                        float cx = Math.Clamp(p.X, tx * tile, (tx + 1) * tile), cz = Math.Clamp(p.Z, tz * tile, (tz + 1) * tile);
                        float d = p.Distance(cx, cz, out float nx, out float nz);
                        cx = Math.Clamp(nx, tx * tile, (tx + 1) * tile); cz = Math.Clamp(nz, tz * tile, (tz + 1) * tile);
                        d = MathF.Min(d, p.Distance(cx, cz, out _, out _));
                        if (d < p.Radius + NavRadius)
                        {
                            _navBlocked[t] = true;
                            if (p.Kind == PropKind.Bush)
                            {
                                (tileBushes[t] ??= new List<int>()).Add(i);
                                (bushFootprints[i] ??= new List<(int, int)>()).Add((tx, tz));
                            }
                            else _nonBushNavBlocked[t] = true;
                        }
                    }
                }
            }
            _tileProps = new int[]?[Cols * Rows];
            _tileBushes = new int[]?[Cols * Rows];
            for (int i = 0; i < buckets.Length; i++)
            {
                _tileProps[i] = buckets[i]?.ToArray();
                _tileBushes[i] = tileBushes[i]?.ToArray();
            }
            _bushFootprints = new (int, int)[]?[Props.Count];
            for (int i = 0; i < bushFootprints.Length; i++) _bushFootprints[i] = bushFootprints[i]?.ToArray();
            int stride = Cols + 2;
            _paddedNavMask = new byte[stride * (Rows + 2)];
            for (int i = 0; i < _paddedNavMask.Length; i++) _paddedNavMask[i] = TilePathfinder.MaskNav;
            for (int tz = 0; tz < Rows; tz++)
            {
                int srcRow = tz * Cols;
                int dstRow = (tz + 1) * stride + 1;
                for (int tx = 0; tx < Cols; tx++)
                    _paddedNavMask[dstRow + tx] = _navBlocked[srcRow + tx] ? TilePathfinder.MaskNav : (byte)0;
            }
            NavVersion++;
        }

        /// <summary>
        /// Precomputes the symmetric 1-tile padded terrain edge/cliff mask from <see cref="Relief"/>:
        /// sets <see cref="TilePathfinder.TerrainCliff"/> on cliff tiles (<see cref="IsCliff"/>) and
        /// symmetrically blocks any orthogonal edge whose tile-centre height difference exceeds
        /// <see cref="TilePathfinder.WalkerMaxStepCm"/> (140 cm, 35° over 2 m). Keeps <see cref="_paddedTerrainMask"/>
        /// empty and <see cref="_hasTerrainBlocks"/> false when flat or when no tile/edge is blocked.
        /// </summary>
        private void RebuildTerrainMask()
        {
            TerrainVersion++;
            var relief = Relief;
            if (relief == null || Cols <= 0 || Rows <= 0)
            {
                _paddedTerrainMask = Array.Empty<byte>();
                _hasTerrainBlocks = false;
                return;
            }

            // Fast zero-alloc check: skip allocating the mask if no tile is a cliff and no interior edge exceeds WalkerMaxStepCm.
            bool anyBlocked = false;
            for (int tz = 0; tz < Rows && !anyBlocked; tz++)
            {
                for (int tx = 0; tx < Cols; tx++)
                {
                    if (relief.IsCliff(tx, tz)) { anyBlocked = true; break; }
                    int h = relief.TileCenterHeightCm(tx, tz);
                    if (tx + 1 < Cols && Math.Abs(h - relief.TileCenterHeightCm(tx + 1, tz)) > TilePathfinder.WalkerMaxStepCm)
                    {
                        anyBlocked = true;
                        break;
                    }
                    if (tz + 1 < Rows && Math.Abs(h - relief.TileCenterHeightCm(tx, tz + 1)) > TilePathfinder.WalkerMaxStepCm)
                    {
                        anyBlocked = true;
                        break;
                    }
                }
            }

            if (!anyBlocked)
            {
                _paddedTerrainMask = Array.Empty<byte>();
                _hasTerrainBlocks = false;
                return;
            }

            int stride = Cols + 2;
            var mask = new byte[stride * (Rows + 2)];
            int lastRowStart = (Rows + 1) * stride;
            for (int i = 0; i < stride; i++)
            {
                mask[i] = TilePathfinder.TerrainBlockAll;
                mask[lastRowStart + i] = TilePathfinder.TerrainBlockAll;
            }
            for (int tz = 0; tz < Rows; tz++)
            {
                int rowStart = (tz + 1) * stride;
                mask[rowStart] = TilePathfinder.TerrainBlockAll;
                mask[rowStart + Cols + 1] = TilePathfinder.TerrainBlockAll;
            }

            for (int tz = 0; tz < Rows; tz++)
            {
                int pRow = (tz + 1) * stride + 1;
                for (int tx = 0; tx < Cols; tx++)
                {
                    int p = pRow + tx;
                    if (relief.IsCliff(tx, tz)) mask[p] |= TilePathfinder.TerrainCliff;
                    if (tx == 0) mask[p] |= TilePathfinder.TerrainBlockW;
                    if (tx == Cols - 1) mask[p] |= TilePathfinder.TerrainBlockE;
                    if (tz == 0) mask[p] |= TilePathfinder.TerrainBlockN;
                    if (tz == Rows - 1) mask[p] |= TilePathfinder.TerrainBlockS;
                    int h = relief.TileCenterHeightCm(tx, tz);
                    if (tx + 1 < Cols && Math.Abs(h - relief.TileCenterHeightCm(tx + 1, tz)) > TilePathfinder.WalkerMaxStepCm)
                    {
                        mask[p] |= TilePathfinder.TerrainBlockE;
                        mask[p + 1] |= TilePathfinder.TerrainBlockW;
                    }
                    if (tz + 1 < Rows && Math.Abs(h - relief.TileCenterHeightCm(tx, tz + 1)) > TilePathfinder.WalkerMaxStepCm)
                    {
                        mask[p] |= TilePathfinder.TerrainBlockS;
                        mask[p + stride] |= TilePathfinder.TerrainBlockN;
                    }
                }
            }

            _paddedTerrainMask = mask;
            _hasTerrainBlocks = true;
        }
    }
}
