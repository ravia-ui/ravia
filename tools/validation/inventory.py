#!/usr/bin/env python3
"""DX2 1.0 inventory, multiset case reconciliation, and report loss controls.

Reconciles case multisets (preserving theory rows and duplicates), compares normalized per-assembly
coverage line sets, verifies report completeness across solution/disk/TRX/coverage (B2), and
assembles the full DX2 1.0 repository inventory snapshot via inventory_audit.
"""

import argparse
from collections import Counter, defaultdict
from datetime import datetime, timezone
import json
from pathlib import Path
import platform
import re
import sys
import xml.etree.ElementTree as ET

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import boundaries
import changes
import coverage
import graph
from inventory_audit import (
    AREA_BY_MODULE,
    _scan_cs_test_methods,
    audit_hidden_builds_and_fixtures,
    capture_build_traces,
    classify_file_role,
    classify_project,
    detect_forbidden_edges,
    discover_source_test_index,
    inventory_areas,
    inventory_samples,
    longest_dependency_chain,
)
import legacy_edges
import native_flavor
import planner
import results
import suite_budgets

SCHEMA_VERSION = 1
BUILT_ASSEMBLY = re.compile(r".*[/\\]bin[/\\]([^/\\]+)[/\\](?:[^/\\]+[/\\])*[^/\\]+\Z", re.I)
CARGO_LIST_LINE = re.compile(r"^(\S+): test$")
DOTNET_LIST_HEADER = re.compile(r"The following Tests are available:")


# Discovery & TRX parsers (preserving exact theory rows and duplicates as multisets)


def split_case_identity(case_identity):
    """Extract (namespace, class_name, method_name) from a VSTest/xUnit case display name."""
    head = case_identity.split("(", 1)[0].strip()
    if "." not in head:
        return "", "", head
    prefix, _, method = head.rpartition(".")
    if "." in prefix:
        namespace, _, cls = prefix.rpartition(".")
    else:
        namespace, cls = "", prefix
    return namespace, cls, method


def parse_dotnet_list_tests(text, project, configuration="Debug"):
    """Parse `dotnet test --list-tests` output into ordered case records (preserving duplicates)."""
    records = []
    in_list = False
    for raw_line in text.splitlines():
        if DOTNET_LIST_HEADER.search(raw_line):
            in_list = True
            continue
        if not in_list:
            continue
        stripped = raw_line.strip()
        if not stripped:
            continue
        if not raw_line.startswith((" ", "\t")):
            in_list = False
            continue
        namespace, cls, method = split_case_identity(stripped)
        records.append({
            "project": project,
            "namespace": namespace,
            "class_name": cls,
            "method_name": method,
            "case_identity": stripped,
            "configuration": configuration,
        })
    return records


def parse_cargo_list_tests(text, crate, features=("default",), configuration="dev"):
    """Parse `cargo test -- --list` output into ordered case records (preserving duplicates)."""
    records = []
    for line in text.splitlines():
        match = CARGO_LIST_LINE.match(line.strip())
        if not match:
            continue
        full = match.group(1)
        module_path, _, method = full.rpartition("::")
        records.append({
            "project": crate,
            "namespace": module_path,
            "class_name": module_path.rsplit("::", 1)[-1] if module_path else crate,
            "method_name": method,
            "case_identity": full,
            "features": list(features),
            "configuration": configuration,
        })
    return records


def build_source_lookup(source_tests):
    """Build lookup dict keyed by (project, class_name, method_name) and (class_name, method_name)."""
    lookup = {}
    for entry in source_tests.get("csharp", ()):
        lookup[(entry["project"], entry["class_name"], entry["method_name"])] = entry
        lookup.setdefault((entry["class_name"], entry["method_name"]), entry)
    return lookup


