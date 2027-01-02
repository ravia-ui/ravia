#!/usr/bin/env python3
"""Safe low-level I/O, ownership/symlink enforcement, CoW materialization, and manifest validation
for the bounded worktree-local Ravia developer cache (`artifacts/rust-developer/`)."""

from __future__ import annotations

import ctypes
import hashlib
import json
import os
from pathlib import Path
import shutil
import stat
import subprocess
import sys

sys.dont_write_bytecode = True

SCHEMA_VERSION = 1
STORE_REL = Path("artifacts/rust-developer")
CLONE_NOFOLLOW = 0x0001

FORBIDDEN_EXTS = frozenset({
    ".trx", ".profraw", ".profdata", ".pem", ".key", ".p12", ".pfx", ".env",
})
FORBIDDEN_SUFFIXES = (".cobertura.xml",)
FORBIDDEN_NAMES = frozenset({
    ".cargo-lock", "lock", ".DS_Store", "credentials", "credentials.json", ".netrc", ".npmrc",
})
FORBIDDEN_PARTS = frozenset({"TestResults", "llvm-cov-target"})

_LIBC_CLONEFILE = None
if sys.platform == "darwin":
    try:
        _libc = ctypes.CDLL("/usr/lib/libSystem.B.dylib")
        _fn = _libc.clonefile
        _fn.argtypes = [ctypes.c_char_p, ctypes.c_char_p, ctypes.c_uint32]
        _fn.restype = ctypes.c_int
        _LIBC_CLONEFILE = _fn
    except (OSError, AttributeError):  # pragma: no cover
        _LIBC_CLONEFILE = None


class UnsafeStoreError(RuntimeError):
    """Raised when `artifacts/rust-developer/` fails ownership, symlink, or containment checks."""


def store_root(worktree_root: Path) -> Path:
    return Path(worktree_root).resolve() / STORE_REL


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def is_forbidden_rel_path(rel_posix: str) -> bool:
    """Reject reports, coverage hits, credentials, locks, temp paths, and path traversals."""
    if not rel_posix or rel_posix.startswith("/") or "\\" in rel_posix:
        return True
    parts = Path(rel_posix).parts
    if any(p in ("..", ".", "") or p in FORBIDDEN_PARTS for p in parts):
        return True
    name = parts[-1]
    lower = name.lower()
    if name in FORBIDDEN_NAMES or lower in FORBIDDEN_NAMES:
        return True
    if lower.endswith(FORBIDDEN_SUFFIXES):
        return True
    if Path(lower).suffix in FORBIDDEN_EXTS:
        return True
    if lower.endswith(".lock"):
        return True
    return False


def assert_owned_dir_or_missing(path: Path, expected_parent: Path | None = None) -> bool:
    """Verify `path` is either absent or a real directory owned by the current UID (never a symlink)."""
    try:
        info = os.lstat(path)
    except FileNotFoundError:
        return False
    if stat.S_ISLNK(info.st_mode):
        raise UnsafeStoreError(f"Refusing symlink in developer cache path: {path}")
    if not stat.S_ISDIR(info.st_mode):
        raise UnsafeStoreError(f"Expected directory at developer cache path: {path}")
    if info.st_uid != os.getuid():
        raise UnsafeStoreError(f"Foreign UID ({info.st_uid} != {os.getuid()}) owns developer cache path: {path}")
    if expected_parent is not None:
        resolved = path.resolve()
        parent_res = expected_parent.resolve()
        if resolved != parent_res / path.name or not resolved.is_relative_to(parent_res):
            raise UnsafeStoreError(f"Developer cache path escapes owned root: {path} -> {resolved}")
    return True


