#!/usr/bin/env python3
"""Archived log framing and pre-cleanup test/flavor/CI evidence verification for keep_results.py."""

import json
import os
from pathlib import Path
import re
import secrets
import shlex
import shutil
import subprocess
import sys
import tempfile
import time

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import native_flavor
import planner
import results
import runner
from keep_ci_rules import (  # noqa: F401 - re-exported for callers/tests
    LOG_META_PREFIX,
    parse_archived_log_meta,
    validate_ci_coverage_payload,
)
from keep_verify import normalize_command, requires_evidence
from tree_ledger import SCHEMA_VERSION, sha256_file


def _safe_log_name(check_id, subject=""):
    raw = f"{check_id}-{subject}" if subject else check_id
    return re.sub(r"[^A-Za-z0-9._-]+", "_", raw).strip("_")


def _new_run_id(started):
    return f"{started:%Y%m%dT%H%M%SZ}-{secrets.token_hex(4)}"


def _rel_or_abs(root, path):
    p = Path(path)
    return p.relative_to(root).as_posix() if p.is_relative_to(root) else p.as_posix()


def _write_archived_log(log_file, child_log, *, run_id, item, tree_before, tree_after,
                        started, finished, code, status, run_mode="integration",
                        certifiable_run=False, branch=None, verified_sha=None,
                        baseline_sha=None, env_sha256=None, feed_complete=False,
                        feed_kind=None, feed_digest=None, feed_packages=None,
                        feed_producer_digest=None, external_inputs=None):
    """Write a non-empty run-framed archive log with execution-time provenance & feed bindings (H2, H14, H21)."""
    header = (
        f"[keep-results-log] run_id={run_id} check={item['check']} subject={item.get('subject') or ''} "
        f"tree_before={tree_before} started={started.isoformat()} cmd={shlex.join(item['command'])}\n"
    ).encode("utf-8")
    body = child_log.read_bytes() if (child_log is not None and child_log.is_file()) else b""
    sep = b"" if (not body or body.endswith(b"\n")) else b"\n"
    meta = {
        "schema_version": SCHEMA_VERSION,
        "run_id": run_id,
        "check": item["check"],
        "subject": item.get("subject") or "",
        "run_mode": run_mode,
        "certifiable_run": bool(certifiable_run),
        "branch": branch,
        "verified_sha": verified_sha,
        "baseline_sha": baseline_sha,
        "command": normalize_command(item["command"]),
        "cwd": item.get("cwd", "."),
        "filter": item.get("filter"),
        "tree_before": tree_before,
        "tree_after": tree_after,
        "exit_code": code,
        "status": status,
        "env_sha256": env_sha256 or "",
        "feed_complete": bool(feed_complete),
        "feed_kind": feed_kind,
        "feed_digest": feed_digest,
        "feed_packages": dict(feed_packages) if isinstance(feed_packages, dict) else None,
        "feed_producer_digest": feed_producer_digest,
        "external_inputs": dict(external_inputs or {}),
    }
    trailer = (
        f"[keep-results-end] run_id={run_id} exit={code} status={status} "
        f"tree_after={tree_after} finished={finished.isoformat()}\n"
        f"{LOG_META_PREFIX}{json.dumps(meta, sort_keys=True, separators=(',', ':'))}\n"
    ).encode("utf-8")
    log_file.write_bytes(header + body + sep + trailer)
    return sha256_file(log_file)