def parse_trx_inventory(path, project=None, configuration="Debug", source_index=None):
    """Parse a TRX file into case records enriched with static source file and owner when available."""
    if source_index and "csharp" in source_index:
        source_index = build_source_lookup(source_index)
    source_index = source_index or {}
    records = results.parse_trx_cases(path, project=project, configuration=configuration)
    for rec in records:
        key = (rec["project"], rec["class_name"], rec["method_name"])
        fallback_key = (rec["class_name"], rec["method_name"])
        meta = source_index.get(key) or source_index.get(fallback_key)
        if meta:
            rec["source_file"] = meta["source_file"]
            rec["owner"] = meta["owner"]
            rec["collections"] = meta["collections"]
        else:
            rec["source_file"] = None
            rec["owner"] = None
            rec["collections"] = []
    return records


# Multiset case reconciliation & normalized coverage line-set reconciliation (B2)


def case_multiset(records):
    """Build exact Counter of (project, case_identity) preserving duplicates and theory rows."""
    counter = Counter()
    for rec in records:
        if rec.get("outcome") == "NotExecuted":
            continue
        counter[(rec["project"], rec["case_identity"])] += 1
    return counter


def _parse_case_key(raw, label, problems):
    """Validate a mapping key as (project, case_identity)."""
    if isinstance(raw, tuple) and len(raw) == 2 and all(isinstance(part, str) and part.strip() for part in raw):
        return raw
    if isinstance(raw, str) and "::" in raw:
        project, case_id = raw.split("::", 1)
        if project.strip() and case_id.strip():
            return (project, case_id)
    problems.append(f"Malformed mapping {label} (expected 'Project::CaseIdentity'): {raw!r}")
    return None


def reconcile_case_multisets(before_records, after_records, mapping=None, allowed_skips=()):
    """Verify exact multiset preservation across a test move/split (B2).

    mapping: optional dict of old_key -> new_key or list[new_key], where keys are
             "Project::CaseIdentity" or (project, case_identity). Supports 1:1 moves and 1:N splits.
    Returns list of problem strings (empty means exact reconciliation passed).
    """
    problems = []
    allowed = set(allowed_skips)
    if not before_records:
        problems.append("Before case list is empty; cannot prove preservation")
    if not after_records:
        problems.append("After case list is empty; no executed cases recorded")

    for side, records in (("before", before_records), ("after", after_records)):
        for rec in records:
            if rec.get("outcome") == "NotExecuted":
                ident = rec["case_identity"]
                method = f"{rec.get('class_full') or rec.get('class_name')}.{rec.get('method_name')}"
                if ident not in allowed and method not in allowed:
                    problems.append(f"Skipped case without allowed reason ({side}): {rec['project']}::{ident}")
            elif side == "after" and rec.get("outcome") and rec["outcome"] != "Passed":
                problems.append(f"Non-passing case: {rec['project']}::{rec['case_identity']} ({rec['outcome']})")

    norm_map = {}
    for src, dst in (mapping or {}).items():
        src_key = _parse_case_key(src, "source", problems)
        targets = [dst] if isinstance(dst, (str, tuple)) else list(dst) if isinstance(dst, list) else []
        if not targets:
            problems.append(f"Empty mapping target list for {src!r}; mapping cannot drop cases")
            continue
        parsed_targets = []
        for target in targets:
            parsed = _parse_case_key(target, f"target for {src!r}", problems)
            if parsed is not None:
                parsed_targets.append(parsed)
        if src_key is not None and parsed_targets:
            norm_map[src_key] = parsed_targets

    before_counts = case_multiset(before_records)
    used_keys = set()
    expected = Counter()
    for key, count in before_counts.items():
        if key in norm_map:
            used_keys.add(key)
            for target in norm_map[key]:
                expected[target] += count
        else:
            expected[key] += count

    for unused in sorted(set(norm_map) - used_keys):
        problems.append(f"Unused mapping key matched no before case: {unused[0]}::{unused[1]}")

    actual = case_multiset(after_records)

    for key in sorted(expected.keys() | actual.keys()):
        exp_n = expected.get(key, 0)
        act_n = actual.get(key, 0)
        label = f"{key[0]}::{key[1]}"
        if act_n < exp_n:
            problems.append(f"Missing case or theory row: {label} (expected {exp_n}, got {act_n})")
        elif act_n > exp_n:
            if exp_n == 0:
                problems.append(f"Unexpected extra case: {label} (count {act_n})")
            else:
                problems.append(f"Duplicate case or theory row: {label} (expected {exp_n}, got {act_n})")
    return problems