def assert_safe_tree(root_dir: Path, store_dir: Path) -> None:
    """Walk `root_dir` without following symlinks; raise `UnsafeStoreError` on symlinks, foreign UID, or escapes."""
    store_real = store_dir.resolve()
    try:
        top = os.lstat(root_dir)
    except FileNotFoundError:
        return
    if stat.S_ISLNK(top.st_mode):
        raise UnsafeStoreError(f"Refusing symlink inside developer cache: {root_dir}")
    if top.st_uid != os.getuid():
        raise UnsafeStoreError(f"Foreign UID ({top.st_uid}) owns developer cache path: {root_dir}")
    resolved_top = root_dir.resolve()
    if resolved_top != store_real and not resolved_top.is_relative_to(store_real):
        raise UnsafeStoreError(f"Developer cache path escapes store root: {root_dir} -> {resolved_top}")
    if not stat.S_ISDIR(top.st_mode):
        return
    for dirpath, dirnames, filenames in os.walk(root_dir, followlinks=False):
        base = Path(dirpath)
        for name in (*dirnames, *filenames):
            child = base / name
            try:
                st = os.lstat(child)
            except FileNotFoundError:
                continue
            if stat.S_ISLNK(st.st_mode):
                raise UnsafeStoreError(f"Refusing symlink inside developer cache: {child}")
            if st.st_uid != os.getuid():
                raise UnsafeStoreError(f"Foreign UID ({st.st_uid}) owns developer cache entry: {child}")
            if not (stat.S_ISDIR(st.st_mode) or stat.S_ISREG(st.st_mode)):
                raise UnsafeStoreError(f"Unsupported special file inside developer cache: {child}")


def verify_store_safety(worktree_root: Path) -> Path:
    """Verify `artifacts/` and `artifacts/rust-developer/` (if present) have safe ownership and zero symlinks."""
    root = Path(worktree_root).resolve()
    artifacts_dir = root / "artifacts"
    store = artifacts_dir / "rust-developer"
    if assert_owned_dir_or_missing(artifacts_dir, expected_parent=root):
        if assert_owned_dir_or_missing(store, expected_parent=artifacts_dir):
            assert_safe_tree(store, store)
    return store


def resolve_inside_store(store: Path, rel_path: str) -> Path:
    """Resolve a store-relative POSIX path strictly inside `store`, raising `UnsafeStoreError` on escape."""
    if not rel_path or rel_path.startswith("/") or "\\" in rel_path:
        raise UnsafeStoreError(f"Invalid store-relative path: {rel_path!r}")
    parts = Path(rel_path).parts
    if any(p in ("..", ".", "") for p in parts):
        raise UnsafeStoreError(f"Path traversal in store-relative path: {rel_path!r}")
    store_real = store.resolve()
    candidate = store / rel_path
    # Check each existing prefix is not a symlink before resolving.
    cur = store
    for part in parts:
        cur = cur / part
        if os.path.lexists(cur):
            st = os.lstat(cur)
            if stat.S_ISLNK(st.st_mode):
                raise UnsafeStoreError(f"Symlink escape along store path: {cur}")
            if st.st_uid != os.getuid():
                raise UnsafeStoreError(f"Foreign UID owns store path: {cur}")
    resolved = candidate.resolve()
    if resolved == store_real or not resolved.is_relative_to(store_real):
        raise UnsafeStoreError(f"Resolved path escapes store: {candidate} -> {resolved}")
    return candidate


def safe_rmtree(path: Path, store: Path) -> None:
    """Delete a directory strictly inside `store` after verifying ownership and zero symlinks."""
    if not os.path.lexists(path):
        return
    assert_safe_tree(path, store)
    store_real = store.resolve()
    res = path.resolve()
    if res != store_real and not res.is_relative_to(store_real):
        raise UnsafeStoreError(f"Refusing deletion outside store: {path}")
    if path.is_dir():
        shutil.rmtree(path)
    else:
        path.unlink()


def write_json_atomic(path: Path, data: dict) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.parent / f".{path.name}.tmp.{os.getpid()}"
    tmp.write_text(json.dumps(data, sort_keys=True, indent=2) + "\n", encoding="utf-8")
    os.replace(tmp, path)


def copy_file_cow(src: Path, dst: Path) -> None:
    """Materialize `src` at `dst` via APFS CoW clone (`clonefile`) or `shutil.copy2` (NEVER writable hard links)."""
    dst.parent.mkdir(parents=True, exist_ok=True)
    if os.path.lexists(dst):
        dst.unlink()
    if _LIBC_CLONEFILE is not None:
        rc = _LIBC_CLONEFILE(os.fsencode(src), os.fsencode(dst), CLONE_NOFOLLOW)
        if rc == 0:
            return
        if os.path.lexists(dst):
            try:
                dst.unlink()
            except OSError:
                pass
    shutil.copy2(src, dst)


def dir_bytes(path: Path) -> int:
    total = 0
    if not path.is_dir():
        return 0
    for dirpath, _, filenames in os.walk(path, followlinks=False):
        base = Path(dirpath)
        for fname in filenames:
            try:
                st = os.lstat(base / fname)
                if stat.S_ISREG(st.st_mode):
                    total += st.st_size
            except OSError:
                pass
    return total


