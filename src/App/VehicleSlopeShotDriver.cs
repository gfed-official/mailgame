using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Vehicles;
using PerformativeMail.Sim.World;
namespace PerformativeMail.App
{
    /// <summary>
    /// Compact V-11 visual verification driver (<c>MAILGAME_VEHICLE_SLOPE_SHOT_DIR=DIR</c>, compatible with
    /// OpenGL 3 and <c>--low</c>): spawns a Mail Truck &amp; Bike on a clearly sloped Small Island road and
    /// a Motorboat &amp; Rowboat on harbour water, verifies pitch/roll &amp; BasinLevel invariants, and captures
    /// <c>slope_road_overview.png</c>, <c>slope_wheels_closeup.png</c>, and <c>boat_basin_level.png</c>.
    /// </summary>
    public partial class VehicleSlopeShotDriver : Node
    {
        private enum Step { Setup, WaitSync, ShotOverview, ShotCloseup, ShotBoat, Done }
        private const float Tile = SimConstants.TileSize;
        public string? ShotDir;
        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private Step _step = Step.Setup;
        private int _frames;
        private EntityId _truckId, _bikeId, _motorboatId, _rowboatId;
        private Vector3 _ovEye, _ovTgt, _clEye, _clTgt, _btEye, _btTgt;
        private float _roadGrade;
        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session; _screen = screen; _session.FixedTicksPerFrame = 6;
            _screen.DriveAtmosphere = false; _screen.World.Atmosphere.TargetNight = 0f; _screen.World.Atmosphere.TargetFog = 0f; _screen.World.Atmosphere.Snap();
            if (!string.IsNullOrWhiteSpace(ShotDir)) DirAccess.MakeDirRecursiveAbsolute(ShotDir);
        }
        private void Advance(Step next) { _step = next; _frames = 0; }
        private void Quit(double delay = 0.0) { _step = Step.Done; Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: delay); }
        private void RunShot(string name, Vector3 eye, Vector3 tgt, Step next)
        {
            if (_frames == 1) _screen.Camera.LookFrom(eye, tgt);
            else if (_frames == 2 && !string.IsNullOrWhiteSpace(ShotDir)) { string p = Path.Combine(ShotDir, name + ".png"); Harness.SaveFrame(this, p); GD.Print($"[v11-shots] saved {p}"); }
            else Advance(next);
        }
        public override void _Process(double delta)
        {
            if (_step == Step.Done) return;
            var world = _session.Client.World; var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal) return;
            if (++_frames > 300) { _failures.Add($"step {_step} timed out"); Quit(); return; }
            if (_step == Step.Setup)
            {
                if (_frames < 2) return;
                if (!PlaceShowcase(server)) { _failures.Add("no clear sloped road or water spot found"); Quit(); return; }
                _screen.Hud.Visible = false; Advance(Step.WaitSync); return;
            }
            switch (_step)
            {
                case Step.WaitSync:
                    if (!world.Vehicles.ContainsKey(_truckId) || !world.Vehicles.ContainsKey(_bikeId)
                        || !world.Vehicles.ContainsKey(_motorboatId) || !world.Vehicles.ContainsKey(_rowboatId) || _frames < 8) return;
                    _session.FixedTicksPerFrame = 1; _screen.Vehicles.Refresh(); VerifyPoses(); Advance(Step.ShotOverview); return;
                case Step.ShotOverview: RunShot("slope_road_overview", _ovEye, _ovTgt, Step.ShotCloseup); return;
                case Step.ShotCloseup: RunShot("slope_wheels_closeup", _clEye, _clTgt, Step.ShotBoat); return;
                case Step.ShotBoat:
                    RunShot("boat_basin_level", _btEye, _btTgt, Step.Done);
                    if (_step == Step.Done) Quit(0.05);
                    return;
            }
        }
        private void VerifyPoses()
        {
            void CheckLand(string name, EntityId id)
            {
                if (!_screen.Vehicles.TryGetPosition(id, out var p) || !_screen.Vehicles.TryGetRotation(id, out var r)) { _failures.Add($"{name} not drawn"); return; }
                GD.Print($"[v11-shots] {name,-9} pos=({p.X:F2},{p.Y:F2},{p.Z:F2}) pitch={Mathf.RadToDeg(r.X):F2}deg roll={Mathf.RadToDeg(r.Z):F2}deg roadGrade={_roadGrade * 100f:F1}%");
                if (MathF.Abs(r.X) < 0.03f) _failures.Add($"{name} pitch too flat on sloped road: {Mathf.RadToDeg(r.X):F2}deg");
            }
            CheckLand("truck", _truckId); CheckLand("bike", _bikeId);
            foreach (var (name, id) in new[] { ("motorboat", _motorboatId), ("rowboat", _rowboatId) })
            {
                if (!_screen.Vehicles.TryGetPosition(id, out var p) || !_screen.Vehicles.TryGetRotation(id, out var r)) { _failures.Add($"{name} not drawn"); continue; }
                GD.Print($"[v11-shots] {name,-9} pos=({p.X:F2},{p.Y:F2},{p.Z:F2}) pitch={Mathf.RadToDeg(r.X):F2}deg roll={Mathf.RadToDeg(r.Z):F2}deg");
                if (MathF.Abs(r.X) > 1e-3f || MathF.Abs(r.Z) > 1e-3f) _failures.Add($"{name} tilted on water: ({r.X:F4},{r.Z:F4})");
                if (MathF.Abs(p.Y - IslandView.BasinLevel) > 0.05f) _failures.Add($"{name} not at BasinLevel: y={p.Y:F3}");
            }
        }
        private static bool NearBuilding(WorldMap map, float x, float z, float pad)
        {
            static bool In(TileRect r, float px, float pz, float m) =>
                r.W > 0 && r.H > 0 && px >= r.X * Tile - m && px <= (r.X + r.W) * Tile + m && pz >= r.Y * Tile - m && pz <= (r.Y + r.H) * Tile + m;
            if (In(map.PostOffice.Rect, x, z, pad)) return true;
            foreach (var d in map.Destinations) if (In(d.Building, x, z, pad)) return true;
            return false;
        }
        private static bool SightClear(WorldMap map, Vector3 eye, Vector3 tgt, float pad)
        {
            if (eye.X < Tile || eye.Z < Tile || eye.X > map.WidthM - Tile || eye.Z > map.DepthM - Tile) return false;
            if (map.IsSolid((int)(eye.X / Tile), (int)(eye.Z / Tile)) || NearBuilding(map, eye.X, eye.Z, pad)) return false;
            for (int i = 0; i <= 16; i++)
            {
                float t = 0.92f * i / 16f, x = eye.X + (tgt.X - eye.X) * t, y = eye.Y + (tgt.Y - eye.Y) * t, z = eye.Z + (tgt.Z - eye.Z) * t;
                int tx = (int)(x / Tile), tz = (int)(z / Tile);
                if (!map.InBounds(tx, tz) || map.IsSolid(tx, tz) || (i > 0 && NearBuilding(map, x, z, 1.4f)) || map.HeightAt(x, z) > y - 0.14f) return false;
                foreach (var p in map.Props)
                {
                    if (p.Kind == PropKind.Tree && p.Distance(x, z, out float nx, out float nz) < (i == 0 ? 3.2f : 1.8f) && y < map.HeightAt(nx, nz) + 9.0f) return false;
                    if (p.Kind == PropKind.Lamp && p.Distance(x, z, out float lx, out float lz) < (i == 0 ? 1.8f : 1.15f) && y < map.HeightAt(lx, lz) + 5.5f) return false;
                    if ((p.Kind == PropKind.Bush || p.Kind == PropKind.Boulder) && p.Distance(x, z, out float bx, out float bz) < 1.3f && y < map.HeightAt(bx, bz) + 2.0f) return false;
                }
            }
            return true;
        }
        private bool PlaceShowcase(SimWorld server)
        {
            var map = server.Map; var c = _session.Content; var relief = map.Relief;
            if (relief == null) return false;
            float bestScore = float.NegativeInfinity, roadYaw = 0f;
            Vector3 truckPos = Vector3.Zero, bikePos = Vector3.Zero;
            for (int axis = 0; axis < 2; axis++)
            {
                bool ns = axis == 1;
                int outer = ns ? map.Cols - 1 : map.Rows - 1, inner = ns ? map.Rows : map.Cols;
                for (int o = 3; o < outer - 3; o++)
                    for (int i = 3; i < inner - 3; )
                    {
                        bool Pair(int k) => ns ? map.GetTile(o, k) == TileType.Street && map.GetTile(o + 1, k) == TileType.Street
                                               : map.GetTile(k, o) == TileType.Street && map.GetTile(k, o + 1) == TileType.Street;
                        if (!Pair(i)) { i++; continue; }
                        int i0 = i; while (i < inner - 3 && Pair(i)) i++;
                        if (i - i0 < 6) continue;
                        for (int mid = i0 + 2; mid <= i - 3; mid++)
                        {
                            float cx = ns ? (o + 1f) * Tile : (mid + 0.5f) * Tile, cz = ns ? (mid + 0.5f) * Tile : (o + 1f) * Tile;
                            float ax = ns ? 0f : 1f, az = ns ? 1f : 0f;
                            float gPos = (relief.ExactHeightAt(cx + ax * 2.5f, cz + az * 2.5f) - relief.ExactHeightAt(cx - ax * 2.5f, cz - az * 2.5f)) / 5.0f;
                            if (MathF.Abs(gPos) < 0.055f) continue;
                            float up = gPos >= 0f ? 1f : -1f, ux = ax * up, uz = az * up, sx = -uz, sz = ux;
                            float gA = (relief.ExactHeightAt(cx + ux * 3.5f, cz + uz * 3.5f) - relief.ExactHeightAt(cx + ux * 0.5f, cz + uz * 0.5f)) / 3.0f;
                            float gB = (relief.ExactHeightAt(cx - ux * 0.5f, cz - uz * 0.5f) - relief.ExactHeightAt(cx - ux * 3.5f, cz - uz * 3.5f)) / 3.0f;
                            if (gA < 0.045f || gB < 0.045f) continue;
                            foreach (float side in new[] { 1f, -1f })
                            {
                                float tx = cx - ux * 0.8f - sx * side * 0.68f, tz = cz - uz * 0.8f - sz * side * 0.68f;
                                float bx = cx + ux * 1.45f + sx * side * 0.88f, bz = cz + uz * 1.45f + sz * side * 0.88f;
                                float cy = relief.ExactHeightAt(cx, cz);
                                var ovTgt = new Vector3(cx + ux * 0.25f, cy + 0.95f, cz + uz * 0.25f);
                                float ovEx = cx - ux * 4.8f + sx * side * 8.6f, ovEz = cz - uz * 4.8f + sz * side * 8.6f;
                                var ovEye = new Vector3(ovEx, MathF.Max(cy + 3.1f, map.HeightAt(ovEx, ovEz) + 1.8f), ovEz);
                                var clTgt = new Vector3(cx + ux * 0.2f, cy + 0.65f, cz + uz * 0.2f);
                                float clEx = cx - ux * 2.4f + sx * side * 5.0f, clEz = cz - uz * 2.4f + sz * side * 5.0f;
                                var clEye = new Vector3(clEx, MathF.Max(cy + 0.95f, map.HeightAt(clEx, clEz) + 0.65f), clEz);
                                if (!SightClear(map, ovEye, ovTgt, 1.8f) || !SightClear(map, clEye, clTgt, 1.2f)) continue;
                                float score = MathF.Min(gA, gB) * 1000f + MathF.Abs(gPos) * 500f;
                                if (score <= bestScore) continue;
                                bestScore = score; _roadGrade = MathF.Abs(gPos); roadYaw = Vehicle.YawOf(ux, uz, 0f);
                                truckPos = new Vector3(tx, 0f, tz); bikePos = new Vector3(bx, 0f, bz);
                                _ovEye = ovEye; _ovTgt = ovTgt; _clEye = clEye; _clTgt = clTgt;
                            }
                        }
                    }
            }
            if (float.IsNegativeInfinity(bestScore)) return false;
            float bestWater = float.NegativeInfinity, mbX = 0f, mbZ = 0f, rbX = 0f, rbZ = 0f, boatYaw = -MathF.PI * 0.42f;
            for (int tz = 4; tz < map.Rows - 4; tz++)
                for (int tx = 4; tx < map.Cols - 4; tx++)
                {
                    bool open = true;
                    for (int dz = -1; dz <= 1 && open; dz++) for (int dx = -1; dx <= 1 && open; dx++)
                        if (!PlayerMovement.BoatGoes(map, server.Constructs, tx + dx, tz + dz)) open = false;
                    if (!open) continue;
                    int nearLand = 0;
                    for (int dz = -5; dz <= 5; dz++) for (int dx = -5; dx <= 5; dx++)
                        if (map.InBounds(tx + dx, tz + dz) && !map.IsWater(tx + dx, tz + dz)) nearLand++;
                    if (nearLand < 8 || nearLand > 60) continue;
                    float wx = (tx + 0.5f) * Tile, wz = (tz + 0.5f) * Tile, rx = wx + 3.8f, rz = wz + 0.4f;
                    if (!PlayerMovement.BoatGoes(map, server.Constructs, (int)(rx / Tile), (int)(rz / Tile))) continue;
                    var tgt = new Vector3(wx + 1.6f, IslandView.BasinLevel + 0.45f, wz + 0.2f);
                    var eye = new Vector3(wx - 4.2f, IslandView.BasinLevel + 2.3f, wz + 7.2f);
                    if (!SightClear(map, eye, tgt, 1.5f)) continue;
                    float wScore = nearLand - MathF.Abs(nearLand - 28) * 1.5f;
                    if (wScore > bestWater) { bestWater = wScore; mbX = wx; mbZ = wz; rbX = rx; rbZ = rz; _btEye = eye; _btTgt = tgt; }
                }
            if (float.IsNegativeInfinity(bestWater)) return false;
            _truckId = server.AddVehicleAt(c.Vehicle("mail_truck"), truckPos.X, truckPos.Z, roadYaw).Id;
            _bikeId = server.AddVehicleAt(c.Vehicle("bike"), bikePos.X, bikePos.Z, roadYaw).Id;
            _motorboatId = server.AddVehicleAt(c.Vehicle("motorboat"), mbX, mbZ, boatYaw).Id;
            _rowboatId = server.AddVehicleAt(c.Vehicle("rowboat"), rbX, rbZ, boatYaw + 0.25f).Id;
            GD.Print($"[v11-shots] roadGrade={_roadGrade * 100f:F1}% truck=({truckPos.X:F1},{truckPos.Z:F1}) bike=({bikePos.X:F1},{bikePos.Z:F1}) boat=({mbX:F1},{mbZ:F1})");
            return true;
        }
    }
}
