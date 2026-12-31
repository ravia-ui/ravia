"""Collect changed inputs against a base commit (read-only); explicit coordinator helper advances refs/ravia/verified-integration."""

import argparse
from dataclasses import dataclass, field
from functools import lru_cache
import hashlib
import json
import os
from pathlib import Path
import shutil
import stat
import subprocess
import sys
import tempfile
import unicodedata

INTEGRATION_BRANCH = "main"
# The integration coordinator alone seeds or advances this ref via `advance_verified_baseline`.
VERIFIED_REF = "refs/ravia/verified-integration"
ZERO_OID = "0" * 40
CONFIG = ("-c", "core.fsmonitor=false", "-c", "core.untrackedCache=false",
          "-c", "diff.autoRefreshIndex=true", "-c", "diff.ignoreSubmodules=none")
DIFF = ("--raw", "-z", "--no-abbrev", "-M", "-C", "--find-copies-harder",
        "--no-ext-diff", "--no-textconv")
GITLINK = "160000"
SOURCE_FOLDERS = ("src", "native", "tools", "samples", "templates", "learn", "solutions", "assets",
                  "doc", "tests")


class GitError(RuntimeError):
    pass


def git_env():
    """Optional locks would refresh the index. Lazy fetches would reach the network."""
    return {**os.environ, "GIT_OPTIONAL_LOCKS": "0", "GIT_NO_LAZY_FETCH": "1",
            "GIT_TERMINAL_PROMPT": "0", "LC_ALL": "C"}


