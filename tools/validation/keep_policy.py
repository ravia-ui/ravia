#!/usr/bin/env python3
"""Conservative keep-or-rerun policy for DX3 wave validation ledgers.

Enforces AGENTS.md "Keep passed results" and closes H1-H24, M1-M22:
  - Integration mode requires `ci.full` plus all applicable uncovered checks/extras even on
    affected plans (H1), keeping task-only diagnostic planning separate.
  - Certification requires `refs/ravia/verified-integration`, `main` provenance, matching
    `ledger["verified_ref"]`, and per-record + archived execution-time provenance (H2, H21).
  - Restored annotated failures merge BEFORE dependency closure and feed planning, preserve
    original `cleanup.py` wrappers on reconstructed/widened commands, and reconcile merged
    `{files}` scopes via strict template superset matching (H22, H23, M20).
  - Deleted-only failed `{files}` scopes track verifiable `scope_removed` resolutions
    confirmed on the final tree rather than running empty checks or stalling forever (M21).
"""

from pathlib import Path
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes
import graph
import manifest_schema
import planner
from keep_ci_rules import (  # noqa: F401 - re-exported for callers/tests
    CI_GATE_FILES,
    DEFAULT_FEED_CONSUMERS,
    DOC_ONLY_EXACT,
    DOC_ONLY_PREFIXES,
    FEED_CONSUMERS,
    FEED_PRODUCERS,
    LOG_META_PREFIX,
    OPTIONAL_FEED_CONSUMERS,
    ROOT,
    SHARED_TEST_PREFIXES,
    _check_affected_by_delta,
    _check_key,
    _check_label,
    _ci_mid_run_drift_problem,
    _is_non_gate_validation_file,
    _test_edit_weakens_or_removes,
    ci_keep_analysis,
    is_doc_path,
    is_non_input_doc,
    parse_archived_log_meta,
    validate_archived_native_record,
    validate_ci_coverage_payload,
)
from keep_verify import (  # noqa: F401 - re-exported for callers/tests
    _command_covers_entry,
    _expand_wrapped_template,
    _extract_template_files,
    _filter_covers,
    _missing_tool_identity,
    _verify_archived_evidence,
    _verify_archived_log_provenance,
    declared_external_inputs,
    normalize_command,
    recompute_feed_digest,
    requires_evidence,
    validate_certification_baseline,
)
from tree_ledger import (
    HEX64,
    SCHEMA_VERSION,
    KeepResultsError,
    compose_tree_delta,
    compute_tree_hash,
    digest_external_path,
    digest_feed_manifest,
    duplicate_run_ids,
    environment_fingerprint,
    environment_sha256,
    has_tree_object,
    history_for_check,
    list_non_output_ignored,
    open_wave_failures,
    resolve_log_path,
    sha256_file,
    unexplained_failures,
)


