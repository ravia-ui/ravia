#!/usr/bin/env python3
"""Bounded, validated, worktree-local developer build cache (`artifacts/rust-developer/`).

Implements DX3 W5.2 §2 (incorporating W52-GAP-02, W52-GAP-04, W52-GAP-05):
  - Opt-in reuse for eligible focused desktop commands (`make test-lane`, `make test-native-layer`,
    `make quick` deferred checks), strictly worktree-local under `artifacts/rust-developer/`.
  - Content-validated engine & crate snapshots materialized via copy / APFS CoW clone (never
    writable hard links), with Stamp v2 per-crate selective invalidation on restored crate snapshots.
  - Atomic two-phase staging + recovery across `cleanup.py::finish()`, mid-run edit refusal,
    LRU budget enforcement (default 4 GiB, `0` purges & bypasses), and oversized candidate skip.
"""

from __future__ import annotations

import hashlib
import importlib.util
import json
import os
from pathlib import Path
import shutil
import stat
import sys
import time

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import developer_cache_io as _io
from developer_cache_io import SCHEMA_VERSION, UnsafeStoreError

DEFAULT_MAX_BYTES = 4 * 1024 * 1024 * 1024
_STAMP_MOD = None


def _load_stamp_module(worktree_root: Path):
    """Load `tools/ravia-native-stamp.py` from `worktree_root` (or repo root fallback)."""
    global _STAMP_MOD
    stamp_path = Path(worktree_root).resolve() / "tools/ravia-native-stamp.py"
    if not stamp_path.is_file():
        stamp_path = Path(__file__).resolve().parents[2] / "tools/ravia-native-stamp.py"
    if _STAMP_MOD is not None and getattr(_STAMP_MOD, "__file__", None) == str(stamp_path):
        return _STAMP_MOD
    spec = importlib.util.spec_from_file_location("ravia_native_stamp_devcache", stamp_path)
    if spec is None or spec.loader is None:  # pragma: no cover
        raise RuntimeError(f"Unable to load stamp module from {stamp_path}")
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    _STAMP_MOD = mod
    return mod


def max_bytes_from_env(env: dict[str, str] | None = None) -> int:
    source = os.environ if env is None else env
    raw = source.get("RAVIA_DEV_CACHE_MAX_BYTES")
    if raw is None or not raw.strip():
        return DEFAULT_MAX_BYTES
    val = int(raw.strip())
    if val < 0:
        raise ValueError(f"RAVIA_DEV_CACHE_MAX_BYTES must be >= 0, got {val}")
    return val


def _canonical_json_sha256(obj: dict) -> str:
    payload = json.dumps(obj, sort_keys=True, separators=(",", ":")).encode("utf-8")
    return hashlib.sha256(payload).hexdigest()


def _desktop_lib_names(rid: str) -> tuple[str, str]:
    rid_l = (rid or "").strip().lower()
    if rid_l.startswith("win") or (not rid_l and sys.platform.startswith("win")):
        return "ravia_native.dll", "ravia_native.lib"
    if rid_l.startswith("osx") or (not rid_l and sys.platform == "darwin"):
        return "libravia_native.dylib", "libravia_native.a"
    return "libravia_native.so", "libravia_native.a"


def stats(worktree_root: Path) -> dict:
    """Return developer cache retained bytes & entry counts separately from disposable residual_bytes."""
    store = _io.verify_store_safety(worktree_root)
    by_kind = {"engine": {"bytes": 0, "entries": 0}, "crate": {"bytes": 0, "entries": 0}}
    if not store.is_dir():
        return {"retained_bytes": 0, "entry_count": 0, "by_kind": by_kind}
    total_bytes, total_entries = 0, 0
    for item in _io.iter_entries(store):
        b = item["bytes"]
        total_bytes += b
        total_entries += 1
        by_kind[item["kind"]]["bytes"] += b
        by_kind[item["kind"]]["entries"] += 1
    return {"retained_bytes": total_bytes, "entry_count": total_entries, "by_kind": by_kind}


def purge(worktree_root: Path) -> dict:
    """Purge ONLY `<worktree>/artifacts/rust-developer/`, preserving `rust-kept`, feeds, and sibling worktrees."""
    store = _io.verify_store_safety(worktree_root)
    if not os.path.lexists(store):
        return {"removed_bytes": 0, "removed_entries": 0}
    before = stats(worktree_root)
    _io.safe_rmtree(store, store)
    return {"removed_bytes": before["retained_bytes"], "removed_entries": before["entry_count"]}


