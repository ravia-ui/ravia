#!/usr/bin/env python3
"""Permanent DX2 boundary and independence-selection checker (Step 1.4 / B1 & B8).

Fast, read-only CLI (`python3 tools/validation/boundaries.py --check`) suitable as a `ci:`
prerequisite. Never recurses into another gate and runs no compilers or external build tools.

Checks:
  1. Manifest & Graph Ownership: 0 unresolved edges, exact single ownership of every tracked and
     untracked non-ignored repo file, valid DX2 metadata schema.
  2. Forbidden Dependency Enforcement (B1): transitive `.csproj`, imported `.targets`/`.props`,
     and `Cargo.toml` closures against `allowed_dependencies`, bindgen isolation, and the tracked
     `FE-01`..`FE-07` legacy debt list (rejecting any new forbidden edge with its exact path), and the
     crates from outside the repository that the low-level crates may name.
  3. Independence Acceptance Fixtures (B8): frozen required/forbidden check and filter bounds for
     migrated routes, including paired same-file private vs public edits.
"""

import argparse
from collections import deque
import json
from pathlib import Path
import re
import sys
import tomllib

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from acceptance import AcceptanceFixture, default_acceptance_fixtures, evaluate_fixture  # noqa: F401 - re-exported
import changes
import choice
import graph
import inventory_audit
import planner

ROOT = Path(__file__).resolve().parents[2]
CARGO_META_EDGES = frozenset({"cargo workspace", "cargo patch"})
BINDGEN_MODULES = frozenset({"rust-bindings", "samples-m6b-crate"})
ALLOWED_BINDGEN_OWNERS = frozenset({"rust-bindings", "samples-m6b", "tests-rust"})
# These call the Ravia.Rust library. They may not run its bindgen targets or build the M6b crate.
ALLOWED_RUST_API_CONSUMERS = ALLOWED_BINDGEN_OWNERS | frozenset({"learn-snippets", "tests-ravia"})
TOOLING_ONLY_MODULES = frozenset({"toolchain", "mobile-tools"})
CORE_FORBIDDEN_TARGETS = frozenset({
    "gpu", "host", "host-desktop", "host-android", "host-android-core", "video-android", "host-ios", "native-images", "native-text", "native-engine", "native-three",
    "controls", "maps", "video", "three", "device-features", "testing", "rust-bindings",
    "samples-desktop", "samples-m2c", "samples-m10", "samples-m6b", "samples-m6b-crate",
    "samples-web", "tests-ravia", "tests-engine", "tests-portable", "tests-maps", "tests-maplibre", "native-layout",
})
MANAGED_ONLY_FORBIDDEN = frozenset({
    "gpu", "host-desktop", "host-android", "host-android-core", "video-android", "host-ios", "native-images", "native-text", "native-engine", "native-three",
    "testing", "rust-bindings", "samples-m6b-crate",
})
# Crates from outside the repository, per kind of dependency. Everything that is not listed is refused, because
# these crates must build in seconds and without the GPU, the layout engine or a build script.
EXTERNAL_CRATES = {
    "native-geometry": {},
    "native-frame": {"dependencies": {"bytemuck"}},
    "native-images": {
        "dependencies": {"gif", "image-webp", "jpeg-encoder", "png", "resvg", "zune-jpeg"},
        'target.cfg(target_vendor = "apple").dependencies': {"core-foundation-sys"},
    },
    "native-text": {
        "dependencies": {"cosmic-text", "etagere", "memmap2", "swash", "unicode-bidi"},
        'target.cfg(target_vendor = "apple").dependencies': {"core-foundation-sys"},
    },
    "native-layout": {"dependencies": {"taffy"}},
}
LEGACY_DEBT_IDS = frozenset({"FE-01", "FE-04", "FE-05", "FE-06", "FE-07"})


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


def _external_crates(data, workspace):
    """(kind of dependency, crate) for every crate from outside the repository that this manifest names."""
    tables = [("", data), *((f"target.{name}.", table) for name, table in data.get("target", {}).items())]
    for where, table in tables:
        for section, entries in table.items():
            section = section.replace("_", "-")  # Cargo accepts both spellings.
            if section not in ("dependencies", "dev-dependencies", "build-dependencies"):
                continue
            for name, spec in entries.items():
                if isinstance(spec, dict) and spec.get("workspace"):
                    spec = workspace.get("dependencies", {}).get(name, {})
                spec = spec if isinstance(spec, dict) else {}
                if "path" not in spec:  # The graph follows those.
                    yield where + section, spec.get("package", name)


