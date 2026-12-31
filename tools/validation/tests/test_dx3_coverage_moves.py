"""Covered lines that move to other lines, files or assemblies."""

from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import inventory

BEFORE = {"Ravia": ["src/Ravia/V.cs:1", "src/Ravia/V.cs:5", "src/Ravia/V.cs:6", "src/Ravia/V.cs:9"]}
MOVES = [{"from": "Ravia::src/Ravia/V.cs:5-7", "to": ["Ravia.Video::src/Ravia.Video/P.cs:20-22"]},
         {"from": "Ravia::src/Ravia/V.cs:9", "to": ["Ravia::src/Ravia/V.cs:6"]}]
AFTER = {"Ravia": ["src/Ravia/V.cs:1", "src/Ravia/V.cs:6"], "Ravia.Video": ["src/Ravia.Video/P.cs:20", "src/Ravia.Video/P.cs:21"]}


class CoverageMoveTests(unittest.TestCase):
    def reconcile(self, after=AFTER, moves=MOVES, retired=()):
        return inventory.reconcile_coverage_sets(BEFORE, after, None, moves, retired)

    def assertProblem(self, text, **options):
        problems = self.reconcile(**options)["problems"]
        self.assertTrue(any(text in problem for problem in problems), problems)

    def test_moved_and_shifted_lines_reconcile(self):
        result = self.reconcile()
        self.assertEqual(([], {}, {}), (result["problems"], result["lost"], result["added"]))
        self.assertEqual({"Ravia": ["src/Ravia/V.cs:6"], "Ravia.Video": AFTER["Ravia.Video"]}, result["moved"])

    def test_covered_branch_lost_in_the_new_assembly_fails(self):
        self.assertProblem("Ravia.Video: lost 1 covered lines (first: src/Ravia.Video/P.cs:21)",
                           after={**AFTER, "Ravia.Video": AFTER["Ravia.Video"][:1]})

    def test_untouched_lines_stay_exact_and_additions_are_reported(self):
        self.assertProblem("Ravia: lost 1 covered lines (first: src/Ravia/V.cs:1)", after={**AFTER, "Ravia": ["src/Ravia/V.cs:6"]})
        self.assertProblem("Ravia: lost", moves=())
        result = self.reconcile(after={**AFTER, "New": ["src/New/N.cs:1"]})
        self.assertEqual(([], {"New": ["src/New/N.cs:1"]}), (result["problems"], result["added"]))

    def test_split_needs_every_copy_covered(self):
        moves = [{**MOVES[0], "to": [*MOVES[0]["to"], "Ravia.Video::src/Ravia.Video/Q.cs:1-3"]}, MOVES[1]]
        self.assertProblem("Ravia.Video: lost 2 covered lines (first: src/Ravia.Video/Q.cs:1)", moves=moves)
        both = {**AFTER, "Ravia.Video": [*AFTER["Ravia.Video"], "src/Ravia.Video/Q.cs:1", "src/Ravia.Video/Q.cs:2"]}
        self.assertEqual([], self.reconcile(after=both, moves=moves)["problems"])

    def test_two_files_that_become_one_cannot_hide_a_lost_line(self):
        before = {"Ravia": ["src/Ravia/A.cs:1", "src/Ravia/B.cs:1"]}
        result = inventory.reconcile_coverage_sets(before, {"Ravia": ["src/Ravia/C.cs:1"]},
                                                   {"src/Ravia/A.cs": "src/Ravia/C.cs", "src/Ravia/B.cs": "src/Ravia/C.cs"})
        self.assertEqual(["Ambiguous line mapping: 2 covered lines end at Ravia::src/Ravia/C.cs:1"], result["problems"])

    def test_retired_lines_need_a_reason_and_are_listed(self):
        gone = [{"lines": "Ravia::src/Ravia/V.cs:5-6", "reason": "The fallback was removed"}]
        result = self.reconcile(after={"Ravia": AFTER["Ravia"]}, moves=MOVES[1:], retired=gone)
        self.assertEqual(([], {"Ravia": ["src/Ravia/V.cs:5", "src/Ravia/V.cs:6"]}), (result["problems"], result["retired"]))
        self.assertProblem("need 'lines' and a 'reason'", retired=[{**gone[0], "reason": " "}])
        self.assertProblem("appears twice", retired=gone)

    def test_unusable_mappings_fail(self):
        source, target = MOVES[0]["from"], MOVES[0]["to"][0]
        for text, item in (("Unused", {"from": "Ravia::src/Ravia/V.cs:70", "to": ["Ravia::src/Ravia/V.cs:71"]}),
                           ("Malformed", {"from": "src/Ravia/V.cs:5", "to": [target]}),
                           ("Malformed", {"from": "Ravia::src/Ravia/V.cs:9-5", "to": [target]}),
                           ("drops or adds", {"from": source, "to": ["Ravia.Video::src/Ravia.Video/P.cs:20"]}),
                           ("retired_lines", {"from": source, "to": []}), ("retired_lines", {"from": source}),
                           ("appears twice", MOVES[0]),
                           ("end at", {"from": "Ravia::src/Ravia/V.cs:1", "to": ["Ravia::src/Ravia/V.cs:6"]})):
            with self.subTest(item=item):
                self.assertProblem(text, moves=[*MOVES, item])


if __name__ == "__main__":
    unittest.main()
