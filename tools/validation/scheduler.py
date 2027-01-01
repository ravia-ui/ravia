"""Run independent validation jobs side by side under bounded resources and reservations.

One thread decides everything, so its rules need no locks of their own. A job starts once its own
dependencies passed and nothing that runs conflicts with it. There is no barrier between building and
testing. A job without known resources, or of a class whose overlap is not proved, runs alone, which
makes one worker and an empty `proven` set the sequential reference. Unix only, like cleanup.py.
"""

from collections import Counter, defaultdict
import hashlib
import os
from pathlib import Path
import signal
import subprocess
import sys
import tempfile
import threading
import time

import cleanup
import jobs as model
import native_flavor
import processes
import reservations
import results

# The child waits for one line, so that its reservation names it before it can touch anything. If the
# scheduler dies first, the child reads the end of the pipe and leaves.
GATE = 'IFS= read -r go && [ "$go" = go ] && exec "$@" </dev/null'
OBSERVE_SECONDS = 0.5
FIRST_SAMPLE_SECONDS = 0.05
FAILED = ("failed", "blocked", "invalid")


def _stat_tuple(path):
    try:
        info = os.stat(path)
        return (info.st_ino, info.st_size, info.st_mtime_ns, info.st_ctime_ns)
    except FileNotFoundError:
        return None


def signature(root, names):
    """Changes with every write, also one that keeps the modification time or restores the old text."""
    root = Path(root)
    return {name: _stat_tuple(root / name) for name in names}


def dir_signatures(root, path, skip=()):
    """Stat signatures of watched directories under `path`, so unchanged trees avoid re-walking."""
    root = Path(root)
    fixed = model.fixed_part(path)
    top = root / fixed if fixed else root
    if top.is_file():
        return {}
    if not top.is_dir():
        return {fixed: None}
    dirs = {}
    for folder, subdirs, _ in os.walk(top):
        rel = Path(folder).relative_to(root).as_posix()
        rel_key = "" if rel == "." else rel
        if rel_key and any(model.covers(each, rel_key) for each in skip):
            subdirs[:] = []
            continue
        dirs[rel_key] = _stat_tuple(folder)
        subdirs[:] = [
            name for name in subdirs
            if not any(model.covers(each, f"{rel_key}/{name}" if rel_key else name) for each in skip)
        ]
    return dirs


def file_digest(root, name):
    return hashlib.sha256((Path(root) / name).read_bytes()).hexdigest()


def digest_from_map(digests):
    total = hashlib.sha256()
    for name in sorted(digests):
        total.update(f"{name}\0{digests[name]}\n".encode())
    return total.hexdigest()


def digest(root, names):
    return digest_from_map({name: file_digest(root, name) for name in sorted(names)})


def _expand_command(command, folder):
    results_dir = str(folder / "results")
    tmp_dir = str(folder / "tmp")
    return [arg.replace("{job_results}", results_dir).replace("{job_tmp}", tmp_dir) for arg in command]