def invalidate_archived_record(root, rec, reason):
    """Propagate postflight disqualification into both the ledger record and its on-disk archives (H24)."""
    rec["status"] = "stale"
    rec["certifiable_run"] = False
    rec["mid_drift_reason"] = reason

    log_rel = rec.get("log")
    if log_rel:
        log_p = Path(log_rel) if Path(log_rel).is_absolute() else (Path(root) / log_rel)
        if log_p.is_file():
            lines = log_p.read_text(encoding="utf-8", errors="replace").splitlines()
            updated = False
            for idx in range(len(lines) - 1, -1, -1):
                if lines[idx].startswith(LOG_META_PREFIX):
                    try:
                        meta = json.loads(lines[idx][len(LOG_META_PREFIX):])
                    except ValueError:
                        break
                    if isinstance(meta, dict):
                        meta["status"] = "stale"
                        meta["certifiable_run"] = False
                        meta["invalidated_reason"] = reason
                        lines[idx] = f"{LOG_META_PREFIX}{json.dumps(meta, sort_keys=True, separators=(',', ':'))}"
                        updated = True
                    break
            if updated:
                log_p.write_text("\n".join(lines) + "\n", encoding="utf-8")
                rec["log_sha256"] = sha256_file(log_p)

    ev_rel = rec.get("evidence_path")
    if ev_rel:
        ev_p = Path(ev_rel) if Path(ev_rel).is_absolute() else (Path(root) / ev_rel)
        if ev_p.is_file():
            try:
                ev_obj = json.loads(ev_p.read_text(encoding="utf-8"))
            except (OSError, ValueError):
                ev_obj = None
            if isinstance(ev_obj, dict):
                ev_obj["ok"] = False
                ev_obj["certifiable_run"] = False
                ev_obj["log_sha256"] = rec.get("log_sha256")
                probs = list(ev_obj.get("problems") or ())
                if reason not in probs:
                    probs.append(reason)
                ev_obj["problems"] = probs
                ev_p.write_text(json.dumps(ev_obj, indent=2) + "\n", encoding="utf-8")
                rec["evidence_ok"] = False
                rec["evidence_sha256"] = sha256_file(ev_p)
                rec["evidence_problems"] = probs


