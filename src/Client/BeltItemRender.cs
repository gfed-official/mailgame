using System;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Perks;

namespace PerformativeMail.Client
{
    /// <summary>
    /// Interpolated world pose for one item drawn on a conveyor belt, shared by the Godot view
    /// (<c>BeltItemsView</c>) and Godot-free client tests.
    /// </summary>
    public readonly struct BeltItemPose
    {
        public readonly uint MailId;
        public readonly ushort Kind;
        public readonly byte Lane;
        public readonly float FrontPos;
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly float Yaw;

        public BeltItemPose(uint mailId, ushort kind, byte lane, float frontPos, float x, float y, float z, float yaw)
        {
            MailId = mailId;
            Kind = kind;
            Lane = lane;
            FrontPos = frontPos;
            X = x;
            Y = y;
            Z = z;
            Yaw = yaw;
        }
    }

    /// <summary>
    /// Computes sub-tick interpolated item poses along a belt segment for rendering.
    /// </summary>
    public static class BeltItemRender
    {
        /// <summary>Computes interpolated front positions along <paramref name="segment"/> for each item.</summary>
        public static void ComputeFrontPositions(ClientWorld world, BeltSegment segment, float tickFraction, Span<float> fronts)
        {
            float ahead = world.Paused || tickFraction <= 0f ? 0f : tickFraction * SimConstants.TickDt;
            float speedMult = world.LocalStat(Stat.BeltSpeed, 1f);
            world.Belts.PreviewFrontPositions(segment, ahead, speedMult, fronts);
        }

        /// <summary>Computes full interpolated world poses (centre position and heading yaw) for every item on <paramref name="segment"/>.</summary>
        public static int ComputePoses(ClientWorld world, BeltSegment segment, float tickFraction, Span<BeltItemPose> poses, Span<float> frontScratch)
        {
            var items = segment.Items;
            int count = Math.Min(items.Count, Math.Min(poses.Length, frontScratch.Length));
            if (count == 0) return 0;
            var belts = world.Belts;
            ComputeFrontPositions(world, segment, tickFraction, frontScratch.Slice(0, count));
            for (int i = 0; i < count; i++)
            {
                var it = items[i];
                float center = MathF.Max(0f, frontScratch[i] - it.Length * 0.5f);
                belts.PointAt(segment, center, it.Lane, out float x, out float z, out float yaw);
                float y = world.Map.HeightAt(x, z) + BeltNetwork.SurfaceHeight + belts.HeightAt(segment, center, it.Lane);
                poses[i] = new BeltItemPose(it.Mail.Id, it.Mail.Kind, it.Lane, frontScratch[i], x, y, z, yaw);
            }
            return count;
        }
    }
}
