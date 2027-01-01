using System;
using System.Collections.Generic;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Run;

namespace PerformativeMail.Client.Audio
{
    /// <summary>The songs (doc 13 §4), then the short lead-ins that join them.</summary>
    public enum MusicTrack : byte { None, Prep, Delivery, Raid, Boss, Payday, LeadIn, WarDrums, Relief, WindDown }

    /// <summary>The boss fight's three parts; each loops its own sections until the boss's next news.</summary>
    public enum BossPart : byte { None, Arrives, CallsHelp, Rages }

    /// <summary>One file of <c>assets/audio/music</c>: its length and grid, in seconds, as <c>tools/audio/render.py</c> prints them.</summary>
    public sealed class MusicTrackDef
    {
        public string File { get; init; } = "";
        public double Length { get; init; }
        /// <summary>One bar: songs change only on a bar line.</summary>
        public double Bar { get; init; }
        /// <summary>Equal parts of the song; 0 for a lead-in.</summary>
        public int Sections { get; init; }
        /// <summary>The sections that open on the chord the lead-in before them leans to.</summary>
        public int[] Openings { get; init; } = Array.Empty<int>();
        public bool IsLeadIn => Sections == 0;
        public double SectionLength => Length / Sections;
    }

    /// <summary>What the music has to follow, read from the world each frame.</summary>
    public struct MusicInput
    {
        public MusicTrack Want;
        public BossPart Part;
        /// <summary>The song the clock is about to bring, and in how many seconds; None when nothing is due.</summary>
        public MusicTrack Next;
        public double NextIn;
        /// <summary>The clock stands still: nothing is due, however little is left on it.</summary>
        public bool Stopped;

        public static MusicInput From(ClientWorld world)
        {
            var input = new MusicInput();
            var g = world.Global;
            bool ffa = RunModes.IsFfa(g.Mode);
            input.Stopped = world.Paused || world.ClockStopped;
            switch (g.Phase)
            {
                case RunPhase.Prep when !ffa:
                    input.Want = MusicTrack.Prep;
                    if (world.PhaseHasClock) (input.Next, input.NextIn) = (MusicTrack.Delivery, world.PhaseSecondsLeft);
                    break;
                case RunPhase.Delivery when ffa:
                    input.Want = MusicTrack.Raid;
                    break;
                case RunPhase.Delivery:
                    if (world.Raid == RaidState.Active || world.Raid == RaidState.Fleeing)
                    {
                        input.Part = PartOf(world);
                        input.Want = input.Part == BossPart.None ? MusicTrack.Raid : MusicTrack.Boss;
                    }
                    else
                    {
                        input.Want = MusicTrack.Delivery;
                        if (world.Raid == RaidState.Warning) (input.Next, input.NextIn) = (MusicTrack.Raid, world.RaidSecondsLeft);
                    }
                    break;
                case RunPhase.Payday when world.LastSummary is not { QuotaMet: false } || world.QuotaWaived:
                    input.Want = MusicTrack.Payday;
                    // An exit vote can end the run: the wind-down waits for its outcome.
                    if (world.PhaseHasClock && !world.ExitVoteOpen && !HudText.IsLastShift(world, g.Shift))
                        (input.Next, input.NextIn) = (MusicTrack.Prep, world.PhaseSecondsLeft);
                    break;
                case RunPhase.Results when g.Outcome == RunOutcome.Victory:
                    input.Want = MusicTrack.Payday;
                    break;
            }
            return input;
        }

        private static BossPart PartOf(ClientWorld world)
        {
            if (world.Global.Boss == 0 || world.BossNews is not { } news || news.Shift != world.Global.Shift) return BossPart.None;
            return news.Stage switch
            {
                BossStage.Arrived => BossPart.Arrives,
                BossStage.CalledHelp => BossPart.CallsHelp,
                BossStage.Raging => BossPart.Rages,
                _ => BossPart.None,
            };
        }
    }

    /// <summary>
    /// Start <see cref="Track"/> now, <see cref="From"/> seconds into it (may be just below 0: every file opens
    /// a little before its first beat), and bring it up <see cref="FadeAt"/> seconds from now, on the beat, as the
    /// one before goes down. <see cref="MusicTrack.None"/>: fade out.
    /// </summary>
    public readonly record struct MusicCue(MusicTrack Track, double From, double FadeAt);

    /// <summary>
    /// Doc 13 §4: which song plays, and when it changes. Knows no audio engine: it is told how far into the
    /// playing file the player is and answers with the next file to start, aligned to the beat, a moment early.
    /// Loops and the boss's parts work the same way: a song that reaches the end of its part is started again
    /// from the part's beginning over its own tail.
    /// </summary>
    public sealed class MusicDirector
    {
        /// <summary>How long before a beat the next file is started; the files hold this much before their first beat.</summary>
        public const double Lookahead = 0.1;
        /// <summary>A song the clock was about to bring may land this long before its phase does.</summary>
        private const double LandedEarly = 3.0;
        /// <summary>The lead-in's second half: for a team that is ready before the clock runs out.</summary>
        private const double LeadInHalf = 3.9129;

