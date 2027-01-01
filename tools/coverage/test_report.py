#!/usr/bin/env python3
"""Tests of report.py: python3 tools/coverage/test_report.py"""
import contextlib
import io
import os
import subprocess
import tempfile
import unittest
from unittest import mock

import report

RULES, SCREEN, SERVER = "src/Sim/A.cs", "src/Client/UI/B.cs", "src/Server/C.cs"


def cobertura(files):
    """A Cobertura file's text, from [(filename, {line: hits})]: one class each."""
    classes = "".join(
        f'<class name="c" filename="{name}"><lines>'
        + "".join(f'<line number="{n}" hits="{h}"/>' for n, h in lines.items()) + "</lines></class>"
        for name, lines in files)
    return f"<coverage><packages><package><classes>{classes}</classes></package></packages></coverage>"


class SourcePath(unittest.TestCase):
    def test_game_source_from_any_machine(self):
        self.assertEqual(report.source_path("/home/x/mailgame/src/Sim/A.cs"), RULES)
        self.assertEqual(report.source_path("D:\\a\\src\\Sim\\A.cs"), RULES)
        self.assertEqual(report.source_path("src/Sim/A.cs"), RULES)

    def test_everything_else_is_left_out(self):
        for path in ["/x/tests/Sim.Tests/ATests.cs", "/x/src/Sim/obj/Debug/G.cs", "/x/src/Sim/a.json", "",
                     "/x/src/App/SmokeDriver.PerkDrop.cs", "/x/src/App/TownShotDriver.cs", "/x/src/App/Harness.cs"]:
            self.assertIsNone(report.source_path(path), path)

    def test_the_game_s_own_startup_code_stays_in(self):
        self.assertEqual(report.source_path("/x/src/App/Main.cs"), "src/App/Main.cs")


class Diff(unittest.TestCase):
    def test_added_lines_only(self):
        diff = "\n".join([
            "--- a/src/Sim/A.cs", "+++ b/src/Sim/A.cs", "@@ -3 +3,2 @@ class A", "+x", "+y", "@@ -9,2 +11,0 @@", "-z", "-z",
            "@@ -20 +20 @@", "+w",
            "--- a/src/Sim/Gone.cs", "+++ /dev/null", "@@ -1,5 +0,0 @@", "-x",
            "--- a/src/Sim/Cut.cs", "+++ b/src/Sim/Cut.cs", "@@ -1,2 +0,0 @@", "-x",
            "--- a/src/Sim/x.csproj", "+++ b/src/Sim/x.csproj", "@@ -1 +1 @@", "+x"])
        self.assertEqual(report.added_lines(diff), {RULES: {3, 4, 20}})


class Blocks(unittest.TestCase):
    def test_near_lines_join_but_not_across_a_tested_one_or_a_wide_gap(self):
        self.assertEqual(report.blocks({1, 2, 5, 7, 20}, {6}), [(1, 5), (7, 7), (20, 20)])

    def test_none(self):
        self.assertEqual(report.blocks(set(), {1}), [])


class Report(unittest.TestCase):
    def test_a_line_any_kind_ran_is_tested(self):
        text, gaps = report.report(
            {"unit": {RULES: {1: True, 2: False, 3: False}}, "integration": {}, "play": {RULES: {2: True, 3: False}}},
            {RULES: {1, 2, 3, 4}})
        self.assertIn("New code: 2 of 3 lines are run by a test (66%).", text)
        self.assertIn(f"- `{RULES}` line 3\n", text)
        self.assertEqual(gaps, [(RULES, 3, 3)])
        self.assertNotIn("No record from", text)
        self.assertIn("| Game rules | 3 | 66% | 33% | 0% | 33% |", text)

    def test_all_tested_lists_nothing(self):
        text, gaps = report.report({"unit": {RULES: {1: True}}}, {RULES: {1}})
        self.assertIn("1 of 1 lines are run by a test (100%)", text)
        self.assertNotIn("New code no test runs", text)
        self.assertEqual(gaps, [])

    def test_no_new_code(self):
        self.assertIn("No new game code to measure", report.report({"unit": {RULES: {1: True}}}, {})[0])

    def test_a_missing_record_is_said_not_counted_as_zero(self):
        text, _ = report.report({"unit": {SCREEN: {1: True}}}, {})
        self.assertIn("No record from: integration, play tests", text)
        self.assertIn("| Drawing, screens and input | 1 | 100% | 100% | no record | no record |", text)

    def test_a_changed_file_no_record_mentions_is_named(self):
        text, _ = report.report({"unit": {RULES: {1: True}}}, {SERVER: {1}})
        self.assertIn(f"Changed files with no record", text)
        self.assertIn(f"- `{SERVER}`", text)

    def test_a_long_list_is_cut_and_says_so(self):
        lines = {n * 10: False for n in range(report.MAX_LISTED + 5)}
        text, gaps = report.report({"unit": {RULES: lines}}, {RULES: set(lines)})
        self.assertIn("- and 5 more", text)
        self.assertEqual(len(report.warnings(gaps)), report.MAX_WARNINGS)

    def test_every_source_folder_has_a_part(self):
        for path in [RULES, SCREEN, SERVER, "src/Client/D.cs", "src/App/E.cs", "src/New/F.cs"]:
            self.assertTrue(report.area_of(path))


class CommandLine(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.addCleanup(os.chdir, os.getcwd())
        os.chdir(folder.name)

    def git(self, *args):
        subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false", *args],
                       check=True, capture_output=True)

    def write(self, path, text):
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as f:
            f.write(text)

    def run_main(self, *args):
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = report.main(list(args))
        return code, out.getvalue(), err.getvalue()

    def test_no_record_is_an_error(self):
        code, _, err = self.run_main("--base", "HEAD")
        self.assertEqual(code, 2)
        self.assertIn("run tools/coverage/run.sh first", err)

    def test_a_real_change_is_reported_warned_about_and_summarised(self):
        self.git("init", "-q")
        self.write(RULES, "one\n")
        self.git("add", ".")
        self.git("commit", "-qm", "base")
        self.write(RULES, "one\ntwo\nthree\n")
        self.git("commit", "-qam", "change")
        # The same file in two classes: a line either of them ran was run.
        self.write("coverage-results/unit.xml",
                   cobertura([("/ci/src/Sim/A.cs", {1: 1, 2: 1, 3: 0}), ("/ci/src/Sim/A.cs", {2: 0})]))
        with mock.patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": "summary.md"}):
            code, out, _ = self.run_main("--base", "HEAD~1", "--github")
        self.assertEqual(code, 0)  # low coverage never fails
        self.assertIn("1 of 2 lines are run by a test (50%)", out)
        self.assertIn("::warning file=src/Sim/A.cs,line=3,endLine=3,title=No test runs this::", out)
        with open("summary.md", encoding="utf-8") as f:
            self.assertIn("1 of 2 lines", f.read())
        self.assertNotIn("::warning", self.run_main("--base", "HEAD~1")[1])


if __name__ == "__main__":
    unittest.main()
