"""Merge the C# coverage reports of all test projects and enforce the line coverage gate.

A line counts as covered when any suite ran it. A test project of the solution without exactly one fresh,
canonical, non-empty report fails the gate, because the merged percentage alone cannot show that a suite
is missing, stale, duplicated, zero-hit, or double-counted from a TRX attachment mirror.
"""

import argparse
import json
import os
from pathlib import Path
import sys
import xml.etree.ElementTree as ET

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import native_flavor
from results import is_attachment_mirror

DEFAULT_OPAQUE = (
    "tests/Ravia.M9c.ExternalFixtures",
    "tests/Ravia.M16.CleanFeed",
    "tests/SurfaceTimeoutVerification",
)
SKIP_DIRS = {"bin", "obj", "TestResults", ".git"}


def test_projects(solution):
    """Names of the test projects in the solution. Fixture libraries do not end in .Tests."""
    root = Path(solution).resolve().parent
    found = set()
    for item in ET.parse(solution).iter("Project"):
        rel = Path(item.get("Path").replace("\\", "/"))
        if rel.parts[:1] != ("tests",):
            continue
        if rel.stem.endswith(".Tests"):
            found.add(rel.stem)
            continue
        csproj = root / rel
        if csproj.is_file() and is_test_csproj(csproj):
            found.add(rel.stem)
    return sorted(found)


def is_test_csproj(path):
    try:
        tree = ET.parse(path)
    except (OSError, ET.ParseError):
        return False
    return any((elem.text or "").strip().lower() == "true" for elem in tree.iter("IsTestProject"))


def on_disk_test_projects(root, opaque=DEFAULT_OPAQUE):
    """All non-opaque test projects under tests/, whether named *.Tests.csproj or marked IsTestProject."""
    root = Path(root).resolve()
    tests_dir = root / "tests"
    if not tests_dir.is_dir():
        return set()
    opaque_prefixes = tuple(prefix.rstrip("/") + "/" for prefix in opaque)
    found = set()
    for dirpath, dirnames, filenames in os.walk(tests_dir):
        dirnames[:] = sorted(name for name in dirnames if name not in SKIP_DIRS)
        rel_dir = Path(dirpath).relative_to(root).as_posix() + "/"
        if rel_dir.startswith(opaque_prefixes):
            dirnames[:] = []
            continue
        for filename in sorted(filenames):
            if not filename.endswith(".csproj"):
                continue
            csproj = Path(dirpath) / filename
            if filename.endswith(".Tests.csproj") or is_test_csproj(csproj):
                found.add(csproj.stem)
    return found


def suite_name_for_report(root, path):
    """Suite directory name directly under tests/ for a coverage report."""
    rel = Path(path).resolve().relative_to(Path(root).resolve())
    return rel.parts[1] if len(rel.parts) >= 4 and rel.parts[0] == "tests" else path.parents[2].name


def validate_report_paths(paths):
    """Reject attachment mirrors and duplicate paths explicitly (used by inventory/scheduler checks)."""
    problems = []
    seen = set()
    for path in paths:
        resolved = Path(path).resolve()
        if is_attachment_mirror(resolved):
            problems.append(f"Attachment mirror cannot be counted as a canonical coverage report: {path}")
        if resolved in seen:
            problems.append(f"Duplicate coverage report path: {path}")
        seen.add(resolved)
    return problems


def find_reports(root, projects, began=0):
    """One fresh canonical report per expected project, and the problems that make the result worthless."""
    root = Path(root).resolve()
    found = {}
    problems = []
    for path in sorted(root.glob("tests/*/TestResults/**/coverage.cobertura.xml")):
        if is_attachment_mirror(path):
            continue
        name = suite_name_for_report(root, path)
        if began and path.stat().st_mtime < began:
            problems.append(f"Stale coverage report from {name}: {path.relative_to(root)} is older than this run")
            continue
        found.setdefault(name, []).append(path)
    problems += [f"No coverage report from {name}" for name in projects if name not in found]
    problems += [f"{len(paths)} coverage reports from {name}, expected one"
                 for name, paths in sorted(found.items()) if len(paths) > 1]
    problems += [f"Coverage report from {name}, which is not a test project of the solution"
                 for name in sorted(found) if name not in projects]
    return [path for paths in found.values() for path in paths], problems


