using System;
using System.Linq;
using Godot;
using PerformativeMail.Client;
using PerformativeMail.Client.InputHandling;
using PerformativeMail.Client.UI;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using GridContainer = PerformativeMail.Sim.Inventory.GridContainer;

namespace PerformativeMail.App
{
    /// <summary>
    /// The inventory screen (doc 09 §2.5), driven with the mouse events a player's hand makes: a
    /// drag with a turn, a Ctrl+drag split, a drop that cannot be, a click and the sort buttons, on
    /// the player's own grids and the chest in the Post Office yard, which the host walks to and
    /// opens through its prompt. Every gesture must show at once and faint, and be what the server
    /// has a moment later.
    /// </summary>
    public partial class SmokeDriver
    {
        private const int InventoryStepFrames = 90;
        /// <summary>From the far end of the street to the yard, at <see cref="TicksPerFrame"/> ticks a frame.</summary>
        private const int ChestWalkFrames = 900;
        private const int StepWalkToChest = -2, StepOpenChest = -1;

        private int _invStep, _invFrames, _invGestures;
        private GridContainer _chest = null!;
        private uint _logId, _fiberId, _stoneId, _chestLogId, _takeAllLetterId;
        private int _savedTimerShift, _savedTimerQuota;
        private RunPhase _savedTimerPhase;
        private uint _savedTimerEndTick;
        private uint _timerOnTimeId, _timerWarnId, _timerLateId, _timerMixedId, _timerPriorityId, _timerChestLargeId, _timerChestMedId, _timerChestLateId;
        private uint _predictedHash;
        private Action _chestTick = null!;
        private bool _atChest;

        private void StartInventory()
        {
            var client = _session.Client;
            var world = client.World!;
            var server = _session.Server!.World;
            var player = server.GetPlayer(world.LocalId);
            if (player == null) { Fail("the server has no player for the host"); return; }
            var content = _session.Content;
            if (world.Map.Chests.Count == 0 || server.MapChests.Count != world.ChestContainerIds.Count)
            {
                Fail($"the map has {world.Map.Chests.Count} chests, the server {server.MapChests.Count}, the welcome named {world.ChestContainerIds.Count}");
                return;
            }

            // The map's chest, and a few things to move: a 1×2 log and seven fibers on the player, stones and logs in the chest.
            var chest = world.Map.Chests[0];
            _chest = server.MapChests[0];
            Check(world.ChestContainerIds[0] == _chest.Id, "the welcome named another container for the map's chest");
            bool given = server.Give(player.Inventory, ItemStack.OfItem(content.Item("log"), 1))
                && server.Give(player.Inventory, ItemStack.OfItem(content.Item("fiber"), 7))
                && server.Give(_chest, ItemStack.OfItem(content.Item("stone"), 3))
                && server.Give(_chest, ItemStack.OfItem(content.Item("log"), 2));
            Check(given, "the test items did not fit the inventory and the chest");
            _logId = player.Inventory.EntryAt(0, 0)?.EntryId ?? 0;
            _fiberId = player.Inventory.EntryAt(1, 0)?.EntryId ?? 0;
            _stoneId = _chest.EntryAt(0, 0)?.EntryId ?? 0;
            _chestLogId = _chest.EntryAt(1, 0)?.EntryId ?? 0;
            Check(_logId != 0 && _fiberId != 0 && _stoneId != 0 && _chestLogId != 0, "the test items are not where the smoke expects them");

            // The host walks up to the front of the chest and looks at it, a tick at a time.
            float front = chest.Yaw, standX = chest.X - MathF.Sin(front) * 1.4f, standZ = chest.Z - MathF.Cos(front) * 1.4f;
            var box = AimBox.Chest(world.Map, chest);
            _atChest = false;
            _chestTick = () =>
            {
                client.Input.MoveX = 0f;
                client.Input.MoveZ = 0f;
                client.Input.Buttons = InputButtons.None;
                if (!_atChest) _atChest = _bot.WalkTo(world, standX, standZ, 0.3f);
                else ViewRay.Aim(world.Local, box.X, box.Y, box.Z, out client.Input.YawRadians, out client.Input.PitchRadians);
            };
            client.TickStarting += _chestTick;
            _invStep = StepWalkToChest;
            _invFrames = 0;
            Enter(Stage.Inventory);
        }

