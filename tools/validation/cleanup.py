"""Give each validation run its own Rust output and delete exactly that when it ends.

`native/target` is a symlink. Builds point it at a kept root, gates at a disposable one, so
the many MSBuild files and tests that use the fixed path need no changes. Only paths recorded
in a run's manifest are ever deleted. See doc/build-improvement/dx1-1.plan.md.
"""

import sys

if sys.version_info < (3, 12):  # Before the imports, some of which are newer than macOS's Python 3.9.
    sys.exit("[rust-run] STOPPED: python3 must be 3.12 or newer, this one is %d.%d" % sys.version_info[:2])

import argparse
from contextlib import contextmanager
import fcntl
import json
import os
from pathlib import Path
import platform
import re
import shutil
import signal
import stat
import subprocess
import tempfile
import time
import tomllib
import uuid

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import developer_cache

ROOT = Path(__file__).resolve().parents[2]
LINKS = {"native": "native/target", "m6b": "samples/Ravia.Samples.M6b/rust/target"}
CARGO_ENV = ("CARGO_TARGET_DIR", "RAVIA_CARGO_TARGET_DIR", "CARGO_BUILD_TARGET_DIR",
             "CARGO_BUILD_BUILD_DIR")
DEV_CACHE_ENV = ("RAVIA_DEV_CACHE", "RAVIA_DEV_CACHE_GRANT", "RAVIA_DEV_CACHE_SCRATCH",
                 "RAVIA_DEV_CACHE_STAGED_FILE", "RAVIA_DEV_CACHE_MAX_BYTES", "RAVIA_DEV_CACHE_RID")
DEV_CACHE_SCOPES = ("none", "engine", "crate", "quick")
DELIVERABLES = {"pack": "artifacts/nuget"}
RUN_ID = re.compile(r"[0-9a-f]{8}")
WATCHED = (signal.SIGINT, signal.SIGTERM, signal.SIGHUP, signal.SIGQUIT)
SAMPLE_SECONDS = 10
GRACE_SECONDS = 10


def _host_rid():
    system = platform.system().lower()
    machine = platform.machine().lower()
    os_part = "osx" if system == "darwin" else ("win" if system.startswith("win") else "linux")
    arch_part = "arm64" if machine in ("arm64", "aarch64") else "x64"
    return f"{os_part}-{arch_part}"


def _clear_dir_contents(folder):
    if not folder.is_dir():
        return
    for child in folder.iterdir():
        if child.is_dir() and not child.is_symlink():
            shutil.rmtree(child)
        else:
            child.unlink()


def _read_quick_staged(path):
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return False, "unused", []
    if not isinstance(data, dict):
        return False, "unused", []
    return bool(data.get("used")), str(data.get("status") or "unused"), list(data.get("staged") or ())


class Stop(Exception):
    """The run cannot start or finish safely. Nothing unowned was changed."""


class Interrupted(BaseException):
    def __init__(self, number):
        super().__init__(number)
        self.number = number


class Signals:
    """Turns the first signal into one Interrupted, raised only while that is safe.

    A later signal does nothing, so it cannot cut the cleanup short. One that arrives while the
    command is being started waits until the runner knows which process to stop.
    """

    def __init__(self):
        self.number = None
        self.safe = True
        # `nohup` starts a command with SIGHUP ignored, and a shell does so with SIGINT for a
        # background job. Those stay ignored.
        self.previous = {number: signal.signal(number, self.receive) for number in WATCHED
                         if signal.getsignal(number) != signal.SIG_IGN}

    def receive(self, number, _):
        if self.number is None:
            self.number = number
            if self.safe:
                raise Interrupted(number)

    def hold(self):
        self.safe = False

    def release(self):
        self.safe = True
        if self.number is not None:
            raise Interrupted(self.number)

    def restore(self):
        for number, action in self.previous.items():
            signal.signal(number, action)


def say(text):
    try:
        print(f"[rust-run] {text}", file=sys.stderr, flush=True)
    except (OSError, ValueError):  # Nobody reads the messages. That must not fail a gate.
        sys.stderr = open(os.devnull, "w", encoding="utf-8")


def disk(path):
    """Allocated bytes, or None when the sample could not be completed."""
    if not path.is_dir():
        return 0
    result = subprocess.run(["du", "-sk", str(path)], stdout=subprocess.PIPE,
                            stderr=subprocess.DEVNULL, text=True)
    return None if result.returncode else int(result.stdout.split()[0]) * 1024


def started(pid):
    """Start time identifies a process even after its number is reused. `ps` prints local time."""
    result = subprocess.run(["ps", "-o", "lstart=", "-p", str(pid)], capture_output=True,
                            text=True, env=dict(os.environ, LC_ALL="C", TZ="UTC"))
    return result.stdout.strip() or None


def group_alive(group):
    try:
        os.killpg(group, 0)
    except ProcessLookupError:
        return False
    except PermissionError:
        pass  # macOS also reports this for a group holding only zombies. Assume alive.
    return True


