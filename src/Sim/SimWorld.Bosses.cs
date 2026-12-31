using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim
{
    /// <summary>
    /// The attacks only the exit bosses have (doc 05 §3.5). Both are shown on the ground while the boss winds
    /// up, both can be got out of, and after both it rests: the moment to hit it.
    /// </summary>
    public sealed partial class SimWorld
    {
        private readonly List<Construct> _struck = new List<Construct>();
        /// <summary>A charging boss is as wide as it is drawn, wider than the body it walks with, m.</summary>
        private const float ChargeShoulder = 0.5f;

        /// <summary>One tick of a boss with an attack of its own, not winding up or fleeing. True if that is all it does this tick.</summary>
        private bool StepBossAttack(Enemy e, BossAttackDef own, float dt)
        {
            if (e.ChargeTicks > 0) { StepCharge(e, own, dt); return true; }
            if (Tick < e.BossRestTick) return true;
            if (Tick < e.BossAttackTick) return false;
            if (!BossTarget(e, own, out float x, out float z)) return false;
            if (own.Kind == BossAttackKind.Charge) Face(e, x, z);
            e.BossStrike = true;
            e.BossAttackTick = Tick + SimConstants.SecondsToTicks(own.EverySeconds);
            var kind = own.Kind == BossAttackKind.Charge ? EnemyWindupKind.Charge : EnemyWindupKind.Shockwave;
            StartWindup(e, SimConstants.SecondsToTicks(own.WindupSeconds), kind, own.Reach);
            return true;
        }

        /// <summary>The nearest carrier within its range, else the nearest turret.</summary>
        private bool BossTarget(Enemy e, BossAttackDef own, out float x, out float z)
        {
            x = z = 0f;
            float best = own.Range * own.Range;
            bool found = false;
            foreach (var p in _players)
            {
                if (p.Dead || p.Away || Protected(p)) continue;
                float d = DistanceSq(e, p);
                if (d > best) continue;
                best = d; x = p.Move.X; z = p.Move.Z; found = true;
            }
            if (found) return true;
            foreach (var c in Constructs.All)
            {
                if (!c.Def.IsTurret) continue;
                float dx = c.CentreX - e.X, dz = c.CentreZ - e.Z, d = dx * dx + dz * dz;
                if (d > best) continue;
                best = d; x = c.CentreX; z = c.CentreZ; found = true;
            }
            return found;
        }

        /// <summary>Its windup is over: the ring goes out, or it runs.</summary>
        private void BossStrikes(Enemy e)
        {
            e.BossStrike = false;
            if (e.Boss?.Attack is not { } own) return;
            if (own.Kind == BossAttackKind.Charge)
            {
                e.ChargeTicks = Math.Max(1, (int)MathF.Round(own.Reach / own.Speed * SimConstants.TickRate));
                e.ChargeHit.Clear();
                e.ChargeX = float.NaN;
                return;
            }
            BossRests(e, own);
            // Who is in the air as it passes is not hit: it can be jumped.
            for (int i = _players.Count - 1; i >= 0; i--)
            {
                var p = _players[i];
                if (!p.Dead && p.Move.Grounded && DistanceSq(e, p) <= own.Reach * own.Reach) DamagePlayer(p, own.Damage, e.Def.Index);
            }
            _struck.Clear();
            foreach (var c in Constructs.All)
                if (ConstructSurfaceDistance(c, e.X, e.Z, out _, out _) <= own.Reach) _struck.Add(c);
            foreach (var c in _struck) DamageConstruct(c, own.StructureDamage);
        }

        private void BossRests(Enemy e, BossAttackDef own)
        {
            e.ChargeTicks = 0;
            e.BossRestTick = Tick + SimConstants.SecondsToTicks(own.RestSeconds);
            // Its path is from before it ran.
            e.Path.Clear();
            e.Waypoint = 0;
            e.RepathTick = Tick;
        }

        private void StepCharge(Enemy e, BossAttackDef own, float dt)
        {
            float step = own.Speed * dt, fx = -MathF.Sin(e.Yaw), fz = -MathF.Cos(e.Yaw);
            // Something held it last tick (a house, a cliff): that is the end of it.
            bool held = !float.IsNaN(e.ChargeX) && (e.X - e.ChargeX) * fx + (e.Z - e.ChargeZ) * fz < step * 0.4f;
            float nx = e.X + fx * step, nz = e.Z + fz * step;
            var built = Constructs.Ahead(e.X, e.Z, fx, fz, e.Radius + ChargeShoulder + step);
            if (built != null) DamageConstruct(built, own.StructureDamage);
            bool stands = built != null && Constructs.At(built.Tx, built.Tz) == built;
            if (held || stands || Map.IsNavBlocked((int)MathF.Floor(nx / SimConstants.TileSize), (int)MathF.Floor(nz / SimConstants.TileSize)))
            {
                BossRests(e, own);
                return;
            }
            e.ChargeX = e.X; e.ChargeZ = e.Z;
            e.X = nx; e.Z = nz;
            float reach = e.Radius + _move.Radius + 0.35f;
            for (int i = _players.Count - 1; i >= 0; i--)
            {
                var p = _players[i];
                if (p.Dead || e.ChargeHit.Contains(p.Id) || DistanceSq(e, p) > reach * reach) continue;
                e.ChargeHit.Add(p.Id);
                DamagePlayer(p, own.Damage, e.Def.Index);
            }
            if (--e.ChargeTicks <= 0) BossRests(e, own);
        }
    }
}
