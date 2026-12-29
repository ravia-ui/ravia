#!/usr/bin/env python3
"""Permanent DX2 boundary and independence-selection checker (Step 1.4 / B1 & B8).

Fast, read-only CLI (`python3 tools/validation/boundaries.py --check`) suitable as a `ci:`
prerequisite. Never recurses into another gate and runs no compilers or external build tools.

Checks:
  1. Manifest & Graph Ownership: 0 unresolved edges, exact single ownership of every tracked and
     untracked non-ignored repo file, valid DX2 metadata schema.
  2. Forbidden Dependency Enforcement (B1): transitive `.csproj`, imported `.targets`/`.props`,
     and `Cargo.toml` closures against `allowed_dependencies`, bindgen isolation, and the tracked
     `FE-01`..`FE-10` legacy debt list (rejecting any new forbidden edge with its exact path).
  3. Independence Acceptance Fixtures (B8): frozen required/forbidden check and filter bounds for
     migrated routes, including paired same-file private vs public edits.
"""

import argparse
from collections import deque
from dataclasses import dataclass, field
import json
from pathlib import Path
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes
import choice
import graph
import inventory_audit
import planner
import results

ROOT = Path(__file__).resolve().parents[2]
CARGO_META_EDGES = frozenset({"cargo workspace", "cargo patch"})
BINDGEN_MODULES = frozenset({"rust-bindings", "samples-m6b-crate"})
ALLOWED_BINDGEN_OWNERS = frozenset({"rust-bindings", "samples-m6b", "tests-ravia", "tests-rust"})
ALLOWED_RUST_API_CONSUMERS = ALLOWED_BINDGEN_OWNERS | frozenset({"learn-snippets"})
TOOLING_ONLY_MODULES = frozenset({"toolchain", "mobile-tools"})
CORE_FORBIDDEN_TARGETS = frozenset({
    "gpu", "host", "host-desktop", "host-android", "host-ios", "native-engine", "native-three",
    "controls", "maps", "video", "three", "device-features", "testing", "rust-bindings",
    "samples-desktop", "samples-m2c", "samples-m10", "samples-m6b", "samples-m6b-crate",
    "samples-web", "tests-ravia", "tests-portable", "tests-maps", "tests-maplibre",
})
MANAGED_ONLY_FORBIDDEN = frozenset({
    "gpu", "host-desktop", "host-android", "host-ios", "native-engine", "native-three",
    "testing", "rust-bindings", "samples-m6b-crate",
})
LEGACY_DEBT_IDS = frozenset({f"FE-{i:02d}" for i in range(1, 11)})


@dataclass(frozen=True)
class AcceptanceFixture:
    """Frozen required/forbidden bounds for a migrated independence route (DX2 §6 / B8)."""
    id: str
    description: str
    paths: tuple
    edits: dict = field(default_factory=dict)
    expected_mode: str = "affected"
    required_affected_checks: frozenset = frozenset()
    forbidden_affected_checks: frozenset = frozenset()
    required_affected_nodes: frozenset = frozenset()
    forbidden_affected_nodes: frozenset = frozenset()
    required_integration_extras: frozenset = frozenset()
    required_quick_checks: frozenset = frozenset()
    forbidden_quick_checks: frozenset = frozenset()
    required_quick_filters: dict = field(default_factory=dict)
    forbidden_quick_filters: dict = field(default_factory=dict)
    require_unfiltered_quick: frozenset = frozenset()
    require_public_surface_widening: bool = False


# Check 1: Manifest & Graph Ownership


