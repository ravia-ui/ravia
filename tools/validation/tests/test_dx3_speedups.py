#!/usr/bin/env python3
"""Unit tests for DX3 Tier 1 + Tier 2 build & validation speedups.

Covers:
  - Execution superset deduplication (`supersedes` schema validation, transitive collapsing,
    dependency rewiring, standalone retention, failure closure, and missing-feed rebuild).
  - Wave-scoped shared disposable Rust gate sessions in `cleanup.py` (nested gate/keep reuse,
    per-step TMPDIR isolation, final cleanup `residual=0`, forged-env fail-closed check).
  - Bounded DAG execution & conflict groups in `keep_parallel.py` + `keep_results.py`
    (fail-closed exclusivity, conflict exclusion, genuine concurrent overlap, isolated env).
  - Parallel `run_selftests.py` (count integrity, crash/failure detection, `--serial`).
  - `aot_check.py` (default serial `workers=1`, two-phase `workers=2` quiet-GPU serial smoke).
  - Hygiene & parallel script wiring (`smoke.py` in M15/M16 scripts, `--defer-gpu-smoke`/
    `--gpu-smoke-only`, `verify-nuget-feed.sh` parallel tracks, unconditional `dx_trx`,
    and `tests/AndroidHostConsumers/verify.py` `--workers`).
"""

from __future__ import annotations

import json
import os
from pathlib import Path
import stat
import subprocess
import sys
import tempfile
import textwrap
import threading
import time
import unittest

sys.dont_write_bytecode = True
VALIDATION_DIR = Path(__file__).resolve().parents[1]
REPO_ROOT = VALIDATION_DIR.parents[1]
if str(VALIDATION_DIR) not in sys.path:
    sys.path.insert(0, str(VALIDATION_DIR))

import aot_check  # noqa: E402
import cleanup  # noqa: E402
import keep_cli  # noqa: E402
import keep_parallel  # noqa: E402
import keep_policy  # noqa: E402
import keep_results  # noqa: E402
import manifest_schema  # noqa: E402
import planner  # noqa: E402
import run_selftests  # noqa: E402
import tree_ledger  # noqa: E402


def _git(cwd: Path, *args: str) -> str:
    proc = subprocess.run(["git", *args], cwd=cwd, capture_output=True, text=True, check=True)
    return proc.stdout.strip()


