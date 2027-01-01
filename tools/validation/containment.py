"""Runs the classes of Ravia.Integration.Tests one by one and shows what each one really starts and writes.

    python3 -B tools/validation/cleanup.py gate -- python3 -B tools/validation/containment.py --report <folder> [<group or class> ...]

It builds the suite once and compares the tests in it with the groups of `integration_groups.json`. Then it runs every
class alone and compares the repository, the user's tool folders and the temporary folders before and after. A class has
only its own permissions, and not those of another class in its group. Run it below `cleanup.py gate`, so that nothing
else builds in this checkout. Several calls can share the work, but not at the same time: the user's folders and /tmp
are the same for all of them.

Exit code 1: a class did something that it does not declare, a test failed, was skipped or did not run, or the processes
could not be watched. Exit code 2: something changed outside the repository, and nothing shows who did it. Explain each name, or run
the class again when the machine is quiet.

Limits: processes are sampled, so a very short one can be missed, and one that leaves its parent is lost. Only program
names are read or printed, never arguments. An output that an earlier run already made is not written again, so a declared
place without changes proves nothing. In existing folders of /tmp only changes of the top level are seen. A class without
`private-temp` may leave nothing in its temporary folders. What a test deletes again is sampled like the processes: a
file that lives for less than about a tenth of a second can be missed, and so can one that is deleted again in any other place.
"""

import argparse
from collections import defaultdict
import json
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import sys
import tempfile
import threading
import time

from graph import matches
import hidden_work
import integration_groups
import results

ROOT = Path(__file__).resolve().parents[2]
# Folders of the user that tools write. Their contents are compared, but caches that only grow are counted by entry.
USER_FOLDERS = (".templateengine", ".dotnet", ".nuget/NuGet", ".nuget/packages", ".cargo/config.toml", ".local/share/NuGet",
                "Library/Preferences/dotnet", "Library/LaunchAgents", "Applications")
SHALLOW = {".nuget/packages": 2}
# Every dotnet process on the machine sends and locks these queued reports, whatever it runs.
USER_NOISE = re.compile(r"\.dotnet/TelemetryStorageService/")
# MSBuild nodes and the C# compiler server always put their pipes into /tmp: MSBuild<process>, or a hash of 43 signs.
PIPES = re.compile(r".*/(?:MSBuild\d+|[A-Za-z0-9+_]{43})\Z")
# What the test host, MSBuild, .NET itself and NestedBuildEnvironment.cs put into the temporary folders of every class.
HARNESS = re.compile(r"(?:tmp/(?:(?:MSBuildTemp)?[A-Za-z0-9]{6}|\.dotnet|clr-debug-pipe-\d+-\d+-(?:in|out)|dotnet-diagnostic-\d+-\d+-socket)"
                     r"|run/ravia-integration-nuget-[0-9a-f]{32})\Z")
# `native/target` is a link into the second one, and its files are compared under the first name.
SKIPPED = {".git", "artifacts/rust-runs"}
# Toolchains start many short programs, and a sample sees some of them. A group declares the toolchain. `ps` cuts a name
# to 15 letters when it has no path. A program that is in no list is reported by its own name.
TOOLCHAINS = {
    "dotnet": {"dotnet", "csc", "VBCSCompiler", "MSBuild", "ilc", "crossgen2", "illink"},
    "rust": {"cargo", "rustc", "rustup", "build-script-bui", "build-script-build", "rust-objcopy", "rust-lld", "llvm-nm"},
    "xcode": {"cc", "clang", "clang++", "ld", "ld-classic", "ar", "as", "ranlib", "strip", "dsymutil", "libtool", "lipo", "nm",
              "otool", "otool-classic", "llvm-otool", "codesign", "install_name_tool", "install_name_too", "xcrun", "xcodebuild", "xcode-select",
              "SWBBuildService", "swiftc", "swift-driver", "swift-frontend", "actool", "ibtool", "ditto", "plutil", "mlaunch"},
    "android": {"java", "javac", "aapt2", "llc", "llvm-mc", "llvm-strip", "llvm-objcopy", "ld.lld", "d8", "r8", "zipalign", "apksigner"},
    # Add a name only after a run has shown it. <defunct> is a program that ended, and has no name any more.
    "utility": {"sh", "bash", "zsh", "env", "uname", "cat", "grep", "sed", "awk", "tr", "rm", "python3", "python3.13", "Python", "python",
                "<defunct>"},
}
ALWAYS = {"dotnet", "utility"}  # `dotnet test` itself, and the small programs of build scripts.


