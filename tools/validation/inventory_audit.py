"""Static repository audit helpers for DX2 1.0 inventory.

Classifies all 59 modules across the 16 canonical Ravia areas, indexes C# and Rust tests with
indentation-aware class attribution, inventories hidden subprocesses/fixtures/global state/samples,
detects existing and new forbidden edges, and captures MSBuild/Cargo build traces.
"""

from collections import defaultdict
from pathlib import Path
import re
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import graph
import hidden_work
import legacy_edges
import rust_readers

# Canonical 16-area grouping of all 59 module IDs from doc/build-improvement/dx2-architecture.md#areas
AREA_BY_MODULE = {
    "engine": ("Runtime", "Ravia UI Runtime", "B/C"),
    "testing": ("Runtime", "Ravia UI Runtime", "C"),
    "diagnostics": ("Runtime", "Ravia UI Runtime", "C"),
    "controls": ("UI", "Plugins & Features", "C"),
    "navigation": ("UI", "Plugins & Features", "C"),
    "richtext": ("UI", "Plugins & Features", "C"),
    "a2ui": ("UI", "Plugins & Features", "C"),
    "maps": ("Maps", "Plugins & Features", "C"),
    "maplibre": ("Maps", "Plugins & Features", "C"),
    "maps-web": ("Maps", "Plugins & Features", "C"),
    "sqlite": ("Storage and interop", "Plugins & Features", "C"),
    "rust-bindings": ("Storage and interop", "Plugins & Features", "C"),
    "native-geometry": ("Native", "L0-geometry", "A"),
    "native-frame": ("Native", "Rendering Contracts", "A"),
    "native-images": ("Native", "Layout, Typography, Images, GPU & Software", "A"),
    "native-text": ("Native", "Layout, Typography, Images, GPU & Software", "B"),
    "native-layout": ("Native", "Layout, Typography, Images, GPU & Software", "A"),
    "native-paint": ("Native", "Layout, Typography, Images, GPU & Software", "A"),
    "native-gpu": ("Native", "Layout, Typography, Images, GPU & Software", "A"),
    "native-software": ("Native", "Layout, Typography, Images, GPU & Software", "A"),
    "native-engine": ("Native", "Layout, Typography, Images, GPU & Software", "A"),
    "gpu": ("Native", "Rendering Contracts", "A"),
    "three": ("Three", "Plugins & Features", "C"),
    "native-three": ("Three", "Layout, Typography, Images, GPU & Software", "A"),
    "three-reference": ("Three", "Tooling & Verification", "D"),
    "model-optimizer": ("Three", "Tooling & Verification", "A"),
    "host": ("Host", "Platform Abstractions", "A"),
    "host-desktop": ("Host", "OS & Graphics Implementations", "A"),
    "host-android-core": ("Host", "OS & Graphics Implementations", "C"),
    "video-android": ("Plugins", "OS & Graphics Implementations", "C"),
    "tests-android-consumers": ("Fixtures", "Tests & Verification", "C"),
    "host-android": ("Host", "OS & Graphics Implementations", "C"),
    "host-ios": ("Host", "OS & Graphics Implementations", "A"),
    "mobile-tools": ("Host", "OS & Graphics Implementations", "A"),
    "surface-timeout-verification": ("Host", "OS & Graphics Implementations", "D"),
    "video": ("Plugins", "Plugins & Features", "C"),
    "audio": ("Plugins", "Plugins & Features", "C"),
    "audio-android": ("Plugins", "OS & Graphics Implementations", "C"),
    "camera": ("Plugins", "Plugins & Features", "C"),
    "camera-android": ("Plugins", "OS & Graphics Implementations", "C"),
    "billing": ("Plugins", "Plugins & Features", "C"),
    "billing-android": ("Plugins", "OS & Graphics Implementations", "C"),
    "webview": ("Plugins", "Plugins & Features", "C"),
    "webview-android": ("Plugins", "OS & Graphics Implementations", "C"),
    "push": ("Plugins", "Plugins & Features", "C"),
    "push-android": ("Plugins", "OS & Graphics Implementations", "C"),
    "device-features": ("Plugins", "Plugins & Features", "C"),
    "web": ("Web", "Plugins & Features", "C"),
    "web-harness": ("Web", "Tooling & Verification", "C"),
    "analyzers": ("Compiler and editors", "Tooling & Verification", "B"),
    "compiler": ("Compiler and editors", "Tooling & Verification", "B"),
    "language-server": ("Compiler and editors", "Tooling & Verification", "B"),
    "ide-clients": ("Compiler and editors", "Tooling & Verification", "B"),
    "font-tools": ("Compiler and editors", "Tooling & Verification", "B"),
    "app-build": ("Distribution", "Applications", "A"),
    "cli": ("Distribution", "Applications", "C"),
    "templates": ("Distribution", "Applications", "C"),
    "packaging": ("Distribution", "Distribution & Packaging", "A"),
    "package-metadata": ("Distribution", "Distribution & Packaging", "A"),
    "native-packages": ("Distribution", "Layout, Typography, Images, GPU & Software", "A"),
    "native-packages-three": ("Distribution", "Layout, Typography, Images, GPU & Software", "A"),
    "samples-desktop": ("Samples", "Applications", "C"),
    "samples-m2c": ("Samples", "Applications", "C"),
    "samples-m10": ("Samples", "Applications", "C"),
    "samples-m6b": ("Samples", "Applications", "C"),
    "samples-m6b-crate": ("Samples", "Applications", "A"),
    "samples-web": ("Samples", "Applications", "C"),
    "tests-engine": ("Test ownership", "Tests & Verification", "A"),
    "tests-ravia": ("Test ownership", "Tests & Verification", "C"),
    "tests-a2ui": ("Test ownership", "Tests & Verification", "C"),
    "tests-audio": ("Test ownership", "Tests & Verification", "C"),
    "tests-billing": ("Test ownership", "Tests & Verification", "C"),
    "tests-camera": ("Test ownership", "Tests & Verification", "C"),
    "tests-push": ("Test ownership", "Tests & Verification", "C"),
    "tests-rendering": ("Test ownership", "Tests & Verification", "C"),
    "tests-tools": ("Test ownership", "Tests & Verification", "C"),
    "tests-video": ("Test ownership", "Tests & Verification", "C"),
    "tests-webview": ("Test ownership", "Tests & Verification", "C"),
    "tests-integration": ("Test ownership", "Tests & Verification", "C"),
    "tests-rust": ("Test ownership", "Tests & Verification", "C"),
    "tests-sqlite": ("Test ownership", "Tests & Verification", "C"),
    "tests-shared": ("Fixtures", "Tests & Verification", "C"),
    "tests-runtime": ("Test ownership", "Tests & Verification", "C"),
    "tests-controls": ("Test ownership", "Tests & Verification", "C"),
    "tests-controls-rendering": ("Test ownership", "Tests & Verification", "C"),
    "tests-navigation": ("Test ownership", "Tests & Verification", "C"),
    "tests-richtext": ("Test ownership", "Tests & Verification", "C"),
    "tests-portable": ("Test ownership", "Tests & Verification", "C"),
    "tests-maps": ("Test ownership", "Tests & Verification", "C"),
    "tests-maplibre": ("Test ownership", "Tests & Verification", "C"),
    "tests-compiler": ("Test ownership", "Tests & Verification", "C"),
    "tests-language-server": ("Test ownership", "Tests & Verification", "C"),
    "tests-macos": ("Test ownership", "Tests & Verification", "C"),
    "tests-web": ("Test ownership", "Tests & Verification", "C"),
    "tests-three": ("Test ownership", "Tests & Verification", "C"),
    "tests-samples-m10": ("Test ownership", "Tests & Verification", "C"),
    "tests-three-video": ("Test ownership", "Tests & Verification", "C"),
    "tests-samples-m2a2": ("Test ownership", "Tests & Verification", "B"),
    "tests-samples-m14": ("Test ownership", "Tests & Verification", "B"),
    "tests-samples-m15": ("Test ownership", "Tests & Verification", "B"),
    "tests-samples-m16": ("Test ownership", "Tests & Verification", "B"),
    "tests-samples-m16-web": ("Test ownership", "Tests & Verification", "B"),
    "tests-samples-m7d-web": ("Test ownership", "Tests & Verification", "C"),
    "assets-fixtures": ("Fixtures", "Tests & Verification", "A"),
    "tests-fixture-library": ("Fixtures", "Tests & Verification", "C"),
    "tests-external-fixtures": ("Fixtures", "Tests & Verification", "C"),
    "tests-clean-feed-styles": ("Fixtures", "Tests & Verification", "C"),
    "design-docs": ("Documentation", "Documentation", "Coordinator"),
    "learn-site": ("Documentation", "Documentation", "Coordinator"),
    "learn-snippets": ("Documentation", "Documentation", "Coordinator"),
    "build-configuration": ("Shared rules", "Tooling & Verification", "Coordinator"),
    "toolchain": ("Shared rules", "Tooling & Verification", "A"),
    "validation-rules": ("Shared rules", "Tooling & Verification", "B"),
    "instructions": ("Shared rules", "Documentation", "Coordinator"),
}

