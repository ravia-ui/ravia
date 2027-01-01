"""Checks the coverage gate with small hand-written reports, without a build."""

import contextlib
import io
import json
from pathlib import Path
import re
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "tools/validation"))
import coverage

SOLUTION = """<Solution><Folder Name="/src/"><Project Path="src/Ravia/Ravia.csproj" /></Folder>
<Folder Name="/tests/"><Project Path="tests/One.Tests/One.Tests.csproj" />
<Project Path="tests/Two.Tests/Two.Tests.csproj" /><Project Path="tests/FixtureLib/FixtureLib.csproj" />
</Folder></Solution>"""


class CoverageTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="ravia-coverage-")
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.solution = self.root / "App.slnx"
        self.solution.write_text(SOLUTION)

    def report(self, project, hits, run="a", source="/repo/src/", file="A.cs", assembly="Ravia"):
        folder = self.root / "tests" / project / "TestResults" / run
        folder.mkdir(parents=True)
        lines = "".join(f'<line number="{number}" hits="{count}"/>' for number, count in hits.items())
        (folder / "coverage.cobertura.xml").write_text(
            f'<coverage><sources><source>{source}</source></sources><packages><package name="{assembly}"><classes>'
            f'<class filename="{file}"><methods/><lines>{lines}</lines></class></classes></package></packages></coverage>')

    def gate(self, minimum=90):
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = coverage.main([str(self.solution), "--minimum", str(minimum),
                                  "--report", str(self.root / "out/coverage.json")])
        return code, output.getvalue()

    def test_a_line_counts_when_any_suite_ran_it(self):
        self.report("One.Tests", {1: 1, 2: 0, 3: 0, 4: 0})
        # The same file, although this report names another source folder.
        self.report("Two.Tests", {1: 0, 2: 7, 3: 1, 4: 0}, source="/repo/", file="src/A.cs")
        code, output = self.gate(75)
        self.assertEqual(0, code, output)
        self.assertIn("75.00% (3/4 lines, min 75%)", output)

    def test_below_the_minimum_fails(self):
        self.report("One.Tests", {1: 1, 2: 0})
        self.report("Two.Tests", {1: 1, 2: 0})
        code, output = self.gate(50.01)
        self.assertEqual(1, code)
        self.assertIn("50.00%", output)

    def test_a_missing_suite_fails_even_with_full_coverage(self):
        self.report("One.Tests", {1: 1})
        code, output = self.gate()
        self.assertEqual(1, code)
        self.assertIn("No coverage report from Two.Tests", output)
        self.assertNotIn("FixtureLib", output)

    def test_a_second_or_unknown_report_fails(self):
        self.report("One.Tests", {1: 1})
        self.report("One.Tests", {1: 1}, run="b")
        self.report("Two.Tests", {1: 1})
        self.report("Old.Tests", {1: 1})
        code, output = self.gate()
        self.assertEqual(1, code)
        self.assertIn("2 coverage reports from One.Tests", output)
        self.assertIn("Old.Tests, which is not a test project", output)

    def test_a_test_project_outside_the_solution_fails(self):
        self.report("One.Tests", {1: 1})
        self.report("Two.Tests", {1: 1})
        (self.root / "tests/New.Tests").mkdir()
        (self.root / "tests/New.Tests/New.Tests.csproj").write_text("<Project />")
        code, output = self.gate()
        self.assertEqual(1, code)
        self.assertIn("New.Tests is not in", output)

    def test_no_measured_lines_fail(self):
        self.report("One.Tests", {})
        self.report("Two.Tests", {})
        self.assertEqual(1, self.gate()[0])

    def test_totals_are_saved_per_assembly(self):
        self.report("One.Tests", {1: 1, 2: 0})
        self.report("Two.Tests", {1: 3}, assembly="Ravia.Cli", file="B.cs")
        self.gate(0)
        saved = json.loads((self.root / "out/coverage.json").read_text())
        self.assertEqual({"Ravia": {"covered": 1, "valid": 2}, "Ravia.Cli": {"covered": 1, "valid": 1}},
                         saved["assemblies"])
        self.assertEqual(["One.Tests", "Two.Tests"], saved["suites"])

    def test_stale_report_and_empty_suite_report_fail(self):
        self.report("One.Tests", {1: 1})
        self.report("Two.Tests", {1: 1})
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = coverage.main([str(self.solution), "--minimum", "0", "--since", "4000000000"])
        self.assertEqual(1, code)
        self.assertIn("Stale coverage report", output.getvalue())

        # Empty report from Two.Tests fails even though One.Tests has 100% coverage.
        self.report("Two.Tests", {}, run="empty")
        (self.root / "tests/Two.Tests/TestResults/a/coverage.cobertura.xml").unlink()
        code, text = self.gate(0)
        self.assertEqual(1, code)
        self.assertIn("Empty coverage report", text)

        # Zero-hit report (all lines hits="0") fails even though One.Tests covers the assembly.
        self.report("Two.Tests", {1: 0, 2: 0}, run="zerohit")
        (self.root / "tests/Two.Tests/TestResults/empty/coverage.cobertura.xml").unlink()
        code, text = self.gate(0)
        self.assertEqual(1, code)
        self.assertIn("Zero covered lines", text)

        # Missing line/@number attribute fails cleanly.
        bad = self.root / "tests/Two.Tests/TestResults/zerohit/coverage.cobertura.xml"
        bad.write_text('<coverage><sources><source>/repo/src/</source></sources><packages><package name="Ravia">'
                       '<classes><class filename="A.cs"><methods/><lines><line hits="1"/></lines></class></classes>'
                       '</package></packages></coverage>')
        code, text = self.gate(0)
        self.assertEqual(1, code)
        self.assertIn("cannot be read", text)

    def test_attachment_mirrors_are_ignored_in_discovery_and_rejected_if_passed_directly(self):
        self.report("One.Tests", {1: 1})
        self.report("Two.Tests", {1: 1})
        mirror = self.root / "tests/One.Tests/TestResults/run_host/In/host/a/coverage.cobertura.xml"
        mirror.parent.mkdir(parents=True)
        mirror.write_text((self.root / "tests/One.Tests/TestResults/a/coverage.cobertura.xml").read_text())
        code, output = self.gate(100)
        self.assertEqual(0, code, output)
        self.assertTrue(any("Attachment mirror" in p for p in coverage.validate_report_paths([mirror])))
        # Non-TestResults private --results-directory attachment mirror is also rejected.
        private_mirror = self.root / "check-abc/user_host_2026/In/host/guid-1/coverage.cobertura.xml"
        self.assertTrue(any("Attachment mirror" in p for p in coverage.validate_report_paths([private_mirror])))

    def test_multiple_sources_and_posix_normalization(self):
        norm = coverage.normalize_source_path(["/other/", f"{self.root}/src/"], "Sub\\A.cs", repo_root=self.root)
        self.assertEqual("src/Sub/A.cs", norm)
        norm_no_root = coverage.normalize_source_path(["/x/src/"], "Sub\\A.cs")
        self.assertEqual("/x/src/Sub/A.cs", norm_no_root)

    def test_unregistered_istestproject_without_tests_suffix_fails(self):
        self.report("One.Tests", {1: 1})
        self.report("Two.Tests", {1: 1})
        extra = self.root / "tests/ExtraSuite"
        extra.mkdir()
        (extra / "ExtraSuite.csproj").write_text("<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>")
        code, output = self.gate(0)
        self.assertEqual(1, code)
        self.assertIn("ExtraSuite is not in", output)

    def test_lines_report_and_run_metadata_are_written(self):
        self.report("One.Tests", {1: 1, 2: 0}, source=f"{self.root}/src/", file="A.cs")
        self.report("Two.Tests", {1: 0, 2: 1}, source=f"{self.root}/src/", file="A.cs")
        lines_out = self.root / "out/lines.json"
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = coverage.main([str(self.solution), "--minimum", "100",
                                  "--configuration", "Debug", "--run-id", "run-42",
                                  "--report", str(self.root / "out/coverage.json"),
                                  "--lines-report", str(lines_out)])
        self.assertEqual(0, code, output.getvalue())
        saved = json.loads(lines_out.read_text())
        self.assertEqual("Debug", saved["configuration"])
        self.assertEqual("run-42", saved["run_id"])
        self.assertEqual({"Ravia": ["src/A.cs:1", "src/A.cs:2"]}, saved["covered_lines"])


