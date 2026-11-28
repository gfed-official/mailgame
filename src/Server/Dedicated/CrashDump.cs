using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace PerformativeMail.Server.Dedicated
{
    /// <summary>
    /// What a dedicated server writes when its tick or its transport throws (doc 07 §7.2, doc 12 M5
    /// "crash RunSnapshot dump"): crash-&lt;UTC&gt;.json with the last Payday's <see cref="RunSnapshot"/>,
    /// a best-effort one of the moment, the exception, the last log lines, the content hash and the
    /// protocol version. For investigation only.
    /// </summary>
    public static class CrashDump
    {
        public sealed class Report
        {
            public string WrittenUtc { get; init; } = "";
            public string Where { get; init; } = "";
            public string ExceptionType { get; init; } = "";
            public string Message { get; init; } = "";
            public string StackTrace { get; init; } = "";
            public string? Inner { get; init; }
            public string ContentHash { get; init; } = "";
            public string ProtocolVersion { get; init; } = "";
            public string ProtocolHash { get; init; } = "";
            public string Options { get; init; } = "";
            public double UptimeSeconds { get; init; }
            public RunSnapshot? LastPayday { get; init; }
            public RunSnapshot? AtCrash { get; init; }
            public string? AtCrashProblem { get; init; }
            public List<string> LastLog { get; init; } = new List<string>();
        }

        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { WriteIndented = true };

        /// <summary>Writes the report into <paramref name="dir"/> (made if missing) and returns the file's path.</summary>
        public static string Write(string dir, Report report, DateTime utc)
        {
            Directory.CreateDirectory(dir);
            string stamp = utc.ToString("yyyyMMdd'T'HHmmss'.'fff'Z'", CultureInfo.InvariantCulture);
            string path = Path.Combine(dir, $"crash-{stamp}.json");
            // Two crashes in one millisecond (the handler and the hook) must not overwrite each other.
            for (int n = 2; File.Exists(path); n++) path = Path.Combine(dir, $"crash-{stamp}-{n}.json");
            File.WriteAllText(path, JsonSerializer.Serialize(report, Json));
            return path;
        }

        public static Report Read(string path) => JsonSerializer.Deserialize<Report>(File.ReadAllText(path))!;
    }
}
