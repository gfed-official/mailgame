using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Sim.Content;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// Renders each <see cref="BuildingDef"/> once into a session-cached 128×128 transparent
    /// <see cref="ImageTexture"/> using an off-screen <see cref="SubViewport"/> (own World3D,
    /// 3/4 camera framed to the mesh AABB, warm key + cool fill lights) and the same mesh builders
    /// the world uses (<see cref="ConstructsView.DrawPreview"/>). Skips rendering cleanly when
    /// headless or using the dummy renderer so cards fall back to their footprint silhouette.
    /// </summary>
    public partial class BuildThumbnails : Node
    {
        public const int ThumbSize = 128;
        private const int ParallelSlots = 4;
        private const float CameraFov = 32f;
        private const float FrameFill = 0.84f;
        private const int WaitFrames = 2;

        // 3/4 view direction from model center toward the camera (+X, +Y, +Z).
        private static readonly Vector3 ViewDir = new Vector3(0.68f, 0.56f, 0.78f).Normalized();

        private sealed class RenderSlot
        {
            public SubViewport Viewport = null!;
            public Camera3D Camera = null!;
            public Node3D ModelRoot = null!;
            public BuildingDef? Current;
            public int FramesWaited;
        }

        private static readonly Dictionary<string, ImageTexture> SessionCache = new Dictionary<string, ImageTexture>();
        private static readonly HashSet<string> FailedIds = new HashSet<string>();

        private readonly Queue<BuildingDef> _queue = new Queue<BuildingDef>();
        private readonly HashSet<string> _queued = new HashSet<string>();
        private readonly List<RenderSlot> _slots = new List<RenderSlot>();

        /// <summary>Raised when a thumbnail finishes rendering and enters the session cache.</summary>
        public event Action<string, ImageTexture>? ThumbnailReady;

        /// <summary>True when the current renderer can produce off-screen 3D SubViewport textures.</summary>
        public static bool CanRender3D()
        {
            if (DisplayServer.GetName() == "headless") return false;
            string driver = RenderingServer.GetCurrentRenderingDriverName() ?? "";
            string method = RenderingServer.GetCurrentRenderingMethod() ?? "";
            if (string.Equals(driver, "dummy", StringComparison.OrdinalIgnoreCase)
                || string.Equals(method, "dummy", StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }

        /// <summary>Returns the cached thumbnail for <paramref name="buildingId"/>, or null if not yet rendered / headless.</summary>
        public static ImageTexture? GetCached(string buildingId) =>
            SessionCache.TryGetValue(buildingId, out var tex) ? tex : null;

        /// <summary>Number of 3D thumbnails cached in this session.</summary>
        public int CachedCount => SessionCache.Count;

        /// <summary>True while any queued building is still waiting to finish rendering.</summary>
        public bool IsPending
        {
            get
            {
                if (_queue.Count > 0) return true;
                for (int i = 0; i < _slots.Count; i++)
                    if (_slots[i].Current != null) return true;
                return false;
            }
        }

        /// <summary>Queues any uncached buildings for lazy off-screen rendering (no-op when headless/dummy).</summary>
        public void EnsureQueued(IEnumerable<BuildingDef> defs)
        {
            if (!CanRender3D()) return;
            foreach (var def in defs)
            {
                if (SessionCache.ContainsKey(def.Id) || FailedIds.Contains(def.Id) || !_queued.Add(def.Id))
                    continue;
                _queue.Enqueue(def);
            }
        }

        public override void _Process(double delta)
        {
            if (!CanRender3D())
            {
                ClearSlots();
                return;
            }

            if (!IsPending)
            {
                ClearSlots();
                return;
            }

            EnsureSlots();
            bool anyActive = false;
            for (int i = 0; i < _slots.Count; i++)
            {
                var slot = _slots[i];
                if (slot.Current != null)
                {
                    slot.FramesWaited++;
                    if (slot.FramesWaited >= WaitFrames)
                        FinishSlot(slot);
                }

                if (slot.Current == null && _queue.Count > 0)
                    StartSlot(slot, _queue.Dequeue());

                if (slot.Current != null) anyActive = true;
            }

            if (!anyActive && _queue.Count == 0)
                ClearSlots();
        }

        public override void _ExitTree()
        {
            _queue.Clear();
            _queued.Clear();
            ClearSlots();
        }

        private void EnsureSlots()
        {
            if (_slots.Count > 0) return;
            int count = Math.Min(ParallelSlots, Math.Max(1, _queue.Count));
            for (int i = 0; i < count; i++)
                _slots.Add(CreateSlot(i));
        }

        private RenderSlot CreateSlot(int index)
        {
            var vp = new SubViewport
            {
                Name = $"ThumbViewport{index}",
                Size = new Vector2I(ThumbSize, ThumbSize),
                OwnWorld3D = true,
                TransparentBg = true,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
                RenderTargetClearMode = SubViewport.ClearMode.Always,
                Msaa3D = WorldView.Cheap ? Viewport.Msaa.Disabled : Viewport.Msaa.Msaa2X,
                GuiDisableInput = true,
            };

            var env = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.ClearColor,
                BackgroundColor = new Color(0f, 0f, 0f, 0f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color("fff6e8"),
                AmbientLightEnergy = 0.78f,
                ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
                TonemapMode = Godot.Environment.ToneMapper.Linear,
            };
            vp.AddChild(new WorldEnvironment { Name = "Env", Environment = env });

            var keyLight = new DirectionalLight3D
            {
                Name = "KeyLight",
                LightColor = new Color("fff8eb"),
                LightEnergy = 1.15f,
                ShadowEnabled = false,
            };
            keyLight.RotationDegrees = new Vector3(-42f, 28f, 0f);
            vp.AddChild(keyLight);

            var fillLight = new DirectionalLight3D
            {
                Name = "FillLight",
                LightColor = new Color("b8d4f2"),
                LightEnergy = 0.42f,
                ShadowEnabled = false,
            };
            fillLight.RotationDegrees = new Vector3(-24f, -138f, 0f);
            vp.AddChild(fillLight);

            var camera = new Camera3D
            {
                Name = "Camera",
                Fov = CameraFov,
                Current = true,
                Near = 0.05f,
                Far = 80f,
            };
            vp.AddChild(camera);

            var root = new Node3D { Name = "Model" };
            vp.AddChild(root);

            AddChild(vp);
            return new RenderSlot { Viewport = vp, Camera = camera, ModelRoot = root };
        }

        private void StartSlot(RenderSlot slot, BuildingDef def)
        {
            try
            {
                ClearModel(slot.ModelRoot);
                var batch = new MeshBatch();
                ConstructsView.DrawPreview(batch, def);
                batch.Flush(slot.ModelRoot, "Preview", castShadows: false);
                FrameCamera(slot.Camera, ComputeBounds(slot.ModelRoot, def));
                slot.Current = def;
                slot.FramesWaited = 0;
                slot.Viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            }
            catch (Exception ex)
            {
                GD.PushWarning($"BuildThumbnails: failed to prepare preview for '{def.Id}': {ex.Message}");
                FailedIds.Add(def.Id);
                slot.Current = null;
                ClearModel(slot.ModelRoot);
            }
        }

        private void FinishSlot(RenderSlot slot)
        {
            var def = slot.Current!;
            slot.Current = null;
            try
            {
                var image = slot.Viewport.GetTexture()?.GetImage();
                if (image != null && !image.IsEmpty())
                {
                    var texture = ImageTexture.CreateFromImage(image);
                    SessionCache[def.Id] = texture;
                    ThumbnailReady?.Invoke(def.Id, texture);
                }
                else
                {
                    FailedIds.Add(def.Id);
                }
            }
            catch (Exception ex)
            {
                GD.PushWarning($"BuildThumbnails: failed to read texture for '{def.Id}': {ex.Message}");
                FailedIds.Add(def.Id);
            }
            finally
            {
                ClearModel(slot.ModelRoot);
            }
        }

        private static Aabb ComputeBounds(Node3D root, BuildingDef def)
        {
            bool hasBounds = false;
            Aabb total = default;

            void Expand(Vector3 p)
            {
                if (!hasBounds)
                {
                    total = new Aabb(p, Vector3.Zero);
                    hasBounds = true;
                }
                else
                {
                    total = total.Expand(p);
                }
            }

            void ExpandBox(Aabb box, Transform3D xform)
            {
                var min = box.Position;
                var size = box.Size;
                for (int i = 0; i < 8; i++)
                {
                    var corner = min + new Vector3(
                        (i & 1) != 0 ? size.X : 0f,
                        (i & 2) != 0 ? size.Y : 0f,
                        (i & 4) != 0 ? size.Z : 0f);
                    Expand(xform * corner);
                }
            }

            foreach (var child in root.GetChildren())
            {
                if (child is MultiMeshInstance3D { Multimesh: { Mesh: { } mesh } mm })
                {
                    var meshBox = mesh.GetAabb();
                    int count = mm.InstanceCount;
                    for (int i = 0; i < count; i++)
                        ExpandBox(meshBox, mm.GetInstanceTransform(i));
                }
                else if (child is MeshInstance3D { Mesh: { } single } mi)
                {
                    ExpandBox(single.GetAabb(), mi.Transform);
                }
            }

            if (!hasBounds || total.Size.LengthSquared() < 1e-4f)
            {
                float w = Math.Max(1, def.Width) * 2f;
                float l = Math.Max(1, def.Length) * 2f;
                float h = Math.Max(0.8f, def.Height);
                total = new Aabb(new Vector3(-w * 0.5f, 0f, -l * 0.5f), new Vector3(w, h, l));
            }
            return total;
        }

        private static void FrameCamera(Camera3D camera, Aabb bounds)
        {
            var center = bounds.GetCenter();
            var camRight = Vector3.Up.Cross(ViewDir).Normalized();
            var camUp = ViewDir.Cross(camRight).Normalized();
            float tanHalf = Mathf.Tan(Mathf.DegToRad(CameraFov * 0.5f)) * FrameFill;

            float dist = 1.5f;
            var min = bounds.Position;
            var size = bounds.Size;
            for (int i = 0; i < 8; i++)
            {
                var corner = min + new Vector3(
                    (i & 1) != 0 ? size.X : 0f,
                    (i & 2) != 0 ? size.Y : 0f,
                    (i & 4) != 0 ? size.Z : 0f) - center;
                float x = Mathf.Abs(corner.Dot(camRight));
                float y = Mathf.Abs(corner.Dot(camUp));
                float z = corner.Dot(ViewDir);
                dist = Mathf.Max(dist, z + Mathf.Max(x, y) / tanHalf);
            }

            camera.Near = Mathf.Max(0.05f, dist * 0.05f);
            camera.Far = dist + size.Length() * 2f + 12f;
            camera.LookAtFromPosition(center + ViewDir * dist, center, Vector3.Up);
        }

        private static void ClearModel(Node3D root)
        {
            foreach (var child in root.GetChildren())
            {
                root.RemoveChild(child);
                child.QueueFree();
            }
        }

        private void ClearSlots()
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                var vp = _slots[i].Viewport;
                if (IsInstanceValid(vp))
                {
                    if (vp.GetParent() == this) RemoveChild(vp);
                    vp.QueueFree();
                }
            }
            _slots.Clear();
        }
    }
}
