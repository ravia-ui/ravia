"""Unit tests for DX3 W1 native-flavor reporting and NF-1..NF-7 fail-closed controls."""

import contextlib
import io
import json
from pathlib import Path
import sys
import tempfile
import time
import unittest
from unittest.mock import patch
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "tools/validation"))
import coverage
import inventory
import native_flavor
import planner
import results
import runner


def make_trx(rows, storage_path, outcome="Completed"):
    ran = [r for r in rows if r[3] != "NotExecuted"]
    defs = "".join(
        f'<UnitTest id="id-{i}" name="{escape(tn)}" storage="{escape(str(storage_path))}">'
        f'<TestMethod className="{escape(cls)}" name="{escape(m)}"/></UnitTest>'
        for i, (cls, m, tn, _, _) in enumerate(rows)
    )
    res = "".join(
        f'<UnitTestResult executionId="exec-{i}" testId="id-{i}" testName="{escape(tn)}" '
        f'outcome="{o}" duration="{dur}"/>'
        for i, (_, _, tn, o, dur) in enumerate(rows)
    )
    return (
        '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
        f'<Results>{res}</Results><TestDefinitions>{defs}</TestDefinitions>'
        f'<ResultSummary outcome="{outcome}"><Counters executed="{len(ran)}"/></ResultSummary>'
        '</TestRun>'
    )


def make_cobertura(hits, source="/repo/src/", filename="A.cs", assembly="Ravia"):
    lines = "".join(f'<line number="{n}" hits="{h}"/>' for n, h in hits.items())
    return (
        f'<coverage><sources><source>{source}</source></sources>'
        f'<packages><package name="{assembly}"><classes>'
        f'<class filename="{filename}"><methods/><lines>{lines}</lines></class>'
        f'</classes></package></packages></coverage>'
    )


def fake_symbol_reader(lib_path):
    """Read synthetic marker bytes in unit tests to simulate real `nm` symbol extraction."""
    text = Path(lib_path).read_text(encoding="utf-8")
    if text == "default":
        return {"_ravia_context_create", "_ravia_software_create"}, "T _ravia_context_create\nt ravia_software::draw\n", None
    if text == "three":
        return (
            {"_ravia_context_create", "_ravia_three_context_create", "_ravia_software_create"},
            "T _ravia_context_create\nT _ravia_three_context_create\nt ravia_software::draw\n",
            None,
        )
    if text == "three-no-software":
        return (
            {"_ravia_context_create", "_ravia_three_context_create"},
            "T _ravia_context_create\nT _ravia_three_context_create\n",
            None,
        )
    if text == "no-software":
        return {"_ravia_context_create", "_ravia_software_create"}, "T _ravia_context_create\nT _ravia_software_create\n", None
    if text == "corrupt":
        return {"_unrelated_symbol"}, "T _unrelated_symbol\n", None
    return set(), "", f"nm failed for marker {text!r}"


class NativeFlavorUnitTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(prefix="ravia-flavor-")
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name).resolve()

    def _stage_suite(self, suite, *, stamp=None, lib_marker=None, config="Debug"):
        bin_dir = self.root / "tests" / suite / "bin" / config / "net11.0"
        obj_dir = self.root / "tests" / suite / "obj" / config / "net11.0"
        bin_dir.mkdir(parents=True, exist_ok=True)
        obj_dir.mkdir(parents=True, exist_ok=True)
        dll = bin_dir / f"{suite}.dll"
        dll.write_bytes(b"MZ")
        if stamp is not None:
            (obj_dir / "ravia-native-asset.stamp").write_text(stamp, encoding="utf-8")
        if lib_marker is not None:
            (bin_dir / "libravia_native.dylib").write_text(lib_marker, encoding="utf-8")
        return bin_dir, dll

    def test_real_manifest_expected_flavors_match_controlled_taxonomy(self):
        manifest = planner.load_manifest(ROOT)
        suite_flavors = native_flavor.expected_suite_flavors(manifest)
        self.assertEqual(35, len(suite_flavors))
        for name in ("Ravia.Three.Tests", "Ravia.Samples.M10.Tests", "Ravia.Three.Video.Tests"):
            self.assertEqual("three", suite_flavors[name], name)
        for name in ("Ravia.Tests", "Ravia.Rendering.Tests", "Ravia.Controls.Rendering.Tests", "Ravia.Tools.Tests", "Ravia.A2Ui.Tests", "Ravia.Engine.Tests", "Ravia.Integration.Tests", "Ravia.Host.MacOS.Tests",
                     "Ravia.Samples.M2a2.Tests", "Ravia.Samples.M14.Tests", "Ravia.Samples.M15.Tests",
                     "Ravia.Samples.M16.Tests", "Ravia.Samples.M16.Web.Tests"):
            self.assertEqual("default", suite_flavors[name], name)
        for name in ("Ravia.Runtime.Tests", "Ravia.Controls.Tests", "Ravia.Navigation.Tests", "Ravia.RichText.Tests", "Ravia.Portable.Tests",
                     "Ravia.Maps.Tests", "Ravia.MapLibre.Tests", "Ravia.Rust.Tests",
                     "Ravia.Sqlite.Tests", "Ravia.Web.Tests", "Ravia.Video.Tests", "Ravia.Audio.Tests",
                     "Ravia.Camera.Tests", "Ravia.WebView.Tests", "Ravia.Billing.Tests",
                     "Ravia.PushNotifications.Tests", "Ravia.Samples.M7d.Web.Tests"):
            self.assertEqual("ManagedOnly", suite_flavors[name], name)
        for name in ("Ravia.Compiler.Tests", "Ravia.LanguageServer.Tests"):
            self.assertEqual("none", suite_flavors[name], name)
        # Native Cargo checks
        self.assertEqual("three", native_flavor.expected_flavor_for_check(manifest["checks"]["rust.coverage.three"]))
        self.assertEqual("three", native_flavor.expected_flavor_for_check(manifest["checks"]["test.native.gpu.three"]))
        self.assertEqual("default", native_flavor.expected_flavor_for_check(manifest["checks"]["rust.coverage.default"]))
        self.assertEqual("no-software", native_flavor.expected_flavor_for_check(manifest["checks"]["rust.lint.no-software"]))
        self.assertEqual("no-software", native_flavor.expected_flavor_for_check(manifest["checks"]["rust.software-optout"]))

    def test_every_managed_only_suite_declares_managed_only_in_csproj(self):
        """Ensure build-tests.proj (no CLI override) writes ManagedOnly stamps for every ManagedOnly suite."""
        manifest = planner.load_manifest(ROOT)
        suite_flavors = native_flavor.expected_suite_flavors(manifest)
        for suite, flavor in sorted(suite_flavors.items()):
            if flavor != "ManagedOnly":
                continue
            csproj = ROOT / "tests" / suite / f"{suite}.csproj"
            text = csproj.read_text(encoding="utf-8-sig")
            self.assertIn("<RaviaNativeMode>ManagedOnly</RaviaNativeMode>", text, f"{csproj} missing ManagedOnly")

    def test_read_native_symbols_uses_dynamic_flag_for_linux_so(self):
        seen_cmds = []

        class FakeProc:
            def __init__(self, stdout):
                self.returncode = 0
                self.stdout = stdout
                self.stderr = ""

        def fake_run(cmd, **_kwargs):
            seen_cmds.append(cmd)
            return FakeProc("0000000000001000 T ravia_context_create\n")

        with patch.object(native_flavor.shutil, "which", return_value="/usr/bin/nm"), \
                patch.object(native_flavor.subprocess, "run", side_effect=fake_run):
            exports, _all_text, err = native_flavor.read_native_symbols("/tmp/libravia_native.so")
        self.assertIsNone(err)
        self.assertIn("ravia_context_create", exports)
        self.assertEqual(["/usr/bin/nm", "-gD", "/tmp/libravia_native.so"], seen_cmds[0])

    def test_authentic_inspection_covers_all_five_flavors(self):
        self._stage_suite("Three.Tests", stamp="Source|osx-arm64|Debug|three|sw=true|abi=1", lib_marker="three")
        self._stage_suite("Default.Tests", stamp="Source|osx-arm64|Debug||sw=true|abi=1", lib_marker="default")
        self._stage_suite("NoSw.Tests", stamp="Source|osx-arm64|Debug||sw=false|abi=1", lib_marker="no-software")
        self._stage_suite("Managed.Tests", stamp="ManagedOnly|osx-arm64|Debug||sw=true|abi=1", lib_marker=None)
        self._stage_suite("None.Tests", stamp="Source|osx-arm64|Debug||sw=true|abi=1", lib_marker=None)

        expected = {
            "Three.Tests": "three",
            "Default.Tests": "default",
            "NoSw.Tests": "no-software",
            "Managed.Tests": "ManagedOnly",
            "None.Tests": "none",
        }
        observed = {
            suite: native_flavor.inspect_suite(self.root, suite, symbol_reader=fake_symbol_reader)
            for suite in expected
        }
        self.assertEqual([], native_flavor.verify_suite_flavors(observed, expected, list(expected)))
        self.assertEqual("three", observed["Three.Tests"]["flavor"])
        self.assertEqual("default", observed["Default.Tests"]["flavor"])
        self.assertEqual("no-software", observed["NoSw.Tests"]["flavor"])
        self.assertEqual("ManagedOnly", observed["Managed.Tests"]["flavor"])
        self.assertEqual("none", observed["None.Tests"]["flavor"])

    def test_nf1_nf2_missing_unknown_or_empty_flavor_rejected(self):
        expected = {"Three.Tests": "three"}
        # NF-1: missing native_flavors map or missing suite entry
        self.assertTrue(native_flavor.verify_suite_flavors(None, expected, ["Three.Tests"]))
        self.assertTrue(native_flavor.verify_suite_flavors({}, expected, ["Three.Tests"]))
        # NF-2: unknown / empty / null flavor values
        for bad in ("foo", "", None):
            probs = native_flavor.verify_suite_flavors({"Three.Tests": {"flavor": bad, "problems": []}}, expected, ["Three.Tests"])
            self.assertTrue(probs, f"Expected failure for bad flavor {bad!r}")
        # results.judge rejects missing and unknown flavors when expected_flavor is set
        ev = results.Evidence("trx", executed=1, names={"N.T.M"}, assemblies={"three.tests": 1})
        self.assertTrue(any("Missing native flavor" in p for p in results.judge(ev, expected_flavor="three")))
        ev.native_flavor = "foo"
        self.assertTrue(any("Unknown native flavor" in p for p in results.judge(ev, expected_flavor="three")))

    def test_nf3_nf4_nf5_nf7_mismatched_and_forged_artifacts_rejected(self):
        # NF-3 + NF-7: Three suite has default library substituted while stamp claims three -> caught BOTH by stamp conflict and mismatch!
        self._stage_suite("Three.Tests", stamp="Source|osx-arm64|Debug|three|sw=true|abi=1", lib_marker="default")
        obs_three = native_flavor.inspect_suite(self.root, "Three.Tests", symbol_reader=fake_symbol_reader)
        probs = native_flavor.verify_suite_flavors({"Three.Tests": obs_three}, {"Three.Tests": "three"}, ["Three.Tests"])
        joined = "\n".join(probs)
        self.assertIn("disagrees with staged native library", joined)
        self.assertIn("'default' != expected 'three'", joined)

        # NF-4: Default suite has three library staged
        self._stage_suite("Default.Tests", stamp="Source|osx-arm64|Debug|three|sw=true|abi=1", lib_marker="three")
        obs_def = native_flavor.inspect_suite(self.root, "Default.Tests", symbol_reader=fake_symbol_reader)
        probs_def = native_flavor.verify_suite_flavors({"Default.Tests": obs_def}, {"Default.Tests": "default"}, ["Default.Tests"])
        self.assertTrue(any("'three' != expected 'default'" in p for p in probs_def))

        # NF-5a: ManagedOnly suite with staged native library fails
        self._stage_suite("Managed.Tests", stamp="ManagedOnly|osx-arm64|Debug||sw=true|abi=1", lib_marker="default")
        obs_mgr = native_flavor.inspect_suite(self.root, "Managed.Tests", symbol_reader=fake_symbol_reader)
        probs_mgr = native_flavor.verify_suite_flavors({"Managed.Tests": obs_mgr}, {"Managed.Tests": "ManagedOnly"}, ["Managed.Tests"])
        self.assertTrue(any("ManagedOnly output directory" in p for p in probs_mgr))

        # NF-5b: ManagedOnly suite built without ManagedOnly stamp (Source stamp, no lib -> observed 'none') fails
        self._stage_suite("ManagedNoStamp.Tests", stamp="Source|osx-arm64|Debug||sw=true|abi=1", lib_marker=None)
        obs_ns = native_flavor.inspect_suite(self.root, "ManagedNoStamp.Tests", symbol_reader=fake_symbol_reader)
        probs_ns = native_flavor.verify_suite_flavors(
            {"ManagedNoStamp.Tests": obs_ns}, {"ManagedNoStamp.Tests": "ManagedOnly"}, ["ManagedNoStamp.Tests"]
        )
        self.assertTrue(any("'none' != expected 'ManagedOnly'" in p for p in probs_ns))

        # NF-5c: Source suite with ManagedOnly stamp and no lib fails
        self._stage_suite("SourceAsManaged.Tests", stamp="ManagedOnly|osx-arm64|Debug||sw=true|abi=1", lib_marker=None)
        obs_sm = native_flavor.inspect_suite(self.root, "SourceAsManaged.Tests", symbol_reader=fake_symbol_reader)
        probs_sm = native_flavor.verify_suite_flavors(
            {"SourceAsManaged.Tests": obs_sm}, {"SourceAsManaged.Tests": "default"}, ["SourceAsManaged.Tests"]
        )
        self.assertTrue(any("'ManagedOnly' != expected 'default'" in p for p in probs_sm))

        # NF-7: Substituting a no-software binary into a default suite with sw=true stamp MUST fail closed!
        self._stage_suite("NoSwSub.Tests", stamp="Source|osx-arm64|Debug||sw=true|abi=1", lib_marker="no-software")
        obs_nosw = native_flavor.inspect_suite(self.root, "NoSwSub.Tests", symbol_reader=fake_symbol_reader)
        probs_nosw = native_flavor.verify_suite_flavors({"NoSwSub.Tests": obs_nosw}, {"NoSwSub.Tests": "default"}, ["NoSwSub.Tests"])
        joined_nosw = "\n".join(probs_nosw)
        self.assertIn("no ravia_software symbols", joined_nosw)
        self.assertIn("'no-software' != expected 'default'", joined_nosw)

        # Corrupt library missing ravia_context_create fails closed
        self._stage_suite("Corrupt.Tests", stamp="Source|osx-arm64|Debug||sw=true|abi=1", lib_marker="corrupt")
        obs_corrupt = native_flavor.inspect_suite(self.root, "Corrupt.Tests", symbol_reader=fake_symbol_reader)
        self.assertEqual("unknown", obs_corrupt["flavor"])
        self.assertTrue(any("ravia_context_create" in p for p in obs_corrupt["problems"]))

    def test_nf6_cargo_package_flavor_mismatch_fails(self):
        log_default = (
            "[native-layer] crate=ravia_gpu features=default target=lib\n"
            "[native-layer-discovered] tests::smoke\n"
            "     Running unittests src/lib.rs (target/debug/deps/ravia_gpu-0123456789abcdef)\n"
            "running 1 test\n"
            "test tests::smoke ... ok\n"
            "test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out\n"
        )
        ev = results.read_cargo_package(
            log_default,
            expected_crate="ravia_gpu",
            expected_features=("three",),
            expected_target="lib",
            require_metadata=True,
        )
        self.assertEqual("default", ev.native_flavor)
        self.assertEqual("three", ev.expected_native_flavor)
        self.assertTrue(any("Native flavor mismatch" in p for p in ev.problems))
        self.assertTrue(any("Native flavor mismatch" in p for p in results.judge(ev, expected_flavor="three")))

        log_three = log_default.replace("features=default", "features=three")
        ev_ok = results.read_cargo_package(
            log_three,
            expected_crate="ravia_gpu",
            expected_features=("three",),
            expected_target="lib",
            require_metadata=True,
        )
        self.assertEqual("three", ev_ok.native_flavor)
        self.assertEqual([], results.judge(ev_ok, expected_flavor="three"))

    def test_coverage_and_check_reports_record_and_enforce_native_flavors(self):
        (self.root / "App.slnx").write_text(
            '<Solution><Folder Name="/tests/">'
            '<Project Path="tests/Three.Tests/Three.Tests.csproj" />'
            '<Project Path="tests/Managed.Tests/Managed.Tests.csproj" />'
            '</Folder></Solution>',
            encoding="utf-8",
        )
        for suite in ("Three.Tests", "Managed.Tests"):
            p = self.root / "tests" / suite
            p.mkdir(parents=True, exist_ok=True)
            (p / f"{suite}.csproj").write_text("<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>")
            cov_dir = p / "TestResults/run1"
            cov_dir.mkdir(parents=True, exist_ok=True)
            (cov_dir / "coverage.cobertura.xml").write_text(make_cobertura({1: 1}, source=f"{self.root}/src/"))

        manifest_path = self.root / "tools/validation/modules.json"
        manifest_path.parent.mkdir(parents=True, exist_ok=True)
        manifest = {
            "checks": [
                {"id": "test.three", "suite": True, "projects": ["tests/Three.Tests/Three.Tests.csproj"],
                 "native_mode": "Source", "features": ["three"]},
                {"id": "test.managed", "suite": True, "projects": ["tests/Managed.Tests/Managed.Tests.csproj"],
                 "native_mode": "ManagedOnly", "features": []},
            ]
        }
        manifest_path.write_text(json.dumps(manifest), encoding="utf-8")

        _, three_dll = self._stage_suite("Three.Tests", stamp="Source|osx-arm64|Debug|three|sw=true|abi=1", lib_marker="three")
        _, mgr_dll = self._stage_suite("Managed.Tests", stamp="ManagedOnly|osx-arm64|Debug||sw=true|abi=1", lib_marker=None)
        (self.root / "tests/Three.Tests/TestResults/r.trx").write_text(
            make_trx([("N.T", "M", "N.T.M", "Passed", "00:00:00.01")], three_dll), encoding="utf-8"
        )
        (self.root / "tests/Managed.Tests/TestResults/r.trx").write_text(
            make_trx([("N.M", "K", "N.M.K", "Passed", "00:00:00.01")], mgr_dll), encoding="utf-8"
        )

        began = time.time() - 5
        out = io.StringIO()
        with patch.object(native_flavor, "read_native_symbols", fake_symbol_reader), \
                contextlib.redirect_stdout(out), contextlib.redirect_stderr(out):
            rc = coverage.main([
                str(self.root / "App.slnx"), "--minimum", "100",
                "--since", str(began), "--configuration", "Debug", "--run-id", "run-99",
                "--manifest", str(manifest_path),
                "--report", str(self.root / "artifacts/coverage.json"),
                "--lines-report", str(self.root / "artifacts/coverage-lines.json"),
            ])
        self.assertEqual(0, rc, out.getvalue())
        saved = json.loads((self.root / "artifacts/coverage.json").read_text())
        self.assertEqual("three", saved["native_flavors"]["Three.Tests"]["flavor"])
        self.assertEqual("ManagedOnly", saved["native_flavors"]["Managed.Tests"]["flavor"])

        # check_reports passes when coverage.json records matching flavors
        expected_flavors = {"Three.Tests": "three", "Managed.Tests": "ManagedOnly"}
        rep = inventory.check_reports(
            self.root, "App.slnx", began=began, configuration="Debug", run_id="run-99",
            expected_flavors=expected_flavors,
        )
        self.assertTrue(rep["ok"], rep["problems"])

        # NF-3: Tampering coverage.json to record 'default' for Three.Tests fails check_reports
        saved["native_flavors"]["Three.Tests"]["flavor"] = "default"
        (self.root / "artifacts/coverage.json").write_text(json.dumps(saved))
        rep_bad = inventory.check_reports(
            self.root, "App.slnx", began=began, configuration="Debug", run_id="run-99",
            expected_flavors=expected_flavors,
        )
        self.assertFalse(rep_bad["ok"])
        self.assertTrue(any("Three.Tests" in p and "'default' != expected 'three'" in p for p in rep_bad["problems"]))

        # NF-1: Deleting native_flavors from coverage.json fails check_reports
        del saved["native_flavors"]
        (self.root / "artifacts/coverage.json").write_text(json.dumps(saved))
        rep_missing = inventory.check_reports(
            self.root, "App.slnx", began=began, configuration="Debug", run_id="run-99",
            expected_flavors=expected_flavors,
        )
        self.assertFalse(rep_missing["ok"])
        self.assertTrue(any("missing required 'native_flavors'" in p for p in rep_missing["problems"]))

        # NF-7: Substituting a default dylib into Three.Tests/bin fails coverage.py itself
        (self.root / "tests/Three.Tests/bin/Debug/net11.0/libravia_native.dylib").write_text("default", encoding="utf-8")
        out_fail = io.StringIO()
        with patch.object(native_flavor, "read_native_symbols", fake_symbol_reader), \
                contextlib.redirect_stdout(out_fail), contextlib.redirect_stderr(out_fail):
            rc_fail = coverage.main([
                str(self.root / "App.slnx"), "--minimum", "100",
                "--since", str(began), "--configuration", "Debug", "--run-id", "run-99",
                "--manifest", str(manifest_path),
            ])
        self.assertEqual(1, rc_fail)
        self.assertIn("Three.Tests", out_fail.getvalue())
        self.assertIn("'default' != expected 'three'", out_fail.getvalue())

    def test_runner_records_and_enforces_native_flavor_from_trx_output_dir(self):
        _, three_dll = self._stage_suite("Three.Tests", stamp="Source|osx-arm64|Debug|three|sw=true|abi=1", lib_marker="three")
        trx_text = make_trx([("N.T", "M", "N.T.M", "Passed", "00:00:00.01")], three_dll)
        manifest = {
            "modules": [], "allowed_skips": {}, "quick_suites": {},
            "checks": {
                "test.three": {
                    "command": ["make", "test-lane", "PROJECT=tests/Three.Tests/Three.Tests.csproj"],
                    "projects": ["tests/Three.Tests/Three.Tests.csproj"],
                    "suite": True, "tools": [], "depends": [], "cwd": ".",
                    "filtered_command": None, "native_mode": "Source", "features": ["three"],
                },
            },
        }
        plan = {
            "stale": False, "mode": "affected", "source": "f", "prerequisites": [],
            "integration_extras": [], "affected": [], "changed": [], "escalations": [],
            "baseline": {"sha": "a" * 40, "source": "explicit BASE"},
            "checks": [{
                "check": "test.three", "subject": "",
                "command": ["make", "test-lane", "PROJECT=tests/Three.Tests/Three.Tests.csproj"],
                "filter": None, "tools": [], "depends": [], "builds": [], "cwd": ".",
                "focus": [], "reasons": [], "native_mode": "Source", "configuration": "Debug",
            }],
        }

        def fake_exec(cmd, cwd, env, log):
            words = dict(w.split("=", 1) for w in cmd if "=" in w)
            Path(words["TEST_RESULTS"], "run.trx").write_text(trx_text, encoding="utf-8")
            log.write_text("ok\n", encoding="utf-8")
            return 0

        snap = runner.changes.Snapshot(None, fingerprint="f")
        with patch.object(runner.planner, "plan", return_value=plan), \
                patch.object(runner.planner, "load_manifest", return_value=manifest), \
                patch.object(runner, "owned", return_value=True), \
                patch.object(runner.changes, "collect", return_value=snap), \
                patch.object(native_flavor, "read_native_symbols", fake_symbol_reader), \
                patch.object(runner, "say"):
            rc_ok = runner.start(self.root, "affected", execute=fake_exec)
        self.assertEqual(0, rc_ok)
        reports_before = set((self.root / runner.REPORTS).glob("*.json"))
        self.assertEqual(1, len(reports_before))
        rec = json.loads(next(iter(reports_before)).read_text())["checks"][0]
        self.assertEqual("three", rec["expected_native_flavor"])
        self.assertEqual("three", rec["native_flavor"]["flavor"])
        self.assertEqual("three", rec["tests"]["native_flavor"])

        # Now substitute a default library into Three.Tests output -> runner MUST fail!
        (self.root / "tests/Three.Tests/bin/Debug/net11.0/libravia_native.dylib").write_text("default", encoding="utf-8")
        with patch.object(runner.planner, "plan", return_value=plan), \
                patch.object(runner.planner, "load_manifest", return_value=manifest), \
                patch.object(runner, "owned", return_value=True), \
                patch.object(runner.changes, "collect", return_value=snap), \
                patch.object(native_flavor, "read_native_symbols", fake_symbol_reader), \
                patch.object(runner, "say"):
            rc_bad = runner.start(self.root, "affected", execute=fake_exec)
        self.assertEqual(1, rc_bad)
        new_reports = set((self.root / runner.REPORTS).glob("*.json")) - reports_before
        self.assertEqual(1, len(new_reports))
        rec_bad = json.loads(next(iter(new_reports)).read_text())["checks"][0]
        self.assertEqual("failed", rec_bad["status"])
        self.assertTrue(any("Native flavor mismatch" in p or "disagrees" in p for p in rec_bad["problems"]))

    def test_h9_no_coverage_inspects_live_trx_and_forged_or_stale_coverage_json_rejected(self):
        (self.root / "App.slnx").write_text(
            '<Solution><Folder Name="/tests/"><Project Path="tests/Three.Tests/Three.Tests.csproj" /></Folder></Solution>',
            encoding="utf-8",
        )
        p = self.root / "tests/Three.Tests"
        p.mkdir(parents=True, exist_ok=True)
        (p / "Three.Tests.csproj").write_text("<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>")
        _, three_dll = self._stage_suite("Three.Tests", stamp="Source|osx-arm64|Debug|three|sw=true|abi=1", lib_marker="default")
        (p / "TestResults").mkdir(parents=True, exist_ok=True)
        (p / "TestResults/r.trx").write_text(
            make_trx([("N.T", "M", "N.T.M", "Passed", "00:00:00.01")], three_dll), encoding="utf-8"
        )
        # Write a green historical artifacts/coverage.json claiming flavor='three' with a bare/forged record.
        cov_json = self.root / "artifacts/coverage.json"
        cov_json.parent.mkdir(parents=True, exist_ok=True)
        cov_json.write_text(json.dumps({
            "configuration": "Debug", "suites": ["Three.Tests"], "run_id": "old-run",
            "native_flavors": {"Three.Tests": {"flavor": "three", "problems": []}},
        }), encoding="utf-8")

        began = time.time() - 5
        # H9a: --no-coverage MUST ignore artifacts/coverage.json and inspect live TRX outputs -> catches default dylib!
        rep_nocov = inventory.check_reports(
            self.root, "App.slnx", began=began, configuration="Debug",
            require_coverage=False, expected_flavors={"Three.Tests": "three"},
            expected_modes={"Three.Tests": "Source"}, symbol_reader=fake_symbol_reader,
        )
        self.assertFalse(rep_nocov["ok"])
        self.assertTrue(any("'default' != expected 'three'" in pr for pr in rep_nocov["problems"]))

        # H9b: forged bare {"flavor": "three"} record without library/sha256/verified_by fails verify_suite_flavors!
        forged_probs = native_flavor.verify_suite_flavors(
            {"Three.Tests": {"flavor": "three", "problems": []}},
            {"Three.Tests": "three"}, ["Three.Tests"], expected_modes={"Three.Tests": "Source"},
        )
        self.assertTrue(any("symbol verification" in pr for pr in forged_probs))
        self.assertTrue(any("sha256" in pr for pr in forged_probs))

    def test_h10_real_vstest_lowercased_storage_uses_case_preserving_codebase(self):
        bin_dir, dll = self._stage_suite("Ravia.Web.Tests", stamp="ManagedOnly|osx-arm64|Debug||sw=true|abi=1", lib_marker=None)
        lowered_storage = str(dll).lower()
        trx_path = self.root / "real-format.trx"
        trx_path.write_text(
            '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
            '<Results><UnitTestResult executionId="e1" testId="t1" testName="N.C.M" outcome="Passed" duration="00:00:00.01"/></Results>'
            f'<TestDefinitions><UnitTest id="t1" name="N.C.M" storage="{escape(lowered_storage)}">'
            f'<TestMethod className="N.C" name="M" codeBase="{escape(str(dll))}"/></UnitTest></TestDefinitions>'
            '<ResultSummary outcome="Completed"><Counters executed="1"/></ResultSummary></TestRun>',
            encoding="utf-8",
        )
        dirs = native_flavor.trx_output_dirs(trx_path, expected_assembly="Ravia.Web.Tests", repo_root=self.root)
        self.assertEqual([bin_dir], dirs)
        obs = native_flavor.inspect_trx_files([trx_path], expected_assembly="Ravia.Web.Tests",
                                              expected_mode="ManagedOnly", repo_root=self.root)
        self.assertEqual("ManagedOnly", obs["flavor"])
        self.assertEqual([], obs["problems"])

        # Mismatched codeBase vs storage assembly name fails closed.
        bad_trx = self.root / "bad-codebase.trx"
        bad_trx.write_text(trx_path.read_text().replace("Ravia.Web.Tests.dll", "Other.Tests.dll", 1), encoding="utf-8")
        with self.assertRaises(ValueError):
            native_flavor.trx_output_dirs(bad_trx, expected_assembly="Ravia.Web.Tests", repo_root=self.root)

    def test_h11_scheduled_and_workspace_cargo_checks_enforce_native_flavor(self):
        import live_helpers
        # Scheduled TRX job with mismatched flavor fails verify_scheduled_results!
        manifest = {
            "checks": {
                "test.three": {
                    "id": "test.three", "suite": True, "projects": ["tests/Three.Tests/Three.Tests.csproj"],
                    "native_mode": "Source", "features": ["three"],
                },
            }
        }
        sched_report = {
            "outcome": "passed", "problems": [],
            "jobs": {
                "test.three": {
                    "status": "passed", "cases": {"N.T.M": 1}, "command": ["make", "test-lane"],
                    "native_flavor": {"flavor": "default", "mode": "Source", "library": "x", "sha256": "a" * 64,
                                      "verified_by": "symbols", "problems": []},
                }
            },
        }
        live_helpers.verify_scheduled_results(
            sched_report,
            [{"check": "test.three", "subject": "",
              "command": ["make", "test-lane", "PROJECT=tests/Three.Tests/Three.Tests.csproj"]}],
            manifest=manifest,
        )
        self.assertEqual("failed", sched_report["outcome"])
        self.assertEqual("failed", sched_report["jobs"]["test.three"]["status"])
        self.assertTrue(any("default" in p and "three" in p for p in sched_report["jobs"]["test.three"]["problems"]))

        # H11: instrument_cargo_workspace_command preserves cleanup.py gate wrapper and adds proof flags!
        wrapped_clippy = [
            "python3", "-B", "tools/validation/cleanup.py", "gate", "--",
            "env", "CARGO_TARGET_DIR=native/target/three", "cargo", "clippy",
            "--manifest-path", "native/Cargo.toml", "--all-targets", "--", "-D", "warnings",
        ]
        inst_clippy = native_flavor.instrument_cargo_workspace_command(wrapped_clippy, "three")
        self.assertEqual(wrapped_clippy[:5], inst_clippy[:5])
        self.assertIn("--message-format=json-render-diagnostics", inst_clippy)
        self.assertLess(inst_clippy.index("--message-format=json-render-diagnostics"), inst_clippy.index("--", 6))

        wrapped_cov = [
            "python3", "-B", "tools/validation/cleanup.py", "gate", "--",
            "env", "CARGO_TARGET_DIR=native/target/three", "cargo", "llvm-cov",
            "--manifest-path", "native/Cargo.toml", "--summary-only",
        ]
        inst_cov = native_flavor.instrument_cargo_workspace_command(wrapped_cov, "three")
        self.assertEqual(wrapped_cov[:5], inst_cov[:5])
        self.assertIn("-vv", inst_cov)

        # Workspace Cargo llvm-cov / clippy checks verify resolved per-crate features & target_dir.
        bad_ws = native_flavor.verify_cargo_workspace_command(
            ["cargo", "clippy", "--manifest-path", "native/Cargo.toml", "--workspace"],
            "Checking ravia_native v0.1.0\nFinished dev\n",
            expected_flavor="three",
        )
        self.assertEqual("default", bad_ws["flavor"])
        self.assertTrue(any("Native flavor mismatch" in p for p in bad_ws["problems"]))

        ok_cov_three_log = (
            "Running `rustc --crate-name ravia_gpu src/lib.rs --test --cfg 'feature=\"three\"' "
            "--check-cfg 'cfg(feature, values(\"three\"))' -C extra-filename=-11111111 "
            "--out-dir native/target/three/llvm-cov-target/debug/deps`\n"
            "Running `rustc --crate-name ravia_three src/lib.rs --test --cfg 'feature=\"default\"' "
            "-C extra-filename=-22222222 --out-dir native/target/three/llvm-cov-target/debug/deps`\n"
            "Running `rustc --crate-name ravia_native src/lib.rs --test --cfg 'feature=\"default\"' "
            "--cfg 'feature=\"software-renderer\"' --cfg 'feature=\"three\"' "
            "--check-cfg 'cfg(feature, values(\"default\", \"software-renderer\", \"three\"))' "
            "-C extra-filename=-33333333 --out-dir native/target/three/llvm-cov-target/debug/deps`\n"
            "     Running `native/target/three/llvm-cov-target/debug/deps/ravia_gpu-11111111`\n"
            "     Running `native/target/three/llvm-cov-target/debug/deps/ravia_three-22222222`\n"
            "     Running `native/target/three/llvm-cov-target/debug/deps/ravia_native-33333333`\n"
            "test result: ok. 5 passed; 0 failed; 0 ignored\n"
        )
        ok_ws = native_flavor.verify_cargo_workspace_command(
            ["env", "CARGO_TARGET_DIR=native/target/three", "cargo", "llvm-cov",
             "--manifest-path", "native/Cargo.toml", "--features", "ravia_native/three,ravia_gpu/three", "-vv"],
            ok_cov_three_log,
            expected_flavor="three",
            expected_features=("default", "three"),
        )
        self.assertEqual("three", ok_ws["flavor"])
        self.assertEqual([], ok_ws["problems"])

        # H11 (Round 4): default --workspace clippy checking ALL THREE crates (ravia_gpu, ravia_native, ravia_three)
        # WITHOUT ravia_gpu/three and ravia_native/three MUST FAIL even when paired with Three argv!
        default_workspace_clippy_log = "\n".join([
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_gpu", "kind": ["lib"]},
                        "features": ["test-support"], "filenames": ["native/target/debug/deps/libravia_gpu-a.rmeta"]}),
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_three", "kind": ["lib"]},
                        "features": ["basisu", "default"], "filenames": ["native/target/debug/deps/libravia_three-b.rmeta"]}),
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_native", "kind": ["cdylib"]},
                        "features": ["default", "software-renderer"], "filenames": ["native/target/debug/deps/libravia_native-c.rmeta"]}),
            "Finished `dev` profile in 0.2s",
        ]) + "\n"
        def_ws_as_three = native_flavor.verify_cargo_workspace_command(
            ["env", "CARGO_TARGET_DIR=native/target/three", "cargo", "clippy",
             "--manifest-path", "native/Cargo.toml", "-p", "ravia_native", "-p", "ravia_gpu", "-p", "ravia_three",
             "--features", "ravia_native/three,ravia_gpu/three"],
            default_workspace_clippy_log,
            expected_flavor="three",
            expected_features=("default", "three"),
        )
        joined_def_clippy = "\n".join(def_ws_as_three["problems"])
        self.assertIn("ravia_native build did not resolve feature 'three'", joined_def_clippy)
        self.assertIn("ravia_gpu build did not resolve feature 'three'", joined_def_clippy)

        # H11 (Round 4): default --workspace llvm-cov running ALL THREE crates (including standalone ravia_three-<hash>
        # AND Rust 1.80+ --check-cfg mentioning "three"!) under default target dir MUST FAIL as Three evidence!
        default_workspace_cov_log = (
            "Running `rustc --crate-name ravia_gpu src/lib.rs --test "
            "--check-cfg 'cfg(feature, values(\"three\"))' -C extra-filename=-aaaa1111 "
            "--out-dir native/target/llvm-cov-target/debug/deps`\n"
            "Running `rustc --crate-name ravia_three src/lib.rs --test --cfg 'feature=\"default\"' "
            "-C extra-filename=-bbbb2222 --out-dir native/target/llvm-cov-target/debug/deps`\n"
            "Running `rustc --crate-name ravia_native src/lib.rs --test --cfg 'feature=\"default\"' "
            "--cfg 'feature=\"software-renderer\"' "
            "--check-cfg 'cfg(feature, values(\"default\", \"software-renderer\", \"three\"))' "
            "-C extra-filename=-cccc3333 --out-dir native/target/llvm-cov-target/debug/deps`\n"
            "     Running `native/target/llvm-cov-target/debug/deps/ravia_gpu-aaaa1111`\n"
            "     Running `native/target/llvm-cov-target/debug/deps/ravia_three-bbbb2222`\n"
            "     Running `native/target/llvm-cov-target/debug/deps/ravia_native-cccc3333`\n"
            "test result: ok. 50 passed; 0 failed; 0 ignored\n"
        )
        def_cov_as_three = native_flavor.verify_cargo_workspace_command(
            ["env", "CARGO_TARGET_DIR=native/target/three", "cargo", "llvm-cov",
             "--manifest-path", "native/Cargo.toml", "-p", "ravia_native", "-p", "ravia_gpu", "-p", "ravia_three",
             "--features", "ravia_native/three,ravia_gpu/three", "-vv"],
            default_workspace_cov_log,
            expected_flavor="three",
            expected_features=("default", "three"),
        )
        joined_def_cov = "\n".join(def_cov_as_three["problems"])
        self.assertIn("ravia_native build did not resolve feature 'three'", joined_def_cov)
        self.assertIn("ravia_gpu build did not resolve feature 'three'", joined_def_cov)
        self.assertIn("executed 'ravia_native' outside a three target dir", joined_def_cov)
        self.assertIn("executed 'ravia_gpu' outside a three target dir", joined_def_cov)

        # H11: generic summary-only log ("test result: ok. 1 passed" / bare TOTAL) without resolved features MUST fail!
        generic_summary = native_flavor.verify_cargo_workspace_command(
            ["env", "CARGO_TARGET_DIR=native/target/three", "cargo", "llvm-cov",
             "--manifest-path", "native/Cargo.toml", "-p", "ravia_native", "-p", "ravia_gpu", "-p", "ravia_three",
             "--features", "ravia_native/three,ravia_gpu/three"],
            "test result: ok. 1 passed; 0 failed; 0 ignored\nTOTAL 10 0 100.00%\n",
            expected_flavor="three",
            expected_features=("default", "three"),
        )
        joined_gs = "\n".join(generic_summary["problems"])
        self.assertIn("no resolved per-crate feature evidence", joined_gs)

        # H11: default ravia_native-only build log with Three argv MUST fail!
        default_only_log = native_flavor.verify_cargo_workspace_command(
            ["env", "CARGO_TARGET_DIR=native/target/three", "cargo", "clippy",
             "--manifest-path", "native/Cargo.toml", "-p", "ravia_native", "-p", "ravia_gpu", "-p", "ravia_three",
             "--features", "ravia_native/three,ravia_gpu/three"],
            "Checking ravia_native v0.1.0\nFinished dev\n",
            expected_flavor="three",
            expected_features=("default", "three"),
        )
        joined_do = "\n".join(default_only_log["problems"])
        self.assertIn("no resolved per-crate feature evidence", joined_do)

        # H11: missing ravia_native/three (only ravia_gpu/three) + bare Finished line MUST fail!
        partial_three = native_flavor.verify_cargo_workspace_command(
            ["env", "CARGO_TARGET_DIR=native/target/three", "cargo", "clippy",
             "--manifest-path", "native/Cargo.toml", "-p", "ravia_native", "-p", "ravia_gpu", "-p", "ravia_three",
             "--features", "ravia_gpu/three"],
            "Finished `dev` profile [unoptimized + debuginfo] target(s) in 0.10s\n",
            expected_flavor="three",
            expected_features=("default", "three"),
        )
        joined_pt = "\n".join(partial_three["problems"])
        self.assertIn("ravia_native/three", joined_pt)
        self.assertIn("no resolved per-crate feature evidence", joined_pt)

        # H11: Serial runner.Run.one on exit-code cargo clippy MUST fail when no-software compiles ravia_software!
        clippy_manifest = {
            "modules": [], "allowed_skips": {}, "quick_suites": {},
            "checks": {
                "rust.lint.no-software": {
                    "command": ["env", "CARGO_TARGET_DIR=native/target/no-software", "cargo", "clippy",
                                "--manifest-path", "native/Cargo.toml", "-p", "ravia_native",
                                "--no-default-features", "--all-targets", "--", "-D", "warnings"],
                    "projects": ["native/ravia_native/Cargo.toml"],
                    "suite": False, "tools": ["cargo", "clippy"], "depends": [], "cwd": ".",
                    "filtered_command": None, "native_mode": None, "features": ["no-default-features"],
                },
                "rust.lint.three": {
                    "command": ["env", "CARGO_TARGET_DIR=native/target/three", "cargo", "clippy",
                                "--manifest-path", "native/Cargo.toml", "-p", "ravia_native", "-p", "ravia_gpu",
                                "-p", "ravia_three", "--features", "ravia_native/three,ravia_gpu/three",
                                "--all-targets", "--", "-D", "warnings"],
                    "projects": ["native/ravia_native/Cargo.toml#three"],
                    "suite": False, "tools": ["cargo", "clippy"], "depends": [], "cwd": ".",
                    "filtered_command": None, "native_mode": None, "features": ["default", "three"],
                },
            },
        }
        clippy_plan = {
            "stale": False, "mode": "affected", "source": "f", "prerequisites": [],
            "integration_extras": [], "affected": [], "changed": [], "escalations": [],
            "baseline": {"sha": "a" * 40, "source": "explicit BASE"},
            "checks": [{
                "check": "rust.lint.no-software", "subject": "",
                "command": clippy_manifest["checks"]["rust.lint.no-software"]["command"],
                "filter": None, "tools": ["cargo", "clippy"], "depends": [], "builds": [], "cwd": ".",
                "focus": [], "reasons": [], "native_mode": None, "configuration": "dev",
            }],
        }
        snap = runner.changes.Snapshot(None, fingerprint="f")
        with patch.object(runner.planner, "plan", return_value=clippy_plan), \
                patch.object(runner.planner, "load_manifest", return_value=clippy_manifest), \
                patch.object(runner, "owned", return_value=True), \
                patch.object(runner.changes, "collect", return_value=snap), \
                patch.object(runner, "say"):
            rc_ns = runner.start(
                self.root, "affected",
                execute=lambda cmd, cwd, env, log: (
                    log.write_text("Compiling ravia_software v0.1.0\nFinished dev\n", encoding="utf-8"), 0
                )[1],
            )
        self.assertEqual(1, rc_ns)
        latest_rep = sorted((self.root / runner.REPORTS).glob("*.json"))[-1]
        rec_ns = json.loads(latest_rep.read_text(encoding="utf-8"))["checks"][0]
        self.assertEqual("failed", rec_ns["status"])
        self.assertTrue(any("ravia_software" in p for p in rec_ns["problems"]))

        # Valid serial clippy with real resolved compiler-artifact JSON passes AND runner injects json-render-diagnostics!
        three_plan = {
            **clippy_plan,
            "checks": [{
                "check": "rust.lint.three", "subject": "",
                "command": clippy_manifest["checks"]["rust.lint.three"]["command"],
                "filter": None, "tools": ["cargo", "clippy"], "depends": [], "builds": [], "cwd": ".",
                "focus": [], "reasons": [], "native_mode": None, "configuration": "dev",
            }],
        }
        seen_clippy_cmds = []
        valid_three_clippy_log = "\n".join([
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_gpu", "kind": ["lib"]},
                        "features": ["three"], "filenames": ["native/target/three/debug/deps/libravia_gpu-a.rmeta"]}),
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_three", "kind": ["lib"]},
                        "features": ["basisu", "default"], "filenames": ["native/target/three/debug/deps/libravia_three-b.rmeta"]}),
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_native", "kind": ["cdylib"]},
                        "features": ["default", "software-renderer", "three"],
                        "filenames": ["native/target/three/debug/deps/libravia_native-c.rmeta"]}),
            "Finished dev",
        ]) + "\n"
        with patch.object(runner.planner, "plan", return_value=three_plan), \
                patch.object(runner.planner, "load_manifest", return_value=clippy_manifest), \
                patch.object(runner, "owned", return_value=True), \
                patch.object(runner.changes, "collect", return_value=snap), \
                patch.object(runner, "say"):
            rc_th = runner.start(
                self.root, "affected",
                execute=lambda cmd, cwd, env, log: (
                    seen_clippy_cmds.append(list(cmd)),
                    log.write_text(valid_three_clippy_log, encoding="utf-8"),
                    0,
                )[2],
            )
        self.assertEqual(0, rc_th)
        self.assertIn("--message-format=json-render-diagnostics", seen_clippy_cmds[0])

    def test_h17_non_object_coverage_json_rejected_without_run_id(self):
        (self.root / "App.slnx").write_text(
            '<Solution><Project Path="tests/Three.Tests/Three.Tests.csproj" /></Solution>',
            encoding="utf-8",
        )
        p = self.root / "tests/Three.Tests"
        p.mkdir(parents=True, exist_ok=True)
        (p / "Three.Tests.csproj").write_text("<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>")
        _, dll = self._stage_suite("Three.Tests", stamp="Source|osx-arm64|Debug|three|sw=true|abi=1", lib_marker="three")
        (p / "TestResults").mkdir(parents=True, exist_ok=True)
        (p / "TestResults/r.trx").write_text(
            make_trx([("N.T", "M", "N.T.M", "Passed", "00:00:00.01")], dll), encoding="utf-8"
        )
        cov_dir = p / "TestResults/run1"
        cov_dir.mkdir(parents=True, exist_ok=True)
        (cov_dir / "coverage.cobertura.xml").write_text(make_cobertura({1: 1}, source=f"{self.root}/src/"))
        cov_json = self.root / "artifacts/coverage.json"
        cov_json.parent.mkdir(parents=True, exist_ok=True)
        began = time.time() - 5
        for raw_json in ("[]", "null", '"str"'):
            with self.subTest(raw=raw_json):
                cov_json.write_text(raw_json, encoding="utf-8")
                rep = inventory.check_reports(
                    self.root, "App.slnx", began=began, configuration="Debug", run_id=None,
                    require_coverage=True, expected_flavors={"Three.Tests": "three"},
                    expected_modes={"Three.Tests": "Source"},
                )
                self.assertFalse(rep["ok"])
                self.assertTrue(any("must be a JSON object" in pr for pr in rep["problems"]), rep["problems"])

    def test_h18_instrumented_copy_carries_stamp_and_scheduler_enforces_flavor(self):
        import types
        import jobs as model
        import live_helpers
        import live_schedule
        import reservations
        import scheduler

        bin_dir, _ = self._stage_suite("Inst.Tests", stamp="Source|osx-arm64|Debug|three|sw=true|abi=1", lib_marker="three")
        tmp_dir = self.root / "inst-tmp"
        res_dir = tmp_dir / "results"
        res_dir.mkdir(parents=True, exist_ok=True)
        captured_cmd = []

        def fake_subproc(cmd):
            captured_cmd.extend(cmd)
            return types.SimpleNamespace(returncode=0)

        args = types.SimpleNamespace(
            bin_dir=str(bin_dir), assets=None, assembly="Inst.Tests.dll",
            tmp=str(tmp_dir), results=str(res_dir), filter=None,
        )
        with patch.object(live_helpers.subprocess, "run", side_effect=fake_subproc):
            rc = live_helpers.cmd_test_instrumented(args)
        self.assertEqual(0, rc)
        priv_bin = tmp_dir / "bin" / "inst"
        priv_stamp = tmp_dir / "obj" / "inst" / "ravia-native-asset.stamp"
        self.assertTrue(priv_bin.is_dir())
        self.assertTrue(priv_stamp.is_file())
        self.assertIn(str(priv_bin / "Inst.Tests.dll"), captured_cmd)

        # Valid private copy passes inspection; swapped binary in private copy fails closed!
        obs_ok = native_flavor.inspect_output_dir(priv_bin, symbol_reader=fake_symbol_reader, expected_mode="Source")
        self.assertEqual("three", obs_ok["flavor"])
        self.assertEqual([], obs_ok["problems"])
        (priv_bin / "libravia_native.dylib").write_text("default", encoding="utf-8")
        obs_bad = native_flavor.inspect_output_dir(priv_bin, symbol_reader=fake_symbol_reader, expected_mode="Source")
        self.assertNotEqual("three", obs_bad["flavor"])
        self.assertTrue(obs_bad["problems"])

        # Scheduler.run itself enforces native_flavor on TRX jobs declaring native_mode!
        _, wrong_dll = self._stage_suite("Sched.Tests", stamp="Source|osx-arm64|Debug||sw=true|abi=1", lib_marker="default")
        trx_body = make_trx([("N.S", "M", "N.S.M", "Passed", "00:00:00.01")], wrong_dll)
        writer = self.root / "write_trx.py"
        writer.write_text(
            "import sys; from pathlib import Path\n"
            f"Path(sys.argv[1], 'r.trx').write_text({trx_body!r}, encoding='utf-8')\n",
            encoding="utf-8",
        )
        job = model.Job(
            id="test.sched", kind="test",
            command=(sys.executable, "-B", str(writer), "{job_results}"),
            inputs=("write_trx.py",),
            configuration=model.Configuration(
                project="tests/Sched.Tests/Sched.Tests.csproj", configuration="Debug",
                native_mode="Source", features=("three",), flavor="ordinary", toolchain="t",
            ),
            evidence=model.Evidence.discovered("Sched.Tests"),
            timeout=30.0, cleanup_owner="test",
        )
        reserve = reservations.Reservations(self.root / "resv", self.root)
        with patch.object(native_flavor, "read_native_symbols", fake_symbol_reader):
            sched = scheduler.Scheduler(
                self.root, [job], env={}, cleanups={"test": lambda: None}, reserve=reserve,
                limits=model.Limits(workers=1, cores=1, memory_mb=512, nested_workers=1),
                proven=(), watch=(),
            )
            rep = sched.run()
        self.assertEqual("failed", rep["outcome"])
        self.assertEqual("failed", rep["jobs"]["test.sched"]["status"])
        self.assertTrue(any("default" in p and "three" in p for p in rep["jobs"]["test.sched"]["problems"]))

        # live_schedule `run` CLI invokes verify_scheduled_results and exits 1 on mismatched flavor!
        fake_report = {
            "outcome": "passed", "wall_seconds": 0.1, "longest_chain_seconds": 0.1,
            "problems": [], "peak_rss_bytes": None,
            "jobs": {
                "test.three": {
                    "kind": "test", "status": "passed", "cases": {("Ravia.Three.Tests", "M", "M"): 1},
                    "native_flavor": {"flavor": "default", "mode": "Source", "library": "x",
                                      "sha256": "a" * 64, "verified_by": "symbols", "problems": []},
                }
            },
        }
        with patch.object(live_schedule, "require_worktree_lock"), \
                patch.object(live_schedule, "build_suite_dag", return_value=[]), \
                patch.object(live_schedule, "submit_jobs", return_value=fake_report), \
                contextlib.redirect_stdout(io.StringIO()):
            rc_cli = live_schedule.main(["run", "--root", str(ROOT), "--suites", "three"])
        self.assertEqual(1, rc_cli)

    def test_m4_three_without_software_and_missing_stamp_fail_closed(self):
        # Three library compiled with --no-default-features --features three lacks ravia_software!
        self._stage_suite("ThreeNoSw.Tests", stamp="Source|osx-arm64|Debug|three|sw=true|abi=1", lib_marker="three-no-software")
        obs = native_flavor.inspect_suite(self.root, "ThreeNoSw.Tests", symbol_reader=fake_symbol_reader, expected_mode="Source")
        self.assertEqual("unknown", obs["flavor"])
        self.assertTrue(any("no ravia_software symbols" in p for p in obs["problems"]))

        # Missing stamp yields mode='unknown' and fails expected_mode='Source'.
        self._stage_suite("MissingStamp.Tests", stamp=None, lib_marker="default")
        obs_ms = native_flavor.inspect_suite(self.root, "MissingStamp.Tests", symbol_reader=fake_symbol_reader, expected_mode="Source")
        self.assertEqual("unknown", obs_ms["mode"])
        self.assertTrue(any("Missing ravia-native-asset.stamp" in p for p in obs_ms["problems"]))

    def test_h25_and_h26_round5_exact_binary_artifact_binding_and_software_renderer_proof(self):
        three_cmd = [
            "env", "CARGO_TARGET_DIR=native/target/three", "cargo", "llvm-cov",
            "--manifest-path", "native/Cargo.toml", "-p", "ravia_native", "-p", "ravia_gpu", "-p", "ravia_three",
            "--features", "ravia_native/three,ravia_gpu/three", "-vv",
        ]
        default_cov_cmd = [
            "cargo", "llvm-cov", "--manifest-path", "native/Cargo.toml", "--workspace", "-vv",
        ]
        base_three_log = (
            "Running `rustc --crate-name ravia_gpu src/lib.rs --test --cfg 'feature=\"three\"' "
            "-C extra-filename=-11111111 --out-dir native/target/three/llvm-cov-target/debug/deps`\n"
            "Running `rustc --crate-name ravia_three src/lib.rs --test --cfg 'feature=\"default\"' "
            "-C extra-filename=-22222222 --out-dir native/target/three/llvm-cov-target/debug/deps`\n"
            "Running `rustc --crate-name ravia_native src/lib.rs --test --cfg 'feature=\"default\"' "
            "--cfg 'feature=\"software-renderer\"' --cfg 'feature=\"three\"' "
            "-C extra-filename=-33333333 --out-dir native/target/three/llvm-cov-target/debug/deps`\n"
            "     Running `native/target/three/llvm-cov-target/debug/deps/ravia_gpu-11111111`\n"
            "     Running `native/target/three/llvm-cov-target/debug/deps/ravia_three-22222222`\n"
            "     Running `native/target/three/llvm-cov-target/debug/deps/ravia_native-33333333`\n"
            "test result: ok. 5 passed; 0 failed; 0 ignored\n"
        )
        ok_three = native_flavor.verify_cargo_workspace_command(
            three_cmd, base_three_log, expected_flavor="three", expected_features=("default", "three"),
        )
        self.assertEqual([], ok_three["problems"], ok_three)

        # H25-1: Mismatched executed binary hash (deadbeef vs compiled 33333333) MUST FAIL!
        bad_hash_log = base_three_log.replace("ravia_native-33333333`", "ravia_native-deadbeef`")
        res_bad_hash = native_flavor.verify_cargo_workspace_command(
            three_cmd, bad_hash_log, expected_flavor="three", expected_features=("default", "three"),
        )
        self.assertTrue(any("deadbeef" in p and "lacks matching compiled --test" in p for p in res_bad_hash["problems"]),
                        res_bad_hash["problems"])

        # H25-2: Same mismatched-hash check in default llvm-cov MUST FAIL!
        def_bad_hash_log = (
            "Running `rustc --crate-name ravia_gpu src/lib.rs --test -C extra-filename=-aaaa1111 "
            "--out-dir native/target/llvm-cov-target/debug/deps`\n"
            "Running `rustc --crate-name ravia_native src/lib.rs --test --cfg 'feature=\"default\"' "
            "--cfg 'feature=\"software-renderer\"' -C extra-filename=-bbbb2222 "
            "--out-dir native/target/llvm-cov-target/debug/deps`\n"
            "     Running `native/target/llvm-cov-target/debug/deps/ravia_gpu-aaaa1111`\n"
            "     Running `native/target/llvm-cov-target/debug/deps/ravia_native-cafebabe`\n"
            "test result: ok. 5 passed; 0 failed; 0 ignored\n"
        )
        res_def_hash = native_flavor.verify_cargo_workspace_command(
            default_cov_cmd, def_bad_hash_log, expected_flavor="default", expected_features=("default",),
        )
        self.assertTrue(any("cafebabe" in p and "lacks matching compiled --test" in p for p in res_def_hash["problems"]),
                        res_def_hash["problems"])

        # H25-3: Missing --test compile line (only --lib compiled with three) MUST FAIL!
        lib_only_log = base_three_log.replace("ravia_native src/lib.rs --test", "ravia_native src/lib.rs --crate-type cdylib")
        res_lib_only = native_flavor.verify_cargo_workspace_command(
            three_cmd, lib_only_log, expected_flavor="three", expected_features=("default", "three"),
        )
        self.assertTrue(any("lacks matching compiled --test" in p for p in res_lib_only["problems"]),
                        res_lib_only["problems"])

        # H25-4: Mixed target directories (both /three/ AND default binary executed) MUST FAIL!
        mixed_dir_log = (
            base_three_log
            + "     Running `native/target/llvm-cov-target/debug/deps/ravia_native-33333333`\n"
        )
        res_mixed = native_flavor.verify_cargo_workspace_command(
            three_cmd, mixed_dir_log, expected_flavor="three", expected_features=("default", "three"),
        )
        self.assertTrue(any("outside a three target dir" in p for p in res_mixed["problems"]), res_mixed["problems"])

        # H25-5: Mismatched out-dir between compiled --test and executed binary path MUST FAIL!
        wrong_outdir_log = base_three_log.replace(
            "Running `native/target/three/llvm-cov-target/debug/deps/ravia_native-33333333`",
            "Running `native/target/three/other-dir/debug/deps/ravia_native-33333333`",
        )
        res_wrong_dir = native_flavor.verify_cargo_workspace_command(
            three_cmd, wrong_outdir_log, expected_flavor="three", expected_features=("default", "three"),
            cwd=self.root,
        )
        self.assertTrue(any("does not match compiled artifact" in p for p in res_wrong_dir["problems"]),
                        res_wrong_dir["problems"])

        # H25-6 (Round 6): Sibling checkout with same relative suffix MUST FAIL!
        sibling_log = base_three_log.replace(
            "Running `native/target/three/llvm-cov-target/debug/deps/ravia_native-33333333`",
            "Running `other-checkout/native/target/three/llvm-cov-target/debug/deps/ravia_native-33333333`",
        )
        res_sibling = native_flavor.verify_cargo_workspace_command(
            three_cmd, sibling_log, expected_flavor="three", expected_features=("default", "three"),
            cwd=self.root,
        )
        self.assertTrue(any("does not match compiled artifact" in p for p in res_sibling["problems"]),
                        res_sibling["problems"])

        # H25-7 (Round 6): Renamed copy (`ravia_native-33333333.old`) in same directory MUST FAIL!
        renamed_log = base_three_log.replace(
            "Running `native/target/three/llvm-cov-target/debug/deps/ravia_native-33333333`",
            "Running `native/target/three/llvm-cov-target/debug/deps/ravia_native-33333333.old`",
        )
        res_renamed = native_flavor.verify_cargo_workspace_command(
            three_cmd, renamed_log, expected_flavor="three", expected_features=("default", "three"),
            cwd=self.root,
        )
        self.assertTrue(any("does not match compiled artifact" in p for p in res_renamed["problems"]),
                        res_renamed["problems"])

        # H25-8 (Round 6): Equivalent absolute --out-dir vs relative Running path (and inverse) MUST PASS!
        abs_root = self.root.resolve().as_posix()
        abs_outdir_log = base_three_log.replace(
            "--out-dir native/target/three/llvm-cov-target/debug/deps",
            f"--out-dir {abs_root}/native/target/three/llvm-cov-target/debug/deps",
        )
        res_abs_out = native_flavor.verify_cargo_workspace_command(
            three_cmd, abs_outdir_log, expected_flavor="three", expected_features=("default", "three"),
            cwd=self.root,
        )
        self.assertEqual([], res_abs_out["problems"], res_abs_out["problems"])

        abs_run_log = base_three_log.replace(
            "Running `native/target/three/llvm-cov-target/debug/deps/ravia_native-33333333`",
            f"Running `{abs_root}/native/target/three/llvm-cov-target/debug/deps/ravia_native-33333333`",
        )
        res_abs_run = native_flavor.verify_cargo_workspace_command(
            three_cmd, abs_run_log, expected_flavor="three", expected_features=("default", "three"),
            cwd=self.root,
        )
        self.assertEqual([], res_abs_run["problems"], res_abs_run["problems"])

        # H26-1: Three clippy with ["default", "three"] (NO "software-renderer") MUST FAIL!
        three_clippy_no_sw = "\n".join([
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_gpu", "kind": ["lib"]},
                        "features": ["three"], "filenames": ["native/target/three/debug/deps/libravia_gpu-a.rmeta"]}),
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_three", "kind": ["lib"]},
                        "features": ["basisu", "default"], "filenames": ["native/target/three/debug/deps/libravia_three-b.rmeta"]}),
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_native", "kind": ["cdylib"]},
                        "features": ["default", "three"], "filenames": ["native/target/three/debug/deps/libravia_native-c.rmeta"]}),
        ]) + "\n"
        res_th_nosw = native_flavor.verify_cargo_workspace_command(
            ["env", "CARGO_TARGET_DIR=native/target/three", "cargo", "clippy",
             "--manifest-path", "native/Cargo.toml", "-p", "ravia_native", "-p", "ravia_gpu", "-p", "ravia_three",
             "--features", "ravia_native/three,ravia_gpu/three"],
            three_clippy_no_sw, expected_flavor="three", expected_features=("default", "three"),
        )
        self.assertTrue(any("software-renderer" in p for p in res_th_nosw["problems"]), res_th_nosw["problems"])

        # H26-2: Default clippy with ["default"] alone (NO "software-renderer") MUST FAIL!
        def_clippy_no_sw = "\n".join([
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_gpu", "kind": ["lib"]},
                        "features": [], "filenames": ["native/target/debug/deps/libravia_gpu-a.rmeta"]}),
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_native", "kind": ["cdylib"]},
                        "features": ["default"], "filenames": ["native/target/debug/deps/libravia_native-c.rmeta"]}),
        ]) + "\n"
        res_def_nosw = native_flavor.verify_cargo_workspace_command(
            ["cargo", "clippy", "--manifest-path", "native/Cargo.toml", "--workspace"],
            def_clippy_no_sw, expected_flavor="default", expected_features=("default",),
        )
        self.assertTrue(any("software-renderer" in p for p in res_def_nosw["problems"]), res_def_nosw["problems"])

        # H26-3: Executed ravia_native --test binary lacking software-renderer (even if --lib has it) MUST FAIL!
        test_nosw_log = (
            "Running `rustc --crate-name ravia_native src/lib.rs --crate-type cdylib --cfg 'feature=\"software-renderer\"' "
            "--cfg 'feature=\"three\"' --out-dir native/target/three/llvm-cov-target/debug/deps`\n"
            + base_three_log.replace("--cfg 'feature=\"software-renderer\"' ", "")
        )
        res_test_nosw = native_flavor.verify_cargo_workspace_command(
            three_cmd, test_nosw_log, expected_flavor="three", expected_features=("default", "three"),
        )
        self.assertTrue(any("without feature 'software-renderer'" in p for p in res_test_nosw["problems"]),
                        res_test_nosw["problems"])

        # H26-4: no-software clippy with GPU-only resolved "three" feature MUST FAIL!
        nosw_gpu_three = "\n".join([
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_gpu", "kind": ["lib"]},
                        "features": ["three"], "filenames": ["native/target/no-software/debug/deps/libravia_gpu-a.rmeta"]}),
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_native", "kind": ["cdylib"]},
                        "features": [], "filenames": ["native/target/no-software/debug/deps/libravia_native-c.rmeta"]}),
        ]) + "\n"
        res_nosw_gpu = native_flavor.verify_cargo_workspace_command(
            ["env", "CARGO_TARGET_DIR=native/target/no-software", "cargo", "clippy",
             "--manifest-path", "native/Cargo.toml", "-p", "ravia_gpu", "-p", "ravia_native", "--no-default-features"],
            nosw_gpu_three, expected_flavor="no-software", expected_features=("no-default-features",),
        )
        self.assertTrue(any("ravia_gpu no-software" in p and "three" in p for p in res_nosw_gpu["problems"]),
                        res_nosw_gpu["problems"])


if __name__ == "__main__":
    unittest.main()
