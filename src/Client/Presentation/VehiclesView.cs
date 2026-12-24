using System.Collections.Generic;
using Godot;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Vehicles;

namespace PerformativeMail.Client.Presentation
{
    /// <summary>
    /// The vehicles of the run (doc 04 §3.1): a parked bike where it was left, turned the way it
    /// points; a ridden one under its rider — the local rider's where the prediction has them, the
    /// others' where their body is drawn —, its wheels turning with the ground it covers. A
    /// postman's bike, steel and enamel: a diamond frame in Post Office red, black tyres on
    /// spoked wheels, a sprung saddle, swept bars with a lamp, and a rack behind with the canvas
    /// mail satchel that is its cargo.
    /// </summary>
    public partial class VehiclesView : Node3D
    {
        private static readonly Color Frame = new Color("b3382c"), Steel = new Color("9aa3ad"), Tyre = new Color("1f2226"),
            Leather = new Color("5a3b25"), Canvas = new Color("c9a66b"), Strap = new Color("6e4a2e"), Lamp = new Color("fff1c1");
        private const float WheelRadius = 0.34f, WheelBase = 0.55f;
        /// <summary>The saddle's height over the ground: a rider is drawn this much higher than on foot.</summary>
        public const float SaddleRise = 0.32f;
        /// <summary>How far off the middle of a truck's cab its two seats are.</summary>
        private const float DriverSeatX = 0.45f;
        /// <summary>Lateral seat offset for the imported motorboat's narrower two-person helm bench.</summary>
        private const float MotorboatSeatX = 0.16f;
        private const float TruckGroundOffset = -0.006f;
        private const float RowboatWaterlineOffset = -0.18f;
        private const float MotorboatWaterlineOffset = -0.26f;

        private sealed class Drawn
        {
            public Node3D Root = null!;
            public Node3D FrontWheel = null!, RearWheel = null!;
            public float WheelRadius = VehiclesView.WheelRadius;
            public Vector3 Last;
            public float Heading;
            public VehicleTilt Tilt;
            public bool Placed;
            /// <summary>A boat's time on the water, for its rocking.</summary>
            public float Bob;
            /// <summary>A boat's oars (its "wheels"), swept to and fro with the water covered, not turned round.</summary>
            public bool Oars;
            public float Stroke;
            /// <summary>A truck's NPC driver (doc 04 §3.2), and the cab's side windows, rolled down beside whoever sits there.</summary>
            public Node3D? Driver;
            public Node3D? LeftWindow, RightWindow;
            public float SeatOffsetX = DriverSeatX;
            /// <summary>A truck's cab: its roof, sides, windscreen and windows, not drawn for the one at its wheel.</summary>
            public Node3D? CabShell;
        }

        private readonly Dictionary<EntityId, Drawn> _drawn = new Dictionary<EntityId, Drawn>();
        private readonly List<EntityId> _gone = new List<EntityId>();
        private ClientRuntime _client = null!;
        private PlayersView? _players;

        /// <summary>Vehicles drawn, and of them those under a rider, as of the last frame.</summary>
        public int Shown { get; private set; }
        public int RiddenShown { get; private set; }

        public void Setup(ClientRuntime client, PlayersView players)
        {
            _client = client;
            _players = players;
            Sync(0.0);
        }

        public override void _Process(double delta) => Sync(delta);

        /// <summary>
        /// The parts of a vehicle drawn in <paramref name="camera"/>'s view below its horizon and within
        /// <paramref name="reach"/> m ahead — what would hide the near road from its driver (playtest f5813b5).
        /// The view is the camera's at 16:9, whatever the (headless) window is.
        /// </summary>
        public List<string> PartsBlockingNearView(EntityId id, Camera3D camera, float reach = 4f)
        {
            var blocking = new List<string>();
            if (!_drawn.TryGetValue(id, out var d)) return blocking;
            var eye = camera.GlobalPosition;
            var toView = camera.GlobalTransform.AffineInverse();
            float tanV = Mathf.Tan(Mathf.DegToRad(camera.Fov) * 0.5f), tanH = tanV * 16f / 9f;
            bool InView(Vector3 p)
            {
                var v = toView * p;
                return -v.Z > 0.05f && Mathf.Abs(v.Y) <= -v.Z * tanV && Mathf.Abs(v.X) <= -v.Z * tanH;
            }
            foreach (var mesh in d.Root.FindChildren("*", nameof(MeshInstance3D), true, false))
            {
                var m = (MeshInstance3D)mesh;
                if (!m.IsVisibleInTree()) continue;
                // Its corners, the middles of its edges and faces, and its middle, where it is turned;
                // a lamp or a mirror at the edge of the view hides nothing.
                var box = m.GetAabb();
                if (Mathf.Max(box.Size.X * m.Scale.X, Mathf.Max(box.Size.Y * m.Scale.Y, box.Size.Z * m.Scale.Z)) < 0.3f) continue;
                bool seen = false;
                for (int k = 0; k < 27 && !seen; k++)
                {
                    var p = m.GlobalTransform * (box.Position + box.Size * new Vector3(k % 3, k / 3 % 3, k / 9) * 0.5f);
                    seen = p.Y < eye.Y && p.DistanceTo(eye) < reach && InView(p);
                }
                if (seen) blocking.Add($"{m.GetParent().Name}/{m.Name} {m.GlobalTransform * box.GetCenter() - eye:0.00}");
            }
            return blocking;
        }

