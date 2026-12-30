#!/usr/bin/env python3
"""Narrow desktop dynamic engine consumer probe (DX2 Step 2.4).

Builds `tests/Ravia.Engine.Tests` once inside a private run directory, stages the exact matching
desktop `ravia_native` dynamic library in a fresh run-local staging directory, launches a fresh
test process (`dotnet test <dll>`), and verifies inside the child process that the OS-loaded
shared library path (`dladdr`) and SHA-256 digest and runtime flavor match the staged artifact.

Supports reusing the exact same compiled managed consumer binary across a second private Rust
edit inside the same run ONLY when all provenance invariants hold (OS, arch, toolchain, ABI/
contract digest, consumer input digest, flavor, configuration, run-local private staging root,
fresh child process, and dynamic non-AOT consumer).
"""

import sys

sys.dont_write_bytecode = True

import argparse
from dataclasses import asdict, dataclass
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import shutil
import subprocess
import tempfile
import uuid

ROOT = Path(__file__).resolve().parents[2]
CONSUMER_PROJECT = "tests/Ravia.Engine.Tests/Ravia.Engine.Tests.csproj"
PROBE_LINE_RE = re.compile(r"\[engine-probe\]\s+(.*)$")

CONTRACT_PATTERNS = (
    "src/Ravia/Arena/FramePacket.cs",
    "src/Ravia/Arena/ElementNode.cs",
    "src/Ravia/Arena/FrameArena*.cs",
    "src/Ravia/Images/AnimatedImageTypes.cs",
    "src/Ravia/Primitives/**",
    "src/Ravia/Video/VideoTypes.cs",
    "src/Ravia/Viewports/**",
    "src/Ravia.Gpu/NativeMethods*.cs",
    "src/Ravia.Gpu/RaviaGpuTypes.cs",
    "src/Ravia.Gpu/RaviaStatus.cs",
    "src/Ravia.Gpu/SoftwareRendererContracts.cs",
    "src/Ravia.Gpu/SurfaceSubmission.cs",
    "native/ravia_geometry/src/lib.rs",
    "native/ravia_frame/Cargo.toml",
    "native/ravia_frame/src/**",
    "native/ravia_layout/Cargo.toml",
    "native/ravia_layout/src/metrics.rs",
    "native/ravia_native/src/abi*.rs",
    "native/ravia_native/src/ffi*.rs",
)

CONSUMER_INPUT_PATTERNS = (
    "Directory.Build.props",
    "Directory.Build.targets",
    "Directory.Packages.props",
    "global.json",
    "src/Ravia.App/msbuild/**",
    "src/Ravia.App/buildTransitive/Ravia.App.Native.*",
    "src/Ravia/**",
    "src/Ravia.Bridge/**",
    "src/Ravia.Gpu/**",
    "tools/Ravia.Analyzers/**",
    "tests/Ravia.Engine.Tests/**",
)

IGNORED_DIRS = frozenset({"bin", "obj", "target", ".git", "TestResults", "__pycache__", ".ravia-stamps"})
VALID_FLAVORS = frozenset({"default", "no-software", "three"})


class ProbePolicyError(RuntimeError):
    """Raised when a Step 2.4 safety invariant or failure control is violated."""


@dataclass(frozen=True)
class Provenance:
    """Complete provenance record captured for every engine probe run and restage."""

    run_id: str
    os_name: str
    arch: str
    rid: str
    configuration: str
    flavor: str
    features: tuple[str, ...]
    link_mode: str
    publish_aot: bool
    toolchain: dict[str, str]
    abi_digest: str
    consumer_input_digest: str
    native_source_revision: str
    native_stamp_digest: str
    run_root: str
    consumer_dll_path: str
    consumer_dll_sha256: str
    staged_lib_path: str
    staged_lib_sha256: str

    def to_dict(self) -> dict:
        data = asdict(self)
        data["features"] = list(self.features)
        return data


