#!/usr/bin/env python3
"""Conservative CI-keep, doc-exemption, and test-weakening rules for DX3 keep-results (H8, H13, M3)."""

import difflib
import json
from pathlib import Path
import re
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import graph
import manifest_schema
import native_flavor
from tree_ledger import load_manifest_from_tree

ROOT = Path(__file__).resolve().parents[2]
LOG_META_PREFIX = "[keep-results-meta] "
MEMBER_START_RE = re.compile(
    r"^(?:\[|\}|(?:public|private|protected|internal|static|const|readonly|sealed|override|"
    r"virtual|abstract|async|new|extern|unsafe|volatile|event|delegate|class|struct|record|interface|enum)\b)"
)
FEED_PRODUCERS = frozenset({"package.pack", "package.pack-optional"})
DEFAULT_FEED_CONSUMERS = frozenset({"package.verify", "native.modes", "android.consumers"})
OPTIONAL_FEED_CONSUMERS = frozenset({"package.verify-three", "android.adapter-consumers"})
FEED_CONSUMERS = DEFAULT_FEED_CONSUMERS | OPTIONAL_FEED_CONSUMERS
CI_GATE_FILES = frozenset({
    "Makefile",
    "tools/validation/boundaries.py",
    "tools/validation/boundaries_consumers.py",
    "tools/validation/boundaries_native.py",
    "tools/validation/build-tests.proj",
    "tools/validation/cleanup.py",
    "tools/validation/coverage.py",
    "tools/validation/developer_cache.py",
    "tools/validation/developer_cache_io.py",
    "tools/validation/integration_groups.json",
    "tools/validation/integration_groups.py",
    "tools/validation/integration_run.py",
    "tools/validation/legacy_edges.json",
    "tools/validation/legacy_edges.py",
    "tools/validation/native_flavor.py",
    "tools/validation/reporting.py",
    "tools/validation/results.py",
    "tools/validation/rust_readers.py",
    "tools/validation/suite_budgets.py",
    "tools/validation/tests-first.slnf",
    "tools/validation/tests-second.slnf",
    "tools/validation/textcheck.sh",
})
DOC_ONLY_EXACT = frozenset({"AGENTS.md", "CONTRIBUTING.md", "LICENSE", "README.md"})
DOC_ONLY_PREFIXES = ("doc/", ".agents/", ".github/ISSUE_TEMPLATE/", ".github/PULL_REQUEST_TEMPLATE")
SHARED_TEST_PREFIXES = (
    "tests/Shared/",
    "tests/SharedData/",
    "tests/Ravia.M16.FixtureLib/",
    "tests/Ravia.M9c.ExternalFixtures/",
    "tests/Ravia.M16.CleanFeed/",
    "tests/AndroidHostConsumers/",
)
FORBIDDEN_TEST_TOKENS_RE = re.compile(
    r"\bSkip\s*=|\[\s*ExcludeFromCodeCoverage\b|\bConditional\b|"
    r"^\s*#\s*(?:if|elif|else|endif|define|undef|pragma)\b|/\*|\*/|\"\"\"|"
    r"\bpartial\s+(?:class|struct|record|interface)\b|^\s*\[\s*(?:assembly|module)\s*:|"
    r"\bModuleInitializer\b|\bCollectionDefinition\b"
)
SAFE_TEST_ATTR_RE = re.compile(r"^(?:[\w.]*\.)?(Fact|Theory|InlineData|MemberData|ClassData|Trait)$")
TEST_METHOD_SIG_RE = re.compile(
    r"^public\s+(?:(?:static|async)\s+)*(?:void|Task|ValueTask)\s+([A-Za-z_]\w*)\s*\("
)
NEW_TEST_CLASS_RE = re.compile(r"^public\s+(?:sealed\s+)?class\s+([A-Za-z_]\w*)\s*(\{?)$")
EXISTING_METHOD_RE = re.compile(
    r"\b(?:public|private|protected|internal)\s+(?:(?:static|async|virtual|override|sealed|new)\s+)*"
    r"[\w<>,.?\[\]]+\s+([A-Za-z_]\w*)\s*(?:<[^>]+>)?\s*\("
)
CLASS_HEADER_RE = re.compile(r"\bclass\s+[A-Za-z_]\w*")
BLOCK_HEADER_RE = re.compile(r"\b(?:namespace|class|struct|record|interface)\b")
HUNK_RE = re.compile(r"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@")


