using System;
using System.IO;
using System.Linq;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Story ML-51b — Quick Hands server minimum delivery interval floor (2 ticks, bounded by the
    /// carrier's own effective InsertHold in ticks so honest clients are never refused).
    /// </summary>
    public class QuickHandsIntervalFloorTests
    {
        private static ContentDb Db => TestContent.Db;

        private static SimWorld StartDeliveryWorld(ContentDb content, int quickHandsStacks, uint seed)
        {
            var world = new SimWorld(content, new SimSettings { Seed = seed, Raids = false });
            var host = world.AddPlayer("Ada")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0), keepEvents: true));
            var quickHands = content.Perk("quick_hands");
            for (int i = 0; i < quickHandsStacks; i++)
                Assert.Equal(OpResult.Ok, world.GrantPerk(host, quickHands));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true), keepEvents: true));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            return world;
        }

        /// <summary>
        /// Measures the server's observable minimum delivery interval in ticks through
        /// <see cref="RequestKind.Deliver"/>: delivers once, verifies same-tick (0 ticks) and every
        /// earlier tick return <see cref="OpResult.TooFast"/>, and returns the exact tick delta at
        /// which the second delivery first returns <see cref="OpResult.Ok"/>.
        /// </summary>
        private static uint MeasureServerMinDeliverIntervalTicks(ContentDb content, int quickHandsStacks, uint seed)
        {
            var world = StartDeliveryWorld(content, quickHandsStacks, seed);
            var player = world.Players[0];
            var dest = world.Map.Destinations[0];

            SimDriver.Teleport(player, dest.MailboxX, dest.MailboxZ);
            SimDriver.StepTicks(world, 2);

            // Put one letter in Hotbar and a second in Inventory so they remain separate stacks.
            var first = TestContent.Mail("letter", dest.Address, 951001, world.Run.Shift);
            var second = TestContent.Mail("letter", dest.Address, 951002, world.Run.Shift);
            Assert.True(world.Give(player.Hotbar, ItemStack.OfMail(first)));
            Assert.True(world.Give(player.Inventory, ItemStack.OfMail(second)));
            var firstEntry = player.Hotbar.Entries.Single();
            var secondEntry = player.Inventory.Entries.Single();

            // Submit both on the same tick (delta = 0): first succeeds, second must be TooFast.
            world.Events.Clear();
            world.Submit(player.Id, SimRequest.Deliver(101, player.Hotbar.Id, firstEntry.EntryId, dest.Id));
            world.Submit(player.Id, SimRequest.Deliver(102, player.Inventory.Id, secondEntry.EntryId, dest.Id));
            world.Step();
            var firstResult = world.Events.OfType<RequestResultEvent>().Single(e => e.RequestId == 101).Result;
            var sameTickResult = world.Events.OfType<RequestResultEvent>().Single(e => e.RequestId == 102).Result;
            Assert.Equal(OpResult.Ok, firstResult);
            Assert.Equal(OpResult.TooFast, sameTickResult);

            // Retry the unconsumed second stack on each subsequent tick until the server accepts it.
            for (uint elapsed = 1; elapsed <= 30; elapsed++)
            {
                var res = SimDriver.Request(world, player, SimRequest.Deliver(0, player.Inventory.Id, secondEntry.EntryId, dest.Id));
                if (res == OpResult.Ok) return elapsed;
                Assert.Equal(OpResult.TooFast, res);
            }

            throw new Xunit.Sdk.XunitException($"Second delivery was still refused after 30 ticks for {quickHandsStacks} stacks.");
        }

        private static float EffectiveMinInsertHold(ContentDb content, int quickHandsStacks)
        {
            float baseHold = 0.4f;
            foreach (var t in content.DestinationTypes) baseHold = Math.Min(baseHold, t.ManualInsertHold);
            var sheet = new StatSheet();
            var perk = content.Perk("quick_hands");
            for (int i = 0; i < quickHandsStacks; i++) sheet.Apply(perk);
            return sheet.Resolve(Stat.InsertHold, baseHold);
        }

        private static ContentDb ContentWithManualInsertHold(string holdLiteral)
        {
            string root = DirectoryContentSource.FindContentRoot(AppContext.BaseDirectory)!;
            var source = new MemoryContentSource();
            foreach (string file in Directory.GetFiles(root, "*.json", SearchOption.AllDirectories))
                source.Files[Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')] = File.ReadAllText(file);
            source.Files["mail/destinations.json"] = source.Files["mail/destinations.json"]
                .Replace("\"manualInsertHold\": 0.4", $"\"manualInsertHold\": {holdLiteral}");
            return ContentDb.Load(source);
        }

        [Theory]
        [InlineData(0, 9u)]
        [InlineData(4, 3u)]
        [InlineData(100, 2u)]
        public void ServerMinDeliverInterval_AtZeroFourAndHundredStacks_MatchesExpectedAndRespectsHonestClientBound(
            int quickHandsStacks, uint expectedTicks)
        {
            uint observed = MeasureServerMinDeliverIntervalTicks(Db, quickHandsStacks, seed: 510u + (uint)quickHandsStacks);
            double holdSeconds = EffectiveMinInsertHold(Db, quickHandsStacks);
            uint holdTicks = (uint)Math.Floor(holdSeconds * SimConstants.TickRate);

            Assert.Equal(expectedTicks, observed);
            Assert.True(observed >= 1u, $"interval {observed} must always be >= 1 tick");
            Assert.True(observed <= holdTicks,
                $"interval {observed} ticks exceeded carrier InsertHold ({holdSeconds:F4} s = {holdTicks} floor ticks)");
            if (quickHandsStacks == 100)
                Assert.True(observed >= StatCurves.MinDeliverIntervalFloorTicks,
                    $"100-stack interval {observed} must be >= {StatCurves.MinDeliverIntervalFloorTicks} ticks");
        }

        [Fact]
        public void ServerMinDeliverInterval_WithShortCustomHold_StaysAtLeastOneTickAndNeverExceedsHoldTicks()
        {
            // Base hold 0.05 s (hold - 0.1 <= 0, floor(0.05 * 30) = 1 tick): floor caps to 1 tick so
            // an honest client holding 0.05 s is never refused, while same-tick spam is still blocked.
            var shortHoldDb = ContentWithManualInsertHold("0.05");
            uint observed = MeasureServerMinDeliverIntervalTicks(shortHoldDb, quickHandsStacks: 0, seed: 519u);

            double holdSeconds = EffectiveMinInsertHold(shortHoldDb, quickHandsStacks: 0);
            uint holdTicks = (uint)Math.Floor(holdSeconds * SimConstants.TickRate);
            Assert.Equal(1u, holdTicks);
            Assert.Equal(1u, observed);
            Assert.True(observed >= 1u && observed <= holdTicks);
        }

        [Collection(ZeroAllocationCollection.Name)]
        public class ZeroAllocation
        {
            [Fact]
            public void StatCurves_MinDeliverIntervalTicks_MatchesQuickHandsCurveAndShortHoldEdgeCases()
            {
                // 0, 4, and 100 stacks of Quick Hands over the default 0.4 s base hold.
                Assert.Equal(9u, StatCurves.MinDeliverIntervalTicks(EffectiveMinInsertHold(Db, 0)));
                Assert.Equal(3u, StatCurves.MinDeliverIntervalTicks(EffectiveMinInsertHold(Db, 4)));
                Assert.Equal(2u, StatCurves.MinDeliverIntervalTicks(EffectiveMinInsertHold(Db, 100)));

                // Across 0..500 Quick Hands stacks: monotonically non-increasing, always >= 2 ticks and <= floor(hold * TickRate).
                var perk = Db.Perk("quick_hands");
                var sheet = new StatSheet();
                uint prev = StatCurves.MinDeliverIntervalTicks(sheet.Resolve(Stat.InsertHold, 0.4f));
                for (int n = 1; n <= 500; n++)
                {
                    sheet.Apply(perk);
                    double hold = sheet.Resolve(Stat.InsertHold, 0.4f);
                    uint cur = StatCurves.MinDeliverIntervalTicks(hold);
                    uint holdTicks = (uint)Math.Floor(hold * SimConstants.TickRate);
                    Assert.True(cur <= prev, $"interval rose at {n} stacks: {prev} -> {cur}");
                    Assert.True(cur >= StatCurves.MinDeliverIntervalFloorTicks, $"interval {cur} < floor at {n} stacks");
                    Assert.True(cur <= holdTicks, $"interval {cur} > holdTicks {holdTicks} at {n} stacks");
                    prev = cur;
                }

                // Holds so short that hold - 0.1 <= 0: result is always >= 1 and <= hold ticks (when holdTicks >= 1).
                var shortHolds = new (double HoldSeconds, uint ExpectedTicks)[]
                {
                    (0.10, 2u),   // hold - 0.1 == 0; holdTicks = 3 -> floor 2
                    (0.09, 2u),   // hold - 0.1 < 0;  holdTicks = 2 -> floor 2
                    (0.067, 2u),  // hold - 0.1 < 0;  holdTicks = 2 -> floor 2
                    (0.06, 1u),   // hold - 0.1 < 0;  holdTicks = 1 -> capped to 1 for honest clients
                    (0.05, 1u),   // hold - 0.1 < 0;  holdTicks = 1 -> capped to 1
                };
                foreach (var (hold, expected) in shortHolds)
                {
                    Assert.True(hold - StatCurves.DeliverNetworkSlackSeconds <= 0.0);
                    uint actual = StatCurves.MinDeliverIntervalTicks(hold);
                    uint holdTicks = (uint)Math.Floor(hold * SimConstants.TickRate);
                    Assert.Equal(expected, actual);
                    Assert.True(actual >= 1u && actual <= holdTicks,
                        $"hold={hold}: actual={actual} not in [1, {holdTicks}]");
                }

                // Sub-tick / zero / invalid holds still never drop below 1 tick.
                foreach (double tiny in new[] { 0.02, 0.0, -0.1, double.NaN })
                    Assert.Equal(1u, StatCurves.MinDeliverIntervalTicks(tiny));

                // Pure helper allocates zero bytes.
                _ = StatCurves.MinDeliverIntervalTicks(0.1234);
                long before = GC.GetAllocatedBytesForCurrentThread();
                uint acc = 0;
                for (int i = 0; i < 1000; i++)
                    acc += StatCurves.MinDeliverIntervalTicks(0.05 + i * 0.001);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.True(acc > 0u);
                Assert.Equal(0L, allocated);
            }
        }
    }
}
