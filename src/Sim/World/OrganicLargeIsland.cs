using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Sim.World
{
    /// <summary>
    /// Deterministic V-03 Large Island irregular multi-lobe coastline and C²-smooth high-magnitude
    /// (~20–22 m) relief generator. Faithful C# port of §5.4 (<c>generate_large_island_irregular</c>
    /// in <c>organic_terrain_loop.py</c>), reusing all deterministic primitives from
    /// <see cref="OrganicSmallIsland"/> (integer <see cref="OrganicSmallIsland.Hash2D"/> only;
    /// no <see cref="Random"/>, no nondeterministic hash/dictionary iteration order).
    /// Also derives the seamless playable corner heightfield for <see cref="LargeIslandGenerator"/>'s
    /// towns, pinning beach/water/inlet banks/Business Docks/ferry terminals to 0 cm with 0 cliffs.
    /// </summary>
    internal static class OrganicLargeIsland
    {
        public const int DefaultCols = 200;
        public const int DefaultRows = 200;
        internal const double BeachWidth = 3.0;

        internal static readonly string[] LargeArchNames = { "boot", "diag", "twin", "hook", "L", "comma" };

        internal sealed class Result
        {
            public int Cols { get; init; }
            public int Rows { get; init; }
            public uint Seed { get; init; }
            public uint NoiseSeed { get; init; }
            public string Archetype { get; init; } = "";
            public bool[] LandMask { get; init; } = Array.Empty<bool>();
            public double[] SdfTile { get; init; } = Array.Empty<double>();
            public short[] CornersCm { get; init; } = Array.Empty<short>();
            public (int Cx, int Cz)[] Peaks { get; init; } = Array.Empty<(int, int)>();
            public int HarbourMx { get; init; }
            public int HarbourMz { get; init; }
            public double HarbourNx { get; init; }
            public double HarbourNz { get; init; }
            public int LandComponentCount { get; init; }
            public int LandTiles { get; init; }
            public int MaxHeightCm { get; init; }
            public int MaxSlopeCm { get; init; }
            public int CliffTiles { get; init; }
        }

        /// <summary>Assigns the §5.2 Large Island silhouette archetype for <paramref name="seed"/>.</summary>
        public static string AssignArchetype(uint seed)
        {
            switch (seed)
            {
                case 42: return "boot";
                case 7: return "diag";
                case 101: return "twin";
                case 202: return "hook";
            }
            return LargeArchNames[OrganicSmallIsland.Hash2D(seed, 77, 3) % (uint)LargeArchNames.Length];
        }

        /// <summary>
        /// Runs the §5.4 Large Island 200×200 irregular multi-lobe coastline + C²-smooth ~20–22 m
        /// ridge heightfield pipeline. For <paramref name="salt"/> == 0 on 200×200, reproduces
        /// <c>generate_large_island_irregular</c> in <c>organic_terrain_loop.py</c>.
        /// </summary>
        public static Result Generate(uint seed, int cols = DefaultCols, int rows = DefaultRows, int salt = 0)
        {
            int cc = cols + 1, cr = rows + 1;
            int cornerLen = cr * cc;
            uint nseed = unchecked(seed * 2654435761u + 503u + (uint)salt * 7919u);

            var (land, arch, _) = OrganicSmallIsland.IslandMask(
                seed, cols, rows, LargeArchNames,
                margin: 6, warp: 0.12, thr: 0.58, scale: 1.0, salt: salt, period: 44.0,
                assignArchetype: AssignArchetype);

            var (hx, hz, hnx, hnz, _) = OrganicSmallIsland.FindHarbour(land, cols, rows, nseed);
            var (carvedLand, mx, mz, _, _) = OrganicSmallIsland.CarveCove(
                land, cols, rows, hx, hz, hnx, hnz,
                depth: 11.0, rx: 14.0, rz: 12.0);
            land = carvedLand;

            var (_, comps) = OrganicSmallIsland.Components(land, cols, rows);

            var notLand = new bool[land.Length];
            int landTiles = 0;
            for (int i = 0; i < land.Length; i++)
            {
                notLand[i] = !land[i];
                if (land[i]) landTiles++;
            }
            var dIn = OrganicSmallIsland.Chamfer(notLand, cols, rows);
            var dOut = OrganicSmallIsland.Chamfer(land, cols, rows);
            var sdfTile = new double[land.Length];
            for (int i = 0; i < land.Length; i++)
                sdfTile[i] = land[i] ? dIn[i] - 0.5 : -(dOut[i] - 0.5);

            var sdfC = new double[cornerLen];
            for (int cz = 0; cz < cr; cz++)
            {
                int crow = cz * cc;
                for (int cx = 0; cx < cc; cx++)
                {
                    double sum = 0.0;
                    int cnt = 0;
                    for (int tz = cz - 1; tz <= cz; tz++)
                    {
                        if (tz < 0 || tz >= rows) continue;
                        int trow = tz * cols;
                        for (int tx = cx - 1; tx <= cx; tx++)
                        {
                            if (tx < 0 || tx >= cols) continue;
                            sum += sdfTile[trow + tx];
                            cnt++;
                        }
                    }
                    sdfC[crow + cx] = sum / cnt;
                }
            }

            var pinnedC = new bool[cornerLen];
            var dcoastC = new double[cornerLen];
            double dmax = 0.0;
            const double beachThreshold = BeachWidth - 0.5;
            for (int i = 0; i < cornerLen; i++)
            {
                pinnedC[i] = sdfC[i] < beachThreshold;
                double dc = Math.Max(0.0, sdfC[i] - beachThreshold);
                dcoastC[i] = dc;
                if (dc > dmax) dmax = dc;
            }

            // Hill centres: separated inland maxima (dCoast > 6, stride 3, >= 42 tiles apart).
            var cand = new List<(double Score, int Cx, int Cz)>();
            for (int cz = 2; cz < cr - 2; cz += 3)
            {
                int crow = cz * cc;
                for (int cx = 2; cx < cc - 2; cx += 3)
                {
                    double dc = dcoastC[crow + cx];
                    if (dc > 6.0)
                        cand.Add((dc + 3.0 * (OrganicSmallIsland.Rnd(nseed, 400 + crow + cx) - 0.5), cx, cz));
                }
            }
            cand.Sort((a, b) =>
            {
                int cmp = b.Score.CompareTo(a.Score);
                if (cmp != 0) return cmp;
                cmp = b.Cx.CompareTo(a.Cx);
                return cmp != 0 ? cmp : b.Cz.CompareTo(a.Cz);
            });

            var peaks = new List<(int Cx, int Cz)>(3);
            for (int i = 0; i < cand.Count && peaks.Count < 3; i++)
            {
                int cx = cand[i].Cx, cz = cand[i].Cz;
                bool ok = true;
                for (int j = 0; j < peaks.Count; j++)
                {
                    double dx = cx - peaks[j].Cx, dz = cz - peaks[j].Cz;
                    if (Math.Sqrt(dx * dx + dz * dz) < 42.0) { ok = false; break; }
                }
                if (ok) peaks.Add((cx, cz));
            }
            if (peaks.Count == 0) peaks.Add((cols / 2, rows / 2));

            double[] amps = { 1750.0, 1450.0, 1100.0 };
            if ((OrganicSmallIsland.Hash2D(nseed, 5, 9) & 1u) != 0u && peaks.Count > 1)
                (amps[0], amps[1]) = (amps[1], amps[0]);

            var hills = new (double Px, double Pz, double Hr, double Hh)[peaks.Count];
            for (int k = 0; k < peaks.Count; k++)
                hills[k] = (peaks[k].Cx, peaks[k].Cz, 70.0 + 8.0 * k, amps[k]);

            double deepX = peaks[0].Cx, deepZ = peaks[0].Cz;
            double hmx = mx + 0.5, hmz = mz + 0.5;
            double ax = hmx - deepX, az = hmz - deepZ;
            double alen2 = Math.Max(1.0, ax * ax + az * az);
            double dmaxSafe = Math.Max(1.0, dmax);

            var h = new double[cornerLen];
            for (int cz = 0; cz < cr; cz++)
            {
                int crow = cz * cc;
                for (int cx = 0; cx < cc; cx++)
                {
                    int idx = crow + cx;
                    if (pinnedC[idx]) continue;
                    double cd = dcoastC[idx];
                    double tCd = Math.Min(1.0, cd / dmaxSafe);
                    double dome = 2100.0 * (0.55 * tCd + 0.45 * OrganicSmallIsland.Quintic(tCd));
                    double cEnv = OrganicSmallIsland.Quintic(cd / 26.0);
                    double baseFbm = (OrganicSmallIsland.Fbm(nseed, cx, cz, 80.0, 3) - 0.35) * 560.0;
                    double raw = dome + baseFbm;
                    for (int k = 0; k < hills.Length; k++)
                    {
                        var hl = hills[k];
                        double dx = cx - hl.Px, dz = cz - hl.Pz;
                        double d2 = dx * dx + dz * dz;
                        double hr2 = hl.Hr * hl.Hr;
                        if (d2 < hr2)
                        {
                            double u = 1.0 - d2 / hr2;
                            raw += hl.Hh * (u * u * u);
                        }
                    }
                    double tV = Math.Clamp(((cx - deepX) * ax + (cz - deepZ) * az) / alen2, 0.0, 1.0);
                    double qx = deepX + ax * tV, qz = deepZ + az * tV;
                    double vd = Math.Sqrt((cx - qx) * (cx - qx) + (cz - qz) * (cz - qz));
                    if (vd < 34.0)
                    {
                        double u = 1.0 - (vd * vd) / (34.0 * 34.0);
                        raw -= 520.0 * (u * u * u) * (0.35 + 0.65 * OrganicSmallIsland.Quintic(tV));
                    }
                    double dH = Math.Sqrt((cx - hmx) * (cx - hmx) + (cz - hmz) * (cz - hmz));
                    double poEnv = 0.14 + 0.86 * OrganicSmallIsland.Quintic(dH / 40.0);
                    double val = raw * cEnv * poEnv;
                    val = Math.Min(val, Math.Min(cd * 60.0, dH * 30.0 + 120.0));
                    h[idx] = Math.Clamp(val, 0.0, 2700.0);
                }
            }

            h = OrganicSmallIsland.Laplacian9(h, cc, cr, 22, fixedMask: pinnedC);
            double pk = 0.0;
            for (int i = 0; i < cornerLen; i++) if (h[i] > pk) pk = h[i];
            if (pk > 1.0)
            {
                double target = Math.Clamp(pk, 2100.0, 2350.0);
                double fac = target / pk;
                for (int i = 0; i < cornerLen; i++) h[i] *= fac;
            }
            h = OrganicSmallIsland.Laplacian9(h, cc, cr, 4, fixedMask: pinnedC);

            var corners = new short[cornerLen];
            int maxHeightCm = 0;
            for (int i = 0; i < cornerLen; i++)
            {
                int v = pinnedC[i] ? 0 : (int)Math.Round(h[i]);
                short s = (short)Math.Clamp(v, short.MinValue, short.MaxValue);
                corners[i] = s;
                if (s > maxHeightCm) maxHeightCm = s;
            }

            int maxSlopeCm = 0, cliffs = 0;
            for (int tz = 0; tz < rows; tz++)
            {
                int trow = tz * cols;
                int crow = tz * cc;
                for (int tx = 0; tx < cols; tx++)
                {
                    if (!land[trow + tx]) continue;
                    int c00 = corners[crow + tx], c10 = corners[crow + tx + 1];
                    int c01 = corners[crow + cc + tx], c11 = corners[crow + cc + tx + 1];
                    int s = Math.Max(
                        Math.Max(Math.Abs(c10 - c00), Math.Abs(c11 - c01)),
                        Math.Max(Math.Abs(c01 - c00), Math.Abs(c11 - c10)));
                    if (s > maxSlopeCm) maxSlopeCm = s;
                    if (s > IslandTerrain.CliffSlopeCm) cliffs++;
                }
            }

            return new Result
            {
                Cols = cols,
                Rows = rows,
                Seed = seed,
                NoiseSeed = nseed,
                Archetype = arch,
                LandMask = land,
                SdfTile = sdfTile,
                CornersCm = corners,
                Peaks = peaks.ToArray(),
                HarbourMx = mx,
                HarbourMz = mz,
                HarbourNx = hnx,
                HarbourNz = hnz,
                LandComponentCount = comps.Count,
                LandTiles = landTiles,
                MaxHeightCm = maxHeightCm,
                MaxSlopeCm = maxSlopeCm,
                CliffTiles = cliffs,
            };
        }

        /// <summary>Bilinearly samples <paramref name="organic"/>'s tile SDF at fractional tile coordinates (u, v).</summary>
        internal static double SampleSdf(Result organic, double u, double v)
        {
            double fx = Math.Clamp(u - 0.5, 0.0, organic.Cols - 1.0);
            double fz = Math.Clamp(v - 0.5, 0.0, organic.Rows - 1.0);
            int x0 = (int)Math.Floor(fx), z0 = (int)Math.Floor(fz);
            int x1 = Math.Min(organic.Cols - 1, x0 + 1);
            int z1 = Math.Min(organic.Rows - 1, z0 + 1);
            double tx = fx - x0, tz = fz - z0;
            int w = organic.Cols;
            double s00 = organic.SdfTile[z0 * w + x0];
            double s10 = organic.SdfTile[z0 * w + x1];
            double s01 = organic.SdfTile[z1 * w + x0];
            double s11 = organic.SdfTile[z1 * w + x1];
            double a = s00 * (1.0 - tx) + s10 * tx;
            double b = s01 * (1.0 - tx) + s11 * tx;
            return a * (1.0 - tz) + b * tz;
        }

        /// <summary>Bilinearly samples <paramref name="organic"/>'s corner heightfield (cm) at fractional corner coords (u, v).</summary>
        internal static double SampleReliefCm(Result organic, double u, double v)
        {
            double fx = Math.Clamp(u, 0.0, organic.Cols);
            double fz = Math.Clamp(v, 0.0, organic.Rows);
            int x0 = Math.Min(organic.Cols - 1, (int)Math.Floor(fx));
            int z0 = Math.Min(organic.Rows - 1, (int)Math.Floor(fz));
            int x1 = x0 + 1, z1 = z0 + 1;
            double tx = fx - x0, tz = fz - z0;
            int stride = organic.Cols + 1;
            double h00 = organic.CornersCm[z0 * stride + x0];
            double h10 = organic.CornersCm[z0 * stride + x1];
            double h01 = organic.CornersCm[z1 * stride + x0];
            double h11 = organic.CornersCm[z1 * stride + x1];
            double a = h00 * (1.0 - tx) + h10 * tx;
            double b = h01 * (1.0 - tx) + h11 * tx;
            return a * (1.0 - tz) + b * tz;
        }

        /// <summary>
        /// Deterministically chooses the town grid's origin <c>(TownX, TownZ)</c> on the southern coastal belt
        /// of the <paramref name="terrainSize"/>×<paramref name="terrainSize"/> irregular island while keeping
        /// the island's primary summit ridge untouched outside the town/harbour bay.
        /// </summary>
        internal static (int TownX, int TownZ) ChooseTownOrigin(
            Result organic, int townCols, int landRows, int allRows, int terrainSize)
        {
            double toOrg = organic.Cols / (double)terrainSize;
            double scale = terrainSize / (double)organic.Cols;
            double hbX = organic.HarbourMx * scale;
            double peak0X = organic.Peaks.Length > 0 ? organic.Peaks[0].Cx * scale : terrainSize * 0.5;
            double peak0Z = organic.Peaks.Length > 0 ? organic.Peaks[0].Cz * scale : terrainSize * 0.35;

            int minX = 28, maxX = Math.Max(minX, terrainSize - townCols - 28);
            int minZ = 96, maxZ = Math.Max(minZ, terrainSize - allRows - 28);

            int bestX = Math.Clamp((int)Math.Round(hbX - townCols * 0.5), minX, maxX);
            int bestZ = Math.Clamp((int)Math.Round(terrainSize * 0.62), minZ, maxZ);
            double bestScore = double.NegativeInfinity;

            for (int tz = minZ; tz <= maxZ; tz += 8)
            {
                for (int tx = minX; tx <= maxX; tx += 8)
                {
                    // Avoid drowning the main summit peak inside the town's south bay or immediate collar.
                    bool peakInBay = peak0Z >= tz + landRows - 8 && peak0X >= tx - 32 && peak0X <= tx + townCols + 32;
                    bool peakInTown = peak0X >= tx - 16 && peak0X <= tx + townCols + 16 && peak0Z >= tz - 16 && peak0Z <= tz + allRows + 16;

                    int inSamples = 0, inLand = 0;
                    for (int dz = 6; dz < landRows - 6; dz += 12)
                    {
                        for (int dx = 8; dx < townCols - 8; dx += 16)
                        {
                            inSamples++;
                            if (SampleSdf(organic, (tx + dx + 0.5) * toOrg, (tz + dz + 0.5) * toOrg) > 0.0) inLand++;
                        }
                    }

                    int baySamples = 0, baySea = 0;
                    for (int dz = landRows + 6; dz < landRows + 42 && tz + dz < terrainSize; dz += 12)
                    {
                        for (int dx = 12; dx < townCols - 12; dx += 20)
                        {
                            baySamples++;
                            if (SampleSdf(organic, (tx + dx + 0.5) * toOrg, (tz + dz + 0.5) * toOrg) < 0.0) baySea++;
                        }
                    }

                    double landFrac = inLand / (double)Math.Max(1, inSamples);
                    double seaFrac = baySea / (double)Math.Max(1, baySamples);
                    double centreOff = Math.Abs(tx + townCols * 0.5 - hbX);
                    double score = landFrac * 120.0 + seaFrac * 90.0 - centreOff * 0.20;
                    if (peakInBay) score -= 250.0;
                    else if (peakInTown) score -= 80.0;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestX = tx;
                        bestZ = tz;
                    }
                }
            }
            return (bestX, bestZ);
        }

        /// <summary>
        /// Fast bidirectional difference-constraint solver for <c>|h[a] - h[b]| &lt;= maxCm</c> with
        /// <paramref name="pinned"/> corners held fixed. Forward + backward sweeps propagate across
        /// 260-tile Large Island road networks in a handful of passes and always converge to exact 0 violations
        /// whenever pinned corners are mutually consistent (e.g. all 0 cm).
        /// </summary>
        private static void EnforceWeightedCap(int[] h, (int A, int B, int MaxCm)[] edges, bool[] pinned, int symPasses = 20)
        {
            void SymStep(int i, ref bool changed)
            {
                var (a, b, maxCm) = edges[i];
                int diff = h[a] - h[b];
                int adiff = Math.Abs(diff);
                if (adiff <= maxCm) return;
                int excess = adiff - maxCm;
                if (pinned[a] && pinned[b]) return;
                if (pinned[a])
                    h[b] += diff > 0 ? excess : -excess;
                else if (pinned[b])
                    h[a] += diff > 0 ? -excess : excess;
                else
                {
                    int half = (excess + 1) / 2;
                    int other = excess - half;
                    if (diff > 0) { h[a] -= half; h[b] += other; }
                    else { h[a] += other; h[b] -= half; }
                }
                changed = true;
            }

            for (int pass = 0; pass < symPasses; pass++)
            {
                bool changed = false;
                if ((pass & 1) == 0)
                    for (int i = 0; i < edges.Length; i++) SymStep(i, ref changed);
                else
                    for (int i = edges.Length - 1; i >= 0; i--) SymStep(i, ref changed);
                if (!changed) break;
            }

            void LowerStep(int i, ref bool changed)
            {
                var (a, b, maxCm) = edges[i];
                if (h[a] - h[b] > maxCm)
                {
                    if (h[a] > 0 && !pinned[a]) { h[a] = Math.Max(0, h[b] + maxCm); changed = true; }
                    else if (h[b] < 0 && !pinned[b]) { h[b] = Math.Min(0, h[a] - maxCm); changed = true; }
                }
                else if (h[b] - h[a] > maxCm)
                {
                    if (h[b] > 0 && !pinned[b]) { h[b] = Math.Max(0, h[a] + maxCm); changed = true; }
                    else if (h[a] < 0 && !pinned[a]) { h[a] = Math.Min(0, h[b] - maxCm); changed = true; }
                }
            }

            for (int pass = 0; pass < 120; pass++)
            {
                bool changed = false;
                if ((pass & 1) == 0)
                    for (int i = 0; i < edges.Length; i++) LowerStep(i, ref changed);
                else
                    for (int i = edges.Length - 1; i >= 0; i--) LowerStep(i, ref changed);
                if (!changed) break;
            }
        }

        private static void EnforceUniformCap(int[] h, (int A, int B)[] edges, bool[] pinned, int maxCm, int symPasses = 20)
        {
            void SymStep(int i, ref bool changed)
            {
                int a = edges[i].A, b = edges[i].B;
                int diff = h[a] - h[b];
                int adiff = Math.Abs(diff);
                if (adiff <= maxCm) return;
                int excess = adiff - maxCm;
                if (pinned[a] && pinned[b]) return;
                if (pinned[a])
                    h[b] += diff > 0 ? excess : -excess;
                else if (pinned[b])
                    h[a] += diff > 0 ? -excess : excess;
                else
                {
                    int half = (excess + 1) / 2;
                    int other = excess - half;
                    if (diff > 0) { h[a] -= half; h[b] += other; }
                    else { h[a] += other; h[b] -= half; }
                }
                changed = true;
            }

            for (int pass = 0; pass < symPasses; pass++)
            {
                bool changed = false;
                if ((pass & 1) == 0)
                    for (int i = 0; i < edges.Length; i++) SymStep(i, ref changed);
                else
                    for (int i = edges.Length - 1; i >= 0; i--) SymStep(i, ref changed);
                if (!changed) break;
            }

            void LowerStep(int i, ref bool changed)
            {
                int a = edges[i].A, b = edges[i].B;
                if (h[a] - h[b] > maxCm)
                {
                    if (h[a] > 0 && !pinned[a]) { h[a] = Math.Max(0, h[b] + maxCm); changed = true; }
                    else if (h[b] < 0 && !pinned[b]) { h[b] = Math.Min(0, h[a] - maxCm); changed = true; }
                }
                else if (h[b] - h[a] > maxCm)
                {
                    if (h[b] > 0 && !pinned[b]) { h[b] = Math.Max(0, h[a] + maxCm); changed = true; }
                    else if (h[a] < 0 && !pinned[a]) { h[a] = Math.Min(0, h[b] - maxCm); changed = true; }
                }
            }

            for (int pass = 0; pass < 120; pass++)
            {
                bool changed = false;
                if ((pass & 1) == 0)
                    for (int i = 0; i < edges.Length; i++) LowerStep(i, ref changed);
                else
                    for (int i = edges.Length - 1; i >= 0; i--) LowerStep(i, ref changed);
                if (!changed) break;
            }
        }

        /// <summary>
        /// Builds the deterministic playable corner heightfield (<c>(cols + 1) × (allRows + 1)</c> in cm)
        /// for <see cref="LargeIslandGenerator"/>, sampling <paramref name="organic"/>'s smooth ridge field,
        /// pinning beaches/water/inlet banks/Business Docks/ferry terminals to 0 cm, keeping street grades
        /// ≤ 10.0%, lot spreads ≤ 98 cm, and guaranteeing 0 cliffs across all playable land.
        /// </summary>
        internal static short[] BuildPlayableRelief(
            Result organic, int cols, int landRows, int allRows,
            TileType[] tiles, TileRect poRect,
            IReadOnlyList<DestinationDef> destinations,
            IReadOnlyList<FerryLane> ferryLanes,
            int townX, int townZ, int terrainSize)
        {
            int cc = cols + 1, cr = allRows + 1;
            int cornerLen = cr * cc;
            uint nseed = organic.NoiseSeed;
            double toOrg = organic.Cols / (double)terrainSize;
            const float tile = SimConstants.TileSize;

            // 1. Pin all water, deep water, beach, inlet bank, Business Dock, and ferry terminal corners to 0 cm.
            var pinned = new bool[cornerLen];
            void PinTileCorners(int tx, int tz)
            {
                if (tx < 0 || tz < 0 || tx >= cols || tz >= allRows) return;
                int c0 = tz * cc + tx;
                pinned[c0] = true;
                pinned[c0 + 1] = true;
                pinned[c0 + cc] = true;
                pinned[c0 + cc + 1] = true;
            }

            for (int tz = 0; tz < allRows; tz++)
            {
                int trow = tz * cols;
                for (int tx = 0; tx < cols; tx++)
                {
                    var t = tiles[trow + tx];
                    if (t is TileType.Water or TileType.DeepWater or TileType.Beach)
                        PinTileCorners(tx, tz);
                }
            }

            var houseLots = new List<TileRect>(destinations.Count);
            for (int i = 0; i < destinations.Count; i++)
            {
                var d = destinations[i];
                if (d.IsDock)
                {
                    for (int tz = d.Lot.Y; tz < d.Lot.Y + d.Lot.H; tz++)
                        for (int tx = d.Lot.X; tx < d.Lot.X + d.Lot.W; tx++)
                            PinTileCorners(tx, tz);
                }
                else if (!d.IsPoBoxBank)
                {
                    houseLots.Add(d.Lot);
                }
            }

            for (int i = 0; i < ferryLanes.Count; i++)
            {
                var lane = ferryLanes[i];
                int ax = (int)MathF.Floor(lane.AX / tile), az = (int)MathF.Floor(lane.AZ / tile);
                int bx = (int)MathF.Floor(lane.BX / tile), bz = (int)MathF.Floor(lane.BZ / tile);
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        PinTileCorners(ax + dx, az + dz);
                        PinTileCorners(bx + dx, bz + dz);
                    }
            }

            // 2. Smooth macro relief from coastal/inlet distance + §5.4 ridge field.
            var dPin = OrganicSmallIsland.Chamfer(pinned, cc, cr);
            var h = new double[cornerLen];
            for (int cz = 0; cz < cr; cz++)
            {
                int crow = cz * cc;
                for (int cx = 0; cx < cc; cx++)
                {
                    int idx = crow + cx;
                    if (pinned[idx]) continue;
                    double dp = dPin[idx];
                    if (dp <= 0.0) continue;

                    double base500 = SampleReliefCm(organic, (townX + cx) * toOrg, (townZ + cz) * toOrg);
                    double tIn = Math.Min(1.0, dp / 36.0);
                    double coastRamp = OrganicSmallIsland.Quintic(dp / 12.0);
                    double fbm = (OrganicSmallIsland.Fbm(unchecked(nseed + 701u), cx, cz, 48.0, 3) - 0.35) * 440.0;
                    double northRise = OrganicSmallIsland.Quintic(Math.Clamp((landRows - 6 - cz) / (double)Math.Max(1, landRows - 6), 0.0, 1.0));
                    double localRidge = (1150.0 * (0.55 * tIn + 0.45 * OrganicSmallIsland.Quintic(tIn)) + 320.0 * northRise + fbm);
                    double raw = Math.Max(base500 * 0.85, localRidge);
                    double val = raw * coastRamp;
                    val = Math.Min(val, dp * 52.0);
                    h[idx] = Math.Clamp(val, 0.0, 2200.0);
                }
            }

            h = OrganicSmallIsland.Laplacian9(h, cc, cr, 12, fixedMask: pinned);

            // 3. Build unified per-edge height-step constraints over the entire playable grid:
            //    - Default land edge:  <= 70 cm (35.0%, strictly below 140 cm cliff limit -> 0 cliffs)
            //    - Street edge:        <= 20 cm (10.0% max street grade)
            //    - Inside W×H lot:     <= 90 / (W + H) cm (by triangle inequality, every lot spread <= 90 cm < 98 cm!)
            //    - Inside Post Office: == 0 cm (flat PO terrace)
            //    - PO south verge:     <= 20 cm (smooth entry from main street)
            var poMask = new bool[cornerLen];
            for (int cz = poRect.Y; cz <= poRect.Y + poRect.H; cz++)
                for (int cx = poRect.X; cx <= poRect.X + poRect.W; cx++)
                    if (!pinned[cz * cc + cx]) poMask[cz * cc + cx] = true;

            var isStreet = new bool[cornerLen];
            var capH = new int[cornerLen]; // horizontal edge (c, c + 1)
            var capV = new int[cornerLen]; // vertical edge (c, c + cc)
            for (int i = 0; i < cornerLen; i++) { capH[i] = 70; capV[i] = 70; }

            for (int tz = 0; tz < allRows; tz++)
            {
                int trow = tz * cols;
                for (int tx = 0; tx < cols; tx++)
                {
                    if (tiles[trow + tx] != TileType.Street) continue;
                    int c00 = tz * cc + tx;
                    int c10 = c00 + 1;
                    int c01 = c00 + cc;
                    int c11 = c01 + 1;
                    isStreet[c00] = true; isStreet[c10] = true; isStreet[c01] = true; isStreet[c11] = true;
                    capH[c00] = Math.Min(capH[c00], 20);
                    capH[c01] = Math.Min(capH[c01], 20);
                    capV[c00] = Math.Min(capV[c00], 20);
                    capV[c10] = Math.Min(capV[c10], 20);
                }
            }

            for (int li = 0; li < houseLots.Count; li++)
            {
                var d = houseLots[li];
                int stepCap = Math.Max(6, 90 / Math.Max(1, d.W + d.H));
                for (int cz = d.Y; cz <= d.Y + d.H; cz++)
                {
                    int crow = cz * cc;
                    for (int cx = d.X; cx <= d.X + d.W; cx++)
                    {
                        int c = crow + cx;
                        if (cx < d.X + d.W) capH[c] = Math.Min(capH[c], stepCap);
                        if (cz < d.Y + d.H) capV[c] = Math.Min(capV[c], stepCap);
                    }
                }
            }

            // Flat PO terrace (0 cm internal step) + smooth <= 20 cm link to main street directly south of PO.
            for (int cz = poRect.Y; cz <= poRect.Y + poRect.H; cz++)
            {
                int crow = cz * cc;
                for (int cx = poRect.X; cx <= poRect.X + poRect.W; cx++)
                {
                    int c = crow + cx;
                    if (cx < poRect.X + poRect.W && poMask[c] && poMask[c + 1]) capH[c] = 0;
                    if (cz < poRect.Y + poRect.H && poMask[c] && poMask[c + cc]) capV[c] = 0;
                }
            }
            if (poRect.Y + poRect.H + 1 < cr)
            {
                int vergeZ = poRect.Y + poRect.H;
                for (int cx = poRect.X; cx <= poRect.X + poRect.W; cx++)
                {
                    int c = vergeZ * cc + cx;
                    capV[c] = Math.Min(capV[c], 20);
                }
            }

            var weightedEdgeList = new List<(int A, int B, int MaxCm)>(cornerLen * 2);
            var streetEdgeList = new List<(int A, int B)>();
            for (int cz = 0; cz < cr; cz++)
            {
                int crow = cz * cc;
                for (int cx = 0; cx < cc; cx++)
                {
                    int c = crow + cx;
                    if (cx + 1 < cc)
                    {
                        weightedEdgeList.Add((c, c + 1, capH[c]));
                        if (capH[c] <= 20 && isStreet[c] && isStreet[c + 1]) streetEdgeList.Add((c, c + 1));
                    }
                    if (cz + 1 < cr)
                    {
                        weightedEdgeList.Add((c, c + cc, capV[c]));
                        if (capV[c] <= 20 && isStreet[c] && isStreet[c + cc]) streetEdgeList.Add((c, c + cc));
                    }
                }
            }
            var weightedEdges = weightedEdgeList.ToArray();
            var streetEdges = streetEdgeList.ToArray();

            // 4. First pass: shape streets smoothly + C² hillside diffusion before final unified cap.
            var hi = new int[cornerLen];
            for (int i = 0; i < cornerLen; i++) hi[i] = pinned[i] ? 0 : (int)Math.Round(h[i]);
            EnforceUniformCap(hi, streetEdges, pinned, maxCm: 19, symPasses: 30);

            var streetFixed = new bool[cornerLen];
            for (int i = 0; i < cornerLen; i++) streetFixed[i] = isStreet[i] || pinned[i];

            var h2 = new double[cornerLen];
            for (int i = 0; i < cornerLen; i++) h2[i] = hi[i];
            h2 = OrganicSmallIsland.Laplacian9(h2, cc, cr, 10, fixedMask: streetFixed, fixedVals: h2);
            h2 = OrganicSmallIsland.Laplacian9(h2, cc, cr, 6, fixedMask: pinned);

            // Soft lot seating pass so building pads nestle naturally into the hillside with wide quintic skirts.
            var delta = new double[cornerLen];
            var weight = new double[cornerLen];
            for (int pass = 0; pass < 3; pass++)
            {
                Array.Clear(delta, 0, cornerLen);
                Array.Clear(weight, 0, cornerLen);
                for (int li = 0; li < houseLots.Count; li++)
                {
                    var d = houseLots[li];
                    int x0 = d.X, y0 = d.Y, w = d.W, hh = d.H;
                    double sum = 0.0;
                    int cnt = 0;
                    for (int cz = y0; cz <= y0 + hh; cz++)
                        for (int cx = x0; cx <= x0 + w; cx++)
                        {
                            sum += h2[cz * cc + cx];
                            cnt++;
                        }
                    double meanH = sum / Math.Max(1, cnt);
                    const double maxHalf = 30.0;
                    const double skirtR = 6.0;
                    int cz0 = Math.Max(0, y0 - 6), cz1 = Math.Min(cr, y0 + hh + 7);
                    int cx0 = Math.Max(0, x0 - 6), cx1 = Math.Min(cc, x0 + w + 7);
                    for (int cz = cz0; cz < cz1; cz++)
                    {
                        int crow = cz * cc;
                        int dz = Math.Max(0, Math.Max(y0 - cz, cz - (y0 + hh)));
                        for (int cx = cx0; cx < cx1; cx++)
                        {
                            int idx = crow + cx;
                            if (streetFixed[idx]) continue;
                            int dx = Math.Max(0, Math.Max(x0 - cx, cx - (x0 + w)));
                            double dist = Math.Sqrt(dx * dx + dz * dz);
                            if (dist == 0.0)
                            {
                                double clamped = Math.Clamp(h2[idx], meanH - maxHalf, meanH + maxHalf);
                                delta[idx] += (clamped - h2[idx]) * 0.90;
                                weight[idx] += 0.90;
                            }
                            else if (dist < skirtR)
                            {
                                double wf = 0.28 * OrganicSmallIsland.Quintic(1.0 - dist / skirtR);
                                double clamped = Math.Clamp(h2[idx], meanH - maxHalf, meanH + maxHalf);
                                delta[idx] += (clamped - h2[idx]) * wf;
                                weight[idx] += wf;
                            }
                        }
                    }
                }
                for (int i = 0; i < cornerLen; i++)
                {
                    if (weight[i] > 0.0) h2[i] += delta[i] / Math.Max(1.0, weight[i]);
                    if (pinned[i]) h2[i] = 0.0;
                }
            }
            h2 = OrganicSmallIsland.Laplacian9(h2, cc, cr, 3, fixedMask: pinned);

            // 5. Exact unified difference-constraint solve: simultaneously guarantees 0 cliffs (<= 70 cm),
            //    street grade <= 10.0% (<= 20 cm), lot spread <= 90 cm (< 98 cm), flat PO terrace, and pinned == 0.
            for (int i = 0; i < cornerLen; i++) hi[i] = pinned[i] ? 0 : Math.Max(0, (int)Math.Round(h2[i]));
            EnforceWeightedCap(hi, weightedEdges, pinned, symPasses: 28);

            // Feather free yard corners lightly and re-run the exact weighted cap to preserve C² smoothness + exact bounds.
            var lockForFeather = new bool[cornerLen];
            for (int i = 0; i < cornerLen; i++) lockForFeather[i] = pinned[i] || isStreet[i] || poMask[i];
            for (int li = 0; li < houseLots.Count; li++)
            {
                var d = houseLots[li];
                for (int cz = d.Y; cz <= d.Y + d.H; cz++)
                    for (int cx = d.X; cx <= d.X + d.W; cx++)
                        lockForFeather[cz * cc + cx] = true;
            }
            for (int i = 0; i < cornerLen; i++) h2[i] = hi[i];
            h2 = OrganicSmallIsland.Laplacian9(h2, cc, cr, 2, fixedMask: lockForFeather, fixedVals: h2);
            for (int i = 0; i < cornerLen; i++) hi[i] = pinned[i] ? 0 : Math.Max(0, (int)Math.Round(h2[i]));
            EnforceWeightedCap(hi, weightedEdges, pinned, symPasses: 12);

            var corners = new short[cornerLen];
            for (int i = 0; i < cornerLen; i++)
                corners[i] = pinned[i] ? (short)0 : (short)Math.Clamp(hi[i], 0, short.MaxValue);
            return corners;
        }
    }
}
