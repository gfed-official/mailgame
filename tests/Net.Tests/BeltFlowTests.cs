using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;
using static PerformativeMail.Sim.Run.BuildRules;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Conveyor belts over the loopback transport (doc 06 §4 belt replication): a drag line asked
    /// for by a client, the client's own belt sim moving what the server's events put on, hand on
    /// and take off; the checksums agreeing; whoever joins late seeing what rides; and a belt's
    /// delivery in the feed.
    /// </summary>
    public class BeltFlowTests
    {
        private const int Row = 12;

        private sealed class Session
        {
            public readonly LoopbackHub Hub = new LoopbackHub();
            public readonly ServerRuntime Server;
            public readonly List<ClientRuntime> Clients = new List<ClientRuntime>();
            public readonly ContentDb Content = Shared.Content;

            public Session(int delay = 0)
            {
                Hub.DelayPolls = delay;
                Server = new ServerRuntime(Content, new SimSettings { Seed = 3, Raids = false }, Hub);
            }

            public SimWorld Sim => Server.World;

            public ClientRuntime Join(string name)
            {
                var client = new ClientRuntime(Content, Hub.CreateClient(), name, PlaytestFlags.None, 0);
                Clients.Add(client);
                Run(10 + Hub.DelayPolls * 2);
                return client;
            }

            public void Run(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    foreach (var c in Clients) c.Tick();
                    Server.Tick();
                }
            }

            public Player Truth(ClientRuntime client) => Sim.GetPlayer(client.World!.LocalId)!;
        }

        /// <summary>Which mail is on which segment, lane by lane in order: what the checksum covers.</summary>
        private static string Layout(BeltNetwork belts) =>
            string.Join(" | ", belts.Segments.OrderBy(s => s.Head).Select(s =>
                s.Head + ":" + string.Join(",", s.Items.OrderBy(it => it.Lane).ThenByDescending(it => it.Pos).Select(it => $"{it.Lane}/{it.Mail.Id}"))));

        private static (Session, ClientRuntime) Built(int delay = 0)
        {
            var session = new Session(delay);
            var host = session.Join("host");
            Assert.NotEqual(0u, host.PressGo());
            session.Run(10 + delay * 2);
            Assert.Equal(RunPhase.Prep, session.Sim.Run.Phase);
            var truth = session.Truth(host);
            truth.Move.X = TileCentre(9);
            truth.Move.Z = TileCentre(Row) + 1f;
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("plank"), 20)));
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("iron_ingot"), 20)));
            session.Run(10 + delay * 2);
            var belt = session.Content.Recipes.Single(r => r.Building.Id == "belt_mk1");
            // Two lines into one tile, then on to the mailbox of number 1.
            Assert.NotEqual(0u, host.PlaceLine(belt, 5, Row, 7, Row, 0));
            Assert.NotEqual(0u, host.PlaceLine(belt, 8, Row - 2, 8, Row - 1, 1));
            Assert.NotEqual(0u, host.PlaceLine(belt, 8, Row, 11, Row, 0));
            session.Run(10 + delay * 2);
            Assert.Equal(9, session.Sim.Constructs.All.Count);
            Assert.Equal(3, host.World!.Belts.Segments.Count);
            return (session, host);
        }

        [Fact]
        public void BuildMode_TheWheel_StepsBetweenTheBeltTiers_OnOneKey_AndTheKeyRemembersTheChoice()
        {
            var session = new Session();
            var host = session.Join("host");
            Assert.NotEqual(0u, host.PressGo());
            session.Run(10);
            var build = new BuildController(host);
            Assert.True(build.Toggle());
            var content = session.Content;
            var belt = content.Recipes.Single(r => r.Building.Id == "belt_mk1");
            var fast = content.Recipes.Single(r => r.Building.Id == "belt_mk2");
            var splitter = content.Recipes.Single(r => r.Building.Id == "splitter");
            var ramp = content.Recipes.Single(r => r.Building.Id == "belt_mk1_ramp");
            var elevated = content.Recipes.Single(r => r.Building.Id == "belt_mk1_elevated");
            Assert.True(build.PressKey(belt.Key));
            Assert.Same(belt, build.Recipe);
            Assert.Equal($"[{belt.Key + 1}] Conveyor Belt 1/4 · Plank x1, Iron Ingot x1", HudText.RecipeCard(belt, belt.Key, content.RecipeKeys[belt.Key]));
            Assert.True(build.Cycle(1));
            Assert.Same(fast, build.Recipe);
            Assert.Equal($"[{belt.Key + 1}] Fast Belt 2/4 · Plank x1, Iron Ingot x2", HudText.RecipeCard(fast, belt.Key, content.RecipeKeys[belt.Key]));
            Assert.True(build.Cycle(1));
            Assert.Same(ramp, build.Recipe);
            Assert.True(build.Cycle(1));
            Assert.Same(elevated, build.Recipe);
            // Round again, either way.
            Assert.True(build.Cycle(1));
            Assert.Same(belt, build.Recipe);
            Assert.True(build.Cycle(-1));
            Assert.Same(elevated, build.Recipe);
            Assert.True(build.Cycle(-2));
            Assert.Same(fast, build.Recipe);
            // The splitter's key steps to the Merger and round again; back on the belts' key, the Fast Belt is still the choice.
            Assert.True(build.PressKey(splitter.Key));
            Assert.True(build.Cycle(2));
            Assert.Same(splitter, build.Recipe);
            Assert.Same(fast, build.Chosen(belt.Key));
            Assert.True(build.PressKey(belt.Key));
            Assert.Same(fast, build.Recipe);
            // Locked behind its blueprint, it says so.
            Assert.Equal(OpResult.NeedsBlueprint, host.World!.RecipeState(fast));
            Assert.False(build.PressKey(content.RecipeKeys.Count));
            build.Leave();
            Assert.False(build.Cycle(1));
            Assert.Equal("-", HudText.KeyName(10));
        }

        [Fact]
        public void HeldAtABelt_InteractPushesIt_OnBothEnds_AndRidingItIsPredictedExactly()
        {
            var (session, host) = Built();
            var world = host.World!;
            var truth = session.Truth(host);
            var interaction = new InteractionController(host);
            // Beside the west line, looking at its middle tile.
            truth.Move.X = TileCentre(6);
            truth.Move.Z = TileCentre(Row) + 1.4f;
            session.Run(10);
            var target = world.Constructs.At(6, Row)!;
            var box = AimBox.Built(world.Map, target);
            ViewRay.Aim(world.Local, box.X, box.Y, box.Z, out host.Input.YawRadians, out host.Input.PitchRadians);
            interaction.Update(1.0 / 30, false, false);
            Assert.Equal(InteractKind.PushBelt, interaction.Prompt.Kind);
            Assert.Equal("CONVEYOR BELT\n[hold E] Push  ·  ×1.5 while held", HudText.Prompt(world, interaction.Prompt, out _));
            var server = session.Sim.Belts.SegmentAt(5, Row)!;
            var mirror = world.Belts.SegmentAt(5, Row)!;
            for (int i = 0; i < 30; i++)
            {
                interaction.Update(1.0 / 30, true, false);
                session.Run(1);
            }
            Assert.Equal("CONVEYOR BELT\nPushing  ·  3.0 m/s", HudText.Prompt(world, interaction.Prompt, out var tone));
            Assert.Equal(PromptTone.Match, tone);
            Assert.True(server.PushTicks > 0 && mirror.PushTicks > 0, $"pushed {server.PushTicks} on the server, {mirror.PushTicks} on the client");
            // Let go, both run out.
            for (int i = 0; i < 40; i++)
            {
                interaction.Update(1.0 / 30, false, false);
                session.Run(1);
            }
            Assert.Equal((0, 0), (server.PushTicks, mirror.PushTicks));

            // Stepping onto the belt: carried east on both ends alike, nothing to correct.
            truth.Move.Z = TileCentre(Row);
            session.Run(10);
            float x0 = world.Local.X;
            session.Run(30);
            Assert.InRange(world.Local.X - x0, 1.8f, 2.2f);
            Assert.Equal(world.Map.HeightAt(world.Local.X, world.Local.Z) + BeltNetwork.SurfaceHeight, world.Local.Y, 3);
            session.Run(5);
            Assert.True(System.Math.Abs(world.Local.X - truth.Move.X) < 0.25f, $"client {world.Local.X}, server {truth.Move.X}");
        }

        [Fact]
        public void ALineOverTheStreet_ByAClient_IsTheSameOnBothEnds_AndForALateJoiner()
        {
            var session = new Session();
            var host = session.Join("host");
            Assert.NotEqual(0u, host.PressGo());
            session.Run(10);
            var truth = session.Truth(host);
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("plank"), 30)));
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("iron_ingot"), 30)));
            session.Run(10);
            var world = host.World!;
            int x = -1;
            for (int cx = 16; cx < world.Map.Cols - 2 && x < 0; cx++)
            {
                bool open = true;
                for (int z = 10; z <= 17 && open; z++)
                    if (z < 13 || z > 14) open = BuildRules.CheckTile(world.Map, world.Constructs, cx, z) == OpResult.Ok;
                if (open) x = cx;
            }
            Assert.True(x >= 0, "no open column across Larch Lane");
            RecipeDef R(string id) => session.Content.Recipes.Single(r => r.Building.Id == id);
            // South over Larch Lane (rows 13, 14): a belt, a ramp up, two elevated belts, a ramp down, a belt.
            foreach (var (id, z, rot) in new[] { ("belt_mk1", 10, 1), ("belt_mk1_ramp", 11, 1), ("belt_mk1_elevated", 13, 1), ("belt_mk1_elevated", 14, 1), ("belt_mk1_ramp", 15, 5), ("belt_mk1", 17, 1) })
            {
                truth.Move.X = TileCentre(x) + 1.6f;
                truth.Move.Z = TileCentre(z);
                session.Run(10);
                Assert.Equal(OpResult.Ok, world.PlaceState(R(id), x, z, rot));
                Assert.NotEqual(0u, host.PlaceConstruct(R(id), x, z, rot));
                session.Run(10);
            }
            Assert.Equal(6, session.Sim.Constructs.All.Count);
            var ramp = world.Constructs.At(x, 16)!;
            Assert.Equal(("belt_mk1_ramp", 5), (ramp.Def.Id, (int)ramp.Rotation));
            Assert.Same(ramp, world.Constructs.At(x, 15));
            Assert.Equal(session.Sim.Belts.Segments.Select(sg => sg.Head), world.Belts.Segments.Select(sg => sg.Head));
            Assert.Equal(5, world.Belts.Segments.Count);
            Assert.Equal("   ·   up to level 1", HudText.RampNote(world, world.Constructs.At(x, 11)!.Def, x, 11, world.Constructs.At(x, 11)!.Rotation));
            Assert.Equal("   ·   down to level 0", HudText.RampNote(world, ramp.Def, x, 15, ramp.Rotation));

            // Three letters across: the client's mirror has them where the server does, and they are drawn a level up over the street.
            var head = session.Sim.Belts.SegmentAt(x, 10)!;
            var dest = session.Sim.Map.Destinations.Single(d => d.Address.Number == 1);
            for (uint i = 0; i < 3; i++)
            {
                Assert.True(session.Sim.PutOnBelt(head, new MailItem { Id = 970100 + i, Kind = session.Content.MailKind("letter").Index, Address = dest.Address }));
                session.Run(10);
            }
            // 16 m at 2 m/s.
            session.Run(300);
            var mirrorOver = world.Belts.SegmentAt(x, 13)!;
            Assert.Equal(BeltNetwork.LevelHeight, world.Belts.HeightAt(mirrorOver, 1f), 3);
            Assert.Equal(Layout(session.Sim.Belts), Layout(world.Belts));
            Assert.Equal(3, session.Sim.Belts.SegmentAt(x, 17)!.Items.Count);
            Assert.Equal(0, world.BeltMismatches);

            // Whoever joins now gets the two-tile ramps and the mail from the Welcome.
            var late = session.Join("late");
            session.Run(10);
            Assert.Same(late.World!.Constructs.At(x, 11), late.World.Constructs.At(x, 12));
            Assert.Equal(Layout(session.Sim.Belts), Layout(late.World.Belts));
        }

        [Fact]
        public void WalkingUpTwoLevelRamps_ClientPredictionMatchesServer_AndSteppingOffFallsInSync()
        {
            var session = new Session(delay: 2);
            var host = session.Join("host");
            Assert.NotEqual(0u, host.PressGo());
            session.Run(14);
            var world = host.World!;
            var truth = session.Truth(host);

            // Find an open column across Larch Lane (z=10..17) and build a 2-level ramp line.
            int x = -1;
            for (int cx = 16; cx < world.Map.Cols - 2 && x < 0; cx++)
            {
                bool open = true;
                for (int z = 10; z <= 17 && open; z++)
                    if (z < 13 || z > 14) open = BuildRules.CheckTile(world.Map, world.Constructs, cx, z) == OpResult.Ok;
                if (open) x = cx;
            }
            Assert.True(x >= 0, "no open column across Larch Lane");
            var ramp = session.Content.Building("belt_mk1_ramp");
            var elevated = session.Content.Building("belt_mk1_elevated");
            session.Sim.PutUp(ramp, x, 11, 1);     // 11..12: 0->1
            session.Sim.PutUp(elevated, x, 13, 1); // 13: L1
            session.Sim.PutUp(elevated, x, 14, 1); // 14: L1
            session.Sim.PutUp(ramp, x, 15, 1);     // 15..16: 1->2
            session.Sim.PutUp(elevated, x, 17, 1); // 17: L2
            // Park host at the low approach (x, 10) and sync before walking.
            truth.Move.X = TileCentre(x);
            truth.Move.Z = TileCentre(10);
            truth.Move.Y = 0f;
            truth.Move.Grounded = true;
            session.Run(16);
            Assert.Equal(4, world.Constructs.BeltInLevel(x, 17));

            // Walk south up Ramp 1 -> Level 1 -> Ramp 2 -> Level 2 via real client input.
            float level2Y = BeltNetwork.SurfaceHeight + 2f * BeltNetwork.LevelHeight;
            host.Input.MoveZ = 1f;
            for (int i = 0; i < 120 && world.Local.Z < TileCentre(17); i++)
                session.Run(1);
            host.Input.MoveZ = 0f;
            session.Run(20);

            Assert.Equal(level2Y, world.Local.Y, 2);
            Assert.Equal(level2Y, truth.Move.Y, 2);
            Assert.True(world.Local.Grounded && truth.Move.Grounded);
            Assert.True(System.MathF.Abs(world.Local.Z - truth.Move.Z) < 0.05f, $"client Z {world.Local.Z} vs server Z {truth.Move.Z}");
            Assert.True(System.MathF.Abs(world.Local.Y - truth.Move.Y) < 0.02f, $"client Y {world.Local.Y} vs server Y {truth.Move.Y}");

            // Standing still on level 2: not carried on either client or server.
            float heldZ = world.Local.Z;
            session.Run(30);
            Assert.Equal(heldZ, world.Local.Z, 3);
            Assert.Equal(heldZ, truth.Move.Z, 3);

            // Step west off the level-2 belt: falls with gravity to ground on both ends in sync.
            host.Input.MoveX = -1f;
            bool sawAirborne = false;
            for (int i = 0; i < 30 && world.Local.X > TileCentre(x - 1); i++)
            {
                session.Run(1);
                if (!world.Local.Grounded) sawAirborne = true;
            }
            host.Input.MoveX = 0f;
            for (int i = 0; i < 40; i++)
            {
                session.Run(1);
                if (!world.Local.Grounded) sawAirborne = true;
            }
            Assert.True(sawAirborne, "stepping off level-2 belt should fall through the air");
            Assert.True(world.Local.Grounded && truth.Move.Grounded);
            Assert.Equal(0f, world.Local.Y, 2);
            Assert.Equal(0f, truth.Move.Y, 2);
            Assert.True(System.MathF.Abs(world.Local.X - truth.Move.X) < 0.05f, $"client X {world.Local.X} vs server X {truth.Move.X}");
        }

        [Fact]
        public void MultiLevelBuildAim_ExtendsPastRampHighEnd_ShowsLevelPrompt_KeepsPipetteAndRemove_AndRendersAtLevelTwo()
        {
            const double Dt = 1.0 / 30.0;
            var session = new Session();
            var host = session.Join("host");
            Assert.NotEqual(0u, host.PressGo());
            session.Run(10);
            var truth = session.Truth(host);
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("plank"), 40)));
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("iron_ingot"), 40)));
            session.Run(10);
            var world = host.World!;

            int x = -1;
            for (int cx = 16; cx < world.Map.Cols - 2 && x < 0; cx++)
            {
                bool open = true;
                for (int z = 10; z <= 18 && open; z++)
                    if (z < 13 || z > 14) open = BuildRules.CheckTile(world.Map, world.Constructs, cx, z) == OpResult.Ok;
                if (open) x = cx;
            }
            Assert.True(x >= 0, "no open column across Larch Lane");
            RecipeDef R(string id) => session.Content.Recipes.Single(r => r.Building.Id == id);
            var rampRecipe = R("belt_mk1_ramp");
            var elevRecipe = R("belt_mk1_elevated");

            var build = new BuildController(host);
            Assert.True(build.Toggle());

            // 1. Place Ramp 1 at (x, 11..12) facing South (rot = 1).
            truth.Move.X = TileCentre(x);
            truth.Move.Z = TileCentre(10);
            session.Run(10);
            build.Select(rampRecipe);
            build.Rotate(); // rot = 1 (South, up)
            ViewRay.Aim(world.Local, TileCentre(x), 0f, TileCentre(11), out host.Input.YawRadians, out host.Input.PitchRadians);
            build.Update(Dt, false, false);
            Assert.Equal((BuildAim.Place, x, 11, OpResult.Ok), (build.Ghost.Aim, build.Ghost.Tx, build.Ghost.Tz, build.Ghost.State));
            Assert.Contains("up to level 1", HudText.BuildPrompt(world, build.Ghost, out _));
            build.Update(Dt, true, false);
            session.Run(10);
            var ramp1 = world.Constructs.At(x, 11)!;
            Assert.Equal("belt_mk1_ramp", ramp1.Def.Id);

            // 2. Standing behind the ramp at (x, 10), aim straight THROUGH Ramp 1's high end at empty tile (x, 13):
            // with Elevated Belt selected, the ghost must reach (x, 13) instead of being blocked by Ramp 1's AimBox!
            build.Select(elevRecipe);
            ViewRay.Aim(world.Local, TileCentre(x), 0f, TileCentre(13), out host.Input.YawRadians, out host.Input.PitchRadians);
            build.Update(Dt, false, false);
            Assert.Equal((BuildAim.Place, x, 13, OpResult.Ok), (build.Ghost.Aim, build.Ghost.Tx, build.Ghost.Tz, build.Ghost.State));
            build.Update(Dt, true, false, placeHeld: true);
            build.Update(Dt, false, false, placeHeld: false);
            session.Run(10);
            Assert.Equal("belt_mk1_elevated", world.Constructs.At(x, 13)?.Def.Id);
            Assert.NotEqual(0u, host.PlaceConstruct(elevRecipe, x, 14, 1));
            session.Run(10);

            // 3. Aim at (x, 15) past the level-1 Elevated Belt with Belt Ramp (rot = 1): prompt says "up to level 2"!
            truth.Move.X = TileCentre(x) + 1.8f;
            truth.Move.Z = TileCentre(15);
            session.Run(10);
            build.Select(rampRecipe);
            while (build.Rotation != 1) build.Rotate();
            ViewRay.Aim(world.Local, TileCentre(x), 0f, TileCentre(15), out host.Input.YawRadians, out host.Input.PitchRadians);
            build.Update(Dt, false, false);
            Assert.Equal((BuildAim.Place, x, 15, OpResult.Ok), (build.Ghost.Aim, build.Ghost.Tx, build.Ghost.Tz, build.Ghost.State));
            Assert.Contains("up to level 2", HudText.BuildPrompt(world, build.Ghost, out _));
            build.Update(Dt, true, false);
            session.Run(10);
            Assert.Equal("belt_mk1_ramp", world.Constructs.At(x, 15)?.Def.Id);
            Assert.Equal(2, world.Constructs.BeltInLevel(x, 15));
            Assert.Equal(4, world.Constructs.BeltOutLevel(x, 16));

            // 4. Place Level-2 Elevated Belt at (x, 17); verify AimBox is at level-2 deck height and Ramp Down past it says "down to level 1".
            Assert.NotEqual(0u, host.PlaceConstruct(elevRecipe, x, 17, 1));
            session.Run(10);
            var elev2 = world.Constructs.At(x, 17)!;
            var box2 = AimBox.Built(world.Map, elev2, world.Constructs);
            Assert.InRange(box2.Y, 2f * BeltNetwork.LevelHeight, 2f * BeltNetwork.LevelHeight + 0.6f);

            truth.Move.X = TileCentre(x) + 1.8f;
            truth.Move.Z = TileCentre(18);
            session.Run(10);
            while (build.Rotation != 5) build.Rotate(); // South, down
            ViewRay.Aim(world.Local, TileCentre(x), 0f, TileCentre(18), out host.Input.YawRadians, out host.Input.PitchRadians);
            build.Update(Dt, false, false);
            Assert.Contains("down to level 1", HudText.BuildPrompt(world, build.Ghost, out _));

            // 5. Standing ON TOP of Level-2 Elevated Belt (y = 4.76), aiming slightly down ahead places at (x, 18) on the deck plane!
            truth.Move.X = TileCentre(x);
            truth.Move.Z = TileCentre(17);
            truth.Move.Y = BeltNetwork.SurfaceHeight + 2f * BeltNetwork.LevelHeight;
            truth.Move.Grounded = true;
            session.Run(10);
            build.Select(elevRecipe);
            ViewRay.Aim(world.Local, TileCentre(x), world.Local.Y, TileCentre(18), out host.Input.YawRadians, out host.Input.PitchRadians);
            build.Update(Dt, false, false);
            Assert.Equal((BuildAim.Place, x, 18, OpResult.Ok), (build.Ghost.Aim, build.Ghost.Tx, build.Ghost.Tz, build.Ghost.State));
            build.Update(Dt, true, false, placeHeld: true);
            build.Update(Dt, false, false, placeHeld: false);
            session.Run(10);
            Assert.Equal(4, world.Constructs.BeltInLevel(x, 18));

            // 6. Item rendered on Level-2 segment sits at SurfaceHeight + 2 * LevelHeight.
            var serverSeg2 = session.Sim.Belts.SegmentAt(x, 17)!;
            var dest = session.Sim.Map.Destinations[0];
            Assert.True(session.Sim.PutOnBelt(serverSeg2, TestMail.Letter(session.Content, dest.Address, 991234, session.Sim.Run.Shift)));
            session.Run(15);
            var clientSeg2 = world.Belts.SegmentAt(x, 17)!;
            var poses = new BeltItemPose[1];
            var scratch = new float[1];
            Assert.Equal(1, BeltItemRender.ComputePoses(world, clientSeg2, 0f, poses, scratch));
            Assert.Equal(BeltNetwork.SurfaceHeight + 2f * BeltNetwork.LevelHeight, poses[0].Y, 2);

            // 7. Pipette (Q) and RMB hold removal still work on ramps and raised belts!
            truth.Move.X = TileCentre(x) + 1.8f;
            truth.Move.Z = TileCentre(16);
            truth.Move.Y = 0f;
            truth.Move.Grounded = true;
            session.Run(10);
            var ramp2 = world.Constructs.At(x, 15)!;
            var ramp2Box = AimBox.Built(world.Map, ramp2, world.Constructs);
            ViewRay.Aim(world.Local, ramp2Box.X, ramp2Box.Y, ramp2Box.Z, out host.Input.YawRadians, out host.Input.PitchRadians);
            build.Update(Dt, false, false);
            Assert.Equal(BuildAim.Construct, build.Ghost.Aim);
            Assert.Same(ramp2, build.Ghost.Target);
            Assert.True(build.Pipette());
            Assert.Same(rampRecipe, build.Recipe);
            Assert.Equal(1, build.Rotation);

            // Hold RMB to remove Ramp 2.
            for (int i = 0; i < 20; i++) build.Update(Dt, false, true);
            session.Run(10);
            Assert.Null(session.Sim.Constructs.At(x, 15));
            Assert.Null(world.Constructs.At(x, 15));
        }

        [Fact]
        public void ADragLine_ByAClient_IsBuiltTileByTile_AndItsGhostSaysWhichTilesWouldBe()
        {
            var session = new Session();
            var host = session.Join("host");
            Assert.NotEqual(0u, host.PressGo());
            session.Run(10);
            var truth = session.Truth(host);
            truth.Move.X = TileCentre(9);
            truth.Move.Z = TileCentre(Row) + 1f;
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("plank"), 3)));
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("iron_ingot"), 9)));
            session.Run(10);
            var belt = session.Content.Recipes.Single(r => r.Building.Id == "belt_mk1");
            var states = new List<(int, int, OpResult)>();
            // From the verge east into the mailbox's tile: five open, the mailbox blocked; three planks.
            Assert.True(host.World!.LineStates(belt, 7, Row, 12, Row, states));
            Assert.Equal(new[] { OpResult.Ok, OpResult.Ok, OpResult.Ok, OpResult.MissingMaterials, OpResult.MissingMaterials, OpResult.Blocked },
                states.Select(t => t.Item3));
            Assert.False(host.World.LineStates(belt, 7, Row, 9, Row + 1, states));
            Assert.NotEqual(0u, host.PlaceLine(belt, 7, Row, 12, Row, 0));
            session.Run(10);
            Assert.Equal(new[] { 7, 8, 9 }, session.Sim.Constructs.All.Select(c => c.Tx));
            Assert.Equal(3, host.World.Constructs.All.Count);
            Assert.Equal(0, BuildRules.Have(host.World.Hotbar, host.World.Inventory, session.Content.Item("plank")));
            // Nothing left to lay with: no request.
            Assert.Equal(0u, host.PlaceLine(belt, 10, Row, 11, Row, 0));
        }

        [Fact]
        public void TheClientsBelts_FollowTheServers_ChecksumsAgree_AndALateJoinerSeesWhatRides()
        {
            var (session, host) = Built(delay: 3);
            var sim = session.Sim;
            var to = sim.Map.Destinations.Single(d => d.Address.Number == 1);
            var west = sim.Belts.SegmentAt(5, Row)!;
            var north = sim.Belts.SegmentAt(8, Row - 2)!;
            uint id = 960000;
            for (int i = 0; i < 6 * 30; i++)
            {
                if (i % 8 == 0) sim.PutOnBelt(i % 16 == 0 ? west : north, TestMail.Letter(session.Content, to.Address, id++, sim.Run.Shift));
                session.Run(1);
            }
            // Backed up at the shut mailbox (Prep), nothing moves: what is where is the same on both ends.
            session.Run(10 * 30);
            Assert.True(sim.Belts.ItemCount > 10);
            Assert.Equal(Layout(sim.Belts), Layout(host.World!.Belts));
            // Never ahead of the server: nothing drawn past a segment's end.
            foreach (var s in host.World.Belts.Segments)
                Assert.All(s.Items, it => Assert.True(it.Pos <= s.LaneLength(it.Lane) + 1e-3f));
            session.Run(3 * 30);
            Assert.Equal(0, host.World.BeltMismatches);

            var late = session.Join("late");
            session.Run(10);
            Assert.Equal(Layout(sim.Belts), Layout(late.World!.Belts));
            session.Run(3 * 30);
            Assert.Equal(0, late.World.BeltMismatches);

            // Into Delivery: the mailbox takes them one by one; the feed says a belt did it.
            Assert.NotEqual(0u, host.PressGo());
            Assert.NotEqual(0u, late.PressGo());
            session.Run(10);
            Assert.Equal(RunPhase.Delivery, sim.Run.Phase);
            int before = sim.Belts.ItemCount;
            session.Run(5 * 30);
            Assert.True(sim.Belts.ItemCount <= before - 8, $"{before} → {sim.Belts.ItemCount}");
            // Until the belts are empty (two letters a second go in): then both ends agree again.
            for (int i = 0; i < 60 * 30 && sim.Belts.ItemCount > 0; i++) session.Run(1);
            session.Run(20);
            Assert.Equal(0, sim.Belts.ItemCount);
            Assert.Equal(Layout(sim.Belts), Layout(host.World.Belts));
            Assert.Equal(sim.Economy.Wallet, host.World.Global.Wallet);
            Assert.Equal(0, host.World.BeltMismatches + late.World.BeltMismatches);
        }

        [Fact]
        public void AClientWhoseBeltIsOff_IsSentTheSegmentWhole()
        {
            var (session, host) = Built();
            var sim = session.Sim;
            var to = sim.Map.Destinations.Single(d => d.Address.Number == 1);
            var merged = sim.Belts.SegmentAt(8, Row)!;
            sim.PutOnBelt(merged, TestMail.Letter(session.Content, to.Address, 950001, sim.Run.Shift));
            session.Run(10);
            Assert.Equal(Layout(sim.Belts), Layout(host.World!.Belts));
            // The client loses an item (a bug, a missed event): the next checksum puts it right.
            Assert.True(host.World.Belts.RemoveMail(950001));
            session.Run(BeltChecksum + 10);
            Assert.True(host.World.BeltMismatches >= 1);
            Assert.Equal(Layout(sim.Belts), Layout(host.World.Belts));
            int mismatches = host.World.BeltMismatches;
            session.Run(2 * BeltChecksum);
            Assert.Equal(mismatches, host.World.BeltMismatches);
        }

        private const int BeltChecksum = SimWorld.BeltChecksumTicks;

        private static void LookAt(ClientRuntime client, int tx, int tz) =>
            ViewRay.Aim(client.World!.Local, TileCentre(tx), 0f, TileCentre(tz), out client.Input.YawRadians, out client.Input.PitchRadians);

        [Fact]
        public void BuildMode_PressHoldAndLetGo_LaysALine_ABeltTheWayItWasDrawn_AWallAlongIt()
        {
            var session = new Session();
            var host = session.Join("host");
            Assert.NotEqual(0u, host.PressGo());
            session.Run(10);
            var truth = session.Truth(host);
            truth.Move.X = TileCentre(8);
            truth.Move.Z = TileCentre(Row) + 1f;
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("plank"), 10)));
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("iron_ingot"), 10)));
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("log"), 9)));
            session.Run(10);
            var build = new BuildController(host);
            Assert.True(build.Toggle());
            var recipes = session.Content.Recipes.ToList();
            Assert.True(build.PressKey(recipes.FindIndex(r => r.Building.Id == "belt_mk1")));

            // Drawn from east to west: the belts run west.
            LookAt(host, 9, Row);
            build.Update(Dt, true, false, placeHeld: true);
            Assert.Single(build.Ghost.Line!);
            LookAt(host, 5, Row);
            build.Update(Dt, false, false, placeHeld: true);
            Assert.Equal(5, build.Ghost.Line!.Count);
            Assert.Equal((9, Row, 2), (build.Ghost.Tx, build.Ghost.Tz, build.Ghost.Rotation));
            // A little off the line: it keeps to the row.
            LookAt(host, 5, Row - 1);
            build.Update(Dt, false, false, placeHeld: true);
            Assert.All(build.Ghost.Line!, t => Assert.Equal(Row, t.Tz));
            Assert.Equal(5, build.Ghost.LineOk);
            build.Update(Dt, false, false, placeHeld: false);
            session.Run(10);
            build.Update(Dt, false, false, placeHeld: false);
            Assert.Null(build.Ghost.Line);
            Assert.Equal(new[] { 9, 8, 7, 6, 5 }, session.Sim.Constructs.All.Select(c => c.Tx));
            Assert.All(session.Sim.Constructs.All, c => Assert.Equal(2, c.Rotation));
            var seg = Assert.Single(host.World!.Belts.Segments);
            Assert.Equal(9 + Row * host.World.Map.Cols, seg.Head);

            // A wall drawn down a column stands along it; three Logs a wall, three walls.
            Assert.True(build.PressKey(recipes.FindIndex(r => r.Building.Id == "wall_wood")));
            truth.Move.X = TileCentre(9);
            truth.Move.Z = TileCentre(Row - 2) + 1f;
            session.Run(10);
            LookAt(host, 8, Row - 2);
            build.Update(Dt, true, false, placeHeld: true);
            LookAt(host, 8, Row - 1);
            build.Update(Dt, false, false, placeHeld: true);
            Assert.Equal(2, build.Ghost.Line!.Count);
            build.Update(Dt, false, false, placeHeld: false);
            session.Run(10);
            var walls = session.Sim.Constructs.All.Where(c => c.Def.Id == "wall_wood").ToList();
            Assert.Equal(2, walls.Count);
            Assert.All(walls, w => Assert.True(w.AlongZ));

            // A press let go where it began builds the one tile, as before.
            LookAt(host, 9, Row - 3);
            build.Update(Dt, true, false, placeHeld: false);
            session.Run(10);
            Assert.NotNull(session.Sim.Constructs.At(9, Row - 3));
        }

        private const double Dt = 1.0 / 30.0;

        [Fact]
        public void ThroughASplitterAndAMerger_TheClientsMirrorFollows()
        {
            var session = new Session(delay: 2);
            var host = session.Join("host");
            Assert.NotEqual(0u, host.PressGo());
            session.Run(15);
            var sim = session.Sim;
            var truth = session.Truth(host);
            truth.Move.X = TileCentre(10);
            truth.Move.Z = TileCentre(5);
            Assert.True(sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("plank"), 20)));
            Assert.True(sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("iron_ingot"), 20)));
            session.Run(15);
            RecipeDef R(string id) => session.Content.Recipes.Single(r => r.Building.Id == id);
            // In at (8, 5), split three ways at (9, 5): north, east, south; the north and south ways
            // turn back east and meet the middle one in a merger at (11, 5), out at (12, 5).
            Assert.NotEqual(0u, host.PlaceConstruct(R("belt_mk1"), 8, 5, 0));
            Assert.NotEqual(0u, host.PlaceConstruct(R("splitter"), 9, 5, 0));
            Assert.NotEqual(0u, host.PlaceConstruct(R("belt_mk1"), 9, 4, 3));
            Assert.NotEqual(0u, host.PlaceConstruct(R("belt_mk1"), 9, 6, 1));
            session.Run(10);
            Assert.NotEqual(0u, host.PlaceConstruct(R("belt_mk1"), 9, 3, 0));
            Assert.NotEqual(0u, host.PlaceConstruct(R("belt_mk1"), 9, 7, 0));
            Assert.NotEqual(0u, host.PlaceConstruct(R("belt_mk1"), 10, 5, 0));
            session.Run(10);
            Assert.NotEqual(0u, host.PlaceConstruct(R("belt_mk1"), 10, 3, 0));
            Assert.NotEqual(0u, host.PlaceConstruct(R("belt_mk1"), 10, 7, 0));
            Assert.NotEqual(0u, host.PlaceConstruct(R("belt_mk1"), 11, 3, 1));
            session.Run(10);
            Assert.NotEqual(0u, host.PlaceConstruct(R("belt_mk1"), 11, 4, 1));
            Assert.NotEqual(0u, host.PlaceConstruct(R("belt_mk1"), 11, 7, 3));
            Assert.NotEqual(0u, host.PlaceConstruct(R("belt_mk1"), 11, 6, 3));
            session.Run(10);
            Assert.NotEqual(0u, host.PlaceConstruct(R("merger"), 11, 5, 0));
            Assert.NotEqual(0u, host.PlaceConstruct(R("belt_mk1"), 12, 5, 0));
            session.Run(15);
            Assert.Equal(15, sim.Constructs.All.Count);
            var merger = sim.Belts.SegmentAt(11, 5)!;
            Assert.Equal(3, merger.Ins.Count);
            Assert.Equal(3, sim.Belts.SegmentAt(9, 5)!.Outs.Count);

            var to = sim.Map.Destinations.Single(d => d.Address.Number == 1);
            var input = sim.Belts.SegmentAt(8, 5)!;
            uint id = 940000;
            for (int i = 0; i < 9 * 30; i++)
            {
                if (i % 9 == 0) sim.PutOnBelt(input, TestMail.Letter(session.Content, to.Address, id++, sim.Run.Shift));
                session.Run(1);
            }
            session.Run(10 * 30);
            // Everything backed up at the open end out of the merger: the same on both ends.
            Assert.True(sim.Belts.SegmentAt(12, 5)!.Items.Count > 0);
            Assert.Equal(Layout(sim.Belts), Layout(host.World!.Belts));
            Assert.Equal(0, host.World.BeltMismatches);
        }

        [Fact]
        public void BuildMode_AimingOrDraggingOntoAnExistingBelt_GhostMatchesServer_AndStillAllowsRemoveAndPipette()
        {
            var session = new Session();
            var host = session.Join("host");
            Assert.NotEqual(0u, host.PressGo());
            session.Run(10);
            var truth = session.Truth(host);
            truth.Move.X = TileCentre(8);
            truth.Move.Z = TileCentre(Row) + 2f;
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("plank"), 4)));
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("iron_ingot"), 4)));
            Assert.True(session.Sim.Give(truth.Inventory, ItemStack.OfItem(session.Content.Item("log"), 3)));
            session.Run(10);

            var belt = session.Content.Recipes.Single(r => r.Building.Id == "belt_mk1");
            var wall = session.Content.Recipes.Single(r => r.Building.Id == "wall_wood");
            // Lay two East belts at (7, Row) and (8, Row) (2 planks + 2 ingots left) and a wall at (9, Row).
            Assert.NotEqual(0u, host.PlaceLine(belt, 7, Row, 8, Row, 0));
            Assert.NotEqual(0u, host.PlaceConstruct(wall, 9, Row, 0));
            session.Run(10);

            var world = host.World!;
            var build = new BuildController(host);
            Assert.True(build.Toggle());
            build.Select(belt);

            // Rotate ghost to North (3) and aim at both the center and outer margin of the existing belt at (8, Row).
            for (int r = 0; r < 3; r++) Assert.True(build.Rotate());
            var box = AimBox.Built(world.Map, world.Constructs.At(8, Row)!);
            ViewRay.Aim(world.Local, box.X, box.Y, box.Z, out host.Input.YawRadians, out host.Input.PitchRadians);
            build.Update(Dt, false, false);
            Assert.Equal((BuildAim.Place, 8, Row, OpResult.Ok), (build.Ghost.Aim, build.Ghost.Tx, build.Ghost.Tz, build.Ghost.State));
            Assert.Same(world.Constructs.At(8, Row), build.Ghost.Target);

            // Aiming at the outer ground edge of the same belt tile also shows valid placement (never "Something stands there").
            ViewRay.Aim(world.Local, TileCentre(8), 0f, TileCentre(Row) + 0.85f, out host.Input.YawRadians, out host.Input.PitchRadians);
            build.Update(Dt, false, false);
            Assert.Equal((BuildAim.Place, 8, Row, OpResult.Ok), (build.Ghost.Aim, build.Ghost.Tx, build.Ghost.Tz, build.Ghost.State));

            // Click LMB: turns (8, Row) to North on both server and client, spending 0 materials.
            build.Update(Dt, true, false, placeHeld: false);
            session.Run(10);
            Assert.Equal(3, session.Sim.Constructs.At(8, Row)!.Rotation);
            Assert.Equal(3, world.Constructs.At(8, Row)!.Rotation);
            Assert.Equal(2, BuildRules.Have(world.Hotbar, world.Inventory, session.Content.Item("plank")));

            // Drag north starting ON existing belt (8, Row) to (8, Row - 2): all 3 tiles Ok with only 2 planks!
            LookAt(host, 8, Row);
            build.Update(Dt, true, false, placeHeld: true);
            LookAt(host, 8, Row - 2);
            build.Update(Dt, false, false, placeHeld: true);
            Assert.Equal(3, build.Ghost.Line!.Count);
            Assert.Equal(3, build.Ghost.LineOk);
            Assert.All(build.Ghost.Line!, t => Assert.Equal(OpResult.Ok, t.State));
            build.Update(Dt, false, false, placeHeld: false);
            session.Run(10);
            Assert.Equal(3, session.Sim.Constructs.At(8, Row)!.Rotation);
            Assert.Equal(3, session.Sim.Constructs.At(8, Row - 1)!.Rotation);
            Assert.Equal(3, session.Sim.Constructs.At(8, Row - 2)!.Rotation);
            Assert.Equal(0, BuildRules.Have(world.Hotbar, world.Inventory, session.Content.Item("plank")));

            // Pipette (Q) still copies an existing belt's rotation even while belt recipe is selected.
            build.Rotate(); // now East (0)
            Assert.Equal(0, build.Rotation);
            LookAt(host, 8, Row - 1);
            build.Update(Dt, false, false);
            Assert.True(build.Pipette());
            Assert.Equal(3, build.Rotation);

            // Holding RMB on an existing belt still removes it.
            LookAt(host, 7, Row);
            for (int i = 0; i < 20; i++) build.Update(Dt, false, true);
            session.Run(10);
            Assert.Null(session.Sim.Constructs.At(7, Row));
            Assert.Null(world.Constructs.At(7, Row));

            // A wall tile stays Blocked for belt placement (ghost and server agree).
            Assert.Equal(OpResult.Blocked, world.PlaceState(belt, 9, Row, 0));
        }

        [Fact]
        public void CurvedBeltLine_SyncsIdenticallyBetweenServerAndClient_AndLateJoiner()
        {
            var session = new Session(delay: 2);
            var host = session.Join("host");
            var sim = session.Sim;
            Assert.NotEqual(0u, host.StartRun());
            session.Run(8);
            var hp = session.Truth(host);
            sim.Give(hp.Inventory, ItemStack.OfItem(session.Content.Item("plank"), 20));
            sim.Give(hp.Inventory, ItemStack.OfItem(session.Content.Item("iron_ingot"), 20));
            var belt = session.Content.Recipes.Single(r => r.Building.Id == "belt_mk1");
            hp.Move.X = TileCentre(10);
            hp.Move.Z = TileCentre(5);
            session.Run(6);

            // Build an S-curve with both right and left turns via normal client requests.
            host.PlaceConstruct(belt, 8, 5, 0);
            host.PlaceConstruct(belt, 9, 5, 1);
            host.PlaceConstruct(belt, 9, 6, 0);
            host.PlaceConstruct(belt, 10, 6, 0);
            host.PlaceConstruct(belt, 11, 6, 0);
            session.Run(16);

            Assert.Equal(BeltNetwork.TurnRight, sim.Belts.TurnAt(9, 5));
            Assert.Equal(BeltNetwork.TurnLeft, sim.Belts.TurnAt(9, 6));
            Assert.Equal(BeltNetwork.TurnRight, host.World!.Belts.TurnAt(9, 5));
            Assert.Equal(BeltNetwork.TurnLeft, host.World.Belts.TurnAt(9, 6));

            var seg = sim.Belts.SegmentAt(8, 5)!;
            var to = sim.Map.Destinations.Single(d => d.Address.Number == 1);
            uint id = 970000;
            for (int tick = 0; tick < 120; tick++)
            {
                if (tick % 12 == 0) sim.PutOnBelt(seg, TestMail.Letter(session.Content, to.Address, id++, sim.Run.Shift));
                session.Run(1);
            }
            session.Run(180);
            Assert.Equal(Layout(sim.Belts), Layout(host.World.Belts));
            Assert.Equal(0, host.World.BeltMismatches);

            var late = session.Join("late");
            session.Run(12);
            Assert.Equal(BeltNetwork.TurnRight, late.World!.Belts.TurnAt(9, 5));
            Assert.Equal(BeltNetwork.TurnLeft, late.World.Belts.TurnAt(9, 6));
            Assert.Equal(Layout(sim.Belts), Layout(late.World.Belts));
            Assert.Equal(0, late.World.BeltMismatches);
        }

        [Fact]
        public void RestingItemsAtABeltEnd_DoNotVibrate_AcrossFramesAndTicks_OrWhenPaused()
        {
            var session = new Session(delay: 1);
            var host = session.Join("host");
            var sim = session.Sim;
            Assert.NotEqual(0u, host.StartRun());
            session.Run(6);
            var hp = session.Truth(host);
            sim.Give(hp.Inventory, ItemStack.OfItem(session.Content.Item("plank"), 30));
            sim.Give(hp.Inventory, ItemStack.OfItem(session.Content.Item("iron_ingot"), 30));
            var belt = session.Content.Recipes.Single(r => r.Building.Id == "belt_mk1");
            hp.Move.X = TileCentre(10);
            hp.Move.Z = TileCentre(5);
            session.Run(6);

            // Build a dead-end belt with a corner: (8, 5) East -> (9, 5) South -> (9, 6) South -> (9, 7) South.
            host.PlaceConstruct(belt, 8, 5, 0);
            host.PlaceConstruct(belt, 9, 5, 1);
            host.PlaceConstruct(belt, 9, 6, 1);
            host.PlaceConstruct(belt, 9, 7, 1);
            session.Run(12);

            var seg = sim.Belts.SegmentAt(8, 5)!;
            var to = sim.Map.Destinations.Single(d => d.Address.Number == 1);
            uint id = 980000;
            // Put 6 letters (both lanes) plus a Cargo behind them so items back up tightly against the open end.
            for (int k = 0; k < 6; k++)
            {
                Assert.True(sim.PutOnBelt(seg, TestMail.Letter(session.Content, to.Address, id++, sim.Run.Shift)));
                session.Run(10);
            }
            // Wait for the letters to clear the head before placing Cargo (Length = 2 m).
            session.Run(45);
            var cargoKind = session.Content.MailKind("cargo");
            var cargo = new MailItem { Id = id++, Kind = cargoKind.Index, Address = to.Address, Value = 10, SpawnShift = 1, DeadlineShift = 2 };
            Assert.True(sim.PutOnBelt(seg, cargo));
            // Let everything pack firmly against the dead end on both server and client.
            session.Run(180);

            var clientWorld = host.World!;
            var clientSeg = clientWorld.Belts.SegmentAt(8, 5)!;
            Assert.Equal(7, clientSeg.Items.Count);
            Assert.Equal(Layout(sim.Belts), Layout(clientWorld.Belts));

            // Capture baseline rendered poses at tickFraction = 0.
            var baseline = new BeltItemPose[clientSeg.Items.Count];
            var scratch = new float[clientSeg.Items.Count];
            var current = new BeltItemPose[clientSeg.Items.Count];
            Assert.Equal(7, BeltItemRender.ComputePoses(clientWorld, clientSeg, 0f, baseline, scratch));

            // Sweep sub-tick frames (120 FPS = 4 rendered frames per 30 Hz sim tick) across 30 sim ticks:
            // every resting item (front AND backed-up queue AND cargo) must stay strictly stationary.
            float[] fractions = { 0f, 0.25f, 0.5f, 0.75f, 0.99f };
            for (int tick = 0; tick < 30; tick++)
            {
                foreach (float frac in fractions)
                {
                    int n = BeltItemRender.ComputePoses(clientWorld, clientSeg, frac, current, scratch);
                    Assert.Equal(baseline.Length, n);
                    for (int i = 0; i < n; i++)
                    {
                        float dx = current[i].X - baseline[i].X;
                        float dy = current[i].Y - baseline[i].Y;
                        float dz = current[i].Z - baseline[i].Z;
                        float drift = System.MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                        Assert.True(drift <= 1e-5f,
                            $"item #{i} (id={current[i].MailId}, lane={current[i].Lane}) vibrated {drift:0.0000} m at tick {tick}, frac={frac:0.00} (front {baseline[i].FrontPos:0.0000} -> {current[i].FrontPos:0.0000})");
                        Assert.Equal(baseline[i].Yaw, current[i].Yaw, 5);
                    }
                }
                session.Run(1);
            }

            // While paused, even a moving item on a fresh belt must not vibrate across sub-tick fractions!
            host.PlaceConstruct(belt, 11, 5, 0);
            host.PlaceConstruct(belt, 12, 5, 0);
            session.Run(8);
            var movingSeg = sim.Belts.SegmentAt(11, 5)!;
            Assert.True(sim.PutOnBelt(movingSeg, TestMail.Letter(session.Content, to.Address, id++, sim.Run.Shift)));
            session.Run(6);
            Assert.NotEqual(0u, host.SetPaused(true));
            session.Run(6);
            Assert.True(clientWorld.Paused);
            var clientMoving = clientWorld.Belts.SegmentAt(11, 5)!;
            Assert.Single(clientMoving.Items);
            var pausedBase = new BeltItemPose[1];
            var pausedCur = new BeltItemPose[1];
            var pausedScratch = new float[1];
            BeltItemRender.ComputePoses(clientWorld, clientMoving, 0f, pausedBase, pausedScratch);
            BeltItemRender.ComputePoses(clientWorld, clientMoving, 0.95f, pausedCur, pausedScratch);
            Assert.Equal(pausedBase[0].X, pausedCur[0].X, 5);
            Assert.Equal(pausedBase[0].Z, pausedCur[0].Z, 5);
        }

        [Fact]
        public void GroundBeltOnStreet_GhostAllowsAllRotations_AndReplicatesCornerAndCrossingWithoutWalkerCarry()
        {
            var session = new Session(delay: 1);
            var host = session.Join("host");
            var guest = session.Join("guest");
            var sim = session.Sim;
            Assert.NotEqual(0u, host.StartRun());
            session.Run(6);

            var hp = session.Truth(host);
            sim.Give(hp.Inventory, ItemStack.OfItem(session.Content.Item("plank"), 30));
            sim.Give(hp.Inventory, ItemStack.OfItem(session.Content.Item("iron_ingot"), 30));
            sim.Give(hp.Inventory, ItemStack.OfItem(session.Content.Item("log"), 10));
            var belt = session.Content.Recipes.Single(r => r.Building.Id == "belt_mk1");
            var wall = session.Content.Recipes.Single(r => r.Building.Id == "wall_wood");
            var clientWorld = host.World!;

            // Stand beside Larch Lane (z=13, East-West) and test ghost states & prompts.
            hp.Move.X = TileCentre(11);
            hp.Move.Z = TileCentre(13);
            session.Run(6);

            // Ground belts are valid in all 4 rotations on a street; walls remain OnStreet.
            for (int rot = 0; rot < 4; rot++)
                Assert.Equal(OpResult.Ok, clientWorld.PlaceState(belt, 11, 13, rot));
            Assert.Equal(OpResult.OnStreet, clientWorld.PlaceState(wall, 11, 13, 0));
            Assert.Equal("On the street: it stays open for the mail",
                HudText.PlaceReason(clientWorld, wall, OpResult.OnStreet));

            // Drag preview along Larch Lane and across Larch Lane are both all Ok.
            var line = new List<(int Tx, int Tz, OpResult State)>();
            Assert.True(clientWorld.LineStates(belt, 10, 13, 13, 13, line, 0));
            Assert.Equal(4, line.Count);
            Assert.All(line, t => Assert.Equal(OpResult.Ok, t.State));

            Assert.True(clientWorld.LineStates(belt, 12, 13, 12, 14, line, 1));
            Assert.Equal(2, line.Count);
            Assert.All(line, t => Assert.Equal(OpResult.Ok, t.State));
            var acrossGhost = new BuildGhost { Aim = BuildAim.Place, Recipe = belt, Tx = 12, Tz = 13, Rotation = 1, State = OpResult.Ok, Line = line };
            Assert.StartsWith("Lay 2 Conveyor Belts", HudText.BuildPrompt(clientWorld, acrossGhost, out var tone));
            Assert.Equal(PromptTone.Match, tone);

            // Drag-place 3 ground belts along Larch Lane (10..12, 13) East over the wire: replicates to host and guest.
            Assert.NotEqual(0u, host.PlaceLine(belt, 10, 13, 12, 13, 0));
            session.Run(12);
            Assert.Equal(3, sim.Belts.SegmentAt(10, 13)!.Tiles.Count);
            Assert.Equal(3, clientWorld.Belts.SegmentAt(10, 13)!.Tiles.Count);
            Assert.Equal(3, guest.World!.Belts.SegmentAt(10, 13)!.Tiles.Count);

            // Re-orienting an existing street belt across the street is allowed on client ghost & server.
            Assert.Equal(OpResult.Ok, clientWorld.PlaceState(belt, 12, 13, 1));
            var turnAcross = new BuildGhost
            {
                Aim = BuildAim.Place,
                Recipe = belt,
                Tx = 12,
                Tz = 13,
                Rotation = 1,
                State = OpResult.Ok,
                Target = clientWorld.Constructs.At(12, 13),
            };
            Assert.StartsWith("Turn Conveyor Belt   ·   free", HudText.BuildPrompt(clientWorld, turnAcross, out var turnTone));
            Assert.Equal(PromptTone.Match, turnTone);

            // Turn (12, 13) South to form a corner on the street and add (12, 14) South into 2 Larch Lane's mailbox (12, 15).
            Assert.NotEqual(0u, host.PlaceConstruct(belt, 12, 13, 1));
            Assert.NotEqual(0u, host.PlaceConstruct(belt, 12, 14, 1));
            session.Run(12);

            var dest2 = sim.Map.Destinations.Single(d => d.Address.Number == 2);
            Assert.Equal(BeltNetwork.TurnRight, sim.Belts.TurnAt(12, 13));
            Assert.Equal(BeltNetwork.TurnRight, clientWorld.Belts.TurnAt(12, 13));
            Assert.Equal(BeltNetwork.TurnRight, guest.World.Belts.TurnAt(12, 13));
            Assert.True(sim.Belts.SegmentAt(10, 13)!.HasCorners);
            Assert.Equal(BeltEndKind.Mailbox, sim.Belts.SegmentAt(10, 13)!.End);
            Assert.Equal(dest2.Id, sim.Belts.SegmentAt(10, 13)!.DestId);

            // Ready up into Delivery so the mailbox accepts the letter riding around the street corner.
            Assert.NotEqual(0u, host.SetReady(true));
            Assert.NotEqual(0u, guest.SetReady(true));
            session.Run(8);
            Assert.Equal(RunPhase.Delivery, sim.Run.Phase);

            // Feed mail onto the street belt: rides around the street corner and delivers to 2 Larch Lane across the street.
            var delivered = new List<DeliveredEvent>();
            host.EventReceived += ev => { if (ev is DeliveredEvent d) delivered.Add(d); };
            Assert.True(sim.PutOnBelt(sim.Belts.SegmentAt(10, 13)!, TestMail.Letter(session.Content, dest2.Address, 985001, sim.Run.Shift)));

            // Host is standing right on the street belt at (11, 13): neither server nor prediction carries them!
            float startX = hp.Move.X, startZ = hp.Move.Z;
            session.Run(210);
            Assert.Equal(startX, hp.Move.X, 3);
            Assert.Equal(startZ, hp.Move.Z, 3);
            Assert.Equal(startX, clientWorld.Local.X, 2);
            Assert.Equal(startZ, clientWorld.Local.Z, 2);
            Assert.Contains(delivered, d => d.MailId == 985001 && d.DestId == dest2.Id && d.Machine == DeliveryMachine.Belt);
            Assert.Equal(Layout(sim.Belts), Layout(clientWorld.Belts));
            Assert.Equal(Layout(sim.Belts), Layout(guest.World.Belts));
            Assert.Equal(0, clientWorld.BeltMismatches);
            Assert.Equal(0, guest.World.BeltMismatches);
        }

        [Fact]
        public void TapInteractAtABelt_PicksMailOffAcrossAllClients_AndUnblocksJammedMailboxLine()
        {
            var (session, host) = Built();
            var guest = session.Join("guest");
            var sim = session.Sim;
            var hostWorld = host.World!;
            var guestWorld = guest.World!;
            var truth = session.Truth(host);

            // Enter Delivery so the mailbox at (12, 12) accepts mail for house #1.
            Assert.NotEqual(0u, host.PressGo());
            Assert.NotEqual(0u, guest.PressGo());
            session.Run(12);
            Assert.Equal(RunPhase.Delivery, sim.Run.Phase);

            // Put a wrong-address letter in left lane followed by a correct-address letter in left lane on the mailbox segment (8..11, Row).
            var seg = sim.Belts.SegmentAt(8, Row)!;
            var house1 = sim.Map.Destinations.Single(d => d.Address.Number == 1);
            var wrongHouse = sim.Map.Houses.First(d => d.Id != house1.Id);
            var wrongLeft = TestMail.Letter(session.Content, wrongHouse.Address, 981001, sim.Run.Shift);
            var wrongRight = TestMail.Letter(session.Content, wrongHouse.Address, 981002, sim.Run.Shift);
            var rightBehind = TestMail.Letter(session.Content, house1.Address, 981003, sim.Run.Shift);
            Assert.True(sim.PutOnBelt(seg, wrongLeft));
            Assert.True(sim.PutOnBelt(seg, wrongRight));
            session.Run(15);
            Assert.True(sim.PutOnBelt(seg, rightBehind));
            session.Run(6 * 30);

            // All 3 items jammed at mailbox end on server, host, and guest.
            Assert.Equal(3, seg.Items.Count);
            Assert.Equal(Layout(sim.Belts), Layout(hostWorld.Belts));
            Assert.Equal(Layout(sim.Belts), Layout(guestWorld.Belts));

            // Stand north of tile 11 (closest to left lane) and aim at tile 11.
            truth.Move.X = TileCentre(11);
            truth.Move.Z = TileCentre(Row) - 1.2f;
            session.Run(12);
            var interaction = new InteractionController(host);
            var feed = new EventFeed();
            host.RequestCompleted += feed.OnRequest;
            var tile11 = hostWorld.Constructs.At(11, Row)!;
            var box = AimBox.Built(hostWorld.Map, tile11);
            ViewRay.Aim(hostWorld.Local, box.X, box.Y, box.Z, out host.Input.YawRadians, out host.Input.PitchRadians);

            // Prompt shows both hold-E push and tap-E take mail (preserving StartsWith("CONVEYOR BELT\n[hold E] Push")).
            interaction.Update(1.0 / 30, false, false);
            Assert.Equal(InteractKind.PushBelt, interaction.Prompt.Kind);
            Assert.True(interaction.Prompt.BeltHasItem);
            string promptText = HudText.Prompt(hostWorld, interaction.Prompt, out _);
            Assert.StartsWith("CONVEYOR BELT\n[hold E] Push", promptText);
            Assert.Contains("\n[tap E] Take mail", promptText);

            // Short tap of E (2 frames < 0.2s, then release): sends PickBeltItem, NOT PushBelt!
            interaction.Update(1.0 / 30, true, false, interactTapped: true);
            interaction.Update(1.0 / 30, true, false, interactTapped: false);
            Assert.False(interaction.Prompt.Pushing);
            interaction.Update(1.0 / 30, false, false, interactTapped: false);
            session.Run(12);

            // Host now holds wrongLeft in pockets; server, host, and guest all agree wrongLeft is off the belt;
            // and rightBehind has automatically delivered into house #1!
            Assert.Equal(0, seg.PushTicks);
            Assert.Contains(hostWorld.Hotbar.Entries.Concat(hostWorld.Inventory.Entries),
                e => e.Stack.Kind == StackKind.Mail && e.Stack.Mail.Any(m => m.Id == wrongLeft.Id));
            session.Run(60);
            Assert.Single(seg.Items);
            Assert.Equal(wrongRight.Id, seg.Items[0].Mail.Id);
            Assert.Equal(Layout(sim.Belts), Layout(hostWorld.Belts));
            Assert.Equal(Layout(sim.Belts), Layout(guestWorld.Belts));
            Assert.Equal(0, hostWorld.BeltMismatches + guestWorld.BeltMismatches);

            // Fill host pockets (hotbar, inventory, and active backpack) completely with 1x1 full stacks and single-frame tap E on wrongRight:
            // refused cleanly, feed explains why, item stays on belt everywhere.
            foreach (var e in truth.Hotbar.Entries.ToList()) if (e.X > 0) truth.Hotbar.Remove(e.EntryId);
            foreach (var e in truth.Inventory.Entries.ToList()) truth.Inventory.Remove(e.EntryId);
            if (truth.ActiveBackpack is { } bp)
                foreach (var e in bp.Entries.ToList()) bp.Remove(e.EntryId);
            var stone = session.Content.Item("stone");
            while (sim.Give(truth.Hotbar, ItemStack.OfItem(stone, stone.MaxStack))) { }
            while (sim.Give(truth.Inventory, ItemStack.OfItem(stone, stone.MaxStack))) { }
            if (truth.ActiveBackpack is { } bpFill)
                while (sim.Give(bpFill, ItemStack.OfItem(stone, stone.MaxStack))) { }
            session.Run(6);

            interaction.Update(1.0 / 30, false, false, interactTapped: true);
            session.Run(10);
            Assert.Single(seg.Items);
            Assert.Equal(Layout(sim.Belts), Layout(hostWorld.Belts));
            Assert.Equal(Layout(sim.Belts), Layout(guestWorld.Belts));
            Assert.Contains(feed.Entries, e => e.Text == "No room in your pockets");
        }
    }

    internal static class TestMail
    {
        public static MailItem Letter(ContentDb content, AddressId address, uint id, int shift)
        {
            var kind = content.MailKind("letter");
            return new MailItem { Id = id, Kind = kind.Index, Address = address, Value = (ushort)kind.BaseValue, SpawnShift = (byte)shift, DeadlineShift = (byte)shift };
        }
    }
}
