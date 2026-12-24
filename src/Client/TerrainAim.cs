using System;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client
{
    /// <summary>
    /// Deterministic, zero-allocation ray intersection against a <see cref="WorldMap"/>'s terrain
    /// heightfield (and optional raised-belt floor plane). Pure C# with no Godot dependencies so it
    /// can be unit-tested directly.
    /// </summary>
    public static class TerrainAim
    {
        /// <summary>Coarse ray-march step length in metres before binary refinement.</summary>
        public const float StepSize = 0.25f;

        /// <summary>Number of bisection iterations once a surface crossing is bracketed (~0.06 mm precision).</summary>
        public const int BisectIterations = 12;

        /// <summary>
        /// Intersects <paramref name="ray"/> with <c>max(map.HeightAt(x, z), minSurfaceY)</c> up to
        /// <paramref name="maxDistance"/> metres. On flat maps (<see cref="WorldMap.Relief"/> is null),
        /// performs the exact analytic horizontal-plane intersection.
        /// </summary>
        public static bool TryHit(WorldMap map, in ViewRay ray, float maxDistance,
            out float distance, out float hitX, out float hitY, out float hitZ,
            float minSurfaceY = float.NegativeInfinity)
        {
            distance = float.MaxValue;
            hitX = hitY = hitZ = 0f;
            if (maxDistance <= 0f || !float.IsFinite(maxDistance)
                || !float.IsFinite(ray.X) || !float.IsFinite(ray.Y) || !float.IsFinite(ray.Z)
                || !float.IsFinite(ray.DirX) || !float.IsFinite(ray.DirY) || !float.IsFinite(ray.DirZ))
                return false;

            if (float.IsNaN(minSurfaceY)) minSurfaceY = float.NegativeInfinity;

            // Flat maps: exact horizontal plane intersection (bit-for-bit identical to the flat-plane cast).
            if (map.Relief == null)
            {
                float planeY = minSurfaceY > 0f ? minSurfaceY : 0f;
                if (ray.DirY >= -1e-3f) return false;
                float t = (ray.Y - planeY) / -ray.DirY;
                if (t < 0f || t > maxDistance) return false;
                distance = t;
                hitX = ray.X + ray.DirX * t;
                hitY = planeY;
                hitZ = ray.Z + ray.DirZ * t;
                return true;
            }

            float startDiff = ray.Y - SurfaceY(map, ray.X, ray.Z, minSurfaceY);
            bool wasAbove = startDiff > 0f;
            float prevT = 0f;

            if (startDiff == 0f)
            {
                // Ray starts directly on the surface: hit immediately unless heading strictly into open air.
                float probeT = MathF.Min(StepSize * 0.25f, maxDistance);
                float probeDiff = (ray.Y + ray.DirY * probeT)
                    - SurfaceY(map, ray.X + ray.DirX * probeT, ray.Z + ray.DirZ * probeT, minSurfaceY);
                if (probeDiff <= 0f)
                {
                    distance = 0f;
                    hitX = ray.X;
                    hitY = ray.Y;
                    hitZ = ray.Z;
                    return true;
                }
                wasAbove = true;
                prevT = probeT;
            }

            for (int step = 1; ; step++)
            {
                float t = step * StepSize;
                bool last = t >= maxDistance;
                if (last) t = maxDistance;

                float rx = ray.X + ray.DirX * t;
                float ry = ray.Y + ray.DirY * t;
                float rz = ray.Z + ray.DirZ * t;
                float diff = ry - SurfaceY(map, rx, rz, minSurfaceY);

                if (diff <= 0f)
                {
                    if (wasAbove)
                    {
                        float lo = prevT;
                        float hi = t;
                        for (int i = 0; i < BisectIterations; i++)
                        {
                            float mid = 0.5f * (lo + hi);
                            float mx = ray.X + ray.DirX * mid;
                            float my = ray.Y + ray.DirY * mid;
                            float mz = ray.Z + ray.DirZ * mid;
                            if (my - SurfaceY(map, mx, mz, minSurfaceY) > 0f) lo = mid;
                            else hi = mid;
                        }
                        distance = hi;
                        hitX = ray.X + ray.DirX * hi;
                        hitY = ray.Y + ray.DirY * hi;
                        hitZ = ray.Z + ray.DirZ * hi;
                        return true;
                    }
                    // Started strictly below the surface and still below: keep stepping in case the ray
                    // emerges above a crest and meets higher terrain ahead.
                }
                else
                {
                    wasAbove = true;
                }

                prevT = t;
                if (last) break;
            }

            return false;
        }

        private static float SurfaceY(WorldMap map, float x, float z, float minSurfaceY)
        {
            float h = map.HeightAt(x, z);
            return h >= minSurfaceY ? h : minSurfaceY;
        }
    }
}
