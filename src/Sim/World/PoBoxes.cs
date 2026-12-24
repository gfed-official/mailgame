using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Sim.World
{
    /// <summary>
    /// Doc 02 §3.5 PO Box Bank: "inside PO district; 8–16 boxes; accepts letters only" (doc 03 §2.1: postcards and
    /// letters, the box number matching; design choice 171). A bank of boxes at the street in front of the Post Office,
    /// one destination with a box a unit, numbered past the street's last house like a dock. From the "poboxes" stream.
    /// </summary>
    public static class PoBoxes
    {
        public const int MinBoxes = 8, MaxBoxes = 16;

        /// <summary>Adds the bank to <paramref name="destinations"/> on the street the Post Office (<paramref name="po"/>) faces at <paramref name="streetY"/>.</summary>
        public static DestinationDef? Place(ContentDb content, uint seed, string suffix, List<DestinationDef> destinations, IReadOnlyList<StreetDef> streets, TileRect po, int streetY,
            int cols, byte[] tileDistrict)
        {
            var rng = new RngStream(seed, "poboxes" + suffix);
            int boxes = MinBoxes + rng.NextInt(MaxBoxes - MinBoxes + 1);
            // Before the hall's front, a tile in from its west end, on the verge row between it and the street.
            int tx = po.X + 1, tz = streetY - 1;
            StreetDef? street = null;
            foreach (var s in streets)
                if (s.Rect.Contains(tx, streetY)) { street = s; break; }
            if (street == null) return null;
            int number = 1;
            foreach (var d in destinations)
                if (d.Street.Name == street.Name) number = Math.Max(number, d.Address.Number + 1);
            var bank = new DestinationDef
            {
                Id = (ushort)destinations.Count,
                Type = content.DestinationType("pobox"),
                Address = new AddressId(street.District, street.Id, number),
                Street = street,
                Lot = new TileRect(po.X, tz, 4, 1),
                // The Post Office's hall stands behind it: its front faces the street.
                Building = new TileRect(po.X, po.Y, 4, po.H),
                MailboxX = (tx + 1) * SimConstants.TileSize,
                MailboxZ = tz * SimConstants.TileSize + 1f,
                Variant = 0,
                Units = boxes,
            };
            // Its verge is the Post Office's district (doc 02 §3.5 "inside PO district").
            for (int x = bank.Lot.X; x < bank.Lot.X + bank.Lot.W; x++) tileDistrict[tz * cols + x] = (byte)street.District;
            destinations.Add(bank);
            return bank;
        }

        /// <summary>
        /// Organic V-02 Small Island variant: places the PO Box Bank on an open verge tile next to the
        /// nearest District 1 street beside the Post Office, within walking reach of the spawn pad.
        /// </summary>
        internal static DestinationDef? PlaceOrganic(ContentDb content, uint seed, string suffix,
            List<DestinationDef> destinations, IReadOnlyList<StreetDef> streets, PostOfficeDef po,
            IReadOnlyList<MapChestDef> chests, TileType[] tiles, byte[] tileDistrict, int cols, int rows)
        {
            var rng = new RngStream(seed, "poboxes" + suffix);
            int boxes = MinBoxes + rng.NextInt(MaxBoxes - MinBoxes + 1);
            const float tile = SimConstants.TileSize;
            var poRect = po.Rect;

            bool TakenByDest(int tx, int tz)
            {
                float cx = (tx + 0.5f) * tile, cz = (tz + 0.5f) * tile;
                for (int i = 0; i < destinations.Count; i++)
                {
                    var d = destinations[i];
                    if (MathF.Abs(d.MailboxX - cx) < 1.5f && MathF.Abs(d.MailboxZ - cz) < 1.5f) return true;
                }
                for (int i = 0; i < chests.Count; i++)
                {
                    float dx = chests[i].X - cx, dz = chests[i].Z - cz;
                    if (dx * dx + dz * dz < 2.2f * 2.2f) return true;
                }
                if (MathF.Abs(po.IntakeX - cx) < 1.4f && MathF.Abs(po.IntakeZ - cz) < 1.4f) return true;
                if (po.HasShop && MathF.Abs(po.ShopX - cx) < 1.4f && MathF.Abs(po.ShopZ - cz) < 1.4f) return true;
                return false;
            }

            // Count existing houses per street id so the PO Box Bank prefers attaching to an addressed District 1 street.
            bool StreetHasHouses(int streetId)
            {
                for (int i = 0; i < destinations.Count; i++)
                    if (destinations[i].Street.Id == streetId) return true;
                return false;
            }

            StreetDef? bestStreet = null;
            int bestVx = -1, bestVz = -1;
            float bestScore = float.MaxValue;
            int[] dxs = { 1, -1, 0, 0 }, dzs = { 0, 0, 1, -1 };

            // Pass 0: verge tile directly adjacent to a District 1 street within [2.5, 15.5] m Manhattan of the pad.
            for (int i = 0; i < streets.Count; i++)
            {
                var s = streets[i];
                if (s.District != 1) continue;
                float streetBonus = StreetHasHouses(s.Id) ? -4f : 0f;
                var r = s.Rect;
                for (int sz = r.Y; sz < r.Y + r.H; sz++)
                {
                    for (int sx = r.X; sx < r.X + r.W; sx++)
                    {
                        for (int k = 0; k < 4; k++)
                        {
                            int vx = sx + dxs[k], vz = sz + dzs[k];
                            if (vx < 1 || vz < 1 || vx >= cols - 1 || vz >= rows - 1) continue;
                            var tt = tiles[vz * cols + vx];
                            if (tt != TileType.Grass && tt != TileType.Yard && tt != TileType.Beach) continue;
                            if (TakenByDest(vx, vz)) continue;
                            float mx = (vx + 0.5f) * tile, mz = (vz + 0.5f) * tile;
                            float manh = MathF.Abs(mx - po.SpawnPadX) + MathF.Abs(mz - po.SpawnPadZ);
                            if (manh < 2.5f || manh > 15.5f) continue;
                            float score = manh + streetBonus;
                            if (score < bestScore)
                            {
                                bestScore = score;
                                bestStreet = s;
                                bestVx = vx;
                                bestVz = vz;
                            }
                        }
                    }
                }
            }

            // Pass 1: if no District 1 street abuts within 15.5 m, place on an open verge/yard tile
            // within [2.5, 15.5] m of the pad and <= 5.5 m from the nearest District 1 street centreline.
            if (bestStreet == null)
            {
                int ptx = (int)MathF.Floor(po.SpawnPadX / tile), ptz = (int)MathF.Floor(po.SpawnPadZ / tile);
                for (int vz = Math.Max(1, ptz - 8); vz <= Math.Min(rows - 2, ptz + 8); vz++)
                {
                    for (int vx = Math.Max(1, ptx - 8); vx <= Math.Min(cols - 2, ptx + 8); vx++)
                    {
                        var tt = tiles[vz * cols + vx];
                        if (tt != TileType.Grass && tt != TileType.Yard && tt != TileType.Beach) continue;
                        if (TakenByDest(vx, vz)) continue;
                        float mx = (vx + 0.5f) * tile, mz = (vz + 0.5f) * tile;
                        float manh = MathF.Abs(mx - po.SpawnPadX) + MathF.Abs(mz - po.SpawnPadZ);
                        if (manh < 2.5f || manh > 15.5f) continue;

                        StreetDef? near = null;
                        float bestStDist = float.MaxValue;
                        for (int i = 0; i < streets.Count; i++)
                        {
                            var s = streets[i];
                            if (s.District != 1) continue;
                            RoutingGraph.CentreLine(s, out float x0, out float z0, out float x1, out float z1);
                            float cx = Math.Clamp(mx, x0, x1), cz = Math.Clamp(mz, z0, z1);
                            float d = MathF.Sqrt((mx - cx) * (mx - cx) + (mz - cz) * (mz - cz));
                            if (d < bestStDist) { bestStDist = d; near = s; }
                        }
                        if (near == null || bestStDist > 5.5f) continue;
                        float score = manh + bestStDist * 0.5f;
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestStreet = near;
                            bestVx = vx;
                            bestVz = vz;
                        }
                    }
                }
            }
            if (bestStreet == null) return null;

            int number = 1;
            foreach (var d in destinations)
                if (d.Street.Name == bestStreet.Name) number = Math.Max(number, d.Address.Number + 1);

            var bank = new DestinationDef
            {
                Id = (ushort)destinations.Count,
                Type = content.DestinationType("pobox"),
                Address = new AddressId(1, bestStreet.Id, number),
                Street = bestStreet,
                Lot = new TileRect(bestVx, bestVz, 1, 1),
                Building = new TileRect(poRect.X, poRect.Y, 4, poRect.H),
                MailboxX = (bestVx + 0.5f) * tile,
                MailboxZ = (bestVz + 0.5f) * tile,
                Variant = 0,
                Units = boxes,
            };
            tileDistrict[bestVz * cols + bestVx] = 1;
            destinations.Add(bank);
            return bank;
        }
    }
}
