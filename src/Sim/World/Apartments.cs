using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Sim.World
{
    /// <summary>
    /// Doc 02 §3.5 Apartment Complex: "4 × 6 lot; one Mail Room entrance with unit slots (6–12) … at most 1 per medium
    /// town, appears in shift 4–5 districts" (design choice 170). After a town's houses are laid out, one house of its
    /// districts 4–5 whose lot has two tiles of open grass beside it becomes a complex: the lot widened to six tiles, a
    /// block of five by three on it, its Mail Room entrance at the street where the house's mailbox was, and 6–12 units
    /// that mail is addressed to. The draw is the "apartments" stream's, so the town itself is drawn as before.
    /// </summary>
    public static class Apartments
    {
        public const int MinUnits = 6, MaxUnits = 12;
        private const int LotWidth = 6;

        /// <summary>
        /// Makes one house of districts <paramref name="fromDistrict"/>–<paramref name="toDistrict"/> (that
        /// <paramref name="inTown"/> lets through) a complex, in place in <paramref name="destinations"/> and the tiles;
        /// false when no house there has room.
        /// </summary>
        public static bool Place(ContentDb content, uint seed, string suffix, int cols, TileType[] tiles, byte[] tileDistrict,
            List<DestinationDef> destinations, int fromDistrict, int toDistrict, Func<DestinationDef, bool>? inTown = null)
        {
            var rng = new RngStream(seed, "apartments" + suffix);
            var candidates = new List<int>();
            for (int i = 0; i < destinations.Count; i++)
            {
                var d = destinations[i];
                if (d.Type.Id != "house" || d.Address.District < fromDistrict || d.Address.District > toDistrict) continue;
                if (inTown != null && !inTown(d)) continue;
                candidates.Add(i);
            }
            if (candidates.Count == 0) return false;
            int start = rng.NextInt(candidates.Count), units = MinUnits + rng.NextInt(MaxUnits - MinUnits + 1);
            var type = content.DestinationType("apartment");
            for (int k = 0; k < candidates.Count; k++)
            {
                int index = candidates[(start + k) % candidates.Count];
                var house = destinations[index];
                var lot = house.Lot;
                // East first, else west: the two tiles of the gap to the neighbour must be open grass the whole lot deep.
                int x0 = Open(cols, tiles, lot.X + lot.W, lot.Y, lot.H) ? lot.X : Open(cols, tiles, lot.X - 2, lot.Y, lot.H) ? lot.X - 2 : -1;
                if (x0 < 0) continue;
                bool north = house.Building.Y == lot.Y;
                var wide = new TileRect(x0, lot.Y, LotWidth, lot.H);
                // The block at the back of the lot, a tile in from each side; a row of lawn before it to the entrance.
                var block = new TileRect(x0, north ? lot.Y : lot.Y + 1, LotWidth - 1, 3);
                int d = house.Address.District;
                for (int z = wide.Y; z < wide.Y + wide.H; z++)
                    for (int x = wide.X; x < wide.X + wide.W; x++)
                    {
                        tiles[z * cols + x] = block.Contains(x, z) ? TileType.Building : TileType.Lot;
                        tileDistrict[z * cols + x] = (byte)d;
                    }
                destinations[index] = new DestinationDef
                {
                    Id = house.Id,
                    Type = type,
                    Address = house.Address,
                    Street = house.Street,
                    Lot = wide,
                    Building = block,
                    MailboxX = (x0 + LotWidth * 0.5f) * SimConstants.TileSize,
                    MailboxZ = house.MailboxZ,
                    Variant = house.Variant,
                    Units = units,
                };
                return true;
            }
            return false;
        }

        private static bool Open(int cols, TileType[] tiles, int x, int y, int h)
        {
            if (x < 0 || x + 2 > cols) return false;
            for (int z = y; z < y + h; z++)
                for (int dx = 0; dx < 2; dx++)
                {
                    int i = z * cols + x + dx;
                    if (i < 0 || i >= tiles.Length || tiles[i] != TileType.Grass) return false;
                }
            return true;
        }

        /// <summary>
        /// Organic V-02 Small Island variant: upgrades one district <paramref name="fromDistrict"/>–<paramref name="toDistrict"/>
        /// house into a 6×4 Apartment Complex (5×3 block) without overlapping streets, other lots, mailboxes, or
        /// violating the ≤ 98 cm corner-spread / 0-cliff relief invariants.
        /// </summary>
        internal static bool PlaceOrganic(ContentDb content, uint seed, string suffix, int cols, int rows,
            TileType[] tiles, byte[] tileDistrict, short[] cornersCm, List<DestinationDef> destinations,
            int fromDistrict, int toDistrict)
        {
            var rng = new RngStream(seed, "apartments" + suffix);
            var candidates = new List<int>();
            for (int i = 0; i < destinations.Count; i++)
            {
                var d = destinations[i];
                if (d.Type.Id != "house" || d.Address.District < fromDistrict || d.Address.District > toDistrict) continue;
                candidates.Add(i);
            }
            if (candidates.Count == 0) return false;
            int start = rng.NextInt(candidates.Count), units = MinUnits + rng.NextInt(MaxUnits - MinUnits + 1);
            var type = content.DestinationType("apartment");
            int cc = cols + 1;
            const int targetW = LotWidth, targetH = 4;

            // Precompute corners that must never move (streets, water/beach, PO yard).
            var lockedCorner = new bool[(rows + 1) * cc];
            for (int tz = 0; tz < rows; tz++)
                for (int tx = 0; tx < cols; tx++)
                {
                    var t = tiles[tz * cols + tx];
                    if (t is TileType.Street or TileType.Beach or TileType.Water or TileType.DeepWater or TileType.Yard)
                    {
                        int c0 = tz * cc + tx;
                        lockedCorner[c0] = lockedCorner[c0 + 1] = lockedCorner[c0 + cc] = lockedCorner[c0 + cc + 1] = true;
                    }
                }

            for (int k = 0; k < candidates.Count; k++)
            {
                int index = candidates[(start + k) % candidates.Count];
                var house = destinations[index];
                var lot = house.Lot;
                int mbTx = (int)MathF.Floor(house.MailboxX / SimConstants.TileSize);
                int mbTz = (int)MathF.Floor(house.MailboxZ / SimConstants.TileSize);

                int minX0 = lot.X + lot.W - targetW;
                int maxX0 = lot.X;
                int minY0 = lot.Y + lot.H - targetH;
                int maxY0 = lot.Y;

                // Try candidate 6x4 footprints containing the original lot (east-expanding first, then west).
                for (int y0 = maxY0; y0 >= minY0; y0--)
                {
                    for (int x0 = maxX0; x0 >= minX0; x0--)
                    {
                        if (x0 < 2 || y0 < 2 || x0 + targetW >= cols - 2 || y0 + targetH >= rows - 2) continue;
                        var wide = new TileRect(x0, y0, targetW, targetH);
                        if (wide.Contains(mbTx, mbTz)) continue;
                        if (!CanExpandOrganic(cols, rows, tiles, lot, wide, destinations, index)) continue;
                        if (!SeatLotCorners(cols, rows, cornersCm, lockedCorner, lot, wide)) continue;

                        bool north = house.MailboxZ >= (wide.Y + wide.H * 0.5f) * SimConstants.TileSize;
                        var block = new TileRect(wide.X, north ? wide.Y : wide.Y + 1, targetW - 1, 3);
                        int dist = house.Address.District;
                        for (int z = wide.Y; z < wide.Y + wide.H; z++)
                            for (int x = wide.X; x < wide.X + wide.W; x++)
                            {
                                tiles[z * cols + x] = block.Contains(x, z) ? TileType.Building : TileType.Lot;
                                tileDistrict[z * cols + x] = (byte)dist;
                            }
                        destinations[index] = new DestinationDef
                        {
                            Id = house.Id,
                            Type = type,
                            Address = house.Address,
                            Street = house.Street,
                            Lot = wide,
                            Building = block,
                            MailboxX = house.MailboxX,
                            MailboxZ = house.MailboxZ,
                            Variant = house.Variant,
                            Units = units,
                        };
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool CanExpandOrganic(int cols, int rows, TileType[] tiles, TileRect origLot, TileRect wide,
            List<DestinationDef> destinations, int selfIdx)
        {
            // All new tiles inside wide must be open Grass; 1-tile ring around wide must stay clear of streets and other lots/buildings.
            for (int z = wide.Y; z < wide.Y + wide.H; z++)
                for (int x = wide.X; x < wide.X + wide.W; x++)
                    if (!origLot.Contains(x, z) && tiles[z * cols + x] != TileType.Grass) return false;
            for (int z = wide.Y - 1; z <= wide.Y + wide.H; z++)
                for (int x = wide.X - 1; x <= wide.X + wide.W; x++)
                {
                    if (x < 0 || z < 0 || x >= cols || z >= rows) return false;
                    var t = tiles[z * cols + x];
                    if (t == TileType.Street) return false;
                    if (!origLot.Contains(x, z) && (t == TileType.Lot || t == TileType.Building || t == TileType.Yard)) return false;
                }
            for (int i = 0; i < destinations.Count; i++)
            {
                if (i == selfIdx) continue;
                var d = destinations[i];
                var o = d.Lot;
                if (o.X < wide.X + wide.W && wide.X < o.X + o.W && o.Y < wide.Y + wide.H && wide.Y < o.Y + o.H)
                    return false;
                int dmx = (int)MathF.Floor(d.MailboxX / SimConstants.TileSize);
                int dmz = (int)MathF.Floor(d.MailboxZ / SimConstants.TileSize);
                if (wide.Contains(dmx, dmz)) return false;
            }
            return true;
        }

        private static bool SeatLotCorners(int cols, int rows, short[] cornersCm, bool[] lockedCorner, TileRect origLot, TileRect wide)
        {
            int cc = cols + 1, cr = rows + 1;
            int minV = int.MaxValue, maxV = int.MinValue;
            long sum = 0;
            int cnt = 0;
            for (int cz = wide.Y; cz <= wide.Y + wide.H; cz++)
                for (int cx = wide.X; cx <= wide.X + wide.W; cx++)
                {
                    int v = cornersCm[cz * cc + cx];
                    if (v < minV) minV = v;
                    if (v > maxV) maxV = v;
                    sum += v; cnt++;
                }
            if (maxV - minV <= 98) return true;

            // Try clamping only the newly added non-locked corners of wide without introducing any edge > 136 cm.
            int mean = (int)Math.Round(sum / (double)cnt);
            var changes = new List<(int Idx, short OldVal, short NewVal)>();
            for (int cz = wide.Y; cz <= wide.Y + wide.H; cz++)
            {
                for (int cx = wide.X; cx <= wide.X + wide.W; cx++)
                {
                    if (cx >= origLot.X && cx <= origLot.X + origLot.W && cz >= origLot.Y && cz <= origLot.Y + origLot.H)
                        continue;
                    int idx = cz * cc + cx;
                    if (lockedCorner[idx]) continue;
                    short nv = (short)Math.Clamp((int)cornersCm[idx], mean - 44, mean + 44);
                    if (nv != cornersCm[idx])
                        changes.Add((idx, cornersCm[idx], nv));
                }
            }
            for (int i = 0; i < changes.Count; i++) cornersCm[changes[i].Idx] = changes[i].NewVal;

            minV = int.MaxValue; maxV = int.MinValue;
            for (int cz = wide.Y; cz <= wide.Y + wide.H; cz++)
                for (int cx = wide.X; cx <= wide.X + wide.W; cx++)
                {
                    int v = cornersCm[cz * cc + cx];
                    if (v < minV) minV = v;
                    if (v > maxV) maxV = v;
                }
            bool ok = maxV - minV <= 98;
            if (ok)
            {
                for (int i = 0; i < changes.Count && ok; i++)
                {
                    int idx = changes[i].Idx;
                    int cx = idx % cc, cz = idx / cc;
                    int v = cornersCm[idx];
                    if (cx > 0 && Math.Abs(v - cornersCm[idx - 1]) > 136) ok = false;
                    if (cx + 1 < cc && Math.Abs(v - cornersCm[idx + 1]) > 136) ok = false;
                    if (cz > 0 && Math.Abs(v - cornersCm[idx - cc]) > 136) ok = false;
                    if (cz + 1 < cr && Math.Abs(v - cornersCm[idx + cc]) > 136) ok = false;
                }
            }
            if (!ok)
            {
                for (int i = 0; i < changes.Count; i++) cornersCm[changes[i].Idx] = changes[i].OldVal;
            }
            return ok;
        }
    }
}
