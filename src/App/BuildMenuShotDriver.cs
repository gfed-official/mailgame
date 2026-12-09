using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.Presentation;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// Triggered by <c>--build-menu-shot</c> (with <c>--shots=DIR</c>): joins Test Street with
    /// Unlimited/debug off, grants <c>bp_truck</c> and starter materials so Ready, Missing
    /// materials, and Needs blueprint cards all appear in the catalog, enters Build mode, opens
    /// the Build catalog, waits for the 3D thumbnails to finish rendering, saves
    /// <c>build-catalog.png</c>, then picks the Vehicle Depot card through the card pick path,
    /// aims at open ground near spawn so the 3×3 green ghost shows, saves <c>build-ghost.png</c>,
    /// and exits with "SHOTS OK".
    /// </summary>
    public partial class BuildMenuShotDriver : Node
    {
        private enum Step
        {
            Setup,
            WaitSync,
            OpenCatalog,
            WaitThumbnails,
            SaveCatalog,
            PickDepot,
            WaitGhost,
            SaveGhost,
            Place,
            WaitPlaced,
            SavePlaced,
            Done,
        }

        private const int MaxStepFrames = 3600;

        public string? ShotDir;
        /// <summary>Two-client runs (<c>--wait-players=2</c>): hold each screenshot until this many players are in, so a guest sees the same screen.</summary>
        public int WaitPlayers = 1;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private readonly HudBounds _hudBounds = new HudBounds();
        private Step _step = Step.Setup;
        private int _frames, _thumbSettled;
        private int _siteTx, _siteTz;
        private float _standX, _standZ;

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
            string path = $"{ShotDir}/{name}.png";
            Harness.SaveFrame(this, path);
            GD.Print($"[build-menu-shot] saved {path}");
        }

        private bool FindVehicleDepotSite(ClientWorld world, BuildingDef depotDef, out int bestTx, out int bestTz, out float standX, out float standZ)
        {
            var map = world.Map;
            var po = map.PostOffice;
            float buildRange = world.Content.Balance.GetFloat("buildRange");
            float playerRadius = world.Content.Balance.GetFloat("playerRadius");
            float best = float.MaxValue;
            bestTx = bestTz = 0;
            standX = standZ = 0f;

            for (int tz = 1; tz < map.Rows - depotDef.Length; tz++)
            {
                for (int tx = 2; tx < map.Cols - depotDef.Width; tx++)
                {
                    if (BuildRules.CheckPlacement(map, world.Constructs, depotDef, tx, tz, 0) != OpResult.Ok) continue;
                    // Stand slightly northwest of the 3×3 footprint so aiming at (tx, tz) frames the whole canopy.
                    float sx = BuildRules.TileCentre(tx) - 4.2f;
                    float sz = BuildRules.TileCentre(tz) - 1.5f;
                    int stx = (int)MathF.Floor(sx / SimConstants.TileSize);
                    int stz = (int)MathF.Floor(sz / SimConstants.TileSize);
                    if (!map.InBounds(stx, stz) || map.IsNavBlocked(stx, stz) || map.IsWater(stx, stz)) continue;
                    if (!BuildRules.InRange(tx, tz, sx, sz, buildRange)) continue;
                    bool touches = false;
                    for (int i = 0; i < depotDef.TileCount && !touches; i++)
                    {
                        var (fx, fz) = Construct.TileOf(tx, tz, 0, i % depotDef.Length, i / depotDef.Length);
                        if (BuildRules.Touches(fx, fz, sx, sz, playerRadius + 0.25f)) touches = true;
                    }
                    if (touches) continue;

                    float dx = sx - po.SpawnPadX, dz = sz - po.SpawnPadZ;
                    float d = dx * dx + dz * dz;
                    if (d >= best) continue;
                    best = d;
                    bestTx = tx;
                    bestTz = tz;
                    standX = sx;
                    standZ = sz;
                }
            }
            return best < float.MaxValue;
        }

        private void GiveMaterial(string itemId, int count)
        {
            var server = _session.Server!.World;
            var player = server.GetPlayer(_session.Client.World!.LocalId)!;
            var item = server.Content.Item(itemId);
            int left = count;
            while (left > 0)
            {
                int chunk = Math.Min(left, item.MaxStack);
                var stack = ItemStack.OfItem(item, chunk);
                bool ok = server.Give(player.Inventory, stack)
                    || (player.HasBackpack && server.Give(player.Backpack, stack))
                    || server.Give(player.Hotbar, stack);
                Check(ok, $"could not give {chunk} {item.Name}");
                left -= chunk;
            }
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
            var hud = _screen.Hud;
            var build = _session.Build;
            var catalog = _screen.BuildCatalog;
            hud.Refresh();

            if (++_frames > MaxStepFrames)
            {
                _failures.Add($"step {_step} timed out (catalog visible={catalog.Visible}, thumbsPending={catalog.ThumbnailsPending}, rendered={catalog.RenderedThumbnails}, ghost={build.Ghost.Aim} {build.Ghost.State})");
                _step = Step.Done;
                Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                return;
            }

            switch (_step)
            {
                case Step.Setup:
                {
                    if (_frames < 4) return;
                    if (_session.Server != null && _session.Server.PlayerCount < WaitPlayers)
                    {
                        if (_frames % 60 == 0) GD.Print($"[build-menu-shot] waiting for {WaitPlayers} players: {_session.Server.PlayerCount} in");
                        return;
                    }
                    if (WaitPlayers > 1) GD.Print($"[build-menu-shot] {_session.Server?.PlayerCount} players in");
                    Check(!world.Unlimited, "expected Unlimited/debug off for build-menu-shot");
                    var depot = world.Content.Recipes.Single(r => r.Id == "recipe_vehicle_depot");
                    Check(FindVehicleDepotSite(world, depot.Building, out _siteTx, out _siteTz, out _standX, out _standZ),
                        "could not find open 3×3 site near spawn for Vehicle Depot");
                    player.Move.X = _standX;
                    player.Move.Z = _standZ;
                    // Grant Motor Pool blueprint and materials so Ready (Vehicle Depot, Depot, Wooden Wall, Alarm Post),
                    // Missing materials (Chest, Pier, Gate), and Needs blueprint (Sorter, Stone Wall, Turret, etc.) all show.
                    server.Grant(world.Content.ShopItem("bp_truck"), player.Id);
                    GiveMaterial("plank", 8);
                    GiveMaterial("stone", 5);
                    GiveMaterial("iron_ingot", 3);
                    GiveMaterial("log", 2);
                    Advance(Step.WaitSync);
                    return;
                }

                case Step.WaitSync:
                {
                    bool synced = world.ShopOwned.Contains(world.Content.ShopItem("bp_truck"))
                        && world.BuildHave(world.Content.Item("plank")) >= 8
                        && world.BuildHave(world.Content.Item("stone")) >= 5
                        && world.BuildHave(world.Content.Item("iron_ingot")) >= 3
                        && MathF.Abs(world.Local.X - _standX) < 0.5f
                        && MathF.Abs(world.Local.Z - _standZ) < 0.5f;
                    if (!synced) return;
                    ViewRay.Aim(world.Local, BuildRules.TileCentre(_siteTx), 0f, BuildRules.TileCentre(_siteTz),
                        out client.Input.YawRadians, out client.Input.PitchRadians);
                    Advance(Step.OpenCatalog);
                    return;
                }

                case Step.OpenCatalog:
                {
                    Check(build.Toggle() && build.Active, $"could not enter Build mode ({build.Refused})");
                    _screen.OpenBuildCatalog();
                    Check(catalog.Visible, "Build catalog did not open");
                    Check(catalog.CardCount == world.Content.Recipes.Count,
                        $"catalog listed {catalog.CardCount} cards, expected {world.Content.Recipes.Count}");
                    Check(catalog.HasRecipe("recipe_vehicle_depot"), "catalog is missing recipe_vehicle_depot");
                    Advance(Step.WaitThumbnails);
                    return;
                }

                case Step.WaitThumbnails:
                {
                    if (catalog.ThumbnailsPending)
                    {
                        _thumbSettled = 0;
                        return;
                    }
                    if (++_thumbSettled < 3 || _frames < 4) return;
                    if (BuildThumbnails.CanRender3D())
                        Check(catalog.RenderedThumbnails >= world.Content.Buildings.Count,
                            $"only {catalog.RenderedThumbnails} of {world.Content.Buildings.Count} 3D thumbnails rendered");
                    Check(FontCheck.MissingGlyphs(catalog).Length == 0, $"missing catalog glyphs: {FontCheck.MissingGlyphs(catalog)}");
                    Check(FontCheck.MissingGlyphs(hud).Length == 0, $"missing HUD glyphs: {FontCheck.MissingGlyphs(hud)}");
                    if (hud.GetParent() is Node uiLayer) _hudBounds.Check(uiLayer, _failures);
                    SaveShot("build-catalog");
                    Advance(Step.SaveCatalog);
                    return;
                }

                case Step.SaveCatalog:
                    if (_frames < 2) return;
                    Advance(Step.PickDepot);
                    return;

                case Step.PickDepot:
                {
                    Check(catalog.PickByRecipeId("recipe_vehicle_depot"), "failed to pick recipe_vehicle_depot card");
                    Check(!catalog.Visible, "catalog stayed visible after picking card");
                    Check(build.Active && build.Recipe?.Id == "recipe_vehicle_depot",
                        $"after picking Vehicle Depot: active={build.Active}, recipe={build.Recipe?.Id}");
                    Advance(Step.WaitGhost);
                    return;
                }

                case Step.WaitGhost:
                {
                    if (world.BuildHave(world.Content.Item("plank")) < 8) return;
                    ViewRay.Aim(world.Local, BuildRules.TileCentre(_siteTx), 0f, BuildRules.TileCentre(_siteTz),
                        out client.Input.YawRadians, out client.Input.PitchRadians);
                    build.Update(1.0 / 30.0, false, false);
                    hud.Refresh();
                    _screen.Constructs.Refresh();
                    var g = build.Ghost;
                    if (_frames < 6 || g.Aim != BuildAim.Place || g.Tx != _siteTx || g.Tz != _siteTz || g.State != OpResult.Ok
                        || !_screen.Constructs.GhostShown || !_screen.Constructs.GhostGreen)
                        return;
                    Check(hud.PromptText.StartsWith("Build Vehicle Depot", StringComparison.Ordinal),
                        $"unexpected ghost prompt \"{hud.PromptText}\"");
                    Check(hud.BuildCatalogHintText == HudText.BuildCatalogBarHint,
                        $"unexpected bar hint \"{hud.BuildCatalogHintText}\"");
                    Check(FontCheck.MissingGlyphs(hud).Length == 0, $"missing HUD glyphs: {FontCheck.MissingGlyphs(hud)}");
                    if (hud.GetParent() is Node uiLayer) _hudBounds.Check(uiLayer, _failures);
                    SaveShot("build-ghost");
                    Advance(Step.SaveGhost);
                    return;
                }

                case Step.SaveGhost:
                    if (_frames < 2) return;
                    Advance(Step.Place);
                    return;

                case Step.Place:
                {
                    build.Update(1.0 / 30.0, true, false);
                    Advance(Step.WaitPlaced);
                    return;
                }

                case Step.WaitPlaced:
                {
                    var here = world.Constructs.At(_siteTx, _siteTz);
                    var there = server.Constructs.At(_siteTx, _siteTz);
                    if (_frames < 4 || here == null || there == null) return;
                    Check(here.Def.Id == "vehicle_depot" && there.Def.Id == "vehicle_depot",
                        $"placed at ({_siteTx}, {_siteTz}): client {here.Def.Id}, server {there.Def.Id}");
                    Check(build.Recipe?.Id == "recipe_vehicle_depot", $"selected recipe after placing is {build.Recipe?.Id}");
                    // Leave Build mode so the ghost goes and the built Vehicle Depot itself is in the shot.
                    build.Leave();
                    build.Update(1.0 / 30.0, false, false);
                    _screen.Constructs.Refresh();
                    hud.Refresh();
                    if (_session.Server != null && _session.Server.PlayerCount < WaitPlayers) return;
                    GD.Print($"[build-menu-shot] PLACED: Vehicle Depot at ({_siteTx}, {_siteTz}) picked from the catalog: client and server both have it ({_session.Server?.PlayerCount} players in)");
                    SaveShot("build-placed");
                    Advance(Step.SavePlaced);
                    return;
                }

                case Step.SavePlaced:
                    if (_frames < 45) return;
                    GD.Print($"[build-menu-shot] cards={catalog.CardCount}, renderedThumbs={catalog.RenderedThumbnails}, prompt=\"{hud.PromptText}\"");
                    _step = Step.Done;
                    Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: 0.15);
                    return;
            }
        }
    }
}
