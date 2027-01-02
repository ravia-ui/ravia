#!/usr/bin/env python3
"""Deterministic Stamp v2 content hashing and Cargo build-unit invalidation for Ravia native inputs.

Tracks the Cargo workspace manifest, lockfile, workspace members, active local path dependencies,
vendored patches, build wrappers, effective Cargo/linker config, toolchain versions, ABI version,
`RAVIA_BASISU_FULL_INIT`, build scripts, shaders, assets, and dirty/untracked source files inside
owned roots, excluding all `target/` trees.

Excludes managed `.cs` files, test filters (`FILTER`), `RaviaEnableSoftwareRenderer`, and
`realpath(native/target)` / `<run_id>` so validated outputs restored into a new disposable
scratch root verify cleanly (`changed == False`, 0 Cargo invocations).
"""

import sys

sys.dont_write_bytecode = True

import argparse
from contextlib import contextmanager
from dataclasses import dataclass
try:
    import fcntl
except ImportError:  # pragma: no cover - Windows fallback
    fcntl = None
import fnmatch
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import shutil
import subprocess
import tomllib

STAMP_VERSION = 2
IGNORED_DIRS = frozenset({"target", ".git", ".ravia-stamps", "__pycache__", "node_modules"})
IGNORED_FILES = frozenset({".DS_Store"})
CRATE_SUBDIRS = ("src", "shaders", "assets", "third_party")
WRAPPER_REL_PATHS = ("tools/ravia-cargo-build.sh", "tools/ravia-macos-rustc.sh")
UNIT_HASH_RE = re.compile(r"^[0-9a-zA-Z]+(?:\.|$)")
STAMP_ENV_EXACT = frozenset({
    "RUSTC", "CARGO_BUILD_RUSTC", "CARGO_BUILD_TARGET", "RUSTFLAGS", "CARGO_ENCODED_RUSTFLAGS",
    "RUSTC_WRAPPER", "CARGO_BUILD_RUSTC_WRAPPER", "MACOSX_DEPLOYMENT_TARGET", "IPHONEOS_DEPLOYMENT_TARGET",
    "SDKROOT", "DEVELOPER_DIR", "CC", "CXX", "CXXSTDLIB", "AR", "RANLIB", "CFLAGS", "CXXFLAGS",
    "HOST_CC", "HOST_CXX", "HOST_AR", "HOST_RANLIB", "HOST_CFLAGS", "HOST_CXXFLAGS",
    "TARGET_CC", "TARGET_CXX", "TARGET_AR", "TARGET_RANLIB", "TARGET_CFLAGS", "TARGET_CXXFLAGS",
    "CARGO_BUILD_RUSTFLAGS", "LLVM_PROFILE_FILE", "RUSTUP_TOOLCHAIN",
})
STAMP_ENV_EXCLUDED = frozenset({
    "CARGO_TARGET_DIR", "RAVIA_CARGO_TARGET_DIR", "CARGO_BUILD_TARGET_DIR", "CARGO_BUILD_BUILD_DIR",
    "FILTER", "RAVIAENABLESOFTWARERENDERER", "RAVIA_RUN_ID", "RAVIA_RUN_TMP", "RAVIA_RUN_SHARED",
    "RAVIA_DEV_CACHE", "RAVIA_DEV_CACHE_MAX_BYTES", "RAVIA_DEV_CACHE_GRANT", "RAVIA_DEV_CACHE_BYPASS",
})
STAMP_IDENTITY_FIELDS = (
    "version", "digest", "sources_digest", "root_digest", "target_os", "rid", "profile",
    "flavor", "package", "lib_name", "crates", "crate_digests", "env_flags", "abi_version",
    "toolchain", "cargo_config",
)
_TOOLCHAIN_CACHE: dict[tuple[str, ...], str] = {}


@dataclass(frozen=True)
class LocalDep:
    alias: str
    target_dir: Path
    optional: bool
    default_features: bool
    features: tuple[str, ...]
    section: str


@dataclass(frozen=True)
class CrateInfo:
    name: str
    root: Path
    manifest: Path
    build_script: str | None
    lib_path: str | None
    features: dict[str, tuple[str, ...]]
    local_deps: dict[str, LocalDep]
    all_local_deps: tuple[LocalDep, ...]
    dev_local_deps: tuple[LocalDep, ...] = ()


def sanitize_token(value: str) -> str:
    return re.sub(r"[^A-Za-z0-9._-]+", "_", value.strip().lower()).strip("._-") or "default"


def host_rid() -> str:
    sys_name = platform.system().lower()
    os_part = "osx" if sys_name == "darwin" else ("win" if sys_name.startswith("win") else sys_name)
    mach = platform.machine().lower()
    arch = "x64" if mach in ("x86_64", "amd64") else ("arm64" if mach in ("aarch64", "arm64") else mach)
    return f"{os_part}-{arch}"


def default_stamp_filename(target_os: str, rid: str, profile: str, flavor: str) -> str:
    key = "-".join(sanitize_token(p) for p in (target_os, rid or "host", profile, flavor or "default"))
    return f"{key}.stamp"


def default_stamp_path(target_dir: Path, target_os: str, rid: str, profile: str, flavor: str) -> Path:
    return Path(os.path.realpath(target_dir)) / ".ravia-stamps" / default_stamp_filename(target_os, rid, profile, flavor)


def resolve_flavor_features(
    flavor: str, explicit_features: list[str] | None = None, no_default_features: bool = False
) -> tuple[bool, tuple[str, ...]]:
    norm = (flavor or "default").strip().lower()
    use_default = not no_default_features and norm != "no-software"
    feats: list[str] = ["three"] if norm == "three" else ([] if norm in ("", "default", "no-software") else [norm])
    for item in explicit_features or ():
        feats.extend(part for part in re.split(r"[,\s]+", item.strip()) if part)
    return use_default, tuple(sorted(set(feats)))


