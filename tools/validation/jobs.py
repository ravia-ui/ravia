"""The jobs of a validation run: what each one needs, writes and must prove. Starts nothing."""

from collections import Counter
from dataclasses import dataclass
import os
from pathlib import Path
import posixpath
import re
import unicodedata

import coverage
import graph
import results

KINDS = ("build", "fixture", "test", "report")
FLAVORS = ("ordinary", "instrumented", "published")
HOST_MODES = ("shared", "exclusive")


@dataclass(frozen=True)
class Configuration:
    """Two builds with the same values here give the same output, so a run needs only one."""
    project: str
    configuration: str = "Debug"
    framework: str | None = None
    rid: str | None = None
    features: tuple = ()
    native_mode: str | None = None
    properties: tuple = ()
    flavor: str = "ordinary"
    toolchain: str | None = None


@dataclass(frozen=True)
class Evidence:
    """What must exist before the job counts as passed. Tests need exact cases, not an exit code.

    cases: (suite, fully qualified method, row identity) -> how often it must run.
    """
    source: str = "exit code"
    suite: str | None = None
    cases: tuple = ()
    allowed_skips: tuple = ()
    discover: bool = False
    coverage: bool = False

    @staticmethod
    def of_cases(suite, cases, allowed_skips=(), *, coverage=False):
        return Evidence("trx", suite, tuple(sorted(Counter(cases).items())), tuple(allowed_skips),
                        discover=False, coverage=coverage)

    @staticmethod
    def discovered(suite, allowed_skips=(), *, coverage=False):
        """Live suite evidence when cases are captured from the fresh TRX report and reconciled across runs."""
        return Evidence("trx", suite, (), tuple(allowed_skips), discover=True, coverage=coverage)

    def counter(self):
        return Counter(dict(self.cases))


@dataclass(frozen=True)
class Resources:
    cores: int = 1
    memory_mb: int = 256
    nested_workers: int = 0     # processes that a build inside this job may add
    writes: tuple = ()          # paths written besides the outputs
    shared_writers: tuple = ()  # outputs or writes that other jobs also write, one job at a time
    devices: tuple = ()         # reserved on the whole machine, for example "display" or "android"
    host: str = "shared"        # "exclusive" for timed work, which must run alone on the machine


@dataclass(frozen=True)
class Job:
    id: str
    kind: str
    command: tuple
    inputs: tuple               # paths or globs. A folder means everything below it
    configuration: Configuration
    evidence: Evidence
    timeout: float
    cleanup_owner: str
    depends: tuple = ()
    outputs: tuple = ()
    resources: Resources | None = None  # None is unknown, and then the job runs alone
    job_class: str | None = None        # overlap is enabled per class, once it is proved
    estimate: float = 1.0
    cwd: str = "."

    @property
    def written(self):
        return (*self.outputs, *(self.resources.writes if self.resources else ()))


@dataclass(frozen=True)
class Limits:
    workers: int = 1
    cores: int = 1
    memory_mb: int = 1024
    nested_workers: int = 0


# Paths


def fixed_part(path):
    """The folder that a glob certainly stays in. A plain path is returned as it is, the checkout as ""."""
    if not re.search(r"[*?\[]", path):
        return "" if path == "." else path.rstrip("/")
    return re.split(r"[*?\[]", path, maxsplit=1)[0].rpartition("/")[0]


def folded(path):
    """macOS finds the same file under names that differ in case or in how an accent is stored."""
    return unicodedata.normalize("NFC", unicodedata.normalize("NFC", path).casefold())


def below(folder, path):
    return not folder or path == folder or path.startswith(folder.rstrip("/") + "/")


def misnamed(path):
    """Why this path cannot be compared with others, or None. One place must have one name."""
    if not path or "\\" in path or not path.isprintable():
        return f"names {path!r}, which is not a path"
    better = posixpath.normpath(path)
    if path.startswith("/") or better.split("/")[0] == "..":
        return f"names {path}, which is outside the checkout"
    return None if path == better else f"names {path!r}, write {better!r}"


class Places:
    """Compares paths by their text and, with a checkout at hand, by the place that links lead to."""

    def __init__(self, root=None):
        self.root, self.known = root, {}

    def of(self, path):
        if path not in self.known:
            text = fixed_part(path)
            real = text if self.root is None else os.path.realpath(Path(self.root) / text)
            self.known[path] = folded(text), folded(real)
        return self.known[path]

    def overlap(self, first, second):
        """Whether one path is, or may hold, the other. Globs count as their whole folder."""
        return any(below(one, two) or below(two, one) for one, two in zip(self.of(first), self.of(second)))


def overlap(first, second):
    return Places().overlap(first, second)


def covers(path, name):
    """Whether a declared path means this file, exactly: a glob covers only what it matches, and what is below."""
    path, name = folded(path), folded(name)
    if not re.search(r"[*?\[]", path):
        return below(fixed_part(path), name)
    return any(graph.matches(path, each) for each in (name, *graph.parents(name)))