COVERED_LINES = re.compile(r"(?P<assembly>[^:]+)::(?P<path>[^:]+):(?P<first>[1-9]\d*)(?:-(?P<last>[1-9]\d*))?")


def _parse_lines(text, problems):
    """(assembly, 'path:line') for each line of 'Assembly::path:first-last'."""
    match = COVERED_LINES.fullmatch(text) if isinstance(text, str) else None
    first = int(match["first"]) if match else 1
    last = int(match["last"] or first) if match else 0
    if last < first:
        problems.append(f"Malformed line mapping (expected 'Assembly::path:first-last'): {text!r}")
        return []
    return [(match["assembly"], f"{match['path']}:{line}") for line in range(first, last + 1)]


def _parse_line_moves(line_moves, retired, problems):
    """({old line: [new lines]}, {retired line}, the old lines of each entry). A split names several targets."""
    moves, gone, entries = {}, set(), []

    def claim(lines, label):
        for line in lines:
            if line in moves or line in gone:
                problems.append(f"Ambiguous line mapping: {line[0]}::{line[1]} appears twice")
        entries.append((label, lines))
    for item in line_moves:
        targets = item.get("to") if isinstance(item, dict) and set(item) == {"from", "to"} else None
        if not isinstance(targets, list) or not targets:
            problems.append(f"A line mapping needs 'from' and a list 'to', and removed code belongs in retired_lines: {item!r}")
            continue
        sources, parsed = _parse_lines(item["from"], problems), [_parse_lines(target, problems) for target in targets]
        if not sources or not all(parsed):
            continue
        if any(len(target) != len(sources) for target in parsed):
            problems.append(f"Line mapping drops or adds lines: {item!r}")
            continue
        claim(sources, item["from"])
        moves.update({source: [target[i] for target in parsed] for i, source in enumerate(sources)})
    for item in retired:
        if not isinstance(item, dict) or set(item) != {"lines", "reason"} or not str(item["reason"]).strip():
            problems.append(f"Retired lines need 'lines' and a 'reason': {item!r}")
            continue
        lines = _parse_lines(item["lines"], problems)
        claim(lines, item["lines"])
        gone.update(lines)
    return moves, gone, entries


def reconcile_coverage_sets(before_lines, after_lines, path_map=None, line_moves=(), retired=()):
    """Compare normalized covered line sets per product assembly ({assembly: [path:line, ...]}).

    path_map renames whole files inside their assembly. line_moves, a list of {"from": lines, "to": [lines, ...]},
    follows code to other lines, files or assemblies, where lines is 'Assembly::path:first-last'. retired, a list of
    {"lines": lines, "reason": text}, names code that was deleted. All other lines must stay exactly as they were.
    """
    path_map = path_map or {}
    problems = []
    moves, gone, entries = _parse_line_moves(line_moves, retired, problems)
    before = {(assembly, entry) for assembly, lines in before_lines.items() for entry in lines}
    after = {(assembly, entry) for assembly, lines in after_lines.items() for entry in lines}
    for label, lines in entries:
        if not before & set(lines):
            problems.append(f"Unused line mapping matched no covered line: {label}")

    expected, moved = Counter(), []
    for assembly, entry in sorted(before - gone):
        if (assembly, entry) in moves:
            targets = moves[assembly, entry]
            moved.extend(targets)
        else:
            path, _, line = entry.rpartition(":")
            targets = [(assembly, f"{path_map.get(path, path)}:{line}")]
        expected.update(targets)
    for (assembly, entry), count in sorted(expected.items()):
        if count > 1:
            problems.append(f"Ambiguous line mapping: {count} covered lines end at {assembly}::{entry}")

    def by_assembly(lines):
        grouped = defaultdict(list)
        for assembly, entry in sorted(lines):
            grouped[assembly].append(entry)
        return dict(grouped)
    lost = by_assembly(expected.keys() - after)
    problems += [f"{assembly}: lost {len(lines)} covered lines (first: {lines[0]})" for assembly, lines in lost.items()]
    return {"lost": lost, "added": by_assembly(after - expected.keys()), "moved": by_assembly(set(moved)),
            "retired": by_assembly(before & gone), "problems": problems}


