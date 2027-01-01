using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>
    /// Tests that count allocated bytes. .NET's per-thread counter can jump by about 8 KB while other threads
    /// allocate, so these run after all the others, one at a time.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public class ZeroAllocationCollection
    {
        public const string Name = "Zero allocation";
    }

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

        /// <summary>Line numbers that read the allocation counter in a class outside <see cref="ZeroAllocationCollection"/>.</summary>
        private static List<int> UnguardedAllocationCounts(string[] lines)
        {
            static int Indent(string line) => line.Length - line.TrimStart().Length;
            var counter = new Regex(@"\bGC\.Get(Total)?AllocatedBytes");
            var type = new Regex(@"^\s*(?:\w+\s+)*class\s+\w+");
            var found = new List<int>();
            for (int i = 0; i < lines.Length; i++)
            {
                if (!counter.IsMatch(lines[i])) continue;
                int at = i - 1;
                while (at >= 0 && !(type.IsMatch(lines[at]) && Indent(lines[at]) < Indent(lines[i]))) at--;
                bool guarded = false;
                for (int a = at - 1; a >= 0 && lines[a].TrimStart().StartsWith('['); a--)
                    guarded |= lines[a].Contains("[Collection(ZeroAllocationCollection.Name)]");
                if (!guarded) found.Add(i + 1);
            }
            return found;
        }

        [Fact]
        public void EveryTestThatCountsAllocations_RunsWithNothingBesideIt()
        {
            string tests = TestsDir();
            var loose = new List<string>();
            foreach (string file in Directory.GetFiles(tests, "*.cs", SearchOption.AllDirectories).OrderBy(f => f))
                foreach (int line in UnguardedAllocationCounts(File.ReadAllLines(file)))
                    loose.Add($"tests/{Path.GetRelativePath(tests, file).Replace('\\', '/')}:{line} counts allocations; put the test in a nested class with [Collection(ZeroAllocationCollection.Name)]");
            Assert.True(loose.Count == 0, string.Join("\n", loose));
        }

        [Fact]
        public void AnAllocationCountOutsideTheCollection_IsFound()
        {
            string count = "        long b = GC." + "GetAllocatedBytesForCurrentThread();";
            const string guard = "    [Collection(ZeroAllocationCollection.Name)]";
            Assert.Empty(UnguardedAllocationCounts(new[] { guard, "    [Trait(\"a\", \"b\")]", "    public class A", "    {", count, "    }" }));
            Assert.Equal(new[] { 3 }, UnguardedAllocationCounts(new[] { "    public class A", "    {", count, "    }" }));
            Assert.Equal(new[] { 7 }, UnguardedAllocationCounts(new[] { guard, "    public class A", "    {", "    }", "    public class B", "    {", count, "    }" }));
        }
    }
}