def check_manifest_and_ownership(manifest, tree, g):
    """Verify 0 unresolved edges, exact single file ownership, and valid DX2 metadata."""
    problems = []
    for item in g.unresolved:
        problems.append(f"Unresolved graph edge: {item['source']} {item['detail']}")

    node_owners = {}
    for mod in manifest["modules"]:
        mid = mod["id"]
        if mod["layer"] is None or mod["layer"] not in planner.LAYERS:
            problems.append(f"Module {mid!r} has missing or invalid layer {mod['layer']!r}")
        if not mod["owner"] or not str(mod["owner"]).strip():
            problems.append(f"Module {mid!r} has missing owner")
        for proj in mod["projects"]:
            if proj in node_owners:
                problems.append(f"Project {proj} is owned by multiple modules: {node_owners[proj]} and {mid}")
            else:
                node_owners[proj] = mid
            if proj not in g.nodes:
                problems.append(f"Module {mid!r} lists nonexistent project {proj}")
        for kind in ("contract_inputs", "private_inputs"):
            for glob in mod[kind]:
                if not any(graph.matches(glob, path) for path in tree.files):
                    problems.append(f"Module {mid}.{kind} glob {glob!r} matches no file in repository")

    for node in sorted(g.nodes):
        if node not in node_owners:
            problems.append(f"Graph node {node} is missing from modules.json projects")

    for path in sorted(tree.files):
        found = planner.owners(manifest, path)
        if len(found) == 0:
            problems.append(f"Unowned repository file: {path}")
        elif len(found) > 1:
            problems.append(f"Ambiguous file ownership for {path}: {found}")

    crate_names = {
        Path(node).parent.name for node in g.nodes
        if node.endswith("/Cargo.toml") and "#" not in node
    }
    for variant, spec in manifest.get("package_feature_inventory", {}).items():
        if spec["manifest"] not in tree.files:
            problems.append(f"package_feature_inventory.{variant}: missing manifest {spec['manifest']}")
        for pkg in spec["enabled_packages"]:
            if pkg not in crate_names:
                problems.append(f"package_feature_inventory.{variant}: unknown enabled package {pkg!r}")

    return problems


# Check 2: Forbidden Dependency Enforcement (B1)


def _format_dep_path(steps):
    out = [steps[0][0]]
    for target, kind, via in steps[1:]:
        via_note = f" via {via}" if via and via != target and via != out[-1] else ""
        out.append(f"{target} ({kind}{via_note})")
    return " -> ".join(out)


def _build_dependency_adjacency(manifest, g):
    """Build concrete dependency adjacency (excluding workspace metadata) across projects and imports."""
    node_to_mod = {p: mod["id"] for mod in manifest["modules"] for p in mod["projects"]}
    adj = {node: [] for node in g.nodes}

    for src, targets in g.references.items():
        for dst, edge in sorted(targets.items()):
            if edge.kind in CARGO_META_EDGES:
                continue
            adj.setdefault(src, []).append((dst, edge.kind, edge.via))

    for path, targets in sorted(g.exact.items()):
        if path in g.shared:
            continue
        path_owners = planner.owners(manifest, path)
        path_mod = path_owners[0] if len(path_owners) == 1 else None
        for proj, edge in sorted(targets.items()):
            if edge.kind == "import" or "RaviaRust" in edge.kind or edge.kind == "tool":
                target_node = path if path in g.nodes else path
                if target_node != proj:
                    adj.setdefault(proj, []).append((target_node, edge.kind, edge.via))
                    if path_mod and target_node not in node_to_mod:
                        node_to_mod[target_node] = path_mod

    return adj, node_to_mod


def _reachable_module_paths(starts, adj, node_to_mod):
    """BFS returning {target_module: shortest_path_steps} reachable from start nodes."""
    visited = {}
    module_paths = {}
    queue = deque()
    for s in sorted(starts):
        path = [(s, None, None)]
        visited[s] = path
        queue.append((s, path))
    while queue:
        node, path = queue.popleft()
        for dst, kind, via in adj.get(node, ()):
            if dst in visited:
                continue
            nxt = [*path, (dst, kind, via)]
            visited[dst] = nxt
            mod = node_to_mod.get(dst)
            if mod and mod not in module_paths:
                module_paths[mod] = nxt
            queue.append((dst, nxt))
    return visited, module_paths


