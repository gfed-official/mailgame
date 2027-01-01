using System;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Playable corner heightfield, integer bilinear sampling (amended ADR-0026 §2), slope/normal/cliff
    /// (ADR-0026 §4) and building-pad queries on <see cref="WorldMap"/> and <see cref="PlayableRelief"/>.
    /// </summary>
    public class WorldMapHeightTests
    {
        private static ContentDb Db => TestContent.Db;

        private static WorldMap MakeSyntheticMap(int cols, int rows)
        {
            var tiles = new TileType[cols * rows];
            for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Grass;
            return new WorldMap
            {
                Id = $"synth_h_{cols}x{rows}",
                Name = $"Synth Height {cols}x{rows}",
                Cols = cols,
                Rows = rows,
                Tiles = tiles,
                TileDistrict = new byte[cols * rows],
                Bare = true,
            };
        }

        [Fact]
        public void SetCornerHeightsCm_ValidatesLengthCopiesDefensively_AndCollapsesAllZerosToNull()
        {
            var map = MakeSyntheticMap(3, 2);
            Assert.Equal(4, map.CornerCols);
            Assert.Equal(3, map.CornerRows);
            Assert.Null(map.CornerCm);
            Assert.Null(map.Relief);

            Assert.Throws<ArgumentNullException>(() => map.SetCornerHeightsCm(null!));
            Assert.Throws<ArgumentException>(() => map.SetCornerHeightsCm(Array.Empty<short>()));
            Assert.Throws<ArgumentException>(() => map.SetCornerHeightsCm(new short[11]));
            Assert.Throws<ArgumentException>(() => map.SetCornerHeightsCm(new short[13]));

            // All-zero input keeps flat representation (null).
            var zeros = new short[12];
            map.SetCornerHeightsCm(zeros);
            Assert.Null(map.CornerCm);
            Assert.Null(map.Relief);

            // Non-zero input is copied defensively so mutating caller array has no effect.
            var corners = new short[12];
            corners[0] = 120;
            corners[11] = -85;
            map.SetCornerHeightsCm(corners);
            Assert.NotNull(map.CornerCm);
            Assert.NotNull(map.Relief);
            corners[0] = 999;
            corners[11] = 999;
            Assert.Equal((short)120, map.CornerHeightCm(0, 0));
            Assert.Equal((short)-85, map.CornerHeightCm(3, 2));

            // Setting all zeros again clears relief back to flat (null).
            map.SetCornerHeightsCm(new short[12]);
            Assert.Null(map.CornerCm);
            Assert.Equal(0, map.HeightCmAt(0f, 0f));
            Assert.Equal(0f, map.HeightAt(0f, 0f));
        }

        [Fact]
        public void BilinearSampling_MatchesCornersEdgesInterior_NegativeAndSingleRoundingHalfCases()
        {
            // Single 1x1 tile, corners (h00, h10, h01, h11).
            var map = MakeSyntheticMap(1, 1);

            // 1. Exact single-rounding vs two-step rounding discriminator:
            //    h00=0, h10=1, h01=0, h11=0 at tile centre (1, 1) -> exact 0.25 cm -> rounds to 0 (two-step would give 1).
            map.SetCornerHeightsCm(new short[] { 0, 1, 0, 0 });
            Assert.Equal(0, map.HeightCmAt(1f, 1f));
            Assert.Equal(0f, map.HeightAt(1f, 1f));
            // Same with negative sign: exact -0.25 cm -> 0.
            map.SetCornerHeightsCm(new short[] { 0, -1, 0, 0 });
            Assert.Equal(0, map.HeightCmAt(1f, 1f));
            Assert.Equal(0f, map.HeightAt(1f, 1f));

            // 2. Exact x.5 cm half cases round away from zero for both positive and negative signs.
            //    0.5 -> 1, -0.5 -> -1
            map.SetCornerHeightsCm(new short[] { 0, 1, 0, 1 });
            Assert.Equal(1, map.HeightCmAt(1f, 1f));
            Assert.Equal(0.01f, map.HeightAt(1f, 1f));
            map.SetCornerHeightsCm(new short[] { 0, -1, 0, -1 });
            Assert.Equal(-1, map.HeightCmAt(1f, 1f));
            Assert.Equal(-0.01f, map.HeightAt(1f, 1f));

            //    1.5 -> 2, -1.5 -> -2
            map.SetCornerHeightsCm(new short[] { 1, 2, 1, 2 });
            Assert.Equal(2, map.HeightCmAt(1f, 1f));
            map.SetCornerHeightsCm(new short[] { -1, -2, -1, -2 });
            Assert.Equal(-2, map.HeightCmAt(1f, 1f));

            //    Non-midpoint exact half: h00=10, h10=14, h01=10, h11=14 at u=25 cm (x=0.25f) -> 10.5 -> 11 cm.
            map.SetCornerHeightsCm(new short[] { 10, 14, 10, 14 });
            Assert.Equal(11, map.HeightCmAt(0.25f, 0f));
            Assert.Equal(11, map.HeightCmAt(0.25f, 1.37f));
            map.SetCornerHeightsCm(new short[] { -10, -14, -10, -14 });
            Assert.Equal(-11, map.HeightCmAt(0.25f, 0f));
            Assert.Equal(-11, map.HeightCmAt(0.25f, 1.37f));

            //    Mixed-sign interior exact half: (1 + 3 + 0 + 2) / 4 = 1.5 -> 2; negated -> -2.
            map.SetCornerHeightsCm(new short[] { 1, 3, 0, 2 });
            Assert.Equal(2, map.HeightCmAt(1f, 1f));
            map.SetCornerHeightsCm(new short[] { -1, -3, 0, -2 });
            Assert.Equal(-2, map.HeightCmAt(1f, 1f));

            // 3. Mixed-sign saddle tile: h00=-100, h10=100, h01=100, h11=-100.
            map.SetCornerHeightsCm(new short[] { -100, 100, 100, -100 });
            Assert.Equal(-100, map.HeightCmAt(0f, 0f));
            Assert.Equal(100, map.HeightCmAt(2f, 0f));
            Assert.Equal(100, map.HeightCmAt(0f, 2f));
            Assert.Equal(-100, map.HeightCmAt(2f, 2f));
            // Edges are linear: midpoints all 0.
            Assert.Equal(0, map.HeightCmAt(1f, 0f));
            Assert.Equal(0, map.HeightCmAt(1f, 2f));
            Assert.Equal(0, map.HeightCmAt(0f, 1f));
            Assert.Equal(0, map.HeightCmAt(2f, 1f));
            Assert.Equal(0, map.HeightCmAt(1f, 1f));
            // Quarter points: (-100*22500 + 100*7500 + 100*7500 - 100*2500) / 40000 = -25 cm.
            Assert.Equal(-25, map.HeightCmAt(0.5f, 0.5f));
            Assert.Equal(-0.25f, map.HeightAt(0.5f, 0.5f));
            Assert.Equal(25, map.HeightCmAt(1.5f, 0.5f));
            Assert.Equal(25, map.HeightCmAt(0.5f, 1.5f));
            Assert.Equal(-25, map.HeightCmAt(1.5f, 1.5f));

            // 4. Extreme short values do not overflow long bilinear numerator.
            map.SetCornerHeightsCm(new short[] { short.MinValue, short.MaxValue, short.MaxValue, short.MinValue });
            // (-32768 + 32767 + 32767 - 32768) / 4 = -2 / 4 = -0.5 -> -1 cm.
            Assert.Equal(-1, map.HeightCmAt(1f, 1f));
            map.SetCornerHeightsCm(new short[] { short.MaxValue, short.MaxValue, short.MaxValue, short.MaxValue });
            Assert.Equal(short.MaxValue, map.HeightCmAt(1.23f, 0.77f));
            map.SetCornerHeightsCm(new short[] { short.MinValue, short.MinValue, short.MinValue, short.MinValue });
            Assert.Equal(short.MinValue, map.HeightCmAt(1.23f, 0.77f));
        }

        [Fact]
        public void GoldenVectors_ComputedByHand_MatchHeightCmAtAndHeightAt()
        {
            // 3x2 tiles -> 4x3 corners, row-major (cz * 4 + cx):
            // cz=0 (z=0m):   0,  40, 120,  80
            // cz=1 (z=2m): -20,  60, 200, -40
            // cz=2 (z=4m): -80, -10,  50, -90
            var map = MakeSyntheticMap(3, 2);
            map.SetCornerHeightsCm(new short[]
            {
                  0,  40, 120,  80,
                -20,  60, 200, -40,
                -80, -10,  50, -90,
            });

            // Hand-calculated golden samples (world x, world z, expected height in cm).
            (float X, float Z, int ExpectedCm)[] vectors =
            {
                // Exact corners
                (0f, 0f, 0),
                (2f, 0f, 40),
                (4f, 0f, 120),
                (6f, 0f, 80),
                (0f, 2f, -20),
                (2f, 2f, 60),
                (4f, 2f, 200),
                (6f, 2f, -40),
                (0f, 4f, -80),
                (2f, 4f, -10),
                (4f, 4f, 50),
                (6f, 4f, -90),

                // Tile (0,0): h00=0, h10=40, h01=-20, h11=60
                // (1,1) => (0+40-20+60)/4 = 20
                (1f, 1f, 20),
                // (0.5, 1.5) => u=50,v=150: (0*7500 + 40*2500 - 20*22500 + 60*7500)/40000 = 100000/40000 = 2.5 -> 3
                (0.5f, 1.5f, 3),
                // North edge (0.5, 0) => 0*0.75 + 40*0.25 = 10
                (0.5f, 0f, 10),
                // West edge (0, 1.25) => 0*(75/200) + (-20)*(125/200) = -12.5 -> -13
                (0f, 1.25f, -13),

                // Tile (1,0): h00=40, h10=120, h01=60, h11=200
                // (2.37, 0.83) => u=37,v=83,su=163,sv=117:
                //   40*19071 + 120*4329 + 60*13529 + 200*3071 = 762840+519480+811740+614200 = 2708260 / 40000 = 67.7065 -> 68
                (2.37f, 0.83f, 68),

                // Tile (1,1): h00=60, h10=200, h01=-10, h11=50
                // (3.13, 3.71) => u=113,v=171,su=87,sv=29:
                //   60*2523 + 200*3277 - 10*14877 + 50*19323 = 151380+655400-148770+966150 = 1624160 / 40000 = 40.604 -> 41
                (3.13f, 3.71f, 41),

                // Tile (2,1): h00=200, h10=-40, h01=50, h11=-90
                // (5, 3) => (200-40+50-90)/4 = 30
                (5f, 3f, 30),
                // Far east edge (6, 2.5) => tx=2,u=200,tz=1,v=50: (-40*30000 - 90*10000)/40000 = -2100000/40000 = -52.5 -> -53
                (6f, 2.5f, -53),
                // Far south edge (4.75, 4) => tx=2,u=75,tz=1,v=200: (50*25000 - 90*15000)/40000 = -100000/40000 = -2.5 -> -3
                (4.75f, 4f, -3),
            };

            foreach (var (x, z, expectedCm) in vectors)
            {
                Assert.Equal(expectedCm, map.HeightCmAt(x, z));
                Assert.Equal(expectedCm / 100f, map.HeightAt(x, z));
            }
        }

        [Fact]
        public void ClampingOutsideMap_FarEdgeRule_AndNonFiniteInputs()
        {
            var map = MakeSyntheticMap(2, 2);
            map.SetCornerHeightsCm(new short[]
            {
                 10,  20,  30,
                 40,  50,  60,
                 70,  80,  90,
            });

            // CornerHeightCm clamps out-of-range corner indices to the map edges.
            Assert.Equal((short)10, map.CornerHeightCm(-10, -5));
            Assert.Equal((short)30, map.CornerHeightCm(99, -1));
            Assert.Equal((short)70, map.CornerHeightCm(-1, 99));
            Assert.Equal((short)90, map.CornerHeightCm(2, 2));
            Assert.Equal((short)90, map.CornerHeightCm(50, 50));

            // World coordinates outside [0, WidthM] x [0, DepthM] clamp to the map edges/corners.
            Assert.Equal(10, map.HeightCmAt(-5f, -5f));
            Assert.Equal(10, map.HeightCmAt(-1e20f, -1e20f));
            Assert.Equal(30, map.HeightCmAt(100f, -10f));
            Assert.Equal(70, map.HeightCmAt(-10f, 100f));
            Assert.Equal(90, map.HeightCmAt(4f, 4f));
            Assert.Equal(90, map.HeightCmAt(100f, 100f));
            Assert.Equal(90, map.HeightCmAt(1e20f, 1e20f));

            // Clamped along one axis still interpolates along the other axis.
            Assert.Equal(map.HeightCmAt(0f, 1f), map.HeightCmAt(-25f, 1f));
            Assert.Equal(map.HeightCmAt(4f, 3f), map.HeightCmAt(25f, 3f));
            Assert.Equal(map.HeightCmAt(1f, 0f), map.HeightCmAt(1f, -25f));
            Assert.Equal(map.HeightCmAt(3f, 4f), map.HeightCmAt(3f, 25f));

            // NaN and Infinity return flat answers (0 / 0f / (0,1,0)).
            float[] bad = { float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            foreach (float b in bad)
            {
                Assert.Equal(0, map.HeightCmAt(b, 1f));
                Assert.Equal(0, map.HeightCmAt(1f, b));
                Assert.Equal(0, map.HeightCmAt(b, b));
                Assert.Equal(0f, map.HeightAt(b, 1f));
                Assert.Equal(0f, map.HeightAt(1f, b));
                Assert.Equal(0f, map.SlopeAt(b, 1f));
                Assert.Equal(0f, map.SlopeAt(1f, b));
                Assert.Equal((0f, 1f, 0f), map.NormalAt(b, 1f));
                Assert.Equal((0f, 1f, 0f), map.NormalAt(1f, b));
            }
        }

        [Fact]
        public void Symmetry_MirroringCornersMirrorsSamples_AndSignNegationNegatesHeights()
        {
            const int cols = 4, rows = 3;
            int stride = cols + 1;
            var orig = new short[stride * (rows + 1)];
            var mirrorX = new short[orig.Length];
            var mirrorZ = new short[orig.Length];
            var negated = new short[orig.Length];

            var rng = new Random(2026);
            for (int cz = 0; cz <= rows; cz++)
            {
                for (int cx = 0; cx <= cols; cx++)
                {
                    short h = (short)rng.Next(-350, 351);
                    orig[cz * stride + cx] = h;
                    mirrorX[cz * stride + (cols - cx)] = h;
                    mirrorZ[(rows - cz) * stride + cx] = h;
                    negated[cz * stride + cx] = (short)(-h);
                }
            }

            var mapOrig = MakeSyntheticMap(cols, rows);
            var mapMirrorX = MakeSyntheticMap(cols, rows);
            var mapMirrorZ = MakeSyntheticMap(cols, rows);
            var mapNeg = MakeSyntheticMap(cols, rows);
            mapOrig.SetCornerHeightsCm(orig);
            mapMirrorX.SetCornerHeightsCm(mirrorX);
            mapMirrorZ.SetCornerHeightsCm(mirrorZ);
            mapNeg.SetCornerHeightsCm(negated);

            int maxXCm = cols * PlayableRelief.TileSizeCm;
            int maxZCm = rows * PlayableRelief.TileSizeCm;

            // Sample across grid points, tile boundaries, far edges, and interior points (step 25 cm + prime offsets).
            int[] xs = { 0, 17, 50, 100, 199, 200, 237, 400, 523, 600, 750, 799, maxXCm };
            int[] zs = { 0, 29, 100, 199, 200, 311, 400, 487, 599, maxZCm };

            foreach (int xCm in xs)
            {
                foreach (int zCm in zs)
                {
                    float x = xCm / 100f;
                    float z = zCm / 100f;
                    float mx = (maxXCm - xCm) / 100f;
                    float mz = (maxZCm - zCm) / 100f;

                    int hOrig = mapOrig.HeightCmAt(x, z);
                    Assert.Equal(hOrig, mapMirrorX.HeightCmAt(mx, z));
                    Assert.Equal(hOrig, mapMirrorZ.HeightCmAt(x, mz));
                    Assert.Equal(-hOrig, mapNeg.HeightCmAt(x, z));

                    Assert.Equal(BitConverter.SingleToInt32Bits(mapOrig.HeightAt(x, z)),
                                 BitConverter.SingleToInt32Bits(mapMirrorX.HeightAt(mx, z)));
                    Assert.Equal(BitConverter.SingleToInt32Bits(mapOrig.HeightAt(x, z)),
                                 BitConverter.SingleToInt32Bits(mapMirrorZ.HeightAt(x, mz)));

                    // Strictly interior to tiles: slope and reflected normal match too.
                    if (xCm % PlayableRelief.TileSizeCm != 0 && zCm % PlayableRelief.TileSizeCm != 0)
                    {
                        Assert.Equal(mapOrig.SlopeAt(x, z), mapMirrorX.SlopeAt(mx, z), 5);
                        Assert.Equal(mapOrig.SlopeAt(x, z), mapMirrorZ.SlopeAt(x, mz), 5);
                        var n = mapOrig.NormalAt(x, z);
                        var nx = mapMirrorX.NormalAt(mx, z);
                        var nz = mapMirrorZ.NormalAt(x, mz);
                        Assert.Equal(-n.X, nx.X, 5);
                        Assert.Equal(n.Y, nx.Y, 5);
                        Assert.Equal(n.Z, nx.Z, 5);
                        Assert.Equal(n.X, nz.X, 5);
                        Assert.Equal(n.Y, nz.Y, 5);
                        Assert.Equal(-n.Z, nz.Z, 5);
                    }
                }
            }
        }

        [Fact]
        public void Determinism_IdenticalInputsAndRegeneratedMapsProduceBitIdenticalResults()
        {
            var a = WorldGenerator.Generate(Db, 17);
            var b = WorldGenerator.Generate(Db, 17);
            Assert.Equal(a.MapHash, b.MapHash);

            int len = a.CornerCols * a.CornerRows;
            var corners = new short[len];
            for (int i = 0; i < len; i++)
                corners[i] = (short)((i * 73 % 301) - 150);

            a.SetCornerHeightsCm(corners);
            b.SetCornerHeightsCm(corners);
            Assert.Equal(a.MapHash, b.MapHash);
            Assert.Equal(a.LandHash, b.LandHash);
            Assert.Equal(a.SceneryKey, b.SceneryKey);

            for (int i = 0; i < 64; i++)
            {
                float x = (i * 13.37f) % a.WidthM;
                float z = (i * 9.71f) % a.DepthM;
                Assert.Equal(BitConverter.SingleToInt32Bits(a.HeightAt(x, z)), BitConverter.SingleToInt32Bits(b.HeightAt(x, z)));
                Assert.Equal(BitConverter.SingleToInt32Bits(a.SlopeAt(x, z)), BitConverter.SingleToInt32Bits(b.SlopeAt(x, z)));
                var na = a.NormalAt(x, z);
                var nb = b.NormalAt(x, z);
                Assert.Equal(BitConverter.SingleToInt32Bits(na.X), BitConverter.SingleToInt32Bits(nb.X));
                Assert.Equal(BitConverter.SingleToInt32Bits(na.Y), BitConverter.SingleToInt32Bits(nb.Y));
                Assert.Equal(BitConverter.SingleToInt32Bits(na.Z), BitConverter.SingleToInt32Bits(nb.Z));
            }
        }

        [Fact]
        public void SlopeAtAndNormalAt_MatchAnalyticGradientOnPlanarRampsAndSaddle()
        {
            // Flat map returns 0 and (0, 1, 0).
            var flat = MakeSyntheticMap(2, 2);
            Assert.Equal(0f, flat.SlopeAt(1.3f, 2.7f));
            Assert.Equal((0f, 1f, 0f), flat.NormalAt(1.3f, 2.7f));

            // 1. Planar ramp rising +100 cm per 2 m tile along +X (gx = 0.5, gz = 0).
            var rampX = MakeSyntheticMap(2, 2);
            rampX.SetCornerHeightsCm(new short[]
            {
                0, 100, 200,
                0, 100, 200,
                0, 100, 200,
            });
            float invLenX = 1f / MathF.Sqrt(0.5f * 0.5f + 1f);
            foreach (var (x, z) in new[] { (0.5f, 0.5f), (1f, 1f), (2.75f, 3.25f), (4f, 4f) })
            {
                Assert.Equal(0.5f, rampX.SlopeAt(x, z), 5);
                var n = rampX.NormalAt(x, z);
                Assert.Equal(-0.5f * invLenX, n.X, 5);
                Assert.Equal(invLenX, n.Y, 5);
                Assert.Equal(0f, n.Z, 5);
                Assert.Equal(1f, n.X * n.X + n.Y * n.Y + n.Z * n.Z, 5);
            }

            // 2. Planar ramp descending -200 cm per 2 m tile along +Z (gx = 0, gz = -1).
            var rampZ = MakeSyntheticMap(1, 2);
            rampZ.SetCornerHeightsCm(new short[]
            {
                 200,  200,
                   0,    0,
                -200, -200,
            });
            float invSqrt2 = 1f / MathF.Sqrt(2f);
            Assert.Equal(1f, rampZ.SlopeAt(1f, 2.5f), 5);
            var nz = rampZ.NormalAt(1f, 2.5f);
            Assert.Equal(0f, nz.X, 5);
            Assert.Equal(invSqrt2, nz.Y, 5);
            Assert.Equal(invSqrt2, nz.Z, 5);

            // 3. Combined 2D planar ramp: +60 cm/tile in X (gx = 0.3) and +80 cm/tile in Z (gz = 0.4) -> slope = 0.5 (3-4-5).
            var ramp2D = MakeSyntheticMap(2, 2);
            ramp2D.SetCornerHeightsCm(new short[]
            {
                  0,  60, 120,
                 80, 140, 200,
                160, 220, 280,
            });
            float invLen2D = 1f / MathF.Sqrt(0.3f * 0.3f + 1f + 0.4f * 0.4f);
            Assert.Equal(0.5f, ramp2D.SlopeAt(1.4f, 2.6f), 5);
            var n2d = ramp2D.NormalAt(1.4f, 2.6f);
            Assert.Equal(-0.3f * invLen2D, n2d.X, 5);
            Assert.Equal(invLen2D, n2d.Y, 5);
            Assert.Equal(-0.4f * invLen2D, n2d.Z, 5);
            Assert.Equal(1f, n2d.X * n2d.X + n2d.Y * n2d.Y + n2d.Z * n2d.Z, 5);

            // 4. Non-planar twisted tile: h00=0, h10=0, h01=0, h11=200 => gx = v/200, gz = u/200.
            var twist = MakeSyntheticMap(1, 1);
            twist.SetCornerHeightsCm(new short[] { 0, 0, 0, 200 });
            // At (0, 0): gx = 0, gz = 0 -> flat normal.
            Assert.Equal(0f, twist.SlopeAt(0f, 0f));
            Assert.Equal((0f, 1f, 0f), twist.NormalAt(0f, 0f));
            // At (1, 1): u=100, v=100 => gx = 0.5, gz = 0.5 => slope = sqrt(0.5).
            Assert.Equal(MathF.Sqrt(0.5f), twist.SlopeAt(1f, 1f), 5);
            var nt = twist.NormalAt(1f, 1f);
            float invT = 1f / MathF.Sqrt(1.5f);
            Assert.Equal(-0.5f * invT, nt.X, 5);
            Assert.Equal(invT, nt.Y, 5);
            Assert.Equal(-0.5f * invT, nt.Z, 5);
        }

        [Fact]
        public void TileMaxSlopeCmAndIsCliff_EnforceExact140Vs141BoundaryAndBounds()
        {
            Assert.Equal(140, IslandTerrain.CliffSlopeCm);

            var map = MakeSyntheticMap(1, 1);
            // Flat map
            Assert.Equal(0, map.TileMaxSlopeCm(0, 0));
            Assert.False(map.IsCliff(0, 0));

            // Boundary on each of the 4 edges independently: 140 cm is NOT a cliff, 141 cm IS a cliff.
            // North edge (h00 -> h10)
            map.SetCornerHeightsCm(new short[] { 0, 140, 0, 140 });
            Assert.Equal(140, map.TileMaxSlopeCm(0, 0));
            Assert.False(map.IsCliff(0, 0));
            map.SetCornerHeightsCm(new short[] { 0, 141, 0, 140 });
            Assert.Equal(141, map.TileMaxSlopeCm(0, 0));
            Assert.True(map.IsCliff(0, 0));

            // South edge (h01 -> h11) with negative heights: -70 to +70 = 140 (not cliff); -70 to +71 = 141 (cliff).
            map.SetCornerHeightsCm(new short[] { 0, 0, -70, 70 });
            Assert.Equal(140, map.TileMaxSlopeCm(0, 0));
            Assert.False(map.IsCliff(0, 0));
            map.SetCornerHeightsCm(new short[] { 0, 0, -70, 71 });
            Assert.Equal(141, map.TileMaxSlopeCm(0, 0));
            Assert.True(map.IsCliff(0, 0));

            // West edge (h00 -> h01)
            map.SetCornerHeightsCm(new short[] { -100, -100, 40, -100 });
            Assert.Equal(140, map.TileMaxSlopeCm(0, 0));
            Assert.False(map.IsCliff(0, 0));
            map.SetCornerHeightsCm(new short[] { -100, -100, 41, -100 });
            Assert.Equal(141, map.TileMaxSlopeCm(0, 0));
            Assert.True(map.IsCliff(0, 0));

            // East edge (h10 -> h11)
            map.SetCornerHeightsCm(new short[] { 0, 50, 0, -90 });
            Assert.Equal(140, map.TileMaxSlopeCm(0, 0));
            Assert.False(map.IsCliff(0, 0));
            map.SetCornerHeightsCm(new short[] { 0, 50, 0, -91 });
            Assert.Equal(141, map.TileMaxSlopeCm(0, 0));
            Assert.True(map.IsCliff(0, 0));

            // Diagonal difference > 140 while all four 2 m edges are 100 cm: TileMaxSlopeCm uses the four edges.
            map.SetCornerHeightsCm(new short[] { 0, 100, 100, 200 });
            Assert.Equal(100, map.TileMaxSlopeCm(0, 0));
            Assert.False(map.IsCliff(0, 0));

            // Out-of-bounds tiles always return 0 / false.
            map.SetCornerHeightsCm(new short[] { 0, 500, 0, 500 });
            Assert.True(map.IsCliff(0, 0));
            foreach (var (tx, tz) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1), (-99, 99) })
            {
                Assert.Equal(0, map.TileMaxSlopeCm(tx, tz));
                Assert.False(map.IsCliff(tx, tz));
            }
        }

        [Fact]
        public void BuildingPadCm_ComputesRoundedMeanClampedToPlusMinus100CmAndMapBounds()
        {
            var map = MakeSyntheticMap(3, 3);
            // Flat map => 0.
            Assert.Equal(0, map.BuildingPadCm(new TileRect(0, 0, 2, 2)));
            Assert.Equal(0, map.BuildingPadCm(0, 0, 2, 2));

            // 4x4 corners:
            // cz=0:   0,   1,  10, 300
            // cz=1:   1,   0,  10, 300
            // cz=2: -10, -20, -30, -300
            // cz=3: -10, -20, -30, -300
            map.SetCornerHeightsCm(new short[]
            {
                  0,   1,  10,  300,
                  1,   0,  10,  300,
                -10, -20, -30, -300,
                -10, -20, -30, -300,
            });

            // 1x1 at (0,0): corners (0, 1, 1, 0) -> sum=2, count=4 -> 0.5 -> rounds away from zero to +1 cm.
            Assert.Equal(1, map.BuildingPadCm(new TileRect(0, 0, 1, 1)));
            Assert.Equal(1, map.BuildingPadCm(0, 0, 1, 1));

            // 2x2 at (0,0) (9 corners, odd denominator):
            // corners: (0,1,10), (1,0,10), (-10,-20,-30) -> sum = 22 - 60 = -38, count = 9 -> -38/9 = -4.222 -> -4 cm.
            Assert.Equal(-4, map.BuildingPadCm(new TileRect(0, 0, 2, 2)));

            // Clamped to +100 cm: 1x1 at (2,0) has corners (10, 300, 10, 300) -> mean 155 -> clamped to +100.
            Assert.Equal(100, map.BuildingPadCm(new TileRect(2, 0, 1, 1)));

            // Clamped to -100 cm: 1x1 at (2,2) has corners (-30, -300, -30, -300) -> mean -165 -> clamped to -100.
            Assert.Equal(-100, map.BuildingPadCm(new TileRect(2, 2, 1, 1)));

            // Exact negative half rounding on 1x1:
            var small = MakeSyntheticMap(2, 2);
            small.SetCornerHeightsCm(new short[]
            {
                -1, -2, -5,
                -1, -2, -5,
                 0,  0,  0,
            });
            // (0,0) 1x1: (-1 - 2 - 1 - 2) / 4 = -6/4 = -1.5 -> -2 cm.
            Assert.Equal(-2, small.BuildingPadCm(new TileRect(0, 0, 1, 1)));
            // 2x2 odd-denominator rounding: sum = (-1-2-5)+(-1-2-5)+(0+0+0) = -16, count=9 -> -16/9 = -1.777 -> -2.
            Assert.Equal(-2, small.BuildingPadCm(new TileRect(0, 0, 2, 2)));
            // Odd denominator 4/9 vs 5/9 boundary:
            small.SetCornerHeightsCm(new short[] { 4, 0, 0, 0, 0, 0, 0, 0, 0 });
            Assert.Equal(0, small.BuildingPadCm(new TileRect(0, 0, 2, 2)));
            small.SetCornerHeightsCm(new short[] { 5, 0, 0, 0, 0, 0, 0, 0, 0 });
            Assert.Equal(1, small.BuildingPadCm(new TileRect(0, 0, 2, 2)));
            small.SetCornerHeightsCm(new short[] { -4, 0, 0, 0, 0, 0, 0, 0, 0 });
            Assert.Equal(0, small.BuildingPadCm(new TileRect(0, 0, 2, 2)));
            small.SetCornerHeightsCm(new short[] { -5, 0, 0, 0, 0, 0, 0, 0, 0 });
            Assert.Equal(-1, small.BuildingPadCm(new TileRect(0, 0, 2, 2)));

            // Footprint partially extending past west/north edge clamps to [0..Cols] x [0..Rows].
            // (-1, -1, 2, 2) clamps to corner range cx in [0, 1], cz in [0, 1] -> same corners as (0, 0, 1, 1).
            small.SetCornerHeightsCm(new short[]
            {
                20, 40, 80,
                60, 80, 80,
                80, 80, 80,
            });
            Assert.Equal(50, small.BuildingPadCm(new TileRect(-1, -1, 2, 2)));
            Assert.Equal(small.BuildingPadCm(new TileRect(0, 0, 1, 1)), small.BuildingPadCm(new TileRect(-1, -1, 2, 2)));

            // Footprint extending past east/south edge clamps to [Cols, Rows] corner.
            Assert.Equal(80, small.BuildingPadCm(new TileRect(5, 5, 2, 2)));

            // Degenerate zero/negative dimensions return 0.
            Assert.Equal(0, small.BuildingPadCm(new TileRect(0, 0, 0, 2)));
            Assert.Equal(0, small.BuildingPadCm(new TileRect(0, 0, 2, -1)));
        }

        [Fact]
        public void FlatFileMaps_DefaultToZeroReliefEverywhere_AndGeneratedIslandsHavePlayableRelief()
        {
            var flatMaps = new[]
            {
                WorldGenerator.Resolve(Db, "test_street", 1),
                WorldGenerator.Resolve(Db, "debug_world", 1),
            };

            foreach (var map in flatMaps)
            {
                Assert.Null(map.CornerCm);
                Assert.Null(map.Relief);
                Assert.Equal(map.Cols + 1, map.CornerCols);
                Assert.Equal(map.Rows + 1, map.CornerRows);

                // Sample corners, tile interiors, south water rows, far edges, and out of bounds.
                int stepX = Math.Max(1, map.Cols / 8);
                int stepZ = Math.Max(1, map.Rows / 8);
                for (int tz = 0; tz <= map.Rows; tz += stepZ)
                {
                    for (int tx = 0; tx <= map.Cols; tx += stepX)
                    {
                        Assert.Equal((short)0, map.CornerHeightCm(tx, tz));
                        float wx = tx * SimConstants.TileSize;
                        float wz = tz * SimConstants.TileSize;
                        Assert.Equal(0f, map.HeightAt(wx, wz));
                        Assert.Equal(0, map.HeightCmAt(wx, wz));
                        Assert.Equal(0f, map.SlopeAt(wx, wz));
                        Assert.Equal((0f, 1f, 0f), map.NormalAt(wx, wz));
                        if (tx < map.Cols && tz < map.Rows)
                        {
                            Assert.Equal(0f, map.HeightAt(wx + 0.73f, wz + 1.29f));
                            Assert.Equal(0, map.TileMaxSlopeCm(tx, tz));
                            Assert.False(map.IsCliff(tx, tz));
                            Assert.Equal(0, map.BuildingPadCm(new TileRect(tx, tz, 2, 2)));
                        }
                    }
                }
                Assert.Equal(0f, map.HeightAt(map.WidthM, map.DepthM));
                Assert.Equal(0f, map.HeightAt(-5f, -5f));
                Assert.Equal(0f, map.HeightAt(map.WidthM + 10f, map.DepthM + 10f));
            }

            // V-02 Small Island and V-03 Large Island both carry playable corner relief with 0 cliffs and 0 cm water/beach.
            foreach (var (mapId, seed) in new[]
            {
                (WorldGenerator.SmallIsland, 1u), (WorldGenerator.SmallIsland, 7u), (WorldGenerator.SmallIsland, 42u),
                (LargeIslandGenerator.LargeIsland, 1u), (LargeIslandGenerator.LargeIsland, 3u), (LargeIslandGenerator.LargeIsland, 42u),
            })
            {
                var map = WorldGenerator.Resolve(Db, mapId, seed);
                Assert.NotNull(map.CornerCm);
                Assert.NotNull(map.Relief);
                Assert.Equal(map.Cols + 1, map.CornerCols);
                Assert.Equal(map.Rows + 1, map.CornerRows);
                var stats = WorldGenerator.ComputeReliefStats(map);
                Assert.Equal(0, stats.MinHeightCm);
                Assert.True(stats.MaxHeightCm >= 800);
                Assert.Equal(0, stats.CliffTiles);
                Assert.True(stats.MaxStreetStepCm <= 20);
            }
        }

        [Fact]
        public void MapHash_UnchangedWhenFlat_ChangesWhenNonZeroReliefSet_AndKeepsSceneryKeyStable()
        {
            // Confirm V-02 golden MapHashes for Small Island (seeds 1..4) and V-03 Large Island (seeds 1..2).
            ulong[] expectedSmall =
            {
                0x0d0928e6e2c4c90dUL, 0x9d8ae49bcf4cea40UL, 0xdaf780d4c47ba8b5UL, 0xa15e02a2f2df795cUL,
            };
            for (uint seed = 1; seed <= expectedSmall.Length; seed++)
                Assert.Equal(expectedSmall[seed - 1], WorldGenerator.Generate(Db, seed).MapHash);

            ulong[] expectedLarge = { 0x1e10cd01141b9725UL, 0xfd862a2a3ec74547UL };
            for (uint seed = 1; seed <= expectedLarge.Length; seed++)
                Assert.Equal(expectedLarge[seed - 1], LargeIslandGenerator.Generate(Db, seed).MapHash);

            // Setting all-zero corners on a flat map leaves MapHash, LandHash, SceneryKey untouched.
            string contentRoot = DirectoryContentSource.FindContentRoot(AppContext.BaseDirectory)!;
            var map = ContentDb.Load(new DirectoryContentSource(contentRoot)).Map("test_street");
            ulong goldenHash = map.MapHash;
            ulong goldenLandHash = map.LandHash;
            ulong goldenSceneryKey = map.SceneryKey;

            var corners = new short[map.CornerCols * map.CornerRows];
            map.SetCornerHeightsCm(corners);
            Assert.Equal(goldenHash, map.MapHash);
            Assert.Equal(goldenLandHash, map.LandHash);
            Assert.Equal(goldenSceneryKey, map.SceneryKey);
            Assert.Null(map.CornerCm);

            // Setting non-zero relief changes MapHash (and LandHash) while keeping SceneryKey unchanged.
            corners[0] = 1;
            map.SetCornerHeightsCm(corners);
            Assert.NotEqual(goldenHash, map.MapHash);
            Assert.NotEqual(goldenLandHash, map.LandHash);
            Assert.Equal(goldenSceneryKey, map.SceneryKey);
            ulong hashWithOne = map.MapHash;

            // Changing a single corner changes MapHash again.
            corners[corners.Length - 1] = -1;
            map.SetCornerHeightsCm(corners);
            Assert.NotEqual(hashWithOne, map.MapHash);
            Assert.NotEqual(goldenHash, map.MapHash);
            Assert.Equal(goldenSceneryKey, map.SceneryKey);

            // Clearing back to all zeros restores the exact golden MapHash.
            Array.Clear(corners, 0, corners.Length);
            map.SetCornerHeightsCm(corners);
            Assert.Equal(goldenHash, map.MapHash);
            Assert.Equal(goldenLandHash, map.LandHash);
            Assert.Equal(goldenSceneryKey, map.SceneryKey);
        }

        [Collection(ZeroAllocationCollection.Name)]
        public class ZeroAllocation
        {
            [Fact]
            public void QueriesOnNonFlatMap_AllocateZeroBytes()
            {
                const int cols = 16, rows = 16;
                var map = MakeSyntheticMap(cols, rows);
                var corners = new short[map.CornerCols * map.CornerRows];
                for (int cz = 0; cz < map.CornerRows; cz++)
                    for (int cx = 0; cx < map.CornerCols; cx++)
                        corners[cz * map.CornerCols + cx] = (short)(((cx * 37 + cz * 53) % 401) - 200);
                map.SetCornerHeightsCm(corners);

                // Warm up JIT and all code paths.
                float accF = 0f;
                int accI = 0;
                int cliffs = 0;
                for (int i = 0; i < 64; i++)
                {
                    float x = (i * 0.67f) % (cols * 2f);
                    float z = (i * 0.91f) % (rows * 2f);
                    int tx = i % cols;
                    int tz = (i * 3) % rows;
                    accF += map.HeightAt(x, z) + map.SlopeAt(x, z);
                    var n = map.NormalAt(x, z);
                    accF += n.X + n.Y + n.Z;
                    accI += map.HeightCmAt(x, z) + map.CornerHeightCm(tx, tz) + map.TileMaxSlopeCm(tx, tz) + map.BuildingPadCm(new TileRect(tx, tz, 2, 2));
                    if (map.IsCliff(tx, tz)) cliffs++;
                }

                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 2000; i++)
                {
                    float x = (i * 0.31f) % (cols * 2f + 1f) - 0.5f;
                    float z = (i * 0.47f) % (rows * 2f + 1f) - 0.5f;
                    int tx = i % cols;
                    int tz = (i * 7) % rows;
                    accF += map.HeightAt(x, z) + map.SlopeAt(x, z);
                    var n = map.NormalAt(x, z);
                    accF += n.X + n.Y + n.Z;
                    accI += map.HeightCmAt(x, z) + map.CornerHeightCm(tx, tz) + map.TileMaxSlopeCm(tx, tz) + map.BuildingPadCm(new TileRect(tx, tz, 2, 2));
                    if (map.IsCliff(tx, tz)) cliffs++;
                }
                long after = GC.GetAllocatedBytesForCurrentThread();

                Assert.Equal(0L, after - before);
                Assert.True(float.IsFinite(accF) && accI != int.MinValue && cliffs >= 0);
            }
        }
    }
}
