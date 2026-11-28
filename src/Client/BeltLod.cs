using System;

namespace PerformativeMail.Client
{
    /// <summary>
    /// Doc 07 §5 "belts beyond 60 m switch to a static busy-belt scrolling texture with item meshes
    /// hidden": whether a belt segment is drawn near (its mail, one mesh a piece) or far (the moving
    /// surface only). With a band either side of 60 m, so a segment the camera hangs about at 60 m
    /// does not flip every frame. Only what is drawn changes: the client's belt sim and its checksums
    /// go on for every segment (design choice 194).
    /// </summary>
    public static class BeltLod
    {
        public const float SwitchMetres = 60f;
        /// <summary>Half the band: far once past 64 m, near again inside 56 m.</summary>
        public const float BandMetres = 4f;

        /// <summary>The mode after this frame, from the last frame's and the camera's distance to the segment's nearest point.</summary>
        public static bool Far(bool wasFar, float distance) =>
            wasFar ? distance > SwitchMetres - BandMetres : distance > SwitchMetres + BandMetres;

        /// <summary>The distance from a point to a box on the ground (x0..x1, z0..z1), 0 inside it; the height is the camera's above the belt.</summary>
        public static float Distance(float x, float y, float z, float x0, float z0, float x1, float z1)
        {
            float dx = Math.Max(0f, Math.Max(x0 - x, x - x1)), dz = Math.Max(0f, Math.Max(z0 - z, z - z1));
            return MathF.Sqrt(dx * dx + y * y + dz * dz);
        }
    }
}
