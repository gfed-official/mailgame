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
            string kit = Path.Combine(tests, "Sim.Tests", "TestContent.cs");
            string names = string.Join("|", SimDriver.NoLocalCopies.Keys);
            var declaration = new Regex($@"^\s*(?:(?:public|private|protected|internal|static|async|override|virtual|new)\s+)*(?!(?:return|await|throw|new|else|yield)\b)\w[\w<>\[\]?.]*\s+({names})\s*\(");
            var clones = new List<string>();
            foreach (string file in Directory.GetFiles(tests, "*.cs", SearchOption.AllDirectories).Where(f => f != kit).OrderBy(f => f))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    var m = declaration.Match(lines[i]);
                    if (!m.Success) continue;
                    string name = m.Groups[1].Value;
                    string rel = Path.GetRelativePath(tests, file).Replace('\\', '/');
                    var (use, under) = SimDriver.NoLocalCopies[name];
                    if (!rel.StartsWith(under)) continue;
                    clones.Add($"tests/{rel}:{i + 1} declares {name}; use {use} instead of a local copy");
                }
            }
            Assert.True(clones.Count == 0, string.Join("\n", clones));
        }
    }
}
