using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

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
            var (x, z) = BossStart(edge, waves.Exits.BossMaxDistance);
            var boss = SpawnEnemy(def.Enemy, x, z, mega: true, always: true)!;
            boss.Edge = edge.Index;
            boss.Boss = def;
            boss.MaxHp = boss.Hp = def.Hp;
            _boss = boss;
            Run.Exit = ExitState.Fight;
            AddBossEvent(boss, BossStage.Arrived);
        }

        /// <summary>
        /// Where the boss comes in: the raid's edge, or on a big map the first point of the way in that is within
        /// <paramref name="most"/> metres of the Post Office, so a slow boss has not walked its raid away.
        /// </summary>
        private (float X, float Z) BossStart(SpawnEdge edge, float most)
        {
            float px = Map.PostOffice.SpawnPadX, pz = Map.PostOffice.SpawnPadZ;
            bool Within(float x, float z) => (x - px) * (x - px) + (z - pz) * (z - pz) <= most * most;
            if (most <= 0f || Within(edge.X, edge.Z)) return (edge.X, edge.Z);
            var way = new List<(float X, float Z)>();
            TilePathfinder.Find(Map, edge.X, edge.Z, px, pz, way, _navScratch, Constructs, ignoreBuilt: true);
            foreach (var (x, z) in way)
                if (Within(x, z)) return (x, z);
            return (edge.X, edge.Z);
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
