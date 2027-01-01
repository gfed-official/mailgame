using System;
using Godot;
using PerformativeMail.Client.Meta;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// Packed 2-texture terrain/detail material set: 1024x1024 sRGB JPEG albedo + 1024x1024 linear
    /// RGBA WebP detail map (R = normal.x, G = normal.y, B = roughness, A = AO).
    /// </summary>
    public sealed class TerrainDetailSet
    {
        public Texture2D? Albedo { get; }
        public Texture2D? Detail { get; }
        public bool IsComplete => Albedo != null && Detail != null;

        public TerrainDetailSet(Texture2D? albedo, Texture2D? detail)
        {
            Albedo = albedo;
            Detail = detail;
        }

        internal static TerrainDetailSet From(PackedDetailTextures<Texture2D> packed) =>
            new TerrainDetailSet(packed.Albedo, packed.Detail);
    }

    /// <summary>
    /// Reusable packed 3-texture PBR material set scaffold for non-terrain surfaces (PRs GFX-010b–d):
    /// sRGB albedo + OpenGL (+Y) normal + linear ORM (R = AO, G = roughness, B = metallic).
    /// </summary>
    public sealed class PbrOrmSet
    {
        public Texture2D? Albedo { get; }
        public Texture2D? Normal { get; }
        public Texture2D? Orm { get; }
        public bool IsComplete => Albedo != null && Normal != null && Orm != null;

        public PbrOrmSet(Texture2D? albedo, Texture2D? normal, Texture2D? orm)
        {
            Albedo = albedo;
            Normal = normal;
            Orm = orm;
        }

        internal static PbrOrmSet From(PackedOrmTextures<Texture2D> packed) =>
            new PbrOrmSet(packed.Albedo, packed.Normal, packed.Orm);
    }

    /// <summary>
    /// Shared client PBR texture library and live material registry (GFX-010a):
    /// loads and session-caches packed terrain detail sets (<see cref="TerrainDetailSet"/>) and
    /// ORM sets (<see cref="PbrOrmSet"/>), degrades cleanly to procedural parameters when any texture
    /// is missing, and pushes runtime <see cref="PbrRenderConfig"/> updates to all live registered
    /// <see cref="ShaderMaterial"/> instances as well as materials created afterwards.
    /// </summary>
    public static class PbrMaterials
    {
        // Constant res:// paths so Godot's export dependency scan detects every shipped texture.
        public const string GrassAlbedoPath = "res://assets/textures/grass/grass_albedo.jpg";
        public const string GrassDetailPath = "res://assets/textures/grass/grass_detail.webp";
        public const string DirtAlbedoPath = "res://assets/textures/dirt/dirt_albedo.jpg";
        public const string DirtDetailPath = "res://assets/textures/dirt/dirt_detail.webp";
        public const string PathsAlbedoPath = "res://assets/textures/paths/paths_albedo.jpg";
        public const string PathsDetailPath = "res://assets/textures/paths/paths_detail.webp";
        public const string RockAlbedoPath = "res://assets/textures/rock/rock_albedo.jpg";
        public const string RockDetailPath = "res://assets/textures/rock/rock_detail.webp";
        public const string SandAlbedoPath = "res://assets/textures/sand/sand_albedo.jpg";
        public const string SandDetailPath = "res://assets/textures/sand/sand_detail.webp";
        public const string ForestFloorAlbedoPath = "res://assets/textures/forest_floor/forest_floor_albedo.jpg";
        public const string ForestFloorDetailPath = "res://assets/textures/forest_floor/forest_floor_detail.webp";

        private static readonly PbrTextureCache<Texture2D> TextureCache = new(
            loader: LoadTextureSafe,
            onMissing: path => GD.PushWarning($"[pbr] missing texture '{path}'; degrading affected material to procedural fallback"));

        private static readonly PbrMaterialRegistry<ShaderMaterial> MaterialRegistry = new(
            isAlive: GodotObject.IsInstanceValid,
            apply: ApplyToMaterial);

        private static TerrainDetailSet? _grass, _dirt, _paths, _rock, _sand, _forestFloor;

        /// <summary>Current effective PBR rendering configuration applied to live and future materials.</summary>
        public static PbrRenderConfig CurrentConfig => MaterialRegistry.Current;

        /// <summary>Number of currently alive registered PBR <see cref="ShaderMaterial"/> instances.</summary>
        public static int LiveMaterialCount => MaterialRegistry.LiveCount;

        public static TerrainDetailSet Grass => _grass ??= LoadTerrainSet("terrain/grass", GrassAlbedoPath, GrassDetailPath);
        public static TerrainDetailSet Dirt => _dirt ??= LoadTerrainSet("terrain/dirt", DirtAlbedoPath, DirtDetailPath);
        public static TerrainDetailSet Paths => _paths ??= LoadTerrainSet("terrain/paths", PathsAlbedoPath, PathsDetailPath);
        public static TerrainDetailSet Rock => _rock ??= LoadTerrainSet("terrain/rock", RockAlbedoPath, RockDetailPath);
        public static TerrainDetailSet Sand => _sand ??= LoadTerrainSet("terrain/sand", SandAlbedoPath, SandDetailPath);
        public static TerrainDetailSet ForestFloor => _forestFloor ??= LoadTerrainSet("terrain/forest_floor", ForestFloorAlbedoPath, ForestFloorDetailPath);

        /// <summary>Loads and caches a packed 2-texture terrain/detail set by key.</summary>
        public static TerrainDetailSet LoadTerrainSet(string key, string albedoPath, string detailPath) =>
            TerrainDetailSet.From(TextureCache.GetOrLoadDetail(key, albedoPath, detailPath));

        /// <summary>Loads and caches a packed 3-texture ORM material set by key (for PRs GFX-010b–d).</summary>
        public static PbrOrmSet LoadOrmSet(string key, string albedoPath, string normalPath, string ormPath) =>
            PbrOrmSet.From(TextureCache.GetOrLoadOrm(key, albedoPath, normalPath, ormPath));

        /// <summary>
        /// Resolves <see cref="PbrRenderConfig"/> from <paramref name="gfx"/> and pushes updated
        /// <c>pbr_enabled</c> and <c>pbr_high_detail</c> uniforms to all live registered materials.
        /// </summary>
        public static PbrRenderConfig ApplyGraphics(EffectiveGraphics gfx)
        {
            var config = PbrRenderConfig.From(gfx);
            MaterialRegistry.Apply(config);
            return config;
        }

        /// <summary>Pushes an explicit <see cref="PbrRenderConfig"/> to all live registered materials.</summary>
        public static void ApplyConfig(PbrRenderConfig config) => MaterialRegistry.Apply(config);

        /// <summary>
        /// Registers a PBR <see cref="ShaderMaterial"/> for live graphics updates and immediately applies
        /// the current effective state (or procedural fallback when <paramref name="texturesComplete"/> is false).
        /// </summary>
        public static ShaderMaterial Register(ShaderMaterial material, bool texturesComplete = true, bool supportsHighDetail = false) =>
            MaterialRegistry.Register(material, texturesComplete, supportsHighDetail);

        /// <summary>
        /// Safely assigns a <see cref="Texture2D"/> shader parameter, releasing the temporary <see cref="Variant"/>
        /// immediately so Godot does not report leaked resources at exit. Returns false if <paramref name="tex"/> is null.
        /// </summary>
        public static bool SetTexture(ShaderMaterial material, string param, Texture2D? tex)
        {
            if (tex == null) return false;
            using Variant v = tex;
            material.SetShaderParameter(param, v);
            return true;
        }

        /// <summary>Binds a packed <see cref="TerrainDetailSet"/> safely and returns true only if both textures are present.</summary>
        public static bool BindDetailSet(ShaderMaterial material, TerrainDetailSet set, string albedoParam, string detailParam)
        {
            bool hasAlbedo = SetTexture(material, albedoParam, set.Albedo);
            bool hasDetail = SetTexture(material, detailParam, set.Detail);
            return hasAlbedo && hasDetail;
        }

        /// <summary>Binds a packed <see cref="PbrOrmSet"/> safely and returns true only if all three textures are present.</summary>
        public static bool BindOrmSet(ShaderMaterial material, PbrOrmSet set, string prefix = "")
        {
            bool hasAlbedo = SetTexture(material, $"{prefix}albedo_tex", set.Albedo);
            bool hasNormal = SetTexture(material, $"{prefix}normal_tex", set.Normal);
            bool hasOrm = SetTexture(material, $"{prefix}orm_tex", set.Orm);
            return hasAlbedo && hasNormal && hasOrm;
        }

        private static Texture2D? LoadTextureSafe(string path)
        {
            if (string.IsNullOrEmpty(path) || !ResourceLoader.Exists(path)) return null;
            return ResourceLoader.Load<Texture2D>(path);
        }

        private static void ApplyToMaterial(ShaderMaterial material, PbrRenderConfig config, bool supportsHighDetail)
        {
            material.SetShaderParameter("pbr_enabled", config.PbrEnabledUniform);
            if (supportsHighDetail)
                material.SetShaderParameter("pbr_high_detail", config.HighDetailUniform);
        }
    }
}
