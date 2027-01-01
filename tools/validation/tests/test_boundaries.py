"""Tests for DX2 Step 1.4 permanent boundary checker (B1, B8) and C# surface diff classification."""

import copy
import json
from pathlib import Path
import subprocess
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import acceptance
import boundaries
import changes
import choice
import graph
import planner
import results

ROOT = Path(__file__).resolve().parents[3]


class LiveBoundaryCheckTests(unittest.TestCase):
    """Verify the permanent boundary checker passes cleanly on the live repository."""

    @classmethod
    def setUpClass(cls):
        cls.manifest = planner.load_manifest(ROOT)
        cls.tree = graph.work_tree(ROOT)
        cls.graph = graph.build(cls.tree, cls.manifest)

    def overlay(self, removed=(), added=None):
        added = added or {}
        return graph.Tree(
            (self.tree.files - set(removed)) | set(added),
            lambda paths: {
                **self.tree.read([p for p in paths if p not in added]),
                **{p: added[p] for p in paths if p in added},
            },
        )

    def test_cli_check_passes_and_emits_valid_json(self):
        proc = subprocess.run(
            [sys.executable, str(ROOT / "tools/validation/boundaries.py"), "--check", "--json"],
            cwd=ROOT, capture_output=True, text=True,
        )
        self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
        report = json.loads(proc.stdout)
        self.assertTrue(report["ok"], report)
        self.assertEqual([], report["ownership_problems"])
        self.assertEqual([], report["dependency_problems"])
        self.assertEqual([], report["fixture_problems"])
        self.assertEqual([], report["consumer_problems"])
        self.assertGreaterEqual(report["fixtures_checked"], 9)
        self.assertGreater(report["private_routes_checked"], 40)

    # Check 1 negative controls (ownership & schema)

    def test_ownership_check_rejects_unowned_file_and_unresolved_edge(self):
        tree = self.overlay(added={"src/Ravia.Unowned/Mystery.cs": b"class Mystery;\n"})
        g = graph.build(tree, self.manifest)
        problems = boundaries.check_manifest_and_ownership(self.manifest, tree, g)
        self.assertTrue(any("Unowned repository file: src/Ravia.Unowned/Mystery.cs" in p for p in problems), problems)

        maps_proj = "src/Ravia.Maps/Ravia.Maps.csproj"
        raw = self.tree.read([maps_proj])[maps_proj]
        broken = raw.replace(b"</Project>", b'<Import Project="does-not-exist.targets" /></Project>')
        tree2 = self.overlay(added={maps_proj: broken})
        g2 = graph.build(tree2, self.manifest)
        problems2 = boundaries.check_manifest_and_ownership(self.manifest, tree2, g2)
        self.assertTrue(any("Unresolved graph edge" in p and maps_proj in p for p in problems2), problems2)

    # Check 2 negative controls (B1: forbidden transitive dependency via helper / imported target / bindgen / Cargo)

    def test_android_core_rejects_video_or_compatibility_back_edges(self):
        path = "src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj"
        original = self.tree.read([path])[path].decode()
        for project, module in (("Ravia.Video", "video"), ("Ravia.Video.Android", "video-android"),
                                ("Ravia.Host.Android", "host-android")):
            extra = f'<ItemGroup><ProjectReference Include="../{project}/{project}.csproj" /></ItemGroup>'
            tree = self.overlay(added={path: original.replace("</Project>", extra + "</Project>").encode()})
            problems, _ = boundaries.check_forbidden_dependencies(None, self.manifest, tree, graph.build(tree, self.manifest))
            self.assertTrue(any(f"for host-android-core on {module} " in p for p in problems), problems)

    def test_native_services_reject_each_other_and_renderer_dependencies(self):
        for name, sibling in (("images", "text"), ("text", "images")):
            path = f"native/ravia_{name}/Cargo.toml"
            original = self.tree.read([path])[path].decode()
            deps = f'ravia_{sibling} = {{ path = "../ravia_{sibling}" }}\nwgpu = "24"'
            tree = self.overlay(added={path: original.replace("[dependencies]", "[dependencies]\n" + deps).encode()})
            problems, _ = boundaries.check_forbidden_dependencies(None, self.manifest, tree, graph.build(tree, self.manifest))
            self.assertTrue(any(f"for native-{name} on native-{sibling}" in p for p in problems), problems)
            self.assertTrue(any(f"external crate for native-{name}" in p and "wgpu" in p for p in problems), problems)

    def test_b1_gpu_added_through_helper_project_fails_naming_exact_path(self):
        helper = "src/Ravia.Maps/Ravia.Maps.Helper.csproj"
        maps_proj = "src/Ravia.Maps/Ravia.Maps.csproj"
        slnx = "RaviaUi.slnx"
        helper_xml = (
            b'<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>'
            b'<ProjectReference Include="../Ravia.Gpu/Ravia.Gpu.csproj" />'
            b'</ItemGroup></Project>'
        )
        maps_raw = self.tree.read([maps_proj])[maps_proj]
        maps_mod = maps_raw.replace(
            b"</Project>",
            b'<ItemGroup><ProjectReference Include="Ravia.Maps.Helper.csproj" /></ItemGroup></Project>',
        )
        slnx_raw = self.tree.read([slnx])[slnx]
        slnx_mod = slnx_raw.replace(b"</Solution>", b'  <Project Path="src/Ravia.Maps/Ravia.Maps.Helper.csproj" />\n</Solution>')

        manifest = copy.deepcopy(self.manifest)
        for mod in manifest["modules"]:
            if mod["id"] == "maps":
                mod["projects"] = [*mod["projects"], helper]

        tree = self.overlay(added={helper: helper_xml, maps_proj: maps_mod, slnx: slnx_mod})
        g = graph.build(tree, manifest)
        problems, _ = boundaries.check_forbidden_dependencies(None, manifest, tree, g)
        self.assertTrue(
            any("tests-maps" in p and "gpu" in p and "Ravia.Maps.Helper.csproj" in p and "Ravia.Gpu.csproj" in p
                for p in problems),
            problems,
        )

    def test_b1_gpu_added_via_imported_targets_fails_naming_targets_path(self):
        targets = "src/Ravia.Maps/HiddenGpu.targets"
        maps_proj = "src/Ravia.Maps/Ravia.Maps.csproj"
        targets_xml = (
            b'<Project><ItemGroup>'
            b'<ProjectReference Include="../Ravia.Gpu/Ravia.Gpu.csproj" />'
            b'</ItemGroup></Project>'
        )
        maps_raw = self.tree.read([maps_proj])[maps_proj]
        maps_mod = maps_raw.replace(b"</Project>", b'<Import Project="HiddenGpu.targets" /></Project>')

        tree = self.overlay(added={targets: targets_xml, maps_proj: maps_mod})
        g = graph.build(tree, self.manifest)
        problems, _ = boundaries.check_forbidden_dependencies(None, self.manifest, tree, g)
        self.assertTrue(
            any("tests-maps" in p and "HiddenGpu.targets" in p and "Ravia.Gpu.csproj" in p for p in problems),
            problems,
        )

    def test_b1_m6b_bindgen_triggered_in_managed_maps_via_imported_target_fails(self):
        targets = "src/Ravia.Maps/SneakyBindgen.targets"
        maps_tests = "tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj"
        targets_xml = (
            b'<Project>'
            b'<ItemGroup><RaviaRustCrate Include="../../samples/Ravia.Samples.M6b/rust/Cargo.toml" /></ItemGroup>'
            b'<Import Project="../../src/Ravia.Rust/buildTransitive/Ravia.Rust.targets" />'
            b'</Project>'
        )
        tests_raw = self.tree.read([maps_tests])[maps_tests]
        tests_mod = tests_raw.replace(
            b"</Project>",
            b'<Import Project="../../src/Ravia.Maps/SneakyBindgen.targets" /></Project>',
        )
        tree = self.overlay(added={targets: targets_xml, maps_tests: tests_mod})
        g = graph.build(tree, self.manifest)
        problems, _ = boundaries.check_forbidden_dependencies(None, self.manifest, tree, g)
        self.assertTrue(
            any("tests-maps" in p and ("Ravia.Rust.targets" in p or "samples-m6b-crate" in p)
                and "B1" in p for p in problems),
            problems,
        )

    def test_b1_leaf_cargo_crate_with_empty_allowed_deps_rejects_facade_dep(self):
        files = {
            "App.slnx": b"<Solution />",
            "native/Cargo.toml": b'[workspace]\nmembers = ["ravia_geometry", "ravia_native"]\n',
            "native/ravia_geometry/Cargo.toml": (
                b'[package]\nname = "ravia_geometry"\nversion = "0.1.0"\n'
                b'[dev-dependencies]\nravia_native = { path = "../ravia_native" }\n'
            ),
            "native/ravia_geometry/src/lib.rs": b"pub struct LayoutBox;\n",
            "native/ravia_native/Cargo.toml": b'[package]\nname = "ravia_native"\nversion = "0.1.0"\n',
            "native/ravia_native/src/lib.rs": b"pub fn init() {}\n",
        }
        tree = graph.Tree(frozenset(files), lambda ps: {p: files[p] for p in ps})
        manifest = planner.normalize({
            "schema_version": 1, "solution": "App.slnx", "full": ["ci.full"],
            "checks": [{"id": "ci.full", "stage": "full", "command": ["make", "ci"]}],
            "modules": [
                {"id": "native-geometry", "layer": "L0-geometry", "owner": "A",
                 "inputs": ["native/ravia_geometry/**"], "projects": ["native/ravia_geometry/Cargo.toml"],
                 "allowed_dependencies": []},
                {"id": "native-engine", "layer": "Layout, Typography, Images, GPU & Software", "owner": "A",
                 "inputs": ["native/Cargo.toml", "native/ravia_native/**"],
                 "projects": ["native/Cargo.toml", "native/ravia_native/Cargo.toml"],
                 "allowed_dependencies": ["native-geometry"]},
                {"id": "sln", "layer": "Tooling & Verification", "owner": "Coordinator",
                 "inputs": ["App.slnx"]},
            ],
        }, ROOT)
        g = graph.build(tree, manifest)
        problems, _ = boundaries.check_forbidden_dependencies(None, manifest, tree, g)
        self.assertTrue(
            any("native-geometry" in p and "native-engine" in p and "ravia_native/Cargo.toml" in p
                for p in problems),
            problems,
        )

    # Check 3 negative controls (B8: lower-layer suite, sibling suite, missed consumer, widened filter, full fallback)

    def _run_fixture(self, fixture_id):
        fixture = next(f for f in boundaries.default_acceptance_fixtures(self.manifest, self.tree)
                       if f.id == fixture_id)
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="topic", source="fixture")
        snap = changes.Snapshot(base, fingerprint="f" * 64)
        for p in fixture.paths:
            snap.add(p, "unstaged: modified")
        plan = planner.compose(snap, self.graph, self.graph, self.manifest, file_diffs=fixture.edits)
        picked = choice.quick(plan, self.manifest, ROOT)
        return fixture, plan, picked

    def test_low_level_crates_refuse_every_external_crate_that_is_not_listed(self):
        self.assertLessEqual(boundaries.EXTERNAL_CRATES.keys(), {mod["id"] for mod in self.manifest["modules"]})
        self.assertEqual([], boundaries.check_external_crates(self.manifest, self.tree))
        frame, geometry, workspace = (f"native/{name}Cargo.toml" for name in ("ravia_frame/", "ravia_geometry/", ""))
        texts = {path: raw.decode() for path, raw in self.tree.read([frame, geometry, workspace]).items()}
        unix = "target.cfg(unix)."
        cases = [
            ('[dependencies.wgpu]\nversion = "1"\n', "dependencies", "wgpu"),
            ('[dev-dependencies]\nwgpu = "1"\n', "dev-dependencies", "wgpu"),
            ('[build-dependencies]\ntaffy = "1"\n', "build-dependencies", "taffy"),
            ('[build_dependencies]\ntaffy = "1"\n', "build-dependencies", "taffy"),
            ("[target.'cfg(unix)'.dependencies]\ntaffy = \"1\"\n", unix + "dependencies", "taffy"),
            ("[target.'cfg(unix)'.dev-dependencies]\nwgpu = \"1\"\n", unix + "dev-dependencies", "wgpu"),
            ("[target.'cfg(unix)'.build-dependencies]\nwgpu = \"1\"\n", unix + "build-dependencies", "wgpu"),
            ('[dependencies.bytes]\npackage = "wgpu"\nversion = "1"\n', "dependencies", "wgpu"),
            ('[dependencies.taffy]\nversion = "1"\noptional = true\n', "dependencies", "taffy"),
            ('[dependencies.wgpu]\ngit = "https://example.com/wgpu"\n', "dependencies", "wgpu"),
            ('[dependencies.gpu]\nworkspace = true\n', "dependencies", "wgpu"),
            ('[dev-dependencies]\nbytemuck = "1"\n', "dev-dependencies", "bytemuck"),
        ]
        shared = texts[workspace] + '\n[workspace.dependencies]\ngpu = { package = "wgpu", version = "1" }\n'
        for owner, path in (("native-frame", frame), ("native-geometry", geometry)):
            for text, kind, crate in cases:
                with self.subTest(owner=owner, text=text):
                    tree = self.overlay(added={path: f"{texts[path]}\n{text}".encode(), workspace: shared.encode()})
                    self.assertEqual([f"Forbidden external crate for {owner}: {path} [{kind}] -> {crate}"],
                                     boundaries.check_external_crates(self.manifest, tree))
            script = f"Forbidden build script for {owner}: {path}"
            for added in ({path.replace("Cargo.toml", "build.rs"): b"fn main() {}\n"},
                          {path: texts[path].replace("[package]\n", '[package]\nbuild = "make.rs"\n').encode()}):
                with self.subTest(owner=owner, script=sorted(added)):
                    self.assertEqual([script], boundaries.check_external_crates(self.manifest, self.overlay(added=added)))
        tree = self.overlay(added={geometry: (texts[geometry] + '\n[dependencies]\nbytemuck = "1"\n').encode()})
        problems, _ = boundaries.check_forbidden_dependencies(None, self.manifest, tree, self.graph)
        self.assertIn(f"Forbidden external crate for native-geometry: {geometry} [dependencies] -> bytemuck", problems)

    def test_b8_injecting_extra_lower_layer_suite_fails_boundary_check(self):
        fixture, plan, picked = self._run_fixture("m0-app-only")
        tampered = copy.deepcopy(plan)
        tampered["checks"].append({"check": "test.portable", "subject": "", "command": ["make", "test-portable"]})
        problems = boundaries.evaluate_fixture(fixture, tampered, picked)
        self.assertTrue(any("Unjustified extra affected suite(s)" in p and "test.portable" in p for p in problems),
                        problems)

    def test_b8_injecting_unrelated_sibling_suite_fails_boundary_check(self):
        fixture, plan, picked = self._run_fixture("radiobutton-private-helper")
        tampered = copy.deepcopy(plan)
        tampered["checks"].append({"check": "test.three", "subject": "", "command": ["make", "test-lane"]})
        problems = boundaries.evaluate_fixture(fixture, tampered, picked)
        self.assertTrue(any("Unjustified extra affected suite(s)" in p and "test.three" in p for p in problems),
                        problems)

    def test_narrow_fixtures_refuse_every_suite_that_they_do_not_name(self):
        self.assertEqual({name for name in self.manifest["checks"] if name.startswith("test.")}, acceptance.SUITES)
        for name, undecided in acceptance.NARROW.items():
            fixture, plan, picked = self._run_fixture(name)
            self.assertEqual([], boundaries.evaluate_fixture(fixture, plan, picked))
            for suite in acceptance.SUITES - fixture.required_affected_checks - undecided:
                with self.subTest(fixture=name, suite=suite):
                    more = {**plan, "checks": [*plan["checks"], {"check": suite, "filter": None, "command": ["make"]}]}
                    self.assertEqual([f"[{name}] Unjustified extra affected suite(s): {[suite]}"],
                                     boundaries.evaluate_fixture(fixture, more, picked))
            for suite in acceptance.SUITES - fixture.required_quick_checks:
                with self.subTest(fixture=name, quick=suite):
                    more = copy.deepcopy(picked)
                    more.chosen[suite] = {"check": suite, "filter": None, "command": ["make"]}
                    self.assertEqual([f"[{name}] Unjustified extra quick suite(s): {[suite]}"],
                                     boundaries.evaluate_fixture(fixture, plan, more))

    def test_b8_dropping_affected_consumer_fails_boundary_check(self):
        fixture, plan, picked = self._run_fixture("maps-projection-private")
        tampered = copy.deepcopy(plan)
        tampered["checks"] = [c for c in tampered["checks"] if c["check"] != "test.maplibre"]
        problems = boundaries.evaluate_fixture(fixture, tampered, picked)
        self.assertTrue(any("Missing required affected check(s)" in p and "test.maplibre" in p for p in problems),
                        problems)

        pub_fx, pub_plan, pub_picked = self._run_fixture("radiobutton-public-rename-disabled")
        tampered_pub = copy.deepcopy(pub_plan)
        tampered_pub["affected"] = [a for a in tampered_pub["affected"]
                                    if a["node"] != "tests/Ravia.Compiler.Tests/Ravia.Compiler.Tests.csproj"]
        probs_pub = boundaries.evaluate_fixture(pub_fx, tampered_pub, pub_picked)
        self.assertTrue(any("Missed affected consumer node(s)" in p and "Ravia.Compiler.Tests.csproj" in p
                            for p in probs_pub), probs_pub)

    def test_b8_filter_silently_widening_to_entire_assembly_fails_plan_and_execution(self):
        fixture, plan, picked = self._run_fixture("maps-projection-private")

        # 1. Plan/quick widening: filter silently dropped to None (runs entire assembly).
        widened_quick = copy.deepcopy(picked)
        widened_quick.chosen["test.maps"]["filter"] = None
        widened_quick.chosen["test.maps"]["command"] = [
            "dotnet", "test", "tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj",
        ]
        problems_plan = boundaries.evaluate_fixture(fixture, plan, widened_quick)
        self.assertTrue(any("silently widened to entire assembly" in p for p in problems_plan), problems_plan)

        # 2. Execution-time widening: command had a filter, but executed TRX included out-of-filter stress case.
        widened_ev = results.Evidence(
            source="trx",
            executed=2,
            names={
                "Ravia.Maps.Tests.M5c1MapsProjectionGpxTests.WebMercator_RoundTripAccuracy_AcrossZoom0To20",
                "Ravia.Maps.Tests.M5c1MapsProjectionGpxTests.PolylineSimplifier_DenseStress12000Points_SimplifiesWithinBudget",
            },
        )
        problems_exec = boundaries.evaluate_fixture(
            fixture, plan, picked, executed_evidence={"test.maps": widened_ev},
        )
        self.assertTrue(any("silently widened during execution" in p for p in problems_exec), problems_exec)

    def test_l10_non_tilde_filter_terms_never_wildcard_every_class(self):
        self.assertTrue(boundaries._filter_term_matches_class("FullyQualifiedName~RadioButtonStateTests", "RadioButtonStateTests"))
        self.assertTrue(boundaries._filter_term_matches_class("FullyQualifiedName=Ravia.Controls.Tests.RadioButtonStateTests", "RadioButtonStateTests"))
        self.assertFalse(boundaries._filter_term_matches_class("FullyQualifiedName=OtherTests", "RadioButtonStateTests"))
        self.assertFalse(boundaries._filter_term_matches_class("FullyQualifiedName=", "RadioButtonStateTests"))
        self.assertFalse(boundaries._filter_term_matches_class("FullyQualifiedName~", "RadioButtonStateTests"))
        self.assertFalse(boundaries._filter_term_matches_class("NotAValidFilter", "RadioButtonStateTests"))

    def test_b8_explicit_full_fallback_cannot_pass_independence_fixture(self):
        fixture, plan, _ = self._run_fixture("maps-projection-private")
        full_plan = copy.deepcopy(plan)
        full_plan["mode"] = "full"
        full_plan["escalations"] = [{"reason": "Forced fallback"}]
        problems = boundaries.evaluate_fixture(fixture, full_plan)
        self.assertTrue(any("Explicit full fallback cannot pass" in p for p in problems), problems)

    # Check 4 negative controls (Condition 7 / Auditor Minor 3 & Minor 6 & Condition 2)

    def test_condition7_dropping_controls_input_users_fails_boundaries_directly(self):
        manifest = copy.deepcopy(self.manifest)
        controls = next(m for m in manifest["modules"] if m["id"] == "controls")
        controls["test_groups"] = [g for g in controls["test_groups"] if g["id"] != "controls-input-users"]
        problems, checked = boundaries.check_private_consumers(manifest, self.tree, self.graph)
        self.assertGreater(checked, 40)
        self.assertTrue(
            any("RangeSlider.cs" in p and "test.rendering" in p for p in problems),
            problems,
        )

    def test_condition7_unregistered_controls_or_maps_consumer_class_fails_boundaries(self):
        for rel, body, expected_src in (
            (
                "tests/Ravia.Rendering.Tests/UnregisteredRangeSliderConsumerTests.cs",
                b"using Xunit;\npublic class UnregisteredRangeSliderConsumerTests {\n"
                b"  [Fact] public void UsesSlider() { var _ = typeof(RangeSlider); }\n}\n",
                "src/Ravia.Controls/Inputs/RangeSlider.cs",
            ),
            (
                "tests/Ravia.Rendering.Tests/UnregisteredMapControllerConsumerTests.cs",
                b"using Xunit;\npublic class UnregisteredMapControllerConsumerTests {\n"
                b"  [Fact] public void UsesMap() { var _ = typeof(MapController); }\n}\n",
                "src/Ravia.Maps/MapController.cs",
            ),
        ):
            with self.subTest(rel=rel):
                tree = self.overlay(added={rel: body})
                g = graph.build(tree, self.manifest)
                problems, _ = boundaries.check_private_consumers(self.manifest, tree, g)
                self.assertTrue(
                    any(expected_src in p and Path(rel).stem in p for p in problems),
                    problems,
                )

    def test_minor6_removed_or_null_consumer_group_filter_raises_clean_manifest_error(self):
        raw = json.loads((ROOT / "tools/validation/modules.json").read_text(encoding="utf-8"))
        for mode in ("missing", "null", "blank"):
            with self.subTest(mode=mode):
                mutated = copy.deepcopy(raw)
                controls = next(m for m in mutated["modules"] if m["id"] == "controls")
                group = next(g for g in controls["test_groups"] if g["id"] == "controls-radio-users")
                if mode == "missing":
                    del group["filter"]
                elif mode == "null":
                    group["filter"] = None
                else:
                    group["filter"] = "   "
                with self.assertRaises(planner.ManifestError):
                    planner.normalize(mutated, ROOT)

        # Also guard in-memory mutated manifest inside Composer.compose().
        manifest = copy.deepcopy(self.manifest)
        controls = next(m for m in manifest["modules"] if m["id"] == "controls")
        group = next(g for g in controls["test_groups"] if g["id"] == "controls-radio-users")
        group["filter"] = None
        rb = "src/Ravia.Controls/Inputs/RadioButton.cs"
        text = self.tree.read([rb])[rb].decode("utf-8-sig")
        snap = changes.Snapshot(changes.Baseline("a" * 40, "b" * 40, "topic", "fixture"), fingerprint="f" * 64)
        snap.add(rb, "unstaged: modified")
        with self.assertRaisesRegex(planner.ManifestError, "controls-radio-users.*filter"):
            planner.compose(snap, self.graph, self.graph, manifest, file_diffs={rb: (text, text + "\n// edit\n")})

    def test_condition2_private_runtime_plan_surfaces_non_replacing_note(self):
        _, plan, _ = self._run_fixture("runtime-hidpi-private")
        self.assertTrue(
            any("Non-replacing affected route (Condition 2)" in note and "Ravia.Three.Tests" in note
                and "Ravia.Web.Tests" in note and "Ravia.Integration.Tests" in note
                for note in plan["notes"]),
            plan["notes"],
        )


