using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Sim
{
    /// <summary>
    /// Doc 07 §8's load: "400 belt tiles, 5000 belt items". A load test's or a benchmark's factory
    /// (<c>--playtest-factory=TILES[:ITEMS]</c>, <see cref="SimSettings.Factory"/>; design choice 188): as a run starts, closed square
    /// rings of Conveyor Belts go up on free ground nearest the Post Office (but out of the carriers' way), and each is filled with
    /// letters to its share of the items, which then go round for good. A ring the
    /// raiders break is not mended: its mail falls back to the Intake as any belt's does.
    /// </summary>
    public sealed class FactoryPreset
    {
        public int Tiles = 400;
        public int Items = 5000;
        /// <summary>The side of a ring, in tiles (8: 28 belts a ring, on the ring's own tiles; what is inside it stays).</summary>
        public int Ring = 8;

        /// <summary>"400" or "400:5000"; false for anything else.</summary>
        public static bool TryParse(string text, out FactoryPreset preset)
        {
            preset = new FactoryPreset();
            string[] parts = text.Split(':');
            if (parts.Length > 2 || !int.TryParse(parts[0], out preset.Tiles) || preset.Tiles < 4 || preset.Tiles > 5000) return false;
            if (parts.Length == 2 && (!int.TryParse(parts[1], out preset.Items) || preset.Items < 0 || preset.Items > 50000)) return false;
            return true;
        }

        public override string ToString() => $"{Tiles} belt tiles, {Items} items";
    }

    public sealed partial class SimWorld
    {
        /// <summary>Above anything a run's spawner hands out and below the playtest letters' 0xF0000000.</summary>
        private const uint FactoryMailIdBase = 0xE0000000;
        /// <summary>How full a ring is filled: a full one would stand still, and stepping a still belt is not what is measured.</summary>
        private const float FactoryFill = 0.85f;
        /// <summary>Tiles kept free round every street tile, mailbox and the Post Office (design choice 188).</summary>
        private const int StreetMargin = 1, MailboxMargin = 3, PostOfficeMargin = 10;

        private readonly List<(int HeadX, int HeadZ, int Target)> _rings = new List<(int, int, int)>();
        private uint _factoryMail;
        private int _factoryHouse;

        /// <summary>Belt tiles the factory put up this run (0 without one).</summary>
        public int FactoryTiles { get; private set; }
        /// <summary>The items the factory's rings are filled to (at most what was asked).</summary>
        public int FactoryItemsTarget { get; private set; }
        public int FactoryRings => _rings.Count;

        private void ClearFactory()
        {
            _rings.Clear();
            FactoryTiles = FactoryItemsTarget = 0;
        }

        /// <summary>At the end of <see cref="SetUpRun"/>, after what was built is cleared.</summary>
        private void BuildFactory()
        {
            _rings.Clear();
            FactoryTiles = FactoryItemsTarget = 0;
            var f = Settings.Factory;
            if (f == null) return;
            var belt = FindBuilding("belt_mk1") ?? throw new InvalidOperationException("no belt_mk1 for the factory");
            int cols = Map.Cols, rows = Map.Rows;
            // Free tiles (as a carrier could build on them), and their prefix sums: a strip is free when its sum is its length.
            // Out of the carriers' way: a belt carries whoever stands on it, so none goes by a street's edge, a mailbox or the Post Office.
            var keepClear = new bool[cols * rows];
            void KeepClear(int x0, int z0, int x1, int z1)
            {
                for (int z = Math.Max(0, z0); z <= Math.Min(rows - 1, z1); z++)
                    for (int x = Math.Max(0, x0); x <= Math.Min(cols - 1, x1); x++)
                        keepClear[z * cols + x] = true;
            }
            for (int z = 0; z < rows; z++)
                for (int x = 0; x < cols; x++)
                    if (Map.GetTile(x, z) == World.TileType.Street) KeepClear(x - StreetMargin, z - StreetMargin, x + StreetMargin, z + StreetMargin);
            foreach (var d in Map.Destinations)
            {
                int mx = (int)(d.MailboxX / SimConstants.TileSize), mz = (int)(d.MailboxZ / SimConstants.TileSize);
                KeepClear(mx - MailboxMargin, mz - MailboxMargin, mx + MailboxMargin, mz + MailboxMargin);
            }
            var po = Map.PostOffice.Rect;
            KeepClear(po.X - PostOfficeMargin, po.Y - PostOfficeMargin, po.X + po.W - 1 + PostOfficeMargin, po.Y + po.H - 1 + PostOfficeMargin);

            var sum = new int[(cols + 1) * (rows + 1)];
            for (int z = 0; z < rows; z++)
                for (int x = 0; x < cols; x++)
                {
                    int free = !keepClear[z * cols + x] && BuildRules.CheckTile(Map, Constructs, x, z) == OpResult.Ok ? 1 : 0;
                    sum[(z + 1) * (cols + 1) + x + 1] = free + sum[z * (cols + 1) + x + 1] + sum[(z + 1) * (cols + 1) + x] - sum[z * (cols + 1) + x];
                }
            int Free(int x0, int z0, int w, int h) => sum[(z0 + h) * (cols + 1) + x0 + w] - sum[z0 * (cols + 1) + x0 + w] - sum[(z0 + h) * (cols + 1) + x0] + sum[z0 * (cols + 1) + x0];
            float px = Map.PostOffice.Rect.CenterX / SimConstants.TileSize, pz = Map.PostOffice.Rect.CenterZ / SimConstants.TileSize;
            // No belt of a ring points out of it, so rings may stand side by side (or one in another) without feeding each other.
            var taken = new bool[cols * rows];
            var tiles = new List<(int X, int Z, int Rot)>();
            var candidates = new List<(long Key, int X, int Z)>();
            // The asked-for side first; where the ground is too broken up for it (the Large Island's woods), smaller rings.
            for (int n = Math.Max(4, f.Ring); n >= 4 && FactoryTiles < f.Tiles; n -= 2)
            {
                int side = n;
                // Only the ring's own tiles need the ground: what stands inside it (a tree, a fence) is left standing.
                bool RingFree(int x0, int z0) =>
                    Free(x0, z0, side, 1) == side && Free(x0, z0 + side - 1, side, 1) == side
                    && Free(x0, z0 + 1, 1, side - 2) == side - 2 && Free(x0 + side - 1, z0 + 1, 1, side - 2) == side - 2;
                candidates.Clear();
                for (int z0 = 0; z0 + n <= rows; z0++)
                    for (int x0 = 0; x0 + n <= cols; x0++)
                    {
                        if (!RingFree(x0, z0)) continue;
                        float dx = x0 + n * 0.5f - px, dz = z0 + n * 0.5f - pz;
                        // Nearest the Post Office first; ties in tile order, so every run of a seed puts the rings in the same places.
                        candidates.Add(((long)(dx * dx + dz * dz) * cols * rows + z0 * cols + x0, x0, z0));
                    }
                candidates.Sort((p, q) => p.Key.CompareTo(q.Key));
                foreach (var (_, ax, az) in candidates)
                {
                    if (FactoryTiles >= f.Tiles) break;
                    int bx = ax + n - 1, bz = az + n - 1;
                    // Round clockwise: east along the top, south down the east side, west along the bottom, north up the west side.
                    tiles.Clear();
                    for (int x = ax; x < bx; x++) tiles.Add((x, az, 0));
                    for (int z = az; z < bz; z++) tiles.Add((bx, z, 1));
                    for (int x = bx; x > ax; x--) tiles.Add((x, bz, 2));
                    for (int z = bz; z > az; z--) tiles.Add((ax, z, 3));
                    bool clear = true;
                    foreach (var t in tiles) if (taken[t.Z * cols + t.X]) { clear = false; break; }
                    if (!clear) continue;
                    foreach (var t in tiles)
                    {
                        taken[t.Z * cols + t.X] = true;
                        Erect(belt, t.X, t.Z, t.Rot, EntityId.None);
                    }
                    FactoryTiles += tiles.Count;
                    _rings.Add((ax, az, tiles.Count));
                }
            }
            if (_rings.Count == 0) return;
            CompileBelts();
            // Each ring's share of the items by its length, never past what it can hold and still move.
            var letter = Content.MailKind("letter");
            int left = f.Items;
            for (int i = 0; i < _rings.Count; i++)
            {
                int length = _rings[i].Target;
                // One lane (see FillRing).
                int capacity = (int)(length * SimConstants.TileSize / letter.BeltLength * FactoryFill);
                int share = (int)Math.Round((double)f.Items * length / FactoryTiles);
                int target = Math.Min(capacity, Math.Min(left, i == _rings.Count - 1 ? left : share));
                left -= target;
                _rings[i] = (_rings[i].HeadX, _rings[i].HeadZ, target);
                FactoryItemsTarget += target;
                FillRing(Belts.SegmentAt(_rings[i].HeadX, _rings[i].HeadZ)!, target, letter);
            }
        }

        /// <summary>
        /// Letters evenly spaced round a ring, sent to the clients as the segment's whole state. All in
        /// one lane, as when a loop's seam still pushed its mail into one (design choices 188, 201): the
        /// load test's factory stays the one it has measured. Put on at the head instead, a piece at a
        /// time, the letters would leave gaps too small for another long before the share is on.
        /// </summary>
        private void FillRing(BeltSegment ring, int count, Content.MailKindDef letter)
        {
            const byte lane = BeltNetwork.LaneLeft;
            var items = new List<BeltItem>(count);
            float laneLen = ring.LaneLength(lane);
            float spacing = count > 0 ? laneLen / count : 0;
            for (int j = 0; j < count; j++)
            {
                var house = Map.Houses[_factoryHouse++ % Map.Houses.Count];
                var mail = new MailItem
                {
                    Id = FactoryMailIdBase + _factoryMail++, Kind = letter.Index, Address = house.Address, Value = 1,
                    SpawnShift = (byte)Run.Shift, DeadlineShift = (byte)(Run.Shift + letter.DeadlineOffsetShifts),
                };
                items.Add(new BeltItem { Mail = mail, Pos = laneLen - j * spacing, Lane = lane, Length = letter.BeltLength });
            }
            Belts.SetItems(ring, items);
            Events.Add(BeltState(ring, EntityId.None));
        }

        // --- the raid's floor ----------------------------------------------------------------------

        /// <summary>The kinds <see cref="SimSettings.RaidersAlive"/> brings in, in turn: the common ones on foot.</summary>
        private static readonly string[] FloorKinds = { "barbarian", "swarmling", "archer", "barbarian", "wall_breaker" };
        private int _floorRaider;

        /// <summary>
        /// Doc 07 §8's "40 enemies" for a load test or a benchmark (<c>--playtest-raiders=N</c>,
        /// <see cref="SimSettings.RaidersAlive"/>; design choice 191): through every Delivery, while fewer are
        /// up, one more raider a tick walks in by the raid's ways in, spread over the mouth.
        /// </summary>
        private void StepRaidFloor()
        {
            if (Run.Phase != RunPhase.Delivery || !RunModes.HasRaids(Run.Mode) || _enemies.Count >= Settings.RaidersAlive || Map.SpawnEdges.Count == 0) return;
            var def = Content.Enemy(FloorKinds[_floorRaider % FloorKinds.Length]);
            int n = _floorRaider++;
            // The raid's two ways in by turns (its first alone before it is chosen, or with only one).
            int way = n % 2 == 1 && _raidEdgeB >= 0 ? _raidEdgeB : Math.Max(0, _raidEdgeA);
            var edge = Map.SpawnEdges[way % Map.SpawnEdges.Count];
            float inward = n % 3, across = (n % 7 / 3f - 1f) * edge.HalfWidth;
            var spawned = SpawnEnemy(def, edge.X + edge.InX * inward + edge.InZ * across, edge.Z + edge.InZ * inward - edge.InX * across);
            if (spawned != null) spawned.Edge = edge.Index;
        }
    }
}
