#!/usr/bin/env python3
"""Git working-tree hashing, environment fingerprinting, feed/file digests, and ledger I/O.

Shared foundation for `tools/validation/keep_policy.py` and `tools/validation/keep_results.py`:
  - Computes staging-safe working-tree Git tree hashes without modifying `.git/index`.
  - Enumerates non-output ignored files matching AGENTS.md.
  - Captures active machine, OS, SDK, workload manifest, Cargo subtools (`cargo-llvm-cov`,
    `clippy`, `rustfmt`), Java/Gradle, version-sorted Android NDK, Xcode, Rust, and Node/pnpm
    toolchain versions and paths (M2).
  - Hashes external files/directories, archived files, and local NuGet feed package manifests (H5/H6).
  - Diffs recorded trees through the planner with consistent commit-SHA `{base}` expansion (M12).
"""

import hashlib
import json
import os
from pathlib import Path
import platform
import re
import shutil
import socket
import subprocess
import sys
import tempfile

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes
import graph
import manifest_schema
import planner

SCHEMA_VERSION = 2
HEX40 = re.compile(r"^[0-9a-f]{40}$")
HEX64 = re.compile(r"^[0-9a-f]{64}$")
USUAL_OUTPUT_DIR_RE = re.compile(r"(?:^|/)(?:bin|obj|node_modules|target|build|TestResults|\.gradle|dist)/?$")
VERSION_PART_RE = re.compile(r"(\d+|\D+)")


class KeepResultsError(RuntimeError):
    """Raised when tree hashing, ledger parsing, or keep-results planning fails."""


def compute_tree_hash(root):
    """Compute the Git tree hash of the entire working tree (including untracked files) without touching .git/index."""
    root = Path(root).resolve()
    head = changes.one(root, "rev-parse", "--verify", "--quiet", "HEAD^{commit}")
    if head is None:
        raise KeepResultsError("HEAD has no commit; cannot compute working-tree hash")
    with tempfile.TemporaryDirectory(prefix="ravia-tree-") as tmp:
        idx = Path(tmp) / "index"
        changes.git(root, "read-tree", "HEAD", index=idx)
        changes.git(root, "add", "-A", index=idx)
        tree = changes.git(root, "write-tree", index=idx).decode("ascii").strip()
    if not HEX40.fullmatch(tree):
        raise KeepResultsError(f"git write-tree returned unexpected hash: {tree!r}")
    return tree


def has_tree_object(root, tree_oid):
    """True iff `tree_oid` is a valid 40-hex Git tree present in this repository's object store."""
    if not isinstance(tree_oid, str) or not HEX40.fullmatch(tree_oid):
        return False
    return changes.one(root, "cat-file", "-t", tree_oid) == "tree"


def list_non_output_ignored(root):
    """List ignored files/directories excluding standard build/cache folders, matching AGENTS.md."""
    raw = changes.git(Path(root).resolve(), "status", "--porcelain=v1", "--ignored", "-z")
    found = []
    for entry in changes.split(raw):
        if not entry.startswith("!! "):
            continue
        path = entry[3:]
        if USUAL_OUTPUT_DIR_RE.search(path):
            continue
        found.append(path)
    return sorted(found)


def environment_sha256(env):
    """Canonical SHA-256 digest of a normalized environment fingerprint dict (H2)."""
    if not isinstance(env, dict):
        return ""
    raw = json.dumps(env, sort_keys=True, separators=(",", ":")).encode("utf-8")
    return hashlib.sha256(raw).hexdigest()


def sha256_file(path):
    """Return lowercase 64-hex SHA-256 of a regular file, or None if missing/unreadable."""
    p = Path(path)
    if not p.is_file():
        return None
    try:
        with p.open("rb") as stream:
            return hashlib.file_digest(stream, "sha256").hexdigest()
    except OSError:
        return None


