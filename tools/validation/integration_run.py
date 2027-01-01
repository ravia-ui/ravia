"""Runs Ravia.Integration.Tests with coverage in three places at the same time. `make coverage` calls it.

    python3 -B tools/validation/integration_run.py [<setting for the coverage collector> ...]

Its tests build projects of the repository in place, so two of them cannot share one folder. The suite must be built
already. This makes two copies of the sources and the built outputs, runs the groups of `integration_groups.json` in
them and here, and joins the results into one test report and one coverage report, as if the suite had run once.
"""

from concurrent.futures import ThreadPoolExecutor
import ctypes
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time
import uuid
import xml.etree.ElementTree as ET

import hidden_work
import integration_groups

ROOT = Path(__file__).resolve().parents[2]
# These use the built app tasks and compare them with the build of the suite. A nested build in a copy changes them.
HERE = ["templates-cng"]
FIRST_COPY = ["feed-consumers"]
OUTPUTS = ("src/*/bin", "src/*/obj", "tools/Ravia.Analyzers/bin", "tools/Ravia.Analyzers/obj", "samples/Ravia.Samples.M[234][ab]/bin", "samples/Ravia.Samples.M[234][ab]/obj",
           "tests/Ravia.Integration.Tests/bin", "tests/Ravia.Integration.Tests/obj")
ENGINE = ("debug/libravia_native.*", ".ravia-stamps")  # Not the rest of the Cargo folder, which is large after the lint and coverage builds.
TRX = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"


def places(groups):
    """Place -> groups. A group that is named nowhere goes to the second copy."""
    return {"here": HERE, "copy 1": FIRST_COPY, "copy 2": [name for name in groups if name not in HERE + FIRST_COPY]}


def clone(source, target):
    """Copies a file. On macOS both share their disk blocks until one changes, which is much faster for thousands of files."""
    if sys.platform != "darwin" or ctypes.CDLL(None).clonefile(os.fsencode(source), os.fsencode(target), 0):
        shutil.copy2(source, target)


def copy_repository(root, target):
    """Copies what Git knows or would add, the built outputs of the suite and the Debug engine."""
    listed = subprocess.run(["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard"], cwd=root, capture_output=True, check=True).stdout
    names = [name for name in dict.fromkeys(os.fsdecode(listed).split("\0")) if name and (root / name).is_file()]
    for folder in {os.path.dirname(name) for name in names}:
        (target / folder).mkdir(parents=True, exist_ok=True)
    (target / "native/target/debug").mkdir(parents=True)
    outputs = [*(path for pattern in OUTPUTS for path in root.glob(pattern)), *(path for pattern in ENGINE for path in (root / "native/target").glob(pattern))]
    with ThreadPoolExecutor(8) as pool:
        list(pool.map(lambda name: clone(root / name, target / name), names))
        list(pool.map(lambda path: subprocess.run(["cp", "-cRp" if sys.platform == "darwin" else "-Rp", str(path), str(target / path.relative_to(root))], check=True), outputs))
    for path in target.rglob("*.FileListAbsolute.txt"):  # They name files of the original, and a build deletes old ones.
        path.unlink()


def join_trx(texts):
    """One report of several parts of a suite. texts: reports whose paths already name the original."""
    ET.register_namespace("", TRX)
    roots = [ET.fromstring(text) for text in texts]
    first = roots[0]
    for other in roots[1:]:
        for part in ("Results", "TestDefinitions", "TestEntries"):
            first.find(f"{{*}}{part}").extend(other.find(f"{{*}}{part}"))
    times = [root.find("{*}Times").attrib for root in roots]
    first.find("{*}Times").attrib.update(start=min(each["start"] for each in times), finish=max(each["finish"] for each in times))
    summaries = [root.find("{*}ResultSummary") for root in roots]
    bad = [each.get("outcome") for each in summaries if each.get("outcome") != "Completed"]
    summaries[0].set("outcome", bad[0] if bad else "Completed")
    counters = [each.find("{*}Counters").attrib for each in summaries]
    counters[0].update({name: str(sum(int(each[name]) for each in counters)) for name in counters[0]})
    return ET.tostring(first, encoding="unicode")