def git(root, *args, stdin=None, ok=(0,), index=None):
    env = {**git_env(), **({"GIT_INDEX_FILE": str(index)} if index else {})}
    proc = subprocess.run(["git", *CONFIG, *args], cwd=root, env=env,
                          input=stdin, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if proc.returncode not in ok:
        detail = proc.stderr.decode(errors="replace").strip().splitlines()
        raise GitError(f"git {args[0]} failed: {detail[-1] if detail else proc.returncode}")
    return proc.stdout


def one(root, *args):
    """The single line printed by a query, or None when it has no answer."""
    try:
        return os.fsdecode(git(root, *args)).strip() or None
    except GitError:
        return None


def split(raw):
    return [os.fsdecode(item) for item in raw.split(b"\0") if item]


@dataclass
class Baseline:
    """Which commit the change is measured from, and why that commit."""
    sha: str | None = None
    head: str | None = None
    branch: str | None = None
    source: str = "none"
    requested: str | None = None
    integration: str | None = None
    verified: str | None = None
    problems: list = field(default_factory=list)

    def report(self):
        return {"sha": self.sha, "head": self.head, "branch": self.branch,
                "source": self.source, "requested": self.requested,
                "integration_sha": self.integration, "verified_sha": self.verified,
                "usable": not self.problems,
                "recorded_as_verified": self.sha is not None and self.sha == self.verified}


def resolve_base(root, requested=None):
    base = Baseline(requested=requested or None)
    base.head = one(root, "rev-parse", "--verify", "--quiet", "HEAD^{commit}")
    base.branch = one(root, "symbolic-ref", "--quiet", "--short", "HEAD")
    base.integration = one(root, "rev-parse", "--verify", "--quiet",
                           f"refs/heads/{INTEGRATION_BRANCH}^{{commit}}")
    base.verified = one(root, "rev-parse", "--verify", "--quiet", f"{VERIFIED_REF}^{{commit}}")
    if base.head is None:
        base.problems.append("HEAD has no commit, so there is no history to compare with")
        return base
    if one(root, "rev-parse", "--is-shallow-repository") != "false":
        base.problems.append("The repository is shallow, so its history cannot prove a baseline")

    if requested:
        base.source = "explicit BASE"
        base.sha = one(root, "rev-parse", "--verify", "--quiet", "--end-of-options",
                       f"{requested}^{{commit}}")
        if base.sha is None:
            base.problems.append(f"BASE '{requested}' is not a commit in this repository")
    elif base.branch is None:
        base.problems.append("HEAD is detached, so the baseline is ambiguous. Pass BASE=<commit>")
    elif base.branch == INTEGRATION_BRANCH:
        base.source = VERIFIED_REF
        base.sha = base.verified
        if base.sha is None:
            base.problems.append(
                f"On {INTEGRATION_BRANCH} without BASE and without a recorded verified baseline "
                f"({VERIFIED_REF}). Comparing {INTEGRATION_BRANCH} with itself would hide commits")
    elif base.integration is None:
        base.problems.append(f"No local {INTEGRATION_BRANCH} branch to find a merge base with")
    else:
        base.source = f"merge base with {INTEGRATION_BRANCH}"
        found = (one(root, "merge-base", "--all", "HEAD", base.integration) or "").split()
        if len(found) == 1:
            base.sha = found[0]
        else:
            base.problems.append(f"{len(found)} merge bases with {INTEGRATION_BRANCH}, "
                                 "expected exactly one")
    if base.sha:
        try:
            git(root, "merge-base", "--is-ancestor", base.sha, base.head)
        except GitError:
            base.problems.append(f"Baseline {base.sha[:12]} is not an ancestor of HEAD")
    return base


@dataclass
class Snapshot:
    baseline: Baseline
    changes: dict = field(default_factory=dict)  # path -> {"states": set, "related": set}
    fingerprint: str = ""
    problems: list = field(default_factory=list)
    stale: bool = False

    @property
    def paths(self):
        return sorted(self.changes)

    def add(self, path, state, related=None):
        entry = self.changes.setdefault(path, {"states": set(), "related": set()})
        entry["states"].add(state)
        if related:
            entry["related"].add(related)

    def report(self):
        return [{"path": path, "states": sorted(self.changes[path]["states"]),
                 "related": sorted(self.changes[path]["related"])} for path in self.paths]


NAMES = {"A": "added", "M": "modified", "D": "deleted", "T": "type changed", "U": "unmerged"}


def read_raw(snapshot, label, raw):
    """Parse `--raw -z`. Renames and copies carry two paths, and both are inputs."""
    fields = iter(split(raw))
    for head in fields:
        old_mode, new_mode, _, _, status = head.lstrip(":").split(" ")
        path = next(fields)
        if GITLINK in (old_mode, new_mode):
            snapshot.problems.append(f"{path} is a submodule, which the planner cannot inspect")
        if status[0] in "RC":
            target = next(fields)
            word = "renamed" if status[0] == "R" else "copied"
            snapshot.add(path, f"{label}: {word} from here", target)
            snapshot.add(target, f"{label}: {word} to here", path)
            continue
        if status[0] not in NAMES or status[0] == "U":
            snapshot.problems.append(f"{path} is unmerged or has an unknown Git status")
        snapshot.add(path, f"{label}: {NAMES.get(status[0], status)}")


def digest_file(path):
    """Mode and content, without following links. A missing file is a state too."""
    try:
        info = path.lstat()
        if stat.S_ISLNK(info.st_mode):
            return "link " + hashlib.sha256(os.fsencode(os.readlink(path))).hexdigest()
        if not stat.S_ISREG(info.st_mode):
            return "directory"
        with path.open("rb") as stream:
            content = hashlib.file_digest(stream, "sha256").hexdigest()
        return f"{'exec' if info.st_mode & stat.S_IXUSR else 'file'} {content}"
    except (FileNotFoundError, NotADirectoryError):
        return "absent"


@lru_cache(maxsize=4)
def committed(root, base, head):
    """Two commits always differ in the same way, so the check for late edits can reuse this."""
    return git(root, "diff-tree", "-r", *DIFF, base, head)


def copy_index(root, folder):
    """`git diff` rewrites the index when a touched file proves unchanged, so give it a copy.

    The copy keeps the time stamp: Git compares it with file times to find entries to reread.
    """
    source = Path(root, os.fsdecode(git(root, "rev-parse", "--git-path", "index")).rstrip("\n"))
    try:
        return shutil.copy2(source, Path(folder) / "index")
    except FileNotFoundError:
        return None


def renamed_by_case(root, tracked):
    """Tracked names that differ from the disk only in case. Git ignores this on macOS.

    An accent may be stored as one character or two, which is not a difference.
    """
    names, found = {}, []

    def listed(folder):
        if folder not in names:
            try:
                names[folder] = {unicodedata.normalize("NFC", name) for name in os.listdir(root / folder)}
            except (FileNotFoundError, NotADirectoryError):
                names[folder] = set()
        return names[folder]
    for path in tracked:
        if not os.path.lexists(root / path):
            continue
        folder = ""
        for part in path.split("/"):
            if unicodedata.normalize("NFC", part) not in listed(folder):
                found.append(path)
                break
            folder = os.path.join(folder, part)
    return found


def collect(root, requested=None):
    """The union of committed, staged, unstaged and untracked changes since the base."""
    with tempfile.TemporaryDirectory(prefix="ravia-plan-") as folder:
        return collect_with(Path(root), requested, copy_index(root, folder))


def collect_with(root, requested, copy):
    base = resolve_base(root, requested)
    snapshot = Snapshot(base)
    index = b""
    if base.sha and base.head:
        read_raw(snapshot, "committed", committed(root, base.sha, base.head))
    if base.head:
        index = git(root, "diff-index", "--cached", *DIFF, base.head, index=copy)
        read_raw(snapshot, "staged", index)
    else:
        for path in split(git(root, "ls-files", "-z", "--cached", index=copy)):
            snapshot.add(path, "staged: added")
    # Porcelain diff compares content, so a touched but identical file is not a change.
    read_raw(snapshot, "unstaged", git(root, "diff", *DIFF, index=copy))
    untracked = split(git(root, "ls-files", "-z", "--others", "--exclude-standard", index=copy))
    for path in untracked:
        snapshot.add(path, "untracked")
        if path.endswith("/"):
            snapshot.problems.append(f"{path} is a nested Git repository, whose files are not compared")
    # A build compiles these too, although this clone's own exclude list keeps them out of `git status`.
    every = split(git(root, "ls-files", "-z", "--others", "--exclude-per-directory=.gitignore", index=copy))
    for path in sorted(set(every) - set(untracked)):
        if path.split("/")[0] in SOURCE_FOLDERS:
            snapshot.add(path, "untracked: hidden by a local Git exclude")
    tracked = set()
    # These index flags tell Git to stop reporting edits to a file.
    for entry in split(git(root, "ls-files", "-z", "-v", "--cached", index=copy)):
        tracked.add(entry[2:])
        if entry[0] == "S" or entry[0].islower():
            snapshot.problems.append(f"{entry[2:]} is marked assume-unchanged or skip-worktree, "
                                     "so its edits are hidden")
    for path in renamed_by_case(root, sorted(tracked)):
        snapshot.problems.append(f"{path} has a different case on disk. Rename it with git mv")

    digest = hashlib.sha256()
    for value in (base.sha, base.head, base.branch):
        digest.update(f"{value}\0".encode())
    digest.update(index)
    for path in snapshot.paths:
        digest.update(os.fsencode(path) + b"\0" + digest_file(root / path).encode() + b"\0")
    snapshot.fingerprint = digest.hexdigest()
    return snapshot


def advance_verified_baseline(root, candidate_sha, *, expected_previous=None, allow_seed=False):
    """Coordinator-only atomic CAS advancement of `refs/ravia/verified-integration`.

    Never called automatically by `planner.py` or `runner.py`. Requires a clean checkout on
    `main` at `candidate_sha`, checks the exact expected prior OID (or `ZERO_OID` on initial seed),
    and updates the ref atomically via `git update-ref` so concurrent baseline drift is rejected.
    """
    root = Path(root).resolve()
    branch = one(root, "symbolic-ref", "--quiet", "--short", "HEAD")
    if branch != INTEGRATION_BRANCH:
        raise GitError(
            f"Cannot advance {VERIFIED_REF} on branch {branch!r}; must be on {INTEGRATION_BRANCH!r}"
        )
    head = one(root, "rev-parse", "--verify", "--quiet", "HEAD^{commit}")
    resolved = one(root, "rev-parse", "--verify", "--quiet", "--end-of-options", f"{candidate_sha}^{{commit}}")
    if not resolved:
        raise GitError(f"Candidate '{candidate_sha}' is not a commit in this repository")
    if head != resolved:
        raise GitError(f"HEAD ({head}) does not match verified candidate ({resolved})")
    clean = collect(root, resolved)
    clean_problems = [*clean.baseline.problems, *clean.problems]
    if clean_problems or clean.paths:
        detail = [*clean_problems, *(f"dirty path: {p}" for p in clean.paths[:5])]
        raise GitError(f"Working tree or repository at {resolved[:12]} is not clean/verified: {'; '.join(detail)}")

    if allow_seed and expected_previous is not None:
        raise GitError("Cannot pass both allow_seed=True (--seed) and expected_previous (--expected-previous)")

    current_ref = one(root, "rev-parse", "--verify", "--quiet", f"{VERIFIED_REF}^{{commit}}")
    if expected_previous is None:
        if not allow_seed:
            raise GitError(f"Initial seeding of {VERIFIED_REF} requires allow_seed=True")
        if current_ref is not None:
            raise GitError(
                f"Baseline conflict: {VERIFIED_REF} already points to {current_ref} (expected absent for seed)"
            )
        old_oid = ZERO_OID
        prev_resolved = None
    else:
        prev_resolved = one(
            root, "rev-parse", "--verify", "--quiet", "--end-of-options", f"{expected_previous}^{{commit}}"
        )
        if not prev_resolved:
            raise GitError(f"Expected previous baseline '{expected_previous}' is not a commit")
        try:
            git(root, "merge-base", "--is-ancestor", prev_resolved, resolved)
        except GitError as exc:
            raise GitError(
                f"Expected previous baseline {prev_resolved[:12]} is not an ancestor of {resolved[:12]}"
            ) from exc
        if current_ref != prev_resolved:
            raise GitError(
                f"Baseline conflict: {VERIFIED_REF} is {current_ref or 'absent'}, "
                f"expected {prev_resolved}; replan against the current baseline"
            )
        old_oid = prev_resolved

    try:
        git(root, "update-ref", VERIFIED_REF, resolved, old_oid)
    except GitError as exc:
        raise GitError(
            f"Atomic CAS update of {VERIFIED_REF} ({old_oid[:12]} -> {resolved[:12]}) rejected: {exc}"
        ) from exc

    return {
        "ref": VERIFIED_REF,
        "previous": prev_resolved,
        "verified": resolved,
        "seeded": prev_resolved is None,
    }


def _main(argv=None):
    parser = argparse.ArgumentParser(description="Coordinator helper for refs/ravia/verified-integration")
    sub = parser.add_subparsers(dest="cmd", required=True)
    adv = sub.add_parser("advance-verified", help="Atomically seed or advance refs/ravia/verified-integration")
    adv.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    adv.add_argument("--candidate", required=True, help="Exact verified commit SHA on main")
    mode = adv.add_mutually_exclusive_group(required=True)
    mode.add_argument("--expected-previous", default=None, help="Exact prior verified SHA")
    mode.add_argument("--seed", action="store_true", help="Allow initial zero-OID seed when ref is absent")
    args = parser.parse_args(argv)
    try:
        result = advance_verified_baseline(
            args.root, args.candidate, expected_previous=args.expected_previous, allow_seed=args.seed
        )
    except (GitError, OSError) as exc:
        print(f"error: {exc}", file=sys.stderr)
        return 1
    print(json.dumps(result, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(_main())
