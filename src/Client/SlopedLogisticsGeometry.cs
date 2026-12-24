using System;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client
{
    /// <summary>A single vertical support leg or pipe stand segment in world coordinates.</summary>
    public readonly struct VerticalSupportSpec
    {
        public readonly float X;
        public readonly float Z;
        public readonly float TopY;
        public readonly float BottomY;
        public float Height => TopY - BottomY;

        public VerticalSupportSpec(float x, float z, float topY, float bottomY)
        {
            X = x;
            Z = z;
            TopY = topY;
            BottomY = bottomY;
        }
    }

    /// <summary>Concrete foundation pad/skirt specification beneath a sloped ground-level splitter or merger.</summary>
    public readonly struct BeltPadSkirtSpec
    {
        public readonly bool HasPad;
        public readonly float CenterX;
        public readonly float CenterZ;
        public readonly float SizeX;
        public readonly float SizeZ;
        public readonly float TopY;
        public readonly float BottomY;
        public readonly float MinGroundY;

        public BeltPadSkirtSpec(
            bool hasPad, float centerX, float centerZ, float sizeX, float sizeZ,
            float topY, float bottomY, float minGroundY)
        {
            HasPad = hasPad;
            CenterX = centerX;
            CenterZ = centerZ;
            SizeX = sizeX;
            SizeZ = sizeZ;
            TopY = topY;
            BottomY = bottomY;
            MinGroundY = minGroundY;
        }
    }

    /// <summary>One tilted pneumatic glass tube segment (half-pipe or junction/inlet/outlet stub) in world space.</summary>
    public readonly struct PipeTubeSpec
    {
        public readonly float StartX, StartY, StartZ;
        public readonly float EndX, EndY, EndZ;
        public readonly float Length;
        public readonly float Pitch;
        public readonly int Dir;

        public PipeTubeSpec(
            float startX, float startY, float startZ,
            float endX, float endY, float endZ,
            float length, float pitch, int dir)
        {
            StartX = startX; StartY = startY; StartZ = startZ;
            EndX = endX; EndY = endY; EndZ = endZ;
            Length = length;
            Pitch = pitch;
            Dir = dir;
        }
    }

    /// <summary>Vertical stand specification beneath a straight pneumatic pipe tile.</summary>
    public readonly struct PipeStandSpec
    {
        public readonly float X;
        public readonly float Z;
        public readonly float BaseY;
        public readonly float TopY;
        public readonly float BottomY;
        public readonly bool IsStretched;
        public float Height => TopY - BottomY;

        public PipeStandSpec(float x, float z, float baseY, float topY, float bottomY, bool isStretched)
        {
            X = x;
            Z = z;
            BaseY = baseY;
            TopY = topY;
            BottomY = bottomY;
            IsStretched = isStretched;
        }
    }

    /// <summary>Interpolated 3D world pose for one pneumatic pipe capsule.</summary>
    public readonly struct PipeCapsulePose
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly int Dir;
        public readonly float Pitch;
        public readonly bool Hidden;

        public PipeCapsulePose(float x, float y, float z, int dir, float pitch, bool hidden)
        {
            X = x;
            Y = y;
            Z = z;
            Dir = dir;
            Pitch = pitch;
            Hidden = hidden;
        }
    }

    /// <summary>
    /// Pure, Godot-free sloped logistics render geometry shared by <c>ConstructsView</c>,
    /// <c>PipeCapsulesView</c>, and <c>Net.Tests</c>. Computes stretched belt legs, splitter/merger
    /// pads, tilted pipe tube segments, stretched pipe stands, and tilted pipe capsule poses.
    /// </summary>
    public static class SlopedLogisticsGeometry
    {
        public const float Tile = SimConstants.TileSize;
        public const float BeltTop = BeltNetwork.SurfaceHeight;
        public const float BeltWidth = 1.4f;
        public const float PipeAxis = ConstructHeight.PipeAxis;
        public const float PipeRadius = 0.2f;

        /// <summary>Burial depth of stretched belt legs below <see cref="WorldMap.HeightAt"/> on sloped terrain (0.10 m).</summary>
        public const float BeltLegBurial = 0.10f;

        /// <summary>Burial depth of stretched pipe stands below the lowest terrain point under the stand foot (0.12 m).</summary>
        public const float PipeStandBurial = 0.12f;

        /// <summary>Small upward overlap into the belt steel frame so tilted decks never show a leg crack.</summary>
        public const float LegTopOverlap = 0.02f;

        /// <summary>
        /// Computes vertical leg/post geometry for a belt-carrying construct (ground belt, curved belt,
        /// elevated belt, ramp, splitter, or merger). On flat maps (<see cref="WorldMap.Relief"/> is null),
        /// returns exact flat-ground leg heights with bottom at y = 0; on relief maps stretches each leg
        /// down to <c>WorldMap.HeightAt(legX, legZ) - BeltLegBurial</c>.
        /// </summary>
        public static int ComputeBeltLegs(
            WorldMap map, ConstructField field, Construct c, int inDir, Span<VerticalSupportSpec> legsOut)
        {
            bool relief = map.Relief != null;
            int level = field.BeltBaseLevel(c);
            int dir = c.Facing;
            var (vx, vz) = BeltNetwork.Dirs[dir];

            if (c.Def.Ramp)
            {
                const float run = 2f * Tile;
                bool up = BeltNetwork.RampUp(c);
                ConstructHeight.RampDeckEndpointsY(map, field, c, out float startY, out float endY);
                float backX = c.X - vx * (Tile * 0.5f);
                float backZ = c.Z - vz * (Tile * 0.5f);
                float ax = MathF.Abs(vz), az = MathF.Abs(vx);
                int count = 0;

                // Stations along the 2-tile ramp: middle & high end on flat ground; also low end when raised or sloped.
                ReadOnlySpan<float> stations = (level > 0 || relief)
                    ? stackalloc float[] { 0.06f, 0.5f, 0.94f }
                    : stackalloc float[] { 0.5f, 0.94f };

                for (int si = 0; si < stations.Length; si++)
                {
                    float t = stations[si];
                    float along = up ? t : 1f - t;
                    float deckY = startY + (endY - startY) * along;
                    float footX = backX + vx * (run * along);
                    float footZ = backZ + vz * (run * along);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        if (count >= legsOut.Length) return count;
                        float lx = footX + ax * side * 0.78f;
                        float lz = footZ + az * side * 0.78f;
                        float topY = deckY - 0.16f + (relief ? LegTopOverlap : 0f);
                        float botY = relief ? map.HeightAt(lx, lz) - BeltLegBurial : 0f;
                        // Skip low-end flat ground post when ground is right under the frame.
                        if (level == 0 && si == 0 && (!relief || topY - botY <= BeltLegBurial + 0.06f)) continue;
                        if (topY <= botY + 0.01f) continue;
                        legsOut[count++] = new VerticalSupportSpec(lx, lz, topY, botY);
                    }
                }
                return count;
            }

            sbyte turn = c.Def.Behaviour == BuildingBehaviour.Belt ? BeltNetwork.TurnOf(inDir, dir) : BeltNetwork.TurnNone;

            if (level > 0)
            {
                // Elevated belt / elevated splitter / elevated merger: 2 trestle posts stretched to ground.
                int count = 0;
                if (turn != BeltNetwork.TurnNone)
                {
                    const float half = Tile * 0.5f;
                    var (ux, uz) = BeltNetwork.Dirs[inDir & 3];
                    float px = c.X + (-ux + vx) * half;
                    float pz = c.Z + (-uz + vz) * half;
                    float dgx = -vx + ux, dgz = -vz + uz;
                    float dlen = MathF.Sqrt(dgx * dgx + dgz * dgz);
                    dgx /= dlen; dgz /= dlen;
                    ReadOnlySpan<float> radii = stackalloc float[] { 0.36f, 1.64f };
                    for (int i = 0; i < radii.Length && count < legsOut.Length; i++)
                    {
                        float lx = px + dgx * radii[i];
                        float lz = pz + dgz * radii[i];
                        float deckY = relief
                            ? ConstructHeight.SampleBeltDeckY(map, field, c.Tx, c.Tz, inDir, 0.5f, lx, lz)
                            : level * BeltNetwork.LevelHeight + BeltTop;
                        float topY = deckY - 0.16f + (relief ? LegTopOverlap : 0f);
                        float botY = relief ? map.HeightAt(lx, lz) - BeltLegBurial : 0f;
                        if (topY > botY + 0.01f) legsOut[count++] = new VerticalSupportSpec(lx, lz, topY, botY);
                    }
                    return count;
                }
                float acrossX = vz != 0 ? 1f : 0f;
                float acrossZ = vz != 0 ? 0f : 1f;
                for (int side = -1; side <= 1 && count < legsOut.Length; side += 2)
                {
                    float lx = c.X + acrossX * side * 0.82f;
                    float lz = c.Z + acrossZ * side * 0.82f;
                    float deckY = relief
                        ? ConstructHeight.SampleBeltDeckY(map, field, c.Tx, c.Tz, inDir, 0.5f, lx, lz)
                        : level * BeltNetwork.LevelHeight + BeltTop;
                    float topY = deckY - 0.16f + (relief ? LegTopOverlap : 0f);
                    float botY = relief ? map.HeightAt(lx, lz) - BeltLegBurial : 0f;
                    if (topY > botY + 0.01f) legsOut[count++] = new VerticalSupportSpec(lx, lz, topY, botY);
                }
                return count;
            }

            // Ground-level belt, splitter, or merger (level == 0).
            bool isPad = ConstructHeight.IsBeltPad(c.Def);
            float padTopY = isPad ? ConstructHeight.ConstructBaseY(map, c) : 0f;

            if (turn != BeltNetwork.TurnNone)
            {
                const float half = Tile * 0.5f;
                const float halfW = BeltWidth * 0.5f;
                var (ux, uz) = BeltNetwork.Dirs[inDir & 3];
                float px = c.X + (-ux + vx) * half;
                float pz = c.Z + (-uz + vz) * half;
                ReadOnlySpan<float> fracs = stackalloc float[] { 0.18f, 0.82f };
                ReadOnlySpan<float> radii = stackalloc float[] { half - halfW + 0.06f, half + halfW - 0.06f };
                int count = 0;
                for (int fi = 0; fi < fracs.Length; fi++)
                {
                    float theta = fracs[fi] * MathF.PI * 0.5f;
                    float cos = MathF.Cos(theta), sin = MathF.Sin(theta);
                    float radX = -vx * cos + ux * sin;
                    float radZ = -vz * cos + uz * sin;
                    for (int ri = 0; ri < radii.Length && count < legsOut.Length; ri++)
                    {
                        float lx = px + radX * radii[ri];
                        float lz = pz + radZ * radii[ri];
                        float deckY = relief
                            ? ConstructHeight.SampleBeltDeckY(map, field, c.Tx, c.Tz, inDir, fracs[fi], lx, lz)
                            : BeltTop;
                        float topY = deckY - 0.16f + (relief ? LegTopOverlap : 0f);
                        float botY = relief ? map.HeightAt(lx, lz) - BeltLegBurial : 0f;
                        if (topY > botY + 0.01f) legsOut[count++] = new VerticalSupportSpec(lx, lz, topY, botY);
                    }
                }
                return count;
            }
            else
            {
                // Straight ground belt, splitter, or merger: 4 legs under corners of the frame.
                int count = 0;
                for (int i = -1; i <= 1; i += 2)
                {
                    for (int j = -1; j <= 1; j += 2)
                    {
                        if (count >= legsOut.Length) return count;
                        float lx = c.X + i * (BeltWidth * 0.5f + 0.02f);
                        float lz = c.Z + j * 0.6f;
                        float deckY;
                        if (!relief)
                        {
                            deckY = BeltTop;
                        }
                        else if (isPad)
                        {
                            deckY = padTopY + BeltTop;
                        }
                        else
                        {
                            float fx = Math.Clamp((lx - c.Tx * Tile) / Tile, 0f, 1f);
                            float fz = Math.Clamp((lz - c.Tz * Tile) / Tile, 0f, 1f);
                            float t = dir switch { 0 => fx, 1 => fz, 2 => 1f - fx, _ => 1f - fz };
                            deckY = ConstructHeight.SampleBeltDeckY(map, field, c.Tx, c.Tz, inDir, t, lx, lz);
                        }
                        float topY = deckY - 0.16f + (relief && !isPad ? LegTopOverlap : 0f);
                        float botY = !relief ? 0f : isPad ? padTopY : map.HeightAt(lx, lz) - BeltLegBurial;
                        if (topY > botY + 0.01f) legsOut[count++] = new VerticalSupportSpec(lx, lz, topY, botY);
                    }
                }
                return count;
            }
        }

        /// <summary>
        /// Computes the small deterministic concrete pad & foundation skirt beneath a ground-level
        /// splitter or merger on sloped terrain so all ports share one deck height and no corner floats.
        /// Returns <c>HasPad == false</c> on flat maps, level plateaus, or raised splitters/mergers.
        /// </summary>
        public static BeltPadSkirtSpec ComputeBeltPadSkirt(WorldMap map, ConstructField field, Construct c) =>
            ComputeBeltPadSkirt(map, c.Def, c.Tx, c.Tz, field.BeltBaseLevel(c));

        /// <inheritdoc cref="ComputeBeltPadSkirt(WorldMap, ConstructField, Construct)"/>
        public static BeltPadSkirtSpec ComputeBeltPadSkirt(WorldMap map, BuildingDef def, int tx, int tz, int level)
        {
            if (map.Relief == null || level > 0 || !ConstructHeight.IsBeltPad(def))
                return default;
            int h00 = map.CornerHeightCm(tx, tz);
            int h10 = map.CornerHeightCm(tx + 1, tz);
            int h01 = map.CornerHeightCm(tx, tz + 1);
            int h11 = map.CornerHeightCm(tx + 1, tz + 1);
            int minCm = Math.Min(Math.Min(h00, h10), Math.Min(h01, h11));
            int maxCm = Math.Max(Math.Max(h00, h10), Math.Max(h01, h11));
            if (maxCm <= minCm) return default;
            int baseCm = ConstructHeight.TileGroundCm(map, tx, tz);
            int botCm = minCm - ConstructSeating.SkirtSinkCm;
            return new BeltPadSkirtSpec(
                hasPad: true,
                centerX: BuildRules.TileCentre(tx),
                centerZ: BuildRules.TileCentre(tz),
                sizeX: 1.72f,
                sizeZ: 1.72f,
                topY: baseCm / 100f,
                bottomY: botCm / 100f,
                minGroundY: minCm / 100f);
        }

        /// <summary>
        /// Computes tilted pneumatic glass tube segments for a pipe construct (2 half-tubes for a straight
        /// pipe, 4 stubs for a junction, 1 stub for an inlet or outlet, 0 for an underground hatch).
        /// Adjacent connected pipes meet cleanly at <c>0.5 * (yA + yB)</c> on the shared tile edge.
        /// </summary>
        public static int ComputePipeTubes(
            WorldMap map, ConstructField? field, PipeRole role, int tx, int tz, int facing, Span<PipeTubeSpec> tubesOut)
        {
            int f = facing & 3;
            int count = 0;
            switch (role)
            {
                case PipeRole.Pipe:
                    EmitPipeArm(map, field, tx, tz, f, 0f, tubesOut, ref count);
                    EmitPipeArm(map, field, tx, tz, (f + 2) & 3, 0f, tubesOut, ref count);
                    return count;
                case PipeRole.Junction:
                    for (int d = 0; d < 4; d++) EmitPipeArm(map, field, tx, tz, d, 0.30f, tubesOut, ref count);
                    return count;
                case PipeRole.Inlet:
                    EmitPipeArm(map, field, tx, tz, f, 0.30f, tubesOut, ref count);
                    return count;
                case PipeRole.Outlet:
                    EmitPipeArm(map, field, tx, tz, (f + 2) & 3, 0.30f, tubesOut, ref count);
                    return count;
                default:
                    return 0;
            }
        }

        private static void EmitPipeArm(
            WorldMap map, ConstructField? field, int tx, int tz, int dir, float fromDist,
            Span<PipeTubeSpec> tubesOut, ref int count)
        {
            if (count >= tubesOut.Length) return;
            const float half = Tile * 0.5f;
            float cx = BuildRules.TileCentre(tx);
            float cz = BuildRules.TileCentre(tz);
            float yC = ConstructHeight.PipeAxisYAt(map, tx, tz);
            var (dx, dz) = BeltNetwork.Dirs[dir];
            float sx = cx + dx * fromDist;
            float sz = cz + dz * fromDist;
            float ex = cx + dx * half;
            float ez = cz + dz * half;
            float yEnd;
            if (map.Relief == null)
            {
                yEnd = yC;
            }
            else
            {
                int nx = tx + dx, nz = tz + dz;
                if (field != null && map.InBounds(nx, nz)
                    && field.At(nx, nz) is { } nb && PipeNetwork.IsPipe(nb)
                    && PipeNetwork.Opens(nb, (dir + 2) & 3)
                    && ConstructHeight.PipesConnectVertically(map, tz * map.Cols + tx, nz * map.Cols + nx))
                {
                    yEnd = 0.5f * (yC + ConstructHeight.PipeAxisYAt(map, nx, nz));
                }
                else
                {
                    yEnd = map.HeightAt(ex, ez) + PipeAxis;
                }
            }
            float run = half - fromDist;
            float dy = yEnd - yC;
            float len = MathF.Sqrt(run * run + dy * dy);
            float pitch = MathF.Abs(dy) < 1e-5f ? 0f : MathF.Atan2(dy, run);
            tubesOut[count++] = new PipeTubeSpec(sx, yC, sz, ex, yEnd, ez, len, pitch, dir);
        }

        /// <summary>
        /// Computes the vertical pipe stand specification beneath a straight pipe at (<paramref name="tx"/>, <paramref name="tz"/>).
        /// On flat maps returns the unchanged standard stand down to y = 0; on sloped relief stretches the
        /// stand base down to <see cref="PipeStandBurial"/> below the lowest terrain point under its foot.
        /// </summary>
        public static PipeStandSpec ComputePipeStand(WorldMap map, int tx, int tz)
        {
            float cx = BuildRules.TileCentre(tx);
            float cz = BuildRules.TileCentre(tz);
            if (map.Relief == null)
                return new PipeStandSpec(cx, cz, 0f, PipeAxis - PipeRadius, 0f, isStretched: false);

            float baseY = ConstructHeight.TileGroundCm(map, tx, tz) / 100f;
            float topY = baseY + PipeAxis - PipeRadius;
            float minGround = map.HeightAt(cx, cz);
            const float footHalf = 0.25f;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    minGround = MathF.Min(minGround, map.HeightAt(cx + sx * footHalf, cz + sz * footHalf));

            int h00 = map.CornerHeightCm(tx, tz);
            int h10 = map.CornerHeightCm(tx + 1, tz);
            int h01 = map.CornerHeightCm(tx, tz + 1);
            int h11 = map.CornerHeightCm(tx + 1, tz + 1);
            bool sloped = Math.Max(Math.Max(h00, h10), Math.Max(h01, h11)) > Math.Min(Math.Min(h00, h10), Math.Min(h01, h11));
            float botY = sloped ? minGround - PipeStandBurial : baseY;
            return new PipeStandSpec(cx, cz, baseY, topY, botY, isStretched: sloped);
        }

        /// <summary>Computes the smooth 3D world pose (position, direction, slope pitch, visibility) for a pipe capsule.</summary>
        public static PipeCapsulePose ComputePipeCapsulePose(
            WorldMap map, ConstructField constructs, PipeNetwork pipes, PipeCapsule cap, float ahead)
        {
            pipes.PointAt3D(cap, ahead, out float x, out float y, out float z, out int dir, out float pitch, out int tile);
            var under = constructs.At(tile % map.Cols, tile / map.Cols);
            bool hidden = under != null && under.Def.PipeRole == PipeRole.Underground;
            return new PipeCapsulePose(x, y, z, dir, pitch, hidden);
        }
    }
}
