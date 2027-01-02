"""Tests for DX2 1.0 inventory, multiset case reconciliation, and B2 loss controls."""

import contextlib
import io
import json
import os
from pathlib import Path
import sys
import tempfile
import time
import unittest
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "tools/validation"))
import coverage
import graph
import inventory
import legacy_edges
import planner
import results

SOLUTION = """<Solution>
<Folder Name="/src/"><Project Path="src/Ravia/Ravia.csproj" /></Folder>
<Folder Name="/tests/">
  <Project Path="tests/One.Tests/One.Tests.csproj" />
  <Project Path="tests/Two.Tests/Two.Tests.csproj" />
</Folder>
</Solution>"""


def make_trx(rows, assembly="One.Tests", outcome="Completed"):
    """Build a TRX document where rows are (class_name, method_name, test_name, outcome, duration)."""
    ran = [r for r in rows if r[3] != "NotExecuted"]
    defs = "".join(
        f'<UnitTest id="id-{i}" name="{escape(tn)}" storage="/repo/bin/Debug/net11.0/{assembly}.dll">'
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


class MultisetAndCoverageReconciliationTests(unittest.TestCase):
    """B2 must-fail proofs for theory rows, duplicates, skips, and normalized line sets."""

    def _rec(self, project, case_id, outcome="Passed", cls="N.ProjTests", method="RoundTrip"):
        return {
            "project": project,
            "class_full": cls,
            "class_name": cls.rsplit(".", 1)[-1],
            "method_name": method,
            "case_identity": case_id,
            "outcome": outcome,
        }

    def test_two_theory_rows_sharing_one_method_are_preserved(self):
        before = [
            self._rec("Ravia.Tests", "N.ProjTests.RoundTrip(lat: 0, lon: 180)"),
            self._rec("Ravia.Tests", "N.ProjTests.RoundTrip(lat: 45, lon: -90)"),
        ]
        after = [
            self._rec("Ravia.Maps.Tests", "N.ProjTests.RoundTrip(lat: 0, lon: 180)"),
            self._rec("Ravia.Maps.Tests", "N.ProjTests.RoundTrip(lat: 45, lon: -90)"),
        ]
        mapping = {
            "Ravia.Tests::N.ProjTests.RoundTrip(lat: 0, lon: 180)":
                "Ravia.Maps.Tests::N.ProjTests.RoundTrip(lat: 0, lon: 180)",
            "Ravia.Tests::N.ProjTests.RoundTrip(lat: 45, lon: -90)":
                "Ravia.Maps.Tests::N.ProjTests.RoundTrip(lat: 45, lon: -90)",
        }
        self.assertEqual([], inventory.reconcile_case_multisets(before, after, mapping))

    def test_duplicate_replacing_missing_theory_row_with_same_total_count_fails(self):
        before = [
            self._rec("Ravia.Tests", "N.ProjTests.RoundTrip(lat: 0, lon: 180)"),
            self._rec("Ravia.Tests", "N.ProjTests.RoundTrip(lat: 45, lon: -90)"),
        ]
        # Total count is still 2, and method name is still RoundTrip, but row 2 was lost and row 1 duplicated!
        after = [
            self._rec("Ravia.Tests", "N.ProjTests.RoundTrip(lat: 0, lon: 180)"),
            self._rec("Ravia.Tests", "N.ProjTests.RoundTrip(lat: 0, lon: 180)"),
        ]
        problems = inventory.reconcile_case_multisets(before, after)
        joined = "\n".join(problems)
        self.assertIn("Missing case or theory row", joined)
        self.assertIn("lat: 45, lon: -90", joined)
        self.assertIn("Duplicate case or theory row", joined)
        self.assertIn("lat: 0, lon: 180", joined)

    def test_dropped_theory_row_and_extra_case_fail(self):
        before = [
            self._rec("Ravia.Tests", "N.ProjTests.RoundTrip(a: 1)"),
            self._rec("Ravia.Tests", "N.ProjTests.RoundTrip(a: 2)"),
        ]
        after = [
            self._rec("Ravia.Tests", "N.ProjTests.RoundTrip(a: 1)"),
            self._rec("Ravia.Tests", "N.ProjTests.OtherCase"),
        ]
        problems = inventory.reconcile_case_multisets(before, after)
        joined = "\n".join(problems)
        self.assertIn("Missing case or theory row: Ravia.Tests::N.ProjTests.RoundTrip(a: 2)", joined)
        self.assertIn("Unexpected extra case: Ravia.Tests::N.ProjTests.OtherCase", joined)

    def test_skipped_case_fails_unless_explicitly_allowed(self):
        before = [self._rec("Ravia.Tests", "N.ProjTests.A")]
        after = [self._rec("Ravia.Tests", "N.ProjTests.A", outcome="NotExecuted")]
        problems = inventory.reconcile_case_multisets(before, after)
        self.assertTrue(any("Skipped case without allowed reason (after)" in p for p in problems))
        self.assertTrue(any("Missing case or theory row" in p for p in problems))

    def test_empty_lists_malformed_empty_or_unused_mapping_and_before_skip_fail(self):
        self.assertTrue(any("Before case list is empty" in p for p in inventory.reconcile_case_multisets([], [])))
        before = [self._rec("Ravia.Tests", "N.ProjTests.A")]
        after = [self._rec("Ravia.Tests", "N.ProjTests.A")]
        # Empty target list cannot silently drop a case.
        bad_empty = inventory.reconcile_case_multisets(before, [], {"Ravia.Tests::N.ProjTests.A": []})
        self.assertTrue(any("Empty mapping target list" in p for p in bad_empty))
        # Malformed mapping key fails cleanly instead of IndexError.
        bad_fmt = inventory.reconcile_case_multisets(before, after, {"NoSeparator": "AlsoBad"})
        self.assertTrue(any("Malformed mapping" in p for p in bad_fmt))
        # Unused mapping key is flagged.
        unused = inventory.reconcile_case_multisets(before, after, {"Ravia.Tests::Typo": "Ravia.Tests::Typo"})
        self.assertTrue(any("Unused mapping key" in p for p in unused))
        # Unallowed skip in before cannot be silently deleted in after.
        before_skip = [self._rec("Ravia.Tests", "N.ProjTests.A"),
                       self._rec("Ravia.Tests", "N.ProjTests.Skipped", outcome="NotExecuted")]
        skip_probs = inventory.reconcile_case_multisets(before_skip, after)
        self.assertTrue(any("Skipped case without allowed reason (before)" in p for p in skip_probs))

    def test_one_to_many_split_mapping_passes_and_catches_missing_split_target(self):
        before = [self._rec("Ravia.Tests", "N.MapTests.Polyline_All")]
        mapping = {
            "Ravia.Tests::N.MapTests.Polyline_All": [
                "Ravia.Maps.Tests::N.MapTests.Polyline_GapsAndClosedPaths",
                "Ravia.Maps.Tests::N.MapTests.Polyline_DenseStress12000",
            ]
        }
        after_ok = [
            self._rec("Ravia.Maps.Tests", "N.MapTests.Polyline_GapsAndClosedPaths"),
            self._rec("Ravia.Maps.Tests", "N.MapTests.Polyline_DenseStress12000"),
        ]
        self.assertEqual([], inventory.reconcile_case_multisets(before, after_ok, mapping))
        after_missing = [self._rec("Ravia.Maps.Tests", "N.MapTests.Polyline_GapsAndClosedPaths")]
        problems = inventory.reconcile_case_multisets(before, after_missing, mapping)
        self.assertEqual(1, len(problems))
        self.assertIn("Polyline_DenseStress12000", problems[0])

    def test_coverage_line_set_reconciliation_detects_lost_lines_and_supports_renames(self):
        before = {"Ravia.Maps": ["src/Ravia.Maps/Old.cs:10", "src/Ravia.Maps/Old.cs:11"]}
        after_same = {"Ravia.Maps": ["src/Ravia.Maps/New.cs:10", "src/Ravia.Maps/New.cs:11", "src/Ravia.Maps/New.cs:12"]}
        diff_ok = inventory.reconcile_coverage_sets(before, after_same, {"src/Ravia.Maps/Old.cs": "src/Ravia.Maps/New.cs"})
        self.assertEqual([], diff_ok["problems"])
        self.assertEqual({"Ravia.Maps": ["src/Ravia.Maps/New.cs:12"]}, diff_ok["added"])

        after_lost = {"Ravia.Maps": ["src/Ravia.Maps/Old.cs:10", "src/Ravia.Maps/Extra.cs:1", "src/Ravia.Maps/Extra.cs:2"]}
        diff_bad = inventory.reconcile_coverage_sets(before, after_lost)
        self.assertEqual({"Ravia.Maps": ["src/Ravia.Maps/Old.cs:11"]}, diff_bad["lost"])
        self.assertEqual(1, len(diff_bad["problems"]))


class DiscoveryParserTests(unittest.TestCase):
    def test_parse_dotnet_list_tests_preserves_theory_rows_and_duplicates(self):
        sample = (
            "Test run for /repo/One.Tests.dll (.NETCoreApp,Version=v11.0)\n"
            "The following Tests are available:\n"
            "    Ravia.Maps.Tests.ProjectionTests.RoundTrip(lat: 0, lon: 180)\n"
            "    Ravia.Maps.Tests.ProjectionTests.RoundTrip(lat: 45, lon: -90)\n"
            "    Ravia.Maps.Tests.ProjectionTests.RoundTrip(lat: 45, lon: -90)\n"
            "Done.\n"
        )
        rows = inventory.parse_dotnet_list_tests(sample, "Ravia.Maps.Tests", configuration="Debug")
        self.assertEqual(3, len(rows))
        self.assertEqual("Ravia.Maps.Tests", rows[0]["namespace"])
        self.assertEqual("ProjectionTests", rows[0]["class_name"])
        self.assertEqual("RoundTrip", rows[0]["method_name"])
        self.assertEqual(2, inventory.case_multiset(rows)[("Ravia.Maps.Tests", "Ravia.Maps.Tests.ProjectionTests.RoundTrip(lat: 45, lon: -90)")])

    def test_parse_cargo_list_tests_parses_rust_test_cases(self):
        sample = (
            "overlay::tests::flip_left: test\n"
            "overlay::tests::clamp_viewport: test\n"
            "2 tests, 0 benchmarks\n"
        )
        rows = inventory.parse_cargo_list_tests(sample, "ravia_geometry", features=("default",))
        self.assertEqual(2, len(rows))
        self.assertEqual("overlay::tests", rows[0]["namespace"])
        self.assertEqual("flip_left", rows[0]["method_name"])

    def test_cs_scanner_handles_nested_helpers_comments_and_brackets_and_trx_join(self):
        src = (
            "namespace Ravia.Tests;\n"
            "public sealed class OuterTests\n"
            "{\n"
            "    private sealed class FakeHelper { }\n\n"
            "    [Theory]\n"
            "    [InlineData(0x23u, \"[1.0,2.0)\")] // trailing comment\n"
            "    [InlineData(new[] { 1, 2 })]\n"
            "    public void Works(int a) { }\n"
            "}\n"
        )
        scanned = inventory._scan_cs_test_methods(src, "OuterTests")
        self.assertEqual([("OuterTests", "Works", True, 2, False)], scanned)

        with tempfile.TemporaryDirectory(prefix="ravia-join-") as tmp:
            trx_path = Path(tmp) / "one.trx"
            trx_path.write_text(make_trx([
                ("Ravia.Tests.OuterTests", "Works", "Ravia.Tests.OuterTests.Works(a: 1)", "Passed", "00:00:00.010"),
            ], assembly="Ravia.Tests"), encoding="utf-8")
            source_index = {"csharp": [{
                "project": "Ravia.Tests", "class_name": "OuterTests", "method_name": "Works",
                "source_file": "tests/Ravia.Tests/OuterTests.cs", "owner": "C", "collections": [],
            }]}
            joined = inventory.parse_trx_inventory(trx_path, project="Ravia.Tests", source_index=source_index)
            self.assertEqual("tests/Ravia.Tests/OuterTests.cs", joined[0]["source_file"])
            self.assertEqual("C", joined[0]["owner"])


class ReportLossControlTests(unittest.TestCase):
    """End-to-end B2 checks across solution, disk, TRX, and Cobertura coverage."""

    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="ravia-inv-")
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()
        (self.root / "App.slnx").write_text(SOLUTION, encoding="utf-8")
        for suite in ("One.Tests", "Two.Tests"):
            p = self.root / "tests" / suite
            p.mkdir(parents=True)
            (p / f"{suite}.csproj").write_text("<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>")

    def _write_suite_outputs(self, suite, trx_name="run.trx", cov_run="guid-1", hits=None, rows=None, mirror=False):
        res_dir = self.root / "tests" / suite / "TestResults"
        res_dir.mkdir(parents=True, exist_ok=True)
        rows = rows if rows is not None else [
            ("N.SuiteTests", "CaseA", "N.SuiteTests.CaseA(x: 1)", "Passed", "00:00:00.010"),
            ("N.SuiteTests", "CaseA", "N.SuiteTests.CaseA(x: 2)", "Passed", "00:00:00.020"),
        ]
        trx_path = res_dir / trx_name
        trx_path.write_text(make_trx(rows, assembly=suite), encoding="utf-8")
        cov_dir = res_dir / cov_run
        cov_dir.mkdir(parents=True, exist_ok=True)
        cov_path = cov_dir / "coverage.cobertura.xml"
        cov_path.write_text(make_cobertura(hits if hits is not None else {1: 1, 2: 1}, source=f"{self.root}/src/"), encoding="utf-8")
        if mirror:
            mir_dir = res_dir / "run_host" / "In" / "host-name" / cov_run
            mir_dir.mkdir(parents=True, exist_ok=True)
            (mir_dir / "coverage.cobertura.xml").write_text(cov_path.read_text(encoding="utf-8"), encoding="utf-8")
        return trx_path, cov_path

    def _write_merged_report(self, **fields):
        path = self.root / "artifacts/coverage.json"
        path.parent.mkdir(exist_ok=True)
        path.write_text(json.dumps({"configuration": "Debug", "suites": ["One.Tests", "Two.Tests"],
                                    "covered": 2, "valid": 2, **fields}))
        return path

    def test_reports_without_start_time_or_from_another_run_or_configuration_fail(self):
        for suite in ("One.Tests", "Two.Tests"):
            self._write_suite_outputs(suite)
        began = time.time() - 5

        def problems(**options):
            return "\n".join(inventory.check_reports(self.root, "App.slnx", **{"began": began, **options})["problems"])
        self.assertEqual("", problems())
        self.assertIn("No start time", problems(began=None))
        self.assertIn("No start time", problems(began=0))
        with self.assertRaises(SystemExit), contextlib.redirect_stderr(io.StringIO()):
            inventory.main(["check-reports", "--root", str(self.root), "--solution", "App.slnx"])

        self.assertIn("Run ID r-1 cannot be confirmed", problems(run_id="r-1"))
        self._write_merged_report()
        self.assertIn("has run_id None, expected 'r-1'", problems(run_id="r-1"))
        path = self._write_merged_report(run_id="r-1")
        self.assertEqual("", problems(run_id="r-1"))
        self.assertIn("has run_id 'r-1', expected 'r-2'", problems(run_id="r-2"))
        os.utime(path, (began - 60, began - 60))
        self.assertIn("artifacts/coverage.json is older", problems(run_id="r-1"))
        self._write_merged_report(run_id="r-1", covered=1)
        self.assertIn("has covered 1, expected 2", problems(run_id="r-1"))
        self._write_merged_report(run_id="r-1", configuration="Release")
        self.assertIn("has configuration 'Release', expected 'Debug'", problems(run_id="r-1"))

        self.assertIn("One.Tests: the report is from configuration debug, expected Release", problems(configuration="Release"))
        trx, _ = self._write_suite_outputs("One.Tests")
        trx.write_text(trx.read_text().replace("/repo/bin/Debug/", "/home/bin/Debug/repo/bin/Release/"))
        self.assertIn("One.Tests: the report is from configuration release, expected Debug", problems())
        trx, _ = self._write_suite_outputs("One.Tests")
        trx.write_text(trx.read_text().replace("/bin/Debug/net11.0/", "/bin/"))
        self.assertIn("One.Tests: the report is from configuration unknown, expected Debug", problems())

    def test_complete_fresh_reports_pass_even_with_vstest_attachment_mirrors_present(self):
        began = time.time() - 5
        self._write_suite_outputs("One.Tests", mirror=True)
        self._write_suite_outputs("Two.Tests", mirror=True)
        self._write_merged_report(run_id="r-1")
        report = inventory.check_reports(self.root, "App.slnx", began=began, configuration="Debug", run_id="r-1")
        self.assertTrue(report["ok"], report["problems"])
        self.assertEqual(2, report["trx"]["One.Tests"]["unique_cases"])
        self.assertEqual(100.0, report["coverage"]["percent"])

    def test_explicit_attachment_mirror_path_is_rejected(self):
        _, cov = self._write_suite_outputs("One.Tests", mirror=True)
        self._write_suite_outputs("Two.Tests")
        mirror_path = self.root / "tests/One.Tests/TestResults/run_host/In/host-name/guid-1/coverage.cobertura.xml"
        report = inventory.check_reports(self.root, "App.slnx", extra_coverage_paths=[cov, mirror_path])
        self.assertFalse(report["ok"])
        self.assertTrue(any("Attachment mirror" in p for p in report["problems"]))

    def test_missing_suite_and_duplicate_trx_and_stale_report_all_fail(self):
        trx_one, cov_one = self._write_suite_outputs("One.Tests")
        # Duplicate TRX for One.Tests, missing Two.Tests
        (trx_one.parent / "run2.trx").write_text(trx_one.read_text(encoding="utf-8"), encoding="utf-8")
        report = inventory.check_reports(self.root, "App.slnx")
        joined = "\n".join(report["problems"])
        self.assertFalse(report["ok"])
        self.assertIn("Duplicate TRX reports for One.Tests", joined)
        self.assertIn("Missing TRX report for Two.Tests", joined)
        self.assertIn("No coverage report from Two.Tests", joined)

        # Stale report check
        (trx_one.parent / "run2.trx").unlink()
        self._write_suite_outputs("Two.Tests")
        old = time.time() - 3600
        os.utime(cov_one, (old, old))
        os.utime(trx_one, (old, old))
        stale = inventory.check_reports(self.root, "App.slnx", began=time.time() - 10)
        joined_stale = "\n".join(stale["problems"])
        self.assertFalse(stale["ok"])
        self.assertIn("older than this run", joined_stale)
        self.assertIn("Stale coverage report from One.Tests", joined_stale)

    def test_unregistered_test_project_without_tests_suffix_fails(self):
        self._write_suite_outputs("One.Tests")
        self._write_suite_outputs("Two.Tests")
        sneaky = self.root / "tests/SneakySuite"
        sneaky.mkdir()
        (sneaky / "SneakySuite.csproj").write_text("<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>")
        report = inventory.check_reports(self.root, "App.slnx")
        self.assertFalse(report["ok"])
        self.assertTrue(any("Unregistered test project on disk" in p and "SneakySuite" in p for p in report["problems"]))

    def test_opaque_external_fixture_is_ignored_as_unregistered_test_project(self):
        self._write_suite_outputs("One.Tests")
        self._write_suite_outputs("Two.Tests")
        ext = self.root / "tests/Ravia.M16.CleanFeed/StyledConsumerApp.Tests"
        ext.mkdir(parents=True)
        (ext / "StyledConsumerApp.Tests.csproj").write_text("<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>")
        report = inventory.check_reports(self.root, "App.slnx", began=time.time() - 5)
        self.assertTrue(report["ok"], report["problems"])

    def test_empty_coverage_report_fails_even_if_other_suite_has_coverage(self):
        self._write_suite_outputs("One.Tests", hits={1: 1, 2: 1})
        self._write_suite_outputs("Two.Tests", hits={})
        report = inventory.check_reports(self.root, "App.slnx")
        self.assertFalse(report["ok"])
        self.assertTrue(any("Empty coverage report" in p for p in report["problems"]))

    def test_cli_reconcile_fails_on_missing_or_duplicate_and_passes_when_exact(self):
        before = self.root / "before.json"
        after = self.root / "after.json"
        before.write_text(json.dumps({
            "cases": [{"project": "One.Tests", "class_name": "T", "method_name": "M", "case_identity": "T.M(1)", "outcome": "Passed"}],
            "covered_lines": {"Ravia": ["src/Ravia/A.cs:1"]},
        }))
        after.write_text(json.dumps({
            "cases": [{"project": "One.Tests", "class_name": "T", "method_name": "M", "case_identity": "T.M(1)", "outcome": "Passed"}],
            "covered_lines": {"Ravia": ["src/Ravia/A.cs:1"]},
        }))
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
            rc = inventory.main(["reconcile", "--before", str(before), "--after", str(after)])
        self.assertEqual(0, rc, buf.getvalue())

        after.write_text(json.dumps({
            "cases": [],
            "covered_lines": {"Ravia": []},
        }))
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
            rc = inventory.main(["reconcile", "--before", str(before), "--after", str(after)])
        self.assertEqual(1, rc)
        self.assertIn("Missing case or theory row", buf.getvalue())
        self.assertIn("lost 1 covered lines", buf.getvalue())

        # Asymmetric keys (after drops covered_lines) and empty {} must both fail.
        after.write_text(json.dumps({
            "cases": [{"project": "One.Tests", "class_name": "T", "method_name": "M", "case_identity": "T.M(1)", "outcome": "Passed"}],
        }))
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
            rc = inventory.main(["reconcile", "--before", str(before), "--after", str(after)])
        self.assertEqual(1, rc)
        self.assertIn("Asymmetric 'covered_lines' section", buf.getvalue())

        before.write_text("{}")
        after.write_text("{}")
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
            rc = inventory.main(["reconcile", "--before", str(before), "--after", str(after)])
        self.assertEqual(1, rc)
        self.assertIn("Nothing to reconcile", buf.getvalue())


