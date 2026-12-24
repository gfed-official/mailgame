using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Sim.World
{
    /// <summary>
    /// The town of a Small Island from a seed (doc 02 §2–§3, §3.3–§3.7, §3.11–§3.12): a main
    /// street through the town past the Post Office, a back street to either side tied to it by
    /// cross streets every 12–16 tiles (some only to one side), houses on 4 × 4 lots along the
    /// frontages with their mailboxes at the verge, a beach along the south shore, the street
    /// names from streets.json, addresses numbered from the west end (odd on the north side, even
    /// on the south), and districts of 8–12 houses grown from the Post Office out, street segment
    /// by street segment. Every stage draws from a stream of its own, all of it in integer tiles,
    /// so the server and every client build the same town from the same seed and agree on its
    /// hash; a town that fails validation (a mailbox the Post Office cannot walk to, an address
    /// twice) is drawn again, at most eight times.
    /// </summary>
    public static class WorldGenerator
    {
        /// <summary>The map id of a generated Small Island town.</summary>
        public const string SmallIsland = "small_island";
        /// <summary>Legacy flat town height (still used by <see cref="LargeIslandGenerator"/>).</summary>
        public const int Rows = 60;
        /// <summary>V-02 Small Island canvas dimensions in tiles (312 m × 252 m).</summary>
        public const int SmallCols = OrganicSmallIsland.DefaultCols;
        public const int SmallRows = OrganicSmallIsland.DefaultRows;
        public const int MaxDistricts = 5;
        private const int MaxAttempts = 8;
        internal const int BeachRows = 6;
        private const int LotSize = 4;
        /// <summary>Doc 02 §3.2: the harbour basin below the beach, inside the map — shallow rows, then deep ones.</summary>
        public const int ShallowRows = 3, DeepRows = 3;
        /// <summary>Doc 02 §3.5: the shift a Small Island's Business Dock opens.</summary>
        public const int DockShift = 4;
        /// <summary>How many oil seeps a Small Island has (design choice 116).</summary>
        public const int SeepCount = 3;

        /// <summary>Deterministic Small Island irregular silhouette archetype for <paramref name="seed"/>.</summary>
        public static string SmallIslandArchetype(uint seed) => OrganicSmallIsland.AssignArchetype(seed);

        /// <summary>Summary relief and landmass metrics for a generated <see cref="WorldMap"/>.</summary>
        public readonly struct ReliefStats
        {
            public readonly int MinHeightCm;
            public readonly int MaxHeightCm;
            public readonly int CliffTiles;
            public readonly int MaxStreetStepCm;
            public readonly int MaxLotSpreadCm;
            public readonly int LandComponents;

            public float MinHeightM => MinHeightCm / 100f;
            public float MaxHeightM => MaxHeightCm / 100f;
            public float MaxStreetGradePct => MaxStreetStepCm / 2f;

            public ReliefStats(int minHeightCm, int maxHeightCm, int cliffTiles, int maxStreetStepCm, int maxLotSpreadCm, int landComponents)
            {
                MinHeightCm = minHeightCm;
                MaxHeightCm = maxHeightCm;
                CliffTiles = cliffTiles;
                MaxStreetStepCm = maxStreetStepCm;
                MaxLotSpreadCm = maxLotSpreadCm;
                LandComponents = landComponents;
            }
        }

        /// <summary>Computes relief and landmass invariants on <paramref name="map"/>.</summary>
        public static ReliefStats ComputeReliefStats(WorldMap map)
        {
            int cols = map.Cols, rows = map.Rows;
            int minCm = 0, maxCm = 0;
            if (map.CornerCm is { Length: > 0 } corners)
            {
                minCm = int.MaxValue;
                maxCm = int.MinValue;
                for (int i = 0; i < corners.Length; i++)
                {
                    int v = corners[i];
                    if (v < minCm) minCm = v;
                    if (v > maxCm) maxCm = v;
                }
            }

            int cliffs = 0, maxStreetCm = 0;
            var land = new bool[cols * rows];
            for (int tz = 0; tz < rows; tz++)
            {
                int row = tz * cols;
                for (int tx = 0; tx < cols; tx++)
                {
                    var t = map.Tiles[row + tx];
                    bool isWater = t is TileType.Water or TileType.DeepWater;
                    land[row + tx] = !isWater;
                    if (isWater) continue;
                    int slope = map.TileMaxSlopeCm(tx, tz);
                    if (slope > IslandTerrain.CliffSlopeCm) cliffs++;
                    if (t == TileType.Street && slope > maxStreetCm) maxStreetCm = slope;
                }
            }

            int maxLotSpread = 0;
            for (int i = 0; i < map.Destinations.Count; i++)
            {
                var d = map.Destinations[i];
                if (d.IsDock || d.IsPoBoxBank) continue;
                int lotMin = int.MaxValue, lotMax = int.MinValue;
                for (int cz = d.Lot.Y; cz <= d.Lot.Y + d.Lot.H; cz++)
                    for (int cx = d.Lot.X; cx <= d.Lot.X + d.Lot.W; cx++)
                    {
                        int v = map.CornerHeightCm(cx, cz);
                        if (v < lotMin) lotMin = v;
                        if (v > lotMax) lotMax = v;
                    }
                int spread = lotMax - lotMin;
                if (spread > maxLotSpread) maxLotSpread = spread;
            }

            var (_, comps) = OrganicSmallIsland.Components(land, cols, rows);
            return new ReliefStats(minCm, maxCm, cliffs, maxStreetCm, maxLotSpread, comps.Count);
        }

        /// <summary>True for a map id the generator makes rather than a file: the Small Island or the Large Island.</summary>
        public static bool Generates(string mapId) => mapId == SmallIsland || mapId == LargeIslandGenerator.LargeIsland;

        /// <summary>The map a server or a client plays on: a file's, or the seed's island of that archetype.</summary>
        public static WorldMap Resolve(ContentDb content, string mapId, uint seed) =>
            mapId == SmallIsland ? Generate(content, seed)
            : mapId == LargeIslandGenerator.LargeIsland ? LargeIslandGenerator.Generate(content, seed)
            : content.Map(mapId);

        public static WorldMap Generate(ContentDb content, uint seed)
        {
            string? last = null;
            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                var map = TryGenerate(content, seed, attempt, out last);
                if (map != null) return map;
            }
            throw new InvalidOperationException($"seed {seed} makes no valid town: {last}");
        }

        internal sealed class Segment
        {
            public StreetPlan Street = null!;
            public int X0, X1;
            public readonly List<Lot> Lots = new List<Lot>();
            public int District;
            public int Id;
            /// <summary>A main street's or a road's: kept with no lots.</summary>
            public bool Keep;
        }

        internal sealed class StreetPlan
        {
            public string Name = "";
            /// <summary>Row of its top tile; it is two rows wide and runs from column X0 to X1 (exclusive).</summary>
            public int Y, X0, X1;
        }

        internal sealed class Lot
        {
            public TileRect Rect;
            public bool North;
            public int Number;
            public float MailboxX, MailboxZ;
        }

        internal static string PickName(RngStream addresses, List<string> pool)
        {
            int i = addresses.NextInt(pool.Count);
            string n = pool[i];
            pool.RemoveAt(i);
            return n;
        }

        internal static void LayFrontage(StreetPlan street, int lotX0, int lotX1, List<(int X, bool North, bool South)> cross,
            TileRect? poRect, bool isMain, RngStream towns, List<Segment> segments)
        {
            // Split at the cross streets: a segment runs from one crossing to the next.
            var cuts = new List<int> { street.X0 };
            foreach (var c in cross)
                if (c.X > street.X0 && c.X + 2 < street.X1) cuts.Add(c.X + 1);
            cuts.Add(street.X1);
            int first = segments.Count;
            for (int i = 0; i + 1 < cuts.Count; i++)
                segments.Add(new Segment { Street = street, X0 = cuts[i], X1 = cuts[i + 1], Keep = isMain });
            foreach (bool side in new[] { true, false })
            {
                int y = side ? street.Y - 1 - LotSize : street.Y + 3;
                for (int x = lotX0 + 2 + towns.NextInt(2); x + LotSize <= lotX1 - 2; )
                {
                    bool clear = true;
                    foreach (var c in cross)
                        if (x + LotSize > c.X - 1 && x < c.X + 3) { clear = false; break; }
                    if (clear && poRect is { } po && isMain && side && x + LotSize > po.X - 1 && x < po.X + po.W + 1) clear = false;
                    if (!clear) { x++; continue; }
                    // A gap of two or three tiles between neighbours: room for a tree or a walk round.
                    var lot = new Lot
                    {
                        Rect = new TileRect(x, y, LotSize, LotSize),
                        North = side,
                        MailboxX = (x + 2) * SimConstants.TileSize,
                        MailboxZ = side ? (y + LotSize) * SimConstants.TileSize + 1f : (y - 1) * SimConstants.TileSize + 1f,
                    };
                    for (int k = first; k < segments.Count; k++)
                    {
                        var seg = segments[k];
                        if (x + 2 >= seg.X0 && x + 2 < seg.X1) { seg.Lots.Add(lot); break; }
                    }
                    x += LotSize + 2 + towns.NextInt(2);
                }
            }
        }

        internal static void NumberStreetAddresses(StreetPlan street, List<Segment> segments)
        {
            var northLots = new List<Lot>();
            var southLots = new List<Lot>();
            foreach (var seg in segments)
                if (seg.Street == street)
                    foreach (var lot in seg.Lots) (lot.North ? northLots : southLots).Add(lot);
            northLots.Sort((a, b) => a.Rect.X.CompareTo(b.Rect.X));
            southLots.Sort((a, b) => a.Rect.X.CompareTo(b.Rect.X));
            for (int i = 0; i < northLots.Count; i++) northLots[i].Number = 2 * i + 1;
            for (int i = 0; i < southLots.Count; i++) southLots[i].Number = 2 * i + 2;
        }

        internal static void SortSegmentsByDistance(List<Segment> segments, float x, float z)
        {
            segments.Sort((a, b) =>
            {
                int c = SegmentDistance(a, x, z).CompareTo(SegmentDistance(b, x, z));
                return c != 0 ? c : a.X0.CompareTo(b.X0) != 0 ? a.X0.CompareTo(b.X0) : a.Street.Y.CompareTo(b.Street.Y);
            });
        }

        internal static void FillTiles(TileType[] tiles, byte[] tileDistrict, int cols, int maxRows, TileRect r, TileType type, int district)
        {
            for (int y = Math.Max(0, r.Y); y < Math.Min(maxRows, r.Y + r.H); y++)
                for (int x = Math.Max(0, r.X); x < Math.Min(cols, r.X + r.W); x++)
                {
                    tiles[y * cols + x] = type;
                    if (district > 0) tileDistrict[y * cols + x] = (byte)district;
                }
        }

        internal static List<DistrictDef> MakeDistricts(int count)
        {
            var districts = new List<DistrictDef>(count);
            for (int d = 1; d <= count; d++)
                districts.Add(new DistrictDef { Id = d, Name = d == 1 ? "Post Office District" : $"District {d}", UnlockShift = d });
            return districts;
        }

        internal static PostOfficeDef BuildPostOffice(TileRect poRect, int mainY, TileType[] tiles, byte[] tileDistrict, int cols, int maxRows)
        {
            var solid = new TileRect(poRect.X, poRect.Y, 4, 6);
            FillTiles(tiles, tileDistrict, cols, maxRows, poRect, TileType.Yard, 0);
            FillTiles(tiles, tileDistrict, cols, maxRows, solid, TileType.Building, 0);
            float ox = poRect.X * SimConstants.TileSize, oz = poRect.Y * SimConstants.TileSize;
            return new PostOfficeDef
            {
                Rect = poRect,
                Solid = new[] { solid },
                IntakeX = ox + 8f,
                IntakeZ = oz + 6f,
                HasShop = true,
                ShopX = ox + 8f,
                ShopZ = oz + 10f,
                SpawnPadX = ox + 10f,
                SpawnPadZ = oz + 9f,
                // Down the main street, east, the way the round goes and the raiders come.
                SpawnYaw = MathF.Atan2(-26f, -((mainY + 1) * SimConstants.TileSize - (oz + 9f))),
            };
        }

        internal static List<MapChestDef> MakePoChests(ContentDb content, TileRect poRect) => new List<MapChestDef>
        {
            // In the yard's north-east corner: the tile north of the Intake is the outfeed's (doc 04 §2.6).
            new MapChestDef
            {
                Id = 0, Container = content.Container("chest"),
                X = poRect.X * SimConstants.TileSize + 11f, Z = poRect.Y * SimConstants.TileSize + 0.8f, Yaw = -MathF.PI * 0.5f,
            },
        };

        internal static void AddHouses(ContentDb content, IEnumerable<Segment> segments, List<StreetDef> streets, RngStream towns,
            TileType[] tiles, byte[] tileDistrict, int cols, int maxRows, List<DestinationDef> destinations)
        {
            var house = content.DestinationType("house");
            int variant = towns.NextInt(12);
            foreach (var seg in segments)
            {
                var street = streets.Find(s => s.Id == seg.Id)!;
                seg.Lots.Sort((a, b) => a.North != b.North ? (a.North ? -1 : 1) : a.Rect.X.CompareTo(b.Rect.X));
                foreach (var lot in seg.Lots)
                {
                    // The house at the back of its lot, three tiles wide and two deep; the lawn before it.
                    var building = lot.North
                        ? new TileRect(lot.Rect.X, lot.Rect.Y, 3, 2)
                        : new TileRect(lot.Rect.X, lot.Rect.Y + 2, 3, 2);
                    FillTiles(tiles, tileDistrict, cols, maxRows, lot.Rect, TileType.Lot, seg.District);
                    FillTiles(tiles, tileDistrict, cols, maxRows, building, TileType.Building, seg.District);
                    // Neighbours never share a colour.
                    variant = (variant + 1 + towns.NextInt(4)) % 12;
                    destinations.Add(new DestinationDef
                    {
                        Id = (ushort)destinations.Count,
                        Type = house,
                        Address = new AddressId(seg.District, seg.Id, lot.Number),
                        Street = street,
                        Lot = lot.Rect,
                        Building = building,
                        MailboxX = lot.MailboxX,
                        MailboxZ = lot.MailboxZ,
                        Variant = variant,
                    });
                }
            }
        }

        internal static void PlaceBusinessDock(ContentDb content, int minX, int maxX, int rows, int cols, int maxRows, int opensShift,
            IEnumerable<StreetDef> candidateStreets, TileType[] tiles, byte[] tileDistrict, List<DestinationDef> destinations)
        {
            var dockType = content.DestinationType("business_dock");
            for (int x = maxX; x >= minX; x--)
            {
                var lot = new TileRect(x, rows - BeachRows, 4, BeachRows);
                bool free = true;
                for (int z = lot.Y; z < lot.Y + lot.H && free; z++)
                    for (int tx = lot.X; tx < lot.X + lot.W && free; tx++)
                        if (tiles[z * cols + tx] != TileType.Beach) free = false;
                for (int tx = lot.X; tx < lot.X + lot.W && free; tx++)
                    if (tiles[rows * cols + tx] != TileType.DeepWater) free = false;
                if (!free) continue;
                float mx = x * SimConstants.TileSize + 1f, mz = rows * SimConstants.TileSize - 1f;
                StreetDef? near = null;
                float best = float.MaxValue;
                foreach (var st in candidateStreets)
                {
                    if (st.District > opensShift) continue;
                    float sx = Math.Clamp(mx, st.Rect.X * SimConstants.TileSize, (st.Rect.X + st.Rect.W) * SimConstants.TileSize);
                    float sz = Math.Clamp(mz, st.Rect.Y * SimConstants.TileSize, (st.Rect.Y + st.Rect.H) * SimConstants.TileSize);
                    float d = (sx - mx) * (sx - mx) + (sz - mz) * (sz - mz);
                    if (d < best) { best = d; near = st; }
                }
                if (near == null) break;
                // Past the last number of the whole street (all its segments), so no house shares the dock's label.
                int number = 1;
                foreach (var d in destinations)
                    if (d.Street.Name == near.Name) number = Math.Max(number, d.Address.Number + 1);
                var building = new TileRect(x + 1, lot.Y, 3, 3);
                FillTiles(tiles, tileDistrict, cols, maxRows, lot, TileType.Lot, near.District);
                FillTiles(tiles, tileDistrict, cols, maxRows, building, TileType.Building, near.District);
                destinations.Add(new DestinationDef
                {
                    Id = (ushort)destinations.Count,
                    Type = dockType,
                    Address = new AddressId(near.District, near.Id, number),
                    Street = near,
                    Lot = lot,
                    Building = building,
                    MailboxX = mx,
                    MailboxZ = mz,
                    UnlockShift = opensShift,
                    LaidOn = TileType.Beach,
                });
                break;
            }
        }

        internal static bool IsOpenSeep(TileType[] tiles, int cols, int sx, int sz, int poCx, int poCz, List<(int X, int Z)> seeps)
        {
            if (Math.Abs(sx - poCx) + Math.Abs(sz - poCz) < 14) return false;
            for (int dz = -2; dz <= 2; dz++)
                for (int dx = -2; dx <= 2; dx++)
                    if (tiles[(sz + dz) * cols + sx + dx] != TileType.Grass) return false;
            foreach (var (qx, qz) in seeps) if (Math.Abs(qx - sx) + Math.Abs(qz - sz) < 10) return false;
            return true;
        }

        private sealed class OrganicRun
        {
            public TileRect Rect;
            public bool AlongX;
            public string Name = "";
            public int District;
            public int StreetId;
            public int RoadDist;
            public float EuclidFromPo;
            public readonly List<OrganicHouse> Houses = new List<OrganicHouse>();
        }

        private sealed class OrganicHouse
        {
            public TileRect Lot;
            public TileRect Building;
            public float MailboxX, MailboxZ;
            public int Number;
            public OrganicRun Run = null!;
            public int OriginalIndex;
        }

        private static WorldMap? TryGenerate(ContentDb content, uint seed, int attempt, out string? problem)
        {
            problem = null;
            string suffix = attempt == 0 ? "" : $"#{attempt}";
            var towns = new RngStream(seed, "towns" + suffix);
            var addresses = new RngStream(seed, "addresses" + suffix);

            const int cols = SmallCols;
            const int rows = SmallRows;
            const float tile = SimConstants.TileSize;

            // --- 1. Irregular multi-lobe coastline + C² relief + organic road/house layout (V-02 §5) ---
            var organic = OrganicSmallIsland.Generate(seed, cols, rows, salt: attempt);
            if (organic.LandComponentCount != 1) { problem = $"land has {organic.LandComponentCount} components"; return null; }

            var corners = (short[])organic.CornersCm.Clone();
            int gcols = organic.CoarseCols, grows = organic.CoarseRows;

            // Keep only the single 4-connected coarse road component reachable from the harbour hub.
            var roadDist = new int[grows * gcols];
            for (int i = 0; i < roadDist.Length; i++) roadDist[i] = -1;
            var connectedRoad = new bool[grows * gcols];
            int hubIdx = organic.HubNode.Gz * gcols + organic.HubNode.Gx;
            if ((uint)hubIdx < (uint)organic.CoarseRoadNodes.Length && organic.CoarseRoadNodes[hubIdx])
            {
                var q = new int[grows * gcols];
                int qh = 0, qt = 0;
                roadDist[hubIdx] = 0;
                connectedRoad[hubIdx] = true;
                q[qt++] = hubIdx;
                while (qh < qt)
                {
                    int cur = q[qh++];
                    int gx = cur % gcols, gz = cur / gcols;
                    int nd = roadDist[cur] + 1;
                    TryRoadStep(gx + 1, gz, nd);
                    TryRoadStep(gx - 1, gz, nd);
                    TryRoadStep(gx, gz + 1, nd);
                    TryRoadStep(gx, gz - 1, nd);
                }
                void TryRoadStep(int nx, int nz, int nd)
                {
                    if (nx < 0 || nx >= gcols || nz < 0 || nz >= grows) return;
                    int ni = nz * gcols + nx;
                    if (!organic.CoarseRoadNodes[ni] || connectedRoad[ni]) return;
                    connectedRoad[ni] = true;
                    roadDist[ni] = nd;
                    q[qt++] = ni;
                }
            }

            // Populate initial tile grid from the organic mask; quay apron tiles off the coarse road become Yard.
            var tiles = new TileType[cols * rows];
            var tileDistrict = new byte[cols * rows];
            for (int tz = 0; tz < rows; tz++)
            {
                int trow = tz * cols;
                int gz = tz / OrganicSmallIsland.CoarseStride;
                for (int tx = 0; tx < cols; tx++)
                {
                    byte raw = organic.RawTiles[trow + tx];
                    tiles[trow + tx] = raw switch
                    {
                        OrganicSmallIsland.TileWater => TileType.Water,
                        OrganicSmallIsland.TileDeep => TileType.DeepWater,
                        OrganicSmallIsland.TileBeach => TileType.Beach,
                        OrganicSmallIsland.TilePo => TileType.Yard,
                        OrganicSmallIsland.TileStreet => (gz < grows && tx / OrganicSmallIsland.CoarseStride < gcols
                            && connectedRoad[gz * gcols + tx / OrganicSmallIsland.CoarseStride])
                            ? TileType.Street : TileType.Yard,
                        _ => TileType.Grass,
                    };
                }
            }

            // --- 2. Decompose connected coarse road cells into 2-tile-wide axis-aligned StreetDef runs ---
            var runs = BuildOrganicRuns(connectedRoad, gcols, grows, roadDist);
            if (runs.Count == 0) { problem = "no connected streets"; return null; }

            // Group contiguous runs into ~6..10 cohesive named streets so map labels stay clean and legible.
            var pool = new List<string>(content.StreetNames);
            if (!NameOrganicRuns(runs, addresses, pool)) { problem = "not enough street names"; return null; }

            // --- 3. Post Office at the lower harbour cove + PO chest ---
            var poRect = organic.PostOfficeRect;
            float poPadX = poRect.X * tile + 10f, poPadZ = poRect.Y * tile + 9f;
            float nearStX = (organic.HubNode.Gx * 2 + 1) * tile, nearStZ = (organic.HubNode.Gz * 2 + 1) * tile;
            int spawnRefY = (int)MathF.Floor(nearStZ / tile);
            var po = BuildPostOffice(poRect, spawnRefY, tiles, tileDistrict, cols, rows);
            po = new PostOfficeDef
            {
                Rect = po.Rect,
                Solid = po.Solid,
                IntakeX = po.IntakeX,
                IntakeZ = po.IntakeZ,
                HasShop = po.HasShop,
                ShopX = po.ShopX,
                ShopZ = po.ShopZ,
                SpawnPadX = po.SpawnPadX,
                SpawnPadZ = po.SpawnPadZ,
                SpawnYaw = MathF.Atan2(-(nearStX - poPadX), -(nearStZ - poPadZ)),
            };
            var chests = MakePoChests(content, poRect);

            // Compute distance of every run from the Post Office.
            foreach (var run in runs)
            {
                float dx = run.Rect.CenterX - po.SpawnPadX, dz = run.Rect.CenterZ - po.SpawnPadZ;
                run.EuclidFromPo = MathF.Sqrt(dx * dx + dz * dz);
            }

            // --- 4. Attach organic hillside houses to roadside verges and build tucked house footprints ---
            var lotOccupied = new bool[cols * rows];
            for (int i = 0; i < organic.HouseLots.Count; i++)
            {
                var r = organic.HouseLots[i];
                for (int z = r.Y; z < r.Y + r.H; z++)
                    for (int x = r.X; x < r.X + r.W; x++)
                        if (x >= 0 && z >= 0 && x < cols && z < rows) lotOccupied[z * cols + x] = true;
            }

            var houses = new List<OrganicHouse>(organic.HouseLots.Count);
            var usedMailboxes = new List<(float X, float Z)>();
            for (int i = 0; i < organic.HouseLots.Count; i++)
            {
                var lot = organic.HouseLots[i];
                if (!FindRoadsideMailbox(lot, runs, tiles, lotOccupied, po, chests, usedMailboxes, cols, rows,
                        out OrganicRun? bestRun, out float mx, out float mz))
                    continue;
                var bld = BuildOrganicHouseFootprint(lot, mx, mz);
                var oh = new OrganicHouse
                {
                    Lot = lot,
                    Building = bld,
                    MailboxX = mx,
                    MailboxZ = mz,
                    Run = bestRun!,
                    OriginalIndex = i,
                };
                bestRun!.Houses.Add(oh);
                houses.Add(oh);
                usedMailboxes.Add((mx, mz));
            }
            if (houses.Count < 24) { problem = $"only {houses.Count} roadside houses"; return null; }

            // --- 5. Grow 3..5 districts from the Post Office out, whole street runs at a time ---
            runs.Sort((a, b) =>
            {
                int cmp = a.RoadDist.CompareTo(b.RoadDist);
                if (cmp != 0) return cmp;
                cmp = a.EuclidFromPo.CompareTo(b.EuclidFromPo);
                if (cmp != 0) return cmp;
                cmp = a.Rect.Y.CompareTo(b.Rect.Y);
                return cmp != 0 ? cmp : a.Rect.X.CompareTo(b.Rect.X);
            });

            int targetDistricts = houses.Count >= 36 ? MaxDistricts : houses.Count >= 26 ? 4 : 3;
            int district = 1, inDistrict = 0;
            const int wantPerDistrict = 8;
            foreach (var run in runs)
            {
                if (inDistrict >= wantPerDistrict && district < targetDistricts && run.Houses.Count > 0)
                {
                    district++;
                    inDistrict = 0;
                }
                run.District = district;
                inDistrict += run.Houses.Count;
            }
            int districtCount = district;

            // Ensure any two runs sharing the exact same centre tile agree on their district.
            var centerTileDistrict = new Dictionary<int, int>();
            foreach (var run in runs)
            {
                int ctx = (int)MathF.Floor(run.Rect.CenterX / tile);
                int ctz = (int)MathF.Floor(run.Rect.CenterZ / tile);
                int key = ctz * cols + ctx;
                if (centerTileDistrict.TryGetValue(key, out int existing))
                    run.District = existing;
                else
                    centerTileDistrict[key] = run.District;
            }

            var districts = MakeDistricts(districtCount);

            // Order streets with the longest District 1 stretch first, then remaining runs deterministically.
            int mainRunIdx = 0;
            int bestMainLen = -1;
            for (int i = 0; i < runs.Count; i++)
            {
                if (runs[i].District != 1) continue;
                int len = Math.Max(runs[i].Rect.W, runs[i].Rect.H);
                if (len > bestMainLen || (len == bestMainLen && runs[i].AlongX && !runs[mainRunIdx].AlongX))
                {
                    bestMainLen = len;
                    mainRunIdx = i;
                }
            }
            if (mainRunIdx > 0)
            {
                var mainRun = runs[mainRunIdx];
                runs.RemoveAt(mainRunIdx);
                runs.Insert(0, mainRun);
            }

            var streets = new List<StreetDef>(runs.Count);
            for (int i = 0; i < runs.Count; i++)
            {
                var run = runs[i];
                run.StreetId = i + 1;
                streets.Add(new StreetDef { Id = run.StreetId, Name = run.Name, District = run.District, Rect = run.Rect });
            }
            foreach (var s in streets) FillTiles(tiles, tileDistrict, cols, rows, s.Rect, TileType.Street, s.District);
            // Pin each street's centre tile district so DistrictAt(CenterX, CenterZ) always matches s.District.
            foreach (var s in streets)
            {
                int ctx = (int)MathF.Floor(s.Rect.CenterX / tile);
                int ctz = (int)MathF.Floor(s.Rect.CenterZ / tile);
                if (ctx >= 0 && ctx < cols && ctz >= 0 && ctz < rows)
                    tileDistrict[ctz * cols + ctx] = (byte)s.District;
            }

            // --- 6. Number addresses per named street (odd north/west, even south/east) and emit houses ---
            var byStreetName = new Dictionary<string, List<OrganicHouse>>(StringComparer.Ordinal);
            var streetNameOrder = new List<string>();
            foreach (var h in houses)
            {
                if (!byStreetName.TryGetValue(h.Run.Name, out var list))
                {
                    byStreetName[h.Run.Name] = list = new List<OrganicHouse>();
                    streetNameOrder.Add(h.Run.Name);
                }
                list.Add(h);
            }
            foreach (string name in streetNameOrder)
            {
                var list = byStreetName[name];
                var odd = new List<OrganicHouse>();
                var even = new List<OrganicHouse>();
                foreach (var h in list)
                {
                    bool isOdd = h.Building.CenterZ < h.MailboxZ - 0.01f
                        || (MathF.Abs(h.Building.CenterZ - h.MailboxZ) <= 0.01f && h.Building.CenterX < h.MailboxX);
                    (isOdd ? odd : even).Add(h);
                }
                int CmpHouse(OrganicHouse a, OrganicHouse b)
                {
                    int c = a.MailboxX.CompareTo(b.MailboxX);
                    if (c != 0) return c;
                    c = a.MailboxZ.CompareTo(b.MailboxZ);
                    return c != 0 ? c : a.OriginalIndex.CompareTo(b.OriginalIndex);
                }
                odd.Sort(CmpHouse);
                even.Sort(CmpHouse);
                for (int i = 0; i < odd.Count; i++) odd[i].Number = 2 * i + 1;
                for (int i = 0; i < even.Count; i++) even[i].Number = 2 * i + 2;
            }

            var houseType = content.DestinationType("house");
            var destinations = new List<DestinationDef>(houses.Count + 2);
            int variant = towns.NextInt(12);
            var streetById = new StreetDef[streets.Count + 1];
            foreach (var s in streets) streetById[s.Id] = s;
            foreach (var run in runs)
            {
                run.Houses.Sort((a, b) => a.Number.CompareTo(b.Number));
                var st = streetById[run.StreetId];
                foreach (var h in run.Houses)
                {
                    FillTiles(tiles, tileDistrict, cols, rows, h.Lot, TileType.Lot, run.District);
                    FillTiles(tiles, tileDistrict, cols, rows, h.Building, TileType.Building, run.District);
                    variant = (variant + 1 + towns.NextInt(4)) % 12;
                    destinations.Add(new DestinationDef
                    {
                        Id = (ushort)destinations.Count,
                        Type = houseType,
                        Address = new AddressId(run.District, run.StreetId, h.Number),
                        Street = st,
                        Lot = h.Lot,
                        Building = h.Building,
                        MailboxX = h.MailboxX,
                        MailboxZ = h.MailboxZ,
                        Variant = variant,
                    });
                }
            }

            // --- 7. Apartment Complex (districts 4–5), PO Box Bank (district 1), Business Dock (shift 4) ---
            Apartments.PlaceOrganic(content, seed, suffix, cols, rows, tiles, tileDistrict, corners, destinations, 4, 5);
            if (PoBoxes.PlaceOrganic(content, seed, suffix, destinations, streets, po, chests, tiles, tileDistrict, cols, rows) == null)
            {
                problem = "no room for PO Box Bank";
                return null;
            }
            if (!PlaceOrganicBusinessDock(content, cols, rows, po, streets, tiles, tileDistrict, corners, destinations))
            {
                problem = "no coastal deep-water site for Business Dock";
                return null;
            }

            // --- 8. Oil seeps on open reachable grass away from the Post Office ---
            var landReach = FloodReachableLand(tiles, cols, rows, (int)(po.SpawnPadX / tile), (int)(po.SpawnPadZ / tile));
            var oil = new RngStream(seed, "oil" + suffix);
            var seeps = new List<(int X, int Z)>();
            int poCx = poRect.X + 3, poCz = poRect.Y + 3;
            for (int tries = 0; tries < 1000 && seeps.Count < SeepCount; tries++)
            {
                int sx = 3 + oil.NextInt(cols - 6), sz = 3 + oil.NextInt(rows - 6);
                if (landReach[sz * cols + sx] && IsOpenSeep(tiles, cols, sx, sz, poCx, poCz, seeps))
                    seeps.Add((sx, sz));
            }
            if (seeps.Count < 2) { problem = $"only {seeps.Count} oil seeps"; return null; }

            // --- 9. IslandTerrain biome/backdrop + WorldMap + SetCornerHeightsCm BEFORE ComputeHash ---
            var terrain = IslandTerrain.FromOrganicSmallIsland(seed, suffix, cols, rows, tiles, corners, destinations);

            var map = new WorldMap
            {
                Id = SmallIsland,
                Name = $"Small Island #{seed}",
                Cols = cols,
                Rows = rows,
                Tiles = tiles,
                TileDistrict = tileDistrict,
                Districts = districts,
                Streets = streets,
                Destinations = destinations,
                OilSeeps = seeps,
                PostOffice = po,
                Chests = chests,
                Terrain = terrain,
            };
            map.SetCornerHeightsCm(corners);
            map.ComputeHash();
            problem = Validate(map) ?? ValidateOrganicRelief(map);
            return problem == null ? map : null;
        }

        private static List<OrganicRun> BuildOrganicRuns(bool[] connectedRoad, int gcols, int grows, int[] roadDist)
        {
            var runs = new List<OrganicRun>();
            const int S = OrganicSmallIsland.CoarseStride;

            void AddSplitRuns(bool alongX, int fixedCoord, int start, int end)
            {
                int cur = start;
                while (cur <= end)
                {
                    int rem = end - cur + 1;
                    int take = rem <= 10 ? rem : 7;
                    if (rem - take == 1) take--;
                    int segEnd = cur + take - 1;
                    int mid = (cur + segEnd) / 2;
                    int dist = alongX ? roadDist[fixedCoord * gcols + mid] : roadDist[mid * gcols + fixedCoord];
                    var rect = alongX
                        ? new TileRect(cur * S, fixedCoord * S, take * S, S)
                        : new TileRect(fixedCoord * S, cur * S, S, take * S);
                    runs.Add(new OrganicRun { Rect = rect, AlongX = alongX, RoadDist = dist });
                    cur = segEnd + 1;
                }
            }

            for (int gz = 0; gz < grows; gz++)
            {
                int gx = 0;
                while (gx < gcols)
                {
                    if (!connectedRoad[gz * gcols + gx]) { gx++; continue; }
                    int x0 = gx;
                    while (gx + 1 < gcols && connectedRoad[gz * gcols + gx + 1]) gx++;
                    if (gx > x0) AddSplitRuns(alongX: true, gz, x0, gx);
                    gx++;
                }
            }
            for (int gx = 0; gx < gcols; gx++)
            {
                int gz = 0;
                while (gz < grows)
                {
                    if (!connectedRoad[gz * gcols + gx]) { gz++; continue; }
                    int z0 = gz;
                    while (gz + 1 < grows && connectedRoad[(gz + 1) * gcols + gx]) gz++;
                    if (gz > z0) AddSplitRuns(alongX: false, gx, z0, gz);
                    gz++;
                }
            }
            return runs;
        }

        private static bool RunsTouch(OrganicRun a, OrganicRun b)
        {
            var ra = a.Rect;
            var rb = b.Rect;
            if (a.AlongX == b.AlongX)
            {
                if (a.AlongX)
                    return ra.Y == rb.Y && (ra.X + ra.W == rb.X || rb.X + rb.W == ra.X);
                return ra.X == rb.X && (ra.Y + ra.H == rb.Y || rb.Y + rb.H == ra.Y);
            }
            return ra.X < rb.X + rb.W && rb.X < ra.X + ra.W && ra.Y < rb.Y + rb.H && rb.Y < ra.Y + ra.H;
        }

        private static bool NameOrganicRuns(List<OrganicRun> runs, RngStream addresses, List<string> pool)
        {
            int n = runs.Count;
            var adj = new List<int>[n];
            for (int i = 0; i < n; i++) adj[i] = new List<int>();
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    if (RunsTouch(runs[i], runs[j])) { adj[i].Add(j); adj[j].Add(i); }

            static int Len(OrganicRun r) => Math.Max(r.Rect.W, r.Rect.H);

            var order = new List<int>(n);
            for (int i = 0; i < n; i++) order.Add(i);
            order.Sort((a, b) =>
            {
                int c = Len(runs[b]).CompareTo(Len(runs[a]));
                if (c != 0) return c;
                c = runs[a].Rect.Y.CompareTo(runs[b].Rect.Y);
                return c != 0 ? c : runs[a].Rect.X.CompareTo(runs[b].Rect.X);
            });

            var groupOf = new int[n];
            for (int i = 0; i < n; i++) groupOf[i] = -1;
            var groups = new List<List<int>>();

            foreach (int seedIdx in order)
            {
                if (groupOf[seedIdx] >= 0 || Len(runs[seedIdx]) < 6) continue;
                int gid = groups.Count;
                var grp = new List<int> { seedIdx };
                groupOf[seedIdx] = gid;
                int totalLen = Len(runs[seedIdx]);
                int head = seedIdx, tail = seedIdx;

                while (totalLen < 38 && grp.Count < 6)
                {
                    int bestNext = -1;
                    int bestScore = -1;
                    bool attachHead = false;
                    for (int endPass = 0; endPass < 2; endPass++)
                    {
                        int cur = endPass == 0 ? tail : head;
                        if (endPass == 1 && head == tail) break;
                        foreach (int nb in adj[cur])
                        {
                            if (groupOf[nb] >= 0) continue;
                            int score = Len(runs[nb]) + (runs[nb].AlongX == runs[cur].AlongX ? 100 : 0);
                            if (score > bestScore)
                            {
                                bestScore = score;
                                bestNext = nb;
                                attachHead = endPass == 1;
                            }
                        }
                    }
                    if (bestNext < 0) break;
                    groupOf[bestNext] = gid;
                    grp.Add(bestNext);
                    totalLen += Len(runs[bestNext]);
                    if (attachHead) head = bestNext; else tail = bestNext;
                }
                groups.Add(grp);
            }

            // Attach remaining short runs to an adjacent named group (flood outward until all named).
            for (bool progress = true; progress; )
            {
                progress = false;
                for (int i = 0; i < n; i++)
                {
                    if (groupOf[i] >= 0) continue;
                    int bestG = -1, bestLen = -1;
                    foreach (int nb in adj[i])
                    {
                        if (groupOf[nb] < 0) continue;
                        int l = Len(runs[nb]);
                        if (l > bestLen) { bestLen = l; bestG = groupOf[nb]; }
                    }
                    if (bestG >= 0) { groupOf[i] = bestG; groups[bestG].Add(i); progress = true; }
                }
            }
            for (int i = 0; i < n; i++)
            {
                if (groupOf[i] >= 0) continue;
                int gid = groups.Count;
                groupOf[i] = gid;
                groups.Add(new List<int> { i });
            }

            // Cap unique street names at 6 by merging shortest groups into adjacent groups for clean map labels.
            while (groups.Count > 6)
            {
                int smallG = -1, smallTotal = int.MaxValue;
                for (int g = 0; g < groups.Count; g++)
                {
                    if (groups[g].Count == 0) continue;
                    int tot = 0;
                    foreach (int ri in groups[g]) tot += Len(runs[ri]);
                    if (tot < smallTotal) { smallTotal = tot; smallG = g; }
                }
                if (smallG < 0) break;
                int mergeInto = -1, bestAdjTotal = -1;
                foreach (int ri in groups[smallG])
                    foreach (int nb in adj[ri])
                    {
                        int ng = groupOf[nb];
                        if (ng == smallG || ng < 0) continue;
                        int tot = 0;
                        foreach (int m in groups[ng]) tot += Len(runs[m]);
                        if (tot > bestAdjTotal) { bestAdjTotal = tot; mergeInto = ng; }
                    }
                if (mergeInto < 0) break;
                foreach (int ri in groups[smallG]) { groupOf[ri] = mergeInto; groups[mergeInto].Add(ri); }
                groups[smallG].Clear();
                groups.RemoveAt(smallG);
                for (int i = 0; i < n; i++) if (groupOf[i] > smallG) groupOf[i]--;
            }

            if (pool.Count < groups.Count) return false;
            var names = new string[groups.Count];
            for (int g = 0; g < groups.Count; g++) names[g] = PickName(addresses, pool);
            for (int i = 0; i < n; i++) runs[i].Name = names[groupOf[i]];
            return true;
        }

        private static bool FindRoadsideMailbox(TileRect lot, List<OrganicRun> runs, TileType[] tiles, bool[] lotOccupied,
            PostOfficeDef po, List<MapChestDef> chests, List<(float X, float Z)> usedMailboxes, int cols, int rows,
            out OrganicRun? bestRun, out float bestMx, out float bestMz)
        {
            const float tile = SimConstants.TileSize;
            bestRun = null;
            bestMx = bestMz = 0f;
            float bestScore = float.MaxValue;
            float lcx = lot.X + lot.W * 0.5f, lcz = lot.Y + lot.H * 0.5f;
            int[] dxs = { 1, -1, 0, 0 }, dzs = { 0, 0, 1, -1 };

            for (int ri = 0; ri < runs.Count; ri++)
            {
                var run = runs[ri];
                var r = run.Rect;
                // Quick bounding rejection (houses are within ~6 tiles of their street).
                float rx = Math.Clamp(lcx, r.X, r.X + r.W);
                float rz = Math.Clamp(lcz, r.Y, r.Y + r.H);
                if ((rx - lcx) * (rx - lcx) + (rz - lcz) * (rz - lcz) > 100f) continue;

                for (int sz = r.Y; sz < r.Y + r.H; sz++)
                {
                    for (int sx = r.X; sx < r.X + r.W; sx++)
                    {
                        for (int k = 0; k < 4; k++)
                        {
                            int vx = sx + dxs[k], vz = sz + dzs[k];
                            if (vx < 1 || vz < 1 || vx >= cols - 1 || vz >= rows - 1) continue;
                            if (lotOccupied[vz * cols + vx]) continue;
                            var vt = tiles[vz * cols + vx];
                            if (vt != TileType.Grass && vt != TileType.Beach) continue;
                            if (po.Rect.Contains(vx, vz)) continue;
                            // Ensure PlaytestSpot.Stand (1.3 m toward run.Rect) lands squarely on Street tiles.
                            float mx = (vx + 0.5f) * tile, mz = (vz + 0.5f) * tile;
                            bool tooClose = false;
                            for (int u = 0; u < usedMailboxes.Count; u++)
                                if (MathF.Abs(usedMailboxes[u].X - mx) < 1.5f && MathF.Abs(usedMailboxes[u].Z - mz) < 1.5f) { tooClose = true; break; }
                            if (tooClose) continue;
                            for (int c = 0; c < chests.Count; c++)
                            {
                                float cdx = chests[c].X - mx, cdz = chests[c].Z - mz;
                                if (cdx * cdx + cdz * cdz < 2.2f * 2.2f) { tooClose = true; break; }
                            }
                            if (tooClose) continue;

                            float vcx = vx + 0.5f, vcz = vz + 0.5f;
                            float nx = Math.Clamp(vcx, lot.X, lot.X + lot.W);
                            float nz = Math.Clamp(vcz, lot.Y, lot.Y + lot.H);
                            float edgeDistSq = (vcx - nx) * (vcx - nx) + (vcz - nz) * (vcz - nz);
                            float centerDistSq = (vcx - lcx) * (vcx - lcx) + (vcz - lcz) * (vcz - lcz);
                            float score = edgeDistSq + centerDistSq * 0.05f;
                            if (score < bestScore)
                            {
                                bestScore = score;
                                bestRun = run;
                                bestMx = mx;
                                bestMz = mz;
                            }
                        }
                    }
                }
            }
            return bestRun != null;
        }

        private static TileRect BuildOrganicHouseFootprint(TileRect lot, float mailboxX, float mailboxZ)
        {
            const float tile = SimConstants.TileSize;
            float dx = mailboxX / tile - (lot.X + lot.W * 0.5f);
            float dz = mailboxZ / tile - (lot.Y + lot.H * 0.5f);
            if (MathF.Abs(dz) >= MathF.Abs(dx))
            {
                int bw = Math.Min(lot.W, 3);
                int bh = 2;
                int bx = lot.X;
                int by = dz >= 0f ? lot.Y : lot.Y + lot.H - bh;
                return new TileRect(bx, by, bw, bh);
            }
            else
            {
                int bw = 2;
                int bh = Math.Min(lot.H, 3);
                int bx = dx >= 0f ? lot.X : lot.X + lot.W - bw;
                int by = lot.Y;
                return new TileRect(bx, by, bw, bh);
            }
        }

        private static bool[] FloodReachableLand(TileType[] tiles, int cols, int rows, int startX, int startZ)
        {
            var reach = new bool[cols * rows];
            if (startX < 0 || startZ < 0 || startX >= cols || startZ >= rows) return reach;
            bool Walkable(int x, int z)
            {
                if (x < 0 || z < 0 || x >= cols || z >= rows) return false;
                var t = tiles[z * cols + x];
                return t != TileType.Building && t != TileType.Water && t != TileType.DeepWater;
            }
            if (!Walkable(startX, startZ)) return reach;
            var q = new int[cols * rows];
            int qh = 0, qt = 0;
            int s = startZ * cols + startX;
            reach[s] = true;
            q[qt++] = s;
            int[] dxs = { 1, -1, 0, 0 }, dzs = { 0, 0, 1, -1 };
            while (qh < qt)
            {
                int cur = q[qh++];
                int cx = cur % cols, cz = cur / cols;
                for (int k = 0; k < 4; k++)
                {
                    int nx = cx + dxs[k], nz = cz + dzs[k];
                    if (!Walkable(nx, nz)) continue;
                    int ni = nz * cols + nx;
                    if (reach[ni]) continue;
                    reach[ni] = true;
                    q[qt++] = ni;
                }
            }
            return reach;
        }

        private static bool PlaceOrganicBusinessDock(ContentDb content, int cols, int rows, PostOfficeDef po,
            List<StreetDef> streets, TileType[] tiles, byte[] tileDistrict, short[] cornersCm, List<DestinationDef> destinations)
        {
            const float tile = SimConstants.TileSize;
            int cc = cols + 1;
            var dockType = content.DestinationType("business_dock");
            var landReach = FloodReachableLand(tiles, cols, rows, (int)(po.SpawnPadX / tile), (int)(po.SpawnPadZ / tile));

            // Flood outer ocean water from border (0, 0) so the dock's water berth always reaches open sea.
            var oceanReach = new bool[cols * rows];
            {
                var q = new int[cols * rows];
                int qh = 0, qt = 0;
                if (tiles[0] is TileType.Water or TileType.DeepWater) { oceanReach[0] = true; q[qt++] = 0; }
                int[] dxs = { 1, -1, 0, 0 }, dzs = { 0, 0, 1, -1 };
                while (qh < qt)
                {
                    int cur = q[qh++];
                    int cx = cur % cols, cz = cur / cols;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = cx + dxs[k], nz = cz + dzs[k];
                        if (nx < 0 || nz < 0 || nx >= cols || nz >= rows) continue;
                        int ni = nz * cols + nx;
                        if (oceanReach[ni] || (tiles[ni] != TileType.Water && tiles[ni] != TileType.DeepWater)) continue;
                        oceanReach[ni] = true;
                        q[qt++] = ni;
                    }
                }
            }

            // Collect existing mailbox tiles so the dock never covers a mailbox.
            var mbTaken = new bool[cols * rows];
            foreach (var d in destinations)
            {
                int tx = (int)MathF.Floor(d.MailboxX / tile), tz = (int)MathF.Floor(d.MailboxZ / tile);
                if (tx >= 0 && tz >= 0 && tx < cols && tz < rows) mbTaken[tz * cols + tx] = true;
            }

            TileRect bestLot = default;
            int bestSpread = int.MaxValue;
            float bestScore = float.NegativeInfinity;
            bool found = false;

            int[] heights = { 4, 3 };
            for (int pass = 0; pass < 4 && !found; pass++)
            {
                bool requireEast = pass < 2;
                int lh = heights[pass % 2];
                const int lw = 4;
                for (int y = 2; y + lh < rows - 2; y++)
                {
                    for (int x = 2; x + lw < cols - 2; x++)
                    {
                        float mx = x * tile + 1f;
                        if (requireEast && mx <= po.SpawnPadX) continue;
                        // Directly south of the entire dock front must be open ocean water.
                        bool waterFront = true;
                        for (int tx = x; tx < x + lw; tx++)
                        {
                            int wi = (y + lh) * cols + tx;
                            if (!oceanReach[wi]) { waterFront = false; break; }
                        }
                        if (!waterFront) continue;
                        // Lot tiles must all be Beach or Grass, clear of PO/houses/streets/mailboxes, and reachable on foot.
                        bool landOk = true;
                        int beachCnt = 0;
                        for (int tz = y; tz < y + lh && landOk; tz++)
                        {
                            int trow = tz * cols;
                            for (int tx = x; tx < x + lw; tx++)
                            {
                                var tt = tiles[trow + tx];
                                if ((tt != TileType.Beach && tt != TileType.Grass) || mbTaken[trow + tx]) { landOk = false; break; }
                                if (tt == TileType.Beach) beachCnt++;
                            }
                        }
                        if (!landOk || beachCnt == 0) continue;
                        if (!landReach[(y + lh - 1) * cols + x]) continue;
                        // Keep clear of PO by at least 2 tiles.
                        if (x < po.Rect.X + po.Rect.W + 2 && x + lw > po.Rect.X - 2 && y < po.Rect.Y + po.Rect.H + 2 && y + lh > po.Rect.Y - 2)
                            continue;

                        int minC = int.MaxValue, maxC = int.MinValue;
                        for (int cz = y; cz <= y + lh; cz++)
                            for (int cx = x; cx <= x + lw; cx++)
                            {
                                int v = cornersCm[cz * cc + cx];
                                if (v < minC) minC = v;
                                if (v > maxC) maxC = v;
                            }
                        int spread = maxC - minC;
                        if (spread > 98) continue;

                        // Prefer flat beach lots on the outer coast (near District 3–4, away from the Post Office).
                        float mz = (y + lh) * tile - 1f;
                        float distPo = MathF.Sqrt((mx - po.SpawnPadX) * (mx - po.SpawnPadX) + (mz - po.SpawnPadZ) * (mz - po.SpawnPadZ));
                        float distLate = float.MaxValue;
                        for (int si = 0; si < streets.Count; si++)
                        {
                            var st = streets[si];
                            if (st.District < 3 || st.District > DockShift) continue;
                            float sx = Math.Clamp(mx, st.Rect.X * tile, (st.Rect.X + st.Rect.W) * tile);
                            float sz = Math.Clamp(mz, st.Rect.Y * tile, (st.Rect.Y + st.Rect.H) * tile);
                            float d = MathF.Sqrt((sx - mx) * (sx - mx) + (sz - mz) * (sz - mz));
                            if (d < distLate) distLate = d;
                        }
                        if (distLate == float.MaxValue) distLate = 0f;
                        float score = beachCnt * 12f - spread * 2f - distLate * 0.45f + MathF.Min(distPo, 80f) * 0.2f;
                        if (!found || score > bestScore || (score == bestScore && spread < bestSpread))
                        {
                            found = true;
                            bestScore = score;
                            bestSpread = spread;
                            bestLot = new TileRect(x, y, lw, lh);
                        }
                    }
                }
            }
            if (!found) return false;

            float dmx = bestLot.X * tile + 1f;
            float dmz = (bestLot.Y + bestLot.H) * tile - 1f;
            StreetDef? near = null;
            float bestSt = float.MaxValue;
            // Attach to a District 3..DockShift street first so the shift-4 dock never inflates District 1/2 counts.
            for (int minDist = 3; minDist >= 1 && near == null; minDist -= 2)
            {
                foreach (var st in streets)
                {
                    if (st.District < minDist || st.District > DockShift) continue;
                    float sx = Math.Clamp(dmx, st.Rect.X * tile, (st.Rect.X + st.Rect.W) * tile);
                    float sz = Math.Clamp(dmz, st.Rect.Y * tile, (st.Rect.Y + st.Rect.H) * tile);
                    float d = (sx - dmx) * (sx - dmx) + (sz - dmz) * (sz - dmz);
                    if (d < bestSt) { bestSt = d; near = st; }
                }
            }
            if (near == null) return false;

            // Dredge existing shallow water directly south of the dock quay to DeepWater (corners already 0 cm).
            for (int tx = bestLot.X; tx < bestLot.X + bestLot.W; tx++)
            {
                for (int dz = 0; dz < 8; dz++)
                {
                    int wz = bestLot.Y + bestLot.H + dz;
                    if (wz >= rows) break;
                    int wi = wz * cols + tx;
                    if (tiles[wi] == TileType.DeepWater) break;
                    if (tiles[wi] == TileType.Water) tiles[wi] = TileType.DeepWater;
                    else break;
                }
            }

            int number = 1;
            foreach (var d in destinations)
                if (d.Street.Name == near.Name) number = Math.Max(number, d.Address.Number + 1);
            var building = new TileRect(bestLot.X + 1, bestLot.Y, 3, Math.Min(3, bestLot.H - 1));
            FillTiles(tiles, tileDistrict, cols, rows, bestLot, TileType.Lot, near.District);
            FillTiles(tiles, tileDistrict, cols, rows, building, TileType.Building, near.District);
            destinations.Add(new DestinationDef
            {
                Id = (ushort)destinations.Count,
                Type = dockType,
                Address = new AddressId(near.District, near.Id, number),
                Street = near,
                Lot = bestLot,
                Building = building,
                MailboxX = dmx,
                MailboxZ = dmz,
                UnlockShift = DockShift,
                LaidOn = TileType.Beach,
            });
            return true;
        }

        private static string? ValidateOrganicRelief(WorldMap map)
        {
            var stats = ComputeReliefStats(map);
            if (stats.LandComponents != 1) return $"island has {stats.LandComponents} land components";
            if (stats.CliffTiles > 0) return $"island has {stats.CliffTiles} cliff tiles";
            if (stats.MaxStreetStepCm > 20) return $"max street grade {stats.MaxStreetGradePct:F1}% exceeds 10.0%";
            if (stats.MaxLotSpreadCm > 98) return $"max lot spread {stats.MaxLotSpreadCm} cm exceeds 98 cm";
            return null;
        }

        internal static float SegmentDistance(Segment s, float x, float z)
        {
            float cx = (s.X0 + s.X1) * 0.5f * SimConstants.TileSize, cz = (s.Street.Y + 1) * SimConstants.TileSize;
            // Along the streets, not as the crow flies: across the blocks is the long way round.
            return MathF.Abs(cx - x) + MathF.Abs(cz - z) * 1.5f;
        }

        internal static int NearestDistrict(List<Segment> segments, int tx, int ty)
        {
            int best = 1;
            float bestD = float.MaxValue;
            foreach (var s in segments)
            {
                float d = MathF.Abs((s.X0 + s.X1) * 0.5f - tx) + MathF.Abs(s.Street.Y - ty);
                if (d < bestD) { bestD = d; best = s.District; }
            }
            return best;
        }

        /// <summary>How many of each node a town must have (doc 02 §3.12 "resource minimums").</summary>
        public static readonly (PropKind Kind, int Least)[] ResourceMinimums =
        {
            (PropKind.Tree, 30), (PropKind.Boulder, 15), (PropKind.Bush, 60), (PropKind.SandPile, 20),
        };

        /// <summary>
        /// Doc 02 §3.12: every mailbox can be walked to from the Post Office, every address is
        /// unique, there is room to build by the Post Office, and every district has houses.
        /// Null when the town is good, else what is wrong with it.
        /// </summary>
        public static string? Validate(WorldMap map)
        {
            var seen = new HashSet<AddressId>();
            foreach (var d in map.Destinations)
                if (!seen.Add(d.Address)) return $"address {d.Address} twice";
            var po = map.PostOffice;
            var path = new List<(float X, float Z)>();
            var scratch = new TilePathfinder.Scratch();
            // Where a walk can start: the pad, and the far end of every ferry lane whose near end can be walked to from one
            // of them (doc 02 §3.12 "by walking, or by walking plus a marked ferry lane").
            var starts = new List<(float X, float Z)> { (po.SpawnPadX, po.SpawnPadZ) };
            var crossed = new bool[map.FerryLanes.Count];
            for (bool grew = true; grew; )
            {
                grew = false;
                for (int i = 0; i < map.FerryLanes.Count; i++)
                {
                    if (crossed[i]) continue;
                    var lane = map.FerryLanes[i];
                    foreach (var (sx, sz) in starts)
                    {
                        if (TilePathfinder.Find(map, sx, sz, lane.AX, lane.AZ, path, scratch)) { starts.Add((lane.BX, lane.BZ)); crossed[i] = grew = true; break; }
                        if (TilePathfinder.Find(map, sx, sz, lane.BX, lane.BZ, path, scratch)) { starts.Add((lane.AX, lane.AZ)); crossed[i] = grew = true; break; }
                    }
                }
            }
            foreach (var d in map.Destinations)
            {
                int tx = (int)MathF.Floor(d.MailboxX / SimConstants.TileSize), tz = (int)MathF.Floor(d.MailboxZ / SimConstants.TileSize);
                if (map.IsSolid(tx, tz)) return $"the mailbox of {map.FormatAddress(d.Address)} is in a wall";
                bool reached = false;
                foreach (var (sx, sz) in starts)
                    if (TilePathfinder.Find(map, sx, sz, d.MailboxX, d.MailboxZ, path, scratch)) { reached = true; break; }
                if (!reached)
                    return map.FerryLanes.Count == 0 ? $"no walk from the Post Office to {map.FormatAddress(d.Address)}" : $"no walk nor ferry lane from the Post Office to {map.FormatAddress(d.Address)}";
            }
            foreach (var district in map.Districts)
            {
                bool any = false;
                foreach (var d in map.Destinations) any |= d.Address.District == district.Id;
                if (!any) return $"district {district.Id} has no houses";
            }
            // Room for a factory: open ground within 20 tiles of the Post Office.
            int open = 0;
            int ptx = (int)(po.SpawnPadX / SimConstants.TileSize), ptz = (int)(po.SpawnPadZ / SimConstants.TileSize);
            for (int z = ptz - 20; z <= ptz + 20; z++)
                for (int x = ptx - 20; x <= ptx + 20; x++)
                    if (map.InBounds(x, z) && (map.GetTile(x, z) == TileType.Grass || map.GetTile(x, z) == TileType.Beach) && !map.IsNavBlocked(x, z)) open++;
            if (open < 400) return $"only {open} open tiles by the Post Office";
            // The streets one network (doc 02 §3.8) — one a shore, where ferry lanes join them —, every mailbox at the side of one.
            if (map.Routes.Components() > 1 + map.FerryLanes.Count) return "the streets are not one network";
            foreach (var d in map.Destinations)
            {
                // A dock's zone is on the quay, reached over the beach and from the water.
                if (d.IsDock) continue;
                map.Routes.NearestEdge(d.MailboxX, d.MailboxZ, out _, out _, out float off);
                if (off > 6f) return $"the mailbox of {map.FormatAddress(d.Address)} is {off:F1} m from a street";
            }
            // Resource minimums: wood, stone and ore, fiber and berries, sand enough to build with.
            foreach (var (kind, least) in ResourceMinimums)
            {
                int count = 0;
                foreach (var p in map.Props) if (p.Kind == kind) count++;
                if (count < least) return $"only {count} {kind} nodes (at least {least})";
            }
            return null;
        }
    }
}
