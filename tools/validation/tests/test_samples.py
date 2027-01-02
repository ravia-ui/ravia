"""Step 1.6 tests: sample catalog reconciliation, fixture keys/digests, phase separation,
safe publish shutdown, per-app retry log isolation, and mobile Release-directory cleanup audit.
"""

from __future__ import annotations

import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import time
import unittest

ROOT = Path(__file__).resolve().parents[3]
TOOLS = ROOT / "tools/validation"
sys.path.insert(0, str(TOOLS))

import cleanup  # noqa: E402
import jobs as model  # noqa: E402
import reservations  # noqa: E402
import sample_pilot  # noqa: E402
import scheduler  # noqa: E402
import smoke  # noqa: E402


class SampleInventoryAndAuditTests(unittest.TestCase):
    def test_inventory_reconciles_makefile_software_and_mobile_heads(self):
        problems = sample_pilot.reconcile_inventory(ROOT)
        self.assertEqual([], problems)

        desktop_aot = [s for s in sample_pilot.CATALOG if s.platform == "desktop" and s.variant != "software"]
        desktop_sw = [s for s in sample_pilot.CATALOG if s.platform == "desktop" and s.variant == "software"]
        mobile_aot = [s for s in sample_pilot.CATALOG if s.platform in ("android", "ios")]

        self.assertEqual(15, len(desktop_aot))
        self.assertEqual(["M14:software", "M16:software"], sorted(s.id for s in desktop_sw))
        self.assertEqual(
            ["M10.Android", "M10.iOS", "M2c.Android", "M2c.iOS"],
            sorted(s.id for s in mobile_aot),
        )

        # M2a and M2a2 must remain strictly distinct in project, selector, assembly, and fixture role.
        m2a = sample_pilot.CATALOG_BY_ID["M2a"]
        m2a2 = sample_pilot.CATALOG_BY_ID["M2a2"]
        self.assertNotEqual(m2a.project, m2a2.project)
        self.assertNotEqual(m2a.selector, m2a2.selector)
        self.assertNotEqual(m2a.assembly_name, m2a2.assembly_name)
        self.assertEqual("M2a", m2a.declared_fixture)
        self.assertIsNone(m2a2.declared_fixture)

        # M6b records bindgen + native fixture crate; M10 uses unified default flavor; M14/M16 enable software smoke.
        m6b = sample_pilot.CATALOG_BY_ID["M6b"]
        self.assertTrue(m6b.bindgen)
        self.assertIn("uniffi-bindgen-cs", m6b.child_tools)
        self.assertEqual("default", sample_pilot.CATALOG_BY_ID["M10"].native_flavor)
        self.assertTrue(sample_pilot.CATALOG_BY_ID["M14"].software_smoke)
        self.assertTrue(sample_pilot.CATALOG_BY_ID["M16"].software_smoke)

        for spec in desktop_aot:
            self.assertTrue(spec.shared_libraries, f"{spec.id} must declare shared_libraries")
            self.assertTrue(spec.native_outputs, f"{spec.id} must declare native_outputs")
            self.assertTrue(spec.child_tools, f"{spec.id} must declare child_tools")

    def test_mobile_release_directory_cleanup_audit_enforces_serial(self):
        audit = sample_pilot.audit_mobile_release_cleanup(ROOT)
        self.assertFalse(audit.safe_for_concurrent_publish)
        self.assertEqual("serial", audit.policy)
        self.assertEqual(
            ("Ravia.Samples.M10.Android", "Ravia.Samples.M2c.Android",
             "Ravia.Samples.M10.iOS", "Ravia.Samples.M2c.iOS"),
            audit.heads,
        )
        self.assertIn("head-only", audit.clean_scope)
        joined = "\n".join(audit.shared_write_hazards)
        self.assertIn("Ravia.Host.Android", joined)
        self.assertIn("Ravia.Host.iOS", joined)
        self.assertIn("Ravia.Samples.M10.Shared", joined)
        self.assertIn("Ravia.Samples.M2c.Shared", joined)
        for spec in sample_pilot.CATALOG:
            if spec.platform in ("android", "ios"):
                self.assertEqual("serial", spec.publish_concurrency)


