"""Offline checks for the runner: fake commands and reports, no builds."""

import json
import os
from pathlib import Path
import shlex
import signal
import subprocess
import sys
import tempfile
import time
import unittest
from unittest.mock import patch
from xml.sax.saxutils import escape

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes
import choice
import graph
import planner
import results
import runner
from gitfixture import Repo

ROOT = Path(__file__).resolve().parents[3]
SUITE = "tests/A.Tests/A.Tests.csproj"
LSP = "src/Ravia.LanguageServer/Program.cs"
LSP_TEST = "tests/Ravia.LanguageServer.Tests/WorkspaceAndDiscoveryTests.cs"


def trx(cases, assembly="A.Tests", outcome=None, executed=None):
    """cases: (class, method, outcome) as `dotnet test --logger trx` writes them."""
    ran = [case for case in cases if case[2] != "NotExecuted"]
    outcome = outcome or ("Failed" if any(case[2] == "Failed" for case in cases) else "Completed")
    rows = "".join(f'<UnitTestResult testId="{i}" testName="{escape(c)}.{m}" outcome="{o}"><Output><ErrorInfo>'
                   f"<Message>said {m}</Message></ErrorInfo></Output></UnitTestResult>"
                   for i, (c, m, o) in enumerate(cases))
    tests = "".join(f'<UnitTest id="{i}" storage="/x/bin/{assembly.lower()}.dll"><TestMethod className="{c}" '
                    f'name="{m}"/></UnitTest>' for i, (c, m, _) in enumerate(cases))
    return (f'<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>{rows}</Results>'
            f'<TestDefinitions>{tests}</TestDefinitions><ResultSummary outcome="{outcome}"><Counters '
            f'executed="{len(ran) if executed is None else executed}"/></ResultSummary></TestRun>')


PASSING = [("N.OneTests", "Works", "Passed")]


class Folder(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="ravia-dx-")
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()


class EvidenceTests(Folder):
    def judge(self, text=None, projects=(SUITE,), terms=None, allowed=None, began=0):
        if text is not None:
            (self.root / "one.trx").write_text(text)
        return " | ".join(results.judge(results.read_trx(self.root, began), projects, terms, allowed))

    def test_a_complete_report_passes(self):
        self.assertEqual("", self.judge(trx(PASSING), terms="FullyQualifiedName~OneTests"))

    def test_missing_old_broken_and_empty_reports_fail(self):
        self.assertIn("No test report", self.judge())
        self.assertIn("older than this run", self.judge(trx(PASSING), began=time.time() + 60))
        self.assertIn("cannot be read", self.judge("<TestRun"))
        self.assertIn("cannot be read", self.judge("<TestRun/>"))
        self.assertIn("No test was executed", self.judge(trx([])))

    def test_failures_and_unfinished_runs_fail(self):
        self.assertIn("Failed: N.OneTests.Works", self.judge(trx([("N.OneTests", "Works", "Failed")])))
        self.assertIn("Failed: N.OneTests.Works", self.judge(trx([("N.OneTests", "Works", "Timeout")])))
        self.assertIn("ended as Aborted", self.judge(trx(PASSING, outcome="Aborted")))
        self.assertIn("failed outside its test cases", self.judge(trx(PASSING, outcome="Failed")))
        self.assertIn("counts 5 executed tests but lists 1", self.judge(trx(PASSING, executed=5)))

    def test_every_filter_term_must_match_an_executed_test(self):
        both = "FullyQualifiedName~OneTests|FullyQualifiedName~GoneTests"
        self.assertEqual("Filter term FullyQualifiedName~GoneTests matched no executed test",
                         self.judge(trx(PASSING), terms=both))
        skipped = trx([*PASSING, ("N.GoneTests", "Works", "NotExecuted")])
        self.assertIn("GoneTests matched no executed", self.judge(skipped, terms=both))
        self.assertIn("cannot be checked", self.judge(trx(PASSING), terms="Category=Slow"))
        longer = trx([("N.OrthographicCameraTests", "Works", "Passed")])
        self.assertIn("CameraTests matched no executed", self.judge(longer, terms="FullyQualifiedName~CameraTests"))
        self.assertEqual("", self.judge(trx(PASSING), terms="FullyQualifiedName~OneTests.Wor"))

    def test_a_skip_needs_a_listed_reason(self):
        text = trx([*PASSING, ("N.TwoTests", "Later", "NotExecuted")])
        self.assertIn("Skipped without a listed reason: N.TwoTests.Later", self.judge(text))
        self.assertEqual("", self.judge(text, allowed={"N.TwoTests.Later": "Needs Windows"}))

    def test_a_report_of_another_assembly_does_not_count(self):
        self.assertIn("No test of A.Tests was executed", self.judge(trx(PASSING, assembly="B.Tests")))

    def test_duplicate_assembly_trx_and_theory_row_multiset(self):
        (self.root / "one.trx").write_text(trx(PASSING))
        (self.root / "two.trx").write_text(trx(PASSING))
        ev = results.read_trx(self.root, configuration="Debug", run_id="r1")
        self.assertTrue(any("Duplicate test report for a.tests" in p for p in ev.problems))
        self.assertEqual("Debug", ev.configuration)
        self.assertEqual("r1", ev.run_id)

        # Empty sibling TRX must NOT hide behind a passing TRX in the same folder.
        (self.root / "two.trx").write_text(trx([]))
        ev_empty_sib = results.read_trx(self.root)
        self.assertTrue(any("no test was executed in this report" in p for p in ev_empty_sib.problems))

        # Malformed <Counters/> without executed attribute is caught cleanly (TypeError).
        (self.root / "two.trx").unlink()
        bad_counters = (
            '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results/>'
            '<TestDefinitions/><ResultSummary outcome="Completed"><Counters/></ResultSummary></TestRun>'
        )
        (self.root / "one.trx").write_text(bad_counters)
        ev_bad = results.read_trx(self.root)
        self.assertTrue(any("cannot be read" in p for p in ev_bad.problems))

        # Outcome=Failed on second TRX without its own failed test is flagged even if first TRX had a failure.
        (self.root / "one.trx").write_text(trx([("N.OneTests", "Works", "Failed")], assembly="A.Tests"))
        (self.root / "two.trx").write_text(trx([("N.TwoTests", "Ok", "Passed")], assembly="B.Tests", outcome="Failed"))
        ev_fail = results.read_trx(self.root)
        self.assertTrue(any("two.trx: the test run failed outside its test cases" in p for p in ev_fail.problems))
        (self.root / "two.trx").unlink()

        # Two theory rows sharing one TestMethod stay distinct in ev.cases.
        theory_xml = (
            '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>'
            '<UnitTestResult executionId="e1" testId="1" testName="N.T.M(x: 1)" outcome="Passed" duration="00:00:00.010"/>'
            '<UnitTestResult executionId="e2" testId="2" testName="N.T.M(x: 2)" outcome="Passed" duration="00:00:00.020"/>'
            '</Results><TestDefinitions>'
            '<UnitTest id="1" storage="/x/a.tests.dll"><TestMethod className="N.T" name="M"/></UnitTest>'
            '<UnitTest id="2" storage="/x/a.tests.dll"><TestMethod className="N.T" name="M"/></UnitTest>'
            '</TestDefinitions><ResultSummary outcome="Completed"><Counters executed="2"/></ResultSummary></TestRun>'
        )
        (self.root / "one.trx").write_text(theory_xml)
        ev2 = results.read_trx(self.root)
        self.assertEqual([], ev2.problems)
        self.assertEqual({"N.T.M(x: 1)": 1, "N.T.M(x: 2)": 1}, ev2.cases)
        self.assertEqual({"N.T.M": 2}, ev2.methods)

        # Attachment mirror detection works for both TestResults/ and private --results-directory roots.
        self.assertTrue(results.is_attachment_mirror(Path("/tmp/check-123/user_host_2026/In/host/guid/coverage.cobertura.xml")))
        self.assertFalse(results.is_attachment_mirror(Path("/tmp/check-123/guid/coverage.cobertura.xml")))

    def test_cargo_and_node_counts(self):
        def judged(source, text):
            return " | ".join(results.judge(results.read_log(source, text)))
        good = "test a::b ... ok\ntest result: ok. 3 passed; 0 failed; 0 ignored; 0 measured\n"
        self.assertEqual("", judged("cargo", good))
        self.assertIn("a::c", judged("cargo", good + "test a::c ... ignored\n"
                                     "test result: ok. 0 passed; 0 failed; 1 ignored; 0 measured\n"))
        self.assertIn("a::c", judged("cargo", "test a::c ... FAILED\n"
                                     "test result: FAILED. 0 passed; 1 failed; 0 ignored; 0 measured\n"))
        self.assertIn("No test", judged("cargo", "Finished\n"))
        self.assertEqual("", judged("node", "\u2139 tests 54\n\u2139 fail 0\n\u2139 skipped 0\n"))
        self.assertEqual("", judged("node", "\x1b[34m\u2139 tests 54\x1b[39m\n"))
        self.assertIn("2 Node tests", judged("node", "# tests 54\n# fail 0\n# skipped 2\n"))
        self.assertIn("(fail)", judged("node", "# tests 54\n# fail 1\n"))
        self.assertIn("No test", judged("node", "nothing\n"))

    def test_each_real_command_has_the_right_evidence(self):
        kinds = {name: results.kind(runner.direct_command(item["command"]))
                 for name, item in planner.load_manifest(ROOT)["checks"].items()}
        self.assertEqual({"trx"}, {kind for name, kind in kinds.items()
                                   if name.startswith(("test.", "scan.")) and not name.startswith("test.native.")})
        self.assertEqual("cargo-package", kinds["test.native.geometry"])
        self.assertEqual({"cargo"}, {kind for name, kind in kinds.items() if name.startswith("rust.coverage")})
        self.assertEqual("node", kinds["model.test"])
        self.assertEqual("exit code", kinds["fmt.managed"])


