using System;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Sim
{
    /// <summary>
    /// The exits of an endless run (doc 01 §2.6, doc 05 §3.5): every few shifts a boss comes with the raid's first
    /// pulse. Felled before the raid ends it opens the exit, and at Payday the team votes: leave with a win and
    /// extra Postal Rank XP, or keep playing.
    /// </summary>
    public sealed partial class SimWorld
    {
        private Enemy? _boss;

        /// <summary>The boss on the field, or null.</summary>
        public Enemy? Boss => _boss;

        /// <summary>Payday at an open exit: votes are taken.</summary>
        public bool ExitVoteOpen =>
            Run.Phase == RunPhase.Payday && Run.Exit == ExitState.Open && Run.LastSummary is { } s && (s.QuotaMet || QuotaWaived);

        /// <summary>The extra XP a run's results earn by leaving at an exit, before the stamps' bonus; a playtest's flags earn none.</summary>
        public static int ExitXp(WaveDef waves, RunResults results) =>
            results.Outcome != RunOutcome.Victory || results.QuotaWaived || results.FirstShift > 1 ? 0 : waves.Exits.XpOf(results.LastShift);

        private void SpawnBoss(WaveDef waves)
        {
            var def = waves.Exits.BossOf(Run.Shift);
            if (def == null || _boss != null || Run.Exit != ExitState.None || Map.SpawnEdges.Count == 0) return;
            var edge = Map.SpawnEdges[Math.Max(0, _raidEdgeA)];
            var boss = SpawnEnemy(def.Enemy, edge.X, edge.Z, mega: true, always: true)!;
            boss.Edge = edge.Index;
            boss.Boss = def;
            boss.MaxHp = boss.Hp = def.HpFor(Run.PlayerCount);
            if (def.Attack != null) boss.BossAttackTick = Tick + SimConstants.SecondsToTicks(def.Attack.EverySeconds);
            _boss = boss;
            Run.Exit = ExitState.Fight;
            AddBossEvent(boss, BossStage.Arrived);
        }

        private void StepBoss()
        {
            if (_boss is not { Boss: { } def } boss || boss.State == EnemyState.Flee) return;
            int due = boss.Hp < boss.MaxHp / 3f ? 2 : boss.Hp < boss.MaxHp * 2f / 3f ? 1 : 0;
            while (boss.BossCalls < due)
            {
                var exits = Content.Waves.Exits;
                int count = Run.PlayerCount >= exits.BigTeamPlayers ? exits.HelpersPerCallBigTeam : exits.HelpersPerCall;
                for (int i = 0; i < count && def.Helpers.Count > 0; i++)
                {
                    var helper = SpawnEnemy(def.Helpers[Math.Min(boss.BossCalls, def.Helpers.Count - 1)], boss.X + (i % 3 - 1) * 1.5f, boss.Z + (i / 3 - 1) * 1.5f);
                    if (helper != null) helper.Edge = boss.Edge;
                }
                boss.BossCalls++;
                bool rage = boss.BossCalls == 2;
                if (rage) boss.BaseSpeed = boss.Speed *= exits.RageSpeedMult;
                AddBossEvent(boss, rage ? BossStage.Raging : BossStage.CalledHelp);
            }
        }

        private void BossFell(Enemy boss)
        {
            _boss = null;
            Run.Exit = ExitState.Open;
            AddBossEvent(boss, BossStage.Felled);
        }

        /// <summary>The raid is over and the boss still stands: it flees with the others and the exit stays shut.</summary>
        private void BossGotAway()
        {
            if (_boss == null) return;
            Run.Exit = ExitState.Shut;
            AddBossEvent(_boss, BossStage.GotAway);
            _boss = null;
        }

        private void AddBossEvent(Enemy boss, BossStage stage) =>
            Events.Add(new BossEvent { Enemy = boss.Id, Stage = stage, Shift = (byte)Math.Min(Run.Shift, byte.MaxValue), X = boss.X, Z = boss.Z });

        private OpResult VoteExitOp(Player player, in SimRequest r)
        {
            if (!ExitVoteOpen) return OpResult.WrongPhase;
            player.ExitVote = r.Count != 0 ? ExitVote.Leave : ExitVote.Stay;
            return OpResult.Ok;
        }

        private byte CountVotes(ExitVote vote)
        {
            int n = 0;
            foreach (var p in _players)
                if (!p.Away && p.ExitVote == vote) n++;
            return (byte)Math.Min(n, byte.MaxValue);
        }

        private bool EverybodyVoted() => PresentCount > 0 && CountVotes(ExitVote.None) == 0;
    }
}
