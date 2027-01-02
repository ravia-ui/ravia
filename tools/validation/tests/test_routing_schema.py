"""Tests for DX2 Step 1.4 ownership schema, Cargo feature forwarding, and impact/prerequisite separation."""

import copy
import json
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import changes
import graph
import inventory_audit
import planner

ROOT = Path(__file__).resolve().parents[3]


def mini_manifest(**overrides):
    base = {
        "schema_version": 1,
        "solution": "App.slnx",
        "full": ["ci.full"],
        "graph": {},
        "templates": {"format": "fmt.managed", "build": "build.strict"},
        "checks": [
            {"id": "ci.full", "stage": "full", "command": ["make", "ci"]},
            {"id": "fmt.managed", "command": ["dotnet", "format", "{subject}", "{files}"]},
            {"id": "build.strict", "command": ["dotnet", "build", "{subject}"]},
            {"id": "test.core", "suite": True, "command": ["dotnet", "test", "tests/Core.Tests/Core.Tests.csproj"],
             "projects": ["tests/Core.Tests/Core.Tests.csproj"]},
            {"id": "test.feat", "suite": True, "command": ["dotnet", "test", "tests/Feat.Tests/Feat.Tests.csproj"],
             "projects": ["tests/Feat.Tests/Feat.Tests.csproj"]},
            {"id": "integration.feat", "stage": "integration", "command": ["make", "feat-int"]},
        ],
        "modules": [
            {"id": "core", "layer": "Ravia UI Runtime", "owner": "B/C",
             "inputs": ["src/Core/**"], "projects": ["src/Core/Core.csproj"]},
            {"id": "feat", "layer": "Plugins & Features", "owner": "C",
             "inputs": ["src/Feat/**"], "projects": ["src/Feat/Feat.csproj"],
             "allowed_dependencies": ["core"]},
            {"id": "tests-core", "layer": "Tests & Verification", "owner": "C",
             "inputs": ["tests/Core.Tests/**"], "projects": ["tests/Core.Tests/Core.Tests.csproj"],
             "allowed_dependencies": ["core"]},
            {"id": "tests-feat", "layer": "Tests & Verification", "owner": "C",
             "inputs": ["tests/Feat.Tests/**"], "projects": ["tests/Feat.Tests/Feat.Tests.csproj"],
             "allowed_dependencies": ["core", "feat"]},
        ],
    }
    base.update(overrides)
    return base


def memory_tree(files):
    encoded = {path: content.encode("utf-8") if isinstance(content, str) else content
               for path, content in files.items()}
    return graph.Tree(encoded.keys(), lambda paths: {p: encoded[p] for p in paths})