class SampleSelectionAndPhaseSeparationTests(unittest.TestCase):
    def test_one_sample_selection_excludes_unrelated_samples_and_unit_suites(self):
        jobs_list, retry_logs = sample_pilot.build_desktop_pilot_jobs(["M0"])
        limits = model.Limits(workers=2, cores=4, memory_mb=4096, nested_workers=4)
        self.assertEqual([], model.validate(jobs_list, limits, {"sample-pilot"}, root=ROOT))

        ids = [j.id for j in jobs_list]
        for phase in sample_pilot.DESKTOP_PHASES:
            self.assertIn(f"sample.M0.{phase}", ids)

        # Must NOT include unrelated samples or any managed unit test suites.
        self.assertFalse(any("M1" in jid or "M2a" in jid or "M4b" in jid for jid in ids))
        self.assertFalse(any(j.kind == "test" for j in jobs_list))
        self.assertEqual({"M0"}, set(retry_logs.keys()))

        # M0 has no Razor compiler dependency; shared build must not drag in Ravia.Compiler or Ravia.Maps.
        shared_job = next(j for j in jobs_list if j.id == "sample.shared.build")
        self.assertFalse(any("Ravia.Compiler" in p for p in shared_job.inputs))
        self.assertFalse(any("Ravia.Maps" in p for p in shared_job.inputs))

        # Warmup and smoke must reserve the exclusive host + display device.
        for phase in ("warmup", "smoke"):
            job = next(j for j in jobs_list if j.id == f"sample.M0.{phase}")
            self.assertEqual("exclusive", job.resources.host)
            self.assertIn("display", job.resources.devices)

    def test_m2a_and_m2a2_selection_are_independent_and_software_smoke_preserved(self):
        m2a_jobs, _ = sample_pilot.build_desktop_pilot_jobs(["M2a"])
        m2a2_jobs, _ = sample_pilot.build_desktop_pilot_jobs(["M2a2"])
        self.assertFalse(any("M2a2" in j.id for j in m2a_jobs))
        self.assertFalse(any("sample.M2a." in j.id for j in m2a2_jobs))

        m14_jobs, _ = sample_pilot.build_desktop_pilot_jobs(["M14"])
        self.assertIn("sample.M14.smoke.software", [j.id for j in m14_jobs])
        sw_job = next(j for j in m14_jobs if j.id == "sample.M14.smoke.software")
        self.assertEqual("exclusive", sw_job.resources.host)
        self.assertIn("--renderer=software", " ".join(sw_job.command))

    def test_two_app_pilot_validates_in_isolated_and_serial_modes_with_shared_prereq_once(self):
        limits = model.Limits(workers=2, cores=4, memory_mb=4096, nested_workers=4)
        for mode in ("isolated", "serial"):
            with self.subTest(publish_mode=mode):
                jobs_list, retry_logs = sample_pilot.build_desktop_pilot_jobs(["M0", "M1"], publish_mode=mode)
                self.assertEqual([], model.validate(jobs_list, limits, {"sample-pilot"}, root=ROOT))
                # Shared native + shared managed build happen ONCE for both apps.
                self.assertEqual(1, sum(1 for j in jobs_list if j.id.startswith("sample.native.")))
                self.assertEqual(1, sum(1 for j in jobs_list if j.id == "sample.shared.build"))
                # Private retry logs are distinct per app.
                self.assertEqual({"M0", "M1"}, set(retry_logs.keys()))
                self.assertNotEqual(retry_logs["M0"], retry_logs["M1"])

                pub_m0 = next(j for j in jobs_list if j.id == "sample.M0.publish")
                pub_m1 = next(j for j in jobs_list if j.id == "sample.M1.publish")
                if mode == "isolated":
                    self.assertEqual("sample.publish", pub_m0.job_class)
                    self.assertEqual("sample.publish", pub_m1.job_class)
                    self.assertTrue(set(pub_m0.written).isdisjoint(set(pub_m1.written)))
                else:
                    self.assertEqual("sample.publish.serial", pub_m0.job_class)
                    self.assertEqual("sample.publish.serial", pub_m1.job_class)
                    self.assertTrue(set(pub_m0.resources.shared_writers) & set(pub_m1.resources.shared_writers))

        with self.assertRaises(ValueError):
            sample_pilot.build_desktop_pilot_jobs(["M0", "M1"], max_publishers=3)

    def test_m10_uses_unified_native_engine_and_restore_watches_root_msbuild(self):
        jobs_list, _ = sample_pilot.build_desktop_pilot_jobs(["M10"])
        by_id = {j.id: j for j in jobs_list}
        native_default = by_id["sample.native.default"]
        self.assertEqual(("native/target/release",), native_default.outputs)
        self.assertNotIn("RAVIA_CARGO_TARGET_DIR=native/target/three", native_default.command)
        self.assertIn("native/ravia_layout", native_default.inputs)
        self.assertIn("native/ravia_text", native_default.inputs)
        self.assertIn("native/ravia_images", native_default.inputs)
        self.assertIn("native/ravia_three", native_default.inputs)
        self.assertIn("native/third_party", native_default.inputs)

        restore_m10 = by_id["sample.M10.restore"]
        self.assertIn("Directory.Build.targets", restore_m10.inputs)
        self.assertIn("Directory.Build.props", restore_m10.inputs)
        self.assertIn("Directory.Packages.props", restore_m10.inputs)

        # M6: Ravia.Bridge is in _CORE_LIBS and shared build inputs watch real source directories, not just .csproj.
        self.assertIn("src/Ravia.Bridge/Ravia.Bridge.csproj", sample_pilot._CORE_LIBS)
        shared_job = by_id["sample.shared.build"]
        self.assertIn("src/Ravia.Bridge", shared_job.inputs)
        self.assertIn("src/Ravia", shared_job.inputs)
        self.assertIn("src/Ravia.Bridge/bin", shared_job.resources.writes)
        self.assertIn("src/Ravia.Bridge/obj", shared_job.resources.writes)
        # H1: shared build script joins commands with `; ` rather than `&&`.
        self.assertNotIn(" && ", shared_job.command[2])
        # L4: M14/M16 software catalog entries fold onto aot.M14 / aot.M16 without bogus software feature.
        self.assertEqual("aot.M14", sample_pilot.CATALOG_BY_ID["M14:software"].selector)
        self.assertEqual("aot.M16", sample_pilot.CATALOG_BY_ID["M16:software"].selector)

    def test_h1_stamp_cmd_aborts_on_failing_and_chain_without_writing_stamp(self):
        with tempfile.TemporaryDirectory(prefix="ravia-h1-") as td:
            stamp = Path(td) / "stamps/shared.stamp"
            cmd = sample_pilot._stamp_cmd("false && true", str(stamp))
            proc = subprocess.run(cmd, capture_output=True, text=True)
            self.assertNotEqual(0, proc.returncode)
            self.assertFalse(stamp.exists())

            cmd2 = sample_pilot._stamp_cmd("false; echo second-should-not-run", str(stamp))
            proc2 = subprocess.run(cmd2, capture_output=True, text=True)
            self.assertNotEqual(0, proc2.returncode)
            self.assertNotIn("second-should-not-run", proc2.stdout)
            self.assertFalse(stamp.exists())

    def test_m5_sample_pilot_cli_run_requires_worktree_lock(self):
        env_backup = os.environ.pop("RAVIA_RUN_ID", None)
        try:
            rc = sample_pilot.main(["run", "--samples", "M0"])
            self.assertEqual(1, rc)
        finally:
            if env_backup is not None:
                os.environ["RAVIA_RUN_ID"] = env_backup

    def test_m6_shared_library_cs_edit_during_run_triggers_stale(self):
        with tempfile.TemporaryDirectory(prefix="ravia-m6-") as td:
            root = Path(td)
            (root / "src/Ravia").mkdir(parents=True)
            cs_file = root / "src/Ravia/Core.cs"
            cs_file.write_text("class Core {}\n", encoding="utf-8")
            marker = root / "started"
            cfg = model.Configuration("shared-libs:default", "Release", "net11.0", "osx-arm64", ("default",), "Source")
            job = model.Job(
                id="sample.shared.build.default", kind="build",
                command=("/bin/sh", "-c", f'touch "{marker}"; sleep 0.35; echo ok > out.stamp'),
                inputs=("src/Ravia",), configuration=cfg, evidence=model.Evidence("exit code"),
                timeout=10.0, cleanup_owner="sample-pilot", outputs=("out.stamp",),
                resources=model.Resources(cores=1, memory_mb=256, nested_workers=0),
                job_class="sample.shared-build",
            )

            def _edit():
                deadline = time.monotonic() + 5.0
                while not marker.exists() and time.monotonic() < deadline:
                    time.sleep(0.01)
                cs_file.write_text("class Core { int X; }\n", encoding="utf-8")

            t = threading.Thread(target=_edit, daemon=True)
            t.start()
            res = reservations.Reservations(root / "res", str(root))
            report = scheduler.Scheduler(
                root, [job], env=os.environ, cleanups={"sample-pilot": lambda: None},
                reserve=res, limits=model.Limits(workers=1, cores=2, memory_mb=512, nested_workers=0),
            ).run()
            t.join(timeout=5.0)
            self.assertEqual("stale", report["outcome"])

    def test_m7_run_pilot_clears_prior_retries_stamps_and_receipts(self):
        with tempfile.TemporaryDirectory(prefix="ravia-m7-") as td:
            root = Path(td)
            run_dir = root / "artifacts/sample-pilot"
            (run_dir / "retries").mkdir(parents=True)
            (run_dir / "stamps").mkdir(parents=True)
            (run_dir / "receipts").mkdir(parents=True)
            (run_dir / "retries/M0.retries.txt").write_text("old retry from prior run\n", encoding="utf-8")
            (run_dir / "stamps/M0.smoke").write_text("ok\n", encoding="utf-8")
            (run_dir / "receipts/M0.receipt.json").write_text("{}\n", encoding="utf-8")
            (run_dir / "merged-retries.txt").write_text("[M0] old retry\n", encoding="utf-8")

            import unittest.mock as _mock
            (root / "src").mkdir(parents=True)
            (root / "src/in.txt").write_text("ok\n", encoding="utf-8")
            fake_job = model.Job(
                id="dummy", kind="report", command=("/bin/sh", "-c", "true"),
                inputs=("src/in.txt",), configuration=model.Configuration("dummy", "Release"),
                evidence=model.Evidence("exit code"), timeout=5.0, cleanup_owner="sample-pilot",
            )
            with _mock.patch.object(
                sample_pilot, "build_desktop_pilot_jobs",
                return_value=([fake_job], {"M0": Path("artifacts/sample-pilot/retries/M0.retries.txt")}),
            ):
                rep = sample_pilot.run_pilot(
                    ["M0"], root=root, workers=1, publish_mode="serial",
                    run_rel_dir="artifacts/sample-pilot", reservations_dir=root / "res",
                )
            self.assertEqual("passed", rep["outcome"])
            self.assertEqual([], rep["pilot"]["retries"])
            self.assertFalse((run_dir / "stamps/M0.smoke").exists())
            self.assertFalse((run_dir / "receipts/M0.receipt.json").exists())
            self.assertFalse((run_dir / "merged-retries.txt").exists())


class BuiltFixtureResolutionTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="ravia-dx2-w4-c-fix-")
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        (self.root / "src/Shared").mkdir(parents=True)
        (self.root / "samples/M0").mkdir(parents=True)
        (self.root / "samples/M1").mkdir(parents=True)
        (self.root / "out").mkdir(parents=True)
        (self.root / "src/Shared/Core.cs").write_text("public static class Core { public const int V = 1; }\n", encoding="utf-8")
        (self.root / "samples/M0/Program.cs").write_text("Console.WriteLine(Core.V);\n", encoding="utf-8")
        (self.root / "samples/M1/Program.cs").write_text("Console.WriteLine(Core.V + 1);\n", encoding="utf-8")

    def test_shared_fixture_invalidation_across_consumers(self):
        key_m0 = sample_pilot.FixtureKey("M0", "samples/M0/M0.csproj", "Release", "net11.0", "osx-arm64")
        key_m1 = sample_pilot.FixtureKey("M1", "samples/M1/M1.csproj", "Release", "net11.0", "osx-arm64")
        in_m0 = ("src/Shared", "samples/M0")
        in_m1 = ("src/Shared", "samples/M1")

        digest_m0_v1 = sample_pilot.compute_fixture_build_key(self.root, key_m0, in_m0)
        digest_m1_v1 = sample_pilot.compute_fixture_build_key(self.root, key_m1, in_m1)

        art_m0 = self.root / "out/M0.bin"
        art_m1 = self.root / "out/M1.bin"
        art_m0.write_bytes(b"m0-binary-v1")
        art_m1.write_bytes(b"m1-binary-v1")

        rec_m0 = self.root / "out/M0.fixture.json"
        rec_m1 = self.root / "out/M1.fixture.json"
        sample_pilot.write_fixture_record(rec_m0, key=key_m0, build_key_digest=digest_m0_v1, artifact_path=art_m0, artifact_configuration="Release")
        sample_pilot.write_fixture_record(rec_m1, key=key_m1, build_key_digest=digest_m1_v1, artifact_path=art_m1, artifact_configuration="Release")

        self.assertEqual("M0", sample_pilot.resolve_fixture(rec_m0, expected_key=key_m0, expected_build_key_digest=digest_m0_v1)["name"])
        self.assertEqual("M1", sample_pilot.resolve_fixture(rec_m1, expected_key=key_m1, expected_build_key_digest=digest_m1_v1)["name"])

        # Edit shared library -> BOTH consumers' build keys invalidate immediately.
        (self.root / "src/Shared/Core.cs").write_text("public static class Core { public const int V = 2; }\n", encoding="utf-8")
        digest_m0_v2 = sample_pilot.compute_fixture_build_key(self.root, key_m0, in_m0)
        digest_m1_v2 = sample_pilot.compute_fixture_build_key(self.root, key_m1, in_m1)
        self.assertNotEqual(digest_m0_v1, digest_m0_v2)
        self.assertNotEqual(digest_m1_v1, digest_m1_v2)

        with self.assertRaisesRegex(ValueError, "is stale"):
            sample_pilot.resolve_fixture(rec_m0, expected_key=key_m0, expected_build_key_digest=digest_m0_v2)
        with self.assertRaisesRegex(ValueError, "is stale"):
            sample_pilot.resolve_fixture(rec_m1, expected_key=key_m1, expected_build_key_digest=digest_m1_v2)

        # Artifact tampering also fails closed.
        art_m0.write_bytes(b"m0-binary-corrupted")
        with self.assertRaisesRegex(ValueError, "SHA-256 mismatch"):
            sample_pilot.resolve_fixture(rec_m0, expected_key=key_m0, expected_build_key_digest=digest_m0_v1)

    def test_wrong_configuration_failure_and_m2a_m2a2_isolation(self):
        debug_key = sample_pilot.FixtureKey("M2a", "samples/M2a/M2a.csproj", "Debug", "net11.0", "osx-arm64")
        release_key = sample_pilot.FixtureKey("M2a", "samples/M2a/M2a.csproj", "Release", "net11.0", "osx-arm64")
        m2a2_key = sample_pilot.FixtureKey("M2a2", "samples/M2a2/M2a2.csproj", "Release", "net11.0", "osx-arm64")

        art = self.root / "out/M2a.dll"
        art.write_bytes(b"debug-pe-bytes")
        rec = self.root / "out/M2a.fixture.json"
        digest_debug = sample_pilot.compute_fixture_build_key(self.root, debug_key, ("src/Shared",))
        digest_release = sample_pilot.compute_fixture_build_key(self.root, release_key, ("src/Shared",))

        # Debug record cannot satisfy a Release consumer.
        sample_pilot.write_fixture_record(rec, key=debug_key, build_key_digest=digest_debug, artifact_path=art, artifact_configuration="Debug")
        with self.assertRaisesRegex(ValueError, "wrong configuration"):
            sample_pilot.resolve_fixture(rec, expected_key=release_key, expected_build_key_digest=digest_release)

        # Even if manifest claims Release, a Debug-tagged artifact fails closed.
        sample_pilot.write_fixture_record(rec, key=release_key, build_key_digest=digest_release, artifact_path=art, artifact_configuration="Debug")
        with self.assertRaisesRegex(ValueError, "wrong configuration"):
            sample_pilot.resolve_fixture(rec, expected_key=release_key, expected_build_key_digest=digest_release)

        # M2a cannot satisfy M2a2.
        sample_pilot.write_fixture_record(rec, key=release_key, build_key_digest=digest_release, artifact_path=art, artifact_configuration="Release")
        with self.assertRaisesRegex(ValueError, "Fixture name mismatch"):
            sample_pilot.resolve_fixture(rec, expected_key=m2a2_key, expected_build_key_digest=digest_release)


class SafeShutdownAndRetryIsolationTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="ravia-dx2-w4-c-run-")
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)

    def test_verify_publish_artifact_checks_executable_dll_and_sidecar(self):
        pub_dir = self.root / "pub"
        pub_dir.mkdir()
        receipt = self.root / "receipts/M0.json"

        # Missing executable fails.
        with self.assertRaisesRegex(ValueError, "was not produced"):
            sample_pilot.verify_publish_artifact(pub_dir, "Ravia.Samples.M0", receipt_path=receipt)

        exe = pub_dir / "Ravia.Samples.M0"
        exe.write_bytes(b"#!/bin/sh\nexit 0\n")
        exe.chmod(0o755)

        # Managed .dll next to executable fails.
        dll = pub_dir / "Ravia.Samples.M0.dll"
        dll.write_bytes(b"managed")
        with self.assertRaisesRegex(ValueError, "PublishAot=true"):
            sample_pilot.verify_publish_artifact(pub_dir, "Ravia.Samples.M0", receipt_path=receipt)
        dll.unlink()

        # Sidecar libravia_native.dylib fails.
        dylib = pub_dir / "libravia_native.dylib"
        dylib.write_bytes(b"dylib")
        with self.assertRaisesRegex(ValueError, "sidecar"):
            sample_pilot.verify_publish_artifact(pub_dir, "Ravia.Samples.M0", receipt_path=receipt)
        dylib.unlink()

        # Clean NativeAOT executable passes and writes atomic receipt.
        info = sample_pilot.verify_publish_artifact(pub_dir, "Ravia.Samples.M0", receipt_path=receipt)
        self.assertEqual("Ravia.Samples.M0", info["assembly_name"])
        self.assertTrue(receipt.is_file())
        self.assertEqual(info["sha256"], json.loads(receipt.read_text(encoding="utf-8"))["sha256"])

    def test_safe_shutdown_during_publish_reaps_children_and_invalidates_output(self):
        (self.root / "src").mkdir()
        (self.root / "src/input.txt").write_text("v1\n", encoding="utf-8")
        pid_file = self.root / "grandchild.pid"
        pub_rel = "out/publish/M0"
        receipt_rel = "out/receipts/M0.json"

        # Simulated publish job spawns a background child process in its group, writes partial junk, and waits.
        publish_script = (
            f'mkdir -p "{pub_rel}"; '
            f'echo partial > "{pub_rel}/partial.o"; '
            f'sleep 60 & echo $! > "{pid_file}"; '
            f'wait'
        )
        cfg = model.Configuration("samples/M0/M0.csproj", "Release", "net11.0", "osx-arm64", ("default",), "Source", (), "published")
        pub_job = model.Job(
            id="sample.M0.publish",
            kind="fixture",
            command=("/bin/sh", "-c", publish_script),
            inputs=("src/input.txt",),
            configuration=cfg,
            evidence=model.Evidence("exit code"),
            timeout=30.0,
            cleanup_owner="sample-pilot",
            outputs=(pub_rel,),
            resources=model.Resources(cores=1, memory_mb=256, nested_workers=0),
            job_class="sample.publish",
        )
        verify_job = model.Job(
            id="sample.M0.verify",
            kind="report",
            command=(sys.executable, "-B", str(TOOLS / "sample_pilot.py"), "verify-artifact",
                     "--app", "Ravia.Samples.M0", "--publish-dir", pub_rel, "--receipt", receipt_rel),
            inputs=(pub_rel,),
            configuration=cfg,
            evidence=model.Evidence("exit code"),
            timeout=10.0,
            cleanup_owner="sample-pilot",
            depends=("sample.M0.publish",),
            outputs=(receipt_rel,),
            resources=model.Resources(cores=1, memory_mb=128, nested_workers=0),
            job_class="sample.verify",
        )

        cancel = threading.Event()
        cleaned = []

        def _cleanup():
            cleaned.append(True)
            partial = self.root / pub_rel
            if partial.is_dir():
                for child in list(partial.iterdir()):
                    child.unlink()
                partial.rmdir()

        def _canceller():
            deadline = time.monotonic() + 5.0
            while not pid_file.is_file() and time.monotonic() < deadline:
                time.sleep(0.02)
            cancel.set()

        thread = threading.Thread(target=_canceller, daemon=True)
        thread.start()

        reserve = reservations.Reservations(self.root / "res", str(self.root))
        sched = scheduler.Scheduler(
            self.root,
            [pub_job, verify_job],
            env=os.environ,
            cleanups={"sample-pilot": _cleanup},
            reserve=reserve,
            limits=model.Limits(workers=1, cores=2, memory_mb=512, nested_workers=0),
            cancel=cancel,
        )
        report = sched.run()
        thread.join(timeout=5.0)

        self.assertEqual("cancelled", report["outcome"])
        self.assertEqual("invalid", report["jobs"]["sample.M0.publish"]["status"])
        self.assertEqual("not run", report["jobs"]["sample.M0.verify"]["status"])
        self.assertTrue(cleaned, "Cleanup owner must run after draining workers")
        self.assertFalse((self.root / receipt_rel).exists())
        self.assertFalse((self.root / pub_rel).exists())

        # Verify spawned grandchild process was actually reaped cleanly.
        child_pid = int(pid_file.read_text(encoding="utf-8").strip())
        deadline = time.monotonic() + 2.0
        alive = True
        while time.monotonic() < deadline:
            try:
                os.kill(child_pid, 0)
                time.sleep(0.05)
            except ProcessLookupError:
                alive = False
                break
        self.assertFalse(alive, f"Grandchild pid {child_pid} survived publish cancellation")

    def test_per_app_private_retry_log_isolation_and_cli_backcompat(self):
        # Backward-compatible CLI parsing (Makefile invocation without flags).
        cmd, notes_path, pause = smoke.parse_cli(["./pub/Ravia.Samples.M0", "--smoke-check"])
        self.assertEqual(["./pub/Ravia.Samples.M0", "--smoke-check"], cmd)
        self.assertEqual(smoke.NOTES, notes_path)
        self.assertEqual(smoke.PAUSE_SECONDS, pause)

        # Two apps with separate private retry logs never collide and preserve both attempts.
        retries_dir = self.root / "retries"
        log_m0 = retries_dir / "M0.retries.txt"
        log_m1 = retries_dir / "M1.retries.txt"

        def make_fake_app(name: str, first_fail: str, second_cmd: str) -> Path:
            counter = self.root / f"{name}.runs"
            app = self.root / name
            app.write_text(
                f'#!/bin/sh\n'
                f'echo x >> "{counter}"\n'
                f'if [ "$(wc -l < "{counter}" | tr -d " ")" = "1" ]; then\n'
                f'  echo "{first_fail}" >&2\n'
                f'  exit 1\n'
                f'fi\n'
                f'{second_cmd}\n',
                encoding="utf-8",
            )
            app.chmod(0o755)
            return app

        app_m0 = make_fake_app("Ravia.Samples.M0", "FAIL: GPU swapchain init 62.10 ms >= 50.00 ms", "exit 0")
        app_m1 = make_fake_app(
            "Ravia.Samples.M1",
            "FAIL: Retina frame latency mean=4.900 ms / p95=9.120 ms >= 8.33 ms",
            'echo "FAIL: frame latency mean=5.100 ms / p95=9.400 ms >= 8.33 ms" >&2; exit 1',
        )

        p0 = subprocess.run(
            [sys.executable, "-B", str(TOOLS / "smoke.py"), "--notes", str(log_m0), "--pause", "0", "--", str(app_m0), "--smoke-check"],
            capture_output=True,
            text=True,
        )
        p1 = subprocess.run(
            [sys.executable, "-B", str(TOOLS / "smoke.py"), "--notes", str(log_m1), "--pause", "0", "--", str(app_m1), "--smoke-check"],
            capture_output=True,
            text=True,
        )

        self.assertEqual(0, p0.returncode)
        self.assertEqual(1, p1.returncode)
        self.assertTrue(log_m0.is_file())
        self.assertTrue(log_m1.is_file())

        m0_text = log_m0.read_text(encoding="utf-8")
        m1_text = log_m1.read_text(encoding="utf-8")
        self.assertIn("Ravia.Samples.M0 passed on the second attempt", m0_text)
        self.assertNotIn("Ravia.Samples.M1", m0_text)
        self.assertIn("Ravia.Samples.M1 failed twice", m1_text)
        self.assertIn("Second attempt: FAIL: frame latency", m1_text)
        self.assertNotIn("Ravia.Samples.M0", m1_text)

        summary = retries_dir / "merged.txt"
        merged = sample_pilot.merge_retry_logs({"M1": log_m1, "M0": log_m0}, summary)
        self.assertEqual(2, len(merged))
        self.assertTrue(merged[0].startswith("[M0] Ravia.Samples.M0 passed on the second attempt"))
        self.assertTrue(merged[1].startswith("[M1] Ravia.Samples.M1 failed twice"))
        self.assertEqual("\n".join(merged) + "\n", summary.read_text(encoding="utf-8"))

    def test_m12_every_desktop_sample_unconditional_refs_covered_in_restore_and_shared_build(self):
        import xml.etree.ElementTree as ET
        repo_root = TOOLS.parents[1]

        def unconditional_refs(csproj_rel: str) -> set[str]:
            seen: set[str] = set()
            stack = [csproj_rel]
            while stack:
                cur = stack.pop()
                p = repo_root / cur
                xml_root = ET.parse(p).getroot()
                pdir = Path(cur).parent.as_posix()
                for ig in xml_root.findall(".//ItemGroup"):
                    if ig.attrib.get("Condition"):
                        continue
                    for pr in ig.findall("ProjectReference"):
                        if pr.attrib.get("Condition"):
                            continue
                        inc = (pr.attrib.get("Include") or "").replace("\\", "/").strip()
                        if not inc or "$" in inc:
                            continue
                        rel = os.path.normpath(f"{pdir}/{inc}").replace("\\", "/")
                        if rel.endswith(".csproj") and rel not in seen:
                            seen.add(rel)
                            stack.append(rel)
            return seen

        for spec in sample_pilot.CATALOG:
            if spec.platform != "desktop" or spec.variant == "software":
                continue
            with self.subTest(sample=spec.id):
                jobs, _ = sample_pilot.build_desktop_pilot_jobs([spec.id], root=repo_root, rid="osx-arm64")
                by_id = {j.id: j for j in jobs}
                restore_writes = set(by_id[f"sample.{spec.id}.restore"].resources.writes)
                shared_job = by_id["sample.shared.build"]
                shared_inputs = set(shared_job.inputs)
                shared_writes = set(shared_job.resources.writes)
                shared_cmd = " ".join(shared_job.command)
                for ref in unconditional_refs(spec.project):
                    ref_dir = Path(ref).parent.as_posix()
                    self.assertIn(f"{ref_dir}/obj", restore_writes, f"{spec.id} restore missing {ref_dir}/obj")
                    self.assertIn(ref_dir, shared_inputs, f"{spec.id} shared inputs missing {ref_dir}")
                    self.assertIn(f"{ref_dir}/bin", shared_writes, f"{spec.id} shared writes missing {ref_dir}/bin")
                    self.assertIn(f"{ref_dir}/obj", shared_writes, f"{spec.id} shared writes missing {ref_dir}/obj")
                # M3b specifically must build Ravia.Video and Ravia.Video.Apple in the shared build.
                if spec.id == "M3b":
                    self.assertIn("src/Ravia.Video/Ravia.Video.csproj", shared_cmd)
                    self.assertIn("src/Ravia.Video.Apple/Ravia.Video.Apple.csproj", shared_cmd)
                # Native job must declare Cargo target root so root files like .rustc_info.json pass watch checks.
                native_job = by_id[f"sample.native.{spec.native_flavor}"]
                expected_target = "native/target/three" if spec.native_flavor == "three" else "native/target"
                self.assertIn(expected_target, native_job.resources.writes)

    def test_m14_multi_flavor_and_all_desktop_samples_validate_cleanly(self):
        repo_root = TOOLS.parents[1]
        limits = model.Limits(workers=2, cores=4, memory_mb=8192, nested_workers=2)
        all_desktop = [s.id for s in sample_pilot.CATALOG if s.platform == "desktop" and s.variant != "software"]
        for selection in (["M0", "M10"], all_desktop):
            for mode in ("serial", "isolated"):
                with self.subTest(samples=len(selection), publish_mode=mode):
                    jobs_list, _ = sample_pilot.build_desktop_pilot_jobs(
                        selection, root=repo_root, rid="osx-arm64", publish_mode=mode,
                    )
                    self.assertEqual([], model.validate(jobs_list, limits, {"sample-pilot"}, root=repo_root))
                    # Unified shared managed build runs once after every selected sample's restore.
                    shared = next(j for j in jobs_list if j.id == "sample.shared.build")
                    for sid in selection:
                        self.assertIn(f"sample.{sid}.restore", shared.depends)
                    # Both M0 and M10 publish depend on the single unified native default producer.
                    by_id = {j.id: j for j in jobs_list}
                    self.assertIn("sample.native.default", by_id["sample.M0.publish"].depends)
                    self.assertIn("sample.native.default", by_id["sample.M10.publish"].depends)


