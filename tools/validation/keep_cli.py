#!/usr/bin/env python3
"""CLI helpers for keep_results.py: external record import, failure annotation, plan rendering, commit comparison."""

from datetime import datetime, timezone
import json
from pathlib import Path
import shlex
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes
import planner
from keep_ci_rules import (
    FEED_CONSUMERS,
    FEED_PRODUCERS,
    OPTIONAL_FEED_CONSUMERS,
    _check_label,
    parse_archived_log_meta,
)
from keep_evidence import _new_run_id, _rel_or_abs
from keep_policy import build_keep_plan
from keep_verify import (
    _verify_archived_evidence,
    _verify_archived_log_provenance,
    declared_external_inputs,
    normalize_command,
    recompute_feed_digest,
    requires_evidence,
    validate_certification_baseline,
)
from tree_ledger import (
    KeepResultsError,
    compute_external_inputs,
    digest_feed_manifest,
    environment_fingerprint,
    environment_sha256,
    has_tree_object,
    load_ledger,
    resolve_log_path,
    save_ledger,
    sha256_file,
)


def compare_commit_to_tested(root, ledger, commit="HEAD", base=None, external_inputs=None, *, env_fn=None):
    """Compare a commit's Git tree against the tested trees recorded in `ledger` (H2)."""
    root = Path(root).resolve()
    commit_sha = changes.one(root, "rev-parse", "--verify", "--quiet", f"{commit}^{{commit}}")
    commit_tree_oid = changes.one(root, "rev-parse", "--verify", "--quiet", f"{commit}^{{tree}}")
    if not commit_sha or not commit_tree_oid:
        raise KeepResultsError(f"Cannot resolve commit tree for {commit!r}")
    env = (env_fn or environment_fingerprint)(root)
    plan_data = build_keep_plan(
        root, ledger, base=base, no_keep=False, current_env=env,
        current_tree=commit_tree_oid, external_inputs=external_inputs,
        mode="integration", allow_unverified_base=False, commit_for_cert=commit,
    )
    certifiable = plan_data["certifiable"]
    if not certifiable:
        exact_match = False
    elif plan_data["keep"]:
        all_exact = all(
            k["tree_before"] == commit_tree_oid and k["tree_after"] == commit_tree_oid
            for k in plan_data["keep"]
        )
        exact_match = all_exact and not plan_data["run"] and not plan_data["open_unexplained_failures"]
    else:
        exact_match = (
            commit_sha == plan_data["baseline"].get("verified_sha")
            and plan_data.get("base_tree") == commit_tree_oid
            and not plan_data["run"]
            and not plan_data["open_unexplained_failures"]
        )
    return {
        "commit": commit, "commit_sha": commit_sha, "commit_tree": commit_tree_oid,
        "certifiable": certifiable, "certification_problems": plan_data["certification_problems"],
        "exact_match": exact_match,
        "kept_count": len(plan_data["keep"]), "rerun_count": len(plan_data["run"]),
        "run": plan_data["run"], "keep": plan_data["keep"],
        "open_unexplained_failures": plan_data["open_unexplained_failures"],
    }


