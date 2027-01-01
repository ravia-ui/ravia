#!/usr/bin/env python3
"""Parallel unittest runner for `tools/validation/tests` (`make baseline-test`).

Shards discovered test cases by class (splitting large classes into balanced method chunks)
and runs them across isolated worker processes using only the Python standard library.
Fails closed if any worker crashes or if executed test count differs from discovered count.
"""

from __future__ import annotations

import argparse
from concurrent.futures import ProcessPoolExecutor, as_completed
import io
import os
from pathlib import Path
import sys
import time
import unittest

sys.dont_write_bytecode = True

ROOT = Path(__file__).resolve().parents[2]
TESTS_DIR = Path(__file__).resolve().parent / "tests"
DEFAULT_CHUNK_SIZE = 1
SETUP_CLASS_CHUNK_SIZE = 8
STRIP_ENV = ("RAVIA_RUN_ID", "RAVIA_RUN_SHARED", "RAVIA_RUN_TMP")


def _iter_tests(suite):
    """Yield `(test_id, has_custom_setup_class)` pairs in deterministic discovery order."""
    for item in suite:
        if isinstance(item, unittest.TestSuite):
            yield from _iter_tests(item)
        else:
            has_setup = type(item).setUpClass.__func__ is not unittest.TestCase.setUpClass.__func__
            yield item.id(), has_setup


def discover_shards(start_dir: Path, pattern: str = "test_*.py", chunk_size: int = DEFAULT_CHUNK_SIZE):
    """Discover all tests under `start_dir` and group them into balanced per-class/chunk shards."""
    loader = unittest.TestLoader()
    suite = loader.discover(str(start_dir), pattern=pattern, top_level_dir=str(start_dir))
    by_class: dict[str, list[str]] = {}
    has_setup_cls: dict[str, bool] = {}
    total = 0
    for tid, custom_setup in _iter_tests(suite):
        total += 1
        cls_id = tid.rsplit(".", 1)[0]
        by_class.setdefault(cls_id, []).append(tid)
        has_setup_cls[cls_id] = has_setup_cls.get(cls_id, False) or custom_setup

    shards: list[tuple[str, list[str]]] = []
    for cls_id, tids in sorted(by_class.items()):
        eff_chunk = max(chunk_size, SETUP_CLASS_CHUNK_SIZE) if has_setup_cls.get(cls_id) else chunk_size
        if eff_chunk <= 0 or len(tids) <= eff_chunk:
            shards.append((cls_id, tids))
        else:
            for idx in range(0, len(tids), eff_chunk):
                part = tids[idx:idx + eff_chunk]
                shards.append((f"{cls_id}[{idx // eff_chunk + 1}]", part))
    # Schedule known long-running shards first, then largest shards first (LPT) to minimize tail stragglers.
    shards.sort(key=lambda item: (0 if "CoverageAndLiveScheduleTests" in item[0] else 1, -len(item[1]), item[0]))
    return total, shards


def _run_shard(start_dir_str: str, label: str, test_ids: list[str]):
    """Worker entry point: run one shard of tests in an isolated process."""
    sys.dont_write_bytecode = True
    for key in STRIP_ENV:
        os.environ.pop(key, None)
    if start_dir_str not in sys.path:
        sys.path.insert(0, start_dir_str)
    t0 = time.monotonic()
    loader = unittest.TestLoader()
    suite = loader.loadTestsFromNames(test_ids)
    stream = io.StringIO()
    runner = unittest.TextTestRunner(stream=stream, verbosity=1)
    result = runner.run(suite)
    elapsed = round(time.monotonic() - t0, 3)
    failures = [(str(test), tb) for test, tb in result.failures]
    errors = [(str(test), tb) for test, tb in result.errors]
    skipped = [(str(test), reason) for test, reason in result.skipped]
    return {
        "label": label,
        "expected": len(test_ids),
        "tests_run": result.testsRun,
        "failures": failures,
        "errors": errors,
        "skipped": skipped,
        "elapsed": elapsed,
        "ok": result.wasSuccessful() and result.testsRun == len(test_ids),
    }


