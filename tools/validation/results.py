"""Read what a check really executed. An exit code alone proves nothing about tests."""

from dataclasses import dataclass, field
from pathlib import Path
import re
import xml.etree.ElementTree as ET

CARGO = re.compile(r"^test result: \w+\. (\d+) passed; (\d+) failed; (\d+) ignored", re.M)
CARGO_ALL = re.compile(r"^test (\S+)(?: - .*)? \.\.\. (ok|FAILED|ignored)", re.M)
NODE = re.compile(r"^(?:#|\u2139) (tests|fail|cancelled|skipped|todo) (\d+)$", re.M)
COLOR = re.compile(r"\x1b\[[0-9;]*m")
DURATION = re.compile(r"^(?:(\d+)\.)?(\d{2}):(\d{2}):(\d{2})(?:\.(\d+))?$")
MESSAGE_LIMIT = 600


@dataclass
class Evidence:
    source: str                                    # trx, cargo, node or exit code
    executed: int = 0
    names: set = field(default_factory=set)        # fully qualified method names that ran
    cases: dict = field(default_factory=dict)      # exact case / theory row identity -> execution count
    methods: dict = field(default_factory=dict)    # fully qualified method name -> execution count
    durations: dict = field(default_factory=dict)  # exact case identity -> list of seconds
    failed: dict = field(default_factory=dict)     # name -> message
    skipped: dict = field(default_factory=dict)    # name -> message
    assemblies: dict = field(default_factory=dict)  # test assembly, lower case -> executed tests
    reports: list = field(default_factory=list)    # parsed report metadata
    configuration: str | None = None
    run_id: str | None = None
    problems: list = field(default_factory=list)

    def report(self):
        data = {"source": self.source, "executed": self.executed, "failed": self.failed,
                "skipped": self.skipped}
        if self.configuration:
            data["configuration"] = self.configuration
        if self.run_id:
            data["run_id"] = self.run_id
        return data


def parse_duration(text):
    """Parse TRX duration strings (HH:MM:SS.fffffff or D.HH:MM:SS.fffffff) into seconds."""
    if not text:
        return 0.0
    match = DURATION.match(text.strip())
    if not match:
        return 0.0
    days, hours, minutes, seconds, frac = match.groups()
    total = (int(days or 0) * 86400) + (int(hours) * 3600) + (int(minutes) * 60) + int(seconds)
    if frac:
        total += float("0." + frac)
    return round(total, 6)


def is_attachment_mirror(path):
    """True when a path lies inside a VSTest TRX attachment mirror (.../In/<host>/...).

    Works for both default TestResults/ layouts and private --results-directory roots.
    """
    parts = Path(path).parts
    # VSTest writes mirrors under <results_dir>/<deploy_dir>/In/<machine>/.../<file>
    # or <results_dir>/In/<machine>/<file>. Require an 'In' directory segment with at least
    # one subdirectory below it (machine/guid) before the filename, or 'In' under TestResults.
    for index, part in enumerate(parts[:-1]):
        if part == "In":
            if "TestResults" in parts[:index] or len(parts) - 1 - index >= 2:
                return True
    return False


def suites(root):
    """Counts and slowest cases of every report below tests/. Used by the baseline measurements."""
    reports = []
    for path in sorted(root.glob("tests/*/TestResults/*.trx")):
        tree = ET.parse(path)
        times = tree.find("{*}Times")
        slow = sorted(((r.get("duration", ""), r.get("testName", ""))
                       for r in tree.findall(".//{*}UnitTestResult")), reverse=True)
        reports.append({"project": path.parents[1].name,
                        "counts": tree.find(".//{*}Counters").attrib,
                        "times": times.attrib if times is not None else {},
                        "slowest": slow[:5]})
    return reports


