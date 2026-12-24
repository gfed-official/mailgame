using System;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim
{
    /// <summary>
    /// Doc 05 §2's enemy traits beyond the melee raider: its target priority (a carrier, else the
    /// nearest construct of the next class it names within aggroRange) and the ranged trait of the
    /// Archer — it shoots from attackRange, keeps keepDistance from a carrier and backs off from one
    /// coming nearer (design choice 128).
    /// </summary>
    public sealed partial class SimWorld
    {
        /// <summary>Ranged: this long backing off from a carrier who keeps coming, then it stands and shoots once.</summary>
        private static readonly uint BackOffTicks = SimConstants.SecondsToTicks(2.0);

        /// <summary>
        /// The first class of its targetPriority with one in its aggroRange: a carrier (the nearest
        /// valid one) or a construct (the nearest standing one of that class).
        /// </summary>
        private void AcquireByPriority(Enemy e, out Player? player, out Construct? built, out bool postOffice)
        {
            player = null;
            built = null;
            postOffice = false;
            // What it already goes for it keeps while within its leash, as it does a carrier: the pathing fuzz
            // found a Tank whose way round to a wall led out of its aggroRange, which then went for the Post
            // Office, came back within range and turned for the wall again, every half second for good.
            var going = GoalOf(e);
            float leash = e.Def.AggroRange * _combat.LeashMult;
            if (e.Def.Siege)
            {
                // Doc 05 §2 Giant: the carrier who hurt it from close by is its target while that lasts, and no other.
                var provoker = GetPlayer(e.ProvokedBy);
                if (provoker != null && Provoked(e, provoker)) { player = provoker; return; }
            }
            foreach (var target in e.Def.TargetPriority)
            {
                if (target == EnemyTarget.Player)
                {
                    if (e.Def.Siege) continue;
                    player = Acquire(e);
                    if (player != null) return;
                    continue;
                }
                if (target == EnemyTarget.PostOffice)
                {
                    postOffice = PostOfficeStands && PostOfficeDistance3D(e.X, e.Z, out _, out _) <= (e.GoalPostOffice ? leash : e.Def.AggroRange);
                    if (postOffice) return;
                    continue;
                }
                float best = e.Def.AggroRange;
                foreach (var c in Constructs.OfClass(target))
                {
                    if (c != going)
                    {
                        // Its body is within half a tile of its middle, so one whose middle is farther than that past
                        // the best so far cannot be nearer: passed over without measuring it (the same choice, cheaper).
                        float cdx = c.CentreX - e.X, cdz = c.CentreZ - e.Z, reach = best + c.Def.Radius + SimConstants.TileSize * 0.5f + 0.01f;
                        if (cdx * cdx + cdz * cdz > reach * reach) continue;
                    }
                    float d = ConstructSurfaceDistance(c, e.X, e.Z, out _, out _);
                    if (c == going && d <= leash) { best = d; built = c; continue; }
                    if (d > best || (built == going && built != null)) continue;
                    best = d;
                    built = c;
                }
                if (built != null) return;
            }
        }

        /// <summary>The construct a raider goes for, if it still stands.</summary>
        private Construct? GoalOf(Enemy e)
        {
            if (e.GoalTx < 0) return null;
            var built = Constructs.At(e.GoalTx, e.GoalTz);
            if (built == null || built.Tx != e.GoalTx || built.Tz != e.GoalTz) { e.GoalTx = -1; return null; }
            return built;
        }

        /// <summary>
        /// Who or what a raider of the traits goes for this tick: the carrier it is after while it
        /// still may be, else the construct it went for; every repath its targetPriority is asked
        /// again and a fresh path laid. False with nothing to go for (it has walked to its line).
        /// </summary>
        private bool ChooseTarget(Enemy e, float dt, out Player? target, out Construct? built)
        {
            target = GetPlayer(e.Target);
            if (target != null && e.Def.Siege)
            {
                if (!Provoked(e, target)) target = null;
            }
            else if (target != null)
            {
                if (DistanceSq(e, target) <= e.Def.AggroRange * e.Def.AggroRange) { e.SeenX = e.X; e.SeenZ = e.Z; }
                if (!ValidTarget(e, target, e.Def.AggroRange * _combat.LeashMult, e.SeenX, e.SeenZ)) target = null;
            }
            built = target == null ? GoalOf(e) : null;
            bool postOffice = target == null && built == null && e.GoalPostOffice && PostOfficeStands;
            if ((target == null && built == null && !postOffice) || Tick >= e.RepathTick)
            {
                AcquireByPriority(e, out var player, out var goal, out postOffice);
                if (player != null && player != target) { e.SeenX = e.X; e.SeenZ = e.Z; }
                target = player;
                built = player == null ? goal : null;
                e.Target = target?.Id ?? EntityId.None;
                e.GoalTx = built?.Tx ?? -1;
                e.GoalTz = built?.Tz ?? 0;
                e.GoalPostOffice = postOffice;
                e.RepathTick = Tick + RepathTicks;
                e.Path.Clear();
                e.Waypoint = 0;
                float px, pz;
                if (target != null) { px = target.Move.X; pz = target.Move.Z; }
                else if (built != null) { px = built.CentreX; pz = built.CentreZ; }
                else if (postOffice) PostOfficeGoal(e.X, e.Z, out px, out pz);
                else HoldSpot(e, out px, out pz);
                FindPath(e, px, pz);
            }
            if (target != null || built != null || postOffice) return true;
            e.BackingSince = 0;
            Hold(e, dt);
            return false;
        }

        /// <summary>Where its target is and how far: a carrier's feet, the nearest point of a construct's body, or of the Post Office's walls.</summary>
        private void TargetPoint(Enemy e, Player? target, Construct? built, out float gx, out float gz, out float dist)
        {
            if (target == null && built == null)
            {
                dist = PostOfficeDistance3D(e.X, e.Z, out gx, out gz);
                return;
            }
            if (target != null)
            {
                gx = target.Move.X; gz = target.Move.Z;
                float dx = gx - e.X, dz = gz - e.Z;
                float dy = Map.Relief != null ? target.Move.Y - Map.HeightAt(e.X, e.Z) : 0f;
                dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                return;
            }
            dist = ConstructSurfaceDistance(built!, e.X, e.Z, out gx, out gz);
        }

        /// <summary>One tick of a ranged raider that is not winding up or fleeing.</summary>
        private void StepRanged(Enemy e, float dt)
        {
            if (!ChooseTarget(e, dt, out var target, out var built)) return;
            TargetPoint(e, target, built!, out float gx, out float gz, out float dist);

            // A carrier nearer than keepDistance: it backs off, and only shoots when that has not shaken them off.
            if (target != null && dist < e.Def.KeepDistance)
            {
                if (e.BackingSince == 0) e.BackingSince = Tick;
                if (Tick - e.BackingSince < BackOffTicks)
                {
                    BackOff(e, gx, gz, e.Speed * dt);
                    return;
                }
            }
            else e.BackingSince = 0;

            Face(e, gx, gz);
            float reach = e.Def.AttackRange + e.Radius;
            if (dist <= reach)
            {
                if (Tick < e.NextAttackTick) return;
                e.NextAttackTick = Tick + SimConstants.SecondsToTicks(e.Def.AttackRate);
                StartWindup(e, _combat.WindupTicks, EnemyWindupKind.Ranged, reach, built?.Tx ?? -1, built?.Tz ?? 0);
                // Cornered or not, after this shot it backs off again.
                e.BackingSince = 0;
                return;
            }
            if (StrikeWhatBlocks(e, gx, gz)) return;
            Walk(e, gx, gz, e.Speed * dt);
        }

        private static void Face(Enemy e, float x, float z)
        {
            float dx = x - e.X, dz = z - e.Z;
            if (dx * dx + dz * dz > 1e-6f) e.Yaw = MathF.Atan2(-dx, -dz);
        }

        /// <summary>A step straight away from a point, or as near straight as the ground allows; it keeps facing the point.</summary>
        private void BackOff(Enemy e, float fromX, float fromZ, float step)
        {
            float dx = e.X - fromX, dz = e.Z - fromZ;
            float len = MathF.Sqrt(dx * dx + dz * dz);
            if (len < 1e-3f) { dx = MathF.Sin(e.Yaw); dz = MathF.Cos(e.Yaw); len = 1f; }
            dx /= len; dz /= len;
            const float tile = SimConstants.TileSize;
            foreach (float turn in BackOffTurns)
            {
                float c = MathF.Cos(turn), s = MathF.Sin(turn);
                float ax = dx * c - dz * s, az = dx * s + dz * c;
                float ahead = e.Radius + step + 0.2f;
                float nx = e.X + ax * ahead, nz = e.Z + az * ahead;
                int tx = (int)MathF.Floor(nx / tile), tz = (int)MathF.Floor(nz / tile);
                if (!Map.InBounds(tx, tz) || Constructs.NavBlocked(tx, tz) || Constructs.Blocks(tx, tz)) continue;
                if (Map.Relief != null && (Map.IsCliff(tx, tz) || (Map.HasTerrainBlocks && !TilePathfinder.TerrainLineClear(Map, e.X, e.Z, nx, nz)))) continue;
                e.X += ax * step;
                e.Z += az * step;
                break;
            }
            Face(e, fromX, fromZ);
        }

        private static readonly float[] BackOffTurns = { 0f, 0.6f, -0.6f, 1.2f, -1.2f, MathF.PI / 2f, -MathF.PI / 2f };

        /// <summary>
        /// The ranged raider's windup is over: looses a simulated arrow flying straight at
        /// enemyArrowSpeed along the direction to its target at release. Players can sidestep the
        /// flight or take cover behind a wall.
        /// </summary>
        private void Loose(Enemy e)
        {
            bool hasRelief = Map.Relief != null;
            if (e.StrikeTx >= 0)
            {
                var built = Constructs.At(e.StrikeTx, e.StrikeTz);
                int strikeTx = e.StrikeTx, strikeTz = e.StrikeTz;
                e.StrikeTx = -1;
                if (built == null) return;
                float d = Constructs.Distance(built, e.X, e.Z, out float nx, out float nz);
                float maxRange = e.Def.AttackRange + e.Radius + built.Def.Radius + ConstructWindupSlack;
                if (!hasRelief)
                {
                    if (d > maxRange) return;
                }
                else
                {
                    if (ConstructSurfaceDistance(built, e.X, e.Z, out _, out _) > e.Def.AttackRange + e.Radius + ConstructWindupSlack) return;
                }
                Face(e, nx, nz);
                float startY = hasRelief ? Map.HeightAt(e.X, e.Z) + TerrainCombat.ShotMuzzleHeight : 0f;
                float targetY = hasRelief
                    ? ConstructHeight.ConstructBaseY(Map, built) + MathF.Min(TerrainCombat.ShotMuzzleHeight, built.Def.Height * 0.5f)
                    : 0f;
                float slopeY = hasRelief && d > 1e-4f ? (targetY - startY) / d : 0f;
                LaunchArrow(e, nx - e.X, nz - e.Z, d, maxRange, strikeTx, strikeTz, aimedAtConstruct: true, startY, slopeY);
                return;
            }
            var target = GetPlayer(e.Target);
            if (target == null || target.Dead) return;
            float dx = target.Move.X - e.X, dz = target.Move.Z - e.Z;
            float horizSq = dx * dx + dz * dz;
            float dy = hasRelief ? target.Move.Y - Map.HeightAt(e.X, e.Z) : 0f;
            float dist = MathF.Sqrt(horizSq + dy * dy);
            float reach = e.Def.AttackRange + e.Radius;
            if (dist > reach) return;
            Face(e, target.Move.X, target.Move.Z);
            float horiz = MathF.Sqrt(horizSq);
            float pStartY = hasRelief ? Map.HeightAt(e.X, e.Z) + TerrainCombat.ShotMuzzleHeight : 0f;
            float pTargetY = hasRelief ? target.Move.Y + TerrainCombat.ShotMuzzleHeight : 0f;
            float pSlopeY = hasRelief && horiz > 1e-4f ? (pTargetY - pStartY) / horiz : 0f;
            LaunchArrow(e, dx, dz, horiz, reach, -1, 0, aimedAtConstruct: false, pStartY, pSlopeY);
        }

        private void LaunchArrow(Enemy e, float dx, float dz, float targetDist, float maxRange, int targetTx, int targetTz,
            bool aimedAtConstruct, float startY = 0f, float slopeY = 0f)
        {
            float len = MathF.Sqrt(dx * dx + dz * dz);
            float dirX = len > 1e-4f ? dx / len : -MathF.Sin(e.Yaw);
            float dirZ = len > 1e-4f ? dz / len : -MathF.Cos(e.Yaw);
            TraceArrowRay(e.X, e.Z, dirX, dirZ, maxRange, targetTx, targetTz, startY, slopeY,
                out float endX, out float endZ, out bool hitConstruct, out float rayDist);
            bool atConstruct = aimedAtConstruct || (hitConstruct && rayDist <= targetDist + 0.5f);
            _enemyArrows.Add(new EnemyArrow
            {
                X = e.X,
                Z = e.Z,
                DirX = dirX,
                DirZ = dirZ,
                Damage = e.Damage,
                MaxRange = maxRange,
                EnemyKind = e.Def.Index,
                TargetTx = targetTx,
                TargetTz = targetTz,
                StartY = startY,
                SlopeY = slopeY,
            });
            Events.Add(new EnemyShotEvent
            {
                Kind = EnemyShotKind.Arrow,
                FromX = e.X,
                FromZ = e.Z,
                ToX = endX,
                ToZ = endZ,
                AtConstruct = atConstruct,
            });
        }

        private const float ArrowSubStep = 0.25f;

        /// <summary>Traces where an arrow ray stops against static map geometry, rising terrain, walls/gates, or its targeted construct.</summary>
        private void TraceArrowRay(float x0, float z0, float dirX, float dirZ, float maxRange, int targetTx, int targetTz,
            float startY, float slopeY, out float endX, out float endZ, out bool hitConstruct, out float travelled)
        {
            const float tile = SimConstants.TileSize;
            bool hasRelief = Map.Relief != null;
            float x = x0, z = z0;
            travelled = 0f;
            hitConstruct = false;
            while (travelled < maxRange)
            {
                float step = MathF.Min(ArrowSubStep, maxRange - travelled);
                float nx = x + dirX * step, nz = z + dirZ * step;
                if (Map.IsSolid((int)MathF.Floor(nx / tile), (int)MathF.Floor(nz / tile)))
                {
                    endX = x; endZ = z;
                    return;
                }
                float nextTravelled = travelled + step;
                float arrowY = hasRelief ? startY + slopeY * nextTravelled : 0f;
                if (hasRelief)
                {
                    float hNext = Map.HeightAt(nx, nz);
                    if (hNext >= arrowY)
                    {
                        float prevClear = (startY + slopeY * travelled) - Map.HeightAt(x, z);
                        float nextClear = arrowY - hNext;
                        float denom = prevClear - nextClear;
                        float frac = denom > 1e-5f ? Math.Clamp(prevClear / denom, 0f, 1f) : 0f;
                        endX = x + (nx - x) * frac;
                        endZ = z + (nz - z) * frac;
                        travelled += step * frac;
                        return;
                    }
                }
                x = nx; z = nz;
                travelled = nextTravelled;
                if (HitArrowConstruct(x, z, arrowY, targetTx, targetTz) != null)
                {
                    hitConstruct = true;
                    endX = x; endZ = z;
                    return;
                }
            }
            endX = x; endZ = z;
        }

        private Construct? HitArrowConstruct(float x, float z, float arrowY, int targetTx, int targetTz)
        {
            if (Constructs.All.Count == 0) return null;
            const float tile = SimConstants.TileSize;
            bool hasRelief = Map.Relief != null;
            float pad = EnemyArrowHitRadius + 0.5f;
            int minTx = (int)MathF.Floor((x - pad) / tile), maxTx = (int)MathF.Floor((x + pad) / tile);
            int minTz = (int)MathF.Floor((z - pad) / tile), maxTz = (int)MathF.Floor((z + pad) / tile);
            for (int tz = minTz; tz <= maxTz; tz++)
                for (int tx = minTx; tx <= maxTx; tx++)
                {
                    var c = Constructs.At(tx, tz);
                    if (c == null) continue;
                    bool blocks = c.Def.Joins || (targetTx >= 0 && c.Tx == targetTx && c.Tz == targetTz);
                    if (!blocks) continue;
                    if (Constructs.Distance(c, x, z, out _, out _) > c.Def.Radius + EnemyArrowHitRadius) continue;
                    if (hasRelief)
                    {
                        float baseY = ConstructHeight.ConstructBaseY(Map, c);
                        if (arrowY < baseY || arrowY > baseY + c.Def.Height) continue;
                    }
                    return c;
                }
            return null;
        }

        private void StepEnemyArrows()
        {
            if (_enemyArrows.Count == 0) return;
            const float tile = SimConstants.TileSize;
            bool hasRelief = Map.Relief != null;
            float playerHitR = _move.Radius + EnemyArrowHitRadius;
            float playerHitRSq = playerHitR * playerHitR;
            for (int i = _enemyArrows.Count - 1; i >= 0; i--)
            {
                var a = _enemyArrows[i];
                float left = _combat.ArrowStep;
                bool done = false;
                while (left > 0f && !done)
                {
                    float step = MathF.Min(left, MathF.Min(ArrowSubStep, MathF.Max(0f, a.MaxRange - a.Travelled)));
                    if (step <= 1e-5f) { done = true; break; }
                    left -= step;
                    float nx = a.X + a.DirX * step, nz = a.Z + a.DirZ * step;
                    if (Map.IsSolid((int)MathF.Floor(nx / tile), (int)MathF.Floor(nz / tile))) { done = true; break; }
                    float nextTravelled = a.Travelled + step;
                    float arrowY = hasRelief ? a.StartY + a.SlopeY * nextTravelled : 0f;
                    if (hasRelief && Map.HeightAt(nx, nz) >= arrowY) { done = true; break; }
                    a.X = nx; a.Z = nz;
                    a.Travelled = nextTravelled;
                    if (HitArrowConstruct(nx, nz, arrowY, a.TargetTx, a.TargetTz) is { } built)
                    {
                        DamageConstruct(built, a.Damage);
                        done = true;
                        break;
                    }
                    foreach (var p in _players)
                    {
                        if (p.Dead || p.Away || Protected(p)) continue;
                        float dx = p.Move.X - nx, dz = p.Move.Z - nz;
                        if (dx * dx + dz * dz > playerHitRSq) continue;
                        if (hasRelief && !TerrainCombat.OverlapsSpan(arrowY, p.Move.Y, p.Move.Y + TerrainCombat.PlayerBodyHeight)) continue;
                        DamagePlayer(p, a.Damage, a.EnemyKind);
                        done = true;
                        break;
                    }
                    if (a.Travelled >= a.MaxRange) done = true;
                }
                if (done) _enemyArrows.RemoveAt(i);
            }
        }
    }
}
