#!/usr/bin/env python3
"""Permanent DX2 boundary and independence-selection checker (Step 1.4 / B1 & B8).

Fast, read-only CLI (`python3 tools/validation/boundaries.py --check`) suitable as a `ci:`
prerequisite. Never recurses into another gate and runs no compilers or external build tools.

Checks:
  1. Manifest & Graph Ownership: 0 unresolved edges, exact single ownership of every tracked and
     untracked non-ignored repo file, valid DX2 metadata schema.
  2. Forbidden Dependency Enforcement (B1): transitive `.csproj`, imported `.targets`/`.props`,
     and `Cargo.toml` closures against `allowed_dependencies`, bindgen isolation, the exact legacy
     edges in `legacy_edges.json` (rejecting new, replaced and stale ones), the budget of every test
     suite, and the crates from outside the repository that the low-level crates may name.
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
import legacy_edges
import planner
import results
import suite_budgets
import trigger_guards

ROOT = Path(__file__).resolve().parents[2]
CARGO_META_EDGES = frozenset({"cargo workspace", "cargo patch"})
BINDGEN_MODULES = frozenset({"rust-bindings", "samples-m6b-crate"})
ALLOWED_BINDGEN_OWNERS = frozenset({"rust-bindings", "samples-m6b", "tests-rust"})
# These call the Ravia.Rust library. They may not run its bindgen targets or build the M6b crate.
ALLOWED_RUST_API_CONSUMERS = ALLOWED_BINDGEN_OWNERS | frozenset({"learn-snippets", "tests-integration", "tests-tools"})
# These use the managed part of Ravia.Host, and with it the managed wrapper Ravia.Gpu, but nothing else that is native.
HOST_AWARE_MANAGED_SUITES = frozenset({"tests-portable", "tests-camera", "tests-webview"})
TOOLING_ONLY_MODULES = frozenset({"toolchain", "mobile-tools"})
CORE_FORBIDDEN_TARGETS = frozenset({
    "gpu", "host", "host-desktop", "host-android", "host-android-core", "video-android", "audio-android", "camera-android", "billing-android", "webview-android", "push-android", "host-ios", "native-paint", "native-images", "native-text", "native-gpu", "native-software", "native-engine", "native-three",
    "controls", "navigation", "richtext", "maps", "maplibre", "video", "three", "audio", "camera", "billing", "webview", "push", "device-features", "testing", "rust-bindings",
    "samples-desktop", "samples-m2c", "samples-m10", "samples-m6b", "samples-m6b-crate",
    "samples-web", "tests-ravia", "tests-a2ui", "tests-audio", "tests-billing", "tests-camera", "tests-push", "tests-rendering", "tests-controls-rendering", "tests-navigation", "tests-richtext", "tests-tools", "tests-video", "tests-webview", "tests-engine", "tests-portable", "tests-maps", "tests-maplibre", "native-layout",
})
MANAGED_ONLY_FORBIDDEN = frozenset({
    "gpu", "host-desktop", "host-android", "host-android-core", "video-android", "audio-android", "camera-android", "billing-android", "webview-android", "push-android", "host-ios", "native-paint", "native-images", "native-text", "native-gpu", "native-software", "native-engine", "native-three",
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
    "native-paint": {"dependencies": {"tiny-skia"}},
    "native-software": {"dependencies": {"bytemuck", "tiny-skia"}},
    "native-gpu": {
        "dependencies": {"bytemuck", "etagere", "pollster", "raw-window-handle", "tiny-skia", "wgpu", "wgpu-hal"},
        'target.cfg(target_vendor = "apple").dependencies': {"core-foundation-sys", "foreign-types", "metal"},
        'target.cfg(target_os = "android").dependencies': {"ash"},
    },
}
# Stage 3.2 crate-level isolation rules (enforced whenever each crate exists in the tree).
FORBIDDEN_INTERNAL_CRATE_DEPS = {
    "ravia_paint": frozenset({"ravia_text", "ravia_images", "ravia_gpu", "ravia_software",
                              "ravia_native", "ravia_three", "ravia_layout"}),
    "ravia_software": frozenset({"ravia_gpu", "ravia_three", "ravia_native"}),
    "ravia_gpu": frozenset({"ravia_native", "ravia_software"}),
}
FORBIDDEN_EXTERNAL_CRATE_DEPS = {
    "ravia_paint": frozenset({"wgpu", "wgpu-hal"}),
    "ravia_software": frozenset({"wgpu", "wgpu-hal"}),
}
# Stage 3.4 managed Web map boundary: core Web runtime/WebGPU never depends on MapLibre/Maps adapters.
WEB_CORE_PROJECTS = ("src/Ravia.Web/Ravia.Web.csproj", "src/Ravia.WebGpu/Ravia.WebGpu.csproj")
WEB_FORBIDDEN_MAP_PROJECTS = frozenset({
    "src/Ravia.MapLibre.Web/Ravia.MapLibre.Web.csproj",
    "src/Ravia.MapLibre/Ravia.MapLibre.csproj",
    "src/Ravia.Maps/Ravia.Maps.csproj",
})
# Stage 3.2 portable platform-abstraction rules: no OS SDK imports or #[link(...)] in portable platform/mod.rs.
APPLE_SDK_CRATES = frozenset({
    "metal", "objc", "objc2", "core_foundation", "core_foundation_sys",
    "core_graphics", "core_text", "core_video", "io_surface", "foreign_types",
})
ANDROID_SDK_CRATES = frozenset({"ash", "ndk", "jni"})
WINDOWS_SDK_CRATES = frozenset({"windows_sys", "winapi"})
LINUX_SDK_CRATES = frozenset({"wayland_sys", "x11"})
PORTABLE_SDK_CRATES = APPLE_SDK_CRATES | ANDROID_SDK_CRATES | WINDOWS_SDK_CRATES | LINUX_SDK_CRATES
SIBLING_OS_FORBIDDEN = {
    "apple": ANDROID_SDK_CRATES | WINDOWS_SDK_CRATES | LINUX_SDK_CRATES,
    "android": APPLE_SDK_CRATES | WINDOWS_SDK_CRATES | LINUX_SDK_CRATES,
    "linux": APPLE_SDK_CRATES | WINDOWS_SDK_CRATES | frozenset({"ndk", "jni"}),
    "windows": APPLE_SDK_CRATES | ANDROID_SDK_CRATES | LINUX_SDK_CRATES,
}
_RUST_LINK_ATTR = re.compile(r"#\[\s*link\s*\(")
_MAKE_VAR = re.compile(r"^([A-Z0-9_]+)\s*:=\s*(.+)$", re.M)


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
        for route in mod.get("file_routes", ()):
            for glob in route["inputs"]:
                if not any(graph.matches(glob, path) for path in tree.files):
                    problems.append(f"Module {mid}.file_routes[{route['id']}] glob {glob!r} matches no file in repository")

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

    problems.extend(check_package_feature_inventory(manifest, tree, g))
    problems.extend(trigger_guards.check_conditional_imports(manifest, tree, g))

    return problems


def _extract_p_flags(tokens):
    pkgs = []
    i = 0
    while i < len(tokens):
        if tokens[i] in ("-p", "--package") and i + 1 < len(tokens):
            pkgs.append(tokens[i + 1])
            i += 2
            continue
        if tokens[i].startswith("--package="):
            pkgs.append(tokens[i].split("=", 1)[1])
        i += 1
    return pkgs


def check_package_feature_inventory(manifest, tree, g):
    """Verify `package_feature_inventory` stays synchronized with native Cargo.toml and Makefile."""
    inv = manifest.get("package_feature_inventory", {})
    if not inv or "native/Cargo.toml" not in tree.files:
        return []
    problems = []
    wanted = ["native/Cargo.toml"]
    if "Makefile" in tree.files:
        wanted.append("Makefile")
    crate_paths = sorted(p for p in tree.files if p.startswith("native/") and p.endswith("/Cargo.toml") and p.count("/") == 2)
    wanted.extend(crate_paths)
    raw_files = tree.read(wanted)
    try:
        ws_data = tomllib.loads(raw_files["native/Cargo.toml"].decode())
    except (tomllib.TOMLDecodeError, UnicodeDecodeError) as exc:
        return [f"package_feature_inventory: invalid native/Cargo.toml: {exc}"]
    ws_members = sorted(ws_data.get("workspace", {}).get("members", ()))
    crate_tomls = {}
    for cp in crate_paths:
        try:
            crate_tomls[Path(cp).parent.name] = tomllib.loads(raw_files[cp].decode())
        except (tomllib.TOMLDecodeError, UnicodeDecodeError) as exc:
            problems.append(f"package_feature_inventory: invalid {cp}: {exc}")

    if "default" in inv:
        def_pkgs = sorted(inv["default"]["enabled_packages"])
        if def_pkgs != ws_members:
            problems.append(
                f"package_feature_inventory.default enabled_packages {def_pkgs} != "
                f"native/Cargo.toml workspace members {ws_members}"
            )

    native_toml = crate_tomls.get("ravia_native", {})
    if "no-software" in inv:
        nosw_pkgs = set(inv["no-software"]["enabled_packages"])
        for forbidden in ("ravia_software", "ravia_three"):
            if forbidden in nosw_pkgs:
                problems.append(f"package_feature_inventory.no-software must exclude {forbidden}")
    if "ravia_software" in crate_tomls:
        dep_tables = [native_toml.get("dependencies", {})]
        for cfg_table in native_toml.get("target", {}).values():
            if isinstance(cfg_table, dict) and isinstance(cfg_table.get("dependencies"), dict):
                dep_tables.append(cfg_table["dependencies"])
        for dep_table in dep_tables:
            for dep_key, sw_dep in dep_table.items():
                if isinstance(sw_dep, dict) and (
                    dep_key == "ravia_software" or sw_dep.get("package") == "ravia_software"
                ) and not sw_dep.get("optional"):
                    problems.append(
                        f"native/ravia_native/Cargo.toml must declare {dep_key} (ravia_software) as optional = true"
                    )
    if "ravia_gpu" in crate_tomls:
        native_three = set(native_toml.get("features", {}).get("three", ()))
        if not ({"ravia_gpu/three", "ravia_gpu?/three"} & native_three):
            problems.append("native/ravia_native/Cargo.toml [features].three must forward ravia_gpu/three")
        gpu_toml = crate_tomls["ravia_gpu"]
        gpu_three = set(gpu_toml.get("features", {}).get("three", ()))
        gpu_three_dep = gpu_toml.get("dependencies", {}).get("ravia_three")
        if not gpu_three or not ({"dep:ravia_three", "ravia_three"} & gpu_three):
            problems.append("native/ravia_gpu/Cargo.toml [features].three must enable optional ravia_three")
        if not (isinstance(gpu_three_dep, dict) and gpu_three_dep.get("optional")):
            problems.append("native/ravia_gpu/Cargo.toml must declare ravia_three as optional = true")

    checks = manifest["checks"]
    for variant, check_ids in (("default", ("rust.lint.default", "rust.coverage.default")),
                               ("no-software", ("rust.lint.no-software",))):
        if variant not in inv:
            continue
        expected_proj = sorted(f"native/{pkg}/Cargo.toml" for pkg in inv[variant]["enabled_packages"])
        for cid in check_ids:
            if cid in checks:
                check_proj = sorted(checks[cid]["projects"])
                if check_proj != expected_proj:
                    problems.append(
                        f"Check {cid} projects {check_proj} != package_feature_inventory.{variant} {expected_proj}"
                    )
    for variant, check_ids in (("no-software", ("rust.lint.no-software",)),
                               ("three", ("rust.lint.three", "rust.coverage.three"))):
        if variant not in inv:
            continue
        expected_pkgs = sorted(inv[variant]["enabled_packages"])
        for cid in check_ids:
            if cid in checks:
                cmd_pkgs = sorted(_extract_p_flags(checks[cid]["command"]))
                if cmd_pkgs != expected_pkgs:
                    problems.append(
                        f"Check {cid} -p packages {cmd_pkgs} != package_feature_inventory.{variant} {expected_pkgs}"
                    )

    if "Makefile" in raw_files:
        mk_text = raw_files["Makefile"].decode("utf-8-sig", errors="replace")
        mk_vars = {m.group(1): m.group(2).strip() for m in _MAKE_VAR.finditer(mk_text)}
        if "RUST_NOSW_ARGS" in mk_vars and "no-software" in inv:
            tokens = mk_vars["RUST_NOSW_ARGS"].split()
            mk_nosw = sorted(_extract_p_flags(tokens))
            inv_nosw = sorted(inv["no-software"]["enabled_packages"])
            if mk_nosw != inv_nosw:
                problems.append(f"Makefile RUST_NOSW_ARGS packages {mk_nosw} != package_feature_inventory.no-software {inv_nosw}")
            if "--no-default-features" not in tokens:
                problems.append("Makefile RUST_NOSW_ARGS must include --no-default-features")
            if "ravia_software" in mk_nosw:
                problems.append("Makefile RUST_NOSW_ARGS must exclude ravia_software")
        if "RUST_THREE_ARGS" in mk_vars and "three" in inv:
            tokens = mk_vars["RUST_THREE_ARGS"].split()
            mk_three = sorted(_extract_p_flags(tokens))
            inv_three = sorted(inv["three"]["enabled_packages"])
            if mk_three != inv_three:
                problems.append(f"Makefile RUST_THREE_ARGS packages {mk_three} != package_feature_inventory.three {inv_three}")
            three_feats = set()
            for idx, tok in enumerate(tokens):
                if tok in ("-F", "--features") and idx + 1 < len(tokens):
                    three_feats.update(f for f in tokens[idx + 1].split(",") if f)
                elif tok.startswith("--features="):
                    three_feats.update(f for f in tok.split("=", 1)[1].split(",") if f)
            if "ravia_native/three" not in three_feats:
                problems.append("Makefile RUST_THREE_ARGS must enable ravia_native/three")
            if "ravia_gpu" in mk_three and "ravia_gpu/three" not in three_feats:
                problems.append("Makefile RUST_THREE_ARGS must enable ravia_gpu/three")
        if "NATIVE_LAYER_CRATES" in mk_vars:
            mk_layer = sorted(mk_vars["NATIVE_LAYER_CRATES"].split())
            if "ravia_native" in mk_layer:
                problems.append("Makefile NATIVE_LAYER_CRATES must not include ravia_native")
            unknown_layer = sorted(set(mk_layer) - set(ws_members))
            if unknown_layer:
                problems.append(f"Makefile NATIVE_LAYER_CRATES lists unknown workspace crate(s): {unknown_layer}")
            case_crates = sorted(set(re.findall(r"test-native-layer/([a-z0-9_]+)", mk_text)))
            if case_crates and case_crates != mk_layer:
                problems.append(
                    f"Makefile test-native-layer case allowlist {case_crates} != NATIVE_LAYER_CRATES {mk_layer}"
                )
            manifest_layer = set()
            for cid, item in checks.items():
                cmd = results._unwrap_command(item["command"])
                if cmd[:2] == ["make", "test-native-layer"]:
                    crate, feats, _ = results.extract_cargo_expectation(cmd, item)
                    if crate:
                        manifest_layer.add(crate)
                        if crate not in mk_layer:
                            problems.append(f"Check {cid} references CRATE={crate} absent from Makefile NATIVE_LAYER_CRATES")
                        if crate in crate_tomls:
                            declared_feats = set(crate_tomls[crate].get("features", ()))
                            for feat in feats:
                                if feat not in ("default", "no-default-features") and feat not in declared_feats:
                                    problems.append(
                                        f"Check {cid} requests undeclared feature {feat!r} for {crate}"
                                    )
            missing_checks = sorted(set(mk_layer) - manifest_layer)
            if missing_checks:
                problems.append(f"Makefile NATIVE_LAYER_CRATES missing test.native.* check(s) for: {missing_checks}")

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


def reached_modules(manifest, g):
    """{module: modules that its projects depend on, directly or through others}."""
    adj, node_to_mod = _build_dependency_adjacency(manifest, g)
    return {mod["id"]: set(_reachable_module_paths(mod["projects"], adj, node_to_mod)[1])
            for mod in manifest["modules"] if mod["projects"]}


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


def _strip_rust_comments_and_strings(text):
    """Strip Rust comments, string/raw-string literals, and char literals for import inspection."""
    out, n, i = [], len(text), 0
    while i < n:
        ch = text[i]
        if ch == "/" and i + 1 < n and text[i + 1] == "/":
            end = text.find("\n", i + 2)
            i = n if end == -1 else end
            continue
        if ch == "/" and i + 1 < n and text[i + 1] == "*":
            depth, i = 1, i + 2
            while i < n and depth > 0:
                if text[i:i + 2] == "/*":
                    depth += 1
                    i += 2
                elif text[i:i + 2] == "*/":
                    depth -= 1
                    i += 2
                else:
                    i += 1
            out.append(" ")
            continue
        # Raw strings: r"...", r#"..."#, br#"..."#, cr#"..."# (not preceded by identifier char).
        prev_id = i > 0 and (text[i - 1].isalnum() or text[i - 1] == "_")
        if not prev_id and (ch == "r" or (ch in ("b", "c") and i + 1 < n and text[i + 1] == "r")):
            rpos = i + 1 if ch == "r" else i + 2
            hashes = 0
            while rpos + hashes < n and text[rpos + hashes] == "#":
                hashes += 1
            if rpos + hashes < n and text[rpos + hashes] == '"':
                closer = '"' + "#" * hashes
                end = text.find(closer, rpos + hashes + 1)
                i = n if end == -1 else end + len(closer)
                out.append('""')
                continue
        # Char / byte literals ('"', '\'', '\x22', '\u{22}') without consuming lifetimes ('a, 'static).
        if ch == "'":
            if i + 2 < n and text[i + 1] == "\\":
                end = text.find("'", i + 3)
                if end != -1 and "\n" not in text[i:end] and end - i <= 12:
                    i = end + 1
                    out.append("' '")
                    continue
            elif i + 2 < n and text[i + 2] == "'" and text[i + 1] != "\n":
                i += 3
                out.append("' '")
                continue
        if ch == '"':
            i += 1
            while i < n:
                if text[i] == "\\":
                    i += 2
                    continue
                if text[i] == '"':
                    i += 1
                    break
                i += 1
            out.append('""')
            continue
        out.append(ch)
        i += 1
    return "".join(out)


def _find_os_sdk_imports(code, forbidden_crates, forbid_windows_crate=True):
    """Return sorted list of forbidden OS SDK crate tokens referenced in comment-stripped Rust `code`."""
    hits = set()
    if forbidden_crates:
        names = "|".join(sorted(re.escape(c) for c in forbidden_crates))
        for rx in (
            rf"\bextern\s+crate\s+({names})\b",
            rf"\buse\s+(?:::)?({names})\b",
            rf"(?<![\w:])(?:::)?({names})::",
        ):
            for match in re.finditer(rx, code):
                hits.add(match.group(1))
    if forbid_windows_crate:
        for rx in (
            r"\bextern\s+crate\s+(windows)\b",
            r"\buse\s+(?:::)?(windows)::(?!surface\b)",
            r"(?<![\w:])(?:::)?(windows)::(?!surface\b)",
        ):
            if re.search(rx, code):
                hits.add("windows")
    return sorted(hits)


def check_portable_platform_abstractions(tree):
    """Reject OS SDK imports / #[link] in portable platform/mod.rs and cross-OS imports in OS leaves."""
    problems = []
    targets = sorted(
        p for p in tree.files
        if p.startswith("native/ravia_") and p.endswith(".rs") and "/src/platform/" in p
    )
    if not targets:
        return problems
    for path, raw in tree.read(targets).items():
        code = _strip_rust_comments_and_strings(raw.decode("utf-8-sig", errors="replace"))
        rel_after = path.split("/src/platform/", 1)[1]
        if "/" not in rel_after:
            hits = _find_os_sdk_imports(code, PORTABLE_SDK_CRATES, forbid_windows_crate=True)
            for hit in hits:
                problems.append(f"Forbidden OS SDK import in portable {path}: {hit}")
            if _RUST_LINK_ATTR.search(code):
                problems.append(f"Forbidden #[link(...)] directive in portable {path}")
        else:
            os_dir = rel_after.split("/", 1)[0]
            if os_dir in SIBLING_OS_FORBIDDEN:
                forbid_win = os_dir != "windows"
                hits = _find_os_sdk_imports(code, SIBLING_OS_FORBIDDEN[os_dir], forbid_windows_crate=forbid_win)
                for hit in hits:
                    problems.append(f"Forbidden cross-OS SDK import in {path} ({os_dir}): {hit}")
                siblings = "|".join(sorted(set(SIBLING_OS_FORBIDDEN) - {os_dir}))
                cross = re.findall(rf"(?:crate::platform|super::super)::({siblings})\b", code)
                for sib in sorted(set(cross)):
                    problems.append(f"Forbidden sibling OS module import in {path} ({os_dir}): {sib}")
    return problems