CONTRACT_MARKERS = (
    "src/Ravia/Arena/FramePacket.cs",
    "src/Ravia/Arena/FrameArena",
    "src/Ravia/Viewport/",
    "src/Ravia.Bridge/",
    "src/Ravia.Host/",
    "src/Ravia.Gpu/NativeMethods",
    "native/ravia_geometry/src/lib.rs",
    "native/ravia_frame/Cargo.toml",
    "native/ravia_frame/src/lib.rs",
    "native/ravia_frame/src/abi",
    "native/ravia_frame/src/text_request.rs",
    "native/ravia_images/Cargo.toml",
    "native/ravia_images/src/lib.rs",
    "native/ravia_text/Cargo.toml",
    "native/ravia_text/src/lib.rs",
    "native/ravia_layout/Cargo.toml",
    "native/ravia_layout/src/metrics.rs",
    "native/ravia_native/src/abi",
    "native/ravia_paint/Cargo.toml",
    "native/ravia_paint/src/lib.rs",
    "native/ravia_software/Cargo.toml",
    "native/ravia_software/src/lib.rs",
    "native/ravia_gpu/Cargo.toml",
    "native/ravia_gpu/src/lib.rs",
    "native/ravia_gpu/src/platform/mod.rs",
)

OPAQUE_TESTS = (
    "tests/Ravia.M9c.ExternalFixtures/",
    "tests/Ravia.M16.CleanFeed/",
    "tests/SurfaceTimeoutVerification/",
)

