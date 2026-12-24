using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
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

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// V-13 Net &amp; presentation helper tests: verifies pure-C# <see cref="TerrainCombat"/> client
    /// combat-effects Y helpers on flat and relief maps (preserving exact legacy flat offsets and
    /// tracking <see cref="WorldMap.HeightAt"/> on valleys, slopes, and hills), and verifies
    /// server/client combat &amp; drop agreement on a relief map with unchanged protocol <c>m5.13</c>
    /// and content hash <c>a25eccb5</c>.
    /// </summary>
    public class TerrainCombatNetTests
    {
        private static WorldMap MakeOpenMap(int cols, int rows, short[]? corners = null)
        {
            var tiles = new TileType[cols * rows];
            Array.Fill(tiles, TileType.Grass);
            var map = new WorldMap
            {
                Id = $"v13_net_{cols}x{rows}",
                Name = "V13 Net Test",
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

        private static short[] ColumnProfile(WorldMap map, Func<int, int> heightAtCornerX)
        {
            var corners = new short[map.CornerCols * map.CornerRows];
            for (int cz = 0; cz < map.CornerRows; cz++)
                for (int cx = 0; cx < map.CornerCols; cx++)
                    corners[cz * map.CornerCols + cx] = (short)heightAtCornerX(cx);
            return corners;
        }

        [Fact]
        public void CombatEffectsYHelpers_FlatOrNullMap_ReturnExactLegacyOffsets()
        {
            var flat = MakeOpenMap(10, 10);
            Assert.Null(flat.Relief);

            foreach (var map in new WorldMap?[] { null, flat })
            {
                Assert.Equal(0f, TerrainCombat.GroundEffectY(map, 5.5f, 7.2f), 4);
                Assert.Equal(1.25f, TerrainCombat.CannonMuzzleY(map, 5.5f, 7.2f), 4);
                Assert.Equal(1.0f, TerrainCombat.HammerSparkY(map, 5.5f, 7.2f), 4);
                Assert.Equal(0.7f, TerrainCombat.CannonBlastY(map, 5.5f, 7.2f), 4);
                Assert.Equal(0f, TerrainCombat.LootGroundY(map, 5.5f, 7.2f), 4);
                Assert.Equal(0.03f, TerrainCombat.EmberFloorY(map, 5.5f, 7.2f), 4);
                Assert.Equal(0.8f, TerrainCombat.EnemyDeathPuffY(map, 5.5f, 7.2f), 4);
                Assert.Equal(6.0f, TerrainCombat.AirHitY(map, 5.5f, 7.2f, 6.0f), 4);
            }
        }

        [Fact]
        public void CombatEffectsYHelpers_ReliefMap_TrackHeightAtAcrossValleySlopeAndHill()
        {
            const int cols = 10, rows = 10;
            var corners = new short[(cols + 1) * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx <= cols; cx++)
                    // Valley at cx <= 2 (-1.8 m), slope across cx 3..6, +4.2 m hill plateau at cx >= 7.
                    corners[cz * (cols + 1) + cx] = (short)(cx <= 2 ? -180 : cx >= 7 ? 420 : -180 + (cx - 2) * 120);

            var map = MakeOpenMap(cols, rows, corners);
            Assert.NotNull(map.Relief);

            float z = TileCentre(4);
            float[] xs = { TileCentre(1), TileCentre(4) + 0.5f, TileCentre(8) };
            foreach (float x in xs)
            {
                float h = map.HeightAt(x, z);
                Assert.Equal(h, TerrainCombat.GroundEffectY(map, x, z), 4);
                Assert.Equal(h + 1.25f, TerrainCombat.CannonMuzzleY(map, x, z), 4);
                Assert.Equal(h + 1.0f, TerrainCombat.HammerSparkY(map, x, z), 4);
                Assert.Equal(h + 0.7f, TerrainCombat.CannonBlastY(map, x, z), 4);
                Assert.Equal(h, TerrainCombat.LootGroundY(map, x, z), 4);
                Assert.Equal(h + 0.03f, TerrainCombat.EmberFloorY(map, x, z), 4);
                Assert.Equal(h + 0.8f, TerrainCombat.EnemyDeathPuffY(map, x, z), 4);
                Assert.Equal(h + 6.0f, TerrainCombat.AirHitY(map, x, z, 6.0f), 4);
            }

            // Explicit spot-checks for valley (-1.8 m) and hilltop (+4.2 m).
            Assert.Equal(-1.8f, TerrainCombat.LootGroundY(map, TileCentre(1), z), 4);
            Assert.Equal(-1.77f, TerrainCombat.EmberFloorY(map, TileCentre(1), z), 4);
            Assert.Equal(5.45f, TerrainCombat.CannonMuzzleY(map, TileCentre(8), z), 4);
            Assert.Equal(5.20f, TerrainCombat.HammerSparkY(map, TileCentre(8), z), 4);
            Assert.Equal(4.90f, TerrainCombat.CannonBlastY(map, TileCentre(8), z), 4);
            Assert.Equal(4.23f, TerrainCombat.EmberFloorY(map, TileCentre(8), z), 4);
            Assert.Equal(10.2f, TerrainCombat.AirHitY(map, TileCentre(8), z, 6.0f), 4);
        }

        [Fact]
        public void ServerAndClient_OnReliefMap_AgreeOnHillOcclusionTurretLOSAndDropY_WithUnchangedProtocol()
        {
            Assert.Equal("m5.13", Protocol.Version);
            Assert.Equal(0xa25eccb5u, Shared.Content.ContentHash);

            var hub = new LoopbackHub();
            var content = Shared.Content;
            var server = new ServerRuntime(
                content,
                new SimSettings { Seed = 13, MapId = WorldGenerator.SmallIsland, Raids = false, QuickStart = true },
                hub);
            var client = new ClientRuntime(content, hub.CreateClient(), "Ada", PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 1);

            var slingEvents = new List<SlingshotFiredEvent>();
            var turretEvents = new List<TurretFiredEvent>();
            client.EventReceived += ev =>
            {
                if (ev is SlingshotFiredEvent se) slingEvents.Add(se);
                else if (ev is TurretFiredEvent te) turretEvents.Add(te);
            };

            void StepBoth(int ticks)
            {
                for (int i = 0; i < ticks; i++) { client.Tick(); server.Tick(); }
            }

            StepBoth(12);
            Assert.Equal(ClientState.Joined, client.State);
            var svWorld = server.World;
            var clWorld = client.World!;
            Assert.Equal(svWorld.Map.MapHash, clWorld.Map.MapHash);

            // Find an open 12x3 lane and install the same deterministic ridge relief on both server and client maps.
            int rx = -1, rz = -1;
            for (int z = 5; z < svWorld.Map.Rows - 8 && rx < 0; z++)
                for (int x = 5; x < svWorld.Map.Cols - 17 && rx < 0; x++)
                {
                    bool ok = true;
                    for (int dz = 0; dz < 3 && ok; dz++)
                        for (int dx = 0; dx < 12 && ok; dx++)
                        {
                            if (svWorld.Map.IsNavBlocked(x + dx, z + dz) || svWorld.Map.GetTile(x + dx, z + dz) == TileType.Yard) ok = false;
                            if (ok && CheckTile(svWorld.Map, svWorld.Constructs, x + dx, z + dz) != OpResult.Ok) ok = false;
                        }
                    if (ok) { rx = x; rz = z; }
                }
            Assert.True(rx >= 0, "expected open 12x3 lane on SmallIsland seed 13");

            // Ridge of height 4.0 m at corners rx+5..rx+6; flat 0.0 m on both sides.
            short[] ridge = ColumnProfile(svWorld.Map, cx => cx == rx + 5 || cx == rx + 6 ? 400 : 0);
            svWorld.Map.SetCornerHeightsCm(ridge);
            clWorld.Map.SetCornerHeightsCm(ridge);
            Assert.Equal(svWorld.Map.MapHash, clWorld.Map.MapHash);

            var svPlayer = svWorld.GetPlayer(clWorld.LocalId)!;
            svPlayer.ProtectedUntilTick = 0;
            svPlayer.ProtectedInYard = false;
            svPlayer.ProtectedAtPark = false;

            float laneZ = TileCentre(rz + 1);
            float westX = TileCentre(rx + 2);
            float eastX = TileCentre(rx + 8); // behind the 4.0 m ridge
            float ridgeCrestX = (rx + 5) * 2f;

            // Give slingshot + stones and place player west of the ridge.
            var sling = content.Item("slingshot");
            Assert.True(svWorld.Give(svPlayer.Hotbar, ItemStack.OfItem(sling, 1)));
            Assert.True(svWorld.Give(svPlayer.Inventory, ItemStack.OfItem(content.Item("stone"), 5)));
            svPlayer.Move = new PlayerMoveState { X = westX, Z = laneZ, Y = svWorld.Map.HeightAt(westX, laneZ), Grounded = true };

            var hidden = svWorld.SpawnEnemy(content.Enemy("barbarian"), eastX, laneZ)!;
            hidden.Speed = hidden.BaseSpeed = 0f;
            hidden.RepathTick = svWorld.Tick + 10000;

            StepBoth(10);
            int slot = clWorld.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == sling.Index).X;
            client.Input.HeldSlot = (byte)slot;
            client.Input.YawRadians = -MathF.PI / 2f; // facing East into ridge

            // 1. Slingshot fired into ridge: client receives truncated SlingshotFiredEvent (Hit == None) and enemy stays at full HP on both sides.
            slingEvents.Clear();
            client.Input.Buttons = InputButtons.Attack;
            StepBoth(4);
            client.Input.Buttons = InputButtons.None;
            StepBoth(6);

            Assert.NotEmpty(slingEvents);
            var blocked = slingEvents[0];
            Assert.Equal(SlingHit.None, blocked.Hit);
            Assert.True(blocked.ToX > westX && blocked.ToX < ridgeCrestX,
                $"expected client SlingshotFiredEvent truncated before ridge {ridgeCrestX:0.0}, got ToX={blocked.ToX:0.0}");
            Assert.Equal(hidden.MaxHp, hidden.Hp);
            Assert.Equal(255, clWorld.Enemies[(ushort)hidden.Id.Counter].Hp);

            // 2. Turret built west of the ridge does NOT fire at the hidden enemy behind the ridge.
            var turretDef = content.Building("turret");
            var turret = svWorld.Constructs.Add(turretDef, rx + 3, rz + 1, 0, turretDef.Hp, 0);
            turretEvents.Clear();
            StepBoth(20);
            Assert.Empty(turretEvents);
            Assert.Equal(hidden.MaxHp, hidden.Hp);

            // 3. Move enemy onto the clear west side (no ridge between): turret fires and both server & client see the hit and damage.
            hidden.X = TileCentre(rx + 1);
            hidden.Z = laneZ;
            StepBoth(20);
            Assert.NotEmpty(turretEvents);
            Assert.True(hidden.Hp < hidden.MaxHp);
            Assert.True(clWorld.Enemies[(ushort)hidden.Id.Counter].Hp < 255);

            // 4. Fell a Mega Giant on the ridge top (+4.0 m) so loot & Lost Parcel replicate with X/Z only,
            //    and both server and client derive the exact +4.0 m ground Y.
            float ridgeTopX = (rx + 5) * 2f + 1.0f;
            Assert.Equal(4.0f, svWorld.Map.HeightAt(ridgeTopX, laneZ), 3);
            var mega = svWorld.SpawnEnemy(content.Enemy("giant"), ridgeTopX, laneZ, mega: true)!;
            mega.Speed = mega.BaseSpeed = 0f;
            svWorld.DamageEnemy(mega, 1e6f, svPlayer);
            StepBoth(6);

            Assert.NotEmpty(clWorld.Loot);
            Assert.NotEmpty(clWorld.Bags);
            var clLoot = clWorld.Loot.Values.First();
            var clBag = clWorld.Bags.Values.First();
            Assert.Equal(4.0f, TerrainCombat.LootGroundY(clWorld.Map, clLoot.X, clLoot.Z), 3);
            Assert.Equal(4.0f, clWorld.Map.HeightAt(clBag.X, clBag.Z), 3);
        }
    }
}