def recover(worktree_root: Path) -> list[str]:
    """Recover abandoned staging/recovery records across crashes before OR after atomic rename."""
    store = _io.verify_store_safety(worktree_root)
    if not store.is_dir():
        return []
    notes: list[str] = []
    root_str = str(Path(worktree_root).resolve())
    recovery_dir = store / "recovery"
    if recovery_dir.is_dir():
        for rec_file in sorted(recovery_dir.glob("*.json")):
            try:
                rec = json.loads(rec_file.read_text(encoding="utf-8"))
            except (OSError, ValueError):
                rec_file.unlink(missing_ok=True)
                notes.append(f"removed unreadable recovery record {rec_file.name}")
                continue
            if not isinstance(rec, dict):
                rec_file.unlink(missing_ok=True)
                notes.append(f"removed malformed recovery record {rec_file.name}")
                continue
            run_id = str(rec.get("run_id") or rec_file.stem)
            if _io.owner_alive(rec.get("owner_pid"), rec.get("owner_started")):
                raise UnsafeStoreError(
                    f"Developer cache recovery record {run_id} still has a live owner pid {rec.get('owner_pid')}"
                )
            staging_rel = rec.get("staging_dir", f"staging/{run_id}")
            target_rel = rec.get("target_entry_dir", "")
            trash_rel = rec.get("trash_dir", f"trash/{run_id}")
            staging_dir = _io.resolve_inside_store(store, staging_rel)
            target_dir = _io.resolve_inside_store(store, target_rel) if target_rel else None
            trash_dir = _io.resolve_inside_store(store, trash_rel) if trash_rel else None

            if os.path.lexists(staging_dir):
                # Interrupted BEFORE atomic rename: discard staging, restore trash if target was moved out.
                _io.safe_rmtree(staging_dir, store)
                if target_dir is not None and not os.path.lexists(target_dir) and trash_dir is not None and os.path.lexists(trash_dir):
                    target_dir.parent.mkdir(parents=True, exist_ok=True)
                    os.rename(trash_dir, target_dir)
                    notes.append(f"restored prior entry {target_rel} after interrupted publish {run_id}")
                elif trash_dir is not None and os.path.lexists(trash_dir):
                    _io.safe_rmtree(trash_dir, store)
                notes.append(f"discarded abandoned staging {run_id} (interrupted before rename)")
            else:
                # Interrupted AFTER atomic rename: clean trash, validate target entry (keep if valid, delete if corrupt).
                if trash_dir is not None and os.path.lexists(trash_dir):
                    _io.safe_rmtree(trash_dir, store)
                if target_dir is not None and os.path.lexists(target_dir):
                    ok, _, reason = _io.validate_entry(
                        store, target_dir,
                        expected_kind=rec.get("kind"),
                        expected_key=rec.get("key"),
                        expected_worktree=root_str,
                    )
                    if ok:
                        notes.append(f"verified post-rename entry {target_rel} from recovery {run_id}")
                    else:
                        _io.safe_rmtree(target_dir, store)
                        notes.append(f"removed incomplete/corrupt post-rename entry {target_rel} ({reason})")
            rec_file.unlink(missing_ok=True)

    # Clean any stray staging/* or trash/* left without a recovery record.
    for sub in ("staging", "trash"):
        sub_dir = store / sub
        if sub_dir.is_dir():
            for child in sorted(sub_dir.iterdir()):
                _io.safe_rmtree(child, store)
                notes.append(f"removed stray {sub}/{child.name}")
    _io.prune_empty_crate_dirs(store)
    return notes


def enforce_budget(worktree_root: Path, max_bytes: int, *, exclude_rels: set[str] | None = None) -> dict:
    """Enforce worktree developer-cache budget under lock BEFORE lookup or publication."""
    if max_bytes < 0:
        raise ValueError(f"max_bytes must be >= 0, got {max_bytes}")
    store = _io.verify_store_safety(worktree_root)
    if not store.is_dir():
        return {"bypass": max_bytes == 0, "evicted": [], "retained_bytes": 0}
    entries = _io.iter_entries(store)
    excluded = set(exclude_rels or ())
    evicted: list[str] = []

    if max_bytes == 0:
        for item in entries:
            if item["rel"] in excluded:
                continue
            _io.safe_rmtree(item["path"], store)
            evicted.append(item["rel"])
        _io.prune_empty_crate_dirs(store)
        remaining = sum(it["bytes"] for it in entries if it["rel"] in excluded)
        return {"bypass": True, "evicted": evicted, "retained_bytes": remaining}

    retained = sum(it["bytes"] for it in entries)
    candidates = sorted(
        (it for it in entries if it["rel"] not in excluded),
        key=lambda it: (it["last_used_ns"], it["rel"]),
    )
    for item in candidates:
        if retained <= max_bytes:
            break
        _io.safe_rmtree(item["path"], store)
        retained -= item["bytes"]
        evicted.append(item["rel"])
    _io.prune_empty_crate_dirs(store)
    return {"bypass": False, "evicted": evicted, "retained_bytes": retained}


