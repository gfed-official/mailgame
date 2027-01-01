using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client.Meta
{
    /// <summary>
    /// Resolved PBR rendering policy derived from <see cref="EffectiveGraphics"/>.
    /// Pure C# (no Godot dependency) so tier mapping, live updates, and missing-texture fallbacks
    /// can be unit tested directly in <c>PerformativeMail.Net.Tests</c>.
    /// </summary>
    public readonly record struct PbrRenderConfig(
        bool PbrEnabled,
        bool HighDetail,
        bool UseTriplanarRock,
        bool UseAntiTiling)
    {
        /// <summary>All PBR textures disabled (Low, --low, Cheap mode, toggle off, or missing texture fallback).</summary>
        public static readonly PbrRenderConfig Disabled = new(
            PbrEnabled: false,
            HighDetail: false,
            UseTriplanarRock: false,
            UseAntiTiling: false);

        /// <summary>PBR enabled with reduced sampling (Medium tier or Compatibility renderer).</summary>
        public static readonly PbrRenderConfig Reduced = new(
            PbrEnabled: true,
            HighDetail: false,
            UseTriplanarRock: false,
            UseAntiTiling: false);

        /// <summary>Full PBR detail with triplanar cliff rock and anti-tiling (Forward+ High/Ultra).</summary>
        public static readonly PbrRenderConfig Full = new(
            PbrEnabled: true,
            HighDetail: true,
            UseTriplanarRock: true,
            UseAntiTiling: true);

        /// <summary>Shader uniform value for <c>pbr_enabled</c> (1.0 when active, 0.0 when procedural fallback).</summary>
        public float PbrEnabledUniform => PbrEnabled ? 1.0f : 0.0f;

        /// <summary>Shader uniform value for <c>pbr_high_detail</c> (1.0 on Forward+ High/Ultra, 0.0 otherwise).</summary>
        public float HighDetailUniform => HighDetail ? 1.0f : 0.0f;

        /// <summary>
        /// Maps resolved graphics settings into PBR feature flags:
        /// <list type="bullet">
        /// <item><c>PbrEnabled</c>: false on Low, ForceLow, or toggle off; true on Medium/High/Ultra/Custom with toggle on.</item>
        /// <item><c>HighDetail</c>: true on High/Ultra with Forward+ and <c>PbrEnabled</c>; false on Medium, Compatibility, or Low.</item>
        /// <item><c>UseTriplanarRock</c> and <c>UseAntiTiling</c>: follow <c>HighDetail</c>.</item>
        /// </list>
        /// </summary>
        public static PbrRenderConfig From(EffectiveGraphics gfx)
        {
            bool pbrEnabled = !gfx.ForceLow && gfx.QualityTier != GraphicsPreset.Low && gfx.TownPbrTextures;
            bool highDetail = pbrEnabled && gfx.IsForwardPlus
                && (gfx.QualityTier == GraphicsPreset.High || gfx.QualityTier == GraphicsPreset.Ultra);
            return new PbrRenderConfig(
                PbrEnabled: pbrEnabled,
                HighDetail: highDetail,
                UseTriplanarRock: highDetail,
                UseAntiTiling: highDetail);
        }

        /// <summary>Resolves <see cref="PbrRenderConfig"/> directly from user <see cref="GraphicsSettings"/>.</summary>
        public static PbrRenderConfig From(GraphicsSettings settings, bool isForwardPlus, bool forceLow) =>
            From(settings.ResolveEffective(isForwardPlus, forceLow));

        /// <summary>
        /// Degrades cleanly to <see cref="Disabled"/> when a material's required texture maps are missing,
        /// without affecting other materials that loaded cleanly.
        /// </summary>
        public PbrRenderConfig ForMaterial(bool texturesComplete) => texturesComplete ? this : Disabled;
    }

    /// <summary>
    /// Packed 2-texture terrain/detail material set: sRGB albedo + linear RGBA detail map
    /// (R = normal.x, G = normal.y, B = roughness, A = AO).
    /// </summary>
    public sealed class PackedDetailTextures<TTexture> where TTexture : class
    {
        public TTexture? Albedo { get; }
        public TTexture? Detail { get; }
        public bool IsComplete => Albedo != null && Detail != null;

        public PackedDetailTextures(TTexture? albedo, TTexture? detail)
        {
            Albedo = albedo;
            Detail = detail;
        }
    }

    /// <summary>
    /// Packed 3-texture PBR surface set for non-terrain props/buildings/machines (PRs GFX-010b–d):
    /// sRGB albedo + OpenGL (+Y) normal + linear ORM (R = AO, G = roughness, B = metallic).
    /// </summary>
    public sealed class PackedOrmTextures<TTexture> where TTexture : class
    {
        public TTexture? Albedo { get; }
        public TTexture? Normal { get; }
        public TTexture? Orm { get; }
        public bool IsComplete => Albedo != null && Normal != null && Orm != null;

        public PackedOrmTextures(TTexture? albedo, TTexture? normal, TTexture? orm)
        {
            Albedo = albedo;
            Normal = normal;
            Orm = orm;
        }
    }

    /// <summary>
    /// Session cache for packed PBR texture sets (<see cref="PackedDetailTextures{TTexture}"/> and
    /// <see cref="PackedOrmTextures{TTexture}"/>) with missing-texture safety.
    /// </summary>
    public sealed class PbrTextureCache<TTexture> where TTexture : class
    {
        private readonly Func<string, TTexture?> _loader;
        private readonly Action<string>? _onMissing;
        private readonly Dictionary<string, PackedDetailTextures<TTexture>> _detailSets = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PackedOrmTextures<TTexture>> _ormSets = new(StringComparer.Ordinal);

        public PbrTextureCache(Func<string, TTexture?> loader, Action<string>? onMissing = null)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _onMissing = onMissing;
        }

        public int CachedDetailCount => _detailSets.Count;
        public int CachedOrmCount => _ormSets.Count;

        public PackedDetailTextures<TTexture> GetOrLoadDetail(string key, string albedoPath, string detailPath)
        {
            if (_detailSets.TryGetValue(key, out var cached)) return cached;
            var set = new PackedDetailTextures<TTexture>(LoadSafe(albedoPath), LoadSafe(detailPath));
            _detailSets[key] = set;
            return set;
        }

        public PackedOrmTextures<TTexture> GetOrLoadOrm(string key, string albedoPath, string normalPath, string ormPath)
        {
            if (_ormSets.TryGetValue(key, out var cached)) return cached;
            var set = new PackedOrmTextures<TTexture>(LoadSafe(albedoPath), LoadSafe(normalPath), LoadSafe(ormPath));
            _ormSets[key] = set;
            return set;
        }

        public void Clear()
        {
            _detailSets.Clear();
            _ormSets.Clear();
        }

        private TTexture? LoadSafe(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                _onMissing?.Invoke(path ?? "");
                return null;
            }
            TTexture? tex;
            try { tex = _loader(path); }
            catch { tex = null; }
            if (tex == null) _onMissing?.Invoke(path);
            return tex;
        }
    }

    /// <summary>
    /// Tracks live PBR materials via weak references, updates every live material when effective graphics
    /// change at runtime, applies the current config to materials registered afterwards, and forces
    /// materials with missing textures onto the procedural fallback path.
    /// </summary>
    public sealed class PbrMaterialRegistry<TMaterial> where TMaterial : class
    {
        private struct Entry
        {
            public WeakReference<TMaterial> Reference;
            public bool TexturesComplete;
            public bool SupportsHighDetail;
        }

        private readonly Func<TMaterial, bool> _isAlive;
        private readonly Action<TMaterial, PbrRenderConfig, bool> _apply;
        private readonly List<Entry> _entries = new();

        public PbrRenderConfig Current { get; private set; } = PbrRenderConfig.Full;

        public PbrMaterialRegistry(Func<TMaterial, bool> isAlive, Action<TMaterial, PbrRenderConfig, bool> apply)
        {
            _isAlive = isAlive ?? throw new ArgumentNullException(nameof(isAlive));
            _apply = apply ?? throw new ArgumentNullException(nameof(apply));
        }

        /// <summary>Number of currently alive registered materials.</summary>
        public int LiveCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].Reference.TryGetTarget(out var m) && _isAlive(m)) count++;
                }
                return count;
            }
        }

        /// <summary>
        /// Registers a material and immediately applies the current <see cref="PbrRenderConfig"/>
        /// (or <see cref="PbrRenderConfig.Disabled"/> when <paramref name="texturesComplete"/> is false).
        /// </summary>
        public TMaterial Register(TMaterial material, bool texturesComplete = true, bool supportsHighDetail = false)
        {
            if (material == null) throw new ArgumentNullException(nameof(material));
            _apply(material, Current.ForMaterial(texturesComplete), supportsHighDetail);

            int write = 0;
            bool updated = false;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Reference.TryGetTarget(out var existing) && _isAlive(existing))
                {
                    if (ReferenceEquals(existing, material))
                    {
                        var entry = _entries[i];
                        entry.TexturesComplete = texturesComplete;
                        entry.SupportsHighDetail = supportsHighDetail;
                        _entries[write++] = entry;
                        updated = true;
                    }
                    else
                    {
                        _entries[write++] = _entries[i];
                    }
                }
            }
            if (write < _entries.Count) _entries.RemoveRange(write, _entries.Count - write);
            if (!updated)
            {
                _entries.Add(new Entry
                {
                    Reference = new WeakReference<TMaterial>(material),
                    TexturesComplete = texturesComplete,
                    SupportsHighDetail = supportsHighDetail,
                });
            }
            return material;
        }

        /// <summary>Updates <see cref="Current"/> and pushes effective uniforms to every live registered material.</summary>
        public void Apply(PbrRenderConfig config)
        {
            Current = config;
            int write = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Reference.TryGetTarget(out var material) && _isAlive(material))
                {
                    var entry = _entries[i];
                    _apply(material, config.ForMaterial(entry.TexturesComplete), entry.SupportsHighDetail);
                    _entries[write++] = entry;
                }
            }
            if (write < _entries.Count) _entries.RemoveRange(write, _entries.Count - write);
        }

        public void Clear() => _entries.Clear();
    }

    /// <summary>
    /// Shared terrain cliff-rock slope policy tying <c>Shaders.Ground</c> and outer-island greenery
    /// placement directly to <see cref="IslandTerrain.CliffSlopeCm"/> (140 cm over 2 m = 0.70 / 700‰, ~35°).
    /// Pure C# (no Godot dependency) so shader thresholds, upland dirt fallback for non-cliff
    /// <see cref="Biome.Rocky"/> tiles, and cliff-tree exclusion are directly unit-testable.
    /// </summary>
    public static class TerrainCliffRock
    {
        /// <summary>Walkable / cliff slope threshold as rise/run (<c>0.70</c>, matching <see cref="IslandTerrain.CliffSlopeCm"/>).</summary>
        public const float CliffGrade = IslandTerrain.CliffSlopeCm / (SimConstants.TileSize * 100f);

        /// <summary>
        /// Upward normal Y at the exact sim <c>IsCliff</c> threshold:
        /// <c>cos(atan(0.70)) = 1 / sqrt(1.49) ≈ 0.8192</c>.
        /// Slopes with <c>ng.y &gt;= CliffNormalY</c> (&lt;= 35°) always yield zero rock weight.
        /// </summary>
        public const float CliffNormalY = 0.8192f;

        /// <summary>Normal Y at which cliff rock reaches full weight (~44°–46° with noise).</summary>
        public const float FullRockNormalY = 0.72f;

        /// <summary>Positive-only noise amplitude breaking up cliff edges strictly on the steep (&gt; 35°) side.</summary>
        public const float NoiseAmplitude = 0.03f;

        /// <summary>
        /// Evaluates the exact cliff rock mask used by <c>Shaders.Ground</c> (both PBR and Low/procedural paths):
        /// <c>1.0 - smoothstep(FullRockNormalY, CliffNormalY, ngY + clamp(noise, 0, 1) * NoiseAmplitude)</c>.
        /// </summary>
        public static float EvaluateRockMask(float ngY, float noise01)
        {
            float n = Math.Clamp(noise01, 0f, 1f);
            float t = Math.Clamp((ngY + n * NoiseAmplitude - FullRockNormalY) / (CliffNormalY - FullRockNormalY), 0f, 1f);
            return 1f - t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Evaluates the non-cliff upland dirt blend weight used on <see cref="Biome.Rocky"/> ground
        /// instead of rock texture so highland trees and boulders stand on natural dirt/grass soil.
        /// </summary>
        public static float EvaluateUplandDirtMask(float rockyBiomeChannel, float noise01, float macro01, float wildWeight, float clearOfPathsAndBeach)
        {
            float t = Math.Clamp((rockyBiomeChannel + (noise01 - 0.5f) * 0.3f - 0.35f) / 0.40f, 0f, 1f);
            float biomeSmooth = t * t * (3f - 2f * t);
            float patch = 0.24f + (0.58f - 0.24f) * Math.Clamp(macro01, 0f, 1f);
            return biomeSmooth * patch * Math.Clamp(wildWeight, 0f, 1f) * Math.Clamp(clearOfPathsAndBeach, 0f, 1f);
        }

        /// <summary>
        /// True when any half-step slope around a candidate outer-island greenery position exceeds
        /// <see cref="CliffGrade"/> (<c>0.70</c>), matching <see cref="PlayableRelief.TileHasSlopeAboveCm"/>
        /// so decorative outer-island trees and bushes never spawn on rock cliff faces.
        /// </summary>
        public static bool IsCliffSlope(float hCenter, float hPlusX, float hMinusX, float hPlusZ, float hMinusZ, float stepM)
        {
            if (stepM <= 0f) return false;
            float invStep = 1f / stepM;
            float maxDx = MathF.Max(MathF.Abs(hPlusX - hCenter), MathF.Abs(hCenter - hMinusX)) * invStep;
            float maxDz = MathF.Max(MathF.Abs(hPlusZ - hCenter), MathF.Abs(hCenter - hMinusZ)) * invStep;
            return maxDx * maxDx + maxDz * maxDz > CliffGrade * CliffGrade;
        }
    }
}
