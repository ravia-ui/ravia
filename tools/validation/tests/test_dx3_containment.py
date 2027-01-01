"""The containment run must find what a class of the integration suite does without declaring it, and may not pass unseen."""

import copy
import os
from pathlib import Path
import sys
import tempfile
from types import SimpleNamespace
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import containment
import results

TWO_PLACES = ["private-temp", "source-debug"]
DATA = {
    "places": {"private-temp": {"paths": ["<temp>/**"]}, "source-debug": {"paths": ["src/*/bin/Debug/**", "src/*/obj/**"]}},
    "groups": {"one": {"children": [], "classes": {
        "OneTests": {"commands": {"dotnet build": ["temp"], "nm <file>": ["inherited"]}, "writes": TWO_PLACES},
        "PeerTests": {"commands": {"dotnet build": ["temp"]}, "writes": TWO_PLACES}}}},
}


def evidence(*names, skipped=(), problems=()):
    return results.Evidence("trx", executed=len(names), names=set(names), skipped=dict.fromkeys(skipped, ""), problems=list(problems))


class JudgeTests(unittest.TestCase):
    def judge(self, name="OneTests", data=DATA, ran=None, programs=("dotnet: dotnet",), problem=None, code=0, files=(), methods=None, **changes):
        watcher = SimpleNamespace(programs=set(programs), problem=problem, files=set(files))
        ran = evidence(f"N.{name}.Works") if ran is None else ran
        return containment.judge(name, data, {"repository": {}, "user": {}, "temporary": {}, **changes}, watcher, ran, code, f"N.{name}",
                                 methods or [f"N.{name}.Works", "N.ThirdTests.Works"])

    def assertProblem(self, part, **arguments):
        problems, _ = self.judge(**arguments)
        self.assertEqual(1, len(problems), problems)
        self.assertIn(part, problems[0])

    def test_declared_work_passes(self):
        self.assertEqual(([], []), self.judge(repository={"src/Ravia/obj/a": "new", "src/Ravia/": "new"}, programs=("dotnet: csc", "xcode: nm", "utility: sh")))

    def test_a_class_does_not_borrow_the_place_of_its_peer(self):
        data = copy.deepcopy(DATA)
        data["groups"]["one"]["classes"]["OneTests"]["writes"] = ["private-temp"]
        built = {"src/Ravia/bin/Debug/Ravia.dll": "changed"}
        self.assertEqual(([], []), self.judge("PeerTests", data, repository=built))
        self.assertProblem("without a declared place: src/Ravia/bin/Debug/Ravia.dll", data=data, repository=built)

    def test_a_class_does_not_borrow_the_command_of_its_peer(self):
        self.assertProblem("undeclared program: xcode: nm", name="PeerTests", programs=("xcode: nm",))

    def test_a_run_without_tests_of_the_class_fails(self):
        for ran in (evidence(), evidence(skipped=["N.OneTests.Works"]), evidence("N.Moved.OneTests.Works"), evidence("N.OneTestsMore.Works")):
            with self.subTest(ran.names):
                self.assertIn("no test of N.OneTests ran", self.judge(ran=ran)[0])
        both = ["N.OneTests.Works", "N.OneTests.Writes"]
        self.assertEqual(([], []), self.judge(ran=evidence(*both), methods=both))
        self.assertProblem("did not run: N.OneTests.Writes", methods=both)
        self.assertIn("skipped: N.OneTests.Writes", self.judge(ran=evidence(both[0], skipped=both[1:]), methods=both)[0])
        self.assertProblem("skipped: N.OneTests.Writes(row: 2)", ran=evidence(*both, skipped=["N.OneTests.Writes(row: 2)"]), methods=both)
        self.assertProblem("a test outside N.OneTests ran: N.PeerTests.Works", ran=evidence("N.OneTests.Works", "N.PeerTests.Works"))
        self.assertProblem("No test report was written", ran=evidence("N.OneTests.Works", problems=["No test report was written"]))
        self.assertProblem("dotnet test ended with 1", code=1)

    def test_changes_outside_the_repository_are_unexplained(self):
        for changes in ({"user": {".templateengine/packages.json": "changed"}}, {"temporary": {"/private/tmp/other": "new"}},
                        {"temporary": {"/private/tmp/folder": "changed"}}):
            with self.subTest(changes):
                problems, unexplained = self.judge(**changes)
                self.assertEqual(([], 1), (problems, len(unexplained)))
        pipes = {"/private/tmp/MSBuild123": "new", "/private/tmp/" + "a" * 43: "new", "/private/tmp/old": "deleted"}
        self.assertEqual(([], []), self.judge(temporary=pipes))

    def test_a_temporary_file_needs_the_private_place(self):
        data = copy.deepcopy(DATA)
        data["groups"]["one"]["classes"]["OneTests"]["writes"] = []
        harness = ["tmp/XC5Gh5", "tmp/MSBuildTempYGCw3b", "tmp/.dotnet", "tmp/clr-debug-pipe-1-2-in", "tmp/dotnet-diagnostic-1-2-socket", "run/ravia-integration-nuget-" + "0" * 32]
        self.assertEqual(([], []), self.judge(data=data, files=harness))
        for file in ("tmp/output.txt", "run/ravia-one", "tmp/clr-debug-pipe-other", "run/XC5Gh5"):
            self.assertProblem(f"temporary file without private-temp: {file}", data=data, files=[*harness, file])
            self.assertEqual(([], []), self.judge(files=[file]))

    def test_a_run_that_was_not_watched_fails(self):
        self.assertProblem("could not be watched", problem="The processes could not be watched: OSError")

    def test_the_built_suite_is_compared_with_the_groups(self):
        text = "Build\nThe following Tests are available:\n    N.OneTests.Works(a: 1)\n    N.LinkedTests.Works\n"
        self.assertEqual(["a test belongs to no class in a group: N.LinkedTests.Works", "the built suite has no test of N.PeerTests"],
                         containment.discovery_problems(containment.discovered(text), ["N.OneTests", "N.PeerTests"]))
        self.assertEqual(2, len(containment.discovery_problems([], ["N.OneTests", "N.PeerTests"])))
        rows = "The following Tests are available:\n    N.A.Rows(x: 1)\n    N.A.Rows(x: \"(2)\")\n    N.A.Any<Int32>(x: 3)\n"
        self.assertEqual(["N.A.Any", "N.A.Rows"], containment.discovered(rows))


