"""Publish source-only and packaged Android consumers in isolated directories. See README.md."""
from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor, as_completed
import hashlib
import os
from pathlib import Path
import shutil
import sys
import tempfile
import zipfile

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import helpers as H  # noqa: E402


def _check_graph_sets(label, observed, *, required, forbidden, allow_androidx=False):
    for source, names in observed.items():
        missing = required - names
        bad = names.intersection(forbidden)
        H.require(not missing and not bad,
                  f"{label} {source} mismatch: missing={sorted(missing)} forbidden={sorted(bad)} all={sorted(names)}")
        if not allow_androidx:
            androidx = sorted(n for n in names if n.startswith("Xamarin.AndroidX"))
            H.require(not androidx, f"{label} {source} leaked AndroidX: {androidx}")
        print(f"[{label}] {source}:", sorted(n for n in names if n.startswith("Ravia")), flush=True)


def _collect_source_graph(project, *, inspected_src_projects=(), extra_msbuild_args=()):
    eval_refs = {ref["Filename"] for ref in H.evaluated_project_references(project, *extra_msbuild_args)}
    obj = project.parent / "obj"
    graph = H.read_json(obj / f"{project.name}.nuget.dgspec.json")
    assets = H.read_json(obj / "project.assets.json")
    resolved = set((project.parent / "references.txt").read_text().splitlines())
    # M5: audit the actual @(Compile) inputs recorded at CoreCompile during the exact dotnet publish
    # for BOTH the probe and every inspected src/ project (catches conditional & late Compile items).
    compile_inputs = H.read_compile_audit_inputs(project.parent, project.stem)
    H.require(any(Path(p).name == "MainActivity.cs" for p in compile_inputs),
              f"Unexpected CoreCompile inputs for {project.stem}: {compile_inputs}")
    H.check_compile_input_paths(
        f"{project.stem} probe", compile_inputs,
        probe_dir=project.parent, repo_root=H.ROOT, allowed_src_projects=(),
    )
    for src_name in inspected_src_projects:
        src_proj = H.ROOT / "src" / src_name / f"{src_name}.csproj"
        src_compiles = H.read_compile_audit_inputs(project.parent, src_name)
        H.check_compile_input_paths(
            f"{project.stem} -> {src_name}", src_compiles,
            probe_dir=src_proj.parent, repo_root=H.ROOT, allowed_src_projects=(src_name,),
        )
    return {
        "evaluated ProjectReference": eval_refs,
        "restore graph": {Path(path).stem for path in graph["projects"]},
        "resolved references": resolved,
        "assets": {key.split("/")[0] for key in assets["libraries"]},
    }


def lean_core(work):
    project = H.copy_project(work, "Lean")
    src_arg = f"-p:RaviaAndroidSourceRoot={H.ROOT}"
    audit_args = H.compile_audit_args(project.parent)
    H.run("dotnet", "publish", project, *H.COMMON, src_arg, "-p:RaviaBuildAndroidNativeRust=true", *audit_args)
    observed = _collect_source_graph(
        project,
        inspected_src_projects=(H.CORE,),
        extra_msbuild_args=(src_arg,),
    )
    forbidden = {H.HOST, H.VIDEO_ADAPTER, H.VIDEO} | H.ALL_ADAPTER_PACKAGES | H.ALL_ADAPTER_PORTABLES
    _check_graph_sets("lean-core", observed, required={H.CORE}, forbidden=forbidden)
    banned = (H.HOST, H.VIDEO, H.VIDEO_ADAPTER)
    H.verify_publish(
        project,
        banned_assemblies=banned,
        banned_tokens=(*[n + ".dll" for n in banned], "AndroidMediaVideoPlayer", "SyntheticYuvVideoPlayer"),
    )


