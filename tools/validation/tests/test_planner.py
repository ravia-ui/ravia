"""Expected selections for this repository, written before the rules that produce them."""

import json
import os
import posixpath
import re
from pathlib import Path
import subprocess
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes
import graph
import planner
from gitfixture import Repo

ROOT = Path(__file__).resolve().parents[3]
LSP = "src/Ravia.LanguageServer/Program.cs"
LSP_TEST = "tests/Ravia.LanguageServer.Tests/WorkspaceAndDiscoveryTests.cs"
ANDROID = "src/Ravia.Host.Android.Core/FrameDeliveryWatch.cs"
SUITES = {"test.ravia", "test.rendering", "test.tools", "test.a2ui", "test.video", "test.audio", "test.camera",
          "test.webview", "test.billing", "test.push", "test.integration", "test.rust", "test.sqlite", "test.portable", "test.macos", "test.compiler",
          "test.language-server", "test.web", "test.three", "test.samples.m10", "test.three.video",
          "test.samples.m2a2", "test.samples.m14", "test.samples.m15", "test.samples.m16", "test.samples.m16.web",
          "test.samples.m7d.web"}
IDE = {"ide.rider-bundle", "ide.vscode-bundle", "ide.tests"}


class RealRepository(unittest.TestCase):
    """The tracked project files with simulated edits. Nothing in the checkout is touched."""

    @classmethod
    def setUpClass(cls):
        cls.manifest = planner.load_manifest(ROOT)
        cls.tree = graph.work_tree(ROOT)
        cls.graph = graph.build(cls.tree, cls.manifest)

    def plan(self, *paths, current=None, prior=None, problems=()):
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="topic", source="test",
                                problems=list(problems))
        snapshot = changes.Snapshot(base, fingerprint="f" * 64)
        for path in paths:
            snapshot.add(path, "committed: modified")
        return planner.compose(snapshot, current or self.graph, prior or self.graph, self.manifest)

    def ids(self, plan, section="checks"):
        return {check["check"] for check in plan[section]}

    def assert_full(self, plan, reason):
        self.assertEqual("full", plan["mode"])
        self.assertIn("ci.full", self.ids(plan))
        self.assertLessEqual({"aot.desktop", "aot.mobile-android", "aot.mobile-ios", "docs.build",
                              "package.verify", "web.e2e", "validation.selftest"} | IDE,
                             self.ids(plan, "integration_extras"))
        self.assertIn(reason, " ".join(item["reason"] for item in plan["escalations"]))

    # Selections named in the assignment

    def test_required_filtered_suite_does_not_replace_an_independent_scan(self):
        for suite, scan in (("test.tools", "scan.project-files"), ("test.rendering", "scan.project-files-hosts"),
                            ("test.compiler", "scan.render-signature")):
            with self.subTest(suite=suite):
                composer = planner.Composer(None, self.graph, self.graph, self.manifest)
                composer.select(scan, "A second edit reaches this scan")
                composer.add_cases(suite, "Other", "FullyQualifiedName~Other", "First edit")
                composer.settle_suites()
                self.assertTrue(composer.selected[suite, ""]["required"])
                self.assertIn((scan, ""), composer.selected)
                composer.whole[suite].add("Unfiltered run")
                composer.settle_suites()
                self.assertNotIn((scan, ""), composer.selected)

    def test_native_consumers_only_fold_into_required_full_coverage(self):
        composer = planner.Composer(None, self.graph, self.graph, self.manifest)
        composer.select("test.native.consumers", "Selected consumers")
        composer.select("rust.coverage.default", "Deferred integration", required=False)
        composer.settle_suites()
        self.assertIn(("test.native.consumers", ""), composer.selected)
        composer.select("rust.coverage.default", "Required coverage", required=True)
        composer.settle_suites()
        self.assertNotIn(("test.native.consumers", ""), composer.selected)

    def test_language_server_test_edit_selects_only_its_project(self):
        # Without a file diff, a tests/**/*.cs edit conservatively selects full validation.selftest.
        plan = self.plan(LSP_TEST)
        self.assertEqual("affected", plan["mode"])
        self.assertEqual({"fmt.managed", "test.language-server", "validation.selftest"}, self.ids(plan))
        self.assertEqual(["tests/Ravia.LanguageServer.Tests/Ravia.LanguageServer.Tests.csproj"],
                         [item["node"] for item in plan["affected"]])
        # With a benign body-only diff (no repo path or process change), only the 4 self-tests run.
        orig = (ROOT / LSP_TEST).read_text(encoding="utf-8-sig")
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="topic", source="test")
        snap = changes.Snapshot(base, fingerprint="f" * 64)
        snap.add(LSP_TEST, "committed: modified")
        benign = planner.compose(snap, self.graph, self.graph, self.manifest,
                                 file_diffs={LSP_TEST: (orig, orig + "\n// benign note\n")})
        self.assertEqual("affected", benign["mode"])
        self.assertEqual({"fmt.managed", "test.language-server", "validation.test-sources"}, self.ids(benign))

    def test_language_server_edit_adds_the_editor_bundles(self):
        plan = self.plan(LSP)
        self.assertEqual({"fmt.managed", "test.language-server"} | IDE, self.ids(plan))
        self.assertFalse(any(name.startswith(("aot.", "rust.", "web."))
                             for name in self.ids(plan, "integration_extras")))

    def test_language_server_file_read_by_another_suite_adds_only_those_cases(self):
        plan = self.plan("src/Ravia.LanguageServer/Handlers/CompletionHandler.cs")
        check, = [item for item in plan["checks"] if item["check"] == "test.samples.m16"]
        self.assertEqual("FullyQualifiedName~LaneBM16ShowcaseTests", check["filter"])
        self.assertIn("FILTER=FullyQualifiedName~LaneBM16ShowcaseTests", check["command"])

    def test_linked_android_source_selects_managed_cases_and_phone_hosts(self):
        plan = self.plan(ANDROID)
        suite, = [item for item in plan["checks"] if item["check"] == "test.portable"]
        self.assertIsNone(suite["filter"])
        self.assertIn("android-core-frame", [item["group"] for item in suite["focus"]])
        self.assertIn("src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj",
                      [item["subject"] for item in plan["checks"]])
        extras = self.ids(plan, "integration_extras")
        self.assertLessEqual({"build.android", "aot.mobile-android"}, extras)
        self.assertNotIn("aot.mobile-ios", extras)

    def test_compiler_edit_reaches_its_broad_consumers(self):
        plan = self.plan("src/Ravia.Compiler/RaviaRazorGenerator.cs")
        self.assertEqual("affected", plan["mode"])
        self.assertLessEqual({"test.rendering", "test.tools", "test.a2ui", "test.compiler", "test.language-server", "test.web",
                              "test.three", "test.portable"}, self.ids(plan))
        self.assertLessEqual({"aot.M1", "aot.M16", "aot.mobile-android", "aot.mobile-ios",
                              "docs.build", "native.modes", "web.e2e"} | IDE,
                             self.ids(plan, "integration_extras"))

    def test_sqlite_edits_reach_generated_rows_samples_and_packages(self):
        for path in ("src/Ravia.Sqlite/buildTransitive/Ravia.Sqlite.targets",
                     "src/Ravia.Sqlite.Generators/Ravia.Sqlite.Generators.csproj"):
            with self.subTest(path):
                plan = self.plan(path)
                nodes = {item["node"].rsplit("/", 1)[-1] for item in plan["affected"]}
                self.assertLessEqual({"Ravia.Samples.M2c.csproj", "Ravia.Samples.M2c.iOS.csproj",
                                      "Ravia.Samples.M2c.Android.csproj",
                                      "Ravia.Samples.M8c2a.csproj", "Ravia.Host.MacOS.Tests.csproj",
                                      "Ravia.Learn.Snippets.csproj"}, nodes)
                self.assertLessEqual({"test.macos", "test.sqlite", "test.tools"}, self.ids(plan))
                self.assertFalse({"test.ravia", "test.rendering", "test.web", "test.three", "test.language-server"} & self.ids(plan))
                self.assertLessEqual({"aot.M2c", "aot.mobile-android", "aot.mobile-ios",
                                      "docs.build", "package.pack", "package.verify"},
                                     self.ids(plan, "integration_extras"))

    def test_maps_edit_reaches_native_and_web_adapters(self):
        plan = self.plan("src/Ravia.Maps/Ravia.Maps.csproj")
        self.assertLessEqual({"test.rendering", "test.maps", "test.maplibre", "test.web"}, self.ids(plan))
        self.assertNotIn("test.three", self.ids(plan))
        self.assertLessEqual({"aot.M5c2", "web.e2e", "web.parity", "docs.build", "package.verify"},
                             self.ids(plan, "integration_extras"))

    def test_three_crate_edit_selects_both_cargo_configurations_and_its_devices(self):
        plan = self.plan("native/ravia_three/src/scene.rs")
        self.assertLessEqual({"fmt.rust", "rust.lint.default", "rust.lint.three",
                              "rust.coverage.default", "rust.coverage.three", "test.three"},
                             self.ids(plan))
        self.assertFalse({"rust.lint.no-software", "test.web", "test.language-server"} & self.ids(plan))
        # This class evaluates the M10 project. Tests that only read project files stay out.
        filters = {item["check"]: item["filter"] for item in plan["checks"] if item["check"] in ("test.ravia", "test.rendering", "test.tools", "test.integration")}
        self.assertEqual({"test.integration": "FullyQualifiedName~LaneEM9IsolatedBuildsAndNativeModesTests"}, filters)
        self.assertLessEqual({"aot.M10", "aot.mobile-android", "aot.mobile-ios", "rust.mobile",
                              "build.android-three", "build.ios-three"},
                             self.ids(plan, "integration_extras"))
        self.assertNotIn("aot.M1", self.ids(plan, "integration_extras"))

    def test_shared_build_inputs_escalate(self):
        for path in ("Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props",
                     "global.json", "Makefile", "RaviaUi.slnx", "tools/validation/planner.py",
                     "src/Ravia.App/buildTransitive/Ravia.App.Native.targets",
                     "src/Ravia.App/msbuild/Ravia.Native.SourceBuild.proj",
                     "tools/Ravia.Analyzers/NullableOutDiscardAnalyzer.cs"):
            with self.subTest(path):
                self.assert_full(self.plan(path), path)

    def test_unknown_files_escalate_even_beside_known_ones(self):
        for path in ("src/Ravia.Brand.New/Thing.cs", "mystery.bin", "tools/new-script.sh"):
            with self.subTest(path):
                plan = self.plan(LSP_TEST, path)
                self.assert_full(plan, f"{path} has no owner")
                self.assertIn(LSP_TEST, [item["path"] for item in plan["changed"]])

    def overlay(self, removed=(), added=None):
        added = added or {}
        return graph.Tree((self.tree.files - set(removed)) | set(added),
                          lambda paths: {**self.tree.read([p for p in paths if p not in added]),
                                         **{p: added[p] for p in paths if p in added}})

    def test_renaming_or_deleting_a_linked_source_keeps_its_former_consumers(self):
        tests = "tests/Ravia.Portable.Tests/Ravia.Portable.Tests.csproj"
        text = self.tree.read([tests])[tests]
        unlinked = b"\n".join(line for line in text.splitlines() if b"FrameDeliveryWatch" not in line)
        renamed = "src/Ravia.Host.Android.Core/DeliveryWatch.cs"
        cases = {"deleted": (self.overlay([ANDROID], {tests: unlinked}), [ANDROID]),
                 "link kept": (self.overlay([ANDROID]), [ANDROID]),
                 "renamed": (self.overlay([ANDROID], {tests: unlinked, renamed: b""}),
                             [ANDROID, renamed])}
        for name, (tree, paths) in cases.items():
            with self.subTest(name):
                # Without the csproj in the change list, only the prior graph knows the link.
                plan = self.plan(*paths, current=graph.build(tree, self.manifest))
                self.assertIn("test.portable", self.ids(plan))
                self.assertIn("aot.mobile-android", self.ids(plan, "integration_extras"))

    def test_a_deleted_file_nobody_owned_escalates(self):
        self.assert_full(self.plan("src/Ravia.Removed/Old.cs"), "former owner")

    def test_mixed_inputs_keep_every_applicable_rule(self):
        parts = [self.plan(path) for path in (LSP, ANDROID, "native/ravia_three/src/scene.rs")]
        mixed = self.plan(LSP, ANDROID, "native/ravia_three/src/scene.rs")
        for section in ("checks", "integration_extras"):
            wanted = {(item["check"], item["subject"]) for part in parts for item in part[section]}
            found = {(item["check"], item["subject"]) for name in ("checks", "integration_extras")
                     for item in mixed[name]}
            self.assertEqual(set(), wanted - found)

    # Rules that keep the plan honest

    def test_baseline_problems_and_empty_changes(self):
        self.assert_full(self.plan(LSP, problems=["No baseline"]), "No baseline")
        self.assert_full(self.plan(problems=["No baseline"]), "No baseline")
        empty = self.plan()
        self.assertEqual("none", empty["mode"])
        self.assertIn("no new integration evidence", " ".join(empty["notes"]))

    def test_unsupported_import_escalates(self):
        project = "src/Ravia.Fx/Ravia.Fx.csproj"
        text = self.tree.read([project])[project]
        for extra in (b'<Import Project="$(Mystery)/x.targets" />', b'<Import Project="gone.props" />',
                      b'<ItemGroup><Compile Include="$(Mystery)/x.cs" /></ItemGroup>',
                      b'<ItemGroup><ProjectReference Include="$(Mystery).csproj" /></ItemGroup>',
                      b"<broken"):
            with self.subTest(extra):
                tree = self.overlay(added={project: text.replace(b"</Project>", extra + b"</Project>")})
                self.assert_full(self.plan(LSP_TEST, current=graph.build(tree, self.manifest)), project)

    def test_a_project_missing_from_the_solution_escalates(self):
        path = "src/Ravia.Fx/Extra/Extra.csproj"
        tree = self.overlay(added={path: b'<Project Sdk="Microsoft.NET.Sdk" />'})
        self.assert_full(self.plan(LSP_TEST, current=graph.build(tree, self.manifest)), path)

    def test_a_manifest_that_does_not_match_the_projects_escalates(self):
        crate = "native/ravia_native/extra/Cargo.toml"
        added = self.overlay(added={crate: b'[package]\nname = "extra"\n'})
        self.assert_full(self.plan(LSP_TEST, current=graph.build(added, self.manifest)), crate)
        gone = "tools/Ravia.Web.DevHost/Ravia.Web.DevHost.csproj"
        self.assert_full(self.plan(LSP_TEST, current=graph.build(self.overlay([gone]), self.manifest)),
                         f"{gone} is listed in")

    def test_every_tracked_file_has_one_owner_and_leads_to_a_check(self):
        tracked = changes.split(changes.git(ROOT, "ls-files", "-z"))
        owners = {path: planner.owners(self.manifest, path) for path in tracked}
        self.assertEqual({}, {path: found for path, found in owners.items() if len(found) != 1})
        for path in tracked:
            plan = self.plan(path)
            self.assertTrue(plan["checks"], path)
            uncovered = [item for item in plan["escalations"] if "leads to no check" in item["reason"]]
            self.assertEqual([], uncovered)

    def test_the_repository_graph_has_no_unresolved_edges(self):
        self.assertEqual([], self.graph.unresolved)

    def test_consecutive_paths_in_a_test_are_all_read(self):
        """A list of whole paths once hid every path after the first."""
        source = "tests/Ravia.Tests/ListedPathsTests.cs"
        text = (b'class ListedPathsTests { [Fact] void A() { Read("src/Ravia.Fx/Ravia.Fx.csproj",'
                b' "src/Ravia.Lottie/Ravia.Lottie.csproj"); Path.Combine("src", "Ravia.Maps",'
                b' "Ravia.Maps.csproj"); } }')
        built = graph.build(self.overlay(added={source: text}), self.manifest)
        self.assertEqual({"src/Ravia.Fx/Ravia.Fx.csproj", "src/Ravia.Lottie/Ravia.Lottie.csproj",
                          "src/Ravia.Maps/Ravia.Maps.csproj"},
                         {item.target for item in built.readers if item.test == source})

    def test_paths_built_in_pieces_are_read_too(self):
        """Each of these forms once hid a test from the plan."""
        source = "tests/Ravia.Tests/PiecesTests.cs"
        text = (b'class PiecesTests { [Fact] void A() { string src = Path.Combine(root, "src");'
                b' Path.Combine(src, "Ravia.Maps", "Ravia.Maps.csproj"); Read("Ravia.Fx/Ravia.Fx.csproj");'
                b' foreach (string name in new[] { "Ravia.Lottie", "Ravia.Video" }) Path.Combine(src, name); } }')
        built = graph.build(self.overlay(added={source: text}), self.manifest)
        self.assertEqual({"src/Ravia.Maps/Ravia.Maps.csproj", "src/Ravia.Fx/Ravia.Fx.csproj",
                          "src/Ravia.Lottie", "src/Ravia.Video"},
                         {item.target for item in built.readers if item.test == source})
        names = b'class PiecesTests { [Fact] void A() { Assert.Equal("Ravia.Lottie", assembly.Name); } }'
        built = graph.build(self.overlay(added={source: names}), self.manifest)
        self.assertEqual([], [item.target for item in built.readers if item.test == source])

    def test_known_readers_of_phone_and_sample_files_are_selected(self):
        cases = {
            "src/Ravia.Audio.Android/AndroidAudioPlayer.cs": ("test.tools", "AndroidListenerLifetimeTests"),
            "src/Ravia.Audio.Android/AndroidAudioCapture.cs": ("test.tools", "LaneDW3aReviewRound2Tests"),
            "src/Ravia.WebView.Android/AndroidWebViewInstance.cs": ("test.tools", "LaneDW3aReviewRound2Tests"),
            "src/Ravia.Billing.Android/native/build.gradle.kts": ("test.tools", "LaneDW3bBoundaryAbiAndZeroGcTests"),
            "src/Ravia.Host.Android.Core/RaviaView.cs": ("test.tools", "AndroidListenerLifetimeTests"),
            "src/Ravia.Camera.Android/AndroidCameraService.cs": ("test.tools", "AndroidListenerLifetimeTests"),
            "samples/Ravia.Samples.M2b/Ravia.Samples.M2b.csproj": ("test.macos", "M9CoverageHardeningTests"),
            "samples/Ravia.Samples.M2c.iOS/Ravia.Samples.M2c.iOS.csproj": ("test.integration", "MobileNativeAotDefaultsTests"),
            "src/Ravia.Host.iOS/Ravia.Host.iOS.csproj": ("test.integration", "MobileNativeAotDefaultsTests"),
            "src/Ravia.Bridge.MauiEssentials/Ravia.Bridge.MauiEssentials.csproj":
                ("test.tools", "LaneEW4aCngConfigPluginsTests")}
        for path, (suite, name) in cases.items():
            with self.subTest(path):
                found = [item for item in self.plan(path)["checks"] if item["check"] == suite]
                self.assertEqual(1, len(found))
                self.assertIn(name, [case["group"] for case in found[0]["focus"]])
                self.assertIn(name, found[0]["filter"] or name)

    def test_a_project_that_is_only_named_is_not_read(self):
        """Two portable classes list host names that must not appear in project files."""
        cases = {"src/Ravia.Cli/Commands/AddCommand.Web.cs": False, "src/Ravia.Cli/Ravia.Cli.csproj": True}
        for path, wanted in cases.items():
            with self.subTest(path):
                self.assertEqual(wanted, "test.portable" in self.ids(self.plan(path)))

    def test_a_sample_assembly_that_tests_load_is_built_by_that_suite(self):
        sample = "samples/Ravia.Samples.M4b/Ravia.Samples.M4b.csproj"
        plan = self.plan("samples/Ravia.Samples.M4b/Program.cs")
        suite, = [item for item in plan["checks"] if item["check"] == "test.integration"]
        self.assertIn("LaneCW4NavLinkAndUniversalLinksTests", suite["filter"])
        self.assertIn(sample, suite["builds"])
        self.assertEqual([sample], [item["subject"] for item in plan["checks"] if item["check"] == "build.strict"])
        self.assertEqual([], plan["prerequisites"][1:], "Only the compiler for the format check")

    def test_a_deleted_file_keeps_the_tests_that_read_it(self):
        path = "src/Ravia.Audio.Android/AndroidAudioPlayer.cs"
        plan = self.plan(path, current=graph.build(self.overlay([path]), self.manifest))
        suite, = [item for item in plan["checks"] if item["check"] == "test.tools"]
        self.assertIn("AndroidListenerLifetimeTests", [case["group"] for case in suite["focus"]])

    def test_generated_web_apps_are_checked_in_the_browser(self):
        for path in ("templates/Ravia.Templates/content/ravia-app/Web/Program.cs",
                     "src/Ravia.App/buildTransitive/Ravia.App.targets"):
            self.assertIn("web.e2e", self.ids(self.plan(path), "integration_extras"), path)

    def test_files_packed_from_other_folders_require_a_pack(self):
        """MSBuild lists these as inputs of the package, but no build compiles them."""
        found = set()
        projects = [path for path in self.graph.nodes if path.endswith(".csproj")]
        for project, raw in self.tree.read(projects).items():
            for tag in re.findall(r"<None\s[^>]*>", raw.decode("utf-8-sig")):
                path = re.search(r'Include="(\.\./[^"$*]+)"', tag)
                if path and 'Pack="true"' in tag:
                    found.add(posixpath.normpath(posixpath.join(posixpath.dirname(project), path[1])))
        self.assertIn("tools/ravia-rust-bindgen.sh", found)
        for path in sorted(found & self.tree.files):
            plan = self.plan(path)
            self.assertTrue(any(name.startswith("package.pack")
                                for name in self.ids(plan) | self.ids(plan, "integration_extras")), path)

    def test_optional_packages_are_packed_by_a_command_that_includes_them(self):
        script = (ROOT / "tools/pack-nuget.sh").read_text()
        optional = script[script.index("CAMERA_PROJECTS=("):script.index("python3 - ")]
        wanted = set(re.findall(r"src/[\w./-]+\.csproj", optional))
        check = self.manifest["checks"]["package.pack-optional"]
        self.assertEqual(wanted, set(check["projects"]))
        options = check["command"][check["command"].index("tools/pack-nuget.sh") + 1:]
        self.assertLessEqual(set(options), set(re.findall(r"--include-[\w-]+", script)))
        self.assertFalse(wanted & set(self.manifest["checks"]["package.pack"]["projects"]))
        for path, others in {"src/Ravia.Three/Ravia.Three.nuspec": {"package.verify-three"},
                             "src/Ravia.Native.Three.ios/Ravia.Native.Three.ios.csproj": {"package.verify-three"},
                             "src/Ravia.Billing.Android/native/build.gradle.kts": set()}.items():
            with self.subTest(path):
                extras = self.ids(self.plan(path), "integration_extras")
                self.assertLessEqual({"package.pack-optional"} | others, extras)
                self.assertNotIn("package.pack", extras)

    def test_model_fixtures_run_the_tool_that_writes_them(self):
        plan = self.plan("assets/fixtures/models/gltf/optimized/everything.source.glb")
        self.assertLessEqual({"model.test", "test.three"}, self.ids(plan))

    def test_templates_and_packaging_require_the_phone_checks(self):
        for path in ("templates/Ravia.Templates/Ravia.Templates.csproj", "tools/pack-nuget.sh"):
            self.assertLessEqual({"aot.mobile-android", "aot.mobile-ios"},
                                 self.ids(self.plan(path), "integration_extras"), path)

    def test_crate_inside_a_project_folder_reaches_the_crate_and_the_project(self):
        plan = self.plan("samples/Ravia.Samples.M6b/rust/src/lib.rs")
        self.assertLessEqual({"fmt.m6b", "rust.lint.m6b", "rust.coverage.m6b", "build.strict"},
                             self.ids(plan))
        self.assertLessEqual({"aot.M6b", "rust.mobile"}, self.ids(plan, "integration_extras"))

    def test_files_embedded_in_learn_pages_require_the_docs_build(self):
        pages = [path for path in self.tree.files if path.startswith("learn/src/content/docs/")
                 and path.endswith((".md", ".mdx"))]
        embedded = set()
        for page, raw in self.tree.read(pages).items():
            for target in re.findall(r"\[!code-\w+\[[^]]*\]\(([^)#?]+)", raw.decode()):
                embedded.add(posixpath.normpath(posixpath.join(posixpath.dirname(page), target)))
        outside = {path for path in embedded if not path.startswith("learn/")}
        self.assertTrue(outside)
        for path in sorted(outside):
            self.assertIn("docs.build", self.ids(self.plan(path), "integration_extras"), path)

    def test_unusual_file_names_stay_on_one_line(self):
        name = "doc/odd\n name\udcff.md"
        plan = self.plan(name)
        self.assertIn("doc/odd\\n name\\udcff.md", planner.render(plan))
        planner.render(plan).encode("ascii")
        self.assertEqual(name, json.loads(json.dumps(plan))["changed"][0]["path"])

    def test_cargo_commands_match_the_makefile(self):
        makefile = (ROOT / "Makefile").read_text()
        values = dict(re.findall(r"^(\w+) := (.*)$", makefile, re.M))
        values["RUST_MANIFEST"] = "native/Cargo.toml"
        expanded = re.sub(r"\$\((\w+)\)", lambda name: values.get(name[1], name[0]), makefile)
        for item in self.manifest["checks"].values():
            command = item["command"]
            if item["cleanup"]:
                command = command[command.index("--") + 1:]
            if "cargo" in command:
                self.assertIn(" ".join(command), expanded, item["id"])

    def test_commands_that_may_build_rust_run_under_the_cleanup(self):
        """`make` starts the runner itself. These need no Rust: format checks of Rust, and one netstandard build."""
        exempt = {"fmt.rust", "fmt.m6b", "prep.compiler"}
        for item in self.manifest["checks"].values():
            for command in filter(None, (item["command"], item["filtered_command"])):
                wrapped = command[:3] == planner.RUNNER
                builds = {"cargo", "dotnet"} & set(item["tools"]) and "make" != command[0] \
                    and item["native_mode"] != "ManagedOnly" and item["id"] not in exempt
                self.assertEqual(bool(builds), wrapped, item["id"])
                if wrapped:
                    self.assertEqual("keep" if item["stage"] == "prerequisite" else "gate", command[3])

    def test_engine_edits_reach_every_layer_that_shares_them(self):
        """The managed and native sides of the engine interface, and a shader."""
        shader = next(path for path in sorted(self.tree.files)
                      if path.startswith("native/ravia_gpu/") and path.endswith(".wgsl"))
        for path in ("native/ravia_native/src/lib.rs", shader, "src/Ravia.Gpu/Ravia.Gpu.csproj"):
            with self.subTest(path):
                plan = self.plan(path)
                self.assertEqual("affected", plan["mode"])
                self.assertLessEqual({"test.ravia", "test.rendering", "test.tools", "test.macos", "test.three", "rust.coverage.default",
                                      "rust.coverage.three"}, self.ids(plan))
                self.assertLessEqual({"aot.M1", "aot.M10", "aot.M16", "aot.mobile-android", "aot.mobile-ios",
                                      "native.modes", "rust.software-optout"},
                                     self.ids(plan, "integration_extras"))

    def test_catalog_matches_the_repository(self):
        makefile = (ROOT / "Makefile").read_text()
        line, = [text for text in makefile.splitlines() if text.startswith("AOT_PROJECTS :=")]
        samples = {path for item in self.manifest["checks"].values()
                   if item["id"].startswith("aot.M") for path in item["projects"]}
        self.assertEqual(set(line.split(":=")[1].split()), samples)
        targets = {text.split(":")[0] for text in makefile.splitlines() if ":" in text}
        for item in self.manifest["checks"].values():
            if item["command"][0] == "make":
                self.assertIn(item["command"][1], targets, item["id"])
            for node in item["projects"]:
                self.assertIn(node, self.graph.nodes, item["id"])
        suites = {node for node in self.graph.nodes if node.endswith(".Tests.csproj")
                  and node in self.graph.solution}
        registered_suites = {name: item for name, item in self.manifest["checks"].items() if item["suite"]}
        self.assertLessEqual(SUITES, set(registered_suites))
        registered_csproj_suites = {path for item in registered_suites.values()
                                    for path in item["projects"] if path.endswith(".csproj")}
        registered_cargo_suites = {path for item in registered_suites.values()
                                   for path in item["projects"] if path.endswith("Cargo.toml")}
        self.assertEqual(suites, registered_csproj_suites)
        self.assertEqual({"native/ravia_frame/Cargo.toml", "native/ravia_geometry/Cargo.toml", "native/ravia_images/Cargo.toml",
                          "native/ravia_native/Cargo.toml", "native/ravia_text/Cargo.toml",
                          "native/ravia_layout/Cargo.toml", "native/ravia_paint/Cargo.toml",
                          "native/ravia_gpu/Cargo.toml", "native/ravia_software/Cargo.toml"}, registered_cargo_suites)
        files = [path for path in self.tree.files if path.startswith("tests/") and path.endswith(".cs")]
        stems = {Path(path).name.split(".")[0] for path in files}
        for module in self.manifest["modules"]:
            for group in module["test_groups"]:
                for term in group["filter"].split("|"):
                    if "~" in term:
                        self.assertIn(term.split("~")[1].split(".")[0], stems, group["id"])

    def test_declared_edges_name_real_nodes_and_are_not_already_discovered(self):
        for module in self.manifest["modules"]:
            for edge in module["consumers"]:
                self.assertIn(edge["node"], self.graph.nodes)
                self.assertTrue(edge["reason"])
            nodes = {node for node in self.graph.nodes
                     if planner.owners(self.manifest, node.split("#")[0]) == [module["id"]]}
            self.assertEqual(nodes, set(module["projects"]), module["id"])

    def test_prerequisites_are_not_treated_as_affected(self):
        plan = self.plan(LSP)
        suite, = [item for item in plan["checks"] if item["check"] == "test.language-server"]
        self.assertIn("src/Ravia.Compiler/Ravia.Compiler.csproj", suite["builds"])
        self.assertNotIn("src/Ravia.Compiler/Ravia.Compiler.csproj",
                         [item["node"] for item in plan["affected"]])

    def test_plan_lists_every_required_field_and_is_reproducible(self):
        plan = self.plan(LSP, ANDROID)
        self.assertLessEqual({"schema_version", "baseline", "source", "changed", "modules",
                              "affected", "checks", "prerequisites", "excluded",
                              "integration_extras", "unresolved", "escalations"}, set(plan))
        again = self.plan(ANDROID, LSP)
        self.assertEqual(json.dumps(plan), json.dumps(again))
        self.assertEqual(planner.render(plan), planner.render(again))
        for item in plan["checks"] + plan["integration_extras"]:
            self.assertTrue(item["reasons"], item["check"])
            self.assertTrue(item["command"])
        chosen = self.ids(plan) | self.ids(plan, "integration_extras")
        self.assertFalse(chosen & {item["check"] for item in plan["excluded"]})