class RepositoryTests(unittest.TestCase):
    def test_every_test_project_is_in_the_solution(self):
        folders = sorted(path.stem for path in ROOT.glob("tests/*/*.Tests.csproj"))
        self.assertEqual(folders, coverage.test_projects(ROOT / "RaviaUi.slnx"))

    def test_every_test_project_follows_the_name_pattern(self):
        solution = ET.parse(ROOT / "RaviaUi.slnx")
        marked = sorted(Path(item.get("Path")).stem for item in solution.iter("Project")
                        if "<IsTestProject>true" in (ROOT / item.get("Path")).read_text())
        self.assertEqual(marked, coverage.test_projects(ROOT / "RaviaUi.slnx"))

    def test_each_suite_runs_once_and_builders_stay_apart(self):
        groups = [[Path(path).stem for path in json.loads((ROOT / name).read_text())["solution"]["projects"]]
                  for name in re.search(r"^TEST_GROUPS := (.*)", (ROOT / "Makefile").read_text(), re.M)[1].split()]
        recipe = re.search(r"^coverage:.*?\n\n", (ROOT / "Makefile").read_text(), re.M | re.S)[0]
        self.assertEqual(1, recipe.count("integration_run.py"))  # It runs the suite that is in no group.
        self.assertEqual(coverage.test_projects(ROOT / "RaviaUi.slnx"), sorted(["Ravia.Integration.Tests", *sum(groups, [])]))
        together = groups[0]  # Runs beside Integration. The second group starts after it.
        self.assertLess(recipe.index("$$group"), recipe.index("wait $$integration"))
        starts_builds = {path.relative_to(ROOT).parts[1] for path in ROOT.glob("tests/*.Tests/**/*.cs")
                         if not {"bin", "obj"} & set(path.parts)
                         and re.search(r'ProcessStartInfo\("dotnet"', path.read_text(encoding="utf-8-sig"))}
        # The language server suite starts its own built program with dotnet, and builds nothing.
        self.assertEqual({"Ravia.Integration.Tests", "Ravia.LanguageServer.Tests"}, starts_builds)
        # These read src/Ravia.Compiler/bin, which Integration may build again.
        self.assertFalse({"Ravia.Tools.Tests", "Ravia.Rendering.Tests", "Ravia.LanguageServer.Tests", "Ravia.Samples.M16.Tests"} & set(together))

    def test_make_builds_before_it_tests_and_records_lines_once(self):
        recipe = re.search(r"^coverage:.*?\n\n", (ROOT / "Makefile").read_text(), re.M | re.S)[0]
        self.assertLess(recipe.index("build-tests.proj"), recipe.index("dotnet test"))
        self.assertRegex(recipe, r"dotnet test .*--no-build .*-- \$\(COVERAGE_ONCE\)")
        self.assertIn("coverage.py $(DOTNET_SLN) --minimum $(COVERAGE_MIN)", recipe)


if __name__ == "__main__":
    unittest.main()
