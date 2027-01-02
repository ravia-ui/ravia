#!/usr/bin/env python3
"""Live DX2 Step 1.5 job-graph builder, scheduler runner, and serial-vs-bounded reconciler.

Translates Step 1.4 plans or explicit managed suite lists into concrete build, fixture, test,
and reporting `jobs.Job` DAGs, executes them under `scheduler.Scheduler` with bounded resources
and machine-wide reservations, and reconciles exact case multisets, theory rows, canonical
outputs, and per-product coverage line sets against a 1-worker sequential reference.

Also provides `submit_jobs(...)`, the shared scheduler submission point for Lane C's Step 1.6
sample jobs (`sample_pilot.py`) so sample builds/publishes/exclusive smokes share the same
resource limits, reservations, and cancellation/reaping guarantees.

Opt-in CLI until W7; default `make ci`, `make coverage`, and `make aot-check*` remain unchanged.
"""

import argparse
from collections import Counter
import hashlib
import json
import os
from pathlib import Path
import posixpath
import subprocess
import sys
import tempfile
import threading

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes
import choice
import graph
import jobs as model
import live_helpers
import planner
import reservations
import runner
import scheduler

reconcile_runs = live_helpers.reconcile_runs
verify_scheduled_results = live_helpers.verify_scheduled_results
serialize_report = live_helpers.serialize_report
render_trial_markdown = live_helpers.render_trial_markdown
default_watch_dirs = live_helpers.default_watch_dirs
require_worktree_lock = live_helpers.require_worktree_lock
M6B_CRATE_PROJECTS = live_helpers.M6B_CRATE_PROJECTS
_dir_has_link_or_target = live_helpers.dir_has_link_or_target
_dir_source_inputs = live_helpers.dir_source_inputs
_csproj_inputs = live_helpers.csproj_inputs
_csproj_closure = live_helpers.csproj_closure
_cmd_restore = live_helpers.cmd_restore
_cmd_test_instrumented = live_helpers.cmd_test_instrumented
_resolve_coverlet_adapter_dir = live_helpers.resolve_coverlet_adapter_dir

ROOT = Path(__file__).resolve().parents[2]
CLEANUP_OWNER = "live-schedule"

SUITE_ALIASES = {
    "maps": "test.maps",
    "maplibre": "test.maplibre",
    "runtime": "test.runtime",
    "controls": "test.controls",
    "controls-rendering": "test.controls.rendering",
    "navigation": "test.navigation",
    "richtext": "test.richtext",
    "portable": "test.portable",
    "sqlite": "test.sqlite",
    "rust": "test.rust",
    "compiler": "test.compiler",
    "language-server": "test.language-server",
    "web": "test.web",
    "ravia": "test.ravia",
    "three": "test.three",
    "macos": "test.macos",
    "integration": "test.integration",
    "engine": "test.engine",
}

# Only suites with recorded quiet-host serial-vs-bounded overlap trials may overlap under DEFAULT_PROVEN (M9).
PROVEN_ISOLATED_SUITES = frozenset({
    "test.maps", "test.maplibre", "test.runtime", "test.controls",
})
ISOLATED_SUITES = PROVEN_ISOLATED_SUITES | frozenset({
    "test.sqlite", "test.portable", "test.compiler", "test.language-server", "test.web",
})
DEFAULT_PROVEN = frozenset({
    "managed-isolated-build",
    "managed-isolated-test",
})
_TOOLCHAIN_CACHE = {}


def resolve_suite(name, manifest):
    """Resolve a suite alias, check ID, or .csproj path to its manifest check ID."""
    key = name.strip()
    if key in manifest["checks"] and manifest["checks"][key].get("suite"):
        return key
    lower = key.lower()
    if lower in SUITE_ALIASES:
        check_id = SUITE_ALIASES[lower]
        if check_id in manifest["checks"]:
            return check_id
    for check_id, item in manifest["checks"].items():
        if item.get("suite") and key in item.get("projects", ()):
            return check_id
    raise ValueError(f"Unknown test suite {name!r}")


def toolchain_fingerprint(root, *, include_rust=False):
    """Deterministic fingerprint of SDK version and shared root MSBuild configuration."""
    root = Path(root).resolve()
    cache_key = (str(root), bool(include_rust))
    if cache_key in _TOOLCHAIN_CACHE:
        return _TOOLCHAIN_CACHE[cache_key]
    h = hashlib.sha256()
    tools = [("dotnet", ["dotnet", "--version"])]
    if include_rust:
        tools.append(("rustc", ["rustc", "--version"]))
    for tool, args in tools:
        try:
            proc = subprocess.run(args, cwd=root, capture_output=True, text=True, timeout=30)
            ver = proc.stdout.strip() if proc.returncode == 0 else f"rc={proc.returncode}"
        except (OSError, subprocess.TimeoutExpired):
            ver = "unavailable"
        h.update(f"{tool}:{ver}\n".encode())
    for rel in ("global.json", "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"):
        p = root / rel
        if p.is_file():
            h.update(f"file:{rel}\0".encode())
            h.update(p.read_bytes())
            h.update(b"\n")
    fp = h.hexdigest()[:16]
    _TOOLCHAIN_CACHE[cache_key] = fp
    return fp


