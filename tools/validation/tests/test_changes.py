"""Change collection against real, disposable Git repositories."""

import os
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes
from gitfixture import Repo

BODY = "".join(f"line {number}\n" for number in range(40))


class BaselineTests(unittest.TestCase):
    def setUp(self):
        self.repo = Repo(self)
        self.repo.write("a.txt")
        self.first = self.repo.commit()

    def problems(self, requested=None):
        return " ".join(changes.resolve_base(self.repo.root, requested).problems)

    def test_main_is_never_compared_with_itself(self):
        self.repo.write("a.txt", "committed on main\n")
        self.repo.commit()
        base = changes.resolve_base(self.repo.root)
        self.assertIsNone(base.sha)
        self.assertIn("recorded verified baseline", " ".join(base.problems))

    def test_only_a_recorded_commit_is_reported_as_verified(self):
        self.repo.git("switch", "-q", "-c", "topic")
        report = changes.resolve_base(self.repo.root).report()
        self.assertEqual((True, False), (report["usable"], report["recorded_as_verified"]))
        self.repo.git("update-ref", changes.VERIFIED_REF, self.first)
        self.assertTrue(changes.resolve_base(self.repo.root).report()["recorded_as_verified"])

    def test_main_uses_an_explicit_or_recorded_baseline(self):
        self.repo.write("a.txt", "committed on main\n")
        head = self.repo.commit()
        explicit = changes.collect(self.repo.root, self.first)
        self.assertEqual((self.first, head), (explicit.baseline.sha, explicit.baseline.head))
        self.assertEqual(["a.txt"], explicit.paths)
        self.repo.git("update-ref", changes.VERIFIED_REF, self.first)
        recorded = changes.collect(self.repo.root)
        self.assertEqual([], recorded.baseline.problems)
        self.assertEqual(["a.txt"], recorded.paths)

    def test_topic_branch_uses_the_merge_base(self):
        self.repo.git("switch", "-q", "-c", "topic")
        self.repo.write("topic.txt", "topic\n")
        self.repo.commit()
        self.repo.git("switch", "-q", "main")
        self.repo.write("main.txt", "main\n")
        self.repo.commit()
        self.repo.git("switch", "-q", "topic")
        found = changes.collect(self.repo.root)
        self.assertEqual(self.first, found.baseline.sha)
        self.assertEqual(["topic.txt"], found.paths)

    def test_unusable_baselines_are_reported(self):
        self.assertIn("not a commit", self.problems("no-such-commit"))
        self.assertIn("not a commit", self.problems("--all"))
        self.repo.git("switch", "-q", "--orphan", "island")
        self.repo.write("island.txt")
        self.repo.commit()
        self.assertIn("0 merge bases", self.problems())
        self.assertIn("not an ancestor", self.problems("main"))
        self.repo.git("branch", "-D", "main")
        self.assertIn("No local main", self.problems())
        self.repo.git("switch", "-q", "--detach")
        self.assertIn("detached", self.problems())

    def test_shallow_and_empty_histories_are_reported(self):
        self.repo.write("a.txt", "second\n")
        self.repo.commit()
        clone = self.repo.root.parent / "shallow"
        self.repo.git("clone", "-q", "--depth", "1", self.repo.root.as_uri(), str(clone))
        self.assertIn("shallow", " ".join(changes.resolve_base(clone, "HEAD").problems))
        empty = Repo(self)
        empty.write("new.txt")
        found = changes.collect(empty.root)
        self.assertIn("no commit", " ".join(found.baseline.problems))
        self.assertEqual(["new.txt"], found.paths)


