"""Sample a job's own process group for nested builds and RSS. Never log command lines.

Platform support:
- macOS (`darwin`): uses `ps -ww -g <pgid> -o pid=,ppid=,rss=,command=`.
- Linux (`linux`): reads `/proc/<pid>/stat` and `/proc/<pid>/cmdline` for members of `<pgid>`.
- Other platforms: explicitly reports `supported=False` in `capabilities()` and `summary()`
  rather than silently returning zero.
"""

from collections import Counter
import os
from pathlib import Path
import subprocess
import sys


def capabilities(platform_name=None):
    """Describe process-tree monitoring support and limitations on this platform."""
    plat = platform_name or sys.platform
    if plat == "darwin":
        return {
            "platform": plat,
            "method": "macos-ps",
            "nested_build_detection": True,
            "rss_measurement": True,
            "limitations": [
                "Polling-based observation; very short nested builds ending between samples may not be observed.",
                "Child processes that call setsid() leave the job process group and are not attributed to it.",
            ],
        }
    if plat.startswith("linux"):
        return {
            "platform": plat,
            "method": "linux-proc",
            "nested_build_detection": True,
            "rss_measurement": True,
            "limitations": [
                "Polling-based /proc inspection; very short nested builds ending between samples may not be observed.",
                "Child processes that call setsid() leave the job process group and are not attributed to it.",
            ],
        }
    return {
        "platform": plat,
        "method": "unsupported",
        "nested_build_detection": False,
        "rss_measurement": False,
        "limitations": [
            f"Nested-build detection and process-group RSS sampling are unsupported on {plat}; "
            "capabilities report supported=False rather than assuming zero.",
        ],
    }


def classify(rows):
    """Attribute child tools to their enclosing timed stage and/or test host."""
    parents = {}
    stages = {}
    hosts = set()
    commands = {}
    for line in rows.splitlines():
        fields = line.split(maxsplit=2)
        if len(fields) != 3:
            continue
        pid, parent, args = fields
        parents[pid] = parent
        parts = args.split()
        if not parts:
            continue
        exe, *argv = parts
        name = exe.rsplit("/", 1)[-1]
        if "tools/validation/reporting.py" in argv[:-1]:
            stages[pid] = argv[argv.index("tools/validation/reporting.py") + 1]
        if name == "testhost" or (name == "dotnet" and any(
                item.rsplit("/", 1)[-1] == "testhost.dll" for item in argv)):
            hosts.add(pid)
        elif name == "dotnet" and argv and argv[0] in {
                "msbuild", "restore", "build", "publish", "pack", "test", "run"}:
            commands[pid] = "dotnet " + argv[0]
        elif name == "cargo" and "build" in argv:
            target = argv[argv.index("--target") + 1] if "--target" in argv[:-1] else "host"
            commands[pid] = "cargo build " + target
        elif name in {"swiftc", "javac", "clang"}:
            commands[pid] = name
    result = {}
    for pid, command in commands.items():
        ancestor = parents[pid]
        visited = {pid}
        while ancestor in parents and ancestor not in visited:
            if ancestor in hosts:
                result[pid] = "testhost / " + command
                break
            if ancestor in stages:
                if parents[pid] != ancestor:
                    result[pid] = stages[ancestor] + " / " + command
                break
            visited.add(ancestor)
            ancestor = parents[ancestor]
    return result


def parse_ps_group(output):
    """Parse `ps -ww -g <pgid> -o pid=,ppid=,rss=,command=` into (classify_rows, total_rss_bytes)."""
    rows = []
    rss_kib = 0
    for line in output.splitlines():
        fields = line.split(maxsplit=3)
        if len(fields) < 4:
            continue
        pid, ppid, rss_text, command = fields
        try:
            rss_kib += int(rss_text)
        except ValueError:
            pass
        rows.append(f"{pid} {ppid} {command}")
    return "\n".join(rows), rss_kib * 1024


def read_proc_group(group, proc_root="/proc", page_size=None):
    """Read Linux /proc entries belonging to process group `group` -> (classify_rows, total_rss_bytes)."""
    root = Path(proc_root)
    if not root.is_dir():
        return "", 0
    if page_size is None:
        page_size = os.sysconf("SC_PAGE_SIZE") if hasattr(os, "sysconf") else 4096
    rows = []
    rss_pages = 0
    target_pgid = int(group)
    try:
        entries = list(root.iterdir())
    except OSError:
        return "", 0
    for entry in entries:
        if not entry.name.isdigit():
            continue
        try:
            stat_text = (entry / "stat").read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        rparen = stat_text.rfind(")")
        if rparen < 0:
            continue
        after = stat_text[rparen + 2:].split()
        # Fields after '(comm)': 0=state, 1=ppid, 2=pgrp, ..., 21=rss (24th 1-indexed field).
        if len(after) <= 21:
            continue
        try:
            ppid = int(after[1])
            pgrp = int(after[2])
            rss = int(after[21])
        except ValueError:
            continue
        if pgrp != target_pgid:
            continue
        rss_pages += max(rss, 0)
        try:
            raw_cmd = (entry / "cmdline").read_bytes()
        except OSError:
            raw_cmd = b""
        args = " ".join(part.decode("utf-8", errors="replace") for part in raw_cmd.split(b"\x00") if part)
        if not args:
            lparen = stat_text.find("(")
            args = stat_text[lparen + 1:rparen] if lparen >= 0 else ""
        if args:
            rows.append(f"{entry.name} {ppid} {args}")
    return "\n".join(rows), rss_pages * page_size


def sample_group(group, *, proc_root="/proc"):
    """Observe a process group -> (nested_builds_dict, total_rss_bytes_or_None, supported_bool)."""
    if sys.platform == "darwin":
        proc = subprocess.run(["ps", "-ww", "-g", str(group), "-o", "pid=,ppid=,rss=,command="],
                              capture_output=True, text=True, errors="replace")
        if proc.returncode != 0:
            return {}, None, True
        rows, rss_bytes = parse_ps_group(proc.stdout)
        return classify(rows), rss_bytes, True
    if sys.platform.startswith("linux"):
        rows, rss_bytes = read_proc_group(group, proc_root=proc_root)
        return classify(rows), rss_bytes, True
    return {}, None, False


class NestedBuilds:
    """Approximate elapsed time per tool and peak group RSS. Overlapping samples are not additive."""
    def __init__(self, *, platform_name=None):
        self._caps = capabilities(platform_name)
        self.supported = self._caps["nested_build_detection"]
        self.seen = {}
        self.samples = 0
        self.busy = Counter()
        self.peak_rss_bytes = 0
        self.current_rss_bytes = 0

    def observe(self, group):
        if not self.supported:
            return None
        current, rss_bytes, supported = sample_group(group)
        if not supported:
            self.supported = False
            return None
        if rss_bytes is not None:
            self.current_rss_bytes = rss_bytes
            if rss_bytes > self.peak_rss_bytes:
                self.peak_rss_bytes = rss_bytes
        self.seen.update(current)
        self.samples += 1
        self.busy.update(set(current.values()))
        return rss_bytes

    def summary(self):
        return {
            "counts": dict(Counter(self.seen.values())),
            "samples": self.samples,
            "active_samples": dict(self.busy),
            "supported": self.supported,
            "peak_rss_bytes": self.peak_rss_bytes if self.supported else None,
            "capabilities": self._caps,
        }