class W52SampleStagingAndPackageIsolationTests(unittest.TestCase):
    """DX3 W5.2 Lane C proofs for M16 sample staging, shared invalidation, static AOT relinking, and package isolation."""

    def test_w52_m16_only_edit_reuses_framework_inputs_and_excludes_sibling_samples(self):
        jobs_m16, _ = sample_pilot.build_desktop_pilot_jobs(["M16"], root=ROOT, rid="osx-arm64")
        by_id_m16 = {j.id: j for j in jobs_m16}
        shared_m16 = by_id_m16["sample.shared.build"]
        native_m16 = by_id_m16["sample.native.default"]
        pub_m16 = by_id_m16["sample.M16.publish"]

        # M16-only selection excludes unrelated samples and unrelated framework libraries.
        self.assertFalse(any(p.startswith("samples/Ravia.Samples.M16") for p in shared_m16.inputs))
        self.assertFalse(any(p.startswith("samples/Ravia.Samples.M16") for p in native_m16.inputs))
        self.assertFalse(any("Ravia.Maps" in p or "Ravia.Video" in p for p in shared_m16.inputs))
        self.assertIn("src/Ravia", shared_m16.inputs)
        self.assertIn("src/Ravia.Controls", shared_m16.inputs)
        self.assertIn("tests/Ravia.M16.FixtureLib", shared_m16.inputs)
        # Publish reuses prebuilt shared framework libs & native engine without re-entering them.
        pub_cmd = " ".join(pub_m16.command)
        self.assertIn("-p:BuildProjectReferences=false", pub_cmd)
        self.assertIn("-p:RaviaExcludeDesktopNativeLib=true", pub_cmd)

        # In a multi-sample graph (M0 + M16), M16 sources never pollute shared.build or sibling M0 inputs.
        jobs_pair, _ = sample_pilot.build_desktop_pilot_jobs(["M0", "M16"], root=ROOT, rid="osx-arm64")
        by_id_pair = {j.id: j for j in jobs_pair}
        self.assertFalse(any(p.startswith("samples/Ravia.Samples.M16") for p in by_id_pair["sample.shared.build"].inputs))
        self.assertFalse(any(p.startswith("samples/Ravia.Samples.M16") for p in by_id_pair["sample.M0.build"].inputs))
        self.assertFalse(any(p.startswith("samples/Ravia.Samples.M16") for p in by_id_pair["sample.M0.publish"].inputs))
        self.assertTrue(any(p.startswith("samples/Ravia.Samples.M16/") for p in by_id_pair["sample.M16.build"].inputs))

        # Fixture key proof: editing M16 source changes M16's key only; framework and sibling M0 keys stay identical.
        with tempfile.TemporaryDirectory(prefix="ravia-w52-m16-edit-") as td:
            tmp = Path(td)
            for rel, body in (
                ("src/Ravia/Core.cs", "class Core {}\n"),
                ("src/Ravia.Controls/DataGrid.cs", "class DataGrid {}\n"),
                ("samples/Ravia.Samples.M0/Program.cs", "class M0 {}\n"),
                ("samples/Ravia.Samples.M16/App.cs", "class M16 { int V = 1; }\n"),
            ):
                p = tmp / rel
                p.parent.mkdir(parents=True, exist_ok=True)
                p.write_text(body, encoding="utf-8")

            k_fw = sample_pilot.FixtureKey("Shared", "src/Ravia.Controls/Ravia.Controls.csproj", "Release", "net11.0", "osx-arm64")
            k_m0 = sample_pilot.FixtureKey("M0", "samples/Ravia.Samples.M0/Ravia.Samples.M0.csproj", "Release", "net11.0", "osx-arm64")
            k_m16 = sample_pilot.FixtureKey("M16", "samples/Ravia.Samples.M16/Ravia.Samples.M16.csproj", "Release", "net11.0", "osx-arm64")

            fw_in = ("src/Ravia", "src/Ravia.Controls")
            m0_in = ("src/Ravia", "samples/Ravia.Samples.M0")
            m16_in = ("src/Ravia", "src/Ravia.Controls", "samples/Ravia.Samples.M16")

            d_fw_1 = sample_pilot.compute_fixture_build_key(tmp, k_fw, fw_in)
            d_m0_1 = sample_pilot.compute_fixture_build_key(tmp, k_m0, m0_in)
            d_m16_1 = sample_pilot.compute_fixture_build_key(tmp, k_m16, m16_in)

            (tmp / "samples/Ravia.Samples.M16/App.cs").write_text("class M16 { int V = 2; }\n", encoding="utf-8")
            self.assertEqual(d_fw_1, sample_pilot.compute_fixture_build_key(tmp, k_fw, fw_in))
            self.assertEqual(d_m0_1, sample_pilot.compute_fixture_build_key(tmp, k_m0, m0_in))
            self.assertNotEqual(d_m16_1, sample_pilot.compute_fixture_build_key(tmp, k_m16, m16_in))

    def test_w52_shared_library_edit_invalidates_all_real_consumers(self):
        jobs_all, _ = sample_pilot.build_desktop_pilot_jobs(["M0", "M14", "M16"], root=ROOT, rid="osx-arm64")
        by_id = {j.id: j for j in jobs_all}
        shared_inputs = set(by_id["sample.shared.build"].inputs)
        self.assertIn("src/Ravia", shared_inputs)
        self.assertIn("src/Ravia.Controls", shared_inputs)
        for sid in ("M0", "M14", "M16"):
            self.assertIn("sample.shared.build", by_id[f"sample.{sid}.build"].depends)

        # M0 does not depend on Ravia.Controls; its isolated shared build must exclude src/Ravia.Controls.
        jobs_m0, _ = sample_pilot.build_desktop_pilot_jobs(["M0"], root=ROOT, rid="osx-arm64")
        shared_m0 = next(j for j in jobs_m0 if j.id == "sample.shared.build")
        self.assertIn("src/Ravia", shared_m0.inputs)
        self.assertNotIn("src/Ravia.Controls", shared_m0.inputs)

        with tempfile.TemporaryDirectory(prefix="ravia-w52-shared-edit-") as td:
            tmp = Path(td)
            for rel, body in (
                ("src/Ravia/Core.cs", "class Core { int V = 1; }\n"),
                ("src/Ravia.Controls/DataGrid.cs", "class DataGrid { int V = 1; }\n"),
                ("samples/M0/Program.cs", "class M0 {}\n"),
                ("samples/M14/Program.cs", "class M14 {}\n"),
                ("samples/M16/Program.cs", "class M16 {}\n"),
            ):
                p = tmp / rel
                p.parent.mkdir(parents=True, exist_ok=True)
                p.write_text(body, encoding="utf-8")

            k_m0 = sample_pilot.FixtureKey("M0", "samples/M0/M0.csproj", "Release", "net11.0", "osx-arm64")
            k_m14 = sample_pilot.FixtureKey("M14", "samples/M14/M14.csproj", "Release", "net11.0", "osx-arm64")
            k_m16 = sample_pilot.FixtureKey("M16", "samples/M16/M16.csproj", "Release", "net11.0", "osx-arm64")
            in_m0 = ("src/Ravia", "samples/M0")
            in_m14 = ("src/Ravia", "src/Ravia.Controls", "samples/M14")
            in_m16 = ("src/Ravia", "src/Ravia.Controls", "samples/M16")

            b_m0 = sample_pilot.compute_fixture_build_key(tmp, k_m0, in_m0)
            b_m14 = sample_pilot.compute_fixture_build_key(tmp, k_m14, in_m14)
            b_m16 = sample_pilot.compute_fixture_build_key(tmp, k_m16, in_m16)

            # Edit src/Ravia.Controls -> invalidates M14 and M16, leaves M0 valid.
            (tmp / "src/Ravia.Controls/DataGrid.cs").write_text("class DataGrid { int V = 2; }\n", encoding="utf-8")
            self.assertEqual(b_m0, sample_pilot.compute_fixture_build_key(tmp, k_m0, in_m0))
            self.assertNotEqual(b_m14, sample_pilot.compute_fixture_build_key(tmp, k_m14, in_m14))
            self.assertNotEqual(b_m16, sample_pilot.compute_fixture_build_key(tmp, k_m16, in_m16))

            # Edit src/Ravia -> invalidates ALL consumers (M0, M14, M16).
            c_m14 = sample_pilot.compute_fixture_build_key(tmp, k_m14, in_m14)
            c_m16 = sample_pilot.compute_fixture_build_key(tmp, k_m16, in_m16)
            (tmp / "src/Ravia/Core.cs").write_text("class Core { int V = 2; }\n", encoding="utf-8")
            self.assertNotEqual(b_m0, sample_pilot.compute_fixture_build_key(tmp, k_m0, in_m0))
            self.assertNotEqual(c_m14, sample_pilot.compute_fixture_build_key(tmp, k_m14, in_m14))
            self.assertNotEqual(c_m16, sample_pilot.compute_fixture_build_key(tmp, k_m16, in_m16))

    def test_w52_static_nativeaot_publish_always_relinks_with_no_dynamic_shortcut(self):
        all_desktop = [s.id for s in sample_pilot.CATALOG if s.platform == "desktop" and s.variant != "software"]
        jobs_list, _ = sample_pilot.build_desktop_pilot_jobs(all_desktop, root=ROOT, rid="osx-arm64")
        by_id = {j.id: j for j in jobs_list}

        for sid in all_desktop:
            pub = by_id[f"sample.{sid}.publish"]
            ver = by_id[f"sample.{sid}.verify"]
            cmd = " ".join(pub.command)
            self.assertIn("dotnet publish", cmd)
            self.assertIn("rm -rf", cmd)
            self.assertNotIn("libravia_native.dylib", cmd)
            self.assertIn("sample.native.default", pub.depends)
            self.assertIn(f"sample.{sid}.publish", ver.depends)
            self.assertIn("verify-artifact", " ".join(ver.command))

        # Native targets link static archive for PublishAot=true, strip sidecar dylibs, and skip dynamic copy.
        native_targets = (ROOT / "src/Ravia.App/buildTransitive/Ravia.App.Native.targets").read_text(encoding="utf-8")
        self.assertIn('<DirectPInvoke Include="ravia_native" />', native_targets)
        self.assertIn('$(RaviaNativeLinkDir)/libravia_native.a', native_targets)
        self.assertIn("RemoveRaviaNativeDynamicLibForAot", native_targets)
        self.assertIn("'$(PublishAot)' != 'true'", native_targets)

        # Native edit invalidates NativeAOT build key while keeping managed shared inputs intact.
        with tempfile.TemporaryDirectory(prefix="ravia-w52-aot-relink-") as td:
            tmp = Path(td)
            for rel, body in (
                ("src/Ravia/Core.cs", "class Core {}\n"),
                ("native/ravia_native/src/lib.rs", "pub fn v() -> i32 { 1 }\n"),
                ("samples/M16/App.cs", "class App {}\n"),
            ):
                p = tmp / rel
                p.parent.mkdir(parents=True, exist_ok=True)
                p.write_text(body, encoding="utf-8")

            k_shared = sample_pilot.FixtureKey("Shared", "src/Ravia/Ravia.csproj", "Release", "net11.0", "osx-arm64")
            k_aot = sample_pilot.FixtureKey("M16", "samples/M16/M16.csproj", "Release", "net11.0", "osx-arm64",
                                            properties=(("PublishAot", "true"),))
            shared_before = sample_pilot.compute_fixture_build_key(tmp, k_shared, ("src/Ravia",))
            aot_before = sample_pilot.compute_fixture_build_key(tmp, k_aot, ("src/Ravia", "native/ravia_native", "samples/M16"))

            (tmp / "native/ravia_native/src/lib.rs").write_text("pub fn v() -> i32 { 2 }\n", encoding="utf-8")
            self.assertEqual(shared_before, sample_pilot.compute_fixture_build_key(tmp, k_shared, ("src/Ravia",)))
            self.assertNotEqual(aot_before, sample_pilot.compute_fixture_build_key(tmp, k_aot, ("src/Ravia", "native/ravia_native", "samples/M16")))

    def test_w52_packaging_aot_and_sample_pilot_never_read_developer_cache(self):
        isolated_files = (
            "tools/validation/sample_pilot.py",
            "tools/pack-nuget.sh",
            "tools/verify-nuget-feed.sh",
            "tools/verify-nuget-m9-modes.sh",
            "tools/verify-nuget-m15-external.sh",
            "tools/verify-nuget-m16-styles.sh",
            "tools/validation/aot_check.py",
            "tools/aot-check-mobile.sh",
        )
        for rel in isolated_files:
            path = ROOT / rel
            self.assertTrue(path.is_file(), f"Missing expected packaging/AOT script: {rel}")
            text = path.read_text(encoding="utf-8")
            self.assertNotIn("rust-developer", text, f"{rel} must NEVER reference artifacts/rust-developer/")
            self.assertNotIn("developer_cache", text, f"{rel} must NEVER import or call developer_cache")

        # Defense-in-depth: run_pilot strips RAVIA_DEV_CACHE_GRANT and forces RAVIA_DEV_CACHE=0/BYPASS=1.
        with tempfile.TemporaryDirectory(prefix="ravia-w52-pilot-env-") as td:
            tmp = Path(td)
            (tmp / "src").mkdir()
            (tmp / "src/in.txt").write_text("ok\n", encoding="utf-8")
            fake_job = model.Job(
                id="dummy", kind="report", command=("/bin/sh", "-c", "true"),
                inputs=("src/in.txt",), configuration=model.Configuration("dummy", "Release"),
                evidence=model.Evidence("exit code"), timeout=5.0, cleanup_owner="sample-pilot",
            )
            captured_env: dict[str, str] = {}

            def _fake_submit(_root, _jobs, **kwargs):
                captured_env.update(kwargs.get("env") or {})
                return {"outcome": "passed", "jobs": {}, "peak_memory_mb": 0.0}

            import live_schedule
            import unittest.mock as _mock

            with _mock.patch.dict(os.environ, {"RAVIA_DEV_CACHE": "1", "RAVIA_DEV_CACHE_GRANT": "run123:quick"}, clear=False):
                with _mock.patch.object(sample_pilot, "build_desktop_pilot_jobs", return_value=([fake_job], {})):
                    with _mock.patch.object(live_schedule, "submit_jobs", side_effect=_fake_submit):
                        rep = sample_pilot.run_pilot(
                            ["M16"], root=tmp, workers=1, publish_mode="serial",
                            run_rel_dir="artifacts/sample-pilot", reservations_dir=tmp / "res",
                        )
            self.assertEqual("passed", rep["outcome"])
            self.assertEqual("0", captured_env.get("RAVIA_DEV_CACHE"))
            self.assertEqual("1", captured_env.get("RAVIA_DEV_CACHE_BYPASS"))
            self.assertNotIn("RAVIA_DEV_CACHE_GRANT", captured_env)


if __name__ == "__main__":
    unittest.main()