def check_forbidden_dependencies(root, manifest, tree, g):
    """Enforce allowed_dependencies closures, bindgen isolation, core invariants, and FE-01..FE-10."""
    problems = []
    adj, node_to_mod = _build_dependency_adjacency(manifest, g)
    by_id = {m["id"]: m for m in manifest["modules"]}
    managed_only_suites = {
        proj
        for item in manifest["checks"].values()
        if item["suite"] and item.get("native_mode") == "ManagedOnly"
        for proj in item["projects"]
    }

    for mod in manifest["modules"]:
        mid = mod["id"]
        if not mod["projects"]:
            continue
        visited, mod_paths = _reachable_module_paths(mod["projects"], adj, node_to_mod)

        # 1. Transitive allowed_dependencies closure (including explicit empty `[]` for leaf crates).
        if mod.get("allowed_dependencies_declared"):
            allowed = set(mod["allowed_dependencies"]) | {mid} | TOOLING_ONLY_MODULES
            for target_mod, steps in sorted(mod_paths.items()):
                if target_mod not in allowed:
                    problems.append(
                        f"Forbidden transitive dependency for {mid} on {target_mod} "
                        f"(not in allowed_dependencies): {_format_dep_path(steps)}"
                    )

        # 2. Bindgen / M6b isolation (B1): no non-bindgen module may import Ravia.Rust.targets or M6b crate.
        if mid not in ALLOWED_BINDGEN_OWNERS:
            for bind_mod in sorted(BINDGEN_MODULES):
                if bind_mod == "rust-bindings" and mid in ALLOWED_RUST_API_CONSUMERS:
                    continue
                if bind_mod in mod_paths:
                    problems.append(
                        f"Forbidden bindgen dependency (B1) in {mid} on {bind_mod}: "
                        f"{_format_dep_path(mod_paths[bind_mod])}"
                    )
            for node, steps in sorted(visited.items()):
                if node != steps[0][0] and (
                    "Ravia.Rust.targets" in node
                    or "ravia-rust-bindgen.sh" in node
                    or "samples/Ravia.Samples.M6b/rust" in node
                ):
                    problems.append(
                        f"Forbidden bindgen trigger (B1) in {mid}: {_format_dep_path(steps)}"
                    )

        # 3. Core runtime direction invariant.
        if mid == "engine":
            for bad_mod in sorted(CORE_FORBIDDEN_TARGETS & set(mod_paths)):
                problems.append(
                    f"Core layer inversion in {mid} -> {bad_mod}: {_format_dep_path(mod_paths[bad_mod])}"
                )

        # 4. Production projects never depend on tests/ or samples/.
        for proj in mod["projects"]:
            if proj.startswith("src/"):
                for target, edge in sorted(g.references.get(proj, {}).items()):
                    if target.startswith(("tests/", "samples/")):
                        problems.append(
                            f"Production-to-test/sample dependency: {proj} -> {target} ({edge.kind} via {edge.via})"
                        )

        # 5. ManagedOnly isolated test suites (other than host-aware tests-portable) cannot pull GPU/native.
        if any(p in managed_only_suites for p in mod["projects"]) and mid != "tests-portable":
            for bad_mod in sorted(MANAGED_ONLY_FORBIDDEN & set(mod_paths)):
                problems.append(
                    f"ManagedOnly suite {mid} transitively pulls forbidden native/GPU module {bad_mod}: "
                    f"{_format_dep_path(mod_paths[bad_mod])}"
                )

    # 6. Legacy debt audit (FE-01..FE-10): existing tracked edges are reported; any NEW edge fails.
    legacy_debt = []
    if root is not None and Path(root).is_dir() and (Path(root) / "tools/validation/modules.json").is_file():
        hidden = inventory_audit.audit_hidden_builds_and_fixtures(root, g)
        edges = inventory_audit.detect_forbidden_edges(root, g, hidden)
        for edge in edges:
            if edge["status"] == "new" or edge["id"] not in LEGACY_DEBT_IDS:
                problems.append(
                    f"New forbidden edge {edge['id']} ({edge['kind']}): {edge['from']} -> {edge['to']}"
                )
            else:
                legacy_debt.append(edge)

    return problems, legacy_debt


# Check 3: Independence Acceptance Fixtures (B8)


def _apply_disposable_edit(tree, path, fn):
    raw = tree.read([path]).get(path)
    if raw is None:
        return None, None
    before = raw.decode("utf-8-sig")
    after = fn(before)
    if after == before:
        raise ValueError(f"Disposable fixture edit produced no change for {path}")
    return before, after


