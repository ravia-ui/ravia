#!/usr/bin/env python3
"""Native crate, package-feature-inventory, and platform-abstraction boundary checks.

Extracted from `boundaries.py` ahead of DX3 W5 so each validation module stays well below the
1,000-line ceiling while `boundaries.py` preserves its existing re-exported API.
"""

from collections import deque
from pathlib import Path
import re
import sys
import tomllib

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import results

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
# W5.1 crate-level isolation rules: mutual renderer isolation and zero renderer->façade edges (incl. dev/build deps).
FORBIDDEN_INTERNAL_CRATE_DEPS = {
    "ravia_paint": frozenset({"ravia_text", "ravia_images", "ravia_gpu", "ravia_software",
                              "ravia_native", "ravia_three", "ravia_layout"}),
    "ravia_software": frozenset({"ravia_gpu", "ravia_three", "ravia_native"}),
    "ravia_gpu": frozenset({"ravia_native", "ravia_software", "ravia_three"}),
    "ravia_three": frozenset({"ravia_gpu", "ravia_software", "ravia_native"}),
}
REQUIRED_FACADE_UNCONDITIONAL_DEPS = ("ravia_gpu", "ravia_three", "ravia_software", "cosmic-text", "miniz_oxide")
RETIRED_FACADE_FEATURES = frozenset({"three", "software-renderer", "mobile-software-renderer"})
RETIRED_GPU_FEATURES = frozenset({"three"})
FORBIDDEN_EXTERNAL_CRATE_DEPS = {
    "ravia_paint": frozenset({"wgpu", "wgpu-hal"}),
    "ravia_software": frozenset({"wgpu", "wgpu-hal"}),
}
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
    for retired_variant in ("no-software", "three"):
        if retired_variant in inv:
            problems.append(
                f"package_feature_inventory must retire obsolete dual-flavor variant {retired_variant!r} in unified W5.1 engine"
            )

    checks = manifest["checks"]
    if "default" in inv:
        expected_proj = sorted(f"native/{pkg}/Cargo.toml" for pkg in inv["default"]["enabled_packages"])
        for cid in ("rust.lint.default", "rust.coverage.default"):
            if cid in checks:
                check_proj = sorted(checks[cid]["projects"])
                if check_proj != expected_proj:
                    problems.append(
                        f"Check {cid} projects {check_proj} != package_feature_inventory.default {expected_proj}"
                    )

    if "Makefile" in raw_files:
        mk_text = raw_files["Makefile"].decode("utf-8-sig", errors="replace")
        mk_vars = {m.group(1): m.group(2).strip() for m in _MAKE_VAR.finditer(mk_text)}
        for retired_var in ("RUST_NOSW_ARGS", "RUST_THREE_ARGS", "RUST_THREE_LIB_ARGS"):
            if retired_var in mk_vars:
                problems.append(f"Makefile must retire obsolete dual-flavor variable {retired_var}")
        if "NATIVE_LAYER_CRATES" in mk_vars:
            mk_layer = sorted(mk_vars["NATIVE_LAYER_CRATES"].split())
            if "ravia_native" in mk_layer:
                problems.append("Makefile NATIVE_LAYER_CRATES must not include ravia_native")
            if "ravia_three" in ws_members and "ravia_three" not in mk_layer:
                problems.append("Makefile NATIVE_LAYER_CRATES must include ravia_three")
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


def check_native_crate_boundaries(tree, g, adj, *, reachable_module_paths, format_dep_path):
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
        visited, _ = reachable_module_paths(starts, adj, {})
        for node, steps in sorted(visited.items()):
            base_node = node.split("#", 1)[0]
            if base_node != manifest_path and base_node.endswith("/Cargo.toml"):
                dst_crate = Path(base_node).parent.name
                if dst_crate in forbidden_internal:
                    problems.append(
                        f"Forbidden Cargo dependency for {crate_name} on {dst_crate}: {format_dep_path(steps)}"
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

    if "ravia_native" in crate_paths and {"ravia_gpu", "ravia_three", "ravia_software"} <= crate_paths.keys():
        native_toml = loaded.get(crate_paths["ravia_native"], {})
        native_deps = native_toml.get("dependencies", {})
        for req_dep in REQUIRED_FACADE_UNCONDITIONAL_DEPS:
            spec = native_deps.get(req_dep)
            if spec is None:
                problems.append(
                    f"Unified façade native/ravia_native/Cargo.toml must declare unconditional dependency {req_dep!r}"
                )
            elif isinstance(spec, dict) and spec.get("optional"):
                problems.append(
                    f"Unified façade native/ravia_native/Cargo.toml must not mark {req_dep!r} as optional = true"
                )
        native_feats = set(native_toml.get("features", ()))
        for bad_feat in sorted(RETIRED_FACADE_FEATURES & native_feats):
            problems.append(
                f"Unified façade native/ravia_native/Cargo.toml must not declare retired feature {bad_feat!r}"
            )
    if "ravia_gpu" in crate_paths:
        gpu_toml = loaded.get(crate_paths["ravia_gpu"], {})
        gpu_feats = set(gpu_toml.get("features", ()))
        for bad_feat in sorted(RETIRED_GPU_FEATURES & gpu_feats):
            problems.append(
                f"Independent renderer native/ravia_gpu/Cargo.toml must not declare retired feature {bad_feat!r}"
            )
    if "ravia_three" in crate_paths:
        three_toml = loaded.get(crate_paths["ravia_three"], {})
        three_default = set(three_toml.get("features", {}).get("default", ()))
        if "basisu" not in three_default:
            problems.append("native/ravia_three/Cargo.toml [features].default must retain 'basisu'")
    return problems