def _cmd_output(cmd, cwd, *, combine_stderr=False):
    try:
        proc = subprocess.run(
            cmd, cwd=cwd, stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT if combine_stderr else subprocess.DEVNULL,
            text=True, timeout=30,
        )
    except (OSError, subprocess.TimeoutExpired):
        return None
    if proc.returncode != 0:
        return None
    return [line.strip() for line in proc.stdout.splitlines() if line.strip()]


def _parse_dotnet_workloads(lines):
    """Preserve full workload manifest/source lines (e.g. ID + manifest version + installation source)."""
    parsed = []
    for line in lines or ():
        if not line or line.startswith(("Installed", "-", "Use `", "To ")):
            continue
        parsed.append(" ".join(line.split()))
    return sorted(parsed)


def _version_sort_key(text):
    """Natural version sort key matching GNU `sort -V` used by `tools/ravia-cargo-build.sh` (M2)."""
    parts = []
    for tok in VERSION_PART_RE.findall(str(text)):
        if tok.isdigit():
            parts.append((0, int(tok), ""))
        else:
            parts.append((1, 0, tok))
    return tuple(parts)


def _detect_java(root):
    """Return `(java_home, java_version_line)` for the active Java toolchain (M2)."""
    java_home = os.environ.get("JAVA_HOME", "").strip()
    if not java_home:
        rider_jbr = Path("/Applications/Rider.app/Contents/jbr/Contents/Home")
        if rider_jbr.is_dir():
            java_home = str(rider_jbr)
    java_bin = str(Path(java_home) / "bin" / "java") if java_home and (Path(java_home) / "bin" / "java").is_file() else (
        shutil.which("java") or ""
    )
    if not java_bin:
        return java_home, "missing"
    lines = _cmd_output([java_bin, "-version"], root, combine_stderr=True) or ()
    return java_home or str(Path(java_bin).resolve()), (lines[0] if lines else "missing")


def _detect_android_ndk(android_home):
    """Return `(installed_ndks, selected_ndk_identity)` using version sort matching `tools/ravia-cargo-build.sh` (M2)."""
    installed = []
    ndk_root = Path(android_home) / "ndk" if android_home else None
    if ndk_root and ndk_root.is_dir():
        installed = sorted((p.name for p in ndk_root.iterdir() if p.is_dir()), key=_version_sort_key)
    explicit = os.environ.get("ANDROID_NDK_HOME") or os.environ.get("ANDROID_NDK_ROOT") or ""
    selected_dir = Path(explicit) if explicit and Path(explicit).is_dir() else None
    if selected_dir is None and installed and ndk_root is not None:
        selected_dir = ndk_root / installed[-1]
    if selected_dir is None:
        return installed, "missing"
    revision = ""
    props = selected_dir / "source.properties"
    if props.is_file():
        try:
            for line in props.read_text(encoding="utf-8", errors="replace").splitlines():
                if line.strip().startswith("Pkg.Revision"):
                    revision = line.split("=", 1)[1].strip()
                    break
        except OSError:
            pass
    identity = str(selected_dir.resolve())
    if revision:
        identity = f"{identity} (Pkg.Revision={revision})"
    return installed, identity