CS_CLASS = re.compile(
    r"^([ \t]*)(?:(?:public|internal|private|protected|sealed|abstract|static|partial|file|unsafe)\s+)*class\s+(\w+)",
    re.M,
)
CS_NAMESPACE = re.compile(r"^\s*namespace\s+([\w.]+)", re.M)
CS_TEST_ATTR = re.compile(r"\[(?:[\w.]*\.)?\w*(?:Fact|Theory)\b")
CS_METHOD_SIG = re.compile(
    r"^([ \t]*)(?:(?:public|internal|private|protected|static|async|virtual|override|sealed|unsafe|new)\s+)*"
    r"(?:[\w<>,.?\[\]()\s]+?)\s+(\w+)\s*(?:<[^>]+>)?\s*\("
)
CS_COLLECTION = re.compile(r'\[Collection\(([^)]+)\)\]')
CS_GLOBAL_MUTATIONS = {
    "env_var": re.compile(r"\bEnvironment\.SetEnvironmentVariable\b"),
    "cwd": re.compile(r"\bDirectory\.SetCurrentDirectory\b"),
    "console": re.compile(r"\bConsole\.Set(?:Out|Error|In)\b"),
    "culture": re.compile(r"\bCultureInfo\.(?:CurrentCulture|CurrentUICulture|DefaultThreadCurrent)"),
    "appcontext": re.compile(r"\bAppContext\.SetSwitch\b"),
}
CS_PROCESS = re.compile(r'ProcessStartInfo\("([^"]+)"|FileName\s*=\s*"([^"]+)"|\bProcess\.Start\b')
CS_ASSEMBLY_LOAD = re.compile(r"\bAssembly\.(?:Load|LoadFrom|LoadFile)\b|\bAssemblyLoadContext\b")
CS_SAMPLE_REF = re.compile(r"\bRavia\.Samples\.[A-Za-z0-9_]+\b")
RS_TEST_FN = re.compile(
    r"#\[(?:[\w:]*::)?test(?:\([^)]*\))?\]\s*(?:#\[[^\]]*\]\s*)*(?:pub\s+)?(?:async\s+)?(?:unsafe\s+)?fn\s+(\w+)",
    re.M,
)
AOT_PROJECTS_RE = re.compile(r"^AOT_PROJECTS\s*:=\s*(.+)$", re.M)


