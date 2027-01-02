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
import live_schedule
import processes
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

    def test_input_that_is_also_output_is_refused_cleanly_in_validate(self):
        """Auditor Minor 5 / Condition 3: never fail later with a misleading 'Declared output is missing'."""
        self.assert_refused(
            "a: writes src/a.txt, which overwrites its own input src/a.txt",
            make_job("a", inputs=("src/a.txt",), outputs=("src/a.txt",)),
        )
        self.assert_refused(
            "a: writes src, which overwrites its own input src/a.txt",
            make_job("a", inputs=("src/a.txt",), outputs=("src",)),
        )
        self.assert_refused(
            "a: writes src/a.txt, which overwrites its own input src/a.txt",
            make_job("a", inputs=("src/a.txt",), resources=Resources(writes=("src/a.txt",))),
        )
        # Writing to a subfolder INSIDE an input folder is distinct and allowed (e.g. project dir -> bin/Debug).
        self.assertEqual([], self.problems(make_job("a", inputs=("src",), outputs=("src/bin",))))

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


class PreW7PolicyGuardTests(unittest.TestCase):
    """Condition 3: live scheduling is opt-in until W7; default CI/Make gates remain unchanged."""

    def test_default_gates_and_makefile_do_not_invoke_scheduler_before_w7(self):
        for name in ("planner.py", "choice.py", "boundaries.py", "coverage.py", "cleanup.py"):
            text = (TOOLS / name).read_text(encoding="utf-8")
            self.assertIsNone(
                re.search(r"^\s*(?:import|from) (?:scheduler|jobs|reservations|live_schedule)\b", text, re.M),
                name,
            )
        makefile = (TOOLS / "../../Makefile").read_text(encoding="utf-8")
        self.assertNotIn("scheduler.py", makefile)
        # Default gates must stay sequential before W7 (opt-in schedule-trial / sample-pilot targets are separate).
        for target in ("ci", "fmt-check", "lint", "test", "coverage", "quick", "affected", "aot-check", "aot-check-mobile"):
            m = re.search(rf"^{re.escape(target)}:[^\n]*(?:\n\t[^\n]*)*", makefile, re.M)
            self.assertIsNotNone(m, f"Missing Makefile target {target}")
            self.assertNotIn("live_schedule.py", m.group(0), target)
            self.assertNotIn("sample_pilot.py", m.group(0), target)
            self.assertNotIn("--schedule", m.group(0), target)
        # M5: opt-in locked Make targets for engine_probe, live_schedule, and sample_pilot sit in RUST_GATES.
        gates_line = re.search(r"^RUST_GATES\s*:=\s*(.+)$", makefile, re.M)
        self.assertIsNotNone(gates_line)
        for opt_in in ("engine-probe", "schedule-trial", "sample-pilot"):
            self.assertIn(opt_in, gates_line.group(1).split())
        self.assertRegex(
            makefile,
            re.compile(r"^ci:\s+check-boundaries\s+fmt-check\s+lint\s+model-tool-test\s+coverage\b", re.M),
        )

    def test_live_scheduler_is_opt_in_and_callable(self):
        runner_text = (TOOLS / "runner.py").read_text(encoding="utf-8")
        self.assertIn("--schedule", runner_text)
        self.assertIn("schedule=False", runner_text)
        self.assertTrue(callable(live_schedule.build_suite_dag))
        self.assertTrue(callable(live_schedule.plan_to_jobs))
        self.assertTrue(callable(live_schedule.submit_jobs))
        self.assertTrue(callable(live_schedule.run_trial))


