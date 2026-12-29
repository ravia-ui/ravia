"""Synthetic jobs for the scheduler tests. Real processes that wait for the test, never for the clock.

A held job connects to the test's socket, says that it runs, and stops there until the test lets it go.
Run as a script, this file is either such a job or a second checkout with a scheduler of its own.
"""

import argparse
import json
import os
from pathlib import Path
import queue
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
import threading
import time
import unittest
from unittest.mock import patch

PATIENCE = 90  # Only a hang takes this long, also on a busy machine.


def job_process(args):
    if args.ignore_term:
        signal.signal(signal.SIGTERM, signal.SIG_IGN)
    spawned = subprocess.Popen(["sleep", "3600"]).pid if args.spawn else None
    if args.stage:
        stage = socket.socket(socket.AF_UNIX)
        stage.connect(args.stage)
        stage.sendall((json.dumps({"job": args.name, "pid": os.getpid(), "spawned": spawned}) + "\n").encode())
        if stage.makefile().readline() != "go\n":
            sys.exit(9)
    for item in args.write:
        path, text = item.split("=", 1)
        Path(path).parent.mkdir(parents=True, exist_ok=True)
        with open(path, "a", encoding="utf-8") as file:
            file.write(text)
    for item in args.report:
        source, name = item.split("=", 1)
        target = Path(os.environ["JOB_RESULTS"], name)
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, target)
        if args.old_report:
            os.utime(target, (1, 1))
    sys.exit(args.exit)


def second_checkout(args):
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
    import jobs
    import reservations
    import scheduler
    needs = jobs.Resources(devices=tuple(args.device), host=args.host)
    job = make_job(args.name, stage=args.stage, spawn=args.spawn, ignore_term=args.ignore_term, resources=needs)
    report = scheduler.Scheduler(args.root, [job], env=os.environ, cleanups={"fixture": lambda: None},
                                 reserve=reservations.Reservations(args.reserve, args.root), proven=["fixture"],
                                 observer=lambda event: print(json.dumps(event), flush=True)).run()
    sys.exit(report["outcome"] != "passed")


def make_job(name, *, stage=None, spawn=False, ignore_term=False, exit=0, write=(), report=(), old_report=False,
             **fields):
    import jobs
    command = [sys.executable, "-I", "-S", __file__, "job", name, "--exit", str(exit)]
    command += ["--stage", str(stage)] if stage else []
    command += ["--spawn"] * spawn + ["--ignore-term"] * ignore_term + ["--old-report"] * old_report
    command += [word for item in write for word in ("--write", item)]
    command += [word for item in report for word in ("--report", item)]
    return jobs.Job(**{
        "id": name, "kind": "report", "command": tuple(command), "inputs": ("src/a.txt",),
        "configuration": jobs.Configuration(name), "evidence": jobs.Evidence(), "timeout": 1000.0,
        "cleanup_owner": "fixture", "resources": jobs.Resources(), "job_class": "fixture", **fields})


class Clock:
    """Time that passes only when the test says so."""

    def __init__(self):
        self.now = 1000.0

    def __call__(self):
        return self.now


class Held:
    def __init__(self, connection):
        self.connection = connection
        connection.settimeout(PATIENCE)
        about = json.loads(connection.makefile().readline())
        self.job, self.pid, self.spawned = about["job"], about["pid"], about["spawned"]

    def go(self):
        self.connection.sendall(b"go\n")