def _check_key(item):
    return (item["check"], item.get("subject") or "")


def _check_label(check_id, subject=""):
    return f"{check_id} [{subject}]" if subject else check_id


def is_doc_path(path):
    return path in DOC_ONLY_EXACT or path.startswith(DOC_ONLY_PREFIXES)


def is_non_input_doc(path, manifest=None):
    """True iff `path` is a doc file AND matches NO declared check or fixture input (H13, M3)."""
    if not is_doc_path(path) or manifest is None:
        return False
    checks_obj = manifest.get("checks", {})
    check_items = checks_obj.items() if isinstance(checks_obj, dict) else (
        (c.get("id"), c) for c in checks_obj if isinstance(c, dict)
    )
    for cid, spec in check_items:
        if cid == "text.whitespace" or not isinstance(spec, dict):
            continue
        if any(graph.matches(glob, path) for glob in spec.get("inputs", ())):
            return False
    # H13: normalized manifests store `fixtures` as a dict {id: spec}, raw manifests as a list of specs.
    fixtures_obj = manifest.get("fixtures", {})
    fixture_items = fixtures_obj.values() if isinstance(fixtures_obj, dict) else fixtures_obj
    for fix in fixture_items:
        if isinstance(fix, dict) and any(graph.matches(glob, path) for glob in fix.get("inputs", ())):
            return False
    return True


def _is_non_gate_validation_file(path):
    return path not in CI_GATE_FILES and path.startswith("tools/validation/")


def _strip_line_comment(line):
    """Strip trailing `//` comment outside simple string/char literals."""
    in_str, escape = None, False
    for idx, ch in enumerate(line):
        if escape:
            escape = False
            continue
        if in_str:
            if ch == "\\" and in_str != '@"':
                escape = True
            elif (in_str in ('"', '@"') and ch == '"') or (in_str == "'" and ch == "'"):
                in_str = None
            continue
        if ch == "@" and idx + 1 < len(line) and line[idx + 1] == '"':
            in_str = '@"'
            continue
        if ch in ('"', "'"):
            in_str = ch
            continue
        if ch == "/" and idx + 1 < len(line) and line[idx + 1] == "/":
            return line[:idx]
    return line


def _scan_body_braces(code, start_depth):
    """Step brace depth character-by-character outside string/char literals.

    Returns `(end_depth, opened_any, trailing_after_zero, ok)`: `trailing_after_zero` is True if
    ANY non-whitespace token appears after `depth` drops back to `0` on the same line (H8).
    """
    in_str, escape, depth, opened, closed_to_zero, trailing, idx = None, False, start_depth, False, False, False, 0
    while idx < len(code):
        ch = code[idx]
        if escape:
            escape = False
            idx += 1
            continue
        if in_str:
            if in_str == '@"':
                if ch == '"':
                    if idx + 1 < len(code) and code[idx + 1] == '"':
                        idx += 2
                        continue
                    in_str = None
            else:
                if ch == "\\":
                    escape = True
                elif ch == in_str:
                    in_str = None
            idx += 1
            continue
        if closed_to_zero:
            if not ch.isspace():
                trailing = True
            idx += 1
            continue
        if ch == "@" and idx + 1 < len(line := code) and line[idx + 1] == '"':
            in_str = '@"'
            idx += 2
            continue
        if ch in ('"', "'"):
            in_str = ch
        elif ch == "{":
            depth += 1
            opened = True
        elif ch == "}":
            depth -= 1
            if depth < 0:
                return depth, opened, True, False
            if depth == 0:
                closed_to_zero = True
        idx += 1
    return depth, opened, trailing, in_str is None


