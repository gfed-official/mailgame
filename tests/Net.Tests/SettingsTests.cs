using System;
using System.IO;
using PerformativeMail.Client.Meta;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>Persistent client settings (doc 09 §2.1, §2.12): round-trip, clamping, missing/corrupt fallback.</summary>
    public class SettingsTests
    {
        [Fact]
        public void SettingsSurviveJsonAndFileRoundTrip()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pm-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "settings.json");
                var store = new FileSettingsStore(path);
                var tracker = new SettingsTracker(SettingsTracker.LoadOrDefault(store, out string? problem), store);
                Assert.Null(problem);
                Assert.Equal(GameSettings.DefaultSensitivity, tracker.Settings.MouseSensitivity);
                Assert.Equal(GameSettings.DefaultVolume, tracker.Settings.MasterVolume);
                Assert.False(tracker.Settings.InvertY);
                Assert.False(tracker.Settings.Fullscreen);

                int notifications = 0;
                tracker.Changed += _ => notifications++;
                tracker.Update(s =>
                {
                    s.MouseSensitivity = 1.75f;
                    s.InvertY = true;
                    s.MasterVolume = 0.45f;
                    s.Fullscreen = true;
                });
                Assert.Equal(1, notifications);
                Assert.Null(tracker.SaveProblem);
                // Atomic write leaves only settings.json (no stray .tmp).
                Assert.Equal(new[] { path }, Directory.GetFiles(dir));

                var loaded = SettingsTracker.LoadOrDefault(store, out problem);
                Assert.Null(problem);
                Assert.Equal(1.75f, loaded.MouseSensitivity, 3);
                Assert.True(loaded.InvertY);
                Assert.Equal(0.45f, loaded.MasterVolume, 3);
                Assert.True(loaded.Fullscreen);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void MissingOrCorruptSettingsFile_FallsBackToDefaultsAndSetsAsideBadFile()
        {
            // Missing file returns defaults with no error.
            var empty = new MemorySettingsStore();
            var fresh = SettingsTracker.LoadOrDefault(empty, out string? problem);
            Assert.Null(problem);
            Assert.Equal(GameSettings.DefaultSensitivity, fresh.MouseSensitivity);
            Assert.Equal(GameSettings.DefaultVolume, fresh.MasterVolume);
            Assert.False(fresh.Fullscreen);
            Assert.False(fresh.InvertY);

            // Corrupt JSON falls back to defaults and sets the bad content aside.
            foreach (string bad in new[] { "{ not json", "[1, 2, 3]", "", "42" })
            {
                var store = new MemorySettingsStore { Json = bad };
                var recovered = SettingsTracker.LoadOrDefault(store, out problem);
                Assert.NotNull(problem);
                Assert.Equal(bad, store.Bad);
                Assert.Null(store.Json);
                Assert.Equal(GameSettings.DefaultSensitivity, recovered.MouseSensitivity);
                Assert.Equal(GameSettings.DefaultVolume, recovered.MasterVolume);
                Assert.False(recovered.Fullscreen);
            }

            // Disk store moves corrupt file to .bad.
            string dir = Path.Combine(Path.GetTempPath(), "pm-settings-bad-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "settings.json");
                File.WriteAllText(path, "{ broken");
                var fileStore = new FileSettingsStore(path);
                var recovered = SettingsTracker.LoadOrDefault(fileStore, out problem);
                Assert.NotNull(problem);
                Assert.Equal("{ broken", File.ReadAllText(path + ".bad"));
                Assert.False(File.Exists(path));
                Assert.Equal(GameSettings.DefaultSensitivity, recovered.MouseSensitivity);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void OutOfRangeAndPartialSettings_ClampToValidBounds()
        {
            var clamped = GameSettings.FromJson("{ \"mouseSensitivity\": 99.0, \"masterVolume\": -5.0, \"fullscreen\": true }");
            Assert.Equal(GameSettings.MaxSensitivity, clamped.MouseSensitivity);
            Assert.Equal(GameSettings.MinVolume, clamped.MasterVolume);
            Assert.True(clamped.Fullscreen);
            Assert.False(clamped.InvertY);

            var low = GameSettings.FromJson("{ \"mouseSensitivity\": 0.001, \"masterVolume\": 2.5 }");
            Assert.Equal(GameSettings.MinSensitivity, low.MouseSensitivity);
            Assert.Equal(GameSettings.MaxVolume, low.MasterVolume);

            var store = new MemorySettingsStore();
            var tracker = new SettingsTracker(low, store);
            tracker.Update(s =>
            {
                s.MouseSensitivity = float.NaN;
                s.MasterVolume = float.PositiveInfinity;
            });
            Assert.Equal(GameSettings.DefaultSensitivity, tracker.Settings.MouseSensitivity);
            Assert.Equal(GameSettings.DefaultVolume, tracker.Settings.MasterVolume);

            tracker.Update(s => { s.MouseSensitivity = 2.0f; s.Fullscreen = true; s.InvertY = true; });
            tracker.ResetDefaults();
            Assert.Equal(GameSettings.DefaultSensitivity, tracker.Settings.MouseSensitivity);
            Assert.Equal(GameSettings.DefaultVolume, tracker.Settings.MasterVolume);
            Assert.False(tracker.Settings.Fullscreen);
            Assert.False(tracker.Settings.InvertY);
        }

        [Fact]
        public void MusicAndEffectsVolumes_AreKeptApart_ClampAndReset()
        {
            var old = GameSettings.FromJson("{ \"masterVolume\": 0.5 }");
            Assert.Equal((0.5f, 1f, 1f), (old.MasterVolume, old.MusicVolume, old.EffectsVolume));

            var s = GameSettings.FromJson("{ \"musicVolume\": -1, \"effectsVolume\": 0.25 }");
            Assert.Equal((1f, 0f, 0.25f), (s.MasterVolume, s.MusicVolume, s.EffectsVolume));
            var again = GameSettings.FromJson(s.Clone().ToJson());
            Assert.Equal((1f, 0f, 0.25f), (again.MasterVolume, again.MusicVolume, again.EffectsVolume));

            s.MusicVolume = float.NaN;
            s.Clamp();
            Assert.Equal(1f, s.MusicVolume);
            again.ResetDefaults();
            Assert.Equal((1f, 1f, 1f), (again.MasterVolume, again.MusicVolume, again.EffectsVolume));
        }

        private sealed class FailingSettingsStore : ISettingsStore
        {
            public bool Fail = true;
            public string? Json;
            public string? Read() => Json;
            public void Write(string json)
            {
                if (Fail) throw new IOException("read-only disk");
                Json = json;
            }
            public void SetAside() { }
        }

        [Fact]
        public void SaveFailureIsCaptured_AndRecoveredOnNextSave()
        {
            var store = new FailingSettingsStore();
            var tracker = new SettingsTracker(GameSettings.Defaults(), store);
            tracker.Update(s => s.MasterVolume = 0.5f);
            Assert.Equal("read-only disk", tracker.SaveProblem);
            Assert.Null(store.Json);

            store.Fail = false;
            tracker.Save();
            Assert.Null(tracker.SaveProblem);
            Assert.NotNull(store.Json);
            Assert.Equal(0.5f, GameSettings.FromJson(store.Json!).MasterVolume, 3);
        }

        [Fact]
        public void FpsCap_DefaultsToUnlimited_PersistsAcrossReload_AndRejectsUnknownValues()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pm-fpscap-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "settings.json");
                var store = new FileSettingsStore(path);
                var tracker = new SettingsTracker(SettingsTracker.LoadOrDefault(store, out _), store);
                Assert.Equal(0, tracker.Settings.FpsCap);
                Assert.Equal("Unlimited", GameSettings.FpsCapLabel(tracker.Settings.FpsCap));

                tracker.Update(s => s.FpsCap = 30);
                Assert.Contains("\"fpsCap\": 30", File.ReadAllText(path));

                // "Restart": a new tracker on the same file.
                var reloaded = new SettingsTracker(SettingsTracker.LoadOrDefault(new FileSettingsStore(path), out string? problem), new FileSettingsStore(path));
                Assert.Null(problem);
                Assert.Equal(30, reloaded.Settings.FpsCap);

                reloaded.ResetDefaults();
                Assert.Equal(0, SettingsTracker.LoadOrDefault(new FileSettingsStore(path), out _).FpsCap);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }

            // Older files without the field, and values that are not one of the choices, mean Unlimited.
            Assert.Equal(0, GameSettings.FromJson("{ \"fullscreen\": true }").FpsCap);
            Assert.Equal(0, GameSettings.FromJson("{ \"fpsCap\": 45 }").FpsCap);
            Assert.Equal(0, GameSettings.FromJson("{ \"fpsCap\": -30 }").FpsCap);
            Assert.Equal(0, GameSettings.FromJson("{ \"fpsCap\": \"60\" }").FpsCap);
            foreach (int cap in GameSettings.FpsCapChoices)
                Assert.Equal(cap, GameSettings.FromJson($"{{ \"fpsCap\": {cap} }}").FpsCap);
        }

        [Fact]
        public void FpsCapChoices_CycleInOrderAndWrap()
        {
            Assert.Equal(new[] { 0, 30, 60, 120, 144, 240 }, GameSettings.FpsCapChoices);
            int cap = 0;
            var seen = new System.Collections.Generic.List<int>();
            for (int i = 0; i < GameSettings.FpsCapChoices.Length; i++)
            {
                cap = GameSettings.NextFpsCap(cap);
                seen.Add(cap);
            }
            Assert.Equal(new[] { 30, 60, 120, 144, 240, 0 }, seen);
            Assert.Equal(240, GameSettings.NextFpsCap(0, -1));
            Assert.Equal(144, GameSettings.NextFpsCap(240, -1));
            Assert.Equal(0, GameSettings.NextFpsCap(45));
            Assert.Equal("30", GameSettings.FpsCapLabel(30));
        }

        [Fact]
        public void GraphicsDefaults_AreHighPresetWithAgX()
        {
            var settings = GameSettings.Defaults();
            var g = settings.Graphics;
            Assert.Equal(GraphicsPreset.High, g.Preset);
            Assert.True(g.SunShadows);
            Assert.True(g.SkyAmbient);
            Assert.True(g.WaterReflections);
            Assert.True(g.TownPbrTextures);
            Assert.True(g.Ssao);
            Assert.True(g.Glow);
            Assert.Equal(TonemapChoice.AgX, g.Tonemap);
            Assert.True(g.Ssr);
            Assert.True(g.Ssil);
            Assert.False(g.VolumetricFog);
        }

        [Fact]
        public void GraphicsPresets_ApplyCanonicalValues_AndCycleCleanly()
        {
            var g = GraphicsSettings.Defaults();

            g.ApplyPreset(GraphicsPreset.Low);
            Assert.Equal(GraphicsPreset.Low, g.Preset);
            Assert.False(g.SunShadows);
            Assert.False(g.SkyAmbient);
            Assert.False(g.WaterReflections);
            Assert.False(g.TownPbrTextures);
            Assert.False(g.Ssao);
            Assert.False(g.Glow);
            Assert.Equal(TonemapChoice.AgX, g.Tonemap);
            Assert.False(g.Ssr);
            Assert.False(g.Ssil);
            Assert.False(g.VolumetricFog);

            g.ApplyPreset(GraphicsPreset.Medium);
            Assert.Equal(GraphicsPreset.Medium, g.Preset);
            Assert.True(g.SunShadows);
            Assert.True(g.SkyAmbient);
            Assert.True(g.WaterReflections);
            Assert.True(g.TownPbrTextures);
            Assert.True(g.Ssao);
            Assert.True(g.Glow);
            Assert.Equal(TonemapChoice.AgX, g.Tonemap);
            Assert.False(g.Ssr);
            Assert.False(g.Ssil);
            Assert.False(g.VolumetricFog);

            g.ApplyPreset(GraphicsPreset.High);
            Assert.Equal(GraphicsPreset.High, g.Preset);
            Assert.True(g.SunShadows);
            Assert.True(g.SkyAmbient);
            Assert.True(g.WaterReflections);
            Assert.True(g.TownPbrTextures);
            Assert.True(g.Ssao);
            Assert.True(g.Glow);
            Assert.Equal(TonemapChoice.AgX, g.Tonemap);
            Assert.True(g.Ssr);
            Assert.True(g.Ssil);
            Assert.False(g.VolumetricFog);

            g.ApplyPreset(GraphicsPreset.Ultra);
            Assert.Equal(GraphicsPreset.Ultra, g.Preset);
            Assert.True(g.SunShadows);
            Assert.True(g.SkyAmbient);
            Assert.True(g.WaterReflections);
            Assert.True(g.TownPbrTextures);
            Assert.True(g.Ssao);
            Assert.True(g.Glow);
            Assert.Equal(TonemapChoice.AgX, g.Tonemap);
            Assert.True(g.Ssr);
            Assert.True(g.Ssil);
            Assert.True(g.VolumetricFog);

            Assert.Equal(new[] { GraphicsPreset.Low, GraphicsPreset.Medium, GraphicsPreset.High, GraphicsPreset.Ultra }, GraphicsSettings.PresetChoices);
            Assert.Equal(GraphicsPreset.Medium, GraphicsSettings.NextPreset(GraphicsPreset.Low, 1));
            Assert.Equal(GraphicsPreset.High, GraphicsSettings.NextPreset(GraphicsPreset.Medium, 1));
            Assert.Equal(GraphicsPreset.Ultra, GraphicsSettings.NextPreset(GraphicsPreset.High, 1));
            Assert.Equal(GraphicsPreset.Low, GraphicsSettings.NextPreset(GraphicsPreset.Ultra, 1));
            Assert.Equal(GraphicsPreset.Ultra, GraphicsSettings.NextPreset(GraphicsPreset.Low, -1));
            Assert.Equal(GraphicsPreset.High, GraphicsSettings.NextPreset(GraphicsPreset.Custom, 1));
            Assert.Equal(GraphicsPreset.Medium, GraphicsSettings.NextPreset(GraphicsPreset.Custom, -1));

            Assert.Equal(TonemapChoice.Filmic, GraphicsSettings.NextTonemap(TonemapChoice.AgX, 1));
            Assert.Equal(TonemapChoice.AgX, GraphicsSettings.NextTonemap(TonemapChoice.Filmic, 1));
            Assert.Equal("AgX", GraphicsSettings.TonemapLabel(TonemapChoice.AgX));
            Assert.Equal("Filmic", GraphicsSettings.TonemapLabel(TonemapChoice.Filmic));
        }

        [Fact]
        public void GraphicsToggleChanges_SwitchToCustomOrMatchCanonicalPreset()
        {
            // Every core toggle or tonemap divergence from High produces Custom, and restoring matches High again.
            Action<GraphicsSettings>[] divergeHigh =
            {
                g => g.SunShadows = false,
                g => g.SkyAmbient = false,
                g => g.WaterReflections = false,
                g => g.TownPbrTextures = false,
                g => g.Ssao = false,
                g => g.Glow = false,
                g => g.Ssr = false,
                g => g.Ssil = false,
                g => g.Tonemap = TonemapChoice.Filmic,
            };

            foreach (var mutate in divergeHigh)
            {
                var g = GraphicsSettings.ForPreset(GraphicsPreset.High);
                mutate(g);
                Assert.Equal(GraphicsPreset.Custom, g.Preset);
            }

            // Enabling VolumetricFog from High matches Ultra; disabling it returns to High.
            var high = GraphicsSettings.ForPreset(GraphicsPreset.High);
            high.VolumetricFog = true;
            Assert.Equal(GraphicsPreset.Ultra, high.Preset);
            high.VolumetricFog = false;
            Assert.Equal(GraphicsPreset.High, high.Preset);

            // Disabling both SSR and SSIL from High matches Medium.
            high.Ssr = false;
            Assert.Equal(GraphicsPreset.Custom, high.Preset);
            high.Ssil = false;
            Assert.Equal(GraphicsPreset.Medium, high.Preset);

            // Toggling one option off and back on from High restores High.
            var roundtrip = GraphicsSettings.ForPreset(GraphicsPreset.High);
            roundtrip.TownPbrTextures = false;
            Assert.False(roundtrip.PbrTextures);
            Assert.Equal(GraphicsPreset.Custom, roundtrip.Preset);
            roundtrip.PbrTextures = true;
            Assert.True(roundtrip.TownPbrTextures);
            Assert.Equal(GraphicsPreset.High, roundtrip.Preset);
        }

        [Fact]
        public void ResolveEffective_ClampsCompatibilityAndForceLowWithoutMutatingSavedSettings()
        {
            var settings = GameSettings.Defaults();
            settings.Graphics.ApplyPreset(GraphicsPreset.Ultra);

            // Forward+ without --low: all Ultra effects active.
            var fpUltra = settings.ResolveEffective(isForwardPlus: true, forceLow: false);
            Assert.Equal(GraphicsPreset.Ultra, fpUltra.QualityTier);
            Assert.True(fpUltra.IsForwardPlus);
            Assert.False(fpUltra.ForceLow);
            Assert.False(fpUltra.IsLow);
            Assert.True(fpUltra.SunShadows);
            Assert.True(fpUltra.SkyAmbient);
            Assert.True(fpUltra.WaterReflections);
            Assert.True(fpUltra.TownPbrTextures);
            Assert.True(fpUltra.Ssao);
            Assert.True(fpUltra.Glow);
            Assert.Equal(TonemapChoice.AgX, fpUltra.Tonemap);
            Assert.True(fpUltra.Ssr);
            Assert.True(fpUltra.Ssil);
            Assert.True(fpUltra.VolumetricFog);
            Assert.True(fpUltra.Msaa);

            // Compatibility: strictly clamps SSR, SSIL, and VolumetricFog off while preserving core toggles & saved prefs.
            var compat = settings.ResolveEffective(isForwardPlus: false, forceLow: false);
            Assert.False(compat.IsForwardPlus);
            Assert.False(compat.ForceLow);
            Assert.True(compat.SunShadows);
            Assert.True(compat.SkyAmbient);
            Assert.True(compat.WaterReflections);
            Assert.True(compat.TownPbrTextures);
            Assert.True(compat.Ssao);
            Assert.True(compat.Glow);
            Assert.Equal(TonemapChoice.AgX, compat.Tonemap);
            Assert.False(compat.Ssr);
            Assert.False(compat.Ssil);
            Assert.False(compat.VolumetricFog);
            Assert.True(compat.Msaa);

            // --low (forceLow): forces every effect off and QualityTier to Low without mutating saved Ultra settings.
            var forcedLow = settings.ResolveEffective(isForwardPlus: true, forceLow: true);
            Assert.Equal(GraphicsPreset.Low, forcedLow.QualityTier);
            Assert.True(forcedLow.ForceLow);
            Assert.True(forcedLow.IsLow);
            Assert.False(forcedLow.SunShadows);
            Assert.False(forcedLow.SkyAmbient);
            Assert.False(forcedLow.WaterReflections);
            Assert.False(forcedLow.TownPbrTextures);
            Assert.False(forcedLow.Ssao);
            Assert.False(forcedLow.Glow);
            Assert.False(forcedLow.Ssr);
            Assert.False(forcedLow.Ssil);
            Assert.False(forcedLow.VolumetricFog);
            Assert.False(forcedLow.Msaa);

            // Saved preferences remain completely untouched (still Ultra).
            Assert.Equal(GraphicsPreset.Ultra, settings.Graphics.Preset);
            Assert.True(settings.Graphics.Ssr);
            Assert.True(settings.Graphics.Ssil);
            Assert.True(settings.Graphics.VolumetricFog);

            // Custom quality tier resolution (High vs Ultra vs Medium vs Low).
            var customHigh = GraphicsSettings.ForPreset(GraphicsPreset.High);
            customHigh.Glow = false;
            Assert.Equal(GraphicsPreset.Custom, customHigh.Preset);
            var effCustomHigh = customHigh.ResolveEffective(isForwardPlus: true, forceLow: false);
            Assert.Equal(GraphicsPreset.High, effCustomHigh.QualityTier);
            Assert.True(effCustomHigh.Ssr);
            Assert.False(effCustomHigh.Glow);

            var customLowFilmic = GraphicsSettings.ForPreset(GraphicsPreset.Low);
            customLowFilmic.Tonemap = TonemapChoice.Filmic;
            Assert.Equal(GraphicsPreset.Custom, customLowFilmic.Preset);
            var effCustomLow = customLowFilmic.ResolveEffective(isForwardPlus: true, forceLow: false);
            Assert.Equal(GraphicsPreset.Low, effCustomLow.QualityTier);
            Assert.False(effCustomLow.Msaa);
            Assert.Equal(TonemapChoice.Filmic, effCustomLow.Tonemap);
        }

        [Fact]
        public void GraphicsSettings_JsonRoundTrip_LegacyV1Compatibility_AndResetDefaults()
        {
            // Legacy v1 settings.json without a "graphics" block loads High preset + AgX cleanly.
            const string legacyV1 = "{ \"version\": 1, \"mouseSensitivity\": 1.5, \"invertY\": true, \"masterVolume\": 0.7, \"fullscreen\": false, \"fpsCap\": 60 }";
            var fromLegacy = GameSettings.FromJson(legacyV1);
            Assert.Equal(1.5f, fromLegacy.MouseSensitivity, 3);
            Assert.Equal(60, fromLegacy.FpsCap);
            Assert.Equal(GraphicsPreset.High, fromLegacy.Graphics.Preset);
            Assert.Equal(TonemapChoice.AgX, fromLegacy.Graphics.Tonemap);
            Assert.True(fromLegacy.Graphics.SunShadows);
            Assert.True(fromLegacy.Graphics.Ssr);
            Assert.True(fromLegacy.Graphics.Ssil);
            Assert.False(fromLegacy.Graphics.VolumetricFog);

            // Partial graphics block inherits declared preset defaults, and invalid values fall back cleanly.
            var fromPartialLow = GameSettings.FromJson("{ \"graphics\": { \"preset\": \"Low\" } }");
            Assert.Equal(GraphicsPreset.Low, fromPartialLow.Graphics.Preset);
            Assert.False(fromPartialLow.Graphics.SunShadows);
            Assert.False(fromPartialLow.Graphics.TownPbrTextures);

            var fromPartialCustom = GameSettings.FromJson("{ \"graphics\": { \"preset\": \"High\", \"sunShadows\": false, \"tonemap\": \"Filmic\" } }");
            Assert.Equal(GraphicsPreset.Custom, fromPartialCustom.Graphics.Preset);
            Assert.False(fromPartialCustom.Graphics.SunShadows);
            Assert.True(fromPartialCustom.Graphics.Ssr);
            Assert.Equal(TonemapChoice.Filmic, fromPartialCustom.Graphics.Tonemap);

            var fromBadGfx = GameSettings.FromJson("{ \"graphics\": \"invalid\" }");
            Assert.Equal(GraphicsPreset.High, fromBadGfx.Graphics.Preset);
            var fromUnknownEnums = GameSettings.FromJson("{ \"graphics\": { \"preset\": \"MegaUltra99\", \"tonemap\": \"99\" } }");
            Assert.Equal(GraphicsPreset.High, fromUnknownEnums.Graphics.Preset);
            Assert.Equal(TonemapChoice.AgX, fromUnknownEnums.Graphics.Tonemap);

            // File round-trip + ResetDefaults restores High preset and AgX.
            string dir = Path.Combine(Path.GetTempPath(), "pm-gfx-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "settings.json");
                var store = new FileSettingsStore(path);
                var tracker = new SettingsTracker(SettingsTracker.LoadOrDefault(store, out _), store);
                tracker.Update(s =>
                {
                    s.Graphics.ApplyPreset(GraphicsPreset.Medium);
                    s.Graphics.WaterReflections = false;
                    s.Graphics.Tonemap = TonemapChoice.Filmic;
                    s.Graphics.VolumetricFog = true;
                });

                var reloaded = SettingsTracker.LoadOrDefault(new FileSettingsStore(path), out string? problem);
                Assert.Null(problem);
                Assert.Equal(GraphicsPreset.Custom, reloaded.Graphics.Preset);
                Assert.True(reloaded.Graphics.SunShadows);
                Assert.False(reloaded.Graphics.WaterReflections);
                Assert.Equal(TonemapChoice.Filmic, reloaded.Graphics.Tonemap);
                Assert.False(reloaded.Graphics.Ssr);
                Assert.True(reloaded.Graphics.VolumetricFog);

                // Clone does not alias GraphicsSettings.
                var cloned = reloaded.Clone();
                cloned.Graphics.ApplyPreset(GraphicsPreset.Low);
                Assert.Equal(GraphicsPreset.Custom, reloaded.Graphics.Preset);
                Assert.True(reloaded.Graphics.SunShadows);

                tracker.ResetDefaults();
                var afterReset = SettingsTracker.LoadOrDefault(new FileSettingsStore(path), out problem);
                Assert.Null(problem);
                Assert.Equal(GraphicsPreset.High, afterReset.Graphics.Preset);
                Assert.Equal(TonemapChoice.AgX, afterReset.Graphics.Tonemap);
                Assert.True(afterReset.Graphics.SunShadows);
                Assert.True(afterReset.Graphics.WaterReflections);
                Assert.True(afterReset.Graphics.Ssr);
                Assert.True(afterReset.Graphics.Ssil);
                Assert.False(afterReset.Graphics.VolumetricFog);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
