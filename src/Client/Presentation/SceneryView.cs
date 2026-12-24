using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// Draws the map's props (<see cref="Scenery"/>): 5-species realistic trees (oak, maple, birch,
    /// pine, spruce, and fruiting orchard apples), woodland ferns and flowering/berry shrubs, boulders,
    /// red street lamps with glowing lanterns, benches, white picket fences and flowers.
    /// </summary>
    public static class SceneryView
    {
        // GFX-004c: 5-species realistic foliage pack (plus fruiting orchard apple variants).
        private const string BirchView = "prop.birch_01";
        private const string MapleView = "prop.maple_01";
        private const string PineView = "prop.pine_01";
        private const string SpruceView = "prop.spruce_01";
        private static readonly string[] AppleViews = { "prop.apple_01", "prop.apple_02" };
        private static readonly string[] OakViews = { "prop.oak_01", "prop.oak_02" };
        private static readonly string[] FernViews = { "prop.fern_01", "prop.fern_02" };
        private static readonly string[] ShrubViews = { "prop.shrub_01", "prop.shrub_02" };

        // Legacy fallback views kept intact if any new asset is unavailable.
        private static readonly string[] TreeViews = { "prop.tree_01", "prop.tree_02", "prop.tree_03" };
        private static readonly string[] BushViews = { "prop.bush_01", "prop.bush_02", "prop.bush_03" };
        private static readonly string[] BoulderViews = { "prop.boulder_01", "prop.boulder_02" };
        private static readonly string[] FlowerViews = { "prop.flower_01", "prop.flower_02" };
        private const string TreeStumpView = "prop.tree_stump";
        private const string BenchView = "prop.bench";
        private const string LampPostView = "prop.lamp_post";
        private const float LampPostLanternHeight = 3.28f;
        private const float DefaultFoliageNormalStrength = 0.45f;
        private const float DefaultFoliageAlphaScissor = 0.38f;

        private static readonly Color[] Leaves = { new Color("1f4f1c"), new Color("2a5c1e"), new Color("1c4a26") };
        private static readonly Color[] LeafTips = { new Color("5f9a30"), new Color("78a636"), new Color("4f8f3a") };
        private static readonly Color[] Petals = { new Color("ffd23f"), new Color("fff4e0"), new Color("ff8fa3"), new Color("ff6b4a") };
        public static readonly Color LampLight = new Color(1.0f, 0.80f, 0.48f);

        private static readonly (Vector3, float)[][] Crowns =
        {
            new[] { (new Vector3(0f, 3.7f, 0f), 1.55f), (new Vector3(1.0f, 3.2f, 0.3f), 1.05f), (new Vector3(-0.9f, 3.3f, -0.4f), 1.15f), (new Vector3(0.1f, 4.7f, -0.2f), 1.0f), (new Vector3(-0.2f, 3.2f, 1.0f), 0.95f) },
            new[] { (new Vector3(0f, 3.4f, 0f), 1.35f), (new Vector3(0.7f, 4.2f, -0.5f), 1.0f), (new Vector3(-0.8f, 3.9f, 0.4f), 1.05f), (new Vector3(0.3f, 3.1f, 0.9f), 0.85f) },
            new[] { (new Vector3(0f, 2.3f, 0f), 0.95f), (new Vector3(0f, 3.4f, 0f), 0.9f), (new Vector3(0f, 4.4f, 0f), 0.7f), (new Vector3(0f, 5.2f, 0f), 0.45f) },
        };

        private readonly struct FoliageSpec
        {
            public readonly bool IsPine;
            public readonly Color Tint;
            public readonly float NormalStrength;

            public FoliageSpec(bool isPine, Color tint, float normalStrength = 0.45f)
            {
                IsPine = isPine;
                Tint = tint;
                NormalStrength = normalStrength;
            }
        }

        // Legacy fallback texture specs for GFX-004b views (only used if an embedded AlbedoTexture is null).
        private static readonly Dictionary<string, FoliageSpec> LegacyFoliageSpecs = new Dictionary<string, FoliageSpec>(StringComparer.Ordinal)
        {
            ["prop.tree_01"] = new FoliageSpec(false, new Color(0.95f, 1.00f, 0.92f)), // rich oak green
            ["prop.tree_02"] = new FoliageSpec(false, new Color(1.06f, 1.03f, 0.86f)), // slightly warmer sunlit maple green
            ["prop.tree_03"] = new FoliageSpec(true,  new Color(0.90f, 0.98f, 0.90f)), // deep coastal pine evergreen
            ["prop.bush_01"] = new FoliageSpec(false, new Color(0.92f, 0.98f, 0.90f)),
            ["prop.bush_02"] = new FoliageSpec(false, new Color(1.02f, 1.00f, 0.86f)),
        };

        // Cached duplicate meshes with foliage surface materials overridden once (zero per-frame allocation,
        // never mutates shared imported Mesh resources, leaves Bark_* and Fruit_* PBR surfaces untouched).
        private static readonly Dictionary<string, (Mesh Source, Mesh Wrapped)> FoliageMeshes =
            new Dictionary<string, (Mesh Source, Mesh Wrapped)>(StringComparer.Ordinal);

        private static Texture2D? _deciduousAlbedo, _deciduousNormal, _pineAlbedo, _pineNormal;
        private static bool _foliageTexturesLoaded;

        // Constant res:// paths so Godot's export dependency scan detects all four legacy foliage cluster textures.
        private static void EnsureFoliageTexturesLoaded()
        {
            if (_foliageTexturesLoaded) return;
            _foliageTexturesLoaded = true;
            _deciduousAlbedo = ResourceLoader.Load<Texture2D>("res://assets/textures/foliage/deciduous_cluster_albedo.png");
            _deciduousNormal = ResourceLoader.Load<Texture2D>("res://assets/textures/foliage/deciduous_cluster_normal.png");
            _pineAlbedo = ResourceLoader.Load<Texture2D>("res://assets/textures/foliage/pine_cluster_albedo.png");
            _pineNormal = ResourceLoader.Load<Texture2D>("res://assets/textures/foliage/pine_cluster_normal.png");
        }

        private static bool IsNonFoliageSurfaceName(string? name) =>
            !string.IsNullOrEmpty(name)
            && (name.StartsWith("Bark", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Fruit", StringComparison.OrdinalIgnoreCase));

        private static bool IsFoliageSurface(Mesh mesh, int surface)
        {
            Material? mat = mesh.SurfaceGetMaterial(surface);
            string? matName = mat?.ResourceName;
            string? surfName = mesh is ArrayMesh arrayMesh ? arrayMesh.SurfaceGetName(surface) : null;

            // Bark_* and Fruit_* surfaces must always stay untouched opaque PBR.
            if (IsNonFoliageSurfaceName(matName) || IsNonFoliageSurfaceName(surfName))
                return false;

            if ((!string.IsNullOrEmpty(matName) && matName.StartsWith("Foliage", StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrEmpty(surfName) && surfName.StartsWith("Foliage", StringComparison.OrdinalIgnoreCase)))
                return true;

            if (mat is BaseMaterial3D baseMat && baseMat.Transparency != BaseMaterial3D.TransparencyEnum.Disabled)
                return true;

            return false;
        }

        private static Mesh? TryGetFoliageMesh(string viewId)
        {
            Mesh? source = AssetLibrary.Default.TryGetMesh(viewId);
            if (source == null) return null;

            if (FoliageMeshes.TryGetValue(viewId, out var cached)
                && ReferenceEquals(cached.Source, source)
                && GodotObject.IsInstanceValid(cached.Wrapped))
            {
                return cached.Wrapped;
            }

            int surfaces = source.GetSurfaceCount();
            bool anyFoliage = false;
            for (int s = 0; s < surfaces; s++)
            {
                if (IsFoliageSurface(source, s))
                {
                    anyFoliage = true;
                    break;
                }
            }
            if (!anyFoliage)
            {
                FoliageMeshes[viewId] = (source, source);
                return source;
            }

            if (source.Duplicate(false) is not Mesh wrapped) return source;

            bool hasLegacySpec = LegacyFoliageSpecs.TryGetValue(viewId, out var legacySpec);
            bool replaced = false;
            for (int s = 0; s < surfaces; s++)
            {
                if (!IsFoliageSurface(wrapped, s)) continue;

                BaseMaterial3D? baseMat = wrapped.SurfaceGetMaterial(s) as BaseMaterial3D;
                Texture2D? albedo = baseMat?.AlbedoTexture;
                Texture2D? normal = baseMat?.NormalTexture;
                Color tint = baseMat != null
                    ? new Color(baseMat.AlbedoColor.R, baseMat.AlbedoColor.G, baseMat.AlbedoColor.B)
                    : Colors.White;
                float normalStrength = DefaultFoliageNormalStrength;
                float alphaScissor = baseMat != null && baseMat.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor
                    ? Mathf.Clamp(baseMat.AlphaScissorThreshold, 0.05f, 0.95f)
                    : DefaultFoliageAlphaScissor;

                // Only fall back to legacy external foliage PNGs when AlbedoTexture is null on legacy prop.tree_01..03 / prop.bush_01..02.
                if (albedo == null && hasLegacySpec)
                {
                    EnsureFoliageTexturesLoaded();
                    albedo = legacySpec.IsPine ? _pineAlbedo : _deciduousAlbedo;
                    normal ??= legacySpec.IsPine ? _pineNormal : _deciduousNormal;
                }
                if (hasLegacySpec)
                {
                    tint *= legacySpec.Tint;
                    normalStrength = legacySpec.NormalStrength;
                }
                if (albedo == null) continue;

                ShaderMaterial foliageMat = Shaders.Foliage(albedo, normal, tint, normalStrength, alphaScissor);
                wrapped.SurfaceSetMaterial(s, foliageMat);
                replaced = true;
            }

            if (!replaced)
            {
                wrapped.Dispose();
                FoliageMeshes[viewId] = (source, source);
                return source;
            }

            FoliageMeshes[viewId] = (source, wrapped);
            return wrapped;
        }

        /// <summary>Deterministic 32-bit hash of world position, variant, map seed key, and salt (never System.Random).</summary>
        private static uint HashChoice(Vector3 at, int variant, ulong seedKey, uint salt)
        {
            uint hx = unchecked((uint)Mathf.RoundToInt(at.X * 50f));
            uint hz = unchecked((uint)Mathf.RoundToInt(at.Z * 50f));
            uint hv = unchecked((uint)variant);
            uint hs = unchecked((uint)(seedKey ^ (seedKey >> 32)));
            uint h = hx * 0x9E3779B1u ^ hz * 0x85EBCA77u ^ hv * 0xC2B2AE3Du ^ hs * 0x27D4EB2Fu ^ salt;
            h ^= h >> 16;
            h *= 0x7FEB352Du;
            h ^= h >> 15;
            h *= 0x846CA68Bu;
            h ^= h >> 16;
            return h;
        }

        private static void ResolvePropContext(WorldMap map, Vector3 at, out Biome biome, out bool nearTown)
        {
            const float tile = SimConstants.TileSize;
            int tx = Mathf.FloorToInt(at.X / tile);
            int tz = Mathf.FloorToInt(at.Z / tile);
            biome = map.BiomeAt(tx, tz);
            nearTown = IsNearTown(map, tx, tz);
        }

        private static bool IsNearTown(WorldMap map, int tx, int tz)
        {
            const int radius = 7;
            int x0 = Mathf.Max(0, tx - radius);
            int x1 = Mathf.Min(map.Cols - 1, tx + radius);
            int z0 = Mathf.Max(0, tz - radius);
            int z1 = Mathf.Min(map.Rows - 1, tz + radius);
            for (int z = z0; z <= z1; z++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    TileType t = map.GetTile(x, z);
                    if (t is TileType.Street or TileType.Building or TileType.Lot or TileType.Yard)
                        return true;
                }
            }
            return false;
        }

        private static string SelectTreeView(Vector3 at, int variant, Biome biome, bool nearTown, ulong seedKey)
        {
            int roll = (int)(HashChoice(at, variant, seedKey, 0x54524545u) % 100u);
            if (biome == Biome.Rocky)
            {
                if (roll < 42) return PineView;
                if (roll < 76) return SpruceView;
                if (roll < 90) return OakViews[1]; // coastal oak
                return BirchView;
            }
            if (biome == Biome.Forest)
            {
                if (roll < 20) return OakViews[0];
                if (roll < 35) return OakViews[1];
                if (roll < 53) return MapleView;
                if (roll < 68) return BirchView;
                if (roll < 85) return PineView;
                return SpruceView;
            }
            if (biome == Biome.Beach)
            {
                if (roll < 45) return PineView;
                if (roll < 75) return OakViews[1];
                return BirchView;
            }
            if (nearTown)
            {
                // Orchards and town edges prominently feature fruiting apple trees alongside birch, maple, and oak.
                if (roll < 20) return AppleViews[0];
                if (roll < 38) return AppleViews[1];
                if (roll < 56) return BirchView;
                if (roll < 74) return MapleView;
                if (roll < 88) return OakViews[0];
                return OakViews[1];
            }
            // Open island grassland meadows: deciduous oak, maple, birch, with scattered orchard apples and pines.
            if (roll < 22) return OakViews[0];
            if (roll < 38) return OakViews[1];
            if (roll < 56) return MapleView;
            if (roll < 74) return BirchView;
            if (roll < 84) return AppleViews[0];
            if (roll < 92) return AppleViews[1];
            return PineView;
        }

        private static string SelectBushView(Vector3 at, int variant, Biome biome, bool nearTown, ulong seedKey, bool preferBerryShrub)
        {
            if (preferBerryShrub) return ShrubViews[0];

            int roll = (int)(HashChoice(at, variant, seedKey, 0x42555348u) % 100u);
            if (biome == Biome.Forest)
            {
                if (roll < 36) return FernViews[0];
                if (roll < 64) return FernViews[1];
                if (roll < 88) return ShrubViews[0];
                return ShrubViews[1];
            }
            if (biome == Biome.Rocky)
            {
                if (roll < 38) return FernViews[1];
                if (roll < 62) return FernViews[0];
                if (roll < 86) return ShrubViews[0];
                return ShrubViews[1];
            }
            if (nearTown)
            {
                if (roll < 36) return ShrubViews[1]; // flowering boxwood
                if (roll < 62) return ShrubViews[0]; // woodland berry shrub
                if (roll < 82) return FernViews[0];
                return FernViews[1];
            }
            if (roll < 30) return ShrubViews[1];
            if (roll < 56) return ShrubViews[0];
            if (roll < 78) return FernViews[0];
            return FernViews[1];
        }

        /// <param name="nodes">The props that are resource nodes are not drawn here: they change (<see cref="NodesView"/>).</param>
        /// <returns>Where the street lamps' lights are.</returns>
        public static List<Vector3> Build(MeshBatch batch, WorldMap map, NodeField? nodes = null)
        {
            var lamps = new List<Vector3>();
            for (int i = 0; i < map.Props.Count; i++)
            {
                var prop = map.Props[i];
                float ground = map.HeightAt(prop.X, prop.Z);
                var at = new Vector3(prop.X, ground, prop.Z);

                // Subtle deterministic understory fern clusters tucked near forest tree bases (purely visual MultiMesh entries).
                if (prop.Kind == PropKind.Tree && !WorldView.Cheap)
                    AddMapUnderstoryFerns(batch, map, at, prop.Scale, prop.Variant);

                if (nodes != null && nodes.Def(i) != null) continue;
                switch (prop.Kind)
                {
                    case PropKind.Tree:
                        ResolvePropContext(map, at, out var treeBiome, out bool treeNearTown);
                        Tree(batch, at, prop.Yaw, prop.Scale, prop.Variant, treeBiome, treeNearTown, map.SceneryKey);
                        break;
                    case PropKind.Bush:
                        ResolvePropContext(map, at, out var bushBiome, out bool bushNearTown);
                        Bush(batch, at, prop.Yaw, prop.Scale, prop.Variant, bushBiome, bushNearTown, map.SceneryKey);
                        break;
                    case PropKind.Boulder: Boulder(batch, at, prop.Yaw, prop.Scale, prop.Variant); break;
                    case PropKind.Lamp: lamps.Add(Lamp(batch, map, prop.X, prop.Z, prop.Yaw)); break;
                    case PropKind.Bench: Bench(batch, map, prop); break;
                    case PropKind.Fence: Fence(batch, map, prop.X, prop.Z, prop.X2, prop.Z2); break;
                    case PropKind.Flowers: Flowers(batch, at, prop.Scale, prop.Variant); break;
                    case PropKind.Chest: Chest(batch, at, prop.Yaw); break;
                    case PropKind.SandPile: SandPile(batch, at, prop.Yaw, prop.Scale, prop.Variant, false); break;
                }
            }
            return lamps;
        }

        private static void AddMapUnderstoryFerns(MeshBatch batch, WorldMap map, Vector3 treeAt, float treeScale, int variant)
        {
            const float tile = SimConstants.TileSize;
            int tx = Mathf.FloorToInt(treeAt.X / tile);
            int tz = Mathf.FloorToInt(treeAt.Z / tile);
            Biome biome = map.BiomeAt(tx, tz);
            bool isForest = biome == Biome.Forest;
            if (!isForest && map.Terrain != null) return;

            uint h0 = HashChoice(treeAt, variant, map.SceneryKey, 0x4645524Eu);
            int chance = isForest ? 80 : 40;
            if ((int)(h0 % 100u) >= chance) return;

            int count = isForest ? 1 + (int)((h0 >> 8) % 3u) : 1 + (int)((h0 >> 8) % 2u);
            float baseAngle = ((h0 >> 16) & 0xFFFFu) / 65535f * Mathf.Tau;
            float clampedScale = Mathf.Clamp(treeScale, 0.8f, 1.35f);

            for (int k = 0; k < count; k++)
            {
                uint hk = HashChoice(treeAt, variant * 13 + k, map.SceneryKey, 0x554E4452u + (uint)k * 31u);
                float angle = baseAngle + k * 2.15f + ((((hk & 0xFFu) / 255f) - 0.5f) * 0.7f);
                float radius = (0.58f + (((hk >> 8) & 0xFFu) / 255f) * 0.72f) * clampedScale;
                float fx = treeAt.X + Mathf.Cos(angle) * radius;
                float fz = treeAt.Z + Mathf.Sin(angle) * radius;
                int ftx = Mathf.FloorToInt(fx / tile);
                int ftz = Mathf.FloorToInt(fz / tile);
                if (!map.InBounds(ftx, ftz) || map.GetTile(ftx, ftz) != TileType.Grass || map.IsSeep(ftx, ftz))
                    continue;

                string fernView = ((hk >> 16) % 100u) < 60u ? FernViews[0] : FernViews[1];
                if (TryGetFoliageMesh(fernView) is not Mesh fernMesh) continue;

                float fernScale = 0.62f + (((hk >> 24) & 0xFFu) / 255f) * 0.40f;
                float fernYaw = (((hk >> 4) & 0xFFFu) / 4095f) * Mathf.Tau;
                var fernAt = new Vector3(fx, map.HeightAt(fx, fz), fz);
                var fernBasis = new Basis(Vector3.Up, fernYaw).Scaled(Vector3.One * fernScale);
                batch.Add(fernMesh, null, new Transform3D(fernBasis, fernAt));
            }
        }

        /// <summary>
        /// Places subtle deterministic understory fern clusters tucked near an outer-island forest tree base.
        /// Skipped automatically when <see cref="WorldView.Cheap"/> is active.
        /// </summary>
        public static void UnderstoryFerns(MeshBatch batch, Vector3 treeAt, float treeScale, int variant, ulong seedKey, Func<float, float, float> heightAt)
        {
            if (WorldView.Cheap) return;
            uint h0 = HashChoice(treeAt, variant, seedKey, 0x4946524Eu);
            if ((int)(h0 % 100u) >= 50) return;

            int count = 1 + (int)((h0 >> 8) % 2u);
            float baseAngle = ((h0 >> 16) & 0xFFFFu) / 65535f * Mathf.Tau;
            float clampedScale = Mathf.Clamp(treeScale, 0.85f, 1.45f);

            for (int k = 0; k < count; k++)
            {
                uint hk = HashChoice(treeAt, variant * 17 + k, seedKey, 0x49554E44u + (uint)k * 29u);
                float angle = baseAngle + k * 2.35f + ((((hk & 0xFFu) / 255f) - 0.5f) * 0.65f);
                float radius = (0.65f + (((hk >> 8) & 0xFFu) / 255f) * 0.85f) * clampedScale;
                float fx = treeAt.X + Mathf.Cos(angle) * radius;
                float fz = treeAt.Z + Mathf.Sin(angle) * radius;

                string fernView = ((hk >> 16) % 100u) < 58u ? FernViews[0] : FernViews[1];
                if (TryGetFoliageMesh(fernView) is not Mesh fernMesh) continue;

                float fernScale = 0.68f + (((hk >> 24) & 0xFFu) / 255f) * 0.45f;
                float fernYaw = (((hk >> 4) & 0xFFFu) / 4095f) * Mathf.Tau;
                var fernAt = new Vector3(fx, heightAt(fx, fz), fz);
                var fernBasis = new Basis(Vector3.Up, fernYaw).Scaled(Vector3.One * fernScale);
                batch.Add(fernMesh, null, new Transform3D(fernBasis, fernAt));
            }
        }

        public static void Tree(MeshBatch batch, Vector3 at, float yaw, float scale, int variant) =>
            Tree(batch, at, yaw, scale, variant, Biome.Forest, nearTown: false, seedKey: 0UL);

        public static void Tree(MeshBatch batch, Vector3 at, float yaw, float scale, int variant, Biome biome, bool nearTown, ulong seedKey = 0UL)
        {
            int idx = ((variant % TreeViews.Length) + TreeViews.Length) % TreeViews.Length;
            var basis = new Basis(Vector3.Up, yaw).Scaled(Vector3.One * scale);
            string selectedView = SelectTreeView(at, variant, biome, nearTown, seedKey);
            if (TryGetFoliageMesh(selectedView) is Mesh speciesMesh)
            {
                batch.Add(speciesMesh, null, new Transform3D(basis, at));
                return;
            }
            if (TryGetFoliageMesh(TreeViews[idx]) is Mesh legacyMesh)
            {
                batch.Add(legacyMesh, null, new Transform3D(basis, at));
                return;
            }
            float trunk = idx == 2 ? 1.8f : 2.9f;
            batch.Add(MeshKit.Cylinder(0.26f, 0.15f, trunk, 12), MeshKit.Mat(new Color("5b3a26"), MeshKit.MatteRough), new Transform3D(basis, at + new Vector3(0f, trunk * 0.5f * scale, 0f)));
            batch.Add(MeshKit.Clump($"crown{idx}", Crowns[idx], 0.16f, 2.1f, idx + 1), Shaders.Foliage(Leaves[idx], LeafTips[idx], 2.2f, 3.2f), new Transform3D(basis, at));
        }

        public static void Bush(MeshBatch batch, Vector3 at, float yaw, float scale, int variant) =>
            PlaceBush(batch, at, yaw, scale, variant, Biome.Grassland, nearTown: false, seedKey: 0UL, preferBerryShrub: false);

        public static void Bush(MeshBatch batch, Vector3 at, float yaw, float scale, int variant, Biome biome, bool nearTown, ulong seedKey = 0UL) =>
            PlaceBush(batch, at, yaw, scale, variant, biome, nearTown, seedKey, preferBerryShrub: false);

        private static string? PlaceBush(MeshBatch batch, Vector3 at, float yaw, float scale, int variant, Biome biome, bool nearTown, ulong seedKey, bool preferBerryShrub)
        {
            int idx = ((variant % BushViews.Length) + BushViews.Length) % BushViews.Length;
            var basis = new Basis(Vector3.Up, yaw).Scaled(Vector3.One * scale);
            string selectedView = SelectBushView(at, variant, biome, nearTown, seedKey, preferBerryShrub);
            if (TryGetFoliageMesh(selectedView) is Mesh speciesMesh)
            {
                batch.Add(speciesMesh, null, new Transform3D(basis, at));
                return selectedView;
            }
            if (TryGetFoliageMesh(BushViews[idx]) is Mesh legacyMesh)
            {
                batch.Add(legacyMesh, null, new Transform3D(basis, at));
                return BushViews[idx];
            }
            batch.Add(MeshKit.Blob(0.62f, 0.16f, 2.4f, 11 + idx, new Vector3(1f, 0.82f, 1f)), Shaders.Foliage(new Color("2c6420"), new Color("7fae38"), -0.5f, 1f),
                new Transform3D(basis, at + new Vector3(0f, 0.4f * scale, 0f)));
            return null;
        }

        public static void Boulder(MeshBatch batch, Vector3 at, float yaw, float scale, int variant)
        {
            var basis = new Basis(Vector3.Up, yaw).Scaled(Vector3.One * scale);
            int meshIdx = ((variant % BoulderViews.Length) + BoulderViews.Length) % BoulderViews.Length;
            if (AssetLibrary.Default.TryGetMesh(BoulderViews[meshIdx]) is Mesh mesh)
            {
                batch.Add(mesh, null, new Transform3D(basis, at));
                return;
            }
            int fallbackIdx = ((variant % 3) + 3) % 3;
            batch.Add(MeshKit.Blob(0.62f, 0.2f, 1.25f, 23 + fallbackIdx, new Vector3(1.2f, 0.72f, 0.95f)), MeshKit.Mat(new Color("6d6878"), MeshKit.MatteRough),
                new Transform3D(basis, at + new Vector3(0f, 0.22f * scale, 0f)));
        }

        private static readonly Color Sand = new Color("e6d3a8");

        /// <summary>
        /// A heap of beach sand with a few shells and pebbles on it; dug out, a low ring of it
        /// round the hollow.
        /// </summary>
        public static void SandPile(MeshBatch batch, Vector3 at, float yaw, float scale, int variant, bool depleted)
        {
            var basis = new Basis(Vector3.Up, yaw).Scaled(Vector3.One * scale);
            var sand = MeshKit.Mat(Sand, MeshKit.MatteRough);
            if (depleted)
            {
                for (int i = 0; i < 5; i++)
                {
                    float a = i * Mathf.Tau / 5f + 0.3f, r = 0.42f;
                    batch.Add(MeshKit.Blob(0.3f, 0.2f, 1.1f, 31 + (variant + i) % 3, new Vector3(1.3f, 0.35f, 1f)), sand,
                        new Transform3D(basis * new Basis(Vector3.Up, a), at + basis * new Vector3(Mathf.Cos(a) * r, 0.02f, Mathf.Sin(a) * r)));
                }
                return;
            }
            batch.Add(MeshKit.Blob(0.7f, 0.18f, 1.1f, 31 + variant % 3, new Vector3(1.05f, 0.55f, 0.95f)), sand, new Transform3D(basis, at + new Vector3(0f, 0.05f * scale, 0f)));
            var shell = MeshKit.Mat(new Color("f4e6da"), MeshKit.Satin);
            var pebble = MeshKit.Mat(new Color("8a8278"), MeshKit.MatteRough);
            for (int i = 0; i < 5; i++)
            {
                float a = i * 2.39996f + variant, up = 0.3f + 0.12f * i, flat = Mathf.Sqrt(1f - up * up);
                var on = new Vector3(Mathf.Cos(a) * flat * 1.05f, up * 0.55f, Mathf.Sin(a) * flat * 0.95f) * 0.68f;
                batch.Add(MeshKit.Sphere(i % 2 == 0 ? 0.045f : 0.035f, 8), i % 2 == 0 ? shell : pebble, new Transform3D(basis.Scaled(new Vector3(1f, 0.6f, 1f)), at + new Vector3(0f, 0.05f * scale, 0f) + basis * on));
            }
        }

        /// <summary>
        /// A resource node as it stands: whole, it is the tree, bush or boulder it grew as, and
        /// shows what is to be had from it (berries, veins of ore); worked out, it is a stump, a
        /// bare bush, a heap of rubble.
        /// </summary>
        public static void ResourceNode(MeshBatch batch, WorldMap map, in Prop prop, NodeDef def, bool depleted)
        {
            var at = new Vector3(prop.X, map.HeightAt(prop.X, prop.Z), prop.Z);
            var basis = new Basis(Vector3.Up, prop.Yaw).Scaled(Vector3.One * prop.Scale);
            switch (prop.Kind)
            {
                case PropKind.Tree:
                    if (!depleted)
                    {
                        ResolvePropContext(map, at, out var treeBiome, out bool treeNearTown);
                        Tree(batch, at, prop.Yaw, prop.Scale, prop.Variant, treeBiome, treeNearTown, map.SceneryKey);
                        break;
                    }
                    if (AssetLibrary.Default.TryGetMesh(TreeStumpView) is Mesh stump)
                    {
                        batch.Add(stump, null, new Transform3D(basis, at));
                        break;
                    }
                    batch.Add(MeshKit.Cylinder(0.3f, 0.22f, 0.42f, 12), MeshKit.Mat(new Color("5b3a26"), MeshKit.MatteRough), new Transform3D(basis, at + new Vector3(0f, 0.21f * prop.Scale, 0f)));
                    batch.Add(MeshKit.Cylinder(0.2f, 0.2f, 0.02f, 12), MeshKit.Mat(new Color("d2a86c"), MeshKit.Matte), new Transform3D(basis, at + new Vector3(0f, 0.43f * prop.Scale, 0f)));
                    break;

                case PropKind.Bush:
                    if (depleted)
                    {
                        // Picked clean: what is left is small and brown until the next shift.
                        batch.Add(MeshKit.Blob(0.62f, 0.16f, 2.4f, 11 + prop.Variant % 3, new Vector3(1f, 0.82f, 1f)), Shaders.Foliage(new Color("4b3b24"), new Color("7d6b3c"), -0.5f, 1f),
                            new Transform3D(basis.Scaled(new Vector3(0.6f, 0.5f, 0.6f)), at + new Vector3(0f, 0.2f * prop.Scale, 0f)));
                        break;
                    }
                    ResolvePropContext(map, at, out var bushBiome, out bool bushNearTown);
                    bool isBerryNode = def.Resource == "berries";
                    string? placedBush = PlaceBush(batch, at, prop.Yaw, prop.Scale, prop.Variant, bushBiome, bushNearTown, map.SceneryKey, preferBerryShrub: isBerryNode);
                    if (!isBerryNode) break;
                    bool hasShrubMesh = placedBush != null && !placedBush.StartsWith("prop.fern", StringComparison.Ordinal) && placedBush != "prop.bush_03";
                    bool hasFernMesh = placedBush != null && !hasShrubMesh;
                    for (int i = 0; i < 9; i++)
                    {
                        // Round the upper half of the bush, a golden angle apart.
                        float a = i * 2.39996f, up = 0.25f + 0.7f * ((i * 5) % 9) / 9f, flat = Mathf.Sqrt(1f - up * up);
                        if (hasShrubMesh)
                        {
                            // Nestle harvestable berries around the outer leafy crown of the woodland berry shrub.
                            var on = new Vector3(Mathf.Cos(a) * flat * 0.48f, 0.24f + up * 0.50f, Mathf.Sin(a) * flat * 0.48f);
                            batch.Add(MeshKit.Sphere(0.048f, 8), MeshKit.Mat(new Color("d0243c"), MeshKit.Glossy), new Transform3D(basis, at + basis * on));
                        }
                        else if (hasFernMesh)
                        {
                            var on = new Vector3(Mathf.Cos(a) * flat * 0.40f, 0.12f + up * 0.24f, Mathf.Sin(a) * flat * 0.40f);
                            batch.Add(MeshKit.Sphere(0.048f, 8), MeshKit.Mat(new Color("d0243c"), MeshKit.Glossy), new Transform3D(basis, at + basis * on));
                        }
                        else
                        {
                            var on = new Vector3(Mathf.Cos(a) * flat, up * 0.82f, Mathf.Sin(a) * flat) * 0.63f;
                            batch.Add(MeshKit.Sphere(0.065f, 8), MeshKit.Mat(new Color("d0243c"), MeshKit.Glossy), new Transform3D(basis, at + new Vector3(0f, 0.4f * prop.Scale, 0f) + basis * on));
                        }
                    }
                    break;

                case PropKind.Boulder:
                    if (depleted)
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            float a = i * 1.7f + prop.Yaw, r = (0.18f + 0.1f * i) * prop.Scale;
                            float pieceScale = prop.Scale * (0.3f - 0.04f * i);
                            int pieceVariant = prop.Variant + i;
                            int meshIdx = ((pieceVariant % BoulderViews.Length) + BoulderViews.Length) % BoulderViews.Length;
                            if (AssetLibrary.Default.TryGetMesh(BoulderViews[meshIdx]) is Mesh rubble)
                            {
                                batch.Add(rubble, null, new Transform3D(new Basis(Vector3.Up, a * 2f).Scaled(Vector3.One * pieceScale), at + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r)));
                            }
                            else
                            {
                                batch.Add(MeshKit.Blob(0.62f, 0.2f, 1.25f, 23 + pieceVariant % 3, new Vector3(1.2f, 0.72f, 0.95f)), MeshKit.Mat(new Color("6d6878"), MeshKit.MatteRough),
                                    new Transform3D(new Basis(Vector3.Up, a * 2f).Scaled(Vector3.One * pieceScale), at + new Vector3(Mathf.Cos(a) * r, 0.06f * prop.Scale, Mathf.Sin(a) * r)));
                            }
                        }
                        break;
                    }
                    Boulder(batch, at, prop.Yaw, prop.Scale, prop.Variant);
                    if (def.Resource != "ore") break;
                    for (int i = 0; i < 7; i++)
                    {
                        // Rust-bright lumps over the top of the rock.
                        float a = i * 2.39996f, up = 0.3f + 0.65f * ((i * 3) % 7) / 7f, flat = Mathf.Sqrt(1f - up * up);
                        var on = new Vector3(Mathf.Cos(a) * flat * 1.2f, up * 0.72f, Mathf.Sin(a) * flat * 0.95f) * 0.6f;
                        batch.Add(MeshKit.RoundedBox(new Vector3(0.16f, 0.1f, 0.13f), 0.03f), MeshKit.Mat(new Color("c9713a"), MeshKit.Iron),
                            new Transform3D(basis * new Basis(Vector3.Up, a), at + new Vector3(0f, 0.22f * prop.Scale, 0f) + basis * on));
                    }
                    break;

                case PropKind.SandPile:
                    SandPile(batch, at, prop.Yaw, prop.Scale, prop.Variant, depleted);
                    break;
            }
        }

        /// <summary>
        /// Places a plumb streetlamp on terrain with a grounded dark-iron/stone base plinth extending
        /// below the downhill side of its base footprint, returning the accurate lantern position.
        /// </summary>
        public static Vector3 Lamp(MeshBatch batch, WorldMap map, float x, float z, float yaw = 0f)
        {
            var p = RoadGeometry.ComputeLampPlacement(map, x, z);
            float plinthH = Mathf.Max(0.15f, p.PlinthTopY - p.PlinthBottomY);
            var plinthMat = Shaders.StoneMasonry(new Color("6e6c74"), wet: false, desaturate: 0.65f, tile: 1.4f);
            batch.Add(
                MeshKit.Cylinder(0.21f, 0.19f, 1f, 10),
                plinthMat,
                new Transform3D(Basis.FromScale(new Vector3(1f, plinthH, 1f)), new Vector3(x, (p.PlinthTopY + p.PlinthBottomY) * 0.5f, z)));
            return Lamp(batch, new Vector3(x, p.BaseY, z), yaw);
        }

        /// <returns>The lantern's position.</returns>
        public static Vector3 Lamp(MeshBatch batch, Vector3 at, float yaw = 0f)
        {
            if (AssetLibrary.Default.TryGetMesh(LampPostView) is Mesh mesh)
            {
                batch.Add(mesh, null, new Transform3D(new Basis(Vector3.Up, yaw), at));
                return at + new Vector3(0f, LampPostLanternHeight, 0f);
            }
            var red = MeshKit.Mat(new Color("a8322c"), MeshKit.PaintedMetal);
            var iron = MeshKit.Mat(new Color("26222b"), MeshKit.Iron);
            batch.Add(MeshKit.Cylinder(0.16f, 0.11f, 0.6f, 14), red, at + new Vector3(0f, 0.3f, 0f));
            batch.Add(MeshKit.Cylinder(0.075f, 0.06f, 2.7f, 12), red, at + new Vector3(0f, 1.95f, 0f));
            batch.Add(MeshKit.Sphere(0.1f, 12), red, at + new Vector3(0f, 0.62f, 0f));
            batch.Add(MeshKit.Cylinder(0.07f, 0.17f, 0.14f, 12), iron, at + new Vector3(0f, 3.34f, 0f));
            var lantern = at + new Vector3(0f, 3.62f, 0f);
            batch.Box(lantern, new Vector3(0.3f, 0.42f, 0.3f), MeshKit.Glow(LampLight, 4.0f), 0.06f);
            batch.Add(MeshKit.Cone(0.27f, 0.2f, 4), iron, lantern + new Vector3(0f, 0.31f, 0f), new Vector3(0f, 45f, 0f));
            batch.Add(MeshKit.Sphere(0.045f, 10), iron, lantern + new Vector3(0f, 0.44f, 0f));
            return lantern;
        }

        /// <summary>
        /// Places a street bench sampled at both endpoints, midpoint, and footprint corners, seating
        /// both the GLB <c>prop.bench</c> and procedural fallback cleanly on a grounded stone leveling
        /// plinth on slopes so no leg floats and no seat clips into the hillside.
        /// </summary>
        public static void Bench(MeshBatch batch, WorldMap map, in Prop prop)
        {
            var p = RoadGeometry.ComputeBenchPlacement(map, prop.X, prop.Z, prop.X2, prop.Z2, prop.Yaw);
            if (p.NeedsPlinth)
            {
                float plinthH = Mathf.Max(0.15f, p.PlinthTopY - p.PlinthBottomY);
                var plinthMat = Shaders.StoneMasonry(new Color("b8b2aa"), wet: false, desaturate: 0.45f, tile: 1.5f);
                var plinthBasis = new Basis(Vector3.Up, prop.Yaw) * Basis.FromScale(new Vector3(1f, plinthH, 1f));
                batch.Add(
                    MeshKit.RoundedBox(new Vector3(1.78f, 1f, 0.78f), 0.03f),
                    plinthMat,
                    new Transform3D(plinthBasis, new Vector3(p.CenterX, (p.PlinthTopY + p.PlinthBottomY) * 0.5f, p.CenterZ)));
            }
            Bench(batch, new Vector3(p.CenterX, p.BaseY, p.CenterZ), prop.Yaw);
        }

        public static void Bench(MeshBatch batch, Vector3 centre, float yaw)
        {
            if (AssetLibrary.Default.TryGetMesh(BenchView) is Mesh mesh)
            {
                batch.Add(mesh, null, new Transform3D(new Basis(Vector3.Up, yaw), centre));
                return;
            }
            var saved = batch.Frame;
            batch.Frame = saved * new Transform3D(new Basis(Vector3.Up, yaw), centre);
            var wood = Shaders.TrimWood(vertical: false, tile: 1.8f);
            var iron = MeshKit.Mat(new Color("26222b"), MeshKit.Iron);
            for (int i = 0; i < 3; i++)
                batch.Box(new Vector3(0f, 0.46f, -0.14f + i * 0.15f), new Vector3(1.6f, 0.045f, 0.13f), wood, 0.02f);
            for (int i = 0; i < 2; i++)
                batch.Box(new Vector3(0f, 0.68f + i * 0.17f, -0.25f - i * 0.03f), new Vector3(1.6f, 0.13f, 0.045f), wood, 0.02f, new Vector3(-10f, 0f, 0f));
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 0.72f;
                batch.Box(new Vector3(x, 0.22f, 0.14f), new Vector3(0.06f, 0.44f, 0.06f), iron, 0.02f);
                batch.Box(new Vector3(x, 0.45f, -0.26f), new Vector3(0.06f, 0.9f, 0.06f), iron, 0.02f, new Vector3(-8f, 0f, 0f));
                batch.Box(new Vector3(x, 0.64f, -0.03f), new Vector3(0.07f, 0.05f, 0.48f), iron, 0.02f);
            }
            batch.Frame = saved;
        }

        /// <summary>A banded wooden chest with a rounded lid; its lock is on the side <paramref name="yaw"/> looks to.</summary>
        public static void Chest(MeshBatch batch, Vector3 at, float yaw)
        {
            var saved = batch.Frame;
            // Local −Z is the front.
            batch.Frame = saved * new Transform3D(new Basis(Vector3.Up, yaw), at);
            var wood = Shaders.TrimWood(vertical: false, tile: 1.6f);
            var dark = Shaders.TrimWood(new Color("c4b2a2"), vertical: false, tile: 1.6f);
            var iron = MeshKit.Mat(new Color("2e2a33"), MeshKit.Iron);
            var brass = MeshKit.Mat(new Color("d9a441"), MeshKit.Brass);
            batch.Box(new Vector3(0f, 0.27f, 0f), new Vector3(0.92f, 0.5f, 0.62f), wood, 0.05f);
            batch.Box(new Vector3(0f, 0.04f, 0f), new Vector3(0.98f, 0.08f, 0.68f), dark, 0.03f);
            // The lid: a box whose edges are rounded all the way, so it reads as a barrel top.
            batch.Box(new Vector3(0f, 0.62f, 0f), new Vector3(0.96f, 0.3f, 0.66f), dark, 0.14f);
            for (int side = -1; side <= 1; side += 2)
            {
                batch.Box(new Vector3(side * 0.3f, 0.29f, 0f), new Vector3(0.09f, 0.56f, 0.66f), iron, 0.02f);
                batch.Box(new Vector3(side * 0.3f, 0.63f, 0f), new Vector3(0.09f, 0.33f, 0.7f), iron, 0.12f);
            }
            batch.Box(new Vector3(0f, 0.47f, -0.33f), new Vector3(0.16f, 0.2f, 0.06f), brass, 0.03f);
            batch.Box(new Vector3(0f, 0.43f, -0.365f), new Vector3(0.05f, 0.07f, 0.02f), iron, 0.01f);
            batch.Frame = saved;
        }

        /// <summary>
        /// Draws a slope-conforming picket fence sampled along <see cref="WorldMap.HeightAt"/> at
        /// both endpoints and every post/picket, extending bases into terrain and pitching rails
        /// cleanly between adjacent posts.
        /// </summary>
        public static void Fence(MeshBatch batch, WorldMap map, float x0, float z0, float x1, float z1)
        {
            RoadGeometry.PlanFence(map, x0, z0, x1, z1, out float length, out var samples, out var bays);
            if (length < 0.1f || samples.Length == 0) return;

            var picketMat = Shaders.TrimWood(vertical: true, tile: 1.8f);
            var railMat = Shaders.TrimWood(vertical: false, tile: 1.8f);
            var postMesh = MeshKit.RoundedBox(new Vector3(0.13f, 1f, 0.13f), 0.02f);
            var picketMesh = MeshKit.RoundedBox(new Vector3(0.15f, 1f, 0.04f), 0.02f);
            var postCapMesh = MeshKit.RoundedBox(new Vector3(0.13f * 0.72f, 0.13f * 0.72f, 0.13f), 0.015f);
            var picketCapMesh = MeshKit.RoundedBox(new Vector3(0.15f * 0.72f, 0.15f * 0.72f, 0.04f), 0.015f);
            var railMesh = MeshKit.RoundedBox(new Vector3(1f, 0.07f, 0.04f), 0.015f);
            var capRot = new Basis(Vector3.Back, Mathf.DegToRad(45f));

            var saved = batch.Frame;
            // Local X runs horizontally along the fence from (x0, 0, z0); local Y is world elevation.
            batch.Frame = saved * new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(-(z1 - z0), x1 - x0)), new Vector3(x0, 0f, z0));

            for (int i = 0; i < samples.Length; i++)
            {
                var s = samples[i];
                float h = Mathf.Max(0.2f, s.TopY - s.BottomY);
                float midY = (s.TopY + s.BottomY) * 0.5f;
                batch.Add(s.IsPost ? postMesh : picketMesh, picketMat,
                    new Transform3D(Basis.FromScale(new Vector3(1f, h, 1f)), new Vector3(s.AlongX, midY, 0f)));
                batch.Add(s.IsPost ? postCapMesh : picketCapMesh, picketMat,
                    new Transform3D(capRot, new Vector3(s.AlongX, s.TopY, 0f)));
            }

            for (int b = 0; b < bays.Length; b++)
            {
                var bay = bays[b];
                if (bay.Length < 0.05f) continue;
                var railBasis = new Basis(Vector3.Back, bay.PitchRad) * Basis.FromScale(new Vector3(bay.Length, 1f, 1f));
                float midX = 0.5f * (bay.X0 + bay.X1);
                float midY = 0.5f * (bay.Y0 + bay.Y1);
                for (int rail = 0; rail < 2; rail++)
                    batch.Add(railMesh, railMat, new Transform3D(railBasis, new Vector3(midX, midY + 0.30f + rail * 0.36f, -0.04f)));
            }
            batch.Frame = saved;
        }

        public static void Fence(MeshBatch batch, Vector3 from, Vector3 to)
        {
            var picketMat = Shaders.TrimWood(vertical: true, tile: 1.8f);
            var railMat = Shaders.TrimWood(vertical: false, tile: 1.8f);
            float dx = to.X - from.X, dz = to.Z - from.Z, dy = to.Y - from.Y;
            float length = Mathf.Sqrt(dx * dx + dz * dz);
            if (length < 0.1f) return;
            var saved = batch.Frame;
            // Local X runs horizontally along the fence.
            batch.Frame = saved * new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(-dz, dx)), from);
            int pickets = Mathf.Max(2, Mathf.RoundToInt(length / 0.27f));
            var postMesh = MeshKit.RoundedBox(new Vector3(0.13f, 1f, 0.13f), 0.02f);
            var picketMesh = MeshKit.RoundedBox(new Vector3(0.15f, 1f, 0.04f), 0.02f);
            var postCapMesh = MeshKit.RoundedBox(new Vector3(0.13f * 0.72f, 0.13f * 0.72f, 0.13f), 0.015f);
            var picketCapMesh = MeshKit.RoundedBox(new Vector3(0.15f * 0.72f, 0.15f * 0.72f, 0.04f), 0.015f);
            var railMesh = MeshKit.RoundedBox(new Vector3(1f, 0.07f, 0.04f), 0.015f);
            var capRot = new Basis(Vector3.Back, Mathf.DegToRad(45f));
            for (int i = 0; i <= pickets; i++)
            {
                float u = i / (float)pickets;
                float x = length * u;
                float yLocal = dy * u;
                bool post = i == 0 || i == pickets;
                float topY = yLocal + (post ? 0.99f : 0.82f);
                float botY = yLocal - RoadGeometry.FencePostSink;
                float h = topY - botY;
                batch.Add(post ? postMesh : picketMesh, picketMat,
                    new Transform3D(Basis.FromScale(new Vector3(1f, h, 1f)), new Vector3(x, (topY + botY) * 0.5f, 0f)));
                batch.Add(post ? postCapMesh : picketCapMesh, picketMat,
                    new Transform3D(capRot, new Vector3(x, topY, 0f)));
            }
            float railLen = Mathf.Sqrt(length * length + dy * dy);
            var railBasis = new Basis(Vector3.Back, Mathf.Atan2(dy, length)) * Basis.FromScale(new Vector3(railLen, 1f, 1f));
            for (int rail = 0; rail < 2; rail++)
                batch.Add(railMesh, railMat, new Transform3D(railBasis, new Vector3(length * 0.5f, dy * 0.5f + 0.30f + rail * 0.36f, -0.04f)));
            batch.Frame = saved;
        }

        public static void Flowers(MeshBatch batch, Vector3 at, float scale, int variant)
        {
            int idx = ((variant % FlowerViews.Length) + FlowerViews.Length) % FlowerViews.Length;
            if (AssetLibrary.Default.TryGetMesh(FlowerViews[idx]) is Mesh mesh)
            {
                float yaw = MeshKit.Noise3(at * 3.1f) * Mathf.Tau;
                var basis = new Basis(Vector3.Up, yaw).Scaled(Vector3.One * (scale * 1.35f));
                batch.Add(mesh, null, new Transform3D(basis, at));
                return;
            }
            var stem = MeshKit.Mat(new Color("4c8a2a"), MeshKit.Matte);
            var petal = MeshKit.Mat(Petals[variant % Petals.Length], MeshKit.SatinSoft);
            var heart = MeshKit.Mat(new Color("e89b1c"), MeshKit.SatinSoft);
            int count = 5 + (int)(MeshKit.Noise3(at * 3.1f) * 4f);
            for (int i = 0; i < count; i++)
            {
                float a = i * 2.4f + at.X, r = (0.12f + 0.38f * MeshKit.Noise3(at + new Vector3(i * 1.7f, 0f, 0f))) * scale;
                float h = (0.22f + 0.2f * MeshKit.Noise3(at + new Vector3(0f, i * 2.3f, 0f))) * scale;
                var foot = at + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                batch.Add(MeshKit.Cylinder(0.012f, 0.012f, 1f, 5), stem, new Transform3D(Basis.Identity.Scaled(new Vector3(1f, h, 1f)), foot + new Vector3(0f, h * 0.5f, 0f)));
                batch.Add(MeshKit.Sphere(0.06f, 8), petal, new Transform3D(Basis.Identity.Scaled(new Vector3(1f, 0.55f, 1f)), foot + new Vector3(0f, h, 0f)));
                batch.Add(MeshKit.Sphere(0.028f, 6), heart, foot + new Vector3(0f, h + 0.025f, 0f));
            }
            batch.Add(MeshKit.Blob(0.2f, 0.25f, 3f, 5, new Vector3(1f, 0.45f, 1f), 5), Shaders.Foliage(new Color("3f7d25"), new Color("9cc43c"), -0.1f, 0.2f),
                new Transform3D(Basis.Identity.Scaled(Vector3.One * scale), at + new Vector3(0f, 0.05f, 0f)));
        }
    }
}