def host_os_arch_rid() -> tuple[str, str, str]:
    sys_name = platform.system().lower()
    os_name = "osx" if sys_name == "darwin" else ("win" if sys_name.startswith("win") else "linux")
    machine = platform.machine().lower()
    arch = "arm64" if machine in ("arm64", "aarch64") else ("x64" if machine in ("x86_64", "amd64") else machine)
    return os_name, arch, f"{os_name}-{arch}"


def desktop_dylib_name(os_name: str | None = None) -> str:
    name = os_name or host_os_arch_rid()[0]
    if name == "osx":
        return "libravia_native.dylib"
    if name == "win":
        return "ravia_native.dll"
    return "libravia_native.so"


def flavor_features(flavor: str) -> tuple[str, ...]:
    norm = flavor.strip().lower()
    if norm not in VALID_FLAVORS:
        raise ProbePolicyError(f"Unsupported native flavor {flavor!r}; expected one of {sorted(VALID_FLAVORS)}")
    if norm == "default":
        return ("software-renderer",)
    if norm == "no-software":
        return ()
    return ("software-renderer", "three")


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(65536), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _expand_repo_files(repo_root: Path, patterns: tuple[str, ...]) -> list[Path]:
    found: set[Path] = set()
    for pat in patterns:
        for candidate in repo_root.glob(pat):
            if not candidate.is_file():
                continue
            rel = candidate.relative_to(repo_root)
            if any(part in IGNORED_DIRS for part in rel.parts):
                continue
            found.add(candidate)
    return sorted(found, key=lambda p: p.relative_to(repo_root).as_posix())


def hash_repo_patterns(repo_root: Path, patterns: tuple[str, ...]) -> str:
    hasher = hashlib.sha256()
    for path in _expand_repo_files(repo_root, patterns):
        rel = path.relative_to(repo_root).as_posix()
        hasher.update(rel.encode("utf-8"))
        hasher.update(b"\0")
        hasher.update(sha256_file(path).encode("ascii"))
        hasher.update(b"\n")
    return hasher.hexdigest()


def compute_abi_digest(repo_root: Path) -> str:
    return hash_repo_patterns(repo_root, CONTRACT_PATTERNS)


def compute_consumer_input_digest(repo_root: Path) -> str:
    return hash_repo_patterns(repo_root, CONSUMER_INPUT_PATTERNS)


def _cmd_first_line(cmd: list[str], cwd: Path) -> str:
    proc = subprocess.run(cmd, cwd=cwd, capture_output=True, text=True, check=False)
    if proc.returncode != 0:
        return "unknown"
    lines = [line.strip() for line in proc.stdout.splitlines() if line.strip()]
    return lines[0] if lines else "unknown"


def detect_toolchain(repo_root: Path) -> dict[str, str]:
    return {
        "rustc": _cmd_first_line(["rustc", "--version"], repo_root),
        "cargo": _cmd_first_line(["cargo", "--version"], repo_root),
        "dotnet": _cmd_first_line(["dotnet", "--version"], repo_root),
    }


def detect_git_revision(repo_root: Path) -> str:
    rev = _cmd_first_line(["git", "rev-parse", "HEAD"], repo_root)
    return rev if rev != "unknown" else "unversioned-export"


def compute_native_stamp_digest(repo_root: Path, flavor: str, profile: str, rid: str) -> str:
    stamp_script = repo_root / "tools/ravia-native-stamp.py"
    manifest = repo_root / "native/Cargo.toml"
    cmd = [
        sys.executable,
        "-B",
        str(stamp_script),
        "--manifest",
        str(manifest),
        "--package",
        "ravia_native",
        "--lib-name",
        "ravia_native",
        "--target-os",
        "desktop",
        "--rid",
        rid,
        "--profile",
        profile,
        "--flavor",
        flavor,
        "--target-dir",
        str(repo_root / "native/target"),
        "--list-inputs",
        "--json",
    ]
    if flavor == "no-software":
        cmd.append("--no-default-features")
    elif flavor == "three":
        cmd.extend(["--features", "three"])
    proc = subprocess.run(cmd, cwd=repo_root, capture_output=True, text=True, check=True)
    payload = json.loads(proc.stdout)
    return str(payload["digest"])