def default_acceptance_fixtures(manifest, tree):
    """Frozen independence acceptance fixtures for migrated DX2 routes."""
    checks = manifest["checks"]
    fixtures = []

    if "samples/Ravia.Samples.M0/Program.cs" in tree.files:
        fixtures.append(AcceptanceFixture(
            id="m0-app-only",
            description="M0 app-only edit selects M0 build/AOT and forbids framework unit suites",
            paths=("samples/Ravia.Samples.M0/Program.cs",),
            required_affected_checks=frozenset({"fmt.managed", "build.strict"}),
            forbidden_affected_checks=frozenset({
                "test.ravia", "test.portable", "test.maps", "test.maplibre",
                "test.compiler", "test.language-server", "test.web", "test.three",
                "test.macos", "rust.coverage.default", "rust.coverage.three",
            }),
            required_affected_nodes=frozenset({"samples/Ravia.Samples.M0/Ravia.Samples.M0.csproj"}),
            forbidden_affected_nodes=frozenset({
                "src/Ravia/Ravia.csproj", "src/Ravia.Gpu/Ravia.Gpu.csproj", "src/Ravia.Host/Ravia.Host.csproj",
            }),
            required_integration_extras=frozenset({"aot.M0"}),
            required_quick_checks=frozenset({"fmt.managed", "build.strict"}),
            forbidden_quick_checks=frozenset({"test.ravia", "test.portable", "test.maps", "test.web"}),
        ))

    wmp = "src/Ravia.Maps/WebMercatorProjection.cs"
    if wmp in tree.files and "test.maps" in checks:
        wmp_priv = _apply_disposable_edit(
            tree, wmp,
            lambda s: s.replace(
                "double wrapped = ((longitude + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;\n"
                "        return wrapped == 180.0 ? -180.0 : wrapped;",
                "double wrappedLon = ((longitude + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;\n"
                "        return wrappedLon == 180.0 ? -180.0 : wrappedLon;",
            ),
        )
        fixtures.append(AcceptanceFixture(
            id="maps-projection-private",
            description="Private rename of local `wrapped` in WebMercatorProjection stays scoped to Maps",
            paths=(wmp,),
            edits={wmp: wmp_priv},
            required_affected_checks=frozenset({"fmt.managed", "test.maps", "test.maplibre"}),
            forbidden_affected_checks=frozenset({
                "test.ravia", "test.portable", "test.macos", "test.three",
                "test.compiler", "test.language-server", "test.web", "rust.coverage.default",
            }),
            forbidden_affected_nodes=frozenset({"src/Ravia/Ravia.csproj", "src/Ravia.Gpu/Ravia.Gpu.csproj"}),
            required_integration_extras=frozenset({"aot.M5c2", "web.parity"}),
            required_quick_checks=frozenset({"fmt.managed", "test.maps"}),
            forbidden_quick_checks=frozenset({
                "test.ravia", "test.portable", "test.maplibre", "test.web", "test.three", "test.macos",
            }),
            required_quick_filters={"test.maps": frozenset({
                "FullyQualifiedName~M5c1MapsProjectionGpxTests.WebMercator",
            })},
            forbidden_quick_filters={"test.maps": frozenset({
                "FullyQualifiedName~M5c1MapsProjectionGpxTests.PolylineSimplifier",
            })},
        ))

        wmp_pub = _apply_disposable_edit(
            tree, wmp,
            lambda s: s.replace("public const int DefaultTileSize = 256;", "public const int DefaultTileSize = 512;"),
        )
        fixtures.append(AcceptanceFixture(
            id="maps-projection-public-const",
            description="Changing public const DefaultTileSize=512 widens to all consumers",
            paths=(wmp,),
            edits={wmp: wmp_pub},
            required_affected_checks=frozenset({"fmt.managed", "test.maps", "test.maplibre", "test.ravia", "test.web"}),
            required_affected_nodes=frozenset({
                "src/Ravia.Maps/Ravia.Maps.csproj",
                "src/Ravia.MapLibre/Ravia.MapLibre.csproj",
                "samples/Ravia.Samples.M5c2/Ravia.Samples.M5c2.csproj",
            }),
            required_integration_extras=frozenset({"aot.M5c2", "web.parity", "package.verify"}),
            required_quick_checks=frozenset({"fmt.managed", "test.maps"}),
            require_unfiltered_quick=frozenset({"test.maps"}),
            require_public_surface_widening=True,
        ))

    poly = "src/Ravia.Maps/Gpx/PolylineSimplifier.cs"
    if poly in tree.files and "test.maps" in checks:
        poly_priv = _apply_disposable_edit(
            tree, poly,
            lambda s: s.replace("if (points.Length", "// private comment\n        if (points.Length", 1)
            if "if (points.Length" in s else s + "\n// private body note\n",
        )
        fixtures.append(AcceptanceFixture(
            id="maps-polyline-stress-private",
            description="Private PolylineSimplifier edit selects polyline stress in quick without projection",
            paths=(poly,),
            edits={poly: poly_priv},
            required_affected_checks=frozenset({"fmt.managed", "test.maps", "test.maplibre"}),
            forbidden_affected_checks=frozenset({"test.ravia", "test.portable", "test.three", "test.web"}),
            required_quick_checks=frozenset({"fmt.managed", "test.maps"}),
            forbidden_quick_checks=frozenset({"test.ravia", "test.portable", "test.three", "test.web"}),
            required_quick_filters={"test.maps": frozenset({
                "FullyQualifiedName~M5c1MapsProjectionGpxTests.PolylineSimplifier",
            })},
            forbidden_quick_filters={"test.maps": frozenset({
                "FullyQualifiedName~M5c1MapsProjectionGpxTests.WebMercator",
            })},
        ))

    tile = "src/Ravia.Maps/Tiles/MemoryMapTileCache.cs"
    if tile in tree.files and "test.maps" in checks:
        fixtures.append(AcceptanceFixture(
            id="maps-tiles-focus",
            description="Maps Tiles edit selects portable maps-tiles tests alongside retained native-decode test",
            paths=(tile,),
            required_affected_checks=frozenset({"fmt.managed", "test.maps", "test.ravia"}),
            required_quick_checks=frozenset({"fmt.managed", "test.maps", "test.ravia"}),
            required_quick_filters={"test.maps": frozenset({
                "FullyQualifiedName~M5c1MapsProjectionGpxTests.MapController_AndTileSources",
                "FullyQualifiedName~M5c1MapsProjectionGpxTests.TileCacheAndHttpSource",
            })},
        ))

    ml_filter = "src/Ravia.MapLibre/MapLibreFilterEvaluator.cs"
    if ml_filter in tree.files and "test.maplibre" in checks:
        ml_priv = _apply_disposable_edit(
            tree, ml_filter,
            lambda s: s + "\n// private comment\n",
        )
        fixtures.append(AcceptanceFixture(
            id="maplibre-fake-provider-private",
            description="Private MapLibreFilterEvaluator edit selects fake provider tests without Maps/GPU/OS",
            paths=(ml_filter,),
            edits={ml_filter: ml_priv},
            required_affected_checks=frozenset({"fmt.managed", "test.maplibre"}),
            forbidden_affected_checks=frozenset({
                "test.ravia", "test.maps", "test.portable", "test.three", "test.macos", "test.web",
            }),
            required_quick_checks=frozenset({"fmt.managed", "test.maplibre"}),
            forbidden_quick_checks=frozenset({
                "test.ravia", "test.maps", "test.portable", "test.three", "test.macos", "test.web",
            }),
            required_quick_filters={"test.maplibre": frozenset({
                "FullyQualifiedName~M5c3aMapLibreTier1NativeTests",
            })},
        ))

    pkt = "src/Ravia/Arena/FramePacket.cs"
    if pkt in tree.files:
        fixtures.append(AcceptanceFixture(
            id="shared-contract-frame-packet",
            description="Shared FramePacket contract widens to all producers and consumers (no private shortcut)",
            paths=(pkt,),
            required_affected_checks=frozenset({
                "fmt.managed", "test.portable", "test.ravia", "test.maps",
                "test.maplibre", "test.web", "test.three", "test.compiler",
                "rust.coverage.default", "rust.coverage.three",
            }),
            required_integration_extras=frozenset({"aot.M0", "aot.M16", "native.modes"}),
        ))

    rb = "src/Ravia.Controls/Inputs/RadioButton.cs"
    if rb in tree.files:
        def _extract_rb_helper(src):
            idx = src.rfind("}")
            body = src[:idx].replace(
                "_scope.Coordinator.Upsert(Id, RootKey, Value, Disabled || _scope.GroupDisabled, ElementNode.NoneIndex);",
                "_scope.Coordinator.Upsert(Id, RootKey, Value, IsEffectivelyDisabled(), ElementNode.NoneIndex);",
            )
            return body + "\n    private bool IsEffectivelyDisabled() => Disabled || _scope.GroupDisabled;\n" + src[idx:]

        rb_priv = _apply_disposable_edit(tree, rb, _extract_rb_helper)
        ctrl_suite = "test.controls" if "test.controls" in checks else "test.portable"
        ctrl_forbidden = frozenset({
            "test.ravia", "test.maps", "test.maplibre", "test.three", "test.macos",
            "test.compiler", "test.language-server", "test.web",
            "rust.coverage.default", "rust.coverage.three",
            *(("test.runtime",) if "test.runtime" in checks else ()),
        })
        fixtures.append(AcceptanceFixture(
            id="radiobutton-private-helper",
            description="Private helper extraction in RadioButton stays scoped and forbids sibling/GPU/OS suites",
            paths=(rb,),
            edits={rb: rb_priv},
            required_affected_checks=frozenset({"fmt.managed", ctrl_suite}),
            forbidden_affected_checks=ctrl_forbidden,
            required_quick_checks=frozenset({"fmt.managed", ctrl_suite}),
            forbidden_quick_checks=ctrl_forbidden,
        ))

        rb_pub = _apply_disposable_edit(
            tree, rb,
            lambda s: s.replace("public bool Disabled { get; set; }", "public bool IsDisabled { get; set; }"),
        )
        fixtures.append(AcceptanceFixture(
            id="radiobutton-public-rename-disabled",
            description="Renaming [Parameter] public bool Disabled widens to compiler/markup and all consumers",
            paths=(rb,),
            edits={rb: rb_pub},
            required_affected_checks=frozenset({
                "fmt.managed", "test.compiler", "test.portable", "test.ravia", "test.web", "test.three",
            }),
            required_affected_nodes=frozenset({
                "src/Ravia.Controls/Ravia.Controls.csproj",
                "src/Ravia.A2Ui/Ravia.A2Ui.csproj",
                "tests/Ravia.Compiler.Tests/Ravia.Compiler.Tests.csproj",
            }),
            required_integration_extras=frozenset({"aot.M4b", "aot.M16", "web.e2e", "package.verify"}),
            required_quick_checks=frozenset({"fmt.managed", ctrl_suite}),
            require_unfiltered_quick=frozenset({ctrl_suite}),
            require_public_surface_widening=True,
        ))

    overlay_rs = "native/ravia_geometry/src/overlay.rs"
    if overlay_rs in tree.files and "test.native.geometry" in checks:
        overlay_priv = _apply_disposable_edit(
            tree, overlay_rs,
            lambda s: s + "\n// private overlay implementation note\n",
        )
        fixtures.append(AcceptanceFixture(
            id="overlay-placement-private",
            description="Private overlay placement edit in ravia_geometry runs geometry tests in quick without wgpu, and geometry+default engine parity in affected without unrelated suites",
            paths=(overlay_rs,),
            edits={overlay_rs: overlay_priv},
            required_affected_checks=frozenset({"fmt.rust", "test.native.geometry", "rust.coverage.default"}),
            forbidden_affected_checks=frozenset({
                "test.maps", "test.maplibre", "test.compiler", "test.language-server",
                "test.three", "test.web", "test.runtime", "test.controls", "rust.coverage.three",
            }),
            required_integration_extras=frozenset({"rust.coverage.three", "rust.software-optout", "native.modes"}),
            required_quick_checks=frozenset({"fmt.rust", "test.native.geometry"}),
            forbidden_quick_checks=frozenset({
                "rust.coverage.default", "rust.coverage.three",
                "test.ravia", "test.maps", "test.maplibre", "test.three", "test.web", "test.runtime", "test.controls",
            }),
        ))
        overlay_pub = _apply_disposable_edit(
            tree, overlay_rs,
            lambda s: s.replace("pub const PLACEMENT_BOTTOM_START: u8 = 1;", "pub const PLACEMENT_BOTTOM_START: u8 = 99;"),
        )
        fixtures.append(AcceptanceFixture(
            id="overlay-placement-public-const",
            description="Changing public placement constant in ravia_geometry widens to native engine and consumer suites",
            paths=(overlay_rs,),
            edits={overlay_rs: overlay_pub},
            required_affected_checks=frozenset({"fmt.rust", "test.native.geometry", "rust.coverage.default", "rust.coverage.three", "test.ravia"}),
            required_quick_checks=frozenset({"fmt.rust", "test.native.geometry"}),
            require_public_surface_widening=True,
        ))

    hidpi_cs = "src/Ravia/Layout/HiDpiSnap.cs"
    if hidpi_cs in tree.files and "test.runtime" in checks:
        hidpi_priv = _apply_disposable_edit(
            tree, hidpi_cs,
            lambda s: s + "\n// private layout comment\n",
        )
        fixtures.append(AcceptanceFixture(
            id="runtime-hidpi-private",
            description="Private HiDpiSnap edit selects Ravia.Runtime.Tests without native geometry or GPU suites",
            paths=(hidpi_cs,),
            edits={hidpi_cs: hidpi_priv},
            required_affected_checks=frozenset({"fmt.managed", "test.runtime"}),
            forbidden_affected_checks=frozenset({
                "test.native.geometry", "test.maps", "test.maplibre", "test.three",
                "test.compiler", "test.language-server", "test.web", "test.macos",
                "rust.coverage.default", "rust.coverage.three",
            }),
            required_quick_checks=frozenset({"fmt.managed", "test.runtime"}),
            forbidden_quick_checks=frozenset({
                "test.native.geometry", "test.ravia", "test.maps", "test.maplibre", "test.three", "test.web",
            }),
            required_quick_filters={"test.runtime": frozenset({
                "FullyQualifiedName~HiDpiSnapAndStyleTests",
            })},
        ))

    return fixtures