def parse_archived_log_meta(log_path):
    """Parse the execution-time `[keep-results-meta] {...}` JSON trailer from an archived log (H2)."""
    try:
        lines = Path(log_path).read_text(encoding="utf-8", errors="replace").splitlines()
    except OSError:
        return None
    for line in reversed(lines):
        if line.startswith(LOG_META_PREFIX):
            try:
                obj = json.loads(line[len(LOG_META_PREFIX):])
            except ValueError:
                return None
            return obj if isinstance(obj, dict) else None
    return None


def validate_ci_coverage_payload(cov_obj, manifest, *, expected_configuration="Debug", expected_run_id=None):
    """Shared strict validator for `artifacts/coverage.json` across live capture, import, and reuse (H5)."""
    problems = []
    if not isinstance(cov_obj, dict):
        return ["artifacts/coverage.json must be a JSON object"]
    covered = cov_obj.get("covered")
    valid = cov_obj.get("valid")
    if type(covered) is not int or type(valid) is not int:
        problems.append(
            f"artifacts/coverage.json requires integer 'covered' and 'valid' counts (got {covered!r}/{valid!r})"
        )
    elif valid <= 0 or covered <= 0 or covered > valid:
        problems.append(f"artifacts/coverage.json has invalid coverage counts ({covered}/{valid})")
    elif (100.0 * covered / valid) < 90.0:
        problems.append(f"artifacts/coverage.json line coverage {100.0 * covered / valid:.2f}% is below 90%")

    cfg = cov_obj.get("configuration")
    if not isinstance(cfg, str) or not cfg.strip():
        problems.append("artifacts/coverage.json is missing required 'configuration'")
    elif expected_configuration and cfg != expected_configuration:
        problems.append(f"artifacts/coverage.json configuration {cfg!r} != expected {expected_configuration!r}")

    cov_rid = cov_obj.get("run_id")
    if not isinstance(cov_rid, str) or not cov_rid.strip():
        problems.append("artifacts/coverage.json is missing required inner 'run_id'")
    elif expected_run_id is not None and cov_rid != expected_run_id:
        problems.append(f"artifacts/coverage.json run_id {cov_rid!r} != expected {expected_run_id!r}")

    suites = cov_obj.get("suites")
    suites_valid = isinstance(suites, list) and bool(suites) and all(isinstance(s, str) and s.strip() for s in suites)
    if not suites_valid:
        problems.append("artifacts/coverage.json is missing a non-empty 'suites' list")

    flavors = cov_obj.get("native_flavors")
    if not isinstance(flavors, dict):
        problems.append("artifacts/coverage.json must contain a 'native_flavors' object")
    if isinstance(manifest, dict):
        exp_flavors = native_flavor.expected_suite_flavors(manifest)
        exp_modes = native_flavor.expected_suite_modes(manifest)
        if exp_flavors:
            expected_suites = sorted(exp_flavors)
            if suites_valid and sorted(suites) != expected_suites:
                problems.append(
                    f"artifacts/coverage.json suites {sorted(suites)} != manifest suites {expected_suites}"
                )
            if isinstance(flavors, dict):
                problems.extend(native_flavor.verify_suite_flavors(
                    flavors, exp_flavors, expected_suites, expected_modes=exp_modes
                ))
    return problems


def validate_archived_native_record(payload, check_spec, *, check_id, source, expected_flavor):
    """Enforce live-grade native flavor record verification on imported/reused evidence payloads (H5)."""
    if expected_flavor is None or check_id == "ci.full":
        return None
    if payload.get("native_flavor") != expected_flavor:
        return f"archived evidence flavor {payload.get('native_flavor')!r} != expected {expected_flavor!r}"
    nrec = payload.get("native_flavor_record")
    if not isinstance(nrec, dict):
        return f"archived evidence for {check_id} is missing required 'native_flavor_record'"
    if nrec.get("problems"):
        return f"archived native_flavor_record contains failures: {nrec['problems'][0]}"
    if nrec.get("flavor") != expected_flavor:
        return f"archived native_flavor_record flavor {nrec.get('flavor')!r} != expected {expected_flavor!r}"
    if source == "trx":
        projects = (check_spec or {}).get("projects") or ()
        suite_stem = Path(projects[0]).stem if (projects and str(projects[0]).endswith(".csproj")) else check_id
        exp_mode = (check_spec or {}).get("native_mode")
        probs = native_flavor.verify_suite_flavors(
            {suite_stem: nrec}, {suite_stem: expected_flavor}, [suite_stem],
            expected_modes={suite_stem: exp_mode} if exp_mode else None,
        )
        if probs:
            return f"archived TRX native_flavor_record failed verification: {probs[0]}"
    elif source == "cargo-package":
        if nrec.get("verified_by") != "cargo-metadata":
            return f"archived cargo-package native_flavor_record lacks verified_by='cargo-metadata'"
    else:
        if nrec.get("verified_by") != "cargo-workspace":
            return f"archived cargo workspace native_flavor_record lacks verified_by='cargo-workspace'"
    return None


