using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// V-12 deterministic Sim tests: enemy terrain grounding (<c>feetY = HeightAt</c>) for height-aware
    /// wall/construct/prop collisions on hills and valleys, ground enemy symmetric cliff/steep-slope
    /// blocking during direct steering, diagonal sliding, steer-aside, and body separation, 3D melee
    /// strike / aggro / leash rejection across vertical elevation deltas, terrain-relative Balloon
    /// hover clearance and 3D bomb blast checks, and flat-map parity.
    /// </summary>
    public class EnemySlopeTests
    {
        private static ContentDb Db => TestContent.Db;
        private static BuildingDef WallWood => Db.Building("wall_wood");
        private static BuildingDef Depot => Db.Building("depot");

        private static (SimWorld World, Player Host) StartIslandDelivery(uint seed = 7)
        {
            // SmallIsland allocates a fresh WorldMap per SimWorld so SetCornerHeightsCm never mutates shared maps.
            var world = new SimWorld(Db, new SimSettings { Seed = seed, MapId = WorldGenerator.SmallIsland, Raids = false });
            var host = world.AddPlayer("host")!;
            world.SetPlaytest(host, PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 1);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            // Clear respawn protection so enemies can target the host immediately.
            host.ProtectedUntilTick = 0;
            host.ProtectedInYard = false;
            host.ProtectedAtPark = false;
            return (world, host);
        }

        private static (int X, int Z) FindOpenRect(SimWorld world, int w, int h, bool requireBuildable = false)
        {
            var map = world.Map;
            for (int z = 5; z < map.Rows - h - 5; z++)
                for (int x = 5; x < map.Cols - w - 5; x++)
                {
                    bool ok = true;
                    for (int dz = 0; dz < h && ok; dz++)
                        for (int dx = 0; dx < w && ok; dx++)
                        {
                            int tx = x + dx, tz = z + dz;
                            if (map.IsNavBlocked(tx, tz) || map.GetTile(tx, tz) == TileType.Yard) ok = false;
                            if (ok && requireBuildable && CheckTile(map, world.Constructs, tx, tz) != OpResult.Ok) ok = false;
                        }
                    if (ok) return (x, z);
                }
            throw new InvalidOperationException($"no open {w}x{h} rect found");
        }

        private static short[] ColumnProfile(WorldMap map, Func<int, int> heightAtCornerX)
        {
            var corners = new short[map.CornerCols * map.CornerRows];
            for (int cz = 0; cz < map.CornerRows; cz++)
                for (int cx = 0; cx < map.CornerCols; cx++)
                    corners[cz * map.CornerCols + cx] = (short)heightAtCornerX(cx);
            return corners;
        }

        private static void PlacePlayer(WorldMap map, Player p, float x, float z, float? overrideY = null)
        {
            SimDriver.Teleport(map, p, x, z);
            if (overrideY.HasValue) p.Move.Y = overrideY.Value;
            p.ProtectedUntilTick = 0;
            p.ProtectedInYard = false;
            p.ProtectedAtPark = false;
        }

        // -----------------------------------------------------------------------------------------
        // 1. Enemy feetY height-aware wall collision on hills & valleys
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void EnemyFeetY_HeightAwareWallCollision_BlocksValleyAndHillsideWalls_AndClearsLowWallTop()
        {
            // A. Valley wall (baseY = -3.0 m, top = -0.6 m):
            //    With old feetY = 0f >= -0.6f, enemies walked straight through the wall!
            //    With feetY = HeightAt = -3.0f < -0.6f, SpawnEnemy and StepEnemies both block properly.
            var (valleyWorld, valleyHost) = StartIslandDelivery(seed: 7);
            var (vx, vz) = FindOpenRect(valleyWorld, 6, 3, requireBuildable: true);
            var valleyMap = valleyWorld.Map;
            valleyMap.SetCornerHeightsCm(ColumnProfile(valleyMap, _ => -300));

            // Build a 3-tile valley wall barrier so the raider walks straight into it (rather than detouring around a 1-tile post).
            var valleyWallTop = valleyWorld.Constructs.Add(WallWood, vx + 2, vz, 1, WallWood.Hp, 0);
            var valleyWall = valleyWorld.Constructs.Add(WallWood, vx + 2, vz + 1, 1, WallWood.Hp, 0);
            var valleyWallBot = valleyWorld.Constructs.Add(WallWood, vx + 2, vz + 2, 1, WallWood.Hp, 0);
            Assert.NotNull(valleyWallTop);
            Assert.NotNull(valleyWallBot);
            Assert.Equal(-3.0f, ConstructHeight.ConstructBaseY(valleyMap, valleyWall), 4);
            Assert.True(ConstructHeight.ConstructBaseY(valleyMap, valleyWall) + WallWood.Height < 0f);

            // Spawning overlapping the valley wall pushes enemy out using feetY = -3.0f (not 0f!).
            var spawnedInValley = valleyWorld.SpawnEnemy(Db.Enemy("barbarian"), TileCentre(vx + 2) - 0.1f, TileCentre(vz + 1))!;
            float valleyLimit = TileCentre(vx + 2) - WallWood.Radius - spawnedInValley.Radius;
            Assert.True(spawnedInValley.X <= valleyLimit + 0.02f,
                $"valley wall failed to push enemy at spawn (old feetY=0 bug): x={spawnedInValley.X:0.00} vs limit={valleyLimit:0.00}");

            // Confirm the contrast: feetY = 0f would NOT block this valley wall.
            float testZeroX = TileCentre(vx + 2) - 0.1f, testZeroZ = TileCentre(vz + 1);
            Assert.False(valleyWorld.Constructs.Push(ref testZeroX, ref testZeroZ, 0f, spawnedInValley.Radius, carrier: false));

            // Direct pursuit toward a player right behind the valley wall: blocked by the wall (does not walk through!).
            valleyHost.MaxHp = valleyHost.Hp = 1e6f;
            PlacePlayer(valleyMap, valleyHost, TileCentre(vx + 3), TileCentre(vz + 1));
            spawnedInValley.X = TileCentre(vx + 1);
            spawnedInValley.Z = TileCentre(vz + 1);
            spawnedInValley.Path.Clear();
            spawnedInValley.RepathTick = valleyWorld.Tick + 100;
            spawnedInValley.Target = valleyHost.Id;
            spawnedInValley.SeenX = spawnedInValley.X;
            spawnedInValley.SeenZ = spawnedInValley.Z;
            SimDriver.StepTicks(valleyWorld, 25);
            Assert.True(spawnedInValley.X <= valleyLimit + 0.05f,
                $"enemy walked through valley wall: x={spawnedInValley.X:0.00} vs limit={valleyLimit:0.00}");

            // B. High-ground enemy (feetY = 3.0 m) vs low wall (baseY = 0.0 m, top = 2.4 m):
            //    ResolveCollisions with feetY = HeightAt (3.0 >= 2.4) passes the low wall top without ghost-blocking,
            //    whereas feetY = 0f DOES ghost-block it!
            var (hillWorld, _) = StartIslandDelivery(seed: 7);
            var (hx, hz) = FindOpenRect(hillWorld, 7, 3, requireBuildable: true);
            var hillMap = hillWorld.Map;
            // Gentle stepped bowl: tile hx+2 is at 0 cm (wall baseY = 0, top = 2.4 m), tile hx+4 is at 300 cm.
            // Place a low wall on hx+2 and check ResolveCollisions directly at a spot where HeightAt >= 2.4 m vs feetY = 0.
            // Even cleaner: build a steep wall tile at 0 m and a 3.0 m elevated tile at hx+3 (just test ConstructBaseY vs feetY).
            hillMap.SetCornerHeightsCm(ColumnProfile(hillMap, cx => cx <= hx + 2 ? 0 : 300));
            // Wall on tile (hx+2, hz+1): corners cx=hx+2 (0) and cx=hx+3 (300) -> baseY = 150 cm = 1.5 m, top = 3.9 m.
            // Put wall on tile (hx+1, hz+1): all corners 0 cm -> baseY = 0.0 m, top = 2.4 m.
            var lowWall = hillWorld.Constructs.Add(WallWood, hx + 1, hz + 1, 1, WallWood.Hp, 0);
            Assert.Equal(0f, ConstructHeight.ConstructBaseY(hillMap, lowWall), 4);
            // Put wall on hill tile (hx+4, hz+1): all corners 300 cm -> baseY = 3.0 m, top = 5.4 m.
            var highWall = hillWorld.Constructs.Add(WallWood, hx + 4, hz + 1, 1, WallWood.Hp, 0);
            Assert.Equal(3.0f, ConstructHeight.ConstructBaseY(hillMap, highWall), 4);

            // Enemy spawned overlapping the hillside wall (3.0 m plateau) is pushed out cleanly.
            var hillRaider = hillWorld.SpawnEnemy(Db.Enemy("barbarian"), TileCentre(hx + 4) - 0.1f, TileCentre(hz + 1))!;
            float highLimit = TileCentre(hx + 4) - WallWood.Radius - hillRaider.Radius;
            Assert.True(hillRaider.X <= highLimit + 0.02f, $"hillside wall failed to block at spawn: x={hillRaider.X:0.00}");

            // Enemy with feetY = 3.0 m (above lowWall top 2.4 m) is NOT ghost-blocked by lowWall, while feetY = 0f IS blocked!
            float highFeetX = TileCentre(hx + 1) - 0.1f, highFeetZ = TileCentre(hz + 1);
            PlayerMovement.ResolveCollisions(ref highFeetX, ref highFeetZ, 3.0f, hillMap, hillRaider.Radius, hillWorld.Constructs, carrier: false);
            Assert.Equal(TileCentre(hx + 1) - 0.1f, highFeetX, 4);

            float zeroFeetX = TileCentre(hx + 1) - 0.1f, zeroFeetZ = TileCentre(hz + 1);
            PlayerMovement.ResolveCollisions(ref zeroFeetX, ref zeroFeetZ, 0f, hillMap, hillRaider.Radius, hillWorld.Constructs, carrier: false);
            Assert.True(zeroFeetX < TileCentre(hx + 1) - 0.1f);
        }

        // -----------------------------------------------------------------------------------------
        // 2. Ground enemy direct-steering cliff blocking (uphill, downhill, slide, separation, steep diagonal)
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void GroundEnemy_DirectSteering_CannotClimbCliff_SlidesTangentially_AndBlocksDownhillRim()
        {
            var (world, host) = StartIslandDelivery(seed: 7);
            var (bx, bz) = FindOpenRect(world, 7, 4);
            var map = world.Map;

            // Flat lowland (cx <= bx+3: 0 cm), sheer 3.2 m cliff across tile column bx+3 (x = (bx+3)*2 .. (bx+4)*2),
            // flat 3.2 m plateau (cx >= bx+4: 320 cm) spanning the whole map so no pathfinder detour exists.
            map.SetCornerHeightsCm(ColumnProfile(map, cx => cx <= bx + 3 ? 0 : 320));
            float cliffFootX = (bx + 3) * SimConstants.TileSize;
            float cliffTopX = (bx + 4) * SimConstants.TileSize;
            Assert.True(map.IsCliff(bx + 3, bz + 1));
            Assert.False(map.IsCliff(bx + 2, bz + 1));
            Assert.False(map.IsCliff(bx + 4, bz + 1));

            host.MaxHp = host.Hp = 1e6f;

            // A. Direct head-on pursuit uphill: enemy at bottom chases unreachable player on plateau.
            PlacePlayer(map, host, TileCentre(bx + 5), TileCentre(bz + 1));
            var uphill = world.SpawnEnemy(Db.Enemy("barbarian"), TileCentre(bx + 1), TileCentre(bz + 1))!;
            bool sawSteer = false;
            for (int t = 0; t < 90; t++)
            {
                SimDriver.StepTicks(world, 1);
                if (uphill.SteerTicks > 0) sawSteer = true;
                int tx = (int)MathF.Floor(uphill.X / SimConstants.TileSize);
                int tz = (int)MathF.Floor(uphill.Z / SimConstants.TileSize);
                Assert.False(map.IsCliff(tx, tz), $"uphill enemy entered cliff tile ({tx},{tz}) at tick {t}");
                Assert.True(uphill.X <= cliffFootX - uphill.Radius + 0.02f,
                    $"uphill enemy penetrated cliff at tick {t}: x={uphill.X:0.00} vs limit={cliffFootX - uphill.Radius:0.00}");
                Assert.Equal(0f, map.HeightAt(uphill.X, uphill.Z), 3);
            }
            Assert.Equal(host.Id, uphill.Target);
            Assert.True(sawSteer, "expected NoteBlocked / steer-aside (design choice 147) to activate when stopped by cliff");

            // B. Diagonal pursuit into the cliff: slides tangentially along +Z without climbing!
            world.DamageEnemy(uphill, 1e6f, null);
            PlacePlayer(map, host, TileCentre(bx + 5), TileCentre(bz + 3));
            var slider = world.SpawnEnemy(Db.Enemy("barbarian"), cliffFootX - 0.6f, TileCentre(bz))!;
            float startZ = slider.Z;
            for (int t = 0; t < 40; t++)
            {
                SimDriver.StepTicks(world, 1);
                Assert.True(slider.X <= cliffFootX - slider.Radius + 0.02f, $"diagonal slider climbed cliff at tick {t}: x={slider.X:0.00}");
                Assert.Equal(0f, map.HeightAt(slider.X, slider.Z), 3);
            }
            Assert.True(slider.Z > startZ + 2.5f, $"expected tangential slide along cliff, dz={slider.Z - startZ:0.00}");

            // C. Symmetric downhill cliff blocking: enemy on top of 3.2 m plateau chasing player at bottom
            //    must stay on the plateau rim and never enter the cliff tile or drop vertically off the rim.
            world.DamageEnemy(slider, 1e6f, null);
            PlacePlayer(map, host, TileCentre(bx + 1), TileCentre(bz + 1));
            var downhill = world.SpawnEnemy(Db.Enemy("barbarian"), TileCentre(bx + 5), TileCentre(bz + 1))!;
            for (int t = 0; t < 75; t++)
            {
                SimDriver.StepTicks(world, 1);
                int tx = (int)MathF.Floor(downhill.X / SimConstants.TileSize);
                int tz = (int)MathF.Floor(downhill.Z / SimConstants.TileSize);
                Assert.False(map.IsCliff(tx, tz), $"downhill enemy entered cliff tile ({tx},{tz}) at tick {t}");
                Assert.True(downhill.X >= cliffTopX + downhill.Radius - 0.02f,
                    $"downhill enemy stepped off plateau rim at tick {t}: x={downhill.X:0.00} vs rim={cliffTopX + downhill.Radius:0.00}");
                Assert.Equal(3.2f, map.HeightAt(downhill.X, downhill.Z), 3);
            }
        }

        [Fact]
        public void GroundEnemy_BodySeparationNearCliff_AndNonCliffSteepDiagonal_NeverPenetrateCliff()
        {
            var (world, host) = StartIslandDelivery(seed: 7);
            var (bx, bz) = FindOpenRect(world, 7, 4);
            var map = world.Map;

            // A. Body separation of 4 stacked enemies right next to a sheer cliff foot never pushes anyone onto the cliff.
            map.SetCornerHeightsCm(ColumnProfile(map, cx => cx <= bx + 3 ? 0 : 320));
            float cliffFootX = (bx + 3) * SimConstants.TileSize;
            PlacePlayer(map, host, TileCentre(bx + 5), TileCentre(bz + 1));
            host.MaxHp = host.Hp = 1e6f;

            var crowd = new List<Enemy>();
            for (int i = 0; i < 4; i++)
                crowd.Add(world.SpawnEnemy(Db.Enemy("barbarian"), cliffFootX - 0.55f, TileCentre(bz + 1))!);

            for (int t = 0; t < 30; t++)
            {
                SimDriver.StepTicks(world, 1);
                foreach (var e in crowd)
                {
                    int tx = (int)MathF.Floor(e.X / SimConstants.TileSize);
                    int tz = (int)MathF.Floor(e.Z / SimConstants.TileSize);
                    Assert.False(map.IsCliff(tx, tz), $"separation pushed enemy into cliff tile ({tx},{tz})");
                    Assert.True(e.X <= cliffFootX - e.Radius + 0.02f, $"separation pushed enemy into cliff: x={e.X:0.00}");
                    Assert.Equal(0f, map.HeightAt(e.X, e.Z), 3);
                }
            }
            foreach (var e in crowd) world.DamageEnemy(e, 1e6f, null);

            // B. Non-cliff steep diagonal slope (every edge <= 130 cm so IsCliff == false everywhere,
            //    yet analytic diagonal slope = sqrt(0.65^2 + 0.65^2) = 0.92 > 0.70): ground enemy cannot climb it!
            var diagCorners = new short[map.CornerCols * map.CornerRows];
            int thresh = (bx + 3) + (bz + 2);
            for (int cz = 0; cz < map.CornerRows; cz++)
                for (int cx = 0; cx < map.CornerCols; cx++)
                    diagCorners[cz * map.CornerCols + cx] = (short)(Math.Max(0, cx + cz - thresh) * 130);
            map.SetCornerHeightsCm(diagCorners);
            Assert.False(map.IsCliff(bx + 3, bz + 2));
            Assert.True(map.Relief!.TileHasSlopeAboveCm(bx + 3, bz + 2, IslandTerrain.CliffSlopeCm));

            PlacePlayer(map, host, TileCentre(bx + 5), TileCentre(bz + 3));
            var diagEnemy = world.SpawnEnemy(Db.Enemy("barbarian"), TileCentre(bx + 1), TileCentre(bz + 1))!;
            for (int t = 0; t < 75; t++)
            {
                SimDriver.StepTicks(world, 1);
                Assert.True(map.HeightAt(diagEnemy.X, diagEnemy.Z) < 0.75f,
                    $"enemy climbed non-cliff 0.92 diagonal slope at tick {t}: y={map.HeightAt(diagEnemy.X, diagEnemy.Z):0.00}");
                Assert.True(map.Relief.MinSlopeAt(diagEnemy.X, diagEnemy.Z, out _, out _, out _) <= PlayerMovement.MaxWalkableSlope + 1e-2f);
            }
            world.DamageEnemy(diagEnemy, 1e6f, null);

            // C. Walkable <= 35° slope (120 cm/tile): enemy walks smoothly uphill AND downhill to reach the player!
            map.SetCornerHeightsCm(ColumnProfile(map, cx => Math.Clamp(cx - bx, 0, 8) * 120));
            PlacePlayer(map, host, TileCentre(bx + 5), TileCentre(bz + 1));
            var climber = world.SpawnEnemy(Db.Enemy("barbarian"), TileCentre(bx + 1), TileCentre(bz + 1))!;
            SimDriver.StepTicks(world, 75);
            Assert.True(climber.X > TileCentre(bx + 3), $"enemy failed to walk up 120 cm/tile walkable slope: x={climber.X:0.00}");
            Assert.True(map.HeightAt(climber.X, climber.Z) > 3.0f);
        }

        // -----------------------------------------------------------------------------------------
        // 3. 3D melee strike rejection across vertical elevation delta (both directions + windup + siege)
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void MeleeStrike_RejectedAcrossElevationDelta_InBothDirections_AndDuringWindup()
        {
            var (world, host) = StartIslandDelivery(seed: 7);
            var (bx, bz) = FindOpenRect(world, 7, 3);
            var map = world.Map;
            // Flat 0 m for cx <= bx+3, 3.5 m plateau for cx >= bx+4.
            map.SetCornerHeightsCm(ColumnProfile(map, cx => cx <= bx + 3 ? 0 : 350));

            // A. Enemy at bottom (y = 0.0), player horizontally 1.0 m away (within reach 1.9 m) at y = 3.5 m:
            //    3D dist = sqrt(1 + 12.25) = 3.64 > 1.9 -> NO windup, NO damage!
            float lowX = (bx + 3) * SimConstants.TileSize - 0.5f;
            float highX = lowX + 1.0f; // horizontally 1.0 m away, inside melee triggerReach 1.75 m
            float z = TileCentre(bz + 1);
            PlacePlayer(map, host, highX, z, overrideY: 3.5f);
            host.Hp = host.MaxHp;
            var lowRaider = world.SpawnEnemy(Db.Enemy("barbarian"), lowX, z)!;
            for (int t = 0; t < 45; t++)
            {
                // Hold player elevated at highX, y = 3.5 so gravity doesn't drop them off the cliff tile.
                host.Move.X = highX; host.Move.Y = 3.5f; host.Move.Z = z; host.Move.VelY = 0f; host.Move.Grounded = true;
                SimDriver.StepTicks(world, 1);
                Assert.NotEqual(EnemyState.Windup, lowRaider.State);
            }
            Assert.Equal(host.MaxHp, host.Hp);
            world.DamageEnemy(lowRaider, 1e6f, null);

            // B. Vice versa: Enemy on top of 3.5 m plateau (y = 3.5), player horizontally 1.0 m away at y = 0.0:
            //    NO windup, NO damage!
            float topX = (bx + 4) * SimConstants.TileSize + 0.5f;
            float botX = topX - 1.0f;
            PlacePlayer(map, host, botX, z, overrideY: 0f);
            host.Hp = host.MaxHp;
            var highRaider = world.SpawnEnemy(Db.Enemy("barbarian"), topX, z)!;
            for (int t = 0; t < 45; t++)
            {
                host.Move.X = botX; host.Move.Y = 0f; host.Move.Z = z; host.Move.VelY = 0f; host.Move.Grounded = true;
                SimDriver.StepTicks(world, 1);
                Assert.NotEqual(EnemyState.Windup, highRaider.State);
            }
            Assert.Equal(host.MaxHp, host.Hp);
            world.DamageEnemy(highRaider, 1e6f, null);

            // C. Windup landing check: Raider begins windup at same height (y = 0), then before StateEndTick
            //    player rises to y = 3.5 at the same X/Z -> strike whiffs, 0 damage!
            float flatX = TileCentre(bx + 1);
            PlacePlayer(map, host, flatX + 1.0f, z, overrideY: 0f);
            host.Hp = host.MaxHp;
            var windupRaider = world.SpawnEnemy(Db.Enemy("barbarian"), flatX, z)!;
            SimDriver.RunUntil(world, () => windupRaider.State == EnemyState.Windup, 2);
            Assert.Equal(EnemyState.Windup, windupRaider.State);
            uint strikeTick = windupRaider.StateEndTick;
            while (world.Tick <= strikeTick + 2)
            {
                host.Move.X = flatX + 1.0f; host.Move.Y = 3.5f; host.Move.Z = z; host.Move.VelY = 0f; host.Move.Grounded = true;
                SimDriver.StepTicks(world, 1);
            }
            Assert.Equal(host.MaxHp, host.Hp);
            world.DamageEnemy(windupRaider, 1e6f, null);

            // D. Priority melee (Siege Giant, reach = 2.4 + 0.5 = 2.9 m): provoked Giant at y = 0 with player
            //    horizontally 1.0 m away at y = 3.5 (3D dist 3.64 > 2.9) cannot strike!
            var giant = world.SpawnEnemy(Db.Enemy("giant"), flatX, z)!;
            giant.ProvokedBy = host.Id;
            giant.ProvokedUntilTick = world.Tick + 300;
            giant.Target = host.Id;
            host.Hp = host.MaxHp;
            for (int t = 0; t < 40; t++)
            {
                host.Move.X = flatX + 1.0f; host.Move.Y = 3.5f; host.Move.Z = z; host.Move.VelY = 0f; host.Move.Grounded = true;
                SimDriver.StepTicks(world, 1);
                Assert.NotEqual(EnemyState.Windup, giant.State);
            }
            Assert.Equal(host.MaxHp, host.Hp);
            world.DamageEnemy(giant, 1e6f, null);

            // E. Positive control on a gentle walkable slope (dy = 0.5 m, dx = 1.0 m, 3D dist = 1.12 <= 1.75):
            //    Raider DOES trigger windup and land its melee strike!
            map.SetCornerHeightsCm(ColumnProfile(map, cx => Math.Clamp(cx - bx, 0, 8) * 100));
            PlacePlayer(map, host, TileCentre(bx + 2) + 1.0f, z);
            host.Hp = host.MaxHp;
            var slopeRaider = world.SpawnEnemy(Db.Enemy("barbarian"), TileCentre(bx + 2), z)!;
            SimDriver.RunUntil(world, () => host.Hp < host.MaxHp, 3);
            Assert.True(host.Hp < host.MaxHp, "raider should strike normally on a gentle walkable slope");
            Assert.NotNull(slopeRaider);
        }

        // -----------------------------------------------------------------------------------------
        // 4. 3D aggro and leash rejection across elevation delta
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void AggroAndLeash_Use3DDistance_RejectingLargeElevationDeltas()
        {
            var (world, host) = StartIslandDelivery(seed: 7);
            var (bx, bz) = FindOpenRect(world, 12, 4);
            var map = world.Map;

            // Relief map: 0 m everywhere on the left, 9.0 m terrace on the right (so Map.Relief != null).
            map.SetCornerHeightsCm(ColumnProfile(map, cx => cx <= bx + 3 ? 0 : 900));
            float ex = TileCentre(bx + 1);
            float z = TileCentre(bz + 1);

            // A. 3D Aggro rejection: Barbarian aggroRange = 15 m.
            //    Place player 13.0 m horizontally away (<= 15 m in 2D!) at y = 9.0 m -> 3D dist = sqrt(169 + 81) = 15.81 m > 15 m!
            //    Hold raider stationary so Hold() does not walk it closer to the player.
            PlacePlayer(map, host, ex + 13.0f, z, overrideY: 9.0f);
            var raider = world.SpawnEnemy(Db.Enemy("barbarian"), ex, z)!;
            raider.Speed = 0f;
            raider.BaseSpeed = 0f;
            for (int t = 0; t < 20; t++)
            {
                host.Move.X = ex + 13.0f; host.Move.Y = 9.0f; host.Move.Z = z; host.Move.VelY = 0f; host.Move.Grounded = true;
                SimDriver.StepTicks(world, 1);
            }
            Assert.Equal(EntityId.None, raider.Target);

            // Lower player to y = 0.0 m at the exact same horizontal distance (13.0 m -> 3D dist = 13.0 <= 15 m): acquires!
            raider.X = ex; raider.Z = z;
            raider.RepathTick = world.Tick;
            map.SetCornerHeightsCm(ColumnProfile(map, cx => cx == 0 ? 10 : 0)); // relief still non-null, 0 m across test strip
            PlacePlayer(map, host, ex + 13.0f, z, overrideY: 0f);
            SimDriver.RunUntil(world, () => raider.Target == host.Id, 2);
            Assert.Equal(host.Id, raider.Target);

            // B. 3D Leash rejection: Barbarian leash = aggroRange * LeashMult = 15 * 1.5 = 22.5 m from (SeenX, HeightAt(Seen), SeenZ).
            //    Anchor Seen at (ex, 0, z), then move player to 20.0 m horizontally (<= 22.5 m in 2D!) at y = 11.0 m:
            //    3D dist = sqrt(400 + 121) = 22.83 m > 22.5 m -> leash MUST drop target!
            raider.SeenX = ex;
            raider.SeenZ = z;
            raider.X = ex;
            raider.Z = z;
            raider.State = EnemyState.Chase;
            raider.RepathTick = world.Tick + 100;
            PlacePlayer(map, host, ex + 20.0f, z, overrideY: 11.0f);
            SimDriver.StepTicks(world, 1);
            Assert.Equal(EntityId.None, raider.Target);

            // Positive control: at 20.0 m horizontally and y = 0.0 m (3D dist = 20.0 <= 22.5 m), leash holds!
            raider.Target = host.Id;
            raider.SeenX = ex;
            raider.SeenZ = z;
            raider.X = ex;
            raider.Z = z;
            raider.RepathTick = world.Tick + 100;
            PlacePlayer(map, host, ex + 20.0f, z, overrideY: 0f);
            SimDriver.StepTicks(world, 1);
            Assert.Equal(host.Id, raider.Target);
        }

        // -----------------------------------------------------------------------------------------
        // 5. Balloon altitude clearance over hills + 3D bomb blast
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void Balloon_FliesOverHillsWithoutClipping_AndBombBlastAccountsForVerticalDelta()
        {
            var (world, host) = StartIslandDelivery(seed: 7);
            var (bx, bz) = FindOpenRect(world, 7, 3, requireBuildable: true);
            var map = world.Map;

            // Low ground 0 m for cx <= bx+3, sheer 4.0 m cliff across bx+3, 4.0 m hill plateau for cx >= bx+4.
            map.SetCornerHeightsCm(ColumnProfile(map, cx => cx <= bx + 3 ? 0 : 400));

            // A. Balloon flies straight over the 4.0 m cliff to bomb a Depot seated on top of the 4.0 m hill!
            var hillDepot = world.Constructs.Add(Depot, bx + 4, bz, 0, Depot.Hp, 0);
            Assert.Equal(4.0f, ConstructHeight.ConstructBaseY(map, hillDepot), 4);
            var balloonDef = Db.Enemy("balloon");
            var balloon = world.SpawnEnemy(balloonDef, TileCentre(bx), TileCentre(bz + 1))!;

            SimDriver.RunUntil(world, () => hillDepot.Hp < Depot.Hp, 10);
            Assert.True(hillDepot.Hp < Depot.Hp, "balloon should fly over cliff and bomb depot on top of 4 m hill");
            // Hover height over the hill must be ground + Altitude (never clipping into the 4 m hill!).
            float hillGround = map.HeightAt(balloon.X, balloon.Z);
            float drawnY = EnemyGrounding.DrawnY(map, balloonDef, balloon.X, balloon.Z);
            Assert.Equal(hillGround + balloonDef.Altitude, drawnY, 4);
            Assert.True(drawnY >= hillGround + 5.9f, $"balloon clipped into hill: drawnY={drawnY:0.00}, ground={hillGround:0.00}");
            world.DamageEnemy(balloon, 1e6f, null);
            world.Constructs.Remove(bx + 4, bz);

            // B. Bomb blast 3D vertical rejection:
            //    Place a Depot at the cliff bottom (y = 0) so the Balloon drops its bomb at (depot.CentreX, y = 0).
            //    Stand the player horizontally 1.0 m away (within 2D blast reach 2.0 + 0.4 = 2.4 m!)
            //    on a 3.5 m high elevation -> 3D dist = sqrt(1 + 12.25) = 3.64 > 2.4 -> player takes ZERO damage!
            var lowDepot = world.Constructs.Add(Depot, bx + 1, bz, 0, Depot.Hp, 0);
            var highWall = world.Constructs.Add(WallWood, bx + 4, bz, 1, WallWood.Hp, 0); // 4.0 m plateau
            Assert.Equal(0f, ConstructHeight.ConstructBaseY(map, lowDepot), 4);
            Assert.Equal(4.0f, ConstructHeight.ConstructBaseY(map, highWall), 4);

            var bomber = world.SpawnEnemy(balloonDef, lowDepot.CentreX, lowDepot.CentreZ)!;
            float px = lowDepot.CentreX + 1.0f, pz = lowDepot.CentreZ;
            PlacePlayer(map, host, px, pz, overrideY: 3.5f);
            host.Hp = host.MaxHp;

            int ticks = 0;
            while (lowDepot.Hp == Depot.Hp && ticks++ < 150)
            {
                host.Move.X = px; host.Move.Y = 3.5f; host.Move.Z = pz; host.Move.VelY = 0f; host.Move.Grounded = true;
                SimDriver.StepTicks(world, 1);
            }
            Assert.True(lowDepot.Hp < Depot.Hp, "bomb at cliff bottom should damage depot at cliff bottom");
            Assert.Equal(host.MaxHp, host.Hp);
            Assert.Equal(WallWood.Hp, highWall.Hp);

            // Positive control: player at same elevation (y = 0) horizontally 1.0 m from the bomb IS damaged!
            PlacePlayer(map, host, px, pz, overrideY: 0f);
            host.Hp = host.MaxHp;
            int depotBefore = lowDepot.Hp;
            SimDriver.RunUntil(world, () => lowDepot.Hp < depotBefore, 6);
            Assert.True(host.Hp < host.MaxHp, "bomb at same elevation should damage player within 2.4 m");
            Assert.NotNull(bomber);
        }

        // -----------------------------------------------------------------------------------------
        // 6. Flat-map parity & unchanged protocol / content hash
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void FlatMapParity_IsBitDeterministic_AndPreservesProtocolAndContentHash()
        {
            Assert.Equal("m5.14", Protocol.Version);
            Assert.Equal(0xeb6253eeu, Db.ContentHash);

            static (float[] EnemyCoords, float PlayerHp, int DepotHp) RunFlatScenario()
            {
                var world = new SimWorld(Db, new SimSettings { Seed = 1, MapId = "test_street", Raids = false });
                Assert.Null(world.Map.Relief);
                var host = world.AddPlayer("host")!;
                world.SetPlaytest(host, PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 1);
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));

                PlacePlayer(world.Map, host, 34f, 28f);
                // Put player mid-jump height (1.2 m) on flat map: flat-map guard ensures 2D parity!
                host.Move.Y = 1.2f;
                host.Move.Grounded = false;

                var depot = world.Constructs.Add(Depot, 24, 14, 0, Depot.Hp, 0);
                var e1 = world.SpawnEnemy(Db.Enemy("barbarian"), 35.4f, 28f)!;
                var e2 = world.SpawnEnemy(Db.Enemy("archer"), 42f, 28f)!;
                var e3 = world.SpawnEnemy(Db.Enemy("balloon"), 49f, 29f)!;

                for (int t = 0; t < 90; t++) SimDriver.StepTicks(world, 1);
                return (new[] { e1.X, e1.Z, e2.X, e2.Z, e3.X, e3.Z }, host.Hp, depot.Hp);
            }

            var a = RunFlatScenario();
            var b = RunFlatScenario();
            Assert.Equal(a.PlayerHp, b.PlayerHp);
            Assert.True(a.PlayerHp < 100f, "flat-map barbarian should strike player identically to before");
            Assert.Equal(a.DepotHp, b.DepotHp);
            Assert.True(a.DepotHp < Depot.Hp, "flat-map balloon should bomb depot identically to before");
            for (int i = 0; i < a.EnemyCoords.Length; i++)
                Assert.Equal(BitConverter.SingleToInt32Bits(a.EnemyCoords[i]), BitConverter.SingleToInt32Bits(b.EnemyCoords[i]));
        }

        [Fact]
        public void SmallIslandSeed13_HasClearSlopedHillsideAndSightlinesForV12ShotDriver()
        {
            var map = WorldGenerator.Generate(Db, 13);
            Assert.NotNull(map.Relief);
            const float tile = SimConstants.TileSize;

            static bool NearBuilding(WorldMap m, float x, float z, float pad)
            {
                static bool In(TileRect r, float px, float pz, float margin) =>
                    r.W > 0 && r.H > 0 && px >= r.X * tile - margin && px <= (r.X + r.W) * tile + margin
                    && pz >= r.Y * tile - margin && pz <= (r.Y + r.H) * tile + margin;
                if (In(m.PostOffice.Rect, x, z, pad)) return true;
                foreach (var d in m.Destinations) if (In(d.Building, x, z, pad)) return true;
                return false;
            }
            static bool SightClear(WorldMap m, float ex, float ey, float ez, float tx, float ty, float tz, float eyePad)
            {
                if (ex < tile || ez < tile || ex > m.WidthM - tile || ez > m.DepthM - tile) return false;
                if (m.IsSolid((int)(ex / tile), (int)(ez / tile)) || NearBuilding(m, ex, ez, eyePad)) return false;
                for (int i = 0; i <= 16; i++)
                {
                    float t = 0.94f * i / 16f, x = ex + (tx - ex) * t, y = ey + (ty - ey) * t, z = ez + (tz - ez) * t;
                    int ix = (int)(x / tile), iz = (int)(z / tile);
                    if (!m.InBounds(ix, iz) || m.IsSolid(ix, iz) || (i > 0 && NearBuilding(m, x, z, 2.2f)) || m.HeightAt(x, z) > y - 0.14f) return false;
                    foreach (var p in m.Props)
                    {
                        if (p.Kind == PropKind.Tree && p.Distance(x, z, out float nx, out float nz) < (i == 0 ? 3.5f : 2.0f) && y < m.HeightAt(nx, nz) + 9.0f) return false;
                        if ((p.Kind == PropKind.Bush || p.Kind == PropKind.Boulder) && p.Distance(x, z, out float bx, out float bz) < 1.5f && y < m.HeightAt(bx, bz) + 2.0f) return false;
                    }
                }
                return true;
            }

            // Mirrors EnemySlopeShotDriver's full unobstructed patch + 3-camera SightClear search on seed 13.
            int bestRise = 0;
            for (int axis = 0; axis < 2; axis++)
            {
                bool ns = axis == 1;
                for (int z = 4; z < map.Rows - (ns ? 8 : 6); z++)
                    for (int x = 4; x < map.Cols - (ns ? 6 : 8); x++)
                    {
                        bool ok = true;
                        for (int da = 0; da < 6 && ok; da++)
                            for (int dc = 0; dc < 4 && ok; dc++)
                            {
                                int tx = ns ? x + dc : x + da;
                                int tz = ns ? z + da : z + dc;
                                if (map.IsSolid(tx, tz) || map.IsWater(tx, tz) || map.IsNavBlocked(tx, tz) || map.IsCliff(tx, tz)) ok = false;
                            }
                        if (!ok) continue;
                        int a0x = ns ? x + 1 : x, a0z = ns ? z : z + 1;
                        int a5x = ns ? x + 1 : x + 5, a5z = ns ? z + 5 : z + 1;
                        int rise = map.TileCenterHeightCm(a5x, a5z) - map.TileCenterHeightCm(a0x, a0z);
                        if (Math.Abs(rise) < 80) continue;
                        float down = rise < 0 ? 1f : -1f;
                        foreach (int cam in new[] { 1, -1 })
                        {
                            (float cx, float cz) WorldAt(float along, float across) =>
                                ns ? ((x + across + 0.5f) * tile, (z + along + 0.5f) * tile) : ((x + along + 0.5f) * tile, (z + across + 0.5f) * tile);
                            (float ex, float ey, float ez) CamEye(float cx, float cy, float cz, float dAlong, float oy, float dAcross, float minG)
                            { float ex = cx + (ns ? dAcross : dAlong), ez = cz + (ns ? dAlong : dAcross); return (ex, MathF.Max(cy + oy, map.HeightAt(ex, ez) + minG), ez); }

                            var (ovCx, ovCz) = WorldAt(2.7f, 1.6f); float ovG = map.HeightAt(ovCx, ovCz);
                            var (ovEx, ovEy, ovEz) = CamEye(ovCx, ovG, ovCz, down * 4.5f, 4.6f, cam * 11.8f, 1.8f);
                            var (ftCx, ftCz) = WorldAt(2.2f, 1.6f); float ftG = map.HeightAt(ftCx, ftCz);
                            var (ftEx, ftEy, ftEz) = CamEye(ftCx, ftG, ftCz, down * 0.6f, 0.85f, cam * 4.8f, 0.6f);
                            var (blCx, blCz) = WorldAt(2.8f, 1.7f); float blG = map.HeightAt(blCx, blCz);
                            var (blEx, blEy, blEz) = CamEye(blCx, blG, blCz, down * 3.2f, 4.6f, cam * 10.8f, 1.6f);
                            if (!SightClear(map, ovEx, ovEy, ovEz, ovCx, ovG + 2.6f, ovCz, 4.5f)
                                || !SightClear(map, ftEx, ftEy, ftEz, ftCx, ftG + 0.65f, ftCz, 3.2f)
                                || !SightClear(map, blEx, blEy, blEz, blCx, blG + 3.8f, blCz, 4.0f)) continue;
                            if (Math.Abs(rise) > bestRise) bestRise = Math.Abs(rise);
                        }
                    }
            }
            Assert.True(bestRise >= 80, $"expected >= 80 cm unobstructed hillside with clear 3-camera sightlines on Small Island seed 13, best was {bestRise} cm");
        }

        [Collection(ZeroAllocationCollection.Name)]
        public class ZeroAllocation
        {
            [Fact]
            public void EnemyTerrainCliffAndGroundingLoop_AllocatesZeroBytesPerTick()
            {
                var (world, host) = StartIslandDelivery(seed: 7);
                var (bx, bz) = FindOpenRect(world, 7, 4);
                var map = world.Map;
                map.SetCornerHeightsCm(ColumnProfile(map, cx => cx <= bx + 3 ? 0 : 320));
                host.MaxHp = host.Hp = 1e6f;
                PlacePlayer(map, host, TileCentre(bx + 5), TileCentre(bz + 1));

                var raider = world.SpawnEnemy(Db.Enemy("barbarian"), (bx + 3) * SimConstants.TileSize - 0.55f, TileCentre(bz + 1))!;
                var balloon = world.SpawnEnemy(Db.Enemy("balloon"), TileCentre(bx + 1), TileCentre(bz + 2))!;
                // Warm up caches and pathfinder scratch.
                SimDriver.StepTicks(world, 20);

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int t = 0; t < 20; t++)
                {
                    float rx = raider.X, rz = raider.Z;
                    PlayerMovement.ResolveCollisions(ref rx, ref rz, map.HeightAt(rx, rz), map, raider.Radius, world.Constructs, carrier: false, jumper: false);
                    PlayerMovement.ResolveEnemyTerrainSlope(raider.X, raider.Z, ref rx, ref rz, map, raider.Radius, world.Constructs, jumper: false);
                    _ = EnemyGrounding.DrawnY(map, raider.Def, rx, rz, world.Constructs);
                    _ = EnemyGrounding.DrawnY(map, balloon.Def, balloon.X, balloon.Z, world.Constructs, EnemyGrounding.AirborneBob(t, 1));
                }
                long after = GC.GetAllocatedBytesForCurrentThread();
                Assert.Equal(0L, after - before);
            }
        }
    }
}
