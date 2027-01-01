using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Story FFA-002: Free-for-All player damage (mail cannon, hammer, slingshot), no self-damage,
    /// protection, Small Package ammo pickups (deterministic spread, walk-over collection, delayed
    /// respawn), fast max-min-distance respawn with no death bag, non-FFA friendly-fire invariance,
    /// FFA-003 knockout hook metadata, and zero per-tick allocation checks.
    /// </summary>
    public class FfaCombatTests
    {
        private const int Tps = SimConstants.TickRate;
        private const float East = -MathF.PI / 2f;
        private uint _nextMailId = 980000;

        private static ContentDb Db => TestContent.Db;

        private static (SimWorld World, Player Host, Player Guest) NewFfaMatch(uint seed = 13, bool quickStart = false)
        {
            var world = new SimWorld(Db, new SimSettings { Seed = seed, Raids = false, StartingKits = false, QuickStart = quickStart });
            var host = world.AddPlayer("host")!;
            var guest = world.AddPlayer("guest")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, 0, seed, RunMode.Ffa), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            if (!quickStart)
            {
                Assert.Equal(RunPhase.Prep, world.Run.Phase);
                uint countdown = world.Run.PhaseEndTick - world.Tick;
                SimDriver.StepTicks(world, (int)countdown);
            }
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.Equal(RunMode.Ffa, world.Run.Mode);
            return (world, host, guest);
        }

        private static void Press(SimWorld world, Player p, InputButtons buttons, float yaw = East, byte held = 0)
        {
            world.QueueInput(p.Id, new PlayerInput
            {
                Seq = p.LastQueuedSeq + 1,
                Yaw = PlayerInput.QuantizeYaw(yaw),
                Buttons = buttons,
                HeldSlot = held,
            });
            world.Step();
        }

        private static int AmmoCount(Player p)
        {
            int n = 0;
            foreach (var c in new[] { p.Hotbar, p.Inventory, p.Backpack })
                foreach (var e in c.Entries)
                    if (e.Stack.Kind == StackKind.Mail && Db.MailKinds[e.Stack.DefIndex].CannonAmmo) n += e.Stack.Count;
            return n;
        }

        private static void ClearAllAmmo(Player p)
        {
            foreach (var c in new[] { p.Hotbar, p.Inventory, p.Backpack })
                foreach (var e in c.Entries.ToList())
                    if (e.Stack.Kind == StackKind.Mail) c.Remove(e.EntryId);
        }

        private void GiveSmallPackages(SimWorld world, Player p, int count)
        {
            var addr = world.Map.Destinations[0].Address;
            for (int i = 0; i < count; i++)
            {
                var stack = ItemStack.OfMail(TestContent.Mail("small", addr, _nextMailId++));
                Assert.True(world.Give(p.Hotbar, stack) || world.Give(p.Inventory, stack));
            }
        }

        private static void FindOpenEastLine(WorldMap map, int tilesNeeded, out float x, out float z)
        {
            const float tile = SimConstants.TileSize;
            for (int tz = 2; tz < map.Rows - 2; tz++)
            {
                int run = 0;
                for (int tx = 2; tx < map.Cols - 2; tx++)
                {
                    if (map.GetTile(tx, tz) == TileType.Street && !map.IsNavBlocked(tx, tz))
                    {
                        if (++run >= tilesNeeded)
                        {
                            int startTx = tx - tilesNeeded + 1;
                            x = (startTx + 0.5f) * tile;
                            z = (tz + 0.5f) * tile;
                            return;
                        }
                    }
                    else run = 0;
                }
            }
            throw new InvalidOperationException("No open east street line found");
        }

        private static float Distance(float x0, float z0, float x1, float z1)
        {
            float dx = x1 - x0, dz = z1 - z0;
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        // --- balance keys -----------------------------------------------------------------------

        [Fact]
        public void FfaBalanceKeys_ExistWithExpectedDefaults()
        {
            var b = Db.Balance;
            Assert.Equal(5.0, b.GetDouble("ffaCountdownSeconds"));
            Assert.Equal(480.0, b.GetDouble("ffaMatchSeconds"));
            Assert.Equal(3.0, b.GetDouble("ffaRespawnSeconds"));
            Assert.Equal(2.0, b.GetDouble("ffaProtectionSeconds"));
            Assert.Equal(12, b.GetInt("ffaPickupCount"));
            Assert.Equal(15.0, b.GetDouble("ffaPickupRespawnSeconds"));
            Assert.Equal(3, b.GetInt("ffaPickupAmmo"));
            Assert.Equal(2, b.GetInt("ffaStartAmmo"));
            Assert.Equal(5.0, RunModes.FfaCountdownSeconds(Db));
            Assert.Equal(480.0, RunModes.FfaMatchSeconds(Db));
        }

        // --- cannon PvP & 3-hit knockout --------------------------------------------------------

        [Fact]
        public void CannonBlast_DamagesOtherPlayerFor40_FusesNearPlayer_AndThreeHitsKnockOut()
        {
            var (world, shooter, victim) = NewFfaMatch(seed: 13);
            FindOpenEastLine(world.Map, 12, out float sx, out float sz);
            ClearAllAmmo(shooter);
            ClearAllAmmo(victim);
            GiveSmallPackages(world, shooter, 4);
            GiveSmallPackages(world, victim, 3);
            SimDriver.Teleport(shooter, sx, sz);
            // 10 m east, slightly offset (0.9 m south) to verify fuse detonation near another player too.
            SimDriver.Teleport(victim, sx + 10f, sz + 0.9f);
            world.Events.Clear();

            float expectedDamage = Db.Balance.GetFloat("cannonDamage");
            Assert.Equal(40f, expectedDamage);

            // Hit 1: 100 -> 60 HP (fuse pass).
            Press(world, shooter, InputButtons.AltAttack, East);
            for (int i = 0; i < Tps && world.Shots.Count > 0; i++) world.Step();
            Assert.Empty(world.Shots);
            var blast1 = Assert.Single(world.Events.OfType<BlastEvent>());
            Assert.Equal(1, blast1.Hits);
            Assert.Equal(60f, victim.Hp);
            Assert.False(victim.Dead);
            Assert.Equal(shooter.Id, victim.LastAttacker);
            Assert.Equal(shooter.MaxHp, shooter.Hp);

            // Wait cannon cooldown (2 s) and fire Hit 2 directly: 60 -> 20 HP.
            SimDriver.StepTicks(world, 2 * Tps);
            SimDriver.Teleport(victim, sx + 8f, sz);
            world.Events.Clear();
            Press(world, shooter, InputButtons.AltAttack, East);
            for (int i = 0; i < Tps && world.Shots.Count > 0; i++) world.Step();
            Assert.Equal(20f, victim.Hp);
            Assert.False(victim.Dead);

            // Wait cannon cooldown and fire Hit 3: 20 -> 0 HP (knocked out, no bag, carried ammo lost).
            SimDriver.StepTicks(world, 2 * Tps);
            world.Events.Clear();
            Press(world, shooter, InputButtons.AltAttack, East);
            for (int i = 0; i < Tps && world.Shots.Count > 0; i++) world.Step();

            Assert.True(victim.Dead);
            Assert.Equal(0f, victim.Hp);
            Assert.Equal(shooter.Id, victim.LastAttacker);
            var died = Assert.Single(world.Events.OfType<PlayerDiedEvent>());
            Assert.Equal(victim.Id, died.Player);
            Assert.Equal(world.Tick + SimConstants.SecondsToTicks(Db.Balance.GetDouble("ffaRespawnSeconds")), died.RespawnTick);
            Assert.Empty(world.Bags);
            Assert.Empty(world.Events.OfType<BagDroppedEvent>());
            Assert.False(world.HasAmmo(victim));
            Assert.Equal(0, world.Intake.EntryCount);
        }

        // --- hammer and slingshot PvP -----------------------------------------------------------

        [Fact]
        public void HammerAndSlingshot_DamageOtherPlayerAtTheirCurrentValues()
        {
            var (world, attacker, target) = NewFfaMatch(seed: 17);
            FindOpenEastLine(world.Map, 10, out float sx, out float sz);
            SimDriver.Teleport(world.Map, attacker, sx, sz);
            SimDriver.Teleport(world.Map, target, sx + 1.4f, sz);
            world.Events.Clear();

            // Hammer deals hammerDamage (25).
            Press(world, attacker, InputButtons.Attack, East);
            var swing = Assert.Single(world.Events.OfType<AttackEvent>());
            Assert.Equal((Weapon.Hammer, (byte)1), (swing.Weapon, swing.Hits));
            Assert.Equal(100f - Db.Balance.GetFloat("hammerDamage"), target.Hp);
            Assert.Equal(attacker.Id, target.LastAttacker);

            // Out of arc (behind attacker) does not hit.
            SimDriver.StepTicks(world, Tps);
            SimDriver.Teleport(world.Map, target, sx - 1.4f, sz);
            world.Events.Clear();
            Press(world, attacker, InputButtons.Attack, East);
            Assert.Equal(0, Assert.Single(world.Events.OfType<AttackEvent>()).Hits);
            Assert.Equal(75f, target.Hp);

            // Slingshot deals sling.ShotDamage (12) along its line.
            ClearAllAmmo(attacker);
            var sling = Db.Item("slingshot");
            Assert.True(world.Give(attacker.Hotbar, ItemStack.OfItem(sling, 1)));
            Assert.True(world.Give(attacker.Inventory, ItemStack.OfItem(Db.Item("stone"), 1)));
            byte slot = (byte)attacker.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == sling.Index).X;
            SimDriver.Teleport(world.Map, target, sx + 10f, sz);
            world.Events.Clear();

            Press(world, attacker, InputButtons.Attack, East, held: slot);
            var shot = Assert.Single(world.Events.OfType<SlingshotFiredEvent>());
            Assert.Equal((attacker.Id, SlingHit.Ground), (shot.Player, shot.Hit));
            Assert.Equal(75f - sling.ShotDamage, target.Hp);
            Assert.Equal(attacker.MaxHp, attacker.Hp);
        }

        // --- no self-damage ---------------------------------------------------------------------

        [Fact]
        public void NoSelfDamage_FromOwnCannonBlastHammerOrSlingshot()
        {
            var (world, shooter, other) = NewFfaMatch(seed: 21);
            // Put other player far away so only shooter is near the wall blast.
            SimDriver.Teleport(other, world.Map.PostOffice.SpawnPadX, world.Map.PostOffice.SpawnPadZ);

            // Stand right against the east side of the Post Office building, facing west into the solid wall.
            var solid = world.Map.PostOffice.Solid[0];
            float wallEdgeX = (solid.X + solid.W) * SimConstants.TileSize;
            float wallMidZ = (solid.Y + solid.H * 0.5f) * SimConstants.TileSize;
            SimDriver.Teleport(shooter, wallEdgeX + 0.6f, wallMidZ);
            ClearAllAmmo(shooter);
            GiveSmallPackages(world, shooter, 2);
            world.Events.Clear();

            // Cannon fired straight into the wall right in front of the shooter: blast overlaps shooter, 0 self-damage.
            float west = MathF.PI / 2f;
            Press(world, shooter, InputButtons.AltAttack, west);
            for (int i = 0; i < Tps && world.Shots.Count > 0; i++) world.Step();
            var blast = Assert.Single(world.Events.OfType<BlastEvent>());
            Assert.Equal(0, blast.Hits);
            Assert.True(Distance(blast.X, blast.Z, shooter.Move.X, shooter.Move.Z) < Db.Balance.GetFloat("cannonBlastRadius"));
            Assert.Equal(shooter.MaxHp, shooter.Hp);

            // Hammer swing cannot hurt self.
            Press(world, shooter, InputButtons.Attack, west);
            Assert.Equal(shooter.MaxHp, shooter.Hp);

            // Slingshot cannot hurt self.
            var sling = Db.Item("slingshot");
            Assert.True(world.Give(shooter.Hotbar, ItemStack.OfItem(sling, 1)));
            Assert.True(world.Give(shooter.Inventory, ItemStack.OfItem(Db.Item("stone"), 1)));
            byte slot = (byte)shooter.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == sling.Index).X;
            Press(world, shooter, InputButtons.Attack, west, held: slot);
            Assert.Equal(shooter.MaxHp, shooter.Hp);

            // Direct DamagePlayer self-attacker guard.
            world.DamagePlayer(shooter, 40f, attacker: shooter);
            Assert.Equal(shooter.MaxHp, shooter.Hp);
        }

        // --- protected player cannot be hurt ----------------------------------------------------

        [Fact]
        public void ProtectedPlayer_IsNotHurtByCannonHammerOrSlingshot_NorDetonatesCannon()
        {
            var (world, attacker, target) = NewFfaMatch(seed: 23);
            FindOpenEastLine(world.Map, 12, out float sx, out float sz);
            ClearAllAmmo(attacker);
            GiveSmallPackages(world, attacker, 2);
            var sling = Db.Item("slingshot");
            Assert.True(world.Give(attacker.Hotbar, ItemStack.OfItem(sling, 1)));
            Assert.True(world.Give(attacker.Inventory, ItemStack.OfItem(Db.Item("stone"), 1)));
            byte slingSlot = (byte)attacker.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == sling.Index).X;

            // Give target spawn protection via an actual FFA knockout + respawn.
            world.DamagePlayer(target, 200f, attacker: attacker);
            SimDriver.StepTicks(world, (int)SimConstants.SecondsToTicks(Db.Balance.GetDouble("ffaRespawnSeconds")));
            Assert.False(target.Dead);
            Assert.True(world.Protected(target));

            SimDriver.Teleport(attacker, sx, sz);
            SimDriver.Teleport(target, sx + 1.5f, sz);
            world.Events.Clear();

            // Hammer does not hurt protected player.
            Press(world, attacker, InputButtons.Attack, East);
            Assert.Equal(0, Assert.Single(world.Events.OfType<AttackEvent>()).Hits);
            Assert.Equal(target.MaxHp, target.Hp);

            // Slingshot does not hurt protected player.
            world.Events.Clear();
            Press(world, attacker, InputButtons.Attack, East, held: slingSlot);
            Assert.Equal(SlingHit.None, Assert.Single(world.Events.OfType<SlingshotFiredEvent>()).Hit);
            Assert.Equal(target.MaxHp, target.Hp);

            // Cannon flies right past protected player without fusing on them or hurting them.
            SimDriver.Teleport(target, sx + 4f, sz);
            world.Events.Clear();
            Press(world, attacker, InputButtons.AltAttack, East);
            for (int i = 0; i < 2 * Tps && world.Shots.Count > 0; i++) world.Step();
            var blast = Assert.Single(world.Events.OfType<BlastEvent>());
            Assert.Equal(0, blast.Hits);
            Assert.True(blast.X > target.Move.X + 2f, $"cannon detonated early on protected player at x={blast.X:F1} (target x={target.Move.X:F1})");
            Assert.Equal(target.MaxHp, target.Hp);
        }

        // --- non-FFA modes keep friendly fire OFF -----------------------------------------------

        [Theory]
        [InlineData(RunMode.Normal)]
        [InlineData(RunMode.Practice)]
        [InlineData(RunMode.Daily)]
        public void NonFfaModes_FriendlyFireRemainsOff_ForCannonHammerAndSlingshot(RunMode mode)
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false, StartingKits = false });
            var shooter = world.AddPlayer("shooter")!;
            var friend = world.AddPlayer("friend")!;
            if (mode != RunMode.Normal)
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, shooter, SimRequest.SetWorld(0, 0, 7, mode), keepEvents: true));
            Assert.Equal(mode, world.Run.Mode);

            FindOpenEastLine(world.Map, 12, out float sx, out float sz);
            SimDriver.Teleport(shooter, sx, sz);
            SimDriver.Teleport(friend, sx + 1.4f, sz);
            var raider = world.SpawnEnemy(Db.Enemy("barbarian"), sx + 8f, sz)!;
            raider.Speed = raider.BaseSpeed = 0f;
            float full = friend.MaxHp;

            // Hammer with friend right in front.
            world.Events.Clear();
            Press(world, shooter, InputButtons.Attack, East);
            Assert.Equal(0, Assert.Single(world.Events.OfType<AttackEvent>()).Hits);
            Assert.Equal(full, friend.Hp);

            // Cannon flying right through friend and detonating on raider right beside another position of friend.
            SimDriver.Teleport(friend, sx + 7.6f, sz + 0.5f);
            GiveSmallPackages(world, shooter, 1);
            world.Events.Clear();
            Press(world, shooter, InputButtons.AltAttack, East);
            for (int i = 0; i < 2 * Tps && world.Shots.Count > 0; i++) world.Step();
            Assert.True(raider.Hp < raider.MaxHp);
            Assert.Equal(full, friend.Hp);

            // Slingshot aimed directly through friend toward raider.
            SimDriver.Teleport(friend, sx + 3f, sz);
            var sling = Db.Item("slingshot");
            Assert.True(world.Give(shooter.Hotbar, ItemStack.OfItem(sling, 1)));
            Assert.True(world.Give(shooter.Inventory, ItemStack.OfItem(Db.Item("stone"), 1)));
            byte slot = (byte)shooter.Hotbar.Entries.Single(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == sling.Index).X;
            float raiderBefore = raider.Hp;
            Press(world, shooter, InputButtons.Attack, East, held: slot);
            Assert.Equal(raiderBefore - sling.ShotDamage, raider.Hp);
            Assert.Equal(full, friend.Hp);
        }

        // --- ammo pickups: deterministic spread, walk-over, respawn, empty cannon ---------------

        [Fact]
        public void Pickups_SpawnAtDeterministicWalkableSpreadPoints_GiveAmmoOnWalkOver_AndRespawnAfterDelay()
        {
            var (worldA, hostA, _) = NewFfaMatch(seed: 42);
            var (worldB, _, _) = NewFfaMatch(seed: 42);
            var (worldC, _, _) = NewFfaMatch(seed: 99);

            int wantPickups = Db.Balance.GetInt("ffaPickupCount");
            int pickupAmmo = Db.Balance.GetInt("ffaPickupAmmo");
            int startAmmo = Db.Balance.GetInt("ffaStartAmmo");
            uint respawnTicks = SimConstants.SecondsToTicks(Db.Balance.GetDouble("ffaPickupRespawnSeconds"));
            ushort smallKindIndex = Db.MailKind("small").Index;

            Assert.Equal(wantPickups, worldA.FfaPickupCount);
            Assert.Equal(wantPickups, worldA.Loot.Count);
            Assert.All(worldA.Loot, b =>
            {
                Assert.True(b.IsAmmoPickup);
                Assert.Equal(LootBundle.AmmoPickupKind, b.EnemyKind);
                Assert.Equal(0, b.Coins);
                var item = Assert.Single(b.Items);
                Assert.Equal((smallKindIndex, (byte)pickupAmmo), (item.Item, item.Count));
            });

            // Deterministic for identical seed; distinct for different seed.
            var ptsA = Enumerable.Range(0, worldA.FfaPickupCount).Select(i => { var s = worldA.GetFfaPickupSlot(i); return (s.X, s.Z); }).ToArray();
            var ptsB = Enumerable.Range(0, worldB.FfaPickupCount).Select(i => { var s = worldB.GetFfaPickupSlot(i); return (s.X, s.Z); }).ToArray();
            var ptsC = Enumerable.Range(0, worldC.FfaPickupCount).Select(i => { var s = worldC.GetFfaPickupSlot(i); return (s.X, s.Z); }).ToArray();
            Assert.Equal(ptsA, ptsB);
            Assert.NotEqual(ptsA, ptsC);

            // Every pickup and spawn point is walkable, on land, and spread out.
            foreach (var (px, pz) in ptsA)
            {
                int tx = (int)MathF.Floor(px / SimConstants.TileSize);
                int tz = (int)MathF.Floor(pz / SimConstants.TileSize);
                Assert.True(worldA.Map.InBounds(tx, tz));
                Assert.False(worldA.Map.IsSolid(tx, tz));
                Assert.False(worldA.Map.IsWater(tx, tz));
                Assert.False(worldA.Map.IsNavBlocked(tx, tz));
            }
            for (int i = 0; i < ptsA.Length; i++)
                for (int j = i + 1; j < ptsA.Length; j++)
                    Assert.True(Distance(ptsA[i].X, ptsA[i].Z, ptsA[j].X, ptsA[j].Z) >= 10f, $"pickups {i} and {j} are too close");

            for (int i = 0; i < worldA.FfaSpawnCount; i++)
            {
                var (sx, sz) = worldA.GetFfaSpawnPoint(i);
                int tx = (int)MathF.Floor(sx / SimConstants.TileSize);
                int tz = (int)MathF.Floor(sz / SimConstants.TileSize);
                Assert.False(worldA.Map.IsSolid(tx, tz));
                Assert.False(worldA.Map.IsWater(tx, tz));
                Assert.False(worldA.Map.IsNavBlocked(tx, tz));
            }

            // Starting ammo present; clearing ammo leaves cannon unable to fire.
            Assert.Equal(startAmmo, AmmoCount(hostA));
            ClearAllAmmo(hostA);
            Assert.False(worldA.HasAmmo(hostA));
            worldA.Events.Clear();
            Press(worldA, hostA, InputButtons.AltAttack, East);
            Assert.Empty(worldA.Events.OfType<AttackEvent>());
            Assert.Empty(worldA.Shots);

            // Walk over slot 0 -> receives ffaPickupAmmo packages usable by FireCannon; pickup disappears and schedules respawn.
            var slot0 = worldA.GetFfaPickupSlot(0);
            uint oldLootId = slot0.ActiveLootId;
            Assert.NotEqual(0u, oldLootId);
            SimDriver.Teleport(hostA, slot0.X, slot0.Z);
            worldA.Events.Clear();
            worldA.Step();

            var taken = Assert.Single(worldA.Events.OfType<LootTakenEvent>());
            Assert.Equal((oldLootId, hostA.Id, (ushort)0, true), (taken.LootId, taken.Player, taken.Coins, taken.Gone));
            Assert.Equal((smallKindIndex, (byte)pickupAmmo), (Assert.Single(taken.Items).Item, taken.Items[0].Count));
            Assert.Equal(pickupAmmo, AmmoCount(hostA));
            Assert.Equal(wantPickups - 1, worldA.Loot.Count);
            uint takenTick = worldA.Tick;
            var slotAfterTake = worldA.GetFfaPickupSlot(0);
            Assert.Equal(0u, slotAfterTake.ActiveLootId);
            Assert.Equal(takenTick + respawnTicks, slotAfterTake.RespawnTick);

            // Player can immediately fire the cannon using the picked-up ammo.
            worldA.Events.Clear();
            Press(worldA, hostA, InputButtons.AltAttack, East);
            var fire = Assert.Single(worldA.Events.OfType<AttackEvent>());
            Assert.Equal(Weapon.Cannon, fire.Weapon);
            Assert.Equal(pickupAmmo - 1, AmmoCount(hostA));

            // Move host away and verify pickup does NOT respawn early, then DOES respawn at exact delay.
            SimDriver.Teleport(hostA, worldA.Map.PostOffice.SpawnPadX, worldA.Map.PostOffice.SpawnPadZ);
            int remaining = (int)(slotAfterTake.RespawnTick - worldA.Tick);
            SimDriver.StepTicks(worldA, remaining - 1);
            Assert.Equal(0u, worldA.GetFfaPickupSlot(0).ActiveLootId);
            Assert.Equal(wantPickups - 1, worldA.Loot.Count);

            worldA.Events.Clear();
            worldA.Step();
            var respawned = Assert.Single(worldA.Events.OfType<LootDroppedEvent>());
            var slotRespawned = worldA.GetFfaPickupSlot(0);
            Assert.NotEqual(0u, slotRespawned.ActiveLootId);
            Assert.NotEqual(oldLootId, slotRespawned.ActiveLootId);
            Assert.Equal(slotRespawned.ActiveLootId, respawned.LootId);
            Assert.Equal((slot0.X, slot0.Z, LootBundle.AmmoPickupKind, (ushort)0), (respawned.X, respawned.Z, respawned.EnemyKind, respawned.Coins));
            Assert.Equal(wantPickups, worldA.Loot.Count);
        }

        // --- respawn timing, max-min distance placement, 2 s protection, no yard carry-over -----

        [Fact]
        public void KnockedOutInFfa_RespawnsAfter3s_AtMaxMinDistanceFromLivingPlayers_With2sProtectionAndNoYardCarryOver()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 31, Raids = false, StartingKits = false });
            var a = world.AddPlayer("a")!;
            var b = world.AddPlayer("b")!;
            var c = world.AddPlayer("c")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, a, SimRequest.SetWorld(0, 0, 31, RunMode.Ffa), keepEvents: true));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, a, SimRequest.StartRun(0), keepEvents: true));
            SimDriver.StepTicks(world, (int)(world.Run.PhaseEndTick - world.Tick));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);

            // Give victim extra ammo beyond starting load to prove carried ammo is lost on knockout.
            GiveSmallPackages(world, c, 4);
            Assert.True(AmmoCount(c) > Db.Balance.GetInt("ffaStartAmmo"));

            // Place living players a and b at two distinct points; knock out c.
            SimDriver.Teleport(a, 24f, 24f);
            SimDriver.Teleport(b, 120f, 30f);
            SimDriver.Teleport(c, 50f, 28f);
            world.Events.Clear();

            world.DamagePlayer(c, 500f, attacker: a);
            Assert.True(c.Dead);
            Assert.Equal(a.Id, c.LastAttacker);
            Assert.Empty(world.Bags);
            Assert.Empty(world.Events.OfType<BagDroppedEvent>());
            Assert.Equal(0, AmmoCount(c));

            uint respawnTicks = SimConstants.SecondsToTicks(Db.Balance.GetDouble("ffaRespawnSeconds"));
            uint protectTicks = SimConstants.SecondsToTicks(Db.Balance.GetDouble("ffaProtectionSeconds"));
            Assert.Equal(3u * Tps, respawnTicks);
            Assert.Equal(2u * Tps, protectTicks);

            // Compute expected candidate maximizing min distance to living players a and b.
            (float X, float Z) expected = default;
            float bestMin = -1f;
            for (int i = 0; i < world.FfaSpawnCount; i++)
            {
                var pt = world.GetFfaSpawnPoint(i);
                float minD = MathF.Min(Distance(pt.X, pt.Z, a.Move.X, a.Move.Z), Distance(pt.X, pt.Z, b.Move.X, b.Move.Z));
                if (minD > bestMin) { bestMin = minD; expected = pt; }
            }

            // Still dead 1 tick before 3 s; respawns on the exact 3 s tick.
            SimDriver.StepTicks(world, (int)respawnTicks - 1);
            Assert.True(c.Dead);
            world.Events.Clear();
            world.Step();

            Assert.False(c.Dead);
            Assert.Equal(c.MaxHp, c.Hp);
            Assert.Equal(EntityId.None, c.LastAttacker);
            Assert.Equal(expected.X, c.Move.X);
            Assert.Equal(expected.Z, c.Move.Z);
            Assert.Equal(Db.Balance.GetInt("ffaStartAmmo"), AmmoCount(c));
            var respEv = Assert.Single(world.Events.OfType<PlayerRespawnedEvent>());
            Assert.Equal((c.Id, world.Tick + protectTicks), (respEv.Player, respEv.ProtectedUntilTick));
            Assert.True(world.Protected(c));
            Assert.False(c.ProtectedInYard);

            // Teleport c right into the Post Office yard: protection holds for 2 s, then ends with NO yard carry-over.
            SimDriver.Teleport(c, world.Map.PostOffice.SpawnPadX, world.Map.PostOffice.SpawnPadZ);
            Assert.True(world.InYard(c));
            SimDriver.StepTicks(world, (int)protectTicks - 1);
            Assert.True(world.Protected(c));
            world.DamagePlayer(c, 40f, attacker: a);
            Assert.Equal(c.MaxHp, c.Hp);

            world.Step();
            Assert.True(world.InYard(c));
            Assert.False(world.Protected(c));
            world.DamagePlayer(c, 40f, attacker: a);
            Assert.Equal(c.MaxHp - 40f, c.Hp);
        }

        // --- ADR-0006 zero per-tick allocations -------------------------------------------------

        [Collection(ZeroAllocationCollection.Name)]
        public class ZeroAllocation
        {
            [Fact]
            public void SteadyStateFfaTick_AllocatesZeroBytesPerTick()
            {
                var (world, host, guest) = NewFfaMatch(seed: 55);
                // Place both players away from pickups so pickups stay idle and StepCombat exercises StepFfaPickups + StepLoot + StepHealth.
                SimDriver.Teleport(host, world.Map.PostOffice.SpawnPadX, world.Map.PostOffice.SpawnPadZ);
                SimDriver.Teleport(guest, world.Map.PostOffice.SpawnPadX + 2f, world.Map.PostOffice.SpawnPadZ);

                // Warm up JIT and list capacities.
                for (int i = 0; i < 30; i++)
                {
                    world.Events.Clear();
                    world.Step();
                }

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 300; i++)
                {
                    world.Events.Clear();
                    world.Step();
                }
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.Equal(0L, allocated);
            }
        }

        // --- pickup edge cases: full/partial pockets, match end/restart cleanup -----------------

        [Fact]
        public void FullPocketsLeavePickupOnGround_PartialTakeLeavesRemainder_AndRestartClearsPickups()
        {
            var (world, host, _) = NewFfaMatch(seed: 61);
            int wantPickups = Db.Balance.GetInt("ffaPickupCount");
            int pickupAmmo = Db.Balance.GetInt("ffaPickupAmmo");
            Assert.True(pickupAmmo >= 2);

            // Fill host's pockets completely (no room for any 1x2 Small Package).
            var stone = Db.Item("stone");
            while (world.Give(host.Hotbar, ItemStack.OfItem(stone, stone.MaxStack))) { }
            while (world.Give(host.Inventory, ItemStack.OfItem(stone, stone.MaxStack))) { }

            var slot0 = world.GetFfaPickupSlot(0);
            SimDriver.Teleport(world.Map, host, slot0.X, slot0.Z);
            world.Events.Clear();
            world.Step();
            Assert.Empty(world.Events.OfType<LootTakenEvent>());
            Assert.Equal(wantPickups, world.Loot.Count);
            Assert.Equal(slot0.ActiveLootId, world.GetFfaPickupSlot(0).ActiveLootId);

            // Free room for exactly 1 Small Package (2 adjacent cells in inventory), wait retry cooldown (30 ticks), then walk over.
            var invEntries = host.Inventory.Entries.Where(e => e.Stack.Kind == StackKind.Item).OrderBy(e => e.X).ThenBy(e => e.Y).ToList();
            host.Inventory.Remove(invEntries[0].EntryId);
            host.Inventory.Remove(invEntries[1].EntryId);
            SimDriver.StepTicks(world, 29);
            world.Events.Clear();
            world.Step();

            var partial = Assert.Single(world.Events.OfType<LootTakenEvent>());
            Assert.False(partial.Gone);
            Assert.Equal((byte)1, Assert.Single(partial.Items).Count);
            Assert.Equal(wantPickups, world.Loot.Count);
            Assert.Equal(slot0.ActiveLootId, world.GetFfaPickupSlot(0).ActiveLootId);

            // RestartRun back to Lobby clears all pickups with LootGoneEvent and stops respawns.
            world.Events.Clear();
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RestartRun(0), keepEvents: true));
            Assert.Equal(RunPhase.Lobby, world.Run.Phase);
            Assert.Empty(world.Loot);
            Assert.Equal(wantPickups, world.Events.OfType<LootGoneEvent>().Count());

            SimDriver.StepTicks(world, (int)SimConstants.SecondsToTicks(Db.Balance.GetDouble("ffaPickupRespawnSeconds")) + 10);
            Assert.Empty(world.Loot);
        }

        [Fact]
        public void InvalidFfaBalanceKeys_AreFlaggedByContentValidator()
        {
            string root = DirectoryContentSource.FindContentRoot(AppContext.BaseDirectory)!;
            var real = new DirectoryContentSource(root);
            string balance = real.ReadText("balance.json")!;
            string broken = balance
                .Replace("\"ffaCountdownSeconds\": 5", "\"ffaCountdownSeconds\": 0")
                .Replace("\"ffaMatchSeconds\": 480", "\"ffaMatchSeconds\": 0")
                .Replace("\"ffaRespawnSeconds\": 3", "\"ffaRespawnSeconds\": -1")
                .Replace("\"ffaProtectionSeconds\": 2", "\"ffaProtectionSeconds\": -1")
                .Replace("\"ffaPickupCount\": 12", "\"ffaPickupCount\": 0")
                .Replace("\"ffaPickupRespawnSeconds\": 15", "\"ffaPickupRespawnSeconds\": 0")
                .Replace("\"ffaPickupAmmo\": 3", "\"ffaPickupAmmo\": 0")
                .Replace("\"ffaStartAmmo\": 2", "\"ffaStartAmmo\": -1");
            var source = new OverrideBalanceSource(real, broken);
            ContentDb.TryLoad(source, out var errors);

            Assert.Contains(errors, e => e.Contains("'ffaCountdownSeconds' must be > 0"));
            Assert.Contains(errors, e => e.Contains("'ffaMatchSeconds' must be > 0"));
            Assert.Contains(errors, e => e.Contains("'ffaRespawnSeconds' must be > 0"));
            Assert.Contains(errors, e => e.Contains("'ffaProtectionSeconds' must be >= 0"));
            Assert.Contains(errors, e => e.Contains("'ffaPickupCount' must be >= 1"));
            Assert.Contains(errors, e => e.Contains("'ffaPickupRespawnSeconds' must be > 0"));
            Assert.Contains(errors, e => e.Contains("'ffaPickupAmmo' must be in 1..255"));
            Assert.Contains(errors, e => e.Contains("'ffaStartAmmo' must be >= 0"));
        }

        private sealed class OverrideBalanceSource : IContentSource
        {
            private readonly IContentSource _inner;
            private readonly string _balance;
            public OverrideBalanceSource(IContentSource inner, string balance) { _inner = inner; _balance = balance; }
            public string? ReadText(string relativePath) => relativePath == "balance.json" ? _balance : _inner.ReadText(relativePath);
            public IReadOnlyList<string> ListJson(string relativeDir) => _inner.ListJson(relativeDir);
        }
    }
}
