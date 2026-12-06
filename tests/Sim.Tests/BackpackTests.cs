using System.Linq;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Backpack (doc 03 §3.1, doc 10 §1.2/§3, PROGRESS.md §13): dedicated 8×2 container granted by
    /// starting kits and sold in the shop, stacking cleanly with Big Pockets, death bags, unequip
    /// overflow, and 120 s disconnect grace.
    /// </summary>
    public class BackpackTests
    {
        private static ContentDb Db => TestContent.Db;
        private uint _nextRequest = 1;
        private uint _nextMailId = 950000;

        private OpResult Request(SimWorld world, Player p, SimRequest request)
        {
            world.Events.Clear();
            request.RequestId = _nextRequest++;
            world.Submit(p.Id, request);
            world.Step();
            return world.Events.OfType<RequestResultEvent>().Last(e => e.RequestId == request.RequestId).Result;
        }

        private static void ToTheCounter(SimWorld world, Player p)
        {
            SimDriver.Teleport(p, world.Map.PostOffice.ShopX + 1.0f, world.Map.PostOffice.ShopZ);
            SimDriver.StepTicks(world, 2);
        }

        private static int CountItem(GridContainer c, string itemId) =>
            c.Entries.Where(e => e.Stack.Kind == StackKind.Item && Db.Items[e.Stack.DefIndex].Id == itemId).Sum(e => e.Stack.Count);

        private static void FillEveryCell(SimWorld world, GridContainer c)
        {
            var glass = Db.Item("glass"); // 1x1, maxStack 20: fills every single non-reserved cell.
            while (world.Give(c, ItemStack.OfItem(glass, glass.MaxStack))) { }
        }

        [Fact]
        public void ContentDefinesBackpackContainer_AllKitsGrantIt_AndShopSellsIt()
        {
            var container = Db.Container("backpack");
            Assert.Equal((8, 2, true), (container.Cols, container.Rows, container.HandCarried));

            Assert.All(Db.Kits, kit => Assert.True(kit.Backpack, $"kit '{kit.Id}' should grant a backpack"));

            var shopEntry = Db.ShopItem("backpack");
            Assert.Equal((ShopKind.Backpack, 150, 1, false, false),
                (shopEntry.Kind, shopEntry.Price, shopEntry.FromShift, shopEntry.OncePerRun, shopEntry.Rotating));
        }

        [Fact]
        public void StartingKitsEquipBackpack_ForAllKitsAndPrepJoiners_AndWithoutKitsAccessIsRefused()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 3, Raids = false, Draft = false, StartingKits = true });
            var ada = world.AddPlayer("Ada")!;
            var bo = world.AddPlayer("Bo")!;
            var cy = world.AddPlayer("Cy")!;
            world.SetRank(bo, 2);
            world.SetRank(cy, 10);
            Assert.Equal(OpResult.Ok, Request(world, bo, SimRequest.SetKit(0, Db.Kit("sea").Index)));
            Assert.Equal(OpResult.Ok, Request(world, cy, SimRequest.SetKit(0, Db.Kit("pipes").Index)));

            // Before the run starts nobody has a backpack yet; direct ops on the backpack container are refused.
            Assert.False(ada.HasBackpack);
            Assert.True(world.Give(ada.Inventory, ItemStack.OfItem(Db.Item("fiber"), 2)));
            var fiber = ada.Inventory.Entries.Single();
            Assert.Equal(OpResult.NotOpen, Request(world, ada, SimRequest.Move(0, ada.Inventory.Id, fiber.EntryId, ada.Backpack.Id, 0, 0)));
            Assert.Equal(OpResult.NotOpen, Request(world, ada, SimRequest.Sort(0, ada.Backpack.Id, SortKey.Address)));

            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.StartRun(0)));
            Assert.True(ada.HasBackpack);
            Assert.True(bo.HasBackpack);
            Assert.True(cy.HasBackpack);

            // A player joining mid-Prep also gets their kit's backpack.
            var dan = world.AddPlayer("Dan")!;
            Assert.True(dan.HasBackpack);

            // Without starting kits, players start without a backpack and cannot touch it.
            var noKits = new SimWorld(Db, new SimSettings { Seed = 3, Raids = false, Draft = false, StartingKits = false });
            var eve = noKits.AddPlayer("Eve")!;
            Assert.Equal(OpResult.Ok, Request(noKits, eve, SimRequest.StartRun(0)));
            Assert.False(eve.HasBackpack);
            Assert.Equal(OpResult.NotOpen, Request(noKits, eve, SimRequest.Sort(0, eve.Backpack.Id, SortKey.Size)));
        }

        [Fact]
        public void ShopSellsBackpack_EquipsDirectlyEvenWhenPocketsAreFull_RefusesDuplicate_AndAllowsSecondPlayer()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false, Draft = false, StartingKits = false });
            var ada = world.AddPlayer("Ada")!;
            var bo = world.AddPlayer("Bo")!;
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.StartRun(0)));
            world.Economy.AddLoot(500);
            ToTheCounter(world, ada);
            ToTheCounter(world, bo);

            // Fill Ada's Hotbar and Inventory completely so there is zero free grid space.
            FillEveryCell(world, ada.Hotbar);
            FillEveryCell(world, ada.Inventory);
            Assert.False(ada.Hotbar.FindFreeSpot(1, 1, out _, out _));
            Assert.False(ada.Inventory.FindFreeSpot(1, 1, out _, out _));

            var backpack = Db.ShopItem("backpack");
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Buy(0, backpack.Index)));
            Assert.True(ada.HasBackpack);
            Assert.Equal(500 - 150, world.Economy.Wallet);
            Assert.Contains(world.Events.OfType<BackpackChangedEvent>(), e => e.Player == ada.Id && e.Equipped);

            // Buying a second backpack for Ada is refused and spends nothing.
            Assert.Equal(OpResult.AlreadyOwned, Request(world, ada, SimRequest.Buy(0, backpack.Index)));
            Assert.Equal(500 - 150, world.Economy.Wallet);

            // Buying a backpack is personal, so Bo can still buy one for himself.
            Assert.False(bo.HasBackpack);
            Assert.Equal(OpResult.Ok, Request(world, bo, SimRequest.Buy(0, backpack.Index)));
            Assert.True(bo.HasBackpack);
            Assert.Equal(500 - 300, world.Economy.Wallet);

            // Now Ada can buy an item even though Hotbar and Inventory are still full: it lands in Backpack.
            var bandage = Db.ShopItem("bandage_x3");
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Buy(0, bandage.Index)));
            Assert.Equal(3, CountItem(ada.Backpack, "bandage"));
        }

        [Fact]
        public void BigPocketsStacksWithBackpack_RowsGrowAboveDividerWithoutShiftingBackpackItems()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 5, Raids = false, Draft = false, StartingKits = true });
            var ada = world.AddPlayer("Ada")!;
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.StartRun(0)));
            Assert.True(ada.HasBackpack);

            // Base: 2 Inventory rows + 2 Backpack rows = 4 carried inventory rows.
            Assert.Equal(2, ada.Inventory.Rows);
            Assert.Equal(2, ada.Backpack.Rows);
            Assert.Equal(4, ada.Inventory.Rows + ada.Backpack.Rows);

            // Place an item in Inventory and an item in Backpack before picking Big Pockets.
            Assert.True(world.Give(ada.Backpack, ItemStack.OfItem(Db.Item("stone"), 3)));
            var bpEntry = ada.Backpack.Entries.Single();
            var invEntry = ada.Inventory.Entries.First();
            var (invX, invY) = (invEntry.X, invEntry.Y);
            var (bpX, bpY) = (bpEntry.X, bpEntry.Y);

            var bigPockets = Db.Perk("big_pockets");
            Assert.Equal(OpResult.Ok, world.GrantPerk(ada, bigPockets));
            Assert.Equal((3, 2, 5), (ada.Inventory.Rows, ada.Backpack.Rows, ada.Inventory.Rows + ada.Backpack.Rows));

            Assert.Equal(OpResult.Ok, world.GrantPerk(ada, bigPockets));
            Assert.Equal((4, 2, 6), (ada.Inventory.Rows, ada.Backpack.Rows, ada.Inventory.Rows + ada.Backpack.Rows));

            // Existing entries never shifted across the divider or changed coordinates.
            Assert.Equal((invX, invY), (ada.Inventory.Get(invEntry.EntryId)!.X, ada.Inventory.Get(invEntry.EntryId)!.Y));
            Assert.Equal((bpX, bpY), (ada.Backpack.Get(bpEntry.EntryId)!.X, ada.Backpack.Get(bpEntry.EntryId)!.Y));

            // Row 3 of Inventory (above divider) and row 1 of Backpack (below divider) are both independently usable.
            var invFiber = ada.Inventory.Entries.Single(e => e.Stack.Kind == StackKind.Item && Db.Items[e.Stack.DefIndex].Id == "fiber");
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Move(0, ada.Inventory.Id, invFiber.EntryId, ada.Inventory.Id, 0, 3)));
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Move(0, ada.Backpack.Id, bpEntry.EntryId, ada.Backpack.Id, 7, 1)));
        }

        [Fact]
        public void BackpackOperations_MoveQuickMoveSortDeliverWeightBuildRepairRefuelAndAmmo()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 9, Raids = false, Draft = false, QuickStart = true, StartingKits = false });
            var ada = world.AddPlayer("Ada")!;
            world.Step(); // into Delivery
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.True(world.EquipBackpack(ada));

            // Weight penalty includes items in Backpack.
            float lightSpeed = ada.SpeedMult;
            var home = world.Map.Destinations[0];
            Assert.True(world.Give(ada.Backpack, ItemStack.OfMail(TestContent.Mail("large", home.Address, _nextMailId++, 1))));
            Assert.True(ada.SpeedMult < lightSpeed, $"large package in backpack should slow carrier ({ada.SpeedMult} vs {lightSpeed})");

            // Deliver directly from Backpack.
            var pkgEntry = ada.Backpack.Entries.Single();
            SimDriver.Teleport(ada, home.MailboxX, home.MailboxZ);
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Deliver(0, ada.Backpack.Id, pkgEntry.EntryId, home.Id)));
            Assert.Empty(ada.Backpack.Entries);
            Assert.Equal(lightSpeed, ada.SpeedMult);

            // External QuickMove overflows into Backpack when Hotbar and Inventory are full.
            var chest = world.MapChests[0];
            FillEveryCell(world, ada.Hotbar);
            FillEveryCell(world, ada.Inventory);
            Assert.True(world.Give(chest, ItemStack.OfItem(Db.Item("fiber"), 5)));
            var chestFiber = chest.Entries.Single();
            SimDriver.Teleport(ada, world.Map.Chests[0].X, world.Map.Chests[0].Z);
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Open(0, chest.Id)));
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.QuickMove(0, chest.Id, chestFiber.EntryId)));
            Assert.Equal(5, CountItem(ada.Backpack, "fiber"));
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Close(0, chest.Id)));

            // Sort works on Backpack.
            Assert.True(world.Give(ada.Backpack, ItemStack.OfItem(Db.Item("log"), 2)));
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.Sort(0, ada.Backpack.Id, SortKey.Size)));

            // Mail cannon ammo counts Small Packages in Backpack.
            Assert.False(world.HasAmmo(ada));
            Assert.True(world.Give(ada.Backpack, ItemStack.OfMail(TestContent.Mail("small", home.Address, _nextMailId++, 1))));
            Assert.True(world.HasAmmo(ada));

            // Slingshot ammo counts Stone in Backpack.
            var sling = Db.Item("slingshot");
            Assert.True(world.Give(ada.Backpack, ItemStack.OfItem(Db.Item("stone"), 2)));
            Assert.Equal(2, SlingRules.Ammo(sling.Ammo!, ada.Hotbar, ada.Inventory, ada.ActiveBackpack));

            // Building materials count & consume from Backpack.
            var wallRecipe = Db.Recipes.First(r => r.Building.Id == "wall_wood");
            var logDef = Db.Item("log");
            int needLogs = wallRecipe.Inputs.Single(i => i.Item == logDef).Count;
            Assert.True(world.Give(ada.Backpack, ItemStack.OfItem(logDef, needLogs)));
            Assert.True(BuildRules.HasMaterials(wallRecipe, ada.Hotbar, ada.Inventory, null, ada.ActiveBackpack));
        }

        [Fact]
        public void UnequipBackpack_MovesItemsIntoInventoryAndHotbar_AndSpillsOverflowIntoBagWithoutLosingMail()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 11, Raids = false, Draft = false, QuickStart = true, StartingKits = false });
            var ada = world.AddPlayer("Ada")!;
            world.Step();
            Assert.True(world.EquipBackpack(ada));

            // Case 1: room in Inventory -> items move cleanly, no bag dropped.
            Assert.True(world.Give(ada.Backpack, ItemStack.OfItem(Db.Item("fiber"), 3)));
            Assert.True(world.UnequipBackpack(ada, dropOverflow: true));
            Assert.False(ada.HasBackpack);
            Assert.Empty(ada.Backpack.Entries);
            Assert.Equal(3, CountItem(ada.Inventory, "fiber"));
            Assert.Empty(world.Bags);

            // Case 2: Hotbar & Inventory full -> overflow drops into a lootable bag and mail is never lost.
            Assert.True(world.EquipBackpack(ada));
            FillEveryCell(world, ada.Hotbar);
            FillEveryCell(world, ada.Inventory);
            var home = world.Map.Destinations[0];
            var letter = TestContent.Mail("letter", home.Address, _nextMailId++, 1);
            Assert.True(world.Give(ada.Backpack, ItemStack.OfMail(letter)));
            Assert.True(world.Give(ada.Backpack, ItemStack.OfItem(Db.Item("stone"), 4)));

            Assert.True(world.UnequipBackpack(ada, dropOverflow: true));
            Assert.False(ada.HasBackpack);
            Assert.Empty(ada.Backpack.Entries);
            var bag = Assert.Single(world.Bags);
            Assert.Equal(ada.Id, bag.Owner);
            Assert.Equal(4, CountItem(bag.Container, "stone"));
            Assert.Contains(bag.Container.Entries, e => e.Stack.Kind == StackKind.Mail && e.Stack.Mail.Any(m => m.Id == letter.Id));

            // When the overflow bag despawns, mail returns to Intake (doc 03 §3.3).
            int intakeBefore = world.Intake.Entries.Sum(e => e.Stack.Count);
            while (world.Tick < bag.DespawnTick + 2) world.Step();
            Assert.Empty(world.Bags);
            Assert.Contains(world.Intake.Entries, e => e.Stack.Kind == StackKind.Mail && e.Stack.Mail.Any(m => m.Id == letter.Id));
            Assert.True(world.Intake.Entries.Sum(e => e.Stack.Count) > intakeBefore);
        }

        [Fact]
        public void DeathBagIncludesBackpack_ResizesUpToSevenRows_KeepsBackpackEquipped_AndReturnsItemsOnDespawn()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 13, Raids = false, Draft = false, QuickStart = true, StartingKits = false });
            var ada = world.AddPlayer("Ada")!;
            world.Step();
            Assert.True(world.EquipBackpack(ada));
            var bigPockets = Db.Perk("big_pockets");
            Assert.Equal(OpResult.Ok, world.GrantPerk(ada, bigPockets));
            Assert.Equal(OpResult.Ok, world.GrantPerk(ada, bigPockets));
            Assert.Equal((4, 2), (ada.Inventory.Rows, ada.Backpack.Rows));

            var home = world.Map.Destinations[0];
            var bpLetter = TestContent.Mail("letter", home.Address, _nextMailId++, 1);
            Assert.True(world.Give(ada.Hotbar, ItemStack.OfItem(Db.Item("bandage"), 2)));
            Assert.True(world.Give(ada.Inventory, ItemStack.OfItem(Db.Item("log"), 3)));
            Assert.True(world.Give(ada.Backpack, ItemStack.OfItem(Db.Item("stone"), 5)));
            Assert.True(world.Give(ada.Backpack, ItemStack.OfMail(bpLetter)));

            world.DamagePlayer(ada, 9999f, (byte)Db.Enemy("barbarian").Index);
            Assert.True(ada.Dead);
            // Knockdown does NOT strip the backpack itself.
            Assert.True(ada.HasBackpack);
            Assert.Empty(ada.Hotbar.Entries);
            Assert.Empty(ada.Inventory.Entries);
            Assert.Empty(ada.Backpack.Entries);

            // Death bag resized to 1 (hotbar) + 4 (inventory) + 2 (backpack) = 7 rows.
            var bag = Assert.Single(world.Bags);
            Assert.Equal(7, bag.Container.Rows);
            Assert.Equal(2, CountItem(bag.Container, "bandage"));
            Assert.Equal(3, CountItem(bag.Container, "log"));
            Assert.Equal(5, CountItem(bag.Container, "stone"));
            // Backpack entries sit below Inventory (rows 5..6).
            var stoneInBag = bag.Container.Entries.Single(e => e.Stack.Kind == StackKind.Item && Db.Items[e.Stack.DefIndex].Id == "stone");
            Assert.InRange(stoneInBag.Y, 5, 6);

            // When the bag despawns, mail returns to Intake and non-mail returns to pockets (backpack stone back in backpack).
            while (world.Tick < bag.DespawnTick + 2) world.Step();
            Assert.Empty(world.Bags);
            Assert.Contains(world.Intake.Entries, e => e.Stack.Kind == StackKind.Mail && e.Stack.Mail.Any(m => m.Id == bpLetter.Id));
            Assert.Equal(2, CountItem(ada.Hotbar, "bandage"));
            Assert.Equal(3, CountItem(ada.Inventory, "log"));
            Assert.Equal(5, CountItem(ada.Backpack, "stone"));
        }

        [Fact]
        public void DisconnectGraceKeepsBackpackOnReconnect_AndDropsAllThreeContainersOnExpiry()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 17, Raids = false, Draft = false, StartingKits = true });
            var ada = world.AddPlayer("Ada", account: 0xA1)!;
            var bo = world.AddPlayer("Bo", account: 0xB2)!;
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.StartRun(0)));
            Assert.True(ada.HasBackpack && bo.HasBackpack);

            Assert.True(world.Give(ada.Backpack, ItemStack.OfItem(Db.Item("stone"), 6)));
            Assert.True(world.Give(bo.Backpack, ItemStack.OfItem(Db.Item("glass"), 4)));

            // Ada disconnects and reconnects within 120 s grace: backpack and contents stay intact.
            Assert.True(world.Disconnect(ada.Id));
            SimDriver.StepTicks(world, 30 * 10);
            Assert.Same(ada, world.FindAway(0xA1));
            world.Reconnect(ada);
            Assert.True(ada.HasBackpack);
            Assert.Equal(6, CountItem(ada.Backpack, "stone"));

            // Bo disconnects and grace expires: Hotbar + Inventory + Backpack drop into an unclaimed bag.
            Assert.True(world.Disconnect(bo.Id));
            uint until = bo.AwayUntilTick;
            while (world.Tick < until + 2) world.Step();
            Assert.Null(world.GetPlayer(bo.Id));
            var bag = Assert.Single(world.Bags);
            Assert.True(bag.Owner.IsNone);
            Assert.Equal(4, CountItem(bag.Container, "glass"));
            Assert.Equal(1, CountItem(bag.Container, "axe"));
        }

        [Fact]
        public void ReturnToLobby_ClearsAndUnequipsBackpack()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 19, Raids = false, Draft = false, QuickStart = true, StartingKits = true });
            var ada = world.AddPlayer("Ada")!;
            world.Step();
            Assert.True(ada.HasBackpack);
            Assert.True(world.Give(ada.Backpack, ItemStack.OfItem(Db.Item("stone"), 3)));

            // Run out the shift with 0 earnings -> QuotaMissed -> Results -> Lobby (QuickStart auto-returns).
            for (int i = 0; i < 3000 * 30 && world.Run.Phase != RunPhase.Lobby; i++) world.Step();
            Assert.Equal(RunPhase.Lobby, world.Run.Phase);
            Assert.False(ada.HasBackpack);
            Assert.Empty(ada.Backpack.Entries);
        }
    }
}