def _inside_class_not_method(before_lines, insert_after_line):
    """True iff `insert_after_line` lies at a complete member boundary directly inside a class body (H8)."""
    stack, pending = [], None
    for line in before_lines[:insert_after_line]:
        code = _strip_line_comment(line)
        if "/*" in code or "*/" in code:
            return False
        if CLASS_HEADER_RE.search(code):
            pending = "class"
        elif BLOCK_HEADER_RE.search(code):
            pending = "type"
        for ch in code:
            if ch == "{":
                stack.append(pending or "body")
                pending = None
            elif ch == "}":
                if not stack:
                    return False
                stack.pop()
                pending = None
            elif ch == ";":
                pending = None
    if not (bool(stack) and stack[-1] == "class" and all(kind in ("class", "type") for kind in stack)):
        return False

    # H8: require complete member boundaries on BOTH sides (never inside an existing attribute/declaration group!).
    prev_code = ""
    for line in reversed(before_lines[:insert_after_line]):
        stripped = _strip_line_comment(line).strip()
        if stripped:
            prev_code = stripped
            break
    if not prev_code or prev_code[-1] not in ("{", "}", ";"):
        return False

    next_code = ""
    for line in before_lines[insert_after_line:]:
        stripped = _strip_line_comment(line).strip()
        if stripped:
            next_code = stripped
            break
    if not next_code or not MEMBER_START_RE.match(next_code):
        return False
    return True


def _extract_attr_names(attr_line):
    """Extract top-level attribute names from a `[Attr1, Attr2(...)]` line, or None if invalid/multiline."""
    s = attr_line.strip()
    if not (s.startswith("[") and s.endswith("]")):
        return None
    inner = s[1:-1].strip()
    if not inner:
        return None
    names, depth, in_str, buf = [], 0, None, []
    for ch in inner:
        if in_str:
            if ch == in_str:
                in_str = None
            buf.append(ch)
            continue
        if ch in ('"', "'"):
            in_str = ch
            buf.append(ch)
        elif ch == "(":
            depth += 1
            buf.append(ch)
        elif ch == ")":
            depth -= 1
            buf.append(ch)
        elif ch == "," and depth == 0:
            names.append("".join(buf).strip())
            buf = []
        else:
            buf.append(ch)
    if depth != 0 or in_str is not None:
        return None
    names.append("".join(buf).strip())
    parsed = []
    for item in names:
        head = item.split("(", 1)[0].strip()
        if not head:
            return None
        parsed.append(head)
    return parsed


