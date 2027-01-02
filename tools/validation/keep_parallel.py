#!/usr/bin/env python3
"""Fail-closed bounded DAG concurrency policy for `tools/validation/keep_results.py`.

Separates quiet-host exclusive checks (`ci.full`, GPU smoke checks, pack producers, Chromium E2E,
and any unlisted check) from explicitly allowlisted parallel-safe checks with conflict groups so
concurrent checks never contend on GPU timing gates or shared build/output folders.
"""

from __future__ import annotations

from concurrent.futures import FIRST_COMPLETED, ThreadPoolExecutor, wait as wait_futures
from contextlib import nullcontext
import threading

import cleanup
import manifest_schema

# Only checks explicitly allowlisted here may overlap with another check. Everything else
# (including ci.full, aot.desktop, package.pack*, package.verify*,
# web.e2e, web.parity, and any unknown check) defaults to strictly exclusive execution.
PARALLEL_SAFE_CHECKS = frozenset({
    "android.adapter-consumers",
    "android.consumers",
    "android.source-and-pack",
    "aot.mobile-android",
    "aot.mobile-ios",
    "build.android",
    "build.android-three",
    "build.ios",
    "build.ios-three",
    "docs.build",
    "ide.rider-bundle",
    "ide.tests",
    "ide.vscode-bundle",
    "native.modes",
    "rust.mobile",
    "text.shell-syntax",
    "text.whitespace",
    "validation.selftest",
})

# Checks whose child environment must NOT inherit the outer shared-wave `RAVIA_RUN_*` variables
# (e.g., validation.selftest runs test_cleanup.py in disposable repos).
ISOLATED_ENV_CHECKS = frozenset({
    "text.shell-syntax",
    "text.whitespace",
    "validation.selftest",
})

# Mutual-exclusion groups for parallel-safe checks that write shared output directories.
CONFLICT_GROUPS = {
    # All checks that invoke Release MSBuild over shared `src/*` or `samples/*` projects cannot overlap.
    "dotnet-release-src": frozenset({
        "android.source-and-pack",
        "aot.mobile-android",
        "aot.mobile-ios",
        "build.android",
        "build.android-three",
        "build.ios",
        "build.ios-three",
        "ide.rider-bundle",
        "ide.vscode-bundle",
    }),
    "native-cargo-write": frozenset({
        "android.source-and-pack",
        "aot.mobile-android",
        "aot.mobile-ios",
        "build.android",
        "build.android-three",
        "build.ios",
        "build.ios-three",
        "rust.mobile",
    }),
}


def is_exclusive(check_id: str) -> bool:
    """Fail closed: any check not explicitly allowlisted runs exclusively on a quiet host."""
    return check_id not in PARALLEL_SAFE_CHECKS


def check_conflict_groups(check_id: str) -> set[str]:
    return {name for name, members in CONFLICT_GROUPS.items() if check_id in members}


def conflicts_with(check_a: str, check_b: str) -> bool:
    if check_a == check_b:
        return True
    if is_exclusive(check_a) or is_exclusive(check_b):
        return True
    return bool(check_conflict_groups(check_a) & check_conflict_groups(check_b))


def env_for_check(base_env: dict[str, str], check_id: str, pristine_env: dict[str, str]) -> dict[str, str]:
    """Return the child env for `check_id`, isolating non-Rust/selftest checks from shared wave vars."""
    if check_id in ISOLATED_ENV_CHECKS:
        env = dict(pristine_env)
        for key in ("RAVIA_RUN_ID", "RAVIA_RUN_SHARED", "RAVIA_RUN_TMP"):
            env.pop(key, None)
        return env
    return dict(base_env)


