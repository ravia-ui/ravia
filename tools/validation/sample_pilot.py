"""Step 1.6 sample inventory, built-fixture key/digest checks, phase separation, and two-app pilot.

Catalogs every desktop NativeAOT sample (15), desktop software smoke variant (M14/M16), and mobile
NativeAOT head (4), reconciles against Makefile and tools/aot-check-mobile.sh, audits mobile
Release-directory cleanup safety, resolves declared fixtures by exact build key + SHA-256 digest,
and translates selected desktop samples into separated six-phase jobs compatible with scheduler.py.
"""

from __future__ import annotations

import argparse
from dataclasses import asdict, dataclass
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import resource
import shutil
import sys
import time
import xml.etree.ElementTree as ET

TOOLS_DIR = Path(__file__).resolve().parent
ROOT = TOOLS_DIR.parents[1]
if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

import jobs as model  # noqa: E402
import reservations  # noqa: E402
import scheduler  # noqa: E402

MAX_PUBLISHERS = 2
PILOT_APPS = ("M0", "M1")
DESKTOP_PHASES = ("restore", "build", "publish", "verify", "warmup", "smoke")
RECEIPT_NAME = ".publish-complete.json"
SIDECAR_NATIVE_LIBS = ("libravia_native.dylib", "libravia_native.so", "ravia_native.dll")


@dataclass(frozen=True)
class SampleSpec:
    """Declarative metadata for one executable sample app or variant."""

    id: str
    assembly_name: str
    project: str
    platform: str          # "desktop" | "android" | "ios"
    target_framework: str  # "net11.0" | "net11.0-android" | "net11.0-ios"
    configuration: str     # "Release"
    rid: str               # "host" | "android-arm64" | "ios-arm64"
    variant: str           # "default" | "three" | "software"
    native_flavor: str     # "default" | "three"
    selector: str
    shared_libraries: tuple[str, ...]
    generated_code: tuple[str, ...]
    assets: tuple[str, ...]
    bindgen: bool
    native_outputs: tuple[str, ...]
    child_tools: tuple[str, ...]
    software_smoke: bool = False
    declared_fixture: str | None = None
    publish_concurrency: str = "isolated"
    concurrency_note: str = ""


@dataclass(frozen=True)
class DeclaredFixtureSpec:
    """A built fixture declared in MSBuild (tests/Shared/BuiltFixtures.targets)."""

    name: str
    project: str
    consumer_project: str
    configuration_rule: str
    shared_inputs: tuple[str, ...]


@dataclass(frozen=True)
class FixtureKey:
    """Exact build identity for a fixture or sample artifact."""

    name: str
    project: str
    configuration: str
    framework: str
    rid: str
    native_mode: str = "Source"
    flavor: str = "default"
    properties: tuple[tuple[str, str], ...] = ()

    def canonical_id(self) -> str:
        props = ";".join(f"{k}={v}" for k, v in sorted(self.properties))
        return "|".join((
            self.name, self.project, self.configuration, self.framework,
            self.rid, self.native_mode, self.flavor, props,
        ))


@dataclass(frozen=True)
class MobileAuditReport:
    """Result of auditing tools/aot-check-mobile.sh Release-directory cleanup and shared writers."""

    safe_for_concurrent_publish: bool
    policy: str
    heads: tuple[str, ...]
    clean_scope: str
    shared_write_hazards: tuple[str, ...]


DECLARED_FIXTURES: tuple[DeclaredFixtureSpec, ...] = (
    DeclaredFixtureSpec("M2a", "samples/Ravia.Samples.M2a/Ravia.Samples.M2a.csproj",
                        "tests/Ravia.Integration.Tests/Ravia.Integration.Tests.csproj", "$(Configuration)",
                        ("src/Ravia", "src/Ravia.Gpu", "src/Ravia.Host", "src/Ravia.Compiler")),
    DeclaredFixtureSpec("M3a", "samples/Ravia.Samples.M3a/Ravia.Samples.M3a.csproj",
                        "tests/Ravia.Integration.Tests/Ravia.Integration.Tests.csproj", "Debug",
                        ("src/Ravia", "src/Ravia.Gpu", "src/Ravia.Host", "src/Ravia.Diagnostics", "src/Ravia.Compiler")),
    DeclaredFixtureSpec("M4b", "samples/Ravia.Samples.M4b/Ravia.Samples.M4b.csproj",
                        "tests/Ravia.Integration.Tests/Ravia.Integration.Tests.csproj", "$(Configuration)",
                        ("src/Ravia", "src/Ravia.Controls", "src/Ravia.Navigation", "src/Ravia.Gpu", "src/Ravia.Host", "src/Ravia.Compiler")),
    DeclaredFixtureSpec("AppTasks", "src/Ravia.App/Ravia.App.csproj",
                        "tests/Ravia.Integration.Tests/Ravia.Integration.Tests.csproj", "Release",
                        ("src/Ravia.App",)),
    DeclaredFixtureSpec("Ravia.Compiler", "src/Ravia.Compiler/Ravia.Compiler.csproj",
                        "tests/Ravia.Tools.Tests/Ravia.Tools.Tests.csproj", "$(Configuration)",
                        ("src/Ravia.Compiler",)),
)

_CORE_LIBS = (
    "src/Ravia.Bridge/Ravia.Bridge.csproj",
    "src/Ravia/Ravia.csproj",
    "src/Ravia.Gpu/Ravia.Gpu.csproj",
    "src/Ravia.Host/Ravia.Host.csproj",
    "src/Ravia.Host.MacOS/Ravia.Host.MacOS.csproj",
)


def _desktop(
    sid: str, *, extra_libs: tuple[str, ...] = (), libs: tuple[str, ...] | None = None,
    gen: tuple[str, ...] = ("Ravia.Compiler",), assets: tuple[str, ...] = (),
    bindgen: bool = False, flavor: str = "default", sw: bool = False,
    fixture: str | None = None, extra_tools: tuple[str, ...] = (),
    concurrency: str = "isolated",
    note: str = "Isolated after shared library + native release build via BuildProjectReferences=false and RaviaExcludeDesktopNativeLib=true",
) -> SampleSpec:
    native_out = (f"native/target/{'three/' if flavor == 'three' else ''}release/libravia_native.a",)
    if bindgen:
        native_out = (*native_out, "samples/Ravia.Samples.M6b/rust/target/release/libravia_m6b_fixture.a")
    return SampleSpec(
        id=sid, assembly_name=f"Ravia.Samples.{sid}",
        project=f"samples/Ravia.Samples.{sid}/Ravia.Samples.{sid}.csproj",
        platform="desktop", target_framework="net11.0", configuration="Release", rid="host",
        variant="three" if flavor == "three" else "default", native_flavor=flavor,
        selector=f"aot.{sid}", shared_libraries=libs if libs is not None else (*extra_libs, *_CORE_LIBS),
        generated_code=gen, assets=assets, bindgen=bindgen, native_outputs=native_out,
        child_tools=("dotnet", "cargo", "ilc", "clang", *extra_tools),
        software_smoke=sw, declared_fixture=fixture, publish_concurrency=concurrency, concurrency_note=note,
    )