def snapshot(folder, depth=None, skip=()):
    """Every file below a folder with its size and time of change. Links to folders are followed once."""
    found, stack, visited = {}, [(str(folder), "", 0)], set()
    while stack:
        path, name, level = stack.pop()
        try:
            status = os.stat(path)
            if not stat.S_ISDIR(status.st_mode):
                found[name] = (status.st_size, status.st_mtime_ns)
                continue
            if (status.st_dev, status.st_ino) in visited:
                continue
            visited.add((status.st_dev, status.st_ino))
            entries = list(os.scandir(path))
        except OSError:
            continue  # It went away, or is not readable. A later comparison shows a change.
        if depth is not None and level >= depth:
            found[name + "/"] = ()
            continue
        for entry in entries:
            below = f"{name}/{entry.name}".lstrip("/")
            if below in skip:
                continue
            try:
                if entry.is_dir(follow_symlinks=False):
                    found[below + "/"] = ()
                elif not entry.is_symlink():
                    status = entry.stat()
                    found[below] = (status.st_size, status.st_mtime_ns)
                    continue
            except OSError:
                continue
            stack.append((entry.path, below, level + 1))
    return found


def top_level(folders):
    """The entries of shared temporary folders. The time of a folder changes when something in it is made or deleted."""
    found = {}
    for folder in folders:
        for entry in os.scandir(folder):
            try:
                found[f"{folder}/{entry.name}"] = entry.stat(follow_symlinks=False).st_mtime_ns
            except OSError:
                continue
    return found


def could_hold(glob, folder):
    """Whether a path that matches the pattern could be below the folder."""
    wanted, parts = glob.split("/"), folder.rstrip("/").split("/")
    for index, part in enumerate(parts):
        if index >= len(wanted):
            return False
        if wanted[index] == "**":
            return True
        if not matches(wanted[index], part):
            return False
    return True


def changed(before, after):
    return {name: "new" if name not in before else "deleted" if name not in after else "changed"
            for name in before.keys() | after.keys() if before.get(name) != after.get(name)}


def outside(changes, patterns):
    """Changes that no pattern covers. A folder is covered when a covered file could be in it."""
    return {name: kind for name, kind in changes.items()
            if not any(could_hold(glob, name) if name.endswith("/") else matches(glob, name) for glob in patterns)}


def program(path, root, temporary):
    """The printed name of a running program: the name of a tool, or a class of programs. Never an argument."""
    if any(path.startswith(f"{folder}/") for folder in temporary):
        return "<program in a temporary folder>"
    if path.startswith(f"{root}/"):
        return "<program built in the repository>"
    name = path.rsplit("/", 1)[-1].strip("()-")
    return next((f"{toolchain}: {name}" for toolchain, names in TOOLCHAINS.items() if name in names), name)


def undeclared_programs(seen, commands, children):
    """Programs that the class neither starts itself nor its group lists as children."""
    starts = {command.split()[0].rsplit("/", 1)[-1] for command in commands}
    return sorted(name for name in seen if name not in children and name.rsplit(": ", 1)[-1] not in starts
                  and name.split(": ")[0] not in {*children, *ALWAYS})


def descendants(rows, top):
    """Programs below a process, from `ps -axo pid=,ppid=,comm=`."""
    children, names = defaultdict(list), {}
    for row in rows.splitlines():
        fields = row.split(None, 2)
        if len(fields) == 3:
            children[fields[1]].append(fields[0])
            names[fields[0]] = fields[2].strip()
    found, queue = [], list(children[str(top)])
    while queue:
        pid = queue.pop()
        found.append(names[pid])
        queue += children[pid]
    return found


def process_list():
    return subprocess.run(["ps", "-axo", "pid=,ppid=,comm="], capture_output=True, text=True, check=True).stdout


def private_files(work):
    """The top level of both temporary folders of a class."""
    return {f"{folder}/{name}" for folder in ("run", "tmp") for name in os.listdir(work / folder)}