def _project_id(prefix, proj):
    return f"{prefix}.{Path(proj).stem}"


def _default_limits(workers, msbuild_nodes=1, memory_mb=None):
    workers = max(1, int(workers))
    msbuild_nodes = max(1, int(msbuild_nodes))
    cpu = os.cpu_count() or 4
    cores = min(cpu, max(workers, workers * msbuild_nodes))
    mem = memory_mb if memory_mb is not None else max(4096, workers * 2048)
    nested = max(msbuild_nodes, workers * msbuild_nodes)
    return model.Limits(workers=workers, cores=cores, memory_mb=mem, nested_workers=nested)


def _clean_build_env(env=None):
    base = runner.clean_env(os.environ if env is None else env)
    base["MSBUILDDISABLENODEREUSE"] = "1"
    base["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    base["DOTNET_NOLOGO"] = "1"
    return base


def build_suite_dag(root, suites, *, configuration="Debug", instrumented=False, filters=None,
                    expected_cases=None, msbuild_nodes=1, timeout=600.0, manifest=None,
                    tree=None, g=None, include_restore=True, strict_items=(), prep_projects=None,
                    exclude_build_dirs=False):
    """Build a validated `jobs.Job` DAG for managed test suites and optional strict/prep builds.

    Deduplicates compatible prerequisite builds (one build job per unique `Configuration`),
    uses project-specific `dotnet build --no-restore --no-dependencies` with disjoint `bin`/`obj`
    paths, and runs tests with `--no-build --no-restore` and private `--results-directory`.
    """
    root = Path(root).resolve()
    manifest = planner.load_manifest(root) if manifest is None else manifest
    tree = graph.work_tree(root) if tree is None else tree
    g = graph.build(tree, manifest) if g is None else g
    filters = dict(filters or {})
    expected_cases = dict(expected_cases or {})
    flavor = "instrumented" if instrumented else "ordinary"
    check_ids = [resolve_suite(s, manifest) for s in suites]
    strict_by_proj = {}
    for item in strict_items:
        subj = item.get("subject") or ""
        if subj.endswith(".csproj"):
            strict_by_proj[subj] = (f"{item['check']}:{Path(subj).stem}", item)
    prep_by_proj = dict(prep_projects or {})
    if not check_ids and not strict_by_proj and not prep_by_proj:
        raise ValueError("At least one test suite must be specified")

    suite_projects = {}
    need_rust = False
    for ck in check_ids:
        item = manifest["checks"][ck]
        if not item["projects"]:
            raise ValueError(f"Suite {ck} has no declared project")
        proj = item["projects"][0]
        suite_projects[ck] = proj
        if item.get("native_mode") == "Source":
            need_rust = True

    # Collect transitive managed .csproj closure for requested suites, strict builds, and preps.
    closure = set()
    direct_deps = {}
    stack = [*suite_projects.values(), *strict_by_proj.keys(), *prep_by_proj.keys()]
    while stack:
        proj = stack.pop()
        if proj in closure:
            continue
        closure.add(proj)
        deps = sorted(
            dst for dst, edge in g.references.get(proj, {}).items()
            if dst.endswith(".csproj") and edge.kind not in ("build order",)
        )
        direct_deps[proj] = deps
        stack.extend(deps)

    def _reaches_gpu(start):
        seen, q = set(), [start]
        while q:
            cur = q.pop()
            if cur in seen:
                continue
            seen.add(cur)
            if cur.startswith(("src/Ravia.Gpu/", "src/Ravia.Host")):
                return True
            q.extend(direct_deps.get(cur, ()))
        return False

    for proj, (_, sitem) in strict_by_proj.items():
        smode = sitem.get("native_mode")
        if smode == "Source" or (smode != "ManagedOnly" and _reaches_gpu(proj)):
            need_rust = True

    tc_fp = toolchain_fingerprint(root, include_rust=need_rust)

    all_dirs = {posixpath.dirname(p) for p in closure}
    shared_root_inputs = tuple(
        rel for rel in ("Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "global.json")
        if (root / rel).is_file()
    )

    jobs_list = []
    restore_id = None
    if include_restore:
        restore_id = "restore.managed"
        leaf_projects = sorted(set((*suite_projects.values(), *strict_by_proj.keys(), *prep_by_proj.keys())))
        obj_dirs = tuple(sorted(f"{posixpath.dirname(p)}/obj" for p in closure))
        assets = tuple(sorted(f"{posixpath.dirname(p)}/obj/project.assets.json" for p in closure))
        restore_cmd = (
            sys.executable, "-B", str(Path(__file__).resolve()), "_restore",
            "--tmp", "{job_tmp}", "--msbuild-nodes", str(msbuild_nodes), *leaf_projects,
        )
        jobs_list.append(model.Job(
            id=restore_id,
            kind="fixture",
            command=restore_cmd,
            inputs=(*shared_root_inputs, *sorted(closure)),
            configuration=model.Configuration(
                project="__restore__", configuration=configuration,
                native_mode="Source" if need_rust else "ManagedOnly",
                properties=(("msbuild_nodes", str(msbuild_nodes)),),
                flavor=flavor, toolchain=tc_fp,
            ),
            evidence=model.Evidence(),
            timeout=timeout,
            cleanup_owner=CLEANUP_OWNER,
            depends=(),
            outputs=assets,
            resources=model.Resources(
                cores=min(2, max(1, msbuild_nodes)),
                memory_mb=1024,
                nested_workers=msbuild_nodes,
                writes=obj_dirs,
                shared_writers=obj_dirs,
            ),
            job_class="managed-restore",
            estimate=15.0,
        ))

    def _build_job_id(proj):
        if proj in strict_by_proj:
            return strict_by_proj[proj][0]
        if proj in prep_by_proj:
            return prep_by_proj[proj]
        return _project_id("build", proj)

    # Build each compatible project ONCE per run.
    suite_by_proj = {proj: ck for ck, proj in suite_projects.items()}
    all_suites_proven = bool(check_ids) and all(ck in PROVEN_ISOLATED_SUITES for ck in check_ids)
    build_configs = {}
    for proj in sorted(closure):
        proj_dir = posixpath.dirname(proj)
        is_suite = proj in suite_by_proj
        is_strict = proj in strict_by_proj
        is_prep = proj in prep_by_proj
        suite_ck = suite_by_proj.get(proj)
        check_meta = manifest["checks"].get(suite_ck, {}) if suite_ck else {}
        if is_suite:
            nmode = check_meta.get("native_mode") or "ManagedOnly"
            is_isolated = suite_ck in ISOLATED_SUITES and nmode != "Source"
            is_proven_build = suite_ck in PROVEN_ISOLATED_SUITES and nmode != "Source"
        elif is_strict:
            sitem = strict_by_proj[proj][1]
            nmode = sitem.get("native_mode") or ("Source" if (need_rust and _reaches_gpu(proj)) else "ManagedOnly")
            is_isolated = nmode != "Source"
            is_proven_build = False
        else:
            nmode = "Source" if (need_rust and proj.startswith(("src/Ravia.Gpu/", "src/Ravia.Host"))) else "ManagedOnly"
            is_isolated = nmode != "Source"
            is_proven_build = is_isolated and all_suites_proven and not is_prep

        props = (("msbuild_nodes", str(msbuild_nodes)),)
        if is_strict:
            props = (*props, ("TreatWarningsAsErrors", "true"))
        cfg = model.Configuration(
            project=proj,
            configuration=configuration,
            framework=check_meta.get("framework") or "net11.0",
            rid=check_meta.get("rid"),
            features=tuple(check_meta.get("features", ())),
            native_mode=nmode,
            properties=props,
            flavor=flavor,
            toolchain=tc_fp,
        )
        build_configs[proj] = cfg
        deps = [*(("restore.managed",) if restore_id else ()), *(_build_job_id(d) for d in direct_deps[proj])]
        dep_bins = tuple(f"{posixpath.dirname(d)}/bin/{configuration}" for d in direct_deps[proj])
        cmd = [
            "dotnet", "build", proj,
            "-c", configuration,
            "--no-restore", "--no-dependencies",
            f"-m:{msbuild_nodes}", "-nr:false", "--nologo",
        ]
        if is_strict:
            cmd.append("-p:TreatWarningsAsErrors=true")
        if nmode and nmode != "none":
            cmd.append(f"-p:RaviaNativeMode={nmode}")
        writes = (f"{proj_dir}/obj",)
        shared_w = (f"{proj_dir}/obj",) if include_restore else ()
        if not is_isolated:
            writes = (*writes, "native/target")
            shared_w = (*shared_w, "native/target")
        if proj in M6B_CRATE_PROJECTS and (root / "samples/Ravia.Samples.M6b/rust").is_dir():
            writes = (*writes, "samples/Ravia.Samples.M6b/rust/target")
            shared_w = (*shared_w, "samples/Ravia.Samples.M6b/rust/target")
        if is_strict or is_prep:
            job_class = "unclassified"
        else:
            job_class = (
                "managed-isolated-build" if is_proven_build
                else ("managed-untrialed-build" if is_isolated else "engine-build")
            )
        jobs_list.append(model.Job(
            id=_build_job_id(proj),
            kind="build",
            command=tuple(cmd),
            inputs=(
                *shared_root_inputs,
                *_csproj_inputs(root, proj, all_dirs, exclude_build_dirs=exclude_build_dirs),
                *dep_bins,
            ),
            configuration=cfg,
            evidence=model.Evidence(),
            timeout=timeout,
            cleanup_owner=CLEANUP_OWNER,
            depends=tuple(deps),
            outputs=(f"{proj_dir}/bin/{configuration}",),
            resources=model.Resources(
                cores=max(1, msbuild_nodes),
                memory_mb=1024 if is_isolated else 2048,
                nested_workers=msbuild_nodes,
                writes=writes,
                shared_writers=shared_w,
            ),
            job_class=job_class,
            estimate=8.0 if is_suite else 10.0,
        ))

    # One test job per requested suite, depending ONLY on its own build job (no global barrier).
    allowed_skips = tuple(manifest.get("allowed_skips", {}).keys())
    for ck in check_ids:
        proj = suite_projects[ck]
        proj_dir = posixpath.dirname(proj)
        suite_name = Path(proj).stem
        item = manifest["checks"][ck]
        nmode = item.get("native_mode") or "ManagedOnly"
        is_isolated = ck in ISOLATED_SUITES and nmode != "Source"
        is_proven_test = ck in PROVEN_ISOLATED_SUITES and nmode != "Source"
        flt = filters.get(ck) or filters.get(suite_name)
        tfm = item.get("framework") or "net11.0"
        if instrumented:
            # Coverlet instruments DLLs/PDBs in place during test execution; run against a private
            # per-job copy under {job_tmp} so build outputs stay immutable and safe for overlap.
            cmd = [
                sys.executable, "-B", str(Path(__file__).resolve()), "_test_instrumented",
                "--bin-dir", f"{proj_dir}/bin/{configuration}/{tfm}",
                "--assets", f"{proj_dir}/obj/project.assets.json",
                "--assembly", f"{suite_name}.dll",
                "--tmp", "{job_tmp}",
                "--results", "{job_results}",
            ]
            if flt:
                cmd.extend(["--filter", flt])
        else:
            cmd = [
                "dotnet", "test", proj,
                "--no-build", "--no-restore",
                "-c", configuration,
                "-m:1", "-nr:false", "--nologo",
                "--logger", "trx",
                "--results-directory", "{job_results}",
            ]
            if nmode and nmode != "none":
                cmd.append(f"-p:RaviaNativeMode={nmode}")
            if flt:
                cmd.extend(["--filter", flt])
        exp = expected_cases.get(ck) or expected_cases.get(suite_name)
        if exp is not None:
            evidence = model.Evidence.of_cases(suite_name, exp, allowed_skips=allowed_skips, coverage=instrumented)
        else:
            evidence = model.Evidence.discovered(suite_name, allowed_skips=allowed_skips, coverage=instrumented)
        jobs_list.append(model.Job(
            id=ck,
            kind="test",
            command=tuple(cmd),
            inputs=(f"{proj_dir}/bin/{configuration}", proj),
            configuration=build_configs[proj],
            evidence=evidence,
            timeout=timeout,
            cleanup_owner=CLEANUP_OWNER,
            depends=(_build_job_id(proj),),
            outputs=(),
            resources=model.Resources(
                cores=1,
                memory_mb=1536 if instrumented else 1024,
                nested_workers=0,
            ),
            job_class=(
                "managed-isolated-test" if is_proven_test
                else ("managed-untrialed-test" if is_isolated else "engine-test")
            ),
            estimate=20.0 if instrumented else 10.0,
        ))
    return jobs_list


def selected_plan_items(root, plan, manifest, *, mode="affected"):
    """Return the ordered manifest check items selected by `mode` (`quick` or `affected`)."""
    root = Path(root).resolve()
    if mode == "quick":
        return list(choice.quick(plan, manifest, root).chosen.values())
    return list(plan["checks"])


def _other_job_writes(root, ck, proj, cat, g, built_projects=()):
    """Declare real write roots for sequential non-suite jobs so default watch checks pass (M11/M15/L15)."""
    if ck in ("fmt.rust", "fmt.m6b"):
        return ()
    built_set = set(built_projects)
    writes = set()
    projects = [p.split("#", 1)[0] for p in (cat.get("projects") or ())]
    if proj and proj not in projects:
        projects.append(proj.split("#", 1)[0])
    for arg in (cat.get("command") or ()):
        if isinstance(arg, str) and arg.endswith(".csproj") and (root / arg).is_file() and arg not in projects:
            projects.append(arg)
    if ck == "fmt.managed":
        # dotnet format restores and loads the subject project + references, writing into their obj/ folders (M15).
        for cur in _csproj_closure(root, projects, g):
            pdir = posixpath.dirname(cur)
            if pdir:
                writes.add(f"{pdir}/obj")
        return tuple(sorted(p for p in writes if not model.misnamed(p)))
    if ck.startswith(("test.native.", "rust.", "aot.")):
        if ck.startswith("aot.") or any(p == "native/Cargo.toml" or p.startswith("native/") for p in projects if p.endswith("Cargo.toml")):
            if (root / "native").is_dir():
                writes.add("native/target")
        if "m6b" in ck.lower() or any("Ravia.Samples.M6b/rust" in p for p in projects):
            if (root / "samples/Ravia.Samples.M6b/rust").is_dir():
                writes.add("samples/Ravia.Samples.M6b/rust/target")
    if ck in ("prep.bindings-sample", "prep.bindings-tests"):
        if (root / "samples/Ravia.Samples.M6b/rust").is_dir():
            writes.add("samples/Ravia.Samples.M6b/rust/target")
        for cur in projects:
            if cur.endswith(".csproj"):
                pdir = posixpath.dirname(cur)
                if pdir:
                    writes.add(f"{pdir}/obj")
        return tuple(sorted(p for p in writes if not model.misnamed(p)))
    if ck == "docs.build":
        for rel in ("learn/obj", "learn/_site", "learn/.astro", "learn/api"):
            writes.add(rel)
        for cur in _csproj_closure(root, projects, g):
            pdir = posixpath.dirname(cur)
            if pdir:
                writes.add(f"{pdir}/obj")
        return tuple(sorted(p for p in writes if not model.misnamed(p)))
    if ck.startswith(("prep.", "build.", "compile.", "web.", "package.", "aot.")):
        for cur in _csproj_closure(root, projects, g):
            pdir = posixpath.dirname(cur)
            if pdir:
                writes.add(f"{pdir}/obj")
                if cur not in built_set:
                    writes.add(f"{pdir}/bin")
    return tuple(sorted(p for p in writes if not model.misnamed(p)))


def plan_to_jobs(root, plan, manifest, *, mode="affected", instrumented=False, msbuild_nodes=1,
                 timeout=600.0, tree=None, g=None):
    """Translate a Step 1.4 `planner.plan()` result into concrete `jobs.Job` objects."""
    root = Path(root).resolve()
    tree = graph.work_tree(root) if tree is None else tree
    g = graph.build(tree, manifest) if g is None else g
    items = selected_plan_items(root, plan, manifest, mode=mode)
    managed_suites = []
    suite_filters = {}
    strict_items = []
    other_items = []
    for item in items:
        ck = item["check"]
        cat = manifest["checks"].get(ck, {})
        if cat.get("suite") and cat.get("projects") and cat["projects"][0].endswith(".csproj"):
            managed_suites.append(ck)
            if item.get("filter"):
                suite_filters[ck] = item["filter"]
        elif ck == "build.strict" and (item.get("subject") or "").endswith(".csproj"):
            strict_items.append(item)
        else:
            other_items.append(item)

    # Check if any other_item needs prep.compiler while managed_suites/strict_items are building.
    need_compiler_prep = False
    for item in other_items:
        cat = manifest["checks"][item["check"]]
        subject = item.get("subject") or ""
        deps = (*((cat.get("depends") or ())), *((cat.get("depends_for") or {}).get(subject, ())))
        if "prep.compiler" in deps:
            need_compiler_prep = True

    jobs_list = []
    emitted_preps = {}
    if managed_suites or strict_items:
        prep_projects = {"src/Ravia.Compiler/Ravia.Compiler.csproj": "prep.compiler"} if need_compiler_prep else None
        has_competing_obj_writer = any(
            it["check"] in ("fmt.managed", "docs.build")
            or it["check"].startswith(("web.", "package.", "aot.", "compile.", "prep."))
            for it in other_items
        )
        jobs_list.extend(build_suite_dag(
            root, managed_suites, instrumented=instrumented, filters=suite_filters,
            msbuild_nodes=msbuild_nodes, timeout=timeout, manifest=manifest, tree=tree, g=g,
            strict_items=strict_items, prep_projects=prep_projects,
            exclude_build_dirs=has_competing_obj_writer,
        ))
        if need_compiler_prep:
            emitted_preps["prep.compiler"] = "prep.compiler"

    built_projects = {
        j.configuration.project for j in jobs_list
        if j.kind == "build" and j.configuration.project.endswith(".csproj")
    }
    tc_fp = toolchain_fingerprint(root, include_rust=any(i["check"].startswith(("fmt.rust", "rust.", "test.native.")) for i in other_items))

    def _ensure_prep(prep_id):
        if prep_id in emitted_preps:
            return emitted_preps[prep_id]
        prep_cat = manifest["checks"].get(prep_id)
        if not prep_cat or not prep_cat.get("command"):
            return None
        raw_prep_inputs = []
        for p in (prep_cat.get("projects") or ()):
            if "#" in p or not (root / p).exists():
                continue
            if p.endswith("/Cargo.toml"):
                raw_prep_inputs.extend(_dir_source_inputs(root, Path(p).parent.as_posix()))
            else:
                raw_prep_inputs.append(p)
        prep_inputs = tuple(sorted(set(raw_prep_inputs))) or ("Makefile",)
        prep_writes = _other_job_writes(root, prep_id, "", prep_cat, g, built_projects)
        prep_res = model.Resources(
            cores=1, memory_mb=1024, nested_workers=1,
            writes=prep_writes, shared_writers=prep_writes,
        ) if prep_writes else None
        jobs_list.append(model.Job(
            id=prep_id,
            kind="build",
            command=tuple(runner.direct_command(prep_cat["command"])),
            inputs=prep_inputs,
            configuration=model.Configuration(
                project=(prep_cat.get("projects") or [prep_id])[0],
                configuration="Debug",
                flavor="ordinary",
                toolchain=tc_fp,
            ),
            evidence=model.Evidence(),
            timeout=timeout,
            cleanup_owner=CLEANUP_OWNER,
            resources=prep_res,
            job_class="unclassified",
            estimate=10.0,
            cwd=prep_cat.get("cwd") or ".",
        ))
        emitted_preps[prep_id] = prep_id
        return prep_id

    for idx, item in enumerate(other_items):
        ck = item["check"]
        cat = manifest["checks"][ck]
        subject = item.get("subject") or ""
        jid = f"{ck}:{Path(subject).stem}" if subject else ck
        if any(j.id == jid for j in jobs_list):
            jid = f"{jid}-{idx}"
        cmd_list = runner.direct_command(item["command"])
        exp_flav = live_helpers.native_flavor.expected_flavor_for_check(cat)
        if exp_flav is not None and live_helpers.results._unwrap_command(cmd_list)[:1] == ["cargo"]:
            cmd_list = live_helpers.native_flavor.instrument_cargo_workspace_command(cmd_list, exp_flav)
        cmd = tuple(cmd_list)
        proj = subject or (cat["projects"][0] if cat["projects"] else ck)
        dep_ids = []
        for dep_ck in cat.get("depends") or ():
            dep_jid = _ensure_prep(dep_ck)
            if dep_jid and dep_jid not in dep_ids:
                dep_ids.append(dep_jid)
        for dep_ck in (cat.get("depends_for") or {}).get(subject, ()):
            dep_jid = _ensure_prep(dep_ck)
            if dep_jid and dep_jid not in dep_ids:
                dep_ids.append(dep_jid)
        raw_inputs = []
        for p in (cat.get("projects") or ()):
            if "#" in p or not (root / p).exists():
                continue
            # Watch the crate source entries (excluding target/ symlinks) so mid-run Rust edits mark stale.
            if p.endswith("/Cargo.toml"):
                raw_inputs.extend(_dir_source_inputs(root, Path(p).parent.as_posix()))
            else:
                raw_inputs.append(p)
        inputs = tuple(sorted(set(raw_inputs))) or ("Makefile",)
        job_writes = _other_job_writes(root, ck, proj, cat, g, built_projects)
        job_res = model.Resources(
            cores=1, memory_mb=1024, nested_workers=1,
            writes=job_writes, shared_writers=job_writes,
        ) if job_writes else None
        cfg_project = f"{proj}#format" if ck.startswith("fmt.") else proj
        # Keep non-managed checks (including test.native.*) on the sequential unproven fallback until
        # per-class overlap, isolation, and native cargo-package scheduler evidence are verified.
        jobs_list.append(model.Job(
            id=jid,
            kind="report",
            command=cmd,
            inputs=inputs,
            configuration=model.Configuration(
                project=cfg_project, configuration=item.get("configuration") or "Debug",
                native_mode=item.get("native_mode"), features=tuple(item.get("features") or ()),
                flavor="instrumented" if instrumented else "ordinary", toolchain=tc_fp,
            ),
            evidence=model.Evidence(),
            timeout=timeout,
            cleanup_owner=CLEANUP_OWNER,
            depends=tuple(dep_ids),
            resources=job_res,
            job_class="unclassified",
            estimate=15.0,
            cwd=item.get("cwd") or ".",
        ))
    return jobs_list


def submit_jobs(root, job_list, *, limits=None, proven=(), cleanups=None, reserve_dir=None,
                env=None, order="chain", cancel=None, wait_limit=None, watch=None,
                observer=None, inventories=None, poll=0.02):
    """Shared scheduler entry point (used by live 1.5 runs and Lane C's 1.6 `sample_pilot.py`)."""
    root = Path(root).resolve()
    limits = limits or _default_limits(workers=1)
    effective_watch = default_watch_dirs(root, job_list) if watch is None else tuple(watch)
    merged_cleanups = {CLEANUP_OWNER: lambda: None, **(cleanups or {})}
    space = reservations.Reservations(reserve_dir or reservations.default_folder(), root)
    sched = scheduler.Scheduler(
        root,
        job_list,
        env=_clean_build_env(env),
        cleanups=merged_cleanups,
        reserve=space,
        limits=limits,
        proven=proven,
        inventories=inventories,
        cancel=cancel or threading.Event(),
        order=order,
        watch=effective_watch,
        observer=observer,
        poll=poll,
        wait_limit=wait_limit,
    )
    return sched.run()


def _extract_expected_cases(report):
    expected = {}
    for name, rec in report.get("jobs", {}).items():
        if rec.get("kind") == "test" and isinstance(rec.get("cases"), Counter) and rec["cases"]:
            expected[name] = rec["cases"]
    return expected


def _suite_run_items(suites, manifest):
    """Build synthetic `run_items` for `verify_scheduled_results` from explicit suite names (H18)."""
    items = []
    for raw in suites:
        ck = resolve_suite(raw, manifest)
        spec = manifest["checks"][ck]
        items.append({
            "check": ck, "subject": "", "command": list(spec["command"]),
            "cwd": spec.get("cwd", "."), "filter": None,
        })
    return items


def run_trial(root, suites, workers_list, *, modes=("plain",), msbuild_nodes=1,
              order="chain", out_dir=None, reserve_dir=None, configuration="Debug",
              timeout=600.0, warmup=True):
    """Run serial (workers=1) vs bounded (workers=N) live scheduling trials and reconcile results."""
    root = Path(root).resolve()
    workers_list = [int(w) for w in workers_list]
    if 1 not in workers_list:
        workers_list = [1, *workers_list]
    manifest = planner.load_manifest(root)
    tree = graph.work_tree(root)
    g = graph.build(tree, manifest)
    suite_items = _suite_run_items(suites, manifest)

    trial = {"root": str(root), "suites": list(suites), "workers": workers_list, "modes": {}, "ok": True}
    for mode_name in modes:
        instrumented = mode_name == "instrumented"
        warmup_seconds = None
        if warmup:
            # Unmeasured warm-up so workers=1 and workers=N compare on matched warm build state (M10).
            warm_dag = build_suite_dag(
                root, suites, configuration=configuration, instrumented=instrumented,
                msbuild_nodes=msbuild_nodes, timeout=timeout, manifest=manifest, tree=tree, g=g,
            )
            warm_rep = submit_jobs(
                root, warm_dag, limits=_default_limits(workers=1, msbuild_nodes=msbuild_nodes),
                proven=(), reserve_dir=reserve_dir, order=order,
            )
            verify_scheduled_results(warm_rep, suite_items, manifest=manifest)
            warmup_seconds = warm_rep["wall_seconds"]
            if warm_rep["outcome"] != "passed":
                trial["ok"] = False

        mode_runs = {}
        reconciliations = {}
        expected_cases = None
        # Ensure workers=1 always executes or reconciles against every bounded run regardless of input order (L1).
        ordered_workers = [1, *[w for w in workers_list if w != 1]]
        for workers in ordered_workers:
            dag = build_suite_dag(
                root, suites, configuration=configuration, instrumented=instrumented,
                expected_cases=expected_cases, msbuild_nodes=msbuild_nodes, timeout=timeout,
                manifest=manifest, tree=tree, g=g,
            )
            proven = () if workers == 1 else DEFAULT_PROVEN
            limits = _default_limits(workers=workers, msbuild_nodes=msbuild_nodes)
            report = submit_jobs(
                root, dag, limits=limits, proven=proven, reserve_dir=reserve_dir, order=order,
            )
            verify_scheduled_results(report, suite_items, manifest=manifest)
            mode_runs[str(workers)] = report
            if report["outcome"] != "passed":
                trial["ok"] = False
            if workers == 1:
                expected_cases = _extract_expected_cases(report)

        ref_report = mode_runs["1"]
        for workers in workers_list:
            if workers == 1:
                continue
            rec = reconcile_runs(ref_report, mode_runs[str(workers)])
            reconciliations[str(workers)] = rec
            if not rec["ok"]:
                trial["ok"] = False

        trial["modes"][mode_name] = {
            "warmup_seconds": warmup_seconds,
            "runs": {str(w): serialize_report(mode_runs[str(w)]) for w in workers_list},
            "reconciliations": reconciliations,
        }

    if out_dir is not None:
        out_path = Path(out_dir)
        out_path.mkdir(parents=True, exist_ok=True)
        (out_path / "trial-summary.json").write_text(json.dumps(trial, indent=2) + "\n", encoding="utf-8")
        (out_path / "trial-summary.md").write_text(render_trial_markdown(trial), encoding="utf-8")
    return trial


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    sub = parser.add_subparsers(dest="command", required=True)

    tr = sub.add_parser("trial", help="Run serial (1) vs bounded (2, 3) trials with reconciliation")
    tr.add_argument("--root", type=Path, default=ROOT)
    tr.add_argument("--suites", required=True, help="Comma-separated suites, e.g. maps,maplibre,runtime,controls")
    tr.add_argument("--workers", default="1,2,3", help="Comma-separated worker counts (1 is always included)")
    tr.add_argument("--instrumented", action="store_true", help="Run coverage-instrumented mode only")
    tr.add_argument("--both", action="store_true", help="Run both plain and instrumented modes")
    tr.add_argument("--msbuild-nodes", type=int, default=1)
    tr.add_argument("--order", choices=("chain", "feedback"), default="chain")
    tr.add_argument("--out", type=Path, default=None)
    tr.add_argument("--reserve-dir", type=Path, default=None)
    tr.add_argument("--configuration", default="Debug")

    rn = sub.add_parser("run", help="Run selected suites once under the live scheduler")
    rn.add_argument("--root", type=Path, default=ROOT)
    rn.add_argument("--suites", required=True)
    rn.add_argument("--workers", type=int, default=2)
    rn.add_argument("--instrumented", action="store_true")
    rn.add_argument("--msbuild-nodes", type=int, default=1)
    rn.add_argument("--order", choices=("chain", "feedback"), default="chain")
    rn.add_argument("--out", type=Path, default=None)
    rn.add_argument("--reserve-dir", type=Path, default=None)

    pr = sub.add_parser("plan-run", help="Translate a Step 1.4 plan into scheduled jobs and run (or --dry-run)")
    pr.add_argument("--root", type=Path, default=ROOT)
    pr.add_argument("--mode", choices=("quick", "affected"), default="affected")
    pr.add_argument("--base", default=None)
    pr.add_argument("--workers", type=int, default=2)
    pr.add_argument("--instrumented", action="store_true")
    pr.add_argument("--msbuild-nodes", type=int, default=1)
    pr.add_argument("--dry-run", action="store_true")
    pr.add_argument("--reserve-dir", type=Path, default=None)

    rs = sub.add_parser("_restore", help=argparse.SUPPRESS)
    rs.add_argument("--tmp", required=True)
    rs.add_argument("--msbuild-nodes", type=int, default=1)
    rs.add_argument("projects", nargs="+")

    ti = sub.add_parser("_test_instrumented", help=argparse.SUPPRESS)
    ti.add_argument("--bin-dir", required=True)
    ti.add_argument("--assets", default=None)
    ti.add_argument("--assembly", required=True)
    ti.add_argument("--tmp", required=True)
    ti.add_argument("--results", required=True)
    ti.add_argument("--filter", default=None)

    args = parser.parse_args(argv)
    if args.command == "_restore":
        return _cmd_restore(args)
    if args.command == "_test_instrumented":
        return _cmd_test_instrumented(args)

    if args.command == "trial":
        try:
            require_worktree_lock(args.root, "live_schedule trial")
        except PermissionError as exc:
            print(str(exc), file=sys.stderr)
            return 1
        suites = [s.strip() for s in args.suites.split(",") if s.strip()]
        workers = [int(w.strip()) for w in args.workers.split(",") if w.strip()]
        modes = ("plain", "instrumented") if args.both else (("instrumented",) if args.instrumented else ("plain",))
        result = run_trial(
            args.root, suites, workers, modes=modes, msbuild_nodes=args.msbuild_nodes,
            order=args.order, out_dir=args.out, reserve_dir=args.reserve_dir,
            configuration=args.configuration,
        )
        print(render_trial_markdown(result), end="")
        return 0 if result["ok"] else 1

    if args.command == "run":
        try:
            require_worktree_lock(args.root, "live_schedule run")
        except PermissionError as exc:
            print(str(exc), file=sys.stderr)
            return 1
        suites = [s.strip() for s in args.suites.split(",") if s.strip()]
        manifest = planner.load_manifest(args.root)
        dag = build_suite_dag(
            args.root, suites, instrumented=args.instrumented, msbuild_nodes=args.msbuild_nodes,
            manifest=manifest,
        )
        limits = _default_limits(workers=args.workers, msbuild_nodes=args.msbuild_nodes)
        proven = () if args.workers == 1 else DEFAULT_PROVEN
        report = submit_jobs(
            args.root, dag, limits=limits, proven=proven, reserve_dir=args.reserve_dir, order=args.order,
        )
        verify_scheduled_results(report, _suite_run_items(suites, manifest), manifest=manifest)
        payload = serialize_report(report)
        if args.out:
            args.out.parent.mkdir(parents=True, exist_ok=True)
            args.out.write_text(json.dumps(payload, indent=2) + "\n", encoding="utf-8")
        print(f"live_schedule: {report['outcome'].upper()} "
              f"(workers={args.workers}, wall={report['wall_seconds']:.2f}s, "
              f"overlaps={len(payload['overlaps'])})")
        return 0 if report["outcome"] == "passed" else 1

    if args.command == "plan-run":
        plan = planner.plan(args.root, args.base)
        manifest = planner.load_manifest(args.root)
        if plan["mode"] != "affected":
            print(f"plan-run: mode={plan['mode']} (nothing scheduled)")
            return 4 if plan["mode"] == "full" else 0
        run_items = selected_plan_items(args.root, plan, manifest, mode=args.mode)
        dag = plan_to_jobs(
            args.root, plan, manifest, mode=args.mode, instrumented=args.instrumented,
            msbuild_nodes=args.msbuild_nodes,
        )
        if args.dry_run:
            summary = [{"id": j.id, "kind": j.kind, "class": j.job_class, "depends": list(j.depends)} for j in dag]
            print(json.dumps(summary, indent=2))
            return 0
        try:
            require_worktree_lock(args.root, "live_schedule plan-run")
        except PermissionError as exc:
            print(str(exc), file=sys.stderr)
            return 1
        limits = _default_limits(workers=args.workers, msbuild_nodes=args.msbuild_nodes)
        proven = () if args.workers == 1 else DEFAULT_PROVEN
        report = submit_jobs(args.root, dag, limits=limits, proven=proven, reserve_dir=args.reserve_dir)
        verify_scheduled_results(report, run_items, manifest=manifest)
        # L16: compare full checkout fingerprint after plan-run so new top-level files mark stale even with fmt.managed.
        if plan.get("source") and changes.collect(args.root, args.base).fingerprint != plan["source"]:
            report["outcome"] = "stale"
            report.setdefault("problems", []).append("Checkout changed during plan-run")
        print(f"plan-run: {report['outcome'].upper()} (workers={args.workers}, wall={report['wall_seconds']:.2f}s)")
        if report["outcome"] == "stale":
            return 3
        return 0 if report["outcome"] == "passed" else 1
    return 2


if __name__ == "__main__":
    sys.exit(main())