def render_plan(plan_data):
    lines = [
        f"Keep-results plan (tree {plan_data['tree']})",
        f"Baseline: {plan_data['baseline'].get('sha') or 'none'} ({plan_data['baseline'].get('source')})",
        f"Mode: {plan_data['mode']} | certifiable={plan_data['certifiable']} | "
        f"planner={plan_data['plan_mode']} | no_keep={plan_data['no_keep']}",
        f"Keep: {len(plan_data['keep'])} | Run: {len(plan_data['run'])}"
        + (f" | Superseded: {len(plan_data['superseded'])}" if plan_data.get("superseded") else ""),
    ]
    if plan_data.get("superseded"):
        lines.extend(["", f"Superseded ({len(plan_data['superseded'])}):",
                      *(f"  SKIP  {s['check']}  -> covered by {s['by']}" for s in plan_data["superseded"])])
    if plan_data.get("certification_problems"):
        lines.extend(["", "Certification problems:", *(f"  ! {p}" for p in plan_data["certification_problems"])])
    if plan_data["non_output_ignored"]:
        lines.extend(["", f"Non-output ignored paths ({len(plan_data['non_output_ignored'])}):",
                      *(f"  !! {p}" for p in plan_data["non_output_ignored"])])
    if plan_data["open_unexplained_failures"]:
        lines.extend(["", "Open wave failures (must record cause and verify qualifying rerun):",
                      *(f"  ! {lbl}" for lbl in plan_data["open_unexplained_failures"])])
    if plan_data.get("pending_scope_removals"):
        lines.extend(["", "Pending removed-scope resolutions (confirmed automatically on clean final run):"])
        for psr in plan_data["pending_scope_removals"]:
            lines.append(f"  - {psr['label']} ({psr['failed_run_id']}): removed {', '.join(psr['removed_files'])}")
    if plan_data.get("verifier_confirmations_needed"):
        lines.append("")
        lines.append("Proposed overrides requiring independent verifier confirmation (kept in RUN until confirmed):")
        for item in plan_data["verifier_confirmations_needed"]:
            lines.append(f"  ? {item['label']} — planner: {item['planner_reason']} | "
                         f"proposed: {item['proposed_override_reason']}")
    if plan_data["keep"]:
        lines.extend(["", f"KEEP ({len(plan_data['keep'])}):",
                      *(f"  KEEP  {i['label']}  [tree {i['tree_before'][:12]}]  {i['reason']}" for i in plan_data["keep"])])
    if plan_data["run"]:
        lines.extend(["", f"RUN ({len(plan_data['run'])}):"])
        for item in plan_data["run"]:
            lines.extend([f"  RUN   {item['label']}  — {item['reason']}", f"        {shlex.join(item['command'])}"])
    return "\n".join(lines) + "\n"


def _parse_record_command(args):
    """Parse command argv from `--command-json`, trailing `-- <cmd...>`, or `--command` (M11)."""
    if args.command_json:
        try:
            parsed = json.loads(args.command_json)
        except ValueError as exc:
            raise KeepResultsError(f"Invalid --command-json: {exc}") from exc
        if not isinstance(parsed, list) or not parsed or not all(isinstance(x, str) and x for x in parsed):
            raise KeepResultsError("--command-json must be a non-empty JSON list of strings")
        return parsed
    rem = list(args.remainder or ())
    if rem and rem[0] == "--":
        rem = rem[1:]
    if rem:
        return rem
    if args.command:
        return list(args.command)
    raise KeepResultsError("Provide the executed command via --command-json '[...]' or trailing `-- <cmd...>`")


def _normalize_ext_key(root, raw_path):
    p = Path(raw_path)
    if p.is_absolute():
        try:
            return p.resolve().relative_to(Path(root).resolve()).as_posix()
        except ValueError:
            return p.as_posix()
    return raw_path