class RealRepositoryInventoryTests(unittest.TestCase):
    """Verify 1.0 inventory completeness against the live repository."""

    @classmethod
    def setUpClass(cls):
        cls.snapshot = inventory.build_snapshot(ROOT)

    def test_all_manifest_modules_are_classified_with_zero_unclassified(self):
        areas = self.snapshot["areas"]
        self.assertEqual(114, areas["module_count"])
        self.assertNotIn("Unclassified", areas["areas"])
        self.assertEqual(16, areas["area_count"])

    def test_no_new_forbidden_edges_and_known_edges_are_tracked(self):
        self.assertEqual([], self.snapshot["areas"]["new_forbidden_edges"])
        self.assertEqual([], self.snapshot["dependency_problems"])
        ids = {e["id"] for e in self.snapshot["forbidden_edges"]}
        self.assertEqual(sorted(map(legacy_edges.key, legacy_edges.load(ROOT))),
                         sorted(map(legacy_edges.key, self.snapshot["forbidden_edges"])))
        self.assertFalse({"FE-02", "FE-03", "FE-04", "FE-05"} & ids,
                         "Android Core, native services, GPU/Three and software renderer must remain isolated")
        self.assertEqual(set(), {"FE-08", "FE-09", "FE-10"} & ids, "These ended when Ravia.Tests was split")

    def test_expected_and_on_disk_test_suites_match(self):
        self.assertEqual(self.snapshot["expected_test_suites"], self.snapshot["on_disk_test_suites"])
        self.assertEqual(35, len(self.snapshot["expected_test_suites"]))

    def test_standalone_fixtures_and_samples_are_inventoried(self):
        standalone_paths = {item["path"] for item in self.snapshot["hidden_builds_and_fixtures"]["standalone_fixtures"]}
        self.assertEqual({
            "tests/Ravia.M9c.ExternalFixtures",
            "tests/AndroidHostConsumers",
            "tests/Ravia.M16.CleanFeed",
            "tests/SurfaceTimeoutVerification",
            "samples/Ravia.Samples.M6b.PtEngineSmoke",
            "templates/Ravia.Templates/content",
        }, standalone_paths)
        aot_samples = [s for s in self.snapshot["samples"] if s["in_aot_desktop"]]
        self.assertEqual(15, len(aot_samples))
        self.assertGreater(self.snapshot["source_tests_summary"]["csharp_methods"], 1000)
        self.assertGreater(self.snapshot["source_tests_summary"]["rust_tests"], 100)
        self.assertGreater(len(self.snapshot["areas"]["longest_dependency_chain"]), 2)
        assets = self.snapshot["hidden_builds_and_fixtures"]["cross_crate_assets"]
        self.assertGreater(len(assets), 0)
        for item in assets:
            self.assertTrue((ROOT / item["target"]).exists(), f"Missing resolved cross-crate asset: {item}")
        # Verify W1 Step 1.1 Maps & MapLibre classes are attributed accurately (no nested helper hijack).
        by_file = {}
        for entry in self.snapshot["source_tests"]["csharp"]:
            by_file.setdefault(entry["source_file"], set()).add(entry["class_name"])
        self.assertEqual({"M5c1MapsProjectionGpxTests"}, by_file["tests/Ravia.Maps.Tests/M5c1MapsProjectionGpxTests.cs"])
        self.assertEqual({"M5c1MapsProjectionGpxTests"}, by_file["tests/Ravia.Rendering.Tests/M5c1MapsProjectionGpxTests.cs"])
        self.assertEqual({"M5c3aMapLibreTier1NativeTests"}, by_file["tests/Ravia.MapLibre.Tests/M5c3aMapLibreTier1NativeTests.cs"])
        self.assertEqual({"M5c3bMapLibreTier2NativeTests"}, by_file["tests/Ravia.MapLibre.Tests/M5c3bMapLibreTier2NativeTests.cs"])
        self.assertEqual({"M5c3cMapLibreTier3NativeTests"}, by_file["tests/Ravia.MapLibre.Tests/M5c3cMapLibreTier3NativeTests.cs"])
        # Verify PtEngineSmoke fixture files are inventoried.
        pt_smoke = next(s for s in self.snapshot["hidden_builds_and_fixtures"]["standalone_fixtures"]
                        if s["path"] == "samples/Ravia.Samples.M6b.PtEngineSmoke")
        self.assertTrue(pt_smoke["projects"], "PtEngineSmoke fixture files must not be empty")


if __name__ == "__main__":
    unittest.main()
