"""Shared verification, reconciliation, reporting, and subprocess helpers for live_schedule.py."""

from collections import Counter
import json
import os
from pathlib import Path
import posixpath
import shutil
import subprocess

import cleanup
import inventory
import jobs as model
import native_flavor
import results
import runner
import scheduler

COVERAGE_SINGLE_HIT = "DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.SingleHit=true"
M6B_CRATE_PROJECTS = frozenset({
    "samples/Ravia.Samples.M6b/Ravia.Samples.M6b.csproj",
    "tests/Ravia.Rust.Tests/Ravia.Rust.Tests.csproj",
})


def dir_has_link_or_target(root, rel_dir):
    """Whether `rel_dir` holds a folder symlink or a `target` directory (e.g. native/target, M6b rust/target)."""
    top = Path(root) / rel_dir
    if not top.is_dir():
        return False
    for folder, dirs, _ in os.walk(top):
        if "target" in dirs:
            return True
        kept = []
        for name in dirs:
            if name in ("bin", "obj", ".git", "node_modules"):
                continue
            if (Path(folder) / name).is_symlink():
                return True
            kept.append(name)
        dirs[:] = kept
    return False


def dir_source_inputs(root, rel_dir, *, exclude_build_dirs=False):
    """Return `rel_dir`, or its clean source entries when excluding build dirs / folder symlinks / `target/`."""
    if not exclude_build_dirs and not dir_has_link_or_target(root, rel_dir):
        return (rel_dir,)
    top = Path(root) / rel_dir
    if not top.is_dir():
        return (rel_dir,)
    found = []

    def walk_clean(cur_rel):
        cur_path = Path(root) / cur_rel
        for entry in sorted(cur_path.iterdir(), key=lambda p: p.name):
            name = entry.name
            if name in ("bin", "obj", "target", ".git") or name.startswith("."):
                continue
            child_rel = f"{cur_rel}/{name}"
            if entry.is_symlink():
                if not entry.is_dir():
                    found.append(child_rel)
                continue
            if entry.is_dir():
                if dir_has_link_or_target(root, child_rel):
                    walk_clean(child_rel)
                else:
                    found.append(child_rel)
            else:
                found.append(child_rel)

    walk_clean(rel_dir)
    return tuple(sorted(set(found))) or (rel_dir,)


def csproj_inputs(root, proj, all_dirs, *, exclude_build_dirs=False):
    """Project input path(s); keeps the project folder when safe so new top-level files mark stale (L16)."""
    proj_dir = posixpath.dirname(proj)
    nested_other = any(other != proj_dir and other.startswith(proj_dir + "/") for other in all_dirs)
    if not nested_other:
        return dir_source_inputs(root, proj_dir, exclude_build_dirs=exclude_build_dirs)
    found = [proj]
    for ext in ("*.cs", "*.razor", "*.ravia", "*.props", "*.targets"):
        cand = f"{proj_dir}/{ext}"
        if model.files_of(root, cand):
            found.append(cand)
    return tuple(sorted(set(found)))


def csproj_closure(root, seeds, g):
    """Return all `.csproj` paths transitively referenced by `seeds` (excluding build-order edges)."""
    stack = [p for p in seeds if p.endswith(".csproj") and (root / p).is_file()]
    seen = set()
    while stack:
        cur = stack.pop()
        if cur in seen:
            continue
        seen.add(cur)
        for dst, edge in g.references.get(cur, {}).items():
            if dst.endswith(".csproj") and edge.kind not in ("build order",) and dst not in seen:
                stack.append(dst)
    return sorted(seen)


def default_watch_dirs(root, job_list):
    """Derive watched output directories for undeclared-writer detection (M4)."""
    root = Path(root).resolve()
    watched = set()
    need_native = False
    for job in job_list:
        proj = (job.configuration.project or "").split("#", 1)[0]
        if proj.endswith(".csproj"):
            pdir = posixpath.dirname(proj)
            if pdir:
                watched.add(f"{pdir}/bin")
                watched.add(f"{pdir}/obj")
        if proj.endswith("Cargo.toml") or any(
            p == "native/target" or p.startswith("native/target/")
            for p in (*job.inputs, *job.written)
        ):
            need_native = True
        for path in (*job.inputs, *job.written):
            if path.endswith(".csproj"):
                pdir = posixpath.dirname(path)
                if pdir:
                    watched.add(f"{pdir}/bin")
                    watched.add(f"{pdir}/obj")
    if need_native and (root / "native").is_dir():
        watched.add("native/target")
    return tuple(sorted(p for p in watched if not model.misnamed(p)))