def _handle_record_cmd(root, args, *, env_fn=None):
    """Validate and record an externally executed check with strict execution-time archive bindings (H2/H5/H21/M11)."""
    cmd_tokens = _parse_record_command(args)
    manifest = planner.load_manifest(root)
    if args.check not in manifest["checks"]:
        raise KeepResultsError(f"Unknown check {args.check!r} not in {planner.MANIFEST}")
    if not has_tree_object(root, args.tree_before) or not has_tree_object(root, args.tree_after):
        raise KeepResultsError("--tree-before and --tree-after must be valid Git tree hashes in this repository")
    log_path = resolve_log_path(root, args.log)
    if log_path is None or not log_path.is_file() or log_path.stat().st_size == 0:
        raise KeepResultsError(f"--log must reference an existing non-empty file ({args.log!r})")
    log_sha = sha256_file(log_path)

    ledger = load_ledger(args.ledger)
    baseline = changes.resolve_base(root, args.base).report()
    certifiable, cert_problems = validate_certification_baseline(root, baseline, ledger)
    if args.mode == "integration" and not certifiable:
        raise KeepResultsError(
            "Refusing integration record on uncertifiable baseline: " + "; ".join(cert_problems)
        )

    env = (env_fn or environment_fingerprint)(root)
    env_sha = environment_sha256(env)
    check_spec = manifest["checks"][args.check]
    norm_cmd = normalize_command(cmd_tokens)
    existing_ids = {r.get("run_id") for r in ledger.get("runs", ()) if r.get("run_id")}
    probe_entry = {
        "check": args.check, "subject": args.subject, "command": norm_cmd,
        "cwd": args.cwd, "filter": args.filter,
    }

    log_meta = parse_archived_log_meta(log_path)
    run_id = None
    feed_digest, feed_kind, feed_packages, feed_producer_digest, rec_feed_complete = None, None, None, None, False
    rec_ext_paths = sorted(set(args.external_input) | set(declared_external_inputs(manifest, args.check)))
    required_ext_keys = sorted({_normalize_ext_key(root, p) for p in rec_ext_paths})
    rec_external_inputs = {}

    if args.mode == "integration":
        if log_meta is None:
            raise KeepResultsError(
                "Integration record requires an archived log with execution-time provenance ([keep-results-meta]); "
                "import external or unframed logs with --mode task"
            )
        meta_rid = log_meta.get("run_id")
        if not isinstance(meta_rid, str) or not meta_rid.strip():
            raise KeepResultsError("Archived log provenance is missing a non-empty run_id")
        if meta_rid in existing_ids:
            raise KeepResultsError(f"Duplicate run_id {meta_rid!r} already exists in ledger")
        run_id = meta_rid

        # H21: read feed digests & external input hashes EXCLUSIVELY from execution-time log_meta (never today's disk!).
        meta_ext = log_meta.get("external_inputs")
        if args.exit_code == 0:
            if not isinstance(meta_ext, dict):
                raise KeepResultsError("Archived log is missing execution-time 'external_inputs' bindings")
            for k in required_ext_keys:
                val = meta_ext.get(k)
                if not isinstance(val, str) or not val.strip():
                    raise KeepResultsError(f"Archived log is missing execution-time external_inputs digest for {k!r}")
            rec_external_inputs = dict(meta_ext)

            if args.check in FEED_PRODUCERS:
                exp_kind = "optional" if args.check == "package.pack-optional" else "default"
                feed_digest = log_meta.get("feed_digest")
                feed_packages = log_meta.get("feed_packages")
                feed_kind = log_meta.get("feed_kind")
                if not isinstance(feed_digest, str) or not feed_digest or recompute_feed_digest(feed_packages) != feed_digest:
                    raise KeepResultsError("Archived log is missing valid execution-time producer feed_digest/feed_packages")
                if feed_kind != exp_kind:
                    raise KeepResultsError(f"Archived log producer feed_kind {feed_kind!r} != expected {exp_kind!r}")
                if args.feed_digest and args.feed_digest != feed_digest:
                    raise KeepResultsError(f"--feed-digest {args.feed_digest!r} contradicts archived producer digest {feed_digest!r}")
            elif args.check in FEED_CONSUMERS:
                if log_meta.get("feed_complete") is not True or not isinstance(log_meta.get("feed_producer_digest"), str) or not log_meta["feed_producer_digest"]:
                    raise KeepResultsError("Archived log is missing execution-time consumer feed_producer_digest binding")
                feed_producer_digest = log_meta["feed_producer_digest"]
                feed_kind = log_meta.get("feed_kind")
                rec_feed_complete = True
                if args.check in OPTIONAL_FEED_CONSUMERS and feed_kind != "optional":
                    raise KeepResultsError(f"Archived log optional consumer feed_kind {feed_kind!r} != 'optional'")
                if args.feed_digest and args.feed_digest != feed_producer_digest:
                    raise KeepResultsError(
                        f"--feed-digest {args.feed_digest!r} contradicts archived consumer feed digest {feed_producer_digest!r}"
                    )

            probe_log_rec = {
                "run_id": run_id, "check": args.check, "command": norm_cmd,
                "tree_before": args.tree_before, "tree_after": args.tree_after,
                "feed_complete": rec_feed_complete, "feed_kind": feed_kind,
                "feed_digest": feed_digest, "feed_packages": feed_packages,
                "feed_producer_digest": feed_producer_digest,
                "external_inputs": rec_external_inputs,
            }
            prov_err = _verify_archived_log_provenance(
                log_path, probe_log_rec, probe_entry, mode="integration",
                baseline_verified_sha=baseline.get("verified_sha"), expected_env_sha=env_sha,
                expected_command=norm_cmd,
            )
            if prov_err is not None:
                raise KeepResultsError(f"--log provenance rejected: {prov_err}")
        else:
            if (log_meta.get("run_mode") != "integration"
                    or log_meta.get("branch") != changes.INTEGRATION_BRANCH
                    or log_meta.get("verified_sha") != baseline.get("verified_sha")
                    or log_meta.get("exit_code") != args.exit_code):
                raise KeepResultsError("--log provenance does not match integration failure metadata")
            rec_external_inputs = dict(meta_ext) if isinstance(meta_ext, dict) else {}
    else:
        if log_meta is not None and isinstance(log_meta.get("run_id"), str) and log_meta["run_id"].strip():
            if log_meta["run_id"] in existing_ids:
                raise KeepResultsError(f"Duplicate run_id {log_meta['run_id']!r} already exists in ledger")
            run_id = log_meta["run_id"]
        if isinstance((log_meta or {}).get("external_inputs"), dict) and log_meta["external_inputs"]:
            rec_external_inputs = dict(log_meta["external_inputs"])
        else:
            rec_external_inputs = compute_external_inputs(root, rec_ext_paths)
        if args.check in FEED_PRODUCERS and args.exit_code == 0:
            if log_meta and log_meta.get("feed_digest") and log_meta.get("feed_packages"):
                feed_digest, feed_packages = log_meta["feed_digest"], log_meta["feed_packages"]
                feed_kind = log_meta.get("feed_kind") or ("optional" if args.check == "package.pack-optional" else "default")
            else:
                prod = digest_feed_manifest(root)
                if prod["count"] == 0 or not prod["digest"]:
                    raise KeepResultsError("Cannot record passing feed producer when artifacts/nuget has no .nupkg files")
                feed_digest, feed_packages = prod["digest"], prod["packages"]
                feed_kind = "optional" if args.check == "package.pack-optional" else "default"
        elif args.check in FEED_CONSUMERS and args.exit_code == 0:
            feed_producer_digest = (
                (log_meta or {}).get("feed_producer_digest")
                or args.feed_digest
                or digest_feed_manifest(root).get("digest")
            )
            if not feed_producer_digest:
                raise KeepResultsError(
                    "Cannot record passing feed consumer without a verified --feed-digest or live artifacts/nuget feed"
                )
            feed_kind = (log_meta or {}).get("feed_kind")
            rec_feed_complete = True

    ev_path, ev_sha, ev_ok, ev_source, ev_flavor = None, None, None, None, None
    if requires_evidence(norm_cmd, check_spec, check_id=args.check) and args.exit_code == 0:
        if not args.evidence:
            raise KeepResultsError(
                f"Check {args.check!r} requires --evidence pointing to a verified evidence JSON report"
            )
        resolved_ev = resolve_log_path(root, args.evidence)
        if resolved_ev is None or not resolved_ev.is_file():
            raise KeepResultsError(f"--evidence file not found ({args.evidence!r})")
        ev_data = json.loads(resolved_ev.read_text(encoding="utf-8"))
        if not isinstance(ev_data, dict):
            raise KeepResultsError("--evidence report must be a JSON object")
        ev_rid = ev_data.get("run_id")
        if not isinstance(ev_rid, str) or not ev_rid.strip():
            raise KeepResultsError("--evidence report must contain a non-empty run_id")
        if ev_rid in existing_ids:
            raise KeepResultsError(f"Duplicate run_id {ev_rid!r} already exists in ledger")
        if run_id is not None and ev_rid != run_id:
            raise KeepResultsError(f"--evidence run_id {ev_rid!r} does not match archived log run_id {run_id!r}")
        run_id = ev_rid
        ev_path = _rel_or_abs(root, resolved_ev)
        ev_sha = sha256_file(resolved_ev)
        probe_rec = {
            "run_id": run_id, "check": args.check, "command": norm_cmd,
            "tree_before": args.tree_before, "tree_after": args.tree_after, "log_sha256": log_sha,
            "evidence_path": ev_path, "evidence_sha256": ev_sha, "evidence_ok": True,
        }
        ev_err = _verify_archived_evidence(
            root, probe_rec, probe_entry, check_spec, manifest=manifest,
            mode=args.mode, baseline_verified_sha=baseline.get("verified_sha"),
            expected_env_sha=env_sha, expected_command=norm_cmd,
        )
        if ev_err is not None:
            raise KeepResultsError(f"--evidence rejected: {ev_err}")
        ev_ok = True
        ev_source = ev_data.get("source")
        ev_flavor = ev_data.get("native_flavor")
    elif run_id is None:
        run_id = _new_run_id(datetime.now(timezone.utc))

    if args.mode == "integration" and not ledger.get("verified_ref"):
        ledger["verified_ref"] = baseline["verified_sha"]
    ledger["environment"] = env
    now = datetime.now(timezone.utc).isoformat()
    rec = {
        "run_id": run_id, "check": args.check, "subject": args.subject,
        "label": _check_label(args.check, args.subject),
        "run_mode": args.mode, "certifiable_run": bool(args.mode == "integration" and certifiable),
        "branch": baseline.get("branch"), "head_sha": baseline.get("head"),
        "verified_sha": baseline.get("verified_sha"), "baseline_sha": baseline.get("sha"),
        "command": norm_cmd, "cwd": args.cwd, "filter": args.filter,
        "tree_before": args.tree_before, "tree_after": args.tree_after,
        "status": "passed" if args.exit_code == 0 else "failed", "exit_code": args.exit_code,
        "seconds": args.seconds, "started_utc": now, "finished_utc": now,
        "log": _rel_or_abs(root, log_path), "log_sha256": log_sha,
        "evidence_path": ev_path, "evidence_sha256": ev_sha, "evidence_ok": ev_ok,
        "evidence_source": ev_source, "native_flavor": ev_flavor,
        "environment": env, "feed_complete": rec_feed_complete, "feed_kind": feed_kind,
        "feed_digest": feed_digest, "feed_packages": feed_packages,
        "feed_producer_digest": feed_producer_digest,
        "external_inputs": rec_external_inputs,
        "failure_cause": args.failure_cause,
    }
    ledger["runs"].append(rec)
    save_ledger(args.ledger, ledger)
    print(json.dumps(rec, indent=2))
    return 0