class CollectTests(unittest.TestCase):
    def setUp(self):
        self.repo = Repo(self)
        for name in ("commit", "stage", "edit", "gone", "old name", "source"):
            self.repo.write(name, name + "\n" + BODY)
        self.base = self.repo.commit()

    def collect(self):
        return changes.collect(self.repo.root, self.base)

    def test_union_of_every_kind_of_change(self):
        self.repo.write("commit", "changed\n")
        self.repo.commit()
        self.repo.write("stage", "changed\n")
        self.repo.git("add", "stage")
        self.repo.write("edit", "changed\n")
        (self.repo.root / "gone").unlink()
        self.repo.write("dir/new\nline é", "untracked\n")
        self.repo.write(".gitignore", "ignored\n")
        self.repo.write("ignored", "ignored\n")
        found = self.collect()
        self.assertEqual(sorted(["commit", "stage", "edit", "gone", "dir/new\nline é",
                                 ".gitignore"]), found.paths)
        self.assertEqual({"committed: modified"}, found.changes["commit"]["states"])
        self.assertEqual({"staged: modified"}, found.changes["stage"]["states"])
        self.assertEqual({"unstaged: modified"}, found.changes["edit"]["states"])
        self.assertEqual({"unstaged: deleted"}, found.changes["gone"]["states"])

    def test_a_staged_edit_reverted_in_the_tree_is_still_reported(self):
        original = (self.repo.root / "edit").read_text()
        self.repo.write("edit", "staged\n")
        self.repo.git("add", "edit")
        self.repo.write("edit", original)
        self.assertEqual({"staged: modified", "unstaged: modified"},
                         self.collect().changes["edit"]["states"])

    def test_both_sides_of_renames_and_copies(self):
        self.repo.git("mv", "old name", "new name")
        self.repo.write("duplicate", "source\n" + BODY)
        self.repo.git("add", "-A")
        staged = self.collect()
        self.repo.commit()
        committed = self.collect()
        for found in (staged, committed):
            self.assertEqual({"new name"}, found.changes["old name"]["related"])
            self.assertEqual({"old name"}, found.changes["new name"]["related"])
            self.assertEqual({"source"}, found.changes["duplicate"]["related"])
            self.assertIn("source", found.paths)

    def test_a_touched_file_is_not_a_change_and_leaves_the_index_alone(self):
        os.utime(self.repo.root / "edit", (1, 1))
        index = self.repo.root / ".git/index"
        before = index.stat().st_ino, index.stat().st_mtime_ns, index.read_bytes()
        self.assertEqual([], self.collect().paths)
        self.assertEqual(before, (index.stat().st_ino, index.stat().st_mtime_ns, index.read_bytes()))

    def test_an_edit_in_the_same_instant_as_the_index_is_still_found(self):
        """Same size and time as the index entry: only the time of the index itself reveals this."""
        path = self.repo.root / "edit"
        self.repo.git("add", "-A")
        stamp = path.stat().st_mtime_ns
        text = path.read_text()
        path.write_text(text.replace("line 1\n", "LINE 1\n"))
        os.utime(path, ns=(stamp, stamp))
        os.utime(self.repo.root / ".git/index", ns=(stamp, stamp))
        self.assertEqual(["edit"], self.collect().paths)

    def test_differences_that_git_status_leaves_out(self):
        self.repo.write(".git/info/exclude", "Hidden.cs\nnotes.txt\n")
        self.repo.write("src/Hidden.cs", "class Hidden;\n")
        self.repo.write("notes.txt", "mine\n")
        found = self.collect()
        self.assertEqual((["src/Hidden.cs"], []), (found.paths, found.problems))
        self.repo.write("nested/file", "text\n")
        self.repo.git("init", "-q", "nested")
        self.assertIn("nested/ is a nested Git repository", " ".join(self.collect().problems))

    def test_an_accent_stored_as_two_characters_is_not_a_rename(self):
        self.repo.git("config", "core.precomposeUnicode", "true")
        self.repo.write("cafe\u0301.md", "text\n")
        self.repo.commit()
        self.assertEqual([], self.collect().problems)

    def test_a_rename_that_only_changes_case_is_a_problem(self):
        (self.repo.root / "edit").rename(self.repo.root / "Edit")
        if not (self.repo.root / "edit").exists():
            self.skipTest("this file system tells the two names apart")
        self.repo.git("config", "core.ignoreCase", "true")
        self.assertIn("edit has a different case on disk", " ".join(self.collect().problems))

    def test_hidden_and_unmerged_files_are_problems(self):
        self.repo.git("update-index", "--assume-unchanged", "edit")
        self.assertIn("edits are hidden", " ".join(self.collect().problems))
        self.repo.git("update-index", "--no-assume-unchanged", "edit")
        self.repo.git("switch", "-q", "-c", "other")
        self.repo.write("edit", "other\n")
        self.repo.commit()
        self.repo.git("switch", "-q", "main")
        self.repo.write("edit", "main\n")
        self.repo.commit()
        with self.assertRaises(Exception):
            self.repo.git("merge", "other")
        self.assertIn("unmerged", " ".join(self.collect().problems))

    def test_fingerprint_follows_content_not_location_or_time(self):
        clean = self.collect().fingerprint
        self.assertEqual(clean, self.collect().fingerprint)
        self.repo.write("edit", "one\n")
        first = self.collect().fingerprint
        self.repo.write("edit", "two\n")
        second = self.collect().fingerprint
        self.repo.git("add", "edit")
        staged = self.collect().fingerprint
        self.repo.write("new", "one\n")
        untracked = self.collect().fingerprint
        self.repo.write("new", "two\n")
        edited = self.collect().fingerprint
        (self.repo.root / "new").chmod(0o755)
        executable = self.collect().fingerprint
        self.assertEqual(7, len({clean, first, second, staged, untracked, edited, executable}))
        moved = self.repo.root.parent / "moved"
        self.repo.root.rename(moved)
        self.assertEqual(executable, changes.collect(moved, self.base).fingerprint)


