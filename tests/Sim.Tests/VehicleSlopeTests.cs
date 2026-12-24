using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.Vehicles;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// V-11 deterministic Sim tests: land-vehicle terrain following (bike &amp; mail truck on slopes,
    /// mount/dismount, depot pads), deterministic uphill grade speed scaling &amp; downhill speed cap,
    /// flat-map parity, per-vehicle max climbable grade &amp; cliff blocking + tangential sliding
    /// (including nose/tail checks when BodyOffset &gt; 0), NPC driver terrain following / grade scaling /
    /// cliff avoidance, and water-vehicle immunity to underwater terrain slopes.
    /// </summary>
    public class VehicleSlopeTests
    {
        private const int Tps = SimConstants.TickRate;
        private static ContentDb Db => TestContent.Db;
        private static MoveConstants Consts => MoveConstants.From(Db);
        private static VehicleDef Bike => Db.Vehicle("bike");
        private static VehicleDef Truck => Db.Vehicle("mail_truck");
        private static VehicleDef Rowboat => Db.Vehicle("rowboat");
        private static VehicleDef Motorboat => Db.Vehicle("motorboat");

        private static PlayerInput Input(float mx, float mz, InputButtons buttons = InputButtons.None) => new PlayerInput
        {
            MoveX = PlayerInput.QuantizeAxis(mx),
            MoveZ = PlayerInput.QuantizeAxis(mz),
            Buttons = buttons,
        };

        private static WorldMap MakeMap(int cols, int rows, TileType fill = TileType.Street, short[]? corners = null)
        {
            var tiles = new TileType[cols * rows];
            Array.Fill(tiles, fill);
            var map = new WorldMap
            {
                Id = $"v11_slope_{cols}x{rows}",
                Name = "V11 Vehicle Slope Test",
                Cols = cols,
                Rows = rows,
                Tiles = tiles,
                TileDistrict = new byte[cols * rows],
                Destinations = Array.Empty<DestinationDef>(),
                PostOffice = new PostOfficeDef { IntakeX = -100f, IntakeZ = -100f, SpawnPadX = -100f, SpawnPadZ = -100f },
                Bare = true,
            };
            if (corners != null) map.SetCornerHeightsCm(corners);
            return map;
        }

        private static short[] UniformSlopeX(int cols, int rows, int stepCmPerTile, int baseCm = 0)
        {
            int stride = cols + 1;
            var corners = new short[stride * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * stride + cx] = (short)(baseCm + cx * stepCmPerTile);
            return corners;
        }

        private static short[] ColumnProfile(int cols, int rows, Func<int, int> heightAtCornerX)
        {
            int stride = cols + 1;
            var corners = new short[stride * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * stride + cx] = (short)heightAtCornerX(cx);
            return corners;
        }

        private static PlayerMoveState MountedState(WorldMap map, VehicleDef def, float x, float z, float headX = 1f, float headZ = 0f, ConstructField? constructs = null) => new PlayerMoveState
        {
            X = x,
            Y = VehicleSlopePhysics.GroundY(map, constructs, def, x, z),
            Z = z,
            Grounded = true,
            Ride = (byte)(def.Index + 1),
            HeadX = headX,
            HeadZ = headZ,
        };

        // -----------------------------------------------------------------------------------------
        // 1. Land vehicle Y follows HeightAt cleanly on sloped terrain (bike & mail truck + mount/dismount)
        // -----------------------------------------------------------------------------------------

        [Theory]
        [InlineData("bike")]
        [InlineData("mail_truck")]
        public void LandVehicle_FollowsHeightAtEveryTick_UphillDownhillAndMountDismount(string vehicleId)
        {
            var def = Db.Vehicle(vehicleId);
            // 10% road slope (20 cm per 2 m tile) rising along +X from base 1.0 m (long enough for 14 m/s truck).
            var map = MakeMap(40, 10, TileType.Street, UniformSlopeX(40, 10, stepCmPerTile: 20, baseCm: 100));
            var c = Consts;

            var s = MountedState(map, def, TileCentre(4), TileCentre(5), headX: 1f, headZ: 0f);
            float startY = s.Y;

            // Ride east uphill.
            for (int t = 0; t < 3 * Tps; t++)
            {
                PlayerMovement.Step(ref s, Input(1f, 0f), map, 1f, c);
                Assert.True(s.Riding);
                Assert.True(s.Grounded);
                Assert.Equal(0f, s.VelY);
                Assert.Equal(map.HeightAt(s.X, s.Z), s.Y, 4);
            }
            Assert.True(s.Y > startY + 1.5f, $"{vehicleId}: expected uphill climb, startY={startY:F2}, endY={s.Y:F2}");

            // Brake, turn around, and drive west downhill.
            float peakY = s.Y;
            for (int t = 0; t < 4 * Tps; t++)
            {
                PlayerMovement.Step(ref s, Input(-1f, 0f), map, 1f, c);
                Assert.True(s.Riding);
                Assert.True(s.Grounded);
                Assert.Equal(0f, s.VelY);
                Assert.Equal(map.HeightAt(s.X, s.Z), s.Y, 4);
            }
            Assert.True(s.Y < peakY - 1.0f, $"{vehicleId}: expected downhill descent, peakY={peakY:F2}, endY={s.Y:F2}");

            // Jump key dismounts cleanly onto the sloped terrain at HeightAt.
            PlayerMovement.Step(ref s, Input(0f, 0f, InputButtons.Jump), map, 1f, c);
            Assert.False(s.Riding);
            Assert.True(s.Grounded);
            Assert.Equal(map.HeightAt(s.X, s.Z), s.Y, 4);
        }

        [Fact]
        public void MountAndDismount_InSimWorldOnSlopedTerrainAndDepotPad_KeepPlayerAndVehicleYConsistent()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, MapId = WorldGenerator.SmallIsland, Raids = false });
            var host = world.AddPlayer("host")!;
            world.SetPlaytest(host, PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));

            // Find an open 3x3 buildable patch for the Vehicle Depot and an open walkable strip for the bike.
            var map = world.Map;
            int bx = -1, bz = -1;
            for (int z = 6; z < map.Rows - 8 && bx < 0; z++)
                for (int x = 6; x < map.Cols - 8 && bx < 0; x++)
                {
                    bool open = true;
                    for (int dz = 0; dz < 3 && open; dz++)
                        for (int dx = 0; dx < 3 && open; dx++)
                            if (CheckTile(map, world.Constructs, x + dx, z + dz) != OpResult.Ok) open = false;
                    if (open) { bx = x; bz = z; }
                }
            Assert.True(bx > 0);
            int stx = -1, stz = -1;
            for (int z = 6; z < map.Rows - 6 && stx < 0; z++)
                for (int x = 6; x < map.Cols - 10 && stx < 0; x++)
                {
                    bool open = true;
                    for (int dx = -1; dx <= 5 && open; dx++)
                        if (map.IsNavBlocked(x + dx, z)) open = false;
                    if (open) { stx = x; stz = z; }
                }
            Assert.True(stx > 0);
            map.SetCornerHeightsCm(UniformSlopeX(map.Cols, map.Rows, stepCmPerTile: 20, baseCm: 200));

            // 1. Place a bike on sloped open terrain: Vehicle.Y and mount/dismount Y match HeightAt.
            float bikeX = TileCentre(stx), bikeZ = TileCentre(stz);
            var bike = world.AddVehicleAt(Bike, bikeX, bikeZ, -MathF.PI * 0.5f, host.Id);
            Assert.Equal(map.HeightAt(bikeX, bikeZ), bike.Y, 4);
            Assert.True(bike.Y > 2.5f);

            SimDriver.Teleport(host, bikeX - 1f, bikeZ);
            host.Move.Y = map.HeightAt(host.Move.X, host.Move.Z);
            SimDriver.StepTicks(world, 12);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Mount(0, bike.Id.Value)));
            Assert.Equal(map.HeightAt(bike.X, bike.Z), host.Move.Y, 4);
            Assert.Equal(host.Move.Y, bike.Y, 4);

            // Ride 30 ticks east uphill, then dismount with Jump.
            for (int i = 0; i < 30; i++)
            {
                world.QueueInput(host.Id, new PlayerInput { Seq = host.LastQueuedSeq + 1, MoveX = 127 });
                world.Step();
                Assert.Equal(map.HeightAt(bike.X, bike.Z), bike.Y, 4);
                Assert.Equal(bike.Y, host.Move.Y, 4);
            }
            world.QueueInput(host.Id, new PlayerInput { Seq = host.LastQueuedSeq + 1, Buttons = InputButtons.Jump });
            world.Step();
            Assert.False(host.Move.Riding);
            Assert.True(host.Move.Grounded);
            Assert.Equal(map.HeightAt(host.Move.X, host.Move.Z), host.Move.Y, 4);
            Assert.Equal(map.HeightAt(bike.X, bike.Z), bike.Y, 4);

            // 2. Place a 3x3 Vehicle Depot on the slope: a truck in its bay sits at BayHeightY (pad height).
            var depot = world.PutUp(Db.Building("vehicle_depot"), bx, bz, 0);
            SimWorld.Bay(depot, out float bayX, out float bayZ, out float bayH);
            var truck = world.AddVehicleAt(Truck, bayX, bayZ, bayH, host.Id);
            float padY = SimWorld.BayHeightY(map, depot);
            Assert.Equal(padY, truck.Y, 4);

            SimDriver.Teleport(host, bayX, bayZ + 1.5f);
            host.Move.Y = map.HeightAt(host.Move.X, host.Move.Z);
            SimDriver.StepTicks(world, 12);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Mount(0, truck.Id.Value)));
            Assert.Equal(padY, host.Move.Y, 4);
            Assert.Equal(padY, truck.Y, 4);
        }

        // -----------------------------------------------------------------------------------------
        // 2. Uphill grade speed reduction, downhill speed cap, and flat-map parity
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void GradeSpeedScaling_SlowsUphill_CapsDownhill_AndMatchesFlatBaselineExactly()
        {
            var c = Consts;
            // 60 tiles (120 m) wide so a 14–16 m/s mail truck never hits the map edge during 5 s steady-state runs.
            var flat = MakeMap(60, 8, TileType.Street);
            var slope10 = MakeMap(60, 8, TileType.Street, UniformSlopeX(60, 8, stepCmPerTile: 20, baseCm: 100)); // 10%
            var slope20 = MakeMap(60, 8, TileType.Street, UniformSlopeX(60, 8, stepCmPerTile: 40, baseCm: 100)); // 20%
            var slope35 = MakeMap(60, 8, TileType.Street, UniformSlopeX(60, 8, stepCmPerTile: 70, baseCm: 100)); // 35%

            float SteadySpeed(WorldMap map, VehicleDef def, float startX, float dirX, int ticks = 5 * Tps)
            {
                var s = MountedState(map, def, startX, TileCentre(4), headX: dirX, headZ: 0f);
                for (int t = 0; t < ticks; t++)
                    PlayerMovement.Step(ref s, Input(dirX, 0f), map, 1f, c);
                return s.RideSpeed;
            }

            // Flat map baseline: exact road speeds (8 m/s bike, 14 m/s truck).
            Assert.Equal(1f, VehicleSlopePhysics.GradeSpeedMultiplier(Bike, 0f));
            Assert.Equal(1f, VehicleSlopePhysics.GradeSpeedMultiplier(Truck, 0f));
            float bikeFlat = SteadySpeed(flat, Bike, 8f, 1f);
            float truckFlat = SteadySpeed(flat, Truck, 8f, 1f);
            Assert.Equal(Bike.RoadSpeed, bikeFlat, 3);
            Assert.Equal(Truck.RoadSpeed, truckFlat, 3);

            // Bike uphill slows monotonically with grade (flat > 10% > 20%).
            float bikeUp10 = SteadySpeed(slope10, Bike, 8f, 1f);
            float bikeUp20 = SteadySpeed(slope20, Bike, 8f, 1f);
            Assert.True(bikeUp10 < bikeFlat - 0.5f, $"bike 10% uphill {bikeUp10:F2} should be < flat {bikeFlat:F2}");
            Assert.True(bikeUp20 < bikeUp10 - 0.5f, $"bike 20% uphill {bikeUp20:F2} should be < 10% {bikeUp10:F2}");
            Assert.Equal(Bike.RoadSpeed * VehicleSlopePhysics.GradeSpeedMultiplier(Bike, 0.10f), bikeUp10, 2);
            Assert.Equal(Bike.RoadSpeed * VehicleSlopePhysics.GradeSpeedMultiplier(Bike, 0.20f), bikeUp20, 2);

            // Bike downhill speeds up slightly on 10% and caps cleanly on 35% (never exceeds MaxDownhillScale).
            float bikeDown10 = SteadySpeed(slope10, Bike, 110f, -1f);
            float bikeDown35 = SteadySpeed(slope35, Bike, 110f, -1f);
            float bikeDownCap = Bike.RoadSpeed * VehicleSlopePhysics.BikeProfile.MaxDownhillScale;
            Assert.True(bikeDown10 > bikeFlat + 0.1f, $"bike 10% downhill {bikeDown10:F2} should exceed flat {bikeFlat:F2}");
            Assert.True(bikeDown10 < bikeDownCap, $"bike 10% downhill {bikeDown10:F2} should stay below cap {bikeDownCap:F2}");
            Assert.Equal(bikeDownCap, bikeDown35, 2);

            // Mail truck uphill slows more sharply than bike (heavier) and caps downhill cleanly.
            float truckUp10 = SteadySpeed(slope10, Truck, 8f, 1f);
            float truckUp20 = SteadySpeed(slope20, Truck, 8f, 1f);
            Assert.Equal(Truck.RoadSpeed * VehicleSlopePhysics.GradeSpeedMultiplier(Truck, 0.10f), truckUp10, 2);
            Assert.Equal(Truck.RoadSpeed * VehicleSlopePhysics.GradeSpeedMultiplier(Truck, 0.20f), truckUp20, 2);
            Assert.True(truckUp20 / truckFlat < bikeUp20 / bikeFlat, "heavy truck should lose a larger share of speed on 20% climb than bike");

            float truckDown10 = SteadySpeed(slope10, Truck, 110f, -1f);
            float truckDown35 = SteadySpeed(slope35, Truck, 110f, -1f);
            float truckDownCap = Truck.RoadSpeed * VehicleSlopePhysics.MailTruckProfile.MaxDownhillScale;
            Assert.True(truckDown10 > truckFlat + 0.1f);
            Assert.Equal(truckDownCap, truckDown35, 2);
        }

        [Fact]
        public void FlatMap_ZeroRegression_PositionsSpeedsAndCollisionsAreBitIdentical()
        {
            var flat = MakeMap(24, 16, TileType.Street);
            var zeroCorners = MakeMap(24, 16, TileType.Street, new short[25 * 17]);
            Assert.Null(flat.Relief);
            Assert.Null(zeroCorners.Relief);

            var c = Consts;
            foreach (var def in new[] { Bike, Truck })
            {
                var a = MountedState(flat, def, 8f, 16f);
                var b = MountedState(zeroCorners, def, 8f, 16f);
                for (int t = 0; t < 150; t++)
                {
                    var inp = Input(t < 90 ? 1f : 0.4f, t < 50 ? 0f : 0.6f);
                    PlayerMovement.Step(ref a, inp, flat, 1f, c);
                    PlayerMovement.Step(ref b, inp, zeroCorners, 1f, c);
                    Assert.Equal(BitConverter.SingleToInt32Bits(a.X), BitConverter.SingleToInt32Bits(b.X));
                    Assert.Equal(BitConverter.SingleToInt32Bits(a.Y), BitConverter.SingleToInt32Bits(b.Y));
                    Assert.Equal(BitConverter.SingleToInt32Bits(a.Z), BitConverter.SingleToInt32Bits(b.Z));
                    Assert.Equal(BitConverter.SingleToInt32Bits(a.RideSpeed), BitConverter.SingleToInt32Bits(b.RideSpeed));
                    Assert.Equal(0f, a.Y);
                }
            }
        }

        // -----------------------------------------------------------------------------------------
        // 3. Per-vehicle max climbable grade & cliff blocking + tangential sliding (with nose/tail)
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void PerVehicleMaxGrade_BikeClimbsSteeperThanMailTruck_BothBelowCliffLimit()
        {
            var bikeP = VehicleSlopePhysics.ProfileOf(Bike);
            var truckP = VehicleSlopePhysics.ProfileOf(Truck);
            Assert.True(bikeP.MaxClimbGrade > truckP.MaxClimbGrade,
                $"expected bike max grade ({bikeP.MaxClimbGrade}) > truck ({truckP.MaxClimbGrade})");
            Assert.True(bikeP.MaxClimbGrade <= VehicleSlopePhysics.CliffGrade);
            Assert.True(truckP.MaxClimbGrade <= VehicleSlopePhysics.CliffGrade);

            // 38% ramp (76 cm / 2 m tile) starting at x = 10.0 (cx = 5):
            // strictly steeper than mail_truck's 30% limit, strictly within bike's 45% limit!
            var map = MakeMap(16, 16, TileType.Grass, ColumnProfile(16, 16, cx => cx <= 5 ? 0 : (cx - 5) * 76));
            float rampFootX = 5 * SimConstants.TileSize; // 10.0 m
            var c = Consts;

            // Bike climbs cleanly onto the 38% hill!
            var bikeState = MountedState(map, Bike, 6.0f, 16.0f, headX: 1f, headZ: 0f);
            for (int t = 0; t < 4 * Tps; t++)
                PlayerMovement.Step(ref bikeState, Input(1f, 0f), map, 1f, c);
            Assert.True(bikeState.X > rampFootX + 5f, $"bike should climb 38% slope, ended at x={bikeState.X:F2}");
            Assert.True(bikeState.Y > 1.8f, $"bike should gain height on 38% slope, y={bikeState.Y:F2}");

            // Mail truck is blocked head-on by its nose circle (BodyOffset + Radius = 1.7 m) at the foot of the 38% slope!
            var truckState = MountedState(map, Truck, 5.0f, 16.0f, headX: 1f, headZ: 0f);
            float maxAllowedTruckX = rampFootX - Truck.BodyOffset - Truck.Radius + 0.04f;
            for (int t = 0; t < 4 * Tps; t++)
            {
                PlayerMovement.Step(ref truckState, Input(1f, 0f), map, 1f, c);
                Assert.True(truckState.X <= maxAllowedTruckX,
                    $"truck penetrated 38% slope past nose limit at tick {t}: x={truckState.X:F2} > {maxAllowedTruckX:F2}, y={truckState.Y:F2}");
                Assert.Equal(0f, truckState.Y, 3);
            }
            Assert.True(truckState.RideSpeed < 0.2f, $"truck should stop cleanly at 38% foot, speed={truckState.RideSpeed:F2}");

            // Mail truck approaching diagonally (+X, +Z) slides smoothly along +Z contour without snagging or climbing!
            var truckSlide = MountedState(map, Truck, rampFootX - Truck.BodyOffset - Truck.Radius - 0.3f, 8.0f, headX: 0.707f, headZ: 0.707f);
            float d = MathF.Sqrt(0.5f);
            for (int t = 0; t < 3 * Tps; t++)
            {
                PlayerMovement.Step(ref truckSlide, Input(d, d), map, 1f, c);
                Assert.True(truckSlide.X <= rampFootX - Truck.Radius + 0.05f, $"truck climbed while sliding: x={truckSlide.X:F2}, y={truckSlide.Y:F2}");
                Assert.Equal(0f, truckSlide.Y, 3);
            }
            Assert.True(truckSlide.Z > 15.0f, $"truck failed to slide tangentially along 38% contour: z={truckSlide.Z:F2}");
        }

        [Theory]
        [InlineData("bike", 110)]       // 55% over-bike slope (non-cliff)
        [InlineData("bike", 350)]       // 60° cliff (IsCliff == true)
        [InlineData("mail_truck", 350)] // 60° cliff (IsCliff == true)
        public void SteepSlopeAndCliff_BlockHeadOnAndSlideTangentially_ForBikeAndTruck(string vehicleId, int cliffCm)
        {
            var def = Db.Vehicle(vehicleId);
            // Flat ground x <= 10.0 (cx <= 5), steep face across tile 5 (x = 10..12), plateau x >= 12.
            var map = MakeMap(16, 16, TileType.Grass, ColumnProfile(16, 16, cx => cx <= 5 ? 0 : cliffCm));
            float footX = 5 * SimConstants.TileSize; // 10.0 m
            float noseClearance = def.BodyOffset + def.Radius;
            var c = Consts;

            // 1. Direct east approach: blocked cleanly at footX - noseClearance.
            var direct = MountedState(map, def, 5.0f, 16.0f, headX: 1f, headZ: 0f);
            for (int t = 0; t < 4 * Tps; t++)
            {
                PlayerMovement.Step(ref direct, Input(1f, 0f), map, 1f, c);
                Assert.True(direct.X <= footX - noseClearance + 0.04f,
                    $"{vehicleId} penetrated {cliffCm} cm face at tick {t}: x={direct.X:F2} (limit {footX - noseClearance:F2})");
                Assert.Equal(0f, direct.Y, 3);
            }
            Assert.InRange(direct.X, footX - noseClearance - 0.15f, footX - noseClearance + 0.04f);
            Assert.True(direct.RideSpeed < 0.25f, $"{vehicleId} did not stop against cliff: speed={direct.RideSpeed:F2}");

            // 2. Diagonal push (+X, +Z): slides along +Z without snagging or climbing.
            float d = MathF.Sqrt(0.5f);
            var slide = MountedState(map, def, footX - noseClearance - 0.4f, 6.0f, headX: d, headZ: d);
            for (int t = 0; t < 3 * Tps; t++)
            {
                PlayerMovement.Step(ref slide, Input(d, d), map, 1f, c);
                Assert.True(slide.X <= footX - def.Radius + 0.05f, $"{vehicleId} climbed during slide: x={slide.X:F2}, y={slide.Y:F2}");
                Assert.Equal(0f, slide.Y, 3);
            }
            Assert.True(slide.Z > 12.0f, $"{vehicleId} snagged instead of sliding along cliff: z={slide.Z:F2}");
        }

        [Fact]
        public void CliffDropFromPlateau_BlocksLandVehicles_WhileNonCliffDownhillDescendsCleanly()
        {
            var c = Consts;

            // 1. 60° cliff drop (3.5 m plateau x <= 10.0 -> 0 m at x >= 12.0): truck & bike stop at rim, never plummet.
            var cliffDrop = MakeMap(16, 12, TileType.Grass, ColumnProfile(16, 12, cx => cx <= 5 ? 350 : 0));
            foreach (var def in new[] { Bike, Truck })
            {
                var s = MountedState(cliffDrop, def, 5.0f, 12.0f, headX: 1f, headZ: 0f);
                Assert.Equal(3.5f, s.Y, 3);
                float maxX = 10.0f - def.BodyOffset - def.Radius + 0.05f;
                for (int t = 0; t < 3 * Tps; t++)
                {
                    PlayerMovement.Step(ref s, Input(1f, 0f), cliffDrop, 1f, c);
                    Assert.True(s.X <= maxX, $"{def.Id} drove off 60° cliff rim at tick {t}: x={s.X:F2}, y={s.Y:F2}");
                    Assert.Equal(3.5f, s.Y, 3);
                }
            }

            // 2. Non-cliff 35% downhill slope (70 cm/tile): even the mail truck (30% climb limit) descends cleanly!
            var downSlope = MakeMap(18, 10, TileType.Grass, ColumnProfile(18, 10, cx => (18 - cx) * 70));
            var truck = MountedState(downSlope, Truck, 6.0f, 10.0f, headX: 1f, headZ: 0f);
            float startY = truck.Y;
            for (int t = 0; t < 3 * Tps; t++)
                PlayerMovement.Step(ref truck, Input(1f, 0f), downSlope, 1f, c);
            Assert.True(truck.X > 18.0f, $"truck should descend 35% non-cliff slope, stopped at x={truck.X:F2}");
            Assert.True(truck.Y < startY - 3.5f, $"truck Y should descend smoothly, startY={startY:F2}, y={truck.Y:F2}");
            Assert.Equal(downSlope.HeightAt(truck.X, truck.Z), truck.Y, 4);
        }

        // -----------------------------------------------------------------------------------------
        // 4. NPC driver Y follows HeightAt, scales speed with grade, and does not cross cliffs
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void NpcDriver_FollowsHeightAt_ScalesSpeedByGrade_AndDeliversOnSlopedRoad()
        {
            // Build two SmallIsland worlds: one flat (0 corners) and one with a uniform 10% slope along X.
            // Place a depot facing east on a straight east-west road segment and measure uphill vs flat vs downhill speed + Y tracking.
            var world = new SimWorld(Db, new SimSettings { Seed = 7, MapId = WorldGenerator.SmallIsland, Raids = false });
            var host = world.AddPlayer("host")!;
            world.SetPlaytest(host, PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            world.Economy.AddLoot(5000);
            Assert.True(world.Grant(Db.ShopItem("bp_truck"), host.Id));

            var map = world.Map;
            // Apply a clean uniform 10% slope rising east (+20 cm / 2 m tile, base 1.0 m) across the island.
            map.SetCornerHeightsCm(UniformSlopeX(map.Cols, map.Rows, stepCmPerTile: 20, baseCm: 100));

            // Find an open 3x3 buildable site for the depot and pick two houses: one east (uphill) and one west (downhill).
            int dtx = -1, dtz = -1;
            for (int z = 8; z < map.Rows - 10 && dtx < 0; z++)
                for (int x = 10; x < map.Cols - 12 && dtx < 0; x++)
                {
                    bool ok = true;
                    for (int dz = 0; dz < 3 && ok; dz++)
                        for (int dx = 0; dx < 3 && ok; dx++)
                            if (CheckTile(map, world.Constructs, x + dx, z + dz) != OpResult.Ok) ok = false;
                    if (ok) { dtx = x; dtz = z; }
                }
            Assert.True(dtx > 0);

            var depot = world.PutUp(Db.Building("vehicle_depot"), dtx, dtz, 0);
            SimWorld.Bay(depot, out float bayX, out float bayZ, out float bayH);
            var truck = world.AddVehicleAt(Truck, bayX, bayZ, bayH, host.Id);
            Assert.Equal(SimWorld.BayHeightY(map, depot), truck.Y, 4);

            // Choose a destination clearly east of the depot (requiring uphill travel out and downhill travel home).
            var eastHouse = map.Houses.OrderByDescending(h => h.MailboxX).First();
            Assert.True(eastHouse.MailboxX > bayX + 10f, $"expected a house east of depot ({bayX:F1}), best was {eastHouse.MailboxX:F1}");

            SimDriver.Teleport(host, bayX, bayZ + 2f);
            SimDriver.StepTicks(world, 12);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Configure(0, dtx + 1, dtz + 1, SimRequest.ConfigureSet, 0, 0, new MailFilter(FilterKind.Address, eastHouse.Id).Encode())));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Configure(0, dtx + 1, dtz + 1, SimRequest.ConfigureHire)));
            Assert.True(world.Give(truck.Cargo, ItemStack.OfMail(TestContent.Mail("letter", eastHouse.Address, 995100, 2))));

            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            SimDriver.RunUntil(world, () => world.Run.Phase == RunPhase.Delivery, 5);

            var driver = world.DriverAt(depot)!;
            SimDriver.RunUntil(world, () => driver.State == DriverState.Out, 8);
            Assert.Equal(DriverState.Out, driver.State);

            float maxUphillRoadSpeed = 0f, maxDownhillRoadSpeed = 0f;
            bool sawUphill = false, sawDownhill = false, sawDelivered = false;
            float flatNpcRoadSpeed = 0.6f * Truck.RoadSpeed;
            float lx = truck.X, lz = truck.Z;

            for (int t = 0; t < 180 * Tps && !(driver.State == DriverState.Waiting && sawDelivered); t++)
            {
                world.Step();
                // Every tick: truck.Y matches exact GroundY (depot pad height in bay, Map.HeightAt outside bay).
                Assert.Equal(VehicleSlopePhysics.GroundY(map, world.Constructs, Truck, truck.X, truck.Z), truck.Y, 4);

                float stepDx = truck.X - lx, stepDz = truck.Z - lz;
                float stepDist = MathF.Sqrt(stepDx * stepDx + stepDz * stepDz);
                if (stepDist > 0.05f && PlayerMovement.OnRoad(map, lx, lz) && PlayerMovement.OnRoad(map, truck.X, truck.Z)
                    && !VehicleSlopePhysics.IsOnDepotPad(world.Constructs, lx, lz, out _))
                {
                    float speed = stepDist * Tps;
                    float dirX = stepDx / stepDist, dirZ = stepDz / stepDist;
                    float grade = VehicleSlopePhysics.ForwardGrade(map, world.Constructs, Truck, lx, lz, dirX, dirZ);
                    if (grade > 0.08f)
                    {
                        sawUphill = true;
                        maxUphillRoadSpeed = MathF.Max(maxUphillRoadSpeed, speed);
                    }
                    else if (grade < -0.08f)
                    {
                        sawDownhill = true;
                        maxDownhillRoadSpeed = MathF.Max(maxDownhillRoadSpeed, speed);
                    }
                }
                if (driver.Delivered > 0) sawDelivered = true;
                lx = truck.X; lz = truck.Z;
            }

            Assert.True(sawDelivered, "NPC driver should complete delivery on sloped road");
            Assert.Equal(DriverState.Waiting, driver.State);
            Assert.Same(truck, world.InBay(depot));
            Assert.Equal(SimWorld.BayHeightY(map, depot), truck.Y, 4);

            // Verify deterministic grade scaling on road segments!
            Assert.True(sawUphill, "expected uphill road travel");
            Assert.True(sawDownhill, "expected downhill road travel");
            Assert.True(maxUphillRoadSpeed < flatNpcRoadSpeed - 0.8f,
                $"NPC uphill road speed {maxUphillRoadSpeed:F2} should be clearly below flat {flatNpcRoadSpeed:F2}");
            Assert.True(maxDownhillRoadSpeed > flatNpcRoadSpeed + 0.1f,
                $"NPC downhill road speed {maxDownhillRoadSpeed:F2} should exceed flat {flatNpcRoadSpeed:F2}");
            Assert.True(maxDownhillRoadSpeed <= flatNpcRoadSpeed * VehicleSlopePhysics.MailTruckProfile.MaxDownhillScale + 0.05f,
                $"NPC downhill road speed {maxDownhillRoadSpeed:F2} exceeded cap");
        }

        [Fact]
        public void NpcDriver_DoesNotCrossCliff_AndKeepsHeightConsistent()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, MapId = WorldGenerator.SmallIsland, Raids = false });
            var host = world.AddPlayer("host")!;
            world.SetPlaytest(host, PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            world.Economy.AddLoot(5000);
            Assert.True(world.Grant(Db.ShopItem("bp_truck"), host.Id));

            var map = world.Map;
            int dtx = -1, dtz = -1;
            for (int z = 8; z < map.Rows - 10 && dtx < 0; z++)
                for (int x = 8; x < map.Cols / 2 - 4 && dtx < 0; x++)
                {
                    bool ok = true;
                    for (int dz = 0; dz < 3 && ok; dz++)
                        for (int dx = 0; dx < 3 && ok; dx++)
                            if (CheckTile(map, world.Constructs, x + dx, z + dz) != OpResult.Ok) ok = false;
                    if (ok) { dtx = x; dtz = z; }
                }
            Assert.True(dtx > 0);

            var depot = world.PutUp(Db.Building("vehicle_depot"), dtx, dtz, 0);
            SimWorld.Bay(depot, out float bayX, out float bayZ, out float bayH);
            var truck = world.AddVehicleAt(Truck, bayX, bayZ, bayH, host.Id);

            // Pick a house far east and erect a sheer 4.0 m north-south cliff wall between depot and house!
            var eastHouse = map.Houses.OrderByDescending(h => h.MailboxX).First();
            int cliffCornerX = Math.Clamp((int)MathF.Floor((bayX + eastHouse.MailboxX) * 0.5f / SimConstants.TileSize), dtx + 5, map.Cols - 4);
            float cliffFootX = cliffCornerX * SimConstants.TileSize;
            Assert.True(eastHouse.MailboxX > cliffFootX + 4f);

            map.SetCornerHeightsCm(ColumnProfile(map.Cols, map.Rows, cx => cx <= cliffCornerX ? 0 : 400));
            Assert.True(map.IsCliff(cliffCornerX, dtz));

            SimDriver.Teleport(host, bayX, bayZ + 2f);
            SimDriver.StepTicks(world, 12);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Configure(0, dtx + 1, dtz + 1, SimRequest.ConfigureSet, 0, 0, new MailFilter(FilterKind.Address, eastHouse.Id).Encode())));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Configure(0, dtx + 1, dtz + 1, SimRequest.ConfigureHire)));
            Assert.True(world.Give(truck.Cargo, ItemStack.OfMail(TestContent.Mail("letter", eastHouse.Address, 995200, 2))));

            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            SimDriver.RunUntil(world, () => world.Run.Phase == RunPhase.Delivery, 5);

            var driver = world.DriverAt(depot)!;
            SimDriver.RunUntil(world, () => driver.State == DriverState.Out, 8);
            Assert.Equal(DriverState.Out, driver.State);

            // Step 15 seconds: truck approaches the cliff along the road, MUST stop before the cliff and NEVER cross it.
            for (int t = 0; t < 15 * Tps; t++)
            {
                world.Step();
                Assert.True(truck.X <= cliffFootX, $"NPC truck crossed cliff at tick {t}: x={truck.X:F2} > cliffFoot={cliffFootX:F2}");
                int tx = (int)MathF.Floor(truck.X / SimConstants.TileSize);
                int tz = (int)MathF.Floor(truck.Z / SimConstants.TileSize);
                Assert.False(map.IsCliff(tx, tz), $"NPC truck entered cliff tile ({tx},{tz}) at tick {t}");
                Assert.Equal(VehicleSlopePhysics.GroundY(map, world.Constructs, Truck, truck.X, truck.Z), truck.Y, 4);
                Assert.Equal(0f, truck.Y, 3);
            }
            Assert.Equal(0, driver.Delivered);
        }

        // -----------------------------------------------------------------------------------------
        // 5. Water vehicles unaffected by underwater terrain slopes / cliffs
        // -----------------------------------------------------------------------------------------

        [Theory]
        [InlineData("rowboat", 3.0f)]
        [InlineData("motorboat", 9.0f)]
        public void WaterVehicles_AreUnaffectedByUnderwaterTerrainSlopesAndCliffs(string boatId, float expectedSpeed)
        {
            var boat = Db.Vehicle(boatId);
            Assert.True(boat.OnWater);

            // Water basin with extreme synthetic underwater relief (steep 50% slope + 4.0 m cliff underwater!)
            // plus a raised shore row along z = 0..1 (height 1.2 m) for dismount testing.
            var corners = ColumnProfile(20, 12, cx => cx <= 6 ? cx * 100 : 1000);
            var map = MakeMap(20, 12, TileType.DeepWater, corners);
            for (int tx = 0; tx < 20; tx++)
            {
                map.Tiles[0 * map.Cols + tx] = TileType.Beach;
                map.Tiles[1 * map.Cols + tx] = TileType.Beach;
            }
            Assert.True(map.IsCliff(6, 6), "synthetic underwater cliff must exist for this test");

            var c = Consts;
            var s = MountedState(map, boat, 6.0f, TileCentre(6), headX: 1f, headZ: 0f);
            Assert.Equal(0f, s.Y);
            Assert.Equal(0f, VehicleSlopePhysics.ForwardGrade(map, null, boat, s.X, s.Z, 1f, 0f));
            Assert.Equal(1f, VehicleSlopePhysics.GradeSpeedMultiplier(boat, 0.9f));

            // Row/motor straight east across steep underwater slope AND underwater cliff (x = 12..14): exact WaterSpeed, Y locked at 0!
            for (int t = 0; t < 5 * Tps; t++)
            {
                PlayerMovement.Step(ref s, Input(1f, 0f), map, 1f, c);
                Assert.True(s.Riding);
                Assert.Equal(0f, s.Y);
            }
            Assert.Equal(expectedSpeed, s.RideSpeed, 2);
            Assert.True(s.X > 16.0f, $"{boatId} was blocked by underwater cliff at x={s.X:F2}");

            // Steer north toward the raised shore (z = 4.0 m) and dismount: player lands cleanly at shore HeightAt!
            s.X = 8.0f;
            s.Z = 4.6f;
            s.RideSpeed = 0f;
            PlayerMovement.Step(ref s, Input(0f, 0f, InputButtons.Jump), map, 1f, c);
            Assert.False(s.Riding);
            Assert.True(s.Grounded);
            Assert.True(s.Z < 4.0f, $"expected dismount onto shore, z={s.Z:F2}");
            Assert.Equal(map.HeightAt(s.X, s.Z), s.Y, 4);
            Assert.True(s.Y > 1.0f, $"expected raised shore height, y={s.Y:F2}");
        }
    }
}