class Condition3HardeningTests(Bench):
    """Tests for Condition 3: input==output, poll-efficient changed(), peak RSS, Linux /proc & unsupported OS."""

    def test_input_equals_output_is_refused_before_launch_never_missing_output(self):
        report = self.run_all([self.job("a", inputs=("src/a.txt",), outputs=("src/a.txt",))])
        self.assertEqual("refused", report["outcome"])
        self.assertTrue(any("overwrites its own input src/a.txt" in p for p in report["problems"]), report["problems"])
        self.assertFalse(any("is missing" in p for p in report["problems"]), report["problems"])

    def test_output_subfolder_inside_own_input_folder_succeeds(self):
        report = self.run_all([self.job("a", inputs=("src",), outputs=("src/bin",), write=("src/bin/out.dll=ok",))])
        self.assertEqual("passed", report["outcome"], report["problems"])
        self.assertIn("src/bin", report["jobs"]["a"]["outputs"])

    def test_changed_does_not_reread_or_rewalk_unchanged_inputs_during_polling(self):
        finish = self.start([self.job("a", held=True, inputs=("src",))], poll=0.01)
        self.arrive("a")
        # Let at least ~15 poll ticks elapse while `a` is held.
        import time
        time.sleep(0.20)
        self.let_go("a")
        report = finish()
        self.assertEqual("passed", report["outcome"], report["problems"])
        metrics = report["poll_metrics"]
        # Expect only 2 walks (start snapshot + final full=True check) and 2 content reads (1 file x start+end).
        self.assertLessEqual(metrics["walks"], 2, f"Expected no per-poll re-walks, got {metrics}")
        self.assertLessEqual(metrics["content_reads"], 2, f"Expected no per-poll content reads, got {metrics}")
        self.assertGreaterEqual(metrics["stat_checks"], 5, f"Expected fast stat checks during polling, got {metrics}")

    def watching(self):
        """A scheduler that watches `src`, and a patch that puts a file into it right after the next walk listed it."""
        (self.root / "src/B").mkdir()
        (self.base / "filled").mkdir()
        (self.base / "filled/new.cs").write_text("1")
        watching = self.scheduler([])
        watching.sources, watching.written = {"src"}, []
        walk = watching.files

        def walk_then_write(path):
            found = walk(path)
            if (self.base / "filled").exists():  # Another folder, so its stats differ however coarse the clock is.
                (self.root / "src/B").rename(self.base / "empty")
                (self.base / "filled").rename(self.root / "src/B")
            return found
        return watching, patch.object(watching, "files", side_effect=walk_then_write)

    def test_file_that_appears_after_the_first_walk_is_seen_by_the_next_poll(self):
        watching, late_write = self.watching()
        with late_write:
            watching._capture_expected("src")
        self.assertEqual("src/B/new.cs changed during the run", watching.changed())

    def test_file_that_appears_after_the_walk_of_a_poll_is_seen_by_the_next_poll(self):
        watching, late_write = self.watching()
        watching._capture_expected("src")
        self.assertIsNone(watching.changed())
        self.assertEqual(1, watching.poll_metrics["walks"])
        watching.watched_dirs["src"]["src"] = None  # As after a write into a folder that no input covers.
        with late_write:
            self.assertIsNone(watching.changed())
        self.assertEqual("src/B/new.cs changed during the run", watching.changed())
        self.assertEqual(3, watching.poll_metrics["walks"])

    def test_preserved_mtime_edit_caught_even_if_stat_metadata_is_unchanged(self):
        """Even on a hypothetical filesystem where stat() stays identical, end-of-run content verification catches it."""
        path = self.root / "src/a.txt"
        frozen_stat = scheduler._stat_tuple(path)
        real_stat = scheduler._stat_tuple

        def spoofed_stat(target):
            if Path(target).resolve() == path.resolve():
                return frozen_stat
            return real_stat(target)

        with patch.object(scheduler, "_stat_tuple", side_effect=spoofed_stat):
            finish = self.start([self.job("a", held=True, inputs=("src/a.txt",))], poll=0.01)
            self.arrive("a")
            before = path.stat()
            path.write_text("z\n")
            os.utime(path, ns=(before.st_atime_ns, before.st_mtime_ns))
            self.let_go("a")
            report = finish()
        self.assertEqual("stale", report["outcome"])
        self.assertEqual("invalid", report["jobs"]["a"]["status"])
        self.assertIn("src/a.txt changed during the run", report["problems"])

    def test_peak_rss_is_measured_per_job_and_for_run(self):
        finish = self.start([self.job("a", held=True), self.job("b", held=True)], poll=0.01)
        self.arrive("a", "b")
        import time
        time.sleep(0.12)
        self.let_go("a", "b")
        report = finish()
        self.assertEqual("passed", report["outcome"], report["problems"])
        self.assertIsNotNone(report["peak_rss_bytes"])
        self.assertGreater(report["peak_rss_bytes"], 0)
        self.assertGreater(report["max_job_peak_rss_bytes"], 0)
        for name in ("a", "b"):
            self.assertGreater(report["jobs"][name]["peak_rss_bytes"], 0)
        self.assertIn("process_monitoring", report)
        self.assertEqual(sys.platform, report["process_monitoring"]["platform"])

    def test_linux_proc_group_parses_nested_builds_and_rss(self):
        with tempfile.TemporaryDirectory(prefix="ravia-dx2-w4-b-proc-") as tmp:
            proc_root = Path(tmp)
            # Process 100 (testhost, pgrp=100, rss=500 pages) -> child 101 (dotnet build, pgrp=100, rss=1500 pages)
            # Process 200 (unrelated pgrp=200, rss=9999 pages -> ignored)
            def make_entry(pid, comm, ppid, pgrp, rss_pages, cmdline):
                d = proc_root / str(pid)
                d.mkdir()
                # Fields after '(comm)': 0=state, 1=ppid, 2=pgrp, 3=session, 4..20 (17 fields), 21=rss (field 24).
                rest = ["0"] * 17 + [str(rss_pages)] + ["0"] * 5
                (d / "stat").write_text(f"{pid} ({comm}) S {ppid} {pgrp} {pgrp} " + " ".join(rest))
                (d / "cmdline").write_bytes(b"\x00".join(part.encode() for part in cmdline) + b"\x00")

            make_entry(100, "dotnet (host)", 1, 100, 500, ["/usr/bin/dotnet", "/app/testhost.dll"])
            make_entry(101, "dotnet", 100, 100, 1500, ["/usr/bin/dotnet", "build", "App.csproj"])
            make_entry(200, "cargo", 1, 200, 9999, ["/usr/bin/cargo", "build"])

            rows, rss_bytes = processes.read_proc_group(100, proc_root=proc_root, page_size=4096)
            self.assertEqual((500 + 1500) * 4096, rss_bytes)
            self.assertEqual({"101": "testhost / dotnet build"}, processes.classify(rows))

    def test_unsupported_platform_reports_explicit_capability_instead_of_silent_zero(self):
        caps = processes.capabilities("win32")
        self.assertFalse(caps["nested_build_detection"])
        self.assertFalse(caps["rss_measurement"])
        self.assertEqual("unsupported", caps["method"])
        self.assertTrue(caps["limitations"])
        tracker = processes.NestedBuilds(platform_name="win32")
        self.assertIsNone(tracker.observe(os.getpid()))
        summary = tracker.summary()
        self.assertFalse(summary["supported"])
        self.assertIsNone(summary["peak_rss_bytes"])
        self.assertEqual("unsupported", summary["capabilities"]["method"])


