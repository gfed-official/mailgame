#!/usr/bin/env bash
# Validates assets/LICENSES.md against every asset file under assets/.
# Exit code 0: valid; 1: problems found (one "error: ..." line each on stderr); 2: wrong usage.
#   assets/check-licenses.sh [--quiet] [--assets-dir=DIR] [--self-test]
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
ASSETS_DIR="$REPO_ROOT/assets"
QUIET=0
SELF_TEST=0

for arg in "$@"; do
    case "$arg" in
        --quiet|-q) QUIET=1 ;;
        --assets-dir=*) ASSETS_DIR="${arg#--assets-dir=}" ;;
        --self-test) SELF_TEST=1 ;;
        --help|-h)
            echo "usage: assets/check-licenses.sh [--quiet] [--assets-dir=DIR] [--self-test]"
            echo "  Checks assets/LICENSES.md against files in assets/; exits 0 if valid, 1 on problems."
            echo "  --self-test runs positive and negative ledger test cases in a temporary copy."
            exit 0
            ;;
        *)
            echo "check-licenses: unexpected argument '$arg' (usage: assets/check-licenses.sh [--quiet] [--assets-dir=DIR] [--self-test])" >&2
            exit 2
            ;;
    esac
done

exec python3 - "$REPO_ROOT" "$ASSETS_DIR" "$QUIET" "$SELF_TEST" <<'PY'
import json
import os
import re
import sys
import tempfile
from pathlib import Path

repo_root = Path(sys.argv[1]).resolve()
assets_dir = Path(sys.argv[2]).resolve()
quiet = sys.argv[3] == "1"
self_test = sys.argv[4] == "1"

SHIPPED_CC0_LICENCES = {"CC0", "CC0-1.0", "CC0 1.0"}
SHIPPED_MIT_LICENCES = {"MIT", "MIT LICENSE", "MIT LICENCE"}
PLACEHOLDER_LICENCES = {
    "",
    "-",
    "--",
    "—",
    "–",
    "n/a",
    "na",
    "none",
    "unknown",
    "tbd",
    "todo",
    "?",
    "??",
    "???",
}
CONTROL_FILES = {
    "README.md",
    "LICENSES.md",
    "views.json",
    "check-licenses.sh",
}
IGNORED_BASENAMES = {".gitkeep", ".gdignore", ".DS_Store"}
IGNORED_SUFFIXES = (".import", ".uid")
SHIPPED_SUBDIRS = ("models/", "textures/", "audio/")
SHIPPED_PREFIXES = tuple(f"assets/{sub}" for sub in SHIPPED_SUBDIRS)

# Word-boundary regexes to detect AI mentions and recognised AI generators without matching words like "mail" or "paint".
AI_GENERIC_TERMS = (
    r"ai|ai[- ]generated|ai[- ]assisted|ai[- ]helper|ai[- ]ref(?:erence)?|"
    r"gen-?ai|generative\s+ai|llm"
)
AI_GENERATOR_TERMS = (
    r"midjourney|dall-?e|stable\s*diffusion|"
    r"meshy|tripo|rodin|higgsfield|sora|flux|trellis(?:\.?\d+(?:\.\d+)*)?"
)
AI_GENERATOR_PATTERN = re.compile(rf"\b({AI_GENERATOR_TERMS})\b", re.IGNORECASE)
AI_PATTERN = re.compile(rf"\b({AI_GENERIC_TERMS}|{AI_GENERATOR_TERMS})\b", re.IGNORECASE)

# Real Blender clean-up evidence for shipped AI-derived assets (checked in Edits or Kind).
# A qualifying clause must mention Blender together with a clean-up action, and must not
# contain a negation/missing/pending/skipped marker or a raw-output/auto-generator statement.
# Clauses split on ',', ';', sentence-ending '.', clause conjunctions ('but', 'however',
# 'then', 'although', 'though', 'whereas'), and 'and' when introducing a negated clause
# (e.g. "cleaned up in Blender and no texture edits") without breaking coordinated negations
# like "without retopo and UVs in Blender".
CLAUSE_SPLIT_PATTERN = re.compile(
    r"(?:"
    r"[,;]+"
    r"|\.(?=\s|$)"
    r"|\b(?:but|however|then|although|though|whereas)\b"
    r"|\band\b(?=\s+(?:no|not|without|w/o|never|none|nothing|neither|nor|[a-z]+n['’]t)\b)"
    r")",
    re.IGNORECASE,
)