def classify_file_role(path, module_id):
    """Distinguish private implementation, shared contracts, platform code, composition, tests, and fixtures."""
    if path.startswith("doc/") or path.startswith("learn/") or path in ("README.md", "AGENTS.md", "CONTRIBUTING.md"):
        return "docs"
    if path.startswith("tools/validation/") or path in ("Makefile", "Directory.Build.props", "Directory.Build.targets",
                                                        "Directory.Packages.props", "RaviaUi.slnx", "global.json"):
        return "build_config"
    if path.startswith((*OPAQUE_TESTS, "tests/Ravia.M16.FixtureLib/", "templates/Ravia.Templates/content/")):
        return "fixture"
    if path.startswith("tests/"):
        return "test_suite"
    if path.startswith("samples/") or path.startswith("src/Ravia.App/"):
        return "composition"
    if path == "native/ravia_frame/src/abi_validate.rs":
        return "private_implementation"
    if any(path.startswith(marker) for marker in CONTRACT_MARKERS):
        return "shared_contract"
    if any(token in path for token in (".Apple/", ".Android/", ".MacOS/", ".Windows/", ".Linux/",
                                       "MauiEssentials/", ".Android.Core/", "native/ravia_native/src/platform/",
                                       "native/ravia_images/src/platform/", "native/ravia_text/src/platform/",
                                       "native/ravia_gpu/src/platform/")):
        return "platform_implementation"
    if path in ("native/ravia_native/src/lib.rs",) or path.startswith("native/ravia_native/src/ffi"):
        return "composition"
    if module_id in ("compiler", "analyzers", "language-server", "ide-clients", "font-tools", "model-optimizer"):
        return "tooling"
    return "private_implementation"


def classify_project(node, manifest):
    """Return canonical area, logical layer, role, and owner for a project or crate node."""
    module_id = next((m["id"] for m in manifest["modules"] if node in m["projects"]), None)
    area, layer, owner = AREA_BY_MODULE.get(module_id, ("Unclassified", "Unclassified", "Unassigned"))
    role = classify_file_role(node, module_id)
    if node in ("src/Ravia.Bridge/Ravia.Bridge.csproj", "src/Ravia.Host/Ravia.Host.csproj"):
        layer, role = "Platform Abstractions", "shared_contract"
    elif node == "src/Ravia.Gpu/Ravia.Gpu.csproj":
        layer, role = "Rendering Contracts", "shared_contract"
    elif node == "src/Ravia/Ravia.csproj":
        layer, role = "Ravia UI Runtime", "private_implementation"
    return {"node": node, "module": module_id, "area": area, "layer": layer, "role": role, "owner": owner}


def _bracket_delta(line):
    """Count '[' minus ']' outside C# string/raw-string/char literals and '//' comments."""
    delta = 0
    in_str = False
    in_char = False
    escape_next = False
    i = 0
    n = len(line)
    while i < n:
        ch = line[i]
        if escape_next:
            escape_next = False
            i += 1
            continue
        if in_str:
            if ch == "\\":
                escape_next = True
            elif ch == '"':
                in_str = False
        elif in_char:
            if ch == "\\":
                escape_next = True
            elif ch == "'":
                in_char = False
        else:
            if ch == "/" and i + 1 < n and line[i + 1] == "/":
                break
            if ch == '"':
                # Check for C# single-line raw string literal (3+ consecutive quotes)
                q_end = i
                while q_end < n and line[q_end] == '"':
                    q_end += 1
                q_len = q_end - i
                if q_len >= 3:
                    close = line.find('"' * q_len, q_end)
                    i = (close + q_len) if close != -1 else n
                    continue
                in_str = True
            elif ch == "'":
                in_char = True
            elif ch == "[":
                delta += 1
            elif ch == "]":
                delta -= 1
        i += 1
    return delta


