using System;
using System.Collections.Generic;
using System.Linq;

namespace PerformativeMail.Sim.World
{
    /// <summary>
    /// Deterministic V-02 Small Island irregular multi-lobe coastline, C²-smooth high-magnitude relief
    /// heightfield, and terrain-first organic town layout generator. Faithful C# port of the verified
    /// §5 pipeline (<c>organic_terrain_loop.py</c>), using integer <see cref="Hash2D"/> exclusively for
    /// all deterministic randomness (no <see cref="Random"/>, no nondeterministic dictionary/hashset
    /// iteration order).
    /// </summary>
    internal static class OrganicSmallIsland
    {
        public const int DefaultCols = 156;
        public const int DefaultRows = 126;

        internal const double SmallHeightScale = 1.25;
        internal const double BeachWidth = 2.2;
        internal const double ShallowWidth = 3.0;
        internal const int CoarseStride = 2;

        internal const byte TileGrass = 0;
        internal const byte TileStreet = 1;
        internal const byte TileBeach = 2;
        internal const byte TileWater = 3;
        internal const byte TileDeep = 4;
        internal const byte TileLot = 5;
        internal const byte TilePo = 6;
        internal const byte TileDock = 7;

        internal static readonly string[] SmallArchNames = { "twin", "L", "hook", "comma", "boot", "diag" };

        internal readonly struct Lobe
        {
            public readonly double U, V, A, B, Rot, Weight;
            public Lobe(double u, double v, double a, double b, double rot, double weight)
            {
                U = u; V = v; A = a; B = b; Rot = rot; Weight = weight;
            }
        }

        internal readonly struct HarbourInfo
        {
            public readonly int Hx, Hz, Mx, Mz;
            public readonly double Nx, Nz, Conc, Ccx, Ccz;
            public readonly int DockX, DockY, DockW, DockH;
            public readonly double PierDirX, PierDirZ;

            public HarbourInfo(int hx, int hz, int mx, int mz, double nx, double nz, double conc, double ccx, double ccz,
                int dockX, int dockY, int dockW, int dockH, double pierDirX, double pierDirZ)
            {
                Hx = hx; Hz = hz; Mx = mx; Mz = mz;
                Nx = nx; Nz = nz; Conc = conc; Ccx = ccx; Ccz = ccz;
                DockX = dockX; DockY = dockY; DockW = dockW; DockH = dockH;
                PierDirX = pierDirX; PierDirZ = pierDirZ;
            }
        }

        internal sealed class Result
        {
            public int Cols { get; init; }
            public int Rows { get; init; }
            public uint Seed { get; init; }
            public uint NoiseSeed { get; init; }
            public string Archetype { get; init; } = "";
            public byte[] RawTiles { get; init; } = Array.Empty<byte>();
            public bool[] LandMask { get; init; } = Array.Empty<bool>();
            public double[] SdfTile { get; init; } = Array.Empty<double>();
            public short[] CornersCm { get; init; } = Array.Empty<short>();
            public TileRect PostOfficeRect { get; init; }
            public int PostOfficeElevCm { get; init; }
            public HarbourInfo Harbour { get; init; }
            public List<TileRect> HouseLots { get; init; } = new List<TileRect>();
            public int CoarseCols { get; init; }
            public int CoarseRows { get; init; }
            public (int Gx, int Gz) HubNode { get; init; }
            public bool[] CoarseRoadNodes { get; init; } = Array.Empty<bool>();
            public List<List<(int Gx, int Gz)>> OrganicPaths { get; init; } = new List<List<(int Gx, int Gz)>>();
            public int LandComponentCount { get; init; }
        }

        private static readonly Lobe[] LobesTwin =
        {
            new(-0.50, -0.42, 0.36, 0.50, 0.0, 1.0),
            new(0.52, -0.40, 0.38, 0.52, 0.0, 1.0),
            new(-0.30, 0.40, 0.42, 0.36, 0.0, 0.95),
            new(0.32, 0.42, 0.44, 0.36, 0.0, 0.95),
            new(0.0, 0.30, 0.40, 0.30, 0.0, 0.7),
        };

        private static readonly Lobe[] LobesL =
        {
            new(-0.48, -0.50, 0.34, 0.46, 0.05, 1.0),
            new(-0.46, 0.00, 0.36, 0.42, 0.0, 1.0),
            new(-0.40, 0.46, 0.40, 0.32, 0.0, 1.0),
            new(0.05, 0.50, 0.40, 0.30, 0.0, 1.0),
            new(0.48, 0.52, 0.36, 0.28, 0.0, 1.0),
        };

        private static readonly Lobe[] LobesHook =
        {
            new(-0.50, -0.30, 0.38, 0.46, 0.0, 1.0),
            new(-0.10, -0.58, 0.42, 0.30, 0.0, 1.0),
            new(0.40, -0.46, 0.36, 0.34, 0.0, 1.0),
            new(0.55, 0.00, 0.30, 0.36, 0.0, 1.0),
            new(0.42, 0.42, 0.32, 0.30, 0.3, 1.0),
            new(0.05, 0.55, 0.28, 0.22, 0.0, 0.9),
        };

        private static readonly Lobe[] LobesComma =
        {
            new(-0.30, -0.38, 0.56, 0.50, 0.2, 1.0),
            new(0.10, -0.10, 0.50, 0.46, 0.2, 1.0),
            new(0.42, 0.30, 0.26, 0.24, -0.5, 0.95),
            new(0.66, 0.58, 0.16, 0.14, -0.5, 0.85),
        };

        private static readonly Lobe[] LobesBoot =
        {
            new(-0.25, -0.55, 0.38, 0.40, 0.0, 1.0),
            new(-0.28, -0.10, 0.38, 0.40, 0.0, 1.0),
            new(-0.15, 0.36, 0.42, 0.30, 0.0, 1.0),
            new(0.30, 0.44, 0.40, 0.24, 0.0, 1.0),
            new(0.62, 0.40, 0.22, 0.18, 0.0, 0.9),
        };

        private static readonly Lobe[] LobesDiag =
        {
            new(-0.52, 0.38, 0.42, 0.38, 0.0, 1.0),
            new(-0.15, 0.06, 0.40, 0.38, 0.0, 1.0),
            new(0.22, -0.24, 0.40, 0.38, 0.0, 1.0),
            new(0.55, -0.50, 0.32, 0.32, 0.0, 1.0),
            new(0.64, 0.32, 0.26, 0.24, 0.0, 0.8),
        };

        internal static Lobe[] GetLobes(string arch) => arch switch
        {
            "twin" => LobesTwin,
            "L" => LobesL,
            "hook" => LobesHook,
            "comma" => LobesComma,
            "boot" => LobesBoot,
            "diag" => LobesDiag,
            _ => LobesTwin,
        };

        /// <summary>Deterministic 16-bit integer hash (0..65535) matching <c>hash2d</c>.</summary>
        public static uint Hash2D(uint seed, int x, int z)
        {
            uint h = unchecked(seed ^ ((uint)x * 374761393u) ^ ((uint)z * 668265263u));
            h = unchecked((h ^ (h >> 13)) * 1274126177u);
            return (h ^ (h >> 16)) & 0xFFFFu;
        }

        /// <summary>C² quintic smoothstep clamped to [0, 1].</summary>
        public static double Quintic(double t)
        {
            if (t <= 0.0) return 0.0;
            if (t >= 1.0) return 1.0;
            return t * t * t * (t * (t * 6.0 - 15.0) + 10.0);
        }

        /// <summary>Quintic-interpolated 2D value noise in [0, 1].</summary>
        public static double ValueNoise(uint seed, double x, double z, double period)
        {
            double gx = x / period;
            double gz = z / period;
            int ix = (int)Math.Floor(gx);
            int iz = (int)Math.Floor(gz);
            double fx = Quintic(gx - ix);
            double fz = Quintic(gz - iz);
            double v00 = Hash2D(seed, ix, iz) / 65535.0;
            double v10 = Hash2D(seed, ix + 1, iz) / 65535.0;
            double v01 = Hash2D(seed, ix, iz + 1) / 65535.0;
            double v11 = Hash2D(seed, ix + 1, iz + 1) / 65535.0;
            double a = v00 * (1.0 - fx) + v10 * fx;
            double b = v01 * (1.0 - fx) + v11 * fx;
            return a * (1.0 - fz) + b * fz;
        }

        /// <summary>Multi-octave fractal Brownian motion with persistence 0.42.</summary>
        public static double Fbm(uint seed, double x, double z, double basePeriod, int octaves = 3)
        {
            double total = 0.0;
            double amp = 1.0;
            double norm = 0.0;
            double p = basePeriod;
            for (int o = 0; o < octaves; o++)
            {
                total += ValueNoise(unchecked(seed + (uint)o * 1013904223u), x, z, p) * amp;
                norm += amp;
                amp *= 0.42;
                p *= 0.5;
            }
            return total / norm;
        }

        /// <summary>Deterministic [0, 1] draw from <see cref="Hash2D"/>.</summary>
        public static double Rnd(uint nseed, int k) => Hash2D(nseed, k, 991) / 65535.0;

        /// <summary>Assigns the Small Island silhouette archetype for <paramref name="seed"/>.</summary>
        public static string AssignArchetype(uint seed, string[]? names = null)
        {
            switch (seed)
            {
                case 42: return "twin";
                case 7: return "L";
                case 101: return "hook";
                case 202: return "comma";
                case 13: return "boot";
                case 5: return "diag";
            }
            var pool = names ?? SmallArchNames;
            return pool[Hash2D(seed, 77, 3) % (uint)pool.Length];
        }

        /// <summary>Isotropic 9-point Gaussian/Laplacian smoothing with optional pinned mask.</summary>
        internal static double[] Laplacian9(double[] h, int cc, int cr, int passes, bool[]? fixedMask = null, double[]? fixedVals = null)
        {
            int len = cc * cr;
            var cur = new double[len];
            Array.Copy(h, cur, len);
            var nh = new double[len];
            for (int p = 0; p < passes; p++)
            {
                Array.Copy(cur, nh, len);
                for (int cz = 1; cz < cr - 1; cz++)
                {
                    int row = cz * cc;
                    int up = row - cc;
                    int dn = row + cc;
                    for (int cx = 1; cx < cc - 1; cx++)
                    {
                        int i = row + cx;
                        nh[i] = (
                            4.0 * cur[i]
                            + 2.0 * (cur[up + cx] + cur[dn + cx] + cur[i - 1] + cur[i + 1])
                            + (cur[up + cx - 1] + cur[up + cx + 1] + cur[dn + cx - 1] + cur[dn + cx + 1])
                        ) / 16.0;
                    }
                }
                for (int cx = 1; cx < cc - 1; cx++)
                    nh[cx] = (2.0 * cur[cx] + cur[cx - 1] + cur[cx + 1] + cur[cc + cx]) / 5.0;
                for (int cz = 1; cz < cr - 1; cz++)
                {
                    int r0 = cz * cc;
                    nh[r0] = (2.0 * cur[r0] + cur[r0 - cc] + cur[r0 + cc] + cur[r0 + 1]) / 5.0;
                    int r1 = r0 + cc - 1;
                    nh[r1] = (2.0 * cur[r1] + cur[r1 - cc] + cur[r1 + cc] + cur[r1 - 1]) / 5.0;
                }
                if (fixedMask != null)
                {
                    if (fixedVals != null)
                    {
                        for (int i = 0; i < len; i++)
                            if (fixedMask[i]) nh[i] = fixedVals[i];
                    }
                    else
                    {
                        for (int i = 0; i < len; i++)
                            if (fixedMask[i]) nh[i] = 0.0;
                    }
                }
                var tmp = cur;
                cur = nh;
                nh = tmp;
            }
            return cur;
        }

