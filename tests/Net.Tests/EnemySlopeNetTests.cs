using System;
using System.Collections.Generic;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// V-12 Net &amp; grounding tests: verifies <see cref="EnemyGrounding"/> across flat, hill, valley,
    /// wall-jumping, and airborne cases, and confirms replicated enemies on a relief map keep matching
    /// X/Z and derived ground/airborne Y between server and client with unchanged protocol <c>m5.13</c>.
    /// </summary>
    public class EnemySlopeNetTests
    {
        private static WorldMap MakeOpenMap(int cols, int rows, short[]? corners = null)
        {
            var tiles = new TileType[cols * rows];
            Array.Fill(tiles, TileType.Grass);
            var map = new WorldMap
            {
                Id = $"v12_net_{cols}x{rows}",
                Name = "V12 Net Test",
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

        [Fact]
        public void EnemyGrounding_FlatMap_ReturnsZeroForGround_JumpLiftOverWall_AndAltitudeForAirborne()
        {
            var content = Shared.Content;
            var flat = MakeOpenMap(10, 10);
            Assert.Null(flat.Relief);
            var field = new ConstructField(flat);
            var wall = content.Building("wall_wood");
            field.Add(wall, 5, 5, 1, wall.Hp, 0);

            var raider = content.Enemy("barbarian");
            var hog = content.Enemy("hog_rider");
            var balloon = content.Enemy("balloon");

            Assert.Equal(0f, EnemyGrounding.GroundY(flat, 4.5f, 4.5f), 4);
            Assert.Equal(0f, EnemyGrounding.DrawnY(flat, raider, 4.5f, 4.5f, field), 4);

            // Hog Rider away from walls sits at 0; directly over wall gets JumpLift > wall.Height.
            Assert.Equal(0f, EnemyGrounding.DrawnY(flat, hog, 2.5f, 2.5f, field), 4);
            float overWallY = EnemyGrounding.DrawnY(flat, hog, TileCentre(5), TileCentre(5), field);
            Assert.True(overWallY >= wall.Height + 0.1f, $"expected Hog Rider jump lift > wall height, got {overWallY:0.00}");

            // Balloon hovers at Altitude + bob, shadow sits at +0.04 m above flat ground.
            float bob = EnemyGrounding.AirborneBob(120.0, 7);
            float balY = EnemyGrounding.DrawnY(flat, balloon, 4.5f, 4.5f, field, bob);
            Assert.Equal(balloon.Altitude + bob, balY, 4);
            float shadowWorldY = balY + EnemyGrounding.ShadowLocalY(0f, balY);
            Assert.Equal(EnemyGrounding.ShadowGroundOffset, shadowWorldY, 4);
        }

        [Fact]
        public void EnemyGrounding_HillAndValleyMap_MatchesHeightAt_AddsJumpLift_AndKeepsBalloonClearOfHills()
        {
            var content = Shared.Content;
            const int cols = 10, rows = 10;
            var corners = new short[(cols + 1) * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    // Valley at cx <= 2 (-1.8 m), slope across cx 3..6, 4.2 m hill plateau at cx >= 7.
                    corners[cz * (cols + 1) + cx] = (short)(cx <= 2 ? -180 : cx >= 7 ? 420 : -180 + (cx - 2) * 120);

            var map = MakeOpenMap(cols, rows, corners);
            var field = new ConstructField(map);
            var wall = content.Building("wall_wood");
            field.Add(wall, 8, 5, 1, wall.Hp, 0);

            var raider = content.Enemy("barbarian");
            var hog = content.Enemy("hog_rider");
            var balloon = content.Enemy("balloon");

            // Valley (-1.8 m), mid-slope, and hill plateau (+4.2 m).
            foreach (float x in new[] { TileCentre(1), TileCentre(4) + 0.5f, TileCentre(8) })
            {
                float g = map.HeightAt(x, TileCentre(2));
                Assert.Equal(g, EnemyGrounding.DrawnY(map, raider, x, TileCentre(2), field), 4);
                Assert.Equal(g + balloon.Altitude, EnemyGrounding.DrawnY(map, balloon, x, TileCentre(2), field), 4);
            }

            Assert.Equal(-1.8f, EnemyGrounding.DrawnY(map, raider, TileCentre(1), TileCentre(2), field), 4);
            Assert.Equal(4.2f, EnemyGrounding.DrawnY(map, raider, TileCentre(8), TileCentre(2), field), 4);

            // Hog Rider jumping a wall on the 4.2 m hill sits at 4.2 + JumpLift (not 0 + JumpLift!).
            float hillWallY = EnemyGrounding.DrawnY(map, hog, TileCentre(8), TileCentre(5), field);
            float jumpLift = EnemyGrounding.JumpLift(field, TileCentre(8), TileCentre(5));
            Assert.True(jumpLift > wall.Height);
            Assert.Equal(4.2f + jumpLift, hillWallY, 4);

            // Balloon hovering over the 4.2 m hill has full Altitude + bob clearance above the hill,
            // and its ground shadow sits on the hillside at 4.2 + 0.04 m.
            float bob = EnemyGrounding.AirborneBob(90.0, 3);
            float balY = EnemyGrounding.DrawnY(map, balloon, TileCentre(8), TileCentre(2), field, bob);
            Assert.Equal(4.2f + balloon.Altitude + bob, balY, 4);
            float shadowWorldY = balY + EnemyGrounding.ShadowLocalY(4.2f, balY);
            Assert.Equal(4.2f + EnemyGrounding.ShadowGroundOffset, shadowWorldY, 4);
        }

        [Fact]
        public void ReplicatedEnemies_OnReliefMap_KeepMatchingXZAndDerivedY_WithUnchangedProtocol()
        {
            Assert.Equal("m5.13", Protocol.Version);
            Assert.Equal(0xa25eccb5u, Shared.Content.ContentHash);

            var hub = new LoopbackHub();
            var server = new ServerRuntime(
                Shared.Content,
                new SimSettings { Seed = 13, MapId = WorldGenerator.SmallIsland, Raids = false, QuickStart = true },
                hub);
            var client = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada", PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 1);

            for (int i = 0; i < 12; i++) { client.Tick(); server.Tick(); }
            Assert.Equal(ClientState.Joined, client.State);
            Assert.NotNull(client.World);
            Assert.NotNull(server.World.Map.Relief);
            Assert.NotNull(client.World!.Map.Relief);
            Assert.Equal(server.World.Map.MapHash, client.World.Map.MapHash);

            // Find an open sloped non-cliff spot on Small Island seed 13.
            var map = server.World.Map;
            var spots = new List<(float X, float Z)>();
            for (int z = 5; z < map.Rows - 5 && spots.Count < 4; z++)
                for (int x = 5; x < map.Cols - 5 && spots.Count < 4; x++)
                {
                    if (map.IsSolid(x, z) || map.IsWater(x, z) || map.IsNavBlocked(x, z) || map.IsCliff(x, z)) continue;
                    int h = map.TileCenterHeightCm(x, z);
                    if (Math.Abs(h) < 40) continue;
                    float wx = TileCentre(x), wz = TileCentre(z);
                    bool farEnough = true;
                    foreach (var (sx, sz) in spots)
                        if ((wx - sx) * (wx - sx) + (wz - sz) * (wz - sz) < 9f) { farEnough = false; break; }
                    if (farEnough) spots.Add((wx, wz));
                }
            Assert.True(spots.Count >= 3, $"expected >= 3 elevated walkable tiles on Small Island seed 13, found {spots.Count}");

            string[] kinds = { "barbarian", "archer", "balloon" };
            var spawned = new List<Enemy>();
            for (int i = 0; i < kinds.Length; i++)
            {
                var (wx, wz) = spots[i];
                var e = server.World.SpawnEnemy(Shared.Content.Enemy(kinds[i]), wx, wz)!;
                // Keep stationary so we compare exact replicated snapshot coordinates without interpolation drift.
                e.Speed = 0f;
                e.BaseSpeed = 0f;
                spawned.Add(e);
            }

            // Step several ticks so multiple 10 Hz enemy snapshots reach the client.
            for (int i = 0; i < 20; i++)
            {
                foreach (var e in spawned) { e.Speed = 0f; e.BaseSpeed = 0f; }
                client.Tick();
                server.Tick();
            }

            Assert.Equal(spawned.Count, client.World.Enemies.Count);
            foreach (var sv in spawned)
            {
                ushort key = (ushort)sv.Id.Counter;
                Assert.True(client.World.Enemies.TryGetValue(key, out var cl), $"enemy {sv.Def.Id} missing on client");
                // Snapshot encodes enemy X/Z at 2 cm (0.02 m) resolution -> max quantization error is 0.02 m.
                Assert.InRange(MathF.Abs(cl!.X - sv.X), 0f, 0.025f);
                Assert.InRange(MathF.Abs(cl.Z - sv.Z), 0f, 0.025f);

                // Derived Y on client matches server ground height (and ground + Altitude for balloon).
                float svY = EnemyGrounding.DrawnY(server.World.Map, sv.Def, sv.X, sv.Z, server.World.Constructs);
                float clY = EnemyGrounding.DrawnY(client.World.Map, cl.Def, cl.X, cl.Z, client.World.Constructs);
                Assert.InRange(MathF.Abs(clY - svY), 0f, 0.05f);
                if (sv.Def.Airborne)
                    Assert.Equal(client.World.Map.HeightAt(cl.X, cl.Z) + sv.Def.Altitude, clY, 4);
                else
                    Assert.Equal(client.World.Map.HeightAt(cl.X, cl.Z), clY, 4);
            }
        }
    }
}
