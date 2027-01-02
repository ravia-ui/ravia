#!/usr/bin/env python3
"""Verify Release NativeAOT desktop sample publish and run --smoke-check gates (`make aot-check`).

Separates compilation/publish from quiet-GPU smoke checks:
  - Defaults to `RAVIA_AOT_WORKERS=1` (honoring DX2 W4's 10-core `ilc` saturation finding, while
    allowing opt-in `--workers N` on larger hosts to publish N samples in parallel before running
    all GPU smoke checks strictly serially on a quiet GPU).
  - Reuses warm Release Rust artifacts when running inside a shared wave gate session.
"""

from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor, as_completed
import hashlib
import os
from pathlib import Path
import platform
import shutil
import subprocess
import sys

sys.dont_write_bytecode = True

ROOT = Path(__file__).resolve().parents[2]
RUST_MANIFEST = ROOT / "native/Cargo.toml"
SOFTWARE_SMOKE_SAMPLES = frozenset({"Ravia.Samples.M14", "Ravia.Samples.M16"})
SOFTWARE_POLICY_DISABLED_SAMPLES = frozenset({"Ravia.Samples.M14"})


def _sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def _host_rid() -> str:
    sys_name = platform.system().lower()
    os_part = "osx" if sys_name == "darwin" else sys_name
    mach = platform.machine().lower()
    arch = "x64" if mach in ("x86_64", "amd64") else ("arm64" if mach in ("aarch64", "arm64") else mach)
    return f"{os_part}-{arch}"


def _host_dylib() -> str:
    return "libravia_native.dylib" if platform.system() == "Darwin" else "libravia_native.so"


def _run(cmd, *, cwd=ROOT, env=None):
    proc = subprocess.run(cmd, cwd=cwd, env=env)
    if proc.returncode != 0:
        raise RuntimeError(f"command failed (exit {proc.returncode}): {' '.join(map(str, cmd))}")


def _build_desktop_rust(root: Path, env: dict[str, str]):
    manifest = root / "native/Cargo.toml"
    if not manifest.is_file():
        return
    rid = _host_rid()
    dylib = _host_dylib()
    stamp = root / "tools/ravia-native-stamp.py"
    pre_cmd = [
        sys.executable, "-B", str(stamp),
        "--manifest", str(manifest), "--package", "ravia_native", "--lib-name", "ravia_native",
        "--target-os", "desktop", "--rid", rid, "--profile", "release", "--flavor", "default",
        "--target-dir", "native/target",
    ]
    _run(pre_cmd, cwd=root, env=env)
    cargo_env = {k: v for k, v in env.items() if k != "CARGO_TARGET_DIR"}
    _run(["cargo", "build", "--manifest-path", str(manifest), "-p", "ravia_native", "--lib", "--release"],
         cwd=root, env=cargo_env)
    dylib_path = root / "native/target/release" / dylib
    if platform.system() == "Darwin" and dylib_path.is_file():
        _run([str(root / "tools/ravia-cargo-build.sh"), "--fix-macos-dylib", str(dylib_path)],
             cwd=root, env=env)
    post_cmd = [
        sys.executable, "-B", str(stamp), "--post-build",
        "--manifest", str(manifest), "--package", "ravia_native", "--lib-name", "ravia_native",
        "--target-os", "desktop", "--rid", rid, "--profile", "release", "--flavor", "default",
        "--target-dir", "native/target",
        "--extra-output", f"native/target/release/{dylib}",
        "--extra-output", "native/target/release/libravia_native.a",
    ]
    _run(post_cmd, cwd=root, env=env)


def _publish_sample(root: Path, proj_rel: str, env: dict[str, str]) -> tuple[str, Path, Path]:
    proj = (root / proj_rel).resolve()
    name = proj.stem
    sample_dir = proj.parent
    pub_dir = sample_dir / "bin/Release/aot-publish"
    shutil.rmtree(pub_dir, ignore_errors=True)
    _run(["dotnet", "publish", str(proj), "-c", "Release", "-o", str(pub_dir)], cwd=root, env=env)

    binary = pub_dir / name
    if not (binary.is_file() and os.access(binary, os.X_OK)):
        raise RuntimeError(f"expected NativeAOT executable {binary} was not produced")
    if (pub_dir / f"{name}.dll").exists():
        raise RuntimeError(f"{pub_dir} contains managed {name}.dll; project did not publish with PublishAot=true")
    for sidecar in ("libravia_native.dylib", "libravia_native.so", "ravia_native.dll"):
        if (pub_dir / sidecar).exists():
            raise RuntimeError(
                f"NativeAOT publish directory {pub_dir} must not ship sidecar libravia_native dynamic library"
            )
    return name, sample_dir, pub_dir


