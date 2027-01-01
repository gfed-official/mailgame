using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PerformativeMail.Client.Meta;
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
    }
}
