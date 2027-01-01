using System;
using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client.Audio;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>Doc 13 §4: the right song, on the beat, through the right lead-in.</summary>
    public class MusicDirectorTests
    {
        private const double Frame = 1 / 60.0;

        /// <summary>A stand-in for the audio engine: one playhead that moves with time, and what it was told to play.</summary>
        private sealed class Player
        {
            public readonly MusicDirector Music = new MusicDirector();
            public readonly List<(double At, MusicCue Cue)> Played = new List<(double, MusicCue)>();
            public double Now, Position;
            public MusicInput Input;

            public void Run(double seconds, double frame = Frame)
            {
                for (double t = 0; t < seconds; t += frame)
                {
                    Now += frame;
                    Position += frame;
                    if (Input.Next != MusicTrack.None) Input.NextIn = Math.Max(0, Input.NextIn - frame);
                    if (Music.Update(Input, Position) is not { } cue) continue;
                    // A change falls on a bar line of the song that ends (a lead-in ends on its last beat).
                    if (Played.Count > 0 && Played[^1].Cue.Track != MusicTrack.None && cue.Track != MusicTrack.None)
                    {
                        var was = MusicDirector.Tracks[Played[^1].Cue.Track];
                        double line = Position + cue.FadeAt;
                        double off = was.IsLeadIn ? line - was.Length : Math.IEEERemainder(line, was.Bar);
                        Assert.InRange(Math.Abs(off), 0, was.IsLeadIn && frame > MusicDirector.Lookahead ? frame : 0.002);
                        Assert.InRange(cue.FadeAt, 0, MusicDirector.Lookahead + 0.001);
                    }
                    Assert.True(cue.Track == MusicTrack.None || cue.From >= -MusicDirector.Lookahead - 0.001, $"{cue} starts before its file does");
                    Played.Add((Now, cue));
                    Position = cue.From;
                }
            }

            public void Want(MusicTrack want, MusicTrack next = MusicTrack.None, double nextIn = 0, BossPart part = BossPart.None) =>
                Input = new MusicInput { Want = want, Next = next, NextIn = nextIn, Part = part };

            public MusicTrack[] Tracks => Played.Select(p => p.Cue.Track).ToArray();
        }

        [Fact]
        public void APhaseTheClockBrings_IsLedInto_AndLandsWithIt()
        {
            foreach (double prep in new[] { 60.0, 61.3, 90.0 })
            {
                var p = new Player();
                p.Want(MusicTrack.Prep, MusicTrack.Delivery, prep);
                p.Run(prep);
                p.Want(MusicTrack.Delivery);
                p.Run(20);
                Assert.Equal(new[] { MusicTrack.Prep, MusicTrack.LeadIn, MusicTrack.Delivery }, p.Tracks);
                double landed = p.Played[2].At + p.Played[2].Cue.FadeAt;
                Assert.InRange(landed - prep, -1.2, 1.2); // half a bar of Prep, about
                Assert.Equal(0, p.Played[1].Cue.From + p.Played[1].Cue.FadeAt, 3); // the whole lead-in
            }
        }

        [Fact]
        public void EveryoneReady_TakesTheShortLeadIn()
        {
            var p = new Player();
            p.Want(MusicTrack.Prep, MusicTrack.Delivery, 60);
            p.Run(20);
            p.Want(MusicTrack.Delivery);
            p.Run(10);
            Assert.Equal(new[] { MusicTrack.Prep, MusicTrack.LeadIn, MusicTrack.Delivery }, p.Tracks);
            Assert.Equal(3.9129, p.Played[1].Cue.From + p.Played[1].Cue.FadeAt, 3);
            Assert.InRange(p.Played[2].At, 20, 20 + 2.2 + 3.4);
        }

        [Fact]
        public void ARaid_ComesOnItsDrums_AndTheBossTakesOver()
        {
            var p = new Player();
            p.Want(MusicTrack.Delivery);
            p.Run(100);
            p.Want(MusicTrack.Delivery, MusicTrack.Raid, 15);
            p.Run(15);
            Assert.Equal(new[] { MusicTrack.Delivery, MusicTrack.WarDrums }, p.Tracks.Take(2));
            p.Want(MusicTrack.Raid);
            p.Run(10);
            Assert.Equal(MusicTrack.Raid, p.Music.Playing);
            double section = 148.5714 / 13;
            foreach (var (part, first, last) in new[] { (BossPart.Arrives, 0, 4), (BossPart.CallsHelp, 4, 8), (BossPart.Rages, 8, 13) })
            {
                p.Played.Clear();
                p.Played.Add((p.Now, new MusicCue(p.Music.Playing, 0, 0)));
                p.Want(MusicTrack.Boss, part: part);
                p.Run(1.6);
                var cue = p.Played.Last().Cue;
                Assert.Equal(MusicTrack.Boss, cue.Track);
                Assert.Equal(first * section, cue.From + cue.FadeAt, 3);
                p.Run((last - first) * section); // round again, without leaving its part
                Assert.InRange(p.Position, first * section - 0.1, last * section);
            }
            p.Want(MusicTrack.Raid);
            p.Run(1.6);
            Assert.Equal(MusicTrack.Raid, p.Music.Playing);
            p.Want(MusicTrack.Payday);
            p.Run(5);
            Assert.Equal(new[] { MusicTrack.Raid, MusicTrack.Relief, MusicTrack.Payday }, p.Tracks.TakeLast(3));
        }

        [Fact]
        public void ASong_GoesOnFromAnotherSection_NextTime()
        {
            var p = new Player();
            p.Want(MusicTrack.Delivery);
            p.Run(40); // into its fourth section
            p.Want(MusicTrack.Raid);
            p.Run(10);
            p.Want(MusicTrack.Delivery);
            p.Run(3);
            var back = p.Played.Last().Cue;
            Assert.Equal(MusicTrack.Delivery, back.Track);
            var def = MusicDirector.Tracks[MusicTrack.Delivery];
            Assert.Equal(4 * def.SectionLength, back.From + back.FadeAt, 3);
        }

        [Fact]
        public void EverySong_Loops_AndSilenceStopsIt()
        {
            foreach (var (track, def) in MusicDirector.Tracks)
            {
                if (def.IsLeadIn) continue;
                var p = new Player();
                p.Want(track, part: BossPart.Arrives);
                p.Run(def.Length * 2 + 5);
                Assert.All(p.Tracks, t => Assert.Equal(track, t));
                Assert.True(p.Played.Count >= 3);
                p.Want(MusicTrack.None);
                p.Run(1);
                Assert.Equal(MusicTrack.None, p.Tracks.Last());
                int count = p.Played.Count;
                p.Run(1);
                Assert.Equal(count, p.Played.Count);
            }
        }

        [Fact]
        public void AStoppedClock_BringsNothing_AndSlowFramesKeepTheOrder()
        {
            var p = new Player();
            p.Want(MusicTrack.Prep, MusicTrack.Delivery, 5);
            p.Input.Stopped = true;
            p.Run(10);
            Assert.Equal(new[] { MusicTrack.Prep }, p.Tracks);

            p = new Player();
            p.Want(MusicTrack.Prep, MusicTrack.Delivery, 60);
            p.Run(60, frame: 0.09);
            p.Want(MusicTrack.Delivery);
            p.Run(10, frame: 0.09);
            Assert.Equal(new[] { MusicTrack.Prep, MusicTrack.LeadIn, MusicTrack.Delivery }, p.Tracks);
        }
    }
}