def environment_fingerprint(root):
    """Capture active machine, OS, SDK, workload manifests, Cargo subtools, and toolchain versions/paths (M2)."""
    root = Path(root).resolve()
    dotnet_ver = (_cmd_output(["dotnet", "--version"], root) or ["missing"])[0]
    dotnet_path = shutil.which("dotnet") or "missing"
    dotnet_sdks = sorted(_cmd_output(["dotnet", "--list-sdks"], root) or ())
    workloads = _parse_dotnet_workloads(_cmd_output(["dotnet", "workload", "list"], root))
    rustc_lines = _cmd_output(["rustc", "-vV"], root) or _cmd_output(["rustc", "--version"], root) or ["missing"]
    rustc_ver = " | ".join(rustc_lines[:4])
    rustc_path = shutil.which("rustc") or "missing"
    cargo_ver = (_cmd_output(["cargo", "--version"], root) or ["missing"])[0]
    cargo_path = shutil.which("cargo") or "missing"
    llvm_cov_ver = (_cmd_output(["cargo", "llvm-cov", "--version"], root) or ["missing"])[0]
    llvm_cov_path = shutil.which("cargo-llvm-cov") or "missing"
    clippy_ver = (_cmd_output(["cargo", "clippy", "--version"], root) or ["missing"])[0]
    clippy_path = shutil.which("cargo-clippy") or "missing"
    rustfmt_ver = (_cmd_output(["rustfmt", "--version"], root) or ["missing"])[0]
    rustfmt_path = shutil.which("rustfmt") or "missing"
    node_ver = (_cmd_output(["node", "--version"], root) or ["missing"])[0]
    node_path = shutil.which("node") or "missing"
    pnpm_ver = (_cmd_output(["pnpm", "--version"], root) or ["missing"])[0]
    pnpm_path = shutil.which("pnpm") or "missing"

    xcode = ""
    xcode_dir = ""
    if platform.system() == "Darwin":
        xcode_dir = (_cmd_output(["xcode-select", "-p"], root) or ["missing"])[0]
        xcode = " | ".join((_cmd_output(["xcodebuild", "-version"], root) or ["missing"])[:2])

    java_home, java_ver = _detect_java(root)
    gradle_lines = _cmd_output(["gradle", "--version"], root) or ()
    gradle_ver = next((ln for ln in gradle_lines if ln.startswith("Gradle ")), "missing")

    android_home = os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT") or ""
    if not android_home:
        default_sdk = Path.home() / "Library/Android/sdk"
        if default_sdk.is_dir():
            android_home = str(default_sdk)
    ndk_versions, ndk_selected = _detect_android_ndk(android_home)

    return {
        "system": platform.system(),
        "machine": platform.machine(),
        "release": platform.release(),
        "hostname": socket.gethostname(),
        "python": platform.python_version(),
        "dotnet": dotnet_ver,
        "dotnet_path": dotnet_path,
        "dotnet_sdks": dotnet_sdks,
        "dotnet_workloads": workloads,
        "rustc": rustc_ver,
        "rustc_path": rustc_path,
        "cargo": cargo_ver,
        "cargo_path": cargo_path,
        "cargo_llvm_cov": llvm_cov_ver,
        "cargo_llvm_cov_path": llvm_cov_path,
        "cargo_clippy": clippy_ver,
        "cargo_clippy_path": clippy_path,
        "rustfmt": rustfmt_ver,
        "rustfmt_path": rustfmt_path,
        "xcode": xcode,
        "xcode_dir": xcode_dir,
        "java_home": java_home or "missing",
        "java": java_ver,
        "gradle": gradle_ver,
        "node": node_ver,
        "node_path": node_path,
        "pnpm": pnpm_ver,
        "pnpm_path": pnpm_path,
        "android_home": android_home or "missing",
        "android_ndk": ndk_versions,
        "android_ndk_selected": ndk_selected,
    }


def digest_external_path(root, raw_path):
    """Hash an external file or directory (e.g. a local NuGet feed) deterministically, or return None if absent."""
    p = Path(raw_path)
    if not p.is_absolute():
        p = Path(root).resolve() / p
    if not p.exists():
        return None
    if p.is_file():
        return "file:" + hashlib.sha256(p.read_bytes()).hexdigest()
    if p.is_dir():
        digest = hashlib.sha256()
        files = sorted((f for f in p.rglob("*") if f.is_file()), key=lambda f: f.relative_to(p).as_posix())
        for item in files:
            rel = item.relative_to(p).as_posix()
            digest.update(rel.encode("utf-8") + b"\0")
            with item.open("rb") as stream:
                digest.update(hashlib.file_digest(stream, "sha256").hexdigest().encode("ascii") + b"\n")
        return f"dir({len(files)}):{digest.hexdigest()}"
    return None


