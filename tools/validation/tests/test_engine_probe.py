"""Unit tests for DX2 Step 2.4 engine probe (`tools/validation/engine_probe.py`) and all 6
mandatory failure controls (without starting full product builds)."""

import sys

sys.dont_write_bytecode = True

import importlib.util
from pathlib import Path
import shutil
import subprocess
import tempfile
import threading
import time
import unittest
import unittest.mock
try:
    import fcntl
except ImportError:
    fcntl = None

TOOLS_VALIDATION = Path(__file__).resolve().parents[1]
if str(TOOLS_VALIDATION) not in sys.path:
    sys.path.insert(0, str(TOOLS_VALIDATION))

import engine_probe


class EngineProbePolicyTests(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = Path(tempfile.mkdtemp(prefix="ravia-test-engine-probe-"))
        self.addCleanup(lambda: shutil.rmtree(self.tmp, ignore_errors=True))
        self.repo = self.tmp / "repo"
        self.run_root = self.tmp / "run-1"
        self.run_root.mkdir(parents=True)
        # Seed minimal contract, binding, and private files inside disposable fake repo.
        files = {
            "Directory.Build.props": "<Project />\n",
            "Directory.Build.targets": "<Project />\n",
            "Directory.Packages.props": "<Project />\n",
            "src/Ravia/Arena/FramePacket.cs": "struct FramePacket { public int A; }\n",
            "src/Ravia.Gpu/NativeMethods.cs": "static class NativeMethods {}\n",
            "tests/Ravia.Engine.Tests/EnginePacketAndLayoutTests.cs": "class T {}\n",
            "native/ravia_geometry/src/lib.rs": "pub struct LayoutBox;\n",
            "native/ravia_frame/Cargo.toml": "[package]\nname='ravia_frame'\n",
            "native/ravia_frame/src/abi.rs": "pub struct FramePacket;\n",
            "native/ravia_layout/Cargo.toml": "[package]\nname='ravia_layout'\n",
            "native/ravia_layout/src/metrics.rs": "pub trait TextMetrics {}\n",
            "native/ravia_layout/src/lib.rs": "pub struct LayoutState;\n",
            "native/ravia_native/src/abi.rs": "pub use ravia_frame::abi::*;\n",
            "native/ravia_native/src/layout.rs": "pub struct RaviaContext;\n",
        }
        for rel, content in files.items():
            target = self.repo / rel
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_text(content, encoding="utf-8")

        self.dll = self.run_root / "consumer-bin" / "Ravia.Engine.Tests.dll"
        self.dll.parent.mkdir(parents=True)
        self.dll.write_bytes(b"managed-consumer-v1")

        self.stage1 = self.run_root / "stage-01"
        self.stage1.mkdir(parents=True)
        self.lib1 = self.stage1 / engine_probe.desktop_dylib_name()
        self.lib1.write_bytes(b"native-binary-v1")

    def _make_provenance(self, **overrides) -> engine_probe.Provenance:
        base = dict(
            run_id="run-0001",
            os_name="osx",
            arch="arm64",
            rid="osx-arm64",
            configuration="Debug",
            flavor="default",
            features=("software-renderer",),
            link_mode="dynamic",
            publish_aot=False,
            toolchain={"rustc": "1.95", "cargo": "1.95", "dotnet": "11.0"},
            abi_digest=engine_probe.compute_abi_digest(self.repo),
            consumer_input_digest=engine_probe.compute_consumer_input_digest(self.repo),
            native_source_revision="abc123",
            native_stamp_digest="stamp-v1",
            run_root=str(self.run_root),
            consumer_dll_path=str(self.dll),
            consumer_dll_sha256=engine_probe.sha256_file(self.dll),
            staged_lib_path=str(self.lib1),
            staged_lib_sha256=engine_probe.sha256_file(self.lib1),
        )
        base.update(overrides)
        return engine_probe.Provenance(**base)

    # Control 1: Stale or mismatched native library digest/path
    def test_control1_rejects_stale_or_mismatched_digest_and_path(self) -> None:
        real_sha = engine_probe.sha256_file(self.lib1)
        good_report = {
            "loaded_path": str(self.lib1.resolve()),
            "loaded_sha256": real_sha,
            "flavor": "default",
        }
        engine_probe.verify_staged_artifact(self.lib1, real_sha, "default", good_report)

        with self.assertRaisesRegex(engine_probe.ProbePolicyError, "Stale or mismatched native library digest"):
            engine_probe.verify_staged_artifact(self.lib1, "0" * 64, "default", good_report)

        wrong_child_sha = dict(good_report, loaded_sha256="f" * 64)
        with self.assertRaisesRegex(engine_probe.ProbePolicyError, "SHA-256 mismatch"):
            engine_probe.verify_staged_artifact(self.lib1, real_sha, "default", wrong_child_sha)

        other_lib = self.run_root / "stage-02" / self.lib1.name
        other_lib.parent.mkdir(parents=True)
        other_lib.write_bytes(b"native-binary-v1")
        wrong_child_path = dict(good_report, loaded_path=str(other_lib.resolve()))
        with self.assertRaisesRegex(engine_probe.ProbePolicyError, "path mismatch"):
            engine_probe.verify_staged_artifact(self.lib1, real_sha, "default", wrong_child_path)

    # Control 2: Wrong flavor / features
    def test_control2_rejects_wrong_flavor_in_runtime_report_and_reuse_check(self) -> None:
        real_sha = engine_probe.sha256_file(self.lib1)
        for wrong_flavor in ("three", "no-software"):
            report = {
                "loaded_path": str(self.lib1.resolve()),
                "loaded_sha256": real_sha,
                "flavor": wrong_flavor,
            }
            with self.assertRaisesRegex(engine_probe.ProbePolicyError, "flavor mismatch"):
                engine_probe.verify_staged_artifact(self.lib1, real_sha, "default", report)

        prev = self._make_provenance(flavor="default")
        eligible, reasons = engine_probe.check_managed_reuse_eligibility(
            prev,
            os_name="osx",
            arch="arm64",
            configuration="Debug",
            flavor="three",
            toolchain=prev.toolchain,
            abi_digest=prev.abi_digest,
            consumer_input_digest=prev.consumer_input_digest,
            run_id=prev.run_id,
            run_root=self.run_root,
        )
        self.assertFalse(eligible)
        self.assertTrue(any("flavor" in r for r in reasons))

        with self.assertRaises(engine_probe.ProbePolicyError):
            engine_probe.flavor_features("unknown-flavor")

    # Control 3: Changed contract/binding inputs force managed consumer rebuild; private Rust edit allows reuse
    def test_control3_private_rust_edit_allows_reuse_while_contract_edit_forces_rebuild(self) -> None:
        prev = self._make_provenance()

        # Private Rust edit in ravia_layout/src/lib.rs or ravia_native/src/layout.rs leaves ABI + consumer digests unchanged.
        (self.repo / "native/ravia_layout/src/lib.rs").write_text("pub struct LayoutState { pub v: u32 }\n", encoding="utf-8")
        (self.repo / "native/ravia_native/src/layout.rs").write_text("pub struct RaviaContext { pub v: u32 }\n", encoding="utf-8")
        eligible, reasons = engine_probe.check_managed_reuse_eligibility(
            prev,
            os_name="osx",
            arch="arm64",
            configuration="Debug",
            flavor="default",
            toolchain=prev.toolchain,
            abi_digest=engine_probe.compute_abi_digest(self.repo),
            consumer_input_digest=engine_probe.compute_consumer_input_digest(self.repo),
            run_id=prev.run_id,
            run_root=self.run_root,
        )
        self.assertTrue(eligible, f"Unexpected rebuild reasons: {reasons}")

        # Edit a contract/binding file (FramePacket.cs, NativeMethods.cs, ravia_frame/abi.rs, ravia_layout/metrics.rs) -> MUST refuse reuse!
        for contract_file in (
            "src/Ravia/Arena/FramePacket.cs",
            "src/Ravia.Gpu/NativeMethods.cs",
            "native/ravia_frame/src/abi.rs",
            "native/ravia_layout/src/metrics.rs",
        ):
            path = self.repo / contract_file
            original = path.read_text(encoding="utf-8")
            try:
                path.write_text(original + "// contract changed\n", encoding="utf-8")
                eligible, reasons = engine_probe.check_managed_reuse_eligibility(
                    prev,
                    os_name="osx",
                    arch="arm64",
                    configuration="Debug",
                    flavor="default",
                    toolchain=prev.toolchain,
                    abi_digest=engine_probe.compute_abi_digest(self.repo),
                    consumer_input_digest=engine_probe.compute_consumer_input_digest(self.repo),
                    run_id=prev.run_id,
                    run_root=self.run_root,
                )
                self.assertFalse(eligible, f"{contract_file} edit must force managed rebuild")
                self.assertTrue(any("rebuild required" in r for r in reasons), f"{contract_file}: {reasons}")
            finally:
                path.write_text(original, encoding="utf-8")

    # Control 4: Refuses live-process library swap
    def test_control4_refuses_live_process_library_swap(self) -> None:
        engine_probe.validate_live_process_policy(False)
        with self.assertRaisesRegex(engine_probe.ProbePolicyError, "live-process native library swap"):
            engine_probe.validate_live_process_policy(True)

    # Control 5: Refuses cross-gate artifact reuse and staging directory reuse
    def test_control5_refuses_cross_gate_and_same_dir_staging_reuse(self) -> None:
        outside = self.tmp / "other-gate-run" / "stage-01"
        outside.mkdir(parents=True)
        with self.assertRaisesRegex(engine_probe.ProbePolicyError, "cross-gate staging directory"):
            engine_probe.validate_run_staging_root(outside, self.run_root)

        used: set[Path] = set()
        fresh = engine_probe.validate_run_staging_root(self.run_root / "stage-a", self.run_root, used)
        used.add(fresh)
        with self.assertRaisesRegex(engine_probe.ProbePolicyError, "staging directory reuse"):
            engine_probe.validate_run_staging_root(self.run_root / "stage-a", self.run_root, used)

        prev = self._make_provenance(run_id="run-0001")
        other_run_root = self.tmp / "run-2"
        other_run_root.mkdir()
        eligible, reasons = engine_probe.check_managed_reuse_eligibility(
            prev,
            os_name="osx",
            arch="arm64",
            configuration="Debug",
            flavor="default",
            toolchain=prev.toolchain,
            abi_digest=prev.abi_digest,
            consumer_input_digest=prev.consumer_input_digest,
            run_id="run-0002",
            run_root=other_run_root,
        )
        self.assertFalse(eligible)
        self.assertTrue(any("cross-gate reuse" in r for r in reasons))

    # Control 6: Refuses dynamic staging for static / NativeAOT consumers
    def test_control6_refuses_dynamic_staging_for_static_or_aot_consumers(self) -> None:
        engine_probe.validate_consumer_link_mode("dynamic", False)
        with self.assertRaisesRegex(engine_probe.ProbePolicyError, "static/NativeAOT"):
            engine_probe.validate_consumer_link_mode("static", False)
        with self.assertRaisesRegex(engine_probe.ProbePolicyError, "static/NativeAOT"):
            engine_probe.validate_consumer_link_mode("dynamic", True)

        prev = self._make_provenance()
        with self.assertRaisesRegex(engine_probe.ProbePolicyError, "static/NativeAOT"):
            engine_probe.check_managed_reuse_eligibility(
                prev,
                os_name="osx",
                arch="arm64",
                configuration="Debug",
                flavor="default",
                toolchain=prev.toolchain,
                abi_digest=prev.abi_digest,
                consumer_input_digest=prev.consumer_input_digest,
                run_id=prev.run_id,
                run_root=self.run_root,
                link_mode="static",
                publish_aot=True,
            )

    def test_parse_probe_output_extracts_all_fields(self) -> None:
        sample = (
            "  Passed EngineConsumer_LoadedNativeLibrary_MatchesExpectedPathDigestAndFlavor [12 ms]\n"
            "  Standard Output Messages:\n"
            " [engine-probe] loaded_path=/private/tmp/s1/libravia_native.dylib "
            "loaded_sha256=abcdef012345 flavor=default software_compiled=True three_exported=False solved_root_width=160.00\n"
        )
        parsed = engine_probe.parse_probe_output(sample)
        self.assertEqual(parsed["loaded_path"], "/private/tmp/s1/libravia_native.dylib")
        self.assertEqual(parsed["loaded_sha256"], "abcdef012345")
        self.assertEqual(parsed["flavor"], "default")
        self.assertEqual(parsed["solved_root_width"], "160.00")

        # L5: JSON probe line supports loaded_path containing spaces.
        json_line = (
            ' [engine-probe] {"loaded_path":"/tmp/dir with spaces/libravia_native.dylib",'
            '"loaded_sha256":"deadbeef","flavor":"default","software_compiled":"True",'
            '"three_exported":"False","solved_root_width":"160.00"}\n'
        )
        parsed_json = engine_probe.parse_probe_output(json_line)
        self.assertEqual(parsed_json["loaded_path"], "/tmp/dir with spaces/libravia_native.dylib")
        self.assertEqual(parsed_json["loaded_sha256"], "deadbeef")

    def test_l6_l7_m5_missing_probe_filter_provenance_and_lock(self) -> None:
        # L6: empty probe_report raises explicit probe-did-not-run error rather than path mismatch.
        staged = self.run_root / "stage-x/libravia_native.dylib"
        staged.parent.mkdir(parents=True)
        staged.write_bytes(b"lib-bytes")
        sha = engine_probe.sha256_file(staged)
        with self.assertRaisesRegex(engine_probe.ProbePolicyError, "did not run"):
            engine_probe.verify_staged_artifact(staged, sha, "default", {})

        # L6: run_consumer_process appends EngineNativeLibraryProbeTests when filter omits it.
        seen_cmd: list[list[str]] = []

        def fake_test_run(cmd, env=None, capture_output=True, text=True, check=False):
            seen_cmd.append(list(cmd))
            return subprocess.CompletedProcess(cmd, 0, stdout="", stderr="")

        with unittest.mock.patch.object(engine_probe.subprocess, "run", side_effect=fake_test_run):
            engine_probe.run_consumer_process(
                self.run_root / "Ravia.Engine.Tests.dll",
                staged,
                expected_sha256=sha,
                expected_flavor="default",
                results_dir=self.run_root / "res",
                filter_expr="FullyQualifiedName~EnginePacketAndLayoutTests",
            )
        idx = seen_cmd[0].index("--filter")
        self.assertIn("EngineNativeLibraryProbeTests", seen_cmd[0][idx + 1])

        # L7: global.json and native MSBuild targets are tracked in CONSUMER_INPUT_PATTERNS.
        self.assertIn("global.json", engine_probe.CONSUMER_INPUT_PATTERNS)
        self.assertIn("src/Ravia.App/msbuild/**", engine_probe.CONSUMER_INPUT_PATTERNS)
        self.assertIn("src/Ravia.App/buildTransitive/Ravia.App.Native.*", engine_probe.CONSUMER_INPUT_PATTERNS)

        # M5: main() refuses to run without cleanup.py gate worktree lock.
        import os
        env_backup = os.environ.pop("RAVIA_RUN_ID", None)
        try:
            rc = engine_probe.main(["--repo-root", str(self.tmp)])
            self.assertEqual(1, rc)
        finally:
            if env_backup is not None:
                os.environ["RAVIA_RUN_ID"] = env_backup

    def test_m3_build_and_stage_native_syncs_stamp_before_and_after_cargo_and_tracks_ffi_and_analyzers(self) -> None:
        self.assertIn("native/ravia_native/src/ffi*.rs", engine_probe.CONTRACT_PATTERNS)
        self.assertIn("tools/Ravia.Analyzers/**", engine_probe.CONSUMER_INPUT_PATTERNS)

        fake_repo = self.tmp / "fake-repo"
        (fake_repo / "tools").mkdir(parents=True)
        (fake_repo / "tools/ravia-native-stamp.py").write_text("# stub\n", encoding="utf-8")
        (fake_repo / "tools/ravia-cargo-build.sh").write_text("#!/bin/sh\n", encoding="utf-8")

        calls: list[list[str]] = []

        def fake_run(cmd, cwd=None, env=None, capture_output=True, text=True, check=False):
            calls.append(list(cmd))
            if any("ravia-cargo-build.sh" in str(x) for x in cmd):
                idx = cmd.index("--stage-cdylib")
                staged = Path(cmd[idx + 1])
                staged.parent.mkdir(parents=True, exist_ok=True)
                staged.write_bytes(b"fake-dylib-bytes")
            return subprocess.CompletedProcess(cmd, 0, stdout="", stderr="")

        with unittest.mock.patch.object(engine_probe.subprocess, "run", side_effect=fake_run):
            staged_path, digest = engine_probe.build_and_stage_native(
                fake_repo,
                self.run_root,
                "stage-stamp-check",
                flavor="default",
                profile="debug",
            )
        self.assertTrue(staged_path.is_file())
        self.assertEqual(len(digest), 64)
        self.assertEqual(len(calls), 3, f"Expected pre-stamp, cargo-build, post-stamp; got {calls}")
        self.assertIn("ravia-native-stamp.py", calls[0][2])
        self.assertNotIn("--post-build", calls[0])
        self.assertIn("--target-dir", calls[0])
        self.assertIn("ravia-cargo-build.sh", calls[1][1])
        self.assertIn("ravia-native-stamp.py", calls[2][2])
        self.assertIn("--post-build", calls[2])


class NativeStampCargoLockRegressionTests(unittest.TestCase):
    """Regression test for F25: `ravia-native-stamp.py` must wait for Cargo's `.cargo-lock`
    before invalidating `.fingerprint/` entries on a shared `native/target`."""

    @unittest.skipIf(fcntl is None, "POSIX flock required")
    def test_f25_sync_stamp_waits_for_cargo_profile_lock_before_invalidating_fingerprints(self) -> None:
        stamp_path = Path(__file__).resolve().parents[3] / "tools/ravia-native-stamp.py"
        spec = importlib.util.spec_from_file_location("ravia_native_stamp_f25", stamp_path)
        assert spec is not None and spec.loader is not None
        stamp_mod = importlib.util.module_from_spec(spec)
        sys.modules[spec.name] = stamp_mod
        spec.loader.exec_module(stamp_mod)

        tmp = Path(tempfile.mkdtemp(prefix="ravia-f25-lock-test-"))
        self.addCleanup(lambda: shutil.rmtree(tmp, ignore_errors=True))
        native = tmp / "native"
        (native / "ravia_native/src").mkdir(parents=True)
        (native / "Cargo.toml").write_text('[workspace]\nmembers = ["ravia_native"]\nresolver = "2"\n', encoding="utf-8")
        (native / "Cargo.lock").write_text("version = 4\n", encoding="utf-8")
        (native / "ravia_native/Cargo.toml").write_text(
            '[package]\nname = "ravia_native"\nversion = "0.1.0"\nedition = "2021"\n', encoding="utf-8"
        )
        (native / "ravia_native/src/lib.rs").write_text("pub fn ok() {}\n", encoding="utf-8")

        target_dir = native / "target"
        fp_file = target_dir / "debug/.fingerprint/ravia_native-deadbeef/invoked.timestamp"
        fp_file.parent.mkdir(parents=True)
        fp_file.write_text("active", encoding="utf-8")

        # Hold Cargo's profile lock to simulate an active `Ravia.Host.iOS` cargo build.
        lock_file = target_dir / "debug/.cargo-lock"
        done = threading.Event()
        errors: list[BaseException] = []

        def run_stamp() -> None:
            try:
                stamp_mod.sync_stamp(
                    manifest_path=native / "Cargo.toml",
                    target_dir=target_dir,
                    package="ravia_native",
                    lib_name="ravia_native",
                    target_os="desktop",
                    rid="osx-arm64",
                    profile="debug",
                    flavor="default",
                )
            except BaseException as exc:  # pragma: no cover
                errors.append(exc)
            finally:
                done.set()

        with lock_file.open("a+b") as fh:
            fcntl.flock(fh.fileno(), fcntl.LOCK_EX)
            worker = threading.Thread(target=run_stamp, daemon=True)
            worker.start()
            # While the lock is held, stamp MUST block and MUST NOT delete the active fingerprint!
            self.assertFalse(done.wait(timeout=0.35), "sync_stamp bypassed Cargo's .cargo-lock")
            self.assertTrue(fp_file.is_file(), "active .fingerprint file was deleted while Cargo held lock")
            fcntl.flock(fh.fileno(), fcntl.LOCK_UN)

        self.assertTrue(done.wait(timeout=5.0), "sync_stamp did not finish after lock release")
        self.assertEqual(errors, [])
        self.assertFalse(fp_file.exists(), "stale .fingerprint should be invalidated after lock release")


if __name__ == "__main__":
    unittest.main()