def _desktop_sw(base_id: str) -> SampleSpec:
    return SampleSpec(
        id=f"{base_id}:software", assembly_name=f"Ravia.Samples.{base_id}",
        project=f"samples/Ravia.Samples.{base_id}/Ravia.Samples.{base_id}.csproj",
        platform="desktop", target_framework="net11.0", configuration="Release", rid="host",
        variant="software", native_flavor="default", selector=f"aot.{base_id}",
        shared_libraries=(), generated_code=("Ravia.Compiler",), assets=(), bindgen=False,
        native_outputs=("native/target/release/libravia_native.a",),
        child_tools=("dotnet", "cargo", "ilc"), software_smoke=True,
        publish_concurrency="serial",
        concurrency_note="Reuses published desktop binary with --renderer=software --tab=shared --smoke-check on exclusive host",
    )


def _mobile(sid: str, plat: str, tfm: str, rid: str, flavor: str, libs: tuple[str, ...], assets: tuple[str, ...] = ()) -> SampleSpec:
    sub = "three/" if flavor == "three" else ""
    native_out = (
        f"native/target/{sub}aarch64-linux-android/release/libravia_native.so"
        if plat == "android" else f"native/target/{sub}aarch64-apple-ios/release/libravia_native.a",
    )
    return SampleSpec(
        id=sid, assembly_name=f"Ravia.Samples.{sid}",
        project=f"samples/Ravia.Samples.{sid}/Ravia.Samples.{sid}.csproj",
        platform=plat, target_framework=tfm, configuration="Release", rid=rid,
        variant=flavor, native_flavor=flavor, selector=f"aot.mobile-{plat}",
        shared_libraries=libs, generated_code=("Ravia.Compiler",), assets=assets, bindgen=False,
        native_outputs=native_out,
        child_tools=("dotnet", "cargo", "android-ndk") if plat == "android" else ("dotnet", "cargo", "xcode", "xcrun"),
        publish_concurrency="serial",
        concurrency_note="Mobile heads share Host.{Android,iOS}, Ravia, and M*.Shared bin/obj/Release and tools/aot-check-mobile.sh cleans head dirs only",
    )


# Complete Step 1.6 sample catalog: 15 desktop NativeAOT + 2 desktop software variants + 4 mobile heads.
CATALOG: tuple[SampleSpec, ...] = (
    _desktop("M0", gen=()),
    _desktop("M1"),
    _desktop("M2a", fixture="M2a"),
    _desktop("M2a2", extra_libs=("src/Ravia.Lottie/Ravia.Lottie.csproj",), assets=("assets/**",)),
    _desktop("M2b", extra_libs=("src/Ravia.Bridge/Ravia.Bridge.csproj",), assets=("assets/**",)),
    _desktop("M2c", extra_libs=("src/Ravia.Bridge/Ravia.Bridge.csproj", "src/Ravia.WebView/Ravia.WebView.csproj",
                                "src/Ravia.WebView.Apple/Ravia.WebView.Apple.csproj",
                                "samples/Ravia.Samples.M2c.Shared/Ravia.Samples.M2c.Shared.csproj"),
             gen=("Ravia.Compiler", "Ravia.Sqlite.Generators")),
    _desktop("M3a", assets=("Assets/app-icon.svg",), fixture="M3a"),
    _desktop("M3b", extra_libs=("src/Ravia.Bridge/Ravia.Bridge.csproj",
                                "src/Ravia.Video/Ravia.Video.csproj",
                                "src/Ravia.Video.Apple/Ravia.Video.Apple.csproj")),
    _desktop("M4b", extra_libs=("src/Ravia.Bridge/Ravia.Bridge.csproj", "src/Ravia.Controls/Ravia.Controls.csproj",
                                "src/Ravia.Navigation/Ravia.Navigation.csproj", "src/Ravia.Fx/Ravia.Fx.csproj",
                                "src/Ravia.RichText/Ravia.RichText.csproj", "src/Ravia.A2Ui/Ravia.A2Ui.csproj",
                                "src/Ravia.Camera/Ravia.Camera.csproj", "src/Ravia.Maps/Ravia.Maps.csproj"),
             assets=("assets/**", "fonts/**"), fixture="M4b"),
    _desktop("M5c2", extra_libs=("src/Ravia.Controls/Ravia.Controls.csproj", "src/Ravia.Maps/Ravia.Maps.csproj",
                                 "src/Ravia.MapLibre/Ravia.MapLibre.csproj")),
    _desktop("M6b", libs=("src/Ravia.Rust/Ravia.Rust.csproj", "src/Ravia/Ravia.csproj", "src/Ravia.Gpu/Ravia.Gpu.csproj"),
             gen=("uniffi-bindgen-cs",), bindgen=True, extra_tools=("uniffi-bindgen-cs", "python3"),
             concurrency="serial", note="M6b builds samples/Ravia.Samples.M6b/rust Cargo crate and UniFFI bindings"),
    _desktop("M10", extra_libs=("samples/Ravia.Samples.M10.Shared/Ravia.Samples.M10.Shared.csproj",),
             flavor="three", assets=("Assets/SciFiHelmet-astc.glb",)),
    _desktop("M14", extra_libs=("src/Ravia.Bridge/Ravia.Bridge.csproj", "src/Ravia.Controls/Ravia.Controls.csproj",
                                "src/Ravia.Fx/Ravia.Fx.csproj", "src/Ravia.RichText/Ravia.RichText.csproj",
                                "src/Ravia.Video/Ravia.Video.csproj", "src/Ravia.Maps/Ravia.Maps.csproj"),
             assets=("assets/**",), sw=True),
    _desktop("M15", extra_libs=("src/Ravia.Bridge/Ravia.Bridge.csproj", "src/Ravia.Controls/Ravia.Controls.csproj")),
    _desktop("M16", extra_libs=("src/Ravia.Bridge/Ravia.Bridge.csproj", "src/Ravia.Controls/Ravia.Controls.csproj",
                                "tests/Ravia.M16.FixtureLib/Ravia.M16.FixtureLib.csproj"), sw=True),
    _desktop_sw("M14"),
    _desktop_sw("M16"),
    _mobile("M10.Android", "android", "net11.0-android", "android-arm64", "three",
            ("src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj", "src/Ravia.Video.Android/Ravia.Video.Android.csproj",
             "samples/Ravia.Samples.M10.Shared/Ravia.Samples.M10.Shared.csproj"),
            assets=("SciFiHelmet-astc.glb",)),
    _mobile("M2c.Android", "android", "net11.0-android", "android-arm64", "default",
            ("src/Ravia.Host.Android/Ravia.Host.Android.csproj", "src/Ravia.Bridge.MauiEssentials/Ravia.Bridge.MauiEssentials.csproj",
             "samples/Ravia.Samples.M2c.Shared/Ravia.Samples.M2c.Shared.csproj")),
    _mobile("M10.iOS", "ios", "net11.0-ios", "ios-arm64", "three",
            ("src/Ravia.Host.iOS/Ravia.Host.iOS.csproj", "samples/Ravia.Samples.M10.Shared/Ravia.Samples.M10.Shared.csproj"),
            assets=("SciFiHelmet-astc.glb",)),
    _mobile("M2c.iOS", "ios", "net11.0-ios", "ios-arm64", "default",
            ("src/Ravia.Host.iOS/Ravia.Host.iOS.csproj", "src/Ravia.Bridge.MauiEssentials/Ravia.Bridge.MauiEssentials.csproj",
             "samples/Ravia.Samples.M2c.Shared/Ravia.Samples.M2c.Shared.csproj")),
)