def compute_engine_key(
    worktree_root: Path, *, rid: str, profile: str, env: dict[str, str] | None = None
) -> dict:
    """Compute Stamp-v2-backed engine cache key (never hashes realpath(native/target) or run_id)."""
    root = Path(worktree_root).resolve()
    stamp_mod = _load_stamp_module(root)
    manifest_path = root / "native/Cargo.toml"
    eff_env = dict(os.environ if env is None else env)
    stamp = stamp_mod.compute_stamp(
        manifest_path=manifest_path, package="ravia_native", lib_name="ravia_native",
        target_os="desktop", rid=rid, profile=profile, flavor="default", env=eff_env,
    )
    key_material = {
        "schema_version": SCHEMA_VERSION,
        "kind": "engine",
        "worktree": str(root),
        "rid": rid,
        "profile": profile,
        "flavor": "default",
        "stamp_version": stamp_mod.STAMP_VERSION,
        "stamp_digest": stamp["digest"],
    }
    return {
        "key": _canonical_json_sha256(key_material),
        "input_digest": stamp["digest"],
        "sources_digest": stamp["sources_digest"],
        "root_digest": stamp["root_digest"],
        "stamp_version": stamp_mod.STAMP_VERSION,
        "stamp_filename": stamp_mod.default_stamp_filename("desktop", rid, profile, "default"),
        "stamp_data": stamp["stamp_data"],
        "stamp_text": stamp["stamp_text"],
        "inputs_abs": stamp["inputs_abs"],
        "env_flags": stamp["env_flags"],
        "toolchain": stamp["toolchain"],
        "cargo_config": stamp["cargo_config"],
        "abi_version": stamp["abi_version"],
        "rid": rid,
        "profile": profile,
        "worktree": str(root),
        "schema_version": SCHEMA_VERSION,
    }


def compute_crate_key(
    worktree_root: Path,
    *,
    crate: str,
    profile: str,
    features: tuple[str, ...] = (),
    no_default_features: bool = False,
    env: dict[str, str] | None = None,
) -> dict:
    """Compute compatible Cargo-config crate cache key + current per-crate content digests (W52-GAP-02/04)."""
    root = Path(worktree_root).resolve()
    stamp_mod = _load_stamp_module(root)
    manifest_path = root / "native/Cargo.toml"
    eff_env = dict(os.environ if env is None else env)
    norm_features = tuple(sorted(set(f.strip() for f in features if f and f.strip())))
    state = stamp_mod.compute_crate_state(
        manifest_path=manifest_path, crate=crate, profile=profile,
        features=norm_features, no_default_features=bool(no_default_features), env=eff_env,
    )
    key_material = {
        "schema_version": SCHEMA_VERSION,
        "kind": "crate",
        "worktree": str(root),
        "crate": crate,
        "profile": profile,
        "features": list(norm_features),
        "no_default_features": bool(no_default_features),
        "stamp_version": stamp_mod.STAMP_VERSION,
        "cargo_config": state["cargo_config"],
        "toolchain": state["toolchain"],
        "abi_version": state["abi_version"],
        "env_flags": state["env_flags"],
    }
    return {
        "key": _canonical_json_sha256(key_material),
        "input_digest": state["digest"],
        "root_digest": state["root_digest"],
        "crate_digests": state["crate_digests"],
        "crate_reverse_deps": state["crate_reverse_deps"],
        "crates": state["crates"],
        "package": state["package"],
        "lib_name": state["lib_name"],
        "env_flags": state["env_flags"],
        "cargo_config": state["cargo_config"],
        "toolchain": state["toolchain"],
        "abi_version": state["abi_version"],
        "crate": crate,
        "profile": profile,
        "features": norm_features,
        "no_default_features": bool(no_default_features),
        "worktree": str(root),
        "schema_version": SCHEMA_VERSION,
        "stamp_version": stamp_mod.STAMP_VERSION,
    }