def files_of(root, path, skip=()):
    """Existing files that this path or glob means, without those that a skipped path covers."""
    top = Path(root) / fixed_part(path)
    if top.is_file():
        found = [fixed_part(path)]
    else:
        found = [Path(folder, name).relative_to(root).as_posix()
                 for folder, _, names in os.walk(top) for name in names]
        if re.search(r"[*?\[]", path):
            found = [name for name in found if covers(path, name)]
    return sorted(name for name in found if not any(covers(each, name) for each in skip))


def links_of(root, path, skip=()):
    """(link, whether it leads to a folder) for every link that this path or glob holds."""
    found = []
    root_path = Path(root)
    for folder, folders, names in os.walk(root_path / fixed_part(path)):
        for name in (*folders, *names):
            link = Path(folder, name)
            if link.is_symlink():
                text = link.relative_to(root_path).as_posix()
                if not any(covers(each, text) for each in skip):
                    found.append((text, link.is_dir()))
        if skip:
            folders[:] = [
                name for name in folders
                if not any(covers(each, Path(folder, name).relative_to(root_path).as_posix()) for each in skip)
            ]
    return sorted(found)


# Validation. Everything here is decided before the first process starts.


def cycle(jobs):
    """One cycle as a list of IDs, or None."""
    done, trail = set(), []

    def visit(name):
        if name in trail:
            return [*trail[trail.index(name):], name]
        if name in done or name not in jobs:
            return None
        trail.append(name)
        for need in jobs[name].depends:
            if found := visit(need):
                return found
        trail.pop()
        done.add(name)
        return None
    return next(filter(None, map(visit, sorted(jobs))), None)


def ancestors(jobs, name):
    found, queue = set(), list(jobs[name].depends)
    while queue:
        need = queue.pop()
        if need not in found and need in jobs:
            found.add(need)
            queue += jobs[need].depends
    return found


def shared(job, path, places):
    return any(places.overlap(path, each) for each in (job.resources.shared_writers if job.resources else ()))


def overwrites_input(out, inp, places):
    """Whether a job writing `out` overwrites its own declared input `inp` in place."""
    if not re.search(r"[*?\[]", out):
        return any(below(o, i) for o, i in zip(places.of(out), places.of(inp)))
    return folded(out) == folded(inp) or covers(out, inp)


def check_job(job, limits, owners, places):
    problems = []
    if not job.id or job.kind not in KINDS:
        problems.append("needs an ID and a known kind")
    if not job.command:
        problems.append("has no command")
    if not job.inputs and not job.depends:
        problems.append("declares neither inputs nor dependencies")
    if not isinstance(job.configuration, Configuration) or job.configuration.flavor not in FLAVORS:
        problems.append("needs a configuration with a known flavor")
    if not isinstance(job.evidence, Evidence) or job.evidence.source not in ("exit code", "trx"):
        problems.append("names no evidence that can be checked")
    elif job.evidence.source == "trx" and (
            not job.evidence.suite or (not job.evidence.cases and not job.evidence.discover)):
        problems.append("expects a test report without naming its suite and cases")
    elif job.kind == "test" and job.evidence.source != "trx":
        problems.append("is a test, so an exit code is not enough evidence")
    if not job.timeout or job.timeout <= 0:
        problems.append("needs a timeout")
    if job.cleanup_owner not in owners:
        problems.append(f"names the unknown cleanup owner {job.cleanup_owner!r}")
    needs = job.resources
    problems += filter(None, map(misnamed, (*job.inputs, *job.written, job.cwd, *(needs.shared_writers if needs else ()))))
    if needs is None:
        return problems
    if needs.host not in HOST_MODES:
        problems.append(f"has the unknown host mode {needs.host!r}")
    for name in ("cores", "memory_mb", "nested_workers"):
        if getattr(needs, name) > getattr(limits, name):
            problems.append(f"needs {getattr(needs, name)} {name}, more than the limit of {getattr(limits, name)}")
        if getattr(needs, name) < 0:
            problems.append(f"has negative {name}")
    for path in needs.shared_writers:
        if not any(places.overlap(path, each) for each in job.written):
            problems.append(f"shares {path} but does not say that it writes there")
    return problems


