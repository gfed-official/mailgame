using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using PerformativeMail.Client;
using PerformativeMail.Client.Audio;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>Doc 13 §3: what is heard when, and what stays quiet.</summary>
    public class SoundDirectorTests
    {
        private sealed class Ears
        {
            public readonly List<SoundCue> Heard = new List<SoundCue>();
            public readonly SoundDirector Sounds;
            public readonly ClientWorld World;

            public Ears()
            {
                var hub = new LoopbackHub();
                var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = 1 }, hub);
                var ada = new ClientRuntime(Shared.Content, hub.CreateClient(), "Ada");
                for (int i = 0; i < 20; i++) { ada.Tick(); server.Tick(); }
                World = ada.World!;
                Sounds = new SoundDirector(Heard.Add);
                Wait(0);
                Heard.Clear();
            }

            /// <summary>The world as some message would have left it; only the client may write it.</summary>
            public void Now(string property, object? value) => typeof(ClientWorld).GetProperty(property)!.SetValue(World, value);

            public void Wait(double seconds) => Sounds.Frame(World, seconds);

            public string[] After(params SimEvent[] events)
            {
                Heard.Clear();
                foreach (var ev in events) Sounds.Heard(World, ev);
                return Heard.Select(c => c.Name).ToArray();
            }
        }

        private static string AudioFolder()
        {
            string root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root, "project.godot"))) root = Path.GetDirectoryName(root)!;
            return Path.Combine(root, "assets", "audio");
        }

        /// <summary>A song longer or shorter than its table row would stumble at every loop and change (tools/audio/README.md).</summary>
        [Fact]
        public void EverySong_IsAsLongAsItsTableRow()
        {
            foreach (var def in MusicDirector.Tracks.Values)
            {
                byte[] ogg = File.ReadAllBytes(Path.Combine(AudioFolder(), "music", def.File + ".ogg"));
                // The last Ogg page says how many samples came before its end.
                int page = ogg.AsSpan().LastIndexOf("OggS"u8);
                double seconds = BitConverter.ToInt64(ogg, page + 6) / 44100.0;
                Assert.True(Math.Abs(seconds - (MusicDirector.Lookahead + def.Length + 1)) < 0.01, $"{def.File}.ogg holds {seconds - MusicDirector.Lookahead - 1:0.0000} s of music; its row in MusicDirector.Tracks says {def.Length}");
            }
        }

        [Fact]
        public void EverySound_HasItsFiles_AndEveryFileItsSound()
        {
            string audio = AudioFolder();
            Assert.Equal(
                SoundTable.All.Keys.SelectMany(SoundTable.Files).Concat(SoundTable.Loops).OrderBy(n => n, StringComparer.Ordinal),
                Directory.GetFiles(Path.Combine(audio, "sfx"), "*.wav").Select(f => Path.GetFileNameWithoutExtension(f)!).OrderBy(n => n, StringComparer.Ordinal));
            Assert.Equal(
                MusicDirector.Tracks.Values.Select(t => t.File).OrderBy(n => n, StringComparer.Ordinal),
                Directory.GetFiles(Path.Combine(audio, "music"), "*.ogg").Select(f => Path.GetFileNameWithoutExtension(f)!).OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void Deliveries_ClimbWhileTheyFollow_AndMachinesAreSilent()
        {
            var ears = new Ears();
            var mine = new DeliveredEvent { Player = ears.World.LocalId };
            var notes = new List<int>();
            foreach (double pause in new[] { 0, 1.0, 1.0, 1.0, 1.0, 9.0 })
            {
                ears.Wait(pause);
                Assert.Equal(new[] { "deliver" }, ears.After(mine, mine)); // a stack in one press is one bell
                notes.Add(ears.Heard[0].Variant);
            }
            Assert.Equal(new[] { 1, 2, 3, 4, 4, 1 }, notes);

            ears.Wait(5);
            Assert.Empty(ears.After(new DeliveredEvent { Machine = DeliveryMachine.Belt }));
            Assert.Equal(new[] { "deliver" }, ears.After(new DeliveredEvent()));
            Assert.True(ears.Heard[0].Placed);
        }

        [Fact]
        public void OneAlarmAtATime_ThePostOfficeFirst()
        {
            var ears = new Ears();
            var windup = new EnemyWindupEvent { Kind = EnemyWindupKind.Heavy, StrikeTick = (uint)ears.World.ServerTick + 12 };
            var hit = new PostOfficeDamagedEvent();
            Assert.Equal(new[] { "po_damaged", "slam" }, ears.After(hit, windup, hit));
            Assert.True(ears.Heard[1].Delay > 0);
            ears.Wait(5);
            Assert.Equal(new[] { "windup", "slam", "po_damaged" }, ears.After(windup, hit));
        }

        [Fact]
        public void TheRaidBell_StartsWithItsDrums()
        {
            var ears = new Ears();
            ears.Sounds.RaidBegins(0.03);
            var bell = Assert.Single(ears.Heard);
            Assert.Equal(("raid_bell", 0.0), (bell.Name, bell.Delay));
            Assert.Equal(MusicDirector.Lookahead - 0.03, bell.From, 6);
        }

        [Fact]
        public void Health_IsHeard_AsItFallsAndMends()
        {
            var ears = new Ears();
            float max = ears.World.LocalMaxHp;
            string[] At(float share, double wait = 0.02)
            {
                ears.Heard.Clear();
                ears.Now(nameof(ClientWorld.LocalHp), max * share);
                ears.Wait(wait);
                return ears.Heard.Select(c => c.Name).ToArray();
            }
            Assert.Equal(new[] { "hurt" }, At(0.8f));
            Assert.Empty(At(0.81f)); // mending by itself
            Assert.Equal(new[] { "hurt", "heart" }, At(0.2f, 1));
            Assert.Empty(At(0.2f, 0.3));
            Assert.Equal(new[] { "heart" }, At(0.2f, 1.5));
            Assert.Equal(new[] { "heal" }, At(0.7f, 2));
            Assert.Empty(At(0f, 2)); // dying has its own sound
        }

        [Fact]
        public void TheRunsLoss_IsHeardOnce_AndRefusalsOnlyForWhatWasAsked()
        {
            var ears = new Ears();
            var missed = new ShiftSummaryEvent { Summary = new ShiftSummary() };
            var results = new PhaseChangedEvent { Phase = RunPhase.Results, Outcome = RunOutcome.QuotaMissed };
            Assert.Equal(new[] { "run_over" }, ears.After(missed, results));

            ears.Heard.Clear();
            ears.Sounds.Answered(new SimRequest { Kind = RequestKind.Buy }, OpResult.Ok);
            ears.Sounds.Answered(new SimRequest { Kind = RequestKind.BeltResync }, OpResult.NotAllowed);
            Assert.Empty(ears.Heard);
            ears.Sounds.Answered(new SimRequest { Kind = RequestKind.Buy }, OpResult.NotAllowed);
            Assert.Equal("refused", Assert.Single(ears.Heard).Name);
        }

        /// <summary>
        /// Everything the game can sound, once: what makes it, and that it does. A new sound needs a line here, or the
        /// last assertion fails; so does one that nothing plays any more.
        /// </summary>
        [Fact]
        public void EveryEvent_MakesItsSound_AndEverySoundHasItsEvent()
        {
            var ears = new Ears();
            var world = ears.World;
            var content = world.Content;
            EntityId me = world.LocalId, other = new EntityId(EntityClass.Player, 99);
            var made = new HashSet<string>();
            void Hear(string what, string[] expected, Action act)
            {
                ears.Wait(10); // past every gap and alarm
                ears.Heard.Clear();
                act();
                string[] heard = ears.Heard.Select(c => c.Name).ToArray();
                Assert.True(expected.SequenceEqual(heard), $"{what}: expected [{string.Join(", ", expected)}], heard [{string.Join(", ", heard)}]");
                made.UnionWith(heard);
            }
            void On(SimEvent ev, params string[] expected) => Hear(ev.GetType().Name, expected, () => ears.Sounds.Heard(world, ev));
            void Mode(RunMode mode)
            {
                var g = world.Global;
                g.Mode = mode;
                ears.Now(nameof(ClientWorld.Global), g);
            }

            // The mail and the run.
            On(new MailSpawnedEvent(), "mail_in");
            On(new DeliveredEvent { Player = me }, "deliver");
            On(new MisdeliveredEvent { Player = me }, "misdeliver");
            On(new PerkPickedEvent { Player = me }, "perk");
            On(new PerkDroppedEvent(), "glow");
            On(new ShiftSummaryEvent { Summary = new ShiftSummary { QuotaMet = true } }, "quota_met");
            On(new ShiftSummaryEvent { Summary = new ShiftSummary() }, "run_over");
            On(new PhaseChangedEvent { Phase = RunPhase.Prep });
            On(new PhaseChangedEvent { Phase = RunPhase.Results, Outcome = RunOutcome.Victory });
            On(new PhaseChangedEvent { Phase = RunPhase.Results, Outcome = RunOutcome.QuotaMissed }, "run_over");
            Mode(RunMode.Ffa);
            On(new PhaseChangedEvent { Phase = RunPhase.Results }, "quota_met");
            Mode(default);

            // The raid.
            On(new RaidChangedEvent { Raid = RaidState.Warning }, "warn");
            On(new RaidChangedEvent { Raid = RaidState.Active });
            On(new MegaSightedEvent(), "warn");
            On(new CursedRaidEvent(), "warn");
            On(new PostOfficeDamagedEvent(), "po_damaged");
            On(new BossEvent { Stage = BossStage.Arrived }, "windup");
            On(new BossEvent { Stage = BossStage.CalledHelp }, "raid_horn");
            On(new BossEvent { Stage = BossStage.Raging }, "slam");
            On(new BossEvent { Stage = BossStage.Felled }, "quota_met");
            On(new EnemyWindupEvent { Kind = EnemyWindupKind.Heavy }, "windup", "slam");
            On(new EnemyWindupEvent { Kind = EnemyWindupKind.Melee }, "swing");
            On(new EnemyShotEvent { Kind = EnemyShotKind.Arrow }, "arrow");
            On(new EnemyShotEvent { Kind = EnemyShotKind.Blast }, "blast");
            On(new BlastEvent(), "blast");
            On(new TurretFiredEvent(), "turret");
            On(new EnemyDiedEvent(), "fall");

            // The carrier's own blows and shots.
            On(new AttackEvent { Player = me, Weapon = Weapon.Hammer }, "swing");
            On(new AttackEvent { Player = me, Weapon = Weapon.Hammer, Hits = 1 }, "hammer");
            On(new AttackEvent { Player = me, Weapon = Weapon.Cannon }, "cannon");
            foreach (var (kind, sound) in new[] { (WeaponKind.Melee, "swing"), (WeaponKind.Hitscan, "shot"), (WeaponKind.Spread, "cannon") })
            {
                ushort item = (ushort)content.Items.First(i => i.Weapon?.Kind == kind).Index;
                On(new WeaponFiredEvent { Player = me, Item = item }, sound);
                On(new WeaponFiredEvent { Player = me, Item = item, Hits = 1 }, sound, "hit");
            }
            On(new SlingshotFiredEvent { Player = me, Hit = SlingHit.Ground }, "shot");
            On(new SlingshotFiredEvent { Player = me, Hit = SlingHit.Air }, "shot", "hit");
            On(new BoomerangEvent { Owner = me, Stage = BoomerangStage.Thrown }, "throw");
            On(new BoomerangEvent { Owner = me, Stage = BoomerangStage.Return });
            On(new BoomerangEvent { Owner = me, Stage = BoomerangStage.Hit }, "hit");
            On(new PlayerDiedEvent { Player = me }, "down");
            On(new PlayerRespawnedEvent { Player = me }, "up");
            On(new PlayerRespawnedEvent { Player = other });

            // Gathering, building, the shop.
            On(new LootTakenEvent { Player = me, Coins = 5 }, "coin");
            On(new LootTakenEvent { Player = me }, "pocket");
            On(new LootTakenEvent { Player = other, Coins = 5 });
            foreach (string verb in new[] { "chop", "mine", "dig", "pick" })
            {
                // Not every map has every kind of node; its table row is what is read.
                var defs = (NodeDef?[])typeof(NodeField).GetField("_defs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(world.Nodes)!;
                int node = Array.FindIndex(defs, d => d != null);
                defs[node] = content.Nodes.First(n => n.Verb == verb);
                On(new NodeHarvestedEvent { Player = me, Node = (ushort)node }, verb);
            }
            On(new ConstructPlacedEvent { Player = me }, "build");
            On(new ConstructPlacedEvent());
            On(new ConstructRemovedEvent { Player = me }, "remove");
            On(new ConstructRemovedEvent { Destroyed = true }, "break");
            On(new ConstructRemovedEvent());
            On(new ConstructDamagedEvent(), "crack");
            var me2 = world.Local;
            int tx = (int)(me2.X / SimConstants.TileSize), tz = (int)(me2.Z / SimConstants.TileSize);
            world.Constructs.Add(content.Building("belt_mk1"), tx, tz, 0, 10, 0);
            On(new ConstructDamagedEvent { X = (ushort)tx, Y = (ushort)tz }, "repair"); // no blow on it was told of: it mends
            On(new RepairedEvent { Player = me }, "build");
            On(new ShopBoughtEvent { Player = me }, "till");
            On(new ShopSoldEvent { Player = me }, "till");
            On(new VehicleMountedEvent { Player = me }, "mount");
            On(new PingEvent(), "ping");
            Hear("a refused request", new[] { "refused" }, () => ears.Sounds.Answered(new SimRequest { Kind = RequestKind.Deliver }, OpResult.NotAllowed));

            // What is seen from frame to frame.
            void Frame(string what, string[] expected, Action change, double seconds = 0.02) => Hear(what, expected, () => { change(); ears.Wait(seconds); });
            void Mail(string kind, int w, int h)
            {
                var hands = world.Prediction.View(world.InventoryId)!;
                var at = (from y in Enumerable.Range(0, hands.Rows) from x in Enumerable.Range(0, hands.Cols) where hands.CanPlace(x, y, w, h) select (x, y)).First();
                hands.Add(new GridEntry { EntryId = 900000, X = at.x, Y = at.y, W = w, H = h, Stack = ItemStack.OfMail(new MailItem { Id = 900000, Kind = content.MailKind(kind).Index }) });
            }
            Frame("a letter in hand", new[] { "letter" }, () => Mail("letter", 1, 1));
            world.Prediction.View(world.InventoryId)!.Remove(900000);
            ears.Wait(1);
            Frame("a parcel in hand", new[] { "parcel" }, () => Mail("large", 1, 2));
            Frame("a stride", new[] { "step" }, () => { world.Local.Grounded = true; world.Local.X += 1.5f; ears.Wait(0.3); world.Local.X += 1.5f; });
            Frame("a blow", new[] { "hurt" }, () => ears.Now(nameof(ClientWorld.LocalHp), world.LocalMaxHp * 0.6f));
            Frame("a bandage", new[] { "heal" }, () => ears.Now(nameof(ClientWorld.LocalHp), world.LocalMaxHp));
            Frame("low health", new[] { "hurt", "heart" }, () => ears.Now(nameof(ClientWorld.LocalHp), world.LocalMaxHp * 0.1f));
            ears.Now(nameof(ClientWorld.LocalHp), world.LocalMaxHp);
            Frame("the last seconds", new[] { "clock" }, () =>
            {
                var g = world.Global;
                (g.Phase, g.PhaseEndTick) = (RunPhase.Delivery, (uint)(world.ServerTick + 7 * SimConstants.TickRate));
                ears.Now(nameof(ClientWorld.Global), g);
            });

            // What GameAudio asks for by name; the play test (src/App/AudioCheckDriver.cs) hears it ask.
            Hear("a button", new[] { "ui" }, () => ears.Sounds.Interface("ui"));
            Hear("a page", new[] { "page" }, () => ears.Sounds.Interface("page"));
            Hear("the war drums", new[] { "raid_bell" }, () => ears.Sounds.RaidBegins(0.1));

            Assert.Equal(Array.Empty<string>(), SoundTable.All.Keys.Except(made));
        }

        [Fact]
        public void RidesAndBelts_HaveTheirLoops()
        {
            var ears = new Ears();
            var world = ears.World;
            var content = world.Content;
            var made = new HashSet<string>();
            foreach (var (id, loop, standing) in new[] { ("bike", "bike_loop", null), ("mail_truck", "engine_loop", "engine_loop"), ("rowboat", "row_loop", null), ("motorboat", "engine_loop", "engine_loop") })
            {
                var def = content.Vehicles.First(v => v.Id == id);
                world.Vehicles.Clear();
                world.Vehicles[new EntityId(7)] = new ClientVehicle { Id = new EntityId(7), Def = def, Rider = world.LocalId };
                world.Local.Ride = (byte)(def.Index + 1);
                world.Local.RideSpeed = 0;
                ears.Wait(1);
                Assert.Equal(standing, ears.Sounds.RideLoop);
                world.Local.RideSpeed = def.OnWater ? def.WaterSpeed : def.RoadSpeed;
                ears.Wait(1);
                Assert.Equal((loop, 1f), (ears.Sounds.RideLoop, ears.Sounds.RideEffort));
                made.Add(loop);
            }
            world.Local.Ride = 0;
            ears.Wait(1);
            Assert.Null(ears.Sounds.RideLoop);

            Assert.Null(ears.Sounds.Belt);
            var belt = world.Constructs.Add(content.Building("belt_mk1"), (int)(world.Local.X / SimConstants.TileSize) + 1, (int)(world.Local.Z / SimConstants.TileSize), 0, 10, 0);
            ears.Wait(1);
            Assert.Equal((belt.CentreX, belt.CentreZ), ears.Sounds.Belt);
            made.Add("belt_loop");
            Assert.Equal(SoundTable.Loops.OrderBy(n => n), made.OrderBy(n => n));
        }

        [Fact]
        public void Music_FollowsTheWorld()
        {
            var ears = new Ears();
            var world = ears.World;
            MusicInput Now(RunPhase phase, RaidState raid = RaidState.None, uint endsIn = 600, BossStage? boss = null)
            {
                var g = world.Global;
                (g.Phase, g.Raid, g.Shift) = (phase, raid, 10);
                g.PhaseEndTick = (uint)world.ServerTick + endsIn;
                g.Boss = boss != null ? (ushort)1 : (ushort)0;
                ears.Now(nameof(ClientWorld.Global), g);
                ears.Now(nameof(ClientWorld.BossNews), boss is { } stage ? new BossEvent { Stage = stage, Shift = 10 } : null);
                return MusicInput.From(world);
            }
            Assert.Equal(MusicTrack.None, Now(RunPhase.Lobby).Want);
            var prep = Now(RunPhase.Prep);
            Assert.Equal((MusicTrack.Prep, MusicTrack.Delivery), (prep.Want, prep.Next));
            Assert.InRange(prep.NextIn, 600.0 / SimConstants.TickRate - 1, 600.0 / SimConstants.TickRate + 1);
            Assert.Equal(MusicTrack.Delivery, Now(RunPhase.Delivery).Want);
            Assert.Equal(MusicTrack.Raid, Now(RunPhase.Delivery, RaidState.Warning).Next);
            Assert.Equal(MusicTrack.Raid, Now(RunPhase.Delivery, RaidState.Active).Want);
            Assert.Equal((MusicTrack.Boss, BossPart.Rages), (Now(RunPhase.Delivery, RaidState.Active, boss: BossStage.Raging).Want, Now(RunPhase.Delivery, RaidState.Active, boss: BossStage.Raging).Part));
            ears.Now(nameof(ClientWorld.LastSummary), new ShiftSummary { QuotaMet = true });
            Assert.Equal(MusicTrack.Payday, Now(RunPhase.Payday).Want);
            ears.Now(nameof(ClientWorld.LastSummary), new ShiftSummary());
            Assert.Equal(MusicTrack.None, Now(RunPhase.Payday).Want);
        }
    }
}
