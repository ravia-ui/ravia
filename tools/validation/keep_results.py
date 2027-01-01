#!/usr/bin/env python3
"""Record Git tree hashes, determine which passed validation results a fix keeps, and run the rest.

Implements AGENTS.md "Full run once per wave, on main, before the commit" and "Keep passed results":
  - Computes exact working-tree Git tree hashes via `tree_ledger.py` without mutating `.git/index`.
  - Applies conservative keep/rerun rules via `keep_policy.py`, `keep_verify.py`, and `keep_ci_rules.py`.
  - Archives run-framed logs (header + child output + completion trailer + execution-time provenance,
    feed manifests, and external input hashes) and propagates postflight disqualifications into
    on-disk archives (H2, H14, H21, H24).
  - Separates live checkout anomalies / branch changes from harmless visible tree edits during a
    check while aborting before the next check (M19).
  - Records verifiable `scope_removed` resolutions for deleted-only annotated `{files}` failures
    after clean final-tree validation (M21).
"""

import argparse
from collections import defaultdict
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import shlex
import sys
import tempfile
import time

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes
import graph
import keep_parallel
import manifest_schema
import planner
import runner
from keep_cli import (  # noqa: F401 - re-exported for callers/tests
    _handle_annotate_failure,
    _handle_record_cmd,
    _parse_record_command,
    compare_commit_to_tested as _compare_commit_to_tested,
    render_plan,
)
from keep_evidence import (  # noqa: F401 - re-exported for callers/tests
    LOG_META_PREFIX,
    _handle_exec_check_bridge,
    _new_run_id,
    _rel_or_abs,
    _run_one_with_evidence,
    _safe_log_name,
    _verify_and_build_evidence,
    _write_archived_log,
    invalidate_archived_record,
    parse_archived_log_meta,
    validate_ci_coverage_payload,
)
from keep_policy import (  # noqa: F401 - re-exported for callers/tests
    CI_GATE_FILES,
    DEFAULT_FEED_CONSUMERS,
    DOC_ONLY_EXACT,
    DOC_ONLY_PREFIXES,
    FEED_CONSUMERS,
    FEED_PRODUCERS,
    OPTIONAL_FEED_CONSUMERS,
    ROOT,
    SHARED_TEST_PREFIXES,
    _check_affected_by_delta,
    _check_key,
    _check_label,
    _ci_mid_run_drift_problem,
    _command_covers_entry,
    _deps_for_item,
    _expand_wrapped_template,
    _extract_template_files,
    _filter_covers,
    _test_edit_weakens_or_removes,
    _verify_archived_evidence,
    _verify_archived_log_provenance,
    build_keep_plan,
    ci_keep_analysis,
    declared_external_inputs,
    is_doc_path,
    is_non_input_doc,
    normalize_command,
    recompute_feed_digest,
    requires_evidence,
    validate_certification_baseline,
)
from tree_ledger import (  # noqa: F401 - re-exported for callers/tests
    HEX40,
    HEX64,
    SCHEMA_VERSION,
    USUAL_OUTPUT_DIR_RE,
    KeepResultsError,
    compose_tree_delta,
    compute_external_inputs,
    compute_tree_hash,
    digest_external_path,
    digest_feed_manifest,
    duplicate_run_ids,
    empty_ledger,
    environment_fingerprint,
    environment_sha256,
    has_tree_object,
    history_for_check,
    list_non_output_ignored,
    load_ledger,
    load_manifest_from_tree,
    open_wave_failures,
    resolve_log_path,
    save_ledger,
    sha256_file,
    tree_diff_snapshot,
    unexplained_failures,
)


def _select_only_with_deps(plan_data, only, manifest):
    """Validate `--only` names, expand bare check IDs to ALL subjects, and pull unkept deps (M1, M9)."""
    catalog = manifest.get("checks", {})
    by_check = defaultdict(list)
    for item in plan_data["run"]:
        by_check[item["check"]].append(item)
    by_label = {item["label"]: item for item in plan_data["run"]}
    kept_names = {item["check"] for item in plan_data["keep"]} | {item["label"] for item in plan_data["keep"]}

    seeds = []
    for raw in only:
        if raw in by_label:
            seeds.append(by_label[raw])
        elif raw in by_check:
            seeds.extend(by_check[raw])
        elif raw in kept_names:
            continue
        elif raw not in catalog:
            raise KeepResultsError(f"Unknown --only check: {raw!r}")
        else:
            raise KeepResultsError(f"--only check {raw!r} is not required by this plan")

    selected_keys = set()
    queue = list(seeds)
    while queue:
        item = queue.pop(0)
        key = _check_key(item)
        if key in selected_keys:
            continue
        selected_keys.add(key)
        deps = list(_deps_for_item(item, manifest))
        if item["check"] in FEED_CONSUMERS:
            deps.extend(p for p in ("package.pack", "package.pack-optional") if p not in deps)
        for dep_id in deps:
            queue.extend(by_check.get(dep_id, ()))
    return [item for item in plan_data["run"] if _check_key(item) in selected_keys]


