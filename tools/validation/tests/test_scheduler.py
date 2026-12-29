"""Rules of the scheduler prototype, on synthetic jobs only. No product build or test starts here."""

from collections import Counter
from dataclasses import replace
import json
import os
from pathlib import Path
import re
import signal
import subprocess
import sys
import tempfile
import threading
import unittest
from unittest.mock import patch

TOOLS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(TOOLS))
sys.path.insert(0, str(TOOLS / "tests"))
import cleanup
import jobs as model
import scheduler
from jobfixture import PATIENCE, Bench, Clock, make_job, order
from jobs import Configuration, Evidence, Limits, Resources
from test_inventory import make_trx

LIMITS = Limits(workers=4, cores=4, memory_mb=1024, nested_workers=1)
SUITE = "One.Tests"


def row(number, method="Adds"):
    return SUITE, f"N.MathTests.{method}", f"N.MathTests.{method}(value: {number})"


def trx(*cases, outcome="Passed", assembly=SUITE):
    return make_trx([("N.MathTests", case[1].rpartition(".")[2], case[2], outcome, "00:00:00.01")
                     for case in cases], assembly)


class JobModelTests(unittest.TestCase):
    """Everything here is refused before a process starts."""

    def problems(self, *jobs, limits=LIMITS, inventories=None, root=None):
        return model.validate(jobs, limits, {"fixture"}, inventories, root)

    def assert_refused(self, text, *jobs, **options):
        found = self.problems(*jobs, **options)
        self.assertTrue(any(text in problem for problem in found), f"{text!r} is not in {found}")

    def test_complete_independent_jobs_are_accepted(self):
        self.assertEqual([], self.problems(make_job("a"), make_job("b", depends=("a",))))

    def test_duplicate_ids_are_refused(self):
        self.assert_refused("a: used by 2 jobs", make_job("a"), make_job("a"))

    def test_missing_prerequisite_is_refused(self):
        self.assert_refused("a: needs build, which is not in this run", make_job("a", depends=("build",)))

    def test_cycle_is_refused_with_its_path(self):
        self.assert_refused("Dependency cycle: a -> c -> b -> a", make_job("a", depends=("c",)),
                            make_job("b", depends=("a",)), make_job("c", depends=("b",)), make_job("d"))
        self.assert_refused("Dependency cycle: a -> a", make_job("a", depends=("a",)))

    def test_two_writers_need_a_shared_declaration_from_both(self):
        first, second = make_job("a", outputs=("out",)), make_job("b", outputs=("out/b.txt",))
        self.assert_refused("a and b: both write out", first, second)
        one_sided = replace(first, resources=Resources(shared_writers=("out",)))
        self.assert_refused("a and b: both write out", one_sided, second)
        self.assertEqual([], self.problems(one_sided, replace(
            second, resources=Resources(shared_writers=("out/b.txt",)))))

    def test_scratch_writes_count_as_writes(self):
        self.assert_refused("both write obj", make_job("a", resources=Resources(writes=("obj",))),
                            make_job("b", outputs=("obj/x",)))

    def test_shared_path_that_the_job_does_not_write_is_refused(self):
        self.assert_refused("shares out but does not say that it writes there",
                            make_job("a", resources=Resources(shared_writers=("out",))))

    def test_reading_another_jobs_output_needs_a_dependency(self):
        build, reader = make_job("a", outputs=("out",)), make_job("b", inputs=("out/*.dll",))
        self.assert_refused("b: reads out/*.dll, which a writes, without depending on it", build, reader)
        self.assertEqual([], self.problems(build, replace(reader, depends=("a",))))
        middle = make_job("m", depends=("a",))
        self.assertEqual([], self.problems(build, middle, replace(reader, depends=("m",))))

    def test_reader_that_comes_before_the_writer_is_refused(self):
        """An order between the two is not enough. The reader would see the output of an earlier run."""
        reader = make_job("a", inputs=("src/a.txt", "out/x"))
        self.assert_refused("a: reads out/x, which b writes, without depending on it", reader,
                            make_job("b", outputs=("out",), depends=("a",)))
        self.assert_refused("a: reads out/x, which c writes, without depending on it", reader,
                            make_job("b", depends=("a",)), make_job("c", outputs=("out",), depends=("b",)))

    def test_paths_that_are_not_canonical_are_refused(self):
        """`out` and `./out` are one folder, so a comparison of the text would miss a race."""
        for path, better in (("./out", "out"), ("out/", "out"), ("out//x", "out/x"), ("out/./x", "out/x"),
                             ("a/../out", "out"), ("./*.txt", "*.txt")):
            for fields in ({"inputs": (path,)}, {"outputs": (path,)}, {"cwd": path},
                           {"resources": Resources(writes=(path,))},
                           {"outputs": ("out",), "resources": Resources(shared_writers=(path,))}):
                with self.subTest(path=path, fields=fields):
                    self.assert_refused(f"names {path!r}, write {better!r}", make_job("a", **fields))
        for path in ("", "a\\b", "a\0b", "a\nb"):
            with self.subTest(path):
                self.assert_refused(f"names {path!r}, which is not a path", make_job("a", outputs=(path,)))
        for path in ("..", "../out", "a/../../out", "/out", "//out"):
            with self.subTest(path):
                self.assert_refused(f"names {path}, which is outside the checkout", make_job("a", outputs=(path,)))

    def test_the_whole_checkout_overlaps_everything(self):
        self.assertTrue(model.overlap(".", "out/x") and model.overlap("a", "."))
        self.assert_refused("b: reads ., which a writes", make_job("a", outputs=("out",)), make_job("b", inputs=(".",)))
        self.assert_refused("both write .", make_job("a", outputs=(".",)), make_job("b", outputs=("out",)))

    def test_names_that_differ_only_in_case_or_accents_form_are_one_path(self):
        """The usual file system of macOS finds the same file. Elsewhere this only makes a job wait."""
        self.assert_refused("both write Out", make_job("a", outputs=("Out",)), make_job("b", outputs=("out/x",)))
        self.assert_refused("both write OUT/x", make_job("a", outputs=("OUT/x",)), make_job("b", outputs=("out/x",)))
        self.assert_refused("which a writes", make_job("a", outputs=("caf\u00e9",)),
                            make_job("b", inputs=("cafe\u0301/x",)))

    def test_links_do_not_hide_a_race(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            for name in ("real/deep", "src", "elsewhere"):
                (root / name).mkdir(parents=True)
            (root / "alias").symlink_to("real")
            (root / "real/deep/x").write_text("")
            (root / "src/x").symlink_to("../real/deep/x")
            writer = make_job("a", outputs=("real/deep",))
            for path in ("alias", "alias/deep", "alias/deep/new"):
                with self.subTest(path):
                    self.assert_refused("both write real/deep", writer, make_job("b", outputs=(path,)), root=root)
                    self.assert_refused("which a writes", writer, make_job("b", inputs=(path,)), root=root)
            self.assert_refused("b: reads src, which a writes", writer, make_job("b", inputs=("src",)), root=root)
            self.assertEqual([], self.problems(writer, make_job("b", inputs=("src",), depends=("a",)), root=root))
            self.assertEqual([], self.problems(writer, make_job("b", inputs=("elsewhere",)), root=root))
            # Nobody would notice a change behind such a link.
            (root / "elsewhere/link").symlink_to("../real")
            self.assert_refused("b: reads elsewhere, which holds the link elsewhere/link to a folder",
                                make_job("b", inputs=("elsewhere",)), root=root)
            self.assertEqual([], self.problems(make_job("b", inputs=("elsewhere",)),
                                               make_job("c", outputs=("elsewhere/link",), depends=("b",)),
                                               root=root)[1:])

    def test_incomplete_jobs_are_refused(self):
        for text, fields in (
                ("needs a timeout", {"timeout": 0}), ("unknown cleanup owner", {"cleanup_owner": "nobody"}),
                ("neither inputs nor dependencies", {"inputs": ()}), ("has no command", {"command": ()}),
                ("known kind", {"kind": "magic"}), ("no evidence", {"evidence": None}),
                ("needs a configuration", {"configuration": None}),
                ("known flavor", {"configuration": Configuration("a", flavor="odd")}),
                ("exit code is not enough", {"kind": "test"}),
                ("without naming its suite and cases", {"evidence": Evidence("trx", SUITE)}),
                ("outside the checkout", {"inputs": ("../other/a",)}), ("outside the checkout", {"outputs": ("/tmp/x",)}),
                ("unknown host mode", {"resources": Resources(host="maybe")}),
                ("more than the limit of 4", {"resources": Resources(cores=5)}),
                ("more than the limit of 1024", {"resources": Resources(memory_mb=2048)}),
                ("more than the limit of 1", {"resources": Resources(nested_workers=2)}),
                ("negative cores", {"resources": Resources(cores=-1)})):
            with self.subTest(text):
                self.assert_refused(text, make_job("a", **fields))

    def test_one_configuration_is_built_once(self):
        first = make_job("a", kind="build", configuration=Configuration("P"))
        self.assert_refused("b: builds the same configuration as a", first, replace(first, id="b"))
        for change in ({"flavor": "instrumented"}, {"flavor": "published"}, {"configuration": "Release"},
                       {"rid": "osx-arm64"}, {"features": ("three",)}, {"native_mode": "ManagedOnly"},
                       {"framework": "net11.0"}, {"properties": (("A", "1"),)}, {"toolchain": "11.0.100"}):
            with self.subTest(change):
                other = replace(first, id="b", configuration=replace(first.configuration, **change))
                self.assertEqual([], self.problems(first, other))

    def test_consumer_needs_the_configuration_that_was_built(self):
        build = make_job("a", kind="build", configuration=Configuration("P", "Release"))
        self.assert_refused("b: uses a, which has another configuration", build,
                            make_job("b", depends=("a",), configuration=Configuration("P", "Debug")))

    def test_parts_of_a_suite_share_its_cases_out_exactly(self):
        def part(name, *cases):
            return make_job(name, kind="test", evidence=Evidence.of_cases(SUITE, cases))
        whole = {(SUITE, "Debug"): Counter([row(1), row(2), row(3)])}
        self.assertEqual([], self.problems(part("a", row(1)), part("b", row(2), row(3)), inventories=whole))
        self.assert_refused("Duplicate case", part("a", row(1), row(2)), part("b", row(2), row(3)), inventories=whole)
        self.assert_refused("Missing case", part("a", row(1)), part("b", row(3)), inventories=whole)
        self.assert_refused("Unexpected case", part("a", row(1), row(2), row(3), row(4)), inventories=whole)

    def test_paths_overlap_by_folder_and_globs_by_their_fixed_part(self):
        for first, second, expected in (("a", "a", True), ("a", "a/b", True), ("a/b", "a", True), ("a", "ab", False),
                                        ("a/*.cs", "a/obj", True), ("a/**/x", "b", False), ("*.md", "b", True),
                                        ("a/b*", "a/c", True), ("a/", "a/b", True), (".", "a", True)):
            with self.subTest(first=first, second=second):
                self.assertEqual(expected, model.overlap(first, second))


class CaseTests(Bench):
    """The report decides, case by case. The number of tests alone proves nothing."""

    def suite(self, reports, expected, exit=0, **fields):
        """One test job that leaves these reports: name in the results folder -> text."""
        arguments = []
        for index, (name, text) in enumerate(reports.items()):
            (self.base / f"{index}.xml").write_text(text)
            arguments.append(f"{self.base}/{index}.xml={name}")
        fields.setdefault("evidence", Evidence.of_cases(SUITE, expected))
        record = self.run_all([self.job("t", kind="test", report=arguments, exit=exit, **fields)])["jobs"]["t"]
        return record["status"], "\n".join(record["problems"]), record["cases"]

    def test_two_rows_of_one_method_stay_two_cases(self):
        status, _, cases = self.suite({"a.trx": trx(row(1), row(2))}, [row(1), row(2)])
        self.assertEqual(("passed", Counter([row(1), row(2)])), (status, cases))

    def test_duplicate_that_replaces_a_missing_row_fails_with_the_same_total(self):
        status, problems, _ = self.suite({"a.trx": trx(row(1), row(1))}, [row(1), row(2)])
        self.assertEqual("failed", status)
        self.assertIn(f"Duplicate case {' / '.join(row(1))}, ran 2 times instead of 1", problems)
        self.assertIn(f"Missing case {' / '.join(row(2))}, ran 0 of 1 times", problems)

    def test_expected_duplicates_keep_their_count(self):
        self.assertEqual("passed", self.suite({"a.trx": trx(row(1), row(1))}, [row(1), row(1)])[0])
        self.assertIn("ran 1 of 2 times", self.suite({"a.trx": trx(row(1))}, [row(1), row(1)])[1])

    def test_unexpected_case_fails(self):
        self.assertIn("Unexpected case", self.suite({"a.trx": trx(row(1), row(2))}, [row(1)])[1])

    def test_attachment_mirror_is_not_a_second_report(self):
        text = trx(row(1))
        self.assertEqual("passed", self.suite({"a.trx": text, "run/In/HOST/a.trx": text}, [row(1)])[0])

    def test_two_real_reports_fail(self):
        text = trx(row(1))
        self.assertIn("Expected one test report, found 2", self.suite({"a.trx": text, "b.trx": text}, [row(1)])[1])

    def test_no_report_or_an_unreadable_one_fails(self):
        self.assertIn("Expected one test report, found 0", self.suite({}, [row(1)])[1])
        self.assertIn("cannot be read", self.suite({"a.trx": "<TestRun"}, [row(1)])[1])

    def test_old_report_fails(self):
        self.assertIn("older than this run", self.suite({"a.trx": trx(row(1))}, [row(1)], old_report=True)[1])

    def test_report_of_another_suite_fails(self):
        self.assertIn("No test of One.Tests was executed",
                      self.suite({"a.trx": trx(row(1), assembly="Two.Tests")}, [row(1)])[1])

    def test_skipped_case_fails_unless_it_is_listed(self):
        text = make_trx([("N.MathTests", "Adds", row(1)[2], "Passed", ""),
                         ("N.MathTests", "Adds", row(2)[2], "NotExecuted", "")], SUITE)
        self.assertIn("Missing case", self.suite({"a.trx": text}, [row(1), row(2)])[1])
        listed = Evidence.of_cases(SUITE, [row(1), row(2)], [row(2)[2]])
        self.assertEqual("passed", self.suite({"a.trx": text}, (), evidence=listed)[0])

    def test_complete_report_does_not_excuse_a_failing_command(self):
        self.assertIn("Exit code 3", self.suite({"a.trx": trx(row(1))}, [row(1)], exit=3)[1])


class OrderTests(Bench):
    """Which jobs may run side by side. Held jobs prove it, not timestamps."""

    def test_four_slots_hold_a_fifth_job_and_release_it_at_once(self):
        jobs = [self.job(name, held=True) for name in "abcde"]
        jobs.append(self.job("after-b", held=True, depends=("b",), estimate=0.5))
        finish = self.start(jobs, order="feedback")
        self.arrive("a", "b", "c", "d")   # All four wait for the test at the same moment.
        self.until("waiting", "e", "all 4 workers are busy")
        self.assertNotIn(("started", "e"), self.seen)
        self.let_go("a")
        self.arrive("e")                  # While b, c and d are still held, so there is no barrier.
        self.assertEqual({"b", "c", "d", "e"}, set(self.held))
        self.let_go("e")
        self.until("finished", "e")       # A slot is free now, but the producer still runs.
        self.assertNotIn(("started", "after-b"), self.seen)
        self.let_go("b")
        self.arrive("after-b")
        self.assertEqual({"c", "d", "after-b"}, set(self.held))
        self.let_go("c", "d", "after-b")
        report = finish()
        self.assertEqual("passed", report["outcome"])
        a_done, e_start, e_done, b_done, after = order(
            report, ("finished", "a"), ("started", "e"), ("finished", "e"), ("finished", "b"), ("started", "after-b"))
        self.assertEqual(1, e_start - a_done)
        self.assertTrue(e_done < b_done < after)
        self.assertIn(frozenset("bc"), scheduler.overlaps(report))

    def test_one_worker_runs_everything_in_order(self):
        jobs = [self.job("b", depends=("a",)), self.job("c"), self.job("a")]
        report = self.run_all(jobs, workers=1)
        self.assertEqual("passed", report["outcome"])
        self.assertEqual(["a", "b", "c"], [item["job"] for item in report["events"] if item["event"] == "started"])
        self.assertEqual(set(), scheduler.overlaps(report))

    def assert_apart(self, first, second, reason, **options):
        """`second` waits while `first` runs, and `free` runs beside `first`."""
        finish = self.start([first, second, self.job("z-free", held=True)], **options)
        self.arrive(first.id, "z-free")
        self.until("waiting", second.id, reason)
        self.assertNotIn(("started", second.id), self.seen)
        self.let_go(first.id)
        self.arrive(second.id)
        self.assertIn("z-free", self.held)
        self.let_go(second.id, "z-free")
        report = finish()
        self.assertEqual("passed", report["outcome"])
        self.assertNotIn(frozenset((first.id, second.id)), scheduler.overlaps(report))

    def test_shared_writers_never_overlap(self):
        needs = Resources(shared_writers=("out",))
        self.assert_apart(*(self.job(name, held=True, outputs=("out",), write=(f"out/{name}=x",), resources=needs)
                            for name in "ab"), "a uses out")
        self.assertEqual({"a", "b"}, {path.name for path in (self.root / "out").iterdir()})

    def test_second_shared_writer_may_change_what_the_first_one_left(self):
        needs = Resources(shared_writers=("out",))
        finish = self.start([self.job("a", outputs=("out",), write=("out/x=1",), resources=needs),
                             self.job("b", held=True, depends=("a",), outputs=("out",), resources=needs),
                             self.job("tick", held=True, depends=("a",))])
        self.arrive("b", "tick")
        (self.root / "out/x").write_text("2")  # What `b` does here, while it still runs.
        self.let_go("tick")
        self.until("finished", "tick")     # The inputs are compared again right after this.
        self.let_go("b")
        report = finish()
        self.assertEqual(("passed", []), (report["outcome"], report["problems"]))

    def test_one_device_serves_one_job(self):
        needs = Resources(devices=("display",))
        self.assert_apart(*(self.job(name, held=True, resources=needs) for name in "ab"), "a uses display")

    def test_cores_memory_and_nested_builds_are_bounded(self):
        for name, needs in (("cores", Resources(cores=5)), ("memory_mb", Resources(memory_mb=5000)),
                            ("nested_workers", Resources(nested_workers=2))):
            with self.subTest(name):
                self.assert_apart(self.job("a", held=True, resources=needs), self.job("b", held=True, resources=needs),
                                  f"not enough {name}")

    def assert_alone(self, job, reason, **options):
        finish = self.start([job, self.job("other", held=True)], **options)
        self.arrive(job.id)
        self.until("waiting", "other", reason)
        self.let_go(job.id)
        self.arrive("other")
        self.let_go("other")
        report = finish()
        self.assertEqual("passed", report["outcome"])
        self.assertIn(job.id, report["alone"])
        self.assertEqual(set(), scheduler.overlaps(report))

    def test_job_with_unknown_resources_runs_alone(self):
        self.assert_alone(self.job("a", held=True, resources=None), "a runs alone: unknown resources")

    def test_job_of_an_unproved_class_falls_back_to_running_alone(self):
        self.assert_alone(self.job("a", held=True, job_class="new"), "overlap of class 'new' is not proved")

    def test_timed_job_has_the_host_for_itself(self):
        self.assert_alone(self.job("a", held=True, resources=Resources(host="exclusive")), "reserves the whole host")

    def test_without_proved_classes_the_run_is_the_sequential_reference(self):
        jobs = [self.job(name, outputs=(f"out-{name}",), write=(f"out-{name}={name}",)) for name in "abc"]
        reference = self.run_all(jobs, workers=1)
        for name in "abc":
            (self.root / f"out-{name}").unlink()
        fallback = self.run_all(jobs, proven=())
        self.assertEqual({"a", "b", "c"}, set(fallback["alone"]))
        self.assertEqual(set(), scheduler.overlaps(fallback))
        self.assertEqual([], scheduler.compare(reference, fallback))

    def test_waiting_job_is_not_overtaken_forever(self):
        """An endless supply of small jobs would otherwise keep a job that runs alone out."""
        small = [self.job(f"s{number}", held=True, estimate=1) for number in range(4)]
        big = self.job("big", held=True, resources=None, estimate=0.5)
        first = self.job("first", held=True, estimate=0.1)
        finish = self.start([first, big, *small], workers=2, order="feedback", patience=2)
        self.arrive("first", "s0")
        self.let_go("s0")
        self.arrive("s1")                 # The second job that overtakes `big`, and the last one.
        self.let_go("s1")
        self.until("finished", "s1")
        self.let_go("first")
        self.arrive("big")
        self.assertEqual({"big"}, set(self.held))
        self.let_go("big")
        self.arrive("s2", "s3")
        self.let_go("s2", "s3")
        self.assertEqual("passed", finish()["outcome"])

    def test_priority_is_the_longest_chain_or_the_shortest_job(self):
        jobs = [self.job("a", estimate=2), self.job("b", estimate=1),
                self.job("c", estimate=5, depends=("b",), cleanup_owner="fixture")]
        for wanted, expected in (("chain", ["b", "c", "a"]), ("feedback", ["b", "a", "c"])):
            with self.subTest(wanted):
                report = self.run_all(jobs, workers=1, order=wanted)
                self.assertEqual(expected, [item["job"] for item in report["events"] if item["event"] == "started"])

    def test_concurrent_run_is_compared_with_the_reference(self):
        (self.base / "t.xml").write_text(trx(row(1), row(2)))
        jobs = [self.job("t", kind="test", report=(f"{self.base}/t.xml=a.trx",),
                         evidence=Evidence.of_cases(SUITE, [row(1), row(2)])), self.job("b")]
        reference, second = self.run_all(jobs, workers=1), self.run_all(jobs)
        self.assertEqual([], scheduler.compare(reference, second))
        second["jobs"]["t"]["cases"] = Counter({row(1): 2})
        self.assertIn("Missing case", "\n".join(scheduler.compare(reference, second)))
        del second["jobs"]["b"]
        self.assertIn("b: only in one of the runs", scheduler.compare(reference, second))
        (self.root / "src/a.txt").write_text("b\n")
        self.assertIn("The runs used different inputs", scheduler.compare(reference, self.run_all(jobs)))


class FailureTests(Bench):
    """A run that did not prove everything never passes, and nothing outlives it."""

    def statuses(self, report):
        return {name: item["status"] for name, item in report["jobs"].items()}

    def test_refused_jobs_start_nothing(self):
        report = self.run_all([self.job("a"), self.job("a")])
        self.assertEqual(("refused", {}, [], []), (report["outcome"], report["jobs"], report["events"], self.cleaned))
        report = self.run_all([self.job("a", inputs=("src/none.txt",))])
        self.assertEqual("refused", report["outcome"])
        self.assertIn("src/none.txt does not exist", report["problems"][0])

    def test_no_jobs_are_no_pass(self):
        self.assertEqual("failed", self.run_all([])["outcome"])

    def test_failed_prerequisite_blocks_dependents_only(self):
        report = self.run_all([self.job("a", exit=2), self.job("b", depends=("a",)), self.job("c", depends=("b",)),
                               self.job("free")])
        self.assertEqual("failed", report["outcome"])
        self.assertEqual({"a": "failed", "b": "blocked", "c": "blocked", "free": "passed"}, self.statuses(report))
        self.assertEqual(["Not run, because a did not pass"], report["jobs"]["b"]["problems"])

    def test_missing_output_fails_and_a_missing_input_blocks(self):
        report = self.run_all([self.job("a", outputs=("out",)), self.job("b", depends=("a",), inputs=("out",))])
        self.assertEqual({"a": "failed", "b": "blocked"}, self.statuses(report))
        self.assertIn("Declared output out is missing", report["jobs"]["a"]["problems"])
        report = self.run_all([self.job("a", outputs=("out",), write=("out/x=1",)),
                               self.job("b", depends=("a",), inputs=("out/y",))])
        self.assertEqual({"a": "passed", "b": "blocked"}, self.statuses(report))
        self.assertIn("out/y was not made", report["jobs"]["b"]["problems"][0])

    def test_command_that_cannot_start_fails(self):
        report = self.run_all([replace(self.job("a"), command=("/no/such/program",)), self.job("b", cwd="nowhere")])
        self.assertEqual({"a": "failed", "b": "failed"}, self.statuses(report))

    def held_run(self, **options):
        """Two held jobs with a child each, one that finished before and one that waits for them."""
        jobs = [self.job("done"), self.job("a", held=True, spawn=True, depends=("done",)),
                self.job("b", held=True, spawn=True, depends=("done",)), self.job("later", depends=("a",))]
        finish = self.start(jobs, **options)
        self.arrive("a", "b")
        return finish, [pid for held in self.held.values() for pid in (held.pid, held.spawned)]

    def assert_stopped(self, report, outcome, pids):
        self.assertEqual(outcome, report["outcome"])
        self.assert_gone(*pids)
        self.assertEqual("not run", report["jobs"]["later"]["status"])
        self.assertEqual({"invalid"}, {report["jobs"][name]["status"] for name in "ab"})
        self.assertEqual(["fixture"], self.cleaned)
        last_reaped = max(order(report, ("reaped", "a"), ("reaped", "b")))
        self.assertLess(last_reaped, order(report, ("cleanup", None))[0])
        self.assertNotIn(("started", "later"), [(item["event"], item["job"]) for item in report["events"]])

    def test_timeout_stops_the_run_and_reaps_every_child(self):
        clock = Clock()
        finish, pids = self.held_run(clock=clock)
        clock.now += 1000
        report = finish()
        self.assert_stopped(report, "timeout", pids)
        self.assertEqual("passed", report["jobs"]["done"]["status"])

    def test_cancellation_stops_the_run_and_reaps_every_child(self):
        cancel = threading.Event()
        finish, pids = self.held_run(cancel=cancel)
        cancel.set()
        self.assert_stopped(finish(), "cancelled", pids)

    def test_changed_input_stops_the_run_and_voids_all_evidence(self):
        finish, pids = self.held_run()
        path = self.root / "src/a.txt"
        before = path.stat()
        path.write_text("b\n")            # The same size and modification time, as an unpacked copy may have.
        os.utime(path, ns=(before.st_atime_ns, before.st_mtime_ns))
        report = finish()
        self.assert_stopped(report, "stale", pids)
        self.assertEqual("invalid", report["jobs"]["done"]["status"])
        self.assertIn("src/a.txt changed during the run", report["problems"])

    def mixed(self, output, wrote, **fields):
        """A held reader of `src`, into which its producer has written."""
        (self.root / "src/A").mkdir()
        (self.root / "src/A/a.cs").write_text("1")
        finish = self.start([self.job("make", inputs=("src/A",), outputs=(output,), write=(f"{wrote}=1",)),
                             self.job("read", held=True, depends=("make",), inputs=("src",), **fields)])
        self.arrive("read")
        return finish

    def test_input_folder_that_also_holds_an_output_stays_watched(self):
        ignores_case = (self.root / "SRC").exists()
        for output in ("src/B/bin", "src/*/bin", "src/*/bin/**", *(["src/b/BIN"] if ignores_case else [])):
            for path in ("src/A/a.cs", "src/A/new.cs", "src/B/b.cs"):
                with self.subTest(output=output, path=path):
                    self.setUp()
                    finish = self.mixed(output, "src/B/bin/b.dll")
                    (self.root / path).write_text("2")
                    report = finish()
                    self.assertEqual(("stale", [f"{path} changed during the run"]), (report["outcome"], report["problems"]))

    def test_output_inside_an_input_folder_is_no_changed_input(self):
        finish = self.mixed("src/B/bin", "src/B/bin/b.dll")
        self.let_go("read")
        report = finish()
        self.assertEqual(("passed", []), (report["outcome"], report["problems"]))
        first = report["source"]
        (self.root / "src/A/a.cs").write_text("2")
        again = self.run_all([self.job("make", inputs=("src/A",), outputs=("src/B/bin",), write=("src/B/bin/b.dll=1",)),
                              self.job("read", depends=("make",), inputs=("src",))])
        self.assertEqual("passed", again["outcome"])
        self.assertNotEqual(first, again["source"], "The digest leaves the input out")

    def test_scratch_that_a_later_job_reads_is_watched_too(self):
        finish = self.start([self.job("make", write=("src/tmp/x=1",), resources=Resources(writes=("src/tmp",))),
                             self.job("read", held=True, depends=("make",), inputs=("src/tmp/x",))])
        self.arrive("read")
        (self.root / "src/tmp/x").write_text("2")
        self.assertEqual("stale", finish()["outcome"])

    def test_folder_that_only_a_producer_fills_needs_no_file_before(self):
        report = self.run_all([self.job("make", outputs=("out/x",), write=("out/x=1",)),
                               self.job("read", depends=("make",), inputs=("out",)),
                               self.job("lost", depends=("make",), inputs=("out/*.dll",))])
        self.assertEqual({"make": "passed", "read": "passed", "lost": "blocked"}, self.statuses(report))

    def test_new_file_that_matches_an_input_makes_the_run_stale(self):
        finish = self.start([self.job("a", held=True, inputs=("src/**",))])
        self.arrive("a")
        (self.root / "src/new.txt").write_text("")
        self.assertEqual("stale", finish()["outcome"])

    def test_changed_output_of_a_finished_job_makes_the_run_stale(self):
        finish = self.start([self.job("a", outputs=("out",), write=("out=1",)),
                             self.job("b", held=True, depends=("a",), inputs=("out",))])
        self.arrive("b")
        (self.root / "out").write_text("2")
        report = finish()
        self.assertEqual(("stale", "out changed during the run"), (report["outcome"], report["problems"][0]))

    def test_error_inside_the_scheduler_still_reaps_every_child(self):
        def observe(event):
            self.events.put(event)
            if (event["event"], event["job"]) == ("finished", "b"):
                raise KeyboardInterrupt
        finish = self.start([self.job("a", held=True, spawn=True), self.job("b", held=True)], observer=observe)
        self.arrive("a", "b")
        pids = [self.held["a"].pid, self.held["a"].spawned]
        self.let_go("b")
        with self.assertRaises(KeyboardInterrupt):
            finish()
        self.assert_gone(*pids)
        self.assertEqual(["fixture"], self.cleaned)

    def test_child_that_ignores_the_signal_is_killed(self):
        cancel = threading.Event()
        with patch.object(cleanup, "GRACE_SECONDS", 0):
            finish = self.start([self.job("a", held=True, ignore_term=True)], cancel=cancel)
            self.arrive("a")
            cancel.set()
            self.assertEqual("cancelled", finish()["outcome"])
        self.assert_gone(self.held["a"].pid)

    def test_process_left_behind_by_a_finished_job_is_reaped(self):
        finish = self.start([self.job("a", held=True, spawn=True)])
        self.arrive("a")
        left = self.held["a"].spawned
        self.let_go("a")
        self.assertEqual("passed", finish()["outcome"])
        self.assert_gone(left)

    def test_cleanup_runs_once_per_owner_and_its_failure_fails_the_run(self):
        def broken():
            raise OSError("disk")
        report = self.run_all([self.job("a", cleanup_owner="one"), self.job("b", cleanup_owner="two", depends=("a",)),
                               self.job("c", cleanup_owner="two", depends=("a",))],
                              cleanups={"one": broken, "two": lambda: self.cleaned.append("two"),
                                        "idle": lambda: self.cleaned.append("idle")})
        self.assertEqual(["two"], self.cleaned)
        self.assertEqual("failed", report["outcome"])
        self.assertIn("Cleanup by one failed", report["problems"][0])

    def test_write_that_no_job_declares_fails_the_run(self):
        good = self.run_all([self.job("a", outputs=("out",), write=("out/x=1",))], watch=("out", "other"))
        self.assertEqual("passed", good["outcome"])
        report = self.run_all([self.job("a", write=("other/x=1",))], watch=("out", "other"))
        self.assertEqual(("failed", ["other/x was written, but no job declares it"]),
                         (report["outcome"], report["problems"]))
        report = self.run_all([self.job("a", outputs=("other/*/bin",), write=("other/a/bin/x=1", "other/y=1"))],
                              watch=("other",))
        self.assertEqual(("failed", ["other/y was written, but no job declares it"]),
                         (report["outcome"], report["problems"]))

    @unittest.skipUnless(sys.platform == "darwin", "Nested builds are only observed on macOS")
    def test_test_job_that_starts_a_build_is_stopped(self):
        """The build never ends by itself, so the run can only finish once it was noticed."""
        script = "exec -a testhost /bin/bash -c '(exec -a cargo /bin/bash -c \"read -r x <$0/pipe; :\" build) ; :' " + str(self.base)
        os.mkfifo(self.base / "pipe")
        job = replace(self.job("t", kind="test", evidence=Evidence.of_cases(SUITE, [row(1)])),
                      command=("/bin/bash", "-c", script))
        report = self.run_all([job])
        self.assertIn("Started a build of its own: testhost / cargo build host", report["jobs"]["t"]["problems"])


class MachineTests(Bench):
    """Two checkouts, each with a scheduler in its own process, share one set of reservations."""

    def test_second_checkout_waits_for_the_device_and_then_gets_it(self):
        other = self.other_checkout("theirs", "--device", "android")
        self.arrive("theirs")
        finish = self.start([self.job("mine", held=True, resources=Resources(devices=("android",))),
                             self.job("free", held=True)])
        self.arrive("free")               # A job without the device does not wait.
        self.assertIn("theirs of ", self.until("waiting", "mine", "device android is reserved by")["detail"])
        self.assertNotIn(("started", "mine"), self.seen)
        self.let_go("theirs")
        self.arrive("mine")
        self.assertEqual(0, other.wait(PATIENCE))
        self.let_go("mine", "free")
        self.assertEqual("passed", finish()["outcome"])

    def test_heavy_jobs_of_two_checkouts_share_the_host(self):
        self.other_checkout("theirs")
        finish = self.start([self.job("mine", held=True)])
        self.arrive("theirs", "mine")
        self.let_go("theirs", "mine")
        self.assertEqual("passed", finish()["outcome"])

    def test_exclusive_host_waits_for_running_jobs_and_new_ones_let_it_pass(self):
        self.other_checkout("theirs")
        self.arrive("theirs")
        timed = self.start([self.job("timed", held=True, resources=Resources(host="exclusive"))])
        self.until("waiting", "timed", "host is reserved by theirs of ")
        late = self.other_checkout("late")
        self.assertIn("promised to an exclusive request", self.line(late, "waiting")["detail"])
        self.let_go("theirs")
        self.arrive("timed")
        self.assertEqual({"timed"}, set(self.held))
        self.let_go("timed")
        self.assertEqual("passed", timed()["outcome"])
        self.arrive("late")
        self.let_go("late")
        self.assertEqual(0, late.wait(PATIENCE))

    def test_job_with_unknown_resources_takes_the_whole_host(self):
        self.other_checkout("theirs")
        self.arrive("theirs")
        finish = self.start([self.job("mine", held=True, resources=None)])
        self.until("waiting", "mine", "host is reserved by theirs")
        self.let_go("theirs")
        self.arrive("mine")
        self.let_go("mine")
        self.assertEqual("passed", finish()["outcome"])

    def crash(self):
        """Kill the other scheduler, but not its job."""
        other = self.other_checkout("theirs", "--device", "android")
        self.arrive("theirs")
        other.send_signal(signal.SIGKILL)
        other.wait(PATIENCE)
        return self.held["theirs"]

    def test_crashed_holder_with_a_live_child_keeps_the_device(self):
        orphan = self.crash()
        self.addCleanup(lambda: subprocess.run(["kill", "-9", str(orphan.pid)], stderr=subprocess.DEVNULL))
        finish = self.start([self.job("mine", held=True, resources=Resources(devices=("android",)))])
        self.until("waiting", "mine", "device android is still used by a child of the crashed run theirs")
        self.assertNotIn(("started", "mine"), self.seen)
        self.let_go("theirs")             # The orphan ends, and nobody has to clean up by hand.
        self.arrive("mine")
        self.let_go("mine")
        self.assertEqual("passed", finish()["outcome"])

    def test_crashed_holder_without_a_child_frees_the_device(self):
        orphan = self.crash()
        orphan.go()
        self.assert_gone(orphan.pid)
        self.assertTrue(list(self.reserve.glob("device-android-*.holders/*.json")))
        report = self.run_all([self.job("mine", resources=Resources(devices=("android",)))])
        self.assertEqual("passed", report["outcome"])
        self.assertEqual([], list(self.reserve.glob("*.holders/*")))

    def test_folder_of_a_killed_scheduler_stays_in_the_test_folder(self):
        orphan = self.crash()
        self.assertEqual(1, len(list(self.temp.glob("ravia-jobs-*"))))
        orphan.go()
        self.assert_gone(orphan.pid)

    def left_behind(self, mode="exclusive", **owner):
        """The record of a crashed run whose child is a group that this test controls."""
        import reservations
        child = subprocess.Popen(["/bin/sh", "-c", "sleep 3600 & echo $!; read -r end"], stdin=subprocess.PIPE,
                                 stdout=subprocess.PIPE, text=True, start_new_session=True)

        def stop():
            try:
                os.killpg(child.pid, signal.SIGKILL)
            except ProcessLookupError:
                pass
            child.wait()
            child.stdin.close()
            child.stdout.close()
        self.addCleanup(stop)
        helper = int(child.stdout.readline())
        gone = subprocess.Popen(["true"])
        gone.wait()
        folder = self.reserve / f"{reservations.slug('device x')}.holders"
        folder.mkdir(parents=True)
        (folder / "left.json").write_text(json.dumps({
            "job": "theirs", "checkout": "/other", "mode": mode, "child": reservations.process_record(child.pid),
            "owner": {"pid": gone.pid, "started": "Thu Jan  1 00:00:00 1970", **owner}}))
        return child, helper

    def ask(self, mode="exclusive"):
        import reservations
        request = reservations.Reservations(self.reserve, self.root).request("mine", {"device x": mode})
        self.addCleanup(request.release)
        return request

    def test_helper_of_a_crashed_run_keeps_the_device_after_its_job_ended(self):
        child, helper = self.left_behind()
        child.stdin.close()
        child.wait(PATIENCE)
        self.assertIsNone(cleanup.started(child.pid))
        request = self.ask()
        self.assertFalse(request.attempt())
        self.assertIn("still used by a child of the crashed run theirs", request.reason)
        os.kill(helper, signal.SIGKILL)
        self.assert_gone(helper)
        self.assertTrue(request.attempt())
        self.assertEqual(["device x"], request.recovered)

    def test_reused_number_of_a_crashed_scheduler_is_no_live_holder(self):
        self.left_behind(pid=os.getpid())  # Alive, but another process than the one recorded.
        request = self.ask()
        self.assertFalse(request.attempt())
        self.assertIn("still used by a child of the crashed run theirs", request.reason)

    def test_only_two_shared_holds_survive_a_crash_side_by_side(self):
        for theirs, mine, together in (("exclusive", "shared", False), ("shared", "exclusive", False),
                                       ("shared", "shared", True)):
            with self.subTest(theirs=theirs, mine=mine):
                self.setUp()
                self.left_behind(theirs)
                self.assertEqual(together, self.ask(mine).attempt())

    def test_reused_process_number_does_not_keep_the_device(self):
        import reservations
        space = reservations.Reservations(self.reserve, self.root)
        self.assertFalse(reservations.group_in_use({"pid": os.getpid(), "started": "Thu Jan  1 00:00:00 1970"}))
        request = space.request("a", {"device x": "exclusive"})
        self.assertTrue(request.attempt())
        second = space.request("b", {"device x": "exclusive"})
        self.assertFalse(second.attempt())
        request.release()
        self.assertTrue(second.attempt())
        second.release()

    def test_unreadable_record_blocks_and_names_the_file(self):
        import reservations
        space = reservations.Reservations(self.reserve, self.root)
        folder = self.reserve / f"{reservations.slug('device x')}.holders"
        folder.mkdir()
        (folder / "bad.json").write_text("{")
        request = space.request("a", {"device x": "exclusive"})
        self.assertFalse(request.attempt())
        self.assertIn("bad.json", request.reason)
        request.release()

    def test_wait_for_another_checkout_is_bounded(self):
        clock = Clock()
        self.other_checkout("theirs", "--device", "android")
        self.arrive("theirs")
        finish = self.start([self.job("mine", resources=Resources(devices=("android",))),
                             self.job("after", depends=("mine",))], clock=clock, wait_limit=60)
        self.until("waiting", "mine")
        clock.now += 60
        report = finish()
        self.assertEqual({"mine": "failed", "after": "blocked"},
                         {name: item["status"] for name, item in report["jobs"].items()})
        self.assertIn("Waited longer than 60 s: device android is reserved", report["jobs"]["mine"]["problems"][0])
        self.let_go("theirs")

    def test_job_does_nothing_when_the_scheduler_dies_before_recording_it(self):
        ran = self.base / "ran"
        process = subprocess.run(["/bin/sh", "-c", scheduler.GATE, "job", "touch", str(ran)], input=b"")
        self.assertNotEqual(0, process.returncode)
        self.assertFalse(ran.exists())


class PrototypeTests(unittest.TestCase):
    def test_no_gate_uses_the_scheduler_yet(self):
        """Step 1.5 stays a prototype in W3. W4 removes this test when it connects the scheduler."""
        for name in ("runner.py", "planner.py", "choice.py", "boundaries.py", "coverage.py", "cleanup.py",
                     "../../Makefile"):
            text = (TOOLS / name).read_text(encoding="utf-8")
            self.assertIsNone(re.search(r"^\s*(?:import|from) (?:scheduler|jobs|reservations)\b|scheduler\.py", text, re.M),
                              name)


if __name__ == "__main__":
    unittest.main()