class CargoFeatureForwardingTests(unittest.TestCase):
    """DX2 Step 2.0 / 1.4 Cargo optional dependency and feature forwarding graph fixtures."""

    def _build_native_tree(self, native_toml, gpu_toml, three_toml=None, extra_files=None):
        files = {
            "App.slnx": "<Solution />",
            "native/Cargo.toml": (
                '[workspace]\nmembers = ["ravia_native", "ravia_gpu", "ravia_three"]\n'
            ),
            "native/ravia_native/Cargo.toml": native_toml,
            "native/ravia_native/src/lib.rs": "pub fn f() {}\n",
            "native/ravia_gpu/Cargo.toml": gpu_toml,
            "native/ravia_gpu/src/lib.rs": "pub fn g() {}\n",
            "native/ravia_three/Cargo.toml": three_toml or '[package]\nname = "ravia_three"\nversion = "0.1.0"\n',
            "native/ravia_three/src/lib.rs": "pub fn t() {}\n",
        }
        if extra_files:
            files.update(extra_files)
        manifest = {"solution": "App.slnx", "graph": {}}
        return graph.build(memory_tree(files), manifest)

    def test_non_optional_crate_forwards_feature_to_local_flavour(self):
        """ravia_native#three -> ravia_gpu/three -> ravia_gpu#three -> ravia_three."""
        g = self._build_native_tree(
            native_toml=(
                '[package]\nname = "ravia_native"\nversion = "0.1.0"\n'
                '[features]\ndefault = []\nthree = ["ravia_gpu/three"]\n'
                '[dependencies]\nravia_gpu = { path = "../ravia_gpu" }\n'
            ),
            gpu_toml=(
                '[package]\nname = "ravia_gpu"\nversion = "0.1.0"\n'
                '[features]\ndefault = []\nthree = ["dep:ravia_three"]\n'
                '[dependencies]\nravia_three = { path = "../ravia_three", optional = true }\n'
            ),
        )
        self.assertEqual([], g.unresolved)
        self.assertIn("native/ravia_gpu/Cargo.toml#three", g.nodes)
        self.assertIn("native/ravia_native/Cargo.toml#three", g.nodes)
        # Editing ravia_three impacts ravia_gpu#three and ravia_native#three, NOT default builds.
        starts = {node: ("native/ravia_three/src/lib.rs", edge)
                  for node, edge in g.direct("native/ravia_three/src/lib.rs").items()}
        impacted = g.impact(starts)
        self.assertIn("native/ravia_three/Cargo.toml", impacted)
        self.assertIn("native/ravia_gpu/Cargo.toml#three", impacted)
        self.assertIn("native/ravia_native/Cargo.toml#three", impacted)
        self.assertNotIn("native/ravia_gpu/Cargo.toml", impacted)
        self.assertNotIn("native/ravia_native/Cargo.toml", impacted)
        # Build prerequisites of ravia_native#three include ravia_gpu#three and ravia_three.
        prereqs = g.build_prerequisites(["native/ravia_native/Cargo.toml#three"])
        self.assertIn("native/ravia_gpu/Cargo.toml#three", prereqs)
        self.assertIn("native/ravia_three/Cargo.toml", prereqs)

    def test_weak_optional_feature_forwarding_connects_flavour(self):
        """ravia_gpu?/three forwards to ravia_gpu/Cargo.toml#three without error."""
        g = self._build_native_tree(
            native_toml=(
                '[package]\nname = "ravia_native"\nversion = "0.1.0"\n'
                '[features]\ndefault = []\ngpu = ["dep:ravia_gpu"]\nthree = ["ravia_gpu?/three"]\n'
                '[dependencies]\nravia_gpu = { path = "../ravia_gpu", optional = true }\n'
            ),
            gpu_toml=(
                '[package]\nname = "ravia_gpu"\nversion = "0.1.0"\n'
                '[features]\ndefault = []\nthree = ["dep:ravia_three"]\n'
                '[dependencies]\nravia_three = { path = "../ravia_three", optional = true }\n'
            ),
        )
        self.assertEqual([], g.unresolved)
        starts = {node: ("native/ravia_three/src/lib.rs", edge)
                  for node, edge in g.direct("native/ravia_three/src/lib.rs").items()}
        impacted = g.impact(starts)
        self.assertIn("native/ravia_native/Cargo.toml#three", impacted)
        self.assertEqual("cargo weak feature",
                         g.references["native/ravia_native/Cargo.toml#three"]["native/ravia_gpu/Cargo.toml#three"].kind)
        self.assertNotIn("native/ravia_native/Cargo.toml", impacted)

    def test_missing_forwarded_edge_fails_expected_impact_negative_control(self):
        """Dropping `ravia_gpu/three` from ravia_native breaks impact from ravia_three to ravia_native#three."""
        g = self._build_native_tree(
            native_toml=(
                '[package]\nname = "ravia_native"\nversion = "0.1.0"\n'
                '[features]\ndefault = []\nthree = []\n'
                '[dependencies]\nravia_gpu = { path = "../ravia_gpu" }\n'
            ),
            gpu_toml=(
                '[package]\nname = "ravia_gpu"\nversion = "0.1.0"\n'
                '[features]\ndefault = []\nthree = ["dep:ravia_three"]\n'
                '[dependencies]\nravia_three = { path = "../ravia_three", optional = true }\n'
            ),
        )
        starts = {node: ("native/ravia_three/src/lib.rs", edge)
                  for node, edge in g.direct("native/ravia_three/src/lib.rs").items()}
        impacted = g.impact(starts)
        self.assertIn("native/ravia_gpu/Cargo.toml#three", impacted)
        self.assertNotIn("native/ravia_native/Cargo.toml#three", impacted)

    def test_unknown_forwarded_subfeature_reports_unresolved_problem(self):
        """Forwarding a nonexistent local feature is reported as unresolved instead of silently dropped."""
        g = self._build_native_tree(
            native_toml=(
                '[package]\nname = "ravia_native"\nversion = "0.1.0"\n'
                '[features]\nthree = ["ravia_gpu/does_not_exist"]\n'
                '[dependencies]\nravia_gpu = { path = "../ravia_gpu" }\n'
            ),
            gpu_toml=(
                '[package]\nname = "ravia_gpu"\nversion = "0.1.0"\n'
                '[features]\ndefault = []\n'
            ),
        )
        self.assertTrue(any("does_not_exist" in item["detail"] for item in g.unresolved), g.unresolved)

    def test_default_features_inline_features_build_deps_targets_and_workspace_deps(self):
        """Covers default forwarding, inline dep features, build-dependencies, target cfgs, and workspace deps."""
        extra = {
            "native/Cargo.toml": (
                '[workspace]\nmembers = ["ravia_native", "ravia_gpu", "ravia_three", "ravia_build_helper"]\n'
                '[workspace.dependencies]\nravia_gpu = { path = "ravia_gpu" }\n'
            ),
            "native/ravia_build_helper/Cargo.toml": '[package]\nname = "ravia_build_helper"\nversion = "0.1.0"\n',
            "native/ravia_build_helper/src/lib.rs": "pub fn h() {}\n",
        }
        g = self._build_native_tree(
            native_toml=(
                '[package]\nname = "ravia_native"\nversion = "0.1.0"\n'
                '[features]\ndefault = ["bundle"]\nbundle = ["ravia_gpu/three"]\n'
                'all = ["ext_alias"]\next_alias = ["ravia_gpu/ext_opt"]\n'
                '[dependencies]\nravia_gpu = { workspace = true, default-features = false }\n'
                '[target.\'cfg(target_os = "macos")\'.build-dependencies]\n'
                'ravia_build_helper = { path = "../ravia_build_helper" }\n'
            ),
            gpu_toml=(
                '[package]\nname = "ravia_gpu"\nversion = "0.1.0"\n'
                '[features]\ndefault = []\nthree = ["dep:ravia_three"]\n'
                '[dependencies]\n'
                'ravia_three = { path = "../ravia_three", optional = true }\n'
                'ext_opt = { version = "1.0", optional = true }\n'
            ),
            extra_files=extra,
        )
        self.assertEqual([], g.unresolved)
        # Default feature `bundle` forwarded `ravia_gpu/three` onto ravia_native default node.
        starts_three = {node: ("native/ravia_three/src/lib.rs", edge)
                        for node, edge in g.direct("native/ravia_three/src/lib.rs").items()}
        impacted_three = g.impact(starts_three)
        self.assertIn("native/ravia_native/Cargo.toml", impacted_three)
        self.assertNotIn("native/ravia_gpu/Cargo.toml", impacted_three)
        # Target-specific build-dependency impacts ravia_native.
        starts_helper = {node: ("native/ravia_build_helper/src/lib.rs", edge)
                         for node, edge in g.direct("native/ravia_build_helper/src/lib.rs").items()}
        self.assertIn("native/ravia_native/Cargo.toml", g.impact(starts_helper))