class Watcher(threading.Thread):
    """Samples the programs below a process, and the files in its temporary folders, until `finish`. `problem` says why its
    result cannot be used."""

    def __init__(self, pid, name, rows=process_list, files=set):
        super().__init__(daemon=True)
        self.pid, self.name_of, self.rows, self.look_for_files, self.files = pid, name, rows, files, set()
        self.programs, self.samples, self.problem, self.ended = set(), 0, None, threading.Event()

    def run(self):
        try:
            while not self.ended.wait(0.05):
                found = descendants(self.rows(), self.pid)
                self.samples += bool(found)
                self.programs |= {self.name_of(path) for path in found}
                self.files |= self.look_for_files()
        except Exception as error:  # Without this the thread would end silently, and an empty result would pass.
            self.problem = f"The processes could not be watched: {type(error).__name__}"

    def finish(self):
        self.ended.set()
        self.join()
        if not self.problem and not self.samples:
            self.problem = "The processes could not be watched: no sample shows a program of the test run"


def test_problems(evidence, name, methods):
    """Whether exactly the tests of one class ran, and all of them. name: its full name. methods: those in the built suite.
    No test of the suite may be skipped here, because it would show nothing of what it writes."""
    problems = [*evidence.problems, *(f"failed: {test}" for test in sorted(evidence.failed))]
    problems += [f"a test outside {name} ran: {test}" for test in sorted(evidence.names) if not test.startswith(f"{name}.")]
    problems += [f"skipped: {test}" for test in sorted(evidence.skipped)]
    missing = {method for method in methods if method.startswith(f"{name}.")} - evidence.names
    problems += [f"did not run: {method}" for method in sorted(missing)]
    if not any(test.startswith(f"{name}.") for test in evidence.names):
        problems.append(f"no test of {name} ran")
    return problems


def discovered(text):
    """The full names of the test methods that `dotnet test --list-tests` prints. Rows of a theory are one method."""
    tests = re.findall(r"^    (\S.*)$", text.partition("The following Tests are available:")[2], re.M)
    return sorted({re.split(r"[(<]", test, maxsplit=1)[0] for test in tests})


def discovery_problems(tests, names):
    """Differences between the methods in the built suite and the classes in the groups."""
    return [*(f"a test belongs to no class in a group: {test}" for test in tests if not any(test.startswith(f"{name}.") for name in names)),
            *(f"the built suite has no test of {name}" for name in names if not any(test.startswith(f"{name}.") for test in tests))]


def judge(name, data, changes, watcher, evidence, exit_code, full_name, methods):
    """(problems, unexplained changes) of one class. changes: repository, user and temporary, each name -> kind."""
    group = next(group for group in data["groups"].values() if name in group["classes"])
    allowed = group["classes"][name]
    patterns = [glob for place in allowed["writes"] for glob in data["places"][place]["paths"]]
    problems = [*([f"dotnet test ended with {exit_code}"] if exit_code else []), *test_problems(evidence, full_name, methods)]
    problems += [f"{kind} without a declared place: {path}" for path, kind in sorted(outside(changes["repository"], patterns).items())]
    if hidden_work.PRIVATE not in allowed["writes"]:
        problems += [f"temporary file without {hidden_work.PRIVATE}: {path}" for path in sorted(watcher.files) if not HARNESS.match(path)]
    problems += [watcher.problem] if watcher.problem else []
    problems += [f"undeclared program: {each}" for each in undeclared_programs(watcher.programs, allowed["commands"], group["children"])]
    unexplained = [f"{kind}: {path}" for path, kind in sorted(changes["user"].items())]
    # Other programs and the system clean up old entries. Only a new or changed one can be a write of this class.
    unexplained += [f"{kind}: {path}" for path, kind in sorted(changes["temporary"].items()) if kind != "deleted" and not PIPES.match(path)]
    return problems, unexplained


def look(report):
    """Everything that is compared. report: folder in the repository that this program writes itself."""
    home, folders = Path.home(), sorted({os.path.realpath(path) for path in ("/tmp", tempfile.gettempdir())})
    return {"repository": {name: value for name, value in snapshot(ROOT, skip=SKIPPED).items() if not report or not name.startswith(report)},
            "user": {f"{folder}/{path}": value for folder in USER_FOLDERS for path, value in snapshot(home / folder, SHALLOW.get(folder)).items()
                     if not USER_NOISE.match(f"{folder}/{path}")},
            # The run folder of the gate is listed by its contents.
            "temporary": {name: value for name, value in top_level(folders).items() if name not in folders}}