class QuickTests(unittest.TestCase):
    """Choices for the real repository with simulated edits."""

    @classmethod
    def setUpClass(cls):
        cls.manifest = planner.load_manifest(ROOT)
        cls.graph = graph.build(graph.work_tree(ROOT), cls.manifest)

    def choose(self, *paths):
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="topic", source="test")
        snapshot = changes.Snapshot(base, fingerprint="f" * 64)
        for path in paths:
            self.assertTrue((ROOT / path).is_file(), path)
            snapshot.add(path, "unstaged: modified")
        plan = planner.compose(snapshot, self.graph, self.graph, self.manifest)
        self.assertEqual("affected", plan["mode"])
        self.choice = choice.quick(plan, self.manifest, ROOT)
        return {item["check"]: item for item in self.choice.chosen.values()}, self.choice.why

    def test_a_changed_test_file_runs_only_its_cases(self):
        items, _ = self.choose(LSP_TEST)
        self.assertEqual({"fmt.managed", "test.language-server"}, set(items))
        self.assertEqual("FullyQualifiedName~WorkspaceAndDiscoveryTests", items["test.language-server"]["filter"])
        self.assertIn("FILTER=FullyQualifiedName~WorkspaceAndDiscoveryTests",
                      items["test.language-server"]["command"])

    def test_changed_cases_also_cover_the_product_they_build(self):
        items, _ = self.choose(LSP, LSP_TEST)
        self.assertEqual("FullyQualifiedName~WorkspaceAndDiscoveryTests", items["test.language-server"]["filter"])

    def test_a_product_edit_runs_the_closest_complete_suite(self):
        for path, suite in ((LSP, "test.language-server"),
                            ("src/Ravia.Compiler/RaviaRazorGenerator.cs", "test.compiler"),
                            ("src/Ravia.Controls/Adaptive/AdaptiveDestination.cs", "test.controls"),
                            ("src/Ravia.Navigation/DeactivationGuard.cs", "test.navigation")):
            items, why = self.choose(path)
            self.assertEqual({"fmt.managed", suite}, set(items))
            self.assertIsNone(items[suite]["filter"])
            self.assertIn("the closest tests to", " ".join(why))

    def test_a_focus_group_comes_before_the_complete_suite(self):
        items, why = self.choose("src/Ravia.Maps/Components/MapMarker.cs")
        self.assertIn("FullyQualifiedName~M5c1MapsRenderingTests", items["test.rendering"]["filter"])
        self.assertIn("maps cases", " ".join(why))

    def test_maps_tiles_quick_focus_selects_portable_and_retained_native_decode(self):
        items, why = self.choose("src/Ravia.Maps/Tiles/MemoryMapTileCache.cs")
        self.assertIn("test.maps", items)
        self.assertIn("test.rendering", items)
        self.assertIn("FullyQualifiedName~M5c1MapsProjectionGpxTests.MapController_AndTileSources",
                      items["test.maps"]["filter"])
        self.assertIn("FullyQualifiedName~M5c1MapsProjectionGpxTests.TileCacheAndHttpSource",
                      items["test.maps"]["filter"])
        self.assertIn("DiskAndMemoryTileCaches_HttpRetinaTemplates_MagicGuard_AndProceduralNativeDecode",
                      items["test.rendering"]["filter"])
        self.assertIn("maps-tiles cases", " ".join(why))

    def test_a_focus_group_does_not_stand_in_for_other_files(self):
        color = "src/Ravia.Controls/Color/ColorPicker.Popover.cs"
        items, _ = self.choose(color)
        for suite in ("test.controls", "test.controls.rendering"):
            self.assertEqual("FullyQualifiedName~LaneCW3bSplitColorTests", items[suite]["filter"])
        items, _ = self.choose(color, "src/Ravia.Controls/Adaptive/AdaptiveDestination.cs")
        self.assertIsNone(items["test.controls"]["filter"])

    def test_portable_and_web_filters_keep_managed_only(self):
        for path, check in (("tests/Ravia.Portable.Tests/LaneAM16ContextAndInvalidationTests.cs", "test.portable"),
                            ("tests/Ravia.Web.Tests/LaneAM16WebGpuStylePerformanceTests.cs", "test.web")):
            items, _ = self.choose(path)
            self.assertIn("-p:RaviaNativeMode=ManagedOnly", items[check]["command"])
            self.assertIn(items[check]["filter"], items[check]["command"])

    def test_an_unrelated_test_edit_does_not_stand_in_for_a_product(self):
        case = "tests/Ravia.A2Ui.Tests/A2Ui/A2UiBasicCatalogRenderTests.cs"
        items, _ = self.choose(case, "src/Ravia.Compiler/RaviaRazorGenerator.cs")
        self.assertIsNone(items["test.compiler"]["filter"])
        items, _ = self.choose(case, "src/Ravia.Maps/Components/MapMarker.cs")
        self.assertIn("A2UiBasicCatalogRenderTests", items["test.a2ui"]["filter"])
        self.assertIn("M5c1MapsRenderingTests", items["test.rendering"]["filter"])
        items, _ = self.choose("src/Ravia.Controls/Color/ColorPicker.Popover.cs", "src/Ravia.Fx/Components/FxFill.cs",
                               "tests/Ravia.Rendering.Tests/M5c1MapsRenderingTests.cs")
        self.assertIn("src/Ravia.Fx/Ravia.Fx.csproj only through", " ".join(self.choice.why))

    def test_the_general_suite_comes_last(self):
        items, _ = self.choose("src/Ravia.Controls/Adaptive/AdaptiveDestination.cs")
        self.assertFalse({"test.ravia", "test.rendering", "test.tools"} & set(items))

    def test_the_suite_that_builds_apps_comes_after_the_general_one(self):
        items, _ = self.choose("src/Ravia.Fx/Lighting/LightSceneCollector.cs")
        self.assertIn("test.rendering", items)
        self.assertNotIn("test.integration", items)

    def test_sample_suites_do_not_displace_library_suites_for_src_products(self):
        items, _ = self.choose("src/Ravia.WebGpu/BrowserWebGpuBackend.cs")
        self.assertIn("test.web", items)
        self.assertNotIn("test.samples.m16.web", items)
        items, _ = self.choose("src/Ravia.Lottie/LottieEvaluator.cs")
        self.assertIn("test.rendering", items)
        self.assertNotIn("test.samples.m2a2", items)
        items, _ = self.choose("samples/Ravia.Samples.M14/Program.cs")
        self.assertIn("test.samples.m14", items)
        self.assertFalse({"test.ravia", "test.rendering", "test.tools"} & set(items))

    def test_files_outside_every_project_are_tested_or_named(self):
        items, _ = self.choose("tools/ravia-model/budget.mjs")
        self.assertIn("model.test", items)
        items, _ = self.choose("templates/Ravia.Templates/content/ravia-app/RaviaStarterApp.Tests/AppWidgetTests.cs")
        self.assertIn("test.tools", items)
        for path in ("tools/vscode-extension/package.json", "tests/SurfaceTimeoutVerification/prepare_observer.py"):
            self.choose(path)
            self.assertEqual([path], self.choice.unchecked)
        self.choose("doc/README.md")
        self.assertEqual([], self.choice.unchecked)

    def test_a_compiled_neighbour_does_not_cover_an_uncompiled_file(self):
        lone = "samples/Ravia.Samples.M6b.PtEngineSmoke/Program.cs"
        self.choose(lone, "src/Ravia.Rust/RustCallbackRegistry.cs")
        self.assertEqual([lone], self.choice.unchecked)
        self.assertEqual([lone], choice.uncompiled(self.choice.plan, self.manifest, ROOT))
        self.choose("tools/ravia-model/budget.mjs", "tools/ravia-model/package.json")
        self.assertEqual([], self.choice.unchecked)

    def test_scripts_and_project_files_count_as_code(self):
        for path in ("tools/gen_fallback_font.py", "tests/SurfaceTimeoutVerification/Shared/Observer.cs",
                     "samples/Ravia.Samples.M6b.PtEngineSmoke/Ravia.Samples.M6b.PtEngineSmoke.csproj.in"):
            self.choose(path)
            self.assertEqual([path], choice.uncompiled(self.choice.plan, self.manifest, ROOT))
        for path in ("doc/README.md", "tools/pack-nuget.sh", "AGENTS.md", "LICENSE"):
            self.choose(path)
            self.assertEqual([], choice.uncompiled(self.choice.plan, self.manifest, ROOT))

    def test_manual_device_checks_are_compiled_when_they_change(self):
        """Compiled only. Edits of the libraries below them do not start these six builds."""
        folder = "tests/SurfaceTimeoutVerification/"
        modes = [f"compile.timeout-{head}-{mode}" for head in ("android", "ios", "mac") for mode in ("Embedded", "Window")]
        shared = {path.relative_to(ROOT).as_posix() for path in (ROOT / folder / "Shared").glob("*.cs")}
        for path in sorted(shared - {folder + "Shared/Observer.cs"} | {folder + "Fixture.props"}):
            self.choose(path)
            self.assertEqual(modes, sorted(item["check"] for item in self.choice.plan["checks"]
                                           if item["check"].startswith("compile.timeout-")), path)
            self.assertEqual([], choice.uncompiled(self.choice.plan, self.manifest, ROOT), path)
        items, _ = self.choose(folder + "Mac/Program.cs")
        self.assertEqual(modes[4:], sorted(item["check"] for item in self.choice.plan["checks"]
                                           if item["check"].startswith("compile.timeout-")))
        self.assertTrue(set(modes[4:]) & set(items))
        self.choose("src/Ravia.Host/FrameLoopController.cs")
        self.assertFalse([item for item in self.choice.plan["checks"] if item["check"].startswith("compile.")])

    def test_every_tracked_file_leads_to_a_check_or_is_named(self):
        """One file for each folder and extension. Silence is the failure this guards against."""
        seen = {}
        for path in subprocess.check_output(["git", "ls-files"], cwd=ROOT, text=True).splitlines():
            seen.setdefault((path.rsplit("/", 1)[0], path.rsplit(".", 1)[-1]), path)
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="topic", source="test")
        silent = []
        for path in list(seen.values())[::12]:
            snapshot = changes.Snapshot(base, fingerprint="f" * 64)
            snapshot.add(path, "unstaged: modified")
            plan = planner.compose(snapshot, self.graph, self.graph, self.manifest)
            if plan["mode"] != "affected" or all(choice.formats(item) for item in plan["checks"]):
                continue
            picked = choice.quick(plan, self.manifest, ROOT)
            if not picked.unchecked and all(choice.formats(item) for item in picked.chosen.values()):
                silent.append(path)
        self.assertEqual([], silent)

    def test_rust_edit_runs_the_crate_tests(self):
        items, _ = self.choose("native/ravia_native/src/lib.rs")
        self.assertIn("rust.coverage.default", items)
        self.assertFalse({"test.ravia", "test.rendering", "test.tools"} & set(items))

    def test_every_test_file_names_its_classes(self):
        files = subprocess.check_output(
            ["git", "ls-files", "--cached", "--others", "--exclude-standard", "tests/*.cs"],
            cwd=ROOT, text=True).split()
        odd = [path for path in files if (ROOT / path).is_file()
               and (text := (ROOT / path).read_text(encoding="utf-8", errors="replace"))
               and "\n    [Fact]" in text and choice.test_classes(text) is None]
        self.assertEqual([], odd)

    def test_class_names_ignore_helpers_and_abstract_bases(self):
        text = "public class A\n{\n    class UnixFactAttribute : FactAttribute { }\n\n    [UnixFact]\n    void M() { }\n}\n"
        self.assertEqual(["A"], choice.test_classes(text))
        self.assertIsNone(choice.test_classes(text.replace("public class", "public abstract class")))
        self.assertIsNone(choice.test_classes("static class Helper\n{\n}\n"))

    def test_tools_of_every_task_check_can_be_looked_for(self):
        named = {check for module in self.manifest["modules"] for check in module["checks"]}
        known = {*runner.PROGRAMS, "dotnet", "java", "uniffi-bindgen-cs", "docfx", *runner.WORKLOADS, "Chromium"}
        for name, item in self.manifest["checks"].items():
            if name in named or item["stage"] in ("task", "prerequisite"):
                self.assertEqual(set(), {tool for tool in item["tools"] if "/" not in tool} - known, name)


