#!/usr/bin/env python3
"""Command normalization, template matching, baseline validation, and archive verification (H2/H5/H21/H22/M20)."""

import hashlib
import json
from pathlib import Path
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes
import native_flavor
import results
import runner
from keep_ci_rules import (
    FEED_CONSUMERS,
    FEED_PRODUCERS,
    OPTIONAL_FEED_CONSUMERS,
    parse_archived_log_meta,
    validate_archived_native_record,
    validate_ci_coverage_payload,
)
from tree_ledger import (
    HEX64,
    duplicate_run_ids,
    resolve_log_path,
    sha256_file,
)


def normalize_command(command):
    """Strip cleanup.py wrapper while preserving every env var and argument verbatim (H5)."""
    return [str(tok) for tok in runner.direct_command(list(command or ()))]


def requires_evidence(command, check_spec=None, check_id=None):
    """True iff this check produces structured test, native-flavor, or `ci.full` coverage evidence (H3/H5)."""
    if check_id == "ci.full":
        return True
    if not command:
        return False
    source = results.kind(command)
    if source in ("trx", "cargo-package", "cargo", "node"):
        return True
    if check_spec and native_flavor.expected_flavor_for_check(check_spec) is not None:
        return results._unwrap_command(command)[:1] == ["cargo"]
    return False


def declared_external_inputs(manifest, check_id):
    """Repo-relative external input paths (e.g. reference NuGet feeds/manifests) declared in a check's `tools` list."""
    spec = (manifest or {}).get("checks", {}).get(check_id, {})
    return sorted({
        tool for tool in spec.get("tools", ())
        if isinstance(tool, str) and "/" in tool and not tool.startswith("/")
    })


def _missing_tool_identity(check_spec, env):
    """Return missing active tool identity name if any tool declared by `check_spec` is absent in `env` (M2)."""
    tools = (check_spec or {}).get("tools") or ()
    env = env or {}
    system = env.get("system", "")
    workloads = env.get("dotnet_workloads") or ()
    for tool in tools:
        if "/" in tool:
            continue
        if tool == "dotnet":
            if not env.get("dotnet") or env.get("dotnet") == "missing":
                return "dotnet"
        elif tool == "cargo":
            if not env.get("cargo") or env.get("cargo") == "missing" or not env.get("rustc") or env.get("rustc") == "missing":
                return "cargo"
        elif tool == "cargo-llvm-cov":
            if not env.get("cargo_llvm_cov") or env.get("cargo_llvm_cov") == "missing":
                return "cargo-llvm-cov"
        elif tool == "clippy":
            if not env.get("cargo_clippy") or env.get("cargo_clippy") == "missing":
                return "clippy"
        elif tool == "rustfmt":
            if not env.get("rustfmt") or env.get("rustfmt") == "missing":
                return "rustfmt"
        elif tool == "java":
            if not env.get("java") or env.get("java") == "missing":
                return "java"
        elif tool == "node":
            if not env.get("node") or env.get("node") == "missing":
                return "node"
        elif tool == "pnpm":
            if not env.get("pnpm") or env.get("pnpm") == "missing":
                return "pnpm"
        elif tool == "Xcode" and system == "Darwin":
            if not env.get("xcode") or env.get("xcode") == "missing":
                return "Xcode"
        elif tool == "Android NDK":
            if not env.get("android_ndk_selected") or env.get("android_ndk_selected") == "missing":
                return "Android NDK"
        elif tool == "Android SDK":
            if not env.get("android_home") or env.get("android_home") == "missing":
                return "Android SDK"
        elif tool in ("maui-mobile", "wasm-tools"):
            if not any(w == tool or w.startswith(f"{tool} ") for w in workloads):
                return tool
    return None


def recompute_feed_digest(packages):
    """Recompute deterministic `feed(N):<sha256>` from a `{rel_path: sha256}` package map (H21)."""
    if not isinstance(packages, dict) or not packages:
        return None
    combined = hashlib.sha256()
    for rel in sorted(packages):
        fhash = packages[rel]
        if not isinstance(rel, str) or not rel.strip() or not isinstance(fhash, str) or not HEX64.fullmatch(fhash):
            return None
        combined.update(f"{rel}\0{fhash}\n".encode("utf-8"))
    return f"feed({len(packages)}):{combined.hexdigest()}"