# ---------------------------------------------------------------------------
# Mandatory Step 2.4 failure-control validators (controls 1..6)
# ---------------------------------------------------------------------------


def validate_consumer_link_mode(link_mode: str, publish_aot: bool) -> None:
    """Control 6: Refuse dynamic staging for static or NativeAOT consumers."""
    norm = link_mode.strip().lower()
    if publish_aot or norm in ("static", "aot", "nativeaot"):
        raise ProbePolicyError(
            "Refusing dynamic library staging for static/NativeAOT consumer "
            f"(link_mode={link_mode!r}, publish_aot={publish_aot}): "
            "static/AOT binaries must always be relinked."
        )
    if norm != "dynamic":
        raise ProbePolicyError(f"Unsupported link_mode {link_mode!r}; expected 'dynamic'.")


def validate_live_process_policy(allow_live_swap: bool) -> None:
    """Control 4: Refuse swapping a native library inside an already-running process."""
    if allow_live_swap:
        raise ProbePolicyError(
            "Refusing live-process native library swap: engine probe must launch a fresh child "
            "test process for every staged native library."
        )


def validate_run_staging_root(staging_dir: Path, run_root: Path, used_dirs: set[Path] | None = None) -> Path:
    """Control 5: Refuse cross-gate reuse and require a fresh staging directory inside run_root."""
    resolved_run = run_root.resolve()
    resolved_stage = staging_dir.resolve()
    if resolved_stage == resolved_run or not resolved_stage.is_relative_to(resolved_run):
        raise ProbePolicyError(
            f"Refusing cross-gate staging directory {resolved_stage} outside private run root {resolved_run}."
        )
    if used_dirs is not None and resolved_stage in used_dirs:
        raise ProbePolicyError(
            f"Refusing staging directory reuse {resolved_stage}: each native build must stage into a fresh directory."
        )
    return resolved_stage


def check_managed_reuse_eligibility(
    previous: Provenance,
    *,
    os_name: str,
    arch: str,
    configuration: str,
    flavor: str,
    toolchain: dict[str, str],
    abi_digest: str,
    consumer_input_digest: str,
    run_id: str,
    run_root: Path,
    link_mode: str = "dynamic",
    publish_aot: bool = False,
) -> tuple[bool, list[str]]:
    """Controls 2, 3, 5, 6: Determine whether an existing managed consumer binary may be reused."""
    validate_consumer_link_mode(link_mode, publish_aot)
    reasons: list[str] = []
    if previous.run_id != run_id or Path(previous.run_root).resolve() != run_root.resolve():
        reasons.append("cross-gate reuse is forbidden (run_id or run_root changed)")
    if previous.os_name != os_name or previous.arch != arch:
        reasons.append(f"platform mismatch ({previous.os_name}-{previous.arch} -> {os_name}-{arch})")
    if previous.configuration != configuration:
        reasons.append(f"configuration changed ({previous.configuration} -> {configuration})")
    if previous.flavor != flavor:
        reasons.append(f"flavor/features changed ({previous.flavor} -> {flavor})")
    if previous.toolchain != toolchain:
        reasons.append("toolchain changed")
    if previous.abi_digest != abi_digest:
        reasons.append("ABI/contract inputs changed; managed consumer rebuild required")
    if previous.consumer_input_digest != consumer_input_digest:
        reasons.append("managed consumer/binding inputs changed; managed consumer rebuild required")
    dll_path = Path(previous.consumer_dll_path)
    if not dll_path.is_file():
        reasons.append("previously built managed consumer assembly is missing")
    elif sha256_file(dll_path) != previous.consumer_dll_sha256:
        reasons.append("managed consumer assembly digest drifted on disk")
    return (len(reasons) == 0), reasons