def check_external_crates(manifest, tree):
    """The low-level crates name only the outside crates that their contract allows, and run no build script."""
    problems = []
    found = {path: tomllib.loads(raw.decode()) for path, raw in tree.read(sorted(
        path for path in tree.files if path == "native/Cargo.toml" or any(
            mod["id"] in EXTERNAL_CRATES and path in mod["projects"] for mod in manifest["modules"]))).items()}
    workspace = found.get("native/Cargo.toml", {}).get("workspace", {})
    for mod in manifest["modules"]:
        for path in mod["projects"] if mod["id"] in EXTERNAL_CRATES else ():
            data = found.get(path, {})
            for kind, crate in _external_crates(data, workspace):
                if crate not in EXTERNAL_CRATES[mod["id"]].get(kind, ()):
                    problems.append(f"Forbidden external crate for {mod['id']}: {path} [{kind}] -> {crate}")
            script = data.get("package", {}).get("build")
            if script or (script is None and str(Path(path).with_name("build.rs")) in tree.files):
                problems.append(f"Forbidden build script for {mod['id']}: {path}")
    return problems


def check_forbidden_dependencies(root, manifest, tree, g):
    """Enforce allowed_dependencies closures, bindgen isolation, core invariants, and FE-01..FE-07."""
    problems = check_external_crates(manifest, tree)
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
            own = BINDGEN_MODULES if mid in ALLOWED_BINDGEN_OWNERS else frozenset()
            for bad_mod in sorted((MANAGED_ONLY_FORBIDDEN - own) & set(mod_paths)):
                problems.append(
                    f"ManagedOnly suite {mid} transitively pulls forbidden native/GPU module {bad_mod}: "
                    f"{_format_dep_path(mod_paths[bad_mod])}"
                )

    # 6. Legacy debt audit (FE-01..FE-07): existing tracked edges are reported; any NEW edge fails.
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


# Check 4: Private Consumer Group Completeness (Condition 7 / Auditor Minor 3)

# The runtime route runs all of Ravia.Tests and Ravia.Controls.Tests, while consumer classes across
# Ravia.Three.Tests, Ravia.Web.Tests, Ravia.Integration.Tests, Ravia.Host.MacOS.Tests,
# Ravia.Sqlite.Tests, Ravia.Maps.Tests, and Ravia.MapLibre.Tests remain deferred to full CI.
PRIVATE_CONSUMER_LEFT_TO_INTEGRATION = {
    "src/Ravia/**": "Every suite uses the runtime, so private runtime affected runs do not replace full CI",
}
PRIVATE_CONSUMER_NAMES_ONLY = frozenset({"test.compiler", "test.language-server"})
PRIVATE_CONSUMER_OTHER_MEANING = frozenset({"test.three MixerTests"})  # An animation clip named "Switch".
_CS_TYPE = re.compile(r"\b(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?)\s+(\w+)")
_CS_WORD = re.compile(r"(?<![\w./])[A-Za-z_]\w*")


def _filter_term_matches_class(term, class_name):
    """True when one dotnet --filter term explicitly matches `class_name` (rejects empty/non-~ wildcards)."""
    if "~" in term:
        key, _, value = term.partition("~")
        if key != "FullyQualifiedName" or not value:
            return False
        token = value.split(".")[0]
        return bool(token) and token in class_name
    if "=" in term:
        key, _, value = term.partition("=")
        if key != "FullyQualifiedName" or not value:
            return False
        return value == class_name or value.endswith("." + class_name)
    return False