CATALOG_BY_ID: dict[str, SampleSpec] = {spec.id: spec for spec in CATALOG}


def host_rid() -> str:
    sys_name, machine = platform.system().lower(), platform.machine().lower()
    os_part = "osx" if sys_name == "darwin" else "win" if sys_name.startswith("win") else "linux"
    arch_part = "arm64" if machine in ("arm64", "aarch64") else "x64"
    return f"{os_part}-{arch_part}"


def parse_makefile_aot_projects(root: Path = ROOT) -> tuple[list[str], list[str]]:
    """Extract AOT_PROJECTS and software-smoke sample IDs directly from Makefile."""
    text = (root / "Makefile").read_text(encoding="utf-8")
    match = re.search(r"^AOT_PROJECTS\s*:=\s*(.+)$", text, re.MULTILINE)
    if not match:
        raise ValueError("Makefile does not define AOT_PROJECTS")
    projects = match.group(1).strip().split()
    software: list[str] = []
    lines = text.splitlines()
    for idx, line in enumerate(lines):
        if "--renderer=software" in line and idx > 0:
            software.extend(re.findall(r"Ravia\.Samples\.(\w+)", lines[idx - 1]))
    aot_helper = root / "tools/validation/aot_check.py"
    if not software and aot_helper.is_file():
        helper_text = aot_helper.read_text(encoding="utf-8")
        sw_match = re.search(r"SOFTWARE_SMOKE_SAMPLES\s*=\s*frozenset\(\{([^}]*)\}\)", helper_text, re.S)
        if sw_match:
            software.extend(re.findall(r"Ravia\.Samples\.(\w+)", sw_match.group(1)))
    return projects, sorted(set(software))


def parse_mobile_heads(root: Path = ROOT) -> list[str]:
    text = (root / "tools/aot-check-mobile.sh").read_text(encoding="utf-8")
    return re.findall(r"^\s*check_(?:android|ios)\s+(Ravia\.Samples\.[\w.]+)\s*$", text, re.MULTILINE)


def reconcile_inventory(root: Path = ROOT) -> list[str]:
    """Compare CATALOG against Makefile AOT_PROJECTS, software smoke, tools/aot-check-mobile.sh, and disk."""
    problems: list[str] = []
    aot_projects, sw_ids = parse_makefile_aot_projects(root)
    mobile_heads = parse_mobile_heads(root)

    desktop_catalog = [s for s in CATALOG if s.platform == "desktop" and s.variant != "software"]
    sw_catalog = [s for s in CATALOG if s.platform == "desktop" and s.variant == "software"]
    mobile_catalog = [s for s in CATALOG if s.platform in ("android", "ios")]

    catalog_desktop_projects = [s.project for s in desktop_catalog]
    if missing := sorted(set(aot_projects) - set(catalog_desktop_projects)):
        problems.append(f"Missing desktop AOT samples in catalog: {missing}")
    if extra := sorted(set(catalog_desktop_projects) - set(aot_projects)):
        problems.append(f"Extra desktop AOT samples in catalog not in Makefile: {extra}")

    expected_sw = sorted(f"{sid}:software" for sid in sw_ids)
    actual_sw = sorted(s.id for s in sw_catalog)
    if expected_sw != actual_sw:
        problems.append(f"Software smoke variants mismatch: expected {expected_sw}, catalog has {actual_sw}")

    if sorted(mobile_heads) != sorted(s.assembly_name for s in mobile_catalog):
        problems.append(f"Mobile heads mismatch: expected {sorted(mobile_heads)}, catalog has {sorted(s.assembly_name for s in mobile_catalog)}")

    m2a, m2a2 = CATALOG_BY_ID.get("M2a"), CATALOG_BY_ID.get("M2a2")
    if m2a is None or m2a2 is None or m2a.project == m2a2.project or m2a.selector == m2a2.selector:
        problems.append("M2a and M2a2 must both be present with distinct projects and selectors")

    for spec in CATALOG:
        if not (root / spec.project).is_file():
            problems.append(f"Sample project missing on disk: {spec.project}")
        for lib in spec.shared_libraries:
            if not (root / lib).is_file():
                problems.append(f"Shared library missing on disk for {spec.id}: {lib}")
    return problems


def audit_mobile_release_cleanup(root: Path = ROOT) -> MobileAuditReport:
    """Audit tools/aot-check-mobile.sh and the four mobile heads for concurrent publish hazards."""
    script = (root / "tools/aot-check-mobile.sh").read_text(encoding="utf-8")
    heads = tuple(parse_mobile_heads(root))
    hazards: list[str] = []

    if 'rm -rf "${dir:?}/bin/Release" "${dir:?}/obj/Release"' in script:
        clean_scope = "head-only (rm -rf ${dir}/bin/Release ${dir}/obj/Release)"
        hazards.append(
            "Head-only cleanup leaves transitive shared bin/Release and obj/Release directories "
            "(Ravia.Host.Android, Ravia.Host.iOS, Ravia, M*.Shared) mutable across concurrent publishes"
        )
    else:
        clean_scope = "unknown"
        hazards.append("Unrecognized cleanup pattern in tools/aot-check-mobile.sh; keep serial")

    ref_owners: dict[str, list[str]] = {}
    for head in heads:
        csproj = root / "samples" / head / f"{head}.csproj"
        if not csproj.is_file():
            continue
        for elem in ET.parse(csproj).iter():
            if elem.tag.endswith("ProjectReference") and "Include" in elem.attrib:
                target = (csproj.parent / elem.attrib["Include"].replace("\\", "/")).resolve()
                try:
                    rel = target.relative_to(root.resolve()).as_posix()
                except ValueError:
                    rel = target.as_posix()
                ref_owners.setdefault(rel, []).append(head)

    for rel, owners in sorted(ref_owners.items()):
        if len(owners) > 1:
            hazards.append(f"Shared Release project {rel} is built by multiple mobile heads: {', '.join(sorted(owners))}")
    if "-p:RaviaBuildAndroidNativeRust=true" in script:
        hazards.append("Android mobile publish invokes Cargo in-place under native/target/ (default and three flavors)")

    return MobileAuditReport(False, "serial", heads, clean_scope, tuple(hazards))


