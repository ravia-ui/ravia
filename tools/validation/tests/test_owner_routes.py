"""Negative controls for the owners that DX2 W3 adds: every route must fail when its registration is wrong."""

import copy
from pathlib import Path
import re
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import acceptance
import boundaries
import changes
import choice
import graph
import inventory_audit
import planner
import results

ROOT = Path(__file__).resolve().parents[3]


class LiveRoutes(unittest.TestCase):
    """The repository as it is, with single registrations or files changed in memory."""

    @classmethod
    def setUpClass(cls):
        cls.manifest = planner.load_manifest(ROOT)
        cls.tree = graph.work_tree(ROOT)
        cls.graph = graph.build(cls.tree, cls.manifest)
        cls.fixtures = {item.id: item for item in boundaries.default_acceptance_fixtures(cls.manifest, cls.tree)}

    def overlay(self, added):
        return graph.Tree(self.tree.files | set(added), lambda paths: {
            **self.tree.read([path for path in paths if path not in added]),
            **{path: added[path] for path in paths if path in added}})

    def text(self, path):
        return self.tree.read([path])[path].decode("utf-8-sig")

    def changed(self, module_id, **fields):
        """A copy of the manifest in which one module says something else."""
        manifest = copy.deepcopy(self.manifest)
        module, = (item for item in manifest["modules"] if item["id"] == module_id)
        for name in fields:
            self.assertIn(name, module)
        module.update(fields)
        return manifest

    def plan(self, *paths, manifest=None, edits=None):
        manifest = manifest or self.manifest
        built = self.graph if manifest is self.manifest else graph.build(self.tree, manifest)
        snapshot = changes.Snapshot(changes.Baseline("a" * 40, "b" * 40, "topic", "fixture"), fingerprint="f" * 64)
        for path in paths:
            snapshot.add(path, "unstaged: modified")
        return planner.compose(snapshot, built, built, manifest, file_diffs=edits)

    def judge(self, fixture_id, manifest=None, tamper=None):
        """The problems of one frozen fixture, with another manifest or with a changed plan."""
        fixture = self.fixtures[fixture_id]
        plan = self.plan(*fixture.paths, manifest=manifest, edits=fixture.edits)
        if tamper:
            tamper(plan)
        return boundaries.evaluate_fixture(fixture, plan, choice.quick(plan, manifest or self.manifest, ROOT))

    def assertProblem(self, problems, *parts):
        self.assertTrue(any(all(part in problem for part in parts) for problem in problems), problems)