def _infer_target_facts(target_os: str, rid: str, triples: list[str]) -> dict[str, str]:
    os_n, rid_n, triple = (target_os or "desktop").strip().lower(), (rid or "").strip().lower(), (triples[0].strip().lower() if len(triples) == 1 else "")
    for cond, os_v, ven, fam in (
        (os_n == "ios" or "apple-ios" in triple or rid_n.startswith("ios"), "ios", "apple", "unix"),
        (os_n == "android" or "android" in triple or rid_n.startswith("android"), "android", "unknown", "unix"),
        (rid_n.startswith("osx") or "apple-darwin" in triple, "macos", "apple", "unix"),
        (rid_n.startswith("win") or "windows" in triple, "windows", "pc", "windows"),
        (rid_n.startswith("linux") or "linux" in triple, "linux", "unknown", "unix"),
        (sys.platform == "darwin", "macos", "apple", "unix"),
        (sys.platform.startswith("win"), "windows", "pc", "windows"),
        (sys.platform.startswith("linux"), "linux", "unknown", "unix"),
    ):
        if cond:
            return {"os": os_v, "vendor": ven, "family": fam, "triple": triple}
    return {"os": "", "vendor": "", "family": "", "triple": triple}


def default_relative_outputs(
    target_os: str, rid: str, profile: str, lib_name: str, triples: list[str] | None = None
) -> list[str]:
    """Return canonical target-dir-relative output paths (never absolute or run-id-bound)."""
    lib_under = lib_name.replace("-", "_")
    triple_list = [t for t in (triples or ()) if t]
    facts = _infer_target_facts(target_os, rid, triple_list)
    prefixes = [f"{t}/{profile}" for t in triple_list] if triple_list else [profile]
    if target_os == "ios":
        names: tuple[str, ...] = (f"lib{lib_under}.a",)
    elif target_os == "android":
        names = (f"lib{lib_under}.so",)
    elif facts["os"] == "windows":
        names = (f"{lib_under}.dll", f"{lib_under}.lib")
    else:
        ext = "dylib" if facts["os"] == "macos" else "so"
        names = (f"lib{lib_under}.{ext}", f"lib{lib_under}.a")
    return sorted(f"{p}/{n}" for p in prefixes for n in names)


def _normalize_relative_outputs(
    real_target: Path, base_outputs: list[str], extra_outputs: list[Path] | None = None
) -> list[str]:
    rels = set(base_outputs)
    for extra in extra_outputs or ():
        try:
            resolved = Path(os.path.realpath(extra))
            if resolved.is_relative_to(real_target):
                rel = resolved.relative_to(real_target).as_posix()
                if rel and not rel.startswith("/") and ".." not in Path(rel).parts:
                    rels.add(rel)
        except OSError:
            continue
    return sorted(rels)


