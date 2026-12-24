using System;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Sim
{
    /// <summary>
    /// The Slingshot (doc 05 §1.2; "ranged uses server-side hitscan"; design choice 143): held, the
    /// attack looses a Stone along the carrier's facing at the first raider whose body is on its line
    /// within reach, those in the air too (doc 05 §2 Balloon "Only ranged weapons and turrets can hit
    /// it"). One Stone from the pockets loads five shots; without one it does nothing.
    /// </summary>
    public sealed partial class SimWorld
    {
        /// <summary>The Slingshot in the carrier's hand, or null.</summary>
        public ItemDef? HeldSlingshot(Player p) => SlingRules.Held(Content, p.Hotbar, p.HeldSlot);

        private void FireSlingshot(Player p, ItemDef sling)
        {
            if (p.SlingLoaded == 0)
            {
                var ammo = sling.Ammo!;
                if (SlingRules.Ammo(ammo, p.Hotbar, p.Inventory, p.ActiveBackpack) == 0) return;
                TakeMaterials(p, ammo, 1);
                CommitContainer(p.Inventory.Id);
                if (p.HasBackpack) CommitContainer(p.Backpack.Id);
                CommitContainer(p.Hotbar.Id);
                p.SlingLoaded = WeaponRules.ShotsPerAmmo(sling.ShotsPerAmmo, StatFor(p, Stat.AmmoEfficiency, 1f));
            }
            p.SlingLoaded--;
            uint cooldownTicks = WeaponRules.CooldownTicks(sling.ShotCooldown, StatFor(p, Stat.WeaponFireRate, 1f));
            p.SlingReadyTick = Tick + cooldownTicks;
            float yaw = PlayerInput.YawToRadians(p.Move.Yaw);
            float fx = -MathF.Sin(yaw), fz = -MathF.Cos(yaw);
            bool ffa = RunModes.IsFfa(Run.Mode);
            int maxTargets = Math.Min(_rayHits.Length, 1 + StatCurves.FloorInt(StatFor(p, Stat.WeaponPierce, 0f)));
            int hitCount = CastRayHits(p, fx, fz, sling.ShotRange, maxTargets, ffa, out float terrainReach);
            float reach = hitCount > 0 ? _rayHits[hitCount - 1].T : terrainReach;
            var hitKind = SlingHit.None;
            for (int h = 0; h < hitCount; h++)
            {
                if (_rayHits[h].Enemy is { Def.Airborne: true }) hitKind = SlingHit.Air;
                else if (hitKind == SlingHit.None) hitKind = SlingHit.Ground;
            }
            var ev = new SlingshotFiredEvent
            {
                Player = p.Id, FromX = p.Move.X, FromZ = p.Move.Z, ToX = p.Move.X + fx * reach, ToZ = p.Move.Z + fz * reach,
                Hit = hitKind,
                Loaded = (byte)Math.Min(p.SlingLoaded, byte.MaxValue),
            };
            Events.Add(ev);
            float ffaDamage = ffa
                ? WeaponRules.ClampFfaPerHitDamage(sling.ShotDamage, cooldownTicks, pellets: 1, playerHp: _combat.PlayerHp, minKoSeconds: _combat.FfaMinKoSeconds)
                : 0f;
            var phaseBefore = Run.Phase;
            for (int h = 0; h < hitCount; h++)
            {
                var rh = _rayHits[h];
                if (rh.Enemy != null) DamageEnemy(rh.Enemy, sling.ShotDamage, p);
                else if (rh.Player != null)
                {
                    DamagePlayer(rh.Player, ffaDamage, attacker: p);
                    if (Run.Phase != phaseBefore) break;
                }
            }
        }
    }
}
