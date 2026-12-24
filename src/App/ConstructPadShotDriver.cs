using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// Flag-gated visual verification driver for V-07 (<c>--construct-pad-shot --shots=DIR</c>,
    /// supporting <c>--low</c> via Boot).
    /// On a generated Small Island (<c>--world=island --seed=42</c>) or Large Island, finds open sloped
    /// hillside sites away from buildings/porches/roofs/Post Office, places a 3×3 Vehicle Depot, a 2×2
    /// Depot, a 2×2 Address Sorter, a 1×1 Turret + Inserter pair, and a downhill 5-tile Wooden/Stone
    /// Wall + Gate line, verifies unobstructed low downhill sight lines clear of every building, porch,
    /// roof, Post Office, prop, and foreground terrain ridge, captures close downhill shots of all pads,
    /// skirts, wall/gate bases, and finally activates <see cref="BuildController"/> to capture a steeply
    /// sloped multi-tile Depot ghost with its skirt and a sloped Wooden Wall drag-line ghost before
    /// exiting with "SHOTS OK".
    /// </summary>
    public partial class ConstructPadShotDriver : Node
    {
        private enum Step
        {
            Setup,
            WaitSync,
            ShotOverview,
            FrameCloseup,
            ShotCloseup,
            FrameSorter,
            ShotSorter,
            FrameTurretInserter,
            ShotTurretInserter,
            FrameTurretSkirtAbove,
            ShotTurretSkirtAbove,
            FrameWallsSlope,
            ShotWallsSlope,
            PositionForMultiGhost,
            ShotMultiGhost,
            PositionForDragGhost,
            ShotDragGhost,
            Finish,
            Done,
        }

        private readonly struct RectXZ
        {
            public readonly float MinX, MaxX, MinZ, MaxZ;

            public RectXZ(float minX, float maxX, float minZ, float maxZ)
            {
                MinX = minX;
                MaxX = maxX;
                MinZ = minZ;
                MaxZ = maxZ;
            }

            public bool Contains(float x, float z) => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;
        }

        private readonly struct PropObstacle
        {
            public readonly Prop Prop;
            public readonly float EyeRadius;
            public readonly float RayRadius;
            public readonly float Height;

            public PropObstacle(in Prop prop, float eyeRadius, float rayRadius, float height)
            {
                Prop = prop;
                EyeRadius = eyeRadius;
                RayRadius = rayRadius;
                Height = height;
            }
        }

        private readonly struct CameraShot
        {
            public readonly Vector3 Eye;
            public readonly Vector3 Target;
            public readonly float Score;

            public CameraShot(Vector3 eye, Vector3 target, float score)
            {
                Eye = eye;
                Target = target;
                Score = score;
            }
        }

        private readonly struct ConstructBox
        {
            public readonly Construct Construct;
            public readonly float MinX, MaxX, MinZ, MaxZ, MinY, MaxY;

            public ConstructBox(WorldMap map, Construct c)
            {
                Construct = c;
                ConstructSeating.GetPadTileBounds(c.Def, c.Tx, c.Tz, c.Rotation, out int x0, out int x1, out int z0, out int z1);
                var spec = ConstructSeating.Compute(map, c);
                MinX = x0 * Tile + 0.08f;
                MaxX = (x1 + 1) * Tile - 0.08f;
                MinZ = z0 * Tile + 0.08f;
                MaxZ = (z1 + 1) * Tile - 0.08f;
                MinY = spec.HasSkirt ? spec.SkirtBottomY : (spec.HasWallBase ? spec.WallBaseBottomY : spec.MinGroundY);
                MaxY = spec.BaseY + VisualHeight(c.Def);
            }

            public bool Contains(float x, float y, float z) =>
                x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ && y >= MinY && y <= MaxY;
        }

        private sealed class WorldObstacles
        {
            private const float CellSize = 4.0f;
            public readonly WorldMap Map;
            public readonly List<RectXZ> BuildingExclusions = new List<RectXZ>();
            public readonly List<RectXZ> SiteExclusions = new List<RectXZ>();
            public readonly List<PropObstacle> Props = new List<PropObstacle>();
            private readonly int _gridCols, _gridRows;
            private readonly List<int>?[] _propGrid;

            public WorldObstacles(WorldMap map)
            {
                Map = map;
                _gridCols = Math.Max(1, (int)MathF.Ceiling(map.WidthM / CellSize));
                _gridRows = Math.Max(1, (int)MathF.Ceiling(map.DepthM / CellSize));
                _propGrid = new List<int>?[_gridCols * _gridRows];

                foreach (var dest in map.Destinations)
                {
                    if (dest.IsPoBoxBank)
                    {
                        BuildingExclusions.Add(new RectXZ(dest.MailboxX - 1.5f, dest.MailboxX + 1.5f, dest.MailboxZ - 1.5f, dest.MailboxZ + 1.5f));
                        SiteExclusions.Add(new RectXZ(dest.MailboxX - 2.0f, dest.MailboxX + 2.0f, dest.MailboxZ - 2.0f, dest.MailboxZ + 2.0f));
                        continue;
                    }
                    // Exclude the building + roof overhang + porch/canopy + entire lot + picket fence margin.
                    if (dest.Building.W > 0 && dest.Building.H > 0)
                        BuildingExclusions.Add(ExpandTileRect(dest.Building, 2.6f));
                    if (dest.Lot.W > 0 && dest.Lot.H > 0)
                    {
                        BuildingExclusions.Add(ExpandTileRect(dest.Lot, 1.35f));
                        SiteExclusions.Add(ExpandTileRect(dest.Lot, 1.8f));
                    }
                    else if (dest.Building.W > 0 && dest.Building.H > 0)
                    {
                        SiteExclusions.Add(ExpandTileRect(dest.Building, 2.8f));
                    }
                }

                var po = map.PostOffice;
                if (po.Rect.W > 0 && po.Rect.H > 0)
                {
                    BuildingExclusions.Add(ExpandTileRect(po.Rect, 1.8f));
                    SiteExclusions.Add(ExpandTileRect(po.Rect, 2.2f));
                }
                foreach (var solid in po.Solid)
                {
                    if (solid.W > 0 && solid.H > 0)
                    {
                        BuildingExclusions.Add(ExpandTileRect(solid, 2.6f));
                        SiteExclusions.Add(ExpandTileRect(solid, 3.0f));
                    }
                }

                foreach (var p in map.Props)
                {
                    PropObstacle? added = p.Kind switch
                    {
                        PropKind.Tree => new PropObstacle(in p, eyeRadius: 2.8f, rayRadius: 1.75f, height: 9.0f),
                        PropKind.Bush => new PropObstacle(in p, eyeRadius: 1.6f, rayRadius: 1.35f, height: 2.2f),
                        PropKind.Boulder => new PropObstacle(in p, eyeRadius: 1.6f, rayRadius: 1.15f, height: 2.2f),
                        PropKind.Lamp => new PropObstacle(in p, eyeRadius: 1.3f, rayRadius: 0.85f, height: 4.2f),
                        PropKind.Fence => new PropObstacle(in p, eyeRadius: 1.1f, rayRadius: 0.65f, height: 1.5f),
                        PropKind.Bench or PropKind.Chest => new PropObstacle(in p, eyeRadius: 1.0f, rayRadius: 0.6f, height: 1.3f),
                        PropKind.SandPile => new PropObstacle(in p, eyeRadius: 2.2f, rayRadius: 0.9f, height: 0.9f),
                        _ => null,
                    };
                    if (added is not { } ob) continue;
                    int idx = Props.Count;
                    Props.Add(ob);
                    float pad = ob.EyeRadius + 0.2f;
                    int c0 = Math.Clamp((int)MathF.Floor((MathF.Min(p.X, p.X2) - pad) / CellSize), 0, _gridCols - 1);
                    int c1 = Math.Clamp((int)MathF.Floor((MathF.Max(p.X, p.X2) + pad) / CellSize), 0, _gridCols - 1);
                    int r0 = Math.Clamp((int)MathF.Floor((MathF.Min(p.Z, p.Z2) - pad) / CellSize), 0, _gridRows - 1);
                    int r1 = Math.Clamp((int)MathF.Floor((MathF.Max(p.Z, p.Z2) + pad) / CellSize), 0, _gridRows - 1);
                    for (int r = r0; r <= r1; r++)
                    {
                        for (int c = c0; c <= c1; c++)
                        {
                            int cell = r * _gridCols + c;
                            (_propGrid[cell] ??= new List<int>()).Add(idx);
                        }
                    }
                }
            }

            private List<int>? CellProps(float x, float z)
            {
                int c = (int)MathF.Floor(x / CellSize);
                int r = (int)MathF.Floor(z / CellSize);
                if ((uint)c >= (uint)_gridCols || (uint)r >= (uint)_gridRows) return null;
                return _propGrid[r * _gridCols + c];
            }

            private static RectXZ ExpandTileRect(TileRect r, float margin) =>
                new RectXZ(r.X * Tile - margin, (r.X + r.W) * Tile + margin, r.Y * Tile - margin, (r.Y + r.H) * Tile + margin);

            public bool InBuildingExclusion(float x, float z)
            {
                for (int i = 0; i < BuildingExclusions.Count; i++)
                    if (BuildingExclusions[i].Contains(x, z)) return true;
                return false;
            }

            public bool InSiteExclusion(float x, float z)
            {
                for (int i = 0; i < SiteExclusions.Count; i++)
                    if (SiteExclusions[i].Contains(x, z)) return true;
                return false;
            }

            public bool EyeClear(Vector3 eye, bool allowWater = false, float minAboveGround = 0.68f)
            {
                if (eye.X < Tile || eye.Z < Tile || eye.X > Map.WidthM - Tile || eye.Z > Map.DepthM - Tile)
                    return false;
                int tx = (int)MathF.Floor(eye.X / Tile);
                int tz = (int)MathF.Floor(eye.Z / Tile);
                if (!Map.InBounds(tx, tz) || Map.IsSolid(tx, tz)) return false;
                if (!allowWater && Map.IsWater(tx, tz)) return false;
                if (InBuildingExclusion(eye.X, eye.Z)) return false;

                float ground = Map.HeightAt(eye.X, eye.Z);
                if (eye.Y < ground + minAboveGround) return false;
                if (eye.Y < 0.60f) return false;

                var cell = CellProps(eye.X, eye.Z);
                if (cell != null)
                {
                    for (int i = 0; i < cell.Count; i++)
                    {
                        var ob = Props[cell[i]];
                        float d = ob.Prop.Distance(eye.X, eye.Z, out float nx, out float nz);
                        if (d < ob.EyeRadius)
                        {
                            float pg = Map.HeightAt(nx, nz);
                            if (eye.Y < pg + ob.Height) return false;
                        }
                    }
                }
                return true;
            }

            public bool SegmentClearOfObstacles(
                Vector3 from, Vector3 to,
                IReadOnlyList<ConstructBox>? otherConstructs = null,
                HashSet<Construct>? ignoreConstructs = null,
                float terrainClearance = 0.12f,
                bool checkTerrain = true,
                float endT = 0.92f)
            {
                const int steps = 22;
                for (int i = 1; i <= steps; i++)
                {
                    float t = endT * i / steps;
                    float x = from.X + (to.X - from.X) * t;
                    float y = from.Y + (to.Y - from.Y) * t;
                    float z = from.Z + (to.Z - from.Z) * t;

                    int tx = (int)MathF.Floor(x / Tile);
                    int tz = (int)MathF.Floor(z / Tile);
                    if (!Map.InBounds(tx, tz) || Map.IsSolid(tx, tz)) return false;
                    if (InBuildingExclusion(x, z)) return false;

                    if (checkTerrain)
                    {
                        float g = Map.HeightAt(x, z);
                        if (g > y - terrainClearance) return false;
                    }

                    var cell = CellProps(x, z);
                    if (cell != null)
                    {
                        for (int p = 0; p < cell.Count; p++)
                        {
                            var ob = Props[cell[p]];
                            float d = ob.Prop.Distance(x, z, out float nx, out float nz);
                            if (d < ob.RayRadius)
                            {
                                float pg = Map.HeightAt(nx, nz);
                                if (y < pg + ob.Height) return false;
                            }
                        }
                    }

                    if (otherConstructs != null)
                    {
                        for (int c = 0; c < otherConstructs.Count; c++)
                        {
                            var box = otherConstructs[c];
                            if (ignoreConstructs != null && ignoreConstructs.Contains(box.Construct)) continue;
                            if (box.Contains(x, y, z)) return false;
                        }
                    }
                }
                return true;
            }

            public float MinTreeDistance(float x, float z)
            {
                float best = 25f;
                for (int i = 0; i < Props.Count; i++)
                {
                    var ob = Props[i];
                    if (ob.Prop.Kind != PropKind.Tree) continue;
                    float d = ob.Prop.Distance(x, z, out _, out _);
                    if (d < best) best = d;
                }
                return best;
            }

            public float MinPropDistanceToSegment(Vector3 from, Vector3 to)
            {
                float best = 6f;
                const int steps = 10;
                for (int i = 0; i <= steps; i++)
                {
                    float t = 0.90f * i / steps;
                    float x = from.X + (to.X - from.X) * t;
                    float z = from.Z + (to.Z - from.Z) * t;
                    var cell = CellProps(x, z);
                    if (cell == null) continue;
                    for (int p = 0; p < cell.Count; p++)
                    {
                        var ob = Props[cell[p]];
                        if (ob.Prop.Kind != PropKind.Tree && ob.Prop.Kind != PropKind.Bush && ob.Prop.Kind != PropKind.Boulder)
                            continue;
                        float d = ob.Prop.Distance(x, z, out _, out _) - ob.RayRadius;
                        if (d < best) best = d;
                    }
                }
                return best;
            }
        }

        private const int MaxStepFrames = 300;
        private const float Tile = SimConstants.TileSize;
        private const float ViewportAspect = 800f / 450f;
        private const float CameraFovDeg = 75f;

        public string? ShotDir;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private Step _step = Step.Setup;
        private int _frames;

        private WorldObstacles _obstacles = null!;
        private readonly List<ConstructBox> _placedBoxes = new List<ConstructBox>();

        private Construct? _vdepot, _depot, _sorter, _turret, _inserter;
        private readonly List<Construct> _wallLine = new List<Construct>();
        private bool _needSeparateSorterShot;
        private bool _overviewIncludesTurretInserter;

        private CameraShot _overviewCam;
        private bool _hasOverviewCam;
        private CameraShot _closeupCam;
        private bool _hasCloseupCam;
        private CameraShot _sorterCam;
        private bool _hasSorterCam;
        private CameraShot _turretInserterCam;
        private bool _hasTurretInserterCam;
        private CameraShot _turretSkirtAboveCam;
        private bool _hasTurretSkirtAboveCam;
        private CameraShot _wallsCam;
        private bool _hasWallsCam;

        private (int Tx, int Tz, int StandTx, int StandTz) _multiGhostSite;
        private bool _hasMultiGhostSite;
        private CameraShot _multiGhostCam;
        private bool _hasMultiGhostCam;

        private (int StartTx, int StartTz, int EndTx, int EndTz, int StandTx, int StandTz) _dragGhostSite;
        private bool _hasDragGhostSite;
        private CameraShot _dragGhostCam;
        private bool _hasDragGhostCam;

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            _session.FixedTicksPerFrame = 3;
            if (!string.IsNullOrWhiteSpace(ShotDir)) DirAccess.MakeDirRecursiveAbsolute(ShotDir);
        }

        private void Check(bool ok, string failure)
        {
            if (!ok) _failures.Add(failure);
        }

        private void Advance(Step next)
        {
            _step = next;
            _frames = 0;
        }

        private void SaveShot(string name)
        {
            if (string.IsNullOrWhiteSpace(ShotDir)) return;
            string path = Path.Combine(ShotDir, name + ".png");
            Harness.SaveFrame(this, path);
            GD.Print($"[construct-pad-shot] saved {path}");
        }

        public override void _Process(double delta)
        {
            if (_step == Step.Done) return;
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal) return;
            var player = server.GetPlayer(world.LocalId);
            if (player == null) return;
            _screen.Hud.Refresh();

            if (++_frames > MaxStepFrames)
            {
                _failures.Add($"step {_step} timed out");
                _step = Step.Done;
                Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                return;
            }

            switch (_step)
            {
                case Step.Setup:
                {
                    if (_frames < 4) return;
                    SetupFreeBuilding(server, player);
                    _obstacles = new WorldObstacles(server.Map);
                    PlaceConstructsOnSlopes(server);
                    ComputeStaticCameraShots(server.Map);
                    Advance(Step.WaitSync);
                    return;
                }

                case Step.WaitSync:
                {
                    int want = (_vdepot != null ? 1 : 0) + (_depot != null ? 1 : 0) + (_sorter != null ? 1 : 0)
                        + (_turret != null ? 1 : 0) + (_inserter != null ? 1 : 0) + _wallLine.Count;
                    if (world.Constructs.All.Count < want || _frames < 6) return;
                    _screen.Constructs.Refresh();
                    Check(_screen.Constructs.Drawn >= want, $"expected >= {want} constructs drawn, got {_screen.Constructs.Drawn}");

                    // Shot 1: low 3/4 downhill overview of Vehicle Depot + Depot + Address Sorter (and turret/inserter if colocated).
                    if (_hasOverviewCam)
                        _screen.Camera.LookFrom(_overviewCam.Eye, _overviewCam.Target);
                    Advance(Step.ShotOverview);
                    return;
                }

                case Step.ShotOverview:
                {
                    if (_frames < 4) return;
                    SaveShot("construct-pads-overview");
                    Advance(Step.FrameCloseup);
                    return;
                }

                case Step.FrameCloseup:
                {
                    if (_frames < 2) return;
                    if (_hasCloseupCam)
                        _screen.Camera.LookFrom(_closeupCam.Eye, _closeupCam.Target);
                    Advance(Step.ShotCloseup);
                    return;
                }

                case Step.ShotCloseup:
                {
                    if (_frames < 4) return;
                    SaveShot("construct-pads-closeup");
                    if (_needSeparateSorterShot && _hasSorterCam)
                        Advance(Step.FrameSorter);
                    else
                        Advance(Step.FrameTurretInserter);
                    return;
                }

                case Step.FrameSorter:
                {
                    if (_frames < 2) return;
                    if (_hasSorterCam)
                        _screen.Camera.LookFrom(_sorterCam.Eye, _sorterCam.Target);
                    Advance(Step.ShotSorter);
                    return;
                }

                case Step.ShotSorter:
                {
                    if (_frames < 4) return;
                    SaveShot("construct-sorter-closeup");
                    Advance(Step.FrameTurretInserter);
                    return;
                }

                case Step.FrameTurretInserter:
                {
                    if (_frames < 2) return;
                    if (_hasTurretInserterCam)
                        _screen.Camera.LookFrom(_turretInserterCam.Eye, _turretInserterCam.Target);
                    Advance(Step.ShotTurretInserter);
                    return;
                }

                case Step.ShotTurretInserter:
                {
                    if (_frames < 4) return;
                    SaveShot("construct-turret-inserter");
                    Advance(_hasTurretSkirtAboveCam ? Step.FrameTurretSkirtAbove : Step.FrameWallsSlope);
                    return;
                }

                case Step.FrameTurretSkirtAbove:
                {
                    if (_frames < 2) return;
                    if (_hasTurretSkirtAboveCam)
                        _screen.Camera.LookFrom(_turretSkirtAboveCam.Eye, _turretSkirtAboveCam.Target);
                    Advance(Step.ShotTurretSkirtAbove);
                    return;
                }

                case Step.ShotTurretSkirtAbove:
                {
                    if (_frames < 4) return;
                    SaveShot("construct-turret-skirt-above");
                    Advance(Step.FrameWallsSlope);
                    return;
                }

                case Step.FrameWallsSlope:
                {
                    if (_frames < 2) return;
                    if (_hasWallsCam)
                        _screen.Camera.LookFrom(_wallsCam.Eye, _wallsCam.Target);
                    Advance(Step.ShotWallsSlope);
                    return;
                }

                case Step.ShotWallsSlope:
                {
                    if (_frames < 4) return;
                    SaveShot("construct-walls-slope");
                    if (_hasMultiGhostSite)
                    {
                        StandPlayer(server, player, _multiGhostSite.StandTx, _multiGhostSite.StandTz);
                        Advance(Step.PositionForMultiGhost);
                    }
                    else if (_hasDragGhostSite)
                    {
                        StandPlayer(server, player, _dragGhostSite.StandTx, _dragGhostSite.StandTz);
                        Advance(Step.PositionForDragGhost);
                    }
                    else Advance(Step.Finish);
                    return;
                }

                case Step.PositionForMultiGhost:
                {
                    float wantX = BuildRules.TileCentre(_multiGhostSite.StandTx);
                    float wantZ = BuildRules.TileCentre(_multiGhostSite.StandTz);
                    if (_frames < 8 || MathF.Abs(world.Local.X - wantX) > 0.35f || MathF.Abs(world.Local.Z - wantZ) > 0.35f) return;

                    var depotDef = _session.Content.Building("depot");
                    if (!_session.Build.Active) _session.Build.Toggle();
                    _session.Build.Select(depotDef.Recipe);
                    float gx = BuildRules.TileCentre(_multiGhostSite.Tx);
                    float gz = BuildRules.TileCentre(_multiGhostSite.Tz);
                    float gy = world.Map.HeightAt(gx, gz);
                    ViewRay.Aim(world.Local, gx, gy, gz, out client.Input.YawRadians, out client.Input.PitchRadians);
                    _session.Build.Update(1.0 / 60.0, placePressed: false, removeHeld: false, placeHeld: false);
                    _screen.Constructs.Refresh();

                    var spec = ConstructSeating.Compute(world.Map, depotDef, _multiGhostSite.Tx, _multiGhostSite.Tz, 0);
                    GD.Print($"[construct-pad-shot] multi-tile ghost: site=({_multiGhostSite.Tx},{_multiGhostSite.Tz}) shown={_screen.Constructs.GhostShown}, green={_screen.Constructs.GhostGreen}, state={_session.Build.Ghost.State}, padY={spec.BaseY:0.00}, spread={spec.MaxGroundCm - spec.MinGroundCm}cm, exposed={spec.BaseCm - spec.MinGroundCm}cm, skirt={spec.HasSkirt} ({spec.SkirtDepthCm}cm)");
                    Check(_screen.Constructs.GhostShown, $"expected multi-tile ghost visible (aim={_session.Build.Ghost.Aim}, state={_session.Build.Ghost.State})");

                    if (_hasMultiGhostCam)
                        _screen.Camera.LookFrom(_multiGhostCam.Eye, _multiGhostCam.Target);
                    Advance(Step.ShotMultiGhost);
                    return;
                }

                case Step.ShotMultiGhost:
                {
                    if (_frames < 4) return;
                    SaveShot("construct-ghost-multitile");
                    if (_hasDragGhostSite)
                    {
                        StandPlayer(server, player, _dragGhostSite.StandTx, _dragGhostSite.StandTz);
                        Advance(Step.PositionForDragGhost);
                    }
                    else Advance(Step.Finish);
                    return;
                }

                case Step.PositionForDragGhost:
                {
                    float wantX = BuildRules.TileCentre(_dragGhostSite.StandTx);
                    float wantZ = BuildRules.TileCentre(_dragGhostSite.StandTz);
                    if (_frames < 8 || MathF.Abs(world.Local.X - wantX) > 0.35f || MathF.Abs(world.Local.Z - wantZ) > 0.35f) return;

                    var wallDef = _session.Content.Building("wall_wood");
                    if (!_session.Build.Active) _session.Build.Toggle();
                    _session.Build.Select(wallDef.Recipe);

                    float x0 = BuildRules.TileCentre(_dragGhostSite.StartTx);
                    float z0 = BuildRules.TileCentre(_dragGhostSite.StartTz);
                    float y0 = world.Map.HeightAt(x0, z0);
                    ViewRay.Aim(world.Local, x0, y0, z0, out client.Input.YawRadians, out client.Input.PitchRadians);
                    _session.Build.Update(1.0 / 60.0, placePressed: true, removeHeld: false, placeHeld: true);

                    float x1 = BuildRules.TileCentre(_dragGhostSite.EndTx);
                    float z1 = BuildRules.TileCentre(_dragGhostSite.EndTz);
                    float y1 = world.Map.HeightAt(x1, z1);
                    ViewRay.Aim(world.Local, x1, y1, z1, out client.Input.YawRadians, out client.Input.PitchRadians);
                    _session.Build.Update(1.0 / 60.0, placePressed: false, removeHeld: false, placeHeld: true);
                    _screen.Constructs.Refresh();

                    GD.Print($"[construct-pad-shot] drag-line ghost: ({_dragGhostSite.StartTx},{_dragGhostSite.StartTz})->({_dragGhostSite.EndTx},{_dragGhostSite.EndTz}) shown={_screen.Constructs.GhostShown}, tiles={_screen.Constructs.GhostTiles}, green={_screen.Constructs.GhostGreen}");
                    Check(_screen.Constructs.GhostShown && _screen.Constructs.GhostTiles >= 3,
                        $"expected drag-line ghost with >=3 tiles, got shown={_screen.Constructs.GhostShown} tiles={_screen.Constructs.GhostTiles}");

                    if (_hasDragGhostCam)
                        _screen.Camera.LookFrom(_dragGhostCam.Eye, _dragGhostCam.Target);
                    Advance(Step.ShotDragGhost);
                    return;
                }

                case Step.ShotDragGhost:
                {
                    if (_frames < 4) return;
                    SaveShot("construct-ghost-dragline");
                    Advance(Step.Finish);
                    return;
                }

                case Step.Finish:
                {
                    if (_frames < 2) return;
                    _step = Step.Done;
                    Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: 0.15);
                    return;
                }
            }
        }

        private static void SetupFreeBuilding(SimWorld server, Sim.Players.Player player)
        {
            player.HasBackpack = true;
            server.Economy.AddLoot(50000);
            foreach (var shop in server.Content.ShopItems)
                if (shop.Kind == ShopKind.Blueprint) server.Grant(shop, player.Id);
            foreach (var (id, count) in new[] { ("log", 40), ("plank", 40), ("stone", 40), ("iron_ingot", 40), ("glass", 20) })
            {
                var item = server.Content.Item(id);
                int left = count;
                while (left > 0)
                {
                    int chunk = Math.Min(left, item.MaxStack);
                    var stack = ItemStack.OfItem(item, chunk);
                    if (!server.Give(player.Inventory, stack) && !server.Give(player.Backpack, stack))
                        server.Give(player.Hotbar, stack);
                    left -= chunk;
                }
            }
        }

        private static void StandPlayer(SimWorld server, Sim.Players.Player player, int tx, int tz)
        {
            player.Move.X = BuildRules.TileCentre(tx);
            player.Move.Z = BuildRules.TileCentre(tz);
            player.Move.Y = server.Map.HeightAt(player.Move.X, player.Move.Z);
            player.Move.VelY = 0f;
            player.Move.Grounded = true;
        }

        // -----------------------------------------------------------------------------------------
        // Site selection & placement
        // -----------------------------------------------------------------------------------------

        private void PlaceConstructsOnSlopes(SimWorld server)
        {
            var map = server.Map;
            var vdepotDef = _session.Content.Building("vehicle_depot");
            var depotDef = _session.Content.Building("depot");
            var sorterDef = _session.Content.Building("address_sorter_mk1");
            var turretDef = _session.Content.Building("turret");
            var inserterDef = _session.Content.Building("inserter");
            var woodWall = _session.Content.Building("wall_wood");
            var stoneWall = _session.Content.Building("wall_stone");
            var gateDef = _session.Content.Building("gate");

            // 1. Find a unified open-hillside cluster for Vehicle Depot (3×3), Depot (2×2), and Address Sorter (2×2)
            //    with a verified clear low 3/4 downhill overview camera.
            if (FindPadCluster(server, vdepotDef, depotDef, sorterDef,
                out int vx, out int vz, out int dx, out int dz, out int sx, out int sz))
            {
                _vdepot = server.PutUp(vdepotDef, vx, vz, 0);
                _depot = server.PutUp(depotDef, dx, dz, 0);
                _sorter = server.PutUp(sorterDef, sx, sz, 0);
                LogConstruct(map, "Vehicle Depot", _vdepot);
                LogConstruct(map, "Depot", _depot);
                LogConstruct(map, "Address Sorter", _sorter);
            }
            else
            {
                // Fallback: place individually on best open sloped hillside sites.
                if (FindSlopedSite(server, vdepotDef, -1, -1, 35, openGrassOnly: true, out vx, out vz))
                {
                    _vdepot = server.PutUp(vdepotDef, vx, vz, 0);
                    LogConstruct(map, "Vehicle Depot", _vdepot);
                }
                else Check(false, "no sloped buildable 3x3 site for Vehicle Depot");

                int anchorX = _vdepot?.Tx ?? map.Cols / 2;
                int anchorZ = _vdepot?.Tz ?? map.Rows / 2;
                if (FindSlopedSite(server, depotDef, anchorX, anchorZ, 30, openGrassOnly: true, out dx, out dz))
                {
                    _depot = server.PutUp(depotDef, dx, dz, 0);
                    LogConstruct(map, "Depot", _depot);
                }
                else Check(false, "no sloped buildable 2x2 site for Depot");

                if (FindSlopedSite(server, sorterDef, anchorX, anchorZ, 25, openGrassOnly: true, out sx, out sz))
                {
                    _sorter = server.PutUp(sorterDef, sx, sz, 0);
                    LogConstruct(map, "Address Sorter", _sorter);
                }
                else Check(false, "no sloped buildable 2x2 site for Address Sorter");
            }

            // 2. Place Turret (1×1) and Inserter (1×1) side-by-side on an open axis-aligned slope where both corners
            //    of the turret skirt's downhill face are exposed by >= ~0.20 m so the skirt reads cleanly rectangular.
            if (FindTurretInserterPair(server, turretDef, inserterDef, out int ttx, out int ttz, out int itx, out int itz, out int turretRot, out int inserterRot))
            {
                _turret = server.PutUp(turretDef, ttx, ttz, turretRot);
                _inserter = server.PutUp(inserterDef, itx, itz, inserterRot);
                LogConstruct(map, "Turret", _turret);
                LogConstruct(map, "Inserter", _inserter);
                LogSkirtFace(map, "Turret", _turret);
                LogSkirtFace(map, "Inserter", _inserter);
            }
            else
            {
                int pAnchorX = _depot?.Tx ?? _vdepot?.Tx ?? map.Cols / 2;
                int pAnchorZ = _depot?.Tz ?? _vdepot?.Tz ?? map.Rows / 2;
                if (FindSlopedSite(server, turretDef, pAnchorX, pAnchorZ, 20, openGrassOnly: true, out int tx, out int tz))
                {
                    _turret = server.PutUp(turretDef, tx, tz, 0);
                    LogConstruct(map, "Turret", _turret);
                }
                else Check(false, "no sloped buildable 1x1 site for Turret");

                if (FindSlopedSite(server, inserterDef, _turret?.Tx ?? pAnchorX, _turret?.Tz ?? pAnchorZ, 20, openGrassOnly: true, out int ix, out int iz))
                {
                    _inserter = server.PutUp(inserterDef, ix, iz, 0);
                    LogConstruct(map, "Inserter", _inserter);
                }
                else Check(false, "no sloped buildable 1x1 site for Inserter");
            }

            // 3. Place 5-tile downhill Wall + Gate line on an open hillside with verified unobstructed low downhill view.
            if (FindSlopedWallLine(server, woodWall, length: 5, out int lx0, out int lz0, out int ldx, out int ldz, out int totalDrop, out _wallsCam))
            {
                int wallRot = ldz != 0 ? 1 : 0;
                BuildingDef[] seq = { woodWall, woodWall, gateDef, stoneWall, stoneWall };
                for (int k = 0; k < seq.Length; k++)
                {
                    var c = server.PutUp(seq[k], lx0 + ldx * k, lz0 + ldz * k, wallRot);
                    _wallLine.Add(c);
                }
                _hasWallsCam = true;
                GD.Print($"[construct-pad-shot] Wall+Gate line ({lx0},{lz0})->({lx0 + ldx * 4},{lz0 + ldz * 4}) rot={wallRot} totalDrop={totalDrop}cm");
            }
            else Check(false, "no sloped 5-tile wall+gate hillside line with clear downhill view found");

            RebuildPlacedBoxes(map);

            // 4. Reserve a steeply sloped inland hillside 2×2 Depot ghost site with a verified low downhill corner camera.
            _hasMultiGhostSite = FindMultiGhostSite(server, depotDef, out _multiGhostSite, out _multiGhostCam);
            _hasMultiGhostCam = _hasMultiGhostSite;
            Check(_hasMultiGhostSite, "no clearly sloped hillside site with clear downhill camera found for multi-tile ghost");

            // 5. Reserve a sloped open 4-tile drag-line ghost site with a verified low downhill camera.
            _hasDragGhostSite = FindDragGhostSite(server, woodWall, out _dragGhostSite, out _dragGhostCam);
            _hasDragGhostCam = _hasDragGhostSite;
            Check(_hasDragGhostSite, "no clearly sloped hillside site with clear downhill camera found for drag-line ghost");
        }

        private void RebuildPlacedBoxes(WorldMap map)
        {
            _placedBoxes.Clear();
            void Add(Construct? c) { if (c != null) _placedBoxes.Add(new ConstructBox(map, c)); }
            Add(_vdepot);
            Add(_depot);
            Add(_sorter);
            Add(_turret);
            Add(_inserter);
            foreach (var w in _wallLine) Add(w);
        }

        private readonly struct SkirtFaceInfo
        {
            public readonly string FaceName;
            public readonly int FaceDx;
            public readonly int FaceDz;
            public readonly float MinCornerExp;
            public readonly float MaxCornerExp;
            public readonly float CornerDiff;
            public readonly float ExpNW, ExpNE, ExpSE, ExpSW;

            public SkirtFaceInfo(
                string faceName, int faceDx, int faceDz,
                float minCornerExp, float maxCornerExp, float cornerDiff,
                float expNW, float expNE, float expSE, float expSW)
            {
                FaceName = faceName;
                FaceDx = faceDx;
                FaceDz = faceDz;
                MinCornerExp = minCornerExp;
                MaxCornerExp = maxCornerExp;
                CornerDiff = cornerDiff;
                ExpNW = expNW;
                ExpNE = expNE;
                ExpSE = expSE;
                ExpSW = expSW;
            }
        }

        private static SkirtFaceInfo AnalyzeSkirtFace(WorldMap map, in ConstructSeating.SeatingSpec s)
        {
            float hx = s.SkirtSizeX * 0.5f;
            float hz = s.SkirtSizeZ * 0.5f;
            float nw = s.BaseY - map.HeightAt(s.SkirtCenterX - hx, s.SkirtCenterZ - hz);
            float ne = s.BaseY - map.HeightAt(s.SkirtCenterX + hx, s.SkirtCenterZ - hz);
            float se = s.BaseY - map.HeightAt(s.SkirtCenterX + hx, s.SkirtCenterZ + hz);
            float sw = s.BaseY - map.HeightAt(s.SkirtCenterX - hx, s.SkirtCenterZ + hz);

            (string Name, int Dx, int Dz, float A, float B)[] faces =
            {
                ("North", 0, -1, nw, ne),
                ("South", 0, +1, sw, se),
                ("East", +1, 0, ne, se),
                ("West", -1, 0, nw, sw),
            };

            int bestIdx = 0;
            float bestMin = float.NegativeInfinity;
            float bestDiff = float.PositiveInfinity;
            for (int i = 0; i < faces.Length; i++)
            {
                float lo = MathF.Min(faces[i].A, faces[i].B);
                float diff = MathF.Abs(faces[i].A - faces[i].B);
                if (lo > bestMin + 1e-4f || (MathF.Abs(lo - bestMin) <= 1e-4f && diff < bestDiff))
                {
                    bestMin = lo;
                    bestDiff = diff;
                    bestIdx = i;
                }
            }
            var f = faces[bestIdx];
            return new SkirtFaceInfo(
                f.Name, f.Dx, f.Dz,
                MathF.Min(f.A, f.B), MathF.Max(f.A, f.B), MathF.Abs(f.A - f.B),
                nw, ne, se, sw);
        }

        private static void LogSkirtFace(WorldMap map, string label, Construct c)
        {
            var s = ConstructSeating.Compute(map, c);
            if (!s.HasSkirt) return;
            var f = AnalyzeSkirtFace(map, in s);
            GD.Print($"[construct-pad-shot] {label} skirt face={f.FaceName} minCorner={f.MinCornerExp:0.00}m maxCorner={f.MaxCornerExp:0.00}m diff={f.CornerDiff:0.00}m exposures=[NW={f.ExpNW:+0.00;-0.00} NE={f.ExpNE:+0.00;-0.00} SE={f.ExpSE:+0.00;-0.00} SW={f.ExpSW:+0.00;-0.00}]");
        }

        private static void LogConstruct(WorldMap map, string label, Construct c)
        {
            var s = ConstructSeating.Compute(map, c);
            int spread = s.MaxGroundCm - s.MinGroundCm;
            int exposed = s.BaseCm - s.MinGroundCm;
            GD.Print($"[construct-pad-shot] {label} at ({c.Tx},{c.Tz}) rot={c.Rotation} padY={s.BaseY:0.00}m spread={spread}cm exposed={exposed}cm skirt={s.SkirtDepthCm}cm");
        }

        private bool IsOpenHillsideFootprint(WorldMap map, BuildingDef def, int tx, int tz, int rotation, bool grassOnly)
        {
            ConstructSeating.GetPadTileBounds(def, tx, tz, rotation, out int minX, out int maxX, out int minZ, out int maxZ);
            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    var t = map.GetTile(x, z);
                    if (grassOnly ? t != TileType.Grass : (t != TileType.Grass && t != TileType.Beach))
                        return false;
                    float wx = BuildRules.TileCentre(x), wz = BuildRules.TileCentre(z);
                    if (_obstacles.InSiteExclusion(wx, wz)) return false;
                }
            }
            return true;
        }

        private static bool FootprintsDisjointWithGap(
            BuildingDef a, int ax, int az, BuildingDef b, int bx, int bz, int minGapTiles)
        {
            ConstructSeating.GetPadTileBounds(a, ax, az, 0, out int ax0, out int ax1, out int az0, out int az1);
            ConstructSeating.GetPadTileBounds(b, bx, bz, 0, out int bx0, out int bx1, out int bz0, out int bz1);
            return ax1 + minGapTiles < bx0 || bx1 + minGapTiles < ax0 || az1 + minGapTiles < bz0 || bz1 + minGapTiles < az0;
        }

        private bool FindPadCluster(
            SimWorld server, BuildingDef vdepotDef, BuildingDef depotDef, BuildingDef sorterDef,
            out int bestVx, out int bestVz, out int bestDx, out int bestDz, out int bestSx, out int bestSz)
        {
            var map = server.Map;
            bestVx = bestVz = bestDx = bestDz = bestSx = bestSz = -1;

            // Gather ALL candidate sloped open-grass 3×3 sites for Vehicle Depot.
            var vCandidates = new List<(int Tx, int Tz, float Score, ConstructSeating.SeatingSpec Spec, float Dx, float Dz)>();
            for (int tz = 3; tz < map.Rows - 5; tz++)
            {
                for (int tx = 3; tx < map.Cols - 5; tx++)
                {
                    if (BuildRules.CheckPlacement(map, server.Constructs, vdepotDef, tx, tz, 0) != OpResult.Ok) continue;
                    if (!IsOpenHillsideFootprint(map, vdepotDef, tx, tz, 0, grassOnly: true)) continue;
                    var spec = ConstructSeating.Compute(map, vdepotDef, tx, tz, 0);
                    int spread = spec.MaxGroundCm - spec.MinGroundCm;
                    int exposed = spec.BaseCm - spec.MinGroundCm;
                    if (spread < 28 || exposed < 16) continue;
                    DownhillVector(map, vdepotDef, tx, tz, 0, out float ddx, out float ddz);
                    float score = exposed * 2.2f + spread;
                    vCandidates.Add((tx, tz, score, spec, ddx, ddz));
                }
            }

            // Precompute all valid open-grass sloped 2×2 sites (same footprint for Depot and Sorter).
            var twoCandidates = new List<(int Tx, int Tz, int Spread, int Exposed, ConstructSeating.SeatingSpec Spec, float Dx, float Dz)>();
            for (int tz = 3; tz < map.Rows - 4; tz++)
            {
                for (int tx = 3; tx < map.Cols - 4; tx++)
                {
                    if (BuildRules.CheckPlacement(map, server.Constructs, depotDef, tx, tz, 0) != OpResult.Ok) continue;
                    if (!IsOpenHillsideFootprint(map, depotDef, tx, tz, 0, grassOnly: true)) continue;
                    var spec = ConstructSeating.Compute(map, depotDef, tx, tz, 0);
                    int spread = spec.MaxGroundCm - spec.MinGroundCm;
                    int exposed = spec.BaseCm - spec.MinGroundCm;
                    if (spread < 26 || exposed < 15) continue;
                    DownhillVector(map, depotDef, tx, tz, 0, out float ddx, out float ddz);
                    twoCandidates.Add((tx, tz, spread, exposed, spec, ddx, ddz));
                }
            }

            // Score every 3×3 site by how many valid flanking 2×2 sloped sites it has nearby, then pick diverse anchors across the whole island!
            var rankedV = new List<(int Idx, float Rank)>(vCandidates.Count);
            for (int vi = 0; vi < vCandidates.Count; vi++)
            {
                var v = vCandidates[vi];
                float vCx = v.Spec.SkirtCenterX, vCz = v.Spec.SkirtCenterZ;
                int nearCount = 0;
                for (int i = 0; i < twoCandidates.Count; i++)
                {
                    var c = twoCandidates[i];
                    if (!FootprintsDisjointWithGap(vdepotDef, v.Tx, v.Tz, depotDef, c.Tx, c.Tz, minGapTiles: 0)) continue;
                    float rx = c.Spec.SkirtCenterX - vCx, rz = c.Spec.SkirtCenterZ - vCz;
                    if (rx * rx + rz * rz > 16.0f * 16.0f) continue;
                    if (c.Dx * v.Dx + c.Dz * v.Dz < 0.15f) continue;
                    nearCount++;
                }
                if (nearCount < 2) continue;
                // Prefer open clear hillsides with clear downhill eye space and many nearby 2×2 sloped neighbors.
                float clearDown = _obstacles.MinPropDistanceToSegment(
                    new Vector3(vCx + v.Dx * 12f, v.Spec.BaseY + 1.5f, vCz + v.Dz * 12f),
                    new Vector3(vCx, v.Spec.BaseY + 1.0f, vCz));
                float rank = v.Score + Math.Min(nearCount, 20) * 6.0f + Math.Min(clearDown, 4f) * 14f;
                rankedV.Add((vi, rank));
            }
            rankedV.Sort((a, b) => b.Rank.CompareTo(a.Rank));

            var diverseV = new List<int>();
            for (int i = 0; i < rankedV.Count && diverseV.Count < 90; i++)
            {
                var c = vCandidates[rankedV[i].Idx];
                bool tooClose = false;
                for (int k = 0; k < diverseV.Count; k++)
                {
                    var prev = vCandidates[diverseV[k]];
                    if (Math.Abs(prev.Tx - c.Tx) <= 2 && Math.Abs(prev.Tz - c.Tz) <= 2)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (!tooClose) diverseV.Add(rankedV[i].Idx);
            }

            float bestClusterScore = float.NegativeInfinity;
            var nearby = new List<(int Tx, int Tz, int Spread, int Exposed, ConstructSeating.SeatingSpec Spec, float Dx, float Dz, float AlongDown, float Across, float Score)>();

            for (int di = 0; di < diverseV.Count; di++)
            {
                var v = vCandidates[diverseV[di]];
                float vCx = v.Spec.SkirtCenterX, vCz = v.Spec.SkirtCenterZ;
                float sideX = -v.Dz, sideZ = v.Dx;

                nearby.Clear();
                for (int i = 0; i < twoCandidates.Count; i++)
                {
                    var c = twoCandidates[i];
                    if (!FootprintsDisjointWithGap(vdepotDef, v.Tx, v.Tz, depotDef, c.Tx, c.Tz, minGapTiles: 0)) continue;
                    float relX = c.Spec.SkirtCenterX - vCx;
                    float relZ = c.Spec.SkirtCenterZ - vCz;
                    float dist = MathF.Sqrt(relX * relX + relZ * relZ);
                    if (dist > 16.0f) continue;

                    float dotDown = c.Dx * v.Dx + c.Dz * v.Dz;
                    if (dotDown < 0.15f) continue;

                    float alongDown = relX * v.Dx + relZ * v.Dz;
                    float across = relX * sideX + relZ * sideZ;
                    // Avoid placing a 2×2 directly downhill in front of the 3×3 Vehicle Depot's skirt.
                    if (alongDown > 3.5f && MathF.Abs(across) < 4.2f) continue;
                    float candScore = c.Exposed * 2.5f + c.Spread + dotDown * 22f - dist * 3.0f - MathF.Abs(alongDown) * 2.0f;
                    nearby.Add((c.Tx, c.Tz, c.Spread, c.Exposed, c.Spec, c.Dx, c.Dz, alongDown, across, candScore));
                }
                if (nearby.Count < 2) continue;
                nearby.Sort((a, b) => b.Score.CompareTo(a.Score));

                var diverseTwo = new List<(int Tx, int Tz, int Spread, int Exposed, ConstructSeating.SeatingSpec Spec, float Dx, float Dz, float AlongDown, float Across, float Score)>();
                for (int i = 0; i < nearby.Count && diverseTwo.Count < 10; i++)
                {
                    bool tooClose = false;
                    for (int k = 0; k < diverseTwo.Count; k++)
                    {
                        if (Math.Abs(diverseTwo[k].Tx - nearby[i].Tx) <= 1 && Math.Abs(diverseTwo[k].Tz - nearby[i].Tz) <= 1)
                        {
                            tooClose = true;
                            break;
                        }
                    }
                    if (!tooClose) diverseTwo.Add(nearby[i]);
                }

                for (int i = 0; i < diverseTwo.Count; i++)
                {
                    var a = diverseTwo[i];
                    for (int j = i + 1; j < diverseTwo.Count; j++)
                    {
                        var b = diverseTwo[j];
                        if (!FootprintsDisjointWithGap(depotDef, a.Tx, a.Tz, sorterDef, b.Tx, b.Tz, minGapTiles: 0)) continue;
                        float abDist = MathF.Sqrt(
                            (a.Spec.SkirtCenterX - b.Spec.SkirtCenterX) * (a.Spec.SkirtCenterX - b.Spec.SkirtCenterX) +
                            (a.Spec.SkirtCenterZ - b.Spec.SkirtCenterZ) * (a.Spec.SkirtCenterZ - b.Spec.SkirtCenterZ));
                        if (abDist > 21.0f) continue;

                        var specs = new (BuildingDef Def, int Tx, int Tz, ConstructSeating.SeatingSpec Spec)[]
                        {
                            (vdepotDef, v.Tx, v.Tz, v.Spec),
                            (depotDef, a.Tx, a.Tz, a.Spec),
                            (sorterDef, b.Tx, b.Tz, b.Spec),
                        };
                        if (!TryFindClusterPreviewCamera(map, specs, out var cam)) continue;

                        float flankBonus = (a.Across * b.Across < 0f) ? 20f : 0f;
                        bool allSeparated =
                            FootprintsDisjointWithGap(vdepotDef, v.Tx, v.Tz, depotDef, a.Tx, a.Tz, minGapTiles: 1) &&
                            FootprintsDisjointWithGap(vdepotDef, v.Tx, v.Tz, sorterDef, b.Tx, b.Tz, minGapTiles: 1) &&
                            FootprintsDisjointWithGap(depotDef, a.Tx, a.Tz, sorterDef, b.Tx, b.Tz, minGapTiles: 1);
                        float sepBonus = allSeparated ? 45f : 0f;
                        float totalScore =
                            (v.Spec.BaseCm - v.Spec.MinGroundCm) * 2.2f +
                            a.Exposed * 2.5f +
                            b.Exposed * 2.5f +
                            (v.Spec.MaxGroundCm - v.Spec.MinGroundCm) * 0.6f +
                            (a.Spread + b.Spread) * 0.6f +
                            flankBonus +
                            sepBonus +
                            cam.Score;

                        if (totalScore > bestClusterScore)
                        {
                            bestClusterScore = totalScore;
                            bestVx = v.Tx; bestVz = v.Tz;
                            bestDx = a.Tx; bestDz = a.Tz;
                            bestSx = b.Tx; bestSz = b.Tz;
                        }
                    }
                }
            }

            return bestVx >= 0;
        }

        private bool FindTurretInserterPair(
            SimWorld server, BuildingDef turretDef, BuildingDef inserterDef,
            out int bestTx, out int bestTz, out int bestIx, out int bestIz, out int bestTurretRot, out int bestInserterRot)
        {
            var map = server.Map;
            bestTx = bestTz = bestIx = bestIz = -1;
            bestTurretRot = 0;
            bestInserterRot = 1;

            var existingBoxes = new List<ConstructBox>();
            if (_vdepot != null) existingBoxes.Add(new ConstructBox(map, _vdepot));
            if (_depot != null) existingBoxes.Add(new ConstructBox(map, _depot));
            if (_sorter != null) existingBoxes.Add(new ConstructBox(map, _sorter));

            // Try strict axis-aligned slope first (both turret downhill face corners exposed >= 0.20 m),
            // then relax gently if a seed has milder slopes.
            float[] minTurretExps = { 0.195f, 0.15f, 0.10f };
            float[] minInsExps = { 0.11f, 0.08f, 0.05f };

            for (int pass = 0; pass < minTurretExps.Length; pass++)
            {
                float minTExp = minTurretExps[pass];
                float minIExp = minInsExps[pass];
                var pairCands = new List<(int Tx, int Tz, int Ix, int Iz, ConstructSeating.SeatingSpec TSpec, ConstructSeating.SeatingSpec ISpec, SkirtFaceInfo TFace, float PreScore)>();

                for (int tz = 3; tz < map.Rows - 3; tz++)
                {
                    for (int tx = 3; tx < map.Cols - 3; tx++)
                    {
                        if (BuildRules.CheckPlacement(map, server.Constructs, turretDef, tx, tz, 0) != OpResult.Ok) continue;
                        if (!IsOpenHillsideFootprint(map, turretDef, tx, tz, 0, grassOnly: true)) continue;
                        var tSpec = ConstructSeating.Compute(map, turretDef, tx, tz, 0);
                        if (!tSpec.HasSkirt) continue;
                        var tFace = AnalyzeSkirtFace(map, in tSpec);
                        if (tFace.MinCornerExp < minTExp || tFace.CornerDiff > 0.10f) continue;

                        int perpX = -tFace.FaceDz;
                        int perpZ = tFace.FaceDx;
                        int[] lateralSteps = { 1, -1, 2, -2 };
                        foreach (int st in lateralSteps)
                        {
                            int ix = tx + perpX * st;
                            int iz = tz + perpZ * st;
                            if (!map.InBounds(ix, iz)) continue;
                            if (BuildRules.CheckPlacement(map, server.Constructs, inserterDef, ix, iz, 0) != OpResult.Ok) continue;
                            if (!IsOpenHillsideFootprint(map, inserterDef, ix, iz, 0, grassOnly: true)) continue;
                            var iSpec = ConstructSeating.Compute(map, inserterDef, ix, iz, 0);
                            if (!iSpec.HasSkirt) continue;
                            var iFace = AnalyzeSkirtFace(map, in iSpec);
                            if (iFace.FaceDx != tFace.FaceDx || iFace.FaceDz != tFace.FaceDz) continue;
                            if (iFace.MinCornerExp < minIExp) continue;

                            float tcx = tSpec.SkirtCenterX, tcz = tSpec.SkirtCenterZ;
                            float icx = iSpec.SkirtCenterX, icz = iSpec.SkirtCenterZ;
                            float midX = (tcx + icx) * 0.5f, midZ = (tcz + icz) * 0.5f;

                            // Ensure an open hillside with zero trees/branches overhanging the skirt or camera sightline.
                            float treeT = _obstacles.MinTreeDistance(tcx, tcz);
                            float treeI = _obstacles.MinTreeDistance(icx, icz);
                            float treeM = _obstacles.MinTreeDistance(midX + tFace.FaceDx * 3.0f, midZ + tFace.FaceDz * 3.0f);
                            float treeC = _obstacles.MinTreeDistance(midX + tFace.FaceDx * 6.0f, midZ + tFace.FaceDz * 6.0f);
                            float minTree = MathF.Min(MathF.Min(treeT, treeI), MathF.Min(treeM, treeC));
                            float treeScore = MathF.Min(minTree, 10f) * 10f + (minTree < 5.0f ? -120f : 0f);

                            // Sunlit downhill faces (Atmosphere.ToSun ≈ (0.80, 0.33, 0.50)) give crisp masonry contrast.
                            float sunDot = (tFace.FaceDx * 0.80f + tFace.FaceDz * 0.50f) / MathF.Sqrt(0.80f * 0.80f + 0.33f * 0.33f + 0.50f * 0.50f);

                            // Prefer sloped grassy hillsides where the tile immediately downhill is grass and pad is elevated.
                            int dtx = tx + tFace.FaceDx, dtz = tz + tFace.FaceDz;
                            bool downIsGrass = map.InBounds(dtx, dtz) && map.GetTile(dtx, dtz) == TileType.Grass;
                            float hillsideBonus = (downIsGrass ? 20f : 0f) + (tSpec.BaseY >= 0.65f ? 14f : 0f);

                            float preScore =
                                tFace.MinCornerExp * 220f +
                                tFace.MaxCornerExp * 45f -
                                tFace.CornerDiff * 90f +
                                iFace.MinCornerExp * 75f +
                                treeScore +
                                sunDot * 24f +
                                hillsideBonus +
                                (Math.Abs(st) == 2 ? 6f : 0f);

                            pairCands.Add((tx, tz, ix, iz, tSpec, iSpec, tFace, preScore));
                        }
                    }
                }

                pairCands.Sort((x, y) => y.PreScore.CompareTo(x.PreScore));

                float bestScore = float.NegativeInfinity;
                int tested = 0;
                for (int c = 0; c < pairCands.Count && tested < 80; c++)
                {
                    var cand = pairCands[c];
                    tested++;

                    var pairSpecs = new (BuildingDef Def, int Tx, int Tz, ConstructSeating.SeatingSpec Spec)[]
                    {
                        (turretDef, cand.Tx, cand.Tz, cand.TSpec),
                        (inserterDef, cand.Ix, cand.Iz, cand.ISpec),
                    };
                    if (!TryFindAxisAlignedFaceCamera(
                        map, pairSpecs, cand.TFace.FaceDx, cand.TFace.FaceDz, existingBoxes,
                        minDist: 4.5f, maxDist: 7.0f, abovePadMin: 0.80f, abovePadMax: 1.65f, preferAbovePad: 1.15f,
                        targetYOffset: 0.35f, maxTurretFaceAngleCos: 0.90f, out var pairCam))
                        continue;

                    var singleSpec = new[] { pairSpecs[0] };
                    if (!TryFindAxisAlignedFaceCamera(
                        map, singleSpec, cand.TFace.FaceDx, cand.TFace.FaceDz, existingBoxes,
                        minDist: 3.4f, maxDist: 5.2f, abovePadMin: 0.95f, abovePadMax: 1.85f, preferAbovePad: 1.30f,
                        targetYOffset: 0.30f, maxTurretFaceAngleCos: 0.96f, out var singleCam))
                        continue;

                    float score = cand.PreScore + pairCam.Score * 0.65f + singleCam.Score * 0.35f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestTx = cand.Tx; bestTz = cand.Tz;
                        bestIx = cand.Ix; bestIz = cand.Iz;
                        bestTurretRot = FacingFromVector(cand.TFace.FaceDx, cand.TFace.FaceDz);
                        // Point the inserter's orange boom laterally away from the turret so it reads cleanly in profile.
                        bestInserterRot = FacingFromVector(cand.Ix - cand.Tx, cand.Iz - cand.Tz);
                    }
                }

                if (bestTx >= 0) return true;
            }

            return false;
        }

        private bool FindSlopedSite(
            SimWorld server, BuildingDef def, int preferX, int preferZ, int minSpreadCm, bool openGrassOnly,
            out int bestX, out int bestZ)
        {
            var map = server.Map;
            bestX = -1;
            bestZ = -1;
            float bestScore = float.NegativeInfinity;

            for (int tz = 2; tz < map.Rows - 4; tz++)
            {
                for (int tx = 2; tx < map.Cols - 4; tx++)
                {
                    if (BuildRules.CheckPlacement(map, server.Constructs, def, tx, tz, 0) != OpResult.Ok) continue;
                    if (openGrassOnly && !IsOpenHillsideFootprint(map, def, tx, tz, 0, grassOnly: true)) continue;
                    var spec = ConstructSeating.Compute(map, def, tx, tz, 0);
                    int spread = spec.MaxGroundCm - spec.MinGroundCm;
                    int exposed = spec.BaseCm - spec.MinGroundCm;
                    if (spread < minSpreadCm) continue;
                    float distPenalty = 0f;
                    if (preferX >= 0)
                    {
                        float d = MathF.Sqrt((tx - preferX) * (tx - preferX) + (tz - preferZ) * (tz - preferZ));
                        distPenalty = d * 4.0f;
                    }
                    float score = exposed * 2.0f + spread - distPenalty;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestX = tx;
                        bestZ = tz;
                    }
                }
            }
            if (bestX >= 0) return true;
            if (openGrassOnly) return FindSlopedSite(server, def, preferX, preferZ, minSpreadCm, openGrassOnly: false, out bestX, out bestZ);
            if (minSpreadCm > 5) return FindSlopedSite(server, def, preferX, preferZ, 5, openGrassOnly: false, out bestX, out bestZ);
            return false;
        }

        private bool FindSlopedWallLine(
            SimWorld server, BuildingDef wallDef, int length,
            out int startX, out int startZ, out int stepX, out int stepZ, out int bestDrop, out CameraShot bestCam)
        {
            var map = server.Map;
            startX = startZ = stepX = stepZ = 0;
            bestDrop = -1;
            bestCam = default;
            float bestScore = float.NegativeInfinity;

            var existingBoxes = new List<ConstructBox>();
            void AddBox(Construct? c) { if (c != null) existingBoxes.Add(new ConstructBox(map, c)); }
            AddBox(_vdepot); AddBox(_depot); AddBox(_sorter); AddBox(_turret); AddBox(_inserter);

            var cands = new List<(int Tx, int Tz, int Dx, int Dz, int Rot, int Drop, float PreScore)>();
            (int Dx, int Dz)[] dirs = { (1, 0), (0, 1) };

            foreach (var (dx, dz) in dirs)
            {
                int rot = dz != 0 ? 1 : 0;
                for (int tz = 3; tz < map.Rows - length - 3; tz++)
                {
                    for (int tx = 3; tx < map.Cols - length - 3; tx++)
                    {
                        bool ok = true;
                        int minTileSpread = int.MaxValue;
                        int minDropCm = int.MaxValue;
                        int prevH = 0;
                        int sign = 0;
                        bool monotonic = true;

                        for (int k = 0; k < length; k++)
                        {
                            int x = tx + dx * k, z = tz + dz * k;
                            if (BuildRules.CheckPlacement(map, server.Constructs, wallDef, x, z, rot) != OpResult.Ok)
                            {
                                ok = false;
                                break;
                            }
                            if (!IsOpenHillsideFootprint(map, wallDef, x, z, rot, grassOnly: true))
                            {
                                ok = false;
                                break;
                            }
                            var s = ConstructSeating.Compute(map, wallDef, x, z, rot);
                            int sp = s.MaxGroundCm - s.MinGroundCm;
                            if (sp < minTileSpread) minTileSpread = sp;
                            if (s.BaseDropCm < minDropCm) minDropCm = s.BaseDropCm;
                            int h = s.BaseCm;
                            if (k > 0)
                            {
                                int dh = h - prevH;
                                if (Math.Abs(dh) < 5) monotonic = false;
                                int curSign = Math.Sign(dh);
                                if (sign == 0) sign = curSign;
                                else if (curSign != 0 && curSign != sign) monotonic = false;
                            }
                            prevH = h;
                        }
                        if (!ok || !monotonic || minTileSpread < 12) continue;

                        int h0 = map.HeightCmAt(BuildRules.TileCentre(tx), BuildRules.TileCentre(tz));
                        int h1 = map.HeightCmAt(BuildRules.TileCentre(tx + dx * (length - 1)), BuildRules.TileCentre(tz + dz * (length - 1)));
                        int drop = Math.Abs(h1 - h0);
                        if (drop < 85) continue;

                        float preScore = drop * 1.4f + minTileSpread * 2.0f + minDropCm;
                        cands.Add((tx, tz, dx, dz, rot, drop, preScore));
                    }
                }
            }
            cands.Sort((a, b) => b.PreScore.CompareTo(a.PreScore));

            // Test spatially diverse candidate lines across the whole island.
            var testedRegions = new List<(int Tx, int Tz, int Rot)>();
            for (int i = 0; i < cands.Count && testedRegions.Count < 100; i++)
            {
                var c = cands[i];
                bool nearPrev = false;
                for (int r = 0; r < testedRegions.Count; r++)
                {
                    if (testedRegions[r].Rot == c.Rot && Math.Abs(testedRegions[r].Tx - c.Tx) <= 1 && Math.Abs(testedRegions[r].Tz - c.Tz) <= 1)
                    {
                        nearPrev = true;
                        break;
                    }
                }
                if (nearPrev) continue;
                testedRegions.Add((c.Tx, c.Tz, c.Rot));

                if (!TryFindWallLineCamera(map, wallDef, c.Tx, c.Tz, c.Dx, c.Dz, length, c.Rot, existingBoxes, out var cam, isGhost: false))
                    continue;

                float score = c.PreScore + cam.Score;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestDrop = c.Drop;
                    startX = c.Tx;
                    startZ = c.Tz;
                    stepX = c.Dx;
                    stepZ = c.Dz;
                    bestCam = cam;
                }
            }
            return bestDrop > 0;
        }

        private bool FindMultiGhostSite(
            SimWorld server, BuildingDef def,
            out (int Tx, int Tz, int StandTx, int StandTz) site, out CameraShot bestCam)
        {
            var map = server.Map;
            float range = server.Content.Balance.GetFloat("buildRange");
            site = default;
            bestCam = default;
            float bestScore = float.NegativeInfinity;

            var cands = new List<(int Tx, int Tz, int Stx, int Stz, ConstructSeating.SeatingSpec Spec, float PreScore)>();
            for (int tz = 4; tz < map.Rows - 5; tz++)
            {
                for (int tx = 4; tx < map.Cols - 5; tx++)
                {
                    if (BuildRules.CheckPlacement(map, server.Constructs, def, tx, tz, 0) != OpResult.Ok) continue;
                    // Strictly inland open grass hillside (not beach/shore!)
                    if (!IsOpenHillsideFootprint(map, def, tx, tz, 0, grassOnly: true)) continue;
                    if (NearBeachOrWater(map, tx, tz, radiusTiles: 3)) continue;

                    var spec = ConstructSeating.Compute(map, def, tx, tz, 0);
                    int spread = spec.MaxGroundCm - spec.MinGroundCm;
                    int exposed = spec.BaseCm - spec.MinGroundCm;
                    if (spread < 50 || exposed < 30) continue;

                    if (!FindStandSpot(server, tx, tz, def, range, out int stx, out int stz)) continue;

                    DownhillVector(map, def, tx, tz, 0, out float ddx, out float ddz);
                    float beyondY = map.HeightAt(spec.SkirtCenterX + ddx * 5.0f, spec.SkirtCenterZ + ddz * 5.0f);
                    float uphillY = map.HeightAt(spec.SkirtCenterX - ddx * 5.0f, spec.SkirtCenterZ - ddz * 5.0f);
                    float surroundingDrop = Math.Clamp((uphillY - beyondY) * 100f, 0f, 350f);

                    float preScore = exposed * 4.0f + spread * 1.6f + surroundingDrop * 0.45f;
                    cands.Add((tx, tz, stx, stz, spec, preScore));
                }
            }
            cands.Sort((a, b) => b.PreScore.CompareTo(a.PreScore));

            for (int i = 0; i < cands.Count && i < 80; i++)
            {
                var c = cands[i];
                if (!TryFindMultiGhostCamera(map, def, c.Tx, c.Tz, in c.Spec, out var cam)) continue;

                float score = c.PreScore + cam.Score;
                if (score > bestScore)
                {
                    bestScore = score;
                    site = (c.Tx, c.Tz, c.Stx, c.Stz);
                    bestCam = cam;
                }
            }
            return bestScore > float.NegativeInfinity;
        }

        private bool FindDragGhostSite(
            SimWorld server, BuildingDef wallDef,
            out (int StartTx, int StartTz, int EndTx, int EndTz, int StandTx, int StandTz) site, out CameraShot bestCam)
        {
            var map = server.Map;
            float range = server.Content.Balance.GetFloat("buildRange");
            site = default;
            bestCam = default;
            float bestScore = float.NegativeInfinity;
            const int len = 4;
            (int Dx, int Dz)[] dirs = { (1, 0), (0, 1) };

            var cands = new List<(int Tx, int Tz, int Ex, int Ez, int Dx, int Dz, int Rot, int Stx, int Stz, float PreScore)>();
            foreach (var (dx, dz) in dirs)
            {
                int rot = dz != 0 ? 1 : 0;
                for (int tz = 4; tz < map.Rows - len - 4; tz++)
                {
                    for (int tx = 4; tx < map.Cols - len - 4; tx++)
                    {
                        bool ok = true;
                        int minSpread = int.MaxValue;
                        int prevH = 0;
                        int sign = 0;
                        bool monotonic = true;

                        for (int k = 0; k < len; k++)
                        {
                            int x = tx + dx * k, z = tz + dz * k;
                            if (BuildRules.CheckPlacement(map, server.Constructs, wallDef, x, z, rot) != OpResult.Ok)
                            {
                                ok = false;
                                break;
                            }
                            if (!IsOpenHillsideFootprint(map, wallDef, x, z, rot, grassOnly: true))
                            {
                                ok = false;
                                break;
                            }
                            var s = ConstructSeating.Compute(map, wallDef, x, z, rot);
                            int sp = s.MaxGroundCm - s.MinGroundCm;
                            if (sp < minSpread) minSpread = sp;
                            int h = s.BaseCm;
                            if (k > 0)
                            {
                                int dh = h - prevH;
                                if (Math.Abs(dh) < 5) monotonic = false;
                                int curSign = Math.Sign(dh);
                                if (sign == 0) sign = curSign;
                                else if (curSign != 0 && curSign != sign) monotonic = false;
                            }
                            prevH = h;
                        }
                        if (!ok || !monotonic || minSpread < 10) continue;

                        int ex = tx + dx * (len - 1), ez = tz + dz * (len - 1);
                        int h0 = map.HeightCmAt(BuildRules.TileCentre(tx), BuildRules.TileCentre(tz));
                        int h1 = map.HeightCmAt(BuildRules.TileCentre(ex), BuildRules.TileCentre(ez));
                        int drop = Math.Abs(h1 - h0);
                        if (drop < 65) continue;

                        if (_hasMultiGhostSite)
                        {
                            float ddx = tx - _multiGhostSite.Tx, ddz = tz - _multiGhostSite.Tz;
                            if (ddx * ddx + ddz * ddz < 25f) continue;
                        }

                        int midX = (tx + ex) / 2, midZ = (tz + ez) / 2;
                        int perpX = -dz, perpZ = dx;
                        int chosenStx = -1, chosenStz = -1;
                        foreach (int side in new[] { 2, -2, 3, -3 })
                        {
                            int stx = midX + perpX * side, stz = midZ + perpZ * side;
                            if (!WalkableStand(map, server.Constructs, stx, stz)) continue;
                            float sx = BuildRules.TileCentre(stx), sz = BuildRules.TileCentre(stz);
                            float sy = map.HeightAt(sx, sz);
                            if (!BuildRules.InRange(tx, tz, sx, sz, range) || !BuildRules.InRange(ex, ez, sx, sz, range)) continue;
                            if (!BuildRules.InVerticalRange(map, tx, tz, sy) || !BuildRules.InVerticalRange(map, ex, ez, sy)) continue;
                            var pEye = new Vector3(sx, sy + SimConstants.EyeHeight, sz);
                            float x0 = BuildRules.TileCentre(tx), z0 = BuildRules.TileCentre(tz);
                            float x1 = BuildRules.TileCentre(ex), z1 = BuildRules.TileCentre(ez);
                            if (!_obstacles.SegmentClearOfObstacles(pEye, new Vector3(x0, map.HeightAt(x0, z0) + 0.12f, z0), _placedBoxes, null, terrainClearance: 0.02f, endT: 0.88f)) continue;
                            if (!_obstacles.SegmentClearOfObstacles(pEye, new Vector3(x1, map.HeightAt(x1, z1) + 0.12f, z1), _placedBoxes, null, terrainClearance: 0.02f, endT: 0.88f)) continue;
                            chosenStx = stx;
                            chosenStz = stz;
                            break;
                        }
                        if (chosenStx < 0) continue;

                        float preScore = drop * 1.5f + minSpread * 2.0f;
                        cands.Add((tx, tz, ex, ez, dx, dz, rot, chosenStx, chosenStz, preScore));
                    }
                }
            }
            cands.Sort((a, b) => b.PreScore.CompareTo(a.PreScore));

            var testedDrag = new List<(int Tx, int Tz, int Rot)>();
            for (int i = 0; i < cands.Count && testedDrag.Count < 100; i++)
            {
                var c = cands[i];
                bool nearPrev = false;
                for (int r = 0; r < testedDrag.Count; r++)
                {
                    if (testedDrag[r].Rot == c.Rot && Math.Abs(testedDrag[r].Tx - c.Tx) <= 1 && Math.Abs(testedDrag[r].Tz - c.Tz) <= 1)
                    {
                        nearPrev = true;
                        break;
                    }
                }
                if (nearPrev) continue;
                testedDrag.Add((c.Tx, c.Tz, c.Rot));

                if (!TryFindWallLineCamera(map, wallDef, c.Tx, c.Tz, c.Dx, c.Dz, len, c.Rot, _placedBoxes, out var cam, isGhost: true))
                    continue;

                float score = c.PreScore + cam.Score;
                if (score > bestScore)
                {
                    bestScore = score;
                    site = (c.Tx, c.Tz, c.Ex, c.Ez, c.Stx, c.Stz);
                    bestCam = cam;
                }
            }
            return bestScore > float.NegativeInfinity;
        }

        private bool FindStandSpot(SimWorld server, int tx, int tz, BuildingDef def, float range, out int stx, out int stz)
        {
            var map = server.Map;
            ConstructSeating.GetPadTileBounds(def, tx, tz, 0, out int minX, out int maxX, out int minZ, out int maxZ);
            float gx = BuildRules.TileCentre(tx), gz = BuildRules.TileCentre(tz);
            float gy = map.HeightAt(gx, gz);

            // Prefer standing slightly uphill so the player's ViewRay hits tile (tx, tz) directly without clipping a crest.
            float bestScore = float.NegativeInfinity;
            stx = stz = 0;
            for (int dz = -3; dz <= 4; dz++)
            {
                for (int dx = -3; dx <= 4; dx++)
                {
                    int x = tx + dx, z = tz + dz;
                    if (x >= minX && x <= maxX && z >= minZ && z <= maxZ) continue;
                    if (!WalkableStand(map, server.Constructs, x, z)) continue;
                    float sx = BuildRules.TileCentre(x), sz = BuildRules.TileCentre(z);
                    float sy = map.HeightAt(sx, sz);
                    if (!BuildRules.InRange(tx, tz, sx, sz, range)) continue;
                    if (!BuildRules.InVerticalRange(map, tx, tz, sy)) continue;
                    var pEye = new Vector3(sx, sy + SimConstants.EyeHeight, sz);
                    if (!_obstacles.SegmentClearOfObstacles(pEye, new Vector3(gx, gy + 0.05f, gz), _placedBoxes, null, terrainClearance: 0.05f)) continue;
                    float score = (sy - gy) * 2.0f - MathF.Sqrt(dx * dx + dz * dz) * 0.4f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        stx = x;
                        stz = z;
                    }
                }
            }
            return bestScore > float.NegativeInfinity;
        }

        private static bool NearBeachOrWater(WorldMap map, int tx, int tz, int radiusTiles)
        {
            for (int dz = -radiusTiles; dz <= radiusTiles; dz++)
            {
                for (int dx = -radiusTiles; dx <= radiusTiles; dx++)
                {
                    int x = tx + dx, z = tz + dz;
                    if (!map.InBounds(x, z)) return true;
                    var t = map.GetTile(x, z);
                    if (t is TileType.Beach or TileType.Water or TileType.DeepWater) return true;
                }
            }
            return false;
        }

        private static bool WalkableStand(WorldMap map, ConstructField constructs, int tx, int tz) =>
            map.InBounds(tx, tz) && !map.IsWater(tx, tz) && !map.IsSolid(tx, tz) && !map.IsNavBlocked(tx, tz) && !constructs.Taken(tx, tz);

        // -----------------------------------------------------------------------------------------
        // Camera solvers (verified obstacle, building/porch/roof/PostOffice, prop, terrain, and FOV)
        // -----------------------------------------------------------------------------------------

        private void ComputeStaticCameraShots(WorldMap map)
        {
            // 1. Overview camera: try all 5 constructs first if turret+inserter are nearby; otherwise the 3 big pads.
            var bigThree = new List<Construct>();
            if (_vdepot != null) bigThree.Add(_vdepot);
            if (_depot != null) bigThree.Add(_depot);
            if (_sorter != null) bigThree.Add(_sorter);

            var allFive = new List<Construct>(bigThree);
            if (_turret != null) allFive.Add(_turret);
            if (_inserter != null) allFive.Add(_inserter);

            if (allFive.Count == 5 && MaxPairwiseDistance(allFive) <= 17.5f &&
                TryFindMultiConstructCamera(map, allFive, minDist: 10.0f, maxDist: 19.5f, out _overviewCam))
            {
                _hasOverviewCam = true;
                _overviewIncludesTurretInserter = true;
                GD.Print($"[construct-pad-shot] overview camera frames all 5 constructs (vdepot+depot+sorter+turret+inserter) eye={_overviewCam.Eye:0.00} target={_overviewCam.Target:0.00}");
            }
            else if (bigThree.Count > 0 && TryFindMultiConstructCamera(map, bigThree, minDist: 8.5f, maxDist: 19.5f, out _overviewCam))
            {
                _hasOverviewCam = true;
                GD.Print($"[construct-pad-shot] overview camera frames {bigThree.Count} main pads (vdepot+depot+sorter) eye={_overviewCam.Eye:0.00} target={_overviewCam.Target:0.00}");
            }
            else if (_vdepot != null && TryFindSingleConstructCamera(map, _vdepot, minDist: 7.5f, maxDist: 12.5f, out _overviewCam))
            {
                _hasOverviewCam = true;
                _needSeparateSorterShot = _sorter != null;
                GD.Print($"[construct-pad-shot] overview camera fell back to Vehicle Depot eye={_overviewCam.Eye:0.00} target={_overviewCam.Target:0.00}");
            }
            Check(_hasOverviewCam, "failed to find unobstructed downhill overview camera");

            // 2. Close-up shot: try framing Depot + Address Sorter together up close; otherwise Depot close-up + separate Sorter close-up!
            var depotAndSorter = new List<Construct>();
            if (_depot != null) depotAndSorter.Add(_depot);
            if (_sorter != null) depotAndSorter.Add(_sorter);

            if (depotAndSorter.Count == 2 && MaxPairwiseDistance(depotAndSorter) <= 11.5f &&
                TryFindMultiConstructCamera(map, depotAndSorter, minDist: 6.2f, maxDist: 11.5f, out _closeupCam))
            {
                _hasCloseupCam = true;
                GD.Print($"[construct-pad-shot] closeup camera frames Depot + Address Sorter eye={_closeupCam.Eye:0.00} target={_closeupCam.Target:0.00}");
            }
            else
            {
                if (_depot != null && TryFindSingleConstructCamera(map, _depot, minDist: 5.5f, maxDist: 8.5f, out _closeupCam))
                {
                    _hasCloseupCam = true;
                    GD.Print($"[construct-pad-shot] closeup camera frames Depot eye={_closeupCam.Eye:0.00} target={_closeupCam.Target:0.00}");
                }
                if (_sorter != null && TryFindSingleConstructCamera(map, _sorter, minDist: 5.5f, maxDist: 8.5f, out _sorterCam))
                {
                    _hasSorterCam = true;
                    _needSeparateSorterShot = true;
                    GD.Print($"[construct-pad-shot] separate sorter closeup camera eye={_sorterCam.Eye:0.00} target={_sorterCam.Target:0.00}");
                }
            }
            Check(_hasCloseupCam, "failed to find unobstructed downhill closeup camera");

            // 3. Downhill face-on shot of Turret + Inserter from above the turret pad (looking slightly downward
            //    at the rectangular downhill skirt face so both vertical edges enter the slope cleanly).
            var tiList = new List<Construct>();
            if (_turret != null) tiList.Add(_turret);
            if (_inserter != null) tiList.Add(_inserter);
            if (_turret != null)
            {
                var tSpec = ConstructSeating.Compute(map, _turret);
                var tFace = AnalyzeSkirtFace(map, in tSpec);
                var tiSpecs = new (BuildingDef Def, int Tx, int Tz, ConstructSeating.SeatingSpec Spec)[tiList.Count];
                var ignoreTi = new HashSet<Construct>();
                for (int i = 0; i < tiList.Count; i++)
                {
                    tiSpecs[i] = (tiList[i].Def, tiList[i].Tx, tiList[i].Tz, ConstructSeating.Compute(map, tiList[i]));
                    ignoreTi.Add(tiList[i]);
                }
                var othersTi = new List<ConstructBox>();
                for (int i = 0; i < _placedBoxes.Count; i++)
                    if (!ignoreTi.Contains(_placedBoxes[i].Construct)) othersTi.Add(_placedBoxes[i]);

                if (TryFindAxisAlignedFaceCamera(
                        map, tiSpecs, tFace.FaceDx, tFace.FaceDz, othersTi,
                        minDist: 4.5f, maxDist: 7.0f, abovePadMin: 0.80f, abovePadMax: 1.65f, preferAbovePad: 1.15f,
                        targetYOffset: 0.35f, maxTurretFaceAngleCos: 0.90f, out _turretInserterCam) ||
                    TryFindAxisAlignedFaceCamera(
                        map, tiSpecs, tFace.FaceDx, tFace.FaceDz, othersTi,
                        minDist: 4.0f, maxDist: 9.0f, abovePadMin: 0.65f, abovePadMax: 2.40f, preferAbovePad: 1.25f,
                        targetYOffset: 0.35f, maxTurretFaceAngleCos: 0.82f, out _turretInserterCam) ||
                    TryFindMultiConstructCamera(map, tiList, minDist: 4.5f, maxDist: 10.5f, out _turretInserterCam, lowBias: false, abovePadMin: 1.2f, abovePadMax: 3.0f, preferSideFace: true))
                {
                    _hasTurretInserterCam = true;
                    GD.Print($"[construct-pad-shot] turret+inserter camera eye={_turretInserterCam.Eye:0.00} target={_turretInserterCam.Target:0.00}");
                }

                var singleSpec = new[] { tiSpecs[0] };
                if (TryFindAxisAlignedFaceCamera(
                        map, singleSpec, tFace.FaceDx, tFace.FaceDz, othersTi,
                        minDist: 3.4f, maxDist: 5.2f, abovePadMin: 0.95f, abovePadMax: 1.85f, preferAbovePad: 1.30f,
                        targetYOffset: 0.30f, maxTurretFaceAngleCos: 0.96f, out _turretSkirtAboveCam) ||
                    TryFindAxisAlignedFaceCamera(
                        map, singleSpec, tFace.FaceDx, tFace.FaceDz, othersTi,
                        minDist: 3.2f, maxDist: 6.5f, abovePadMin: 0.80f, abovePadMax: 2.40f, preferAbovePad: 1.40f,
                        targetYOffset: 0.30f, maxTurretFaceAngleCos: 0.90f, out _turretSkirtAboveCam))
                {
                    _hasTurretSkirtAboveCam = true;
                    GD.Print($"[construct-pad-shot] turret-skirt-above camera eye={_turretSkirtAboveCam.Eye:0.00} target={_turretSkirtAboveCam.Target:0.00}");
                }
            }
            Check(_hasTurretInserterCam, "failed to find unobstructed downhill face-on above-pad camera for Turret + Inserter");

            if (_hasWallsCam)
                GD.Print($"[construct-pad-shot] walls+gate camera eye={_wallsCam.Eye:0.00} target={_wallsCam.Target:0.00}");
            if (_hasMultiGhostCam)
                GD.Print($"[construct-pad-shot] multi-tile ghost camera eye={_multiGhostCam.Eye:0.00} target={_multiGhostCam.Target:0.00}");
            if (_hasDragGhostCam)
                GD.Print($"[construct-pad-shot] drag-line ghost camera eye={_dragGhostCam.Eye:0.00} target={_dragGhostCam.Target:0.00}");
        }

        private static float MaxPairwiseDistance(IReadOnlyList<Construct> list)
        {
            float maxD = 0f;
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    float dx = list[i].CentreX - list[j].CentreX;
                    float dz = list[i].CentreZ - list[j].CentreZ;
                    float d = MathF.Sqrt(dx * dx + dz * dz);
                    if (d > maxD) maxD = d;
                }
            return maxD;
        }

        private bool TryFindClusterPreviewCamera(
            WorldMap map,
            (BuildingDef Def, int Tx, int Tz, ConstructSeating.SeatingSpec Spec)[] items,
            out CameraShot best)
        {
            return TryFindSpecGroupCamera(map, items, existingBoxes: null, minDist: 9.5f, maxDist: 20.5f, lowBias: false, out best);
        }

        private bool TryFindAxisAlignedFaceCamera(
            WorldMap map,
            (BuildingDef Def, int Tx, int Tz, ConstructSeating.SeatingSpec Spec)[] items,
            int faceDx, int faceDz,
            IReadOnlyList<ConstructBox>? existingBoxes,
            float minDist, float maxDist,
            float abovePadMin, float abovePadMax, float preferAbovePad,
            float targetYOffset, float maxTurretFaceAngleCos,
            out CameraShot best)
        {
            best = default;
            if (items.Length == 0) return false;

            float sumX = 0f, sumZ = 0f, sumPadY = 0f, maxPadY = float.NegativeInfinity;
            var padCenters = new Vector3[items.Length];
            var topCenters = new Vector3[items.Length];
            var itemBounds = new (float MinX, float MaxX, float MinZ, float MaxZ, float MinY, float MaxY)[items.Length];

            for (int i = 0; i < items.Length; i++)
            {
                var it = items[i];
                var s = it.Spec;
                float cx = s.HasSkirt ? s.SkirtCenterX : BuildRules.TileCentre(it.Tx);
                float cz = s.HasSkirt ? s.SkirtCenterZ : BuildRules.TileCentre(it.Tz);
                sumX += cx;
                sumZ += cz;
                sumPadY += s.BaseY;
                if (s.BaseY > maxPadY) maxPadY = s.BaseY;
                padCenters[i] = new Vector3(cx, s.BaseY + 0.16f, cz);
                topCenters[i] = new Vector3(cx, s.BaseY + VisualHeight(it.Def) * 0.85f, cz);
                ConstructSeating.GetPadTileBounds(it.Def, it.Tx, it.Tz, 0, out int x0, out int x1, out int z0, out int z1);
                itemBounds[i] = (
                    x0 * Tile + 0.08f, (x1 + 1) * Tile - 0.08f,
                    z0 * Tile + 0.08f, (z1 + 1) * Tile - 0.08f,
                    s.MinGroundY, s.BaseY + VisualHeight(it.Def));
            }

            float avgX = sumX / items.Length;
            float avgZ = sumZ / items.Length;
            float avgPadY = sumPadY / items.Length;
            float baseAngle = MathF.Atan2(faceDz, faceDx);
            float perpX = -faceDz, perpZ = faceDx;

            float[] angleOffsets = { 0f, 0.08f, -0.08f, 0.15f, -0.15f, 0.22f, -0.22f };
            float[] distFracs = { 0f, 0.2f, 0.4f, 0.6f, 0.8f, 1.0f };
            float[] eyeOffsets =
            {
                abovePadMin,
                abovePadMin + (abovePadMax - abovePadMin) * 0.33f,
                abovePadMin + (abovePadMax - abovePadMin) * 0.67f,
                abovePadMax,
            };

            float bestScore = float.NegativeInfinity;
            var target = new Vector3(avgX, avgPadY + targetYOffset, avgZ);

            for (int di = 0; di < distFracs.Length; di++)
            {
                float dist = minDist + (maxDist - minDist) * distFracs[di];
                for (int ai = 0; ai < angleOffsets.Length; ai++)
                {
                    float angOff = angleOffsets[ai];
                    float a = baseAngle + angOff;
                    float ex = avgX + MathF.Cos(a) * dist;
                    float ez = avgZ + MathF.Sin(a) * dist;

                    // Verify camera looks squarely at the turret's downhill face (not a diagonal corner!).
                    float tdx = ex - padCenters[0].X, tdz = ez - padCenters[0].Z;
                    float tdLen = MathF.Sqrt(tdx * tdx + tdz * tdz);
                    if (tdLen < 1e-3f) continue;
                    float turretFaceCos = (tdx * faceDx + tdz * faceDz) / tdLen;
                    if (turretFaceCos < maxTurretFaceAngleCos) continue;

                    float eyeGround = map.HeightAt(ex, ez);
                    for (int hi = 0; hi < eyeOffsets.Length; hi++)
                    {
                        float ey = MathF.Max(maxPadY + eyeOffsets[hi], eyeGround + 0.78f);
                        var eye = new Vector3(ex, ey, ez);
                        if (!_obstacles.EyeClear(eye, allowWater: false, minAboveGround: 0.72f)) continue;

                        bool allOk = true;
                        float minNdcX = float.PositiveInfinity, maxNdcX = float.NegativeInfinity;
                        float minNdcY = float.PositiveInfinity, maxNdcY = float.NegativeInfinity;
                        float minPropClear = 12f;

                        for (int k = 0; k < items.Length; k++)
                        {
                            var b = itemBounds[k];
                            var s = items[k].Spec;
                            for (int ix = 0; ix < 2 && allOk; ix++)
                            for (int iz = 0; iz < 2 && allOk; iz++)
                            for (int iy = 0; iy < 2 && allOk; iy++)
                            {
                                var corner = new Vector3(ix == 0 ? b.MinX : b.MaxX, iy == 0 ? b.MinY : b.MaxY, iz == 0 ? b.MinZ : b.MaxZ);
                                if (!ProjectPoint(eye, target, corner, out float nx, out float ny, out float depth))
                                {
                                    allOk = false;
                                    break;
                                }
                                if (depth < 2.2f || MathF.Abs(nx) > 0.76f || ny < -0.52f || ny > 0.68f)
                                {
                                    allOk = false;
                                    break;
                                }
                                if ((nx < -0.50f && ny > 0.45f) || (nx > 0.56f && ny > 0.32f))
                                {
                                    allOk = false;
                                    break;
                                }
                                if (nx < minNdcX) minNdcX = nx;
                                if (nx > maxNdcX) maxNdcX = nx;
                                if (ny < minNdcY) minNdcY = ny;
                                if (ny > maxNdcY) maxNdcY = ny;
                            }
                            if (!allOk) break;

                            // Check clear line-of-sight to BOTH vertical side corners & center of the downhill skirt face!
                            float halfAlong = (faceDx != 0 ? s.SkirtSizeX : s.SkirtSizeZ) * 0.5f;
                            float halfAcross = (faceDx != 0 ? s.SkirtSizeZ : s.SkirtSizeX) * 0.48f;
                            float fx = s.SkirtCenterX + faceDx * halfAlong;
                            float fz = s.SkirtCenterZ + faceDz * halfAlong;
                            float lx = fx + perpX * halfAcross, lz = fz + perpZ * halfAcross;
                            float rx = fx - perpX * halfAcross, rz = fz - perpZ * halfAcross;

                            var faceMid = new Vector3(fx, (s.BaseY + map.HeightAt(fx, fz)) * 0.5f, fz);
                            var leftBot = new Vector3(lx, map.HeightAt(lx, lz) + 0.08f, lz);
                            var rightBot = new Vector3(rx, map.HeightAt(rx, rz) + 0.08f, rz);

                            if (!_obstacles.SegmentClearOfObstacles(eye, faceMid, existingBoxes, null, terrainClearance: 0.05f, checkTerrain: true, endT: 0.90f) ||
                                !_obstacles.SegmentClearOfObstacles(eye, leftBot, existingBoxes, null, terrainClearance: 0.04f, checkTerrain: true, endT: 0.90f) ||
                                !_obstacles.SegmentClearOfObstacles(eye, rightBot, existingBoxes, null, terrainClearance: 0.04f, checkTerrain: true, endT: 0.90f) ||
                                !_obstacles.SegmentClearOfObstacles(eye, padCenters[k], existingBoxes, null, terrainClearance: 0.06f, checkTerrain: true, endT: 0.88f) ||
                                !_obstacles.SegmentClearOfObstacles(eye, topCenters[k], existingBoxes, null, terrainClearance: 0.06f, checkTerrain: true, endT: 0.88f))
                            {
                                allOk = false;
                                break;
                            }

                            for (int other = 0; other < items.Length; other++)
                            {
                                if (other == k) continue;
                                var ob = itemBounds[other];
                                if (SegmentHitsBox(eye, faceMid, ob.MinX, ob.MaxX, ob.MinZ, ob.MaxZ, ob.MinY, ob.MaxY) ||
                                    SegmentHitsBox(eye, leftBot, ob.MinX, ob.MaxX, ob.MinZ, ob.MaxZ, ob.MinY, ob.MaxY) ||
                                    SegmentHitsBox(eye, rightBot, ob.MinX, ob.MaxX, ob.MinZ, ob.MaxZ, ob.MinY, ob.MaxY))
                                {
                                    allOk = false;
                                    break;
                                }
                            }
                            if (!allOk) break;

                            float pc = MathF.Min(
                                _obstacles.MinPropDistanceToSegment(eye, padCenters[k]),
                                MathF.Min(_obstacles.MinPropDistanceToSegment(eye, leftBot), _obstacles.MinPropDistanceToSegment(eye, rightBot)));
                            if (pc < minPropClear) minPropClear = pc;
                        }
                        if (!allOk) continue;

                        float spanX = maxNdcX - minNdcX;
                        float spanY = maxNdcY - minNdcY;
                        float fillScore = Math.Min(spanX, 1.15f) * 28f + Math.Min(spanY, 0.95f) * 20f;
                        // Prefer slight 6°-12° off-axis view of the rectangular downhill face so it reads solidly 3D and rectangular!
                        float turretAngle = MathF.Acos(Math.Clamp(turretFaceCos, -1f, 1f));
                        float angleScore = 26f - MathF.Abs(turretAngle - 0.14f) * 75f;
                        float heightScore = -MathF.Abs(ey - (maxPadY + preferAbovePad)) * 14f;
                        float propScore = Math.Min(minPropClear, 6f) * 10f;
                        float score = fillScore + angleScore + heightScore + propScore - dist * 2.4f;

                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = new CameraShot(eye, target, score);
                        }
                    }
                }
            }
            return bestScore > float.NegativeInfinity;
        }

        private bool TryFindSingleConstructCamera(WorldMap map, Construct c, float minDist, float maxDist, out CameraShot best)
        {
            return TryFindMultiConstructCamera(map, new[] { c }, minDist, maxDist, out best, lowBias: true);
        }

        private bool TryFindMultiConstructCamera(
            WorldMap map, IReadOnlyList<Construct> list, float minDist, float maxDist,
            out CameraShot best, bool lowBias = false,
            float abovePadMin = 0f, float abovePadMax = 0f, bool preferSideFace = false)
        {
            var items = new (BuildingDef Def, int Tx, int Tz, ConstructSeating.SeatingSpec Spec)[list.Count];
            var ignore = new HashSet<Construct>();
            for (int i = 0; i < list.Count; i++)
            {
                items[i] = (list[i].Def, list[i].Tx, list[i].Tz, ConstructSeating.Compute(map, list[i]));
                ignore.Add(list[i]);
            }
            var others = new List<ConstructBox>();
            for (int i = 0; i < _placedBoxes.Count; i++)
                if (!ignore.Contains(_placedBoxes[i].Construct)) others.Add(_placedBoxes[i]);

            return TryFindSpecGroupCamera(map, items, others, minDist, maxDist, lowBias, out best, abovePadMin, abovePadMax, preferSideFace);
        }

        private bool TryFindSpecGroupCamera(
            WorldMap map,
            (BuildingDef Def, int Tx, int Tz, ConstructSeating.SeatingSpec Spec)[] items,
            IReadOnlyList<ConstructBox>? existingBoxes,
            float minDist, float maxDist, bool lowBias,
            out CameraShot best,
            float abovePadMin = 0f, float abovePadMax = 0f, bool preferSideFace = false)
        {
            best = default;
            if (items.Length == 0) return false;

            bool abovePad = abovePadMax > 0f;
            float sumX = 0f, sumZ = 0f, sumY = 0f, minGround = float.PositiveInfinity, maxPadY = float.NegativeInfinity;
            float sumDx = 0f, sumDz = 0f, primaryDx = 0.707f, primaryDz = 0.707f;
            var lowCorners = new Vector3[items.Length];
            var padCenters = new Vector3[items.Length];
            var topCenters = new Vector3[items.Length];
            var itemBounds = new (float MinX, float MaxX, float MinZ, float MaxZ, float MinY, float MaxY)[items.Length];

            for (int i = 0; i < items.Length; i++)
            {
                var it = items[i];
                var s = it.Spec;
                float cx = s.HasSkirt ? s.SkirtCenterX : BuildRules.TileCentre(it.Tx);
                float cz = s.HasSkirt ? s.SkirtCenterZ : BuildRules.TileCentre(it.Tz);
                sumX += cx;
                sumZ += cz;
                sumY += s.BaseY + VisualHeight(it.Def) * (abovePad ? 0.18f : 0.35f);
                if (s.MinGroundY < minGround) minGround = s.MinGroundY;
                if (s.BaseY > maxPadY) maxPadY = s.BaseY;

                DownhillVector(map, it.Def, it.Tx, it.Tz, 0, out float ddx, out float ddz);
                if (i == 0) { primaryDx = ddx; primaryDz = ddz; }
                sumDx += ddx;
                sumDz += ddz;

                LowestCornerWorld(map, it.Def, it.Tx, it.Tz, 0, out float lcx, out float lcz, out float lcy);
                lowCorners[i] = new Vector3(lcx, lcy + 0.16f, lcz);
                padCenters[i] = new Vector3(cx, s.BaseY + 0.25f, cz);
                topCenters[i] = new Vector3(cx, s.BaseY + VisualHeight(it.Def) * 0.85f, cz);

                ConstructSeating.GetPadTileBounds(it.Def, it.Tx, it.Tz, 0, out int x0, out int x1, out int z0, out int z1);
                itemBounds[i] = (x0 * Tile + 0.1f, (x1 + 1) * Tile - 0.1f, z0 * Tile + 0.1f, (z1 + 1) * Tile - 0.1f,
                    s.MinGroundY, s.BaseY + VisualHeight(it.Def));
            }

            float avgX = sumX / items.Length;
            float avgZ = sumZ / items.Length;
            float avgY = sumY / items.Length;
            float dLen = MathF.Sqrt(sumDx * sumDx + sumDz * sumDz);
            float baseDx = dLen > 1e-3f ? sumDx / dLen : 0.707f;
            float baseDz = dLen > 1e-3f ? sumDz / dLen : 0.707f;
            float baseAngle = MathF.Atan2(baseDz, baseDx);

            float[] angleOffsets = preferSideFace
                ? new[] { 0.35f, -0.35f, 0.52f, -0.52f, 0.68f, -0.68f, 0.85f, -0.85f, 1.02f, -1.02f, 0.18f, -0.18f }
                : new[] { 0.42f, -0.42f, 0.22f, -0.22f, 0.68f, -0.68f, 0f, 0.92f, -0.92f };
            float[] distFracs = { 0f, 0.2f, 0.4f, 0.6f, 0.8f, 1.0f };
            float[] eyeHeights = abovePad
                ? new[]
                {
                    abovePadMin,
                    abovePadMin + (abovePadMax - abovePadMin) * 0.33f,
                    abovePadMin + (abovePadMax - abovePadMin) * 0.67f,
                    abovePadMax,
                }
                : lowBias
                    ? new[] { 0.85f, 1.15f, 1.50f, 1.90f }
                    : new[] { 1.15f, 1.65f, 2.20f, 2.85f };

            float bestScore = float.NegativeInfinity;

            for (int di = 0; di < distFracs.Length; di++)
            {
                float dist = minDist + (maxDist - minDist) * distFracs[di];
                for (int ai = 0; ai < angleOffsets.Length; ai++)
                {
                    float angOff = angleOffsets[ai];
                    float a = baseAngle + angOff;
                    float ex = avgX + MathF.Cos(a) * dist;
                    float ez = avgZ + MathF.Sin(a) * dist;

                    float sideFaceBonus = 0f;
                    if (preferSideFace)
                    {
                        float ptx = ex - padCenters[0].X, ptz = ez - padCenters[0].Z;
                        float ptLen = MathF.Max(1e-3f, MathF.Sqrt(ptx * ptx + ptz * ptz));
                        float pux = ptx / ptLen, puz = ptz / ptLen;
                        if (pux * primaryDx + puz * primaryDz < 0.45f) continue;
                        float ax = MathF.Abs(pux), az = MathF.Abs(puz);
                        float faceRatio = MathF.Min(ax, az) / MathF.Max(1e-3f, MathF.Max(ax, az));
                        sideFaceBonus = 28f - MathF.Abs(faceRatio - 0.48f) * 56f;
                    }

                    float eyeGround = map.HeightAt(ex, ez);
                    for (int hi = 0; hi < eyeHeights.Length; hi++)
                    {
                        float ey = abovePad
                            ? MathF.Max(maxPadY + eyeHeights[hi], eyeGround + 0.78f)
                            : MathF.Max(minGround + eyeHeights[hi], eyeGround + 0.78f);
                        var eye = new Vector3(ex, ey, ez);
                        if (!_obstacles.EyeClear(eye, allowWater: false, minAboveGround: 0.72f)) continue;

                        var target = new Vector3(avgX, avgY, avgZ);

                        // Verify every item projects inside the HUD-safe viewport AND is unobstructed.
                        bool allOk = true;
                        float minNdcX = float.PositiveInfinity, maxNdcX = float.NegativeInfinity;
                        float minNdcY = float.PositiveInfinity, maxNdcY = float.NegativeInfinity;
                        float minPropClear = 12f;

                        for (int k = 0; k < items.Length; k++)
                        {
                            var b = itemBounds[k];
                            // Project 8 corners of the item's bounding box (including skirt bottom!).
                            for (int ix = 0; ix < 2 && allOk; ix++)
                            for (int iz = 0; iz < 2 && allOk; iz++)
                            for (int iy = 0; iy < 2 && allOk; iy++)
                            {
                                var corner = new Vector3(ix == 0 ? b.MinX : b.MaxX, iy == 0 ? b.MinY : b.MaxY, iz == 0 ? b.MinZ : b.MaxZ);
                                if (!ProjectPoint(eye, target, corner, out float nx, out float ny, out float depth))
                                {
                                    allOk = false;
                                    break;
                                }
                                if (depth < 2.2f || MathF.Abs(nx) > 0.80f || ny < -0.60f || ny > 0.70f)
                                {
                                    allOk = false;
                                    break;
                                }
                                // Keep clear of top-left shift HUD and top-right minimap.
                                if ((nx < -0.50f && ny > 0.45f) || (nx > 0.56f && ny > 0.32f))
                                {
                                    allOk = false;
                                    break;
                                }
                                if (nx < minNdcX) minNdcX = nx;
                                if (nx > maxNdcX) maxNdcX = nx;
                                if (ny < minNdcY) minNdcY = ny;
                                if (ny > maxNdcY) maxNdcY = ny;
                            }
                            if (!allOk) break;

                            // Camera-facing point on construct k's skirt perimeter + left/right flank checks so no tree/bush overlaps edges.
                            float toEyeX = eye.X - padCenters[k].X, toEyeZ = eye.Z - padCenters[k].Z;
                            float toEyeLen = MathF.Max(1e-3f, MathF.Sqrt(toEyeX * toEyeX + toEyeZ * toEyeZ));
                            float dirEyeX = toEyeX / toEyeLen, dirEyeZ = toEyeZ / toEyeLen;
                            float halfW = (b.MaxX - b.MinX) * 0.45f;
                            float faceX = padCenters[k].X + dirEyeX * halfW;
                            float faceZ = padCenters[k].Z + dirEyeZ * halfW;
                            float faceGround = map.HeightAt(faceX, faceZ);
                            var skirtFace = new Vector3(faceX, MathF.Max(faceGround + 0.14f, (items[k].Spec.BaseY + faceGround) * 0.5f), faceZ);
                            float flankX = -dirEyeZ * halfW * 0.85f, flankZ = dirEyeX * halfW * 0.85f;
                            var leftPt = new Vector3(faceX + flankX, items[k].Spec.BaseY + 0.45f, faceZ + flankZ);
                            var rightPt = new Vector3(faceX - flankX, items[k].Spec.BaseY + 0.45f, faceZ - flankZ);

                            // Line-of-sight clearance to camera-facing skirt face, pad center, upper center, and both left/right edges.
                            if (!_obstacles.SegmentClearOfObstacles(eye, skirtFace, existingBoxes, null, terrainClearance: 0.06f, checkTerrain: true, endT: 0.88f) ||
                                !_obstacles.SegmentClearOfObstacles(eye, padCenters[k], existingBoxes, null, terrainClearance: 0.08f, checkTerrain: true, endT: 0.88f) ||
                                !_obstacles.SegmentClearOfObstacles(eye, topCenters[k], existingBoxes, null, terrainClearance: 0.08f, checkTerrain: true, endT: 0.88f) ||
                                !_obstacles.SegmentClearOfObstacles(eye, leftPt, existingBoxes, null, terrainClearance: 0.05f, checkTerrain: true, endT: 0.88f) ||
                                !_obstacles.SegmentClearOfObstacles(eye, rightPt, existingBoxes, null, terrainClearance: 0.05f, checkTerrain: true, endT: 0.88f))
                            {
                                allOk = false;
                                break;
                            }

                            // Ensure no other item in this same group occludes item k's skirt!
                            for (int other = 0; other < items.Length; other++)
                            {
                                if (other == k) continue;
                                var ob = itemBounds[other];
                                if (SegmentHitsBox(eye, skirtFace, ob.MinX, ob.MaxX, ob.MinZ, ob.MaxZ, ob.MinY, ob.MaxY) ||
                                    SegmentHitsBox(eye, padCenters[k], ob.MinX, ob.MaxX, ob.MinZ, ob.MaxZ, ob.MinY, ob.MaxY))
                                {
                                    allOk = false;
                                    break;
                                }
                            }
                            if (!allOk) break;

                            float pc = _obstacles.MinPropDistanceToSegment(eye, padCenters[k]);
                            if (preferSideFace)
                                pc = MathF.Min(pc, MathF.Min(_obstacles.MinPropDistanceToSegment(eye, leftPt), _obstacles.MinPropDistanceToSegment(eye, rightPt)));
                            if (pc < minPropClear) minPropClear = pc;
                        }
                        if (!allOk) continue;

                        // Score: prefer strong 3/4 downhill angle (~0.40 rad), close & well-filled framing, low elevation,
                        // good horizontal silhouette separation between items, and high prop clearance.
                        float minCenterSepX = 1.0f;
                        if (items.Length > 1)
                        {
                            var centerXs = new float[items.Length];
                            for (int k = 0; k < items.Length; k++)
                                ProjectPoint(eye, target, padCenters[k], out centerXs[k], out _, out _);
                            for (int aIdx = 0; aIdx < items.Length; aIdx++)
                                for (int bIdx = aIdx + 1; bIdx < items.Length; bIdx++)
                                {
                                    float sep = MathF.Abs(centerXs[aIdx] - centerXs[bIdx]);
                                    if (sep < minCenterSepX) minCenterSepX = sep;
                                }
                        }
                        float spanX = maxNdcX - minNdcX;
                        float spanY = maxNdcY - minNdcY;
                        float fillScore = Math.Min(spanX, 1.25f) * 28f + Math.Min(spanY, 0.95f) * 18f;
                        float sepScore = Math.Min(minCenterSepX, 0.45f) * 55f;
                        float angleScore = preferSideFace ? sideFaceBonus : 18f - MathF.Abs(MathF.Abs(angOff) - 0.42f) * 22f;
                        float lowScore = abovePad
                            ? -MathF.Abs(ey - (maxPadY + (abovePadMin + abovePadMax) * 0.5f)) * 5.0f
                            : -MathF.Max(0f, ey - (minGround + 1.2f)) * 7.5f;
                        float downhillEyeBonus = (minGround - eyeGround) * 6.0f;
                        float propScore = Math.Min(minPropClear, 5f) * (preferSideFace ? 12.0f : 4.0f);
                        float score = fillScore + sepScore + angleScore + lowScore + downhillEyeBonus + propScore - dist * 1.4f;

                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = new CameraShot(eye, target, score);
                        }
                    }
                }
            }
            return bestScore > float.NegativeInfinity;
        }

        private bool TryFindWallLineCamera(
            WorldMap map, BuildingDef wallDef, int startX, int startZ, int stepX, int stepZ, int length, int rot,
            IReadOnlyList<ConstructBox>? existingBoxes, out CameraShot best, bool isGhost)
        {
            best = default;

            var tileXs = new float[length];
            var tileZs = new float[length];
            var tileSpecs = new ConstructSeating.SeatingSpec[length];
            float sumX = 0f, sumZ = 0f, sumBaseY = 0f, lowY = float.PositiveInfinity;

            for (int k = 0; k < length; k++)
            {
                int x = startX + stepX * k;
                int z = startZ + stepZ * k;
                float wx = BuildRules.TileCentre(x), wz = BuildRules.TileCentre(z);
                var spec = ConstructSeating.Compute(map, wallDef, x, z, rot);
                tileXs[k] = wx;
                tileZs[k] = wz;
                tileSpecs[k] = spec;
                sumX += wx;
                sumZ += wz;
                sumBaseY += spec.BaseY;
                if (spec.MinGroundY < lowY) lowY = spec.MinGroundY;
            }

            float midX = sumX / length;
            float midZ = sumZ / length;
            float midBaseY = sumBaseY / length;
            float hFirst = tileSpecs[0].BaseY;
            float hLast = tileSpecs[length - 1].BaseY;
            float downSign = hLast <= hFirst ? 1f : -1f;
            float alongX = stepX, alongZ = stepZ;

            float[] sides = { 1f, -1f };
            float[] perpDists = isGhost ? new[] { 4.8f, 5.6f, 6.4f, 7.2f } : new[] { 4.5f, 5.2f, 6.0f, 6.8f };
            float[] alongShifts = { 1.4f, 2.2f, 0.6f, 3.0f };
            float[] eyeOffsets = { 0.85f, 1.20f, 1.55f, 2.00f };
            float targetYOffset = isGhost ? 0.30f : 0.48f;

            float bestScore = float.NegativeInfinity;

            foreach (float side in sides)
            {
                float perpX = -alongZ * side;
                float perpZ = alongX * side;
                foreach (float pDist in perpDists)
                {
                    foreach (float aShift in alongShifts)
                    {
                        float ex = midX + perpX * pDist + alongX * downSign * aShift;
                        float ez = midZ + perpZ * pDist + alongZ * downSign * aShift;
                        float eyeGround = map.HeightAt(ex, ez);

                        foreach (float eOff in eyeOffsets)
                        {
                            float ey = MathF.Max(lowY + eOff, eyeGround + 0.72f);
                            var eye = new Vector3(ex, ey, ez);
                            if (!_obstacles.EyeClear(eye, allowWater: false, minAboveGround: 0.68f)) continue;

                            var target = new Vector3(midX, midBaseY + targetYOffset, midZ);
                            bool allOk = true;
                            float minNdcX = float.PositiveInfinity, maxNdcX = float.NegativeInfinity;
                            float minPropClear = 6f;

                            for (int k = 0; k < length; k++)
                            {
                                // Visible ground-contact point on the camera-facing side of wall/gate tile k!
                                float fx = tileXs[k] + perpX * 0.30f;
                                float fz = tileZs[k] + perpZ * 0.30f;
                                float faceGround = map.HeightAt(fx, fz);
                                var tileBase = new Vector3(fx, faceGround + 0.10f, fz);
                                var tileTop = new Vector3(tileXs[k], tileSpecs[k].BaseY + 2.25f, tileZs[k]);

                                if (!ProjectPoint(eye, target, tileBase, out float bnx, out float bny, out float bDepth) ||
                                    !ProjectPoint(eye, target, tileTop, out float tnx, out float tny, out float tDepth))
                                {
                                    allOk = false;
                                    break;
                                }
                                if (bDepth < 2.2f || tDepth < 2.2f ||
                                    MathF.Abs(bnx) > 0.78f || MathF.Abs(tnx) > 0.78f ||
                                    bny < (isGhost ? -0.35f : -0.58f) || tny > 0.72f)
                                {
                                    allOk = false;
                                    break;
                                }
                                if ((tnx < -0.50f && tny > 0.45f) || (tnx > 0.56f && tny > 0.32f))
                                {
                                    allOk = false;
                                    break;
                                }
                                // Strict 3D terrain clearance from eye to EVERY tile's visible ground-contact face so NO foreground grass hump hides the base!
                                if (!_obstacles.SegmentClearOfObstacles(eye, tileBase, existingBoxes, null, terrainClearance: 0.06f, checkTerrain: true, endT: 0.88f) ||
                                    !_obstacles.SegmentClearOfObstacles(eye, tileTop, existingBoxes, null, terrainClearance: 0.08f, checkTerrain: true, endT: 0.90f))
                                {
                                    allOk = false;
                                    break;
                                }
                                minNdcX = MathF.Min(minNdcX, MathF.Min(bnx, tnx));
                                maxNdcX = MathF.Max(maxNdcX, MathF.Max(bnx, tnx));
                                float pc = _obstacles.MinPropDistanceToSegment(eye, tileBase);
                                if (pc < minPropClear) minPropClear = pc;
                            }
                            if (!allOk) continue;

                            float spanX = maxNdcX - minNdcX;
                            float lowerSideBonus = (midBaseY - eyeGround) * 14f;
                            float lowBonus = -MathF.Max(0f, ey - (lowY + 1.0f)) * 9f;
                            float closeBonus = -pDist * 4.5f;
                            float spanBonus = Math.Min(spanX, 1.35f) * 24f;
                            float propBonus = Math.Min(minPropClear, 5f) * 3.5f;
                            float score = lowerSideBonus + lowBonus + closeBonus + spanBonus + propBonus;

                            if (score > bestScore)
                            {
                                bestScore = score;
                                best = new CameraShot(eye, target, score);
                            }
                        }
                    }
                }
            }
            return bestScore > float.NegativeInfinity;
        }

        private bool TryFindMultiGhostCamera(
            WorldMap map, BuildingDef def, int tx, int tz, in ConstructSeating.SeatingSpec spec,
            out CameraShot best)
        {
            best = default;

            LowestCornerWorld(map, def, tx, tz, 0, out float lcx, out float lcz, out float lcy);
            // Direction from footprint center toward the lowest downhill corner (maximizes both visible skirt faces!).
            float dirX = lcx - spec.SkirtCenterX;
            float dirZ = lcz - spec.SkirtCenterZ;
            float dLen = MathF.Sqrt(dirX * dirX + dirZ * dirZ);
            if (dLen < 1e-3f) DownhillVector(map, def, tx, tz, 0, out dirX, out dirZ);
            else { dirX /= dLen; dirZ /= dLen; }
            float baseAngle = MathF.Atan2(dirZ, dirX);

            ConstructSeating.GetPadTileBounds(def, tx, tz, 0, out int x0, out int x1, out int z0, out int z1);
            float bMinX = x0 * Tile, bMaxX = (x1 + 1) * Tile;
            float bMinZ = z0 * Tile, bMaxZ = (z1 + 1) * Tile;
            float bMinY = spec.MinGroundY;
            float bMaxY = spec.BaseY + VisualHeight(def);

            var lowCornerPt = new Vector3(lcx, lcy + 0.08f, lcz);
            var skirtMidPt = new Vector3(spec.SkirtCenterX + dirX * 1.4f, (spec.BaseY + lcy) * 0.5f, spec.SkirtCenterZ + dirZ * 1.4f);
            var padCenterPt = new Vector3(spec.SkirtCenterX, spec.BaseY + 0.3f, spec.SkirtCenterZ);

            float[] angleOffsets = { 0f, 0.22f, -0.22f, 0.42f, -0.42f };
            float[] dists = { 5.8f, 6.5f, 7.2f, 7.9f };
            float[] eyeHeights = { 0.85f, 1.15f, 1.45f };
            // Aim target slightly BELOW the pad so the ghost + its foundation skirt sit cleanly ABOVE the "[check] Build Depot ..." prompt!
            float[] targetYOffsets = { -0.45f, -0.25f, -0.65f, 0.0f };

            float bestScore = float.NegativeInfinity;

            foreach (float dist in dists)
            {
                foreach (float angOff in angleOffsets)
                {
                    float a = baseAngle + angOff;
                    float ex = spec.SkirtCenterX + MathF.Cos(a) * dist;
                    float ez = spec.SkirtCenterZ + MathF.Sin(a) * dist;
                    float eyeGround = map.HeightAt(ex, ez);

                    foreach (float eh in eyeHeights)
                    {
                        float ey = MathF.Max(spec.MinGroundY + eh, eyeGround + 0.72f);
                        var eye = new Vector3(ex, ey, ez);
                        if (!_obstacles.EyeClear(eye, allowWater: false, minAboveGround: 0.68f)) continue;

                        // Check clearance to lowest corner, skirt face, pad center, AND both left/right corners so no bush/tree overlaps the ghost!
                        float sideX = -MathF.Sin(a) * 1.85f, sideZ = MathF.Cos(a) * 1.85f;
                        var leftEdge = new Vector3(spec.SkirtCenterX + sideX, spec.BaseY + 0.15f, spec.SkirtCenterZ + sideZ);
                        var rightEdge = new Vector3(spec.SkirtCenterX - sideX, spec.BaseY + 0.15f, spec.SkirtCenterZ - sideZ);
                        if (!_obstacles.SegmentClearOfObstacles(eye, lowCornerPt, _placedBoxes, null, terrainClearance: 0.08f, checkTerrain: true, endT: 0.90f) ||
                            !_obstacles.SegmentClearOfObstacles(eye, skirtMidPt, _placedBoxes, null, terrainClearance: 0.08f, checkTerrain: true, endT: 0.90f) ||
                            !_obstacles.SegmentClearOfObstacles(eye, padCenterPt, _placedBoxes, null, terrainClearance: 0.08f, checkTerrain: true, endT: 0.90f) ||
                            !_obstacles.SegmentClearOfObstacles(eye, leftEdge, _placedBoxes, null, terrainClearance: 0.05f, checkTerrain: true, endT: 0.88f) ||
                            !_obstacles.SegmentClearOfObstacles(eye, rightEdge, _placedBoxes, null, terrainClearance: 0.05f, checkTerrain: true, endT: 0.88f))
                            continue;

                        foreach (float tyOff in targetYOffsets)
                        {
                            var target = new Vector3(spec.SkirtCenterX, spec.BaseY + tyOff, spec.SkirtCenterZ);

                            // Check full bounding box projects cleanly inside frame, AND lowest skirt corner sits ABOVE the build prompt band!
                            if (!ProjectPoint(eye, target, lowCornerPt, out float lnx, out float lny, out float lDepth)) continue;
                            if (lDepth < 2.2f || MathF.Abs(lnx) > 0.55f) continue;

                            bool boxOk = true;
                            float minNy = float.PositiveInfinity, maxNy = float.NegativeInfinity;
                            for (int ix = 0; ix < 2 && boxOk; ix++)
                            for (int iz = 0; iz < 2 && boxOk; iz++)
                            for (int iy = 0; iy < 2 && boxOk; iy++)
                            {
                                var corner = new Vector3(ix == 0 ? bMinX : bMaxX, iy == 0 ? bMinY : bMaxY, iz == 0 ? bMinZ : bMaxZ);
                                if (!ProjectPoint(eye, target, corner, out float nx, out float ny, out float d) ||
                                    d < 2.0f || MathF.Abs(nx) > 0.72f || ny < -0.45f || ny > 0.78f)
                                {
                                    boxOk = false;
                                    break;
                                }
                                if (ny < minNy) minNy = ny;
                                if (ny > maxNy) maxNy = ny;
                            }
                            if (!boxOk) continue;

                            // Strongly prefer keeping the skirt bottom above the prompt (lny >= 0.02f) so the prompt text never covers the skirt!
                            float promptClearBonus = lny >= 0.02f ? 32f : (lny >= -0.05f ? 10f : -25f);
                            float downhillBonus = (spec.MinGroundY - eyeGround) * 14f;
                            float lowBonus = -MathF.Max(0f, ey - (spec.MinGroundY + 1.0f)) * 10f;
                            float angleBonus = 16f - MathF.Abs(angOff) * 20f;
                            float propBonus = Math.Min(_obstacles.MinPropDistanceToSegment(eye, padCenterPt), 5f) * 3.5f;
                            float score = promptClearBonus + downhillBonus + lowBonus + angleBonus + propBonus - dist * 2.2f;

                            if (score > bestScore)
                            {
                                bestScore = score;
                                best = new CameraShot(eye, target, score);
                            }
                        }
                    }
                }
            }
            return bestScore > float.NegativeInfinity;
        }

        // -----------------------------------------------------------------------------------------
        // Geometry helpers
        // -----------------------------------------------------------------------------------------

        private static float VisualHeight(BuildingDef def) => def.Behaviour switch
        {
            BuildingBehaviour.VehicleDepot => 3.75f,
            BuildingBehaviour.Container when def.Width > 1 => 2.25f,
            BuildingBehaviour.Sorter => 1.95f,
            BuildingBehaviour.Turret => 2.05f,
            BuildingBehaviour.Inserter => 1.35f,
            BuildingBehaviour.Gate => 2.55f,
            _ => MathF.Max(def.Height, 1.8f),
        };

        private static bool ProjectPoint(Vector3 eye, Vector3 target, Vector3 point, out float ndcX, out float ndcY, out float depth)
        {
            var fwd = target - eye;
            float fLen = fwd.Length();
            if (fLen < 1e-4f) { ndcX = ndcY = depth = 0f; return false; }
            fwd /= fLen;
            var right = fwd.Cross(Vector3.Up);
            float rLen = right.Length();
            if (rLen < 1e-4f) { ndcX = ndcY = depth = 0f; return false; }
            right /= rLen;
            var up = right.Cross(fwd);

            var v = point - eye;
            depth = v.Dot(fwd);
            if (depth <= 0.1f) { ndcX = ndcY = 0f; return false; }

            float tanHalfV = MathF.Tan(Mathf.DegToRad(CameraFovDeg * 0.5f));
            float tanHalfH = tanHalfV * ViewportAspect;
            ndcX = v.Dot(right) / (depth * tanHalfH);
            ndcY = v.Dot(up) / (depth * tanHalfV);
            return true;
        }

        private static bool SegmentHitsBox(
            Vector3 from, Vector3 to, float minX, float maxX, float minZ, float maxZ, float minY, float maxY)
        {
            const int steps = 18;
            for (int i = 1; i < steps; i++)
            {
                float t = i / (float)steps;
                float x = from.X + (to.X - from.X) * t;
                float y = from.Y + (to.Y - from.Y) * t;
                float z = from.Z + (to.Z - from.Z) * t;
                if (x >= minX && x <= maxX && z >= minZ && z <= maxZ && y >= minY && y <= maxY)
                    return true;
            }
            return false;
        }

        private static void LowestCornerWorld(
            WorldMap map, BuildingDef def, int tx, int tz, int rotation,
            out float wx, out float wz, out float wy)
        {
            ConstructSeating.GetPadTileBounds(def, tx, tz, rotation, out int minX, out int maxX, out int minZ, out int maxZ);
            int bestCm = int.MaxValue;
            int bestCx = minX, bestCz = minZ;
            int[] xs = { minX, maxX + 1 };
            int[] zs = { minZ, maxZ + 1 };
            foreach (int cz in zs)
            {
                foreach (int cx in xs)
                {
                    int h = map.CornerHeightCm(cx, cz);
                    if (h < bestCm)
                    {
                        bestCm = h;
                        bestCx = cx;
                        bestCz = cz;
                    }
                }
            }
            wx = bestCx * Tile;
            wz = bestCz * Tile;
            wy = bestCm / 100f;
        }

        private static int FacingFromVector(float dx, float dz)
        {
            // Dir(0) = +X, Dir(1) = +Z, Dir(2) = -X, Dir(3) = -Z
            if (MathF.Abs(dx) >= MathF.Abs(dz)) return dx >= 0f ? 0 : 2;
            return dz >= 0f ? 1 : 3;
        }

        private static void DownhillVector(WorldMap map, BuildingDef def, int tx, int tz, int rotation, out float dx, out float dz)
        {
            ConstructSeating.GetPadTileBounds(def, tx, tz, rotation, out int minX, out int maxX, out int minZ, out int maxZ);
            int midX = (minX + maxX + 1) / 2;
            int midZ = (minZ + maxZ + 1) / 2;
            float gx = map.CornerHeightCm(maxX + 1, midZ) - map.CornerHeightCm(minX, midZ);
            float gz = map.CornerHeightCm(midX, maxZ + 1) - map.CornerHeightCm(midX, minZ);
            float len = MathF.Sqrt(gx * gx + gz * gz);
            if (len < 1e-3f) { dx = 0.707f; dz = 0.707f; return; }
            dx = -gx / len;
            dz = -gz / len;
        }
    }
}
