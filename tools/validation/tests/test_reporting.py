"""Small, offline checks for the DX1 observer and benchmark lifecycle."""

import json
from pathlib import Path
import signal
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import baseline
import processes
import reporting


class ObserverTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.temp = Path(temp.name).resolve()
        self.trace = self.temp / "trace"

    def test_command_exit_and_arguments_survive_observation(self):
        self.assertEqual(0, reporting.measure("one", [sys.executable, "-c",
            "import sys; assert sys.argv[1:] == ['one two', 'x;y']", "one two", "x;y"], self.trace))
        self.assertEqual(41, reporting.measure("two", [sys.executable, "-c",
            "raise SystemExit(41)"], self.trace))
        rows = [json.loads(line) for line in self.trace.read_text().splitlines()]
        self.assertEqual(["one", "two"], [row["stage"] for row in rows])
        self.assertEqual([0, 41], [row["exit"] for row in rows])
        self.assertTrue(all(row["seconds"] > 0 for row in rows))

    def test_missing_and_signalled_child_are_failures(self):
        self.assertEqual(127, reporting.measure("missing", [str(self.temp / "absent")], self.trace))
        self.assertEqual(128 + signal.SIGTERM, reporting.measure("kill", [
            sys.executable, "-c", "import os, signal; os.kill(os.getpid(), signal.SIGTERM)"], self.trace))

    def test_samples_label_nested_build_without_logging_arguments(self):
        rows = """
1 0 /bin/sh -c make
2 1 python3 -B tools/validation/reporting.py fmt.managed dotnet format
3 2 dotnet format
4 3 bash wrapper.sh
5 4 /tools/cargo build --target aarch64-apple-ios-sim
6 2 dotnet exec /net/testhost.dll
7 6 /bin/sh -c command
8 7 /bin/dotnet msbuild private.csproj
9 2 dotnet build direct.csproj
10 1 /bin/dotnet restore unrelated
"""
        self.assertEqual({"5": "fmt.managed / cargo build aarch64-apple-ios-sim",
                          "8": "testhost / dotnet msbuild"}, processes.classify(rows))

    def test_reads_real_trx_layout_and_sorts_durations(self):
        results = self.temp / "tests" / "Example.Tests" / "TestResults"
        results.mkdir(parents=True)
        (results / "one.trx").write_text("""
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Times start="today" finish="today"/>
  <Results>
    <UnitTestResult testName="short" duration="00:00:00.01"/>
    <UnitTestResult testName="long" duration="00:00:20.12"/>
  </Results>
  <ResultSummary><Counters executed="2" passed="2"/></ResultSummary>
</TestRun>""")
        suite, = baseline.suites(self.temp)
        self.assertEqual("Example.Tests", suite["project"])
        self.assertEqual("2", suite["counts"]["executed"])
        self.assertEqual("long", suite["slowest"][0][1])

    def test_missing_execution_or_failed_intermediate_cannot_pass(self):
        root = self.temp / "repo"
        root.mkdir()
        def fake_child(command, cwd, env, run):
            Path(env["RAVIA_TIMINGS"]).write_text('{"stage":"test","exit":0}\n')
            return 0
        with patch.object(baseline, "run_command", fake_child):
            for reports in ([], [{"counts": {"executed": "0"}}]):
                with patch.object(baseline, "suites", return_value=reports):
                    self.assertNotEqual(0, baseline.measure(root, self.temp, {}, "cold",
                                        ["make", "test-lane"], {"runs": []}))

    def test_disposable_run_never_removes_sibling_on_error(self):
        sibling = self.temp / "target"
        sibling.mkdir()
        (sibling / "keep").touch()
        def fail(gate, temp, report):
            (temp / "native/target").mkdir(parents=True)
            (temp / "native/target/file").write_text("disposable")
            (temp / "outside").symlink_to(sibling, target_is_directory=True)
            return 17
        with patch.object(sys, "argv", ["baseline", "ci", "--report", str(self.trace)]), \
             patch.object(baseline, "benchmark", fail):
            self.assertEqual(17, baseline.main())
        report = json.loads(self.trace.read_text())
        self.assertTrue(report["removed"])
        self.assertFalse(Path(report["root"]).exists())
        self.assertTrue((sibling / "keep").exists())

    def test_snapshot_includes_untracked_input_and_skips_deleted_files(self):
        source = self.temp / "src"
        source.mkdir()
        changed = source / "changed"
        changed.write_text("before")
        with patch.object(baseline, "ROOT", source), \
             patch.object(baseline, "git", return_value=b"changed\0deleted\0"):
            a = baseline.snapshot(self.temp / "a")
            changed.write_text("after")
            b = baseline.snapshot(self.temp / "b")
        self.assertNotEqual(a, b)
        self.assertEqual("before", (self.temp / "a/changed").read_text())
        self.assertFalse((self.temp / "b/deleted").exists())

    def test_language_trials_apply_the_same_edit_only_in_the_copy(self):
        root = self.temp / "repo"
        source = root / baseline.EDIT
        source.parent.mkdir(parents=True)
        source.write_text("unchanged")
        observed = []
        def trial(root, temp, env, label, command, report):
            self.assertIn("FILTER=", command)
            observed.append((label, source.read_text()))
            report["runs"].append({"scenario": label, "command_seconds": len(observed)})
            return 0
        def reset(command, cwd, env):
            self.assertEqual("unchanged", source.read_text())
            return 0
        with patch.object(baseline, "measure", trial), patch.object(baseline, "run_command", reset):
            report = {"runs": []}
            self.assertEqual(0, baseline.language_series(root, self.temp, {}, report))
        self.assertEqual(["cold", "unchanged", "edit-1", "edit-2", "edit-3"],
                         [label for label, _ in observed])
        self.assertEqual(["unchanged"] * 2, [text for _, text in observed[:2]])
        self.assertEqual(1, len(set(text for _, text in observed[2:])))
        self.assertNotEqual(observed[0][1], observed[2][1])
        self.assertEqual(4, report["warm_edit_median_seconds"])

    def test_partial_ci_inventory_cannot_satisfy_benchmark(self):
        (self.temp / "RaviaUi.slnx").write_text(
            '<Solution><Project Path="One.csproj"/><Project Path="Two.csproj"/></Solution>')
        for name in ("One", "Two"):
            (self.temp / (name + ".csproj")).write_text(
                "<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>")
        reports = [{"project": "One", "counts": {"executed": "3"}}]
        self.assertEqual(["Two"], baseline.missing_suites(self.temp, "ci", reports))
        reports.append({"project": "Two", "counts": {"executed": "1"}})
        self.assertEqual([], baseline.missing_suites(self.temp, "ci", reports))

    def test_rejects_shared_build_paths_before_running_cargo(self):
        home = self.temp / "cargo"
        home.mkdir()
        for hint in ("target-dir", "build-dir"):
            (home / "config.toml").write_text(f'[build]\n{hint} = "/other/target"\n')
            with self.assertRaisesRegex(ValueError, "Cargo output"):
                baseline.check_cargo_paths(self.temp, {"CARGO_HOME": str(home)})

    def test_observe_hidden_earlier_failure(self):
        root = self.temp / "repo"
        root.mkdir()
        def with_failure(command, cwd, env, run):
            Path(env["RAVIA_TIMINGS"]).write_text('{"stage":"restore","exit":2}\n'
                                                  '{"stage":"final","exit":0}\n')
            return 0
        with patch.object(baseline, "run_command", with_failure):
            self.assertNotEqual(0, baseline.measure(root, self.temp, {}, "docs",
                                                    ["make", "docs"], {"runs": []}))

    def test_stop_group_after_normal_and_failed_make(self):
        for code in (0, 2):
            with patch.object(baseline, "stop_group") as stop:
                actual = baseline.run_command([sys.executable, "-c", f"raise SystemExit({code})"],
                                              self.temp, {})
                self.assertEqual(code, actual)
                stop.assert_called_once()

    def test_report_survives_interrupted_run_and_cleans_scratch(self):
        with patch.object(sys, "argv", ["baseline", "ci", "--report", str(self.trace)]), \
             patch.object(baseline, "benchmark", side_effect=KeyboardInterrupt):
            self.assertEqual(130, baseline.main())
        report = json.loads(self.trace.read_text())
        self.assertTrue(report["removed"])
        self.assertFalse(Path(report["root"]).exists())

    def test_cleanup_error_preserves_gate_failure_and_rejects_success(self):
        for status in (0, 17):
            trace = self.temp / f"report-{status}"
            # Keep ownership with the real outer temporary directory.
            with patch.object(sys, "argv", ["baseline", "ci", "--report", str(trace)]), \
                 patch.object(baseline, "benchmark", return_value=status), \
                 patch.object(baseline.tempfile, "TemporaryDirectory") as owner:
                owner.return_value.name = str(self.temp)
                owner.return_value.cleanup.side_effect = OSError("blocked")
                self.assertEqual(status or 1, baseline.main())
            report = json.loads(trace.read_text())
            self.assertEqual("blocked", report["cleanup_error"])
            self.assertIn("residual_bytes", report)

    def test_command_timer_excludes_worker_cleanup(self):
        root = self.temp / "repo"
        root.mkdir()
        report = {"runs": []}
        with patch.object(baseline, "sample_disk"), \
             patch.object(baseline, "stop_group"), \
             patch.object(baseline.subprocess, "Popen") as popen, \
             patch.object(baseline.time, "monotonic", side_effect=[10, 10, 12, 19, 19]):
            popen.return_value.wait.return_value = 7
            self.assertEqual(7, baseline.measure(root, self.temp, {}, "ci", ["make", "ci"], report))
        self.assertEqual(2, report["runs"][0]["command_seconds"])
        self.assertEqual(7, report["runs"][0]["worker_cleanup_seconds"])

    def test_conditional_model_skip_is_an_incomplete_benchmark(self):
        def skipped(command, cwd, env, run):
            Path(env["RAVIA_TIMINGS"]).write_text('{"stage":"coverage.merge","exit":0}\n')
            return 0
        report = {"runs": []}
        with patch.object(baseline, "run_command", skipped):
            code = baseline.measure(self.temp, self.temp, {}, "ci", ["make", "ci"], report)
        self.assertNotEqual(0, code)
        self.assertIn("Partial CI", report["runs"][0]["report_error"])
