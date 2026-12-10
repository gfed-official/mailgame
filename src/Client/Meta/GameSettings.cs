using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace PerformativeMail.Client.Meta
{
    /// <summary>
    /// User-configurable client settings shared by the Main Menu and Pause Menu (doc 09 §2.1, §2.12).
    /// Stored separately from <see cref="MetaProfile"/> at <c>user://settings.json</c> so machine
    /// display/audio/mouse settings stay decoupled from progression data.
    /// </summary>
    public sealed class GameSettings
    {
        public const int CurrentVersion = 1;
        public const float MinSensitivity = 0.2f, MaxSensitivity = 3.0f, DefaultSensitivity = 1.0f;
        public const float MinVolume = 0.0f, MaxVolume = 1.0f, DefaultVolume = 1.0f;

        /// <summary>Frames-per-second caps the Settings screen offers, in cycle order; 0 is Unlimited (the default).</summary>
        public static readonly int[] FpsCapChoices = { 0, 30, 60, 120, 144, 240 };
        public const int DefaultFpsCap = 0;

        public float MouseSensitivity = DefaultSensitivity;
        public bool InvertY;
        public float MasterVolume = DefaultVolume;
        public bool Fullscreen;
        /// <summary>Client frame-rate cap for <c>Engine.MaxFps</c>; 0 is Unlimited.</summary>
        public int FpsCap = DefaultFpsCap;

        public static GameSettings Defaults() => new GameSettings();

        public void ResetDefaults()
        {
            MouseSensitivity = DefaultSensitivity;
            InvertY = false;
            MasterVolume = DefaultVolume;
            Fullscreen = false;
            FpsCap = DefaultFpsCap;
        }

        public GameSettings Clone() => new GameSettings
        {
            MouseSensitivity = MouseSensitivity,
            InvertY = InvertY,
            MasterVolume = MasterVolume,
            Fullscreen = Fullscreen,
            FpsCap = FpsCap,
        };

        /// <summary>Clamps every numeric field into its legal range and replaces NaN/Infinity with defaults.</summary>
        public void Clamp()
        {
            MouseSensitivity = float.IsFinite(MouseSensitivity)
                ? Math.Clamp(MouseSensitivity, MinSensitivity, MaxSensitivity)
                : DefaultSensitivity;
            MasterVolume = float.IsFinite(MasterVolume)
                ? Math.Clamp(MasterVolume, MinVolume, MaxVolume)
                : DefaultVolume;
            if (Array.IndexOf(FpsCapChoices, FpsCap) < 0) FpsCap = DefaultFpsCap;
        }

        /// <summary>The choice after <paramref name="current"/> in <see cref="FpsCapChoices"/> (wraps; unknown values go to Unlimited).</summary>
        public static int NextFpsCap(int current, int direction = 1)
        {
            int i = Array.IndexOf(FpsCapChoices, current);
            int n = FpsCapChoices.Length;
            if (i < 0) return DefaultFpsCap;
            return FpsCapChoices[((i + direction) % n + n) % n];
        }

        /// <summary>"Unlimited" for 0, otherwise the number, e.g. "30".</summary>
        public static string FpsCapLabel(int fpsCap) => fpsCap <= 0 ? "Unlimited" : fpsCap.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public string ToJson()
        {
            Clamp();
            using var stream = new MemoryStream();
            using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteNumber("version", CurrentVersion);
                w.WriteNumber("mouseSensitivity", MathF.Round(MouseSensitivity, 3));
                w.WriteBoolean("invertY", InvertY);
                w.WriteNumber("masterVolume", MathF.Round(MasterVolume, 3));
                w.WriteBoolean("fullscreen", Fullscreen);
                w.WriteNumber("fpsCap", FpsCap);
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        /// <summary>
        /// Reads settings JSON; missing fields keep defaults and out-of-range numbers clamp.
        /// Throws <see cref="FormatException"/> on invalid JSON or a non-object root.
        /// </summary>
        public static GameSettings FromJson(string json)
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json); }
            catch (JsonException e) { throw new FormatException("settings: " + e.Message, e); }
            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    throw new FormatException("settings: not a JSON object");
                var settings = Defaults();
                settings.MouseSensitivity = Float(root, "mouseSensitivity", DefaultSensitivity);
                settings.InvertY = Bool(root, "invertY", false);
                settings.MasterVolume = Float(root, "masterVolume", DefaultVolume);
                settings.Fullscreen = Bool(root, "fullscreen", false);
                settings.FpsCap = Int(root, "fpsCap", DefaultFpsCap);
                settings.Clamp();
                return settings;
            }
        }

        private static float Float(JsonElement obj, string name, float fallback)
        {
            if (!obj.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Number) return fallback;
            return v.TryGetSingle(out float n) && float.IsFinite(n) ? n : fallback;
        }

        private static int Int(JsonElement obj, string name, int fallback)
        {
            if (!obj.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Number) return fallback;
            return v.TryGetInt32(out int n) ? n : fallback;
        }

        private static bool Bool(JsonElement obj, string name, bool fallback)
        {
            if (!obj.TryGetProperty(name, out var v)) return fallback;
            return v.ValueKind == JsonValueKind.True || (v.ValueKind != JsonValueKind.False && fallback);
        }
    }

    /// <summary>Persistence seam for <see cref="GameSettings"/>: file on disk in the game, memory in tests and harnesses.</summary>
    public interface ISettingsStore
    {
        string? Read();
        void Write(string json);
        void SetAside();
    }

    /// <summary>Persists <see cref="GameSettings"/> atomically at <c>user://settings.json</c>.</summary>
    public sealed class FileSettingsStore : ISettingsStore
    {
        public string Path { get; }

        public FileSettingsStore(string path) { Path = path; }

        public string? Read() => File.Exists(Path) ? File.ReadAllText(Path) : null;

        public void Write(string json)
        {
            string? dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = Path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, Path, overwrite: true);
        }

        public void SetAside()
        {
            if (File.Exists(Path)) File.Move(Path, Path + ".bad", overwrite: true);
        }
    }

    public sealed class MemorySettingsStore : ISettingsStore
    {
        public string? Json;
        public string? Bad;
        public int Writes;

        public string? Read() => Json;

        public void Write(string json)
        {
            Json = json;
            Writes++;
        }

        public void SetAside()
        {
            Bad = Json;
            Json = null;
        }
    }

    /// <summary>Owns the active <see cref="GameSettings"/>, persists edits, and notifies listeners.</summary>
    public sealed class SettingsTracker
    {
        public GameSettings Settings { get; }
        public ISettingsStore Store { get; }
        public string? SaveProblem { get; private set; }
        public event Action<GameSettings>? Changed;

        public SettingsTracker(GameSettings settings, ISettingsStore store)
        {
            Settings = settings;
            Settings.Clamp();
            Store = store;
        }

        /// <summary>
        /// Loads stored settings or returns defaults if missing. Corrupt or unreadable data is
        /// set aside (never crashing boot) and defaults are returned with <paramref name="problem"/> set.
        /// </summary>
        public static GameSettings LoadOrDefault(ISettingsStore store, out string? problem)
        {
            problem = null;
            try
            {
                string? json = store.Read();
                if (json != null) return GameSettings.FromJson(json);
            }
            catch (Exception e) when (e is FormatException || e is IOException || e is UnauthorizedAccessException)
            {
                problem = e.Message;
                try { store.SetAside(); }
                catch (Exception aside) when (aside is IOException || aside is UnauthorizedAccessException) { problem += "; " + aside.Message; }
            }
            return GameSettings.Defaults();
        }

        public void Update(Action<GameSettings> edit)
        {
            edit(Settings);
            Settings.Clamp();
            Save();
            Changed?.Invoke(Settings);
        }

        public void ResetDefaults()
        {
            Settings.ResetDefaults();
            Save();
            Changed?.Invoke(Settings);
        }

        public void Save()
        {
            try
            {
                Store.Write(Settings.ToJson());
                SaveProblem = null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                SaveProblem = e.Message;
            }
        }
    }
}
