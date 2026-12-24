using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim
{
    /// <summary>
    /// Doc 05 §2's airborne trait, the Balloon: it flies straight at the first class of its
    /// targetPriority within aggroRange — over houses, walls and whatever else stands in the way —
    /// and, hovering over it, drops a bomb every attackRate: its damage to everything built and every
    /// carrier within traitParams.bombRadius of where it falls. Only the mail cannon and turrets
    /// reach it; the hammer and spikes do not, and it stops nobody (design choice 135).
    /// </summary>
    public sealed partial class SimWorld
    {
        private readonly List<Construct> _bombScratch = new List<Construct>();

        /// <summary>One tick of an airborne raider that is not winding up or fleeing.</summary>
        private void StepAirborne(Enemy e, float dt)
        {
            if (!ChooseTarget(e, dt, out var target, out var built)) return;
            float gx = target != null ? target.Move.X : built!.CentreX, gz = target != null ? target.Move.Z : built!.CentreZ;
            float dx = gx - e.X, dz = gz - e.Z;
            if (dx * dx + dz * dz <= e.Def.AttackRange * e.Def.AttackRange)
            {
                if (Tick < e.NextAttackTick) return;
                e.NextAttackTick = Tick + Core.SimConstants.SecondsToTicks(e.Def.AttackRate);
                StartWindup(e, _combat.WindupTicks, EnemyWindupKind.Bomb, e.Def.BombRadius + _move.Radius);
                return;
            }
            Walk(e, gx, gz, e.Speed * dt);
        }

        /// <summary>The windup is over: releases a bomb that falls for enemyBombFallSeconds before exploding on impact.</summary>
        private void DropBomb(Enemy e)
        {
            float r = e.Def.BombRadius;
            bool atConstruct = false;
            foreach (var c in Constructs.All)
                if (ConstructSurfaceDistance(c, e.X, e.Z, out _, out _) <= r) { atConstruct = true; break; }
            _enemyBombs.Add(new EnemyBomb
            {
                X = e.X,
                Z = e.Z,
                Damage = e.Damage,
                Radius = r,
                EnemyKind = e.Def.Index,
                ExplodeTick = Tick + _combat.BombFallTicks,
            });
            Events.Add(new EnemyShotEvent { Kind = EnemyShotKind.Bomb, FromX = e.X, FromZ = e.Z, ToX = e.X, ToZ = e.Z, AtConstruct = atConstruct });
        }

        private void StepEnemyBombs()
        {
            if (_enemyBombs.Count == 0) return;
            bool hasRelief = Map.Relief != null;
            for (int i = _enemyBombs.Count - 1; i >= 0; i--)
            {
                var b = _enemyBombs[i];
                if (Tick < b.ExplodeTick) continue;
                _enemyBombs.RemoveAt(i);
                float impactY = hasRelief ? Map.HeightAt(b.X, b.Z) : 0f;
                _bombScratch.Clear();
                foreach (var c in Constructs.All)
                    if (ConstructSurfaceDistance(c, b.X, b.Z, out _, out _) <= b.Radius) _bombScratch.Add(c);
                foreach (var c in _bombScratch) DamageConstruct(c, b.Damage);
                float reach = b.Radius + _move.Radius;
                foreach (var p in _players)
                {
                    if (p.Dead) continue;
                    float dx = p.Move.X - b.X, dz = p.Move.Z - b.Z;
                    float dy = hasRelief ? p.Move.Y - impactY : 0f;
                    if (dx * dx + dy * dy + dz * dz <= reach * reach) DamagePlayer(p, b.Damage, b.EnemyKind);
                }
                _bombScratch.Clear();
            }
        }
    }
}