def lean_explicit_playback(work):
    project = H.copy_project(work, "ExplicitPlayback")
    src_arg = f"-p:RaviaAndroidSourceRoot={H.ROOT}"
    audit_args = H.compile_audit_args(project.parent)
    H.run("dotnet", "publish", project, *H.COMMON, src_arg, "-p:RaviaBuildAndroidNativeRust=true", *audit_args)
    observed = _collect_source_graph(
        project,
        inspected_src_projects=(H.CORE, H.VIDEO_ADAPTER),
        extra_msbuild_args=(src_arg,),
    )
    forbidden = {H.HOST} | H.ALL_ADAPTER_PACKAGES | H.ALL_ADAPTER_PORTABLES
    _check_graph_sets("lean-playback", observed,
                      required={H.CORE, H.VIDEO_ADAPTER, H.VIDEO}, forbidden=forbidden)
    H.verify_publish(
        project,
        banned_assemblies=(H.HOST,),
        banned_tokens=(H.HOST + ".dll",),
    )


def legacy_source(work):
    project = H.copy_project(work, "LegacySource")
    src_arg = f"-p:RaviaAndroidSourceRoot={H.ROOT}"
    audit_args = H.compile_audit_args(project.parent)
    H.run("dotnet", "publish", project, *H.COMMON, src_arg, "-p:RaviaBuildAndroidNativeRust=true", *audit_args)
    observed = _collect_source_graph(
        project,
        inspected_src_projects=(H.HOST, H.CORE, H.VIDEO_ADAPTER),
        extra_msbuild_args=(src_arg,),
    )
    _check_graph_sets("legacy-source", observed,
                      required={H.HOST, H.CORE, H.VIDEO_ADAPTER, H.VIDEO},
                      forbidden=H.ALL_ADAPTER_PACKAGES | H.ALL_ADAPTER_PORTABLES)
    H.verify_publish(project)


def lean_adapter(work, spec: H.AdapterSpec):
    project = H.copy_adapter_project(work, spec)
    src_arg = f"-p:RaviaAndroidSourceRoot={H.ROOT}"
    audit_args = H.compile_audit_args(project.parent)
    H.run("dotnet", "publish", project, *H.COMMON, src_arg, "-p:RaviaBuildAndroidNativeRust=true", *audit_args)
    observed = _collect_source_graph(
        project,
        inspected_src_projects=(H.CORE, spec.package),
        extra_msbuild_args=(src_arg,),
    )
    siblings = (H.ALL_ADAPTER_PACKAGES - {spec.package}) | (H.ALL_ADAPTER_PORTABLES - {spec.portable})
    forbidden = {H.HOST, H.VIDEO_ADAPTER, H.VIDEO} | siblings
    required = {H.CORE, spec.package, spec.portable, "Ravia", "Ravia.Bridge"}
    _check_graph_sets(f"lean-{spec.slug}", observed, required=required,
                      forbidden=forbidden, allow_androidx=spec.allows_androidx)
    if spec.allows_androidx:
        H.require("Xamarin.AndroidX.WebKit" in observed["assets"],
                  f"WebView lean probe missing Xamarin.AndroidX.WebKit in assets: {sorted(observed['assets'])}")
    banned = (H.HOST, H.VIDEO, H.VIDEO_ADAPTER)
    sibling_dex = tuple(other.dex_marker for other in H.ADAPTERS if other.key != spec.key)
    H.verify_publish(
        project,
        banned_assemblies=banned,
        banned_tokens=(*[n + ".dll" for n in banned], "AndroidMediaVideoPlayer", "SyntheticYuvVideoPlayer"),
        required_dex=(spec.dex_marker,),
        forbidden_dex=sibling_dex,
    )


def lean(work, only=None):
    targets = {
        "core": lambda: lean_core(work),
        "playback": lambda: lean_explicit_playback(work),
        "legacy-source": lambda: legacy_source(work),
        **{spec.slug: (lambda s=spec: lean_adapter(work, s)) for spec in H.ADAPTERS},
    }
    selected = [only] if only else list(targets)
    for name in selected:
        targets[name]()


def _evaluated_properties(project, prop_names, *extra_args):
    args = [
        "dotnet", "msbuild", project, *H.COMMON, *extra_args,
        *[f"-getProperty:{name}" for name in prop_names],
    ]
    raw = H.subprocess.check_output(args, cwd=H.ROOT, text=True)
    if len(prop_names) == 1:
        return {prop_names[0]: raw.strip()}
    return H.json.loads(raw)["Properties"]


