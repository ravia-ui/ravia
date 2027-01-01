"""Checks how the integration suite is divided and how its parts are joined, without a build."""

from pathlib import Path
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "tools/validation"))
import coverage
import hidden_work
import integration_run as run
import results


def trx(name, outcome="Passed"):
    return f"""<TestRun xmlns="{run.TRX}"><Times start="2027-01-01T10:0{len(name)}" finish="2027-01-01T11:0{len(name)}" />
<Results><UnitTestResult executionId="e{name}" testId="t{name}" testName="N.{name}.Works" outcome="{outcome}" duration="00:00:01" /></Results>
<TestDefinitions><UnitTest id="t{name}" name="N.{name}.Works" storage="/repo/bin/suite.dll"><TestMethod className="N.{name}" name="Works" /></UnitTest></TestDefinitions>
<TestEntries><TestEntry testId="t{name}" executionId="e{name}" /></TestEntries>
<ResultSummary outcome="{'Completed' if outcome == 'Passed' else 'Failed'}"><Counters total="1" executed="1" passed="{int(outcome == 'Passed')}" failed="{int(outcome != 'Passed')}" /></ResultSummary></TestRun>"""


class IntegrationRunTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="ravia-integration-run-")
        self.addCleanup(temp.cleanup)
        self.folder = Path(temp.name)

    def read(self, text):
        (self.folder / "joined.trx").write_text(text, encoding="utf-8")
        return results.read_trx(self.folder)

    def test_every_group_runs_in_exactly_one_place(self):
        groups = hidden_work.load_groups()["groups"]
        self.assertEqual(sorted(groups), sorted(sum(run.places(groups).values(), [])))
        self.assertIn("new-group", run.places([*groups, "new-group"])["copy 2"])

    def test_users_of_the_app_tasks_stay_in_the_repository(self):
        groups = hidden_work.load_groups()["groups"]
        self.assertEqual(set(run.HERE), {name for name, group in groups.items() for each in group["classes"].values() if "AppTasks" in each["fixtures"]})

    def test_reports_are_joined_as_one_run(self):
        evidence = self.read(run.join_trx([trx("A"), trx("Bb")]))
        self.assertEqual([], evidence.problems)
        self.assertEqual((2, {"N.A.Works", "N.Bb.Works"}), (evidence.executed, evidence.names))

    def test_a_failure_in_a_later_part_stays_a_failure(self):
        evidence = self.read(run.join_trx([trx("A"), trx("Bb", "Failed")]))
        self.assertEqual(["N.Bb.Works"], list(evidence.failed))
        self.assertEqual("Failed", ET.parse(self.folder / "joined.trx").find("{*}ResultSummary").get("outcome"))

    def test_a_class_without_a_result_is_named(self):
        self.assertEqual(["Lost"], run.missing(run.join_trx([trx("A")]), ["A", "Lost"]))

    def report(self, name, hits, source="/repo/src/"):
        path = self.folder / name
        lines = "".join(f'<line number="{number}" hits="{count}"/>' for number, count in hits.items())
        path.write_text(f'<coverage line-rate="0.5" version="1"><sources><source>{source}</source></sources><packages><package name="Ravia"><classes>'
                        f'<class filename="A.cs"><methods/><lines>{lines}</lines></class></classes></package></packages></coverage>')
        return path

    def test_a_line_is_covered_when_any_part_ran_it(self):
        joined = self.folder / "joined.xml"
        joined.write_text(run.join_coverage([self.report("a", {1: 1, 2: 0, 3: 0}), self.report("b", {1: 0, 2: 1, 3: 0})]))
        self.assertEqual([1, 1, 0], list(coverage.read_report_lines(joined).values()))

    def test_reports_of_different_sources_are_refused(self):
        with self.assertRaises(RuntimeError):
            run.join_coverage([self.report("a", {1: 1}), self.report("b", {1: 1}, "/other/")])


if __name__ == "__main__":
    unittest.main()