class VerifiedBaselineAdvancementTests(unittest.TestCase):
    """W7 V1/V3: Coordinator-only atomic CAS advancement of refs/ravia/verified-integration."""

    def setUp(self):
        self.repo = Repo(self)
        self.repo.write("a.txt", "base\n")
        self.sha1 = self.repo.commit()

    def test_unseeded_main_refuses_reduced_base_and_explicit_base_never_seeds_ref(self):
        base = changes.resolve_base(self.repo.root)
        self.assertFalse(base.report()["usable"])
        self.assertIn(changes.VERIFIED_REF, " ".join(base.problems))
        explicit = changes.resolve_base(self.repo.root, self.sha1).report()
        self.assertTrue(explicit["usable"])
        self.assertFalse(explicit["recorded_as_verified"])
        self.assertIsNone(changes.one(self.repo.root, "rev-parse", "--verify", "--quiet", changes.VERIFIED_REF))

    def test_seed_requires_allow_seed_clean_tree_main_and_matching_head(self):
        with self.assertRaisesRegex(changes.GitError, "allow_seed=True"):
            changes.advance_verified_baseline(self.repo.root, self.sha1)

        # Dirty working tree must be rejected.
        self.repo.write("a.txt", "dirty\n")
        with self.assertRaisesRegex(changes.GitError, "not clean"):
            changes.advance_verified_baseline(self.repo.root, self.sha1, allow_seed=True)
        self.repo.write("a.txt", "base\n")

        # Non-main branch must be rejected.
        self.repo.git("switch", "-q", "-c", "topic")
        with self.assertRaisesRegex(changes.GitError, "must be on 'main'"):
            changes.advance_verified_baseline(self.repo.root, self.sha1, allow_seed=True)
        self.repo.git("switch", "-q", "main")

        # Valid initial seed succeeds cleanly.
        seeded = changes.advance_verified_baseline(self.repo.root, self.sha1, allow_seed=True)
        self.assertTrue(seeded["seeded"])
        self.assertEqual(self.sha1, seeded["verified"])
        self.assertEqual(self.sha1, changes.one(self.repo.root, "rev-parse", changes.VERIFIED_REF))
        self.assertTrue(changes.resolve_base(self.repo.root).report()["recorded_as_verified"])

        # Re-seeding when ref already exists must fail as conflict.
        with self.assertRaisesRegex(changes.GitError, "Baseline conflict"):
            changes.advance_verified_baseline(self.repo.root, self.sha1, allow_seed=True)

    def test_valid_advance_and_concurrent_baseline_conflict_rejection(self):
        changes.advance_verified_baseline(self.repo.root, self.sha1, allow_seed=True)
        self.repo.write("b.txt", "second\n")
        sha2 = self.repo.commit()

        advanced = changes.advance_verified_baseline(self.repo.root, sha2, expected_previous=self.sha1)
        self.assertFalse(advanced["seeded"])
        self.assertEqual((self.sha1, sha2), (advanced["previous"], advanced["verified"]))

        # Simulate concurrent coordinator advancing ref to sha3_other while stale worker still expects sha2.
        self.repo.write("c.txt", "concurrent\n")
        sha3_other = self.repo.commit()
        changes.advance_verified_baseline(self.repo.root, sha3_other, expected_previous=sha2)

        self.repo.write("d.txt", "next\n")
        sha4_stale = self.repo.commit()
        with self.assertRaisesRegex(changes.GitError, "Baseline conflict"):
            changes.advance_verified_baseline(self.repo.root, sha4_stale, expected_previous=sha2)

        # Ref must stay strictly at sha3_other after rejected conflict.
        self.assertEqual(sha3_other, changes.one(self.repo.root, "rev-parse", changes.VERIFIED_REF))

    def test_combined_change_delta_across_merged_branches_and_conflict_resolution(self):
        changes.advance_verified_baseline(self.repo.root, self.sha1, allow_seed=True)

        self.repo.git("switch", "-q", "-c", "lane-1")
        self.repo.write("lane1.txt", "one\n")
        self.repo.commit()

        self.repo.git("switch", "-q", "main")
        self.repo.git("switch", "-q", "-c", "lane-2")
        self.repo.write("lane2.txt", "two\n")
        self.repo.commit()

        self.repo.git("switch", "-q", "main")
        self.repo.git("merge", "--no-ff", "-q", "-m", "merge lane-1", "lane-1")
        self.repo.git("merge", "--no-ff", "-q", "-m", "merge lane-2", "lane-2")
        self.repo.write("a.txt", "resolved\n")
        self.repo.commit()

        snap = changes.collect(self.repo.root)
        self.assertEqual(self.sha1, snap.baseline.sha)
        self.assertTrue(snap.baseline.report()["recorded_as_verified"])
        self.assertEqual(["a.txt", "lane1.txt", "lane2.txt"], snap.paths)

    def test_edge_cases_shallow_head_mismatch_non_ancestor_contradictory_args_and_cli(self):
        # Contradictory allow_seed + expected_previous rejected.
        with self.assertRaisesRegex(changes.GitError, "Cannot pass both"):
            changes.advance_verified_baseline(self.repo.root, self.sha1, expected_previous=self.sha1, allow_seed=True)

        # Absent ref with expected_previous rejected.
        with self.assertRaisesRegex(changes.GitError, "Baseline conflict"):
            changes.advance_verified_baseline(self.repo.root, self.sha1, expected_previous=self.sha1)

        # HEAD != candidate rejected.
        self.repo.write("b.txt", "two\n")
        sha2 = self.repo.commit()
        with self.assertRaisesRegex(changes.GitError, "does not match verified candidate"):
            changes.advance_verified_baseline(self.repo.root, self.sha1, allow_seed=True)

        # Non-ancestor expected_previous rejected.
        self.repo.git("switch", "-q", "-c", "side", self.sha1)
        self.repo.write("side.txt", "side\n")
        side_sha = self.repo.commit()
        self.repo.git("switch", "-q", "main")
        with self.assertRaisesRegex(changes.GitError, "not an ancestor"):
            changes.advance_verified_baseline(self.repo.root, sha2, expected_previous=side_sha)

        # Shallow clone rejected via clean.baseline.problems.
        shallow = self.repo.root.parent / "shallow-adv"
        self.repo.git("clone", "-q", "--depth", "1", self.repo.root.as_uri(), str(shallow))
        with self.assertRaisesRegex(changes.GitError, "shallow"):
            changes.advance_verified_baseline(shallow, sha2, allow_seed=True)

        # CLI _main handles valid seed, valid advance, and invalid --root cleanly (exit 1, no unhandled OSError).
        self.assertEqual(0, changes._main(["advance-verified", "--root", str(self.repo.root), "--candidate", sha2, "--seed"]))
        self.repo.write("c.txt", "three\n")
        sha3 = self.repo.commit()
        self.assertEqual(
            0,
            changes._main(["advance-verified", "--root", str(self.repo.root), "--candidate", sha3, "--expected-previous", sha2]),
        )
        self.assertEqual(
            1,
            changes._main(["advance-verified", "--root", str(self.repo.root / "nonexistent"), "--candidate", sha3, "--seed"]),
        )


if __name__ == "__main__":
    unittest.main()