def users_of(paths):
    """Processes with a file or working directory under these paths. None if that is unknown.

    Names only. A command line can hold secrets.
    """
    # In the C locale lsof escapes accented letters, and the paths would never match.
    language = "en_US.UTF-8" if sys.platform == "darwin" else "C.UTF-8"
    try:
        result = subprocess.run(["lsof", "-w", "-n", "-P", "-Fpcn", "-u", str(os.getuid())],
                                capture_output=True, text=True, errors="replace",
                                env=dict(os.environ, LC_ALL=language))
    except FileNotFoundError:
        return None
    if not result.stdout:
        return None
    prefixes = tuple(f"n{p}" for p in paths)
    found, pid, name = {}, None, None
    for line in result.stdout.splitlines():
        if line.startswith("p"):
            pid = line[1:]
        elif line.startswith("c"):
            name = line[1:]
        elif line.startswith(prefixes):
            found[pid] = f"{name} ({pid})"
    return list(found.values())


def settled(path):
    """Users of the path that are still there after a grace period."""
    deadline = time.monotonic() + GRACE_SECONDS
    while users := users_of([path]):
        if time.monotonic() >= deadline:
            return users
        time.sleep(0.5)
    return []


class Workspace:
    """All paths of one worktree that the runner may create, switch or delete."""

    def __init__(self, root=ROOT, temp=None):
        self.root = Path(root).resolve()
        self.runs = self.root / "artifacts/rust-runs"
        self.kept = self.root / "artifacts/rust-kept"
        # Short on purpose. Unix socket paths, which .NET puts in TMPDIR, are limited to 104 bytes.
        self.temp = Path(temp or "/tmp").resolve()

    def owned(self, run):
        """The only two directories a run may own, derived from its ID and never from a file."""
        if not RUN_ID.fullmatch(run):
            raise Stop(f"Refusing run ID {run!r}")
        return [self.runs / run, self.temp / f"ravia-run-{run}"]

    def new_id(self):
        """An ID whose directories do not exist, because the run will delete them."""
        while True:
            run = uuid.uuid4().hex[:8]
            if not any(os.path.lexists(p) for p in [*self.owned(run), self.manifest(run)]):
                return run

    def check_machine(self):
        for tool in ("ps", "lsof"):
            if shutil.which(tool) is None:
                raise Stop(f"`{tool}` is missing. Without it, live runs cannot be told from abandoned ones.")
        for folder in (self.runs.parent, self.runs, self.kept):
            if folder.is_symlink():
                raise Stop(f"{folder.relative_to(self.root)} is a link, so its contents may not be ours to delete")

    def manifest(self, run):
        return self.runs / f"{run}.json"

    def write(self, record):
        path = self.manifest(record["id"])
        draft = path.with_suffix(".tmp")
        draft.write_text(json.dumps(record, indent=2))
        os.replace(draft, path)

    # -- deletion -------------------------------------------------------------------------

    def delete(self, record):
        """Delete a run's directories. Returns the paths that are still there."""
        paths = self.owned(record["id"])
        if record.get("paths") != [str(p) for p in paths]:
            raise Stop(f"Manifest {record['id']} names paths that this run cannot own.\n"
                       "  If this checkout was moved after a crash, delete that manifest and the folder of the "
                       f"same name in {self.runs}, once nothing uses them.")
        for path in paths:
            if path.parent.resolve() != path.parent:
                raise Stop(f"{path.parent} is reached through a link")
            try:
                info = path.lstat()
            except FileNotFoundError:
                continue
            if not stat.S_ISDIR(info.st_mode) or info.st_uid != os.getuid():
                raise Stop(f"{path} is not a directory owned by this user")
            shutil.rmtree(path, onexc=self._retry)
        return [p for p in paths if os.path.lexists(p)]

    @staticmethod
    def _retry(function, path, error):
        """Read-only directories are common in caches. Anything else is reported by the caller."""
        if isinstance(error, FileNotFoundError):
            return
        try:
            os.chmod(os.path.dirname(path), 0o700)
            if os.path.isdir(path) and not os.path.islink(path):
                os.chmod(path, 0o700)
                shutil.rmtree(path, ignore_errors=True)
            else:
                os.unlink(path)
        except OSError as exc:
            say(f"Could not delete {path}: {exc.strerror}")

    def staged(self, since):
        """Native binaries that this run copied into project outputs. Managed outputs stay warm."""
        found = []
        for top in ("src", "samples", "tests"):
            for kind in ("bin", "obj"):
                for output in (self.root / top).glob(f"*/{kind}"):
                    if output.is_symlink():
                        continue
                    for folder, names, files in os.walk(output):
                        # Packaged apps are publish outputs and keep the libraries inside them.
                        names[:] = [n for n in names if not n.endswith(".app")]
                        rust = "ravia-rust" in Path(folder).parts
                        for name in [n for n in names if n.endswith(".xcframework")]:
                            if rust or name == "ravia_native.xcframework":
                                names.remove(name)
                                found.append(Path(folder, name))
                        for name in files:
                            library = name.endswith((".dylib", ".so", ".a"))
                            if library and (rust or name.startswith("libravia_native.")):
                                found.append(Path(folder, name))
        # Copies keep the source's modification time, so only the change time shows who wrote them.
        return [p for p in found if p.lstat().st_ctime >= since]

    def delete_staged(self, record):
        files = self.staged(record["since"])
        for path in files:
            shutil.rmtree(path) if path.is_dir() else path.unlink()
        return len(files)

    # -- links ----------------------------------------------------------------------------

    def check_links(self):
        """A link must be ours. A real directory was made outside the runner, so stop."""
        for name, relative in LINKS.items():
            path = self.root / relative
            if not os.path.lexists(path):
                continue
            if not path.is_symlink():
                raise Stop(f"{relative} is a real directory that no run owns.\n"
                           "  Run `make rust-adopt` to move it into the kept build root. "
                           "Nothing is deleted.")
            target = Path(os.path.normpath(path.parent / os.readlink(path)))
            ours = target == self.kept / name or (
                target.name == name and target.parent.parent == self.runs
                and RUN_ID.fullmatch(target.parent.name))
            if not ours:
                raise Stop(f"{relative} links to a location the runner does not manage")

    def point_links(self, base):
        for name, relative in LINKS.items():
            path = self.root / relative
            if not path.parent.is_dir():
                continue
            if os.path.lexists(path) and not path.is_symlink():
                raise Stop(f"{relative} became a real directory during the run")
            (base / name).mkdir(parents=True, exist_ok=True)
            draft = path.with_name(f"{path.name}.{os.getpid()}.link")
            # Relative, so that a moved checkout keeps working.
            draft.symlink_to(os.path.relpath(base / name, path.parent), target_is_directory=True)
            os.replace(draft, path)

    def adopt(self):
        for name, relative in LINKS.items():
            path = self.root / relative
            if path.is_symlink() or not path.exists():
                continue
            kept = self.kept / name
            if kept.is_dir() and any(kept.iterdir()):
                raise Stop(f"Both {relative} and {kept} hold builds. Keep one and retry.")
            if users_of([path]) != []:
                raise Stop(f"{relative} is in use, or that could not be checked")
            self.kept.mkdir(parents=True, exist_ok=True)
            if kept.is_dir():
                kept.rmdir()
            os.rename(path, kept)
            say(f"Moved {relative} to {kept.relative_to(self.root)}")

    # -- lifecycle ------------------------------------------------------------------------

    def alive(self, record):
        """True when any sign of life remains, including when it cannot be ruled out."""
        for key in ("owner", "child"):
            process = record.get(key)
            if process and process["started"] and started(process["pid"]) == process["started"]:
                return True
        if record.get("child") and group_alive(record["child"]["pid"]):
            return True
        # Children that started their own session are outside the group.
        return users_of(self.owned(record["id"])) != []

    def recover(self):
        """Call with the lock held. Delete runs that ended without cleaning up."""
        for path in sorted(self.runs.glob("*.json")):
            try:
                record = json.loads(path.read_text())
                if record["id"] != path.stem:
                    raise ValueError("ID does not match its file")
            except (ValueError, KeyError, TypeError) as exc:
                raise Stop(f"Unreadable manifest {path}: {exc}. Left untouched.") from exc
            if self.alive(record):
                users = users_of(self.owned(record["id"]))
                raise Stop(f"Run {record['id']} ({record.get('command')}) still has live processes"
                           f"{': ' + ', '.join(users) if users else ''}.\n"
                           "  Wait for them to end, or stop them, then retry.")
            try:
                left = self.delete(record)
                if not record.get("keep") and "since" in record:
                    self.delete_staged(record)
            except OSError as exc:
                raise Stop(f"Abandoned run {record['id']} could not be cleaned: {exc}") from exc
            if left:
                raise Stop(f"Abandoned run {record['id']} could not be deleted: {left}")
            path.unlink()
            say(f"Removed abandoned run {record['id']}")

    def inside(self, run):
        """Whether this process belongs to a live run of this worktree."""
        if not run or not RUN_ID.fullmatch(run):
            return False
        try:
            owner = json.loads(self.manifest(run).read_text())["owner"]
            return bool(owner["started"]) and started(owner["pid"]) == owner["started"]
        except (OSError, ValueError, KeyError, TypeError):
            return False

    def shared_inside(self, run):
        """Whether `run` is a live shared disposable gate session owned by this worktree."""
        if not self.inside(run):
            return False
        try:
            record = json.loads(self.manifest(run).read_text())
        except (OSError, ValueError, TypeError):
            return False
        return bool(record.get("shared")) and not bool(record.get("keep"))