def _touch_last_used(entry_dir: Path, manifest: dict) -> None:
    updated = dict(manifest)
    updated["last_used_ns"] = time.time_ns()
    _io.write_json_atomic(entry_dir / "manifest.json", updated)


def prepare_engine(
    worktree_root: Path,
    run_id: str,
    scratch_native_dir: Path,
    *,
    rid: str,
    profile: str,
    env: dict[str, str] | None = None,
    max_bytes: int = DEFAULT_MAX_BYTES,
) -> dict:
    """Validate and restore cached engine outputs + Stamp v2 into disposable `scratch_native_dir`."""
    store = _io.verify_store_safety(worktree_root)
    schema_ok, schema_reason = _io.check_store_schema(store)
    if not schema_ok:
        return {
            "hit": False, "bypass": False, "schema_incompatible": True, "reason": schema_reason,
            "kind": "engine", "key": None, "input_digest": None, "run_id": run_id,
            "rid": rid, "profile": profile,
        }
    budget = enforce_budget(worktree_root, max_bytes)
    if budget["bypass"]:
        return {
            "hit": False, "bypass": True, "reason": "max_bytes=0", "kind": "engine",
            "key": None, "input_digest": None, "run_id": run_id, "rid": rid, "profile": profile,
        }
    key_info = compute_engine_key(worktree_root, rid=rid, profile=profile, env=env)
    entry_dir = store / "entries/engine" / key_info["key"]
    base = {
        "hit": False, "bypass": False, "kind": "engine", "key": key_info["key"],
        "input_digest": key_info["input_digest"], "key_info": key_info,
        "run_id": run_id, "rid": rid, "profile": profile,
    }
    if not os.path.lexists(entry_dir):
        return {**base, "reason": "miss"}

    ok, manifest, reason = _io.validate_entry(
        store, entry_dir,
        expected_kind="engine",
        expected_key=key_info["key"],
        expected_worktree=key_info["worktree"],
        expected_input_digest=key_info["input_digest"],
        expected_profile=profile,
        expected_stamp_version=key_info["stamp_version"],
    )
    if not ok or manifest is None:
        _io.safe_rmtree(entry_dir, store)
        return {**base, "reason": f"corrupt:{reason}"}

    dylib_name, static_name = _desktop_lib_names(rid)
    expected_targets = {
        f"{profile}/{dylib_name}",
        f"{profile}/{static_name}",
        f".ravia-stamps/{key_info['stamp_filename']}",
    }
    actual_targets = {f["target_rel"] for f in manifest["files"]}
    if not expected_targets.issubset(actual_targets):
        _io.safe_rmtree(entry_dir, store)
        return {**base, "reason": "corrupt:missing_engine_artifacts"}

    # Materialize via copy/CoW (never hard links) after SHA-256 verification.
    scratch_dir = Path(scratch_native_dir)
    scratch_dir.mkdir(parents=True, exist_ok=True)
    payload_dir = entry_dir / "payload"
    restored_files: list[str] = []
    lib_dsts: list[Path] = []
    stamp_dst: Path | None = None
    dylib_sha256 = ""
    for rec in manifest["files"]:
        src = payload_dir / rec["payload_rel"]
        dst = scratch_dir / rec["target_rel"]
        _io.copy_file_cow(src, dst)
        restored_files.append(rec["target_rel"])
        if rec["target_rel"] == f"{profile}/{dylib_name}":
            dylib_sha256 = rec["sha256"]
            lib_dsts.append(dst)
        elif rec["target_rel"] == f"{profile}/{static_name}":
            lib_dsts.append(dst)
        elif rec["target_rel"].startswith(".ravia-stamps/"):
            stamp_dst = dst

    # Set restored library mtimes to max(now, max_rust_input_mtime + 1.0, stamp_mtime + 1.0)
    # so MSBuild Inputs/Outputs never spuriously re-runs Cargo on touched/checked-out sources.
    max_input_mtime = 0.0
    for inp in key_info["inputs_abs"]:
        try:
            st = os.stat(inp)
            if st.st_mtime > max_input_mtime:
                max_input_mtime = st.st_mtime
        except OSError:
            pass
    stamp_mtime = stamp_dst.stat().st_mtime if (stamp_dst is not None and stamp_dst.is_file()) else 0.0
    lib_mtime = max(time.time(), max_input_mtime + 1.0, stamp_mtime + 1.0)
    for lib_path in lib_dsts:
        os.utime(lib_path, (lib_mtime, lib_mtime))

    _touch_last_used(entry_dir, manifest)
    return {
        **base,
        "hit": True,
        "reason": "hit",
        "entry_dir": str(entry_dir),
        "restored_files": sorted(restored_files),
        "engine_sha256": dylib_sha256,
    }