def _verify_and_build_evidence(root, item, norm_cmd, check_spec, manifest, run_id,
                               code, child_text, trx_dir, began, evidence_path):
    """Run runner-equivalent test/native-flavor/CI verification BEFORE cleanup (H3, H5, H11)."""
    cid = item["check"]
    source = results.kind(norm_cmd)
    expected_flavor = native_flavor.expected_flavor_for_check(check_spec)
    projects = check_spec.get("projects", ())
    observed_flavor_record = None
    cov_report_rel = None
    cov_report_sha = None
    cov_run_id = None
    problems = [f"Exit code {code}"] if code else []

    if cid == "ci.full":
        evidence = results.Evidence("exit code")
        cov_src = Path(root) / "artifacts/coverage.json"
        if code == 0:
            if not cov_src.is_file():
                problems.append("ci.full completed without writing artifacts/coverage.json")
            elif cov_src.stat().st_mtime < began:
                problems.append("artifacts/coverage.json is older than this ci.full run")
            else:
                parse_ok = False
                cov_obj = None
                try:
                    cov_obj = json.loads(cov_src.read_text(encoding="utf-8"))
                    parse_ok = True
                except (OSError, ValueError) as exc:
                    problems.append(f"artifacts/coverage.json is unreadable: {exc}")
                if parse_ok:
                    expected_cfg = check_spec.get("configuration") or "Debug"
                    cov_probs = validate_ci_coverage_payload(
                        cov_obj, manifest, expected_configuration=expected_cfg
                    )
                    if cov_probs:
                        problems.extend(cov_probs)
                    else:
                        cov_dst = evidence_path.with_suffix(".coverage.json")
                        shutil.copy2(cov_src, cov_dst)
                        cov_report_rel = _rel_or_abs(root, cov_dst)
                        cov_report_sha = sha256_file(cov_dst)
                        cov_run_id = cov_obj["run_id"]
    elif source == "trx":
        evidence = results.read_trx(
            trx_dir, began, configuration=check_spec.get("configuration"), run_id=run_id
        )
        if expected_flavor is not None and evidence.reports:
            trx_files = sorted(Path(trx_dir).glob("*.trx"))
            expected_asm = Path(projects[0]).stem if len(projects) == 1 and projects[0].endswith(".csproj") else None
            observed_flavor_record = native_flavor.inspect_trx_files(
                trx_files,
                expected_assembly=expected_asm,
                expected_mode=check_spec.get("native_mode"),
                repo_root=root,
            )
            evidence.native_flavor = observed_flavor_record["flavor"]
            evidence.expected_native_flavor = expected_flavor
            evidence.problems.extend(observed_flavor_record.get("problems") or ())
            if expected_asm:
                evidence.problems.extend(native_flavor.verify_suite_flavors(
                    {expected_asm: observed_flavor_record},
                    {expected_asm: expected_flavor},
                    [expected_asm],
                    expected_modes={expected_asm: check_spec.get("native_mode")},
                ))
    elif source == "cargo-package":
        crate, features, target = results.extract_cargo_expectation(norm_cmd, check_spec)
        unwrapped = results._unwrap_command(norm_cmd)
        evidence = results.read_cargo_package(
            child_text,
            expected_crate=crate,
            expected_features=features or None,
            expected_target=target,
            allow_filtered=bool(item.get("filter")),
            require_metadata=unwrapped[:1] == ["make"] and bool(results.NATIVE_TEST_TARGETS.intersection(unwrapped[1:])),
        )
        if evidence.native_flavor is not None:
            observed_flavor_record = {
                "flavor": evidence.native_flavor,
                "features": list(evidence.features),
                "verified_by": "cargo-metadata",
            }
    else:
        evidence = results.read_log(source, child_text)
        if expected_flavor is not None and results._unwrap_command(norm_cmd)[:1] == ["cargo"]:
            observed_flavor_record = native_flavor.verify_cargo_workspace_command(
                norm_cmd, child_text, expected_flavor, check_spec.get("features", ()),
                cwd=Path(root) / item.get("cwd", "."),
            )
            evidence.native_flavor = observed_flavor_record["flavor"]
            evidence.expected_native_flavor = expected_flavor
            evidence.problems.extend(observed_flavor_record["problems"])

    enforce_flavor = expected_flavor if (
        cid != "ci.full" and (
            source in ("trx", "cargo-package")
            or (expected_flavor is not None and results._unwrap_command(norm_cmd)[:1] == ["cargo"])
        )
    ) else None
    problems += results.judge(
        evidence, projects, item.get("filter"), manifest.get("allowed_skips", {}),
        expected_flavor=enforce_flavor,
    )
    problems = list(dict.fromkeys(problems))
    if item.get("filter") and source in ("trx", "cargo-package"):
        problems += results.check_executed_filter_bounds(evidence, expected_filter=item.get("filter"))

    return {
        "schema_version": SCHEMA_VERSION,
        "run_id": run_id,
        "check": cid,
        "subject": item.get("subject") or "",
        "command": norm_cmd,
        "cwd": item.get("cwd", "."),
        "filter": item.get("filter"),
        "source": source,
        "exit_code": code,
        "ok": not problems,
        "problems": problems,
        "executed": evidence.executed,
        "executed_names": sorted(evidence.names),
        "native_flavor": evidence.native_flavor,
        "expected_native_flavor": expected_flavor,
        "native_flavor_record": observed_flavor_record,
        "coverage_report_path": cov_report_rel,
        "coverage_report_sha256": cov_report_sha,
        "coverage_run_id": cov_run_id,
        "tests": evidence.report() if source != "exit code" else None,
    }


