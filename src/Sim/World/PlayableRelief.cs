using System;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Sim.World
{
    /// <summary>
    /// Deterministic integer-centimetre corner heightfield over a <see cref="WorldMap"/>'s
    /// <c>Cols × Rows</c> tile grid. Stores <c>(Cols + 1) × (Rows + 1)</c> corners in row-major order
    /// (<c>cz * (Cols + 1) + cx</c>), where corner <c>(cx, cz)</c> lies at world position
    /// <c>(cx * 2, cz * 2)</c> metres and <c>0</c> cm is the flat town datum (<c>y = 0</c>).
    /// Sampling follows the amended ADR-0026 §2 single-rounding integer bilinear rule with the
    /// far-edge rule, and cliff detection follows ADR-0026 §4 (<see cref="IslandTerrain.CliffSlopeCm"/>).
    /// </summary>
    public sealed class PlayableRelief
    {
        /// <summary>Tile edge length in whole centimetres (2 m = 200 cm, matching <see cref="SimConstants.TileSize"/>).</summary>
        public const int TileSizeCm = 200;

        /// <summary>Tile area in square centimetres (<see cref="TileSizeCm"/> × <see cref="TileSizeCm"/>).</summary>
        public const int TileAreaCm2 = TileSizeCm * TileSizeCm;

        /// <summary>Maximum absolute building pad height offset in whole centimetres (±1 m).</summary>
        public const int MaxBuildingPadCm = 100;

        /// <summary>Number of tiles along X.</summary>
        public int Cols { get; }

        /// <summary>Number of tiles along Z.</summary>
        public int Rows { get; }

        /// <summary>Number of corner vertices along X (<c>Cols + 1</c>).</summary>
        public int CornerCols => Cols + 1;

        /// <summary>Number of corner vertices along Z (<c>Rows + 1</c>).</summary>
        public int CornerRows => Rows + 1;

        /// <summary>Row-major corner heights in whole centimetres, length <c>(Cols + 1) * (Rows + 1)</c>.</summary>
        public short[] CornerCm { get; }

        /// <summary>Creates a playable relief heightfield by validating and copying <paramref name="corners"/>.</summary>
        public PlayableRelief(int cols, int rows, short[] corners)
            : this(cols, rows, ValidateAndCopy(cols, rows, corners), owned: true)
        {
        }

        internal PlayableRelief(int cols, int rows, short[] ownedCorners, bool owned)
        {
            if (!owned) throw new ArgumentException("Owned array expected.", nameof(owned));
            Cols = cols;
            Rows = rows;
            CornerCm = ownedCorners;
        }

        private static short[] ValidateAndCopy(int cols, int rows, short[] corners)
        {
            if (cols < 0) throw new ArgumentOutOfRangeException(nameof(cols), "Cols must be non-negative.");
            if (rows < 0) throw new ArgumentOutOfRangeException(nameof(rows), "Rows must be non-negative.");
            if (corners == null) throw new ArgumentNullException(nameof(corners));
            int expected = checked((cols + 1) * (rows + 1));
            if (corners.Length != expected)
                throw new ArgumentException($"Expected {expected} corner heights for {cols}x{rows} map, got {corners.Length}.", nameof(corners));
            var copy = new short[expected];
            Array.Copy(corners, copy, expected);
            return copy;
        }

        /// <summary>
        /// Integer division <paramref name="num"/> / <paramref name="den"/> (<paramref name="den"/> &gt; 0)
        /// rounded to the nearest integer, half away from zero, for both positive and negative numerators.
        /// </summary>
        public static long DivRH(long num, long den)
        {
            if (den <= 0) throw new ArgumentOutOfRangeException(nameof(den), "Denominator must be positive.");
            long half = den >> 1;
            return num >= 0 ? (num + half) / den : (num - half) / den;
        }

        /// <summary>Corner height in centimetres, clamping out-of-range corner indices to the map edges.</summary>
        public short CornerHeightCm(int cx, int cz)
        {
            int x = Math.Clamp(cx, 0, Cols);
            int z = Math.Clamp(cz, 0, Rows);
            return CornerCm[z * (Cols + 1) + x];
        }

        /// <summary>
        /// Samples the height in whole centimetres at integer world coordinates <c>(xCm, zCm)</c>
        /// using single-rounding integer bilinear interpolation and the far-edge rule.
        /// </summary>
        public int HeightCmAtCm(int xCm, int zCm)
        {
            if (Cols <= 0 || Rows <= 0) return 0;
            ResolveTileAndOffsetCm(xCm, zCm, out int tx, out int tz, out int u, out int v);
            int stride = Cols + 1;
            int row0 = tz * stride + tx;
            int row1 = row0 + stride;
            long h00 = CornerCm[row0];
            long h10 = CornerCm[row0 + 1];
            long h01 = CornerCm[row1];
            long h11 = CornerCm[row1 + 1];
            long su = TileSizeCm - u;
            long sv = TileSizeCm - v;
            long num = h00 * su * sv + h10 * u * sv + h01 * su * v + h11 * u * v;
            return (int)DivRH(num, TileAreaCm2);
        }

        /// <summary>
        /// Samples the height in whole centimetres at world position <c>(x, z)</c> metres.
        /// Returns 0 for NaN or Infinity inputs.
        /// </summary>
        public int HeightCmAt(float x, float z)
        {
            if (Cols <= 0 || Rows <= 0 || !IsFinite(x) || !IsFinite(z)) return 0;
            int xCm = WorldMetresToClampedCm(x, Cols);
            int zCm = WorldMetresToClampedCm(z, Rows);
            return HeightCmAtCm(xCm, zCm);
        }

        /// <summary>Samples the height in metres (<c>HeightCmAt(x, z) / 100f</c>) at world position <c>(x, z)</c>.</summary>
        public float HeightAt(float x, float z) => HeightCmAt(x, z) / 100f;

        /// <summary>
        /// Analytic bilinear slope magnitude as dimensionless rise/run (<c>tan(angle)</c>) at world
        /// position <c>(x, z)</c>. Returns 0 for NaN, Infinity, or flat ground.
        /// </summary>
        public float SlopeAt(float x, float z)
        {
            if (!TryGradientNumerators(x, z, out long gxNum, out long gzNum)) return 0f;
            if (gxNum == 0 && gzNum == 0) return 0f;
            float gx = gxNum / (float)TileAreaCm2;
            float gz = gzNum / (float)TileAreaCm2;
            return MathF.Sqrt(gx * gx + gz * gz);
        }

        /// <summary>
        /// Unit upward surface normal derived from the analytic bilinear gradient at world position
        /// <c>(x, z)</c>. Returns <c>(0, 1, 0)</c> for NaN, Infinity, or flat ground.
        /// </summary>
        public (float X, float Y, float Z) NormalAt(float x, float z)
        {
            if (!TryGradientNumerators(x, z, out long gxNum, out long gzNum)) return (0f, 1f, 0f);
            if (gxNum == 0 && gzNum == 0) return (0f, 1f, 0f);
            float gx = gxNum / (float)TileAreaCm2;
            float gz = gzNum / (float)TileAreaCm2;
            float invLen = 1f / MathF.Sqrt(gx * gx + 1f + gz * gz);
            return (gx == 0f ? 0f : -gx * invLen, invLen, gz == 0f ? 0f : -gz * invLen);
        }

        /// <summary>
        /// Tile-centre height in whole centimetres for tile <c>(tx, tz)</c>: the integer mean of its
        /// four corners rounded half away from zero via <see cref="DivRH"/>. Mathematically identical
        /// to <see cref="HeightCmAt"/> at tile centre <c>((tx + 0.5) * 2, (tz + 0.5) * 2)</c>.
        /// Returns 0 when out of bounds.
        /// </summary>
        public int TileCenterHeightCm(int tx, int tz)
        {
            if (tx < 0 || tz < 0 || tx >= Cols || tz >= Rows) return 0;
            int stride = Cols + 1;
            int row0 = tz * stride + tx;
            int row1 = row0 + stride;
            long sum = (long)CornerCm[row0] + CornerCm[row0 + 1] + CornerCm[row1] + CornerCm[row1 + 1];
            return (int)DivRH(sum, 4);
        }

        /// <summary>
        /// Largest absolute height difference in centimetres across the four 2 m edges of tile
        /// <c>(tx, tz)</c>. Returns 0 when out of bounds.
        /// </summary>
        public int TileMaxSlopeCm(int tx, int tz)
        {
            if (tx < 0 || tz < 0 || tx >= Cols || tz >= Rows) return 0;
            int stride = Cols + 1;
            int row0 = tz * stride + tx;
            int row1 = row0 + stride;
            int h00 = CornerCm[row0];
            int h10 = CornerCm[row0 + 1];
            int h01 = CornerCm[row1];
            int h11 = CornerCm[row1 + 1];
            int dN = Math.Abs(h10 - h00);
            int dS = Math.Abs(h11 - h01);
            int dW = Math.Abs(h01 - h00);
            int dE = Math.Abs(h11 - h10);
            return Math.Max(Math.Max(dN, dS), Math.Max(dW, dE));
        }

        /// <summary>True iff tile <c>(tx, tz)</c> is in bounds and exceeds <see cref="IslandTerrain.CliffSlopeCm"/> (140 cm, 35°).</summary>
        public bool IsCliff(int tx, int tz) => TileMaxSlopeCm(tx, tz) > IslandTerrain.CliffSlopeCm;

        /// <summary>
        /// Deterministic integer building-pad height in centimetres: mean of the corner heights over
        /// the footprint's <c>(w + 1) × (h + 1)</c> corners (clamped to the map), rounded half away
        /// from zero to whole cm, then clamped to <c>[-100, +100]</c> cm (±1 m).
        /// </summary>
        public int BuildingPadCm(int tx, int tz, int w, int h)
        {
            if (Cols <= 0 || Rows <= 0 || w <= 0 || h <= 0) return 0;
            int cx0 = Math.Clamp(tx, 0, Cols);
            int cx1 = (int)Math.Clamp((long)tx + w, 0L, Cols);
            int cz0 = Math.Clamp(tz, 0, Rows);
            int cz1 = (int)Math.Clamp((long)tz + h, 0L, Rows);
            int stride = Cols + 1;
            long sum = 0;
            long count = (long)(cx1 - cx0 + 1) * (cz1 - cz0 + 1);
            for (int cz = cz0; cz <= cz1; cz++)
            {
                int row = cz * stride;
                for (int cx = cx0; cx <= cx1; cx++)
                    sum += CornerCm[row + cx];
            }
            long mean = DivRH(sum, count);
            return (int)Math.Clamp(mean, -MaxBuildingPadCm, MaxBuildingPadCm);
        }

        /// <inheritdoc cref="BuildingPadCm(int, int, int, int)"/>
        public int BuildingPadCm(TileRect footprint) => BuildingPadCm(footprint.X, footprint.Y, footprint.W, footprint.H);

        internal bool HasAnyNonZero()
        {
            for (int i = 0; i < CornerCm.Length; i++)
                if (CornerCm[i] != 0) return true;
            return false;
        }

        internal void AddTo(ref Fnv64 h)
        {
            if (!HasAnyNonZero()) return;
            h.Add(CornerCols);
            h.Add(CornerRows);
            for (int i = 0; i < CornerCm.Length; i++)
            {
                h.Add((byte)CornerCm[i]);
                h.Add((byte)(CornerCm[i] >> 8));
            }
        }

        private bool TryGradientNumerators(float x, float z, out long gxNum, out long gzNum)
        {
            if (Cols <= 0 || Rows <= 0 || !IsFinite(x) || !IsFinite(z))
            {
                gxNum = 0;
                gzNum = 0;
                return false;
            }
            int xCm = WorldMetresToClampedCm(x, Cols);
            int zCm = WorldMetresToClampedCm(z, Rows);
            ResolveTileAndOffsetCm(xCm, zCm, out int tx, out int tz, out int u, out int v);
            int stride = Cols + 1;
            int row0 = tz * stride + tx;
            int row1 = row0 + stride;
            long h00 = CornerCm[row0];
            long h10 = CornerCm[row0 + 1];
            long h01 = CornerCm[row1];
            long h11 = CornerCm[row1 + 1];
            gxNum = (h10 - h00) * (TileSizeCm - v) + (h11 - h01) * v;
            gzNum = (h01 - h00) * (TileSizeCm - u) + (h11 - h10) * u;
            return true;
        }

        private void ResolveTileAndOffsetCm(int xCm, int zCm, out int tx, out int tz, out int u, out int v)
        {
            int maxXCm = Cols * TileSizeCm;
            int maxZCm = Rows * TileSizeCm;
            int cx = Math.Clamp(xCm, 0, maxXCm);
            int cz = Math.Clamp(zCm, 0, maxZCm);
            if (cx == maxXCm) { tx = Cols - 1; u = TileSizeCm; }
            else { tx = cx / TileSizeCm; u = cx - tx * TileSizeCm; }
            if (cz == maxZCm) { tz = Rows - 1; v = TileSizeCm; }
            else { tz = cz / TileSizeCm; v = cz - tz * TileSizeCm; }
        }

        private static int WorldMetresToClampedCm(float metres, int tiles)
        {
            if (metres <= 0f) return 0;
            int maxCm = tiles * TileSizeCm;
            float maxM = tiles * SimConstants.TileSize;
            if (metres >= maxM) return maxCm;
            int cm = (int)MathF.Round(metres * 100f, MidpointRounding.AwayFromZero);
            return cm > maxCm ? maxCm : cm;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