def _scan_cs_test_methods(text, fallback_class):
    """Scan C# test methods with indentation-aware class attribution and string/comment-safe attributes."""
    lines = text.splitlines()
    classes = []  # (line_index, indent_len, class_name)
    in_raw_string = False
    raw_delim = ""
    code_lines = []
    for idx, line in enumerate(lines):
        st = line.strip()
        if in_raw_string:
            code_lines.append(False)
            if st.startswith(raw_delim):
                in_raw_string = False
            continue
        # C# multi-line raw string literals MUST end the opening line with 3+ quotes (nothing else after).
        raw_match = re.search(r'(?<!")("{3,})\s*$', line)
        if raw_match and not re.search(r'"{3,}.+"{3,}', line):
            in_raw_string = True
            raw_delim = raw_match.group(1)
        code_lines.append(True)
        match = CS_CLASS.match(line)
        if match:
            classes.append((idx, len(match.group(1)), match.group(2)))

    found = []
    idx = 0
    total = len(lines)
    while idx < total:
        if not code_lines[idx] or not lines[idx].strip().startswith("["):
            idx += 1
            continue
        attr_lines = []
        bracket_depth = 0
        while idx < total and code_lines[idx]:
            cur = lines[idx]
            st = cur.strip()
            if bracket_depth > 0:
                attr_lines.append(cur)
                bracket_depth += _bracket_delta(cur)
                idx += 1
                continue
            if st.startswith("["):
                attr_lines.append(cur)
                bracket_depth += _bracket_delta(cur)
                idx += 1
                continue
            if not st or st.startswith("//") or st.startswith("#"):
                idx += 1
                continue
            break
        attrs_block = "\n".join(attr_lines)
        if not CS_TEST_ATTR.search(attrs_block):
            continue
        if idx >= total or not code_lines[idx]:
            break
        sig_match = CS_METHOD_SIG.match(lines[idx])
        if not sig_match:
            continue
        method_indent = len(sig_match.group(1))
        method = sig_match.group(2)
        enclosing = [name for c_idx, c_indent, name in classes if c_idx < idx and c_indent < method_indent]
        cls = enclosing[-1] if enclosing else fallback_class
        is_theory = bool(re.search(r"\[(?:[\w.]*\.)?\w*Theory\b", attrs_block))
        inline_rows = len(re.findall(r"\[InlineData\b", attrs_block))
        dynamic_rows = bool(re.search(r"\[(?:MemberData|ClassData)\b", attrs_block))
        found.append((cls, method, is_theory, inline_rows, dynamic_rows))
        idx += 1
    return found


def discover_source_test_index(root):
    """Index all C# and Rust tests from source with attributes, collections, subprocesses, and samples."""
    root = Path(root).resolve()
    cs_tests = []
    rs_tests = []
    for path in sorted(root.glob("tests/**/*.cs")):
        if {"bin", "obj", "TestResults"} & set(path.parts):
            continue
        rel = path.relative_to(root).as_posix()
        if rel.startswith(OPAQUE_TESTS):
            continue
        suite = rel.split("/")[1]
        text = path.read_text(encoding="utf-8-sig", errors="replace")
        ns_match = CS_NAMESPACE.search(text)
        namespace = ns_match.group(1) if ns_match else ""
        collections = sorted(set(CS_COLLECTION.findall(text)))
        for cls, method, is_theory, inline_rows, dynamic_rows in _scan_cs_test_methods(text, path.stem):
            cs_tests.append({
                "project": suite,
                "namespace": namespace,
                "class_name": cls,
                "method_name": method,
                "kind": "theory" if is_theory else "fact",
                "static_inline_rows": inline_rows,
                "has_dynamic_rows": dynamic_rows,
                "source_file": rel,
                "collections": collections,
                "owner": "C",
            })

    for path in sorted(root.glob("native/**/*.rs")):
        if "target" in path.parts:
            continue
        rel = path.relative_to(root).as_posix()
        crate = rel.split("/")[1] if len(rel.split("/")) > 2 else "native"
        text = path.read_text(encoding="utf-8", errors="replace")
        for match in RS_TEST_FN.finditer(text):
            rs_tests.append({
                "project": crate,
                "method_name": match.group(1),
                "source_file": rel,
                "owner": "A",
            })
    return {"csharp": cs_tests, "rust": rs_tests}


