using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Sim
{
    /// <summary>
    /// Data-driven shop weapons (doc 05 §1.2 &amp; §8.1, ML-52): Letter Opener (fast narrow melee),
    /// Stamp Shooter (rapid hitscan), Bulk Mailer (deterministic spread volley), and Boomerang Parcel
    /// (piercing returning projectile). Zero heap allocations on steady-state ticks.
    /// </summary>
    public sealed partial class SimWorld
    {
        private readonly struct RayHit
        {
            public readonly float T;
            public readonly Enemy? Enemy;
            public readonly Player? Player;

            public RayHit(float t, Enemy? enemy, Player? player)
            {
                T = t;
                Enemy = enemy;
                Player = player;
            }
        }

        private const float BoomerangHitRadius = 0.45f;
        private const float BoomerangCatchRadius = 0.75f;
        private const int MaxBoomerangPool = 16;

        private readonly List<Boomerang> _boomerangs = new List<Boomerang>(8);
        private readonly Stack<Boomerang> _boomerangPool = new Stack<Boomerang>(8);
        private readonly RayHit[] _rayHits = new RayHit[16];
        private uint _nextBoomerangId;

        /// <summary>Active thrown boomerangs currently in flight.</summary>
        public IReadOnlyList<Boomerang> Boomerangs => _boomerangs;

        /// <summary>The data-driven weapon tool currently in the carrier's hand, or null.</summary>
        public ItemDef? HeldWeapon(Player p) => WeaponRules.Held(Content, p.Hotbar, p.HeldSlot);

        /// <summary>True while <paramref name="player"/> already has a thrown boomerang in flight.</summary>
        public bool HasActiveBoomerang(EntityId player)
        {
            for (int i = 0; i < _boomerangs.Count; i++)
                if (_boomerangs[i].Owner == player) return true;
            return false;
        }

        private void UseWeapon(Player p, ItemDef item)
        {
            var w = item.Weapon!;
            int idx = w.WeaponIndex;
            if (Tick < p.WeaponReadyTicks[idx]) return;
            if (w.Kind == WeaponKind.Boomerang && HasActiveBoomerang(p.Id)) return;

            int loaded = 0;
            if (w.Ammo != null)
            {
                loaded = p.WeaponLoaded[idx];
                if (loaded == 0)
                {
                    if (SlingRules.Ammo(w.Ammo, p.Hotbar, p.Inventory, p.ActiveBackpack) == 0) return;
                    TakeMaterials(p, w.Ammo, 1);
                    CommitContainer(p.Inventory.Id);
                    if (p.HasBackpack) CommitContainer(p.Backpack.Id);
                    CommitContainer(p.Hotbar.Id);
                    loaded = WeaponRules.ShotsPerAmmo(w.ShotsPerAmmo, StatFor(p, Stat.AmmoEfficiency, 1f));
                }
                loaded--;
                p.WeaponLoaded[idx] = loaded;
            }

            uint cooldownTicks = WeaponRules.CooldownTicks(w.Cooldown, StatFor(p, Stat.WeaponFireRate, 1f));
            p.WeaponReadyTicks[idx] = Tick + cooldownTicks;

            switch (w.Kind)
            {
                case WeaponKind.Melee:
                    UseMeleeWeapon(p, item, w, cooldownTicks);
                    break;
                case WeaponKind.Hitscan:
                case WeaponKind.Spread:
                    FireRayWeapon(p, item, w, loaded, cooldownTicks);
                    break;
                case WeaponKind.Boomerang:
                    ThrowBoomerang(p, item, w, cooldownTicks);
                    break;
            }
        }

        private void UseMeleeWeapon(Player p, ItemDef item, WeaponDef w, uint cooldownTicks)
        {
            bool ffa = RunModes.IsFfa(Run.Mode);
            float yaw = PlayerInput.YawToRadians(p.Move.Yaw);
            float fx = -MathF.Sin(yaw), fz = -MathF.Cos(yaw);
            float halfArc = w.HalfArcRadians;
            float damage = StatFor(p, Stat.MeleeDamage, w.Damage);
            int hits = 0;

            for (int i = _enemies.Count - 1; i >= 0; i--)
            {
                if (i >= _enemies.Count) continue;
                var e = _enemies[i];
                // Doc 05 §2 Balloon: melee weapons cannot hit airborne enemies.
                if (e.Def.Airborne) continue;
                Rewound(e, out float ex, out float ez);
                float dx = ex - p.Move.X, dz = ez - p.Move.Z, body = e.Radius + MeleeHitSlack;
                float dist = MathF.Sqrt(dx * dx + dz * dz);
                if (dist > w.Range + body) continue;
                if (dist > body)
                {
                    float angle = MathF.Acos(Math.Clamp((dx * fx + dz * fz) / dist, -1f, 1f));
                    if (angle > halfArc + MathF.Asin(body / dist)) continue;
                }
                hits++;
                DamageEnemy(e, damage, p);
            }

            if (ffa)
            {
                float ffaDamage = WeaponRules.ClampFfaPerHitDamage(
                    StatFor(p, Stat.MeleeDamage, w.FfaDamage),
                    cooldownTicks,
                    pellets: 1,
                    playerHp: _combat.PlayerHp,
                    minKoSeconds: _combat.FfaMinKoSeconds);
                float body = _move.Radius + MeleeHitSlack;
                var phaseBefore = Run.Phase;
                for (int i = _players.Count - 1; i >= 0; i--)
                {
                    var target = _players[i];
                    if (ReferenceEquals(target, p) || target.Dead || target.Away || Protected(target)) continue;
                    float dx = target.Move.X - p.Move.X, dz = target.Move.Z - p.Move.Z;
                    float dist = MathF.Sqrt(dx * dx + dz * dz);
                    if (dist > w.Range + body) continue;
                    if (dist > body)
                    {
                        float angle = MathF.Acos(Math.Clamp((dx * fx + dz * fz) / dist, -1f, 1f));
                        if (angle > halfArc + MathF.Asin(body / dist)) continue;
                    }
                    hits++;
                    DamagePlayer(target, ffaDamage, attacker: p);
                    if (Run.Phase != phaseBefore) break;
                }
            }

            Events.Add(new WeaponFiredEvent
            {
                Player = p.Id,
                Item = item.Index,
                FromX = p.Move.X,
                FromZ = p.Move.Z,
                Yaw = p.Move.Yaw,
                Loaded = 0,
                Hits = (byte)Math.Min(hits, byte.MaxValue),
            });
        }

        private void FireRayWeapon(Player p, ItemDef item, WeaponDef w, int loaded, uint cooldownTicks)
        {
            bool ffa = RunModes.IsFfa(Run.Mode);
            float baseYaw = PlayerInput.YawToRadians(p.Move.Yaw);
            int pellets = w.Kind == WeaponKind.Spread
                ? WeaponRules.Pellets(w, StatFor(p, Stat.SpreadPellets, 0f))
                : 1;
            int maxTargets = Math.Min(_rayHits.Length, WeaponRules.MaxTargets(w, StatFor(p, Stat.WeaponPierce, 0f)));
            float enemyDamage = w.Damage;
            float ffaDamage = ffa
                ? WeaponRules.ClampFfaPerHitDamage(w.FfaDamage, cooldownTicks, pellets, _combat.PlayerHp, _combat.FfaMinKoSeconds)
                : 0f;
            var phaseBefore = Run.Phase;
            int totalHits = 0;

            var ev = new WeaponFiredEvent
            {
                Player = p.Id,
                Item = item.Index,
                FromX = p.Move.X,
                FromZ = p.Move.Z,
                Yaw = p.Move.Yaw,
                Loaded = (byte)Math.Min(loaded, byte.MaxValue),
            };

            bool phaseChanged = false;
            for (int k = 0; k < pellets; k++)
            {
                float rayYaw = WeaponRules.SpreadRayAngle(baseYaw, k, pellets, w.SpreadDegrees);
                float fx = -MathF.Sin(rayYaw), fz = -MathF.Cos(rayYaw);
                int hitCount = phaseChanged ? 0 : CastRayHits(p, fx, fz, w.Range, maxTargets, ffa);
                float reach = w.Range;
                var hitKind = SlingHit.None;
                if (hitCount > 0)
                {
                    reach = _rayHits[hitCount - 1].T;
                    for (int h = 0; h < hitCount; h++)
                    {
                        var rh = _rayHits[h];
                        if (rh.Enemy != null)
                        {
                            if (rh.Enemy.Def.Airborne) hitKind = SlingHit.Air;
                            else if (hitKind == SlingHit.None) hitKind = SlingHit.Ground;
                            totalHits++;
                            DamageEnemy(rh.Enemy, enemyDamage, p);
                        }
                        else if (rh.Player != null)
                        {
                            if (hitKind == SlingHit.None) hitKind = SlingHit.Ground;
                            totalHits++;
                            DamagePlayer(rh.Player, ffaDamage, attacker: p);
                            if (Run.Phase != phaseBefore) { phaseChanged = true; break; }
                        }
                    }
                }
                ev.Rays.Add(new WeaponRay
                {
                    ToX = p.Move.X + fx * reach,
                    ToZ = p.Move.Z + fz * reach,
                    Hit = hitKind,
                });
            }

            ev.Hits = (byte)Math.Min(totalHits, byte.MaxValue);
            Events.Add(ev);
        }

        /// <summary>
        /// Collects up to <paramref name="maxTargets"/> closest bodies along the ray into
        /// <see cref="_rayHits"/> sorted by ascending distance along the ray; 0 bytes allocated.
        /// </summary>
        private int CastRayHits(Player p, float fx, float fz, float range, int maxTargets, bool ffa)
        {
            int count = 0;
            for (int i = 0; i < _enemies.Count; i++)
            {
                var e = _enemies[i];
                if (e.Hp <= 0f) continue;
                Rewound(e, out float ex, out float ez);
                float t = SlingRules.Along(p.Move.X, p.Move.Z, fx, fz, range, ex, ez, e.Radius);
                if (t >= 0f) InsertRayHit(ref count, maxTargets, new RayHit(t, e, null));
            }
            if (ffa)
            {
                for (int i = 0; i < _players.Count; i++)
                {
                    var target = _players[i];
                    if (ReferenceEquals(target, p) || target.Dead || target.Away || Protected(target)) continue;
                    float t = SlingRules.Along(p.Move.X, p.Move.Z, fx, fz, range, target.Move.X, target.Move.Z, _move.Radius);
                    if (t >= 0f) InsertRayHit(ref count, maxTargets, new RayHit(t, null, target));
                }
            }
            return count;
        }

        private void InsertRayHit(ref int count, int maxTargets, in RayHit candidate)
        {
            if (count == maxTargets && candidate.T >= _rayHits[count - 1].T) return;
            int pos = count < maxTargets ? count++ : count - 1;
            while (pos > 0 && candidate.T < _rayHits[pos - 1].T)
            {
                _rayHits[pos] = _rayHits[pos - 1];
                pos--;
            }
            _rayHits[pos] = candidate;
        }

        private void ThrowBoomerang(Player p, ItemDef item, WeaponDef w, uint cooldownTicks)
        {
            bool ffa = RunModes.IsFfa(Run.Mode);
            float yaw = PlayerInput.YawToRadians(p.Move.Yaw);
            float fx = -MathF.Sin(yaw), fz = -MathF.Cos(yaw);
            const float tile = SimConstants.TileSize;
            float startX = p.Move.X + fx * 0.35f, startZ = p.Move.Z + fz * 0.35f;
            int stx = (int)MathF.Floor(startX / tile);
            int stz = (int)MathF.Floor(startZ / tile);
            bool blockedAtStart = Map.IsSolid(stx, stz) || Constructs.Blocks(stx, stz);
            if (blockedAtStart)
            {
                startX = p.Move.X;
                startZ = p.Move.Z;
            }

            var b = _boomerangPool.Count > 0 ? _boomerangPool.Pop() : new Boomerang();
            b.Id = ++_nextBoomerangId;
            b.Owner = p.Id;
            b.Item = item;
            b.X = startX;
            b.Z = startZ;
            b.DirX = fx;
            b.DirZ = fz;
            b.ReturnX = p.Move.X;
            b.ReturnZ = p.Move.Z;
            b.Travelled = 0f;
            b.Range = w.Range;
            b.Speed = w.Speed;
            b.Damage = ffa
                ? WeaponRules.ClampFfaPerHitDamage(w.FfaDamage, cooldownTicks, pellets: 1, playerHp: _combat.PlayerHp, minKoSeconds: _combat.FfaMinKoSeconds)
                : w.Damage;
            b.MaxHits = Math.Min(Boomerang.MaxRecordedHits, WeaponRules.MaxTargets(w, StatFor(p, Stat.WeaponPierce, 0f)));
            b.Returning = blockedAtStart;
            b.TicksAlive = 0;
            b.MaxFlightTicks = Math.Max(150u, SimConstants.SecondsToTicks(w.Range / MathF.Max(1f, w.Speed) * 4.0));
            b.HitCount = 0;
            _boomerangs.Add(b);

            Events.Add(new BoomerangEvent
            {
                BoomerangId = b.Id,
                Owner = p.Id,
                Item = item.Index,
                Stage = BoomerangStage.Thrown,
                X = b.X,
                Z = b.Z,
                Yaw = p.Move.Yaw,
            });
            if (blockedAtStart)
            {
                Events.Add(new BoomerangEvent
                {
                    BoomerangId = b.Id,
                    Owner = p.Id,
                    Item = item.Index,
                    Stage = BoomerangStage.Return,
                    X = b.X,
                    Z = b.Z,
                    Yaw = p.Move.Yaw,
                });
            }
        }

        private void StepBoomerangs()
        {
            if (_boomerangs.Count == 0) return;
            const float tile = SimConstants.TileSize;
            for (int i = _boomerangs.Count - 1; i >= 0; i--)
            {
                // A knockout that ends an FFA match clears boomerangs mid-step.
                if (i >= _boomerangs.Count) { i = _boomerangs.Count; continue; }
                var b = _boomerangs[i];
                b.TicksAlive++;
                float left = b.Speed * SimConstants.TickDt;
                bool gone = false;

                if (!b.Returning)
                {
                    while (left > 0f && !b.Returning)
                    {
                        float step = MathF.Min(left, 0.4f);
                        left -= step;
                        float nx = b.X + b.DirX * step, nz = b.Z + b.DirZ * step;
                        int tx = (int)MathF.Floor(nx / tile), tz = (int)MathF.Floor(nz / tile);
                        // Stop the outward leg on solid tiles or solid constructs (never deals construct damage).
                        if (Map.IsSolid(tx, tz) || Constructs.Blocks(tx, tz))
                        {
                            b.Returning = true;
                            Events.Add(new BoomerangEvent
                            {
                                BoomerangId = b.Id,
                                Owner = b.Owner,
                                Item = b.Item.Index,
                                Stage = BoomerangStage.Return,
                                X = b.X,
                                Z = b.Z,
                            });
                            break;
                        }
                        b.X = nx;
                        b.Z = nz;
                        b.Travelled += step;
                        if (CheckBoomerangHits(b)) return;
                        if (b.Travelled >= b.Range)
                        {
                            b.Returning = true;
                            Events.Add(new BoomerangEvent
                            {
                                BoomerangId = b.Id,
                                Owner = b.Owner,
                                Item = b.Item.Index,
                                Stage = BoomerangStage.Return,
                                X = b.X,
                                Z = b.Z,
                            });
                            break;
                        }
                    }
                }
                else
                {
                    var owner = GetPlayer(b.Owner);
                    if (owner != null && !owner.Dead && !owner.Away)
                    {
                        b.ReturnX = owner.Move.X;
                        b.ReturnZ = owner.Move.Z;
                    }
                    while (left > 0f && !gone)
                    {
                        float dx = b.ReturnX - b.X, dz = b.ReturnZ - b.Z;
                        float dist = MathF.Sqrt(dx * dx + dz * dz);
                        if (dist <= BoomerangCatchRadius)
                        {
                            gone = true;
                            break;
                        }
                        float step = MathF.Min(left, MathF.Min(0.4f, dist));
                        left -= step;
                        b.X += dx / dist * step;
                        b.Z += dz / dist * step;
                        if (CheckBoomerangHits(b)) return;
                        float rdx = b.ReturnX - b.X, rdz = b.ReturnZ - b.Z;
                        if (rdx * rdx + rdz * rdz <= BoomerangCatchRadius * BoomerangCatchRadius)
                        {
                            gone = true;
                            break;
                        }
                    }
                }

                if (!gone && b.TicksAlive >= b.MaxFlightTicks) gone = true;
                if (!gone) continue;

                Events.Add(new BoomerangEvent
                {
                    BoomerangId = b.Id,
                    Owner = b.Owner,
                    Item = b.Item.Index,
                    Stage = BoomerangStage.Gone,
                    X = b.X,
                    Z = b.Z,
                });
                ReleaseBoomerangAt(i);
            }
        }

        /// <summary>
        /// Checks enemy and FFA rival intersections for <paramref name="b"/> (once per throw per target).
        /// Returns true if an FFA knockout ended the match and cleared combat state mid-step.
        /// </summary>
        private bool CheckBoomerangHits(Boomerang b)
        {
            if (b.HitCount >= b.MaxHits) return false;
            var owner = GetPlayer(b.Owner);

            for (int i = _enemies.Count - 1; i >= 0; i--)
            {
                if (b.HitCount >= b.MaxHits) break;
                if (i >= _enemies.Count) continue;
                var e = _enemies[i];
                if (e.Hp <= 0f || b.HasHit(e.Id)) continue;
                float dx = e.X - b.X, dz = e.Z - b.Z;
                float reach = e.Radius + BoomerangHitRadius;
                if (dx * dx + dz * dz > reach * reach) continue;
                b.RecordHit(e.Id);
                Events.Add(new BoomerangEvent
                {
                    BoomerangId = b.Id,
                    Owner = b.Owner,
                    Item = b.Item.Index,
                    Stage = BoomerangStage.Hit,
                    X = e.X,
                    Z = e.Z,
                    Hit = e.Def.Airborne ? SlingHit.Air : SlingHit.Ground,
                });
                DamageEnemy(e, b.Damage, owner);
            }

            if (RunModes.IsFfa(Run.Mode) && b.HitCount < b.MaxHits)
            {
                float reach = _move.Radius + BoomerangHitRadius;
                float reachSq = reach * reach;
                var phaseBefore = Run.Phase;
                for (int i = _players.Count - 1; i >= 0; i--)
                {
                    if (b.HitCount >= b.MaxHits) break;
                    var target = _players[i];
                    if (target.Id == b.Owner || target.Dead || target.Away || Protected(target) || b.HasHit(target.Id)) continue;
                    float dx = target.Move.X - b.X, dz = target.Move.Z - b.Z;
                    if (dx * dx + dz * dz > reachSq) continue;
                    b.RecordHit(target.Id);
                    Events.Add(new BoomerangEvent
                    {
                        BoomerangId = b.Id,
                        Owner = b.Owner,
                        Item = b.Item.Index,
                        Stage = BoomerangStage.Hit,
                        X = target.Move.X,
                        Z = target.Move.Z,
                        Hit = SlingHit.Ground,
                    });
                    DamagePlayer(target, b.Damage, attacker: owner);
                    if (Run.Phase != phaseBefore) return true;
                }
            }

            return false;
        }

        private void ClearBoomerangs(bool emitEvents)
        {
            for (int i = _boomerangs.Count - 1; i >= 0; i--)
            {
                var b = _boomerangs[i];
                if (emitEvents)
                {
                    Events.Add(new BoomerangEvent
                    {
                        BoomerangId = b.Id,
                        Owner = b.Owner,
                        Item = b.Item.Index,
                        Stage = BoomerangStage.Gone,
                        X = b.X,
                        Z = b.Z,
                    });
                }
                ReleaseBoomerangAt(i);
            }
        }

        private void ReleaseBoomerangAt(int index)
        {
            var b = _boomerangs[index];
            _boomerangs.RemoveAt(index);
            b.Item = null!;
            b.HitCount = 0;
            if (_boomerangPool.Count < MaxBoomerangPool) _boomerangPool.Push(b);
        }
    }
}