def prepare_crate(
    worktree_root: Path,
    run_id: str,
    scratch_native_dir: Path,
    *,
    crate: str,
    profile: str,
    features: tuple[str, ...] = (),
    no_default_features: bool = False,
    env: dict[str, str] | None = None,
    max_bytes: int = DEFAULT_MAX_BYTES,
) -> dict:
    """Validate, restore crate snapshot via copy/CoW, and invalidate any content-changed crates (W52-GAP-02)."""
    store = _io.verify_store_safety(worktree_root)
    schema_ok, schema_reason = _io.check_store_schema(store)
    if not schema_ok:
        return {
            "hit": False, "bypass": False, "schema_incompatible": True, "reason": schema_reason,
            "kind": "crate", "key": None, "input_digest": None, "run_id": run_id,
            "crate": crate, "profile": profile, "features": tuple(features),
            "no_default_features": bool(no_default_features),
            "invalidated_crates": [], "invalidated_paths": [],
        }
    budget = enforce_budget(worktree_root, max_bytes)
    if budget["bypass"]:
        return {
            "hit": False, "bypass": True, "reason": "max_bytes=0", "kind": "crate",
            "key": None, "input_digest": None, "run_id": run_id, "crate": crate,
            "profile": profile, "features": tuple(features),
            "no_default_features": bool(no_default_features),
            "invalidated_crates": [], "invalidated_paths": [],
        }
    stamp_mod = _load_stamp_module(worktree_root)
    key_info = compute_crate_key(
        worktree_root, crate=crate, profile=profile,
        features=features, no_default_features=no_default_features, env=env,
    )
    crate_token = stamp_mod.sanitize_token(crate)
    entry_dir = store / "entries/crate" / crate_token / key_info["key"]
    base = {
        "hit": False, "bypass": False, "kind": "crate", "key": key_info["key"],
        "input_digest": key_info["input_digest"], "key_info": key_info,
        "run_id": run_id, "crate": crate, "profile": profile,
        "features": key_info["features"], "no_default_features": key_info["no_default_features"],
        "invalidated_crates": [], "invalidated_paths": [],
    }
    if not os.path.lexists(entry_dir):
        return {**base, "reason": "miss"}

    ok, manifest, reason = _io.validate_entry(
        store, entry_dir,
        expected_kind="crate",
        expected_key=key_info["key"],
        expected_worktree=key_info["worktree"],
        expected_crate=crate,
        expected_profile=profile,
        expected_features=key_info["features"],
        expected_no_default_features=key_info["no_default_features"],
        expected_stamp_version=key_info["stamp_version"],
    )
    if not ok or manifest is None:
        _io.safe_rmtree(entry_dir, store)
        return {**base, "reason": f"corrupt:{reason}"}

    scratch_dir = Path(scratch_native_dir)
    scratch_dir.mkdir(parents=True, exist_ok=True)
    payload_dir = entry_dir / "payload"
    for rec in manifest["files"]:
        _io.copy_file_cow(payload_dir / rec["payload_rel"], scratch_dir / rec["target_rel"])

    # W52-GAP-02: compare current per-crate content digests, root_digest, and env_flags against snapshot.
    to_invalidate = stamp_mod.select_crates_to_invalidate(
        manifest.get("root_digest"),
        manifest.get("crate_digests"),
        manifest.get("env_flags"),
        key_info,
        prev_crates=set(manifest.get("crates", ())),
        include_root_package=False,
    )
    invalidated_paths: list[str] = []
    if to_invalidate:
        invalidated_paths = stamp_mod.invalidate_cargo_units(
            scratch_dir, profile, crate.replace("-", "_"), to_invalidate
        )

    _touch_last_used(entry_dir, manifest)
    return {
        **base,
        "hit": True,
        "reason": "partial_hit" if to_invalidate else "hit",
        "entry_dir": str(entry_dir),
        "invalidated_crates": sorted(to_invalidate),
        "invalidated_paths": invalidated_paths,
    }