# --- Built-fixture build-key & SHA-256 digest resolution ---


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def compute_input_digest(root: Path, paths: tuple[str, ...]) -> str:
    root = Path(root).resolve()
    files: list[Path] = []
    for entry in paths:
        candidate = root / entry
        if candidate.is_file():
            files.append(candidate)
        elif candidate.is_dir():
            for folder, dirs, names in os.walk(candidate):
                dirs[:] = sorted(d for d in dirs if d not in ("bin", "obj", "target", ".git"))
                files.extend(Path(folder, name) for name in sorted(names))
    digest = hashlib.sha256()
    for path in sorted(set(files)):
        digest.update(f"{path.relative_to(root).as_posix()}\0{sha256_file(path)}\n".encode("utf-8"))
    return digest.hexdigest()


def compute_fixture_build_key(root: Path, key: FixtureKey, input_paths: tuple[str, ...]) -> str:
    inputs_hash = compute_input_digest(root, input_paths)
    return hashlib.sha256(f"{key.canonical_id()}\0{inputs_hash}".encode("utf-8")).hexdigest()


def write_fixture_record(
    record_path: Path, *, key: FixtureKey, build_key_digest: str,
    artifact_path: Path, artifact_configuration: str,
) -> dict:
    payload = {
        "name": key.name, "project": key.project, "configuration": key.configuration,
        "artifact_configuration": artifact_configuration, "framework": key.framework,
        "rid": key.rid, "native_mode": key.native_mode, "flavor": key.flavor,
        "canonical_key": key.canonical_id(), "build_key_digest": build_key_digest,
        "artifact_path": str(artifact_path), "artifact_sha256": sha256_file(artifact_path),
    }
    record_path.parent.mkdir(parents=True, exist_ok=True)
    draft = record_path.with_suffix(".tmp")
    draft.write_text(json.dumps(payload, indent=2, sort_keys=True), encoding="utf-8")
    os.replace(draft, record_path)
    return payload


def resolve_fixture(record_path: Path, *, expected_key: FixtureKey, expected_build_key_digest: str) -> dict:
    """Resolve a declared fixture strictly by exact build key, configuration, and artifact SHA-256."""
    if not record_path.is_file():
        raise FileNotFoundError(f"Declared fixture '{expected_key.name}' record is missing: {record_path}")
    record = json.loads(record_path.read_text(encoding="utf-8"))
    if record.get("name") != expected_key.name:
        raise ValueError(f"Fixture name mismatch: expected '{expected_key.name}', found '{record.get('name')}'")
    if record.get("configuration") != expected_key.configuration or record.get("artifact_configuration") != expected_key.configuration:
        raise ValueError(
            f"Fixture '{expected_key.name}' has the wrong configuration: expected {expected_key.configuration}, "
            f"record={record.get('configuration')} artifact={record.get('artifact_configuration')}"
        )
    if record.get("canonical_key") != expected_key.canonical_id():
        raise ValueError(f"Fixture '{expected_key.name}' build key mismatch: expected {expected_key.canonical_id()}, found {record.get('canonical_key')}")
    if record.get("build_key_digest") != expected_build_key_digest:
        raise ValueError(f"Fixture '{expected_key.name}' is stale: input digest changed (expected {expected_build_key_digest}, found {record.get('build_key_digest')})")
    artifact = Path(record["artifact_path"])
    if not artifact.is_file():
        raise FileNotFoundError(f"Fixture '{expected_key.name}' artifact is missing: {artifact}")
    actual_sha = sha256_file(artifact)
    if actual_sha != record.get("artifact_sha256"):
        raise ValueError(f"Fixture '{expected_key.name}' artifact SHA-256 mismatch: expected {record.get('artifact_sha256')}, found {actual_sha}")
    return record


# --- Artifact verification & per-app retry log merge ---


def verify_publish_artifact(publish_dir: Path, assembly_name: str, *, receipt_path: Path | None = None) -> dict:
    """Verify NativeAOT publish output: executable present, no managed .dll, no sidecar native lib."""
    publish_dir = Path(publish_dir)
    if not publish_dir.is_dir():
        raise FileNotFoundError(f"Publish directory does not exist: {publish_dir}")

    exe_name = f"{assembly_name}.exe" if sys.platform.startswith("win") else assembly_name
    binary = publish_dir / exe_name
    if not binary.is_file() or not os.access(binary, os.X_OK):
        raise ValueError(f"Expected NativeAOT executable was not produced or is not executable: {binary}")

    managed_dll = publish_dir / f"{assembly_name}.dll"
    if managed_dll.exists():
        raise ValueError(f"Publish directory contains managed {managed_dll.name}; project did not publish with PublishAot=true")

    for sidecar in SIDECAR_NATIVE_LIBS:
        if (publish_dir / sidecar).exists():
            raise ValueError(f"NativeAOT publish directory must not ship sidecar {sidecar}: {publish_dir}")

    info = {
        "assembly_name": assembly_name,
        "binary": str(binary),
        "size_bytes": binary.stat().st_size,
        "sha256": sha256_file(binary),
        "verified_at": time.time(),
    }
    if receipt_path is not None:
        receipt_path.parent.mkdir(parents=True, exist_ok=True)
        draft = receipt_path.with_suffix(".tmp")
        draft.write_text(json.dumps(info, indent=2, sort_keys=True), encoding="utf-8")
        os.replace(draft, receipt_path)
    return info


def merge_retry_logs(per_app_logs: dict[str, Path], summary_path: Path | None = None) -> list[str]:
    """Merge private per-app timing retry logs deterministically without any shared mutable log."""
    lines: list[str] = []
    for sample_id in sorted(per_app_logs):
        log_path = Path(per_app_logs[sample_id])
        if not log_path.is_file():
            continue
        for raw in log_path.read_text(encoding="utf-8").splitlines():
            if text := raw.strip():
                lines.append(f"[{sample_id}] {text}")
    if summary_path is not None:
        summary_path.parent.mkdir(parents=True, exist_ok=True)
        if lines:
            summary_path.write_text("\n".join(lines) + "\n", encoding="utf-8")
        elif summary_path.exists():
            summary_path.unlink()
    return lines


# --- Six-phase job graph builder (compatible with scheduler.py / jobs.py / reservations.py) ---