class CommandLine(unittest.TestCase):
    """The real entry point in a small repository that has its own manifest."""

    def setUp(self):
        self.repo = Repo(self)
        self.repo.write("tools/validation/modules.json", json.dumps({
            "schema_version": 1, "solution": "All.slnx", "full": ["ci.full"], "graph": {},
            "templates": {"format": "fmt.managed", "build": "build.strict"},
            "checks": [
                {"id": "ci.full", "stage": "full", "command": ["make", "ci"]},
                {"id": "fmt.managed", "command": ["dotnet", "format", "{subject}", "{files}"]},
                {"id": "build.strict", "command": ["dotnet", "build", "{subject}"]},
                {"id": "test.app", "command": ["dotnet", "test", "tests/App.Tests/App.Tests.csproj"],
                 "projects": ["tests/App.Tests/App.Tests.csproj"], "suite": True}],
            "modules": [
                {"id": "app", "inputs": ["src/App/**"], "projects": ["src/App/App.csproj"]},
                {"id": "app-tests", "inputs": ["tests/App.Tests/**"],
                 "projects": ["tests/App.Tests/App.Tests.csproj"]},
                {"id": "rules", "inputs": ["tools/validation/**", "All.slnx", "Makefile"],
                 "escalate": "The validation rules changed"}]}))
        self.repo.write("All.slnx", '<Solution><Project Path="src/App/App.csproj" />'
                        '<Project Path="tests/App.Tests/App.Tests.csproj" /></Solution>')
        self.repo.write("src/App/App.csproj", '<Project Sdk="Microsoft.NET.Sdk" />')
        self.repo.write("src/App/App.cs", "class App;\n")
        self.repo.write("tests/App.Tests/App.Tests.csproj",
                        '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>'
                        '<ProjectReference Include="../../src/App/App.csproj" /></ItemGroup></Project>')
        self.repo.write("tests/App.Tests/AppTests.cs", "class AppTests;\n")
        self.base = self.repo.commit()

    def run_planner(self, *args, env=None):
        # No -B here. The planner itself must not leave a __pycache__ behind.
        clean = {k: v for k, v in os.environ.items() if k != "PYTHONDONTWRITEBYTECODE"}
        return subprocess.run([sys.executable, str(ROOT / "tools/validation/planner.py"),
                               "--root", str(self.repo.root), *args], capture_output=True, text=True,
                              env={**clean, **(env or {})}, cwd=self.repo.root)

    def plan(self, *args):
        result = self.run_planner("--json", *args)
        self.assertEqual(0, result.returncode, result.stderr)
        return json.loads(result.stdout)

    def test_direct_main_then_dirty_inputs(self):
        self.repo.write("src/App/App.cs", "class Committed;\n")
        self.repo.commit()
        unknown = self.plan()
        self.assertEqual("full", unknown["mode"])
        self.assertIn("recorded verified baseline", unknown["escalations"][0]["reason"])
        self.repo.write("src/App/Staged.cs", "class Staged;\n")
        self.repo.git("add", "-A")
        self.repo.write("tests/App.Tests/AppTests.cs", "class Edited;\n")
        self.repo.write("tests/App.Tests/New.cs", "class Untracked;\n")
        plan = self.plan("--base", self.base)
        self.assertEqual(["src/App/App.cs", "src/App/Staged.cs", "tests/App.Tests/AppTests.cs",
                          "tests/App.Tests/New.cs"], [item["path"] for item in plan["changed"]])
        self.assertEqual(self.base, plan["baseline"]["sha"])
        self.assertEqual("affected", plan["mode"])
        self.assertIn("test.app", [item["check"] for item in plan["checks"]])
        self.assertEqual(self.run_planner("--base", self.base).stdout,
                         self.run_planner("--base", self.base).stdout)

    def test_missing_base_and_broken_manifest_never_look_successful(self):
        plan = self.plan("--base", "missing")
        self.assertEqual(("full", ["ci.full"]),
                         (plan["mode"], [item["check"] for item in plan["checks"]]))
        self.repo.write("tools/validation/modules.json", "{")
        result = self.run_planner()
        self.assertEqual(2, result.returncode)
        self.assertIn("make ci", result.stderr)
        self.assertEqual("", result.stdout)

    def test_deleted_project_uses_the_prior_graph(self):
        self.repo.git("rm", "-qr", "src/App")
        self.repo.write("tests/App.Tests/App.Tests.csproj", '<Project Sdk="Microsoft.NET.Sdk" />')
        self.repo.write("All.slnx", '<Solution><Project Path="tests/App.Tests/App.Tests.csproj" />'
                        "</Solution>")
        plan = self.plan("--base", self.base)
        self.assertEqual("full", plan["mode"])
        path = next(item["path"] for item in plan["affected"]
                    if item["node"] == "tests/App.Tests/App.Tests.csproj")
        self.assertTrue(path)

    def test_edit_during_planning_is_replanned_then_marked_stale(self):
        self.repo.write("src/App/App.cs", "class Edited;\n")
        real = planner.compose
        calls = []

        def edit(*args):
            calls.append(1)
            if len(calls) <= limit:
                self.repo.write("src/App/App.cs", f"class Edit{limit}Number{len(calls)};\n")
            return real(*args)

        with patch.object(planner, "compose", edit):
            limit = 1
            settled = planner.plan(self.repo.root, self.base)
            self.assertEqual((False, "affected", 2), (settled["stale"], settled["mode"], len(calls)))
            calls.clear()
            limit = 99
            moving = planner.plan(self.repo.root, self.base)
        self.assertEqual((True, "full"), (moving["stale"], moving["mode"]))
        self.assertIn("changed while the plan was made", moving["escalations"][-1]["reason"])
        with patch.object(planner, "plan", return_value=moving), patch("builtins.print"):
            self.assertEqual(3, planner.main(["--root", str(self.repo.root)]))

    def test_preview_writes_nothing_and_starts_only_git(self):
        self.repo.write("tests/App.Tests/AppTests.cs", "class Edited;\n")
        os.utime(self.repo.root / "src/App/App.cs", (1, 1))  # A stale index entry invites a refresh.
        fake = self.repo.root.parent / "bin"
        fake.mkdir()
        for name in ("dotnet", "cargo", "make", "node", "pnpm", "npm", "java"):
            tool = fake / name
            tool.write_text(f'#!/bin/sh\ntouch "{fake}/called-{name}"\n')
            tool.chmod(0o755)

        def state(root):
            return {str(path): (path.lstat().st_mtime_ns, path.lstat().st_size,
                                path.read_bytes() if path.is_file() else None)
                    for path in sorted(root.rglob("*"))}

        source = ROOT / "tools/validation"
        before = state(self.repo.root), state(source)
        for args in (["--json"], [], ["--base", self.base], ["--base", self.base, "--json"]):
            result = self.run_planner(*args, env={"PATH": f"{fake}:{os.environ['PATH']}"})
            self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(before, (state(self.repo.root), state(source)))
        self.assertEqual([], list(fake.glob("called-*")))

    def test_same_file_private_vs_public_edit_through_git_plan(self):
        self.repo.write("tools/validation/modules.json", json.dumps({
            "schema_version": 1, "solution": "All.slnx", "full": ["ci.full"], "graph": {},
            "templates": {"format": "fmt.managed", "build": "build.strict"},
            "checks": [
                {"id": "ci.full", "stage": "full", "command": ["make", "ci"]},
                {"id": "fmt.managed", "command": ["dotnet", "format", "{subject}", "{files}"]},
                {"id": "build.strict", "command": ["dotnet", "build", "{subject}"]},
                {"id": "test.app", "command": ["dotnet", "test", "tests/App.Tests/App.Tests.csproj"],
                 "projects": ["tests/App.Tests/App.Tests.csproj"], "suite": True},
                {"id": "test.consumer", "command": ["dotnet", "test", "tests/Consumer.Tests/Consumer.Tests.csproj"],
                 "projects": ["tests/Consumer.Tests/Consumer.Tests.csproj"], "suite": True}],
            "modules": [
                {"id": "app", "inputs": ["src/App/**"], "projects": ["src/App/App.csproj"],
                 "private_inputs": ["src/App/Calc.cs"], "private_checks": ["test.app"]},
                {"id": "app-tests", "inputs": ["tests/App.Tests/**"],
                 "projects": ["tests/App.Tests/App.Tests.csproj"]},
                {"id": "consumer-tests", "inputs": ["tests/Consumer.Tests/**"],
                 "projects": ["tests/Consumer.Tests/Consumer.Tests.csproj"]},
                {"id": "rules", "inputs": ["tools/validation/**", "All.slnx", "Makefile"],
                 "escalate": "The validation rules changed"}]}))
        self.repo.write("All.slnx", '<Solution><Project Path="src/App/App.csproj" />'
                        '<Project Path="tests/App.Tests/App.Tests.csproj" />'
                        '<Project Path="tests/Consumer.Tests/Consumer.Tests.csproj" /></Solution>')
        self.repo.write("tests/Consumer.Tests/Consumer.Tests.csproj",
                        '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>'
                        '<ProjectReference Include="../../src/App/App.csproj" /></ItemGroup></Project>')
        self.repo.write("tests/Consumer.Tests/ConsumerTests.cs", "class ConsumerTests;\n")
        orig = (
            "public static class Calc\n{\n"
            "    public const int DefaultSize = 256;\n"
            "    public static int Wrap(int x)\n    {\n"
            "        int wrapped = x % DefaultSize;\n"
            "        return wrapped;\n"
            "    }\n}\n"
        )
        self.repo.write("src/App/Calc.cs", orig)
        base = self.repo.commit()

        # Private edit: rename local variable `wrapped` -> stays scoped to test.app (excludes test.consumer).
        self.repo.write("src/App/Calc.cs", orig.replace("wrapped", "wrappedVal"))
        priv_plan = self.plan("--base", base)
        self.assertEqual("private", priv_plan["edit_classifications"]["src/App/Calc.cs"]["scope"])
        priv_checks = {c["check"] for c in priv_plan["checks"]}
        self.assertIn("test.app", priv_checks)
        self.assertNotIn("test.consumer", priv_checks)

        # Public edit: change `DefaultSize = 512` -> widens to test.consumer!
        self.repo.write("src/App/Calc.cs", orig.replace("256", "512"))
        pub_plan = self.plan("--base", base)
        self.assertEqual("public_surface", pub_plan["edit_classifications"]["src/App/Calc.cs"]["scope"])
        pub_checks = {c["check"] for c in pub_plan["checks"]}
        self.assertIn("test.app", pub_checks)
        self.assertIn("test.consumer", pub_checks)

    def test_same_file_rust_private_vs_public_edit_through_git_plan(self):
        self.repo.write("tools/validation/modules.json", json.dumps({
            "schema_version": 1, "solution": "All.slnx", "full": ["ci.full"], "graph": {},
            "templates": {},
            "checks": [
                {"id": "ci.full", "stage": "full", "command": ["make", "ci"]},
                {"id": "fmt.rust", "command": ["cargo", "fmt", "--manifest-path", "native/Cargo.toml", "--check"]},
                {"id": "test.native.geo", "suite": True, "command": ["make", "test-native-layer", "CRATE=geo"],
                 "projects": ["native/geo/Cargo.toml"]},
                {"id": "rust.coverage.default", "command": ["cargo", "llvm-cov", "--manifest-path", "native/Cargo.toml"],
                 "projects": ["native/geo/Cargo.toml", "native/engine/Cargo.toml"]},
                {"id": "rust.coverage.three", "command": ["cargo", "llvm-cov", "--features", "three"],
                 "projects": ["native/engine/Cargo.toml#three"]}],
            "modules": [
                {"id": "geo", "inputs": ["native/geo/**"], "projects": ["native/geo/Cargo.toml"],
                 "private_inputs": ["native/geo/src/overlay.rs"], "private_checks": ["test.native.geo"],
                 "checks": ["fmt.rust"], "integration": ["rust.coverage.three"]},
                {"id": "engine", "inputs": ["native/Cargo.toml", "native/engine/**"],
                 "projects": ["native/Cargo.toml", "native/engine/Cargo.toml", "native/engine/Cargo.toml#three"]},
                {"id": "rules", "inputs": ["tools/validation/**", "All.slnx", "Makefile", "src/**", "tests/**"],
                 "escalate": "Rules changed"}]}))
        self.repo.write("native/Cargo.toml", '[workspace]\nmembers = ["geo", "engine"]\n')
        self.repo.write("native/geo/Cargo.toml", '[package]\nname = "geo"\nversion = "0.1.0"\n')
        self.repo.write("native/geo/src/lib.rs", "pub mod overlay;\n")
        orig_rs = "pub const PLACEMENT_A: u8 = 1;\npub fn place(x: f32) -> f32 {\n    let v = x + 1.0;\n    v\n}\n"
        self.repo.write("native/geo/src/overlay.rs", orig_rs)
        self.repo.write("native/engine/Cargo.toml", (
            '[package]\nname = "engine"\nversion = "0.1.0"\n'
            '[features]\nthree = []\n'
            '[dependencies]\ngeo = { path = "../geo" }\n'
        ))
        self.repo.write("native/engine/src/lib.rs", "pub fn run() -> f32 { geo::overlay::place(1.0) }\n")
        base = self.repo.commit()

        # Private body edit to .rs file: planner.plan() MUST load prior_tree via needs_surface_diff().
        self.repo.write("native/geo/src/overlay.rs", orig_rs.replace("let v =", "let val =").replace("\n    v\n", "\n    val\n"))
        priv_plan = self.plan("--base", base)
        self.assertEqual("private", priv_plan["edit_classifications"]["native/geo/src/overlay.rs"]["scope"])
        self.assertNotIn("rust.coverage.three", {c["check"] for c in priv_plan["checks"]})
        self.assertIn("rust.coverage.three", {c["check"] for c in priv_plan["integration_extras"]})

        # Public constant edit widens to rust.coverage.three.
        self.repo.write("native/geo/src/overlay.rs", orig_rs.replace("= 1;", "= 2;"))
        pub_plan = self.plan("--base", base)
        self.assertEqual("public_surface", pub_plan["edit_classifications"]["native/geo/src/overlay.rs"]["scope"])
        self.assertIn("rust.coverage.three", {c["check"] for c in pub_plan["checks"]})


if __name__ == "__main__":
    unittest.main()