def require_worktree_lock(root, command_label):
    """Require the cleanup.py gate worktree lock before building into the checkout (M5)."""
    run_id = os.environ.get("RAVIA_RUN_ID", "")
    if not run_id or not cleanup.Workspace(Path(root).resolve()).inside(run_id):
        raise PermissionError(
            f"Nothing was run for {command_label}. Start this via "
            f"`python3 -B tools/validation/cleanup.py gate -- ...` (or the Make target), "
            f"which holds the worktree lock and removes Rust output afterwards."
        )


def _item_lookup(run_items):
    lookup = {}
    for item in run_items:
        ck = item["check"]
        subject = item.get("subject") or ""
        if subject:
            lookup[f"{ck}:{Path(subject).stem}"] = item
        lookup.setdefault(ck, item)
    return lookup


def reconcile_runs(reference, candidate):
    """Reconcile a bounded concurrent run against a 1-worker sequential reference."""
    problems = list(scheduler.compare(reference, candidate))
    ref_cov = reference.get("coverage_lines")
    cand_cov = candidate.get("coverage_lines")
    if (ref_cov is None) != (cand_cov is None):
        problems.append("Merged coverage_lines present in only one of the two runs")
    elif ref_cov is not None:
        fwd = inventory.reconcile_coverage_sets(ref_cov, cand_cov)
        rev = inventory.reconcile_coverage_sets(cand_cov, ref_cov)
        problems.extend(f"Merged coverage (ref->cand): {p}" for p in fwd["problems"])
        problems.extend(f"Merged coverage (cand->ref): {p}" for p in rev["problems"])
    per_suite = {}
    for name, rec in sorted(candidate.get("jobs", {}).items()):
        if rec.get("kind") == "test":
            cases = rec.get("cases") or Counter()
            count = sum(cases.values())
            per_suite[name] = count
            if count == 0:
                problems.append(f"{name}: executed 0 test cases")
    return {
        "ok": not problems,
        "problems": problems,
        "reference_workers": reference.get("workers"),
        "candidate_workers": candidate.get("workers"),
        "total_cases": sum(per_suite.values()),
        "per_suite_cases": per_suite,
        "coverage_assemblies": len(cand_cov) if cand_cov else 0,
        "overlaps": sorted(sorted(pair) for pair in scheduler.overlaps(candidate)),
    }