class WatcherTests(unittest.TestCase):
    def watch(self, rows):
        watcher = containment.Watcher(10, lambda path: path, rows)
        watcher.start()
        while watcher.is_alive() and not watcher.samples and rows is not empty:
            watcher.join(0.01)
        watcher.finish()
        return watcher

    def test_programs_are_collected(self):
        watcher = self.watch(lambda: "11 10 one\n12 11 two\n13 1 other")
        self.assertEqual(({"one", "two"}, None), (watcher.programs, watcher.problem))

    def test_a_file_that_is_deleted_again_is_seen(self):
        with tempfile.TemporaryDirectory(prefix="ravia-groups-") as folder:
            work = Path(folder)
            for name in ("run", "tmp"):
                (work / name).mkdir()
            (work / "tmp/output.txt").write_text("x", encoding="utf-8")
            watcher = containment.Watcher(10, lambda path: path, lambda: "11 10 one", lambda: containment.private_files(work))
            watcher.start()
            while watcher.is_alive() and not watcher.files:
                watcher.join(0.01)
            (work / "tmp/output.txt").unlink()
            watcher.finish()
            self.assertEqual(({"tmp/output.txt"}, None), (watcher.files, watcher.problem))

    def test_an_error_and_an_empty_result_are_problems(self):
        def broken():
            raise OSError("ps")
        self.assertIn("OSError", self.watch(broken).problem)
        self.assertIn("no sample", self.watch(empty).problem)


def empty():
    return "1 0 init"


class ComparisonTests(unittest.TestCase):
    def test_changes_outside_the_places_are_found(self):
        with tempfile.TemporaryDirectory(prefix="ravia-groups-") as folder:
            root = Path(folder)
            for name in ("src/One/obj/a", "src/One/One.cs", "artifacts/rust-runs/1/release/lib", "gone"):
                (root / name).parent.mkdir(parents=True, exist_ok=True)
                (root / name).write_text("x", encoding="utf-8")
            (root / "native").mkdir()
            os.symlink(root / "artifacts/rust-runs/1", root / "native/target")
            before = containment.snapshot(root, skip=containment.SKIPPED)
            self.assertIn("native/target/release/lib", before)
            self.assertFalse([name for name in before if name.startswith("artifacts/rust-runs")])
            (root / "src/One/obj/a").write_text("longer", encoding="utf-8")
            (root / "src/One/One.cs").write_text("longer", encoding="utf-8")
            (root / "src/Two/obj").mkdir(parents=True)
            (root / "other").mkdir()
            (root / "gone").unlink()
            changes = containment.changed(before, containment.snapshot(root, skip=containment.SKIPPED))
            self.assertEqual({"src/One/obj/a": "changed", "src/One/One.cs": "changed", "src/Two/": "new", "src/Two/obj/": "new",
                              "other/": "new", "gone": "deleted"}, changes)
            self.assertEqual({"src/One/One.cs": "changed", "gone": "deleted", "other/": "new"}, containment.outside(changes, ["src/*/obj/**"]))

    def test_a_new_file_in_an_existing_shared_folder_is_seen(self):
        with tempfile.TemporaryDirectory(prefix="ravia-groups-") as folder:
            (Path(folder) / "old").mkdir()
            os.utime(Path(folder) / "old", (1, 1))
            before = containment.top_level([folder])
            (Path(folder) / "old/file").write_text("x", encoding="utf-8")
            self.assertEqual({f"{folder}/old": "changed"}, containment.changed(before, containment.top_level([folder])))

    def test_programs_are_printed_by_name_only(self):
        rows = ("10 1 /usr/bin/make\n11 10 /usr/local/share/dotnet/dotnet\n12 11 /t/run/app\n13 12 /usr/bin/uname\n14 11 /repo/bin/x\n"
                "15 1 /opt/other\n16 11 cargo")
        found = [containment.program(path, "/repo", ["/t"]) for path in containment.descendants(rows, 10)]
        self.assertEqual(sorted(["dotnet: dotnet", "<program in a temporary folder>", "utility: uname", "<program built in the repository>", "rust: cargo"]), sorted(found))

    def test_only_listed_programs_pass(self):
        commands = DATA["groups"]["one"]["classes"]["OneTests"]["commands"]
        seen = {"dotnet: csc", "utility: sh", "xcode: nm", "xcode: clang", "rust: cargo", "launchd-helper",
                containment.program("/usr/bin/security", "/repo", ["/t"])}
        self.assertEqual(["launchd-helper", "rust: cargo", "security", "xcode: clang"], containment.undeclared_programs(seen, commands, []))
        self.assertEqual(["launchd-helper", "security"], containment.undeclared_programs(seen, commands, ["rust", "xcode: clang"]))


if __name__ == "__main__":
    unittest.main()