def _validate_record_common(root, rec, entry, current_tree, current_env, external_inputs,
                            delta_cache, *, manifest, mode, baseline_verified_sha, base_val="HEAD",
                            extra_required_filters=()):
    """Validate one passing record against provenance, command, log, evidence, env, feed, and tree delta."""
    check_id, subject = entry["check"], entry.get("subject") or ""
    if rec.get("status") != "passed":
        return False, f"recorded run had status {rec.get('status')!r}", []
    if not rec.get("run_id"):
        return False, "recorded run lacks a unique run_id", []

    if mode == "integration":
        if rec.get("run_mode") != "integration" or not rec.get("certifiable_run"):
            return False, "recorded run was diagnostic or non-certifiable; cannot reuse for integration", []
        if rec.get("branch") != changes.INTEGRATION_BRANCH:
            return False, f"recorded run came from branch {rec.get('branch')!r}, not {changes.INTEGRATION_BRANCH!r}", []
        if not baseline_verified_sha or rec.get("verified_sha") != baseline_verified_sha or rec.get("baseline_sha") != baseline_verified_sha:
            return False, "recorded run provenance baseline does not match refs/ravia/verified-integration", []

    check_spec = (manifest or {}).get("checks", {}).get(check_id, {})
    expected_cmd = normalize_command(entry.get("command"))
    recorded_cmd = normalize_command(rec.get("command"))
    rec_flt = rec.get("filter") or None
    req_flt = entry.get("filter") or None
    if not _filter_covers(rec_flt, req_flt, check_spec):
        return False, f"recorded filter {rec_flt!r} != required {req_flt!r}", []
    if not _command_covers_entry(
        recorded_cmd, expected_cmd, check_spec, subj=subject, flt=req_flt, base_val=base_val,
        recorded_flt=rec_flt,
    ):
        return False, "recorded command does not match required command", []
    if str(rec.get("cwd") or ".") != str(entry.get("cwd") or "."):
        return False, f"recorded cwd {rec.get('cwd')!r} != required {entry.get('cwd')!r}", []
    if rec.get("environment") != current_env:
        return False, "machine, OS, SDK, or toolchain fingerprint changed", []

    missing_tool = _missing_tool_identity(check_spec, current_env) or _missing_tool_identity(check_spec, rec.get("environment"))
    if missing_tool:
        return False, f"missing active tool identity for {missing_tool}", []

    log_path = resolve_log_path(root, rec.get("log"))
    if log_path is None or not log_path.is_file():
        return False, f"archived log is missing ({rec.get('log')!r})", []
    log_sha = rec.get("log_sha256")
    if not isinstance(log_sha, str) or not HEX64.fullmatch(log_sha):
        return False, "archived log SHA-256 digest is missing from ledger", []
    if sha256_file(log_path) != log_sha:
        return False, "archived log SHA-256 digest does not match file on disk", []
    try:
        if log_path.stat().st_size == 0:
            return False, f"archived log is empty ({rec.get('log')!r})", []
    except OSError as exc:
        return False, f"archived log is unreadable ({rec.get('log')!r}: {exc})", []

    env_sha = environment_sha256(current_env)
    log_prov_err = _verify_archived_log_provenance(
        log_path, rec, entry, mode=mode, baseline_verified_sha=baseline_verified_sha,
        expected_env_sha=env_sha, expected_command=recorded_cmd, expected_filter=rec_flt,
    )
    if log_prov_err is not None:
        return False, log_prov_err, []

    if requires_evidence(recorded_cmd, check_spec, check_id=check_id):
        req_filters = tuple(dict.fromkeys(f for f in (req_flt, *extra_required_filters) if f))
        ev_err = _verify_archived_evidence(
            root, rec, entry, check_spec, manifest=manifest,
            mode=mode, baseline_verified_sha=baseline_verified_sha,
            expected_env_sha=env_sha, expected_command=recorded_cmd, expected_filter=rec_flt,
            required_filters=req_filters,
        )
        if ev_err is not None:
            return False, ev_err, []

    tree_before, tree_after = rec.get("tree_before"), rec.get("tree_after")
    if not has_tree_object(root, tree_before) or not has_tree_object(root, tree_after):
        return False, "recorded Git tree hash is missing from this repository's object store", []
    if check_id in FEED_PRODUCERS:
        if not rec.get("feed_digest") or recompute_feed_digest(rec.get("feed_packages")) != rec.get("feed_digest"):
            return False, "package feed producer record lacks valid package manifest digest", []
    if check_id in FEED_CONSUMERS:
        if not rec.get("feed_complete", False) or not rec.get("feed_producer_digest"):
            return False, "package feed was not confirmed complete by producer digest when this check ran", []

    recorded_ext = rec.get("external_inputs") or {}
    declared_ext = declared_external_inputs(manifest, check_id)
    required_ext = set(recorded_ext) | set(external_inputs or ()) | set(declared_ext)
    for ext_key in sorted(required_ext):
        rec_hash = recorded_ext.get(ext_key)
        if not rec_hash:
            return False, f"external input was not recorded by hash ({ext_key})", []
        now_hash = external_inputs.get(ext_key) if ext_key in external_inputs else digest_external_path(root, ext_key)
        if now_hash is None or now_hash != rec_hash:
            return False, f"external input changed or missing ({ext_key})", []

    if check_spec.get("stage") == "prerequisite":
        for out_rel in check_spec.get("outputs", ()):
            if "/" in out_rel and not (Path(root) / out_rel).exists():
                return False, f"prerequisite output missing on disk ({out_rel})", []

    def get_delta(old_t, new_t):
        key = (old_t, new_t)
        if key not in delta_cache:
            delta_cache[key] = compose_tree_delta(root, old_t, new_t)
        return delta_cache[key]

    if tree_before != tree_after:
        mid_snap, _mb, _ma, mid_manifest, mid_plan = get_delta(tree_before, tree_after)
        if check_id == "ci.full":
            mid_err = _ci_mid_run_drift_problem(mid_snap, mid_manifest)
            if mid_err is not None:
                return False, f"working tree changed during ci.full: {mid_err}", []
        else:
            aff_mid, why_mid = _check_affected_by_delta(check_id, subject, mid_snap, mid_plan, mid_manifest)
            if aff_mid:
                return False, f"working tree changed during check: {why_mid}", []

    if tree_before == current_tree:
        return True, f"exact tree match ({current_tree[:12]})", []

    delta_snap, before_tree, after_tree, delta_manifest, delta_plan = get_delta(tree_before, current_tree)
    if check_id == "ci.full":
        ok_ci, why_ci, replacements = ci_keep_analysis(
            delta_snap, before_tree, after_tree, delta_plan, manifest=delta_manifest
        )
        if not ok_ci:
            return False, why_ci, []
        return True, f"{why_ci} (recorded tree {tree_before[:12]})", replacements

    affected, why = _check_affected_by_delta(check_id, subject, delta_snap, delta_plan, delta_manifest)
    if affected:
        return False, why, []
    return True, f"diff {tree_before[:12]}..{current_tree[:12]} touches none of its inputs", []