def _disk_git_blob_oid(path):
    """Compute the Git blob SHA-1 for an on-disk file or symlink, or None if missing/directory."""
    p = Path(path)
    if p.is_symlink():
        data = os.readlink(p).encode("utf-8", errors="surrogateescape")
    elif p.is_file():
        data = p.read_bytes()
    else:
        return None
    header = f"blob {len(data)}\0".encode("ascii")
    return hashlib.sha1(header + data).hexdigest()


def _git_tree_blobs(root, tree_oid, paths):
    """Return `{rel_path: blob_oid}` from `tree_oid` for the requested paths."""
    if not paths:
        return {}
    raw = changes.git(root, "ls-tree", "-z", tree_oid, "--", *paths)
    blobs = {}
    for entry in raw.split(b"\0"):
        if not entry:
            continue
        meta, _, name = entry.partition(b"\t")
        parts = meta.decode("ascii", errors="replace").split()
        if len(parts) >= 3:
            blobs[name.decode("utf-8", errors="surrogateescape")] = parts[2]
    return blobs


def _check_live_checkout_anomalies(root, base, tree_oid):
    """Verify live checkout has no git anomalies, hidden excluded sources, or content drift from `tree_oid` (H15, M16)."""
    live_snap = changes.collect(root, base)
    problems = list(live_snap.problems)
    hidden = [
        entry["path"] for entry in live_snap.report()
        if any("hidden by a local Git exclude" in st for st in entry["states"])
    ]
    if hidden:
        problems.append(f"locally excluded source file(s) invisible to git write-tree: {', '.join(hidden[:5])}")
    non_hidden = [p for p in live_snap.paths if p not in set(hidden)]
    if non_hidden:
        tree_blobs = _git_tree_blobs(root, tree_oid, non_hidden)
        mismatched = []
        for rel in non_hidden:
            disk_oid = _disk_git_blob_oid(Path(root) / rel)
            tree_oid_for_path = tree_blobs.get(rel)
            if disk_oid != tree_oid_for_path:
                mismatched.append(rel)
        if mismatched:
            problems.append(
                f"live checkout differs from pinned Git tree on: {', '.join(mismatched[:5])}"
            )
    return live_snap, problems


def _baseline_changed(snap_a, snap_b):
    return (
        snap_a.baseline.branch != snap_b.baseline.branch
        or snap_a.baseline.head != snap_b.baseline.head
        or snap_a.baseline.sha != snap_b.baseline.sha
    )


