using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;

namespace PerformativeMail.Client.Meta
{
    /// <summary>One line of <see cref="MetaProfile.RecentRuns"/> (doc 08 §3.8).</summary>
    public sealed class RecentRun
    {
        public string SeedString = "";
        public int ShiftsCompleted;
        public bool Victory;
        public int Score;
        public int Players;
        /// <summary>Local date the run ended, "yyyy-MM-dd".</summary>
        public string Date = "";
    }

    /// <summary>
    /// What a player keeps between runs (doc 07 §7.1, doc 08 §3.8): Postal Rank XP, lifetime stats
    /// and the last ten runs. It lives on the player's own machine; the server never sees it.
    /// The unlocks are what the rank has opened (<see cref="RankUnlocks"/>), written for the file's reader; cosmetics and
    /// settings are in the file format but nothing fills them yet.
    /// </summary>
    public sealed class MetaProfile
    {
        public const int MaxRecentRuns = 10;

        public string ProfileId = "";
        public string DisplayName = "";
        public int RankXp;
        public int Runs, Wins, BestShift, Deliveries, Misdeliveries, BestScore;
        /// <summary>What the rank has opened; the tracker fills it from the content (doc 08 §3.8).</summary>
        public ProfileUnlocks Unlocks = new ProfileUnlocks();
        /// <summary>Newest first.</summary>
        public readonly List<RecentRun> RecentRuns = new List<RecentRun>();
        /// <summary>The onboarding tips (doc 09 §6) done or put away, never shown again (<see cref="TipTracker"/>; design choice 173).</summary>
        public readonly List<string> TipsDone = new List<string>();
        /// <summary>The achievements earned (doc 10 §8, <see cref="Looks"/>); each opens a cosmetic.</summary>
        public readonly List<string> Achievements = new List<string>();
        /// <summary>The uniform and the cap worn (doc 08 §3.8 "cosmetics"), content ids; empty for the defaults.</summary>
        public string Uniform = "", Cap = "", CarrierStyle = "";

        /// <summary>The id worn of a kind; empty for the default.</summary>
        public string Worn(CosmeticKind kind) => kind switch { CosmeticKind.Uniform => Uniform, CosmeticKind.Cap => Cap, _ => CarrierStyle };

        public void Wear(CosmeticDef c)
        {
            string id = c.Index == 0 ? "" : c.Id;
            if (c.Kind == CosmeticKind.Uniform) Uniform = id;
            else if (c.Kind == CosmeticKind.Cap) Cap = id;
            else CarrierStyle = id;
        }

        public static MetaProfile Create(string displayName) =>
            new MetaProfile { ProfileId = "local:" + Guid.NewGuid().ToString("N"), DisplayName = displayName };

        /// <summary>
        /// The account id a server knows this player by from one connection to the next (doc 06 §6),
        /// until a platform gives a real one: the profile id in 64 bits, never 0.
        /// </summary>
        public ulong AccountId
        {
            get
            {
                var h = Fnv64.Create();
                h.Add(ProfileId);
                return h.Value == 0 ? 1 : h.Value;
            }
        }

        /// <summary>Rank 1 is where everybody starts; each <paramref name="xpPerRank"/> XP is one rank more (doc 01 §5.1).</summary>
        public int Rank(int xpPerRank) => 1 + RankXp / Math.Max(1, xpPerRank);

        /// <summary>XP earned inside the current rank, 0 .. <paramref name="xpPerRank"/> − 1.</summary>
        public int XpIntoRank(int xpPerRank) => RankXp % Math.Max(1, xpPerRank);

        public void AddRun(RecentRun run)
        {
            RecentRuns.Insert(0, run);
            if (RecentRuns.Count > MaxRecentRuns) RecentRuns.RemoveRange(MaxRecentRuns, RecentRuns.Count - MaxRecentRuns);
        }

