using System.Linq;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// The starting kits (doc 03 §4.4, doc 01 §5.2, doc 06 §5–§6): picked in the Lobby from those the
    /// player's Postal Rank has opened; personal items into the pockets as the run starts (or as
    /// one joins in Prep), the host's team items into the chest by the Post Office and its bike by
    /// the counter, once a run.
    /// </summary>
    public class KitTests
    {
        private static ContentDb Db => TestContent.Db;
        private uint _nextRequest = 1;

        private OpResult Request(SimWorld world, Player p, SimRequest request)
        {
            world.Events.Clear();
            request.RequestId = _nextRequest++;
            world.Submit(p.Id, request);
            world.Step();
            return world.Events.OfType<RequestResultEvent>().Last(e => e.RequestId == request.RequestId).Result;
        }

        private static int Count(GridContainer c, string item) =>
            c.Entries.Where(e => e.Stack.Kind == StackKind.Item && Db.Items[e.Stack.DefIndex].Id == item).Sum(e => e.Stack.Count);

        [Fact]
        public void TheContentHasTheKitsOfTheDocs()
        {
            Assert.Equal(new[] { "land", "sea", "pipes" }, Db.Kits.Select(k => k.Id));
            Assert.Same(Db.Kit("land"), Db.DefaultKit);
            Assert.Equal((1, 2, 10), (Db.Kit("land").Rank, Db.Kit("sea").Rank, Db.Kit("pipes").Rank));
            var land = Db.Kit("land");
            Assert.Equal(new[] { ("axe", 1), ("fiber", 4) }, land.Personal.Select(s => (s.Item.Id, s.Count)));
            Assert.Equal(new[] { ("log", 10) }, land.Team.Select(s => (s.Item.Id, s.Count)));
            Assert.Equal("bike", Assert.Single(land.TeamVehicles).Id);
            Assert.Equal(new[] { ("axe", 1), ("rope", 2) }, Db.Kit("sea").Personal.Select(s => (s.Item.Id, s.Count)));
            Assert.Equal(new[] { ("pickaxe", 1) }, Db.Kit("pipes").Personal.Select(s => (s.Item.Id, s.Count)));
            Assert.Equal(new[] { ("iron_ingot", 10) }, Db.Kit("pipes").Team.Select(s => (s.Item.Id, s.Count)));
            Assert.Equal(new[] { "bp_pipes", "bp_oil" }, Db.Kit("pipes").TeamBlueprints.Select(b => b.Id));
            Assert.DoesNotContain("come with Pneumatics", Db.Kit("pipes").Description);
        }

        [Fact]
        public void ThePipesKitGrantsPipesAndPumpBlueprints_AndTheShopDoesNotChargeForThem()
        {
            var pipes = Db.Kit("pipes");
            var bpPipes = Db.ShopItem("bp_pipes");
            var bpOil = Db.ShopItem("bp_oil");

            // Shift 1: Pipes kit grants both blueprints immediately, allows building pipes and oil_pump,
            // and trying to buy either in the shop returns AlreadyOwned without charging gold.
            var shift1 = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false, Draft = false, StartingKits = true });
            var host1 = shift1.AddPlayer("Ada")!;
            shift1.SetRank(host1, pipes.Rank);
            Assert.Equal(OpResult.Ok, Request(shift1, host1, SimRequest.SetKit(0, pipes.Index)));
            Assert.Equal(OpResult.Ok, Request(shift1, host1, SimRequest.StartRun(0)));
            Assert.True(shift1.OwnsBlueprint("bp_pipes"));
            Assert.True(shift1.OwnsBlueprint("bp_oil"));
            Assert.Contains(bpPipes, shift1.ShopOwned);
            Assert.Contains(bpOil, shift1.ShopOwned);

            shift1.Economy.AddLoot(2000);
            SimDriver.Teleport(host1, shift1.Map.PostOffice.ShopX + 1f, shift1.Map.PostOffice.ShopZ);
            SimDriver.StepTicks(shift1, 12);
            Assert.Equal(OpResult.AlreadyOwned, Request(shift1, host1, SimRequest.Buy(0, bpPipes.Index)));
            Assert.Equal(OpResult.AlreadyOwned, Request(shift1, host1, SimRequest.Buy(0, bpOil.Index)));
            Assert.Equal(2000, shift1.Economy.Wallet);

            // Can place both a pneumatic pipe and an oil pump on a seep in shift 1 without buying anything.
            Assert.True(shift1.Give(host1.Inventory, ItemStack.OfItem(Db.Item("iron_ingot"), 10)));
            Assert.True(shift1.Give(host1.Inventory, ItemStack.OfItem(Db.Item("glass"), 5)));
            var (sx, sz) = shift1.Map.OilSeeps[0];
            SimDriver.Teleport(host1, BuildRules.TileCentre(sx - 1), BuildRules.TileCentre(sz));
            SimDriver.StepTicks(shift1, 12);
            Assert.Equal(OpResult.Ok, Request(shift1, host1, SimRequest.PlaceConstruct(0, Db.Building("oil_pump").Index, sx, sz, 0)));
            Assert.Equal(OpResult.Ok, Request(shift1, host1, SimRequest.PlaceConstruct(0, Db.Building("pipe").Index, sx, sz + 1, 0)));

            // Shift 3 (when bp_pipes and bp_oil unlock on the counter): still owned, shop charges 0 gold.
            var shift3 = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false, Draft = false, StartingKits = true });
            var host3 = shift3.AddPlayer("Ada")!;
            shift3.SetRank(host3, pipes.Rank);
            shift3.SetPlaytest(host3, PlaytestFlags.None, 3);
            Assert.Equal(OpResult.Ok, Request(shift3, host3, SimRequest.SetKit(0, pipes.Index)));
            Assert.Equal(OpResult.Ok, Request(shift3, host3, SimRequest.StartRun(0)));
            Assert.Equal((RunPhase.Prep, 3), (shift3.Run.Phase, shift3.Run.Shift));
            shift3.Economy.AddLoot(2000);
            SimDriver.Teleport(host3, shift3.Map.PostOffice.ShopX + 1f, shift3.Map.PostOffice.ShopZ);
            SimDriver.StepTicks(shift3, 12);
            Assert.Equal(OpResult.AlreadyOwned, Request(shift3, host3, SimRequest.Buy(0, bpPipes.Index)));
            Assert.Equal(OpResult.AlreadyOwned, Request(shift3, host3, SimRequest.Buy(0, bpOil.Index)));
            Assert.Equal(2000, shift3.Economy.Wallet);

            // Control: without the Pipes kit in shift 3, the team does not own them and the shop charges normally.
            var land = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false, Draft = false, StartingKits = true });
            var hostLand = land.AddPlayer("Bo")!;
            land.SetPlaytest(hostLand, PlaytestFlags.None, 3);
            Assert.Equal(OpResult.Ok, Request(land, hostLand, SimRequest.StartRun(0)));
            Assert.False(land.OwnsBlueprint("bp_pipes"));
            Assert.False(land.OwnsBlueprint("bp_oil"));
            land.Economy.AddLoot(2000);
            SimDriver.Teleport(hostLand, land.Map.PostOffice.ShopX + 1f, land.Map.PostOffice.ShopZ);
            SimDriver.StepTicks(land, 12);
            Assert.Equal(OpResult.Ok, Request(land, hostLand, SimRequest.Buy(0, bpPipes.Index)));
            Assert.Equal(2000 - bpPipes.Price, land.Economy.Wallet);
            Assert.Equal(OpResult.Ok, Request(land, hostLand, SimRequest.Buy(0, bpOil.Index)));
            Assert.Equal(2000 - bpPipes.Price - bpOil.Price, land.Economy.Wallet);
        }

        [Fact]
        public void AKitIsPickedInTheLobby_UpToThePlayersRank()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 3, Raids = false, Draft = false, StartingKits = true });
            var ada = world.AddPlayer("Ada")!;
            Assert.Same(Db.DefaultKit, ada.Kit);
            Assert.Equal(OpResult.RankTooLow, Request(world, ada, SimRequest.SetKit(0, Db.Kit("sea").Index)));
            world.SetRank(ada, 2);
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.SetKit(0, Db.Kit("sea").Index)));
            Assert.Same(Db.Kit("sea"), ada.Kit);
            Assert.Equal(OpResult.RankTooLow, Request(world, ada, SimRequest.SetKit(0, Db.Kit("pipes").Index)));
            Assert.Equal(OpResult.BadRequest, Request(world, ada, SimRequest.SetKit(0, Db.Kits.Count)));
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.StartRun(0)));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            // Once the run has started the kit stays as it was.
            Assert.Equal(OpResult.WrongPhase, Request(world, ada, SimRequest.SetKit(0, Db.DefaultKit.Index)));
            Assert.Same(Db.Kit("sea"), ada.Kit);
        }

        [Fact]
        public void AsTheRunStarts_EachGetsTheirKit_AndTheTeamTheHosts()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 3, Raids = false, Draft = false, StartingKits = true });
            var ada = world.AddPlayer("Ada")!;
            var bo = world.AddPlayer("Bo")!;
            world.SetRank(bo, 2);
            Assert.Equal(OpResult.Ok, Request(world, bo, SimRequest.SetKit(0, Db.Kit("sea").Index)));
            Assert.Empty(ada.Inventory.Entries);
            Assert.Equal(OpResult.Ok, Request(world, ada, SimRequest.StartRun(0)));

            Assert.Equal((1, 4), (Count(ada.Inventory, "axe"), Count(ada.Inventory, "fiber")));
            Assert.Equal((1, 2, 0), (Count(bo.Inventory, "axe"), Count(bo.Inventory, "rope"), Count(bo.Inventory, "fiber")));
            // Ada is the host: her Land kit gives the team Logs in the chest by the Post Office and a Bike by the counter.
            Assert.Equal(10, Count(world.MapChests[0], "log"));
            var bike = Assert.Single(world.Vehicles);
            Assert.Equal("bike", bike.Def.Id);
            var given = world.Events.OfType<KitGivenEvent>().ToList();
            Assert.Equal(3, given.Count);
            Assert.Contains(given, e => e.Team && e.Player == ada.Id && e.Kit == Db.DefaultKit.Index);
            Assert.Contains(given, e => !e.Team && e.Player == bo.Id && e.Kit == Db.Kit("sea").Index);

            // Who joins in Prep gets their own on the way in; nothing more for the team.
            var cara = world.AddPlayer("Cara")!;
            Assert.Equal(1, Count(cara.Inventory, "axe"));
            Assert.Single(world.Vehicles);
            Assert.Equal(10, Count(world.MapChests[0], "log"));

            // Who loses the connection and comes back is not given it again.
            world.Disconnect(cara.Id);
            world.Step();
            world.Reconnect(cara);
            Assert.Equal(1, Count(cara.Inventory, "axe"));
        }

        [Fact]
        public void EveryRunHandsTheKitsOutAnew_AndWithoutKitsNothingIsGiven()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 3, Raids = false, Draft = false, StartingKits = true, QuickStart = true });
            var ada = world.AddPlayer("Ada")!;
            world.Step();
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.Equal(1, Count(ada.Inventory, "axe"));
            for (int i = 0; i < 3000 * 30 && world.Run.Phase != RunPhase.Lobby; i++) world.Step();
            for (int i = 0; i < 60 && world.Run.Phase != RunPhase.Delivery; i++) world.Step();
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.Equal(1, Count(ada.Inventory, "axe"));
            Assert.Single(world.Vehicles);

            var plain = new SimWorld(Db, new SimSettings { Seed = 3, Raids = false, Draft = false });
            var bo = plain.AddPlayer("Bo")!;
            Assert.Equal(OpResult.Ok, Request(plain, bo, SimRequest.StartRun(0)));
            Assert.Empty(bo.Inventory.Entries);
            Assert.Empty(plain.Vehicles);
            Assert.Empty(plain.MapChests[0].Entries);
        }
    }
}
