using System;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// V-08 Client &amp; Net tests: sloped belt item render Y interpolation, tilted pipe capsule Y &amp; pitch,
    /// stretched belt leg &amp; pipe stand geometry (with flat-map parity), splitter/merger pad skirts,
    /// and client/server loopback parity for sloped belts, pipes, and pad heights.
    /// </summary>
    public class SlopedBeltPipeRenderTests
    {
        private static ContentDb Db => Shared.Content;

        private static WorldMap MakeOpenMap(int cols, int rows, short[]? corners = null)
        {
            var tiles = new TileType[cols * rows];
            Array.Fill(tiles, TileType.Grass);
            var map = new WorldMap
            {
                Id = $"v08_render_{cols}x{rows}",
                Name = "V08 Render Test",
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

        // -----------------------------------------------------------------------------------------
        // 1. Belt item render Y interpolation on slopes (and flat parity)
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void BeltItemRender_InterpolatesYSmoothlyAlongSlopedDeck_AndMatchesFlatMaps()
        {
            // 50 cm/tile slope rising along +X from base 200 cm.
            var map = MakeOpenMap(12, 8, UniformSlopeX(12, 8, 50, baseCm: 200));
            var world = new ClientWorld(Db, map);
            var beltDef = Db.Building("belt_mk1");
            for (int x = 2; x <= 6; x++) world.Constructs.Add(beltDef, x, 4, 0, beltDef.Hp, 0);
            world.Belts.Compile();

            var seg = Assert.Single(world.Belts.Segments);
            var mail = TestMail.Letter(Db, new AddressId(1, 1, 1), 710001, 1);
            world.Belts.Add(seg, new BeltItem { Mail = mail, Pos = 0.4f, Lane = BeltNetwork.LaneLeft, Length = 0.5f });

            var poses = new BeltItemPose[1];
            var scratch = new float[1];
            float prevY = float.NegativeInfinity;
            float maxDelta = 0f;
            for (int step = 0; step < 30; step++)
            {
                float pos = 0.4f + step * 0.25f;
                seg.Items[0] = new BeltItem { Mail = mail, Pos = pos, Lane = BeltNetwork.LaneLeft, Length = 0.5f };
                Assert.Equal(1, BeltItemRender.ComputePoses(world, seg, 0f, poses, scratch));
                float y = poses[0].Y;
                float expected = world.Belts.DeckSurfaceYAt(seg, MathF.Max(0f, pos - 0.25f), BeltNetwork.LaneLeft);
                Assert.Equal(expected, y, 5);
                if (step > 0)
                {
                    Assert.True(y > prevY, $"expected monotonically rising item Y at step {step}: {prevY:0.000} -> {y:0.000}");
                    maxDelta = MathF.Max(maxDelta, y - prevY);
                }
                prevY = y;
            }
            // Over 7.25 m at 0.25 m/m grade, total climb ~1.81 m and each 0.25 m step rises smoothly (~0.0625 m).
            Assert.True(maxDelta < 0.08f, $"item Y jumped {maxDelta:0.000} m instead of interpolating smoothly");

            // Flat map parity: item Y equals exact BeltNetwork.SurfaceHeight (0.36 m).
            var flat = MakeOpenMap(10, 8);
            var flatWorld = new ClientWorld(Db, flat);
            flatWorld.Constructs.Add(beltDef, 2, 4, 0, beltDef.Hp, 0);
            flatWorld.Constructs.Add(beltDef, 3, 4, 0, beltDef.Hp, 0);
            flatWorld.Belts.Compile();
            var flatSeg = Assert.Single(flatWorld.Belts.Segments);
            flatWorld.Belts.Add(flatSeg, new BeltItem { Mail = mail, Pos = 1.5f, Lane = BeltNetwork.LaneLeft, Length = 0.5f });
            Assert.Equal(1, BeltItemRender.ComputePoses(flatWorld, flatSeg, 0f, poses, scratch));
            Assert.Equal(BeltNetwork.SurfaceHeight, poses[0].Y, 5);
        }

        // -----------------------------------------------------------------------------------------
        // 2. Pipe capsule Y and pitch interpolation along tilted tubes
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void PipeCapsulePose_InterpolatesYAndPitchAlongTiltedTube_AndHidesUnderground()
        {
            // Steep non-cliff slope: 100 cm per 2 m tile (atan2(1.0, 2.0) ≈ 0.4636 rad).
            var map = MakeOpenMap(12, 8, UniformSlopeX(12, 8, 100, baseCm: 100));
            var field = new ConstructField(map);
            var pipes = new PipeNetwork(Db, map, field);

            var inlet = Db.Building("pipe_inlet");
            var pipe = Db.Building("pipe");
            var under = Db.Building("pipe_underground");
            var outlet = Db.Building("pipe_outlet");

            // Uphill east: (2,4) inlet -> (3,4) pipe -> (4,4) underground -> (5,4) pipe -> (6,4) outlet.
            field.Add(inlet, 2, 4, 0, inlet.Hp, 0);
            field.Add(pipe, 3, 4, 0, pipe.Hp, 0);
            field.Add(under, 4, 4, 0, under.Hp, 0);
            field.Add(pipe, 5, 4, 0, pipe.Hp, 0);
            field.Add(outlet, 6, 4, 0, outlet.Hp, 0);
            pipes.Compile();

            int T(int x) => 4 * map.Cols + x;
            var mail = TestMail.Letter(Db, new AddressId(1, 1, 1), 720001, 1);
            var cap = pipes.Send(mail, T(2), T(6))!;
            float expectedPitch = MathF.Atan2(1.0f, SimConstants.TileSize);

            var pStart = SlopedLogisticsGeometry.ComputePipeCapsulePose(map, field, pipes, cap, ahead: 0f);
            var pMid = SlopedLogisticsGeometry.ComputePipeCapsulePose(map, field, pipes, cap, ahead: 1.0f);
            var pNext = SlopedLogisticsGeometry.ComputePipeCapsulePose(map, field, pipes, cap, ahead: 2.0f);
            var pUnder = SlopedLogisticsGeometry.ComputePipeCapsulePose(map, field, pipes, cap, ahead: 4.0f);

            Assert.False(pStart.Hidden);
            Assert.False(pMid.Hidden);
            Assert.True(pUnder.Hidden);
            Assert.Equal(ConstructHeight.PipeAxisYAt(map, 2, 4), pStart.Y, 4);
            Assert.Equal(0.5f * (ConstructHeight.PipeAxisYAt(map, 2, 4) + ConstructHeight.PipeAxisYAt(map, 3, 4)), pMid.Y, 4);
            Assert.Equal(ConstructHeight.PipeAxisYAt(map, 3, 4), pNext.Y, 4);
            Assert.Equal(expectedPitch, pMid.Pitch, 4);
            Assert.Equal(0, pMid.Dir);

            // Downhill west: negative pitch matching -expectedPitch!
            field.Add(inlet, 6, 6, 2, inlet.Hp, 0);
            field.Add(pipe, 5, 6, 2, pipe.Hp, 0);
            field.Add(outlet, 4, 6, 2, outlet.Hp, 0);
            pipes.Compile();
            var downCap = pipes.Send(TestMail.Letter(Db, new AddressId(1, 1, 1), 720002, 1), 6 * map.Cols + 6, 6 * map.Cols + 4)!;
            var pDown = SlopedLogisticsGeometry.ComputePipeCapsulePose(map, field, pipes, downCap, ahead: 1.0f);
            Assert.Equal(2, pDown.Dir);
            Assert.Equal(-expectedPitch, pDown.Pitch, 4);
            Assert.Equal(0.5f * (ConstructHeight.PipeAxisYAt(map, 6, 6) + ConstructHeight.PipeAxisYAt(map, 5, 6)), pDown.Y, 4);
        }

        // -----------------------------------------------------------------------------------------
        // 3. Belt leg & pipe stand stretch geometry + splitter/merger pad skirt + flat parity
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void BeltLegsSplitterPadsAndPipeStands_StretchBelowGroundOnSlopes_AndStayUnchangedOnFlatMaps()
        {
            var sloped = MakeOpenMap(14, 10, UniformSlopeX(14, 10, 60, baseCm: 150));
            var field = new ConstructField(sloped);
            var beltDef = Db.Building("belt_mk1");
            var elevDef = Db.Building("belt_mk1_elevated");
            var rampDef = Db.Building("belt_mk1_ramp");
            var splitDef = Db.Building("splitter");
            var pipeDef = Db.Building("pipe");

            var b0 = field.Add(beltDef, 2, 4, 0, beltDef.Hp, 0);
            var b1 = field.Add(beltDef, 3, 4, 0, beltDef.Hp, 0);
            var sp = field.Add(splitDef, 4, 4, 0, splitDef.Hp, 0);
            var ramp = field.Add(rampDef, 5, 4, 0, rampDef.Hp, 0);
            var elev = field.Add(elevDef, 7, 4, 0, elevDef.Hp, 0);
            var p0 = field.Add(pipeDef, 3, 6, 0, pipeDef.Hp, 0);
            var p1 = field.Add(pipeDef, 4, 6, 0, pipeDef.Hp, 0);

            Span<VerticalSupportSpec> legs = stackalloc VerticalSupportSpec[8];

            // Ground sloped belt legs reach below WorldMap.HeightAt(legX, legZ).
            int bCount = SlopedLogisticsGeometry.ComputeBeltLegs(sloped, field, b1, 0, legs);
            Assert.Equal(4, bCount);
            for (int i = 0; i < bCount; i++)
            {
                float ground = sloped.HeightAt(legs[i].X, legs[i].Z);
                Assert.True(legs[i].BottomY <= ground - 0.05f + 1e-5f,
                    $"belt leg {i} bottom {legs[i].BottomY:F3} did not bury below ground {ground:F3}");
                Assert.True(legs[i].TopY > ground, $"belt leg {i} top {legs[i].TopY:F3} <= ground {ground:F3}");
            }

            // Ramp and elevated belt posts reach below ground at every post position.
            int rCount = SlopedLogisticsGeometry.ComputeBeltLegs(sloped, field, ramp, 0, legs);
            Assert.True(rCount >= 4);
            for (int i = 0; i < rCount; i++)
                Assert.True(legs[i].BottomY <= sloped.HeightAt(legs[i].X, legs[i].Z) - 0.05f + 1e-5f);

            int eCount = SlopedLogisticsGeometry.ComputeBeltLegs(sloped, field, elev, 0, legs);
            Assert.Equal(2, eCount);
            for (int i = 0; i < eCount; i++)
                Assert.True(legs[i].BottomY <= sloped.HeightAt(legs[i].X, legs[i].Z) - 0.05f + 1e-5f);

            // Splitter on sloped tile emits a foundation pad skirt reaching >= 0.15 m below lowest corner.
            var pad = SlopedLogisticsGeometry.ComputeBeltPadSkirt(sloped, field, sp);
            Assert.True(pad.HasPad);
            Assert.True(pad.BottomY <= pad.MinGroundY - ConstructSeating.MinSkirtSink + 1e-5f);

            // Tilted pipe tubes meet seamlessly at the shared tile edge and pipe stand stretches below ground.
            Span<PipeTubeSpec> tubes0 = stackalloc PipeTubeSpec[4];
            Span<PipeTubeSpec> tubes1 = stackalloc PipeTubeSpec[4];
            Assert.Equal(2, SlopedLogisticsGeometry.ComputePipeTubes(sloped, field, PipeRole.Pipe, p0.Tx, p0.Tz, 0, tubes0));
            Assert.Equal(2, SlopedLogisticsGeometry.ComputePipeTubes(sloped, field, PipeRole.Pipe, p1.Tx, p1.Tz, 0, tubes1));
            // Forward half of p0 (dir 0) meets backward half of p1 (dir 2) at the exact same edge point!
            Assert.Equal(tubes0[0].EndX, tubes1[1].EndX, 4);
            Assert.Equal(tubes0[0].EndY, tubes1[1].EndY, 4);
            Assert.Equal(tubes0[0].EndZ, tubes1[1].EndZ, 4);
            Assert.True(tubes0[0].Pitch > 0.2f);

            var stand = SlopedLogisticsGeometry.ComputePipeStand(sloped, p0.Tx, p0.Tz);
            Assert.True(stand.IsStretched);
            Assert.True(stand.BottomY <= sloped.HeightAt(stand.X + 0.25f, stand.Z) - 0.05f + 1e-5f);

            // Flat map parity: unchanged bottom at y = 0, zero pad skirt, zero pipe pitch, unstretched stand.
            var flat = MakeOpenMap(10, 8);
            var flatField = new ConstructField(flat);
            var fb = flatField.Add(beltDef, 3, 4, 0, beltDef.Hp, 0);
            var fsp = flatField.Add(splitDef, 4, 4, 0, splitDef.Hp, 0);
            var fp = flatField.Add(pipeDef, 3, 6, 0, pipeDef.Hp, 0);

            int fbCount = SlopedLogisticsGeometry.ComputeBeltLegs(flat, flatField, fb, 0, legs);
            Assert.Equal(4, fbCount);
            for (int i = 0; i < fbCount; i++)
            {
                Assert.Equal(0f, legs[i].BottomY, 5);
                Assert.Equal(BeltNetwork.SurfaceHeight - 0.16f, legs[i].TopY, 5);
            }
            Assert.False(SlopedLogisticsGeometry.ComputeBeltPadSkirt(flat, flatField, fsp).HasPad);
            Assert.Equal(2, SlopedLogisticsGeometry.ComputePipeTubes(flat, flatField, PipeRole.Pipe, fp.Tx, fp.Tz, 0, tubes0));
            Assert.Equal(0f, tubes0[0].Pitch, 5);
            var flatStand = SlopedLogisticsGeometry.ComputePipeStand(flat, fp.Tx, fp.Tz);
            Assert.False(flatStand.IsStretched);
            Assert.Equal(0f, flatStand.BottomY, 5);
        }

        // -----------------------------------------------------------------------------------------
        // 4. Client/Server loopback parity for sloped belts, pipes, and pad heights
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void ClientServerLoopback_AgreesOnSlopedBeltsPipesAndPadHeights()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Db, new SimSettings { Seed = 7, MapId = WorldGenerator.SmallIsland, Raids = false }, hub);
            var client = new ClientRuntime(Db, hub.CreateClient(), "Host", PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 3);
            void Run(int ticks) { for (int i = 0; i < ticks; i++) { client.Tick(); server.Tick(); } }

            Run(10);
            Assert.NotEqual(0u, client.PressGo());
            Run(10);

            var sim = server.World;
            var cw = client.World!;
            Assert.NotNull(sim.Map.Relief);
            Assert.NotNull(cw.Map.Relief);

            // Find an open 6x5 land patch on the generated island and give it a deterministic sloped relief.
            int bx = -1, bz = -1;
            for (int z = 6; z < sim.Map.Rows - 8 && bx < 0; z++)
                for (int x = 6; x < sim.Map.Cols - 10 && bx < 0; x++)
                {
                    bool open = true;
                    for (int dz = 0; dz < 5 && open; dz++)
                        for (int dx = 0; dx < 6 && open; dx++)
                            if (CheckTile(sim.Map, sim.Constructs, x + dx, z + dz) != OpResult.Ok) open = false;
                    if (open) { bx = x; bz = z; }
                }
            Assert.True(bx >= 0);

            // Apply the exact same deterministic sloped corner heights on both server and client maps (matching Welcome seed).
            var corners = UniformSlopeX(sim.Map.Cols, sim.Map.Rows, 45, baseCm: 150);
            sim.Map.SetCornerHeightsCm(corners);
            cw.Map.SetCornerHeightsCm(corners);

            // Build a sloped belt line, a sloped pipe line, and a 3x3 Vehicle Depot on the hillside.
            var beltDef = Db.Building("belt_mk1");
            var inletDef = Db.Building("pipe_inlet");
            var pipeDef = Db.Building("pipe");
            var outletDef = Db.Building("pipe_outlet");
            var chestDef = Db.Building("chest");
            var vdepotDef = Db.Building("vehicle_depot");

            for (int dx = 0; dx < 4; dx++) sim.PutUp(beltDef, bx + dx, bz, 0);
            sim.PutUp(inletDef, bx, bz + 1, 0);
            sim.PutUp(pipeDef, bx + 1, bz + 1, 0);
            sim.PutUp(pipeDef, bx + 2, bz + 1, 0);
            sim.PutUp(outletDef, bx + 3, bz + 1, 0);
            var chest = sim.PutUp(chestDef, bx + 4, bz + 1, 0);
            var vdepot = sim.PutUp(vdepotDef, bx, bz + 2, 0);
            Run(12);

            // Server and Client agree to the centimetre on every pad height and segment topology!
            var clientVDepot = cw.Constructs.At(bx, bz + 2)!;
            Assert.Equal(SimWorld.BayHeightCm(sim.Map, vdepot), ConstructSeating.ConstructBaseCm(cw.Map, clientVDepot));
            Assert.Equal(sim.Belts.Segments.Select(s => s.Head), cw.Belts.Segments.Select(s => s.Head));
            Assert.Equal(4, cw.Belts.SegmentAt(bx, bz)!.Tiles.Count);
            Assert.True(cw.Pipes.Joined((bz + 1) * cw.Map.Cols + bx, 0));
            Assert.True(cw.Pipes.Joined((bz + 1) * cw.Map.Cols + bx + 1, 0));

            // Run live mail on both the sloped belt and sloped pipe and check 0 mismatches!
            var dest = sim.Map.Destinations[0];
            Assert.True(sim.PutOnBelt(sim.Belts.SegmentAt(bx, bz)!, TestMail.Letter(Db, dest.Address, 730001, 3)));
            var cap = sim.Pipes.Send(TestMail.Letter(Db, dest.Address, 730002, 3), (bz + 1) * sim.Map.Cols + bx, (bz + 1) * sim.Map.Cols + bx + 3);
            Assert.NotNull(cap);
            Run(75);
            Assert.Equal(0, cw.BeltMismatches);
            Assert.Equal(0, cw.PipeMismatches);
            Assert.Single(cw.Belts.SegmentAt(bx, bz)!.Items);
            Assert.Equal(1, cw.Belts.ItemCount);
        }
    }
}