        public string ToJson()
        {
            using var stream = new MemoryStream();
            using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteString("profileId", ProfileId);
                w.WriteString("displayName", DisplayName);
                w.WriteNumber("rankXp", RankXp);
                w.WriteStartObject("unlocks");
                foreach (var (name, list) in new[] { ("kits", Unlocks.Kits), ("archetypes", Unlocks.Archetypes), ("perkPools", Unlocks.PerkPools), ("cosmetics", Unlocks.Cosmetics) })
                {
                    w.WriteStartArray(name);
                    foreach (string id in list) w.WriteStringValue(id);
                    w.WriteEndArray();
                }
                w.WriteNumber("stampTiers", Unlocks.StampTiers);
                w.WriteNumber("perkDropBonus", Unlocks.PerkDropBonus);
                w.WriteEndObject();
                w.WriteStartObject("cosmetics");
                w.WriteString("uniform", Uniform);
                w.WriteString("cap", Cap);
                w.WriteString("style", CarrierStyle);
                w.WriteEndObject();
                w.WriteStartArray("achievements");
                foreach (string id in Achievements) w.WriteStringValue(id);
                w.WriteEndArray();
                w.WriteStartObject("stats");
                w.WriteNumber("runs", Runs);
                w.WriteNumber("wins", Wins);
                w.WriteNumber("bestShift", BestShift);
                w.WriteNumber("deliveries", Deliveries);
                w.WriteNumber("misdeliveries", Misdeliveries);
                w.WriteNumber("bestScore", BestScore);
                w.WriteEndObject();
                w.WriteStartArray("recentRuns");
                foreach (var run in RecentRuns)
                {
                    w.WriteStartObject();
                    w.WriteString("seedString", run.SeedString);
                    w.WriteNumber("shiftsCompleted", run.ShiftsCompleted);
                    w.WriteBoolean("victory", run.Victory);
                    w.WriteNumber("score", run.Score);
                    w.WriteNumber("players", run.Players);
                    w.WriteString("date", run.Date);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("tipsDone");
                foreach (string id in TipsDone) w.WriteStringValue(id);
                w.WriteEndArray();
                w.WriteStartObject("settings");
                w.WriteEndObject();
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        /// <summary>Reads a profile; missing fields keep their defaults. Throws <see cref="FormatException"/> on a file that is not a profile.</summary>
        public static MetaProfile FromJson(string json)
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json); }
            catch (JsonException e) { throw new FormatException("profile: " + e.Message, e); }
            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new FormatException("profile: not a JSON object");
                var profile = new MetaProfile
                {
                    ProfileId = Str(root, "profileId"),
                    DisplayName = Str(root, "displayName"),
                    RankXp = Int(root, "rankXp"),
                };
                if (profile.ProfileId.Length == 0) throw new FormatException("profile: no profileId");
                if (root.TryGetProperty("unlocks", out var unlocks) && unlocks.ValueKind == JsonValueKind.Object)
                {
                    Strs(unlocks, "kits", profile.Unlocks.Kits);
                    Strs(unlocks, "archetypes", profile.Unlocks.Archetypes);
                    Strs(unlocks, "perkPools", profile.Unlocks.PerkPools);
                    Strs(unlocks, "cosmetics", profile.Unlocks.Cosmetics);
                    profile.Unlocks.StampTiers = Int(unlocks, "stampTiers");
                    // Migrate legacy saves written before the Draft removal (rerolls >= 2 -> Rank 4 Lucky Drops +25%).
                    if (unlocks.TryGetProperty("perkDropBonus", out _))
                        profile.Unlocks.PerkDropBonus = Int(unlocks, "perkDropBonus");
                    else
                        profile.Unlocks.PerkDropBonus = Int(unlocks, "rerolls") >= 2 ? 25 : 0;
                }
                bool hasBestShift = false;
                if (root.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Object)
                {
                    profile.Runs = Int(stats, "runs");
                    profile.Wins = Int(stats, "wins");
                    if (stats.TryGetProperty("bestShift", out _)) { hasBestShift = true; profile.BestShift = Int(stats, "bestShift"); }
                    profile.Deliveries = Int(stats, "deliveries");
                    profile.Misdeliveries = Int(stats, "misdeliveries");
                    profile.BestScore = Int(stats, "bestScore");
                }
                if (root.TryGetProperty("recentRuns", out var runs) && runs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var r in runs.EnumerateArray())
                    {
                        if (r.ValueKind != JsonValueKind.Object || profile.RecentRuns.Count >= MaxRecentRuns) continue;
                        var recent = new RecentRun
                        {
                            SeedString = Str(r, "seedString"),
                            ShiftsCompleted = Int(r, "shiftsCompleted"),
                            Victory = r.TryGetProperty("victory", out var v) && v.ValueKind == JsonValueKind.True,
                            Score = Int(r, "score"),
                            Players = Int(r, "players"),
                            Date = Str(r, "date"),
                        };
                        profile.RecentRuns.Add(recent);
                        // Safe migration for pre-endless saves lacking stats.bestShift.
                        if (!hasBestShift && recent.ShiftsCompleted > profile.BestShift) profile.BestShift = recent.ShiftsCompleted;
                    }
                }
                Strs(root, "tipsDone", profile.TipsDone);
                Strs(root, "achievements", profile.Achievements);
                if (root.TryGetProperty("cosmetics", out var worn) && worn.ValueKind == JsonValueKind.Object)
                {
                    profile.Uniform = Str(worn, "uniform");
                    profile.Cap = Str(worn, "cap");
                    profile.CarrierStyle = Str(worn, "style");
                }
                return profile;
            }
        }

        private static void Strs(JsonElement obj, string name, List<string> into)
        {
            if (!obj.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
            foreach (var v in arr.EnumerateArray())
                if (v.ValueKind == JsonValueKind.String) into.Add(v.GetString() ?? "");
        }

        private static string Str(JsonElement obj, string name) =>
            obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        /// <summary>Counters never go below zero, whatever the file says.</summary>
        private static int Int(JsonElement obj, string name) =>
            obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? Math.Max(0, n) : 0;
    }
}