class PrivateConsumerIndex:
    """Scans C# source and test files once to verify private routes account for every consumer class."""

    def __init__(self, tree):
        self.tree = tree
        self.words, self.named, self.types, self.helpers, self.texts = {}, {}, {}, {}, {}
        files = sorted(
            path for path in tree.files if path.startswith(("src/", "tests/")) and path.endswith(".cs")
        )
        for path, raw in tree.read(files).items():
            full = raw.decode("utf-8-sig")
            if path.startswith("src/"):
                self.texts[path] = full
            text = re.sub(r"//.*", "", full)
            self.types[path] = set(_CS_TYPE.findall(text))
            if path.startswith("tests/"):
                self.words[path] = set(_CS_WORD.findall(text))
                self.named[path] = choice.test_classes(text) or []
                types = [*_CS_TYPE.finditer(text)]
                for one, end in zip(types, [*(other.start() for other in types[1:]), len(text)]):
                    if one[1] not in self.named[path] and "private" not in text[text.rfind("\n", 0, one.start()):one.start()]:
                        self.helpers.setdefault(one[1], []).append((path, set(_CS_WORD.findall(text[one.end():end]))))

    def users(self, path, suite, manifest):
        """Test classes of `suite` that name a type declared in `path` (directly or via one helper)."""
        home = manifest["checks"][suite]["projects"][0].rpartition("/")[0] + "/"
        files = [file for file in self.words if file.startswith((home, "tests/Shared/"))]
        tests = {name for file in files for name in self.named[file]}
        src_types = self.types.get(path, set())
        if not src_types:
            return set()
        helpers = {
            name for name, places in self.helpers.items()
            if len(places) == 1 and places[0][0] in files and places[0][1] & src_types
        }
        found = set()
        for file in files:
            if self.words[file] & src_types:
                helper = self.types[file] - tests
                found.update(self.named[file] or [
                    name for other in files if self.words[other] & helper for name in self.named[other]
                ])
            elif self.words[file] & helpers:
                found.update(self.named[file])
        return found

    def missed(self, path, manifest, g):
        """Set of '<suite> <TestClass>' consumers missed by a private edit of `path`."""
        text = self.texts[path]
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="boundaries-check", source="fixture")
        snap = changes.Snapshot(base, fingerprint="f" * 64)
        snap.add(path, "unstaged: modified")
        plan = planner.compose(snap, g, g, manifest, file_diffs={path: (text, text + "\n// Disposable edit.\n")})
        if plan["edit_classifications"].get(path, {}).get("scope") != "private":
            return set()
        ran = {item["check"]: item["filter"] for item in plan["checks"]}
        owner = g.owner(path)
        if owner is None:
            return set()
        reached = g.impact({owner: (path, planner.Edge("owns", ""))}, {})
        return {
            f"{suite} {name}"
            for suite, item in manifest["checks"].items()
            if item["suite"] and suite not in PRIVATE_CONSUMER_NAMES_ONLY and set(item["projects"]) & reached.keys()
            for name in self.users(path, suite, manifest)
            if suite not in ran or (ran[suite] and not any(
                _filter_term_matches_class(term, name) for term in ran[suite].split("|")
            ))
        } - PRIVATE_CONSUMER_OTHER_MEANING

    def private_cs_routes(self, manifest):
        """All C# files with a narrow private route in `manifest`."""
        for module in manifest["modules"]:
            for path in sorted(self.tree.files) if module["private_checks"] else ():
                if path.endswith(".cs") and path in self.texts \
                        and any(graph.matches(glob, path) for glob in module["private_inputs"]) \
                        and not any(graph.matches(glob, path) for glob in module["contract_inputs"]):
                    yield path


def check_private_consumers(manifest, tree, g, index=None):
    """Enforce that every private C# route accounts for all downstream consumer test classes (Condition 7)."""
    index = PrivateConsumerIndex(tree) if index is None else index
    problems = []
    checked = 0
    for path in index.private_cs_routes(manifest):
        if any(graph.matches(glob, path) for glob in PRIVATE_CONSUMER_LEFT_TO_INTEGRATION):
            continue
        checked += 1
        missed = sorted(index.missed(path, manifest, g))
        if missed:
            problems.append(
                f"Private route for {path} misses consumer test class(es): {', '.join(missed)}"
            )
    return problems, checked


def check_all(root=ROOT):
    """Run all four permanent boundary checks and return a structured report."""
    root = Path(root).resolve()
    manifest = planner.load_manifest(root)
    tree = graph.work_tree(root)
    g = graph.build(tree, manifest)
    ownership_problems = check_manifest_and_ownership(manifest, tree, g)
    dep_problems, legacy_debt = check_forbidden_dependencies(root, manifest, tree, g)
    fixture_problems, fixture_results = check_independence_fixtures(root, manifest, tree, g)
    consumer_problems, private_routes_checked = check_private_consumers(manifest, tree, g)
    all_problems = [*ownership_problems, *dep_problems, *fixture_problems, *consumer_problems]
    return {
        "ok": not all_problems,
        "problem_count": len(all_problems),
        "ownership_problems": ownership_problems,
        "dependency_problems": dep_problems,
        "fixture_problems": fixture_problems,
        "consumer_problems": consumer_problems,
        "legacy_debt_count": len(legacy_debt),
        "fixtures_checked": len(fixture_results),
        "private_routes_checked": private_routes_checked,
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
            f"consumers={len(report['consumer_problems'])}/{report['private_routes_checked']}, "
            f"tracked_legacy_debt={report['legacy_debt_count']})"
        )
        for problem in (*report["ownership_problems"], *report["dependency_problems"],
                        *report["fixture_problems"], *report["consumer_problems"]):
            print(f"  - {problem}")
    return 0 if report["ok"] else 1


if __name__ == "__main__":
    sys.exit(main())
