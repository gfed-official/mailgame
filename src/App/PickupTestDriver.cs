using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.App
{
    /// <summary>
    /// <c>--pickup-test</c> (the listening host, with <c>--seed=3 --port=N [--shots=DIR]</c>) and
    /// <c>--pickup-observer</c> (a second process, <c>--join=127.0.0.1:N</c>): the in-game check of the
    /// sorter's house filter and of taking mail off a belt. The host builds an Address Sorter and its
    /// belts through the client's own requests, picks a house in the House picker, feeds the sorter two
    /// houses' mail and checks where it went; then jams a mailbox with wrong mail, taps interact to take
    /// it off (the same <see cref="InteractionController"/> the player uses), and holds interact to push.
    /// The observer logs every change of the belts and the sorter it sees as a guest. Each ends with
    /// "PICKUP OK" or "PICKUP FAIL: ...".
    /// </summary>
    public partial class PickupTestDriver : Node
    {
        private enum Step
        {
            WaitPlayers, WaitPrep, Equip, PlaceSorter, PlaceBelts, OpenPanel, OpenPicker, ChooseHouse, PanelShot, Feed, SortWait,
            JamBuild, GoDelivery, Jam, JamWait, Stand, Prompt, Tap, TapWait, Hold, HoldWait, Finish, Done
        }

        private const int SX = 16, SZ = 21, Row = 12;

        public string? ShotDir;

        private GameSession _session = null!;
        private GameScreen _screen = null!;
        private readonly List<string> _failures = new List<string>();
        private readonly HashSet<string> _shots = new HashSet<string>();
        private Step _step = Step.WaitPlayers;
        private int _frames, _fed;
        private long _stepTick;
        private bool _placed, _opened, _fed2;
        
        private DestinationDef _houseA = null!, _houseB = null!;
        private readonly int[] _heads = new int[SorterNode.Ports];
        private MailItem _wrongLeft, _wrongRight, _rightBehind;
        private int _pushedTicks;

        public void Setup(GameSession session, GameScreen screen)
        {
            _session = session;
            _screen = screen;
            if (!string.IsNullOrWhiteSpace(ShotDir)) DirAccess.MakeDirRecursiveAbsolute(ShotDir);
        }

        private void Check(bool ok, string failure)
        {
            if (ok) return;
            _failures.Add(failure);
            GD.PrintErr($"[pickup] CHECK FAILED: {failure}");
        }

        private void Go(Step next)
        {
            _step = next;
            _frames = 0;
            _stepTick = _session.Server?.World.Tick ?? 0;
            _placed = _opened = _fed2 = false;
        }

        private void Shot(string name)
        {
            if (string.IsNullOrWhiteSpace(ShotDir) || DisplayServer.GetName() == "headless" || !_shots.Add(name)) return;
            Harness.SaveFrame(this, $"{ShotDir}/{name}.png");
            GD.Print($"[pickup] shot {name}");
        }

        private static MailItem Letter(ContentDb content, AddressId address, uint id, int shift)
        {
            var kind = content.MailKind("letter");
            return new MailItem { Id = id, Kind = kind.Index, Address = address, Value = (ushort)kind.BaseValue, SpawnShift = (byte)shift, DeadlineShift = (byte)shift };
        }

        private void Aim(int tx, int tz)
        {
            var client = _session.Client;
            ViewRay.Aim(client.World!.Local, BuildRules.TileCentre(tx), 0f, BuildRules.TileCentre(tz), out client.Input.YawRadians, out client.Input.PitchRadians);
        }

        private void AimAtBuilt(Construct built)
        {
            var client = _session.Client;
            var box = AimBox.Built(client.World!.Map, built);
            ViewRay.Aim(client.World.Local, box.X, box.Y, box.Z, out client.Input.YawRadians, out client.Input.PitchRadians);
        }

        private void Finish()
        {
            _step = Step.Done;
            if (_failures.Count == 0) GD.Print("PICKUP OK");
            else GD.PrintErr("PICKUP FAIL: " + string.Join("; ", _failures));
            GetTree().Quit(_failures.Count == 0 ? 0 : 1);
        }

        private static string Where(BeltSegment? s) => s == null ? "none" : string.Join(",", s.Items.Select(i => $"{i.Mail.Id}"));

        public override void _Process(double delta)
        {
            if (_step == Step.Done) return;
            var client = _session.Client;
            var world = client.World;
            var server = _session.Server?.World;
            if (world == null || server == null || !world.HasLocal) return;
            var me = server.GetPlayer(world.LocalId);
            if (me == null) return;
            _frames++;
            long ticks = server.Tick - _stepTick;
            _screen.Hud.Refresh();
            var content = world.Content;
            float tc(int t) => BuildRules.TileCentre(t);

            if (_frames > 6000 && _step != Step.WaitPlayers)
            {
                _failures.Add($"step {_step} timed out");
                Finish();
                return;
            }

            switch (_step)
            {
                case Step.WaitPlayers:
                    if (_frames % 60 == 0) GD.Print($"[pickup] waiting for the guest: {server.Players.Count} players");
                    if (server.Players.Count < 2) return;
                    if (world.Global.Phase == RunPhase.Lobby && client.PressGo() != 0) GD.Print("[pickup] start requested");
                    if (world.Global.Phase == RunPhase.Prep) Go(Step.Equip);
                    return;

                case Step.Equip:
                {
                    server.Grant(content.ShopItem("bp_sorting"), me.Id);
                    server.Give(me.Inventory, ItemStack.OfItem(content.Item("plank"), 60));
                    server.Give(me.Inventory, ItemStack.OfItem(content.Item("iron_ingot"), 60));
                    server.Give(me.Inventory, ItemStack.OfItem(content.Item("stone"), 20));
                    me.Move.X = 31.2f;
                    me.Move.Z = 44f;
                    Go(Step.PlaceSorter);
                    return;
                }

                case Step.PlaceSorter:
                {
                    if (ticks < 15) return;
                    var sorter = content.Recipes.Single(r => r.Building.Id == "address_sorter_mk1");
                    if (!_placed)
                    {
                        _placed = true;
                        Check(client.PlaceConstruct(sorter, SX, SZ, 0) != 0, "the client would not place the Address Sorter");
                        return;
                    }
                    if (world.Constructs.At(SX, SZ) == null) return;
                    Go(Step.PlaceBelts);
                    return;
                }

                case Step.PlaceBelts:
                {
                    var belt = content.Recipes.Single(r => r.Building.Id == "belt_mk1");
                    if (!_placed)
                    {
                        _placed = true;
                        Check(client.PlaceLine(belt, SX - 3, SZ, SX - 1, SZ, 0) != 0, "no input line");
                        for (int port = 0; port < SorterNode.Ports; port++)
                        {
                            var (along, across, dir) = SorterNode.Port(port, 0);
                            var (px, pz) = Construct.TileOf(SX, SZ, 0, along, across);
                            int dx = BeltNetwork.Dirs[dir].Dx, dz = BeltNetwork.Dirs[dir].Dz;
                            Check(client.PlaceLine(belt, px + dx, pz + dz, px + dx * 3, pz + dz * 3, dir) != 0, $"no line out of port {port}");
                            _heads[port] = (pz + dz) * world.Map.Cols + px + dx;
                        }
                        return;
                    }
                    if (ticks < 45) return;
                    Check(world.Belts.SegmentAt(SX - 3, SZ) != null && _heads.All(h => world.Belts.SegmentByHead(h) != null), "the belts around the sorter did not all arrive");
                    Go(Step.OpenPanel);
                    return;
                }

                case Step.OpenPanel:
                {
                    var built = world.Constructs.At(SX, SZ)!;
                    me.Move.X = tc(SX - 1);
                    me.Move.Z = tc(SZ + 3);
                    if (!_opened && ticks >= 20)
                    {
                        _opened = true;
                        AimAtBuilt(built);
                        Check(client.OpenFilters(built) != 0, "the filters would not open");
                    }
                    if (_opened && ticks > 25 && world.FilterStatus != null) Go(Step.OpenPicker);
                    return;
                }

                case Step.OpenPicker:
                    if (_frames == 5) Check(client.OpenHousePicker(0), "the House picker would not open");
                    if (ticks >= 25 && _frames >= 8)
                    {
                        Shot("sorter-house-picker");
                        Go(Step.ChooseHouse);
                    }
                    return;

                case Step.ChooseHouse:
                {
                    if (_frames == 1)
                    {
                        var entries = world.HousePicker.VisibleEntries(world);
                        GD.Print($"[pickup] picker lists: {string.Join(" / ", entries.Select(e => e.IsStreet ? e.StreetName : HudText.AddressFilterLabel(e.Destination!)))}");
                        int index = entries.FindIndex(e => !e.IsStreet);
                        var first = index < 0 ? default : entries[index];
                        Check(first.Destination != null, "the picker listed no house");
                        if (first.Destination == null) { Finish(); return; }
                        _houseA = first.Destination;
                        _houseB = server.Map.Houses.First(d => d.Id != _houseA.Id && d.Address.Street == _houseA.Address.Street);
                        Check(client.SelectHousePickerEntry(index, out uint id) && id != 0, "the house was not chosen");
                        return;
                    }
                    var built = server.Constructs.At(SX, SZ)!;
                    if (ticks < 12 || client.PendingRequestCount > 0) return;
                    var want = new MailFilter(FilterKind.Address, _houseA.Id);
                    Check(built.Filter(0, 0) == want, $"the server's front filter is {built.Filter(0, 0).Kind} {built.Filter(0, 0).Value}, not house {_houseA.Id}");
                    GD.Print($"[pickup] front output set to {HudText.AddressFilterLabel(_houseA)} (server {built.Filter(0, 0).Kind}); {HudText.AddressFilterLabel(_houseB)} is the other house on the street");
                    Go(Step.PanelShot);
                    return;
                }

                case Step.PanelShot:
                    if (ticks < 8 || _frames < 3) return;
                    Shot("sorter-house-filter");
                    Check(client.CloseFilters(), "the filters were not up to close");
                    Go(Step.Feed);
                    return;

                case Step.Feed:
                {
                    AimAtBuilt(world.Constructs.At(SX, SZ)!);
                    var input = server.Belts.SegmentAt(SX - 3, SZ)!;
                    if (_fed < 8 && ticks >= 20L * (_fed + 1))
                    {
                        var house = _fed % 2 == 0 ? _houseA : _houseB;
                        if (server.PutOnBelt(input, Letter(content, house.Address, 960001u + (uint)_fed, server.Run.Shift))) _fed++;
                    }
                    if (_fed >= 8 && ticks > 20 * 9 + 150) Go(Step.SortWait);
                    return;
                }

                case Step.SortWait:
                {
                    AimAtBuilt(world.Constructs.At(SX, SZ)!);
                    var front = server.Belts.SegmentByHead(_heads[SorterNode.Front])!;
                    var overflow = server.Belts.SegmentByHead(_heads[SorterNode.Overflow])!;
                    var left = server.Belts.SegmentByHead(_heads[SorterNode.Left])!;
                    var right = server.Belts.SegmentByHead(_heads[SorterNode.Right])!;
                    int fa = front.Items.Count(i => i.Mail.Address.Key == _houseA.Address.Key && i.Mail.Address.Unit == _houseA.Address.Unit);
                    int fb = front.Items.Count - fa;
                    int oa = overflow.Items.Count(i => i.Mail.Address.Key == _houseA.Address.Key && i.Mail.Address.Unit == _houseA.Address.Unit);
                    int ob = overflow.Items.Count - oa;
                    GD.Print($"[pickup] sorted: front {fa} of the house + {fb} other; overflow {oa} of the house + {ob} other; left {left.Items.Count}, right {right.Items.Count}");
                    Check(fa == 4 && fb == 0 && oa == 0 && ob == 4 && left.Items.Count == 0 && right.Items.Count == 0,
                        $"sorting: front {fa}+{fb}, overflow {oa}+{ob}, left {left.Items.Count}, right {right.Items.Count} (wanted front 4+0, overflow 0+4)");
                    // The guest's own view of the belts: the same.
                    var mirror = world.Belts.SegmentByHead(_heads[SorterNode.Front])!;
                    Check(mirror.Items.Count == front.Items.Count, $"this client's front belt holds {mirror.Items.Count}, the server's {front.Items.Count}");
                    Shot("sorter-sorted");
                    Go(Step.JamBuild);
                    return;
                }

                case Step.JamBuild:
                {
                    var belt = content.Recipes.Single(r => r.Building.Id == "belt_mk1");
                    me.Move.X = tc(9);
                    me.Move.Z = tc(Row) + 1f;
                    if (!_placed && ticks >= 20) { _placed = true; Check(client.PlaceLine(belt, 8, Row, 11, Row, 0) != 0, "no line to the mailbox"); }
                    if (_placed && ticks > 60 && world.Belts.SegmentAt(8, Row) != null) Go(Step.GoDelivery);
                    return;
                }

                case Step.GoDelivery:
                    if (!_placed && world.Global.Phase == RunPhase.Prep) { _placed = true; client.PressGo(); }
                    if (world.Global.Phase == RunPhase.Delivery) Go(Step.Jam);
                    return;

                case Step.Jam:
                {
                    me.Move.X = tc(9);
                    me.Move.Z = tc(Row) + 1f;
                    var seg = server.Belts.SegmentAt(8, Row)!;
                    var house1 = server.Map.Destinations.Single(d => d.Address.Number == 1);
                    var wrongHouse = server.Map.Houses.First(d => d.Id != house1.Id);
                    if (!_placed && ticks >= 20)
                    {
                        _placed = true;
                        _wrongLeft = Letter(content, wrongHouse.Address, 981001, server.Run.Shift);
                        _wrongRight = Letter(content, wrongHouse.Address, 981002, server.Run.Shift);
                        _rightBehind = Letter(content, house1.Address, 981003, server.Run.Shift);
                        Check(server.PutOnBelt(seg, _wrongLeft) && server.PutOnBelt(seg, _wrongRight), "the wrong mail did not go on the belt");
                    }
                    if (_placed && !_fed2 && ticks >= 40) { _fed2 = true; Check(server.PutOnBelt(seg, _rightBehind), "the right mail did not go on the belt"); }
                    if (_fed2) Go(Step.JamWait);
                    return;
                }

                case Step.JamWait:
                {
                    if (ticks < 180) return;
                    var seg = server.Belts.SegmentAt(8, Row)!;
                    GD.Print($"[pickup] jam: the belt to the mailbox holds {Where(seg)} (the mailbox end first is the wrong mail)");
                    Check(seg.Items.Count == 3, $"the line did not jam on 3 pieces ({seg.Items.Count})");
                    Go(Step.Stand);
                    return;
                }

                case Step.Stand:
                {
                    me.Move.X = tc(11);
                    me.Move.Z = tc(Row) - 1.2f;
                    if (ticks < 20) return;
                    Aim(11, Row);
                    var box = AimBox.Built(world.Map, world.Constructs.At(11, Row)!);
                    ViewRay.Aim(world.Local, box.X, box.Y, box.Z, out client.Input.YawRadians, out client.Input.PitchRadians);
                    Go(Step.Prompt);
                    return;
                }

                case Step.Prompt:
                {
                    me.Move.X = tc(11);
                    me.Move.Z = tc(Row) - 1.2f;
                    var interaction = _session.Interaction;
                    interaction.Update(delta, false, false);
                    if (_frames < 10 || ticks < 10) return;
                    var prompt = interaction.Prompt;
                    string text = HudText.Prompt(world, prompt, out _);
                    GD.Print($"[pickup] prompt at the belt: {text.Replace("\n", " | ")}");
                    Check(prompt.Kind == InteractKind.PushBelt && prompt.BeltHasItem && text.StartsWith("CONVEYOR BELT\n[hold E] Push") && text.Contains("[tap E] Take mail"),
                        $"the belt prompt is {prompt.Kind} \"{text}\"");
                    Shot("belt-take-prompt");
                    Go(Step.Tap);
                    return;
                }

                case Step.Tap:
                {
                    var interaction = _session.Interaction;
                    // A real tap: pressed this frame, let go the next.
                    if (_frames == 1) interaction.Update(delta, true, false, interactTapped: true);
                    else if (_frames == 2) interaction.Update(delta, false, false);
                    else interaction.Update(delta, false, false);
                    if (_frames < 3) return;
                    Check(!interaction.Prompt.Pushing, "a tap pushed the belt");
                    Go(Step.TapWait);
                    return;
                }

                case Step.TapWait:
                {
                    _session.Interaction.Update(delta, false, false);
                    if (ticks < 90) return;
                    var seg = server.Belts.SegmentAt(8, Row)!;
                    bool inPockets = world.Hotbar.Entries.Concat(world.Inventory.Entries).Any(e => e.Stack.Kind == StackKind.Mail && e.Stack.Mail.Any(m => m.Id == _wrongLeft.Id));
                    GD.Print($"[pickup] after the tap: belt holds {Where(seg)}; the wrong piece {_wrongLeft.Id} is in my pockets: {inPockets}");
                    Check(inPockets, "the piece taken off the belt is not in the pockets");
                    Check(!seg.Items.Any(i => i.Mail.Id == _wrongLeft.Id), "the piece is still on the server's belt");
                    Check(!world.Belts.SegmentAt(8, Row)!.Items.Any(i => i.Mail.Id == _wrongLeft.Id), "the piece is still on this client's belt");
                    Check(!seg.Items.Any(i => i.Mail.Id == _rightBehind.Id), "the right mail did not get through to the mailbox once the jam was cleared");
                    Check(seg.PushTicks == 0, "a tap pushed the belt");
                    Shot("belt-picked");
                    Go(Step.Hold);
                    return;
                }

                case Step.Hold:
                {
                    var interaction = _session.Interaction;
                    interaction.Update(delta, true, false);
                    var seg = server.Belts.SegmentAt(8, Row)!;
                    _pushedTicks = Math.Max(_pushedTicks, seg.PushTicks);
                    if (_frames == 45) Shot("belt-pushed");
                    if (_frames < 60) return;
                    GD.Print($"[pickup] held interact for {_frames} frames: pushing {interaction.Prompt.Pushing}, server push ticks seen {_pushedTicks}");
                    Check(interaction.Prompt.Pushing && _pushedTicks > 0, $"holding interact did not push the belt (pushing {interaction.Prompt.Pushing}, ticks {_pushedTicks})");
                    Go(Step.HoldWait);
                    return;
                }

                case Step.HoldWait:
                    _session.Interaction.Update(delta, false, false);
                    if (ticks < 45) return;
                    Go(Step.Finish);
                    return;

                case Step.Finish:
                    if (ticks < 30) return;
                    Check(world.BeltMismatches == 0, $"{world.BeltMismatches} belt mismatches on the host");
                    Finish();
                    return;
            }
        }
    }

    /// <summary>The guest of <see cref="PickupTestDriver"/>: readies when it sees the sorter set, logs what it sees change.</summary>
    public partial class PickupObserver : Node
    {
        private GameSession _session = null!;
        private string _last = "";
        private double _elapsed;
        private bool _ready;

        public double QuitAfterSeconds = 240;

        public void Setup(GameSession session) => _session = session;

        public override void _Process(double delta)
        {
            var world = _session.Client.World;
            if (world == null || !world.HasLocal) return;
            _elapsed += delta;
            var built = world.Constructs.At(16, 21);
            var filter = built == null ? MailFilter.Empty : built.Filter(0, 0);
            if (!_ready && built != null && !filter.IsEmpty && world.Global.Phase == RunPhase.Prep && _session.Client.PressGo() != 0)
            {
                _ready = true;
                GD.Print("[obs] saw the house filter on the sorter; readied");
            }
            var parts = new List<string> { world.Global.Phase.ToString(), $"filter0={filter.Kind}/{filter.Value}" };
            foreach (var s in world.Belts.Segments.OrderBy(s => s.Head))
                if (s.Items.Count > 0) parts.Add($"{s.Head}:[{string.Join(",", s.Items.Select(i => i.Mail.Id))}]");
            string now = string.Join(" ", parts);
            if (now != _last)
            {
                _last = now;
                GD.Print($"[obs] {_elapsed:0.0}s {now}");
            }
            if (_elapsed >= QuitAfterSeconds)
            {
                GD.Print($"[obs] done; belt mismatches {world.BeltMismatches}, desyncs {_session.Client.ContainerDesyncs}");
                GetTree().Quit(world.BeltMismatches == 0 ? 0 : 1);
            }
        }
    }
}