def select_desktop_samples(sample_ids: list[str] | tuple[str, ...]) -> list[SampleSpec]:
    selected: list[SampleSpec] = []
    seen: set[str] = set()
    for raw in sample_ids:
        sid = raw.strip()
        if sid in seen:
            continue
        spec = CATALOG_BY_ID.get(sid)
        if spec is None or spec.platform != "desktop" or spec.variant == "software":
            valid = [s.id for s in CATALOG if s.platform == "desktop" and s.variant != "software"]
            raise ValueError(f"Unknown desktop NativeAOT sample '{sid}'. Expected one of: {', '.join(valid)}")
        seen.add(sid)
        selected.append(spec)
    if not selected:
        raise ValueError("At least one desktop sample ID must be selected")
    return selected


def _project_source_inputs(root: Path, csproj_rel: str) -> tuple[str, ...]:
    proj_dir = (root / csproj_rel).parent
    if not proj_dir.is_dir():
        return (csproj_rel,)
    found: list[str] = []
    for folder, dirs, names in os.walk(proj_dir):
        dirs[:] = sorted(d for d in dirs if d not in ("bin", "obj", "target", ".git"))
        for name in sorted(names):
            if not name.startswith("."):
                found.append(Path(folder, name).relative_to(root).as_posix())
    return tuple(found) if found else (csproj_rel,)


def _condition_active_for_release(cond: str, rid: str) -> bool:
    if not cond or not cond.strip():
        return True
    if "'$(Configuration)' == 'Debug'" in cond or "'$(Configuration)'=='Debug'" in cond:
        return False
    if "IsOSPlatform('OSX')" in cond:
        return rid.startswith("osx")
    if "IsOSPlatform('Windows')" in cond:
        return rid.startswith("win")
    if "IsOSPlatform('Linux')" in cond:
        return rid.startswith("linux")
    return True


def _direct_release_refs(root: Path, csproj_rel: str, rid: str) -> list[str]:
    path = root / csproj_rel
    if not path.is_file():
        return []
    import xml.etree.ElementTree as ET
    try:
        xml_root = ET.parse(path).getroot()
    except ET.ParseError:
        return []
    proj_dir = Path(csproj_rel).parent.as_posix()
    found: list[str] = []
    for ig in xml_root.findall(".//ItemGroup"):
        ig_cond = ig.attrib.get("Condition", "")
        if not _condition_active_for_release(ig_cond, rid):
            continue
        for pr in ig.findall("ProjectReference"):
            pr_cond = pr.attrib.get("Condition", "")
            if not _condition_active_for_release(pr_cond, rid):
                continue
            inc = (pr.attrib.get("Include") or "").replace("\\", "/").strip()
            if not inc or "$" in inc:
                continue
            rel = os.path.normpath(f"{proj_dir}/{inc}").replace("\\", "/")
            if rel.endswith(".csproj") and not rel.startswith("..") and (root / rel).is_file():
                found.append(rel)
    return sorted(set(found))


def _sample_release_closure(root: Path, spec: SampleSpec, rid: str) -> tuple[list[str], list[str]]:
    """Return (direct_refs, full_transitive_closure) for a sample's Release build (M6/M12)."""
    direct = sorted({
        *_direct_release_refs(root, spec.project, rid),
        *spec.shared_libraries,
    } - {spec.project})
    closure: set[str] = set(direct)
    stack = list(direct)
    while stack:
        cur = stack.pop()
        for nxt in _direct_release_refs(root, cur, rid):
            if nxt != spec.project and nxt not in closure:
                closure.add(nxt)
                stack.append(nxt)
    return direct, sorted(closure)


def _stamp_cmd(body: str, stamp_path: str) -> tuple[str, ...]:
    # Run body inside a subshell under `set -e` so even an `&&` chain exiting non-zero aborts before stamping (H1).
    return ("/bin/sh", "-c", f'set -e; ( set -e; {body} ); mkdir -p "$(dirname "{stamp_path}")"; printf "%s\\n" ok > "{stamp_path}"')


