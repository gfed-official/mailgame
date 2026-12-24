using System;
using System.Collections.Generic;
using Godot;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// The mail riding the belts (doc 07 §8 BeltSegmentView: "instances item meshes via MultiMesh
    /// along the segment path"): one instance per item, where the client's belt sim has it this
    /// frame, in its lane, sized by its kind — an envelope lies flat, a parcel stands — and in the
    /// colour of the house it is for, so a line of mail shows where it is going. A segment more than
    /// 60 m from the camera (doc 07 §5, <see cref="BeltLod"/>) has its pieces hidden and its tiles drawn
    /// with the busy-belt surface instead; the belt sim under it goes on as before.
    /// </summary>
    public partial class BeltItemsView : Node3D
    {
        private ClientRuntime? _client;
        private MultiMeshInstance3D? _instances;
        private MultiMesh? _mesh;

        /// <summary>Items drawn as of the last frame.</summary>
        public int Drawn { get; private set; }
        /// <summary>Segments drawn far as of the last frame.</summary>
        public int FarSegments { get; private set; }

        /// <summary>A segment's ground box in metres and its mode as of the last frame.</summary>
        private sealed class Lod
        {
            public float X0, Z0, X1, Z1;
            public bool Far;
            public int Seen;
        }

        private readonly Dictionary<BeltSegment, Lod> _lods = new Dictionary<BeltSegment, Lod>();
        private MultiMeshInstance3D? _farInstances;
        private MultiMesh? _farMesh;
        private float[] _frontScratch = new float[64];
        private int _frame;
        private bool _farChanged;

        /// <summary>Doc 07 §5's far rendering on (the default); <c>--no-belt-lod</c> draws every piece at any distance, for a before/after capture.</summary>
        public static bool LodEnabled = true;
        /// <summary>A check's eye instead of the camera's (the smoke lifts it to see a belt go far); null in the game.</summary>
        public Vector3? EyeOverride;
        /// <summary>Busy-belt tiles laid as of the last frame.</summary>
        public int FarTiles => _farMesh?.VisibleInstanceCount ?? 0;

        /// <summary>Whether a segment was drawn far in the last frame (the smoke's check).</summary>
        public bool IsFar(BeltSegment s) => _lods.TryGetValue(s, out var lod) && lod.Far;

        public void Setup(ClientRuntime client)
        {
            _client = client;
            _mesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = MeshKit.RoundedBox(Vector3.One, 0.08f, 2),
                InstanceCount = 256,
                VisibleInstanceCount = 0,
            };
            _instances = new MultiMeshInstance3D
            {
                Name = "BeltItems",
                Multimesh = _mesh,
                MaterialOverride = MeshKit.ApplyPreset(new StandardMaterial3D { VertexColorUseAsAlbedo = true }, MeshKit.Matte),
            };
            AddChild(_instances);
            _farMesh = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = new PlaneMesh { Size = new Vector2(SimConstants.TileSize, 0.56f) },
                InstanceCount = 64,
                VisibleInstanceCount = 0,
            };
            _farInstances = new MultiMeshInstance3D { Name = "FarBelts", Multimesh = _farMesh, MaterialOverride = Shaders.BusyBelt(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(_farInstances);
        }

        public override void _Process(double delta) => Refresh();

        public void Refresh()
        {
            var world = _client?.World;
            if (world == null || _mesh == null) return;
            var belts = world.Belts;
            int n = belts.ItemCount;
            if (n > _mesh.InstanceCount)
            {
                _mesh.VisibleInstanceCount = 0;
                _mesh.InstanceCount = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)n);
            }
            int i = 0;
            float tickFraction = _client!.TickFraction;
            _frame++;
            var camera = GetViewport()?.GetCamera3D();
            var eye = EyeOverride ?? (camera != null ? camera.GlobalPosition : Vector3.Zero);
            int far = 0;
            foreach (var s in belts.Segments)
            {
                if (!_lods.TryGetValue(s, out var lod)) _lods[s] = lod = NewLod(world, s);
                lod.Seen = _frame;
                bool wasFar = lod.Far;
                lod.Far = LodEnabled && (camera != null || EyeOverride != null) && BeltLod.Far(wasFar, BeltLod.Distance(eye.X, eye.Y - world.Map.HeightAt(eye.X, eye.Z), eye.Z, lod.X0, lod.Z0, lod.X1, lod.Z1));
                if (lod.Far != wasFar) _farChanged = true;
                if (lod.Far)
                {
                    far++;
                    continue;
                }
                int count = s.Items.Count;
                if (count == 0) continue;
                if (_frontScratch.Length < count) _frontScratch = new float[System.Math.Max(count, _frontScratch.Length * 2)];
                var fronts = _frontScratch.AsSpan(0, count);
                BeltItemRender.ComputeFrontPositions(world, s, tickFraction, fronts);
                for (int j = 0; j < count; j++)
                {
                    if (i >= _mesh.InstanceCount) break;
                    var it = s.Items[j];
                    float center = Mathf.Max(0f, fronts[j] - it.Length * 0.5f);
                    belts.PointAt(s, center, it.Lane, out float x, out float z, out float yaw);
                    var kind = it.Mail.Kind < world.Content.MailKinds.Count ? world.Content.MailKinds[it.Mail.Kind] : null;
                    var size = Size(kind?.Id);
                    float y = belts.DeckSurfaceYAt(s, center, it.Lane) + 0.04f + size.Y * 0.5f;
                    float pitch = belts.DeckPitchAt(s, center, it.Lane);
                    var basis = (pitch != 0f ? new Basis(Vector3.Up, yaw) * new Basis(Vector3.Back, pitch) : new Basis(Vector3.Up, yaw)).ScaledLocal(size);
                    _mesh.SetInstanceTransform(i, new Transform3D(basis, new Vector3(x, y, z)));
                    var dest = world.Map.FindDestination(it.Mail.Address);
                    var colour = dest != null ? Palette.HouseColour(dest.Variant) : new Color("f2ead8");
                    // Paper is pale with the house's colour; a parcel is cardboard with it as a label.
                    _mesh.SetInstanceColor(i, kind != null && kind.MaxStack > 1 ? colour.Lerp(Colors.White, 0.45f) : colour.Lerp(new Color("b98a55"), 0.55f));
                    i++;
                }
            }
            _mesh.VisibleInstanceCount = i;
            Drawn = i;
            // Segments gone with a compile are let go of; the far surface is laid again only when the far set changed.
            if (_lods.Count > belts.Segments.Count)
            {
                var gone = new List<BeltSegment>();
                foreach (var kv in _lods) if (kv.Value.Seen != _frame) gone.Add(kv.Key);
                foreach (var g in gone) _lods.Remove(g);
                _farChanged = true;
            }
            if (_farChanged || far != FarSegments) LayFarSurface(world, belts);
            FarSegments = far;
        }

        private static Lod NewLod(ClientWorld world, BeltSegment s)
        {
            var lod = new Lod { X0 = float.MaxValue, Z0 = float.MaxValue, X1 = float.MinValue, Z1 = float.MinValue };
            foreach (int t in s.Tiles)
            {
                float x = t % world.Map.Cols * SimConstants.TileSize, z = t / world.Map.Cols * SimConstants.TileSize;
                lod.X0 = Mathf.Min(lod.X0, x);
                lod.Z0 = Mathf.Min(lod.Z0, z);
                lod.X1 = Mathf.Max(lod.X1, x + SimConstants.TileSize);
                lod.Z1 = Mathf.Max(lod.Z1, z + SimConstants.TileSize);
            }
            return lod;
        }

        /// <summary>The busy-belt surface on every tile of every far segment, turned the way its belt runs.</summary>
        private void LayFarSurface(ClientWorld world, BeltNetwork belts)
        {
            _farChanged = false;
            if (_farMesh == null) return;
            int n = 0;
            foreach (var s in belts.Segments) if (_lods.TryGetValue(s, out var lod) && lod.Far) n += s.Tiles.Count;
            if (n > _farMesh.InstanceCount)
            {
                _farMesh.VisibleInstanceCount = 0;
                _farMesh.InstanceCount = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)n);
            }
            int i = 0;
            foreach (var s in belts.Segments)
            {
                if (!_lods.TryGetValue(s, out var lod) || !lod.Far) continue;
                for (int k = 0; k < s.Tiles.Count; k++)
                {
                    int t = s.Tiles[k];
                    int tx = t % world.Map.Cols, tz = t / world.Map.Cols;
                    float x = (tx + 0.5f) * SimConstants.TileSize, z = (tz + 0.5f) * SimConstants.TileSize;
                    int dir = world.Constructs.At(tx, tz)?.Rotation ?? 0;
                    float mid = s.TileStart(BeltNetwork.LaneBoth, k) + s.TileLength(BeltNetwork.LaneBoth, k) * 0.5f;
                    float y = belts.DeckSurfaceYAt(s, mid) + 0.01f;
                    float pitch = belts.DeckPitchAt(s, mid);
                    var basis = new Basis(Vector3.Up, (dir & 3) * -Mathf.Pi * 0.5f);
                    if (pitch != 0f) basis *= new Basis(Vector3.Back, pitch);
                    _farMesh.SetInstanceTransform(i++, new Transform3D(basis, new Vector3(x, y, z)));
                }
            }
            _farMesh.VisibleInstanceCount = i;
        }

        /// <summary>Along, up, across: the size of a kind of mail on a belt.</summary>
        private static Vector3 Size(string? kind) => kind switch
        {
            "postcard" => new Vector3(0.3f, 0.03f, 0.2f),
            "letter" => new Vector3(0.36f, 0.05f, 0.24f),
            "small" => new Vector3(0.36f, 0.24f, 0.3f),
            "medium" => new Vector3(0.42f, 0.36f, 0.4f),
            "large" => new Vector3(0.46f, 0.46f, 0.44f),
            "cargo" => new Vector3(1.9f, 0.9f, 1.3f),
            _ => new Vector3(0.36f, 0.2f, 0.3f),
        };
    }
}
