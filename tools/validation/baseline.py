"""Measure existing gates in an isolated copy. No build products go back to the checkout."""

import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import platform
import shutil
import signal
import statistics
import subprocess
import sys
import tempfile
import time
import tomllib
import xml.etree.ElementTree as ET

from processes import NestedBuilds

ROOT = Path(__file__).resolve().parents[2]
LSP = "tests/Ravia.LanguageServer.Tests/Ravia.LanguageServer.Tests.csproj"
EDIT = "src/Ravia.LanguageServer/Program.cs"
MODEL = Path("tools/ravia-model")
RUST = ("native/target", "samples/Ravia.Samples.M6b/rust/target")
SAMPLE_SECONDS = 0.5


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT)


def snapshot(dest):
    """Include local inputs, even new files, but exclude ignored output trees."""
    names = git("ls-files", "-z", "--cached", "--others", "--exclude-standard").split(b"\0")
    digest = hashlib.sha256()
    for raw in sorted(set(names) - {b""}):
        name = os.fsdecode(raw)
        source = ROOT / name
        if source.is_symlink() or not source.resolve().is_relative_to(ROOT):
            raise ValueError(f"Cannot isolate {name}")
        if not source.exists():
            continue
        out = dest / name
        out.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(source, out)
        digest.update(raw + b"\0" + hashlib.sha256(out.read_bytes()).digest())
    return digest.hexdigest()


def disk(path):
    if not path.exists():
        return 0
    # Active compilers can rename files mid-sample. Skip incomplete samples.
    result = subprocess.run(["du", "-sk", str(path)], stdout=subprocess.PIPE,
                            stderr=subprocess.DEVNULL, text=True)
    if result.returncode:
        return None
    return int(result.stdout.split()[0]) * 1024


def sample_disk(run, root, temp):
    total = disk(temp)
    rust = [disk(root / p) for p in RUST]
    if total is not None:
        run["peak_bytes"] = max(total, run.get("peak_bytes", 0))
    if None not in rust:
        run["repo_rust_target_peak_bytes"] = max(sum(rust), run.get("repo_rust_target_peak_bytes", 0))


def suites(root):
    reports = []
    for path in sorted(root.glob("tests/*/TestResults/*.trx")):
        tree = ET.parse(path)
        times = tree.find("{*}Times")
        slow = sorted(((r.get("duration", ""), r.get("testName", ""))
                       for r in tree.findall(".//{*}UnitTestResult")), reverse=True)
        reports.append({"project": path.parents[1].name,
                        "counts": tree.find(".//{*}Counters").attrib,
                        "times": times.attrib if times is not None else {},
                        "slowest": slow[:5]})
    return reports


def stop_group(proc):
    """Signal only the isolated session. A shell may exit before its workers."""
    try:
        os.killpg(proc.pid, signal.SIGTERM)
        deadline = time.monotonic() + 10
        while time.monotonic() < deadline:
            proc.poll()
            os.killpg(proc.pid, 0)
            time.sleep(0.1)
        os.killpg(proc.pid, signal.SIGKILL)
    except ProcessLookupError:
        pass
    proc.wait()


def check_cargo_paths(root, env):
    """Some recipes unset CARGO_TARGET_DIR. Reject config that redirects those builds."""
    home = Path(env.get("CARGO_HOME", Path.home() / ".cargo")).resolve()
    dirs = {home, *(p / ".cargo" for p in (root, *root.parents))}
    dirs.update(root.rglob(".cargo"))
    for directory in dirs:
        for name in ("config", "config.toml"):
            path = directory / name
            if path.is_file():
                config = tomllib.loads(path.read_text())
                build = config.get("build", {})
                if "target-dir" in build or "build-dir" in build or "include" in config:
                    raise ValueError(f"Cannot guarantee local Cargo output paths with {path}")


def run_command(command, root, env, run=None):
    proc = subprocess.Popen(command, cwd=root, env=env, start_new_session=True)
    probe = NestedBuilds()
    next_disk = time.monotonic() + 5
    try:
        while True:
            try:
                status = proc.wait(timeout=SAMPLE_SECONDS if run is not None else None)
                return status if status >= 0 else 128 - status
            except subprocess.TimeoutExpired:
                probe.observe(proc.pid)
                if time.monotonic() >= next_disk:
                    sample_disk(run, root, root.parent)
                    next_disk = time.monotonic() + 5
    finally:
        # Even a successful shell may leave child workers behind.
        cleanup = time.monotonic()
        stop_group(proc)
        if run is not None:
            run["worker_cleanup_seconds"] = time.monotonic() - cleanup
            run["nested"] = probe.summary()


def missing_suites(root, target, reports):
    if target == "test-lane":
        expected = {Path(LSP).stem}
    else:
        solution = ET.parse(root / "RaviaUi.slnx")
        expected = set()
        for project in solution.iter("Project"):
            path = root / project.attrib["Path"]
            if path.suffix == ".csproj" and (
                    ET.parse(path).findtext(".//IsTestProject", "").lower() == "true"):
                expected.add(path.stem)
        if not expected:
            raise ValueError("No test projects in RaviaUi.slnx")
    executed = {s["project"] for s in reports if int(s["counts"]["executed"]) > 0}
    return sorted(expected - executed)


