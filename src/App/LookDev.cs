using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using Godot;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Sim;

namespace PerformativeMail.App
{
    /// <summary>
    /// Look development ("-- --lookdev=DIR"): pictures of the world from a fixed tour of viewpoints,
    /// by day and by night, to compare against the concept video's frames. Its own camera; the game
    /// underneath is untouched. Quits when the tour is done.
    /// </summary>
    public partial class LookDev : Node
    {
        /// <summary>Frames a view is held before its picture is taken, so shadows and the sky settle.</summary>
        private const int SettleFrames = 6;
        /// <summary>Incremental sky radiance filtering needs extra frames after a snap to a new time of day.</summary>
        private const int SkySettleFrames = 12;

        private readonly struct View
        {
            public readonly string Name;
            public readonly Vector3 Eye, Target;
            public readonly float Night, Fog;
            public View(string name, Vector3 eye, Vector3 target, float night, float fog = 0f) { Name = name; Eye = eye; Target = target; Night = night; Fog = fog; }
        }

        public string Dir = "";
        /// <summary>Extra views: "name:ex,ey,ez:tx,ty,tz[:night[:fog]]" separated by ';' (night and fog 0..1).</summary>
        public string? Extra;

        /// <summary>The host's world, where the cast is spawned; null for a guest, who gets no cast.</summary>
        public SimWorld? Server;

        private readonly List<CharacterModel> _carriers = new List<CharacterModel>();
        private bool _staged;
        private bool _vehiclesStaged;
        private GameScreen _screen = null!;
        private Camera3D _camera = null!;
        private readonly List<View> _views = new List<View>();
        private int _index, _frames, _totalFrames, _settleTarget;
        private float _lastNight = -1f;
        private ulong _startMsec;

        /// <summary>
        /// The people of the video for the pictures named "cast…": every enemy kind and a Mega walking
        /// up the street (the camera keeps ahead of them), and two carriers with the hammer and the
        /// cannon out for the pictures named "carriers…".
        /// </summary>
        private void StageCast()
        {
            var sim = Server;
            if (sim == null) return;
            var defs = sim.Content.Enemies;
            for (int i = 0; i < defs.Count; i++)
            {
                sim.SpawnEnemy(defs[i], 70f + i * 1.8f, 27f + (i % 2) * 1.6f);
                if (defs[i].Id == "swarmling") sim.SpawnEnemy(defs[i], 70.5f + i * 1.8f, 29.5f);
            }
            sim.SpawnEnemy(defs[0], 74f + defs.Count * 1.2f, 28f, mega: true);

            // One carrier of each style (doc 10 §8), each in one of the uniforms open from the start.
            var content = sim.Content;
            var uniforms = content.Uniforms.Where(u => u.Index > 0 && u.Rank == 1).ToList();
            for (int i = 0; i < content.CarrierStyles.Count; i++)
            {
                var carrier = PlayerView.Body(i, uniforms[(i * 2 + 1) % uniforms.Count], null, content.CarrierStyles[i]);
                carrier.Position = new Vector3(20.3f + i * 1.25f, 0f, 28f + (i % 2) * 0.4f);
                carrier.Rotation = new Vector3(0f, 0.3f - i * 0.2f, 0f);
                bool aims = i % 2 == 1;
                var weapon = aims ? WeaponModels.Cannon() : WeaponModels.Hammer();
                weapon.Rotation = new Vector3(aims ? -Mathf.Pi * 0.5f : -2.1f, 0f, 0f);
                carrier.Hand.AddChild(weapon);
                carrier.Aiming = aims;
                _screen.AddChild(carrier);
                _carriers.Add(carrier);
            }
        }

        /// <summary>
        /// Stages all five vehicles for LookDev views named "veh_…": bike, mail truck, rowboat and
        /// motorboat through the live server/VehiclesView pipeline, plus a showcase town car on the
        /// street, without touching normal gameplay or default LookDev tours.
        /// </summary>
        private void StageVehicles()
        {
            var sim = Server;
            if (sim != null)
            {
                if (sim.Content.TryVehicle("bike", out var bike))
                    sim.AddVehicleAt(bike, 26f, 28f, -0.55f);
                if (sim.Content.TryVehicle("mail_truck", out var truck))
                    sim.AddVehicleAt(truck, 31.5f, 28f, -0.55f);
                if (sim.Content.TryVehicle("rowboat", out var rowboat))
                    sim.AddVehicleAt(rowboat, 22f, 55.5f, -0.6f);
                if (sim.Content.TryVehicle("motorboat", out var motorboat))
                    sim.AddVehicleAt(motorboat, 29f, 56.5f, -0.55f);
            }
            if (AssetLibrary.Default.TryInstantiate("vehicle.town_car_01") is Node3D car)
            {
                car.Name = "LookDevTownCar";
                car.Position = new Vector3(37.5f, 0f, 28f);
                car.Rotation = new Vector3(0f, -0.55f, 0f);
                _screen.AddChild(car);
            }
        }

        /// <summary>The middle of the living enemies, on the ground.</summary>
        private bool CastCentre(out Vector3 centre)
        {
            centre = Vector3.Zero;
            var sim = Server;
            if (sim == null || sim.Enemies.Count == 0) return false;
            foreach (var e in sim.Enemies) centre += new Vector3(e.X, 0f, e.Z);
            centre /= sim.Enemies.Count;
            return true;
        }