class FrameRouteTests(LiveRoutes):
    FRAME = "native/ravia_frame/Cargo.toml"

    def test_fixtures_exist_and_pass_unchanged(self):
        for name in ("frame-validation-private", "frame-validation-public", "frame-contract", "frame-tests-only",
                     "geometry-contract"):
            self.assertEqual([], self.judge(name), name)

    def test_engine_dependency_through_a_helper_crate_fails_with_its_path(self):
        helper = "native/ravia_helper/Cargo.toml"
        manifest = copy.deepcopy(self.manifest)
        frame, = (item for item in manifest["modules"] if item["id"] == "native-frame")
        frame["projects"] = [*frame["projects"], helper]
        frame["inputs"] = [*frame["inputs"], "native/ravia_helper/**"]
        tree = self.overlay({
            helper: b'[package]\nname = "ravia_helper"\nversion = "0.1.0"\n'
                    b'[dependencies]\nravia_native = { path = "../ravia_native" }\n',
            "native/ravia_helper/src/lib.rs": b"",
            self.FRAME: self.text(self.FRAME).replace(
                "[dependencies]\n", '[dependencies]\nravia_helper = { path = "../ravia_helper" }\n', 1).encode()})
        problems, _ = boundaries.check_forbidden_dependencies(None, manifest, tree, graph.build(tree, manifest))
        self.assertProblem(problems, "native-frame on native-engine", helper, "native/ravia_native/Cargo.toml")

    def test_private_validation_that_loses_its_managed_consumers_fails(self):
        problems = self.judge("frame-validation-private", self.changed("native-frame", test_groups=[]))
        self.assertProblem(problems, "Missing required affected check(s)", "test.rendering")

    def test_contract_that_loses_the_managed_producer_fails(self):
        problems = self.judge("frame-contract", self.changed("native-frame", consumers=[]))
        self.assertProblem(problems, "Missed affected consumer node(s)", "src/Ravia/Ravia.csproj")
        engine, = (item for item in self.manifest["modules"] if item["id"] == "engine")
        self.assertTrue(engine["consumers"])
        problems = self.judge("shared-contract-frame-packet", self.changed("engine", consumers=[]))
        self.assertProblem(problems, "Missing required affected check(s)", "test.native.frame")

        problems = self.judge("geometry-contract", self.changed("native-geometry", consumers=[]))
        self.assertProblem(problems, "Missing required affected check(s)", "test.runtime")

    def test_contract_file_registered_as_private_fails(self):
        frame, = (item for item in self.manifest["modules"] if item["id"] == "native-frame")
        problems = self.judge("frame-contract", self.changed(
            "native-frame", contract_inputs=["native/ravia_frame/Cargo.toml"],
            private_inputs=[*frame["private_inputs"], "native/ravia_frame/src/abi.rs"]))
        self.assertProblem(problems, "Expected scope 'contract'")

    def test_lower_layer_and_sibling_suites_fail(self):
        for suite in ("test.native.geometry", "test.three", "rust.coverage.three"):
            with self.subTest(suite=suite):
                problems = self.judge("frame-validation-private", tamper=lambda plan: plan["checks"].append(
                    {"check": suite, "subject": "", "filter": None, "focus": [], "builds": [], "command": ["make"], "reasons": []}))
                self.assertProblem(problems, "Unjustified extra affected suite(s)", suite)

    def test_consumer_filter_that_turns_into_the_whole_assembly_fails(self):
        def widen(plan):
            item, = (item for item in plan["checks"] if item["check"] == "test.rendering")
            item["filter"] = None
        self.assertProblem(self.judge("frame-validation-private", tamper=widen),
                           "test.rendering silently widened to the entire assembly")

        def swap_cases(plan):
            item, = (item for item in plan["checks"] if item["check"] == "test.rendering")
            item["filter"] = "FullyQualifiedName~AbiLayoutParityTests"
        self.assertProblem(self.judge("frame-validation-private", tamper=swap_cases), "Affected filter for test.rendering")

        def drop_from_command(plan):
            item, = (item for item in plan["checks"] if item["check"] == "test.rendering")
            item["command"] = [word for word in item["command"] if not word.startswith("FILTER=")]
        self.assertProblem(self.judge("frame-validation-private", tamper=drop_from_command),
                           "test.rendering silently widened to the entire assembly")

    def test_group_of_an_unknown_kind_is_rejected(self):
        raw = planner.load_manifest(ROOT)
        data = {"schema_version": 1, "solution": raw["solution"], "full": ["ci.full"],
                "checks": [{"id": "ci.full", "stage": "full", "command": ["make", "ci"]}],
                "modules": [{"id": "all", "layer": "Tooling & Verification", "owner": "Coordinator", "inputs": ["**"],
                             "test_groups": [{"id": "g", "kind": "extra", "check": "ci.full", "filter": "x",
                                              "inputs": ["**"]}]}]}
        with self.assertRaisesRegex(planner.ManifestError, "unknown kind of test group"):
            planner.normalize(data, ROOT)