def verify_staged_artifact(
    staged_lib: Path,
    expected_sha256: str,
    expected_flavor: str,
    probe_report: dict[str, str],
) -> None:
    """Controls 1 & 2: Verify child-reported loaded path, SHA-256 digest, and runtime flavor."""
    if not staged_lib.is_file():
        raise ProbePolicyError(f"Staged native library is missing: {staged_lib}")
    actual_file_sha = sha256_file(staged_lib)
    if actual_file_sha != expected_sha256.lower():
        raise ProbePolicyError(
            f"Stale or mismatched native library digest on disk: expected {expected_sha256}, got {actual_file_sha}"
        )
    if not probe_report:
        raise ProbePolicyError(
            "The engine probe test (EngineNativeLibraryProbeTests) did not run or emitted no [engine-probe] record; "
            "ensure --filter includes EngineNativeLibraryProbeTests."
        )
    loaded_path = probe_report.get("loaded_path", "")
    loaded_sha = probe_report.get("loaded_sha256", "").lower()
    detected_flavor = probe_report.get("flavor", "").lower()
    expected_path = str(staged_lib.resolve())
    if not loaded_path or str(Path(loaded_path).resolve()) != expected_path:
        raise ProbePolicyError(
            f"Loaded native library path mismatch: expected {expected_path}, child loaded {loaded_path!r}"
        )
    if loaded_sha != expected_sha256.lower():
        raise ProbePolicyError(
            f"Loaded native library SHA-256 mismatch: expected {expected_sha256}, child loaded {loaded_sha!r}"
        )
    if detected_flavor != expected_flavor.lower():
        raise ProbePolicyError(
            f"Native library flavor mismatch: expected {expected_flavor}, child loaded {detected_flavor!r}"
        )


def parse_probe_output(stdout_text: str) -> dict[str, str]:
    """Extract fields from the `[engine-probe]` JSON (or legacy key=value) line emitted by EngineNativeLibraryProbeTests."""
    for line in stdout_text.splitlines():
        match = PROBE_LINE_RE.search(line)
        if not match:
            continue
        payload = match.group(1).strip()
        if payload.startswith("{"):
            try:
                data = json.loads(payload)
            except json.JSONDecodeError:
                data = None
            if isinstance(data, dict) and "loaded_path" in data and "loaded_sha256" in data:
                return {str(k): str(v) for k, v in data.items()}
        parsed: dict[str, str] = {}
        for token in payload.split():
            if "=" in token:
                key, val = token.split("=", 1)
                parsed[key.strip()] = val.strip()
        if "loaded_path" in parsed and "loaded_sha256" in parsed:
            return parsed
    return {}


# ---------------------------------------------------------------------------
# Build, stage, and isolated child test runner
# ---------------------------------------------------------------------------