def _evaluate_single_record(root, entry, ledger, current_tree, current_env, external_inputs,
                            delta_cache, *, manifest=None, no_keep=False, mode="integration",
                            baseline_verified_sha=None, base_val="HEAD"):
    check_id, subject = entry["check"], entry.get("subject") or ""
    if no_keep:
        return False, "kept results disabled (--no-keep)", None, []
    history = history_for_check(ledger, check_id, subject)
    if not history:
        return False, "no recorded result in ledger", None, []
    if unexplained_failures(history):
        return False, "prior failure has no recorded root cause; unexplained failures stay open even after a rerun", None, []
    latest = history[-1]
    ok, reason, replacements = _validate_record_common(
        root, latest, entry, current_tree, current_env, external_inputs, delta_cache,
        manifest=manifest, mode=mode, baseline_verified_sha=baseline_verified_sha, base_val=base_val,
    )
    return (True, reason, latest, replacements) if ok else (False, reason, None, [])


def _deps_for_item(item, manifest):
    catalog = manifest.get("checks", {})
    spec = catalog.get(item["check"], {})
    subj = item.get("subject") or ""
    deps = list(item.get("depends") or spec.get("depends") or ())
    for extra_dep in spec.get("depends_for", {}).get(subj, ()):
        if extra_dep not in deps:
            deps.append(extra_dep)
    return deps


def _topological_order(entries, manifest):
    catalog = manifest.get("checks", {})
    by_id = {}
    for item in entries:
        by_id.setdefault(item["check"], []).append(item)
    ordered, visiting, visited = [], set(), set()

    def priority(item):
        cid = item["check"]
        stage = catalog.get(cid, {}).get("stage")
        rank = (
            0 if stage == "prerequisite" else
            1 if cid in ("validation.boundaries", "validation.selftest", "text.whitespace") else
            2 if cid == "ci.full" else
            3 if cid == "package.pack" else
            4 if cid == "package.pack-optional" else
            6 if cid in FEED_CONSUMERS else 5
        )
        return (rank, cid, item.get("subject") or "")

    def visit(item):
        key = _check_key(item)
        if key in visited or key in visiting:
            return
        visiting.add(key)
        deps = _deps_for_item(item, manifest)
        if item["check"] == "package.pack-optional" and "package.pack" in by_id and "package.pack" not in deps:
            deps.append("package.pack")
        if item["check"] in FEED_CONSUMERS:
            for prod in ("package.pack", "package.pack-optional"):
                if prod in by_id and prod not in deps:
                    deps.append(prod)
        for dep_id in deps:
            for dep_item in by_id.get(dep_id, ()):
                visit(dep_item)
        visiting.remove(key)
        visited.add(key)
        ordered.append(item)

    for item in sorted(entries, key=priority):
        visit(item)
    return ordered


def _plan_for_tree(root, base, target_tree):
    """Plan required checks strictly for `base..target_tree`, preserving commit SHA in `{base}` (M12)."""
    baseline = changes.resolve_base(root, base)
    if baseline.problems or not baseline.sha:
        raise KeepResultsError(
            f"Cannot resolve baseline for {base or 'refs/ravia/verified-integration'}: {'; '.join(baseline.problems)}"
        )
    base_tree_oid = changes.one(root, "rev-parse", "--verify", "--quiet", f"{baseline.sha}^{{tree}}")
    if not base_tree_oid:
        raise KeepResultsError(f"Cannot resolve baseline tree for {baseline.sha}")
    snap, _before, _after, manifest, delta_plan = compose_tree_delta(root, base_tree_oid, target_tree, baseline=baseline)
    delta_plan["baseline"] = baseline.report()
    return snap, manifest, delta_plan, base_tree_oid


def _collapse_superseded_entries(entries, manifest):
    """Drop checks strictly superseded by another selected check in `entries` and rewire their deps."""
    catalog = manifest.get("checks", {})
    present_ids = {e["check"] for e in entries}
    sup_map = {}
    for entry in entries:
        cid = entry["check"]
        # Prefer the outermost selected superset so transitive chains (native.modes -> package.verify -> package.verify-three)
        # resolve directly to the check that actually executes.
        for sup_id in reversed(manifest_schema.superseding_checks(catalog, cid)):
            if sup_id in present_ids:
                sup_map[cid] = sup_id
                break
    if not sup_map:
        return entries, []
    kept_entries = []
    superseded_info = []
    for entry in entries:
        cid = entry["check"]
        if cid in sup_map:
            superseded_info.append({"check": cid, "subject": entry.get("subject") or "", "by": sup_map[cid]})
            continue
        deps = []
        for dep in entry.get("depends", ()):
            mapped = sup_map.get(dep, dep)
            if mapped != cid and mapped not in deps:
                deps.append(mapped)
        kept_entries.append({**entry, "depends": deps})
    return kept_entries, superseded_info


def _integration_required_entries(full_plan, manifest, snap, mode):
    """Derive required check set: in integration mode, require `ci.full` plus uncovered checks/extras (H1)."""
    raw, seen = [], set()
    for entry in [*full_plan.get("checks", ()), *full_plan.get("integration_extras", ())]:
        key = _check_key(entry)
        if key not in seen:
            seen.add(key)
            raw.append(entry)
    if mode != "integration" or full_plan.get("mode") in ("none", "full"):
        return raw

    catalog = manifest.get("checks", {})
    needs_ci = (
        any(not is_non_input_doc(p, manifest) for p in snap.paths)
        or any("ci.full" in manifest_schema.covering_chain(catalog, e["check"]) for e in raw)
    )
    if not needs_ci or "ci.full" not in catalog:
        return raw

    ci_spec = catalog["ci.full"]
    build_tmpl = manifest.get("templates", {}).get("build")
    out = [{
        "check": "ci.full", "subject": "", "command": list(ci_spec["command"]),
        "cwd": ci_spec.get("cwd", "."), "depends": list(ci_spec.get("depends", ())),
        "filter": None, "reasons": ["Integration certification requires make ci for non-exempt changes"],
    }]
    for entry in raw:
        cid = entry["check"]
        if cid == "ci.full" or cid == build_tmpl or "ci.full" in manifest_schema.covering_chain(catalog, cid):
            continue
        out.append(entry)
    return out


