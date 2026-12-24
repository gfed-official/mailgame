using System;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim.Vehicles
{
    /// <summary>
    /// Pitch and roll angles in radians for a vehicle in Godot's right-handed Y-up / YXZ Euler
    /// convention (<c>Rotation = (Pitch, Yaw, Roll)</c>, where yaw 0 faces <c>−Z</c> and right is <c>+X</c>).
    /// Positive <see cref="Pitch"/> tilts the nose up (uphill); negative tilts the nose down (downhill).
    /// Positive <see cref="Roll"/> lifts the right side / leans the body left (right ground higher than left).
    /// </summary>
    public readonly struct VehicleTilt
    {
        public readonly float Pitch;
        public readonly float Roll;

        public VehicleTilt(float pitch, float roll)
        {
            Pitch = pitch;
            Roll = roll;
        }

        public static readonly VehicleTilt Zero = new VehicleTilt(0f, 0f);
    }

    /// <summary>
    /// Pure-C# deterministic pitch/roll and visual ground-seating calculations for vehicles on terrain
    /// (V-11). Lives in <see cref="PerformativeMail.Sim.Vehicles"/> with zero engine dependencies so
    /// both Client <c>VehiclesView</c> and unit tests (<c>Net.Tests</c>/<c>Sim.Tests</c>) call the exact
    /// same math. Water vehicles always return level <see cref="VehicleTilt.Zero"/> so boats stay level
    /// at BasinLevel and are never tilted by underwater terrain.
    /// </summary>
    public static class VehicleOrientation
    {
        /// <summary>Maximum visual tilt magnitude in radians (~40°), preventing flips on extreme synthetic geometry.</summary>
        public const float MaxTiltRadians = 0.70f;

        /// <summary>Default exponential smoothing rate (1/s) for pitch and roll.</summary>
        public const float DefaultSmoothRate = 12f;

        /// <summary>Default rate limit (rad/s) for tilt smoothing so sudden creases never snap.</summary>
        public const float DefaultMaxRateRadPerSec = 4.5f;

        /// <summary>Maximum downward drop below centre ground height on sharp convex crests so chassis never clips terrain.</summary>
        private const float MaxCrestSink = 0.12f;

        /// <summary>
        /// Computes exact Godot YXZ <see cref="VehicleTilt"/> (<see cref="VehicleTilt.Pitch"/>, <see cref="VehicleTilt.Roll"/>)
        /// from a terrain surface normal (<paramref name="nx"/>, <paramref name="ny"/>, <paramref name="nz"/>)
        /// and vehicle <paramref name="heading"/> (radians, 0 along <c>−Z</c>).
        /// Satisfies <c>Ry(heading) * Rx(pitch) * Rz(roll) * (0, 1, 0) == normalize(nx, ny, nz)</c>.
        /// </summary>
        public static VehicleTilt FromNormal(float nx, float ny, float nz, float heading)
        {
            if (!IsFinite(nx) || !IsFinite(ny) || !IsFinite(nz) || !IsFinite(heading) || ny <= 1e-4f)
                return VehicleTilt.Zero;
            Vehicle.Forward(heading, out float fx, out float fz);
            // Right = Forward × Up = (-fz, 0, fx) = (cos(heading), 0, -sin(heading)).
            float rx = -fz, rz = fx;
            float nF = nx * fx + nz * fz;
            float nR = nx * rx + nz * rz;
            float pitch = MathF.Atan2(-nF, ny);
            float roll = MathF.Atan2(-nR, MathF.Sqrt(ny * ny + nF * nF));
            return ClampTilt(pitch, roll);
        }

        /// <summary>
        /// Computes exact Godot YXZ <see cref="VehicleTilt"/> from forward terrain grade <paramref name="gradeForward"/>
        /// (<c>dh/ds</c> along heading, positive uphill) and cross-slope grade <paramref name="gradeRight"/>
        /// (<c>dh/ds</c> along right axis, positive when right ground is higher than left).
        /// </summary>
        public static VehicleTilt FromGrades(float gradeForward, float gradeRight)
        {
            if (!IsFinite(gradeForward) || !IsFinite(gradeRight)) return VehicleTilt.Zero;
            if (MathF.Abs(gradeForward) <= 1e-6f && MathF.Abs(gradeRight) <= 1e-6f) return VehicleTilt.Zero;
            float pitch = MathF.Atan(gradeForward);
            float roll = MathF.Atan2(gradeRight, MathF.Sqrt(1f + gradeForward * gradeForward));
            return ClampTilt(pitch, roll);
        }

        /// <summary>
        /// Computes target visual pitch and roll for a vehicle at (<paramref name="x"/>, <paramref name="z"/>)
        /// facing <paramref name="heading"/> by sampling its 4 wheel-contact heights on <paramref name="map"/>.
        /// Returns <see cref="VehicleTilt.Zero"/> for water vehicles, flat maps, or vehicles seated on a
        /// level Vehicle Depot pad (preserving V-08 depot pad seating).
        /// </summary>
        public static VehicleTilt ComputeTarget(
            WorldMap map, ConstructField? constructs, VehicleDef def,
            float x, float z, float heading)
        {
            ComputeTargetPose(map, constructs, def, x, z, heading, out var tilt, out _);
            return tilt;
        }

        /// <summary>
        /// Computes both target visual <paramref name="tilt"/> (pitch &amp; roll in radians) and wheel-seated
        /// visual ground height <paramref name="groundY"/> for a vehicle at (<paramref name="x"/>, <paramref name="z"/>).
        /// For water vehicles returns <see cref="VehicleTilt.Zero"/> and <c>groundY = 0</c> (callers render boats
        /// at <c>IslandView.BasinLevel</c>). For vehicles on a Vehicle Depot pad returns <see cref="VehicleTilt.Zero"/>
        /// and <see cref="ConstructHeight.ConstructBaseY(WorldMap, Construct)"/>.
        /// </summary>
        public static void ComputeTargetPose(
            WorldMap map, ConstructField? constructs, VehicleDef def,
            float x, float z, float heading,
            out VehicleTilt tilt, out float groundY)
        {
            if (def.OnWater)
            {
                tilt = VehicleTilt.Zero;
                groundY = 0f;
                return;
            }
            var relief = map.Relief;
            if (relief == null || map.Cols <= 0 || map.Rows <= 0)
            {
                tilt = VehicleTilt.Zero;
                groundY = 0f;
                return;
            }
            if (VehicleSlopePhysics.IsOnDepotPad(constructs, x, z, out var depot))
            {
                tilt = VehicleTilt.Zero;
                groundY = ConstructHeight.ConstructBaseY(map, depot!);
                return;
            }
            if (!IsFinite(x) || !IsFinite(z) || !IsFinite(heading))
            {
                tilt = VehicleTilt.Zero;
                groundY = 0f;
                return;
            }

            var profile = VehicleSlopePhysics.ProfileOf(def);
            Vehicle.Forward(heading, out float fx, out float fz);
            float rx = -fz, rz = fx;
            float wb = profile.HalfWheelbase;
            float tr = profile.HalfTrack;
            float maxX = map.WidthM, maxZ = map.DepthM;

            // 4 symmetric wheel-contact probes (FL, FR, RL, RR) clamped cleanly to map bounds.
            float flX = Math.Clamp(x + fx * wb - rx * tr, 0f, maxX), flZ = Math.Clamp(z + fz * wb - rz * tr, 0f, maxZ);
            float frX = Math.Clamp(x + fx * wb + rx * tr, 0f, maxX), frZ = Math.Clamp(z + fz * wb + rz * tr, 0f, maxZ);
            float rlX = Math.Clamp(x - fx * wb - rx * tr, 0f, maxX), rlZ = Math.Clamp(z - fz * wb - rz * tr, 0f, maxZ);
            float rrX = Math.Clamp(x - fx * wb + rx * tr, 0f, maxX), rrZ = Math.Clamp(z - fz * wb + rz * tr, 0f, maxZ);

            float hFL = relief.ExactHeightAt(flX, flZ);
            float hFR = relief.ExactHeightAt(frX, frZ);
            float hRL = relief.ExactHeightAt(rlX, rlZ);
            float hRR = relief.ExactHeightAt(rrX, rrZ);

            float frontX = 0.5f * (flX + frX), frontZ = 0.5f * (flZ + frZ);
            float rearX = 0.5f * (rlX + rrX), rearZ = 0.5f * (rlZ + rrZ);
            float rightX = 0.5f * (frX + rrX), rightZ = 0.5f * (frZ + rrZ);
            float leftX = 0.5f * (flX + rlX), leftZ = 0.5f * (flZ + rlZ);

            float distFB = MathF.Sqrt((frontX - rearX) * (frontX - rearX) + (frontZ - rearZ) * (frontZ - rearZ));
            float distRL = MathF.Sqrt((rightX - leftX) * (rightX - leftX) + (rightZ - leftZ) * (rightZ - leftZ));

            if (distFB < 1e-4f || distRL < 1e-4f)
            {
                var (nx, ny, nz) = map.NormalAt(x, z);
                tilt = FromNormal(nx, ny, nz, heading);
                groundY = relief.ExactHeightAt(x, z);
                return;
            }

            float hFront = 0.5f * (hFL + hFR);
            float hRear = 0.5f * (hRL + hRR);
            float hRight = 0.5f * (hFR + hRR);
            float hLeft = 0.5f * (hFL + hRL);

            float gradeF = (hFront - hRear) / distFB;
            float gradeR = (hRight - hLeft) / distRL;
            tilt = FromGrades(gradeF, gradeR);

            float centerH = relief.ExactHeightAt(x, z);
            float wheelMean = 0.25f * (hFL + hFR + hRL + hRR);
            groundY = MathF.Max(wheelMean, centerH - MaxCrestSink);
        }

        /// <summary>
        /// Deterministic exponential + rate-limited smoothing from <paramref name="current"/> toward
        /// <paramref name="target"/> over frame delta <paramref name="dt"/> seconds.
        /// </summary>
        public static VehicleTilt Smooth(
            VehicleTilt current, VehicleTilt target, float dt,
            float smoothRate = DefaultSmoothRate, float maxRate = DefaultMaxRateRadPerSec)
        {
            if (dt <= 0f || !IsFinite(dt)) return current;
            float alpha = 1f - MathF.Exp(-smoothRate * dt);
            float maxStep = maxRate * dt;
            float dp = Math.Clamp((target.Pitch - current.Pitch) * alpha, -maxStep, maxStep);
            float dr = Math.Clamp((target.Roll - current.Roll) * alpha, -maxStep, maxStep);
            float nextP = current.Pitch + dp;
            float nextR = current.Roll + dr;
            if (MathF.Abs(target.Pitch - nextP) < 1e-5f) nextP = target.Pitch;
            if (MathF.Abs(target.Roll - nextR) < 1e-5f) nextR = target.Roll;
            return new VehicleTilt(nextP, nextR);
        }

        private static VehicleTilt ClampTilt(float pitch, float roll) => new VehicleTilt(
            Math.Clamp(pitch, -MaxTiltRadians, MaxTiltRadians),
            Math.Clamp(roll, -MaxTiltRadians, MaxTiltRadians));

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
