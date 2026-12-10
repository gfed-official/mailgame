using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.App
{
    /// <summary>
    /// Flag-gated two-client check of a truck's pay (v0.2.0 report: "the mail truck does not give money for deliveries").
    /// Host (<c>--truckpay-shot --wait-players=2 --shots=DIR</c>, test_street): in Prep a loaded Mail Truck stands on Larch Lane
    /// between 3 and 4 Larch Lane and the host mounts it through the real request path; <c>truck-before.png</c> shows the wallet
    /// (the mailboxes are shut in Prep). The shift's Delivery is let begin; with no driver hired the truck hands its mail out
    /// to both boxes and the wallet climbs by what the host's client saw paid: <c>truck-after.png</c>.
    /// Guest (<c>--truckpay-guest --join=127.0.0.1:N --shots=DIR</c>): stands at the truck's side and saves
    /// <c>guest-truck-before.png</c> and <c>guest-truck-after.png</c> the same way, checking it saw the host paid.
    /// </summary>
    public partial class TruckPayShotDriver : Node
    {
        private const int MaxFrames = 60 * 240;
        private const float TruckX = 38f, TruckZ = 28f;
        private const int Letters3 = 4, Letters4 = 3;

        public string? ShotDir;
        public int WaitPlayers = 2;
        public bool Guest;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private int _frames, _settled, _step;
        private bool _runStarted, _mountAsked;
        private int _walletBefore;
        private EntityId _truckId;

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            if (!string.IsNullOrWhiteSpace(ShotDir))
            {
                DirAccess.MakeDirRecursiveAbsolute(ShotDir);
                if (!Guest) foreach (string n in new[] { "host-before", "guest-before", "host-after", "guest-after", "host-done" }) TryDelete(Sig(n));
            }
        }

        private static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch (IOException) { } }
        private string Sig(string n) => Path.Combine(string.IsNullOrWhiteSpace(ShotDir) ? "/tmp" : ShotDir, n);
        private void Signal(string n) => File.WriteAllText(Sig(n), "ok");
        private bool Has(string n) => File.Exists(Sig(n));
        private void Check(bool ok, string failure) { if (!ok) _failures.Add(failure); }

        private void Shot(string name)
        {
            if (string.IsNullOrWhiteSpace(ShotDir)) return;
            string path = Path.Combine(ShotDir, name + ".png");
            Harness.SaveFrame(this, path);
            GD.Print($"[truckpay] saved {path}");
        }

        private void Next(int step) { _step = step; _frames = 0; _settled = 0; }

        public override void _Process(double delta)
        {
            if (_step < 0) return;
            if (++_frames > MaxFrames)
            {
                _failures.Add($"{(Guest ? "guest" : "host")} timed out at step {_step}");
                _step = -1;
                Harness.Finish(this, _failures, ok: Guest ? "GUEST OK" : "SHOTS OK", fail: Guest ? "GUEST FAIL: " : "SHOTS FAIL: ");
                return;
            }
            if (Guest) GuestStep(); else HostStep();
        }

        private void Finish(string ok)
        {
            _step = -1;
            Harness.Finish(this, _failures, ok: ok, fail: Guest ? "GUEST FAIL: " : "SHOTS FAIL: ", delaySeconds: 0.5);
        }

        private void HostStep()
        {
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal) return;
            var host = server.GetPlayer(world.LocalId);
            if (host == null) return;
            _screen.Hud.Refresh();
            if (server.Run.Phase == RunPhase.Prep && server.Run.PhaseEndTick < server.Tick + 30 * 120 && _step < 5)
                server.Run.PhaseEndTick = server.Tick + 30 * 300;

            switch (_step)
            {
                case 0:
                    if (_session.Server!.PlayerCount < WaitPlayers || world.Players.Count < WaitPlayers) return;
                    Next(1);
                    return;
                case 1:
                    if (server.Run.Phase == RunPhase.Lobby && !_runStarted && client.PendingRequestCount == 0)
                    {
                        if (client.PressGo() != 0) _runStarted = true;
                        return;
                    }
                    if (server.Run.Phase != RunPhase.Prep || world.Global.Phase != RunPhase.Prep) return;
                    {
                        var def = server.Content.Vehicle("mail_truck");
                        var truck = server.AddVehicleAt(def, TruckX, TruckZ, 0f, host.Id);
                        _truckId = truck.Id;
                        var letter = server.Content.MailKind("letter");
                        uint id = 0xBB000001u;
                        foreach (var (label, n) in new[] { ("3 Larch Lane", Letters3), ("4 Larch Lane", Letters4) })
                        {
                            var dest = server.Map.Destinations.First(d => d.Label == label);
                            for (int i = 0; i < n; i++)
                                Check(server.Give(truck.Cargo, ItemStack.OfMail(new MailItem
                                {
                                    Id = id++, Kind = letter.Index, Address = dest.Address, Value = (ushort)letter.BaseValue,
                                    SpawnShift = (byte)server.Run.Shift, DeadlineShift = (byte)server.Run.Shift,
                                })), "the truck could not be loaded");
                        }
                        host.Move.X = TruckX + 1.2f; host.Move.Z = TruckZ;
                        foreach (var p in server.Players)
                            if (p.Id != host.Id) { p.Move.X = TruckX - 7f; p.Move.Z = TruckZ + 0.5f; }
                    }
                    client.Input.YawRadians = MathF.PI * 0.5f;
                    Next(2);
                    return;
                case 2:
                    if (++_settled < 15) return;
                    if (!_mountAsked)
                    {
                        _mountAsked = client.Mount(_truckId) != 0;
                        return;
                    }
                    if (!world.Local.Riding || !host.Move.Riding || client.PendingRequestCount > 0) return;
                    Next(3);
                    return;
                case 3:
                    client.Input.YawRadians = MathF.Atan2(-world.Local.HeadX, -world.Local.HeadZ);
                    client.Input.PitchRadians = -0.12f;
                    if (++_settled < 30) return;
                    _walletBefore = world.Global.Wallet;
                    Check(Letters3 + Letters4 == server.Vehicles.First(v => v.Id == _truckId).Cargo.Entries.Sum(e => e.Stack.Mail.Count), "truck not loaded with 7");
                    GD.Print($"[truckpay] host before: wallet {_walletBefore} g, deliveries {server.Economy.ShiftDeliveries}, phase {world.Global.Phase}");
                    Shot("truck-before");
                    Next(4);
                    return;
                case 4:
                    if (_frames < 6) return;
                    Signal("host-before");
                    if (WaitPlayers > 1 && !Has("guest-before")) return;
                    server.Run.PhaseEndTick = server.Tick + 1;
                    Next(5);
                    return;
                case 5:
                    client.Input.YawRadians = MathF.Atan2(-world.Local.HeadX, -world.Local.HeadZ);
                    client.Input.PitchRadians = -0.12f;
                    if (server.Run.Phase != RunPhase.Delivery) return;
                    if (server.Economy.ShiftDeliveries < Letters3 + Letters4) return;
                    if (world.Global.Wallet <= _walletBefore) return;
                    if (++_settled < 20) return;
                    {
                        int paid = world.Global.Wallet - _walletBefore;
                        Check(paid > 0, "the host's wallet did not climb");
                        Check(paid == server.Economy.Wallet - _walletBefore, "the host's wallet differs from the server's");
                        Check(host.ShiftDeliveries == Letters3 + Letters4, $"host credited {host.ShiftDeliveries} deliveries, expected {Letters3 + Letters4}");
                        Check(host.Earned == paid, $"host earned {host.Earned}, wallet climbed {paid}");
                        Check(server.Economy.ShiftMisdeliveries == 0, "a misdelivery");
                        GD.Print($"[truckpay] host after: wallet {world.Global.Wallet} g (+{paid}), deliveries {server.Economy.ShiftDeliveries}, host earned {host.Earned}");
                        Shot("truck-after");
                    }
                    Next(6);
                    return;
                case 6:
                    if (_frames < 6) return;
                    Signal("host-after");
                    if (WaitPlayers > 1 && !Has("guest-after")) return;
                    Finish("SHOTS OK");
                    return;
            }
        }

        private void GuestStep()
        {
            var client = _session.Client;
            var world = client.World;
            if (world == null || !world.HasLocal) return;
            _screen.Hud.Refresh();
            switch (_step)
            {
                case 0:
                    if (!Has("host-before") || world.Global.Phase != RunPhase.Prep) return;
                    client.Input.YawRadians = -MathF.PI * 0.5f;
                    client.Input.PitchRadians = -0.05f;
                    Next(1);
                    return;
                case 1:
                    if (!world.Vehicles.Values.Any(v => v.Def.Id == "mail_truck" && v.Ridden)) return;
                    if (++_settled < 40) return;
                    _walletBefore = world.Global.Wallet;
                    GD.Print($"[truckpay] guest before: wallet {_walletBefore} g");
                    Shot("guest-truck-before");
                    Next(2);
                    return;
                case 2:
                    if (_frames < 6) return;
                    Signal("guest-before");
                    Next(3);
                    return;
                case 3:
                    if (world.Global.Phase != RunPhase.Delivery || world.Global.Wallet <= _walletBefore || !Has("host-after")) return;
                    if (++_settled < 10) return;
                    Check(world.Global.Wallet > _walletBefore, "guest wallet did not climb");
                    GD.Print($"[truckpay] guest after: wallet {world.Global.Wallet} g (+{world.Global.Wallet - _walletBefore})");
                    Shot("guest-truck-after");
                    Next(4);
                    return;
                case 4:
                    if (_frames < 6) return;
                    Signal("guest-after");
                    Finish("GUEST OK");
                    return;
            }
        }
    }
}
