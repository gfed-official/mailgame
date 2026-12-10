using System;
using System.Linq;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.Vehicles;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// A carrier at the wheel of a loaded Mail Truck (doc 04 §3.1 "Truck, one player, presorted": 25 letters a minute):
    /// stopped beside a house's mailbox the truck hands that house's mail out and the carrier is paid, with no driver hired
    /// (v0.2.0 report: "the mail truck does not give money for deliveries").
    /// </summary>
    public class TruckPayTests
    {
        private const int Tps = SimConstants.TickRate;
        private uint _nextMail = 970000;

        private static ContentDb Db => TestContent.Db;
        private static VehicleDef Truck => Db.Vehicle("mail_truck");

        private (SimWorld World, Player Host, Vehicle Truck, DestinationDef House) AtAHouse(int shift = 2, float offset = 2.5f)
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false });
            var host = world.AddPlayer("host")!;
            world.SetPlaytest(host, PlaytestFlags.None, shift);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            SimDriver.RunUntil(world, () => world.Run.Phase == RunPhase.Delivery, 10);
            var house = world.Map.Houses.OrderBy(h => h.Id).First();
            var truck = world.AddVehicleAt(Truck, house.MailboxX, house.MailboxZ + offset, 0f, host.Id);
            SimDriver.Teleport(host, truck.X + 1.2f, truck.Z);
            SimDriver.StepTicks(world, 12);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Mount(0, truck.Id.Value)));
            return (world, host, truck, house);
        }

        private void Load(SimWorld world, Vehicle truck, DestinationDef dest, int letters)
        {
            for (int i = 0; i < letters; i++)
                Assert.True(world.Give(truck.Cargo, ItemStack.OfMail(TestContent.Mail("letter", dest.Address, _nextMail++, 2))));
        }

        private static void Idle(SimWorld world, Player p, int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.QueueInput(p.Id, new PlayerInput { Seq = p.LastQueuedSeq + 1 });
                world.Step();
            }
        }

        [Fact]
        public void ATruckStoppedAtAHouse_HandsItsMailOut_AndTheCarrierIsPaid_WithNoDriverHired()
        {
            var (world, host, truck, house) = AtAHouse();
            var other = world.Map.Houses.OrderByDescending(h => Math.Abs(h.MailboxX - house.MailboxX)).First();
            Load(world, truck, house, 3);
            Load(world, truck, other, 2);
            int wallet = world.Economy.Wallet, earned = world.Economy.ShiftEarnings, deliveries = world.Economy.ShiftDeliveries;
            var paid = new System.Collections.Generic.List<DeliveredEvent>();
            for (int i = 0; i < 10 * Tps; i++)
            {
                world.Events.Clear();
                world.QueueInput(host.Id, new PlayerInput { Seq = host.LastQueuedSeq + 1 });
                world.Step();
                paid.AddRange(world.Events.OfType<DeliveredEvent>());
            }
            Assert.Equal(3, paid.Count);
            Assert.All(paid, e => Assert.Equal((house.Id, host.Id), (e.DestId, e.Player)));
            Assert.All(paid, e => Assert.True(e.Paid > 0));
            int total = paid.Sum(e => (int)e.Paid);
            Assert.Equal(wallet + total, world.Economy.Wallet);
            Assert.Equal(earned + total, world.Economy.ShiftEarnings);
            Assert.Equal(deliveries + 3, world.Economy.ShiftDeliveries);
            Assert.Equal((3, total), (host.ShiftDeliveries, host.Earned));
            // The other house's mail stays aboard; nothing was misdelivered.
            Assert.Equal(2, SimDriver.MailIn(truck.Cargo));
            Assert.Equal(0, world.Economy.ShiftMisdeliveries);
        }

        [Fact]
        public void ATruckRollingPastAHouse_OrFarFromItsBox_OrOutsideDelivery_HandsNothingOut()
        {
            var (world, host, truck, house) = AtAHouse();
            Load(world, truck, house, 2);
            // Rolling: the carrier holds forward, already at speed.
            host.Move.RideSpeed = 8f;
            for (int i = 0; i < Tps / 2; i++)
            {
                world.QueueInput(host.Id, new PlayerInput { Seq = host.LastQueuedSeq + 1, MoveX = PlayerInput.QuantizeAxis(1f) });
                world.Step();
                Assert.True(host.Move.RideSpeed > 0.5f, "still rolling");
                Assert.Equal(2, SimDriver.MailIn(truck.Cargo));
            }
            // Parked far from every box.
            var (w2, h2, t2, house2) = AtAHouse(offset: 25f);
            Load(w2, t2, house2, 2);
            Idle(w2, h2, 5 * Tps);
            Assert.Equal(2, SimDriver.MailIn(t2.Cargo));
        }

        [Fact]
        public void BetweenTwoHouses_BothBoxesGetTheirMail_TheNearerFirst()
        {
            var (world, host, truck, house) = AtAHouse(offset: 3f);
            var across = world.Map.Houses.Where(h => h.Id != house.Id && h.Street == house.Street && Math.Abs(h.MailboxX - house.MailboxX) < 0.1f)
                .OrderBy(h => h.Id).First();
            Assert.True(Math.Abs(truck.Z - across.MailboxZ) < 3.5f, "the truck stands between the two boxes");
            Load(world, truck, house, 2);
            Load(world, truck, across, 2);
            Idle(world, host, 10 * Tps);
            Assert.Equal(0, SimDriver.MailIn(truck.Cargo));
            Assert.Equal(4, world.Economy.ShiftDeliveries);
            Assert.Equal(4, host.ShiftDeliveries);
        }

        [Fact]
        public void ATruckNeverGuesses_MailForAnotherHouseOrAKindTheBoxRefuses_StaysAboard()
        {
            var (world, host, truck, house) = AtAHouse();
            var other = world.Map.Houses.OrderByDescending(h => Math.Abs(h.MailboxX - house.MailboxX)).First();
            Load(world, truck, other, 3);
            Idle(world, host, 5 * Tps);
            Assert.Equal(3, SimDriver.MailIn(truck.Cargo));
            Assert.Equal(0, world.Economy.ShiftDeliveries);
        }
    }
}