# End-to-end report completeness verification (B2)


def built_configurations(trx):
    """Build configurations of the test assemblies in a report, from the last bin/<Configuration>/ in their path."""
    stores = {item.get("storage") or "" for item in ET.parse(trx).getroot().iterfind("{*}TestDefinitions/{*}UnitTest")}
    return {match[1].lower() if (match := BUILT_ASSEMBLY.match(store)) else "unknown" for store in stores}


def check_run_id(root, run_id, configuration, began, coverage_summary):
    """Problems of the run ID. A TRX has no field for it, so only the merged coverage report of the run shows it."""
    path = root / "artifacts/coverage.json"
    try:
        report = json.loads(path.read_text(encoding="utf-8"))
        written = path.stat().st_mtime
        found = {name: report.get(name) for name in ("run_id", "configuration", "suites", "covered", "valid")}
    except (OSError, ValueError, AttributeError) as exc:
        return [f"Run ID {run_id} cannot be confirmed, because artifacts/coverage.json cannot be read: {exc!r}"]
    wanted = {"run_id": run_id, "configuration": configuration,
              **{name: coverage_summary[name] for name in ("suites", "covered", "valid") if coverage_summary}}
    problems = [f"artifacts/coverage.json has {name} {found[name]!r}, expected {value!r}"
                for name, value in wanted.items() if found[name] != value and name != "suites"]
    if found["suites"] != wanted.get("suites", found["suites"]):
        problems.append("artifacts/coverage.json lists other suites than this run")
    if began and written < began:
        problems.append("artifacts/coverage.json is older than this run")
    return problems