def join_coverage(paths):
    """One Cobertura report. Its readers take the highest count of a line that is listed several times."""
    roots = [ET.parse(path).getroot() for path in paths]
    if len({tuple(each.text for each in root.iterfind("sources/source")) for root in roots}) != 1:
        raise RuntimeError("The coverage reports have different source folders, so they cannot be joined")
    for other in roots[1:]:
        roots[0].find("packages").extend(other.find("packages"))
    for name in [name for name in roots[0].attrib if name.startswith(("line", "branch"))]:
        del roots[0].attrib[name]  # Totals of the first part only. The gate counts the lines.
    return ET.tostring(roots[0], encoding="unicode")


def missing(text, classes):
    """Classes without a result in the joined report."""
    ran = {integration_groups.short(each.get("className")) for each in ET.fromstring(text).iterfind(".//{*}UnitTest/{*}TestMethod")}
    return sorted(set(classes) - ran)


def one(folder, pattern):
    found = [path for path in folder.glob(pattern) if "In" not in path.relative_to(folder).parts]
    if len(found) != 1:
        raise RuntimeError(f"{len(found)} files {pattern} in {folder.name}, expected one")
    return found[0]


def main(settings=None, only=None):
    """only: run these classes, for a short try. Without it every class must have a result."""
    settings = sys.argv[1:] if settings is None else settings
    data = hidden_work.load_groups()
    names = integration_groups.full_names(integration_groups.own_sources(ROOT, data))
    with tempfile.TemporaryDirectory(prefix="ravia-integration-", ignore_cleanup_errors=True) as scratch:
        scratch, runs = Path(scratch).resolve(), []
        plan = {place: [each for group in groups for each in data["groups"][group]["classes"] if not only or each in only]
                for place, groups in places(data["groups"]).items()}
        plan = {place: classes for place, classes in plan.items() if classes}
        roots = {place: ROOT if place == "here" else scratch / place.replace(" ", "-") for place in plan}
        began = time.monotonic()
        for place, root in roots.items():  # All copies before the first test, which may build.
            if root != ROOT:
                copy_repository(ROOT, root)
        print(f"[integration] copies made in {time.monotonic() - began:.0f} s", flush=True)
        for place, classes in plan.items():
            reports = scratch / f"reports of {place}"
            reports.mkdir()
            command = ["dotnet", "test", data["suite"], "-nr:false", "--no-build", "--filter", "|".join(integration_groups.class_filter(names[each]) for each in classes),
                       "--logger", "trx", "--results-directory", str(reports), "--collect", "XPlat Code Coverage", "--", *settings]
            log = open(reports / "log", "w", encoding="utf-8")
            runs.append((place, reports, log, subprocess.Popen(command, cwd=roots[place], stdout=log, stderr=subprocess.STDOUT)))
        began, waiting, failed = time.monotonic(), list(runs), False
        while waiting:
            for run in [run for run in waiting if run[3].poll() is not None]:
                waiting.remove(run)
                place, reports, log, process = run
                log.close()
                failed |= process.returncode != 0
                print(f"[integration] {place}: exit {process.returncode} after {time.monotonic() - began:.0f} s\n"
                      + (reports / "log").read_text(encoding="utf-8", errors="replace"), flush=True)
            time.sleep(0.5)
        text = join_trx([one(reports, "*.trx").read_text(encoding="utf-8-sig").replace(str(roots[place]), str(ROOT)) for place, reports, *_ in runs])
        coverage = join_coverage([one(reports, "*/coverage.cobertura.xml") for _, reports, *_ in runs])
    target = (ROOT / data["suite"]).parent / "TestResults"
    shutil.rmtree(target, ignore_errors=True)
    (target / str(uuid.uuid4())).mkdir(parents=True)
    (target / "Ravia.Integration.Tests.trx").write_text(text, encoding="utf-8")
    (next(path for path in target.iterdir() if path.is_dir()) / "coverage.cobertura.xml").write_text(coverage, encoding="utf-8")
    lost = missing(text, only or names)
    for each in lost:
        print(f"error: no test of {each} ran", file=sys.stderr)
    return int(failed or bool(lost))


if __name__ == "__main__":
    sys.exit(main())
