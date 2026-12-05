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
    }
}