def verify_three_references():
    # Unified engine (W5.1): NO Android host/adapter project forwards RaviaNativeFlavor (even to Core),
    # and default vs legacy RaviaNativeFlavor=three evaluations resolve to identical output & producer roots
    # so simultaneous default and legacy consumers share one MSBuild graph node with zero writer race or stale AAR.
    targets = [
        (H.HOST, {H.CORE, H.VIDEO_ADAPTER, H.VIDEO, "Ravia.Bridge"}, set()),
        (H.VIDEO_ADAPTER, {H.CORE, H.VIDEO, "Ravia.Bridge"}, {H.HOST}),
        *[(spec.package, {H.CORE, spec.portable, "Ravia", "Ravia.Bridge"}, {H.HOST, H.VIDEO, H.VIDEO_ADAPTER})
          for spec in H.ADAPTERS],
    ]
    for name, required, forbidden in targets:
        project = H.ROOT / "src" / name / f"{name}.csproj"
        references = H.evaluated_project_references(project, "-p:RaviaNativeFlavor=three")
        names = {ref["Filename"] for ref in references}
        H.require(required <= names and not names.intersection(forbidden),
                  f"Unexpected Android reference graph for {name}: {sorted(names)}")
        for ref in references:
            ref_name = ref["Filename"]
            removed = [p.strip() for p in ref.get("GlobalPropertiesToRemove", "").split(";") if p.strip()]
            H.require("RaviaNativeFlavor" in removed,
                      f"{name}: unified engine must strip RaviaNativeFlavor from ALL references (including {H.CORE}). Check {ref_name}: {removed}")
        default_props = _evaluated_properties(project, ("IntermediateOutputPath", "OutputPath"))
        three_props = _evaluated_properties(project, ("IntermediateOutputPath", "OutputPath"), "-p:RaviaNativeFlavor=three")
        H.require(default_props == three_props,
                  f"{name}: default vs RaviaNativeFlavor=three output paths diverged: {default_props} != {three_props}")
        H.require("three" not in default_props["IntermediateOutputPath"].lower() and "three" not in default_props["OutputPath"].lower(),
                  f"{name}: unexpected three/ output partition: {default_props}")
        print(f"Verified unified flavor-free Android references & outputs for {name}:", sorted(names), flush=True)

    # Verify unified Android Core & iOS producer roots, stamps, and output paths are identical for default vs legacy three.
    core_proj = H.ROOT / "src" / H.CORE / f"{H.CORE}.csproj"
    core_keys = ("IntermediateOutputPath", "OutputPath", "RaviaAndroidTargetRoot", "RaviaAndroidSharedLib", "_RaviaAndroidStampFile")
    core_default = _evaluated_properties(core_proj, core_keys)
    core_three = _evaluated_properties(core_proj, core_keys, "-p:RaviaNativeFlavor=three")
    H.require(core_default == core_three,
              f"{H.CORE}: default vs RaviaNativeFlavor=three producer properties diverged: {core_default} != {core_three}")
    H.require(all("three" not in v.lower() for v in core_default.values()),
              f"{H.CORE}: unexpected three/ partition in unified producer: {core_default}")
    print(f"Verified unified {H.CORE} producer root & stamp identity across default and legacy three", flush=True)

    ios_proj = H.ROOT / "src" / "Ravia.Host.iOS" / "Ravia.Host.iOS.csproj"
    ios_keys = ("IntermediateOutputPath", "OutputPath", "RaviaIosTargetRoot", "RaviaIosStaticLib", "RaviaIosXcframework", "_RaviaIosSingleSliceStampFile", "_RaviaIosXcframeworkStampFile")
    ios_default = _evaluated_properties(ios_proj, ios_keys)
    ios_three = _evaluated_properties(ios_proj, ios_keys, "-p:RaviaNativeFlavor=three")
    H.require(ios_default == ios_three,
              f"Ravia.Host.iOS: default vs RaviaNativeFlavor=three producer properties diverged: {ios_default} != {ios_three}")
    H.require(all("three" not in v.lower() for v in ios_default.values()),
              f"Ravia.Host.iOS: unexpected three/ partition in unified producer: {ios_default}")
    print("Verified unified Ravia.Host.iOS producer root & stamp identity across default and legacy three", flush=True)