def _verify_software_policy_disabled(
    root: Path,
    name: str,
    sample_dir: Path,
    *,
    notes_path: Path,
    keep_publish: bool,
    env: dict[str, str],
) -> None:
    """Prove -p:RaviaEnableSoftwareRenderer=false disables CPU fallback in NativeAOT with 0 Cargo rebuild."""
    proj = sample_dir / f"{name}.csproj"
    pub_dir = sample_dir / "bin/Release/aot-publish-sw-disabled"
    static_lib = root / "native/target/release/libravia_native.a"
    before_sha = _sha256_file(static_lib) if static_lib.is_file() else None
    before_mtime = static_lib.stat().st_mtime_ns if static_lib.is_file() else None

    shutil.rmtree(pub_dir, ignore_errors=True)
    try:
        _run(
            ["dotnet", "publish", str(proj), "-c", "Release",
             "-p:RaviaEnableSoftwareRenderer=false", "-o", str(pub_dir)],
            cwd=root,
            env=env,
        )
        if before_sha is not None:
            after_sha = _sha256_file(static_lib)
            after_mtime = static_lib.stat().st_mtime_ns
            if after_sha != before_sha or after_mtime != before_mtime:
                raise RuntimeError(
                    f"Publishing {name} with -p:RaviaEnableSoftwareRenderer=false unexpectedly modified "
                    f"{static_lib} (sha {before_sha}->{after_sha}, mtime {before_mtime}->{after_mtime})"
                )
        binary = pub_dir / name
        if not (binary.is_file() and os.access(binary, os.X_OK)):
            raise RuntimeError(f"expected NativeAOT executable {binary} was not produced")
        sw_env = dict(env, RAVIA_NO_ERROR_DIALOG="1")
        proc = subprocess.run(
            [str(binary), "--renderer=software", "--smoke-check"],
            cwd=root,
            env=sw_env,
            capture_output=True,
            text=True,
            check=False,
        )
        combined = (proc.stdout or "") + "\n" + (proc.stderr or "")
        if proc.returncode != 1:
            raise RuntimeError(
                f"{name} -p:RaviaEnableSoftwareRenderer=false --renderer=software expected exit 1, "
                f"got {proc.returncode}:\n{combined}"
            )
        if "UnsupportedMode" not in combined or (
            "RaviaEnableSoftwareRenderer" not in combined and "Ravia.EnableSoftwareRenderer" not in combined
        ):
            raise RuntimeError(
                f"{name} -p:RaviaEnableSoftwareRenderer=false --renderer=software missing UnsupportedMode "
                f"or managed-policy diagnostic:\n{combined}"
            )
        _run([str(binary), "--warmup-shader-cache"], cwd=root, env=env)
        _run(
            [sys.executable, "-B", str(root / "tools/validation/smoke.py"),
             "--notes", str(notes_path), "--", str(binary), "--smoke-check"],
            cwd=root,
            env=env,
        )
        print(
            f"Verified W5.1 NativeAOT managed software policy ({name}): "
            f"libravia_native.a unchanged ({before_sha or 'n/a'}), --renderer=software exit 1 UnsupportedMode, GPU smoke PASS",
            flush=True,
        )
    finally:
        if not keep_publish:
            shutil.rmtree(pub_dir, ignore_errors=True)