def _begin_staging(
    store: Path,
    *,
    run_id: str,
    kind: str,
    key: str,
    crate: str | None,
    worktree: str,
    pre_input_digest: str,
    target_rel: str,
) -> tuple[Path, Path, dict]:
    _io.ensure_store_schema(store)
    staging_rel = f"staging/{run_id}"
    trash_rel = f"trash/{run_id}"
    staging_dir = _io.resolve_inside_store(store, staging_rel)
    if os.path.lexists(staging_dir):
        _io.safe_rmtree(staging_dir, store)
    rec_path = _io.resolve_inside_store(store, f"recovery/{run_id}.json")
    rec = {
        "schema_version": SCHEMA_VERSION,
        "run_id": run_id,
        "kind": kind,
        "key": key,
        "crate": crate,
        "worktree": worktree,
        "staging_dir": staging_rel,
        "target_entry_dir": target_rel,
        "trash_dir": trash_rel,
        "owner_pid": os.getpid(),
        "owner_started": _io.process_started(os.getpid()),
        "pre_input_digest": pre_input_digest,
        "state": "staging",
    }
    _io.write_json_atomic(rec_path, rec)
    (staging_dir / "payload").mkdir(parents=True, exist_ok=True)
    return staging_dir, rec_path, rec


def stage_engine(
    worktree_root: Path,
    run_id: str,
    prep: dict,
    scratch_native_dir: Path,
    *,
    env: dict[str, str] | None = None,
    max_bytes: int = DEFAULT_MAX_BYTES,
) -> dict | None:
    """Stage validated engine outputs into `staging/<run_id>/` after re-checking inputs for mid-run edits."""
    if not prep or prep.get("bypass") or prep.get("schema_incompatible") or max_bytes == 0:
        return None
    if prep.get("hit"):
        return None
    store = _io.verify_store_safety(worktree_root)
    schema_ok, _ = _io.check_store_schema(store)
    if not schema_ok:
        return None

    rid, profile = prep["rid"], prep["profile"]
    post_info = compute_engine_key(worktree_root, rid=rid, profile=profile, env=env)
    if post_info["input_digest"] != prep.get("input_digest") or post_info["key"] != prep.get("key"):
        return None  # Mid-run source/config edit: refuse publication!

    scratch_dir = Path(scratch_native_dir)
    dylib_name, static_name = _desktop_lib_names(rid)
    stamp_name = post_info["stamp_filename"]
    candidates = [
        (scratch_dir / profile / dylib_name, dylib_name, f"{profile}/{dylib_name}"),
        (scratch_dir / profile / static_name, static_name, f"{profile}/{static_name}"),
        (scratch_dir / ".ravia-stamps" / stamp_name, f".ravia-stamps/{stamp_name}", f".ravia-stamps/{stamp_name}"),
    ]
    for src, _, _ in candidates:
        if not src.is_file() or os.path.islink(src):
            return None

    # Verify stamp file matches Stamp v2 and current input digest before staging.
    stamp_mod = _load_stamp_module(worktree_root)
    parsed_stamp = stamp_mod.parse_stamp_text(candidates[2][0].read_text(encoding="utf-8"))
    if parsed_stamp is None or parsed_stamp.get("digest") != post_info["input_digest"]:
        return None

    est_bytes = sum(src.stat().st_size for src, _, _ in candidates)
    if est_bytes > max_bytes:
        return None  # Oversized candidate: skip cleanly without evicting valid entries!

    target_rel = f"entries/engine/{post_info['key']}"
    staging_dir, rec_path, _ = _begin_staging(
        store, run_id=run_id, kind="engine", key=post_info["key"], crate=None,
        worktree=post_info["worktree"], pre_input_digest=post_info["input_digest"], target_rel=target_rel,
    )
    payload_dir = staging_dir / "payload"
    file_records: list[dict] = []
    for src, payload_rel, target_file_rel in candidates:
        dst = payload_dir / payload_rel
        _io.copy_file_cow(src, dst)
        file_records.append({
            "payload_rel": payload_rel,
            "target_rel": target_file_rel,
            "size": dst.stat().st_size,
            "sha256": _io.sha256_file(dst),
        })
    now_ns = time.time_ns()
    manifest = {
        "schema_version": SCHEMA_VERSION,
        "kind": "engine",
        "key": post_info["key"],
        "worktree": post_info["worktree"],
        "run_id": run_id,
        "rid": rid,
        "profile": profile,
        "stamp_version": post_info["stamp_version"],
        "stamp_filename": stamp_name,
        "input_digest": post_info["input_digest"],
        "env_flags": post_info["env_flags"],
        "abi_version": post_info["abi_version"],
        "created_ns": now_ns,
        "last_used_ns": now_ns,
        "files": file_records,
    }
    _io.write_json_atomic(staging_dir / "manifest.json", manifest)
    total_bytes = _io.dir_bytes(staging_dir)
    if total_bytes > max_bytes:
        abort_staging(worktree_root, run_id, {"staging_dir": str(staging_dir), "recovery_file": str(rec_path)})
        return None
    return {
        "run_id": run_id,
        "kind": "engine",
        "key": post_info["key"],
        "staging_dir": str(staging_dir),
        "target_entry_dir": str(store / target_rel),
        "target_rel": target_rel,
        "recovery_file": str(rec_path),
        "total_bytes": total_bytes,
    }


