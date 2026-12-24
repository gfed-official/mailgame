using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Vehicles;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim.Players
{
    /// <summary>The predicted part of a player: everything <see cref="PlayerMovement.Step"/> reads and writes.</summary>
    public struct PlayerMoveState
    {
        public float X, Y, Z;
        public float VelY;
        public bool Grounded;
        public ushort Yaw;
        /// <summary>Spent stamina: 0 fresh, 1 exhausted (so that a default state is a rested carrier).</summary>
        public float Fatigue;
        /// <summary>Ran the stamina out: no sprinting until part of it is back.</summary>
        public bool Winded;
        /// <summary>Down until the respawn (doc 05 §1.1); a dead carrier does not move.</summary>
        public bool Dead;
        /// <summary>
        /// On foot: 0. In the saddle: the ridden vehicle's index in ContentDb.Vehicles + 1 (doc 04
        /// §3.1). Only the server puts a carrier on a vehicle; getting off (the jump key) is part of
        /// the step, so the rider's client predicts it.
        /// </summary>
        public byte Ride;
        /// <summary>How fast the vehicle rolls, m/s, along <see cref="HeadX"/>, <see cref="HeadZ"/>.</summary>
        public float RideSpeed;
        /// <summary>The way the vehicle points, a unit vector on the ground; (0, 0) before it has pointed anywhere.</summary>
        public float HeadX, HeadZ;
        /// <summary>
        /// The boat ridden has run its tank dry (design choice 113): it drifts to a stop and its
        /// skipper stays aboard. Only the server sets it, from the boat's fuel.
        /// </summary>
        public bool Becalmed;
        /// <summary>The jump key was down the tick before: an air jump wants a fresh press.</summary>
        public bool JumpHeld;
        /// <summary>The air jump of this time off the ground is spent (doc 10 §4.1 Bunny Hop).</summary>
        public bool AirJumped;

        public float Stamina => 1f - Fatigue;
        public bool Riding => Ride != 0;
    }

    /// <summary>Movement tunables (doc 11 / balance.json).</summary>
    public readonly struct MoveConstants
    {
        public readonly float WalkSpeed, SprintSpeed, JumpHeight, Gravity, Radius;
        /// <summary>Fatigue gained per tick of sprinting and lost per tick of anything else.</summary>
        public readonly float FatiguePerTick, RecoveryPerTick;
        /// <summary>A winded carrier may sprint again once this much stamina is back.</summary>
        public readonly float RecoverFraction;
        /// <summary>What can be ridden, in the order of ContentDb.Vehicles; empty where nothing is.</summary>
        public readonly IReadOnlyList<VehicleDef> Vehicles;

        public MoveConstants(float walk, float sprint, float jumpHeight, float gravity, float radius,
            float staminaSeconds = 0f, float staminaRegenSeconds = 0f, float recoverFraction = 0.2f,
            IReadOnlyList<VehicleDef>? vehicles = null)
        {
            Vehicles = vehicles ?? Array.Empty<VehicleDef>();
            WalkSpeed = walk; SprintSpeed = sprint; JumpHeight = jumpHeight; Gravity = gravity; Radius = radius;
            FatiguePerTick = staminaSeconds > 0f ? SimConstants.TickDt / staminaSeconds : 0f;
            RecoveryPerTick = staminaRegenSeconds > 0f ? SimConstants.TickDt / staminaRegenSeconds : 1f;
            RecoverFraction = recoverFraction;
        }

        public static MoveConstants From(Balance b) => new MoveConstants(
            b.GetFloat("walkSpeed"), b.GetFloat("sprintSpeed"), b.GetFloat("jumpHeight"),
            b.GetFloat("gravity"), b.GetFloat("playerRadius"),
            b.GetFloat("staminaSeconds"), b.GetFloat("staminaRegenSeconds"), b.GetFloat("staminaRecoverFraction"));

        /// <summary>The balance's movement and the content's vehicles: what the server and a client step with.</summary>
        public static MoveConstants From(ContentDb content)
        {
            var b = content.Balance;
            return new MoveConstants(
                b.GetFloat("walkSpeed"), b.GetFloat("sprintSpeed"), b.GetFloat("jumpHeight"),
                b.GetFloat("gravity"), b.GetFloat("playerRadius"),
                b.GetFloat("staminaSeconds"), b.GetFloat("staminaRegenSeconds"), b.GetFloat("staminaRecoverFraction"),
                content.Vehicles);
        }

        /// <summary>The vehicle a state rides, null on foot (or for an index this content does not have).</summary>
        public VehicleDef? RideOf(in PlayerMoveState s) => s.Ride != 0 && s.Ride <= Vehicles.Count ? Vehicles[s.Ride - 1] : null;
    }

    /// <summary>
    /// Kinematic character step shared by the server and client prediction (doc 07 §5 PlayerMotor).
    /// One call = one 30 Hz tick for one input.
    /// </summary>
    public static class PlayerMovement
    {
        /// <summary>Highest belt surface or steep terrain lip above a grounded carrier's current feet they can step onto (design choice 229).</summary>
        public const float StepUpHeight = 0.75f;
        /// <summary>Greatest vertical drop a grounded carrier snaps down smoothly (level-0 belt off-step, ramp/slope descent); larger drops detach into freefall.</summary>
        public const float StepDownHeight = 0.50f;
        /// <summary>Vertical slack above previous feet when a descending airborne carrier lands on a belt surface or clears a ledge lip.</summary>
        public const float AirStepUp = 0.15f;
        /// <summary>
        /// Maximum walkable terrain slope as dimensionless rise/run (<c>0.70</c>, 700‰, ~35°),
        /// aligned with ADR-0026 and <see cref="IslandTerrain.CliffSlopeCm"/> (140 cm over a 2 m tile,
        /// the same threshold <see cref="WorldMap.IsCliff"/> uses).
        /// Carriers on foot walk smoothly up and down slopes up to 0.70 (~35°); steeper faces block
        /// uphill entry and slide tangentially along the contour unless the steep lip tops out within
        /// <see cref="StepUpHeight"/>.
        /// </summary>
        public const float MaxWalkableSlope = IslandTerrain.CliffSlopeCm / (SimConstants.TileSize * 100f);

        private const float WalkableSlopeEps = 1e-3f;

        private static readonly (float X, float Z)[] CircleProbes =
        {
            (1f, 0f), (-1f, 0f), (0f, 1f), (0f, -1f),
            (0.70710678f, 0.70710678f), (-0.70710678f, 0.70710678f),
            (0.70710678f, -0.70710678f), (-0.70710678f, -0.70710678f),
        };

        /// <summary>
        /// <paramref name="airJumps"/>: jumps the carrier may make off the ground (Bunny Hop's double jump: 1);
        /// <paramref name="bikeMult"/>: the speed of a vehicle pedalled on land, as a share (Bike Courier). Both are
        /// the carrier's own stats, which the server and the carrier's client read alike. <paramref name="roadMult"/>: a
        /// land vehicle's speed on a road, as a share (doc 01 §6 No Roads), the team's. <paramref name="closed"/>: tiles a land
        /// vehicle only crawls over, at <paramref name="closedMult"/> of its speed (doc 10 §6 Street Festival's street).
        /// <paramref name="boatMult"/>: a boat's speed on the water, as a share (doc 10 §6 Sea Fog), the team's.
        /// </summary>
        public static void Step(ref PlayerMoveState s, in PlayerInput input, WorldMap map, float speedMult, in MoveConstants c,
            ConstructField? constructs = null, int airJumps = 0, float bikeMult = 1f, float roadMult = 1f, TileRect closed = default, float closedMult = 1f, float boatMult = 1f)
        {
            const float dt = SimConstants.TickDt;
            s.Yaw = input.Yaw;
            bool fresh = input.Has(InputButtons.Jump) && !s.JumpHeld;
            s.JumpHeld = input.Has(InputButtons.Jump);
            if (s.Ride != 0)
            {
                var vehicle = c.RideOf(s);
                // The jump key gets off (a bike does not jump), and so does whoever goes down; off,
                // they stand where the vehicle stood, and this tick's jump is spent on getting off.
                // Out of a boat one steps onto a pier or the shore beside it; on open water the key does nothing.
                bool ashore = true;
                if (vehicle != null && vehicle.OnWater && !s.Dead && input.Has(InputButtons.Jump))
                {
                    ashore = Landing(map, constructs, s.X, s.Z, out float lx, out float lz);
                    if (ashore) { s.X = lx; s.Z = lz; }
                }
                if (vehicle == null || s.Dead || (input.Has(InputButtons.Jump) && ashore))
                {
                    s.Ride = 0;
                    s.RideSpeed = 0f;
                    s.Becalmed = false;
                    if (map.Relief != null)
                    {
                        s.Y = Floor(map, constructs, s.X, s.Z);
                        s.VelY = 0f;
                        s.Grounded = true;
                    }
                    var afoot = input;
                    afoot.Buttons &= ~InputButtons.Jump;
                    Step(ref s, afoot, map, speedMult, c, constructs, airJumps, bikeMult, roadMult, closed, closedMult, boatMult);
                    // Held through getting off, the key is still down.
                    s.JumpHeld = input.Has(InputButtons.Jump);
                    return;
                }
                // A boat's top speed is the team's on the water (doc 10 §6 Sea Fog); a pedalled bike's the carrier's.
                StepRide(ref s, input, map, vehicle, c, constructs, vehicle.OnWater ? boatMult : !vehicle.Fuelled ? bikeMult : 1f, roadMult, closed, closedMult);
                return;
            }

            float mx = input.MoveX / 127f;
            float mz = input.MoveZ / 127f;
            float lenSq = mx * mx + mz * mz;
            if (lenSq > 1f)
            {
                float inv = 1f / MathF.Sqrt(lenSq);
                mx *= inv; mz *= inv;
            }
            if (s.Dead) mx = mz = lenSq = 0f;

            // Sprinting spends stamina; out of it, a carrier walks until a part is back (the video's blue bar).
            bool sprint = input.Has(InputButtons.Sprint) && lenSq > 0f && !s.Winded;
            if (sprint)
            {
                s.Fatigue += c.FatiguePerTick;
                if (s.Fatigue >= 1f) { s.Fatigue = 1f; s.Winded = true; }
            }
            else
            {
                s.Fatigue = MathF.Max(0f, s.Fatigue - c.RecoveryPerTick);
                if (s.Fatigue <= 1f - c.RecoverFraction) s.Winded = false;
            }
            float prevX = s.X, prevZ = s.Z, prevY = s.Y;
            bool wasGrounded = s.Grounded;
            float speed = (sprint ? c.SprintSpeed : c.WalkSpeed) * speedMult;
            s.X += mx * speed * dt;
            s.Z += mz * speed * dt;
            // Doc 04 §2.1: a carrier standing on a ground-level (level 0, non-ramp) belt is carried, at the belt's
            // rated speed the way it runs (a push speeds the mail, not the ride, so a client predicts it exactly;
            // ground belts on a street tile do not carry walkers; ramps and raised belts are walked on without carrying, design choice 229).
            if (s.Grounded && !s.Dead && BeltUnder(constructs, s.X, s.Z) is { } belt
                && map.GetTile(belt.Tx, belt.Tz) != TileType.Street
                && BeltSurfaceAt(map, constructs, s.X, s.Z, out float rideY)
                && s.Y <= rideY + StepDownHeight)
            {
                var d = BeltNetwork.Dirs[belt.Rotation & 3];
                s.X += d.Dx * belt.Def.Speed * dt;
                s.Z += d.Dz * belt.Def.Speed * dt;
            }
            ResolveCollisions(ref s.X, ref s.Z, s.Y, map, c.Radius, constructs);
            if (map.Relief != null)
                ResolveTerrainSlope(prevX, prevZ, prevY, wasGrounded, ref s.X, ref s.Z, map, c.Radius, constructs);

            if (s.Grounded && input.Has(InputButtons.Jump) && !s.Dead)
            {
                s.VelY = MathF.Sqrt(2f * c.Gravity * c.JumpHeight);
                s.Grounded = false;
                s.AirJumped = false;
            }
            else if (!s.Grounded && fresh && !s.Dead && airJumps > 0 && !s.AirJumped)
            {
                // Doc 10 §4.1 Bunny Hop: a fresh press in the air jumps again, as high, once a time off the ground.
                s.VelY = MathF.Sqrt(2f * c.Gravity * c.JumpHeight);
                s.AirJumped = true;
            }
            if (s.Grounded)
            {
                float terrain = map.HeightAt(s.X, s.Z);
                bool onBelt = BeltSurfaceAt(map, constructs, s.X, s.Z, out float beltY)
                    && beltY <= prevY + StepUpHeight
                    && beltY >= terrain;
                float ground = onBelt ? beltY : terrain;
                if (ground < prevY - StepDownHeight)
                {
                    // Stepped off a raised belt, high ramp edge, or drop > StepDownHeight: detach and fall under gravity.
                    s.Grounded = false;
                    s.VelY = 0f;
                    s.AirJumped = false;
                }
                else if (map.Relief != null && !onBelt
                    && map.Relief.MinSlopeAt(s.X, s.Z, out _, out _, out _) > MaxWalkableSlope + WalkableSlopeEps
                    && (ground < prevY - 1e-4f || !CanStepUpSteep(map.Relief, s.X, s.Z, prevY, StepUpHeight)))
                {
                    // Stepped downhill off a rim onto an unwalkable steep face (> ~35°, tan > 0.70): detach into freefall.
                    s.Grounded = false;
                    s.VelY = 0f;
                    s.AirJumped = false;
                }
                else
                {
                    s.Y = ground;
                }
            }
            if (!s.Grounded)
            {
                // Exact integration of constant gravity, so the apex really is jumpHeight.
                float nextY = s.Y + s.VelY * dt - 0.5f * c.Gravity * dt * dt;
                float nextVelY = s.VelY - c.Gravity * dt;
                // Only land on a belt surface while descending from above it, so jumping underneath an elevated belt never snaps upward.
                float terrain = map.HeightAt(s.X, s.Z);
                float beltY = 0f;
                bool onBelt = s.VelY <= 0f
                    && BeltSurfaceAt(map, constructs, s.X, s.Z, out beltY)
                    && beltY <= prevY + AirStepUp
                    && beltY >= terrain;
                float ground = onBelt ? beltY : terrain;
                s.Y = nextY;
                s.VelY = nextVelY;
                if (s.Y <= ground)
                {
                    if (map.Relief != null && !onBelt
                        && map.Relief.MinSlopeAt(s.X, s.Z, out float gx, out float gz, out float slope) > MaxWalkableSlope + WalkableSlopeEps)
                    {
                        SlideDownSteepFace(ref s, map, constructs, c.Radius, prevY, nextY, nextVelY, terrain, gx, gz, slope);
                    }
                    else
                    {
                        s.Y = ground;
                        s.VelY = 0f;
                        s.Grounded = true;
                        s.AirJumped = false;
                    }
                }
            }
        }

        /// <summary>
        /// Enforces the on-foot walkable slope limit (<see cref="MaxWalkableSlope"/> = 0.70, 700‰, ~35°,
        /// matching ADR-0026 / <see cref="IslandTerrain.CliffSlopeCm"/>) on relief maps. Fast-paths out
        /// when standing on a reachable belt/ramp deck or when every tile overlapped by the player's
        /// circle satisfies <see cref="PlayableRelief.TileHasSlopeAboveCm"/> == false for
        /// <see cref="IslandTerrain.CliffSlopeCm"/>, which provably guarantees analytic bilinear slope
        /// &lt;= 0.70 everywhere inside those tiles (including diagonals and corners). Steep uphill faces
        /// rising past <c>refY + stepUp</c> push the player back along the downhill terrain gradient so
        /// diagonal movement slides tangentially along the contour without snagging or tunneling.
        /// </summary>
        private static void ResolveTerrainSlope(
            float prevX, float prevZ, float prevY, bool wasGrounded,
            ref float x, ref float z, WorldMap map, float r, ConstructField? constructs)
        {
            var relief = map.Relief;
            if (relief == null) return;
            float stepUp = wasGrounded ? StepUpHeight : AirStepUp;
            if (IsOnReachableBelt(map, constructs, x, z, prevY, stepUp)) return;
            if (!HasNearbySteepTile(relief, x, z, r)) return;

            float prevExact = relief.ExactHeightAt(prevX, prevZ);
            float refY = wasGrounded ? MathF.Max(prevY, prevExact) : prevY;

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
                float bestPush = 0f, bestUx = 0f, bestUz = 0f;
                TestSlopeProbe(relief, x, z, refY, stepUp, r, ref bestPush, ref bestUx, ref bestUz);
                for (int i = 0; i < CircleProbes.Length; i++)
                {
                    var (ox, oz) = CircleProbes[i];
                    TestSlopeProbe(relief, x + ox * r, z + oz * r, refY, stepUp, r, ref bestPush, ref bestUx, ref bestUz);
                }
                if (hasMoveDir)
                    TestSlopeProbe(relief, x + moveDirX * r, z + moveDirZ * r, refY, stepUp, r, ref bestPush, ref bestUx, ref bestUz);

                if (bestPush <= 0f) break;
                x -= bestUx * bestPush;
                z -= bestUz * bestPush;
                ResolveCollisions(ref x, ref z, prevY, map, r, constructs);
                pushed = true;
                if (IsOnReachableBelt(map, constructs, x, z, prevY, stepUp) || !HasNearbySteepTile(relief, x, z, r))
                    break;
            }

            // Acute wedge fallback (solid wall + cliff corner): if still penetrating a steep face,
            // hold the previous valid position and re-verify solid collision.
            if (pushed && HasBlockedProbe(relief, x, z, r, refY, stepUp)
                && !HasBlockedProbe(relief, prevX, prevZ, r, refY, stepUp))
            {
                x = prevX;
                z = prevZ;
                ResolveCollisions(ref x, ref z, prevY, map, r, constructs);
            }
        }

        /// <summary>
        /// Enforces terrain cliff and walkable-slope blocking for ground enemies on relief maps,
        /// consistent with <see cref="MaxWalkableSlope"/> (0.70 / 700‰ / ~35°, ADR-0026 /
        /// <see cref="IslandTerrain.CliffSlopeCm"/> = 140 cm) and <see cref="TilePathfinder"/>'s
        /// symmetric cliff/step edge mask.
        ///
        /// <para>
        /// <b>Downhill rule (V-12):</b> Ground enemies carry no vertical velocity or falling physics
        /// (their elevation is derived deterministically from <see cref="WorldMap.HeightAt"/> on both
        /// server and client), and <see cref="TilePathfinder"/> blocks cliff tiles and &gt; 140 cm
        /// terrain edges symmetrically. Ground enemies are therefore blocked symmetrically from entering
        /// any cliff tile (<see cref="WorldMap.IsCliff"/>) or steep face (&gt; ~35°) in either direction
        /// (uphill OR downhill), sliding tangentially along the cliff foot or rim so direct steering,
        /// body separation, and steer-aside (design choice 147) guide them smoothly around cliffs.
        /// </para>
        /// </summary>
        public static void ResolveEnemyTerrainSlope(
            float prevX, float prevZ, ref float x, ref float z,
            WorldMap map, float r, ConstructField? constructs = null, bool jumper = false)
        {
            var relief = map.Relief;
            if (relief == null) return;
            bool crossedBlockedEdge = CrossedBlockedTerrainEdge(map, prevX, prevZ, x, z);
            if (!crossedBlockedEdge && !HasNearbySteepTile(relief, x, z, r)) return;

            float prevExact = relief.ExactHeightAt(prevX, prevZ);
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
                bool iterPushed = PushOutOfCliffTiles(relief, ref x, ref z, r);

                float bestPush = 0f, bestDirX = 0f, bestDirZ = 0f;
                TestEnemySlopeProbe(relief, x, z, prevX, prevZ, prevExact, r, ref bestPush, ref bestDirX, ref bestDirZ);
                for (int i = 0; i < CircleProbes.Length; i++)
                {
                    var (ox, oz) = CircleProbes[i];
                    TestEnemySlopeProbe(relief, x + ox * r, z + oz * r, prevX, prevZ, prevExact, r, ref bestPush, ref bestDirX, ref bestDirZ);
                }
                if (hasMoveDir)
                    TestEnemySlopeProbe(relief, x + moveDirX * r, z + moveDirZ * r, prevX, prevZ, prevExact, r, ref bestPush, ref bestDirX, ref bestDirZ);

                if (bestPush > 0f)
                {
                    x += bestDirX * bestPush;
                    z += bestDirZ * bestPush;
                    iterPushed = true;
                }

                if (!iterPushed) break;
                pushed = true;
                ResolveCollisions(ref x, ref z, map.HeightAt(x, z), map, r, constructs, carrier: false, jumper: jumper);
                if (!HasNearbySteepTile(relief, x, z, r)) break;
            }

            // Acute wedge (wall + cliff corner) or blocked non-cliff step edge fallback:
            // if still penetrating a cliff/steep face or crossing a blocked pathfinder edge while
            // the previous position was valid, hold the previous position and re-verify solid collision.
            bool stillBlocked = HasBlockedEnemyTerrain(relief, x, z, r) || CrossedBlockedTerrainEdge(map, prevX, prevZ, x, z);
            if ((pushed || crossedBlockedEdge) && stillBlocked && !HasBlockedEnemyTerrain(relief, prevX, prevZ, r))
            {
                x = prevX;
                z = prevZ;
                ResolveCollisions(ref x, ref z, map.HeightAt(x, z), map, r, constructs, carrier: false, jumper: jumper);
            }
        }

        private static bool CrossedBlockedTerrainEdge(WorldMap map, float prevX, float prevZ, float x, float z)
        {
            if (!map.HasTerrainBlocks) return false;
            const float tile = SimConstants.TileSize;
            int tx0 = (int)MathF.Floor(prevX / tile), tz0 = (int)MathF.Floor(prevZ / tile);
            int tx1 = (int)MathF.Floor(x / tile), tz1 = (int)MathF.Floor(z / tile);
            if (tx0 == tx1 && tz0 == tz1) return false;
            return !TilePathfinder.TerrainLineClear(map, prevX, prevZ, x, z);
        }

        private static bool PushOutOfCliffTiles(PlayableRelief relief, ref float x, ref float z, float r)
        {
            const float tile = SimConstants.TileSize;
            int minTx = Math.Max(0, (int)MathF.Floor((x - r) / tile));
            int maxTx = Math.Min(relief.Cols - 1, (int)MathF.Floor((x + r) / tile));
            int minTz = Math.Max(0, (int)MathF.Floor((z - r) / tile));
            int maxTz = Math.Min(relief.Rows - 1, (int)MathF.Floor((z + r) / tile));
            bool pushed = false;
            for (int tz = minTz; tz <= maxTz; tz++)
            {
                for (int tx = minTx; tx <= maxTx; tx++)
                {
                    if (!relief.IsCliff(tx, tz)) continue;
                    float x0 = tx * tile, z0 = tz * tile, x1 = x0 + tile, z1 = z0 + tile;
                    float cx = Math.Clamp(x, x0, x1);
                    float cz = Math.Clamp(z, z0, z1);
                    float dx = x - cx, dz = z - cz;
                    float distSq = dx * dx + dz * dz;
                    if (distSq >= r * r) continue;
                    if (distSq > 1e-12f)
                    {
                        float dist = MathF.Sqrt(distSq);
                        float push = (r - dist) / dist;
                        x += dx * push;
                        z += dz * push;
                    }
                    else
                    {
                        float left = x - x0, right = x1 - x, up = z - z0, down = z1 - z;
                        float min = Math.Min(Math.Min(left, right), Math.Min(up, down));
                        if (min == left) x = x0 - r;
                        else if (min == right) x = x1 + r;
                        else if (min == up) z = z0 - r;
                        else z = z1 + r;
                    }
                    pushed = true;
                }
            }
            return pushed;
        }

        private static bool IsBlockedEnemySteepPoint(
            PlayableRelief relief, float px, float pz,
            out float exactH, out float gx, out float gz, out float slope)
        {
            float minSlope = relief.MinSlopeAt(px, pz, out gx, out gz, out slope);
            if (minSlope <= MaxWalkableSlope + WalkableSlopeEps || slope <= 1e-4f)
            {
                exactH = 0f;
                return false;
            }
            exactH = relief.ExactHeightAt(px, pz);
            return true;
        }

        private static void TestEnemySlopeProbe(
            PlayableRelief relief, float px, float pz, float prevX, float prevZ, float prevExact, float r,
            ref float bestPush, ref float bestDirX, ref float bestDirZ)
        {
            if (!IsBlockedEnemySteepPoint(relief, px, pz, out float exactH, out float gx, out float gz, out float slope))
                return;
            float ux = gx / slope, uz = gz / slope;
            // Uphill penetration pushes downhill (-u); downhill drop penetration pushes uphill (+u).
            float dh = exactH - prevExact;
            float sign;
            if (MathF.Abs(dh) > 1e-4f) sign = dh > 0f ? -1f : 1f;
            else sign = (px - prevX) * ux + (pz - prevZ) * uz >= 0f ? -1f : 1f;
            float dirX = ux * sign, dirZ = uz * sign;
            float tHi = MathF.Min(MathF.Abs(dh) / slope + 0.02f, r + 0.5f);
            if (tHi < 0.05f) tHi = 0.05f;
            if (IsBlockedEnemySteepPoint(relief, px + dirX * tHi, pz + dirZ * tHi, out _, out _, out _, out _))
                tHi = MathF.Min(tHi * 2f, r + 1.0f);
            float tLo = 0f;
            for (int b = 0; b < 7; b++)
            {
                float mid = 0.5f * (tLo + tHi);
                if (IsBlockedEnemySteepPoint(relief, px + dirX * mid, pz + dirZ * mid, out _, out _, out _, out _))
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

        private static bool HasBlockedEnemyTerrain(PlayableRelief relief, float x, float z, float r)
        {
            const float tile = SimConstants.TileSize;
            float rCheck = MathF.Max(0f, r - 1e-3f);
            float rCheckSq = rCheck * rCheck;
            int minTx = Math.Max(0, (int)MathF.Floor((x - rCheck) / tile));
            int maxTx = Math.Min(relief.Cols - 1, (int)MathF.Floor((x + rCheck) / tile));
            int minTz = Math.Max(0, (int)MathF.Floor((z - rCheck) / tile));
            int maxTz = Math.Min(relief.Rows - 1, (int)MathF.Floor((z + rCheck) / tile));
            for (int tz = minTz; tz <= maxTz; tz++)
                for (int tx = minTx; tx <= maxTx; tx++)
                {
                    if (!relief.IsCliff(tx, tz)) continue;
                    float x0 = tx * tile, z0 = tz * tile, x1 = x0 + tile, z1 = z0 + tile;
                    float cx = Math.Clamp(x, x0, x1), cz = Math.Clamp(z, z0, z1);
                    float dx = x - cx, dz = z - cz;
                    if (dx * dx + dz * dz < rCheckSq) return true;
                }
            if (IsBlockedEnemySteepPoint(relief, x, z, out _, out _, out _, out _)) return true;
            for (int i = 0; i < CircleProbes.Length; i++)
            {
                var (ox, oz) = CircleProbes[i];
                if (IsBlockedEnemySteepPoint(relief, x + ox * rCheck, z + oz * rCheck, out _, out _, out _, out _))
                    return true;
            }
            return false;
        }

        private static bool IsOnReachableBelt(WorldMap map, ConstructField? constructs, float x, float z, float feetY, float maxStepUp) =>
            BeltSurfaceAt(map, constructs, x, z, out float beltY)
            && beltY <= feetY + maxStepUp
            && beltY >= map.HeightAt(x, z) - 0.05f;

        private static bool HasNearbySteepTile(PlayableRelief relief, float x, float z, float r)
        {
            if (relief.Cols <= 0 || relief.Rows <= 0) return false;
            const float tile = SimConstants.TileSize;
            int minTx = Math.Clamp((int)MathF.Floor((x - r) / tile), 0, relief.Cols - 1);
            int maxTx = Math.Clamp((int)MathF.Floor((x + r) / tile), 0, relief.Cols - 1);
            int minTz = Math.Clamp((int)MathF.Floor((z - r) / tile), 0, relief.Rows - 1);
            int maxTz = Math.Clamp((int)MathF.Floor((z + r) / tile), 0, relief.Rows - 1);
            for (int tz = minTz; tz <= maxTz; tz++)
                for (int tx = minTx; tx <= maxTx; tx++)
                    if (relief.TileHasSlopeAboveCm(tx, tz, IslandTerrain.CliffSlopeCm)) return true;
            return false;
        }

        private static bool IsBlockedSteepPoint(
            PlayableRelief relief, float px, float pz, float refY, float stepUp,
            out float exactH, out float gx, out float gz, out float slope)
        {
            exactH = relief.ExactHeightAt(px, pz);
            if (exactH <= refY + 1e-4f)
            {
                gx = gz = slope = 0f;
                return false;
            }
            float minSlope = relief.MinSlopeAt(px, pz, out gx, out gz, out slope);
            if (minSlope <= MaxWalkableSlope + WalkableSlopeEps) return false;
            if (CanStepUpSteep(relief, px, pz, refY, stepUp)) return false;
            return slope > 1e-4f;
        }

        private static void TestSlopeProbe(
            PlayableRelief relief, float px, float pz, float refY, float stepUp, float r,
            ref float bestPush, ref float bestUx, ref float bestUz)
        {
            if (!IsBlockedSteepPoint(relief, px, pz, refY, stepUp, out float exactH, out float gx, out float gz, out float slope))
                return;
            float ux = gx / slope, uz = gz / slope;
            float tHi = MathF.Min((exactH - refY) / slope + 0.01f, r + 0.5f);
            if (IsBlockedSteepPoint(relief, px - ux * tHi, pz - uz * tHi, refY, stepUp, out _, out _, out _, out _))
                tHi = MathF.Min(tHi * 2f, r + 1.0f);
            float tLo = 0f;
            for (int b = 0; b < 7; b++)
            {
                float mid = 0.5f * (tLo + tHi);
                if (IsBlockedSteepPoint(relief, px - ux * mid, pz - uz * mid, refY, stepUp, out _, out _, out _, out _))
                    tLo = mid;
                else
                    tHi = mid;
            }
            if (tHi > bestPush)
            {
                bestPush = tHi;
                bestUx = ux;
                bestUz = uz;
            }
        }

        private static bool HasBlockedProbe(PlayableRelief relief, float x, float z, float r, float refY, float stepUp)
        {
            if (IsBlockedSteepPoint(relief, x, z, refY, stepUp, out _, out _, out _, out _)) return true;
            for (int i = 0; i < CircleProbes.Length; i++)
            {
                var (ox, oz) = CircleProbes[i];
                if (IsBlockedSteepPoint(relief, x + ox * r, z + oz * r, refY, stepUp, out _, out _, out _, out _))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Traces uphill along the terrain gradient from a steep point to check whether the steep face
        /// tops out onto walkable terrain (&lt;= ~35°, tan &lt;= 0.70) or a ridge crest at height
        /// &lt;= <c>refY + stepUp</c>. Because slope &gt; 0.70 rises faster than 0.70 m per 1 m
        /// horizontal, a tall steep face exceeds <c>refY + stepUp</c> within &lt; 1.08 m horizontally
        /// (covered with margin by 18 × 0.08 m = 1.44 m).
        /// </summary>
        private static bool CanStepUpSteep(PlayableRelief relief, float px, float pz, float refY, float stepUp)
        {
            float maxY = refY + stepUp + 1e-3f;
            float cx = px, cz = pz;
            float curH = relief.ExactHeightAt(cx, cz);
            if (curH > maxY) return false;
            float maxX = relief.Cols * SimConstants.TileSize;
            float maxZ = relief.Rows * SimConstants.TileSize;
            const float traceStep = 0.08f;
            const int maxSteps = 18;
            for (int i = 0; i < maxSteps; i++)
            {
                float minSlope = relief.MinSlopeAt(cx, cz, out float gx, out float gz, out float slope);
                if (minSlope <= MaxWalkableSlope + WalkableSlopeEps)
                    return curH <= maxY;
                if (slope <= 1e-4f) return false;
                float nx = Math.Clamp(cx + (gx / slope) * traceStep, 0f, maxX);
                float nz = Math.Clamp(cz + (gz / slope) * traceStep, 0f, maxZ);
                if (MathF.Abs(nx - cx) < 1e-5f && MathF.Abs(nz - cz) < 1e-5f)
                    return false;
                float nextH = relief.ExactHeightAt(nx, nz);
                if (nextH > maxY)
                {
                    if (relief.MinSlopeAt(nx, nz, out _, out _, out _) <= MaxWalkableSlope + WalkableSlopeEps && nextH > curH)
                    {
                        float f = Math.Clamp((maxY - curH) / (nextH - curH), 0f, 1f);
                        float mx = cx + (nx - cx) * f;
                        float mz = cz + (nz - cz) * f;
                        if (relief.MinSlopeAt(mx, mz, out _, out _, out _) <= MaxWalkableSlope + WalkableSlopeEps)
                            return true;
                    }
                    return false;
                }
                if (nextH < curH - 1e-4f)
                    return true;
                cx = nx;
                cz = nz;
                curH = nextH;
            }
            return false;
        }

        private static void SlideDownSteepFace(
            ref PlayerMoveState s, WorldMap map, ConstructField? constructs, float r,
            float prevY, float nextY, float nextVelY, float terrain, float gx, float gz, float slope)
        {
            var relief = map.Relief!;
            if (slope <= 1e-4f)
            {
                s.Y = terrain;
                s.VelY = 0f;
                s.Grounded = true;
                s.AirJumped = false;
                return;
            }
            float ux = gx / slope, uz = gz / slope;
            float pen = MathF.Max(terrain - nextY, 0.02f);
            float slideDist = Math.Clamp(pen / slope, 0.02f, 0.50f);
            float oldX = s.X, oldZ = s.Z;
            float oldExact = relief.ExactHeightAt(oldX, oldZ);
            s.X -= ux * slideDist;
            s.Z -= uz * slideDist;
            ResolveCollisions(ref s.X, ref s.Z, MathF.Max(prevY, terrain), map, r, constructs);

            float newTerrain = map.HeightAt(s.X, s.Z);
            float beltY = 0f;
            bool onBelt = nextVelY <= 0f
                && BeltSurfaceAt(map, constructs, s.X, s.Z, out beltY)
                && beltY <= prevY + AirStepUp
                && beltY >= newTerrain;
            float newGround = onBelt ? beltY : newTerrain;

            bool walkable = onBelt || relief.MinSlopeAt(s.X, s.Z, out _, out _, out _) <= MaxWalkableSlope + WalkableSlopeEps;
            if (walkable)
            {
                if (nextY <= newGround)
                {
                    s.Y = newGround;
                    s.VelY = 0f;
                    s.Grounded = true;
                    s.AirJumped = false;
                }
                else
                {
                    s.Y = nextY;
                    s.VelY = nextVelY;
                }
                return;
            }

            float progress = (oldX - s.X) * ux + (oldZ - s.Z) * uz;
            float newExact = relief.ExactHeightAt(s.X, s.Z);
            if (progress <= 1e-3f || newExact >= oldExact - 1e-4f)
            {
                // Cannot slide lower (solid obstacle, water edge, or V-ravine bottom): settle here.
                s.Y = newGround;
                s.VelY = 0f;
                s.Grounded = true;
                s.AirJumped = false;
                return;
            }

            s.Y = MathF.Max(nextY, newGround);
            s.VelY = Math.Clamp(nextVelY, -20f, 0f);
            s.Grounded = false;
        }

        /// <summary>
        /// Running surface height (world Y) of any belt, ramp, splitter, or merger on the tile of (x, z),
        /// smoothly interpolating across sloped belt decks between tile centres on relief maps and using
        /// the exact half-level slope model as <see cref="BeltNetwork.HeightAt"/> on flat maps.
        /// False when no belt-carrying construct stands on the tile.
        /// </summary>
        public static bool BeltSurfaceAt(WorldMap map, ConstructField? constructs, float x, float z, out float surfaceY)
        {
            surfaceY = 0f;
            if (constructs == null) return false;
            const float tile = SimConstants.TileSize;
            int tx = (int)MathF.Floor(x / tile), tz = (int)MathF.Floor(z / tile);
            var c = constructs.At(tx, tz);
            if (c == null || !c.Def.Carries) return false;
            if (map.Relief == null)
            {
                int inHalf = constructs.BeltInLevel(tx, tz);
                int outHalf = constructs.BeltOutLevel(tx, tz);
                float elevation;
                if (inHalf == outHalf)
                {
                    elevation = inHalf * 0.5f * BeltNetwork.LevelHeight;
                }
                else
                {
                    float fx = Math.Clamp((x - tx * tile) / tile, 0f, 1f);
                    float fz = Math.Clamp((z - tz * tile) / tile, 0f, 1f);
                    float t = (c.Rotation & 3) switch
                    {
                        0 => fx,
                        1 => fz,
                        2 => 1f - fx,
                        _ => 1f - fz,
                    };
                    elevation = (inHalf + (outHalf - inHalf) * t) * 0.5f * BeltNetwork.LevelHeight;
                }
                surfaceY = BeltNetwork.SurfaceHeight + elevation;
                return true;
            }
            surfaceY = ConstructHeight.BeltSurfaceYAtPoint(map, constructs, c, tx, tz, x, z);
            return true;
        }

        /// <summary>The ground-level (level 0, non-ramp) belt, splitter or merger on the tile of a point; null for none or raised/sloped pieces.</summary>
        public static Construct? BeltUnder(ConstructField? constructs, float x, float z)
        {
            if (constructs == null) return null;
            int tx = (int)MathF.Floor(x / SimConstants.TileSize), tz = (int)MathF.Floor(z / SimConstants.TileSize);
            var c = constructs.At(tx, tz);
            return c != null && c.Def.Rideable && constructs.BeltInLevel(tx, tz) == 0 && constructs.BeltOutLevel(tx, tz) == 0 ? c : null;
        }

        /// <summary>
        /// What a carrier whose feet are at <paramref name="feetY"/> stands on at (x, z): terrain ground, or
        /// a belt/ramp surface on the tile when reachable (at most <paramref name="maxStepUp"/> above feetY).
        /// </summary>
        public static float Floor(WorldMap map, ConstructField? constructs, float x, float z, float feetY, float maxStepUp = StepUpHeight, bool allowBelt = true)
        {
            float terrain = map.HeightAt(x, z);
            if (allowBelt && BeltSurfaceAt(map, constructs, x, z, out float beltY) && beltY <= feetY + maxStepUp)
                return MathF.Max(terrain, beltY);
            return terrain;
        }

        /// <summary>What a carrier on the ground stands on at (x, z): terrain, or a reachable low belt surface.</summary>
        public static float Floor(WorldMap map, ConstructField? constructs, float x, float z) =>
            Floor(map, constructs, x, z, map.HeightAt(x, z));

        /// <summary>True on a tile of <paramref name="closed"/> (an empty rect closes nothing).</summary>
        public static bool Closed(TileRect closed, float x, float z) =>
            closed.W > 0 && closed.Contains((int)MathF.Floor(x / SimConstants.TileSize), (int)MathF.Floor(z / SimConstants.TileSize));

        /// <summary>True on the paved tiles a vehicle runs at its road speed on: the street and the Post Office yard.</summary>
        public static bool OnRoad(WorldMap map, float x, float z)
        {
            var tile = map.GetTile((int)MathF.Floor(x / SimConstants.TileSize), (int)MathF.Floor(z / SimConstants.TileSize));
            return tile == TileType.Street || tile == TileType.Yard;
        }

        /// <summary>
        /// One tick in the saddle (doc 04 §3.1, doc 07 §5 "2.5D arcade model"): the input is where
        /// the rider steers; the front follows it at the vehicle's turn rate and the speed comes up
        /// to the top speed of the ground it rolls on — the road's or the rough's — at its
        /// acceleration. Steering hard against the way it rolls brakes; let go, it rolls out. What
        /// it runs into takes the speed it cannot make good. It carries the load, so what is in
        /// the pockets does not slow it, and the rider's breath comes back as if they stood.
        /// </summary>
        private static void StepRide(ref PlayerMoveState s, in PlayerInput input, WorldMap map, VehicleDef v, in MoveConstants c,
            ConstructField? constructs, float topMult = 1f, float roadMult = 1f, TileRect closed = default, float closedMult = 1f)
        {
            const float dt = SimConstants.TickDt;
            float prevX = s.X, prevZ = s.Z;
            float prevHeadX = s.HeadX, prevHeadZ = s.HeadZ;
            float mx = input.MoveX / 127f, mz = input.MoveZ / 127f;
            float len = MathF.Sqrt(mx * mx + mz * mz);
            if (len > 1f) { mx /= len; mz /= len; len = 1f; }
            float top = (s.Becalmed ? 0f : v.OnWater ? v.WaterSpeed : OnRoad(map, s.X, s.Z) ? v.RoadSpeed * roadMult : v.OffRoadSpeed) * topMult;
            if (!v.OnWater && Closed(closed, s.X, s.Z)) top *= closedMult;
            bool reliefLand = !v.OnWater && map.Relief != null;

            if (len > 0.01f)
            {
                float dx = mx / len, dz = mz / len;
                if (s.HeadX == 0f && s.HeadZ == 0f) { s.HeadX = dx; s.HeadZ = dz; }
                float dot = s.HeadX * dx + s.HeadZ * dz;
                if (s.RideSpeed > 0.5f && dot < -0.3f)
                    s.RideSpeed = MathF.Max(0f, s.RideSpeed - v.Braking * dt);
                else
                {
                    if (s.RideSpeed <= 0.5f) { s.HeadX = dx; s.HeadZ = dz; }
                    else
                    {
                        float cross = s.HeadX * dz - s.HeadZ * dx;
                        float angle = Math.Clamp(MathF.Atan2(cross, dot), -v.TurnRate * dt, v.TurnRate * dt);
                        float sin = MathF.Sin(angle), cos = MathF.Cos(angle);
                        float hx = s.HeadX * cos - s.HeadZ * sin, hz = s.HeadX * sin + s.HeadZ * cos;
                        float hl = MathF.Sqrt(hx * hx + hz * hz);
                        s.HeadX = hx / hl; s.HeadZ = hz / hl;
                    }
                    float gradeMult = reliefLand
                        ? VehicleSlopePhysics.GradeSpeedMultiplier(v, VehicleSlopePhysics.ForwardGrade(map, constructs, v, s.X, s.Z, s.HeadX, s.HeadZ))
                        : 1f;
                    float target = top * gradeMult * len;
                    float accel = reliefLand ? v.Acceleration * gradeMult : v.Acceleration;
                    s.RideSpeed = s.RideSpeed < target
                        ? MathF.Min(target, s.RideSpeed + accel * dt)
                        : MathF.Max(target, s.RideSpeed - v.CoastDeceleration * dt);
                }
            }
            else s.RideSpeed = MathF.Max(0f, s.RideSpeed - v.CoastDeceleration * dt);

            if (s.RideSpeed > 0f)
            {
                float x = s.X + s.HeadX * s.RideSpeed * dt, z = s.Z + s.HeadZ * s.RideSpeed * dt;
                ResolveCollisions(ref x, ref z, s.Y, map, v.Radius, constructs, boat: v.OnWater);
                // A long body (a Mail Truck) bumps with its nose and its tail too: each is pushed out, and the middle with it.
                float off = v.BodyOffset;
                if (off > 0f)
                {
                    for (int end = 1; end >= -1; end -= 2)
                    {
                        float ex = x + s.HeadX * off * end, ez = z + s.HeadZ * off * end;
                        float px = ex, pz = ez;
                        ResolveCollisions(ref px, ref pz, s.Y, map, v.Radius, constructs, boat: v.OnWater);
                        x += px - ex;
                        z += pz - ez;
                    }
                }
                bool slopePushed = reliefLand
                    && VehicleSlopePhysics.ResolveTerrainSlope(prevX, prevZ, prevHeadX, prevHeadZ, s.HeadX, s.HeadZ, ref x, ref z, map, v, constructs);
                float mdX = x - s.X, mdZ = z - s.Z;
                float along = (mdX * s.HeadX + mdZ * s.HeadZ) / dt;
                if (slopePushed && along > 0f)
                {
                    float mdLen = MathF.Sqrt(mdX * mdX + mdZ * mdZ);
                    if (mdLen > 1e-4f)
                    {
                        float cosAlpha = (mdX * s.HeadX + mdZ * s.HeadZ) / mdLen;
                        float slideKeep = along / MathF.Max(cosAlpha * cosAlpha, 0.35f);
                        s.RideSpeed = Math.Clamp(slideKeep, 0f, s.RideSpeed);
                    }
                    else s.RideSpeed = 0f;
                }
                else
                {
                    s.RideSpeed = Math.Clamp(along, 0f, s.RideSpeed);
                }
                s.X = x; s.Z = z;
            }
            s.Fatigue = MathF.Max(0f, s.Fatigue - c.RecoveryPerTick);
            if (s.Fatigue <= 1f - c.RecoverFraction) s.Winded = false;
            s.VelY = 0f;
            s.Grounded = true;
            s.Y = VehicleSlopePhysics.GroundY(map, constructs, v, s.X, s.Z);
        }

        /// <summary>True on a tile with a deck built over the water (a Pier): walked on, and in a boat's way.</summary>
        public static bool DeckOn(ConstructField? constructs, int tx, int tz) => constructs?.At(tx, tz) is { Def.Deck: true };

        /// <summary>Where a boat may be: water with nothing built over it, or a Small Port's bay (its middle column, between its pontoons).</summary>
        public static bool BoatGoes(WorldMap map, ConstructField? constructs, int tx, int tz) =>
            map.IsWater(tx, tz) && (constructs?.At(tx, tz) is not { } built || (built.Def.IsPort && built.IndexOf(tx, tz) / built.Def.Length == 1));

        /// <summary>True where a carrier may stand: no house or wall of the map, and over water only on a deck.</summary>
        public static bool Walkable(WorldMap map, ConstructField? constructs, int tx, int tz) =>
            map.InBounds(tx, tz) && !map.IsSolid(tx, tz) && (!map.IsWater(tx, tz) || DeckOn(constructs, tx, tz))
            && !(constructs?.At(tx, tz) is { Def.Solid: true });

        private static bool HasSolidProp(WorldMap map, ConstructField? constructs, int tx, int tz) =>
            constructs != null ? constructs.HasSolidProp(tx, tz) : map.SolidPropsAt(tx, tz) is { Length: > 0 };

        /// <summary>
        /// Where one getting out of a boat at (x, z) steps (doc 04 §3.3 "Rowboat mooring"): the
        /// nearest point of a pier's deck or of the shore within <see cref="LandingReach"/>, a body's
        /// width in from the edge; false on open water. The same on the server and in prediction.
        /// </summary>
        public static bool Landing(WorldMap map, ConstructField? constructs, float x, float z, out float lx, out float lz)
        {
            const float tile = SimConstants.TileSize, inset = 0.45f;
            int ox = (int)MathF.Floor(x / tile), oz = (int)MathF.Floor(z / tile);
            float best = LandingReach * LandingReach;
            bool found = false;
            lx = x; lz = z;
            for (int tz = oz - 2; tz <= oz + 2; tz++)
                for (int tx = ox - 2; tx <= ox + 2; tx++)
                {
                    if (!Walkable(map, constructs, tx, tz) || HasSolidProp(map, constructs, tx, tz)) continue;
                    float px = Math.Clamp(x, tx * tile + inset, (tx + 1) * tile - inset), pz = Math.Clamp(z, tz * tile + inset, (tz + 1) * tile - inset);
                    float d = (px - x) * (px - x) + (pz - z) * (pz - z);
                    if (d >= best) continue;
                    best = d; lx = px; lz = pz; found = true;
                }
            return found;
        }

        /// <summary>How far from a boat its rower can step ashore.</summary>
        public const float LandingReach = 2.6f;

        /// <summary>
        /// The nearest point of walkable ground or deck to (x, z), however far (design choice 113:
        /// a carrier gone down on the open water, and their bag, wash up there); false on a map
        /// with nowhere to stand.
        /// </summary>
        public static bool Ashore(WorldMap map, ConstructField? constructs, float x, float z, out float lx, out float lz)
        {
            const float tile = SimConstants.TileSize, inset = 0.45f;
            int ox = (int)MathF.Floor(x / tile), oz = (int)MathF.Floor(z / tile);
            float best = float.MaxValue;
            lx = x; lz = z;
            int rings = Math.Max(map.Cols, map.Rows);
            for (int k = 0; k <= rings; k++)
            {
                // Every tile of ring k is at least (k - 1) tiles away: nothing further out can beat what was found.
                float near = Math.Max(0, k - 1) * tile;
                if (best <= near * near) break;
                for (int tz = oz - k; tz <= oz + k; tz++)
                    for (int tx = ox - k; tx <= ox + k; tx++)
                    {
                        if (Math.Max(Math.Abs(tx - ox), Math.Abs(tz - oz)) != k) continue;
                        if (!Walkable(map, constructs, tx, tz) || HasSolidProp(map, constructs, tx, tz)) continue;
                        float px = Math.Clamp(x, tx * tile + inset, (tx + 1) * tile - inset), pz = Math.Clamp(z, tz * tile + inset, (tz + 1) * tile - inset);
                        float d = (px - x) * (px - x) + (pz - z) * (pz - z);
                        if (d >= best) continue;
                        best = d; lx = px; lz = pz;
                    }
            }
            return best < float.MaxValue;
        }

        private static readonly (float X, float Z)[] PushDirs = { (1f, 0f), (-1f, 0f), (0f, 1f), (0f, -1f) };

        /// <summary>
        /// Pushes a circle out of every solid tile and solid prop it overlaps. Map edges are solid.
        /// A prop lower than the walker's feet (<paramref name="feetY"/>) is passed over: fences
        /// can be jumped. Carriers and enemies both walk with this; what the carriers have built
        /// (<paramref name="constructs"/>) stands in the way as well, a gate only in a raider's.
        /// </summary>
        public static void ResolveCollisions(ref float x, ref float z, float feetY, WorldMap map, float r,
            ConstructField? constructs = null, bool carrier = true, bool boat = false, bool jumper = false)
        {
            const float tile = SimConstants.TileSize;
            for (int iter = 0; iter < 2; iter++)
            {
                bool pushed = false;
                int minTx = (int)MathF.Floor((x - r) / tile), maxTx = (int)MathF.Floor((x + r) / tile);
                int minTz = (int)MathF.Floor((z - r) / tile), maxTz = (int)MathF.Floor((z + r) / tile);
                for (int tz = minTz; tz <= maxTz; tz++)
                {
                    for (int tx = minTx; tx <= maxTx; tx++)
                    {
                        if (!(boat ? !BoatGoes(map, constructs, tx, tz) : map.IsSolid(tx, tz) || (map.IsWater(tx, tz) && !DeckOn(constructs, tx, tz)))) continue;
                        float x0 = tx * tile, z0 = tz * tile, x1 = x0 + tile, z1 = z0 + tile;
                        float cx = Math.Clamp(x, x0, x1);
                        float cz = Math.Clamp(z, z0, z1);
                        float dx = x - cx, dz = z - cz;
                        float distSq = dx * dx + dz * dz;
                        if (distSq >= r * r) continue;
                        if (distSq > 1e-12f)
                        {
                            float dist = MathF.Sqrt(distSq);
                            float push = (r - dist) / dist;
                            x += dx * push;
                            z += dz * push;
                        }
                        else
                        {
                            // Centre is inside the tile: leave through the nearest face.
                            float left = x - x0, right = x1 - x, up = z - z0, down = z1 - z;
                            float min = Math.Min(Math.Min(left, right), Math.Min(up, down));
                            if (min == left) x = x0 - r;
                            else if (min == right) x = x1 + r;
                            else if (min == up) z = z0 - r;
                            else z = z1 + r;
                        }
                        pushed = true;
                    }
                }

                var props = map.SolidPropsAt((int)MathF.Floor(x / tile), (int)MathF.Floor(z / tile));
                if (props != null)
                {
                    foreach (int index in props)
                    {
                        if (constructs != null && constructs.BushCovered(index)) continue;
                        var prop = map.Props[index];
                        float reach = prop.Radius + r;
                        float dist = prop.Distance(x, z, out float nearX, out float nearZ);
                        if (dist >= reach) continue;
                        if (feetY >= map.HeightAt(nearX, nearZ) + prop.Height) continue;
                        if (dist > 1e-5f)
                        {
                            float push = (reach - dist) / dist;
                            x += (x - nearX) * push;
                            z += (z - nearZ) * push;
                        }
                        else
                        {
                            // Exact centre overlap (e.g. a bush reappearing under a carrier when a belt is removed):
                            // push out along a direction where the walker's circle clears walls and water.
                            float px = nearX + reach, pz = nearZ;
                            bool found = false;
                            for (int pass = 0; pass < 2 && !found; pass++)
                            {
                                float pad = pass == 0 ? r : 0f;
                                foreach (var (ox, oz) in PushDirs)
                                {
                                    float cx = nearX + ox * reach, cz = nearZ + oz * reach;
                                    int x0 = (int)MathF.Floor((cx - pad) / tile), x1 = (int)MathF.Floor((cx + pad) / tile);
                                    int z0 = (int)MathF.Floor((cz - pad) / tile), z1 = (int)MathF.Floor((cz + pad) / tile);
                                    bool clear = true;
                                    for (int ctz = z0; ctz <= z1 && clear; ctz++)
                                        for (int ctx = x0; ctx <= x1 && clear; ctx++)
                                            if (map.IsSolid(ctx, ctz) || map.IsWater(ctx, ctz)) clear = false;
                                    if (clear) { px = cx; pz = cz; found = true; break; }
                                }
                            }
                            x = px; z = pz;
                        }
                        pushed = true;
                    }
                }
                if (!boat && constructs != null && constructs.Push(ref x, ref z, feetY, r, carrier, jumper)) pushed = true;
                if (!pushed) break;
            }
        }
    }
}