class CSharpSurfaceClassificationTests(unittest.TestCase):
    """Conservative C# public-surface diff inspection on real RaviaUi files."""

    def test_web_mercator_paired_private_and_public_edits(self):
        path = "src/Ravia.Maps/WebMercatorProjection.cs"
        src = (ROOT / path).read_text(encoding="utf-8-sig")
        mod = {"id": "maps", "private_inputs": [path], "contract_inputs": []}

        # Private edit: rename local `wrapped` inside NormalizeLongitude.
        priv = src.replace("double wrapped =", "double wrappedLon =").replace(
            "wrapped == 180.0 ? -180.0 : wrapped", "wrappedLon == 180.0 ? -180.0 : wrappedLon"
        )
        self.assertEqual("private", choice.classify_csharp_edit(path, src, priv, mod)["scope"])

        # Public constant edit: DefaultTileSize = 512.
        pub_const = src.replace("public const int DefaultTileSize = 256;", "public const int DefaultTileSize = 512;")
        res_const = choice.classify_csharp_edit(path, src, pub_const, mod)
        self.assertEqual("public_surface", res_const["scope"])
        self.assertTrue(any("DefaultTileSize" in d for d in res_const["surface_changes"]))

        # Default argument edit: int tileSize = 512.
        pub_default = src.replace("int tileSize = DefaultTileSize", "int tileSize = 512", 1)
        res_def = choice.classify_csharp_edit(path, src, pub_default, mod)
        self.assertEqual("public_surface", res_def["scope"])
        self.assertTrue(any("WorldSize" in d for d in res_def["surface_changes"]))

    def test_radiobutton_paired_private_and_public_surface_edits(self):
        path = "src/Ravia.Controls/Inputs/RadioButton.cs"
        src = (ROOT / path).read_text(encoding="utf-8-sig")
        mod = {"id": "controls", "private_inputs": ["src/Ravia.Controls/Inputs/**"], "contract_inputs": []}

        # Private helper extraction in OnParametersSet.
        idx = src.rfind("}")
        priv = (
            src[:idx].replace(
                "_scope.Coordinator.Upsert(Id, RootKey, Value, Disabled || _scope.GroupDisabled, ElementNode.NoneIndex);",
                "_scope.Coordinator.Upsert(Id, RootKey, Value, IsEffectivelyDisabled(), ElementNode.NoneIndex);",
            )
            + "\n    private bool IsEffectivelyDisabled() => Disabled || _scope.GroupDisabled;\n"
            + src[idx:]
        )
        self.assertEqual("private", choice.classify_csharp_edit(path, src, priv, mod)["scope"])

        # Public surface mutations must ALL widen.
        mutations = {
            "rename_disabled": src.replace("public bool Disabled { get; set; }", "public bool IsDisabled { get; set; }"),
            "drop_parameter_attr": src.replace("[Parameter]\n    public bool Disabled", "public bool Disabled"),
            "restrict_setter": src.replace("public bool Disabled { get; set; }", "public bool Disabled { get; private set; }"),
            "change_base_type": src.replace(": RaviaComponent", ": object"),
            "add_generic_constraint": src.replace(": RaviaComponent", ": RaviaComponent where TValue : struct"),
            "add_preproc_directive": "#if DEBUG\n#endif\n" + src,
        }
        for name, edited in mutations.items():
            with self.subTest(name=name):
                res = choice.classify_csharp_edit(path, src, edited, mod)
                self.assertEqual("public_surface", res["scope"], res)
                self.assertTrue(res["surface_changes"], res)

    def test_struct_layout_and_contract_inputs_never_classify_private(self):
        struct_src = (
            "using System.Runtime.InteropServices;\n"
            "[StructLayout(LayoutKind.Sequential)]\n"
            "public struct Packet { private int _a; }\n"
        )
        mod = {"id": "engine", "private_inputs": ["src/Ravia/**"], "contract_inputs": ["src/Ravia/Arena/FramePacket.cs"]}
        self.assertEqual(
            "unreviewed",
            choice.classify_csharp_edit("src/Ravia/Other.cs", struct_src, struct_src.replace("_a", "_b"), mod)["scope"],
        )
        self.assertEqual(
            "contract",
            choice.classify_csharp_edit("src/Ravia/Arena/FramePacket.cs", "class A {}", "class A {}", mod)["scope"],
        )

    def test_csharp_tuple_property_and_struct_private_fields_never_classify_as_private(self):
        mod = {"id": "engine", "contract_inputs": [], "private_inputs": ["src/Ravia/Layout/**"]}
        # F4a: Tuple-typed property accessor change must NOT be misclassified as a method body.
        tuple_before = "public sealed class Box { public (int A, int B) Bounds { get; private set; } }"
        tuple_after = "public sealed class Box { public (int A, int B) Bounds { get; set; } }"
        self.assertEqual(
            "public_surface",
            choice.classify_csharp_edit("src/Ravia/Layout/Box.cs", tuple_before, tuple_after, mod)["scope"],
        )
        # F4b: Private instance field change inside a public struct affects sizeof/blittability/unmanaged.
        struct_before = "public readonly struct Handle { private readonly int _x; public int X => _x; }"
        struct_after = "public readonly struct Handle { private readonly object _x; public int X => 0; }"
        self.assertEqual(
            "public_surface",
            choice.classify_csharp_edit("src/Ravia/Layout/Handle.cs", struct_before, struct_after, mod)["scope"],
        )

    def test_rust_surface_classifier_fails_closed_on_all_breaking_cases(self):
        mod = {"id": "native-geometry", "contract_inputs": [], "private_inputs": ["native/ravia_geometry/src/overlay.rs"]}
        path = "native/ravia_geometry/src/overlay.rs"
        # Pure body-only edit stays private.
        base_rs = (
            "pub const PLACEMENT_NONE: u8 = 0;\n"
            "#[must_use]\n"
            "pub fn place(x: f32) -> f32 { let v = x + 1.0; v }\n"
        )
        self.assertEqual(
            "private",
            choice.classify_csharp_edit(path, base_rs, base_rs.replace("let v =", "let val =").replace("; v", "; val"), mod)["scope"],
        )
        # F2: All 7 breaking public Rust edits MUST NOT classify as private.
        breaking_pairs = [
            # 1. Operator/punctuation in pub fn signature (&) and pub const (-, | vs +).
            ("pub fn f(x: f32) -> f32 { x }", "pub fn f(x: &f32) -> f32 { *x }"),
            ("pub const OFF: i32 = 1;", "pub const OFF: i32 = -1;"),
            ("pub const MASK: u32 = 1 | 2;", "pub const MASK: u32 = 1 + 2;"),
            # 2. Inherent and trait impl blocks.
            ("struct S;\nimpl S { pub fn bar(&self) -> u32 { 1 } }",
             "struct S;\nimpl S { pub fn renamed(&self) -> u32 { 1 } }"),
            ("struct S;\nimpl Default for S { fn default() -> Self { Self } }",
             "struct S;\nimpl Clone for S { fn clone(&self) -> Self { Self } }"),
            # 3. Exported macro_rules!.
            ("#[macro_export]\nmacro_rules! m { () => { 1 }; }",
             "#[macro_export]\nmacro_rules! m { () => { 2 }; }"),
            # 4. Inner attribute before private item.
            ("#![allow(dead_code)]\nfn helper() {}", "#![forbid(unsafe_code)]\nfn helper() {}"),
            # 5. Raw string / cfg attribute.
            ('pub fn f() -> &\'static str { r#"a"# }', 'pub fn f() -> &\'static str { r#"b"# }'),
            ('#[cfg(feature = "a")]\npub fn f() {}', '#[cfg(feature = "b")]\npub fn f() {}'),
            # 6. Lifetime difference in pub fn signature.
            ("pub fn pick<'a>(x: &'a str, _y: &str) -> &'a str { x }",
             "pub fn pick<'a, 'b>(x: &'a str, _y: &'b str) -> &'a str { x }"),
        ]
        for before, after in breaking_pairs:
            with self.subTest(before=before):
                scope = choice.classify_csharp_edit(path, before, after, mod)["scope"]
                self.assertIn(scope, ("public_surface", "unreviewed"),
                              f"Breaking Rust edit falsely classified as {scope!r}: {before!r} -> {after!r}")


if __name__ == "__main__":
    unittest.main()