def check_cargo_config(root, env):
    """A configured target directory would send output where cleanup cannot see it."""
    home = Path(env.get("CARGO_HOME") or Path.home() / ".cargo")
    crates = [root / Path(relative).parent for relative in LINKS.values()]
    folders = {home, *(p / ".cargo" for crate in crates for p in (crate, *crate.parents))}
    for folder in folders:
        for name in ("config", "config.toml"):
            path = folder / name
            if path.is_file():
                config = tomllib.loads(path.read_text())
                build = config.get("build", {})
                if "target-dir" in build or "build-dir" in build or "include" in config:
                    raise Stop(f"{path} can redirect Cargo output, so cleanup could miss it")


def supply_macos_wrapper(root, env):
    """Every run compiles from cold, where Xcode can link proc macros that Cargo then fails to load."""
    if sys.platform != "darwin":
        return
    # Keep MACOSX_DEPLOYMENT_TARGET identical between outer cleanup.py cache keys and inner Makefile builds.
    env.setdefault("MACOSX_DEPLOYMENT_TARGET", "13.0")
    wrapper = root / "tools/ravia-macos-rustc.sh"
    if not wrapper.exists() or {"RUSTC_WRAPPER", "CARGO_BUILD_RUSTC_WRAPPER"} & env.keys():
        return
    # The script leaves configured wrappers alone. Make has the same rule for commands outside this runner.
    check = subprocess.run([wrapper, "--check-config"], cwd=root, env=env, capture_output=True, text=True)
    if check.stdout.strip() == "default":
        env["RUSTC_WRAPPER"] = str(wrapper)


