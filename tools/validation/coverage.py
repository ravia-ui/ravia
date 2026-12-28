"""Merge the C# coverage reports of all test projects and enforce the line coverage gate.

A line counts as covered when any suite ran it. A test project of the solution without exactly one report
fails the gate, because the merged percentage alone cannot show that a suite is missing.
"""

import argparse
import json
import os
from pathlib import Path
import sys
import xml.etree.ElementTree as ET


def test_projects(solution):
    """Names of the test projects in the solution. Fixture libraries do not end in .Tests."""
    paths = [Path(item.get("Path").replace("\\", "/")) for item in ET.parse(solution).iter("Project")]
    return sorted(path.stem for path in paths if path.parts[0] == "tests" and path.stem.endswith(".Tests"))


def find_reports(root, projects):
    """One report per expected project, and the problems that make the result worthless."""
    found = {}
    for path in sorted(root.glob("tests/*/TestResults/*/coverage.cobertura.xml")):
        found.setdefault(path.parents[2].name, []).append(path)
    problems = [f"No coverage report from {name}" for name in projects if name not in found]
    problems += [f"{len(paths)} coverage reports from {name}, expected one"
                 for name, paths in found.items() if len(paths) > 1]
    problems += [f"Coverage report from {name}, which is not a test project of the solution"
                 for name in found if name not in projects]
    return [path for paths in found.values() for path in paths], problems


def merge(paths):
    """Hits per (assembly, source file, line), the highest of all reports."""
    lines = {}
    for path in paths:
        root = ET.parse(path).getroot()
        source = root.findtext(".//sources/source") or ""
        for package in root.iter("package"):
            for item in package.iter("class"):
                file = os.path.normpath(os.path.join(source, item.get("filename", "")))
                for line in item.findall("./lines/line"):
                    key = package.get("name", ""), file, line.get("number")
                    lines[key] = max(lines.get(key, 0), int(line.get("hits")))
    return lines


def by_assembly(lines):
    totals = {}
    for (assembly, _, _), hits in lines.items():
        entry = totals.setdefault(assembly, {"covered": 0, "valid": 0})
        entry["valid"] += 1
        entry["covered"] += hits > 0
    return dict(sorted(totals.items()))


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("solution", type=Path)
    parser.add_argument("--minimum", type=float, required=True, help="percent of lines")
    parser.add_argument("--report", type=Path, help="write covered lines per assembly to this file")
    options = parser.parse_args(argv)

    projects = test_projects(options.solution)
    paths, problems = find_reports(options.solution.resolve().parent, projects)
    if not projects:
        problems.append(f"No test projects in {options.solution}")
    on_disk = {path.stem for path in options.solution.resolve().parent.glob("tests/*/*.Tests.csproj")}
    problems += [f"{name} is not in {options.solution}, so its tests never run" for name in sorted(on_disk - set(projects))]
    if problems:
        print("\n".join(f"error: {problem}" for problem in problems), file=sys.stderr)
        return 1

    lines = merge(paths)
    covered, valid = sum(hits > 0 for hits in lines.values()), len(lines)
    percent = 100 * covered / valid if valid else 0.0
    if options.report:
        options.report.parent.mkdir(parents=True, exist_ok=True)
        options.report.write_text(json.dumps(
            {"covered": covered, "valid": valid, "suites": projects, "assemblies": by_assembly(lines)}, indent=1) + "\n")
    print(f"C# Merged Line Coverage: {percent:.2f}% ({covered}/{valid} lines, min {options.minimum:g}%)")
    return 0 if percent >= options.minimum else 1


if __name__ == "__main__":
    sys.exit(main())