class RoutingSchemaValidationTests(unittest.TestCase):
    """Strict validation of DX2 ownership and routing fields in planner.normalize()."""

    def test_valid_dx2_metadata_normalizes_cleanly(self):
        data = mini_manifest(
            fixtures=[{
                "id": "fixture.core-data",
                "owner": "core",
                "inputs": ["src/Core/data/**"],
                "outputs": ["src/Core/bin/data.bin"],
            }],
        )
        data["modules"][1]["contract_inputs"] = ["src/Feat/IContract.cs"]
        data["modules"][1]["private_inputs"] = ["src/Feat/Internal.cs"]
        data["modules"][1]["fixtures"] = ["fixture.core-data"]
        data["modules"][1]["sibling_edges"] = [{
            "target": "core",
            "reason": "Explicit compatibility bridge",
            "inputs": ["src/Feat/IContract.cs"],
            "checks": ["integration.feat"],
        }]
        data["checks"][4]["fixtures"] = ["fixture.core-data"]
        manifest = planner.normalize(data, ROOT)
        self.assertIn("fixture.core-data", manifest["fixtures"])
        self.assertEqual(["fixture.core-data"], manifest["checks"]["test.feat"]["fixtures"])

    def test_invalid_layer_or_owner_is_rejected(self):
        bad_layer = mini_manifest()
        bad_layer["modules"][0]["layer"] = "Made Up Layer"
        with self.assertRaisesRegex(planner.ManifestError, "unknown layer"):
            planner.normalize(bad_layer, ROOT)

        bad_check_layer = mini_manifest()
        bad_check_layer["checks"][3]["layer"] = "Not A Layer"
        with self.assertRaisesRegex(planner.ManifestError, "unknown layer"):
            planner.normalize(bad_check_layer, ROOT)

        bad_owner = mini_manifest()
        bad_owner["modules"][0]["owner"] = "   "
        with self.assertRaisesRegex(planner.ManifestError, "owner"):
            planner.normalize(bad_owner, ROOT)

    def test_malformed_allowed_dependencies_are_rejected(self):
        for bad_deps, pattern in (
            (["does-not-exist"], "unknown allowed_dependencies"),
            (["feat"], "cannot reference self"),
            (["core", "core"], "duplicate"),
            ([""], "blank or non-string"),
            ("core", "must be a list"),
        ):
            with self.subTest(bad_deps=bad_deps):
                data = mini_manifest()
                data["modules"][1]["allowed_dependencies"] = bad_deps
                with self.assertRaisesRegex(planner.ManifestError, pattern):
                    planner.normalize(data, ROOT)

    def test_duplicate_and_unknown_fixtures_are_rejected(self):
        dup_fixture = mini_manifest(fixtures=[
            {"id": "fixture.a", "owner": "core", "inputs": ["src/Core/**"]},
            {"id": "fixture.a", "owner": "core", "inputs": ["src/Core/**"]},
        ])
        with self.assertRaisesRegex(planner.ManifestError, "duplicate or blank fixture"):
            planner.normalize(dup_fixture, ROOT)

        bad_owner = mini_manifest(fixtures=[
            {"id": "fixture.a", "owner": "ghost", "inputs": ["src/Core/**"]},
        ])
        with self.assertRaisesRegex(planner.ManifestError, "unknown owner module"):
            planner.normalize(bad_owner, ROOT)

        bad_build_check = mini_manifest(fixtures=[
            {"id": "fixture.a", "owner": "core", "inputs": ["src/Core/**"], "build_check": "prep.missing"},
        ])
        with self.assertRaisesRegex(planner.ManifestError, "unknown build_check"):
            planner.normalize(bad_build_check, ROOT)

        unknown_mod_ref = mini_manifest()
        unknown_mod_ref["modules"][0]["fixtures"] = ["fixture.missing"]
        with self.assertRaisesRegex(planner.ManifestError, "unknown fixtures"):
            planner.normalize(unknown_mod_ref, ROOT)

        unknown_check_ref = mini_manifest()
        unknown_check_ref["checks"][3]["fixtures"] = ["fixture.missing"]
        with self.assertRaisesRegex(planner.ManifestError, "unknown fixtures"):
            planner.normalize(unknown_check_ref, ROOT)

        dup_check_ref = mini_manifest(fixtures=[
            {"id": "fixture.a", "owner": "core", "inputs": ["src/Core/**"]},
        ])
        dup_check_ref["checks"][3]["fixtures"] = ["fixture.a", "fixture.a"]
        with self.assertRaisesRegex(planner.ManifestError, "duplicate"):
            planner.normalize(dup_check_ref, ROOT)

    def test_contract_private_overlap_and_bad_sibling_edges_are_rejected(self):
        overlap = mini_manifest()
        overlap["modules"][0]["contract_inputs"] = ["src/Core/A.cs"]
        overlap["modules"][0]["private_inputs"] = ["src/Core/A.cs"]
        with self.assertRaisesRegex(planner.ManifestError, "both contract and private"):
            planner.normalize(overlap, ROOT)

        for edge, pattern in (
            ({"target": "missing", "reason": "r"}, "invalid target"),
            ({"target": "feat", "reason": "r"}, "invalid target"),
            ({"target": "core", "reason": "  "}, "non-empty string"),
            ({"target": "core", "reason": "r", "checks": ["no.such.check"]}, "unknown checks"),
        ):
            with self.subTest(edge=edge):
                data = mini_manifest()
                data["modules"][1]["sibling_edges"] = [edge]
                with self.assertRaisesRegex(planner.ManifestError, pattern):
                    planner.normalize(data, ROOT)

    def test_sibling_edge_fires_only_for_declared_inputs_and_never_implicitly(self):
        data = mini_manifest()
        data["modules"][1]["sibling_edges"] = [{
            "target": "core",
            "reason": "Shared wire contract",
            "inputs": ["src/Feat/Wire.cs"],
            "checks": ["integration.feat"],
        }]
        manifest = planner.normalize(data, ROOT)
        tree = memory_tree({
            "App.slnx": (
                '<Solution><Project Path="src/Core/Core.csproj" />'
                '<Project Path="src/Feat/Feat.csproj" />'
                '<Project Path="tests/Core.Tests/Core.Tests.csproj" />'
                '<Project Path="tests/Feat.Tests/Feat.Tests.csproj" /></Solution>'
            ),
            "src/Core/Core.csproj": '<Project Sdk="Microsoft.NET.Sdk" />',
            "src/Core/Core.cs": "class Core;\n",
            "src/Feat/Feat.csproj": (
                '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>'
                '<ProjectReference Include="../Core/Core.csproj" /></ItemGroup></Project>'
            ),
            "src/Feat/Private.cs": "class Private;\n",
            "src/Feat/Wire.cs": "class Wire;\n",
            "tests/Core.Tests/Core.Tests.csproj": (
                '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>'
                '<ProjectReference Include="../../src/Core/Core.csproj" /></ItemGroup></Project>'
            ),
            "tests/Feat.Tests/Feat.Tests.csproj": (
                '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>'
                '<ProjectReference Include="../../src/Feat/Feat.csproj" /></ItemGroup></Project>'
            ),
        })
        g = graph.build(tree, manifest)
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="topic", source="test")

        # Private edit does NOT fire sibling edge and does NOT pull Core into affected.
        snap_priv = changes.Snapshot(base, fingerprint="1" * 64)
        snap_priv.add("src/Feat/Private.cs", "unstaged: modified")
        plan_priv = planner.compose(snap_priv, g, g, manifest)
        self.assertNotIn("integration.feat", {c["check"] for c in plan_priv["integration_extras"]})
        self.assertNotIn("test.core", {c["check"] for c in plan_priv["checks"]})
        self.assertNotIn("src/Core/Core.csproj", [a["node"] for a in plan_priv["affected"]])
        feat_check, = [c for c in plan_priv["checks"] if c["check"] == "test.feat"]
        self.assertIn("src/Core/Core.csproj", feat_check["build_prerequisites"]["unchanged_nodes"])

        # Wire edit fires the explicit sibling edge.
        snap_wire = changes.Snapshot(base, fingerprint="2" * 64)
        snap_wire.add("src/Feat/Wire.cs", "unstaged: modified")
        plan_wire = planner.compose(snap_wire, g, g, manifest)
        self.assertIn("integration.feat", {c["check"] for c in plan_wire["integration_extras"]})
        feat_wire, = [c for c in plan_wire["checks"] if c["check"] == "test.feat"]
        self.assertEqual(["integration.feat"], feat_wire["deferred_integration"])

    def test_private_checks_l0_geometry_and_package_feature_inventory_schema(self):
        data = mini_manifest(
            package_feature_inventory={
                "default": {
                    "manifest": "native/Cargo.toml",
                    "features": ["default"],
                    "enabled_packages": ["ravia_geometry", "ravia_native"],
                    "lint_check": "build.strict",
                    "coverage_check": None,
                },
            },
        )
        data["modules"][0]["layer"] = "L0-geometry"
        data["modules"][1]["private_checks"] = ["test.feat"]
        manifest = planner.normalize(data, ROOT)
        self.assertIn("default", manifest["package_feature_inventory"])
        self.assertEqual(["test.feat"], manifest["modules"][1]["private_checks"])

        bad_priv = mini_manifest()
        bad_priv["modules"][1]["private_checks"] = ["no.such.check"]
        with self.assertRaisesRegex(planner.ManifestError, "unknown checks"):
            planner.normalize(bad_priv, ROOT)

        bad_inv = mini_manifest(package_feature_inventory={
            "default": {
                "manifest": "native/Cargo.toml",
                "features": ["default"],
                "enabled_packages": ["ravia_geometry"],
                "lint_check": "no.such.lint",
            },
        })
        with self.assertRaisesRegex(planner.ManifestError, "unknown check"):
            planner.normalize(bad_inv, ROOT)