def direct_pack(work):
    """Direct dotnet pack for all 5 Android adapters and the compatibility host without pack-nuget.sh."""
    monitored = (H.HOST, H.CORE, H.VIDEO_ADAPTER, *(spec.package for spec in H.ADAPTERS))

    def source_outputs():
        return {p: (p.stat().st_mtime_ns, p.stat().st_size)
                for name in monitored for folder in ("obj", "bin")
                for p in (H.ROOT / "src" / name / folder / "Release").rglob("*") if p.is_file()}

    before = source_outputs()
    version = H.repo_version()

    # Negative check: direct pack without -p:RaviaPackNuGet=true must fail closed and leave source outputs untouched.
    audio_proj = H.ROOT / "src" / H.ADAPTERS[0].package / f"{H.ADAPTERS[0].package}.csproj"
    bad_pack = H.run_capture("dotnet", "pack", audio_proj, *H.COMMON,
                             f"-p:{H.ADAPTERS[0].pack_flag}=true", "-o", work / "unguarded")
    H.require(bad_pack.returncode != 0 and "RaviaPackNuGet=true" in (bad_pack.stdout + bad_pack.stderr),
              f"Packing {H.ADAPTERS[0].package} without -p:RaviaPackNuGet=true should fail closed: "
              f"rc={bad_pack.returncode} out={(bad_pack.stdout + bad_pack.stderr)[-400:]}")
    H.require(before == source_outputs(), "Failed unguarded adapter pack modified Android source outputs")

    for spec in H.ADAPTERS:
        project = H.ROOT / "src" / spec.package / f"{spec.package}.csproj"
        H.run("dotnet", "pack", project, *H.COMMON, "-p:RaviaPackNuGet=true",
              f"-p:{spec.pack_flag}=true", "-o", work)
        H.verify_adapter_package(work, spec, version)
        H.require(before == source_outputs(), f"Packing {spec.package} modified Android source outputs")
        print(f"Verified direct pack for {spec.package} v{version}", flush=True)

    host_project = H.ROOT / "src" / H.HOST / f"{H.HOST}.csproj"
    H.run("dotnet", "pack", host_project, *H.COMMON, "-p:RaviaPackNuGet=true", "-o", work)
    H.verify_host_package(work, version)
    H.require(before == source_outputs(), f"Packing {H.HOST} modified Android source outputs")
    print(f"Verified direct pack for {H.HOST} v{version}", flush=True)


def _restore_legacy_host(work, feed, version, *, previous):
    work.mkdir(parents=True, exist_ok=True)
    project = H.copy_project(work, "Legacy")
    cfg_path, cache, env = H.write_isolated_nuget_config(work, feed)
    H.run("dotnet", "restore", project, *H.COMMON, "--configfile", cfg_path,
          f"-p:RaviaVersion={version}", "--no-http-cache", env=env)
    assets = H.read_json(project.parent / "obj/project.assets.json")
    packages = {key.split("/")[0] for key in assets["libraries"]}
    H.require({H.HOST, H.VIDEO, H.APP, H.NATIVE} <= packages and not packages.intersection(H.SUPPORT),
              f"Wrong package graph: {sorted(packages)}")
    output = work / "assemblies"
    output.mkdir()
    required = {H.HOST + ".dll"}
    if not previous:
        required.update(n + ".dll" for n in H.SUPPORT)
    for target, libraries in assets["targets"].items():
        host = libraries[f"{H.HOST}/{version}"]
        for kind in ("compile", "runtime"):
            names = {Path(p).name for p in host[kind] if p.endswith(".dll")}
            H.require(names == required, f"{target} {kind}: {names} != {required}")
    for name in (H.HOST, H.VIDEO, "Ravia", "Ravia.Bridge", "Ravia.Gpu", "Ravia.Host"):
        key = f"{name}/{version}"
        location = cache / assets["libraries"][key]["path"]
        package = feed / f"{name}.{version}.nupkg"
        H.require((location / package.name.lower()).read_bytes() == package.read_bytes(),
                  f"{name} did not come from {feed}")
        for path in location.glob("lib/*/*.dll"):
            shutil.copyfile(path, output / path.name)
    print("Verified", feed, "compile/runtime:", sorted(required), flush=True)
    return project, output, env


