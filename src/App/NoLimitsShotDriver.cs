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
        private int _depotTries;
        private int _depotIndex;
        /// <summary>Depot tile, then the tile the builder stands on (the Vehicle Depot tests' spots).</summary>
        private static readonly (int Tx, int Tz, int StandTx, int StandTz)[] DepotSites = { (14, 21, 15, 24), (6, 20, 10, 21) };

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
            var client = _session.Client;
            var world = client.World;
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
                    var trucksHere = world.Vehicles.Values.Where(v => v.Def.Id == "mail_truck").ToList();
                    if (trucksHere.Count > 0)
                    {
                        float tx = trucksHere.Average(v => v.X), tz = trucksHere.Average(v => v.Z);
                        client.Input.YawRadians = MathF.Atan2(-(tx - world.Local.X), -(tz - world.Local.Z));
                        client.Input.PitchRadians = -0.3f;
                    }
                    if (_settled < 20) return;
                    int trucks = trucksHere.Count;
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
                    int have = CountDepots(server.Constructs.All);
                    if (have >= DepotSites.Length) { Advance(Step.WaitDepots); return; }
                    if (have != _depotIndex) { _depotIndex = have; _depotTries = 0; }
                    var (tx, tz, stx, stz) = DepotSites[have];
                    if (_depotTries == 0)
                    {
                        // Stand where the Vehicle Depot tests stand for each site.
                        hostPlayer.Move.X = BuildRules.TileCentre(stx);
                        hostPlayer.Move.Z = BuildRules.TileCentre(stz);
                        _depotTries = 1;
                        return;
                    }
                    if (_depotTries < 20) { _depotTries++; return; }
                    if (_depotTries > 20 + 30 * 4)
                    {
                        Check(false, $"depot {have + 1} at ({tx},{tz}) not built: placeState {world.PlaceState(depotDef.Recipe, tx, tz, 0)}");
                        Advance(Step.WaitDepots);
                        return;
                    }
                    _depotTries++;
                    if (_depotTries % 30 != 0) return;
                    GD.Print($"[nolimits] placing depot {have + 1} at ({tx},{tz}) from ({hostPlayer.Move.X:0.0},{hostPlayer.Move.Z:0.0}); placeState {world.PlaceState(depotDef.Recipe, tx, tz, 0)}");
                    client.Send(SimRequest.PlaceConstruct(0, depotDef.Index, tx, tz, 0));
                    return;
                }

                case Step.WaitDepots:
                {
                    if (client.PendingRequestCount > 0 && _frames < 60) return;
                    int depots = CountDepots(server.Constructs.All), clientDepots = CountDepots(world.Constructs.All);
                    Check(depots >= 2, $"server has {depots} Vehicle Depots");
                    Check(clientDepots >= 2, $"host client has {clientDepots} Vehicle Depots");
                    GD.Print($"[nolimits] depots built: server {depots}, host client {clientDepots}; ");
                    Advance(Step.FrameVehicles);
                    return;
                }

                case Step.FrameVehicles:
                {
                    // Stand back from the counter and look at the parked vehicles from above.
                    var vs = server.Vehicles.ToList();
                    float cx = vs.Count > 0 ? vs.Average(v => v.X) : shopX, cz = vs.Count > 0 ? vs.Average(v => v.Z) : shopZ;
                    float standX = cx + 1.5f, standZ = cz + 9f;
                    hostPlayer.Move.X = standX;
                    hostPlayer.Move.Z = standZ;
                                        foreach (var p in server.Players)
                        if (p.Id != hostPlayer.Id) { p.Move.X = cx - 3f; p.Move.Z = cz + 9f; }
                    float yaw = MathF.Atan2(-(cx - standX), -(cz - standZ));
                    client.Input.YawRadians = yaw;
                    client.Input.PitchRadians = -0.35f;
                    if (_frames < 30) return;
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
                    foreach (var p in server.Players)
                        if (p.Id != hostPlayer.Id) { p.Move.X = standX + 3f; p.Move.Z = standZ; }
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