        public static readonly IReadOnlyDictionary<MusicTrack, MusicTrackDef> Tracks = new Dictionary<MusicTrack, MusicTrackDef>
        {
            [MusicTrack.Prep] = new() { File = "prep", Length = 102.8571, Bar = 240 / 112.0, Sections = 6, Openings = new[] { 0, 2, 4, 5 } },
            [MusicTrack.Delivery] = new() { File = "delivery", Length = 246.1538, Bar = 240 / 156.0, Sections = 20, Openings = new[] { 0, 2, 4, 7, 10, 11, 12, 17, 18, 19 } },
            [MusicTrack.Raid] = new() { File = "raid", Length = 102.8571, Bar = 240 / 168.0, Sections = 9, Openings = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 } },
            [MusicTrack.Boss] = new() { File = "boss", Length = 148.5714, Bar = 240 / 168.0, Sections = 13, Openings = new[] { 0, 4, 8 } },
            [MusicTrack.Payday] = new() { File = "payday", Length = 55.6522, Bar = 240 / 138.0, Sections = 4, Openings = new[] { 0, 2, 3 } },
            [MusicTrack.LeadIn] = new() { File = "leadin", Length = 7.2296 },
            [MusicTrack.WarDrums] = new() { File = "wardrums", Length = 2.9643 },
            [MusicTrack.Relief] = new() { File = "relief", Length = 3.1474 },
            [MusicTrack.WindDown] = new() { File = "winddown", Length = 3.8539 },
        };

        public MusicTrack Playing { get; private set; }
        public BossPart Part { get; private set; }
        /// <summary>While a lead-in plays: the song it leads to, and where in it.</summary>
        private MusicTrack _then;
        private double _thenFrom;
        /// <summary>The section each song goes on from next time, so shifts do not all open alike.</summary>
        private readonly Dictionary<MusicTrack, int> _resume = new Dictionary<MusicTrack, int>();

        /// <summary>The player lost its place (a long hitch): the next update starts afresh.</summary>
        public void Reset()
        {
            Playing = MusicTrack.None;
            Part = BossPart.None;
        }

        /// <param name="position">Seconds into the playing file, from its first beat.</param>
        public MusicCue? Update(in MusicInput input, double position)
        {
            if (Playing == MusicTrack.None)
            {
                if (input.Want == MusicTrack.None) return null;
                Part = input.Part;
                return Start(input.Want, OpeningOf(input.Want, input.Part), 0);
            }
            if (input.Want == MusicTrack.None)
            {
                Remember(position);
                Reset();
                return new MusicCue(MusicTrack.None, 0, 0);
            }

            var now = Tracks[Playing];
            if (now.IsLeadIn)
            {
                double left = now.Length - position;
                return left > Lookahead ? null : Start(_then, _thenFrom, left);
            }

            double toBar = ToNextBar(position, now.Bar);
            if (toBar <= Lookahead)
            {
                bool landed = input.Next == Playing && input.NextIn <= LandedEarly;
                if (!landed && (input.Want != Playing || input.Part != Part)) return Change(input.Want, input.Part, position, toBar, late: true);
                if (!input.Stopped && input.Next != MusicTrack.None && input.Next != Playing
                    && LeadInFor(Playing, input.Next) is var lead && lead != MusicTrack.None
                    && input.NextIn - toBar <= Tracks[lead].Length + now.Bar / 2)
                    return Change(input.Next, BossPart.None, position, toBar, late: false);
            }

            var (start, end) = Region(Playing, Part);
            double toEnd = end - position;
            return toEnd > Lookahead ? null : Start(Playing, start, toEnd);
        }

        private MusicCue Change(MusicTrack to, BossPart part, double position, double wait, bool late)
        {
            var lead = LeadInFor(Playing, to);
            Remember(position);
            Part = part;
            double from = OpeningOf(to, part);
            if (lead == MusicTrack.None) return Start(to, from, wait);
            _then = to;
            _thenFrom = from;
            return Start(lead, lead == MusicTrack.LeadIn && late ? LeadInHalf : 0, wait);
        }

        private MusicCue Start(MusicTrack track, double from, double wait)
        {
            Playing = track;
            return new MusicCue(track, from - wait, Math.Max(0, wait));
        }

        private void Remember(double position)
        {
            var def = Tracks[Playing];
            if (def.IsLeadIn || Playing == MusicTrack.Boss) return;
            _resume[Playing] = ((int)Math.Floor((position + Lookahead) / def.SectionLength) + 1) % def.Sections;
        }

        private double OpeningOf(MusicTrack track, BossPart part)
        {
            if (track == MusicTrack.Boss) return Region(track, part).Start;
            var def = Tracks[track];
            int from = _resume.GetValueOrDefault(track);
            foreach (int section in def.Openings) if (section >= from) return section * def.SectionLength;
            return def.Openings[0] * def.SectionLength;
        }

        private static (double Start, double End) Region(MusicTrack track, BossPart part)
        {
            var def = Tracks[track];
            if (track != MusicTrack.Boss) return (0, def.Length);
            var (first, last) = part switch { BossPart.CallsHelp => (4, 8), BossPart.Rages => (8, 13), _ => (0, 4) };
            return (first * def.SectionLength, last * def.SectionLength);
        }

        private static MusicTrack LeadInFor(MusicTrack from, MusicTrack to) => (from, to) switch
        {
            (MusicTrack.Prep, MusicTrack.Delivery) => MusicTrack.LeadIn,
            (MusicTrack.Prep or MusicTrack.Delivery or MusicTrack.Payday, MusicTrack.Raid) => MusicTrack.WarDrums,
            (MusicTrack.Raid or MusicTrack.Boss or MusicTrack.Delivery, MusicTrack.Payday) => MusicTrack.Relief,
            (MusicTrack.Payday, MusicTrack.Prep) => MusicTrack.WindDown,
            _ => MusicTrack.None,
        };

        /// <summary>Seconds to the next bar line; 0 on one (within a millisecond).</summary>
        private static double ToNextBar(double position, double bar) => Math.Max(0, Math.Ceiling((position - 0.001) / bar) * bar - position);
    }
}