def _smoke_and_cleanup(root: Path, name: str, sample_dir: Path, pub_dir: Path,
                       *, notes_path: Path, keep_publish: bool, env: dict[str, str]):
    binary = pub_dir / name
    try:
        _run([str(binary), "--warmup-shader-cache"], cwd=root, env=env)
        _run([sys.executable, "-B", str(root / "tools/validation/smoke.py"),
              "--notes", str(notes_path), "--", str(binary), "--smoke-check"],
             cwd=root, env=env)
        if name in SOFTWARE_SMOKE_SAMPLES:
            sw_env = dict(env, RAVIA_NO_ERROR_DIALOG="1")
            _run([str(binary), "--renderer=software", "--tab=shared", "--smoke-check"],
                 cwd=root, env=sw_env)
        if name in SOFTWARE_POLICY_DISABLED_SAMPLES:
            _verify_software_policy_disabled(
                root, name, sample_dir,
                notes_path=notes_path, keep_publish=keep_publish, env=env,
            )
    finally:
        if not keep_publish:
            rid = _host_rid()
            for stale in (
                pub_dir,
                sample_dir / f"bin/Release/net11.0/{rid}",
                sample_dir / f"obj/Release/net11.0/{rid}",
            ):
                shutil.rmtree(stale, ignore_errors=True)
            if name == "Ravia.Samples.M6b":
                shutil.rmtree(root / "samples/Ravia.Samples.M6b/rust/target/release", ignore_errors=True)


def run_aot_check(projects: list[str], *, root: Path = ROOT, workers: int = 1,
                  keep_publish: bool = False, notes_path: Path | None = None,
                  skip_rust_build: bool = False) -> int:
    if not projects:
        print("No AOT_PROJECTS configured in Makefile yet (wire M0 host/sample here).", flush=True)
        return 0
    env = dict(os.environ)
    notes = notes_path or (root / "artifacts/aot-retries.txt")
    if notes.exists():
        notes.unlink()
    if not skip_rust_build:
        _build_desktop_rust(root, env)

    workers = max(1, min(workers, len(projects)))
    if workers == 1:
        for proj_rel in projects:
            name, sample_dir, pub_dir = _publish_sample(root, proj_rel, env)
            _smoke_and_cleanup(root, name, sample_dir, pub_dir,
                               notes_path=notes, keep_publish=keep_publish, env=env)
    else:
        # Phase 1: bounded concurrent publish (zero GPU smoke while compilers run).
        published: dict[str, tuple[str, Path, Path]] = {}
        try:
            with ThreadPoolExecutor(max_workers=workers) as pool:
                futs = {pool.submit(_publish_sample, root, p, env): p for p in projects}
                for fut in as_completed(futs):
                    p = futs[fut]
                    published[p] = fut.result()
            # Phase 2: strictly serial quiet-GPU smoke checks in deterministic project order.
            for proj_rel in projects:
                name, sample_dir, pub_dir = published[proj_rel]
                _smoke_and_cleanup(root, name, sample_dir, pub_dir,
                                   notes_path=notes, keep_publish=keep_publish, env=env)
        except BaseException:
            if not keep_publish:
                rid = _host_rid()
                for name, sample_dir, pub_dir in published.values():
                    for stale in (
                        pub_dir,
                        sample_dir / f"bin/Release/net11.0/{rid}",
                        sample_dir / f"obj/Release/net11.0/{rid}",
                    ):
                        shutil.rmtree(stale, ignore_errors=True)
            raise

    if notes.is_file() and notes.stat().st_size > 0:
        print("Samples that needed a second attempt:", flush=True)
        print(notes.read_text(encoding="utf-8"), end="", flush=True)
    return 0


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=ROOT)
    parser.add_argument("--workers", type=int, default=None)
    parser.add_argument("--keep-publish", action="store_true")
    parser.add_argument("--skip-rust-build", action="store_true")
    parser.add_argument("--notes", type=Path, default=None)
    parser.add_argument("--projects", nargs="+", required=True)
    args = parser.parse_args(argv)
    if args.workers is None:
        raw_w = os.environ.get("RAVIA_AOT_WORKERS", "1").strip()
        workers = max(1, int(raw_w)) if raw_w else 1
    else:
        workers = max(1, args.workers)
    keep = args.keep_publish or os.environ.get("KEEP_AOT_PUBLISH", "0") == "1"
    try:
        return run_aot_check(
            args.projects, root=args.root, workers=workers, keep_publish=keep,
            notes_path=args.notes, skip_rust_build=args.skip_rust_build,
        )
    except RuntimeError as exc:
        print(f"error: {exc}", file=sys.stderr, flush=True)
        return 1


if __name__ == "__main__":
    sys.exit(main())
