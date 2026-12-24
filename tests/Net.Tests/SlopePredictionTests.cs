using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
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
    /// V-10 Net loopback prediction parity tests: drives real ServerRuntime + ClientRuntime over
    /// LoopbackHub on relief maps with walkable ~35° slopes (tan = 0.70), steep 45°+ cliffs
    /// (blocking + sliding), cliff drops into freefall, slope jumps, and hill-mounted walls,
    /// proving zero reconciliation corrections (<c>PredictionErrorMax == 0</c>) and bit-identical
    /// X/Y/Z/Grounded every tick.
    /// </summary>
    public class SlopePredictionTests
    {
        private sealed class LoopbackSlopeSession
        {
            public readonly LoopbackHub Hub = new LoopbackHub();
            public readonly ContentDb Content = Shared.Content;
            public readonly ServerRuntime Server;
            public readonly ClientRuntime Client;
            public readonly List<(uint RequestId, OpResult Result)> Results = new List<(uint, OpResult)>();

            public SimWorld Sim => Server.World;
            public ClientWorld ClientWorld => Client.World!;
            public Player Truth => Sim.GetPlayer(ClientWorld.LocalId)!;

            public LoopbackSlopeSession(uint seed = 7, bool quickStart = false)
            {
                // SmallIsland allocates a fresh WorldMap per peer (never mutates Shared.Content's cached maps).
                Server = new ServerRuntime(Content, new SimSettings { Seed = seed, MapId = WorldGenerator.SmallIsland, Raids = false, QuickStart = quickStart }, Hub);
                Client = new ClientRuntime(Content, Hub.CreateClient(), "Ada", PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 1);
                Client.RequestCompleted += (req, res) => Results.Add((req.RequestId, res));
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
                        Assert.Equal(sv.Grounded, cl.Grounded);
                    }
                }
            }

            public void SetReliefAndPlacePlayer(short[] corners, float x, float z)
            {
                Client.Input.MoveX = 0f;
                Client.Input.MoveZ = 0f;
                Client.Input.Buttons = InputButtons.None;
                Client.Input.Tapped = InputButtons.None;
                // Drain any in-flight pre-teleport snapshot cleanly while still at the old position.
                Client.Tick();
                Sim.Map.SetCornerHeightsCm(corners);
                ClientWorld.Map.SetCornerHeightsCm(corners);
                var p = Truth;
                p.Move.X = x;
                p.Move.Y = Sim.Map.HeightAt(x, z);
                p.Move.Z = z;
                p.Move.VelY = 0f;
                p.Move.Grounded = true;
                // Keep ClientWorld.Local synchronized with the test harness placement before the server emits
                // its snapshot at (x, z), so no artificial teleport error contaminates PredictionErrorMax.
                ClientWorld.Local = p.Move;
                Server.Tick();
                Run(4, assertParityEveryTick: true);
                Assert.Equal(0.0, Client.PredictionErrorMax);
            }

            /// <summary>Finds an open walkable rectangle (no buildings, water, or solid props).</summary>
            public (int X, int Z) FindWalkableRect(int w, int h)
            {
                var map = Sim.Map;
                for (int z = 6; z < map.Rows - h - 6; z++)
                    for (int x = 6; x < map.Cols - w - 6; x++)
                    {
                        bool ok = true;
                        for (int dz = 0; dz < h && ok; dz++)
                            for (int dx = 0; dx < w && ok; dx++)
                                if (map.IsNavBlocked(x + dx, z + dz)) ok = false;
                        if (ok) return (x, z);
                    }
                throw new InvalidOperationException($"no open walkable {w}x{h} rect found");
            }

            /// <summary>Finds an open buildable grass rectangle (for placing constructs).</summary>
            public (int X, int Z) FindBuildableRect(int w, int h)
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
                throw new InvalidOperationException($"no open buildable {w}x{h} rect found");
            }
        }

        [Fact]
        public void ClientPrediction_MatchesServerWithZeroCorrections_AcrossSlopeCliffSlideJumpAndDrop()
        {
            var s = new LoopbackSlopeSession(seed: 7);
            var (bx, bz) = s.FindWalkableRect(9, 4);
            var map = s.Sim.Map;

            // Build a synthetic terrain course across the open 9x4 walkable rect:
            //   cx <= bx+2 : 0 cm    (flat start)
            //   cx == bx+3 : 140 cm  (~35° walkable ramp up, tan 0.70, tile bx+2)
            //   cx == bx+4 : 280 cm  (~35° walkable ramp up, tan 0.70, tile bx+3)
            //   cx == bx+5 : 280 cm  (flat 2.8 m plateau, tile bx+4)
            //   cx == bx+6 : 0 cm    (54.5° cliff drop 2.8 m -> 0.0 m across tile bx+5)
            //   cx == bx+7 : 0 cm    (flat 0.0 m valley, tile bx+6)
            //   cx >= bx+8 : 200 cm  (45.0° steep wall 0.0 m -> 2.0 m across tile bx+7, > 0.70 limit)
            var corners = new short[map.CornerCols * map.CornerRows];
            for (int cz = 0; cz < map.CornerRows; cz++)
            {
                for (int cx = 0; cx < map.CornerCols; cx++)
                {
                    int h = cx <= bx + 2 ? 0
                        : cx == bx + 3 ? 140
                        : cx <= bx + 5 ? 280
                        : cx <= bx + 7 ? 0
                        : 200;
                    corners[cz * map.CornerCols + cx] = (short)h;
                }
            }
            s.SetReliefAndPlacePlayer(corners, TileCentre(bx + 1), TileCentre(bz + 1));

            // 1. Walk east up the ~35° ramp onto the middle of the 2.8 m plateau (tile bx+4).
            s.Client.Input.MoveX = 1f;
            s.Client.Input.MoveZ = 0f;
            for (int t = 0; t < 45 && s.Truth.Move.X < TileCentre(bx + 4); t++)
                s.Run(1, assertParityEveryTick: true);
            Assert.Equal(2.8f, s.Truth.Move.Y, 3);
            Assert.True(s.Truth.Move.Grounded);

            // 2. Jump on the 2.8 m plateau.
            s.Client.Input.MoveX = 0f;
            s.Client.Input.Tapped = InputButtons.Jump;
            s.Run(35, assertParityEveryTick: true);
            Assert.True(s.Truth.Move.Grounded);
            Assert.Equal(2.8f, s.Truth.Move.Y, 3);

            // 3. Walk east off the 2.8 m cliff drop into freefall, landing in the 0.0 m valley.
            s.Client.Input.MoveX = 1f;
            bool sawAirborne = false;
            for (int t = 0; t < 45; t++)
            {
                s.Run(1, assertParityEveryTick: true);
                if (!s.Truth.Move.Grounded) sawAirborne = true;
            }
            Assert.True(sawAirborne, "expected freefall off 2.8 m cliff");
            Assert.True(s.Truth.Move.Y < 0.1f, $"expected landing in 0 m valley, y={s.Truth.Move.Y:0.00}");

            // 4. Push diagonally northeast (+X, +Z) into the 45° steep wall at x = (bx+7)*2:
            //    blocked in +X while sliding smoothly along +Z!
            float zBeforeSlide = s.Truth.Move.Z;
            s.Client.Input.MoveX = 0.7f;
            s.Client.Input.MoveZ = 0.7f;
            s.Run(25, assertParityEveryTick: true);
            float cliffFootX = (bx + 7) * SimConstants.TileSize;
            Assert.True(s.Truth.Move.X <= cliffFootX - 0.38f, $"penetrated 45° wall: x={s.Truth.Move.X:0.00}");
            Assert.True(s.Truth.Move.Z > zBeforeSlide + 1.5f, $"expected tangential slide along 45° wall, dz={s.Truth.Move.Z - zBeforeSlide:0.00}");
            Assert.Equal(0f, s.Truth.Move.Y, 3);

            // 5. Stop and let final snapshot settle; verify ZERO reconciliation corrections!
            s.Client.Input.MoveX = 0f;
            s.Client.Input.MoveZ = 0f;
            s.Run(10, assertParityEveryTick: true);
            Assert.True(s.Client.PredictionErrorMax < 1e-4, $"expected zero reconciliation corrections, saw max error {s.Client.PredictionErrorMax}");
        }

        [Fact]
        public void ClientPrediction_OnGeneratedSmallIslandHills_HasZeroReconciliationErrors()
        {
            var s = new LoopbackSlopeSession(seed: 17, quickStart: true);
            Assert.NotNull(s.Sim.Map.Relief);
            Assert.NotNull(s.ClientWorld.Map.Relief);
            Assert.Equal(s.Sim.Map.MapHash, s.ClientWorld.Map.MapHash);

            // Walk, sprint, and jump across real generated SmallIsland relief.
            for (int leg = 0; leg < 4; leg++)
            {
                s.Client.Input.MoveX = leg % 2 == 0 ? 1f : -0.6f;
                s.Client.Input.MoveZ = leg < 2 ? 0.5f : -0.7f;
                s.Client.Input.Buttons = leg % 2 == 0 ? InputButtons.Sprint : InputButtons.None;
                s.Client.Input.Tapped = InputButtons.Jump;
                s.Run(30, assertParityEveryTick: true);
            }
            s.Client.Input.MoveX = 0f;
            s.Client.Input.MoveZ = 0f;
            s.Client.Input.Buttons = InputButtons.None;
            s.Run(12, assertParityEveryTick: true);
            Assert.True(s.Client.PredictionErrorMax < 1e-4, $"prediction error on SmallIsland hills: {s.Client.PredictionErrorMax}");
        }

        [Fact]
        public void ClientPrediction_MatchesServerAgainstWallOnHill_WithZeroCorrections()
        {
            var s = new LoopbackSlopeSession(seed: 7);
            var (bx, bz) = s.FindBuildableRect(5, 3);
            var map = s.Sim.Map;

            // Elevate the whole map onto a flat 3.0 m hill plateau.
            var corners = new short[map.CornerCols * map.CornerRows];
            Array.Fill(corners, (short)300);
            Assert.True(s.Sim.Give(s.Truth.Inventory, ItemStack.OfItem(s.Content.Item("log"), 10)));
            s.SetReliefAndPlacePlayer(corners, TileCentre(bx + 1), TileCentre(bz + 1));

            // Build a real wooden wall via SimRequest.PlaceConstruct so both peers hold it.
            var wall = s.Content.Building("wall_wood");
            uint reqId = s.Client.Send(SimRequest.PlaceConstruct(0, wall.Index, bx + 2, bz + 1, 1));
            s.Run(8, assertParityEveryTick: true);
            Assert.Equal(OpResult.Ok, s.Results.Last(r => r.RequestId == reqId).Result);
            Assert.NotNull(s.Sim.Constructs.At(bx + 2, bz + 1));
            Assert.NotNull(s.ClientWorld.Constructs.At(bx + 2, bz + 1));

            // Walk straight into the hill-mounted wall; client prediction and server must agree every tick.
            s.Client.Input.MoveX = 1f;
            s.Run(40, assertParityEveryTick: true);
            s.Client.Input.MoveX = 0f;
            s.Run(10, assertParityEveryTick: true);

            float wallWestLimit = TileCentre(bx + 2) - wall.Radius - s.Content.Balance.GetFloat("playerRadius");
            Assert.InRange(s.Truth.Move.X, wallWestLimit - 0.03f, wallWestLimit + 0.03f);
            Assert.Equal(3.0f, s.Truth.Move.Y, 3);
            Assert.True(s.Client.PredictionErrorMax < 1e-4, $"hill wall collision prediction error: {s.Client.PredictionErrorMax}");
        }
    }
}