def _extract_template_files(spec, cmd_tokens, subj, flt, base_val):
    """Match normalized `cmd_tokens` against a `{files}` check template and return `(prefix, files, suffix)`."""
    if not isinstance(spec, dict):
        return None, None, None
    raw_cmd = spec.get("filtered_command") if (flt and spec.get("filtered_command")) else spec.get("command")
    if not raw_cmd:
        return None, None, None
    norm_tmpl = normalize_command(raw_cmd)
    if "{files}" not in norm_tmpl:
        return None, None, None
    idx = norm_tmpl.index("{files}")
    prefix = [w.replace("{subject}", subj or "").replace("{filter}", flt or "").replace("{base}", base_val or "HEAD")
              for w in norm_tmpl[:idx]]
    suffix = [w.replace("{subject}", subj or "").replace("{filter}", flt or "").replace("{base}", base_val or "HEAD")
              for w in norm_tmpl[idx + 1:]]
    norm_cmd = normalize_command(cmd_tokens)
    if len(norm_cmd) <= len(prefix) + len(suffix):
        return None, None, None
    if norm_cmd[:len(prefix)] != prefix or (suffix and norm_cmd[-len(suffix):] != suffix):
        return None, None, None
    end_idx = len(norm_cmd) - len(suffix) if suffix else len(norm_cmd)
    files = norm_cmd[len(prefix):end_idx]
    if not files or any(not tok or tok.startswith("-") for tok in files):
        return None, None, None
    return prefix, files, suffix


_UNSET = object()


def _expand_wrapped_template(spec, *, subj, flt, base_val, files=None):
    """Expand placeholders in the ORIGINAL wrapped manifest command, matching `planner.entry` (H22, M23)."""
    if not isinstance(spec, dict):
        return None
    if flt:
        raw_cmd = spec.get("filtered_command") or (
            [*spec["command"], "FILTER={filter}"] if spec.get("suite") and spec.get("command") else spec.get("command")
        )
    else:
        raw_cmd = spec.get("command")
    if not raw_cmd:
        return None
    expanded = []
    for tok in raw_cmd:
        if tok == "{files}":
            if not files:
                return None
            expanded.extend(str(f) for f in files)
        else:
            expanded.append(
                str(tok)
                .replace("{subject}", subj or "")
                .replace("{filter}", flt or "")
                .replace("{base}", base_val or "HEAD")
            )
    return expanded


def _filter_covers(recorded_flt, required_flt, check_spec=None):
    """True iff `recorded_flt` covers `required_flt` (exact match, or unfiltered whole-suite pass covering a filter) (M24)."""
    rec_f = recorded_flt or None
    req_f = required_flt or None
    if rec_f == req_f:
        return True
    if req_f is not None and rec_f is None and isinstance(check_spec, dict) and check_spec.get("suite"):
        return True
    return False


def _command_covers_entry(recorded_cmd, expected_cmd, check_spec, *, subj="", flt=None, base_val="HEAD",
                          recorded_flt=_UNSET):
    """True iff `recorded_cmd` equals `expected_cmd`, covers a `{files}` superset, or is an unfiltered whole-suite pass covering a filtered suite (M20, M24)."""
    norm_rec = normalize_command(recorded_cmd)
    norm_exp = normalize_command(expected_cmd)
    if not norm_rec or not norm_exp:
        return False
    rec_f = (flt or None) if recorded_flt is _UNSET else (recorded_flt or None)
    req_f = flt or None
    if req_f is not None and rec_f is None and isinstance(check_spec, dict) and check_spec.get("suite"):
        unfiltered = _expand_wrapped_template(check_spec, subj=subj, flt=None, base_val=base_val)
        return bool(unfiltered) and norm_rec == normalize_command(unfiltered)
    if norm_rec == norm_exp:
        return True
    exp_pref, exp_files, exp_suff = _extract_template_files(check_spec, norm_exp, subj, req_f, base_val)
    if not exp_files:
        return False
    rec_pref, rec_files, rec_suff = _extract_template_files(check_spec, norm_rec, subj, rec_f, base_val)
    if not rec_files or rec_pref != exp_pref or rec_suff != exp_suff:
        return False
    return set(exp_files).issubset(set(rec_files))


