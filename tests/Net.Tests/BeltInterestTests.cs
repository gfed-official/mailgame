using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Doc 06 §4.1 for belts: a segment's events go only to a client with part of it within 150 m of
    /// its carrier, and one that comes within it is sent whole (design choice 196).
    /// </summary>
    public class BeltInterestTests
    {
        [Fact]
        public void ASegmentBuiltNow_IsInInterestAtOnce_SoWhatGoesOnItIsSeen()
        {
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 3, QuickStart = true, Raids = false }, hub);
            var client = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            for (int t = 0; t < 30 * 2; t++) { client.Tick(); server.Tick(); }
            var w = server.World;
            var belt = Shared.Content.Building("belt_mk1");
            // Mid-way between two looks, three belts by the Post Office, and a letter on them the tick they are a segment.
            while (w.Tick % 15 != 7) { client.Tick(); server.Tick(); }
            for (int x = 12; x < 15; x++) w.PutUp(belt, x, 12, 0);
            client.Tick(); server.Tick();
            var seg = w.Belts.SegmentAt(12, 12)!;
            var to = w.Map.Destinations[0];
            Assert.True(w.PutOnBelt(seg, TestMail.Letter(Shared.Content, to.Address, 960001, w.Run.Shift)));
            for (int t = 0; t < 5; t++) { client.Tick(); server.Tick(); }
            var mine = client.World!.Belts.SegmentAt(12, 12);
            Assert.NotNull(mine);
            Assert.Contains(mine!.Items, it => it.Mail.Id == 960001);
        }

        private static float Distance(SimWorld w, Sim.Automation.BeltSegment s, float x, float z) =>
            s.Tiles.Min(t =>
            {
                float x0 = t % w.Map.Cols * SimConstants.TileSize, z0 = t / w.Map.Cols * SimConstants.TileSize;
                float dx = Math.Max(0f, Math.Max(x0 - x, x - (x0 + SimConstants.TileSize))), dz = Math.Max(0f, Math.Max(z0 - z, z - (z0 + SimConstants.TileSize)));
                return MathF.Sqrt(dx * dx + dz * dz);
            });

        [Fact]
        public void AFarRingsEventsAreNotSent_AndComingNearSendsItWhole()
        {
            Assert.True(FactoryPreset.TryParse("1500:3000", out var factory));
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 1, MapId = LargeIslandGenerator.LargeIsland, QuickStart = true, Raids = false, Factory = factory }, hub);
            var client = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            var checksums = new HashSet<int>();
            var states = new List<int>();
            client.EventReceived += ev =>
            {
                if (ev is BeltChecksumEvent c) checksums.Add(c.Y * server.World.Map.Cols + c.X);
                if (ev is BeltStateEvent s) states.Add(s.Y * server.World.Map.Cols + s.X);
            };
            for (int t = 0; t < 30 * 5; t++) { client.Tick(); server.Tick(); }
            var w = server.World;
            var me = w.Players.Single();
            var rings = w.Belts.Segments.Where(s => s.Next == s).ToList();
            var near = rings.Where(r => Distance(w, r, me.Move.X, me.Move.Z) <= ServerRuntime.InterestMetres - 10).ToList();
            var far = rings.Where(r => Distance(w, r, me.Move.X, me.Move.Z) > ServerRuntime.InterestMetres + 10).ToList();
            Assert.NotEmpty(near);
            Assert.NotEmpty(far);
            checksums.Clear();
            for (int t = 0; t < 30 * 4; t++) { client.Tick(); server.Tick(); }
            // Every 2 s each segment's checksum: the near ones came, no far one did.
            Assert.All(near, r => Assert.Contains(r.Head, checksums));
            Assert.All(far, r => Assert.DoesNotContain(r.Head, checksums));

            // Put the carrier by a far ring: within half a second its whole state comes, and the mirror is the server's.
            var target = far[0];
            int tile = target.Tiles[0];
            me.Move.X = (tile % w.Map.Cols + 0.5f) * SimConstants.TileSize;
            me.Move.Z = (tile / w.Map.Cols + 0.5f) * SimConstants.TileSize - 6f;
            states.Clear();
            for (int t = 0; t < 30; t++) { client.Tick(); server.Tick(); }
            Assert.Contains(target.Head, states);
            var mirror = client.World!.Belts.SegmentByHead(target.Head)!;
            Assert.Equal(target.Items.Count, mirror.Items.Count);
            Assert.Equal(target.Items.Select(i => i.Mail.Id).OrderBy(i => i), mirror.Items.Select(i => i.Mail.Id).OrderBy(i => i));
            for (int t = 0; t < 30 * 4; t++) { client.Tick(); server.Tick(); }
            Assert.Equal(0, client.ContainerDesyncs);
            Assert.Equal(0, client.BeltResyncsRequested);
        }

        [Fact]
        public void ManyRingsComingNearAtOnce_GoWholeOverSeveralLooks_EachBeforeAnyOfItsEvents()
        {
            // Design choice 200: the one-second spike of N26 was every ring of a factory sent whole in one look.
            Assert.True(FactoryPreset.TryParse("1500:3000", out var factory));
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 1, MapId = LargeIslandGenerator.LargeIsland, QuickStart = true, Raids = false, Factory = factory }, hub);
            var client = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            var w = server.World;
            int cols = 0;
            var stateTicks = new Dictionary<int, uint>();
            var lettersAtTick = new Dictionary<uint, int>();
            var eventBeforeState = new List<int>();
            client.EventReceived += ev =>
            {
                if (ev is BeltStateEvent s)
                {
                    int head = s.Y * cols + s.X;
                    stateTicks.TryAdd(head, w.Tick);
                    lettersAtTick[w.Tick] = lettersAtTick.GetValueOrDefault(w.Tick) + s.Items.Count;
                }
                if (ev is BeltChecksumEvent c && !stateTicks.ContainsKey(c.Y * cols + c.X)) eventBeforeState.Add(c.Y * cols + c.X);
            };
            for (int t = 0; t < 30 * 5; t++) { client.Tick(); server.Tick(); }
            cols = w.Map.Cols;
            var me = w.Players.Single();
            var rings = w.Belts.Segments.Where(s => s.Next == s).ToList();
            var far = rings.Where(r => Distance(w, r, me.Move.X, me.Move.Z) > ServerRuntime.InterestMetres + 10).ToList();
            // Stand where the most far rings are near.
            var spot = far.Select(r => r.Tiles[0]).OrderByDescending(t => far.Count(o => Distance(w, o, (t % cols + 0.5f) * SimConstants.TileSize, (t / cols + 0.5f) * SimConstants.TileSize) < 60)).First();
            me.Move.X = (spot % cols + 0.5f) * SimConstants.TileSize;
            me.Move.Z = (spot / cols + 0.5f) * SimConstants.TileSize - 6f;
            var coming = far.Where(r => Distance(w, r, me.Move.X, me.Move.Z) <= ServerRuntime.InterestMetres - 10).ToList();
            Assert.True(coming.Sum(r => r.Items.Count) > 3 * 64, $"only {coming.Sum(r => r.Items.Count)} letters come near");
            stateTicks.Clear();
            lettersAtTick.Clear();
            eventBeforeState.Clear();
            uint from = w.Tick;
            for (int t = 0; t < 30 * 30; t++) { client.Tick(); server.Tick(); }
            // The nearest first: a ring nearer than another came no later, and the nearest at the first look.
            var byDistance = coming.OrderBy(r => Distance(w, r, me.Move.X, me.Move.Z)).ToList();
            Assert.True(stateTicks[byDistance[0].Head] <= from + 15);
            for (int i = 1; i < byDistance.Count; i++) Assert.True(stateTicks[byDistance[i - 1].Head] <= stateTicks[byDistance[i].Head]);
            // All of them came, over more than one look, none of the looks much over the budget (a ring at most past it).
            Assert.All(coming, r => Assert.True(stateTicks.ContainsKey(r.Head)));
            Assert.True(coming.Select(r => stateTicks[r.Head]).Distinct().Count() > 1);
            int biggestRing = coming.Max(r => r.Items.Count);
            Assert.All(lettersAtTick.Values, n => Assert.True(n < 64 + biggestRing, $"{n} letters in one look"));
            Assert.DoesNotContain(eventBeforeState, h => coming.Any(r => r.Head == h));
            foreach (var r in coming)
                Assert.Equal(r.Items.Select(i => i.Mail.Id).OrderBy(i => i), client.World!.Belts.SegmentByHead(r.Head)!.Items.Select(i => i.Mail.Id).OrderBy(i => i));
            Assert.Equal(0, client.ContainerDesyncs);
            Assert.Equal(0, client.BeltResyncsRequested);
        }

        [Fact]
        public void ARing_IsWrappedOnBothEnds_WithNoEventForIt_AndNoResync()
        {
            // Design choices 201 and 204: a ring's wrap is the same on both ends, so nothing goes for it, and its checksum
            // does not care where the seam is (a client a tick off at a wrap asked for a resync a ring).
            Assert.True(FactoryPreset.TryParse("56:120", out var factory));
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 1, MapId = LargeIslandGenerator.LargeIsland, QuickStart = true, Raids = false, Factory = factory }, hub);
            var client = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
            int moved = 0;
            client.EventReceived += ev => { if (ev is BeltItemMovedEvent) moved++; };
            for (int t = 0; t < 30 * 3; t++) { client.Tick(); server.Tick(); }
            var w = server.World;
            var rings = w.Belts.Segments.Where(s => s.Next == s).ToList();
            Assert.Equal(2, rings.Count);
            moved = 0;
            var wrapped = new HashSet<uint>();
            var pos = rings.SelectMany(r => r.Items).ToDictionary(i => i.Mail.Id, i => i.Pos);
            for (int t = 0; t < 30 * 20; t++)
            {
                client.Tick();
                server.Tick();
                foreach (var it in rings.SelectMany(r => r.Items))
                {
                    if (it.Pos < pos[it.Mail.Id] - 1f) wrapped.Add(it.Mail.Id);
                    pos[it.Mail.Id] = it.Pos;
                }
            }
            Assert.True(wrapped.Count > 50, $"{wrapped.Count} letters went round");
            Assert.Equal(0, moved);
            foreach (var r in rings)
            {
                var mirror = client.World!.Belts.SegmentByHead(r.Head)!;
                Assert.Equal(r.Items.Select(i => (i.Mail.Id, i.Lane)).OrderBy(i => i), mirror.Items.Select(i => (i.Mail.Id, i.Lane)).OrderBy(i => i));
                Assert.Equal(Sim.Automation.BeltNetwork.Checksum(r), Sim.Automation.BeltNetwork.Checksum(mirror));
            }
            Assert.Equal(0, client.BeltResyncsRequested);
            Assert.Equal(0, client.ContainerDesyncs);
        }

        [Fact]
        public void FactoryBuiltAfterJoin_StaysWithinBandwidthBudget_AndSyncsWithoutResyncs()
        {
            // Dedicated-server Lobby -> Generating -> Prep -> Delivery with a 1500:5000 factory after the 5 s join window,
            // plus a run restart on the same connections (rebuilding the exact same ring head tiles).
            Assert.True(FactoryPreset.TryParse("1500:5000", out var factory));
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings
            {
                Seed = 1, MapId = LargeIslandGenerator.LargeIsland, QuickStart = false, Raids = false, Factory = factory,
            }, hub);
            var ann = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ann", PlaytestFlags.NoTimer);
            var bob = new ClientRuntime(Shared.Content, hub.CreateClient(), "Bob");
            void Step(int ticks)
            {
                for (int t = 0; t < ticks; t++) { ann.Tick(); bob.Tick(); server.Tick(); }
            }

            // Sit in the Lobby past TrafficMeter.JoinTicks (5 s), as on a dedicated server before the host starts.
            Step(30 * 6);
            Assert.Equal(Sim.Run.RunPhase.Lobby, server.World.Run.Phase);

            // Run 1: Lobby -> Generating (BuildFactory) -> Prep -> Delivery.
            Assert.NotEqual(0u, ann.StartRun());
            Step(3);
            Assert.True(server.World.FactoryTiles >= 1500);
            if (server.World.Run.Phase == Sim.Run.RunPhase.Generating) { ann.SetReady(true); bob.SetReady(true); Step(3); }
            Assert.Equal(Sim.Run.RunPhase.Prep, server.World.Run.Phase);
            ann.SetReady(true);
            bob.SetReady(true);
            Step(3);
            Assert.Equal(Sim.Run.RunPhase.Delivery, server.World.Run.Phase);

            // Wait for constructs and every near ring to stream in, then run checksum ticks.
            Step(30 * 45);
            AssertSynced(server, ann, bob);

            // End shift 1 (quota missed -> Payday -> Results) -> Lobby -> Run 2 restart on the same connections.
            Assert.NotEqual(0u, ann.ContinueRun());
            for (int i = 0; i < 30 && server.World.Run.Phase != Sim.Run.RunPhase.Results; i++) Step(30);
            Assert.Equal(Sim.Run.RunPhase.Results, server.World.Run.Phase);
            Assert.NotEqual(0u, ann.ContinueRun());
            Step(3);
            Assert.Equal(Sim.Run.RunPhase.Lobby, server.World.Run.Phase);
            Assert.NotEqual(0u, ann.StartRun());
            Step(3);
            if (server.World.Run.Phase == Sim.Run.RunPhase.Generating) { ann.SetReady(true); bob.SetReady(true); Step(3); }
            Assert.Equal(Sim.Run.RunPhase.Prep, server.World.Run.Phase);
            ann.SetReady(true);
            bob.SetReady(true);
            Step(30 * 45);
            AssertSynced(server, ann, bob);
        }

        [Fact]
        public void PendingConstructDamagedOrRemoved_BeforeItDrains_ReachesClientWithFinalState()
        {
            Assert.True(FactoryPreset.TryParse("1500:5000", out var factory));
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings
            {
                Seed = 1, MapId = LargeIslandGenerator.LargeIsland, QuickStart = false, Raids = false, Factory = factory,
            }, hub);
            var ann = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ann");
            void Step(int ticks) { for (int t = 0; t < ticks; t++) { ann.Tick(); server.Tick(); } }

            Step(30 * 6);
            Assert.NotEqual(0u, ann.StartRun());
            Step(2);
            // Pick two factory belts that have not yet drained to Ann (tail of Constructs.All).
            var w = server.World;
            var toDamage = w.Constructs.All[^1];
            var toRemove = w.Constructs.All[^2];
            Assert.Null(ann.World!.Constructs.At(toDamage.Tx, toDamage.Tz));
            Assert.Null(ann.World.Constructs.At(toRemove.Tx, toRemove.Tz));

            // Damage one and remove the other while still queued in PendingConstructs.
            int damagedHp = Math.Max(1, toDamage.Hp - 10);
            w.Constructs.SetHp(toDamage, damagedHp);
            w.Events.Add(new ConstructDamagedEvent { X = (ushort)toDamage.Tx, Y = (ushort)toDamage.Tz, Hp = (ushort)damagedHp });
            w.Constructs.Remove(toRemove.Tx, toRemove.Tz);
            w.Events.Add(new ConstructRemovedEvent { X = (ushort)toRemove.Tx, Y = (ushort)toRemove.Tz, Destroyed = true });

            // Wait for the queue to drain completely.
            Step(30 * 12);
            var seenDamaged = ann.World.Constructs.At(toDamage.Tx, toDamage.Tz);
            Assert.NotNull(seenDamaged);
            Assert.Equal(damagedHp, seenDamaged!.Hp);
            Assert.Null(ann.World.Constructs.At(toRemove.Tx, toRemove.Tz));
            Assert.Equal(w.Constructs.All.Count, ann.World.Constructs.All.Count);
        }

        [Fact]
        public void SwitchingToALargerMapInLobby_ResizesBeltInterest_AndSyncsBeltsWithoutCrashing()
        {
            // Joining on Test Street (64x48 = 3072 tiles), then switching in Lobby to Large Island (> 10,000 tiles),
            // starting the run and placing a belt past tile 3072 must resize BeltInterest and reset compile tracking.
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 1, MapId = "test_street", QuickStart = false, Raids = false }, hub);
            var ann = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ann", PlaytestFlags.AllUnlocks);
            void Step(int ticks) { for (int t = 0; t < ticks; t++) { ann.Tick(); server.Tick(); } }

            Step(5);
            Assert.Equal("test_street", server.World.Map.Id);
            int smallTiles = server.World.Map.Cols * server.World.Map.Rows;

            // Switch to Large Island in Lobby and start the run.
            Assert.NotEqual(0u, ann.ChooseWorld(2, 1));
            Step(5);
            Assert.Equal(LargeIslandGenerator.LargeIsland, server.World.Map.Id);
            Assert.Equal(LargeIslandGenerator.LargeIsland, ann.World!.Map.Id);
            Assert.NotEqual(0u, ann.StartRun());
            Step(3);
            if (server.World.Run.Phase == Sim.Run.RunPhase.Generating) { ann.SetReady(true); Step(3); }
            ann.SetReady(true);
            Step(3);

            // Build a 3-belt segment near the Large Island Post Office whose head tile index is well past Test Street's size.
            var w = server.World;
            var po = w.Map.PostOffice.Rect;
            var belt = Shared.Content.Building("belt_mk1");
            int bx = -1, bz = -1;
            for (int z = po.Y + po.H + 2; z < w.Map.Rows - 10 && bx < 0; z++)
                for (int x = po.X; x < po.X + 20; x++)
                    if (z * w.Map.Cols + x >= smallTiles
                        && Sim.Run.BuildRules.CheckTile(w.Map, w.Constructs, x, z) == Sim.Inventory.OpResult.Ok
                        && Sim.Run.BuildRules.CheckTile(w.Map, w.Constructs, x + 1, z) == Sim.Inventory.OpResult.Ok
                        && Sim.Run.BuildRules.CheckTile(w.Map, w.Constructs, x + 2, z) == Sim.Inventory.OpResult.Ok)
                    { bx = x; bz = z; break; }
            Assert.True(bx >= 0, "no free belt tiles past small map size near Post Office");
            for (int i = 0; i < 3; i++) w.PutUp(belt, bx + i, bz, 0);
            Step(2);

            var seg = w.Belts.SegmentAt(bx, bz)!;
            var to = w.Map.Destinations[0];
            Assert.True(w.PutOnBelt(seg, TestMail.Letter(Shared.Content, to.Address, 960099, w.Run.Shift)));
            Step(5);

            var mirror = ann.World.Belts.SegmentAt(bx, bz);
            Assert.NotNull(mirror);
            Assert.Contains(mirror!.Items, it => it.Mail.Id == 960099);
            Assert.Equal(0, ann.BeltResyncsRequested);
        }

        private static void AssertSynced(ServerRuntime server, ClientRuntime ann, ClientRuntime bob)
        {
            var w = server.World;
            foreach (var report in server.CurrentTraffic())
                Assert.True(report.BusiestKbpsDown <= 80.0, $"{report.Name}: busiest second {report.BusiestKbpsDown:0.0} kbps > 80.0 kbps");

            foreach (var client in new[] { ann, bob })
            {
                Assert.Equal(w.Constructs.All.Count, client.World!.Constructs.All.Count);
                Assert.Equal(0, client.ContainerDesyncs);
                Assert.Equal(0, client.BeltResyncsRequested);
                var p = w.GetPlayer(client.World.LocalId)!;
                var near = w.Belts.Segments.Where(s => s.Next == s && Distance(w, s, p.Move.X, p.Move.Z) <= ServerRuntime.InterestMetres - 10).ToList();
                Assert.NotEmpty(near);
                foreach (var r in near)
                {
                    var mirror = client.World.Belts.SegmentByHead(r.Head);
                    Assert.NotNull(mirror);
                    Assert.Equal(r.Items.Select(i => i.Mail.Id).OrderBy(i => i), mirror!.Items.Select(i => i.Mail.Id).OrderBy(i => i));
                }
            }
        }
    }
}