def audit_hidden_builds_and_fixtures(root, g):
    """Inventory hidden subprocesses, assembly loads, sample reads, global-state collections, and fixtures."""
    root = Path(root).resolve()
    subprocesses = []
    collections = defaultdict(list)
    global_mutations = []

    for path in sorted(root.glob("tests/**/*.cs")):
        if {"bin", "obj", "TestResults"} & set(path.parts):
            continue
        rel = path.relative_to(root).as_posix()
        if rel.startswith(OPAQUE_TESTS):
            continue
        text = path.read_text(encoding="utf-8-sig", errors="replace")
        suite = rel.split("/")[1]
        for col in sorted(set(CS_COLLECTION.findall(text))):
            collections[col.strip()].append(rel)
        proc_matches = CS_PROCESS.findall(text)
        cmds = sorted({a or b for a, b in proc_matches if a or b})
        has_proc = bool(proc_matches)
        has_load = bool(CS_ASSEMBLY_LOAD.search(text))
        samples = sorted(set(CS_SAMPLE_REF.findall(text)))
        builds, outputs = hidden_work.findings(rel, text)
        if has_proc or has_load or samples or builds or outputs:
            subprocesses.append({
                "file": rel,
                "suite": suite,
                "starts_process": has_proc,
                "commands": cmds,
                "loads_assembly": has_load,
                "sample_references": samples,
                "nested_builds": builds,
                "undeclared_outputs": outputs,
            })
        muts = sorted(kind for kind, rx in CS_GLOBAL_MUTATIONS.items() if rx.search(text))
        if muts:
            global_mutations.append({"file": rel, "suite": suite, "mutations": muts})

    standalone = [
        {"path": "tests/Ravia.M9c.ExternalFixtures", "kind": "external_plugin_fixtures", "owner": "C",
         "projects": sorted(p.relative_to(root).as_posix() for p in (root / "tests/Ravia.M9c.ExternalFixtures").glob("*/*.csproj"))},
        {"path": "tests/AndroidHostConsumers", "kind": "android_host_consumers", "owner": "C",
         "projects": sorted(p.relative_to(root).as_posix() for p in (root / "tests/AndroidHostConsumers").glob("*/*.csproj"))},
        {"path": "tests/Ravia.M16.CleanFeed", "kind": "clean_feed_style_fixtures", "owner": "C",
         "projects": sorted(p.relative_to(root).as_posix() for p in (root / "tests/Ravia.M16.CleanFeed").glob("*/*.csproj"))},
        {"path": "tests/SurfaceTimeoutVerification", "kind": "manual_device_verification", "owner": "D",
         "projects": sorted(p.relative_to(root).as_posix() for p in (root / "tests/SurfaceTimeoutVerification").glob("*/*.csproj"))},
        {"path": "samples/Ravia.Samples.M6b.PtEngineSmoke", "kind": "uncompiled_ffi_smoke_fixture", "owner": "C",
         "projects": sorted(p.relative_to(root).as_posix()
                            for pat in ("*.csproj*", "rust/Cargo.toml")
                            for p in (root / "samples/Ravia.Samples.M6b.PtEngineSmoke").glob(pat))},
        {"path": "templates/Ravia.Templates/content", "kind": "template_content_fixture", "owner": "C",
         "projects": sorted(p.relative_to(root).as_posix() for p in (root / "templates/Ravia.Templates/content").rglob("*.csproj"))},
    ]

    return {
        "subprocesses_and_sample_loads": subprocesses,
        "xunit_collections": {k: sorted(v) for k, v in sorted(collections.items())},
        "global_mutations": global_mutations,
        "cross_crate_assets": rust_readers.scan(root, g),
        "standalone_fixtures": standalone,
    }