        /// <summary>Where a vehicle is drawn right now; false for one that is not.</summary>
        public bool TryGetPosition(EntityId id, out Vector3 position)
        {
            bool known = _drawn.TryGetValue(id, out var d);
            position = known ? d!.Root.Position : Vector3.Zero;
            return known;
        }

        /// <summary>Current drawn Euler rotation (pitch, yaw, roll) of a vehicle in radians; false if not drawn.</summary>
        public bool TryGetRotation(EntityId id, out Vector3 rotation)
        {
            bool known = _drawn.TryGetValue(id, out var d);
            rotation = known ? d!.Root.Rotation : Vector3.Zero;
            return known;
        }

        /// <summary>Re-syncs all vehicle poses immediately without advancing smoothing timers.</summary>
        public void Refresh() => Sync(0.0);

        private void Sync(double delta)
        {
            var world = _client?.World;
            int shown = 0, ridden = 0;
            if (world != null)
            {
                foreach (var v in world.Vehicles.Values)
                {
                    if (!_drawn.TryGetValue(v.Id, out var d))
                    {
                        d = v.Def.OnWater ? (v.Def.LoadingFace ? BuildMotorboat(v.Id, v.Def) : BuildRowboat(v.Id)) : v.Def.BodyOffset > 0f ? BuildTruck(v.Id, v.Def) : Build(v.Id);
                        _drawn[v.Id] = d;
                    }
                    Vector3 position;
                    float heading;
                    VehicleTilt targetTilt;
                    if (!v.Ridden && v.NpcDriving && d.Placed)
                    {
                        // Between the snapshots that move it: eased after them, without a jump.
                        float k = 1f - Mathf.Exp(-12f * (float)delta);
                        heading = Mathf.LerpAngle(d.Heading, v.Heading, k);
                        VehicleOrientation.ComputeTargetPose(world.Map, world.Constructs, v.Def, v.X, v.Z, v.Heading, out _, out float targetY);
                        var target = new Vector3(v.X, targetY, v.Z);
                        position = d.Root.Position.DistanceTo(target) > 6f ? target : d.Root.Position.Lerp(target, k);
                        VehicleOrientation.ComputeTargetPose(world.Map, world.Constructs, v.Def, position.X, position.Z, heading, out targetTilt, out float interpY);
                        if (!v.Def.OnWater) position.Y = interpY;
                    }
                    else if (!v.Ridden)
                    {
                        heading = v.Heading;
                        VehicleOrientation.ComputeTargetPose(world.Map, world.Constructs, v.Def, v.X, v.Z, heading, out targetTilt, out float groundY);
                        position = new Vector3(v.X, groundY, v.Z);
                    }
                    else if (v.Rider == world.LocalId && world.Local.Riding)
                    {
                        // Under the camera: where the local body is drawn, pointing as the prediction has it.
                        position = _players?.LocalView?.Position ?? new Vector3(world.Local.X, world.Local.Y, world.Local.Z);
                        heading = Sim.Vehicles.Vehicle.YawOf(world.Local.HeadX, world.Local.HeadZ, v.Heading);
                        VehicleOrientation.ComputeTargetPose(world.Map, world.Constructs, v.Def, position.X, position.Z, heading, out targetTilt, out _);
                    }
                    else if (_players != null && _players.TryGetPosition(v.Rider, out var body) && world.Players.TryGetValue(v.Rider, out var rider))
                    {
                        position = new Vector3(body.X, body.Y - SaddleRise, body.Z);
                        heading = rider.Ride != 0 ? rider.Heading : v.Heading;
                        VehicleOrientation.ComputeTargetPose(world.Map, world.Constructs, v.Def, position.X, position.Z, heading, out targetTilt, out _);
                    }
                    else
                    {
                        heading = v.Heading;
                        VehicleOrientation.ComputeTargetPose(world.Map, world.Constructs, v.Def, v.X, v.Z, heading, out targetTilt, out float groundY);
                        position = new Vector3(v.X, groundY, v.Z);
                    }
                    // A boat floats on the basin, rocking a little (always level: never tilted by underwater terrain).
                    if (v.Def.OnWater)
                    {
                        d.Bob += (float)delta;
                        position.Y = IslandView.BasinLevel + Mathf.Sin(d.Bob * 1.7f + v.Id.Counter) * 0.03f;
                        d.Tilt = VehicleTilt.Zero;
                    }
                    else if (!d.Placed || position.DistanceTo(d.Last) > 6f)
                    {
                        d.Tilt = targetTilt;
                    }
                    else
                    {
                        d.Tilt = VehicleOrientation.Smooth(d.Tilt, targetTilt, (float)delta);
                    }
                    Place(d, position, heading, d.Tilt);
                    if (d.Driver != null)
                    {
                        // At the wheel (the left), or beside the carrier who took it.
                        bool beside = v.Ridden;
                        d.Driver.Visible = v.NpcAboard;
                        d.Driver.Position = new Vector3(beside ? d.SeatOffsetX : -d.SeatOffsetX, 0f, 0f);
                        d.LeftWindow!.Visible = !(v.NpcAboard && !beside);
                        d.RightWindow!.Visible = !(v.NpcAboard && beside);
                    }
                    // Playtest f5813b5: from the seat the cab's roof hid the road ahead; whoever sits in it looks out over the chassis.
                    if (d.CabShell != null) d.CabShell.Visible = !(v.Ridden && v.Rider == world.LocalId && world.Local.Riding);
                    shown++;
                    if (v.Ridden) ridden++;
                }
            }
            Shown = shown;
            RiddenShown = ridden;

            int known = world?.Vehicles.Count ?? 0;
            if (_drawn.Count == known) return;
            _gone.Clear();
            foreach (var id in _drawn.Keys)
                if (world == null || !world.Vehicles.ContainsKey(id)) _gone.Add(id);
            foreach (var id in _gone)
            {
                _drawn[id].Root.QueueFree();
                _drawn.Remove(id);
            }
        }