def _run_one_with_evidence(root, item, manifest, clean_env, child_log, evidence_path, run_id, exec_fn, *,
                           bridge_script=None):
    """Execute one command, preserving cleanup.py wrappers on Cargo checks and inspecting TRX before cleanup (H3/H16)."""
    cid = item["check"]
    check_spec = manifest.get("checks", {}).get(cid, {})
    norm_cmd = normalize_command(item["command"])
    needs_ev = requires_evidence(norm_cmd, check_spec, check_id=cid)
    source = results.kind(norm_cmd)

    use_cleanup_bridge = (
        exec_fn is runner.stream
        and source == "trx"
        and os.name != "nt"
        and not runner.owned(root)
        and (root / "tools/validation/cleanup.py").is_file()
    )
    if use_cleanup_bridge:
        entry_script = str(bridge_script or (Path(__file__).resolve().parent / "keep_results.py"))
        with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", suffix=".json", delete=False) as spec_f:
            spec_path = Path(spec_f.name)
            json.dump({
                "root": str(root), "item": item, "run_id": run_id,
                "child_log": str(child_log), "evidence_path": str(evidence_path),
            }, spec_f)
        try:
            bridge_cmd = [
                sys.executable, "-B", str(root / "tools/validation/cleanup.py"), "gate", "--",
                sys.executable, "-B", entry_script, "_exec-check", str(spec_path),
            ]
            proc = subprocess.run(bridge_cmd, cwd=root, env=clean_env)
            code = proc.returncode
        finally:
            spec_path.unlink(missing_ok=True)
        if not evidence_path.is_file():
            return code, {
                "ok": False, "source": source,
                "problems": [f"Evidence report was not written by cleanup bridge (exit={code})"],
                "executed": 0, "native_flavor": None,
            }
        try:
            parsed_ev = json.loads(evidence_path.read_text(encoding="utf-8"))
        except (OSError, ValueError) as exc:
            return code or 1, {
                "ok": False, "source": source,
                "problems": [f"Evidence report unreadable ({exc})"],
                "executed": 0, "native_flavor": None,
            }
        if not isinstance(parsed_ev, dict):
            return code or 1, {
                "ok": False, "source": source,
                "problems": ["Evidence report must be a JSON object"],
                "executed": 0, "native_flavor": None,
            }
        return code, parsed_ev

    began = time.time() - 1
    with tempfile.TemporaryDirectory(prefix="ravia-keep-ev-") as trx_dir:
        # H16: preserve cleanup.py wrapper on item["command"] for execution; use norm_cmd for interpretation only!
        run_cmd = list(item["command"])
        exp_flavor = native_flavor.expected_flavor_for_check(check_spec)
        if source == "trx":
            run_cmd = [*run_cmd, f"TEST_RESULTS={trx_dir}"] if norm_cmd[:1] == ["make"] else \
                [*run_cmd, "--logger", "trx", "--results-directory", str(trx_dir)]
        elif exp_flavor is not None and results._unwrap_command(norm_cmd)[:1] == ["cargo"]:
            run_cmd = native_flavor.instrument_cargo_workspace_command(run_cmd, exp_flavor)
        code = exec_fn(run_cmd, root / item.get("cwd", "."), clean_env, child_log)
        child_text = child_log.read_text(encoding="utf-8", errors="replace") if child_log.is_file() else ""
        if needs_ev:
            ev_payload = _verify_and_build_evidence(
                root, item, norm_cmd, check_spec, manifest, run_id, code, child_text, trx_dir, began, evidence_path
            )
            return code, ev_payload
    return code, None


def _handle_exec_check_bridge(spec_path):
    """Internal helper executed inside `cleanup.py gate` to run a TRX check and inspect BEFORE cleanup."""
    spec = json.loads(Path(spec_path).read_text(encoding="utf-8"))
    root = Path(spec["root"]).resolve()
    item = spec["item"]
    manifest = planner.load_manifest(root)
    check_spec = manifest.get("checks", {}).get(item["check"], {})
    child_log = Path(spec["child_log"])
    evidence_path = Path(spec["evidence_path"])
    clean_env = runner.clean_env(os.environ)
    began = time.time() - 1
    with tempfile.TemporaryDirectory(prefix="ravia-keep-trx-") as trx_dir:
        norm_cmd = normalize_command(item["command"])
        run_cmd = [*norm_cmd, f"TEST_RESULTS={trx_dir}"] if norm_cmd[:1] == ["make"] else \
            [*norm_cmd, "--logger", "trx", "--results-directory", str(trx_dir)]
        code = runner.stream(run_cmd, root / item.get("cwd", "."), clean_env, child_log)
        child_text = child_log.read_text(encoding="utf-8", errors="replace") if child_log.is_file() else ""
        ev_payload = _verify_and_build_evidence(
            root, item, norm_cmd, check_spec, manifest, spec["run_id"], code, child_text, trx_dir, began, evidence_path
        )
        evidence_path.write_text(json.dumps(ev_payload, indent=2) + "\n", encoding="utf-8")
    return 0 if code == 0 and ev_payload.get("ok") else (code or 1)
