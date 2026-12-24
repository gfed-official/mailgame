using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.Vehicles;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// V-11 Net &amp; orientation tests:
    /// 1) Real ServerRuntime + ClientRuntime over LoopbackHub driving bike and mail truck uphill,
    ///    downhill, and sliding against over-grade slopes/cliffs on relief maps with zero
    ///    reconciliation corrections (<c>PredictionErrorMax == 0</c>) and bit-identical pose every tick.
    /// 2) Pure-C# <see cref="VehicleOrientation"/> unit tests: flat -> (0,0), uphill -> nose-up pitch,
    ///    downhill -> nose-down pitch, cross-slope -> roll (verifying exact rotated Up matches
    ///    <see cref="WorldMap.NormalAt"/>), depot pad seating preservation, smoothing convergence, and
    ///    boats staying level (0, 0) at BasinLevel even over steep underwater relief.
    /// </summary>
    public class VehicleSlopeNetTests
    {
        private static ContentDb Db => Shared.Content;
        private static VehicleDef Bike => Db.Vehicle("bike");
        private static VehicleDef Truck => Db.Vehicle("mail_truck");
        private static VehicleDef Rowboat => Db.Vehicle("rowboat");
        private static VehicleDef Motorboat => Db.Vehicle("motorboat");

        private sealed class LoopbackVehicleSession
        {
            public readonly LoopbackHub Hub = new LoopbackHub();
            public readonly ContentDb Content = Shared.Content;
            public readonly ServerRuntime Server;
            public readonly ClientRuntime Client;

            public SimWorld Sim => Server.World;
            public ClientWorld ClientWorld => Client.World!;
            public Player Truth => Sim.GetPlayer(ClientWorld.LocalId)!;

            public LoopbackVehicleSession(uint seed = 7, bool quickStart = false)
            {
                Server = new ServerRuntime(Content, new SimSettings { Seed = seed, MapId = WorldGenerator.SmallIsland, Raids = false, QuickStart = quickStart }, Hub);
                Client = new ClientRuntime(Content, Hub.CreateClient(), "Ada", PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 2);
                Run(10);
                Assert.Equal(ClientState.Joined, Client.State);
                Assert.True(ClientWorld.HasLocal);
                if (!quickStart)
                {
                    Assert.NotEqual(0u, Client.PressGo());
                    Run(10);
                    Assert.Equal(RunPhase.Prep, Sim.Run.Phase);
                }
            }

            public void Run(int ticks, bool assertParityEveryTick = false)
            {
                for (int i = 0; i < ticks; i++)
                {
                    Client.Tick();
                    Server.Tick();
                    if (assertParityEveryTick)
                    {
                        var sv = Truth.Move;
                        var cl = ClientWorld.Local;
                        Assert.Equal(sv.X, cl.X, 4);
                        Assert.Equal(sv.Y, cl.Y, 4);
                        Assert.Equal(sv.Z, cl.Z, 4);
                        Assert.Equal(sv.Ride, cl.Ride);
                        Assert.Equal(sv.RideSpeed, cl.RideSpeed, 4);
                        Assert.Equal(sv.HeadX, cl.HeadX, 4);
                        Assert.Equal(sv.HeadZ, cl.HeadZ, 4);
                        Assert.Equal(sv.Grounded, cl.Grounded);
                    }
                }
            }

            public Vehicle MountOnRelief(short[] corners, VehicleDef def, float x, float z, float heading)
            {
                Client.Input.MoveX = 0f;
                Client.Input.MoveZ = 0f;
                Client.Input.Buttons = InputButtons.None;
                Client.Input.Tapped = InputButtons.None;
                Client.Tick();

                Sim.Map.SetCornerHeightsCm(corners);
                ClientWorld.Map.SetCornerHeightsCm(corners);

                var v = Sim.AddVehicleAt(def, x, z, heading, Truth.Id);
                var p = Truth;
                p.Move.X = x;
                p.Move.Z = z;
                p.Move.Y = VehicleSlopePhysics.GroundY(Sim.Map, Sim.Constructs, def, x, z);
                p.Move.VelY = 0f;
                p.Move.Grounded = true;
                ClientWorld.Local = p.Move;
                Server.Tick();
                Run(6, assertParityEveryTick: true);

                Assert.NotEqual(0u, Client.Mount(v.Id));
                // Allow 1-tick server MountOp + snapshot roundtrip before per-tick driving parity checks.
                Run(6, assertParityEveryTick: false);
                Assert.True(Truth.Move.Riding);
                Assert.True(ClientWorld.Local.Riding);
                Run(2, assertParityEveryTick: true);
                Assert.Equal(0.0, Client.PredictionErrorMax);
                return v;
            }

            public (int X, int Z, int Len) FindStraightHorizontalStreet(int minLen)
            {
                var map = Sim.Map;
                (int X, int Z, int Len) best = (-1, -1, 0);
                for (int z = 4; z < map.Rows - 5; z++)
                {
                    int x = 4;
                    while (x < map.Cols - 4)
                    {
                        if (map.GetTile(x, z) != TileType.Street || map.GetTile(x, z + 1) != TileType.Street) { x++; continue; }
                        int x0 = x;
                        while (x < map.Cols - 4 && map.GetTile(x, z) == TileType.Street && map.GetTile(x, z + 1) == TileType.Street) x++;
                        if (x - x0 > best.Len) best = (x0, z, x - x0);
                    }
                }
                if (best.Len < minLen) throw new InvalidOperationException($"no horizontal street of length >= {minLen} found (best {best.Len})");
                return best;
            }
        }

        // -----------------------------------------------------------------------------------------
        // 1. Client/server loopback prediction parity driving uphill, downhill, sliding & dismounting
        // -----------------------------------------------------------------------------------------

        [Theory]
        [InlineData("bike")]
        [InlineData("mail_truck")]
        public void ClientPrediction_DrivingUphillDownhillAndAgainstCliff_MatchesServerWithZeroCorrections(string vehicleId)
        {
            var s = new LoopbackVehicleSession(seed: 7);
            var def = s.Content.Vehicle(vehicleId);
            var (bx, bz, _) = s.FindStraightHorizontalStreet(12);
            var map = s.Sim.Map;

            // Synthetic relief course across 12 straight prop-free street tiles along X:
            //   cx <= bx+2  : 0 cm (flat launch)
            //   bx+2..bx+5  : +36 cm/tile (18% uphill ramp — climbable by both bike and mail truck)
            //   bx+5..bx+7  : 108 cm (flat plateau)
            //   bx+7..bx+9  : -36 cm/tile (18% downhill descent back to 36 cm)
            //   bx+9..bx+10 : 36 cm (flat basin)
            //   cx >= bx+11 : 436 cm (63° cliff wall — blocks both bike and mail truck!)
            var corners = new short[map.CornerCols * map.CornerRows];
            for (int cz = 0; cz < map.CornerRows; cz++)
            {
                for (int cx = 0; cx < map.CornerCols; cx++)
                {
                    int h = cx <= bx + 2 ? 0
                        : cx <= bx + 5 ? (cx - (bx + 2)) * 36
                        : cx <= bx + 7 ? 108
                        : cx <= bx + 9 ? 108 - (cx - (bx + 7)) * 36
                        : cx <= bx + 10 ? 36
                        : 436;
                    corners[cz * map.CornerCols + cx] = (short)h;
                }
            }

            float startX = TileCentre(bx + 1);
            float startZ = (bz + 0.5f) * SimConstants.TileSize;
            var vehicle = s.MountOnRelief(corners, def, startX, startZ, -MathF.PI * 0.5f);

            // 1. Drive east uphill onto the 1.08 m plateau and down the 18% descent toward the cliff!
            s.Client.Input.MoveX = 1f;
            s.Client.Input.MoveZ = 0f;
            float peakY = 0f;
            for (int t = 0; t < 110; t++)
            {
                s.Run(1, assertParityEveryTick: true);
                peakY = MathF.Max(peakY, s.Truth.Move.Y);
            }
            Assert.True(peakY >= 1.04f, $"{vehicleId}: expected to crest 1.08 m plateau, peakY={peakY:F2}");
            float cliffFootX = (bx + 10) * SimConstants.TileSize;
            Assert.True(s.Truth.Move.X <= cliffFootX - def.BodyOffset - def.Radius + 0.05f,
                $"{vehicleId}: penetrated cliff at x={s.Truth.Move.X:F2} (cliff foot {cliffFootX:F2})");

            // 2. Push diagonally northeast (+X, +Z) along the cliff face across the 4 m street: slides cleanly with zero prediction error!
            float zBefore = s.Truth.Move.Z;
            s.Client.Input.MoveX = 0.7f;
            s.Client.Input.MoveZ = 0.7f;
            s.Run(20, assertParityEveryTick: true);
            Assert.True(s.Truth.Move.Z > zBefore + 0.6f, $"{vehicleId}: expected contour slide along cliff, dz={s.Truth.Move.Z - zBefore:F2}");

            // 3. Turn west and climb back up the 18% slope, then coast and dismount on the slope.
            s.Client.Input.MoveX = -1f;
            s.Client.Input.MoveZ = 0f;
            s.Run(45, assertParityEveryTick: true);
            s.Client.Input.MoveX = 0f;
            s.Run(20, assertParityEveryTick: true);
            s.Client.Input.Tapped = InputButtons.Jump;
            s.Run(10, assertParityEveryTick: true);
            Assert.False(s.Truth.Move.Riding);
            Assert.False(s.ClientWorld.Local.Riding);
            Assert.Equal(map.HeightAt(s.Truth.Move.X, s.Truth.Move.Z), s.Truth.Move.Y, 4);
            Assert.Equal(map.HeightAt(vehicle.X, vehicle.Z), vehicle.Y, 4);

            // Zero reconciliation corrections across the entire ride + slide + dismount!
            Assert.True(s.Client.PredictionErrorMax < 1e-4,
                $"{vehicleId}: expected zero reconciliation corrections, saw max error {s.Client.PredictionErrorMax}");
        }

        [Fact]
        public void ClientPrediction_DrivingOnRealSmallIslandSlopedRoads_HasZeroCorrections()
        {
            var s = new LoopbackVehicleSession(seed: 13, quickStart: true);
            var map = s.Sim.Map;
            Assert.NotNull(map.Relief);
            Assert.Equal(map.MapHash, s.ClientWorld.Map.MapHash);

            // Find a clearly sloped straight 2-tile-wide street stretch on SmallIsland seed 13.
            (int X, int Y, int Len, bool AlongX, int DropCm) best = (0, 0, 0, true, 0);
            for (int y = 0; y < map.Rows - 1; y++)
            {
                int x = 0;
                while (x < map.Cols)
                {
                    if (map.GetTile(x, y) != TileType.Street || map.GetTile(x, y + 1) != TileType.Street) { x++; continue; }
                    int x0 = x;
                    while (x < map.Cols && map.GetTile(x, y) == TileType.Street && map.GetTile(x, y + 1) == TileType.Street) x++;
                    int len = x - x0;
                    if (len >= 10)
                    {
                        int drop = Math.Abs(map.HeightCmAt((x - 1) * 2f, (y + 1) * 2f) - map.HeightCmAt((x0 + 1) * 2f, (y + 1) * 2f));
                        if (drop > best.DropCm) best = (x0, y, len, true, drop);
                    }
                }
            }
            for (int x = 0; x < map.Cols - 1; x++)
            {
                int y = 0;
                while (y < map.Rows)
                {
                    if (map.GetTile(x, y) != TileType.Street || map.GetTile(x + 1, y) != TileType.Street) { y++; continue; }
                    int y0 = y;
                    while (y < map.Rows && map.GetTile(x, y) == TileType.Street && map.GetTile(x + 1, y) == TileType.Street) y++;
                    int len = y - y0;
                    if (len >= 10)
                    {
                        int drop = Math.Abs(map.HeightCmAt((x + 1) * 2f, (y - 1) * 2f) - map.HeightCmAt((x + 1) * 2f, (y0 + 1) * 2f));
                        if (drop > best.DropCm) best = (x, y0, len, false, drop);
                    }
                }
            }
            Assert.True(best.Len >= 10 && best.DropCm >= 30, $"seed 13 expected a clearly sloped straight street, got len={best.Len}, drop={best.DropCm}cm");

            float sx = (best.X + 1) * 2f;
            float sz = (best.Y + 1) * 2f;
            float heading = best.AlongX ? -MathF.PI * 0.5f : MathF.PI;
            var truck = s.Sim.AddVehicleAt(Truck, sx, sz, heading, s.Truth.Id);

            // Teleport & sync cleanly before mounting so no artificial teleport error appears in PredictionErrorMax.
            s.Client.Tick();
            s.Truth.Move.X = sx;
            s.Truth.Move.Z = sz;
            s.Truth.Move.Y = map.HeightAt(sx, sz);
            s.Truth.Move.VelY = 0f;
            s.Truth.Move.Grounded = true;
            s.ClientWorld.Local = s.Truth.Move;
            s.Server.Tick();
            s.Run(6, assertParityEveryTick: true);

            Assert.NotEqual(0u, s.Client.Mount(truck.Id));
            s.Run(6, assertParityEveryTick: false);
            Assert.True(s.Truth.Move.Riding);
            Assert.True(s.ClientWorld.Local.Riding);
            s.Run(2, assertParityEveryTick: true);

            // Drive forward then reverse back along the real sloped street.
            float ax = best.AlongX ? 1f : 0f, az = best.AlongX ? 0f : 1f;
            s.Client.Input.MoveX = ax;
            s.Client.Input.MoveZ = az;
            float minY = s.Truth.Move.Y, maxY = s.Truth.Move.Y;
            int legTicks = Math.Min(75, Math.Max(40, (best.Len - 3) * 4));
            for (int t = 0; t < legTicks; t++)
            {
                s.Run(1, assertParityEveryTick: true);
                minY = MathF.Min(minY, s.Truth.Move.Y);
                maxY = MathF.Max(maxY, s.Truth.Move.Y);
            }
            s.Client.Input.MoveX = -ax;
            s.Client.Input.MoveZ = -az;
            s.Run(legTicks, assertParityEveryTick: true);
            s.Client.Input.MoveX = 0f;
            s.Client.Input.MoveZ = 0f;
            s.Run(15, assertParityEveryTick: true);

            Assert.True(maxY - minY >= 0.25f, $"expected noticeable elevation change on seed 13 sloped road, span={maxY - minY:F2}m");
            Assert.True(s.Client.PredictionErrorMax < 1e-4, $"prediction error on SmallIsland sloped road: {s.Client.PredictionErrorMax}");
        }

        // -----------------------------------------------------------------------------------------
        // 2. Pure-C# VehicleOrientation pitch/roll, depot seating, smoothing, and boat level tests
        // -----------------------------------------------------------------------------------------

        private static WorldMap MakeOpenMap(int cols, int rows, short[]? corners = null)
        {
            var tiles = new TileType[cols * rows];
            Array.Fill(tiles, TileType.Street);
            var map = new WorldMap
            {
                Id = $"v11_orient_{cols}x{rows}",
                Name = "V11 Orientation Test",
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

        private static short[] PlaneCorners(int cols, int rows, int stepXCm, int stepZCm, int baseCm = 100)
        {
            int stride = cols + 1;
            var corners = new short[stride * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * stride + cx] = (short)(baseCm + cx * stepXCm + cz * stepZCm);
            return corners;
        }

        /// <summary>Applies Godot's YXZ Euler rotation Ry(yaw) * Rx(pitch) * Rz(roll) to local Up (0, 1, 0).</summary>
        private static (float X, float Y, float Z) RotatedUp(float yaw, float pitch, float roll)
        {
            // Rz(roll) * (0,1,0) = (-sin r, cos r, 0)
            float sr = MathF.Sin(roll), cr = MathF.Cos(roll);
            float sp = MathF.Sin(pitch), cp = MathF.Cos(pitch);
            float sy = MathF.Sin(yaw), cy = MathF.Cos(yaw);
            // Rx(pitch) * (-sr, cr, 0) = (-sr, cp*cr, sp*cr)
            float lx = -sr, ly = cp * cr, lz = sp * cr;
            // Ry(yaw) * (lx, ly, lz) = (cy*lx + sy*lz, ly, -sy*lx + cy*lz)
            return (cy * lx + sy * lz, ly, -sy * lx + cy * lz);
        }

        [Fact]
        public void VehicleOrientation_FlatTerrain_ReturnsZeroPitchAndRoll()
        {
            var flat = MakeOpenMap(10, 10);
            var zeroRelief = MakeOpenMap(10, 10, new short[11 * 11]);
            foreach (var map in new[] { flat, zeroRelief })
                foreach (var def in new[] { Bike, Truck })
                {
                    VehicleOrientation.ComputeTargetPose(map, null, def, 10f, 10f, 0.7f, out var tilt, out float groundY);
                    Assert.Equal(0f, tilt.Pitch);
                    Assert.Equal(0f, tilt.Roll);
                    Assert.Equal(0f, groundY);
                }
        }

        [Theory]
        [InlineData("bike")]
        [InlineData("mail_truck")]
        public void VehicleOrientation_UphillDownhillCrossSlopeAndDiagonal_AlignWithSurfaceNormal(string vehicleId)
        {
            var def = Db.Vehicle(vehicleId);
            // Plane rising east (+X) at 20% grade (40 cm per 2 m tile): normal tilts west (-X).
            var slopeEast = MakeOpenMap(12, 12, PlaneCorners(12, 12, stepXCm: 40, stepZCm: 0, baseCm: 100));
            float expectedAngle = MathF.Atan(0.20f);
            float cx = 12f, cz = 12f;

            // 1. Facing east (+X, yaw = -pi/2) -> UPHILL: nose-up pitch (+atan(0.20)), zero roll!
            var uphill = VehicleOrientation.ComputeTarget(slopeEast, null, def, cx, cz, -MathF.PI * 0.5f);
            Assert.Equal(expectedAngle, uphill.Pitch, 4);
            Assert.Equal(0f, uphill.Roll, 4);

            // 2. Facing west (-X, yaw = +pi/2) -> DOWNHILL: nose-down pitch (-atan(0.20)), zero roll!
            var downhill = VehicleOrientation.ComputeTarget(slopeEast, null, def, cx, cz, MathF.PI * 0.5f);
            Assert.Equal(-expectedAngle, downhill.Pitch, 4);
            Assert.Equal(0f, downhill.Roll, 4);

            // 3. Facing north (-Z, yaw = 0) -> ground rises to the RIGHT (+X): zero pitch, positive roll (+atan(0.20))!
            var rightHigh = VehicleOrientation.ComputeTarget(slopeEast, null, def, cx, cz, 0f);
            Assert.Equal(0f, rightHigh.Pitch, 4);
            Assert.Equal(expectedAngle, rightHigh.Roll, 4);

            // 4. Facing south (+Z, yaw = pi) -> ground rises to the LEFT (+X): zero pitch, negative roll (-atan(0.20))!
            var leftHigh = VehicleOrientation.ComputeTarget(slopeEast, null, def, cx, cz, MathF.PI);
            Assert.Equal(0f, leftHigh.Pitch, 4);
            Assert.Equal(-expectedAngle, leftHigh.Roll, 4);

            // 5. Combined compound slope (20% east + 15% south) at arbitrary heading:
            //    Godot YXZ rotated Up vector must match WorldMap.NormalAt exactly!
            var compound = MakeOpenMap(12, 12, PlaneCorners(12, 12, stepXCm: 40, stepZCm: 30, baseCm: 100));
            var (nx, ny, nz) = compound.NormalAt(cx, cz);
            foreach (float yaw in new[] { 0f, -0.65f, 1.15f, -2.3f, MathF.PI })
            {
                var tilt = VehicleOrientation.ComputeTarget(compound, null, def, cx, cz, yaw);
                var (ux, uy, uz) = RotatedUp(yaw, tilt.Pitch, tilt.Roll);
                Assert.Equal(nx, ux, 4);
                Assert.Equal(ny, uy, 4);
                Assert.Equal(nz, uz, 4);
                // Wheel-contact tilt also agrees with FromNormal on a planar slope.
                var fromNormal = VehicleOrientation.FromNormal(nx, ny, nz, yaw);
                Assert.Equal(fromNormal.Pitch, tilt.Pitch, 4);
                Assert.Equal(fromNormal.Roll, tilt.Roll, 4);
            }
        }

        [Fact]
        public void VehicleOrientation_DepotPadSeating_StaysLevelAtPadHeight()
        {
            // 15% sloped hillside with a 3x3 Vehicle Depot built on tiles (3..5, 3..5).
            var map = MakeOpenMap(12, 12, PlaneCorners(12, 12, stepXCm: 30, stepZCm: 10, baseCm: 100));
            var field = new ConstructField(map);
            var vdepotDef = Db.Building("vehicle_depot");
            var depot = field.Add(vdepotDef, 3, 3, 0, vdepotDef.Hp, 0);
            SimWorld.Bay(depot, out float bx, out float bz, out float heading);

            VehicleOrientation.ComputeTargetPose(map, field, Truck, bx, bz, heading, out var tilt, out float groundY);
            Assert.Equal(0f, tilt.Pitch);
            Assert.Equal(0f, tilt.Roll);
            Assert.Equal(ConstructHeight.ConstructBaseY(map, depot), groundY, 5);
        }

        [Fact]
        public void VehicleOrientation_Smoothing_ConvergesCleanlyAndIsRateLimited()
        {
            var current = VehicleTilt.Zero;
            var target = new VehicleTilt(0.32f, -0.24f);
            float dt = 1f / 60f;
            float maxPerFrame = VehicleOrientation.DefaultMaxRateRadPerSec * dt + 1e-5f;

            for (int frame = 0; frame < 60; frame++)
            {
                var next = VehicleOrientation.Smooth(current, target, dt);
                // Strictly bounded by rate limit and monotonic toward target.
                Assert.True(MathF.Abs(next.Pitch - current.Pitch) <= maxPerFrame);
                Assert.True(MathF.Abs(next.Roll - current.Roll) <= maxPerFrame);
                Assert.True(next.Pitch >= current.Pitch && next.Pitch <= target.Pitch);
                Assert.True(next.Roll <= current.Roll && next.Roll >= target.Roll);
                current = next;
            }
            Assert.Equal(target.Pitch, current.Pitch, 3);
            Assert.Equal(target.Roll, current.Roll, 3);

            // Returning to flat (0, 0) converges back to exact zero.
            for (int frame = 0; frame < 120; frame++)
                current = VehicleOrientation.Smooth(current, VehicleTilt.Zero, dt);
            Assert.Equal(0f, current.Pitch);
            Assert.Equal(0f, current.Roll);
        }

        [Theory]
        [InlineData("rowboat")]
        [InlineData("motorboat")]
        public void VehicleOrientation_Boats_StayLevelAtWaterDatum_EvenOverSteepUnderwaterTerrain(string boatId)
        {
            var boat = Db.Vehicle(boatId);
            Assert.True(boat.OnWater);
            // Extreme steep underwater terrain slope (60% X + 50% Z).
            var steepWater = MakeOpenMap(12, 12, PlaneCorners(12, 12, stepXCm: 120, stepZCm: 100, baseCm: -200));

            foreach (float yaw in new[] { 0f, 0.8f, -1.57f, MathF.PI })
            {
                VehicleOrientation.ComputeTargetPose(steepWater, null, boat, 12f, 12f, yaw, out var tilt, out float groundY);
                Assert.Equal(0f, tilt.Pitch);
                Assert.Equal(0f, tilt.Roll);
                Assert.Equal(0f, groundY);
            }
            // Boat rendering anchor in Client/BuildingSeating matches IslandView.BasinLevel (-0.45f) with zero tilt.
            Assert.Equal(-0.45f, BuildingSeating.DockBasinLevel);
        }
    }
}
