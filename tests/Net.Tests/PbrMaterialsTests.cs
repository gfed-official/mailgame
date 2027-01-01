using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PerformativeMail.Client.Meta;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Shared PBR library and terrain shader contract tests (GFX-010a):
    /// tier/renderer/ForceLow mapping, legacy "townPbrTextures" JSON persistence,
    /// live material updates and post-toggle creation, missing-texture fallback safety,
    /// and Ground shader 14-sampler / no-texture-array invariants.
    /// </summary>
    public class PbrMaterialsTests
    {
        private sealed class FakeTexture
        {
            public string Path { get; }
            public FakeTexture(string path) => Path = path;
        }

        private sealed class FakeMaterial
        {
            public bool Alive = true;
            public float PbrEnabled = -1f;
            public float? PbrHighDetail;
            public int ApplyCount;
        }

        private static string RepoRoot()
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root, "project.godot")))
                root = Path.GetDirectoryName(root)!;
            return root;
        }

        [Theory]
        // Preset, isForwardPlus, forceLow -> pbrEnabled, highDetail, triplanarRock, antiTiling
        [InlineData(GraphicsPreset.Low, true, false, false, false, false, false)]
        [InlineData(GraphicsPreset.Low, false, false, false, false, false, false)]
        [InlineData(GraphicsPreset.Low, true, true, false, false, false, false)]
        [InlineData(GraphicsPreset.Low, false, true, false, false, false, false)]
        [InlineData(GraphicsPreset.Medium, true, false, true, false, false, false)]
        [InlineData(GraphicsPreset.Medium, false, false, true, false, false, false)]
        [InlineData(GraphicsPreset.Medium, true, true, false, false, false, false)]
        [InlineData(GraphicsPreset.Medium, false, true, false, false, false, false)]
        [InlineData(GraphicsPreset.High, true, false, true, true, true, true)]
        [InlineData(GraphicsPreset.High, false, false, true, false, false, false)]
        [InlineData(GraphicsPreset.High, true, true, false, false, false, false)]
        [InlineData(GraphicsPreset.High, false, true, false, false, false, false)]
        [InlineData(GraphicsPreset.Ultra, true, false, true, true, true, true)]
        [InlineData(GraphicsPreset.Ultra, false, false, true, false, false, false)]
        [InlineData(GraphicsPreset.Ultra, true, true, false, false, false, false)]
        [InlineData(GraphicsPreset.Ultra, false, true, false, false, false, false)]
        public void TierMapping_CoversAllCanonicalPresets_Renderers_AndForceLow(
            GraphicsPreset preset,
            bool isForwardPlus,
            bool forceLow,
            bool wantPbr,
            bool wantHighDetail,
            bool wantTriplanar,
            bool wantAntiTiling)
        {
            var settings = GraphicsSettings.ForPreset(preset);
            var cfg = PbrRenderConfig.From(settings, isForwardPlus, forceLow);

            Assert.Equal(wantPbr, cfg.PbrEnabled);
            Assert.Equal(wantHighDetail, cfg.HighDetail);
            Assert.Equal(wantTriplanar, cfg.UseTriplanarRock);
            Assert.Equal(wantAntiTiling, cfg.UseAntiTiling);
            Assert.Equal(wantPbr ? 1.0f : 0.0f, cfg.PbrEnabledUniform);
            Assert.Equal(wantHighDetail ? 1.0f : 0.0f, cfg.HighDetailUniform);
        }

        [Fact]
        public void TierMapping_CustomPresetsAndDirectEffectiveGraphics_ResolveCorrectly()
        {
            // Custom: Low baseline with only PBR toggle turned on -> PBR enabled at reduced detail on both renderers.
            var customPbrOnly = GraphicsSettings.ForPreset(GraphicsPreset.Low);
            customPbrOnly.PbrTextures = true;
            Assert.Equal(GraphicsPreset.Custom, customPbrOnly.Preset);
            Assert.Equal(PbrRenderConfig.Reduced, PbrRenderConfig.From(customPbrOnly, isForwardPlus: true, forceLow: false));
            Assert.Equal(PbrRenderConfig.Reduced, PbrRenderConfig.From(customPbrOnly, isForwardPlus: false, forceLow: false));
            Assert.Equal(PbrRenderConfig.Disabled, PbrRenderConfig.From(customPbrOnly, isForwardPlus: true, forceLow: true));

            // Custom: High baseline with Glow off -> still resolves High tier (Full on Forward+, Reduced on Compatibility).
            var customHighNoGlow = GraphicsSettings.ForPreset(GraphicsPreset.High);
            customHighNoGlow.Glow = false;
            Assert.Equal(GraphicsPreset.Custom, customHighNoGlow.Preset);
            Assert.Equal(PbrRenderConfig.Full, PbrRenderConfig.From(customHighNoGlow, isForwardPlus: true, forceLow: false));
            Assert.Equal(PbrRenderConfig.Reduced, PbrRenderConfig.From(customHighNoGlow, isForwardPlus: false, forceLow: false));

            // Custom: High baseline with PBR toggle turned off -> Disabled on both renderers.
            var customHighNoPbr = GraphicsSettings.ForPreset(GraphicsPreset.High);
            customHighNoPbr.TownPbrTextures = false;
            Assert.Equal(GraphicsPreset.Custom, customHighNoPbr.Preset);
            Assert.Equal(PbrRenderConfig.Disabled, PbrRenderConfig.From(customHighNoPbr, isForwardPlus: true, forceLow: false));
            Assert.Equal(PbrRenderConfig.Disabled, PbrRenderConfig.From(customHighNoPbr, isForwardPlus: false, forceLow: false));

            // Direct EffectiveGraphics with QualityTier == Custom and toggle on -> PBR enabled, HighDetail false.
            var directCustom = new EffectiveGraphics(
                QualityTier: GraphicsPreset.Custom,
                IsForwardPlus: true,
                ForceLow: false,
                SunShadows: false,
                SkyAmbient: false,
                WaterReflections: false,
                TownPbrTextures: true,
                Ssao: false,
                Glow: false,
                Tonemap: TonemapChoice.AgX,
                Ssr: false,
                Ssil: false,
                VolumetricFog: false,
                Msaa: false);
            Assert.True(directCustom.PbrTextures);
            Assert.Equal(PbrRenderConfig.Reduced, PbrRenderConfig.From(directCustom));

            // Direct EffectiveGraphics with QualityTier == Low overrides TownPbrTextures to Disabled.
            var directLow = directCustom with { QualityTier = GraphicsPreset.Low };
            Assert.Equal(PbrRenderConfig.Disabled, PbrRenderConfig.From(directLow));
        }

        [Fact]
        public void LegacyTownPbrTexturesJsonKey_LoadsAndPersistsSeamlessly()
        {
            // Existing settings.json using "townPbrTextures": false on High preset loads cleanly and disables PBR.
            const string legacyOff = "{ \"version\": 1, \"graphics\": { \"preset\": \"High\", \"townPbrTextures\": false } }";
            var loadedOff = GameSettings.FromJson(legacyOff);
            Assert.False(loadedOff.Graphics.TownPbrTextures);
            Assert.False(loadedOff.Graphics.PbrTextures);
            Assert.Equal(GraphicsPreset.Custom, loadedOff.Graphics.Preset);
            Assert.Equal(PbrRenderConfig.Disabled, PbrRenderConfig.From(loadedOff.ResolveEffective(isForwardPlus: true, forceLow: false)));

            // Serializing keeps the exact "townPbrTextures" JSON key (never breaking older/newer files).
            string jsonOff = loadedOff.ToJson();
            Assert.Contains("\"townPbrTextures\": false", jsonOff);
            Assert.DoesNotContain("\"pbrTextures\"", jsonOff);

            // Toggling back on via PbrTextures alias persists "townPbrTextures": true and restores High preset.
            var store = new MemorySettingsStore();
            var tracker = new SettingsTracker(loadedOff, store);
            tracker.Update(s => s.Graphics.PbrTextures = true);
            Assert.Equal(GraphicsPreset.High, tracker.Settings.Graphics.Preset);
            Assert.NotNull(store.Json);
            Assert.Contains("\"townPbrTextures\": true", store.Json!);

            var reloadedOn = GameSettings.FromJson(store.Json!);
            Assert.True(reloadedOn.Graphics.TownPbrTextures);
            Assert.True(reloadedOn.Graphics.PbrTextures);
            Assert.Equal(PbrRenderConfig.Full, PbrRenderConfig.From(reloadedOn.ResolveEffective(isForwardPlus: true, forceLow: false)));
        }

        [Fact]
        public void LiveMaterialRegistry_UpdatesExistingAndNewlyCreatedMaterials_AndPrunesDead()
        {
            var registry = new PbrMaterialRegistry<FakeMaterial>(
                isAlive: m => m.Alive,
                apply: (m, cfg, supportsHighDetail) =>
                {
                    m.PbrEnabled = cfg.PbrEnabledUniform;
                    if (supportsHighDetail) m.PbrHighDetail = cfg.HighDetailUniform;
                    m.ApplyCount++;
                });

            var terrain = registry.Register(new FakeMaterial(), texturesComplete: true, supportsHighDetail: true);
            var masonry = registry.Register(new FakeMaterial(), texturesComplete: true, supportsHighDetail: false);
            Assert.Equal(2, registry.LiveCount);
            Assert.Equal(1.0f, terrain.PbrEnabled);
            Assert.Equal(1.0f, terrain.PbrHighDetail);
            Assert.Equal(1.0f, masonry.PbrEnabled);
            Assert.Null(masonry.PbrHighDetail);

            // Live toggle to Medium / Compatibility (Reduced).
            registry.Apply(PbrRenderConfig.Reduced);
            Assert.Equal(PbrRenderConfig.Reduced, registry.Current);
            Assert.Equal(1.0f, terrain.PbrEnabled);
            Assert.Equal(0.0f, terrain.PbrHighDetail);
            Assert.Equal(1.0f, masonry.PbrEnabled);
            Assert.Null(masonry.PbrHighDetail);

            // Material created AFTER toggling to Reduced receives Reduced immediately.
            var lateTerrain = registry.Register(new FakeMaterial(), texturesComplete: true, supportsHighDetail: true);
            Assert.Equal(1.0f, lateTerrain.PbrEnabled);
            Assert.Equal(0.0f, lateTerrain.PbrHighDetail);
            Assert.Equal(3, registry.LiveCount);

            // Live toggle to Low (Disabled).
            registry.Apply(PbrRenderConfig.Disabled);
            Assert.Equal(0.0f, terrain.PbrEnabled);
            Assert.Equal(0.0f, terrain.PbrHighDetail);
            Assert.Equal(0.0f, lateTerrain.PbrEnabled);
            Assert.Equal(0.0f, lateTerrain.PbrHighDetail);
            Assert.Equal(0.0f, masonry.PbrEnabled);

            // Material created AFTER toggling to Disabled receives Disabled immediately.
            var lateMasonry = registry.Register(new FakeMaterial(), texturesComplete: true, supportsHighDetail: false);
            Assert.Equal(0.0f, lateMasonry.PbrEnabled);
            Assert.Equal(4, registry.LiveCount);

            // Re-registering an existing material does not duplicate it.
            registry.Register(masonry, texturesComplete: true, supportsHighDetail: false);
            Assert.Equal(4, registry.LiveCount);

            // Dead/disposed material is pruned cleanly on next Apply without throwing.
            lateTerrain.Alive = false;
            int prevApplies = lateTerrain.ApplyCount;
            registry.Apply(PbrRenderConfig.Full);
            Assert.Equal(3, registry.LiveCount);
            Assert.Equal(prevApplies, lateTerrain.ApplyCount);
            Assert.Equal(1.0f, terrain.PbrEnabled);
            Assert.Equal(1.0f, terrain.PbrHighDetail);
            Assert.Equal(1.0f, lateMasonry.PbrEnabled);

            // Guard rails and Clear().
            Assert.Throws<ArgumentNullException>(() => registry.Register(null!));
            registry.Clear();
            Assert.Equal(0, registry.LiveCount);
        }

        [Fact]
        public void MissingTextureFallback_DegradesCleanlyWithoutCrashing_AndCachesOncePerKey()
        {
            var missingPaths = new List<string>();
            int loadCalls = 0;
            var cache = new PbrTextureCache<FakeTexture>(
                loader: path =>
                {
                    loadCalls++;
                    if (path.Contains("missing", StringComparison.Ordinal)) return null;
                    if (path.Contains("throws", StringComparison.Ordinal)) throw new IOException("corrupt texture");
                    return new FakeTexture(path);
                },
                onMissing: path => missingPaths.Add(path));

            // Complete detail set caches on first load.
            var rock1 = cache.GetOrLoadDetail("rock", "res://rock_albedo.jpg", "res://rock_detail.webp");
            var rock2 = cache.GetOrLoadDetail("rock", "res://rock_albedo.jpg", "res://rock_detail.webp");
            Assert.Same(rock1, rock2);
            Assert.True(rock1.IsComplete);
            Assert.Equal(2, loadCalls);
            Assert.Empty(missingPaths);

            // Missing detail map degrades cleanly (IsComplete == false), does not throw, and caches.
            var brokenDetail = cache.GetOrLoadDetail("broken_detail", "res://sand_albedo.jpg", "res://missing_detail.webp");
            Assert.False(brokenDetail.IsComplete);
            Assert.NotNull(brokenDetail.Albedo);
            Assert.Null(brokenDetail.Detail);
            Assert.Single(missingPaths);
            Assert.Equal("res://missing_detail.webp", missingPaths[0]);
            var brokenDetailAgain = cache.GetOrLoadDetail("broken_detail", "res://sand_albedo.jpg", "res://missing_detail.webp");
            Assert.Same(brokenDetail, brokenDetailAgain);
            Assert.Equal(4, loadCalls);

            // Loader exception and empty path degrade cleanly without throwing.
            var throwingSet = cache.GetOrLoadDetail("throwing", "res://throws_albedo.jpg", "");
            Assert.False(throwingSet.IsComplete);
            Assert.Null(throwingSet.Albedo);
            Assert.Null(throwingSet.Detail);
            Assert.Equal(3, missingPaths.Count);

            // Reusable 3-texture ORM scaffold (PRs 010b-d): complete and missing cases.
            var brick = cache.GetOrLoadOrm("brick", "res://brick_a.jpg", "res://brick_n.jpg", "res://brick_orm.jpg");
            var brickAgain = cache.GetOrLoadOrm("brick", "res://brick_a.jpg", "res://brick_n.jpg", "res://brick_orm.jpg");
            Assert.Same(brick, brickAgain);
            Assert.True(brick.IsComplete);

            var brokenOrm = cache.GetOrLoadOrm("broken_orm", "res://metal_a.jpg", "res://missing_n.jpg", "res://metal_orm.jpg");
            Assert.False(brokenOrm.IsComplete);
            Assert.NotNull(brokenOrm.Albedo);
            Assert.Null(brokenOrm.Normal);
            Assert.NotNull(brokenOrm.Orm);
            Assert.Equal(3, cache.CachedDetailCount);
            Assert.Equal(2, cache.CachedOrmCount);

            // Registry forces incomplete material onto procedural fallback even at Full quality and across live toggles.
            Assert.Equal(PbrRenderConfig.Disabled, PbrRenderConfig.Full.ForMaterial(texturesComplete: false));
            Assert.Equal(PbrRenderConfig.Full, PbrRenderConfig.Full.ForMaterial(texturesComplete: true));

            var registry = new PbrMaterialRegistry<FakeMaterial>(
                isAlive: m => m.Alive,
                apply: (m, cfg, supportsHighDetail) =>
                {
                    m.PbrEnabled = cfg.PbrEnabledUniform;
                    if (supportsHighDetail) m.PbrHighDetail = cfg.HighDetailUniform;
                });

            var healthy = registry.Register(new FakeMaterial(), texturesComplete: true, supportsHighDetail: true);
            var degraded = registry.Register(new FakeMaterial(), texturesComplete: brokenDetail.IsComplete, supportsHighDetail: true);
            Assert.Equal(1.0f, healthy.PbrEnabled);
            Assert.Equal(1.0f, healthy.PbrHighDetail);
            Assert.Equal(0.0f, degraded.PbrEnabled);
            Assert.Equal(0.0f, degraded.PbrHighDetail);

            // Toggling off and back to Full keeps the degraded material on fallback while healthy toggles cleanly.
            registry.Apply(PbrRenderConfig.Disabled);
            registry.Apply(PbrRenderConfig.Full);
            Assert.Equal(1.0f, healthy.PbrEnabled);
            Assert.Equal(1.0f, healthy.PbrHighDetail);
            Assert.Equal(0.0f, degraded.PbrEnabled);
            Assert.Equal(0.0f, degraded.PbrHighDetail);

            cache.Clear();
            Assert.Equal(0, cache.CachedDetailCount);
            Assert.Equal(0, cache.CachedOrmCount);
        }

        [Fact]
        public void GroundShader_HasExactly14Sampler2DUniforms_NoTextureArrays_AndValidTerrainImports()
        {
            string root = RepoRoot();
            string shadersSource = File.ReadAllText(Path.Combine(root, "src", "Client", "Presentation", "Shaders.cs"));

            // Extract GroundCode string literal cleanly.
            var groundMatch = Regex.Match(
                shadersSource,
                @"private const string GroundCode = @""(?<code>.*?)""\s*\+\s*Noise\s*\+\s*PbrHelpers\s*\+\s*@""(?<body2>.*?)"";",
                RegexOptions.Singleline);
            Assert.True(groundMatch.Success, "Could not locate GroundCode in Shaders.cs");
            string groundShader = groundMatch.Groups["code"].Value + "\n" + groundMatch.Groups["body2"].Value;

            // Exactly 14 sampler2D uniforms (<= 16 Compatibility baseline), and NO texture arrays anywhere in Shaders.cs.
            var samplerMatches = Regex.Matches(groundShader, @"uniform\s+sampler2D\s+(\w+)");
            var samplerNames = samplerMatches.Select(m => m.Groups[1].Value).ToList();
            Assert.True(samplerNames.Count <= 16, $"GroundCode exceeds 16-sampler budget ({samplerNames.Count})");
            Assert.Equal(14, samplerNames.Count);

            string[] expectedSamplers =
            {
                "ground_map",
                "biome_map",
                "grass_albedo", "grass_detail",
                "dirt_albedo", "dirt_detail",
                "path_albedo", "path_detail",
                "rock_albedo", "rock_detail",
                "sand_albedo", "sand_detail",
                "forest_floor_albedo", "forest_floor_detail",
            };
            Assert.Equal(expectedSamplers.OrderBy(s => s, StringComparer.Ordinal), samplerNames.OrderBy(s => s, StringComparer.Ordinal));

            Assert.DoesNotMatch(@"\b[iu]?sampler2DArray\b|\bsampler3D\b", shadersSource);
            Assert.Contains("uniform float pbr_enabled = 1.0;", groundShader);
            Assert.Contains("uniform float pbr_high_detail = 1.0;", groundShader);
            Assert.Contains("pow(abs(ng), vec3(4.0))", groundShader);

            // Verify StoneMasonry uses the packed 2-texture paths set (no reference to deleted 4-map paths files).
            Assert.DoesNotContain("paths_normal.jpg", shadersSource);
            Assert.DoesNotContain("paths_roughness.jpg", shadersSource);
            Assert.DoesNotContain("paths_ao.jpg", shadersSource);
            Assert.DoesNotContain("dirt_normal.jpg", shadersSource);
            Assert.DoesNotContain("grass_normal.jpg", shadersSource);

            // Verify all 6 packed terrain layers exist on disk with valid .import settings.
            string[] layers = { "grass", "dirt", "paths", "rock", "sand", "forest_floor" };
            foreach (string layer in layers)
            {
                string albedo = Path.Combine(root, "assets", "textures", layer, $"{layer}_albedo.jpg");
                string detail = Path.Combine(root, "assets", "textures", layer, $"{layer}_detail.webp");
                Assert.True(File.Exists(albedo), $"Missing terrain albedo: {albedo}");
                Assert.True(File.Exists(albedo + ".import"), $"Missing terrain albedo .import: {albedo}.import");
                Assert.True(File.Exists(detail), $"Missing terrain detail: {detail}");
                Assert.True(File.Exists(detail + ".import"), $"Missing terrain detail .import: {detail}.import");

                string detailImport = File.ReadAllText(detail + ".import");
                Assert.Contains("compress/mode=2", detailImport);
                Assert.Contains("mipmaps/generate=true", detailImport);
                Assert.Contains("compress/normal_map=0", detailImport);
                Assert.Contains("process/fix_alpha_border=false", detailImport);
            }
        }

        [Fact]
        public void TerrainCliffRock_MatchesSimCliffSlopeThreshold_ZeroOnWalkable_FullOnRealCliffs()
        {
            Assert.Equal(IslandTerrain.CliffSlopeCm / (SimConstants.TileSize * 100f), TerrainCliffRock.CliffGrade, precision: 6);
            Assert.Equal(0.70f, TerrainCliffRock.CliffGrade, precision: 6);

            // Exact sim IsCliff boundary (140 cm over 2 m -> tan = 0.70, ~35 deg, ng.y = 1/sqrt(1.49) ≈ 0.819232)
            // and all gentler walkable slopes must ALWAYS produce 0 rock regardless of noise.
            float exactCliffLimitNy = 1f / MathF.Sqrt(1f + TerrainCliffRock.CliffGrade * TerrainCliffRock.CliffGrade);
            float[] walkableSlopesCm = { 0f, 24f, 70f, IslandTerrain.RockySlopeCm, 100f, 120f, 132f, IslandTerrain.CliffSlopeCm };
            float[] noises = { -0.5f, 0f, 0.25f, 0.5f, 0.75f, 1f, 1.5f };

            foreach (float cm in walkableSlopesCm)
            {
                float grade = cm / (SimConstants.TileSize * 100f);
                float ny = 1f / MathF.Sqrt(1f + grade * grade);
                foreach (float n in noises)
                {
                    Assert.Equal(0f, TerrainCliffRock.EvaluateRockMask(ny, n));
                }
            }
            Assert.Equal(0f, TerrainCliffRock.EvaluateRockMask(exactCliffLimitNy, 0f));

            // Real cliffs (> 140 cm / 2 m, IsCliff == true) turn on past 35 deg and reach strong/full rock on steep faces.
            float firstCliffNy = 1f / MathF.Sqrt(1f + (141f / 200f) * (141f / 200f));
            Assert.True(TerrainCliffRock.EvaluateRockMask(firstCliffNy, 0f) > 0f, "First IsCliff slope (141 cm) should begin ramping rock");

            float slope42Ny = 1f / MathF.Sqrt(1f + (180f / 200f) * (180f / 200f));
            float slope45Ny = 1f / MathF.Sqrt(1f + 1f);
            float slope50Ny = MathF.Cos(50f * MathF.PI / 180f);

            Assert.True(TerrainCliffRock.EvaluateRockMask(slope42Ny, 0.5f) > 0.60f, "42 deg cliff should read clearly as rock");
            Assert.True(TerrainCliffRock.EvaluateRockMask(slope45Ny, 0.5f) > 0.95f, "45 deg cliff should read almost full rock");
            Assert.Equal(1f, TerrainCliffRock.EvaluateRockMask(slope50Ny, 1f));
            Assert.Equal(1f, TerrainCliffRock.EvaluateRockMask(0f, 1f)); // vertical 90 deg coastal bluff skirt
            Assert.True(TerrainCliffRock.EvaluateRockMask(slope45Ny, 0.5f) >= TerrainCliffRock.EvaluateRockMask(slope42Ny, 0.5f));
        }

        [Fact]
        public void TerrainCliffRock_UplandDirtAndOuterCliffGuard_HandleEdgeCases()
        {
            // Non-cliff Biome.Rocky uplands blend patchy dirt over grass outside town, never inside town or on paths/beaches.
            Assert.Equal(0f, TerrainCliffRock.EvaluateUplandDirtMask(rockyBiomeChannel: 0f, noise01: 0.5f, macro01: 0.5f, wildWeight: 1f, clearOfPathsAndBeach: 1f));
            Assert.Equal(0f, TerrainCliffRock.EvaluateUplandDirtMask(rockyBiomeChannel: 1f, noise01: 0.5f, macro01: 0.5f, wildWeight: 0f, clearOfPathsAndBeach: 1f));
            Assert.Equal(0f, TerrainCliffRock.EvaluateUplandDirtMask(rockyBiomeChannel: 1f, noise01: 0.5f, macro01: 0.5f, wildWeight: 1f, clearOfPathsAndBeach: 0f));

            float loPatch = TerrainCliffRock.EvaluateUplandDirtMask(rockyBiomeChannel: 1f, noise01: 0.5f, macro01: 0f, wildWeight: 1f, clearOfPathsAndBeach: 1f);
            float hiPatch = TerrainCliffRock.EvaluateUplandDirtMask(rockyBiomeChannel: 1f, noise01: 0.5f, macro01: 1f, wildWeight: 1f, clearOfPathsAndBeach: 1f);
            Assert.InRange(loPatch, 0.23f, 0.25f);
            Assert.InRange(hiPatch, 0.57f, 0.59f);

            // Outer-island cliff slope guard mirrors PlayableRelief.TileHasSlopeAboveCm (CliffGrade = 0.70 over 2 m).
            Assert.False(TerrainCliffRock.IsCliffSlope(10f, 10f, 10f, 10f, 10f, 0f)); // degenerate step
            Assert.False(TerrainCliffRock.IsCliffSlope(10f, 10f, 10f, 10f, 10f, 2f)); // flat
            Assert.False(TerrainCliffRock.IsCliffSlope(10f, 11.40f, 8.60f, 10f, 10f, 2f)); // exact 140 cm walkable limit
            Assert.True(TerrainCliffRock.IsCliffSlope(10f, 11.42f, 10f, 10f, 10f, 2f)); // single-axis 142 cm > 140 cm cliff
            Assert.True(TerrainCliffRock.IsCliffSlope(10f, 10f, 8.58f, 10f, 10f, 2f)); // single-axis -142 cm coastal drop-off
            Assert.True(TerrainCliffRock.IsCliffSlope(10f, 11.0f, 10f, 11.0f, 10f, 2f)); // combined diagonal 100+100 cm -> 0.707 > 0.70
        }

        [Fact]
        public void GroundShader_RockMaskIsStrictlySlopeGated_ConsistentAcrossPbrAndLow_NoRockyBiomeRock()
        {
            string root = RepoRoot();
            string shadersSource = File.ReadAllText(Path.Combine(root, "src", "Client", "Presentation", "Shaders.cs"));

            var groundMatch = Regex.Match(
                shadersSource,
                @"private const string GroundCode = @""(?<code>.*?)""\s*\+\s*Noise\s*\+\s*PbrHelpers\s*\+\s*@""(?<body2>.*?)"";",
                RegexOptions.Singleline);
            Assert.True(groundMatch.Success, "Could not locate GroundCode in Shaders.cs");
            string groundShader = groundMatch.Groups["code"].Value + "\n" + groundMatch.Groups["body2"].Value;

            // Steep cliff mask must match TerrainCliffRock constants (140 cm / 2 m -> 0.8192) and not the old leaky threshold.
            Assert.Contains("float steep = 1.0 - smoothstep(0.72, 0.8192, ng.y + n * 0.03);", groundShader);
            Assert.DoesNotContain("smoothstep(0.62, 0.80, ng.y + (n - 0.5) * 0.15)", groundShader);

            // PBR path: rock_mask must depend ONLY on steep, never on rocky_biome / bm.b.
            Assert.Contains("float rock_mask = steep;", groundShader);
            Assert.DoesNotContain("max(rocky_biome", groundShader);

            // Low/procedural path (pbr_enabled < 0.5): must NOT mix rock color from bm.b; rock only applies on steep.
            var lowBranchMatch = Regex.Match(
                groundShader,
                @"if\s*\(pbr_enabled\s*<\s*0\.5\)\s*\{(?<low>.*?)\}\s*else\s*\{",
                RegexOptions.Singleline);
            Assert.True(lowBranchMatch.Success, "Could not locate Low/procedural branch in GroundCode");
            string lowBranch = lowBranchMatch.Groups["low"].Value;
            Assert.DoesNotContain("float r_m =", lowBranch);
            Assert.Contains("rocky_upland", lowBranch);
            Assert.Single(Regex.Matches(lowBranch, @"\bmix\(base_col,\s*rock\b"));
            Assert.Contains("if (steep > 0.005)", lowBranch);

            // Outer-island greenery must also guard against >35 deg coastal cliff drop-offs.
            string islandViewSource = File.ReadAllText(Path.Combine(root, "src", "Client", "Presentation", "IslandView.cs"));
            Assert.Contains("TerrainCliffRock.IsCliffSlope", islandViewSource);
        }

        [Fact]
        public void GeneratedIslands_NoTreeStandsOnCliffOrRockMask_AndPreservesHashesAndProtocol()
        {
            Assert.Equal("m5.14", Protocol.Version);
            Assert.Equal(0xeb6253eeu, Shared.Content.ContentHash);

            var large42 = LargeIslandGenerator.Generate(Shared.Content, 42);
            var small42 = WorldGenerator.Generate(Shared.Content, 42);
            Assert.Equal(0xd35c85e8e82beb40UL, large42.MapHash);
            Assert.Equal(0xc43c5b57806bbb0dUL, small42.MapHash);

            // Every playable tree on both Large Island and Small Island (including Biome.Rocky trees)
            // stands on walkable ground with zero rock mask.
            foreach (var map in new[] { large42, small42 })
            {
                int treeCount = 0;
                int rockyTreeCount = 0;
                foreach (var prop in map.Props)
                {
                    if (prop.Kind != PropKind.Tree) continue;
                    treeCount++;
                    int tx = (int)MathF.Floor(prop.X / SimConstants.TileSize);
                    int tz = (int)MathF.Floor(prop.Z / SimConstants.TileSize);
                    if (map.BiomeAt(tx, tz) == Biome.Rocky) rockyTreeCount++;
                    Assert.False(map.IsCliff(tx, tz), $"{map.Id}: tree at ({prop.X},{prop.Z}) placed on IsCliff tile ({tx},{tz})");
                    Assert.NotNull(map.Relief);
                    float slope = map.Relief!.SlopeAt(prop.X, prop.Z);
                    Assert.True(slope <= TerrainCliffRock.CliffGrade, $"{map.Id}: tree at ({prop.X},{prop.Z}) slope {slope:F3} exceeds cliff grade");
                    var (_, ny, _) = map.Relief.NormalAt(prop.X, prop.Z);
                    Assert.Equal(0f, TerrainCliffRock.EvaluateRockMask(ny, 0f));
                    Assert.Equal(0f, TerrainCliffRock.EvaluateRockMask(ny, 0.5f));
                }
                Assert.True(treeCount > 50, $"{map.Id}: expected playable trees");
                Assert.True(rockyTreeCount > 0, $"{map.Id}: expected Biome.Rocky playable trees to validate");
            }

            // Sample actual outer-island Biome.Rocky ground in the GFX-010a cliff lookdev view region
            // on large_island seed 42 (where foreground trees stood on rock before the fix).
            var island = large42.Terrain!;
            int rockyHilltopSamples = 0;
            for (float z = -405f; z <= -335f; z += 4f)
            {
                for (float x = 10f; x <= 70f; x += 4f)
                {
                    int ix = (int)MathF.Floor(x / SimConstants.TileSize) + island.TownX;
                    int iz = (int)MathF.Floor(z / SimConstants.TileSize) + island.TownZ;
                    if (island.BiomeAt(ix, iz) != Biome.Rocky) continue;
                    rockyHilltopSamples++;

                    float hc = island.MetresAboveTown(x, z);
                    float hxP = island.MetresAboveTown(x + SimConstants.TileSize, z);
                    float hxM = island.MetresAboveTown(x - SimConstants.TileSize, z);
                    float hzP = island.MetresAboveTown(x, z + SimConstants.TileSize);
                    float hzM = island.MetresAboveTown(x, z - SimConstants.TileSize);
                    Assert.False(TerrainCliffRock.IsCliffSlope(hc, hxP, hxM, hzP, hzM, SimConstants.TileSize));

                    float gx = (hxP - hxM) / (2f * SimConstants.TileSize);
                    float gz = (hzP - hzM) / (2f * SimConstants.TileSize);
                    float ny = 1f / MathF.Sqrt(gx * gx + 1f + gz * gz);
                    Assert.Equal(0f, TerrainCliffRock.EvaluateRockMask(ny, 0f));
                    Assert.True(TerrainCliffRock.EvaluateUplandDirtMask(1f, 0.5f, 0.5f, 1f, 1f) > 0.3f);
                }
            }
            Assert.True(rockyHilltopSamples > 100, "Expected real Biome.Rocky hilltop samples in the cliff view region");
        }
    }
}