def execute_remaining(root, ledger_path, log_dir, *, base=None, no_keep=False, only=None,
                      feed_complete=False, external_paths=(), dry_run=False, execute_fn=None,
                      mode="integration", allow_unverified_base=False, workers=1, shared_rust=False):
    """Pin tree, check live anomalies, execute remaining checks with evidence & feed checks, and reconcile."""
    del feed_complete  # Feed completeness is verified by real producer package-manifest digests (H6).
    root = Path(root).resolve()
    ledger = load_ledger(ledger_path)
    env = environment_fingerprint(root)
    env_sha = environment_sha256(env)
    manifest = planner.load_manifest(root)
    ext_map = compute_external_inputs(root, external_paths)
    start_tree = compute_tree_hash(root)

    start_snap, anomaly_problems = _check_live_checkout_anomalies(root, base, start_tree)
    if anomaly_problems:
        raise KeepResultsError("Checkout anomalies prevent safe run: " + "; ".join(anomaly_problems))

    plan_data = build_keep_plan(
        root, ledger, base=base, no_keep=no_keep, current_env=env, current_tree=start_tree,
        external_inputs=ext_map, mode=mode, allow_unverified_base=allow_unverified_base, include_ignored=True,
    )
    if mode == "integration" and not allow_unverified_base and not plan_data["certifiable"]:
        raise KeepResultsError(
            "Refusing integration run on uncertifiable baseline: " + "; ".join(plan_data["certification_problems"])
        )

    is_certifiable_run = bool(
        mode == "integration" and not allow_unverified_base and plan_data["certifiable"]
    )
    if is_certifiable_run and not ledger.get("verified_ref"):
        ledger["verified_ref"] = plan_data["baseline"]["verified_sha"]
    ledger["environment"] = env

    selected = _select_only_with_deps(plan_data, only, manifest) if only else list(plan_data["run"])
    if dry_run:
        return plan_data, []

    if plan_data["non_output_ignored"]:
        print(f"[keep-results] Non-output ignored paths ({len(plan_data['non_output_ignored'])}):", flush=True)
        for ign in plan_data["non_output_ignored"]:
            print(f"  !! {ign}", flush=True)

    log_root = Path(log_dir) if Path(log_dir).is_absolute() else (root / log_dir)
    log_root.mkdir(parents=True, exist_ok=True)
    exec_fn = execute_fn or runner.stream
    pristine_env = runner.clean_env(os.environ)

    kept_by_id = {k["check"]: k for k in plan_data["keep"]}
    fresh_producer_digests = {}
    results_out = []
    passed_ids = set(kept_by_id)
    failed_or_blocked = set()
    planned_run_ids = {item["check"] for item in plan_data["run"]}
    catalog = manifest.get("checks", {})
    tree_drifted = False
    drift_detail = None

    effective_workers = max(1, int(workers or 1))
    use_shared_rust = bool(shared_rust and execute_fn is None and len(selected) > 1)

    def _effective_deps(item):
        cid = item["check"]
        deps = list(_deps_for_item(item, manifest))
        if cid in OPTIONAL_FEED_CONSUMERS and "package.pack-optional" in (planned_run_ids | set(kept_by_id)):
            if "package.pack-optional" not in deps:
                deps.append("package.pack-optional")
        elif cid in DEFAULT_FEED_CONSUMERS:
            for prod in ("package.pack", "package.pack-optional"):
                if prod in planned_run_ids and prod not in deps:
                    deps.append(prod)
        return deps

    def _record_blocked(item, bad_deps):
        cid, subj = item["check"], item["subject"]
        blocked_rec = {
            "run_id": _new_run_id(datetime.now(timezone.utc)),
            "check": cid, "subject": subj, "label": item["label"],
            "command": normalize_command(item["command"]), "cwd": item.get("cwd", "."),
            "filter": item.get("filter"), "status": "blocked", "exit_code": None, "seconds": 0.0,
            "blocked_by": bad_deps, "tree_before": start_tree, "tree_after": start_tree,
            "reason": f"blocked because upstream check(s) did not pass: {', '.join(bad_deps)}",
        }
        failed_or_blocked.add(cid)
        results_out.append(blocked_rec)
        print(f"[keep-results] BLOCKED {item['label']} (upstream: {', '.join(bad_deps)})", flush=True)

    launch_meta = {}

    with keep_parallel.wave_session_context(root, enabled=use_shared_rust, base_env=pristine_env) as wave_ctx:
        wave_env = wave_ctx["env"] if wave_ctx is not None else pristine_env

        def _can_launch(item):
            nonlocal tree_drifted, drift_detail
            cid, subj = item["check"], item["subject"]
            tree_before = compute_tree_hash(root)
            pre_snap, pre_anomalies = _check_live_checkout_anomalies(root, base, tree_before)
            if (tree_drifted or tree_before != start_tree or pre_anomalies
                    or pre_snap.fingerprint != start_snap.fingerprint or _baseline_changed(pre_snap, start_snap)):
                tree_drifted = True
                drift_detail = (
                    drift_detail
                    or ("; ".join(pre_anomalies) if pre_anomalies else None)
                    or f"working tree or live checkout drifted from {start_tree[:12]} to {tree_before[:12]} before {item['label']}"
                )
                print(f"[keep-results] ABORTED: {drift_detail}", flush=True)
                return False, True

            expected_feed_digest, active_feed_kind = None, None
            if cid in FEED_CONSUMERS:
                live_feed_before = digest_feed_manifest(root)
                if cid in OPTIONAL_FEED_CONSUMERS:
                    expected_feed_digest = fresh_producer_digests.get("package.pack-optional") or item.get("expected_feed_digest")
                    active_feed_kind = "optional"
                else:
                    if "package.pack-optional" in fresh_producer_digests:
                        expected_feed_digest = fresh_producer_digests["package.pack-optional"]
                        active_feed_kind = "optional"
                    elif "package.pack" in fresh_producer_digests:
                        expected_feed_digest = fresh_producer_digests["package.pack"]
                        active_feed_kind = "default"
                    else:
                        expected_feed_digest = item.get("expected_feed_digest")
                        active_feed_kind = item.get("expected_feed_kind") or "default"
                if not expected_feed_digest or not live_feed_before["digest"] or live_feed_before["digest"] != expected_feed_digest:
                    blocked_rec = {
                        "run_id": _new_run_id(datetime.now(timezone.utc)),
                        "check": cid, "subject": subj, "label": item["label"],
                        "command": normalize_command(item["command"]), "cwd": item.get("cwd", "."),
                        "filter": item.get("filter"), "status": "blocked", "exit_code": None, "seconds": 0.0,
                        "blocked_by": ["artifacts/nuget"], "tree_before": tree_before, "tree_after": tree_before,
                        "reason": (
                            f"live artifacts/nuget ({live_feed_before['digest'] or 'missing'}) "
                            f"does not match producer digest ({expected_feed_digest or 'missing'})"
                        ),
                    }
                    failed_or_blocked.add(cid)
                    results_out.append(blocked_rec)
                    print(f"[keep-results] BLOCKED {item['label']}: {blocked_rec['reason']}", flush=True)
                    return False, False

            rec_ext_paths = sorted(set(external_paths) | set(declared_external_inputs(manifest, cid)))
            ext_before = compute_external_inputs(root, rec_ext_paths)
            started = datetime.now(timezone.utc)
            run_id = _new_run_id(started)
            stem = f"{_safe_log_name(cid, subj)}-{run_id}"
            launch_meta[_check_key(item)] = {
                "tree_before": tree_before,
                "expected_feed_digest": expected_feed_digest,
                "active_feed_kind": active_feed_kind,
                "rec_ext_paths": rec_ext_paths,
                "ext_before": ext_before,
                "started": started,
                "run_id": run_id,
                "log_file": log_root / f"{stem}.log",
                "evidence_path": log_root / f"{stem}.evidence.json",
                "child_env": keep_parallel.env_for_check(wave_env, cid, pristine_env),
            }
            print(f"\n[keep-results] RUN {item['label']} (run_id={run_id}, tree={tree_before[:12]})\n"
                  f"  {shlex.join(item['command'])}", flush=True)
            return True, False

        def _execute_item(item):
            meta = launch_meta[_check_key(item)]
            clock = time.monotonic()
            log_tmp = Path(tempfile.mkdtemp(prefix="ravia-keep-log-"))
            child_log = log_tmp / "child.log"
            code, ev_payload = _run_one_with_evidence(
                root, item, manifest, meta["child_env"], child_log, meta["evidence_path"], meta["run_id"], exec_fn
            )
            elapsed = round(time.monotonic() - clock, 2)
            return {"code": code, "ev_payload": ev_payload, "elapsed": elapsed,
                    "log_tmp": log_tmp, "child_log": child_log, "finished": datetime.now(timezone.utc)}

        def _finish_item(item, outcome):
            nonlocal tree_drifted, drift_detail
            cid, subj = item["check"], item["subject"]
            meta = launch_meta.pop(_check_key(item))
            tree_before = meta["tree_before"]
            expected_feed_digest = meta["expected_feed_digest"]
            active_feed_kind = meta["active_feed_kind"]
            rec_ext_paths = meta["rec_ext_paths"]
            ext_before = meta["ext_before"]
            started = meta["started"]
            run_id = meta["run_id"]
            log_file = meta["log_file"]
            evidence_path = meta["evidence_path"]
            code = outcome["code"]
            ev_payload = outcome["ev_payload"]
            elapsed = outcome["elapsed"]
            finished = outcome["finished"]
            try:
                tree_after = compute_tree_hash(root)
                ext_after = compute_external_inputs(root, rec_ext_paths)

                status = "passed" if code == 0 else "failed"
                rec_certifiable = is_certifiable_run
                mid_drift_reason = None
                evidence_problems = list((ev_payload or {}).get("problems") or ())
                if ev_payload is not None and not ev_payload.get("ok"):
                    status = "failed"
                cmd_snap, cmd_anomalies = _check_live_checkout_anomalies(root, base, tree_after)
                if cmd_anomalies or _baseline_changed(cmd_snap, start_snap):
                    tree_drifted = True
                    rec_certifiable = False
                    reason_txt = (
                        "; ".join(cmd_anomalies) if cmd_anomalies
                        else "Git branch, HEAD, or baseline changed during check"
                    )
                    drift_detail = drift_detail or reason_txt
                    if status == "passed":
                        status = "stale"
                        mid_drift_reason = f"live checkout anomaly during check: {reason_txt}"
                elif cmd_snap.fingerprint != start_snap.fingerprint:
                    tree_drifted = True
                    drift_detail = drift_detail or (
                        f"working tree changed during {item['label']} ({tree_before[:12]} -> {tree_after[:12]})"
                    )

                if status == "passed" and ext_after != ext_before:
                    status = "stale"
                    rec_certifiable = False
                    mid_drift_reason = "external reference input changed during check"
                if status == "passed" and cid in FEED_CONSUMERS:
                    live_feed_after = digest_feed_manifest(root)
                    if live_feed_after["digest"] != expected_feed_digest:
                        status = "stale"
                        rec_certifiable = False
                        mid_drift_reason = "artifacts/nuget changed during consumer check"
                if status == "passed" and tree_before != tree_after:
                    tree_drifted = True
                    mid_snap, _mb, _ma, mid_manifest, mid_plan = compose_tree_delta(root, tree_before, tree_after)
                    if cid == "ci.full":
                        mid_err = _ci_mid_run_drift_problem(mid_snap, mid_manifest)
                        if mid_err is not None:
                            status, rec_certifiable, mid_drift_reason = "stale", False, f"tree changed during ci.full: {mid_err}"
                    else:
                        aff_mid, why_mid = _check_affected_by_delta(cid, subj, mid_snap, mid_plan, mid_manifest)
                        if aff_mid:
                            status, rec_certifiable, mid_drift_reason = "stale", False, f"tree changed during check: {why_mid}"

                feed_digest, feed_kind, feed_packages, feed_producer_digest, rec_feed_complete = None, None, None, None, False
                if cid in FEED_PRODUCERS and status == "passed":
                    prod_feed = digest_feed_manifest(root)
                    if prod_feed["count"] == 0 or not prod_feed["digest"]:
                        status = "failed"
                        rec_certifiable = False
                        mid_drift_reason = "package feed producer left no .nupkg files in artifacts/nuget"
                    else:
                        feed_digest = prod_feed["digest"]
                        feed_kind = "optional" if cid == "package.pack-optional" else "default"
                        feed_packages = prod_feed["packages"]
                        if cid == "package.pack":
                            fresh_producer_digests["package.pack"] = feed_digest
                            fresh_producer_digests.pop("package.pack-optional", None)
                        else:
                            fresh_producer_digests["package.pack-optional"] = feed_digest
                elif cid in FEED_CONSUMERS and status == "passed":
                    rec_feed_complete = True
                    feed_producer_digest = expected_feed_digest
                    feed_kind = active_feed_kind

                base_rep = plan_data["baseline"]
                log_sha = _write_archived_log(
                    log_file, outcome["child_log"], run_id=run_id, item=item, tree_before=tree_before,
                    tree_after=tree_after, started=started, finished=finished, code=code, status=status,
                    run_mode=mode, certifiable_run=rec_certifiable, branch=base_rep.get("branch"),
                    verified_sha=base_rep.get("verified_sha"), baseline_sha=base_rep.get("sha"),
                    env_sha256=env_sha, feed_complete=rec_feed_complete, feed_kind=feed_kind,
                    feed_digest=feed_digest, feed_packages=feed_packages,
                    feed_producer_digest=feed_producer_digest, external_inputs=ext_before,
                )
            finally:
                import shutil as _shutil
                _shutil.rmtree(outcome["log_tmp"], ignore_errors=True)

            rel_log = _rel_or_abs(root, log_file)
            rel_ev, ev_sha = None, None
            if ev_payload is not None:
                ev_payload["tree_before"] = tree_before
                ev_payload["tree_after"] = tree_after
                ev_payload["log_sha256"] = log_sha
                ev_payload["run_mode"] = mode
                ev_payload["certifiable_run"] = rec_certifiable
                ev_payload["branch"] = base_rep.get("branch")
                ev_payload["verified_sha"] = base_rep.get("verified_sha")
                ev_payload["baseline_sha"] = base_rep.get("sha")
                ev_payload["env_sha256"] = env_sha
                evidence_path.write_text(json.dumps(ev_payload, indent=2) + "\n", encoding="utf-8")
                rel_ev = _rel_or_abs(root, evidence_path)
                ev_sha = sha256_file(evidence_path)

            rec = {
                "run_id": run_id, "check": cid, "subject": subj, "label": item["label"],
                "run_mode": mode, "certifiable_run": rec_certifiable,
                "branch": base_rep.get("branch"), "head_sha": base_rep.get("head"),
                "verified_sha": base_rep.get("verified_sha"), "baseline_sha": base_rep.get("sha"),
                "command": normalize_command(item["command"]), "cwd": item.get("cwd", "."),
                "filter": item.get("filter"), "tree_before": tree_before, "tree_after": tree_after,
                "status": status, "exit_code": code, "seconds": elapsed,
                "started_utc": started.isoformat(), "finished_utc": finished.isoformat(),
                "log": rel_log, "log_sha256": log_sha,
                "evidence_path": rel_ev, "evidence_sha256": ev_sha,
                "evidence_ok": bool(ev_payload.get("ok")) if ev_payload is not None else None,
                "evidence_source": (ev_payload or {}).get("source"),
                "evidence_problems": evidence_problems,
                "executed_tests": (ev_payload or {}).get("executed"),
                "native_flavor": (ev_payload or {}).get("native_flavor"),
                "environment": env,
                "feed_complete": rec_feed_complete, "feed_kind": feed_kind,
                "feed_digest": feed_digest, "feed_packages": feed_packages,
                "feed_producer_digest": feed_producer_digest,
                "external_inputs": ext_before,
                "mid_drift_reason": mid_drift_reason, "failure_cause": None,
            }
            ledger["runs"].append(rec)
            save_ledger(ledger_path, ledger)
            results_out.append(rec)
            if status == "passed":
                passed_ids.add(cid)
            else:
                failed_or_blocked.add(cid)
            print(f"[keep-results] {status.upper()} {item['label']} ({elapsed:.1f}s, exit={code}, "
                  f"tree={tree_before[:12]}->{tree_after[:12]})", flush=True)
            return tree_drifted

        keep_parallel.run_dag(
            selected,
            catalog=catalog,
            passed_ids=passed_ids,
            failed_or_blocked=failed_or_blocked,
            deps_fn=_effective_deps,
            max_workers=effective_workers,
            on_blocked=_record_blocked,
            can_launch=_can_launch,
            run_one=_execute_item,
            on_result=_finish_item,
        )

    # H4/H15/H24: reconcile final tree + live checkout; propagate postflight invalidation to BOTH ledger AND archives!
    end_tree = compute_tree_hash(root)
    end_snap, end_anomalies = _check_live_checkout_anomalies(root, base, end_tree)
    end_base_changed = _baseline_changed(end_snap, start_snap)
    if end_tree != start_tree or end_snap.fingerprint != start_snap.fingerprint or end_anomalies or end_base_changed:
        tree_drifted = True
        drift_detail = (
            drift_detail
            or ("; ".join(end_anomalies) if end_anomalies else None)
            or ("Git branch, HEAD, or baseline changed during run" if end_base_changed else None)
            or f"working tree or live checkout drifted during run ({start_tree[:12]} -> {end_tree[:12]})"
        )
        if end_anomalies or end_base_changed:
            pf_reason = (
                f"postflight live checkout anomaly: {'; '.join(end_anomalies)}" if end_anomalies
                else "postflight Git branch, HEAD, or baseline changed during run"
            )
            for r in results_out:
                if r.get("status") == "passed":
                    invalidate_archived_record(root, r, pf_reason)
            save_ledger(ledger_path, ledger)

    # M21: after a clean, un-drifted final run, record verifiable `scope_removed` resolutions for
    # annotated `{files}` failures whose failing files were all removed from `end_tree`.
    partial_run = bool(only)
    if (not partial_run and not tree_drifted and not end_anomalies and not end_base_changed
            and end_tree == start_tree
            and all(r["status"] == "passed" for r in results_out)
            and plan_data.get("pending_scope_removals")):
        end_files = set(graph.commit_tree(root, end_tree).files)
        confirmed_by = sorted(
            {r["run_id"] for r in results_out if r.get("status") == "passed" and r.get("run_id")}
            | {k["run_id"] for k in plan_data["keep"] if k.get("run_id")}
        )
        if confirmed_by or (plan_data.get("base_tree") and end_tree == plan_data["base_tree"]):
            base_rep = plan_data["baseline"]
            now_iso = datetime.now(timezone.utc).isoformat()
            added_res = False
            for psr in plan_data["pending_scope_removals"]:
                if any(f in end_files for f in psr["removed_files"]):
                    continue
                ledger.setdefault("resolutions", []).append({
                    "kind": "scope_removed",
                    "failed_run_id": psr["failed_run_id"],
                    "check": psr["check"],
                    "subject": psr["subject"],
                    "removed_files": list(psr["removed_files"]),
                    "failure_cause": psr["failure_cause"],
                    "verified_tree": end_tree,
                    "confirmed_by_run_ids": confirmed_by,
                    "run_mode": mode,
                    "certifiable_run": is_certifiable_run,
                    "branch": base_rep.get("branch"),
                    "verified_sha": base_rep.get("verified_sha"),
                    "baseline_sha": base_rep.get("sha"),
                    "env_sha256": env_sha,
                    "recorded_utc": now_iso,
                })
                added_res = True
            if added_res:
                save_ledger(ledger_path, ledger)

    final_plan = build_keep_plan(
        root, ledger, base=base, no_keep=False, current_env=env, current_tree=end_tree,
        external_inputs=compute_external_inputs(root, external_paths), mode=mode,
        allow_unverified_base=allow_unverified_base, include_ignored=True,
    )
    is_diagnostic_run = not is_certifiable_run
    diagnostic_ok = (
        not partial_run and not tree_drifted and all(r["status"] == "passed" for r in results_out)
    ) if is_diagnostic_run else None
    plan_data["reconciliation"] = {
        "start_tree": start_tree,
        "end_tree": end_tree,
        "tree_drifted": tree_drifted,
        "drift_detail": drift_detail,
        "partial_run": partial_run,
        "diagnostic_run": is_diagnostic_run,
        "diagnostic_ok": diagnostic_ok,
        "remaining_run": [i["label"] for i in final_plan["run"]],
        "open_unexplained_failures": final_plan["open_unexplained_failures"],
        "pending_scope_removals": final_plan.get("pending_scope_removals", []),
        "certifiable": final_plan["certifiable"],
        "complete_for_final_tree": (
            not is_diagnostic_run and not partial_run and not tree_drifted and not final_plan["run"]
            and not final_plan["open_unexplained_failures"]
            and all(r["status"] == "passed" for r in results_out)
            and final_plan["certifiable"]
        ),
    }
    plan_data["open_unexplained_failures"] = final_plan["open_unexplained_failures"]
    plan_data["open_wave_failures"] = final_plan["open_wave_failures"]
    plan_data["pending_scope_removals"] = final_plan.get("pending_scope_removals", [])
    return plan_data, results_out