def process_started(pid: int) -> str | None:
    """Match `cleanup.py::started` so live-owner detection works reliably across PID reuse."""
    try:
        proc = subprocess.run(
            ["ps", "-o", "lstart=", "-p", str(pid)],
            capture_output=True, text=True, check=False,
            env=dict(os.environ, LC_ALL="C", TZ="UTC"),
        )
        return proc.stdout.strip() or None
    except OSError:
        return None


def owner_alive(pid: int | None, started_str: str | None) -> bool:
    if not pid or not started_str:
        return False
    return process_started(pid) == started_str


def check_store_schema(store: Path) -> tuple[bool, str]:
    """Return `(compatible, reason)` for `store/schema.json`."""
    schema_path = store / "schema.json"
    if not os.path.lexists(schema_path):
        return True, "missing"
    st = os.lstat(schema_path)
    if stat.S_ISLNK(st.st_mode) or st.st_uid != os.getuid() or not stat.S_ISREG(st.st_mode):
        raise UnsafeStoreError(f"Unsafe schema.json in developer cache: {schema_path}")
    try:
        data = json.loads(schema_path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return False, "corrupt_schema"
    if not isinstance(data, dict) or data.get("schema_version") != SCHEMA_VERSION:
        return False, f"incompatible_schema:{data.get('schema_version') if isinstance(data, dict) else 'invalid'}"
    return True, "ok"


def ensure_store_schema(store: Path) -> None:
    store.mkdir(parents=True, exist_ok=True)
    schema_path = store / "schema.json"
    if not schema_path.exists():
        write_json_atomic(schema_path, {"schema_version": SCHEMA_VERSION})


def validate_entry(
    store: Path,
    entry_dir: Path,
    *,
    expected_kind: str | None = None,
    expected_key: str | None = None,
    expected_worktree: str | None = None,
    expected_input_digest: str | None = None,
    expected_crate: str | None = None,
    expected_profile: str | None = None,
    expected_features: tuple[str, ...] | None = None,
    expected_no_default_features: bool | None = None,
    expected_stamp_version: int | None = None,
) -> tuple[bool, dict | None, str]:
    """Strictly validate an entry's safety, manifest schema, file sizes, SHA-256 digests, and payload cleanliness."""
    assert_safe_tree(entry_dir, store)
    manifest_path = entry_dir / "manifest.json"
    payload_dir = entry_dir / "payload"
    if not manifest_path.is_file() or not payload_dir.is_dir():
        return False, None, "missing_manifest_or_payload"
    try:
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return False, None, "corrupt_manifest_json"
    if not isinstance(manifest, dict):
        return False, None, "manifest_not_object"
    if manifest.get("schema_version") != SCHEMA_VERSION:
        return False, None, "schema_version_mismatch"
    if expected_kind is not None and manifest.get("kind") != expected_kind:
        return False, None, "kind_mismatch"
    if expected_key is not None and manifest.get("key") != expected_key:
        return False, None, "key_mismatch"
    if expected_worktree is not None and manifest.get("worktree") != expected_worktree:
        return False, None, "worktree_mismatch"
    if expected_input_digest is not None and manifest.get("input_digest") != expected_input_digest:
        return False, None, "input_digest_mismatch"
    if expected_crate is not None and manifest.get("crate") != expected_crate:
        return False, None, "crate_mismatch"
    if expected_profile is not None and manifest.get("profile") != expected_profile:
        return False, None, "profile_mismatch"
    if expected_features is not None and tuple(manifest.get("features", ())) != tuple(expected_features):
        return False, None, "features_mismatch"
    if expected_no_default_features is not None and bool(manifest.get("no_default_features")) != expected_no_default_features:
        return False, None, "no_default_features_mismatch"
    if expected_stamp_version is not None and manifest.get("stamp_version") != expected_stamp_version:
        return False, None, "stamp_version_mismatch"

    files = manifest.get("files")
    if not isinstance(files, list) or not files:
        return False, None, "empty_files_list"

    expected_payload_rels: set[str] = set()
    for rec in files:
        if not isinstance(rec, dict):
            return False, None, "invalid_file_record"
        p_rel = rec.get("payload_rel")
        t_rel = rec.get("target_rel")
        size = rec.get("size")
        digest = rec.get("sha256")
        if (not isinstance(p_rel, str) or not isinstance(t_rel, str)
                or is_forbidden_rel_path(p_rel) or is_forbidden_rel_path(t_rel)
                or not isinstance(size, int) or size < 0
                or not isinstance(digest, str) or len(digest) != 64):
            return False, None, f"invalid_or_forbidden_file_meta:{p_rel}"
        if p_rel in expected_payload_rels:
            return False, None, f"duplicate_payload_rel:{p_rel}"
        expected_payload_rels.add(p_rel)
        fp = payload_dir / p_rel
        if not fp.is_file():
            return False, None, f"missing_payload_file:{p_rel}"
        st = os.lstat(fp)
        if not stat.S_ISREG(st.st_mode) or st.st_size != size:
            return False, None, f"size_mismatch:{p_rel}"
        if sha256_file(fp) != digest:
            return False, None, f"sha256_mismatch:{p_rel}"

    # Verify zero unexpected/tampered files inside payload/.
    actual_payload_rels: set[str] = set()
    for dirpath, _, filenames in os.walk(payload_dir, followlinks=False):
        base = Path(dirpath)
        for fname in filenames:
            rel = (base / fname).relative_to(payload_dir).as_posix()
            if is_forbidden_rel_path(rel):
                return False, None, f"forbidden_payload_file:{rel}"
            actual_payload_rels.add(rel)
    if actual_payload_rels != expected_payload_rels:
        return False, None, "payload_file_set_mismatch"

    return True, manifest, "ok"


CRATE_SNAPSHOT_SKIP_DIRS = frozenset({"incremental", "examples", "doc", "llvm-cov-target", ".ravia-stamps"})


def entry_summary(store: Path, entry_dir: Path, *, kind: str, key: str, crate: str | None = None) -> dict:
    last_used_ns = 0
    manifest_path = entry_dir / "manifest.json"
    if manifest_path.is_file():
        try:
            data = json.loads(manifest_path.read_text(encoding="utf-8"))
            if isinstance(data, dict) and isinstance(data.get("last_used_ns"), int):
                last_used_ns = data["last_used_ns"]
        except (OSError, ValueError):
            last_used_ns = 0
    return {
        "kind": kind, "key": key, "crate": crate, "path": entry_dir,
        "rel": entry_dir.relative_to(store).as_posix(),
        "bytes": dir_bytes(entry_dir), "last_used_ns": last_used_ns,
    }


def iter_entries(store: Path) -> list[dict]:
    entries: list[dict] = []
    if (engine_root := store / "entries/engine").is_dir():
        for child in sorted(engine_root.iterdir()):
            if child.is_dir():
                entries.append(entry_summary(store, child, kind="engine", key=child.name))
    if (crate_root := store / "entries/crate").is_dir():
        for crate_dir in sorted(crate_root.iterdir()):
            if crate_dir.is_dir():
                for key_dir in sorted(crate_dir.iterdir()):
                    if key_dir.is_dir():
                        entries.append(entry_summary(store, key_dir, kind="crate", key=key_dir.name, crate=crate_dir.name))
    return entries


def prune_empty_crate_dirs(store: Path) -> None:
    if not (crate_root := store / "entries/crate").is_dir():
        return
    for crate_dir in list(crate_root.iterdir()):
        if crate_dir.is_dir():
            try:
                if not any(crate_dir.iterdir()):
                    crate_dir.rmdir()
            except OSError:
                pass


def collect_crate_snapshot_files(scratch_dir: Path, profile: str) -> list[tuple[Path, str]]:
    """Collect validated regular files from `<scratch>/<profile>` excluding locks, incremental, and reports."""
    profile_dir = scratch_dir / profile
    if not profile_dir.is_dir():
        return []
    collected: list[tuple[Path, str]] = []
    if (rustc_info := scratch_dir / ".rustc_info.json").is_file() and not rustc_info.is_symlink():
        collected.append((rustc_info, ".rustc_info.json"))
    for dirpath, dirnames, filenames in os.walk(profile_dir, followlinks=False):
        base = Path(dirpath)
        rel_dir = base.relative_to(profile_dir)
        skip = CRATE_SNAPSHOT_SKIP_DIRS if not rel_dir.parts else FORBIDDEN_PARTS
        dirnames[:] = sorted(d for d in dirnames if d not in skip)
        for fname in sorted(filenames):
            src = base / fname
            try:
                st = os.lstat(src)
            except OSError:
                continue
            if stat.S_ISREG(st.st_mode):
                rel = src.relative_to(scratch_dir).as_posix()
                if not is_forbidden_rel_path(rel):
                    collected.append((src, rel))
    return collected