def _non_optional_local_deps(crate_path, tomldata, ws_deps):
    """Return local Cargo.toml paths reachable via non-optional [dependencies] / [target.*.dependencies]."""
    out = []
    tables = [tomldata, *(t for t in tomldata.get("target", {}).values() if isinstance(t, dict))]
    base_dir = Path(crate_path).parent
    for table in tables:
        for name, spec in table.get("dependencies", {}).items():
            if not isinstance(spec, dict) or spec.get("optional"):
                continue
            rel = spec.get("path")
            ref_dir = base_dir
            if rel is None and spec.get("workspace") and name in ws_deps:
                rel, ref_dir = ws_deps[name]
            if rel:
                target = Path(ref_dir, rel, "Cargo.toml").as_posix()
                parts = []
                for part in target.split("/"):
                    if part == "..":
                        if parts:
                            parts.pop()
                    elif part and part != ".":
                        parts.append(part)
                out.append("/".join(parts))
    return out


def check_native_crate_boundaries(tree, g, adj):
    """Enforce Stage 3.2 crate rules (ravia_paint, ravia_software, ravia_gpu, no-software exclusion)."""
    problems = []
    crate_paths = {
        Path(p).parent.name: p
        for p in tree.files
        if p.startswith("native/") and p.endswith("/Cargo.toml") and p.count("/") == 2
    }
    if not crate_paths:
        return problems
    to_read = sorted(set(crate_paths.values()) | ({"native/Cargo.toml"} & set(tree.files)))
    loaded = {}
    for p, raw in tree.read(to_read).items():
        try:
            loaded[p] = tomllib.loads(raw.decode())
        except (tomllib.TOMLDecodeError, UnicodeDecodeError):
            loaded[p] = {}
    workspace = loaded.get("native/Cargo.toml", {}).get("workspace", {})

    for crate_name, forbidden_internal in FORBIDDEN_INTERNAL_CRATE_DEPS.items():
        manifest_path = crate_paths.get(crate_name)
        if not manifest_path:
            continue
        starts = [n for n in sorted(g.nodes) if n == manifest_path or n.startswith(manifest_path + "#")]
        visited, _ = _reachable_module_paths(starts, adj, {})
        for node, steps in sorted(visited.items()):
            base_node = node.split("#", 1)[0]
            if base_node != manifest_path and base_node.endswith("/Cargo.toml"):
                dst_crate = Path(base_node).parent.name
                if dst_crate in forbidden_internal:
                    problems.append(
                        f"Forbidden Cargo dependency for {crate_name} on {dst_crate}: {_format_dep_path(steps)}"
                    )
        forbidden_ext = FORBIDDEN_EXTERNAL_CRATE_DEPS.get(crate_name, ())
        if forbidden_ext:
            checked_manifests = sorted({
                node.split("#", 1)[0]
                for node in visited
                if node.split("#", 1)[0].endswith("/Cargo.toml")
            } | {manifest_path})
            for dep_manifest in checked_manifests:
                for kind, ext_crate in _external_crates(loaded.get(dep_manifest, {}), workspace):
                    if ext_crate in forbidden_ext:
                        problems.append(
                            f"Forbidden external crate for {crate_name}: {dep_manifest} [{kind}] -> {ext_crate}"
                        )

    # Reject duplicate local dependency aliases pointing to the same crate across [dependencies]/[target.*.dependencies].
    for crate_name, manifest_path in sorted(crate_paths.items()):
        data = loaded.get(manifest_path, {})
        tables = [data, *(t for t in data.get("target", {}).values() if isinstance(t, dict))]
        by_pkg = {}
        for table in tables:
            for dep_key, spec in table.get("dependencies", {}).items():
                if not isinstance(spec, dict) or "path" not in spec:
                    continue
                pkg_name = spec.get("package", dep_key)
                by_pkg.setdefault(pkg_name, set()).add(dep_key)
        for pkg_name, aliases in sorted(by_pkg.items()):
            if len(aliases) > 1:
                problems.append(
                    f"Duplicate local dependency names for {pkg_name} in {manifest_path}: {sorted(aliases)}"
                )

    if "ravia_native" in crate_paths and "ravia_software" in crate_paths:
        ws_deps = {}
        for name, spec in workspace.get("dependencies", {}).items():
            if isinstance(spec, dict) and "path" in spec:
                ws_deps[name] = (spec["path"], Path("native"))
        start = crate_paths["ravia_native"]
        sw_target = crate_paths["ravia_software"]
        queue = deque([(start, [start])])
        seen = {start}
        while queue:
            cur, trail = queue.popleft()
            for nxt in _non_optional_local_deps(cur, loaded.get(cur, {}), ws_deps):
                if nxt == sw_target:
                    problems.append(
                        "Forbidden no-software dependency: ravia_native --no-default-features reaches "
                        f"ravia_software via {' -> '.join([*trail, nxt])}"
                    )
                    continue
                if nxt not in seen and nxt in loaded:
                    seen.add(nxt)
                    queue.append((nxt, [*trail, nxt]))
    return problems


