#!/usr/bin/env bash
# Checks PROGRESS.md (archived numbered lists stay frozen, no duplicates, no conflict markers)
# and progress/*.md (YYYY-MM-DD-<slug>.md filenames, choice ids starting with <slug>.).
#   tools/check-progress.sh [progress-md] [progress-dir]
set -euo pipefail

root="$(dirname "$0")/.."
file="${1:-$root/PROGRESS.md}"
progress_dir="${2:-$root/progress}"

# Frozen upper bounds of PROGRESS.md's archived lists (env overrides for historical verification).
frozen_section="${PROGRESS_FROZEN_SECTION:-41}"
frozen_choice="${PROGRESS_FROZEN_CHOICE:-248}"

bad=0

if ! awk -v file="$(basename "$file")" -v frozen_s="$frozen_section" -v frozen_c="$frozen_choice" '
function note(kind, tok, name, limit) {
    if (tok + 0 > limit + 0 || (tok + 0 == limit + 0 && tok ~ /[a-z]$/)) {
        printf "%s: new %s (line %d) — the numbered lists are closed; put it in progress/YYYY-MM-DD-<slug>.md (see progress/README.md)\n", file, name, NR
        bad = 1
    }
    if ((kind, tok) in seen) dup[++ndup] = name SUBSEP seen[kind, tok] SUBSEP NR
    else seen[kind, tok] = NR
}
/^## / {
    batch = index($0, "## Feature batch from the concept video") == 1
    choices = index($0, "## Design choices where the docs are silent or ambiguous") == 1
    found_batch += batch
    found_choices += choices
}
/^(<<<<<<<|>>>>>>>|=======$)/ { printf "%s: leftover conflict marker on line %d; resolve the merge\n", file, NR; bad = 1 }
batch && match($0, /^### [0-9]+[a-z]?\./) { tok = substr($0, 5, RLENGTH - 5); note("s", tok, "section \"### " tok ".\"", frozen_s) }
choices && match($0, /^[0-9]+\. /) { tok = substr($0, 1, RLENGTH - 2); note("c", tok, "design choice " tok, frozen_c) }
END {
    if (!found_batch) { printf "%s: no \"## Feature batch from the concept video\" heading; update tools/check-progress.sh\n", file; bad = 1 }
    if (!found_choices) { printf "%s: no \"## Design choices where the docs are silent or ambiguous\" heading; update tools/check-progress.sh\n", file; bad = 1 }
    for (i = 1; i <= ndup; i++) {
        split(dup[i], d, SUBSEP)
        printf "%s: %s appears twice (lines %d and %d); the numbered lists are closed — move any new entry to progress/YYYY-MM-DD-<slug>.md (see progress/README.md)\n", file, d[1], d[2], d[3]
        bad = 1
    }
    exit bad
}' "$file" >&2; then
    bad=1
fi

if [ ! -d "$progress_dir" ]; then
    printf '%s: directory missing\n' "$progress_dir" >&2
    exit 1
fi

shopt -s nullglob
for entry in "$progress_dir"/*.md; do
    base="$(basename "$entry")"
    [ "$base" = "README.md" ] && continue
    if [[ ! "$base" =~ ^[0-9]{4}-[0-9]{2}-[0-9]{2}-[a-z0-9-]+\.md$ ]]; then
        printf 'progress/%s: filename must match YYYY-MM-DD-<slug>.md (lowercase letters, digits, hyphens; see progress/README.md)\n' "$base" >&2
        bad=1
        continue
    fi
    slug="${base#????-??-??-}"
    slug="${slug%.md}"
    if ! awk -v file="progress/$base" -v slug="$slug" '
    /^(<<<<<<<|>>>>>>>|=======$)/ { printf "%s: leftover conflict marker on line %d; resolve the merge\n", file, NR; bad = 1 }
    /^## / {
        choices = ($0 ~ /^## [Dd]esign [Cc]hoices([ \t]*$|[ \t])/)
    }
    choices && (/^[-*] / || /^[0-9]+\. /) {
        s = $0
        if (s ~ /^[-*] /) {
            sub(/^[-*] +/, "", s)
            sub(/^[*`]+/, "", s)
            tok = match(s, /^[A-Za-z0-9_.-]+/) ? substr(s, 1, RLENGTH) : ""
            sub(/\.$/, "", tok)
        } else {
            tok = match(s, /^[0-9]+/) ? substr(s, 1, RLENGTH) : ""
        }
        if (index(tok, slug ".") != 1 || substr(tok, length(slug) + 2) !~ /^[0-9]+$/) {
            printf "%s: line %d: choice id \"%s\" must be \"%s.<N>\" (starting with this file'\''s slug; see progress/README.md)\n", file, NR, tok, slug
            bad = 1
        } else if (tok in seen) {
            printf "%s: choice id \"%s\" appears twice (lines %d and %d)\n", file, tok, seen[tok], NR
            bad = 1
        } else {
            seen[tok] = NR
        }
    }
    END { exit bad }' "$entry" >&2; then
        bad=1
    fi
done

exit "$bad"
