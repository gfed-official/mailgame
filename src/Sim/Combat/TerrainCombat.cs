using System;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim.Combat
{
    /// <summary>
    /// Shared, pure deterministic terrain-combat geometry, vertical overlap, hill occlusion,
    /// turret line-of-sight, pickup vertical reach, and client combat-effect elevation helpers
    /// (V-13, epic decision (a): yaw-only aim, zero allocations in hot loops, no protocol changes).
    /// Every terrain rule short-circuits when <see cref="WorldMap.Relief"/> is <c>null</c> so flat
    /// and test maps remain bit-identical.
    /// </summary>
    public static class TerrainCombat
    {
        /// <summary>
        /// Fixed height above a shooter's feet (metres) at which yaw-only shots, projectiles,
        /// boomerangs, and enemy arrows leave on relief maps.
        /// </summary>
        public const float ShotMuzzleHeight = 1.2f;

        /// <summary>
        /// Vertical body height of a carrier (metres) used for shot/projectile overlap checks
        /// (<c>[Move.Y, Move.Y + PlayerBodyHeight]</c>; matches <c>CharacterModel.Carrier</c> 1.86 m).
        /// </summary>
        public const float PlayerBodyHeight = 1.9f;

        /// <summary>Vertical torso centre offset above a carrier's feet (metres) for 3D blast checks.</summary>
        public const float PlayerCenterOffset = 0.95f;

        /// <summary>Base humanoid enemy vertical body height (metres) scaled by <see cref="EnemyDef.Scale"/>.</summary>
        public const float BaseEnemyBodyHeight = 1.9f;

        /// <summary>
        /// Minimum vertical body height (metres) for small ground enemies (e.g. Swarmling, Wall Breaker)
        /// so level shots at <see cref="ShotMuzzleHeight"/> reliably hit them on level relief ground.
        /// </summary>
        public const float MinGroundEnemyBodyHeight = 1.8f;

        /// <summary>Vertical body height (metres) of an airborne Balloon starting at <c>HeightAt + Altitude</c>.</summary>
        public const float BalloonBodyHeight = 3.5f;

        /// <summary>Vertical aim offset (metres) above a Balloon's base (<c>HeightAt + Altitude</c>).</summary>
        public const float BalloonTargetOffset = 1.0f;

        /// <summary>
        /// Maximum vertical feet delta (metres) for player melee swings (Hammer, Letter Opener):
        /// connects across walkable slopes (up to ~35° at full Hammer reach 2.5 m and ~45° at Letter
        /// Opener reach 1.8 m) while rejecting strikes across cliffs and terraces (≥ 2.0 m).
        /// </summary>
        public const float MeleeVerticalReach = 1.8f;

        /// <summary>
        /// Maximum vertical feet delta (metres) for picking up ground drops (loot bundles, FFA ammo
        /// pickups, perk drops, death bags, and Lost Parcels): allows jumping over drops (1.2 m) and
        /// walkable slopes while blocking collection across cliffs, terraces, or elevated belts (≥ 2.0 m).
        /// </summary>
        public const float PickupVerticalReach = 1.75f;

        /// <summary>
        /// Height of a turret's rotating head/muzzle pivot above its pad base (metres);
        /// matches <c>ConstructSeating.TurretHeadHeight</c> and <c>ConstructsView.TurretHeadHeight</c>.
        /// </summary>
        public const float TurretMuzzleHeight = 1.45f;

        /// <summary>Sampling step (metres) for deterministic terrain ray-march occlusion and LOS checks.</summary>
        public const float TerrainRayStep = 0.25f;

        /// <summary>Mega enemy visual/body scale multiplier (matches <c>EnemiesView</c>).</summary>
        public const float MegaScaleMult = 1.4f;

        // --- Client CombatEffects vertical offsets (matching flat-map baseline constants) ----------

        /// <summary>Mail cannon muzzle VFX offset above terrain ground (metres).</summary>
        public const float CannonMuzzleVisualOffsetY = 1.25f;

        /// <summary>Hammer hit spark VFX offset above terrain ground (metres).</summary>
        public const float HammerSparkVisualOffsetY = 1.0f;

        /// <summary>Cannon and Wall Breaker blast sphere offset above terrain ground (metres).</summary>
        public const float CannonBlastVisualOffsetY = 0.7f;

        /// <summary>Ember particle bounce floor offset above local terrain ground (metres).</summary>
        public const float EmberBounceOffsetY = 0.03f;

        /// <summary>Enemy death dust puff offset above terrain ground (metres).</summary>
        public const float EnemyDeathPuffOffsetY = 0.8f;

        // --- Vertical body spans & overlap --------------------------------------------------------

        /// <summary>Vertical body height (metres) of an enemy of kind <paramref name="def"/>.</summary>
        public static float EnemyBodyHeight(EnemyDef def, bool mega = false)
        {
            if (def.Airborne) return BalloonBodyHeight;
            float scale = def.Scale * (mega ? MegaScaleMult : 1f);
            return MathF.Max(MinGroundEnemyBodyHeight, BaseEnemyBodyHeight * scale);
        }

        /// <summary>
        /// Computes an enemy's vertical body span <c>[bottomY, topY]</c> in world metres at
        /// <c>(x, z)</c>. Ground enemies start at <see cref="EnemyGrounding.DrawnY"/>; airborne
        /// Balloons start at <c>HeightAt(x, z) + def.Altitude</c>.
        /// </summary>
        public static void EnemyVerticalSpan(
            WorldMap map, EnemyDef def, bool mega, float x, float z, ConstructField? constructs,
            out float bottomY, out float topY)
        {
            bottomY = EnemyGrounding.DrawnY(map, def, x, z, constructs);
            topY = bottomY + EnemyBodyHeight(def, mega);
        }

        /// <summary>
        /// Computes the canonical 3D aim/center Y coordinate of an enemy at <c>(x, z)</c> for turret
        /// 3D range/LOS, hitscan Balloon targeting, and 3D cannon blast checks.
        /// </summary>
        public static float EnemyAimY(
            WorldMap map, EnemyDef def, bool mega, float x, float z, ConstructField? constructs = null)
        {
            float bottomY = EnemyGrounding.DrawnY(map, def, x, z, constructs);
            if (def.Airborne) return bottomY + BalloonTargetOffset;
            float bodyH = EnemyBodyHeight(def, mega);
            return bottomY + MathF.Min(ShotMuzzleHeight, bodyH * 0.5f);
        }

        /// <summary>True if <paramref name="y"/> lies inside the vertical body span <c>[bottomY, topY]</c>.</summary>
        public static bool OverlapsSpan(float y, float bottomY, float topY) => y >= bottomY && y <= topY;

        /// <summary>True if attacker and target feet heights are within <see cref="MeleeVerticalReach"/>.</summary>
        public static bool InMeleeVerticalReach(float attackerY, float targetY) =>
            MathF.Abs(attackerY - targetY) <= MeleeVerticalReach;

        /// <summary>True if a player's feet height is within <see cref="PickupVerticalReach"/> of a ground drop.</summary>
        public static bool InPickupVerticalReach(float playerY, float dropGroundY) =>
            MathF.Abs(playerY - dropGroundY) <= PickupVerticalReach;

        /// <summary>World Y coordinate of a turret's gun muzzle pivot.</summary>
        public static float TurretMuzzleY(WorldMap map, Construct turret) =>
            ConstructHeight.ConstructBaseY(map, turret) + TurretMuzzleHeight;

        // --- Terrain ray occlusion & 3D line-of-sight (zero allocation) ---------------------------

        /// <summary>
        /// Marches a level horizontal ray at constant height <paramref name="originY"/> from
        /// <c>(originX, originZ)</c> along unit direction <c>(dirX, dirZ)</c> up to
        /// <paramref name="maxRange"/> and returns the distance along the ray where terrain first
        /// rises to or above <paramref name="originY"/>, or <paramref name="maxRange"/> if clear.
        /// Fast-paths to <paramref name="maxRange"/> when <see cref="WorldMap.Relief"/> is <c>null</c>.
        /// </summary>
        public static float RayTerrainHitDistance(
            WorldMap map, float originX, float originY, float originZ, float dirX, float dirZ, float maxRange)
        {
            if (map.Relief == null || maxRange <= 0f) return MathF.Max(0f, maxRange);
            if (!float.IsFinite(originX) || !float.IsFinite(originY) || !float.IsFinite(originZ)
                || !float.IsFinite(dirX) || !float.IsFinite(dirZ) || !float.IsFinite(maxRange))
                return 0f;

            float prevT = 0f;
            float prevH = map.HeightAt(originX, originZ);
            if (prevH >= originY) return 0f;

            int steps = Math.Max(1, (int)MathF.Ceiling(maxRange / TerrainRayStep));
            float stepLen = maxRange / steps;
            for (int i = 1; i <= steps; i++)
            {
                float curT = i == steps ? maxRange : i * stepLen;
                float curH = map.HeightAt(originX + dirX * curT, originZ + dirZ * curT);
                if (curH >= originY)
                {
                    float denom = curH - prevH;
                    float frac = denom > 1e-5f ? Math.Clamp((originY - prevH) / denom, 0f, 1f) : 0f;
                    return prevT + (curT - prevT) * frac;
                }
                prevT = curT;
                prevH = curH;
            }
            return maxRange;
        }

        /// <summary>
        /// Checks whether terrain rises to or above <paramref name="heightY"/> along a short horizontal
        /// projectile substep from <c>(x0, z0)</c> to <c>(x1, z1)</c>. If blocked, outputs the
        /// interpolated hillside contact point <c>(hitX, hitZ)</c>. Fast-paths to <c>false</c> on flat maps.
        /// </summary>
        public static bool TerrainBlocksHorizontalStep(
            WorldMap map, float x0, float z0, float x1, float z1, float heightY,
            out float hitX, out float hitZ)
        {
            hitX = x1;
            hitZ = z1;
            if (map.Relief == null) return false;
            float h0 = map.HeightAt(x0, z0);
            if (h0 >= heightY)
            {
                hitX = x0;
                hitZ = z0;
                return true;
            }
            float h1 = map.HeightAt(x1, z1);
            if (h1 < heightY) return false;
            float denom = h1 - h0;
            float frac = denom > 1e-5f ? Math.Clamp((heightY - h0) / denom, 0f, 1f) : 0f;
            hitX = x0 + (x1 - x0) * frac;
            hitZ = z0 + (z1 - z0) * frac;
            return true;
        }

        /// <summary>
        /// True if the 3D line segment from <c>(x0, y0, z0)</c> to <c>(x1, y1, z1)</c> stays strictly
        /// above terrain height at every interior sample (spacing ≤ <see cref="TerrainRayStep"/>).
        /// Fast-paths to <c>true</c> on flat maps (<see cref="WorldMap.Relief"/> == <c>null</c>).
        /// </summary>
        public static bool TerrainLineOfSight(
            WorldMap map, float x0, float y0, float z0, float x1, float y1, float z1)
        {
            if (map.Relief == null) return true;
            if (!float.IsFinite(x0) || !float.IsFinite(y0) || !float.IsFinite(z0)
                || !float.IsFinite(x1) || !float.IsFinite(y1) || !float.IsFinite(z1))
                return false;

            float dx = x1 - x0, dz = z1 - z0;
            float horiz = MathF.Sqrt(dx * dx + dz * dz);
            if (horiz <= 1e-4f) return true;

            int steps = Math.Max(1, (int)MathF.Ceiling(horiz / TerrainRayStep));
            float dy = y1 - y0;
            for (int i = 1; i < steps; i++)
            {
                float t = i / (float)steps;
                float sy = y0 + dy * t;
                if (map.HeightAt(x0 + dx * t, z0 + dz * t) >= sy) return false;
            }
            return true;
        }

        // --- Pure-C# Client CombatEffects Y helpers (unit-testable without Godot) -----------------

        /// <summary>Terrain ground elevation at <c>(x, z)</c> (0 when <paramref name="map"/> is null or flat).</summary>
        public static float GroundEffectY(WorldMap? map, float x, float z) => map?.HeightAt(x, z) ?? 0f;

        /// <summary>World Y for a Mail Cannon muzzle launch VFX at <c>(x, z)</c>.</summary>
        public static float CannonMuzzleY(WorldMap? map, float x, float z) =>
            GroundEffectY(map, x, z) + CannonMuzzleVisualOffsetY;

        /// <summary>World Y for a Hammer hit spark VFX at <c>(x, z)</c>.</summary>
        public static float HammerSparkY(WorldMap? map, float x, float z) =>
            GroundEffectY(map, x, z) + HammerSparkVisualOffsetY;

        /// <summary>World Y for a Mail Cannon or Wall Breaker explosion sphere at <c>(x, z)</c>.</summary>
        public static float CannonBlastY(WorldMap? map, float x, float z) =>
            GroundEffectY(map, x, z) + CannonBlastVisualOffsetY;

        /// <summary>World Y for a ground loot bundle root at <c>(x, z)</c>.</summary>
        public static float LootGroundY(WorldMap? map, float x, float z) =>
            GroundEffectY(map, x, z);

        /// <summary>World Y bounce floor for gravity-driven ember particles at <c>(x, z)</c>.</summary>
        public static float EmberFloorY(WorldMap? map, float x, float z) =>
            GroundEffectY(map, x, z) + EmberBounceOffsetY;

        /// <summary>World Y for an enemy death dust puff at <c>(x, z)</c>.</summary>
        public static float EnemyDeathPuffY(WorldMap? map, float x, float z) =>
            GroundEffectY(map, x, z) + EnemyDeathPuffOffsetY;

        /// <summary>World Y for a ranged air-hit spark/tracer endpoint on a Balloon at <c>(x, z)</c>.</summary>
        public static float AirHitY(WorldMap? map, float x, float z, float altitude) =>
            GroundEffectY(map, x, z) + altitude;
    }
}