def normalize_source_path(sources, filename, repo_root=None):
    """Normalize a Cobertura (sources, filename) pair to POSIX slashes, stripping repo_root when given."""
    if isinstance(sources, str):
        sources = [sources]
    candidates = [s for s in (sources or [""]) if s] or [""]
    filename = (filename or "").replace("\\", "/")
    root_resolved = Path(repo_root).resolve() if repo_root is not None else None
    root_prefix = root_resolved.as_posix().rstrip("/") + "/" if root_resolved is not None else None

    fallback = None
    for source in candidates:
        src_clean = source.replace("\\", "/")
        joined = os.path.normpath(os.path.join(src_clean, filename))
        posix = joined.replace("\\", "/")
        if fallback is None:
            fallback = posix
        if root_prefix is not None:
            if posix.startswith(root_prefix):
                return posix[len(root_prefix):]
            try:
                return Path(joined).resolve().relative_to(root_resolved).as_posix()
            except ValueError:
                pass
    return fallback or filename


def read_report_lines(path, repo_root=None):
    """Return {(assembly, normalized_file, line_number): hits} for one Cobertura XML file."""
    lines = {}
    root = ET.parse(path).getroot()
    sources = [elem.text for elem in root.findall(".//sources/source") if elem.text]
    for package in root.iter("package"):
        assembly = package.get("name", "")
        for item in package.iter("class"):
            file = normalize_source_path(sources, item.get("filename", ""), repo_root)
            for line in item.findall("./lines/line"):
                raw_num = line.get("number")
                if raw_num is None or not raw_num.strip():
                    raise ValueError(f"Missing line number attribute in {path}")
                num = str(int(raw_num))
                hits = int(line.get("hits"))
                key = assembly, file, num
                lines[key] = max(lines.get(key, 0), hits)
    return lines


def merge(paths, repo_root=None):
    """Hits per (assembly, source file, line), the highest of all reports."""
    lines = {}
    for path in paths:
        for key, hits in read_report_lines(path, repo_root).items():
            lines[key] = max(lines.get(key, 0), hits)
    return lines


def validate_reports_nonempty(paths, repo_root=None):
    """Parse each report individually so an empty, zero-hit, or corrupt suite report cannot hide."""
    merged = {}
    problems = []
    for path in paths:
        try:
            part = read_report_lines(path, repo_root)
        except (OSError, ET.ParseError, ValueError, TypeError) as exc:
            problems.append(f"Coverage report {path} cannot be read: {exc!r}")
            continue
        if not part:
            problems.append(f"Empty coverage report (0 measured lines): {path}")
            continue
        if not any(hits > 0 for hits in part.values()):
            problems.append(f"Zero covered lines in coverage report (no lines executed): {path}")
            continue
        for key, hits in part.items():
            merged[key] = max(merged.get(key, 0), hits)
    return merged, problems


def by_assembly(lines):
    totals = {}
    for (assembly, _, _), hits in lines.items():
        entry = totals.setdefault(assembly, {"covered": 0, "valid": 0})
        entry["valid"] += 1
        entry["covered"] += hits > 0
    return dict(sorted(totals.items()))


def covered_line_sets(lines):
    """Canonical covered line identities per product assembly: {assembly: ['path:line', ...]}."""
    grouped = {}
    for (assembly, file, number), hits in lines.items():
        if hits > 0:
            grouped.setdefault(assembly, set()).add(f"{file}:{number}")
    return {assembly: sorted(entries) for assembly, entries in sorted(grouped.items())}


def valid_line_sets(lines):
    """All measurable line identities per product assembly: {assembly: ['path:line', ...]}."""
    grouped = {}
    for (assembly, file, number) in lines:
        grouped.setdefault(assembly, set()).add(f"{file}:{number}")
    return {assembly: sorted(entries) for assembly, entries in sorted(grouped.items())}