def validate_certification_baseline(root, baseline_report, ledger, *, commit=None):
    """Verify baseline is `refs/ravia/verified-integration` with `main` provenance and matching ledger ref (H2)."""
    problems = []
    if not baseline_report.get("usable", False):
        problems.append("baseline is unusable")
    verified_sha = baseline_report.get("verified_sha")
    if not verified_sha:
        problems.append(f"{changes.VERIFIED_REF} is not set")
    elif not baseline_report.get("recorded_as_verified", False):
        problems.append(
            f"baseline {(baseline_report.get('sha') or 'none')[:12]} is not {changes.VERIFIED_REF} ({verified_sha[:12]})"
        )
    ledger_ref = (ledger or {}).get("verified_ref")
    if ledger_ref and verified_sha and ledger_ref != verified_sha:
        problems.append(
            f"ledger verified_ref {ledger_ref[:12]} does not match {changes.VERIFIED_REF} {verified_sha[:12]}"
        )
    elif (ledger or {}).get("runs") and not ledger_ref:
        problems.append("populated ledger is missing verified_ref")
    dups = duplicate_run_ids(ledger or {})
    if dups:
        problems.append(f"ledger contains duplicate run_id(s): {', '.join(dups[:5])}")
    if commit is None:
        if baseline_report.get("branch") != changes.INTEGRATION_BRANCH:
            problems.append(
                f"branch {baseline_report.get('branch')!r} is not {changes.INTEGRATION_BRANCH!r}; "
                "certification runs must happen on main"
            )
    else:
        commit_sha = changes.one(root, "rev-parse", "--verify", "--quiet", f"{commit}^{{commit}}")
        main_sha = changes.one(root, "rev-parse", "--verify", "--quiet", f"refs/heads/{changes.INTEGRATION_BRANCH}^{{commit}}")
        if not commit_sha:
            problems.append(f"commit {commit!r} cannot be resolved")
        elif not main_sha:
            problems.append(f"local {changes.INTEGRATION_BRANCH} branch is absent")
        else:
            try:
                changes.git(root, "merge-base", "--is-ancestor", commit_sha, main_sha)
            except changes.GitError:
                problems.append(f"commit {commit_sha[:12]} is not on {changes.INTEGRATION_BRANCH}")
            if verified_sha:
                try:
                    changes.git(root, "merge-base", "--is-ancestor", verified_sha, commit_sha)
                except changes.GitError:
                    problems.append(
                        f"{changes.VERIFIED_REF} ({verified_sha[:12]}) is not an ancestor of {commit_sha[:12]}"
                    )
    return not problems, problems