class RunTests(Folder):
    """The whole runner with a stand-in for each command."""

    def setUp(self):
        super().setUp()
        self.calls, self.fingerprint, self.codes, self.reports = [], "f", {}, {}
        self.output = {}
        self.manifest = {"modules": [], "allowed_skips": {}, "quick_suites": {}, "checks": {}}
        self.plan = {"stale": False, "mode": "affected", "source": "f", "checks": [], "prerequisites": [],
                     "integration_extras": [{"check": "web.parity", "subject": "", "command": ["make", "x"]}],
                     "affected": [], "changed": [], "escalations": [],
                     "baseline": {"sha": "a" * 40, "source": "explicit BASE"}}
        for target, name, value in (
                (planner, "plan", lambda *_: self.plan), (planner, "load_manifest", lambda *_: self.manifest),
                (runner, "owned", lambda *_: True), (runner, "has_tool", lambda name, _: name != "absent")):
            patcher = patch.object(target, name, value)
            patcher.start()
            self.addCleanup(patcher.stop)
        patcher = patch.object(changes, "collect", lambda *_: changes.Snapshot(None, fingerprint=self.fingerprint))
        patcher.start()
        self.addCleanup(patcher.stop)

    def add(self, name, command, needs=(), projects=(), prerequisite=False, tools=(), **extra):
        self.manifest["checks"][name] = {"command": command, "projects": list(projects), "suite": bool(projects),
                                         "tools": list(tools), "depends": [], "cwd": ".", "filtered_command": None,
                                         **extra}
        if prerequisite:
            self.plan["prerequisites"].append({"check": name, "command": command, "needed_by": list(needs)})
        else:
            self.plan["checks"].append({"check": name, "subject": "", "command": command, "filter": None,
                                        "tools": list(tools), "depends": list(needs), "builds": [], "cwd": ".",
                                        "focus": [], "reasons": [], "native_mode": None, "configuration": None,
                                        **extra})

    def add_suite(self, report=trx(PASSING), name="test.a", **extra):
        self.reports[name] = report
        self.add(name, ["make", "test-lane", f"PROJECT={SUITE}", f"NAME={name}"], projects=[SUITE], **extra)

    def execute(self, command, cwd, env, log):
        self.calls.append(command)
        self.env = env
        words = dict(word.split("=", 1) for word in command if "=" in word)
        if "--results-directory" in command:
            words.update(TEST_RESULTS=command[-1], NAME="direct")
        name = words.get("NAME", command[0])
        if (text := self.reports.get(name)) and "TEST_RESULTS" in words:
            Path(words["TEST_RESULTS"], "one.trx").write_text(text)
        log.write_text(self.output.get(name, ""))
        code = self.codes.get(name, 0)
        return code() if callable(code) else code

    def run_mode(self, mode="affected"):
        with patch.object(runner, "say") as say:
            code = runner.start(self.root, mode, execute=self.execute)
        self.text = "\n".join(str(call.args[0]) if call.args else "" for call in say.call_args_list)
        reports = list((self.root / runner.REPORTS).glob("*.json"))
        self.report = json.loads(reports[0].read_text())
        self.assertEqual((1, code), (len(reports), self.report["exit"]))
        return code

    def test_a_pass_still_names_what_is_owed(self):
        self.add_suite()
        self.assertEqual(0, self.run_mode())
        self.assertEqual("passed", self.report["result"])
        self.assertEqual(1, self.report["checks"][0]["tests"]["executed"])
        last = self.text.splitlines()[-1]
        self.assertIn("Advisory", last)
        self.assertIn("web.parity", last)

    def test_success_without_a_report_or_with_a_bad_one_fails(self):
        for report in (None, trx([]), trx([("N.T", "M", "NotExecuted")])):
            with self.subTest(report=report):
                self.setUp()
                self.add_suite(report)
                self.assertEqual(1, self.run_mode())

    def test_an_exit_code_fails_even_with_a_good_report(self):
        self.add_suite()
        self.codes["test.a"] = 9
        self.assertEqual(1, self.run_mode())
        self.assertEqual(9, self.report["checks"][0]["exit"])

    def test_formatting_comes_first_and_later_checks_run_after_a_failure(self):
        self.add_suite()
        self.add("build.strict", ["build"])
        self.add("fmt.managed", ["format"])
        self.codes["format"] = 2
        self.assertEqual(1, self.run_mode())
        self.assertEqual(["format", "build", "make"], [call[0] for call in self.calls])

    def test_a_failed_prerequisite_blocks_only_what_needs_it(self):
        self.add("prep.a", ["prepare"], needs=["test.a"], prerequisite=True)
        self.add_suite()
        self.add_suite(name="test.b")
        self.codes["prepare"] = 1
        self.assertEqual(1, self.run_mode())
        self.assertEqual({"prep.a": "failed", "test.a": "blocked", "test.b": "passed"},
                         {item["check"]: item["status"] for item in self.report["checks"]})
        self.assertEqual(1, sum(call == ["prepare"] for call in self.calls))

    def test_a_dependency_outside_the_plan_blocks(self):
        self.add("native.modes", ["modes"], needs=["package.pack"])
        self.assertEqual(1, self.run_mode())
        self.assertEqual([], self.calls)

    def test_an_edit_during_the_run_is_stale_and_stops_it(self):
        self.add("fmt.managed", ["format"])
        self.add_suite()
        def edit():
            self.fingerprint = "changed"
            return 0
        self.codes["format"] = edit
        self.assertEqual(3, self.run_mode())
        self.assertEqual("stale", self.report["result"])
        self.assertEqual([["format"]], self.calls)
        self.assertIn("Not run: test.a", self.text)

    def test_an_edit_during_the_last_check_is_stale(self):
        self.add_suite()
        def edit():
            self.fingerprint = "changed"
            return 0
        self.codes["test.a"] = edit
        self.assertEqual(3, self.run_mode())

    def test_full_validation_stops_before_any_command(self):
        for mode in runner.MODES:
            with self.subTest(mode=mode):
                self.setUp()
                self.add("ci.full", ["make", "ci"])
                self.plan.update(mode="full", escalations=[{"reason": "Makefile changed"}])
                self.assertEqual(4, self.run_mode(mode))
                self.assertEqual([], self.calls)
                for part in ("Makefile changed", "make ci", "make x"):
                    self.assertIn(part, self.text)

    def test_no_change_says_that_nothing_was_verified(self):
        self.plan["mode"] = "none"
        self.assertEqual(0, self.run_mode())
        self.assertEqual("nothing verified", self.report["result"])
        self.assertIn("Nothing was verified", self.text)

    def test_only_extras_say_that_nothing_was_verified(self):
        self.assertEqual(0, self.run_mode())
        self.assertEqual("nothing verified", self.report["result"])

    def test_a_missing_or_unknown_tool_fails_before_building(self):
        self.add("fmt.managed", ["format"])
        self.add_suite(tools=["absent"])
        self.assertEqual(1, self.run_mode())
        self.assertEqual([], self.calls)
        self.assertIn("absent is missing, needed by test.a", self.text)

    def test_a_stale_plan_runs_nothing(self):
        self.add_suite()
        self.plan["stale"] = True
        self.assertEqual(3, self.run_mode())
        self.assertEqual([], self.calls)

    def test_it_refuses_to_build_outside_a_cleanup_run(self):
        self.add_suite()
        with patch.object(runner, "owned", lambda *_: False):
            self.assertEqual(1, self.run_mode())
        self.assertEqual([], self.calls)
        self.assertIn("make affected", self.text)

    def test_an_interrupted_run_still_reports(self):
        self.add_suite()
        def stop():
            raise runner.Interrupted(signal.SIGTERM)
        self.codes["test.a"] = stop
        self.assertEqual(128 + signal.SIGTERM, self.run_mode())
        self.assertEqual("interrupted", self.report["result"])
        self.assertEqual(["Interrupted"], self.report["checks"][0]["problems"])
        self.assertIn("seconds", self.report["checks"][0])

    def test_the_cleanup_prefix_is_removed(self):
        self.add("fmt.managed", [*planner.RUNNER, "gate", "--", "dotnet", "format"])
        self.assertEqual(0, self.run_mode())
        self.assertEqual([["dotnet", "format"]], self.calls)

    def test_inherited_settings_do_not_reach_a_check(self):
        noise = {"FILTER": "x", "MAKEFLAGS": "e", "RaviaNativeMode": "ManagedOnly", "Configuration": "Release",
                 "VSTestTestCaseFilter": "x", "SCENARIO": "x", "SUITE": "x", "RunAnalyzers": "false", "NoWarn": "x",
                 "RAVIA_WEB_E2E_ALLOW_HTML_ONLY": "1", "RAVIA_TIMINGS": "x", "RUSTFLAGS": "x",
                 "CRATE": "other", "FEATURES": "none", "TARGET": "bogus", "CARGO_TARGET_DIR": "/tmp/bad",
                 "RAVIA_FLAVOR": "three", "RAVIA_DEV_CACHE": "1", "RAVIA_DEV_CACHE_GRANT": "0123abcd:quick"}
        kept = {"RAVIA_RUN_ID": "0123abcd", "PATH": "/bin", "TMPDIR": "/tmp", "LC_ALL": "C"}
        self.add_suite()
        with patch.dict(os.environ, {**noise, **kept}, clear=True):
            self.assertEqual(0, self.run_mode())
        self.assertEqual({**kept, "RAVIA_DEV_CACHE_BYPASS": "1"}, self.env)

    def test_quick_deferred_dev_cache_routing(self):
        import cleanup
        import developer_cache

        def make_grant_env():
            staged_file = self.root / "quick-staged.json"
            scratch_native = self.root / "scratch-native"
            return staged_file, {
                "RAVIA_RUN_ID": "0123abcd",
                "RAVIA_DEV_CACHE_GRANT": "0123abcd:quick",
                "RAVIA_DEV_CACHE_SCRATCH": str(scratch_native),
                "RAVIA_DEV_CACHE_STAGED_FILE": str(staged_file),
                "RAVIA_DEV_CACHE_MAX_BYTES": str(1024 * 1024),
                "RAVIA_DEV_CACHE_RID": "osx-arm64",
            }

        def add_changed_suite_file():
            path = "tests/A.Tests/OneTests.cs"
            (self.root / "tests/A.Tests").mkdir(parents=True, exist_ok=True)
            (self.root / path).write_text("class OneTests\n{\n    [Fact]\n    void Works() { }\n}\n")
            self.plan["changed"] = [{"path": path, "module": None}]

        # 1. ManagedOnly quick run performs ZERO calls to developer_cache.
        staged_file, grant_env = make_grant_env()
        add_changed_suite_file()
        self.add_suite(name="test.managed", native_mode="ManagedOnly", configuration="Debug")
        with patch.dict(os.environ, grant_env), \
                patch.object(cleanup.Workspace, "inside", return_value=True), \
                patch.object(runner.native_flavor, "expected_flavor_for_check", return_value=None), \
                patch.object(developer_cache, "recover", side_effect=AssertionError("must not recover on ManagedOnly")), \
                patch.object(developer_cache, "prepare_engine", side_effect=AssertionError("must not prepare on ManagedOnly")):
            self.assertEqual(0, self.run_mode("quick"))
        self.assertEqual(1, len(self.calls))
        self.assertFalse(staged_file.exists())

        # 2. Eligible Source Debug quick run prepares engine and stages on pass.
        self.setUp()
        staged_file, grant_env = make_grant_env()
        add_changed_suite_file()
        self.add_suite(name="test.src", native_mode="Source", configuration="Debug")
        calls = []
        with patch.dict(os.environ, grant_env), \
                patch.object(cleanup.Workspace, "inside", return_value=True), \
                patch.object(runner.native_flavor, "expected_flavor_for_check", return_value=None), \
                patch.object(developer_cache, "recover", side_effect=lambda *_: calls.append("recover") or []), \
                patch.object(developer_cache, "prepare_engine", side_effect=lambda *a, **kw: calls.append("prepare_engine") or {"hit": False, "bypass": False, "rid": "osx-arm64", "profile": "debug"}), \
                patch.object(developer_cache, "stage_engine", side_effect=lambda *a, **kw: calls.append("stage_engine") or {"run_id": a[1], "kind": "engine", "key": "k1"}):
            self.assertEqual(0, self.run_mode("quick"))
        self.assertEqual(1, len(self.calls))
        self.assertEqual(["recover", "prepare_engine", "stage_engine"], calls)
        data = json.loads(staged_file.read_text(encoding="utf-8"))
        self.assertTrue(data["used"])
        self.assertEqual("k1", data["staged"][0]["key"])

        # 3. Eligible test-native-layer quick run prepares crate and stages on pass.
        self.setUp()
        staged_file, grant_env = make_grant_env()
        self.plan["changed"] = [{"path": "native/ravia_three/src/scene.rs", "module": "native-three"}]
        self.plan["affected"] = [{"node": "native/ravia_three/Cargo.toml", "path": [{}]}]
        self.output["make"] = (
            "[native-layer] crate=ravia_three features=default target=lib\n"
            "[native-layer-discovered] tests_scene::sort_matches_r186\n"
            "     Running unittests src/lib.rs (target/debug/deps/ravia_three-0123456789abcdef)\n\n"
            "running 1 test\n"
            "test tests_scene::sort_matches_r186 ... ok\n\n"
            "test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s\n"
        )
        self.add("test.native.three", ["make", "test-native-layer", "CRATE=ravia_three"],
                 projects=["native/ravia_three/Cargo.toml"], builds=["native/ravia_three/Cargo.toml"],
                 features=["default"], reasons=["native/ravia_three/src/scene.rs belongs to native-three"])
        crate_calls = []
        with patch.dict(os.environ, grant_env), \
                patch.object(cleanup.Workspace, "inside", return_value=True), \
                patch.object(developer_cache, "recover", side_effect=lambda *_: crate_calls.append("recover") or []), \
                patch.object(developer_cache, "prepare_crate", side_effect=lambda *a, **kw: crate_calls.append(("prepare_crate", kw["crate"])) or {"hit": False, "bypass": False, "crate": kw["crate"], "profile": "debug"}), \
                patch.object(developer_cache, "stage_crate", side_effect=lambda *a, **kw: crate_calls.append(("stage_crate", a[2]["crate"])) or {"run_id": a[1], "kind": "crate", "key": "c1"}):
            self.assertEqual(0, self.run_mode("quick"))
        self.assertEqual(1, len(self.calls))
        self.assertEqual(["recover", ("prepare_crate", "ravia_three"), ("stage_crate", "ravia_three")], crate_calls)
        data = json.loads(staged_file.read_text(encoding="utf-8"))
        self.assertTrue(data["used"])
        self.assertEqual("c1", data["staged"][0]["key"])

        # 4. Affected mode NEVER uses quick grant even if set in environment.
        self.setUp()
        staged_file, grant_env = make_grant_env()
        self.add_suite(name="test.src", native_mode="Source", configuration="Debug")
        with patch.dict(os.environ, grant_env), \
                patch.object(cleanup.Workspace, "inside", return_value=True), \
                patch.object(runner.native_flavor, "expected_flavor_for_check", return_value=None), \
                patch.object(developer_cache, "recover", side_effect=AssertionError("affected must bypass")), \
                patch.object(developer_cache, "prepare_engine", side_effect=AssertionError("affected must bypass")):
            self.assertEqual(0, self.run_mode("affected"))
        self.assertEqual(1, len(self.calls))
        self.assertFalse(staged_file.exists())

    def test_quick_multi_check_clears_scratch_across_distinct_cache_scopes(self):
        import cleanup
        import developer_cache

        def make_grant_env():
            staged_file = self.root / "quick-staged.json"
            scratch_native = self.root / "scratch-native"
            scratch_native.mkdir(parents=True, exist_ok=True)
            return staged_file, scratch_native, {
                "RAVIA_RUN_ID": "0123abcd",
                "RAVIA_DEV_CACHE_GRANT": "0123abcd:quick",
                "RAVIA_DEV_CACHE_SCRATCH": str(scratch_native),
                "RAVIA_DEV_CACHE_STAGED_FILE": str(staged_file),
                "RAVIA_DEV_CACHE_MAX_BYTES": str(1024 * 1024),
                "RAVIA_DEV_CACHE_RID": "osx-arm64",
            }

        def cargo_log(crate):
            return (
                f"[native-layer] crate={crate} features=default target=lib\n"
                "[native-layer-discovered] tests::smoke\n"
                f"     Running unittests src/lib.rs (target/debug/deps/{crate}-0123456789abcdef)\n\n"
                "running 1 test\n"
                "test tests::smoke ... ok\n\n"
                "test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s\n"
            )

        # Case A: crate A then crate B in one quick run clears scratch_native between them.
        staged_file, scratch_native, grant_env = make_grant_env()
        self.plan["changed"] = [
            {"path": "native/ravia_gpu/src/lib.rs", "module": "native-gpu"},
            {"path": "native/ravia_three/src/scene.rs", "module": "native-three"},
        ]
        self.plan["affected"] = [
            {"node": "native/ravia_gpu/Cargo.toml", "path": [{}]},
            {"node": "native/ravia_three/Cargo.toml", "path": [{}]},
        ]
        self.add("test.native.gpu", ["make", "test-native-layer", "CRATE=ravia_gpu", "NAME=gpu"],
                 projects=["native/ravia_gpu/Cargo.toml"], builds=["native/ravia_gpu/Cargo.toml"],
                 features=["default"], reasons=["native/ravia_gpu/src/lib.rs belongs to native-gpu"])
        self.add("test.native.three", ["make", "test-native-layer", "CRATE=ravia_three", "NAME=three"],
                 projects=["native/ravia_three/Cargo.toml"], builds=["native/ravia_three/Cargo.toml"],
                 features=["default"], reasons=["native/ravia_three/src/scene.rs belongs to native-three"])
        self.output["gpu"] = cargo_log("ravia_gpu")
        self.output["three"] = cargo_log("ravia_three")
        observed_before_prepare = []

        def fake_prepare_crate(root, run_id, scratch, *, crate, **kw):
            observed_before_prepare.append((crate, sorted(p.name for p in Path(scratch).iterdir())))
            (Path(scratch) / f"artifact-{crate}.bin").write_text(crate)
            return {"hit": False, "bypass": False, "crate": crate, "profile": "debug"}

        with patch.dict(os.environ, grant_env), \
                patch.object(cleanup.Workspace, "inside", return_value=True), \
                patch.object(developer_cache, "recover", return_value=[]), \
                patch.object(developer_cache, "prepare_crate", side_effect=fake_prepare_crate), \
                patch.object(developer_cache, "stage_crate",
                             side_effect=lambda root, sid, prep, *a, **kw: {"run_id": sid, "kind": "crate", "key": prep["crate"]}):
            self.assertEqual(0, self.run_mode("quick"))
        self.assertEqual(2, len(observed_before_prepare))
        # Second crate MUST see an empty scratch_native directory (zero leftover files from first crate!).
        self.assertEqual([], observed_before_prepare[1][1])
        self.assertTrue(scratch_native.is_dir())

        # Case B: engine check then crate check clears engine outputs before crate prepare_crate.
        self.setUp()
        staged_file, scratch_native, grant_env = make_grant_env()
        path = "tests/A.Tests/OneTests.cs"
        (self.root / "tests/A.Tests").mkdir(parents=True, exist_ok=True)
        (self.root / path).write_text("class OneTests\n{\n    [Fact]\n    void Works() { }\n}\n")
        self.plan["changed"] = [
            {"path": path, "module": None},
            {"path": "native/ravia_software/src/lib.rs", "module": "native-software"},
        ]
        self.plan["affected"] = [{"node": "native/ravia_software/Cargo.toml", "path": [{}]}]
        self.add_suite(name="test.src", native_mode="Source", configuration="Debug")
        self.add("test.native.software", ["make", "test-native-layer", "CRATE=ravia_software", "NAME=sw"],
                 projects=["native/ravia_software/Cargo.toml"], builds=["native/ravia_software/Cargo.toml"],
                 features=["default"], reasons=["native/ravia_software/src/lib.rs belongs to native-software"])
        self.output["sw"] = cargo_log("ravia_software")
        seen = []

        def fake_prepare_engine(root, run_id, scratch, **kw):
            seen.append(("engine", sorted(p.name for p in Path(scratch).iterdir())))
            (Path(scratch) / "engine-marker.bin").write_text("eng")
            return {"hit": False, "bypass": False, "rid": "osx-arm64", "profile": "debug"}

        def fake_prepare_sw(root, run_id, scratch, *, crate, **kw):
            seen.append((crate, sorted(p.name for p in Path(scratch).iterdir())))
            (Path(scratch) / "sw-marker.bin").write_text("sw")
            return {"hit": False, "bypass": False, "crate": crate, "profile": "debug"}

        with patch.dict(os.environ, grant_env), \
                patch.object(cleanup.Workspace, "inside", return_value=True), \
                patch.object(runner.native_flavor, "expected_flavor_for_check", return_value=None), \
                patch.object(developer_cache, "recover", return_value=[]), \
                patch.object(developer_cache, "prepare_engine", side_effect=fake_prepare_engine), \
                patch.object(developer_cache, "stage_engine",
                             side_effect=lambda root, sid, *a, **kw: {"run_id": sid, "kind": "engine", "key": "eng"}), \
                patch.object(developer_cache, "prepare_crate", side_effect=fake_prepare_sw), \
                patch.object(developer_cache, "stage_crate",
                             side_effect=lambda root, sid, *a, **kw: {"run_id": sid, "kind": "crate", "key": "sw"}):
            self.assertEqual(0, self.run_mode("quick"))
        self.assertEqual(2, len(seen))
        self.assertEqual([], seen[0][1])
        self.assertEqual([], seen[1][1])

        # Case C: TOMLDecodeError during quick prepare or stage does not crash passing checks (M1).
        import tomllib
        self.setUp()
        staged_file, scratch_native, grant_env = make_grant_env()
        path = "tests/A.Tests/OneTests.cs"
        (self.root / "tests/A.Tests").mkdir(parents=True, exist_ok=True)
        (self.root / path).write_text("class OneTests\n{\n    [Fact]\n    void Works() { }\n}\n")
        self.plan["changed"] = [{"path": path, "module": None}]
        self.add_suite(name="test.src", native_mode="Source", configuration="Debug")
        toml_err = tomllib.TOMLDecodeError("half-saved Cargo.toml", "bad =", 0)
        with patch.dict(os.environ, grant_env), \
                patch.object(cleanup.Workspace, "inside", return_value=True), \
                patch.object(runner.native_flavor, "expected_flavor_for_check", return_value=None), \
                patch.object(developer_cache, "recover", return_value=[]), \
                patch.object(developer_cache, "prepare_engine", side_effect=toml_err):
            self.assertEqual(0, self.run_mode("quick"))
        self.assertEqual(1, len(self.calls))

        self.setUp()
        staged_file, scratch_native, grant_env = make_grant_env()
        (self.root / "tests/A.Tests").mkdir(parents=True, exist_ok=True)
        (self.root / path).write_text("class OneTests\n{\n    [Fact]\n    void Works() { }\n}\n")
        self.plan["changed"] = [{"path": path, "module": None}]
        self.add_suite(name="test.src", native_mode="Source", configuration="Debug")
        with patch.dict(os.environ, grant_env), \
                patch.object(cleanup.Workspace, "inside", return_value=True), \
                patch.object(runner.native_flavor, "expected_flavor_for_check", return_value=None), \
                patch.object(developer_cache, "recover", return_value=[]), \
                patch.object(developer_cache, "prepare_engine",
                             return_value={"hit": False, "bypass": False, "rid": "osx-arm64", "profile": "debug"}), \
                patch.object(developer_cache, "stage_engine", side_effect=toml_err):
            self.assertEqual(0, self.run_mode("quick"))
        self.assertEqual(1, len(self.calls))

        # Case D (N1): partial restore error clears scratch_native before check executes.
        self.setUp()
        staged_file, scratch_native, grant_env = make_grant_env()
        (self.root / "tests/A.Tests").mkdir(parents=True, exist_ok=True)
        (self.root / path).write_text("class OneTests\n{\n    [Fact]\n    void Works() { }\n}\n")
        self.plan["changed"] = [{"path": path, "module": None}]
        self.add_suite(name="test.src", native_mode="Source", configuration="Debug")

        def partial_prep(root, run_id, scratch, **kw):
            (Path(scratch) / "debug").mkdir(parents=True, exist_ok=True)
            (Path(scratch) / "debug/partial.bin").write_text("partial")
            raise OSError("simulated mid-restore failure")

        with patch.dict(os.environ, grant_env), \
                patch.object(cleanup.Workspace, "inside", return_value=True), \
                patch.object(runner.native_flavor, "expected_flavor_for_check", return_value=None), \
                patch.object(developer_cache, "recover", return_value=[]), \
                patch.object(developer_cache, "prepare_engine", side_effect=partial_prep):
            self.assertEqual(0, self.run_mode("quick"))
        self.assertEqual([], list(scratch_native.iterdir()))

    def test_native_layer_package_command_passes_and_rejects_negative_controls(self):
        good_log = (
            "[native-layer] crate=ravia_geometry features=default target=lib\n"
            "[native-layer-discovered] overlay::tests::place_below\n"
            "[native-layer-discovered] overlay::tests::place_rtl\n"
            "     Running unittests src/lib.rs (target/debug/deps/ravia_geometry-0123456789abcdef)\n\n"
            "running 2 tests\n"
            "test overlay::tests::place_below ... ok\n"
            "test overlay::tests::place_rtl ... ok\n\n"
            "test result: ok. 2 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s\n"
        )
        for cmd in (
            ["make", "test-native-layer", "CRATE=ravia_geometry"],
            ["cargo", "test", "--locked", "--manifest-path", "native/Cargo.toml", "-p", "ravia_geometry", "--lib"],
        ):
            with self.subTest(cmd=cmd):
                self.setUp()
                self.output[cmd[0]] = good_log
                self.add("test.native.geometry", cmd, features=["default"])
                self.assertEqual(0, self.run_mode())
                self.assertEqual("passed", self.report["result"])
                self.assertEqual(2, self.report["checks"][0]["tests"]["executed"])
                self.assertEqual("cargo-package", self.report["checks"][0]["tests"]["source"])

        # Filtered native-layer run that silently runs an unrequested test must fail in runner.py!
        self.setUp()
        self.output["make"] = (
            "[native-layer] crate=ravia_geometry features=default target=lib\n"
            "     Running unittests src/lib.rs (target/debug/deps/ravia_geometry-0123456789abcdef)\n\n"
            "running 2 tests\n"
            "test overlay::tests::place_below ... ok\n"
            "test layout_box_abi_layout_and_defaults ... ok\n\n"
            "test result: ok. 2 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s\n"
        )
        self.add("test.native.geometry", ["make", "test-native-layer", "CRATE=ravia_geometry", "FILTER=overlay"],
                 features=["default"], filter="overlay")
        self.assertEqual(1, self.run_mode())
        self.assertTrue(any("silently widened" in p for p in self.report["checks"][0]["problems"]),
                        self.report["checks"][0]["problems"])

        bad_logs = {
            "zero_cases": (
                "     Running unittests src/lib.rs (target/debug/deps/ravia_geometry-0123456789abcdef)\n\n"
                "running 0 tests\n\n"
                "test result: ok. 0 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out\n"
            ),
            "truncated": (
                "     Running unittests src/lib.rs (target/debug/deps/ravia_geometry-0123456789abcdef)\n\n"
                "running 2 tests\n"
                "test overlay::tests::place_below ... ok\n"
            ),
            "wrong_crate": (
                "     Running unittests src/lib.rs (target/debug/deps/ravia_three-0123456789abcdef)\n\n"
                "running 1 test\n"
                "test scene::ok ... ok\n\n"
                "test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out\n"
            ),
            "ignored_case": (
                "     Running unittests src/lib.rs (target/debug/deps/ravia_geometry-0123456789abcdef)\n\n"
                "running 2 tests\n"
                "test overlay::tests::place_below ... ok\n"
                "test overlay::tests::place_rtl ... ignored\n\n"
                "test result: ok. 1 passed; 0 failed; 1 ignored; 0 measured; 0 filtered out\n"
            ),
            "windows_unsupported_exit_zero": (
                "test-native-layer: unsupported on Windows; run make ci instead.\n"
            ),
        }
        for label_name, log_text in bad_logs.items():
            with self.subTest(negative=label_name):
                self.setUp()
                self.output["make"] = log_text
                self.add("test.native.geometry", ["make", "test-native-layer", "CRATE=ravia_geometry"],
                         features=["default"])
                self.assertEqual(1, self.run_mode())
                self.assertEqual("failed", self.report["result"])

    def test_unreliable_or_missing_base_escalates_and_runs_nothing(self):
        self.add("ci.full", ["make", "ci"])
        self.plan.update(
            mode="full",
            baseline={"sha": None, "source": "explicit BASE", "usable": False},
            escalations=[{"reason": "BASE 'nonexistent' is not a commit in this repository"}],
        )
        self.assertEqual(4, self.run_mode("affected"))
        self.assertEqual([], self.calls)
        self.assertIn("not a commit", self.text)

    def test_make_variables_of_the_catalog_are_not_passed_on(self):
        makefile = (ROOT / "Makefile").read_text(encoding="utf-8")
        for name in ("PROJECT", "FILTER", "SUITE", "SCENARIO", "TEST_RESULTS", "AOT_PROJECTS", "COVERAGE_MIN"):
            self.assertIn(f"$({name})", makefile)
            self.assertNotIn(name, runner.PASSED_ON)

    def test_a_planned_filter_that_matches_nothing_fails(self):
        self.add_suite()
        self.plan["checks"][0]["filter"] = "FullyQualifiedName~GoneTests"
        self.assertEqual(1, self.run_mode())
        self.assertIn("GoneTests matched no executed test", self.text)
        self.assertIn("only selected cases", self.text)

    def test_a_listed_skip_passes_and_is_shown(self):
        self.add_suite(trx([*PASSING, ("N.TwoTests", "Later", "NotExecuted")]))
        self.manifest["allowed_skips"] = {"N.TwoTests.Later": "Needs Windows"}
        self.assertEqual(0, self.run_mode())
        self.assertIn("allowed skip: N.TwoTests.Later. Needs Windows", self.text)

    def test_a_direct_test_command_also_writes_a_fresh_report(self):
        self.reports["direct"] = trx(PASSING)
        self.add("test.a", ["dotnet", "test", SUITE], projects=[SUITE])
        self.assertEqual(0, self.run_mode())

    def test_quick_names_its_choice_first_and_the_rest_afterwards(self):
        path = "tests/A.Tests/OneTests.cs"
        (self.root / "tests/A.Tests").mkdir(parents=True)
        (self.root / path).write_text("class OneTests\n{\n    [Fact]\n    void Works() { }\n}\n")
        self.plan["changed"] = [{"path": path, "module": None}]
        self.add_suite()
        self.add("web.e2e", ["browser"])
        self.assertEqual(0, self.run_mode("quick"))
        self.assertEqual("FullyQualifiedName~OneTests", self.report["checks"][0]["filter"])
        self.assertEqual(["web.e2e", "the rest of test.a"], self.report["left_out"])
        self.assertLess(self.text.index("Chose test.a"), self.text.index("make test-lane"))
        self.assertIn("1 changed files since aaaaaaaaaaaa (explicit BASE)", self.text)

    def test_focus_cases_do_not_stand_in_for_files_they_do_not_name(self):
        self.manifest["modules"] = [{"test_groups": [{"id": "color", "inputs": ["src/A/Color.cs"]}]}]
        self.plan["changed"] = [{"path": f"src/A/{name}.cs", "module": "a"} for name in ("Color", "Other")]
        self.plan["affected"] = [{"node": "src/A/A.csproj", "path": [{}, {}]}]
        self.add_suite(builds=["src/A/A.csproj"])
        self.plan["checks"][0]["focus"] = [{"group": "color", "filter": "FullyQualifiedName~OneTests"}]
        self.assertEqual(0, self.run_mode("quick"))
        self.assertIsNone(self.report["checks"][0]["filter"])

    def test_quick_fails_when_a_file_needs_a_check_it_leaves_out(self):
        self.plan["changed"] = [{"path": "tools/page.mjs", "module": "web"}]
        self.add("web.e2e", ["browser"], reasons=["tools/page.mjs belongs to web"])
        self.assertEqual(1, self.run_mode("quick"))
        self.assertEqual(["tools/page.mjs"], self.report["unchecked"])
        self.assertIn("Run make affected", self.text)

    def test_code_that_no_check_compiles_is_not_a_pass(self):
        (self.root / "Lone.cs").write_text("")
        self.plan["changed"] = [{"path": "Lone.cs", "module": "x"}]
        self.add("text.whitespace", ["text"], reasons=["Lone.cs belongs to x"])
        self.assertEqual(1, self.run_mode())
        self.assertEqual("incomplete", self.report["result"])

    def test_a_git_error_during_the_run_still_reports(self):
        self.add_suite()
        with patch.object(changes, "collect", side_effect=changes.GitError("index is locked")):
            self.assertEqual(1, self.run_mode())
        self.assertIn("index is locked", self.text)

    def test_tools_that_cannot_be_looked_for_and_those_of_prerequisites_count(self):
        self.add("prep.a", ["prepare"], needs=["test.a"], prerequisite=True, tools=["absent"])
        self.add_suite(tools=["strange"])
        with patch.object(runner, "has_tool", lambda name, _: None if name == "strange" else False):
            self.assertEqual(1, self.run_mode())
        self.assertIn("absent is missing, needed by prep.a", self.text)
        self.assertIn("strange cannot be looked for", self.text)

    def test_builds_outside_the_plan_are_recorded(self):
        self.add_suite(builds=[SUITE])
        self.output["test.a"] = "  A.Tests -> /x/A.Tests.dll\n  Other -> /x/Other.dll\n"
        self.assertEqual(0, self.run_mode())
        self.assertEqual(["Other"], self.report["checks"][0]["unplanned_builds"])

    def test_allowed_skips_need_a_reason(self):
        self.assertEqual({"N.T": "why"}, planner.allowed_skips([{"test": "N.T", "reason": "why"}]))
        for entry in ({"test": "N.T"}, {"test": "N.T", "reason": " "}):
            with self.assertRaises(planner.ManifestError):
                planner.allowed_skips([entry])