BLENDER_PATTERN = re.compile(r"\bblender\b", re.IGNORECASE)

CLEANUP_ACTION_PATTERN = re.compile(
    r"\b("
    r"clean[- ]?up|"
    r"cleaned(?:[- ]+up)?|"
    r"cleaning(?:[- ]+up)?|"
    r"re-?topo\w*|"
    r"re-?model\w*|"
    r"re-?mesh\w*|"
    r"re-?buil(?:t|d\w*)|"
    r"re-?work\w*|"
    r"decimat\w*|"
    r"simplif\w*|"
    r"optimi[sz]\w*|"
    r"(?:re-?)?sculpt\w*|"
    r"uvs?|"
    r"(?:re-?)?unwrap\w*|"
    r"re-?textur\w*|textured|texturing|"
    r"(?:hand[- ]?|texture[- ]?|re-?)?paint(?:ed|ing)|"
    r"(?:re-?)?bak(?:ed|ing)|"
    r"(?:re-?)?rigg(?:ed|ing)|"
    r"(?:re-?)?skinn(?:ed|ing)|"
    r"repaired|fixed|edited|mesh\s+edits?|reduced"
    r")\b",
    re.IGNORECASE,
)

CLEANUP_NEGATION_PATTERN = re.compile(
    r"(?:"
    r"\b(?:no|not|without|never|none|nothing|neither|nor|zero)\b"
    r"|\bw/o\b"
    r"|\b[a-z]+n['’]t\b"
    r"|\bun-(?!wrap)\w+"
    r"|\bun(?:cleaned|edited|modified|touched|changed|finished|done|processed|fixed|repaired|worked|polished|retopo\w*|remodel\w*|remesh\w*|optimi[sz]\w*)\b"
    r"|\byet[- ]to\b"
    r"|\b(?:pending|skip|skipped|skipping|to[- ]?do|tbd|tba|missing|omitted|deferred|postponed|planned|incomplete|needs|awaiting)\b"
    r"|(?<!\bas\s)\bneeded\b"
    r")",
    re.IGNORECASE,
)

RAW_OUTPUT_PATTERN = re.compile(
    r"\b("
    r"raw|"
    r"as[- ]generated|"
    r"auto(?:matic)?[- ]?generated|"
    r"(?:direct(?:ly)?|straight)\s+from\s+(?:the\s+)?(?:generator|ai|"
    + AI_GENERATOR_TERMS
    + r")|"
    r"auto(?:matic)?[- ]?uvs?|"
    r"generator(?:'s)?[- ]?uvs?|"
    r"auto(?:matic)?[- ]?re-?topo\w*|"
    r"generator(?:'s)?[- ]?re-?topo\w*|"
    r"(?:uvs?|re-?topo\w*)\s+from\s+(?:the\s+)?(?:generator|ai|"
    + AI_GENERATOR_TERMS
    + r")"
    r")\b",
    re.IGNORECASE,
)

BARE_UNFINISHED_CLAUSE_PATTERN = re.compile(
    r"^\s*(?:still\s+|clean[- ]?up\s+)?(?:"
    r"not\s+(?:yet\s+)?(?:done|cleaned|started|finished|completed)|"
    r"not\s+yet|"
    r"pending|skipped|to[- ]?do|tbd|tba|none|missing|deferred|postponed"
    r")\s*$",
    re.IGNORECASE,
)

QUATERNIUS_PATTERN = re.compile(r"quaternius", re.IGNORECASE)

NON_HELPER_VALUES = {"no", "none", "false", "-", "n/a", ""}


def is_placeholder_licence(raw: str) -> bool:
    norm = re.sub(r"\s+", " ", raw.strip()).lower()
    if norm in PLACEHOLDER_LICENCES:
        return True
    if re.fullmatch(r"[-—–_.?/\s]+", norm):
        return True
    return False