def build_managed_consumer(
    repo_root: Path,
    run_root: Path,
    configuration: str = "Debug",
    consumer_project: str = CONSUMER_PROJECT,
) -> Path:
    """Build `tests/Ravia.Engine.Tests` once into a run-local private output directory."""
    out_dir = run_root / "consumer-bin"
    if out_dir.exists():
        shutil.rmtree(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    csproj = repo_root / consumer_project
    cmd = [
        "dotnet",
        "build",
        str(csproj),
        "-c",
        configuration,
        "-nr:false",
        "-o",
        str(out_dir),
        "-p:RaviaExcludeDesktopNativeLib=true",
        "-p:RaviaSkipNativeLib=true",
    ]
    proc = subprocess.run(cmd, cwd=repo_root, capture_output=True, text=True, check=False)
    if proc.returncode != 0:
        raise RuntimeError(
            f"Managed consumer build failed (exit {proc.returncode}):\n{proc.stdout}\n{proc.stderr}"
        )
    # Remove any sidecar native library from consumer-bin so the test process MUST load our staged copy.
    for sidecar in ("libravia_native.dylib", "libravia_native.so", "ravia_native.dll"):
        candidate = out_dir / sidecar
        if candidate.exists():
            candidate.unlink()
    dll = out_dir / f"{csproj.stem}.dll"
    if not dll.is_file():
        raise RuntimeError(f"Expected managed consumer assembly was not produced: {dll}")
    return dll


def build_and_stage_native(
    repo_root: Path,
    run_root: Path,
    stage_name: str,
    *,
    flavor: str = "default",
    profile: str = "debug",
    used_stage_dirs: set[Path] | None = None,
) -> tuple[Path, str]:
    """Build `ravia_native` into run-local Cargo target dir and stage cdylib into a fresh dir."""
    flavor_features(flavor)
    stage_dir = validate_run_staging_root(run_root / stage_name, run_root, used_stage_dirs)
    stage_dir.mkdir(parents=True, exist_ok=True)
    if used_stage_dirs is not None:
        used_stage_dirs.add(stage_dir)

    os_name, _, rid = host_os_arch_rid()
    staged_lib = stage_dir / desktop_dylib_name(os_name)
    cargo_target = run_root / "cargo-target" / flavor
    cargo_target.mkdir(parents=True, exist_ok=True)

    env = dict(os.environ)
    env["RAVIA_CARGO_TARGET_DIR"] = str(cargo_target)
    if os_name == "osx":
        env.setdefault("MACOSX_DEPLOYMENT_TARGET", "13.0")
        wrapper = repo_root / "tools/ravia-macos-rustc.sh"
        if wrapper.is_file() and "RUSTC_WRAPPER" not in env:
            env["RUSTC_WRAPPER"] = str(wrapper)

    stamp_script = repo_root / "tools/ravia-native-stamp.py"
    stamp_file = cargo_target / ".ravia-stamps" / f"engine-probe-{flavor}-{profile}.stamp"
    stamp_base = [
        sys.executable,
        "-B",
        str(stamp_script),
        "--manifest",
        str(repo_root / "native/Cargo.toml"),
        "--package",
        "ravia_native",
        "--lib-name",
        "ravia_native",
        "--target-os",
        "desktop",
        "--rid",
        rid,
        "--profile",
        profile,
        "--flavor",
        flavor,
        "--target-dir",
        str(cargo_target),
        "--stamp-file",
        str(stamp_file),
    ]
    if flavor == "no-software":
        stamp_base.append("--no-default-features")
    elif flavor == "three":
        stamp_base.extend(["--features", "three"])

    if stamp_script.is_file():
        pre_stamp = subprocess.run(stamp_base, cwd=repo_root, env=env, capture_output=True, text=True, check=False)
        if pre_stamp.returncode != 0:
            raise RuntimeError(
                f"Native stamp pre-sync failed (flavor={flavor}, exit {pre_stamp.returncode}):\n"
                f"{pre_stamp.stdout}\n{pre_stamp.stderr}"
            )

    cmd = [
        "bash",
        str(repo_root / "tools/ravia-cargo-build.sh"),
        "--manifest",
        str(repo_root / "native/Cargo.toml"),
        "--package",
        "ravia_native",
        "--lib-name",
        "ravia_native",
        "--target-os",
        "desktop",
        "--profile",
        profile,
        "--crate-type",
        "cdylib",
        "--stage-cdylib",
        str(staged_lib),
    ]
    if flavor == "no-software":
        cmd.extend(["--extra-args", "--no-default-features"])
    elif flavor == "three":
        cmd.extend(["--extra-args", "--features three"])

    proc = subprocess.run(cmd, cwd=repo_root, env=env, capture_output=True, text=True, check=False)
    if proc.returncode != 0:
        raise RuntimeError(
            f"Native engine build/stage failed (flavor={flavor}, exit {proc.returncode}):\n"
            f"{proc.stdout}\n{proc.stderr}"
        )
    if not staged_lib.is_file():
        raise RuntimeError(f"Expected staged native library missing: {staged_lib}")
    if stamp_script.is_file():
        post_stamp = subprocess.run(
            [*stamp_base, "--post-build", "--extra-output", str(staged_lib)],
            cwd=repo_root,
            env=env,
            capture_output=True,
            text=True,
            check=False,
        )
        if post_stamp.returncode != 0:
            raise RuntimeError(
                f"Native stamp post-build failed (flavor={flavor}, exit {post_stamp.returncode}):\n"
                f"{post_stamp.stdout}\n{post_stamp.stderr}"
            )
    return staged_lib, sha256_file(staged_lib)


def run_consumer_process(
    consumer_dll: Path,
    staged_lib: Path,
    *,
    expected_path: Path | None = None,
    expected_sha256: str,
    expected_flavor: str,
    results_dir: Path,
    filter_expr: str | None = None,
    expect_root_width: float | None = None,
    allow_live_swap: bool = False,
) -> tuple[int, str, str, dict[str, str]]:
    """Launch a fresh `dotnet test <consumer_dll>` process bound to `staged_lib`."""
    validate_live_process_policy(allow_live_swap)
    results_dir.mkdir(parents=True, exist_ok=True)
    env = dict(os.environ)
    env["RAVIA_ENGINE_PROBE_LIB_PATH"] = str(staged_lib.resolve())
    env["RAVIA_ENGINE_PROBE_EXPECTED_PATH"] = str((expected_path or staged_lib).resolve())
    env["RAVIA_ENGINE_PROBE_EXPECTED_SHA256"] = expected_sha256.lower()
    env["RAVIA_ENGINE_PROBE_EXPECTED_FLAVOR"] = expected_flavor.lower()
    if expect_root_width is not None:
        env["RAVIA_ENGINE_PROBE_EXPECT_ROOT_WIDTH"] = f"{expect_root_width:.4f}"
    else:
        env.pop("RAVIA_ENGINE_PROBE_EXPECT_ROOT_WIDTH", None)

    cmd = [
        "dotnet",
        "test",
        str(consumer_dll),
        "--logger",
        "console;verbosity=normal",
        "--results-directory",
        str(results_dir),
    ]
    if filter_expr:
        effective_filter = (
            filter_expr
            if "EngineNativeLibraryProbeTests" in filter_expr
            else f"{filter_expr}|FullyQualifiedName~EngineNativeLibraryProbeTests"
        )
        cmd.extend(["--filter", effective_filter])

    proc = subprocess.run(cmd, env=env, capture_output=True, text=True, check=False)
    combined = proc.stdout + "\n" + proc.stderr
    report = parse_probe_output(combined)
    return proc.returncode, proc.stdout, proc.stderr, report


class EngineProbeSession:
    """Stateful run-local engine probe controller enforcing all Step 2.4 invariants."""

    def __init__(
        self,
        repo_root: Path,
        run_root: Path,
        *,
        configuration: str = "Debug",
        flavor: str = "default",
        link_mode: str = "dynamic",
        publish_aot: bool = False,
    ) -> None:
        validate_consumer_link_mode(link_mode, publish_aot)
        flavor_features(flavor)
        self.repo_root = repo_root.resolve()
        self.run_root = run_root.resolve()
        self.run_root.mkdir(parents=True, exist_ok=True)
        self.run_id = uuid.uuid4().hex[:12]
        self.configuration = configuration
        self.profile = "release" if configuration.lower() == "release" else "debug"
        self.flavor = flavor.lower()
        self.link_mode = link_mode.lower()
        self.publish_aot = publish_aot
        self.os_name, self.arch, self.rid = host_os_arch_rid()
        self.toolchain = detect_toolchain(self.repo_root)
        self.used_stage_dirs: set[Path] = set()
        self.stage_counter = 0
        self.last_provenance: Provenance | None = None
        self.managed_build_count = 0

    def execute(
        self,
        *,
        allow_reuse: bool = True,
        force_flavor: str | None = None,
        override_staged_lib: Path | None = None,
        override_expected_sha256: str | None = None,
        override_expected_path: Path | None = None,
        override_stage_dir: Path | None = None,
        expect_root_width: float | None = None,
        filter_expr: str | None = None,
        allow_live_swap: bool = False,
    ) -> tuple[Provenance, dict[str, str], bool]:
        """Run one probe cycle. Returns `(provenance, probe_report, reused_managed_consumer)`."""
        validate_consumer_link_mode(self.link_mode, self.publish_aot)
        validate_live_process_policy(allow_live_swap)
        active_flavor = (force_flavor or self.flavor).lower()
        flavor_features(active_flavor)

        abi_digest = compute_abi_digest(self.repo_root)
        consumer_digest = compute_consumer_input_digest(self.repo_root)
        native_rev = detect_git_revision(self.repo_root)
        native_stamp = compute_native_stamp_digest(self.repo_root, active_flavor, self.profile, self.rid)

        reused_managed = False
        if allow_reuse and self.last_provenance is not None:
            eligible, reasons = check_managed_reuse_eligibility(
                self.last_provenance,
                os_name=self.os_name,
                arch=self.arch,
                configuration=self.configuration,
                flavor=active_flavor,
                toolchain=self.toolchain,
                abi_digest=abi_digest,
                consumer_input_digest=consumer_digest,
                run_id=self.run_id,
                run_root=self.run_root,
                link_mode=self.link_mode,
                publish_aot=self.publish_aot,
            )
            if eligible:
                consumer_dll = Path(self.last_provenance.consumer_dll_path)
                reused_managed = True
            else:
                consumer_dll = build_managed_consumer(self.repo_root, self.run_root, self.configuration)
                self.managed_build_count += 1
                self._last_rebuild_reasons = reasons
        else:
            consumer_dll = build_managed_consumer(self.repo_root, self.run_root, self.configuration)
            self.managed_build_count += 1
            self._last_rebuild_reasons = ["initial build"]

        self.stage_counter += 1
        if override_staged_lib is not None:
            stage_parent = override_stage_dir or override_staged_lib.parent
            validate_run_staging_root(stage_parent, self.run_root, self.used_stage_dirs)
            staged_lib = override_staged_lib.resolve()
            staged_sha = sha256_file(staged_lib) if staged_lib.is_file() else ""
            self.used_stage_dirs.add(stage_parent.resolve())
        else:
            stage_name = f"stage-{self.stage_counter:02d}-{active_flavor}"
            staged_lib, staged_sha = build_and_stage_native(
                self.repo_root,
                self.run_root,
                stage_name,
                flavor=active_flavor,
                profile=self.profile,
                used_stage_dirs=self.used_stage_dirs,
            )

        expected_sha = (override_expected_sha256 or staged_sha).lower()
        expected_path = override_expected_path or staged_lib
        results_dir = self.run_root / f"results-{self.stage_counter:02d}"
        rc, stdout_text, stderr_text, report = run_consumer_process(
            consumer_dll,
            staged_lib,
            expected_path=expected_path,
            expected_sha256=expected_sha,
            expected_flavor=self.flavor,
            results_dir=results_dir,
            filter_expr=filter_expr,
            expect_root_width=expect_root_width,
            allow_live_swap=allow_live_swap,
        )
        if rc != 0:
            raise ProbePolicyError(
                f"Engine consumer test process failed (exit {rc}) for staged library {staged_lib}:\n"
                f"{stdout_text}\n{stderr_text}"
            )
        verify_staged_artifact(staged_lib, expected_sha, self.flavor, report)

        # Re-check provenance digests after build/execution so mid-run edits never record stale digests (L7).
        post_abi = compute_abi_digest(self.repo_root)
        post_consumer = compute_consumer_input_digest(self.repo_root)
        post_native = compute_native_stamp_digest(self.repo_root, active_flavor, self.profile, self.rid)
        if (post_abi, post_consumer, post_native) != (abi_digest, consumer_digest, native_stamp):
            raise ProbePolicyError(
                "Source or contract inputs changed during engine probe execution; re-run from a settled tree."
            )

        prov = Provenance(
            run_id=self.run_id,
            os_name=self.os_name,
            arch=self.arch,
            rid=self.rid,
            configuration=self.configuration,
            flavor=active_flavor,
            features=flavor_features(active_flavor),
            link_mode=self.link_mode,
            publish_aot=self.publish_aot,
            toolchain=self.toolchain,
            abi_digest=abi_digest,
            consumer_input_digest=consumer_digest,
            native_source_revision=native_rev,
            native_stamp_digest=native_stamp,
            run_root=str(self.run_root),
            consumer_dll_path=str(consumer_dll.resolve()),
            consumer_dll_sha256=sha256_file(consumer_dll),
            staged_lib_path=str(staged_lib.resolve()),
            staged_lib_sha256=staged_sha,
        )
        self.last_provenance = prov
        (self.run_root / f"provenance-{self.stage_counter:02d}.json").write_text(
            json.dumps(prov.to_dict(), indent=2) + "\n", encoding="utf-8"
        )
        return prov, report, reused_managed


def parse_args(argv: list[str]) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Narrow desktop dynamic engine consumer probe (DX2 Step 2.4).")
    parser.add_argument("--repo-root", default=str(ROOT), help="Repository root path")
    parser.add_argument("--configuration", default="Debug", choices=("Debug", "Release"))
    parser.add_argument("--flavor", default="default", choices=sorted(VALID_FLAVORS))
    parser.add_argument("--link-mode", default="dynamic", help="Consumer link mode ('dynamic' only; 'static' refused)")
    parser.add_argument("--publish-aot", action="store_true", help="Mark consumer as NativeAOT (must be refused)")
    parser.add_argument("--filter", default="", help="Optional dotnet test --filter expression")
    parser.add_argument("--provenance-out", default="", help="Optional path to write JSON provenance summary")
    parser.add_argument("--keep-run-dir", action="store_true", help="Keep private run directory instead of deleting on exit")
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    args = parse_args(sys.argv[1:] if argv is None else argv)
    repo_root = Path(args.repo_root).resolve()
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    import cleanup as _cleanup

    run_id = os.environ.get("RAVIA_RUN_ID", "")
    if not run_id or not _cleanup.Workspace(repo_root).inside(run_id):
        sys.stderr.write(
            "error: Nothing was run. Start engine_probe.py via "
            "`python3 -B tools/validation/cleanup.py gate -- ...`, which holds the worktree lock.\n"
        )
        return 1
    run_root = Path(tempfile.mkdtemp(prefix="ravia-engine-probe-"))
    try:
        session = EngineProbeSession(
            repo_root,
            run_root,
            configuration=args.configuration,
            flavor=args.flavor,
            link_mode=args.link_mode,
            publish_aot=args.publish_aot,
        )
        prov, report, reused = session.execute(filter_expr=args.filter or None)
        summary = {
            "ok": True,
            "reused_managed_consumer": reused,
            "provenance": prov.to_dict(),
            "probe_report": report,
        }
        if args.provenance_out:
            out_path = Path(args.provenance_out)
            out_path.parent.mkdir(parents=True, exist_ok=True)
            out_path.write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
        print(json.dumps(summary, indent=2))
        return 0
    except ProbePolicyError as exc:
        sys.stderr.write(f"error: {exc}\n")
        return 2
    finally:
        if not args.keep_run_dir:
            shutil.rmtree(run_root, ignore_errors=True)


if __name__ == "__main__":
    raise SystemExit(main())