def run_all(start_dir: Path = TESTS_DIR, *, pattern: str = "test_*.py", workers: int | None = None,
            chunk_size: int = DEFAULT_CHUNK_SIZE, verbose: bool = False) -> int:
    t0 = time.monotonic()
    discovered_total, shards = discover_shards(start_dir, pattern=pattern, chunk_size=chunk_size)
    if discovered_total == 0:
        print(f"error: no tests discovered in {start_dir} matching {pattern!r}", file=sys.stderr)
        return 1

    if workers is None:
        env_w = os.environ.get("BASELINE_WORKERS", "").strip()
        if env_w:
            workers = max(1, int(env_w))
        else:
            workers = min(8, max(1, os.cpu_count() or 1))
    workers = max(1, min(workers, len(shards)))

    results = []
    worker_crashes = []
    if workers == 1:
        for label, tids in shards:
            results.append(_run_shard(str(start_dir), label, tids))
    else:
        with ProcessPoolExecutor(max_workers=workers) as pool:
            future_map = {
                pool.submit(_run_shard, str(start_dir), label, tids): (label, len(tids))
                for label, tids in shards
            }
            for fut in as_completed(future_map):
                label, expected = future_map[fut]
                try:
                    res = fut.result()
                except BaseException as exc:
                    worker_crashes.append((label, expected, repr(exc)))
                else:
                    results.append(res)
                    if verbose:
                        mark = "OK" if res["ok"] else "FAIL"
                        print(f"[{mark}] {res['label']} ({res['tests_run']} tests, {res['elapsed']:.2f}s)", flush=True)

    elapsed = time.monotonic() - t0
    executed_total = sum(r["tests_run"] for r in results)
    all_failures = [(r["label"], test, tb) for r in results for test, tb in r["failures"]]
    all_errors = [(r["label"], test, tb) for r in results for test, tb in r["errors"]]
    all_skipped = [(r["label"], test, reason) for r in results for test, reason in r["skipped"]]

    for label, test, tb in all_errors:
        print(f"\n======================================================================\n"
              f"ERROR: {test} [{label}]\n----------------------------------------------------------------------\n{tb}",
              file=sys.stderr)
    for label, test, tb in all_failures:
        print(f"\n======================================================================\n"
              f"FAIL: {test} [{label}]\n----------------------------------------------------------------------\n{tb}",
              file=sys.stderr)
    for label, expected, err in worker_crashes:
        print(f"\n======================================================================\n"
              f"WORKER CRASH: {label} (expected {expected} tests): {err}", file=sys.stderr)

    count_mismatch = executed_total != discovered_total
    if count_mismatch:
        print(f"error: executed {executed_total} tests != discovered {discovered_total}", file=sys.stderr)

    slowest = sorted(results, key=lambda r: -r["elapsed"])[:5]
    if slowest:
        top = ", ".join(f"{r['label']}={r['elapsed']:.1f}s" for r in slowest)
        print(f"Slowest shards: {top}", flush=True)
    print("----------------------------------------------------------------------", flush=True)
    print(f"Ran {executed_total} tests in {elapsed:.3f}s ({workers} worker(s), {len(shards)} shards)", flush=True)

    ok = not all_failures and not all_errors and not worker_crashes and not count_mismatch
    if ok:
        skip_note = f" (skipped={len(all_skipped)})" if all_skipped else ""
        print(f"OK{skip_note}", flush=True)
        return 0
    print(f"FAILED (failures={len(all_failures)}, errors={len(all_errors)}, crashes={len(worker_crashes)})",
          file=sys.stderr, flush=True)
    return 1


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--start-dir", type=Path, default=TESTS_DIR)
    parser.add_argument("-p", "--pattern", default="test_*.py")
    parser.add_argument("--workers", type=int, default=None)
    parser.add_argument("--serial", action="store_true", help="Force single-process serial execution.")
    parser.add_argument("--chunk-size", type=int, default=DEFAULT_CHUNK_SIZE)
    parser.add_argument("-v", "--verbose", action="store_true")
    args = parser.parse_args(argv)
    workers = 1 if args.serial else args.workers
    return run_all(args.start_dir, pattern=args.pattern, workers=workers,
                   chunk_size=args.chunk_size, verbose=args.verbose)


if __name__ == "__main__":
    sys.exit(main())
