using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Belts over bushes: any belt piece (ground belt, fast belt, ramp, elevated belt, splitter,
    /// merger) may be built on a tile nav-blocked solely by bushes. While a standing belt covers
    /// any tile of a bush's footprint, the bush is hidden, non-solid and unharvestable; removing
    /// or destroying the belt (even when it leaves a ruin) restores the bush and its picked state.
    /// Everything is derived deterministically from ConstructField + WorldMap with no extra state.
    /// </summary>
    public class BeltBushTests
    {
        private static ContentDb Db => TestContent.Db;
        private static BuildingDef Belt => Db.Building("belt_mk1");
        private static BuildingDef FastBelt => Db.Building("belt_mk2");
        private static BuildingDef Ramp => Db.Building("belt_mk1_ramp");
        private static BuildingDef Elevated => Db.Building("belt_mk1_elevated");
        private static BuildingDef Splitter => Db.Building("splitter");
        private static BuildingDef Merger => Db.Building("merger");
        private static BuildingDef Wall => Db.Building("wall_wood");
        private static BuildingDef Chest => Db.Building("chest");
        private static BuildingDef Pipe => Db.Building("pipe");
        private static BuildingDef Inserter => Db.Building("inserter");
        private static BuildingDef Sorter => Db.Building("address_sorter_mk1");

        private static SimWorld NewIslandWorld(uint seed = 11) =>
            new SimWorld(Db, new SimSettings { MapId = WorldGenerator.SmallIsland, Seed = seed, Raids = false });

        private static (SimWorld World, Player Host) InPrep(uint seed = 11, int startShift = 0)
        {
            var world = NewIslandWorld(seed);
            var host = world.AddPlayer("host")!;
            if (startShift > 0) world.SetPlaytest(host, PlaytestFlags.None, startShift);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            GiveMaterials(world, host);
            return (world, host);
        }

        private static void GiveMaterials(SimWorld world, Player p)
        {
            foreach (var (id, count) in new[] { ("plank", 40), ("iron_ingot", 40), ("log", 40), ("stone", 20) })
            {
                var item = Db.Item(id);
                for (int left = count; left > 0;)
                {
                    int n = Math.Min(left, item.MaxStack);
                    Assert.True(world.Give(p.Inventory, ItemStack.OfItem(item, n)));
                    left -= n;
                }
            }
        }

        private static void BuyBlueprint(SimWorld world, Player p, string shopId)
        {
            var bp = Db.ShopItem(shopId);
            world.Economy.AddLoot(bp.Price);
            SimDriver.Teleport(p, world.Map.PostOffice.ShopX, world.Map.PostOffice.ShopZ);
            SimDriver.StepTicks(world, 15);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, p, SimRequest.Buy(0, bp.Index)));
        }

        private static void StandNearTile(SimWorld world, Player p, int tx, int tz)
        {
            var map = world.Map;
            for (int r = 1; r <= 3; r++)
                for (int dz = -r; dz <= r; dz++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        int sx = tx + dx, sz = tz + dz;
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r || !map.InBounds(sx, sz)) continue;
                        if (map.IsNavBlocked(sx, sz)) continue;
                        SimDriver.Teleport(map, p, TileCentre(sx), TileCentre(sz));
                        SimDriver.StepTicks(world, 15);
                        return;
                    }
            throw new InvalidOperationException($"no open tile near ({tx}, {tz})");
        }

        /// <summary>
        /// Finds a PropKind.Bush on a real map whose footprint contains at least one bush-only
        /// buildable tile (no non-bush solid prop, street, water, building, dock, or fixture).
        /// Optionally requires an adjacent open tile (e.g. for a 2-tile ramp or walking across).
        /// </summary>
        private static (int BushIndex, int Tx, int Tz) FindCleanBushTile(WorldMap map, ConstructField constructs,
            Func<int, int, int, bool>? accept = null)
        {
            for (int i = 0; i < map.Props.Count; i++)
            {
                if (map.Props[i].Kind != PropKind.Bush) continue;
                var footprint = map.BushFootprint(i);
                if (footprint == null) continue;
                foreach (var (tx, tz) in footprint)
                {
                    if (!map.IsBushOnlyBlocked(tx, tz)) continue;
                    if (map.GetTile(tx, tz) == TileType.Street || map.IsWater(tx, tz) || HoldsFixture(map, tx, tz)) continue;
                    if (map.DockAt(tx, tz) != null || constructs.Taken(tx, tz)) continue;
                    if (accept != null && !accept(i, tx, tz)) continue;
                    return (i, tx, tz);
                }
            }
            throw new InvalidOperationException($"map {map.Id} has no matching bush-only tile");
        }

        /// <summary>Finds a tile nav-blocked by a non-bush solid prop of <paramref name="kind"/>.</summary>
        private static (int Tx, int Tz) FindPropBlockedTile(WorldMap map, PropKind kind)
        {
            for (int i = 0; i < map.Props.Count; i++)
            {
                var p = map.Props[i];
                if (p.Kind != kind || !p.Solid) continue;
                int tx = (int)MathF.Floor(p.X / SimConstants.TileSize);
                int tz = (int)MathF.Floor(p.Z / SimConstants.TileSize);
                if (map.InBounds(tx, tz) && map.IsNavBlocked(tx, tz) && !map.IsBushOnlyBlocked(tx, tz)
                    && map.GetTile(tx, tz) != TileType.Street && !map.IsWater(tx, tz))
                    return (tx, tz);
            }
            throw new InvalidOperationException($"map {map.Id} has no tile blocked by {kind}");
        }

        /// <summary>Finds a tile nav-blocked by BOTH a bush and a non-bush solid prop or building.</summary>
        private static (int Tx, int Tz) FindMixedBushAndSolidTile(WorldMap map)
        {
            for (int i = 0; i < map.Props.Count; i++)
            {
                if (map.Props[i].Kind != PropKind.Bush) continue;
                var footprint = map.BushFootprint(i);
                if (footprint == null) continue;
                foreach (var (tx, tz) in footprint)
                {
                    if (map.IsNavBlocked(tx, tz) && !map.IsBushOnlyBlocked(tx, tz)
                        && map.GetTile(tx, tz) != TileType.Street && !map.IsWater(tx, tz))
                        return (tx, tz);
                }
            }
            throw new InvalidOperationException($"map {map.Id} has no tile with both a bush and another blocker");
        }

        private static OpResult Place(SimWorld world, Player p, BuildingDef def, int tx, int tz, int rotation = 0) =>
            SimDriver.Request(world, p, SimRequest.PlaceConstruct(0, def.Index, tx, tz, rotation));

        private static OpResult Remove(SimWorld world, Player p, int tx, int tz) =>
            SimDriver.Request(world, p, SimRequest.RemoveConstruct(0, tx, tz));

        private static void Walk(SimWorld world, Player p, float dirX, float dirZ, int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.QueueInput(p.Id, new PlayerInput { Seq = p.LastQueuedSeq + 1, MoveX = PlayerInput.QuantizeAxis(dirX), MoveZ = PlayerInput.QuantizeAxis(dirZ) });
                world.Step();
            }
        }

        // --- (a) bush-only tiles accept every belt piece ----------------------------------------

        [Fact]
        public void BushOnlyTile_AcceptsEveryBeltPiece_AndAllowsFlatBeltReplace()
        {
            var (world, host) = InPrep(startShift: 3);
            BuyBlueprint(world, host, "bp_fast_belts");
            var map = world.Map;

            // Find a bush-only tile whose east neighbour is open (so a 2-tile east ramp fits too).
            var (bush, tx, tz) = FindCleanBushTile(map, world.Constructs,
                (_, x, z) => CheckTile(map, world.Constructs, x + 1, z) == OpResult.Ok);
            Assert.True(map.IsNavBlocked(tx, tz));
            Assert.True(map.IsBushOnlyBlocked(tx, tz));
            Assert.Contains(bush, map.BushesBlocking(tx, tz)!);

            StandNearTile(world, host, tx, tz);

            // Every 1x1 belt piece in content/buildings (ground belt, fast belt, elevated belt, splitter, merger).
            foreach (var def in new[] { Belt, FastBelt, Elevated, Splitter, Merger })
            {
                Assert.True(def.Carries, $"{def.Id} should be in the belt family");
                Assert.Equal(OpResult.Ok, CheckPlacement(map, world.Constructs, def, tx, tz, 0));
                Assert.Equal(OpResult.Ok, Place(world, host, def, tx, tz, 0));
                Assert.True(world.Constructs.BushCovered(bush), $"{def.Id} should cover bush {bush}");
                Assert.False(world.Constructs.NavBlocked(tx, tz), $"{def.Id} should open nav on ({tx},{tz})");
                Assert.Equal(OpResult.Ok, Remove(world, host, tx, tz));
                Assert.False(world.Constructs.BushCovered(bush), $"removing {def.Id} should uncover bush {bush}");
            }

            // Re-orienting and tier-upgrading a flat belt in place on a bush-only tile (CheckPlacement replace branch).
            Assert.Equal(OpResult.Ok, Place(world, host, Belt, tx, tz, rotation: 0));
            Assert.Equal(OpResult.Ok, CheckPlacement(map, world.Constructs, Belt, tx, tz, rotation: 2));
            Assert.Equal(OpResult.Ok, Place(world, host, Belt, tx, tz, rotation: 2));
            Assert.Equal(2, world.Constructs.At(tx, tz)!.Rotation);
            Assert.True(world.Constructs.BushCovered(bush));
            Assert.Equal(OpResult.Ok, CheckPlacement(map, world.Constructs, FastBelt, tx, tz, rotation: 1));
            Assert.Equal(OpResult.Ok, Place(world, host, FastBelt, tx, tz, rotation: 1));
            Assert.Same(FastBelt, world.Constructs.At(tx, tz)!.Def);
            Assert.True(world.Constructs.BushCovered(bush));
            Assert.Equal(OpResult.Ok, Remove(world, host, tx, tz));

            // Belt Ramp (2 tiles): accepted when one tile is bush-only and the other is open (either order).
            Assert.Equal(OpResult.Ok, CheckPlacement(map, world.Constructs, Ramp, tx, tz, rotation: 0));
            Assert.Equal(OpResult.Ok, Place(world, host, Ramp, tx, tz, rotation: 0));
            Assert.True(world.Constructs.BushCovered(bush));
            Assert.Equal(OpResult.Ok, Remove(world, host, tx, tz));
            Assert.False(world.Constructs.BushCovered(bush));

            // Ramp placed from the open tile extending onto the bush-only tile (west-facing from tx+1).
            Assert.Equal(OpResult.Ok, CheckPlacement(map, world.Constructs, Ramp, tx + 1, tz, rotation: 2));
            Assert.Equal(OpResult.Ok, Place(world, host, Ramp, tx + 1, tz, rotation: 2));
            Assert.True(world.Constructs.BushCovered(bush));
            Assert.Equal(OpResult.Ok, Remove(world, host, tx + 1, tz));
            Assert.False(world.Constructs.BushCovered(bush));

            // Ramp refused if its second tile hits a non-bush blocker.
            var (treeX, treeZ) = FindPropBlockedTile(map, PropKind.Tree);
            foreach (var (dx, dz, rot) in new[] { (-1, 0, 0), (1, 0, 2), (0, -1, 1), (0, 1, 3) })
            {
                int ox = treeX + dx, oz = treeZ + dz;
                if (!map.InBounds(ox, oz) || CheckPlacement(map, world.Constructs, Belt, ox, oz, 0) != OpResult.Ok) continue;
                Assert.Equal(OpResult.Blocked, CheckPlacement(map, world.Constructs, Ramp, ox, oz, rot));
                break;
            }
        }

        // --- (b) non-bush blockers, mixed tiles, and non-belt buildings are still refused -------

        [Fact]
        public void NonBushBlockers_MixedBushTiles_AndNonBeltsOnBush_AreStillRefused()
        {
            var (world, host) = InPrep();
            var map = world.Map;

            // Every non-bush solid prop kind still blocks belts.
            foreach (var kind in new[] { PropKind.Tree, PropKind.Boulder, PropKind.Fence, PropKind.Lamp, PropKind.Bench })
            {
                var (px, pz) = FindPropBlockedTile(map, kind);
                Assert.False(map.IsBushOnlyBlocked(px, pz), $"{kind} tile ({px},{pz}) must not be bush-only");
                Assert.Equal(OpResult.Blocked, CheckPlacement(map, world.Constructs, Belt, px, pz, 0));
                Assert.Equal(OpResult.Blocked, CheckPlacement(map, world.Constructs, Elevated, px, pz, 0));
                Assert.Equal(OpResult.Blocked, CheckPlacement(map, world.Constructs, Splitter, px, pz, 0));
                Assert.Equal(OpResult.Blocked, CheckPlacement(map, world.Constructs, Merger, px, pz, 0));
            }

            // A tile nav-blocked by BOTH a bush and another blocker (house wall or non-bush prop) still refuses belts.
            var (mixX, mixZ) = FindMixedBushAndSolidTile(map);
            Assert.NotNull(map.BushesBlocking(mixX, mixZ));
            Assert.False(map.IsBushOnlyBlocked(mixX, mixZ));
            Assert.Equal(OpResult.Blocked, CheckPlacement(map, world.Constructs, Belt, mixX, mixZ, 0));
            Assert.Equal(OpResult.Blocked, CheckPlacement(map, world.Constructs, Elevated, mixX, mixZ, 0));

            // A house building tile still blocks belts.
            var house = map.Houses[0].Building;
            Assert.Equal(OpResult.Blocked, CheckPlacement(map, world.Constructs, Belt, house.X, house.Y, 0));

            // Non-belt buildings are still refused on a bush-only tile.
            var (bush, bx, bz) = FindCleanBushTile(map, world.Constructs);
            StandNearTile(world, host, bx, bz);
            Assert.Equal(OpResult.Blocked, CheckTile(map, world.Constructs, bx, bz));
            foreach (var nonBelt in new[] { Wall, Chest, Pipe, Inserter, Sorter })
                Assert.Equal(OpResult.Blocked, CheckPlacement(map, world.Constructs, nonBelt, bx, bz, 0));
            Assert.Equal(OpResult.Blocked, Place(world, host, Wall, bx, bz));
            Assert.Equal(OpResult.Blocked, Place(world, host, Chest, bx, bz));

            // Even while a belt covers one tile of a multi-tile bush footprint, non-belts stay refused on the other footprint tiles.
            var (multiBush, mt1x, mt1z) = FindCleanBushTile(map, world.Constructs, (b, x, z) =>
                map.BushFootprint(b)!.Any(t => (t.Tx != x || t.Tz != z) && map.IsBushOnlyBlocked(t.Tx, t.Tz)
                    && map.GetTile(t.Tx, t.Tz) != TileType.Street && !HoldsFixture(map, t.Tx, t.Tz)));
            var other = map.BushFootprint(multiBush)!.First(t => (t.Tx != mt1x || t.Tz != mt1z) && map.IsBushOnlyBlocked(t.Tx, t.Tz));
            StandNearTile(world, host, mt1x, mt1z);
            Assert.Equal(OpResult.Ok, Place(world, host, Belt, mt1x, mt1z));
            Assert.True(world.Constructs.BushCovered(multiBush));
            Assert.Equal(OpResult.Blocked, CheckPlacement(map, world.Constructs, Wall, other.Tx, other.Tz, 0));
            Assert.Equal(OpResult.Blocked, CheckPlacement(map, world.Constructs, Chest, other.Tx, other.Tz, 0));
        }

        // --- (c) runtime solidity, pathing, harvesting, and restoration -------------------------

        [Fact]
        public void StandingBeltHidesBush_RemovesCollision_OpensPath_AndBlocksHarvest_UntilRemoved()
        {
            var (world, host) = InPrep();
            var map = world.Map;

            // Find an open-grass bush where the west and east sides of its centre tile are open ground
            // so we can test walking straight through (prop.X, prop.Z) and planning a tile path through (tx, tz).
            var (bush, tx, tz) = FindCleanBushTile(map, world.Constructs, (b, x, z) =>
            {
                var p = map.Props[b];
                if ((int)MathF.Floor(p.X / SimConstants.TileSize) != x || (int)MathF.Floor(p.Z / SimConstants.TileSize) != z) return false;
                // Only this single bush blocks (x, z), the tiles immediately west and east are free of any other solid prop,
                // and terrain steps across (x - 1, z) -> (x, z) -> (x + 1, z) stay within the walker step limit.
                return map.BushesBlocking(x, z)?.Length == 1
                    && !map.IsNavBlocked(x - 1, z) && !map.IsNavBlocked(x + 1, z)
                    && Math.Abs(map.TileCenterHeightCm(x - 1, z) - map.TileCenterHeightCm(x, z)) <= TilePathfinder.WalkerMaxStepCm
                    && Math.Abs(map.TileCenterHeightCm(x, z) - map.TileCenterHeightCm(x + 1, z)) <= TilePathfinder.WalkerMaxStepCm
                    && (map.SolidPropsAt(x - 1, z) == null || map.SolidPropsAt(x - 1, z)!.All(i => i == b))
                    && (map.SolidPropsAt(x + 1, z) == null || map.SolidPropsAt(x + 1, z)!.All(i => i == b));
            });
            var prop = map.Props[bush];
            int fullHits = world.Nodes.HitsLeft(bush);
            Assert.True(fullHits >= 2);

            float westX = TileCentre(tx - 1), eastX = TileCentre(tx + 1);
            float midZ = prop.Z;

            // 1. Before belt: bush blocks walking through its spot, pathfinder avoids its tile, harvest succeeds.
            SimDriver.Teleport(host, westX, midZ);
            SimDriver.StepTicks(world, 15);
            Walk(world, host, 1f, 0f, 35);
            // Stopped on the west side of the bush (cannot pass through its centre).
            Assert.True(host.Move.X < prop.X, $"expected bush to block player, got x={host.Move.X:0.00} vs bush.X={prop.X:0.00}");

            var path = new List<(float X, float Z)>();
            Assert.True(TilePathfinder.Find(map, westX, TileCentre(tz), eastX, TileCentre(tz), path, null, world.Constructs));
            Assert.DoesNotContain((TileCentre(tx), TileCentre(tz)), path);

            // Harvest once before covering (leaves fullHits - 1 hits).
            SimDriver.Teleport(host, prop.X - prop.Radius - 0.5f, prop.Z);
            SimDriver.StepTicks(world, 20);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Harvest(0, bush, 0)));
            Assert.Equal(fullHits - 1, world.Nodes.HitsLeft(bush));

            // 2. Place belt over the bush: covered, non-solid, path opens, harvest refused.
            int coverBefore = world.Constructs.BushCoverVersion;
            Assert.Equal(OpResult.Ok, Place(world, host, Belt, tx, tz, rotation: 0));
            Assert.True(world.Constructs.BushCovered(bush));
            Assert.True(world.Constructs.BushCoverVersion > coverBefore);
            Assert.False(world.Constructs.NavBlocked(tx, tz));

            // Walk straight across the bush's spot (belt runs east too, carrying the carrier cleanly past).
            SimDriver.Teleport(host, westX, midZ);
            Walk(world, host, 1f, 0f, 35);
            Assert.True(host.Move.X > prop.X + prop.Radius + 0.5f,
                $"expected player to walk over covered bush, got x={host.Move.X:0.00} vs bush.X={prop.X:0.00}");

            // Tile path plans straight through the bush tile (for both raiders and carriers).
            Assert.True(TilePathfinder.Find(map, westX, TileCentre(tz), eastX, TileCentre(tz), path, null, world.Constructs, carrier: false));
            Assert.Contains((TileCentre(tx), TileCentre(tz)), path);
            Assert.True(TilePathfinder.Find(map, westX, TileCentre(tz), eastX, TileCentre(tz), path, null, world.Constructs, carrier: true));
            Assert.Contains((TileCentre(tx), TileCentre(tz)), path);

            // Harvest is refused while the belt stands; HitsLeft untouched.
            SimDriver.Teleport(host, prop.X - prop.Radius - 0.5f, prop.Z);
            SimDriver.StepTicks(world, 25);
            Assert.Equal(OpResult.Blocked, SimDriver.Request(world, host, SimRequest.Harvest(0, bush, 0)));
            Assert.Equal(fullHits - 1, world.Nodes.HitsLeft(bush));

            // 3. Remove belt while standing right on the bush's exact centre: player is pushed out cleanly,
            // bush is solid again, CheckTile refuses non-belts, path avoids it again, harvest works again.
            SimDriver.Teleport(host, prop.X, prop.Z);
            SimDriver.StepTicks(world, 15);
            int coverWhileStanding = world.Constructs.BushCoverVersion;
            Assert.Equal(OpResult.Ok, Remove(world, host, tx, tz));
            Assert.False(world.Constructs.BushCovered(bush));
            Assert.True(world.Constructs.BushCoverVersion > coverWhileStanding);
            Assert.True(world.Constructs.NavBlocked(tx, tz));
            Assert.Equal(OpResult.Blocked, CheckTile(map, world.Constructs, tx, tz));

            // Next movement tick (even with zero input) pushes the carrier outside the reappeared bush rather than trapping them.
            Walk(world, host, 0f, 0f, 1);
            float distAfter = prop.Distance(host.Move.X, host.Move.Z, out _, out _);
            Assert.True(distAfter >= prop.Radius + Db.Balance.GetFloat("playerRadius") - 1e-3f,
                $"carrier was not pushed out of reappeared bush: dist={distAfter:0.00}");

            // Walking from west is blocked by the bush again.
            SimDriver.Teleport(host, westX, midZ);
            Walk(world, host, 1f, 0f, 35);
            Assert.True(host.Move.X < prop.X, $"expected restored bush to block again, got x={host.Move.X:0.00}");

            // Tile path avoids the bush tile again.
            Assert.True(TilePathfinder.Find(map, westX, TileCentre(tz), eastX, TileCentre(tz), path, null, world.Constructs));
            Assert.DoesNotContain((TileCentre(tx), TileCentre(tz)), path);

            // Harvest works again and resumes from the remaining hits (preserving previous hits).
            SimDriver.Teleport(host, prop.X - prop.Radius - 0.5f, prop.Z);
            SimDriver.StepTicks(world, 25);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Harvest(0, bush, 0)));
            Assert.Equal(fullHits - 2, world.Nodes.HitsLeft(bush));

            // House-corner bush beside a building wall: removing a belt while standing at its exact centre
            // pushes the carrier onto walkable ground (never into the adjacent house wall).
            var (cornerBush, cTx, cTz) = FindCleanBushTile(map, world.Constructs, (b, x, z) =>
                map.GetTile(x, z) == TileType.Lot
                && map.BushFootprint(b)!.Any(t => map.GetTile(t.Tx, t.Tz) == TileType.Building));
            var cornerProp = map.Props[cornerBush];
            StandNearTile(world, host, cTx, cTz);
            Assert.Equal(OpResult.Ok, Place(world, host, Belt, cTx, cTz, rotation: 0));
            Assert.True(world.Constructs.BushCovered(cornerBush));
            SimDriver.Teleport(map, host, cornerProp.X, cornerProp.Z);
            SimDriver.StepTicks(world, 15);
            Assert.Equal(OpResult.Ok, Remove(world, host, cTx, cTz));
            Walk(world, host, 0f, 0f, 1);
            int pushedTx = (int)MathF.Floor(host.Move.X / SimConstants.TileSize);
            int pushedTz = (int)MathF.Floor(host.Move.Z / SimConstants.TileSize);
            Assert.False(map.IsSolid(pushedTx, pushedTz), $"carrier pushed into solid tile ({pushedTx},{pushedTz})");
            Assert.True(cornerProp.Distance(host.Move.X, host.Move.Z, out _, out _) >= cornerProp.Radius + Db.Balance.GetFloat("playerRadius") - 1e-3f);
        }

        // --- ruins & depleted state preservation ------------------------------------------------

        [Fact]
        public void DestroyedBeltRuin_DoesNotCoverBush_PreservesDepletedState_AndRebuildingCoversAgain()
        {
            var (world, host) = InPrep();
            var map = world.Map;
            var (bush, tx, tz) = FindCleanBushTile(map, world.Constructs);
            var prop = map.Props[bush];

            // Pick the bush completely so it is depleted.
            SimDriver.Teleport(host, prop.X + prop.Radius + 0.5f, prop.Z);
            SimDriver.StepTicks(world, 20);
            while (!world.Nodes.Depleted(bush))
            {
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Harvest(0, bush, 0)));
                SimDriver.StepTicks(world, 25);
            }
            Assert.True(world.Nodes.Depleted(bush));

            // Place a belt over the depleted bush: it is covered and non-solid.
            Assert.Equal(OpResult.Ok, Place(world, host, Belt, tx, tz, rotation: 0));
            var belt = world.Constructs.At(tx, tz)!;
            Assert.True(world.Constructs.BushCovered(bush));
            Assert.False(world.Constructs.NavBlocked(tx, tz));

            // Destroy the belt -> leaves a ruin. A ruin does NOT count as covering the bush.
            world.DamageConstruct(belt, belt.Hp + 10f);
            Assert.Null(world.Constructs.At(tx, tz));
            Assert.NotNull(world.Constructs.RuinAt(tx, tz));
            Assert.False(world.Constructs.BushCovered(bush));
            Assert.True(world.Constructs.NavBlocked(tx, tz));
            // Picked/depleted state is preserved (HarvestOp reports Depleted, not Blocked).
            Assert.True(world.Nodes.Depleted(bush));
            Assert.Equal(OpResult.Depleted, SimDriver.Request(world, host, SimRequest.Harvest(0, bush, 0)));

            // Rebuilding the belt ruin in Prep succeeds on the bush-only tile and hides the bush again.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RebuildRuin(0, tx, tz, rebuild: true)));
            Assert.Null(world.Constructs.RuinAt(tx, tz));
            Assert.NotNull(world.Constructs.At(tx, tz));
            Assert.True(world.Constructs.BushCovered(bush));
            Assert.False(world.Constructs.NavBlocked(tx, tz));
        }

        // --- (d) PlaceLine drag through bushes builds with no gaps ------------------------------

        [Fact]
        public void PlaceLineDragThroughBushes_BuildsEveryTileWithNoGaps()
        {
            var (world, host) = InPrep();
            var map = world.Map;

            // Scan the real generated map for a straight horizontal run of 5 tiles containing at
            // least one bush-only tile and otherwise open buildable ground (no non-bush blockers).
            int startX = -1, startZ = -1;
            const int length = 5;
            for (int tz = 1; tz < map.Rows - 1 && startX < 0; tz++)
            {
                for (int tx = 1; tx <= map.Cols - length - 1; tx++)
                {
                    int bushTiles = 0;
                    bool ok = true;
                    for (int i = 0; i < length; i++)
                    {
                        if (CheckPlacement(map, world.Constructs, Belt, tx + i, tz, 0) != OpResult.Ok) { ok = false; break; }
                        if (map.IsBushOnlyBlocked(tx + i, tz)) bushTiles++;
                    }
                    // Ensure at least one open tile AND at least one bush-only tile in the run.
                    if (ok && bushTiles >= 1 && bushTiles < length) { startX = tx; startZ = tz; break; }
                }
            }
            Assert.True(startX >= 0, "expected generated island to contain a buildable row crossing at least one bush");

            // Stand at the middle of the line so every tile is well within build range.
            int midX = startX + length / 2;
            SimDriver.Teleport(host, TileCentre(midX), TileCentre(startZ));
            SimDriver.StepTicks(world, 15);

            var bushesAlongLine = new HashSet<int>();
            for (int i = 0; i < length; i++)
                if (map.BushesBlocking(startX + i, startZ) is { } bs)
                    foreach (int b in bs) bushesAlongLine.Add(b);
            Assert.NotEmpty(bushesAlongLine);

            // Drag-place conveyor belts across the entire row in one PlaceLine request: zero gaps!
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host,
                SimRequest.PlaceLine(0, Belt.Index, startX, startZ, startX + length - 1, startZ, rotation: 0)));
            for (int i = 0; i < length; i++)
            {
                var built = world.Constructs.At(startX + i, startZ);
                Assert.NotNull(built);
                Assert.Same(Belt, built!.Def);
                Assert.False(world.Constructs.NavBlocked(startX + i, startZ));
            }
            foreach (int b in bushesAlongLine) Assert.True(world.Constructs.BushCovered(b));

            // Remove the belts and verify dragging Wooden Walls across the same row still leaves gaps at the bushes.
            for (int i = 0; i < length; i++)
                Assert.Equal(OpResult.Ok, Remove(world, host, startX + i, startZ));
            foreach (int b in bushesAlongLine) Assert.False(world.Constructs.BushCovered(b));

            // Step one tile north so the carrier isn't standing on any tile of the wall row.
            StandNearTile(world, host, midX, startZ);
            if ((int)MathF.Floor(host.Move.Z / SimConstants.TileSize) == startZ)
            {
                SimDriver.Teleport(host, TileCentre(midX), TileCentre(startZ - 1));
                SimDriver.StepTicks(world, 15);
            }
            SimDriver.Request(world, host,
                SimRequest.PlaceLine(0, Wall.Index, startX, startZ, startX + length - 1, startZ, rotation: 0));
            for (int i = 0; i < length; i++)
            {
                if (map.IsBushOnlyBlocked(startX + i, startZ))
                    Assert.Null(world.Constructs.At(startX + i, startZ));
            }
        }

        // --- (e) determinism: derived purely from constructs + map ------------------------------

        [Fact]
        public void BushCoverage_IsDeterministicAcrossIndependentWorldsAndFields()
        {
            var worldA = NewIslandWorld(seed: 29);
            var worldB = NewIslandWorld(seed: 29);
            Assert.Equal(worldA.Map.MapHash, worldB.Map.MapHash);
            Assert.Equal(worldA.Map.Props.Count, worldB.Map.Props.Count);

            var fieldA = new ConstructField(worldA.Map);
            var fieldB = new ConstructField(worldB.Map);

            // Collect 5 distinct bush-only tiles (including at least one multi-tile bush footprint if present).
            var targets = new List<(int Bush, int Tx, int Tz)>();
            var seenBushes = new HashSet<int>();
            for (int i = 0; i < worldA.Map.Props.Count && targets.Count < 6; i++)
            {
                if (worldA.Map.Props[i].Kind != PropKind.Bush || !seenBushes.Add(i)) continue;
                var fp = worldA.Map.BushFootprint(i);
                if (fp == null) continue;
                foreach (var (tx, tz) in fp)
                {
                    if (!worldA.Map.IsBushOnlyBlocked(tx, tz) || worldA.Map.GetTile(tx, tz) == TileType.Street || HoldsFixture(worldA.Map, tx, tz)) continue;
                    targets.Add((i, tx, tz));
                    if (targets.Count >= 6) break;
                }
            }
            Assert.True(targets.Count >= 3);

            // Apply belts in forward order on fieldA and reverse order on fieldB.
            foreach (var (_, tx, tz) in targets) fieldA.Add(Belt, tx, tz, 0, Belt.Hp, 0);
            for (int i = targets.Count - 1; i >= 0; i--) fieldB.Add(Belt, targets[i].Tx, targets[i].Tz, 0, Belt.Hp, 0);

            // Remove one and turn another into a ruin identically on both.
            fieldA.Remove(targets[0].Tx, targets[0].Tz);
            fieldB.Remove(targets[0].Tx, targets[0].Tz);
            var ruinA = fieldA.At(targets[1].Tx, targets[1].Tz)!;
            var ruinB = fieldB.At(targets[1].Tx, targets[1].Tz)!;
            fieldA.Remove(targets[1].Tx, targets[1].Tz); fieldA.AddRuin(ruinA);
            fieldB.Remove(targets[1].Tx, targets[1].Tz); fieldB.AddRuin(ruinB);

            // Every bush coverage bit, nav-blocked flag, and solid-prop query agrees identically.
            for (int i = 0; i < worldA.Map.Props.Count; i++)
                Assert.Equal(fieldA.BushCovered(i), fieldB.BushCovered(i));
            for (int tz = 0; tz < worldA.Map.Rows; tz++)
                for (int tx = 0; tx < worldA.Map.Cols; tx++)
                {
                    Assert.Equal(fieldA.NavBlocked(tx, tz), fieldB.NavBlocked(tx, tz));
                    Assert.Equal(fieldA.HasSolidProp(tx, tz), fieldB.HasSolidProp(tx, tz));
                }
        }
    }
}