def collect_suite_flavors(repo_root, projects, manifest, configuration="Debug", symbol_reader=None):
    """Inspect and validate observed native flavors and modes for all suites against `manifest`."""
    expected = native_flavor.expected_suite_flavors(manifest)
    expected_modes = native_flavor.expected_suite_modes(manifest)
    observed = {}
    for suite in projects:
        observed[suite] = native_flavor.inspect_suite(
            repo_root, suite, configuration=configuration, symbol_reader=symbol_reader,
            expected_mode=expected_modes.get(suite),
        )
    problems = native_flavor.verify_suite_flavors(observed, expected, projects, expected_modes=expected_modes)
    return observed, problems


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("solution", type=Path)
    parser.add_argument("--minimum", type=float, required=True, help="percent of lines")
    parser.add_argument("--report", type=Path, help="write covered lines per assembly to this file")
    parser.add_argument("--lines-report", type=Path,
                        help="write normalized covered line sets per product assembly to this file")
    parser.add_argument("--since", type=float, default=0.0,
                        help="reject coverage reports with mtime older than this epoch timestamp")
    parser.add_argument("--configuration", help="build configuration key (e.g. Debug)")
    parser.add_argument("--run-id", help="run identifier key for reconciliation")
    parser.add_argument("--manifest", type=Path,
                        help="modules.json path for per-suite native flavor inspection and verification")
    options = parser.parse_args(argv)

    repo_root = options.solution.resolve().parent
    projects = test_projects(options.solution)
    paths, problems = find_reports(repo_root, projects, began=options.since)
    if not projects:
        problems.append(f"No test projects in {options.solution}")
    on_disk = on_disk_test_projects(repo_root)
    problems += [f"{name} is not in {options.solution}, so its tests never run"
                 for name in sorted(on_disk - set(projects))]
    lines, parse_problems = validate_reports_nonempty(paths, repo_root=repo_root) if not problems else ({}, [])
    problems.extend(parse_problems)
    observed_flavors = None
    if options.manifest is not None and not problems:
        manifest_path = options.manifest if options.manifest.is_absolute() else (repo_root / options.manifest)
        try:
            manifest_data = json.loads(manifest_path.read_text(encoding="utf-8"))
        except (OSError, ValueError) as exc:
            problems.append(f"Cannot read manifest {manifest_path}: {exc!r}")
        else:
            if isinstance(manifest_data.get("checks"), list):
                manifest_data = {**manifest_data, "checks": {c["id"]: c for c in manifest_data["checks"]}}
            observed_flavors, flavor_problems = collect_suite_flavors(
                repo_root, projects, manifest_data, configuration=options.configuration or "Debug"
            )
            problems.extend(flavor_problems)
    if problems:
        print("\n".join(f"error: {problem}" for problem in problems), file=sys.stderr)
        return 1

    covered, valid = sum(hits > 0 for hits in lines.values()), len(lines)
    percent = 100 * covered / valid if valid else 0.0
    if options.report:
        options.report.parent.mkdir(parents=True, exist_ok=True)
        payload = {"covered": covered, "valid": valid, "suites": projects, "assemblies": by_assembly(lines)}
        if options.configuration:
            payload["configuration"] = options.configuration
        if options.run_id:
            payload["run_id"] = options.run_id
        if observed_flavors is not None:
            payload["native_flavors"] = observed_flavors
        options.report.write_text(json.dumps(payload, indent=1) + "\n", encoding="utf-8")
    if options.lines_report:
        options.lines_report.parent.mkdir(parents=True, exist_ok=True)
        payload = {
            "configuration": options.configuration or "Debug",
            "run_id": options.run_id,
            "suites": projects,
            "covered": covered,
            "valid": valid,
            "covered_lines": covered_line_sets(lines),
        }
        if observed_flavors is not None:
            payload["native_flavors"] = observed_flavors
        options.lines_report.write_text(json.dumps(payload, indent=1) + "\n", encoding="utf-8")
    print(f"C# Merged Line Coverage: {percent:.2f}% ({covered}/{valid} lines, min {options.minimum:g}%)")
    return 0 if percent >= options.minimum else 1


if __name__ == "__main__":
    sys.exit(main())
