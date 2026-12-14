using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>No test file declares its own copy of a helper SimDriver shares.</summary>
    public class SharedHelperTests
    {
        private static string TestsDir([CallerFilePath] string self = "") => Path.GetDirectoryName(Path.GetDirectoryName(self))!;

        [Fact]
        public void NoTestFileDeclaresASharedHelper()
        {
            string tests = TestsDir();
            string names = string.Join("|", SimDriver.NoLocalCopies.Select(r => r.Name).Distinct());
            var declaration = new Regex($@"^\s*(?:(?:public|private|protected|internal|static|async|override|virtual|new)\s+)*(?!(?:return|await|throw|new|else|yield)\b)\w[\w<>\[\]?.]*\s+({names})\s*\(");
            var clones = new List<string>();
            foreach (string file in Directory.GetFiles(tests, "*.cs", SearchOption.AllDirectories).OrderBy(f => f))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
                string rel = Path.GetRelativePath(tests, file).Replace('\\', '/');
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    var m = declaration.Match(lines[i]);
                    if (!m.Success) continue;
                    string name = m.Groups[1].Value;
                    foreach (var rule in SimDriver.NoLocalCopies)
                    {
                        if (rule.Name != name || !rel.StartsWith(rule.Under) || rel == rule.Source) continue;
                        if (rule.Exempt != null && rule.Exempt.Any(e => e.File == rel)) continue;
                        clones.Add($"tests/{rel}:{i + 1} declares {name}; use {rule.Use} instead of a local copy");
                    }
                }
            }
            Assert.True(clones.Count == 0, string.Join("\n", clones));
        }
    }
}