def lock(space, label, parent=None):
    space.check_machine()
    space.runs.mkdir(parents=True, exist_ok=True)
    # Not inherited by children: compiler servers and Gradle daemons outlive the run.
    handle = open(space.runs / "lock", "a+", encoding="utf-8")
    try:
        fcntl.flock(handle, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except BlockingIOError:
        # The caller did not recognise its own parent. Waiting for it would never end.
        if parent and RUN_ID.fullmatch(parent) and space.manifest(parent).exists():
            handle.close()
            raise Stop(f"This command was started by run {parent}, which could not be confirmed as alive")
        handle.seek(0)
        say(f"Waiting for another run in this worktree: {handle.read().strip() or 'unknown'}")
        fcntl.flock(handle, fcntl.LOCK_EX)
    handle.seek(0)
    handle.truncate()
    handle.write(label)
    handle.flush()
    return handle


def stop_group(process):
    try:
        os.killpg(process.pid, signal.SIGTERM)
        deadline = time.monotonic() + GRACE_SECONDS
        while time.monotonic() < deadline:
            process.poll()
            os.killpg(process.pid, 0)
            time.sleep(0.1)
        os.killpg(process.pid, signal.SIGKILL)
    except (ProcessLookupError, PermissionError):
        pass
    process.wait()


def wait(process, sample):
    due = time.monotonic() + SAMPLE_SECONDS
    while True:
        try:
            status = process.wait(timeout=1)
            return status if status >= 0 else 128 - status
        except subprocess.TimeoutExpired:
            if time.monotonic() >= due:
                sample()
                due = time.monotonic() + SAMPLE_SECONDS


def has_files(folder):
    try:
        return any(folder.iterdir())
    except FileNotFoundError:
        return False
    except OSError:
        return True  # Unreadable, so something is there.


def finish(space, record, report, base):
    """Delete what the run made. Returns problems rather than raising, so all steps are tried."""
    problems = []
    # A process outside the group may still write here. With the links restored, its output would
    # land in the kept build, so leave everything in place for the next run to recover.
    users = [] if record["keep"] else settled(base)
    if users:
        report["residual_bytes"] = sum(disk(p) or 0 for p in space.owned(record["id"]))
        return [f"{base} is still used by {', '.join(users)}"]
    for step in ("links", "staged", "roots"):
        try:
            if step == "links":
                space.point_links(space.kept)
            elif step == "staged":
                report["staged_removed"] = 0 if record["keep"] else space.delete_staged(record)
            else:
                before = [disk(p) for p in space.owned(record["id"])]
                left = space.delete(record)
                residual = sum(disk(p) or 0 for p in left)
                report["residual_bytes"] = residual
                if None not in before:
                    report["reclaimed_bytes"] = sum(before) - residual
                if left:
                    problems.append(f"{residual} bytes left in " + ", ".join(map(str, left)))
        except (OSError, Stop) as exc:
            problems.append(f"{step}: {exc}")
    return problems


def _run_inside_shared(space, command, env=None):
    """Run a single check inside an already-open shared wave gate session without re-locking or wiping Cargo."""
    env = dict(os.environ if env is None else env)
    run_id = env.get("RAVIA_RUN_ID", "")
    if not space.shared_inside(run_id):
        raise Stop(f"Cannot reuse shared gate run {run_id!r}: session is not live")
    outer_tmp = space.owned(run_id)[1]
    if not outer_tmp.is_dir():
        raise Stop(f"Shared gate temp directory missing for run {run_id}: {outer_tmp}")
    for key in (*CARGO_ENV, *DEV_CACHE_ENV):
        env.pop(key, None)
    env["RAVIA_DEV_CACHE_BYPASS"] = "1"
    supply_macos_wrapper(space.root, env)
    step_tmp = outer_tmp / f"step-{uuid.uuid4().hex[:8]}"
    step_tmp.mkdir(mode=0o700, exist_ok=True)
    env.update(TMPDIR=f"{step_tmp}/", TMP=str(step_tmp), TEMP=str(step_tmp),
               MSBUILDDISABLENODEREUSE="1")
    signals = Signals()
    process = None
    try:
        signals.hold()
        try:
            process = subprocess.Popen(command, cwd=space.root, env=env, start_new_session=True)
        except OSError as exc:
            say(f"{command[0]}: {exc.strerror}")
            return 127
        signals.release()
        while True:
            try:
                status = process.wait(timeout=1)
                return status if status >= 0 else 128 - status
            except subprocess.TimeoutExpired:
                continue
    except Interrupted as exc:
        return 128 + exc.number
    finally:
        signals.hold()
        if process is not None:
            stop_group(process)
        shutil.rmtree(step_tmp, onexc=space._retry)
        signals.restore()


@contextmanager
def shared_gate_session(root=ROOT, label="keep-results-wave", env=None):
    """Hold one worktree-locked disposable Rust target root across multiple wave checks, deleting it cleanly on exit."""
    space = Workspace(root)
    base_env = dict(os.environ if env is None else env)
    began = time.monotonic()
    handle = lock(space, label, base_env.get("RAVIA_RUN_ID"))
    ident = None
    record = None
    report = None
    paths = None
    session_code = 0
    try:
        space.recover()
        space.check_links()
        for key in (*CARGO_ENV, *DEV_CACHE_ENV):
            base_env.pop(key, None)
        base_env["RAVIA_DEV_CACHE_BYPASS"] = "1"
        check_cargo_config(space.root, base_env)
        supply_macos_wrapper(space.root, base_env)
        ident = space.new_id()
        paths = space.owned(ident)
        record = {
            "id": ident, "command": label, "keep": False, "shared": True, "since": time.time(),
            "paths": [str(p) for p in paths],
            "owner": {"pid": os.getpid(), "started": started(os.getpid())},
        }
        report = {
            "id": ident, "command": label, "keep": False, "shared": True, "exit": 0,
            "peak_bytes": 0, "rust_peak_bytes": 0,
        }
        space.write(record)
        for path in paths:
            path.mkdir(mode=0o700)
        space.point_links(paths[0])
        shared_env = dict(base_env)
        shared_env.update(
            RAVIA_RUN_ID=ident, RAVIA_RUN_SHARED="1", RAVIA_RUN_TMP=str(paths[1]),
            TMPDIR=f"{paths[1]}/", TMP=str(paths[1]), TEMP=str(paths[1]),
            MSBUILDDISABLENODEREUSE="1",
        )
        if sys.platform == "darwin":
            shared_env.setdefault("NUGET_SCRATCH", str(Path(tempfile.gettempdir(), "NuGetScratch")))
        try:
            yield {"run_id": ident, "env": shared_env, "rust_root": paths[0], "tmp_root": paths[1]}
        except BaseException:
            session_code = 1
            raise
        finally:
            sizes = [disk(p) for p in paths]
            if None not in sizes:
                report["peak_bytes"] = max(report["peak_bytes"], sum(sizes))
                report["rust_peak_bytes"] = max(report["rust_peak_bytes"], sizes[0])
            report["rust_built"] = any(has_files(paths[0] / name) for name in LINKS)
            cleaning = time.monotonic()
            problems = finish(space, record, report, paths[0])
            report["cleanup_seconds"] = round(time.monotonic() - cleaning, 2)
            if problems:
                session_code = session_code or 1
                report["problems"] = problems
                record["owner"] = None
                space.write(record)
                say("CLEANUP INCOMPLETE: " + "; ".join(problems))
            else:
                space.manifest(ident).unlink()
            report["exit"] = session_code
            report["seconds"] = round(time.monotonic() - began, 2)
            reports = space.runs / "reports"
            reports.mkdir(exist_ok=True)
            (reports / f"{ident}.json").write_text(json.dumps(report, indent=2))
            say(f"{ident} shared exit={session_code} peak={report['peak_bytes'] / 1e9:.2f}GB "
                f"rust={report['rust_peak_bytes'] / 1e9:.2f}GB "
                f"cleanup={report['cleanup_seconds']}s residual={report.get('residual_bytes', '?')}")
    finally:
        handle.close()


def run(space, command, keep=False, env=None, shared=False, *,
        dev_cache_scope="none", dev_cache_crate="", dev_cache_features="",
        dev_cache_no_default_features=False):
    env = dict(os.environ if env is None else env)
    if not shared and env.get("RAVIA_RUN_SHARED") == "1" and space.shared_inside(env.get("RAVIA_RUN_ID")):
        return _run_inside_shared(space, command, env=env)
    label = " ".join(command[1:]) or command[0]
    began = time.monotonic()
    handle = lock(space, label, env.get("RAVIA_RUN_ID"))
    # Installed after the lock, so waiting for it can still be interrupted normally.
    signals = Signals()
    process = None
    try:
        space.recover()
        space.check_links()
        for key in CARGO_ENV:
            env.pop(key, None)
        check_cargo_config(space.root, env)
        supply_macos_wrapper(space.root, env)
        dev_eligible = (
            dev_cache_scope in ("engine", "crate", "quick")
            and not keep
            and not shared
            and env.get("RAVIA_DEV_CACHE_BYPASS") != "1"
        )
        dev_max_bytes = developer_cache.DEFAULT_MAX_BYTES
        dev_prep = None
        dev_staged = []
        dev_used = False
        dev_status = "bypass"
        dev_env = dict(env)
        if dev_eligible:
            try:
                dev_max_bytes = developer_cache.max_bytes_from_env(env)
                if dev_cache_scope != "quick":
                    for note in developer_cache.recover(space.root):
                        say(f"dev-cache recover: {note}")
            except (developer_cache.UnsafeStoreError, ValueError) as exc:
                raise Stop(str(exc)) from exc
            except Exception as exc:
                say(f"dev-cache recover skipped (using disposable build): {exc}")
                dev_eligible = False
        for key in DEV_CACHE_ENV:
            env.pop(key, None)
            dev_env.pop(key, None)
        if not dev_eligible:
            env["RAVIA_DEV_CACHE_BYPASS"] = "1"
        ident = space.new_id()
        paths = space.owned(ident)
        base = space.kept if keep else paths[0]
        record = {"id": ident, "command": label, "keep": keep, "shared": bool(shared and not keep), "since": time.time(),
                  "paths": [str(p) for p in paths],
                  "owner": {"pid": os.getpid(), "started": started(os.getpid())}}
        report = {"id": ident, "command": label, "keep": keep, "shared": bool(shared and not keep), "exit": 1,
                  "peak_bytes": 0, "rust_peak_bytes": 0, "dev_cache_status": dev_status}
        quick_staged_file = paths[1] / "dev-cache-staged.json"

        def sample():
            sizes = [disk(p) for p in paths]
            if None not in sizes:
                report["peak_bytes"] = max(report["peak_bytes"], sum(sizes))
                report["rust_peak_bytes"] = max(report["rust_peak_bytes"], sizes[0])

        code = 1
        problems = []
        signals.hold()
        space.write(record)
        try:
            for path in paths:
                path.mkdir(mode=0o700)
            space.point_links(base)
            scratch_native = base / "native"
            if dev_eligible:
                try:
                    if dev_cache_scope == "engine":
                        dev_used = True
                        dev_prep = developer_cache.prepare_engine(
                            space.root, ident, scratch_native, rid=_host_rid(), profile="debug",
                            env=dev_env, max_bytes=dev_max_bytes,
                        )
                        if dev_prep.get("schema_incompatible"):
                            say(f"dev-cache disabled ({dev_prep.get('reason')}): run `make clean-dev-cache` to reset")
                        dev_status = "bypass" if dev_prep.get("bypass") else ("hit" if dev_prep.get("hit") else "miss")
                        env["RAVIA_DEV_CACHE_BYPASS"] = "1"
                    elif dev_cache_scope == "crate":
                        dev_used = True
                        feats = tuple(p for p in re.split(r"[,\s]+", dev_cache_features.strip()) if p)
                        dev_prep = developer_cache.prepare_crate(
                            space.root, ident, scratch_native, crate=dev_cache_crate, profile="debug",
                            features=feats, no_default_features=bool(dev_cache_no_default_features),
                            env=dev_env, max_bytes=dev_max_bytes,
                        )
                        if dev_prep.get("schema_incompatible"):
                            say(f"dev-cache disabled ({dev_prep.get('reason')}): run `make clean-dev-cache` to reset")
                        dev_status = ("bypass" if dev_prep.get("bypass")
                                      else (dev_prep.get("reason", "hit") if dev_prep.get("hit") else "miss"))
                        env["RAVIA_DEV_CACHE_BYPASS"] = "1"
                    elif dev_cache_scope == "quick":
                        if dev_max_bytes == 0:
                            dev_used = True
                            developer_cache.recover(space.root)
                            developer_cache.enforce_budget(space.root, 0)
                            dev_status = "bypass"
                            env["RAVIA_DEV_CACHE_BYPASS"] = "1"
                        else:
                            dev_status = "unused"
                            env.update(
                                RAVIA_DEV_CACHE_GRANT=f"{ident}:quick",
                                RAVIA_DEV_CACHE_SCRATCH=str(scratch_native),
                                RAVIA_DEV_CACHE_STAGED_FILE=str(quick_staged_file),
                                RAVIA_DEV_CACHE_MAX_BYTES=str(dev_max_bytes),
                                RAVIA_DEV_CACHE_RID=_host_rid(),
                            )
                except developer_cache.UnsafeStoreError as exc:
                    raise Stop(str(exc)) from exc
                except Exception as exc:
                    say(f"dev-cache prepare skipped (treating as miss): {exc}")
                    try:
                        _clear_dir_contents(scratch_native)
                    except OSError as clear_exc:
                        raise Stop(f"failed to clear partial dev-cache scratch: {clear_exc}") from clear_exc
                    dev_prep = None
                    dev_status = "miss"
                    env["RAVIA_DEV_CACHE_BYPASS"] = "1"
            env.update(RAVIA_RUN_ID=ident, RAVIA_RUN_TMP=str(paths[1]),
                       TMPDIR=f"{paths[1]}/", TMP=str(paths[1]), TEMP=str(paths[1]),
                       # Another worktree must never build on a node that ends with this run.
                       MSBUILDDISABLENODEREUSE="1")
            if shared and not keep:
                env["RAVIA_RUN_SHARED"] = "1"
            else:
                env.pop("RAVIA_RUN_SHARED", None)
            if sys.platform == "darwin":
                # Its locks guard the package cache, which all worktrees share.
                env.setdefault("NUGET_SCRATCH", str(Path(tempfile.gettempdir(), "NuGetScratch")))
            try:
                process = subprocess.Popen(command, cwd=space.root, env=env, start_new_session=True)
            except OSError as exc:
                say(f"{command[0]}: {exc.strerror}")
                code = 127
            else:
                record["child"] = {"pid": process.pid, "started": started(process.pid)}
                space.write(record)
                signals.release()
                code = wait(process, sample)
                signals.hold()
        except Interrupted as exc:
            code = 128 + exc.number
        except (OSError, Stop) as exc:
            problems.append(str(exc))
        finally:
            signals.hold()
            if process is not None:
                stop_group(process)
            sample()
            if dev_eligible:
                try:
                    if dev_cache_scope == "quick":
                        q_used, q_status, q_staged = _read_quick_staged(quick_staged_file)
                        dev_used = dev_used or q_used
                        if q_used:
                            dev_status = q_status
                        dev_staged.extend(q_staged)
                    elif code == 0 and not problems and settled(base) == []:
                        scratch_native = base / "native"
                        if dev_cache_scope == "engine" and dev_prep is not None:
                            staged = developer_cache.stage_engine(
                                space.root, ident, dev_prep, scratch_native, env=dev_env, max_bytes=dev_max_bytes,
                            )
                            if staged is not None:
                                dev_staged.append(staged)
                        elif dev_cache_scope == "crate" and dev_prep is not None:
                            staged = developer_cache.stage_crate(
                                space.root, ident, dev_prep, scratch_native, env=dev_env, max_bytes=dev_max_bytes,
                            )
                            if staged is not None:
                                dev_staged.append(staged)
                except developer_cache.UnsafeStoreError as exc:
                    problems.append(f"dev-cache stage: {exc}")
                    dev_status = "aborted"
                    for stage_id in [ident, *(item["run_id"] for item in dev_staged if "run_id" in item)]:
                        try:
                            developer_cache.abort_staging(space.root, stage_id, None)
                        except Exception:
                            pass
                    dev_staged.clear()
                except Exception as exc:
                    say(f"dev-cache stage skipped (preserving command result): {exc}")
                    dev_status = "aborted"
                    for stage_id in [ident, *(item["run_id"] for item in dev_staged if "run_id" in item)]:
                        try:
                            developer_cache.abort_staging(space.root, stage_id, None)
                        except Exception:
                            pass
                    dev_staged.clear()
            report["rust_built"] = not keep and any(has_files(base / name) for name in LINKS)
            cleaning = time.monotonic()
            problems += finish(space, record, report, base)
            report["cleanup_seconds"] = round(time.monotonic() - cleaning, 2)
        if dev_eligible:
            try:
                if code == 0 and not problems and report.get("residual_bytes") == 0:
                    published = 0
                    for item in dev_staged:
                        pub = developer_cache.commit_publish(
                            space.root, item["run_id"], item, max_bytes=dev_max_bytes,
                        )
                        if pub.get("published"):
                            published += 1
                    if published > 0:
                        dev_status = "published"
                else:
                    for item in dev_staged:
                        developer_cache.abort_staging(space.root, item["run_id"], item)
                    if dev_staged:
                        dev_status = "aborted"
                if dev_used:
                    report["dev_cache_retained_bytes"] = developer_cache.stats(space.root)["retained_bytes"]
            except developer_cache.UnsafeStoreError as exc:
                problems.append(f"dev-cache publish: {exc}")
                dev_status = "aborted"
                for item in dev_staged:
                    try:
                        developer_cache.abort_staging(space.root, item["run_id"], item)
                    except Exception:
                        pass
            except Exception as exc:
                say(f"dev-cache publish skipped (preserving command result): {exc}")
                dev_status = "aborted"
                for item in dev_staged:
                    try:
                        developer_cache.abort_staging(space.root, item["run_id"], item)
                    except Exception:
                        pass
                if dev_used:
                    try:
                        report["dev_cache_retained_bytes"] = developer_cache.stats(space.root)["retained_bytes"]
                    except Exception:
                        pass
        report["dev_cache_status"] = dev_status
        if problems:
            code = code or 1
            report["problems"] = problems
            record["owner"] = None  # Finished. The next run may retry the deletion.
            space.write(record)
            say("CLEANUP INCOMPLETE: " + "; ".join(problems))
        else:
            space.manifest(ident).unlink()
        report["exit"] = code
        report["seconds"] = round(time.monotonic() - began, 2)
        report["retained"] = {
            path: disk(space.root / path) for goal, path in DELIVERABLES.items()
            if goal in command and (space.root / path).is_dir()}
        if keep:
            report["retained"][str(space.kept.relative_to(space.root))] = disk(space.kept)
        reports = space.runs / "reports"
        reports.mkdir(exist_ok=True)
        (reports / f"{ident}.json").write_text(json.dumps(report, indent=2))
        dev_tail = (f" dev_cache={dev_status} dev_retained={report['dev_cache_retained_bytes'] / 1e9:.2f}GB"
                    if "dev_cache_retained_bytes" in report else "")
        say(f"{ident} exit={code} peak={report['peak_bytes'] / 1e9:.2f}GB "
            f"rust={report['rust_peak_bytes'] / 1e9:.2f}GB "
            f"cleanup={report['cleanup_seconds']}s residual={report.get('residual_bytes', '?')}{dev_tail}")
        return code
    except Interrupted as exc:
        return 128 + exc.number
    finally:
        signals.restore()
        handle.close()


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=["gate", "keep", "adopt", "recover", "inside", "purge-dev-cache"])
    parser.add_argument("--shared", action="store_true",
                        help="Allow nested cleanup.py calls within this gate run to share its disposable Rust target.")
    parser.add_argument("--dev-cache-scope", choices=DEV_CACHE_SCOPES, default="none",
                        help="Eligible focused developer-cache scope (none, engine, crate, quick).")
    parser.add_argument("--dev-cache-crate", default="",
                        help="Crate name for --dev-cache-scope=crate.")
    parser.add_argument("--dev-cache-features", default="",
                        help="Comma/space-separated features for --dev-cache-scope=crate.")
    parser.add_argument("--dev-cache-no-default-features", action="store_true",
                        help="Pass --no-default-features for --dev-cache-scope=crate.")
    parser.add_argument("command", nargs="*")
    args = parser.parse_args(argv)
    space = Workspace()
    if args.mode == "inside":
        print("yes" if space.inside(os.environ.get("RAVIA_RUN_ID")) else "no")
        return 0
    try:
        if args.mode == "purge-dev-cache":
            def _do_purge():
                try:
                    developer_cache.recover(space.root)
                    res = developer_cache.purge(space.root)
                    say(f"Purged developer cache ({res['removed_entries']} entries, {res['removed_bytes']} bytes)")
                except developer_cache.UnsafeStoreError as exc:
                    raise Stop(str(exc)) from exc
            if space.inside(os.environ.get("RAVIA_RUN_ID")):
                _do_purge()
            else:
                with lock(space, "rust-purge-dev-cache"):
                    space.recover()
                    _do_purge()
            return 0
        if args.mode in ("adopt", "recover"):
            with lock(space, f"rust-{args.mode}"):
                space.recover()
                try:
                    developer_cache.recover(space.root)
                except developer_cache.UnsafeStoreError as exc:
                    raise Stop(str(exc)) from exc
                if args.mode == "adopt":
                    space.adopt()
                    space.check_links()
                    space.point_links(space.kept)
            return 0
        if not args.command:
            parser.error("a command is required")
        if args.shared and args.mode != "gate":
            parser.error("--shared is only supported with gate mode")
        return run(
            space, args.command, keep=args.mode == "keep", shared=args.shared,
            dev_cache_scope=args.dev_cache_scope, dev_cache_crate=args.dev_cache_crate,
            dev_cache_features=args.dev_cache_features,
            dev_cache_no_default_features=args.dev_cache_no_default_features,
        )
    except Stop as exc:
        say(f"STOPPED: {exc}")
        return 1


if __name__ == "__main__":
    sys.exit(main())