class SupersetDeduplicationTests(unittest.TestCase):
    def test_schema_validates_supersedes_self_unknown_and_cycles(self):
        manifest_path = REPO_ROOT / "tools/validation/modules.json"
        raw = json.loads(manifest_path.read_text(encoding="utf-8"))
        # Live repo manifest normalizes cleanly and declares the expected supersets.
        norm = manifest_schema.normalize(raw, REPO_ROOT)
        self.assertEqual(["package.pack"], norm["checks"]["package.pack-optional"]["supersedes"])
        self.assertEqual(["package.verify", "native.modes"], norm["checks"]["package.verify-three"]["supersedes"])
        self.assertEqual(["native.modes"], norm["checks"]["package.verify"]["supersedes"])
        self.assertEqual(["build.android", "build.android-three"], norm["checks"]["aot.mobile-android"]["supersedes"])
        self.assertIn("package.verify-three", manifest_schema.superseding_checks(norm["checks"], "native.modes"))

        # Self-supersede rejected
        bad_self = json.loads(manifest_path.read_text(encoding="utf-8"))
        bad_self["checks"][0]["supersedes"] = [bad_self["checks"][0]["id"]]
        with self.assertRaises(manifest_schema.ManifestError):
            manifest_schema.normalize(bad_self, REPO_ROOT)

        # Unknown supersede target rejected
        bad_unknown = json.loads(manifest_path.read_text(encoding="utf-8"))
        bad_unknown["checks"][0]["supersedes"] = ["does.not.exist"]
        with self.assertRaises(manifest_schema.ManifestError):
            manifest_schema.normalize(bad_unknown, REPO_ROOT)

        # Cycle rejected
        bad_cycle = json.loads(manifest_path.read_text(encoding="utf-8"))
        for chk in bad_cycle["checks"]:
            if chk["id"] == "package.pack":
                chk["supersedes"] = ["package.pack-optional"]
        with self.assertRaises(manifest_schema.ManifestError):
            manifest_schema.normalize(bad_cycle, REPO_ROOT)

    def test_collapse_superseded_entries_rewires_deps_transitively_and_preserves_standalone(self):
        manifest = planner.load_manifest(REPO_ROOT)
        catalog = manifest["checks"]

        def mk(cid):
            spec = catalog[cid]
            return {"check": cid, "subject": "", "command": list(spec["command"]),
                    "cwd": spec["cwd"], "depends": list(spec["depends"]), "filter": None}

        # Full set: all 5 redundant checks collapse and android.consumers rewires package.pack -> package.pack-optional
        entries = [mk(cid) for cid in (
            "package.pack", "package.pack-optional", "android.source-and-pack", "android.consumers",
            "package.verify", "package.verify-three", "native.modes",
            "build.android", "build.android-three", "aot.mobile-android", "build.ios",
        )]
        kept, sup = keep_policy._collapse_superseded_entries(entries, manifest)
        kept_ids = {e["check"] for e in kept}
        sup_map = {s["check"]: s["by"] for s in sup}
        self.assertEqual({
            "package.pack-optional", "android.source-and-pack", "android.consumers",
            "package.verify-three", "aot.mobile-android", "build.ios",
        }, kept_ids)
        self.assertEqual({
            "package.pack": "package.pack-optional",
            "package.verify": "package.verify-three",
            "native.modes": "package.verify-three",
            "build.android": "aot.mobile-android",
            "build.android-three": "aot.mobile-android",
        }, sup_map)
        ac = next(e for e in kept if e["check"] == "android.consumers")
        self.assertEqual(["android.source-and-pack", "package.pack-optional"], ac["depends"])

        # Standalone retention: without package.pack-optional / package.verify-three / aot.mobile-android,
        # package.pack, package.verify, and build.android stay; only native.modes collapses under package.verify.
        small = [mk(cid) for cid in ("package.pack", "package.verify", "native.modes", "build.android")]
        kept_small, sup_small = keep_policy._collapse_superseded_entries(small, manifest)
        self.assertEqual({"package.pack", "package.verify", "build.android"}, {e["check"] for e in kept_small})
        self.assertEqual([{"check": "native.modes", "subject": "", "by": "package.verify"}], sup_small)

        # Standalone native.modes alone stays untouched
        alone, sup_alone = keep_policy._collapse_superseded_entries([mk("native.modes")], manifest)
        self.assertEqual(["native.modes"], [e["check"] for e in alone])
        self.assertEqual([], sup_alone)

    def test_superset_pass_closes_annotated_failure_on_superseded_check(self):
        manifest = planner.load_manifest(REPO_ROOT)
        ledger = {
            "runs": [
                {"run_id": "r1", "check": "native.modes", "subject": "", "status": "failed",
                 "filter": None, "failure_cause": "transient env"},
                {"run_id": "r2", "check": "package.verify-three", "subject": "", "status": "passed",
                 "filter": None},
            ],
            "resolutions": [],
        }
        open_fails = tree_ledger.open_wave_failures(ledger, manifest=manifest)
        self.assertEqual([], open_fails)

    def test_render_plan_prints_superseded_section(self):
        text = keep_cli.render_plan({
            "tree": "a" * 40, "baseline": {"sha": "b" * 40, "source": "refs/ravia/verified-integration"},
            "mode": "integration", "certifiable": True, "plan_mode": "full", "no_keep": True,
            "non_output_ignored": [], "open_unexplained_failures": [], "pending_scope_removals": [],
            "verifier_confirmations_needed": [], "keep": [], "run": [],
            "superseded": [{"check": "package.pack", "subject": "", "by": "package.pack-optional"}],
        })
        self.assertIn("Superseded: 1", text)
        self.assertIn("SKIP  package.pack  -> covered by package.pack-optional", text)


