using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// Flag-gated two-client check that the build count limits are gone (Evan 2026-12-09: "remove build limits
    /// (trucks per player etc)"). Old caps: one vehicle of each kind per carrier (shop bikes/trucks, built boats),
    /// one Vehicle Depot per two carriers rounded up.
    /// Host (<c>--nolimits-shot --shift=2 --playtest-wallet=N --wait-players=2 --shots=DIR</c>):
    /// waits for both players in the Lobby, starts Prep, grants <c>bp_truck</c>, buys 3 Mail Trucks at the counter
    /// through the real shop request, builds 2 Vehicle Depots through the real build request (with materials given),
    /// frames the vehicles, saves <c>host-vehicles.png</c>, then the depots, saves <c>host-depots.png</c>, and checks
    /// the guest's counts too.
    /// Guest (<c>--nolimits-guest</c>): saves <c>guest-vehicles.png</c> / <c>guest-depots.png</c> on the host's signals.
    /// </summary>
    public partial class NoLimitsShotDriver : Node
    {
        private enum Step
        {
            WaitPlayers, StartRun, Setup, MoveToShop, BuyTrucks, WaitTrucks, BuildDepots, WaitDepots,
            FrameVehicles, ShotVehicles, WaitGuestVehicles, FrameDepots, ShotDepots, WaitGuestDepots, Done,
        }

        public string? ShotDir;
        public int WaitPlayers = 1;
        public bool Guest;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private Step _step = Step.WaitPlayers;
        private int _frames, _settled, _buys;
        private bool _runStarted;
        private readonly List<(int Tx, int Tz)> _depotSites = new List<(int, int)>();

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            _session.FixedTicksPerFrame = 3;
            if (!string.IsNullOrWhiteSpace(ShotDir))
            {
                DirAccess.MakeDirRecursiveAbsolute(ShotDir);
                if (!Guest)
                    foreach (var n in new[] { "host-vehicles-shot", "guest-vehicles-done", "host-depots-shot", "guest-depots-done" })
                        try { if (File.Exists(Sig(n))) File.Delete(Sig(n)); } catch (IOException) { }
            }
        }

        private string Sig(string n) => Path.Combine(string.IsNullOrWhiteSpace(ShotDir) ? "/tmp" : ShotDir, n);
        private void Check(bool ok, string f) { if (!ok) _failures.Add(f); }
        private void Advance(Step s) { _step = s; _frames = 0; _settled = 0; }

        private void SaveShot(string name)
        {
            if (string.IsNullOrWhiteSpace(ShotDir)) return;
            string path = Path.Combine(ShotDir, name + ".png");
            Harness.SaveFrame(this, path);
            GD.Print($"[nolimits] saved {path}");
        }

        private static int CountTrucks(IEnumerable<PerformativeMail.Sim.Vehicles.Vehicle> vs) => vs.Count(v => v.Def.Id == "mail_truck");
        private static int CountDepots(IEnumerable<Construct> cs) => cs.Count(c => c.Def.IsVehicleDepot);

        public override void _Process(double delta)
        {
            if (_step == Step.Done) return;
            if (Guest) GuestProcess(); else HostProcess();
        }

        private void GuestProcess()
        {
            var world = _session.Client.World;
            if (world == null || !world.HasLocal) return;
            if (++_frames > 60 * 400)
            {
                _failures.Add($"guest timed out at {_step}");
                _step = Step.Done;
                Harness.Finish(this, _failures, ok: "GUEST OK", fail: "GUEST FAIL: ");
                return;
            }
            switch (_step)
            {
                case Step.WaitPlayers:
                    if (!File.Exists(Sig("host-vehicles-shot"))) return;
                    if (++_settled < 10) return;
                    int trucks = world.Vehicles.Values.Count(v => v.Def.Id == "mail_truck");
                    Check(trucks >= 3, $"guest sees {trucks} trucks, expected 3+");
                    GD.Print($"[nolimits] guest sees {trucks} trucks, {world.Vehicles.Count} vehicles");
                    SaveShot("guest-vehicles");
                    File.WriteAllText(Sig("guest-vehicles-done"), "ok");
                    Advance(Step.WaitGuestVehicles);
                    return;
                case Step.WaitGuestVehicles:
                    if (!File.Exists(Sig("host-depots-shot"))) return;
                    if (++_settled < 10) return;
                    int depots = world.Constructs.All.Count(c => c.Def.IsVehicleDepot);
                    Check(depots >= 2, $"guest sees {depots} depots, expected 2+");
                    GD.Print($"[nolimits] guest sees {depots} Vehicle Depots");
                    SaveShot("guest-depots");
                    File.WriteAllText(Sig("guest-depots-done"), "ok");
                    _step = Step.Done;
                    Harness.Finish(this, _failures, ok: "GUEST OK", fail: "GUEST FAIL: ", delaySeconds: 0.5);
                    return;
            }
        }

        private void FindDepotSites(ClientWorld world, BuildingDef def, float sx, float sz, float range)
        {
            var map = world.Map;
            var found = new List<(float D, int Tx, int Tz)>();
            for (int tz = 1; tz < map.Rows - def.Length; tz++)
                for (int tx = 1; tx < map.Cols - def.Width; tx++)
                {
                    bool placeable = false;
                    for (int rot = 0; rot < Math.Max(1, def.Rotations) && !placeable; rot++)
                        placeable = BuildRules.CheckPlacement(map, world.Constructs, def, tx, tz, rot) == OpResult.Ok;
                    if (!placeable) continue;
                    float cx = BuildRules.TileCentre(tx), cz = BuildRules.TileCentre(tz);
                    float dd = MathF.Sqrt((cx - sx) * (cx - sx) + (cz - sz) * (cz - sz));
                    if (dd > range - 1f) continue;
                    bool touches = false;
                    for (int i = 0; i < def.TileCount && !touches; i++)
                    {
                        var (fx, fz) = Construct.TileOf(tx, tz, 0, i % def.Length, i / def.Length);
                        if (BuildRules.Touches(fx, fz, sx, sz, 2.5f)) touches = true;
                    }
                    if (touches) continue;
                    float d = (cx - sx) * (cx - sx) + (cz - sz) * (cz - sz);
                    found.Add((d, tx, tz));
                }
            found.Sort((a, b) => a.D.CompareTo(b.D));
            foreach (var f in found)
            {
                // Keep sites apart so the 3x3 footprints never overlap.
                if (_depotSites.Any(s => Math.Abs(s.Tx - f.Tx) < 4 && Math.Abs(s.Tz - f.Tz) < 4)) continue;
                _depotSites.Add((f.Tx, f.Tz));
                if (_depotSites.Count == 2) break;
            }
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
                bool ok = server.Give(player.Inventory, stack) || (player.HasBackpack && server.Give(player.Backpack, stack)) || server.Give(player.Hotbar, stack);
                Check(ok, $"could not give {chunk} {item.Name}");
                left -= chunk;
            }
        }

        private void HostProcess()
        {
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal) return;
            var hostPlayer = server.GetPlayer(world.LocalId);
            if (hostPlayer == null) return;

            if (server.Run.Phase == RunPhase.Prep && server.Run.PhaseEndTick < server.Tick + 30 * 120)
                server.Run.PhaseEndTick = server.Tick + 30 * 300;

            if (++_frames > 60 * 400)
            {
                _failures.Add($"host timed out at {_step} (phase={server.Run.Phase}, trucks={CountTrucks(server.Vehicles)}, depots={CountDepots(server.Constructs.All)})");
                _step = Step.Done;
                Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                return;
            }

            var po = server.Map.PostOffice;
            float shopX = po.HasShop ? po.ShopX : po.SpawnPadX, shopZ = po.HasShop ? po.ShopZ : po.SpawnPadZ;

            switch (_step)
            {
                case Step.WaitPlayers:
                    if (_session.Server!.PlayerCount < WaitPlayers || world.Players.Count < WaitPlayers) return;
                    Check(!world.Unlimited, "nolimits-shot expects Unlimited/debug off");
                    GD.Print($"[nolimits] {world.Players.Count} players connected on {world.Map.Id}");
                    Advance(Step.StartRun);
                    return;

                case Step.StartRun:
                    if (server.Run.Phase == RunPhase.Lobby && !_runStarted && client.PendingRequestCount == 0)
                    {
                        if (client.PressGo() != 0) _runStarted = true;
                        return;
                    }
                    if (server.Run.Phase != RunPhase.Prep || world.Global.Phase != RunPhase.Prep) return;
                    Advance(Step.Setup);
                    return;

                case Step.Setup:
                {
                    server.Grant(server.Content.ShopItem("bp_truck"), hostPlayer.Id);
                    if (server.Economy.Wallet < 6000) server.Economy.AddLoot(6000 - server.Economy.Wallet);
                    hostPlayer.Move.X = shopX + 1.5f;
                    hostPlayer.Move.Z = shopZ;
                    Advance(Step.MoveToShop);
                    return;
                }

                case Step.MoveToShop:
                    if (client.PendingRequestCount > 0 || !server.OwnsBlueprint("bp_truck")) return;
                    if (MathF.Abs(world.Local.X - (shopX + 1.5f)) > 0.5f) return;
                    var truckCard = world.Content.ShopItem("mail_truck");
                    Check(world.ShopState(truckCard) == OpResult.Ok, $"truck card state {world.ShopState(truckCard)} \"{HudText.ShopNote(world, truckCard)}\"");
                    GD.Print($"[nolimits] truck card note: \"{HudText.ShopNote(world, truckCard)}\", shift {server.Run.Shift}, wallet {server.Economy.Wallet}");
                    Advance(Step.BuyTrucks);
                    return;

                case Step.BuyTrucks:
                {
                    if (client.PendingRequestCount > 0) return;
                    int have = CountTrucks(server.Vehicles);
                    if (have >= 3) { Advance(Step.WaitTrucks); return; }
                    var card = server.Content.ShopItem("mail_truck");
                    client.Send(SimRequest.Buy(0, card.Index));
                    _buys++;
                    if (_buys > 8) { Check(false, $"bought only {have} trucks after {_buys} tries"); Advance(Step.WaitTrucks); }
                    return;
                }

                case Step.WaitTrucks:
                {
                    if (client.PendingRequestCount > 0) return;
                    int trucks = CountTrucks(server.Vehicles), clientTrucks = world.Vehicles.Values.Count(v => v.Def.Id == "mail_truck");
                    if (clientTrucks < trucks) return;
                    Check(trucks >= 3, $"server has {trucks} trucks");
                    GD.Print($"[nolimits] trucks bought: server {trucks}, host client {clientTrucks}; vehicles total {server.Vehicles.Count}; players {_session.Server!.PlayerCount}");
                    foreach (var v in server.Vehicles) GD.Print($"[nolimits]   vehicle {v.Def.Id} at ({v.X:0.0},{v.Z:0.0})");
                    GiveMaterial("plank", 16);
                    GiveMaterial("stone", 10);
                    GiveMaterial("iron_ingot", 6);
                    Advance(Step.BuildDepots);
                    return;
                }

                case Step.BuildDepots:
                {
                    if (client.PendingRequestCount > 0) return;
                    var depotDef = server.Content.Buildings.Single(b => b.Id == "vehicle_depot");
                    if (_depotSites.Count == 0)
                    {
                        FindDepotSites(world, depotDef, hostPlayer.Move.X, hostPlayer.Move.Z, server.Content.Balance.GetFloat("buildRange"));
                        Check(_depotSites.Count == 2, $"found {_depotSites.Count} depot sites");
                    }
                    int have = CountDepots(server.Constructs.All);
                    if (have >= 2 || have >= _depotSites.Count) { Advance(Step.WaitDepots); return; }
                    if (_frames < 20 && _depotSites.Count > 0)
                    {
                        // Stand between the two sites so both are in build range.
                        float mx = _depotSites.Average(t => BuildRules.TileCentre(t.Tx)), mz = _depotSites.Average(t => BuildRules.TileCentre(t.Tz)) + 4.5f;
                        hostPlayer.Move.X = mx;
                        hostPlayer.Move.Z = mz;
                        return;
                    }
                    var (tx, tz) = _depotSites[have];
                    client.Send(SimRequest.PlaceConstruct(0, depotDef.Index, tx, tz, 0));
                    return;
                }

                case Step.WaitDepots:
                {
                    if (client.PendingRequestCount > 0 && _frames < 60) return;
                    int depots = CountDepots(server.Constructs.All), clientDepots = CountDepots(world.Constructs.All);
                    Check(depots >= 2, $"server has {depots} Vehicle Depots");
                    Check(clientDepots >= 2, $"host client has {clientDepots} Vehicle Depots");
                    GD.Print($"[nolimits] depots built: server {depots}, host client {clientDepots}; sites {string.Join(" ", _depotSites)}");
                    Advance(Step.FrameVehicles);
                    return;
                }

                case Step.FrameVehicles:
                {
                    // Stand back from the counter and look at the parked vehicles from above.
                    var vs = server.Vehicles.ToList();
                    float cx = vs.Count > 0 ? vs.Average(v => v.X) : shopX, cz = vs.Count > 0 ? vs.Average(v => v.Z) : shopZ;
                    float standX = cx, standZ = cz - 11f;
                    hostPlayer.Move.X = standX;
                    hostPlayer.Move.Z = standZ;
                    float yaw = MathF.Atan2(-(cx - standX), -(cz - standZ));
                    client.Input.YawRadians = yaw;
                    client.Input.PitchRadians = -0.35f;
                    if (_frames < 30) return;
                    int trucks = CountTrucks(server.Vehicles);
                    GD.Print(string.Format(CultureInfo.InvariantCulture, "[nolimits] host framed vehicles: {0} trucks, {1} vehicles; players {2}", trucks, server.Vehicles.Count, _session.Server!.PlayerCount));
                    Advance(Step.ShotVehicles);
                    return;
                }

                case Step.ShotVehicles:
                    if (_frames < 5) return;
                    SaveShot("host-vehicles");
                    File.WriteAllText(Sig("host-vehicles-shot"), "ok");
                    Advance(Step.WaitGuestVehicles);
                    return;

                case Step.WaitGuestVehicles:
                    if (WaitPlayers > 1 && !File.Exists(Sig("guest-vehicles-done"))) return;
                    Advance(Step.FrameDepots);
                    return;

                case Step.FrameDepots:
                {
                    var deps = server.Constructs.All.Where(c => c.Def.IsVehicleDepot).ToList();
                    float cx = deps.Count > 0 ? deps.Average(c => c.CentreX) : shopX, cz = deps.Count > 0 ? deps.Average(c => c.CentreZ) : shopZ;
                    float standX = cx, standZ = cz + 11f;
                    hostPlayer.Move.X = standX;
                    hostPlayer.Move.Z = standZ;
                    client.Input.YawRadians = MathF.Atan2(-(cx - standX), -(cz - standZ));
                    client.Input.PitchRadians = -0.65f;
                    if (_frames < 30) return;
                    Advance(Step.ShotDepots);
                    return;
                }

                case Step.ShotDepots:
                    if (_frames < 5) return;
                    SaveShot("host-depots");
                    File.WriteAllText(Sig("host-depots-shot"), "ok");
                    Advance(Step.WaitGuestDepots);
                    return;

                case Step.WaitGuestDepots:
                    if (WaitPlayers > 1 && !File.Exists(Sig("guest-depots-done"))) return;
                    _step = Step.Done;
                    Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ", delaySeconds: 0.5);
                    return;
            }
        }
    }
}