        /// <summary>Enforces symmetric + lowering height difference cap across <paramref name="edges"/>.</summary>
        internal static void EnforceEdgeCap(int[] hFlat, (int A, int B)[] edges, bool[] pinnedFlat, int maxStepCm, int symPasses = 32)
        {
            for (int pass = 0; pass < symPasses; pass++)
            {
                bool changed = false;
                for (int i = 0; i < edges.Length; i++)
                {
                    int a = edges[i].A, b = edges[i].B;
                    int diff = hFlat[a] - hFlat[b];
                    int adiff = Math.Abs(diff);
                    if (adiff <= maxStepCm) continue;
                    int excess = adiff - maxStepCm;
                    if (pinnedFlat[a] && pinnedFlat[b]) continue;
                    if (pinnedFlat[a])
                    {
                        hFlat[b] += diff > 0 ? excess : -excess;
                    }
                    else if (pinnedFlat[b])
                    {
                        hFlat[a] += diff > 0 ? -excess : excess;
                    }
                    else
                    {
                        int half = (excess + 1) / 2;
                        int other = excess - half;
                        if (diff > 0)
                        {
                            hFlat[a] -= half;
                            hFlat[b] += other;
                        }
                        else
                        {
                            hFlat[a] += other;
                            hFlat[b] -= half;
                        }
                    }
                    changed = true;
                }
                if (!changed) break;
            }
            for (int pass = 0; pass < 200; pass++)
            {
                bool changed = false;
                for (int i = 0; i < edges.Length; i++)
                {
                    int a = edges[i].A, b = edges[i].B;
                    if (hFlat[a] - hFlat[b] > maxStepCm)
                    {
                        if (hFlat[a] > 0 && !pinnedFlat[a])
                        {
                            hFlat[a] = Math.Max(0, hFlat[b] + maxStepCm);
                            changed = true;
                        }
                        else if (hFlat[b] < 0 && !pinnedFlat[b])
                        {
                            hFlat[b] = Math.Min(0, hFlat[a] - maxStepCm);
                            changed = true;
                        }
                    }
                    else if (hFlat[b] - hFlat[a] > maxStepCm)
                    {
                        if (hFlat[b] > 0 && !pinnedFlat[b])
                        {
                            hFlat[b] = Math.Max(0, hFlat[a] + maxStepCm);
                            changed = true;
                        }
                        else if (hFlat[a] < 0 && !pinnedFlat[a])
                        {
                            hFlat[a] = Math.Min(0, hFlat[b] - maxStepCm);
                            changed = true;
                        }
                    }
                }
                if (!changed) break;
            }
        }

        private static readonly (int Dx, int Dz)[] Dirs8 =
        {
            (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1),
        };

        private static readonly (int Dx, int Dz)[] Dirs4 =
        {
            (1, 0), (-1, 0), (0, 1), (0, -1),
        };

        /// <summary>Labels 8-connected components of <paramref name="mask"/>.</summary>
        internal static (int[] Labels, List<int> Sizes) Components(bool[] mask, int w, int h)
        {
            int len = w * h;
            var lab = new int[len];
            for (int i = 0; i < len; i++) lab[i] = -1;
            var comps = new List<int>();
            var stack = new Stack<(int X, int Z)>();
            for (int z = 0; z < h; z++)
            {
                for (int x = 0; x < w; x++)
                {
                    int idx = z * w + x;
                    if (!mask[idx] || lab[idx] >= 0) continue;
                    int cid = comps.Count;
                    lab[idx] = cid;
                    stack.Push((x, z));
                    int n = 0;
                    while (stack.Count > 0)
                    {
                        var (a, b) = stack.Pop();
                        n++;
                        for (int k = 0; k < 8; k++)
                        {
                            int c = a + Dirs8[k].Dx, d = b + Dirs8[k].Dz;
                            if (c >= 0 && c < w && d >= 0 && d < h)
                            {
                                int ni = d * w + c;
                                if (mask[ni] && lab[ni] < 0)
                                {
                                    lab[ni] = cid;
                                    stack.Push((c, d));
                                }
                            }
                        }
                    }
                    comps.Add(n);
                }
            }
            return (lab, comps);
        }

        /// <summary>Two-pass approximate Euclidean chamfer distance (1 / 1.4142) to nearest true cell.</summary>
        internal static double[] Chamfer(bool[] srcTrue, int w, int h)
        {
            const double Inf = 1e9;
            var d = new double[w * h];
            for (int i = 0; i < d.Length; i++) d[i] = srcTrue[i] ? 0.0 : Inf;
            for (int z = 0; z < h; z++)
            {
                int row = z * w;
                for (int x = 0; x < w; x++)
                {
                    double v = d[row + x];
                    if (z > 0) v = Math.Min(v, d[row - w + x] + 1.0);
                    if (x > 0) v = Math.Min(v, d[row + x - 1] + 1.0);
                    if (z > 0 && x > 0) v = Math.Min(v, d[row - w + x - 1] + 1.4142);
                    if (z > 0 && x < w - 1) v = Math.Min(v, d[row - w + x + 1] + 1.4142);
                    d[row + x] = v;
                }
            }
            for (int z = h - 1; z >= 0; z--)
            {
                int row = z * w;
                for (int x = w - 1; x >= 0; x--)
                {
                    double v = d[row + x];
                    if (z < h - 1) v = Math.Min(v, d[row + w + x] + 1.0);
                    if (x < w - 1) v = Math.Min(v, d[row + x + 1] + 1.0);
                    if (z < h - 1 && x < w - 1) v = Math.Min(v, d[row + w + x + 1] + 1.4142);
                    if (z < h - 1 && x > 0) v = Math.Min(v, d[row + w + x - 1] + 1.4142);
                    d[row + x] = v;
                }
            }
            return d;
        }

        internal static bool[] BridgeComponents(bool[] land, int w, int h, int maxGap = 14)
        {
            var (lab, comps) = Components(land, w, h);
            if (comps.Count <= 1) return land;
            int big = ArgMax(comps);
            var bigCells = new List<(int Z, int X)>();
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    if (lab[z * w + x] == big) bigCells.Add((z, x));

            for (int cid = 0; cid < comps.Count; cid++)
            {
                if (cid == big || comps[cid] < 60) continue;
                var bCells = new List<(int Z, int X)>();
                for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                        if (lab[z * w + x] == cid) bCells.Add((z, x));

                bool hasBest = false;
                int bestD2 = int.MaxValue;
                int x0 = 0, z0 = 0, x1 = 0, z1 = 0;
                for (int ai = 0; ai < bigCells.Count; ai += 3)
                {
                    int az = bigCells[ai].Z, ax = bigCells[ai].X;
                    int minD2 = int.MaxValue;
                    int minJ = 0;
                    for (int j = 0; j < bCells.Count; j++)
                    {
                        int dz = bCells[j].Z - az, dx = bCells[j].X - ax;
                        int d2 = dz * dz + dx * dx;
                        if (d2 < minD2) { minD2 = d2; minJ = j; }
                    }
                    if (!hasBest || minD2 < bestD2)
                    {
                        hasBest = true;
                        bestD2 = minD2;
                        x0 = ax; z0 = az;
                        x1 = bCells[minJ].X; z1 = bCells[minJ].Z;
                    }
                }
                if (!hasBest || Math.Sqrt(bestD2) > maxGap) continue;
                int steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(z1 - z0)) + 1;
                for (int s = 0; s <= steps; s++)
                {
                    double t = s / (double)Math.Max(1, steps);
                    int sx = (int)Math.Round(x0 + (x1 - x0) * t);
                    int sz = (int)Math.Round(z0 + (z1 - z0) * t);
                    for (int zz = Math.Max(0, sz - 2); zz < Math.Min(h, sz + 3); zz++)
                        for (int xx = Math.Max(0, sx - 2); xx < Math.Min(w, sx + 3); xx++)
                            land[zz * w + xx] = true;
                }
            }
            return land;
        }