def _clause_has_cleanup_evidence(clause: str) -> bool:
    if not clause.strip():
        return False
    if CLEANUP_NEGATION_PATTERN.search(clause):
        return False
    if RAW_OUTPUT_PATTERN.search(clause):
        return False
    return (
        BLENDER_PATTERN.search(clause) is not None
        and CLEANUP_ACTION_PATTERN.search(clause) is not None
    )


def _field_has_cleanup_evidence(text: str) -> bool:
    clauses = [c.strip() for c in CLAUSE_SPLIT_PATTERN.split(text) if c.strip()]
    if not clauses:
        return False
    if any(BARE_UNFINISHED_CLAUSE_PATTERN.fullmatch(c) for c in clauses):
        return False
    return any(_clause_has_cleanup_evidence(c) for c in clauses)


def has_cleanup_evidence(kind: str, edits: str) -> bool:
    return _field_has_cleanup_evidence(edits) or _field_has_cleanup_evidence(kind)


def norm_cell(cell: str) -> str:
    text = cell.strip()
    if len(text) >= 2 and text.startswith("`") and text.endswith("`"):
        text = text[1:-1].strip()
    return text


def split_md_row(line: str):
    s = line.strip()
    if not s.startswith("|") or not s.endswith("|"):
        return None
    # Split on unescaped pipes
    parts = re.split(r"(?<!\\)\|", s[1:-1])
    return [p.replace(r"\|", "|").strip() for p in parts]


def is_separator_row(cells) -> bool:
    if not cells:
        return False
    return all(re.fullmatch(r":?-{3,}:?", c.strip()) is not None for c in cells)


