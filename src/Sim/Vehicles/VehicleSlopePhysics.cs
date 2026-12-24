using System;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim.Vehicles
{
    /// <summary>
    /// Per-vehicle terrain grade and wheel-footprint physics constants for land vehicles (pure C#,
    /// keeping <c>content/vehicles/vehicles.json</c> and content hash <c>a25eccb5</c> unchanged).
    /// </summary>
    public readonly struct VehicleGradeProfile
    {
        /// <summary>Maximum climbable slope as rise/run (<c>tan(angle)</c>), strictly &lt;= <see cref="VehicleSlopePhysics.CliffGrade"/> (0.70).</summary>
        public readonly float MaxClimbGrade;
        /// <summary>Whole-centimetre 2 m tile step threshold corresponding to <see cref="MaxClimbGrade"/>.</summary>
        public readonly int MaxClimbCm;
        /// <summary>Linear uphill top-speed penalty per unit grade (e.g. 1.10 slows by 11% on a 10% grade).</summary>
        public readonly float UphillPenalty;
        /// <summary>Minimum uphill speed multiplier while climbing within <see cref="MaxClimbGrade"/>.</summary>
        public readonly float MinUphillScale;
        /// <summary>Linear downhill speed boost per unit negative grade.</summary>
        public readonly float DownhillBonus;
        /// <summary>Maximum downhill top-speed multiplier cap.</summary>
        public readonly float MaxDownhillScale;
        /// <summary>Half-wheelbase in metres (centre to front/rear axle) used for forward grade and pitch sampling.</summary>
        public readonly float HalfWheelbase;
        /// <summary>Half-track width in metres (centre to left/right wheels) used for cross-slope roll sampling.</summary>
        public readonly float HalfTrack;

        public VehicleGradeProfile(
            float maxClimbGrade,
            float uphillPenalty,
            float minUphillScale,
            float downhillBonus,
            float maxDownhillScale,
            float halfWheelbase,
            float halfTrack)
        {
            MaxClimbGrade = maxClimbGrade;
            MaxClimbCm = (int)MathF.Floor(maxClimbGrade * PlayableRelief.TileSizeCm + 1e-4f);
            UphillPenalty = uphillPenalty;
            MinUphillScale = minUphillScale;
            DownhillBonus = downhillBonus;
            MaxDownhillScale = maxDownhillScale;
            HalfWheelbase = halfWheelbase;
            HalfTrack = halfTrack;
        }
    }

    /// <summary>
    /// Shared deterministic land-vehicle terrain following, grade speed scaling, and per-vehicle
    /// max-grade / cliff blocking (V-11). Used identically by server <see cref="PlayerMovement"/>,
    /// client prediction, and NPC drivers (<see cref="SimWorld"/>) so server and client stay in
    /// lockstep with zero reconciliation jitter on slopes. Water vehicles (<see cref="VehicleDef.OnWater"/>)
    /// and flat maps (<see cref="WorldMap.Relief"/> == null) fast-path out with zero behavioural change.
    /// </summary>
    public static class VehicleSlopePhysics
    {
        /// <summary>Cliff slope threshold (<c>0.70</c>, ~35°, <see cref="IslandTerrain.CliffSlopeCm"/> = 140 cm over 2 m).</summary>
        public const float CliffGrade = IslandTerrain.CliffSlopeCm / (SimConstants.TileSize * 100f);

        private const float GradeEps = 1e-3f;
        private const float HeightEps = 1e-6f;

        /// <summary>Bike: nimble light vehicle; climbs up to 45% (~24.2°, 90 cm / 2 m tile).</summary>
        public static readonly VehicleGradeProfile BikeProfile = new VehicleGradeProfile(
            maxClimbGrade: 0.45f,
            uphillPenalty: 1.10f,
            minUphillScale: 0.45f,
            downhillBonus: 0.50f,
            maxDownhillScale: 1.15f,
            halfWheelbase: 0.55f,
            halfTrack: 0.35f);

        /// <summary>Mail Truck: heavy cargo van; climbs up to 30% (~16.7°, 60 cm / 2 m tile, clearing all 10% roads and 15° depot pads).</summary>
        public static readonly VehicleGradeProfile MailTruckProfile = new VehicleGradeProfile(
            maxClimbGrade: 0.30f,
            uphillPenalty: 1.50f,
            minUphillScale: 0.45f,
            downhillBonus: 0.40f,
            maxDownhillScale: 1.12f,
            halfWheelbase: 1.00f,
            halfTrack: 0.78f);

        private static readonly (float X, float Z)[] CircleProbes =
        {
            (1f, 0f), (-1f, 0f), (0f, 1f), (0f, -1f),
            (0.70710678f, 0.70710678f), (-0.70710678f, 0.70710678f),
            (0.70710678f, -0.70710678f), (-0.70710678f, -0.70710678f),
        };

        /// <summary>Returns the deterministic grade profile for a land <see cref="VehicleDef"/>.</summary>
        public static VehicleGradeProfile ProfileOf(VehicleDef def)
        {
            if (def.OnWater) return default;
            if (string.Equals(def.Id, "bike", StringComparison.Ordinal)) return BikeProfile;
            if (string.Equals(def.Id, "mail_truck", StringComparison.Ordinal)) return MailTruckProfile;
            if (def.BodyOffset > 0f)
            {
                return new VehicleGradeProfile(
                    maxClimbGrade: MailTruckProfile.MaxClimbGrade,
                    uphillPenalty: MailTruckProfile.UphillPenalty,
                    minUphillScale: MailTruckProfile.MinUphillScale,
                    downhillBonus: MailTruckProfile.DownhillBonus,
                    maxDownhillScale: MailTruckProfile.MaxDownhillScale,
                    halfWheelbase: MathF.Max(0.75f, def.BodyOffset * 0.85f),
                    halfTrack: MathF.Max(0.45f, def.Radius * 1.4f));
            }
            return BikeProfile;
        }

        /// <summary>True when (<paramref name="x"/>, <paramref name="z"/>) lies on a built Vehicle Depot's flat concrete pad.</summary>
        public static bool IsOnDepotPad(ConstructField? constructs, float x, float z, out Construct? depot)
        {
            if (constructs != null)
            {
                int tx = (int)MathF.Floor(x / SimConstants.TileSize);
                int tz = (int)MathF.Floor(z / SimConstants.TileSize);
                if (constructs.At(tx, tz) is { Def.IsVehicleDepot: true } found)
                {
                    depot = found;
                    return true;
                }
            }
            depot = null;
            return false;
        }

        /// <summary>
        /// Authoritative sim ground Y for a vehicle at (<paramref name="x"/>, <paramref name="z"/>):
        /// 0 on water or flat maps, deterministic depot pad height on a Vehicle Depot pad, and
        /// <see cref="WorldMap.HeightAt"/> on sloped land.
        /// </summary>
        public static float GroundY(WorldMap map, ConstructField? constructs, VehicleDef def, float x, float z)
        {
            if (def.OnWater || map.Relief == null) return 0f;
            if (IsOnDepotPad(constructs, x, z, out var depot))
                return ConstructHeight.ConstructBaseY(map, depot!);
            return map.HeightAt(x, z);
        }

        /// <summary>
        /// Deterministic forward terrain grade (<c>dh / ds</c>, positive uphill, negative downhill)
        /// sampled across the vehicle's wheelbase along unit heading (<paramref name="headX"/>, <paramref name="headZ"/>).
        /// Returns 0 for water vehicles, flat maps, or Vehicle Depot pads.
        /// </summary>
        public static float ForwardGrade(
            WorldMap map, ConstructField? constructs, VehicleDef def,
            float x, float z, float headX, float headZ)
        {
            if (def.OnWater || map.Relief == null) return 0f;
            if (IsOnDepotPad(constructs, x, z, out _)) return 0f;
            float lenSq = headX * headX + headZ * headZ;
            if (lenSq < 1e-8f) return 0f;
            float inv = 1f / MathF.Sqrt(lenSq);
            float hx = headX * inv, hz = headZ * inv;
            float halfSpan = MathF.Min(ProfileOf(def).HalfWheelbase, def.BodyOffset + def.Radius);
            float maxX = map.WidthM, maxZ = map.DepthM;
            float fx = Math.Clamp(x + hx * halfSpan, 0f, maxX);
            float fz = Math.Clamp(z + hz * halfSpan, 0f, maxZ);
            float bx = Math.Clamp(x - hx * halfSpan, 0f, maxX);
            float bz = Math.Clamp(z - hz * halfSpan, 0f, maxZ);
            float dist = MathF.Sqrt((fx - bx) * (fx - bx) + (fz - bz) * (fz - bz));
            if (dist < 1e-4f) return 0f;
            float hFront = map.Relief.ExactHeightAt(fx, fz);
            float hBack = map.Relief.ExactHeightAt(bx, bz);
            return (hFront - hBack) / dist;
        }

        /// <summary>
        /// Deterministic speed multiplier for a vehicle travelling along forward terrain grade <paramref name="grade"/>:
        /// exact 1 on flat ground or water, smooth reduction uphill up to <see cref="VehicleGradeProfile.MaxClimbGrade"/>,
        /// 0 above <see cref="VehicleGradeProfile.MaxClimbGrade"/>, and a small safely capped boost downhill.
        /// </summary>
        public static float GradeSpeedMultiplier(VehicleDef def, float grade)
        {
            if (def.OnWater || float.IsNaN(grade) || float.IsInfinity(grade)) return 1f;
            if (MathF.Abs(grade) <= 1e-5f) return 1f;
            var p = ProfileOf(def);
            if (grade > 0f)
            {
                if (grade > p.MaxClimbGrade + GradeEps) return 0f;
                return MathF.Max(p.MinUphillScale, 1f - grade * p.UphillPenalty);
            }
            return MathF.Min(p.MaxDownhillScale, 1f + (-grade) * p.DownhillBonus);
        }

        /// <summary>
        /// Enforces per-vehicle maximum climbable slope (<see cref="VehicleGradeProfile.MaxClimbGrade"/>)
        /// and cliff blocking (<see cref="CliffGrade"/> / <see cref="WorldMap.IsCliff"/>) for land vehicles,
        /// checking centre as well as nose and tail circles when <see cref="VehicleDef.BodyOffset"/> &gt; 0.
        /// Pushes out along the terrain contour normal so diagonal approaches slide cleanly without snagging,
        /// while permitting downhill travel on non-cliff slopes (&lt;= 0.70). Returns true if any terrain push occurred.
        /// </summary>
        public static bool ResolveTerrainSlope(
            float prevX, float prevZ,
            float prevHeadX, float prevHeadZ,
            float headX, float headZ,
            ref float x, ref float z,
            WorldMap map, VehicleDef def, ConstructField? constructs,
            bool resolveSolidCollisions = true)
        {
            if (def.OnWater) return false;
            var relief = map.Relief;
            if (relief == null) return false;

            var profile = ProfileOf(def);
            float r = def.Radius;
            float off = def.BodyOffset;
            float reach = r + off;
            if (!HasNearbySteepTile(relief, x, z, reach, profile.MaxClimbCm)
                && !HasNearbySteepTile(relief, prevX, prevZ, reach, profile.MaxClimbCm))
                return false;

            if (prevHeadX == 0f && prevHeadZ == 0f) { prevHeadX = headX; prevHeadZ = headZ; }
            float moveDx = x - prevX, moveDz = z - prevZ;
            float moveLenSq = moveDx * moveDx + moveDz * moveDz;
            bool hasMoveDir = moveLenSq > 1e-10f;
            float moveDirX = 0f, moveDirZ = 0f;
            if (hasMoveDir)
            {
                float inv = 1f / MathF.Sqrt(moveLenSq);
                moveDirX = moveDx * inv;
                moveDirZ = moveDz * inv;
            }

            bool pushed = false;
            for (int iter = 0; iter < 3; iter++)
            {
                float bestPush = 0f, bestDirX = 0f, bestDirZ = 0f;
                TestVehicleBody(
                    relief, constructs, profile.MaxClimbGrade, r, off,
                    prevX, prevZ, prevHeadX, prevHeadZ,
                    x, z, headX, headZ,
                    hasMoveDir, moveDirX, moveDirZ,
                    ref bestPush, ref bestDirX, ref bestDirZ);

                if (bestPush <= 0f) break;
                x += bestDirX * bestPush;
                z += bestDirZ * bestPush;
                if (resolveSolidCollisions)
                    ResolveVehicleSolid(ref x, ref z, map, def, constructs, headX, headZ);
                pushed = true;
                if (!HasNearbySteepTile(relief, x, z, reach, profile.MaxClimbCm))
                    break;
            }

            // Acute wedge fallback (solid wall + cliff/over-grade corner): if still penetrating, hold previous valid pose.
            if (pushed && HasBlockedVehicleBody(
                relief, constructs, profile.MaxClimbGrade, r, off,
                prevX, prevZ, prevHeadX, prevHeadZ,
                x, z, headX, headZ))
            {
                x = prevX;
                z = prevZ;
                if (resolveSolidCollisions)
                    ResolveVehicleSolid(ref x, ref z, map, def, constructs, headX, headZ);
            }

            return pushed;
        }

        private static void ResolveVehicleSolid(
            ref float x, ref float z, WorldMap map, VehicleDef def, ConstructField? constructs, float hx, float hz)
        {
            float feetY = GroundY(map, constructs, def, x, z);
            PlayerMovement.ResolveCollisions(ref x, ref z, feetY, map, def.Radius, constructs, boat: false);
            float off = def.BodyOffset;
            if (off > 0f && (hx != 0f || hz != 0f))
            {
                for (int end = 1; end >= -1; end -= 2)
                {
                    float ex = x + hx * off * end, ez = z + hz * off * end;
                    float px = ex, pz = ez;
                    PlayerMovement.ResolveCollisions(ref px, ref pz, feetY, map, def.Radius, constructs, boat: false);
                    x += px - ex;
                    z += pz - ez;
                }
            }
        }

        private static void TestVehicleBody(
            PlayableRelief relief, ConstructField? constructs, float maxClimbGrade, float r, float off,
            float prevX, float prevZ, float prevHx, float prevHz,
            float curX, float curZ, float curHx, float curHz,
            bool hasMoveDir, float moveDirX, float moveDirZ,
            ref float bestPush, ref float bestDirX, ref float bestDirZ)
        {
            TestCircle(relief, constructs, maxClimbGrade, r, prevX, prevZ, curX, curZ,
                hasMoveDir, moveDirX, moveDirZ, ref bestPush, ref bestDirX, ref bestDirZ);
            if (off > 0f && (curHx != 0f || curHz != 0f))
            {
                TestCircle(relief, constructs, maxClimbGrade, r,
                    prevX + prevHx * off, prevZ + prevHz * off,
                    curX + curHx * off, curZ + curHz * off,
                    hasMoveDir, moveDirX, moveDirZ, ref bestPush, ref bestDirX, ref bestDirZ);
                TestCircle(relief, constructs, maxClimbGrade, r,
                    prevX - prevHx * off, prevZ - prevHz * off,
                    curX - curHx * off, curZ - curHz * off,
                    hasMoveDir, moveDirX, moveDirZ, ref bestPush, ref bestDirX, ref bestDirZ);
            }
        }

        private static void TestCircle(
            PlayableRelief relief, ConstructField? constructs, float maxClimbGrade, float r,
            float prevCx, float prevCz, float curCx, float curCz,
            bool hasMoveDir, float moveDirX, float moveDirZ,
            ref float bestPush, ref float bestDirX, ref float bestDirZ)
        {
            TestProbe(relief, constructs, maxClimbGrade, r, prevCx, prevCz, curCx, curCz, ref bestPush, ref bestDirX, ref bestDirZ);
            for (int i = 0; i < CircleProbes.Length; i++)
            {
                var (ox, oz) = CircleProbes[i];
                float dx = ox * r, dz = oz * r;
                TestProbe(relief, constructs, maxClimbGrade, r, prevCx + dx, prevCz + dz, curCx + dx, curCz + dz, ref bestPush, ref bestDirX, ref bestDirZ);
            }
            if (hasMoveDir)
            {
                float dx = moveDirX * r, dz = moveDirZ * r;
                TestProbe(relief, constructs, maxClimbGrade, r, prevCx + dx, prevCz + dz, curCx + dx, curCz + dz, ref bestPush, ref bestDirX, ref bestDirZ);
            }
        }

        private static bool HasBlockedVehicleBody(
            PlayableRelief relief, ConstructField? constructs, float maxClimbGrade, float r, float off,
            float prevX, float prevZ, float prevHx, float prevHz,
            float curX, float curZ, float curHx, float curHz)
        {
            if (HasBlockedCircle(relief, constructs, maxClimbGrade, r, prevX, prevZ, curX, curZ)) return true;
            if (off > 0f && (curHx != 0f || curHz != 0f))
            {
                if (HasBlockedCircle(relief, constructs, maxClimbGrade, r,
                    prevX + prevHx * off, prevZ + prevHz * off,
                    curX + curHx * off, curZ + curHz * off))
                    return true;
                if (HasBlockedCircle(relief, constructs, maxClimbGrade, r,
                    prevX - prevHx * off, prevZ - prevHz * off,
                    curX - curHx * off, curZ - curHz * off))
                    return true;
            }
            return false;
        }

        private static bool HasBlockedCircle(
            PlayableRelief relief, ConstructField? constructs, float maxClimbGrade, float r,
            float prevCx, float prevCz, float curCx, float curCz)
        {
            if (IsProbeBlocked(relief, constructs, maxClimbGrade, prevCx, prevCz, curCx, curCz, out _, out _, out _, out _, out _))
                return true;
            for (int i = 0; i < CircleProbes.Length; i++)
            {
                var (ox, oz) = CircleProbes[i];
                float dx = ox * r, dz = oz * r;
                if (IsProbeBlocked(relief, constructs, maxClimbGrade, prevCx + dx, prevCz + dz, curCx + dx, curCz + dz, out _, out _, out _, out _, out _))
                    return true;
            }
            return false;
        }

        private static bool IsProbeBlocked(
            PlayableRelief relief, ConstructField? constructs, float maxClimbGrade,
            float prevPx, float prevPz, float curPx, float curPz,
            out float prevH, out float curH, out float pushDirX, out float pushDirZ, out float slope)
        {
            prevH = curH = pushDirX = pushDirZ = slope = 0f;
            if (IsOnDepotPad(constructs, curPx, curPz, out _)) return false;

            prevH = relief.ExactHeightAt(prevPx, prevPz);
            curH = relief.ExactHeightAt(curPx, curPz);

            // 1. Uphill into an over-grade slope (> vehicle MaxClimbGrade) or cliff (> 0.70): push downhill.
            if (curH > prevH + HeightEps)
            {
                float minSlope = relief.MinSlopeAt(curPx, curPz, out float gx, out float gz, out slope);
                if (minSlope > maxClimbGrade + GradeEps && slope > 1e-4f)
                {
                    pushDirX = -gx / slope;
                    pushDirZ = -gz / slope;
                    return true;
                }
                return false;
            }

            // 2. Downhill off a cliff face (> 0.70 / CliffSlopeCm) from non-cliff ground: push back uphill onto rim.
            if (curH < prevH - HeightEps)
            {
                float minSlope = relief.MinSlopeAt(curPx, curPz, out float gx, out float gz, out slope);
                if (minSlope > CliffGrade + GradeEps && slope > 1e-4f)
                {
                    float prevMinSlope = relief.MinSlopeAt(prevPx, prevPz, out _, out _, out _);
                    if (prevMinSlope <= CliffGrade + GradeEps)
                    {
                        pushDirX = gx / slope;
                        pushDirZ = gz / slope;
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsShiftedPointBlocked(
            PlayableRelief relief, ConstructField? constructs, float maxClimbGrade,
            float prevH, bool isCliffDrop, float px, float pz)
        {
            if (IsOnDepotPad(constructs, px, pz, out _)) return false;
            float h = relief.ExactHeightAt(px, pz);
            if (!isCliffDrop)
            {
                if (h <= prevH + HeightEps) return false;
                return relief.MinSlopeAt(px, pz, out _, out _, out _) > maxClimbGrade + GradeEps;
            }
            if (h >= prevH - HeightEps) return false;
            return relief.MinSlopeAt(px, pz, out _, out _, out _) > CliffGrade + GradeEps;
        }

        private static void TestProbe(
            PlayableRelief relief, ConstructField? constructs, float maxClimbGrade, float r,
            float prevPx, float prevPz, float curPx, float curPz,
            ref float bestPush, ref float bestDirX, ref float bestDirZ)
        {
            if (!IsProbeBlocked(relief, constructs, maxClimbGrade, prevPx, prevPz, curPx, curPz,
                out float prevH, out float curH, out float dirX, out float dirZ, out float slope))
                return;

            bool isCliffDrop = curH < prevH;
            float tHi = MathF.Min(MathF.Abs(curH - prevH) / slope + 0.01f, r + 0.75f);
            if (IsShiftedPointBlocked(relief, constructs, maxClimbGrade, prevH, isCliffDrop, curPx + dirX * tHi, curPz + dirZ * tHi))
                tHi = MathF.Min(tHi * 2f, r + 1.5f);

            float tLo = 0f;
            for (int b = 0; b < 7; b++)
            {
                float mid = 0.5f * (tLo + tHi);
                if (IsShiftedPointBlocked(relief, constructs, maxClimbGrade, prevH, isCliffDrop, curPx + dirX * mid, curPz + dirZ * mid))
                    tLo = mid;
                else
                    tHi = mid;
            }

            if (tHi > bestPush)
            {
                bestPush = tHi;
                bestDirX = dirX;
                bestDirZ = dirZ;
            }
        }

        private static bool HasNearbySteepTile(PlayableRelief relief, float x, float z, float reach, int limitCm)
        {
            if (relief.Cols <= 0 || relief.Rows <= 0) return false;
            const float tile = SimConstants.TileSize;
            int minTx = Math.Clamp((int)MathF.Floor((x - reach) / tile), 0, relief.Cols - 1);
            int maxTx = Math.Clamp((int)MathF.Floor((x + reach) / tile), 0, relief.Cols - 1);
            int minTz = Math.Clamp((int)MathF.Floor((z - reach) / tile), 0, relief.Rows - 1);
            int maxTz = Math.Clamp((int)MathF.Floor((z + reach) / tile), 0, relief.Rows - 1);
            for (int tz = minTz; tz <= maxTz; tz++)
                for (int tx = minTx; tx <= maxTx; tx++)
                    if (relief.TileHasSlopeAboveCm(tx, tz, limitCm)) return true;
            return false;
        }
    }
}
