#!/usr/bin/env python3
"""Reads coverage-results/{unit,integration,play}.xml and writes a Markdown report: how much of src/ the
tests run, and which lines added since --base no test runs.

    python3 tools/coverage/report.py --base origin/main [--results DIR] [--github]

--github also prints a warning per untested block, which GitHub shows on the PR's Files tab.
It reports and never fails on low coverage; it exits 2 when there is no record to read.
"""
import argparse
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from collections import defaultdict

KINDS = ["unit", "integration", "play"]
AREAS = [  # first match wins
    ("Game rules", "src/Sim/"),
    ("Server", "src/Server/"),
    ("Drawing, screens and input", ("src/Client/Presentation/", "src/Client/UI/", "src/Client/Input/")),
    ("Client logic", "src/Client/"),
    ("Startup and menus", "src/App/"),
    ("Other", "src/"),
]
# The play tests' own code, and tools run by hand: not part of the game.
HARNESS = re.compile(r"^src/App/(.*(Driver|Smoke)[^/]*|Harness|LookDev|PerfCapture|HudBounds)\.cs$")
MAX_WARNINGS = 10  # GitHub shows no more than ten per step
MAX_LISTED = 60


def source_path(filename):
    """The repository path of a game source file, or None for anything else (tests, generated code)."""
    path = filename.replace("\\", "/")
    at = path.rfind("/src/")
    path = path[at + 1:] if at >= 0 else path
    if not path.startswith("src/") or not path.endswith(".cs") or "/obj/" in path or HARNESS.match(path):
        return None
    return path


def read_record(xml_path):
    """{path: {line: was it run}} of one Cobertura file."""
    lines = defaultdict(dict)
    for _, cls in ET.iterparse(xml_path):
        if cls.tag != "class":
            continue
        path = source_path(cls.get("filename", ""))
        if path:
            for line in cls.iter("line"):
                number = int(line.get("number"))
                lines[path][number] = lines[path].get(number, False) or int(line.get("hits")) > 0
        cls.clear()
    return lines


def merge(records):
    """{path: {line: kinds of test that ran it}} over every record."""
    merged = defaultdict(lambda: defaultdict(set))
    for kind, record in records.items():
        for path, lines in record.items():
            for number, hit in lines.items():
                kinds = merged[path][number]
                if hit:
                    kinds.add(kind)
    return merged


def added_lines(diff):
    """{path: added line numbers} of a `git diff -U0`."""
    added, path = defaultdict(set), None
    for text in diff.splitlines():
        if text.startswith("+++ "):
            path = text[6:] if text.startswith("+++ b/") else None
        elif path and (hunk := re.match(r"@@ -\S+ \+(\d+)(?:,(\d+))? @@", text)):
            start, count = int(hunk[1]), int(hunk[2] or 1)
            added[path].update(range(start, start + count))
    return {p: n for p, n in added.items() if n and source_path(p)}


def blocks(untested, tested):
    """Untested lines as (first, last), joined across lines that hold no code but not across tested ones."""
    out = []
    for number in sorted(untested):
        if out and not any(out[-1][1] < t < number for t in tested) and number - out[-1][1] <= 3:
            out[-1][1] = number
        else:
            out.append([number, number])
    return [tuple(b) for b in out]


def new_code(merged, added):
    """(tested count, total count, [(path, first, last)], [changed files no record mentions])."""
    tested_count = total = 0
    gaps, unseen = [], []
    for path in sorted(added):
        if path not in merged:
            unseen.append(path)
            continue
        code = {n: merged[path][n] for n in added[path] if n in merged[path]}
        tested = {n for n, kinds in code.items() if kinds}
        tested_count += len(tested)
        total += len(code)
        gaps += [(path, a, b) for a, b in blocks(set(code) - tested, tested)]
    return tested_count, total, gaps, unseen


def percent(part, whole):
    return f"{100 * part // whole}%" if whole else "n/a"


def area_of(path):
    return next(name for name, prefix in AREAS if path.startswith(prefix))


def report(records, added):
    """The Markdown text, and the untested new blocks."""
    merged = merge(records)
    tested, total, gaps, unseen = new_code(merged, added)
    out = ["# Test coverage", ""]
    if total:
        out.append(f"**New code: {tested} of {total} lines are run by a test ({percent(tested, total)}).**")
    else:
        out.append("**No new game code to measure.**")
    missing = [k for k in KINDS if k not in records]
    if missing:
        out += ["", f"⚠️ No record from: {', '.join(missing)} tests. Lines only they run count as untested here."]
    if gaps:
        out += ["", "## New code no test runs", ""]
        out += [f"- `{p}` line{'s' if b > a else ''} {a}{f'-{b}' if b > a else ''}" for p, a, b in gaps[:MAX_LISTED]]
        if len(gaps) > MAX_LISTED:
            out.append(f"- and {len(gaps) - MAX_LISTED} more")
    if unseen:
        out += ["", "## Changed files with no record", "",
                "They hold no code that runs (an interface, say), or were not built.", ""]
        out += [f"- `{p}`" for p in unseen]
    out += ["", "## All game code", "", "| Part | Lines | Any test | " + " | ".join(k.capitalize() for k in KINDS) + " |",
            "| --- | --: | --: |" + " --: |" * len(KINDS)]
    lines_of = defaultdict(list)
    for path, lines in merged.items():
        lines_of[area_of(path)] += lines.values()
    rows = [(name, lines_of[name]) for name, _ in AREAS if lines_of[name]] + [("**All**", sum(lines_of.values(), []))]
    for name, lines in rows:
        cells = [percent(sum(k in kinds for kinds in lines), len(lines)) if k in records else "no record" for k in KINDS]
        out.append(f"| {name} | {len(lines)} | {percent(sum(map(bool, lines)), len(lines))} | " + " | ".join(cells) + " |")
    out += ["", "A line that runs is not proof that a test checks its result. The play tests' own code is left out."]
    return "\n".join(out) + "\n", gaps


def warnings(gaps):
    return [f"::warning file={p},line={a},endLine={b},title=No test runs this::"
            "Cover it with a unit, integration or play test (see CLAUDE.md)." for p, a, b in gaps[:MAX_WARNINGS]]


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--base", required=True, help="the commit or branch the change starts from")
    parser.add_argument("--results", default="coverage-results")
    parser.add_argument("--github", action="store_true")
    args = parser.parse_args(argv)
    files = {k: os.path.join(args.results, k + ".xml") for k in KINDS}
    records = {k: read_record(f) for k, f in files.items() if os.path.exists(f)}
    if not records:
        print(f"coverage: no record in {args.results}; run tools/coverage/run.sh first", file=sys.stderr)
        return 2
    diff = subprocess.run(["git", "diff", "-U0", "--no-color", "--no-ext-diff", f"{args.base}...HEAD", "--", "src"],
                          check=True, capture_output=True, text=True).stdout
    text, gaps = report(records, added_lines(diff))
    print(text)
    if args.github:
        print("\n".join(warnings(gaps)))
        if summary := os.environ.get("GITHUB_STEP_SUMMARY"):
            with open(summary, "a", encoding="utf-8") as f:
                f.write(text)
    return 0


if __name__ == "__main__":
    sys.exit(main())