class Active:
    """A running job."""

    def __init__(self, job, process, request, folder, log, began, clock):
        self.job, self.process, self.request = job, process, request
        self.folder, self.log, self.began, self.clock = folder, log, began, clock
        self.nested = processes.NestedBuilds()
        self.observed = clock
        self.sampled = False
        self.peak_rss_bytes = 0
        self.current_rss_bytes = 0

    def record_rss(self, rss_bytes):
        if rss_bytes is None or rss_bytes < 0:
            return
        self.current_rss_bytes = rss_bytes
        if rss_bytes > self.peak_rss_bytes:
            self.peak_rss_bytes = rss_bytes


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
        self.wait_started = {}       # job_id -> (reason, started_clock)
        self.blocked_seconds = defaultdict(float)
        self.sources = set()         # inputs that exist before the run
        self.expected = {}           # path or glob -> {rel_file: stat_tuple}
        self.watched_dirs = {}       # path or glob -> {rel_dir: stat_tuple}
        self.expected_digests = {}   # rel_file -> sha256 hex digest (computed once per capture)
        self.poll_metrics = {"walks": 0, "stat_checks": 0, "content_reads": 0}
        self.run_peak_rss_bytes = 0
        self.run_started = None
        self.run_ended = None
        self.events, self.started, self.problems = [], [], []
        self.outcome = None

    def note(self, event, job=None, detail=None):
        entry = {"at": self.clock(), "event": event, "job": job, "detail": detail}
        self.events.append(entry)
        if self.observer:
            self.observer(entry)

    def _finish_wait(self, job_id):
        entry = self.wait_started.pop(job_id, None)
        if entry is not None:
            reason, started = entry
            elapsed = max(0.0, self.clock() - started)
            self.blocked_seconds[reason] += elapsed

    def _capture_expected(self, path, *, read_content=True):
        skip = self.written if path in self.sources else ()
        # Before the walk: a file that appears after it then changes a folder that the next poll compares.
        self.watched_dirs[path] = dir_signatures(self.root, path, skip)
        found = self.files(path)
        self.poll_metrics["walks"] += 1
        self.expected[path] = signature(self.root, found)
        if read_content:
            for name in found:
                self.expected_digests[name] = file_digest(self.root, name)
                self.poll_metrics["content_reads"] += 1

    # -- the run --------------------------------------------------------------------------

    def run(self):
        self.run_started = self.clock()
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
            self.run_ended = self.clock()
            return self.report()
        self.priority = self.priorities()
        for path in sorted(self.sources):
            self._capture_expected(path, read_content=True)
        source_names = {name for found in self.expected.values() for name in found}
        self.source = digest_from_map({name: self.expected_digests[name] for name in source_names})
        before = self.watched()
        self.pending = {job.id: job for job in self.jobs}
        with tempfile.TemporaryDirectory(prefix="ravia-jobs-") as scratch:
            self.scratch = Path(scratch)
            try:
                self.loop()
                if self.outcome is None:
                    if change := self.changed(full=True):
                        self.abort("stale", change)
            except BaseException as exc:  # Also a signal. Nothing may outlive the run.
                self.observer = None  # It may be what failed, and must not stop the reaping.
                self.abort("interrupted", type(exc).__name__)
                raise
            finally:
                self.drain()
                self.clean()
        self.check_writes(before)
        self.run_ended = self.clock()
        return self.report()

    def loop(self):
        stat_interval = 0.25 if (self.clock is time.monotonic and self.poll >= 0.02) else 0.0
        last_stat = self.clock() - stat_interval
        while self.pending or self.running:
            self.collect()
            if self.cancel.is_set():
                return self.abort("cancelled", "Cancelled")
            now = self.clock()
            if now - last_stat >= stat_interval:
                last_stat = now
                if change := self.changed(full=False):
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
        for job_id in list(self.wait_started):
            self._finish_wait(job_id)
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
                    record.update(status="invalid", cases=None, outputs=None, coverage_lines=None,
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
            self._finish_wait(name)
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
                self._finish_wait(job.id)
                self.start(job)
                self.overtaken.update(passed)
                continue
            if self.reasons.get(job.id) != reason:
                self._finish_wait(job.id)
                self.reasons[job.id] = reason
                self.wait_started[job.id] = (reason, self.clock())
                self.note("waiting", job.id, reason)
            if here:
                # Another checkout may hold a device for long, so only a wait for our own jobs counts.
                passed.append(job.id)
                if self.overtaken[job.id] >= self.patience:
                    return
            elif self.wait_limit is not None \
                    and self.clock() - self.waits.setdefault(job.id, self.clock()) >= self.wait_limit:
                self._finish_wait(job.id)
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
            for fname in self.expected.pop(path):
                self.expected_digests.pop(fname, None)
            self.watched_dirs.pop(path, None)
        env = {**self.env, "TMPDIR": f"{folder}/tmp/", "TMP": f"{folder}/tmp", "TEMP": f"{folder}/tmp",
               "JOB_RESULTS": f"{folder}/results"}
        command = _expand_command(job.command, folder)
        began, clock = time.time() - 1, self.clock()
        request = self.requests.pop(job.id)
        with (folder / "output.log").open("wb") as log:
            try:
                process = subprocess.Popen(["/bin/sh", "-c", GATE, job.id, *command], cwd=self.root / job.cwd,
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

    def _poll_child(self, active):
        """Non-blocking poll that also captures kernel ru_maxrss via os.wait4 when the child exits."""
        if active.process.returncode is not None:
            return active.process.returncode
        if hasattr(os, "wait4"):
            try:
                pid, status, rusage = os.wait4(active.process.pid, os.WNOHANG)
            except ChildProcessError:
                return active.process.poll()
            if pid == 0:
                return None
            code = os.waitstatus_to_exitcode(status)
            active.process.returncode = code
            rss = rusage.ru_maxrss if sys.platform == "darwin" else rusage.ru_maxrss * 1024
            active.record_rss(rss)
            return code
        return active.process.poll()

    def collect(self):
        sampled_any = False
        for name, active in list(self.running.items()):
            if self._poll_child(active) is None:
                if self.observe(active):
                    sampled_any = True
                if (active.job.kind == "test" and active.nested.seen
                        and not (active.job.resources and active.job.resources.nested_workers)):
                    found = ", ".join(sorted(set(active.nested.seen.values())))
                    self.end(name, [f"Started a build of its own: {found}"])
                continue
            self.end(name)
        if sampled_any and self.running:
            concurrent_rss = sum(active.current_rss_bytes for active in self.running.values())
            if concurrent_rss > self.run_peak_rss_bytes:
                self.run_peak_rss_bytes = concurrent_rss

    def observe(self, active):
        elapsed = self.clock() - active.observed
        due = (not active.sampled and elapsed >= FIRST_SAMPLE_SECONDS) or elapsed >= OBSERVE_SECONDS
        if not due:
            return False
        active.observed = self.clock()
        active.sampled = True
        rss = active.nested.observe(active.process.pid)
        active.record_rss(rss)
        return True

    def end(self, name, problems=()):
        """Reap the whole group before looking at what it left, so that nothing still writes."""
        active, job = self.running[name], self.known[name]
        if active.process.returncode is None and active.nested.supported:
            rss = active.nested.observe(active.process.pid)
            active.record_rss(rss)
        cleanup.stop_group(active.process)
        active.request.release()
        del self.running[name]
        if active.peak_rss_bytes > self.run_peak_rss_bytes:
            self.run_peak_rss_bytes = active.peak_rss_bytes
        code = active.process.returncode
        problems = [*problems, *([f"Exit code {code}"] if code else [])]
        cases = None
        coverage_lines = None
        observed_flavor = None
        if job.evidence.source == "trx":
            res_dir = active.folder / "results"
            cases, found = model.read_cases(res_dir, job.evidence, active.began)
            problems += found
            trx_files = [p for p in sorted(res_dir.rglob("*.trx"))
                         if not results.is_attachment_mirror(p.relative_to(res_dir))]
            expected_flavor = native_flavor.expected_flavor_for_check({
                "native_mode": job.configuration.native_mode,
                "features": job.configuration.features,
            }) if job.configuration.native_mode else None
            if len(trx_files) == 1:
                observed_flavor = native_flavor.inspect_trx_files(
                    trx_files,
                    expected_assembly=job.evidence.suite,
                    expected_mode=job.configuration.native_mode,
                    repo_root=self.root,
                )
                if expected_flavor is not None:
                    suite_key = job.evidence.suite or name
                    problems.extend(observed_flavor.get("problems") or ())
                    problems.extend(native_flavor.verify_suite_flavors(
                        {suite_key: observed_flavor},
                        {suite_key: expected_flavor},
                        [suite_key],
                        expected_modes={suite_key: job.configuration.native_mode},
                    ))
            elif expected_flavor is not None and not found:
                problems.append(
                    f"Missing single TRX for native flavor verification of {name} (expected {expected_flavor!r})"
                )
            problems = list(dict.fromkeys(problems))
            if job.evidence.coverage:
                coverage_lines, cov_problems = model.read_coverage(
                    res_dir, active.began, repo_root=self.root)
                problems += cov_problems
        outputs = {}
        for path in job.outputs:
            # Declared outputs are read directly (never skipped by self.written).
            if files := model.files_of(self.root, path):
                outputs[path] = digest(self.root, files)
            else:
                problems.append(f"Declared output {path} is missing")
        for path in [path for each in self.started for path in self.known[each].written if each not in self.running]:
            if path not in self.sources and any(self.places.overlap(path, mine) for mine in job.written):
                self._capture_expected(path, read_content=True)
        rss_val = active.peak_rss_bytes if (active.peak_rss_bytes > 0 or active.nested.supported) else None
        full_text = active.log.read_text(encoding="utf-8", errors="replace")
        self.finish(name, "failed" if problems else "passed", problems, exit=code, cases=cases, outputs=outputs,
                    coverage_lines=coverage_lines, native_flavor=observed_flavor, began=active.clock, ended=self.clock(),
                    peak_rss_bytes=rss_val, nested_builds=active.nested.summary(),
                    log=full_text[-2000:], full_log=full_text)

    def finish(self, name, status, problems, **details):
        job = self.known[name]
        self.records[name] = {
            "job": name, "kind": job.kind, "job_class": job.job_class, "status": status,
            "problems": list(problems), "cases": None, "outputs": None, "coverage_lines": None,
            "peak_rss_bytes": None, "cleanup_owner": job.cleanup_owner, **details,
        }
        self.note("finished", name, status)

    # -- files ----------------------------------------------------------------------------

    def files(self, path):
        """What a job writes inside a source folder is no input, but everything else there is."""
        return model.files_of(self.root, path, self.written if path in self.sources else ())

    def changed(self, *, full=False):
        """The first input, or finished output, that is no longer what the jobs used.

        On fast polls (`full=False`), avoids directory re-walks when directory stats are unchanged
        and performs zero file content reads when file stats are unchanged. On `full=True` (end of
        run), re-walks and verifies SHA-256 content digests against the start-of-run snapshot.
        """
        for path, before in list(self.expected.items()):
            skip = self.written if path in self.sources else ()
            need_walk = full
            if not need_walk:
                tracked_dirs = self.watched_dirs.get(path, {})
                for rel_dir, before_dir in tracked_dirs.items():
                    target = self.root / rel_dir if rel_dir else self.root
                    if _stat_tuple(target) != before_dir:
                        need_walk = True
                        break
            if need_walk:
                folders = dir_signatures(self.root, path, skip)  # Before the walk, as in _capture_expected.
                found_files = self.files(path)
                self.poll_metrics["walks"] += 1
                now = signature(self.root, found_files)
                self.poll_metrics["stat_checks"] += len(now)
                if now != before:
                    names = sorted(name for name in now.keys() | before.keys() if now.get(name) != before.get(name))
                    return f"{names[0]} changed during the run"
                # Refresh dir stats if only a skipped output dir inside a watched folder changed.
                self.watched_dirs[path] = folders
            else:
                for name, before_stat in before.items():
                    self.poll_metrics["stat_checks"] += 1
                    if _stat_tuple(self.root / name) != before_stat:
                        return f"{name} changed during the run"
            if full:
                for name in sorted(before):
                    expected_hash = self.expected_digests.get(name)
                    if expected_hash is None:
                        continue
                    self.poll_metrics["content_reads"] += 1
                    try:
                        actual_hash = file_digest(self.root, name)
                    except OSError:
                        return f"{name} changed during the run"
                    if actual_hash != expected_hash:
                        return f"{name} changed during the run"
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

    def _longest_chain_seconds(self):
        """Actual critical path (longest dependency chain duration) across executed jobs."""
        if self.outcome == "refused":
            return 0.0
        memo = {}
        visiting = set()

        def depth(name):
            if name in memo:
                return memo[name]
            if name in visiting:
                return 0.0
            visiting.add(name)
            rec = self.records.get(name, {})
            dur = (rec["ended"] - rec["began"]) if ("began" in rec and "ended" in rec) else 0.0
            dep_max = max((depth(dep) for dep in self.known[name].depends if dep in self.known), default=0.0)
            visiting.discard(name)
            memo[name] = dur + dep_max
            return memo[name]
        return round(max((depth(name) for name in self.known), default=0.0), 4)

    def _merged_coverage(self):
        merged = {}
        has_any = False
        for record in self.records.values():
            cov = record.get("coverage_lines")
            if cov is not None:
                has_any = True
                for asm, lines in cov.items():
                    merged.setdefault(asm, set()).update(lines)
        if not has_any:
            return None
        return {asm: sorted(lines) for asm, lines in sorted(merged.items())}

    def report(self):
        """The run passed only when every job did and nothing else went wrong."""
        if self.outcome is None:
            done = len(self.records) == len(self.jobs) and all(
                record["status"] == "passed" for record in self.records.values())
            self.outcome = "passed" if done and self.jobs and not self.problems else "failed"
        job_peaks = [r["peak_rss_bytes"] for r in self.records.values() if r.get("peak_rss_bytes") is not None]
        max_job_peak = max(job_peaks) if job_peaks else None
        run_peak = self.run_peak_rss_bytes if (self.run_peak_rss_bytes > 0 or job_peaks) else None
        wall = round(self.run_ended - self.run_started, 4) if (
            self.run_started is not None and self.run_ended is not None) else 0.0
        return {
            "outcome": self.outcome,
            "problems": self.problems,
            "source": getattr(self, "source", None),
            "workers": self.limits.workers,
            "wall_seconds": wall,
            "longest_chain_seconds": self._longest_chain_seconds(),
            "blocked_seconds": {k: round(v, 4) for k, v in sorted(self.blocked_seconds.items())},
            "peak_rss_bytes": run_peak,
            "peak_memory_mb": round(run_peak / (1024 * 1024), 2) if run_peak is not None else None,
            "max_job_peak_rss_bytes": max_job_peak,
            "process_monitoring": processes.capabilities(),
            "poll_metrics": dict(self.poll_metrics),
            "coverage_lines": self._merged_coverage(),
            "jobs": self.records,
            "events": self.events,
            "alone": {job.id: reason for job in self.jobs if (reason := self.alone(job))},
        }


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
        c1, c2 = first.get("coverage_lines"), second.get("coverage_lines")
        if (c1 is None) != (c2 is None):
            problems.append(f"{name}: coverage_lines present in only one run")
        elif c1 is not None:
            for asm in sorted(set(c1) | set(c2)):
                s1, s2 = set(c1.get(asm, ())), set(c2.get(asm, ()))
                if s1 != s2:
                    missing = sorted(s1 - s2)
                    extra = sorted(s2 - s1)
                    problems.append(
                        f"{name}: coverage lines for {asm} differ "
                        f"(missing={len(missing)}, extra={len(extra)})"
                    )
    return problems
