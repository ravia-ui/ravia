"""Publish source-only and packaged Android consumers in isolated directories. See README.md."""
from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET
import zipfile

FIXTURES = Path(__file__).resolve().parent
ROOT = FIXTURES.parents[1]
HOST = "Ravia.Host.Android"
CORE = HOST + ".Core"
VIDEO = "Ravia.Video"
ADAPTER = VIDEO + ".Android"
APP = "Ravia.App"
NATIVE = "Ravia.Native.android-arm64"
SUPPORT = {CORE, ADAPTER}
ANDROID_SDK = Path(os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT") or Path.home() / "Library/Android/sdk")
COMMON = ["-nr:false", "-p:NuGetAudit=false", "-p:Configuration=Release", "-p:TrimmerSingleWarn=false"]


def require(condition, reason):
    if not condition:
        raise RuntimeError(reason)


def run(*cmd, env=None):
    print("+", *cmd, flush=True)
    subprocess.run(cmd, check=True, env=env, cwd=ROOT)


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def copy_project(work, name):
    project = work / name
    shutil.copytree(FIXTURES / name, project, ignore=shutil.ignore_patterns("obj", "bin"))
    return project / (name + ".csproj")


def lean(work):
    project = copy_project(work, "Lean")
    run("dotnet", "publish", project, *COMMON, f"-p:RaviaAndroidSourceRoot={ROOT}", "-p:RaviaBuildAndroidNativeRust=true")
    obj = project.parent / "obj"
    graph = read_json(obj / "Lean.csproj.nuget.dgspec.json")
    assets = read_json(obj / "project.assets.json")
    observed = {
        "restore graph": {Path(path).stem for path in graph["projects"]},
        "resolved references": set((project.parent / "references.txt").read_text().splitlines()),
        "assets": {key.split("/")[0] for key in assets["libraries"]},
    }
    for source, names in observed.items():
        bad = names.intersection({HOST, ADAPTER, VIDEO})
        require(CORE in names and not bad, f"Unexpected {source}: {sorted(names)}")
        print(source, sorted(n for n in names if n.startswith("Ravia")))
    verify_publish(project, lean_build=True)


def verify_publish(project, *, lean_build):
    output = project.parent / "bin/Release/net11.0-android/publish"
    packages = [p for p in output.glob("*-Signed.*") if p.suffix in (".apk", ".aab")]
    require({p.suffix for p in packages} == {".apk", ".aab"}, f"Missing signed APK or AAB in {output}")
    for path in packages:
        run("bash", ROOT / "tools/aot-check-mobile.sh", "--verify-apk", path, "--app", project.stem)
        with zipfile.ZipFile(path) as archive:
            names = archive.namelist()
            require(sum(n.endswith("/libravia_native.so") for n in names) == 1, f"Engine count in {path}")
            if lean_build:
                # The namespace Ravia.Host.Android still belongs to Core. Match only assembly identities.
                banned = (HOST, VIDEO, ADAPTER)
                for name in names:
                    require(Path(name).stem not in banned, f"Unexpected asset {name}")
                library, = (n for n in names if n.endswith("/libLean.so"))
                data = archive.read(library)
                for token in (*[n + ".dll" for n in banned], "AndroidMediaVideoPlayer", "SyntheticYuvVideoPlayer"):
                    require(token.encode() not in data and token.encode("utf-16le") not in data,
                            f"Unexpected {token} in {library}")


def metadata(feed, name, version):
    with zipfile.ZipFile(feed / f"{name}.{version}.nupkg") as archive:
        spec = ET.fromstring(archive.read(name + ".nuspec"))
        require(spec.findtext(".//{*}version") == version, f"Wrong version in {name}")
        groups = {}
        for group in spec.findall(".//{*}dependencies/{*}group"):
            tfm = group.attrib["targetFramework"]
            require(tfm not in groups, f"Duplicate dependency group {tfm}")
            groups[tfm] = sorted(tuple(sorted(dep.attrib.items())) for dep in group)
        return groups


def verify_three_references():
    # Inspect the restored graph. The SDK adds references that are absent from the project XML.
    project = ROOT / "src" / ADAPTER / (ADAPTER + ".csproj")
    output = subprocess.check_output([
        "dotnet", "msbuild", project, *COMMON, "-p:RaviaNativeFlavor=three",
        "-t:IncludeTransitiveProjectReferences", "-getItem:ProjectReference",
    ], cwd=ROOT)
    references = json.loads(output)["Items"]["ProjectReference"]
    names = {ref["Filename"] for ref in references}
    require({CORE, VIDEO, "Ravia.Bridge"} <= names, f"Incomplete Android reference graph: {names}")
    for ref in references:
        name = ref["Filename"]
        removed = ref.get("GlobalPropertiesToRemove", "").split(";")
        require(("RaviaNativeFlavor" in removed) == (name != CORE),
                f"Only {CORE} should inherit RaviaNativeFlavor. Check {name}: {removed}")
    print("Verified Three propagation to Core alone across", sorted(names))


def direct_pack(work):
    """The CLI propagates _IsPacking to references, including the host of an optional plugin."""
    def source_outputs():
        return {p: (p.stat().st_mtime_ns, p.stat().st_size)
                for name in (HOST, CORE, ADAPTER) for folder in ("obj", "bin")
                for p in (ROOT / "src" / name / folder / "Release").rglob("*") if p.is_file()}

    before = source_outputs()
    version = ET.parse(ROOT / "Directory.Build.props").findtext(".//Version")
    plugin = "Ravia.Audio.Android"
    for name in (plugin, HOST):
        project = ROOT / "src" / name / (name + ".csproj")
        flags = ["-p:RaviaPackAudioNative=true"] if name == plugin else []
        run("dotnet", "pack", project, *COMMON, "-p:RaviaPackNuGet=true", *flags, "-o", work)
        groups = metadata(work, name, version)
        require(len(groups) == 1, f"Unexpected dependency groups for {name}: {groups}")
        deps = {dict(dep)["id"] for dep in next(iter(groups.values()))}
        require(not deps.intersection(SUPPORT), f"Private dependencies leaked into {name}: {deps}")
        if name == plugin:
            require(HOST in deps, f"Missing host dependency in {name}")
        require(before == source_outputs(), f"Packing {name} modified Android source outputs")


def restore(work, feed, version, *, previous):
    # The repository cache supplies only non-Ravia dependencies. Use separate, initially empty
    # package directories even when comparing two builds of the same package version.
    work.mkdir()
    project = copy_project(work, "Legacy")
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
    ET.ElementTree(config).write(work / "NuGet.Config")
    env = dict(os.environ, NUGET_PACKAGES=str(cache))
    run("dotnet", "restore", project, *COMMON, "--configfile", work / "NuGet.Config",
        f"-p:RaviaVersion={version}", "--no-http-cache", env=env)
    assets = read_json(project.parent / "obj/project.assets.json")
    packages = {key.split("/")[0] for key in assets["libraries"]}
    require({HOST, VIDEO, APP, NATIVE} <= packages and not packages.intersection(SUPPORT),
            f"Wrong package graph: {sorted(packages)}")
    output = work / "assemblies"
    output.mkdir()
    required = {HOST + ".dll"}
    if not previous:
        required.update(n + ".dll" for n in SUPPORT)
    for target, libraries in assets["targets"].items():
        host = libraries[f"{HOST}/{version}"]
        for kind in ("compile", "runtime"):
            names = {Path(p).name for p in host[kind] if p.endswith(".dll")}
            require(names == required, f"{target} {kind}: {names} != {required}")
    for name in (HOST, VIDEO, "Ravia", "Ravia.Bridge", "Ravia.Gpu", "Ravia.Host"):
        key = f"{name}/{version}"
        location = cache / assets["libraries"][key]["path"]
        package = feed / f"{name}.{version}.nupkg"
        require((location / package.name.lower()).read_bytes() == package.read_bytes(),
                f"{name} did not come from {feed}")
        for path in location.glob("lib/*/*.dll"):
            shutil.copyfile(path, output / path.name)
    print("Verified", feed, "compile/runtime:", sorted(required), flush=True)
    return project, output, env


def compare(work, old, new):
    probe = copy_project(work, "Probe")
    props = [*COMMON, f"-p:Previous={old}", f"-p:Current={new}"]
    run("dotnet", "msbuild", probe, "-t:CompareHost", *props)
    run("dotnet", "build", probe, *COMMON, f"-p:Previous={old}")
    executable = probe.parent / "bin/Release/net11.0/Probe.dll"
    digest = hashlib.sha256(executable.read_bytes()).hexdigest()
    run("dotnet", executable)
    for assembly in new.glob("*.dll"):
        shutil.copyfile(assembly, executable.parent / assembly.name)
    require(hashlib.sha256(executable.read_bytes()).hexdigest() == digest, "Probe rebuilt")
    run("dotnet", executable)
    print("Reused previous consumer SHA256", digest, flush=True)


def legacy(work, old_feed, feed):
    old_feed, feed = old_feed.resolve(), feed.resolve()
    version = ET.parse(ROOT / "Directory.Build.props").findtext(".//Version")
    for package in SUPPORT:
        require(not list(feed.glob(f"{package}.*.nupkg")), f"Unexpected standalone {package}")
    for package in (HOST, APP):
        old = metadata(old_feed, package, version)
        new = metadata(feed, package, version)
        require(old and old == new, f"Dependency metadata changed in {package}: {old} -> {new}")
    _, old, _ = restore(work / "old", old_feed, version, previous=True)
    project, current, env = restore(work / "current", feed, version, previous=False)
    compare(work, old, current)
    run("dotnet", "publish", project, *COMMON, "--no-restore", f"-p:RaviaVersion={version}", env=env)
    generated = list((project.parent / "obj").rglob("MainActivity.g.cs"))
    require(generated and all("global::Ravia.Host.Android.AndroidRaviaActivity" in file.read_text()
                              for file in generated), "Missing or unexpected CNG activity")
    verify_publish(project, lean_build=False)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    modes = parser.add_subparsers(dest="mode", required=True)
    modes.add_parser("lean")
    modes.add_parser("pack")
    packaged = modes.add_parser("legacy")
    packaged.add_argument("--previous-feed", required=True, type=Path)
    packaged.add_argument("--feed", required=True, type=Path)
    args = parser.parse_args()
    require(os.environ.get("RAVIA_RUN_ID"), "Use tools/validation/cleanup.py gate -- as in README.md")
    for key in ("RAVIA_REPO_ROOT", "RaviaRepoRoot"):
        os.environ.pop(key, None)
    if ANDROID_SDK.is_dir():
        COMMON.append(f"-p:AndroidSdkDirectory={ANDROID_SDK}")
    scratch = ROOT / "artifacts"
    scratch.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="android-consumer-", dir=scratch) as directory:
        work = Path(directory)
        for file in ("Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"):
            (work / file).write_text("<Project />")
        if args.mode == "lean":
            lean(work)
        elif args.mode == "pack":
            direct_pack(work)
            verify_three_references()
        else:
            legacy(work, args.previous_feed, args.feed)


if __name__ == "__main__":
    main()