def check_reports(root, solution, began=None, configuration="Debug", run_id=None,
                  allowed_skips=(), require_trx=True, require_coverage=True,
                  extra_coverage_paths=(), expected_flavors=None, expected_modes=None, symbol_reader=None):
    """Verify solution + disk test suites have one fresh TRX, canonical coverage report, and matching native flavor.

    `began` is when the run started. When `expected_flavors` is supplied (or `tools/validation/modules.json`
    exists under `root`), per-suite native flavors are verified from a fresh, run-bound `artifacts/coverage.json`
    when `require_coverage=True`, or directly from the current TRX outputs when `require_coverage=False`.
    """
    root = Path(root).resolve()
    solution_path = (root / solution) if not Path(solution).is_absolute() else Path(solution)
    expected = coverage.test_projects(solution_path)
    on_disk = coverage.on_disk_test_projects(root)
    problems = []
    if (expected_flavors is None or expected_modes is None) and (root / planner.MANIFEST).is_file():
        try:
            manifest_data = planner.load_manifest(root)
        except planner.ManifestError:
            raw_manifest = json.loads((root / planner.MANIFEST).read_text(encoding="utf-8"))
            checks_obj = raw_manifest.get("checks", {})
            if isinstance(checks_obj, list):
                checks_obj = {c["id"]: c for c in checks_obj}
            manifest_data = {**raw_manifest, "checks": checks_obj}
        if expected_flavors is None:
            expected_flavors = native_flavor.expected_suite_flavors(manifest_data)
        if expected_modes is None:
            expected_modes = native_flavor.expected_suite_modes(manifest_data)
    if not began:
        problems.append("No start time of the run, so old reports cannot be told apart from new ones")
    if not expected:
        problems.append(f"No test projects found in {solution_path.name}")
    for unregistered in sorted(on_disk - set(expected)):
        problems.append(f"Unregistered test project on disk (missing from {solution_path.name}): {unregistered}")

    trx_summary = {}
    if require_trx:
        trx_by_suite = defaultdict(list)
        for path in sorted(root.glob("tests/*/TestResults/**/*.trx")):
            if results.is_attachment_mirror(path):
                continue
            suite = path.relative_to(root).parts[1]
            trx_by_suite[suite].append(path)
        for suite in expected:
            files = trx_by_suite.get(suite, [])
            if not files:
                problems.append(f"Missing TRX report for {suite} ({configuration})")
                continue
            if len(files) > 1:
                names = ", ".join(f.relative_to(root).as_posix() for f in files)
                problems.append(f"Duplicate TRX reports for {suite} ({configuration}): {names}")
                continue
            ev = results.read_trx(files[0].parent, began=began or 0, configuration=configuration, run_id=run_id)
            suite_problems = results.judge(ev, projects=[f"tests/{suite}/{suite}.csproj"],
                                           allowed={name: "allowed" for name in allowed_skips})
            for problem in suite_problems:
                problems.append(f"{suite}: {problem}")
            if ev.reports:
                problems.extend(f"{suite}: the report is from configuration {found}, expected {configuration}"
                                for found in sorted(built_configurations(files[0]) - {configuration.lower()}))
            trx_summary[suite] = {
                "file": files[0].relative_to(root).as_posix(),
                "executed": ev.executed,
                "unique_cases": len(ev.cases),
                "total_case_runs": sum(ev.cases.values()),
                "configuration": configuration,
                "run_id": run_id,
            }
        for unexpected in sorted(set(trx_by_suite) - set(expected)):
            problems.append(f"Unexpected TRX report from {unexpected}, not in {solution_path.name}")

    cov_summary = {}
    if require_coverage:
        if extra_coverage_paths:
            problems.extend(coverage.validate_report_paths(extra_coverage_paths))
        cov_paths, cov_problems = coverage.find_reports(root, expected, began=began or 0)
        problems.extend(cov_problems)
        if not cov_problems:
            lines, parse_problems = coverage.validate_reports_nonempty(cov_paths, repo_root=root)
            problems.extend(parse_problems)
            if not parse_problems:
                covered = sum(hits > 0 for hits in lines.values())
                valid = len(lines)
                cov_summary = {
                    "configuration": configuration, "run_id": run_id, "suites": expected,
                    "covered": covered, "valid": valid,
                    "percent": round(100 * covered / valid, 4) if valid else 0.0,
                    "assemblies": coverage.by_assembly(lines),
                }

    if run_id is not None:
        problems.extend(check_run_id(root, run_id, configuration, began, cov_summary))

    observed_flavors = {}
    if expected_flavors is not None:
        cov_json_path = root / "artifacts/coverage.json"
        if require_coverage:
            if not cov_json_path.is_file():
                problems.append("Native flavors cannot be confirmed: artifacts/coverage.json is missing")
            else:
                parse_ok = False
                cov_report = None
                try:
                    cov_mtime = cov_json_path.stat().st_mtime
                    cov_report = json.loads(cov_json_path.read_text(encoding="utf-8"))
                    parse_ok = True
                except (OSError, ValueError, AttributeError) as exc:
                    problems.append(f"Native flavors cannot be confirmed from artifacts/coverage.json: {exc!r}")
                if parse_ok and not isinstance(cov_report, dict):
                    problems.append(
                        f"Native flavors cannot be confirmed: artifacts/coverage.json must be a JSON object "
                        f"(got {type(cov_report).__name__})"
                    )
                elif parse_ok:
                    cov_binding_problems = []
                    if began and cov_mtime < began:
                        cov_binding_problems.append("artifacts/coverage.json is older than this run")
                    if cov_report.get("configuration") != configuration:
                        cov_binding_problems.append(
                            f"artifacts/coverage.json configuration {cov_report.get('configuration')!r} "
                            f"!= expected {configuration!r}"
                        )
                    if cov_report.get("suites") != expected:
                        cov_binding_problems.append("artifacts/coverage.json lists other suites than this run")
                    if run_id is not None and cov_report.get("run_id") != run_id:
                        cov_binding_problems.append(
                            f"artifacts/coverage.json run_id {cov_report.get('run_id')!r} != expected {run_id!r}"
                        )
                    for bp in cov_binding_problems:
                        if bp not in problems:
                            problems.append(bp)
                    recorded_flavors = cov_report.get("native_flavors")
                    if recorded_flavors is None:
                        problems.append("artifacts/coverage.json is missing required 'native_flavors' map")
                    else:
                        observed_flavors = recorded_flavors
                        problems.extend(native_flavor.verify_suite_flavors(
                            recorded_flavors, expected_flavors, expected, expected_modes=expected_modes
                        ))
        else:
            for suite in expected:
                trx_rel = trx_summary.get(suite, {}).get("file")
                trx_p = (root / trx_rel) if trx_rel else None
                observed_flavors[suite] = native_flavor.inspect_suite(
                    root, suite, configuration=configuration, trx_path=trx_p,
                    symbol_reader=symbol_reader, expected_mode=(expected_modes or {}).get(suite),
                )
            problems.extend(native_flavor.verify_suite_flavors(
                observed_flavors, expected_flavors, expected, expected_modes=expected_modes
            ))

    return {
        "configuration": configuration, "run_id": run_id,
        "expected_suites": expected, "on_disk_suites": sorted(on_disk),
        "trx": trx_summary, "coverage": cov_summary,
        "native_flavors": observed_flavors,
        "problems": problems, "ok": not problems,
    }