class CommandTests(Folder):
    """The real text checks and probes."""

    def setUp(self):
        super().setUp()
        self.repo = Repo(self)
        self.repo.write("a.sh", "echo fine\n")
        self.repo.commit()

    def text(self, *arguments):
        return subprocess.run(["bash", str(ROOT / "tools/validation/textcheck.sh"), *arguments], cwd=self.repo.root,
                              capture_output=True, text=True).returncode

    def test_every_shell_script_is_read(self):
        self.repo.write("bad.sh", "if then\n")
        self.assertEqual(0, self.text("syntax", "a.sh"))
        for files in (("a.sh", "bad.sh"), ("bad.sh", "a.sh")):
            self.assertNotEqual(0, self.text("syntax", *files))

    def test_untracked_files_are_checked_without_staging_them(self):
        self.assertEqual(0, self.text("whitespace", "HEAD"))
        self.repo.write("new.md", "trailing \n")
        self.assertNotEqual(0, self.text("whitespace", "HEAD"))
        self.assertEqual("?? new.md", self.repo.git("status", "--short"))

    def test_source_files_hidden_by_a_local_exclude_are_checked(self):
        (self.repo.root / ".git/info/exclude").write_text("*.local\n")
        self.repo.write("notes.local", "trailing \n")
        self.assertEqual(0, self.text("whitespace", "HEAD"))
        self.repo.write("src/a.local", "trailing \n")
        self.assertNotEqual(0, self.text("whitespace", "HEAD"))
        script = (ROOT / "tools/validation/textcheck.sh").read_text(encoding="utf-8")
        self.assertIn(" ".join(changes.SOURCE_FOLDERS), script)

    def test_the_catalog_uses_these_commands(self):
        checks = planner.load_manifest(ROOT)["checks"]
        for name in ("text.whitespace", "text.shell-syntax"):
            self.assertIn("tools/validation/textcheck.sh", checks[name]["command"])

    def test_only_a_live_run_of_this_worktree_owns_the_output(self):
        with patch.dict(os.environ, {"RAVIA_RUN_ID": "0123abcd"}):
            os.environ.pop("RAVIA_RUN_EXTERNAL", None)
            self.assertFalse(runner.owned(self.repo.root))
            os.environ["RAVIA_RUN_EXTERNAL"] = str(self.repo.root)
            self.assertTrue(runner.owned(self.repo.root))

    def test_quick_suites_must_name_known_projects_and_suites(self):
        data = json.loads((ROOT / planner.MANIFEST).read_text(encoding="utf-8"))
        for entry in ({"src/Gone.csproj": "test.web"}, {"src/Ravia/Ravia.csproj": "build.strict"}):
            with self.assertRaises(planner.ManifestError):
                planner.normalize({**data, "quick_suites": entry}, ROOT)


