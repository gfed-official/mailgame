using System;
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
    /// Honest enemy attack telegraphs (design choices 222–224): every enemy commits with a reliable
    /// <see cref="EnemyWindupEvent"/> whose StrikeTick and Reach match the exact hit judgement;
    /// leaving the hit area during wind-up or projectile flight avoids damage, staying takes it, and
    /// the Wall Breaker burns its readable fuse before detonating.
    /// </summary>
    public class EnemyTelegraphTests
    {
        private const int Tps = SimConstants.TickRate;
        private static ContentDb Db => TestContent.Db;

        private static (SimWorld World, Player Carrier) OnTheStreet(float x = 50f, float z = 28f)
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false });
            var p = world.AddPlayer("carrier")!;
            p.MaxHp = p.Hp = 1000f;
            SimDriver.Teleport(p, x, z);
            return (world, p);
        }

        private static EnemyWindupEvent StepUntilWindup(SimWorld world, Enemy e, int maxTicks = 5 * Tps)
        {
            for (int i = 0; i < maxTicks; i++)
            {
                world.Events.Clear();
                world.Step();
                var ev = world.Events.OfType<EnemyWindupEvent>().FirstOrDefault(w => w.Enemy == e.Id);
                if (ev != null) return ev;
            }
            throw new Xunit.Sdk.XunitException($"{e.Def.Id} never emitted EnemyWindupEvent");
        }

        private static void StepToTick(SimWorld world, uint targetTick)
        {
            while (world.Tick < targetTick) world.Step();
        }

        // --- Melee: Raider, Swarmling, Hog Rider, Giant -----------------------------------------

        [Theory]
        [InlineData("barbarian", EnemyWindupKind.Melee)]
        [InlineData("swarmling", EnemyWindupKind.Melee)]
        [InlineData("hog_rider", EnemyWindupKind.Melee)]
        [InlineData("giant", EnemyWindupKind.Heavy)]
        public void MeleeEnemy_StayingInReachTakesDamageOnStrikeTick_SteppingJustPastReachDodges(string enemyId, EnemyWindupKind expectedKind)
        {
            var def = Db.Enemy(enemyId);
            float expectedReach = def.AttackRange + def.Radius;

            // 1. Staying in reach takes damage on the exact StrikeTick (not a tick earlier).
            var (worldStay, pStay) = OnTheStreet();
            var eStay = worldStay.SpawnEnemy(def, 50f + def.AttackRange + 0.5f, 28f)!;
            if (def.Siege) worldStay.DamageEnemy(eStay, 1f, pStay);
            var wStay = StepUntilWindup(worldStay, eStay);
            Assert.Equal((expectedKind, (byte)12), (wStay.Kind, wStay.WindupTicks));
            Assert.Equal(worldStay.Tick + 12u, wStay.StrikeTick);
            Assert.Equal(expectedReach, wStay.Reach, 4);

            StepToTick(worldStay, wStay.StrikeTick - 1);
            Assert.Equal(pStay.MaxHp, pStay.Hp);
            worldStay.Step();
            Assert.Equal(wStay.StrikeTick, worldStay.Tick);
            Assert.Equal(pStay.MaxHp - def.Damage, pStay.Hp);

            // 2. Stepping just 0.15 m outside the advertised Reach (where old WindupSlack=0.6 still hit) dodges cleanly.
            var (worldDodge, pDodge) = OnTheStreet();
            var eDodge = worldDodge.SpawnEnemy(def, 50f + def.AttackRange + 0.5f, 28f)!;
            if (def.Siege) worldDodge.DamageEnemy(eDodge, 1f, pDodge);
            var wDodge = StepUntilWindup(worldDodge, eDodge);
            SimDriver.Teleport(pDodge, eDodge.X - (wDodge.Reach + 0.15f), eDodge.Z);
            StepToTick(worldDodge, wDodge.StrikeTick);
            Assert.Equal(pDodge.MaxHp, pDodge.Hp);
        }

        [Fact]
        public void Raider_CirclingBehindDuringWindupDodgesTheSwing()
        {
            var (world, p) = OnTheStreet(50f, 28f);
            var e = world.SpawnEnemy(Db.Enemy("barbarian"), 51.6f, 28f)!;
            var w = StepUntilWindup(world, e);
            // Raider faces west (-X) toward the carrier; carrier moves behind its back (+X), still within AttackRange+Radius.
            SimDriver.Teleport(p, e.X + 1.2f, e.Z);
            StepToTick(world, w.StrikeTick);
            Assert.Equal(p.MaxHp, p.Hp);
        }

        // --- Wall Breaker: readable fuse wind-up ------------------------------------------------

        [Fact]
        public void WallBreaker_WaitsItsFuse_PlayerWhoStaysTakesBlast_PlayerWhoLeavesDodges()
        {
            var def = Db.Enemy("wall_breaker");
            uint expectedFuse = SimConstants.SecondsToTicks(def.FuseSeconds);
            Assert.Equal(12u, expectedFuse);
            float expectedReach = def.BlastRadius + Db.Balance.GetFloat("playerRadius");

            // 1. Staying in blast radius: still alive and harmless until exact StrikeTick, then explodes.
            var (worldStay, pStay) = OnTheStreet(50f, 28f);
            var wbStay = worldStay.SpawnEnemy(def, 52.5f, 28f)!;
            var wStay = StepUntilWindup(worldStay, wbStay);
            Assert.Equal((EnemyWindupKind.Fuse, (byte)expectedFuse), (wStay.Kind, wStay.WindupTicks));
            Assert.Equal(expectedReach, wStay.Reach, 4);

            StepToTick(worldStay, wStay.StrikeTick - 1);
            Assert.Contains(wbStay, worldStay.Enemies);
            Assert.Equal(pStay.MaxHp, pStay.Hp);

            worldStay.Events.Clear();
            worldStay.Step();
            Assert.DoesNotContain(wbStay, worldStay.Enemies);
            Assert.Equal(pStay.MaxHp - def.Damage, pStay.Hp);
            Assert.Single(worldStay.Events.OfType<EnemyShotEvent>(), s => s.Kind == EnemyShotKind.Blast);

            // 2. Stepping outside the advertised blast Reach during the fuse dodges the blast completely.
            var (worldDodge, pDodge) = OnTheStreet(50f, 28f);
            var wbDodge = worldDodge.SpawnEnemy(def, 52.5f, 28f)!;
            var wDodge = StepUntilWindup(worldDodge, wbDodge);
            SimDriver.Teleport(pDodge, wbDodge.X - (wDodge.Reach + 0.15f), wbDodge.Z);
            StepToTick(worldDodge, wDodge.StrikeTick);
            Assert.DoesNotContain(wbDodge, worldDodge.Enemies);
            Assert.Equal(pDodge.MaxHp, pDodge.Hp);
        }

        [Fact]
        public void WallBreaker_KilledMidFuse_DoesNotDetonate()
        {
            var (world, p) = OnTheStreet(50f, 29f);
            var wallDef = Db.Building("wall_wood");
            var wall = world.Constructs.Add(wallDef, (int)MathF.Floor(57f / SimConstants.TileSize), (int)MathF.Floor(29f / SimConstants.TileSize), 1, wallDef.Hp, 0);
            var wb = world.SpawnEnemy(Db.Enemy("wall_breaker"), 60f, 29f)!;
            var w = StepUntilWindup(world, wb);
            Assert.Equal(EnemyWindupKind.Fuse, w.Kind);
            // Halfway through the fuse, the wall is untouched and killing the runner prevents the blast.
            StepToTick(world, w.StrikeTick - 4);
            Assert.Equal(wallDef.Hp, wall.Hp);
            world.DamageEnemy(wb, 100f, p);
            StepToTick(world, w.StrikeTick + 5);
            Assert.Equal(wallDef.Hp, wall.Hp);
            Assert.Equal(p.MaxHp, p.Hp);
        }

        // --- Archer: simulated arrow flight -----------------------------------------------------

        [Fact]
        public void Archer_ArrowFliesAtSimSpeed_StationaryGetsHitAfterFlight_StrafingDodges()
        {
            var def = Db.Enemy("archer");
            float speed = Db.Balance.GetFloat("enemyArrowSpeed");
            Assert.True(speed > 0f);

            // 1. Stationary target 12 m away: no damage on release tick; arrow lands after ~12 / speed seconds.
            var (worldHit, pHit) = OnTheStreet(50f, 28f);
            var aHit = worldHit.SpawnEnemy(def, 62f, 28f)!;
            var wHit = StepUntilWindup(worldHit, aHit);
            Assert.Equal(EnemyWindupKind.Ranged, wHit.Kind);
            StepToTick(worldHit, wHit.StrikeTick);
            // Arrow just released: in flight, zero instant hitscan damage!
            Assert.Single(worldHit.EnemyArrows);
            Assert.Equal(pHit.MaxHp, pHit.Hp);
            uint releaseTick = worldHit.Tick;
            while (pHit.Hp == pHit.MaxHp && worldHit.Tick < releaseTick + 2 * Tps) worldHit.Step();
            Assert.Equal(pHit.MaxHp - def.Damage, pHit.Hp);
            int flightTicks = (int)(worldHit.Tick - releaseTick);
            int expectedTicks = (int)MathF.Ceiling((12f - (Db.Balance.GetFloat("playerRadius") + SimWorld.EnemyArrowHitRadius)) / (speed * SimConstants.TickDt));
            Assert.InRange(flightTicks, expectedTicks - 1, expectedTicks + 1);

            // 2. Player who sidesteps perpendicular after release dodges the arrow completely.
            var (worldDodge, pDodge) = OnTheStreet(50f, 28f);
            var aDodge = worldDodge.SpawnEnemy(def, 62f, 28f)!;
            var wDodge = StepUntilWindup(worldDodge, aDodge);
            StepToTick(worldDodge, wDodge.StrikeTick);
            Assert.Single(worldDodge.EnemyArrows);
            // Sidestep 1.5 m north out of the arrow's line while it flies.
            SimDriver.Teleport(pDodge, pDodge.Move.X, pDodge.Move.Z - 1.5f);
            aDodge.NextAttackTick = worldDodge.Tick + 10 * Tps;
            for (int i = 0; i < 2 * Tps && worldDodge.EnemyArrows.Count > 0; i++) worldDodge.Step();
            Assert.Empty(worldDodge.EnemyArrows);
            Assert.Equal(pDodge.MaxHp, pDodge.Hp);
        }

        // --- Bomb Balloon: simulated bomb fall --------------------------------------------------

        [Fact]
        public void Balloon_BombFallsBeforeExploding_LeavingDropRingDodges_StayingTakesDamage()
        {
            var def = Db.Enemy("balloon");
            uint fallTicks = SimConstants.SecondsToTicks(Db.Balance.GetDouble("enemyBombFallSeconds"));
            float expectedReach = def.BombRadius + Db.Balance.GetFloat("playerRadius");

            var (world, pStay) = OnTheStreet(51f, 29f);
            var pDodge = world.AddPlayer("dodger")!;
            pDodge.MaxHp = pDodge.Hp = 1000f;
            SimDriver.Teleport(pDodge, 51f, 29f);

            var turretDef = Db.Building("turret");
            var turret = world.Constructs.Add(turretDef, (int)MathF.Floor(51f / SimConstants.TileSize), (int)MathF.Floor(29f / SimConstants.TileSize), 0, turretDef.Hp, 0);
            var balloon = world.SpawnEnemy(def, 52.5f, 29f)!;
            balloon.MaxHp = balloon.Hp = 100000f;

            var w = StepUntilWindup(world, balloon);
            Assert.Equal(EnemyWindupKind.Bomb, w.Kind);
            Assert.Equal(expectedReach, w.Reach, 4);

            // On StrikeTick the bomb is dropped (in flight), NOT detonated yet.
            StepToTick(world, w.StrikeTick);
            var bomb = Assert.Single(world.EnemyBombs);
            Assert.Equal(w.StrikeTick + fallTicks, bomb.ExplodeTick);
            Assert.Equal(turretDef.Hp, turret.Hp);
            Assert.Equal(pStay.MaxHp, pStay.Hp);
            Assert.Equal(pDodge.MaxHp, pDodge.Hp);

            // Dodger steps just outside the advertised bomb Reach while the bomb is falling.
            SimDriver.Teleport(pDodge, bomb.X - (w.Reach + 0.15f), bomb.Z);

            // One tick before impact: still no damage.
            StepToTick(world, bomb.ExplodeTick - 1);
            Assert.Equal(turretDef.Hp, turret.Hp);
            Assert.Equal(pStay.MaxHp, pStay.Hp);

            // Exact impact tick: turret and staying player take 30, dodger takes 0.
            world.Step();
            Assert.Empty(world.EnemyBombs);
            Assert.Equal(turretDef.Hp - (int)def.Damage, turret.Hp);
            Assert.Equal(pStay.MaxHp - def.Damage, pStay.Hp);
            Assert.Equal(pDodge.MaxHp, pDodge.Hp);
        }

        // --- Iron Tank: heavy mace strike wind-up -----------------------------------------------

        [Fact]
        public void Tank_HeavyStrikeEmitsHeavyWindup_AndLandsOnExactStrikeTick()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false });
            var host = world.AddPlayer("host")!;
            host.MaxHp = host.Hp = 10000f;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            var po = world.Map.PostOffice;
            SimDriver.Teleport(host, po.SpawnPadX - 20f, po.SpawnPadZ);

            // Spawn a Tank just outside the Post Office so it winds up its heavy mace strike.
            float x = po.SpawnPadX;
            while (world.PostOfficeDistance(x, po.SpawnPadZ, out _, out _) < 2.5f) x += 0.25f;
            var tankDef = Db.Enemy("tank");
            var tank = world.SpawnEnemy(tankDef, x, po.SpawnPadZ)!;

            var w = StepUntilWindup(world, tank, 10 * Tps);
            Assert.Equal(EnemyWindupKind.Heavy, w.Kind);
            Assert.Equal(tankDef.AttackRange + tank.Radius, w.Reach, 4);

            float hpBefore = world.PostOfficeHp;
            StepToTick(world, w.StrikeTick - 1);
            Assert.Equal(hpBefore, world.PostOfficeHp);
            world.Step();
            Assert.Equal(hpBefore - tankDef.Damage, world.PostOfficeHp);
        }
    }
}