def digest_feed_manifest(root, feed_dir="artifacts/nuget"):
    """Build a deterministic package manifest and combined SHA-256 digest of `*.nupkg` files in `feed_dir` (H6)."""
    p = Path(feed_dir)
    if not p.is_absolute():
        p = Path(root).resolve() / p
    if not p.is_dir():
        return {"exists": False, "count": 0, "packages": {}, "digest": None}
    nupkgs = sorted((f for f in p.rglob("*.nupkg") if f.is_file()), key=lambda f: f.relative_to(p).as_posix())
    if not nupkgs:
        return {"exists": True, "count": 0, "packages": {}, "digest": None}
    packages = {}
    combined = hashlib.sha256()
    for item in nupkgs:
        rel = item.relative_to(p).as_posix()
        file_hash = sha256_file(item)
        if file_hash is None:
            return {"exists": True, "count": 0, "packages": {}, "digest": None}
        packages[rel] = file_hash
        combined.update(f"{rel}\0{file_hash}\n".encode("utf-8"))
    return {
        "exists": True,
        "count": len(packages),
        "packages": packages,
        "digest": f"feed({len(packages)}):{combined.hexdigest()}",
    }


def compute_external_inputs(root, paths):
    """Map normalized external input paths to their current content digests."""
    out = {}
    root = Path(root).resolve()
    for raw in sorted(set(paths or ())):
        p = Path(raw)
        key = raw
        if p.is_absolute():
            try:
                key = p.resolve().relative_to(root).as_posix()
            except ValueError:
                key = p.as_posix()
        out[key] = digest_external_path(root, raw)
    return out


def tree_diff_snapshot(root, old_tree, new_tree, *, baseline=None):
    """Build a `changes.Snapshot` for the exact diff `old_tree -> new_tree` preserving `baseline.sha` for `{base}` (M12)."""
    base = baseline if baseline is not None else changes.Baseline(
        sha=old_tree, head=new_tree, branch="tree-diff", source="recorded tree"
    )
    snap = changes.Snapshot(base)
    raw = changes.git(root, "diff-tree", "-r", *changes.DIFF, old_tree, new_tree)
    changes.read_raw(snap, "tree", raw)
    return snap


def load_manifest_from_tree(root, tree_obj):
    if planner.MANIFEST in tree_obj.files:
        raw = tree_obj.read([planner.MANIFEST])[planner.MANIFEST].decode("utf-8")
        return planner.normalize(json.loads(raw), Path(root))
    return planner.load_manifest(root)


def compose_tree_delta(root, old_tree, new_tree, *, baseline=None):
    """Run the planner on the exact tree diff `old_tree -> new_tree` without mutating the checkout."""
    snap = tree_diff_snapshot(root, old_tree, new_tree, baseline=baseline)
    before_tree = graph.commit_tree(root, old_tree)
    after_tree = graph.commit_tree(root, new_tree)
    manifest = load_manifest_from_tree(root, after_tree)
    current_g = graph.build(after_tree, manifest)
    prior_g = graph.build(before_tree, manifest)
    delta_plan = planner.compose(
        snap, current_g, prior_g, manifest, before_tree=before_tree, after_tree=after_tree
    )
    return snap, before_tree, after_tree, manifest, delta_plan


def empty_ledger(verified_ref=None, environment=None):
    return {
        "schema_version": SCHEMA_VERSION,
        "verified_ref": verified_ref,
        "environment": environment or {},
        "runs": [],
        "resolutions": [],
    }


def load_ledger(path):
    p = Path(path)
    if not p.is_file():
        return empty_ledger()
    try:
        data = json.loads(p.read_text(encoding="utf-8"))
    except (OSError, ValueError) as exc:
        raise KeepResultsError(f"Cannot read ledger {p}: {exc}") from exc
    if not isinstance(data, dict) or not isinstance(data.get("runs"), list):
        raise KeepResultsError(f"Malformed ledger {p}: expected object with 'runs' list")
    if not isinstance(data.get("resolutions"), list):
        data["resolutions"] = []
    return data