class StreamTests(Folder):
    def test_a_closed_output_does_not_stop_the_run(self):
        code = ("import sys; sys.path.insert(0, sys.argv[1]); import runner, time; time.sleep(0.5)\n"
                "for _ in range(3): runner.say('x' * 100000)\nopen(sys.argv[2], 'w').close()")
        process = subprocess.Popen([sys.executable, "-B", "-c", code, str(ROOT / "tools/validation"),
                                    str(self.root / "done")], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
        process.stdout.close()
        process.wait(20)
        self.assertTrue((self.root / "done").exists())

    def stream(self, code):
        with patch.object(sys, "stdout", open(os.devnull, "w", encoding="utf-8")) as sink:
            self.addCleanup(sink.close)
            return runner.stream([sys.executable, "-c", code], self.root, dict(os.environ), self.root / "log")

    def test_exit_codes_signals_and_output(self):
        self.assertEqual(7, self.stream("print('héllo'); raise SystemExit(7)"))
        self.assertIn("llo", (self.root / "log").read_text(encoding="utf-8", errors="replace"))
        self.assertEqual(128 + signal.SIGTERM, self.stream("import os; os.kill(os.getpid(), 15)"))
        self.assertEqual(127, runner.stream(["/absent"], self.root, {}, self.root / "log"))

    def test_a_server_that_keeps_the_output_open_does_not_hang_the_run(self):
        began = time.monotonic()
        child = shlex.quote(sys.executable) + " -c 'import time; time.sleep(8)' &"
        self.assertEqual(0, self.stream(f"import subprocess; subprocess.Popen({child!r}, shell=True)"))
        self.assertLess(time.monotonic() - began, 6)


if __name__ == "__main__":
    unittest.main()