def evaluate_fixture(fixture, plan, quick_choice=None, executed_evidence=None):
    """Evaluate one AcceptanceFixture against planner, quick choice, and optional execution evidence."""
    problems = []
    prefix = f"[{fixture.id}]"

    if plan["mode"] == "full" and fixture.expected_mode != "full":
        problems.append(
            f"{prefix} Explicit full fallback cannot pass an independence fixture "
            f"(escalations: {[e['reason'] for e in plan['escalations']]})"
        )
        return problems
    if plan["mode"] != fixture.expected_mode:
        problems.append(f"{prefix} Expected mode {fixture.expected_mode!r}, got {plan['mode']!r}")

    affected_checks = {c["check"] for c in plan["checks"]}
    affected_nodes = {a["node"] for a in plan["affected"]}
    extras = {c["check"] for c in plan["integration_extras"]}

    missing_checks = sorted(fixture.required_affected_checks - affected_checks)
    if missing_checks:
        problems.append(f"{prefix} Missing required affected check(s): {missing_checks}")
    extra_checks = sorted(fixture.forbidden_affected_checks & affected_checks)
    if extra_checks:
        problems.append(f"{prefix} Unjustified extra affected suite(s): {extra_checks}")

    missing_nodes = sorted(fixture.required_affected_nodes - affected_nodes)
    if missing_nodes:
        problems.append(f"{prefix} Missed affected consumer node(s): {missing_nodes}")
    extra_nodes = sorted(fixture.forbidden_affected_nodes & affected_nodes)
    if extra_nodes:
        problems.append(f"{prefix} Unchanged prerequisite leaked into affected nodes: {extra_nodes}")

    missing_extras = sorted(fixture.required_integration_extras - extras)
    if missing_extras:
        problems.append(f"{prefix} Missing deferred integration extra(s): {missing_extras}")

    if fixture.require_public_surface_widening:
        classifications = plan.get("edit_classifications", {})
        if not any(classifications.get(p, {}).get("scope") == "public_surface" for p in fixture.paths):
            problems.append(
                f"{prefix} Expected public_surface classification for {list(fixture.paths)}, "
                f"got { {p: classifications.get(p, {}).get('scope') for p in fixture.paths} }"
            )

    if quick_choice is not None:
        quick_by_check = {item["check"]: item for item in quick_choice.chosen.values()}
        quick_ids = set(quick_by_check)
        missing_q = sorted(fixture.required_quick_checks - quick_ids)
        if missing_q:
            problems.append(f"{prefix} Missing required quick check(s): {missing_q}")
        extra_q = sorted(fixture.forbidden_quick_checks & quick_ids)
        if extra_q:
            problems.append(f"{prefix} Unjustified extra quick suite(s): {extra_q}")

        for ck, req_terms in sorted(fixture.required_quick_filters.items()):
            item = quick_by_check.get(ck)
            if item is None:
                continue
            flt = item.get("filter")
            cmd = item.get("command", [])
            has_cli_filter = any(tok == "--filter" or tok.startswith("FILTER=") for tok in cmd)
            if not flt or not has_cli_filter:
                problems.append(
                    f"{prefix} Filter for {ck} silently widened to entire assembly "
                    f"(filter={flt!r}, command={cmd})"
                )
                continue
            terms = set(flt.split("|"))
            missing_terms = sorted(req_terms - terms)
            if missing_terms:
                problems.append(f"{prefix} Quick filter for {ck} missing required term(s): {missing_terms}")

        for ck, forb_terms in sorted(fixture.forbidden_quick_filters.items()):
            item = quick_by_check.get(ck)
            if item is None or not item.get("filter"):
                continue
            terms = set(item["filter"].split("|"))
            hit_forb = sorted(forb_terms & terms)
            if hit_forb:
                problems.append(f"{prefix} Quick filter for {ck} included forbidden term(s): {hit_forb}")

        for ck in sorted(fixture.require_unfiltered_quick):
            item = quick_by_check.get(ck)
            if item is not None and item.get("filter"):
                problems.append(
                    f"{prefix} Expected {ck} to widen unfiltered in quick, but remained filtered: {item['filter']}"
                )

    if executed_evidence:
        for ck, evidence in sorted(executed_evidence.items()):
            item = ({i["check"]: i for i in quick_choice.chosen.values()}.get(ck)
                    if quick_choice is not None else None)
            expected_filter = item.get("filter") if item else None
            if expected_filter:
                for p in results.check_executed_filter_bounds(
                    evidence,
                    expected_filter=expected_filter,
                    required_cases=fixture.required_quick_filters.get(ck, ()),
                    forbidden_cases=fixture.forbidden_quick_filters.get(ck, ()),
                ):
                    problems.append(f"{prefix} {ck}: {p}")

    return problems