class LiveRepositoryOwnershipAndSeparationTests(unittest.TestCase):
    """Verify DX2 W1 Step 1.4 ownership metadata and impact vs prerequisite separation on RaviaUi."""

    @classmethod
    def setUpClass(cls):
        cls.manifest = planner.load_manifest(ROOT)
        cls.tree = graph.work_tree(ROOT)
        cls.graph = graph.build(cls.tree, cls.manifest)

    def _plan(self, *paths):
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="topic", source="test")
        snapshot = changes.Snapshot(base, fingerprint="f" * 64)
        for path in paths:
            snapshot.add(path, "committed: modified")
        return planner.compose(snapshot, self.graph, self.graph, self.manifest)

    def test_full_escalation_keeps_all_standalone_integration_checks(self):
        catalog = json.loads((ROOT / "tools/validation/modules.json").read_text(encoding="utf-8"))
        # Per-app templates are covered by aot.desktop. Scans are nested in their full suites.
        standalone = {item["id"] for item in catalog["checks"]
                      if item.get("stage") == "integration" and not item.get("each") and not item.get("within")}
        self.assertLessEqual(standalone, set(catalog["full_integration"]))
        plan = self._plan("Directory.Build.props")
        self.assertEqual("full", plan["mode"])
        extras = {item["check"]: item for item in plan["integration_extras"]}
        consumer = extras["android.consumers"]
        self.assertIn("android.source-and-pack", extras)
        self.assertIn("package.pack", extras)
        self.assertIn("android.source-and-pack", consumer["depends"])
        self.assertIn("package.pack", consumer["depends"])
        self.assertEqual(["make", "check-android-consumers", "PREVIOUS_FEED=artifacts/nuget-previous", "LEGACY_ONLY=1"],
                         consumer["command"])
        self.assertLessEqual({"dotnet", "maui-mobile", "Android SDK", "Android NDK", "cargo", "python3",
                              "artifacts/nuget-previous"}, set(consumer["tools"]))

    def test_all_manifest_modules_have_canonical_layer_and_owner_matching_inventory(self):
        self.assertEqual(114, len(self.manifest["modules"]))
        for module in self.manifest["modules"]:
            mid = module["id"]
            self.assertIn(mid, inventory_audit.AREA_BY_MODULE, mid)
            _, expected_layer, expected_owner = inventory_audit.AREA_BY_MODULE[mid]
            self.assertEqual(expected_layer, module["layer"], mid)
            self.assertEqual(expected_owner, module["owner"], mid)
            self.assertIn(module["layer"], planner.LAYERS, mid)

    def test_key_w1_w2_owners_declare_accurate_dependencies_contracts_and_fixtures(self):
        by_id = {m["id"]: m for m in self.manifest["modules"]}
        node_to_mod = {p: m["id"] for m in self.manifest["modules"] for p in m["projects"]}
        key_owners = ("maps", "maplibre", "maps-web", "web", "engine", "gpu", "native-frame", "native-engine", "controls", "navigation", "richtext", "host-android",
                      "native-paint", "native-images", "native-text", "native-gpu", "native-software", "host-android-core", "video-android",
                      "audio", "audio-android", "camera", "camera-android",
                      "billing", "billing-android", "webview", "webview-android", "push", "push-android",
                      "rust-bindings", "sqlite", "tests-ravia", "tests-rendering", "tests-controls-rendering", "tests-navigation", "tests-richtext",
                      "tests-tools", "tests-a2ui", "tests-video", "tests-audio", "tests-camera",
                      "tests-webview", "tests-billing", "tests-push", "tests-integration", "tests-rust", "tests-sqlite", "tests-runtime", "tests-controls", "tests-portable", "tests-maps", "tests-maplibre")
        for mid in key_owners:
            mod = by_id[mid]
            self.assertTrue(mod["allowed_dependencies"], f"{mid} missing allowed_dependencies")
            actual_deps = {
                node_to_mod[t]
                for p in mod["projects"]
                for t, edge in self.graph.references.get(p, {}).items()
                if t in node_to_mod and node_to_mod[t] != mid and edge.kind not in ("cargo workspace", "cargo patch")
            }
            self.assertLessEqual(actual_deps, set(mod["allowed_dependencies"]),
                                 f"{mid} actual direct deps exceed allowed_dependencies")
        for mid in ("tests-rendering", "tests-tools", "tests-integration", "tests-rust", "tests-portable"):
            self.assertTrue(by_id[mid]["fixtures"], f"{mid} missing declared fixtures")
        for mod in self.manifest["modules"]:
            for kind in ("contract_inputs", "private_inputs"):
                for glob in mod[kind]:
                    self.assertTrue(any(graph.matches(glob, path) for path in self.tree.files),
                                    f"{mod['id']}.{kind} glob {glob!r} matches no tracked file")

    def test_build_prerequisites_are_separate_from_affected_and_explain_deferred_integration(self):
        # M0 app-only edit: Ravia runtime is compiled as a build prerequisite, never affected or unit-tested.
        m0_plan = self._plan("samples/Ravia.Samples.M0/Program.cs")
        self.assertEqual("affected", m0_plan["mode"])
        affected_nodes = {item["node"] for item in m0_plan["affected"]}
        self.assertEqual({"samples/Ravia.Samples.M0/Ravia.Samples.M0.csproj"}, affected_nodes)
        build_m0, = [c for c in m0_plan["checks"] if c["check"] == "build.strict"]
        self.assertIn("src/Ravia/Ravia.csproj", build_m0["build_prerequisites"]["unchanged_nodes"])
        self.assertNotIn("src/Ravia/Ravia.csproj", affected_nodes)
        self.assertIn("aot.M0", build_m0["deferred_integration"])
        self.assertEqual([], [c for c in m0_plan["integration_extras"] if c["check"] == "aot.M0"][0]["deferred_integration"])

        # Mixed edit attributes deferred integration per changed module.
        mixed = self._plan("src/Ravia.LanguageServer/Program.cs", "src/Ravia.Host.Android.Core/FrameDeliveryWatch.cs")
        lsp_check, = [c for c in mixed["checks"] if c["check"] == "test.language-server"]
        android_build, = [c for c in mixed["checks"]
                          if c["check"] == "build.strict"
                          and c["subject"] == "src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj"]
        self.assertIn("scan.render-signature", lsp_check["deferred_integration"])
        self.assertNotIn("aot.mobile-android", lsp_check["deferred_integration"])
        self.assertNotIn("build.android", lsp_check["deferred_integration"])
        self.assertIn("aot.mobile-android", android_build["deferred_integration"])
        self.assertIn("src/Ravia.Compiler/Ravia.Compiler.csproj",
                      lsp_check["build_prerequisites"]["unchanged_nodes"])
        self.assertNotIn("src/Ravia.Compiler/Ravia.Compiler.csproj",
                         {item["node"] for item in mixed["affected"]})

    def test_every_tracked_file_has_exact_one_owner_and_zero_unresolved_edges(self):
        self.assertEqual([], self.graph.unresolved)
        tracked = changes.split(changes.git(ROOT, "ls-files", "-z"))
        bad = {path: found for path in tracked if len(found := planner.owners(self.manifest, path)) != 1}
        self.assertEqual({}, bad)

    def test_sibling_edge_for_suite_runs_unfiltered_and_maplibre_web_stays_scoped(self):
        # Editing Ravia.MapLibre.Web must NOT drag in unfiltered desktop test.rendering.
        web_plan = self._plan("src/Ravia.MapLibre.Web/BrowserMapLibreEngine.QueriesSpritesAndEnvironment.cs")
        rendering_checks = [c for c in web_plan["checks"] if c["check"] == "test.rendering"]
        self.assertEqual([], rendering_checks)

        # A non-private Maps edit still reaches test.rendering unfiltered via the direct project reference,
        # without requiring a broad sibling_edge on maps.
        maps_plan = self._plan("src/Ravia.Maps/WebMercatorProjection.cs")
        rendering_entry, = [c for c in maps_plan["checks"] if c["check"] == "test.rendering"]
        self.assertIsNone(rendering_entry["filter"])
        self.assertNotIn("sibling edge to tests-rendering", " ".join(rendering_entry["reasons"]))

    def test_dx3_w1_private_consumers_and_android_adapter_pack_targets_routing(self):
        # Moved sample tests stay covered on private edits to native layers and controls.
        sw_plan = self._plan("native/ravia_software/src/canvas.rs")
        self.assertIn("test.samples.m14", {c["check"] for c in sw_plan["checks"]})
        three_prod = self._plan("native/ravia_gpu/src/three_producer.rs")
        self.assertLessEqual({"test.three", "test.samples.m10", "test.three.video"},
                             {c["check"] for c in three_prod["checks"]})
        slider_plan = self._plan("src/Ravia.Controls/Inputs/Slider.cs")
        self.assertLessEqual({"test.samples.m14", "test.samples.m15", "test.samples.m16", "test.samples.m16.web"},
                             {c["check"] for c in slider_plan["checks"]})
        # Core Android host edits select optional pack + adapter consumer checks.
        core_plan = self._plan("src/Ravia.Host.Android.Core/IAndroidHostHooks.cs")
        self.assertLessEqual({"package.pack-optional", "android.adapter-consumers"},
                             {c["check"] for c in core_plan["integration_extras"]})
        # Shared Android adapter pack targets affect all 5 Android adapters without pulling iOS extras.
        pack_targets = "tools/Ravia.AndroidAdapterPack.targets"
        self.assertEqual(["device-features"], planner.owners(self.manifest, pack_targets))
        pack_plan = self._plan(pack_targets)
        affected_nodes = {a["node"] for a in pack_plan["affected"]}
        for adapter in ("Audio", "Billing", "Camera", "PushNotifications", "WebView"):
            self.assertIn(f"src/Ravia.{adapter}.Android/Ravia.{adapter}.Android.csproj", affected_nodes)
        self.assertLessEqual({"package.pack-optional", "android.adapter-consumers"},
                             {c["check"] for c in pack_plan["integration_extras"]})
        self.assertNotIn("aot.mobile-ios", {c["check"] for c in pack_plan["integration_extras"]})

    def test_h12_and_m13_android_probes_factor_shared_source_and_pack_without_duplication(self):
        # M13: lean + direct pack + Three live in shared `android.source-and-pack` (no package.pack dep),
        # while `android.consumers` (Feed A, LEGACY_ONLY=1) and `android.adapter-consumers` (Feed B, adapters-legacy)
        # depend on `android.source-and-pack` so full integration runs lean+pack+Three ONCE!
        sp_check = self.manifest["checks"]["android.source-and-pack"]
        self.assertIn("source-and-pack", sp_check["command"])
        self.assertNotIn("package.pack", sp_check["depends"])
        self.assertNotIn("package.pack-optional", sp_check["depends"])

        adapter_check = self.manifest["checks"]["android.adapter-consumers"]
        self.assertIn("adapters-legacy", adapter_check["command"])
        self.assertIn("--manifest", adapter_check["command"])
        self.assertIn("artifacts/dx3/w1/nuget-pre-dx3.sha256", adapter_check["tools"])
        self.assertEqual(["android.source-and-pack", "package.pack-optional"], adapter_check["depends"])

        # Android-only adapter edit selects android.source-and-pack + android.adapter-consumers + package.pack-optional,
        # without dragging in package.pack!
        audio_plan = self._plan("src/Ravia.Audio.Android/AndroidAudioService.cs")
        audio_extras = {c["check"] for c in audio_plan["integration_extras"]}
        self.assertLessEqual({"android.source-and-pack", "android.adapter-consumers", "package.pack-optional"}, audio_extras)
        self.assertNotIn("package.pack", audio_extras)

        # Portable adapter edit reaches its Android adapter transitively -> selects shared source-and-pack + Feed B!
        cam_plan = self._plan("src/Ravia.Camera/CameraView.cs")
        cam_extras = {c["check"] for c in cam_plan["integration_extras"]}
        self.assertLessEqual({"android.source-and-pack", "android.adapter-consumers", "package.pack-optional"}, cam_extras)

        # Core/Host Android edits select shared source-and-pack + Feed A + Feed B!
        core_plan = self._plan("src/Ravia.Host.Android.Core/IAndroidHostHooks.cs")
        core_extras = {c["check"] for c in core_plan["integration_extras"]}
        self.assertLessEqual(
            {"android.source-and-pack", "android.consumers", "android.adapter-consumers",
             "package.pack", "package.pack-optional"},
            core_extras,
        )

        # Unrelated Apple adapter edit must NOT select Android probes.
        apple_plan = self._plan("src/Ravia.Audio.Apple/AppleAudioService.cs")
        apple_extras = {c["check"] for c in apple_plan["integration_extras"]}
        self.assertNotIn("android.source-and-pack", apple_extras)
        self.assertNotIn("android.consumers", apple_extras)
        self.assertNotIn("android.adapter-consumers", apple_extras)

    def test_m8_m16_program_selects_app_build_and_focused_startup_without_general_ravia_suite(self):
        import choice
        prog_plan = self._plan("samples/Ravia.Samples.M16/Program.cs")
        check_ids = {c["check"] for c in prog_plan["checks"]}
        self.assertIn("build.sample-m16", check_ids)
        self.assertIn("test.samples.m16", check_ids)
        self.assertNotIn("test.ravia", check_ids)
        self.assertNotIn("test.runtime", check_ids)
        self.assertNotIn("test.samples.m14", check_ids)

        q = choice.quick(prog_plan, self.manifest, ROOT)
        self.assertIn("test.samples.m16", q.chosen)
        self.assertEqual("FullyQualifiedName~M16StartupTests", q.chosen["test.samples.m16"]["filter"])

    def test_m5_m6_android_consumer_compile_link_and_feed_manifest_guards(self):
        import importlib.util
        import tempfile
        import hashlib
        helpers_spec = importlib.util.spec_from_file_location(
            "android_consumer_helpers", ROOT / "tests/AndroidHostConsumers/helpers.py"
        )
        helpers_mod = importlib.util.module_from_spec(helpers_spec)
        sys.modules[helpers_spec.name] = helpers_mod
        helpers_spec.loader.exec_module(helpers_mod)
        verify_spec = importlib.util.spec_from_file_location(
            "android_consumer_verify", ROOT / "tests/AndroidHostConsumers/verify.py"
        )
        verify_mod = importlib.util.module_from_spec(verify_spec)
        sys.modules[verify_spec.name] = verify_mod
        verify_spec.loader.exec_module(verify_mod)

        # M5: Linking src/Ravia.Video.Android/AndroidVideoFrameRules.cs conditionally or late before CoreCompile MUST fail closed!
        import os
        import subprocess
        from unittest.mock import patch
        with tempfile.TemporaryDirectory(prefix="ravia-m5-") as tmp:
            tmp_path = Path(tmp)
            for fname in ("Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"):
                (tmp_path / fname).write_text("<Project />", encoding="utf-8")
            probe_dir = tmp_path / "LeanAudio"
            probe_dir.mkdir()
            ok_main = probe_dir / "MainActivity.cs"
            ok_main.write_text("public static class MainActivity {}\n", encoding="utf-8")
            forbidden_link = ROOT / "src/Ravia.Video.Android/AndroidVideoFrameRules.cs"
            # Conditional <Compile Condition="'$(RaviaBuildAndroidNativeRust)' == 'true'"> + late BeforeCompile addition!
            proj_file = probe_dir / "LeanAudio.csproj"
            proj_file.write_text(
                '<Project Sdk="Microsoft.NET.Sdk">\n'
                '  <PropertyGroup><TargetFramework>net11.0</TargetFramework><ImplicitUsings>disable</ImplicitUsings></PropertyGroup>\n'
                '  <ItemGroup Condition="\'$(RaviaBuildAndroidNativeRust)\' == \'true\'">\n'
                f'    <Compile Include="{forbidden_link}" Link="LinkedVideo.cs" />\n'
                '  </ItemGroup>\n'
                '  <Target Name="InjectLateLink" BeforeTargets="BeforeCompile">\n'
                f'    <ItemGroup><Compile Include="{ROOT / "src/Ravia.Video.Android/AndroidVideoPlugin.cs"}" /></ItemGroup>\n'
                '  </Target>\n'
                '</Project>\n',
                encoding="utf-8",
            )
            audit_args = helpers_mod.compile_audit_args(probe_dir)
            proc = subprocess.run(
                ["dotnet", "msbuild", str(proj_file), "-nr:false", "-nologo",
                 "-t:BeforeCompile,_RaviaRecordCompileInputs", "-p:RaviaBuildAndroidNativeRust=true", *audit_args],
                cwd=tmp_path, capture_output=True, text=True, check=False,
            )
            self.assertEqual(0, proc.returncode, proc.stdout + proc.stderr)
            recorded = helpers_mod.read_compile_audit_inputs(probe_dir, "LeanAudio")
            self.assertTrue(any(p.endswith("AndroidVideoFrameRules.cs") for p in recorded), recorded)
            self.assertTrue(any(p.endswith("AndroidVideoPlugin.cs") for p in recorded), recorded)
            with self.assertRaises(RuntimeError) as ctx:
                helpers_mod.check_compile_input_paths(
                    "LeanAudio probe", recorded,
                    probe_dir=probe_dir, repo_root=ROOT, allowed_src_projects=(),
                )
            self.assertIn("AndroidVideoFrameRules.cs", str(ctx.exception))
            self.assertIn("AndroidVideoPlugin.cs", str(ctx.exception))

        # M6 & M10: Aliased feeds, tampered manifests, missing default manifest, and alternate feed without --manifest MUST fail closed!
        with tempfile.TemporaryDirectory(prefix="ravia-m6-") as tmp:
            feed_dir = Path(tmp) / "feed"
            cand_dir = Path(tmp) / "cand"
            feed_dir.mkdir()
            cand_dir.mkdir()
            pkg = feed_dir / "Ravia.Audio.Android.0.1.0.nupkg"
            pkg.write_bytes(b"v1")
            link_dir = Path(tmp) / "alias"
            link_dir.symlink_to(feed_dir)
            with self.assertRaises(RuntimeError):
                verify_mod._reject_aliased_feeds("adapters-legacy", feed_dir, feed_dir)
            with self.assertRaises(RuntimeError):
                verify_mod._reject_aliased_feeds("adapters-legacy", feed_dir, link_dir)

            manifest_file = Path(tmp) / "feed.sha256"
            digest = hashlib.sha256(b"v1").hexdigest()
            manifest_file.write_text(f"{digest}  artifacts/nuget-pre-dx3/{pkg.name}\n", encoding="utf-8")
            helpers_mod.verify_feed_sha256_manifest(feed_dir, manifest_file)
            pkg.write_bytes(b"tampered")
            with self.assertRaises(RuntimeError):
                helpers_mod.verify_feed_sha256_manifest(feed_dir, manifest_file)

            # M10: alternate --pre-dx3-feed without explicit --manifest fails closed!
            with self.assertRaises(RuntimeError) as alt_ctx:
                verify_mod.adapters_legacy(Path(tmp) / "work", feed_dir, cand_dir, manifest_path=None)
            self.assertIn("--manifest", str(alt_ctx.exception))

            # M10: missing default manifest on default feed path fails closed (never silently skips)!
            fake_root = Path(tmp) / "fake-repo"
            def_feed = fake_root / "artifacts/nuget-pre-dx3"
            def_feed.mkdir(parents=True)
            (def_feed / "Ravia.0.1.0.nupkg").write_bytes(b"x")
            with patch.object(verify_mod.H, "ROOT", fake_root):
                with self.assertRaises(RuntimeError) as miss_ctx:
                    verify_mod.adapters_legacy(Path(tmp) / "work2", def_feed, cand_dir, manifest_path=None)
            self.assertIn("Missing frozen feed checksum manifest", str(miss_ctx.exception))

        # H20 & M15: standalone `make check-android-consumers` invokes `source-and-pack` (stopping immediately if
        # lean fails even when pack would succeed) and forwards `--manifest` for default and alternate PRE_DX3_FEED!
        mk_default = subprocess.run(
            ["make", "-n", "check-android-consumers", "PREVIOUS_FEED=artifacts/nuget-previous",
             "PRE_DX3_FEED=artifacts/nuget-pre-dx3"],
            cwd=ROOT, capture_output=True, text=True, check=True,
        ).stdout
        self.assertIn("verify.py source-and-pack", mk_default)
        self.assertNotIn("verify.py lean;", mk_default)
        self.assertIn("--manifest", mk_default)
        self.assertIn("artifacts/dx3/w1/nuget-pre-dx3.sha256", mk_default)

        mk_alt = subprocess.run(
            ["make", "-n", "check-android-consumers", "PREVIOUS_FEED=artifacts/nuget-previous",
             "PRE_DX3_FEED=/custom/feed-b", "PRE_DX3_MANIFEST=/custom/feed-b.sha256"],
            cwd=ROOT, capture_output=True, text=True, check=True,
        ).stdout
        self.assertIn("--pre-dx3-feed \"/custom/feed-b\"", mk_alt)
        self.assertIn("--manifest \"/custom/feed-b.sha256\"", mk_alt)

        # H20 runtime proof: inside `source-and-pack`, a failing `lean` aborts BEFORE `direct_pack` can mask it!
        pack_called = []
        with patch.dict(os.environ, {"RAVIA_RUN_ID": "test-h20"}), \
                patch.object(verify_mod, "lean", side_effect=RuntimeError("lean probe failed")), \
                patch.object(verify_mod, "direct_pack", side_effect=lambda *a, **k: pack_called.append(True)), \
                patch.object(sys, "argv", ["verify.py", "source-and-pack"]):
            with self.assertRaisesRegex(RuntimeError, "lean probe failed"):
                verify_mod.main()
        self.assertEqual([], pack_called)


if __name__ == "__main__":
    unittest.main()