class CoverageAndLiveScheduleTests(Bench):
    """Coverage extraction, attachment-mirror exclusion, reconciliation, and live DAG construction."""

    COBERTURA_TEMPLATE = """<?xml version="1.0" encoding="utf-8"?>
<coverage>
  <sources><source>{root}</source></sources>
  <packages>
    <package name="Ravia.Maps">
      <classes>
        <class name="Proj" filename="src/Ravia.Maps/WebMercatorProjection.cs">
          <lines>
            <line number="10" hits="{h1}" />
            <line number="11" hits="{h2}" />
          </lines>
        </class>
      </classes>
    </package>
  </packages>
</coverage>
"""

    def _write_cov(self, folder, rel, h1=1, h2=0):
        target = folder / rel
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(self.COBERTURA_TEMPLATE.format(root=self.root, h1=h1, h2=h2), encoding="utf-8")
        return target

    def test_read_coverage_excludes_attachment_mirrors_and_rejects_duplicates_or_empty(self):
        res = self.base / "cov-ok"
        self._write_cov(res, "guid-1/coverage.cobertura.xml", h1=1, h2=1)
        # Attachment mirror alongside canonical report is ignored cleanly.
        self._write_cov(res, "run/In/HOST/coverage.cobertura.xml", h1=1, h2=1)
        lines, problems = model.read_coverage(res, began=0, repo_root=self.root)
        self.assertEqual([], problems)
        self.assertEqual({"Ravia.Maps": [
            "src/Ravia.Maps/WebMercatorProjection.cs:10",
            "src/Ravia.Maps/WebMercatorProjection.cs:11",
        ]}, lines)

        # Mirror-only folder has 0 canonical reports -> rejected.
        mirror_only = self.base / "cov-mirror"
        self._write_cov(mirror_only, "run/In/HOST/coverage.cobertura.xml", h1=1, h2=1)
        _, probs = model.read_coverage(mirror_only, began=0, repo_root=self.root)
        self.assertTrue(any("found 0" in p for p in probs), probs)

        # Two canonical reports -> rejected.
        dup = self.base / "cov-dup"
        self._write_cov(dup, "g1/coverage.cobertura.xml", h1=1, h2=1)
        self._write_cov(dup, "g2/coverage.cobertura.xml", h1=1, h2=1)
        _, probs = model.read_coverage(dup, began=0, repo_root=self.root)
        self.assertTrue(any("found 2" in p for p in probs), probs)

        # Zero-hit report -> rejected.
        zero = self.base / "cov-zero"
        self._write_cov(zero, "g1/coverage.cobertura.xml", h1=0, h2=0)
        _, probs = model.read_coverage(zero, began=0, repo_root=self.root)
        self.assertTrue(any("Zero covered lines" in p for p in probs), probs)

    def test_reconcile_runs_rejects_theory_row_swap_and_coverage_line_drift(self):
        (self.base / "t.xml").write_text(trx(row(1), row(2)))
        (self.base / "cov.xml").write_text(self.COBERTURA_TEMPLATE.format(root=self.root, h1=1, h2=1))
        jobs = [self.job(
            "t", kind="test",
            report=(f"{self.base}/t.xml=a.trx", f"{self.base}/cov.xml=g1/coverage.cobertura.xml"),
            evidence=Evidence.of_cases(SUITE, [row(1), row(2)], coverage=True),
        )]
        ref = self.run_all(jobs, workers=1, proven=())
        cand = self.run_all(jobs, workers=2)
        self.assertEqual("passed", ref["outcome"], ref["problems"])
        self.assertEqual("passed", cand["outcome"], cand["problems"])
        rec = live_schedule.reconcile_runs(ref, cand)
        self.assertTrue(rec["ok"], rec)
        self.assertEqual(2, rec["total_cases"])
        self.assertEqual(1, rec["coverage_assemblies"])

        # Equal-total-count theory-row swap must fail reconciliation.
        swapped = {**cand, "jobs": {**cand["jobs"], "t": {**cand["jobs"]["t"], "cases": Counter({row(1): 2})}}}
        rec_swap = live_schedule.reconcile_runs(ref, swapped)
        self.assertFalse(rec_swap["ok"])
        self.assertTrue(any("Duplicate case" in p for p in rec_swap["problems"]), rec_swap["problems"])
        self.assertTrue(any("Missing case" in p for p in rec_swap["problems"]), rec_swap["problems"])

        # Lost covered line must fail reconciliation.
        lost_cov = {
            **cand,
            "coverage_lines": {"Ravia.Maps": ["src/Ravia.Maps/WebMercatorProjection.cs:10"]},
            "jobs": {**cand["jobs"], "t": {
                **cand["jobs"]["t"],
                "coverage_lines": {"Ravia.Maps": ["src/Ravia.Maps/WebMercatorProjection.cs:10"]},
            }},
        }
        rec_cov = live_schedule.reconcile_runs(ref, lost_cov)
        self.assertFalse(rec_cov["ok"])
        self.assertTrue(any("coverage lines" in p or "lost" in p for p in rec_cov["problems"]), rec_cov["problems"])

    def test_build_suite_dag_validates_deduplicates_builds_and_differentiates_flavors(self):
        repo_root = TOOLS.parents[1]
        dag_plain = live_schedule.build_suite_dag(
            repo_root, ["maps", "maplibre", "runtime", "controls"], instrumented=False, msbuild_nodes=1,
        )
        dag_inst = live_schedule.build_suite_dag(
            repo_root, ["maps", "maplibre", "runtime", "controls"], instrumented=True, msbuild_nodes=1,
        )
        limits = live_schedule._default_limits(workers=3, msbuild_nodes=1)
        cleanups = {live_schedule.CLEANUP_OWNER: lambda: None}
        self.assertEqual([], model.validate(dag_plain, limits, cleanups, root=repo_root))
        self.assertEqual([], model.validate(dag_inst, limits, cleanups, root=repo_root))

        by_id = {j.id: j for j in dag_plain}
        # Shared libraries are built ONCE across all 4 suites.
        self.assertIn("build.Ravia", by_id)
        self.assertIn("build.Ravia.Bridge", by_id)
        self.assertIn("build.Ravia.Maps", by_id)
        self.assertEqual(1, sum(1 for j in dag_plain if j.configuration.project == "src/Ravia/Ravia.csproj"))
        # Test jobs depend ONLY on their own build job (no global barrier) and use --no-build --no-restore.
        for ck, bname in (
            ("test.maps", "build.Ravia.Maps.Tests"),
            ("test.maplibre", "build.Ravia.MapLibre.Tests"),
            ("test.runtime", "build.Ravia.Runtime.Tests"),
            ("test.controls", "build.Ravia.Controls.Tests"),
        ):
            job = by_id[ck]
            self.assertEqual((bname,), job.depends)
            self.assertIn("--no-build", job.command)
            self.assertIn("--no-restore", job.command)
            self.assertIn("{job_results}", job.command)
            self.assertEqual(0, job.resources.nested_workers)

        # Ordinary vs instrumented flavors have distinct Configuration keys.
        inst_by_id = {j.id: j for j in dag_inst}
        self.assertNotEqual(by_id["test.maps"].configuration, inst_by_id["test.maps"].configuration)
        self.assertEqual("ordinary", by_id["test.maps"].configuration.flavor)
        self.assertEqual("instrumented", inst_by_id["test.maps"].configuration.flavor)
        self.assertTrue(inst_by_id["test.maps"].evidence.coverage)
        self.assertIn("_test_instrumented", inst_by_id["test.maps"].command)
        self.assertIn("{job_tmp}", inst_by_id["test.maps"].command)
        self.assertIn("{job_results}", inst_by_id["test.maps"].command)

    def test_submit_jobs_integration_point_for_external_callers(self):
        """Verifies the shared submit_jobs() contract used by Lane C's sample_pilot.py."""
        jobs = [
            self.job("sample.build", outputs=("out",), write=("out/app=1",), job_class="sample-build"),
            self.job("sample.smoke", depends=("sample.build",), inputs=("out",),
                     resources=Resources(host="exclusive"), job_class="sample-smoke"),
        ]
        report = live_schedule.submit_jobs(
            self.root, jobs,
            limits=Limits(workers=2, cores=4, memory_mb=4096, nested_workers=1),
            proven=("sample-build",),
            cleanups={"fixture": lambda: None},
            reserve_dir=self.reserve,
        )
        self.assertEqual("passed", report["outcome"], report["problems"])
        self.assertEqual(set(), scheduler.overlaps(report))
        serialized = live_schedule.serialize_report(report)
        self.assertIsInstance(json.dumps(serialized), str)

    def test_plan_to_jobs_keeps_native_layer_sequential_watches_crate_dir_and_wires_prep_deps(self):
        import changes
        import graph
        import planner
        repo_root = TOOLS.parents[1]
        manifest = planner.load_manifest(repo_root)
        g = graph.build(graph.work_tree(repo_root), manifest)

        def make_plan(path):
            base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="test", source="fixture")
            snap = changes.Snapshot(base, fingerprint="f" * 64)
            snap.add(path, "unstaged: modified")
            return planner.compose(snap, g, g, manifest)

        # 1. Native contract edit hitting multiple test.native.* suites: MUST NOT enable native-layer-test overlap,
        # must keep test.native.* on sequential unclassified fallback, and must watch full crate source dirs.
        self.assertNotIn("native-layer-test", live_schedule.DEFAULT_PROVEN)
        native_plan = make_plan("native/ravia_frame/src/text_request.rs")
        native_jobs = live_schedule.plan_to_jobs(repo_root, native_plan, manifest, mode="affected")
        native_by_id = {j.id: j for j in native_jobs}
        for ck, crate_dir in (("test.native.frame", "native/ravia_frame"), ("test.native.layout", "native/ravia_layout")):
            self.assertIn(ck, native_by_id)
            job = native_by_id[ck]
            self.assertEqual("unclassified", job.job_class)
            self.assertIsNotNone(job.resources)
            self.assertIn("native/target", job.resources.writes)
            self.assertIn(crate_dir, job.inputs)

        # 2. Managed edit producing fmt.managed: plan_to_jobs must wire prep.compiler dependency unconditionally.
        cs_plan = make_plan("src/Ravia.Maps/WebMercatorProjection.cs")
        cs_jobs = live_schedule.plan_to_jobs(repo_root, cs_plan, manifest, mode="quick")
        cs_by_id = {j.id: j for j in cs_jobs}
        self.assertIn("fmt.managed:Ravia.Maps", cs_by_id)
        self.assertIn("prep.compiler", cs_by_id)
        self.assertIn("prep.compiler", cs_by_id["fmt.managed:Ravia.Maps"].depends)

    def test_verify_scheduled_results_handles_3tuple_cases_and_large_cargo_package_logs(self):
        # M1-R2a: filtered managed suite with 3-tuple (assembly, method, case_identity) Counter keys.
        run_items = [{
            "check": "test.maps",
            "command": ["dotnet", "test", "tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj",
                        "--filter", "FullyQualifiedName~ProjectionTests"],
            "filter": "FullyQualifiedName~ProjectionTests",
        }]
        ok_report = {
            "outcome": "passed",
            "problems": [],
            "jobs": {
                "test.maps": {
                    "status": "passed",
                    "problems": [],
                    "cases": Counter({
                        ("Ravia.Maps.Tests", "Ravia.Maps.Tests.ProjectionTests.WrapsLongitude",
                         "Ravia.Maps.Tests.ProjectionTests.WrapsLongitude(180)"): 1,
                    }),
                },
            },
        }
        self.assertEqual([], live_schedule.verify_scheduled_results(ok_report, run_items))
        self.assertEqual("passed", ok_report["outcome"])

        widened_report = {
            "outcome": "passed",
            "problems": [],
            "jobs": {
                "test.maps": {
                    "status": "passed",
                    "problems": [],
                    "cases": Counter({
                        ("Ravia.Maps.Tests", "Ravia.Maps.Tests.ProjectionTests.WrapsLongitude", "id1"): 1,
                        ("Ravia.Maps.Tests", "Ravia.Maps.Tests.UnrelatedTileTests.LoadsTile", "id2"): 1,
                    }),
                },
            },
        }
        problems = live_schedule.verify_scheduled_results(widened_report, run_items)
        self.assertTrue(problems)
        self.assertEqual("failed", widened_report["outcome"])
        self.assertEqual("failed", widened_report["jobs"]["test.maps"]["status"])

        # M1-R2b: >4 KB cargo-package log passes via full_log even though truncated log[-2000:] drops headers.
        test_names = [f"tests::case_{i:02d}_layout_contract_parity_check" for i in range(55)]
        full_log = "\n".join([
            "[native-layer] crate=ravia_frame features=default target=lib",
            *(f"[native-layer-discovered] {n}" for n in test_names),
            "     Running unittests src/lib.rs (target/debug/deps/ravia_frame-deadbeef)",
            f"running {len(test_names)} tests",
            *(f"test {n} ... ok" for n in test_names),
            f"test result: ok. {len(test_names)} passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.01s",
        ]) + "\n"
        self.assertGreater(len(full_log), 4000)
        cargo_items = [{
            "check": "test.native.frame",
            "command": ["make", "test-native-layer", "CRATE=ravia_frame"],
            "filter": None,
        }]
        cargo_ok = {
            "outcome": "passed",
            "problems": [],
            "jobs": {
                "test.native.frame": {
                    "status": "passed",
                    "problems": [],
                    "exit": 0,
                    "log": full_log[-2000:],
                    "full_log": full_log,
                },
            },
        }
        self.assertEqual([], live_schedule.verify_scheduled_results(cargo_ok, cargo_items))
        self.assertEqual("passed", cargo_ok["outcome"])
        serialized = live_schedule.serialize_report(cargo_ok)
        self.assertNotIn("full_log", serialized["jobs"]["test.native.frame"])

        # Negative control: missing metadata / 0-case cargo-package log fails.
        cargo_bad = {
            "outcome": "passed",
            "problems": [],
            "jobs": {
                "test.native.frame": {
                    "status": "passed",
                    "problems": [],
                    "exit": 0,
                    "log": "test result: ok. 0 passed; 0 failed; 0 ignored",
                    "full_log": "test result: ok. 0 passed; 0 failed; 0 ignored",
                },
            },
        }
        bad_problems = live_schedule.verify_scheduled_results(cargo_bad, cargo_items)
        self.assertTrue(bad_problems)
        self.assertEqual("failed", cargo_bad["outcome"])

    def test_m1_cycle_refused_by_scheduler_run_without_recursion_error(self):
        report = self.run_all([
            self.job("a", depends=("b",)),
            self.job("b", depends=("a",)),
        ])
        self.assertEqual("refused", report["outcome"])
        self.assertEqual(0.0, report["longest_chain_seconds"])
        self.assertTrue(any("cycle" in p.lower() for p in report["problems"]), report["problems"])

    def test_m2_plan_run_rejects_zero_test_native_job(self):
        import planner
        repo_root = TOOLS.parents[1]
        manifest = planner.load_manifest(repo_root)
        fake_plan = {
            "mode": "affected",
            "changed": ["native/ravia_layout/src/direction.rs"],
            "checks": [{
                "check": "test.native.layout",
                "command": ["make", "test-native-layer", "CRATE=ravia_layout"],
                "filter": None,
                "configuration": "Debug",
            }],
        }
        fake_report = {
            "outcome": "passed", "problems": [], "wall_seconds": 0.1,
            "jobs": {
                "test.native.layout": {
                    "status": "passed", "problems": [], "exit": 0,
                    "log": "test result: ok. 0 passed; 0 failed",
                    "full_log": "test result: ok. 0 passed; 0 failed",
                },
            },
        }
        with patch.object(planner, "plan", return_value=fake_plan), \
                patch.object(planner, "load_manifest", return_value=manifest), \
                patch.object(live_schedule, "require_worktree_lock", return_value=None), \
                patch.object(live_schedule, "submit_jobs", return_value=fake_report):
            rc = live_schedule.main(["plan-run", "--root", str(repo_root), "--workers", "1"])
        self.assertEqual(1, rc)

    def test_m3_runner_schedule_enforces_unchecked_incomplete_and_post_plan_stale(self):
        import runner
        repo_root = TOOLS.parents[1]
        base_plan = {
            "mode": "affected",
            "stale": False,
            "source": "f" * 64,
            "baseline": {"sha": "a" * 40, "source": "explicit"},
            "changed": ["src/Ravia.Maps/WebMercatorProjection.cs"],
            "checks": [{
                "check": "test.maps",
                "command": ["dotnet", "test", "tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj"],
                "filter": None,
                "configuration": "Debug",
                "depends": [],
                "builds": [],
            }],
            "prerequisites": [],
            "excluded": [],
            "integration": [],
            "integration_extras": [],
            "problems": [],
        }
        manifest = live_schedule.planner.load_manifest(repo_root)
        fake_sched = {
            "outcome": "passed", "problems": [], "wall_seconds": 0.5,
            "jobs": {
                "test.maps": {
                    "status": "passed", "problems": [], "exit": 0, "began": 1.0, "ended": 1.5,
                    "cases": Counter({("Ravia.Maps.Tests", "Ravia.Maps.Tests.T.M", "id"): 1}),
                    "native_flavor": {"flavor": "ManagedOnly", "mode": "ManagedOnly", "library": None,
                                      "sha256": None, "verified_by": "absent+stamp", "problems": []},
                },
            },
        }
        same_snap = runner.changes.Snapshot(runner.changes.Baseline(sha="a" * 40, head="b" * 40, branch="main", source="t"), fingerprint="f" * 64)
        drift_snap = runner.changes.Snapshot(runner.changes.Baseline(sha="a" * 40, head="b" * 40, branch="main", source="t"), fingerprint="9" * 64)
        saved_reports = []
        with patch.object(runner.planner, "plan", return_value=base_plan), \
                patch.object(runner.planner, "load_manifest", return_value=manifest), \
                patch.object(runner, "owned", return_value=True), \
                patch.object(runner, "missing_tools", return_value=[]), \
                patch.object(runner, "write", side_effect=lambda _r, rep: (saved_reports.append(rep), str(self.root / "r.json"))[1]), \
                patch.object(runner.choice, "uncompiled", return_value=["samples/Ravia.Samples.M6b.PtEngineSmoke/Program.cs"]), \
                patch.object(runner.changes, "collect", return_value=same_snap), \
                patch.object(live_schedule, "submit_jobs", return_value=fake_sched):
            code = runner.start(repo_root, "affected", schedule=True, workers=2)
        self.assertEqual(1, code, "Unchecked item must make scheduled run incomplete (exit 1)")
        self.assertEqual("incomplete", saved_reports[-1]["result"])
        self.assertEqual(1, len(saved_reports[-1]["checks"]))

        # Post-plan fingerprint drift must produce exit 3 (stale).
        with patch.object(runner.planner, "plan", return_value=base_plan), \
                patch.object(runner.planner, "load_manifest", return_value=manifest), \
                patch.object(runner, "owned", return_value=True), \
                patch.object(runner, "missing_tools", return_value=[]), \
                patch.object(runner, "write", side_effect=lambda _r, rep: (saved_reports.append(rep), str(self.root / "r.json"))[1]), \
                patch.object(runner.choice, "uncompiled", return_value=[]), \
                patch.object(runner.changes, "collect", return_value=drift_snap), \
                patch.object(live_schedule, "submit_jobs", return_value=fake_sched):
            stale_code = runner.start(repo_root, "affected", schedule=True, workers=2)
        self.assertEqual(3, stale_code, "Post-plan workspace edit must make scheduled run stale (exit 3)")
        self.assertEqual("stale", saved_reports[-1]["result"])

    def test_m4_m5_m9_m10_l1_watch_lock_proven_subset_warmup_and_worker_order(self):
        repo_root = TOOLS.parents[1]
        # M4: default watch catches undeclared writes inside watched project bin/obj.
        (self.root / "src/A/bin").mkdir(parents=True)
        job = self.job(
            "build.A",
            inputs=("src/a.txt",),
            outputs=("out",),
            write=("out/ok=1", "src/A/bin/undeclared.dll=bad"),
            configuration=Configuration("src/A/A.csproj", "Debug"),
        )
        rep = live_schedule.submit_jobs(
            self.root, [job],
            limits=Limits(workers=1, cores=2, memory_mb=512, nested_workers=0),
            cleanups={"fixture": lambda: None},
            reserve_dir=self.reserve,
        )
        self.assertEqual("failed", rep["outcome"])
        self.assertTrue(any("undeclared.dll" in p and "no job declares it" in p for p in rep["problems"]), rep["problems"])

        # M5: live_schedule CLI refuses to build without worktree lock.
        env_backup = os.environ.pop("RAVIA_RUN_ID", None)
        try:
            self.assertEqual(1, live_schedule.main(["run", "--root", str(repo_root), "--suites", "maps"]))
            self.assertEqual(1, live_schedule.main(["trial", "--root", str(repo_root), "--suites", "maps"]))
        finally:
            if env_backup is not None:
                os.environ["RAVIA_RUN_ID"] = env_backup

        # M9: untrialed isolated suites are NOT in PROVEN_ISOLATED_SUITES and get untrialed classes.
        self.assertEqual(
            frozenset({"test.maps", "test.maplibre", "test.runtime", "test.controls"}),
            live_schedule.PROVEN_ISOLATED_SUITES,
        )
        dag_untrialed = live_schedule.build_suite_dag(repo_root, ["compiler", "web"], instrumented=False)
        by_id = {j.id: j for j in dag_untrialed}
        self.assertEqual("managed-untrialed-test", by_id["test.compiler"].job_class)
        self.assertEqual("managed-untrialed-test", by_id["test.web"].job_class)
        self.assertNotIn(by_id["test.compiler"].job_class, live_schedule.DEFAULT_PROVEN)

        # M10 + L1: run_trial runs warm-up first AND reconciles workers=[2, 1] against 1.
        seen_calls = []

        def fake_submit(r, dag, *, limits=None, proven=(), **kwargs):
            w = limits.workers
            seen_calls.append((w, proven))
            cases_map = Counter({("M", "M.T.A", "M.T.A"): 1})
            if w == 2:
                # Divergent case set to prove reconciliation actually runs even when workers=[2, 1]!
                cases_map = Counter({("M", "M.T.DIFFERENT", "M.T.DIFFERENT"): 1})
            return {
                "outcome": "passed", "problems": [], "source": "abc123", "workers": w, "wall_seconds": 1.0,
                "longest_chain_seconds": 1.0, "peak_rss_bytes": 100, "coverage_lines": None,
                "jobs": {"test.maps": {"kind": "test", "status": "passed", "cases": cases_map, "problems": []}},
                "events": [],
            }

        with patch.object(live_schedule, "submit_jobs", side_effect=fake_submit):
            trial = live_schedule.run_trial(repo_root, ["maps"], [2, 1], modes=("plain",), warmup=True)
        # First call is warmup (w=1, proven=()), second is ref (w=1, proven=()), third is w=2.
        self.assertEqual(3, len(seen_calls))
        self.assertEqual(1, seen_calls[0][0])
        self.assertEqual(1, seen_calls[1][0])
        self.assertEqual(2, seen_calls[2][0])
        self.assertIsNotNone(trial["modes"]["plain"]["warmup_seconds"])
        self.assertIn("2", trial["modes"]["plain"]["reconciliations"])
        self.assertFalse(trial["modes"]["plain"]["reconciliations"]["2"]["ok"])
        self.assertFalse(trial["ok"], "Reconciliation must fail on divergent cases even when workers=[2, 1]")

    def test_m11_plan_to_jobs_native_and_strict_build_pass_default_watch_checks(self):
        import changes
        import graph
        import planner
        repo_root = TOOLS.parents[1]
        manifest = planner.load_manifest(repo_root)
        g = graph.build(graph.work_tree(repo_root), manifest)
        limits = live_schedule._default_limits(workers=2, msbuild_nodes=1)
        cleanups = {live_schedule.CLEANUP_OWNER: lambda: None}

        def make_plan(path):
            base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="test", source="fixture")
            snap = changes.Snapshot(base, fingerprint="f" * 64)
            snap.add(path, "unstaged: modified")
            return planner.compose(snap, g, g, manifest)

        # 1. Sweep one representative source file per module in BOTH quick and affected modes
        #    (preferring source files over .csproj so affected plans are exercised, deduplicating identical
        #    check sets so every distinct plan shape across all modules validates quickly).
        tree = graph.work_tree(repo_root)
        preferred_ext = {".cs": 0, ".rs": 1, ".razor": 2, ".ts": 3, ".mjs": 4, ".js": 5, ".py": 6, ".sh": 7, ".md": 8}
        rep_by_mod = {}
        for path in sorted(tree.files):
            rank = preferred_ext.get(Path(path).suffix, 99)
            for mdata in manifest["modules"]:
                if any(graph.matches(pat, path) for pat in mdata.get("inputs", ())) and not any(
                    graph.matches(pat, path) for pat in mdata.get("except", ())
                ):
                    prev = rep_by_mod.get(mdata["id"])
                    if prev is None or rank < prev[0]:
                        rep_by_mod[mdata["id"]] = (rank, path)
                    break
        extra_paths = (
            "native/ravia_layout/src/direction.rs",
            "src/Ravia.Maps/WebMercatorProjection.cs",
            "samples/Ravia.Samples.M0/Program.cs",
            "src/Ravia.Compiler/RaviaSourceGenerator.cs",
            "samples/Ravia.Samples.M6b/Program.cs",
            "samples/Ravia.Samples.M6b/rust/src/lib.rs",
        )
        all_probe_paths = sorted({p for _, p in rep_by_mod.values()} | {p for p in extra_paths if p in tree.files})
        checked_plans = 0
        seen_shapes = set()
        with patch.object(live_schedule, "toolchain_fingerprint", return_value="tc-test"):
            for path in all_probe_paths:
                plan = make_plan(path)
                if plan["mode"] != "affected":
                    continue
                for mode in ("quick", "affected"):
                    items = live_schedule.selected_plan_items(repo_root, plan, manifest, mode=mode)
                    shape = (mode, tuple((it["check"], it.get("subject")) for it in items))
                    if not items or shape in seen_shapes:
                        continue
                    seen_shapes.add(shape)
                    dag = live_schedule.plan_to_jobs(repo_root, plan, manifest, mode=mode, tree=tree, g=g)
                    if not dag:
                        continue
                    checked_plans += 1
                    self.assertEqual(
                        [],
                        model.validate(dag, limits, cleanups, root=repo_root),
                        f"Validation failed for {path} ({mode})",
                    )
                    # M15: every watched obj/ folder of a planned .NET job must be declared by at least one job.
                    watched = live_schedule.default_watch_dirs(repo_root, dag)
                    all_written = [w for job in dag for w in job.written]
                    for wdir in watched:
                        if wdir.endswith("/obj"):
                            self.assertTrue(
                                any(model.covers(decl, wdir) for decl in all_written),
                                f"Watched {wdir} not declared in {path} ({mode}); written={all_written}",
                            )
        self.assertGreaterEqual(checked_plans, 50)

        # 1b. Explicit compile.* and prep.* write declarations (M11/L15) plus M6b strict rust/target write.
        for ck_id, ck_meta in manifest["checks"].items():
            if ck_id.startswith("compile."):
                writes = live_schedule._other_job_writes(repo_root, ck_id, "", ck_meta, g)
                self.assertTrue(any(w.endswith("/obj") for w in writes), f"{ck_id} missing obj write: {writes}")
            elif ck_id.startswith("prep."):
                writes = live_schedule._other_job_writes(repo_root, ck_id, "", ck_meta, g)
                self.assertTrue(writes, f"{ck_id} must declare at least one write")
                if "bindings" in ck_id:
                    self.assertIn("samples/Ravia.Samples.M6b/rust/target", writes)
                    self.assertTrue(any(w.endswith("/obj") for w in writes), writes)
        m6b_dag = live_schedule.plan_to_jobs(
            repo_root, make_plan("samples/Ravia.Samples.M6b/Program.cs"), manifest, mode="affected", tree=tree, g=g,
        )
        m6b_strict = next(j for j in m6b_dag if j.id == "build.strict:Ravia.Samples.M6b")
        self.assertIn("samples/Ravia.Samples.M6b/rust/target", m6b_strict.written)
        # L17: build.Ravia.Rust.Tests also builds the M6b crate and must declare rust/target.
        rust_test_dag = live_schedule.build_suite_dag(repo_root, ["rust"], manifest=manifest, tree=tree, g=g)
        rust_test_build = next(j for j in rust_test_dag if j.id == "build.Ravia.Rust.Tests")
        self.assertIn("samples/Ravia.Samples.M6b/rust/target", rust_test_build.written)
        # L16: build_suite_dag keeps project folder inputs so adding a new top-level .cs file marks stale.
        with tempfile.TemporaryDirectory(prefix="ravia-l16-") as td:
            fake_root = Path(td) / "repo"
            (fake_root / "src/A").mkdir(parents=True)
            (fake_root / "src/A/A.csproj").write_text("<Project />")
            (fake_root / "src/A/Existing.cs").write_text("class A {}")
            inputs = live_schedule._csproj_inputs(fake_root, "src/A/A.csproj", set())
            self.assertEqual(("src/A",), inputs)
            add_job = model.Job(
                id="build.A",
                kind="build",
                command=(sys.executable, "-c",
                         "import pathlib; pathlib.Path('src/A/AddedDuringRun.cs').write_text('class B {}')"),
                inputs=inputs,
                configuration=Configuration("src/A/A.csproj", "Debug"),
                evidence=Evidence(),
                timeout=30.0,
                cleanup_owner=live_schedule.CLEANUP_OWNER,
                outputs=("src/A/bin/Debug",),
                resources=Resources(cores=1, memory_mb=512, nested_workers=1,
                                    writes=("src/A/obj",), shared_writers=("src/A/obj",)),
            )
            rep_l16 = live_schedule.submit_jobs(
                fake_root, [add_job],
                limits=Limits(workers=1, cores=2, memory_mb=1024, nested_workers=1),
                reserve_dir=self.reserve,
            )
            self.assertEqual("stale", rep_l16["outcome"], rep_l16["problems"])
        # L16b: plan-run detects checkout drift (e.g. a new top-level file added while fmt.managed runs) as stale (exit 3).
        fake_plan = {
            "mode": "affected",
            "source": "1" * 64,
            "changed": ["src/Ravia.Maps/WebMercatorProjection.cs"],
            "checks": [{
                "check": "test.maps",
                "command": ["dotnet", "test", "tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj"],
                "filter": None,
                "configuration": "Debug",
            }],
        }
        drift_snap = changes.Snapshot(changes.Baseline(sha="a" * 40, head="b" * 40, branch="main", source="t"), fingerprint="2" * 64)
        ok_rep = {
            "outcome": "passed", "problems": [], "wall_seconds": 0.1,
            "jobs": {"test.maps": {"status": "passed", "problems": [], "exit": 0,
                                   "cases": Counter({("Ravia.Maps.Tests", "Ravia.Maps.Tests.T.M", "id"): 1})}},
        }
        with patch.object(planner, "plan", return_value=fake_plan), \
                patch.object(planner, "load_manifest", return_value=manifest), \
                patch.object(live_schedule, "require_worktree_lock", return_value=None), \
                patch.object(live_schedule, "submit_jobs", return_value=ok_rep), \
                patch.object(changes, "collect", return_value=drift_snap):
            self.assertEqual(3, live_schedule.main(["plan-run", "--root", str(repo_root), "--workers", "1"]))
        # fmt.rust and fmt.m6b still declare no writes.
        self.assertEqual((), live_schedule._other_job_writes(repo_root, "fmt.rust", "", manifest["checks"]["fmt.rust"], g))
        self.assertEqual((), live_schedule._other_job_writes(repo_root, "fmt.m6b", "", manifest["checks"]["fmt.m6b"], g))
        with tempfile.TemporaryDirectory(prefix="ravia-m11-m6b-link-") as td:
            fake_root = Path(td) / "repo"
            (fake_root / "samples/M6b/rust/src").mkdir(parents=True)
            (fake_root / "samples/M6b/M6b.csproj").write_text("<Project />")
            (fake_root / "samples/M6b/Program.cs").write_text("class P {}")
            (fake_root / "samples/M6b/rust/Cargo.toml").write_text("[package]\nname='m6b'\n")
            (fake_root / "samples/M6b/rust/src/lib.rs").write_text("pub fn f() {}\n")
            ext = Path(td) / "ext-m6b-target"
            ext.mkdir()
            (fake_root / "samples/M6b/rust/target").symlink_to(ext)
            cs_inputs = live_schedule._csproj_inputs(fake_root, "samples/M6b/M6b.csproj", set())
            self.assertFalse(any("target" in p for p in cs_inputs), cs_inputs)
            rust_inputs = live_schedule._dir_source_inputs(fake_root, "samples/M6b/rust")
            self.assertFalse(any("target" in p for p in rust_inputs), rust_inputs)
            link_job = model.Job(
                id="build.strict:M6b",
                kind="build",
                command=("true",),
                inputs=cs_inputs,
                configuration=Configuration("samples/M6b/M6b.csproj", "Debug"),
                evidence=Evidence(),
                timeout=30.0,
                cleanup_owner=live_schedule.CLEANUP_OWNER,
                outputs=("samples/M6b/bin/Debug",),
                resources=Resources(cores=1, memory_mb=512, nested_workers=1,
                                    writes=("samples/M6b/obj",), shared_writers=("samples/M6b/obj",)),
                job_class="unclassified",
            )
            self.assertEqual([], model.validate([link_job], limits, cleanups, root=fake_root))

        # 2. Execute synthetic native-shaped job with real dir AND symlinked native/target under default watch=None.
        for use_symlink in (False, True):
            with self.subTest(native_symlink=use_symlink), tempfile.TemporaryDirectory(prefix="ravia-m11-") as td:
                fake_root = Path(td) / "repo"
                (fake_root / "native/ravia_layout/src").mkdir(parents=True)
                (fake_root / "native/ravia_layout/Cargo.toml").write_text("[package]\nname='ravia_layout'\n")
                (fake_root / "native/ravia_layout/src/lib.rs").write_text("pub fn x() {}\n")
                if use_symlink:
                    real_target = Path(td) / "ext-target"
                    real_target.mkdir()
                    (fake_root / "native/target").symlink_to(real_target)
                else:
                    (fake_root / "native/target").mkdir(parents=True)
                native_job = model.Job(
                    id="test.native.layout",
                    kind="report",
                    command=(sys.executable, "-c",
                             "import pathlib; p=pathlib.Path('native/target/debug/out.txt'); "
                             "p.parent.mkdir(parents=True, exist_ok=True); p.write_text('ok')"),
                    inputs=("native/ravia_layout",),
                    configuration=Configuration("native/ravia_layout/Cargo.toml", "Debug"),
                    evidence=Evidence(),
                    timeout=30.0,
                    cleanup_owner=live_schedule.CLEANUP_OWNER,
                    resources=Resources(cores=1, memory_mb=512, nested_workers=1,
                                        writes=("native/target",), shared_writers=("native/target",)),
                    job_class="unclassified",
                )
                rep = live_schedule.submit_jobs(
                    fake_root, [native_job],
                    limits=Limits(workers=1, cores=2, memory_mb=1024, nested_workers=1),
                    reserve_dir=self.reserve,
                )
                self.assertEqual("passed", rep["outcome"], rep["problems"])

        # 3. Execute synthetic build.strict-shaped job writing bin/Debug and obj under default watch=None.
        with tempfile.TemporaryDirectory(prefix="ravia-m11-strict-") as td:
            fake_root = Path(td) / "repo"
            (fake_root / "samples/M0/obj").mkdir(parents=True)
            (fake_root / "samples/M0/M0.csproj").write_text("<Project />")
            (fake_root / "samples/M0/Program.cs").write_text("class P {}")
            strict_job = model.Job(
                id="build.strict:M0",
                kind="build",
                command=(sys.executable, "-c",
                         "import pathlib; "
                         "b=pathlib.Path('samples/M0/bin/Debug/M0.dll'); b.parent.mkdir(parents=True, exist_ok=True); b.write_text('dll'); "
                         "o=pathlib.Path('samples/M0/obj/M0.cache'); o.write_text('obj')"),
                inputs=("samples/M0",),
                configuration=Configuration("samples/M0/M0.csproj", "Debug"),
                evidence=Evidence(),
                timeout=30.0,
                cleanup_owner=live_schedule.CLEANUP_OWNER,
                outputs=("samples/M0/bin/Debug",),
                resources=Resources(cores=1, memory_mb=512, nested_workers=1,
                                    writes=("samples/M0/obj",), shared_writers=("samples/M0/obj",)),
                job_class="unclassified",
            )
            rep = live_schedule.submit_jobs(
                fake_root, [strict_job],
                limits=Limits(workers=1, cores=2, memory_mb=1024, nested_workers=1),
                reserve_dir=self.reserve,
            )
            self.assertEqual("passed", rep["outcome"], rep["problems"])

    def test_m13_verify_scheduled_results_rejects_zero_test_cargo_and_node_logs(self):
        repo_root = TOOLS.parents[1]
        manifest = live_schedule.planner.load_manifest(repo_root)
        items = [
            {
                "check": "rust.coverage.default",
                "command": ["cargo", "llvm-cov", "--manifest-path", "native/Cargo.toml", "--workspace"],
                "filter": None,
            },
            {
                "check": "model.test",
                "command": ["npm", "--prefix", "tools/ravia-model", "test"],
                "filter": None,
            },
        ]
        # Zero-test cargo coverage & node logs MUST fail verification.
        zero_report = {
            "outcome": "passed",
            "problems": [],
            "jobs": {
                "rust.coverage.default": {
                    "status": "passed", "problems": [], "exit": 0,
                    "full_log": "test result: ok. 0 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out\n",
                },
                "model.test": {
                    "status": "passed", "problems": [], "exit": 0,
                    "full_log": "# tests 0\n# pass 0\n# fail 0\n",
                },
            },
        }
        probs = live_schedule.verify_scheduled_results(zero_report, items, manifest=manifest)
        self.assertEqual("failed", zero_report["outcome"])
        self.assertEqual("failed", zero_report["jobs"]["rust.coverage.default"]["status"])
        self.assertEqual("failed", zero_report["jobs"]["model.test"]["status"])
        self.assertTrue(any("No test was executed" in p for p in probs), probs)

        # Non-zero passing logs pass and populate tests summary counts.
        ok_report = {
            "outcome": "passed",
            "problems": [],
            "jobs": {
                "rust.coverage.default": {
                    "status": "passed", "problems": [], "exit": 0,
                    "full_log": (
                        "Running `rustc --crate-name ravia_gpu src/lib.rs --test -C extra-filename=-aaaa1111 "
                        "--out-dir native/target/llvm-cov-target/debug/deps`\n"
                        "Running `rustc --crate-name ravia_three src/lib.rs --test --cfg 'feature=\"basisu\"' "
                        "-C extra-filename=-cccc3333 --out-dir native/target/llvm-cov-target/debug/deps`\n"
                        "Running `rustc --crate-name ravia_software src/lib.rs --test -C extra-filename=-dddd4444 "
                        "--out-dir native/target/llvm-cov-target/debug/deps`\n"
                        "Running `rustc --crate-name ravia_native src/lib.rs --test "
                        "-C extra-filename=-bbbb2222 --out-dir native/target/llvm-cov-target/debug/deps`\n"
                        "     Running `native/target/llvm-cov-target/debug/deps/ravia_gpu-aaaa1111`\n"
                        "     Running `native/target/llvm-cov-target/debug/deps/ravia_three-cccc3333`\n"
                        "     Running `native/target/llvm-cov-target/debug/deps/ravia_software-dddd4444`\n"
                        "     Running `native/target/llvm-cov-target/debug/deps/ravia_native-bbbb2222`\n"
                        "test result: ok. 12 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out\n"
                    ),
                },
                "model.test": {
                    "status": "passed", "problems": [], "exit": 0,
                    "full_log": "# tests 5\n# pass 5\n# fail 0\n",
                },
            },
        }
        self.assertEqual([], live_schedule.verify_scheduled_results(ok_report, items, manifest=manifest))
        self.assertEqual("passed", ok_report["outcome"])
        self.assertEqual(12, ok_report["jobs"]["rust.coverage.default"]["tests"]["executed"])
        self.assertEqual(5, ok_report["jobs"]["model.test"]["tests"]["executed"])

    def test_l11_and_l12_scheduled_runner_reports_test_counts_and_writes_report_on_interrupt(self):
        import runner
        repo_root = TOOLS.parents[1]
        manifest = live_schedule.planner.load_manifest(repo_root)
        base_plan = {
            "mode": "affected",
            "stale": False,
            "source": "f" * 64,
            "baseline": {"sha": "a" * 40, "source": "explicit"},
            "changed": ["src/Ravia.Maps/WebMercatorProjection.cs"],
            "checks": [{
                "check": "test.maps",
                "command": ["dotnet", "test", "tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj"],
                "filter": None,
                "configuration": "Debug",
                "depends": [],
                "builds": [],
            }],
            "prerequisites": [],
            "excluded": [],
            "integration": [],
            "integration_extras": [],
            "problems": [],
        }
        same_snap = runner.changes.Snapshot(
            runner.changes.Baseline(sha="a" * 40, head="b" * 40, branch="main", source="t"),
            fingerprint="f" * 64,
        )
        fake_sched = {
            "outcome": "passed", "problems": [], "wall_seconds": 0.5,
            "jobs": {
                "test.maps": {
                    "status": "passed", "problems": [], "exit": 0, "began": 1.0, "ended": 1.5,
                    "cases": Counter({
                        ("Ravia.Maps.Tests", "Ravia.Maps.Tests.T.A", "id1"): 1,
                        ("Ravia.Maps.Tests", "Ravia.Maps.Tests.T.B", "id2"): 1,
                    }),
                    "native_flavor": {"flavor": "ManagedOnly", "mode": "ManagedOnly", "library": None,
                                      "sha256": None, "verified_by": "absent+stamp", "problems": []},
                },
            },
        }
        # L11: quick scheduled summary prints test count and must NOT say "No tests ran."
        spoken = []
        saved = []
        from types import SimpleNamespace
        picked = SimpleNamespace(chosen={"test.maps": base_plan["checks"][0]}, why=[], unchecked=[])
        with patch.object(runner.planner, "plan", return_value=base_plan), \
                patch.object(runner.planner, "load_manifest", return_value=manifest), \
                patch.object(runner, "owned", return_value=True), \
                patch.object(runner, "missing_tools", return_value=[]), \
                patch.object(runner, "say", side_effect=spoken.append), \
                patch.object(runner, "write", side_effect=lambda _r, rep: (saved.append(rep), str(self.root / "r.json"))[1]), \
                patch.object(runner.choice, "quick", return_value=picked), \
                patch.object(runner.changes, "collect", return_value=same_snap), \
                patch.object(live_schedule, "submit_jobs", return_value=fake_sched):
            rc = runner.start(repo_root, "quick", schedule=True, workers=2)
        self.assertEqual(0, rc)
        joined = "\n".join(spoken)
        self.assertIn("2 tests", joined)
        self.assertNotIn("No tests ran.", joined)
        self.assertEqual(2, saved[-1]["checks"][0]["tests"]["executed"])

        # L12: Interrupted and OSError during scheduled run still write a report cleanly.
        saved.clear()
        with patch.object(runner.planner, "plan", return_value=base_plan), \
                patch.object(runner.planner, "load_manifest", return_value=manifest), \
                patch.object(runner, "owned", return_value=True), \
                patch.object(runner, "missing_tools", return_value=[]), \
                patch.object(runner, "say", side_effect=lambda _m: None), \
                patch.object(runner, "write", side_effect=lambda _r, rep: (saved.append(rep), str(self.root / "r.json"))[1]), \
                patch.object(runner.choice, "uncompiled", return_value=[]), \
                patch.object(live_schedule, "submit_jobs", side_effect=runner.Interrupted(signal.SIGINT)):
            int_rc = runner.start(repo_root, "affected", schedule=True, workers=2)
        self.assertEqual(128 + signal.SIGINT, int_rc)
        self.assertEqual(1, len(saved))
        self.assertEqual("interrupted", saved[-1]["result"])

        saved.clear()
        with patch.object(runner.planner, "plan", return_value=base_plan), \
                patch.object(runner.planner, "load_manifest", return_value=manifest), \
                patch.object(runner, "owned", return_value=True), \
                patch.object(runner, "missing_tools", return_value=[]), \
                patch.object(runner, "say", side_effect=lambda _m: None), \
                patch.object(runner, "write", side_effect=lambda _r, rep: (saved.append(rep), str(self.root / "r.json"))[1]), \
                patch.object(runner.choice, "uncompiled", return_value=[]), \
                patch.object(live_schedule, "submit_jobs", side_effect=OSError("disk full")):
            os_rc = runner.start(repo_root, "affected", schedule=True, workers=2)
        self.assertEqual(1, os_rc)
        self.assertEqual(1, len(saved))
        self.assertEqual("failed", saved[-1]["result"])


if __name__ == "__main__":
    unittest.main()
