"""Unit, resilience, and live-Cargo tests for the bounded worktree-local developer cache
(`tools/validation/developer_cache.py` & `developer_cache_io.py`), covering W5.2 R1-R8, S1-S5,
W52-GAP-02/04/05, and C2-C3."""

from __future__ import annotations

try:
    import fcntl
except ImportError:  # pragma: no cover
    fcntl = None
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import unittest
import unittest.mock

sys.dont_write_bytecode = True
TOOLS_VALIDATION = Path(__file__).resolve().parents[1]
if str(TOOLS_VALIDATION) not in sys.path:
    sys.path.insert(0, str(TOOLS_VALIDATION))

import developer_cache as dc
import developer_cache_io as dcio

REPO_ROOT = Path(__file__).resolve().parents[3]
STAMP_SRC = REPO_ROOT / "tools/ravia-native-stamp.py"


def _write(path: Path, content: str | bytes) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    if isinstance(content, bytes):
        path.write_bytes(content)
    else:
        path.write_text(content, encoding="utf-8")
    return path


def _clean_env(tmp_root: Path, **extra: str) -> dict[str, str]:
    env = {
        k: v for k, v in os.environ.items()
        if k not in (
            "RAVIA_BASISU_FULL_INIT", "RUSTFLAGS", "CARGO_ENCODED_RUSTFLAGS",
            "RUSTC_WRAPPER", "CARGO_BUILD_RUSTC_WRAPPER", "CC", "CXX", "AR", "RANLIB",
            "FILTER", "RaviaEnableSoftwareRenderer", "CARGO_TARGET_DIR", "RAVIA_CARGO_TARGET_DIR",
            "RAVIA_DEV_CACHE", "RAVIA_DEV_CACHE_MAX_BYTES",
        )
        and not k.startswith(("CARGO_TARGET_", "CC_", "CXX_", "AR_", "RANLIB_", "CFLAGS", "CXXFLAGS"))
    }
    env["CARGO_HOME"] = str(tmp_root / "empty-cargo-home")
    env.update(extra)
    return env


def _make_worktree(root: Path, *, with_three_gpu_software: bool = True) -> Path:
    """Create a self-contained disposable worktree with real `ravia-native-stamp.py`."""
    (root / "tools").mkdir(parents=True, exist_ok=True)
    shutil.copy2(STAMP_SRC, root / "tools/ravia-native-stamp.py")
    _write(root / "Directory.Build.props", "<Project><PropertyGroup><RaviaNativeAbiVersion>1</RaviaNativeAbiVersion></PropertyGroup></Project>\n")
    _write(root / "tools/ravia-cargo-build.sh", "#!/bin/sh\necho ok\n")
    _write(root / "tools/ravia-macos-rustc.sh", "#!/bin/sh\necho wrap\n")

    native = root / "native"
    if with_three_gpu_software:
        _write(
            native / "Cargo.toml",
            """[workspace]
members = ["ravia_frame", "ravia_gpu", "ravia_software", "ravia_three", "ravia_native"]
resolver = "2"
""",
        )
        _write(native / "Cargo.lock", "version = 4\n")
        _write(native / "ravia_frame/Cargo.toml", '[package]\nname = "ravia_frame"\nversion = "0.1.0"\nedition = "2021"\n')
        _write(native / "ravia_frame/src/lib.rs", "pub fn frame_id() -> u32 { 1 }\n")
        for name in ("ravia_gpu", "ravia_software"):
            _write(
                native / f"{name}/Cargo.toml",
                f'[package]\nname = "{name}"\nversion = "0.1.0"\nedition = "2021"\n\n'
                f'[features]\ndefault = []\nextra = []\n\n'
                f'[dependencies]\nravia_frame = {{ path = "../ravia_frame" }}\n',
            )
            _write(native / f"{name}/src/lib.rs", f"pub fn id() -> u32 {{ ravia_frame::frame_id() + 1 }}\n")
        _write(
            native / "ravia_three/Cargo.toml",
            '[package]\nname = "ravia_three"\nversion = "0.1.0"\nedition = "2021"\n\n'
            '[features]\ndefault = ["basisu"]\nbasisu = []\n',
        )
        _write(native / "ravia_three/build.rs", "fn main() {}\n")
        _write(native / "ravia_three/src/lib.rs", "pub fn three_id() -> u32 { 1001 }\n")
        _write(
            native / "ravia_native/Cargo.toml",
            """[package]
name = "ravia_native"
version = "0.1.0"
edition = "2021"

[lib]
name = "ravia_native"
crate-type = ["staticlib", "cdylib"]

[dependencies]
ravia_frame = { path = "../ravia_frame" }
ravia_gpu = { path = "../ravia_gpu" }
ravia_software = { path = "../ravia_software" }
ravia_three = { path = "../ravia_three" }
""",
        )
        _write(native / "ravia_native/src/lib.rs", "pub fn root() -> u32 { ravia_three::three_id() }\n")
    return root


def _seed_engine_scratch(wt: Path, scratch: Path, rid: str, profile: str, env: dict[str, str], payload: bytes = b"dylib-v1") -> None:
    stamp_mod = dc._load_stamp_module(wt)
    dylib_name, static_name = dc._desktop_lib_names(rid)
    stamp_mod.sync_stamp(
        wt / "native/Cargo.toml", scratch, "ravia_native", "ravia_native",
        "desktop", rid, profile, "default", env=env,
    )
    _write(scratch / profile / dylib_name, payload)
    _write(scratch / profile / static_name, b"static-" + payload)


