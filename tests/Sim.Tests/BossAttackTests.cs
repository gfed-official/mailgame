using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>The exit bosses' own attacks (doc 05 §3.5).</summary>
    public class BossAttackTests
    {
        private static ContentDb Db => TestContent.Db;
        private readonly List<SimEvent> _seen = new List<SimEvent>();
        private uint _req = 1;

        private void Step(SimWorld world, int ticks = 1)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.Step();
                _seen.AddRange(world.Events);
                world.Events.Clear();
            }
        }

        /// <summary>The boss of <paramref name="shift"/> on the open street with its attack due, no other raider about.</summary>
        private (SimWorld World, Enemy Boss, BossAttackDef Own) Meet(int shift, float x = 40f, float z = 28f)
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 5 });
            var p = world.AddPlayer("P")!;
            p.Playtest = PlaytestFlags.RaidNow | PlaytestFlags.NoQuota;
            p.PlaytestShift = (byte)shift;
            foreach (var request in new[] { SimRequest.StartRun(0), SimRequest.SetReady(0, true) })
            {
                var r = request;
                r.RequestId = _req++;
                world.Submit(p.Id, r);
                Step(world);
            }
            for (int i = 0; i < 300 && world.Boss == null; i++) Step(world);
            var boss = world.Boss!;
            foreach (var e in world.Enemies.Where(e => e != boss).ToList()) world.DamageEnemy(e, 99999f, null);
            boss.X = x; boss.Z = z;
            boss.State = EnemyState.Chase;
            boss.BossAttackTick = world.Tick;
            return (world, boss, boss.Boss!.Attack!);
        }

        private static void Put(Player p, float x, float z) { p.Move.X = x; p.Move.Z = z; }

        private EnemyWindupEvent Own(SimWorld world, EnemyWindupKind kind)
        {
            Step(world);
            return Assert.Single(_seen.OfType<EnemyWindupEvent>(), e => e.Kind == kind);
        }

        private static int Ticks(double seconds) => (int)SimConstants.SecondsToTicks(seconds);

        [Fact]
        public void Shockwave_HitsWhoStandsInTheRing_ThenTheGiantRests()
        {
            var (world, boss, own) = Meet(10);
            var p = world.Players[0];
            Put(p, boss.X - 5f, boss.Z);
            var windup = Own(world, EnemyWindupKind.Shockwave);
            Assert.Equal((own.Reach, Ticks(own.WindupSeconds)), (windup.Reach, (int)windup.WindupTicks));
            float hp = p.Hp;
            Step(world, windup.WindupTicks - 1);
            Assert.Equal(hp, p.Hp);
            Step(world, 2);
            Assert.Equal(hp - own.Damage, p.Hp, 1);

            float x = boss.X, z = boss.Z;
            Step(world, Ticks(own.RestSeconds) - 5);
            Assert.Equal((x, z), (boss.X, boss.Z));
            float before = boss.Hp;
            world.DamageEnemy(boss, 100f, null);
            Assert.Equal(100f * own.RestDamageMult, before - boss.Hp, 1);
            Step(world, 10);
            before = boss.Hp;
            world.DamageEnemy(boss, 100f, null);
            Assert.Equal(100f, before - boss.Hp, 1);
        }

        [Fact]
        public void Shockwave_MissesWhoIsInTheAir_OrOutOfTheRing()
        {
            foreach (bool jump in new[] { true, false })
            {
                _seen.Clear();
                var (world, boss, own) = Meet(10);
                var p = world.Players[0];
                Put(p, boss.X - 5f, boss.Z);
                var windup = Own(world, EnemyWindupKind.Shockwave);
                float hp = p.Hp;
                if (!jump) Put(p, boss.X - own.Reach - 1f, boss.Z);
                Step(world, windup.WindupTicks - 4);
                for (int i = 0; i < 6; i++)
                {
                    if (jump) world.QueueInput(p.Id, new PlayerInput { Seq = p.LastQueuedSeq + 1, Buttons = InputButtons.Jump });
                    Step(world);
                }
                Assert.Equal(hp, p.Hp);
            }
        }

        [Fact]
        public void Charge_RunsItsLane_AndHitsWhoIsInItOnce()
        {
            var (world, boss, own) = Meet(15);
            var p = world.Players[0];
            Put(p, boss.X - 7f, boss.Z);
            var windup = Own(world, EnemyWindupKind.Charge);
            Assert.Equal(own.Reach, windup.Reach);
            float hp = p.Hp, x = boss.X;
            Step(world, windup.WindupTicks - 1);
            Assert.Equal((x, hp), (boss.X, p.Hp));
            Step(world, Ticks(own.Reach / own.Speed) + 3);
            Assert.InRange(x - boss.X, own.Reach - 1f, own.Reach + 1f);
            Assert.Equal(hp - own.Damage, p.Hp, 1);
            Assert.True(boss.BossRestTick > world.Tick);
        }

        [Fact]
        public void Charge_KeepsTheWayItShowed_SoAStepAsideDodgesIt()
        {
            var (world, boss, _) = Meet(15);
            var p = world.Players[0];
            Put(p, boss.X - 7f, boss.Z);
            var windup = Own(world, EnemyWindupKind.Charge);
            float hp = p.Hp, z = boss.Z;
            Put(p, boss.X - 7f, boss.Z + 3.5f);
            Step(world, windup.WindupTicks + 25);
            Assert.Equal(hp, p.Hp);
            Assert.Equal(z, boss.Z, 1);
        }

        [Fact]
        public void Charge_EndsAtWhatStandsUpToIt()
        {
            var (world, boss, own) = Meet(15);
            var p = world.Players[0];
            Put(p, boss.X - 11f, boss.Z);
            int tx = (int)((boss.X - 6f) / SimConstants.TileSize), tz = (int)(boss.Z / SimConstants.TileSize);
            var wall = world.PutUp(Db.Buildings.First(b => b.Id == "wall_stone"), tx, tz)!;
            float full = wall.Hp;
            var windup = Own(world, EnemyWindupKind.Charge);
            Step(world, windup.WindupTicks + 30);
            Assert.Equal(full - own.StructureDamage, wall.Hp, 1);
            Assert.True(boss.X > wall.CentreX);
            Assert.True(boss.BossRestTick > 0 && boss.ChargeTicks == 0);
        }

        [Theory]
        [InlineData("\"kind\": \"charge\"", "\"kind\": \"dance\"", "unknown kind")]
        [InlineData("\"windupSeconds\": 1.1", "\"windupSeconds\": 9", "windupSeconds")]
        [InlineData("\"hpSolo\": 6000", "\"hpSolo\": 0", "hpSolo")]
        public void BadBossAttack_IsAContentError(string from, string to, string names)
        {
            string root = DirectoryContentSource.FindContentRoot(AppContext.BaseDirectory)!;
            var source = new MemoryContentSource();
            foreach (string file in Directory.GetFiles(root, "*.json", SearchOption.AllDirectories))
                source.Files[Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')] = File.ReadAllText(file);
            string waves = source.Files["waves/waves.json"];
            Assert.Contains(from, waves);
            source.Files["waves/waves.json"] = waves.Replace(from, to);
            Assert.Contains(names, Assert.ThrowsAny<Exception>(() => ContentDb.Load(source)).Message);
        }
    }
}
