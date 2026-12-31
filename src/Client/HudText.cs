using System;
using System.Collections.Generic;
using System.Globalization;
using PerformativeMail.Client.Meta;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Combat;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Net;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Client
{
    public enum PromptTone : byte { Neutral, Match, Mismatch }

    /// <summary>Every string the HUD shows, derived from replicated state (doc 09 §2.4). Godot-free so it is testable.</summary>
    public static class HudText
    {
        /// <summary>The sim's integer amounts shown as gold, one gold a unit: "1820 g"; negative balances as "-150 g"
        /// (Evan, 2026-11-25; design choice 124).</summary>
        /// <summary>Doc 05 §5: the line beside the HUD's marker for a construct under attack.</summary>
        /// <summary>The marker's short tag, read at a glance: "PO  42 m", "Stone Wall  8 m" (UI polish plan item 10).</summary>
        public static string MarkerTag(ConstructHit hit, float metres) =>
            $"{(hit.Def == null ? "PO" : hit.Name)}  {Math.Max(0, (int)MathF.Round(metres)).ToString(CultureInfo.InvariantCulture)} m";

        public static string UnderAttack(ConstructHit hit) => hit.Broke ? (hit.Def == null ? "Post Office fallen" : $"{hit.Name} broken") : $"{hit.Name} under attack";

        /// <summary>
        /// The HUD's Post Office tracker (doc 05 §5): "Post Office   2920 / 3000 HP" while it is hurt in a
        /// run, with "· under attack" for 3 s after a blow; empty while it is whole, between runs, or on the
        /// Free-for-All Results screen.
        /// </summary>
        public const string PostOfficeUnderAttack = "The Post Office is under attack!";
        public const string PostOfficeFallen = "The Post Office has fallen";

        public static string PostOfficeTracker(ClientWorld world)
        {
            var phase = world.Global.Phase;
            if (phase == RunPhase.Lobby || phase == RunPhase.Generating) return "";
            if (phase == RunPhase.Results && RunModes.IsFfa(world.Global.Mode)) return "";
            int hp = world.PostOfficeHp, max = world.PostOfficeMaxHp;
            if (hp >= max && phase != RunPhase.Results) return "";
            string line = $"Post Office   {hp.ToString(CultureInfo.InvariantCulture)} / {max.ToString(CultureInfo.InvariantCulture)} HP";
            // Down, it is under attack no more (the e5be644 playtest's N12: "0 / 3000 HP · under attack" on Results).
            if (hp <= 0) return line + "   ·   " + FallenTag;
            foreach (var h in world.ConstructHits)
                if (h.Def == null && world.ServerTick - h.Tick <= ClientWorld.UnderAttackSeconds * SimConstants.TickRate) return line + "   ·   " + UnderAttackTag;
            return line;
        }

        /// <summary>The end of the Post Office's tracker while it is struck.</summary>
        public const string UnderAttackTag = "under attack";
        /// <summary>The end of the Post Office's tracker once it is down.</summary>
        public const string FallenTag = "fallen";

        public static string Gold(int amount) => string.Format(CultureInfo.InvariantCulture, "{0} {1}", amount, GoldUnit);

        /// <summary>What follows a gold amount on screen.</summary>
        public const string GoldUnit = "g";

        /// <summary>mm:ss, rounded up so the clock reads 00:00 only when the phase is over.</summary>
        public static string Clock(double secondsLeft)
        {
            int s = (int)Math.Ceiling(Math.Max(0.0, secondsLeft));
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", s / 60, s % 60);
        }

        public static string PhaseName(RunPhase phase) => phase.ToString().ToUpperInvariant();

        /// <summary>The mode's fixed shift limit: 2 for Practice, 0 (<see cref="RunModes.Endless"/>) for endless Arcade.</summary>
        public static int ShiftCount(ClientWorld world) => RunModes.ShiftCount(world.Content, world.Global.Mode);

        /// <summary>Whether the current run mode is endless.</summary>
        public static bool IsEndless(ClientWorld world) => RunModes.IsEndless(world.Content, world.Global.Mode);

        /// <summary>Whether <paramref name="shift"/> is the last shift of the current mode.</summary>
        public static bool IsLastShift(ClientWorld world, int shift) => RunModes.IsLastShift(world.Content, world.Global.Mode, shift);

        /// <summary>
        /// "Shift 7   DELIVERY 03:12" (or "Shift 7 · best 9   DELIVERY 03:12" with a recorded best shift; Practice keeps
        /// "Shift 1 / 2"); the phases that wait for people have no shift and no clock.
        /// </summary>
        public static string ShiftAndPhase(ClientWorld world, int bestShift = 0)
        {
            var g = world.Global;
            switch (g.Phase)
            {
                case RunPhase.Lobby: return "LOBBY";
                case RunPhase.Generating: return "GENERATING";
                case RunPhase.Results:
                    if (RunModes.IsFfa(g.Mode)) return "RESULTS   MATCH OVER";
                    return g.Outcome == RunOutcome.Victory && g.Mode == RunMode.Practice ? "RESULTS   PRACTICE DONE"
                        : g.Outcome == RunOutcome.Victory ? "RESULTS   MADE IT OUT" : "RESULTS   RUN OVER";
            }
            string clock = world.PhaseHasClock ? " " + Clock(world.PhaseSecondsLeft) : "";
            if (world.ClockStopped) clock += " " + ClockStoppedTag;
            if (RunModes.IsFfa(g.Mode))
            {
                if (g.Phase == RunPhase.Prep) return $"FREE-FOR-ALL   COUNTDOWN{clock}";
                string state = g.SuddenDeath ? "SUDDEN DEATH" : "MATCH";
                string score = $"{world.LocalFfaKills.ToString(CultureInfo.InvariantCulture)} / {RunModes.FfaKillLimit(world.Content).ToString(CultureInfo.InvariantCulture)} kills";
                return $"FREE-FOR-ALL   {state}{clock}{Dot}{score}";
            }
            int count = ShiftCount(world);
            string shift = count > 0
                ? $"Shift {g.Shift} / {count}"
                : bestShift > 0 ? $"Shift {g.Shift} · best {bestShift}" : $"Shift {g.Shift}";
            return $"{shift}   {PhaseName(g.Phase)}{clock}";
        }

        /// <summary>After the time of a shift whose clock a playtest flag has stopped (nit 10).</summary>
        public const string ClockStoppedTag = "(stopped)";
        /// <summary>In the Payday hint of a missed quota that a playtest flag keeps from ending the run (nit 13).</summary>
        public const string QuotaWaivedTag = "playtest: the run goes on";

        public const string GoKey = "[G]";
        /// <summary>Keys that close a host-dismissable Payday or Results summary card.</summary>
        public const string SummaryCloseKeys = "[Esc/Enter/Space/G]";
        public const string PaydayContinueButton = "Continue";
        public const string PaydayShopButton = "Shop [C]";
        public const string ResultsBackToLobbyButton = "Back to lobby";
        public const string ResultsPlayAgainButton = "Play again (same seed)";
        public const string ResultsPracticeAgainButton = "Practise again";
        public const string ResultsNewSeedButton = "New seed";

        /// <summary>The primary close/continue button label on the Payday or Results summary card (empty for guests).</summary>
        public static string SummaryCloseButton(ClientWorld world)
        {
            if (!world.IsHost) return "";
            return world.Global.Phase switch
            {
                RunPhase.Payday => PaydayContinueButton,
                RunPhase.Results => ResultsBackToLobbyButton,
                _ => "",
            };
        }

        /// <summary>The "Play again" button label on Results (host only; empty for guests).</summary>
        public static string SummaryPlayAgainButton(ClientWorld world) =>
            world.IsHost && world.Global.Phase == RunPhase.Results
                ? (world.Global.Mode == RunMode.Practice ? ResultsPracticeAgainButton : ResultsPlayAgainButton)
                : "";

        /// <summary>The "New seed" button label on Results (host only, non-practice; empty otherwise).</summary>
        public static string SummaryNewSeedButton(ClientWorld world) =>
            world.IsHost && world.Global.Phase == RunPhase.Results && world.Global.Mode != RunMode.Practice
                ? ResultsNewSeedButton
                : "";

        /// <summary>The quiet caption under the summary card's action row (close keys for host, waiting note for guests).</summary>
        public static string SummaryFooter(ClientWorld world)
        {
            string host = world.Players.TryGetValue(world.Global.Host, out var h) ? h.Name : "the host";
            return world.Global.Phase switch
            {
                RunPhase.Payday when world.ExitVoteOpen => "",
                RunPhase.Payday => world.IsHost ? $"{SummaryCloseKeys} continue" : $"Waiting for {host} or timer",
                RunPhase.Results => world.IsHost ? $"{SummaryCloseKeys} back to lobby" : $"Waiting for {host} to return to the lobby",
                _ => "",
            };
        }
        /// <summary>The host's keys for the world in the Lobby. Doc 09 §4 has none; V steps through the worlds, N draws a new seed.</summary>
        public const string WorldKey = "[V]", SeedKey = "[N]";

        /// <summary>
        /// The seed as a string to share (doc 01 §5.3, "PM1-SMALL-7F3A9C21"; no Postage Stamps yet):
        /// the map's tag and the seed in hex.
        /// </summary>
        public static string SeedString(string mapId, uint seed) => $"{SeedStrings.Version}-{SeedStrings.Tag(mapId)}-{seed:X8}";

        /// <summary>The seed string to share, with the run's stamps (doc 01 §5.3, "PM1-SMALL-7F3A9C21-CM.DR").</summary>
        public static string ShareString(ClientWorld world) => SeedStrings.Format(world.Content, world.Map.Id, world.Seed, world.Global.Stamps);

        /// <summary>The world's name for the Lobby: "Small Island", or a map file's own name.</summary>
        public static string WorldName(WorldMap map) => WorldGenerator.Generates(map.Id) ? ArchetypeName(map.Id) : map.Name;

        /// <summary>The label over an Apartment Complex's boxes: "9 Larch Lane · Mail Room · Units 1-8"; a PO Box Bank's "PO Boxes 1-12".</summary>
        public static string UnitsLabel(DestinationDef dest) =>
            dest.IsPoBoxBank ? $"PO Boxes 1-{dest.Units}{Dot}{dest.Label}" : $"{dest.Label}{Dot}Mail Room{Dot}Units 1-{dest.Units}";

        /// <summary>The prompt's noun for a destination: MAILBOX, MAIL ROOM (an Apartment Complex), PO BOXES.</summary>
        public static string DestinationNoun(DestinationDef dest) => dest.IsApartment ? "MAIL ROOM" : dest.IsPoBoxBank ? "PO BOXES" : "MAILBOX";

        /// <summary>The word over a ferry lane on the map (doc 02 §3.8).</summary>
        public const string FerryLabel = "FERRY";

        /// <summary>"Small Island", "Large Island" (doc 02 §1).</summary>
        public static string ArchetypeName(string mapId) =>
            mapId == WorldGenerator.SmallIsland ? "Small Island" : mapId == LargeIslandGenerator.LargeIsland ? "Large Island" : mapId;

        /// <summary>
        /// The Lobby's world plate: "Small Island · PM1-SMALL-0000002A"; for the practice run (doc 09 §6) "Practice · 2
        /// shifts, no raid, no XP", for the Daily Seed (doc 01 §5.3) "Daily 2026-11-27 · PM1-SMALL-…", for Free-for-All
        /// "Free-for-All · mail cannon"; appends " · Perk choice" when the host toggled Perk choice on (except in
        /// Free-for-All, where no perks drop).
        /// </summary>
        public static string WorldTracker(ClientWorld world)
        {
            if (world.Global.PerkChoice && !RunModes.IsFfa(world.Global.Mode))
            {
                return world.Global.Mode switch
                {
                    RunMode.Practice => $"Practice · {ShiftCount(world)} shifts, no raid, no XP · Perk choice",
                    RunMode.Daily => $"Daily {RunModes.DayText(world.Global.DailyDay)} · Perk choice",
                    _ => $"{WorldName(world.Map)} · {SeedString(world.Map.Id, world.Seed)} · Perk choice",
                };
            }
            return world.Global.Mode switch
            {
                RunMode.Practice => $"Practice · {ShiftCount(world)} shifts, no raid, no XP",
                RunMode.Daily => $"Daily {RunModes.DayText(world.Global.DailyDay)} · {SeedString(world.Map.Id, world.Seed)}",
                RunMode.Ffa => "Free-for-All · mail cannon",
                _ => $"{WorldName(world.Map)} · {SeedString(world.Map.Id, world.Seed)}",
            };
        }

        /// <summary>The host's keys for the practice run, Daily Seed, Free-for-All, and Perk choice in the Lobby. Doc 09 §4 has none; P, O, I, and L.</summary>
        public const string PracticeKey = "[P]", DailyKey = "[O]", FfaKey = "[I]", PerkChoiceKey = "[L]";

        /// <summary>"[P] practice · [O] daily · [I] FFA · [L] turn perk choice on", with active modes saying "leave …" and active Perk choice saying "[L] turn perk choice off".</summary>
        public static string ModeKeys(ClientWorld world) =>
            $"{PracticeKey} {(world.Global.Mode == RunMode.Practice ? "leave practice" : "practice")} · {DailyKey} {(world.Global.Mode == RunMode.Daily ? "leave daily" : "daily")} · {FfaKey} {(world.Global.Mode == RunMode.Ffa ? "leave FFA" : "FFA")} · {PerkChoiceKey} {(world.Global.PerkChoice ? "turn perk choice off" : "turn perk choice on")}";

        /// <summary>The host's paste of a seed string in the Lobby.</summary>
        public const string PasteKey = "[Ctrl+V]";

        /// <summary>The Results' line of a practice run, a Daily Seed, Free-for-All, or Perk choice; empty for a plain Normal run.</summary>
        public static string ModeLine(ClientWorld world)
        {
            string line = world.Global.Mode switch
            {
                RunMode.Practice => "Practice run   ·   no XP",
                RunMode.Daily => $"Daily Seed of {RunModes.DayText(world.Global.DailyDay)}",
                RunMode.Ffa => "Free-for-All · mail cannon",
                _ => "",
            };
            if (!world.Global.PerkChoice || RunModes.IsFfa(world.Global.Mode)) return line;
            return line.Length > 0 ? $"{line}   ·   Perk choice" : "Perk choice";
        }

        /// <summary>
        /// The loading panel of the Generating phase (doc 01 §1, doc 09 "loading screen"): the
        /// world, then a line per carrier — whose client has it drawn —, then how long the run
        /// waits at most.
        /// </summary>
        public static List<string> GeneratingLines(ClientWorld world)
        {
            var map = world.Map;
            int districts = map.Districts.Count;
            var lines = new List<string>
            {
                "GENERATING",
                $"{WorldName(map)} · {SeedString(map.Id, world.Seed)}   ·   {map.Destinations.Count} houses, {districts} district{(districts == 1 ? "" : "s")}",
            };
            var players = new List<ClientPlayer>(world.Players.Values);
            players.Sort((a, b) => a.Slot.CompareTo(b.Slot));
            foreach (var p in players)
            {
                if (p.Away) continue;
                string who = p.Id == world.LocalId ? $"{p.Name} (you)" : p.Name;
                lines.Add(p.Ready ? $"{who}   ·   ready" : $"{who}   ·   building the world…");
            }
            lines.Add(RunModes.IsFfa(world.Global.Mode)
                ? $"The match countdown starts when everyone has the world, in {Clock(world.PhaseSecondsLeft)} at the latest"
                : $"The first Prep starts when everyone has the world, in {Clock(world.PhaseSecondsLeft)} at the latest");
            return lines;
        }

        /// <summary>How full the loading bar is: the share of the carriers here whose world is drawn.</summary>
        public static float GeneratingProgress(ClientWorld world)
        {
            int players = world.PresentCount;
            return players > 0 ? Math.Clamp(world.ReadyCount / (float)players, 0f, 1f) : 0f;
        }

        /// <summary>The Lobby's kit plate: "Kit: Land · [K]".</summary>
        /// <summary>
        /// The short tag on a mail stack in a grid: "#17" for a house, "#12-3" for a unit of an Apartment Complex, "Box 13"
        /// for a PO box (the 24cbd0a playtest's N18: every box read the bank's "#17").
        /// </summary>
        public static string MailTag(AddressId address, DestinationDef? dest)
        {
            string number = address.Number.ToString(CultureInfo.InvariantCulture);
            if (address.Unit == 0) return "#" + number;
            string unit = address.Unit.ToString(CultureInfo.InvariantCulture);
            return dest != null && dest.IsPoBoxBank ? "Box " + unit : $"#{number}-{unit}";
        }

        /// <summary>The Lobby's keys for the uniform and the cap (doc 10 §8). Doc 09 §4 has none; U and J.</summary>
        public const string UniformKey = "[U]", CapKey = "[J]";

        /// <summary>"Look: Royal Blue, Gold cap   ·   [U] [J]"; with nothing but the defaults open, "Look: team colour   ·   more at rank 15".</summary>
        public static string LookTracker(ContentDb content, Meta.Looks looks)
        {
            var u = looks.Uniform;
            var c = looks.Cap;
            string worn = $"Look: {u.Name}, {c.Name} cap";
            string keys = (looks.OpenCount(CosmeticKind.Uniform) > 1 ? " " + UniformKey : "") + (looks.OpenCount(CosmeticKind.Cap) > 1 ? " " + CapKey : "");
            if (keys.Length > 0) return worn + "   ·  " + keys;
            int first = int.MaxValue;
            foreach (var d in Meta.RankUnlocks.Cosmetics(content))
                if (d.Rank > 1) first = Math.Min(first, d.Rank);
            return first == int.MaxValue ? worn : $"Look: team colour   ·   more at rank {first}";
        }

        public static string KitTracker(ClientWorld world) => $"Kit: {LocalKit(world).Name}   ·   {KitKey}";

        /// <summary>The host's keys in the Lobby.</summary>
        public static string WorldKeys => $"{WorldKey} world · {SeedKey} seed · {PasteKey} paste · {StampsKey} stamps";

        /// <summary>Points at the next Postage Stamp in the Lobby (host). Doc 09 §4 has none; T.</summary>
        public const string StampsKey = "[T]";
        /// <summary>Puts the stamp pointed at on or off. Y.</summary>
        public const string StampToggleKey = "[Y]";

        /// <summary>
        /// The host's pointer among the stamps (doc 09 §2.1 "toggle tiles with score multiplier and tier lock"):
        /// "[T] Rush Hour ×1.1   ·   [Y] on", "[T] Double Raids ×1.25   ·   tier 2 from Postal Rank 6".
        /// </summary>
        public static string StampPick(ClientWorld world, int cursor, int tierOpen)
        {
            // The practice run has no stamps and the Daily Seed its own (doc 01 §5.3): nothing to point at.
            if (world.Content.Stamps.Count == 0 || world.Global.Mode != RunMode.Normal) return "";
            var s = world.Content.Stamps[cursor % world.Content.Stamps.Count];
            bool on = (world.Global.Stamps & (1 << s.Index)) != 0;
            string head = $"{StampsKey} {s.Name} ×{s.ScoreMult.ToString("0.##", CultureInfo.InvariantCulture)}";
            if (on) return $"{head}   ·   {StampToggleKey} off";
            if (s.Tier > tierOpen)
            {
                double[] ranks = world.Content.Balance.GetArray("stampTierRanks");
                int rank = s.Tier - 1 < ranks.Length ? (int)ranks[s.Tier - 1] : 0;
                return $"{head}   ·   tier {s.Tier.ToString(CultureInfo.InvariantCulture)} from Postal Rank {rank.ToString(CultureInfo.InvariantCulture)}";
            }
            return $"{head}   ·   {StampToggleKey} on";
        }

        /// <summary>The word on cursed mail (doc 05 §6 "glowing purple label").</summary>
        public const string CursedWord = "Cursed";
        /// <summary>Doc 05 §2.1: what a felled Mega's parcel is called on its stack ("Lost 1 Medium Package for …").</summary>
        public const string LostWord = "Lost";
        public const string CursedWarning = "Cursed: raiders come!";

        /// <summary>The run's stamps (doc 01 §6) and its score multiplier: "Stamps: Cursed Mail   ·   score ×1.15", "Stamps: none".</summary>
        /// <summary>The longest list of stamp names the Lobby's stamps line holds.</summary>
        public const int StampNamesMax = 26;

        public static string StampsTracker(ClientWorld world) => StampsTracker(world.Content, world.Global.Stamps);

        /// <summary>The Lobby's stamps line for these stamps (a bit per stamp).</summary>
        public static string StampsTracker(ContentDb content, int stamps)
        {
            var names = new List<string>();
            double mult = 1.0;
            foreach (var s in content.Stamps)
                if ((stamps & (1 << s.Index)) != 0) { names.Add(s.Name); mult *= s.ScoreMult; }
            if (names.Count == 0) return "Stamps: none";
            // Past two names, or long ones, the count: the [T] line says which are on (the d0c338e playtest's N13).
            string which = names.Count <= 2 && string.Join(", ", names).Length <= StampNamesMax ? string.Join(", ", names) : $"{names.Count.ToString(CultureInfo.InvariantCulture)} on";
            return $"Stamps: {which}   ·   score ×{mult.ToString("0.##", CultureInfo.InvariantCulture)}";
        }

        /// <summary>Doc 05 §6: the feed's line when cursed mail went to the wrong mailbox.</summary>
        public static string CursedRaid(ClientWorld world, CursedRaidEvent e)
        {
            // Short enough for the feed's width (the long one was cut off in the smoke's picture).
            string whose = e.Player == world.LocalId ? "Your" : PlayerName(world, e.Player) + "'s";
            string kind = e.Kind < world.Content.MailKinds.Count ? world.Content.MailKinds[e.Kind].Name : "mail";
            var dest = world.Map.GetDestination(e.DestId);
            return $"{whose} cursed {kind} at {(dest != null ? dest.Label : "the wrong mailbox")}: {e.Raiders} raiders!";
        }

        /// <summary>Doc 05 §2.1 "Announced on the HUD when spawned (\"Mega Giant sighted, north\")".</summary>
        public static string MegaSighted(ClientWorld world, MegaSightedEvent e)
        {
            string kind = e.Kind < world.Content.Enemies.Count ? world.Content.Enemies[e.Kind].Name : "raider";
            var edges = world.Map.SpawnEdges;
            return e.Edge >= 0 && e.Edge < edges.Count ? $"Mega {kind} sighted, {edges[e.Edge].Direction}" : $"Mega {kind} sighted";
        }

        // --- run events (doc 10 §6) -----------------------------------------------------------------

        private static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        /// <summary>
        /// The feed's line for a run event's stage: what it is, and the numbers of this one ("Street Festival: Larch Lane is
        /// closed to vehicles   ·   its letters pay ×2"). <paramref name="tone"/>: 1 good news, -1 bad, 0 neither.
        /// </summary>
        public static string RunEventLine(ClientWorld world, RunEventEvent e, out int tone)
        {
            tone = 0;
            if (e.Event >= world.Content.RunEvents.Count) return "";
            var def = world.Content.RunEvents[e.Event];
            switch (e.Stage)
            {
                case RunEventStage.Coming:
                    tone = -1;
                    return $"Complaint {e.Amount}: the {def.Name} comes next shift   ·   {EventEffect(def)}";
                case RunEventStage.Paid:
                    tone = 1;
                    return $"{def.Name}: no misdelivery this shift   ·   +{Gold(e.Amount)}";
                case RunEventStage.Fizzled:
                    return $"{def.Name}: a misdelivery this shift, no bonus";
                case RunEventStage.Ended:
                    return def.Has(RunEventRule.Wildfire) ? "The wildfire is out" : $"{def.Name} is over";
            }
            tone = def.Has(RunEventRule.Wildfire) || def.Trigger == RunEventTrigger.Complaint ? -1 : 0;
            if (def.Has(RunEventRule.StreetFestival))
            {
                string street = e.Street > 0 && world.Map.GetStreet(e.Street - 1) is { } s ? s.Name : "a street";
                return $"{def.Name}: {street} is closed to vehicles   ·   {KindsWord(def)} there pay ×{Num(def.Param("valueMult"))}";
            }
            if (def.Has(RunEventRule.Overtime))
                return $"{def.Name}: Delivery runs {Num(def.Param("seconds"))} s longer   ·   {Gold(e.Amount)} short of the quota";
            if (def.Has(RunEventRule.LostParcels))
                return $"{def.Name}: {e.Amount} Lost Parcels worth ×{Num(def.Param("valueMult"))} lie about the streets{(def.Trigger == RunEventTrigger.Prep ? " once Delivery starts" : "")}   ·   marked from {Num(def.Param("markMetres"))} m";
            if (def.Has(RunEventRule.BulkDrop))
                return $"{def.Name}: {e.Amount} {KindsWord(def)} for the Business Docks at the Intake   ·   worth ×{Num(def.Param("valueMult"))}";
            if (def.Has(RunEventRule.Wildfire))
                return $"{def.Name}! Wooden walls and belts burn for {e.Amount} s   ·   safe within {Num(def.Param("waterMetres"))} m of water";
            return $"{def.Name}: {EventEffect(def)}";
        }

        /// <summary>"Letters", "Cargo": the kinds an event is about, as the feed says them.</summary>
        private static string KindsWord(RunEventDef def) =>
            def.Kinds.Count == 0 ? "the mail" : string.Join(", ", System.Linq.Enumerable.Select(def.Kinds, k => def.Kinds.Count == 1 && k.MaxStack > 1 ? k.Name + "s" : k.Name));

        /// <summary>What a live event does, in a few words (its description without the trigger).</summary>
        public static string EventEffect(RunEventDef def)
        {
            if (def.Trigger == RunEventTrigger.Complaint)
            {
                foreach (var m in def.Modifiers)
                    if (m.Stat == Sim.Perks.Stat.DeliveryEarnings) return $"deliveries pay {Num((1.0 - m.Value) * 100.0)}% less";
            }
            if (def.Has(RunEventRule.NeighbourhoodWatch)) return $"no misdelivery this shift: +{Num(def.Param("bonus") * 100.0)}% of its earnings at Payday";
            if (def.Has(RunEventRule.MegaParcels)) return $"Megas come more often and drop {Num(def.Param("parcels"))} Lost Parcels each";
            return def.Description;
        }

        /// <summary>The banner's line for the few seconds after an event began: its name, big; empty otherwise.</summary>
        public static string RunEventBanner(ClientWorld world)
        {
            if (world.BannerEvent is not { } def || world.ServerTick - world.BannerEventTick > EventBannerSeconds * SimConstants.TickRate) return "";
            return def.Name.ToUpperInvariant();
        }

        /// <summary>How long an event's name stays on the banner, s.</summary>
        public const double EventBannerSeconds = 4.0;

        /// <summary>The live events' tracker row: "Street Festival · Larch Lane", "Postal Inspector · −10%"; empty for none.</summary>
        public static string EventTracker(ClientWorld world)
        {
            if (world.Global.Events == 0) return "";
            var parts = new List<string>();
            foreach (var def in world.Content.RunEvents)
            {
                if (!world.EventLive(def)) continue;
                if (def.Has(RunEventRule.StreetFestival) && world.FestivalStreet is { } street) parts.Add($"{def.Name}   ·   {street.Name} ×{Num(def.Param("valueMult"))}");
                else if (def.Trigger == RunEventTrigger.Complaint) parts.Add($"{def.Name}   ·   {EventEffect(def)}");
                else parts.Add(def.Name);
            }
            return string.Join("   ·   ", parts);
        }

        /// <summary>Doc 05 §2.1: the feed's line when a felled Mega dropped its Lost Parcel.</summary>
        public static string LostParcel(ClientWorld world, LostParcelEvent e)
        {
            // A run event's parcels: its own line says how many and where.
            if (e.Enemy == LostParcelEvent.NoEnemy) return "";
            string kind = e.Enemy < world.Content.Enemies.Count ? world.Content.Enemies[e.Enemy].Name : "raider";
            string parcel = e.Kind < world.Content.MailKinds.Count ? world.Content.MailKinds[e.Kind].Name : "parcel";
            return $"The Mega {kind} dropped a Lost {parcel} for {world.Map.FormatAddress(e.Address)}";
        }

        /// <summary>The feed's line when the host has picked another world.</summary>
        public static string WorldChanged(ClientWorld world, WorldChangedEvent e)
        {
            string who = world.IsHost ? "You" : PlayerName(world, world.Global.Host);
            int houses = world.Map.Destinations.Count;
            return $"{who} chose {WorldName(world.Map)} · {SeedString(e.MapId, e.Seed)}   ·   {houses} houses, {world.Map.Districts.Count} district{(world.Map.Districts.Count == 1 ? "" : "s")}";
        }

        /// <summary>Picks the next starting kit in the Lobby. Doc 09 §4 has no key for it; K for kit.</summary>
        public const string KitKey = "[K]";

        /// <summary>The kit the local player has picked, as the snapshots say.</summary>
        public static KitDef LocalKit(ClientWorld world) =>
            world.Players.TryGetValue(world.LocalId, out var me) && me.Kit < world.Content.Kits.Count ? world.Content.Kits[me.Kit] : world.Content.DefaultKit;

        /// <summary>"Axe, Fiber ×4".</summary>
        public static string KitStacks(IReadOnlyList<KitStack> stacks)
        {
            var parts = new List<string>();
            foreach (var s in stacks) parts.Add(s.Count == 1 ? s.Item.Name : $"{s.Item.Name} ×{s.Count}");
            return string.Join(", ", parts);
        }

        /// <summary>"Backpack, Axe, Fiber ×4".</summary>
        public static string KitPersonal(KitDef kit)
        {
            string items = KitStacks(kit.Personal);
            if (!kit.Backpack) return items;
            return items.Length > 0 ? $"Backpack, {items}" : "Backpack";
        }

        /// <summary>What a kit holds, for the Lobby: "Backpack, Axe, Fiber ×4 for you · Log ×10 and a Bike for the team".</summary>
        public static string KitContents(KitDef kit)
        {
            string team = KitStacks(kit.Team);
            foreach (var v in kit.TeamVehicles) team += (team.Length > 0 ? " and a " : "a ") + v.Name;
            return $"{KitPersonal(kit)} for you" + (team.Length > 0 ? $"   ·   {team} for the team" : "");
        }

        public static string KitChosen(KitDef kit) => $"Your kit: {kit.Name} — {KitContents(kit)}";

        public static string KitRefused(OpResult result) => result switch
        {
            OpResult.RankTooLow => "That kit opens at a higher Postal Rank",
            OpResult.WrongPhase => "Kits are picked in the Lobby",
            _ => "",
        };

        public static string RestartRefused(OpResult result) => result switch
        {
            OpResult.NotHost => "Only the host can restart",
            OpResult.WrongPhase => "Already in the lobby",
            _ => "",
        };

        /// <summary>The kits there are and at which rank each opens: "Land · Sea (rank 2) · Pipes (rank 10)".</summary>
        public static string KitsOpen(ContentDb content, int rank)
        {
            var parts = new List<string>();
            foreach (var k in content.Kits) parts.Add(k.Rank <= rank ? k.Name : $"{k.Name} (rank {k.Rank})");
            return string.Join(" · ", parts);
        }

        /// <summary>The line for a kit handed out; empty for another player's personal items.</summary>
        public static string KitGiven(ClientWorld world, KitGivenEvent e)
        {
            if (e.Kit >= world.Content.Kits.Count) return "";
            var kit = world.Content.Kits[e.Kit];
            if (!e.Team)
            {
                string personal = KitPersonal(kit);
                return e.Player == world.LocalId && personal.Length > 0 ? $"Your {kit.Name} kit is in your pockets: {personal}" : "";
            }
            var parts = new List<string>();
            string whose = e.Player == world.LocalId ? "your" : $"{PlayerName(world, e.Player)}'s";
            if (kit.Team.Count > 0)
                parts.Add($"{KitStacks(kit.Team)} in {(world.Map.Chests.Count > 0 ? "the chest by the Post Office" : (e.Player == world.LocalId ? "your pockets" : $"{PlayerName(world, e.Player)}'s pockets"))}");
            foreach (var v in kit.TeamVehicles) parts.Add($"a {v.Name} by the counter");
            return parts.Count == 0 ? "" : $"The team's kit ({whose} {kit.Name} kit): {string.Join("   ·   ", parts)}";
        }
        public const string PauseKey = "[Esc]";
        public const string PausedTitle = "PAUSED";
        /// <summary>Esc with nothing open and others in the run: nothing stops, only the mouse is let go.</summary>
        public const string MouseReleased = "Mouse let go   ·   a click or " + PauseKey + " takes the view back";

        /// <summary>Whether the phase's hint is a playtest's note (the stopped clock), shown as a corner tag, not under the plate.</summary>
        public static bool IsPlaytestHint(ClientWorld world) => world.Global.Phase == RunPhase.Delivery && world.ClockStopped && !world.Paused;

        /// <summary>
        /// What the run is waiting for and what the "go" key does about it (doc 01 §1: the host
        /// starts the run, Ready ends Prep early). Empty during Delivery, unless a playtest flag has
        /// stopped its clock: then only the host's "go" key ends the shift.
        /// </summary>
        public static string PhaseHint(ClientWorld world)
        {
            var g = world.Global;
            // Who has lost their connection is not waited for.
            int players = world.PresentCount, ready = world.ReadyCount;
            string host = world.Players.TryGetValue(g.Host, out var h) ? h.Name : "the host";
            if (world.Paused) return $"The clock is stopped   ·   {PauseKey} resume";
            switch (g.Phase)
            {
                case RunPhase.Lobby:
                {
                    string kit = $"   ·   {KitKey} kit: {LocalKit(world).Name}   ·   {HelpKey} how to play";
                    if (world.IsHost)
                        return $"Press {GoKey} to start the run   ·   {(players == 1 ? "1 player" : $"{players} players")} here"
                            + (players > 1 ? $", {ready} ready" : "") + kit;
                    return world.LocalReady
                        ? $"Ready — waiting for {host} to start the run   ·   {GoKey} not ready{kit}"
                        : $"Waiting for {host} to start the run   ·   {GoKey} ready{kit}";
                }
                case RunPhase.Generating:
                    return world.LocalReady
                        ? $"The world is ready here   ·   waiting for {players - ready} of {players}"
                        : $"Building {WorldName(world.Map)}";
                case RunPhase.Prep:
                    if (RunModes.IsFfa(g.Mode))
                        return $"Match starts in {Clock(world.PhaseSecondsLeft)}   ·   hold {ScoreboardKey} for scores   ·   {FfaInventoryKey} inventory";
                    return world.LocalReady
                        ? $"Ready {ready} / {players} — the shift starts when everyone is   ·   {GoKey} not ready"
                        : $"Mailboxes open when the shift starts   ·   {GoKey} ready ({ready} / {players})";
                case RunPhase.Payday:
                {
                    var s = world.LastSummary;
                    string clock = Clock(world.PhaseSecondsLeft);
                    if (s == null) return "";
                    if (world.ExitVoteOpen) return $"The exit is open   ·   {ExitLeaveKey} cash out   ·   {ExitStayKey} keep playing   ·   {clock}";
                    bool last = IsLastShift(world, s.Shift);
                    // Host may close Payday early; the counter still serves the team where it stands while the summary is up.
                    string close = world.IsHost ? $"   ·   {SummaryCloseKeys} continue" : "";
                    string shop = world.ShopServes ? $"   ·   {ShopKey} shop" : "";
                    // One word for a waived quota everywhere: "QUOTA OFF" on the card, "Quota off" here and in the feed (the e36633c playtest).
                    if (!s.QuotaMet && world.QuotaWaived && !last) return $"Quota off — {QuotaWaivedTag}   ·   shift {s.Shift + 1} in {clock}{close}{shop}";
                    if (!s.QuotaMet && world.QuotaWaived) return $"Quota off — results in {clock}{close}";
                    if (!s.QuotaMet) return $"Quota missed — results in {clock}{close}";
                    return last ? $"Final quota met — results in {clock}{close}" : $"Quota met — shift {s.Shift + 1} in {clock}{close}{shop}";
                }
                case RunPhase.Results:
                    // Doc 09 §2.11: "Play again (same seed)", "New seed", "Back to lobby" (a practice run's seed is fixed).
                    if (!world.IsHost) return $"Waiting for {host} to return to the lobby";
                    return world.Global.Mode == RunMode.Practice
                        ? $"{PlayAgainKey} practise again   ·   {SummaryCloseKeys} back to the lobby"
                        : $"{PlayAgainKey} play again (same seed)   ·   {SeedKey} new seed   ·   {SummaryCloseKeys} back to the lobby";
                case RunPhase.Delivery when world.ClockStopped:
                    if (RunModes.IsFfa(g.Mode))
                        return world.IsHost
                            ? $"Playtest: the match clock is stopped   ·   {GoKey} ends the match"
                            : $"Playtest: the match clock is stopped   ·   {host} ends the match";
                    return world.IsHost
                        ? $"Playtest: the shift clock is stopped   ·   {GoKey} ends the shift"
                        : $"Playtest: the shift clock is stopped   ·   {host} ends the shift";
                default: return "";
            }
        }

        /// <summary>The Lobby's "How to play" card and, in a run, the onboarding tip put away (doc 09 §6). H.</summary>
        public const string HelpKey = "[H]";

        /// <summary>The words of an onboarding tip (<see cref="Meta.TipTracker"/>, doc 09 §6), on the hint's line.</summary>
        public static string Tip(ClientWorld world, string id) => id switch
        {
            Meta.TipTracker.Intake => $"Tip: pick up mail from the Intake — [E] at the Intake, click its rows   ·   {HelpKey} hide tip",
            Meta.TipTracker.Address => $"Tip: match the address — hold [E] at the mailbox that says MATCH   ·   {HelpKey} hide tip",
            Meta.TipTracker.Belt => $"Tip: build a belt from the Intake's outfeed — [B], then [{BeltKey(world)}] for the belt   ·   {HelpKey} hide tip",
            Meta.TipTracker.Raids => $"Tip: raids start next shift — build walls and turrets in Prep   ·   {HelpKey} hide tip",
            _ => "",
        };

        /// <summary>The Build mode key of the belts' recipes ("1" .. "0", "-", "="), as the recipe bar numbers them.</summary>
        private static string BeltKey(ClientWorld world)
        {
            var keys = world.Content.RecipeKeys;
            for (int i = 0; i < keys.Count; i++)
                foreach (var r in keys[i])
                    if (r.Building.Carries) return i < 9 ? (i + 1).ToString(CultureInfo.InvariantCulture) : i == 9 ? "0" : i == 10 ? "-" : "=";
            return "1";
        }

        /// <summary>The Lobby's "How to play" card (doc 09 §6): the shift loop in a few lines, its title first.</summary>
        public static List<string> HowToPlayLines(ClientWorld world)
        {
            if (RunModes.IsFfa(world.Global.Mode))
            {
                return new List<string>
                {
                    "FREE-FOR-ALL",
                    "Every carrier for themselves on the Small Island",
                    $"Match length: {(int)(world.Content.Balance.GetDouble("ffaMatchSeconds") / 60)} minutes, no mail, no raids, no XP",
                    $"Hold {ScoreboardKey} for scores   ·   {FfaInventoryKey} inventory",
                    $"{HelpKey} close",
                };
            }
            int shifts = ShiftCount(world);
            return new List<string>
            {
                "HOW TO PLAY",
                shifts > 0 ? $"A run is {shifts} shifts; each is Prep, Delivery and Payday" : "A run is endless; each shift is Prep, Delivery and Payday",
                "Prep: build, buy at the Post Office counter, then " + GoKey + " ready",
                "Delivery: take mail from the Intake and match each address",
                "Belts, sorters and trucks carry mail once they are built",
                "Payday: meet the quota in gold or the run ends",
                "Raiders come from shift 2 and drop glowing perks: keep the Post Office standing",
                $"{HelpKey} close",
            };
        }

        public const string HostLostTitle = "HOST LOST";
        /// <summary>Doc 06 §5: no host migration; what a run has paid in XP so far is already saved at each Payday.</summary>
        public const string HostLostHint = "The host left the game   ·   shifts you finished keep their XP";

        /// <summary>
        /// Why the connection ended, for the player: refused with a reason, never answered, or lost
        /// after joining ("Host lost", doc 06 §5).
        /// </summary>
        public static string ConnectionEnded(ClientRuntime client, bool hadJoined)
        {
            if (client.State == ClientState.Rejected)
            {
                switch (client.RejectReason)
                {
                    case RejectReason.ProtocolMismatch: return "Could not join: this build does not match the host's";
                    case RejectReason.ServerFull: return "Could not join: the game is full";
                    case RejectReason.RunInProgress: return "Could not join: a shift is in progress (join in the Lobby or during Prep)";
                    default: return "Could not join: the host refused the connection";
                }
            }
            if (client.DisconnectDetail != null) return $"Could not join: {client.DisconnectDetail}";
            return hadJoined ? "Host lost" : "Could not join: no answer from the host";
        }

        // --- inventory screen (doc 09 §2.5) -------------------------------------------------------

        public const string RotateKey = "[R]";
        public const string SortByAddress = "Sort by address";
        public const string SortBySize = "Sort by size";

        /// <summary>Doc 09 §2.5/§3.2: button beside Sort by address / Sort by size on external containers.</summary>
        public static string TakeAllDistrict(WorldMap map, int district)
        {
            var def = map.GetDistrict(district);
            string name = def != null && def.Name.Length > 0 ? def.Name : $"District {district.ToString(CultureInfo.InvariantCulture)}";
            return $"Take all mail for {name}";
        }

        /// <summary>The controls of the inventory screen, under the player's own grids.</summary>
        public static string InventoryHint(bool externalOpen, bool dragging, bool shopOpen = false)
        {
            if (dragging) return $"Drop on a cell   ·   {RotateKey} turns it   ·   right-click puts it back";
            if (shopOpen) return "Click sells a stack   ·   Ctrl+click sells one of it   ·   drag to move";
            string across = externalOpen ? "Click sends a stack across" : "Click swaps a stack between hotbar and inventory";
            return $"Drag to move   ·   Ctrl+drag takes half   ·   {across}";
        }

        /// <summary>Why a move did not happen, said the way a player would (shown where the hint is while it matters).</summary>
        public static string MoveRefused(OpResult result)
        {
            switch (result)
            {
                case OpResult.DoesNotFit: return "No room there";
                case OpResult.NotAllowed: return "That cannot go in there";
                case OpResult.NotOpen:
                case OpResult.OutOfRange:
                case OpResult.UnknownContainer: return "Too far away";
                case OpResult.UnknownEntry: return "That is no longer there";
                case OpResult.NotMail: return "No mail for this district here";
                case OpResult.RateLimited: return "Too fast — slow down";
                default: return "That cannot be moved now";
            }
        }

        /// <summary>"Chest" for "chest", "Bike cargo" for "bike_cargo": the title over an open container.</summary>
        public static string ContainerTitle(ContainerDef def) => Capitalised(def.Id.Replace('_', ' '));

        /// <summary>
        /// The Payday summary (doc 01 §1 Payday) as a report card (UI polish plan item 7; ref Lethal Company, R.E.P.O.):
        /// the title, the stamp, the postal grade, what was earned, then one row a fact.
        /// </summary>
        /// <summary>
        /// Doc 09 §2.9 "misdeliveries with the offending addresses": " (2 at 4 Larch Lane, 1 at 7 Oak Street)", the two
        /// mailboxes most went wrong at and "+N more" for the rest; empty with none.
        /// </summary>
        public static string MisdeliveredAt(ClientWorld world, ShiftSummary s)
        {
            if (s.MisdeliveredAt.Length == 0) return "";
            var parts = new List<string>();
            for (int i = 0; i < Math.Min(2, s.MisdeliveredAt.Length); i++)
                parts.Add($"{s.MisdeliveredCounts[i]} at {world.Map.GetDestination(s.MisdeliveredAt[i])?.Label ?? "?"}");
            int more = s.MisdeliveredAt.Length - parts.Count;
            if (more > 0) parts.Add($"+{more} more");
            return $" ({string.Join(", ", parts)})";
        }

        public static List<string> SummaryLines(ClientWorld world, ShiftSummary s)
        {
            var lines = new List<string>
            {
                $"SHIFT {s.Shift} — PAYDAY",
                // --no-quota: a missed quota is no miss (the 0e940bc playtest read "QUOTA MISSED" over a run that went on).
                SummaryStamp(world, s, out _),
                GradeLine(Math.Max(0, s.Deliveries - s.LateDeliveries), s.Deliveries + s.Misdeliveries),
                Earned(s.Earned, s.Quota),
            };
            var kinds = new List<string>();
            for (int i = 0; i < s.DeliveriesByKind.Length; i++)
            {
                if (s.DeliveriesByKind[i] == 0) continue;
                kinds.Add(CountAndKind(i < world.Content.MailKinds.Count ? world.Content.MailKinds[i].Name : "item", s.DeliveriesByKind[i]));
            }
            lines.Add(kinds.Count == 0 ? "Delivered nothing" : "Delivered " + string.Join(", ", kinds));
            // Doc 01 §2.4 "constructs lost", when any were.
            lines.Add($"Misdelivered {s.Misdeliveries}{MisdeliveredAt(world, s)}   ·   Late {s.LateDeliveries}{(s.ConstructsLost > 0 ? $"   ·   Constructs lost {s.ConstructsLost}" : "")}");
            // The Backlog and the Complaint left the HUD's corner for here and the inventory screen (UI polish plan item 4).
            lines.Add(Status(world.Global));
            // The 16e094f playtest: the Results' score was 1 g over the Paydays' "Earned" with nothing to say why.
            if (s.Bonus > 0) lines.Add($"No misdeliveries: bonus +{Gold(s.Bonus)}, into the run's score");
            string mvp = MvpLine(world, s);
            if (mvp.Length > 0) lines.Add(mvp);
            // Doc 09 §2.9: the upcoming district and what new mail comes with it.
            lines.AddRange(Upcoming(world, s));
            return lines;
        }

        /// <summary>
        /// The free mail forecast of a shift (doc 01 §2.1 "counts by size class and district"; design choice 177): "~52
        /// Letters · ~14 Postcards · ~6 Small Packages   ·   District 1 ~40 · District 2 ~32"; empty for none.
        /// </summary>
        public static string MailForecastCounts(ClientWorld world, MailForecastEvent e)
        {
            var (kinds, districts) = MailForecastParts(world, e);
            return districts.Length == 0 ? kinds : kinds + Dot + districts;
        }

        /// <summary>
        /// <see cref="MailForecastCounts"/> in its two halves: "~52 Letters · ~31 Postcards", and "District 1 ~41 · District 2
        /// ~53" (empty for one district). The Payday card writes them on two lines: a Large Island's one line ran off both
        /// edges of the screen at 1280×720 (the 5b33eb0 playtest's N25).
        /// </summary>
        public static (string Kinds, string Districts) MailForecastParts(ClientWorld world, MailForecastEvent e)
        {
            var kinds = new List<(int Kind, int Count)>();
            var districts = new SortedDictionary<int, int>();
            foreach (var (kind, district, count) in e.Counts)
            {
                int at = kinds.FindIndex(k => k.Kind == kind);
                if (at < 0) kinds.Add((kind, count)); else kinds[at] = (kind, kinds[at].Count + count);
                districts[district] = (districts.TryGetValue(district, out int n) ? n : 0) + count;
            }
            if (kinds.Count == 0) return ("", "");
            kinds.Sort((a, b) => b.Count != a.Count ? b.Count.CompareTo(a.Count) : a.Kind.CompareTo(b.Kind));
            var parts = new List<string>();
            foreach (var (kind, count) in kinds)
                parts.Add($"~{count.ToString(CultureInfo.InvariantCulture)} {KindName(world, kind, count)}");
            if (districts.Count <= 1) return (string.Join(" · ", parts), "");
            var ds = new List<string>();
            foreach (var (district, count) in districts) ds.Add($"District {district.ToString(CultureInfo.InvariantCulture)} ~{count.ToString(CultureInfo.InvariantCulture)}");
            return (string.Join(" · ", parts), string.Join(" · ", ds));
        }

        private static string KindName(ClientWorld world, int kind, int count)
        {
            if (kind >= world.Content.MailKinds.Count) return "pieces";
            string name = world.Content.MailKinds[kind].Name;
            // Cargo is a mass noun.
            return count == 1 || name == "Cargo" ? name : Plural(name);
        }

        /// <summary>The map's line in Prep with no mail in the hand: "Mail forecast, shift 2: ~52 Letters · …"; empty otherwise.</summary>
        public static string MapForecast(ClientWorld world)
        {
            if (world.Global.Phase != RunPhase.Prep || world.MailForecast is not { } e || e.Shift != world.Global.Shift) return "";
            string counts = MailForecastCounts(world, e);
            return counts.Length == 0 ? "" : $"Mail forecast, shift {e.Shift.ToString(CultureInfo.InvariantCulture)}: {counts}";
        }

        /// <summary>
        /// Doc 09 §2.9 "upcoming district preview and mail forecast for the next shift": "Next: District 3 opens in shift
        /// 3  ·  13 houses on Fern Hollow, Quay Street +1", then, when there is any, "By the ferry  ·  New mail: Cargo for the
        /// Business Docks  ·  an Apartment Complex (10 units)". Nothing after the last shift or a missed quota that ends
        /// the run.
        /// </summary>
        public static List<string> Upcoming(ClientWorld world, ShiftSummary s)
        {
            var lines = new List<string>();
            int next = s.Shift + 1;
            if (IsLastShift(world, s.Shift) || (!s.QuotaMet && !world.QuotaWaived)) return lines;
            var map = world.Map;
            int early = world.DistrictsEarly;
            var opening = new List<DestinationDef>();
            foreach (var d in map.Destinations)
                if (map.OpensAt(d, early) == next) opening.Add(d);
            var districts = new SortedSet<int>();
            var streets = new List<string>();
            int houses = 0;
            DestinationDef? flats = null;
            int docks = 0;
            foreach (var d in opening)
            {
                if (d.IsDock) { docks++; continue; }
                districts.Add(d.Address.District);
                if (!streets.Contains(d.Street.Name)) streets.Add(d.Street.Name);
                if (d.IsApartment) flats = d;
                else houses++;
            }
            var extras = new List<string>();
            if (districts.Count > 0)
            {
                string named = streets.Count <= 2 ? string.Join(", ", streets) : $"{streets[0]}, {streets[1]} +{streets.Count - 2}";
                string which = districts.Count == 1 ? $"District {districts.Min}" : "Districts " + string.Join(", ", districts);
                lines.Add($"Next: {which} {(districts.Count == 1 ? "opens" : "open")} in shift {next}{Dot}{(houses == 1 ? "1 house" : $"{houses} houses")} on {named}");
                // A Large Island's far town: no walk reaches it from the Post Office (doc 02 §3.8).
                if (map.FerryLanes.Count > 0)
                {
                    var path = new List<(float X, float Z)>();
                    var po = map.PostOffice;
                    foreach (var d in opening)
                        if (!d.IsDock && !TilePathfinder.Find(map, po.SpawnPadX, po.SpawnPadZ, d.MailboxX, d.MailboxZ, path)) { extras.Add("By the ferry"); break; }
                }
                if (flats != null) extras.Add($"an Apartment Complex ({flats.Units} units)");
            }
            if (docks > 0) extras.Add(docks == 1 ? "a Business Dock opens" : $"{docks} Business Docks open");
            // The kinds that first come next shift, where something open then takes them.
            var kinds = new List<string>();
            foreach (var k in world.Content.MailKinds)
            {
                if (k.UnlockShift != next) continue;
                foreach (var d in map.Destinations)
                    if (map.OpensAt(d, early) <= next && Sim.Mail.DeliveryRules.KindAccepted(k, d.Type)) { kinds.Add(k.Name.EndsWith("o", StringComparison.Ordinal) ? k.Name : k.Name + "s"); break; }
            }
            if (kinds.Count > 0) extras.Add("New mail: " + string.Join(", ", kinds));
            if (extras.Count > 0)
            {
                string line = string.Join(Dot, extras);
                lines.Add(char.ToUpperInvariant(line[0]) + line.Substring(1));
            }
            // Doc 09 §2.9's mail forecast for the next shift (design choice 177).
            if (world.MailForecast is { } forecast && forecast.Shift == next && MailForecastParts(world, forecast) is { Kinds.Length: > 0 } counts)
            {
                lines.Add($"Mail next shift: {counts.Kinds}");
                if (counts.Districts.Length > 0) lines.Add($"By district: {counts.Districts}");
            }
            return lines;
        }

        /// <summary>
        /// Doc 01 §2.4's MVP callouts on one line, each only if somebody did it: "Most deliveries: Ada (64)   ·   Most damage:
        /// Bo (340)   ·   Most built: Ada (6)"; empty when nobody did anything.
        /// </summary>
        public static string MvpLine(ClientWorld world, ShiftSummary s)
        {
            var parts = new List<string>();
            if (!s.Mvp.IsNone) parts.Add($"Most deliveries: {PlayerName(world, s.Mvp)} ({s.MvpDeliveries})");
            if (!s.MvpDamage.IsNone) parts.Add($"Most damage: {PlayerName(world, s.MvpDamage)} ({s.MvpDamageDealt})");
            if (!s.MvpBuilt.IsNone) parts.Add($"Most built: {PlayerName(world, s.MvpBuilt)} ({s.MvpBuiltCount})");
            return string.Join("   ·   ", parts);
        }

        /// <summary>Where the stamp and the grade stand in the lines of the report card, and the earned line (Payday only).</summary>
        public const int StampLine = 1, GradeLineIndex = 2, EarnedLine = 3;

        /// <summary>"Earned 1240 g of 4237 g": the line the Payday card counts up.</summary>
        public static string Earned(int earned, int quota) => $"Earned {Gold(earned)} of {Gold(quota)}";

        public enum StampTone { Good, Bad, Off }

        /// <summary>Payday's rubber stamp: QUOTA MET, MISSED, or QUOTA OFF under --no-quota.</summary>
        public static string SummaryStamp(ClientWorld world, ShiftSummary s, out StampTone tone)
        {
            tone = s.QuotaMet ? StampTone.Good : world.QuotaWaived ? StampTone.Off : StampTone.Bad;
            return s.QuotaMet ? "QUOTA MET" : world.QuotaWaived ? "QUOTA OFF" : "MISSED";
        }

        /// <summary>The Results' stamp: DELIVERED for a victory, QUOTA OFF for a playtest run, else RETURNED (to sender).</summary>
        public static string ResultsStamp(RunResults r, out StampTone tone)
        {
            tone = r.Outcome == RunOutcome.Victory ? StampTone.Good : r.QuotaWaived && r.Outcome != RunOutcome.PostOfficeLost ? StampTone.Off : StampTone.Bad;
            return tone == StampTone.Good ? "DELIVERED" : tone == StampTone.Off ? "QUOTA OFF" : "RETURNED";
        }

        /// <summary>
        /// The postal letter grade: what went to the right box in time, of all that went into a box. A from 95 %,
        /// B from 85 %, C from 70 %, D from 50 %, else F; a dash when nothing was delivered.
        /// </summary>
        public static string PostalGrade(int good, int total)
        {
            if (total <= 0) return "—";
            float r = good / (float)total;
            return r >= 0.95f ? "A" : r >= 0.85f ? "B" : r >= 0.7f ? "C" : r >= 0.5f ? "D" : "F";
        }

        public static string GradeLine(int good, int total) => "Grade " + PostalGrade(good, total);

        /// <summary>The Results screen (doc 01 §1 RunOver; Practice Done for Practice): title, totals, then one line per player.</summary>
        /// <param name="profile">The local player's profile and what this run added to it; adds best-shift and Postal Rank lines.</param>
        public static List<string> ResultsLines(ClientWorld world, RunResults r, MetaProfile? profile, ProfileGain? gain)
        {
            var lines = ResultsLinesCore(world, r, profile, gain);
            if (RunModes.IsFfa(world.Global.Mode) || profile == null || gain == null) return lines;
            int perRank = RankXpPerRank(world.Content);
            string rank = Rank(profile, perRank);
            lines.Add(gain.Value.RankAfter > gain.Value.RankBefore ? $"RANK UP!   {rank}" : rank);
            // Doc 09 §2.11 "unlock reveals".
            if (gain.Value.Unlocked is { Count: > 0 } opened) lines.Add("Unlocked: " + string.Join(", ", opened));
            return lines;
        }

        public static int RankXpPerRank(ContentDb content) => content.Balance.GetInt("rankXpPerRank");

        /// <summary>"Postal Rank 2   ·   120 / 500 XP": the rank and the XP earned towards the next one (doc 01 §5.1).</summary>
        public static string Rank(MetaProfile profile, int xpPerRank) =>
            $"Postal Rank {profile.Rank(xpPerRank)}   ·   {profile.XpIntoRank(xpPerRank)} / {xpPerRank} XP";

        /// <summary>
        /// The HUD's bottom-right Postal Rank tracker: shown between runs (Lobby, Generating, Results) when a
        /// profile is loaded, except on the Free-for-All Results screen where no XP is awarded. Empty when hidden.
        /// </summary>
        public static string RankTracker(ClientWorld world, MetaProfile? profile)
        {
            if (profile == null) return "";
            var phase = world.Global.Phase;
            if (phase != RunPhase.Lobby && phase != RunPhase.Generating && phase != RunPhase.Results) return "";
            if (phase == RunPhase.Results && RunModes.IsFfa(world.Global.Mode)) return "";
            return Rank(profile, RankXpPerRank(world.Content));
        }

        /// <summary>
        /// Doc 01 §6 / doc 09 §2.11: the stamps' multipliers, multiplied, on the Results' score line — "× 1.15 Cursed
        /// Mail", or with several "× 1.27 (Cursed Mail 1.15 × Rush Hour 1.1)", after "Score 1270 g = 1000 g" (one pair
        /// of brackets, the d0c338e playtest).
        /// </summary>
        public static string StampsMultLine(ClientWorld world)
        {
            var parts = new List<string>();
            double mult = 1.0;
            foreach (var s in world.Content.Stamps)
                if ((world.Global.Stamps & (1 << s.Index)) != 0)
                {
                    parts.Add($"{s.Name} {s.ScoreMult.ToString("0.##", CultureInfo.InvariantCulture)}");
                    mult *= s.ScoreMult;
                }
            string total = mult.ToString("0.##", CultureInfo.InvariantCulture);
            return parts.Count == 0 ? "× the stamps" : parts.Count == 1 ? $"× {total} {parts[0].Substring(0, parts[0].LastIndexOf(' '))}" : $"× {total} ({string.Join(" × ", parts)})";
        }

        public const string FfaWinnerTag = "WINNER";
        public const string FfaTiedTag = "TIED";
        /// <summary>Key held during Free-for-All matches to show the live scoreboard overlay.</summary>
        public const string ScoreboardKey = "[Tab]";
        /// <summary>Key that opens/closes the inventory panel during Free-for-All matches (Tab holds the scoreboard).</summary>
        public const string FfaInventoryKey = "[I]";
        /// <summary>Marker beside the local player's name on the live Free-for-All scoreboard.</summary>
        public const string FfaLocalTag = "(you)";

        /// <summary>True during Free-for-All countdown or active match, when Tab holds the live scoreboard and [I] opens Inventory.</summary>
        public static bool IsFfaMatchPhase(ClientWorld? world) =>
            world != null && RunModes.IsFfa(world.Global.Mode)
            && (world.Global.Phase == RunPhase.Prep || world.Global.Phase == RunPhase.Delivery);

        private static readonly Comparison<(ClientPlayer Player, int Kills)> FfaLiveRankOrder = (a, b) =>
        {
            int cmp = b.Kills.CompareTo(a.Kills);
            if (cmp != 0) return cmp;
            cmp = a.Player.Slot.CompareTo(b.Player.Slot);
            return cmp != 0 ? cmp : a.Player.Id.Value.CompareTo(b.Player.Id.Value);
        };

        /// <summary>
        /// Live Free-for-All standings sorted by tallied kills descending, with a stable tiebreak by player slot
        /// (join order) then entity id. Marks the local player with <see cref="FfaLocalTag"/>.
        /// </summary>
        public static List<string> FfaLiveRankingLines(ClientWorld world)
        {
            var lines = new List<string>(world.Players.Count);
            var scratch = new List<(ClientPlayer Player, int Kills)>(world.Players.Count);
            AppendFfaLiveRankingLines(world, lines, scratch);
            return lines;
        }

        /// <summary>Appends live Free-for-All ranking lines to <paramref name="output"/> reusing <paramref name="scratch"/>.</summary>
        public static void AppendFfaLiveRankingLines(ClientWorld world, List<string> output, List<(ClientPlayer Player, int Kills)> scratch)
        {
            scratch.Clear();
            foreach (var p in world.Players.Values) scratch.Add((p, world.FfaKillsOf(p.Id)));
            if (scratch.Count == 0) return;
            scratch.Sort(FfaLiveRankOrder);
            int rank = 1;
            for (int i = 0; i < scratch.Count; i++)
            {
                var (p, k) = scratch[i];
                if (i > 0 && k < scratch[i - 1].Kills) rank = i + 1;
                string who = p.Id == world.LocalId ? $"{p.Name} {FfaLocalTag}" : p.Name;
                string kills = k == 1 ? "1 kill" : $"{k.ToString(CultureInfo.InvariantCulture)} kills";
                output.Add($"#{rank.ToString(CultureInfo.InvariantCulture)}  {who}{Dot}{kills}");
            }
        }

        /// <summary>Full lines for the Tab-held live Free-for-All scoreboard overlay (title, subtitle, ranked players, footer).</summary>
        public static List<string> FfaScoreboardLines(ClientWorld world)
        {
            var lines = new List<string>(world.Players.Count + 3);
            var scratch = new List<(ClientPlayer Player, int Kills)>(world.Players.Count);
            FillFfaScoreboardLines(world, lines, scratch);
            return lines;
        }

        /// <summary>Allocation-conscious overload of <see cref="FfaScoreboardLines(ClientWorld)"/> that reuses caller lists.</summary>
        public static void FillFfaScoreboardLines(ClientWorld world, List<string> output, List<(ClientPlayer Player, int Kills)> scratch)
        {
            output.Clear();
            output.Add(world.Global.SuddenDeath ? "FREE-FOR-ALL   SUDDEN DEATH" : "FREE-FOR-ALL");
            output.Add(world.Global.SuddenDeath
                ? "Sudden death   ·   next sole leader wins"
                : $"First to {RunModes.FfaKillLimit(world.Content).ToString(CultureInfo.InvariantCulture)} kills");
            AppendFfaLiveRankingLines(world, output, scratch);
            output.Add($"Release {ScoreboardKey} to close{Dot}{FfaInventoryKey} inventory");
        }

        /// <summary>
        /// Event feed line for a Free-for-All knockout from <see cref="PlayerDiedEvent"/>:
        /// killer vs victim (with "You"/"you" variants for the local player), suicide, or environmental/uncredited death.
        /// </summary>
        public static string FfaKnockout(ClientWorld world, PlayerDiedEvent e)
        {
            bool victimLocal = e.Player == world.LocalId;
            string victim = world.Players.TryGetValue(e.Player, out var vp) ? vp.Name : "Someone";
            if (e.KillerPlayer.IsNone)
                return victimLocal ? "You were knocked out" : $"{victim} was knocked out";
            if (e.KillerPlayer == e.Player)
                return victimLocal ? "You knocked yourself out" : $"{victim} knocked themselves out";
            bool killerLocal = e.KillerPlayer == world.LocalId;
            string killer = world.Players.TryGetValue(e.KillerPlayer, out var kp) ? kp.Name : "Someone";
            if (killerLocal) return $"You knocked out {victim}";
            if (victimLocal) return $"{killer} knocked out you";
            return $"{killer} knocked out {victim}";
        }

        /// <summary>
        /// Ranked Free-for-All standings for the Results panel: players sorted by kills descending,
        /// with a stable tiebreak by result order (server join order), then entity id.
        /// Marks the winner with <see cref="FfaWinnerTag"/>, or marks tied top leaders with
        /// <see cref="FfaTiedTag"/> when the match ended in a draw.
        /// </summary>
        public static List<string> FfaRankingLines(ClientWorld world, RunResults r)
        {
            var lines = new List<string>(r.Players.Count);
            if (r.Players.Count == 0) return lines;
            var ranked = new List<(PlayerResult Row, int Order)>(r.Players.Count);
            for (int i = 0; i < r.Players.Count; i++) ranked.Add((r.Players[i], i));
            ranked.Sort((a, b) =>
            {
                int cmp = b.Row.Kills.CompareTo(a.Row.Kills);
                if (cmp != 0) return cmp;
                cmp = a.Order.CompareTo(b.Order);
                return cmp != 0 ? cmp : a.Row.Player.Value.CompareTo(b.Row.Player.Value);
            });
            ushort topKills = ranked[0].Row.Kills;
            bool isDraw = r.Winner.IsNone;
            int rank = 1;
            for (int i = 0; i < ranked.Count; i++)
            {
                var row = ranked[i].Row;
                if (i > 0 && row.Kills < ranked[i - 1].Row.Kills) rank = i + 1;
                string kills = row.Kills == 1 ? "1 kill" : $"{row.Kills.ToString(CultureInfo.InvariantCulture)} kills";
                string tag = !isDraw && row.Player == r.Winner
                    ? $"{Dot}{FfaWinnerTag}"
                    : isDraw && row.Kills == topKills
                        ? $"{Dot}{FfaTiedTag}"
                        : "";
                lines.Add($"#{rank.ToString(CultureInfo.InvariantCulture)}  {PlayerName(world, row.Player)}{Dot}{kills}{tag}");
            }
            return lines;
        }

        public static List<string> ResultsLines(ClientWorld world, RunResults r) => ResultsLinesCore(world, r, null, null);

        private static List<string> ResultsLinesCore(ClientWorld world, RunResults r, MetaProfile? profile, ProfileGain? gain)
        {
            if (RunModes.IsFfa(world.Global.Mode))
            {
                var ffaLines = new List<string> { ResultsHeadline(world, r) };
                ffaLines.AddRange(FfaRankingLines(world, r));
                string ffaMode = ModeLine(world);
                if (ffaMode.Length > 0) ffaLines.Add(ffaMode);
                ffaLines.Add(SeedLine(world));
                return ffaLines;
            }
            var lines = new List<string>
            {
                ResultsHeadline(world, r),
                ResultsStamp(r, out _),
                GradeLine(r.Deliveries, r.Deliveries + r.Misdeliveries),
                $"{ShiftsLine(world, r, profile, gain)}   ·   Score {Gold(r.Score)}{(r.Score != r.TotalEarned && r.TotalEarned > 0 ? $" = {Gold(r.TotalEarned)} {StampsMultLine(world)}" : "")}",
                $"Delivered {r.Deliveries}   ·   Misdelivered {r.Misdeliveries}{(r.ConstructsLost > 0 ? $"   ·   Constructs lost {r.ConstructsLost}" : "")}",
            };
            // Doc 09 §2.11 "run stats": what each carrier fought and built besides the mail, where they did.
            foreach (var p in r.Players)
                lines.Add($"{PlayerName(world, p.Player)}:   {p.Deliveries} delivered, {p.Misdeliveries} misdelivered, {Gold(p.Earned)}"
                    + (p.Kills > 0 ? $", {p.Kills} felled" : "") + (p.Built > 0 ? $", {p.Built} built" : "") + $"   ·   +{p.Xp} XP");
            string mode = ModeLine(world);
            if (mode.Length > 0) lines.Add(mode);
            // Doc 09 §2.11 "seed string with a copy button": the key copies it.
            lines.Add(SeedLine(world));
            return lines;
        }

        /// <summary>"Seed PM1-TEST-00000001   ·   [C] copies it".</summary>
        public static string SeedLine(ClientWorld world) => $"Seed {ShareString(world)}   ·   {ShopKey} copies it";

        /// <summary>The feed's line once the seed is on the clipboard.</summary>
        public static string SeedCopied(ClientWorld world) => $"Seed {ShareString(world)} copied";

        /// <summary>
        /// Endless Arcade: "Shifts completed N" (with "(NEW BEST!)" when beating the profile's record or "(best M)" when
        /// one exists); Practice keeps "Shifts completed N / 2"; quota-off runs show "Shifts played A–B   ·   quota off".
        /// </summary>
        public static string ShiftsLine(ClientWorld world, RunResults r, MetaProfile? profile = null, ProfileGain? gain = null)
        {
            if (r.QuotaWaived)
            {
                string span = r.LastShift > r.FirstShift ? $"{r.FirstShift}–{r.LastShift}" : $"{r.LastShift}";
                return $"Shifts played {span}   ·   quota off";
            }
            int count = ShiftCount(world);
            if (count > 0) return $"Shifts completed {r.ShiftsCompleted} / {Math.Max(1, count - r.FirstShift + 1)}";
            if (gain is { NewBestShift: true }) return $"Shifts completed {r.ShiftsCompleted} (NEW BEST!)";
            if (profile is { BestShift: > 0 }) return $"Shifts completed {r.ShiftsCompleted} (best {profile.BestShift})";
            return $"Shifts completed {r.ShiftsCompleted}";
        }

        /// <summary>
        /// "RUN OVER — quota missed on shift N" / "RUN OVER — the Post Office fell in shift N" / "PRACTICE DONE — all 2 shifts delivered".
        /// </summary>
        public static string ResultsHeadline(ClientWorld world, RunResults r)
        {
            if (RunModes.IsFfa(world.Global.Mode))
                return r.Winner.IsNone
                    ? "Draw — Free-for-All"
                    : $"{PlayerName(world, r.Winner)} wins the Free-for-All";
            int played = r.LastShift - r.FirstShift + 1;
            string span = played == 1 ? $"shift {r.LastShift}" : $"shifts {r.FirstShift}–{r.LastShift}";
            if (r.Outcome == RunOutcome.PostOfficeLost) return $"RUN OVER — the Post Office fell in shift {r.LastShift}";
            if (r.Outcome == RunOutcome.Victory && world.Global.Mode != RunMode.Practice)
            {
                int bonus = Stamped(world, SimWorld.ExitXp(world.Content.Waves, r));
                return $"YOU MADE IT OUT — after {r.LastShift} shifts{(bonus > 0 ? $", +{bonus} XP" : "")}";
            }
            if (r.QuotaWaived && r.ShiftsCompleted < played)
                return $"RUN OVER — {span} played, quota off ({r.ShiftsCompleted} of {played} met)";
            if (r.Outcome == RunOutcome.Victory && world.Global.Mode == RunMode.Practice)
                return $"PRACTICE DONE — all {ShiftCount(world)} shifts delivered";
            return $"RUN OVER — quota missed on shift {r.LastShift}";
        }

        public static string PlayerName(ClientWorld world, EntityId id) =>
            world.Players.TryGetValue(id, out var p) ? p.Name : "a player who left";

        /// <summary>
        /// Progress against the quota during a shift, "quota 1240 / 4237 g"; the coming quota in Prep, "quota
        /// 4237 g"; nothing outside a run. Under the gold on the top plate (UI polish plan item 3).
        /// </summary>
        public static string Quota(in GlobalState g)
        {
            if (RunModes.IsFfa(g.Mode)) return "";
            switch (g.Phase)
            {
                case RunPhase.Lobby:
                case RunPhase.Generating:
                case RunPhase.Results: return "";
                case RunPhase.Prep: return $"quota {Gold(g.Quota)}";
                default: return $"quota {g.ShiftEarnings.ToString(CultureInfo.InvariantCulture)} / {Gold(g.Quota)}";
            }
        }

        /// <summary>The team's gold, the top plate's big number: "4700 g"; empty in Free-for-All.</summary>
        public static string Wallet(in GlobalState g) => RunModes.HasMailEconomy(g.Mode) ? Gold(g.Wallet) : "";

        /// <summary>What the wallet just did, beside it for a moment: "+17 g", "−5 g".</summary>
        public static string EarnPop(int delta) => delta >= 0 ? $"+{Gold(delta)}" : $"−{Gold(-delta)}";

        /// <summary>"3 Letters" / "1 Small Package".</summary>
        public static string CountAndKind(ContentDb content, ItemStack stack) => CountAndKind(Name(content, stack), stack.Count);

        public static string CountAndKind(string name, int count) => count == 1 ? $"1 {name}" : $"{count} {name}s";

        public static string Name(ContentDb content, ItemStack stack) =>
            stack.Kind == StackKind.Mail ? content.MailKinds[stack.DefIndex].Name : content.Items[stack.DefIndex].Name;

        /// <summary>Full description of a stack for tooltips and lists: "3 Letters for 13 Larch Lane".</summary>
        public static string Stack(ClientWorld world, ItemStack stack) =>
            stack.Kind == StackKind.Mail
                ? $"{PriorityPrefix(world, stack)}{(stack.Cursed ? CursedWord + " " : "")}{(stack.Lost ? LostWord + " " : "")}{CountAndKind(world.Content, stack)} for {world.Map.FormatAddress(stack.Address)}"
                : CountAndKind(world.Content, stack);

        public const string PriorityWord = "Priority";

        /// <summary>
        /// Doc 10 §4.3 Forecast Desk, the feed's line as Prep begins: "Forecast, shift 2: ~14 Larch Lane · ~9 Oak
        /// Street · ~6 Elm Row · 2 more streets", the four with most first.
        /// </summary>
        public static string Forecast(ClientWorld world, ForecastEvent e)
        {
            if (e.Streets.Count == 0) return $"Forecast, shift {e.Shift.ToString(CultureInfo.InvariantCulture)}: no mail";
            var parts = new List<string>();
            for (int i = 0; i < e.Streets.Count && i < 4; i++)
            {
                var street = world.Map.GetStreet(e.Streets[i].Street);
                parts.Add($"~{e.Streets[i].Count.ToString(CultureInfo.InvariantCulture)} {street?.Name ?? "a street"}");
            }
            int more = e.Streets.Count - parts.Count;
            if (more > 0) parts.Add(more == 1 ? "1 more street" : $"{more.ToString(CultureInfo.InvariantCulture)} more streets");
            return $"Forecast, shift {e.Shift.ToString(CultureInfo.InvariantCulture)}: {string.Join(" · ", parts)}";
        }

        /// <summary>Doc 10 §4.1 Local Knowledge: the marker's tag and words for the mailbox of the mail in hand ("#13  42 m", "Mail for 13 Larch Lane").</summary>
        public static (string Tag, string Words) MailCompass(ClientWorld world, DestinationDef dest, float metres) =>
            ($"#{dest.Address.Number.ToString(CultureInfo.InvariantCulture)}  {Mathf0(metres)} m", $"Mail for {world.Map.FormatAddress(dest.Address)}");

        private static string Mathf0(float metres) => ((int)MathF.Round(metres)).ToString(CultureInfo.InvariantCulture);

        /// <summary>Doc 10 §4.3: seconds a Priority stack has left to pay its priority value (its soonest piece); 0 when up or not Priority.</summary>
        public static double PrioritySecondsLeft(ClientWorld world, ItemStack stack)
        {
            uint due = stack.PriorityDue;
            return due == 0 ? 0 : Math.Max(0.0, (due - world.ServerTick) / SimConstants.TickRate);
        }

        /// <summary>"Priority 0:42 " before a Priority stack's words, "Priority (late) " once its time is up; else nothing.</summary>
        public static string PriorityPrefix(ClientWorld world, ItemStack stack)
        {
            if (!stack.Priority) return "";
            double left = PrioritySecondsLeft(world, stack);
            return left > 0 ? $"{PriorityWord} {Clock(left)} " : $"{PriorityWord} (late) ";
        }

        /// <summary>Doc 03 §2.2, doc 09 §2.5: shift-deadline timer for a mail stack's soonest piece; false outside active run phases or for non-mail.</summary>
        public static bool TryMailTimer(ClientWorld world, ItemStack stack, out MailTimer timer)
        {
            int deadline = stack.SoonestDeadline;
            if (deadline < 0) { timer = default; return false; }
            return MailDeadline.TryGet(world.Content.Balance, world.Global.Shift, world.Global.Phase, world.PhaseSecondsLeft, deadline, out timer);
        }

        /// <summary>Short bottom-band label for a mail stack's shift deadline: "01:42" while on time or warning, "LATE" once late.</summary>
        public static string MailTimerTag(in MailTimer timer) =>
            timer.State == MailTimerState.Late ? "LATE" : Clock(timer.SecondsLeft);

        /// <summary>
        /// Pure tooltip second line for a mail stack's shift deadline (doc 03 §2.2, doc 09 §2.5):
        /// "Due in 01:42 (end of shift 3)" / "Due in 00:45 - hurry" / "LATE: pays 50%" (or "LATE: pays nothing"
        /// when more than one shift late), with " (2 of 5 late)" when a stack mixes late and on-time pieces.
        /// </summary>
        public static string MailDueLine(in MailTimer timer, int currentShift, int deadlineShift,
            double lateValueRatio, int lateCount = 0, int totalCount = 1)
        {
            if (timer.State == MailTimerState.OnTime)
                return $"Due in {Clock(timer.SecondsLeft)} (end of shift {deadlineShift.ToString(CultureInfo.InvariantCulture)})";
            if (timer.State == MailTimerState.Warning)
                return $"Due in {Clock(timer.SecondsLeft)} - hurry";
            string pay = currentShift == deadlineShift + 1 && lateValueRatio > 0.0
                ? $"LATE: pays {Num(lateValueRatio * 100.0)}%"
                : "LATE: pays nothing";
            if (totalCount > 1 && lateCount > 0 && lateCount < totalCount)
                return $"{pay} ({lateCount.ToString(CultureInfo.InvariantCulture)} of {totalCount.ToString(CultureInfo.InvariantCulture)} late)";
            return pay;
        }

        /// <summary>
        /// Hover tooltip for a grid stack (doc 09 §2.5): <see cref="Stack"/> plus its shift-deadline line while
        /// a shift clock is live; empty for non-mail items.
        /// </summary>
        public static string MailTooltip(ClientWorld world, ItemStack stack)
        {
            if (stack.Kind != StackKind.Mail) return "";
            string head = Stack(world, stack);
            if (!TryMailTimer(world, stack, out var timer)) return head;
            double lateRatio = Math.Clamp(world.LocalStat(Stat.LateValueRatio, (float)world.Content.MailMix.LateValueRatio), 0f, 1f);
            string due = MailDueLine(timer, world.Global.Shift, stack.SoonestDeadline, lateRatio, stack.LateCount(world.Global.Shift), stack.Count);
            return $"{head}\n{due}";
        }

        /// <summary>A line of the Intake manifest: "8 Larch Lane  —  3 Letters", with the stack count when there are several.</summary>
        public static string ManifestRow(ClientWorld world, in ManifestRow row, Func<string, bool>? fits = null)
        {
            string address = world.Map.FormatAddress(row.Address);
            string name = world.Content.MailKinds[row.Kind].Name;
            if (row.Empty) return $"{address}  —  no {name}s left";
            string stacks = row.Stacks > 1 ? $"  ({row.Stacks} stacks)" : "";
            // The 0e940bc playtest: which rows are cursed was only found out once a stack was taken. First in
            // the row, where the list's ellipsis cannot eat it (e36633c: "… 6 Letters (2 stacks) · 1 CU…").
            string flags = (row.Cursed > 0 ? $"{row.Cursed} {CursedWord.ToUpperInvariant()}  ·  " : "") + (row.Lost > 0 ? $"{row.Lost} {LostWord.ToUpperInvariant()}  ·  " : "");
            string full = $"{flags}{address}  —  {CountAndKind(name, row.Items)}{stacks}";
            if (fits == null || fits(full)) return full;
            // Too long for the list (f40acb7: "2 CURSED · 4 Larch Lane — 9 Letters (2 sta…"): closer set, then
            // without the stacks, rather than a word cut in half.
            string tight = flags.Replace("  ·  ", " · ") + $"{address} — {CountAndKind(name, row.Items)}";
            return row.Stacks > 1 && fits(tight + $" ({row.Stacks} stacks)") ? tight + $" ({row.Stacks} stacks)" : tight;
        }

        // --- the fight of the concept video: health, the raid, loot --------------------------------

        /// <summary>"Raider", "Mega Horned Giant"; "Something" for a kind this build does not know.</summary>
        public static string EnemyName(ContentDb content, int kind, bool mega)
        {
            string name = kind >= 0 && kind < content.Enemies.Count ? content.Enemies[kind].Name : "Something";
            return mega ? "Mega " + name : name;
        }

        /// <summary>The number beside the health bar: whole points, and 0 only when down.</summary>
        public static string Health(float hp) => ((int)Math.Ceiling(Math.Max(0f, hp))).ToString(CultureInfo.InvariantCulture);

        /// <summary>The warning of a raid by the first way in, the east end of the first street (doc 05 §3.1's example).</summary>
        public const string RaidWarning = "Raid incoming from the east";

        /// <summary>
        /// Where the raid comes from (doc 05 §3.1 "Raid incoming from the east"): its first way in,
        /// and the second its later pulses come by too; with <paramref name="streets"/> the street
        /// each comes along.
        /// </summary>
        public static string RaidFrom(WorldMap map, int first, int second, bool streets)
        {
            var edges = map.SpawnEdges;
            if (edges.Count == 0) return "the east";
            var a = edges[first >= 0 && first < edges.Count ? first : 0];
            string text = streets ? a.Name : $"the {a.Direction}";
            if (second < 0 || second >= edges.Count || second == a.Index) return text;
            var b = edges[second];
            if (!streets && b.Direction == a.Direction) return text;
            return streets ? $"{text}, later also {b.Name}" : $"{text} and the {b.Direction}";
        }

        /// <summary>The banner's words for the raid on its way: "Raid incoming from the east and the north".</summary>
        public static string RaidIncoming(ClientWorld world) =>
            $"Raid incoming from {RaidFrom(world.Map, world.Global.RaidEdgeA, world.Global.RaidEdgeB, streets: false)}";

        /// <summary>The line across the view while a raid gathers, and when it breaks off.</summary>
        public static string RaidBanner(ClientWorld world) => world.Raid switch
        {
            RaidState.Warning => $"{RaidIncoming(world)}   ·   {Clock(world.RaidSecondsLeft)}",
            RaidState.Fleeing => "The raiders are running for the gate",
            _ => "",
        };

        // --- exits (doc 01 §2.6, doc 05 §3.5) -------------------------------------------------------

        public const string ExitLeaveKey = "[1]", ExitStayKey = "[2]";
        public const string ExitTitle = "THE EXIT IS OPEN";
        public const string ExitStayButton = "Keep playing [2]";

        /// <summary>XP with the stamps' bonus (doc 01 §6), as the server pays it.</summary>
        private static int Stamped(ClientWorld world, int xp)
        {
            int n = 0;
            foreach (var s in world.Content.Stamps)
                if ((world.Global.Stamps & (1 << s.Index)) != 0) n++;
            return (int)Math.Round(xp * (1.0 + n * world.Content.Balance.GetDouble("stampXpBonus")));
        }

        /// <summary>"Cash out: win, +1000 XP [1]".</summary>
        public static string ExitLeaveButton(ClientWorld world)
        {
            int xp = world.QuotaWaived ? 0 : Stamped(world, world.Content.Waves.Exits.XpOf(world.Global.Shift));
            return xp > 0 ? $"Cash out: win, +{xp} XP {ExitLeaveKey}" : $"Cash out: win {ExitLeaveKey}";
        }

        /// <summary>"You: cash out   ·   1 cash out, 0 keep playing, 2 still to vote".</summary>
        public static string ExitVotes(ClientWorld world)
        {
            var g = world.Global;
            int here = 0;
            foreach (var p in world.Players.Values) if (!p.Away) here++;
            int left = Math.Max(0, here - g.VotesLeave - g.VotesStay);
            string mine = world.LocalExitVote switch { ExitVote.Leave => "You: cash out   ·   ", ExitVote.Stay => "You: keep playing   ·   ", _ => "" };
            return $"{mine}{g.VotesLeave} cash out, {g.VotesStay} keep playing{(left > 0 ? $", {left} still to vote" : "")}{(here > 1 ? "   ·   a tie keeps playing" : "")}";
        }

        /// <summary>How long the boss's news stays on the banner, s.</summary>
        public const double BossBannerSeconds = 4.0;

        private static BossDef? BossOf(ClientWorld world, BossEvent e) => world.Content.Waves.Exits.BossOf(e.Shift);

        /// <summary>The banner's line for a few seconds after the boss's news; empty otherwise.</summary>
        public static string BossBanner(ClientWorld world)
        {
            if (world.BossNews is not { } e || world.Global.Phase != RunPhase.Delivery || world.ServerTick - world.BossNewsTick > BossBannerSeconds * SimConstants.TickRate
                || BossOf(world, e) is not { } boss) return "";
            return e.Stage switch
            {
                BossStage.Arrived => $"{boss.Name.ToUpperInvariant()}   ·   beat it before the raid ends",
                BossStage.CalledHelp => "IT CALLS FOR HELP",
                BossStage.Raging => "IT'S ANGRY   ·   faster now",
                BossStage.Felled => "EXIT OPEN",
                _ => "THE EXIT STAYS SHUT",
            };
        }

        public static string BossFeed(ClientWorld world, BossEvent e)
        {
            string name = BossOf(world, e)?.Name ?? "boss";
            return e.Stage switch
            {
                BossStage.Arrived => $"The {name} is here: beat it before the raid ends to open the exit",
                BossStage.CalledHelp => $"The {name} calls for help",
                BossStage.Raging => $"The {name} is angry and faster",
                BossStage.Felled => $"The {name} is beaten: meet the quota and you can leave with a win at Payday",
                _ => $"The {name} got away; the next boss comes in {world.Content.Waves.Exits.EveryShifts} shifts",
            };
        }

        /// <summary>The feed's line in the Prep of an exit shift; empty on another.</summary>
        public static string BossAhead(ClientWorld world) =>
            world.ShiftBoss is { } boss ? $"Boss this shift: the {boss.Name} comes with the raid. Beat it and you can leave with a win" : "";

        /// <summary>The raid's row among the trackers: the countdown, then how many are left.</summary>
        public static string RaidTracker(ClientWorld world)
        {
            switch (world.Raid)
            {
                case RaidState.Warning: return $"Raid in {Clock(world.RaidSecondsLeft)}";
                case RaidState.Active:
                {
                    int marked = world.MarkedEnemies;
                    return marked > 0
                        ? $"Raid   ·   {CountAndKind("raider", world.Enemies.Count)} left   ·   {marked.ToString(CultureInfo.InvariantCulture)} by the alarm"
                        : $"Raid   ·   {CountAndKind("raider", world.Enemies.Count)} left";
                }
                case RaidState.Fleeing: return "Raid   ·   fleeing";
                default: return "";
            }
        }

        /// <summary>While the local player is down: how long until they stand up at the Post Office (or respawn in FFA).</summary>
        public static string Down(ClientWorld world)
        {
            if (!world.HasLocal || !world.Local.Dead) return "";
            int s = (int)Math.Ceiling(world.RespawnSecondsLeft);
            if (RunModes.IsFfa(world.Global.Mode))
                return s > 0 ? $"KNOCKED OUT{Dot}back in {s.ToString(CultureInfo.InvariantCulture)}" : "KNOCKED OUT";
            return s > 0 ? $"DOWN   ·   back on your feet in {s}" : "DOWN";
        }

        /// <summary>
        /// Just back on their feet in a fight: how long nothing can touch the local player. Past the
        /// seconds it is the yard that keeps them, for as long as they stay in it with raiders about.
        /// </summary>
        public static string Protected(ClientWorld world)
        {
            if (!world.LocalProtected) return "";
            int s = (int)Math.Ceiling(world.ProtectedSecondsLeft);
            if (RunModes.IsFfa(world.Global.Mode)) return s > 0 ? $"PROTECTED   ·   {s} s" : "PROTECTED";
            if (s > 0) return $"PROTECTED   ·   {s} s, or until you hit a raider";
            return world.LocalAtPark ? "PROTECTED at the mailbox   ·   until you walk off or hit a raider" : "PROTECTED in the yard   ·   until you leave it or hit a raider";
        }

        /// <summary>The name over a carrier's head; one who has lost their connection is marked as long as they may come back.</summary>
        public static string NameTag(ClientPlayer player) => player.Away ? $"{player.Name} (away)" : player.Name;

        /// <summary>The event feed's line when a carrier loses their connection during a run (doc 06 §6).</summary>
        public static string WentAway(ClientWorld world, ClientPlayer player)
        {
            double left = SimConstants.TicksToSeconds((long)player.AwayUntilTick - (long)Math.Floor(world.ServerTick));
            // To the nearest second: the tick the client reckons with is an estimate, and 02:01 of two minutes is wrong.
            return $"{player.Name} lost the connection — {Clock(Math.Round(Math.Max(0.0, left)))} to come back";
        }

        /// <summary>"your bag", "Cass's bag"; "an unclaimed bag" once whoever dropped it has left.</summary>
        public static string BagName(ClientWorld world, EntityId owner)
        {
            if (!owner.IsNone && owner == world.LocalId) return "your bag";
            return world.Players.TryGetValue(owner, out var p) ? $"{p.Name}'s bag" : "an unclaimed bag";
        }

        /// <summary>The title over an open container: a bag is named after whoever dropped it.</summary>
        public static string ContainerTitle(ClientWorld world, GridContainer container) =>
            world.Bags.TryGetValue(container.Id, out var bag) ? Capitalised(BagName(world, bag.Owner)) : ContainerTitle(container.Def);

        /// <summary>The tracker row while the local player's bag lies in the world: how long it will.</summary>
        public static string BagTracker(ClientWorld world)
        {
            var bag = world.LocalBag;
            return bag == null ? "" : $"Your bag   ·   gone in {Clock(world.BagSecondsLeft(bag))}";
        }

        public static string Capitalised(string text) =>
            text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

        // --- perk pickups, HUD toast (doc 09 §2.10) and the perks of the run ----------------------

        /// <summary>The key that selects a shop tile or recipe: "[1]".</summary>
        public static string CardKey(int card) => card == 9 ? "[0]" : card == 10 ? "[-]" : card == 11 ? "[=]" : $"[{(card + 1).ToString(CultureInfo.InvariantCulture)}]";

        /// <summary>Results screen key to replay the same seed ([R]).</summary>
        public const string PlayAgainKey = RotateKey;

        /// <summary>Rarity name in title case ("Common", "Uncommon", "Rare").</summary>
        public static string RarityName(PerkRarity rarity) => rarity switch
        {
            PerkRarity.Uncommon => "Uncommon",
            PerkRarity.Rare => "Rare",
            _ => "Common",
        };

        /// <summary>Floating 3D label above a concrete perk pickup on the ground.</summary>
        public static string PerkDropLabel(PerkDef perk) =>
            perk.Team
                ? $"TEAM · {perk.Rarity.ToString().ToUpperInvariant()} · {perk.Name}"
                : $"{perk.Rarity.ToString().ToUpperInvariant()} · {perk.Name}";

        /// <summary>Floating 3D label above a Perk choice pickup on the ground (rarity only, never a concrete perk name).</summary>
        public static string PerkChoiceDropLabel(PerkRarity rarity) =>
            $"{rarity.ToString().ToUpperInvariant()} PERK";

        /// <summary>Floating 3D label above any ground perk drop.</summary>
        public static string PerkDropLabel(ClientPerkDrop drop) =>
            drop.IsChoice ? PerkChoiceDropLabel(drop.Rarity) : PerkDropLabel(drop.Perk!);

        /// <summary>Header title of the Perk choice chooser panel ("CHOOSE RARE PERK").</summary>
        public static string PerkChooserTitle(PerkRarity rarity) =>
            $"CHOOSE {rarity.ToString().ToUpperInvariant()} PERK";

        /// <summary>Subtitle of the Perk choice chooser panel showing eligible count and distinct personal perk cap progress.</summary>
        public static string PerkChooserSubtitle(ClientWorld world, int eligibleCount) =>
            $"{(eligibleCount == 1 ? "1 eligible perk" : $"{eligibleCount.ToString(CultureInfo.InvariantCulture)} eligible perks")}{Dot}Personal {PerkDef.DistinctCount(world.LocalPerks).ToString(CultureInfo.InvariantCulture)}/{world.Content.Balance.GetInt("personalPerkCap").ToString(CultureInfo.InvariantCulture)}";

        /// <summary>Footer controls hint for the Perk choice chooser panel.</summary>
        public const string PerkChooserKeys = "[Up/Down] select  ·  [Enter / Click] take  ·  [Esc] cancel";

        /// <summary>Scope and stack badge for a perk row in the chooser ("Team (3/100)", "Team", "Personal (1/100)", or "Personal").</summary>
        public static string PerkChooserScopeTag(ClientWorld world, PerkDef perk)
        {
            if (perk.Team)
            {
                if (perk.MaxStacks > 1)
                {
                    int held = perk.StacksIn(world.TeamPerks);
                    return $"Team ({held.ToString(CultureInfo.InvariantCulture)}/{perk.MaxStacks.ToString(CultureInfo.InvariantCulture)})";
                }
                return "Team";
            }
            if (perk.MaxStacks > 1)
            {
                int held = perk.StacksIn(world.LocalPerks);
                return $"Personal ({held.ToString(CultureInfo.InvariantCulture)}/{perk.MaxStacks.ToString(CultureInfo.InvariantCulture)})";
            }
            return "Personal";
        }

        /// <summary>HUD toast headline broadcast on perk pickup ("Dana picked up Rare: Postal Sprint" / "Team perk: Express Lane x2 — Uncommon (Dana)").</summary>
        public static string PerkToastHeadline(ClientWorld world, EntityId player, PerkDef perk)
        {
            string who = world.Players.TryGetValue(player, out var p) ? p.Name : "Someone";
            string rarity = RarityName(perk.Rarity);
            int stacks = perk.Team
                ? perk.StacksIn(world.TeamPerks)
                : world.Players.TryGetValue(player, out var holder) ? perk.StacksIn(holder.Perks) : 1;
            string stackTag = stacks > 1 ? $" {Count(stacks)}" : "";
            return perk.Team
                ? $"Team perk: {perk.Name}{stackTag} — {rarity} ({who})"
                : $"{who} picked up {rarity}: {perk.Name}{stackTag}";
        }

        /// <summary>HUD notice when a perk drop or Perk choice confirm is refused.</summary>
        public static string PerkRefused(ClientWorld world, PerkDef? perk, OpResult reason)
        {
            int cap = world.Content.Balance.GetInt("personalPerkCap");
            if (perk == null)
            {
                return reason switch
                {
                    OpResult.UnknownEntry => "Perk drop is already gone",
                    OpResult.OutOfRange => "Move closer to the perk drop",
                    OpResult.Dead => "Cannot take a perk while down",
                    OpResult.WrongPhase => "Cannot take a perk right now",
                    OpResult.TooFast => "Perk drop is still settling",
                    OpResult.PerkCapped => $"Personal perk cap ({cap}/{cap}) — no eligible perks of this rarity",
                    OpResult.PerkMaxed => "All perks of this rarity are maxed — left for teammates",
                    OpResult.PerkExcluded => "All perks of this rarity conflict with active perks",
                    OpResult.PerkTaken => "Team already has all perks of this rarity",
                    OpResult.RankTooLow => "No perks of this rarity unlocked at the host's Postal Rank",
                    OpResult.NeedsBlueprint => "No perks of this rarity available — missing blueprint",
                    _ => "No eligible perks of this rarity — drop left on the ground",
                };
            }
            return reason switch
            {
                OpResult.PerkCapped => $"Personal perk cap ({cap}/{cap}) — {perk.Name} left for teammates",
                OpResult.PerkMaxed => perk.Team
                    ? $"Team already maxed {perk.Name}"
                    : $"Already maxed {perk.Name} — left for teammates",
                OpResult.PerkExcluded => HeldConflict(world, perk) is { } with
                    ? $"Conflicts with {with.Name} — {perk.Name} left for teammates"
                    : $"Conflicts with an active perk — {perk.Name} left for teammates",
                OpResult.PerkTaken => $"Team already has {perk.Name}",
                OpResult.UnknownEntry => "Perk drop is already gone",
                OpResult.OutOfRange => $"Move closer to take {perk.Name}",
                OpResult.Dead => "Cannot take a perk while down",
                OpResult.RankTooLow => $"{perk.Name} needs a higher host Postal Rank",
                OpResult.NeedsBlueprint => $"{perk.Name} needs a blueprint first",
                _ => $"Cannot take {perk.Name}",
            };
        }

        /// <summary>The perk already in the run that keeps <paramref name="perk"/> from the local player.</summary>
        private static PerkDef? HeldConflict(ClientWorld world, PerkDef perk)
        {
            foreach (var held in world.TeamPerks)
                if (perk.ConflictsWith(held)) return held;
            foreach (var held in world.LocalPerks)
                if (perk.ConflictsWith(held)) return held;
            if (!perk.Team) return null;
            foreach (var p in world.Players.Values)
                foreach (var held in p.Perks)
                    if (perk.ConflictsWith(held)) return held;
            return null;
        }

        /// <summary>The perks of the run so far: "Team: Union Rep   ·   You: Long Legs x2"; empty while there are none.</summary>
        public static string Perks(ClientWorld world)
        {
            string team = PerkNames(world.TeamPerks), own = PerkNames(world.LocalPerks);
            if (team.Length > 0 && own.Length > 0) return $"Team: {team}   ·   You: {own}";
            return team.Length > 0 ? $"Team: {team}" : own.Length > 0 ? $"You: {own}" : "";
        }

        /// <summary>The tracker row of the run's perks: how many the team holds and how many are the local player's own.</summary>
        public static string PerkTracker(ClientWorld world)
        {
            int team = world.TeamPerks.Count, own = world.LocalPerks.Count;
            if (team + own == 0) return "";
            return $"Perks   ·   team {team}   ·   yours {own}";
        }

        /// <summary>Names in the order they were taken, a stacked perk once with its count.</summary>
        private static string PerkNames(IReadOnlyList<PerkDef> perks)
        {
            string names = "";
            for (int i = 0; i < perks.Count; i++)
            {
                var perk = perks[i];
                bool seen = false;
                for (int j = 0; j < i && !seen; j++) seen = ReferenceEquals(perks[j], perk);
                if (seen) continue;
                int stacks = perk.StacksIn(perks);
                names += (names.Length > 0 ? ", " : "") + (stacks > 1 ? $"{perk.Name} {Count(stacks)}" : perk.Name);
            }
            return names;
        }

        /// <summary>The event feed's line for a perk picked up.</summary>
        public static string PerkPicked(ClientWorld world, EntityId player, PerkDef perk)
        {
            bool me = player == world.LocalId;
            string who = me ? "You" : world.Players.TryGetValue(player, out var p) ? p.Name : "Someone";
            string rarity = RarityName(perk.Rarity);
            int stacks = perk.Team
                ? perk.StacksIn(world.TeamPerks)
                : world.Players.TryGetValue(player, out var holder) ? perk.StacksIn(holder.Perks) : 1;
            string stackTag = stacks > 1 ? $" {Count(stacks)}" : "";
            return perk.Team ? $"{who} picked up team perk {perk.Name}{stackTag} ({rarity})" : $"{who} picked up {rarity}: {perk.Name}{stackTag}";
        }

        // --- hot reload (doc 07 §6: F6 in a debug build) ---------------------------------------------

        public const string HotReloadNotHost = "Content reload is the host's (F6)";
        public const string HotReloadWithGuests = "Content not reloaded: guests are in the game, their content could not follow";

        public static string HotReloaded(ContentDb content) => $"Content reloaded · hash {content.ContentHash:x8}";

        /// <summary>The first thing in the way, and how many more there are (the log has them all).</summary>
        public static string HotReloadRefused(IReadOnlyList<string> problems)
        {
            string first = problems.Count > 0 ? problems[0] : "unknown";
            return problems.Count > 1 ? $"Content not reloaded: {first} (+{problems.Count - 1} more)" : $"Content not reloaded: {first}";
        }

        // --- the shop (doc 09 §2.8) and what is used from the hand ---------------------------------

        public const string UseKey = "[Q]";
        public const string SpecialWord = "SPECIAL";

        /// <summary>Over the cards: whose money it is, and how much of it there is.</summary>
        public static string ShopTitle(ClientWorld world) => $"SHOP   ·   team wallet {Gold(world.Global.Wallet)}";

        /// <summary>"80 g"; a special says so, and what it was before.</summary>
        public static string ShopPriceLine(ClientWorld world, ShopItemDef def)
        {
            int price = world.ShopPrice(def);
            if (!world.IsSpecial(def)) return Gold(price);
            return price < def.Price ? $"{SpecialWord}   ·   {Gold(price)}  (was {Gold(def.Price)})" : $"{SpecialWord}   ·   {Gold(price)}";
        }

        /// <summary>What has become of a card: on its way, or why it is not to be had; a blueprint says whose it will be.</summary>
        public static string ShopNote(ClientWorld world, ShopItemDef def)
        {
            if (world.IsBuying(def)) return "On its way";
            switch (world.ShopState(def))
            {
                case OpResult.ShopLocked: return $"From shift {def.FromShift}";
                case OpResult.AlreadyOwned: return def.Kind == ShopKind.Backpack ? "Equipped" : def.OncePerShift ? "Bought this shift" : "The team owns it";
                case OpResult.FullHealth: return "The Post Office is unhurt";
                case OpResult.CantAfford: return "Not enough gold";
                case OpResult.DoesNotFit: return "No room in your pockets";
                case OpResult.WrongPhase: return def.Service == ShopService.Forecast && world.ShopServes ? "No shift left to forecast" : "The counter is closed";
            }
            if (def.Kind == ShopKind.Vehicle) return "Parked by the counter";
            if (def.OncePerShift) return "Once a shift, for the whole team";
            return def.OncePerRun ? "Once per run, for the whole team" : "";
        }

        /// <summary>The lines of a card from the top: key and name, price, what it is, and the note (empty if none); a tile's tooltip says them.</summary>
        public static string[] ShopCard(ClientWorld world, ShopItemDef def, int place)
        {
            return new[]
            {
                $"{CardKey(place)}  {def.Name}",
                ShopPriceLine(world, def),
                def.Description,
                ShopNote(world, def),
            };
        }

        // --- the shop's tiles (UI polish plan item 6; ref Webfishing, DRG) ----------------------------

        /// <summary>The counter's sections, top to bottom.</summary>
        public enum ShopSection { Supplies, Tools, Vehicles, Blueprints }

        public static readonly string[] ShopSectionNames = { "SUPPLIES", "TOOLS", "VEHICLES", "BLUEPRINTS" };

        public static ShopSection ShopSectionOf(ShopItemDef def) =>
            def.Kind == ShopKind.Vehicle ? ShopSection.Vehicles
            : def.Kind == ShopKind.Blueprint ? ShopSection.Blueprints
            : def.Kind == ShopKind.Backpack || (def.Item != null && def.Item.IsTool) ? ShopSection.Tools
            : ShopSection.Supplies;

        /// <summary>The shelf's places in section order, each section in shelf order (the key of a card stays its place).</summary>
        public static List<int>[] ShopSections(IReadOnlyList<ShopItemDef> shelf)
        {
            var sections = new List<int>[ShopSectionNames.Length];
            for (int i = 0; i < sections.Length; i++) sections[i] = new List<int>();
            for (int i = 0; i < shelf.Count; i++) sections[(int)ShopSectionOf(shelf[i])].Add(i);
            return sections;
        }

        /// <summary>What a tile is called: the section says "Blueprint", the badge the count ("Planks ×20" is "Planks").</summary>
        public static string ShopTileName(ShopItemDef def)
        {
            string name = def.Name;
            if (name.StartsWith("Blueprint: ", StringComparison.Ordinal)) name = name.Substring(11);
            else if (name.EndsWith(" Blueprint", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 10);
            // A tile has room for two short words: "Emergency PO Repair" is the PO Repair there.
            else if (name.StartsWith("Emergency ", StringComparison.Ordinal)) name = name.Substring(10);
            int times = name.LastIndexOf(" ×", StringComparison.Ordinal);
            return times > 0 ? name.Substring(0, times) : name;
        }

        /// <summary>The count badge, "×20"; empty for one.</summary>
        public static string ShopCountBadge(ShopItemDef def) => def.Kind != ShopKind.Service && def.Count > 1 ? "×" + def.Count.ToString(CultureInfo.InvariantCulture) : "";

        /// <summary>A letter-mark until there are icons: the initials of two words ("Repair Hammer" RH), else two letters ("Axe" Ax).</summary>
        public static string Monogram(string name)
        {
            var words = name.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return "?";
            if (words.Length > 1 && char.IsLetter(words[1][0])) return char.ToUpperInvariant(words[0][0]).ToString() + char.ToUpperInvariant(words[1][0]);
            string w = words[0];
            return w.Length == 1 ? w.ToUpperInvariant() : char.ToUpperInvariant(w[0]).ToString() + char.ToLowerInvariant(w[1]);
        }

        /// <summary>A tile's price chip: what it costs this shift.</summary>
        public static string ShopChip(ClientWorld world, ShopItemDef def) => Gold(world.ShopPrice(def));

        /// <summary>A special's old price, struck through beside the chip; empty when it is not cheaper.</summary>
        public static string ShopWasPrice(ClientWorld world, ShopItemDef def) =>
            world.IsSpecial(def) && world.ShopPrice(def) < def.Price ? Gold(def.Price) : "";

        /// <summary>The small tag on a tile: what stands in the way in a word or two ("OWNED", "SHIFT 3"); the chip's red says "not enough gold".</summary>
        public static string ShopTag(ClientWorld world, ShopItemDef def)
        {
            if (world.IsBuying(def)) return "ON ITS WAY";
            switch (world.ShopState(def))
            {
                case OpResult.ShopLocked: return "SHIFT " + def.FromShift.ToString(CultureInfo.InvariantCulture);
                case OpResult.AlreadyOwned: return def.Kind == ShopKind.Backpack ? "EQUIPPED" : def.OncePerShift ? "BOUGHT" : "OWNED";
                case OpResult.FullHealth: return "UNHURT";
                case OpResult.DoesNotFit: return "NO ROOM";
                case OpResult.WrongPhase: return def.Service == ShopService.Forecast && world.ShopServes ? "LAST SHIFT" : "CLOSED";
                case OpResult.NeedsBlueprint: return "NEEDS BLUEPRINT";
            }
            if (world.IsSpecial(def)) return SpecialWord;
            return def.OncePerRun ? "ONCE A RUN" : def.OncePerShift ? "ONCE A SHIFT" : "";
        }

        /// <summary>A tile's lines for the smoke, top down: key and name, the chip (and the struck price), the tag.</summary>
        public static string[] ShopTile(ClientWorld world, ShopItemDef def, int place)
        {
            string key = place < 12 ? CardKey(place) + "  " : "";
            string count = ShopCountBadge(def);
            string was = ShopWasPrice(world, def);
            return new[]
            {
                key + ShopTileName(def) + (count.Length > 0 ? "  " + count : ""),
                ShopChip(world, def) + (was.Length > 0 ? $"  (was {was})" : ""),
                ShopTag(world, def),
            };
        }

        /// <summary>The hover tooltip of a tile: its whole name, what it is, the note.</summary>
        public static string ShopTooltip(ClientWorld world, ShopItemDef def)
        {
            string note = ShopNote(world, def);
            return def.Name + (def.Description.Length > 0 ? "\n" + def.Description : "") + (note.Length > 0 ? "\n" + note : "");
        }

        /// <summary>Under the cards: how to buy, how to sell, how to leave.</summary>
        /// <summary>The shop key (doc 09 §4 has none, and B is Build mode there): C, for the counter.</summary>
        public const string ShopKey = "[C]";
        /// <summary>The jump key gets off a vehicle (a bike does not jump).</summary>
        public const string GetOffKey = "[Space]";
        public const string ShopHint = "A number key or a click buys   ·   click a stack of yours to sell it   ·   " + ShopKey + " or [Esc] closes";

        /// <summary>Everything the shop panel says, top to bottom, for the smoke; empty while its cards are not up.</summary>
        public static string ShopText(ClientWorld world)
        {
            if (!world.ShopOpen) return "";
            var lines = new List<string> { ShopTitle(world) };
            var shelf = world.ShopShelf;
            var sections = ShopSections(shelf);
            for (int k = 0; k < sections.Length; k++)
            {
                if (sections[k].Count == 0) continue;
                lines.Add(ShopSectionNames[k]);
                foreach (int i in sections[k])
                    foreach (string line in ShopTile(world, shelf[i], i))
                        if (line.Length > 0) lines.Add(line);
            }
            lines.Add(ShopHint);
            return string.Join("\n", lines);
        }

        /// <summary>Why the counter, or the hand, did not do what was asked.</summary>
        public static string ShopRefused(OpResult result, ShopItemDef? def = null) => result switch
        {
            OpResult.CantAfford => "Not enough gold in the wallet",
            OpResult.DoesNotFit => "No room in your pockets",
            OpResult.ShopLocked => "The shop does not sell that yet",
            OpResult.AlreadyOwned => def?.Kind == ShopKind.Backpack ? "You already have a backpack" : "The team owns it already",
            OpResult.NoParking => "No room to park it by the counter",
            OpResult.WrongPhase => "The counter is closed",
            OpResult.OutOfRange => "Too far from the counter",
            OpResult.NotSellable => "The shop does not buy that",
            OpResult.FullHealth => "You are at full health",
            OpResult.NotUsable => "That is not something to use",
            OpResult.Dead => "Not while you are down",
            OpResult.RateLimited => "Too fast — slow down",
            _ => "That cannot be done now",
        };

        /// <summary>The event feed's line for a purchase: the money was everybody's.</summary>
        public static string ShopBought(ClientWorld world, EntityId player, ShopItemDef def, int price)
        {
            bool me = player == world.LocalId;
            string who = me ? "You" : world.Players.TryGetValue(player, out var p) ? p.Name : "Someone";
            // A grant (the smoke, a test) costs nothing: it was given, not bought.
            if (price == 0) return me ? $"You were given {def.Name}" : $"{who} was given {def.Name}";
            string what = def.Service == ShopService.PostOfficeRepair ? $"   ·   the Post Office +{def.Count.ToString(CultureInfo.InvariantCulture)} HP" : "";
            return $"{who} bought {def.Name}  -{Gold(price)}{what}";
        }

        /// <summary>The event feed's line for a sale.</summary>
        public static string ShopSold(ClientWorld world, EntityId player, int item, int count, int paid)
        {
            bool me = player == world.LocalId;
            string who = me ? "You" : world.Players.TryGetValue(player, out var p) ? p.Name : "Someone";
            string what = CountAndKind(item >= 0 && item < world.Content.Items.Count ? world.Content.Items[item].Name : "item", count);
            return $"{who} sold {what}  +{Gold(paid)}";
        }

        // --- harvesting (doc 02 §3.9) -----------------------------------------------------------

        /// <summary>The tool that gets the most out of a node; null where none is made for it.</summary>
        public static ItemDef? HarvestTool(ContentDb content, NodeDef node)
        {
            foreach (var item in content.Items)
                if (item.HarvestsResource(node.Resource)) return item;
            return null;
        }

        /// <summary>"an Axe", "a Pickaxe".</summary>
        public static string WithArticle(string name) =>
            name.Length > 0 && "AEIOUaeiou".IndexOf(name[0]) >= 0 ? $"an {name}" : $"a {name}";

        /// <summary>The event feed's line for what a carrier has got out of the land, hit after hit.</summary>
        public static string Gathered(ClientWorld world, EntityId player, int item, int count)
        {
            bool me = player == world.LocalId;
            string who = me ? "You" : world.Players.TryGetValue(player, out var p) ? p.Name : "Someone";
            string what = item >= 0 && item < world.Content.Items.Count ? world.Content.Items[item].Name : "item";
            return $"{who} gathered {what} {Count(count)}";
        }

        /// <summary>Why a swing at a node came to nothing, where the prompt had not said so already.</summary>
        public static string HarvestRefused(OpResult result) => result switch
        {
            OpResult.NeedsTool => "That takes a tool in the hand",
            OpResult.Depleted => "There is nothing left of it",
            OpResult.DoesNotFit => "No room in your pockets",
            OpResult.WrongPhase => "Not now: the land is worked in Prep and during Delivery",
            OpResult.OutOfRange => "Too far away",
            OpResult.Dead => "Not while you are down",
            _ => "",
        };

        // --- building by hand (doc 04 §1, doc 09 §2.7) --------------------------------------------

        /// <summary>A chest of the map, or one the carriers built.</summary>
        private static string ChestTitle(in InteractPrompt p) =>
            p.Chest != null ? ContainerTitle(p.Chest.Container) : p.Built?.Def.IsPump == true ? p.Built.Def.Name : p.Built?.Def.Container != null ? ContainerTitle(p.Built.Def.Container) : "Chest";

        /// <summary>The keys of Build mode, over the hotbar while it is up.</summary>
        public const string BuildKeys = "[LMB] build / drag  [R] turn  [wheel] tier  [hold RMB] remove  [Q] pick  [B] done";

        /// <summary>Hint line near the recipe bar pointing to the full Build catalog (doc 09 §2.7).</summary>
        public const string BuildCatalogBarHint = "[Tab] all buildings";
        public const string FfaBuildCatalogBarHint = FfaInventoryKey + " all buildings";
        public static string BuildCatalogBarHintFor(ClientWorld? world) => IsFfaMatchPhase(world) ? FfaBuildCatalogBarHint : BuildCatalogBarHint;

        /// <summary>Short header hint inside the Build catalog screen.</summary>
        public const string BuildCatalogKeys = "[Click / Enter] select  ·  [1-0] quick pick  ·  [Tab / Esc] close  ·  [B] exit build";
        public const string FfaBuildCatalogKeys = "[Click / Enter] select  ·  [1-0] quick pick  ·  [I / Esc] close  ·  [B] exit build";
        public static string BuildCatalogKeysFor(ClientWorld? world) => IsFfaMatchPhase(world) ? FfaBuildCatalogKeys : BuildCatalogKeys;

        /// <summary>State line on a Build catalog card for <paramref name="state"/> from <see cref="ClientWorld.RecipeState"/>.</summary>
        public static string CatalogState(RecipeDef recipe, OpResult state) => state switch
        {
            OpResult.Ok => "Ready",
            OpResult.MissingMaterials => "Missing materials",
            OpResult.NeedsBlueprint => recipe.Blueprint != null ? $"Needs blueprint: {BlueprintShortName(recipe.Blueprint.Name)}" : "Needs blueprint",
            OpResult.RecipeLocked => $"Unlocks at shift {recipe.UnlockShift.ToString(CultureInfo.InvariantCulture)}",
            OpResult.WrongPhase => "Build in Prep or Delivery",
            OpResult.Dead => "Unavailable while down",
            _ => "Unavailable",
        };

        /// <summary>A blueprint's name without its "Blueprint: " prefix ("Blueprint: Motor Pool" -> "Motor Pool"), so a card's state line fits.</summary>
        public static string BlueprintShortName(string name)
        {
            const string prefix = "Blueprint: ";
            return name.StartsWith(prefix, StringComparison.Ordinal) ? name.Substring(prefix.Length) : name;
        }

        /// <summary>Short description for a building in the Build catalog footer and tooltip, composed from its def data.</summary>
        public static string BuildingDescription(BuildingDef def)
        {
            string size = BuildCatalog.Footprint(def);
            string hp = def.Hp.ToString(CultureInfo.InvariantCulture);
            switch (def.Behaviour)
            {
                case BuildingBehaviour.Wall:
                    if (def.WallBreakerResist > 0f)
                        return $"Heavy wall resisting {Num(def.WallBreakerResist * 100.0)}% of Wall Breaker blasts. Drag to lay a line. {size}, {hp} HP.";
                    return $"{def.Name} that blocks raiders. Drag to lay a line. {size}, {hp} HP.";
                case BuildingBehaviour.Gate:
                    return $"Palisade gate that swings open for carriers while blocking raiders. {size}, {hp} HP.";
                case BuildingBehaviour.Spikes:
                    return $"Low ground trap dealing {Num(def.DamagePerSecond)} dmg/s to raiders walking over it. {size}, {hp} HP.";
                case BuildingBehaviour.Alarm:
                    return $"Extends raid warning by {Num(def.WarningBonusSeconds)} s and marks raiders within {Num(def.RevealRadius)} m. {size}, {hp} HP.";
                case BuildingBehaviour.Turret:
                    return $"Fires {Num(def.ShotDamage)} dmg every {Num(def.ShotSeconds)} s up to {Num(def.ShotRange)} m; operate for {Num(def.OperatedRate)}× fire rate. {size}, {hp} HP.";
                case BuildingBehaviour.Belt:
                    if (def.Ramp)
                        return $"Sloped conveyor ramp between ground and elevated levels ({Num(def.Speed)} m/s). {size}, {hp} HP.";
                    if (def.Level > 0)
                        return $"Overhead conveyor belt that crosses streets ({Num(def.Speed)} m/s). Drag to lay a line. {size}, {hp} HP.";
                    return $"Conveyor belt moving mail at {Num(def.Speed)} m/s. Drag to lay a line. {size}, {hp} HP.";
                case BuildingBehaviour.Splitter:
                    return $"Splits one belt into up to 3 outputs with optional kind filters ({Num(def.Speed)} m/s). {size}, {hp} HP.";
                case BuildingBehaviour.Merger:
                    return $"Merges up to 3 incoming belts onto one output ({Num(def.Speed)} m/s). {size}, {hp} HP.";
                case BuildingBehaviour.Sorter:
                    return $"Routes mail to 3 filtered outputs plus overflow ({Num(def.Throughput)}/s, buffer {def.BufferSize.ToString(CultureInfo.InvariantCulture)}). {size}, {hp} HP.";
                case BuildingBehaviour.Inserter:
                    return $"Moves mail between belts, storage, and mailboxes across {def.Reach.ToString(CultureInfo.InvariantCulture)} {(def.Reach == 1 ? "tile" : "tiles")} ({Num(def.Rate)}/s). {size}, {hp} HP.";
                case BuildingBehaviour.Pipe:
                    return def.PipeRole switch
                    {
                        PipeRole.Underground => $"Buried pneumatic pipe running under streets and traffic. Drag to lay a line. {size}, {hp} HP.",
                        PipeRole.Junction => $"Four-way pneumatic pipe hub for corners, tees, and branches. {size}, {hp} HP.",
                        PipeRole.Inlet => $"Feeds mail from belts, inserters, or the Intake into a pneumatic pipe. {size}, {hp} HP.",
                        PipeRole.Outlet => $"Unloads pneumatic pipe capsules with optional address or kind filters. {size}, {hp} HP.",
                        _ => $"Pneumatic tube sending mail capsules at high speed. Drag to lay a line. {size}, {hp} HP.",
                    };
                case BuildingBehaviour.Container:
                {
                    string grid = def.Container != null
                        ? $"{def.Container.Cols.ToString(CultureInfo.InvariantCulture)}×{def.Container.Rows.ToString(CultureInfo.InvariantCulture)} grid"
                        : "storage";
                    if (def.Container != null && def.Container.BeltAccess != "none")
                        return $"Large storage depot ({grid}) with belt connections on any side. {size}, {hp} HP.";
                    return $"Storage chest ({grid}) for mail and materials. {size}, {hp} HP.";
                }
                case BuildingBehaviour.VehicleDepot:
                    return $"Truck bay with rear belt loading and a {def.RouteStops.ToString(CultureInfo.InvariantCulture)}-stop Route Console for hired drivers. {size}, {hp} HP.";
                case BuildingBehaviour.Pier:
                    return $"Wooden deck over shallow water built out from shore for mooring boats. {size}, {hp} HP.";
                case BuildingBehaviour.Boat:
                    return def.Vehicle != null && def.Vehicle.Description.Length > 0
                        ? $"{def.Vehicle.Description} {size}."
                        : $"Places a boat directly onto water. {size}, {hp} HP.";
                case BuildingBehaviour.Port:
                    return $"Coastal quay and bay for Motor Boats with a {def.RouteStops.ToString(CultureInfo.InvariantCulture)}-stop Route Console. {size}, {hp} HP.";
                case BuildingBehaviour.Pump:
                {
                    string tank = def.Container != null
                        ? $"{def.Container.Cols.ToString(CultureInfo.InvariantCulture)}×{def.Container.Rows.ToString(CultureInfo.InvariantCulture)} tank"
                        : "tank";
                    return $"Built on an oil seep; fills 1 Oil Can every {Num(def.CycleSeconds)} s into its {tank}. {size}, {hp} HP.";
                }
                default:
                    return $"{def.Name}. {size}, {hp} HP.";
            }
        }

        /// <summary>Hover tooltip for a Build catalog card: name, footprint, description, cost, and state.</summary>
        public static string CatalogTooltip(ClientWorld world, RecipeDef recipe)
        {
            var def = recipe.Building;
            string state = CatalogState(recipe, world.RecipeState(recipe));
            return $"{def.Name} ({BuildCatalog.Footprint(def)})\n{BuildingDescription(def)}\nCost: {BuildCatalog.CardCost(world, recipe)}  ·  {state}";
        }

        /// <summary>The name and materials of a recipe card past which it names only two materials.</summary>
        public const int RecipeCardChars = 38;

        /// <summary>A recipe on the bar: "[1] Wooden Wall · Log x3"; one of a group says which of how many the wheel is on: "[7] Fast Belt 2/2 · …".</summary>
        public static string RecipeCard(RecipeDef recipe, int key, IReadOnlyList<RecipeDef>? group = null)
        {
            string of = "";
            if (group != null && group.Count > 1)
            {
                int at = 0;
                for (int i = 0; i < group.Count; i++) if (group[i] == recipe) at = i;
                of = $" {(at + 1).ToString(CultureInfo.InvariantCulture)}/{group.Count.ToString(CultureInfo.InvariantCulture)}";
            }
            // Tight: two cards stand side by side in the bar's width (Hud.RecipeCardWidth); a recipe
            // of three materials names two and how many more (the prompt names them all).
            string inputs = Inputs(recipe.Inputs, 1.0);
            if (recipe.Inputs.Count > 2 && recipe.Building.Name.Length + inputs.Length > RecipeCardChars)
            {
                var two = new List<RecipeInput> { recipe.Inputs[0], recipe.Inputs[1] };
                inputs = $"{Inputs(two, 1.0)} +{(recipe.Inputs.Count - 2).ToString(CultureInfo.InvariantCulture)}";
            }
            return $"[{KeyName(key)}] {recipe.Building.Name}{of} · {inputs}";
        }

        // --- the filters of sorters and splitters (doc 04 §2.3, §2.4, doc 09 §2.7) -------------------

        /// <summary>In Build mode, at what has filters: the key that puts them up.</summary>
        public static string FiltersNote(Construct built) => built.Def.HasConsole ? "   ·   [E] route console" : built.Def.FilterOutputs > 0 ? "   ·   [E] filters" : "";

        public const string FilterHint = "A number key or a click: the next filter   ·   right click: back   ·   [E] or [Esc] close";
        public const string HousePickerHint = "[1-6] or click: choose   ·   [0] / right click / [Esc]: back   ·   [-] / [=]: page";

        /// <summary>The hint under the cards: a depot's console says its stops are stepped as filters are.</summary>
        public static string FilterHintFor(Construct built, int slotsOpen = 1)
        {
            if (built.Def.HasConsole) return built.Def.IsPort ? CaptainHint : RouteHint;
            string baseHint = built.Def.FiltersAddresses ? "Click House or [F]: pick a house   ·   " + FilterHint : FilterHint;
            return slotsOpen >= 3 ? baseHint + "   ·   Shift / Ctrl + click: 2nd / 3rd label"
                : slotsOpen == 2 ? baseHint + "   ·   Shift + click: 2nd label"
                : baseHint;
        }

        public const string RouteHint = "[1-6] or a click: next stop   ·   right click: back   ·   [7] hires the driver   ·   [M] route on the map   ·   [E] or [Esc] close";
        public const string CaptainHint = "[1-6] or a click: next stop   ·   right click: back   ·   [7] hires the captain   ·   [M] route on the map   ·   [E] or [Esc] close";

        /// <summary>The route editor's title on the map (doc 09 §2.6).</summary>
        public static string RouteEditorTitle(Construct built) => $"ROUTE · {built.Def.Name}   [M] back to the console";
        public const string RouteEditorHint = "Click a house: the next stop   ·   a district's name: the district   ·   drag a stop to move it   ·   right click takes it off";

        /// <summary>What the crew of a console takes out: a depot's truck, a port's boat.</summary>
        public static string Craft(Construct built) => built.Def.IsPort ? "boat" : "truck";

        /// <summary>"Small Port by 14 Heron Bend": the other port of a captain's leg, by the house nearest it.</summary>
        private static string PortName(ClientWorld world, DriverEvent d)
        {
            var port = world.Constructs.At(d.PortX, d.PortY);
            if (port == null) return "other Small Port";
            DestinationDef? near = null;
            float best = float.MaxValue;
            foreach (var h in world.Map.Destinations)
            {
                float dx = h.MailboxX - port.CentreX, dz = h.MailboxZ - port.CentreZ, dd = dx * dx + dz * dz;
                if (dd < best) { best = dd; near = h; }
            }
            return near == null ? "other Small Port" : $"Small Port by {near.Label}";
        }

        private static bool IsCaptain(ClientWorld world, DriverEvent d) => world.Constructs.At(d.X, d.Y)?.Def.IsPort == true;

        /// <summary>The cards of a panel: a sorter's outputs and its overflow, a depot's stops and its driver.</summary>
        public static int FilterRows(Construct built) =>
            built.Def.FilterOutputs + (built.Def.Behaviour == BuildingBehaviour.Sorter || built.Def.HasConsole ? 1 : 0);

        public static string FilterTitle(Construct built) =>
            built.Def.HasConsole ? $"{built.Def.Name.ToUpperInvariant()}   ·   route console"
            : built.Def.Behaviour == BuildingBehaviour.Sorter ? $"{built.Def.Name.ToUpperInvariant()}   ·   filters"
            : built.Def.PipeRole == PipeRole.Outlet ? $"{built.Def.Name.ToUpperInvariant()}   ·   what the inlets send it"
            : $"{built.Def.Name.ToUpperInvariant()}   ·   filters by kind";

        /// <summary>The ways out of a sorter or a splitter, as the panel names them (a sorter's last is its overflow).</summary>
        public static string PortName(Construct built, int output) => built.Def.HasConsole ? $"Stop {(output + 1).ToString(CultureInfo.InvariantCulture)}"
            : built.Def.Behaviour == BuildingBehaviour.Inserter || built.Def.PipeRole == PipeRole.Outlet ? "Takes" : output switch
        {
            0 => "Front",
            1 => "Left",
            2 => "Right",
            _ => "Overflow",
        };

        /// <summary>
        /// Readable label for a single-destination filter on an Address Sorter or Pipe Outlet:
        /// "12 Larch Lane", "9 Larch Lane (all units)" for an Apartment Complex,
        /// "1 Larch Lane (all PO boxes)" for a PO Box Bank, "11 Larch Lane (Dock)" for a Business Dock.
        /// </summary>
        public static string AddressFilterLabel(DestinationDef dest) =>
            dest.IsApartment ? $"{dest.Label} (all units)"
            : dest.IsPoBoxBank ? $"{dest.Label} (all PO boxes)"
            : dest.IsDock ? $"{dest.Label} (Dock)"
            : dest.Label;

        /// <summary>"12 Larch Lane", "Larch Lane", "District 2", "Letters"; an empty filter takes nothing on a sorter and anything on a splitter.</summary>
        public static string FilterName(ClientWorld world, Construct built, MailFilter filter)
        {
            if (built.Def.HasConsole) return StopName(world, filter);
            switch (filter.Kind)
            {
                case FilterKind.Address:
                    return world.Map.GetDestination(filter.Value) is { } dest ? AddressFilterLabel(dest) : "a house";
                case FilterKind.Street: return world.Map.GetStreet(filter.Value)?.Name ?? $"Street {filter.Value.ToString(CultureInfo.InvariantCulture)}";
                case FilterKind.District:
                    foreach (var d in world.Map.Districts)
                        if (d.Id == filter.Value && d.Name.Length > 0) return d.Name;
                    return $"District {filter.Value.ToString(CultureInfo.InvariantCulture)}";
                case FilterKind.Kind:
                    return filter.Value < world.Content.MailKinds.Count ? Plural(world.Content.MailKinds[filter.Value].Name) : "Some kind";
                default:
                    if (built.Def.PipeRole == PipeRole.Outlet)
                        return world.Belts.MailboxOn(OutletFront(world, built)) >= 0 ? "this house's mail" : "whatever no other outlet takes";
                    return built.Def.Behaviour == BuildingBehaviour.Sorter ? "nothing (no filter)"
                        : built.Def.Behaviour == BuildingBehaviour.Inserter ? "any mail" : "anything the others do not take";
            }
        }

        /// <summary>A stop of a route (doc 04 §3.2): "4 Larch Lane", "Larch Lane · every house", "Post Office District · every house".</summary>
        public static string StopName(ClientWorld world, MailFilter stop)
        {
            switch (stop.Kind)
            {
                case FilterKind.Address: return world.Map.GetDestination(stop.Value)?.Label ?? "a house";
                case FilterKind.Street: return $"{world.Map.GetStreet(stop.Value)?.Name ?? "a street"}   ·   every house";
                case FilterKind.District:
                    foreach (var d in world.Map.Districts)
                        if (d.Id == stop.Value && d.Name.Length > 0) return $"{d.Name}   ·   every house";
                    return $"District {stop.Value.ToString(CultureInfo.InvariantCulture)}   ·   every house";
                default: return "no stop";
            }
        }

        private static int OutletFront(ClientWorld world, Construct built)
        {
            var (dx, dz) = Sim.Automation.BeltNetwork.Dirs[built.Facing];
            int fx = built.Tx + dx, fz = built.Tz + dz;
            return world.Map.InBounds(fx, fz) ? fz * world.Map.Cols + fx : -1;
        }

        private static string Plural(string name) => name.EndsWith("s", StringComparison.Ordinal) ? name : name + "s";

        /// <summary>
        /// The panel's row of an output: its key and way, its filter, and what of the Intake's mail
        /// it would take as things stand ("matches N items currently in Intake", doc 09 §2.7).
        /// </summary>
        public static string[] FilterRow(ClientWorld world, Construct built, int output)
        {
            if (built.Def.HasConsole) return output < built.Def.RouteStops ? StopRow(world, built, output) : DriverRow(world, built);
            bool overflow = output >= built.Def.FilterOutputs;
            string head = overflow ? PortName(built, output) : $"[{KeyName(output)}]  {PortName(built, output)}";
            string what = overflow ? "whatever no filter catches" : FilterName(world, built, world.ShownFilter(built, output, 0));
            // Doc 10 §4.2 Extra Labels: the other labels of the output, after the first ("Larch Lane + Oak Street").
            if (!overflow)
                for (int slot = 1; slot < world.FilterSlotsOpen(built.Def); slot++)
                {
                    var more = world.ShownFilter(built, output, slot);
                    if (!more.IsEmpty) what += " + " + FilterName(world, built, more);
                }
            var status = world.FilterStatus;
            string matches = status != null && output < status.Matches.Count
                ? $"{status.Matches[output].ToString(CultureInfo.InvariantCulture)} in the Intake now"
                : "…";
            return new[] { head, what, matches };
        }

        /// <summary>
        /// A depot's card of a stop: its key and number with what it is, and how much of what is in
        /// the truck in the bay it takes (the console's "matches N items", doc 09 §2.7).
        /// </summary>
        public static string[] StopRow(ClientWorld world, Construct built, int stop)
        {
            var filter = world.ShownFilter(built, stop, 0);
            string head = $"[{KeyName(stop)}]  {PortName(built, stop)}   ·   {StopName(world, filter)}";
            var status = world.FilterStatus;
            string matches = filter.IsEmpty ? "a number key or a click sets it"
                : status == null ? "…"
                : (status.Buffered & DepotStatusTruck) == 0 ? $"no {Craft(built)} in the bay"
                : stop < status.Matches.Count ? $"{status.Matches[stop].ToString(CultureInfo.InvariantCulture)} for it in the {Craft(built)}" : "…";
            return new[] { head, matches };
        }

        /// <summary>
        /// A depot's card of its NPC driver (doc 04 §3.2): the key that hires one and what it costs,
        /// or what the hired one is doing.
        /// </summary>
        public static string[] DriverRow(ClientWorld world, Construct built)
        {
            var d = world.DriverAt(built);
            bool captain = built.Def.IsPort;
            string head = $"[{KeyName(built.Def.RouteStops)}]  {(captain ? "Captain" : "Driver")}   ·   ";
            if (d == null)
            {
                int from = (int)world.Content.Balance.GetFloat(captain ? "npcCaptainHireShift" : world.Players.Count <= 1 ? "npcHireShiftSolo" : "npcHireShiftGroup");
                string note = world.Global.Shift < from ? $"from shift {from.ToString(CultureInfo.InvariantCulture)}"
                    : captain ? "sails the route to the docks and your other Small Ports at 60 % of a boat's speed" : "drives the route at 60 % of your speed";
                return new[] { $"{head}hire for this shift, {Gold(built.Def.HireCost)}", note };
            }
            return new[] { $"{head}hired for this shift   ·   {d.Delivered.ToString(CultureInfo.InvariantCulture)} delivered", DriverDoing(world, d) };
        }

        /// <summary>"out to 4 Larch Lane (2 of 5)", "waiting for mail in the truck"…</summary>
        public static string DriverDoing(ClientWorld world, DriverEvent d)
        {
            string house = world.Map.GetDestination(d.House)?.Label ?? "a house";
            string of = d.Houses > 1 ? $" ({(d.At + 1).ToString(CultureInfo.InvariantCulture)} of {d.Houses.ToString(CultureInfo.InvariantCulture)})" : "";
            if (IsCaptain(world, d) && d.ToPort)
                switch (d.State)
                {
                    case DriverState.Out: return $"sailing to the {PortName(world, d)}{of}";
                    case DriverState.Unloading: return $"lying at the {PortName(world, d)}{of}: an inserter behind its loading face takes the mail out";
                }
            if (IsCaptain(world, d))
                switch (d.State)
                {
                    case DriverState.Waiting: return "waiting for a boat with cargo for the route, in Delivery";
                    case DriverState.Out: return $"sailing to {house}{of}";
                    case DriverState.Unloading: return $"unloading at {house}{of}";
                    case DriverState.Returning: return "on the way back to the port";
                    case DriverState.Fleeing: return "turned back: raiders near the route";
                    case DriverState.Stranded: return "out of fuel on the water: an Oil Can fills it";
                    case DriverState.Passenger: return "aboard: stop by a dock of the route and the captain hands the cargo out";
                    default: return "";
                }
            switch (d.State)
            {
                case DriverState.Waiting: return "waiting for a truck with mail for the route, in Delivery";
                case DriverState.Out: return $"out to {house}{of}";
                case DriverState.Unloading: return $"delivering at {house}{of}";
                case DriverState.Returning: return "on the way back to the depot";
                case DriverState.Fleeing: return "turned back: raiders near the route";
                case DriverState.Stranded: return "out of fuel on the road: an Oil Can fills it";
                case DriverState.Passenger: return "riding along: stop by a house of the route and it hands the mail out";
                default: return "";
            }
        }

        // --- pings (doc 09 §2.6) ---------------------------------------------------------------------

        /// <summary>What a ping says: the wheel's words, or "Look here" for a click.</summary>
        public static string PingName(PingKind kind) => kind switch
        {
            PingKind.Deliver => "Deliver here",
            PingKind.Build => "Build here",
            PingKind.Danger => "Danger",
            PingKind.Materials => "Need materials",
            _ => "Look here",
        };

        /// <summary>The mark's label in the world and on the map: "Ada · Danger".</summary>
        public static string PingLabel(ClientWorld world, PingEvent p) =>
            $"{(p.Player == world.LocalId ? "You" : PlayerName(world, p.Player))}   ·   {PingName(p.Kind)}";

        /// <summary>The feed's line for a ping: who, what, and how far from you.</summary>
        public static string PingNews(ClientWorld world, PingEvent p)
        {
            if (p.Player == world.LocalId) return $"You pinged: {PingName(p.Kind)}";
            float dx = p.X - world.Local.X, dz = p.Z - world.Local.Z;
            return $"{PlayerName(world, p.Player)} pinged: {PingName(p.Kind)}   ·   {MathF.Sqrt(dx * dx + dz * dz).ToString("F0", CultureInfo.InvariantCulture)} m away";
        }

        /// <summary>The event feed's line for a driver's news; empty for what is not news.</summary>
        public static string DriverNews(ClientWorld world, DriverEvent d, DriverEvent? was)
        {
            if (d.State == was?.State) return "";
            bool captain = IsCaptain(world, d);
            string crew = captain ? "captain" : "driver", craft = captain ? "boat" : "truck", site = captain ? "Small Port" : "Vehicle Depot";
            switch (d.State)
            {
                // A joiner hears where things stand (nobody named), not news.
                case DriverState.Waiting when was == null && d.Player.IsNone: return "";
                case DriverState.Waiting when was == null || was.State == DriverState.None:
                    return d.Player == world.LocalId ? $"You hired a {crew} for the {site}   ·   {Gold(HireCost(world.Content))}"
                        : $"{(world.Players.TryGetValue(d.Player, out var p) ? p.Name : "Someone")} hired a {crew} for the {site}";
                case DriverState.Waiting: return $"The {crew} is back at the {site}";
                case DriverState.Out when was?.State == DriverState.Waiting:
                    string stops = captain ? (d.Houses == 1 ? "1 stop" : $"{d.Houses.ToString(CultureInfo.InvariantCulture)} stops") : d.Houses == 1 ? "1 house" : $"{d.Houses.ToString(CultureInfo.InvariantCulture)} houses";
                    return $"The {crew} sets out with the {craft}: {stops}";
                case DriverState.Fleeing: return $"The {crew} turns back: raiders near the route";
                case DriverState.Stranded: return $"The {crew}'s {craft} ran out of fuel";
                case DriverState.Passenger:
                    return d.Player == world.LocalId ? (captain ? "You take the wheel   ·   the captain stands by and hands the cargo out at the route's docks"
                        : "You take the wheel   ·   the driver moves over and hands the mail out at the route's houses") : "";
                case DriverState.None: return was != null && was.State != DriverState.None ? $"The {crew}'s hire is over for this shift" : "";
                default: return "";
            }
        }

        private static int HireCost(ContentDb content)
        {
            foreach (var b in content.Buildings) if (b.IsVehicleDepot) return b.HireCost;
            return 0;
        }

        /// <summary>Why the driver was not hired.</summary>
        public static string HireRefused(OpResult result) => result switch
        {
            OpResult.CantAfford => "Not enough gold to hire a driver",
            OpResult.ShopLocked => "No driver for hire yet this run",
            OpResult.AlreadyHired => "A driver is hired there already",
            OpResult.WrongPhase => "Drivers are hired in Prep and during Delivery",
            _ => "",
        };

        /// <summary>The bit of a depot's status that says a truck stands in its bay.</summary>
        public const byte DepotStatusTruck = Sim.SimWorld.DepotTruckInBay;

        /// <summary>Under a depot console's title: the round trip of its route at a driver's pace, from the bay.</summary>
        public static string RouteLine(ClientWorld world, Construct built)
        {
            var stops = new List<Sim.Automation.MailFilter>();
            for (int i = 0; i < built.Def.RouteStops; i++) stops.Add(world.ShownFilter(built, i, 0));
            Sim.SimWorld.Bay(built, out float bx, out float bz, out _);
            var houses = new List<DestinationDef>();
            if (built.Def.IsPort) return SeaRouteLine(world, built, stops, bx, bz);
            Sim.Vehicles.RoutePlan.Houses(world.Map, stops, bx, bz, null, houses);
            if (houses.Count == 0) return "No stops yet: a route is a few houses, streets or districts";
            float metres = Sim.Vehicles.RoutePlan.RoundTrip(world.Map, houses, bx, bz, new List<(float, float)>());
            float speed = 0f;
            foreach (var v in world.Content.Vehicles) if (v.LoadingFace) speed = MathF.Max(speed, v.RoadSpeed);
            speed *= world.Content.Balance.GetFloat("npcSpeedRatio");
            string n = houses.Count == 1 ? "1 house" : $"{houses.Count.ToString(CultureInfo.InvariantCulture)} houses";
            return $"{n}   ·   {metres.ToString("F0", CultureInfo.InvariantCulture)} m round trip, about {Clock(speed > 0f ? metres / speed : 0f)} at a driver's pace";
        }

        /// <summary>Under a port console's title: the docks its route calls at and the round trip over the water at a captain's pace, from the bay.</summary>
        private static string SeaRouteLine(ClientWorld world, Construct built, List<Sim.Automation.MailFilter> stops, float bx, float bz)
        {
            float reach = world.Content.Balance.GetFloat("dockZoneReach");
            var docks = new List<DestinationDef>();
            Sim.Vehicles.RoutePlan.Houses(world.Map, stops, bx, bz, d => WaterNav.Berth(world.Map, world.Constructs, d, reach, out _, out _), docks);
            var ports = new List<Construct>();
            Sim.Vehicles.SeaRoute.Ports(world.Map, world.Constructs, built, stops, reach, null, ports);
            if (docks.Count == 0 && ports.Count == 0) return "No stops yet: a captain calls at the docks a boat can lie at, and at your other Small Ports for their towns";
            var scratch = new List<(float, float)>();
            float metres = 0f, x = bx, z = bz, radius = 0.5f, speed = 0f;
            foreach (var v in world.Content.Vehicles) if (v.OnWater && v.LoadingFace) { speed = MathF.Max(speed, v.WaterSpeed); radius = v.Radius; }
            foreach (var d in docks)
            {
                WaterNav.Berth(world.Map, world.Constructs, d, reach, out float tx, out float tz);
                float leg = WaterNav.Route(world.Map, world.Constructs, x, z, tx, tz, radius, scratch);
                if (leg < 0f) return $"No way over the water to {d.Label}";
                metres += leg;
                x = tx;
                z = tz;
            }
            foreach (var p in ports)
            {
                Sim.SimWorld.Bay(p, out float tx, out float tz, out _);
                float leg = WaterNav.Route(world.Map, world.Constructs, x, z, tx, tz, radius, scratch);
                if (leg < 0f) return "No way over the water to your other Small Port";
                metres += leg;
                x = tx;
                z = tz;
            }
            float back = WaterNav.Route(world.Map, world.Constructs, x, z, bx, bz, radius, scratch);
            metres += MathF.Max(0f, back);
            speed *= world.Content.Balance.GetFloat("npcSpeedRatio");
            string n = docks.Count == 1 ? "1 dock" : $"{docks.Count.ToString(CultureInfo.InvariantCulture)} docks";
            if (ports.Count > 0) n = (docks.Count == 0 ? "" : n + ", ") + (ports.Count == 1 ? "1 other port" : $"{ports.Count.ToString(CultureInfo.InvariantCulture)} other ports");
            return $"{n}   ·   {metres.ToString("F0", CultureInfo.InvariantCulture)} m round trip over the water, about {Clock(speed > 0f ? metres / speed : 0f)} at a captain's pace";
        }

        /// <summary>A sorter's line under its title: its buffer and what it has sent where. Empty for a splitter.</summary>
        public static string FilterStatusLine(ClientWorld world, Construct built, SorterStatusEvent? status) =>
            built.Def.HasConsole ? RouteLine(world, built) : FilterStatusLine(built, status);

        public static string FilterStatusLine(Construct built, SorterStatusEvent? status)
        {
            if (built.Def.Behaviour != BuildingBehaviour.Sorter) return "";
            if (status == null) return $"In its buffer …/{built.Def.BufferSize.ToString(CultureInfo.InvariantCulture)}";
            return $"In its buffer {status.Buffered.ToString(CultureInfo.InvariantCulture)}/{built.Def.BufferSize.ToString(CultureInfo.InvariantCulture)}"
                + $"   ·   sorted {status.Sorted.ToString(CultureInfo.InvariantCulture)}   ·   to overflow {status.Overflowed.ToString(CultureInfo.InvariantCulture)}";
        }

        public static string HousePickerTitle(Construct built, FilterHousePicker picker)
        {
            string port = PortName(built, picker.Output);
            string slotTag = picker.Slot > 0 ? $" (label {(picker.Slot + 1).ToString(CultureInfo.InvariantCulture)})" : "";
            string stage = picker.SelectedStreet ?? "pick a street";
            return $"{built.Def.Name.ToUpperInvariant()}   ·   {port}{slotTag}   ·   {stage}";
        }

        public static string HousePickerStatus(ClientWorld world, FilterHousePicker picker)
        {
            int total = picker.TotalItems(world);
            int pages = picker.PageCount(world);
            string count = picker.ShowingHouses
                ? (total == 1 ? "1 unlocked address" : $"{total.ToString(CultureInfo.InvariantCulture)} unlocked addresses")
                : (total == 1 ? "1 unlocked street" : $"{total.ToString(CultureInfo.InvariantCulture)} unlocked streets");
            return pages > 1
                ? $"{count}   ·   page {(picker.Page + 1).ToString(CultureInfo.InvariantCulture)} / {pages.ToString(CultureInfo.InvariantCulture)}"
                : count;
        }

        public static string[] HousePickerRow(in FilterHousePicker.PickerEntry entry, int indexInPage)
        {
            if (entry.IsStreet)
            {
                string head = $"[{KeyName(indexInPage)}]  {entry.StreetName}";
                string sub = entry.AddressCount == 1 ? "1 address" : $"{entry.AddressCount.ToString(CultureInfo.InvariantCulture)} addresses";
                if (entry.HasApartment) sub += "   ·   includes apartments";
                if (entry.IsCurrent) sub += "   ·   current";
                return new[] { head, sub };
            }
            var d = entry.Destination!;
            string houseHead = $"[{KeyName(indexInPage)}]  {AddressFilterLabel(d)}";
            string detail = d.IsApartment ? $"Apartment Complex   ·   Units 1-{d.Units.ToString(CultureInfo.InvariantCulture)}"
                : d.IsPoBoxBank ? $"PO Box Bank   ·   Boxes 1-{d.Units.ToString(CultureInfo.InvariantCulture)}"
                : d.IsDock ? "Business Dock   ·   Cargo"
                : "House";
            if (entry.IsCurrent) detail += "   ·   current";
            return new[] { houseHead, detail };
        }

        public static string HousePickerText(ClientWorld world, Construct built)
        {
            var picker = world.HousePicker;
            var lines = new List<string> { HousePickerTitle(built, picker) };
            string status = HousePickerStatus(world, picker);
            if (status.Length > 0) lines.Add(status);
            var entries = picker.VisibleEntries(world);
            for (int i = 0; i < entries.Count; i++) lines.AddRange(HousePickerRow(entries[i], i));
            lines.Add(HousePickerHint);
            return string.Join("\n", lines);
        }

        /// <summary>The whole panel, top to bottom, as <see cref="UI.FilterPanel"/> shows it.</summary>
        public static string FilterText(ClientWorld world)
        {
            var built = world.FilterTarget;
            if (built == null) return "";
            if (world.HousePicker.Active) return HousePickerText(world, built);
            var lines = new List<string> { FilterTitle(built) };
            string status = FilterStatusLine(world, built, world.FilterStatus);
            if (status.Length > 0) lines.Add(status);
            int rows = FilterRows(built);
            for (int o = 0; o < rows; o++) lines.AddRange(FilterRow(world, built, o));
            lines.Add(FilterHintFor(built, world.FilterSlotsOpen(built.Def)));
            return string.Join("\n", lines);
        }

        /// <summary>Why taking a piece of mail off a belt came to nothing.</summary>
        public static string PickBeltRefused(OpResult result) => result switch
        {
            OpResult.DoesNotFit => "No room in your pockets",
            OpResult.NotAllowed => "Too heavy to carry by hand",
            OpResult.OutOfRange => "Too far away",
            OpResult.WrongPhase => "Not now: belts are worked in Prep and during Delivery",
            OpResult.Dead => "Not while you are down",
            _ => "",
        };

        /// <summary>The name of a number key counted from 0: 1–9, 0, -, =.</summary>
        public static string KeyName(int key) => key < 9 ? (key + 1).ToString(CultureInfo.InvariantCulture) : key == 9 ? "0" : key == 10 ? "-" : "=";

        /// <summary>"Log x3", "Log x3, Rope x1": what a recipe takes, or the part of it that comes back.</summary>
        public static string Inputs(IReadOnlyList<RecipeInput> inputs, double part, int hp = 1, int maxHp = 1)
        {
            var parts = new List<string>();
            var counts = BuildRules.RefundCounts(inputs, part, hp, maxHp);
            for (int i = 0; i < inputs.Count; i++)
                if (counts[i] > 0) parts.Add($"{inputs[i].Item.Name} {Count(counts[i])}");
            return parts.Count == 0 ? "nothing" : string.Join(", ", parts);
        }

        /// <summary>"Plank x5, Iron Ingot x5": what so many of a recipe take.</summary>
        public static string Times(IReadOnlyList<RecipeInput> inputs, int times)
        {
            var parts = new List<string>();
            foreach (var input in inputs) parts.Add($"{input.Item.Name} {Count(input.Count * times)}");
            return string.Join(", ", parts);
        }

        /// <summary>"Missing 2 Log": what the pockets lack of a recipe.</summary>
        public static string Missing(ClientWorld world, RecipeDef recipe)
        {
            var parts = new List<string>();
            foreach (var input in recipe.Inputs)
            {
                int lack = input.Count - BuildRules.Have(world.Hotbar, world.Inventory, input.Item, backpack: world.ActiveBackpack);
                if (lack > 0) parts.Add($"{lack.ToString(CultureInfo.InvariantCulture)} {input.Item.Name}");
            }
            return "Missing " + string.Join(", ", parts);
        }

        /// <summary>Why a recipe cannot go on a tile (doc 09 §2.7: "On street", "Missing 2 Iron Ingot").</summary>
        public static string PlaceReason(ClientWorld world, RecipeDef recipe, OpResult state) => state switch
        {
            OpResult.OnStreet => "On the street: it stays open for the mail",
            OpResult.Blocked => "Something stands there",
            OpResult.Occupied => "Somebody is in the way",
            OpResult.OutOfRange => "Too far away",
            OpResult.MissingMaterials => Missing(world, recipe),
            OpResult.NeedsBlueprint => $"Needs the {recipe.Blueprint?.Name ?? "blueprint"} from the shop",
            OpResult.RecipeLocked => $"From shift {recipe.UnlockShift.ToString(CultureInfo.InvariantCulture)}",
            OpResult.WrongPhase => BuildClosed,
            OpResult.Dead => "Not while you are down",
            OpResult.NotOnWater => recipe.Building.Deck ? "A Pier goes out over shallow water" : recipe.Building.OnWater ? "A boat goes on the water" : "Not on the water",
            OpResult.NotFromShore => "A Pier is built out from the shore or another pier",
            OpResult.NotOnSeep => "An Oil Pump stands on an oil seep",
            OpResult.DoesNotFit => "No room in your pockets",
            OpResult.TooSteep => "Too steep",
            _ => "Cannot be built here",
        };

        public const string BuildClosed = "Building is done in Prep and during Delivery";

        private static string ItemList(IReadOnlyList<(ItemDef Item, int Count)> items)
        {
            if (items.Count == 0) return "free";
            var parts = new List<string>(items.Count);
            foreach (var (item, count) in items) parts.Add($"{item.Name} {Count(count)}");
            return string.Join(", ", parts);
        }

        /// <summary>The prompt line in Build mode: the ghost's verdict, or what taking down what is looked at gives back.</summary>
        public static string BuildPrompt(ClientWorld world, in BuildGhost g, out PromptTone tone)
        {
            tone = PromptTone.Neutral;
            var recipe = g.Recipe;
            if (recipe == null) return "";
            switch (g.Aim)
            {
                case BuildAim.Place when g.Line != null && g.Line.Count > 1:
                {
                    // Doc 04 §1.1: a drag line, laid when the button is let go.
                    int ok = g.LineOk, n = g.Line.Count;
                    string name = recipe.Building.Name + (ok == 1 ? "" : "s");
                    if (ok == 0)
                    {
                        tone = PromptTone.Mismatch;
                        return $"{recipe.Building.Name}   ·   {PlaceReason(world, recipe, g.Line[0].State)}";
                    }
                    tone = PromptTone.Match;
                    string of = ok == n ? "" : $" of {n.ToString(CultureInfo.InvariantCulture)}";
                    string cost = ItemList(world.LineTakeCosts(recipe, g.Line));
                    return $"Lay {ok.ToString(CultureInfo.InvariantCulture)}{of} {name}   ·   {cost}{OutfeedNote(world, recipe.Building, g.Tx, g.Tz, g.Rotation)}   [let go]";
                }
                case BuildAim.Place:
                    if (g.Target != null && g.Target.Tx == g.Tx && g.Target.Tz == g.Tz && BuildRules.CanReplaceBelt(recipe.Building, g.Target))
                    {
                        if (g.State != OpResult.Ok)
                        {
                            tone = PromptTone.Mismatch;
                            return $"{recipe.Building.Name}   ·   {PlaceReason(world, recipe, g.State)}";
                        }
                        if (g.Target.Def == recipe.Building && g.Target.Rotation == g.Rotation % Math.Max(1, recipe.Building.Rotations))
                            return $"{recipe.Building.Name}{OutfeedNote(world, recipe.Building, g.Tx, g.Tz, g.Rotation)}   ·   [R] turn · [LMB drag] extend · [hold RMB] remove";
                        tone = PromptTone.Match;
                        if (g.Target.Def == recipe.Building)
                            return $"Turn {recipe.Building.Name}   ·   free{OutfeedNote(world, recipe.Building, g.Tx, g.Tz, g.Rotation)}   [LMB]   ·   [hold RMB] remove";
                        var take = new List<(ItemDef Item, int Count)>();
                        var give = new List<(ItemDef Item, int Count)>();
                        BuildRules.ReplaceDelta(recipe.Building, g.Target, world.RefundRatio, take, give);
                        return $"Replace with {recipe.Building.Name}   ·   {ItemList(take)}{OutfeedNote(world, recipe.Building, g.Tx, g.Tz, g.Rotation)}   [LMB]   ·   [hold RMB] remove";
                    }
                    if (g.State == OpResult.Ok)
                    {
                        tone = PromptTone.Match;
                        return $"Build {recipe.Building.Name}   ·   {Inputs(recipe.Inputs, 1.0)}{AlarmNote(world, recipe.Building, g.Tx, g.Tz)}{OutfeedNote(world, recipe.Building, g.Tx, g.Tz, g.Rotation)}{RampNote(world, recipe.Building, g.Tx, g.Tz, g.Rotation)}   [LMB]";
                    }
                    tone = PromptTone.Mismatch;
                    return $"{recipe.Building.Name}   ·   {PlaceReason(world, recipe, g.State)}{RampNote(world, recipe.Building, g.Tx, g.Tz, g.Rotation)}";
                case BuildAim.Construct when world.IsRuin(g.Target!):
                {
                    string name = g.Target!.Def.Name;
                    if (g.State == OpResult.OutOfRange) { tone = PromptTone.Mismatch; return $"Ruin of the {name}   ·   too far away to clear"; }
                    return $"Clear the ruin of the {name}   ·   for nothing   [hold RMB]";
                }
                case BuildAim.Construct:
                {
                    var built = g.Target!;
                    string name = built.Def.Name;
                    string hp = built.Hp < built.MaxHp ? $"   ·   {built.Hp.ToString(CultureInfo.InvariantCulture)}/{built.MaxHp.ToString(CultureInfo.InvariantCulture)} HP" : "";
                    string back = Inputs(built.Def.Recipe.Inputs, world.RefundRatio, built.Hp, built.MaxHp);
                    switch (g.State)
                    {
                        case OpResult.Ok: return $"Take down {name}   ·   {back} back{hp}   [hold RMB]{FiltersNote(built)}";
                        case OpResult.NotEmpty: tone = PromptTone.Mismatch; return $"{name}   ·   empty it first to take it down";
                        case OpResult.DoesNotFit: tone = PromptTone.Mismatch; return $"{name}   ·   no room in your pockets for {back}";
                        case OpResult.OutOfRange: tone = PromptTone.Mismatch; return $"{name}   ·   too far away to take down{hp}";
                        default: tone = PromptTone.Mismatch; return $"{name}{hp}";
                    }
                }
                default:
                    return $"Build {recipe.Building.Name}   ·   look at open ground";
            }
        }

        /// <summary>What an Alarm Post would do on the tile: ring the raid in early, or only mark the raiders.</summary>
        /// <summary>
        /// A belt on the Intake's outfeed tile (doc 04 §2.6): " · fed by the Intake" when it faces
        /// away from the counter, otherwise how to make it so.
        /// </summary>
        public static string OutfeedNote(ClientWorld world, BuildingDef def, int tx, int tz, int rotation)
        {
            if (def.Behaviour != BuildingBehaviour.Belt || !def.Rideable) return "";
            var belts = world.Belts;
            if (belts.OutfeedTile < 0 || tx != belts.OutfeedX || tz != belts.OutfeedZ) return "";
            return (rotation & 3) == Sim.Automation.BeltNetwork.OutfeedRotation ? "   ·   fed by the Intake" : "   ·   [R] to face away from the Intake: fed by it";
        }

        /// <summary>A Belt Ramp's ghost (doc 04 §2.1, design choice 230): the level it goes up or down to.</summary>
        public static string RampNote(ClientWorld world, BuildingDef def, int tx, int tz, int rotation)
        {
            if (!def.Ramp) return "";
            int inLevel = world.Belts.PreviewInLevel(tx, tz, def, rotation);
            int to = rotation < 4 ? inLevel + 1 : Math.Max(0, inLevel - 1);
            return rotation < 4
                ? $"   ·   up to level {to.ToString(CultureInfo.InvariantCulture)}"
                : $"   ·   down to level {to.ToString(CultureInfo.InvariantCulture)}";
        }

        /// <summary>Standalone Belt Ramp note (default level 0→1 up or 1→0 down).</summary>
        public static string RampNote(BuildingDef def, int rotation)
        {
            if (!def.Ramp) return "";
            return rotation < 4 ? "   ·   up to level 1" : "   ·   down to level 0";
        }

        public static string AlarmNote(ClientWorld world, BuildingDef def, int tx, int tz)
        {
            if (def.Behaviour != BuildingBehaviour.Alarm) return "";
            string seconds = ((int)Math.Round(def.WarningBonusSeconds)).ToString(CultureInfo.InvariantCulture);
            return RaidRules.AlarmInRange(world.Map, def, tx, tz, world.Global.Shift)
                ? $"   ·   rings the raid in {seconds} s early"
                : "   ·   too far from the raiders' ways in to ring early";
        }

        /// <summary>The feed's line as the raid is announced: with the warning the Alarm Posts gave, if any rang.</summary>
        public static string RaidAnnounced(ClientWorld world)
        {
            int posts = 0;
            foreach (var c in world.Constructs.All)
                if (RaidRules.AlarmInRange(world.Map, c.Def, c.Tx, c.Tz, world.Global.Shift)) posts++;
            var waves = world.Content.Waves;
            string head = $"Raid incoming from {RaidFrom(world.Map, world.Global.RaidEdgeA, world.Global.RaidEdgeB, streets: true)}";
            return RaidAnnounced(head, posts, world.RaidSecondsLeft, world.LocalStat(Stat.RaidWarningSeconds, (float)waves.WarningSeconds));
        }

        /// <summary>
        /// The raid's line with <paramref name="posts"/> Alarm Posts in range: they are named only
        /// when the warning is longer than the one the team has without them (a raid called at
        /// once by the playtest's <c>--raid</c> owes them nothing).
        /// </summary>
        public static string RaidAnnounced(string head, int posts, double secondsLeft, double warningWithoutPosts)
        {
            if (posts == 0 || secondsLeft < warningWithoutPosts + 0.5) return head;
            string seconds = ((int)Math.Round(secondsLeft)).ToString(CultureInfo.InvariantCulture);
            return $"{head}   ·   {seconds} s of warning with {(posts == 1 ? "the Alarm Post" : $"{posts.ToString(CultureInfo.InvariantCulture)} Alarm Posts")}";
        }

        /// <summary>Why a build or a take-down came to nothing, where the prompt had not said so already.</summary>
        public static string BuildRefused(OpResult result) => result switch
        {
            OpResult.Occupied => "Somebody stepped in the way",
            OpResult.Blocked => "Something stands there now",
            OpResult.MissingMaterials => "You do not have the materials",
            OpResult.NotEmpty => "Empty the chest first",
            OpResult.DoesNotFit => "No room in your pockets",
            OpResult.OutOfRange => "Too far away",
            OpResult.TooSteep => "Too steep",
            OpResult.WrongPhase => BuildClosed,
            _ => "",
        };

        /// <summary>The shift a house's district opens in (doc 01 §1.2): its mail comes from then on.</summary>
        public static int DistrictOpensAt(WorldMap map, DestinationDef dest, int early = 0)
        {
            int at = map.OpensAt(dest, early);
            return at == int.MaxValue ? 1 : at;
        }

        public static string OpensInShift(int shift) => $"opens in shift {shift.ToString(CultureInfo.InvariantCulture)}";

        /// <summary>
        /// The feed's line as a shift's Prep begins on a map of several districts: the district that
        /// opens with it, how many houses it adds and on which streets; empty when none does.
        /// </summary>
        public static string DistrictOpened(WorldMap map, int shift, int early = 0)
        {
            if (map.Districts.Count < 2) return "";
            foreach (var district in map.Districts)
            {
                if (WorldMap.DistrictOpensAt(district, early) != shift) continue;
                var streets = new List<string>();
                int houses = 0;
                foreach (var d in map.Destinations)
                {
                    if (d.Address.District != district.Id) continue;
                    houses++;
                    if (!streets.Contains(d.Street.Name)) streets.Add(d.Street.Name);
                }
                string on = streets.Count == 0 ? "" : $" on {JoinAnd(streets)}";
                int open = 0;
                foreach (var d in map.Destinations) if (DistrictOpensAt(map, d, early) <= shift) open++;
                return shift == 1
                    ? $"{district.Name}: {houses} houses{on} take mail   ·   another district opens every shift"
                    : $"{district.Name} opens: {houses} more houses{on}   ·   {open} in all";
            }
            return "";
        }

        private static string JoinAnd(List<string> items) =>
            items.Count == 1 ? items[0] : string.Join(", ", items.GetRange(0, items.Count - 1)) + " and " + items[items.Count - 1];

        /// <summary>The event feed's line for a vehicle bought: where it stands.</summary>
        public static string VehicleAdded(VehicleDef def) => def.OnWater
            ? $"The {def.Name} is moored on the water by the quay   ·   look at it and [E] to get in"
            : $"The {def.Name} stands by the counter   ·   look at it and [E] to ride";

        /// <summary>How the rider gets off: a boat only where a pier or the shore is in reach (doc 04 §3.3).</summary>
        public static string GetOff(ClientWorld world, ClientVehicle v)
        {
            if (!v.Def.OnWater) return $"{GetOffKey} get off";
            return Sim.Players.PlayerMovement.Landing(world.Map, world.Constructs, world.Local.X, world.Local.Z, out _, out _)
                ? $"{GetOffKey} get out" : "row to a pier or the shore to get out";
        }

        /// <summary>The event feed's line for somebody getting on.</summary>
        public static string Mounted(ClientWorld world, EntityId player, VehicleDef def)
        {
            if (player == world.LocalId && def.OnWater) return $"You are in the {def.Name}   ·   {GetOffKey} by a pier or the shore gets out   ·   [E] opens its locker";
            if (player == world.LocalId) return $"You are on the {def.Name}   ·   {GetOffKey} gets off   ·   [E] opens its rack";
            string who = world.Players.TryGetValue(player, out var p) ? p.Name : "Someone";
            return $"{who} got on a {def.Name}";
        }

        /// <summary>"fuel 4:32 of 10:00": a tank's driving left.</summary>
        public static string FuelText(ClientVehicle v) => $"fuel {Clock(v.Fuel)} of {Clock(v.Def.TankSeconds)}";

        private static string FuelNote(ClientVehicle v) => !v.Def.Fuelled ? "" : v.Fuel <= 0f ? Dot + "the tank is dry" : Dot + FuelText(v);

        /// <summary>Why the tank was not filled.</summary>
        public static string RefuelRefused(OpResult result) => result switch
        {
            OpResult.TankFull => "The tank takes no more",
            OpResult.NoOilCan => "No Oil Can in your pockets",
            OpResult.OutOfRange => "Too far away to refuel it",
            OpResult.Dead => "Not while you are down",
            OpResult.BadRequest => "It is not there any more",
            _ => "",
        };

        /// <summary>"Stone x2": what rebuilding a ruin of the building takes (doc 05 §5).</summary>
        public static string RuinCost(BuildingDef def)
        {
            var parts = new List<string>();
            foreach (var input in def.Recipe.Inputs)
            {
                int n = BuildRules.RuinCost(input.Count, def.RuinRebuildRatio);
                if (n > 0) parts.Add($"{input.Item.Name} {Count(n)}");
            }
            return parts.Count == 0 ? "nothing" : string.Join(", ", parts);
        }

        private static string AsItWas(BuildingDef def) =>
            def.HasConsole ? ", with its route" : def.FilterOutputs > 0 ? ", with its filters" : "";

        /// <summary>The event feed's line for a ruin the team's insurance stood up again (doc 10 §4.4 Insured).</summary>
        public static string InsuredRebuilt(BuildingDef def) => $"Insured: the {def.Name} stands again{AsItWas(def)}";

        /// <summary>The event feed's line for a ruin rebuilt or cleared away.</summary>
        public static string RuinGone(ClientWorld world, RuinEvent e, BuildingDef def)
        {
            string who = e.Player == world.LocalId ? "You" : world.Players.TryGetValue(e.Player, out var p) ? p.Name : "Someone";
            return e.Rebuilt ? $"{who} rebuilt the {def.Name}" : $"{who} cleared away the ruin of the {def.Name}";
        }

        /// <summary>Why a ruin was not rebuilt or cleared.</summary>
        public static string RuinRefused(OpResult result) => result switch
        {
            OpResult.WrongPhase => "A ruin is rebuilt in Prep; in Delivery it can only be cleared away",
            OpResult.MissingMaterials => "Not enough in your pockets to rebuild it",
            OpResult.OutOfRange => "Too far away",
            OpResult.Occupied => "Somebody stands in the way",
            OpResult.Dead => "Not while you are down",
            OpResult.BadRequest => "It is not there any more",
            _ => "",
        };

        /// <summary>"2×": how many times as often an operated turret fires.</summary>
        private static string Rate(float rate) => rate.ToString("0.#", CultureInfo.InvariantCulture) + "×";

        /// <summary>The weapons line at a turret's controls.</summary>
        public static string TurretWeapons(BuildingDef turret)
        {
            float seconds = turret.ShotSeconds / Math.Max(1f, turret.OperatedRate);
            return $"[LMB] {turret.Name.ToLowerInvariant()}, a shot every {seconds.ToString("0.##", CultureInfo.InvariantCulture)} s, {turret.ShotRange.ToString("0", CultureInfo.InvariantCulture)} m";
        }

        /// <summary>Why the turret's controls were not had.</summary>
        public static string OperateRefused(OpResult result) => result switch
        {
            OpResult.Manned => "Somebody is at its controls",
            OpResult.OutOfRange => "Too far away to take its controls",
            OpResult.AlreadyRiding => "Not from a saddle",
            OpResult.Dead => "Not while you are down",
            OpResult.BadRequest => "It is not there any more",
            _ => "",
        };

        /// <summary>Why the saddle was not had.</summary>
        public static string MountRefused(OpResult result) => result switch
        {
            OpResult.Ridden => "Somebody is on it",
            OpResult.OutOfRange => "Too far away to get on",
            OpResult.AlreadyRiding => "You are in a saddle already",
            OpResult.NoFuel => "Out of fuel: an Oil Can in the hand fills it",
            OpResult.Dead => "Not while you are down",
            OpResult.BadRequest => "It is not there any more",
            _ => "",
        };

        /// <summary>The event feed's line for a blueprint the team has bought: what it can build now (or unlock).</summary>
        public static string BlueprintBought(ClientWorld world, ShopItemDef blueprint)
        {
            var names = new List<string>();
            foreach (var recipe in world.Content.Recipes)
                if (recipe.Blueprint == blueprint) names.Add(recipe.Building.Name);
            if (names.Count > 0) return $"{blueprint.Name}: the team can build {string.Join(" and ", names)} now   ·   [B]";
            return blueprint.Id == MiniMapView.BlueprintId
                ? $"{blueprint.Name}: corner minimap unlocked for the team"
                : $"The team owns the {blueprint.Name}";
        }

        /// <summary>The event feed's line for what was built.</summary>
        public static string Built(ClientWorld world, EntityId player, BuildingDef def, int count = 1)
        {
            bool me = player == world.LocalId;
            string who = me ? "You" : world.Players.TryGetValue(player, out var p) ? p.Name : "Someone";
            return count == 1 ? $"{who} built {WithArticle(def.Name)}" : $"{who} built {count.ToString(CultureInfo.InvariantCulture)} {def.Name}s";
        }

        /// <summary>The event feed's line for what is gone: taken down, or broken by the raiders.</summary>
        /// <summary>The Repair Hammer made it whole: "You mended the Stone Wall", "Ann mended the Post Office".</summary>
        public static string Repaired(ClientWorld world, EntityId player, BuildingDef? def)
        {
            string who = player == world.LocalId ? "You" : world.Players.TryGetValue(player, out var p) ? p.Name : "Someone";
            return $"{who} mended the {(def == null ? "Post Office" : def.Name)}";
        }

        /// <summary>
        /// The Repair Hammer in the hand (doc 05 §4; design choice 139): what it is held at, as the server
        /// will judge it, from the local carrier; null and false when nothing hurt is before them.
        /// </summary>
        public static Construct? RepairTarget(ClientWorld world, int heldSlot, out bool postOffice, out ItemDef? hammer)
        {
            postOffice = false;
            hammer = world.HasLocal && !world.Local.Dead && world.LocalTurret == null && world.LocalRide == null && RepairRules.IsOpen(world.Global.Phase)
                ? RepairRules.Hammer(world.Content, world.Hotbar, heldSlot) : null;
            if (hammer == null) return null;
            bool hurt = world.PostOfficeHp > 0 && world.PostOfficeHp < world.PostOfficeMaxHp;
            return RepairRules.Target(world.Map, world.Constructs, world.Local.X, world.Local.Z, Sim.Players.PlayerInput.YawToRadians(world.Local.Yaw), hurt, out postOffice);
        }

        /// <summary>
        /// The health of what the Repair Hammer in the hand is held at, 0..1, for the HUD's target bar
        /// (doc 09 §3); -1 with nothing hurt before it or no hammer in the hand.
        /// </summary>
        public static float RepairTargetHealth(ClientWorld world, int heldSlot)
        {
            var c = RepairTarget(world, heldSlot, out bool po, out var hammer);
            if (hammer == null || (c == null && !po)) return -1f;
            return c == null ? world.PostOfficeHp / (float)world.PostOfficeMaxHp : c.Hp / (float)c.MaxHp;
        }

        /// <summary>
        /// The line the Repair Hammer puts up at what is hurt: "Mend the Stone Wall  [hold LMB]   ·   600 / 800 HP
        /// ·   Stone x1 a full bar"; red, "… mending it takes Stone", with none of an input in the pockets.
        /// Empty with nothing hurt before it, or no hammer in the hand.
        /// </summary>
        public static string RepairPrompt(ClientWorld world, int heldSlot, out PromptTone tone)
        {
            tone = PromptTone.Neutral;
            var c = RepairTarget(world, heldSlot, out bool po, out var hammer);
            if (hammer == null || (c == null && !po)) return "";
            string name = c == null ? "Post Office" : c.Def.Name;
            int hp = c == null ? world.PostOfficeHp : c.Hp, max = c == null ? world.PostOfficeMaxHp : c.MaxHp;
            string health = $"{hp.ToString(CultureInfo.InvariantCulture)} / {max.ToString(CultureInfo.InvariantCulture)} HP";
            var missing = RepairRules.Missing(world.Content, c, po, hammer, world.Hotbar, world.Inventory, world.ActiveBackpack);
            if (missing != null)
            {
                tone = PromptTone.Mismatch;
                return Card($"{Upper(name)}{Dot}{health}", $"Mending it takes {missing.Name}");
            }
            string cost = RepairCost(world, c, hammer);
            return Card($"{Upper(name)}{Dot}{health}", $"[hold LMB] Mend{(cost.Length > 0 ? Dot + cost + " a full bar" : "")}");
        }

        /// <summary>What a full bar of HP takes with the hammer: "Stone x1", "Log x0.75, Iron Ingot x0.25"; the Post Office "Log x7.5".</summary>
        public static string RepairCost(ClientWorld world, Construct? c, ItemDef hammer)
        {
            if (hammer.RepairCostRatio <= 0f) return "";
            if (c == null)
            {
                float logs = world.Content.Balance.GetFloat("postOfficeRepairLogs") * hammer.RepairCostRatio;
                return logs > 0f ? $"{world.Content.Item(RepairRules.PostOfficeItem).Name} x{logs.ToString("0.##", CultureInfo.InvariantCulture)}" : "";
            }
            if (c.Def.Recipe == null) return "";
            var parts = new List<string>();
            foreach (var input in c.Def.Recipe.Inputs)
                parts.Add($"{input.Item.Name} x{RepairRules.PerFullBar(input, hammer).ToString("0.##", CultureInfo.InvariantCulture)}");
            return string.Join(", ", parts);
        }

        /// <summary>The weapons line with the Repair Hammer in the hand.</summary>
        public static string RepairWeapons(ItemDef hammer, int cannonAmmo) =>
            $"[LMB] mend, {hammer.RepairPerSecond.ToString("0", CultureInfo.InvariantCulture)} HP a second   ·   [RMB] mail cannon{(cannonAmmo > 0 ? " x" + cannonAmmo.ToString(CultureInfo.InvariantCulture) : ": no Small Package")}";

        public static string Unbuilt(ClientWorld world, EntityId player, BuildingDef def, bool destroyed)
        {
            if (destroyed) return $"The raiders broke {WithArticle(def.Name)}: its ruin is left, rebuilt in Prep for half its cost";
            bool me = player == world.LocalId;
            string who = me ? "You" : world.Players.TryGetValue(player, out var p) ? p.Name : "Someone";
            return $"{who} took down {WithArticle(def.Name)}";
        }

        /// <summary>The event feed's line for the specials of the shift that begins; empty when there are none.</summary>
        public static string ShopSpecials(ClientWorld world)
        {
            string names = "";
            foreach (var def in world.ShopSpecials) names += (names.Length > 0 ? ", " : "") + def.Name;
            return names.Length > 0 ? $"On special at the shop: {names}" : "";
        }

        /// <summary>The name of the stack in the hand; what can be used says with which key.</summary>
        public static string Held(ClientWorld world, ItemStack stack)
        {
            string name = Stack(world, stack);
            return stack.Kind == StackKind.Item && world.Content.Items[stack.DefIndex].Heal > 0 ? $"{name}   ·   {UseKey} use" : name;
        }

        /// <summary>The tracker row of what is waiting: mail not yet delivered and the complaint meter.</summary>
        public static string Status(in GlobalState g) => $"Backlog {g.Backlog}   ·   Complaint {g.Complaint}";

        /// <summary>The tracker row of the shift's work so far.</summary>
        public static string Tally(in GlobalState g) => $"Delivered {g.Deliveries}   ·   Misdelivered {g.Misdeliveries}";

        /// <summary>
        /// The head of the inventory screen in a run (UI polish plan item 4: off the HUD's corner): "Delivered 4
        /// ·   Misdelivered 2   ·   Backlog 3   ·   Complaint 1"; nothing between runs.
        /// </summary>
        public static string ShiftTally(in GlobalState g) =>
            !RunModes.HasMailEconomy(g.Mode) || g.Phase is RunPhase.Lobby or RunPhase.Generating or RunPhase.Results ? "" : $"{Tally(g)}   ·   {Status(g)}";

        /// <summary>What the two triggers do, beside the hotbar while there is something to hit.</summary>
        /// <summary>Doc 05 §1.2: the Slingshot in the hand, its shots (five a Stone), and the cannon still on the other button.</summary>
        public static string SlingWeapons(int shots, int cannonAmmo) =>
            (shots > 0 ? $"[LMB] slingshot, {CountAndKind("shot", shots)}" : "[LMB] slingshot: no Stone")
            + $"   ·   [RMB] mail cannon{(cannonAmmo > 0 ? " x" + cannonAmmo.ToString(CultureInfo.InvariantCulture) : ": no Small Package")}";

        /// <summary>Doc 05 §1.2 (ML-52): a data-driven shop weapon in the hand, showing shots/volleys loaded or boomerang flight state, with the cannon on RMB.</summary>
        public static string HeldWeapon(ItemDef item, int shots, bool boomerangOut, int cannonAmmo)
        {
            var w = item.Weapon;
            string name = item.Name.ToLowerInvariant();
            string primary;
            if (w == null) primary = $"[LMB] {name}";
            else if (w.Ammo != null)
            {
                string unit = w.Kind == WeaponKind.Spread ? "volley" : "shot";
                primary = shots > 0 ? $"[LMB] {name}, {CountAndKind(unit, shots)}" : $"[LMB] {name}: no {w.Ammo.Name}";
            }
            else if (w.Kind == WeaponKind.Boomerang)
                primary = boomerangOut ? $"[LMB] {name}: in flight" : $"[LMB] {name}, throw";
            else
                primary = $"[LMB] {name}, stab";
            return primary + $"   ·   [RMB] mail cannon{(cannonAmmo > 0 ? " x" + cannonAmmo.ToString(CultureInfo.InvariantCulture) : ": no Small Package")}";
        }

        public static string Weapons(int cannonAmmo) =>
            cannonAmmo > 0 ? $"[LMB] hammer   ·   [RMB] mail cannon x{cannonAmmo}" : "[LMB] hammer   ·   [RMB] mail cannon: no Small Package";

        /// <summary>"x12" on a stack and on a loot card.</summary>
        public static string Count(int count) => "x" + count.ToString(CultureInfo.InvariantCulture);

        public const string MatchWord = "MATCH";
        public const string MismatchWord = "WRONG ADDRESS";
        public const string ClosedWord = "closed";

        /// <summary>
        /// The line under the crosshair: what is looked at (<see cref="Prompt"/>), but the Repair Hammer's mend
        /// line where nothing is, or where what is offers nothing to do — the e36633c playtest held the hammer
        /// at the hurt Post Office beside the counter in Delivery and read "Shop · closed" over the right bar.
        /// </summary>
        public static string FocusPrompt(ClientWorld world, in InteractPrompt p, int heldSlot, out PromptTone tone)
        {
            string line = Prompt(world, p, out tone);
            bool idle = line.Length == 0 || (p.Kind == InteractKind.OpenShop && p.ShopClosed);
            if (!idle) return line;
            string mend = RepairPrompt(world, heldSlot, out var mendTone);
            if (mend.Length == 0) return line;
            tone = mendTone;
            return mend;
        }

        /// <summary>Between the parts of a prompt's line.</summary>
        public const string Dot = "  ·  ";
        /// <summary>The marks a delivery row ends with (the theme's faces draw them, UI polish plan item 2).</summary>
        public const string MatchGlyph = "✓", MismatchGlyph = "✕";

        /// <summary>A prompt card: the noun line, then each verb row that says something, a line each.</summary>
        public static string Card(string noun, params string[] rows)
        {
            var text = new System.Text.StringBuilder(noun);
            foreach (string row in rows)
                if (row.Length > 0) text.Append('\n').Append(row);
            return text.ToString();
        }

        private static string Upper(string name) => name.ToUpperInvariant();

        /// <summary>
        /// The interact prompt as a card (UI polish plan item 5; ref Peak, Valheim): a noun line ("MAILBOX  ·  2
        /// Larch Lane") over verb rows, each led by its key ("[hold E] Deliver 3 Letters for 2 Larch Lane ✓"),
        /// one row a line; the HUD draws a leading [key] as a keycap. No explanatory clauses: "Closed until
        /// Delivery". The HUD draws the tick or cross that goes with <paramref name="tone"/> beside it. The game
        /// never hides a mismatch.
        /// </summary>
        public static string Prompt(ClientWorld world, in InteractPrompt p, out PromptTone tone)
        {
            tone = PromptTone.Neutral;
            switch (p.Kind)
            {
                case InteractKind.OpenIntake: return Card("INTAKE", "[E] Open");
                case InteractKind.CloseIntake: return Card("INTAKE", "[E] Close");
                case InteractKind.OpenChest: return Card(Upper(ChestTitle(p)), "[E] Open");
                case InteractKind.CloseChest: return Card(Upper(ChestTitle(p)), "[E] Close");
                case InteractKind.OpenBag: return Card($"{Upper(BagName(world, p.Bag!.Owner))}{Dot}gone in {Clock(world.BagSecondsLeft(p.Bag))}", "[E] Open");
                case InteractKind.CloseBag: return Card($"{Upper(BagName(world, p.Bag!.Owner))}{Dot}gone in {Clock(world.BagSecondsLeft(p.Bag))}", "[E] Close");
                case InteractKind.OpenShop:
                    return p.ShopClosed ? Card($"SHOP{Dot}{ClosedWord}", "Open in Prep and at Payday") : Card("SHOP", "[E] Open");
                case InteractKind.CloseShop: return Card("SHOP", "[E] Close");
                case InteractKind.Configure when p.Built!.Def.HasConsole: return Card(Upper(p.Built.Def.Name), "[E] Open the route console");
                case InteractKind.CloseFilters when p.Built!.Def.HasConsole: return Card(Upper(p.Built.Def.Name), "[E] Close the route console");
                case InteractKind.Configure: return Card(Upper(p.Built!.Def.Name), "[E] Set the filters");
                case InteractKind.CloseFilters: return Card(Upper(p.Built!.Def.Name), "[E] Close the filters");
                case InteractKind.Mount:
                {
                    var v = p.Vehicle!;
                    string noun = Upper(v.Def.Name);
                    if (v.Def.OnWater && !v.Def.Fuelled) return Card(noun, "[E] Get in");
                    if (!v.Def.Fuelled) return Card(noun, "[E] Ride");
                    return v.Fuel <= 0f ? Card($"{noun}{Dot}out of fuel", "An Oil Can in the hand fills it")
                        : v.NpcDriving ? Card(noun, "[E] Take the wheel")
                        : Card($"{noun}{Dot}{FuelText(v)}", "[E] Drive");
                }
                case InteractKind.Refuel: return Card($"{Upper(p.Vehicle!.Def.Name)}{Dot}{FuelText(p.Vehicle)}", "[E] Refuel with an Oil Can");
                case InteractKind.RebuildRuin:
                {
                    string noun = $"RUIN{Dot}{p.Built!.Def.Name}", cost = RuinCost(p.Built.Def);
                    switch (world.RebuildState(p.Built))
                    {
                        case OpResult.Ok: return Card(noun, $"[E] Rebuild{Dot}{cost}, half its cost{AsItWas(p.Built.Def)}");
                        case OpResult.MissingMaterials: tone = PromptTone.Mismatch; return Card(noun, $"Rebuilding it takes {cost}");
                        default: tone = PromptTone.Mismatch; return Card(noun, Capitalised(PlaceReason(world, p.Built.Def.Recipe, world.RebuildState(p.Built))));
                    }
                }
                case InteractKind.ClearRuin: return Card($"RUIN{Dot}{p.Built!.Def.Name}", "[E] Clear it away");
                case InteractKind.OperateTurret: return Card(Upper(p.Built!.Def.Name), $"[E] Operate{Dot}by hand, {Rate(p.Built.Def.OperatedRate)} the rate");
                case InteractKind.LeaveTurret: return Card($"{Upper(p.Built!.Def.Name)}{Dot}at the controls", "[LMB] Fire where you look", "[E] Let go");
                case InteractKind.OpenRack: return Card($"{Upper(ContainerTitle(p.Vehicle!.Def.Cargo))}{FuelNote(p.Vehicle)}", "[E] Open", GetOff(world, p.Vehicle));
                case InteractKind.CloseRack: return Card($"{Upper(ContainerTitle(p.Vehicle!.Def.Cargo))}{FuelNote(p.Vehicle)}", "[E] Close", GetOff(world, p.Vehicle));
                case InteractKind.Harvest:
                {
                    var node = p.Node!;
                    var tool = HarvestTool(world.Content, node);
                    string noun = Upper(node.Name);
                    if (p.NodeState == OpResult.NeedsTool)
                    {
                        tone = PromptTone.Mismatch;
                        return Card(noun, $"Needs {WithArticle(tool?.Name ?? "tool")} in the hand");
                    }
                    string gives = $"{node.Item.Name} {Count(p.NodeYield)}";
                    if (p.NodeState == OpResult.DoesNotFit)
                    {
                        tone = PromptTone.Mismatch;
                        return Card(noun, $"No room in your pockets for {gives}");
                    }
                    // Bare hands on a tree: it can be done, and it can be done better.
                    string better = tool != null && p.NodeYield < node.Yield ? $" (more with {WithArticle(tool.Name)})" : "";
                    string left = p.NodeHitsLeft == 1 ? "1 hit left" : $"{p.NodeHitsLeft} hits left";
                    return Card($"{noun}{Dot}{left}", $"[hold E] {Capitalised(node.Verb)}{Dot}{gives} a hit{better}");
                }
                case InteractKind.PushBelt:
                {
                    var def = p.Built!.Def;
                    float mult = world.Belts.PushMultiplier;
                    if (p.Pushing)
                    {
                        tone = PromptTone.Match;
                        return Card(Upper(def.Name), $"Pushing{Dot}{(def.Speed * mult).ToString("0.0", CultureInfo.InvariantCulture)} m/s");
                    }
                    string take = p.BeltHasItem ? "[tap E] Take mail" : "";
                    return Card(Upper(def.Name), $"[hold E] Push{Dot}×{mult.ToString("0.0", CultureInfo.InvariantCulture)} while held", take);
                }
                case InteractKind.Deliver:
                {
                    var dest = p.Destination!;
                    string noun = $"{DestinationNoun(dest)}{Dot}{dest.Label}";
                    if (p.MailboxClosed) return Card($"{noun}{Dot}{ClosedWord}", "Closed until Delivery");
                    string all = p.MatchingStacks > 0 ? $"[F] Deliver all matching ({p.MatchingStacks})" : "";
                    if (p.Stack == null) return Card(noun, "Select mail (2–8) to deliver", all);
                    if (!p.KindAccepted)
                    {
                        tone = PromptTone.Mismatch;
                        return Card(noun, $"{Name(world.Content, p.Stack.Stack)} does not fit {(dest.Units > 0 ? "these boxes" : "this mailbox")}");
                    }
                    tone = p.AddressMatches ? PromptTone.Match : PromptTone.Mismatch;
                    string verdict = p.AddressMatches ? MatchWord : MismatchWord;
                    // Doc 05 §6: the wrong box for cursed mail says what it will bring.
                    string curse = p.Stack.Stack.Cursed && !p.AddressMatches ? CursedWarning : "";
                    return Card($"{noun}{Dot}{verdict}", $"[hold E] Deliver {Stack(world, p.Stack.Stack)} {(p.AddressMatches ? MatchGlyph : MismatchGlyph)}", curse, all);
                }
                default: return "";
            }
        }
    }
}