def _sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as fh:
        for chunk in iter(lambda: fh.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def _is_tracked_env_key(key: str) -> bool:
    if key in STAMP_ENV_EXCLUDED or key.upper() in STAMP_ENV_EXCLUDED:
        return False
    if key in STAMP_ENV_EXACT or key.startswith("CARGO_PROFILE_"):
        return True
    if key.startswith("CARGO_TARGET_") and (key.endswith("_LINKER") or key.endswith("_RUSTFLAGS")):
        return True
    return key.startswith(("CC_", "CXX_", "CXXSTDLIB_", "AR_", "RANLIB_", "CFLAGS_", "CXXFLAGS_"))


def collect_env_flags(env: dict[str, str]) -> dict[str, bool]:
    """Capture boolean build-affecting env flags matching Cargo build.rs semantics."""
    return {"ravia_basisu_full_init": ("RAVIA_BASISU_FULL_INIT" in env)}


def collect_cargo_config(native_root: Path, env: dict[str, str]) -> dict:
    """Capture effective Cargo/linker config files and env vars without leaking target_dir/run_id."""
    repo_root, config_files, seen_real = native_root.parent, {}, set()
    search_roots = [(native_root / ".cargo", "native/.cargo"), (repo_root / ".cargo", ".cargo")]
    for idx, ancestor in enumerate(repo_root.parents):
        search_roots.append((ancestor / ".cargo", f"ancestor-{idx}/.cargo"))
    cargo_home = Path(env["CARGO_HOME"]) if env.get("CARGO_HOME") else (Path.home() / ".cargo")
    if cargo_home.is_dir():
        search_roots.append((cargo_home, "cargo_home"))
    for folder, label in search_roots:
        for fname in ("config", "config.toml"):
            cand = folder / fname
            if cand.is_file() and (real_c := cand.resolve()) not in seen_real:
                seen_real.add(real_c)
                try:
                    config_files[f"{label}/{fname}"] = _sha256_file(real_c)
                except OSError:
                    pass
    env_vars, wrapper_hashes = {}, {}
    for key in sorted(env):
        val = env[key]
        if not val or not _is_tracked_env_key(key):
            continue
        if key in ("RUSTC_WRAPPER", "CARGO_BUILD_RUSTC_WRAPPER") and Path(val).is_file():
            real_w = Path(val).resolve()
            env_vars[key] = real_w.relative_to(repo_root).as_posix() if real_w.is_relative_to(repo_root) else str(real_w)
            try:
                wrapper_hashes[key] = _sha256_file(real_w)
            except OSError:
                pass
            continue
        env_vars[key] = val
    return {"config_files": config_files, "env": env_vars, "wrapper_hashes": wrapper_hashes}


def _probe_tool(cmd: list[str], env: dict[str, str], cache_key: tuple[str, ...], max_lines: int = 0) -> str:
    if (cached := _TOOLCHAIN_CACHE.get(cache_key)) is not None:
        return cached
    try:
        proc = subprocess.run(cmd, env=env, capture_output=True, text=True, check=False, timeout=15)
        raw = proc.stdout if proc.returncode == 0 and proc.stdout.strip() else (proc.stderr or "")
        lines = [ln.strip() for ln in raw.splitlines() if ln.strip()]
        if max_lines > 0:
            lines = lines[:max_lines]
        result = "\n".join(lines) if lines else f"rc={proc.returncode}:{cmd[0]}"
    except (OSError, subprocess.SubprocessError):
        result = f"unresolved:{cmd[0]}"
    _TOOLCHAIN_CACHE[cache_key] = result
    return result


def detect_toolchain(
    env: dict[str, str], *, include_cxx: bool = False, triples: list[str] | None = None
) -> dict[str, str]:
    """Detect rustc, cargo, and (when ravia_three is active) C++ compiler versions."""
    path_var, rustup_tc = env.get("PATH", ""), env.get("RUSTUP_TOOLCHAIN", "")
    rustc_bin = shutil.which("rustc", path=path_var) or "rustc"
    cargo_bin = shutil.which("cargo", path=path_var) or "cargo"
    info = {
        "rustc": _probe_tool([rustc_bin, "-vV"], env, ("rustc", rustc_bin, rustup_tc)),
        "cargo": _probe_tool([cargo_bin, "--version"], env, ("cargo", cargo_bin, rustup_tc), max_lines=1),
    }
    if include_cxx:
        cxx_val = ""
        if triples and len(triples) == 1:
            t = triples[0]
            cxx_val = env.get(f"CXX_{t.replace('-', '_')}") or env.get(f"CXX_{t}") or ""
        cxx_val = cxx_val or env.get("CXX") or "c++"
        cxx_bin = shutil.which(cxx_val, path=path_var) or cxx_val
        info["cxx"] = _probe_tool(
            [cxx_bin, "--version"], env, ("cxx", cxx_bin, env.get("DEVELOPER_DIR", "")), max_lines=2
        )
    return info


def detect_abi_version(native_root: Path) -> str:
    """Extract RaviaNativeAbiVersion from props and native ABI constants."""
    repo_root, parts = native_root.parent, []
    for rel in ("Directory.Build.props", "src/Ravia.App/buildTransitive/Ravia.App.Native.props"):
        p = repo_root / rel
        if p.is_file():
            try:
                m = re.search(r"<RaviaNativeAbiVersion[^>]*>([^<]+)</RaviaNativeAbiVersion>", p.read_text(encoding="utf-8"))
                if m and m.group(1).strip():
                    parts.append(f"props={m.group(1).strip()}")
                    break
            except OSError:
                pass
    for rel, pat, label in (
        ("ravia_frame/src/abi_m14.rs", r"\bRENDERER_CAP_ABI_VERSION\s*:\s*\w+\s*=\s*([0-9_]+)", "frame_cap"),
        ("ravia_three/src/abi.rs", r"\bABI_VERSION\s*:\s*\w+\s*=\s*([0-9_]+)", "three"),
    ):
        p = native_root / rel
        if p.is_file():
            try:
                if m := re.search(pat, p.read_text(encoding="utf-8")):
                    parts.append(f"{label}={m.group(1).replace('_', '')}")
            except OSError:
                pass
    return ";".join(parts) if parts else "default"


def _split_cfg_args(expr: str) -> list[str]:
    parts, depth, in_quote, start = [], 0, False, 0
    for idx, ch in enumerate(expr):
        if ch == '"' and (idx == 0 or expr[idx - 1] != "\\"):
            in_quote = not in_quote
        elif not in_quote:
            if ch == "(":
                depth += 1
            elif ch == ")":
                depth -= 1
            elif ch == "," and depth == 0:
                parts.append(expr[start:idx].strip())
                start = idx + 1
    if tail := expr[start:].strip():
        parts.append(tail)
    return parts


def _eval_cfg_predicate(expr: str, facts: dict[str, str]) -> bool | None:
    text = expr.strip()
    if text.startswith("cfg(") and text.endswith(")"):
        text = text[4:-1].strip()
    if text.startswith("not(") and text.endswith(")"):
        inner = _eval_cfg_predicate(text[4:-1], facts)
        return None if inner is None else (not inner)
    if text.startswith("all(") and text.endswith(")"):
        res = [_eval_cfg_predicate(it, facts) for it in _split_cfg_args(text[4:-1])]
        return False if False in res else (True if all(r is True for r in res) else None)
    if text.startswith("any(") and text.endswith(")"):
        res = [_eval_cfg_predicate(it, facts) for it in _split_cfg_args(text[4:-1])]
        return True if True in res else (False if all(r is False for r in res) else None)
    if text in ("unix", "windows"):
        return None if not facts["family"] else (facts["family"] == text)
    if match := re.fullmatch(r'(target_os|target_vendor|target_family)\s*=\s*"([^"]+)"', text):
        actual = facts.get(match.group(1).removeprefix("target_"), "")
        return None if not actual else (actual == match.group(2))
    return None


def target_cfg_matches(cfg_key: str, target_os: str, rid: str, triples: list[str]) -> bool:
    facts, key = _infer_target_facts(target_os, rid, triples), cfg_key.strip()
    if key.startswith("cfg("):
        evaluated = _eval_cfg_predicate(key, facts)
        return True if evaluated is None else evaluated
    if triples:
        return key in triples
    if facts["triple"]:
        return key == facts["triple"]
    for needle, target in (("android", "android"), ("apple-ios", "ios"), ("apple-darwin", "macos"),
                           ("windows", "windows"), ("linux", "linux")):
        if needle in key:
            return facts["os"] == target
    return True


def _load_toml(path: Path) -> dict:
    with path.open("rb") as fh:
        return tomllib.load(fh)


def _is_excluded(rel_posix: str, exclude_patterns: list[str]) -> bool:
    return any(
        (norm := p.strip().strip("/"))
        and (rel_posix == norm or rel_posix.startswith(norm + "/") or fnmatch.fnmatch(rel_posix, norm))
        for p in exclude_patterns
    )


def _discover_workspace_and_patches(manifest_path: Path) -> tuple[Path, list[Path], list[Path], dict[str, dict]]:
    manifest_path = manifest_path.resolve()
    native_root, data = manifest_path.parent, _load_toml(manifest_path)
    workspace, members, patches, workspace_deps = data.get("workspace"), [], [], {}
    if isinstance(workspace, dict):
        exclude, seen = [str(p) for p in workspace.get("exclude", ())], set()
        for raw in workspace.get("members", ()):
            pat = str(raw).strip().strip("/")
            if not pat:
                continue
            for cand in (sorted(native_root.glob(pat)) if any(c in pat for c in "*?[") else [native_root / pat]):
                if not cand.is_dir():
                    continue
                res = cand.resolve()
                rel = res.relative_to(native_root).as_posix() if res.is_relative_to(native_root) else res.as_posix()
                if (res.is_relative_to(native_root) and "target" in res.relative_to(native_root).parts) or _is_excluded(rel, exclude):
                    continue
                if (res / "Cargo.toml").is_file() and res not in seen:
                    seen.add(res)
                    members.append(res)
        for dep_name, spec in (workspace.get("dependencies") or {}).items():
            if isinstance(spec, dict) and "path" in spec and ((ddir := (native_root / str(spec["path"])).resolve()) / "Cargo.toml").is_file():
                workspace_deps[str(dep_name)] = {
                    "target_dir": ddir, "default_features": bool(spec.get("default-features", True)),
                    "features": tuple(str(f) for f in spec.get("features", ())),
                }
    elif "package" in data:
        members.append(native_root)
    seen_p: set[Path] = set()
    for reg in data.get("patch", {}).values():
        if isinstance(reg, dict):
            for spec in reg.values():
                if isinstance(spec, dict) and "path" in spec:
                    pdir = (native_root / str(spec["path"])).resolve()
                    if pdir.is_dir() and (pdir / "Cargo.toml").is_file() and pdir not in seen_p:
                        seen_p.add(pdir)
                        patches.append(pdir)
    return native_root, sorted(members), sorted(patches), workspace_deps


def _parse_crate(
    crate_dir: Path, target_os: str, rid: str, triples: list[str],
    workspace_deps: dict[str, dict] | None = None,
) -> CrateInfo:
    manifest = crate_dir / "Cargo.toml"
    data = _load_toml(manifest)
    pkg, lib_table = data.get("package", {}), data.get("lib", {})
    name = str(pkg.get("name", crate_dir.name))
    build_script = pkg.get("build") if isinstance(pkg.get("build"), str) else None
    lib_path = lib_table.get("path") if isinstance(lib_table, dict) and isinstance(lib_table.get("path"), str) else None
    features = {str(k): tuple(str(x) for x in v) for k, v in data.get("features", {}).items() if isinstance(v, list)}
    local_deps, all_local_deps, dev_local_deps, ws_deps = {}, [], [], workspace_deps or {}

    def add_section(table: dict, section: str, active: bool) -> None:
        if not isinstance(deps := table.get(section), dict):
            return
        for alias, spec in deps.items():
            if not isinstance(spec, dict):
                continue
            dep_dir, def_f, dep_f = None, bool(spec.get("default-features", True)), tuple(str(f) for f in spec.get("features", ()))
            if "path" in spec:
                dep_dir = (crate_dir / str(spec["path"])).resolve()
            elif spec.get("workspace") is True and (ws := ws_deps.get(str(spec.get("package") or alias))) is not None:
                dep_dir = ws["target_dir"]
                def_f = bool(spec["default-features"]) if "default-features" in spec else ws["default_features"]
                dep_f = tuple(sorted(set(ws["features"]) | set(dep_f)))
            if dep_dir is None or not (dep_dir / "Cargo.toml").is_file():
                continue
            dep = LocalDep(str(alias), dep_dir, bool(spec.get("optional", False)), def_f, dep_f, section)
            if section == "dev-dependencies":
                if active:
                    dev_local_deps.append(dep)
                continue
            all_local_deps.append(dep)
            if active:
                prev = local_deps.get(dep.alias)
                local_deps[dep.alias] = dep if prev is None else LocalDep(
                    dep.alias, dep.target_dir, prev.optional and dep.optional,
                    prev.default_features or dep.default_features,
                    tuple(sorted(set(prev.features) | set(dep.features))), prev.section,
                )

    for section in ("dependencies", "build-dependencies", "dev-dependencies"):
        add_section(data, section, active=True)
    for cfg_key, cfg_table in data.get("target", {}).items():
        if isinstance(cfg_table, dict):
            matched = target_cfg_matches(str(cfg_key), target_os, rid, triples)
            for section in ("dependencies", "build-dependencies", "dev-dependencies"):
                add_section(cfg_table, section, active=matched)
    return CrateInfo(name, crate_dir, manifest, build_script, lib_path, features, local_deps,
                     tuple(all_local_deps), tuple(dev_local_deps))


def resolve_tracked_crates(
    manifest_path: Path, package: str, target_os: str, rid: str, flavor: str,
    triples: list[str] | None = None, explicit_features: list[str] | None = None,
    no_default_features: bool = False, *, include_unwired_members: bool | None = None,
    include_dev_deps: bool = False,
) -> tuple[Path, list[CrateInfo], list[CrateInfo]]:
    """Return `(native_root, tracked_crates, active_crates)` for the build identity."""
    triple_list = list(triples or ())
    native_root, workspace_members, patch_crates, workspace_deps = _discover_workspace_and_patches(manifest_path)
    crate_cache: dict[Path, CrateInfo] = {}

    def get_crate(crate_dir: Path) -> CrateInfo:
        res = crate_dir.resolve()
        if res not in crate_cache:
            crate_cache[res] = _parse_crate(res, target_os, rid, triple_list, workspace_deps)
        return crate_cache[res]

    queue, visited = [*workspace_members, *patch_crates], set()
    while queue:
        cur = queue.pop()
        if cur in visited:
            continue
        visited.add(cur)
        cinfo = get_crate(cur)
        queue.extend(d.target_dir for d in (*cinfo.all_local_deps, *cinfo.dev_local_deps) if d.target_dir not in visited)

    root_crate = next((c for c in crate_cache.values() if c.name == package), None)
    if root_crate is None and workspace_members:
        root_crate = get_crate(workspace_members[0])

    use_default, extra_features = resolve_flavor_features(flavor, explicit_features, no_default_features)
    active_crates: set[Path] = set()
    crate_features: dict[Path, set[str]] = {}
    enabled_opt_deps: dict[Path, set[str]] = {}

    def activate_crate(crate_dir: Path, enable_default: bool, extra: tuple[str, ...] = ()) -> bool:
        changed = crate_dir not in active_crates
        active_crates.add(crate_dir)
        feats = crate_features.setdefault(crate_dir, set())
        info = get_crate(crate_dir)
        if enable_default and "default" in info.features and "default" not in feats:
            feats.add("default")
            changed = True
        for feat in extra:
            if feat not in feats:
                feats.add(feat)
                changed = True
        return changed

    if root_crate is not None:
        activate_crate(root_crate.root, use_default, extra_features)
        if include_dev_deps:
            for dep in root_crate.dev_local_deps:
                activate_crate(dep.target_dir, dep.default_features, dep.features)

    changed = True
    while changed:
        changed = False
        for crate_dir in list(active_crates):
            info = get_crate(crate_dir)
            opt_enabled = enabled_opt_deps.setdefault(crate_dir, set())
            feats = crate_features.setdefault(crate_dir, set())
            explicit_dep_refs = {it[4:] for vs in info.features.values() for it in vs if it.startswith("dep:")}
            for dep in info.local_deps.values():
                if (not dep.optional or dep.alias in opt_enabled) and activate_crate(
                    dep.target_dir, dep.default_features, dep.features
                ):
                    changed = True
            for feat in list(feats):
                if (feat in info.local_deps and info.local_deps[feat].optional
                        and feat not in explicit_dep_refs and feat not in opt_enabled):
                    opt_enabled.add(feat)
                    changed = True
                for entry in info.features.get(feat, ()):
                    if entry.startswith("dep:"):
                        dep_key = entry[4:]
                        if dep_key in info.local_deps and dep_key not in opt_enabled:
                            opt_enabled.add(dep_key)
                            changed = True
                    elif "/" in entry:
                        lhs, sub_feat = entry.split("/", 1)
                        weak = lhs.endswith("?")
                        dep_key = lhs[:-1] if weak else lhs
                        dep = info.local_deps.get(dep_key)
                        if dep is None:
                            continue
                        if not weak and dep.optional and dep_key not in opt_enabled:
                            opt_enabled.add(dep_key)
                            changed = True
                        if (not weak or not dep.optional or dep_key in opt_enabled) and activate_crate(
                            dep.target_dir, dep.default_features, (*dep.features, sub_feat)
                        ):
                            changed = True
                    elif entry not in feats:
                        feats.add(entry)
                        changed = True

    unwired = (package == "ravia_native") if include_unwired_members is None else include_unwired_members
    tracked_dirs: set[Path] = set(active_crates) | set(patch_crates)
    if unwired:
        all_referenced = {d.target_dir for c in crate_cache.values() for d in c.all_local_deps}
        tracked_dirs.update(m for m in workspace_members if m not in all_referenced or m in active_crates)

    tracked = sorted((get_crate(d) for d in tracked_dirs), key=lambda c: c.root.as_posix())
    active = sorted((get_crate(d) for d in active_crates), key=lambda c: c.root.as_posix())
    return native_root, tracked, active


def _walk_tree(root: Path, collected: set[Path]) -> None:
    if not root.is_dir():
        return
    for dirpath, dirnames, filenames in os.walk(root, followlinks=False):
        dirnames[:] = sorted(d for d in dirnames if d not in IGNORED_DIRS)
        base = Path(dirpath)
        for fname in sorted(filenames):
            if fname not in IGNORED_FILES and (fpath := base / fname).is_file():
                collected.add(fpath)


def _display_rel(path: Path, native_root: Path) -> str:
    if path.is_relative_to(native_root):
        return path.relative_to(native_root).as_posix()
    repo_root = native_root.parent
    return ("../" + path.relative_to(repo_root).as_posix()) if path.is_relative_to(repo_root) else path.as_posix()


def collect_native_inputs(
    manifest_path: Path, package: str, target_os: str, rid: str, flavor: str,
    triples: list[str] | None = None, explicit_features: list[str] | None = None,
    no_default_features: bool = False, *, include_unwired_members: bool | None = None,
    include_dev_deps: bool = False,
) -> tuple[Path, list[CrateInfo], list[Path]]:
    """Collect sorted absolute paths of all tracked native inputs (including build wrappers)."""
    native_root, tracked_crates, _ = resolve_tracked_crates(
        manifest_path, package, target_os, rid, flavor, triples, explicit_features, no_default_features,
        include_unwired_members=include_unwired_members, include_dev_deps=include_dev_deps,
    )
    files: set[Path] = set()
    repo_root = native_root.parent
    for candidate in (
        *(native_root / name for name in ("Cargo.toml", "Cargo.lock", "rust-toolchain", "rust-toolchain.toml")),
        *(repo_root / rel for rel in WRAPPER_REL_PATHS),
        *(repo_root / ".cargo" / cfg for cfg in ("config", "config.toml")),
    ):
        if candidate.is_file():
            files.add(candidate.resolve())
    _walk_tree(native_root / ".cargo", files)
    _walk_tree(native_root / "third_party", files)

    for crate in tracked_crates:
        for single in (crate.manifest, crate.root / (crate.build_script or "build.rs"),
                       (crate.root / crate.lib_path) if crate.lib_path else None):
            if single is not None and single.is_file():
                files.add(single.resolve())
        subdirs = (*CRATE_SUBDIRS, "tests") if include_dev_deps else CRATE_SUBDIRS
        for subdir in subdirs:
            _walk_tree(crate.root / subdir, files)
    if include_dev_deps and any(c.name == "ravia_three" for c in tracked_crates):
        _walk_tree(repo_root / "assets/fixtures/models", files)

    return native_root, tracked_crates, sorted(files, key=lambda p: _display_rel(p, native_root))


def compute_stamp(
    manifest_path: Path, package: str, lib_name: str, target_os: str, rid: str, profile: str, flavor: str,
    triples: list[str] | None = None, explicit_features: list[str] | None = None,
    no_default_features: bool = False, *, env: dict[str, str] | None = None,
    toolchain: dict[str, str] | None = None, abi_version: str | None = None,
    include_unwired_members: bool | None = None, include_dev_deps: bool = False,
) -> dict:
    effective_env = dict(os.environ if env is None else env)
    triple_list = sorted(set(t for t in (triples or ()) if t))
    use_default, extra_features = resolve_flavor_features(flavor, explicit_features, no_default_features)
    native_root, tracked_crates, files = collect_native_inputs(
        manifest_path, package, target_os, rid, flavor, triple_list, explicit_features, no_default_features,
        include_unwired_members=include_unwired_members, include_dev_deps=include_dev_deps,
    )
    tracked_names = {c.name for c in tracked_crates}
    env_flags = collect_env_flags(effective_env)
    cargo_config = collect_cargo_config(native_root, effective_env)
    resolved_tc = (
        dict(toolchain) if toolchain is not None
        else detect_toolchain(effective_env, include_cxx=("ravia_three" in tracked_names), triples=triple_list)
    )
    resolved_abi = abi_version if abi_version is not None else detect_abi_version(native_root)

    hasher, sources_hasher, root_hasher = hashlib.sha256(), hashlib.sha256(), hashlib.sha256()
    header = [
        f"ravia-native-stamp-v{STAMP_VERSION}", f"package={package}", f"lib_name={lib_name}",
        f"target_os={target_os}", f"rid={rid}", f"profile={profile}", f"flavor={flavor}",
        f"use_default_features={int(use_default)}", f"features={','.join(extra_features)}",
        f"triples={','.join(triple_list)}", f"abi_version={resolved_abi}",
        f"cargo_config={json.dumps(cargo_config, sort_keys=True, separators=(',', ':'))}",
        f"toolchain={json.dumps(resolved_tc, sort_keys=True, separators=(',', ':'))}",
        *(f"crate={c.name}:{_display_rel(c.root, native_root)}" for c in tracked_crates),
    ]
    common_bytes = ("\n".join(header) + "\n").encode("utf-8")
    env_flags_line = f"env_flags={json.dumps(env_flags, sort_keys=True, separators=(',', ':'))}\n".encode("utf-8")
    for h in (hasher, sources_hasher):
        h.update(common_bytes)
        h.update(env_flags_line)
    root_hasher.update(common_bytes)
    if "ravia_three" not in tracked_names:
        root_hasher.update(env_flags_line)

    crates_by_depth = sorted(tracked_crates, key=lambda c: len(c.root.parts), reverse=True)
    crate_hashers = {c.name: hashlib.sha256() for c in tracked_crates}
    if "ravia_three" in crate_hashers:
        crate_hashers["ravia_three"].update(env_flags_line)

    crate_reverse_deps: dict[str, set[str]] = {c.name: set() for c in tracked_crates}
    dir_to_name = {c.root: c.name for c in tracked_crates}
    for c in tracked_crates:
        deps_to_link = [*c.local_deps.values(), *(c.dev_local_deps if include_dev_deps and c.name == package else ())]
        for dep in deps_to_link:
            if dep_name := dir_to_name.get(dep.target_dir):
                crate_reverse_deps.setdefault(dep_name, set()).add(c.name)

    rel_paths: list[str] = []
    for path in files:
        rel_posix = _display_rel(path, native_root)
        rel_paths.append(rel_posix)
        raw = path.read_bytes()
        entry_hdr = f"file\0{rel_posix}\0{len(raw)}\0".encode("utf-8")
        hasher.update(entry_hdr)
        hasher.update(raw)
        hasher.update(b"\n")
        if rel_posix != "Cargo.lock":
            sources_hasher.update(entry_hdr)
            sources_hasher.update(raw)
            sources_hasher.update(b"\n")
        owner = next((c.name for c in crates_by_depth if path.is_relative_to(c.root)), None)
        target_h = crate_hashers[owner] if owner is not None else root_hasher
        target_h.update(entry_hdr)
        target_h.update(raw)
        target_h.update(b"\n")

    crate_digests = {name: h.hexdigest()[:16] for name, h in sorted(crate_hashers.items())}
    crate_names = sorted({c.name for c in tracked_crates} | {package, lib_name})
    stamp_data = {
        "version": STAMP_VERSION, "digest": hasher.hexdigest(),
        "sources_digest": sources_hasher.hexdigest(), "root_digest": root_hasher.hexdigest(),
        "target_os": target_os, "rid": rid, "profile": profile, "flavor": flavor,
        "package": package, "lib_name": lib_name, "crates": crate_names,
        "crate_digests": crate_digests, "env_flags": env_flags, "abi_version": resolved_abi,
        "toolchain": resolved_tc, "cargo_config": cargo_config,
        "outputs": default_relative_outputs(target_os, rid, profile, lib_name, triple_list),
        "file_count": len(rel_paths),
    }
    return {
        **stamp_data,
        "crate_reverse_deps": {k: sorted(v) for k, v in sorted(crate_reverse_deps.items())},
        "use_default_features": use_default, "features": list(extra_features),
        "inputs": rel_paths, "inputs_abs": [str(p) for p in files],
        "stamp_data": stamp_data, "stamp_text": json.dumps(stamp_data, sort_keys=True, indent=2) + "\n",
    }


def compute_crate_state(
    manifest_path: Path, crate: str, profile: str, *, features: tuple[str, ...] | list[str] = (),
    no_default_features: bool = False, env: dict[str, str] | None = None,
    toolchain: dict[str, str] | None = None, abi_version: str | None = None,
) -> dict:
    """Compute per-crate content digests, env flags, and config for developer_cache crate snapshots."""
    return compute_stamp(
        manifest_path=manifest_path, package=crate, lib_name=crate.replace("-", "_"),
        target_os="desktop", rid=host_rid(), profile=profile, flavor="default",
        explicit_features=list(features), no_default_features=no_default_features,
        env=env, toolchain=toolchain, abi_version=abi_version,
        include_unwired_members=False, include_dev_deps=True,
    )


def parse_stamp_text(stamp_text: str | None) -> dict | None:
    """Parse a Stamp v2 JSON file; returns None for missing, corrupt, or pre-v2 stamps."""
    if not stamp_text:
        return None
    try:
        data = json.loads(stamp_text)
    except ValueError:
        return None
    return data if isinstance(data, dict) and data.get("version") == STAMP_VERSION else None


def _outputs_are_relative(outputs: object) -> bool:
    return isinstance(outputs, list) and all(
        isinstance(it, str) and bool(it) and not it.startswith("/") and ".." not in Path(it).parts
        for it in outputs
    )


def _stamp_matches(prev: dict | None, curr_data: dict) -> bool:
    return (
        prev is not None and _outputs_are_relative(prev.get("outputs"))
        and all(prev.get(field) == curr_data.get(field) for field in STAMP_IDENTITY_FIELDS)
    )


def select_crates_to_invalidate(
    prev_root_digest: str | None, prev_crate_digests: dict[str, str] | None,
    prev_env_flags: dict[str, bool] | None, curr_state: dict, *,
    prev_crates: set[str] | None = None, include_root_package: bool = True,
) -> set[str]:
    """Select only changed crates + transitive reverse dependents when root workspace inputs match."""
    all_crates = set(curr_state["crates"]) | set(prev_crates or ())
    if not prev_root_digest or prev_root_digest != curr_state["root_digest"] or not prev_crate_digests:
        return all_crates
    curr_digests = curr_state["crate_digests"]
    changed = {n for n in (set(prev_crate_digests) | set(curr_digests))
               if prev_crate_digests.get(n) != curr_digests.get(n)}
    if (prev_env_flags or {}).get("ravia_basisu_full_init") != curr_state["env_flags"].get("ravia_basisu_full_init"):
        if "ravia_three" in curr_digests:
            changed.add("ravia_three")
        else:
            return all_crates
    if not changed:
        return set()
    affected = set(changed) | ({curr_state["package"], curr_state["lib_name"]} if include_root_package else set())
    rev, queue = curr_state.get("crate_reverse_deps", {}), list(changed)
    while queue:
        for consumer in rev.get(queue.pop(), ()):
            if consumer not in affected:
                affected.add(consumer)
                queue.append(consumer)
    return affected


def _crates_to_invalidate(prev: dict | None, result: dict) -> set[str]:
    all_crates = set(result["crates"]) | (set(prev.get("crates", ())) if prev else set())
    if prev is None or any(prev.get(k) != result.get(k) for k in ("cargo_config", "toolchain", "abi_version")):
        return all_crates
    affected = select_crates_to_invalidate(
        prev.get("root_digest"), prev.get("crate_digests"), prev.get("env_flags"),
        result, prev_crates=set(prev.get("crates", ())), include_root_package=True,
    )
    return affected or all_crates


def _matches_crate_entry(entry_name: str, crate_variants: set[str], allow_lib_prefix: bool) -> bool:
    for variant in crate_variants:
        for prefix in ((f"{variant}-", f"lib{variant}-") if allow_lib_prefix else (f"{variant}-",)):
            if entry_name.startswith(prefix) and UNIT_HASH_RE.match(entry_name[len(prefix):]):
                return True
    return False


def _remove_path(path: Path) -> bool:
    if not os.path.lexists(path):
        return False
    if path.is_dir() and not path.is_symlink():
        shutil.rmtree(path, ignore_errors=True)
    else:
        try:
            path.unlink()
        except FileNotFoundError:
            return False
    return True


def invalidate_cargo_units(
    target_dir: Path, profile: str, lib_name: str, crate_names: set[str],
    triples: list[str] | None = None, extra_outputs: list[Path] | None = None,
) -> list[str]:
    """Invalidate owned crate build units and final outputs so Cargo cannot reuse stale artifacts."""
    removed: list[str] = []
    real_target = Path(os.path.realpath(target_dir))
    triple_list = [t for t in (triples or ()) if t]
    variants = {v for n in crate_names if n for v in (n, n.replace("-", "_"), n.replace("_", "-"))}
    lib_under = lib_name.replace("-", "_")
    top_level_artifacts = (
        f"lib{lib_under}.dylib", f"lib{lib_under}.so", f"lib{lib_under}.a", f"lib{lib_under}.rlib",
        f"lib{lib_under}.d", f"{lib_under}.dll", f"{lib_under}.dll.lib", f"{lib_under}.dll.exp",
        f"{lib_under}.lib", f"{lib_under}.pdb", f"{lib_under}.d",
    )
    profile_dirs = [real_target / t / profile for t in triple_list] if triple_list else [real_target / profile]
    for profile_dir in profile_dirs:
        if not profile_dir.is_dir():
            continue
        for artifact in top_level_artifacts:
            if _remove_path(candidate := profile_dir / artifact):
                removed.append(str(candidate))
        for subdir, allow_lib in ((".fingerprint", False), ("deps", True), ("build", False), ("incremental", False)):
            if (sub_path := profile_dir / subdir).is_dir():
                for child in list(sub_path.iterdir()):
                    if _matches_crate_entry(child.name, variants, allow_lib) and _remove_path(child):
                        removed.append(str(child))
    if triple_list:
        hp = real_target / profile
        if (hb := hp / "build").is_dir():
            removed.extend(str(c) for c in list(hb.iterdir()) if _matches_crate_entry(c.name, variants, False) and _remove_path(c))
        if (hfp := hp / ".fingerprint").is_dir():
            for c in list(hfp.iterdir()):
                if c.is_dir() and _matches_crate_entry(c.name, variants, False) and any(
                    e.name.startswith(("build-script-", "dep-build-script-")) for e in c.iterdir()
                ) and _remove_path(c):
                    removed.append(str(c))
    removed.extend(str(extra) for extra in (extra_outputs or ()) if _remove_path(extra))
    return removed


def _write_stamp_atomic(stamp_path: Path, real_target: Path, text: str, clamp_mtime_ns: int | None = None) -> None:
    real_target.mkdir(parents=True, exist_ok=True)
    real_parent = Path(os.path.realpath(stamp_path.parent))
    real_parent.mkdir(parents=True, exist_ok=True)
    tmp_path = real_parent / f".{stamp_path.name}.tmp.{os.getpid()}"
    tmp_path.write_text(text, encoding="utf-8")
    if clamp_mtime_ns is not None and tmp_path.stat().st_mtime_ns > clamp_mtime_ns:
        os.utime(tmp_path, ns=(clamp_mtime_ns, clamp_mtime_ns))
    os.replace(tmp_path, real_parent / stamp_path.name)


@contextmanager
def _cargo_profile_lock(real_target: Path, profile: str):
    """Acquire Cargo's own `<target_dir>/<profile>/.cargo-lock` exclusively (F25 fix)."""
    if fcntl is None:
        yield
        return
    lock_dir = real_target / profile
    lock_dir.mkdir(parents=True, exist_ok=True)
    with (lock_dir / ".cargo-lock").open("a+b") as lock_fh:
        fcntl.flock(lock_fh.fileno(), fcntl.LOCK_EX)
        try:
            yield
        finally:
            fcntl.flock(lock_fh.fileno(), fcntl.LOCK_UN)


def sync_stamp(
    manifest_path: Path, target_dir: Path, package: str, lib_name: str, target_os: str, rid: str,
    profile: str, flavor: str, stamp_file: Path | None = None, triples: list[str] | None = None,
    explicit_features: list[str] | None = None, no_default_features: bool = False,
    extra_outputs: list[Path] | None = None, post_build: bool = False,
    *, env: dict[str, str] | None = None, toolchain: dict[str, str] | None = None,
    abi_version: str | None = None,
) -> dict:
    """Compare current input digest against the Stamp v2 file, invalidating Cargo outputs on mismatch."""
    real_target = Path(os.path.realpath(target_dir))
    stamp_path = stamp_file if stamp_file is not None else default_stamp_path(real_target, target_os, rid, profile, flavor)
    result = compute_stamp(
        manifest_path, package, lib_name, target_os, rid, profile, flavor,
        triples, explicit_features, no_default_features, env=env, toolchain=toolchain, abi_version=abi_version,
    )
    if extra_outputs:
        rel_outs = _normalize_relative_outputs(real_target, result["outputs"], extra_outputs)
        result["outputs"] = rel_outs
        result["stamp_data"]["outputs"] = rel_outs
        result["stamp_text"] = json.dumps(result["stamp_data"], sort_keys=True, indent=2) + "\n"

    with _cargo_profile_lock(real_target, profile):
        started_path = stamp_path.with_name(stamp_path.name + ".started")
        pre_mtime_ns = stamp_path.stat().st_mtime_ns if stamp_path.is_file() else None
        start_ns = started_path.stat().st_mtime_ns if started_path.is_file() else pre_mtime_ns
        previous_text = stamp_path.read_text(encoding="utf-8") if pre_mtime_ns is not None else None
        prev_data = parse_stamp_text(previous_text)
        touched_during_build = False
        if post_build:
            _remove_path(started_path)
            if start_ns is not None:
                for rel, abs_p in zip(result["inputs"], result["inputs_abs"]):
                    if rel != "Cargo.lock" and (not os.path.exists(abs_p) or os.stat(abs_p).st_mtime_ns > start_ns):
                        touched_during_build = True
                        break
        if _stamp_matches(prev_data, result["stamp_data"]) and not touched_during_build:
            if post_build and extra_outputs and prev_data.get("outputs") != result["outputs"]:
                mtimes = [p.stat().st_mtime_ns for p in extra_outputs if p.is_file()]
                _write_stamp_atomic(stamp_path, real_target, result["stamp_text"],
                                    clamp_mtime_ns=(min(mtimes) - 1_000_000) if mtimes else None)
                return {**result, "changed": True, "invalidated": [], "stamp_file": str(stamp_path)}
            if not post_build:
                _write_stamp_atomic(started_path, real_target, "")
            return {**result, "changed": False, "invalidated": [], "stamp_file": str(stamp_path)}
        if post_build:
            if not touched_during_build and prev_data is not None and prev_data.get("sources_digest") == result["sources_digest"]:
                mtimes = [p.stat().st_mtime_ns for p in (extra_outputs or ()) if p.is_file()]
                _write_stamp_atomic(stamp_path, real_target, result["stamp_text"],
                                    clamp_mtime_ns=(min(mtimes) - 1_000_000) if mtimes else None)
                return {**result, "changed": True, "invalidated": [], "stamp_file": str(stamp_path)}
            # M4: source changed or was edited+undone during Cargo build; drop stamp so next build never trusts stale outputs.
            removed = [str(stamp_path)] if _remove_path(stamp_path) else []
            return {**result, "changed": False, "invalidated": removed, "stamp_file": str(stamp_path)}
        invalidated = invalidate_cargo_units(real_target, profile, lib_name, _crates_to_invalidate(prev_data, result), triples, extra_outputs)
        _write_stamp_atomic(stamp_path, real_target, result["stamp_text"])
        _write_stamp_atomic(started_path, real_target, "")
        return {**result, "changed": True, "invalidated": invalidated, "stamp_file": str(stamp_path)}


def parse_args(argv: list[str]) -> argparse.Namespace:
    p = argparse.ArgumentParser(description="Compute Ravia native input Stamp v2 and invalidate stale Cargo units.")
    for flags, kw in (
        (("--manifest",), {"required": True}), (("--package",), {"default": "ravia_native"}),
        (("--lib-name",), {"default": ""}), (("--target-os",), {"default": "desktop", "choices": ("desktop", "ios", "android")}),
        (("--rid",), {"default": "host"}), (("--profile",), {"default": "debug", "choices": ("debug", "release")}),
        (("--flavor",), {"default": "default"}), (("--target-dir",), {"required": True}),
        (("--stamp-file",), {"default": ""}), (("--triple",), {"action": "append", "default": []}),
        (("--features",), {"action": "append", "default": []}), (("--no-default-features",), {"action": "store_true"}),
        (("--extra-output",), {"action": "append", "default": []}), (("--post-build",), {"action": "store_true"}),
        (("--list-inputs",), {"action": "store_true"}), (("--json",), {"action": "store_true"}),
    ):
        p.add_argument(*flags, **kw)
    return p.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    args = parse_args(sys.argv[1:] if argv is None else argv)
    manifest = Path(args.manifest)
    if not manifest.is_file():
        sys.stderr.write(f"error: Cargo manifest not found: {manifest}\n")
        return 2
    lib_name = args.lib_name or args.package.replace("-", "_")
    triples = [t.strip() for t in args.triple if t.strip()]
    if args.list_inputs:
        result = compute_stamp(
            manifest, args.package, lib_name, args.target_os, args.rid, args.profile, args.flavor,
            triples, args.features, args.no_default_features,
        )
        if args.json:
            print(json.dumps({k: v for k, v in result.items() if k not in ("inputs_abs", "stamp_data")}, indent=2))
        else:
            for rel in result["inputs"]:
                print(rel)
        return 0
    result = sync_stamp(
        manifest, Path(args.target_dir), args.package, lib_name, args.target_os, args.rid,
        args.profile, args.flavor, Path(args.stamp_file) if args.stamp_file else None, triples,
        args.features, args.no_default_features, [Path(p) for p in args.extra_output if p.strip()], args.post_build,
    )
    if args.json:
        print(json.dumps({k: v for k, v in result.items() if k not in ("inputs", "inputs_abs", "stamp_data")}, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