class Bench(unittest.TestCase):
    """A checkout with one source file, a stage for held jobs and a scheduler in a thread."""

    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="ravia-js-", dir="/tmp")
        self.base = Path(temp.name).resolve()
        self.addCleanup(lambda base=self.base: self.assertFalse(base.exists(), "A test left files behind"))
        self.addCleanup(temp.cleanup)
        # A killed scheduler cannot delete its own folder, so none may be made outside this one.
        self.temp = self.base / "temp"
        self.temp.mkdir()
        inside = patch.object(tempfile, "tempdir", str(self.temp))
        inside.start()
        self.addCleanup(inside.stop)
        self.root = self.checkout("one")
        self.stage = self.base / "stage"
        self.listener = socket.socket(socket.AF_UNIX)
        self.addCleanup(self.listener.close)
        self.listener.bind(str(self.stage))
        self.listener.listen(32)
        self.listener.settimeout(PATIENCE)
        self.reserve = self.base / "reserve"
        self.cleaned, self.events, self.held = [], queue.Queue(), {}
        self.seen = []

    def checkout(self, name):
        root = self.base / name
        (root / "src").mkdir(parents=True)
        (root / "src/a.txt").write_text("a\n")
        return root

    def job(self, name, *, held=False, **fields):
        return make_job(name, stage=self.stage if held else None, **fields)

    def scheduler(self, jobs, **options):
        import jobs as model
        import reservations
        import scheduler
        workers = options.pop("workers", 4)
        settings = {
            "env": {"PATH": os.environ["PATH"]}, "cleanups": {"fixture": lambda: self.cleaned.append("fixture")},
            "reserve": reservations.Reservations(self.reserve, options.get("root", self.root)),
            "limits": model.Limits(workers=workers, cores=8, memory_mb=8192, nested_workers=2),
            "proven": ["fixture"], "observer": self.events.put, **options}
        return scheduler.Scheduler(settings.pop("root", self.root), jobs, **settings)

    def start(self, jobs, **options):
        """Run in a thread. The returned function waits for the end and gives the report."""
        self.events, self.seen = queue.Queue(), []
        cancel = options.setdefault("cancel", threading.Event())
        running, result = self.scheduler(jobs, **options), {}

        def work():
            try:
                result["report"] = running.run()
            except BaseException as exc:
                result["error"] = exc
        thread = threading.Thread(target=work, daemon=True)

        def finish():
            thread.join(PATIENCE)
            self.assertFalse(thread.is_alive(), "The scheduler did not end")
            if hasattr(running, "scratch"):
                self.assertEqual(self.temp, running.scratch.resolve().parent)
                self.assertFalse(running.scratch.exists(), "The scheduler left its folder")
            if "error" in result:
                raise result["error"]
            return result["report"]

        def stop():
            cancel.set()
            thread.join(PATIENCE)
        self.addCleanup(stop)
        thread.start()
        return finish

    def run_all(self, jobs, **options):
        return self.start(jobs, **options)()

    def arrive(self, *names):
        """Wait until exactly these jobs are held, whatever their order."""
        for _ in names:
            held = Held(self.listener.accept()[0])
            self.addCleanup(held.connection.close)
            self.held[held.job] = held
        self.assertLessEqual(set(names), set(self.held))

    def let_go(self, *names):
        for name in names:
            self.held.pop(name).go()

    def until(self, event, job, detail=None):
        """Read events up to this one."""
        while True:
            try:
                item = self.events.get(timeout=PATIENCE)
            except queue.Empty:
                self.fail(f"No event {event} for {job}. Seen: {self.seen}")
            self.seen.append((item["event"], item["job"]))
            if (item["event"], item["job"]) == (event, job) and (detail is None or detail in str(item["detail"])):
                return item

    def assert_gone(self, *pids):
        """Reaped, or at least dead. An orphan is reaped by the system, a moment later."""
        deadline = time.monotonic() + PATIENCE
        for pid in pids:
            while True:
                try:
                    os.kill(pid, 0)
                except ProcessLookupError:
                    break
                self.assertLess(time.monotonic(), deadline, f"{pid} is still running")
                time.sleep(0.01)

    def other_checkout(self, name, *options):
        """A second scheduler in a process of its own. Its events come line by line."""
        root = self.checkout(f"checkout-{name}")
        process = subprocess.Popen(
            [sys.executable, "-B", __file__, "checkout", name, "--root", str(root), "--reserve", str(self.reserve),
             "--stage", str(self.stage), *options], stdout=subprocess.PIPE, text=True,
            env={**os.environ, "TMPDIR": str(self.temp)})

        def stop():
            process.kill()
            process.wait()
            process.stdout.close()
        self.addCleanup(stop)
        return process

    def line(self, process, event):
        hang = threading.Timer(PATIENCE, process.kill)  # Reading has no time limit of its own.
        hang.start()
        try:
            for text in process.stdout:
                item = json.loads(text)
                if item["event"] == event:
                    return item
        finally:
            hang.cancel()
        return self.fail(f"The other checkout ended without {event}")


def order(report, *wanted):
    """Positions of (event, job) pairs in the report."""
    found = [(item["event"], item["job"]) for item in report["events"]]
    return [found.index(pair) for pair in wanted]


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(dest="mode", required=True)
    for mode in ("job", "checkout"):
        sub = commands.add_parser(mode)
        sub.add_argument("name")
        sub.add_argument("--stage")
        sub.add_argument("--spawn", action="store_true")
        sub.add_argument("--ignore-term", action="store_true")
    commands.choices["job"].add_argument("--exit", type=int, default=0)
    commands.choices["job"].add_argument("--write", action="append", default=[])
    commands.choices["job"].add_argument("--report", action="append", default=[])
    commands.choices["job"].add_argument("--old-report", action="store_true")
    commands.choices["checkout"].add_argument("--root")
    commands.choices["checkout"].add_argument("--reserve")
    commands.choices["checkout"].add_argument("--device", action="append", default=[])
    commands.choices["checkout"].add_argument("--host", default="shared")
    parsed = parser.parse_args()
    sys.exit(job_process(parsed) if parsed.mode == "job" else second_checkout(parsed))
