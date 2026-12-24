using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client
{
    /// <summary>
    /// Pure, Godot-free terrain geometry helpers for V-04 sloped roads, retaining stone curbs,
    /// walkways, stairs/ramps, and slope-aware street furniture. Shared by presentation builders
    /// (<c>RoadMeshBuilder</c>, <c>SceneryView</c>, <c>WorldView</c>, <c>IslandView</c>) and
    /// covered directly by pure C# unit tests.
    /// </summary>
    public static class RoadGeometry
    {
        public const float Tile = SimConstants.TileSize;

        /// <summary>Cobblestone road deck lift above the rendered ground chunk triangles (zero z-fighting).</summary>
        public const float RoadLift = 0.036f;

        /// <summary>Outward beveled shoulder width beyond a street boundary edge.</summary>
        public const float ShoulderOut = 0.14f;

        /// <summary>Depth below adjacent ground that beveled road shoulders anchor into.</summary>
        public const float ShoulderSink = 0.12f;

        /// <summary>Curb overlap inside the street edge and projection onto the adjacent verge.</summary>
        public const float CurbIn = 0.06f;
        public const float CurbOut = 0.18f;

        /// <summary>Minimum height of a retaining stone curb top cap above road deck and adjacent verge.</summary>
        public const float CurbAboveRoad = 0.11f;
        public const float CurbAboveVerge = 0.08f;

        /// <summary>Retaining stone curb skirt depth below <c>min(hStreet, hAdjacent)</c> (&gt; 0.18 m requirement).</summary>
        public const float CurbRetainingSink = 0.22f;

        /// <summary>Dropped-kerb taper length beside a walkway or driveway curb break.</summary>
        public const float CurbBreakTaper = 0.24f;

        /// <summary>Flagstone walkway half-width (1.36 m total) and lift above rendered ground.</summary>
        public const float WalkwayHalfWidth = 0.68f;
        public const float WalkwayLift = 0.042f;
        public const float WalkwaySkirtSink = 0.18f;

        /// <summary>Grade threshold above which a walkway transitions to horizontal stone steps with grounded risers.</summary>
        public const float StepGradeThreshold = 0.10f;
        public const float TargetStepRiser = 0.16f;
        public const float MinStepTreadDepth = 0.34f;
        public const float MinStairTotalRise = 0.12f;

        /// <summary>Street grade threshold above which a street tile gets retaining ramp cheek reinforcement / tread ribs.</summary>
        public const float RampStreetGradeThreshold = 0.105f;

        /// <summary>Downward sink depths for slope-aware street furniture.</summary>
        public const float FencePostSink = 0.08f;
        public const float BenchPlinthSink = 0.18f;
        public const float LampPlinthSink = 0.18f;
        public const float StreetSignPostSink = 0.20f;
        public const float HedgeBaseSink = 0.14f;
        public const float BarrierPostSink = 0.20f;

        /// <summary>
        /// Exact rendered surface elevation of <c>WorldView.BuildGroundChunkMesh</c> at world
        /// position <c>(x, z)</c>, using the identical diagonal split rule
        /// (<c>|h00 - h11| &lt;= |h10 - h01|</c>) so road/walkway decks never z-fight or get clipped
        /// by saddle tile triangulation.
        /// </summary>
        public static float GroundSurfaceY(WorldMap map, float x, float z)
        {
            if (map.Relief == null || map.Cols <= 0 || map.Rows <= 0) return 0f;
            float cx = Math.Clamp(x, 0f, map.WidthM);
            float cz = Math.Clamp(z, 0f, map.DepthM);
            int tx = Math.Clamp((int)MathF.Floor(cx / Tile), 0, map.Cols - 1);
            int tz = Math.Clamp((int)MathF.Floor(cz / Tile), 0, map.Rows - 1);
            float u = Math.Clamp((cx - tx * Tile) / Tile, 0f, 1f);
            float v = Math.Clamp((cz - tz * Tile) / Tile, 0f, 1f);

            float h00 = map.CornerHeightCm(tx, tz) * 0.01f;
            float h10 = map.CornerHeightCm(tx + 1, tz) * 0.01f;
            float h01 = map.CornerHeightCm(tx, tz + 1) * 0.01f;
            float h11 = map.CornerHeightCm(tx + 1, tz + 1) * 0.01f;

            bool split00To11 = MathF.Abs(h00 - h11) <= MathF.Abs(h10 - h01);
            if (split00To11)
            {
                return u >= v
                    ? h00 + u * (h10 - h00) + v * (h11 - h10)
                    : h00 + u * (h11 - h01) + v * (h01 - h00);
            }
            return u + v <= 1f
                ? h00 + u * (h10 - h00) + v * (h01 - h00)
                : h11 + (1f - u) * (h01 - h11) + (1f - v) * (h10 - h11);
        }

        /// <summary>Highest of <see cref="WorldMap.HeightAt"/> and <see cref="GroundSurfaceY"/> (safe ceiling for surfaces).</summary>
        public static float SurfaceMaxY(WorldMap map, float x, float z) =>
            MathF.Max(map.HeightAt(x, z), GroundSurfaceY(map, x, z));

        /// <summary>Lowest of <see cref="WorldMap.HeightAt"/> and <see cref="GroundSurfaceY"/> (safe floor for grounded skirts).</summary>
        public static float SurfaceMinY(WorldMap map, float x, float z) =>
            MathF.Min(map.HeightAt(x, z), GroundSurfaceY(map, x, z));

        /// <summary>
        /// Continuous central-difference corner normal matching <c>WorldView.CornerNormal</c>.
        /// </summary>
        public static (float X, float Y, float Z) CornerNormal(WorldMap map, int cx, int cz)
        {
            if (map.Relief == null) return (0f, 1f, 0f);
            float hL = map.CornerHeightCm(cx - 1, cz) * 0.01f;
            float hR = map.CornerHeightCm(cx + 1, cz) * 0.01f;
            float hU = map.CornerHeightCm(cx, cz - 1) * 0.01f;
            float hD = map.CornerHeightCm(cx, cz + 1) * 0.01f;
            float dx = cx > 0 && cx < map.Cols ? 2f * Tile : Tile;
            float dz = cz > 0 && cz < map.Rows ? 2f * Tile : Tile;
            float nx = -(hR - hL) / dx;
            float nz = -(hD - hU) / dz;
            float invLen = 1f / MathF.Sqrt(nx * nx + 1f + nz * nz);
            return (nx * invLen, invLen, nz * invLen);
        }

        /// <summary>
        /// Continuous bilinearly interpolated terrain normal at any world position <c>(x, z)</c>,
        /// matching <see cref="CornerNormal"/> identically at every corner and tile boundary.
        /// </summary>
        public static (float X, float Y, float Z) SmoothNormalAt(WorldMap map, float x, float z)
        {
            if (map.Relief == null || map.Cols <= 0 || map.Rows <= 0) return (0f, 1f, 0f);
            float cx = Math.Clamp(x, 0f, map.WidthM);
            float cz = Math.Clamp(z, 0f, map.DepthM);
            int tx = Math.Clamp((int)MathF.Floor(cx / Tile), 0, map.Cols - 1);
            int tz = Math.Clamp((int)MathF.Floor(cz / Tile), 0, map.Rows - 1);
            float u = Math.Clamp((cx - tx * Tile) / Tile, 0f, 1f);
            float v = Math.Clamp((cz - tz * Tile) / Tile, 0f, 1f);

            var n00 = CornerNormal(map, tx, tz);
            var n10 = CornerNormal(map, tx + 1, tz);
            var n01 = CornerNormal(map, tx, tz + 1);
            var n11 = CornerNormal(map, tx + 1, tz + 1);

            float su = 1f - u, sv = 1f - v;
            float nx = (n00.X * su + n10.X * u) * sv + (n01.X * su + n11.X * u) * v;
            float ny = (n00.Y * su + n10.Y * u) * sv + (n01.Y * su + n11.Y * u) * v;
            float nz = (n00.Z * su + n10.Z * u) * sv + (n01.Z * su + n11.Z * u) * v;
            float lenSq = nx * nx + ny * ny + nz * nz;
            if (lenSq < 1e-10f) return (0f, 1f, 0f);
            float invLen = 1f / MathF.Sqrt(lenSq);
            return (nx * invLen, ny * invLen, nz * invLen);
        }

        /// <summary>True if tile <c>(tx, tz)</c> is a non-street land tile eligible to receive a street retaining curb.</summary>
        public static bool IsCurbEligibleNeighbor(WorldMap map, int tx, int tz)
        {
            if (!map.InBounds(tx, tz)) return false;
            var t = map.GetTile(tx, tz);
            if (t == TileType.Street || t == TileType.Water || t == TileType.DeepWater) return false;
            if (map.DockAt(tx, tz) != null) return false;
            return true;
        }

        /// <summary>A resolved walkway path from a non-dock destination front wall/box toward the street.</summary>
        public readonly struct WalkwaySpan
        {
            public readonly float X0, Z0, X1, Z1;
            public readonly float DirX, DirZ;
            public readonly float Length;
            public readonly bool MeetsStreet;
            /// <summary>If <see cref="MeetsStreet"/> is true, the grid line coordinate of the met street edge.</summary>
            public readonly bool StreetEdgeHorizontal;
            public readonly int StreetEdgeGridLine;
            public readonly int StreetEdgeOutSign;
            public readonly float StreetEdgeAlongCoord;

            public WalkwaySpan(
                float x0, float z0, float x1, float z1,
                float dirX, float dirZ, float length,
                bool meetsStreet, bool streetEdgeHorizontal, int streetEdgeGridLine,
                int streetEdgeOutSign, float streetEdgeAlongCoord)
            {
                X0 = x0; Z0 = z0; X1 = x1; Z1 = z1;
                DirX = dirX; DirZ = dirZ; Length = length;
                MeetsStreet = meetsStreet;
                StreetEdgeHorizontal = streetEdgeHorizontal;
                StreetEdgeGridLine = streetEdgeGridLine;
                StreetEdgeOutSign = streetEdgeOutSign;
                StreetEdgeAlongCoord = streetEdgeAlongCoord;
            }
        }

        /// <summary>A continuous retaining stone curb span along a street boundary grid line.</summary>
        public readonly struct CurbSpan
        {
            /// <summary>True for N/S curb running along X (fixed Z = GridLine * Tile); false for W/E curb running along Z.</summary>
            public readonly bool Horizontal;
            public readonly int GridLine;
            /// <summary>Outward normal sign toward the non-street tile (-1 = N/W, +1 = S/E).</summary>
            public readonly int OutSign;
            /// <summary>Start and end coordinate along the parallel axis (X for horizontal, Z for vertical).</summary>
            public readonly float Start;
            public readonly float End;
            /// <summary>True when this end borders a walkway or driveway curb break and should taper smoothly down.</summary>
            public readonly bool TaperStart;
            public readonly bool TaperEnd;

            public CurbSpan(bool horizontal, int gridLine, int outSign, float start, float end, bool taperStart, bool taperEnd)
            {
                Horizontal = horizontal;
                GridLine = gridLine;
                OutSign = outSign;
                Start = start;
                End = end;
                TaperStart = taperStart;
                TaperEnd = taperEnd;
            }
        }

        /// <summary>A single horizontal stone step tread with grounded riser parameters along a sloped walkway.</summary>
        public readonly struct StairStep
        {
            public readonly float T0, T1;
            public readonly float TreadY;
            public readonly float RiserBottomY;

            public StairStep(float t0, float t1, float treadY, float riserBottomY)
            {
                T0 = t0;
                T1 = t1;
                TreadY = treadY;
                RiserBottomY = riserBottomY;
            }
        }

        /// <summary>A classified segment of a walkway: either a conforming flagstone run or a flight of stone steps.</summary>
        public sealed class WalkwaySection
        {
            public readonly float T0, T1;
            public readonly bool IsStairs;
            public readonly StairStep[] Steps;

            public WalkwaySection(float t0, float t1, bool isStairs, StairStep[] steps)
            {
                T0 = t0;
                T1 = t1;
                IsStairs = isStairs;
                Steps = steps;
            }
        }

        /// <summary>Resolves all terrain-conforming non-dock destination walkways and their street curb intersections.</summary>
        public static List<WalkwaySpan> CollectWalkways(WorldMap map)
        {
            var result = new List<WalkwaySpan>();
            foreach (var dest in map.Destinations)
            {
                if (dest.IsDock) continue;
                if (TryResolveWalkway(map, dest, out var span))
                    result.Add(span);
            }
            return result;
        }

        private static bool TryResolveWalkway(WorldMap map, DestinationDef dest, out WalkwaySpan span)
        {
            span = default;
            Scenery.Walkway(dest, out float x0, out float z0, out float x1, out float z1);
            float dx = x1 - x0, dz = z1 - z0;
            float rawLen = MathF.Sqrt(dx * dx + dz * dz);
            if (rawLen < 0.25f) return false;
            float dirX = dx / rawLen, dirZ = dz / rawLen;

            // Organic Small Island PO Box Banks can sit several tiles away from the PO hall across the yard;
            // if the raw walkway crosses a building tile or is over-long, connect the box bank cleanly to its nearest street edge.
            if (dest.IsPoBoxBank && (rawLen > 7.5f || SegmentCrossesBuilding(map, x0, z0, dirX, dirZ, rawLen)))
            {
                return TryResolvePoBoxWalkway(map, dest, out span);
            }

            // Trace from front wall out to rawLen + 1.2 m to locate the exact street boundary edge (if met).
            float maxSearch = rawLen + 1.2f;
            float tEnd = rawLen;
            bool meetsStreet = false;
            bool edgeHoriz = false;
            int edgeLine = 0;
            int edgeOutSign = 0;
            float edgeAlong = 0f;

            const float step = 0.1f;
            for (float t = 0.05f; t <= maxSearch; t += step)
            {
                float px = x0 + dirX * t, pz = z0 + dirZ * t;
                int tx = (int)MathF.Floor(px / Tile), tz = (int)MathF.Floor(pz / Tile);
                if (!map.InBounds(tx, tz) || map.IsWater(tx, tz))
                {
                    tEnd = MathF.Min(tEnd, MathF.Max(0f, t - step));
                    break;
                }
                if (map.GetTile(tx, tz) == TileType.Street)
                {
                    // Exact crossing coordinate onto this street tile.
                    if (MathF.Abs(dirX) >= MathF.Abs(dirZ))
                    {
                        int gridX = dirX > 0f ? tx : tx + 1;
                        float edgeX = gridX * Tile;
                        float hitT = (edgeX - x0) / dirX;
                        if (hitT >= 0.2f && hitT <= maxSearch)
                        {
                            tEnd = hitT;
                            meetsStreet = true;
                            edgeHoriz = false;
                            edgeLine = gridX;
                            edgeOutSign = dirX > 0f ? -1 : 1; // street edge faces opposite to walkway travel direction
                            edgeAlong = z0;
                        }
                    }
                    else
                    {
                        int gridZ = dirZ > 0f ? tz : tz + 1;
                        float edgeZ = gridZ * Tile;
                        float hitT = (edgeZ - z0) / dirZ;
                        if (hitT >= 0.2f && hitT <= maxSearch)
                        {
                            tEnd = hitT;
                            meetsStreet = true;
                            edgeHoriz = true;
                            edgeLine = gridZ;
                            edgeOutSign = dirZ > 0f ? -1 : 1;
                            edgeAlong = x0;
                        }
                    }
                    break;
                }
            }

            if (tEnd < 0.25f) return false;
            span = new WalkwaySpan(
                x0, z0, x0 + dirX * tEnd, z0 + dirZ * tEnd,
                dirX, dirZ, tEnd,
                meetsStreet, edgeHoriz, edgeLine, edgeOutSign, edgeAlong);
            return true;
        }

        private static bool TryResolvePoBoxWalkway(WorldMap map, DestinationDef dest, out WalkwaySpan span)
        {
            span = default;
            float mx = dest.MailboxX, mz = dest.MailboxZ;
            int mtx = (int)MathF.Floor(mx / Tile), mtz = (int)MathF.Floor(mz / Tile);
            if (!map.InBounds(mtx, mtz)) return false;

            // Search the 4 cardinal directions within 2 tiles for an adjacent street edge.
            int[] dxs = { 0, 0, 1, -1 };
            int[] dzs = { 1, -1, 0, 0 };
            float bestDist = float.MaxValue;
            WalkwaySpan best = default;
            for (int k = 0; k < 4; k++)
            {
                for (int dist = 1; dist <= 2; dist++)
                {
                    int stx = mtx + dxs[k] * dist, stz = mtz + dzs[k] * dist;
                    if (!map.InBounds(stx, stz) || map.GetTile(stx, stz) != TileType.Street) continue;
                    bool horiz = dzs[k] != 0;
                    int gridLine = horiz ? (dzs[k] > 0 ? stz : stz + 1) : (dxs[k] > 0 ? stx : stx + 1);
                    float edgeCoord = gridLine * Tile;
                    float x0 = mx - dxs[k] * 0.55f, z0 = mz - dzs[k] * 0.55f;
                    float x1 = horiz ? mx : edgeCoord, z1 = horiz ? edgeCoord : mz;
                    float len = MathF.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
                    if (len < 0.4f || len >= bestDist) continue;
                    bestDist = len;
                    best = new WalkwaySpan(
                        x0, z0, x1, z1,
                        dxs[k], dzs[k], len,
                        meetsStreet: true,
                        streetEdgeHorizontal: horiz,
                        streetEdgeGridLine: gridLine,
                        streetEdgeOutSign: horiz ? -dzs[k] : -dxs[k],
                        streetEdgeAlongCoord: horiz ? mx : mz);
                    break;
                }
            }
            if (bestDist < float.MaxValue)
            {
                span = best;
                return true;
            }
            // Standalone flagstone pad around the PO Box Bank if set back from streets.
            span = new WalkwaySpan(mx - 0.7f, mz, mx + 0.7f, mz, 1f, 0f, 1.4f, false, false, 0, 0, 0f);
            return true;
        }

        private static bool SegmentCrossesBuilding(WorldMap map, float x0, float z0, float dirX, float dirZ, float len)
        {
            for (float t = 0.35f; t < len - 0.1f; t += 0.4f)
            {
                int tx = (int)MathF.Floor((x0 + dirX * t) / Tile);
                int tz = (int)MathF.Floor((z0 + dirZ * t) / Tile);
                if (map.InBounds(tx, tz) && map.GetTile(tx, tz) == TileType.Building) return true;
            }
            return false;
        }

        /// <summary>
        /// Partitions a walkway into conforming flagstone runs and horizontal stone step flights
        /// wherever local terrain grade exceeds <see cref="StepGradeThreshold"/> (~10%).
        /// </summary>
        public static List<WalkwaySection> PlanWalkwaySections(WorldMap map, in WalkwaySpan walk)
        {
            var sections = new List<WalkwaySection>();
            if (walk.Length < 0.2f) return sections;

            int nSamples = Math.Max(2, (int)MathF.Ceiling(walk.Length / 0.45f));
            var ts = new float[nSamples + 1];
            var hs = new float[nSamples + 1];
            for (int i = 0; i <= nSamples; i++)
            {
                float t = walk.Length * i / nSamples;
                ts[i] = t;
                hs[i] = GroundSurfaceY(map, walk.X0 + walk.DirX * t, walk.Z0 + walk.DirZ * t);
            }

            // Mark sub-segments steeper than ~10% grade.
            var steep = new bool[nSamples];
            bool anySteep = false;
            float totalDelta = MathF.Abs(hs[nSamples] - hs[0]);
            bool overallSteep = totalDelta / MathF.Max(walk.Length, 0.01f) > StepGradeThreshold && totalDelta >= MinStairTotalRise;
            for (int i = 0; i < nSamples; i++)
            {
                float dt = ts[i + 1] - ts[i];
                float grade = dt > 1e-4f ? MathF.Abs(hs[i + 1] - hs[i]) / dt : 0f;
                if (grade > StepGradeThreshold)
                {
                    steep[i] = true;
                    anySteep = true;
                }
            }

            if (!anySteep && !overallSteep)
            {
                sections.Add(new WalkwaySection(0f, walk.Length, false, Array.Empty<StairStep>()));
                return sections;
            }

            if (overallSteep)
            {
                for (int i = 0; i < nSamples; i++) steep[i] = true;
            }
            else
            {
                // Merge tiny 1-sample flat gaps between two adjacent steep spans to avoid single-step jitter.
                for (int i = 1; i < nSamples - 1; i++)
                {
                    if (!steep[i] && steep[i - 1] && steep[i + 1])
                        steep[i] = true;
                }
            }

            // Emit contiguous flat / stair runs.
            int idx = 0;
            while (idx < nSamples)
            {
                bool isSteepRun = steep[idx];
                int end = idx + 1;
                while (end < nSamples && steep[end] == isSteepRun) end++;
                float ta = ts[idx], tb = ts[end];
                float runRise = MathF.Abs(hs[end] - hs[idx]);
                float runLen = tb - ta;

                if (isSteepRun && runRise >= MinStairTotalRise && runLen >= MinStepTreadDepth * 1.5f)
                {
                    var steps = BuildStepsForSpan(map, walk, ta, tb, hs[idx], hs[end]);
                    sections.Add(new WalkwaySection(ta, tb, true, steps));
                }
                else
                {
                    // Merge adjacent non-stair sections.
                    if (sections.Count > 0 && !sections[sections.Count - 1].IsStairs)
                    {
                        var prev = sections[sections.Count - 1];
                        sections[sections.Count - 1] = new WalkwaySection(prev.T0, tb, false, Array.Empty<StairStep>());
                    }
                    else
                    {
                        sections.Add(new WalkwaySection(ta, tb, false, Array.Empty<StairStep>()));
                    }
                }
                idx = end;
            }
            return sections;
        }

        private static StairStep[] BuildStepsForSpan(WorldMap map, in WalkwaySpan walk, float ta, float tb, float ha, float hb)
        {
            float runLen = tb - ta;
            float absRise = MathF.Abs(hb - ha);
            int maxByDepth = Math.Max(2, (int)MathF.Floor(runLen / MinStepTreadDepth));
            int ideal = Math.Max(2, (int)MathF.Round(absRise / TargetStepRiser));
            int count = Math.Clamp(ideal, 2, Math.Min(16, maxByDepth));

            float perpX = -walk.DirZ, perpZ = walk.DirX;
            var steps = new StairStep[count];
            for (int k = 0; k < count; k++)
            {
                float t0 = ta + runLen * k / count;
                float t1 = ta + runLen * (k + 1) / count;
                float tm = 0.5f * (t0 + t1);

                // Sample terrain across the step footprint (both ends and both edges) so the horizontal tread
                // never clips into the ground and the riser always sinks below the lowest corner.
                float maxG = float.MinValue, minG = float.MaxValue;
                foreach (float t in new[] { t0, tm, t1 })
                {
                    foreach (float s in new[] { -WalkwayHalfWidth, 0f, WalkwayHalfWidth })
                    {
                        float px = walk.X0 + walk.DirX * t + perpX * s;
                        float pz = walk.Z0 + walk.DirZ * t + perpZ * s;
                        float gMax = SurfaceMaxY(map, px, pz);
                        float gMin = SurfaceMinY(map, px, pz);
                        if (gMax > maxG) maxG = gMax;
                        if (gMin < minG) minG = gMin;
                    }
                }

                float interpY = ha + (hb - ha) * ((k + 0.5f) / count) + WalkwayLift;
                float treadY = MathF.Max(interpY, maxG + 0.035f);
                float riserBot = minG - CurbRetainingSink;
                steps[k] = new StairStep(t0, t1, treadY, riserBot);
            }
            return steps;
        }

        /// <summary>
        /// Collects all merged, corner-adjusted retaining stone curb runs along non-street land borders
        /// of every <see cref="TileType.Street"/> tile, with clean curb breaks subtracted where walkways
        /// or Post Office yard entrances meet the street.
        /// </summary>
        public static List<CurbSpan> CollectCurbs(WorldMap map, IReadOnlyList<WalkwaySpan> walkways)
        {
            // Collect curb break intervals keyed by (horizontal, gridLine, outSign).
            var breaks = new Dictionary<(bool Horiz, int GridLine, int OutSign), List<(float A, float B)>>();
            void AddBreak(bool horiz, int gridLine, int outSign, float center, float halfWidth)
            {
                var key = (horiz, gridLine, outSign);
                if (!breaks.TryGetValue(key, out var list))
                    breaks[key] = list = new List<(float, float)>();
                list.Add((center - halfWidth, center + halfWidth));
            }

            float walkBreakHalf = WalkwayHalfWidth + 0.18f;
            for (int i = 0; i < walkways.Count; i++)
            {
                var w = walkways[i];
                if (!w.MeetsStreet) continue;
                AddBreak(w.StreetEdgeHorizontal, w.StreetEdgeGridLine, w.StreetEdgeOutSign, w.StreetEdgeAlongCoord, walkBreakHalf);
            }

            // Leave a clean driveway apron break where a street directly borders the Post Office yard near SpawnPad or Intake.
            var po = map.PostOffice;
            for (int tz = 0; tz < map.Rows; tz++)
            {
                for (int tx = 0; tx < map.Cols; tx++)
                {
                    if (map.GetTile(tx, tz) != TileType.Street) continue;
                    TryAddPoDrivewayBreak(map, tx, tz, 0, -1, po.SpawnPadX, po.SpawnPadZ, AddBreak);
                    TryAddPoDrivewayBreak(map, tx, tz, 0, 1, po.SpawnPadX, po.SpawnPadZ, AddBreak);
                    TryAddPoDrivewayBreak(map, tx, tz, -1, 0, po.SpawnPadX, po.SpawnPadZ, AddBreak);
                    TryAddPoDrivewayBreak(map, tx, tz, 1, 0, po.SpawnPadX, po.SpawnPadZ, AddBreak);
                    TryAddPoDrivewayBreak(map, tx, tz, 0, -1, po.IntakeX, po.IntakeZ, AddBreak);
                    TryAddPoDrivewayBreak(map, tx, tz, 0, 1, po.IntakeX, po.IntakeZ, AddBreak);
                    TryAddPoDrivewayBreak(map, tx, tz, -1, 0, po.IntakeX, po.IntakeZ, AddBreak);
                    TryAddPoDrivewayBreak(map, tx, tz, 1, 0, po.IntakeX, po.IntakeZ, AddBreak);
                }
            }

            // Normalize / merge overlapping break intervals per line.
            foreach (var list in breaks.Values)
            {
                list.Sort((a, b) => a.A.CompareTo(b.A));
                int w = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    if (w == 0 || list[i].A > list[w - 1].B) list[w++] = list[i];
                    else if (list[i].B > list[w - 1].B) list[w - 1] = (list[w - 1].A, list[i].B);
                }
                if (w < list.Count) list.RemoveRange(w, list.Count - w);
            }

            bool HasBreakAt(bool horiz, int gridLine, int outSign, float coord)
            {
                if (!breaks.TryGetValue((horiz, gridLine, outSign), out var list)) return false;
                for (int i = 0; i < list.Count; i++)
                    if (coord >= list[i].A - 0.01f && coord <= list[i].B + 0.01f) return true;
                return false;
            }

            var spans = new List<CurbSpan>();

            // 1. Horizontal curb runs (North: dz=-1 on gridLine=tz; South: dz=+1 on gridLine=tz+1).
            for (int tz = 0; tz < map.Rows; tz++)
            {
                for (int outSign = -1; outSign <= 1; outSign += 2)
                {
                    int gridZ = outSign < 0 ? tz : tz + 1;
                    int nbZ = tz + outSign;
                    if (nbZ < 0 || nbZ >= map.Rows) continue;

                    int tx = 0;
                    while (tx < map.Cols)
                    {
                        if (map.GetTile(tx, tz) != TileType.Street || !IsCurbEligibleNeighbor(map, tx, nbZ))
                        {
                            tx++;
                            continue;
                        }
                        int startTx = tx;
                        while (tx < map.Cols && map.GetTile(tx, tz) == TileType.Street && IsCurbEligibleNeighbor(map, tx, nbZ))
                            tx++;
                        int endTx = tx;

                        float s0 = startTx * Tile;
                        float s1 = endTx * Tile;

                        // Exact non-overlapping corner adjustment on X-curbs:
                        // Convex corner -> extend outward by CurbOut; Concave corner -> inset by CurbOut.
                        bool westIsStreet = map.InBounds(startTx - 1, tz) && map.GetTile(startTx - 1, tz) == TileType.Street;
                        bool westNbIsStreet = map.InBounds(startTx - 1, nbZ) && map.GetTile(startTx - 1, nbZ) == TileType.Street;
                        if (!westIsStreet && IsCurbEligibleNeighbor(map, startTx - 1, tz))
                            s0 -= CurbOut;
                        else if (westIsStreet && westNbIsStreet)
                            s0 += CurbOut;

                        bool eastIsStreet = map.InBounds(endTx, tz) && map.GetTile(endTx, tz) == TileType.Street;
                        bool eastNbIsStreet = map.InBounds(endTx, nbZ) && map.GetTile(endTx, nbZ) == TileType.Street;
                        if (!eastIsStreet && IsCurbEligibleNeighbor(map, endTx, tz))
                            s1 += CurbOut;
                        else if (eastIsStreet && eastNbIsStreet)
                            s1 -= CurbOut;

                        EmitCurbWithBreaks(spans, true, gridZ, outSign, s0, s1, breaks);
                    }
                }
            }

            // 2. Vertical curb runs (West: dx=-1 on gridLine=tx; East: dx=+1 on gridLine=tx+1).
            for (int tx = 0; tx < map.Cols; tx++)
            {
                for (int outSign = -1; outSign <= 1; outSign += 2)
                {
                    int gridX = outSign < 0 ? tx : tx + 1;
                    int nbX = tx + outSign;
                    if (nbX < 0 || nbX >= map.Cols) continue;

                    int tz = 0;
                    while (tz < map.Rows)
                    {
                        if (map.GetTile(tx, tz) != TileType.Street || !IsCurbEligibleNeighbor(map, nbX, tz))
                        {
                            tz++;
                            continue;
                        }
                        int startTz = tz;
                        while (tz < map.Rows && map.GetTile(tx, tz) == TileType.Street && IsCurbEligibleNeighbor(map, nbX, tz))
                            tz++;
                        int endTz = tz;

                        float s0 = startTz * Tile;
                        float s1 = endTz * Tile;

                        // Vertical curbs butt cleanly against X-curbs at convex corners (inset by CurbIn when the X-curb exists)
                        // and stop right on the grid line at concave corners (filling the outer corner pocket cleanly).
                        bool northIsStreet = map.InBounds(tx, startTz - 1) && map.GetTile(tx, startTz - 1) == TileType.Street;
                        if (!northIsStreet && IsCurbEligibleNeighbor(map, tx, startTz - 1)
                            && !HasBreakAt(true, startTz, -1, gridX * Tile))
                            s0 += CurbIn;

                        bool southIsStreet = map.InBounds(tx, endTz) && map.GetTile(tx, endTz) == TileType.Street;
                        if (!southIsStreet && IsCurbEligibleNeighbor(map, tx, endTz)
                            && !HasBreakAt(true, endTz, 1, gridX * Tile))
                            s1 -= CurbIn;

                        EmitCurbWithBreaks(spans, false, gridX, outSign, s0, s1, breaks);
                    }
                }
            }

            return spans;
        }

        private static void TryAddPoDrivewayBreak(
            WorldMap map, int tx, int tz, int dx, int dz, float targetX, float targetZ,
            Action<bool, int, int, float, float> addBreak)
        {
            int nx = tx + dx, nz = tz + dz;
            if (!map.InBounds(nx, nz) || map.GetTile(nx, nz) != TileType.Yard) return;
            bool horiz = dz != 0;
            int gridLine = horiz ? (dz < 0 ? tz : tz + 1) : (dx < 0 ? tx : tx + 1);
            float edgeCoord = gridLine * Tile;
            float perpDist = horiz ? (targetZ - edgeCoord) * dz : (targetX - edgeCoord) * dx;
            if (perpDist < -0.5f || perpDist > 5.5f) return;
            float along = horiz ? targetX : targetZ;
            float tileA = (horiz ? tx : tz) * Tile;
            if (along >= tileA - 1.6f && along <= tileA + Tile + 1.6f)
                addBreak(horiz, gridLine, horiz ? dz : dx, along, 1.55f);
        }

        private static void EmitCurbWithBreaks(
            List<CurbSpan> spans, bool horiz, int gridLine, int outSign, float s0, float s1,
            Dictionary<(bool, int, int), List<(float A, float B)>> breaks)
        {
            const float MinSpan = 0.14f;
            if (s1 - s0 < MinSpan) return;

            if (!breaks.TryGetValue((horiz, gridLine, outSign), out var list) || list.Count == 0)
            {
                spans.Add(new CurbSpan(horiz, gridLine, outSign, s0, s1, false, false));
                return;
            }

            float cur = s0;
            bool curTaperStart = false;
            for (int i = 0; i < list.Count; i++)
            {
                float b0 = list[i].A, b1 = list[i].B;
                if (b1 <= cur) continue;
                if (b0 >= s1) break;
                if (b0 > cur + MinSpan)
                    spans.Add(new CurbSpan(horiz, gridLine, outSign, cur, MathF.Min(b0, s1), curTaperStart, taperEnd: true));
                cur = MathF.Max(cur, b1);
                curTaperStart = true;
                if (cur >= s1) break;
            }
            if (s1 - cur >= MinSpan)
                spans.Add(new CurbSpan(horiz, gridLine, outSign, cur, s1, curTaperStart, taperEnd: false));
        }

        /// <summary>
        /// Computes retaining stone curb profile heights at a station along a curb edge:
        /// top cap rises cleanly above both road deck and adjacent verge, while the retaining skirt
        /// extends strictly below <c>min(hStreet, hAdjacent) - 0.18 m</c>.
        /// </summary>
        public static void SampleCurbProfile(
            WorldMap map, bool horiz, float edgeCoord, int outSign, float along, float taperFactor,
            out float topY, out float innerBottomY, out float outerBottomY, out float hStreet, out float hAdjacent)
        {
            float inCoord = edgeCoord - outSign * CurbIn;
            float outCoord = edgeCoord + outSign * CurbOut;
            float adjCoord = edgeCoord + outSign * 0.55f;

            float xIn = horiz ? along : inCoord, zIn = horiz ? inCoord : along;
            float xEdge = horiz ? along : edgeCoord, zEdge = horiz ? edgeCoord : along;
            float xOut = horiz ? along : outCoord, zOut = horiz ? outCoord : along;
            float xAdj = horiz ? along : adjCoord, zAdj = horiz ? adjCoord : along;

            hStreet = GroundSurfaceY(map, xIn, zIn);
            float hEdge = GroundSurfaceY(map, xEdge, zEdge);
            float hOut = GroundSurfaceY(map, xOut, zOut);
            hAdjacent = GroundSurfaceY(map, xAdj, zAdj);

            // Reinforce retaining curb lip slightly on steeper hillside/terrace cuts.
            float gradeJump = MathF.Abs(hAdjacent - hStreet);
            float extraWall = Math.Clamp((gradeJump - 0.15f) * 0.18f, 0f, 0.08f);

            float fullTopY = MathF.Max(
                hStreet + RoadLift + CurbAboveRoad + extraWall,
                MathF.Max(hEdge, hOut) + CurbAboveVerge);
            float droppedTopY = MathF.Max(hStreet + RoadLift + 0.025f, hEdge + 0.025f);
            float t = Math.Clamp(taperFactor, 0f, 1f);
            topY = droppedTopY + (fullTopY - droppedTopY) * t;

            float minStreet = MathF.Min(SurfaceMinY(map, xIn, zIn), SurfaceMinY(map, xEdge, zEdge));
            float minAdj = MathF.Min(SurfaceMinY(map, xOut, zOut), SurfaceMinY(map, xAdj, zAdj));
            innerBottomY = minStreet - 0.12f;
            outerBottomY = MathF.Min(minStreet, minAdj) - CurbRetainingSink;
        }

        /// <summary>True if a street tile bridges a steep grade (&gt; ~10%) requiring retaining ramp reinforcement.</summary>
        public static bool IsSteepStreetRamp(WorldMap map, int tx, int tz)
        {
            if (map.Relief == null || !map.InBounds(tx, tz) || map.GetTile(tx, tz) != TileType.Street) return false;
            float maxGrade = map.TileMaxSlopeCm(tx, tz) / (Tile * 100f);
            return maxGrade > RampStreetGradeThreshold;
        }

        /// <summary>Sampled terrain geometry for a slope-aware bench and its grounded leveling plinth.</summary>
        public readonly struct BenchPlacement
        {
            public readonly float CenterX, CenterZ;
            public readonly float BaseY;
            public readonly float PlinthTopY;
            public readonly float PlinthBottomY;
            public readonly bool NeedsPlinth;
            public readonly float H0, H1, HMid, MinH, MaxH;

            public BenchPlacement(float cx, float cz, float baseY, float plinthTopY, float plinthBottomY,
                bool needsPlinth, float h0, float h1, float hMid, float minH, float maxH)
            {
                CenterX = cx; CenterZ = cz;
                BaseY = baseY;
                PlinthTopY = plinthTopY;
                PlinthBottomY = plinthBottomY;
                NeedsPlinth = needsPlinth;
                H0 = h0; H1 = h1; HMid = hMid; MinH = minH; MaxH = maxH;
            }
        }

        /// <summary>
        /// Samples <see cref="WorldMap.HeightAt"/> at both bench endpoints, midpoint, and the 4 leg footprint
        /// corners so the bench seats cleanly with zero floating legs or hill clipping.
        /// </summary>
        public static BenchPlacement ComputeBenchPlacement(WorldMap map, float x0, float z0, float x1, float z1, float yaw)
        {
            float mx = (x0 + x1) * 0.5f;
            float mz = (z0 + z1) * 0.5f;
            float h0 = map.HeightAt(x0, z0);
            float h1 = map.HeightAt(x1, z1);
            float hMid = map.HeightAt(mx, mz);

            float minH = MathF.Min(h0, MathF.Min(h1, hMid));
            float maxH = MathF.Max(h0, MathF.Max(h1, hMid));

            // Local +X = (cos(yaw), 0, -sin(yaw)), local +Z = (sin(yaw), 0, cos(yaw)) matching Godot Basis(Up, yaw).
            float cosY = MathF.Cos(yaw), sinY = MathF.Sin(yaw);
            const float halfLen = 0.80f;
            const float halfDep = 0.34f;
            foreach (float lx in new[] { -halfLen, 0f, halfLen })
            {
                foreach (float lz in new[] { -halfDep, halfDep })
                {
                    float wx = mx + lx * cosY + lz * sinY;
                    float wz = mz - lx * sinY + lz * cosY;
                    float gMin = SurfaceMinY(map, wx, wz);
                    float gMax = SurfaceMaxY(map, wx, wz);
                    if (gMin < minH) minH = gMin;
                    if (gMax > maxH) maxH = gMax;
                }
            }

            bool needsPlinth = (maxH - minH) > 0.005f;
            if (!needsPlinth)
            {
                return new BenchPlacement(mx, mz, hMid, hMid, hMid - BenchPlinthSink, false, h0, h1, hMid, minH, maxH);
            }

            // Seat level just above the highest uphill corner on a grounded stone leveling plinth extending below minH - 0.15 m.
            float baseY = maxH + 0.03f;
            float plinthTop = baseY + 0.01f;
            float plinthBot = minH - BenchPlinthSink;
            return new BenchPlacement(mx, mz, baseY, plinthTop, plinthBot, true, h0, h1, hMid, minH, maxH);
        }

        /// <summary>Sampled terrain geometry for a plumb streetlamp and its grounded base plinth.</summary>
        public readonly struct LampPlacement
        {
            public readonly float BaseY;
            public readonly float PlinthTopY;
            public readonly float PlinthBottomY;
            public readonly float MinY, MaxY;

            public LampPlacement(float baseY, float plinthTopY, float plinthBottomY, float minY, float maxY)
            {
                BaseY = baseY;
                PlinthTopY = plinthTopY;
                PlinthBottomY = plinthBottomY;
                MinY = minY;
                MaxY = maxY;
            }
        }

        /// <summary>
        /// Samples terrain around a streetlamp's base footprint (radius 0.25 m) and returns the plumb
        /// post base and grounded plinth vertical bounds (extending below <c>minY - 0.15 m</c>).
        /// </summary>
        public static LampPlacement ComputeLampPlacement(WorldMap map, float x, float z)
        {
            const float r = 0.25f;
            const float d = 0.177f; // r * sqrt(2)/2
            float centerH = map.HeightAt(x, z);
            float minY = MathF.Min(centerH, GroundSurfaceY(map, x, z));
            float maxY = MathF.Max(centerH, GroundSurfaceY(map, x, z));

            (float Ox, float Oz)[] offsets =
            {
                (r, 0f), (-r, 0f), (0f, r), (0f, -r),
                (d, d), (d, -d), (-d, d), (-d, -d),
            };
            for (int i = 0; i < offsets.Length; i++)
            {
                float sx = x + offsets[i].Ox, sz = z + offsets[i].Oz;
                float gMin = SurfaceMinY(map, sx, sz);
                float gMax = SurfaceMaxY(map, sx, sz);
                if (gMin < minY) minY = gMin;
                if (gMax > maxY) maxY = gMax;
            }

            float baseY = (maxY - minY) > 0.005f ? maxY + 0.015f : centerH;
            float plinthTop = baseY + 0.05f;
            float plinthBot = minY - LampPlinthSink;
            return new LampPlacement(baseY, plinthTop, plinthBot, minY, maxY);
        }

        /// <summary>Sampled fence bay & picket vertical layout along terrain.</summary>
        public readonly struct FencePicketSample
        {
            public readonly float AlongX;
            public readonly float GroundY;
            public readonly float BottomY;
            public readonly float TopY;
            public readonly bool IsPost;

            public FencePicketSample(float alongX, float groundY, float bottomY, float topY, bool isPost)
            {
                AlongX = alongX;
                GroundY = groundY;
                BottomY = bottomY;
                TopY = topY;
                IsPost = isPost;
            }
        }

        public readonly struct FenceRailSpan
        {
            public readonly float X0, Y0, X1, Y1;
            public readonly float Length;
            public readonly float PitchRad;

            public FenceRailSpan(float x0, float y0, float x1, float y1, float length, float pitchRad)
            {
                X0 = x0; Y0 = y0; X1 = x1; Y1 = y1;
                Length = length;
                PitchRad = pitchRad;
            }
        }

        /// <summary>
        /// Computes grounded plumb post/picket heights and pitched horizontal rail bays for a fence span
        /// from <c>(x0, z0)</c> to <c>(x1, z1)</c>, sampling <see cref="WorldMap.HeightAt"/> at both
        /// endpoints and every picket/post.
        /// </summary>
        public static void PlanFence(
            WorldMap map, float x0, float z0, float x1, float z1,
            out float horizLength, out FencePicketSample[] samples, out FenceRailSpan[] bays)
        {
            float dx = x1 - x0, dz = z1 - z0;
            horizLength = MathF.Sqrt(dx * dx + dz * dz);
            if (horizLength < 0.1f)
            {
                samples = Array.Empty<FencePicketSample>();
                bays = Array.Empty<FenceRailSpan>();
                return;
            }

            int pickets = Math.Max(2, (int)MathF.Round(horizLength / 0.27f));
            int bayCount = horizLength > 2.8f ? Math.Max(2, (int)MathF.Ceiling(horizLength / 2.4f)) : 1;

            var postIndices = new int[bayCount + 1];
            var isPost = new bool[pickets + 1];
            for (int b = 0; b <= bayCount; b++)
            {
                int idx = b == bayCount ? pickets : (int)MathF.Round(b * pickets / (float)bayCount);
                postIndices[b] = idx;
                isPost[idx] = true;
            }

            var groundYs = new float[pickets + 1];
            var sinkYs = new float[pickets + 1];
            var alongXs = new float[pickets + 1];
            for (int i = 0; i <= pickets; i++)
            {
                float u = i / (float)pickets;
                float wx = x0 + dx * u;
                float wz = z0 + dz * u;
                alongXs[i] = horizLength * u;
                float h = map.HeightAt(wx, wz);
                groundYs[i] = h;
                sinkYs[i] = MathF.Min(h, GroundSurfaceY(map, wx, wz)) - FencePostSink;
            }

            bays = new FenceRailSpan[bayCount];
            var bayLineYs = new float[pickets + 1];
            for (int b = 0; b < bayCount; b++)
            {
                int ia = postIndices[b], ib = postIndices[b + 1];
                float xa = alongXs[ia], xb = alongXs[ib];
                float ya = groundYs[ia], yb = groundYs[ib];
                float dxb = xb - xa, dyb = yb - ya;
                float railLen = MathF.Sqrt(dxb * dxb + dyb * dyb);
                float pitch = MathF.Atan2(dyb, dxb);
                bays[b] = new FenceRailSpan(xa, ya, xb, yb, railLen, pitch);

                for (int i = ia; i <= ib; i++)
                {
                    float frac = ib > ia ? (i - ia) / (float)(ib - ia) : 0f;
                    bayLineYs[i] = ya + dyb * frac;
                }
            }

            samples = new FencePicketSample[pickets + 1];
            for (int i = 0; i <= pickets; i++)
            {
                bool post = isPost[i];
                float aboveGround = post ? 0.99f : 0.82f;
                float topY = MathF.Max(groundYs[i], bayLineYs[i]) + aboveGround;
                float botY = MathF.Min(sinkYs[i], bayLineYs[i] - FencePostSink);
                samples[i] = new FencePicketSample(alongXs[i], groundYs[i], botY, topY, post);
            }
        }

        /// <summary>
        /// Computes street sign post ground elevation and sunk bottom Y (<c>&lt;= minLocalY - 0.20 m</c>).
        /// </summary>
        public static void ComputeStreetSignHeights(
            WorldMap map, float wx, float wz, Func<float, float, float>? outerHeightAt,
            out float groundY, out float postBottomY)
        {
            float SampleAt(float sx, float sz)
            {
                if (outerHeightAt != null && (sx < 0f || sz < 0f || sx > map.WidthM || sz > map.DepthM))
                    return outerHeightAt(sx, sz);
                return map.HeightAt(sx, sz);
            }
            float SampleMinAt(float sx, float sz)
            {
                if (outerHeightAt != null && (sx < 0f || sz < 0f || sx > map.WidthM || sz > map.DepthM))
                    return outerHeightAt(sx, sz);
                return SurfaceMinY(map, sx, sz);
            }

            groundY = SampleAt(wx, wz);
            float minY = SampleMinAt(wx, wz);
            const float r = 0.14f;
            minY = MathF.Min(minY, SampleMinAt(wx - r, wz));
            minY = MathF.Min(minY, SampleMinAt(wx + r, wz));
            minY = MathF.Min(minY, SampleMinAt(wx, wz - r));
            minY = MathF.Min(minY, SampleMinAt(wx, wz + r));
            postBottomY = minY - StreetSignPostSink;
        }

        /// <summary>
        /// Computes pitch, vertical center, and scaleY for one town-edge hedge block sampled at both
        /// endpoints, midpoint, and lateral edges so the hedge follows the terrain slope with zero floating.
        /// </summary>
        public static void ComputeHedgeBlock(
            float segLen, float h0, float hMid, float h1, float hSideMin, float grow,
            out float pitchRad, out float centerY, out float scaleY, out float scaleX)
        {
            float dh = h1 - h0;
            pitchRad = segLen > 1e-4f ? MathF.Atan2(dh, segLen) : 0f;
            float hChord = 0.5f * (h0 + h1);
            float topY = MathF.Max(hMid, hChord) + 1.225f * grow;
            float botY = MathF.Min(MathF.Min(hMid, hChord), hSideMin) - HedgeBaseSink;
            scaleY = MathF.Max(0.25f, (topY - botY) / 1.25f);
            centerY = 0.5f * (topY + botY);
            scaleX = segLen > 1e-4f ? MathF.Sqrt(segLen * segLen + dh * dh) / segLen : 1f;
        }
    }
}
