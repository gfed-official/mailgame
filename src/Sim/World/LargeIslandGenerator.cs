using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Sim.World
{
    /// <summary>
    /// The Large Island from a seed (doc 02 §1, §3.1–§3.8, §3.11–§3.12; design choice 169): two or three towns along
    /// the south coast of an island 1000 m across, west of one another. The Post Office's town, a medium one of two
    /// streets, lies east, where its main street leaves the map (the raiders' first way in, as on the Small Island);
    /// an inlet of the sea parts it from the next town west — a large town of three streets, or a medium one of two
    /// with a small one of a single street beyond a long road further west. Either the inlet runs right through the
    /// island, and a ferry lane is marked across it between the two nearest beaches, or it ends short of the north
    /// and a dirt road leads round its head. The Post Office's town holds districts 1 and 2 (10–12 houses nearest the
    /// Post Office, then the rest); the other towns districts 3–5 in distance order, so the crossing is in play from
    /// shift 3, and the run ends near 60–70 houses. Each of the first two towns has a Business Dock on its beach. The
    /// same streams and integer tiles as the Small Island, so every machine builds the same island; a draw that fails
    /// validation is made again, at most eight times.
    /// </summary>
    public static class LargeIslandGenerator
    {
        public const string LargeIsland = "large_island";
        public const int Rows = WorldGenerator.Rows;
        /// <summary>The island's tiles a side: 1000 m (doc 02 §1).</summary>
        public const int TerrainSize = 500;
        /// <summary>Grass between a town's last lot and its bank, and the bank's beach, in tiles.</summary>
        public const int ShoreGap = 3, BankWidth = 2;
        /// <summary>Doc 01 §2.1 "end nearer 60–70": the houses a Large Island must have, and each of its districts.</summary>
        public const int MinHouses = 56, MaxHouses = 76, MinDistrictHouses = 8, MaxDistrictHouses = 18;
        private const int BeachRows = WorldGenerator.BeachRows;
        private const int MaxAttempts = 8;
        private const int Districts = 5;

        /// <summary>Deterministic §5.2 Large Island silhouette archetype for <paramref name="seed"/>.</summary>
        public static string LargeIslandArchetype(uint seed) => OrganicLargeIsland.AssignArchetype(seed);

        /// <summary>Summary metrics for the §5.4 200×200 irregular Large Island silhouette &amp; ridges.</summary>
        public readonly struct SilhouetteStats
        {
            public readonly string Archetype;
            public readonly int MaxHeightCm;
            public readonly int MaxSlopeCm;
            public readonly int CliffTiles;
            public readonly int LandComponents;
            public readonly int LandTiles;

            public float MaxHeightM => MaxHeightCm / 100f;
            public float MaxSlopePct => MaxSlopeCm / 2f;

            public SilhouetteStats(string archetype, int maxHeightCm, int maxSlopeCm, int cliffTiles, int landComponents, int landTiles)
            {
                Archetype = archetype;
                MaxHeightCm = maxHeightCm;
                MaxSlopeCm = maxSlopeCm;
                CliffTiles = cliffTiles;
                LandComponents = landComponents;
                LandTiles = landTiles;
            }
        }

        /// <summary>Computes the deterministic §5.4 irregular silhouette &amp; ridge metrics for <paramref name="seed"/>.</summary>
        public static SilhouetteStats ComputeSilhouetteStats(uint seed)
        {
            var r = OrganicLargeIsland.Generate(seed, salt: 0);
            return new SilhouetteStats(r.Archetype, r.MaxHeightCm, r.MaxSlopeCm, r.CliffTiles, r.LandComponentCount, r.LandTiles);
        }

        public static WorldMap Generate(ContentDb content, uint seed)
        {
            string? last = null;
            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                var map = TryGenerate(content, seed, attempt, out last);
                if (map != null) return map;
            }
            throw new InvalidOperationException($"seed {seed} makes no valid Large Island: {last}");
        }

        private sealed class Town
        {
            /// <summary>The columns its lots and cross streets lie in.</summary>
            public int X0, X1;
            /// <summary>Its main street's extent: on to the bank, the map's edge or the road.</summary>
            public int MainX0, MainX1;
            public bool North, South;
            public TileRect? Po;
            public WorldGenerator.StreetPlan Main = null!;
            public WorldGenerator.StreetPlan? NorthStreet, SouthStreet;
            public readonly List<(int X, bool North, bool South)> Cross = new List<(int, bool, bool)>();
            public readonly List<string> CrossNames = new List<string>();
            public readonly List<WorldGenerator.Segment> Segments = new List<WorldGenerator.Segment>();
            public int FirstDistrict, DistrictCount;
            /// <summary>Where its districts grow from, metres: the Post Office's pad, or where the way from it arrives.</summary>
            public float EntryX, EntryZ;
            public int BackX0 => Cross[0].X;
            public int BackX1 => Cross[Cross.Count - 1].X + 2;
            public int Houses
            {
                get
                {
                    int n = 0;
                    foreach (var s in Segments) n += s.Lots.Count;
                    return n;
                }
            }
        }

        private static WorldMap? TryGenerate(ContentDb content, uint seed, int attempt, out string? problem)
        {
            problem = null;
            string suffix = attempt == 0 ? "" : $"#{attempt}";
            var towns = new RngStream(seed, "towns" + suffix);
            var roads = new RngStream(seed, "roads" + suffix);
            var addresses = new RngStream(seed, "addresses" + suffix);
            const float tile = SimConstants.TileSize;

            // --- the frame: the towns west to east, the inlet between the last two ------------------------
            bool three = towns.Chance(500);
            bool through = towns.Chance(500);
            int mainY = 26 + towns.NextInt(3);
            int northY = mainY - 14, southY = mainY + 16;
            int wA = 66 + 2 * towns.NextInt(5);
            int wB = three ? 64 + 2 * towns.NextInt(5) : 74 + 2 * towns.NextInt(5);
            int wC = three ? 46 + 2 * towns.NextInt(4) : 0;
            int road = three ? 40 + towns.NextInt(9) : 0;
            int wI = 12 + 2 * towns.NextInt(3);
            int headY = through ? 0 : 8 + towns.NextInt(4);

            Town? c = null;
            int x = 0;
            if (three)
            {
                c = new Town { X0 = 0, X1 = wC, MainX0 = 0, MainX1 = wC };
                x = wC + road;
            }
            var b = new Town { X0 = x, X1 = x + wB, MainX0 = three ? x : 0, North = true, South = !three };
            int iX0 = b.X1 + ShoreGap + BankWidth, iX1 = iX0 + wI;
            b.MainX1 = iX0;
            var a = new Town { X0 = iX1 + BankWidth + ShoreGap, North = true, MainX0 = iX1 };
            a.X1 = a.X0 + wA;
            a.MainX1 = a.X1;
            int cols = a.X1;
            int rows = Rows;
            int poX = a.X0 + wA / 2 - 6 + towns.NextInt(5);
            var poRect = new TileRect(poX, mainY - 7, 6, 6);
            a.Po = poRect;
            // From the PO town out: the Post Office's, then west.
            var all = new List<Town> { a, b };
            if (c != null) all.Add(c);

            // --- cross streets (doc 02 §3.4: every 10–14 tiles; here 12–16, as the Small Island's) ---------
            foreach (var t in all)
            {
                if (!t.North && !t.South) continue;
                for (int cx = t.X0 + 8 + roads.NextInt(4); cx < t.X1 - 8; cx += 12 + roads.NextInt(5))
                {
                    if (t.Po is { } po && cx + 2 > po.X - 2 && cx < po.X + po.W + 2) cx = po.X + po.W + 3;
                    if (cx >= t.X1 - 8) break;
                    int which = roads.NextInt(10);
                    bool n = t.North && (!t.South || (which != 0 && which != 1));
                    bool s = t.South && (!t.North || (which != 2 && which != 3));
                    t.Cross.Add((cx, n, s));
                }
                if (t.Cross.Count < 2) { problem = "a town with fewer than two cross streets"; return null; }
                if (t.North) t.Cross[0] = (t.Cross[0].X, true, t.Cross[0].South);
                if (t.South) t.Cross[t.Cross.Count - 1] = (t.Cross[t.Cross.Count - 1].X, t.Cross[t.Cross.Count - 1].North, true);
            }

            // --- names (doc 02 §3.4: unique per map) ---------------------------------------------------------
            var pool = new List<string>(content.StreetNames);
            int wanted = 2 + (three ? 1 : 0);
            foreach (var t in all) wanted += 1 + (t.North ? 1 : 0) + (t.South ? 1 : 0) + t.Cross.Count;
            if (pool.Count < wanted) { problem = "not enough street names"; return null; }
            foreach (var t in all)
            {
                t.Main = new WorldGenerator.StreetPlan { Name = WorldGenerator.PickName(addresses, pool), Y = mainY, X0 = t.MainX0, X1 = t.MainX1 };
                if (t.North) t.NorthStreet = new WorldGenerator.StreetPlan { Name = WorldGenerator.PickName(addresses, pool), Y = northY, X0 = t.BackX0, X1 = t.BackX1 };
                if (t.South) t.SouthStreet = new WorldGenerator.StreetPlan { Name = WorldGenerator.PickName(addresses, pool), Y = southY, X0 = t.BackX0, X1 = t.BackX1 };
                foreach (var _ in t.Cross) t.CrossNames.Add(WorldGenerator.PickName(addresses, pool));
            }
            string? roadName = three ? WorldGenerator.PickName(addresses, pool) : null;
            string? inletRoadName = through ? null : WorldGenerator.PickName(addresses, pool);

            // --- lots along the frontages (doc 02 §3.4–§3.5) -----------------------------------------------
            foreach (var t in all)
            {
                void Frontage(WorldGenerator.StreetPlan street, bool isMain) =>
                    WorldGenerator.LayFrontage(street, Math.Max(street.X0, t.X0), Math.Min(street.X1, t.X1), t.Cross, t.Po, isMain, towns, t.Segments);
                Frontage(t.Main, isMain: true);
                if (t.NorthStreet != null) Frontage(t.NorthStreet, isMain: false);
                if (t.SouthStreet != null) Frontage(t.SouthStreet, isMain: false);
                t.Segments.RemoveAll(s => s.Lots.Count == 0 && !s.Keep);
            }

            // --- addresses (doc 02 §3.6): each street from its west end, odd north, even south --------------
            foreach (var t in all)
                foreach (var street in new[] { t.Main, t.NorthStreet, t.SouthStreet })
                    if (street != null) WorldGenerator.NumberStreetAddresses(street, t.Segments);

            // --- districts (doc 02 §3.7): the PO town's two, then the other towns' 3–5 in distance order -----
            a.EntryX = poRect.X * tile + 10f;
            a.EntryZ = poRect.Y * tile + 9f;
            a.FirstDistrict = 1;
            a.DistrictCount = 2;
            // The way from the Post Office arrives at the bank end of the next town's main street, and down the road at the last's east end.
            b.EntryX = b.MainX1 * tile;
            b.EntryZ = (mainY + 1) * tile;
            b.FirstDistrict = 3;
            b.DistrictCount = three ? 2 : 3;
            if (c != null)
            {
                c.EntryX = c.MainX1 * tile;
                c.EntryZ = (mainY + 1) * tile;
                c.FirstDistrict = 5;
                c.DistrictCount = 1;
            }
            int firstWant = 10 + towns.NextInt(3);
            foreach (var t in all)
            {
                var segs = t.Segments;
                WorldGenerator.SortSegmentsByDistance(segs, t.EntryX, t.EntryZ);
                int last = t.FirstDistrict + t.DistrictCount - 1;
                // The PO town's first district is the 10–12 houses nearest the Post Office; else the town's houses evenly.
                int want = t == a ? firstWant : (t.Houses + t.DistrictCount - 1) / t.DistrictCount;
                int district = t.FirstDistrict, inDistrict = 0;
                foreach (var seg in segs)
                {
                    if (inDistrict >= want && district < last && seg.Lots.Count > 0)
                    {
                        district++;
                        inDistrict = 0;
                        if (t == a) want = int.MaxValue;
                    }
                    seg.District = district;
                    inDistrict += seg.Lots.Count;
                }
            }
            var perDistrict = new int[Districts + 1];
            int houses = 0;
            foreach (var t in all)
                foreach (var seg in t.Segments)
                {
                    perDistrict[seg.District] += seg.Lots.Count;
                    houses += seg.Lots.Count;
                }
            if (houses < MinHouses || houses > MaxHouses) { problem = $"{houses} houses"; return null; }
            for (int d = 1; d <= Districts; d++)
                if (perDistrict[d] < MinDistrictHouses || perDistrict[d] > MaxDistrictHouses) { problem = $"district {d} has {perDistrict[d]} houses"; return null; }

            // --- the tile grid ---------------------------------------------------------------------------
            int allRows = rows + WorldGenerator.ShallowRows + WorldGenerator.DeepRows;
            var tiles = new TileType[cols * allRows];
            var tileDistrict = new byte[cols * allRows];
            void Fill(TileRect r, TileType type, int d) => WorldGenerator.FillTiles(tiles, tileDistrict, cols, allRows, r, type, d);
            Fill(new TileRect(0, rows - BeachRows, cols, BeachRows), TileType.Beach, 0);
            // The harbour basin under the beach: shelving under the west half of each town, deep under its east half (for its dock) and in the last rows.
            for (int y = rows; y < allRows; y++)
                for (int fx = 0; fx < cols; fx++)
                {
                    bool deep = y >= rows + WorldGenerator.ShallowRows;
                    foreach (var t in all)
                        if (fx >= (t.X0 + t.X1) / 2 && fx < t.X1) deep = true;
                    tiles[y * cols + fx] = deep ? TileType.DeepWater : TileType.Water;
                }
            // The inlet: beach banks, shelving water two tiles in from each and along its head, deep between, on into the basin.
            int bankTop = through ? 0 : headY - BankWidth;
            Fill(new TileRect(iX0 - BankWidth, bankTop, wI + 2 * BankWidth, rows - bankTop), TileType.Beach, 0);
            for (int y = headY; y < allRows; y++)
                for (int fx = iX0; fx < iX1; fx++)
                {
                    bool shelf = fx - iX0 < 2 || iX1 - 1 - fx < 2 || (!through && y == headY);
                    tiles[y * cols + fx] = shelf && y < rows + WorldGenerator.ShallowRows ? TileType.Water : TileType.DeepWater;
                }

            var districts = WorldGenerator.MakeDistricts(Districts);

            var streets = new List<StreetDef>();
            // The PO town's main street first: the first street is the one the raiders come in by (RaidRules.Gate).
            int nextStreet = 1;
            foreach (var t in all)
                foreach (var seg in t.Segments)
                {
                    if (seg.Street != t.Main) continue;
                    seg.Id = nextStreet++;
                    streets.Add(new StreetDef { Id = seg.Id, Name = seg.Street.Name, District = seg.District, Rect = new TileRect(seg.X0, seg.Street.Y, seg.X1 - seg.X0, 2) });
                }
            foreach (var t in all)
                foreach (var seg in t.Segments)
                {
                    if (seg.Street == t.Main) continue;
                    seg.Id = nextStreet++;
                    streets.Add(new StreetDef { Id = seg.Id, Name = seg.Street.Name, District = seg.District, Rect = new TileRect(seg.X0, seg.Street.Y, seg.X1 - seg.X0, 2) });
                }
            foreach (var t in all)
                for (int i = 0; i < t.Cross.Count; i++)
                {
                    var cr = t.Cross[i];
                    int y0 = cr.North ? northY : mainY, y1 = cr.South ? southY + 2 : mainY + 2;
                    int d = WorldGenerator.NearestDistrict(t.Segments, cr.X + 1, (y0 + y1) / 2);
                    streets.Add(new StreetDef { Id = nextStreet++, Name = t.CrossNames[i], District = d, Rect = new TileRect(cr.X, y0, 2, y1 - y0) });
                }
            // The long road to the last town, the main street's row run on (doc 02 §3.8 "dirt paths between towns"), in its district.
            if (c != null)
                streets.Add(new StreetDef { Id = nextStreet++, Name = roadName!, District = c.FirstDistrict, Rect = new TileRect(c.X1, mainY, b.X0 - c.X1, 2) });
            // Round the inlet's head: up from the PO town's north street, across north of the head, down to the next town's.
            if (!through)
            {
                int ry = headY - 6, d = b.FirstDistrict;
                int ax = a.BackX0, bx = b.BackX1 - 2;
                streets.Add(new StreetDef { Id = nextStreet++, Name = inletRoadName!, District = d, Rect = new TileRect(bx, ry, ax + 2 - bx, 2) });
                streets.Add(new StreetDef { Id = nextStreet++, Name = inletRoadName!, District = d, Rect = new TileRect(ax, ry, 2, northY - ry) });
                streets.Add(new StreetDef { Id = nextStreet++, Name = inletRoadName!, District = d, Rect = new TileRect(bx, ry, 2, northY - ry) });
            }
            foreach (var s in streets) Fill(s.Rect, TileType.Street, s.District);
            foreach (var t in all)
            {
                if (t.NorthStreet != null) Fill(new TileRect(t.BackX0, northY, t.BackX1 - t.BackX0, 2), TileType.Street, 0);
                if (t.SouthStreet != null) Fill(new TileRect(t.BackX0, southY, t.BackX1 - t.BackX0, 2), TileType.Street, 0);
            }

            // The Post Office (doc 02 §3.11), as on the Small Island: a 4 × 6 building with its yard to the east.
            var postOffice = WorldGenerator.BuildPostOffice(poRect, mainY, tiles, tileDistrict, cols, allRows);

            var allSegments = new List<WorldGenerator.Segment>();
            foreach (var t in all) allSegments.AddRange(t.Segments);
            var destinations = new List<DestinationDef>();
            WorldGenerator.AddHouses(content, allSegments, streets, towns, tiles, tileDistrict, cols, allRows, destinations);

            // Doc 02 §3.5: an Apartment Complex in the second town (medium or large), in its district of shift 4 (or 5); the
            // Post Office's town has no district past 2 and the third is small.
            Apartments.Place(content, seed, suffix, cols, tiles, tileDistrict, destinations, 4, three ? 4 : 5);
            // Doc 02 §3.5: the PO Box Bank, in front of the Post Office.
            PoBoxes.Place(content, seed, suffix, destinations, streets, poRect, mainY, cols, tileDistrict);

            // Doc 02 §3.5: Business Docks on the coast with deep water, "Yes on Large Island" — one on the beach of each of
            // the first two towns, at its east end, open from the Small Island's dock shift or the town's own, whichever is later.
            foreach (var t in new[] { a, b })
            {
                int opens = Math.Max(WorldGenerator.DockShift, t.FirstDistrict);
                var townStreets = new List<StreetDef>(t.Segments.Count);
                foreach (var seg in t.Segments) townStreets.Add(streets.Find(s => s.Id == seg.Id)!);
                WorldGenerator.PlaceBusinessDock(content, (t.X0 + t.X1) / 2, t.X1 - 6, rows, cols, allRows, opens, townStreets, tiles, tileDistrict, destinations);
            }

            // Oil seeps (doc 02 §3.2 "Marsh (Large Island) · low flat land near inlets"): two on the open grass by the
            // inlet's banks, two more out of the towns, far from the Post Office and from one another.
            var oil = new RngStream(seed, "oil" + suffix);
            var seeps = new List<(int X, int Z)>();
            int poCx = poRect.X + 3, poCz = poRect.Y + 3;
            for (int tries = 0; tries < 800 && seeps.Count < 4; tries++)
            {
                bool marsh = seeps.Count < 2 && tries < 400;
                int sx = marsh ? iX0 - 14 + oil.NextInt(wI + 28) : 2 + oil.NextInt(cols - 4);
                int sz = 2 + oil.NextInt(rows - BeachRows - 4);
                if (sx >= 2 && sx < cols - 2 && WorldGenerator.IsOpenSeep(tiles, cols, sx, sz, poCx, poCz, seeps)) seeps.Add((sx, sz));
            }

            // Doc 02 §3.8: where no walk joins a town to the Post Office's, a ferry lane between the two nearest beaches.
            var lanes = FerryLanes.Mark(cols, allRows, tiles, postOffice.SpawnPadX, postOffice.SpawnPadZ, destinations);
            if (lanes == null) { problem = "a town no walk nor ferry lane reaches"; return null; }

            // --- the irregular multi-lobe Large Island silhouette + smooth relief (V-03 §5.4) ------------
            var organic = OrganicLargeIsland.Generate(seed, salt: 0);
            if (organic.LandComponentCount != 1) { problem = $"island silhouette has {organic.LandComponentCount} components"; return null; }

            var (townX, townZ) = OrganicLargeIsland.ChooseTownOrigin(organic, cols, rows, allRows, TerrainSize);
            var corners = OrganicLargeIsland.BuildPlayableRelief(
                organic, cols, rows, allRows, tiles, poRect, destinations, lanes, townX, townZ, TerrainSize);

            var terrain = IslandTerrain.FromOrganicLargeIsland(
                seed, suffix, organic, TerrainSize, townX, townZ, cols, rows, allRows,
                tiles, corners, destinations, through ? (iX0, iX1) : null);

            var chests = WorldGenerator.MakePoChests(content, poRect);

            var map = new WorldMap
            {
                Id = LargeIsland,
                Name = $"Large Island #{seed}",
                Cols = cols,
                Rows = allRows,
                Tiles = tiles,
                TileDistrict = tileDistrict,
                Districts = districts,
                Streets = streets,
                Destinations = destinations,
                OilSeeps = seeps,
                FerryLanes = lanes,
                PostOffice = postOffice,
                Chests = chests,
                Terrain = terrain,
            };
            map.SetCornerHeightsCm(corners);
            map.ComputeHash();
            problem = WorldGenerator.Validate(map) ?? Check(map);
            return problem == null ? map : null;
        }

        /// <summary>
        /// Doc 12 M4's acceptance on top of doc 02 §3.12: at least one Business Dock, the districts 3–5 in the towns past
        /// the Post Office's, and V-03 relief invariants (0 cliffs on playable land, street grade ≤ 10%, lot spread ≤ 98 cm).
        /// Null when good.
        /// </summary>
        public static string? Check(WorldMap map)
        {
            int docks = 0;
            foreach (var d in map.Destinations) if (d.IsDock) docks++;
            if (docks == 0) return "no Business Dock";
            var stats = WorldGenerator.ComputeReliefStats(map);
            if (stats.CliffTiles > 0) return $"island has {stats.CliffTiles} cliff tiles";
            if (stats.MaxStreetStepCm > 20) return $"max street grade {stats.MaxStreetGradePct:F1}% exceeds 10.0%";
            if (stats.MaxLotSpreadCm > 98) return $"max lot spread {stats.MaxLotSpreadCm} cm exceeds 98 cm";
            return null;
        }
    }
}