def _parse_isolated_test_methods(code_lines):
    """Parse `code_lines` strictly as one or more isolated `[Fact]`/`[Theory]` methods (H8).

    Returns `(ok: bool, method_names: list[str])`. Rejects any trailing code after a method's
    closing `}` on the same line, any non-test member, any helper, or unbalanced braces.
    """
    state, has_fact_or_theory, depth, sig_buf = "expect_attr", False, 0, ""
    method_names = []
    current_name = None
    for raw in code_lines:
        stripped = _strip_line_comment(raw).strip()
        if not stripped:
            continue
        if state == "in_body":
            depth, _, trailing, ok = _scan_body_braces(stripped, depth)
            if not ok or trailing:
                return False, []
            if depth == 0:
                method_names.append(current_name)
                current_name, state, has_fact_or_theory, sig_buf = None, "expect_attr", False, ""
            continue
        if state == "expect_attr":
            if stripped.startswith("["):
                attrs = _extract_attr_names(stripped)
                if not attrs:
                    return False, []
                for name in attrs:
                    m = SAFE_TEST_ATTR_RE.fullmatch(name)
                    if not m:
                        return False, []
                    if m.group(1) in ("Fact", "Theory"):
                        has_fact_or_theory = True
                continue
            if not has_fact_or_theory:
                return False, []
            sig_buf, state = stripped, "in_sig"
        elif state == "in_sig":
            sig_buf = f"{sig_buf} {stripped}"
        if state == "in_sig":
            sig_m = TEST_METHOD_SIG_RE.match(sig_buf)
            if not sig_m:
                return False, []
            current_name = sig_m.group(1)
            if "{" in stripped:
                before_brace, brace_part = stripped.split("{", 1)
                if ")" not in sig_buf.split("{", 1)[0]:
                    return False, []
                if ";" in before_brace:
                    return False, []
                depth, opened, trailing, ok = _scan_body_braces("{" + brace_part, 0)
                if not ok or not opened or trailing:
                    return False, []
                if depth == 0:
                    method_names.append(current_name)
                    current_name, state, has_fact_or_theory, sig_buf = None, "expect_attr", False, ""
                else:
                    state = "in_body"
            elif "=>" in sig_buf or stripped.endswith(";"):
                return False, []
    ok = state == "expect_attr" and not has_fact_or_theory and depth == 0 and len(method_names) >= 1
    return ok, (method_names if ok else [])


def _is_isolated_new_test_file(path, after_text, before_tree):
    """Verify a brand-new test file contains ONLY isolated non-static/non-partial test classes with `[Fact]`/`[Theory]` methods (H8)."""
    lines = after_text.splitlines()
    for line in lines:
        if FORBIDDEN_TEST_TOKENS_RE.search(line):
            return f"new test file {path} uses forbidden attribute/directive/partial ({line.strip()[:80]})"
    idx = 0
    seen_ns = False
    while idx < len(lines):
        s = _strip_line_comment(lines[idx]).strip()
        if not s:
            idx += 1
            continue
        if s.startswith("using ") and s.endswith(";") and "static " not in s and "=" not in s:
            idx += 1
            continue
        if not seen_ns and s.startswith("namespace ") and s.endswith(";"):
            seen_ns = True
            idx += 1
            continue
        break
    if not seen_ns or idx >= len(lines):
        return f"new test file {path} must use file-scoped namespace and isolated test class declarations"

    # Must contain a single `public [sealed] class <Name>` whose body is strictly isolated [Fact]/[Theory] methods.
    header = _strip_line_comment(lines[idx]).strip()
    cls_m = NEW_TEST_CLASS_RE.match(header)
    if not cls_m:
        return f"new test file {path} declares non-isolated top-level type/member ({header[:80]})"
    cls_name = cls_m.group(1)
    idx += 1
    if not cls_m.group(2):
        while idx < len(lines) and not _strip_line_comment(lines[idx]).strip():
            idx += 1
        if idx >= len(lines) or _strip_line_comment(lines[idx]).strip() != "{":
            return f"new test file {path} has non-standard class opening brace"
        idx += 1

    # Find closing brace at end of file (no trailing declarations after class).
    end_idx = len(lines) - 1
    while end_idx >= idx and not _strip_line_comment(lines[end_idx]).strip():
        end_idx -= 1
    if end_idx < idx or _strip_line_comment(lines[end_idx]).strip() != "}":
        return f"new test file {path} does not end cleanly with class closing brace"
    body_lines = lines[idx:end_idx]
    ok, names = _parse_isolated_test_methods(body_lines)
    if not ok or not names:
        return f"new test file {path} contains non-test members or helpers outside [Fact]/[Theory] methods"

    # Ensure new class name does not collide with any existing file's type in the same test suite project.
    parts = Path(path).parts
    suite_prefix = f"{parts[0]}/{parts[1]}/" if len(parts) >= 2 else (str(Path(path).parent.as_posix()) + "/")
    existing_siblings = [p for p in before_tree.files if p.startswith(suite_prefix) and p.endswith(".cs")]
    if existing_siblings:
        cls_pat = re.compile(rf"\b(?:class|struct|record|interface)\s+{re.escape(cls_name)}\b")
        for sibling, raw in before_tree.read(existing_siblings).items():
            if cls_pat.search(raw.decode("utf-8-sig", errors="replace")):
                return f"new test file {path} class name {cls_name!r} collides with {sibling}"
    return None