def validate(jobs, limits, owners, inventories=None, root=None):
    """Why these jobs must not start. inventories: (suite, configuration) -> all cases of that suite.

    root: the checkout, where links are followed. Without it, only the names are compared.
    """
    problems, places = [], Places(root)
    if limits.workers < 1:
        problems.append("The run needs at least one worker")
    counts = Counter(job.id for job in jobs)
    problems += [f"{name}: used by {count} jobs" for name, count in sorted(counts.items()) if count > 1]
    for job in jobs:
        problems += [f"{job.id}: {problem}" for problem in check_job(job, limits, owners, places)]
    known = {job.id: job for job in jobs}
    for job in jobs:
        problems += [f"{job.id}: needs {name}, which is not in this run"
                     for name in job.depends if name not in known]
    if found := cycle(known):
        problems.append(f"Dependency cycle: {' -> '.join(found)}")
    if problems:  # The comparisons below need complete jobs.
        return problems

    before = {name: ancestors(known, name) for name in known}
    builds = {}
    for job in known.values():
        if job.kind in ("build", "fixture"):
            other = builds.setdefault(job.configuration, job.id)
            if other != job.id:
                problems.append(f"{job.id}: builds the same configuration as {other}")
        for need in map(known.get, job.depends):
            if need and need.kind in ("build", "fixture") and need.configuration.project == job.configuration.project \
                    and need.configuration != job.configuration:
                problems.append(f"{job.id}: uses {need.id}, which has another configuration")
    ordered = sorted(known.values(), key=lambda job: job.id)
    links, written = {}, [path for job in ordered for path in job.written]
    for job in ordered if root is not None else ():
        for path in job.inputs:
            if path not in links:
                found = links_of(root, path, written)
                links[path] = [name for name, _ in found]
                problems += [f"{job.id}: reads {path}, which holds the link {name} to a folder. Name that folder instead"
                             for name, folder in found if folder]
    for index, job in enumerate(ordered):
        for inp in job.inputs:
            for out in job.written:
                if overwrites_input(out, inp, places):
                    problems.append(f"{job.id}: writes {out}, which overwrites its own input {inp}")
        for other in ordered[index + 1:]:
            for path in job.written:
                for theirs in other.written:
                    if places.overlap(path, theirs) and not (shared(job, path, places) and shared(other, theirs, places)):
                        problems.append(f"{job.id} and {other.id}: both write {path}, and not both declare it shared")
        for other in ordered:
            if other is job or other.id in before[job.id]:
                continue
            for path in job.inputs:
                problems += [f"{job.id}: reads {path}, which {other.id} writes, without depending on it"
                             for theirs in other.written
                             if any(places.overlap(each, theirs) for each in (path, *links.get(path, ())))]
    return problems + check_inventories(jobs, inventories or {})


def check_inventories(jobs, inventories):
    """The parts of a suite must share its cases out exactly: none twice, none missing."""
    problems, planned = [], {}
    for job in jobs:
        if isinstance(job.evidence, Evidence) and job.evidence.source == "trx":
            key = (job.evidence.suite, job.configuration.configuration)
            planned[key] = planned.get(key, Counter()) + job.evidence.counter()
    for key, cases in inventories.items():
        problems += [f"{key[0]} ({key[1]}): {problem}"
                     for problem in compare_cases(Counter(cases), planned.get(key, Counter()), "planned")]
    return problems


# Test cases


def compare_cases(expected, actual, verb="ran"):
    """Exact comparison by suite, method and row. The totals alone could hide a swap."""
    problems = []
    for case in sorted(expected.keys() | actual.keys()):
        want, got = expected[case], actual[case]
        name = " / ".join(case)
        if not want:
            problems.append(f"Unexpected case {name}, {verb} {got} times")
        elif got < want:
            problems.append(f"Missing case {name}, {verb} {got} of {want} times")
        elif got > want:
            problems.append(f"Duplicate case {name}, {verb} {got} times instead of {want}")
    return problems


def read_cases(folder, evidence, began):
    """(cases, problems) from the one report that a test job may leave in its own folder."""
    folder = Path(folder)
    reports = [path for path in sorted(folder.rglob("*.trx"))
               if not results.is_attachment_mirror(path.relative_to(folder))]
    if len(reports) != 1:
        names = ", ".join(path.relative_to(folder).as_posix() for path in reports)
        return Counter(), [f"Expected one test report, found {len(reports)}{': ' + names if names else ''}"]
    found = results.read_trx(reports[0].parent, began)
    allowed = {name: "listed" for name in evidence.allowed_skips}
    problems = results.judge(found, [f"{evidence.suite}.csproj"], None, allowed)
    if any("cannot be read" in problem or "older than" in problem for problem in found.problems):
        return Counter(), problems
    cases = Counter()
    for item in results.parse_trx_cases(reports[0]):
        method = f"{item['class_full']}.{item['method_name']}"
        if item["outcome"] != "NotExecuted" or {method, item["case_identity"]} & allowed.keys():
            cases[item["assembly"], method, item["case_identity"]] += 1
    if evidence.cases or not evidence.discover:
        problems = problems + compare_cases(evidence.counter(), cases)
    return cases, problems


def read_coverage(folder, began, repo_root=None):
    """(covered_line_sets, problems) from the one canonical Cobertura report in a job's results folder."""
    folder = Path(folder)
    reports = [path for path in sorted(folder.rglob("coverage.cobertura.xml"))
               if not results.is_attachment_mirror(path.relative_to(folder))]
    if len(reports) != 1:
        names = ", ".join(path.relative_to(folder).as_posix() for path in reports)
        return {}, [f"Expected one canonical coverage report, found {len(reports)}{': ' + names if names else ''}"]
    report = reports[0]
    if began and report.stat().st_mtime < began:
        return {}, [f"Stale coverage report {report.relative_to(folder).as_posix()} is older than this run"]
    lines, parse_problems = coverage.validate_reports_nonempty([report], repo_root=repo_root)
    if parse_problems:
        return {}, parse_problems
    return coverage.covered_line_sets(lines), []