def save_ledger(path, ledger):
    p = Path(path)
    p.parent.mkdir(parents=True, exist_ok=True)
    tmp_path = None
    try:
        with tempfile.NamedTemporaryFile(
            mode="w", encoding="utf-8", dir=p.parent, prefix=f".{p.name}.", suffix=".tmp", delete=False
        ) as handle:
            tmp_path = Path(handle.name)
            handle.write(json.dumps(ledger, indent=2) + "\n")
        os.replace(tmp_path, p)
        tmp_path = None
    finally:
        if tmp_path is not None:
            tmp_path.unlink(missing_ok=True)


def resolve_log_path(root, log_str):
    if not log_str:
        return None
    p = Path(log_str)
    return p if p.is_absolute() else (Path(root).resolve() / p)


def history_for_check(ledger, check_id, subject=""):
    return [
        rec for rec in ledger.get("runs", ())
        if rec.get("check") == check_id and (rec.get("subject") or "") == (subject or "")
    ]


def unexplained_failures(records):
    return [rec for rec in records if rec.get("status") != "passed" and not str(rec.get("failure_cause") or "").strip()]


def duplicate_run_ids(ledger):
    """Return sorted duplicate run_ids present in `ledger['runs']` (H5)."""
    seen, dups = set(), set()
    for rec in ledger.get("runs", ()):
        rid = rec.get("run_id")
        if rid:
            if rid in seen:
                dups.add(rid)
            seen.add(rid)
    return sorted(dups)


def _qualifies_rerun(failed_rec, later_rec, manifest=None, *, validator=None):
    """True iff `later_rec` is a passing, validated rerun that supersedes `failed_rec` (H19)."""
    if later_rec.get("status") != "passed":
        return False
    same_target = (
        later_rec.get("check") == failed_rec.get("check")
        and (later_rec.get("subject") or "") == (failed_rec.get("subject") or "")
    )
    covered_match = False
    if same_target:
        failed_flt = failed_rec.get("filter") or None
        later_flt = later_rec.get("filter") or None
        if failed_flt is None and later_flt is not None:
            return False
        if failed_flt is not None and later_flt not in (None, failed_flt):
            return False
    elif manifest is not None:
        catalog = manifest.get("checks", {})
        cid = failed_rec.get("check")
        covers = set(manifest_schema.covering_chain(catalog, cid)) | set(manifest_schema.superseding_checks(catalog, cid))
        if later_rec.get("check") in covers and not later_rec.get("filter"):
            covered_match = True
    if not same_target and not covered_match:
        return False
    if validator is not None:
        return bool(validator(failed_rec, later_rec))
    return True


def open_wave_failures(ledger, manifest=None, *, validator=None, removed_validator=None):
    """Return every unresolved failure across the ENTIRE wave ledger keyed by run_id (H7/H19/M21).

    A failed/stale record stays open if:
      - it has no recorded `failure_cause` (even after a later passing rerun or plan change), OR
      - it has a `failure_cause` but neither a later qualifying validated passing rerun nor a
        verified `scope_removed` resolution closes it on the final tree.
    """
    runs = list(ledger.get("runs", ()))
    open_list = []
    for idx, rec in enumerate(runs):
        if rec.get("status") == "passed":
            continue
        run_id = rec.get("run_id") or f"idx-{idx}"
        cid = rec.get("check") or ""
        subj = rec.get("subject") or ""
        label = f"{cid} [{subj}]" if subj else cid
        cause = str(rec.get("failure_cause") or "").strip()
        if not cause:
            open_list.append({
                "run_id": run_id, "check": cid, "subject": subj, "label": label,
                "status": rec.get("status"), "reason": "unexplained failure (no recorded failure_cause)",
            })
            continue
        if any(_qualifies_rerun(rec, later, manifest=manifest, validator=validator) for later in runs[idx + 1:]):
            continue
        if removed_validator is not None and removed_validator(rec):
            continue
        open_list.append({
            "run_id": run_id, "check": cid, "subject": subj, "label": label,
            "status": rec.get("status"), "reason": "annotated failure has no qualifying validated passing rerun",
        })
    return open_list