def detect_forbidden_edges(root, g, hidden):
    """Every forbidden edge with a status. Only `existing`, an exact entry of the reviewed list, is acceptable."""
    root = Path(root).resolve()
    frozen = legacy_edges.load(root)
    assets = hidden["cross_crate_assets"]
    edges = legacy_edges.compare(legacy_edges.observe(g, assets, frozen), frozen)
    edges += legacy_edges.unused_source_reads(assets)

    def add(edge_id, src, dst, kind, owner="Unassigned", removal_step="Immediate"):
        edges.append({
            "id": edge_id, "from": src, "to": dst, "kind": kind, "origin": [], "detail": None,
            "owner": owner, "removal_step": removal_step, "status": "new",
        })

    android_host = "src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj"
    if "src/Ravia.Video/Ravia.Video.csproj" in g.references.get(android_host, {}):
        add("FE-02", android_host, "src/Ravia.Video/Ravia.Video.csproj", "host_to_plugin_feature", "C", "3.3")
    for service, sibling in (("ravia_text", "ravia_images"), ("ravia_images", "ravia_text")):
        source, target = (f"native/{name}/Cargo.toml" for name in (service, sibling))
        if target in g.references.get(source, {}):
            add("FE-03", source, target, "native_service_sibling", "A+B", "3.1a/3.1b")
    for rel_three in ("native/ravia_native/src/gpu/three_producer.rs", "native/ravia_gpu/src/three_producer.rs"):
        three_prod = root / rel_three
        if three_prod.is_file() and "shared_from_handle" in three_prod.read_text(encoding="utf-8", errors="replace"):
            add("FE-04", rel_three, "native/ravia_native/src/ffi_three",
                "gpu_to_facade_reverse", "A", "3.2")
    for rel_sw in ("native/ravia_native/src/software", "native/ravia_software/src"):
        sw_dir = root / rel_sw
        if sw_dir.is_dir() and any("gpu::transform" in p.read_text(encoding="utf-8", errors="replace")
                                   for p in sw_dir.glob("*.rs")):
            target = "native/ravia_gpu/" if rel_sw == "native/ravia_software/src" else "native/ravia_native/src/gpu/transform.rs"
            add("FE-05", rel_sw + "/", target,
                "software_to_gpu_dependency", "A", "3.2")
    for item in hidden["subprocesses_and_sample_loads"]:
        for edge_id, kind, found in (("FE-NEW-BUILD", "hidden_nested_build", item["nested_builds"]),
                                     ("FE-NEW-LOAD", "implicit_bin_configuration_probe", item["undeclared_outputs"])):
            for statement in found:
                add(edge_id, item["file"], statement[:200], kind)

    ravia_core = "src/Ravia/Ravia.csproj"
    forbidden_from_core = ("src/Ravia.Gpu/", "src/Ravia.Host", "src/Ravia.Controls/", "src/Ravia.Maps/",
                           "src/Ravia.Video/", "src/Ravia.Three/", "src/Ravia.Testing/", "samples/", "tests/")
    for target in sorted(g.references.get(ravia_core, {})):
        if target.startswith(forbidden_from_core):
            add("FE-NEW-CORE", ravia_core, target, "core_layer_inversion")
    for node, targets in sorted(g.references.items()):
        if node.startswith("src/"):
            for target in sorted(targets):
                if target.startswith(("tests/", "samples/")):
                    add("FE-NEW-PROD", node, target, "production_to_test_or_sample")
    return edges


def inventory_samples(root, g):
    """Break down samples by app, target framework, platform, variant, and execution phases."""
    root = Path(root).resolve()
    makefile = (root / "Makefile").read_text(encoding="utf-8") if (root / "Makefile").is_file() else ""
    aot_match = AOT_PROJECTS_RE.search(makefile)
    desktop_aot = set(aot_match.group(1).split()) if aot_match else set()

    samples = []
    for node in sorted(n for n in g.nodes if n.startswith("samples/") and n.endswith(".csproj")):
        name = Path(node).stem
        tfms = g.platforms.get(node, ["net11.0"])
        is_ios = any("ios" in t for t in tfms)
        is_android = any("android" in t for t in tfms)
        is_web = "Web" in name
        is_shared = name.endswith(".Shared")
        is_three = "M10" in name
        has_software_smoke = name in ("Ravia.Samples.M14", "Ravia.Samples.M16")
        if is_shared:
            variants, phases = ["shared-library"], ["restore", "build"]
        elif is_ios:
            variants = ["three" if is_three else "default", "ios-arm64-aot"]
            phases = ["restore", "build", "publish-aot", "verify-native-aot"]
        elif is_android:
            variants = ["three" if is_three else "default", "android-arm64-aot"]
            phases = ["restore", "build", "publish-aot", "verify-native-aot"]
        elif is_web:
            variants = ["browser-wasm", "ManagedOnly"]
            phases = ["restore", "build", "publish", "web-e2e"]
        else:
            variants = ["three" if is_three else "default"]
            if has_software_smoke:
                variants.append("software")
            if name == "Ravia.Samples.M14":
                variants.append("no-software")
            phases = ["restore", "build"]
            if node in desktop_aot:
                phases.extend(["publish-aot", "verify-artifact", "warmup-shader-cache", "smoke-check"])
                if has_software_smoke:
                    phases.append("software-smoke-check")
        samples.append({
            "project": node, "name": name, "target_frameworks": tfms,
            "in_aot_desktop": node in desktop_aot, "variants": variants, "phases": phases,
            "prerequisites_count": len(g.prerequisites(node)),
        })
    return samples