def _seed_crate_scratch(scratch: Path, crate: str, profile: str = "debug", marker: bytes = b"bin-v1") -> None:
    _write(scratch / ".rustc_info.json", '{"rustc":"1.0"}\n')
    _write(scratch / profile / "deps" / f"lib{crate}-0123456789abcdef.rlib", marker)
    _write(scratch / profile / "deps" / f"{crate}-0123456789abcdef", marker)
    _write(scratch / profile / ".fingerprint" / f"{crate}-0123456789abcdef" / "invoked.timestamp", b"ts")
    _write(scratch / profile / "build" / f"{crate}-0123456789abcdef" / "out" / "gen.rs", b"// gen\n")
    # External dependency that should stay warm across leaf crate edits:
    _write(scratch / profile / "deps" / "libwgpu_core-fedcba9876543210.rlib", b"ext-wgpu")
    _write(scratch / profile / ".fingerprint" / "wgpu_core-fedcba9876543210" / "invoked.timestamp", b"ext")
    # Forbidden files that MUST NOT be copied into developer cache entries:
    _write(scratch / profile / ".cargo-lock", b"lock")
    _write(scratch / profile / "incremental" / f"{crate}-abc" / "s-1" / "lock", b"inc-lock")
    _write(scratch / profile / "deps" / "report.trx", b"<TestRun/>")
    _write(scratch / profile / "deps" / "hits.profraw", b"prof")