def _test_edit_weakens_or_removes(path, before_tree, after_tree):
    """Fail-closed check: return a reason if a test edit may remove or weaken any test; None only if provably safe (H8)."""
    if path not in after_tree.files:
        return f"deleted test file {path}"
    if path.startswith(SHARED_TEST_PREFIXES):
        return f"shared test fixture/helper changed ({path})"
    if not path.endswith(".cs"):
        return f"non-C# test file changed ({path})"
    after_text = after_tree.read([path])[path].decode("utf-8-sig", errors="replace")
    if path not in before_tree.files:
        return _is_isolated_new_test_file(path, after_text, before_tree)

    before_text = before_tree.read([path])[path].decode("utf-8-sig", errors="replace")
    if re.search(r"\bpartial\s+(?:class|struct|record|interface)\b", before_text):
        return f"test edit in partial type {path} cannot be proven non-weakening"
    existing_methods = set(EXISTING_METHOD_RE.findall(before_text)) | set(
        re.findall(r"\b([A-Za-z_]\w*)\s*\(", before_text)
    )
    before_lines, after_lines = before_text.splitlines(), after_text.splitlines()
    hunk_insert_at, hunk_removed, hunk_added = None, [], []

    def check_hunk():
        if hunk_insert_at is None:
            return None
        for line in hunk_removed:
            stripped = line.strip()
            if stripped and not stripped.startswith("//"):
                return f"test edit in {path} modifies or removes existing code ({stripped[:80]})"
        for line in hunk_added:
            if FORBIDDEN_TEST_TOKENS_RE.search(line):
                return f"test edit in {path} adds forbidden attribute, directive, or comment ({line.strip()[:80]})"
        code_added = [line for line in hunk_added if line.strip() and not line.strip().startswith("//")]
        if not code_added:
            return None
        if not _inside_class_not_method(before_lines, hunk_insert_at):
            return f"test edit in {path} inserts code outside a non-partial test class body"
        ok, added_names = _parse_isolated_test_methods(code_added)
        if not ok:
            return f"test edit in {path} is not strictly isolated new [Fact]/[Theory] test method(s)"
        shadowed = sorted(set(added_names) & existing_methods)
        if shadowed:
            return f"test edit in {path} overloads/shadows existing member(s): {', '.join(shadowed)}"
        return None

    for line in difflib.unified_diff(before_lines, after_lines, lineterm="", n=0):
        if line.startswith(("---", "+++")):
            continue
        match = HUNK_RE.match(line)
        if match:
            problem = check_hunk()
            if problem is not None:
                return problem
            old_start, old_count = int(match.group(1)), int(match.group(2) or "1")
            hunk_insert_at = old_start if old_count == 0 else max(0, old_start - 1)
            hunk_removed, hunk_added = [], []
        elif line.startswith("-"):
            hunk_removed.append(line[1:])
        elif line.startswith("+"):
            hunk_added.append(line[1:])
    return check_hunk()


def _ci_mid_run_drift_problem(delta_snap, manifest=None):
    """During ci.full, only non-input doc files may change; any other file (including doc/0*.md) invalidates the run (M3)."""
    if delta_snap.problems:
        return "git anomaly during ci.full"
    bad = [p for p in delta_snap.paths if not is_non_input_doc(p, manifest)]
    if bad:
        return f"input file(s) changed during ci.full: {', '.join(bad[:5])}"
    return None