def deps_satisfied(deps, catalog, passed_ids, failed_or_blocked):
    """Return `(ready: bool, blocked_by: list[str])` respecting transitive `covered_by` supersets."""
    blocked = []
    waiting = False
    for dep in deps:
        if dep not in catalog:
            continue
        if dep in failed_or_blocked:
            blocked.append(dep)
            continue
        if dep in passed_ids:
            continue
        cov_chain = [
            *manifest_schema.covering_chain(catalog, dep),
            *manifest_schema.superseding_checks(catalog, dep),
        ]
        if any(cov in passed_ids for cov in cov_chain):
            continue
        if cov_chain and any(cov in failed_or_blocked for cov in cov_chain):
            blocked.append(dep)
            continue
        waiting = True
    return (not blocked and not waiting), sorted(set(blocked))


def pick_ready_batch(pending, running_ids, catalog, passed_ids, failed_or_blocked, deps_fn, max_workers):
    """Select `(blocked_items, launch_items)` without violating dependencies, exclusivity, or conflicts."""
    blocked_items = []
    launch_items = []
    active_ids = list(running_ids)
    has_exclusive_running = any(is_exclusive(cid) for cid in active_ids)

    for item in pending:
        cid = item["check"]
        deps = deps_fn(item)
        ready, bad = deps_satisfied(deps, catalog, passed_ids, failed_or_blocked)
        if bad:
            blocked_items.append((item, bad))
            continue
        if not ready:
            continue
        if has_exclusive_running or len(active_ids) >= max_workers:
            continue
        if is_exclusive(cid):
            if active_ids:
                continue
            launch_items.append(item)
            active_ids.append(cid)
            has_exclusive_running = True
            break
        if any(conflicts_with(cid, other) for other in active_ids):
            continue
        launch_items.append(item)
        active_ids.append(cid)
    return blocked_items, launch_items


def wave_session_context(root, *, enabled: bool, base_env: dict[str, str]):
    """Enter a shared disposable Rust gate session when enabled and not already inside one."""
    if not enabled or base_env.get("RAVIA_RUN_ID"):
        return nullcontext(None)
    return cleanup.shared_gate_session(root, label="keep-results-wave", env=base_env)


def run_dag(
    selected,
    *,
    catalog,
    passed_ids,
    failed_or_blocked,
    deps_fn,
    max_workers: int,
    on_blocked,
    can_launch,
    run_one,
    on_result,
):
    """Execute `selected` items respecting DAG deps, exclusivity, conflict groups, and drift aborts."""
    pending = list(selected)
    running_futs = {}
    state_lock = threading.Lock()
    effective_workers = max(1, int(max_workers or 1))

    with ThreadPoolExecutor(max_workers=effective_workers) as pool:
        while pending or running_futs:
            with state_lock:
                running_ids = [item["check"] for item in running_futs.values()]
                blocked_items, launch_items = pick_ready_batch(
                    pending, running_ids, catalog, passed_ids, failed_or_blocked, deps_fn, effective_workers
                )
                for item, bad_deps in blocked_items:
                    pending.remove(item)
                    on_blocked(item, bad_deps)

                launched_any = False
                for item in launch_items:
                    ok_to_start, should_abort = can_launch(item)
                    if should_abort:
                        pending.clear()
                        break
                    if not ok_to_start:
                        pending.remove(item)
                        continue
                    pending.remove(item)
                    fut = pool.submit(run_one, item)
                    running_futs[fut] = item
                    launched_any = True

                # Deadlock guard: if nothing is running and nothing could launch while pending stays non-empty,
                # every remaining item has an unsatisfied/unplanned dependency; block them explicitly.
                if not running_futs and not launched_any and pending:
                    for item in list(pending):
                        deps = [d for d in deps_fn(item) if d in catalog and d not in passed_ids]
                        pending.remove(item)
                        on_blocked(item, sorted(set(deps)) or ["unmet-dependency"])
                    break

            if not running_futs:
                continue
            done, _ = wait_futures(running_futs.keys(), return_when=FIRST_COMPLETED)
            for fut in done:
                item = running_futs.pop(fut)
                outcome = fut.result()
                with state_lock:
                    should_abort = on_result(item, outcome)
                    if should_abort:
                        pending.clear()
