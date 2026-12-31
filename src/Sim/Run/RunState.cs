using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Sim.Run
{
    /// <summary>
    /// Run phases (doc 01 §1). Generating is skipped while the map is a static file and the raid
    /// is a state of Delivery (<see cref="Combat.RaidState"/>). RunOver and Victory are the Results
    /// phase with a <see cref="RunOutcome"/>.
    /// </summary>
    public enum RunPhase : byte
    {
        Lobby = 0,
        Prep = 1,
        Delivery = 2,
        Payday = 3,
        Results = 4,
        /// <summary>
        /// Doc 01 §1: between the host's start and Prep the run is set up and every carrier's
        /// client makes sure it has the world built and drawn; Prep comes when all have.
        /// </summary>
        Generating = 5,
    }

    /// <summary>An exit shift's boss and what came of it (doc 01 §2.6).</summary>
    public enum ExitState : byte
    {
        /// <summary>No exit this shift, or its boss has not come yet.</summary>
        None = 0,
        /// <summary>The boss is on the field.</summary>
        Fight = 1,
        /// <summary>The boss fell: with the quota met, the team votes at Payday.</summary>
        Open = 2,
        /// <summary>The boss got away with the raid.</summary>
        Shut = 3,
    }

    /// <summary>A carrier's vote at an open exit.</summary>
    public enum ExitVote : byte
    {
        None = 0,
        Leave = 1,
        Stay = 2,
    }

    /// <summary>How a run ended (doc 01 §7). None while it is still going.</summary>
    public enum RunOutcome : byte
    {
        None = 0,
        Victory = 1,
        QuotaMissed = 2,
        /// <summary>Doc 01 §7 "Post Office HP reaches 0 — Run Over (immediate)".</summary>
        PostOfficeLost = 3,
    }

    /// <summary>The Payday summary of one shift (doc 01 §2.4).</summary>
    public sealed class ShiftSummary
    {
        public byte Shift;
        /// <summary>Delivery income of the shift with penalties subtracted; this is what the quota is checked against.</summary>
        public int Earned;
        public int Quota;
        public bool QuotaMet;
        /// <summary>Zero-misdelivery bonus paid to the wallet at Payday (doc 03 §4.2), 0 if none.</summary>
        public int Bonus;
        /// <summary>Correct deliveries per mail kind, indexed like ContentDb.MailKinds.</summary>
        public ushort[] DeliveriesByKind = Array.Empty<ushort>();
        public ushort Misdeliveries;
        public ushort LateDeliveries;
        /// <summary>Player with the most deliveries this shift; None if nobody delivered.</summary>
        public EntityId Mvp;
        public ushort MvpDeliveries;
        /// <summary>Doc 01 §2.4's other callouts: who dealt raiders the most damage and who built the most this shift; None if nobody did.</summary>
        public EntityId MvpDamage, MvpBuilt;
        public ushort MvpDamageDealt, MvpBuiltCount;
        /// <summary>Doc 01 §2.4: what the team built that broke this shift.</summary>
        public ushort ConstructsLost;
        /// <summary>
        /// Doc 09 §2.9 "misdeliveries with the offending addresses": the mailboxes the shift's wrong mail went into and
        /// how much went into each, most first, at most <see cref="MaxMisdeliveredAt"/>.
        /// </summary>
        public ushort[] MisdeliveredAt = Array.Empty<ushort>(), MisdeliveredCounts = Array.Empty<ushort>();
        public const int MaxMisdeliveredAt = 8;

        public int Deliveries
        {
            get
            {
                int n = 0;
                foreach (var k in DeliveriesByKind) n += k;
                return n;
            }
        }
    }

    public struct PlayerResult
    {
        public EntityId Player;
        public ushort Deliveries;
        public ushort Misdeliveries;
        public int Earned;
        /// <summary>Postal Rank XP awarded for this run (doc 01 §5.1).</summary>
        public int Xp;
        /// <summary>Doc 09 §2.11's run stats: raiders felled, damage dealt to them, things built.</summary>
        public ushort Kills, Built;
        public int Damage;
    }

    /// <summary>The Results payload (doc 01 §1 phase table, doc 08 §3.2).</summary>
    public sealed class RunResults
    {
        public RunOutcome Outcome;
        public byte ShiftsCompleted;
        /// <summary>The shift the run started on (above 1 with --shift=N or in the debug world) and the one it ended on.</summary>
        public byte FirstShift = 1, LastShift = 1;
        /// <summary>A missed quota did not end the run (--no-quota, the debug world).</summary>
        public bool QuotaWaived;
        /// <summary>Shift earnings plus shift bonuses over the whole run.</summary>
        public int TotalEarned;
        /// <summary>totalEarned × stamp multipliers (doc 01 §6); no stamps exist yet, so equal to TotalEarned.</summary>
        public int Score;
        public int Deliveries;
        public int Misdeliveries;
        /// <summary>What the team built that broke over the run.</summary>
        public int ConstructsLost;
        /// <summary>Free-for-All winner; <see cref="EntityId.None"/> on a draw or in co-op modes.</summary>
        public EntityId Winner;
        public readonly List<PlayerResult> Players = new List<PlayerResult>();
    }

    public sealed class RunState
    {
        public int Shift = 1;
        public RunPhase Phase = RunPhase.Lobby;
        public uint PhaseStartTick;
        /// <summary>Tick the phase ends on; 0 for a phase without a clock (Lobby, Results).</summary>
        public uint PhaseEndTick;
        public int Quota;
        /// <summary>Player count sampled at the start of Delivery (doc 06 §6).</summary>
        public int PlayerCount;
        /// <summary>Runs started on this server, including the current one.</summary>
        public int RunNumber;
        public int ShiftsCompleted;
        /// <summary>The shift this run started on.</summary>
        public int FirstShift = 1;
        public RunOutcome Outcome;
        /// <summary>The player who may start the run and leave Results; None while nobody is connected.</summary>
        public EntityId Host;
        /// <summary>Summary of the most recent Payday of this run.</summary>
        public ShiftSummary? LastSummary;
        /// <summary>Set while in Results.</summary>
        public RunResults? Results;
        /// <summary>The kind of run the host chose in the Lobby; kept from run to run until they choose again.</summary>
        public RunMode Mode;
        /// <summary>The UTC day of a Daily Seed (<see cref="RunModes.Day"/>); 0 otherwise.</summary>
        public ushort DailyDay;
        /// <summary>Free-for-All: true once the match clock expired in a tie and sudden death is live.</summary>
        public bool SuddenDeath;
        /// <summary>ML-50 part 1: when true, perk drops show only their rarity and let the picking carrier choose any eligible perk of that rarity.</summary>
        public bool PerkChoice;
        /// <summary>This shift's exit (doc 01 §2.6).</summary>
        public ExitState Exit;
    }

    public static class QuotaFormula
    {
        /// <summary>quota(shift, n) = round(baseQuota(shift) × n^playerScaleExponent) (doc 01 §3.1), deterministic integer ¢.</summary>
        public static int Quota(Balance balance, int shift, int players) => ShiftSchedule.Quota(balance, shift, players);

        /// <summary>
        /// Endless Postal Rank XP per player before stamp bonus (doc 01 §5.1, doc 11 §11, design choice 214).
        /// </summary>
        public static int Xp(Balance balance, int shiftsCompleted, int teamDeliveries, int players) =>
            ShiftSchedule.Xp(balance, shiftsCompleted, teamDeliveries, players);
    }
}