def ci_keep_analysis(delta_snap, before_tree, after_tree, delta_plan, manifest=None):
    """Apply AGENTS.md exact rule for keeping `make ci` across a fix diff (H8 + H13 + M3)."""
    if delta_snap.problems or delta_plan.get("unresolved"):
        return False, "diff has git or graph problems; must rerun make ci", []
    paths = delta_snap.paths
    if not paths:
        return True, "no diff between recorded tree and current tree", []

    active_manifest = manifest if manifest is not None else load_manifest_from_tree(ROOT, after_tree)
    touched_validation, touched_tests, touched_input_docs = False, False, []
    for path in paths:
        if is_doc_path(path):
            if not is_non_input_doc(path, active_manifest):
                touched_input_docs.append(path)
            continue
        if _is_non_gate_validation_file(path):
            touched_validation = True
            continue
        if path.startswith("tests/"):
            reason = _test_edit_weakens_or_removes(path, before_tree, after_tree)
            if reason is not None:
                return False, f"{reason}; must rerun make ci", []
            touched_tests = True
            continue
        return False, f"changed {path} (product code, build, SDK, toolchain, or gate script); must rerun make ci", []

    if (touched_tests or touched_input_docs) and delta_plan.get("mode") == "full":
        return False, "edit escalated planner to full validation; must rerun make ci", []

    replacements, seen = [], set()

    def add_replacement(entry):
        key = _check_key(entry)
        if key not in seen:
            seen.add(key)
            replacements.append(entry)

    for entry in delta_plan.get("checks", ()):
        if entry["check"] != "ci.full":
            add_replacement(entry)
    catalog = active_manifest.get("checks", {})
    for entry in delta_plan.get("integration_extras", ()):
        if "ci.full" in manifest_schema.covering_chain(catalog, entry["check"]):
            add_replacement(entry)

    for doc_path in touched_input_docs:
        covered = any(
            any(graph.matches(glob, doc_path) for glob in catalog.get(rep["check"], {}).get("inputs", ()))
            for rep in replacements
        )
        if not covered:
            return False, f"changed input document {doc_path} has no selected replacement check; must rerun make ci", []

    if touched_validation:
        for req_id in ("validation.selftest", "validation.boundaries"):
            if req_id in catalog:
                spec = catalog[req_id]
                add_replacement({
                    "check": req_id, "subject": "", "command": list(spec["command"]),
                    "cwd": spec.get("cwd", "."), "depends": list(spec.get("depends", ())),
                    "filter": None, "reasons": ["Planner or validation manifest changed while keeping ci.full"],
                })

    kinds = [*(["validation tooling/manifest"] if touched_validation else []),
             *(["non-weakening test fix"] if touched_tests else []),
             *(["input-checked docs"] if touched_input_docs else [])] or ["docs/records only"]
    return True, f"diff touches only {', '.join(kinds)}; running selected task checks instead", replacements


def _check_affected_by_delta(check_id, subject, delta_snap, delta_plan, manifest):
    """Conservative test: returns `(affected: bool, reason: str)` for one check across `delta_plan`."""
    if not delta_snap.paths:
        return False, ""
    if delta_snap.problems or delta_plan.get("unresolved"):
        return True, "diff contains git problems or unresolved graph edges"
    if check_id == "text.whitespace":
        return True, "working tree changed since last whitespace check"
    if delta_plan.get("mode") == "full":
        return True, "diff escalated planner to full validation"

    selected_items = [
        *delta_plan.get("checks", ()),
        *delta_plan.get("integration_extras", ()),
        *delta_plan.get("prerequisites", ()),
    ]
    selected_ids = {item["check"] for item in selected_items}
    selected_keys = {_check_key(item) for item in selected_items}
    if (check_id, subject) in selected_keys or (not subject and check_id in selected_ids):
        return True, f"diff selects {check_id}"

    catalog = manifest.get("checks", {})
    for sel_id in sorted(selected_ids):
        spec = catalog.get(sel_id, {})
        covers = set(manifest_schema.covering_chain(catalog, sel_id)) | set(manifest_schema.superseding_checks(catalog, sel_id))
        if check_id in covers or spec.get("within") == check_id:
            return True, f"diff selects {sel_id} (covered by {check_id})"
    if check_id in FEED_CONSUMERS and (selected_ids & FEED_PRODUCERS):
        return True, f"diff affects package feed producer(s) {', '.join(sorted(selected_ids & FEED_PRODUCERS))}"
    return False, ""
