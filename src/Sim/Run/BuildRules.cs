using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim.Run
{
    /// <summary>
    /// The rules of building by hand (doc 04 §1) that the server decides by and a client colours
    /// its ghost by: when one may build, what a recipe takes, which tiles take a construct, and
    /// what taking one down gives back.
    /// </summary>
    public static class BuildRules
    {
        /// <summary>Doc 01 §1 phase table: building in Prep and in Delivery, the raid included.</summary>
        public static bool IsOpen(RunPhase phase) => phase == RunPhase.Prep || phase == RunPhase.Delivery;

        /// <summary>Whether the team may build the recipe at all yet, materials aside.</summary>
        public static OpResult CheckRecipe(RecipeDef recipe, int shift, bool blueprintOwned)
        {
            if (recipe.Blueprint != null && !blueprintOwned) return OpResult.NeedsBlueprint;
            return recipe.UnlockShift > shift ? OpResult.RecipeLocked : OpResult.Ok;
        }

        /// <summary>Units of an item in the pockets (and with Shared Build, the Post Office's depot as well).</summary>
        public static int Have(GridContainer hotbar, GridContainer inventory, ItemDef item, GridContainer? depot = null, GridContainer? backpack = null) =>
            Count(hotbar, item) + Count(inventory, item) + (backpack == null ? 0 : Count(backpack, item)) + (depot == null ? 0 : Count(depot, item));

        public static int Count(GridContainer container, ItemDef item)
        {
            int n = 0;
            foreach (var e in container.Entries)
                if (e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == item.Index) n += e.Stack.ItemCount;
            return n;
        }

        /// <summary>True if the pockets hold everything the recipe takes.</summary>
        /// <summary>Doc 05 §5: what of one input of the recipe a ruin is rebuilt for (half, rounded up: never nothing of an input).</summary>
        public static int RuinCost(int count, float ratio) => Math.Min(count, (int)Math.Ceiling(count * ratio - 1e-6));

        /// <summary>Whether the pockets hold what rebuilding the ruin of <paramref name="def"/> takes.</summary>
        public static bool HasRuinMaterials(BuildingDef def, GridContainer hotbar, GridContainer inventory, GridContainer? depot = null, GridContainer? backpack = null)
        {
            foreach (var input in def.Recipe.Inputs)
                if (Have(hotbar, inventory, input.Item, depot, backpack) < RuinCost(input.Count, def.RuinRebuildRatio)) return false;
            return true;
        }

        public static bool HasMaterials(RecipeDef recipe, GridContainer hotbar, GridContainer inventory, GridContainer? depot = null, GridContainer? backpack = null)
        {
            foreach (var input in recipe.Inputs)
                if (Have(hotbar, inventory, input.Item, depot, backpack) < input.Count) return false;
            return true;
        }

        /// <summary>The longest line one drag lays (doc 04 §1.1), in tiles.</summary>
        public const int MaxLine = 16;

        /// <summary>
        /// Maximum tile edge step (cm over a 2 m tile) for solid buildings and machine-like pieces that
        /// need level ground: 15° (<c>200 * tan 15° = 53.59 cm → 54 cm</c>).
        /// </summary>
        public const int BuildingMaxSlopeCm = 54;

        /// <summary>
        /// Maximum corner height spread (<c>max - min</c> in cm across all corners of a building's land
        /// footprint tiles): 1.0 m (100 cm), matching <see cref="PlayableRelief.MaxBuildingPadCm"/>.
        /// </summary>
        public const int MaxBuildingCutFillCm = PlayableRelief.MaxBuildingPadCm;

        /// <summary>
        /// Maximum tile edge step (cm over a 2 m tile) for belt-family constructs (belts, splitters,
        /// mergers, ramps, elevated belts): 20° (<see cref="IslandTerrain.RockySlopeCm"/> = 73 cm).
        /// </summary>
        public const int BeltMaxSlopeCm = IslandTerrain.RockySlopeCm;

        /// <summary>
        /// Maximum vertical distance in metres between a builder's feet and the target build height.
        /// Single jump (1.2 m) and Bunny Hop double jump (2.4 m) remain well within this on flat ground.
        /// </summary>
        public const float VerticalBuildReach = 4f;

        /// <summary>
        /// The tiles of a drag line from the first to the last, which share a row or a column;
        /// false (and no tiles) for any other pair or a line longer than <see cref="MaxLine"/>.
        /// </summary>
        public static bool LineTiles(int x0, int z0, int x1, int z1, System.Collections.Generic.List<(int, int)> tiles)
        {
            tiles.Clear();
            if (x0 != x1 && z0 != z1) return false;
            int n = Math.Max(Math.Abs(x1 - x0), Math.Abs(z1 - z0)) + 1;
            if (n > MaxLine) return false;
            int dx = Math.Sign(x1 - x0), dz = Math.Sign(z1 - z0);
            for (int i = 0; i < n; i++) tiles.Add((x0 + dx * i, z0 + dz * i));
            return true;
        }

        public static float TileCentre(int t) => (t + 0.5f) * SimConstants.TileSize;

        /// <summary>
        /// Street placement rule (doc 04 §1.1): <paramref name="onStreet"/> buildings (elevated belts,
        /// buried pipes) and <paramref name="streetAlong"/> ground belts stand on any street tile in
        /// any direction (along, across, junctions, corners); everything else is refused with
        /// <see cref="OpResult.OnStreet"/>.
        /// </summary>
        public static OpResult CheckStreet(WorldMap map, int tx, int tz, bool onStreet, bool streetAlong, int rotation)
        {
            if (map.GetTile(tx, tz) != TileType.Street) return OpResult.Ok;
            return onStreet || streetAlong ? OpResult.Ok : OpResult.OnStreet;
        }

        /// <summary>
        /// Whether the ground of a tile takes a construct, whoever may be standing on it: open
        /// ground that satisfies the street rule, with no house, tree, fence or fixture of the map
        /// on it and nothing built there yet. When <paramref name="allowBushes"/> is true (belts), tiles
        /// nav-blocked solely by bushes are accepted as well.
        /// </summary>
        public static OpResult CheckTile(WorldMap map, ConstructField constructs, int tx, int tz, bool onStreet = false, bool streetAlong = false, int rotation = 0, bool allowBushes = false)
        {
            if (!map.InBounds(tx, tz)) return OpResult.BadRequest;
            // The street stays open: the mail has to get through, and so do the raiders (doc 04 §1.1);
            // ground belts, elevated belts and buried pipes may stand on any street tile in any direction.
            var street = CheckStreet(map, tx, tz, onStreet, streetAlong, rotation);
            if (street != OpResult.Ok) return street;
            if (map.IsWater(tx, tz)) return OpResult.NotOnWater;
            bool navBlocked = map.IsNavBlocked(tx, tz) && !(allowBushes && map.IsBushOnlyBlocked(tx, tz));
            if (navBlocked || constructs.Taken(tx, tz) || HoldsFixture(map, tx, tz)) return OpResult.Blocked;
            return OpResult.Ok;
        }

        /// <summary>A 1×1 non-ramp conveyor belt: may be re-oriented or replaced in place by another belt on the same level.</summary>
        public static bool IsFlatBelt(BuildingDef def) => def.Behaviour == BuildingBehaviour.Belt && !def.Ramp && def.TileCount == 1;

        /// <summary>True if placing <paramref name="def"/> on a tile may re-orient or replace <paramref name="existing"/> in place.</summary>
        public static bool CanReplaceBelt(BuildingDef def, Construct? existing) =>
            existing != null && IsFlatBelt(def) && IsFlatBelt(existing.Def) && def.Level == existing.Def.Level;

        /// <summary>
        /// Net materials taken and refunded when replacing <paramref name="existing"/> with <paramref name="def"/> in place.
        /// Same-def re-orientation is free (both lists empty); changing belt tier on the same level nets the new recipe
        /// against the old belt's phase/HP-scaled deconstruct refund.
        /// </summary>
        public static void ReplaceDelta(BuildingDef def, Construct existing, double refundRatio,
            List<(ItemDef Item, int Count)> take, List<(ItemDef Item, int Count)> give)
        {
            take.Clear();
            give.Clear();
            if (existing.Def == def) return;
            var oldInputs = existing.Def.Recipe.Inputs;
            var refund = RefundCounts(oldInputs, refundRatio, existing.Hp, existing.Def.Hp);
            var net = new List<(ItemDef Item, int Count)>();
            void Add(ItemDef item, int delta)
            {
                for (int i = 0; i < net.Count; i++)
                    if (net[i].Item == item) { net[i] = (item, net[i].Count + delta); return; }
                net.Add((item, delta));
            }
            foreach (var input in def.Recipe.Inputs) Add(input.Item, input.Count);
            for (int i = 0; i < oldInputs.Count; i++) if (refund[i] > 0) Add(oldInputs[i].Item, -refund[i]);
            foreach (var (item, count) in net)
            {
                if (count > 0) take.Add((item, count));
                else if (count < 0) give.Add((item, -count));
            }
        }

        /// <summary>Puts arbitrary item counts into pockets, inventory first; false if not all of it fits.</summary>
        public static bool GiveItems(ContentDb content, IReadOnlyList<(ItemDef Item, int Count)> items, GridContainer inventory, GridContainer hotbar, EntryIdAllocator ids)
        {
            for (int i = 0; i < items.Count; i++)
            {
                var (item, left) = items[i];
                while (left > 0)
                {
                    int n = Math.Min(left, Math.Max(1, item.MaxStack));
                    var stack = ItemStack.OfItem(item, n);
                    if (!InventoryOps.AutoPlace(content, inventory, stack, ids) && !InventoryOps.AutoPlace(content, hotbar, stack, ids)) return false;
                    left -= n;
                }
            }
            return true;
        }

        /// <summary>True if all <paramref name="items"/> have room in the pockets.</summary>
        public static bool ItemsFit(ContentDb content, IReadOnlyList<(ItemDef Item, int Count)> items, GridContainer inventory, GridContainer hotbar) =>
            items.Count == 0 || GiveItems(content, items, inventory.Clone(), hotbar.Clone(), new EntryIdAllocator(uint.MaxValue / 2));

        /// <summary>
        /// Whether a building turned so takes the ground from a tile on: every tile it would stand
        /// on (a Belt Ramp's two), by <see cref="CheckTile"/>; the first one's verdict that is not Ok.
        /// A flat conveyor belt may also replace or re-orient an existing flat belt on the same level.
        /// </summary>
        public static OpResult CheckPlacement(WorldMap map, ConstructField constructs, BuildingDef def, int tx, int tz, int rotation)
        {
            if (def.OnWater) return CheckOnWater(map, constructs, def, tx, tz, rotation);
            // Doc 10 §2.3: an Oil Pump goes on an oil seep.
            if (def.IsPump && map.InBounds(tx, tz) && !map.IsSeep(tx, tz)) return OpResult.NotOnSeep;
            if (def.IsPort) return CheckPort(map, constructs, def, tx, tz, rotation);
            if (IsFlatBelt(def) && map.InBounds(tx, tz) && constructs.RuinAt(tx, tz) == null && CanReplaceBelt(def, constructs.At(tx, tz)))
            {
                var street = CheckStreet(map, tx, tz, def.OnStreet, def.StreetAlong, rotation);
                if (street != OpResult.Ok) return street;
                if (map.IsWater(tx, tz)) return OpResult.NotOnWater;
                if ((map.IsNavBlocked(tx, tz) && !map.IsBushOnlyBlocked(tx, tz)) || HoldsFixture(map, tx, tz)) return OpResult.Blocked;
                return CheckSlope(map, def, tx, tz, rotation);
            }
            for (int i = 0; i < Math.Max(1, def.TileCount); i++)
            {
                var (x, z) = Construct.TileOf(tx, tz, rotation, i % def.Length, i / def.Length);
                var verdict = CheckTile(map, constructs, x, z, def.OnStreet, def.StreetAlong, rotation, allowBushes: def.Carries);
                if (verdict != OpResult.Ok) return verdict;
                // A Business Dock's yard is its unloading zone's way in: belts may run over it, nothing stands on it (design choice 114).
                if (map.DockAt(x, z) != null && !def.Carries) return OpResult.Blocked;
            }
            return CheckSlope(map, def, tx, tz, rotation);
        }

        /// <summary>
        /// Terrain slope, cliff, and footprint cut/fill rules for land-placed constructs, evaluated
        /// over the rotation-aware footprint tiles after existing tile checks pass. Returns
        /// <see cref="OpResult.Ok"/> immediately on flat maps (<see cref="WorldMap.Relief"/> is null)
        /// and for water-placed constructs (<see cref="BuildingDef.OnWater"/>).
        /// </summary>
        public static OpResult CheckSlope(WorldMap map, BuildingDef def, int tx, int tz, int rotation)
        {
            if (map.Relief == null || def.OnWater) return OpResult.Ok;

            int tiles = Math.Max(1, def.TileCount);

            // Belts, splitters, mergers, ramps, and elevated belts: gentle slopes up to 20° (73 cm), never on a cliff.
            if (def.Carries)
            {
                for (int i = 0; i < tiles; i++)
                {
                    var (x, z) = Construct.TileOf(tx, tz, rotation, i % def.Length, i / def.Length);
                    if (map.IsCliff(x, z) || map.TileMaxSlopeCm(x, z) > BeltMaxSlopeCm) return OpResult.TooSteep;
                }
                return OpResult.Ok;
            }

            // Straight pipes and underground pipes: allowed on any non-cliff slope (cliff refusal only).
            if (def.PipeRole == PipeRole.Pipe || def.PipeRole == PipeRole.Underground)
            {
                for (int i = 0; i < tiles; i++)
                {
                    var (x, z) = Construct.TileOf(tx, tz, rotation, i % def.Length, i / def.Length);
                    if (map.IsCliff(x, z)) return OpResult.TooSteep;
                }
                return OpResult.Ok;
            }

            // Solid buildings and machine-like pieces (walls, gates, chests, depots, alarm posts, spike strips,
            // sorters, inserters, vehicle depots, pumps, turrets, pipe inlet/outlet/junction, and the land
            // quay rows of a Small Port): <= 15° (54 cm) per tile and footprint cut/fill <= 1.0 m (100 cm).
            int minCm = int.MaxValue;
            int maxCm = int.MinValue;
            for (int i = 0; i < tiles; i++)
            {
                int along = i % def.Length;
                if (def.IsPort && along >= PortQuayRows) continue;
                var (x, z) = Construct.TileOf(tx, tz, rotation, along, i / def.Length);
                if (map.IsCliff(x, z) || map.TileMaxSlopeCm(x, z) > BuildingMaxSlopeCm) return OpResult.TooSteep;
                int h00 = map.CornerHeightCm(x, z);
                int h10 = map.CornerHeightCm(x + 1, z);
                int h01 = map.CornerHeightCm(x, z + 1);
                int h11 = map.CornerHeightCm(x + 1, z + 1);
                int lo = Math.Min(Math.Min(h00, h10), Math.Min(h01, h11));
                int hi = Math.Max(Math.Max(h00, h10), Math.Max(h01, h11));
                if (lo < minCm) minCm = lo;
                if (hi > maxCm) maxCm = hi;
            }
            if (minCm <= maxCm && maxCm - minCm > MaxBuildingCutFillCm) return OpResult.TooSteep;
            return OpResult.Ok;
        }

        /// <summary>
        /// Doc 04 §3.3: a Pier over shallow water on all its three tiles, built out from the shore
        /// (the tile behind it walkable ground or another pier's deck); a Rowboat on a tile of water
        /// of either depth. Nothing else may be built over them.
        /// </summary>
        public static OpResult CheckOnWater(WorldMap map, ConstructField constructs, BuildingDef def, int tx, int tz, int rotation)
        {
            if (!map.InBounds(tx, tz)) return OpResult.BadRequest;
            for (int i = 0; i < Math.Max(1, def.TileCount); i++)
            {
                var (x, z) = Construct.TileOf(tx, tz, rotation, i % def.Length, i / def.Length);
                if (!map.InBounds(x, z)) return OpResult.BadRequest;
                if (def.Deck ? !map.IsShallowWater(x, z) : !map.IsWater(x, z)) return OpResult.NotOnWater;
                if (constructs.Taken(x, z)) return OpResult.Blocked;
            }
            if (def.Deck)
            {
                var (bx, bz) = Construct.TileOf(tx, tz, rotation, -1, 0);
                if (!map.InBounds(bx, bz) || map.IsSolid(bx, bz) || (map.IsWater(bx, bz) && !Players.PlayerMovement.DeckOn(constructs, bx, bz))) return OpResult.NotFromShore;
            }
            return OpResult.Ok;
        }

        /// <summary>
        /// Doc 04 §3.3 Small Port, "3 × 4 with 2 tiles over deep water": its back two rows on open
        /// ground as anything built, its front two on deep water with nothing over it.
        /// </summary>
        public static OpResult CheckPort(WorldMap map, ConstructField constructs, BuildingDef def, int tx, int tz, int rotation)
        {
            for (int i = 0; i < def.TileCount; i++)
            {
                int along = i % def.Length;
                var (x, z) = Construct.TileOf(tx, tz, rotation, along, i / def.Length);
                if (!map.InBounds(x, z)) return OpResult.BadRequest;
                if (along < PortQuayRows)
                {
                    var verdict = CheckTile(map, constructs, x, z);
                    if (verdict != OpResult.Ok) return verdict;
                    if (map.DockAt(x, z) != null) return OpResult.Blocked;
                }
                else if (!map.IsWater(x, z) || map.IsShallowWater(x, z)) return OpResult.NotOnWater;
                else if (constructs.Taken(x, z)) return OpResult.Blocked;
            }
            return CheckSlope(map, def, tx, tz, rotation);
        }

        /// <summary>A Small Port's rows on land, from its back: the quay.</summary>
        public const int PortQuayRows = 2;

        /// <summary>
        /// True for a tile with something of the map on it that has to stay within reach: a
        /// mailbox, the Intake, the shop counter, a chest of the map, the pad and its seats.
        /// </summary>
        public static bool HoldsFixture(WorldMap map, int tx, int tz)
        {
            var po = map.PostOffice;
            if (OnTile(tx, tz, po.IntakeX, po.IntakeZ) || OnTile(tx, tz, po.SpawnPadX, po.SpawnPadZ)) return true;
            if (po.HasShop && OnTile(tx, tz, po.ShopX, po.ShopZ)) return true;
            for (int slot = 0; slot < PostOfficeDef.Seats; slot++)
            {
                po.Seat(slot, out float sx, out float sz);
                if (OnTile(tx, tz, sx, sz)) return true;
            }
            foreach (var d in map.Destinations)
                if (OnTile(tx, tz, d.MailboxX, d.MailboxZ)) return true;
            foreach (var c in map.Chests)
                if (OnTile(tx, tz, c.X, c.Z)) return true;
            return false;
        }

        private static bool OnTile(int tx, int tz, float x, float z) =>
            (int)MathF.Floor(x / SimConstants.TileSize) == tx && (int)MathF.Floor(z / SimConstants.TileSize) == tz;

        /// <summary>True if a body (a carrier, a raider) stands on the tile or reaches onto it.</summary>
        public static bool Touches(int tx, int tz, float x, float z, float radius)
        {
            const float tile = SimConstants.TileSize;
            float dx = x - Math.Clamp(x, tx * tile, (tx + 1) * tile), dz = z - Math.Clamp(z, tz * tile, (tz + 1) * tile);
            return dx * dx + dz * dz < radius * radius;
        }

        /// <summary>True if the middle of the tile is within <paramref name="range"/> of a point on the ground.</summary>
        public static bool InRange(int tx, int tz, float x, float z, float range)
        {
            float dx = TileCentre(tx) - x, dz = TileCentre(tz) - z;
            return dx * dx + dz * dz <= range * range;
        }

        /// <summary>
        /// Height above terrain (metres) of a belt-family construct's upper deck when placed at
        /// (<paramref name="tx"/>, <paramref name="tz"/>); 0 for non-belt constructs or ground-level belts.
        /// </summary>
        public static float BeltDeckOffsetY(Automation.BeltNetwork? belts, BuildingDef def, int tx, int tz, int rotation, int previewInLevel = -1)
        {
            if (!def.Carries) return 0f;
            int inLevel = previewInLevel >= 0 ? previewInLevel
                : belts != null ? belts.PreviewInLevel(tx, tz, def, rotation)
                : def.Ramp && rotation >= 4 ? 1 : def.Level;
            int highLevel = def.Ramp && rotation < 4 ? inLevel + 1 : inLevel;
            return highLevel * Automation.BeltNetwork.LevelHeight;
        }

        /// <summary>
        /// True if the builder's feet <paramref name="feetY"/> are within <see cref="VerticalBuildReach"/>
        /// of the terrain height at the centre of tile (<paramref name="tx"/>, <paramref name="tz"/>)
        /// (or, for raised belt-family pieces whose deck rises <paramref name="deckOffsetY"/> above
        /// terrain, within reach of the vertical span <c>[terrainY, terrainY + deckOffsetY]</c>).
        /// </summary>
        public static bool InVerticalRange(WorldMap map, int tx, int tz, float feetY, float deckOffsetY = 0f)
        {
            float groundY = map.HeightAt(TileCentre(tx), TileCentre(tz));
            float low = groundY;
            float high = deckOffsetY > 0f ? groundY + deckOffsetY : groundY;
            float clamped = Math.Clamp(feetY, low, high);
            return MathF.Abs(feetY - clamped) <= VerticalBuildReach;
        }

        /// <summary>The part of its materials a construct gives back when it is taken down (doc 04 §1.4): all of it in Prep, half in Delivery.</summary>
        public static double RefundRatio(Balance b, RunPhase phase) =>
            b.GetDouble(phase == RunPhase.Prep ? "deconstructRefundPrep" : "deconstructRefundDelivery");

        /// <summary>
        /// Units of one input that come back: the phase's part of what was put in, and of that as
        /// much as the construct has left of its HP. Rounded down.
        /// </summary>
        public static int Refund(int count, double ratio, int hp, int maxHp)
        {
            if (maxHp <= 0) return 0;
            double part = Math.Clamp(ratio, 0.0, 1.0) * Math.Clamp(hp, 0, maxHp) / maxHp;
            return (int)Math.Floor(count * part + 1e-9);
        }

        /// <summary>
        /// Units of each input that come back (playtest df77576: a Conveyor Belt, one Plank and one
        /// Iron Ingot, gave nothing back in Delivery). The part is reckoned over the materials as a
        /// whole, rounded down: each input gets its own share rounded down, and the units the whole
        /// has over those go one each to the inputs with the most left over, the dearer item first.
        /// Half of a belt is its Iron Ingot; half of a splitter (two Ingots and a Plank) one Ingot.
        /// </summary>
        public static int[] RefundCounts(IReadOnlyList<RecipeInput> inputs, double ratio, int hp, int maxHp)
        {
            var back = new int[inputs.Count];
            if (maxHp <= 0) return back;
            double part = Math.Clamp(ratio, 0.0, 1.0) * Math.Clamp(hp, 0, maxHp) / maxHp;
            int total = 0, given = 0;
            for (int i = 0; i < inputs.Count; i++)
            {
                total += inputs[i].Count;
                back[i] = Refund(inputs[i].Count, ratio, hp, maxHp);
                given += back[i];
            }
            int extra = (int)Math.Floor(total * part + 1e-9) - given;
            while (extra-- > 0)
            {
                int best = -1;
                double bestRest = 0;
                for (int i = 0; i < inputs.Count; i++)
                {
                    if (back[i] >= inputs[i].Count) continue;
                    double rest = inputs[i].Count * part - back[i];
                    if (best < 0 || rest > bestRest + 1e-9
                        || (Math.Abs(rest - bestRest) <= 1e-9 && inputs[i].Item.SellPrice > inputs[best].Item.SellPrice))
                    {
                        best = i;
                        bestRest = rest;
                    }
                }
                if (best < 0) break;
                back[best]++;
            }
            return back;
        }

        /// <summary>
        /// Puts what a construct gives back into the pockets, the inventory first. False (with
        /// whatever fitted put in) if not all of it has room: try it on copies first.
        /// </summary>
        public static bool GiveRefund(ContentDb content, RecipeDef recipe, double ratio, int hp, GridContainer inventory, GridContainer hotbar, EntryIdAllocator ids, GridContainer? backpack = null)
        {
            var counts = RefundCounts(recipe.Inputs, ratio, hp, recipe.Building.Hp);
            for (int i = 0; i < recipe.Inputs.Count; i++)
            {
                var input = recipe.Inputs[i];
                int left = counts[i];
                while (left > 0)
                {
                    int n = Math.Min(left, Math.Max(1, input.Item.MaxStack));
                    var stack = ItemStack.OfItem(input.Item, n);
                    if (!InventoryOps.AutoPlace(content, inventory, stack, ids)
                        && (backpack == null || !InventoryOps.AutoPlace(content, backpack, stack, ids))
                        && !InventoryOps.AutoPlace(content, hotbar, stack, ids)) return false;
                    left -= n;
                }
            }
            return true;
        }

        /// <summary>True if everything the construct gives back has room in the pockets.</summary>
        public static bool RefundFits(ContentDb content, RecipeDef recipe, double ratio, int hp, GridContainer inventory, GridContainer hotbar, GridContainer? backpack = null) =>
            GiveRefund(content, recipe, ratio, hp, inventory.Clone(), hotbar.Clone(), new EntryIdAllocator(uint.MaxValue / 2), backpack?.Clone());
    }
}