def _verify_archived_log_provenance(log_path, rec, entry, *, mode, baseline_verified_sha, expected_env_sha,
                                    expected_command=None, expected_filter=_UNSET):
    """Verify execution-time provenance, feed digests, and external hashes in `[keep-results-meta]` (H2, H21, M20, M24)."""
    if mode != "integration":
        return None
    meta = parse_archived_log_meta(log_path)
    if meta is None:
        return "archived log lacks execution-time provenance ([keep-results-meta]); cannot certify integration"
    if meta.get("run_id") != rec.get("run_id") or meta.get("check") != rec.get("check"):
        return "archived log provenance run_id/check does not match ledger record"
    if meta.get("run_mode") != "integration" or meta.get("certifiable_run") is not True:
        return "archived log originated from a diagnostic or non-certifiable run"
    if meta.get("branch") != changes.INTEGRATION_BRANCH:
        return f"archived log originated from branch {meta.get('branch')!r}, not {changes.INTEGRATION_BRANCH!r}"
    if not baseline_verified_sha or meta.get("verified_sha") != baseline_verified_sha or meta.get("baseline_sha") != baseline_verified_sha:
        return "archived log provenance baseline does not match refs/ravia/verified-integration"
    if not expected_env_sha or meta.get("env_sha256") != expected_env_sha:
        return "archived log provenance environment digest does not match current environment"
    if (meta.get("subject") or "") != (entry.get("subject") or ""):
        return "archived log provenance subject does not match required subject"
    target_cmd = expected_command if expected_command is not None else (rec.get("command") or entry.get("command"))
    if normalize_command(meta.get("command")) != normalize_command(target_cmd):
        return "archived log provenance command does not match recorded command"
    if str(meta.get("cwd") or ".") != str(entry.get("cwd") or "."):
        return "archived log provenance cwd does not match required cwd"
    target_flt = (entry.get("filter") or None) if expected_filter is _UNSET else (expected_filter or None)
    if (meta.get("filter") or None) != target_flt:
        return "archived log provenance filter does not match recorded filter"
    if meta.get("tree_before") != rec.get("tree_before") or meta.get("tree_after") != rec.get("tree_after"):
        return "archived log provenance tree hashes do not match ledger record"
    if meta.get("exit_code") != 0 or meta.get("status") != "passed":
        return f"archived log provenance did not record a passing exit (exit={meta.get('exit_code')!r}, status={meta.get('status')!r})"

    # H21: verify execution-time feed bindings and external input digests stored in the archive trailer!
    cid = rec.get("check")
    if "external_inputs" not in meta or not isinstance(meta.get("external_inputs"), dict):
        return "archived log provenance is missing execution-time 'external_inputs' bindings"
    if meta.get("external_inputs") != (rec.get("external_inputs") or {}):
        return "archived log external_inputs do not match ledger record"
    if cid in FEED_PRODUCERS:
        exp_kind = "optional" if cid == "package.pack-optional" else "default"
        m_digest = meta.get("feed_digest")
        m_pkgs = meta.get("feed_packages")
        recomputed = recompute_feed_digest(m_pkgs)
        if not isinstance(m_digest, str) or not m_digest or recomputed != m_digest:
            return "archived log producer feed_digest/feed_packages are missing or inconsistent"
        if meta.get("feed_kind") != exp_kind or rec.get("feed_kind") != exp_kind:
            return f"archived log producer feed_kind {meta.get('feed_kind')!r} != expected {exp_kind!r}"
        if m_digest != rec.get("feed_digest") or m_pkgs != rec.get("feed_packages"):
            return "archived log producer feed manifest does not match ledger record"
    elif cid in FEED_CONSUMERS:
        m_prod = meta.get("feed_producer_digest")
        if meta.get("feed_complete") is not True or not isinstance(m_prod, str) or not m_prod:
            return "archived log consumer is missing execution-time feed_producer_digest binding"
        if cid in OPTIONAL_FEED_CONSUMERS and meta.get("feed_kind") != "optional":
            return f"archived log optional consumer feed_kind {meta.get('feed_kind')!r} != 'optional'"
        if m_prod != rec.get("feed_producer_digest") or meta.get("feed_kind") != rec.get("feed_kind"):
            return "archived log consumer feed binding does not match ledger record"
    return None


def _executed_names_match_filter(executed_names, required_filter, source):
    """Prove every `|` term of `required_filter` matched an executed test method in `executed_names` (H27)."""
    if not required_filter:
        return None
    if not isinstance(executed_names, list) or not executed_names or not all(isinstance(n, str) and n for n in executed_names):
        return (
            f"archived whole-suite evidence lacks 'executed_names' to prove required filter {required_filter!r}"
        )
    terms = [t for t in str(required_filter).split("|") if t]
    for term in terms:
        if source in ("cargo", "cargo-package") and "~" not in term:
            if not any(term.casefold() in name.casefold() for name in executed_names):
                return f"archived whole-suite evidence executed no test matching required filter term {term!r}"
            continue
        if "~" not in term:
            return f"required filter term {term!r} cannot be checked against archived executed_names"
        if not any(results._matches_filter_term(term, name) for name in executed_names):
            return f"archived whole-suite evidence executed no test matching required filter term {term!r}"
    return None