def verify_scheduled_results(sched_report, run_items, manifest=None):
    """Enforce TRX filter-bounds, cargo-package, cargo, and node evidence rules on scheduled runs (M2/M13)."""
    extra_problems = []
    plan_by_id = _item_lookup(run_items)
    allowed_skips = (manifest or {}).get("allowed_skips", {})
    checks_meta = (manifest or {}).get("checks", {})
    for jid, rec in sched_report.get("jobs", {}).items():
        item = plan_by_id.get(jid) or plan_by_id.get(jid.split(":", 1)[0])
        if not item:
            continue
        cmd = runner.direct_command(item["command"])
        src_kind = results.kind(cmd)
        check_spec = checks_meta.get(item["check"], {})
        projects = check_spec.get("projects", ())
        expected_flavor = native_flavor.expected_flavor_for_check(check_spec) if manifest is not None else None
        expected_mode = check_spec.get("native_mode") if manifest is not None else None
        log_text = rec.get("full_log") if rec.get("full_log") is not None else rec.get("log", "")
        ev = None
        job_problems = []
        if src_kind == "trx" and rec.get("cases") is not None:
            # jobs.read_cases() keys are 3-tuples (assembly, method, case_identity); extract method names.
            method_names = {
                (key[1] if isinstance(key, tuple) and len(key) >= 2 else str(key))
                for key in rec["cases"].keys()
            }
            assemblies = {}
            for key, count in rec["cases"].items():
                if isinstance(key, tuple) and len(key) >= 1 and key[0]:
                    asm = key[0].lower()
                    assemblies[asm] = assemblies.get(asm, 0) + count
            ev = results.Evidence(
                source="trx",
                executed=sum(rec["cases"].values()),
                assemblies=assemblies,
                names=method_names,
            )
            if expected_flavor is not None:
                obs_flavor = rec.get("native_flavor")
                rec["expected_native_flavor"] = expected_flavor
                if not isinstance(obs_flavor, dict):
                    ev.problems.append(
                        f"Missing native_flavor inspection for scheduled suite {item['check']} "
                        f"(expected {expected_flavor!r})"
                    )
                else:
                    ev.native_flavor = obs_flavor.get("flavor")
                    ev.expected_native_flavor = expected_flavor
                    ev.problems.extend(obs_flavor.get("problems") or ())
                    suite_stem = Path(projects[0]).stem if projects else item["check"]
                    ev.problems.extend(native_flavor.verify_suite_flavors(
                        {suite_stem: obs_flavor},
                        {suite_stem: expected_flavor},
                        [suite_stem],
                        expected_modes={suite_stem: expected_mode} if expected_mode else None,
                    ))
            rec["tests"] = ev.report()
            if rec.get("status") == "passed":
                job_problems = results.judge(
                    ev, projects, item.get("filter"), allowed_skips, expected_flavor=expected_flavor
                )
                if item.get("filter"):
                    job_problems += results.check_executed_filter_bounds(ev, expected_filter=item["filter"])
        elif src_kind == "cargo-package":
            crate, features, target = results.extract_cargo_expectation(cmd, item)
            unwrapped = results._unwrap_command(cmd)
            ev = results.read_cargo_package(
                log_text,
                expected_crate=crate,
                expected_features=features or None,
                expected_target=target,
                allow_filtered=bool(item.get("filter")),
                require_metadata=unwrapped[:1] == ["make"] and bool(results.NATIVE_TEST_TARGETS.intersection(unwrapped[1:])),
            )
            if expected_flavor is not None:
                rec["expected_native_flavor"] = expected_flavor
                rec["native_flavor"] = {
                    "flavor": ev.native_flavor, "features": list(ev.features), "verified_by": "cargo-metadata"
                }
            rec["tests"] = ev.report()
            if rec.get("status") == "passed":
                job_problems = results.judge(
                    ev, projects, item.get("filter"), allowed_skips, expected_flavor=expected_flavor
                )
                if item.get("filter"):
                    job_problems += results.check_executed_filter_bounds(ev, expected_filter=item["filter"])
        elif src_kind in ("cargo", "node"):
            ev = results.read_log(src_kind, log_text)
            if src_kind == "cargo" and expected_flavor is not None:
                ws = native_flavor.verify_cargo_workspace_command(
                    cmd, log_text, expected_flavor, check_spec.get("features", ())
                )
                rec["expected_native_flavor"] = expected_flavor
                rec["native_flavor"] = ws
                ev.native_flavor = ws["flavor"]
                ev.expected_native_flavor = expected_flavor
                ev.problems.extend(ws["problems"])
            rec["tests"] = ev.report()
            if rec.get("status") == "passed":
                job_problems = results.judge(
                    ev, projects, item.get("filter"), allowed_skips,
                    expected_flavor=expected_flavor if src_kind == "cargo" else None,
                )
        elif expected_flavor is not None and results._unwrap_command(cmd)[:1] == ["cargo"]:
            ws = native_flavor.verify_cargo_workspace_command(
                cmd, log_text, expected_flavor, check_spec.get("features", ())
            )
            rec["expected_native_flavor"] = expected_flavor
            rec["native_flavor"] = ws
            if rec.get("status") == "passed":
                job_problems = list(ws["problems"])

        if job_problems:
            rec["status"] = "failed"
            rec.setdefault("problems", []).extend(job_problems)
            extra_problems.extend(job_problems)
    if extra_problems and sched_report.get("outcome") == "passed":
        sched_report["outcome"] = "failed"
        sched_report.setdefault("problems", []).extend(extra_problems)
    return extra_problems


def serialize_report(report):
    """Convert an in-memory Scheduler report (with tuple-keyed Counter cases) into JSON-safe dicts."""
    out = dict(report)
    jobs_out = {}
    for name, rec in sorted(report.get("jobs", {}).items()):
        item = dict(rec)
        item.pop("full_log", None)
        cases = item.get("cases")
        if isinstance(cases, Counter):
            item["cases"] = [
                {"assembly": a, "method": m, "case_identity": c, "count": n}
                for (a, m, c), n in sorted(cases.items())
            ]
        jobs_out[name] = item
    out["jobs"] = jobs_out
    out["overlaps"] = sorted(sorted(pair) for pair in scheduler.overlaps(report))
    return out


