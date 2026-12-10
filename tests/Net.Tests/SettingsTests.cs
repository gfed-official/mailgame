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
}
}