def stage_crate(
    worktree_root: Path,
    run_id: str,
    prep: dict,
    scratch_native_dir: Path,
    *,
    env: dict[str, str] | None = None,
    max_bytes: int = DEFAULT_MAX_BYTES,
) -> dict | None:
    """Stage validated crate target snapshot into `staging/<run_id>/` after re-checking inputs."""
    if not prep or prep.get("bypass") or prep.get("schema_incompatible") or max_bytes == 0:
        return None
    if prep.get("hit") and not prep.get("invalidated_crates"):
        return None  # Exact hit with zero recompilation: keep existing snapshot warm.
    store = _io.verify_store_safety(worktree_root)
    schema_ok, _ = _io.check_store_schema(store)
    if not schema_ok:
        return None

    crate = prep["crate"]
    profile = prep["profile"]
    features = tuple(prep.get("features", ()))
    no_default = bool(prep.get("no_default_features", False))
    post_info = compute_crate_key(
        worktree_root, crate=crate, profile=profile,
        features=features, no_default_features=no_default, env=env,
    )
    if post_info["input_digest"] != prep.get("input_digest") or post_info["key"] != prep.get("key"):
        return None  # Mid-run source/config edit: refuse publication!

    scratch_dir = Path(scratch_native_dir)
    files = _io.collect_crate_snapshot_files(scratch_dir, profile)
    if not files:
        return None
    est_bytes = sum(src.stat().st_size for src, _ in files)
    if est_bytes > max_bytes:
        return None  # Oversized candidate: skip cleanly without evicting valid entries!

    stamp_mod = _load_stamp_module(worktree_root)
    crate_token = stamp_mod.sanitize_token(crate)
    target_rel = f"entries/crate/{crate_token}/{post_info['key']}"
    staging_dir, rec_path, _ = _begin_staging(
        store, run_id=run_id, kind="crate", key=post_info["key"], crate=crate,
        worktree=post_info["worktree"], pre_input_digest=post_info["input_digest"], target_rel=target_rel,
    )
    payload_dir = staging_dir / "payload"
    file_records: list[dict] = []
    for src, rel in files:
        dst = payload_dir / rel
        _io.copy_file_cow(src, dst)
        file_records.append({
            "payload_rel": rel,
            "target_rel": rel,
            "size": dst.stat().st_size,
            "sha256": _io.sha256_file(dst),
        })
    now_ns = time.time_ns()
    manifest = {
        "schema_version": SCHEMA_VERSION,
        "kind": "crate",
        "key": post_info["key"],
        "crate": crate,
        "profile": profile,
        "features": list(post_info["features"]),
        "no_default_features": post_info["no_default_features"],
        "worktree": post_info["worktree"],
        "run_id": run_id,
        "stamp_version": post_info["stamp_version"],
        "input_digest": post_info["input_digest"],
        "root_digest": post_info["root_digest"],
        "crate_digests": post_info["crate_digests"],
        "crate_reverse_deps": post_info["crate_reverse_deps"],
        "crates": post_info["crates"],
        "env_flags": post_info["env_flags"],
        "abi_version": post_info["abi_version"],
        "created_ns": now_ns,
        "last_used_ns": now_ns,
        "files": file_records,
    }
    _io.write_json_atomic(staging_dir / "manifest.json", manifest)
    total_bytes = _io.dir_bytes(staging_dir)
    if total_bytes > max_bytes:
        abort_staging(worktree_root, run_id, {"staging_dir": str(staging_dir), "recovery_file": str(rec_path)})
        return None
    return {
        "run_id": run_id,
        "kind": "crate",
        "key": post_info["key"],
        "crate": crate,
        "staging_dir": str(staging_dir),
        "target_entry_dir": str(store / target_rel),
        "target_rel": target_rel,
        "recovery_file": str(rec_path),
        "total_bytes": total_bytes,
    }


