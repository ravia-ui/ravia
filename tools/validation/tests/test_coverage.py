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
        self.assertEqual(coverage.test_projects(ROOT / "RaviaUi.slnx"), sorted(sum(groups, [])))
        together = next(group for group in groups if "Ravia.Tests" in group)
        starts_builds = {path.relative_to(ROOT).parts[1] for path in ROOT.glob("tests/*.Tests/**/*.cs")
                         if not {"bin", "obj"} & set(path.parts)
                         and re.search(r'ProcessStartInfo\("dotnet"', path.read_text(encoding="utf-8-sig"))}
        self.assertIn("Ravia.Compiler.Tests", starts_builds)
        self.assertEqual(["Ravia.Tests"], [name for name in together if name in starts_builds])

    def test_make_builds_before_it_tests_and_records_lines_once(self):
        recipe = re.search(r"^coverage:.*?\n\n", (ROOT / "Makefile").read_text(), re.M | re.S)[0]
        self.assertLess(recipe.index("build-tests.proj"), recipe.index("dotnet test"))
        self.assertRegex(recipe, r"dotnet test .*--no-build .*-- \$\(COVERAGE_ONCE\)")
        self.assertIn("coverage.py $(DOTNET_SLN) --minimum $(COVERAGE_MIN)", recipe)


if __name__ == "__main__":
    unittest.main()