def run_class(name, full_name, methods, data, before, report_path, report):
    """Runs one class of the built suite. Returns (result, the state after it)."""
    work = Path(tempfile.mkdtemp(prefix="ravia-group-", dir="/private/tmp" if sys.platform == "darwin" else None))
    environment = {**os.environ, "RAVIA_RUN_TMP": str(work / "run"), "TMPDIR": f"{work / 'tmp'}/"}
    for folder in ("run", "tmp"):
        (work / folder).mkdir()
    command = ["dotnet", "test", "-nr:false", "--no-build", data["suite"], "--filter", integration_groups.class_filter(full_name),
               "--logger", "trx", "--results-directory", str(work / "trx"), "--", "RunConfiguration.TreatNoTestsAsError=true"]
    try:
        started = time.time()
        # A file keeps the log, because programs that outlive the run would hold a pipe open.
        with open(work / "log", "w", encoding="utf-8") as log:
            run = subprocess.Popen(command, cwd=ROOT, env=environment, stdout=log, stderr=subprocess.STDOUT)
            watcher = Watcher(run.pid, lambda path: program(path, str(ROOT), [str(work)]), files=lambda: private_files(work))
            watcher.start()
            try:
                code = run.wait()
            finally:
                watcher.finish()
        seconds = round(time.time() - started)
        left = private_files(work)
        watcher.files |= left
        evidence = results.read_trx(work / "trx", began=started - 1)
        if report_path:
            shutil.copyfile(work / "log", report_path / f"{name}.log")
    finally:
        shutil.rmtree(work, ignore_errors=True)
    after = look(report)
    changes = {part: changed(before[part], after[part]) for part in before}
    problems, unexplained = judge(name, data, changes, watcher, evidence, code, full_name, methods)
    places = hidden_work.permissions(name, data)["writes"]
    result = {
        "class": name, "seconds": seconds, "tests": evidence.executed, "skipped": sorted(evidence.skipped), "problems": problems,
        "unexplained": unexplained, "programs": sorted(watcher.programs), "samples": watcher.samples,
        "changed_in_places": {place: sum(any(matches(glob, path.rstrip("/")) for glob in data["places"][place]["paths"])
                                         for path in changes["repository"]) for place in places},
        "left_in_own_temporary_folder": sorted(left), "deleted_again": sorted(watcher.files - left),
    }
    if report_path:
        (report_path / f"{name}.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    return result, after


def main(arguments=None):
    data = hidden_work.load_groups()
    groups = {name: list(group["classes"]) for name, group in data["groups"].items()}
    classes = [name for names in groups.values() for name in names]
    parser = argparse.ArgumentParser(description="What each class of the integration suite starts and writes")
    parser.add_argument("names", nargs="*", metavar="group or class", help="all classes if none is given")
    parser.add_argument("--report", help="folder for the log and the result of each class")
    options = parser.parse_args(arguments)
    if unknown := [name for name in options.names if name not in groups and name not in classes]:
        parser.error(f"no such group or class: {', '.join(unknown)}")
    chosen = list(dict.fromkeys(each for name in options.names or groups for each in groups.get(name, [name])))
    full = integration_groups.full_names(integration_groups.own_sources(ROOT, data))
    if code := subprocess.run(["dotnet", "build", "-nr:false", data["suite"]], cwd=ROOT).returncode:
        return code
    listed = subprocess.run(["dotnet", "test", "-nr:false", "--no-build", data["suite"], "--list-tests"], cwd=ROOT, capture_output=True, text=True)
    methods = discovered(listed.stdout)
    wrong = discovery_problems(methods, [full.get(name, name) for name in classes])
    print("\n".join(wrong), flush=True)
    code, report, report_path = int(bool(wrong or listed.returncode)), None, None
    if options.report:
        report_path = Path(options.report).resolve()
        report_path.mkdir(parents=True, exist_ok=True)
        report = f"{report_path.relative_to(ROOT).as_posix()}/" if report_path.is_relative_to(ROOT) else None
    before = look(report)
    for name in chosen:
        result, before = run_class(name, full[name], methods, data, before, report_path, report)
        print(json.dumps({key: value for key, value in result.items() if key not in ("left_in_own_temporary_folder", "deleted_again")}, indent=2), flush=True)
        code = 1 if result["problems"] else code or 2 * bool(result["unexplained"])
    return code


if __name__ == "__main__":
    sys.exit(main())