def _compare_host(work, old, new):
    probe = H.copy_project(work, "Probe")
    props = [*H.COMMON, f"-p:Previous={old}", f"-p:Current={new}"]
    H.run("dotnet", "msbuild", probe, "-t:CompareHost", *props)
    H.run("dotnet", "build", probe, *H.COMMON, f"-p:Previous={old}")
    executable = probe.parent / "bin/Release/net11.0/Probe.dll"
    digest = hashlib.sha256(executable.read_bytes()).hexdigest()
    H.run("dotnet", executable)
    for assembly in new.glob("*.dll"):
        shutil.copyfile(assembly, executable.parent / assembly.name)
    H.require(hashlib.sha256(executable.read_bytes()).hexdigest() == digest, "Probe rebuilt")
    H.run("dotnet", executable)
    print("Reused previous consumer SHA256", digest, flush=True)


def _reject_aliased_feeds(label, ref_feed: Path, candidate_feed: Path):
    H.require(ref_feed.is_dir(), f"{label} reference feed does not exist: {ref_feed}")
    H.require(candidate_feed.is_dir(), f"{label} candidate feed does not exist: {candidate_feed}")
    same = ref_feed.resolve() == candidate_feed.resolve() or os.path.samefile(ref_feed, candidate_feed)
    H.require(not same, f"{label} reference feed and candidate feed point to the same directory: {ref_feed}")


def legacy(work, old_feed, feed):
    old_feed, feed = old_feed.resolve(), feed.resolve()
    _reject_aliased_feeds("legacy", old_feed, feed)
    version = H.repo_version()
    for package in H.SUPPORT:
        H.require(not list(feed.glob(f"{package}.*.nupkg")), f"Unexpected standalone {package}")
    for package in (H.HOST, H.APP):
        old, _ = H.package_metadata(old_feed, package, version)
        new, _ = H.package_metadata(feed, package, version)
        H.require(old and old == new, f"Dependency metadata changed in {package}: {old} -> {new}")
    _, old, _ = _restore_legacy_host(work / "old", old_feed, version, previous=True)
    project, current, env = _restore_legacy_host(work / "current", feed, version, previous=False)
    _compare_host(work, old, current)
    H.run("dotnet", "publish", project, *H.COMMON, "--no-restore", f"-p:RaviaVersion={version}", env=env)
    generated = list((project.parent / "obj").rglob("MainActivity.g.cs"))
    H.require(generated and all("global::Ravia.Host.Android.AndroidRaviaActivity" in file.read_text()
                                for file in generated), "Missing or unexpected CNG activity")
    H.verify_publish(project)


def _extract_archive_targets(feed: Path, package: str, version: str):
    with zipfile.ZipFile(feed / f"{package}.{version}.nupkg") as zf:
        return {n: zf.read(n).decode("utf-8") for n in sorted(zf.namelist()) if n.endswith(".targets")}


