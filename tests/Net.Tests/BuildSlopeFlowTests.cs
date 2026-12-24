using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// End-to-end client/server loopback tests for V-06:
    /// client PlaceState / LineStates parity with server verdicts across cliff, >15° building,
    /// >1 m multi-tile cut/fill, 20° belt, steep non-cliff pipe, and 3D vertical reach;
    /// drag lines over mixed terrain; HUD "Too steep" text; and BuildController terrain ray-march aim.
    /// </summary>
    public class BuildSlopeFlowTests
    {
        private const double Dt = 1.0 / 30.0;

        private sealed class SlopeSession
        {
            public readonly LoopbackHub Hub = new LoopbackHub();
            public readonly ContentDb Content = Shared.Content;
            public readonly ServerRuntime Server;
            public readonly ClientRuntime Client;
            public readonly EventFeed Feed = new EventFeed();
            public readonly List<(uint RequestId, OpResult Result)> Results = new List<(uint, OpResult)>();

            public SimWorld Sim => Server.World;
            public ClientWorld ClientWorld => Client.World!;
            public Player Truth => Sim.GetPlayer(ClientWorld.LocalId)!;

            public SlopeSession(uint seed = 7)
            {
                // SmallIsland allocates a fresh WorldMap per peer (never mutates Shared.Content's flat maps).
                Server = new ServerRuntime(Content, new SimSettings { Seed = seed, MapId = WorldGenerator.SmallIsland, Raids = false, StartingKits = false }, Hub);
                Client = new ClientRuntime(Content, Hub.CreateClient(), "Ada", PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 5);
                Client.EventReceived += e => Feed.OnEvent(ClientWorld, e);
                Client.RequestCompleted += (req, res) =>
                {
                    Feed.OnRequest(req, res);
                    Results.Add((req.RequestId, res));
                };
                Run(10);
                Assert.NotEqual(0u, Client.PressGo());
                Run(10);
                Assert.Equal(RunPhase.Prep, Sim.Run.Phase);

                // Unlock all blueprints and supply materials (with backpack equipped so everything fits cleanly).
                Truth.HasBackpack = true;
                Sim.Economy.AddLoot(50000);
                foreach (var shop in Content.ShopItems)
                    if (shop.Kind == ShopKind.Blueprint) Sim.Grant(shop, Truth.Id);
                foreach (var (id, n) in new[] { ("log", 20), ("plank", 20), ("stone", 20), ("iron_ingot", 20), ("glass", 10) })
                {
                    var item = Content.Item(id);
                    int left = n;
                    while (left > 0)
                    {
                        int chunk = Math.Min(left, item.MaxStack);
                        var stack = ItemStack.OfItem(item, chunk);
                        Assert.True(Sim.Give(Truth.Inventory, stack) || Sim.Give(Truth.Backpack, stack) || Sim.Give(Truth.Hotbar, stack));
                        left -= chunk;
                    }
                }
                Run(8);
            }

            public void Run(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    Client.Tick();
                    Server.Tick();
                }
            }

            public void SetRelief(short[] corners)
            {
                Sim.Map.SetCornerHeightsCm(corners);
                ClientWorld.Map.SetCornerHeightsCm(corners);
            }

            public void StandAt(float x, float z, float? overrideY = null)
            {
                var p = Truth;
                p.Move.X = x;
                p.Move.Z = z;
                p.Move.Y = overrideY ?? Sim.Map.HeightAt(x, z);
                p.Move.VelY = 0f;
                p.Move.Grounded = true;
                Run(10);
            }

            public OpResult SendPlace(BuildingDef def, int tx, int tz, int rotation = 0)
            {
                uint reqId = Client.Send(SimRequest.PlaceConstruct(0, def.Index, tx, tz, rotation));
                Assert.NotEqual(0u, reqId);
                Run(6);
                return Results.Last(r => r.RequestId == reqId).Result;
            }

            public (int X, int Z) FindOpenRect(int w, int h)
            {
                var map = Sim.Map;
                for (int z = 6; z < map.Rows - h - 6; z++)
                    for (int x = 6; x < map.Cols - w - 6; x++)
                    {
                        bool ok = true;
                        for (int dz = 0; dz < h && ok; dz++)
                            for (int dx = 0; dx < w && ok; dx++)
                                if (CheckTile(map, Sim.Constructs, x + dx, z + dz) != OpResult.Ok) ok = false;
                        if (ok) return (x, z);
                    }
                throw new InvalidOperationException($"no open {w}x{h} grass rect found");
            }
        }

        [Fact]
        public void ClientPlaceState_MatchesServerVerdict_AcrossEverySlopeCliffCutFillAndVerticalReachCase()
        {
            var s = new SlopeSession(seed: 7);
            var (bx, bz) = s.FindOpenRect(6, 4);
            var map = s.Sim.Map;
            var corners = new short[map.CornerCols * map.CornerRows];

            void ApplySlopeX(int startCol, int widthCols, int stepCm)
            {
                Array.Clear(corners, 0, corners.Length);
                for (int cz = 0; cz < map.CornerRows; cz++)
                    for (int cx = 0; cx < map.CornerCols; cx++)
                    {
                        int local = Math.Clamp(cx - startCol, 0, widthCols);
                        corners[cz * map.CornerCols + cx] = (short)(local * stepCm);
                    }
                s.SetRelief(corners);
            }

            var wall = s.Content.Building("wall_wood");
            var depot = s.Content.Building("depot");
            var sorter = s.Content.Building("address_sorter_mk1");
            var vdepot = s.Content.Building("vehicle_depot");
            var belt = s.Content.Building("belt_mk1");
            var pipe = s.Content.Building("pipe");
            var pipeInlet = s.Content.Building("pipe_inlet");

            void AssertParity(BuildingDef def, int tx, int tz, int rot, OpResult expected)
            {
                var clientVerdict = s.ClientWorld.PlaceState(def.Recipe, tx, tz, rot);
                Assert.Equal(expected, clientVerdict);
                var serverVerdict = s.SendPlace(def, tx, tz, rot);
                Assert.Equal(expected, serverVerdict);
                if (expected == OpResult.Ok)
                {
                    var placed = s.Sim.Constructs.At(tx, tz);
                    Assert.NotNull(placed);
                    s.Sim.TakeDown(placed!);
                    s.Run(4);
                }
            }

            // 1. Cliff (145 cm): wall, belt, pipe all TooSteep on both client and server.
            ApplySlopeX(bx + 2, 1, 145);
            s.StandAt(TileCentre(bx + 1), TileCentre(bz + 1));
            AssertParity(wall, bx + 2, bz + 1, 0, OpResult.TooSteep);
            AssertParity(belt, bx + 2, bz + 1, 0, OpResult.TooSteep);
            AssertParity(pipe, bx + 2, bz + 1, 0, OpResult.TooSteep);
            // Server refusal feed line shows "Too steep" (collapsed across the 3 refusals into "Too steep ×3").
            Assert.Contains(s.Feed.Entries, e => e.Bad && e.Text.StartsWith("Too steep", StringComparison.Ordinal));

            // 2. 16° slope (60 cm): wall & pipe_inlet TooSteep; belt & pipe Ok!
            ApplySlopeX(bx + 2, 1, 60);
            s.StandAt(TileCentre(bx + 1), TileCentre(bz + 1));
            AssertParity(wall, bx + 2, bz + 1, 0, OpResult.TooSteep);
            AssertParity(pipeInlet, bx + 2, bz + 1, 0, OpResult.TooSteep);
            AssertParity(belt, bx + 2, bz + 1, 0, OpResult.Ok);
            AssertParity(pipe, bx + 2, bz + 1, 0, OpResult.Ok);

            // 3. 20.5° slope (75 cm): belt TooSteep; pipe Ok!
            ApplySlopeX(bx + 2, 1, 75);
            s.StandAt(TileCentre(bx + 1), TileCentre(bz + 1));
            AssertParity(belt, bx + 2, bz + 1, 0, OpResult.TooSteep);
            AssertParity(pipe, bx + 2, bz + 1, 0, OpResult.Ok);

            // 4. 2x2 Depot & Sorter: 51 cm/tile across 2 tiles = 102 cm cut/fill (> 1 m) -> TooSteep; 50 cm/tile -> Ok.
            ApplySlopeX(bx + 2, 3, 51);
            s.StandAt(TileCentre(bx + 1), TileCentre(bz + 1));
            AssertParity(depot, bx + 2, bz + 1, 0, OpResult.TooSteep);
            AssertParity(sorter, bx + 2, bz + 1, 0, OpResult.TooSteep);

            ApplySlopeX(bx + 2, 3, 50);
            s.StandAt(TileCentre(bx + 1), TileCentre(bz + 1));
            AssertParity(depot, bx + 2, bz + 1, 0, OpResult.Ok);
            AssertParity(sorter, bx + 2, bz + 1, 0, OpResult.Ok);

            // 5. 3x3 Vehicle Depot: 34 cm/tile across 3 tiles = 102 cm cut/fill -> TooSteep; 33 cm/tile -> Ok.
            ApplySlopeX(bx + 2, 4, 34);
            s.StandAt(TileCentre(bx + 1), TileCentre(bz + 1));
            AssertParity(vdepot, bx + 2, bz + 1, 0, OpResult.TooSteep);

            ApplySlopeX(bx + 2, 4, 33);
            s.StandAt(TileCentre(bx + 1), TileCentre(bz + 1));
            AssertParity(vdepot, bx + 2, bz + 1, 0, OpResult.Ok);

            // 6. 3D vertical reach: plateau at +450 cm (4.5 m), player at 0 m horizontally 4 m away -> OutOfRange on both!
            ApplySlopeX(bx + 2, 1, 450);
            s.StandAt(TileCentre(bx + 1), TileCentre(bz + 1));
            Assert.Equal(0f, s.ClientWorld.Local.Y);
            Assert.Equal(4.5f, s.ClientWorld.Map.HeightAt(TileCentre(bx + 3), TileCentre(bz + 1)));
            AssertParity(wall, bx + 3, bz + 1, 0, OpResult.OutOfRange);

            // Lower plateau to +380 cm (3.8 m <= 4.0 m) -> Ok on both!
            ApplySlopeX(bx + 2, 1, 380);
            s.StandAt(TileCentre(bx + 1), TileCentre(bz + 1));
            AssertParity(wall, bx + 3, bz + 1, 0, OpResult.Ok);

            // 7. HUD text verification.
            Assert.Equal("Too steep", HudText.PlaceReason(s.ClientWorld, wall.Recipe, OpResult.TooSteep));
            Assert.Equal("Too steep", HudText.BuildRefused(OpResult.TooSteep));
        }

        [Fact]
        public void LineStatesAndPlaceLine_AcrossSteepAndCliffTiles_MatchBetweenClientAndServer()
        {
            var s = new SlopeSession(seed: 11);
            var (bx, bz) = s.FindOpenRect(8, 4);
            var map = s.Sim.Map;
            var corners = new short[map.CornerCols * map.CornerRows];

            // Profile across columns bx..bx+4:
            // bx+0: 0->0 (flat)
            // bx+1: 0->65 (65 cm: wall TooSteep, belt Ok)
            // bx+2: 65->220 (155 cm cliff: both TooSteep)
            // bx+3: 220->220 (flat)
            // bx+4: 220->260 (40 cm: both Ok)
            short[] colH = { 0, 0, 65, 220, 220, 260 };
            for (int cz = 0; cz < map.CornerRows; cz++)
                for (int cx = 0; cx < map.CornerCols; cx++)
                    corners[cz * map.CornerCols + cx] = colH[Math.Clamp(cx - bx, 0, colH.Length - 1)];
            s.SetRelief(corners);
            s.StandAt(TileCentre(bx + 2), TileCentre(bz + 2));

            var wall = s.Content.Building("wall_wood");
            var belt = s.Content.Building("belt_mk1");

            // Wall line across row bz.
            var wallStates = new List<(int Tx, int Tz, OpResult State)>();
            Assert.True(s.ClientWorld.LineStates(wall.Recipe, bx, bz, bx + 4, bz, wallStates, 0));
            Assert.Equal(new[] { OpResult.Ok, OpResult.TooSteep, OpResult.TooSteep, OpResult.Ok, OpResult.Ok },
                wallStates.Select(t => t.State).ToArray());

            Assert.NotEqual(0u, s.Client.PlaceLine(wall.Recipe, bx, bz, bx + 4, bz, 0));
            s.Run(10);
            foreach (var (tx, tz, state) in wallStates)
            {
                bool builtServer = s.Sim.Constructs.At(tx, tz)?.Def == wall;
                bool builtClient = s.ClientWorld.Constructs.At(tx, tz)?.Def == wall;
                Assert.Equal(state == OpResult.Ok, builtServer);
                Assert.Equal(state == OpResult.Ok, builtClient);
            }

            // Belt line across row bz + 1.
            var beltStates = new List<(int Tx, int Tz, OpResult State)>();
            Assert.True(s.ClientWorld.LineStates(belt.Recipe, bx, bz + 1, bx + 4, bz + 1, beltStates, 0));
            Assert.Equal(new[] { OpResult.Ok, OpResult.Ok, OpResult.TooSteep, OpResult.Ok, OpResult.Ok },
                beltStates.Select(t => t.State).ToArray());

            Assert.NotEqual(0u, s.Client.PlaceLine(belt.Recipe, bx, bz + 1, bx + 4, bz + 1, 0));
            s.Run(10);
            foreach (var (tx, tz, state) in beltStates)
            {
                bool builtServer = s.Sim.Constructs.At(tx, tz)?.Def == belt;
                bool builtClient = s.ClientWorld.Constructs.At(tx, tz)?.Def == belt;
                Assert.Equal(state == OpResult.Ok, builtServer);
                Assert.Equal(state == OpResult.Ok, builtClient);
            }
        }

        [Fact]
        public void BuildController_OnSlopedTerrain_AimsExactTile_ShowsTooSteepPrompt_AndRespectsConstructOcclusion()
        {
            var s = new SlopeSession(seed: 13);
            var (bx, bz) = s.FindOpenRect(8, 2);
            var map = s.Sim.Map;

            // Uniform 10° slope (+35 cm per 2 m tile along +X) across the open patch.
            var corners = new short[map.CornerCols * map.CornerRows];
            for (int cz = 0; cz < map.CornerRows; cz++)
                for (int cx = 0; cx < map.CornerCols; cx++)
                    corners[cz * map.CornerCols + cx] = (short)(Math.Clamp(cx - bx, 0, 8) * 35);
            s.SetRelief(corners);

            // Player stands near middle of slope at (bx + 4, bz).
            s.StandAt(TileCentre(bx + 4), TileCentre(bz));
            var build = new BuildController(s.Client);
            Assert.True(build.Toggle());
            var wall = s.Content.Building("wall_wood");
            build.Select(wall.Recipe);

            // 1. Aim uphill at tile (bx + 7, bz) (terrain is +1.05 m higher than player's ground).
            //    Note: a flat horizontal plane cast at player's ground height would overshoot far past bx + 7!
            int upTx = bx + 7, upTz = bz;
            float upX = TileCentre(upTx), upZ = TileCentre(upTz);
            float upY = map.HeightAt(upX, upZ);
            ViewRay.Aim(s.ClientWorld.Local, upX, upY, upZ, out s.Client.Input.YawRadians, out s.Client.Input.PitchRadians);
            build.Update(Dt, false, false);
            Assert.Equal((BuildAim.Place, upTx, upTz, OpResult.Ok), (build.Ghost.Aim, build.Ghost.Tx, build.Ghost.Tz, build.Ghost.State));

            // 2. Aim downhill at tile (bx + 1, bz) (terrain is -1.05 m lower than player's ground).
            int downTx = bx + 1, downTz = bz;
            float downX = TileCentre(downTx), downZ = TileCentre(downTz);
            float downY = map.HeightAt(downX, downZ);
            ViewRay.Aim(s.ClientWorld.Local, downX, downY, downZ, out s.Client.Input.YawRadians, out s.Client.Input.PitchRadians);
            build.Update(Dt, false, false);
            Assert.Equal((BuildAim.Place, downTx, downTz, OpResult.Ok), (build.Ghost.Aim, build.Ghost.Tx, build.Ghost.Tz, build.Ghost.State));

            // Build the downhill wall via BuildController and verify construct in front of terrain wins over terrain behind it.
            build.Update(Dt, true, false);
            s.Run(10);
            var placedWall = s.ClientWorld.Constructs.At(downTx, downTz);
            Assert.NotNull(placedWall);
            var box = AimBox.Built(s.ClientWorld.Map, placedWall!, s.ClientWorld.Constructs);
            ViewRay.Aim(s.ClientWorld.Local, box.X, box.Y, box.Z, out s.Client.Input.YawRadians, out s.Client.Input.PitchRadians);
            build.Update(Dt, false, false);
            Assert.Equal(BuildAim.Construct, build.Ghost.Aim);
            Assert.Same(placedWall, build.Ghost.Target);

            // 3. Steep tile shows red TooSteep ghost and "Wooden Wall   ·   Too steep" prompt.
            // Raise column bx + 6 by 160 cm to make tile (bx + 5, bz) a cliff.
            for (int cz = 0; cz < map.CornerRows; cz++)
                for (int cx = bx + 6; cx < map.CornerCols; cx++)
                    corners[cz * map.CornerCols + cx] += 160;
            s.SetRelief(corners);

            int steepTx = bx + 5, steepTz = bz;
            float sx = TileCentre(steepTx), sz = TileCentre(steepTz);
            ViewRay.Aim(s.ClientWorld.Local, sx, map.HeightAt(sx, sz), sz, out s.Client.Input.YawRadians, out s.Client.Input.PitchRadians);
            build.Update(Dt, false, false);
            Assert.Equal((BuildAim.Place, steepTx, steepTz, OpResult.TooSteep), (build.Ghost.Aim, build.Ghost.Tx, build.Ghost.Tz, build.Ghost.State));
            Assert.Equal("Wooden Wall   ·   Too steep", HudText.BuildPrompt(s.ClientWorld, build.Ghost, out var tone));
            Assert.Equal(PromptTone.Mismatch, tone);

            // 4. Construct behind a steep hill crest does NOT punch through the hill.
            // Put a wall on (bx + 7, bz) behind the cliff crest, stand lower on (bx + 4, bz),
            // and aim through the cliff face toward the wall's base: terrain hits first!
            var hiddenWall = s.Sim.PutUp(wall, bx + 7, bz, 0);
            s.Run(6);
            float targetX = TileCentre(bx + 7), targetZ = TileCentre(bz);
            float lowY = map.HeightAt(TileCentre(bx + 4), TileCentre(bz)) + 0.5f;
            ViewRay.Aim(s.ClientWorld.Local, targetX, lowY, targetZ, out s.Client.Input.YawRadians, out s.Client.Input.PitchRadians);
            build.Update(Dt, false, false);
            Assert.NotEqual(BuildAim.Construct, build.Ghost.Aim);
            Assert.NotSame(s.ClientWorld.Constructs.At(hiddenWall.Tx, hiddenWall.Tz), build.Ghost.Target);
        }

        [Fact]
        public void RaisedBeltDragLine_WhileStandingOnLevel2Belt_MatchesBetweenClientAndServer()
        {
            var s = new SlopeSession(seed: 17);
            var (bx, bz) = s.FindOpenRect(8, 4);
            // Flatten the patch to 0 cm (still a relief map with Relief != null!).
            var map = s.Sim.Map;
            var corners = new short[map.CornerCols * map.CornerRows];
            corners[0] = 10; // non-zero elsewhere so Relief stays non-null
            s.SetRelief(corners);

            var ramp = s.Content.Building("belt_mk1_ramp");
            var elev = s.Content.Building("belt_mk1_elevated");
            // Build 2-level ramp ladder ending at (bx + 4, bz) on level 2 (deck at 4.4 m).
            s.Sim.PutUp(ramp, bx, bz, 0);      // bx..bx+1: 0 -> 1
            s.Sim.PutUp(ramp, bx + 2, bz, 0);  // bx+2..bx+3: 1 -> 2
            s.Sim.PutUp(elev, bx + 4, bz, 0);  // bx+4: level 2
            s.Run(6);
            Assert.Equal(4, s.ClientWorld.Constructs.BeltInLevel(bx + 4, bz));

            // Stand ON TOP of Level-2 elevated belt at Y = 4.76 m (> 4 m above ground at 0 m!).
            float level2Feet = BeltNetwork.SurfaceHeight + 2f * BeltNetwork.LevelHeight;
            s.StandAt(TileCentre(bx + 4), TileCentre(bz), overrideY: level2Feet);
            Assert.Equal(level2Feet, s.ClientWorld.Local.Y, 2);

            // Drag 3 more elevated belts forward (bx+5..bx+7): client LineStates and server PlaceLine must both succeed!
            var states = new List<(int Tx, int Tz, OpResult State)>();
            Assert.True(s.ClientWorld.LineStates(elev.Recipe, bx + 5, bz, bx + 7, bz, states, 0));
            Assert.All(states, st => Assert.Equal(OpResult.Ok, st.State));

            Assert.NotEqual(0u, s.Client.PlaceLine(elev.Recipe, bx + 5, bz, bx + 7, bz, 0));
            s.Run(10);
            for (int x = bx + 5; x <= bx + 7; x++)
            {
                Assert.Equal("belt_mk1_elevated", s.Sim.Constructs.At(x, bz)?.Def.Id);
                Assert.Equal(4, s.ClientWorld.Constructs.BeltInLevel(x, bz));
            }

            // Meanwhile, standing 4.76 m up on the skybridge cannot reach down to place a ground wall at (bx + 5, bz + 1)!
            var wall = s.Content.Building("wall_wood");
            Assert.Equal(OpResult.OutOfRange, s.ClientWorld.PlaceState(wall.Recipe, bx + 5, bz + 1, 0));
            Assert.Equal(OpResult.OutOfRange, s.SendPlace(wall, bx + 5, bz + 1, 0));
        }
    }
}
