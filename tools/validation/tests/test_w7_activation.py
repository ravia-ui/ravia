"""DX2 Wave 7 (Activation V1) tests: manifest parity, edge inputs (global/mixed/rename/delete), status, and rollback."""

import copy
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parent))
import boundaries
import changes
import graph
import planner
import runner
from gitfixture import Repo

ROOT = Path(__file__).resolve().parents[3]


class W7ManifestParityAndEdgeInputsTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.manifest = planner.load_manifest(ROOT)
        cls.tree = graph.work_tree(ROOT)
        cls.graph = graph.build(cls.tree, cls.manifest)

    def test_rust_coverage_default_projects_match_package_feature_inventory(self):
        inv_pkgs = sorted(self.manifest["package_feature_inventory"]["default"]["enabled_packages"])
        expected = [f"native/{pkg}/Cargo.toml" for pkg in inv_pkgs]
        self.assertEqual(expected, sorted(self.manifest["checks"]["rust.coverage.default"]["projects"]))
        self.assertEqual(expected, sorted(self.manifest["checks"]["rust.lint.default"]["projects"]))

        broken = copy.deepcopy(self.manifest)
        broken["checks"]["rust.coverage.default"]["projects"] = expected[:-1]
        problems = boundaries.check_package_feature_inventory(broken, self.tree, self.graph)
        self.assertTrue(any("rust.coverage.default projects" in p for p in problems), problems)

    def test_w7_activation_fixtures_all_pass(self):
        fixtures = [
            f for f in boundaries.default_acceptance_fixtures(self.manifest, self.tree)
            if f.id in {
                "shared-global-build-props",
                "shared-global-makefile",
                "mixed-private-maps-geometry",
                "mixed-private-plus-global",
                "sqlite-runtime-private",
            }
        ]
        self.assertEqual(5, len(fixtures))
        problems, results = boundaries.check_independence_fixtures(
            ROOT, self.manifest, self.tree, self.graph, fixtures=fixtures
        )
        self.assertEqual([], problems)
        self.assertTrue(all(r["ok"] for r in results))

    def test_three_dynamic_and_non_apple_platform_routes_defer_default_workspace_coverage(self):
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="w7-test", source="fixture")
        for path in (
            "native/ravia_native/src/three_producer.rs",
            "native/ravia_gpu/src/dynamic_convert.rs",
            "native/ravia_three/src/scene.rs",
            "native/ravia_gpu/src/platform/android/surface.rs",
            "native/ravia_gpu/src/platform/linux/surface.rs",
            "native/ravia_gpu/src/platform/windows/surface.rs",
        ):
            raw = self.tree.read([path])[path].decode("utf-8-sig")
            snap = changes.Snapshot(base, fingerprint="8" * 64)
            snap.add(path, "unstaged: modified")
            plan = planner.compose(
                snap, self.graph, self.graph, self.manifest,
                file_diffs={path: (raw, raw + "\n// Disposable W7 private edit.\n")},
            )
            checks = {c["check"] for c in plan["checks"]}
            self.assertNotIn("rust.coverage.default", checks, f"{path} leaked rust.coverage.default into {checks}")

    def test_non_consumer_within_group_cannot_defer_container_check(self):
        mutated = copy.deepcopy(self.manifest)
        for mod in mutated["modules"]:
            if mod["id"] == "native-geometry":
                # A focus-kind test_group targeting test.native.consumers is skipped by select_checks
                # for private modules; it MUST NOT defer rust.coverage.default either.
                mod["test_groups"].append({
                    "id": "focus-only-consumers",
                    "kind": "focus",
                    "check": "test.native.consumers",
                    "filter": "tests::overlay_",
                    "inputs": ["native/ravia_geometry/src/overlay.rs"],
                    "note": "focus-only group must not defer container",
                })
        path = "native/ravia_geometry/src/overlay.rs"
        raw = self.tree.read([path])[path].decode("utf-8-sig")
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="w7-test", source="fixture")
        snap = changes.Snapshot(base, fingerprint="9" * 64)
        snap.add(path, "unstaged: modified")
        plan = planner.compose(
            snap, self.graph, self.graph, mutated,
            file_diffs={path: (raw, raw + "\n// private focus test\n")},
        )
        checks = {c["check"] for c in plan["checks"]}
        self.assertIn("rust.coverage.default", checks)

    def test_real_git_mv_and_git_rm_preserve_owners_merge_prior_graph_and_escalate_unowned(self):
        repo = Repo(self)
        repo.write("App.slnx", "<Solution><Project Path='src/A/A.csproj' /><Project Path='src/B/B.csproj' />"
                               "<Project Path='tests/A.Tests/A.Tests.csproj' /><Project Path='tests/B.Tests/B.Tests.csproj' /></Solution>\n")
        repo.write("src/A/A.csproj", "<Project Sdk='Microsoft.NET.Sdk' />\n")
        repo.write("src/A/One.cs", "public class One {}\n")
        repo.write("src/B/B.csproj", "<Project Sdk='Microsoft.NET.Sdk' />\n")
        repo.write("src/B/Two.cs", "public class Two {}\n")
        repo.write("tests/A.Tests/A.Tests.csproj",
                   "<Project Sdk='Microsoft.NET.Sdk'><ItemGroup><ProjectReference Include='../../src/A/A.csproj' /></ItemGroup></Project>\n")
        repo.write("tests/B.Tests/B.Tests.csproj",
                   "<Project Sdk='Microsoft.NET.Sdk'><ItemGroup><ProjectReference Include='../../src/B/B.csproj' /></ItemGroup></Project>\n")
        repo.write("orphan/Ghost.cs", "// unowned\n")
        manifest = planner.normalize({
            "schema_version": 1,
            "solution": "App.slnx",
            "full": ["ci.full"],
            "templates": {"format": "fmt.managed", "build": "build.strict"},
            "checks": [
                {"id": "ci.full", "stage": "full", "command": ["make", "ci"]},
                {"id": "fmt.managed", "command": ["dotnet", "format", "{subject}"]},
                {"id": "build.strict", "command": ["dotnet", "build", "{subject}"]},
                {"id": "test.a", "suite": True, "command": ["dotnet", "test", "tests/A.Tests/A.Tests.csproj"], "projects": ["tests/A.Tests/A.Tests.csproj"]},
                {"id": "test.b", "suite": True, "command": ["dotnet", "test", "tests/B.Tests/B.Tests.csproj"], "projects": ["tests/B.Tests/B.Tests.csproj"]},
            ],
            "modules": [
                {"id": "mod-a", "layer": "Plugins & Features", "owner": "C", "inputs": ["src/A/**"], "projects": ["src/A/A.csproj"]},
                {"id": "mod-b", "layer": "Plugins & Features", "owner": "C", "inputs": ["src/B/**"], "projects": ["src/B/B.csproj"]},
                {"id": "tests-a", "layer": "Tests & Verification", "owner": "C", "inputs": ["tests/A.Tests/**"], "projects": ["tests/A.Tests/A.Tests.csproj"]},
                {"id": "tests-b", "layer": "Tests & Verification", "owner": "C", "inputs": ["tests/B.Tests/**"], "projects": ["tests/B.Tests/B.Tests.csproj"]},
                {"id": "cfg", "layer": "Tooling & Verification", "owner": "Coordinator", "inputs": ["App.slnx"], "escalate": "Solution changed"},
            ],
        }, repo.root)
        base_sha = repo.commit("initial")

        def run_plan():
            snap = changes.collect(repo.root, base_sha)
            after_tree = graph.work_tree(repo.root)
            self.assertTrue(planner.needs_prior(snap, after_tree))
            prior_tree = graph.commit_tree(repo.root, base_sha)
            cur_g = graph.build(after_tree, manifest)
            pri_g = graph.build(prior_tree, manifest)
            return planner.compose(snap, cur_g, pri_g, manifest, before_tree=prior_tree, after_tree=after_tree)

        # 1. Intra-module git mv preserves mod-a owner and test.a
        repo.git("mv", "src/A/One.cs", "src/A/OneMoved.cs")
        plan_intra = run_plan()
        self.assertEqual("affected", plan_intra["mode"])
        self.assertIn("test.a", {c["check"] for c in plan_intra["checks"]})
        repo.git("reset", "--hard", "-q", base_sha)

        # 2. Cross-module git mv takes union of mod-a and mod-b (both test.a and test.b)
        repo.git("mv", "src/A/One.cs", "src/B/OneMoved.cs")
        plan_cross = run_plan()
        self.assertEqual("affected", plan_cross["mode"])
        self.assertTrue({"test.a", "test.b"} <= {c["check"] for c in plan_cross["checks"]})
        repo.git("reset", "--hard", "-q", base_sha)

        # 3. Owned git rm merges prior graph and keeps test.a
        repo.git("rm", "-q", "src/A/One.cs")
        plan_del = run_plan()
        self.assertEqual("affected", plan_del["mode"])
        self.assertIn("test.a", {c["check"] for c in plan_del["checks"]})
        repo.git("reset", "--hard", "-q", base_sha)

        # 4. Unowned git rm escalates to mode=full
        repo.git("rm", "-q", "orphan/Ghost.cs")
        plan_unowned = run_plan()
        self.assertEqual("full", plan_unowned["mode"])
        self.assertTrue(any("no owner" in e["reason"] for e in plan_unowned["escalations"]))

    def test_rollback_escalation_forces_full_validation_and_runner_refuses_exit_4(self):
        rolled = copy.deepcopy(self.manifest)
        for mod in rolled["modules"]:
            if mod["id"] == "native-geometry":
                mod["escalate"] = "Rollback drill: restored full validation while missed edge is repaired"
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="rollback-drill", source="fixture")
        snap = changes.Snapshot(base, fingerprint="5" * 64)
        snap.add("native/ravia_geometry/src/overlay.rs", "unstaged: modified")
        plan = planner.compose(snap, self.graph, self.graph, rolled)
        self.assertEqual("full", plan["mode"])
        self.assertEqual({"ci.full"}, {c["check"] for c in plan["checks"]})
        self.assertTrue(any("Rollback drill" in e["reason"] for e in plan["escalations"]))
        # Runner refusal lines name escalation reason and full command
        refusal = "\n".join(runner.refuse_full(plan))
        self.assertIn("Rollback drill", refusal)
        self.assertIn("make ci", refusal)

    def test_planner_and_runner_status_notes_match_across_all_three_activation_states(self):
        # State 1: Pre-activation (verified_sha is None)
        pre = changes.Baseline(sha="a" * 40, head="b" * 40, branch="topic", source="explicit BASE", verified=None).report()
        note_pre = planner.baseline_status_note(pre)
        self.assertEqual(note_pre, runner.status_prefix({"baseline": pre}))
        self.assertIn("pre-activation", note_pre)
        self.assertIn(changes.VERIFIED_REF, note_pre)

        # State 2: Post-V3 seeded ref and comparing directly against verified SHA
        post_verified = changes.Baseline(
            sha="a" * 40, head="b" * 40, branch="main", source=changes.VERIFIED_REF, verified="a" * 40
        ).report()
        note_ver = planner.baseline_status_note(post_verified)
        self.assertEqual(note_ver, runner.status_prefix({"baseline": post_verified}))
        self.assertIn("Tiered local/task validation active against verified baseline aaaaaaaaaaaa", note_ver)
        self.assertNotIn("pre-activation", note_ver)

        # State 3: Post-V3 seeded ref, but comparing against an unverified task BASE
        post_task = changes.Baseline(
            sha="c" * 40, head="b" * 40, branch="topic", source="explicit BASE", verified="a" * 40
        ).report()
        note_task = planner.baseline_status_note(post_task)
        self.assertEqual(note_task, runner.status_prefix({"baseline": post_task}))
        self.assertIn("verified integration baseline aaaaaaaaaaaa", note_task)
        self.assertIn("unverified explicit BASE cccccccccccc", note_task)
        self.assertNotIn("pre-activation", note_task)

        # State 3b: Post-V3 seeded ref, unusable baseline (e.g., detached HEAD without BASE)
        post_bad = changes.Baseline(
            sha=None, head="b" * 40, branch=None, source="none", verified="a" * 40,
            problems=["HEAD is detached"],
        ).report()
        note_bad = planner.baseline_status_note(post_bad)
        self.assertEqual(note_bad, runner.status_prefix({"baseline": post_bad}))
        self.assertIn("unusable; full validation is required", note_bad)


if __name__ == "__main__":
    unittest.main()