def kind(command):
    """Which evidence a command leaves behind."""
    words = [word for word in command if "=" not in word]
    if words[:1] == ["make"] and set(words) & {"test-lane", "test-portable", "test-web-sln"} \
            or words[:2] == ["dotnet", "test"]:
        return "trx"
    if "llvm-cov" in words:
        return "cargo"
    if words[:1] == ["npm"] and words[-1:] == ["test"]:
        return "node"
    return "exit code"


def read_trx(folder, began=0, configuration=None, run_id=None):
    """All reports in a folder that only this check writes to."""
    evidence = Evidence("trx", configuration=configuration, run_id=run_id)
    paths = sorted(Path(folder).glob("*.trx"))
    if not paths:
        evidence.problems.append("No test report was written")
    seen_assemblies = {}
    for path in paths:
        try:
            if path.stat().st_mtime < began:
                evidence.problems.append(f"{path.name} is older than this run")
                continue
            file_assemblies = add_trx(evidence, ET.parse(path).getroot(), path.name)
            for assembly in sorted(file_assemblies):
                if assembly in seen_assemblies:
                    evidence.problems.append(
                        f"Duplicate test report for {assembly}: {seen_assemblies[assembly]} and {path.name}")
                else:
                    seen_assemblies[assembly] = path.name
            evidence.reports.append({"file": path.name, "assemblies": dict(sorted(file_assemblies.items())),
                                     "configuration": configuration, "run_id": run_id})
        except (OSError, ET.ParseError, AttributeError, KeyError, ValueError, TypeError) as exc:
            evidence.problems.append(f"{path.name} cannot be read: {exc!r}")
    return evidence


def add_trx(evidence, root, name):
    outcome = root.find("{*}ResultSummary").get("outcome")
    if outcome not in ("Completed", "Failed"):
        evidence.problems.append(f"{name}: the test run ended as {outcome}")
    cases = {}
    for item in root.iterfind("{*}TestDefinitions/{*}UnitTest"):
        method = item.find("{*}TestMethod")
        assembly = Path(item.get("storage", "").replace("\\", "/")).stem.lower()
        cases[item.get("id")] = (f"{method.get('className')}.{method.get('name')}", assembly,
                                 item.get("name") or "")
    ran = 0
    file_skipped = 0
    file_failed = 0
    file_assemblies = {}
    seen_executions = set()
    for item in root.iterfind("{*}Results/{*}UnitTestResult"):
        full, assembly, def_name = cases[item.get("testId")]
        exec_id = item.get("executionId")
        if exec_id:
            if exec_id in seen_executions:
                evidence.problems.append(f"{name}: duplicate executionId {exec_id}")
            seen_executions.add(exec_id)
        case_name = item.get("testName") or def_name or full
        text = (item.findtext(".//{*}Message") or item.findtext(".//{*}StdOut") or "").strip()[:MESSAGE_LIMIT]
        if item.get("outcome") == "NotExecuted":
            file_skipped += 1
            evidence.skipped[case_name if case_name != full and "(" in case_name else full] = text
            continue
        ran += 1
        evidence.names.add(full)
        evidence.cases[case_name] = evidence.cases.get(case_name, 0) + 1
        evidence.methods[full] = evidence.methods.get(full, 0) + 1
        evidence.durations.setdefault(case_name, []).append(parse_duration(item.get("duration")))
        evidence.assemblies[assembly] = evidence.assemblies.get(assembly, 0) + 1
        file_assemblies[assembly] = file_assemblies.get(assembly, 0) + 1
        if item.get("outcome") != "Passed":
            file_failed += 1
            evidence.failed[case_name] = text or str(item.get("outcome"))
    counted = int(root.find("{*}ResultSummary/{*}Counters").get("executed"))
    if counted != ran:
        evidence.problems.append(f"{name}: counts {counted} executed tests but lists {ran}")
    if ran == 0 and file_skipped == 0:
        evidence.problems.append(f"{name}: no test was executed in this report")
    if outcome == "Failed" and not file_failed:
        evidence.problems.append(f"{name}: the test run failed outside its test cases")
    evidence.executed += ran
    return file_assemblies