def _verify_one_adapter_legacy(work, pre_dx3_feed, feed, version, spec):
    old_groups, old_names = H.verify_adapter_package(pre_dx3_feed, spec, version)
    new_groups, new_names = H.verify_adapter_package(feed, spec, version)
    H.require(old_groups == new_groups,
              f"Dependency metadata changed in {spec.package}: {old_groups} -> {new_groups}")
    H.require(sorted(old_names) == sorted(new_names),
              f"Packaged file set changed in {spec.package}: {sorted(old_names)} -> {sorted(new_names)}")
    old_targets = _extract_archive_targets(pre_dx3_feed, spec.package, version)
    new_targets = _extract_archive_targets(feed, spec.package, version)
    H.require(old_targets == new_targets, f"Packaged .targets content changed in {spec.package}")

    extra_inspect = ("-p:RaviaCameraEnableMlKitBarcode=true",) if spec.key == "Camera" else ()
    _, old_asm, _, _, old_props, old_ref_dir, old_ravia = H.restore_adapter_feed(
        work / f"pre-dx3-{spec.slug}", pre_dx3_feed, version, spec, extra_inspect_args=extra_inspect)
    project, new_asm, env, props, new_props, new_ref_dir, new_ravia = H.restore_adapter_feed(
        work / f"candidate-{spec.slug}", feed, version, spec, extra_inspect_args=extra_inspect)
    H.require(old_ravia == new_ravia,
              f"Resolved package graph/versions changed for {spec.package}: {old_ravia} -> {new_ravia}")
    H.require(old_props == new_props,
              f"Evaluated consumer build properties/assets changed for {spec.package}: {old_props} -> {new_props}")
    H.require(old_ref_dir == new_ref_dir,
              f"Android reference pack changed for {spec.package}: {old_ref_dir} -> {new_ref_dir}")

    H.compare_precompiled_adapter(work, old_asm, new_asm, new_ref_dir, spec)
    H.run("dotnet", "publish", project, *H.COMMON, "--no-restore", *props, env=env)
    generated = list((project.parent / "obj").rglob("MainActivity.g.cs"))
    H.require(generated and all("global::Ravia.Host.Android.AndroidRaviaActivity" in file.read_text()
                                for file in generated),
              f"Missing or unexpected CNG activity for {spec.package}")
    H.verify_publish(project, required_dex=(spec.dex_marker,))
    print(f"Verified Feed B drop-in & clean-feed publish for {spec.package}", flush=True)