def check_web_map_boundaries(adj):
    """Forbid direct or transitive Ravia.Web / Ravia.WebGpu dependencies on MapLibre/Maps adapters."""
    problems = []
    for web_proj in WEB_CORE_PROJECTS:
        if web_proj not in adj:
            continue
        visited, _ = _reachable_module_paths([web_proj], adj, {})
        for node, steps in sorted(visited.items()):
            if node in WEB_FORBIDDEN_MAP_PROJECTS:
                problems.append(
                    f"Forbidden Web map boundary dependency ({web_proj} -> {node}): {_format_dep_path(steps)}"
                )
    return problems


def check_forbidden_dependencies(root, manifest, tree, g):
    """Enforce allowed_dependencies closures, bindgen isolation, core invariants, legacy edges and suite budgets."""
    problems = check_external_crates(manifest, tree)
    adj, node_to_mod = _build_dependency_adjacency(manifest, g)
    problems.extend(check_native_crate_boundaries(tree, g, adj))
    problems.extend(check_portable_platform_abstractions(tree))
    problems.extend(check_web_map_boundaries(adj))
    by_id = {m["id"]: m for m in manifest["modules"]}
    managed_only_suites = {
        proj
        for item in manifest["checks"].values()
        if item["suite"] and item.get("native_mode") == "ManagedOnly"
        for proj in item["projects"]
    }

    reached = {}
    for mod in manifest["modules"]:
        mid = mod["id"]
        if not mod["projects"]:
            continue
        visited, mod_paths = _reachable_module_paths(mod["projects"], adj, node_to_mod)
        reached[mid] = set(mod_paths)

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

        # 5. ManagedOnly isolated test suites cannot pull GPU/native. The host-aware ones may have the managed wrapper.
        if any(p in managed_only_suites for p in mod["projects"]):
            own = BINDGEN_MODULES if mid in ALLOWED_BINDGEN_OWNERS else frozenset()
            own |= {"gpu"} if mid in HOST_AWARE_MANAGED_SUITES else frozenset()
            for bad_mod in sorted((MANAGED_ONLY_FORBIDDEN - own) & set(mod_paths)):
                problems.append(
                    f"ManagedOnly suite {mid} transitively pulls forbidden native/GPU module {bad_mod}: "
                    f"{_format_dep_path(mod_paths[bad_mod])}"
                )

    # 6. Exact legacy edges and suite budgets. Both read files of the checkout, not only the graph.
    edges = []
    if root is not None:
        edges = inventory_audit.detect_forbidden_edges(root, g, inventory_audit.audit_hidden_builds_and_fixtures(root, g))
        problems.extend(legacy_edges.describe(edge) for edge in edges if edge["status"] != "existing")
        problems.extend(suite_budgets.check(root, manifest, g, reached, legacy_edges.load(root)))

    return problems, [edge for edge in edges if edge["status"] == "existing"]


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

# The runtime route runs all that Ravia.Tests had before DX3 W2, and Ravia.Controls.Tests. The other consumer classes in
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
    debt_groups, debt_edges = legacy_edges.debt(legacy_debt)
    all_problems = [*ownership_problems, *dep_problems, *fixture_problems, *consumer_problems]
    return {
        "ok": not all_problems,
        "problem_count": len(all_problems),
        "ownership_problems": ownership_problems,
        "dependency_problems": dep_problems,
        "fixture_problems": fixture_problems,
        "consumer_problems": consumer_problems,
        "legacy_debt_count": debt_groups,
        "legacy_exact_edges": debt_edges,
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
            f"tracked_legacy_debt={report['legacy_debt_count']}, "
            f"exact_legacy_edges={report['legacy_exact_edges']})"
        )
        for problem in (*report["ownership_problems"], *report["dependency_problems"],
                        *report["fixture_problems"], *report["consumer_problems"]):
            print(f"  - {problem}")
    return 0 if report["ok"] else 1


if __name__ == "__main__":
    sys.exit(main())