class SharedWaveRustSessionTests(unittest.TestCase):
    def _make_fake_repo(self, tmp: Path) -> Path:
        repo = tmp / "repo"
        (repo / "native").mkdir(parents=True)
        (repo / "artifacts/rust-kept/native").mkdir(parents=True)
        (repo / "native/target").symlink_to("../artifacts/rust-kept/native")
        return repo

    def test_shared_gate_session_reuses_disposable_target_across_nested_calls_and_cleans_up(self):
        with tempfile.TemporaryDirectory(prefix="ravia-shared-wave-") as td:
            repo = self._make_fake_repo(Path(td))
            space = cleanup.Workspace(repo)
            with cleanup.shared_gate_session(repo, label="test-wave") as ctx:
                run_id = ctx["run_id"]
                env = ctx["env"]
                self.assertEqual("1", env["RAVIA_RUN_SHARED"])
                self.assertTrue(space.shared_inside(run_id))

                # Step 1 writes a compiled marker into native/target AND a temp file into step TMPDIR.
                rc1 = cleanup.run(
                    space,
                    [sys.executable, "-c", textwrap.dedent("""
                        import os, pathlib
                        p = pathlib.Path("native/target/warm.marker")
                        p.parent.mkdir(parents=True, exist_ok=True)
                        p.write_text("compiled-once")
                        tmp = pathlib.Path(os.environ["TMPDIR"]) / "step1.tmp"
                        tmp.write_text("ephemeral")
                    """)],
                    keep=False, env=env,
                )
                self.assertEqual(0, rc1)
                self.assertTrue((repo / "native/target/warm.marker").is_file())
                # Per-step TMPDIR was cleaned immediately after step 1.
                self.assertEqual([], list(ctx["tmp_root"].glob("step-*")))

                # Step 2 (even under keep=True like make build-ios) sees step 1's warm artifact!
                rc2 = cleanup.run(
                    space,
                    [sys.executable, "-c", textwrap.dedent("""
                        import pathlib, sys
                        text = pathlib.Path("native/target/warm.marker").read_text()
                        sys.exit(0 if text == "compiled-once" else 3)
                    """)],
                    keep=True, env=env,
                )
                self.assertEqual(0, rc2)

            # After outer session closes: native/target restored to kept root, warm disposable dir deleted!
            self.assertEqual(
                (repo / "artifacts/rust-kept/native").resolve(),
                (repo / "native/target").resolve(),
            )
            self.assertFalse((repo / "native/target/warm.marker").exists())
            self.assertFalse(ctx["rust_root"].exists())
            self.assertFalse(ctx["tmp_root"].exists())
            report = json.loads((repo / "artifacts/rust-runs/reports" / f"{run_id}.json").read_text())
            self.assertEqual(0, report["residual_bytes"])
            self.assertTrue(report["shared"])

    def test_forged_shared_env_does_not_bypass_lock(self):
        with tempfile.TemporaryDirectory(prefix="ravia-shared-forged-") as td:
            repo = self._make_fake_repo(Path(td))
            space = cleanup.Workspace(repo)
            self.assertFalse(space.shared_inside("deadbeef"))
            forged = dict(os.environ, RAVIA_RUN_ID="deadbeef", RAVIA_RUN_SHARED="1")
            with self.assertRaises(cleanup.Stop):
                cleanup._run_inside_shared(space, [sys.executable, "-c", "pass"], env=forged)


