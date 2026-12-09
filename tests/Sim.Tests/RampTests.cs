using System.Linq;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Doc 04 §2.1 elevated variant, doc 10 §2.1 belt_mk1_ramp and belt_mk1_elevated: an Elevated
    /// Belt runs one level up and may stand on a street; a Belt Ramp, two tiles long, takes mail
    /// from one level to the other. Mail goes on only where the heights meet, so a line crosses
    /// Larch Lane over the heads of whoever walks it.
    /// </summary>
    public class RampTests
    {
        private const int Tps = 30;
        /// <summary>Larch Lane is rows 13 and 14 of the test street.</summary>
        private const int StreetZ0 = 13, StreetZ1 = 14;

        private uint _nextMail = 995000;

        private static ContentDb Db => TestContent.Db;
        private static BuildingDef Ramp => Db.Building("belt_mk1_ramp");
        private static BuildingDef Elevated => Db.Building("belt_mk1_elevated");
        private static BuildingDef Belt => Db.Building("belt_mk1");

        private (SimWorld World, Player Host) InPrep()
        {
            var world = new SimWorld(Db, new SimSettings { Seed = 7, Raids = false });
            var host = world.AddPlayer("host")!;
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.StartRun(0)));
            Assert.Equal(RunPhase.Prep, world.Run.Phase);
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("plank"), 80)));
            Assert.True(world.Give(host.Inventory, ItemStack.OfItem(Db.Item("iron_ingot"), 80)));
            return (world, host);
        }

        /// <summary>Builds from beside the tile, a step off the column the line runs down.</summary>
        private OpResult Put(SimWorld world, Player p, BuildingDef def, int tx, int tz, int rotation)
        {
            SimDriver.Teleport(p, TileCentre(tx) + 1.6f, TileCentre(tz));
            return SimDriver.Request(world, p, SimRequest.PlaceConstruct(0, def.Index, tx, tz, rotation));
        }

        /// <summary>A column whose verges on both sides of Larch Lane are open for the crossing's eight tiles.</summary>
        private static int CrossingColumn(SimWorld world, int width = 1, int z0 = 9, int z1 = 18, int from = 16)
        {
            for (int x = from; x < world.Map.Cols - 2 - width; x++)
            {
                bool open = true;
                for (int z = z0; z <= z1 && open; z++)
                    for (int dx = 0; dx < width && open; dx++)
                        if (z < StreetZ0 || z > StreetZ1) open = BuildRules.CheckTile(world.Map, world.Constructs, x + dx, z) == OpResult.Ok;
                if (open) return x;
            }
            throw new Xunit.Sdk.XunitException($"no {width} open columns from row {z0} to {z1}");
        }

        [Fact]
        public void TheRampAndTheElevatedBelt_AreContent_OnTheBeltsKey()
        {
            Assert.Equal((2, 8, 120, false, true), (Ramp.Length, Ramp.Rotations, Ramp.Hp, Ramp.Drags, Ramp.Ramp));
            Assert.Equal((1, 4, 80, true, 1, true), (Elevated.Length, Elevated.Rotations, Elevated.Hp, Elevated.Drags, Elevated.Level, Elevated.OnStreet));
            Assert.Equal(new[] { ("plank", 3), ("iron_ingot", 1) }, Ramp.Recipe.Inputs.Select(i => (i.Item.Id, i.Count)));
            Assert.Equal(new[] { ("plank", 2), ("iron_ingot", 1) }, Elevated.Recipe.Inputs.Select(i => (i.Item.Id, i.Count)));
            Assert.Equal(Belt.Recipe.Key, Ramp.Recipe.Key);
            Assert.Equal(Belt.Recipe.Key, Elevated.Recipe.Key);
            Assert.False(Ramp.Rideable || Elevated.Rideable || Ramp.Solid || Elevated.Solid);
            Assert.True(Belt.Rideable);
        }

        [Fact]
        public void ARamp_TakesTwoTiles_BothOpen_AndGoesWhole_TakenDownByEither()
        {
            var (world, host) = InPrep();
            int x = CrossingColumn(world);
            // Facing the street from the north verge: its second tile would be on Larch Lane.
            Assert.Equal(OpResult.OnStreet, Put(world, host, Ramp, x, StreetZ0 - 1, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Ramp, x, StreetZ0 - 3, 1));
            var ramp = world.Constructs.At(x, StreetZ0 - 3)!;
            Assert.Same(ramp, world.Constructs.At(x, StreetZ0 - 2));
            Assert.Single(world.Constructs.All);
            Assert.Equal((0, 1, -1), (ramp.IndexOf(x, StreetZ0 - 3), ramp.IndexOf(x, StreetZ0 - 2), ramp.IndexOf(x, StreetZ0 - 1)));
            // Nothing else goes on its second tile.
            Assert.Equal(OpResult.Blocked, Put(world, host, Belt, x, StreetZ0 - 2, 0));
            // Both a ground belt and an Elevated Belt may cross a street; take down the ground belt to verify the elevated tile too.
            Assert.Equal(OpResult.Ok, Put(world, host, Belt, x + 1, StreetZ0, 1));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RemoveConstruct(0, x + 1, StreetZ0)));
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x + 1, StreetZ0, 1));
            // Taken down by its second tile, it goes from both, and gives all of it back in Prep.
            int planks = host.Inventory.Entries.Where(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == Db.Item("plank").Index).Sum(e => e.Stack.Count);
            SimDriver.Teleport(host, TileCentre(x) + 1.6f, TileCentre(StreetZ0 - 2));
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.RemoveConstruct(0, x, StreetZ0 - 2)));
            Assert.Null(world.Constructs.At(x, StreetZ0 - 3));
            Assert.Null(world.Constructs.At(x, StreetZ0 - 2));
            Assert.Equal(planks + 3, host.Inventory.Entries.Where(e => e.Stack.Kind == StackKind.Item && e.Stack.DefIndex == Db.Item("plank").Index).Sum(e => e.Stack.Count));
        }

        [Fact]
        public void ALine_CrossesTheStreet_UpARamp_OverIt_AndDownAnother_AndTheMailRidesIt()
        {
            var (world, host) = InPrep();
            int x = CrossingColumn(world);
            // South down column x: a belt, a ramp up, two elevated belts over Larch Lane, a ramp down, a belt.
            Assert.Equal(OpResult.Ok, Put(world, host, Belt, x, 10, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Ramp, x, 11, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x, 13, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x, 14, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Ramp, x, 15, 5));
            Assert.Equal(OpResult.Ok, Put(world, host, Belt, x, 17, 1));
            world.Step();
            var belts = world.Belts;
            var head = belts.SegmentAt(x, 10)!;
            var up = belts.SegmentAt(x, 11)!;
            var over = belts.SegmentAt(x, 13)!;
            var down = belts.SegmentAt(x, 15)!;
            var foot = belts.SegmentAt(x, 17)!;
            Assert.Same(up, belts.SegmentAt(x, 12));
            Assert.Same(over, belts.SegmentAt(x, 14));
            Assert.Same(down, belts.SegmentAt(x, 16));
            Assert.Equal((2, 2, 2), (up.Tiles.Count, over.Tiles.Count, down.Tiles.Count));
            Assert.Same(up, head.Next);
            Assert.Same(over, up.Next);
            Assert.Same(down, over.Next);
            Assert.Same(foot, down.Next);
            // Up the ramp from the ground to a level up, over at that, and down again.
            Assert.Equal(0f, belts.HeightAt(up, 0f), 3);
            Assert.Equal(BeltNetwork.LevelHeight * 0.5f, belts.HeightAt(up, 2f), 3);
            Assert.Equal(BeltNetwork.LevelHeight, belts.HeightAt(up, 4f), 3);
            Assert.Equal(BeltNetwork.LevelHeight, belts.HeightAt(over, 1f), 3);
            Assert.Equal(0f, belts.HeightAt(down, 4f), 3);

            var dest = world.Map.Destinations.Single(d => d.Address.Number == 1);
            var letter = TestContent.Mail("letter", dest.Address, _nextMail++, world.Run.Shift);
            Assert.True(world.PutOnBelt(head, letter));
            // 18 m at 2 m/s: across in under ten seconds, waiting at the open end.
            SimDriver.StepTicks(world, 10 * Tps);
            Assert.Equal(letter.Id, foot.Items.Single().Mail.Id);
        }

        [Fact]
        public void MailGoesOnlyWhereTheHeightsMeet_AndAMailboxTakesItOnlyFromTheGround()
        {
            var (world, host) = InPrep();
            int x = CrossingColumn(world, 1, 9, 12);
            int x2 = CrossingColumn(world, 1, 9, 12, from: x + 2);
            // A ground belt straight into the back of an elevated one does NOT link (0 != 1);
            // a flat belt after an elevated belt inherits level 1 and links (design choice 228).
            Assert.Equal(OpResult.Ok, Put(world, host, Belt, x, 10, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x, 11, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Belt, x, 12, 1));
            // A ground belt feeding a ramp down (min input level 1) does NOT link;
            // a ramp up feeding a flat belt raises that flat belt to level 1 and links.
            Assert.Equal(OpResult.Ok, Put(world, host, Belt, x2, 9, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Ramp, x2, 10, 5));
            world.Step();
            var belts = world.Belts;
            Assert.Equal(BeltEndKind.None, belts.SegmentAt(x, 10)!.End);
            Assert.Equal(BeltEndKind.Belt, belts.SegmentAt(x, 11)!.End);
            Assert.Same(belts.SegmentAt(x, 12), belts.SegmentAt(x, 11)!.Next);
            Assert.Equal(BeltEndKind.None, belts.SegmentAt(x2, 9)!.End);
            Assert.Equal((0, 2, 2, 0, 2), (
                belts.InLevel(10 * world.Map.Cols + x),
                belts.InLevel(11 * world.Map.Cols + x),
                belts.InLevel(12 * world.Map.Cols + x),
                belts.InLevel(9 * world.Map.Cols + x2),
                belts.InLevel(10 * world.Map.Cols + x2)));

            // An elevated belt (or a ground belt raised to level 1) facing a mailbox puts nothing into it: it runs over the box.
            var box = world.Map.Destinations.Single(d => d.Address.Number == 1);
            int bx = (int)(box.MailboxX / SimConstants.TileSize), bz = (int)(box.MailboxZ / SimConstants.TileSize);
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, bx - 1, bz, 0));
            world.Step();
            Assert.Equal(BeltEndKind.None, belts.SegmentAt(bx - 1, bz)!.End);

            // A raised flat belt (belt_mk1 fed by an elevated belt) facing a mailbox also stays at level 1 and does not deliver.
            var box2 = world.Map.Destinations.Single(d => d.Address.Number == 3);
            int bx2 = (int)(box2.MailboxX / SimConstants.TileSize), bz2 = (int)(box2.MailboxZ / SimConstants.TileSize);
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, bx2 - 2, bz2, 0));
            Assert.Equal(OpResult.Ok, Put(world, host, Belt, bx2 - 1, bz2, 0));
            world.Step();
            Assert.Equal(2, belts.InLevel(bz2 * world.Map.Cols + (bx2 - 1)));
            Assert.Equal(BeltEndKind.None, belts.SegmentAt(bx2 - 1, bz2)!.End);
        }

        /// <summary>Finds a horizontal strip of <paramref name="length"/> consecutive open ground tiles.</summary>
        private static (int X0, int Z) OpenRow(SimWorld world, int length)
        {
            for (int z = 1; z < world.Map.Rows - 1; z++)
                for (int x = 1; x <= world.Map.Cols - 1 - length; x++)
                {
                    bool open = true;
                    for (int i = 0; i < length && open; i++)
                        open = BuildRules.CheckTile(world.Map, world.Constructs, x + i, z) == OpResult.Ok;
                    if (open) return (x, z);
                }
            throw new Xunit.Sdk.XunitException($"no open horizontal strip of length {length}");
        }

        [Fact]
        public void TwoLevelLine_RampsUpTwice_AndBackDownIntoAMailbox_AndMailRidesIt()
        {
            var (world, host) = InPrep();
            var box = world.Map.Destinations.Single(d => d.Address.Number == 1);
            int cols = world.Map.Cols;
            // Find an open 13-tile horizontal strip and build a full 0 -> 1 -> 2 -> 1 -> 0 line via real player PlaceConstruct requests.
            var (x0, z) = OpenRow(world, 13);
            Assert.Equal(OpResult.Ok, Put(world, host, Belt, x0 + 0, z, 0));
            Assert.Equal(OpResult.Ok, Put(world, host, Ramp, x0 + 1, z, 0));
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x0 + 3, z, 0));
            Assert.Equal(OpResult.Ok, Put(world, host, Ramp, x0 + 4, z, 0));
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x0 + 6, z, 0));
            Assert.Equal(OpResult.Ok, Put(world, host, Ramp, x0 + 7, z, 4));
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x0 + 9, z, 0));
            Assert.Equal(OpResult.Ok, Put(world, host, Ramp, x0 + 10, z, 4));
            Assert.Equal(OpResult.Ok, Put(world, host, Belt, x0 + 12, z, 0));
            world.Step();

            var belts = world.Belts;
            int T(int dx) => z * cols + (x0 + dx);
            Assert.Equal((0, 0), (belts.InLevel(T(0)), belts.OutLevel(T(0))));
            Assert.Equal((0, 1), (belts.InLevel(T(1)), belts.OutLevel(T(1))));
            Assert.Equal((1, 2), (belts.InLevel(T(2)), belts.OutLevel(T(2))));
            Assert.Equal((2, 2), (belts.InLevel(T(3)), belts.OutLevel(T(3))));
            Assert.Equal((2, 3), (belts.InLevel(T(4)), belts.OutLevel(T(4))));
            Assert.Equal((3, 4), (belts.InLevel(T(5)), belts.OutLevel(T(5))));
            Assert.Equal((4, 4), (belts.InLevel(T(6)), belts.OutLevel(T(6))));
            Assert.Equal((4, 3), (belts.InLevel(T(7)), belts.OutLevel(T(7))));
            Assert.Equal((3, 2), (belts.InLevel(T(8)), belts.OutLevel(T(8))));
            Assert.Equal((2, 2), (belts.InLevel(T(9)), belts.OutLevel(T(9))));
            Assert.Equal((2, 1), (belts.InLevel(T(10)), belts.OutLevel(T(10))));
            Assert.Equal((1, 0), (belts.InLevel(T(11)), belts.OutLevel(T(11))));
            Assert.Equal((0, 0), (belts.InLevel(T(12)), belts.OutLevel(T(12))));

            var s0 = belts.SegmentAt(x0 + 0, z)!;
            var r1 = belts.SegmentAt(x0 + 1, z)!;
            var e1 = belts.SegmentAt(x0 + 3, z)!;
            var r2 = belts.SegmentAt(x0 + 4, z)!;
            var e2 = belts.SegmentAt(x0 + 6, z)!;
            var d2 = belts.SegmentAt(x0 + 7, z)!;
            var e3 = belts.SegmentAt(x0 + 9, z)!;
            var d1 = belts.SegmentAt(x0 + 10, z)!;
            var end = belts.SegmentAt(x0 + 12, z)!;
            Assert.Same(r1, s0.Next);
            Assert.Same(e1, r1.Next);
            Assert.Same(r2, e1.Next);
            Assert.Same(e2, r2.Next);
            Assert.Same(d2, e2.Next);
            Assert.Same(e3, d2.Next);
            Assert.Same(d1, e3.Next);
            Assert.Same(end, d1.Next);

            // HeightAt follows level 0 -> 1 -> 2 -> 1 -> 0 accurately.
            Assert.Equal(BeltNetwork.LevelHeight * 1f, belts.HeightAt(e1, 1f), 3);
            Assert.Equal(BeltNetwork.LevelHeight * 1.5f, belts.HeightAt(r2, 2f), 3);
            Assert.Equal(BeltNetwork.LevelHeight * 2f, belts.HeightAt(e2, 1f), 3);
            Assert.Equal(BeltNetwork.LevelHeight * 1.5f, belts.HeightAt(d2, 2f), 3);
            Assert.Equal(0f, belts.HeightAt(end, 1f), 3);

            // A letter rides all the way up to level 2 and back down to the ground belt at x0 + 12.
            var letter = TestContent.Mail("letter", box.Address, _nextMail++, world.Run.Shift);
            Assert.True(world.PutOnBelt(s0, letter));
            float peakHeight = 0f;
            for (int tick = 0; tick < 16 * Tps; tick++)
            {
                world.Step();
                foreach (var seg in belts.Segments)
                    foreach (var it in seg.Items)
                        if (it.Mail.Id == letter.Id)
                            peakHeight = System.MathF.Max(peakHeight, belts.HeightAt(seg, it.Pos, it.Lane));
            }
            Assert.InRange(peakHeight, BeltNetwork.LevelHeight * 2f - 0.05f, BeltNetwork.LevelHeight * 2f + 0.05f);
            Assert.Equal(letter.Id, end.Items.Single().Mail.Id);

            // Also verify direct 2-level climb and descent delivering right into mailbox #1 at (12, 12).
            int bx = (int)(box.MailboxX / SimConstants.TileSize), bz = (int)(box.MailboxZ / SimConstants.TileSize);
            // West of mailbox #1 along row 12: x = 1..11 (11 tiles).
            // x=1..2 RampUp(0->1) -> x=3..4 RampUp(1->2) -> x=5 Elev(2) -> x=6..7 RampDown(2->1) -> x=8..9 RampDown(1->0) -> x=10..11 Belt(0) -> mailbox (12, 12)!
            world.PutUp(Ramp, bx - 11, bz, 0);
            world.PutUp(Ramp, bx - 9, bz, 0);
            world.PutUp(Elevated, bx - 7, bz, 0);
            world.PutUp(Ramp, bx - 6, bz, 4);
            world.PutUp(Ramp, bx - 4, bz, 4);
            world.PutUp(Belt, bx - 2, bz, 0);
            world.PutUp(Belt, bx - 1, bz, 0);
            world.Step();
            Assert.Equal(4, belts.InLevel(bz * cols + (bx - 7)));
            Assert.Equal(BeltEndKind.Mailbox, belts.SegmentAt(bx - 1, bz)!.End);
            Assert.Equal(box.Id, belts.SegmentAt(bx - 1, bz)!.DestId);
            Assert.Equal(OpResult.Ok, SimDriver.Request(world, host, SimRequest.SetReady(0, true)));
            Assert.Equal(RunPhase.Delivery, world.Run.Phase);
            var deliverLetter = TestContent.Mail("letter", box.Address, _nextMail++, world.Run.Shift);
            Assert.True(world.PutOnBelt(belts.SegmentAt(bx - 11, bz)!, deliverLetter));
            int delivered = 0;
            for (int tick = 0; tick < 20 * Tps; tick++)
            {
                world.Events.Clear();
                world.Step();
                delivered += world.Events.OfType<DeliveredEvent>().Count(e => e.MailId == deliverLetter.Id);
            }
            Assert.Equal(1, delivered);
        }

        [Fact]
        public void ThreeLevelLine_WithElevatedSplitterAndMerger_CarriesMailUpToLevelThreeAndBackDown()
        {
            var (world, _) = InPrep();
            var splitter = Db.Building("splitter");
            var merger = Db.Building("merger");
            int cols = world.Map.Cols;
            int z = 4;
            // 3 levels up (chained ramps): x=10..11 (0->1), x=12..13 (1->2), x=14..15 (2->3)
            // Level 3: x=16 Elevated(3), x=17 Splitter(3), x=18 Belt(3), x=19 Merger(3)
            // 3 levels down: x=20..21 (3->2), x=22..23 (2->1), x=24..25 (1->0), x=26 Belt(0)
            world.PutUp(Ramp, 10, z, 0);
            world.PutUp(Ramp, 12, z, 0);
            world.PutUp(Ramp, 14, z, 0);
            world.PutUp(Elevated, 16, z, 0);
            world.PutUp(splitter, 17, z, 0);
            world.PutUp(Belt, 18, z, 0);
            world.PutUp(merger, 19, z, 0);
            world.PutUp(Ramp, 20, z, 4);
            world.PutUp(Ramp, 22, z, 4);
            world.PutUp(Ramp, 24, z, 4);
            world.PutUp(Belt, 26, z, 0);
            world.Step();

            var belts = world.Belts;
            int T(int tx) => z * cols + tx;
            Assert.Equal(6, belts.InLevel(T(16)));
            Assert.Equal(6, belts.InLevel(T(17)));
            Assert.Equal(6, belts.InLevel(T(18)));
            Assert.Equal(6, belts.InLevel(T(19)));
            Assert.Equal(6, belts.InLevel(T(20)));
            Assert.Equal(0, belts.OutLevel(T(25)));
            Assert.Equal(0, belts.InLevel(T(26)));
            Assert.Equal(BeltNetwork.LevelHeight * 3f, belts.HeightAt(belts.SegmentAt(16, z)!, 1f), 3);

            // PreviewInLevel & PreviewInDir at level 3 (e.g. a corner elevated belt south from splitter's right port at (17, z+1)).
            Assert.Equal(3, belts.PreviewInLevel(17, z + 1, Elevated, 0));
            Assert.Equal(1, belts.PreviewInDir(17, z + 1, Elevated, 0)); // fed from North (moving South = 1), exits East (0) -> left turn!

            var dest = world.Map.Destinations[0];
            var letter = TestContent.Mail("letter", dest.Address, _nextMail++, world.Run.Shift);
            Assert.True(world.PutOnBelt(belts.SegmentAt(10, z)!, letter));
            SimDriver.StepTicks(world, 20 * Tps);
            Assert.Equal(letter.Id, belts.SegmentAt(26, z)!.Items.Single().Mail.Id);
        }

        [Fact]
        public void ContradictoryLoops_DoNotLink_AndValidRollercoasterLoop_DoesLink()
        {
            var (world, _) = InPrep();
            var belts = world.Belts;

            // 1. Height-gaining loop (Escher staircase): RampUp east (10..11, 3) -> Elev south (12, 3) -> Elev west (12, 4)
            // -> Elev west (11, 4) -> Elev west (10, 4) -> Elev north (9, 4) -> Elev east (9, 3) back into RampUp (10, 3).
            world.PutUp(Ramp, 10, 3, 0);
            world.PutUp(Elevated, 12, 3, 1);
            world.PutUp(Elevated, 12, 4, 2);
            world.PutUp(Elevated, 11, 4, 2);
            world.PutUp(Elevated, 10, 4, 2);
            world.PutUp(Elevated, 9, 4, 3);
            world.PutUp(Elevated, 9, 3, 0);
            world.Step(); // Must compile and terminate without hanging!
            // The closing edge from (9, 3) (level 1) into RampUp (10, 3) (in-level 0) must NOT link.
            Assert.Equal(BeltEndKind.None, belts.SegmentAt(9, 3)!.End);
            Assert.Null(belts.SegmentAt(9, 3)!.Next);

            // 2. Four-ramp gaining loop: R1 east (20..21, 3) -> R2 south (22, 3..4) -> R3 west (22..21, 5) -> R4 north (20, 5..4) -> R1.
            world.PutUp(Ramp, 20, 3, 0);
            world.PutUp(Ramp, 22, 3, 1);
            world.PutUp(Ramp, 22, 5, 2);
            world.PutUp(Ramp, 20, 5, 3);
            world.Step();
            foreach (var (rx, rz) in new[] { (20, 3), (22, 3), (22, 5), (20, 5) })
                Assert.Equal(BeltEndKind.None, belts.SegmentAt(rx, rz)!.End);

            // 3. Height-losing loop: RampDown east (28..29, 3) -> Belt south (30, 3) -> Belt west (30..28, 4) -> Belt north (27, 4) -> Belt east (27, 3).
            world.PutUp(Ramp, 28, 3, 4);
            world.PutUp(Belt, 30, 3, 1);
            world.PutUp(Belt, 30, 4, 2);
            world.PutUp(Belt, 29, 4, 2);
            world.PutUp(Belt, 28, 4, 2);
            world.PutUp(Belt, 27, 4, 3);
            world.PutUp(Belt, 27, 3, 0);
            world.Step();
            Assert.Equal(BeltEndKind.None, belts.SegmentAt(27, 3)!.End);

            // 4. Valid height-balanced rollercoaster loop (total delta = 0):
            // RampUp east (34..35, 3) -> Elev south (36, 3) -> Elev west (36, 4) -> RampDown west (35..34, 4) -> Belt north (33, 4) -> Belt east (33, 3) -> RampUp!
            world.PutUp(Ramp, 34, 3, 0);
            world.PutUp(Elevated, 36, 3, 1);
            world.PutUp(Elevated, 36, 4, 2);
            world.PutUp(Ramp, 35, 4, 6); // rot 6 = facing West (2) + down (+4)
            world.PutUp(Belt, 33, 4, 3);
            world.PutUp(Belt, 33, 3, 0);
            world.Step();
            var upSeg = belts.SegmentAt(34, 3)!;
            var elevSeg = belts.SegmentAt(36, 3)!;
            var downSeg = belts.SegmentAt(35, 4)!;
            var groundSeg = belts.SegmentAt(33, 4)!;
            Assert.Same(elevSeg, upSeg.Next);
            Assert.Same(downSeg, elevSeg.Next);
            Assert.Same(groundSeg, downSeg.Next);
            Assert.Same(upSeg, groundSeg.Next);
        }

        [Fact]
        public void MaxLevelCap_StopsClimbingAboveMaxLevel()
        {
            var (world, _) = InPrep();
            int cols = world.Map.Cols;
            int z = 2;
            // Place MaxLevel + 1 consecutive ramps east starting at x = 10.
            for (int k = 0; k <= BeltNetwork.MaxLevel; k++)
                world.PutUp(Ramp, 10 + k * 2, z, 0);
            world.Step();
            var belts = world.Belts;
            // First MaxLevel ramps climb 0->1->...->MaxLevel.
            Assert.Equal(2 * BeltNetwork.MaxLevel, belts.OutLevel(z * cols + 10 + BeltNetwork.MaxLevel * 2 - 1));
            // Ramp #(MaxLevel + 1) cannot climb past MaxLevel, so it stays at 0->1 and does not link from the peak.
            int extraX = 10 + BeltNetwork.MaxLevel * 2;
            Assert.Equal(0, belts.InLevel(z * cols + extraX));
            Assert.Equal(BeltEndKind.None, belts.SegmentAt(10, z)!.End);
        }

        [Fact]
        public void GroundEndpoints_RejectRaisedBelts_AndDragPreviewPropagatesMultiLevel()
        {
            var (world, _) = InPrep();
            var belts = world.Belts;
            int cols = world.Map.Cols;
            // Level-1 elevated belt -> flat belt (inherits level 1) facing a Depot, Sorter, Pipe Inlet, and Inserter.
            world.PutUp(Elevated, 10, 4, 0);
            world.PutUp(Belt, 11, 4, 0);
            world.PutUp(Db.Building("depot"), 12, 4, 0);

            world.PutUp(Elevated, 10, 6, 0);
            world.PutUp(Belt, 11, 6, 0);
            world.PutUp(Db.Building("address_sorter_mk1"), 12, 6, 0);

            world.PutUp(Elevated, 18, 4, 0);
            world.PutUp(Belt, 19, 4, 0);
            world.PutUp(Db.Building("pipe_inlet"), 20, 4, 0);

            world.PutUp(Elevated, 18, 6, 0);
            world.PutUp(Belt, 19, 6, 0);
            world.PutUp(Db.Building("inserter"), 20, 6, 0);
            world.Step();

            Assert.Equal(2, belts.InLevel(4 * cols + 11));
            Assert.Equal(BeltEndKind.None, belts.SegmentAt(11, 4)!.End);
            Assert.Equal(BeltEndKind.None, belts.SegmentAt(11, 6)!.End);
            Assert.Equal(BeltEndKind.None, belts.SegmentAt(19, 4)!.End);
            Assert.Null(belts.EndingAt(20, 6, 0));

            // Drag preview of Elevated Belts starting past a 2-level ramp propagates level 2 along every tile of the drag.
            world.PutUp(Ramp, 24, 4, 0); // 24..25: 0->1
            world.PutUp(Ramp, 26, 4, 0); // 26..27: 1->2
            world.Step();
            var line = new System.Collections.Generic.List<(int, int, OpResult)>
            {
                (28, 4, OpResult.Ok),
                (29, 4, OpResult.Ok),
                (30, 4, OpResult.Ok),
            };
            var levels = new int[3];
            belts.PreviewLevels(line, Elevated, 0, levels);
            Assert.Equal(new[] { 2, 2, 2 }, levels);
        }

        [Fact]
        public void UnderAnElevatedBelt_ACarrierWalksTheStreet_NotCarried()
        {
            var (world, host) = InPrep();
            int x = CrossingColumn(world);
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x, StreetZ0, 0));
            var c = MoveConstants.From(Db);
            var s = new PlayerMoveState { X = TileCentre(x), Z = TileCentre(StreetZ0), Grounded = true };
            for (int i = 0; i < 30; i++) PlayerMovement.Step(ref s, new PlayerInput(), world.Map, 1f, c, world.Constructs);
            Assert.Equal((TileCentre(x), TileCentre(StreetZ0)), (s.X, s.Z));
            Assert.Equal(world.Map.HeightAt(s.X, s.Z), s.Y, 3);
        }

        [Fact]
        public void WalkingUpTwoLevelRamps_FollowsSlopeToLevelOneAndTwo_AndRaisedBeltsDoNotCarry()
        {
            var (world, host) = InPrep();
            int x = CrossingColumn(world, 1, 10, 18);
            // South across Larch Lane: RampUp(11..12: 0->1), Elevated(13..14: L1), RampUp(15..16: 1->2), Elevated(17: L2), Belt(18: inherits L2).
            Assert.Equal(OpResult.Ok, Put(world, host, Ramp, x, 11, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x, 13, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x, 14, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Ramp, x, 15, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x, 17, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Belt, x, 18, 1));
            world.Step();
            Assert.Equal(4, world.Constructs.BeltInLevel(x, 18));

            var c = MoveConstants.From(Db);
            var s = new PlayerMoveState { X = TileCentre(x), Z = TileCentre(10), Y = 0f, Grounded = true };
            var south = new PlayerInput { MoveZ = 127 };
            var north = new PlayerInput { MoveZ = -127 };
            var still = new PlayerInput();

            // Walk south up Ramp 1 onto Level-1 Elevated Belt (z = 13).
            bool sawMidSlope = false;
            while (s.Z < TileCentre(13))
            {
                PlayerMovement.Step(ref s, south, world.Map, 1f, c, world.Constructs);
                Assert.True(s.Grounded, $"detached while walking up ramp 1 at z={s.Z:0.00}, y={s.Y:0.00}");
                if (s.Z > 12f * SimConstants.TileSize - 0.3f && s.Z < 12f * SimConstants.TileSize + 0.3f)
                {
                    sawMidSlope = true;
                    Assert.InRange(s.Y, BeltNetwork.SurfaceHeight + BeltNetwork.LevelHeight * 0.3f, BeltNetwork.SurfaceHeight + BeltNetwork.LevelHeight * 0.7f);
                }
            }
            Assert.True(sawMidSlope, "never sampled midpoint of ramp 1");
            float level1Y = BeltNetwork.SurfaceHeight + BeltNetwork.LevelHeight;
            Assert.Equal(level1Y, s.Y, 3);

            // Standing still on Level 1: NOT carried.
            float z1 = s.Z;
            for (int i = 0; i < 30; i++) PlayerMovement.Step(ref s, still, world.Map, 1f, c, world.Constructs);
            Assert.Equal(z1, s.Z, 4);
            Assert.Equal(level1Y, s.Y, 3);

            // Continue south up Ramp 2 onto Level-2 Elevated Belt (z = 17).
            while (s.Z < TileCentre(17))
            {
                PlayerMovement.Step(ref s, south, world.Map, 1f, c, world.Constructs);
                Assert.True(s.Grounded, $"detached while walking up ramp 2 at z={s.Z:0.00}, y={s.Y:0.00}");
            }
            float level2Y = BeltNetwork.SurfaceHeight + 2f * BeltNetwork.LevelHeight;
            Assert.Equal(level2Y, s.Y, 3);

            // Standing still on Level 2 Elevated Belt: NOT carried.
            float z2 = s.Z;
            for (int i = 0; i < 30; i++) PlayerMovement.Step(ref s, still, world.Map, 1f, c, world.Constructs);
            Assert.Equal(z2, s.Z, 4);
            Assert.Equal(level2Y, s.Y, 3);

            // Step onto raised belt_mk1 at (x, 18) (inherits level 2): stands at level 2 and is NOT carried!
            while (s.Z < TileCentre(18))
                PlayerMovement.Step(ref s, south, world.Map, 1f, c, world.Constructs);
            Assert.Equal(level2Y, s.Y, 3);
            float z3 = s.Z;
            for (int i = 0; i < 30; i++) PlayerMovement.Step(ref s, still, world.Map, 1f, c, world.Constructs);
            Assert.Equal(z3, s.Z, 4);

            // Walk back north down both ramps to ground at z = 10: stays smoothly grounded the entire descent.
            while (s.Z > TileCentre(10))
            {
                PlayerMovement.Step(ref s, north, world.Map, 1f, c, world.Constructs);
                Assert.True(s.Grounded, $"detached while walking down ramps at z={s.Z:0.00}, y={s.Y:0.00}");
            }
            Assert.Equal(0f, s.Y, 3);
        }

        [Fact]
        public void SteppingOffRaisedBelt_FallsWithGravity_AndUnderOrBesideHighRamp_StaysAtGround()
        {
            var (world, host) = InPrep();
            int x = CrossingColumn(world, 2, 10, 18);
            Assert.Equal(OpResult.Ok, Put(world, host, Ramp, x, 11, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x, 13, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x, 14, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Ramp, x, 15, 1));
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x, 17, 1));
            // Adjacent level-1 elevated belt beside the level-2 belt at (x + 1, 17) to test stepping down a level.
            Assert.Equal(OpResult.Ok, Put(world, host, Elevated, x + 1, 17, 1));
            world.Step();

            var c = MoveConstants.From(Db);
            float level1Y = BeltNetwork.SurfaceHeight + BeltNetwork.LevelHeight;
            float level2Y = BeltNetwork.SurfaceHeight + 2f * BeltNetwork.LevelHeight;

            // 1. Stepping west off Level-2 belt onto empty ground falls under gravity (takes multiple airborne ticks).
            var fall = new PlayerMoveState { X = TileCentre(x), Z = TileCentre(17), Y = level2Y, Grounded = true };
            var west = new PlayerInput { MoveX = -127 };
            int airTicks = 0;
            bool startedFalling = false;
            for (int i = 0; i < 60; i++)
            {
                PlayerMovement.Step(ref fall, startedFalling ? new PlayerInput() : west, world.Map, 1f, c, world.Constructs);
                if (!fall.Grounded) { startedFalling = true; airTicks++; }
                else if (startedFalling) break;
            }
            Assert.True(startedFalling && airTicks >= 15, $"expected gravity fall from level 2, saw {airTicks} air ticks");
            Assert.True(fall.Grounded);
            Assert.Equal(0f, fall.Y, 3);

            // 2. Stepping east from Level-2 belt onto adjacent Level-1 belt falls with gravity and lands on Level 1.
            var dropOne = new PlayerMoveState { X = TileCentre(x), Z = TileCentre(17), Y = level2Y, Grounded = true };
            var east = new PlayerInput { MoveX = 127 };
            int dropAir = 0;
            bool leftL2 = false;
            for (int i = 0; i < 60; i++)
            {
                PlayerMovement.Step(ref dropOne, leftL2 ? new PlayerInput() : east, world.Map, 1f, c, world.Constructs);
                if (!dropOne.Grounded) { leftL2 = true; dropAir++; }
                else if (leftL2) break;
            }
            Assert.True(leftL2 && dropAir >= 10, $"expected gravity fall from level 2 to level 1, saw {dropAir} air ticks");
            Assert.True(dropOne.Grounded);
            Assert.Equal(level1Y, dropOne.Y, 3);

            // 3. Walking AND jumping underneath the Level-1 Elevated Belt on Larch Lane never teleports up onto it.
            var under = new PlayerMoveState { X = TileCentre(x - 1), Z = TileCentre(13), Y = 0f, Grounded = true };
            float maxY = 0f;
            for (int i = 0; i < 40; i++)
            {
                var inp = new PlayerInput { MoveX = 127, Buttons = i == 10 ? InputButtons.Jump : InputButtons.None };
                PlayerMovement.Step(ref under, inp, world.Map, 1f, c, world.Constructs);
                maxY = System.MathF.Max(maxY, under.Y);
            }
            Assert.True(maxY < c.JumpHeight + 0.05f, $"jumped under elevated belt and snapped up to {maxY:0.00}");
            Assert.True(under.Grounded);
            Assert.Equal(0f, under.Y, 3);

            // 4. Walking from open ground into the HIGH half of a ramp (tile 1 at z=12) stays at ground height.
            var side = new PlayerMoveState { X = TileCentre(x - 1), Z = TileCentre(12), Y = 0f, Grounded = true };
            for (int i = 0; i < 20; i++)
            {
                PlayerMovement.Step(ref side, east, world.Map, 1f, c, world.Constructs);
                Assert.Equal(0f, side.Y, 3);
            }
        }

        [Fact]
        public void TestStreet_HasOpenTwoLevelCrossingColumn_ForSmokeAndShotDriver_AcrossSeeds()
        {
            // Mirrors SmokeDriver.Belts.cs (step 130) & BeltRampShotDriver.cs (Setup) across seeds 1..10.
            for (uint seed = 1; seed <= 10; seed++)
            {
                var world = new SimWorld(Db, new SimSettings { Seed = seed, Raids = false });
                var map = world.Map;
                int col = -1;
                for (int cx = 14; cx < map.Cols - 2; cx++)
                {
                    if (BuildRules.CheckTile(map, world.Constructs, cx, 10) != OpResult.Ok) continue;
                    if (BuildRules.CheckPlacement(map, world.Constructs, Ramp, cx, 11, 1) != OpResult.Ok) continue;
                    if (BuildRules.CheckTile(map, world.Constructs, cx, 13, onStreet: true) != OpResult.Ok) continue;
                    if (BuildRules.CheckTile(map, world.Constructs, cx, 14, onStreet: true) != OpResult.Ok) continue;
                    if (BuildRules.CheckPlacement(map, world.Constructs, Ramp, cx, 15, 1) != OpResult.Ok) continue;
                    if (BuildRules.CheckTile(map, world.Constructs, cx, 17, onStreet: true) != OpResult.Ok) continue;
                    if (BuildRules.CheckTile(map, world.Constructs, cx, 18, onStreet: true) != OpResult.Ok) continue;
                    col = cx;
                    break;
                }
                Assert.True(col >= 14, $"seed {seed}: no open 2-level crossing column on test_street");
                world.PutUp(Ramp, col, 11, 1);
                world.PutUp(Elevated, col, 13, 1);
                world.PutUp(Elevated, col, 14, 1);
                world.PutUp(Ramp, col, 15, 1);
                world.PutUp(Elevated, col, 17, 1);
                world.PutUp(Elevated, col, 18, 1);
                world.Belts.Compile();
                Assert.Equal(4, world.Constructs.BeltInLevel(col, 18));
                var s = new PlayerMoveState { X = TileCentre(col), Z = TileCentre(10), Y = 0f, Grounded = true };
                var c = MoveConstants.From(Db);
                var south = new PlayerInput { MoveZ = 127 };
                for (int t = 0; t < 120 && s.Z < TileCentre(18); t++)
                    PlayerMovement.Step(ref s, south, map, 1f, c, world.Constructs);
                Assert.True(s.Z >= TileCentre(18), $"seed {seed}: did not reach z=18 (stopped at {s.Z:0.00})");
                Assert.True(s.Grounded);
                Assert.Equal(BeltNetwork.SurfaceHeight + 2f * BeltNetwork.LevelHeight, s.Y, 3);
            }
        }

        /// <summary>Many isolated rings (a belt factory's) each settle on the ground in one pass, not one pass per ring.</summary>
        [Fact]
        public void Isolated_belt_rings_all_settle_at_level_zero()
        {
            Assert.True(FactoryPreset.TryParse("1500:5000", out var factory));
            var world = new SimWorld(Db, new SimSettings { Seed = 1, Raids = false, Factory = factory, MapId = LargeIslandGenerator.LargeIsland, QuickStart = true });
            var host = world.AddPlayer("host")!;
            SimDriver.Request(world, host, SimRequest.StartRun(0));
            Assert.True(world.FactoryRings > 20);
            foreach (var c in world.Constructs.All.Where(c => c.Def.Carries))
            {
                Assert.Equal(0, world.Constructs.BeltInLevel(c.Tx, c.Tz));
                Assert.Equal(0, world.Constructs.BeltOutLevel(c.Tx, c.Tz));
            }
        }
    }
}