def check_independence_fixtures(root, manifest, tree, g, fixtures=None):
    """Run all frozen independence acceptance fixtures against the planner and quick selector."""
    fixtures = default_acceptance_fixtures(manifest, tree) if fixtures is None else fixtures
    problems = []
    results_summary = []
    base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="boundaries-check", source="fixture")
    for fixture in fixtures:
        snap = changes.Snapshot(base, fingerprint="f" * 64)
        for path in fixture.paths:
            snap.add(path, "unstaged: modified")
        plan = planner.compose(snap, g, g, manifest, file_diffs=fixture.edits)
        picked = choice.quick(plan, manifest, Path(root)) if plan["mode"] == "affected" else None
        fixture_problems = evaluate_fixture(fixture, plan, picked)
        problems.extend(fixture_problems)
        results_summary.append({
            "id": fixture.id, "ok": not fixture_problems, "mode": plan["mode"],
            "checks": sorted({c["check"] for c in plan["checks"]}),
            "quick": sorted({i["check"] for i in picked.chosen.values()}) if picked else [],
            "problems": fixture_problems,
        })
    return problems, results_summary


def check_all(root=ROOT):
    """Run all three permanent boundary checks and return a structured report."""
    root = Path(root).resolve()
    manifest = planner.load_manifest(root)
    tree = graph.work_tree(root)
    g = graph.build(tree, manifest)
    ownership_problems = check_manifest_and_ownership(manifest, tree, g)
    dep_problems, legacy_debt = check_forbidden_dependencies(root, manifest, tree, g)
    fixture_problems, fixture_results = check_independence_fixtures(root, manifest, tree, g)
    all_problems = [*ownership_problems, *dep_problems, *fixture_problems]
    return {
        "ok": not all_problems,
        "problem_count": len(all_problems),
        "ownership_problems": ownership_problems,
        "dependency_problems": dep_problems,
        "fixture_problems": fixture_problems,
        "legacy_debt_count": len(legacy_debt),
        "fixtures_checked": len(fixture_results),
        "fixtures": fixture_results,
    }


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--check", action="store_true", help="run all boundary checks and exit non-zero on failure")
    parser.add_argument("--root", type=Path, default=ROOT)
    parser.add_argument("--json", action="store_true", help="emit structured JSON output")
    args = parser.parse_args(argv)
    try:
        report = check_all(args.root)
    except (planner.ManifestError, changes.GitError, OSError, ValueError) as exc:
        print(f"boundaries: ERROR: {exc}", file=sys.stderr)
        return 2
    if args.json:
        print(json.dumps(report, indent=2))
    else:
        status = "PASS" if report["ok"] else "FAIL"
        print(
            f"boundaries: {status} "
            f"(ownership={len(report['ownership_problems'])}, "
            f"dependencies={len(report['dependency_problems'])}, "
            f"fixtures={len(report['fixture_problems'])}/{report['fixtures_checked']}, "
            f"tracked_legacy_debt={report['legacy_debt_count']})"
        )
        for problem in (*report["ownership_problems"], *report["dependency_problems"], *report["fixture_problems"]):
            print(f"  - {problem}")
    return 0 if report["ok"] else 1


if __name__ == "__main__":
    sys.exit(main())