        public void Setup(GameScreen screen)
        {
            _screen = screen;
            screen.DriveAtmosphere = false;
            _camera = new Camera3D { Name = "LookDevCamera", Fov = 75f, Near = 0.05f, Far = 4000f };
            AddChild(_camera);
            _camera.Current = true;
            screen.Hud.Visible = false;
            DirAccess.MakeDirRecursiveAbsolute(Dir);

            if (Extra != null)
            {
                foreach (string spec in Extra.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] parts = spec.Split(':');
                    if (parts.Length < 3 || !Parse(parts[1], out var eye) || !Parse(parts[2], out var target)) continue;
                    float night = parts.Length > 3 && float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float n) ? n : 0f;
                    float fog = parts.Length > 4 && float.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0f;
                    _views.Add(new View(parts[0], eye, target, night, fog));
                }
                return;
            }
            _views.Add(new View("street", new Vector3(17f, 1.6f, 28.5f), new Vector3(40f, 2.2f, 27f), 0f));
            _views.Add(new View("house", new Vector3(27f, 1.6f, 28.5f), new Vector3(23f, 2.6f, 20f), 0f));
            _views.Add(new View("south", new Vector3(44f, 1.6f, 27f), new Vector3(52f, 2.4f, 36f), 0f));
            _views.Add(new View("office", new Vector3(19f, 1.6f, 22f), new Vector3(11f, 2.4f, 17.5f), 0f));
            _views.Add(new View("west", new Vector3(30f, 1.6f, 28f), new Vector3(0f, 1.4f, 28f), 0f));
            _views.Add(new View("gate", new Vector3(78f, 1.6f, 28f), new Vector3(93f, 2.4f, 28f), 0f));
            _views.Add(new View("grass", new Vector3(46f, 1.6f, 46f), new Vector3(30f, 1.2f, 40f), 0f));
            _views.Add(new View("harbour", new Vector3(-4f, 9f, 6f), new Vector3(-40f, -2f, 36f), 0f));
            _views.Add(new View("above", new Vector3(46f, 60f, 100f), new Vector3(46f, 0f, 26f), 0f));
            _views.Add(new View("night_street", new Vector3(17f, 1.6f, 28.5f), new Vector3(40f, 2.2f, 27f), 1f));
            _views.Add(new View("night_gate", new Vector3(74f, 1.6f, 28f), new Vector3(93f, 3.2f, 28f), 1f));
            _views.Add(new View("carriers", new Vector3(22.2f, 1.5f, 24.6f), new Vector3(22f, 1.1f, 28f), 0f));
            _views.Add(new View("cast", new Vector3(-6f, 1.7f, 0.8f), new Vector3(0f, 1.2f, 0f), 0f));
            _views.Add(new View("cast_night", new Vector3(-7.5f, 2.2f, -1.5f), new Vector3(0f, 1.3f, 0f), 1f));
        }

        private static bool Parse(string text, out Vector3 v)
        {
            v = default;
            string[] parts = text.Split(',');
            return parts.Length == 3
                && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out v.X)
                && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out v.Y)
                && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out v.Z);
        }

        public override void _Process(double delta)
        {
            _totalFrames++;
            if (_index >= _views.Count)
            {
                if (_frames++ != 2) return;
                GD.Print($"[lookdev] {_views.Count} pictures in {Dir}; {(Time.GetTicksMsec() - _startMsec) / (double)_totalFrames:0} ms a frame");
                GetTree().Quit(0);
                return;
            }
            if (_totalFrames == 1) _startMsec = Time.GetTicksMsec();
            var view = _views[_index];
            bool cast = view.Name.StartsWith("cast", StringComparison.Ordinal);
            bool vehicles = view.Name.StartsWith("veh_", StringComparison.Ordinal);
            if (!_staged && (cast || view.Name.StartsWith("carriers", StringComparison.Ordinal)))
            {
                _staged = true;
                StageCast();
            }
            if (!_vehiclesStaged && vehicles)
            {
                _vehiclesStaged = true;
                StageVehicles();
            }
            foreach (var carrier in _carriers) carrier.Animate((float)delta, 0f, windup: carrier == _carriers[0], down: false);
            if (_frames == 0)
            {
                _camera.Current = true;
                _camera.LookAtFromPosition(view.Eye, view.Target, Vector3.Up);
                _settleTarget = Mathf.IsEqualApprox(view.Night, _lastNight) ? SettleFrames : SkySettleFrames;
                _lastNight = view.Night;
                _screen.World.Atmosphere.TargetNight = view.Night;
                _screen.World.Atmosphere.TargetFog = view.Fog;
                _screen.World.Atmosphere.Snap();
            }
            // A cast view's eye and target are relative to the cast, which is walking.
            if (cast && CastCentre(out var centre)) _camera.LookAtFromPosition(centre + view.Eye, centre + view.Target, Vector3.Up);
            // Enemies are drawn a few ticks in the past: no picture before every one of them is there.
            if (cast && Server != null && _screen.Enemies.ViewCount < Server.Enemies.Count) return;
            if (vehicles && Server != null && _screen.Vehicles.Shown < Server.Vehicles.Count) return;
            if (_frames++ < _settleTarget) return;
            _frames = 0;
            _index++;
            Harness.SaveFrame(this, $"{Dir}/{view.Name}.png");
        }
    }
}
