using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// Client-only loader and cache for imported art assets (<c>assets/models/*.glb</c>,
    /// <c>assets/textures/*.png</c>) mapped by stable view IDs in <c>res://assets/views.json</c>.
    ///
    /// <para>
    /// Design rules (GFX-002, ADR-0019):
    /// <list type="bullet">
    /// <item>Client-only: never referenced by <c>src/Sim</c> or <c>src/Server</c>; no content-hash or protocol impact.</item>
    /// <item>Never throws: missing mappings, missing files, corrupt manifests, or unexpected resource types
    /// return <c>null</c> (or the caller's procedural fallback) so views keep working unchanged.</item>
    /// <item>No per-frame allocation: manifest and resource lookups are cached (including negative misses).
    /// Call <see cref="Preload"/> at boot or let lookups load lazily once; pool/view instantiation remains
    /// owned by callers under ADR-0019's fixed caps.</item>
    /// <item>Triangle budgets: measures an imported model's triangle count once on first load and emits a
    /// single <see cref="GD.PushWarning"/> when it exceeds its budget (e.g. <see cref="MailboxTriangleBudget"/> = 150
    /// per ADR-0019 §6 / TR-delivery-023), without altering pooling behaviour.</item>
    /// </list>
    /// </para>
    /// </summary>
    public sealed class AssetLibrary
    {
        /// <summary>Default virtual path to the view-id -&gt; asset manifest packed with client builds.</summary>
        public const string DefaultManifestPath = "res://assets/views.json";

        /// <summary>ADR-0019 §6 (TR-delivery-023): MailboxView triangle budget (≤ 150 tris; flap as separate rotating child node).</summary>
        public const int MailboxTriangleBudget = 150;

        /// <summary>Shared client instance for presentation views that do not receive an injected instance.</summary>
        public static AssetLibrary Default { get; } = new AssetLibrary();

        private readonly string _manifestPath;
        private readonly Dictionary<string, ViewEntry> _viewEntries = new Dictionary<string, ViewEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _textureEntries = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _budgets = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["prop.mailbox"] = MailboxTriangleBudget,
        };

        // Resource caches store both successful loads and cached null misses so repeated lookups never re-hit ResourceLoader or allocate.
        private readonly Dictionary<string, PackedScene?> _sceneCache = new Dictionary<string, PackedScene?>(StringComparer.Ordinal);
        private readonly Dictionary<string, Mesh?> _meshCache = new Dictionary<string, Mesh?>(StringComparer.Ordinal);
        private readonly Dictionary<string, Texture2D?> _textureCache = new Dictionary<string, Texture2D?>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _triangleCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        private bool _manifestLoaded;

        private readonly struct ViewEntry
        {
            public readonly string ResourcePath;
            public readonly int MaxTris;

            public ViewEntry(string resourcePath, int maxTris)
            {
                ResourcePath = resourcePath;
                MaxTris = maxTris;
            }
        }

        public AssetLibrary(string manifestPath = DefaultManifestPath)
        {
            _manifestPath = string.IsNullOrWhiteSpace(manifestPath) ? DefaultManifestPath : manifestPath;
        }

        /// <summary>
        /// Loads the manifest and warms the scene/texture caches for every mapped entry (safe to call at boot).
        /// Never throws on missing or malformed files.
        /// </summary>
        public void Preload()
        {
            EnsureManifestLoaded();
            foreach (string viewId in _viewEntries.Keys)
                TryGetScene(viewId);
            foreach (string textureId in _textureEntries.Keys)
                TryGetTexture(textureId);
        }

        /// <summary>Returns true if <paramref name="viewId"/> has an entry in the loaded manifest (zero allocations after manifest load).</summary>
        public bool HasAsset(string viewId)
        {
            if (string.IsNullOrEmpty(viewId)) return false;
            EnsureManifestLoaded();
            return _viewEntries.ContainsKey(viewId);
        }

        /// <summary>
        /// Returns the configured triangle budget for <paramref name="viewId"/> (per-view entry override,
        /// manifest <c>budgets</c>, or built-in ADR-0019 defaults), or <c>0</c> if unbounded.
        /// </summary>
        public int GetTriangleBudget(string viewId)
        {
            if (string.IsNullOrEmpty(viewId)) return 0;
            EnsureManifestLoaded();
            if (_viewEntries.TryGetValue(viewId, out var entry) && entry.MaxTris > 0)
                return entry.MaxTris;
            return _budgets.TryGetValue(viewId, out int budget) && budget > 0 ? budget : 0;
        }

        /// <summary>
        /// Returns the cached triangle count measured for <paramref name="viewId"/> when it was loaded,
        /// or <c>-1</c> if the view has not been inspected yet.
        /// </summary>
        public int GetLastTriangleCount(string viewId)
        {
            if (string.IsNullOrEmpty(viewId)) return -1;
            return _triangleCounts.TryGetValue(viewId, out int count) ? count : -1;
        }

        /// <summary>
        /// Returns the cached imported <see cref="PackedScene"/> for <paramref name="viewId"/>, or <c>null</c>
        /// when unmapped, missing, or invalid. Never throws; zero allocations on cache hit or unmapped view.
        /// </summary>
        public PackedScene? TryGetScene(string viewId)
        {
            if (string.IsNullOrEmpty(viewId)) return null;
            EnsureManifestLoaded();
            if (_sceneCache.TryGetValue(viewId, out var cached)) return cached;
            if (!_viewEntries.TryGetValue(viewId, out var entry)) return null;

            PackedScene? scene = LoadResourceSafe<PackedScene>(viewId, entry.ResourcePath);
            _sceneCache[viewId] = scene;
            return scene;
        }

        /// <summary>
        /// Instantiates the imported scene for <paramref name="viewId"/> as a <see cref="Node3D"/>, or returns
        /// <c>null</c> when unmapped, missing, or loading fails. Runs a one-time ADR-0019 triangle-budget check
        /// on first instantiation. Intended for view setup and boot-time pool pre-instantiation, not per-frame calls.
        /// </summary>
        public Node3D? TryInstantiate(string viewId)
        {
            PackedScene? scene = TryGetScene(viewId);
            if (scene == null) return null;

            Node? node = null;
            try
            {
                node = scene.Instantiate();
                if (node is not Node3D root)
                {
                    WarnOnce($"[assets] view '{viewId}' root node is '{node?.GetType().Name ?? "null"}', expected Node3D; falling back.");
                    node?.Free();
                    _sceneCache[viewId] = null;
                    return null;
                }
                RecordAndCheckTriangleBudget(viewId, root);
                return root;
            }
            catch (Exception ex)
            {
                node?.Free();
                WarnOnce($"[assets] failed to instantiate view '{viewId}': {ex.Message}");
                _sceneCache[viewId] = null;
                return null;
            }
        }

        /// <summary>
        /// Instantiates the imported model for <paramref name="viewId"/> or invokes <paramref name="proceduralFallback"/>
        /// when unmapped or unavailable.
        /// </summary>
        public Node3D InstantiateOrFallback(string viewId, Func<Node3D> proceduralFallback)
        {
            if (proceduralFallback == null) throw new ArgumentNullException(nameof(proceduralFallback));
            return TryInstantiate(viewId) ?? proceduralFallback();
        }

        /// <summary>
        /// Extracts and caches the primary <see cref="Mesh"/> from the imported model for <paramref name="viewId"/>,
        /// or returns <c>null</c> when unmapped, missing, or the scene contains no <see cref="MeshInstance3D"/>.
        /// Never throws; subsequent calls return the cached mesh with zero allocations.
        /// </summary>
        public Mesh? TryGetMesh(string viewId)
        {
            if (string.IsNullOrEmpty(viewId)) return null;
            EnsureManifestLoaded();
            if (_meshCache.TryGetValue(viewId, out var cached)) return cached;

            PackedScene? scene = TryGetScene(viewId);
            if (scene == null) return null;

            Node? instance = null;
            try
            {
                instance = scene.Instantiate();
                if (instance == null)
                {
                    _meshCache[viewId] = null;
                    return null;
                }
                RecordAndCheckTriangleBudget(viewId, instance);
                Mesh? mesh = FindFirstMesh(instance);
                if (mesh == null)
                    WarnOnce($"[assets] view '{viewId}' has no MeshInstance3D with a Mesh; falling back.");
                _meshCache[viewId] = mesh;
                return mesh;
            }
            catch (Exception ex)
            {
                WarnOnce($"[assets] failed to extract mesh for view '{viewId}': {ex.Message}");
                _meshCache[viewId] = null;
                return null;
            }
            finally
            {
                instance?.Free();
            }
        }

        /// <summary>
        /// Returns the cached imported <see cref="Mesh"/> for <paramref name="viewId"/>, or
        /// <paramref name="proceduralFallback"/> when no imported mesh is available (zero allocations).
        /// </summary>
        public Mesh GetMeshOrFallback(string viewId, Mesh proceduralFallback) =>
            TryGetMesh(viewId) ?? proceduralFallback;

        /// <summary>
        /// Returns the cached imported <see cref="Mesh"/> for <paramref name="viewId"/>, or invokes
        /// <paramref name="proceduralFallback"/> when no imported mesh is available.
        /// </summary>
        public Mesh GetMeshOrFallback(string viewId, Func<Mesh> proceduralFallback)
        {
            if (proceduralFallback == null) throw new ArgumentNullException(nameof(proceduralFallback));
            return TryGetMesh(viewId) ?? proceduralFallback();
        }

        /// <summary>
        /// Returns the cached imported <see cref="Texture2D"/> mapped under <c>textures</c> for
        /// <paramref name="textureId"/>, or <c>null</c> when unmapped, missing, or invalid. Never throws.
        /// </summary>
        public Texture2D? TryGetTexture(string textureId)
        {
            if (string.IsNullOrEmpty(textureId)) return null;
            EnsureManifestLoaded();
            if (_textureCache.TryGetValue(textureId, out var cached)) return cached;
            if (!_textureEntries.TryGetValue(textureId, out string? path)) return null;

            Texture2D? texture = LoadResourceSafe<Texture2D>(textureId, path);
            _textureCache[textureId] = texture;
            return texture;
        }

        /// <summary>Clears all cached manifest entries and loaded Godot resources.</summary>
        public void ClearCache()
        {
            _sceneCache.Clear();
            _meshCache.Clear();
            _textureCache.Clear();
            _triangleCounts.Clear();
            _viewEntries.Clear();
            _textureEntries.Clear();
            _budgets.Clear();
            _budgets["prop.mailbox"] = MailboxTriangleBudget;
            _manifestLoaded = false;
        }

        /// <summary>Counts triangles across every surface of <paramref name="mesh"/>. Returns 0 on null or unreadable meshes.</summary>
        public static int CountTriangles(Mesh? mesh)
        {
            if (mesh == null) return 0;
            int total = 0;
            int surfaces = mesh.GetSurfaceCount();
            for (int s = 0; s < surfaces; s++)
            {
                Godot.Collections.Array arrays = mesh.SurfaceGetArrays(s);
                if (arrays == null || arrays.Count <= (int)Mesh.ArrayType.Vertex) continue;

                Mesh.PrimitiveType primitive = mesh is ArrayMesh arrayMesh
                    ? arrayMesh.SurfaceGetPrimitiveType(s)
                    : Mesh.PrimitiveType.Triangles;

                int count = 0;
                if (arrays.Count > (int)Mesh.ArrayType.Index)
                {
                    Variant indices = arrays[(int)Mesh.ArrayType.Index];
                    if (indices.VariantType == Variant.Type.PackedInt32Array)
                        count = indices.AsInt32Array().Length;
                }
                if (count == 0)
                {
                    Variant vertices = arrays[(int)Mesh.ArrayType.Vertex];
                    if (vertices.VariantType == Variant.Type.PackedVector3Array)
                        count = vertices.AsVector3Array().Length;
                }

                total += primitive switch
                {
                    Mesh.PrimitiveType.Triangles => count / 3,
                    Mesh.PrimitiveType.TriangleStrip => count >= 3 ? count - 2 : 0,
                    _ => 0,
                };
            }
            return total;
        }

        /// <summary>Counts total triangles across all <see cref="MeshInstance3D"/> nodes in the subtree rooted at <paramref name="root"/>.</summary>
        public static int CountTriangles(Node? root)
        {
            if (root == null) return 0;
            int total = 0;
            var stack = new Stack<Node>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                Node current = stack.Pop();
                if (current is MeshInstance3D meshInstance && meshInstance.Mesh != null)
                    total += CountTriangles(meshInstance.Mesh);
                int childCount = current.GetChildCount();
                for (int i = 0; i < childCount; i++)
                    stack.Push(current.GetChild(i));
            }
            return total;
        }

        private void EnsureManifestLoaded()
        {
            if (_manifestLoaded) return;
            _manifestLoaded = true;

            try
            {
                if (!FileAccess.FileExists(_manifestPath)) return;
                byte[] bytes = FileAccess.GetFileAsBytes(_manifestPath);
                Error err = FileAccess.GetOpenError();
                if (err != Error.Ok || bytes == null || bytes.Length == 0)
                {
                    if (err != Error.Ok)
                        WarnOnce($"[assets] unable to read manifest '{_manifestPath}' ({err}); using procedural views.");
                    return;
                }

                using JsonDocument doc = JsonDocument.Parse(bytes);
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    WarnOnce($"[assets] manifest '{_manifestPath}' root must be a JSON object; using procedural views.");
                    return;
                }

                if (root.TryGetProperty("budgets", out JsonElement budgetsEl) && budgetsEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty prop in budgetsEl.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out int maxTris) && maxTris > 0)
                            _budgets[prop.Name] = maxTris;
                    }
                }

                if (root.TryGetProperty("views", out JsonElement viewsEl) && viewsEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty prop in viewsEl.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.String)
                        {
                            string? path = prop.Value.GetString();
                            if (!string.IsNullOrWhiteSpace(path))
                                _viewEntries[prop.Name] = new ViewEntry(path, 0);
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.Object
                            && prop.Value.TryGetProperty("path", out JsonElement pathEl)
                            && pathEl.ValueKind == JsonValueKind.String)
                        {
                            string? path = pathEl.GetString();
                            int maxTris = 0;
                            if (prop.Value.TryGetProperty("maxTris", out JsonElement maxEl)
                                && maxEl.ValueKind == JsonValueKind.Number
                                && maxEl.TryGetInt32(out int parsed) && parsed > 0)
                            {
                                maxTris = parsed;
                            }
                            if (!string.IsNullOrWhiteSpace(path))
                                _viewEntries[prop.Name] = new ViewEntry(path, maxTris);
                        }
                    }
                }

                if (root.TryGetProperty("textures", out JsonElement texturesEl) && texturesEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty prop in texturesEl.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.String)
                        {
                            string? path = prop.Value.GetString();
                            if (!string.IsNullOrWhiteSpace(path))
                                _textureEntries[prop.Name] = path;
                        }
                        else if (prop.Value.ValueKind == JsonValueKind.Object
                            && prop.Value.TryGetProperty("path", out JsonElement pathEl)
                            && pathEl.ValueKind == JsonValueKind.String)
                        {
                            string? path = pathEl.GetString();
                            if (!string.IsNullOrWhiteSpace(path))
                                _textureEntries[prop.Name] = path;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                WarnOnce($"[assets] failed to parse manifest '{_manifestPath}': {ex.Message}; using procedural views.");
            }
        }

        private static T? LoadResourceSafe<T>(string id, string path) where T : Resource
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !ResourceLoader.Exists(path))
                {
                    WarnOnce($"[assets] asset '{id}' at '{path}' was not found; falling back to procedural view.");
                    return null;
                }

                Resource? resource = ResourceLoader.Load(path);
                if (resource is T typed) return typed;

                WarnOnce($"[assets] asset '{id}' at '{path}' loaded as '{resource?.GetType().Name ?? "null"}', expected {typeof(T).Name}; falling back.");
                return null;
            }
            catch (Exception ex)
            {
                WarnOnce($"[assets] failed to load asset '{id}' at '{path}': {ex.Message}; falling back.");
                return null;
            }
        }

        private int RecordAndCheckTriangleBudget(string viewId, Node root)
        {
            if (_triangleCounts.TryGetValue(viewId, out int cached)) return cached;

            int triangles;
            try { triangles = CountTriangles(root); }
            catch { triangles = 0; }
            _triangleCounts[viewId] = triangles;

            int budget = GetTriangleBudget(viewId);
            if (budget > 0 && triangles > budget)
            {
                WarnOnce($"[assets] view '{viewId}' exceeds triangle budget: {triangles} tris > {budget} tris (ADR-0019).");
            }
            return triangles;
        }

        private static Mesh? FindFirstMesh(Node root)
        {
            var stack = new Stack<Node>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                Node current = stack.Pop();
                if (current is MeshInstance3D meshInstance && meshInstance.Mesh != null)
                    return meshInstance.Mesh;
                for (int i = current.GetChildCount() - 1; i >= 0; i--)
                    stack.Push(current.GetChild(i));
            }
            return null;
        }

        private static void WarnOnce(string message)
        {
            try { GD.PushWarning(message); }
            catch { /* Guard against calls outside an initialized Godot runtime. */ }
        }
    }
}
