"""Machine-wide reservations for devices and the host, shared by every checkout of one user.

The kernel drops a file lock when its holder dies, so a crash never blocks the next run. A child of
the crashed holder may still use the device, though. Each holder therefore records its child, and a
lock whose recorded child is alive stays unavailable until that child ends.
"""

import fcntl
import hashlib
import json
import os
from pathlib import Path
import re
import uuid

import cleanup

MODES = {"shared": fcntl.LOCK_SH, "exclusive": fcntl.LOCK_EX}
HOST = "host"


def default_folder():
    """Outside every checkout, and not in /tmp, where macOS deletes files that may still be locked."""
    cache = os.environ.get("XDG_CACHE_HOME") or Path.home() / (
        "Library/Caches" if (Path.home() / "Library/Caches").is_dir() else ".cache")
    return Path(cache) / "ravia-reservations"


def process_record(pid):
    return {"pid": pid, "started": cleanup.started(pid)}


def group_in_use(child):
    """Whether the process group of a crashed run still has members."""
    now = cleanup.started(child["pid"])
    if now is not None:
        # The number is not reused while its group has members, so another start time means it is gone.
        return now == child["started"]
    return cleanup.group_alive(child["pid"])


def slug(name):
    return f"{re.sub(r'[^A-Za-z0-9]+', '-', name)[:40]}-{hashlib.sha256(name.encode()).hexdigest()[:10]}"


class Reservations:
    def __init__(self, folder, checkout):
        self.folder = Path(folder)
        self.folder.mkdir(parents=True, exist_ok=True)
        self.checkout = str(checkout)
        self.owner = process_record(os.getpid())

    def request(self, job, wants):
        """wants: resource name -> shared or exclusive."""
        return Request(self, job, dict(sorted(wants.items())))

    def lock(self, name, kind, mode):
        """An open locked file, or None when someone else has it."""
        path = self.folder / f"{slug(name)}.{kind}"
        # Not inherited by children. A compiler server would otherwise keep the lock for hours.
        handle = open(path, "a+", encoding="utf-8")
        try:
            fcntl.flock(handle, MODES[mode] | fcntl.LOCK_NB)
            if os.path.samestat(os.fstat(handle.fileno()), os.stat(path)):
                return handle
        except (BlockingIOError, FileNotFoundError):
            pass  # Held, or deleted meanwhile, when a lock on the old file would protect nothing.
        except BaseException:
            handle.close()
            raise
        handle.close()
        return None

    def holders(self, name):
        """(path, record) of everyone who recorded a hold. The record is None when it is unreadable."""
        found = []
        for path in sorted((self.folder / f"{slug(name)}.holders").glob("*.json")):
            try:
                record = json.loads(path.read_text(encoding="utf-8"))
                record["owner"]["pid"], record["mode"], record["job"], record["checkout"]
            except FileNotFoundError:
                continue
            except (OSError, ValueError, KeyError, TypeError):
                record = None
            found.append((path, record))
        return found


class Request:
    """All of one job's reservations, taken together or not at all."""

    def __init__(self, space, job, wants):
        self.space, self.job, self.wants = space, job, wants
        self.token = uuid.uuid4().hex
        self.locks, self.turns = {}, {}
        self.held, self.reason = False, None
        self.recovered = []

    def attempt(self):
        """Never waits. An exclusive request keeps its turn, so later shared ones let it pass."""
        if self.held:
            return True
        for name, mode in self.wants.items():
            self.reason = self.take(name, mode)
            if self.reason:
                self.drop(self.locks)
                return False
        self.drop(self.turns)
        self.held = True
        self.record(None)
        return True

    def take(self, name, mode):
        """Why this cannot be reserved now, or None."""
        turn = self.turns.get(name) or self.space.lock(name, "turn", mode)
        if turn is None:
            return f"{name} is promised to an exclusive request"
        if mode == "exclusive":
            self.turns[name] = turn  # Kept between attempts. Names are sorted, so no two runs wait in a circle.
        handle = self.space.lock(name, "lock", mode)
        if mode == "shared":
            turn.close()
        if handle is None:
            who = sorted({f"{record['job']} of {record['checkout']}"
                          for _, record in self.space.holders(name) if record})
            return f"{name} is reserved by {', '.join(who) or 'another run'}"
        self.locks[name] = handle
        return self.abandoned(name, mode)

    def abandoned(self, name, mode):
        """Records left by a crashed run. The lock is ours, but its child may still be running."""
        for path, record in self.space.holders(name):
            if record is None:
                return f"{name} has an unreadable record. Delete {path} when nothing uses {name}"
            owner = record["owner"]
            if cleanup.started(owner["pid"]) == owner["started"]:
                continue  # A live holder. The lock itself decides between it and us.
            if record.get("child") and group_in_use(record["child"]):
                if "exclusive" in (mode, record["mode"]):
                    return f"{name} is still used by a child of the crashed run {record['job']} " \
                           f"of {record['checkout']}"
                continue
            path.unlink(missing_ok=True)
            self.recovered.append(name)
        return None

    def record(self, pid):
        """Name the child that uses the resources. Call this before the child does anything."""
        child = process_record(pid) if pid else None
        for name, mode in self.wants.items():
            folder = self.space.folder / f"{slug(name)}.holders"
            folder.mkdir(exist_ok=True)
            draft = folder / f"{self.token}.tmp"
            draft.write_text(json.dumps({"job": self.job, "checkout": self.space.checkout, "mode": mode,
                                         "owner": self.space.owner, "child": child}), encoding="utf-8")
            os.replace(draft, folder / f"{self.token}.json")

    def release(self):
        """Only after the child and its group have ended."""
        for name in self.wants if self.held else ():
            (self.space.folder / f"{slug(name)}.holders" / f"{self.token}.json").unlink(missing_ok=True)
        self.drop(self.locks)
        self.drop(self.turns)
        self.held = False

    @staticmethod
    def drop(handles):
        for handle in handles.values():
            handle.close()
        handles.clear()
