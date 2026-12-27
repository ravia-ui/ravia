"""Sample the benchmark's own process group on macOS. Never log command lines."""

from collections import Counter
import subprocess
import sys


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
        exe, *argv = args.split()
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


class NestedBuilds:
    """Approximate elapsed time per tool. Overlapping samples are not additive."""
    def __init__(self):
        self.seen = {}
        self.samples = 0
        self.busy = Counter()

    def observe(self, group):
        if sys.platform != "darwin":
            return
        proc = subprocess.run(["ps", "-ww", "-g", str(group), "-o", "pid=,ppid=,command="],
                              capture_output=True, text=True, errors="replace")
        if proc.returncode == 0:
            current = classify(proc.stdout)
            self.seen.update(current)
            self.samples += 1
            self.busy.update(set(current.values()))

    def summary(self):
        return {"counts": dict(Counter(self.seen.values())), "samples": self.samples,
                "active_samples": dict(self.busy)}