def adapters_legacy(work, pre_dx3_feed, feed, only=None, manifest_path=None, workers=None):
    pre_dx3_feed, feed = pre_dx3_feed.resolve(), feed.resolve()
    _reject_aliased_feeds("adapters-legacy", pre_dx3_feed, feed)
    # M10: frozen reference manifest verification is mandatory and fails closed if missing.
    default_feed = (H.ROOT / "artifacts/nuget-pre-dx3").resolve()
    default_manifest = (H.ROOT / "artifacts/dx3/w1/nuget-pre-dx3.sha256").resolve()
    if manifest_path is not None:
        chosen_manifest = manifest_path.resolve()
    elif pre_dx3_feed == default_feed:
        chosen_manifest = default_manifest
    else:
        H.require(
            False,
            f"Alternate --pre-dx3-feed ({pre_dx3_feed}) requires an explicit approved --manifest <sha256-file>",
        )
    H.verify_feed_sha256_manifest(pre_dx3_feed, chosen_manifest)
    version = H.repo_version()
    for label, target_feed in (("pre-dx3", pre_dx3_feed), ("candidate", feed)):
        for forbidden in H.SUPPORT:
            H.require(not list(target_feed.glob(f"{forbidden}.*.nupkg")),
                      f"Unexpected standalone {forbidden} in {label} feed {target_feed}")
    for package in (H.HOST, H.APP):
        old, _ = H.package_metadata(pre_dx3_feed, package, version)
        new, _ = H.package_metadata(feed, package, version)
        H.require(old and old == new, f"Dependency metadata changed in {package}: {old} -> {new}")

    selected = [s for s in H.ADAPTERS if not only or s.slug == only]
    H.require(selected, f"Unknown adapter filter {only!r}")
    if workers is None:
        raw_w = os.environ.get("RAVIA_ANDROID_VERIFY_WORKERS", "").strip()
        workers = max(1, int(raw_w)) if raw_w else min(3, len(selected))
    workers = max(1, min(workers, len(selected)))
    if workers == 1 or len(selected) <= 1:
        for spec in selected:
            _verify_one_adapter_legacy(work, pre_dx3_feed, feed, version, spec)
    else:
        print(f"Verifying {len(selected)} Android adapters across {workers} worker(s)...", flush=True)
        with ThreadPoolExecutor(max_workers=workers) as pool:
            futs = {
                pool.submit(_verify_one_adapter_legacy, work, pre_dx3_feed, feed, version, spec): spec
                for spec in selected
            }
            errors = []
            for fut in as_completed(futs):
                spec = futs[fut]
                try:
                    fut.result()
                except BaseException as exc:
                    errors.append((spec.package, exc))
            if errors:
                pkg, exc = errors[0]
                if len(errors) > 1:
                    names = ", ".join(p for p, _ in errors)
                    print(f"error: {len(errors)} adapter checks failed ({names})", file=sys.stderr, flush=True)
                raise exc


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    modes = parser.add_subparsers(dest="mode", required=True)
    lean_cmd = modes.add_parser("lean")
    lean_cmd.add_argument("--only", choices=("core", "playback", "legacy-source", *(s.slug for s in H.ADAPTERS)))
    modes.add_parser("pack")
    sp_cmd = modes.add_parser("source-and-pack")
    sp_cmd.add_argument("--only", choices=("core", "playback", "legacy-source", *(s.slug for s in H.ADAPTERS)))
    packaged = modes.add_parser("legacy")
    packaged.add_argument("--previous-feed", required=True, type=Path)
    packaged.add_argument("--feed", required=True, type=Path)
    adapters_pkg = modes.add_parser("adapters-legacy")
    adapters_pkg.add_argument("--pre-dx3-feed", required=True, type=Path)
    adapters_pkg.add_argument("--feed", required=True, type=Path)
    adapters_pkg.add_argument("--manifest", default=None, type=Path)
    adapters_pkg.add_argument("--only", choices=tuple(s.slug for s in H.ADAPTERS))
    adapters_pkg.add_argument("--workers", type=int, default=None)
    adapters_all = modes.add_parser("adapters-all")
    adapters_all.add_argument("--pre-dx3-feed", required=True, type=Path)
    adapters_all.add_argument("--feed", required=True, type=Path)
    adapters_all.add_argument("--manifest", default=None, type=Path)
    adapters_all.add_argument("--only", choices=tuple(s.slug for s in H.ADAPTERS))
    adapters_all.add_argument("--workers", type=int, default=None)
    args = parser.parse_args()
    H.require(os.environ.get("RAVIA_RUN_ID"), "Use tools/validation/cleanup.py gate -- as in README.md")
    for key in ("RAVIA_REPO_ROOT", "RaviaRepoRoot"):
        os.environ.pop(key, None)
    if H.ANDROID_SDK.is_dir():
        H.COMMON.append(f"-p:AndroidSdkDirectory={H.ANDROID_SDK}")
    scratch = H.ROOT / "artifacts"
    scratch.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="android-consumer-", dir=scratch) as directory:
        work = Path(directory)
        for file in ("Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"):
            (work / file).write_text("<Project />")
        if args.mode == "lean":
            lean(work, only=args.only)
        elif args.mode == "pack":
            direct_pack(work)
            verify_three_references()
        elif args.mode == "source-and-pack":
            lean(work, only=args.only)
            (work / "direct-pack").mkdir(parents=True, exist_ok=True)
            direct_pack(work / "direct-pack")
            verify_three_references()
        elif args.mode == "legacy":
            legacy(work, args.previous_feed, args.feed)
        elif args.mode == "adapters-all":
            lean(work, only=args.only)
            (work / "direct-pack").mkdir(parents=True, exist_ok=True)
            (work / "adapters-legacy").mkdir(parents=True, exist_ok=True)
            direct_pack(work / "direct-pack")
            verify_three_references()
            adapters_legacy(work / "adapters-legacy", args.pre_dx3_feed, args.feed,
                            only=args.only, manifest_path=args.manifest, workers=args.workers)
        else:
            adapters_legacy(work, args.pre_dx3_feed, args.feed,
                            only=args.only, manifest_path=args.manifest, workers=args.workers)


if __name__ == "__main__":
    main()