def validate_assets(check_repo_root: Path, check_assets_dir: Path):
    errors = []
    seen_paths = {}

    def add_error(msg: str) -> None:
        errors.append(msg)

    if not check_assets_dir.is_dir():
        add_error(f"{check_assets_dir}: assets directory does not exist")
        return errors, 0

    ledger_path = check_assets_dir / "LICENSES.md"
    if not ledger_path.is_file():
        add_error(f"{ledger_path.relative_to(check_repo_root) if ledger_path.is_relative_to(check_repo_root) else ledger_path}: missing licence ledger")
        ledger_rows = []
    else:
        lines = ledger_path.read_text(encoding="utf-8").splitlines()
        header_idx = None
        for idx, line in enumerate(lines):
            cells = split_md_row(line)
            if cells is not None:
                lowered = [c.lower() for c in cells]
                if len(lowered) == 7 and lowered[0] == "file path" and lowered[4] in ("licence", "license"):
                    header_idx = idx
                    break
        ledger_rows = []
        if header_idx is None:
            add_error("assets/LICENSES.md: missing 7-column markdown table (File path | Kind | Source URL | Author | Licence | Edits | Helper?)")
        else:
            sep_idx = header_idx + 1
            if sep_idx >= len(lines):
                add_error("assets/LICENSES.md: table missing separator row")
            else:
                sep_cells = split_md_row(lines[sep_idx])
                if sep_cells is None or len(sep_cells) != 7 or not is_separator_row(sep_cells):
                    add_error(f"assets/LICENSES.md:{sep_idx + 1}: invalid markdown table separator row")
                else:
                    for line_no in range(sep_idx + 1, len(lines)):
                        raw = lines[line_no].strip()
                        if not raw:
                            break
                        if not raw.startswith("|"):
                            break
                        cells = split_md_row(raw)
                        if cells is None or len(cells) != 7:
                            add_error(f"assets/LICENSES.md:{line_no + 1}: expected 7 columns in ledger row")
                            continue
                        ledger_rows.append((line_no + 1, [norm_cell(c) for c in cells]))

    # Discover all asset files inside check_assets_dir.
    try:
        assets_rel_prefix = check_assets_dir.relative_to(check_repo_root).as_posix()
    except ValueError:
        assets_rel_prefix = "assets"

    discovered_assets = set()
    for root, dirs, files in os.walk(check_assets_dir):
        dirs.sort()
        files.sort()
        root_path = Path(root)
        # Every asset file under assets/ must be accounted for in LICENSES.md so nothing sneaks in unrecorded.
        for fname in files:
            if fname in IGNORED_BASENAMES:
                continue
            if fname.endswith(IGNORED_SUFFIXES):
                continue
            full = root_path / fname
            rel_inside_assets = full.relative_to(check_assets_dir).as_posix()
            if rel_inside_assets in CONTROL_FILES:
                continue
            rel_repo = f"{assets_rel_prefix}/{rel_inside_assets}"
            discovered_assets.add(rel_repo)

    def resolve_disk_path(rel_path: str) -> Path:
        if rel_path.startswith(f"{assets_rel_prefix}/"):
            return check_assets_dir / rel_path[len(assets_rel_prefix) + 1:]
        if rel_path.startswith("assets/"):
            return check_assets_dir / rel_path[len("assets/"):]
        return check_repo_root / rel_path

    # Validate each ledger row.
    helper_paths = set()
    quaternius_helper_paths = set()
    for line_no, cells in ledger_rows:
        file_path, kind, source_url, author, licence, edits, helper = cells

        if not file_path:
            add_error(f"assets/LICENSES.md:{line_no}: empty file path")
            continue

        raw_path = file_path.replace("\\", "/")
        if raw_path.startswith("/") or ".." in Path(raw_path).parts:
            add_error(f"{raw_path}: invalid file path (must be repository-relative with no '..')")
            continue
        norm_path = raw_path
        while norm_path.startswith("./"):
            norm_path = norm_path[2:]

        if norm_path in seen_paths:
            add_error(f"{norm_path}: duplicate ledger row (first seen on line {seen_paths[norm_path]}, again on line {line_no})")
            continue
        seen_paths[norm_path] = line_no

        if not kind:
            add_error(f"{norm_path}: missing kind")
        if not source_url:
            add_error(f"{norm_path}: missing source URL")
        if not author:
            add_error(f"{norm_path}: missing author")
        if not edits:
            add_error(f"{norm_path}: missing edits field (use 'none' if unmodified)")

        disk_path = resolve_disk_path(norm_path)

        if not disk_path.is_file():
            add_error(f"{norm_path}: ledger row file is missing on disk")

        # Determine helper/reference vs shipped status and folder placement.
        helper_low = helper.strip().lower()
        kind_low = kind.strip().lower()
        is_marked_helper = (
            ("helper" in helper_low or "reference" in helper_low)
            or (helper_low in ("yes", "true") and ("helper" in kind_low or "reference" in kind_low))
        )
        is_non_helper = helper_low in NON_HELPER_VALUES

        in_shipped_dir = any(
            norm_path.startswith(p) for p in SHIPPED_PREFIXES
        ) or any(
            norm_path.startswith(f"{assets_rel_prefix}/{sub}") for sub in SHIPPED_SUBDIRS
        )
        directly_in_assets = (
            (
                norm_path.startswith(f"{assets_rel_prefix}/")
                and "/" not in norm_path[len(assets_rel_prefix) + 1:]
            )
            or (
                norm_path.startswith("assets/")
                and "/" not in norm_path[len("assets/"):]
            )
        )
        in_shipped_location = in_shipped_dir or directly_in_assets

        all_row_text = " | ".join(cells)
        mentions_quaternius = QUATERNIUS_PATTERN.search(all_row_text) is not None

        combined_text = " | ".join((kind, source_url, author, licence, edits, helper))
        is_ai = AI_PATTERN.search(combined_text) is not None
        generator_text = " | ".join((kind, source_url, author, edits))
        has_named_generator = AI_GENERATOR_PATTERN.search(generator_text) is not None

        norm_lic = re.sub(r"\s+", " ", licence.strip()).upper()

        if is_marked_helper:
            helper_paths.add(norm_path)
            # Rule 1: Non-shipped helper/reference rows record the real licence (any non-placeholder value).
            if is_placeholder_licence(licence):
                add_error(
                    f"{norm_path}: non-shipped helper/reference row must record a real licence (got '{licence}'; empty or placeholder values like '-', 'n/a', 'unknown', 'none', 'tbd' are not allowed)"
                )
            # Helpers/references must never live in shipped asset directories or directly under assets/.
            if in_shipped_location:
                add_error(
                    f"{norm_path}: helper/reference asset must not be placed in a shipped asset directory (move to assets/reference/ or design/reference/)"
                )
                if mentions_quaternius:
                    add_error(
                        f"{norm_path}: Quaternius assets are not allowed in shipped asset directories (even under CC0)"
                    )
            elif mentions_quaternius:
                # Non-shipped helper/reference outside shipped dirs may mention Quaternius,
                # unless mapped in assets/views.json (checked below).
                quaternius_helper_paths.add(norm_path)
        else:
            if not is_non_helper:
                add_error(
                    f"{norm_path}: invalid Helper? value '{helper}' (use 'no' for shipped assets, or 'helper' / 'reference' for non-shipped helpers)"
                )

            # Rule 4: Keep Quaternius out of shipped assets even under CC0.
            if mentions_quaternius:
                add_error(
                    f"{norm_path}: Quaternius assets are not allowed as shipped assets (even under CC0)"
                )

            # Rule 2: Shipped assets stay CC0, except AI-derived assets cleaned up in Blender
            # that record a recognised AI generator and carry MIT or CC0.
            is_cc0 = norm_lic in SHIPPED_CC0_LICENCES
            is_mit = norm_lic in SHIPPED_MIT_LICENCES

            if is_ai:
                if not has_named_generator:
                    add_error(
                        f"{norm_path}: AI-derived shipped asset must record a recognised AI generator name (e.g. TRELLIS.2) in Kind, Source URL, Author, or Edits"
                    )
                if not has_cleanup_evidence(kind, edits):
                    add_error(
                        f"{norm_path}: raw AI output cannot be shipped as a game asset (record real Blender clean-up evidence mentioning Blender together with a clean-up action such as 'cleaned up in Blender', 'retopo and UVs in Blender', 'Blender cleanup', or 'remodelled in Blender' in Edits or Kind, or mark as helper/reference outside shipped directories)"
                    )
                if not (is_cc0 or is_mit):
                    add_error(
                        f"{norm_path}: licence '{licence}' is not allowed for shipped AI-derived assets (allowed: MIT or CC0 / CC0-1.0 / CC0 1.0)"
                    )
            else:
                if is_mit:
                    add_error(
                        f"{norm_path}: licence '{licence}' is only allowed on shipped assets derived from a recognised AI generator and cleaned up in Blender (other shipped assets must be CC0, CC0-1.0, or CC0 1.0)"
                    )
                elif not is_cc0:
                    add_error(
                        f"{norm_path}: licence '{licence}' is not allowed for shipped assets (allowed: CC0, CC0-1.0, CC0 1.0; MIT only for Blender-cleaned AI-derived assets naming the generator)"
                    )

    # Every discovered asset file must have a ledger row.
    for asset_path in sorted(discovered_assets):
        if asset_path not in seen_paths:
            add_error(f"{asset_path}: asset file has no row in assets/LICENSES.md")

    # Validate assets/views.json if present.
    views_path = check_assets_dir / "views.json"
    if views_path.is_file():
        try:
            manifest = json.loads(views_path.read_text(encoding="utf-8"))
        except Exception as exc:
            add_error(f"assets/views.json: invalid JSON ({exc})")
            manifest = None

        if isinstance(manifest, dict):
            for section in ("views", "textures"):
                mapping = manifest.get(section)
                if mapping is None:
                    continue
                if not isinstance(mapping, dict):
                    add_error(f"assets/views.json: '{section}' must be a JSON object")
                    continue
                for view_id, entry in sorted(mapping.items()):
                    if isinstance(entry, str):
                        res_path = entry
                    elif isinstance(entry, dict):
                        res_path = entry.get("path", "")
                    else:
                        add_error(f"assets/views.json: '{section}.{view_id}' must be a string path or object with 'path'")
                        continue
                    if not isinstance(res_path, str) or not res_path.startswith("res://"):
                        add_error(f"assets/views.json: '{section}.{view_id}' path '{res_path}' must start with 'res://'")
                        continue
                    rel = res_path[len("res://"):].replace("\\", "/")
                    while rel.startswith("./"):
                        rel = rel[2:]
                    if rel in helper_paths:
                        add_error(f"assets/views.json: '{section}.{view_id}' maps helper/reference file '{rel}' (helpers cannot be shipped)")
                    if rel in quaternius_helper_paths:
                        add_error(f"assets/views.json: '{section}.{view_id}' maps Quaternius asset '{rel}' (Quaternius assets cannot be shipped)")
                    if rel.startswith(f"{assets_rel_prefix}/") and rel not in seen_paths:
                        add_error(f"assets/views.json: '{section}.{view_id}' references '{rel}' which has no row in assets/LICENSES.md")
                    disk = resolve_disk_path(rel)
                    if not disk.is_file():
                        add_error(f"assets/views.json: '{section}.{view_id}' references missing file '{rel}'")

    return errors, len(seen_paths)