class SuiteRouteTests(LiveRoutes):
    """Ravia.Integration.Tests, Ravia.Rust.Tests and Ravia.Sqlite.Tests."""
    TESTS = "tests/Ravia.Tests/Ravia.Tests.csproj"
    INTEGRATION = "tests/Ravia.Integration.Tests/Ravia.Integration.Tests.csproj"

    def dependency_problems(self, files, root=None):
        tree = self.overlay(files)
        return boundaries.check_forbidden_dependencies(root, self.manifest, tree, graph.build(tree, self.manifest))[0]

    def with_import(self, path, text):
        return {path: self.text(path).replace("</Project>", text + "</Project>").encode()}

    def test_fixtures_exist_and_pass_unchanged(self):
        for name in ("sqlite-generator-private", "rust-binding-private", "bindgen-fixture-crate", "sample-as-fixture",
                     "integration-only"):
            self.assertEqual([], self.judge(name), name)

    def test_bindgen_that_returns_to_the_general_suite_fails(self):
        self.assertEqual([], self.dependency_problems({}))
        problems = self.dependency_problems(self.with_import(
            self.TESTS, '<Import Project="../../src/Ravia.Rust/buildTransitive/Ravia.Rust.targets" />'))
        self.assertProblem(problems, "B1", "tests-ravia", "Ravia.Rust.targets")
        problems = self.dependency_problems(self.with_import(
            self.TESTS, '<ItemGroup><RaviaRustCrate Include="../../samples/Ravia.Samples.M6b/rust/Cargo.toml" /></ItemGroup>'))
        self.assertProblem(problems, "B1", "tests-ravia", "samples-m6b-crate")

    def test_engine_dependency_of_the_portable_suites_fails(self):
        for name in ("Rust", "Sqlite"):
            path = f"tests/Ravia.{name}.Tests/Ravia.{name}.Tests.csproj"
            with self.subTest(name):
                problems = self.dependency_problems(self.with_import(
                    path, '<ItemGroup><ProjectReference Include="../../src/Ravia.Gpu/Ravia.Gpu.csproj" /></ItemGroup>'))
                self.assertProblem(problems, f"ManagedOnly suite tests-{name.lower()}", "gpu")

    def test_a_host_aware_suite_gets_the_managed_wrapper_only(self):
        for name in ("Camera", "WebView", "Portable"):
            path = f"tests/Ravia.{name}.Tests/Ravia.{name}.Tests.csproj"
            for project, module in (("Ravia.Testing", "testing"), ("Ravia.Host.MacOS", "host-desktop")):
                with self.subTest(name, project=project):
                    problems = self.dependency_problems(self.with_import(
                        path, f'<ItemGroup><ProjectReference Include="../../src/{project}/{project}.csproj" /></ItemGroup>'))
                    self.assertProblem(problems, f"ManagedOnly suite tests-{name.lower()}", f"module {module}")

    def test_every_hidden_build_or_output_is_a_new_edge(self):
        entry = {"file": "tests/Ravia.Tests/OneTests.cs", "nested_builds": [], "undeclared_outputs": []}

        def found(**fields):
            hidden = {"cross_crate_assets": [], "subprocesses_and_sample_loads": [{**entry, **fields}]}
            return [(edge["id"], edge["to"]) for edge in inventory_audit.detect_forbidden_edges(ROOT, self.graph, hidden)
                    if edge["status"] == "new"]
        self.assertEqual([], found())
        self.assertEqual([("FE-NEW-BUILD", "a"), ("FE-NEW-BUILD", "b"), ("FE-NEW-LOAD", "c")],
                         found(nested_builds=["a", "b"], undeclared_outputs=["c"]))

    def test_app_cases_match_the_tests_that_load_each_app(self):
        """A class that starts to load an app, or stops, must also change fixture_cases."""
        cases = self.manifest["checks"]["test.integration"]["fixture_cases"]
        found = {}
        for path in self.tree.files:
            if path.startswith("tests/Ravia.Integration.Tests/") and path.endswith(".cs"):
                text = self.text(path)
                for name in re.findall(r'BuiltFixtures\.Get\("(M\w+)"\)', text):
                    found.setdefault(f"samples/Ravia.Samples.{name}/Ravia.Samples.{name}.csproj", set()).update(
                        f"FullyQualifiedName~{one}" for one in choice.test_classes(text))
        self.assertEqual(found, {app: set(terms.split("|")) for app, terms in cases.items()})
        built = {node for node, edge in self.graph.references[self.INTEGRATION].items() if edge.kind == "build order"}
        self.assertEqual(built, set(cases))

    def test_bindings_post_processor_runs_the_whole_rust_suite(self):
        """The suite calls the bindings that this script changes, so the script's own cases are not enough."""
        def cases(manifest):
            plan = self.plan("tools/postprocess_rust_bindings.py", manifest=manifest)
            return next(item["filter"] for item in plan["checks"] if item["check"] == "test.rust")
        self.assertIsNone(cases(self.manifest))
        rust, = (item for item in self.manifest["modules"] if item["id"] == "rust-bindings")
        without = self.changed("rust-bindings", consumers=[
            edge for edge in rust["consumers"] if "/Ravia.Rust.Tests/" not in edge["node"]])
        self.assertEqual("FullyQualifiedName~RustBindgenPostProcessTests", cases(without))

    def test_a_change_that_also_reaches_the_suite_directly_runs_all_of_it(self):
        def cases(*others):
            plan = self.plan("samples/Ravia.Samples.M4b/M4bDemoRoutes.cs", *others)
            return next(item["filter"] for item in plan["checks"] if item["check"] == "test.integration")
        self.assertIsNotNone(cases())
        self.assertIsNotNone(cases("samples/Ravia.Samples.M0/Program.cs"))
        self.assertIsNone(cases("tests/Ravia.Integration.Tests/AssemblyInfo.cs"))
        self.assertIsNone(cases("src/Ravia.Controls/Adaptive/AdaptiveDestination.cs"))

    def test_lost_registrations_fail(self):
        for name, module, suite in (("sqlite-generator-private", "sqlite", "test.macos"),
                                    ("rust-binding-private", "rust-bindings", "test.tools")):
            problems = self.judge(name, self.changed(module, test_groups=[]))
            self.assertProblem(problems, "Missing required affected check(s)", suite)
        manifest = copy.deepcopy(self.manifest)
        manifest["checks"]["test.integration"]["fixture_cases"] = {}
        self.assertProblem(self.judge("sample-as-fixture", manifest),
                           "test.integration silently widened to the entire assembly")
        manifest = copy.deepcopy(self.manifest)
        del manifest["checks"]["test.rust"]
        for module in manifest["modules"]:
            module["private_checks"] = [name for name in module["private_checks"] if name != "test.rust"]
        self.assertProblem(self.judge("bindgen-fixture-crate", manifest), "Explicit full fallback cannot pass")

    def test_siblings_and_lower_layers_fail(self):
        for name, suite in (("sqlite-generator-private", "test.maps"), ("rust-binding-private", "test.maps"),
                            ("bindgen-fixture-crate", "rust.coverage.default"), ("integration-only", "test.macos")):
            with self.subTest(name):
                problems = self.judge(name, tamper=lambda plan: plan["checks"].append(
                    {"check": suite, "subject": "", "filter": None, "focus": [], "builds": [], "command": ["make"],
                     "reasons": []}))
                self.assertProblem(problems, "Unjustified extra affected suite(s)", suite)

    def test_a_filter_that_runs_other_cases_fails(self):
        fixture = self.fixtures["integration-only"]
        plan = self.plan(*fixture.paths, edits=fixture.edits)
        picked = choice.quick(plan, self.manifest, ROOT)
        ran = {"Ravia.Integration.Tests.M4d2CliAndTemplatesTests.One"}
        for names, wanted in ((ran, False), (ran | {"Ravia.Integration.Tests.ModelBuildTests.Two"}, True)):
            evidence = {"test.integration": results.Evidence(source="trx", executed=len(names), names=names)}
            problems = boundaries.evaluate_fixture(fixture, plan, picked, executed_evidence=evidence)
            self.assertEqual(wanted, any("silently widened during execution" in item for item in problems), problems)

    def test_template_app_and_script_edits_reach_the_integration_suite(self):
        for path in ("templates/Ravia.Templates/content/ravia-app/RaviaStarterApp.Tests/AppWidgetTests.cs",
                     "src/Ravia.App/buildTransitive/Ravia.App.targets", "src/Ravia.App/buildTransitive/Ravia.App.Cng.targets",
                     "tools/verify-nuget-m9-modes.sh", "tests/Shared/BuiltFixtures.targets"):
            with self.subTest(path):
                self.assertIn(path, self.tree.files)
                plan = self.plan(path)
                self.assertEqual("affected", plan["mode"])
                self.assertIn("test.integration", {item["check"] for item in plan["checks"]})


