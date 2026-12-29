"""Edges that are easy to lose: analyzers, conditional references, generated code and files without a commit."""

from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import changes
import graph
import planner

ROOT = Path(__file__).resolve().parents[3]


def project(*references, body=""):
    return ('<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>' + "".join(
        f'<ProjectReference Include="../../{path}" {extra} />' for path, extra in references) + f"</ItemGroup>{body}</Project>")


class SyntheticEdgeTests(unittest.TestCase):
    """Small repositories in memory, so that each case has exactly one way to its consumer."""

    def reached(self, files, changed):
        listed = "".join(f'<Project Path="{path}" />' for path in files if path.endswith(".csproj"))
        files = {"App.slnx": f"<Solution>{listed}</Solution>", **files}
        tree = graph.Tree(files.keys(), lambda paths: {path: files[path].encode() for path in paths})
        built = graph.build(tree, {"solution": "App.slnx", "graph": {}})
        self.assertEqual([], built.unresolved)
        return {Path(node).name for node in built.impact(
            {node: (changed, edge) for node, edge in built.direct(changed).items()})}

    def test_a_project_that_is_only_an_analyzer_reaches_what_it_compiles(self):
        files = {"src/Gen/Gen.csproj": project(), "src/Gen/Gen.cs": "class Gen;", "src/Other/Other.csproj": project(),
                 "tests/App/App.csproj": project(("src/Gen/Gen.csproj", 'OutputItemType="Analyzer" ReferenceOutputAssembly="false"'))}
        self.assertEqual({"Gen.csproj", "App.csproj"}, self.reached(files, "src/Gen/Gen.cs"))

    def test_an_analyzer_named_in_an_imported_file_counts_too(self):
        files = {"src/Gen/Gen.csproj": project(), "src/Gen/Gen.cs": "class Gen;",
                 "src/Lib/Lib.targets": project(("src/Gen/Gen.csproj", 'OutputItemType="Analyzer"')),
                 "tests/App/App.csproj": '<Project><Import Project="../../src/Lib/Lib.targets" /></Project>'}
        self.assertIn("App.csproj", self.reached(files, "src/Gen/Gen.cs"))

    def test_conditional_references_always_count(self):
        """A plan does not know the RID or the properties of a later build."""
        for condition in ("'$(RuntimeIdentifier)' == 'android-arm64'", "$(Features.Contains('three'))", "'$(X)' != ''",
                          "$([MSBuild]::IsOSPlatform('Windows'))"):
            files = {"src/Os/Os.csproj": project(), "src/Os/Os.cs": "class Os;",
                     "src/App/App.csproj": project(("src/Os/Os.csproj", f'Condition="{condition}"')),
                     "src/Two/Two.csproj": '<Project><Choose><When Condition="' + condition + '"><ItemGroup>'
                                           '<ProjectReference Include="../Os/Os.csproj" /></ItemGroup></When></Choose></Project>'}
            with self.subTest(condition):
                self.assertEqual({"Os.csproj", "App.csproj", "Two.csproj"}, self.reached(files, "src/Os/Os.cs"))

    def test_several_projects_in_one_reference_all_count(self):
        files = {f"src/{name}/{name}.csproj": project() for name in ("A", "B")} | {
            "src/A/A.cs": "class A;", "src/B/B.cs": "class B;",
            "src/App/App.csproj": project(("src/A/A.csproj;../../src/B/B.csproj", ""))}
        for name in ("A", "B"):
            self.assertEqual({f"{name}.csproj", "App.csproj"}, self.reached(files, f"src/{name}/{name}.cs"))

    def test_a_crate_for_one_target_or_feature_reaches_its_users(self):
        crate = '[package]\nname = "{}"\nversion = "0.1.0"\n{}'
        files = {"native/Cargo.toml": '[workspace]\nmembers = ["app", "os", "extra"]\n',
                 "native/app/Cargo.toml": crate.format("app", '[features]\nextra = ["dep:extra"]\n'
                                                       '[dependencies]\nextra = { path = "../extra", optional = true }\n'
                                                       "[target.'cfg(target_os = \"ios\")'.dependencies]\n"
                                                       'os = { path = "../os" }\n'),
                 "native/os/Cargo.toml": crate.format("os", ""), "native/extra/Cargo.toml": crate.format("extra", ""),
                 "native/app/src/lib.rs": "", "native/os/src/lib.rs": "", "native/extra/src/lib.rs": ""}
        tree = graph.Tree(files.keys() | {"App.slnx"}, lambda paths: {path: files.get(path, "<Solution />").encode() for path in paths})
        built = graph.build(tree, {"solution": "App.slnx", "graph": {}})
        for name, user in (("os", "native/app/Cargo.toml"), ("extra", "native/app/Cargo.toml#extra")):
            path = f"native/{name}/src/lib.rs"
            self.assertIn(user, built.impact({node: (path, edge) for node, edge in built.direct(path).items()}))


class LiveEdgeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.manifest = planner.load_manifest(ROOT)
        cls.tree = graph.work_tree(ROOT)
        cls.graph = graph.build(cls.tree, cls.manifest)

    def plan(self, path, state="unstaged: modified", current=None):
        snapshot = changes.Snapshot(changes.Baseline("a" * 40, "b" * 40, "topic", "test"), fingerprint="f" * 64)
        snapshot.add(path, state)
        return planner.compose(snapshot, current or self.graph, self.graph, self.manifest)

    def suites(self, plan):
        return {item["check"] for item in plan["checks"] if item["check"].startswith("test.")}

    def test_generator_inputs_reach_the_code_made_from_them(self):
        """Markup, texts and a crate become C# during the build. No file in the repository shows it."""
        cases = {"samples/Ravia.Samples.M4b/M5c1MapsPage.ravia": {"test.integration"},
                 "samples/Ravia.Samples.M4b/l10n/showcase_pl.arb": {"test.integration"},
                 "samples/Ravia.Samples.M6b/rust/src/lib.rs": {"test.rust"},
                 "samples/Ravia.Samples.M6b/rust/uniffi.toml": {"test.rust"},
                 "tools/postprocess_rust_bindings.py": {"test.rust"},
                 "tools/ravia-rust-bindgen.sh": {"test.rust"}}
        for path, wanted in cases.items():
            with self.subTest(path):
                self.assertIn(path, self.tree.files)
                plan = self.plan(path)
                self.assertEqual("affected", plan["mode"])
                self.assertLessEqual(wanted, self.suites(plan))
                self.assertNotIn("test.maps", self.suites(plan))

    def test_a_new_file_that_git_does_not_track_is_planned_like_any_other(self):
        for path, mode, wanted in (("src/Ravia.Controls/Inputs/BrandNew.cs", "affected", "test.controls"),
                                   ("native/ravia_frame/src/brand_new.rs", "affected", "test.native.frame"),
                                   ("tests/Ravia.Sqlite.Tests/BrandNewTests.cs", "affected", "test.sqlite"),
                                   ("src/Ravia.Brand/New.cs", "full", None)):
            with self.subTest(path):
                tree = graph.Tree(self.tree.files | {path}, lambda paths, new=path: {
                    **self.tree.read([one for one in paths if one != new]), **({new: b""} if new in paths else {})})
                plan = self.plan(path, "untracked", graph.build(tree, self.manifest))
                self.assertEqual(mode, plan["mode"])
                if wanted:
                    self.assertIn(wanted, self.suites(plan))
                    scope = plan["edit_classifications"].get(path, {}).get("scope")
                    self.assertNotEqual("private", scope, "Nothing proves that a new file changes no surface")


if __name__ == "__main__":
    unittest.main()