def longest_dependency_chain(g):
    """Compute the longest DAG chain in the build dependency graph."""
    memo = {}
    visiting = set()

    def depth(node):
        if node in memo:
            return memo[node]
        if node in visiting:
            return [node]
        visiting.add(node)
        best = []
        for dep in sorted(g.references.get(node, {})):
            if dep in g.nodes:
                cand = depth(dep)
                if len(cand) > len(best):
                    best = cand
        visiting.remove(node)
        memo[node] = [node, *best]
        return memo[node]

    longest = []
    for node in sorted(g.nodes):
        cand = depth(node)
        if len(cand) > len(longest):
            longest = cand
    return longest


def capture_build_traces(root, manifest, g):
    """Record static MSBuild/Cargo build trace per project: imports, analyzers, linked files, staging, outputs."""
    root = Path(root).resolve()
    builder = graph.Builder(graph.work_tree(root), manifest)
    builder.build()
    traces = {}
    for project in sorted(n for n in g.nodes if n.endswith(".csproj")):
        order, shared, _ = builder.closure(project)
        refs = g.references.get(project, {})
        analyzers = sorted(t for t, e in refs.items() if e.kind == "analyzer")
        project_refs = sorted(t for t, e in refs.items() if e.kind in ("reference", "build order"))
        crate_refs = sorted(t for t, e in refs.items() if e.kind == "crate" or t.endswith("Cargo.toml"))
        linked = sorted(p for p, targets in g.exact.items()
                        if project in targets and targets[project].kind.startswith("linked "))
        tools = sorted(p for p, targets in g.exact.items()
                       if project in targets and targets[project].kind == "tool")
        uses_native_staging = any(
            Path(t).stem in ("Ravia.Gpu", "Ravia.Host", "Ravia.Host.MacOS", "Ravia.Host.Windows",
                             "Ravia.Host.Linux", "Ravia.Testing")
            for t in (set(refs) | g.prerequisites(project))
        )
        traces[project] = {
            "target_frameworks": g.platforms.get(project, []),
            "imports": [p for p in order if p != project],
            "shared_imports": sorted(shared),
            "analyzers": analyzers,
            "project_references": project_refs,
            "crate_references": crate_refs,
            "linked_files": linked,
            "tool_scripts": tools,
            "native_staging_trigger": uses_native_staging,
        }
    return traces


def inventory_areas(manifest, g, hidden, samples, forbidden):
    """Build complete area inventory accounting for all 59 module IDs in tools/validation/modules.json."""
    grouped = defaultdict(list)
    for module in manifest["modules"]:
        mid = module["id"]
        area, layer, owner = AREA_BY_MODULE.get(mid, ("Unclassified", "Unclassified", "Unassigned"))
        mod_projects = list(module["projects"])
        mod_suites = [p for p in mod_projects if p.startswith("tests/") and p.endswith(".Tests.csproj")]
        grouped[area].append({
            "id": mid, "layer": layer, "owner": owner,
            "projects": mod_projects, "project_count": len(mod_projects),
            "test_suites": mod_suites, "checks": list(module["checks"]),
            "integration": list(module["integration"]), "escalates": bool(module["escalate"]),
            "test_groups": [grp["id"] for grp in module["test_groups"]],
        })
    return {
        "module_count": len(manifest["modules"]),
        "area_count": len(grouped),
        "areas": dict(sorted(grouped.items())),
        "longest_dependency_chain": longest_dependency_chain(g),
        "forbidden_edge_count": len(forbidden),
        "new_forbidden_edges": [e for e in forbidden if e["status"] != "existing"],
        "legacy_debt": dict(zip(("groups", "exact_edges"), legacy_edges.debt(forbidden))),
        "sample_count": len(samples),
        "collection_locks": {k: len(v) for k, v in hidden["xunit_collections"].items()},
    }