def measure(root, temp, env, name, command, report):
    trace = temp / "commands.jsonl"
    trace.write_text("")
    run = {"scenario": name, "command": command}
    report["runs"].append(run)
    sample_disk(run, root, temp)
    start = time.monotonic()
    try:
        code = run_command(command, root, dict(env, RAVIA_TIMINGS=str(trace)), run)
    finally:
        run["command_seconds"] = time.monotonic() - start - run.get("worker_cleanup_seconds", 0)
    run["exit"] = code
    sample_disk(run, root, temp)
    print(f"[DX1] {name} {run['command_seconds']:.2f}s", flush=True)
    try:
        run["stages"] = [json.loads(line) for line in trace.read_text().splitlines()]
        run["suites"] = suites(root)
    except (OSError, ValueError, ET.ParseError, AttributeError) as exc:
        run["report_error"] = str(exc)
        return code or 1
    if code:
        return code
    # Some existing shell recipes continue after an intermediate command fails.
    if not run["stages"] or any(stage["exit"] for stage in run["stages"]):
        run["report_error"] = "Missing timing data or failed intermediate command"
        return 1
    if command[1] == "ci" and not any(stage["stage"] == "model.test" for stage in run["stages"]):
        run["report_error"] = "Partial CI measurement: provision tools/ravia-model before benchmarking"
        print(run["report_error"], file=sys.stderr)
        return 1
    if command[1] in ("test-lane", "ci"):
        missing = missing_suites(root, command[1], run["suites"])
        if missing:
            run["report_error"] = f"Missing test execution: {missing}"
            return 1
    return 0


def language_series(root, temp, env, report):
    command = ["make", "test-lane", "PROJECT=" + LSP, "FILTER="]
    source = root / EDIT
    pristine = source.read_bytes()
    result_dir = root / Path(LSP).parent / "TestResults"
    for i, label in enumerate(["cold", "unchanged", "edit-1", "edit-2", "edit-3"]):
        if i >= 2:
            if i > 2:
                # Restore a built, unedited state between identical trials.
                source.write_bytes(pristine)
                code = run_command(["dotnet", "build", "-nr:false", LSP], root, env)
                if code:
                    return code
            source.write_bytes(pristine + b"\n// DX1 controlled recompilation\n")
        if result_dir.exists():
            shutil.rmtree(result_dir)
        code = measure(root, temp, env, label, command, report)
        if code:
            return code
        if any((root / p).exists() for p in RUST):
            raise RuntimeError("Unexpected Rust output during language server measurement")
    report["warm_edit_median_seconds"] = statistics.median(
        run["command_seconds"] for run in report["runs"] if run["scenario"].startswith("edit-"))
    return 0


def benchmark(gate, temp, report):
    root = temp / "repo"
    scratch = temp / "tmp"
    scratch.mkdir()
    env = dict(os.environ, TMPDIR=str(scratch) + "/", TMP=str(scratch),
               TEMP=str(scratch), MSBUILDDISABLENODEREUSE="1")
    for key in ("CARGO_TARGET_DIR", "RAVIA_CARGO_TARGET_DIR", "CARGO_BUILD_TARGET_DIR",
                "CARGO_BUILD_BUILD_DIR", "RAVIA_TIMINGS", "RAVIA_RUN_ID", "RAVIA_RUN_TMP", "MAKEFLAGS", "MAKEOVERRIDES",
                "MFLAGS", "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE"):
        env.pop(key, None)
    # The snapshot is this run's private checkout, so Make must not start a second owner in it.
    env["RAVIA_RUN_EXTERNAL"] = str(root)
    report["inputs"] = snapshot(root)
    check_cargo_paths(root, env)
    if gate == "language":
        return language_series(root, temp, env, report)
    if gate == "ci":
        for folder in ("node_modules", "vendor"):
            dep = MODEL / folder
            if (ROOT / dep).is_dir():
                shutil.copytree(ROOT / dep, root / dep, symlinks=True)
        report["model_provisioned"] = all((root / MODEL / p).exists() for p in
            ("node_modules", "vendor/basis_encoder.wasm"))
    return measure(root, temp, env, gate, ["make", gate], report)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("gate", choices=["ci", "language", "aot-check", "aot-check-mobile", "docs"])
    parser.add_argument("--report", type=Path, required=True)
    args = parser.parse_args()
    args.report.parent.mkdir(parents=True, exist_ok=True)
    report = {"revision": git("rev-parse", "HEAD").decode().strip(),
              "branch": git("branch", "--show-current").decode().strip(),
              "platform": platform.platform(), "started": datetime.now(timezone.utc).isoformat(),
              "gate": args.gate, "runs": []}
    with args.report.open("x") as output:
        start = time.monotonic()
        owner = tempfile.TemporaryDirectory(prefix="ravia-dx1-", dir="/tmp")
        temp = Path(owner.name).resolve()
        report["root"] = str(temp)
        try:
            print(f"[DX1] isolated root {temp}", flush=True)
            report["exit"] = benchmark(args.gate, temp, report)
        except KeyboardInterrupt:
            report["exit"] = 130
        finally:
            try:
                report["before_cleanup_bytes"] = disk(temp)
            finally:
                cleanup = time.monotonic()
                try:
                    owner.cleanup()
                except OSError as exc:
                    report["cleanup_error"] = str(exc)
                    report["exit"] = report.get("exit") or 1
                    print(f"[DX1] Cleanup failed for {temp}: {exc}", file=sys.stderr)
                finally:
                    report["cleanup_seconds"] = time.monotonic() - cleanup
                    report["total_seconds"] = time.monotonic() - start
                    report["removed"] = not temp.exists()
                    if not report["removed"]:
                        report["residual_bytes"] = disk(temp)
                        report["exit"] = report.get("exit") or 1
                    json.dump(report, output, indent=2)
                    print(f"[DX1] {args.report} removed={report['removed']}", flush=True)
        return report["exit"]


if __name__ == "__main__":
    def interrupt(*_):
        raise KeyboardInterrupt
    signal.signal(signal.SIGTERM, interrupt)
    sys.exit(main())
