using System;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Perks;

namespace PerformativeMail.Sim.Run
{
    /// <summary>
    /// Shared rules for data-driven shop weapons (doc 05 §1.2 &amp; §8.1, ML-52): held-item lookup,
    /// deterministic spread ray angles, stat-scaled cooldown/ammo/pellet/pierce calculations, and
    /// effective FFA KO time math. Shared by server simulation, client prediction, and HUD text.
    /// </summary>
    public static class WeaponRules
    {
        /// <summary>The tool in the hand if it has a data-driven weapon block; null otherwise.</summary>
        public static ItemDef? Held(ContentDb content, GridContainer hotbar, int slot) =>
            HarvestRules.Held(content, hotbar, slot) is { HasWeapon: true } held ? held : null;

        /// <summary>Cooldown in sim ticks after applying <see cref="Stat.WeaponFireRate"/>; never below 1 tick.</summary>
        public static uint CooldownTicks(float baseCooldownSeconds, float fireRateMult = 1f)
        {
            float rate = MathF.Max(0.1f, fireRateMult);
            return Math.Max(1u, SimConstants.SecondsToTicks(baseCooldownSeconds / rate));
        }

        /// <summary>Attacks loaded per unit of ammo after applying <see cref="Stat.AmmoEfficiency"/>; clamped to 1..255.</summary>
        public static int ShotsPerAmmo(int baseShotsPerAmmo, float ammoEfficiency = 1f)
        {
            if (baseShotsPerAmmo <= 0) return 0;
            return Math.Clamp(StatCurves.FloorInt(baseShotsPerAmmo * MathF.Max(0.1f, ammoEfficiency)), 1, byte.MaxValue);
        }

        /// <summary>Total attacks available for an ammo-fed weapon (chambered + carried ammo units × shots per ammo); 0 if ammo-free.</summary>
        public static int Shots(WeaponDef weapon, int loaded, GridContainer hotbar, GridContainer inventory, GridContainer? backpack = null, float ammoEfficiency = 1f)
        {
            if (weapon.Ammo == null) return 0;
            int perUnit = ShotsPerAmmo(weapon.ShotsPerAmmo, ammoEfficiency);
            return loaded + perUnit * SlingRules.Ammo(weapon.Ammo, hotbar, inventory, backpack);
        }

        /// <summary>Pellets fired per spread volley after adding floored <see cref="Stat.SpreadPellets"/>, clamped to 1..<see cref="WeaponDef.MaxPellets"/>.</summary>
        public static int Pellets(WeaponDef weapon, float extraPellets = 0f) =>
            Math.Clamp(weapon.Pellets + StatCurves.FloorInt(extraPellets), 1, WeaponDef.MaxPellets);

        /// <summary>Maximum targets struck along one ray/throw (1 + base pierce + floored <see cref="Stat.WeaponPierce"/>).</summary>
        public static int MaxTargets(WeaponDef weapon, float extraPierce = 0f) =>
            1 + weapon.Pierce + StatCurves.FloorInt(extraPierce);

        /// <summary>
        /// Deterministic yaw (radians) of pellet <paramref name="pelletIndex"/> out of
        /// <paramref name="totalPellets"/> fanned evenly across <paramref name="spreadDegrees"/>.
        /// Zero RNG; symmetric around <paramref name="baseYawRadians"/>.
        /// </summary>
        public static float SpreadRayAngle(float baseYawRadians, int pelletIndex, int totalPellets, float spreadDegrees)
        {
            if (totalPellets <= 1 || spreadDegrees <= 0f) return baseYawRadians;
            float spreadRad = spreadDegrees * MathF.PI / 180f;
            float frac = -0.5f + pelletIndex / (float)(totalPellets - 1);
            return baseYawRadians + frac * spreadRad;
        }

        /// <summary>
        /// Effective FFA knockout time in seconds against a full 100 HP carrier (first hit at t = 0,
        /// regen ignored): <c>(ceil(100 / damagePerAttack) - 1) * cooldown</c>.
        /// </summary>
        public static float EffectiveFfaKoSeconds(float ffaDamagePerAttack, float cooldownSeconds)
        {
            if (ffaDamagePerAttack <= 0f) return float.PositiveInfinity;
            float hits = MathF.Ceiling(100f / ffaDamagePerAttack);
            return MathF.Max(0f, hits - 1f) * cooldownSeconds;
        }

        /// <summary>Total base FFA damage per attack for a weapon (all pellets for spread, single hit per throw for boomerang).</summary>
        public static float BaseFfaDamagePerAttack(WeaponDef weapon) =>
            weapon.Kind == WeaponKind.Spread ? weapon.FfaDamage * weapon.Pellets : weapon.FfaDamage;
    }
}
