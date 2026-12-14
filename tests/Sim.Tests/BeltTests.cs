using System;
using System.Linq;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Conveyor belts (doc 04 §2.1) and the drag line that lays them (doc 04 §1.1): compiled into
    /// segments, two lanes of mail 0.5 m apart at 2 m/s, handed on from segment to segment, into
    /// a mailbox at its insert rate by the rules of a hand, and back to the Intake when the belt
    /// under them is taken down.
    /// </summary>
    public class BeltTests
    {
        private const int Tps = 30;
        /// <summary>The verge north of Larch Lane, west of the mailbox of number 1 (tile 12, 12).</summary>
        private const int Row = 12, MailboxTx = 12;

        private uint _nextMail = 970000;

        private static ContentDb Db => TestContent.Db;
        private static BuildingDef Belt => Db.Building("belt_mk1");

        private (SimWorld World, Player Host) InPrep(int planks = 20, int ingots = 20)
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false });
            var host = world.AddPlayer("host")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            SimDriver.Teleport(host, TileCentre(9), TileCentre(Row) + 1f);
            if (planks > 0) Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("plank"), planks)));
            if (ingots > 0) Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("iron_ingot"), ingots)));
            return (world, host);
        }

        private OpResult Line(SimWorld world, Player p, int x0, int z0, int x1, int z1, int rotation) =>
            SimDriver.Request(world, p, SimRequest.PlaceLine(0, Belt.Index, x0, z0, x1, z1, rotation));

        private static int Count(GridContainer c, string item)
        {
            ushort index = Db.Item(item).Index;
            return c.Entries.Where(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == index).Sum(e => e.Stack.Count);
        }

        private MailItem Letter(SimWorld world, DestinationDef to) => TestContent.Mail("letter", to.Address, _nextMail++, world.Run.Shift);

        private static DestinationDef NumberOne(SimWorld world) =>
            world.Map.Destinations.Single(d => d.Address.Number == 1);

        [Fact]
        public void TheConveyorBelt_IsContent_FlatFourWaysTwoMetresASecond_APlankAndAnIngotATile()
        {
            Assert.Equal((BuildingBehaviour.Belt, 4, 80, 2f), (Belt.Behaviour, Belt.Rotations, Belt.Hp, Belt.Speed));
            Assert.False(Belt.Solid);
            Assert.True(Belt.Drags && Db.Building("wall_wood").Drags && !Db.Building("chest").Drags);
            Assert.Equal(new[] { ("plank", 1), ("iron_ingot", 1) }, Belt.Recipe.Inputs.Select(i => (i.Item.Id, i.Count)));
            Assert.Equal((2, 2.0f), (Db.MailKind("cargo").BeltLanes, Db.MailKind("cargo").BeltLength));
        }

        [Fact]
        public void ADragLine_IsOneRequest_EveryTileJudged_AndStopsWhenTheMaterialsRunOut()
        {
            var (world, host) = InPrep(planks: 4);
            Assert.Equal(OpResult.BadRequest, Line(world, host, 6, Row, 8, Row + 1, 0));
            Assert.Equal(OpResult.Ok, Line(world, host, 6, Row, 11, Row, 0));
            // Four planks: four belts, from the start of the line on.
            Assert.Equal(4, world.Events.OfType<ConstructPlacedEvent>().Count());
            Assert.All(Enumerable.Range(6, 4), x => Assert.Equal(Belt, world.Constructs.At(x, Row)!.Def));
            Assert.Null(world.Constructs.At(10, Row));
            Assert.Equal((0, 16), (Count(host.Inventory, "plank"), Count(host.Inventory, "iron_ingot")));
            Assert.Equal(OpResult.MissingMaterials, Line(world, host, 10, Row, 11, Row, 0));

            // One segment, head at the west end, facing east.
            world.Step();
            var s = Assert.Single(world.Belts.Segments);
            Assert.Equal((6, Row, 4, 8f), (s.Head % world.Map.Cols, s.Head / world.Map.Cols, s.Tiles.Count, s.Length));
            Assert.Equal(BeltEndKind.None, s.End);
            // Laid where the carrier stands: it lies flat.
            SimDriver.Teleport(host, TileCentre(10), TileCentre(Row));
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("plank"), 2)));
            Assert.Equal(OpResult.Ok, Line(world, host, 10, Row, 11, Row, 0));
            world.Step();
            s = Assert.Single(world.Belts.Segments);
            Assert.Equal(6, s.Tiles.Count);
            Assert.Equal(BeltEndKind.Mailbox, s.End);
            Assert.Equal(NumberOne(world).Id, s.DestId);
        }

        [Fact]
        public void MailRides_TwoMetresASecond_HalfAMetreApart_InTwoLanes_AndWaitsAtAnOpenEnd()
        {
            var (world, host) = InPrep();
            Assert.Equal(OpResult.Ok, Line(world, host, 6, Row, 9, Row, 0));
            world.Step();
            var s = world.Belts.Segments.Single();
            var to = NumberOne(world);
            Assert.True(world.Belts.TryInsert(s, Letter(world, to), out var first));
            Assert.Equal(BeltNetwork.LaneLeft, first.Lane);
            SimDriver.StepTicks(world, Tps);
            Assert.InRange(s.Items[0].Pos, 1.9f, 2.1f);
            // Room at the head again only once the one before is half a metre on.
            Assert.True(world.Belts.TryInsert(s, Letter(world, to), out var second));
            Assert.Equal(BeltNetwork.LaneRight, second.Lane);
            for (int i = 0; i < 10 * Tps; i++)
            {
                world.Belts.TryInsert(s, Letter(world, to), out _);
                world.Step();
            }
            // 8 m of belt: four tiles of four in each lane, all of them backed up at the end.
            SimDriver.StepTicks(world, 5 * Tps);
            Assert.Equal(32, s.Items.Count);
            foreach (byte lane in new[] { BeltNetwork.LaneLeft, BeltNetwork.LaneRight })
            {
                var pos = s.Items.Where(it => it.Lane == lane).Select(it => it.Pos).ToArray();
                Assert.Equal(16, pos.Length);
                Assert.Equal(8f, pos[0], 3);
                for (int i = 1; i < pos.Length; i++) Assert.Equal(0.5f, pos[i - 1] - pos[i], 3);
            }
            Assert.False(world.Belts.TryInsert(s, Letter(world, to), out _));
        }

        [Fact]
        public void AtAMailbox_TheRightMailGoesIn_AtItsInsertRate_InDeliveryOnly_AndTheWrongMailWaits()
        {
            var (world, host) = InPrep();
            Assert.Equal(OpResult.Ok, Line(world, host, 8, Row, 11, Row, 0));
            world.Step();
            var s = world.Belts.Segments.Single();
            var to = NumberOne(world);
            var other = world.Map.Destinations.First(d => d.Address.Number == 2);
            Assert.True(world.Belts.TryInsert(s, Letter(world, to), out _));
            SimDriver.StepTicks(world, 5 * Tps);
            // In Prep the mailboxes are shut: it waits at the end.
            Assert.Equal(8f, s.Items.Single().Pos, 3);

            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            int wallet = world.Economy.Wallet;
            world.Events.Clear();
            world.Step();
            var paid = world.Events.OfType<DeliveredEvent>().Single();
            Assert.Equal((to.Id, EntityId.None), (paid.DestId, paid.Player));
            Assert.Equal(wallet + paid.Paid, world.Economy.Wallet);
            Assert.Empty(s.Items);

            // Wrong mail in the left lane stays at the end; the right lane goes on, at 2 a second.
            world.Belts.TryInsert(s, Letter(world, other), out var wrong);
            world.Belts.TryInsert(s, Letter(world, to), out var right1);
            Assert.NotEqual(wrong.Lane, right1.Lane);
            var delivered = new System.Collections.Generic.List<uint>();
            for (int i = 0; i < 12 * Tps; i++)
            {
                if (i % 10 == 0) world.Belts.TryInsert(s, Letter(world, to), out _);
                world.Events.Clear();
                world.Step();
                foreach (var d in world.Events.OfType<DeliveredEvent>()) delivered.Add(world.Tick);
            }
            Assert.True(delivered.Count >= 8, $"{delivered.Count} delivered: " + string.Join(" ", s.Items.Select(it => $"{it.Lane}@{it.Pos:0.00}{(it.Mail.Address == to.Address ? "" : "!")}")));
            for (int i = 1; i < delivered.Count; i++) Assert.True(delivered[i] - delivered[i - 1] >= 15, "faster than the insert rate");
            Assert.Contains(s.Items, it => it.Mail.Id == wrong.Mail.Id && it.Pos >= 7.99f);
            Assert.Equal(0, world.Economy.ShiftMisdeliveries);
        }

        [Fact]
        public void TwoLinesIntoOneTile_MakeThreeSegments_AndTheMailIsHandedOn()
        {
            var (world, host) = InPrep();
            // West line east into (8, 12); a south-facing line from (8, 10) down to it: the tile has two feeders.
            Assert.Equal(OpResult.Ok, Line(world, host, 5, Row, 7, Row, 0));
            Assert.Equal(OpResult.Ok, Line(world, host, 8, Row - 2, 8, Row - 1, 1));
            Assert.Equal(OpResult.Ok, Line(world, host, 8, Row, 11, Row, 0));
            world.Step();
            Assert.Equal(3, world.Belts.Segments.Count);
            var merged = world.Belts.SegmentAt(8, Row)!;
            Assert.Equal(8 + Row * world.Map.Cols, merged.Head);
            Assert.Equal(BeltEndKind.Mailbox, merged.End);
            var west = world.Belts.SegmentAt(5, Row)!;
            var north = world.Belts.SegmentAt(8, Row - 2)!;
            Assert.Same(merged, west.Next);
            Assert.Same(merged, north.Next);

            var to = NumberOne(world);
            Assert.True(world.Belts.TryInsert(west, Letter(world, to), out var a));
            Assert.True(world.Belts.TryInsert(north, Letter(world, to), out var b));
            var moved = new System.Collections.Generic.List<BeltItemMovedEvent>();
            for (int i = 0; i < 8 * Tps; i++)
            {
                world.Events.Clear();
                world.Step();
                moved.AddRange(world.Events.OfType<BeltItemMovedEvent>());
            }
            Assert.Equal(new[] { a.Mail.Id, b.Mail.Id }.OrderBy(x => x), moved.Select(m => m.MailId).OrderBy(x => x));
            Assert.All(moved, m => Assert.Equal((8, Row), (m.X, m.Y)));
            // Both came in by the left lane (the north line from the left side): one at the end, one behind it.
            Assert.Equal(2, merged.Items.Count);
            Assert.All(merged.Items, it => Assert.Equal(BeltNetwork.LaneLeft, it.Lane));
            Assert.Equal(new[] { 8f, 7.5f }, merged.Items.Select(it => MathF.Round(it.Pos, 3)));
            // Straight on, mail keeps its lane; from the left side, whatever its lane, it comes into the left one.
            Assert.Equal(BeltNetwork.LaneRight, world.Belts.EntryLane(west, merged, BeltNetwork.LaneRight));
            Assert.Equal(BeltNetwork.LaneLeft, world.Belts.EntryLane(north, merged, BeltNetwork.LaneRight));
        }

        [Fact]
        public void TakingABeltDown_PutsTheMailOnIt_BackIntoTheIntake_AndTheRestKeepsItsPlace()
        {
            var (world, host) = InPrep();
            Assert.Equal(OpResult.Ok, Line(world, host, 6, Row, 9, Row, 0));
            world.Step();
            var s = world.Belts.Segments.Single();
            var to = NumberOne(world);
            Assert.True(world.Belts.TryInsert(s, Letter(world, to), out var far));
            SimDriver.StepTicks(world, 2 * Tps);
            Assert.True(world.Belts.TryInsert(s, Letter(world, to), out var near));
            SimDriver.StepTicks(world, 10);
            int inIntake = world.Intake.Entries.Sum(e => e.Stack.Kind == StackKind.Mail ? e.Stack.Mail.Count : 0);

            // The first belt goes, with the letter on it; the one 4 m on keeps going on what is left.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RemoveConstruct(0, 6, Row)));
            Assert.Contains(world.Events.OfType<BeltItemRemovedEvent>(), e => e.MailId == near.Mail.Id);
            Assert.Equal(inIntake + 1, world.Intake.Entries.Sum(e => e.Stack.Kind == StackKind.Mail ? e.Stack.Mail.Count : 0));
            var rest = world.Belts.Segments.Single();
            Assert.Equal(3, rest.Tiles.Count);
            var kept = rest.Items.Single();
            Assert.Equal(far.Mail.Id, kept.Mail.Id);
            Assert.InRange(kept.Pos, 2.0f, 2.8f);
            Assert.Contains(world.Events.OfType<BeltStateEvent>(), e => e.X == 7 && e.Y == Row && e.Items.Single().MailId == far.Mail.Id);
        }

        [Fact]
        public void MailJustPutOn_StaysOnTheBelt_WhenABeltIsBuiltElsewhere()
        {
            // Its rear still hangs behind the head for a quarter of a second: a recompile used to
            // count that as no room and put it back into the Intake.
            var (world, host) = InPrep();
            Assert.Equal(OpResult.Ok, Line(world, host, 6, Row, 9, Row, 0));
            world.Step();
            var s = world.Belts.Segments.Single();
            Assert.True(world.Belts.TryInsert(s, Letter(world, NumberOne(world)), out var letter));
            Assert.True(world.Belts.TryInsert(s, Letter(world, NumberOne(world)), out var second));
            world.Step();
            Assert.All(s.Items, it => Assert.True(it.Pos < it.Length));
            Assert.Equal(OpResult.Ok, Line(world, host, 8, Row - 1, 9, Row - 1, 2));
            Assert.DoesNotContain(world.Events.OfType<BeltItemRemovedEvent>(), e => e.MailId == letter.Mail.Id || e.MailId == second.Mail.Id);
            var kept = world.Belts.SegmentAt(6, Row)!;
            Assert.Equal(new[] { letter.Mail.Id, second.Mail.Id }.OrderBy(x => x), kept.Items.Select(it => it.Mail.Id).OrderBy(x => x));
        }

        [Fact]
        public void ALoopOfBelts_IsOneSegment_ThatFeedsItself()
        {
            var (world, host) = InPrep();
            // A 2 × 2 ring: east, south, west, north.
            Assert.Equal(OpResult.Ok, Line(world, host, 8, Row - 1, 8, Row - 1, 0));
            Assert.Equal(OpResult.Ok, Line(world, host, 9, Row - 1, 9, Row - 1, 1));
            Assert.Equal(OpResult.Ok, Line(world, host, 9, Row, 9, Row, 2));
            Assert.Equal(OpResult.Ok, Line(world, host, 8, Row, 8, Row, 3));
            world.Step();
            var s = world.Belts.Segments.Single();
            Assert.Same(s, s.Next);
            Assert.Equal(8 + (Row - 1) * world.Map.Cols, s.Head);
            Assert.True(world.Belts.TryInsert(s, Letter(world, NumberOne(world)), out var item));
            SimDriver.StepTicks(world, 10 * Tps);
            // Round and round: never lost, never stuck.
            var now = s.Items.Single();
            Assert.Equal(item.Mail.Id, now.Mail.Id);
            float before = now.Pos;
            SimDriver.StepTicks(world, 15);
            Assert.NotEqual(before, s.Items.Single().Pos);
        }
    
        /// <summary>The 2 × 2 ring of <see cref="ALoopOfBelts_IsOneSegment_ThatFeedsItself"/>, 8 m round.</summary>
        private (SimWorld World, BeltSegment Ring) Ring()
        {
            var (world, host) = InPrep();
            Assert.Equal(OpResult.Ok, Line(world, host, 8, Row - 1, 8, Row - 1, 0));
            Assert.Equal(OpResult.Ok, Line(world, host, 9, Row - 1, 9, Row - 1, 1));
            Assert.Equal(OpResult.Ok, Line(world, host, 9, Row, 9, Row, 2));
            Assert.Equal(OpResult.Ok, Line(world, host, 8, Row, 8, Row, 3));
            world.Step();
            var s = world.Belts.Segments.Single();
            Assert.Same(s, s.Next);
            return (world, s);
        }

        /// <summary>Letters on a ring's lane, a little apart, from the head on.</summary>
        private void Fill(SimWorld world, BeltSegment s, byte lane, int count, float spacing)
        {
            float len = s.LaneLength(lane);
            for (int k = 0; k < count; k++)
            {
                var mail = Letter(world, NumberOne(world));
                world.Belts.Add(s, new BeltItem { Mail = mail, Pos = len - 0.01f - k * spacing, Lane = lane, Length = Db.MailKinds[mail.Kind].BeltLength });
            }
        }

        [Fact]
        public void RoundALoop_EveryLetterKeepsItsLane()
        {
            // Design choice 201: the loop's head is a corner, which was taken for a side feed: all its mail ended in one lane.
            var (world, s) = Ring();
            Fill(world, s, BeltNetwork.LaneLeft, 4, 1.5f);
            Fill(world, s, BeltNetwork.LaneRight, 4, 0.8f);
            var lanes = s.Items.ToDictionary(it => it.Mail.Id, it => it.Lane);
            SimDriver.StepTicks(world, 20 * Tps);
            Assert.Equal(8, s.Items.Count);
            Assert.All(s.Items, it => Assert.Equal(lanes[it.Mail.Id], it.Lane));
        }

        [Fact]
        public void ALoopsSeam_PassesLettersAsCloseAsTheyRide()
        {
            // Design choice 201: the seam wanted a letter's length clear past the head, so a full ring passed one letter every
            // 0.5 s (two lengths at 2 m/s). 14 letters on 8 m of one lane go round as fast as the belt runs them: 3.5 a second.
            var (world, s) = Ring();
            Fill(world, s, BeltNetwork.LaneLeft, 14, 0.55f);
            var pos = s.Items.ToDictionary(it => it.Mail.Id, it => it.Pos);
            int wraps = 0;
            for (int t = 0; t < 10 * Tps; t++)
            {
                world.Step();
                foreach (var it in s.Items)
                {
                    if (it.Pos < pos[it.Mail.Id] - 1f) wraps++;
                    pos[it.Mail.Id] = it.Pos;
                }
            }
            Assert.InRange(wraps, 30, 36);
        }

        [Fact]
        public void ALoopsChecksum_IsTheSame_WhereverItsSeamIs()
        {
            // Design choice 201: the order round a ring has no first; a client a tick off at a wrap asked for a resync.
            var (world, s) = Ring();
            Fill(world, s, BeltNetwork.LaneLeft, 5, 1.2f);
            Fill(world, s, BeltNetwork.LaneRight, 3, 1.0f);
            uint hash = BeltNetwork.Checksum(s);
            var orders = new System.Collections.Generic.HashSet<string>();
            for (int t = 0; t < 10 * Tps; t++)
            {
                world.Step();
                orders.Add(string.Join(",", s.Items.Select(it => it.Mail.Id)));
                Assert.Equal(hash, BeltNetwork.Checksum(s));
            }
            Assert.True(orders.Count > 4, "the ring did not go round");
            // What is on it still counts: one letter fewer is another hash.
            world.Belts.RemoveMail(s.Items[0].Mail.Id);
            Assert.NotEqual(hash, BeltNetwork.Checksum(s));
        }

        [Fact]
        public void TheIntakesOutfeed_FeedsABeltFacingAway_OldestMailFirst_AndOnlyThatOne()
        {
            var (world, host) = InPrep();
            var belts = world.Belts;
            // The tile north of the Intake's, the belt facing north, away from the counter.
            Assert.Equal((6, 8), (belts.OutfeedX, belts.OutfeedZ));
            Assert.Equal(OpResult.Ok, BuildRules.CheckTile(world.Map, world.Constructs, 6, 8));
            SimDriver.Teleport(host, TileCentre(8), TileCentre(7) + 1f);
            var to = NumberOne(world);
            var other = world.Map.Destinations.First(d => d.Address.Number == 2);
            // Turned the wrong way, nothing comes.
            Assert.Equal(OpResult.Ok, Line(world, host, 6, 8, 6, 8, 0));
            Assert.True(world.Give(world.Intake, ItemStack.OfMail(TestContent.Mail("letter", to.Address, 905))));
            Assert.True(world.Give(world.Intake, ItemStack.OfMail(TestContent.Mail("small", other.Address, 903))));
            Assert.True(world.Give(world.Intake, ItemStack.OfMail(TestContent.Mail("letter", to.Address, 909))));
            SimDriver.StepTicks(world, 30);
            Assert.Null(world.Belts.Outfeed);
            Assert.Equal(0, world.Belts.ItemCount);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RemoveConstruct(0, 6, 8)));

            // North, then east along the row: the Intake's mail comes out oldest first.
            Assert.Equal(OpResult.Ok, Line(world, host, 6, 7, 10, 7, 0));
            world.Submit(host.Id, SimRequest.PlaceLine(0, Belt.Index, 6, 8, 6, 8, BeltNetwork.OutfeedRotation));
            var order = new System.Collections.Generic.List<uint>();
            for (int i = 0; i < 3 * Tps; i++)
            {
                world.Events.Clear();
                world.Step();
                order.AddRange(world.Events.OfType<BeltItemAddedEvent>().Select(e => e.Item.MailId));
            }
            Assert.Equal(new uint[] { 903, 905, 909 }, order);
            Assert.Equal(0, world.Intake.Entries.Sum(e => e.Stack.Count));
            var outfeed = world.Belts.Outfeed!;
            Assert.Equal(6 + 8 * world.Map.Cols, outfeed.Head);
            Assert.Equal(6, outfeed.Tiles.Count);
            Assert.Equal(3, outfeed.Items.Count);
            Assert.True(outfeed.Items.Min(it => it.Pos) > 1f);
        }

        [Fact]
        public void OnTheIsland_TheOutfeedTile_CanTakeABelt()
        {
            for (uint seed = 1; seed <= 20; seed++)
            {
                var world = new SimWorld(Db, new SimSettings { Seed = seed, MapId = WorldGenerator.SmallIsland, Raids = false });
                var belts = world.Belts;
                Assert.Equal(OpResult.Ok, BuildRules.CheckTile(world.Map, world.Constructs, belts.OutfeedX, belts.OutfeedZ));
                // And somewhere to go from it: the tile north of it, or one beside that.
                int x = belts.OutfeedX, z = belts.OutfeedZ - 1;
                Assert.True(new[] { (x, z), (x + 1, z + 1), (x - 1, z + 1) }.Any(t => BuildRules.CheckTile(world.Map, world.Constructs, t.Item1, t.Item2) == OpResult.Ok),
                    $"seed {seed}: the outfeed at ({x}, {z + 1}) leads nowhere");
            }
        }
    
        private OpResult Put(SimWorld world, Player p, string building, int tx, int tz, int rotation) =>
            SimDriver.Request(world, p, SimRequest.PlaceConstruct(0, Db.Building(building).Index, tx, tz, rotation));

        [Fact]
        public void ASplitter_HandsMailFrontLeftRight_InTurn_SkippingAWayThatIsFull()
        {
            var (world, host) = InPrep();
            SimDriver.Teleport(host, TileCentre(10), TileCentre(5));
            Assert.Equal(OpResult.Ok, Line(world, host, 8, 5, 9, 5, 0));
            Assert.Equal(OpResult.Ok, Put(world, host, "splitter", 10, 5, 0));
            Assert.Equal(OpResult.Ok, Put(world, host, "belt_mk1", 11, 5, 0));
            Assert.Equal(OpResult.Ok, Put(world, host, "belt_mk1", 10, 4, 3));
            Assert.Equal(OpResult.Ok, Put(world, host, "belt_mk1", 10, 6, 1));
            world.Step();
            var belts = world.Belts;
            var splitter = belts.SegmentAt(10, 5)!;
            Assert.Single(splitter.Tiles);
            Assert.Equal(BeltEndKind.Split, splitter.End);
            var front = belts.SegmentAt(11, 5)!;
            var left = belts.SegmentAt(10, 4)!;
            var right = belts.SegmentAt(10, 6)!;
            Assert.Equal(new[] { front, left, right }, splitter.Outs);
            Assert.Same(splitter, belts.SegmentAt(9, 5)!.Next);

            var input = belts.SegmentAt(8, 5)!;
            var to = NumberOne(world);
            var into = new System.Collections.Generic.List<BeltSegment>();
            for (int i = 0; i < 8 * Tps; i++)
            {
                if (i % 10 == 0 && i < 60) world.PutOnBelt(input, Letter(world, to));
                world.Events.Clear();
                world.Step();
                foreach (var m in world.Events.OfType<BeltItemMovedEvent>())
                    into.Add(belts.SegmentByHead(m.Y * world.Map.Cols + m.X)!);
            }
            var outs = into.Where(sg => sg != splitter).ToList();
            Assert.Equal(new[] { front, left, right, front, left, right }, outs);
            Assert.Equal((2, 2, 2), (front.Items.Count, left.Items.Count, right.Items.Count));

            // The left way full (a 2 m belt holds four a lane): the next four go front and right only.
            for (int i = 0; i < 4 * Tps; i++)
            {
                if (i % 8 == 0) world.PutOnBelt(left, Letter(world, to));
                world.Step();
            }
            Assert.Equal(8, left.Items.Count);
            into.Clear();
            for (int i = 0; i < 4 * Tps; i++)
            {
                if (i % 10 == 0 && i < 40) world.PutOnBelt(input, Letter(world, to));
                world.Events.Clear();
                world.Step();
                foreach (var m in world.Events.OfType<BeltItemMovedEvent>())
                    into.Add(belts.SegmentByHead(m.Y * world.Map.Cols + m.X)!);
            }
            Assert.Equal(new[] { front, right, front, right }, into.Where(sg => sg != splitter));
            Assert.Equal((4, 8, 4), (front.Items.Count, left.Items.Count, right.Items.Count));
        }

        [Fact]
        public void AMerger_TakesItsInputsInTurn_OntoItsOneOutput()
        {
            var (world, host) = InPrep();
            SimDriver.Teleport(host, TileCentre(10), TileCentre(5));
            Assert.Equal(OpResult.Ok, Put(world, host, "belt_mk1", 9, 5, 0));
            Assert.Equal(OpResult.Ok, Put(world, host, "belt_mk1", 10, 4, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, "belt_mk1", 10, 6, 3));
            Assert.Equal(OpResult.Ok, Put(world, host, "merger", 10, 5, 0));
            Assert.Equal(OpResult.Ok, Line(world, host, 11, 5, 12, 5, 0));
            world.Step();
            var belts = world.Belts;
            var merger = belts.SegmentAt(10, 5)!;
            var ins = new[] { belts.SegmentAt(9, 5)!, belts.SegmentAt(10, 4)!, belts.SegmentAt(10, 6)! };
            Assert.Equal(3, merger.Ins.Count);
            Assert.All(ins, i => Assert.Same(merger, i.Next));
            var output = belts.SegmentAt(11, 5)!;
            Assert.Same(output, merger.Next);

            // Three letters on each input, all at once: they come out one input after another.
            var to = NumberOne(world);
            var from = new System.Collections.Generic.Dictionary<uint, BeltSegment>();
            for (int k = 0; k < 3; k++)
            {
                foreach (var i in ins)
                {
                    var letter = Letter(world, to);
                    if (world.PutOnBelt(i, letter)) from[letter.Id] = i;
                }
                SimDriver.StepTicks(world, 8);
            }
            var order = new System.Collections.Generic.List<BeltSegment>();
            for (int t = 0; t < 10 * Tps; t++)
            {
                world.Events.Clear();
                world.Step();
                foreach (var m in world.Events.OfType<BeltItemMovedEvent>())
                    if (m.X == 10 && m.Y == 5) order.Add(from[m.MailId]);
            }
            Assert.Equal(9, from.Count);
            Assert.Equal(9, order.Count);
            // In turn: no input twice in a row while another had mail waiting.
            for (int k = 1; k < 6; k++) Assert.NotSame(order[k - 1], order[k]);
            Assert.All(ins, i => Assert.Equal(3, order.Count(o => o == i)));
        }

        [Fact]
        public void ExpressLane_MovesTheMailHalfAgainAsFast()
        {
            var (world, host) = InPrep();
            Assert.Equal(OpResult.Ok, Line(world, host, 6, Row, 9, Row, 0));
            for (int i = 0; i < 10; i++) Assert.Equal(OpResult.Ok, world.GrantPerk(host, Db.Perk("express_lane")));
            world.Step();
            var s = world.Belts.Segments.Single();
            Assert.True(world.Belts.TryInsert(s, Letter(world, NumberOne(world)), out _));
            SimDriver.StepTicks(world, Tps);
            Assert.InRange(s.Items[0].Pos, 2.9f, 3.1f);
        }

        [Fact]
        public void Presort_PutsTheIntakesMailOut_AStreetAtATime()
        {
            var (world, host) = InPrep();
            Assert.Equal(OpResult.Ok, world.GrantPerk(host, Db.Perk("presort")));
            SimDriver.Teleport(host, TileCentre(8), TileCentre(7) + 1f);
            var larch = NumberOne(world).Address;
            var elsewhere = new AddressId(larch.District, larch.Street + 1, 3);
            // Oldest first would be 901, 902, 903, 904; a street at a time it is 901, 903, then the other street's.
            Assert.True(world.Give(world.Intake, ItemStack.OfMail(TestContent.Mail("letter", larch, 901))));
            Assert.True(world.Give(world.Intake, ItemStack.OfMail(TestContent.Mail("letter", elsewhere, 902))));
            Assert.True(world.Give(world.Intake, ItemStack.OfMail(TestContent.Mail("letter", larch, 903))));
            Assert.True(world.Give(world.Intake, ItemStack.OfMail(TestContent.Mail("letter", elsewhere, 904))));
            Assert.Equal(OpResult.Ok, Line(world, host, 6, 7, 10, 7, 0));
            world.Submit(host.Id, SimRequest.PlaceLine(0, Belt.Index, 6, 8, 6, 8, BeltNetwork.OutfeedRotation));
            var order = new System.Collections.Generic.List<uint>();
            for (int i = 0; i < 4 * Tps; i++)
            {
                world.Events.Clear();
                world.Step();
                order.AddRange(world.Events.OfType<BeltItemAddedEvent>().Select(e => e.Item.MailId));
            }
            Assert.Equal(new uint[] { 901, 903, 902, 904 }, order);
        }

        [Fact]
        public void PlacingABelt_OnAnExistingBelt_ReorientsFree_KeepsHpAndMail_AndKeepsRealBlockersBlocked()
        {
            var (world, host) = InPrep(planks: 1, ingots: 1);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 7, Row, 0)));
            world.Step();
            var built = world.Constructs.At(7, Row)!;
            world.DamageConstruct(built, 30f);
            Assert.Equal(50, built.Hp);
            var seg = world.Belts.SegmentAt(7, Row)!;
            Assert.True(world.Belts.TryInsert(seg, Letter(world, NumberOne(world)), out var letter));
            world.Step();
            Assert.Equal((0, 0), (Count(host.Inventory, "plank"), Count(host.Inventory, "iron_ingot")));

            // Empty pockets: re-orienting the existing belt in place is free, keeps its HP and its mail.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 7, Row, 3)));
            var turned = world.Constructs.At(7, Row)!;
            Assert.Equal((Belt, (byte)3, 50), (turned.Def, turned.Rotation, turned.Hp));
            Assert.Equal(letter.Mail.Id, world.Belts.SegmentAt(7, Row)!.Items.Single().Mail.Id);

            // Exact same belt and rotation: idempotent no-op, no extra ConstructPlacedEvent.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 7, Row, 3)));
            Assert.Empty(world.Events.OfType<ConstructPlacedEvent>());
            Assert.Equal(50, world.Constructs.At(7, Row)!.Hp);

            // Real blockers stay blocked: wall, splitter, elevated belt, mailbox tile; ground belts may cross streets while walls stay OnStreet.
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("log"), 3)));
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("plank"), 10)));
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("iron_ingot"), 10)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Db.Building("wall_wood").Index, 8, Row, 0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Db.Building("splitter").Index, 9, Row, 0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Db.Building("belt_mk1_elevated").Index, 10, Row, 0)));

            Assert.Equal(OpResult.Blocked, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 8, Row, 1)));
            Assert.Equal(OpResult.Blocked, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 9, Row, 1)));
            Assert.Equal(OpResult.Blocked, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 10, Row, 1)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 7, Row + 1, 1)));
            Assert.Equal(OpResult.OnStreet, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Db.Building("wall_wood").Index, 8, Row + 1, 0)));
            Assert.Equal(OpResult.Blocked, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, MailboxTx, Row, 0)));
        }

        [Fact]
        public void ADragLine_StartingOrEndingOnAnExistingBelt_ConnectsAndChargesOnlyNewTiles()
        {
            // Lay 3 belts east (6..8, Row), leaving 2 planks and 2 ingots.
            var (world, host) = InPrep(planks: 5, ingots: 5);
            Assert.Equal(OpResult.Ok, Line(world, host, 6, Row, 8, Row, 0));
            Assert.Equal((2, 2), (Count(host.Inventory, "plank"), Count(host.Inventory, "iron_ingot")));

            // Drag north starting ON (8, Row) to (8, Row - 2): re-orients (8, Row) free and builds 2 new tiles.
            Assert.Equal(OpResult.Ok, Line(world, host, 8, Row, 8, Row - 2, 3));
            Assert.Equal((0, 0), (Count(host.Inventory, "plank"), Count(host.Inventory, "iron_ingot")));
            Assert.Equal(3, world.Constructs.At(8, Row)!.Rotation);
            Assert.Equal(3, world.Constructs.At(8, Row - 1)!.Rotation);
            Assert.Equal(3, world.Constructs.At(8, Row - 2)!.Rotation);
            world.Step();
            var seg = Assert.Single(world.Belts.Segments);
            Assert.Equal(5, seg.Tiles.Count);

            // Drag west ENDING ON (8, Row) from (10, Row) with 2 planks: builds (10, Row) & (9, Row) and re-orients (8, Row) free.
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("plank"), 2)));
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("iron_ingot"), 2)));
            Assert.Equal(OpResult.Ok, Line(world, host, 10, Row, 8, Row, 2));
            Assert.Equal((0, 0), (Count(host.Inventory, "plank"), Count(host.Inventory, "iron_ingot")));
            Assert.Equal(2, world.Constructs.At(10, Row)!.Rotation);
            Assert.Equal(2, world.Constructs.At(9, Row)!.Rotation);
            Assert.Equal(2, world.Constructs.At(8, Row)!.Rotation);
        }

        [Fact]
        public void UpgradingAConveyorBeltToFastBelt_InPlace_NetsOnlyTheExtraMaterial()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false });
            var host = world.AddPlayer("host")!;
            world.SetPlaytest(host, PlaytestFlags.None, startShift: 3);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            world.Economy.AddLoot(1000);
            var po = world.Map.PostOffice;
            SimDriver.Teleport(host, po.ShopX + 1.0f, po.ShopZ);
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.Buy(0, Db.ShopItem("bp_fast_belts").Index)));
            SimDriver.Teleport(host, TileCentre(9), TileCentre(Row) + 1f);
            SimDriver.StepTicks(world, 15);

            // Build 2 Mk1 belts (cost 2 planks, 2 ingots), leaving 0 planks and 2 ingots.
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("plank"), 2)));
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("iron_ingot"), 4)));
            Assert.Equal(OpResult.Ok, Line(world, host, 7, Row, 8, Row, 0));
            Assert.Equal((0, 2), (Count(host.Inventory, "plank"), Count(host.Inventory, "iron_ingot")));

            // Drag Fast Belt over both in Prep: net cost is 1 ingot per tile (0 planks needed!).
            var fast = Db.Building("belt_mk2");
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceLine(0, fast.Index, 7, Row, 8, Row, 0)));
            Assert.Equal((0, 0), (Count(host.Inventory, "plank"), Count(host.Inventory, "iron_ingot")));
            Assert.Equal(fast, world.Constructs.At(7, Row)!.Def);
            Assert.Equal(fast, world.Constructs.At(8, Row)!.Def);
        }

        [Fact]
        public void CurvedCorner_InnerLaneArrivesBeforeOuterLane_AndPathHasNoTeleport()
        {
            var (world, host) = InPrep(planks: 10, ingots: 10);
            SimDriver.Teleport(host, TileCentre(9), TileCentre(5));
            SimDriver.StepTicks(world, 2);
            // Right-turn L-belt on open grass north of the PO: (8, 5) East -> (9, 5) South -> (9, 6) South.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 8, 5, 0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 9, 5, 1)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 9, 6, 1)));
            world.Step();
            var seg = Assert.Single(world.Belts.Segments);
            Assert.Equal(3, seg.Tiles.Count);

            // Corner lane lengths: inner (Right on right-turn) < center (Both) < outer (Left).
            Assert.Equal(BeltNetwork.TurnRight, world.Belts.TurnAt(9, 5));
            Assert.Equal(4f + BeltNetwork.CornerInnerLength, seg.LaneLength(BeltNetwork.LaneRight), 3);
            Assert.Equal(4f + BeltNetwork.CornerCenterLength, seg.LaneLength(BeltNetwork.LaneBoth), 3);
            Assert.Equal(4f + BeltNetwork.CornerOuterLength, seg.LaneLength(BeltNetwork.LaneLeft), 3);

            // Check path and heading continuity across the corner tile for all lanes: no teleport jump or 90° snap!
            foreach (byte lane in new[] { BeltNetwork.LaneLeft, BeltNetwork.LaneRight, BeltNetwork.LaneBoth })
            {
                float len = seg.LaneLength(lane);
                world.Belts.PointAt(seg, 0f, lane, out float px, out float pz, out float pyaw);
                int steps = (int)MathF.Ceiling(len / 0.1f);
                for (int step = 1; step <= steps; step++)
                {
                    float pos = MathF.Min(len, step * 0.1f);
                    world.Belts.PointAt(seg, pos, lane, out float x, out float z, out float yaw);
                    float dist = MathF.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz));
                    Assert.True(dist <= 0.11f, $"lane {lane} jumped {dist:0.000} m at pos {pos:0.00} (from {px:0.00},{pz:0.00} to {x:0.00},{z:0.00})");
                    float dyaw = MathF.Abs(MathF.Atan2(MathF.Sin(yaw - pyaw), MathF.Cos(yaw - pyaw)));
                    Assert.True(dyaw <= 0.25f, $"lane {lane} yaw snapped {dyaw:0.000} rad at pos {pos:0.00}");
                    px = x; pz = z; pyaw = yaw;
                }
            }

            // Place one letter in each lane simultaneously at Pos = 0: on a right turn, Right (inner) must reach the end before Left (outer).
            var to = NumberOne(world);
            world.Belts.Add(seg, new BeltItem { Mail = Letter(world, to), Pos = 0f, Lane = BeltNetwork.LaneLeft, Length = 0.5f });
            world.Belts.Add(seg, new BeltItem { Mail = Letter(world, to), Pos = 0f, Lane = BeltNetwork.LaneRight, Length = 0.5f });
            int rightTicks = -1, leftTicks = -1;
            for (int tick = 1; tick <= 150; tick++)
            {
                world.Step();
                foreach (var it in seg.Items)
                {
                    if (it.Lane == BeltNetwork.LaneRight && rightTicks < 0 && it.Pos >= seg.LaneLength(BeltNetwork.LaneRight) - 1e-3f) rightTicks = tick;
                    if (it.Lane == BeltNetwork.LaneLeft && leftTicks < 0 && it.Pos >= seg.LaneLength(BeltNetwork.LaneLeft) - 1e-3f) leftTicks = tick;
                }
            }
            Assert.True(rightTicks > 0 && leftTicks > 0 && rightTicks < leftTicks - 15,
                $"expected inner lane (right={rightTicks}) to finish well before outer lane (left={leftTicks})");
        }

        [Fact]
        public void CurvedCorners_AutoFormLeftAndRight_NotWhenBackFedOrDualSideFed()
        {
            var (world, host) = InPrep(planks: 40, ingots: 40);
            SimDriver.Teleport(host, TileCentre(10), TileCentre(5));
            SimDriver.StepTicks(world, 2);

            // 1. Left turn: (8, 6) East -> (9, 6) North -> (9, 5) North. Preview matches compiled InDirAt.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 8, 6, 0)));
            world.Step();
            Assert.Equal(0, world.Belts.PreviewInDir(9, 6, Belt, 3)); // Fed from East (0) into North (3) -> left turn!
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 9, 6, 3)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 9, 5, 3)));
            world.Step();
            Assert.Equal(0, world.Belts.InDirAt(9, 6));
            Assert.Equal(BeltNetwork.TurnLeft, world.Belts.TurnAt(9, 6));
            var leftSeg = Assert.Single(world.Belts.Segments);
            Assert.Equal(4f + BeltNetwork.CornerInnerLength, leftSeg.LaneLength(BeltNetwork.LaneLeft), 3);
            Assert.Equal(4f + BeltNetwork.CornerOuterLength, leftSeg.LaneLength(BeltNetwork.LaneRight), 3);

            // 2. Adding a back feeder at (9, 7) facing North turns (9, 6) back into a straight belt (T-junction).
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 9, 7, 3)));
            world.Step();
            Assert.Equal(3, world.Belts.InDirAt(9, 6));
            Assert.Equal(BeltNetwork.TurnNone, world.Belts.TurnAt(9, 6));
            // Side belt feeding into straight belt forces that side's lane (East feeder into North belt = left side -> LaneLeft).
            var sideSeg = world.Belts.SegmentAt(8, 6)!;
            var mainSeg = world.Belts.SegmentAt(9, 6)!;
            Assert.Equal(BeltNetwork.LaneLeft, world.Belts.EntryLane(sideSeg, mainSeg, BeltNetwork.LaneRight));

            // 3. Remove back feeder and add a second opposite side feeder at (10, 6) facing West -> dual-side-fed stays straight!
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RemoveConstruct(0, 9, 7)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 10, 6, 2)));
            world.Step();
            Assert.Equal(BeltNetwork.TurnNone, world.Belts.TurnAt(9, 6));

            // 4. Remove west-facing side feeder, replace (8, 6) with West-facing (head-to-head with nothing): remove (8,6), put head-to-head at (9, 4) South vs (9, 5) North -> stays straight!
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RemoveConstruct(0, 10, 6)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RemoveConstruct(0, 8, 6)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 9, 4, 1)));
            world.Step();
            Assert.Equal(BeltNetwork.TurnNone, world.Belts.TurnAt(9, 5));

            // 5. Splitter and Merger never curve even when side-fed; splitter feeding a corner head curves that head and preserves both lanes.
            SimDriver.Teleport(host, TileCentre(11), TileCentre(6));
            SimDriver.StepTicks(world, 2);
            var splitter = Db.Building("splitter");
            var merger = Db.Building("merger");
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, splitter.Index, 10, 5, 0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 11, 5, 1))); // fed from West by splitter, faces South -> right turn!
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 10, 6, 3))); // feeds splitter from South (ignored)
            SimDriver.Teleport(host, TileCentre(12), TileCentre(5));
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, merger.Index, 12, 6, 1)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 13, 6, 2))); // feeds merger from East
            world.Step();
            Assert.Equal(BeltNetwork.TurnNone, world.Belts.TurnAt(10, 5));
            Assert.Equal(BeltNetwork.TurnNone, world.Belts.TurnAt(12, 6));
            Assert.Equal(BeltNetwork.TurnRight, world.Belts.TurnAt(11, 5));
            // Feeding into a curved corner head preserves both lanes rather than collapsing them.
            var splitSeg = world.Belts.SegmentAt(10, 5)!;
            var cornerHead = world.Belts.SegmentAt(11, 5)!;
            Assert.Equal(BeltNetwork.LaneLeft, world.Belts.EntryLane(splitSeg, cornerHead, BeltNetwork.LaneLeft));
            Assert.Equal(BeltNetwork.LaneRight, world.Belts.EntryLane(splitSeg, cornerHead, BeltNetwork.LaneRight));

            // 6. Elevated belts auto-curve on the street level too, and ignore ground-level feeders.
            var elevated = Db.Building("belt_mk1_elevated");
            SimDriver.Teleport(host, TileCentre(9), TileCentre(13) + 1.5f);
            SimDriver.StepTicks(world, 2);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, elevated.Index, 8, 13, 0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, elevated.Index, 9, 13, 1)));
            world.Step();
            Assert.Equal(BeltNetwork.TurnRight, world.Belts.TurnAt(9, 13));

            // 7. Closed 2x2 ring has every tile curved (including its segment head).
            var (ringWorld, ringSeg) = Ring();
            foreach (int tile in ringSeg.Tiles)
                Assert.Equal(BeltNetwork.TurnRight, ringWorld.Belts.TurnAt(tile % ringWorld.Map.Cols, tile / ringWorld.Map.Cols));
        }

        [Fact]
        public void CurvedBelts_OverManyTicks_AreDeterministic_AndNeverLoseOrReorderMail()
        {
            (SimWorld World, BeltSegment Seg, uint[] LeftIds, uint[] RightIds, uint CargoId) RunSCurve()
            {
                var (world, host) = InPrep(planks: 30, ingots: 30);
                SimDriver.Teleport(host, TileCentre(10), TileCentre(5));
                SimDriver.StepTicks(world, 2);
                // S-curve: East -> South (right turn) -> East (left turn) -> East -> East (7 tiles).
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 8, 5, 0)));
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 9, 5, 1)));
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 9, 6, 0)));
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 10, 6, 0)));
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 11, 6, 0)));
                SimDriver.Teleport(host, TileCentre(12), TileCentre(6));
                SimDriver.StepTicks(world, 2);
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 12, 6, 0)));
                Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 13, 6, 0)));
                world.Step();
                var seg = Assert.Single(world.Belts.Segments);
                Assert.Equal(BeltNetwork.TurnRight, world.Belts.TurnAt(9, 5));
                Assert.Equal(BeltNetwork.TurnLeft, world.Belts.TurnAt(9, 6));
                // One right turn + one left turn cancels out: both single lanes have identical total length!
                Assert.Equal(seg.LaneLength(BeltNetwork.LaneLeft), seg.LaneLength(BeltNetwork.LaneRight), 3);

                var to = NumberOne(world);
                uint localMailId = 870000u;
                var leftIds = new uint[4];
                var rightIds = new uint[4];
                uint cargoId = 0;
                int nextL = 0, nextR = 0;
                for (int tick = 0; tick < 360; tick++)
                {
                    if (tick % 18 == 0 && nextL < leftIds.Length)
                    {
                        var m = TestContent.Mail("letter", to.Address, localMailId++, world.Run.Shift);
                        leftIds[nextL++] = m.Id;
                        world.Belts.Add(seg, new BeltItem { Mail = m, Pos = 0f, Lane = BeltNetwork.LaneLeft, Length = 0.5f });
                    }
                    if (tick % 18 == 6 && nextR < rightIds.Length)
                    {
                        var m = TestContent.Mail("letter", to.Address, localMailId++, world.Run.Shift);
                        rightIds[nextR++] = m.Id;
                        world.Belts.Add(seg, new BeltItem { Mail = m, Pos = 0f, Lane = BeltNetwork.LaneRight, Length = 0.5f });
                    }
                    if (tick == 120)
                    {
                        var cargo = new MailItem { Id = 880001u, Kind = Db.MailKind("cargo").Index, Address = to.Address, Value = 10, SpawnShift = 1, DeadlineShift = 2 };
                        cargoId = cargo.Id;
                        world.Belts.Add(seg, new BeltItem { Mail = cargo, Pos = 0f, Lane = BeltNetwork.LaneBoth, Length = Db.MailKind("cargo").BeltLength });
                    }
                    world.Step();
                }
                return (world, seg, leftIds, rightIds, cargoId);
            }

            var a = RunSCurve();
            var b = RunSCurve();
            Assert.Equal(9, a.Seg.Items.Count);
            Assert.Equal(BeltNetwork.Checksum(a.Seg), BeltNetwork.Checksum(b.Seg));
            Assert.Equal(a.Seg.Items.Select(x => (x.Mail.Id, x.Lane, x.Pos)), b.Seg.Items.Select(x => (x.Mail.Id, x.Lane, x.Pos)));
            // Every piece survived and FIFO order is preserved per lane, with cargo behind the earlier letters.
            Assert.Equal(a.LeftIds, a.Seg.Items.Where(x => x.Lane == BeltNetwork.LaneLeft).Select(x => x.Mail.Id).ToArray());
            Assert.Equal(a.RightIds, a.Seg.Items.Where(x => x.Lane == BeltNetwork.LaneRight).Select(x => x.Mail.Id).ToArray());
            Assert.Contains(a.Seg.Items, x => x.Mail.Id == a.CargoId && x.Lane == BeltNetwork.LaneBoth);
        }

        [Fact]
        public void RestingItemsAtABeltEnd_StayStrictlyPut_InSimAndSubTickPreview()
        {
            var (world, host) = InPrep(planks: 30, ingots: 30);
            SimDriver.Teleport(host, TileCentre(10), TileCentre(5));
            SimDriver.StepTicks(world, 2);

            // Both a straight dead-end belt and a curved dead-end belt.
            Assert.Equal(OpResult.Ok, Line(world, host, 8, 4, 11, 4, 0));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 8, 5, 0)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 9, 5, 1)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 9, 6, 1)));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PlaceConstruct(0, Belt.Index, 9, 7, 1)));
            world.Step();

            var straight = world.Belts.SegmentAt(8, 4)!;
            var curved = world.Belts.SegmentAt(8, 5)!;
            var to = NumberOne(world);
            foreach (var seg in new[] { straight, curved })
            {
                for (int k = 0; k < 6; k++)
                {
                    Assert.True(world.PutOnBelt(seg, Letter(world, to)));
                    SimDriver.StepTicks(world, 10);
                }
                SimDriver.StepTicks(world, 45);
                var cargo = new MailItem { Id = _nextMail++, Kind = Db.MailKind("cargo").Index, Address = to.Address, Value = 10, SpawnShift = 1, DeadlineShift = 2 };
                Assert.True(world.PutOnBelt(seg, cargo));
            }
            // Let every item settle against the belt ends.
            SimDriver.StepTicks(world, 180);

            foreach (var seg in new[] { straight, curved })
            {
                Assert.Equal(7, seg.Items.Count);
                float[] settled = seg.Items.Select(it => it.Pos).ToArray();
                float[] preview = new float[seg.Items.Count];
                // Sim positions remain bit-for-bit identical across 120 ticks, even when pushed or with speedMult > 1.
                for (int tick = 0; tick < 120; tick++)
                {
                    if (tick == 40) seg.PushTicks = 20;
                    world.Step();
                    for (int i = 0; i < seg.Items.Count; i++)
                        Assert.Equal(settled[i], seg.Items[i].Pos);
                    foreach (float ahead in new[] { 0f, SimConstants.TickDt * 0.5f, SimConstants.TickDt * 0.99f })
                    {
                        world.Belts.PreviewFrontPositions(seg, ahead, speedMult: 1.5f, preview);
                        for (int i = 0; i < seg.Items.Count; i++)
                            Assert.Equal(settled[i], preview[i]);
                    }
                }
            }

            // A moving item behind a gap STILL previews smoothly forward up to its frontier without overshooting.
            var moving = world.Belts.SegmentAt(8, 4)!;
            Assert.True(world.PutOnBelt(moving, Letter(world, to)));
            int lastIdx = moving.Items.Count - 1;
            float basePos = moving.Items[lastIdx].Pos;
            float[] movingPreview = new float[moving.Items.Count];
            world.Belts.PreviewFrontPositions(moving, SimConstants.TickDt * 0.5f, speedMult: 1f, movingPreview);
            Assert.Equal(basePos + moving.Speed * SimConstants.TickDt * 0.5f, movingPreview[lastIdx], 4);
            // All resting items ahead of it remain strictly untouched.
            for (int i = 0; i < lastIdx; i++)
                Assert.Equal(moving.Items[i].Pos, movingPreview[i]);
        }

        [Fact]
        public void PickBeltItem_TakesPieceIntoPockets_AndRefusesFullInventoryCargoAndInvalidStates()
        {
            var (world, host) = InPrep();
            Assert.Equal(OpResult.Ok, Line(world, host, 6, Row, 9, Row, 0));
            world.Step();
            var seg = world.Belts.SegmentAt(6, Row)!;
            var to = NumberOne(world);
            var letter = Letter(world, to);
            Assert.True(world.PutOnBelt(seg, letter));
            // Let the letter ride to the open end on tile 9 so its tile is fixed while testing refusals.
            SimDriver.StepTicks(world, 5 * Tps);
            Assert.Equal(seg.Length, seg.Items.Single().Pos, 3);

            // Empty tile (tile 6) refused with NotMail; non-belt tile refused with BadRequest.
            SimDriver.Teleport(host, TileCentre(6), TileCentre(Row) + 1f);
            SimDriver.StepTicks(world, Player.HistoryLength);
            Assert.Equal(OpResult.NotMail, SimDriver.Request(world, host, SimRequest.PickBeltItem(0, 6, Row)));
            Assert.Equal(OpResult.BadRequest, SimDriver.Request(world, host, SimRequest.PickBeltItem(0, 6, Row + 1)));

            // Too far from tile 9 refused with OutOfRange.
            SimDriver.Teleport(host, TileCentre(20), TileCentre(Row) + 1f);
            SimDriver.StepTicks(world, Player.HistoryLength);
            Assert.Equal(OpResult.OutOfRange, SimDriver.Request(world, host, SimRequest.PickBeltItem(0, 9, Row)));

            // Stand beside tile 9: dead, away, and closed phase refused.
            SimDriver.Teleport(host, TileCentre(9), TileCentre(Row) + 1f);
            SimDriver.StepTicks(world, Player.HistoryLength);
            host.Move.Dead = true;
            host.RespawnTick = world.Tick + 100;
            Assert.Equal(OpResult.Dead, SimDriver.Request(world, host, SimRequest.PickBeltItem(0, 9, Row)));
            host.Move.Dead = false;
            host.RespawnTick = 0;
            host.AwayUntilTick = world.Tick + 100;
            Assert.Equal(OpResult.NotAllowed, SimDriver.Request(world, host, SimRequest.PickBeltItem(0, 9, Row)));
            host.AwayUntilTick = 0;
            var savedPhase = world.Run.Phase;
            world.Run.Phase = RunPhase.Payday;
            Assert.Equal(OpResult.WrongPhase, SimDriver.Request(world, host, SimRequest.PickBeltItem(0, 9, Row)));
            world.Run.Phase = savedPhase;

            // Fill hotbar, inventory, and active backpack completely with 1x1 full stacks: DoesNotFit leaves item untouched on the belt.
            foreach (var e in host.Hotbar.Entries.ToList())
                if (e.X > 0) host.Hotbar.Remove(e.EntryId);
            foreach (var e in host.Inventory.Entries.ToList()) host.Inventory.Remove(e.EntryId);
            if (host.ActiveBackpack is { } bp)
                foreach (var e in bp.Entries.ToList()) bp.Remove(e.EntryId);
            var filler = Db.Item("stone");
            while (world.Give(host.Hotbar, ItemStack.OfItem(filler, filler.MaxStack))) { }
            while (world.Give(host.Inventory, ItemStack.OfItem(filler, filler.MaxStack))) { }
            if (host.ActiveBackpack is { } bpFill)
                while (world.Give(bpFill, ItemStack.OfItem(filler, filler.MaxStack))) { }
            world.Events.Clear();
            Assert.Equal(OpResult.DoesNotFit, SimDriver.Request(world, host, SimRequest.PickBeltItem(0, 9, Row)));
            Assert.Single(seg.Items);
            Assert.DoesNotContain(world.Events, e => e is BeltItemRemovedEvent);

            // Free one hotbar slot and pick: letter moves into pockets and emits BeltItemRemovedEvent.
            host.Hotbar.Remove(host.Hotbar.Entries.First(e => e.X > 0).EntryId);
            world.Events.Clear();
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PickBeltItem(0, 9, Row)));
            Assert.Empty(seg.Items);
            Assert.Equal(0, world.Belts.ItemCount);
            Assert.Contains(world.Events.OfType<BeltItemRemovedEvent>(), e => e.MailId == letter.Id);
            Assert.Contains(host.Hotbar.Entries, e => e.Stack.Kind == StackKind.Mail && e.Stack.Mail.Any(m => m.Id == letter.Id));

            // Cargo cannot be hand-carried: refused with NotAllowed and left on belt.
            var cargo = new MailItem { Id = _nextMail++, Kind = Db.MailKind("cargo").Index, Address = to.Address, Value = 10, SpawnShift = 1, DeadlineShift = 2 };
            Assert.True(world.PutOnBelt(seg, cargo));
            SimDriver.StepTicks(world, 5 * Tps);
            Assert.Equal(OpResult.NotAllowed, SimDriver.Request(world, host, SimRequest.PickBeltItem(0, 9, Row)));
            Assert.Single(seg.Items);
            Assert.Equal(cargo.Id, seg.Items[0].Mail.Id);
        }

        [Fact]
        public void PickBeltItem_ClearsJammedWrongAddressPieceAtMailbox_AndUnblocksTheNextCorrectPiece()
        {
            var (world, host) = InPrep();
            // Belt running east into mailbox of house #1 at (12, 12).
            Assert.Equal(OpResult.Ok, Line(world, host, 8, Row, 11, Row, 0));
            world.Step();
            var seg = world.Belts.SegmentAt(8, Row)!;
            Assert.Equal(BeltEndKind.Mailbox, seg.End);
            var house1 = NumberOne(world);
            var wrongHouse = world.Map.Houses.First(d => d.Id != house1.Id);

            // Start Delivery so the mailbox is open.
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);

            // Put wrong-address letter in left lane, then another wrong-address in right lane, then correct letter behind wrong in left lane.
            var wrongLeft = Letter(world, wrongHouse);
            var wrongRight = Letter(world, wrongHouse);
            var rightBehind = Letter(world, house1);
            Assert.True(world.PutOnBelt(seg, wrongLeft));
            Assert.True(world.PutOnBelt(seg, wrongRight));
            SimDriver.StepTicks(world, 15);
            Assert.True(world.PutOnBelt(seg, rightBehind));
            Assert.Equal(BeltNetwork.LaneLeft, seg.Items.Single(it => it.Mail.Id == wrongLeft.Id).Lane);
            Assert.Equal(BeltNetwork.LaneLeft, seg.Items.Single(it => it.Mail.Id == rightBehind.Id).Lane);

            // Advance until everything is jammed at the mailbox end: nothing delivered yet.
            int deliveriesBefore = world.Economy.ShiftDeliveries;
            SimDriver.StepTicks(world, 6 * Tps);
            Assert.Equal(deliveriesBefore, world.Economy.ShiftDeliveries);
            Assert.Equal(3, seg.Items.Count);

            // Stand on the north side of tile 11 (closer to left lane, which is north on an eastbound belt) and pick the jammed wrong letter.
            SimDriver.Teleport(host, TileCentre(11), TileCentre(Row) - 1.2f);
            SimDriver.StepTicks(world, Player.HistoryLength);
            world.Events.Clear();
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.PickBeltItem(0, 11, Row)));
            Assert.Contains(world.Events.OfType<BeltItemRemovedEvent>(), e => e.MailId == wrongLeft.Id);
            Assert.Contains(host.Hotbar.Entries.Concat(host.Inventory.Entries),
                e => e.Stack.Kind == StackKind.Mail && e.Stack.Mail.Any(m => m.Id == wrongLeft.Id));

            // Now the left lane is unblocked: the correct letter advances and is delivered automatically!
            world.Events.Clear();
            SimDriver.StepTicks(world, 2 * Tps);
            Assert.Equal(deliveriesBefore + 1, world.Economy.ShiftDeliveries);
            Assert.Contains(world.Events.OfType<DeliveredEvent>(), e => e.MailId == rightBehind.Id && e.DestId == house1.Id);
            // Only the untouched wrongRight piece remains jammed on the right lane.
            Assert.Single(seg.Items);
            Assert.Equal(wrongRight.Id, seg.Items[0].Mail.Id);
        }
    }
}