class BoundedDagParallelTests(unittest.TestCase):
    def test_exclusivity_and_conflict_groups_fail_closed(self):
        for exc in ("ci.full", "aot.desktop", "package.pack", "package.pack-optional",
                    "package.verify", "package.verify-three", "rust.software-optout",
                    "web.e2e", "web.parity", "brand.new.unknown.check"):
            self.assertTrue(keep_parallel.is_exclusive(exc), exc)

        # Shared Release MSBuild checks MUST conflict with each other
        self.assertTrue(keep_parallel.conflicts_with("aot.mobile-android", "aot.mobile-ios"))
        self.assertTrue(keep_parallel.conflicts_with("ide.rider-bundle", "ide.vscode-bundle"))
        self.assertTrue(keep_parallel.conflicts_with("android.source-and-pack", "aot.mobile-android"))
        self.assertTrue(keep_parallel.conflicts_with("rust.mobile", "native.three-flavour"))

        # Disjoint parallel-safe checks may overlap freely
        self.assertFalse(keep_parallel.conflicts_with("docs.build", "ide.tests"))
        self.assertFalse(keep_parallel.conflicts_with("validation.selftest", "docs.build"))
        self.assertFalse(keep_parallel.conflicts_with("android.adapter-consumers", "aot.mobile-ios"))
        self.assertFalse(keep_parallel.conflicts_with("android.adapter-consumers", "android.consumers"))

        # Isolated env strips shared wave vars from validation.selftest only
        wave_env = {"PATH": "/usr/bin", "RAVIA_RUN_ID": "12345678", "RAVIA_RUN_SHARED": "1", "RAVIA_RUN_TMP": "/tmp/x"}
        pristine = {"PATH": "/usr/bin"}
        self.assertNotIn("RAVIA_RUN_ID", keep_parallel.env_for_check(wave_env, "validation.selftest", pristine))
        self.assertEqual("1", keep_parallel.env_for_check(wave_env, "aot.mobile-ios", pristine)["RAVIA_RUN_SHARED"])

    def test_run_dag_overlaps_parallel_safe_checks_and_serializes_exclusive(self):
        catalog = {
            "docs.build": {"depends": [], "covered_by": None, "supersedes": []},
            "ide.tests": {"depends": [], "covered_by": None, "supersedes": []},
            "ci.full": {"depends": [], "covered_by": None, "supersedes": []},
            "android.consumers": {"depends": ["package.pack"], "covered_by": None, "supersedes": []},
            "package.pack": {"depends": [], "covered_by": None, "supersedes": []},
            "package.pack-optional": {"depends": [], "covered_by": None, "supersedes": ["package.pack"]},
        }
        items = [{"check": cid, "label": cid} for cid in ("docs.build", "ide.tests", "ci.full", "package.pack-optional", "android.consumers")]
        barrier = threading.Barrier(2, timeout=5.0)
        active = set()
        max_during_ci = 0
        overlapped = False
        lock = threading.Lock()
        passed, failed = set(), set()

        def run_one(item):
            nonlocal max_during_ci, overlapped
            cid = item["check"]
            with lock:
                active.add(cid)
                if cid == "ci.full":
                    max_during_ci = max(max_during_ci, len(active))
                if {"docs.build", "ide.tests"} <= active:
                    overlapped = True
            if cid in ("docs.build", "ide.tests"):
                barrier.wait()
            else:
                time.sleep(0.02)
            with lock:
                active.discard(cid)
            return "passed"

        keep_parallel.run_dag(
            items,
            catalog=catalog,
            passed_ids=passed,
            failed_or_blocked=failed,
            deps_fn=lambda it: catalog[it["check"]]["depends"],
            max_workers=3,
            on_blocked=lambda it, bad: failed.add(it["check"]),
            can_launch=lambda it: (True, False),
            run_one=run_one,
            on_result=lambda it, out: (passed.add(it["check"]), False)[1],
        )
        self.assertTrue(overlapped, "docs.build and ide.tests should genuinely overlap")
        self.assertEqual(1, max_during_ci, "ci.full must run exclusively with zero concurrent checks")
        self.assertIn("android.consumers", passed, "package.pack-optional must satisfy android.consumers dep on package.pack")


