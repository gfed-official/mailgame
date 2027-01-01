using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace PerformativeMail.Client.Meta
{
    /// <summary>Graphics quality presets offered in Settings; Custom is shown when individual toggles diverge.</summary>
    public enum GraphicsPreset
    {
        Low,
        Medium,
        High,
        Ultra,
        Custom,
    }

    /// <summary>Post-processing tonemapper choices (AgX is the photoreal default).</summary>
    public enum TonemapChoice
    {
        AgX,
        Filmic,
    }

    /// <summary>
    /// Renderer- and CLI-aware graphics settings resolved for live application to <c>Atmosphere</c>,
    /// <c>Shaders</c>, and viewport MSAA without mutating the user's persisted <see cref="GraphicsSettings"/>.
    /// </summary>
    public readonly record struct EffectiveGraphics(
        GraphicsPreset QualityTier,
        bool IsForwardPlus,
        bool ForceLow,
        bool SunShadows,
        bool SkyAmbient,
        bool WaterReflections,
        bool TownPbrTextures,
        bool Ssao,
        bool Glow,
        TonemapChoice Tonemap,
        bool Ssr,
        bool Ssil,
        bool VolumetricFog,
        bool Msaa)
    {
        /// <summary>Alias for <see cref="QualityTier"/> (guaranteed to be Low, Medium, High, or Ultra).</summary>
        public GraphicsPreset Tier => QualityTier;

        /// <summary>Whether photoreal PBR surface textures are enabled across terrain, buildings, and props.</summary>
        public bool PbrTextures => TownPbrTextures;

        /// <summary>True when forced into Low/Cheap mode (via --low/llvmpipe) or using the Low tier.</summary>
        public bool IsLow => ForceLow || QualityTier == GraphicsPreset.Low;
    }

    /// <summary>
    /// User-configurable client graphics settings (GFX-UI1 / GFX-P1 / GFX-P2 / GFX-R2 / GFX-L2 / GFX-L3).
    /// Pure C# (no Godot dependency) so it persists in <c>user://settings.json</c> and can be unit tested directly.
    /// </summary>
    public sealed class GraphicsSettings
    {
        public static readonly GraphicsPreset[] PresetChoices =
        {
            GraphicsPreset.Low,
            GraphicsPreset.Medium,
            GraphicsPreset.High,
            GraphicsPreset.Ultra,
        };

        public static readonly TonemapChoice[] TonemapChoices =
        {
            TonemapChoice.AgX,
            TonemapChoice.Filmic,
        };

        public const GraphicsPreset DefaultPreset = GraphicsPreset.High;
        public const TonemapChoice DefaultTonemap = TonemapChoice.AgX;

        private GraphicsPreset _preset = DefaultPreset;
        private bool _sunShadows = true;
        private bool _skyAmbient = true;
        private bool _waterReflections = true;
        private bool _townPbrTextures = true;
        private bool _ssao = true;
        private bool _glow = true;
        private TonemapChoice _tonemap = DefaultTonemap;
        private bool _ssr = true;
        private bool _ssil = true;
        private bool _volumetricFog;

        /// <summary>
        /// Active quality preset. Setting Low/Medium/High/Ultra applies that preset's canonical toggle values;
        /// setting Custom keeps current toggles. Changing any individual option automatically syncs this property.
        /// </summary>
        public GraphicsPreset Preset
        {
            get => _preset;
            set => ApplyPreset(value);
        }

        public bool SunShadows { get => _sunShadows; set { _sunShadows = value; SyncPreset(); } }
        public bool SkyAmbient { get => _skyAmbient; set { _skyAmbient = value; SyncPreset(); } }
        public bool WaterReflections { get => _waterReflections; set { _waterReflections = value; SyncPreset(); } }
        /// <summary>
        /// Photoreal PBR surface textures across terrain, buildings, and props.
        /// Persisted under the legacy <c>"townPbrTextures"</c> JSON key so existing <c>settings.json</c> files load seamlessly.
        /// </summary>
        public bool TownPbrTextures { get => _townPbrTextures; set { _townPbrTextures = value; SyncPreset(); } }
        /// <summary>Alias for <see cref="TownPbrTextures"/> covering all PBR surfaces game-wide.</summary>
        public bool PbrTextures { get => TownPbrTextures; set => TownPbrTextures = value; }
        public bool Ssao { get => _ssao; set { _ssao = value; SyncPreset(); } }
        public bool Glow { get => _glow; set { _glow = value; SyncPreset(); } }

        public TonemapChoice Tonemap
        {
            get => _tonemap;
            set
            {
                _tonemap = IsValidTonemap(value) ? value : DefaultTonemap;
                SyncPreset();
            }
        }

        /// <summary>Screen-space reflections (Forward+ only).</summary>
        public bool Ssr { get => _ssr; set { _ssr = value; SyncPreset(); } }
        /// <summary>Screen-space indirect lighting (Forward+ only).</summary>
        public bool Ssil { get => _ssil; set { _ssil = value; SyncPreset(); } }
        /// <summary>Volumetric sun haze and lamp halos (Forward+ only).</summary>
        public bool VolumetricFog { get => _volumetricFog; set { _volumetricFog = value; SyncPreset(); } }

        public static GraphicsSettings Defaults() => ForPreset(DefaultPreset);

        public static GraphicsSettings ForPreset(GraphicsPreset preset)
        {
            var g = new GraphicsSettings();
            g.ApplyPreset(preset == GraphicsPreset.Custom ? DefaultPreset : preset);
            return g;
        }

        public void ResetDefaults() => ApplyPreset(DefaultPreset);

        /// <summary>Applies a canonical preset's toggle values (or marks Custom when <see cref="GraphicsPreset.Custom"/> is passed).</summary>
        public void ApplyPreset(GraphicsPreset preset)
        {
            switch (preset)
            {
                case GraphicsPreset.Low:
                    _preset = GraphicsPreset.Low;
                    _sunShadows = false;
                    _skyAmbient = false;
                    _waterReflections = false;
                    _townPbrTextures = false;
                    _ssao = false;
                    _glow = false;
                    _tonemap = DefaultTonemap;
                    _ssr = false;
                    _ssil = false;
                    _volumetricFog = false;
                    break;
                case GraphicsPreset.Medium:
                    _preset = GraphicsPreset.Medium;
                    _sunShadows = true;
                    _skyAmbient = true;
                    _waterReflections = true;
                    _townPbrTextures = true;
                    _ssao = true;
                    _glow = true;
                    _tonemap = DefaultTonemap;
                    _ssr = false;
                    _ssil = false;
                    _volumetricFog = false;
                    break;
                case GraphicsPreset.High:
                    _preset = GraphicsPreset.High;
                    _sunShadows = true;
                    _skyAmbient = true;
                    _waterReflections = true;
                    _townPbrTextures = true;
                    _ssao = true;
                    _glow = true;
                    _tonemap = DefaultTonemap;
                    _ssr = true;
                    _ssil = true;
                    _volumetricFog = false;
                    break;
                case GraphicsPreset.Ultra:
                    _preset = GraphicsPreset.Ultra;
                    _sunShadows = true;
                    _skyAmbient = true;
                    _waterReflections = true;
                    _townPbrTextures = true;
                    _ssao = true;
                    _glow = true;
                    _tonemap = DefaultTonemap;
                    _ssr = true;
                    _ssil = true;
                    _volumetricFog = true;
                    break;
                case GraphicsPreset.Custom:
                    _preset = GraphicsPreset.Custom;
                    break;
                default:
                    ApplyPreset(DefaultPreset);
                    break;
            }
        }

        /// <summary>Matches the current toggle values to a canonical preset, or sets <see cref="GraphicsPreset.Custom"/>.</summary>
        public void SyncPreset()
        {
            if (_tonemap != DefaultTonemap)
            {
                _preset = GraphicsPreset.Custom;
                return;
            }
            if (!_sunShadows && !_skyAmbient && !_waterReflections && !_townPbrTextures && !_ssao && !_glow && !_ssr && !_ssil && !_volumetricFog)
            {
                _preset = GraphicsPreset.Low;
                return;
            }
            if (_sunShadows && _skyAmbient && _waterReflections && _townPbrTextures && _ssao && _glow)
            {
                if (!_ssr && !_ssil && !_volumetricFog) { _preset = GraphicsPreset.Medium; return; }
                if (_ssr && _ssil && !_volumetricFog) { _preset = GraphicsPreset.High; return; }
                if (_ssr && _ssil && _volumetricFog) { _preset = GraphicsPreset.Ultra; return; }
            }
            _preset = GraphicsPreset.Custom;
        }

        public void Clamp()
        {
            if (!IsValidTonemap(_tonemap)) _tonemap = DefaultTonemap;
            SyncPreset();
        }

        public GraphicsSettings Clone() => new GraphicsSettings
        {
            _preset = _preset,
            _sunShadows = _sunShadows,
            _skyAmbient = _skyAmbient,
            _waterReflections = _waterReflections,
            _townPbrTextures = _townPbrTextures,
            _ssao = _ssao,
            _glow = _glow,
            _tonemap = _tonemap,
            _ssr = _ssr,
            _ssil = _ssil,
            _volumetricFog = _volumetricFog,
        };

        /// <summary>
        /// Resolves effective runtime settings for the active renderer and CLI flags without mutating saved preferences.
        /// When <paramref name="forceLow"/> is true (--low / llvmpipe), all effects are forced to Low.
        /// When <paramref name="isForwardPlus"/> is false (Compatibility), SSR, SSIL, and Volumetric Fog are clamped off.
        /// </summary>
        public EffectiveGraphics ResolveEffective(bool isForwardPlus, bool forceLow)
        {
            if (forceLow)
            {
                return new EffectiveGraphics(
                    QualityTier: GraphicsPreset.Low,
                    IsForwardPlus: isForwardPlus,
                    ForceLow: true,
                    SunShadows: false,
                    SkyAmbient: false,
                    WaterReflections: false,
                    TownPbrTextures: false,
                    Ssao: false,
                    Glow: false,
                    Tonemap: DefaultTonemap,
                    Ssr: false,
                    Ssil: false,
                    VolumetricFog: false,
                    Msaa: false);
            }

            bool ssr = isForwardPlus && _ssr;
            bool ssil = isForwardPlus && _ssil;
            bool volumetricFog = isForwardPlus && _volumetricFog;

            GraphicsPreset tier;
            if (_preset != GraphicsPreset.Custom && IsCanonicalPreset(_preset))
            {
                tier = _preset;
            }
            else if (volumetricFog)
            {
                tier = GraphicsPreset.Ultra;
            }
            else if (ssr || ssil)
            {
                tier = GraphicsPreset.High;
            }
            else if (_sunShadows || _skyAmbient || _waterReflections || _townPbrTextures || _ssao || _glow)
            {
                tier = GraphicsPreset.Medium;
            }
            else
            {
                tier = GraphicsPreset.Low;
            }

            bool msaa = tier != GraphicsPreset.Low;
            return new EffectiveGraphics(
                QualityTier: tier,
                IsForwardPlus: isForwardPlus,
                ForceLow: false,
                SunShadows: _sunShadows,
                SkyAmbient: _skyAmbient,
                WaterReflections: _waterReflections,
                TownPbrTextures: _townPbrTextures,
                Ssao: _ssao,
                Glow: _glow,
                Tonemap: IsValidTonemap(_tonemap) ? _tonemap : DefaultTonemap,
                Ssr: ssr,
                Ssil: ssil,
                VolumetricFog: volumetricFog,
                Msaa: msaa);
        }

        /// <summary>Cycles Low / Medium / High / Ultra (wraps). From Custom, goes to High (+) or Medium (-).</summary>
        public static GraphicsPreset NextPreset(GraphicsPreset current, int direction = 1)
        {
            int i = Array.IndexOf(PresetChoices, current);
            int n = PresetChoices.Length;
            if (i < 0) return direction < 0 ? GraphicsPreset.Medium : DefaultPreset;
            return PresetChoices[((i + direction) % n + n) % n];
        }

        public static string PresetLabel(GraphicsPreset preset) => preset switch
        {
            GraphicsPreset.Low => "Low",
            GraphicsPreset.Medium => "Medium",
            GraphicsPreset.High => "High",
            GraphicsPreset.Ultra => "Ultra",
            GraphicsPreset.Custom => "Custom",
            _ => "High",
        };

        /// <summary>Cycles AgX / Filmic (wraps; unknown values go to AgX).</summary>
        public static TonemapChoice NextTonemap(TonemapChoice current, int direction = 1)
        {
            int i = Array.IndexOf(TonemapChoices, current);
            int n = TonemapChoices.Length;
            if (i < 0) return DefaultTonemap;
            return TonemapChoices[((i + direction) % n + n) % n];
        }

        public static string TonemapLabel(TonemapChoice choice) => choice switch
        {
            TonemapChoice.AgX => "AgX",
            TonemapChoice.Filmic => "Filmic",
            _ => "AgX",
        };

        internal void WriteJson(Utf8JsonWriter w)
        {
            Clamp();
            w.WriteStartObject();
            w.WriteString("preset", PresetLabel(_preset));
            w.WriteBoolean("sunShadows", _sunShadows);
            w.WriteBoolean("skyAmbient", _skyAmbient);
            w.WriteBoolean("waterReflections", _waterReflections);
            w.WriteBoolean("townPbrTextures", _townPbrTextures);
            w.WriteBoolean("ssao", _ssao);
            w.WriteBoolean("glow", _glow);
            w.WriteString("tonemap", TonemapLabel(_tonemap));
            w.WriteBoolean("ssr", _ssr);
            w.WriteBoolean("ssil", _ssil);
            w.WriteBoolean("volumetricFog", _volumetricFog);
            w.WriteEndObject();
        }

        internal static GraphicsSettings FromJsonElement(JsonElement obj)
        {
            var g = Defaults();
            if (obj.ValueKind != JsonValueKind.Object) return g;

            // Start from the declared preset if present so partial JSON inherits that preset's baseline.
            if (obj.TryGetProperty("preset", out var pVal) && pVal.ValueKind == JsonValueKind.String
                && TryParsePreset(pVal.GetString(), out var parsedPreset)
                && parsedPreset != GraphicsPreset.Custom)
            {
                g.ApplyPreset(parsedPreset);
            }

            if (TryGetBool(obj, "sunShadows", out bool sunShadows)) g._sunShadows = sunShadows;
            if (TryGetBool(obj, "skyAmbient", out bool skyAmbient)) g._skyAmbient = skyAmbient;
            if (TryGetBool(obj, "waterReflections", out bool waterReflections)) g._waterReflections = waterReflections;
            if (TryGetBool(obj, "townPbrTextures", out bool townPbrTextures)) g._townPbrTextures = townPbrTextures;
            if (TryGetBool(obj, "ssao", out bool ssao)) g._ssao = ssao;
            if (TryGetBool(obj, "glow", out bool glow)) g._glow = glow;
            if (obj.TryGetProperty("tonemap", out var tVal) && tVal.ValueKind == JsonValueKind.String
                && TryParseTonemap(tVal.GetString(), out var parsedTonemap))
            {
                g._tonemap = parsedTonemap;
            }
            if (TryGetBool(obj, "ssr", out bool ssr)) g._ssr = ssr;
            if (TryGetBool(obj, "ssil", out bool ssil)) g._ssil = ssil;
            if (TryGetBool(obj, "volumetricFog", out bool volumetricFog)) g._volumetricFog = volumetricFog;

            g.Clamp();
            return g;
        }

        private static bool IsCanonicalPreset(GraphicsPreset preset) =>
            preset == GraphicsPreset.Low || preset == GraphicsPreset.Medium
            || preset == GraphicsPreset.High || preset == GraphicsPreset.Ultra;

        private static bool IsValidTonemap(TonemapChoice choice) =>
            choice == TonemapChoice.AgX || choice == TonemapChoice.Filmic;

        private static bool TryParsePreset(string? text, out GraphicsPreset preset)
        {
            if (string.Equals(text, "Low", StringComparison.OrdinalIgnoreCase)) { preset = GraphicsPreset.Low; return true; }
            if (string.Equals(text, "Medium", StringComparison.OrdinalIgnoreCase)) { preset = GraphicsPreset.Medium; return true; }
            if (string.Equals(text, "High", StringComparison.OrdinalIgnoreCase)) { preset = GraphicsPreset.High; return true; }
            if (string.Equals(text, "Ultra", StringComparison.OrdinalIgnoreCase)) { preset = GraphicsPreset.Ultra; return true; }
            if (string.Equals(text, "Custom", StringComparison.OrdinalIgnoreCase)) { preset = GraphicsPreset.Custom; return true; }
            preset = DefaultPreset;
            return false;
        }

        private static bool TryParseTonemap(string? text, out TonemapChoice choice)
        {
            if (string.Equals(text, "AgX", StringComparison.OrdinalIgnoreCase)) { choice = TonemapChoice.AgX; return true; }
            if (string.Equals(text, "Filmic", StringComparison.OrdinalIgnoreCase)) { choice = TonemapChoice.Filmic; return true; }
            choice = DefaultTonemap;
            return false;
        }

        private static bool TryGetBool(JsonElement obj, string name, out bool value)
        {
            if (obj.TryGetProperty(name, out var v))
            {
                if (v.ValueKind == JsonValueKind.True) { value = true; return true; }
                if (v.ValueKind == JsonValueKind.False) { value = false; return true; }
            }
            value = false;
            return false;
        }
    }

    /// <summary>
    /// User-configurable client settings shared by the Main Menu and Pause Menu (doc 09 §2.1, §2.12).
    /// Stored separately from <see cref="MetaProfile"/> at <c>user://settings.json</c> so machine
    /// display/audio/mouse/graphics settings stay decoupled from progression data.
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
        public float MusicVolume = DefaultVolume;
        public float EffectsVolume = DefaultVolume;
        public bool Fullscreen;
        /// <summary>Client frame-rate cap for <c>Engine.MaxFps</c>; 0 is Unlimited.</summary>
        public int FpsCap = DefaultFpsCap;
        /// <summary>Client graphics preset and individual rendering toggles.</summary>
        public GraphicsSettings Graphics = GraphicsSettings.Defaults();

        public static GameSettings Defaults() => new GameSettings();

        public void ResetDefaults()
        {
            MouseSensitivity = DefaultSensitivity;
            InvertY = false;
            MasterVolume = MusicVolume = EffectsVolume = DefaultVolume;
            Fullscreen = false;
            FpsCap = DefaultFpsCap;
            Graphics ??= GraphicsSettings.Defaults();
            Graphics.ResetDefaults();
        }

        public GameSettings Clone() => new GameSettings
        {
            MouseSensitivity = MouseSensitivity,
            InvertY = InvertY,
            MasterVolume = MasterVolume,
            MusicVolume = MusicVolume,
            EffectsVolume = EffectsVolume,
            Fullscreen = Fullscreen,
            FpsCap = FpsCap,
            Graphics = (Graphics ?? GraphicsSettings.Defaults()).Clone(),
        };

        /// <summary>Resolves renderer- and CLI-aware graphics settings without mutating this instance.</summary>
        public EffectiveGraphics ResolveEffective(bool isForwardPlus, bool forceLow) =>
            (Graphics ?? GraphicsSettings.Defaults()).ResolveEffective(isForwardPlus, forceLow);

        /// <summary>Clamps every numeric field into its legal range and replaces NaN/Infinity with defaults.</summary>
        public void Clamp()
        {
            MouseSensitivity = float.IsFinite(MouseSensitivity)
                ? Math.Clamp(MouseSensitivity, MinSensitivity, MaxSensitivity)
                : DefaultSensitivity;
            MasterVolume = Volume(MasterVolume);
            MusicVolume = Volume(MusicVolume);
            EffectsVolume = Volume(EffectsVolume);
            if (Array.IndexOf(FpsCapChoices, FpsCap) < 0) FpsCap = DefaultFpsCap;
            Graphics ??= GraphicsSettings.Defaults();
            Graphics.Clamp();
        }

        private static float Volume(float v) => float.IsFinite(v) ? Math.Clamp(v, MinVolume, MaxVolume) : DefaultVolume;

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
                w.WriteNumber("musicVolume", MathF.Round(MusicVolume, 3));
                w.WriteNumber("effectsVolume", MathF.Round(EffectsVolume, 3));
                w.WriteBoolean("fullscreen", Fullscreen);
                w.WriteNumber("fpsCap", FpsCap);
                w.WritePropertyName("graphics");
                Graphics.WriteJson(w);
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
                settings.MusicVolume = Float(root, "musicVolume", DefaultVolume);
                settings.EffectsVolume = Float(root, "effectsVolume", DefaultVolume);
                settings.Fullscreen = Bool(root, "fullscreen", false);
                settings.FpsCap = Int(root, "fpsCap", DefaultFpsCap);
                if (root.TryGetProperty("graphics", out var gfx))
                    settings.Graphics = GraphicsSettings.FromJsonElement(gfx);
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
