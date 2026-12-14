using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Equivalence and determinism tests for <see cref="BeltNetwork.Compile"/>:
    /// verifies segments, geometry, item positions (exact IEEE-754 bits), orphans, changed lists,
    /// <see cref="BeltSegment.ChangedIn"/>, <see cref="BeltNetwork.Version"/>, sorter buffers/outs,
    /// and belt levels against golden hashes recorded from the reference compiler as well as
    /// exact reference key change detection.
    /// </summary>
    public class BeltCompileEquivalenceTests
    {
        private static ContentDb Db => TestContent.Db;

        private sealed class RecordingSink : IBeltSink
        {
            public void Moved(BeltSegment from, BeltSegment to, in BeltItem item) { }
            public bool TryDeliver(BeltSegment segment, in BeltItem item) => (item.Mail.Id & 1) == 1;
            public bool TryStore(BeltSegment segment, in BeltItem item) => item.Mail.Id % 3 == 0;
            public void Took(BeltSegment from, in BeltItem item) { }
            public void Sorted(SorterNode sorter, int port, BeltSegment to, in BeltItem item) { }
        }

        private static ulong FnvMix(ulong h, ulong v)
        {
            h ^= v;
            h *= 1099511628211UL;
            return h;
        }

        private static ulong FnvMixInt(ulong h, int v) => FnvMix(h, unchecked((uint)v));
        private static ulong FnvMixFloat(ulong h, float v) => FnvMix(h, unchecked((uint)BitConverter.SingleToInt32Bits(v)));

        /// <summary>Verbatim equivalent of the reference BeltNetwork.Key(BeltSegment) string.</summary>
        private static string ReferenceKey(BeltNetwork net, WorldMap map, BeltSegment s)
        {
            int cols = map.Cols;
            string turns = s.HasCorners
                ? string.Join(",", s.Tiles.Select(t => net.TurnAt(t % cols, t / cols)))
                : "";
            return string.Join(",", s.Tiles)
                + "|" + turns
                + "|" + s.End
                + "|" + (s.Next?.Head ?? -1)
                + "|" + string.Join(",", s.Outs.Select(o => o.Head))
                + "|" + s.DestId
                + "|" + s.Speed
                + "|" + s.FromIntake
                + "|" + (s.Sorter != null ? s.Sorter.Built.Tx * 1000 + s.Sorter.Built.Tz : -1)
                + "|" + s.ContainerId;
        }

        private static ulong HashCompileState(
            ulong h,
            BeltNetwork net,
            WorldMap map,
            bool compiled,
            List<BeltSegment> changed,
            List<BeltItem> orphans,
            int x0, int z0, int size)
        {
            h = FnvMixInt(h, compiled ? 1 : 0);
            h = FnvMixInt(h, net.Compiles);
            h = FnvMixInt(h, net.Version);
            h = FnvMixInt(h, net.ItemCount);

            h = FnvMixInt(h, changed.Count);
            for (int i = 0; i < changed.Count; i++) h = FnvMixInt(h, changed[i].Head);

            h = FnvMixInt(h, orphans.Count);
            for (int i = 0; i < orphans.Count; i++)
            {
                var o = orphans[i];
                h = FnvMix(h, o.Mail.Id);
                h = FnvMixInt(h, o.Lane);
                h = FnvMixFloat(h, o.Pos);
                h = FnvMixFloat(h, o.Length);
            }

            h = FnvMixInt(h, net.Segments.Count);
            for (int si = 0; si < net.Segments.Count; si++)
            {
                var s = net.Segments[si];
                h = FnvMixInt(h, s.Head);
                h = FnvMixInt(h, s.Tiles.Count);
                for (int k = 0; k < s.Tiles.Count; k++) h = FnvMixInt(h, s.Tiles[k]);
                h = FnvMixInt(h, s.HasCorners ? 1 : 0);
                for (byte lane = 0; lane <= BeltNetwork.LaneBoth; lane++)
                {
                    h = FnvMixFloat(h, s.LaneLength(lane));
                    for (int k = 0; k < s.Tiles.Count; k++)
                    {
                        h = FnvMixFloat(h, s.TileStart(lane, k));
                        h = FnvMixFloat(h, s.TileLength(lane, k));
                    }
                }
                h = FnvMixFloat(h, s.Speed);
                h = FnvMixInt(h, (int)s.End);
                h = FnvMixInt(h, s.Next?.Head ?? -1);
                h = FnvMixInt(h, s.DestId);
                h = FnvMixInt(h, s.FromIntake ? 1 : 0);
                h = FnvMix(h, s.NextInsertTick);
                h = FnvMixInt(h, s.NextLane);
                h = FnvMixInt(h, s.ChangedIn);
                h = FnvMixInt(h, s.Outs.Count);
                for (int i = 0; i < s.Outs.Count; i++)
                {
                    h = FnvMixInt(h, s.Outs[i].Head);
                    h = FnvMixInt(h, s.OutPorts[i]);
                }
                h = FnvMixInt(h, s.Splitter != null ? s.Splitter.Tz * map.Cols + s.Splitter.Tx : -1);
                h = FnvMixInt(h, s.Sorter != null ? s.Sorter.Built.Tz * map.Cols + s.Sorter.Built.Tx : -1);
                h = FnvMix(h, s.ContainerId);
                h = FnvMixInt(h, s.NextOut);
                h = FnvMixInt(h, s.NextOutRest);
                h = FnvMixInt(h, s.Ins.Count);
                for (int i = 0; i < s.Ins.Count; i++) h = FnvMixInt(h, s.Ins[i].Head);
                h = FnvMixInt(h, s.NextIn);
                h = FnvMixInt(h, s.PushTicks);
                h = FnvMixInt(h, s.FrontTile);

                h = FnvMixInt(h, s.Items.Count);
                for (int i = 0; i < s.Items.Count; i++)
                {
                    var it = s.Items[i];
                    h = FnvMix(h, it.Mail.Id);
                    h = FnvMixInt(h, it.Lane);
                    h = FnvMixFloat(h, it.Pos);
                    h = FnvMixFloat(h, it.Length);
                }
            }

            h = FnvMixInt(h, net.Sorters.Count);
            for (int i = 0; i < net.Sorters.Count; i++)
            {
                var n = net.Sorters[i];
                h = FnvMixInt(h, n.Built.Tx);
                h = FnvMixInt(h, n.Built.Tz);
                h = FnvMixInt(h, n.Buffer.Count);
                for (int b = 0; b < n.Buffer.Count; b++) h = FnvMix(h, n.Buffer[b].Id);
                for (int p = 0; p < SorterNode.Ports; p++) h = FnvMixInt(h, n.Outs[p]?.Head ?? -1);
            }

            for (int dz = 0; dz < size; dz++)
            {
                for (int dx = 0; dx < size; dx++)
                {
                    int tx = x0 + dx, tz = z0 + dz;
                    int tile = tz * map.Cols + tx;
                    var seg = net.SegmentAt(tx, tz);
                    h = FnvMixInt(h, seg?.Head ?? -1);
                    h = FnvMixInt(h, net.IndexInSegment(tx, tz));
                    h = FnvMixInt(h, net.InDirAt(tx, tz));
                    h = FnvMixInt(h, net.TurnAt(tx, tz));
                    h = FnvMixInt(h, net.InLevel(tile));
                    h = FnvMixInt(h, net.OutLevel(tile));
                }
            }
            return h;
        }

        private static void AssertChangedMatchesReferenceKeys(
            BeltNetwork net,
            WorldMap map,
            Dictionary<int, string> prevKeys,
            List<BeltSegment> changed)
        {
            var expectedChanged = new List<int>();
            foreach (var s in net.Segments)
            {
                string key = ReferenceKey(net, map, s);
                bool diff = !prevKeys.TryGetValue(s.Head, out var oldKey) || oldKey != key;
                if (diff)
                {
                    expectedChanged.Add(s.Head);
                    Assert.Equal(net.Compiles, s.ChangedIn);
                }
                else
                {
                    Assert.Equal(-1, s.ChangedIn);
                }
                Assert.Same(s, net.SegmentByHead(s.Head));
            }
            Assert.Equal(expectedChanged, changed.Select(s => s.Head).ToList());
        }

        private static Dictionary<int, string> SnapshotKeys(BeltNetwork net, WorldMap map)
        {
            var keys = new Dictionary<int, string>(net.Segments.Count);
            foreach (var s in net.Segments) keys[s.Head] = ReferenceKey(net, map, s);
            return keys;
        }

        private static void BuildRing(ConstructField field, BuildingDef belt, int rx, int rz, int w, int h)
        {
            for (int x = rx; x < rx + w - 1; x++) field.Add(belt, x, rz, 0, belt.Hp, 0);
            for (int z = rz; z < rz + h - 1; z++) field.Add(belt, rx + w - 1, z, 1, belt.Hp, 0);
            for (int x = rx + w - 1; x > rx; x--) field.Add(belt, x, rz + h - 1, 2, belt.Hp, 0);
            for (int z = rz + h - 1; z > rz; z--) field.Add(belt, rx, z, 3, belt.Hp, 0);
        }

        private static ulong RunMixedScenario(int seed)
        {
            var map = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false }).Map;
            var field = new ConstructField(map);
            var net = new BeltNetwork(Db, map, field);
            var kinds = new[]
            {
                Db.Building("belt_mk1"), Db.Building("belt_mk1"), Db.Building("belt_mk1"), Db.Building("belt_mk1"),
                Db.Building("belt_mk2"), Db.Building("splitter"), Db.Building("merger"),
                Db.Building("belt_mk1_ramp"), Db.Building("belt_mk1_elevated"),
                Db.Building("address_sorter_mk1"), Db.Building("inserter"), Db.Building("inserter_long"),
                Db.Building("depot"), Db.Building("pipe_inlet"), Db.Building("pipe_outlet"), Db.Building("wall_wood"),
            };
            var dest = map.Destinations[0];
            var mailKinds = new[] { Db.MailKind("letter"), Db.MailKind("letter"), Db.MailKind("cargo") };
            var filters = new[]
            {
                MailFilter.Empty,
                new MailFilter(FilterKind.Kind, Db.MailKind("letter").Index),
                new MailFilter(FilterKind.Kind, Db.MailKind("cargo").Index),
                new MailFilter(FilterKind.Street, dest.Address.Street),
            };
            var rng = new Random(seed);
            var sink = new RecordingSink();

            int size = 12;
            int x0 = Math.Clamp((int)(dest.MailboxX / SimConstants.TileSize) - size / 2, 1, map.Cols - size - 1);
            int z0 = Math.Clamp((int)(dest.MailboxZ / SimConstants.TileSize) - size / 2, 1, map.Rows - size - 1);
            uint nextMail = 1;
            uint nextContainer = 5000;
            var changed = new List<BeltSegment>();
            var orphans = new List<BeltItem>();
            var prevKeys = new Dictionary<int, string>();
            ulong hash = 14695981039346656037UL;

            // Seed two initial loops (one ground, one elevated) plus random builds.
            BuildRing(field, Db.Building("belt_mk1"), x0, z0, 4, 4);
            BuildRing(field, Db.Building("belt_mk1_elevated"), x0 + 5, z0, 4, 4);
            if (net.OutfeedTile >= 0)
            {
                var b = Db.Building("belt_mk1");
                field.Add(b, net.OutfeedX, net.OutfeedZ, BeltNetwork.OutfeedRotation, b.Hp, 0);
            }
            for (int i = 0; i < 90; i++)
            {
                var def = kinds[rng.Next(kinds.Length)];
                int tx = x0 + rng.Next(size), tz = z0 + rng.Next(size);
                var c = field.Add(def, tx, tz, rng.Next(8), def.Hp, def.Container != null ? nextContainer++ : 0u);
                if (c.Filters.Length > 0)
                {
                    var list = new List<MailFilter>(c.Filters.Length);
                    for (int k = 0; k < c.Filters.Length; k++) list.Add(filters[rng.Next(filters.Length)]);
                    field.SetFilters(c, list);
                }
            }

            int compileCount = 0;
            for (int tick = 1; tick <= 320; tick++)
            {
                if (tick == 1 || rng.Next(5) == 0)
                {
                    int ops = tick == 1 ? 0 : 1 + rng.Next(3);
                    for (int e = 0; e < ops; e++)
                    {
                        int tx = x0 + rng.Next(size), tz = z0 + rng.Next(size);
                        int mode = rng.Next(5);
                        if (mode == 0)
                        {
                            field.Remove(tx, tz);
                        }
                        else if (mode == 1)
                        {
                            // Rotate in place if something stands here.
                            var existing = field.At(tx, tz);
                            if (existing != null)
                                field.Add(existing.Def, existing.Tx, existing.Tz, existing.Rotation + 1, existing.Hp, existing.ContainerId);
                        }
                        else if (mode == 2)
                        {
                            // Damage-only: should NOT cause Compile to run by itself.
                            var existing = field.At(tx, tz);
                            if (existing != null && existing.Hp > 1) field.SetHp(existing, existing.Hp - 1);
                        }
                        else
                        {
                            var def = kinds[rng.Next(kinds.Length)];
                            var c = field.Add(def, tx, tz, rng.Next(8), def.Hp, def.Container != null ? nextContainer++ : 0u);
                            if (c.Filters.Length > 0)
                            {
                                var list = new List<MailFilter>(c.Filters.Length);
                                for (int k = 0; k < c.Filters.Length; k++) list.Add(filters[rng.Next(filters.Length)]);
                                field.SetFilters(c, list);
                            }
                        }
                    }
                }

                // Periodically push a belt segment so PushTicks reset on compile is exercised.
                if (net.Segments.Count > 0 && rng.Next(4) == 0)
                {
                    var seg = net.Segments[rng.Next(net.Segments.Count)];
                    int head = seg.Head;
                    net.Push(head % map.Cols, head / map.Cols);
                }

                changed.Clear();
                orphans.Clear();
                bool compiled = net.Compile(changed, orphans);
                if (compiled)
                {
                    compileCount++;
                    AssertChangedMatchesReferenceKeys(net, map, prevKeys, changed);
                    prevKeys = SnapshotKeys(net, map);
                    hash = HashCompileState(hash, net, map, compiled, changed, orphans, x0, z0, size);
                }

                for (int ins = 0; ins < 3 && net.Segments.Count > 0; ins++)
                {
                    var s = net.Segments[rng.Next(net.Segments.Count)];
                    var kind = mailKinds[rng.Next(mailKinds.Length)];
                    net.TryInsert(s, TestContent.Mail(kind.Id, dest.Address, nextMail++), out _);
                }

                net.Step(SimConstants.TickDt, sink, (uint)tick);
            }

            Assert.True(compileCount >= 20, $"expected >= 20 compiles, got {compileCount}");
            return hash;
        }

        private static ulong RunGroundRingsScenario(int seed)
        {
            var map = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false }).Map;
            var field = new ConstructField(map);
            var net = new BeltNetwork(Db, map, field);
            var belt1 = Db.Building("belt_mk1");
            var belt2 = Db.Building("belt_mk2");
            var splitter = Db.Building("splitter");
            var merger = Db.Building("merger");
            var dest = map.Destinations[0];
            var mailKinds = new[] { Db.MailKind("letter"), Db.MailKind("letter"), Db.MailKind("cargo") };
            var rng = new Random(seed);
            var sink = new RecordingSink();

            int x0 = 4, z0 = 4, size = 20;
            // Build 9 independent 4x4 cornered rings (3x3 grid of rings, 1-tile spacing) like the loadtest factory.
            for (int ry = 0; ry < 3; ry++)
                for (int rx = 0; rx < 3; rx++)
                    BuildRing(field, (rx + ry) % 2 == 0 ? belt1 : belt2, x0 + rx * 6, z0 + ry * 6, 4, 4);

            var changed = new List<BeltSegment>();
            var orphans = new List<BeltItem>();
            var prevKeys = new Dictionary<int, string>();
            ulong hash = 14695981039346656037UL;
            uint nextMail = 1;

            Assert.True(net.Compile(changed, orphans));
            AssertChangedMatchesReferenceKeys(net, map, prevKeys, changed);
            prevKeys = SnapshotKeys(net, map);
            hash = HashCompileState(hash, net, map, true, changed, orphans, x0, z0, size);

            // Pack all rings with items on left, right, and cargo lanes.
            for (int step = 0; step < 150; step++)
            {
                foreach (var s in net.Segments)
                {
                    var kind = mailKinds[rng.Next(mailKinds.Length)];
                    net.TryInsert(s, TestContent.Mail(kind.Id, dest.Address, nextMail++), out _);
                }
                net.Step(SimConstants.TickDt, sink, (uint)(step + 1));
            }
            Assert.True(net.ItemCount > 150, $"expected packed rings, got {net.ItemCount}");

            int compileCount = 0;
            for (int tick = 151; tick <= 350; tick++)
            {
                if (tick % 4 == 0)
                {
                    int rx = rng.Next(3), ry = rng.Next(3);
                    int tx = x0 + rx * 6 + rng.Next(5);
                    int tz = z0 + ry * 6 + rng.Next(5);
                    int op = rng.Next(5);
                    if (op == 0) field.Remove(tx, tz);
                    else if (op == 1) field.Add(belt1, tx, tz, rng.Next(4), belt1.Hp, 0);
                    else if (op == 2) field.Add(belt2, tx, tz, rng.Next(4), belt2.Hp, 0);
                    else if (op == 3) field.Add(splitter, tx, tz, rng.Next(4), splitter.Hp, 0);
                    else field.Add(merger, tx, tz, rng.Next(4), merger.Hp, 0);
                }

                changed.Clear();
                orphans.Clear();
                bool compiled = net.Compile(changed, orphans);
                if (compiled)
                {
                    compileCount++;
                    AssertChangedMatchesReferenceKeys(net, map, prevKeys, changed);
                    prevKeys = SnapshotKeys(net, map);
                    hash = HashCompileState(hash, net, map, compiled, changed, orphans, x0, z0, size);
                }
                net.Step(SimConstants.TickDt, sink, (uint)tick);
            }

            Assert.True(compileCount >= 30, $"expected >= 30 compiles, got {compileCount}");
            return hash;
        }

        [Theory]
        [InlineData(1, 0x9B8D36C6695260A8UL)]
        [InlineData(2, 0x5CCE674633D8CF03UL)]
        [InlineData(3, 0x15B17986E848F694UL)]
        [InlineData(4, 0x01CE8AA20CA2A1E9UL)]
        [InlineData(5, 0xCCE4F0DA82E5FD78UL)]
        [InlineData(6, 0x1F996F5EC4E618DCUL)]
        public void MixedNetwork_SeededRandomEdits_MatchesGoldenStateAndReferenceKeys(int seed, ulong expectedHash)
        {
            ulong actual = RunMixedScenario(seed);
            Assert.True(actual == expectedHash, $"seed {seed}: expected 0x{expectedHash:X16}UL, actual 0x{actual:X16}UL");
        }

        [Theory]
        [InlineData(101, 0x2137077834CB90B4UL)]
        [InlineData(102, 0x3AE81A0B977AD87DUL)]
        [InlineData(103, 0x40A8C54C1E16C8F8UL)]
        [InlineData(104, 0xA4C99591F87AAF0BUL)]
        public void GroundRingsAndCorners_SeededEdits_MatchesGoldenStateAndReferenceKeys(int seed, ulong expectedHash)
        {
            ulong actual = RunGroundRingsScenario(seed);
            Assert.True(actual == expectedHash, $"seed {seed}: expected 0x{expectedHash:X16}UL, actual 0x{actual:X16}UL");
        }

        [Fact]
        public void LevelsTransition_GroundToMultiLevelRampsAndBackToGround_MatchesGolden()
        {
            var map = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false }).Map;
            var field = new ConstructField(map);
            var net = new BeltNetwork(Db, map, field);
            var belt = Db.Building("belt_mk1");
            var ramp = Db.Building("belt_mk1_ramp");
            var elev = Db.Building("belt_mk1_elevated");
            var changed = new List<BeltSegment>();
            var orphans = new List<BeltItem>();
            var prevKeys = new Dictionary<int, string>();
            ulong h = 14695981039346656037UL;

            void StepCompile()
            {
                changed.Clear();
                orphans.Clear();
                Assert.True(net.Compile(changed, orphans));
                AssertChangedMatchesReferenceKeys(net, map, prevKeys, changed);
                prevKeys = SnapshotKeys(net, map);
                h = HashCompileState(h, net, map, true, changed, orphans, 4, 4, 16);
            }

            // Phase 1: ground-only ring + straight line.
            BuildRing(field, belt, 5, 5, 4, 4);
            field.Add(belt, 10, 6, 0, belt.Hp, 0);
            field.Add(belt, 11, 6, 0, belt.Hp, 0);
            StepCompile();
            Assert.Equal(0, net.InLevel(6 * map.Cols + 10));

            // Phase 2: add ramp up -> elevated bridge -> ramp down, plus isolated elevated ring (SCC at level 1).
            field.Add(ramp, 12, 6, 0, ramp.Hp, 0);   // (12,6)->(13,6) up 0->1
            field.Add(elev, 14, 6, 0, elev.Hp, 0);   // level 1
            field.Add(ramp, 15, 6, 4, ramp.Hp, 0);   // (15,6)->(16,6) down 1->0
            field.Add(belt, 17, 6, 0, belt.Hp, 0);   // level 0
            BuildRing(field, elev, 10, 10, 4, 4);
            StepCompile();
            Assert.Equal(2, net.InLevel(6 * map.Cols + 14));
            Assert.Equal(2, net.InLevel(10 * map.Cols + 10));

            // Phase 3: remove all ramps and elevated belts so network returns to all-ground.
            field.Remove(12, 6);
            field.Remove(14, 6);
            field.Remove(15, 6);
            for (int z = 10; z < 14; z++)
                for (int x = 10; x < 14; x++)
                    field.Remove(x, z);
            StepCompile();
            Assert.Equal(0, net.InLevel(6 * map.Cols + 14));
            Assert.Equal(0, net.InLevel(10 * map.Cols + 10));

            // Phase 4: ground-only edit after returning to all-ground.
            field.Add(belt, 14, 6, 0, belt.Hp, 0);
            StepCompile();
            Assert.Equal(0, net.InLevel(6 * map.Cols + 14));

            ulong expected = 0x94ED92ED21544357UL;
            Assert.True(h == expected, $"LevelsTransition: expected 0x{expected:X16}UL, actual 0x{h:X16}UL");
        }

        [Fact]
        public void TwoCompilesWithNoChange_OrNonBeltOrDamageOrRevertedEdit_DoNothing()
        {
            var map = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false }).Map;
            var field = new ConstructField(map);
            var net = new BeltNetwork(Db, map, field);
            var belt = Db.Building("belt_mk1");
            var wall = Db.Building("wall_wood");
            var changed = new List<BeltSegment>();
            var orphans = new List<BeltItem>();

            var b0 = field.Add(belt, 6, 12, 0, belt.Hp, 0);
            field.Add(belt, 7, 12, 0, belt.Hp, 0);
            Assert.True(net.Compile(changed, orphans));
            Assert.Single(changed);
            int compiles = net.Compiles;
            int version = net.Version;

            // Immediate second compile with no changes does nothing.
            changed.Clear();
            orphans.Clear();
            Assert.False(net.Compile(changed, orphans));
            Assert.Empty(changed);
            Assert.Empty(orphans);
            Assert.Equal((compiles, version), (net.Compiles, net.Version));

            // HP-only damage does nothing.
            field.SetHp(b0, b0.Hp - 10);
            Assert.False(net.Compile(changed, orphans));
            Assert.Equal((compiles, version), (net.Compiles, net.Version));

            // Unrelated non-belt construct does nothing.
            field.Add(wall, 15, 15, 0, wall.Hp, 0);
            Assert.False(net.Compile(changed, orphans));
            field.Remove(15, 15);
            Assert.False(net.Compile(changed, orphans));
            Assert.Equal((compiles, version), (net.Compiles, net.Version));

            // Adding a belt and removing it before Compile returns to identical signature -> does nothing.
            field.Add(belt, 9, 12, 0, belt.Hp, 0);
            field.Remove(9, 12);
            Assert.False(net.Compile(changed, orphans));
            Assert.Equal((compiles, version), (net.Compiles, net.Version));
        }

        [Fact]
        public void KeyChangeDetection_ReportsExactlyChangedSegments_ForEveryKeyField()
        {
            var map = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false }).Map;
            var field = new ConstructField(map);
            var net = new BeltNetwork(Db, map, field);
            var belt1 = Db.Building("belt_mk1");
            var belt2 = Db.Building("belt_mk2");
            var splitter = Db.Building("splitter");
            var sorter = Db.Building("address_sorter_mk1");
            var depot = Db.Building("depot");
            var inlet = Db.Building("pipe_inlet");
            var changed = new List<BeltSegment>();
            var orphans = new List<BeltItem>();
            var prevKeys = new Dictionary<int, string>();

            void CompileAndCheck(params int[] expectedHeads)
            {
                changed.Clear();
                orphans.Clear();
                Assert.True(net.Compile(changed, orphans));
                AssertChangedMatchesReferenceKeys(net, map, prevKeys, changed);
                Assert.Equal(expectedHeads, changed.Select(s => s.Head).ToArray());
                prevKeys = SnapshotKeys(net, map);
            }

            int Tile(int x, int z) => z * map.Cols + x;

            // Untouched anchor segment far from our edits; must never appear in 'changed' after initial compile.
            field.Add(belt1, 2, 2, 0, belt1.Hp, 0);
            field.Add(belt1, 3, 2, 0, belt1.Hp, 0);
            // Main test line at row 10: (6,10) -> (7,10) facing east.
            field.Add(belt1, 6, 10, 0, belt1.Hp, 0);
            field.Add(belt1, 7, 10, 0, belt1.Hp, 0);
            CompileAndCheck(Tile(2, 2), Tile(6, 10));

            // 1. Tiles changed: extend (6,10)-(7,10) to (8,10). Anchor (2,2) untouched.
            field.Add(belt1, 8, 10, 0, belt1.Hp, 0);
            CompileAndCheck(Tile(6, 10));

            // 2. Turns/HasCorners changed without changing tiles: add a side feeder into (6,10) from north (6,9) facing south (rot 1),
            //    curving (6,10) into a left turn! Wait: feeder at (6,9) facing south feeds (6,10) as its ONLY feeder, wait - same tier joins!
            //    Use belt2 at (6,9) facing south so (6,10) stays its own segment head with identical tiles [6,10; 7,10; 8,10] but HasCorners flips true!
            field.Add(belt2, 6, 9, 1, belt2.Hp, 0);
            Assert.False(net.SegmentByHead(Tile(6, 10))!.HasCorners);
            CompileAndCheck(Tile(6, 9), Tile(6, 10));
            Assert.True(net.SegmentByHead(Tile(6, 10))!.HasCorners);

            // Remove side feeder -> (6,10) uncurves back to straight; only (6,10) changes.
            field.Remove(6, 9);
            CompileAndCheck(Tile(6, 10));
            Assert.False(net.SegmentByHead(Tile(6, 10))!.HasCorners);

            // 3. Speed changed: replace (6,10)-(8,10) with belt_mk2.
            field.Add(belt2, 6, 10, 0, belt2.Hp, 0);
            field.Add(belt2, 7, 10, 0, belt2.Hp, 0);
            field.Add(belt2, 8, 10, 0, belt2.Hp, 0);
            CompileAndCheck(Tile(6, 10));

            // 4. End changed: None -> PipeInlet at (9,10) facing east.
            field.Add(inlet, 9, 10, 0, inlet.Hp, 0);
            CompileAndCheck(Tile(6, 10));
            Assert.Equal(BeltEndKind.Inlet, net.SegmentByHead(Tile(6, 10))!.End);

            // 5. End changed: PipeInlet -> Sorter at (9,10) facing east.
            field.Remove(9, 10);
            field.Add(sorter, 9, 10, 0, sorter.Hp, 0);
            CompileAndCheck(Tile(6, 10));
            Assert.Equal(BeltEndKind.Sorter, net.SegmentByHead(Tile(6, 10))!.End);

            // 6. End changed: Sorter -> Container (Depot) with ContainerId 77.
            field.Remove(9, 10);
            field.Add(depot, 9, 10, 0, depot.Hp, 77u);
            // Note: Depot alone isn't in IsBeltPart, so add/remove sorter triggered compile, now test ContainerId change alongside belt edit.
            CompileAndCheck(Tile(6, 10));
            Assert.Equal((BeltEndKind.Container, 77u), (net.SegmentByHead(Tile(6, 10))!.End, net.SegmentByHead(Tile(6, 10))!.ContainerId));

            // Change Depot ContainerId to 88 and add an unrelated belt at (20,2) to trigger compile -> (6,10) MUST be detected as changed!
            field.Add(depot, 9, 10, 0, depot.Hp, 88u);
            field.Add(belt1, 20, 2, 0, belt1.Hp, 0);
            CompileAndCheck(Tile(20, 2), Tile(6, 10));
            Assert.Equal(88u, net.SegmentByHead(Tile(6, 10))!.ContainerId);

            // 7. End changed -> Belt + Next.Head changed via splitter at (9,10) facing east.
            field.Remove(9, 10);
            field.Add(splitter, 9, 10, 0, splitter.Hp, 0);
            CompileAndCheck(Tile(6, 10), Tile(9, 10));
            Assert.Equal(BeltEndKind.Belt, net.SegmentByHead(Tile(6, 10))!.End);
            Assert.Equal(Tile(9, 10), net.SegmentByHead(Tile(6, 10))!.Next!.Head);

            // 8. Splitter Outs changed: add front output at (10,10) and left output at (9,9).
            field.Add(belt1, 10, 10, 0, belt1.Hp, 0);
            CompileAndCheck(Tile(9, 10), Tile(10, 10));
            field.Add(belt1, 9, 9, 3, belt1.Hp, 0);
            CompileAndCheck(Tile(9, 9), Tile(9, 10));

            // 9. FromIntake changed: belt on OutfeedTile facing north, then place a feeder behind it (or to its side).
            Assert.True(net.OutfeedTile >= 0);
            int ox = net.OutfeedX, oz = net.OutfeedZ;
            field.Add(belt1, ox, oz, BeltNetwork.OutfeedRotation, belt1.Hp, 0);
            CompileAndCheck(Tile(ox, oz));
            Assert.True(net.SegmentByHead(Tile(ox, oz))!.FromIntake);

            // Side belt feeding OutfeedTile sets feeders[OutfeedTile] = 1 -> FromIntake flips false!
            field.Add(belt2, ox - 1, oz, 0, belt2.Hp, 0);
            CompileAndCheck(Tile(ox - 1, oz), Tile(ox, oz));
            Assert.False(net.SegmentByHead(Tile(ox, oz))!.FromIntake);
        }
    }
}
