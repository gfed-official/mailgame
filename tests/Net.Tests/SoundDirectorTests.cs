using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Client.Audio;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Run;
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