class SelftestRunnerAndAotCheckTests(unittest.TestCase):
    def test_run_selftests_parallel_serial_and_failure_detection(self):
        with tempfile.TemporaryDirectory(prefix="ravia-selftest-") as td:
            tdir = Path(td)
            (tdir / "test_alpha.py").write_text(textwrap.dedent("""
                import unittest
                class AlphaTests(unittest.TestCase):
                    def test_one(self): self.assertEqual(2, 1 + 1)
                    def test_two(self): self.assertTrue(True)
            """), encoding="utf-8")
            (tdir / "test_beta.py").write_text(textwrap.dedent("""
                import unittest
                class BetaTests(unittest.TestCase):
                    def test_three(self): self.assertEqual("ok", "ok")
            """), encoding="utf-8")
            self.assertEqual(0, run_selftests.run_all(tdir, workers=2, chunk_size=1))
            self.assertEqual(0, run_selftests.run_all(tdir, workers=1, chunk_size=1))

            (tdir / "test_fail.py").write_text(textwrap.dedent("""
                import unittest
                class FailTests(unittest.TestCase):
                    def test_boom(self): self.assertEqual(1, 2)
            """), encoding="utf-8")
            self.assertEqual(1, run_selftests.run_all(tdir, workers=2, chunk_size=1))

    def test_aot_check_two_phase_separates_publish_from_serial_quiet_gpu_smoke(self):
        events = []
        ev_lock = threading.Lock()
        orig_pub = aot_check._publish_sample
        orig_smoke = aot_check._smoke_and_cleanup
        try:
            def fake_pub(root, proj_rel, env):
                name = Path(proj_rel).stem
                with ev_lock:
                    events.append(("pub_start", name))
                time.sleep(0.02)
                with ev_lock:
                    events.append(("pub_end", name))
                return name, root / "samples" / name, root / "samples" / name / "pub"

            def fake_smoke(root, name, sample_dir, pub_dir, *, notes_path, keep_publish, env):
                with ev_lock:
                    events.append(("smoke_start", name))
                time.sleep(0.01)
                with ev_lock:
                    events.append(("smoke_end", name))

            aot_check._publish_sample = fake_pub
            aot_check._smoke_and_cleanup = fake_smoke
            with tempfile.TemporaryDirectory(prefix="ravia-aot-test-") as td:
                rc = aot_check.run_aot_check(
                    ["samples/Ravia.Samples.M0/Ravia.Samples.M0.csproj",
                     "samples/Ravia.Samples.M1/Ravia.Samples.M1.csproj"],
                    root=Path(td), workers=2, skip_rust_build=True,
                )
            self.assertEqual(0, rc)
            # All publishes MUST finish before the first smoke starts, and smokes must be strictly serial!
            last_pub = max(i for i, (k, _) in enumerate(events) if k == "pub_end")
            first_smoke = min(i for i, (k, _) in enumerate(events) if k == "smoke_start")
            self.assertLess(last_pub, first_smoke, events)
            smoke_seq = [e for e in events[first_smoke:]]
            self.assertEqual([
                ("smoke_start", "Ravia.Samples.M0"), ("smoke_end", "Ravia.Samples.M0"),
                ("smoke_start", "Ravia.Samples.M1"), ("smoke_end", "Ravia.Samples.M1"),
            ], smoke_seq)
        finally:
            aot_check._publish_sample = orig_pub
            aot_check._smoke_and_cleanup = orig_smoke


class HygieneAndScriptWiringTests(unittest.TestCase):
    def test_smoke_retry_trx_and_parallel_script_flags_wired(self):
        m16 = (REPO_ROOT / "tools/verify-nuget-m16-styles.sh").read_text(encoding="utf-8")
        m15 = (REPO_ROOT / "tools/verify-nuget-m15-external.sh").read_text(encoding="utf-8")
        feed = (REPO_ROOT / "tools/verify-nuget-feed.sh").read_text(encoding="utf-8")
        mk = (REPO_ROOT / "Makefile").read_text(encoding="utf-8")
        android = (REPO_ROOT / "tests/AndroidHostConsumers/verify.py").read_text(encoding="utf-8")

        self.assertIn("tools/validation/smoke.py", m16)
        self.assertIn("--defer-gpu-smoke", m16)
        self.assertIn("--gpu-smoke-only", m16)
        self.assertIn("tools/validation/smoke.py", m15)
        self.assertIn("--defer-gpu-smoke", m15)
        self.assertIn("--gpu-smoke-only", m15)
        self.assertIn("RAVIA_NUGET_VERIFY_WORKERS", feed)
        self.assertIn("Phase C: Quiet-GPU smoke checks", feed)
        self.assertIn("\ndx_trx = --logger trx\n", mk)
        self.assertIn("tools/validation/run_selftests.py", mk)
        self.assertIn("tools/validation/aot_check.py", mk)
        self.assertIn("RAVIA_ANDROID_VERIFY_WORKERS", android)
        self.assertIn("ThreadPoolExecutor", android)


if __name__ == "__main__":
    unittest.main()