def _verify_archived_evidence(root, rec, entry, check_spec, manifest=None, *,
                              mode="integration", baseline_verified_sha=None, expected_env_sha=None,
                              expected_command=None, expected_filter=_UNSET, required_filters=()):
    """Cross-check archived evidence JSON against provenance, command, subject, filter, counts, trees, log, flavor, and CI coverage."""
    if not rec.get("evidence_ok"):
        return "archived test/flavor/CI evidence is missing or did not pass"
    ev_path = resolve_log_path(root, rec.get("evidence_path"))
    if ev_path is None or not ev_path.is_file():
        return f"archived evidence report is missing ({rec.get('evidence_path')!r})"
    ev_hash = rec.get("evidence_sha256")
    if not isinstance(ev_hash, str) or not HEX64.fullmatch(ev_hash):
        return "archived evidence SHA-256 digest is missing or malformed"
    if sha256_file(ev_path) != ev_hash:
        return "archived evidence report digest does not match ledger"
    try:
        payload = json.loads(ev_path.read_text(encoding="utf-8"))
    except (OSError, ValueError) as exc:
        return f"archived evidence report is unreadable ({exc})"
    if not isinstance(payload, dict) or not payload.get("ok") or payload.get("problems"):
        return "archived evidence report recorded failures or invalid payload"
    if mode == "integration":
        if payload.get("run_mode") != "integration" or payload.get("certifiable_run") is not True:
            return "archived evidence report originated from a diagnostic or non-certifiable run"
        if payload.get("branch") != changes.INTEGRATION_BRANCH:
            return f"archived evidence report originated from branch {payload.get('branch')!r}, not {changes.INTEGRATION_BRANCH!r}"
        if not baseline_verified_sha or payload.get("verified_sha") != baseline_verified_sha or payload.get("baseline_sha") != baseline_verified_sha:
            return "archived evidence report baseline does not match refs/ravia/verified-integration"
        if not expected_env_sha or payload.get("env_sha256") != expected_env_sha:
            return "archived evidence report environment digest does not match current environment"
    if payload.get("run_id") != rec.get("run_id") or payload.get("check") != rec.get("check"):
        return "archived evidence report does not match ledger run_id or check"
    if (payload.get("subject") or "") != (entry.get("subject") or ""):
        return "archived evidence report subject does not match required subject"
    norm_target_cmd = normalize_command(
        expected_command if expected_command is not None else (rec.get("command") or entry.get("command"))
    )
    if normalize_command(payload.get("command")) != norm_target_cmd:
        return "archived evidence report command does not match recorded command"
    if str(payload.get("cwd") or ".") != str(entry.get("cwd") or "."):
        return "archived evidence report cwd does not match required cwd"
    target_flt = (entry.get("filter") or None) if expected_filter is _UNSET else (expected_filter or None)
    if (payload.get("filter") or None) != target_flt:
        return "archived evidence report filter does not match recorded filter"
    if payload.get("exit_code") != 0:
        return f"archived evidence report recorded non-zero exit_code ({payload.get('exit_code')!r})"
    if payload.get("tree_before") != rec.get("tree_before") or payload.get("tree_after") != rec.get("tree_after"):
        return "archived evidence report tree hashes do not match ledger record"
    if payload.get("log_sha256") != rec.get("log_sha256"):
        return "archived evidence report log digest does not match ledger log"

    expected_source = results.kind(norm_target_cmd)
    source = payload.get("source")
    if source != expected_source:
        return f"archived evidence report source {source!r} != expected {expected_source!r}"
    if source in ("trx", "cargo-package", "cargo", "node"):
        if type(payload.get("executed")) is not int or payload["executed"] <= 0:
            return f"archived evidence report executed count is invalid ({payload.get('executed')!r})"
    # H27: when an unfiltered whole-suite pass covers any filtered requirement or failed filter,
    # prove every required filter term actually matched an executed test method name!
    if target_flt is None and required_filters:
        for req_f in required_filters:
            if not req_f:
                continue
            flt_err = _executed_names_match_filter(payload.get("executed_names"), req_f, source)
            if flt_err is not None:
                return flt_err
    expected_flavor = native_flavor.expected_flavor_for_check(check_spec)
    nrec_err = validate_archived_native_record(
        payload, check_spec, check_id=rec.get("check"), source=source, expected_flavor=expected_flavor
    )
    if nrec_err is not None:
        return nrec_err
    if rec.get("check") == "ci.full":
        cov_rel = payload.get("coverage_report_path")
        cov_sha = payload.get("coverage_report_sha256")
        cov_rid = payload.get("coverage_run_id")
        if not isinstance(cov_rid, str) or not cov_rid.strip():
            return "ci.full archived evidence is missing required inner 'coverage_run_id'"
        cov_file = resolve_log_path(root, cov_rel)
        if cov_file is None or not cov_file.is_file():
            return f"ci.full archived coverage report is missing ({cov_rel!r})"
        if not isinstance(cov_sha, str) or not HEX64.fullmatch(cov_sha) or sha256_file(cov_file) != cov_sha:
            return "ci.full archived coverage report digest does not match evidence"
        try:
            cov_obj = json.loads(cov_file.read_text(encoding="utf-8"))
        except (OSError, ValueError) as exc:
            return f"ci.full archived coverage report unreadable ({exc})"
        expected_cfg = (check_spec or {}).get("configuration") or "Debug"
        cov_probs = validate_ci_coverage_payload(
            cov_obj, manifest, expected_configuration=expected_cfg, expected_run_id=cov_rid
        )
        if cov_probs:
            return f"ci.full archived coverage report invalid: {cov_probs[0]}"
    return None
