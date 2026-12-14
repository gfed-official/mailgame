using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Host restart-to-lobby (RequestKind.RestartRun): permissions, phase checks, mid-run state
    /// cleanup (perks, perk drops, constructs, belts, vehicles, shop, economy, raids, players,
    /// pause, away seats), host handover, settings retention, and clean fresh runs afterwards.
    /// </summary>
    public class RestartRunTests
    {
        private const int Tps = 30;
        private uint _mailId = 800000;

        private static SimWorld NewWorld(uint seed = 11, bool raids = true, bool generating = false, bool runEvents = false) =>
            new SimWorld(TestContent.Db, new SimSettings { Seed = seed, Raids = raids, Generating = generating, RunEvents = runEvents });

        private static void StartDelivery(SimWorld world, Player host)
        {
            if (world.Run.Phase == RunPhase.Lobby)
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            foreach (var p in world.Players)
                if (!p.Away) Assert.Equal(OpResult.Ok, SimDriver.Request(world, p, SimRequest.SetReady(0, true), keepEvents: true));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
        }

        private OpResult Deliver(SimWorld world, Player p, int value)
        {
            var dest = world.Map.Destinations[0];
            var item = TestContent.Mail("letter", dest.Address, _mailId++, world.Run.Shift);
            item.Value = (ushort)value;
            Assert.True(world.Give(p.Hotbar, ItemStack.OfMail(item)));
            SimDriver.Teleport(p, dest.MailboxX, dest.MailboxZ);
            SimDriver.StepTicks(world, 15);
            var entry = p.Hotbar.Entries.Last();
            return SimDriver.Request(world, p, SimRequest.Deliver(0, p.Hotbar.Id, entry.EntryId, dest.Id), keepEvents: true);
        }

        [Fact]
        public void RestartInLobby_IsRefusedWithWrongPhase()
        {
            var world = NewWorld();
            var host = world.AddPlayer("host")!;
            var guest = world.AddPlayer("guest")!;

            Assert.Equal(RunPhase.Lobby, world.Run.Phase);
            Assert.Equal(OpResult.WrongPhase, SimDriver.Request(world, host, SimRequest.RestartRun(0)));
            Assert.Equal(OpResult.WrongPhase, SimDriver.Request(world, guest, SimRequest.RestartRun(0)));
            Assert.Equal(RunPhase.Lobby, world.Run.Phase);
        }

        [Fact]
        public void NonHostRestartMidRun_IsRefusedWithNotHost_AndRunContinuesUntouched()
        {
            var world = NewWorld(raids: false);
            var host = world.AddPlayer("host")!;
            var guest = world.AddPlayer("guest")!;

            // In Prep
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            var perk = world.Content.Perk("postal_sprint");
            Assert.Equal(OpResult.Ok, world.GrantPerk(host, perk));
            world.SpawnPerkDrop(world.Content.Perk("long_legs"), 24f, 28f);

            Assert.Equal(OpResult.NotHost, SimDriver.Request(world, guest, SimRequest.RestartRun(0)));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            Assert.Single(host.Perks);
            Assert.Single(world.PerkDrops);

            // In Delivery
            StartDelivery(world, host);
            world.SpawnPerkDrop(world.Content.Perk("long_legs"), 24f, 28f);
            Assert.Equal(OpResult.Ok, Deliver(world, host, 250));
            int walletBefore = world.Economy.Wallet;
            uint endBefore = world.Run.PhaseEndTick;

            Assert.Equal(OpResult.NotHost, SimDriver.Request(world, guest, SimRequest.RestartRun(0)));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            Assert.Equal(walletBefore, world.Economy.Wallet);
            Assert.Equal(endBefore, world.Run.PhaseEndTick);
            Assert.Single(host.Perks);
            Assert.Single(world.PerkDrops);
        }

        [Fact]
        public void HostRestartFromPrep_ReturnsToLobby_KeepsSettings_AndWipesRunState()
        {
            var world = NewWorld(seed: 19, raids: false);
            var host = world.AddPlayer("host")!;
            var guest = world.AddPlayer("guest")!;
            world.SetRank(host, 20);
            world.SetPlaytest(host, PlaytestFlags.None, startWallet: 5000);

            // Configure lobby settings: Small Island, seed 4242, two stamps, kits, looks.
            int smallIslandIdx = 1; // WorldChoices: test_street, small_island, large_island
            Assert.Equal(WorldGenerator.SmallIsland, SimWorld.WorldChoices[smallIslandIdx]);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetWorld(0, smallIslandIdx, 4242u)));
            byte stamps = (byte)((1 << world.Content.Stamps[0].Index) | (1 << world.Content.Stamps[1].Index));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetStamps(0, stamps)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, guest, SimRequest.SetKit(0, 0)));

            // Start run -> Prep.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            Assert.Equal(5000, world.Economy.Wallet);

            // Accumulate Prep state: perks, ground perk drop, shop blueprint + backpack, construct, ready flag, open container.
            Assert.Equal(OpResult.Ok, world.GrantPerk(host, world.Content.Perk("postal_sprint")));
            Assert.Equal(OpResult.Ok, world.GrantPerk(host, world.Content.Perk("union_rep")));
            world.SpawnPerkDrop(world.Content.Perk("long_legs"), host.Move.X + 8f, host.Move.Z);

            var backpackShop = world.Content.ShopItems.First(s => s.Kind == ShopKind.Backpack);
            SimDriver.Teleport(host, world.Map.PostOffice.ShopX, world.Map.PostOffice.ShopZ);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Buy(0, backpackShop.Index)));
            Assert.True(host.HasBackpack);
            Assert.NotEmpty(world.ShopSpecials);

            var wall = world.Content.Buildings.First(b => b.Id == "wall_wood");
            world.PutUp(wall, (int)(host.Move.X / 2f) + 2, (int)(host.Move.Z / 2f));
            Assert.Single(world.Constructs.All);

            SimDriver.Teleport(guest, world.Map.PostOffice.IntakeX, world.Map.PostOffice.IntakeZ);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, guest, SimRequest.Open(0, world.Intake.Id)));
            Assert.Equal(world.Intake.Id, guest.OpenContainer);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, guest, SimRequest.SetReady(0, true)));
            Assert.True(guest.Ready);

            // Host restarts mid-Prep.
            world.Events.Clear();
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RestartRun(0), keepEvents: true));

            // Phase and lobby settings preserved.
            Assert.Equal(RunPhase.Lobby, world.Run.Phase);
            Assert.Equal(WorldGenerator.SmallIsland, world.Map.Id);
            Assert.Equal(4242u, world.Settings.Seed);
            Assert.Equal(stamps, world.Stamps);
            Assert.Equal(RunMode.Normal, world.Run.Mode);
            Assert.Equal(host.Id, world.Run.Host);
            Assert.Equal(2, world.Players.Count);
            Assert.Equal(0u, world.Run.PhaseEndTick);
            Assert.Equal(1, world.Run.Shift);
            Assert.Equal(0, world.Run.Quota);

            // Run state completely wiped.
            Assert.Equal(0, world.Economy.Wallet);
            Assert.Empty(world.TeamPerks);
            Assert.Empty(host.Perks);
            Assert.Empty(guest.Perks);
            Assert.Empty(world.PerkDrops);
            Assert.Empty(world.Constructs.All);
            Assert.Empty(world.ShopSpecials);
            Assert.Empty(world.ShopOwned);
            Assert.False(host.HasBackpack);
            Assert.False(guest.Ready);
            Assert.Equal(0u, guest.OpenContainer);
            Assert.Null(world.LastForecast);
            Assert.Null(world.LastMailForecast);
            Assert.Single(world.Events.OfType<PhaseChangedEvent>(), e => e.Phase == RunPhase.Lobby);
        }

        [Fact]
        public void HostRestartFromDelivery_WipesBeltsRaidEdgesVehiclesBagsLootHealthSlingAwayAndPause()
        {
            var world = NewWorld(seed: 31, raids: true, runEvents: true);
            var host = world.AddPlayer("host")!;
            var guest = world.AddPlayer("guest")!;
            var awayGuest = world.AddPlayer("away")!;
            world.SetPlaytest(host, PlaytestFlags.None, startShift: 2, startWallet: 2000);

            StartDelivery(world, host);
            Assert.Equal((RunPhase.Delivery, 2), (world.Run.Phase, world.Run.Shift));

            // Raid edges were scheduled for shift 2 even while Raid == None.
            Assert.True(world.RaidEdgeA >= 0);

            // Build a conveyor belt and put a piece of mail on it (tests ClearConstructs-before-ClearMail ordering!).
            var beltDef = world.Content.Buildings.First(b => b.Id == "belt_mk1");
            world.PutUp(beltDef, 14, 14, rotation: 0);
            world.Step();
            var beltMail = TestContent.Mail("letter", world.Map.Destinations[0].Address, _mailId++, 2);
            var seg = world.Belts.SegmentByHead(14 * world.Map.Cols + 14);
            Assert.NotNull(seg);
            Assert.True(world.PutOnBelt(seg!, beltMail));
            Assert.Equal(1, world.Belts.ItemCount);

            // Spawn a vehicle and mount it, move far away, load slingshot, injure player and start berry heal.
            var bike = world.AddVehicle(world.Content.Vehicles[0], host.Id)!;
            SimDriver.Teleport(host, bike.X, bike.Z);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Mount(0, bike.Id.Value)));
            Assert.True(host.Move.Riding);
            host.Move.X = 50f;
            host.Move.Z = 30f;
            host.SlingLoaded = 4;
            host.Hp = 35f;
            host.HealPool = 20f;
            host.HealPerTick = 1f;
            host.RepairOwed = 5f;
            host.RepairPaid[1] = 0.5f;

            // Kill guest (creates death bag + RespawnTick) and disconnect awayGuest (creates away grace seat).
            Assert.True(world.Give(guest.Inventory, ItemStack.OfMail(TestContent.Mail("letter", world.Map.Destinations[0].Address, _mailId++, 2))));
            world.DamagePlayer(guest, 999f);
            Assert.True(guest.Dead);
            Assert.NotEmpty(world.Bags);

            Assert.True(world.Disconnect(awayGuest.Id));
            Assert.True(awayGuest.Away);

            // Spawn enemy, damage PO, drop loot and perk drop, deliver mail to move wallet & stats.
            var raider = world.SpawnEnemy(world.Content.Enemy("barbarian"), 30f, 28f)!;
            world.DamageEnemy(raider, 9999f, host); // spawns loot + possibly perk drop
            world.SpawnEnemy(world.Content.Enemy("barbarian"), 32f, 28f); // living enemy
            world.SpawnPerkDrop(world.Content.Perk("postal_sprint"), 34f, 28f);
            world.DamagePostOffice(200f);
            Assert.True(world.PostOfficeHp < world.PostOfficeMaxHp);

            // Step a few ticks so Delivery spawns mail into Intake as well.
            SimDriver.StepTicks(world, 60);
            Assert.NotEmpty(world.Enemies);

            // Host restarts mid-Delivery!
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RestartRun(0)));

            // Verify every single run field is wiped cleanly.
            Assert.Equal(RunPhase.Lobby, world.Run.Phase);
            Assert.Equal(1, world.Run.Shift);
            Assert.Equal(1, world.Run.FirstShift);
            Assert.Equal(0, world.Run.Quota);
            Assert.Equal(0u, world.Run.PhaseEndTick);
            Assert.Equal(RunOutcome.None, world.Run.Outcome);
            Assert.Null(world.Run.LastSummary);
            Assert.Null(world.Run.Results);

            // Belt mail did NOT leak back into Intake or Spawner backlog!
            Assert.Equal(0, world.Intake.EntryCount);
            Assert.Equal(0, world.Spawner.BacklogCount);
            Assert.Equal(0, world.Belts.ItemCount);
            Assert.Empty(world.Constructs.All);
            Assert.Empty(world.Vehicles);

            // Combat / raid / drops / PO wiped cleanly (including pre-warning RaidEdgeA/B!).
            Assert.Empty(world.Enemies);
            Assert.Empty(world.Shots);
            Assert.Empty(world.Loot);
            Assert.Empty(world.PerkDrops);
            Assert.Empty(world.Bags);
            Assert.Equal(RaidState.None, world.Raid);
            Assert.Equal(-1, world.RaidEdgeA);
            Assert.Equal(-1, world.RaidEdgeB);
            Assert.Equal(0u, world.RaidTick);
            Assert.Equal(0u, world.RaidStartTick);
            Assert.Equal(world.PostOfficeMaxHp, world.PostOfficeHp);
            Assert.Equal((ushort)0, world.LiveEvents);
            Assert.Equal(-1, world.FestivalStreet);

            // Away player removed; remaining players revived, full HP, dismounted, back at spawn pad, zero run counters.
            Assert.Equal(2, world.Players.Count);
            Assert.Null(world.GetPlayer(awayGuest.Id));
            foreach (var p in world.Players)
            {
                Assert.False(p.Dead);
                Assert.False(p.Away);
                Assert.False(p.Move.Riding);
                Assert.False(p.Move.Becalmed);
                Assert.Equal(p.MaxHp, p.Hp);
                Assert.Equal(0f, p.HealPool);
                Assert.Equal(0, p.SlingLoaded);
                Assert.Equal(0f, p.RepairOwed);
                Assert.Empty(p.RepairPaid);
                Assert.Equal(0, p.Hotbar.EntryCount);
                Assert.Equal(0, p.Inventory.EntryCount);
                Assert.Equal(0, p.Backpack.EntryCount);
                Assert.False(p.HasBackpack);
                Assert.Equal(0, p.Deliveries);
                Assert.Equal(0, p.Kills);
                Assert.Equal(0, p.Damage);
                Assert.Equal(0, p.Built);
                world.Map.PostOffice.Seat(p.Slot, out float sx, out float sz);
                Assert.Equal(sx, p.Move.X, 3);
                Assert.Equal(sz, p.Move.Z, 3);
            }
        }

        [Fact]
        public void SoloPausedHost_CanRestartDirectlyWhilePaused_AndUnpausesIntoLobby()
        {
            var world = NewWorld(raids: false);
            var host = world.AddPlayer("host")!;
            StartDelivery(world, host);

            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetPaused(0, true)));
            Assert.True(world.Paused);

            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RestartRun(0)));
            Assert.False(world.Paused);
            Assert.Equal(RunPhase.Lobby, world.Run.Phase);
            uint tickAfter = world.Tick;
            world.Step();
            Assert.Equal(tickAfter + 1, world.Tick);
        }

        [Fact]
        public void HostRestartWorksFromGeneratingPaydayAndResults_AndPreservesPracticeMode()
        {
            // Generating -> Lobby
            var genWorld = NewWorld(generating: true, raids: false);
            var host = genWorld.AddPlayer("host")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(genWorld, host, SimRequest.SetWorld(0, 0, 0, RunMode.Practice)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(genWorld, host, SimRequest.StartRun(0)));
            Assert.Equal(RunPhase.Generating, genWorld.Run.Phase);
            Assert.Equal(OpResult.Ok, SimDriver.Request(genWorld, host, SimRequest.RestartRun(0)));
            Assert.Equal(RunPhase.Lobby, genWorld.Run.Phase);
            Assert.Equal(RunMode.Practice, genWorld.Run.Mode);

            // Payday -> Lobby
            var paydayWorld = NewWorld(raids: false);
            var host2 = paydayWorld.AddPlayer("host")!;
            StartDelivery(paydayWorld, host2);
            SimDriver.RunUntil(paydayWorld, () => paydayWorld.Run.Phase == RunPhase.Payday, 241);
            Assert.Equal(OpResult.Ok, SimDriver.Request(paydayWorld, host2, SimRequest.RestartRun(0)));
            Assert.Equal(RunPhase.Lobby, paydayWorld.Run.Phase);
            Assert.Null(paydayWorld.Run.LastSummary);

            // Results -> Lobby
            StartDelivery(paydayWorld, host2);
            SimDriver.RunUntil(paydayWorld, () => paydayWorld.Run.Phase == RunPhase.Results, 265);
            Assert.Equal(OpResult.Ok, SimDriver.Request(paydayWorld, host2, SimRequest.RestartRun(0)));
            Assert.Equal(RunPhase.Lobby, paydayWorld.Run.Phase);
            Assert.Null(paydayWorld.Run.Results);
        }

        [Fact]
        public void HostHandover_NewHostCanRestart_AndOldHostCannot()
        {
            var world = NewWorld(raids: false);
            var first = world.AddPlayer("first", account: 1001)!;
            var second = world.AddPlayer("second", account: 1002)!;
            Assert.Equal(first.Id, world.Run.Host);

            StartDelivery(world, first);

            // First host disconnects -> second becomes host immediately.
            Assert.True(world.Disconnect(first.Id));
            Assert.Equal(second.Id, world.Run.Host);

            // First reconnects: second remains host (longest continuously present), first cannot restart.
            world.Reconnect(first);
            Assert.Equal(second.Id, world.Run.Host);
            Assert.Equal(OpResult.NotHost, SimDriver.Request(world, first, SimRequest.RestartRun(0)));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);

            // New host restarts cleanly.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, second, SimRequest.RestartRun(0)));
            Assert.Equal(RunPhase.Lobby, world.Run.Phase);
            Assert.Equal(second.Id, world.Run.Host);
        }

        [Fact]
        public void FreshRunAfterMidRunRestart_MatchesFreshWorldCleanly()
        {
            // World A: dirty mid-run state, then host restarts and starts run 2.
            var dirty = NewWorld(seed: 55, raids: false);
            var hostA = dirty.AddPlayer("host")!;
            byte stampMask = (byte)(1 << dirty.Content.Stamps[0].Index);
            Assert.Equal(OpResult.Ok, SimDriver.Request(dirty, hostA, SimRequest.SetStamps(0, stampMask)));
            StartDelivery(dirty, hostA);
            Assert.Equal(OpResult.Ok, Deliver(dirty, hostA, 400));
            Assert.Equal(OpResult.Ok, dirty.GrantPerk(hostA, dirty.Content.Perk("postal_sprint")));
            dirty.SpawnPerkDrop(dirty.Content.Perk("long_legs"), 24f, 28f);
            SimDriver.StepTicks(dirty, 30 * Tps);

            // Restart mid-Delivery back to Lobby.
            Assert.Equal(OpResult.Ok, SimDriver.Request(dirty, hostA, SimRequest.RestartRun(0)));
            Assert.Equal(RunPhase.Lobby, dirty.Run.Phase);

            // World B: completely fresh world with the same seed and stamps.
            var fresh = NewWorld(seed: 55, raids: false);
            var hostB = fresh.AddPlayer("host")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(fresh, hostB, SimRequest.SetStamps(0, stampMask)));

            // Start both runs and step 60 s of Delivery.
            StartDelivery(dirty, hostA);
            StartDelivery(fresh, hostB);

            Assert.Equal(fresh.Run.Shift, dirty.Run.Shift);
            Assert.Equal(fresh.Run.Quota, dirty.Run.Quota);
            Assert.Equal(fresh.Stamps, dirty.Stamps);
            Assert.Equal(fresh.Economy.Wallet, dirty.Economy.Wallet);
            Assert.Equal(fresh.Economy.Complaint, dirty.Economy.Complaint);
            Assert.Equal(fresh.TeamPerks.Count, dirty.TeamPerks.Count);
            Assert.Equal(hostB.Perks.Count, hostA.Perks.Count);
            Assert.Equal(fresh.PerkDrops.Count, dirty.PerkDrops.Count);
            Assert.Equal(fresh.PerkDryKills, dirty.PerkDryKills);
            Assert.Equal(fresh.Constructs.All.Count, dirty.Constructs.All.Count);
            Assert.Equal(fresh.Vehicles.Count, dirty.Vehicles.Count);
            Assert.Equal(fresh.ShopOwned.Count, dirty.ShopOwned.Count);
            Assert.Equal(fresh.ShopSpecials.Select(s => s.Id), dirty.ShopSpecials.Select(s => s.Id));

            SimDriver.StepTicks(dirty, 60 * Tps);
            SimDriver.StepTicks(fresh, 60 * Tps);

            static List<(ushort Kind, uint Address, int Count, byte Flags)> MailSig(SimWorld w) =>
                w.Intake.Entries.OrderBy(e => e.EntryId)
                    .Select(e => (e.Stack.DefIndex, e.Stack.Address.Key, e.Stack.Count, e.Stack.Mail[0].Flags))
                    .ToList();

            Assert.NotEmpty(MailSig(fresh));
            Assert.Equal(MailSig(fresh), MailSig(dirty));

            // Perk drop RNG sequence also matches identically after the mid-run restart.
            static List<string> DropSeq(SimWorld w, Player p)
            {
                SimDriver.Teleport(p, 6f, 28f);
                var drops = new List<string>();
                for (int i = 0; i < 40; i++)
                {
                    int before = w.PerkDrops.Count;
                    var e = w.SpawnEnemy(w.Content.Enemy("tank"), 30f, 28f)!;
                    w.DamageEnemy(e, 99999f, p);
                    if (w.PerkDrops.Count > before) drops.Add(w.PerkDrops[^1].Perk!.Id);
                }
                return drops;
            }

            var freshDrops = DropSeq(fresh, hostB);
            var restartedDrops = DropSeq(dirty, hostA);
            Assert.NotEmpty(freshDrops);
            Assert.Equal(freshDrops, restartedDrops);
        }
    }
}
