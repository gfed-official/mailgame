#!/usr/bin/env bash
# PROGRESS.md merges with merge=union (.gitattributes), so two branches that each appended "### 17." or
# design choice 212 merge cleanly into a duplicate. This fails on a duplicated "### N." in the feature
# batch, a duplicated design-choice number, and leftover conflict markers.
#   tools/check-progress.sh [file]      (default: the repo's PROGRESS.md)
set -euo pipefail
file="${1:-$(dirname "$0")/../PROGRESS.md}"

awk -v file="$(basename "$file")" '
function note(kind, tok, name) {
    if (tok + 0 > maxn[kind]) maxn[kind] = tok + 0
    if ((kind, tok) in seen) dup[++ndup] = kind SUBSEP tok SUBSEP name SUBSEP seen[kind, tok] SUBSEP NR
    else seen[kind, tok] = NR
}
function next_free(kind, tok,    n, c, s) {
    if (tok ~ /^[0-9]+$/) return ++maxn[kind]
    n = tok + 0
    for (c = 97; c <= 122; c++) {
        s = n sprintf("%c", c)
        if (!((kind, s) in seen)) { seen[kind, s] = 0; return s }
    }
}
/^## / {
    batch = index($0, "## Feature batch from the concept video") == 1
    choices = index($0, "## Design choices where the docs are silent or ambiguous") == 1
    found_batch += batch
    found_choices += choices
}
/^(<<<<<<<|>>>>>>>|=======$)/ { printf "%s: leftover conflict marker on line %d; resolve the merge\n", file, NR; bad = 1 }
batch && match($0, /^### [0-9]+[a-z]?\./) { tok = substr($0, 5, RLENGTH - 5); note("s", tok, "section \"### " tok ".\"") }
choices && match($0, /^[0-9]+\. \*\*/) { tok = substr($0, 1, RLENGTH - 4); note("c", tok, "design choice " tok) }
END {
    if (!found_batch) { printf "%s: no \"## Feature batch from the concept video\" heading; update tools/check-progress.sh\n", file; bad = 1 }
    if (!found_choices) { printf "%s: no \"## Design choices where the docs are silent or ambiguous\" heading; update tools/check-progress.sh\n", file; bad = 1 }
    for (i = 1; i <= ndup; i++) {
        split(dup[i], d, SUBSEP)
        printf "%s: %s appears twice (lines %d and %d); renumber the later one to %s, the next free number\n", file, d[3], d[4], d[5], next_free(d[1], d[2])
        bad = 1
    }
    exit bad
}' "$file" >&2