        private static void Place(Drawn d, Vector3 position, float heading, VehicleTilt tilt)
        {
            // The wheels turn with the ground covered along the way the bike points.
            if (d.Placed)
            {
                var step = position - d.Last;
                float along = -(step.X * Mathf.Sin(heading) + step.Z * Mathf.Cos(heading));
                if (d.Oars && Mathf.Abs(along) < 3f)
                {
                    d.Stroke += Mathf.Abs(along) * 2.2f;
                    float sweep = Mathf.Sin(d.Stroke) * 0.5f, dip = Mathf.Cos(d.Stroke) * 0.12f;
                    d.FrontWheel.Rotation = new Vector3(dip, -sweep, 0f);
                    d.RearWheel.Rotation = new Vector3(dip, sweep, 0f);
                }
                else if (Mathf.Abs(along) < 3f)
                {
                    float turn = -along / d.WheelRadius;
                    d.FrontWheel.RotateObjectLocal(Vector3.Right, turn);
                    d.RearWheel.RotateObjectLocal(Vector3.Right, turn);
                }
            }
            d.Last = position;
            d.Heading = heading;
            d.Placed = true;
            d.Root.Position = position;
            d.Root.Rotation = new Vector3(tilt.Pitch, heading, tilt.Roll);
        }

        private static readonly Color HullWood = new Color("8a5a36"), HullPaint = new Color("2d6f8e"), HullInside = new Color("6b4a30"), Gunwale = new Color("e9e2d0");

        /// <summary>
        /// Doc 04 §3.1 Rowboat: a clinker hull painted the harbour's blue with a cream gunwale, two
        /// thwarts inside, pointing along −Z (yaw 0) with its waterline at <paramref name="at"/>.
        /// Ghosts draw it all in <paramref name="only"/>.
        /// </summary>
        public static void RowboatHull(MeshBatch batch, Vector3 at, float yaw, Material? only)
        {
            var basis = new Basis(Vector3.Up, yaw);
            var paint = only ?? MeshKit.Mat(HullPaint, MeshKit.Satin);
            var wood = only ?? MeshKit.Mat(HullWood, MeshKit.Matte);
            var inside = only ?? MeshKit.Mat(HullInside, MeshKit.Matte);
            var trim = only ?? MeshKit.Mat(Gunwale, MeshKit.Satin);
            void Part(Mesh mesh, Material m, Vector3 local, float yawLocal = 0f) =>
                batch.Add(mesh, m, new Transform3D(basis * new Basis(Vector3.Up, yawLocal), at + basis * local));
            // The hull: a flat bottom, straight sides aft and a V of planks closing to the stem at the bow.
            const float half = 0.5f, aft = 1.25f, waist = -0.45f, stem = -1.5f, top = 0.3f;
            Part(MeshKit.RoundedBox(new Vector3(0.9f, 0.16f, aft - waist), 0.06f), paint, new Vector3(0f, -0.12f, (aft + waist) * 0.5f));
            Part(MeshKit.RoundedBox(new Vector3(0.5f, 0.16f, waist - stem), 0.06f), paint, new Vector3(0f, -0.1f, (waist + stem) * 0.5f + 0.1f));
            float bowLength = Mathf.Sqrt(half * half + (waist - stem) * (waist - stem)), bowYaw = Mathf.Atan2(half, waist - stem);
            for (int k = -1; k <= 1; k += 2)
            {
                // A side aft, then its half of the bow; each drawn as two strakes, the upper in bare wood.
                Part(MeshKit.Box(new Vector3(0.06f, 0.26f, aft - waist)), paint, new Vector3(k * half, 0.03f, (aft + waist) * 0.5f));
                Part(MeshKit.Box(new Vector3(0.06f, 0.14f, aft - waist)), wood, new Vector3(k * (half + 0.01f), 0.21f, (aft + waist) * 0.5f));
                Part(MeshKit.Box(new Vector3(0.06f, 0.26f, bowLength)), paint, new Vector3(k * half * 0.5f, 0.03f, (waist + stem) * 0.5f), k * bowYaw);
                Part(MeshKit.Box(new Vector3(0.06f, 0.14f, bowLength)), wood, new Vector3(k * (half * 0.5f + 0.01f), 0.21f, (waist + stem) * 0.5f), k * bowYaw);
                Part(MeshKit.Box(new Vector3(0.07f, 0.06f, aft - waist + 0.04f)), trim, new Vector3(k * half, top, (aft + waist) * 0.5f));
                Part(MeshKit.Box(new Vector3(0.07f, 0.06f, bowLength)), trim, new Vector3(k * half * 0.5f, top, (waist + stem) * 0.5f), k * bowYaw);
            }
            // The transom across the stern, the floor boards inside.
            Part(MeshKit.Box(new Vector3(2f * half + 0.06f, 0.4f, 0.06f)), paint, new Vector3(0f, 0.08f, aft));
            Part(MeshKit.Box(new Vector3(2f * half + 0.08f, 0.06f, 0.08f)), trim, new Vector3(0f, top, aft));
            Part(MeshKit.Box(new Vector3(2f * half - 0.08f, 0.03f, aft - waist)), inside, new Vector3(0f, -0.02f, (aft + waist) * 0.5f));
            foreach (float z in new[] { -0.35f, 0.55f })
                Part(MeshKit.Box(new Vector3(0.92f, 0.05f, 0.26f)), wood, new Vector3(0f, 0.34f, z));
            // The stem post at the bow.
            Part(MeshKit.Box(new Vector3(0.09f, 0.5f, 0.1f)), wood, new Vector3(0f, 0.12f, stem));
        }