        internal static bool[] Cleanup(bool[] land, int w, int h)
        {
            land = BridgeComponents(land, w, h);
            var (lab, comps) = Components(land, w, h);
            if (comps.Count > 0)
            {
                int big = ArgMax(comps);
                for (int i = 0; i < land.Length; i++) land[i] = lab[i] == big;
            }
            var water = new bool[land.Length];
            for (int i = 0; i < land.Length; i++) water[i] = !land[i];
            var (labw, cw) = Components(water, w, h);
            var border = new bool[cw.Count];
            for (int x = 0; x < w; x++)
            {
                int c0 = labw[x]; if (c0 >= 0) border[c0] = true;
                int c1 = labw[(h - 1) * w + x]; if (c1 >= 0) border[c1] = true;
            }
            for (int z = 0; z < h; z++)
            {
                int c0 = labw[z * w]; if (c0 >= 0) border[c0] = true;
                int c1 = labw[z * w + w - 1]; if (c1 >= 0) border[c1] = true;
            }
            for (int i = 0; i < land.Length; i++)
            {
                int cid = labw[i];
                if (cid >= 0 && !border[cid] && cw[cid] < 40) land[i] = true;
            }
            // Remove 1-tile slivers/spikes: land tiles with <= 2 land 8-neighbors, 2 passes (matching np.roll wrap).
            var next = new bool[land.Length];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int z = 0; z < h; z++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int idx = z * w + x;
                        if (!land[idx]) { next[idx] = false; continue; }
                        int nb = 0;
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            int nz = (z - dz + h) % h;
                            int nrow = nz * w;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dz == 0) continue;
                                int nx = (x - dx + w) % w;
                                if (land[nrow + nx]) nb++;
                            }
                        }
                        next[idx] = nb >= 3;
                    }
                }
                Array.Copy(next, land, land.Length);
            }
            (lab, comps) = Components(land, w, h);
            if (comps.Count > 0)
            {
                int big = ArgMax(comps);
                for (int i = 0; i < land.Length; i++) land[i] = lab[i] == big;
            }
            return land;
        }

        internal static (bool[] Land, string Arch, uint NSeed) IslandMask(
            uint seed, int cols, int rows, string[] names,
            int margin = 4, double warp = 0.13, double thr = 0.58, double scale = 0.98, int salt = 0, double period = 26.0,
            Func<uint, string>? assignArchetype = null)
        {
            uint nseed = unchecked(seed * 2654435761u + 101u + (uint)salt * 7919u);
            string baseArch = assignArchetype != null ? assignArchetype(seed) : AssignArchetype(seed, names);
            string arch = salt == 0
                ? baseArch
                : names[(Math.Max(0, Array.IndexOf(names, baseArch)) + salt) % names.Length];
            var lobes = GetLobes(arch);
            double rot = (Rnd(nseed, 1) - 0.5) * 0.7;
            double flip = Rnd(nseed, 2) < 0.5 ? -1.0 : 1.0;
            double sx = 0.92 + 0.16 * Rnd(nseed, 3);
            double sy = 0.92 + 0.16 * Rnd(nseed, 4);
            var lob = new Lobe[lobes.Length];
            for (int i = 0; i < lobes.Length; i++)
            {
                var l = lobes[i];
                double u2 = l.U * flip + (Rnd(nseed, 10 + i) - 0.5) * 0.10;
                double v2 = l.V + (Rnd(nseed, 30 + i) - 0.5) * 0.10;
                double a2 = l.A * (0.9 + 0.2 * Rnd(nseed, 50 + i));
                double b2 = l.B * (0.9 + 0.2 * Rnd(nseed, 70 + i));
                lob[i] = new Lobe(u2, v2, a2, b2, l.Rot, l.Weight);
            }
            double cx0 = cols / 2.0, cz0 = rows / 2.0;
            double ru = (cols / 2.0 - margin) * scale;
            double rv = (rows / 2.0 - margin) * scale;
            double cosRot = Math.Cos(rot), sinRot = Math.Sin(rot);
            var cosLobe = new double[lob.Length];
            var sinLobe = new double[lob.Length];
            for (int i = 0; i < lob.Length; i++)
            {
                cosLobe[i] = Math.Cos(lob[i].Rot);
                sinLobe[i] = Math.Sin(lob[i].Rot);
            }

            var land = new bool[rows * cols];
            for (int tz = 0; tz < rows; tz++)
            {
                int row = tz * cols;
                double z = tz + 0.5;
                for (int tx = 0; tx < cols; tx++)
                {
                    if (tz < margin || tz >= rows - margin || tx < margin || tx >= cols - margin)
                    {
                        land[row + tx] = false;
                        continue;
                    }
                    double x = tx + 0.5;
                    double wx = (Fbm(unchecked(nseed + 501u), x, z, period, 2) - 0.5) * 2.0 * warp;
                    double wz = (Fbm(unchecked(nseed + 907u), x, z, period, 2) - 0.5) * 2.0 * warp;
                    double u = (x - cx0) / ru + wx;
                    double v = (z - cz0) / rv + wz;
                    double uu = (u * cosRot - v * sinRot) / sx;
                    double vv = (u * sinRot + v * cosRot) / sy;
                    double f = 0.0;
                    for (int i = 0; i < lob.Length; i++)
                    {
                        var l = lob[i];
                        double du = uu - l.U, dv = vv - l.V;
                        double p = du * cosLobe[i] - dv * sinLobe[i];
                        double q = du * sinLobe[i] + dv * cosLobe[i];
                        double pa = p / l.A, qb = q / l.B;
                        f += l.Weight * Math.Exp(-(pa * pa + qb * qb));
                    }
                    f += (Fbm(unchecked(nseed + 1231u), x, z, period * 0.42, 2) - 0.5) * 0.16;
                    land[row + tx] = f > thr;
                }
            }
            land = Cleanup(land, cols, rows);
            return (land, arch, nseed);
        }

        internal static bool[] CoastCells(bool[] land, int w, int h)
        {
            var cc = new bool[w * h];
            for (int z = 0; z < h; z++)
            {
                int row = z * w;
                for (int x = 0; x < w; x++)
                {
                    if (!land[row + x]) continue;
                    bool up = z > 0 && land[row - w + x];
                    bool dn = z < h - 1 && land[row + w + x];
                    bool lf = x > 0 && land[row + x - 1];
                    bool rt = x < w - 1 && land[row + x + 1];
                    cc[row + x] = !(up && dn && lf && rt);
                }
            }
            return cc;
        }

        internal static (double Nx, double Nz) InwardNormal(bool[] land, int w, int h, int x, int z, int rad = 6)
        {
            double sx = 0.0, sz = 0.0;
            for (int dz = -rad; dz <= rad; dz++)
            {
                int zz = z + dz;
                if (zz < 0 || zz >= h) continue;
                int row = zz * w;
                for (int dx = -rad; dx <= rad; dx++)
                {
                    int xx = x + dx;
                    if (xx < 0 || xx >= w || !land[row + xx]) continue;
                    double wt = 1.0 / (1.0 + Math.Sqrt(dx * dx + dz * dz));
                    sx += dx * wt;
                    sz += dz * wt;
                }
            }
            double n = Math.Sqrt(sx * sx + sz * sz);
            if (n < 1e-6) return (0.0, -1.0);
            return (sx / n, sz / n);
        }

        internal static (int Hx, int Hz, double Nx, double Nz, double Conc) FindHarbour(bool[] land, int cols, int rows, uint nseed)
        {
            var cc = CoastCells(land, cols, rows);
            bool found = false;
            double bestScore = double.NegativeInfinity;
            int bestX = cols / 2, bestZ = rows / 2;
            double bestNx = 0.0, bestNz = -1.0, bestConc = 0.5;

            for (int pass = 0; pass < 2 && !found; pass++)
            {
                double minSouth = pass == 0 ? 0.35 : -1.0;
                for (int z = 8; z <= rows - 6; z++)
                {
                    int row = z * cols;
                    for (int x = 8; x <= cols - 9; x++)
                    {
                        if (!cc[row + x]) continue;
                        var (nx, nz) = InwardNormal(land, cols, rows, x, z);
                        double southness = -nz;
                        if (southness < minSouth) continue;
                        int wat = 0, tot = 0;
                        for (int dz = -9; dz <= 9; dz++)
                        {
                            int zz = z + dz;
                            if (zz < 0 || zz >= rows) continue;
                            int zrow = zz * cols;
                            int dz2 = dz * dz;
                            for (int dx = -9; dx <= 9; dx++)
                            {
                                if (dx * dx + dz2 > 81) continue;
                                int xx = x + dx;
                                if (xx < 0 || xx >= cols) continue;
                                tot++;
                                if (!land[zrow + xx]) wat++;
                            }
                        }
                        double conc = wat / (double)Math.Max(1, tot);
                        double score = 2.2 * southness + 3.0 * conc + (Rnd(nseed, 300 + z * cols + x) - 0.5) * 0.6;
                        if (!found || score > bestScore)
                        {
                            found = true;
                            bestScore = score;
                            bestX = x; bestZ = z;
                            bestNx = nx; bestNz = nz; bestConc = conc;
                        }
                    }
                }
            }
            return (bestX, bestZ, bestNx, bestNz, bestConc);
        }

        internal static (bool[] Land, int Mx, int Mz, double Ccx, double Ccz) CarveCove(
            bool[] land, int cols, int rows, int hx, int hz, double nx, double nz,
            double depth = 7.0, double rx = 8.5, double rz = 7.5)
        {
            double ccx = hx - nx * 2.0, ccz = hz - nz * 2.0;
            double tx = -nz, tz = nx;
            var outLand = new bool[land.Length];
            Array.Copy(land, outLand, land.Length);
            for (int z = 0; z < rows; z++)
            {
                int row = z * cols;
                double dz = z + 0.5 - ccz;
                for (int x = 0; x < cols; x++)
                {
                    double dx = x + 0.5 - ccx;
                    double a = dx * tx + dz * tz;
                    double b = dx * nx + dz * nz;
                    double ar = a / rx, br = b / rz;
                    if (ar * ar + br * br < 1.0 && b < depth && b > -rz)
                        outLand[row + x] = false;
                }
            }
            outLand = Cleanup(outLand, cols, rows);
            int mx = (int)ccx, mz = (int)ccz;
            for (int s = 0; s < 40; s++)
            {
                int x = (int)(ccx + nx * s);
                int z = (int)(ccz + nz * s);
                if (x >= 0 && x < cols && z >= 0 && z < rows && outLand[z * cols + x])
                {
                    mx = x; mz = z; break;
                }
            }
            return (outLand, mx, mz, ccx, ccz);
        }

        /// <summary>
        /// Runs the §5 Small Island organic coastline + relief + PO/dock/roads/houses pipeline.
        /// For <paramref name="salt"/> == 0 on 156×126, reproduces <c>organic_terrain_loop.py</c>.
        /// </summary>
        public static Result Generate(uint seed, int cols = DefaultCols, int rows = DefaultRows, int salt = 0)
        {
            int cc = cols + 1, cr = rows + 1;
            int cornerLen = cr * cc;
            uint nseed = unchecked(seed * 2654435761u + 101u + (uint)salt * 7919u);

            var tiles = new byte[rows * cols];

            // 1. Irregular Island Silhouette + sheltered harbour cove
            var (land, arch, _) = IslandMask(seed, cols, rows, SmallArchNames, margin: 4, scale: 1.0, salt: salt);
            var (hx, hz, hnx, hnz, hconc) = FindHarbour(land, cols, rows, nseed);
            var (carvedLand, mx, mz, ccx, ccz) = CarveCove(land, cols, rows, hx, hz, hnx, hnz);
            land = carvedLand;
            var (_, finalComps) = Components(land, cols, rows);
            double coveCx = mx;

            // Signed coastal distance (tiles)
            var notLand = new bool[land.Length];
            for (int i = 0; i < land.Length; i++) notLand[i] = !land[i];
            var dIn = Chamfer(notLand, cols, rows);
            var dOut = Chamfer(land, cols, rows);
            var sdfTile = new double[land.Length];
            for (int i = 0; i < land.Length; i++)
            {
                double s = land[i] ? dIn[i] - 0.5 : -(dOut[i] - 0.5);
                sdfTile[i] = s;
                if (land[i])
                    tiles[i] = s < BeachWidth ? TileBeach : TileGrass;
                else
                    tiles[i] = s > -ShallowWidth ? TileWater : TileDeep;
            }

            // Corner signed distance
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

            var pinned = new bool[cornerLen];
            for (int tz = 0; tz < rows; tz++)
            {
                int trow = tz * cols;
                for (int tx = 0; tx < cols; tx++)
                {
                    byte t = tiles[trow + tx];
                    if (t == TileBeach || t == TileWater || t == TileDeep)
                    {
                        int c0 = tz * cc + tx;
                        pinned[c0] = true;
                        pinned[c0 + 1] = true;
                        pinned[c0 + cc] = true;
                        pinned[c0 + cc + 1] = true;
                    }
                }
            }

            var dcoastC = new double[cornerLen];
            double dmax = 0.0;
            for (int i = 0; i < cornerLen; i++)
            {
                double dc = Math.Max(0.0, sdfC[i] - (BeachWidth - 0.5));
                dcoastC[i] = dc;
                if (dc > dmax) dmax = dc;
            }

            // 2. High-Magnitude C²-Smooth Macro Terrain
            var cand = new List<(double Score, int Cx, int Cz)>();
            for (int cz = 2; cz < cr - 2; cz += 2)
            {
                int crow = cz * cc;
                for (int cx = 2; cx < cc - 2; cx += 2)
                {
                    double dc = dcoastC[crow + cx];
                    if (dc > 4.0)
                        cand.Add((dc + 1.5 * (Rnd(nseed, 400 + crow + cx) - 0.5), cx, cz));
                }
            }
            cand.Sort((a, b) =>
            {
                int cmp = b.Score.CompareTo(a.Score);
                if (cmp != 0) return cmp;
                cmp = b.Cx.CompareTo(a.Cx);
                return cmp != 0 ? cmp : b.Cz.CompareTo(a.Cz);
            });
            var peaks = new List<(int Cx, int Cz)>();
            for (int i = 0; i < cand.Count && peaks.Count < 3; i++)
            {
                int cx = cand[i].Cx, cz = cand[i].Cz;
                bool ok = true;
                for (int j = 0; j < peaks.Count; j++)
                {
                    double dx = cx - peaks[j].Cx, dz = cz - peaks[j].Cz;
                    if (Math.Sqrt(dx * dx + dz * dz) < 24.0) { ok = false; break; }
                }
                if (ok) peaks.Add((cx, cz));
            }
            if (peaks.Count == 0) peaks.Add((cols / 2, rows / 2));

            double[] amps = { 1150.0, 920.0, 640.0 };
            int kdom = (int)(Hash2D(nseed, 5, 9) % (uint)Math.Max(1, Math.Min(2, peaks.Count)));
            if (kdom == 1 && peaks.Count > 1)
            {
                (amps[0], amps[1]) = (amps[1], amps[0]);
            }
            var hillList = new (double Hx, double Hz, double Hr, double Hh)[peaks.Count];
            for (int k = 0; k < peaks.Count; k++)
                hillList[k] = (peaks[k].Cx, peaks[k].Cz, 40.0 + 4.0 * k, amps[k]);

            double deepX = peaks[0].Cx, deepZ = peaks[0].Cz;
            double ewTilt = (Hash2D(nseed, 8, 7) / 65535.0 - 0.5) * 160.0;
            double ax = coveCx - deepX, az = mz - deepZ;
            double alen2 = Math.Max(1.0, ax * ax + az * az);
            double dmaxSafe = Math.Max(1.0, dmax);

            var h = new double[cornerLen];
            for (int cz = 0; cz < cr; cz++)
            {
                int crow = cz * cc;
                for (int cx = 0; cx < cc; cx++)
                {
                    int idx = crow + cx;
                    if (pinned[idx]) continue;
                    double dCoast = dcoastC[idx];
                    if (dCoast <= 0.0) continue;
                    double tInland = Math.Min(1.0, dCoast / dmaxSafe);
                    double coastRamp = Quintic(dCoast / 15.0);
                    double inlandRise = 1500.0 * (0.55 * tInland + 0.45 * Quintic(tInland));
                    double macroFbm = (Fbm(nseed, cx, cz, 52.0, 3) - 0.38) * 320.0;
                    double tX = cx / Math.Max(1.0, (double)cols) - 0.5;
                    double raw = inlandRise + macroFbm + ewTilt * tX;
                    for (int k = 0; k < hillList.Length; k++)
                    {
                        var hl = hillList[k];
                        double dx = cx - hl.Hx, dz = cz - hl.Hz;
                        double d2 = dx * dx + dz * dz;
                        double hr2 = hl.Hr * hl.Hr;
                        if (d2 < hr2)
                        {
                            double u = 1.0 - d2 / hr2;
                            raw += hl.Hh * (u * u * u);
                        }
                    }
                    double tV = Math.Clamp(((cx - deepX) * ax + (cz - deepZ) * az) / alen2, 0.0, 1.0);
                    double pxV = deepX + ax * tV, pzV = deepZ + az * tV;
                    double vdx = Math.Sqrt((cx - pxV) * (cx - pxV) + (cz - pzV) * (cz - pzV));
                    const double vw = 18.0;
                    if (vdx < vw)
                    {
                        double u = 1.0 - (vdx * vdx) / (vw * vw);
                        raw -= 200.0 * (u * u * u) * (0.35 + 0.65 * Quintic(tV));
                    }
                    double val = raw * coastRamp;
                    val = Math.Min(val, dCoast * 54.0);
                    h[idx] = Math.Clamp(val, 0.0, 1500.0);
                }
            }

            h = Laplacian9(h, cc, cr, 12, fixedMask: pinned);
            for (int i = 0; i < cornerLen; i++) h[i] *= SmallHeightScale;

            // 3. Place Post Office inland of the sheltered harbour mouth; pier runs from PO out into cove
            const int poW = 6, poH = 6;
            bool RectAllGrass(int x0, int y0, int w, int hh)
            {
                if (x0 < 1 || y0 < 1 || x0 + w >= cols - 1 || y0 + hh >= rows - 1) return false;
                for (int tz = y0; tz < y0 + hh; tz++)
                {
                    int trow = tz * cols;
                    for (int tx = x0; tx < x0 + w; tx++)
                        if (tiles[trow + tx] != TileGrass) return false;
                }
                return true;
            }

            int poX = -1, poY = -1;
            double[] dists = { 8.5, 9.5, 7.5, 10.5, 11.5, 6.5, 12.5 };
            double[] lats = { 0.0, 2.0, -2.0, 4.0, -4.0, 6.0, -6.0 };
            for (int di = 0; di < dists.Length && poX < 0; di++)
            {
                double dist = dists[di];
                for (int li = 0; li < lats.Length; li++)
                {
                    double lat = lats[li];
                    double cxp = mx + 0.5 + hnx * dist - hnz * lat;
                    double czp = mz + 0.5 + hnz * dist + hnx * lat;
                    int x0 = (int)Math.Round(cxp - poW / 2.0);
                    int y0 = (int)Math.Round(czp - poH / 2.0);
                    if (RectAllGrass(x0, y0, poW, poH) && RectAllGrass(x0 - 1, y0 - 1, poW + 2, poH + 2))
                    {
                        poX = x0; poY = y0; break;
                    }
                }
            }
            if (poX < 0)
            {
                double bestD = double.PositiveInfinity;
                for (int y0 = 1; y0 < rows - poH - 1; y0++)
                {
                    for (int x0 = 1; x0 < cols - poW - 1; x0++)
                    {
                        if (!RectAllGrass(x0, y0, poW, poH)) continue;
                        double d = Math.Sqrt((x0 + 3 - mx) * (x0 + 3 - mx) + (y0 + 3 - mz) * (y0 + 3 - mz));
                        if (d < bestD) { bestD = d; poX = x0; poY = y0; }
                    }
                }
            }

            const int dockW = 4, dockH = 3;
            double pcx = poX + poW / 2.0, pcz = poY + poH / 2.0;
            double vx = mx + 0.5 - pcx, vz = mz + 0.5 - pcz;
            double vl = Math.Max(1e-6, Math.Sqrt(vx * vx + vz * vz));
            vx /= vl; vz /= vl;
            int dockX = -1, dockY = -1;
            double[] exts = { 2.0, 3.0, 1.0, 4.0, 0.0 };
            for (int ei = 0; ei < exts.Length; ei++)
            {
                double ext = exts[ei];
                double dcx = mx + 0.5 + vx * ext;
                double dcz = mz + 0.5 + vz * ext;
                int x0 = (int)Math.Round(dcx - dockW / 2.0);
                int y0 = (int)Math.Round(dcz - dockH / 2.0);
                if (x0 >= 0 && y0 >= 0 && x0 + dockW <= cols && y0 + dockH <= rows)
                {
                    bool allSea = true;
                    for (int tz = y0; tz < y0 + dockH && allSea; tz++)
                    {
                        int trow = tz * cols;
                        for (int tx = x0; tx < x0 + dockW; tx++)
                        {
                            byte t = tiles[trow + tx];
                            if (t != TileBeach && t != TileWater && t != TileDeep) { allSea = false; break; }
                        }
                    }
                    if (allSea) { dockX = x0; dockY = y0; break; }
                }
            }
            if (dockX < 0)
            {
                dockX = Math.Clamp((int)Math.Round(mx + 0.5 + vx * 2.0 - dockW / 2.0), 0, cols - dockW);
                dockY = Math.Clamp((int)Math.Round(mz + 0.5 + vz * 2.0 - dockH / 2.0), 0, rows - dockH);
            }

            double poSum = 0.0;
            int poCnt = 0;
            for (int cz = poY; cz <= poY + poH; cz++)
                for (int cx = poX; cx <= poX + poW; cx++)
                {
                    poSum += h[cz * cc + cx];
                    poCnt++;
                }
            int poElev = (int)Math.Round(Math.Clamp(poSum / poCnt, 0.0, 90.0));
            for (int cz = 0; cz < cr; cz++)
            {
                int crow = cz * cc;
                for (int cx = 0; cx < cc; cx++)
                {
                    int idx = crow + cx;
                    if (pinned[idx]) continue;
                    int dx = Math.Max(0, Math.Max(poX - cx, cx - (poX + poW)));
                    int dz = Math.Max(0, Math.Max(poY - cz, cz - (poY + poH)));
                    double d = Math.Sqrt(dx * dx + dz * dz);
                    if (d == 0.0)
                    {
                        h[idx] = poElev;
                    }
                    else if (d < 14.0)
                    {
                        double wt = Quintic(1.0 - d / 14.0);
                        h[idx] = h[idx] * (1.0 - wt) + poElev * wt;
                    }
                }
            }
            h = Laplacian9(h, cc, cr, 6, fixedMask: pinned);

            var poMask = new bool[cornerLen];
            for (int cz = poY; cz <= poY + poH; cz++)
                for (int cx = poX; cx <= poX + poW; cx++)
                    poMask[cz * cc + cx] = true;
            for (int tz = poY; tz < poY + poH; tz++)
                for (int tx = poX; tx < poX + poW; tx++)
                    tiles[tz * cols + tx] = TilePo;

            // 4. Clean Organic Contour-Following Road Network (4-connected coarse S=2 A*)
            const int S = CoarseStride;
            int gcols = cols / S;
            int grows = rows / S;

            double NodeH(int gx, int gz)
            {
                int cx = Math.Min(cols, gx * S + 1);
                int cz = Math.Min(rows, gz * S + 1);
                return h[cz * cc + cx];
            }

            bool NodeValid(int gx, int gz)
            {
                if (gx < 2 || gx >= gcols - 2 || gz < 2 || gz >= grows - 2) return false;
                int tx0 = gx * S, tz0 = gz * S;
                for (int tz = tz0; tz < tz0 + S; tz++)
                {
                    int trow = tz * cols;
                    for (int tx = tx0; tx < tx0 + S; tx++)
                    {
                        byte t = tiles[trow + tx];
                        if (t == TileBeach || t == TileWater || t == TileDeep || t == TilePo) return false;
                    }
                }
                return true;
            }

            var validGrid = new bool[grows * gcols];
            var inlNode = new double[grows * gcols];
            var allValidNodes = new List<(int Gx, int Gz)>();
            var candNodes = new List<(int Gx, int Gz)>();
            for (int gz = 0; gz < grows; gz++)
            {
                for (int gx = 0; gx < gcols; gx++)
                {
                    if (!NodeValid(gx, gz)) continue;
                    int gi = gz * gcols + gx;
                    validGrid[gi] = true;
                    int tx0 = gx * S, tz0 = gz * S;
                    double dmin = double.PositiveInfinity;
                    for (int tz = tz0; tz < tz0 + S; tz++)
                        for (int tx = tx0; tx < tx0 + S; tx++)
                            dmin = Math.Min(dmin, dIn[tz * cols + tx]);
                    inlNode[gi] = dmin;
                    allValidNodes.Add((gx, gz));
                    if (dmin >= 2.5) candNodes.Add((gx, gz));
                }
            }
            if (candNodes.Count < 6) candNodes = allValidNodes;

            (int Gx, int Gz) SnapValidAny(int gx, int gz)
            {
                if (NodeValid(gx, gz)) return (gx, gz);
                for (int r = 1; r < 16; r++)
                    for (int dz = -r; dz <= r; dz++)
                        for (int dx = -r; dx <= r; dx++)
                            if (NodeValid(gx + dx, gz + dz)) return (gx + dx, gz + dz);
                return (gx, gz);
            }

            var hubN = SnapValidAny((poX + poW / 2) / S, (poY + poH / 2) / S);
            // Defensive guard: if hubN landed on a tiny isolated validGrid peninsula (< 12 nodes),
            // snap to the nearest node in the largest 4-connected component of validGrid (no-op on normal seeds).
            {
                var vComp = new int[grows * gcols];
                for (int i = 0; i < vComp.Length; i++) vComp[i] = -1;
                var vSizes = new List<int>();
                var vQ = new int[grows * gcols];
                for (int gz = 0; gz < grows; gz++)
                {
                    for (int gx = 0; gx < gcols; gx++)
                    {
                        int gi = gz * gcols + gx;
                        if (!validGrid[gi] || vComp[gi] >= 0) continue;
                        int cid = vSizes.Count;
                        int vh = 0, vt = 0;
                        vComp[gi] = cid;
                        vQ[vt++] = gi;
                        while (vh < vt)
                        {
                            int cur = vQ[vh++];
                            int cx = cur % gcols, cz = cur / gcols;
                            for (int k = 0; k < 4; k++)
                            {
                                int nx = cx + Dirs4[k].Dx, nz = cz + Dirs4[k].Dz;
                                if (nx < 0 || nx >= gcols || nz < 0 || nz >= grows) continue;
                                int ni = nz * gcols + nx;
                                if (!validGrid[ni] || vComp[ni] >= 0) continue;
                                vComp[ni] = cid;
                                vQ[vt++] = ni;
                            }
                        }
                        vSizes.Add(vt);
                    }
                }
                int hubCid = validGrid[hubN.Gz * gcols + hubN.Gx] ? vComp[hubN.Gz * gcols + hubN.Gx] : -1;
                if (vSizes.Count > 0 && (hubCid < 0 || vSizes[hubCid] < 12))
                {
                    int bigCid = ArgMax(vSizes);
                    double bestD = double.PositiveInfinity;
                    for (int gz = 0; gz < grows; gz++)
                        for (int gx = 0; gx < gcols; gx++)
                            if (vComp[gz * gcols + gx] == bigCid)
                            {
                                double d = Math.Sqrt((gx - hubN.Gx) * (gx - hubN.Gx) + (gz - hubN.Gz) * (gz - hubN.Gz));
                                if (d < bestD) { bestD = d; hubN = (gx, gz); }
                            }
                }
            }
            var anchors = new List<(int Gx, int Gz)> { hubN };
            static double DNode((int Gx, int Gz) a, (int Gx, int Gz) b)
            {
                double dx = a.Gx - b.Gx, dz = a.Gz - b.Gz;
                return Math.Sqrt(dx * dx + dz * dz);
            }

            while (anchors.Count < 11 && candNodes.Count > 0)
            {
                bool hasBest = false;
                double bestScore = double.NegativeInfinity;
                (int Gx, int Gz) bestNode = default;
                for (int i = 0; i < candNodes.Count; i++)
                {
                    var n = candNodes[i];
                    bool already = false;
                    for (int a = 0; a < anchors.Count; a++)
                        if (anchors[a] == n) { already = true; break; }
                    if (already) continue;
                    if (DNode(n, hubN) < 3.0) continue;
                    double dmin = double.PositiveInfinity;
                    for (int a = 0; a < anchors.Count; a++)
                    {
                        double d = DNode(n, anchors[a]);
                        if (d < dmin) dmin = d;
                    }
                    double score = dmin + 0.35 * inlNode[n.Gz * gcols + n.Gx] + 0.8 * (Hash2D(unchecked(nseed + 21u), n.Gx, n.Gz) / 65535.0);
                    if (!hasBest || score > bestScore)
                    {
                        hasBest = true;
                        bestScore = score;
                        bestNode = n;
                    }
                }
                if (!hasBest) break;
                anchors.Add(bestNode);
            }

            double cgx = hubN.Gx, cgz = hubN.Gz;
            if (candNodes.Count > 0)
            {
                double sx = 0.0, sz = 0.0;
                for (int i = 0; i < candNodes.Count; i++) { sx += candNodes[i].Gx; sz += candNodes[i].Gz; }
                cgx = sx / candNodes.Count;
                cgz = sz / candNodes.Count;
            }
            var aHub = anchors[0];
            var rest = anchors.GetRange(1, anchors.Count - 1);

            var roadNodes = new bool[grows * gcols];
            var bestGArr = new double[grows * gcols * 5];
            var parentArr = new int[grows * gcols * 5];
            var heap = new RoadHeap();

            List<(int Gx, int Gz)> RouteOrganic((int Gx, int Gz) start, (int Gx, int Gz) goal)
            {
                for (int i = 0; i < bestGArr.Length; i++) { bestGArr[i] = 1e18; parentArr[i] = -1; }
                heap.Clear();
                int startState = (start.Gz * gcols + start.Gx) * 5 + 0; // pdir = -1 -> slot 0
                bestGArr[startState] = 0.0;
                double h0Init = Math.Abs(goal.Gx - start.Gx) + Math.Abs(goal.Gz - start.Gz);
                heap.Push(new RoadHeapNode(h0Init, 0.0, start.Gx, start.Gz, -1));

                while (heap.Count > 0)
                {
                    var cur = heap.Pop();
                    if (cur.X == goal.Gx && cur.Z == goal.Gz)
                    {
                        var path = new List<(int Gx, int Gz)>();
                        int st = (cur.Z * gcols + cur.X) * 5 + (cur.PDir + 1);
                        while (parentArr[st] >= 0)
                        {
                            int nodeIdx = st / 5;
                            path.Add((nodeIdx % gcols, nodeIdx / gcols));
                            st = parentArr[st];
                        }
                        path.Add(start);
                        path.Reverse();
                        return path;
                    }
                    int curState = (cur.Z * gcols + cur.X) * 5 + (cur.PDir + 1);
                    if (cur.G > bestGArr[curState] + 1e-9) continue;
                    double nh0 = NodeH(cur.X, cur.Z);
                    for (int di = 0; di < 4; di++)
                    {
                        int nx = cur.X + Dirs4[di].Dx, nz = cur.Z + Dirs4[di].Dz;
                        if (nx < 0 || nx >= gcols || nz < 0 || nz >= grows || !validGrid[nz * gcols + nx]) continue;
                        double nh1 = NodeH(nx, nz);
                        double gradePct = Math.Abs(nh1 - nh0) / (S * 2.0);
                        double stepCost = 1.0 + 0.038 * Math.Pow(gradePct, 2.2);
                        if (cur.PDir != -1 && cur.PDir != di) stepCost += 2.2;
                        stepCost += 0.12 * (Hash2D(unchecked(nseed + 41u), nx, nz) / 65535.0);
                        if (roadNodes[nz * gcols + nx]) stepCost *= 0.42;
                        double ng = cur.G + stepCost;
                        int nextState = (nz * gcols + nx) * 5 + (di + 1);
                        if (ng < bestGArr[nextState])
                        {
                            bestGArr[nextState] = ng;
                            parentArr[nextState] = curState;
                            double heur = (Math.Abs(goal.Gx - nx) + Math.Abs(goal.Gz - nz)) * 0.90;
                            heap.Push(new RoadHeapNode(ng + heur, ng, nx, nz, di));
                        }
                    }
                }
                return new List<(int Gx, int Gz)> { start, goal };
            }

            var routePairs = new List<((int Gx, int Gz) A, (int Gx, int Gz) B)>();
            for (int i = 0; i < rest.Count; i++) routePairs.Add((aHub, rest[i]));
            var ring = rest
                .Select((n, idx) => (Node: n, Angle: Math.Atan2(n.Gz - cgz, n.Gx - cgx), Idx: idx))
                .OrderBy(e => e.Angle).ThenBy(e => e.Idx)
                .Select(e => e.Node)
                .ToList();
            for (int i = 0; i < ring.Count; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % ring.Count];
                if (DNode(a, b) <= 16.0 && Hash2D(unchecked(nseed + 33u), a.Gx + b.Gx, a.Gz + b.Gz) % 3u != 0u)
                    routePairs.Add((a, b));
            }

            var paths = new List<List<(int Gx, int Gz)>>(routePairs.Count);
            for (int i = 0; i < routePairs.Count; i++)
            {
                var p = RouteOrganic(routePairs[i].A, routePairs[i].B);
                paths.Add(p);
                for (int k = 0; k < p.Count; k++)
                    roadNodes[p[k].Gz * gcols + p[k].Gx] = true;
            }

            for (int i = 0; i < paths.Count; i++)
            {
                var p = paths[i];
                for (int k = 0; k < p.Count; k++)
                {
                    int tx0 = p[k].Gx * S, tz0 = p[k].Gz * S;
                    for (int tz = tz0; tz < tz0 + S; tz++)
                        for (int tx = tx0; tx < tx0 + S; tx++)
                            tiles[tz * cols + tx] = TileStreet;
                }
            }

            // Connect Post Office to harbour pier: 2-tile-wide quay along PO->dock line
            double dkx = dockX + dockW / 2.0, dkz = dockY + dockH / 2.0;
            int qSteps = (int)(Math.Sqrt((dkx - pcx) * (dkx - pcx) + (dkz - pcz) * (dkz - pcz)) * 2.0) + 1;
            for (int s = 0; s <= qSteps; s++)
            {
                double t = s / (double)Math.Max(1, qSteps);
                double qx = pcx + (dkx - pcx) * t, qz = pcz + (dkz - pcz) * t;
                int fx = (int)Math.Floor(qx), fz = (int)Math.Floor(qz);
                for (int ddz = -1; ddz <= 0; ddz++)
                {
                    int tz = fz + ddz;
                    if (tz < 0 || tz >= rows) continue;
                    for (int ddx = -1; ddx <= 0; ddx++)
                    {
                        int tx = fx + ddx;
                        if (tx < 0 || tx >= cols) continue;
                        byte curT = tiles[tz * cols + tx];
                        if ((curT == TileGrass || curT == TileBeach)
                            && !(tx >= dockX && tx < dockX + dockW && tz >= dockY && tz < dockY + dockH))
                        {
                            tiles[tz * cols + tx] = TileStreet;
                        }
                    }
                }
            }

            // Build street corner mask & sorted unique street edges
            var isStreet = new bool[cornerLen];
            var stEdgeH = new bool[cornerLen]; // horizontal edge (c, c+1)
            var stEdgeV = new bool[cornerLen]; // vertical edge (c, c+cc)
            for (int tz = 0; tz < rows; tz++)
            {
                int trow = tz * cols;
                for (int tx = 0; tx < cols; tx++)
                {
                    if (tiles[trow + tx] != TileStreet) continue;
                    int c00 = tz * cc + tx;
                    int c10 = c00 + 1;
                    int c01 = c00 + cc;
                    int c11 = c01 + 1;
                    isStreet[c00] = true; isStreet[c10] = true; isStreet[c01] = true; isStreet[c11] = true;
                    stEdgeH[c00] = true;
                    stEdgeH[c01] = true;
                    stEdgeV[c00] = true;
                    stEdgeV[c10] = true;
                }
            }
            var streetEdgeList = new List<(int A, int B)>();
            for (int c = 0; c < cornerLen; c++)
            {
                if (stEdgeH[c]) streetEdgeList.Add((c, c + 1));
                if (stEdgeV[c]) streetEdgeList.Add((c, c + cc));
            }
            var streetEdges = streetEdgeList.ToArray();

            // 5. Seamless Terrain + Street Grade Cap
            var pinOrPo = new bool[cornerLen];
            var streetFixed = new bool[cornerLen];
            var fixedValsPo = new double[cornerLen];
            for (int i = 0; i < cornerLen; i++)
            {
                pinOrPo[i] = pinned[i] || poMask[i];
                streetFixed[i] = isStreet[i] || pinOrPo[i];
                if (poMask[i]) fixedValsPo[i] = poElev;
            }

            var hi = new int[cornerLen];
            for (int i = 0; i < cornerLen; i++) hi[i] = (int)Math.Round(h[i]);
            EnforceEdgeCap(hi, streetEdges, pinOrPo, maxStepCm: 19, symPasses: 36);

            var h2 = new double[cornerLen];
            for (int i = 0; i < cornerLen; i++) h2[i] = hi[i];
            h2 = Laplacian9(h2, cc, cr, 8, fixedMask: streetFixed, fixedVals: h2);
            h2 = Laplacian9(h2, cc, cr, 6, fixedMask: pinOrPo, fixedVals: fixedValsPo);

            for (int i = 0; i < cornerLen; i++) hi[i] = (int)Math.Round(h2[i]);
            EnforceEdgeCap(hi, streetEdges, pinOrPo, maxStepCm: 20, symPasses: 24);
            for (int i = 0; i < cornerLen; i++) h2[i] = hi[i];
            h2 = Laplacian9(h2, cc, cr, 4, fixedMask: streetFixed, fixedVals: h2);

            // 6. Organic Terrain-Flowing House Placement
            var distSt = new int[rows * cols];
            for (int i = 0; i < distSt.Length; i++) distSt[i] = 99;
            var bfsQ = new int[rows * cols];
            int qHead = 0, qTail = 0;
            for (int tz = 0; tz < rows; tz++)
            {
                int trow = tz * cols;
                for (int tx = 0; tx < cols; tx++)
                {
                    if (tiles[trow + tx] == TileStreet)
                    {
                        distSt[trow + tx] = 0;
                        bfsQ[qTail++] = trow + tx;
                    }
                }
            }
            while (qHead < qTail)
            {
                int cur = bfsQ[qHead++];
                int d = distSt[cur];
                if (d >= 7) continue;
                int x = cur % cols, z = cur / cols;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + Dirs4[k].Dx, nz = z + Dirs4[k].Dz;
                    if (nx >= 0 && nx < cols && nz >= 0 && nz < rows)
                    {
                        int ni = nz * cols + nx;
                        if (distSt[ni] > d + 1)
                        {
                            distSt[ni] = d + 1;
                            bfsQ[qTail++] = ni;
                        }
                    }
                }
            }

            int rngIdx = 0;
            double Rand01()
            {
                rngIdx++;
                return Hash2D(unchecked(nseed + 999u), rngIdx, unchecked((int)seed)) / 65535.0;
            }

            var occupied = new bool[rows * cols];
            for (int i = 0; i < tiles.Length; i++) occupied[i] = tiles[i] != TileGrass;
            for (int z = 0; z < Math.Min(2, rows); z++)
                for (int x = 0; x < cols; x++) occupied[z * cols + x] = true;
            for (int z = 0; z < rows; z++)
            {
                for (int x = 0; x < Math.Min(2, cols); x++) occupied[z * cols + x] = true;
                for (int x = Math.Max(0, cols - 2); x < cols; x++) occupied[z * cols + x] = true;
            }
            for (int z = Math.Max(0, poY - 2); z < Math.Min(rows, poY + poH + 2); z++)
                for (int x = Math.Max(0, poX - 2); x < Math.Min(cols, poX + poW + 2); x++)
                    occupied[z * cols + x] = true;

            var streetBuf = new bool[rows * cols];
            for (int tz = 0; tz < rows; tz++)
            {
                for (int tx = 0; tx < cols; tx++)
                {
                    if (tiles[tz * cols + tx] != TileStreet) continue;
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        int nz = tz + dz;
                        if (nz < 0 || nz >= rows) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = tx + dx;
                            if (nx >= 0 && nx < cols) streetBuf[nz * cols + nx] = true;
                        }
                    }
                }
            }

            var candidates = new List<(double Score, int Tx, int Tz)>();
            for (int tz = 3; tz < rows - 9; tz++)
            {
                int trow = tz * cols;
                int crow = tz * cc;
                for (int tx = 3; tx < cols - 5; tx++)
                {
                    int ds = distSt[trow + tx];
                    if (ds >= 2 && ds <= 6 && tiles[trow + tx] == TileGrass)
                    {
                        double dslope = Math.Max(
                            Math.Abs(h2[crow + tx + 1] - h2[crow + tx]),
                            Math.Max(
                                Math.Abs(h2[crow + cc + tx] - h2[crow + tx]),
                                Math.Abs(h2[crow + cc + tx + 1] - h2[crow + tx + 1])
                            )
                        ) / 2.0;
                        if (dslope > 27.0) continue;
                        double score = -dslope * 0.40 + Rand01() * 15.0;
                        if (ds == 2 || ds == 3) score += 3.0;
                        candidates.Add((score, tx, tz));
                    }
                }
            }
            candidates.Sort((a, b) =>
            {
                int cmp = b.Score.CompareTo(a.Score);
                if (cmp != 0) return cmp;
                cmp = b.Tx.CompareTo(a.Tx);
                return cmp != 0 ? cmp : b.Tz.CompareTo(a.Tz);
            });

            (int W, int H)[] sizeChoices = { (3, 3), (4, 3), (3, 4), (4, 4), (3, 3), (4, 3) };
            var houseLots = new List<TileRect>();
            var placedCenters = new List<(double Cx, double Cz)>();
            const int targetHouses = 38;

            for (int ci = 0; ci < candidates.Count && placedCenters.Count < targetHouses; ci++)
            {
                int tx = candidates[ci].Tx, tz = candidates[ci].Tz;
                var (w, hh) = sizeChoices[(int)(Rand01() * sizeChoices.Length) % sizeChoices.Length];
                int x0 = tx - w / 2, y0 = tz - hh / 2;
                if (x0 < 2 || y0 < 2 || x0 + w >= cols - 2 || y0 + hh >= rows - 8) continue;

                bool blocked = false;
                for (int z = y0 - 1; z < y0 + hh + 1 && !blocked; z++)
                {
                    int trow = z * cols;
                    for (int x = x0 - 1; x < x0 + w + 1; x++)
                        if (occupied[trow + x]) { blocked = true; break; }
                }
                if (blocked) continue;

                int minD = int.MaxValue;
                for (int z = y0; z < y0 + hh && !blocked; z++)
                {
                    int trow = z * cols;
                    for (int x = x0; x < x0 + w; x++)
                    {
                        if (streetBuf[trow + x]) { blocked = true; break; }
                        int ds = distSt[trow + x];
                        if (ds < minD) minD = ds;
                    }
                }
                if (blocked || minD < 2 || minD > 6) continue;

                double cxH = x0 + w * 0.5, czH = y0 + hh * 0.5;
                double elevM = h2[(int)czH * cc + (int)cxH] / 100.0;
                double minSep = 4.4 + 0.08 * elevM + Rand01() * 1.6;
                bool tooClose = false;
                for (int p = 0; p < placedCenters.Count; p++)
                {
                    double dx = cxH - placedCenters[p].Cx, dz = czH - placedCenters[p].Cz;
                    if (Math.Sqrt(dx * dx + dz * dz) < minSep) { tooClose = true; break; }
                }
                if (tooClose) continue;

                for (int z = y0 - 1; z < y0 + hh + 1; z++)
                    for (int x = x0 - 1; x < x0 + w + 1; x++)
                        occupied[z * cols + x] = true;
                for (int z = y0; z < y0 + hh; z++)
                    for (int x = x0; x < x0 + w; x++)
                        tiles[z * cols + x] = TileLot;
                placedCenters.Add((cxH, czH));
                houseLots.Add(new TileRect(x0, y0, w, hh));
            }

            // 7. Natural Lot Pad Seating
            var delta = new double[cornerLen];
            var weight = new double[cornerLen];
            for (int pass = 0; pass < 4; pass++)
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
                    double meanH = sum / cnt;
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
                                delta[idx] += (clamped - h2[idx]) * 0.92;
                                weight[idx] += 0.92;
                            }
                            else if (dist < skirtR)
                            {
                                double wf = 0.28 * Quintic(1.0 - dist / skirtR);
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
                    if (poMask[i]) h2[i] = poElev;
                }
            }

            h2 = Laplacian9(h2, cc, cr, 2, fixedMask: streetFixed, fixedVals: h2);

            // Peak normalization into [1180, 1380] cm band
            double pk = 0.0;
            for (int i = 0; i < cornerLen; i++) if (h2[i] > pk) pk = h2[i];
            if (pk > 1.0)
            {
                double target = Math.Clamp(pk, 1180.0, 1380.0);
                double fac = target / pk;
                if (Math.Abs(fac - 1.0) > 0.01)
                {
                    poElev = (int)Math.Round(poElev * fac);
                    for (int i = 0; i < cornerLen; i++)
                    {
                        h2[i] *= fac;
                        if (pinned[i]) h2[i] = 0.0;
                        if (poMask[i]) h2[i] = poElev;
                    }
                }
            }

            // 8. Coupled Final Guarantee Loop
            var allEdgeList = new List<(int A, int B)>(cornerLen * 2);
            for (int cz = 0; cz < cr; cz++)
            {
                int crow = cz * cc;
                for (int cx = 0; cx < cc; cx++)
                {
                    int c = crow + cx;
                    if (cx + 1 < cc) allEdgeList.Add((c, c + 1));
                    if (cz + 1 < cr) allEdgeList.Add((c, c + cc));
                }
            }
            var allEdges = allEdgeList.ToArray();

            var lotMask = new bool[cornerLen];
            var stLotPinPo = new bool[cornerLen];
            for (int li = 0; li < houseLots.Count; li++)
            {
                var d = houseLots[li];
                for (int cz = d.Y; cz <= d.Y + d.H; cz++)
                    for (int cx = d.X; cx <= d.X + d.W; cx++)
                        lotMask[cz * cc + cx] = true;
            }
            for (int i = 0; i < cornerLen; i++)
                stLotPinPo[i] = isStreet[i] || lotMask[i] || pinOrPo[i];

            for (int i = 0; i < cornerLen; i++) hi[i] = (int)Math.Round(h2[i]);

            void ClampLotsAllMean(int limitCm, int halfCm)
            {
                for (int li = 0; li < houseLots.Count; li++)
                {
                    var d = houseLots[li];
                    int minV = int.MaxValue, maxV = int.MinValue;
                    double sum = 0.0;
                    int cnt = 0;
                    for (int cz = d.Y; cz <= d.Y + d.H; cz++)
                        for (int cx = d.X; cx <= d.X + d.W; cx++)
                        {
                            int v = hi[cz * cc + cx];
                            if (v < minV) minV = v;
                            if (v > maxV) maxV = v;
                            sum += v; cnt++;
                        }
                    if (maxV - minV > limitCm)
                    {
                        int meanH = (int)Math.Round(sum / cnt);
                        for (int cz = d.Y; cz <= d.Y + d.H; cz++)
                            for (int cx = d.X; cx <= d.X + d.W; cx++)
                            {
                                int idx = cz * cc + cx;
                                if (!streetFixed[idx])
                                    hi[idx] = Math.Clamp(hi[idx], meanH - halfCm, meanH + halfCm);
                            }
                    }
                }
            }

            void ClampLotsFreeMean(int limitCm, int halfCm)
            {
                for (int li = 0; li < houseLots.Count; li++)
                {
                    var d = houseLots[li];
                    int minV = int.MaxValue, maxV = int.MinValue;
                    double freeSum = 0.0;
                    int freeCnt = 0;
                    for (int cz = d.Y; cz <= d.Y + d.H; cz++)
                        for (int cx = d.X; cx <= d.X + d.W; cx++)
                        {
                            int idx = cz * cc + cx;
                            int v = hi[idx];
                            if (v < minV) minV = v;
                            if (v > maxV) maxV = v;
                            if (!streetFixed[idx]) { freeSum += v; freeCnt++; }
                        }
                    if (maxV - minV > limitCm && freeCnt > 0)
                    {
                        int meanH = (int)Math.Round(freeSum / freeCnt);
                        for (int cz = d.Y; cz <= d.Y + d.H; cz++)
                            for (int cx = d.X; cx <= d.X + d.W; cx++)
                            {
                                int idx = cz * cc + cx;
                                if (!streetFixed[idx])
                                    hi[idx] = Math.Clamp(hi[idx], meanH - halfCm, meanH + halfCm);
                            }
                    }
                }
            }

            for (int round = 0; round < 3; round++)
            {
                EnforceEdgeCap(hi, streetEdges, pinOrPo, maxStepCm: 20, symPasses: 24);
                EnforceEdgeCap(hi, allEdges, streetFixed, maxStepCm: 70, symPasses: 24);
                ClampLotsAllMean(84, 42);
                EnforceEdgeCap(hi, allEdges, stLotPinPo, maxStepCm: 70, symPasses: 24);
            }
            EnforceEdgeCap(hi, allEdges, pinOrPo, maxStepCm: 70, symPasses: 20);
            EnforceEdgeCap(hi, streetEdges, pinOrPo, maxStepCm: 20, symPasses: 20);
            ClampLotsAllMean(88, 44);

            for (int r4 = 0; r4 < 4; r4++)
            {
                EnforceEdgeCap(hi, allEdges, pinOrPo, maxStepCm: 70, symPasses: 30);
                EnforceEdgeCap(hi, streetEdges, pinOrPo, maxStepCm: 20, symPasses: 30);
                ClampLotsFreeMean(94, 47);
            }
            EnforceEdgeCap(hi, allEdges, pinOrPo, maxStepCm: 70, symPasses: 30);
            EnforceEdgeCap(hi, streetEdges, pinOrPo, maxStepCm: 20, symPasses: 30);
            ClampLotsFreeMean(92, 46);
            EnforceEdgeCap(hi, allEdges, stLotPinPo, maxStepCm: 70, symPasses: 30);
            EnforceEdgeCap(hi, streetEdges, pinOrPo, maxStepCm: 20, symPasses: 30);

            // Local repair of residual steep edges (> 120 cm)
            var stNb = new List<int>?[cornerLen];
            var stAdjOrder = new List<int>();
            for (int i = 0; i < streetEdges.Length; i++)
            {
                int p = streetEdges[i].A, q = streetEdges[i].B;
                if (stNb[p] == null) { stNb[p] = new List<int>(); stAdjOrder.Add(p); }
                stNb[p]!.Add(q);
                if (stNb[q] == null) { stNb[q] = new List<int>(); stAdjOrder.Add(q); }
                stNb[q]!.Add(p);
            }

            var cornerLots = new List<int>?[cornerLen];
            for (int li = 0; li < houseLots.Count; li++)
            {
                var d = houseLots[li];
                for (int cz = d.Y; cz <= d.Y + d.H; cz++)
                    for (int cx = d.X; cx <= d.X + d.W; cx++)
                    {
                        int c = cz * cc + cx;
                        (cornerLots[c] ??= new List<int>()).Add(li);
                    }
            }

            bool SpreadOk(int c, int nv)
            {
                var list = cornerLots[c];
                if (list == null) return true;
                for (int i = 0; i < list.Count; i++)
                {
                    var d = houseLots[list[i]];
                    int minV = int.MaxValue, maxV = int.MinValue;
                    for (int cz = d.Y; cz <= d.Y + d.H; cz++)
                        for (int cx = d.X; cx <= d.X + d.W; cx++)
                        {
                            int idx = cz * cc + cx;
                            int v = idx == c ? nv : hi[idx];
                            if (v < minV) minV = v;
                            if (v > maxV) maxV = v;
                        }
                    if (maxV - minV > 98) return false;
                }
                return true;
            }

            bool TryMove(int c, int otherVal)
            {
                if (pinned[c] || poMask[c]) return false;
                int cv = hi[c];
                if (Math.Abs(cv - otherVal) <= 112) return true;
                int nv = otherVal + (cv > otherVal ? 112 : -112);
                if (isStreet[c])
                {
                    var nb = stNb[c];
                    if (nb != null)
                    {
                        bool violates = false;
                        for (int i = 0; i < nb.Count; i++)
                            if (Math.Abs(nv - hi[nb[i]]) > 20) { violates = true; break; }
                        if (violates)
                        {
                            int limHi = int.MaxValue, limLo = int.MinValue;
                            for (int i = 0; i < nb.Count; i++)
                            {
                                int v = hi[nb[i]];
                                if (v + 20 < limHi) limHi = v + 20;
                                if (v - 20 > limLo) limLo = v - 20;
                            }
                            int nv2 = Math.Min(Math.Max(nv, limLo), limHi);
                            if (nv2 != cv) hi[c] = nv2;
                            return false;
                        }
                    }
                }
                if (lotMask[c] && !SpreadOk(c, nv))
                {
                    int step = nv > cv ? 1 : -1;
                    int v = cv;
                    while (v != nv && SpreadOk(c, v + step)) v += step;
                    hi[c] = v;
                    return false;
                }
                hi[c] = nv;
                return true;
            }

            int CornerPriority(int c) => !isStreet[c] && !lotMask[c] ? 0 : isStreet[c] ? 1 : 2;

            for (int rep = 0; rep < 30; rep++)
            {
                int bad = 0;
                for (int i = 0; i < allEdges.Length; i++)
                {
                    int a = allEdges[i].A, b = allEdges[i].B;
                    if (Math.Abs(hi[a] - hi[b]) <= 120) continue;
                    bad++;
                    int c0 = a, c1 = b;
                    if (CornerPriority(b) < CornerPriority(a)) { c0 = b; c1 = a; }
                    bool done = TryMove(c0, hi[c1]);
                    if (!done) done = TryMove(c1, hi[c0]);
                    if (!done)
                    {
                        TryMove(c1, hi[c0]);
                        TryMove(c0, hi[c1]);
                    }
                }
                if (bad == 0) break;
            }
            EnforceEdgeCap(hi, streetEdges, pinOrPo, maxStepCm: 20, symPasses: 30);

            // PO terrace midpoint of adjacent street corners + quay street propagation
            int adjMin = int.MaxValue, adjMax = int.MinValue;
            for (int cz = poY; cz <= poY + poH; cz++)
            {
                for (int cx = poX; cx <= poX + poW; cx++)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = cx + Dirs4[k].Dx, nz = cz + Dirs4[k].Dz;
                        if (nx >= 0 && nx < cc && nz >= 0 && nz < cr)
                        {
                            int ni = nz * cc + nx;
                            if (isStreet[ni] && !poMask[ni])
                            {
                                int v = hi[ni];
                                if (v < adjMin) adjMin = v;
                                if (v > adjMax) adjMax = v;
                            }
                        }
                    }
                }
            }
            if (adjMin <= adjMax)
                poElev = Math.Max(0, (int)Math.Round((adjMax + adjMin) / 2.0));
            for (int i = 0; i < cornerLen; i++)
            {
                if (pinned[i]) hi[i] = 0;
                if (poMask[i]) hi[i] = poElev;
            }

            for (int q = 0; q < 40; q++)
            {
                bool changed = false;
                for (int ki = 0; ki < stAdjOrder.Count; ki++)
                {
                    int c = stAdjOrder[ki];
                    if (pinned[c]) continue;
                    var nbrs = stNb[c]!;
                    for (int ni = 0; ni < nbrs.Count; ni++)
                    {
                        int n = nbrs[ni];
                        int d = hi[c] - hi[n];
                        if (d > 20) { hi[c] = hi[n] + 20; changed = true; }
                        else if (-d > 20) { hi[c] = hi[n] - 20; changed = true; }
                    }
                }
                if (!changed) break;
            }
            for (int i = 0; i < cornerLen; i++) if (pinned[i]) hi[i] = 0;

            // Final reconciliation: remove residual land steps > 132 cm
            for (int rc = 0; rc < 60; rc++)
            {
                int moved = 0;
                for (int i = 0; i < allEdges.Length; i++)
                {
                    int a = allEdges[i].A, b = allEdges[i].B;
                    int va = hi[a], vb = hi[b];
                    if (Math.Abs(va - vb) <= 132) continue;
                    if (pinned[a] && pinned[b]) continue;
                    int hiC = va > vb ? a : b;
                    int loC = va > vb ? b : a;
                    for (int side = 0; side < 2; side++)
                    {
                        int c = side == 0 ? hiC : loC;
                        if (pinned[c] || poMask[c]) continue;
                        int oth = side == 0 ? loC : hiC;
                        int target = hi[oth] + (side == 0 ? 132 : -132);
                        int cv = hi[c];
                        int nv = target;
                        if (isStreet[c])
                        {
                            var nb = stNb[c];
                            if (nb != null && nb.Count > 0)
                            {
                                int limHi = int.MaxValue, limLo = int.MinValue;
                                for (int k = 0; k < nb.Count; k++)
                                {
                                    int v = hi[nb[k]];
                                    if (v + 20 < limHi) limHi = v + 20;
                                    if (v - 20 > limLo) limLo = v - 20;
                                }
                                nv = Math.Min(Math.Max(nv, limLo), limHi);
                            }
                        }
                        if (lotMask[c])
                        {
                            int step = nv > cv ? 1 : -1;
                            int v = cv;
                            while (v != nv && SpreadOk(c, v + step)) v += step;
                            nv = v;
                        }
                        if (nv != cv && Math.Abs(nv - hi[oth]) < Math.Abs(cv - hi[oth]))
                        {
                            hi[c] = nv;
                            moved++;
                            break;
                        }
                    }
                }
                if (moved == 0) break;
            }
            for (int i = 0; i < cornerLen; i++) if (pinned[i]) hi[i] = 0;

            // Rigid lot re-seat (up to 8 rounds)
            for (int ls = 0; ls < 8; ls++)
            {
                bool anyShift = false;
                for (int li = 0; li < houseLots.Count; li++)
                {
                    var d = houseLots[li];
                    int x0 = d.X, y0 = d.Y, w = d.W, hh = d.H;
                    int worst = 0;
                    for (int cz = y0; cz <= y0 + hh; cz++)
                    {
                        for (int cx = x0; cx <= x0 + w; cx++)
                        {
                            bool onRim = cz == y0 || cz == y0 + hh || cx == x0 || cx == x0 + w;
                            if (!onRim) continue;
                            int cVal = hi[cz * cc + cx];
                            for (int k = 0; k < 4; k++)
                            {
                                int nx = cx + Dirs4[k].Dx, nz = cz + Dirs4[k].Dz;
                                if (nx < 0 || nx >= cc || nz < 0 || nz >= cr) continue;
                                if (nz >= y0 && nz <= y0 + hh && nx >= x0 && nx <= x0 + w) continue;
                                int ni = nz * cc + nx;
                                if (pinned[ni]) continue;
                                int diff = hi[ni] - cVal;
                                if (Math.Abs(diff) > 132 && Math.Abs(diff) > Math.Abs(worst))
                                    worst = diff;
                            }
                        }
                    }
                    if (worst == 0) continue;
                    int shift = Math.Clamp(worst - (worst > 0 ? 126 : -126), -45, 45);
                    for (int cz = y0; cz <= y0 + hh; cz++)
                        for (int cx = x0; cx <= x0 + w; cx++)
                        {
                            int idx = cz * cc + cx;
                            if (!pinOrPo[idx]) hi[idx] += shift;
                        }
                    anyShift = true;
                }
                if (!anyShift) break;
                EnforceEdgeCap(hi, allEdges, stLotPinPo, maxStepCm: 70, symPasses: 30);
                for (int k = 0; k < 3; k++)
                {
                    EnforceEdgeCap(hi, streetEdges, pinOrPo, maxStepCm: 20, symPasses: 30);
                    EnforceEdgeCap(hi, allEdges, pinOrPo, maxStepCm: 70, symPasses: 30);
                }
                EnforceEdgeCap(hi, streetEdges, pinOrPo, maxStepCm: 20, symPasses: 30);
                ClampLotsFreeMean(96, 48);
            }
            for (int i = 0; i < cornerLen; i++) if (pinned[i]) hi[i] = 0;

            // Residual cliff guard (no-op whenever 0 cliffs already hold, preserving exact §5.1 outputs):
            bool HasLandCliff()
            {
                for (int tz = 0; tz < rows; tz++)
                {
                    int trow = tz * cols;
                    int crow = tz * cc;
                    for (int tx = 0; tx < cols; tx++)
                    {
                        byte t = tiles[trow + tx];
                        if (t == TileWater || t == TileDeep) continue;
                        int c00 = hi[crow + tx], c10 = hi[crow + tx + 1];
                        int c01 = hi[crow + cc + tx], c11 = hi[crow + cc + tx + 1];
                        if (Math.Abs(c10 - c00) > 140 || Math.Abs(c11 - c01) > 140
                            || Math.Abs(c01 - c00) > 140 || Math.Abs(c11 - c10) > 140)
                            return true;
                    }
                }
                return false;
            }
            for (int fix = 0; fix < 12 && HasLandCliff(); fix++)
            {
                EnforceEdgeCap(hi, allEdges, pinOrPo, maxStepCm: 132, symPasses: 40);
                EnforceEdgeCap(hi, streetEdges, pinOrPo, maxStepCm: 20, symPasses: 40);
                ClampLotsFreeMean(96, 48);
                for (int i = 0; i < cornerLen; i++) if (pinned[i]) hi[i] = 0;
            }

            var corners = new short[cornerLen];
            for (int i = 0; i < cornerLen; i++)
                corners[i] = (short)Math.Clamp(hi[i], short.MinValue, short.MaxValue);

            return new Result
            {
                Cols = cols,
                Rows = rows,
                Seed = seed,
                NoiseSeed = nseed,
                Archetype = arch,
                RawTiles = tiles,
                LandMask = land,
                SdfTile = sdfTile,
                CornersCm = corners,
                PostOfficeRect = new TileRect(poX, poY, poW, poH),
                PostOfficeElevCm = poElev,
                Harbour = new HarbourInfo(hx, hz, mx, mz, hnx, hnz, hconc, ccx, ccz, dockX, dockY, dockW, dockH, vx, vz),
                HouseLots = houseLots,
                CoarseCols = gcols,
                CoarseRows = grows,
                HubNode = hubN,
                CoarseRoadNodes = roadNodes,
                OrganicPaths = paths,
                LandComponentCount = finalComps.Count,
            };
        }

        private static int ArgMax(List<int> list)
        {
            int best = 0;
            for (int i = 1; i < list.Count; i++)
                if (list[i] > list[best]) best = i;
            return best;
        }

        private readonly struct RoadHeapNode
        {
            public readonly double F, G;
            public readonly int X, Z, PDir;
            public RoadHeapNode(double f, double g, int x, int z, int pdir)
            {
                F = f; G = g; X = x; Z = z; PDir = pdir;
            }

            public static bool Less(in RoadHeapNode a, in RoadHeapNode b)
            {
                if (a.F != b.F) return a.F < b.F;
                if (a.G != b.G) return a.G < b.G;
                if (a.X != b.X) return a.X < b.X;
                if (a.Z != b.Z) return a.Z < b.Z;
                return a.PDir < b.PDir;
            }
        }

        private sealed class RoadHeap
        {
            private readonly List<RoadHeapNode> _items = new List<RoadHeapNode>();
            public int Count => _items.Count;
            public void Clear() => _items.Clear();

            public void Push(in RoadHeapNode item)
            {
                _items.Add(item);
                int i = _items.Count - 1;
                while (i > 0)
                {
                    int up = (i - 1) >> 1;
                    if (!RoadHeapNode.Less(item, _items[up])) break;
                    _items[i] = _items[up];
                    i = up;
                }
                _items[i] = item;
            }

            public RoadHeapNode Pop()
            {
                var top = _items[0];
                var last = _items[_items.Count - 1];
                _items.RemoveAt(_items.Count - 1);
                if (_items.Count == 0) return top;
                int i = 0;
                int n = _items.Count;
                while (true)
                {
                    int l = (i << 1) + 1, r = l + 1, small = i;
                    var smallVal = last;
                    if (l < n && RoadHeapNode.Less(_items[l], smallVal)) { small = l; smallVal = _items[l]; }
                    if (r < n && RoadHeapNode.Less(_items[r], smallVal)) { small = r; }
                    if (small == i) break;
                    _items[i] = _items[small];
                    i = small;
                }
                _items[i] = last;
                return top;
            }
        }
    }
}
