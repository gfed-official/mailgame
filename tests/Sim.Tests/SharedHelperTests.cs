using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>No test or shot driver file declares its own copy of a shared helper.</summary>
    public class SharedHelperTests
    {
        private static readonly string[] ScanRoots = { "tests", Path.Combine("src", "App") };

        private static readonly HashSet<string> Excluded = new HashSet<string>
        {
            "tests/Sim.Tests/TestContent.cs",
            "src/App/ShotDriverBase.cs",
            "src/App/Boot.cs",
            "src/App/SmokeDriver.cs",
            "src/App/DebugWorldDriver.cs",
            "src/App/BoatRouteSmoke.cs",
            "src/App/BotDriver.cs",
            "src/App/PerfCapture.cs",
            "src/App/HudBounds.cs",
        };

        private static string RepoDir([CallerFilePath] string self = "") =>
            Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(self)))!;

        [Fact]
        public void NoFileDeclaresASharedHelper()
        {
            string repo = RepoDir();
            string names = string.Join("|", SimDriver.NoLocalCopies.Keys);
            var declaration = new Regex($@"^\s*(?:(?:public|private|protected|internal|static|async|override|virtual|new)\s+)*(?!(?:return|await|throw|new|else|yield)\b)\w[\w<>\[\]?.]*\s+({names})\s*\(");
            var clones = new List<string>();
            var files = ScanRoots
                .SelectMany(root => Directory.GetFiles(Path.Combine(repo, root), "*.cs", SearchOption.AllDirectories))
                .OrderBy(f => f);
            foreach (string file in files)
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
                string rel = Path.GetRelativePath(repo, file).Replace('\\', '/');
                if (Excluded.Contains(rel)) continue;
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    var m = declaration.Match(lines[i]);
                    if (!m.Success) continue;
                    string name = m.Groups[1].Value;
                    var (use, under) = SimDriver.NoLocalCopies[name];
                    if (!rel.StartsWith(under)) continue;
                    clones.Add($"{rel}:{i + 1} declares {name}; use {use} instead of a local copy");
                }
            }
            Assert.True(clones.Count == 0, string.Join("\n", clones));
        }
    }
}