def _handle_annotate_failure(args):
    """Annotate one failed run by run_id (refusing ambiguous multi-failure annotation without --run-id) (H7)."""
    if not args.cause.strip():
        raise KeepResultsError("--cause must be non-empty")
    ledger = load_ledger(args.ledger)
    matches = [
        rec for rec in ledger["runs"]
        if rec.get("check") == args.check
        and (rec.get("subject") or "") == args.subject
        and rec.get("status") != "passed"
    ]
    if args.run_id:
        matches = [rec for rec in matches if rec.get("run_id") == args.run_id]
        if not matches:
            raise KeepResultsError(f"No failed record with run_id={args.run_id!r} for {_check_label(args.check, args.subject)}")
    else:
        unannotated = [rec for rec in matches if not str(rec.get("failure_cause") or "").strip()]
        if len(unannotated) > 1:
            ids = ", ".join(str(r.get("run_id") or "missing-id") for r in unannotated)
            raise KeepResultsError(
                f"Multiple unannotated failures exist for {_check_label(args.check, args.subject)} ({ids}); "
                "pass --run-id to annotate each failure independently"
            )
        matches = unannotated or (matches if len(matches) == 1 else [])
        if not matches:
            raise KeepResultsError(f"No single failed record found for {_check_label(args.check, args.subject)}; pass --run-id")
    matches[0]["failure_cause"] = args.cause.strip()
    save_ledger(args.ledger, ledger)
    print(f"Annotated failed record {matches[0].get('run_id') or '?'} for {_check_label(args.check, args.subject)}.")
    return 0
