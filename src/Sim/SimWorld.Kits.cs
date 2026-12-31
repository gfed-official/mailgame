using System;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Sim
{
    /// <summary>
    /// The starting kits (doc 03 §4.4, doc 01 §5.2, doc 06 §5–§6): each player picks one in the
    /// Lobby from those their Postal Rank has opened. When the run starts every player present
    /// gets its personal items in their pockets, and the host's kit gives the team its items —
    /// into the chest by the Post Office, the map's "Depot" — and its vehicles, parked by the
    /// counter. Who joins in Prep gets the personal items as they come in.
    /// </summary>
    public sealed partial class SimWorld
    {
        /// <summary>The Postal Rank a player's Hello carries: it opens the kits up to it (and host rank opens perk pools / Lucky Drops).</summary>
        public void SetRank(Player p, int rank)
        {
            p.Rank = Math.Max(1, rank);
            if (Run.Phase == RunPhase.Lobby) SetPerkPoolRank();
        }

        private OpResult SetKitOp(Player p, in SimRequest r)
        {
            if (Run.Phase != RunPhase.Lobby) return OpResult.WrongPhase;
            if (r.Count >= Content.Kits.Count) return OpResult.BadRequest;
            var kit = Content.Kits[r.Count];
            if (kit.Rank > p.Rank) return OpResult.RankTooLow;
            p.Kit = kit;
            return OpResult.Ok;
        }

        /// <summary>
        /// Doc 10 §8: the look a carrier shows the others, a uniform, a cap and a carrier style of the content's. What the player's profile
        /// has opened is the client's to know (the server never sees a profile), so only the indices are checked.
        /// </summary>
        private OpResult SetLookOp(Player p, in SimRequest r)
        {
            // A guest may join in Prep (doc 06 §5) and bring its look along.
            if (Run.Phase != RunPhase.Lobby && Run.Phase != RunPhase.Prep) return OpResult.WrongPhase;
            int uniform = r.Count & 0x0F, cap = r.Count >> 4 & 0x0F, style = r.Count >> 8 & 0x0F;
            if (r.Count > 0xFFF || style >= Content.CarrierStyles.Count || uniform >= Content.Uniforms.Count || cap >= Content.Caps.Count) return OpResult.BadRequest;
            p.Look = r.Count;
            return OpResult.Ok;
        }

        private void GiveKits()
        {
            foreach (var p in _players) p.KitGiven = false;
            if (!Settings.StartingKits) return;
            foreach (var p in _players)
                if (!p.Away) GivePersonalKit(p);
            GiveTeamKit();
        }

        private void GivePersonalKit(Player p)
        {
            if (!Settings.StartingKits || p.KitGiven) return;
            p.KitGiven = true;
            var kit = p.Kit ?? Content.DefaultKit;
            if (kit.Backpack) EquipBackpack(p);
            // Into the inventory (doc 03 §4.4), then backpack if equipped, then hotbar if full.
            foreach (var s in kit.Personal)
            {
                var stack = ItemStack.OfItem(s.Item, s.Count);
                if (!Give(p.Inventory, stack) && !(p.HasBackpack && Give(p.Backpack, stack))) Give(p.Hotbar, stack);
            }
            Events.Add(new KitGivenEvent { Player = p.Id, Kit = kit.Index, Team = false });
        }

        /// <summary>
        /// Doc 02 §3.8: "the Sea kit / pier + rowboat are always available so this is never a soft lock". Whatever the
        /// kit, a ferry lane has the team's Rowboat moored at its near end when a run starts (design choice 169).
        /// </summary>
        private void MoorFerries()
        {
            if (Map.FerryLanes.Count == 0 || !Content.TryVehicle(FerryBoat, out var boat)) return;
            foreach (var lane in Map.FerryLanes)
            {
                // Out on the water a tile and a half from the near shore, along the lane, facing across.
                float len = MathF.Max(0.01f, lane.Length), ux = (lane.BX - lane.AX) / len, uz = (lane.BZ - lane.AZ) / len;
                AddVehicleAt(boat, lane.AX + ux * 3f, lane.AZ + uz * 3f, PerformativeMail.Sim.Vehicles.Vehicle.YawOf(ux, uz, 0f));
            }
        }

        /// <summary>The boat each ferry lane has moored at its near end.</summary>
        public const string FerryBoat = "rowboat";

        private void GiveTeamKit()
        {
            var host = GetPlayer(Run.Host);
            var kit = host?.Kit ?? Content.DefaultKit;
            // The map's chest by the Post Office stands for the Depot; without one, the host carries it.
            var depot = _mapChests.Count > 0 ? _mapChests[0] : host?.Inventory;
            if (depot != null)
                foreach (var s in kit.Team) Give(depot, ItemStack.OfItem(s.Item, s.Count));
            foreach (var v in kit.TeamVehicles) AddVehicle(v, host?.Id ?? Core.EntityId.None);
            foreach (var bp in kit.TeamBlueprints) Grant(bp, host?.Id ?? Core.EntityId.None);
            Events.Add(new KitGivenEvent { Player = host?.Id ?? Core.EntityId.None, Kit = kit.Index, Team = true });
        }
    }
}