class PrivateConsumerTests(LiveRoutes):
    """A narrow route must keep the tests outside the owner's suites that use the edited code."""
    # Ravia.Tests and the suites split from it. They all test the runtime through other libraries.
    GENERAL = ("test.ravia", "test.controls", "test.controls.rendering", "test.navigation", "test.richtext", "test.rendering", "test.tools", "test.a2ui", "test.video", "test.audio",
               "test.camera", "test.webview", "test.billing", "test.push")
    LEFT_TO_INTEGRATION = boundaries.PRIVATE_CONSUMER_LEFT_TO_INTEGRATION

    @classmethod
    def setUpClass(cls):
        super().setUpClass()
        cls.index = boundaries.PrivateConsumerIndex(cls.tree)

    def missed(self, path, manifest=None):
        manifest = manifest or self.manifest
        built = self.graph if manifest is self.manifest else graph.build(self.tree, manifest)
        return self.index.missed(path, manifest, built)

    def routes(self):
        return self.index.private_cs_routes(self.manifest)

    def test_every_private_route_keeps_the_tests_that_use_its_code(self):
        problems, checked = boundaries.check_private_consumers(
            self.manifest, self.tree, self.graph, index=self.index,
        )
        self.assertEqual([], problems)
        self.assertGreater(checked, 40)

    def test_the_rule_finds_the_consumers_that_round_one_missed(self):
        path = "src/Ravia.Rust/RustNativeLibraryResolver.cs"
        self.assertEqual({"test.integration M6a2SwiftPluginPipelineAndTemplateTests",
                          "test.tools LaneBW5NativeModuleRuntimeTests"},
                         self.missed(path, self.changed("rust-bindings", test_groups=[])))

    def test_exceptions_are_still_needed(self):
        self.assertEqual({"src/Ravia/**"}, set(self.LEFT_TO_INTEGRATION))
        missed = self.missed("src/Ravia/Animation/SpringConfig.cs")
        self.assertLessEqual({"test.three MotionTests", "test.web LaneBW3WebHostTests"}, missed)
        self.assertFalse({name for name in missed if name.startswith(tuple(f"{suite} " for suite in self.GENERAL))})

    def test_corrected_routes_keep_exactly_their_consumers(self):
        """Neither a lost group nor one that turns into the whole suite may pass."""
        for name, module, group in (("radiobutton-private-helper", "controls", "controls-radio-users"),
                                    ("radiobutton-private-helper", "controls", "controls-input-app-users"),
                                    ("maplibre-fake-provider-private", "maplibre", "maplibre-filter-users"),
                                    ("overlay-placement-private", "native-geometry", "geometry-overlay-users")):
            with self.subTest(name=name, group=group):
                self.assertEqual([], self.judge(name))
                groups = next(item for item in self.manifest["modules"] if item["id"] == module)["test_groups"]
                suite, = (item["check"] for item in groups if item["id"] == group)
                rest = [item for item in groups if item["id"] != group]
                self.assertProblem(self.judge(name, self.changed(module, test_groups=rest)),
                                   f"Missing required affected check(s): ['{suite}']")

                def widen(plan):
                    for item in plan["checks"]:
                        if item["check"] == suite:
                            item["filter"] = None
                self.assertProblem(self.judge(name, tamper=widen),
                                   f"Affected suite {suite} silently widened to the entire assembly")

    def test_runtime_edit_runs_the_general_suites_whole(self):
        self.assertEqual([], self.judge("runtime-hidpi-private"))
        for suite in self.GENERAL:
            with self.subTest(suite):
                self.assertProblem(self.judge("runtime-hidpi-private", self.changed(
                    "engine", private_checks=["test.runtime", "test.portable", *(set(self.GENERAL) - {suite})])),
                    f"Missing required affected check(s): ['{suite}']")

                def narrow(plan):
                    for item in plan["checks"]:
                        if item["check"] == suite:
                            item["filter"] = "FullyQualifiedName~One"
                self.assertProblem(self.judge("runtime-hidpi-private", tamper=narrow), f"{suite} must run whole")

    def test_runtime_edit_runs_the_moved_cases_of_other_suites(self):
        groups = next(item for item in self.manifest["modules"] if item["id"] == "engine")["test_groups"]
        for suite in acceptance.MOVED:
            with self.subTest(suite):
                rest = [item for item in groups if item["check"] != suite]
                self.assertProblem(self.judge("runtime-hidpi-private", self.changed("engine", test_groups=rest)),
                                   f"Missing required affected check(s): ['{suite}']")

    def test_a_map_edit_runs_both_parts_of_the_split_web_classes(self):
        for path, name in (("src/Ravia.Maps/MapController.cs", "Wave5BShowcaseAndCoverageTests"),
                           ("src/Ravia.MapLibre/MapLibreController.cs", "LaneDW5bTrimZeroGcAndJsHygieneTests")):
            text = self.text(path)
            plan = self.plan(path, edits={path: (text, text + "\n// Disposable edit.\n")})
            filters = {item["check"]: item["filter"] for item in plan["checks"]}
            for suite, project in (("test.web", "Ravia.Web.Tests"), ("test.samples.m7d.web", "Ravia.Samples.M7d.Web.Tests")):
                with self.subTest(path=path, suite=suite):
                    self.assertIn(name, self.index.named[f"tests/{project}/{name}.cs"])
                    self.assertIn(f"FullyQualifiedName~{name}", filters[suite].split("|"))


