using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// V-13 deterministic Sim tests: height-aware melee (Hammer &amp; Letter Opener), Mail Cannon
    /// hill detonation &amp; 3D blast/fuse vertical rejection, hitscan (Slingshot, Stamp Shooter,
    /// Bulk Mailer) hill occlusion &amp; vertical spans, Boomerang Parcel outbound/return hill blocking
    /// &amp; vertical hits, enemy arrow hill occlusion &amp; vertical overlap, Balloon bomb detonation at
    /// <see cref="WorldMap.HeightAt"/>, turret 3D range &amp; terrain LOS (auto + operated), vertical
    /// pickup rejection &amp; ground seeding for loot/perks/death bags/Lost Parcels, flat-map parity,
    /// and zero-allocation hot-path checks.
    /// </summary>
    public class TerrainCombatTests
    {
        private const int Tps = SimConstants.TickRate;
        private const float East = -MathF.PI / 2f;
        private const float West = MathF.PI / 2f;
        private uint _nextMailId = 710000;

        private static ContentDb Db => TestContent.Db;
        private static BuildingDef TurretDef => Db.Building("turret");
        private static BuildingDef DepotDef => Db.Building("depot");
        private static ItemDef Stone => Db.Item("stone");

        private static (SimWorld World, Player Host) StartIslandDelivery(uint seed = 7, bool perkChoice = false, bool runEvents = false, string? forcedEvent = null)
        {
            var world = new SimWorld(Db, new SimSettings
            {
                Seed = seed,
                MapId = WorldGenerator.SmallIsland,
                Raids = false,
                StartingKits = false,
                PerkChoice = perkChoice,
                RunEvents = runEvents,
                ForcedEvent = forcedEvent,
            });
            var host = world.AddPlayer("host")!;
            host.MaxHp = host.Hp = 100000f;
            world.SetPlaytest(host, PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            ClearProtection(host);
            return (world, host);
        }

        private static (SimWorld World, Player Host, Player Guest) StartIslandFfa(uint seed = 13)
        {
            var world = new SimWorld(Db, new SimSettings
            {
                Seed = seed,
                Raids = false,
                StartingKits = false,
            });
            var host = world.AddPlayer("host")!;
            var guest = world.AddPlayer("guest")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, seed, RunMode.Ffa), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            SimDriver.StepTicks(world, (int)(world.Run.PhaseEndTick - world.Tick));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.Equal(RunMode.Ffa, world.Run.Mode);
            ClearProtection(host);
            ClearProtection(guest);
            return (world, host, guest);
        }

        private static void ClearProtection(Player p)
        {
            p.ProtectedUntilTick = 0;
            p.ProtectedInYard = false;
            p.ProtectedAtPark = false;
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
            ClearProtection(p);
        }

        private static byte EquipWeapon(SimWorld world, Player p, string weaponId, int stones = 0)
        {
            foreach (var e in p.Hotbar.Entries.ToList()) p.Hotbar.Remove(e.EntryId);
            var item = Db.Item(weaponId);
            Assert.True(world.Give(p.Hotbar, ItemStack.OfItem(item, 1)));
            if (stones > 0) Assert.True(world.Give(p.Inventory, ItemStack.OfItem(Stone, stones)));
            byte slot = (byte)p.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == item.Index).X;
            p.HeldSlot = slot;
            return slot;
        }

        private void GiveCannonAmmo(SimWorld world, Player p, int count)
        {
            var addr = world.Map.Destinations[0].Address;
            for (int i = 0; i < count; i++)
            {
                var stack = ItemStack.OfMail(TestContent.Mail("small", addr, _nextMailId++));
                Assert.True(world.Give(p.Hotbar, stack) || world.Give(p.Inventory, stack));
            }
        }

        private static List<SimEvent> Press(SimWorld world, Player p, InputButtons buttons, float yaw, int ticks = 1)
        {
            var seen = new List<SimEvent>();
            ushort qyaw = PlayerInput.QuantizeYaw(yaw);
            for (int i = 0; i < ticks; i++)
            {
                world.Events.Clear();
                world.QueueInput(p.Id, new PlayerInput
                {
                    Seq = p.LastQueuedSeq + 1,
                    Yaw = qyaw,
                    Buttons = buttons,
                    HeldSlot = p.HeldSlot,
                });
                world.Step();
                seen.AddRange(world.Events);
            }
            return seen;
        }

        private static Enemy SpawnStatic(SimWorld world, string kind, float x, float z, bool mega = false)
        {
            var e = world.SpawnEnemy(Db.Enemy(kind), x, z, mega)!;
            e.Speed = 0f;
            e.BaseSpeed = 0f;
            e.RepathTick = world.Tick + 10000;
            return e;
        }

        // -----------------------------------------------------------------------------------------
        // 1. Melee (Hammer & Letter Opener): cliff/terrace rejection (both directions) + slope hit
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void Melee_HammerAndLetterOpener_RejectAcrossCliffBothDirections_AndConnectOnWalkableSlope()
        {
            // A. 3.0 m cliff terrace (both directions against ground enemies).
            var (world, host) = StartIslandDelivery(seed: 7);
            var (rx, rz) = FindOpenRect(world, 8, 3);
            var map = world.Map;
            // Terrace cliff step between tile rx+2 (0 m) and tile rx+4 (3.0 m); corners <= rx+3 at 0, >= rx+4 at 300 cm.
            map.SetCornerHeightsCm(ColumnProfile(map, cx => cx <= rx + 3 ? 0 : 300));
            float z = TileCentre(rz + 1);
            float lowX = TileCentre(rx + 2) + 0.6f;   // HeightAt = 0.0 m
            float highX = TileCentre(rx + 3) + 0.6f;  // Wait: tile rx+3 slopes 0..3 m; put high on tile rx+4!
            // Place low at x = (rx + 3) * 2 - 0.4 (HeightAt = 0.0) and high at x = (rx + 4) * 2 + 0.1? Distance = 2.5 m (within HammerRange + body = 3.2 m!).
            lowX = (rx + 3) * 2f - 0.1f;              // HeightAt = 0.0 m
            highX = (rx + 4) * 2f + 0.1f;             // HeightAt = 3.0 m; horiz dist = 2.2 m <= HammerRange (2.5) + body (0.7) = 3.2 m
            Assert.Equal(0f, map.HeightAt(lowX, z), 3);
            Assert.Equal(3.0f, map.HeightAt(highX, z), 3);

            // Low attacker -> High enemy: Hammer misses.
            var highEnemy = SpawnStatic(world, "barbarian", highX, z);
            PlacePlayer(map, host, lowX, z);
            host.HeldSlot = 0;
            var hammerUp = Press(world, host, InputButtons.Attack, East).OfType<AttackEvent>().Single();
            Assert.Equal(0, hammerUp.Hits);
            Assert.Equal(highEnemy.MaxHp, highEnemy.Hp);

            // High attacker -> Low enemy: Hammer misses.
            world.DamageEnemy(highEnemy, 1e6f, null);
            var lowEnemy = SpawnStatic(world, "barbarian", lowX, z);
            PlacePlayer(map, host, highX, z);
            host.HammerReadyTick = 0;
            var hammerDown = Press(world, host, InputButtons.Attack, West).OfType<AttackEvent>().Single();
            Assert.Equal(0, hammerDown.Hits);
            Assert.Equal(lowEnemy.MaxHp, lowEnemy.Hp);

            // Shop melee (Letter Opener): horizontal dist 1.8 m <= Letter Opener range (1.8) + body (0.7) = 2.5 m.
            // Use sharp step between corner rx+3 (0) and rx+4 (300 cm); test at lowX = (rx+3)*2 - 0.1 (0 m) vs highX = (rx+4)*2 - 0.2 (2.7 m).
            float nearHighX = (rx + 4) * 2f - 0.2f;
            Assert.True(map.HeightAt(nearHighX, z) >= 2.5f);
            EquipWeapon(world, host, "letter_opener");
            world.DamageEnemy(lowEnemy, 1e6f, null);

            var openerTargetHigh = SpawnStatic(world, "barbarian", nearHighX, z);
            PlacePlayer(map, host, lowX, z);
            var openerUp = Press(world, host, InputButtons.Attack, East).OfType<WeaponFiredEvent>().Single();
            Assert.Equal(0, openerUp.Hits);
            Assert.Equal(openerTargetHigh.MaxHp, openerTargetHigh.Hp);

            world.DamageEnemy(openerTargetHigh, 1e6f, null);
            var openerTargetLow = SpawnStatic(world, "barbarian", lowX, z);
            PlacePlayer(map, host, nearHighX, z);
            SimDriver.StepTicks(world, 15);
            var openerDown = Press(world, host, InputButtons.Attack, West).OfType<WeaponFiredEvent>().Single();
            Assert.Equal(0, openerDown.Hits);
            Assert.Equal(openerTargetLow.MaxHp, openerTargetLow.Hp);

            // B. FFA rival targets across 3.0 m cliff (both Hammer and Letter Opener, both directions).
            var (ffaWorld, ffaHost, ffaGuest) = StartIslandFfa(seed: 13);
            var (fx, fz) = FindOpenRect(ffaWorld, 8, 3);
            var ffaMap = ffaWorld.Map;
            ffaMap.SetCornerHeightsCm(ColumnProfile(ffaMap, cx => cx <= fx + 3 ? 0 : 300));
            float fza = TileCentre(fz + 1);
            float fLowX = (fx + 3) * 2f - 0.1f;
            float fHighX = (fx + 4) * 2f - 0.2f; // horiz 1.9 m, HeightAt = 2.7 m (delta > 1.8 m)
            PlacePlayer(ffaMap, ffaHost, fLowX, fza);
            PlacePlayer(ffaMap, ffaGuest, fHighX, fza);
            ffaHost.HeldSlot = 0;
            Assert.Equal(0, Press(ffaWorld, ffaHost, InputButtons.Attack, East).OfType<AttackEvent>().Single().Hits);
            Assert.Equal(ffaGuest.MaxHp, ffaGuest.Hp);

            EquipWeapon(ffaWorld, ffaHost, "letter_opener");
            Assert.Equal(0, Press(ffaWorld, ffaHost, InputButtons.Attack, East).OfType<WeaponFiredEvent>().Single().Hits);
            Assert.Equal(ffaGuest.MaxHp, ffaGuest.Hp);

            // Swap directions (high -> low).
            PlacePlayer(ffaMap, ffaHost, fHighX, fza);
            PlacePlayer(ffaMap, ffaGuest, fLowX, fza);
            SimDriver.StepTicks(ffaWorld, 15);
            Assert.Equal(0, Press(ffaWorld, ffaHost, InputButtons.Attack, West).OfType<WeaponFiredEvent>().Single().Hits);
            Assert.Equal(ffaGuest.MaxHp, ffaGuest.Hp);

            // C. Walkable ~30° slope (115 cm per 2 m tile, grade = 0.575 <= 0.70): melee connects uphill & downhill!
            var (slopeWorld, slopeHost) = StartIslandDelivery(seed: 7);
            var (sx, sz) = FindOpenRect(slopeWorld, 8, 3);
            var slopeMap = slopeWorld.Map;
            slopeMap.SetCornerHeightsCm(ColumnProfile(slopeMap, cx => Math.Clamp(cx - sx, 0, 6) * 115));
            float sza = TileCentre(sz + 1);
            float downX = TileCentre(sx + 2);
            float upX = downX + 1.8f; // Δy ≈ 1.04 m <= MeleeVerticalReach (1.8 m)
            Assert.InRange(slopeMap.HeightAt(upX, sza) - slopeMap.HeightAt(downX, sza), 0.9f, 1.2f);

            // Uphill Hammer + Letter Opener connect.
            var slopeEnemy = SpawnStatic(slopeWorld, "barbarian", upX, sza);
            PlacePlayer(slopeMap, slopeHost, downX, sza);
            slopeHost.HeldSlot = 0;
            Assert.Equal(1, Press(slopeWorld, slopeHost, InputButtons.Attack, East).OfType<AttackEvent>().Single().Hits);
            Assert.True(slopeEnemy.Hp < slopeEnemy.MaxHp);

            float hpAfterHammer = slopeEnemy.Hp;
            EquipWeapon(slopeWorld, slopeHost, "letter_opener");
            Assert.Equal(1, Press(slopeWorld, slopeHost, InputButtons.Attack, East).OfType<WeaponFiredEvent>().Single().Hits);
            Assert.True(slopeEnemy.Hp < hpAfterHammer);

            // Downhill Letter Opener connects.
            float hpBeforeDown = slopeEnemy.Hp;
            slopeEnemy.X = downX;
            slopeEnemy.Z = sza;
            slopeEnemy.RecordPosition();
            PlacePlayer(slopeMap, slopeHost, upX, sza);
            SimDriver.StepTicks(slopeWorld, 15);
            Assert.Equal(1, Press(slopeWorld, slopeHost, InputButtons.Attack, West).OfType<WeaponFiredEvent>().Single().Hits);
            Assert.True(slopeEnemy.Hp < hpBeforeDown);
        }

        // -----------------------------------------------------------------------------------------
        // 2. Mail Cannon: hill stop/detonation + proximity fuse & AoE vertical rejection
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void MailCannon_StopsAndDetonatesOnHill_AndRejectsVerticalFuseAndBlastAcrossCliff()
        {
            // A. Shooting into a rising 4.0 m ridge stops and detonates at the hillside, sparing enemy behind ridge and on top.
            var (world, host) = StartIslandDelivery(seed: 7);
            var (rx, rz) = FindOpenRect(world, 12, 3);
            var map = world.Map;
            // Flat at rx..rx+2 (0 m), steep ridge at rx+4..rx+5 (4.0 m), flat valley beyond at rx+7+ (0 m).
            map.SetCornerHeightsCm(ColumnProfile(map, cx =>
                cx == rx + 4 || cx == rx + 5 ? 400 : 0));
            float z = TileCentre(rz + 1);
            float shooterX = TileCentre(rx + 1);
            float behindX = TileCentre(rx + 7);
            float topX = (rx + 4) * 2f + 1.0f; // middle of 4.0 m plateau
            Assert.Equal(0f, map.HeightAt(shooterX, z), 3);
            Assert.Equal(4.0f, map.HeightAt(topX, z), 3);
            Assert.Equal(0f, map.HeightAt(behindX, z), 3);

            var behindEnemy = SpawnStatic(world, "barbarian", behindX, z);
            var topEnemy = SpawnStatic(world, "barbarian", topX, z);
            PlacePlayer(map, host, shooterX, z);
            GiveCannonAmmo(world, host, 3);

            var evs = Press(world, host, InputButtons.AltAttack, East);
            for (int t = 0; t < Tps && !evs.OfType<BlastEvent>().Any(); t++)
            {
                world.Events.Clear();
                world.Step();
                evs.AddRange(world.Events);
            }
            var blast = evs.OfType<BlastEvent>().Single();
            // Shot left at y = 1.2 m from shooterX; ridge rises from 0 at cx=rx+3 to 4.0 m at cx=rx+4, so impact is before cx=rx+4.
            Assert.True(blast.X > shooterX && blast.X < (rx + 4) * 2f,
                $"expected cannon shot to stop on hillside between {shooterX:0.0} and {(rx + 4) * 2f:0.0}, blasted at {blast.X:0.0}");
            Assert.Equal(0, blast.Hits);
            Assert.Equal(behindEnemy.MaxHp, behindEnemy.Hp);
            Assert.Equal(topEnemy.MaxHp, topEnemy.Hp);

            // B. Shooting horizontally off a 4.0 m cliff over a valley enemy: no proximity fuse and no blast hit!
            var (cliffWorld, cliffHost) = StartIslandDelivery(seed: 7);
            var (cx0, cz0) = FindOpenRect(cliffWorld, 12, 3);
            var cliffMap = cliffWorld.Map;
            cliffMap.SetCornerHeightsCm(ColumnProfile(cliffMap, cx => cx <= cx0 + 3 ? 400 : 0));
            float cz = TileCentre(cz0 + 1);
            float cliffShooterX = TileCentre(cx0 + 1); // 4.0 m high (launchY = 5.2 m)
            float valleyTargetX = TileCentre(cx0 + 6); // 0.0 m valley
            Assert.Equal(4.0f, cliffMap.HeightAt(cliffShooterX, cz), 3);
            Assert.Equal(0.0f, cliffMap.HeightAt(valleyTargetX, cz), 3);

            var valleyEnemy = SpawnStatic(cliffWorld, "barbarian", valleyTargetX, cz);
            PlacePlayer(cliffMap, cliffHost, cliffShooterX, cz);
            GiveCannonAmmo(cliffWorld, cliffHost, 3);

            var cliffEvs = Press(cliffWorld, cliffHost, InputButtons.AltAttack, East);
            for (int t = 0; t < 2 * Tps && !cliffEvs.OfType<BlastEvent>().Any(); t++)
            {
                cliffWorld.Events.Clear();
                cliffWorld.Step();
                cliffEvs.AddRange(cliffWorld.Events);
            }
            var overBlast = cliffEvs.OfType<BlastEvent>().Single();
            Assert.True(overBlast.X > valleyTargetX + 2f,
                $"shot at y=5.2 m should not fuse on valley enemy at y=0 (blasted at {overBlast.X:0.0} vs enemy {valleyTargetX:0.0})");
            Assert.Equal(valleyEnemy.MaxHp, valleyEnemy.Hp);

            // C. AoE vertical rejection: blast right at the cliff lip (y = 4.0, blastY = 5.2) does NOT splash an enemy at cliff base (y = 0.0).
            var cliffEdgeEnemy = SpawnStatic(cliffWorld, "barbarian", (cx0 + 3) * 2f - 0.1f, cz);
            var cliffBaseEnemy = SpawnStatic(cliffWorld, "barbarian", (cx0 + 4) * 2f + 0.1f, cz);
            // Horizontal spacing between edge and base is 2.2 m (inside CannonBlastRadius 2.0 + Radius 0.4 = 2.4 m!).
            Assert.Equal(4.0f, cliffMap.HeightAt(cliffEdgeEnemy.X, cz), 3);
            Assert.Equal(0.0f, cliffMap.HeightAt(cliffBaseEnemy.X, cz), 3);
            cliffHost.CannonReadyTick = 0;
            PlacePlayer(cliffMap, cliffHost, cliffShooterX, cz);

            var aoeEvs = Press(cliffWorld, cliffHost, InputButtons.AltAttack, East);
            for (int t = 0; t < Tps && !aoeEvs.OfType<BlastEvent>().Any(); t++)
            {
                cliffWorld.Events.Clear();
                cliffWorld.Step();
                aoeEvs.AddRange(cliffWorld.Events);
            }
            Assert.True(cliffEdgeEnemy.Hp < cliffEdgeEnemy.MaxHp, "cliff-top enemy should take cannon hit");
            Assert.Equal(cliffBaseEnemy.MaxHp, cliffBaseEnemy.Hp);
        }

        // -----------------------------------------------------------------------------------------
        // 3. Hitscan weapons (Slingshot, Stamp Shooter, Bulk Mailer): hill occlusion & vertical span
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void HitscanWeapons_SlingshotStampShooterBulkMailer_OccludedByHill_TruncateRay_AndCheckVerticalSpan()
        {
            var (world, host) = StartIslandDelivery(seed: 7);
            var (rx, rz) = FindOpenRect(world, 12, 3);
            var map = world.Map;
            // 3.5 m hill ridge across corner rx+4..rx+5 between shooter at rx+1 and enemy at rx+7 (horiz dist 12 m).
            map.SetCornerHeightsCm(ColumnProfile(map, cx => cx == rx + 4 || cx == rx + 5 ? 350 : 0));
            float z = TileCentre(rz + 1);
            float shooterX = TileCentre(rx + 1);
            float enemyX = TileCentre(rx + 7);
            float ridgeCrestX = (rx + 4) * 2f;

            var enemy = SpawnStatic(world, "barbarian", enemyX, z);
            PlacePlayer(map, host, shooterX, z);

            // Slingshot: blocked by hill, ray truncated at hillside.
            EquipWeapon(world, host, "slingshot", stones: 5);
            var slingEv = Press(world, host, InputButtons.Attack, East).OfType<SlingshotFiredEvent>().Single();
            Assert.Equal(SlingHit.None, slingEv.Hit);
            Assert.True(slingEv.ToX > shooterX && slingEv.ToX < ridgeCrestX,
                $"slingshot ray should truncate on hillside before {ridgeCrestX:0.0}, got ToX={slingEv.ToX:0.0}");
            Assert.Equal(enemy.MaxHp, enemy.Hp);

            // Stamp Shooter: blocked by hill, ray truncated at hillside.
            EquipWeapon(world, host, "stamp_shooter", stones: 5);
            var stampEv = Press(world, host, InputButtons.Attack, East).OfType<WeaponFiredEvent>().Single();
            Assert.Equal(0, stampEv.Hits);
            Assert.Single(stampEv.Rays);
            Assert.Equal(SlingHit.None, stampEv.Rays[0].Hit);
            Assert.True(stampEv.Rays[0].ToX > shooterX && stampEv.Rays[0].ToX < ridgeCrestX);
            Assert.Equal(enemy.MaxHp, enemy.Hp);

            // Bulk Mailer: all 5 spread pellets blocked by hill and truncated.
            EquipWeapon(world, host, "bulk_mailer", stones: 5);
            // Move enemy closer (rx+6, dist 10 m <= Bulk Mailer range 12 m) behind the ridge.
            enemy.X = TileCentre(rx + 6);
            enemy.RecordPosition();
            var bulkEv = Press(world, host, InputButtons.Attack, East).OfType<WeaponFiredEvent>().Single();
            Assert.Equal(0, bulkEv.Hits);
            Assert.Equal(5, bulkEv.Rays.Count);
            Assert.All(bulkEv.Rays, r =>
            {
                Assert.Equal(SlingHit.None, r.Hit);
                Assert.True(r.ToX > shooterX && r.ToX < ridgeCrestX + 0.25f);
            });
            Assert.Equal(enemy.MaxHp, enemy.Hp);

            // Vertical body span check: shooter on 4.0 m plateau firing horizontally over a 0.0 m valley misses ground enemy,
            // hits an enemy standing on the same 4.0 m plateau, and hits an open airborne Balloon!
            var (vWorld, vHost) = StartIslandDelivery(seed: 7);
            var (vx, vz) = FindOpenRect(vWorld, 12, 3);
            var vMap = vWorld.Map;
            vMap.SetCornerHeightsCm(ColumnProfile(vMap, cx => cx <= vx + 4 ? 400 : 0));
            float vza = TileCentre(vz + 1);
            float hiShooterX = TileCentre(vx + 1); // y = 4.0, shotY = 5.2
            float loEnemyX = TileCentre(vx + 6);   // y = 0.0, span [0.0, 1.9]
            var loEnemy = SpawnStatic(vWorld, "barbarian", loEnemyX, vza);
            PlacePlayer(vMap, vHost, hiShooterX, vza);

            EquipWeapon(vWorld, vHost, "slingshot", stones: 5);
            Assert.Equal(SlingHit.None, Press(vWorld, vHost, InputButtons.Attack, East).OfType<SlingshotFiredEvent>().Single().Hit);
            Assert.Equal(loEnemy.MaxHp, loEnemy.Hp);

            EquipWeapon(vWorld, vHost, "stamp_shooter", stones: 5);
            Assert.Equal(0, Press(vWorld, vHost, InputButtons.Attack, East).OfType<WeaponFiredEvent>().Single().Hits);
            Assert.Equal(loEnemy.MaxHp, loEnemy.Hp);

            EquipWeapon(vWorld, vHost, "bulk_mailer", stones: 5);
            Assert.Equal(0, Press(vWorld, vHost, InputButtons.Attack, East).OfType<WeaponFiredEvent>().Single().Hits);
            Assert.Equal(loEnemy.MaxHp, loEnemy.Hp);

            // Same-level enemy on the 4.0 m plateau IS hit by Stamp Shooter.
            var hiEnemy = SpawnStatic(vWorld, "barbarian", TileCentre(vx + 3), vza);
            SimDriver.StepTicks(vWorld, 15);
            EquipWeapon(vWorld, vHost, "stamp_shooter", stones: 5);
            Assert.Equal(1, Press(vWorld, vHost, InputButtons.Attack, East).OfType<WeaponFiredEvent>().Single().Hits);
            Assert.True(hiEnemy.Hp < hiEnemy.MaxHp);
            vWorld.DamageEnemy(hiEnemy, 1e6f, null);

            // Airborne Balloon over open valley (ground = 0, Altitude = 6.0 -> aimY = 7.0) IS hit by Slingshot.
            var balloon = SpawnStatic(vWorld, "balloon", loEnemyX, vza);
            EquipWeapon(vWorld, vHost, "slingshot", stones: 5);
            vHost.SlingReadyTick = 0;
            var airEv = Press(vWorld, vHost, InputButtons.Attack, East).OfType<SlingshotFiredEvent>().Single();
            Assert.Equal(SlingHit.Air, airEv.Hit);
            Assert.True(balloon.Hp < balloon.MaxHp);

            // Tall 12 m mountain ridge between low shooter (y = 0) and Balloon (y = 6.0) occludes 3D LOS!
            vMap.SetCornerHeightsCm(ColumnProfile(vMap, cx => cx == vx + 4 ? 1200 : 0));
            PlacePlayer(vMap, vHost, TileCentre(vx + 1), vza);
            float balHpBefore = balloon.Hp;
            vHost.SlingReadyTick = 0;
            var blockedAir = Press(vWorld, vHost, InputButtons.Attack, East).OfType<SlingshotFiredEvent>().Single();
            Assert.Equal(SlingHit.None, blockedAir.Hit);
            Assert.Equal(balHpBefore, balloon.Hp);
        }

        // -----------------------------------------------------------------------------------------
        // 4. Boomerang Parcel: outbound hill turn-back, return hill stop, vertical overlap check
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void BoomerangParcel_BouncesOffHillOutbound_BlocksReturnThroughHill_AndRequiresVerticalOverlap()
        {
            // A. Outbound bounce off a 4.0 m hill: enemy behind hill is unharmed, boomerang turns back before crest.
            var (world, host) = StartIslandDelivery(seed: 7);
            var (rx, rz) = FindOpenRect(world, 12, 3);
            var map = world.Map;
            map.SetCornerHeightsCm(ColumnProfile(map, cx => cx == rx + 4 || cx == rx + 5 ? 400 : 0));
            float z = TileCentre(rz + 1);
            float shooterX = TileCentre(rx + 1);
            float behindX = TileCentre(rx + 7);
            float ridgeCrestX = (rx + 4) * 2f;

            var behindEnemy = SpawnStatic(world, "barbarian", behindX, z);
            PlacePlayer(map, host, shooterX, z);
            EquipWeapon(world, host, "boomerang_parcel");

            var evs = Press(world, host, InputButtons.Attack, East);
            for (int t = 0; t < 2 * Tps && world.Boomerangs.Count > 0; t++)
            {
                world.Events.Clear();
                world.Step();
                evs.AddRange(world.Events);
            }
            var retEv = evs.OfType<BoomerangEvent>().First(e => e.Stage == BoomerangStage.Return);
            Assert.True(retEv.X > shooterX && retEv.X < ridgeCrestX,
                $"boomerang should reverse on hillside before {ridgeCrestX:0.0}, reversed at {retEv.X:0.0}");
            Assert.Equal(behindEnemy.MaxHp, behindEnemy.Hp);
            Assert.Empty(world.Boomerangs);

            // B. Vertical overlap rejection: throwing horizontally from 4.0 m cliff over valley enemy misses valley enemy,
            //    while hitting a same-elevation cliff enemy.
            var (cWorld, cHost) = StartIslandDelivery(seed: 7);
            var (cx0, cz0) = FindOpenRect(cWorld, 12, 3);
            var cMap = cWorld.Map;
            cMap.SetCornerHeightsCm(ColumnProfile(cMap, cx => cx <= cx0 + 3 ? 400 : 0));
            float cz = TileCentre(cz0 + 1);
            float cliffX = TileCentre(cx0 + 1);
            float sameLevelX = TileCentre(cx0 + 2) + 0.5f;
            float valleyX = TileCentre(cx0 + 6);

            var sameEnemy = SpawnStatic(cWorld, "barbarian", sameLevelX, cz);
            var valleyEnemy = SpawnStatic(cWorld, "barbarian", valleyX, cz);
            PlacePlayer(cMap, cHost, cliffX, cz);
            EquipWeapon(cWorld, cHost, "boomerang_parcel");

            Press(cWorld, cHost, InputButtons.Attack, East);
            SimDriver.StepTicks(cWorld, 3 * Tps);
            Assert.True(sameEnemy.Hp < sameEnemy.MaxHp, "same-elevation enemy should be hit by boomerang");
            Assert.Equal(valleyEnemy.MaxHp, valleyEnemy.Hp);

            // C. Return path blocked when terrain rises above the return line.
            var (rWorld, rHost) = StartIslandDelivery(seed: 7);
            var (bx, bz) = FindOpenRect(rWorld, 14, 3);
            var rMap = rWorld.Map;
            // Flat east lane at z = bz+1 (0 m), ridge at z = bz+3 (4.0 m), pit behind ridge at z = bz+5 (0 m).
            var corners = new short[rMap.CornerCols * rMap.CornerRows];
            for (int rcz = 0; rcz < rMap.CornerRows; rcz++)
                for (int rcx = 0; rcx < rMap.CornerCols; rcx++)
                    corners[rcz * rMap.CornerCols + rcx] = (short)(rcz == bz + 3 ? 400 : 0);
            rMap.SetCornerHeightsCm(corners);

            float laneZ = TileCentre(bz + 1);
            float pitZ = TileCentre(bz + 4);
            // Verify bz+4 is in bounds; use bz+3 ridge only if room.
            if (bz + 4 < rMap.Rows - 2)
            {
                PlacePlayer(rMap, rHost, TileCentre(bx + 1), laneZ);
                EquipWeapon(rWorld, rHost, "boomerang_parcel");
                Press(rWorld, rHost, InputButtons.Attack, East);
                // Step until boomerang is well outbound (x > bx+5) and returning.
                for (int t = 0; t < Tps && rWorld.Boomerangs.Count > 0 && !rWorld.Boomerangs[0].Returning; t++)
                    rWorld.Step();
                Assert.Single(rWorld.Boomerangs);
                // Put an enemy in the pit behind the ridge and move the thrower behind the ridge so return crosses the 4.0 m ridge.
                var pitEnemy = SpawnStatic(rWorld, "barbarian", TileCentre(bx + 3), pitZ);
                PlacePlayer(rMap, rHost, TileCentre(bx + 1), pitZ);
                var retEvs = new List<SimEvent>();
                for (int t = 0; t < 2 * Tps && rWorld.Boomerangs.Count > 0; t++)
                {
                    rWorld.Events.Clear();
                    rWorld.Step();
                    retEvs.AddRange(rWorld.Events);
                }
                var goneEv = retEvs.OfType<BoomerangEvent>().Single(e => e.Stage == BoomerangStage.Gone);
                // Boomerang stopped on the north side of the 4.0 m ridge (z < (bz+3)*2), never reaching the thrower or pit enemy.
                Assert.True(goneEv.Z < (bz + 3) * 2f, $"return path should stop at ridge z={(bz + 3) * 2f:0.0}, stopped at {goneEv.Z:0.0}");
                Assert.Equal(pitEnemy.MaxHp, pitEnemy.Hp);
            }
        }

        // -----------------------------------------------------------------------------------------
        // 5. Enemy arrows (hill occlusion + vertical overlap) & Balloon bombs at HeightAt
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void EnemyArrows_OccludedByHill_CheckVerticalOverlap_AndBalloonBombsDetonateAtHeightAt()
        {
            // A. Archer arrow occluded by a 4.0 m ridge between Archer and Player.
            var (world, host) = StartIslandDelivery(seed: 7);
            var (rx, rz) = FindOpenRect(world, 12, 3);
            var map = world.Map;
            map.SetCornerHeightsCm(ColumnProfile(map, cx => cx == rx + 4 || cx == rx + 5 ? 400 : 0));
            float z = TileCentre(rz + 1);
            float archerX = TileCentre(rx + 1);
            float playerX = TileCentre(rx + 6); // 10 m east (< Archer attackRange 15 m)
            float ridgeCrestX = (rx + 4) * 2f;

            host.MaxHp = host.Hp = 100f;
            PlacePlayer(map, host, playerX, z);
            var archer = SpawnStatic(world, "archer", archerX, z);

            EnemyShotEvent? shotEv = null;
            for (int t = 0; t < 3 * Tps; t++)
            {
                world.Events.Clear();
                world.Step();
                shotEv ??= world.Events.OfType<EnemyShotEvent>().FirstOrDefault(e => e.Kind == EnemyShotKind.Arrow);
                if (shotEv != null && world.EnemyArrows.Count == 0) break;
            }
            Assert.NotNull(shotEv);
            Assert.True(shotEv!.ToX > archerX && shotEv.ToX < ridgeCrestX,
                $"arrow tracer should stop on hillside before {ridgeCrestX:0.0}, got ToX={shotEv.ToX:0.0}");
            Assert.Equal(100f, host.Hp);

            // B. Archer arrow vertical overlap: arrow fired level at Player A (y = 0) passes cleanly under Player B at y = 4.0.
            var (vWorld, pA) = StartIslandDelivery(seed: 7);
            var pB = vWorld.AddPlayer("guest")!;
            pA.MaxHp = pA.Hp = 100f;
            pB.MaxHp = pB.Hp = 100f;
            var (vx, vz) = FindOpenRect(vWorld, 12, 3);
            var vMap = vWorld.Map;
            // Mild non-zero relief away from the test lane so Relief != null while the lane itself stays at 0.0 m.
            vMap.SetCornerHeightsCm(ColumnProfile(vMap, cx => cx == 0 ? 50 : 0));
            float vza = TileCentre(vz + 1);
            float vArcherX = TileCentre(vx + 1);
            float pBX = TileCentre(vx + 3);
            float pAX = TileCentre(vx + 5);
            PlacePlayer(vMap, pA, pAX, vza);
            PlacePlayer(vMap, pB, pBX, vza, overrideY: 4.0f);
            // Aim Archer explicitly at pA so arrow flies level at y = 1.2 m right under pB (at y = 4.0 m).
            var vArcher = SpawnStatic(vWorld, "archer", vArcherX, vza);
            vArcher.Target = pA.Id;
            vArcher.SeenX = vArcherX;
            vArcher.SeenZ = vza;

            bool pAHit = false;
            for (int t = 0; t < 3 * Tps; t++)
            {
                // Keep pB hovering at y = 4.0 m on the flight path (simulating standing on a bridge/ledge).
                pB.Move.X = pBX; pB.Move.Z = vza; pB.Move.Y = 4.0f; pB.Move.VelY = 0f; pB.Move.Grounded = true;
                vArcher.Target = pA.Id;
                vWorld.Step();
                if (pA.Hp < 100f) { pAHit = true; break; }
            }
            Assert.True(pAHit, "arrow should reach ground target pA");
            Assert.Equal(100f, pB.Hp);

            // C. Balloon bomb detonation at HeightAt: damages Depot & Player on a 4.0 m hill, spares cliff-separated Depot & Player.
            var (bWorld, bHost) = StartIslandDelivery(seed: 7);
            var (bx, bz) = FindOpenRect(bWorld, 10, 3);
            var bMap = bWorld.Map;
            bMap.SetCornerHeightsCm(ColumnProfile(bMap, cx => cx <= bx + 4 ? 0 : 400));
            var hillDepot = bWorld.Constructs.Add(DepotDef, bx + 6, bz, 0, DepotDef.Hp, 0);
            var lowDepot = bWorld.Constructs.Add(DepotDef, bx + 1, bz, 0, DepotDef.Hp, 0);
            Assert.Equal(4.0f, ConstructHeight.ConstructBaseY(bMap, hillDepot), 3);
            Assert.Equal(0.0f, ConstructHeight.ConstructBaseY(bMap, lowDepot), 3);

            // Bomb detonating on the 4.0 m hill hits hillDepot and a player on the hill.
            bHost.MaxHp = bHost.Hp = 100f;
            PlacePlayer(bMap, bHost, hillDepot.CentreX, hillDepot.CentreZ);
            var hillBalloon = bWorld.SpawnEnemy(Db.Enemy("balloon"), hillDepot.CentreX, hillDepot.CentreZ)!;
            SimDriver.StepTicks(bWorld, 3 * Tps);
            Assert.True(hillDepot.Hp < DepotDef.Hp, "balloon bomb at HeightAt=4.0 should damage hill depot");
            Assert.True(bHost.Hp < 100f, "balloon bomb at HeightAt=4.0 should damage player on hill");
            Assert.Equal(DepotDef.Hp, lowDepot.Hp);
            bWorld.DamageEnemy(hillBalloon, 1e6f, null);

            // Bomb detonating at the cliff top lip (y = 4.0) right above a low player (y ≈ 0.1) & low construct spares them!
            bHost.Hp = 100f;
            var edgeTarget = bWorld.Constructs.Add(TurretDef, bx + 5, bz + 1, 0, TurretDef.Hp, 0);
            Assert.Equal(4.0f, ConstructHeight.ConstructBaseY(bMap, edgeTarget), 3);
            // Corner bx+4 is 0 cm, bx+5 is 400 cm: at x = (bx+4)*2 + 0.05, HeightAt ≈ 0.10 m;
            // bomb at (bx+5)*2 + 0.1 has HeightAt = 4.0 m, horiz dist to bHost = 2.05 m <= reach 2.4 m!
            PlacePlayer(bMap, bHost, (bx + 4) * 2f + 0.05f, TileCentre(bz + 1));
            Assert.InRange(bHost.Move.Y, 0f, 0.25f);
            var lipBalloon = bWorld.SpawnEnemy(Db.Enemy("balloon"), edgeTarget.CentreX, edgeTarget.CentreZ)!;
            lipBalloon.MaxHp = lipBalloon.Hp = 100000f;
            lipBalloon.X = (bx + 5) * 2f + 0.25f; // dx to edgeTarget.CentreX = 0.75 <= AttackRange (0.8), horiz dist to bHost = 2.20 <= reach (2.4)
            lipBalloon.Z = TileCentre(bz + 1);
            lipBalloon.Speed = lipBalloon.BaseSpeed = 0f;
            int edgeHpBefore = edgeTarget.Hp;
            SimDriver.StepTicks(bWorld, 3 * Tps);
            Assert.True(edgeTarget.Hp < edgeHpBefore, "balloon bomb at y=4.0 should damage cliff-top turret");
            Assert.Equal(100f, bHost.Hp);
        }

        // -----------------------------------------------------------------------------------------
        // 6. Turret 3D range & terrain LOS (auto + operated)
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void Turret_AutoAndOperated_BlockedByHillRidge_AndRespects3DRange()
        {
            // A. Auto turret terrain LOS: blocked by 4.0 m ridge east, fires at clear enemy west.
            var (world, host) = StartIslandDelivery(seed: 7);
            var (rx, rz) = FindOpenRect(world, 12, 3);
            var map = world.Map;
            int turretTx = rx + 6, turretTz = rz + 1;
            // Ridge east of turret at corners rx+8..rx+9 (4.0 m high); clear west of turret (0 m).
            map.SetCornerHeightsCm(ColumnProfile(map, cx => cx == rx + 8 || cx == rx + 9 ? 400 : 0));

            var turret = world.Constructs.Add(TurretDef, turretTx, turretTz, 0, TurretDef.Hp, 0);
            Assert.Equal(0f, ConstructHeight.ConstructBaseY(map, turret), 3);

            // Hidden enemy 10 m east behind the 4.0 m ridge (well within 18 m range).
            var hidden = SpawnStatic(world, "barbarian", turret.CentreX + 10f, turret.CentreZ);
            SimDriver.StepTicks(world, Tps);
            Assert.Equal(0, world.TurretShots);
            Assert.Equal(hidden.MaxHp, hidden.Hp);

            // Visible enemy 11 m west (farther horizontally than hidden, clear LOS!): turret shoots ONLY visible.
            var visible = SpawnStatic(world, "barbarian", turret.CentreX - 11f, turret.CentreZ);
            world.Events.Clear();
            world.Step();
            var shot = world.Events.OfType<TurretFiredEvent>().Single();
            Assert.Equal(visible.X, shot.TargetX, 2);
            Assert.True(visible.Hp < visible.MaxHp);
            Assert.Equal(hidden.MaxHp, hidden.Hp);

            // B. Operated turret terrain LOS: aiming east at hidden enemy behind ridge misses & truncates TargetX at hill!
            PlacePlayer(map, host, turret.CentreX, turret.CentreZ + 1.8f);
            SimDriver.StepTicks(world, Player.HistoryLength);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.OperateTurret(0, turretTx, turretTz, true)));
            // Let turret cooldown finish.
            SimDriver.StepTicks(world, Tps);
            float hiddenHpBefore = hidden.Hp;
            float visibleHpBefore = visible.Hp;

            var opEast = Press(world, host, InputButtons.Attack, East).OfType<TurretFiredEvent>().Single();
            Assert.Equal(hiddenHpBefore, hidden.Hp);
            Assert.True(opEast.TargetX > turret.CentreX && opEast.TargetX < (rx + 8) * 2f,
                $"operated turret shot into ridge should truncate before {(rx + 8) * 2f:0.0}, got {opEast.TargetX:0.0}");

            SimDriver.StepTicks(world, Tps);
            var opWest = Press(world, host, InputButtons.Attack, West).OfType<TurretFiredEvent>().Single();
            Assert.True(visible.Hp < visibleHpBefore, "operated turret should hit visible enemy west");
            Assert.Equal(visible.X, opWest.TargetX, 2);

            // C. Auto turret 3D range: enemy on high visible plateau (y = 10 m) at horiz 16 m is outside 18 m 3D sphere,
            //    while at horiz 13 m is inside 18 m 3D sphere!
            var (rWorld, _) = StartIslandDelivery(seed: 7);
            var (tx0, tz0) = FindOpenRect(rWorld, 11, 3);
            var rMap = rWorld.Map;
            int rtTx = tx0 + 1, rtTz = tz0 + 1;
            // Smooth visible ramp from 0 m at turret (cx <= rtTx+1) up to 10.0 m at cx >= rtTx+6 (5 tiles = 10 m ramp, grade 1.0).
            rMap.SetCornerHeightsCm(ColumnProfile(rMap, cx => Math.Clamp(cx - (rtTx + 1), 0, 5) * 200));
            var rTurret = rWorld.Constructs.Add(TurretDef, rtTx, rtTz, 0, TurretDef.Hp, 0);
            float muzzleY = TerrainCombat.TurretMuzzleY(rMap, rTurret);
            Assert.Equal(TerrainCombat.TurretMuzzleHeight, muzzleY, 3);

            // Horiz 16.0 m, ground 10.0 m, aimY = 10.95 m -> dy = 9.5 m -> 3D dist = sqrt(256 + 90.25) = 18.61 m > 18.0 m!
            float outX = rTurret.CentreX + 16.0f;
            Assert.Equal(10.0f, rMap.HeightAt(outX, rTurret.CentreZ), 3);
            var outOf3D = SpawnStatic(rWorld, "barbarian", outX, rTurret.CentreZ);
            SimDriver.StepTicks(rWorld, Tps);
            Assert.Equal(0, rWorld.TurretShots);
            Assert.Equal(outOf3D.MaxHp, outOf3D.Hp);

            // Move closer to lipX = (rtTx + 7) * 2f (horiz 13.0 m, ground 10.0 m -> 3D dist = 16.10 m <= 18.0 m) with clear LOS!
            rMap.SetCornerHeightsCm(ColumnProfile(rMap, cx => cx <= rtTx + 2 ? 0 : cx >= rtTx + 7 ? 1000 : (cx - (rtTx + 2)) * 200));
            float lipX = (rtTx + 7) * 2f;
            outOf3D.X = lipX;
            Assert.True(TerrainCombat.TerrainLineOfSight(rMap, rTurret.CentreX, muzzleY, rTurret.CentreZ,
                outOf3D.X, TerrainCombat.EnemyAimY(rMap, outOf3D.Def, false, outOf3D.X, outOf3D.Z), outOf3D.Z));
            SimDriver.StepTicks(rWorld, Tps);
            Assert.True(rWorld.TurretShots > 0 && outOf3D.Hp < outOf3D.MaxHp,
                "turret should hit elevated enemy once inside 3D range with clear LOS");
        }

        // -----------------------------------------------------------------------------------------
        // 7. Pickups & drops (loot, perks, choice perks, death bags, Lost Parcels)
        // -----------------------------------------------------------------------------------------

        [Fact]
        public void PickupsAndDrops_RejectAcrossCliff_AndCollectAtTerrainHeight()
        {
            // A. Loot bundle vertical pickup rejection (both above and below cliff) + collection at ground Y.
            var (world, host) = StartIslandDelivery(seed: 7);
            var (rx, rz) = FindOpenRect(world, 8, 3);
            var map = world.Map;
            map.SetCornerHeightsCm(ColumnProfile(map, cx => cx <= rx + 3 ? 0 : 300));
            float z = TileCentre(rz + 1);
            float lowX = TileCentre(rx + 1);   // y = 0.0 m
            float highX = TileCentre(rx + 5);  // y = 3.0 m

            // Drop loot at lowX (y = 0.0 m) by felling a Giant (guaranteed coins + items).
            var giantLow = SpawnStatic(world, "giant", lowX, z);
            PlacePlayer(map, host, lowX + 8f, z);
            world.DamageEnemy(giantLow, 1e6f, host);
            var loot = Assert.Single(world.Loot);

            // Player directly above loot at y = 3.0 m (horizontal distance = 0) cannot pick it up!
            PlacePlayer(map, host, loot.X, loot.Z, overrideY: 3.0f);
            for (int t = 0; t < 25; t++)
            {
                host.Move.Y = 3.0f; host.Move.VelY = 0f; host.Move.Grounded = true;
                world.Step();
            }
            Assert.Single(world.Loot);

            // Player drops down to ground y = 0.0 m -> loot collected!
            PlacePlayer(map, host, loot.X, loot.Z);
            SimDriver.StepTicks(world, 5);
            Assert.Empty(world.Loot);

            // Drop loot on 3.0 m hilltop: player at y = 0.0 m below cannot collect; player at y = 3.0 m collects!
            var giantHigh = SpawnStatic(world, "giant", highX, z);
            PlacePlayer(map, host, lowX, z);
            world.DamageEnemy(giantHigh, 1e6f, host);
            var highLoot = Assert.Single(world.Loot);
            Assert.Equal(3.0f, map.HeightAt(highLoot.X, highLoot.Z), 3);

            PlacePlayer(map, host, highLoot.X, highLoot.Z, overrideY: 0.0f);
            for (int t = 0; t < 25; t++)
            {
                host.Move.Y = 0.0f; host.Move.VelY = 0f; host.Move.Grounded = true;
                world.Step();
            }
            Assert.Single(world.Loot);

            PlacePlayer(map, host, highLoot.X, highLoot.Z);
            SimDriver.StepTicks(world, 5);
            Assert.Empty(world.Loot);

            // B. Standard perk drop vertical rejection + collection at HeightAt.
            var perk = Db.Perks[0];
            var drop = world.SpawnPerkDrop(perk, highX, z);
            PlacePlayer(map, host, highX, z, overrideY: 0.0f);
            for (int t = 0; t < 25; t++)
            {
                host.Move.Y = 0.0f; host.Move.VelY = 0f; host.Move.Grounded = true;
                world.Step();
            }
            Assert.Contains(world.PerkDrops, d => d.Id == drop.Id);

            PlacePlayer(map, host, highX, z);
            SimDriver.StepTicks(world, 5);
            Assert.DoesNotContain(world.PerkDrops, d => d.Id == drop.Id);

            // C. Perk choice drop vertical rejection (StepChoiceDrop entry mask + ChoosePerkOp OutOfRange).
            var (cWorld, cHost) = StartIslandDelivery(seed: 7, perkChoice: true);
            var (cx0, cz0) = FindOpenRect(cWorld, 8, 3);
            var cMap = cWorld.Map;
            cMap.SetCornerHeightsCm(ColumnProfile(cMap, cx => cx <= cx0 + 3 ? 0 : 300));
            float cHighX = TileCentre(cx0 + 5), cz = TileCentre(cz0 + 1);
            var choiceDrop = cWorld.SpawnPerkChoiceDrop(PerkRarity.Common, cHighX, cz);
            var commonPerk = Db.Perk("long_legs");

            PlacePlayer(cMap, cHost, cHighX, cz, overrideY: 0.0f);
            int offers = 0;
            for (int t = 0; t < 25; t++)
            {
                cHost.Move.Y = 0.0f; cHost.Move.VelY = 0f; cHost.Move.Grounded = true;
                cWorld.Events.Clear();
                cWorld.Step();
                offers += cWorld.Events.OfType<PerkChoiceOfferEvent>().Count();
            }
            Assert.Equal(0, offers);
            Assert.Equal(0u, choiceDrop.InRangeMask);
            Assert.Equal(OpResult.OutOfRange, SimDriver.Request(cWorld, cHost, SimRequest.ChoosePerk(0, choiceDrop.Id, commonPerk.Index)));

            // Stand at ground height (3.0 m) -> offer fires and ChoosePerk succeeds!
            PlacePlayer(cMap, cHost, cHighX, cz);
            cWorld.Events.Clear();
            cWorld.Step();
            Assert.Single(cWorld.Events.OfType<PerkChoiceOfferEvent>());
            Assert.Equal(OpResult.Ok, SimDriver.Request(cWorld, cHost, SimRequest.ChoosePerk(0, choiceDrop.Id, commonPerk.Index)));

            // D. Death bag & Mega Lost Parcel vertical reach rejection + opening at HeightAt.
            var mega = SpawnStatic(world, "giant", highX, z, mega: true);
            PlacePlayer(map, host, lowX, z);
            world.DamageEnemy(mega, 1e6f, host);
            var lostBag = Assert.Single(world.Bags);
            Assert.Equal(3.0f, map.HeightAt(lostBag.X, lostBag.Z), 3);

            // Standing at y = 0.0 m directly under the hilltop Lost Parcel bag: Open fails with OutOfRange!
            PlacePlayer(map, host, lostBag.X, lostBag.Z, overrideY: 0.0f);
            Assert.Equal(OpResult.OutOfRange, SimDriver.Request(world, host, SimRequest.Open(0, lostBag.Id)));

            // Standing on the hilltop at y = 3.0 m: Open succeeds!
            PlacePlayer(map, host, lostBag.X, lostBag.Z);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Open(0, lostBag.Id)));

            // Player death bag dropped on the 3.0 m hill: another player at y = 0.0 m gets OutOfRange, at y = 3.0 m gets Ok!
            var guest = world.AddPlayer("guest")!;
            PlacePlayer(map, guest, highX + 1f, z);
            Assert.True(world.Give(guest.Inventory, ItemStack.OfItem(Stone, 3)));
            guest.MaxHp = guest.Hp = 10f;
            world.DamagePlayer(guest, 100f);
            var deathBag = world.Bags.Single(b => b.Owner == guest.Id);
            PlacePlayer(map, host, deathBag.X, deathBag.Z, overrideY: 0.0f);
            Assert.Equal(OpResult.OutOfRange, SimDriver.Request(world, host, SimRequest.Open(0, deathBag.Id)));
            PlacePlayer(map, host, deathBag.X, deathBag.Z);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Open(0, deathBag.Id)));

            // E. Run-event Lost Parcels never seed on cliff tiles on a relief map and respect vertical pickup reach.
            var (evWorld, evHost) = StartIslandDelivery(seed: 7, runEvents: true, forcedEvent: "lost_parcels");
            Assert.NotEmpty(evWorld.Bags);
            foreach (var bag in evWorld.Bags)
            {
                int btx = (int)MathF.Floor(bag.X / SimConstants.TileSize);
                int btz = (int)MathF.Floor(bag.Z / SimConstants.TileSize);
                Assert.False(evWorld.Map.IsCliff(btx, btz), $"Lost Parcel seeded on cliff tile ({btx},{btz})");
                float groundY = evWorld.Map.HeightAt(bag.X, bag.Z);
                PlacePlayer(evWorld.Map, evHost, bag.X, bag.Z, overrideY: groundY + 3.0f);
                Assert.Equal(OpResult.OutOfRange, SimDriver.Request(evWorld, evHost, SimRequest.Open(0, bag.Id)));
                PlacePlayer(evWorld.Map, evHost, bag.X, bag.Z);
                Assert.Equal(OpResult.Ok, SimDriver.Request(evWorld, evHost, SimRequest.Open(0, bag.Id)));
            }
        }

        // -----------------------------------------------------------------------------------------
        // 8. Flat-map parity, protocol/content invariants, and zero-allocation hot paths
        // -----------------------------------------------------------------------------------------

        [Collection(ZeroAllocationCollection.Name)]
        public class ZeroAllocation
        {
            [Fact]
            public void FlatMap_BehavesIdentically_KeepsProtocolAndContentHash_AndZeroAllocatesInHelpers()
            {
                Assert.Equal("m5.14", Protocol.Version);
                Assert.Equal(0xeb6253eeu, Db.ContentHash);

                // Flat test_street has Relief == null: every TerrainCombat query takes the fast path.
                var world = new SimWorld(Db, new SimSettings { Seed = 7, MapId = "test_street", Raids = false, StartingKits = false });
                Assert.Null(world.Map.Relief);
                var host = world.AddPlayer("host")!;
                host.MaxHp = host.Hp = 100000f;
                world.SetPlaytest(host, PlaytestFlags.NoTimer | PlaytestFlags.NoQuota, 1);
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));

                // Even with elevated Move.Y on a flat map (e.g., jumping or raised belt), Relief == null fast path preserves exact flat behavior!
                SimDriver.Teleport(host, 30f, 28f);
                host.Move.Y = 3.0f;
                var enemy = SpawnStatic(world, "barbarian", 31.5f, 28f);
                Assert.Equal(1, Press(world, host, InputButtons.Attack, East).OfType<AttackEvent>().Single().Hits);
                Assert.True(enemy.Hp < enemy.MaxHp);

                // Slingshot hits Balloon on flat map.
                var balloon = SpawnStatic(world, "balloon", 22f, 28f);
                EquipWeapon(world, host, "slingshot", stones: 5);
                Assert.Equal(SlingHit.Air, Press(world, host, InputButtons.Attack, West).OfType<SlingshotFiredEvent>().Single().Hit);
                Assert.True(balloon.Hp < balloon.MaxHp);

                // Zero-allocation check on TerrainCombat hot-path helpers on a relief map.
                var (relWorld, _) = StartIslandDelivery(seed: 13);
                var relMap = relWorld.Map;
                Assert.NotNull(relMap.Relief);
                var raiderDef = Db.Enemy("barbarian");
                var balloonDef = Db.Enemy("balloon");

                // Warm up JIT.
                _ = TerrainCombat.RayTerrainHitDistance(relMap, 10f, 1.2f, 10f, 1f, 0f, 25f);
                _ = TerrainCombat.TerrainLineOfSight(relMap, 10f, 1.2f, 10f, 25f, 1.2f, 15f);
                _ = TerrainCombat.TerrainBlocksHorizontalStep(relMap, 10f, 10f, 10.4f, 10f, 1.2f, out _, out _);
                TerrainCombat.EnemyVerticalSpan(relMap, raiderDef, false, 15f, 15f, relWorld.Constructs, out _, out _);
                _ = TerrainCombat.EnemyAimY(relMap, balloonDef, false, 15f, 15f, relWorld.Constructs);

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 200; i++)
                {
                    _ = TerrainCombat.RayTerrainHitDistance(relMap, 10f, 1.2f, 10f, 1f, 0f, 25f);
                    _ = TerrainCombat.TerrainLineOfSight(relMap, 10f, 1.2f, 10f, 25f, 1.2f, 15f);
                    _ = TerrainCombat.TerrainBlocksHorizontalStep(relMap, 10f, 10f, 10.4f, 10f, 1.2f, out _, out _);
                    TerrainCombat.EnemyVerticalSpan(relMap, raiderDef, false, 15f, 15f, relWorld.Constructs, out _, out _);
                    _ = TerrainCombat.EnemyAimY(relMap, balloonDef, false, 15f, 15f, relWorld.Constructs);
                }
                long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.Equal(0L, alloc);
            }
        }
    }
}
