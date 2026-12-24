using System;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim.Combat
{
    /// <summary>
    /// Pure terrain grounding and vertical placement helpers for enemies (shared by Sim and Client presentation).
    /// Ground enemies stand on <see cref="WorldMap.HeightAt"/> (with <see cref="JumpLift"/> added on top for
    /// wall-jumping raiders); airborne enemies hover at <c>ground + Altitude</c> plus optional visual bob,
    /// with their shadow projected onto the terrain surface beneath them.
    /// </summary>
    public static class EnemyGrounding
    {
        /// <summary>Within this horizontal distance of a wall or gate centre-line, a wall-jumping raider leaps over it.</summary>
        public const float JumpReach = 1.3f;

        /// <summary>Vertical bob amplitude in metres for hovering airborne enemies.</summary>
        public const float AirborneBobAmplitude = 0.15f;

        /// <summary>Angular frequency (rad/s) for hovering airborne enemies' bob.</summary>
        public const float AirborneBobSpeed = 1.3f;

        /// <summary>Shadow offset above terrain in metres to avoid z-fighting.</summary>
        public const float ShadowGroundOffset = 0.04f;

        /// <summary>Terrain ground elevation under an enemy at <c>(x, z)</c> (0 on flat maps).</summary>
        public static float GroundY(WorldMap map, float x, float z) => map.HeightAt(x, z);

        /// <summary>
        /// Vertical leap clearance above terrain for a wall-jumping raider (Hog Rider) passing over a wall or gate.
        /// Returns 0 away from walls/gates.
        /// </summary>
        public static float JumpLift(ConstructField? constructs, float x, float z)
        {
            if (constructs == null || constructs.All.Count == 0) return 0f;
            const float tile = SimConstants.TileSize;
            int tx = (int)MathF.Floor(x / tile), tz = (int)MathF.Floor(z / tile);
            float lift = 0f;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var c = constructs.At(tx + dx, tz + dz);
                    if (c == null || !c.Def.Joins) continue;
                    float d = constructs.Distance(c, x, z, out _, out _);
                    if (d >= JumpReach) continue;
                    float t = d / JumpReach;
                    lift = MathF.Max(lift, (c.Def.Height + 0.15f) * (1f - t * t));
                }
            return lift;
        }

        /// <summary>Hover bob offset in metres for an airborne enemy at interpolated server tick <paramref name="tick"/>.</summary>
        public static float AirborneBob(double tick, ushort enemyId) =>
            AirborneBobAmplitude * MathF.Sin((float)(tick / SimConstants.TickRate) * AirborneBobSpeed + enemyId);

        /// <summary>
        /// Computes the world drawn Y coordinate of an enemy at <c>(x, z)</c>:
        /// <list type="bullet">
        /// <item>Ground enemies: <c>HeightAt(x, z)</c> (plus <see cref="JumpLift"/> when <see cref="EnemyDef.JumpsWalls"/>).</item>
        /// <item>Airborne enemies: <c>HeightAt(x, z) + def.Altitude + airborneBob</c>.</item>
        /// </list>
        /// </summary>
        public static float DrawnY(WorldMap map, EnemyDef def, float x, float z, ConstructField? constructs = null, float airborneBob = 0f)
        {
            float ground = GroundY(map, x, z);
            if (def.Airborne) return ground + def.Altitude + airborneBob;
            float lift = def.JumpsWalls ? JumpLift(constructs, x, z) : 0f;
            return ground + lift;
        }

        /// <summary>
        /// Computes the local Y offset of an airborne enemy's ground shadow relative to its drawn root Y,
        /// placing the shadow at <c>groundY + ShadowGroundOffset</c>.
        /// </summary>
        public static float ShadowLocalY(float groundY, float drawnY) => groundY + ShadowGroundOffset - drawnY;
    }
}
