"""Shared specs and verification helpers for AndroidHostConsumers/verify.py."""
from __future__ import annotations

from dataclasses import dataclass
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import xml.etree.ElementTree as ET
import zipfile

FIXTURES = Path(__file__).resolve().parent
ROOT = FIXTURES.parents[1]
HOST = "Ravia.Host.Android"
CORE = HOST + ".Core"
VIDEO = "Ravia.Video"
VIDEO_ADAPTER = VIDEO + ".Android"
APP = "Ravia.App"
NATIVE = "Ravia.Native.android-arm64"
SUPPORT = {CORE, VIDEO_ADAPTER}
ANDROID_SDK = Path(os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT") or Path.home() / "Library/Android/sdk")
COMMON = ["-nr:false", "-p:NuGetAudit=false", "-p:Configuration=Release", "-p:TrimmerSingleWarn=false"]
ANDROID_TFM_RE = re.compile(r"net11\.0-android(?:[0-9]+(?:\.[0-9]+)?)?")


@dataclass(frozen=True)
class AdapterSpec:
    key: str
    slug: str
    define: str
    portable: str
    package: str
    lean_project: str
    pack_flag: str
    aar_name: str | None
    has_targets: bool
    allows_androidx: bool
    dex_marker: bytes
    extra_deps: tuple[str, ...] = ()


ADAPTERS: tuple[AdapterSpec, ...] = (
    AdapterSpec("Audio", "audio", "AUDIO", "Ravia.Audio", "Ravia.Audio.Android",
                "LeanAudio", "RaviaPackAudioNative", None, False, False,
                b"Ldev/raviaui/audio/RaviaMediaPlaybackService;"),
    AdapterSpec("Billing", "billing", "BILLING", "Ravia.Billing", "Ravia.Billing.Android",
                "LeanBilling", "RaviaPackBillingNative", "ravia-billing-android-release.aar", True, False,
                b"Ldev/raviaui/billing/RaviaBillingFacade;"),
    AdapterSpec("Camera", "camera", "CAMERA", "Ravia.Camera", "Ravia.Camera.Android",
                "LeanCamera", "RaviaPackCameraNative", "ravia-camera-android-release.aar", True, False,
                b"Ldev/raviaui/camera/RaviaCameraFacade;"),
    AdapterSpec("PushNotifications", "push", "PUSHNOTIFICATIONS", "Ravia.PushNotifications",
                "Ravia.PushNotifications.Android", "LeanPushNotifications", "RaviaPackPushNotificationsNative",
                "ravia-push-android-release.aar", True, False,
                b"Ldev/raviaui/push/RaviaPushFacade;"),
    AdapterSpec("WebView", "webview", "WEBVIEW", "Ravia.WebView", "Ravia.WebView.Android",
                "LeanWebView", "RaviaPackWebViewNative", None, False, True,
                b"Landroidx/webkit/WebViewCompat;", ("Xamarin.AndroidX.WebKit",)),
)
ALL_ADAPTER_PACKAGES = frozenset(spec.package for spec in ADAPTERS)
ALL_ADAPTER_PORTABLES = frozenset(spec.portable for spec in ADAPTERS)


def require(condition, reason):
    if not condition:
        raise RuntimeError(reason)


def run(*cmd, env=None):
    print("+", *cmd, flush=True)
    subprocess.run(cmd, check=True, env=env, cwd=ROOT)


def run_capture(*cmd, env=None):
    print("+", *cmd, flush=True)
    return subprocess.run(cmd, check=False, env=env, cwd=ROOT, capture_output=True, text=True)


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def repo_version():
    version = ET.parse(ROOT / "Directory.Build.props").findtext(".//Version")
    require(version, "Missing <Version> in Directory.Build.props")
    return version.strip()


def copy_project(work, name, *, dest_name=None):
    target_dir = work / (dest_name or name)
    shutil.copytree(FIXTURES / name, target_dir, ignore=shutil.ignore_patterns("obj", "bin"))
    return target_dir / (name + ".csproj")


def copy_adapter_project(work, spec: AdapterSpec):
    slot = work / f"adapter-{spec.slug}"
    slot.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(FIXTURES / "Adapters/AdapterCommon.props", slot / "AdapterCommon.props")
    target = slot / spec.key
    shutil.copytree(FIXTURES / "Adapters" / spec.key, target, ignore=shutil.ignore_patterns("obj", "bin"))
    return target / f"{spec.lean_project}.csproj"


def evaluated_project_references(project, *extra_args):
    output = subprocess.check_output([
        "dotnet", "msbuild", project, *COMMON, *extra_args,
        "-t:IncludeTransitiveProjectReferences", "-getItem:ProjectReference",
    ], cwd=ROOT)
    return json.loads(output)["Items"]["ProjectReference"]


def evaluated_compile_items(project, *extra_args):
    output = subprocess.check_output([
        "dotnet", "msbuild", project, *COMMON, *extra_args, "-getItem:Compile",
    ], cwd=ROOT)
    items = json.loads(output)["Items"]["Compile"]
    return [item.get("FullPath") or item.get("Identity", "") for item in items if item.get("FullPath") or item.get("Identity")]


def compile_audit_args(project_dir: Path) -> tuple[str, str]:
    """MSBuild arguments that record actual @(Compile) items at CoreCompile during publish (M5)."""
    audit_dir = project_dir.resolve() / "compile-audit"
    if audit_dir.exists():
        shutil.rmtree(audit_dir)
    audit_dir.mkdir(parents=True, exist_ok=True)
    targets = (FIXTURES / "RecordCompileInputs.targets").resolve()
    require(targets.is_file(), f"Missing compile audit targets file: {targets}")
    return (
        f"-p:CustomAfterMicrosoftCommonTargets={targets}",
        f"-p:RaviaCompileAuditDir={audit_dir}",
    )


def read_compile_audit_inputs(project_dir: Path, project_name: str) -> list[str]:
    """Read deduplicated CoreCompile inputs captured during publish for `project_name` (M5)."""
    audit_file = project_dir.resolve() / "compile-audit" / f"{project_name}.compile.txt"
    require(audit_file.is_file(),
            f"Missing CoreCompile audit file for {project_name}: {audit_file}")
    lines = list(dict.fromkeys(
        line.strip() for line in audit_file.read_text(encoding="utf-8").splitlines() if line.strip()
    ))
    require(lines, f"CoreCompile audit file for {project_name} is empty: {audit_file}")
    return lines


def check_compile_input_paths(label, paths, *, probe_dir: Path, repo_root: Path, allowed_src_projects=(),
                              allowed_shared_links=()):
    """Verify every C# Compile input resolves inside the project dir, an allowed src root, or SDK/NuGet packs."""
    probe_resolved = probe_dir.resolve()
    repo_resolved = repo_root.resolve()
    allowed_roots = [probe_resolved] + [(repo_resolved / "src" / name).resolve() for name in allowed_src_projects]
    allowed_files = {(repo_resolved / rel).resolve() for rel in allowed_shared_links}
    nuget_root = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget/packages")).resolve()
    sdk_roots = [nuget_root]
    for env_key in ("DOTNET_ROOT", "DOTNET_HOST_PATH"):
        raw_env = os.environ.get(env_key, "").strip()
        if raw_env:
            p_env = Path(raw_env).resolve()
            sdk_roots.append(p_env.parent if p_env.is_file() else p_env)
    for std_dir in (Path("/usr/local/share/dotnet"), Path("/usr/share/dotnet"), Path.home() / ".dotnet"):
        if std_dir.exists():
            sdk_roots.append(std_dir.resolve())

    bad = []
    for raw in paths:
        if not raw or not raw.strip():
            continue
        p = Path(raw.strip())
        resolved = p.resolve() if p.is_absolute() else (probe_resolved / p).resolve()
        if resolved in allowed_files or any(resolved == root or root in resolved.parents for root in allowed_roots):
            continue
        if any(resolved == root or root in resolved.parents for root in sdk_roots):
            continue
        try:
            bad.append(resolved.relative_to(repo_resolved).as_posix())
        except ValueError:
            bad.append(resolved.as_posix())
    require(not bad, f"{label} compile inputs include forbidden source link(s): {sorted(set(bad))}")


def verify_feed_sha256_manifest(feed: Path, manifest_path: Path):
    """Verify every .nupkg in `feed` matches its frozen SHA-256 entry in `manifest_path`."""
    require(manifest_path.is_file(), f"Missing frozen feed checksum manifest: {manifest_path}")
    expected = {}
    for line in manifest_path.read_text(encoding="utf-8").splitlines():
        line = line.strip()
        if not line:
            continue
        parts = line.split()
        require(len(parts) >= 2 and len(parts[0]) == 64, f"Malformed checksum line in {manifest_path}: {line!r}")
        expected[Path(parts[-1]).name] = parts[0].lower()
    actual_pkgs = sorted(p for p in feed.glob("*.nupkg") if p.is_file())
    require(actual_pkgs, f"No .nupkg files found in reference feed {feed}")
    for pkg in actual_pkgs:
        want = expected.get(pkg.name)
        require(want is not None, f"Unlisted .nupkg in reference feed {feed}: {pkg.name}")
        got = hashlib.sha256(pkg.read_bytes()).hexdigest().lower()
        require(got == want, f"Reference feed digest mismatch for {pkg}: expected {want}, got {got}")
    missing = sorted(name for name in expected if name.endswith(".nupkg") and not (feed / name).is_file())
    require(not missing, f"Reference feed {feed} missing manifest package(s): {missing}")


def write_isolated_nuget_config(work: Path, feed: Path) -> tuple[Path, Path, dict[str, str]]:
    cache = work / "packages"
    external = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget/packages")).resolve()
    config = ET.fromstring("""
    <configuration>
      <packageSources><clear /></packageSources>
      <packageSourceMapping>
        <clear />
        <packageSource key="candidate"><package pattern="Ravia"/><package pattern="Ravia.*"/></packageSource>
        <packageSource key="external"><package pattern="*"/></packageSource>
      </packageSourceMapping>
    </configuration>""")
    for key, path in (("candidate", feed), ("external", external)):
        ET.SubElement(config.find("packageSources"), "add", key=key, value=str(path))
    cfg_path = work / "NuGet.Config"
    ET.ElementTree(config).write(cfg_path)
    env = dict(os.environ, NUGET_PACKAGES=str(cache))
    return cfg_path, cache, env


def verify_publish(project, *, banned_assemblies=(), banned_tokens=(), required_dex=(), forbidden_dex=()):
    output = project.parent / "bin/Release/net11.0-android/publish"
    packages = [p for p in output.glob("*-Signed.*") if p.suffix in (".apk", ".aab")]
    require({p.suffix for p in packages} == {".apk", ".aab"}, f"Missing signed APK or AAB in {output}")
    app_lib = f"/lib{project.stem}.so"
    for path in packages:
        run("bash", ROOT / "tools/aot-check-mobile.sh", "--verify-apk", path, "--app", project.stem)
        with zipfile.ZipFile(path) as archive:
            names = archive.namelist()
            require(sum(n.endswith("/libravia_native.so") for n in names) == 1, f"Engine count in {path}")
            if banned_assemblies:
                for name in names:
                    require(Path(name).stem not in banned_assemblies, f"Unexpected asset {name} in {path}")
            if banned_tokens:
                library, = (n for n in names if n.endswith(app_lib))
                data = archive.read(library)
                for token in banned_tokens:
                    require(token.encode() not in data and token.encode("utf-16le") not in data,
                            f"Unexpected token {token} in {library} ({path.name})")
            if required_dex or forbidden_dex:
                dex_names = [n for n in names if n.endswith(".dex")]
                require(dex_names, f"No classes*.dex entries in {path}")
                dex_blob = b"".join(archive.read(n) for n in dex_names)
                for marker in required_dex:
                    require(marker in dex_blob, f"Missing DEX marker {marker!r} in {path.name}")
                for marker in forbidden_dex:
                    require(marker not in dex_blob, f"Unexpected sibling DEX marker {marker!r} in {path.name}")


def package_metadata(feed: Path, name: str, version: str, *, ext: str = "nupkg"):
    pkg_path = feed / f"{name}.{version}.{ext}"
    require(pkg_path.is_file(), f"Missing package {pkg_path}")
    with zipfile.ZipFile(pkg_path) as archive:
        spec = ET.fromstring(archive.read(name + ".nuspec"))
        require(spec.findtext(".//{*}version") == version, f"Wrong version in {pkg_path.name}")
        groups = {}
        for group in spec.findall(".//{*}dependencies/{*}group"):
            tfm = group.attrib["targetFramework"]
            require(tfm not in groups, f"Duplicate dependency group {tfm} in {pkg_path.name}")
            groups[tfm] = sorted(tuple(sorted(dep.attrib.items())) for dep in group)
        return groups, archive.namelist()


def verify_adapter_package(feed: Path, spec: AdapterSpec, version: str):
    groups, names = package_metadata(feed, spec.package, version, ext="nupkg")
    require(len(groups) == 1, f"Unexpected dependency groups for {spec.package}: {groups}")
    tfm, dep_entries = next(iter(groups.items()))
    require(ANDROID_TFM_RE.fullmatch(tfm), f"Unexpected Android TFM for {spec.package}: {tfm}")
    deps = {dict(dep)["id"]: dict(dep) for dep in dep_entries}
    require(not set(deps).intersection(SUPPORT | {VIDEO}),
            f"Private or video dependencies leaked into {spec.package}: {sorted(deps)}")
    expected_ids = {"Ravia", "Ravia.Bridge", spec.portable, HOST, *spec.extra_deps}
    require(set(deps) == expected_ids, f"Dependency set mismatch in {spec.package}: {sorted(deps)} != {sorted(expected_ids)}")
    require(deps[HOST].get("version") == version and deps[HOST].get("exclude") == "Build,Analyzers",
            f"Unexpected host dependency in {spec.package}: {deps[HOST]}")
    if not spec.allows_androidx:
        require(not any(dep_id.startswith("Xamarin.AndroidX") for dep_id in deps),
                f"Unexpected AndroidX dependency in {spec.package}: {sorted(deps)}")
    require(not any(n.endswith(".so") or "libravia_native" in n for n in names),
            f"Native engine leaked into {spec.package}: {names}")
    for ext in ("dll", "xml"):
        asset = f"lib/{tfm}/{spec.package}.{ext}"
        require(names.count(asset) == 1, f"Expected exactly one {asset} in {spec.package}")
    require(not any(Path(n).stem in SUPPORT | {HOST} and n.endswith(".dll") for n in names),
            f"Unexpected host/core assembly inside {spec.package}: {names}")
    if spec.has_targets:
        for folder in ("build", "buildTransitive"):
            target_path = f"{folder}/{spec.package}.targets"
            require(names.count(target_path) == 1, f"Missing {target_path} in {spec.package}")
    if spec.aar_name:
        aar_path = f"native/build/outputs/aar/{spec.aar_name}"
        require(names.count(aar_path) == 1, f"Missing {aar_path} in {spec.package}")
    snupkg_groups, snupkg_names = package_metadata(feed, spec.package, version, ext="snupkg")
    require(snupkg_groups == groups, f"Symbol package nuspec deps diverged for {spec.package}: {snupkg_groups} != {groups}")
    pdb = f"lib/{tfm}/{spec.package}.pdb"
    require(snupkg_names.count(pdb) == 1, f"Missing {pdb} in {spec.package}.snupkg")
    return groups, names


def verify_host_package(feed: Path, version: str):
    groups, names = package_metadata(feed, HOST, version, ext="nupkg")
    require(len(groups) == 1, f"Unexpected dependency groups for {HOST}: {groups}")
    tfm, dep_entries = next(iter(groups.items()))
    require(ANDROID_TFM_RE.fullmatch(tfm), f"Unexpected Android TFM for {HOST}: {tfm}")
    deps = {dict(dep)["id"] for dep in dep_entries}
    expected = {"Ravia", "Ravia.Bridge", "Ravia.Gpu", "Ravia.Host", NATIVE, VIDEO}
    require(deps == expected and not deps.intersection(SUPPORT),
            f"Unexpected {HOST} dependencies: {sorted(deps)}")
    require(not any("libravia_native" in n or n.lower().endswith((".aar", ".so")) for n in names),
            f"Unexpected native payload in {HOST}: {names}")
    for assembly in (HOST, CORE, VIDEO_ADAPTER):
        for ext in ("dll", "xml"):
            asset = f"lib/{tfm}/{assembly}.{ext}"
            require(names.count(asset) == 1, f"Expected one {asset} in {HOST}")
    return groups, names


def restore_adapter_feed(work: Path, feed: Path, version: str, spec: AdapterSpec, *, extra_inspect_args=()):
    work.mkdir(parents=True, exist_ok=True)
    project = copy_project(work, "AdapterCleanFeed")
    cfg_path, cache, env = write_isolated_nuget_config(work, feed)
    props = [
        f"-p:RaviaVersion={version}",
        f"-p:AdapterPackage={spec.package}",
        f"-p:AdapterKey={spec.key}",
        f"-p:AdapterSlug={spec.slug}",
        f"-p:AdapterDefine={spec.define}",
    ]
    run("dotnet", "restore", project, *COMMON, "--configfile", cfg_path, *props, "--no-http-cache", env=env)
    assets = read_json(project.parent / "obj/project.assets.json")
    packages = {key.split("/")[0] for key in assets["libraries"]}
    required = {APP, HOST, VIDEO, NATIVE, spec.package, spec.portable, *spec.extra_deps}
    require(required <= packages and not packages.intersection(SUPPORT),
            f"Wrong package graph for {spec.package} from {feed}: {sorted(packages)}")
    require("Ravia.Native.osx-arm64" not in packages,
            f"macOS native leaked into {spec.package} from {feed}")
    if not spec.allows_androidx:
        require("Xamarin.AndroidX.WebKit" not in packages,
                f"Unexpected Xamarin.AndroidX.WebKit for {spec.package} from {feed}: {sorted(packages)}")
    for target_name, libraries in assets["targets"].items():
        adapter_entry = libraries[f"{spec.package}/{version}"]
        adapter_deps = set(adapter_entry.get("dependencies", ()))
        require(HOST in adapter_deps and not adapter_deps.intersection(SUPPORT | {VIDEO}),
                f"{target_name} {spec.package} resolved deps invalid: {sorted(adapter_deps)}")
        if not spec.allows_androidx:
            require(not any(d.startswith("Xamarin.AndroidX") for d in adapter_deps),
                    f"{target_name} {spec.package} leaked AndroidX dep: {sorted(adapter_deps)}")

    output = work / "assemblies"
    output.mkdir(exist_ok=True)
    extract_ravia = (HOST, VIDEO, "Ravia", "Ravia.Bridge", "Ravia.Gpu", "Ravia.Host", spec.portable, spec.package)
    for name in extract_ravia:
        key = f"{name}/{version}"
        location = cache / assets["libraries"][key]["path"]
        package_file = feed / f"{name}.{version}.nupkg"
        require((location / package_file.name.lower()).read_bytes() == package_file.read_bytes(),
                f"{name} did not come from {feed}")
        for path in location.glob("lib/*/*.dll"):
            shutil.copyfile(path, output / path.name)
    for ext_pkg in spec.extra_deps:
        matches = [k for k in assets["libraries"] if k.startswith(ext_pkg + "/")]
        require(len(matches) == 1, f"Missing external dep {ext_pkg} for {spec.package}")
        location = cache / assets["libraries"][matches[0]]["path"]
        for path in location.glob("lib/*/*.dll"):
            shutil.copyfile(path, output / path.name)

    run("dotnet", "msbuild", project, *COMMON, *props, *extra_inspect_args,
        "-t:InspectConsumerProperties", env=env)
    inspect_lines = [line.strip() for line in (project.parent / "inspect.txt").read_text().splitlines() if line.strip()]
    android_ref_dir = ""
    normalized_props = []
    for line in inspect_lines:
        if line.startswith("AndroidRefDir="):
            android_ref_dir = line.split("=", 1)[1]
        else:
            normalized_props.append(line)
    require(android_ref_dir and Path(android_ref_dir).is_dir(),
            f"Could not locate Mono.Android reference dir for {spec.package}: {inspect_lines}")
    resolved_versions = {
        "libraries": sorted(assets["libraries"].keys()),
        "targets": {t: sorted(libs.keys()) for t, libs in sorted(assets["targets"].items())},
    }
    return project, output, env, props, sorted(normalized_props), android_ref_dir, resolved_versions


def compare_precompiled_adapter(work: Path, old_dir: Path, new_dir: Path, android_ref_dir: str, spec: AdapterSpec):
    probe = copy_project(work, "AdapterProbe", dest_name=f"AdapterProbe-{spec.slug}")
    adapter_props = [
        f"-p:AdapterAssembly={spec.package}",
        f"-p:AdapterDefine={spec.define}",
        f"-p:Previous={old_dir}",
        f"-p:Current={new_dir}",
        f"-p:AndroidRefDir={android_ref_dir}",
    ]
    run("dotnet", "msbuild", probe, "-t:CompareAdapter", *COMMON, *adapter_props)
    run("dotnet", "build", probe, *COMMON, f"-p:Previous={old_dir}", f"-p:AdapterDefine={spec.define}")
    executable = probe.parent / "bin/Release/net11.0/AdapterProbe.dll"
    digest = hashlib.sha256(executable.read_bytes()).hexdigest()
    run("dotnet", executable)
    for assembly in new_dir.glob("*.dll"):
        shutil.copyfile(assembly, executable.parent / assembly.name)
    require(hashlib.sha256(executable.read_bytes()).hexdigest() == digest,
            f"AdapterProbe rebuilt for {spec.key}")
    run("dotnet", executable)
    print(f"Verified strict ApiCompat + precompiled drop-in ({spec.key}) SHA256 {digest}", flush=True)
