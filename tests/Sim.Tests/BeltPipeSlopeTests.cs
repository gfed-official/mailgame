using System;
using System.Linq;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// V-08 deterministic Sim tests: sloped belts (&lt;= 20° / 73 cm connect, &gt; 20° / cliff blocked,
    /// Belt Ramp bridges), player sloped belt-riding Y interpolation, splitter/merger level pads,
    /// sloped pipes (connect up to cliff limit, blocked across cliffs), height-aware logistics
    /// endpoints (inserter, pipe inlet/outlet, Address Sorter, Depot, Vehicle Depot bay), and
    /// flat-map parity.
    /// </summary>
    public class BeltPipeSlopeTests
    {
        private const int Tps = SimConstants.TickRate;
        private static ContentDb Db => TestContent.Db;
        private static BuildingDef Belt => Db.Building("belt_mk1");
        private static BuildingDef Ramp => Db.Building("belt_mk1_ramp");
        private static BuildingDef Elevated => Db.Building("belt_mk1_elevated");
        private static BuildingDef Splitter => Db.Building("splitter");
        private static BuildingDef Merger => Db.Building("merger");
        private static BuildingDef Pipe => Db.Building("pipe");
        private static BuildingDef PipeInlet => Db.Building("pipe_inlet");
        private static BuildingDef PipeOutlet => Db.Building("pipe_outlet");
        private static BuildingDef Inserter => Db.Building("inserter");
        private static BuildingDef Chest => Db.Building("chest");
        private static BuildingDef Depot => Db.Building("depot");
        private static BuildingDef Sorter => Db.Building("address_sorter_mk1");
        private static BuildingDef VehicleDepot => Db.Building("vehicle_depot");

        private uint _nextMail = 810000;

        private MailItem Letter(AddressId address) => TestContent.Mail("letter", address, _nextMail++, 1);

        private static WorldMap MakeOpenMap(int cols, int rows, short[]? corners = null)
        {
            var tiles = new TileType[cols * rows];
            Array.Fill(tiles, TileType.Grass);
            var map = new WorldMap
            {
                Id = $"v08_slope_{cols}x{rows}",
                Name = "V08 Slope Test",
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

        private static (SimWorld World, Player Host, int BaseX, int BaseZ) PrepWorldWithStrip(int width, int height)
        {
            // SmallIsland generates a fresh WorldMap per SimWorld so SetCornerHeightsCm never mutates cached TestContent maps.
            var world = new SimWorld(Db, new SimSettings { Seed = 7, MapId = WorldGenerator.SmallIsland, Raids = false });
            var host = world.AddPlayer("host")!;
            world.SetPlaytest(host, PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 3);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            var map = world.Map;
            for (int z = 2; z < map.Rows - height - 1; z++)
            {
                for (int x = 2; x < map.Cols - width - 1; x++)
                {
                    bool open = true;
                    for (int dz = 0; dz < height && open; dz++)
                        for (int dx = 0; dx < width && open; dx++)
                        {
                            int tx = x + dx, tz = z + dz;
                            if (map.IsSolid(tx, tz) || map.IsWater(tx, tz) || map.GetTile(tx, tz) == TileType.Street
                                || HoldsFixture(map, tx, tz) || world.Constructs.At(tx, tz) != null)
                                open = false;
                        }
                    if (open) return (world, host, x, z);
                }
            }
            throw new Xunit.Sdk.XunitException($"No open {width}x{height} strip found");
        }

        // -----------------------------------------------------------------------------------------
        // 1. Belts on slopes: <= 73 cm connect, > 73 cm / cliff blocked, Belt Ramp bridges
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void GroundBelts_ConnectAt73CmSlope_AndBlockAt74CmOrCliffStep()
        {
            // Exact 20° boundary: 73 cm/tile slope -> 4 belts merge into 1 segment and mail rides end-to-end.
            var okMap = MakeOpenMap(12, 8, UniformSlopeX(12, 8, BuildRules.BeltMaxSlopeCm, baseCm: 100));
            var okField = new ConstructField(okMap);
            var okBelts = new BeltNetwork(Db, okMap, okField);
            for (int x = 2; x <= 5; x++) okField.Add(Belt, x, 4, 0, Belt.Hp, 0);
            okBelts.Compile();
            var seg = Assert.Single(okBelts.Segments);
            Assert.Equal(4, seg.Tiles.Count);
            Assert.True(okBelts.TryInsert(seg, Letter(new AddressId(1, 1, 1)), out _));
            for (int t = 0; t < 5 * Tps; t++) okBelts.Step(SimConstants.TickDt, null, (uint)t);
            Assert.True(seg.Items[0].Pos >= seg.Length - 0.05f);

            // Just over 20° boundary: 74 cm/tile slope -> NO adjacent tiles connect (4 isolated 1-tile segments).
            var steepMap = MakeOpenMap(12, 8, UniformSlopeX(12, 8, BuildRules.BeltMaxSlopeCm + 1, baseCm: 100));
            var steepField = new ConstructField(steepMap);
            var steepBelts = new BeltNetwork(Db, steepMap, steepField);
            for (int x = 2; x <= 5; x++) steepField.Add(Belt, x, 4, 0, Belt.Hp, 0);
            steepBelts.Compile();
            Assert.Equal(4, steepBelts.Segments.Count);
            foreach (var s in steepBelts.Segments)
            {
                Assert.Single(s.Tiles);
                Assert.Equal(BeltEndKind.None, s.End);
                Assert.Null(s.Next);
            }

            // Sharp cliff step (160 cm step across x=5): ground belts before/after cliff do NOT connect.
            var cliffMap = MakeOpenMap(12, 8, ColumnProfile(12, 8, cx => cx <= 4 ? 0 : cx == 5 ? 160 : 320));
            var cliffField = new ConstructField(cliffMap);
            var cliffBelts = new BeltNetwork(Db, cliffMap, cliffField);
            for (int x = 3; x <= 6; x++) cliffField.Add(Belt, x, 4, 0, Belt.Hp, 0);
            cliffBelts.Compile();
            Assert.Equal(BeltEndKind.None, cliffBelts.SegmentAt(4, 4)!.End);
            Assert.Null(cliffBelts.SegmentAt(4, 4)!.Next);
        }

        [Fact]
        public void BeltRamp_BridgesSteepHeightStep_AndTerraceLevelJump_WithoutLiftingPlainGroundBelts()
        {
            // Case A: 2-tile steep ramp (0 -> 0 -> 100 -> 200 -> 200 cm):
            // Tile centres: x=2 (0), x=3 (0), x=4 (50), x=5 (150), x=6 (200).
            // Ground belts break across x=4 -> x=5 (delta = 100 cm > 73 cm).
            var stepMap = MakeOpenMap(12, 8, ColumnProfile(12, 8, cx => cx <= 4 ? 0 : cx == 5 ? 100 : 200));
            var fGround = new ConstructField(stepMap);
            var bGround = new BeltNetwork(Db, stepMap, fGround);
            for (int x = 3; x <= 6; x++) fGround.Add(Belt, x, 4, 0, Belt.Hp, 0);
            bGround.Compile();
            Assert.NotSame(bGround.SegmentAt(4, 4), bGround.SegmentAt(5, 4));
            Assert.Equal(BeltEndKind.None, bGround.SegmentAt(4, 4)!.End);

            // Replace x=4..5 with a Belt Ramp (up) and x=6 with an Elevated Belt: all connect cleanly!
            var fRamp = new ConstructField(stepMap);
            var bRamp = new BeltNetwork(Db, stepMap, fRamp);
            fRamp.Add(Belt, 3, 4, 0, Belt.Hp, 0);
            fRamp.Add(Ramp, 4, 4, 0, Ramp.Hp, 0);      // 4..5 up 0->1
            fRamp.Add(Elevated, 6, 4, 0, Elevated.Hp, 0); // level 1 at g=200
            bRamp.Compile();
            var sIn = bRamp.SegmentAt(3, 4)!;
            var sRamp = bRamp.SegmentAt(4, 4)!;
            var sTop = bRamp.SegmentAt(6, 4)!;
            Assert.Same(sRamp, sIn.Next);
            Assert.Same(sTop, sRamp.Next);
            Assert.Equal(2, fRamp.BeltInLevel(6, 4));

            // Case B: Terrace jump (~220 cm between exit tile and upper terrace):
            // cx <= 4: 0, cx == 5: 220, cx >= 6: 440 -> tile centres: x=3 (0), x=4 (110), x=5 (330), x=6 (440).
            // Ramp Up on x=3..4 exits at g(4)+220 = 330 cm -> matches Ground Belt on x=5 at g(5)+0 = 330 cm!
            var terraceMap = MakeOpenMap(12, 8, ColumnProfile(12, 8, cx => cx <= 4 ? 0 : cx == 5 ? 220 : 440));
            var fTer = new ConstructField(terraceMap);
            var bTer = new BeltNetwork(Db, terraceMap, fTer);
            fTer.Add(Ramp, 3, 4, 0, Ramp.Hp, 0);    // 3..4: exit deck = 110 + 220 + 36 = 366 cm
            fTer.Add(Belt, 5, 4, 0, Belt.Hp, 0);    // 5: entry deck = 330 + 0 + 36 = 366 cm -> connects at level 0!
            // Unrelated downhill cliff pair on row 6 (plain ground belts facing West from x=5 to x=4): MUST NOT connect or lift!
            fTer.Add(Belt, 5, 6, 2, Belt.Hp, 0);
            fTer.Add(Belt, 4, 6, 2, Belt.Hp, 0);
            bTer.Compile();

            Assert.Equal(0, fTer.BeltInLevel(5, 4));
            Assert.Same(bTer.SegmentAt(5, 4), bTer.SegmentAt(3, 4)!.Next);
            // Downhill plain ground belts across the cliff stay level 0 and disconnected!
            Assert.Equal(0, fTer.BeltInLevel(4, 6));
            Assert.Equal(BeltEndKind.None, bTer.SegmentAt(5, 6)!.End);
            Assert.Null(bTer.SegmentAt(5, 6)!.Next);

            // Replace (4,6)..(3,6) with a Ramp Down facing West (rot 6): upper belt at (5,6) feeds Ramp Down cleanly!
            fTer.Remove(4, 6);
            fTer.Add(Ramp, 4, 6, 6, Ramp.Hp, 0); // 4..3 down 1->0: entry deck = 110 + 220 + 36 = 366 cm!
            bTer.Compile();
            Assert.Equal(2, fTer.BeltInLevel(4, 6));
            Assert.Equal(0, fTer.BeltOutLevel(3, 6));
            Assert.Same(bTer.SegmentAt(4, 6), bTer.SegmentAt(5, 6)!.Next);
        }

        // -----------------------------------------------------------------------------------------
        // 2. Player belt-riding Y interpolation on slopes
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void PlayerRidingSlopedBelt_InterpolatesYSmoothlyBetweenTileCentres()
        {
            // 50 cm/tile uphill slope along +X (14°).
            var map = MakeOpenMap(14, 8, UniformSlopeX(14, 8, 50, baseCm: 100));
            var field = new ConstructField(map);
            for (int x = 2; x <= 7; x++) field.Add(Belt, x, 4, 0, Belt.Hp, 0);

            var c = MoveConstants.From(Db);
            float startX = TileCentre(2);
            float startZ = TileCentre(4);
            Assert.True(PlayerMovement.BeltSurfaceAt(map, field, startX, startZ, out float startY));
            var s = new PlayerMoveState { X = startX, Y = startY, Z = startZ, Grounded = true };

            float prevX = s.X, prevY = s.Y;
            float maxStepJump = 0f;
            int ticks = 0;
            while (s.X < TileCentre(6) && ticks < 200)
            {
                PlayerMovement.Step(ref s, new PlayerInput(), map, 1f, c, field);
                ticks++;
                Assert.True(s.Grounded, $"detached at tick {ticks}, x={s.X:0.00}, y={s.Y:0.00}");
                Assert.True(s.X > prevX, $"not carried uphill at tick {ticks}");
                Assert.True(s.Y >= prevY - 1e-4f, $"Y dropped while riding uphill: {prevY:0.000} -> {s.Y:0.000}");
                Assert.True(PlayerMovement.BeltSurfaceAt(map, field, s.X, s.Z, out float wantY));
                Assert.Equal(wantY, s.Y, 4);
                maxStepJump = MathF.Max(maxStepJump, MathF.Abs(s.Y - prevY));
                prevX = s.X;
                prevY = s.Y;
            }
            Assert.True(s.X >= TileCentre(6), $"stopped early at x={s.X:0.00}");
            // Total rise over 4 tiles = 2.0 m; smooth per-tick rise ~0.017 m (never stair-stepping by 0.50 m!).
            Assert.InRange(s.Y - startY, 1.9f, 2.15f);
            Assert.True(maxStepJump < 0.05f, $"expected smooth per-tick Y steps, saw jump {maxStepJump:0.000} m");
        }

        // -----------------------------------------------------------------------------------------
        // 3. Splitter & Merger deterministic pad deck height
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void SplitterAndMerger_ShareOneDeterministicPadDeckHeightAcrossAllPorts()
        {
            // Sloped in both X (+40 cm/tile) and Z (+24 cm/tile).
            int cols = 14, rows = 12, stride = cols + 1;
            var corners = new short[stride * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    corners[cz * stride + cx] = (short)(200 + cx * 40 + cz * 24);
            var map = MakeOpenMap(cols, rows, corners);
            var field = new ConstructField(map);
            var belts = new BeltNetwork(Db, map, field);

            // Belt (4,5) -> Splitter (5,5) -> front (6,5), left (5,4), right (5,6); Merger at (8,5) fed from (7,5), (8,4), (8,6) -> (9,5).
            field.Add(Belt, 4, 5, 0, Belt.Hp, 0);
            var sp = field.Add(Splitter, 5, 5, 0, Splitter.Hp, 0);
            field.Add(Belt, 6, 5, 0, Belt.Hp, 0);
            field.Add(Belt, 5, 4, 3, Belt.Hp, 0);
            field.Add(Belt, 5, 6, 1, Belt.Hp, 0);

            field.Add(Belt, 7, 5, 0, Belt.Hp, 0);
            field.Add(Belt, 8, 4, 1, Belt.Hp, 0);
            field.Add(Belt, 8, 6, 3, Belt.Hp, 0);
            var mg = field.Add(Merger, 8, 5, 0, Merger.Hp, 0);
            field.Add(Belt, 9, 5, 0, Belt.Hp, 0);
            belts.Compile();

            // Splitter pad deck height is level across entry, centre, and all outputs.
            float spPadDeckY = (ConstructHeight.ConstructBaseCm(map, sp) + ConstructHeight.BeltSurfaceCm) / 100f;
            ConstructHeight.BeltTileDeckY(map, field, 5, 5, 0, out float spIn, out float spMid, out float spOut);
            Assert.Equal(spPadDeckY, spIn, 5);
            Assert.Equal(spPadDeckY, spMid, 5);
            Assert.Equal(spPadDeckY, spOut, 5);

            // Every belt touching the splitter meets the exact pad deck height at the shared seam.
            ConstructHeight.BeltTileDeckY(map, field, 4, 5, 0, out _, out _, out float inBeltOut);
            ConstructHeight.BeltTileDeckY(map, field, 6, 5, 0, out float frontIn, out _, out _);
            ConstructHeight.BeltTileDeckY(map, field, 5, 4, 3, out float leftIn, out _, out _);
            ConstructHeight.BeltTileDeckY(map, field, 5, 6, 1, out float rightIn, out _, out _);
            Assert.Equal(spPadDeckY, inBeltOut, 5);
            Assert.Equal(spPadDeckY, frontIn, 5);
            Assert.Equal(spPadDeckY, leftIn, 5);
            Assert.Equal(spPadDeckY, rightIn, 5);

            // Merger pad deck height is level across all 3 inputs and its output.
            float mgPadDeckY = (ConstructHeight.ConstructBaseCm(map, mg) + ConstructHeight.BeltSurfaceCm) / 100f;
            ConstructHeight.BeltTileDeckY(map, field, 8, 5, 0, out float mgIn, out float mgMid, out float mgOut);
            Assert.Equal(mgPadDeckY, mgIn, 5);
            Assert.Equal(mgPadDeckY, mgMid, 5);
            Assert.Equal(mgPadDeckY, mgOut, 5);
            ConstructHeight.BeltTileDeckY(map, field, 7, 5, 0, out _, out _, out float mInBack);
            ConstructHeight.BeltTileDeckY(map, field, 8, 4, 1, out _, out _, out float mInLeft);
            ConstructHeight.BeltTileDeckY(map, field, 8, 6, 3, out _, out _, out float mInRight);
            ConstructHeight.BeltTileDeckY(map, field, 9, 5, 0, out float mOutNext, out _, out _);
            Assert.Equal(mgPadDeckY, mInBack, 5);
            Assert.Equal(mgPadDeckY, mInLeft, 5);
            Assert.Equal(mgPadDeckY, mInRight, 5);
            Assert.Equal(mgPadDeckY, mOutNext, 5);

            // All 3 splitter outputs and all 3 merger inputs connected cleanly on the slope.
            Assert.Equal(3, belts.SegmentAt(5, 5)!.Outs.Count);
            Assert.Equal(3, belts.SegmentAt(8, 5)!.Ins.Count);
        }

        // -----------------------------------------------------------------------------------------
        // 4. Pipes on slopes: non-cliff connect, cliff / >140 cm blocked
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void Pipes_ConnectUpToCliffSlope140Cm_AndBlockAcrossCliffOrExcessiveStep()
        {
            // Non-cliff steep slope (exact 140 cm/tile): pipes join and capsules travel smoothly with positive pitch.
            var okMap = MakeOpenMap(12, 8, UniformSlopeX(12, 8, IslandTerrain.CliffSlopeCm, baseCm: 0));
            var okField = new ConstructField(okMap);
            var okPipes = new PipeNetwork(Db, okMap, okField);
            okField.Add(PipeInlet, 2, 4, 0, PipeInlet.Hp, 0);
            okField.Add(Pipe, 3, 4, 0, Pipe.Hp, 0);
            okField.Add(Pipe, 4, 4, 0, Pipe.Hp, 0);
            okField.Add(PipeOutlet, 5, 4, 0, PipeOutlet.Hp, 0);
            okPipes.Compile();

            int T(int x) => 4 * okMap.Cols + x;
            Assert.True(okPipes.Joined(T(2), 0));
            Assert.True(okPipes.Joined(T(3), 0));
            Assert.True(okPipes.Joined(T(4), 0));
            Assert.Equal(3, okPipes.Distance(T(5), T(2)));

            var cap = okPipes.Send(Letter(new AddressId(1, 1, 1)), T(2), T(5));
            Assert.NotNull(cap);
            okPipes.PointAt3D(cap!, ahead: 1.0f, out _, out float yMid, out _, out int dir, out float pitch, out _);
            Assert.Equal(0, dir);
            float expectedMidY = 0.5f * (ConstructHeight.PipeAxisYAt(okMap, 2, 4) + ConstructHeight.PipeAxisYAt(okMap, 3, 4));
            Assert.Equal(expectedMidY, yMid, 4);
            Assert.Equal(MathF.Atan2(1.40f, SimConstants.TileSize), pitch, 3);

            // Cliff slope (141 cm/tile > CliffSlopeCm): pipes MUST NOT join!
            var cliffMap = MakeOpenMap(12, 8, UniformSlopeX(12, 8, IslandTerrain.CliffSlopeCm + 1, baseCm: 0));
            var cliffField = new ConstructField(cliffMap);
            var cliffPipes = new PipeNetwork(Db, cliffMap, cliffField);
            cliffField.Add(PipeInlet, 2, 4, 0, PipeInlet.Hp, 0);
            cliffField.Add(Pipe, 3, 4, 0, Pipe.Hp, 0);
            cliffField.Add(PipeOutlet, 4, 4, 0, PipeOutlet.Hp, 0);
            cliffPipes.Compile();
            Assert.False(cliffPipes.Joined(4 * cliffMap.Cols + 2, 0));
            Assert.False(cliffPipes.Joined(4 * cliffMap.Cols + 3, 0));
            Assert.Equal(-1, cliffPipes.Distance(4 * cliffMap.Cols + 4, 4 * cliffMap.Cols + 2));
        }

        // -----------------------------------------------------------------------------------------
        // 5. Height-aware logistics endpoints: Inserter, Pipe Outlet/Inlet, Sorter, Depot, Vehicle Depot
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void Inserter_DeliversWithinVerticalReach_AndRejectsBeyondReach()
        {
            // Gentle slope (40 cm/tile <= 125 cm reach): Chest -> Inserter -> Belt delivers cleanly.
            var (okWorld, _, bx, bz) = PrepWorldWithStrip(6, 3);
            okWorld.Map.SetCornerHeightsCm(UniformSlopeX(okWorld.Map.Cols, okWorld.Map.Rows, 40, baseCm: 100));
            var chestOk = okWorld.PutUp(Chest, bx, bz, 0);
            okWorld.PutUp(Inserter, bx + 1, bz, 0);
            okWorld.PutUp(Belt, bx + 2, bz, 0);
            var dest = okWorld.Map.Destinations[0];
            var boxOk = okWorld.GetContainer(chestOk.ContainerId)!;
            Assert.True(okWorld.Give(boxOk, ItemStack.OfMail(Letter(dest.Address))));
            SimDriver.StepTicks(okWorld, 2 * Tps);
            Assert.Equal(0, SimDriver.MailIn(boxOk));
            Assert.Equal(1, okWorld.Belts.ItemCount);

            // Steep drop (> 125 cm) between Inserter at bx+1 (g=0) and Belt at bx+2 (g=180): skips handoff!
            var (badWorld, _, sx, sz) = PrepWorldWithStrip(6, 3);
            badWorld.Map.SetCornerHeightsCm(ColumnProfile(badWorld.Map.Cols, badWorld.Map.Rows,
                cx => cx <= sx + 2 ? 0 : 360)); // bx+1: corners 0..0 (g=0); bx+2: corners 0..360 (g=180 -> delta 180 > 125!)
            var chestBad = badWorld.PutUp(Chest, sx, sz, 0);
            badWorld.PutUp(Inserter, sx + 1, sz, 0);
            badWorld.PutUp(Belt, sx + 2, sz, 0);
            var boxBad = badWorld.GetContainer(chestBad.ContainerId)!;
            Assert.True(badWorld.Give(boxBad, ItemStack.OfMail(Letter(badWorld.Map.Destinations[0].Address))));
            SimDriver.StepTicks(badWorld, 2 * Tps);
            Assert.Equal(1, SimDriver.MailIn(boxBad));
            Assert.Equal(0, badWorld.Belts.ItemCount);
        }

        [Fact]
        public void PipeOutletAndInlet_DeliverWithinVerticalReach_AndRejectBeyondReach()
        {
            // Within reach (40 cm/tile slope): Belt -> Inlet -> Pipe -> Outlet -> Chest delivers cleanly.
            var (okWorld, _, bx, bz) = PrepWorldWithStrip(8, 3);
            okWorld.Map.SetCornerHeightsCm(UniformSlopeX(okWorld.Map.Cols, okWorld.Map.Rows, 40, baseCm: 100));
            okWorld.PutUp(Belt, bx, bz, 0);
            okWorld.PutUp(PipeInlet, bx + 1, bz, 0);
            okWorld.PutUp(Pipe, bx + 2, bz, 0);
            okWorld.PutUp(PipeOutlet, bx + 3, bz, 0);
            var chestOk = okWorld.PutUp(Chest, bx + 4, bz, 0);
            okWorld.Step();
            Assert.Equal(BeltEndKind.Inlet, okWorld.Belts.SegmentAt(bx, bz)!.End);
            Assert.True(okWorld.PutOnBelt(okWorld.Belts.SegmentAt(bx, bz)!, Letter(okWorld.Map.Destinations[0].Address)));
            SimDriver.StepTicks(okWorld, 4 * Tps);
            Assert.Equal(1, SimDriver.MailIn(okWorld.GetContainer(chestOk.ContainerId)!));

            // Beyond reach at Outlet -> Chest (delta = 180 cm > 125 cm): capsule arrives at outlet queue but does NOT drop into unreachable chest!
            var (badWorld, _, sx, sz) = PrepWorldWithStrip(8, 3);
            badWorld.Map.SetCornerHeightsCm(ColumnProfile(badWorld.Map.Cols, badWorld.Map.Rows,
                cx => cx <= sx + 4 ? 0 : 360)); // outlet at sx+3 (g=0, port=50); chest at sx+4 (g=180, port=216 -> delta 166 > 125!)
            badWorld.PutUp(Belt, sx, sz, 0);
            badWorld.PutUp(PipeInlet, sx + 1, sz, 0);
            badWorld.PutUp(Pipe, sx + 2, sz, 0);
            badWorld.PutUp(PipeOutlet, sx + 3, sz, 0);
            var chestBad = badWorld.PutUp(Chest, sx + 4, sz, 0);
            badWorld.Step();
            Assert.True(badWorld.PutOnBelt(badWorld.Belts.SegmentAt(sx, sz)!, Letter(badWorld.Map.Destinations[0].Address)));
            SimDriver.StepTicks(badWorld, 4 * Tps);
            Assert.Equal(0, SimDriver.MailIn(badWorld.GetContainer(chestBad.ContainerId)!));
            Assert.Single(badWorld.Pipes.OutletAt(sz * badWorld.Map.Cols + sx + 3)!.Queue);

            // Pipe Outlet -> Belt within reach (40 cm/tile): delivers onto belt cleanly.
            var (beltOk, _, obx, obz) = PrepWorldWithStrip(8, 3);
            beltOk.Map.SetCornerHeightsCm(UniformSlopeX(beltOk.Map.Cols, beltOk.Map.Rows, 40, baseCm: 100));
            beltOk.PutUp(Belt, obx, obz, 0);
            beltOk.PutUp(PipeInlet, obx + 1, obz, 0);
            beltOk.PutUp(Pipe, obx + 2, obz, 0);
            beltOk.PutUp(PipeOutlet, obx + 3, obz, 0);
            beltOk.PutUp(Belt, obx + 4, obz, 0);
            beltOk.Step();
            Assert.True(beltOk.PutOnBelt(beltOk.Belts.SegmentAt(obx, obz)!, Letter(beltOk.Map.Destinations[0].Address)));
            SimDriver.StepTicks(beltOk, 4 * Tps);
            Assert.Single(beltOk.Belts.SegmentAt(obx + 4, obz)!.Items);

            // Pipe Outlet -> Belt beyond reach (delta 166 cm > 125 cm): capsule stays in outlet queue, never drops onto unreachable belt!
            var (beltBad, _, osx, osz) = PrepWorldWithStrip(8, 3);
            beltBad.Map.SetCornerHeightsCm(ColumnProfile(beltBad.Map.Cols, beltBad.Map.Rows, cx => cx <= osx + 4 ? 0 : 360));
            beltBad.PutUp(Belt, osx, osz, 0);
            beltBad.PutUp(PipeInlet, osx + 1, osz, 0);
            beltBad.PutUp(Pipe, osx + 2, osz, 0);
            beltBad.PutUp(PipeOutlet, osx + 3, osz, 0);
            beltBad.PutUp(Belt, osx + 4, osz, 0);
            beltBad.Step();
            Assert.True(beltBad.PutOnBelt(beltBad.Belts.SegmentAt(osx, osz)!, Letter(beltBad.Map.Destinations[0].Address)));
            SimDriver.StepTicks(beltBad, 4 * Tps);
            Assert.Empty(beltBad.Belts.SegmentAt(osx + 4, osz)!.Items);
            Assert.Single(beltBad.Pipes.OutletAt(osz * beltBad.Map.Cols + osx + 3)!.Queue);
        }

        [Fact]
        public void AddressSorter_AndDepot_DeliverWithinVerticalReach_AndRejectBeyondReach()
        {
            // Sorter on gentle slope (40 cm/tile): input belt -> sorter -> overflow belt works cleanly.
            var (okWorld, _, bx, bz) = PrepWorldWithStrip(8, 4);
            okWorld.Map.SetCornerHeightsCm(UniformSlopeX(okWorld.Map.Cols, okWorld.Map.Rows, 40, baseCm: 100));
            okWorld.PutUp(Belt, bx, bz, 0);
            var sorterOk = okWorld.PutUp(Sorter, bx + 1, bz, 0); // occupies (bx+1..bx+2, bz..bz+1)
            okWorld.PutUp(Belt, bx + 3, bz, 0); // front output
            okWorld.PutUp(Belt, bx, bz + 1, 2); // overflow output (west of (bx+1, bz+1))
            okWorld.Step();
            Assert.Equal(BeltEndKind.Sorter, okWorld.Belts.SegmentAt(bx, bz)!.End);
            var okNode = okWorld.Belts.SorterOf(sorterOk)!;
            Assert.NotNull(okNode.Outs[SorterNode.Front]);
            Assert.NotNull(okNode.Outs[SorterNode.Overflow]);
            Assert.True(okWorld.PutOnBelt(okWorld.Belts.SegmentAt(bx, bz)!, Letter(okWorld.Map.Destinations[0].Address)));
            SimDriver.StepTicks(okWorld, 4 * Tps);
            Assert.Single(okWorld.Belts.SegmentAt(bx, bz + 1)!.Items);

            // Sorter front output belt dropped > 125 cm beyond reach: Outs[Front] is null!
            var (badWorld, _, sx, sz) = PrepWorldWithStrip(8, 4);
            badWorld.Map.SetCornerHeightsCm(ColumnProfile(badWorld.Map.Cols, badWorld.Map.Rows,
                cx => cx <= sx + 3 ? 0 : 360)); // sorter (sx+1..sx+2) pad=0; front belt at sx+3 has g=180 -> delta 180 > 125!
            badWorld.PutUp(Belt, sx, sz, 0);
            var sorterBad = badWorld.PutUp(Sorter, sx + 1, sz, 0);
            badWorld.PutUp(Belt, sx + 3, sz, 0);
            badWorld.Step();
            Assert.Null(badWorld.Belts.SorterOf(sorterBad)!.Outs[SorterNode.Front]);

            // Depot input belt: within reach stores mail; beyond reach does NOT store mail!
            var (depOk, _, dx, dz) = PrepWorldWithStrip(6, 4);
            depOk.Map.SetCornerHeightsCm(UniformSlopeX(depOk.Map.Cols, depOk.Map.Rows, 40, baseCm: 100));
            var dOk = depOk.PutUp(Depot, dx + 1, dz, 0);
            depOk.PutUp(Belt, dx, dz, 0);
            depOk.Step();
            Assert.Equal(BeltEndKind.Container, depOk.Belts.SegmentAt(dx, dz)!.End);
            Assert.True(depOk.PutOnBelt(depOk.Belts.SegmentAt(dx, dz)!, Letter(depOk.Map.Destinations[0].Address)));
            SimDriver.StepTicks(depOk, 3 * Tps);
            Assert.Equal(1, SimDriver.MailIn(depOk.GetContainer(dOk.ContainerId)!));

            var (depBad, _, ex, ez) = PrepWorldWithStrip(6, 4);
            depBad.Map.SetCornerHeightsCm(ColumnProfile(depBad.Map.Cols, depBad.Map.Rows,
                cx => cx <= ex + 1 ? 0 : 320)); // belt at ex (g=0); depot at ex+1..ex+2 has corners (0, 320, 320) -> pad ~213 cm > 125!
            var dBad = depBad.PutUp(Depot, ex + 1, ez, 0);
            depBad.PutUp(Belt, ex, ez, 0);
            depBad.Step();
            Assert.Equal(BeltEndKind.None, depBad.Belts.SegmentAt(ex, ez)!.End);
            Assert.True(depBad.PutOnBelt(depBad.Belts.SegmentAt(ex, ez)!, Letter(depBad.Map.Destinations[0].Address)));
            SimDriver.StepTicks(depBad, 3 * Tps);
            Assert.Equal(0, SimDriver.MailIn(depBad.GetContainer(dBad.ContainerId)!));
            Assert.Equal(1, depBad.Belts.ItemCount);
        }

        [Fact]
        public void VehicleDepotBay_ExposesDeterministicPadHeight_AndChecksVerticalReachForBeltAndInserter()
        {
            // Sloped Vehicle Depot (3x3) at +300 cm hillside (above ±1 m clamp):
            // belt & inserter within 125 cm load the parked truck cleanly; beyond 125 cm reject/skip!
            var (okWorld, _, bx, bz) = PrepWorldWithStrip(7, 5);
            okWorld.Map.SetCornerHeightsCm(UniformSlopeX(okWorld.Map.Cols, okWorld.Map.Rows, 30, baseCm: 300));
            var vdepotOk = okWorld.PutUp(VehicleDepot, bx + 1, bz, 0); // 3x3 at (bx+1..bx+3, bz..bz+2), loading face at (bx+1, bz+1)
            int expectedPadCm = ConstructHeight.ConstructBaseCm(okWorld.Map, vdepotOk);
            Assert.True(expectedPadCm > 300, $"Expected unclamped hillside pad height > 300 cm, got {expectedPadCm}");
            Assert.Equal(expectedPadCm, SimWorld.BayHeightCm(okWorld.Map, vdepotOk));
            Assert.Equal(expectedPadCm / 100f, SimWorld.BayHeightY(okWorld.Map, vdepotOk), 5);

            SimWorld.Bay(vdepotOk, out float bayX, out float bayZ, out float heading);
            var truckOk = okWorld.AddVehicleAt(Db.Vehicle("mail_truck"), bayX, bayZ, heading);
            okWorld.PutUp(Belt, bx, bz + 1, 0);
            okWorld.Step();
            Assert.True(okWorld.PutOnBelt(okWorld.Belts.SegmentAt(bx, bz + 1)!, Letter(okWorld.Map.Destinations[0].Address)));
            SimDriver.StepTicks(okWorld, 3 * Tps);
            Assert.Equal(1, SimDriver.MailIn(truckOk.Cargo));
            Assert.Equal(0, okWorld.Belts.ItemCount);

            // Beyond reach (> 125 cm step between belt at bx and Vehicle Depot pad at bx+1..bx+3):
            var (badWorld, _, sx, sz) = PrepWorldWithStrip(7, 5);
            badWorld.Map.SetCornerHeightsCm(ColumnProfile(badWorld.Map.Cols, badWorld.Map.Rows,
                cx => cx <= sx + 1 ? 0 : 300)); // belt at sx has g=0; vdepot corners cx=sx+1..sx+4 -> (0,300,300,300) -> pad=225 cm (>125!)
            var vdepotBad = badWorld.PutUp(VehicleDepot, sx + 1, sz, 0);
            Assert.True(SimWorld.BayHeightCm(badWorld.Map, vdepotBad) > ConstructHeight.LogisticsReachCm);
            SimWorld.Bay(vdepotBad, out float bx2, out float bz2, out float hd2);
            var truckBad = badWorld.AddVehicleAt(Db.Vehicle("mail_truck"), bx2, bz2, hd2);
            badWorld.PutUp(Belt, sx, sz + 1, 0);
            badWorld.Step();
            Assert.True(badWorld.PutOnBelt(badWorld.Belts.SegmentAt(sx, sz + 1)!, Letter(badWorld.Map.Destinations[0].Address)));
            SimDriver.StepTicks(badWorld, 3 * Tps);
            Assert.Equal(0, SimDriver.MailIn(truckBad.Cargo));
            Assert.Equal(1, badWorld.Belts.ItemCount);

            // Inserter loading a Vehicle Depot bay: works within 125 cm, skipped beyond 125 cm!
            var (insBad, _, ix, iz) = PrepWorldWithStrip(7, 5);
            insBad.Map.SetCornerHeightsCm(ColumnProfile(insBad.Map.Cols, insBad.Map.Rows, cx => cx <= ix + 2 ? 0 : 300));
            var vdepotIns = insBad.PutUp(VehicleDepot, ix + 2, iz, 0);
            SimWorld.Bay(vdepotIns, out float bx3, out float bz3, out float hd3);
            var truckIns = insBad.AddVehicleAt(Db.Vehicle("mail_truck"), bx3, bz3, hd3);
            var srcChest = insBad.PutUp(Chest, ix, iz + 1, 0);
            insBad.PutUp(Inserter, ix + 1, iz + 1, 0);
            Assert.True(insBad.Give(insBad.GetContainer(srcChest.ContainerId)!, ItemStack.OfMail(Letter(insBad.Map.Destinations[0].Address))));
            SimDriver.StepTicks(insBad, 3 * Tps);
            Assert.Equal(0, SimDriver.MailIn(truckIns.Cargo));
            Assert.Equal(1, SimDriver.MailIn(insBad.GetContainer(srcChest.ContainerId)!));
        }

        // -----------------------------------------------------------------------------------------
        // 6. Flat-map parity
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void FlatMap_AllHeightHelpersMatchExactFlatDefaults()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false });
            Assert.Null(world.Map.Relief);
            var map = world.Map;
            var belt = world.PutUp(Belt, 6, 12, 0);
            var pipe = world.PutUp(Pipe, 6, 4, 0);
            var vdepot = world.PutUp(VehicleDepot, 14, 21, 0);
            world.Step();

            Assert.Equal(0, ConstructHeight.ConstructBaseCm(map, belt));
            Assert.Equal(0, ConstructHeight.ConstructBaseCm(map, pipe));
            Assert.Equal(0, SimWorld.BayHeightCm(map, vdepot));
            Assert.Equal(BeltNetwork.SurfaceHeight, world.Belts.DeckSurfaceYAt(world.Belts.SegmentAt(6, 12)!, 1f), 5);
            Assert.Equal(0f, world.Belts.DeckPitchAt(world.Belts.SegmentAt(6, 12)!, 1f), 5);
            Assert.Equal(ConstructHeight.PipeAxis, ConstructHeight.PipeAxisYAt(map, 6, 4), 5);
        }
    }
}
