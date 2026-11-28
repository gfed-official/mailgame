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
    }
}