def build_desktop_pilot_jobs(
    sample_ids: list[str] | tuple[str, ...],
    *,
    root: Path = ROOT,
    run_rel_dir: str = "artifacts/sample-pilot",
    rid: str | None = None,
    publish_mode: str = "isolated",
    skip_native_build: bool = False,
    pause_seconds: float = 5.0,
    max_publishers: int = MAX_PUBLISHERS,
) -> tuple[list[model.Job], dict[str, Path]]:
    """Build separated six-phase jobs.Job definitions for selected desktop samples.

    Phases per flavor:
      sample.native.<flavor>   (once per flavor)
      sample.<id>.restore      (restores with -p:Configuration=Release -r <rid> so PublishAot ILCompiler packs restore)
      sample.shared.build      (once after all restores; builds shared managed libs in Release with --no-restore)
      sample.<id>.build        (managed Release compile with --no-restore --no-dependencies)
      sample.<id>.publish      (per-app NativeAOT ILC + link; isolated or serial, capped at <= 2 publishers)
      sample.<id>.verify       (executable present, no managed .dll, no sidecar native lib)
      sample.<id>.warmup       (exclusive host + display: --warmup-shader-cache)
      sample.<id>.smoke        (exclusive host + display: smoke.py with private per-app retry log)
      sample.<id>.smoke.software (for M14/M16: exclusive host software renderer smoke)
    """
    if publish_mode not in ("isolated", "serial"):
        raise ValueError(f"Unsupported publish_mode: {publish_mode!r}")
    if max_publishers < 1 or max_publishers > MAX_PUBLISHERS:
        raise ValueError(f"max_publishers must be in 1..{MAX_PUBLISHERS}, got {max_publishers}")

    root = Path(root).resolve()
    samples = select_desktop_samples(sample_ids)
    eff_rid = rid or host_rid()
    jobs_list: list[model.Job] = []
    retry_logs: dict[str, Path] = {}
    native_jobs: dict[str, str] = {}
    restore_jobs: dict[str, list[str]] = {}
    flavors = sorted({s.native_flavor for s in samples})

    # 1. Shared native release prerequisite (once per flavor).
    if not skip_native_build:
        for flavor in flavors:
            jid = f"sample.native.{flavor}"
            native_jobs[flavor] = jid
            out_dir = "native/target/three/release" if flavor == "three" else "native/target/release"
            extra = ("--extra-args", "--features three") if flavor == "three" else ()
            env_prefix = ("env", "RAVIA_CARGO_TARGET_DIR=native/target/three") if flavor == "three" else ()
            cmd = (*env_prefix, "bash", "tools/ravia-cargo-build.sh", "--manifest", "native/Cargo.toml",
                   "--package", "ravia_native", "--lib-name", "ravia_native", "--target-os", "desktop",
                   "--profile", "release", "--crate-type", "both", *extra)
            native_inputs = (
                "native/Cargo.toml",
                "native/Cargo.lock",
                "native/ravia_native",
                "native/ravia_frame",
                "native/ravia_geometry",
                "native/ravia_layout",
                "native/ravia_text",
                "native/ravia_images",
                "native/third_party",
                *(("native/ravia_three",) if flavor == "three" else ()),
            )
            target_root = "native/target/three" if flavor == "three" else "native/target"
            jobs_list.append(model.Job(
                id=jid, kind="build", command=cmd,
                inputs=native_inputs,
                configuration=model.Configuration("native/Cargo.toml", "Release", None, eff_rid, (flavor,), "Source"),
                evidence=model.Evidence("exit code"), timeout=900.0, cleanup_owner="sample-pilot",
                outputs=(out_dir,),
                resources=model.Resources(
                    cores=2, memory_mb=2048, nested_workers=2,
                    writes=(target_root,), shared_writers=(target_root,),
                ),
                job_class="sample.native", estimate=45.0,
            ))

    # Compute each sample's active Release project-reference closure from its real .csproj (M6/M12).
    sample_closures: dict[str, tuple[list[str], list[str]]] = {}
    for spec in samples:
        direct_refs, full_closure = _sample_release_closure(root, spec, eff_rid)
        sample_closures[spec.id] = (direct_refs, full_closure)

    # 2. Per-app Release+RID restore (must pass -p:Configuration=Release so PublishAot restores ILCompiler!).
    for spec in samples:
        sid, sample_dir = spec.id, Path(spec.project).parent.as_posix()
        restore_id = f"sample.{sid}.restore"
        restore_jobs.setdefault(spec.native_flavor, []).append(restore_id)
        restore_stamp = f"{run_rel_dir}/stamps/{sid}.restore"
        sample_obj = f"{sample_dir}/obj"
        _, full_closure = sample_closures[sid]
        shared_objs = tuple(sorted({
            *(f"{Path(lib).parent.as_posix()}/obj" for lib in full_closure),
            "tools/Ravia.Analyzers/obj",
            *(("src/Ravia.Compiler/obj",) if "Ravia.Compiler" in spec.generated_code else ()),
        }))
        root_build_inputs = tuple(
            p for p in ("Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props")
            if (root / p).is_file()
        )
        jobs_list.append(model.Job(
            id=restore_id, kind="build",
            command=_stamp_cmd(f'dotnet restore "{spec.project}" -r "{eff_rid}" -p:Configuration=Release --disable-parallel', restore_stamp),
            inputs=(spec.project, *root_build_inputs),
            configuration=model.Configuration(f"{spec.project}#restore", "Release", spec.target_framework, eff_rid, (spec.native_flavor,), "Source"),
            evidence=model.Evidence("exit code"), timeout=300.0, cleanup_owner="sample-pilot",
            outputs=(restore_stamp,),
            resources=model.Resources(cores=1, memory_mb=512, nested_workers=1,
                                      writes=(sample_obj, *shared_objs), shared_writers=(sample_obj, *shared_objs)),
            job_class="sample.restore", estimate=5.0,
        ))

    # 3. Unified shared managed library Release build (once after ALL restores; managed DLLs are flavor-independent,
    #    since RaviaExcludeDesktopNativeLib=true strips native compilation and prevents cross-flavor read/write conflicts: M14).
    all_restore_jobs = [rid_job for flavor in flavors for rid_job in restore_jobs.get(flavor, ())]
    seed_libs = sorted({
        *(lib for s in samples for lib in sample_closures[s.id][0]),
        *(("src/Ravia.Compiler/Ravia.Compiler.csproj",) if any("Ravia.Compiler" in s.generated_code for s in samples) else ()),
        "tools/Ravia.Analyzers/Ravia.Analyzers.csproj",
    })
    shared_libs = sorted({
        *seed_libs,
        *(lib for s in samples for lib in sample_closures[s.id][1]),
    })
    shared_build_id = "sample.shared.build"
    shared_out = f"{run_rel_dir}/shared.stamp"
    # Join with `; ` (never `&&`) so `set -e` stops immediately on any failing library build (H1).
    build_script = "; ".join(
        f'dotnet build "{lib}" -c Release --no-restore -nr:false -p:RaviaExcludeDesktopNativeLib=true'
        for lib in seed_libs
    )
    shared_inputs = tuple(sorted({
        *(Path(lib).parent.as_posix() for lib in shared_libs),
        *(p for p in ("Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props") if (root / p).is_file()),
    }))
    shared_writes = tuple(sorted({
        *(f"{Path(lib).parent.as_posix()}/bin" for lib in shared_libs),
        *(f"{Path(lib).parent.as_posix()}/obj" for lib in shared_libs),
    }))
    jobs_list.append(model.Job(
        id=shared_build_id, kind="build", command=_stamp_cmd(build_script, shared_out),
        inputs=shared_inputs,
        configuration=model.Configuration("shared-libs", "Release", "net11.0", eff_rid, tuple(flavors), "Source"),
        evidence=model.Evidence("exit code"), timeout=600.0, cleanup_owner="sample-pilot",
        depends=tuple(all_restore_jobs), outputs=(shared_out,),
        resources=model.Resources(cores=2, memory_mb=1536, nested_workers=1, writes=shared_writes, shared_writers=shared_writes),
        job_class="sample.shared-build", estimate=20.0,
    ))

    # 4. Per-app build -> publish -> verify -> warmup -> smoke (+ software smoke).
    serial_lock = f"{run_rel_dir}/serial-publish.lock"
    for spec in samples:
        sid, sample_dir = spec.id, Path(spec.project).parent.as_posix()
        sources = _project_source_inputs(root, spec.project)
        pub_dir = f"{run_rel_dir}/publish/{sid}"
        receipt_rel = f"{run_rel_dir}/receipts/{sid}{RECEIPT_NAME}"
        retry_rel = f"{run_rel_dir}/retries/{sid}.retries.txt"
        retry_logs[sid] = Path(retry_rel)
        sample_obj, sample_bin = f"{sample_dir}/obj", f"{sample_dir}/bin"
        restore_id, build_id, publish_id = f"sample.{sid}.restore", f"sample.{sid}.build", f"sample.{sid}.publish"
        verify_id, warmup_id, smoke_id = f"sample.{sid}.verify", f"sample.{sid}.warmup", f"sample.{sid}.smoke"
        restore_stamp, build_stamp = f"{run_rel_dir}/stamps/{sid}.restore", f"{run_rel_dir}/stamps/{sid}.build"
        shared_dep, native_dep = shared_build_id, native_jobs.get(spec.native_flavor)

        # Phase 2: build (managed Release compile with matching RID, no native rebuild)
        jobs_list.append(model.Job(
            id=build_id, kind="build",
            command=_stamp_cmd(
                f'dotnet build "{spec.project}" -c Release -r "{eff_rid}" --no-restore --no-dependencies -nr:false -p:RaviaExcludeDesktopNativeLib=true',
                build_stamp,
            ),
            inputs=(*sources, restore_stamp),
            configuration=model.Configuration(f"{spec.project}#build", "Release", spec.target_framework, eff_rid, (spec.native_flavor,), "Source"),
            evidence=model.Evidence("exit code"), timeout=300.0, cleanup_owner="sample-pilot",
            depends=(restore_id, shared_dep), outputs=(build_stamp,),
            resources=model.Resources(cores=1, memory_mb=768, nested_workers=1,
                                      writes=(sample_obj, sample_bin), shared_writers=(sample_obj, sample_bin)),
            job_class="sample.build", estimate=8.0,
        ))

        # Phase 3: publish (per-app NativeAOT ILC + link)
        effective_serial = (publish_mode == "serial") or (spec.publish_concurrency != "isolated")
        pub_writes = sorted({
            sample_obj,
            sample_bin,
            *((serial_lock,) if effective_serial else ()),
            *(("samples/Ravia.Samples.M6b/rust/target",) if spec.bindgen and (root / "samples/Ravia.Samples.M6b/rust").is_dir() else ()),
        })
        # Shared native + shared managed libraries are already built by upstream phases, so isolated-capable
        # apps must not re-enter Ravia.Native.SourceBuild.proj or rewrite shared src/ bin/obj during publish
        # in either serial or concurrent mode (keeps serial vs bounded2 apples-to-apples and stale-free).
        extra_props = (
            "-p:BuildProjectReferences=false -p:RaviaExcludeDesktopNativeLib=true"
            if spec.publish_concurrency == "isolated"
            else "-p:RaviaExcludeDesktopNativeLib=true"
        )
        pub_cfg = model.Configuration(
            spec.project, "Release", spec.target_framework, eff_rid, (spec.native_flavor,), "Source",
            (("publish_mode", "serial" if effective_serial else "isolated"),), "published",
        )
        jobs_list.append(model.Job(
            id=publish_id, kind="fixture",
            command=("/bin/sh", "-c",
                     f'set -e; rm -rf "{pub_dir}"; '
                     f'dotnet publish "{spec.project}" -c Release -r "{eff_rid}" --no-restore -nr:false {extra_props} -o "{pub_dir}"'),
            inputs=(*sources, build_stamp), configuration=pub_cfg,
            evidence=model.Evidence("exit code"), timeout=600.0, cleanup_owner="sample-pilot",
            depends=(build_id, *((native_dep,) if native_dep else ())), outputs=(pub_dir,),
            resources=model.Resources(cores=2, memory_mb=2048, nested_workers=2,
                                      writes=tuple(pub_writes), shared_writers=tuple(pub_writes)),
            job_class="sample.publish.serial" if effective_serial else "sample.publish", estimate=25.0,
        ))

        # Phase 4: verify artifact
        jobs_list.append(model.Job(
            id=verify_id, kind="report",
            command=(sys.executable, "-B", "tools/validation/sample_pilot.py", "verify-artifact",
                     "--app", spec.assembly_name, "--publish-dir", pub_dir, "--receipt", receipt_rel),
            inputs=(pub_dir,), configuration=pub_cfg, evidence=model.Evidence("exit code"),
            timeout=60.0, cleanup_owner="sample-pilot", depends=(publish_id,), outputs=(receipt_rel,),
            resources=model.Resources(cores=1, memory_mb=128, nested_workers=0),
            job_class="sample.verify", estimate=1.0,
        ))

        # Phase 5: warmup (--warmup-shader-cache on exclusive quiet host)
        bin_rel = f"{pub_dir}/{spec.assembly_name}"
        warmup_stamp = f"{run_rel_dir}/stamps/{sid}.warmup"
        jobs_list.append(model.Job(
            id=warmup_id, kind="report",
            command=_stamp_cmd(f'"./{bin_rel}" --warmup-shader-cache', warmup_stamp),
            inputs=(pub_dir, receipt_rel), configuration=pub_cfg, evidence=model.Evidence("exit code"),
            timeout=120.0, cleanup_owner="sample-pilot", depends=(verify_id,), outputs=(warmup_stamp,),
            resources=model.Resources(cores=1, memory_mb=512, nested_workers=0, devices=("display",), host="exclusive"),
            job_class="sample.warmup", estimate=3.0,
        ))

        # Phase 6: timed smoke (exclusive quiet host, private per-app retry log)
        smoke_stamp = f"{run_rel_dir}/stamps/{sid}.smoke"
        jobs_list.append(model.Job(
            id=smoke_id, kind="report",
            command=_stamp_cmd(
                f'"{sys.executable}" -B tools/validation/smoke.py --notes "{retry_rel}" --pause "{pause_seconds}" -- "./{bin_rel}" --smoke-check',
                smoke_stamp,
            ),
            inputs=(pub_dir, warmup_stamp), configuration=pub_cfg, evidence=model.Evidence("exit code"),
            timeout=180.0, cleanup_owner="sample-pilot", depends=(warmup_id,), outputs=(smoke_stamp,),
            resources=model.Resources(cores=1, memory_mb=512, nested_workers=0, writes=(retry_rel,), devices=("display",), host="exclusive"),
            job_class="sample.smoke", estimate=6.0,
        ))

        # Preserve M14/M16 software smoke variant on exclusive host after GPU smoke.
        if spec.software_smoke:
            sw_id, sw_stamp = f"sample.{sid}.smoke.software", f"{run_rel_dir}/stamps/{sid}.smoke.software"
            jobs_list.append(model.Job(
                id=sw_id, kind="report",
                command=_stamp_cmd(f'RAVIA_NO_ERROR_DIALOG=1 "./{bin_rel}" --renderer=software --tab=shared --smoke-check', sw_stamp),
                inputs=(pub_dir, smoke_stamp), configuration=pub_cfg, evidence=model.Evidence("exit code"),
                timeout=180.0, cleanup_owner="sample-pilot", depends=(smoke_id,), outputs=(sw_stamp,),
                resources=model.Resources(cores=1, memory_mb=512, nested_workers=0, devices=("display",), host="exclusive"),
                job_class="sample.smoke", estimate=6.0,
            ))

    return jobs_list, retry_logs


