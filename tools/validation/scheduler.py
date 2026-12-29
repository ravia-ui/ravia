"""Run independent validation jobs side by side. A prototype: no gate or Make target uses it yet.

One thread decides everything, so its rules need no locks of their own. A job starts once its own
dependencies passed and nothing that runs conflicts with it. There is no barrier between building and
testing. A job without known resources, or of a class whose overlap is not proved, runs alone, which
makes one worker and an empty `proven` set the sequential reference. Unix only, like cleanup.py.
"""

from collections import Counter
import hashlib
import os
from pathlib import Path
import signal
import subprocess
import tempfile
import threading
import time

import cleanup
import jobs as model
import processes
import reservations

# The child waits for one line, so that its reservation names it before it can touch anything. If the
# scheduler dies first, the child reads the end of the pipe and leaves.
GATE = 'IFS= read -r go && [ "$go" = go ] && exec "$@" </dev/null'
OBSERVE_SECONDS = 0.5
FAILED = ("failed", "blocked", "invalid")


def signature(root, names):
    """Changes with every write, also one that keeps the modification time or restores the old text."""
    found = {}
    for name in names:
        try:
            info = os.stat(Path(root) / name)
            found[name] = (info.st_ino, info.st_size, info.st_mtime_ns, info.st_ctime_ns)
        except FileNotFoundError:
            found[name] = None
    return found


def digest(root, names):
    total = hashlib.sha256()
    for name in sorted(names):
        content = hashlib.sha256((Path(root) / name).read_bytes()).hexdigest()
        total.update(f"{name}\0{content}\n".encode())
    return total.hexdigest()


class Active:
    """A running job."""

    def __init__(self, job, process, request, folder, log, began, clock):
        self.job, self.process, self.request = job, process, request
        self.folder, self.log, self.began, self.clock = folder, log, began, clock
        self.nested = processes.NestedBuilds()
        self.observed = clock