        /// <summary>One mouse event on a grid, at a canvas position; null for a move with the button held.</summary>
        private static void Mouse(GridView grid, Vector2 at, bool? pressed, bool ctrl = false)
        {
            var local = at - grid.GlobalPosition;
            InputEvent ev = pressed == null
                ? new InputEventMouseMotion { Position = local, ButtonMask = MouseButtonMask.Left }
                : new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed.Value, Position = local, CtrlPressed = ctrl };
            grid._GuiInput(ev);
        }

        private void NextInventoryStep()
        {
            _invStep++;
            _invFrames = 0;
        }

        /// <summary>True once the server has answered everything and the screen shows the confirmed state again.</summary>
        private bool InventorySettled(ClientWorld world) =>
            _session.Client.PendingRequestCount == 0 && world.Prediction.PendingCount == 0;

        private void StepInventory(double delta)
        {
            var client = _session.Client;
            var world = client.World!;
            var server = _session.Server!.World;
            var panel = _screen.Inventory;
            var player = server.GetPlayer(world.LocalId)!;
            var prediction = world.Prediction;
            // The chest is opened and closed as a player does it: through the prompt, with a tap of interact.
            bool tap = (_invStep == StepOpenChest && _invFrames == 4) || (_invStep == 15 && _invFrames == 0);
            _session.Interaction.Update(delta, false, false, interactTapped: tap);
            _screen.Hud.Refresh();
            var prompt = _session.Interaction.Prompt;
            if (++_invFrames > (_invStep == StepWalkToChest ? ChestWalkFrames : InventoryStepFrames))
            {
                Fail($"inventory step {_invStep} did not finish: {client.PendingRequestCount} requests pending, open container {world.OpenContainerId}, "
                    + $"panel visible {panel.Visible}, dragging {panel.Dragging}, hint \"{panel.HintText}\", prompt {prompt.Kind} \"{_screen.Hud.PromptText}\", "
                    + $"host at ({world.Local.X:0.0}, {world.Local.Z:0.0})");
                return;
            }

            switch (_invStep)
            {
                case StepWalkToChest:
                    TrackCamera();
                    if (_atChest) NextInventoryStep();
                    break;

                case StepOpenChest:
                    // Standing before it and looking at it, the prompt names the chest; the tap opens it.
                    TrackCamera();
                    if (_invFrames < 4) break;
                    if (_invFrames == 4)
                    {
                        Check(prompt.Kind == InteractKind.OpenChest && prompt.Chest == world.Map.Chests[0], $"before the chest the prompt is {prompt.Kind}");
                        Check(_screen.Hud.PromptText == "CHEST\n[E] Open", $"before the chest the HUD prompt reads \"{_screen.Hud.PromptText}\"");
                        Check(world.Map.Props[world.Map.Props.Count - 1].Kind == PropKind.Chest, "the chest is not among the things drawn in the yard");
                        Shot("chest-prompt");
                        break;
                    }
                    if (world.OpenContainerId != _chest.Id) break;
                    NextInventoryStep();
                    break;

                case 0:
                {
                    // The chest opens as a grid beside the player's own, once the layout has had a frame.
                    if (world.OpenContainerId != _chest.Id || !panel.Visible || !panel.ExternalGrid.IsVisibleInTree()) break;
                    if (panel.ExternalGrid.Size.X < 8 * GridView.Cell || panel.InventoryGrid.Size.X < 8 * GridView.Cell || _invFrames < 4) break;
                    Check(panel.ExternalTitle == "Chest", $"the open chest is titled \"{panel.ExternalTitle}\"");
                    Check(panel.FindChild("Manifest", true, false) is Control { Visible: false }, "the chest is shown as a manifest list");
                    Check(panel.HintText.Contains("Drag to move", StringComparison.Ordinal), $"the inventory hint is \"{panel.HintText}\"");
                    Check(world.Inventory.EntryCount == 2 && world.OpenContainer!.EntryCount == 2, "the client does not see the test items");
                    // Pick the log up by its lower cell and carry it over the hotbar.
                    Mouse(panel.InventoryGrid, panel.InventoryGrid.CellCentre(0, 1), true);
                    Mouse(panel.InventoryGrid, panel.HotbarGrid.CellCentre(3, 0), null);
                    NextInventoryStep();
                    break;
                }

                case 1:
                    // Upright, the 1×2 log is too tall for the one-row hotbar: the outline is red. R lays it down.
                    Check(panel.Dragging, "pressing a stack and moving the mouse did not start a drag");
                    Check(!panel.DropAllowed, "an upright log may be dropped into the one-row hotbar");
                    Check(panel.HintText.Contains(HudText.RotateKey, StringComparison.Ordinal), $"while dragging the hint is \"{panel.HintText}\"");
                    Check(world.Inventory.Get(_logId) != null && prediction.PendingCount == 0, "the dragged stack left its cell before the drop");
                    panel._Input(new InputEventAction { Action = InputActions.Rotate, Pressed = true });
                    NextInventoryStep();
                    break;

                case 2:
                {
                    Check(panel.DropAllowed, "a log lying down may not be dropped into the hotbar");
                    Shot("drag");
                    Mouse(panel.InventoryGrid, panel.HotbarGrid.CellCentre(3, 0), false);
                    // The same frame: on the screen the log lies in the hotbar, faint; the mirror still has it in the inventory.
                    var shown = world.Hotbar.Get(_logId);
                    Check(panel.LastRequestId != 0 && !panel.Dragging, "the drop did not send a move");
                    Check(shown != null && shown.X == 2 && shown.Y == 0 && shown.Rotated, "the dropped log is not shown lying in hotbar cells 3 and 4");
                    Check(shown != null && prediction.IsPending(world.HotbarId, shown), "the dropped log is not marked pending");
                    Check(world.Inventory.Get(_logId) == null, "the dropped log is still shown in the inventory");
                    Check(world.Containers[world.InventoryId].Get(_logId) != null, "the confirmed mirror changed before the server answered");
                    _invGestures++;
                    NextInventoryStep();
                    break;
                }

                case 3:
                {
                    if (!InventorySettled(world)) break;
                    var truth = player.Hotbar.Get(_logId);
                    var shown = world.Hotbar.Get(_logId);
                    Check(truth != null && truth.X == 2 && truth.Rotated, "the server did not put the log where it was dropped");
                    Check(shown != null && !prediction.IsPending(world.HotbarId, shown), "the confirmed log is still marked pending");
                    // Ctrl+drag: half of the seven fibers go to the chest.
                    Mouse(panel.InventoryGrid, panel.InventoryGrid.CellCentre(1, 0), true, ctrl: true);
                    Mouse(panel.InventoryGrid, panel.ExternalGrid.CellCentre(5, 2), null);
                    NextInventoryStep();
                    break;
                }

                case 4:
                {
                    Check(panel.Dragging && panel.DropAllowed, "half a stack of fibers may not be dropped into the chest");
                    Mouse(panel.InventoryGrid, panel.ExternalGrid.CellCentre(5, 2), false);
                    var half = world.OpenContainer?.EntryAt(5, 2);
                    Check(world.Inventory.Get(_fiberId)?.Stack.Count == 3, $"after the split the inventory shows {world.Inventory.Get(_fiberId)?.Stack.Count} fibers, expected 3");
                    Check(half != null && half.Stack.Count == 4 && InventoryPrediction.IsPrivate(half), "the split half is not shown in the chest");
                    _invGestures++;
                    NextInventoryStep();
                    break;
                }

                case 5:
                {
                    if (!InventorySettled(world)) break;
                    var half = world.OpenContainer?.EntryAt(5, 2);
                    Check(_chest.EntryAt(5, 2)?.Stack.Count == 4 && player.Inventory.Get(_fiberId)?.Stack.Count == 3, "the server did not split the fibers 3 / 4");
                    Check(half != null && !InventoryPrediction.IsPrivate(half) && half.EntryId == _chest.EntryAt(5, 2)?.EntryId, "the split half did not take the server's entry id");
                    // A drop that cannot be: stones onto the logs. Nothing is sent, the hint says why.
                    Mouse(panel.ExternalGrid, panel.ExternalGrid.CellCentre(0, 0), true);
                    Mouse(panel.ExternalGrid, panel.ExternalGrid.CellCentre(1, 1), null);
                    NextInventoryStep();
                    break;
                }

                case 6:
                    Check(panel.Dragging && !panel.DropAllowed, "stones may be dropped onto a stack of logs");
                    Mouse(panel.ExternalGrid, panel.ExternalGrid.CellCentre(1, 1), false);
                    Check(panel.LastRequestId == 0 && client.PendingRequestCount == 0, "a drop that does not fit was sent to the server");
                    Check(world.OpenContainer?.Get(_stoneId) is { X: 0, Y: 0 }, "the refused stones did not stay where they were");
                    NextInventoryStep();
                    break;

                case 7:
                {
                    Check(panel.HintText == HudText.MoveRefused(OpResult.DoesNotFit), $"after a refused drop the hint is \"{panel.HintText}\"");
                    // A click sends the stones across: into the first free hotbar slot.
                    Mouse(panel.ExternalGrid, panel.ExternalGrid.CellCentre(0, 0), true);
                    Mouse(panel.ExternalGrid, panel.ExternalGrid.CellCentre(0, 0), false);
                    Check(panel.LastRequestId != 0 && !panel.Dragging, "a click on a stack did not send a quick-move");
                    Check(world.Hotbar.EntryAt(1, 0)?.EntryId == _stoneId && world.OpenContainer?.Get(_stoneId) == null, "the clicked stones are not shown in hotbar slot 2");
                    _invGestures++;
                    NextInventoryStep();
                    break;
                }

                case 8:
                {
                    if (!InventorySettled(world)) break;
                    Check(player.Hotbar.EntryAt(1, 0)?.EntryId == _stoneId, "the server did not move the clicked stones to hotbar slot 2");
                    // The sort buttons: the chest by size (the logs lead), the inventory by address.
                    if (panel.FindChild("ExternalSortSize", true, false) is not Button bySize || panel.FindChild("InventorySortAddress", true, false) is not Button byAddress)
                    {
                        Fail("the sort buttons are missing");
                        return;
                    }
                    Check(bySize.IsVisibleInTree() && byAddress.IsVisibleInTree() && bySize.Text == HudText.SortBySize, "the sort buttons are not on screen");
                    bySize.EmitSignal(BaseButton.SignalName.Pressed);
                    Check(panel.LastRequestId != 0, "Sort by size sent nothing");
                    byAddress.EmitSignal(BaseButton.SignalName.Pressed);
                    Check(panel.LastRequestId != 0, "Sort by address sent nothing");
                    var first = world.OpenContainer?.EntryAt(0, 0);
                    Check(first != null && first.EntryId == _chestLogId && first.H == 2, "sorted by size, the chest does not show the logs first");
                    Check(world.Inventory.EntryAt(0, 0)?.EntryId == _fiberId, "the sorted inventory does not start with the fibers");
                    _predictedHash = world.OpenContainer?.ComputeHash() ?? 0;
                    _invGestures += 2;
                    NextInventoryStep();
                    break;
                }

                case 9:
                    if (!InventorySettled(world)) break;
                    Check(_chest.ComputeHash() == _predictedHash, "the server sorted the chest differently from what the screen showed");
                    Check(world.Inventory.ComputeHash() == player.Inventory.ComputeHash() && world.Hotbar.ComputeHash() == player.Hotbar.ComputeHash(),
                        "after the gestures the player's containers differ from the server's");
                    Check(client.ContainerDesyncs == 0, $"{client.ContainerDesyncs} container desyncs after the inventory gestures");
                    foreach (char c in FontCheck.MissingGlyphs(panel))
                        if (_missingGlyphs.IndexOf(c) < 0) _missingGlyphs += c;
                    Check(_missingGlyphs.Length == 0, $"the UI font has no glyph for: {_missingGlyphs}");
                    // Doc 09 §2.5/§3.2: "Take all mail for [current district]" beside the sort controls.
                    int district = world.Map.DistrictAt(world.Local.X, world.Local.Z);
                    Check(panel.TakeAllButton.IsVisibleInTree() && panel.TakeAllButton.Text == HudText.TakeAllDistrict(world.Map, district),
                        $"the Take-all button reads \"{panel.TakeAllButton.Text}\" (visible {panel.TakeAllButton.IsVisibleInTree()})");
                    Shot("chest");
                    Check(prompt.Kind == InteractKind.CloseChest && _screen.Hud.PromptText == "CHEST\n[E] Close",
                        $"with the chest open the prompt is {prompt.Kind} \"{_screen.Hud.PromptText}\"");
                    // Put a letter for this district into the chest and take it with the Take-all button.
                    var home = world.Map.Destinations[0];
                    var letter = new PerformativeMail.Sim.Mail.MailItem
                    {
                        Id = 999001, Kind = world.Content.MailKind("letter").Index, Address = home.MailAddress,
                        Value = (ushort)world.Content.MailKind("letter").BaseValue, SpawnShift = 1, DeadlineShift = 2,
                    };
                    Check(server.Give(_chest, ItemStack.OfMail(letter)), "no room in the chest for the take-all letter");
                    _takeAllLetterId = _chest.Entries.Single(e => e.Stack.Kind == StackKind.Mail && e.Stack.Mail.Any(m => m.Id == 999001)).EntryId;
                    NextInventoryStep();
                    break;

                case 10:
                    if (world.OpenContainer?.Get(_takeAllLetterId) == null) break;
                    panel.TakeAllButton.EmitSignal(BaseButton.SignalName.Pressed);
                    Check(panel.LastRequestId != 0, "Take all mail for this district sent nothing");
                    Check(world.OpenContainer?.Get(_takeAllLetterId) == null, "Take all mail did not predict removing the letter from the chest");
                    Check(world.Hotbar.Get(_takeAllLetterId) != null || world.Inventory.Get(_takeAllLetterId) != null, "Take all mail did not predict placing the letter in pockets");
                    _invGestures++;
                    NextInventoryStep();
                    break;

                case 11:
                    if (!InventorySettled(world)) break;
                    Check(_chest.Get(_takeAllLetterId) == null && (player.Hotbar.Get(_takeAllLetterId) != null || player.Inventory.Get(_takeAllLetterId) != null),
                        "the server did not take the district mail from the chest");
                    Check(world.OpenContainer!.ComputeHash() == _chest.ComputeHash() && world.Hotbar.ComputeHash() == player.Hotbar.ComputeHash() && world.Inventory.ComputeHash() == player.Inventory.ComputeHash(),
                        "after Take-all the containers differ from the server's");
                    Check(client.ContainerDesyncs == 0, $"{client.ContainerDesyncs} container desyncs after Take-all");
                    NextInventoryStep();
                    break;

                case 12:
                {
                    // Stage.Inventory runs in the Lobby (where MailDeadline returns false); stage a shift-2 Delivery
                    // clock (~25 s left + 20 s Payday = 45 s <= mailWarnSeconds) while the chest is open so one
                    // screenshot shows OnTime, Warning, Late, Priority and mixed-deadline timers across pockets & chest.
                    _savedTimerShift = server.Run.Shift;
                    _savedTimerPhase = server.Run.Phase;
                    _savedTimerEndTick = server.Run.PhaseEndTick;
                    _savedTimerQuota = server.Run.Quota;
                    server.Run.Shift = 2;
                    server.Run.Phase = RunPhase.Delivery;
                    server.Run.PhaseEndTick = server.Tick + SimConstants.SecondsToTicks(25.0);
                    server.Run.Quota = 1100;

                    MailItem MakeMail(uint id, string kindId, int destIdx, byte spawnShift, byte deadlineShift, byte flags = 0, uint dueTick = 0)
                    {
                        var k = world.Content.MailKind(kindId);
                        return new MailItem
                        {
                            Id = id, Kind = k.Index, Address = world.Map.Destinations[destIdx].MailAddress,
                            Value = (ushort)k.BaseValue, SpawnShift = spawnShift, DeadlineShift = deadlineShift,
                            Flags = flags, DueTick = dueTick,
                        };
                    }
                    uint EntryOf(GridContainer container, uint mailId) =>
                        container.Entries.FirstOrDefault(e => e.Stack.Kind == StackKind.Mail && e.Stack.Mail.Any(m => m.Id == mailId))?.EntryId ?? 0;

                    // Keep player.Hotbar's free cells untouched for StartCombat's Small Package; put 1x1 showcase letters in Inventory and larger packages in the chest.
                    bool ok = server.Give(player.Inventory, ItemStack.OfMail(MakeMail(999101, "letter", 1, 2, 3)))
                        && server.Give(player.Inventory, ItemStack.OfMail(MakeMail(999102, "letter", 2, 2, 2)))
                        && server.Give(player.Inventory, ItemStack.OfMail(MakeMail(999103, "letter", 3, 1, 1)))
                        && server.Give(player.Inventory, ItemStack.OfMail(MakeMail(999104, "letter", 4, 1, 1)))
                        && server.Give(player.Inventory, ItemStack.OfMail(MakeMail(999105, "letter", 4, 2, 3)))
                        && server.Give(player.Inventory, ItemStack.OfMail(MakeMail(999106, "letter", 5, 2, 2, MailFlags.Priority, server.Tick + SimConstants.SecondsToTicks(35.0))))
                        && server.Give(_chest, ItemStack.OfMail(MakeMail(999110, "large", 6, 2, 3)))
                        && server.Give(_chest, ItemStack.OfMail(MakeMail(999111, "medium", 7, 2, 2)))
                        && server.Give(_chest, ItemStack.OfMail(MakeMail(999112, "small", 8, 0, 0)))
                        && server.Give(_chest, ItemStack.OfMail(MakeMail(999113, "postcard", 9, 2, 2)));
                    Check(ok, "the mail-timer showcase items did not fit pockets and chest");
                    _timerOnTimeId = EntryOf(player.Inventory, 999101);
                    _timerWarnId = EntryOf(player.Inventory, 999102);
                    _timerLateId = EntryOf(player.Inventory, 999103);
                    _timerMixedId = EntryOf(player.Inventory, 999104);
                    _timerPriorityId = EntryOf(player.Inventory, 999106);
                    _timerChestLargeId = EntryOf(_chest, 999110);
                    _timerChestMedId = EntryOf(_chest, 999111);
                    _timerChestLateId = EntryOf(_chest, 999112);
                    Check(_timerOnTimeId != 0 && _timerWarnId != 0 && _timerLateId != 0 && _timerMixedId != 0 && _timerPriorityId != 0
                        && _timerChestLargeId != 0 && _timerChestMedId != 0 && _timerChestLateId != 0,
                        "the mail-timer showcase entries were not found on the server");
                    NextInventoryStep();
                    break;
                }

                case 13:
                {
                    if (world.Global.Phase != RunPhase.Delivery || world.Global.Shift != 2 || !InventorySettled(world)) break;
                    var onTime = world.Inventory.Get(_timerOnTimeId);
                    var warn = world.Inventory.Get(_timerWarnId);
                    var late = world.Inventory.Get(_timerLateId);
                    var mixed = world.Inventory.Get(_timerMixedId);
                    var pri = world.Inventory.Get(_timerPriorityId);
                    var chestLarge = world.OpenContainer?.Get(_timerChestLargeId);
                    var chestMed = world.OpenContainer?.Get(_timerChestMedId);
                    var chestLate = world.OpenContainer?.Get(_timerChestLateId);
                    if (onTime == null || warn == null || late == null || mixed == null || pri == null
                        || chestLarge == null || chestMed == null || chestLate == null || _invFrames < 8) break;

                    Check(HudText.TryMailTimer(world, onTime.Stack, out var tOn) && tOn.State == MailTimerState.OnTime && tOn.Fraction >= 0.999,
                        $"on-time letter timer was {tOn.State} ({tOn.SecondsLeft:0.0} s, frac {tOn.Fraction:0.00})");
                    Check(HudText.TryMailTimer(world, warn.Stack, out var tWarn) && tWarn.State == MailTimerState.Warning && tWarn.Fraction > 0.0 && tWarn.Fraction < 1.0,
                        $"warning letter timer was {tWarn.State} ({tWarn.SecondsLeft:0.0} s, frac {tWarn.Fraction:0.00})");
                    Check(HudText.TryMailTimer(world, late.Stack, out var tLate) && tLate.State == MailTimerState.Late && tLate.SecondsLeft == 0.0 && tLate.Fraction == 0.0,
                        $"late letter timer was {tLate.State} ({tLate.SecondsLeft:0.0} s)");
                    Check(mixed.Stack.Count == 2 && mixed.Stack.SoonestDeadline == 1 && mixed.Stack.LateCount(2) == 1,
                        $"mixed mail stack has count {mixed.Stack.Count}, soonest {mixed.Stack.SoonestDeadline}, late {mixed.Stack.LateCount(2)}");
                    Check(HudText.TryMailTimer(world, pri.Stack, out var tPri) && tPri.State == MailTimerState.Warning,
                        $"priority letter shift timer was {tPri.State}");
                    bool hasLarge = HudText.TryMailTimer(world, chestLarge.Stack, out var tLarge);
                    bool hasMed = HudText.TryMailTimer(world, chestMed.Stack, out var tMed);
                    bool hasSmallLate = HudText.TryMailTimer(world, chestLate.Stack, out var tSmallLate);
                    Check(hasLarge && tLarge.State == MailTimerState.OnTime
                        && hasMed && tMed.State == MailTimerState.Warning
                        && hasSmallLate && tSmallLate.State == MailTimerState.Late,
                        $"chest package timers were {tLarge.State}/{tMed.State}/{tSmallLate.State}");
                    // Cargo (5x8) does not fit in an 8x4 chest or hand pockets; verify its +1-shift deadline directly.
                    var cargoKind = world.Content.MailKind("cargo");
                    bool hasCargo = MailDeadline.TryGet(world.Content.Balance, 2, RunPhase.Delivery, world.PhaseSecondsLeft, 2 + cargoKind.DeadlineOffsetShifts, out var tCargo);
                    Check(cargoKind.DeadlineOffsetShifts == 1 && hasCargo && tCargo.State == MailTimerState.OnTime && tCargo.Fraction >= 0.999,
                        $"cargo timer was {tCargo.State} ({tCargo.SecondsLeft:0.0} s)");

                    string tipOn = panel.InventoryGrid._GetTooltip(new Vector2((onTime.X + 0.5f) * GridView.Cell, (onTime.Y + 0.5f) * GridView.Cell));
                    string tipWarn = panel.InventoryGrid._GetTooltip(new Vector2((warn.X + 0.5f) * GridView.Cell, (warn.Y + 0.5f) * GridView.Cell));
                    string tipMixed = panel.InventoryGrid._GetTooltip(new Vector2((mixed.X + 0.5f) * GridView.Cell, (mixed.Y + 0.5f) * GridView.Cell));
                    string tipSmallLate = panel.ExternalGrid._GetTooltip(new Vector2((chestLate.X + 0.5f) * GridView.Cell, (chestLate.Y + 0.5f) * GridView.Cell));
                    var fiber = world.Inventory.Get(_fiberId)!;
                    string tipItem = panel.InventoryGrid._GetTooltip(new Vector2((fiber.X + 0.5f) * GridView.Cell, (fiber.Y + 0.5f) * GridView.Cell));
                    Check(tipOn.Contains("(end of shift 3)", StringComparison.Ordinal), $"on-time tooltip reads \"{tipOn}\"");
                    Check(tipWarn.Contains(" - hurry", StringComparison.Ordinal), $"warning tooltip reads \"{tipWarn}\"");
                    Check(tipMixed.Contains("LATE: pays 50% (1 of 2 late)", StringComparison.Ordinal), $"mixed tooltip reads \"{tipMixed}\"");
                    Check(tipSmallLate.Contains("LATE: pays nothing", StringComparison.Ordinal), $"2-shift-late tooltip reads \"{tipSmallLate}\"");
                    Check(tipItem.Length == 0, $"non-mail item returned tooltip \"{tipItem}\"");

                    Check(world.OpenContainer!.ComputeHash() == _chest.ComputeHash() && world.Inventory.ComputeHash() == player.Inventory.ComputeHash() && client.ContainerDesyncs == 0,
                        "container hash mismatch or desync before mail-timers shot");
                    foreach (char ch in FontCheck.MissingGlyphs(panel))
                        if (_missingGlyphs.IndexOf(ch) < 0) _missingGlyphs += ch;
                    Check(_missingGlyphs.Length == 0, $"the UI font has no glyph for: {_missingGlyphs}");
                    Shot("mail-timers");

                    // Restore Lobby run state before subsequent Lobby stages (Combat, Bag, PerkDrop, Remote).
                    server.Run.Shift = _savedTimerShift;
                    server.Run.Phase = _savedTimerPhase;
                    server.Run.PhaseEndTick = _savedTimerEndTick;
                    server.Run.Quota = _savedTimerQuota;
                    NextInventoryStep();
                    break;
                }

                case 14:
                    if (world.Global.Phase != _savedTimerPhase || world.Global.Shift != _savedTimerShift) break;
                    Check(!HudText.TryMailTimer(world, world.Inventory.Get(_timerOnTimeId)!.Stack, out _),
                        "mail still reported a deadline timer after returning to the Lobby");
                    NextInventoryStep();
                    break;

                case 15:
                    if (world.OpenContainerId != 0 || panel.Visible) break;
                    Check(!panel.Dragging, "a drag outlived the closed panel");
                    client.TickStarting -= _chestTick;
                    GD.Print($"[smoke] inventory: {_invGestures} gestures (drag + turn, split, click, 2 sorts, take-all) shown at once and confirmed, 1 bad drop kept back; "
                        + $"{client.ContainerVersionsVerified} container versions verified");
                    StartCombat();
                    break;
            }
        }
    }
}