def _make_run_item(entry, reason, *, replacement=False):
    return {
        "check": entry["check"], "subject": entry.get("subject") or "",
        "label": _check_label(entry["check"], entry.get("subject") or ""),
        "command": list(entry["command"]), "cwd": entry.get("cwd", "."),
        "depends": list(entry.get("depends", ())), "filter": entry.get("filter"),
        "reason": reason, "replacement_for_ci": replacement,
    }


def _make_keep_item(entry, reason, rec):
    return {
        "check": entry["check"], "subject": entry.get("subject") or "",
        "label": _check_label(entry["check"], entry.get("subject") or ""),
        "command": list(entry["command"]), "cwd": entry.get("cwd", "."),
        "depends": list(entry.get("depends", ())), "filter": entry.get("filter"),
        "reason": reason, "run_id": rec.get("run_id"),
        "tree_before": rec["tree_before"], "tree_after": rec["tree_after"],
        "log": rec["log"], "log_sha256": rec.get("log_sha256"),
        "seconds": rec.get("seconds"),
        "feed_digest": rec.get("feed_digest"), "feed_kind": rec.get("feed_kind"),
        "feed_producer_digest": rec.get("feed_producer_digest"),
    }


def build_keep_plan(root, ledger, *, base=None, no_keep=False, current_env=None,
                    current_tree=None, external_inputs=None, verifier_overrides=None,
                    mode="integration", allow_unverified_base=False, commit_for_cert=None,
                    include_ignored=None):
    """Partition all required checks for `root` against `base` into `keep` and `run`."""
    if mode not in ("integration", "task"):
        raise KeepResultsError(f"Unsupported mode {mode!r}; expected 'integration' or 'task'")
    root = Path(root).resolve()
    explicit_tree = current_tree is not None
    tree = current_tree or compute_tree_hash(root)
    env = current_env if current_env is not None else environment_fingerprint(root)
    env_sha = environment_sha256(env)
    ext = dict(external_inputs or {})
    overrides = dict(verifier_overrides or {})
    want_ignored = (not explicit_tree) if include_ignored is None else bool(include_ignored)

    base_tree_oid = None
    if explicit_tree:
        ignored = list_non_output_ignored(root) if want_ignored else []
        snap, manifest, full_plan, base_tree_oid = _plan_for_tree(root, base, tree)
    else:
        ignored = list_non_output_ignored(root) if want_ignored else []
        snap = changes.collect(root, base)
        full_plan = planner.plan(root, base)
        manifest = planner.load_manifest(root)
        if full_plan["baseline"].get("sha"):
            base_tree_oid = changes.one(root, "rev-parse", "--verify", "--quiet", f"{full_plan['baseline']['sha']}^{{tree}}")

    base_val = full_plan["baseline"].get("sha") or "HEAD"
    certifiable, cert_problems = validate_certification_baseline(
        root, full_plan["baseline"], ledger, commit=commit_for_cert
    )
    if mode != "integration":
        certifiable = False
        cert_problems = [*cert_problems, "diagnostic task mode does not certify integration"]

    warnings = []
    if ignored:
        warnings.append(f"{len(ignored)} non-output ignored path(s) present; explain before full run")
    warnings.extend(f"git anomaly: {p}" for p in snap.problems)
    if full_plan.get("stale"):
        warnings.append("working tree changed while planning")
    for prob in cert_problems:
        warnings.append(f"certification: {prob}")

    required = _integration_required_entries(full_plan, manifest, snap, mode)
    required, superseded_entries = _collapse_superseded_entries(required, manifest)
    seen = {_check_key(e) for e in required}
    baseline_verified_sha = full_plan["baseline"].get("verified_sha")
    catalog = manifest.get("checks", {})

    force_no_keep = bool(
        no_keep or snap.problems or full_plan.get("stale") or full_plan.get("unresolved")
        or not full_plan["baseline"].get("usable", False)
        or duplicate_run_ids(ledger)
        or (mode == "integration" and not certifiable and not allow_unverified_base)
    )
    delta_cache, kept, to_run, extra_replacements = {}, {}, {}, {}
    entry_by_key = {_check_key(e): e for e in required}

    for entry in required:
        key = _check_key(entry)
        can_keep, reason, rec, replacements = _evaluate_single_record(
            root, entry, ledger, tree, env, ext, delta_cache, manifest=manifest,
            no_keep=force_no_keep, mode=mode, baseline_verified_sha=baseline_verified_sha, base_val=base_val,
        )
        if can_keep:
            kept[key] = _make_keep_item(entry, reason, rec)
            for rep in replacements:
                rep_key = _check_key(rep)
                if rep_key not in seen:
                    extra_replacements[rep_key] = rep
                    entry_by_key[rep_key] = rep
        else:
            to_run[key] = _make_run_item(entry, reason)

    for rep_key, rep in sorted(extra_replacements.items()):
        can_keep, reason, rec, _ = _evaluate_single_record(
            root, rep, ledger, tree, env, ext, delta_cache, manifest=manifest,
            no_keep=force_no_keep, mode=mode, baseline_verified_sha=baseline_verified_sha, base_val=base_val,
        )
        if can_keep:
            kept[rep_key] = _make_keep_item(rep, reason, rec)
        else:
            to_run[rep_key] = _make_run_item(rep, f"replacement task check while keeping ci.full ({reason})", replacement=True)

    # Helpers for open-wave failure verification, wrapped command reconstruction (H22), and scope removal (M21).
    tree_files_cache = {}

    def _tree_files(tree_oid):
        if tree_oid not in tree_files_cache:
            tree_files_cache[tree_oid] = set(graph.commit_tree(root, tree_oid).files)
        return tree_files_cache[tree_oid]

    def _current_tree_files():
        return _tree_files(tree)

    def _reconstruct_dropped_command(spec, failed_rec, subj, flt):
        """Reconstruct a dropped check using its ORIGINAL WRAPPED manifest command (H22)."""
        raw_cmd = spec.get("filtered_command") if (flt and spec.get("filtered_command")) else spec.get("command")
        if not raw_cmd:
            return None
        if "{files}" not in normalize_command(raw_cmd):
            return _expand_wrapped_template(spec, subj=subj, flt=flt, base_val=base_val)
        _pref, failed_files, _suff = _extract_template_files(spec, failed_rec.get("command"), subj, flt, base_val)
        if not failed_files:
            return None
        existing = sorted(f for f in set(failed_files) if f in _current_tree_files())
        if not existing:
            return None
        return _expand_wrapped_template(spec, subj=subj, flt=flt, base_val=base_val, files=existing)

    def _superseding_validator(failed_rec, later_rec):
        cid = later_rec.get("check") or ""
        subj = later_rec.get("subject") or ""
        spec = catalog.get(cid)
        if not isinstance(spec, dict):
            return False
        key = (cid, subj)
        failed_flt = failed_rec.get("filter") or None
        later_flt = later_rec.get("filter") or None
        if cid == failed_rec.get("check"):
            _p, f_files, _s = _extract_template_files(spec, failed_rec.get("command"), subj, failed_flt, base_val)
            if f_files:
                existing_failed = {f for f in f_files if f in _current_tree_files()}
                # M25: deleted-only `{files}` failures MUST close via verified `scope_removed`, NEVER an unrelated script pass!
                if not existing_failed:
                    return False
                _p2, l_files, _s2 = _extract_template_files(spec, later_rec.get("command"), subj, later_flt, base_val)
                if not l_files or not existing_failed.issubset(set(l_files)):
                    return False
        # M24: validate `later_rec` against the failed obligation's scope (so an unfiltered whole-suite pass
        # OR a matching-filter pass for `failed_rec` can close `failed_rec` even when `entry_by_key[key]` has a disjoint filter!).
        if key in entry_by_key and _filter_covers(later_flt, entry_by_key[key].get("filter"), spec):
            later_entry = entry_by_key[key]
        else:
            resolved_cmd = _reconstruct_dropped_command(spec, failed_rec, subj, failed_flt if cid == failed_rec.get("check") else later_flt)
            if not resolved_cmd:
                return False
            later_entry = {
                "check": cid, "subject": subj, "command": resolved_cmd,
                "cwd": spec.get("cwd", "."), "depends": list(spec.get("depends", ())),
                "filter": failed_flt if cid == failed_rec.get("check") else later_flt,
            }
        extra_req = (failed_flt,) if (cid == failed_rec.get("check") and failed_flt) else ()
        ok, _why, replacements = _validate_record_common(
            root, later_rec, later_entry, tree, env, ext, delta_cache,
            manifest=manifest, mode=mode, baseline_verified_sha=baseline_verified_sha, base_val=base_val,
            extra_required_filters=extra_req,
        )
        if not ok:
            return False
        if cid == "ci.full" and failed_rec.get("check") != "ci.full":
            if any(rep["check"] == failed_rec.get("check") for rep in replacements):
                return False
        if cid in FEED_CONSUMERS:
            kp, ko = kept.get(("package.pack", "")), kept.get(("package.pack-optional", ""))
            if cid in OPTIONAL_FEED_CONSUMERS and ko is not None:
                if later_rec.get("feed_producer_digest") != ko.get("feed_digest"):
                    return False
            elif cid in DEFAULT_FEED_CONSUMERS:
                valid_d = {d for d in (kp and kp.get("feed_digest"), ko and ko.get("feed_digest")) if d}
                if valid_d and later_rec.get("feed_producer_digest") not in valid_d:
                    return False
        return True

    # H23/M24: merge restored annotated failures BEFORE prerequisite closure and feed planning!
    prelim_open = open_wave_failures(ledger, manifest=manifest, validator=_superseding_validator)
    runs_by_id = {r.get("run_id"): r for r in ledger.get("runs", ()) if r.get("run_id")}
    for ow in prelim_open:
        failed_rec = runs_by_id.get(ow.get("run_id"))
        if not failed_rec or not str(failed_rec.get("failure_cause") or "").strip():
            continue
        cid, subj = ow["check"], ow.get("subject") or ""
        key = (cid, subj)
        spec = catalog.get(cid)
        if not isinstance(spec, dict):
            continue
        cov_chain = [
            *manifest_schema.covering_chain(catalog, cid),
            *manifest_schema.superseding_checks(catalog, cid),
        ]
        if cov_chain and any(k[0] in cov_chain for k in to_run):
            continue
        flt = failed_rec.get("filter") or None
        _pref, f_files, _suff = _extract_template_files(spec, failed_rec.get("command"), subj, flt, base_val)
        if f_files:
            surviving = {f for f in f_files if f in _current_tree_files()}
            if not surviving:
                continue  # Handled via `pending_scope_removals` (M21), never runs an empty check.
            if key in to_run:
                _, cur_files, _ = _extract_template_files(spec, to_run[key]["command"], subj, to_run[key].get("filter"), base_val)
                merged = sorted((set(cur_files or ()) | surviving))
                to_run[key]["command"] = _expand_wrapped_template(
                    spec, subj=subj, flt=to_run[key].get("filter"), base_val=base_val, files=merged
                )
                entry_by_key[key] = {**entry_by_key.get(key, to_run[key]), "command": list(to_run[key]["command"])}
            else:
                kept_prev = kept.pop(key, None)
                cur_files = []
                if kept_prev is not None:
                    _, cur_files, _ = _extract_template_files(spec, kept_prev["command"], subj, kept_prev.get("filter"), base_val)
                merged = sorted(set(cur_files or ()) | surviving)
                wrapped_cmd = _expand_wrapped_template(spec, subj=subj, flt=flt, base_val=base_val, files=merged)
                recheck_entry = {
                    "check": cid, "subject": subj, "command": wrapped_cmd,
                    "cwd": spec.get("cwd", "."), "depends": list(spec.get("depends", ())),
                    "filter": flt,
                }
                entry_by_key[key] = recheck_entry
                to_run[key] = _make_run_item(
                    recheck_entry, f"re-verify annotated failure ({ow['run_id']}) on preserved scope after fix/revert"
                )
            continue

        # M24: if `key` is already in `to_run` or `kept` with a DIFFERENT filter on a suite, promote to ONE
        # whole-suite unfiltered run (`filter=None`) so both current and failed scopes converge in a single pass!
        if key in to_run:
            cur_flt = to_run[key].get("filter") or None
            if cur_flt is None or cur_flt == flt:
                continue
            if spec.get("suite"):
                whole_cmd = _expand_wrapped_template(spec, subj=subj, flt=None, base_val=base_val)
                if whole_cmd:
                    to_run[key]["command"] = whole_cmd
                    to_run[key]["filter"] = None
                    to_run[key]["reason"] = (
                        f"widened to whole suite to cover current filter ({cur_flt}) and annotated failure "
                        f"({ow['run_id']}, filter={flt or 'whole-suite'})"
                    )
                    entry_by_key[key] = {**entry_by_key.get(key, to_run[key]), "command": list(whole_cmd), "filter": None}
            continue
        kept_prev = kept.pop(key, None)
        target_flt = flt
        if kept_prev is not None:
            prev_flt = kept_prev.get("filter") or None
            if prev_flt != flt and spec.get("suite"):
                target_flt = None
        rebuilt_cmd = _reconstruct_dropped_command(spec, failed_rec, subj, target_flt)
        if not rebuilt_cmd:
            continue
        recheck_entry = {
            "check": cid, "subject": subj, "command": rebuilt_cmd,
            "cwd": spec.get("cwd", "."), "depends": list(spec.get("depends", ())),
            "filter": target_flt,
        }
        entry_by_key[key] = recheck_entry
        reason_msg = (
            f"widened to whole suite to satisfy kept scope and annotated failure ({ow['run_id']})"
            if (kept_prev is not None and target_flt is None and flt is not None)
            else f"re-verify annotated failure ({ow['run_id']}) on preserved scope after fix/revert"
        )
        to_run[key] = _make_run_item(recheck_entry, reason_msg)

    live_feed = None if explicit_tree and not want_ignored else digest_feed_manifest(root)

    def _entry_for(cid, subj=""):
        key = (cid, subj)
        if key in entry_by_key:
            return entry_by_key[key]
        spec = catalog[cid]
        return {
            "check": cid, "subject": subj, "command": list(spec["command"]),
            "cwd": spec.get("cwd", "."), "depends": list(spec.get("depends", ())), "filter": None,
        }

    # Fixed-point closure: prerequisites (M1/H23), producer-feed digest alignment (H6/H23), and dependency propagation.
    changed = True
    while changed:
        changed = False
        for item in list(to_run.values()):
            for dep_id in _deps_for_item(item, manifest):
                dep_key = (dep_id, "")
                if dep_id not in catalog:
                    continue
                dep_stage = catalog[dep_id].get("stage")
                sup_ids = () if dep_stage == "prerequisite" else manifest_schema.superseding_checks(catalog, dep_id)
                if dep_key in to_run or dep_key in kept or any((s, "") in to_run or (s, "") in kept for s in sup_ids):
                    continue
                dep_entry = _entry_for(dep_id)
                entry_by_key[dep_key] = dep_entry
                can_keep, reason, rec, _ = _evaluate_single_record(
                    root, dep_entry, ledger, tree, env, ext, delta_cache, manifest=manifest,
                    no_keep=force_no_keep, mode=mode, baseline_verified_sha=baseline_verified_sha, base_val=base_val,
                )
                if can_keep:
                    kept[dep_key] = _make_keep_item(dep_entry, reason, rec)
                else:
                    to_run[dep_key] = _make_run_item(dep_entry, f"prerequisite for {item['label']} ({reason})")
                    changed = True

        run_ids = {item["check"] for item in to_run.values()}
        kept_pack = kept.get(("package.pack", ""))
        kept_opt = kept.get(("package.pack-optional", ""))
        for key in list(kept):
            cid, _ = key
            if cid in OPTIONAL_FEED_CONSUMERS and kept_opt is not None:
                if kept[key].get("feed_producer_digest") != kept_opt.get("feed_digest"):
                    del kept[key]
                    to_run[key] = _make_run_item(_entry_for(*key), "recorded feed digest does not match kept package.pack-optional")
                    changed = True
            elif cid in DEFAULT_FEED_CONSUMERS:
                valid_digests = {d for d in (kept_pack and kept_pack.get("feed_digest"), kept_opt and kept_opt.get("feed_digest")) if d}
                if valid_digests and kept[key].get("feed_producer_digest") not in valid_digests:
                    del kept[key]
                    to_run[key] = _make_run_item(_entry_for(*key), "recorded feed digest does not match kept package feed producer")
                    changed = True

        if live_feed is not None:
            if (run_ids & OPTIONAL_FEED_CONSUMERS) and kept_opt is not None and ("package.pack-optional", "") not in to_run:
                if not live_feed["digest"] or live_feed["digest"] != kept_opt.get("feed_digest"):
                    del kept[("package.pack-optional", "")]
                    to_run[("package.pack-optional", "")] = _make_run_item(
                        _entry_for("package.pack-optional"),
                        "live artifacts/nuget is missing or differs from kept package.pack-optional manifest; must rebuild feed",
                    )
                    changed = True
            if (run_ids & DEFAULT_FEED_CONSUMERS) and (kept_pack is not None or kept_opt is not None) and ("package.pack", "") not in to_run and ("package.pack-optional", "") not in to_run:
                valid_live = {d for d in (kept_pack and kept_pack.get("feed_digest"), kept_opt and kept_opt.get("feed_digest")) if d}
                if not live_feed["digest"] or live_feed["digest"] not in valid_live:
                    rebuild_id = "package.pack-optional" if (kept_pack is None and kept_opt is not None) else "package.pack"
                    del kept[(rebuild_id, "")]
                    to_run[(rebuild_id, "")] = _make_run_item(
                        _entry_for(rebuild_id),
                        f"live artifacts/nuget is missing or differs from kept {rebuild_id} manifest; must rebuild feed",
                    )
                    changed = True

        run_ids = {item["check"] for item in to_run.values()}
        all_ids = run_ids | {k[0] for k in kept}
        opt_key = ("package.pack-optional", "")
        if ("package.pack" in run_ids and "package.pack-optional" in catalog
                and (all_ids & OPTIONAL_FEED_CONSUMERS or opt_key in kept) and opt_key not in to_run):
            kept.pop(opt_key, None)
            to_run[opt_key] = _make_run_item(
                _entry_for("package.pack-optional"),
                "package.pack empties artifacts/nuget; must rebuild optional packages for feed completeness",
            )
            changed = True
            run_ids.add("package.pack-optional")

        for key in list(kept):
            cid, subj = key
            deps = set(_deps_for_item(_entry_for(cid, subj), manifest)) | (
                FEED_PRODUCERS if cid in FEED_CONSUMERS else set()
            )
            hit = sorted(deps & run_ids)
            if hit:
                del kept[key]
                to_run[key] = _make_run_item(_entry_for(cid, subj), f"upstream dependency {', '.join(hit)} must rerun")
                changed = True

    # H6/H23: bind exact live/planned feed choice onto EVERY FEED_CONSUMER item in `to_run` (including restored ones!).
    kept_pack = kept.get(("package.pack", ""))
    kept_opt = kept.get(("package.pack-optional", ""))
    run_ids = {item["check"] for item in to_run.values()}
    for item in to_run.values():
        cid = item["check"]
        if cid not in FEED_CONSUMERS:
            continue
        if cid in OPTIONAL_FEED_CONSUMERS:
            if "package.pack-optional" not in run_ids and kept_opt is not None:
                item["expected_feed_digest"] = kept_opt.get("feed_digest")
                item["expected_feed_kind"] = "optional"
        else:
            if "package.pack" not in run_ids and "package.pack-optional" not in run_ids:
                live_d = live_feed["digest"] if live_feed is not None else None
                if kept_opt is not None and live_d == kept_opt.get("feed_digest"):
                    item["expected_feed_digest"] = kept_opt.get("feed_digest")
                    item["expected_feed_kind"] = "optional"
                elif kept_pack is not None and (live_d is None or live_d == kept_pack.get("feed_digest")):
                    item["expected_feed_digest"] = kept_pack.get("feed_digest")
                    item["expected_feed_kind"] = "default"
                elif kept_opt is not None:
                    item["expected_feed_digest"] = kept_opt.get("feed_digest")
                    item["expected_feed_kind"] = "optional"

    # M21: final open-wave evaluation with verifiable `scope_removed` resolution support (against FINAL `kept`).
    valid_final_run_ids = {k["run_id"] for k in kept.values() if k.get("run_id")}

    def _removed_validator(failed_rec):
        if force_no_keep or not str(failed_rec.get("failure_cause") or "").strip():
            return False
        cid = failed_rec.get("check") or ""
        subj = failed_rec.get("subject") or ""
        spec = catalog.get(cid)
        if not isinstance(spec, dict):
            return False
        _p, f_files, _s = _extract_template_files(spec, failed_rec.get("command"), subj, failed_rec.get("filter"), base_val)
        if not f_files:
            return False
        if any(f in _current_tree_files() for f in f_files):
            return False
        failed_set = set(f_files)
        for res in ledger.get("resolutions", ()):
            if not isinstance(res, dict) or res.get("kind") != "scope_removed":
                continue
            if res.get("failed_run_id") != failed_rec.get("run_id"):
                continue
            if res.get("check") != cid or (res.get("subject") or "") != subj:
                continue
            if not failed_set.issubset(set(res.get("removed_files") or ())):
                continue
            if mode == "integration":
                if res.get("run_mode") != "integration" or res.get("certifiable_run") is not True:
                    continue
                if res.get("branch") != changes.INTEGRATION_BRANCH:
                    continue
                if not baseline_verified_sha or res.get("verified_sha") != baseline_verified_sha or res.get("baseline_sha") != baseline_verified_sha:
                    continue
                if res.get("env_sha256") != env_sha:
                    continue
            res_tree = res.get("verified_tree")
            if not has_tree_object(root, res_tree):
                continue
            if any(f in _tree_files(res_tree) for f in failed_set):
                continue
            confirmed_by = set(res.get("confirmed_by_run_ids") or ())
            if confirmed_by & valid_final_run_ids:
                return True
            if not required and base_tree_oid and tree == base_tree_oid and res_tree == base_tree_oid:
                return True
        return False

    open_wave = open_wave_failures(
        ledger, manifest=manifest, validator=_superseding_validator, removed_validator=_removed_validator
    )
    open_unexplained = sorted({f"{item['label']} ({item['run_id']})" for item in open_wave})

    pending_scope_removals = []
    for ow in open_wave:
        failed_rec = runs_by_id.get(ow.get("run_id"))
        if not failed_rec or not str(failed_rec.get("failure_cause") or "").strip():
            continue
        cid, subj = ow["check"], ow.get("subject") or ""
        spec = catalog.get(cid)
        if not isinstance(spec, dict):
            continue
        _p, f_files, _s = _extract_template_files(spec, failed_rec.get("command"), subj, failed_rec.get("filter"), base_val)
        if f_files and not any(f in _current_tree_files() for f in f_files):
            pending_scope_removals.append({
                "failed_run_id": failed_rec["run_id"],
                "check": cid,
                "subject": subj,
                "label": _check_label(cid, subj),
                "removed_files": sorted(set(f_files)),
                "failure_cause": str(failed_rec["failure_cause"]).strip(),
            })

    verifier_confirmations_needed = []
    for override_id, override_reason in sorted(overrides.items()):
        if not str(override_reason or "").strip():
            raise KeepResultsError(f"Verifier override for {override_id!r} requires a non-empty reason")
        for key in [k for k in to_run if k[0] == override_id or _check_label(*k) == override_id]:
            verifier_confirmations_needed.append({
                "check": to_run[key]["check"], "subject": to_run[key]["subject"],
                "label": to_run[key]["label"], "planner_reason": to_run[key]["reason"],
                "proposed_override_reason": str(override_reason).strip(),
                "status": "pending_independent_verifier_confirmation",
            })

    return {
        "schema_version": SCHEMA_VERSION, "mode": mode, "certifiable": certifiable,
        "certification_problems": cert_problems,
        "tree": tree, "base_tree": base_tree_oid,
        "baseline": full_plan["baseline"], "plan_mode": full_plan["mode"], "no_keep": bool(no_keep),
        "environment": env, "non_output_ignored": ignored, "warnings": warnings,
        "open_wave_failures": open_wave,
        "open_unexplained_failures": open_unexplained,
        "pending_scope_removals": pending_scope_removals,
        "verifier_confirmations_needed": verifier_confirmations_needed,
        "keep": sorted(kept.values(), key=lambda x: (x["check"], x["subject"])),
        "run": _topological_order(list(to_run.values()), manifest),
        "superseded": superseded_entries,
    }