def parse_trx_cases(path, project=None, configuration="Debug"):
    """Structured multiset of test cases and theory rows from one TRX file."""
    root = ET.parse(path).getroot()
    defs = {}
    for item in root.iterfind("{*}TestDefinitions/{*}UnitTest"):
        method = item.find("{*}TestMethod")
        class_full = method.get("className") or ""
        namespace, _, class_name = class_full.rpartition(".")
        assembly = Path(item.get("storage", "").replace("\\", "/")).stem
        defs[item.get("id")] = (assembly, namespace, class_name, class_full, method.get("name") or "",
                                item.get("name") or "")
    records = []
    for item in root.iterfind("{*}Results/{*}UnitTestResult"):
        assembly, namespace, class_name, class_full, method_name, def_name = defs[item.get("testId")]
        full = f"{class_full}.{method_name}" if class_full else method_name
        case_identity = item.get("testName") or def_name or full
        records.append({
            "project": project or assembly,
            "assembly": assembly,
            "namespace": namespace,
            "class_name": class_name,
            "class_full": class_full,
            "method_name": method_name,
            "case_identity": case_identity,
            "outcome": item.get("outcome") or "",
            "duration_seconds": parse_duration(item.get("duration")),
            "configuration": configuration,
        })
    return records


def read_log(source, text):
    """Cargo and Node print their counts instead of writing a report."""
    evidence = Evidence(source)
    text = COLOR.sub("", text)
    if source == "cargo":
        rows = CARGO.findall(text)
        evidence.executed = sum(int(passed) + int(failed) for passed, failed, _ in rows)
        for name, state in CARGO_ALL.findall(text):
            if state == "ignored":
                evidence.skipped[name] = state
            else:
                evidence.names.add(name)
                evidence.cases[name] = evidence.cases.get(name, 0) + 1
                evidence.methods[name] = evidence.methods.get(name, 0) + 1
                if state == "FAILED":
                    evidence.failed[name] = state
        for label, column, found in (("failed", 1, evidence.failed), ("skipped", 2, evidence.skipped)):
            if any(int(row[column]) for row in rows) and not found:
                found[f"Unnamed {label} Rust test"] = ""
    elif source == "node":
        rows = NODE.findall(text)
        counts = {}
        for name, count in rows:
            counts[name] = counts.get(name, 0) + int(count)
        skipped = counts.get("skipped", 0) + counts.get("todo", 0)
        evidence.executed = counts.get("tests", 0) - skipped - counts.get("cancelled", 0)
        for label in ("fail", "cancelled"):
            if counts.get(label):
                evidence.failed[f"{counts[label]} Node tests ({label})"] = ""
        if skipped:
            evidence.skipped[f"{skipped} Node tests"] = ""
    return evidence


def judge(evidence, projects=(), terms=None, allowed=None):
    """Why this evidence is not a pass. Empty means it is one."""
    if evidence.source == "exit code":
        return []
    allowed = allowed or {}
    problems = list(evidence.problems)
    problems += [f"Failed: {name}" for name in sorted(evidence.failed)]
    problems += [f"Skipped without a listed reason: {name}" for name in sorted(evidence.skipped)
                 if name not in allowed]
    if not evidence.executed:
        problems.append("No test was executed")
        return problems
    for project in projects:
        assembly = Path(project).stem
        if evidence.source == "trx" and not evidence.assemblies.get(assembly.lower()):
            problems.append(f"No test of {assembly} was executed")
    names = [name.casefold() for name in evidence.names]
    parts = {part for name in names for part in re.split(r"[.+]", name)}
    for term in terms.split("|") if terms else ():
        key, _, value = term.partition("~")
        if key != "FullyQualifiedName" or not value:
            problems.append(f"Filter term {term} cannot be checked against the report")
        elif value.casefold() not in parts and not ("." in value and any(value.casefold() in n for n in names)):
            # A name without a dot is a class. CameraTests must not count because OrthographicCameraTests ran.
            problems.append(f"Filter term {term} matched no executed test")
    return problems