def run_pilot(
    sample_ids: list[str] | tuple[str, ...],
    *,
    root: Path = ROOT,
    workers: int = 1,
    proven_publish: bool = False,
    publish_mode: str = "serial",
    skip_native_build: bool = False,
    keep_publish: bool = False,
    pause_seconds: float = 5.0,
    run_rel_dir: str = "artifacts/sample-pilot",
    reservations_dir: Path | None = None,
) -> dict:
    """Execute selected desktop samples through live_schedule.submit_jobs with bounded resources and private retry logs."""
    import live_schedule

    root = Path(root).resolve()
    capped_workers = min(max(1, workers), MAX_PUBLISHERS)
    jobs_list, retry_logs = build_desktop_pilot_jobs(
        sample_ids, root=root, run_rel_dir=run_rel_dir, publish_mode=publish_mode,
        skip_native_build=skip_native_build, pause_seconds=pause_seconds, max_publishers=capped_workers,
    )
    run_abs = root / run_rel_dir
    run_abs.mkdir(parents=True, exist_ok=True)
    # Remove prior retry logs, stamps, and receipts so stale notes never bleed into this run (M7).
    for stale_sub in ("retries", "stamps", "receipts"):
        shutil.rmtree(run_abs / stale_sub, ignore_errors=True)
    merged_file = run_abs / "merged-retries.txt"
    if merged_file.exists():
        merged_file.unlink()
    proven = ("sample.publish", "sample.verify") if (proven_publish and publish_mode == "isolated" and capped_workers > 1) else ("sample.verify",)
    limits = model.Limits(workers=capped_workers, cores=max(2, capped_workers * 2),
                          memory_mb=max(2048, capped_workers * 2048), nested_workers=max(2, capped_workers * 2))

    def _cleanup_pilot() -> None:
        if not keep_publish:
            shutil.rmtree(run_abs / "publish", ignore_errors=True)

    env = {**os.environ, "MSBUILDDISABLENODEREUSE": "1"}
    began = time.monotonic()
    report = live_schedule.submit_jobs(
        root, jobs_list, limits=limits, proven=proven,
        cleanups={"sample-pilot": _cleanup_pilot},
        reserve_dir=reservations_dir, env=env,
    )
    merged_retries = merge_retry_logs({sid: root / rel for sid, rel in retry_logs.items()}, run_abs / "merged-retries.txt")
    # macOS ru_maxrss is in bytes; Linux ru_maxrss is in KiB.
    ru_maxrss = resource.getrusage(resource.RUSAGE_CHILDREN).ru_maxrss
    peak_rss_mb = round(ru_maxrss / (1024 * 1024) if sys.platform == "darwin" else ru_maxrss / 1024, 1)
    report["pilot"] = {
        "samples": list(sample_ids), "workers": capped_workers, "publish_mode": publish_mode,
        "proven": list(proven), "wall_seconds": round(time.monotonic() - began, 3),
        "peak_child_rss_mb": report.get("peak_memory_mb", peak_rss_mb),
        "retries": merged_retries, "overlaps": [sorted(pair) for pair in scheduler.overlaps(report)],
    }
    return report


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="cmd", required=True)
    sub.add_parser("inventory", help="Reconcile full sample catalog and mobile cleanup audit")

    p_plan = sub.add_parser("plan", help="Print separated six-phase job plan for selected desktop samples")
    p_plan.add_argument("--samples", nargs="+", default=list(PILOT_APPS))
    p_plan.add_argument("--publish-mode", choices=("isolated", "serial"), default="isolated")
    p_plan.add_argument("--skip-native-build", action="store_true")

    p_verify = sub.add_parser("verify-artifact", help="Verify one published NativeAOT desktop executable")
    p_verify.add_argument("--app", required=True)
    p_verify.add_argument("--publish-dir", required=True)
    p_verify.add_argument("--receipt")

    p_run = sub.add_parser("run", help="Run selected desktop samples via scheduler.py")
    p_run.add_argument("--samples", nargs="+", default=list(PILOT_APPS))
    p_run.add_argument("--workers", type=int, default=1)
    p_run.add_argument("--proven-publish", action="store_true")
    p_run.add_argument("--publish-mode", choices=("isolated", "serial"), default="serial")
    p_run.add_argument("--skip-native-build", action="store_true")
    p_run.add_argument("--keep-publish", action="store_true")
    p_run.add_argument("--pause", type=float, default=5.0)
    p_run.add_argument("--run-dir", default="artifacts/sample-pilot")
    p_run.add_argument("--report")

    args = parser.parse_args(argv)
    if args.cmd == "inventory":
        problems = reconcile_inventory(ROOT)
        out = {
            "ok": not problems, "problems": problems,
            "counts": {
                "total": len(CATALOG),
                "desktop_aot": sum(1 for s in CATALOG if s.platform == "desktop" and s.variant != "software"),
                "desktop_software": sum(1 for s in CATALOG if s.platform == "desktop" and s.variant == "software"),
                "mobile_aot": sum(1 for s in CATALOG if s.platform in ("android", "ios")),
            },
            "mobile_audit": asdict(audit_mobile_release_cleanup(ROOT)),
            "samples": [asdict(s) for s in CATALOG],
        }
        print(json.dumps(out, indent=2))
        return 0 if not problems else 1

    if args.cmd == "plan":
        jobs_list, retry_logs = build_desktop_pilot_jobs(
            args.samples, publish_mode=args.publish_mode, skip_native_build=args.skip_native_build,
        )
        limits = model.Limits(workers=MAX_PUBLISHERS, cores=4, memory_mb=4096, nested_workers=4)
        problems = model.validate(jobs_list, limits, {"sample-pilot"}, root=ROOT)
        print(json.dumps({
            "ok": not problems, "problems": problems, "samples": args.samples, "publish_mode": args.publish_mode,
            "job_ids": [j.id for j in jobs_list], "retry_logs": {k: str(v) for k, v in retry_logs.items()},
            "jobs": [{"id": j.id, "kind": j.kind, "depends": list(j.depends), "outputs": list(j.outputs),
                      "job_class": j.job_class, "host": j.resources.host if j.resources else "exclusive",
                      "devices": list(j.resources.devices) if j.resources else []} for j in jobs_list],
        }, indent=2))
        return 0 if not problems else 1

    if args.cmd == "verify-artifact":
        print(json.dumps(verify_publish_artifact(Path(args.publish_dir), args.app, receipt_path=Path(args.receipt) if args.receipt else None), indent=2))
        return 0

    if args.cmd == "run":
        import live_schedule
        try:
            live_schedule.require_worktree_lock(ROOT, "sample_pilot run")
        except PermissionError as exc:
            print(str(exc), file=sys.stderr)
            return 1
        report = run_pilot(
            args.samples, root=ROOT, workers=args.workers, proven_publish=args.proven_publish,
            publish_mode=args.publish_mode, skip_native_build=args.skip_native_build,
            keep_publish=args.keep_publish, pause_seconds=args.pause, run_rel_dir=args.run_dir,
        )
        if args.report:
            rp = Path(args.report)
            rp.parent.mkdir(parents=True, exist_ok=True)
            rp.write_text(json.dumps(live_schedule.serialize_report(report), indent=2, default=str), encoding="utf-8")
        print(json.dumps(report["pilot"], indent=2))
        return 0 if report["outcome"] == "passed" else 1

    return 2


if __name__ == "__main__":
    sys.exit(main())