def build_snapshot(root, timings=None):
    """Assemble the complete DX2 1.0 repository inventory snapshot."""
    root = Path(root).resolve()
    manifest = planner.load_manifest(root)
    g = graph.build(graph.work_tree(root), manifest)
    source_tests = discover_source_test_index(root)
    hidden = audit_hidden_builds_and_fixtures(root, g)
    forbidden = detect_forbidden_edges(root, g, hidden)
    samples = inventory_samples(root, g)
    areas = inventory_areas(manifest, g, hidden, samples, forbidden)
    traces = capture_build_traces(root, manifest, g)
    projects = [classify_project(node, manifest) for node in sorted(g.nodes)]
    revision = changes.one(root, "rev-parse", "HEAD")
    problems = [f"Unresolved graph edge: {item['source']} {item['detail']}" for item in g.unresolved]
    problems += [legacy_edges.describe(edge) for edge in areas["new_forbidden_edges"]]
    problems += suite_budgets.check(root, manifest, g, boundaries.reached_modules(manifest, g), legacy_edges.load(root))

    return {
        "schema_version": SCHEMA_VERSION,
        "generated_utc": datetime.now(timezone.utc).isoformat(),
        "revision": revision,
        "platform": platform.platform(),
        "solution": manifest["solution"],
        "expected_test_suites": coverage.test_projects(root / manifest["solution"]),
        "on_disk_test_suites": sorted(coverage.on_disk_test_projects(root)),
        "graph_unresolved": g.unresolved,
        "dependency_problems": problems,
        "areas": areas,
        "projects": projects,
        "samples": samples,
        "hidden_builds_and_fixtures": hidden,
        "forbidden_edges": forbidden,
        "build_traces": traces,
        "source_tests_summary": {
            "csharp_methods": len(source_tests["csharp"]),
            "csharp_theories": sum(1 for t in source_tests["csharp"] if t["kind"] == "theory"),
            "csharp_static_inline_rows": sum(t["static_inline_rows"] for t in source_tests["csharp"]),
            "rust_tests": len(source_tests["rust"]),
        },
        "source_tests": source_tests,
        "timings": timings or {},
    }


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    sub = parser.add_subparsers(dest="command", required=True)

    snap = sub.add_parser("snapshot", help="Generate the DX2 1.0 repository inventory snapshot JSON")
    snap.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    snap.add_argument("--out", type=Path, required=True)

    chk = sub.add_parser("check-reports", help="Verify TRX and coverage report completeness (B2)")
    chk.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    chk.add_argument("--solution", default="RaviaUi.slnx")
    chk.add_argument("--since", type=float, required=True, help="start of the run, in seconds since 1970")
    chk.add_argument("--configuration", default="Debug")
    chk.add_argument("--run-id", default=None)
    chk.add_argument("--no-trx", action="store_true")
    chk.add_argument("--no-coverage", action="store_true")

    rec = sub.add_parser("reconcile", help="Reconcile before/after case multisets and/or coverage line sets")
    rec.add_argument("--before", type=Path, required=True)
    rec.add_argument("--after", type=Path, required=True)
    rec.add_argument("--mapping", type=Path,
                     help="JSON with any of: cases, paths, lines ([{from, to}]), retired_lines ([{lines, reason}])")

    args = parser.parse_args(argv)
    if args.command == "snapshot":
        try:
            data = build_snapshot(args.root)
        except (planner.ManifestError, changes.GitError, OSError, ValueError) as exc:
            print(f"inventory: ERROR: {exc}", file=sys.stderr)
            return 2
        args.out.parent.mkdir(parents=True, exist_ok=True)
        args.out.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
        print(f"Wrote inventory snapshot to {args.out}: "
              f"{data['areas']['module_count']} modules, {len(data['projects'])} graph nodes, "
              f"{data['source_tests_summary']['csharp_methods']} C# test methods, "
              f"{data['source_tests_summary']['rust_tests']} Rust tests, "
              f"{len(data['forbidden_edges'])} forbidden edges.")
        for problem in data["dependency_problems"]:
            print(f"  - {problem}")
        return 1 if data["dependency_problems"] else 0

    if args.command == "check-reports":
        report = check_reports(
            args.root, args.solution, began=args.since, configuration=args.configuration,
            run_id=args.run_id, require_trx=not args.no_trx, require_coverage=not args.no_coverage,
        )
        print(json.dumps(report, indent=2))
        return 0 if report["ok"] else 1

    if args.command == "reconcile":
        before = json.loads(args.before.read_text(encoding="utf-8"))
        after = json.loads(args.after.read_text(encoding="utf-8"))
        mapping = json.loads(args.mapping.read_text(encoding="utf-8")) if args.mapping else {}
        problems = []
        checked = 0
        if ("cases" in before) != ("cases" in after):
            problems.append("Asymmetric 'cases' section: both before and after must include 'cases'")
        elif "cases" in before and "cases" in after:
            checked += 1
            problems.extend(reconcile_case_multisets(before["cases"], after["cases"], mapping.get("cases")))
        if ("covered_lines" in before) != ("covered_lines" in after):
            problems.append("Asymmetric 'covered_lines' section: both before and after must include 'covered_lines'")
        elif "covered_lines" in before and "covered_lines" in after:
            checked += 1
            cov_diff = reconcile_coverage_sets(before["covered_lines"], after["covered_lines"], mapping.get("paths"),
                                               mapping.get("lines", ()), mapping.get("retired_lines", ()))
            problems.extend(cov_diff["problems"])
            for name in ("added", "moved", "retired"):
                for assembly, lines in cov_diff[name].items():
                    print(f"{name}: {assembly} {len(lines)} covered lines (first: {lines[0]})")
        if checked == 0 and not problems:
            problems.append("Nothing to reconcile: neither 'cases' nor 'covered_lines' was present in both files")
        if problems:
            print("\n".join(f"error: {p}" for p in problems), file=sys.stderr)
            return 1
        print("Reconciliation passed.")
        return 0
    return 2


if __name__ == "__main__":
    sys.exit(main())