def run_self_test() -> int:
    def run_case(name: str, expected_exit: int, files: list[str], rows: list[tuple[str, str, str, str, str, str, str]], views=None) -> bool:
        with tempfile.TemporaryDirectory(prefix="check-licenses-selftest-") as tmp:
            tmp_repo = Path(tmp)
            tmp_assets = tmp_repo / "assets"
            tmp_assets.mkdir(parents=True, exist_ok=True)
            for rel in files:
                p = tmp_repo / rel
                p.parent.mkdir(parents=True, exist_ok=True)
                p.write_bytes(b"test")
            table_lines = [
                "# Asset Licence Ledger",
                "",
                "| File path | Kind | Source URL | Author | Licence | Edits | Helper? |",
                "| --- | --- | --- | --- | --- | --- | --- |",
            ]
            for row in rows:
                table_lines.append("| " + " | ".join(row) + " |")
            (tmp_assets / "LICENSES.md").write_text("\n".join(table_lines) + "\n", encoding="utf-8")
            if views is not None:
                (tmp_assets / "views.json").write_text(json.dumps(views), encoding="utf-8")
            errs, _ = validate_assets(tmp_repo, tmp_assets)
            actual_exit = 1 if errs else 0
            ok = actual_exit == expected_exit
            status = "PASS" if ok else "FAIL"
            print(f"{status}: {name} (expected exit {expected_exit}, got {actual_exit})")
            if not ok and errs:
                for e in errs:
                    print(f"  unexpected error: {e}", file=sys.stderr)
            return ok

    ai_file = "assets/models/test_mailbox.glb"

    def ai_row(edits: str, kind: str = "model (TRELLIS.2 base)", licence: str = "MIT", helper: str = "no", source: str = "TRELLIS.2", author: str = "Performative Mail project"):
        return (f"`{ai_file}`", kind, source, author, licence, edits, helper)

    cases = [
        # Negative clean-up evidence cases (must FAIL, exit 1)
        ("neg 1: no Blender cleanup", 1, [ai_file], [ai_row("no Blender cleanup")]),
        ("neg 2: not cleaned in Blender", 1, [ai_file], [ai_row("not cleaned in Blender")]),
        ("neg 3: not yet cleaned", 1, [ai_file], [ai_row("not yet cleaned")]),
        ("neg 4: raw TRELLIS.2 output, auto UV from generator", 1, [ai_file], [ai_row("raw TRELLIS.2 output, auto UV from generator")]),
        ("neg 5: raw TRELLIS.2 output, auto retopo from generator", 1, [ai_file], [ai_row("raw TRELLIS.2 output, auto retopo from generator")]),
        ("neg 6: without Blender cleanup", 1, [ai_file], [ai_row("without Blender cleanup")]),
        ("neg 7: Blender cleanup pending", 1, [ai_file], [ai_row("Blender cleanup pending")]),
        ("neg 8: opened in Blender to inspect", 1, [ai_file], [ai_row("opened in Blender to inspect")]),
        ("neg 9a: retopo alone (no Blender)", 1, [ai_file], [ai_row("retopo")]),
        ("neg 9b: UVs alone (no Blender)", 1, [ai_file], [ai_row("UVs")]),
        ("neg 10: none", 1, [ai_file], [ai_row("none")]),
        ("neg extra: never cleaned up in Blender", 1, [ai_file], [ai_row("never cleaned up in Blender")]),
        ("neg extra: no cleanup in Blender", 1, [ai_file], [ai_row("no cleanup in Blender")]),
        ("neg extra: Blender cleanup not done", 1, [ai_file], [ai_row("Blender cleanup not done")]),
        ("neg extra: Blender cleanup skipped", 1, [ai_file], [ai_row("Blender cleanup skipped")]),
        ("neg extra: Blender cleanup todo", 1, [ai_file], [ai_row("Blender cleanup todo")]),
        ("neg extra: without retopo and UVs in Blender", 1, [ai_file], [ai_row("without retopo and UVs in Blender")]),
        ("neg extra: uncleaned in Blender", 1, [ai_file], [ai_row("uncleaned in Blender")]),
        ("neg extra: Blender auto-retopo", 1, [ai_file], [ai_row("Blender auto-retopo")]),
        ("neg extra: generator UV in Blender", 1, [ai_file], [ai_row("generator UV in Blender")]),
        # Positive clean-up evidence cases (must PASS, exit 0)
        ("pos 11: retopo and UVs in Blender", 0, [ai_file], [ai_row("retopo and UVs in Blender")]),
        ("pos 12: cleaned up in Blender", 0, [ai_file], [ai_row("cleaned up in Blender")]),
        ("pos 13: Blender cleanup: retopo, new UVs, stylised texture", 0, [ai_file], [ai_row("Blender cleanup: retopo, new UVs, stylised texture")]),
        ("pos 14: retopo and UVs in Blender, no texture edits", 0, [ai_file], [ai_row("retopo and UVs in Blender, no texture edits")]),
        ("pos extra: remodelled in Blender", 0, [ai_file], [ai_row("remodelled in Blender")]),
        ("pos extra: UV unwrap in Blender", 0, [ai_file], [ai_row("retopo and UV unwrap in Blender")]),
        ("pos extra: raw base, then cleaned up in Blender", 0, [ai_file], [ai_row("raw TRELLIS.2 base, then cleaned up in Blender")]),
        # Earlier ledger rules regression cases
        ("reg: non-shipped TRELLIS.2 helper with MIT", 0, ["assets/reference/trellis_base.glb"], [("`assets/reference/trellis_base.glb`", "3D base mesh (TRELLIS.2)", "https://example.invalid/trellis", "TRELLIS.2", "MIT", "none", "helper")]),
        ("reg: non-shipped reference with CC-BY-4.0", 0, ["assets/reference/ref.png"], [("`assets/reference/ref.png`", "photo reference", "https://example.invalid/ref", "Someone", "CC-BY-4.0", "none", "reference")]),
        ("reg: shipped third-party MIT (not AI)", 1, [ai_file], [("`assets/models/test_mailbox.glb`", "model", "https://example.invalid/m", "Third Party", "MIT", "cleaned up in Blender", "no")]),
        ("reg: shipped CC-BY-4.0", 1, [ai_file], [("`assets/models/test_mailbox.glb`", "model", "https://example.invalid/m", "Third Party", "CC-BY-4.0", "none", "no")]),
        ("reg: shipped Quaternius CC0", 1, [ai_file], [("`assets/models/test_mailbox.glb`", "model", "https://quaternius.com/pack", "Quaternius", "CC0-1.0", "none", "no")]),
        ("reg: unlisted asset file", 1, [ai_file], []),
        ("reg: shipped AI-derived MIT with generator not named", 1, [ai_file], [("`assets/models/test_mailbox.glb`", "AI-assisted model", "local AI run", "Performative Mail project", "MIT", "cleaned up in Blender", "no")]),
    ]

    passed = 0
    for name, expected_exit, files, rows in cases:
        if run_case(name, expected_exit, files, rows):
            passed += 1
    total = len(cases)
    print(f"self-test: {passed}/{total} passed")
    return 0 if passed == total else 1


if self_test:
    sys.exit(run_self_test())

errors, verified_count = validate_assets(repo_root, assets_dir)

if errors:
    for err in errors:
        print(f"error: {err}", file=sys.stderr)
    print(
        f"assets INVALID: {len(errors)} {'problem' if len(errors) == 1 else 'problems'} in {assets_dir}",
        file=sys.stderr,
    )
    sys.exit(1)

if not quiet:
    print(f"assets OK: {verified_count} {'asset' if verified_count == 1 else 'assets'} verified ({assets_dir / 'LICENSES.md'})")
sys.exit(0)
PY
