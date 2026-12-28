"""Read what a check really executed. An exit code alone proves nothing about tests."""

from dataclasses import dataclass, field
from pathlib import Path
import re
import xml.etree.ElementTree as ET

CARGO = re.compile(r"^test result: \w+\. (\d+) passed; (\d+) failed; (\d+) ignored", re.M)
CARGO_CASE = re.compile(r"^test (\S+)(?: - .*)? \.\.\. (FAILED|ignored)", re.M)
NODE = re.compile(r"^(?:#|\u2139) (tests|fail|cancelled|skipped|todo) (\d+)$", re.M)
COLOR = re.compile(r"\x1b\[[0-9;]*m")
MESSAGE_LIMIT = 600


@dataclass
class Evidence:
    source: str                                    # trx, cargo, node or exit code
    executed: int = 0
    names: set = field(default_factory=set)        # fully qualified names that ran
    failed: dict = field(default_factory=dict)     # name -> message
    skipped: dict = field(default_factory=dict)    # name -> message
    assemblies: dict = field(default_factory=dict)  # test assembly, lower case -> executed tests
    problems: list = field(default_factory=list)

    def report(self):
        return {"source": self.source, "executed": self.executed, "failed": self.failed,
                "skipped": self.skipped}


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


def read_trx(folder, began=0):
    """All reports in a folder that only this check writes to."""
    evidence = Evidence("trx")
    paths = sorted(Path(folder).glob("*.trx"))
    if not paths:
        evidence.problems.append("No test report was written")
    for path in paths:
        try:
            if path.stat().st_mtime < began:
                evidence.problems.append(f"{path.name} is older than this run")
                continue
            add_trx(evidence, ET.parse(path).getroot(), path.name)
        except (OSError, ET.ParseError, AttributeError, KeyError, ValueError) as exc:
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
        cases[item.get("id")] = (f"{method.get('className')}.{method.get('name')}", assembly)
    ran = 0
    for item in root.iterfind("{*}Results/{*}UnitTestResult"):
        full, assembly = cases[item.get("testId")]
        text = (item.findtext(".//{*}Message") or item.findtext(".//{*}StdOut") or "").strip()[:MESSAGE_LIMIT]
        if item.get("outcome") == "NotExecuted":
            evidence.skipped[full] = text
            continue
        ran += 1
        evidence.names.add(full)
        evidence.assemblies[assembly] = evidence.assemblies.get(assembly, 0) + 1
        if item.get("outcome") != "Passed":
            evidence.failed[item.get("testName") or full] = text or str(item.get("outcome"))
    counted = int(root.find("{*}ResultSummary/{*}Counters").get("executed"))
    if counted != ran:
        evidence.problems.append(f"{name}: counts {counted} executed tests but lists {ran}")
    if outcome == "Failed" and not evidence.failed:
        evidence.problems.append(f"{name}: the test run failed outside its test cases")
    evidence.executed += ran


def read_log(source, text):
    """Cargo and Node print their counts instead of writing a report."""
    evidence = Evidence(source)
    text = COLOR.sub("", text)
    if source == "cargo":
        rows = CARGO.findall(text)
        evidence.executed = sum(int(passed) + int(failed) for passed, failed, _ in rows)
        for name, state in CARGO_CASE.findall(text):
            (evidence.failed if state == "FAILED" else evidence.skipped)[name] = state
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
