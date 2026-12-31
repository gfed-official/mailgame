using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>Enemy health growth, the exit bosses and the vote at the exit (doc 01 §2.6, doc 05 §3.5).</summary>
    public class ExitTests
    {
        private static ContentDb Db => TestContent.Db;
        private readonly List<SimEvent> _seen = new List<SimEvent>();
        private uint _req = 1;

        private OpResult Ask(SimWorld world, Player p, SimRequest r)
        {
            r.RequestId = _req++;
            world.Submit(p.Id, r);
            Step(world);
            return _seen.OfType<RequestResultEvent>().Last(e => e.RequestId == r.RequestId).Result;
        }

        private void Step(SimWorld world, int ticks = 1)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.Step();
                _seen.AddRange(world.Events);
                world.Events.Clear();
            }
        }

        /// <summary>The Delivery of <paramref name="shift"/>, its raid coming at once.</summary>
        private SimWorld InDelivery(int shift, int players = 1, PlaytestFlags flags = PlaytestFlags.RaidNow | PlaytestFlags.NoQuota)
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 5 });
            for (int i = 0; i < players; i++) world.AddPlayer("P" + i);
            world.Players[0].Playtest = flags;
            world.Players[0].PlaytestShift = (byte)shift;
            Assert.Equal(OpResult.Ok, Ask(world, world.Players[0], SimRequest.StartRun(0)));
            foreach (var p in world.Players) Ask(world, p, SimRequest.SetReady(0, true));
            Assert.Equal((RunPhase.Delivery, shift), (world.Run.Phase, world.Run.Shift));
            return world;
        }

        private Enemy MeetBoss(SimWorld world)
        {
            for (int i = 0; i < 300 && world.Boss == null; i++) Step(world);
            return world.Boss!;
        }

        [Theory]
        [InlineData(5u)]
        [InlineData(13u)]
        [InlineData(7932u)]
        public void OnAnIsland_TheBossComesInCloseEnoughToReachThePostOfficeInItsRaid(uint seed)
        {
            var world = new SimWorld(Db, new SimSettings { Seed = seed, MapId = World.WorldGenerator.SmallIsland });
            var host = world.AddPlayer("P")!;
            host.Playtest = PlaytestFlags.RaidNow | PlaytestFlags.NoQuota;
            host.PlaytestShift = 10;
            Assert.Equal(OpResult.Ok, Ask(world, host, SimRequest.StartRun(0)));
            Ask(world, host, SimRequest.SetReady(0, true));
            var boss = MeetBoss(world);
            var po = world.Map.PostOffice;
            double away = Math.Sqrt((boss.X - po.SpawnPadX) * (boss.X - po.SpawnPadX) + (boss.Z - po.SpawnPadZ) * (boss.Z - po.SpawnPadZ));
            Assert.InRange(away, 40.0, Db.Waves.Exits.BossMaxDistance + 0.5);
            // On ground it can walk: it gets nearer.
            float x = boss.X, z = boss.Z;
            Step(world, 10 * 30);
            Assert.True(Math.Abs(boss.X - x) + Math.Abs(boss.Z - z) > 5f, "the boss stands still where it came in");
        }

        private void ToPayday(SimWorld world)
        {
            world.Run.PhaseEndTick = world.Tick + 1;
            Step(world, 2);
            Assert.Equal(RunPhase.Payday, world.Run.Phase);
        }

        private SimWorld AtOpenExit(int players, int shift = 10)
        {
            var world = InDelivery(shift, players);
            world.DamageEnemy(MeetBoss(world), 99999f, null);
            ToPayday(world);
            Assert.True(world.ExitVoteOpen);
            return world;
        }

        [Fact]
        public void EnemyHealth_IsFlatToTheFirstExit_ThenGrows15PercentAShift()
        {
            foreach (int shift in new[] { 1, 5, 10 }) Assert.Equal(1f, ShiftSchedule.EnemyHpMult(Db.Waves, shift));
            Assert.Equal(1.15f, ShiftSchedule.EnemyHpMult(Db.Waves, 11), 4);
            Assert.Equal(2.0114f, ShiftSchedule.EnemyHpMult(Db.Waves, 15), 3);
            Assert.True(float.IsFinite(ShiftSchedule.EnemyHpMult(Db.Waves, 100000)));

            var raider = Db.Enemy("barbarian");
            Assert.Equal(raider.Hp, InDelivery(10).SpawnEnemy(raider, 30f, 28f)!.MaxHp);
            var late = InDelivery(12).SpawnEnemy(raider, 30f, 28f)!;
            Assert.Equal(raider.Hp * 1.15f * 1.15f, late.MaxHp, 2);
            Assert.Equal(late.MaxHp, late.Hp);
        }

        [Fact]
        public void Exits_AreEveryFifthShiftFromTheTenth()
        {
            var exits = Db.Waves.Exits;
            Assert.Equal(new[] { 10, 15, 20, 25 }, Enumerable.Range(1, 25).Where(s => exits.Number(s) > 0));
            Assert.Equal(new[] { "Toll Giant", "Toll Tank", "Toll Tank" }, new[] { 10, 15, 20 }.Select(s => exits.BossOf(s)!.Name));
            Assert.Null(exits.BossOf(11));
            Assert.Equal(new[] { 1000, 2500, 5000, 5000, 0 }, new[] { 10, 15, 20, 25, 12 }.Select(exits.XpOf));
        }

        [Theory]
        [InlineData(10, 1, "giant", 6000f)]
        [InlineData(15, 4, "tank", 8000f)]
        public void Boss_ComesWithTheFirstPulse_AtItsOwnHealthForAnyTeam(int shift, int players, string kind, float hp)
        {
            var world = InDelivery(shift, players);
            var boss = MeetBoss(world);
            Assert.Equal((kind, true, hp, hp), (boss.Def.Id, boss.Mega, boss.MaxHp, boss.Hp));
            Assert.Equal((ExitState.Fight, (ushort)boss.Id.Counter), (world.GetGlobalState().Exit, world.GetGlobalState().Boss));
            Assert.Equal(BossStage.Arrived, Assert.Single(_seen.OfType<BossEvent>()).Stage);
            Assert.True(world.Enemies.Count > 1, "the pulse comes with it");
        }

        [Fact]
        public void NoBoss_OnAnotherShift()
        {
            var world = InDelivery(9);
            Step(world, 300);
            Assert.True(world.Enemies.Count > 0);
            Assert.Null(world.Boss);
            Assert.Equal(ExitState.None, world.Run.Exit);
        }

        [Theory]
        [InlineData(1, 4)]
        [InlineData(4, 8)]
        public void Boss_CallsForHelpTwice_AndSpeedsUpAtAThird(int players, int helpers)
        {
            var world = InDelivery(10, players);
            var boss = MeetBoss(world);
            float speed = boss.BaseSpeed;
            int Of(string id) => world.Enemies.Count(e => e.Def.Id == id && !e.Mega);

            int swarm = Of("swarmling");
            world.DamageEnemy(boss, 2100f, null);
            Step(world);
            Assert.Equal((swarm + helpers, speed), (Of("swarmling"), boss.BaseSpeed));
            int raiders = Of("barbarian");
            world.DamageEnemy(boss, 2000f, null);
            Step(world);
            Assert.Equal(raiders + helpers, Of("barbarian"));
            Assert.Equal(speed * 1.5f, boss.BaseSpeed, 3);
            Step(world, 5);
            Assert.Equal(new[] { BossStage.Arrived, BossStage.CalledHelp, BossStage.Raging }, _seen.OfType<BossEvent>().Select(e => e.Stage));
        }

        [Fact]
        public void BossThatOutlivesTheRaid_GetsAway_AndTheRunGoesOnWithoutAVote()
        {
            var world = InDelivery(10);
            MeetBoss(world);
            ToPayday(world);
            Assert.Equal(ExitState.Shut, world.Run.Exit);
            Assert.Null(world.Boss);
            Assert.False(world.ExitVoteOpen);
            Assert.Equal(BossStage.GotAway, _seen.OfType<BossEvent>().Last().Stage);
            Assert.Equal(OpResult.WrongPhase, Ask(world, world.Players[0], SimRequest.VoteExit(0, true)));
            Assert.Equal(OpResult.Ok, Ask(world, world.Players[0], SimRequest.ContinueRun(0)));
            Assert.Equal((RunPhase.Prep, 11, ExitState.None), (world.Run.Phase, world.Run.Shift, world.Run.Exit));
        }

        [Fact]
        public void MissedQuota_EndsTheRun_EvenWithTheBossBeaten()
        {
            var world = InDelivery(10, flags: PlaytestFlags.RaidNow);
            world.DamageEnemy(MeetBoss(world), 99999f, null);
            Assert.Equal(ExitState.Open, world.Run.Exit);
            ToPayday(world);
            Assert.False(world.ExitVoteOpen);
            Ask(world, world.Players[0], SimRequest.ContinueRun(0));
            Assert.Equal((RunPhase.Results, RunOutcome.QuotaMissed), (world.Run.Phase, world.Run.Outcome));
        }

        [Fact]
        public void Vote_MostWin_ATieKeepsPlaying_AndTheHostCannotCutItShort()
        {
            var world = AtOpenExit(3);
            Assert.Equal(OpResult.WrongPhase, Ask(world, world.Players[0], SimRequest.ContinueRun(0)));
            Ask(world, world.Players[0], SimRequest.VoteExit(0, false));
            Ask(world, world.Players[1], SimRequest.VoteExit(0, true));
            Ask(world, world.Players[0], SimRequest.VoteExit(0, true)); // changed their mind
            Assert.Equal(((byte)2, (byte)0, RunPhase.Payday), (world.GetGlobalState().VotesLeave, world.GetGlobalState().VotesStay, world.Run.Phase));
            Ask(world, world.Players[2], SimRequest.VoteExit(0, false));
            Step(world);
            Assert.Equal((RunPhase.Results, RunOutcome.Victory), (world.Run.Phase, world.Run.Outcome));

            var tie = AtOpenExit(2);
            Ask(tie, tie.Players[0], SimRequest.VoteExit(0, true));
            Ask(tie, tie.Players[1], SimRequest.VoteExit(0, false));
            Step(tie);
            Assert.Equal((RunPhase.Prep, 11), (tie.Run.Phase, tie.Run.Shift));
        }

        [Fact]
        public void Vote_NobodyAnswers_TheRunGoesOnWhenTheTimeIsUp()
        {
            var world = AtOpenExit(1);
            Assert.InRange(world.Run.PhaseEndTick - world.Tick, 28u * 30u, 30u * 30u);
            Step(world, 30 * 30 + 2);
            Assert.Equal((RunPhase.Prep, 11), (world.Run.Phase, world.Run.Shift));
        }

        [Fact]
        public void Leaving_PaysTheExitsXpOnTop_ButNotToAPlaytest()
        {
            var waves = Db.Waves;
            RunResults Of(RunOutcome outcome, byte last, byte first = 1, bool waived = false) =>
                new RunResults { Outcome = outcome, LastShift = last, FirstShift = first, QuotaWaived = waived };
            Assert.Equal(1000, SimWorld.ExitXp(waves, Of(RunOutcome.Victory, 10)));
            Assert.Equal(2500, SimWorld.ExitXp(waves, Of(RunOutcome.Victory, 15)));
            Assert.Equal(0, SimWorld.ExitXp(waves, Of(RunOutcome.QuotaMissed, 10)));
            Assert.Equal(0, SimWorld.ExitXp(waves, Of(RunOutcome.PostOfficeLost, 15)));
            Assert.Equal(0, SimWorld.ExitXp(waves, Of(RunOutcome.Victory, 10, first: 10)));
            Assert.Equal(0, SimWorld.ExitXp(waves, Of(RunOutcome.Victory, 10, waived: true)));

            // A run that began at shift 1 and leaves at the first exit.
            var world = AtOpenExit(1);
            world.Run.FirstShift = 1;
            world.Run.ShiftsCompleted = 10;
            world.Players[0].Playtest = PlaytestFlags.None;
            world.Run.LastSummary!.QuotaMet = true;
            Ask(world, world.Players[0], SimRequest.VoteExit(0, true));
            Step(world);
            int plain = ShiftSchedule.Xp(Db.Balance, 10, world.Economy.TotalDeliveries, 1);
            Assert.Equal(plain + 1000, world.Run.Results!.Players[0].Xp);
        }
    }
}