def compare_commit_to_tested(root, ledger, commit="HEAD", base=None, external_inputs=None):
    return _compare_commit_to_tested(
        root, ledger, commit=commit, base=base, external_inputs=external_inputs,
        env_fn=environment_fingerprint,
    )


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--root", type=Path, default=ROOT)
    sub = parser.add_subparsers(dest="cmd", required=True)

    p_hash = sub.add_parser("tree-hash", help="Print exact working-tree Git tree hash without changing staging area")
    p_hash.add_argument("--check-ignored", action="store_true")
    p_hash.add_argument("--json", action="store_true")

    p_plan = sub.add_parser("plan", help="List which passed results a fix keeps and which checks must run")
    p_plan.add_argument("--ledger", type=Path, required=True)
    p_plan.add_argument("--base", default=None)
    p_plan.add_argument("--mode", choices=("integration", "task"), default="integration")
    p_plan.add_argument("--allow-unverified-base", action="store_true")
    p_plan.add_argument("--no-keep", action="store_true")
    p_plan.add_argument("--external-input", action="append", default=[])
    p_plan.add_argument("--verifier-override", action="append", default=[])
    p_plan.add_argument("--json", action="store_true")

    p_run = sub.add_parser("run", help="Run all checks that cannot be kept, recording before/after tree hashes")
    p_run.add_argument("--ledger", type=Path, required=True)
    p_run.add_argument("--log-dir", type=Path, required=True)
    p_run.add_argument("--base", default=None)
    p_run.add_argument("--mode", choices=("integration", "task"), default="integration")
    p_run.add_argument("--allow-unverified-base", action="store_true")
    p_run.add_argument("--no-keep", action="store_true")
    p_run.add_argument("--only", action="append", default=[])
    p_run.add_argument("--feed-complete", action="store_true", help=argparse.SUPPRESS)
    p_run.add_argument("--external-input", action="append", default=[])
    p_run.add_argument("--workers", type=int, default=2,
                       help="Max concurrent parallel-safe checks (default 2; exclusive checks always run alone).")
    p_run.add_argument("--serial", action="store_true", help="Force strictly serial execution (--workers 1).")
    p_run.add_argument("--no-shared-rust", action="store_true",
                       help="Disable wave-scoped shared disposable Rust target root.")
    p_run.add_argument("--dry-run", action="store_true")

    p_rec = sub.add_parser("record", help="Record an externally executed check into the ledger")
    p_rec.add_argument("--ledger", type=Path, required=True)
    p_rec.add_argument("--check", required=True)
    p_rec.add_argument("--subject", default="")
    p_rec.add_argument("--base", default=None)
    p_rec.add_argument("--mode", choices=("integration", "task"), default="integration")
    p_rec.add_argument("--log", required=True)
    p_rec.add_argument("--cwd", default=".")
    p_rec.add_argument("--evidence", default=None)
    p_rec.add_argument("--feed-digest", default=None)
    p_rec.add_argument("--tree-before", required=True)
    p_rec.add_argument("--tree-after", required=True)
    p_rec.add_argument("--exit-code", type=int, required=True)
    p_rec.add_argument("--seconds", type=float, default=0.0)
    p_rec.add_argument("--command-json", default=None, help="JSON argv array of the exact executed command")
    p_rec.add_argument("--command", nargs="+", default=None, help="Flag-free command tokens (or pass `-- <cmd...>`)")
    p_rec.add_argument("--filter", default=None)
    p_rec.add_argument("--failure-cause", default=None)
    p_rec.add_argument("--external-input", action="append", default=[])
    p_rec.add_argument("remainder", nargs=argparse.REMAINDER, help="Optional `-- <exact command with flags>`")

    p_ann = sub.add_parser("annotate-failure", help="Attach a known root cause to a failed ledger record")
    p_ann.add_argument("--ledger", type=Path, required=True)
    p_ann.add_argument("--check", required=True)
    p_ann.add_argument("--subject", default="")
    p_ann.add_argument("--run-id", default=None)
    p_ann.add_argument("--cause", required=True)

    p_cmp = sub.add_parser("compare-commit", help="Compare a commit's tree against the tested ledger trees")
    p_cmp.add_argument("--ledger", type=Path, required=True)
    p_cmp.add_argument("--commit", default="HEAD")
    p_cmp.add_argument("--base", default=None)
    p_cmp.add_argument("--external-input", action="append", default=[])
    p_cmp.add_argument("--json", action="store_true")

    p_bridge = sub.add_parser("_exec-check", help=argparse.SUPPRESS)
    p_bridge.add_argument("spec_path")

    args = parser.parse_args(argv)
    root = args.root.resolve()
    try:
        if args.cmd == "_exec-check":
            return _handle_exec_check_bridge(args.spec_path)
        if args.cmd == "tree-hash":
            tree = compute_tree_hash(root)
            ignored = list_non_output_ignored(root) if args.check_ignored else []
            if args.json:
                print(json.dumps({"tree": tree, "non_output_ignored": ignored}, indent=2))
            else:
                print(tree)
                for p in ignored:
                    print(f"!! {p}")
            return 0
        if args.cmd == "plan":
            ledger = load_ledger(args.ledger)
            ext = compute_external_inputs(root, args.external_input)
            overrides = {}
            for raw in args.verifier_override:
                if "=" not in raw:
                    raise KeepResultsError(f"--verifier-override expects CHECK=REASON, got {raw!r}")
                cid, why = raw.split("=", 1)
                overrides[cid.strip()] = why.strip()
            data = build_keep_plan(
                root, ledger, base=args.base, no_keep=args.no_keep, external_inputs=ext,
                verifier_overrides=overrides, mode=args.mode, allow_unverified_base=args.allow_unverified_base,
            )
            print(json.dumps(data, indent=2) if args.json else render_plan(data), end="" if not args.json else "\n")
            return 0
        if args.cmd == "run":
            run_workers = 1 if args.serial else max(1, args.workers)
            plan_data, ran = execute_remaining(
                root, args.ledger, args.log_dir, base=args.base, no_keep=args.no_keep,
                only=args.only or None, feed_complete=args.feed_complete, external_paths=args.external_input,
                dry_run=args.dry_run, mode=args.mode, allow_unverified_base=args.allow_unverified_base,
                workers=run_workers, shared_rust=not args.no_shared_rust,
            )
            if args.dry_run:
                print(render_plan(plan_data), end="")
                return 0
            rec = plan_data.get("reconciliation", {})
            if rec.get("partial_run"):
                print(f"[keep-results] PARTIAL RUN (--only): remaining={rec.get('remaining_run') or []}", flush=True)
                if rec.get("tree_drifted") or any(r["status"] != "passed" for r in ran):
                    return 1
                return 0
            if rec.get("diagnostic_run"):
                print(f"[keep-results] DIAGNOSTIC RUN (non-certifiable): ok={rec.get('diagnostic_ok')}", flush=True)
                return 0 if rec.get("diagnostic_ok") else 1
            return 0 if rec.get("complete_for_final_tree") else 1
        if args.cmd == "record":
            return _handle_record_cmd(root, args, env_fn=environment_fingerprint)
        if args.cmd == "annotate-failure":
            return _handle_annotate_failure(args)
        if args.cmd == "compare-commit":
            ledger = load_ledger(args.ledger)
            ext = compute_external_inputs(root, args.external_input)
            res = compare_commit_to_tested(root, ledger, commit=args.commit, base=args.base, external_inputs=ext)
            if args.json:
                print(json.dumps(res, indent=2))
            else:
                print(f"Commit {res['commit']} tree: {res['commit_tree']} | certifiable={res['certifiable']} "
                      f"| exact_match={res['exact_match']} | kept={res['kept_count']} | rerun={res['rerun_count']}")
                for prob in res.get("certification_problems", ()):
                    print(f"  ! {prob}")
                for item in res["run"]:
                    print(f"  RUN  {item['label']} — {item['reason']}")
            return 0 if res["certifiable"] and not res["run"] and not res["open_unexplained_failures"] else 1
    except (KeepResultsError, changes.GitError, planner.ManifestError, OSError, ValueError) as exc:
        print(f"error: {exc}", file=sys.stderr)
        return 2
    return 2


if __name__ == "__main__":
    sys.exit(main())