def abort_staging(worktree_root: Path, run_id: str, staged: dict | None = None) -> None:
    """Discard unpublished staging & recovery records while preserving any prior valid entry."""
    store = _io.verify_store_safety(worktree_root)
    if not store.is_dir():
        return
    trash_dir = _io.resolve_inside_store(store, f"trash/{run_id}")
    rec_path = _io.resolve_inside_store(store, f"recovery/{run_id}.json")
    target_rel = staged.get("target_rel") if isinstance(staged, dict) else None
    if not target_rel and rec_path.is_file():
        try:
            rec_obj = json.loads(rec_path.read_text(encoding="utf-8"))
            if isinstance(rec_obj, dict):
                target_rel = rec_obj.get("target_entry_dir")
        except (OSError, ValueError):
            pass
    # L1: if a swap failed after moving the prior valid entry into trash, restore it before cleanup.
    if target_rel and os.path.lexists(trash_dir):
        target_dir = _io.resolve_inside_store(store, target_rel)
        if not os.path.lexists(target_dir):
            target_dir.parent.mkdir(parents=True, exist_ok=True)
            os.rename(trash_dir, target_dir)
    for rel in (f"staging/{run_id}", f"trash/{run_id}"):
        p = _io.resolve_inside_store(store, rel)
        if os.path.lexists(p):
            _io.safe_rmtree(p, store)
    if os.path.lexists(rec_path):
        rec_path.unlink(missing_ok=True)


def commit_publish(
    worktree_root: Path,
    run_id: str,
    staged: dict | None,
    *,
    max_bytes: int = DEFAULT_MAX_BYTES,
) -> dict:
    """Atomically publish a validated staging entry after command exit 0 and clean scratch disposal."""
    if staged is None:
        return {"published": False, "reason": "nothing_staged", "evicted": [], "bytes": 0}
    store = _io.verify_store_safety(worktree_root)
    if max_bytes == 0:
        abort_staging(worktree_root, run_id, staged)
        enforce_budget(worktree_root, 0)
        return {"published": False, "reason": "max_bytes=0", "evicted": [], "bytes": 0}

    staging_dir = _io.resolve_inside_store(store, f"staging/{run_id}")
    target_rel = staged["target_rel"]
    target_dir = _io.resolve_inside_store(store, target_rel)
    trash_dir = _io.resolve_inside_store(store, f"trash/{run_id}")
    rec_path = _io.resolve_inside_store(store, f"recovery/{run_id}.json")

    ok, _, reason = _io.validate_entry(
        store, staging_dir,
        expected_kind=staged.get("kind"),
        expected_key=staged.get("key"),
        expected_worktree=str(Path(worktree_root).resolve()),
    )
    if not ok:
        abort_staging(worktree_root, run_id, staged)
        return {"published": False, "reason": f"invalid_staging:{reason}", "evicted": [], "bytes": 0}

    new_bytes = _io.dir_bytes(staging_dir)
    if new_bytes > max_bytes:
        abort_staging(worktree_root, run_id, staged)
        return {"published": False, "reason": "oversized", "evicted": [], "bytes": 0}

    # Evict LRU entries until (retained_without_target + new_bytes) <= max_bytes.
    prior_bytes = _io.dir_bytes(target_dir) if target_dir.is_dir() else 0
    allowed_existing = max_bytes - new_bytes + prior_bytes
    evict_res = enforce_budget(worktree_root, allowed_existing, exclude_rels={target_rel})

    # Update recovery record before rename, swap atomically via trash backup, clean trash, unlink recovery.
    if rec_path.is_file():
        try:
            rec = json.loads(rec_path.read_text(encoding="utf-8"))
            if isinstance(rec, dict):
                rec["state"] = "publishing"
                _io.write_json_atomic(rec_path, rec)
        except (OSError, ValueError):
            pass

    target_dir.parent.mkdir(parents=True, exist_ok=True)
    moved_prior = False
    if os.path.lexists(target_dir):
        trash_dir.parent.mkdir(parents=True, exist_ok=True)
        if os.path.lexists(trash_dir):
            _io.safe_rmtree(trash_dir, store)
        os.rename(target_dir, trash_dir)
        moved_prior = True
    try:
        os.rename(staging_dir, target_dir)
    except OSError:
        if moved_prior and os.path.lexists(trash_dir) and not os.path.lexists(target_dir):
            os.rename(trash_dir, target_dir)
        raise
    if os.path.lexists(trash_dir):
        _io.safe_rmtree(trash_dir, store)
    rec_path.unlink(missing_ok=True)
    return {
        "published": True,
        "kind": staged["kind"],
        "key": staged["key"],
        "bytes": new_bytes,
        "evicted": evict_res["evicted"],
    }