def render_trial_markdown(trial):
    lines = [
        "# DX2 Step 1.5 Live Scheduler Trial Summary",
        "",
        f"- **Suites:** `{', '.join(trial['suites'])}`",
        f"- **Workers tested:** `{', '.join(map(str, trial['workers']))}`",
        f"- **Overall verdict:** `{'PASS' if trial['ok'] else 'FAIL'}`",
        "",
    ]
    for mode_name, data in trial["modes"].items():
        warm = data.get("warmup_seconds")
        warm_line = (
            f"- **Unmeasured warm-up:** `{warm:.2f} s` (`workers=1`)"
            if warm is not None else "- **Unmeasured warm-up:** `disabled`"
        )
        lines.extend([
            f"## Mode: `{mode_name}`",
            "",
            warm_line,
            "",
            "| Workers | Outcome | Wall (s) | Longest Chain (s) | Peak RSS (MB) | Overlaps | Reconciled |",
            "|---:|---|---:|---:|---:|---:|---|",
        ])
        for w in map(str, trial["workers"]):
            rep = data["runs"][w]
            rss_mb = f"{rep['peak_rss_bytes'] / (1024 * 1024):.1f}" if rep.get("peak_rss_bytes") else "n/a"
            rec_str = "reference" if w == "1" else (
                "PASS" if data["reconciliations"].get(w, {}).get("ok") else "FAIL"
            )
            lines.append(
                f"| {w} | {rep['outcome']} | {rep['wall_seconds']:.2f} | "
                f"{rep['longest_chain_seconds']:.2f} | {rss_mb} | {len(rep['overlaps'])} | {rec_str} |"
            )
        lines.append("")
    return "\n".join(lines) + "\n"


def cmd_restore(args):
    """Internal helper: restore ONLY the selected projects in one MSBuild invocation."""
    tmp = Path(args.tmp)
    tmp.mkdir(parents=True, exist_ok=True)
    proj_file = tmp / "selected-restore.proj"
    items = "\n".join(f'    <TargetProj Include="{Path(p).resolve()}" />' for p in args.projects)
    proj_file.write_text(
        "<Project>\n"
        "  <ItemGroup>\n"
        f"{items}\n"
        "  </ItemGroup>\n"
        '  <Target Name="Restore">\n'
        '    <MSBuild Projects="@(TargetProj)" Targets="Restore" BuildInParallel="true" />\n'
        "  </Target>\n"
        "</Project>\n",
        encoding="utf-8",
    )
    cmd = [
        "dotnet", "msbuild", str(proj_file), "-t:Restore",
        f"-m:{args.msbuild_nodes}", "-nr:false", "-nologo",
    ]
    proc = subprocess.run(cmd)
    return proc.returncode


def resolve_coverlet_adapter_dir(assets_path):
    """Locate the restored coverlet.collector adapter directory from project.assets.json."""
    if not assets_path:
        return None
    p = Path(assets_path)
    if not p.is_file():
        return None
    data = json.loads(p.read_text(encoding="utf-8"))
    pkg_root = Path(data.get("project", {}).get("restore", {}).get("packagesPath")
                    or os.environ.get("NUGET_PACKAGES")
                    or Path.home() / ".nuget/packages")
    for lib_key, meta in data.get("libraries", {}).items():
        if lib_key.lower().startswith("coverlet.collector/"):
            rel = meta.get("path") or lib_key.lower()
            for candidate in ("build/netstandard2.0", "build/netstandard1.0", "build/netcoreapp1.0"):
                cand = pkg_root / rel / candidate
                if (cand / "coverlet.collector.dll").is_file():
                    return cand
    return None


def cmd_test_instrumented(args):
    """Internal helper: run coverage-instrumented tests against a private writable copy of bin/."""
    src_dir = Path(args.bin_dir).resolve()
    dst_dir = Path(args.tmp).resolve() / "bin" / "inst"
    if dst_dir.exists():
        shutil.rmtree(dst_dir)
    dst_dir.parent.mkdir(parents=True, exist_ok=True)
    shutil.copytree(src_dir, dst_dir)
    # H18: carry the originating build stamp to <tmp>/obj/inst so native_flavor verifies the actual private bin/inst copy.
    src_obj = native_flavor._obj_dir_for_output(src_dir)
    if src_obj is not None:
        src_stamp = src_obj / "ravia-native-asset.stamp"
        if src_stamp.is_file():
            dst_obj = native_flavor._obj_dir_for_output(dst_dir)
            if dst_obj is not None:
                dst_obj.mkdir(parents=True, exist_ok=True)
                shutil.copy2(src_stamp, dst_obj / "ravia-native-asset.stamp")
    dll = dst_dir / args.assembly
    cmd = [
        "dotnet", "test", str(dll),
        "--nologo",
        "--logger", "trx",
        "--results-directory", str(Path(args.results).resolve()),
        "--collect:XPlat Code Coverage",
    ]
    adapter_dir = resolve_coverlet_adapter_dir(args.assets)
    if adapter_dir is not None:
        cmd.extend(["--test-adapter-path", str(adapter_dir)])
    if args.filter:
        cmd.extend(["--filter", args.filter])
    cmd.extend(["--", COVERAGE_SINGLE_HIT])
    proc = subprocess.run(cmd)
    return proc.returncode