class RustSurfaceTests(unittest.TestCase):
    """A private Rust edit is narrow only while the text that consumers compile against is proved unchanged."""

    def scope(self, before, after):
        path = "native/ravia_frame/src/abi_validate.rs"
        module = {"id": "native-frame", "contract_inputs": [], "private_inputs": [path]}
        return choice.classify_csharp_edit(path, before, after, module)["scope"]

    def test_unsafe_block_and_unsafe_private_function_can_stay_private(self):
        for before in ("pub fn f(p: *const u8) -> u8 { let v = unsafe { *p }; v }",
                       "unsafe fn g(p: *const u8) -> u8 { let v = 1; v }\npub fn f() {}"):
            self.assertEqual("private", self.scope(before, before.replace("let v", "let w").replace("; v }", "; w }")))

    def test_item_made_by_a_macro_stays_unreviewed(self):
        """The macro may declare public items, and their text is not visible here."""
        for text in ("make! { pub struct A(u8); }", "make!(A, u8);", "make![A, u8];", "crate::make! { A, u8 }",
                     "::other::make! { A, u8 }", "thread_local! { pub static A: u8 = 1; }",
                     "#[allow(unused)] make! { A, u8 }"):
            with self.subTest(text=text):
                self.assertEqual("unreviewed", self.scope(text, text.replace("u8", "u16")))
                self.assertEqual("unreviewed", self.scope("fn f() { g(); }\n" + text, "fn f() { h(); }\n" + text))
        self.assertEqual("private", self.scope("fn f() { assert!(g()); }", "fn f() { assert!(h()); }"))

    def test_extern_crate_and_unknown_items_stay_unreviewed(self):
        for text in ("extern crate one;", "extern crate one as two;", "#[macro_use] extern crate one;",
                     "extern fn f() {}", "auto one {}"):
            with self.subTest(text=text):
                self.assertEqual("unreviewed", self.scope(text, text + "\nfn added() {}"))
        self.assertEqual("public_surface", self.scope("pub extern crate one;", "pub extern crate two;"))

    def test_rest_of_a_constant_after_its_braces_is_not_lost(self):
        before = "pub const A: T = T { n: 1 }.first();"
        self.assertEqual("unreviewed", self.scope(before, before.replace("first", "second")))
        self.assertEqual("private", self.scope("const A: T = T { n: 1 };\nfn f() { g(); }",
                                               "const A: T = T { n: 1 };\nfn f() { h(); }"))

    def test_unsafe_on_a_public_function_is_part_of_its_surface(self):
        self.assertEqual("public_surface", self.scope("pub fn f(p: *const u8) {}", "pub unsafe fn f(p: *const u8) {}"))

    def test_other_uses_of_unsafe_stay_unreviewed(self):
        for text in ("struct S; unsafe impl Send for S {}", "unsafe trait T {}", 'unsafe extern "C" { fn g(); }',
                     'pub unsafe extern "C" fn f() { }'):
            with self.subTest(text=text):
                self.assertEqual("unreviewed", self.scope(text, text + "\nfn added() {}"))

    def test_body_of_a_public_const_function_is_part_of_its_surface(self):
        self.assertEqual("public_surface", self.scope("pub const fn size() -> usize { 4 }",
                                                      "pub const fn size() -> usize { 8 }"))
        self.assertEqual("public_surface", self.scope("pub const unsafe fn size() -> usize { 4 }",
                                                      "pub const unsafe fn size() -> usize { 8 }"))
        self.assertEqual("private", self.scope("pub fn size() -> usize { 4 }", "pub fn size() -> usize { 8 }"))

    def test_private_item_that_a_public_one_can_expose_is_part_of_the_surface(self):
        for before, after in (("const fn n() -> usize { 4 }\npub const N: usize = n();", ("4", "8")),
                              ("const A: usize = 4;\npub const N: usize = A;", ("4", "8")),
                              ("struct In { a: u32 }\npub struct Out { b: In }", ("u32", "u64")),
                              ("type In = u32;\npub struct Out { b: In }", ("u32", "u64"))):
            with self.subTest(before=before):
                self.assertEqual("public_surface", self.scope(before, before.replace(*after)))


if __name__ == "__main__":
    unittest.main()
