using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.App
{
    /// <summary>
    /// Flag-gated two-client check for the parcel value cut (parcels pay about a third; the quota is lowered to match).
    /// Host (<c>--parcel-shot [--port=N --wait-players=2] --shots=DIR</c>): waits for the players in the Lobby, starts
    /// the run, goes to Shift 1 Delivery, stands the host at its seat's mailbox and gives it a Small, a Medium and a
    /// Large Package addressed there (priced as content/mail/kinds.json says). Delivers them one by one through the
    /// client's own Deliver request, checks each <see cref="DeliveredEvent.Paid"/> equals the kind's baseValue and the
    /// shift earnings / HUD quota line follow, saves <c>host-before.png</c>, <c>host-small-paid.png</c>,
    /// <c>host-all-paid.png</c>, and signals the guest.
    /// Guest (<c>--parcel-guest --join=127.0.0.1:N</c>): checks its replicated Shift 1 quota and earnings match and
    /// saves <c>guest-view.png</c>.
    /// </summary>
    public partial class ParcelValueShotDriver : Node
    {
        private enum Step { WaitPlayers, StartRun, ToDelivery, Place, Before, DeliverSmall, WaitSmall, DeliverMedium, WaitMedium, DeliverLarge, WaitLarge, Signal, WaitGuest, Done }

        private const int MaxStepFrames = 1800;
        private const int MaxWaitFrames = 60 * 180;
        private static readonly string[] Kinds = { "small", "medium", "large" };

        public string? ShotDir;
        public int WaitPlayers = 1;
        public bool Guest;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private readonly Dictionary<string, int> _paid = new Dictionary<string, int>();
        private Step _step = Step.WaitPlayers;
        private int _frames;
        private int _settled;
        private bool _runStarted;
        private bool _deliveryAsked;
        private int _earningsBefore;
        private int _guestStage;
        private readonly Dictionary<string, PerformativeMail.Sim.Inventory.GridContainer> _where = new Dictionary<string, PerformativeMail.Sim.Inventory.GridContainer>();

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            session.Client.EventReceived += ev =>
            {
                if (ev is DeliveredEvent d)
                {
                    string kind = session.Content.MailKinds[d.Kind].Id;
                    _paid[kind] = d.Paid;
                    GD.Print($"[parcel] {(Guest ? "guest" : "host")} sees delivered {kind}: paid {d.Paid} g (baseValue {BaseValue(kind)})");
                }
            };
            if (!string.IsNullOrWhiteSpace(ShotDir))
            {
                DirAccess.MakeDirRecursiveAbsolute(ShotDir);
                if (!Guest) { TryDelete(Signal("host-ready")); TryDelete(Signal("guest-done")); }
            }
        }

        private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } }
        private string Signal(string name) => Path.Combine(string.IsNullOrWhiteSpace(ShotDir) ? "/tmp" : ShotDir, name);
        private void Check(bool ok, string failure) { if (!ok) _failures.Add(failure); }

        private void SaveShot(string name)
        {
            if (string.IsNullOrWhiteSpace(ShotDir)) return;
            string path = Path.Combine(ShotDir, name + ".png");
            Harness.SaveFrame(this, path);
            GD.Print($"[parcel] saved {path}");
        }

        private void Go(Step next)
        {
            GD.Print($"[parcel] {(Guest ? "guest" : "host")} step {_step} -> {next} (frame {Engine.GetFramesDrawn()}, t {Time.GetTicksMsec() / 1000.0:0.0}s)");
            _step = next; _frames = 0; _settled = 0;
        }

        public override void _Process(double delta)
        {
            if (_step == Step.Done) return;
            if (Guest) GuestProcess(); else HostProcess();
        }

        private int ExpectedQuota(int players) => ShiftSchedule.Quota(_session.Content.Balance, 1, players);
        private int BaseValue(string kind) => _session.Content.MailKind(kind).BaseValue;

        // ---------------------------------------------------------------- guest

        private void GuestProcess()
        {
            var world = _session.Client.World;
            if (world == null || !world.HasLocal) return;
            _screen.Hud.Refresh();
            if (++_frames > MaxWaitFrames)
            {
                _failures.Add($"guest timed out (stage {_guestStage}, phase {world.Global.Phase})");
                _step = Step.Done;
                Harness.Finish(this, _failures, ok: "GUEST OK", fail: "GUEST FAIL: ");
                return;
            }
            if (_guestStage == 0)
            {
                if (!File.Exists(Signal("host-ready"))) return;
                _guestStage = 1;
                _frames = 0;
                return;
            }
            if (++_settled < 10) return;
            int players = world.Players.Count;
            int expected = ExpectedQuota(Math.Max(1, players));
            int paidSum = Kinds.Sum(BaseValue);
            Check(world.Global.Phase == RunPhase.Delivery, $"guest phase {world.Global.Phase}, expected Delivery");
            Check(world.Global.Quota == expected, $"guest quota {world.Global.Quota}, expected {expected} for {players} players");
            Check(world.Global.ShiftEarnings == paidSum, $"guest shift earnings {world.Global.ShiftEarnings}, expected {paidSum}");
            string quotaText = _screen.Hud.QuotaText;
            Check(quotaText.Contains(expected.ToString(CultureInfo.InvariantCulture)), $"guest HUD quota \"{quotaText}\" lacks {expected}");
            GD.Print($"[parcel] guest players={players} quota={world.Global.Quota} (expected {expected}) earnings={world.Global.ShiftEarnings} (expected {paidSum}) hud=\"{quotaText}\"");
            SaveShot("guest-view");
            File.WriteAllText(Signal("guest-done"), "ok");
            _step = Step.Done;
            Harness.Finish(this, _failures, ok: "GUEST OK", fail: "GUEST FAIL: ");
        }

        // ---------------------------------------------------------------- host

        private void HostProcess()
        {
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal) return;
            _screen.Hud.Refresh();

            if (server.Run.Phase == RunPhase.Delivery && server.Run.PhaseEndTick < server.Tick + 30 * 60)
                server.Run.PhaseEndTick = server.Tick + 30 * 300;

            int limit = _step is Step.WaitPlayers or Step.WaitGuest ? MaxWaitFrames : MaxStepFrames;
            if (++_frames > limit)
            {
                _failures.Add($"host timed out at {_step} (phase {server.Run.Phase}/{world.Global.Phase}, players {_session.Server!.PlayerCount})");
                _step = Step.Done;
                Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                return;
            }

            var host = server.GetPlayer(world.LocalId);
            if (host == null) return;
            switch (_step)
            {
                case Step.WaitPlayers:
                    if (_session.Server!.PlayerCount < WaitPlayers) return;
                    GD.Print($"[parcel] {_session.Server!.PlayerCount} players connected on {server.Map.Id}");
                    Go(Step.StartRun);
                    return;

                case Step.StartRun:
                    if (server.Run.Phase == RunPhase.Lobby && !_runStarted && client.PendingRequestCount == 0)
                    {
                        if (client.PressGo() != 0) _runStarted = true;
                        return;
                    }
                    if (server.Run.Phase == RunPhase.Prep || server.Run.Phase == RunPhase.Delivery) Go(Step.ToDelivery);
                    return;

                case Step.ToDelivery:
                    if (server.Run.Phase == RunPhase.Prep && !_deliveryAsked && client.PendingRequestCount == 0)
                    {
                        if (client.PressGo() != 0) _deliveryAsked = true;
                        return;
                    }
                    if (server.Run.Phase != RunPhase.Delivery || world.Global.Phase != RunPhase.Delivery) return;
                    Go(Step.Place);
                    return;

                case Step.Place:
                {
                    var dest = PlaytestSpot.Mailbox(server.Map, host.Slot);
                    PlaytestSpot.Stand(server.Map, dest, 0.4f, out float x, out float z);
                    host.Move.X = x;
                    host.Move.Z = z;
                    float yaw = MathF.Atan2(-(dest.MailboxX - x), -(dest.MailboxZ - z));
                    client.Input.YawRadians = yaw;
                    client.Input.PitchRadians = -0.1f;
                    uint id = 970000;
                    foreach (string k in Kinds)
                    {
                        var kind = server.Content.MailKind(k);
                        var item = new MailItem
                        {
                            Id = id++,
                            Kind = kind.Index,
                            Address = dest.MailAddress,
                            Value = (ushort)kind.BaseValue,
                            SpawnShift = 1,
                            DeadlineShift = (byte)(1 + kind.DeadlineOffsetShifts),
                        };
                        if (server.Give(host.Hotbar, ItemStack.OfMail(item))) _where[k] = host.Hotbar;
                        else if (server.Give(host.Inventory, ItemStack.OfMail(item))) _where[k] = host.Inventory;
                        else _failures.Add($"could not give the host a {k}");
                    }
                    string where = string.Join(", ", Kinds.Select(k => $"{k} in {(_where.TryGetValue(k, out var c) ? c.Def.Id : "nowhere")}"));
                    GD.Print($"[parcel] host at mailbox {dest.Label}; content baseValue small={BaseValue("small")} medium={BaseValue("medium")} large={BaseValue("large")}; {where}");
                    Go(Step.Before);
                    return;
                }

                case Step.Before:
                {
                    if (++_settled < 6) return;
                    int players = _session.Server!.PlayerCount;
                    int expected = ExpectedQuota(players);
                    Check(server.Run.Quota == expected, $"server quota {server.Run.Quota}, expected {expected}");
                    Check(world.Global.Quota == expected, $"client quota {world.Global.Quota}, expected {expected}");
                    _earningsBefore = server.Economy.ShiftEarnings;
                    GD.Print($"[parcel] before: players={players} quota={server.Run.Quota} (2p table {ExpectedQuota(2)}) earnings={_earningsBefore} hud=\"{_screen.Hud.QuotaText}\"");
                    SaveShot("host-before");
                    Go(Step.DeliverSmall);
                    return;
                }

                case Step.DeliverSmall:
                    SendDeliver(host, "small");
                    Go(Step.WaitSmall);
                    return;
                case Step.WaitSmall:
                    if (!_paid.ContainsKey("small")) return;
                    if (++_settled < 6) return;
                    CheckPaid("small");
                    SaveShot("host-small-paid");
                    Go(Step.DeliverMedium);
                    return;
                case Step.DeliverMedium:
                    SendDeliver(host, "medium");
                    Go(Step.WaitMedium);
                    return;
                case Step.WaitMedium:
                    if (!_paid.ContainsKey("medium")) return;
                    if (++_settled < 6) return;
                    CheckPaid("medium");
                    Go(Step.DeliverLarge);
                    return;
                case Step.DeliverLarge:
                    SendDeliver(host, "large");
                    Go(Step.WaitLarge);
                    return;
                case Step.WaitLarge:
                {
                    if (!_paid.ContainsKey("large")) return;
                    if (++_settled < 8) return;
                    CheckPaid("large");
                    int players = _session.Server!.PlayerCount;
                    int expected = ExpectedQuota(players);
                    int paidSum = Kinds.Sum(BaseValue);
                    Check(server.Economy.ShiftEarnings - _earningsBefore == paidSum,
                        $"shift earnings rose by {server.Economy.ShiftEarnings - _earningsBefore}, expected {paidSum}");
                    Check(world.Global.ShiftEarnings == server.Economy.ShiftEarnings, "client earnings differ from server");
                    string quotaText = _screen.Hud.QuotaText;
                    Check(quotaText.Contains(expected.ToString(CultureInfo.InvariantCulture)), $"host HUD quota \"{quotaText}\" lacks {expected}");
                    GD.Print($"[parcel] after: players={players} quota={server.Run.Quota} earnings={server.Economy.ShiftEarnings} (rose {server.Economy.ShiftEarnings - _earningsBefore}, expected {paidSum}) hud=\"{quotaText}\"");
                    SaveShot("host-all-paid");
                    Go(Step.Signal);
                    return;
                }

                case Step.Signal:
                    if (_frames < 4) return;
                    File.WriteAllText(Signal("host-ready"), "ok");
                    Go(WaitPlayers > 1 ? Step.WaitGuest : Step.Done);
                    if (_step == Step.Done) Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                    return;

                case Step.WaitGuest:
                    if (!File.Exists(Signal("guest-done"))) return;
                    _step = Step.Done;
                    Harness.Finish(this, _failures, ok: "SHOTS OK", fail: "SHOTS FAIL: ");
                    return;
            }
        }

        private void SendDeliver(Player host, string kindId)
        {
            var server = _session.Server!.World;
            int kindIndex = server.Content.MailKind(kindId).Index;
            var dest = PlaytestSpot.Mailbox(server.Map, host.Slot);
            if (!_where.TryGetValue(kindId, out var container)) { _failures.Add($"no container recorded for {kindId}"); return; }
            foreach (var e in container.Entries)
            {
                if (e.Stack.Kind != StackKind.Mail || e.Stack.DefIndex != kindIndex) continue;
                uint req = _session.Client.Deliver(container.Id, e.EntryId, dest.Id);
                GD.Print($"[parcel] host delivers {kindId} (request {req}) to {dest.Label}");
                return;
            }
            _failures.Add($"host has no {kindId} in the hotbar to deliver");
        }

        private void CheckPaid(string kind)
        {
            int paid = _paid[kind];
            Check(paid == BaseValue(kind), $"{kind} paid {paid}, expected baseValue {BaseValue(kind)}");
        }
    }
}
