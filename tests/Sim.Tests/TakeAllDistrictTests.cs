using System.Linq;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// "Take all mail for this district" (doc 09 §2.5/§3.2, ADR-0006, ADR-0009, PROGRESS.md §13):
    /// server-authoritative filtered transfer from an open external container into Hotbar/Inventory/Backpack,
    /// deterministic EntryId order, partial take when full, and clean refusal reasons.
    /// </summary>
    public class TakeAllDistrictTests
    {
        private static ContentDb Db => TestContent.Db;
        private uint _nextRequest = 1;
        private uint _nextMailId = 930000;

        private OpResult Request(SimWorld world, Player p, SimRequest request)
        {
            world.Events.Clear();
            request.RequestId = _nextRequest++;
            world.Submit(p.Id, request);
            world.Step();
            return world.Events.OfType<RequestResultEvent>().Last(e => e.RequestId == request.RequestId).Result;
        }

        private static SimWorld SmallIslandWorld(uint seed = 7) =>
            new SimWorld(Db, new SimSettings { MapId = WorldGenerator.SmallIsland, Seed = seed, Raids = false, Draft = false, QuickStart = true, StartingKits = false });

        private static void FillEveryCell(SimWorld world, GridContainer c)
        {
            var glass = Db.Item("glass");
            while (world.Give(c, ItemStack.OfItem(glass, glass.MaxStack))) { }
        }

        private static int CountMailIn(GridContainer c) =>
            c.Entries.Where(e => e.Stack.Kind == StackKind.Mail).Sum(e => e.Stack.Count);

        [Fact]
        public void DistrictAt_ResolvesTileDistrict_AndFallsBackToNearestStreetForPoYardAndGrass()
        {
            var testMap = Db.Map("test_street");
            // Post Office yard has TileDistrict == 0; DistrictAt falls back to District 1 (Post Office District).
            Assert.Equal(1, testMap.DistrictAt(testMap.PostOffice.IntakeX, testMap.PostOffice.IntakeZ));
            Assert.Equal(1, testMap.DistrictAt(testMap.PostOffice.SpawnPadX, testMap.PostOffice.SpawnPadZ));

            var island = WorldGenerator.Generate(Db, seed: 7);
            Assert.True(island.Districts.Count >= 3);
            Assert.Equal(1, island.DistrictAt(island.PostOffice.IntakeX, island.PostOffice.IntakeZ));

            // Every street's centre resolves to its own district.
            foreach (var street in island.Streets)
                Assert.Equal(street.District, island.DistrictAt(street.Rect.CenterX, street.Rect.CenterZ));
        }

        [Fact]
        public void TakeAllDistrict_TakesOnlyMatchingDistrictMail_LeavesOtherDistrictsAndItemsUntouched()
        {
            var world = SmallIslandWorld(seed: 7);
            var ada = world.AddPlayer("Ada")!;
            world.Step();
            Assert.True(world.EquipBackpack(ada));

            var d1 = world.Map.Destinations.First(d => d.Address.District == 1 && !d.IsDock);
            var d2 = world.Map.Destinations.First(d => d.Address.District == 2 && !d.IsDock);
            var d3 = world.Map.Destinations.First(d => d.Address.District == 3 && !d.IsDock);

            var chest = world.MapChests[0];
            Assert.True(world.Give(chest, ItemStack.OfItem(Db.Item("log"), 3)));
            Assert.True(world.Give(chest, ItemStack.OfMail(TestContent.Mail("letter", d1.MailAddress, _nextMailId++, 1))));
            Assert.True(world.Give(chest, ItemStack.OfMail(TestContent.Mail("letter", d2.MailAddress, _nextMailId++, 1))));
            Assert.True(world.Give(chest, ItemStack.OfMail(TestContent.Mail("small", d2.MailAddress, _nextMailId++, 1))));
            Assert.True(world.Give(chest, ItemStack.OfMail(TestContent.Mail("letter", d3.MailAddress, _nextMailId++, 1))));

            SimDriver.Teleport(ada, world.Map.Chests[0].X, world.Map.Chests[0].Z);
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Open(0, chest.Id)));

            // Take all mail for District 2: only the two District 2 stacks move.
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.TakeAllDistrict(0, chest.Id, district: 2)));
            Assert.Equal(2, CountMailIn(ada.Hotbar) + CountMailIn(ada.Inventory) + CountMailIn(ada.Backpack));
            Assert.All(ada.Hotbar.Entries.Concat(ada.Inventory.Entries).Concat(ada.Backpack.Entries),
                e => Assert.Equal(2, e.Stack.Address.District));

            // Logs, District 1 mail, and District 3 mail stay untouched in the chest.
            Assert.Equal(3, chest.EntryCount);
            Assert.Contains(chest.Entries, e => e.Stack.Kind == StackKind.Item);
            Assert.Contains(chest.Entries, e => e.Stack.Kind == StackKind.Mail && e.Stack.Address.District == 1);
            Assert.Contains(chest.Entries, e => e.Stack.Kind == StackKind.Mail && e.Stack.Address.District == 3);
            Assert.DoesNotContain(chest.Entries, e => e.Stack.Kind == StackKind.Mail && e.Stack.Address.District == 2);
        }

        [Fact]
        public void TakeAllDistrict_FillsHotbarInventoryAndBackpack_AndSupportsPartialTakeWhenFull()
        {
            var world = SmallIslandWorld(seed: 7);
            var ada = world.AddPlayer("Ada")!;
            world.Step();
            Assert.True(world.EquipBackpack(ada));

            var d1 = world.Map.Destinations.First(d => d.Address.District == 1 && !d.IsDock);
            var chest = world.MapChests[0];
            SimDriver.Teleport(ada, world.Map.Chests[0].X, world.Map.Chests[0].Z);
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Open(0, chest.Id)));

            // Fill Hotbar and Inventory completely, leaving only 2 cells free in Backpack (2x8 -> fill 14 cells).
            FillEveryCell(world, ada.Hotbar);
            FillEveryCell(world, ada.Inventory);
            var glass = Db.Item("glass");
            for (int i = 0; i < 14; i++)
                Assert.True(world.Give(ada.Backpack, ItemStack.OfItem(glass, glass.MaxStack)));

            // Put 4 Small Packages (1x2 each -> only 1 fits in the remaining 2 cells of Backpack!) in chest.
            for (int i = 0; i < 4; i++)
                Assert.True(world.Give(chest, ItemStack.OfMail(TestContent.Mail("small", d1.MailAddress, _nextMailId++, 1))));

            // Partial take moves what fits into Backpack and returns Ok (ADR-0009).
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.TakeAllDistrict(0, chest.Id, district: 1)));
            Assert.Equal(1, CountMailIn(ada.Backpack));
            Assert.Equal(3, CountMailIn(chest));

            // With pockets now completely full, another TakeAll returns DoesNotFit and mutates nothing.
            uint chestHashBefore = chest.ComputeHash();
            Assert.Equal(OpResult.DoesNotFit, Request(world, ada, SimRequest.TakeAllDistrict(0, chest.Id, district: 1)));
            Assert.Equal(chestHashBefore, chest.ComputeHash());

            // Partial merge: put 15 letters in Backpack (after freeing 1 package), fill every cell, and put 10 letters in chest -> 5 merge, 5 remain, Ok.
            var pkg = ada.Backpack.Entries.Single(e => e.Stack.Kind == StackKind.Mail);
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Move(0, ada.Backpack.Id, pkg.EntryId, chest.Id, 6, 0)));
            for (int i = 0; i < 15; i++)
                Assert.True(world.Give(ada.Backpack, ItemStack.OfMail(TestContent.Mail("letter", d1.MailAddress, _nextMailId++, 1))));
            Assert.True(world.Give(ada.Backpack, ItemStack.OfItem(glass, glass.MaxStack)));
            Assert.False(ada.Backpack.FindFreeSpot(1, 1, out _, out _));

            // Add 10 matching letters to chest (merges up to maxStack 20 -> 5 moved, 5 left).
            for (int i = 0; i < 10; i++)
                Assert.True(world.Give(chest, ItemStack.OfMail(TestContent.Mail("letter", d1.MailAddress, _nextMailId++, 1))));
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.TakeAllDistrict(0, chest.Id, district: 1)));
            Assert.Equal(20, CountMailIn(ada.Backpack));
            Assert.Equal(5, chest.Entries.Where(e => e.Stack.Kind == StackKind.Mail && Db.MailKinds[e.Stack.DefIndex].Id == "letter").Sum(e => e.Stack.Count));
        }

        [Fact]
        public void TakeAllDistrict_SkipsNonCarryableCargo_ReturnsNotAllowedWhenOnlyCargoMatches_AndDoesNotFitWhenCarryableExistsButFull()
        {
            var world = SmallIslandWorld(seed: 7);
            var ada = world.AddPlayer("Ada")!;
            world.Step();
            var dock = world.Map.Destinations.First(d => d.IsDock);
            var house = world.Map.Destinations.First(d => d.Address.District == dock.Address.District && !d.IsDock);

            // Use PO Intake (large 20x16 container that accepts 5x8 Cargo).
            SimDriver.Teleport(ada, world.Map.PostOffice.IntakeX, world.Map.PostOffice.IntakeZ);
            SimDriver.StepTicks(world, 2);
            // Clear any pre-spawned mail in Intake so the test controls exact contents.
            foreach (var e in world.Intake.Entries.ToList()) world.Intake.Remove(e.EntryId);
            world.Intake.Commit();

            Assert.True(world.Give(world.Intake, ItemStack.OfMail(TestContent.Mail("cargo", dock.MailAddress, _nextMailId++, 1))));
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Open(0, world.Intake.Id)));

            // Only Cargo matches -> NotAllowed, Cargo stays in Intake.
            Assert.Equal(OpResult.NotAllowed, Request(world, ada, SimRequest.TakeAllDistrict(0, world.Intake.Id, district: dock.Address.District)));
            Assert.Equal(1, CountMailIn(world.Intake));

            // Add a carryable letter for the same district, fill pockets -> returns DoesNotFit (not NotAllowed).
            Assert.True(world.Give(world.Intake, ItemStack.OfMail(TestContent.Mail("letter", house.MailAddress, _nextMailId++, 1))));
            FillEveryCell(world, ada.Hotbar);
            FillEveryCell(world, ada.Inventory);
            Assert.Equal(OpResult.DoesNotFit, Request(world, ada, SimRequest.TakeAllDistrict(0, world.Intake.Id, district: dock.Address.District)));

            // Free 1 cell -> letter is taken, Cargo is skipped and stays in Intake, returns Ok.
            var one = ada.Hotbar.Entries.First();
            ada.Hotbar.Remove(one.EntryId);
            ada.Hotbar.Commit();
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.TakeAllDistrict(0, world.Intake.Id, district: dock.Address.District)));
            Assert.Equal(1, CountMailIn(ada.Hotbar));
            Assert.Equal(1, CountMailIn(world.Intake));
            Assert.Equal("cargo", Db.MailKinds[world.Intake.Entries.Single().Stack.DefIndex].Id);
        }

        [Fact]
        public void TakeAllDistrict_ReturnsNotMailWhenEmpty_AndValidatesAccessDeadOwnContainerAndDistrict()
        {
            var world = SmallIslandWorld(seed: 7);
            var ada = world.AddPlayer("Ada")!;
            world.Step();
            var chest = world.MapChests[0];
            var d1 = world.Map.Destinations.First(d => d.Address.District == 1 && !d.IsDock);
            Assert.True(world.Give(chest, ItemStack.OfItem(Db.Item("fiber"), 4)));

            // Not open yet -> NotOpen.
            Assert.Equal(OpResult.NotOpen, Request(world, ada, SimRequest.TakeAllDistrict(0, chest.Id, district: 1)));

            // Own container -> NotAllowed.
            Assert.Equal(OpResult.NotAllowed, Request(world, ada, SimRequest.TakeAllDistrict(0, ada.Inventory.Id, district: 1)));

            // Unknown container -> UnknownContainer.
            Assert.Equal(OpResult.UnknownContainer, Request(world, ada, SimRequest.TakeAllDistrict(0, 999999, district: 1)));

            SimDriver.Teleport(ada, world.Map.Chests[0].X, world.Map.Chests[0].Z);
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Open(0, chest.Id)));

            // Unknown district id -> BadRequest.
            Assert.Equal(OpResult.BadRequest, Request(world, ada, SimRequest.TakeAllDistrict(0, chest.Id, district: 99)));

            // No mail for District 1 in chest -> NotMail.
            Assert.Equal(OpResult.NotMail, Request(world, ada, SimRequest.TakeAllDistrict(0, chest.Id, district: 1)));

            // Out of range after walking away -> OutOfRange (or NotOpen after step closes it).
            Assert.True(world.Give(chest, ItemStack.OfMail(TestContent.Mail("letter", d1.MailAddress, _nextMailId++, 1))));
            world.DamagePlayer(ada, 9999f, (byte)Db.Enemy("barbarian").Index);
            Assert.Equal(OpResult.Dead, Request(world, ada, SimRequest.TakeAllDistrict(0, chest.Id, district: 1)));
        }

        [Fact]
        public void TakeAllDistrict_IsDeterministicInEntryIdOrder_RegardlessOfDictionarySlotOrder()
        {
            var world = SmallIslandWorld(seed: 7);
            var ada = world.AddPlayer("Ada")!;
            world.Step();

            var d1 = world.Map.Destinations.First(d => d.Address.District == 1 && !d.IsDock);
            var chest = world.MapChests[0];
            // Create entries, remove the middle one so dictionary free-list reuses its slot for a higher EntryId (ADR-0006).
            var m1 = TestContent.Mail("small", d1.MailAddress, 800001, 1);
            var m2 = TestContent.Mail("small", d1.MailAddress, 800002, 1);
            var m3 = TestContent.Mail("small", d1.MailAddress, 800003, 1);
            var m4 = TestContent.Mail("small", d1.MailAddress, 800004, 1);
            Assert.True(world.Give(chest, ItemStack.OfMail(m1)));
            Assert.True(world.Give(chest, ItemStack.OfMail(m2)));
            Assert.True(world.Give(chest, ItemStack.OfMail(m3)));
            var e2 = chest.Entries.Single(e => e.Stack.Mail[0].Id == 800002);
            chest.Remove(e2.EntryId);
            Assert.True(world.Give(chest, ItemStack.OfMail(m4))); // higher EntryId reuses e2's dictionary slot!
            chest.Commit();

            // Leave room for exactly 1 Small Package (1x2) in Inventory.
            FillEveryCell(world, ada.Hotbar);
            var glass = Db.Item("glass");
            for (int i = 0; i < 14; i++)
                Assert.True(world.Give(ada.Inventory, ItemStack.OfItem(glass, glass.MaxStack)));

            SimDriver.Teleport(ada, world.Map.Chests[0].X, world.Map.Chests[0].Z);
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Open(0, chest.Id)));
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.TakeAllDistrict(0, chest.Id, district: 1)));

            // Lowest EntryId (m1 = 800001) must be the one taken, never the slot-reusing m4.
            var taken = ada.Inventory.Entries.Single(e => e.Stack.Kind == StackKind.Mail);
            Assert.Equal(800001u, taken.Stack.Mail[0].Id);
        }
    }
}