class DeveloperCacheTests(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = Path(tempfile.mkdtemp(prefix="ravia-dev-cache-test-"))
        self.addCleanup(lambda: shutil.rmtree(self.tmp, ignore_errors=True))
        self.wt = _make_worktree(self.tmp / "wt1")
        self.env = _clean_env(self.tmp)
        self.rid = "osx-arm64"

    def test_max_bytes_from_env_defaults_zero_and_validation(self) -> None:
        self.assertEqual(dc.DEFAULT_MAX_BYTES, 4 * 1024 * 1024 * 1024)
        self.assertEqual(dc.SCHEMA_VERSION, 1)
        self.assertEqual(dc.DEFAULT_MAX_BYTES, dc.max_bytes_from_env({}))
        self.assertEqual(0, dc.max_bytes_from_env({"RAVIA_DEV_CACHE_MAX_BYTES": "0"}))
        self.assertEqual(1024, dc.max_bytes_from_env({"RAVIA_DEV_CACHE_MAX_BYTES": "1024"}))
        with self.assertRaises(ValueError):
            dc.max_bytes_from_env({"RAVIA_DEV_CACHE_MAX_BYTES": "-1"})

    def test_engine_miss_publish_hit_cow_isolation_mtime_clamping_and_new_scratch_stamp_verify(self) -> None:
        scratch1 = self.tmp / "runs/run00001/native"
        prep1 = dc.prepare_engine(self.wt, "run00001", scratch1, rid=self.rid, profile="debug", env=self.env)
        self.assertFalse(prep1["hit"])
        self.assertEqual("miss", prep1["reason"])

        _seed_engine_scratch(self.wt, scratch1, self.rid, "debug", self.env, payload=b"engine-bytes-v1")
        staged1 = dc.stage_engine(self.wt, "run00001", prep1, scratch1, env=self.env)
        self.assertIsNotNone(staged1)
        pub1 = dc.commit_publish(self.wt, "run00001", staged1)
        self.assertTrue(pub1["published"])
        self.assertFalse((self.wt / "artifacts/rust-developer/recovery/run00001.json").exists())
        self.assertFalse((self.wt / "artifacts/rust-developer/staging/run00001").exists())

        # Touch a native input file to a future mtime (without changing content!) before Run 2.
        touched_src = self.wt / "native/ravia_native/src/lib.rs"
        future_mtime = time.time() + 120.0
        os.utime(touched_src, (future_mtime, future_mtime))

        # Run 2 in a brand-new disposable scratch root -> MUST hit, copy/CoW (distinct inode, isolated mutation),
        # clamp restored library mtimes strictly newer than future_mtime and stamp_mtime, and verify Stamp v2 changed==False!
        scratch2 = self.tmp / "runs/run00002/native"
        prep2 = dc.prepare_engine(self.wt, "run00002", scratch2, rid=self.rid, profile="debug", env=self.env)
        self.assertTrue(prep2["hit"])
        self.assertEqual("hit", prep2["reason"])

        dylib_name, static_name = dc._desktop_lib_names(self.rid)
        restored_dylib = scratch2 / "debug" / dylib_name
        restored_static = scratch2 / "debug" / static_name
        cached_dylib = Path(prep2["entry_dir"]) / "payload" / dylib_name
        stamp_dst = scratch2 / ".ravia-stamps" / prep2["key_info"]["stamp_filename"]

        # Verify restored mtimes beat future source mtime and stamp mtime (prevents spurious MSBuild Cargo run).
        self.assertGreaterEqual(restored_dylib.stat().st_mtime, future_mtime + 0.5)
        self.assertGreaterEqual(restored_static.stat().st_mtime, future_mtime + 0.5)
        self.assertGreater(restored_dylib.stat().st_mtime, stamp_dst.stat().st_mtime)

        # Verify Stamp v2 verifies cleanly in the new scratch dir with 0 invalidations!
        stamp_mod = dc._load_stamp_module(self.wt)
        check = stamp_mod.sync_stamp(
            self.wt / "native/Cargo.toml", scratch2, "ravia_native", "ravia_native",
            "desktop", self.rid, "debug", "default", env=self.env,
        )
        self.assertFalse(check["changed"])
        self.assertEqual([], check["invalidated"])

        # Verify copy / CoW (NEVER writable hard links): distinct inode + mutating scratch NEVER mutates cache entry!
        self.assertNotEqual(cached_dylib.stat().st_ino, restored_dylib.stat().st_ino)
        self.assertEqual(1, cached_dylib.stat().st_nlink)
        restored_dylib.write_bytes(b"mutated-in-scratch")
        self.assertEqual(b"engine-bytes-v1", cached_dylib.read_bytes())

    def test_engine_key_s3_s4_s5_and_gap04_run_id_exclusion(self) -> None:
        base = dc.compute_engine_key(self.wt, rid=self.rid, profile="debug", env=self.env)

        # S5 & GAP-04: managed .cs edit, FILTER, RaviaEnableSoftwareRenderer, RAVIA_RUN_ID, CARGO_TARGET_DIR keep key identical.
        _write(self.wt / "src/Ravia.Controls/DataGrid.Render.cs", "class D { int v = 9; }\n")
        noisy_env = dict(
            self.env,
            FILTER="DataGridTests",
            RaviaEnableSoftwareRenderer="false",
            RAVIA_RUN_ID="1234abcd",
            CARGO_TARGET_DIR=str(self.tmp / "artifacts/rust-runs/1234abcd/native"),
        )
        same = dc.compute_engine_key(self.wt, rid=self.rid, profile="debug", env=noisy_env)
        self.assertEqual(base["key"], same["key"])

        # S3 & S4: RAVIA_BASISU_FULL_INIT, RUSTFLAGS, profile change produce distinct keys.
        self.assertNotEqual(
            base["key"],
            dc.compute_engine_key(self.wt, rid=self.rid, profile="debug", env=dict(self.env, RAVIA_BASISU_FULL_INIT="1"))["key"],
        )
        self.assertNotEqual(
            base["key"],
            dc.compute_engine_key(self.wt, rid=self.rid, profile="debug", env=dict(self.env, RUSTFLAGS="-C lto=off"))["key"],
        )
        self.assertNotEqual(
            base["key"],
            dc.compute_engine_key(self.wt, rid=self.rid, profile="release", env=self.env)["key"],
        )

    def test_r1_corrupt_entry_and_incompatible_schema_rejection(self) -> None:
        # Populate valid engine entry.
        s1 = self.tmp / "runs/r1a/native"
        prep1 = dc.prepare_engine(self.wt, "r1a", s1, rid=self.rid, profile="debug", env=self.env)
        _seed_engine_scratch(self.wt, s1, self.rid, "debug", self.env, payload=b"good-engine")
        dc.commit_publish(self.wt, "r1a", dc.stage_engine(self.wt, "r1a", prep1, s1, env=self.env))

        entry_dir = self.wt / "artifacts/rust-developer/entries/engine" / prep1["key"]
        dylib_name, _ = dc._desktop_lib_names(self.rid)

        # Case 1a: Bit-flipped payload -> rejected cleanly, entry removed, scratch does NOT receive corrupt bytes.
        (entry_dir / "payload" / dylib_name).write_bytes(b"corrupt-eng")
        s2 = self.tmp / "runs/r1b/native"
        prep2 = dc.prepare_engine(self.wt, "r1b", s2, rid=self.rid, profile="debug", env=self.env)
        self.assertFalse(prep2["hit"])
        self.assertTrue(prep2["reason"].startswith("corrupt:"), prep2["reason"])
        self.assertFalse(entry_dir.exists())
        self.assertFalse((s2 / "debug" / dylib_name).exists())

        # Republish cleanly and corrupt manifest.json (truncated JSON) -> rejected cleanly.
        _seed_engine_scratch(self.wt, s2, self.rid, "debug", self.env, payload=b"good-engine-2")
        dc.commit_publish(self.wt, "r1b", dc.stage_engine(self.wt, "r1b", prep2, s2, env=self.env))
        (entry_dir / "manifest.json").write_text("{truncated", encoding="utf-8")
        s3 = self.tmp / "runs/r1c/native"
        prep3 = dc.prepare_engine(self.wt, "r1c", s3, rid=self.rid, profile="debug", env=self.env)
        self.assertFalse(prep3["hit"])
        self.assertTrue(prep3["reason"].startswith("corrupt:"))

        # Republish cleanly and inject unexpected extra file in payload/ -> rejected cleanly.
        _seed_engine_scratch(self.wt, s3, self.rid, "debug", self.env, payload=b"good-engine-3")
        dc.commit_publish(self.wt, "r1c", dc.stage_engine(self.wt, "r1c", prep3, s3, env=self.env))
        _write(entry_dir / "payload/sneaky.trx", "<TestRun/>")
        s4 = self.tmp / "runs/r1d/native"
        prep4 = dc.prepare_engine(self.wt, "r1d", s4, rid=self.rid, profile="debug", env=self.env)
        self.assertFalse(prep4["hit"])
        self.assertTrue(prep4["reason"].startswith("corrupt:"))

        # Incompatible schema.json disables reuse & staging cleanly.
        _write(self.wt / "artifacts/rust-developer/schema.json", json.dumps({"schema_version": 99}))
        prep5 = dc.prepare_engine(self.wt, "r1e", self.tmp / "runs/r1e/native", rid=self.rid, profile="debug", env=self.env)
        self.assertFalse(prep5["hit"])
        self.assertTrue(prep5.get("schema_incompatible"))
        self.assertIsNone(dc.stage_engine(self.wt, "r1e", prep5, s3, env=self.env))

    def test_r2_interruption_before_rename_preserves_prior_valid_entry(self) -> None:
        # Publish prior valid entry first.
        s1 = self.tmp / "runs/r2a/native"
        prep1 = dc.prepare_engine(self.wt, "r2a", s1, rid=self.rid, profile="debug", env=self.env)
        _seed_engine_scratch(self.wt, s1, self.rid, "debug", self.env, payload=b"prior-valid")
        dc.commit_publish(self.wt, "r2a", dc.stage_engine(self.wt, "r2a", prep1, s1, env=self.env))

        # Simulate crash during staging of a second run BEFORE atomic rename (dead owner PID).
        store = self.wt / "artifacts/rust-developer"
        _write(store / "staging/dead0001/payload/partial.bin", b"partial")
        _write(
            store / "recovery/dead0001.json",
            json.dumps({
                "schema_version": 1, "run_id": "dead0001", "kind": "engine", "key": prep1["key"],
                "worktree": str(self.wt.resolve()), "staging_dir": "staging/dead0001",
                "target_entry_dir": f"entries/engine/{prep1['key']}", "trash_dir": "trash/dead0001",
                "owner_pid": 999999, "owner_started": "Mon Jan  1 00:00:00 1990", "state": "staging",
            }),
        )
        notes = dc.recover(self.wt)
        self.assertTrue(any("interrupted before rename" in n for n in notes), notes)
        self.assertFalse((store / "staging/dead0001").exists())
        self.assertFalse((store / "recovery/dead0001.json").exists())

        # Prior valid entry MUST still hit!
        s2 = self.tmp / "runs/r2b/native"
        prep2 = dc.prepare_engine(self.wt, "r2b", s2, rid=self.rid, profile="debug", env=self.env)
        self.assertTrue(prep2["hit"])

    def test_r3_interruption_after_rename_keeps_valid_and_deletes_corrupt_target(self) -> None:
        # Case 3a: Valid target entry after rename, recovery record still present -> keep target, unlink record.
        s1 = self.tmp / "runs/r3a/native"
        prep1 = dc.prepare_engine(self.wt, "r3a", s1, rid=self.rid, profile="debug", env=self.env)
        _seed_engine_scratch(self.wt, s1, self.rid, "debug", self.env, payload=b"post-rename-valid")
        dc.commit_publish(self.wt, "r3a", dc.stage_engine(self.wt, "r3a", prep1, s1, env=self.env))

        store = self.wt / "artifacts/rust-developer"
        _write(store / "trash/dead0002/old.bin", b"old-trash")
        _write(
            store / "recovery/dead0002.json",
            json.dumps({
                "schema_version": 1, "run_id": "dead0002", "kind": "engine", "key": prep1["key"],
                "worktree": str(self.wt.resolve()), "staging_dir": "staging/dead0002",
                "target_entry_dir": f"entries/engine/{prep1['key']}", "trash_dir": "trash/dead0002",
                "owner_pid": 999999, "owner_started": "Mon Jan  1 00:00:00 1990", "state": "publishing",
            }),
        )
        notes_ok = dc.recover(self.wt)
        self.assertTrue(any("verified post-rename entry" in n for n in notes_ok), notes_ok)
        self.assertFalse((store / "recovery/dead0002.json").exists())
        self.assertFalse((store / "trash/dead0002").exists())
        self.assertTrue((store / "entries/engine" / prep1["key"]).is_dir())

        # Case 3b: Corrupt/incomplete target entry after rename -> delete target, unlink record.
        dylib_name, _ = dc._desktop_lib_names(self.rid)
        (store / "entries/engine" / prep1["key"] / "payload" / dylib_name).write_bytes(b"corrupted!")
        _write(
            store / "recovery/dead0003.json",
            json.dumps({
                "schema_version": 1, "run_id": "dead0003", "kind": "engine", "key": prep1["key"],
                "worktree": str(self.wt.resolve()), "staging_dir": "staging/dead0003",
                "target_entry_dir": f"entries/engine/{prep1['key']}", "trash_dir": "trash/dead0003",
                "owner_pid": 999999, "owner_started": "Mon Jan  1 00:00:00 1990", "state": "publishing",
            }),
        )
        notes_bad = dc.recover(self.wt)
        self.assertTrue(any("removed incomplete/corrupt post-rename entry" in n for n in notes_bad), notes_bad)
        self.assertFalse((store / "entries/engine" / prep1["key"]).exists())
        self.assertFalse((store / "recovery/dead0003.json").exists())

    def test_mid_run_source_edit_refuses_engine_and_crate_publication(self) -> None:
        # Engine mid-run edit:
        s1 = self.tmp / "runs/mid1/native"
        prep_e = dc.prepare_engine(self.wt, "mid1", s1, rid=self.rid, profile="debug", env=self.env)
        _seed_engine_scratch(self.wt, s1, self.rid, "debug", self.env, payload=b"mid-engine")
        _write(self.wt / "native/ravia_native/src/lib.rs", "pub fn root() -> u32 { 9999 }\n")
        self.assertIsNone(dc.stage_engine(self.wt, "mid1", prep_e, s1, env=self.env))
        self.assertEqual(0, dc.stats(self.wt)["entry_count"])

        # Crate mid-run edit:
        s2 = self.tmp / "runs/mid2/native"
        prep_c = dc.prepare_crate(self.wt, "mid2", s2, crate="ravia_three", profile="debug", env=self.env)
        _seed_crate_scratch(s2, "ravia_three")
        _write(self.wt / "native/ravia_three/src/lib.rs", "pub fn three_id() -> u32 { 8888 }\n")
        self.assertIsNone(dc.stage_crate(self.wt, "mid2", prep_c, s2, env=self.env))
        self.assertEqual(0, dc.stats(self.wt)["entry_count"])

    def test_r5_over_budget_lru_eviction_and_oversized_candidate_skip(self) -> None:
        # Publish 3 distinct engine entries (via distinct RUSTFLAGS) of known sizes.
        entries: list[tuple[str, dict]] = []
        for idx, flag in enumerate(("opt-a", "opt-b", "opt-c")):
            env_i = dict(self.env, RUSTFLAGS=f"-C metadata={flag}")
            run_id = f"lru0000{idx}"
            s_dir = self.tmp / f"runs/{run_id}/native"
            prep = dc.prepare_engine(self.wt, run_id, s_dir, rid=self.rid, profile="debug", env=env_i)
            _seed_engine_scratch(self.wt, s_dir, self.rid, "debug", env_i, payload=(b"x" * 20_000))
            staged = dc.stage_engine(self.wt, run_id, prep, s_dir, env=env_i)
            pub = dc.commit_publish(self.wt, run_id, staged)
            self.assertTrue(pub["published"])
            entries.append((prep["key"], env_i))
            time.sleep(0.01)

        # Touch entry 0 so LRU order becomes: entry 1 (oldest), entry 2, entry 0 (newest)!
        hit0 = dc.prepare_engine(self.wt, "touch000", self.tmp / "runs/touch000/native", rid=self.rid, profile="debug", env=entries[0][1])
        self.assertTrue(hit0["hit"])
        st_all = dc.stats(self.wt)
        self.assertEqual(3, st_all["entry_count"])
        per_entry = st_all["retained_bytes"] // 3

        # Lower budget to fit 2 entries -> MUST evict entry 1 (oldest) BEFORE lookup, keeping entries 0 and 2!
        cap_two = int(per_entry * 2.3)
        ev = dc.enforce_budget(self.wt, cap_two)
        self.assertFalse(ev["bypass"])
        self.assertEqual([f"entries/engine/{entries[1][0]}"], ev["evicted"])
        self.assertLessEqual(ev["retained_bytes"], cap_two)
        self.assertEqual(2, dc.stats(self.wt)["entry_count"])

        # Oversized single candidate (> cap_two) MUST skip cleanly WITHOUT evicting the 2 valid entries!
        env_big = dict(self.env, RUSTFLAGS="-C metadata=oversized")
        s_big = self.tmp / "runs/big00001/native"
        prep_big = dc.prepare_engine(self.wt, "big00001", s_big, rid=self.rid, profile="debug", env=env_big, max_bytes=cap_two)
        _seed_engine_scratch(self.wt, s_big, self.rid, "debug", env_big, payload=(b"Z" * (cap_two + 50_000)))
        self.assertIsNone(dc.stage_engine(self.wt, "big00001", prep_big, s_big, env=env_big, max_bytes=cap_two))
        self.assertEqual(2, dc.stats(self.wt)["entry_count"], "oversized skip must not evict valid entries")

    def test_r6_max_bytes_zero_purges_and_bypasses(self) -> None:
        s1 = self.tmp / "runs/z1/native"
        prep1 = dc.prepare_engine(self.wt, "z1", s1, rid=self.rid, profile="debug", env=self.env)
        _seed_engine_scratch(self.wt, s1, self.rid, "debug", self.env, payload=b"will-purge")
        dc.commit_publish(self.wt, "z1", dc.stage_engine(self.wt, "z1", prep1, s1, env=self.env))
        self.assertEqual(1, dc.stats(self.wt)["entry_count"])

        prep_zero = dc.prepare_engine(self.wt, "z2", self.tmp / "runs/z2/native", rid=self.rid, profile="debug", env=self.env, max_bytes=0)
        self.assertFalse(prep_zero["hit"])
        self.assertTrue(prep_zero["bypass"])
        self.assertEqual(0, dc.stats(self.wt)["retained_bytes"])
        self.assertEqual(0, dc.stats(self.wt)["entry_count"])
        self.assertIsNone(dc.stage_engine(self.wt, "z2", prep_zero, s1, env=self.env, max_bytes=0))

    def test_r7_symlink_escape_and_foreign_uid_raise_unsafe_store_error(self) -> None:
        outside_dir = self.tmp / "outside-sensitive"
        sentinel = _write(outside_dir / "keep-me.txt", "do-not-delete")

        store = self.wt / "artifacts/rust-developer"
        (store / "entries/engine").mkdir(parents=True, exist_ok=True)
        (store / "entries/engine/escape").symlink_to(outside_dir)

        for fn in (
            lambda: dc.recover(self.wt),
            lambda: dc.stats(self.wt),
            lambda: dc.enforce_budget(self.wt, 0),
            lambda: dc.purge(self.wt),
            lambda: dc.prepare_engine(self.wt, "sym1", self.tmp / "runs/sym1/native", rid=self.rid, profile="debug", env=self.env),
        ):
            with self.assertRaises(dc.UnsafeStoreError):
                fn()
        self.assertTrue(sentinel.is_file(), "Symlink escape target MUST NOT be deleted!")
        self.assertEqual("do-not-delete", sentinel.read_text(encoding="utf-8"))

        # Clean symlink and test foreign UID detection via mocked lstat.
        (store / "entries/engine/escape").unlink()
        store_real = store.resolve()
        real_lstat = os.lstat

        def fake_lstat(path, *args, **kwargs):
            st = real_lstat(path, *args, **kwargs)
            if os.fspath(path) == str(store_real):
                return os.stat_result((st.st_mode, st.st_ino, st.st_dev, st.st_nlink, os.getuid() + 1, st.st_gid, st.st_size, st.st_atime, st.st_mtime, st.st_ctime))
            return st

        with unittest.mock.patch.object(os, "lstat", side_effect=fake_lstat):
            with self.assertRaises(dc.UnsafeStoreError):
                dc.recover(self.wt)

    def test_r8_purge_and_sibling_worktree_isolation_preserve_rust_kept_and_feeds(self) -> None:
        wt2 = _make_worktree(self.tmp / "wt2")
        # Populate rust-kept & reference feeds in wt1.
        kept_marker = _write(self.wt / "artifacts/rust-kept/native/debug/keep.bin", b"kept")
        feed_marker = _write(self.wt / "artifacts/nuget-previous/Ravia.0.1.0.nupkg", b"feed")

        for wt, tag in ((self.wt, "w1"), (wt2, "w2")):
            s = self.tmp / f"runs/{tag}/native"
            prep = dc.prepare_engine(wt, tag, s, rid=self.rid, profile="debug", env=self.env)
            _seed_engine_scratch(wt, s, self.rid, "debug", self.env, payload=tag.encode())
            dc.commit_publish(wt, tag, dc.stage_engine(wt, tag, prep, s, env=self.env))

        k1 = dc.compute_engine_key(self.wt, rid=self.rid, profile="debug", env=self.env)["key"]
        k2 = dc.compute_engine_key(wt2, rid=self.rid, profile="debug", env=self.env)["key"]
        self.assertNotEqual(k1, k2, "Sibling worktrees must have distinct cache keys")

        purged = dc.purge(self.wt)
        self.assertEqual(1, purged["removed_entries"])
        self.assertGreater(purged["removed_bytes"], 0)
        self.assertEqual(0, dc.stats(self.wt)["retained_bytes"])
        self.assertTrue(kept_marker.is_file(), "purge must preserve artifacts/rust-kept")
        self.assertTrue(feed_marker.is_file(), "purge must preserve reference feeds")
        self.assertEqual(1, dc.stats(wt2)["entry_count"], "purge must preserve sibling worktree cache")

    def test_c2_c3_crate_snapshot_cross_crate_isolation_features_and_unchanged_mtime_invalidation(self) -> None:
        # W52-GAP-02: distinct features and no_default_features produce distinct crate keys.
        k_default = dc.compute_crate_key(self.wt, crate="ravia_gpu", profile="debug", env=self.env)
        k_extra = dc.compute_crate_key(self.wt, crate="ravia_gpu", profile="debug", features=("extra",), env=self.env)
        k_nodef = dc.compute_crate_key(self.wt, crate="ravia_three", profile="debug", no_default_features=True, env=self.env)
        k_three = dc.compute_crate_key(self.wt, crate="ravia_three", profile="debug", env=self.env)
        self.assertNotEqual(k_default["key"], k_extra["key"])
        self.assertNotEqual(k_three["key"], k_nodef["key"])

        # Populate ravia_three, ravia_gpu, ravia_software snapshots.
        for crate in ("ravia_three", "ravia_gpu", "ravia_software"):
            s = self.tmp / f"runs/seed_{crate}/native"
            prep = dc.prepare_crate(self.wt, f"seed_{crate}", s, crate=crate, profile="debug", env=self.env)
            self.assertFalse(prep["hit"])
            _seed_crate_scratch(s, crate)
            staged = dc.stage_crate(self.wt, f"seed_{crate}", prep, s, env=self.env)
            self.assertIsNotNone(staged)
            dc.commit_publish(self.wt, f"seed_{crate}", staged)

        # Verify forbidden files (.cargo-lock, incremental/, .trx, .profraw) were NOT stored in payload!
        three_entry = self.wt / "artifacts/rust-developer/entries/crate/ravia_three" / k_three["key"] / "payload"
        all_stored = [p.relative_to(three_entry).as_posix() for p in three_entry.rglob("*") if p.is_file()]
        self.assertFalse(any(p.endswith((".trx", ".profraw", ".cargo-lock", "lock")) or "/incremental/" in p for p in all_stored), all_stored)

        # C2 + C3: Same-length, UNCHANGED-MTIME edit inside ravia_three/src/lib.rs:
        three_src = self.wt / "native/ravia_three/src/lib.rs"
        orig_stat = three_src.stat()
        replacement = "pub fn three_id() -> u32 { 2002 }\n"
        self.assertEqual(len(replacement), orig_stat.st_size)
        three_src.write_text(replacement, encoding="utf-8")
        os.utime(three_src, ns=(orig_stat.st_atime_ns, orig_stat.st_mtime_ns))

        # 1) ravia_gpu and ravia_software STILL HIT with 0 invalidated crates (C2 cross-crate isolation)!
        for unaffected in ("ravia_gpu", "ravia_software"):
            s_u = self.tmp / f"runs/hit_{unaffected}/native"
            prep_u = dc.prepare_crate(self.wt, f"hit_{unaffected}", s_u, crate=unaffected, profile="debug", env=self.env)
            self.assertTrue(prep_u["hit"])
            self.assertEqual("hit", prep_u["reason"])
            self.assertEqual([], prep_u["invalidated_crates"])
            self.assertTrue((s_u / "debug/deps" / f"{unaffected}-0123456789abcdef").is_file())

        # 2) ravia_three hits warm snapshot, selectively invalidates ONLY ravia_three units (C3), keeps wgpu_core warm!
        s_t = self.tmp / "runs/hit_ravia_three/native"
        prep_t = dc.prepare_crate(self.wt, "hit_ravia_three", s_t, crate="ravia_three", profile="debug", env=self.env)
        self.assertTrue(prep_t["hit"])
        self.assertEqual("partial_hit", prep_t["reason"])
        self.assertEqual(["ravia_three"], prep_t["invalidated_crates"])
        self.assertFalse((s_t / "debug/deps/ravia_three-0123456789abcdef").exists())
        self.assertFalse((s_t / "debug/.fingerprint/ravia_three-0123456789abcdef").exists())
        self.assertFalse((s_t / "debug/build/ravia_three-0123456789abcdef").exists())
        self.assertTrue((s_t / "debug/deps/libwgpu_core-fedcba9876543210.rlib").is_file(), "external deps must stay warm")

        # 3) Reverse direction (C2): edit ravia_gpu -> ravia_three and ravia_software stay 0-invalidation hits!
        _write(self.wt / "native/ravia_gpu/src/lib.rs", "pub fn id() -> u32 { ravia_frame::frame_id() + 9 }\n")
        s_sw = self.tmp / "runs/hit_sw_after_gpu/native"
        prep_sw = dc.prepare_crate(self.wt, "hit_sw_after_gpu", s_sw, crate="ravia_software", profile="debug", env=self.env)
        self.assertTrue(prep_sw["hit"])
        self.assertEqual([], prep_sw["invalidated_crates"])

    def test_c3_live_cargo_test_snapshot_restore_and_unchanged_mtime_failure(self) -> None:
        # Real Cargo test in a tiny synthetic crate proving C1 (warm hit) + C3 (unchanged-mtime injected failure).
        live_wt = self.tmp / "live_crate_wt"
        (live_wt / "tools").mkdir(parents=True)
        shutil.copy2(STAMP_SRC, live_wt / "tools/ravia-native-stamp.py")
        native = live_wt / "native"
        _write(native / "Cargo.toml", '[workspace]\nmembers = ["ravia_three"]\nresolver = "2"\n')
        _write(native / "ravia_three/Cargo.toml", '[package]\nname = "ravia_three"\nversion = "0.1.0"\nedition = "2021"\n')
        src = _write(
            native / "ravia_three/src/lib.rs",
            "pub fn answer() -> i32 { 42 }\n#[cfg(test)]\nmod tests { #[test] fn ok() { assert_eq!(super::answer(), 42); } }\n",
        )
        env = _clean_env(self.tmp)
        subprocess.run(
            ["cargo", "generate-lockfile", "--manifest-path", str(native / "Cargo.toml")],
            cwd=live_wt, env=env, check=True, capture_output=True, text=True,
        )

        def run_cargo_via_symlink(run_id: str) -> tuple[dict, subprocess.CompletedProcess]:
            scratch = live_wt / "artifacts/rust-runs" / run_id / "native"
            scratch.mkdir(parents=True, exist_ok=True)
            link = native / "target"
            if os.path.lexists(link):
                link.unlink()
            link.symlink_to(os.path.relpath(scratch, native), target_is_directory=True)
            prep = dc.prepare_crate(live_wt, run_id, scratch, crate="ravia_three", profile="debug", env=env)
            proc = subprocess.run(
                ["cargo", "test", "--locked", "--manifest-path", str(native / "Cargo.toml"), "-p", "ravia_three", "--lib"],
                cwd=live_wt, env=env, capture_output=True, text=True, check=False,
            )
            if proc.returncode == 0:
                staged = dc.stage_crate(live_wt, run_id, prep, scratch, env=env)
                shutil.rmtree(scratch)
                if staged is not None:
                    dc.commit_publish(live_wt, run_id, staged)
            else:
                shutil.rmtree(scratch)
            return prep, proc

        # Run 1: cold miss -> builds, passes, publishes snapshot.
        prep1, p1 = run_cargo_via_symlink("c3run001")
        self.assertFalse(prep1["hit"])
        self.assertEqual(0, p1.returncode, p1.stdout + p1.stderr)

        # Run 2: separate scratch dir -> full hit, 0 crates invalidated, 0 Compiling lines, passes!
        prep2, p2 = run_cargo_via_symlink("c3run002")
        self.assertTrue(prep2["hit"])
        self.assertEqual([], prep2["invalidated_crates"])
        self.assertEqual(0, p2.returncode, p2.stdout + p2.stderr)
        self.assertNotIn("Compiling ravia_three", p2.stderr)

        # Run 3 (C3): same-length, UNCHANGED-MTIME edit turning answer() from 42 -> 99 -> MUST recompile and FAIL!
        orig_st = src.stat()
        bad_text = "pub fn answer() -> i32 { 99 }\n#[cfg(test)]\nmod tests { #[test] fn ok() { assert_eq!(super::answer(), 42); } }\n"
        self.assertEqual(len(bad_text), orig_st.st_size)
        src.write_text(bad_text, encoding="utf-8")
        os.utime(src, ns=(orig_st.st_atime_ns, orig_st.st_mtime_ns))

        prep3, p3 = run_cargo_via_symlink("c3run003")
        self.assertTrue(prep3["hit"])
        self.assertEqual(["ravia_three"], prep3["invalidated_crates"])
        self.assertNotEqual(0, p3.returncode, "Unchanged-mtime failing test MUST fail, not run stale binary!")
        self.assertIn("Compiling ravia_three", p3.stderr)

    @unittest.skipIf(fcntl is None, "POSIX flock required")
    def test_r4_concurrent_writers_serialize_cleanly_under_worktree_lock(self) -> None:
        lock_path = self.wt / "artifacts/rust-runs/lock"
        lock_path.parent.mkdir(parents=True, exist_ok=True)
        errors: list[BaseException] = []

        def worker(idx: int) -> None:
            try:
                env_w = dict(self.env, RUSTFLAGS=f"-C metadata=conc{idx}")
                run_id = f"conc000{idx}"
                scratch = self.tmp / f"runs/{run_id}/native"
                with lock_path.open("a+b") as fh:
                    fcntl.flock(fh.fileno(), fcntl.LOCK_EX)
                    try:
                        dc.recover(self.wt)
                        prep = dc.prepare_engine(self.wt, run_id, scratch, rid=self.rid, profile="debug", env=env_w)
                        _seed_engine_scratch(self.wt, scratch, self.rid, "debug", env_w, payload=f"conc-{idx}".encode())
                        staged = dc.stage_engine(self.wt, run_id, prep, scratch, env=env_w)
                        pub = dc.commit_publish(self.wt, run_id, staged)
                        if not pub["published"]:
                            raise AssertionError(f"Expected publish for worker {idx}: {pub}")
                    finally:
                        fcntl.flock(fh.fileno(), fcntl.LOCK_UN)
            except BaseException as exc:  # pragma: no cover
                errors.append(exc)

        threads = [threading.Thread(target=worker, args=(i,)) for i in range(4)]
        for t in threads:
            t.start()
        for t in threads:
            t.join(timeout=15.0)
        self.assertEqual([], errors)
        self.assertEqual(4, dc.stats(self.wt)["entry_count"])

    def test_l1_failed_second_rename_restores_prior_valid_entry(self):
        import unittest.mock
        scratch1 = self.tmp / "runs/l1a/native"
        prep1 = dc.prepare_engine(self.wt, "l1a00001", scratch1, rid=self.rid, profile="debug", env=self.env)
        _seed_engine_scratch(self.wt, scratch1, self.rid, "debug", self.env, payload=b"prior-valid-engine")
        staged1 = dc.stage_engine(self.wt, "l1a00001", prep1, scratch1, env=self.env)
        self.assertTrue(dc.commit_publish(self.wt, "l1a00001", staged1)["published"])

        # Prepare a replacement entry under the same key and fail the second os.rename (staging -> target).
        scratch2 = self.tmp / "runs/l1b/native"
        prep2 = {**prep1, "hit": False, "run_id": "l1b00002"}
        _seed_engine_scratch(self.wt, scratch2, self.rid, "debug", self.env, payload=b"replacement-engine")
        staged2 = dc.stage_engine(self.wt, "l1b00002", prep2, scratch2, env=self.env)
        self.assertIsNotNone(staged2)

        real_rename = os.rename
        calls = {"n": 0}

        def failing_second_rename(src, dst):
            calls["n"] += 1
            if calls["n"] == 2:
                raise OSError("simulated rename failure")
            return real_rename(src, dst)

        with unittest.mock.patch("os.rename", side_effect=failing_second_rename):
            with self.assertRaises(OSError):
                dc.commit_publish(self.wt, "l1b00002", staged2)
        dc.abort_staging(self.wt, "l1b00002", staged2)

        # Prior valid entry MUST still be intact and usable on the next prepare_engine!
        scratch3 = self.tmp / "runs/l1c/native"
        prep3 = dc.prepare_engine(self.wt, "l1c00003", scratch3, rid=self.rid, profile="debug", env=self.env)
        self.assertTrue(prep3["hit"])
        self.assertEqual(b"prior-valid-engine", (scratch3 / "debug/libravia_native.dylib").read_bytes())


if __name__ == "__main__":
    unittest.main()