        /// <summary>A rowboat on the water, its two oars in their rowlocks (they sweep as it moves).</summary>
        private Drawn BuildRowboat(EntityId id)
        {
            var root = new Node3D { Name = $"Rowboat{id.Counter}" };
            AddChild(root);
            if (AssetLibrary.Default.TryInstantiate("vehicle.rowboat") is Node3D imported)
            {
                imported.Name = "Model";
                imported.Position = new Vector3(0f, RowboatWaterlineOffset, 0f);
                ApplyLowDetail(imported);
                root.AddChild(imported);
                var frontDummy = new Node3D { Name = "FrontWheel" };
                var rearDummy = new Node3D { Name = "RearWheel" };
                root.AddChild(frontDummy);
                root.AddChild(rearDummy);
                return new Drawn { Root = root, FrontWheel = frontDummy, RearWheel = rearDummy, WheelRadius = 1000f, Oars = false };
            }
            var batch = new MeshBatch();
            RowboatHull(batch, Vector3.Zero, 0f, null);
            batch.Flush(root, "Hull");
            var oarWood = MeshKit.Mat(new Color("c9a06a"), MeshKit.SatinSoft);
            var blade = MeshKit.Mat(new Color("d8d0bd"), MeshKit.SatinSoft);
            Node3D Oar(float side)
            {
                var pivot = new Node3D { Name = side < 0f ? "LeftOar" : "RightOar", Position = new Vector3(side * 0.55f, 0.36f, -0.05f) };
                root.AddChild(pivot);
                // Out over the side and down into the water.
                var shaft = new Node3D { RotationDegrees = new Vector3(0f, 0f, side * 72f) };
                pivot.AddChild(shaft);
                shaft.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.03f, 0.03f, 2.1f, 8), oarWood, new Vector3(0f, -0.65f, 0f)));
                shaft.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.05f, 0.5f, 0.16f)), blade, new Vector3(0f, -1.55f, 0f)));
                return pivot;
            }
            var left = Oar(-1f);
            var right = Oar(1f);
            return new Drawn { Root = root, FrontWheel = left, RearWheel = right, Oars = true };
        }

        /// <summary>
        /// Doc 04 §3.1 Motor Boat (design choice 112): a white workboat with the post's red band, a
        /// wheelhouse forward with dark glass and a lit mast lamp, a cargo hold aft with an amber
        /// roll-up door at the stern (its loading face), a rubbing strake and an outboard.
        /// </summary>
        private Drawn BuildMotorboat(EntityId id, Sim.Content.VehicleDef def)
        {
            var root = new Node3D { Name = $"MotorBoat{id.Counter}" };
            AddChild(root);
            if (AssetLibrary.Default.TryInstantiate("vehicle.motorboat") is Node3D imported)
            {
                imported.Name = "Model";
                imported.Position = new Vector3(0f, MotorboatWaterlineOffset, 0f);
                ApplyLowDetail(imported);
                root.AddChild(imported);
                var frontDummy = new Node3D { Name = "FrontWheel" };
                var rearDummy = new Node3D { Name = "RearWheel" };
                root.AddChild(frontDummy);
                root.AddChild(rearDummy);
                // Seated at the helm bench (z = 0.48) behind the center console windscreen and wheel.
                var importedCaptain = BuildCaptain(root, torsoY: 0.78f, zSeat: 0.48f);
                var importedNone = new Node3D { Name = "NoWindow" };
                root.AddChild(importedNone);
                return new Drawn
                {
                    Root = root, FrontWheel = frontDummy, RearWheel = rearDummy, WheelRadius = 1000f,
                    Driver = importedCaptain, LeftWindow = importedNone, RightWindow = importedNone, SeatOffsetX = MotorboatSeatX,
                };
            }
            var batch = new MeshBatch();
            var white = MeshKit.Mat(new Color("eceae3"), MeshKit.PaintedMetal);
            var red = MeshKit.Mat(new Color("c0392b"), MeshKit.PaintedMetal);
            var bottom = MeshKit.Mat(new Color("2b3440"), MeshKit.SatinSoft);
            var glass = MeshKit.Mat(new Color("1d2a33"), MeshKit.Glass);
            var amber = MeshKit.Mat(new Color("e0902a"), MeshKit.PaintedMetal);
            var rub = MeshKit.Mat(new Color("3a3a3a"), MeshKit.MatteRough);
            var deck = MeshKit.Mat(new Color("9c7b58"), MeshKit.Matte);
            float half = def.Length * 0.5f, beam = 0.85f;
            // The hull aft of the bow, the bow a V of two plates closing to the stem.
            batch.Add(MeshKit.RoundedBox(new Vector3(2f * beam, 0.75f, half + 0.9f), 0.15f), white, new Vector3(0f, 0.1f, (half - 0.9f) * 0.5f + 0.45f - 0.45f));
            batch.Add(MeshKit.RoundedBox(new Vector3(2f * beam - 0.05f, 0.3f, half + 0.8f), 0.12f), bottom, new Vector3(0f, -0.2f, (half - 0.9f) * 0.5f));
            float bowLength = Mathf.Sqrt(beam * beam + 1.3f * 1.3f), bowYaw = Mathf.Atan2(beam, 1.3f);
            for (int k = -1; k <= 1; k += 2)
            {
                batch.Add(MeshKit.Box(new Vector3(0.08f, 0.75f, bowLength)), white, new Transform3D(new Basis(Vector3.Up, k * bowYaw), new Vector3(k * beam * 0.5f, 0.1f, -half + 0.65f)));
                batch.Add(MeshKit.Box(new Vector3(0.1f, 0.14f, bowLength)), red, new Transform3D(new Basis(Vector3.Up, k * bowYaw), new Vector3(k * (beam * 0.5f + 0.01f), 0.28f, -half + 0.65f)));
                batch.Box(new Vector3(k * (beam + 0.01f), 0.28f, 0.45f), new Vector3(0.04f, 0.14f, half + 0.85f), red, 0.0f);
                batch.Box(new Vector3(k * (beam + 0.04f), 0.02f, 0.45f), new Vector3(0.06f, 0.08f, half + 0.9f), rub, 0.02f);
            }
            batch.Add(MeshKit.Box(new Vector3(2f * beam - 0.2f, 0.06f, 1.2f)), deck, new Vector3(0f, 0.46f, -half + 0.95f));
            // The wheelhouse forward of the middle.
            batch.Box(new Vector3(0f, 0.95f, -0.35f), new Vector3(1.3f, 1.0f, 1.0f), white, 0.08f);
            batch.Box(new Vector3(0f, 1.12f, -0.86f), new Vector3(1.15f, 0.42f, 0.04f), glass, 0.0f);
            for (int k = -1; k <= 1; k += 2) batch.Box(new Vector3(k * 0.66f, 1.12f, -0.35f), new Vector3(0.04f, 0.42f, 0.75f), glass, 0.0f);
            batch.Box(new Vector3(0f, 1.5f, -0.35f), new Vector3(1.45f, 0.08f, 1.15f), red, 0.03f);
            batch.Add(MeshKit.Cylinder(0.03f, 0.03f, 0.7f, 8), rub, new Vector3(0f, 1.9f, -0.3f));
            batch.Add(MeshKit.Sphere(0.06f, 10), MeshKit.Glow(new Color("ffe8a8"), 2.2f), new Vector3(0f, 2.27f, -0.3f));
            // The hold aft, its roll-up door at the stern.
            batch.Box(new Vector3(0f, 0.85f, 1.05f), new Vector3(1.4f, 0.8f, 1.5f), white, 0.06f);
            batch.Box(new Vector3(0f, 1.27f, 1.05f), new Vector3(1.48f, 0.06f, 1.58f), red, 0.02f);
            batch.Box(new Vector3(0f, 0.82f, half - 0.18f), new Vector3(1.0f, 0.65f, 0.04f), amber, 0.0f);
            for (int s = 0; s < 6; s++) batch.Box(new Vector3(0f, 0.55f + s * 0.11f, half - 0.16f), new Vector3(1.0f, 0.015f, 0.02f), rub, 0.0f);
            // The outboard on the transom.
            batch.Box(new Vector3(0f, 0.35f, half + 0.12f), new Vector3(0.35f, 0.5f, 0.3f), rub, 0.06f);
            batch.Flush(root, "Hull");
            var front = new Node3D { Name = "FrontWheel" };
            var rear = new Node3D { Name = "RearWheel" };
            root.AddChild(front);
            root.AddChild(rear);
            // Its NPC captain (doc 04 §3.3): navy and a white peaked cap, at the wheel behind the glass.
            var captain = BuildCaptain(root, torsoY: 0.85f, zSeat: -0.3f);
            var none = new Node3D { Name = "NoWindow" };
            root.AddChild(none);
            return new Drawn { Root = root, FrontWheel = front, RearWheel = rear, WheelRadius = 1000f, Driver = captain, LeftWindow = none, RightWindow = none };
        }

        private static Node3D BuildCaptain(Node3D root, float torsoY, float zSeat)
        {
            var captain = new Node3D { Name = "Captain", Visible = false };
            root.AddChild(captain);
            var navy = MeshKit.Mat(new Color("23324f"), MeshKit.Matte);
            var skin = MeshKit.Mat(new Color("d9a679"), MeshKit.SatinSoft);
            var cap = MeshKit.Mat(new Color("f2f0ea"), MeshKit.Matte);
            captain.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.42f, 0.5f, 0.3f), 0.1f), navy, new Vector3(0f, torsoY, zSeat)));
            captain.AddChild(MeshKit.Instance(MeshKit.Sphere(0.14f, 12), skin, new Vector3(0f, torsoY + 0.35f, zSeat - 0.02f)));
            captain.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.15f, 0.15f, 0.08f, 12), cap, new Vector3(0f, torsoY + 0.48f, zSeat - 0.02f)));
            captain.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.2f, 0.02f, 0.12f)), MeshKit.Mat(new Color("1a1a1a"), MeshKit.Satin), new Vector3(0f, torsoY + 0.45f, zSeat - 0.17f)));
            ApplyLowDetail(captain);
            return captain;
        }

        /// <summary>A bike pointing along −Z (yaw 0), its wheels on the ground.</summary>
        private Drawn Build(EntityId id)
        {
            var root = new Node3D { Name = $"Bike{id.Counter}" };
            AddChild(root);
            if (AssetLibrary.Default.TryInstantiate("vehicle.bike") is Node3D imported)
            {
                imported.Name = "Model";
                ApplyLowDetail(imported);
                root.AddChild(imported);
                var frontDummy = new Node3D { Name = "FrontWheel", Position = new Vector3(0f, WheelRadius, -WheelBase) };
                var rearDummy = new Node3D { Name = "RearWheel", Position = new Vector3(0f, WheelRadius, WheelBase) };
                root.AddChild(frontDummy);
                root.AddChild(rearDummy);
                return new Drawn { Root = root, FrontWheel = frontDummy, RearWheel = rearDummy };
            }
            var frame = MeshKit.Mat(Frame, MeshKit.PaintedMetal);
            var steel = MeshKit.Mat(Steel, MeshKit.Steel);
            var tyre = MeshKit.Mat(Tyre, MeshKit.MatteRough);
            var leather = MeshKit.Mat(Leather, MeshKit.SatinSoft);

            var front = Wheel(root, "FrontWheel", new Vector3(0f, WheelRadius, -WheelBase), tyre, steel);
            var rear = Wheel(root, "RearWheel", new Vector3(0f, WheelRadius, WheelBase), tyre, steel);

            var hubF = new Vector3(0f, WheelRadius, -WheelBase);
            var hubR = new Vector3(0f, WheelRadius, WheelBase);
            var crank = new Vector3(0f, 0.3f, 0.02f);
            var seat = new Vector3(0f, 0.82f, 0.2f);
            var head = new Vector3(0f, 0.84f, -0.4f);
            var headLow = new Vector3(0f, 0.72f, -0.44f);
            Tube(root, seat, head, 0.026f, frame);
            Tube(root, headLow, crank, 0.03f, frame);
            Tube(root, crank, seat, 0.028f, frame);
            foreach (float side in new[] { -0.05f, 0.05f })
            {
                Tube(root, crank + new Vector3(side, 0f, 0f), hubR + new Vector3(side, 0f, 0f), 0.016f, frame);
                Tube(root, seat + new Vector3(side * 0.6f, -0.04f, 0f), hubR + new Vector3(side, 0f, 0f), 0.014f, frame);
                Tube(root, headLow + new Vector3(side * 0.7f, 0f, 0f), hubF + new Vector3(side, 0f, 0f), 0.016f, steel);
            }
            // The head tube and the stem; the bars swept back to the rider.
            Tube(root, headLow, head + new Vector3(0f, 0.12f, 0.02f), 0.032f, frame);
            var bar = head + new Vector3(0f, 0.14f, 0.04f);
            Tube(root, bar + new Vector3(-0.26f, 0.02f, 0.1f), bar + new Vector3(0.26f, 0.02f, 0.1f), 0.014f, steel);
            foreach (float side in new[] { -0.27f, 0.27f })
                root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.02f, 0.02f, 0.1f, 10), leather, bar + new Vector3(side, 0.02f, 0.1f), new Vector3(0f, 0f, 90f)));
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.05f, 0.045f, 0.07f, 14), steel, head + new Vector3(0f, 0.02f, -0.06f), new Vector3(90f, 0f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.Sphere(0.035f, 12), MeshKit.Glow(Lamp, 1.6f), head + new Vector3(0f, 0.02f, -0.1f)));

            // The saddle on its post, the cranks and pedals.
            Tube(root, seat, seat + new Vector3(0f, 0.1f, 0.03f), 0.016f, steel);
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.16f, 0.06f, 0.26f), 0.03f), leather, seat + new Vector3(0f, 0.13f, 0.03f)));
            root.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.08f, 0.08f, 0.03f, 18), steel, crank + new Vector3(0.06f, 0f, 0f), new Vector3(0f, 0f, 90f)));
            foreach (float side in new[] { -1f, 1f })
            {
                var pedal = crank + new Vector3(side * 0.13f, side * 0.13f, 0f);
                Tube(root, crank + new Vector3(side * 0.07f, 0f, 0f), pedal, 0.012f, steel);
                root.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.09f, 0.02f, 0.06f)), tyre, pedal + new Vector3(side * 0.04f, 0f, 0f)));
            }
            Tube(root, crank + new Vector3(0.07f, 0f, 0f), hubR + new Vector3(0.07f, 0f, 0f), 0.008f, MeshKit.Mat(Tyre, MeshKit.Iron));

            // The rack over the rear wheel, and the satchel strapped to it: the cargo.
            var rackTop = hubR + new Vector3(0f, 0.42f, 0.02f);
            root.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.24f, 0.02f, 0.4f)), steel, rackTop));
            foreach (float side in new[] { -0.11f, 0.11f })
                Tube(root, rackTop + new Vector3(side, 0f, 0.16f), hubR + new Vector3(side * 0.6f, 0f, 0f), 0.01f, steel);
            var satchel = MeshKit.Mat(Canvas, MeshKit.Matte);
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.34f, 0.24f, 0.36f), 0.06f), satchel, rackTop + new Vector3(0f, 0.13f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.36f, 0.06f, 0.3f), 0.03f), MeshKit.Mat(Canvas.Darkened(0.15f), MeshKit.Matte), rackTop + new Vector3(0f, 0.25f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.37f, 0.25f, 0.04f)), MeshKit.Mat(Strap, MeshKit.SatinSoft), rackTop + new Vector3(0f, 0.13f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.01f, 0.1f, 0.12f)), MeshKit.Mat(Palette.Intake, MeshKit.Satin), rackTop + new Vector3(0.175f, 0.13f, 0.08f)));

            // Mudguards and the kickstand it stands on.
            foreach (var hub in new[] { hubF, hubR })
                root.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.07f, 0.015f, 0.42f)), frame, hub + new Vector3(0f, WheelRadius + 0.05f, 0f)));
            Tube(root, crank + new Vector3(-0.05f, 0f, 0.08f), new Vector3(-0.2f, 0.01f, 0.16f), 0.012f, steel);

            return new Drawn { Root = root, FrontWheel = front, RearWheel = rear };
        }

        private static readonly Color VanBody = new Color("efe9dc"), VanStripe = new Color("c23a2b"), VanGlass = new Color("27323b"), VanTrim = new Color("3a3f46");
        private const float TruckWheel = 0.4f;

        /// <summary>
        /// A Mail Truck pointing along −Z (doc 04 §3.1), after the reference's chunky delivery vans:
        /// a cream body on a dark chassis, a cab with a wide dark windscreen and a taller cargo box
        /// behind with the post's red band; at its rear the roll-up door of its loading face in the
        /// belts' amber, lamps lit in front, four fat wheels on two axles.
        /// </summary>
        private Drawn BuildTruck(EntityId id, Sim.Content.VehicleDef def)
        {
            var root = new Node3D { Name = $"Truck{id.Counter}" };
            AddChild(root);
            float len = def.Length, half = len * 0.5f, w = 1.8f;
            if (AssetLibrary.Default.TryInstantiate("vehicle.mail_truck") is Node3D imported)
            {
                // Parented inside CabShell so first-person driving hides the imported body cleanly (PartsBlockingNearView == 0).
                var importedShell = new Node3D { Name = "CabShell" };
                root.AddChild(importedShell);
                imported.Name = "Model";
                imported.Position = new Vector3(0f, TruckGroundOffset, 0f);
                ApplyLowDetail(imported);
                importedShell.AddChild(imported);
                var frontDummy = new Node3D { Name = "FrontWheel", Position = new Vector3(0f, TruckWheel, -half + 0.75f) };
                var rearDummy = new Node3D { Name = "RearWheel", Position = new Vector3(0f, TruckWheel, half - 0.7f) };
                root.AddChild(frontDummy);
                root.AddChild(rearDummy);
                var leftWindow = new Node3D { Name = "LeftWindow" };
                var rightWindow = new Node3D { Name = "RightWindow" };
                importedShell.AddChild(leftWindow);
                importedShell.AddChild(rightWindow);
                // Seated inside the LLV cab side-window span (z in [-1.13, -0.15]) and behind the first-person camera (-1.15).
                var importedDriver = BuildTruckDriver(root, zSeat: -0.58f);
                return new Drawn
                {
                    Root = root, FrontWheel = frontDummy, RearWheel = rearDummy, WheelRadius = TruckWheel,
                    Driver = importedDriver, LeftWindow = leftWindow, RightWindow = rightWindow, CabShell = importedShell,
                };
            }
            var body = MeshKit.Mat(VanBody, MeshKit.PaintedMetal);
            var stripe = MeshKit.Mat(VanStripe, MeshKit.PaintedMetal);
            var glass = MeshKit.Mat(VanGlass, MeshKit.Glass);
            var trim = MeshKit.Mat(VanTrim, MeshKit.Iron);
            var tyre = MeshKit.Mat(Tyre, MeshKit.MatteRough);
            var steel = MeshKit.Mat(Steel, MeshKit.Steel);
            // Chassis and bumpers.
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(w - 0.1f, 0.3f, len - 0.1f), 0.08f), trim, new Vector3(0f, TruckWheel + 0.05f, 0f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(w, 0.22f, 0.16f), 0.06f), trim, new Vector3(0f, 0.42f, -half + 0.02f)));
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(w, 0.22f, 0.16f), 0.06f), trim, new Vector3(0f, 0.42f, half - 0.02f)));
            // The cab, its bonnet and windscreen.
            float cabLen = 1.25f, cabZ = -half + cabLen * 0.5f;
            var shell = new Node3D { Name = "CabShell" };
            root.AddChild(shell);
            shell.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(w, 1.15f, cabLen), 0.18f), body, new Vector3(0f, 1.15f, cabZ)));
            shell.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(w - 0.2f, 0.5f, 0.06f), 0.04f), glass, new Vector3(0f, 1.42f, -half + 0.02f), new Vector3(-12f, 0f, 0f)));
            var windows = new Node3D[2];
            foreach (float side in new[] { -1f, 1f })
            {
                var window = MeshKit.Instance(MeshKit.Box(new Vector3(0.04f, 0.42f, 0.7f)), glass, new Vector3(side * (w * 0.5f + 0.005f), 1.4f, cabZ - 0.05f));
                shell.AddChild(window);
                windows[side < 0f ? 0 : 1] = window;
                root.AddChild(MeshKit.Instance(MeshKit.Sphere(0.08f, 12), MeshKit.Glow(Lamp, 1.8f), new Vector3(side * (w * 0.5f - 0.25f), 0.75f, -half - 0.02f)));
                root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.08f, 0.12f, 0.18f), 0.03f), trim, new Vector3(side * (w * 0.5f + 0.06f), 1.45f, -half + 0.25f)));
            }
            // The cargo box: taller, the post's red band round it.
            float boxLen = len - cabLen - 0.05f, boxZ = half - boxLen * 0.5f;
            root.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(w + 0.04f, 1.55f, boxLen), 0.12f), body, new Vector3(0f, 1.37f, boxZ)));
            root.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(w + 0.07f, 0.2f, boxLen - 0.2f)), stripe, new Vector3(0f, 1.25f, boxZ)));
            // Its rear: a roll-up door in amber slats, the loading face.
            var amber = MeshKit.Mat(new Color("e0a526"), MeshKit.PaintedMetal);
            root.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(w - 0.25f, 1.25f, 0.04f)), trim, new Vector3(0f, 1.3f, half + 0.01f)));
            for (int k = 0; k < 5; k++)
                root.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(w - 0.35f, 0.18f, 0.03f)), amber, new Vector3(0f, 0.8f + k * 0.24f, half + 0.04f)));
            // Wheels on two axles.
            var front = new Node3D { Name = "FrontWheel", Position = new Vector3(0f, TruckWheel, -half + 0.75f) };
            var rear = new Node3D { Name = "RearWheel", Position = new Vector3(0f, TruckWheel, half - 0.7f) };
            root.AddChild(front);
            root.AddChild(rear);
            foreach (var axle in new[] { front, rear })
                foreach (float side in new[] { -1f, 1f })
                {
                    axle.AddChild(MeshKit.Instance(MeshKit.Cylinder(TruckWheel, TruckWheel, 0.3f, 18), tyre, new Vector3(side * (w * 0.5f - 0.12f), 0f, 0f), new Vector3(0f, 0f, 90f)));
                    axle.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.2f, 0.2f, 0.32f, 12), steel, new Vector3(side * (w * 0.5f - 0.12f), 0f, 0f), new Vector3(0f, 0f, 90f)));
                }
            // Its NPC driver: a carrier in the post's blue with a cap, seen through the rolled-down window.
            var driver = BuildTruckDriver(root, zSeat: cabZ + 0.15f);
            return new Drawn
            {
                Root = root, FrontWheel = front, RearWheel = rear, WheelRadius = TruckWheel, Driver = driver, LeftWindow = windows[0], RightWindow = windows[1], CabShell = shell,
            };
        }

        private static Node3D BuildTruckDriver(Node3D root, float zSeat)
        {
            var driver = new Node3D { Name = "Driver", Visible = false };
            root.AddChild(driver);
            var uniform = MeshKit.Mat(new Color("2f5fa8"), MeshKit.Matte);
            var skin = MeshKit.Mat(new Color("d9a679"), MeshKit.SatinSoft);
            driver.AddChild(MeshKit.Instance(MeshKit.RoundedBox(new Vector3(0.46f, 0.42f, 0.3f), 0.1f), uniform, new Vector3(0f, 1.3f, zSeat)));
            driver.AddChild(MeshKit.Instance(MeshKit.Sphere(0.15f, 12), skin, new Vector3(0f, 1.62f, zSeat - 0.03f)));
            driver.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.16f, 0.16f, 0.09f, 12), uniform, new Vector3(0f, 1.75f, zSeat - 0.03f)));
            driver.AddChild(MeshKit.Instance(MeshKit.Box(new Vector3(0.22f, 0.025f, 0.14f)), MeshKit.Mat(VanTrim, MeshKit.Satin), new Vector3(0f, 1.72f, zSeat - 0.19f)));
            ApplyLowDetail(driver);
            return driver;
        }

        private static void ApplyLowDetail(Node root)
        {
            if (!MeshKit.LowDetail) return;
            if (root is GeometryInstance3D geo) geo.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            int count = root.GetChildCount();
            for (int i = 0; i < count; i++) ApplyLowDetail(root.GetChild(i));
        }

        private static Node3D Wheel(Node3D root, string name, Vector3 hub, Material tyre, Material steel)
        {
            var wheel = new Node3D { Name = name, Position = hub };
            root.AddChild(wheel);
            // A torus lies flat; turned onto its edge it stands in the bike's plane.
            wheel.AddChild(MeshKit.Instance(MeshKit.Torus(WheelRadius - 0.045f, WheelRadius), tyre, Vector3.Zero, new Vector3(0f, 0f, 90f)));
            wheel.AddChild(MeshKit.Instance(MeshKit.Torus(WheelRadius - 0.06f, WheelRadius - 0.045f), steel, Vector3.Zero, new Vector3(0f, 0f, 90f)));
            wheel.AddChild(MeshKit.Instance(MeshKit.Cylinder(0.035f, 0.035f, 0.12f, 12), steel, Vector3.Zero, new Vector3(0f, 0f, 90f)));
            int spokes = MeshKit.LowDetail ? 6 : 12;
            for (int i = 0; i < spokes; i++)
            {
                float a = Mathf.Tau * i / spokes;
                var rim = new Vector3(0f, Mathf.Cos(a), Mathf.Sin(a)) * (WheelRadius - 0.055f);
                Tube(wheel, new Vector3(i % 2 == 0 ? -0.04f : 0.04f, 0f, 0f), rim, 0.004f, steel);
            }
            return wheel;
        }

        /// <summary>A round tube between two points of the bike.</summary>
        private static void Tube(Node3D parent, Vector3 from, Vector3 to, float radius, Material material)
        {
            var span = to - from;
            float length = span.Length();
            if (length < 1e-4f) return;
            var tube = new MeshInstance3D
            {
                Mesh = MeshKit.Cylinder(radius, radius, length, MeshKit.LowDetail ? 6 : 10),
                MaterialOverride = material,
                Position = (from + to) * 0.5f,
                Basis = new Basis(new Quaternion(Vector3.Up, span / length)),
            };
            parent.AddChild(tube);
        }
    }
}
