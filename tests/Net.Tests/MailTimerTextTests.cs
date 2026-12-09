using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>HUD strings and hover tooltips for per-mail shift deadlines (doc 03 §2.2, doc 09 §2.5).</summary>
    public class MailTimerTextTests
    {
        [Fact]
        public void MailTimerTag_FormatsClockOrLate()
        {
            Assert.Equal("01:42", HudText.MailTimerTag(new MailTimer(102.0, MailTimerState.OnTime, 0.5)));
            Assert.Equal("00:45", HudText.MailTimerTag(new MailTimer(45.0, MailTimerState.Warning, 0.2)));
            Assert.Equal("LATE", HudText.MailTimerTag(new MailTimer(0.0, MailTimerState.Late, 0.0)));
        }

        [Fact]
        public void MailDueLine_FormatsOnTimeWarningAndLatePayouts()
        {
            Assert.Equal("Due in 01:42 (end of shift 3)",
                HudText.MailDueLine(new MailTimer(102.0, MailTimerState.OnTime, 0.4), currentShift: 2, deadlineShift: 3, lateValueRatio: 0.5));
            Assert.Equal("Due in 00:45 - hurry",
                HudText.MailDueLine(new MailTimer(45.0, MailTimerState.Warning, 0.2), currentShift: 2, deadlineShift: 2, lateValueRatio: 0.5));
            Assert.Equal("LATE: pays 50%",
                HudText.MailDueLine(new MailTimer(0.0, MailTimerState.Late, 0.0), currentShift: 3, deadlineShift: 2, lateValueRatio: 0.5));
            Assert.Equal("LATE: pays 75%",
                HudText.MailDueLine(new MailTimer(0.0, MailTimerState.Late, 0.0), currentShift: 3, deadlineShift: 2, lateValueRatio: 0.75));
            Assert.Equal("LATE: pays nothing",
                HudText.MailDueLine(new MailTimer(0.0, MailTimerState.Late, 0.0), currentShift: 4, deadlineShift: 2, lateValueRatio: 0.5));
            Assert.Equal("LATE: pays nothing",
                HudText.MailDueLine(new MailTimer(0.0, MailTimerState.Late, 0.0), currentShift: 3, deadlineShift: 2, lateValueRatio: 0.0));
        }

        [Fact]
        public void MailDueLine_IncludesMixedLateCountOnlyWhenPartial()
        {
            var late = new MailTimer(0.0, MailTimerState.Late, 0.0);
            Assert.Equal("LATE: pays 50% (2 of 5 late)",
                HudText.MailDueLine(late, currentShift: 3, deadlineShift: 2, lateValueRatio: 0.5, lateCount: 2, totalCount: 5));
            Assert.Equal("LATE: pays nothing (1 of 3 late)",
                HudText.MailDueLine(late, currentShift: 4, deadlineShift: 2, lateValueRatio: 0.5, lateCount: 1, totalCount: 3));
            // Whole stack late (or single item): no redundant count suffix.
            Assert.Equal("LATE: pays 50%",
                HudText.MailDueLine(late, currentShift: 3, deadlineShift: 2, lateValueRatio: 0.5, lateCount: 5, totalCount: 5));
            Assert.Equal("LATE: pays 50%",
                HudText.MailDueLine(late, currentShift: 3, deadlineShift: 2, lateValueRatio: 0.5, lateCount: 1, totalCount: 1));
        }

        [Fact]
        public void MailTooltip_CombinesStackAndDueLine_AndIsEmptyForNonMail()
        {
            var content = Shared.Content;
            var hub = new LoopbackHub();
            var server = new ServerRuntime(content, new SimSettings { Seed = 1, Raids = false }, hub);
            var client = new ClientRuntime(content, hub.CreateClient(), "Ada", PlaytestFlags.None, startShift: 2);
            void Step(int ticks) { for (int i = 0; i < ticks; i++) { client.Tick(); server.Tick(); } }

            Step(10);
            var world = client.World!;
            var addr = world.Map.Destinations[0].MailAddress;
            ushort letter = content.MailKind("letter").Index;
            var warnStack = ItemStack.OfMail(new MailItem { Id = 1, Kind = letter, Address = addr, Value = 8, SpawnShift = 2, DeadlineShift = 2 });

            // In the Lobby: no timer line on mail, empty tooltip on non-mail items.
            Assert.Equal(RunPhase.Lobby, world.Global.Phase);
            Assert.Equal("", HudText.MailTooltip(world, ItemStack.OfItem(content.Item("log"), 2)));
            Assert.Equal(HudText.Stack(world, warnStack), HudText.MailTooltip(world, warnStack));

            // Start shift 2 -> Prep -> Ready -> Delivery, then pull PhaseEndTick close so shift-2 mail is in Warning.
            Assert.NotEqual(0u, client.PressGo());
            Step(10);
            Assert.NotEqual(0u, client.PressGo());
            Step(10);
            Assert.Equal((RunPhase.Delivery, (byte)2), (world.Global.Phase, world.Global.Shift));
            server.World.Run.PhaseEndTick = server.World.Tick + SimConstants.SecondsToTicks(25.0);
            Step(10); // let a 5 Hz snapshot carry the new PhaseEndTick

            Assert.Equal("", HudText.MailTooltip(world, ItemStack.OfItem(content.Item("log"), 2)));

            string warnTip = HudText.MailTooltip(world, warnStack);
            Assert.StartsWith(HudText.Stack(world, warnStack) + "\nDue in 00:", warnTip);
            Assert.EndsWith(" - hurry", warnTip);

            var onTimeStack = ItemStack.OfMail(new MailItem { Id = 10, Kind = letter, Address = addr, Value = 8, SpawnShift = 2, DeadlineShift = 3 });
            string onTimeTip = HudText.MailTooltip(world, onTimeStack);
            Assert.StartsWith(HudText.Stack(world, onTimeStack) + "\nDue in ", onTimeTip);
            Assert.EndsWith(" (end of shift 3)", onTimeTip);

            var mixed = ItemStack.OfMail(new MailItem { Id = 2, Kind = letter, Address = addr, Value = 8, SpawnShift = 1, DeadlineShift = 1 });
            mixed.Absorb(ItemStack.OfMail(new MailItem { Id = 3, Kind = letter, Address = addr, Value = 8, SpawnShift = 2, DeadlineShift = 3 }), 1);
            Assert.Equal($"{HudText.Stack(world, mixed)}\nLATE: pays 50% (1 of 2 late)", HudText.MailTooltip(world, mixed));

            var priority = ItemStack.OfMail(new MailItem
            {
                Id = 4, Kind = letter, Address = addr, Value = 24, SpawnShift = 2, DeadlineShift = 2,
                Flags = MailFlags.Priority, DueTick = (uint)world.ServerTick + SimConstants.SecondsToTicks(30.0),
            });
            string priTip = HudText.MailTooltip(world, priority);
            Assert.StartsWith("Priority 00:", priTip);
            Assert.Contains("\nDue in 00:", priTip);
            Assert.EndsWith(" - hurry", priTip);
        }
    }
}