class Scheduler:
    """cleanups: owner -> function, called once after every worker has ended.

    proven: job classes that may overlap. patience: how often others may overtake a waiting job.
    watch: folders where a write that no job declared fails the run. observer: gets each event.
    wait_limit: seconds that a job may wait for a reservation of another checkout.
    """

    def __init__(self, root, jobs, *, env, cleanups, reserve, limits=model.Limits(), proven=(),
                 inventories=None, cancel=None, order="chain", patience=8, watch=(),
                 observer=None, clock=time.monotonic, poll=0.02, wait_limit=None):
        self.root = Path(root).resolve()
        self.jobs = list(jobs)
        self.known = {job.id: job for job in self.jobs}
        self.env, self.cleanups, self.reserve, self.limits = dict(env), dict(cleanups), reserve, limits
        self.proven, self.inventories = frozenset(proven), inventories or {}
        self.cancel = cancel or threading.Event()
        self.order, self.patience, self.watch = order, patience, tuple(watch)
        self.observer, self.clock, self.poll, self.wait_limit = observer, clock, poll, wait_limit
        self.pending, self.running, self.records = {}, {}, {}
        self.requests, self.reasons, self.overtaken, self.waits = {}, {}, Counter(), {}
        self.sources = set()  # inputs that exist before the run
        self.expected = {}   # path or glob -> signature that must not change while it is in use
        self.events, self.started, self.problems = [], [], []
        self.outcome = None

    def note(self, event, job=None, detail=None):
        entry = {"at": self.clock(), "event": event, "job": job, "detail": detail}
        self.events.append(entry)
        if self.observer:
            self.observer(entry)

    # -- the run --------------------------------------------------------------------------

    def run(self):
        self.problems = [f"watch {problem}" for path in self.watch if (problem := model.misnamed(path))] \
            + model.validate(self.jobs, self.limits, self.cleanups, self.inventories, self.root)
        self.places = model.Places(self.root)
        self.written = [path for job in self.jobs for path in job.written]
        if not self.problems:
            # Only an input that lies wholly inside another job's output has no state of its own before the run.
            self.sources = {path for job in self.jobs for path in job.inputs if not any(
                model.covers(other, path) for other in self.written if other not in job.written)}
        for path in sorted(self.sources):
            if not self.files(path) and not any(self.places.overlap(path, other) for other in self.written):
                self.problems.append(f"Input {path} does not exist, and no job makes it")
        if self.problems:
            self.outcome = "refused"
            return self.report()
        self.priority = self.priorities()
        self.expected = {path: signature(self.root, self.files(path)) for path in self.sources}
        self.source = digest(self.root, {name for found in self.expected.values() for name in found})
        before = self.watched()
        self.pending = {job.id: job for job in self.jobs}
        with tempfile.TemporaryDirectory(prefix="ravia-jobs-") as scratch:
            self.scratch = Path(scratch)
            try:
                self.loop()
                if self.outcome is None and self.changed():
                    self.abort("stale", self.changed())
            except BaseException as exc:  # Also a signal. Nothing may outlive the run.
                self.observer = None  # It may be what failed, and must not stop the reaping.
                self.abort("interrupted", type(exc).__name__)
                raise
            finally:
                self.drain()
                self.clean()
        self.check_writes(before)
        return self.report()

    def loop(self):
        while self.pending or self.running:
            self.collect()
            if self.cancel.is_set():
                return self.abort("cancelled", "Cancelled")
            if change := self.changed():
                return self.abort("stale", change)
            for active in self.running.values():
                if self.clock() - active.clock >= active.job.timeout:
                    return self.abort("timeout", f"{active.job.id} ran longer than {active.job.timeout} s")
            self.dispatch()
            if self.running or self.pending:
                self.cancel.wait(self.poll)
        return None

    def abort(self, outcome, reason):
        """Stop dispatching and end every child. Unfinished evidence, and all stale evidence, is void."""
        if self.outcome is not None:
            return
        self.outcome = outcome
        self.problems.append(reason)
        self.note(outcome, detail=reason)
        interrupted = list(self.running)
        self.drain()
        for name in interrupted:
            self.finish(name, "invalid", [reason])
        for name in self.pending:
            self.finish(name, "not run", [reason])
        self.pending.clear()
        if outcome == "stale":
            for record in self.records.values():
                if record["status"] in ("passed", "failed"):
                    record.update(status="invalid", cases=None, outputs=None,
                                  problems=[*record["problems"], reason])

    def drain(self):
        """End and reap all children. All get the signal first, so that their grace periods overlap."""
        for active in self.running.values():
            try:
                os.killpg(active.process.pid, signal.SIGTERM)
            except (ProcessLookupError, PermissionError):
                pass
        for name in list(self.running):
            active = self.running[name]
            cleanup.stop_group(active.process)
            active.request.release()
            del self.running[name]
            self.note("reaped", name)
        for request in self.requests.values():
            request.release()

    def clean(self):
        """Each owner once, the latest first. A problem here fails the run."""
        owners = dict.fromkeys(self.known[name].cleanup_owner for name in reversed(self.started))
        for owner in owners:
            self.note("cleanup", detail=owner)
            try:
                self.cleanups[owner]()
            except Exception as exc:
                self.problems.append(f"Cleanup by {owner} failed: {exc!r}")

    # -- order ----------------------------------------------------------------------------

    def priorities(self):
        """Lowest first. chain: longest remaining work first. feedback: the shortest job first."""
        users = {name: [job.id for job in self.jobs if name in job.depends] for name in self.known}
        length = {}

        def remaining(name):
            if name not in length:
                length[name] = self.known[name].estimate + max(map(remaining, users[name]), default=0)
            return length[name]
        if self.order == "feedback":
            return {name: (job.estimate, name) for name, job in self.known.items()}
        return {name: (-remaining(name), name) for name in self.known}

    def alone(self, job):
        """Why this job must not overlap with any other, or None."""
        if job.resources is None:
            return "unknown resources"
        if job.job_class not in self.proven:
            return f"overlap of class {job.job_class!r} is not proved"
        return "reserves the whole host" if job.resources.host == "exclusive" else None

    def dispatch(self):
        for name in [name for name in self.pending if self.block(name)]:
            del self.pending[name]
        ready = [job for job in self.pending.values()
                 if all(self.records.get(need, {}).get("status") == "passed" for need in job.depends)]
        passed = []
        for job in sorted(ready, key=lambda job: self.priority[job.id]):
            reason = self.conflict(job)
            here = reason is not None
            if reason is None:
                request = self.requests.setdefault(job.id, self.reserve.request(job.id, self.wants(job)))
                reason = None if request.attempt() else request.reason
            if reason is None:
                self.start(job)
                self.overtaken.update(passed)
                continue
            if self.reasons.get(job.id) != reason:
                self.reasons[job.id] = reason
                self.note("waiting", job.id, reason)
            if here:
                # Another checkout may hold a device for long, so only a wait for our own jobs counts.
                passed.append(job.id)
                if self.overtaken[job.id] >= self.patience:
                    return
            elif self.wait_limit is not None \
                    and self.clock() - self.waits.setdefault(job.id, self.clock()) >= self.wait_limit:
                self.requests.pop(job.id).release()
                del self.pending[job.id]
                self.finish(job.id, "failed", [f"Waited longer than {self.wait_limit} s: {reason}"])

    def block(self, name):
        """Whether the job can never start. A producer that passed may still lack what this one reads."""
        job = self.known[name]
        states = [self.records.get(need, {}).get("status") for need in job.depends]
        failed = [need for need, state in zip(job.depends, states) if state in FAILED]
        if not failed and any(state != "passed" for state in states):
            return False
        lacking = [] if failed else [path for path in job.inputs if not model.files_of(self.root, path)]
        if failed:
            self.finish(name, "blocked", [f"Not run, because {', '.join(failed)} did not pass"])
        elif lacking:
            self.finish(name, "blocked", [f"Not run, because {', '.join(lacking)} was not made"])
        return bool(failed or lacking)

    def wants(self, job):
        """Reservations on the whole machine. Unknown work might use anything, so it takes the host."""
        if job.resources is None:
            return {reservations.HOST: "exclusive"}
        return {reservations.HOST: job.resources.host,
                **{f"device {name}": "exclusive" for name in job.resources.devices}}

    def conflict(self, job):
        """Why this job cannot join those that run now, or None."""
        others = [active.job for active in self.running.values()]
        if not others:
            return None
        if len(others) >= self.limits.workers:
            return f"all {self.limits.workers} workers are busy"
        for one in (job, *others):
            if reason := self.alone(one):
                return f"{one.id} runs alone: {reason}"
        for name in ("cores", "memory_mb", "nested_workers"):
            used = sum(getattr(other.resources, name) for other in others)
            if used + getattr(job.resources, name) > getattr(self.limits, name):
                return f"not enough {name}"
        for other in others:
            if both := set(job.resources.devices) & set(other.resources.devices):
                return f"{other.id} uses {min(both)}"
            for mine, theirs in ((job.written, (*other.written, *other.inputs)), (job.inputs, other.written)):
                for path in mine:
                    if any(self.places.overlap(path, each) for each in theirs):
                        return f"{other.id} uses {path}"
        return None

    # -- one job --------------------------------------------------------------------------

    def start(self, job):
        folder = self.scratch / f"{len(self.started):03}"
        for name in ("tmp", "results"):
            (folder / name).mkdir(parents=True)
        self.reasons.pop(job.id, None)
        self.started.append(job.id)
        # Its outputs may change from now on, also those that an earlier shared writer left.
        for path in [path for path in self.expected if path not in self.sources
                     and any(self.places.overlap(path, mine) for mine in job.written)]:
            del self.expected[path]
        env = {**self.env, "TMPDIR": f"{folder}/tmp/", "TMP": f"{folder}/tmp", "TEMP": f"{folder}/tmp",
               "JOB_RESULTS": f"{folder}/results"}
        began, clock = time.time() - 1, self.clock()
        request = self.requests.pop(job.id)
        with (folder / "output.log").open("wb") as log:
            try:
                process = subprocess.Popen(["/bin/sh", "-c", GATE, job.id, *job.command], cwd=self.root / job.cwd,
                                           env=env, stdin=subprocess.PIPE, stdout=log, stderr=subprocess.STDOUT,
                                           start_new_session=True)
            except OSError as exc:
                request.release()
                self.finish(job.id, "failed", [f"Cannot start: {exc}"])
                del self.pending[job.id]
                return
        active = Active(job, process, request, folder, folder / "output.log", began, clock)
        self.running[job.id] = active  # Before anything can fail, so that it is always reaped.
        del self.pending[job.id]
        request.record(process.pid)
        self.note("started", job.id)
        try:
            process.stdin.write(b"go\n")
            process.stdin.close()
        except BrokenPipeError:
            pass  # It is gone already. Its exit code says so.

    def collect(self):
        for name, active in list(self.running.items()):
            if active.process.poll() is None:
                self.observe(active)
                if active.nested.seen and not (active.job.resources and active.job.resources.nested_workers):
                    found = ", ".join(sorted(set(active.nested.seen.values())))
                    self.end(name, [f"Started a build of its own: {found}"])
                continue
            self.end(name)

    def observe(self, active):
        if active.job.kind == "test" and self.clock() - active.observed >= OBSERVE_SECONDS:
            active.observed = self.clock()
            active.nested.observe(active.process.pid)

    def end(self, name, problems=()):
        """Reap the whole group before looking at what it left, so that nothing still writes."""
        active, job = self.running[name], self.known[name]
        cleanup.stop_group(active.process)
        active.request.release()
        del self.running[name]
        code = active.process.returncode
        problems = [*problems, *([f"Exit code {code}"] if code else [])]
        cases = None
        if job.evidence.source == "trx":
            cases, found = model.read_cases(active.folder / "results", job.evidence, active.began)
            problems += found
        outputs = {}
        for path in job.outputs:
            if files := self.files(path):
                outputs[path] = digest(self.root, files)
            else:
                problems.append(f"Declared output {path} is missing")
        for path in [path for each in self.started for path in self.known[each].written if each not in self.running]:
            if path not in self.sources and any(self.places.overlap(path, mine) for mine in job.written):
                self.expected[path] = signature(self.root, self.files(path))
        self.finish(name, "failed" if problems else "passed", problems, exit=code, cases=cases, outputs=outputs,
                    began=active.clock, ended=self.clock(),
                    log=active.log.read_text(encoding="utf-8", errors="replace")[-2000:])

    def finish(self, name, status, problems, **details):
        job = self.known[name]
        self.records[name] = {"job": name, "kind": job.kind, "status": status, "problems": list(problems),
                              "cases": None, "outputs": None, "cleanup_owner": job.cleanup_owner, **details}
        self.note("finished", name, status)

    # -- files ----------------------------------------------------------------------------

    def files(self, path):
        """What a job writes inside a source folder is no input, but everything else there is."""
        return model.files_of(self.root, path, self.written if path in self.sources else ())

    def changed(self):
        """The first input, or finished output, that is no longer what the jobs used."""
        for path, before in self.expected.items():
            now = signature(self.root, self.files(path))
            if now != before:
                names = sorted(name for name in now.keys() | before.keys() if now.get(name) != before.get(name))
                return f"{names[0]} changed during the run"
        return None

    def watched(self):
        return signature(self.root, [name for path in self.watch for name in model.files_of(self.root, path)])

    def check_writes(self, before):
        """The declarations promise who writes what. This checks the result against them."""
        declared = [path for name in self.started for path in self.known[name].written]
        after = self.watched()
        for name in sorted(before.keys() | after.keys()):
            if before.get(name) != after.get(name) and not any(model.covers(path, name) for path in declared) \
                    and self.outcome != "stale":
                self.problems.append(f"{name} was written, but no job declares it")

    def report(self):
        """The run passed only when every job did and nothing else went wrong."""
        if self.outcome is None:
            done = len(self.records) == len(self.jobs) and all(
                record["status"] == "passed" for record in self.records.values())
            self.outcome = "passed" if done and self.jobs and not self.problems else "failed"
        return {"outcome": self.outcome, "problems": self.problems, "source": getattr(self, "source", None),
                "workers": self.limits.workers, "jobs": self.records, "events": self.events,
                "alone": {job.id: reason for job in self.jobs if (reason := self.alone(job))}}


def overlaps(report):
    """Pairs of jobs whose recorded times overlap."""
    spans = sorted((item["began"], item["ended"], name) for name, item in report["jobs"].items() if "began" in item)
    return {frozenset((name, other)) for index, (_, ended, name) in enumerate(spans)
            for began, _, other in spans[index + 1:] if began < ended}


def compare(reference, candidate):
    """Why a concurrent run does not prove the same as the sequential one. Empty means that it does."""
    problems = [f"{which} run ended as {report['outcome']}" for which, report in
                (("Reference", reference), ("Concurrent", candidate)) if report["outcome"] != "passed"]
    if reference["source"] != candidate["source"]:
        problems.append("The runs used different inputs")
    for name in sorted(reference["jobs"].keys() | candidate["jobs"].keys()):
        first, second = reference["jobs"].get(name), candidate["jobs"].get(name)
        if first is None or second is None:
            problems.append(f"{name}: only in one of the runs")
            continue
        for field in ("status", "exit", "outputs"):
            if first.get(field) != second.get(field):
                problems.append(f"{name}: {field} differs")
        problems += [f"{name}: {problem}" for problem in
                     model.compare_cases(first["cases"] or Counter(), second["cases"] or Counter())]
    return problems
