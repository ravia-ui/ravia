#!/usr/bin/env python3
"""Deterministic content stamp and Cargo build-unit invalidation for Ravia native inputs.

Tracks the Cargo workspace manifest, lockfile, workspace members (resolved dynamically from
native/Cargo.toml), active local path dependencies (including feature forwarding such as
`ravia_gpu/three`, build dependencies, and target-specific dependencies), vendored patches
under `[patch.*]` and `native/third_party/**`, build scripts, shaders, assets, and untracked
source files inside owned roots, excluding all `target/` trees.

Each `(target_os, rid, profile, flavor)` identity writes its own stamp file under
`<target_dir>/.ravia-stamps/`. On a no-op repeat the stamp file is left untouched so MSBuild
skips redundant Cargo invocations; on a mismatch (including preserved-mtime content edits,
additions, renames, or deletions) affected Cargo build units and final outputs are invalidated
so stale libraries cannot survive.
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
import re
import shutil
import tomllib

STAMP_VERSION = 1
IGNORED_DIRS = frozenset({"target", ".git", ".ravia-stamps", "__pycache__", "node_modules"})
IGNORED_FILES = frozenset({".DS_Store"})
CRATE_SUBDIRS = ("src", "shaders", "assets", "third_party")
UNIT_HASH_RE = re.compile(r"^[0-9a-zA-Z]+(?:\.|$)")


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


def sanitize_token(value: str) -> str:
    cleaned = re.sub(r"[^A-Za-z0-9._-]+", "_", value.strip().lower()).strip("._-")
    return cleaned or "default"


def default_stamp_path(target_dir: Path, target_os: str, rid: str, profile: str, flavor: str) -> Path:
    key = "-".join(sanitize_token(p) for p in (target_os, rid or "host", profile, flavor or "default"))
    return Path(os.path.realpath(target_dir)) / ".ravia-stamps" / f"{key}.stamp"


def resolve_flavor_features(
    flavor: str, explicit_features: list[str] | None = None, no_default_features: bool = False
) -> tuple[bool, tuple[str, ...]]:
    norm = (flavor or "default").strip().lower()
    use_default = not no_default_features
    feats: list[str] = []
    if norm == "no-software":
        use_default = False
    elif norm == "three":
        feats.append("three")
    elif norm not in ("", "default"):
        feats.append(norm)
    for item in explicit_features or ():
        feats.extend(part for part in re.split(r"[,\s]+", item.strip()) if part)
    return use_default, tuple(sorted(set(feats)))


def _infer_target_facts(target_os: str, rid: str, triples: list[str]) -> dict[str, str]:
    os_norm = (target_os or "desktop").strip().lower()
    rid_norm = (rid or "").strip().lower()
    triple_norm = triples[0].strip().lower() if len(triples) == 1 else ""

    if os_norm == "ios" or "apple-ios" in triple_norm or rid_norm.startswith("ios"):
        return {"os": "ios", "vendor": "apple", "family": "unix", "triple": triple_norm}
    if os_norm == "android" or "android" in triple_norm or rid_norm.startswith("android"):
        return {"os": "android", "vendor": "unknown", "family": "unix", "triple": triple_norm}
    if rid_norm.startswith("osx") or "apple-darwin" in triple_norm:
        return {"os": "macos", "vendor": "apple", "family": "unix", "triple": triple_norm}
    if rid_norm.startswith("win") or "windows" in triple_norm:
        return {"os": "windows", "vendor": "pc", "family": "windows", "triple": triple_norm}
    if rid_norm.startswith("linux") or "linux" in triple_norm:
        return {"os": "linux", "vendor": "unknown", "family": "unix", "triple": triple_norm}
    if sys.platform == "darwin":
        return {"os": "macos", "vendor": "apple", "family": "unix", "triple": triple_norm}
    if sys.platform.startswith("win"):
        return {"os": "windows", "vendor": "pc", "family": "windows", "triple": triple_norm}
    if sys.platform.startswith("linux"):
        return {"os": "linux", "vendor": "unknown", "family": "unix", "triple": triple_norm}
    return {"os": "", "vendor": "", "family": "", "triple": triple_norm}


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
    tail = expr[start:].strip()
    if tail:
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
        results = [_eval_cfg_predicate(item, facts) for item in _split_cfg_args(text[4:-1])]
        return False if False in results else (True if all(r is True for r in results) else None)
    if text.startswith("any(") and text.endswith(")"):
        results = [_eval_cfg_predicate(item, facts) for item in _split_cfg_args(text[4:-1])]
        return True if True in results else (False if all(r is False for r in results) else None)
    if text in ("unix", "windows"):
        return None if not facts["family"] else (facts["family"] == text)
    match = re.fullmatch(r'(target_os|target_vendor|target_family)\s*=\s*"([^"]+)"', text)
    if match:
        actual = facts.get(match.group(1).removeprefix("target_"), "")
        return None if not actual else (actual == match.group(2))
    return None


def target_cfg_matches(cfg_key: str, target_os: str, rid: str, triples: list[str]) -> bool:
    facts = _infer_target_facts(target_os, rid, triples)
    key = cfg_key.strip()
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
    for pattern in exclude_patterns:
        norm = pattern.strip().strip("/")
        if norm and (rel_posix == norm or rel_posix.startswith(norm + "/") or fnmatch.fnmatch(rel_posix, norm)):
            return True
    return False


def _discover_workspace_and_patches(manifest_path: Path) -> tuple[Path, list[Path], list[Path], dict[str, dict]]:
    manifest_path = manifest_path.resolve()
    native_root = manifest_path.parent
    data = _load_toml(manifest_path)

    workspace = data.get("workspace")
    members: list[Path] = []
    if isinstance(workspace, dict):
        exclude = [str(p) for p in workspace.get("exclude", ())]
        seen: set[Path] = set()
        for raw_member in workspace.get("members", ()):
            pattern = str(raw_member).strip().strip("/")
            if not pattern:
                continue
            candidates = sorted(native_root.glob(pattern)) if any(c in pattern for c in "*?[") else [native_root / pattern]
            for candidate in candidates:
                if not candidate.is_dir():
                    continue
                resolved = candidate.resolve()
                rel_posix = resolved.relative_to(native_root).as_posix() if resolved.is_relative_to(native_root) else resolved.as_posix()
                if resolved.is_relative_to(native_root) and "target" in resolved.relative_to(native_root).parts:
                    continue
                if _is_excluded(rel_posix, exclude):
                    continue
                if (resolved / "Cargo.toml").is_file() and resolved not in seen:
                    seen.add(resolved)
                    members.append(resolved)
    elif "package" in data:
        members.append(native_root)

    patches: list[Path] = []
    seen_patches: set[Path] = set()
    for registry_table in data.get("patch", {}).values():
        if not isinstance(registry_table, dict):
            continue
        for spec in registry_table.values():
            if isinstance(spec, dict) and "path" in spec:
                patch_dir = (native_root / str(spec["path"])).resolve()
                if patch_dir.is_dir() and (patch_dir / "Cargo.toml").is_file() and patch_dir not in seen_patches:
                    seen_patches.add(patch_dir)
                    patches.append(patch_dir)

    workspace_deps: dict[str, dict] = {}
    if isinstance(workspace, dict):
        for dep_name, spec in (workspace.get("dependencies") or {}).items():
            if isinstance(spec, dict) and "path" in spec:
                dep_dir = (native_root / str(spec["path"])).resolve()
                if (dep_dir / "Cargo.toml").is_file():
                    workspace_deps[str(dep_name)] = {
                        "target_dir": dep_dir,
                        "default_features": bool(spec.get("default-features", True)),
                        "features": tuple(str(f) for f in spec.get("features", ())),
                    }

    return native_root, sorted(members), sorted(patches), workspace_deps


def _parse_crate(
    crate_dir: Path, target_os: str, rid: str, triples: list[str],
    workspace_deps: dict[str, dict] | None = None,
) -> CrateInfo:
    manifest = crate_dir / "Cargo.toml"
    data = _load_toml(manifest)
    pkg = data.get("package", {})
    name = str(pkg.get("name", crate_dir.name))
    build_script = pkg.get("build") if isinstance(pkg.get("build"), str) else None
    lib_table = data.get("lib", {})
    lib_path = lib_table.get("path") if isinstance(lib_table, dict) and isinstance(lib_table.get("path"), str) else None
    features = {str(k): tuple(str(x) for x in v) for k, v in data.get("features", {}).items() if isinstance(v, list)}

    local_deps: dict[str, LocalDep] = {}
    all_local_deps: list[LocalDep] = []
    ws_deps = workspace_deps or {}

    def add_section(table: dict, section: str, active: bool) -> None:
        deps = table.get(section)
        if not isinstance(deps, dict):
            return
        for alias, spec in deps.items():
            if not isinstance(spec, dict):
                continue
            dep_dir: Path | None = None
            default_features = bool(spec.get("default-features", True))
            dep_features = tuple(str(f) for f in spec.get("features", ()))
            if "path" in spec:
                dep_dir = (crate_dir / str(spec["path"])).resolve()
            elif spec.get("workspace") is True:
                ws_key = str(spec.get("package") or alias)
                ws_entry = ws_deps.get(ws_key)
                if ws_entry is not None:
                    dep_dir = ws_entry["target_dir"]
                    default_features = bool(spec["default-features"]) if "default-features" in spec else ws_entry["default_features"]
                    dep_features = tuple(sorted(set(ws_entry["features"]) | set(dep_features)))
            if dep_dir is None or not (dep_dir / "Cargo.toml").is_file():
                continue
            dep = LocalDep(
                alias=str(alias), target_dir=dep_dir, optional=bool(spec.get("optional", False)),
                default_features=default_features,
                features=dep_features, section=section,
            )
            all_local_deps.append(dep)
            if active:
                existing = local_deps.get(dep.alias)
                local_deps[dep.alias] = dep if existing is None else LocalDep(
                    alias=dep.alias, target_dir=dep.target_dir, optional=existing.optional and dep.optional,
                    default_features=existing.default_features or dep.default_features,
                    features=tuple(sorted(set(existing.features) | set(dep.features))), section=existing.section,
                )

    for section in ("dependencies", "build-dependencies"):
        add_section(data, section, active=True)
    for cfg_key, cfg_table in data.get("target", {}).items():
        if isinstance(cfg_table, dict):
            matched = target_cfg_matches(str(cfg_key), target_os, rid, triples)
            for section in ("dependencies", "build-dependencies"):
                add_section(cfg_table, section, active=matched)

    return CrateInfo(name, crate_dir, manifest, build_script, lib_path, features, local_deps, tuple(all_local_deps))


def resolve_tracked_crates(
    manifest_path: Path, package: str, target_os: str, rid: str, flavor: str,
    triples: list[str] | None = None, explicit_features: list[str] | None = None,
    no_default_features: bool = False,
) -> tuple[Path, list[CrateInfo], list[CrateInfo]]:
    """Return `(native_root, tracked_crates, active_crates)` for the build identity."""
    triple_list = list(triples or ())
    native_root, workspace_members, patch_crates, workspace_deps = _discover_workspace_and_patches(manifest_path)
    crate_cache: dict[Path, CrateInfo] = {}

    def get_crate(crate_dir: Path) -> CrateInfo:
        resolved = crate_dir.resolve()
        if resolved not in crate_cache:
            crate_cache[resolved] = _parse_crate(resolved, target_os, rid, triple_list, workspace_deps)
        return crate_cache[resolved]

    queue, visited = [*workspace_members, *patch_crates], set()
    while queue:
        current = queue.pop()
        if current in visited:
            continue
        visited.add(current)
        for dep in get_crate(current).all_local_deps:
            if dep.target_dir not in visited:
                queue.append(dep.target_dir)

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

    # Fixed-point feature & dependency resolution (`dep:x`, `x/y`, `x?/y`, implicit optional features).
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

    # Track active dependency closure + vendored patches + unwired new workspace members (e.g. a newly added
    # ravia_geometry crate before its dependency edge is wired). Optional or target-gated crates referenced in
    # local deps are governed strictly by active_crates so inactive targets/features don't over-invalidate.
    all_referenced = {d.target_dir for c in crate_cache.values() for d in c.all_local_deps}
    tracked_dirs: set[Path] = set(active_crates) | set(patch_crates)
    for member_dir in workspace_members:
        if member_dir not in all_referenced or member_dir in active_crates:
            tracked_dirs.add(member_dir)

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
            if fname not in IGNORED_FILES:
                fpath = base / fname
                if fpath.is_file():
                    collected.add(fpath)


def collect_native_inputs(
    manifest_path: Path, package: str, target_os: str, rid: str, flavor: str,
    triples: list[str] | None = None, explicit_features: list[str] | None = None,
    no_default_features: bool = False,
) -> tuple[Path, list[CrateInfo], list[Path]]:
    """Collect sorted absolute paths of all tracked native inputs."""
    native_root, tracked_crates, _ = resolve_tracked_crates(
        manifest_path, package, target_os, rid, flavor, triples, explicit_features, no_default_features
    )
    files: set[Path] = set()
    for root_file in ("Cargo.toml", "Cargo.lock", "rust-toolchain", "rust-toolchain.toml"):
        candidate = native_root / root_file
        if candidate.is_file():
            files.add(candidate.resolve())
    _walk_tree(native_root / ".cargo", files)
    _walk_tree(native_root / "third_party", files)

    for crate in tracked_crates:
        if crate.manifest.is_file():
            files.add(crate.manifest.resolve())
        build_rs = crate.root / (crate.build_script or "build.rs")
        if build_rs.is_file():
            files.add(build_rs.resolve())
        if crate.lib_path:
            lib_file = (crate.root / crate.lib_path).resolve()
            if lib_file.is_file():
                files.add(lib_file)
        for subdir in CRATE_SUBDIRS:
            _walk_tree(crate.root / subdir, files)

    sort_key = lambda p: p.relative_to(native_root).as_posix() if p.is_relative_to(native_root) else p.as_posix()
    return native_root, tracked_crates, sorted(files, key=sort_key)


def compute_stamp(
    manifest_path: Path, package: str, lib_name: str, target_os: str, rid: str, profile: str, flavor: str,
    triples: list[str] | None = None, explicit_features: list[str] | None = None,
    no_default_features: bool = False,
) -> dict:
    triple_list = sorted(set(t for t in (triples or ()) if t))
    use_default, extra_features = resolve_flavor_features(flavor, explicit_features, no_default_features)
    native_root, tracked_crates, files = collect_native_inputs(
        manifest_path, package, target_os, rid, flavor, triple_list, explicit_features, no_default_features
    )

    hasher, sources_hasher, root_hasher = hashlib.sha256(), hashlib.sha256(), hashlib.sha256()
    header_lines = [
        f"ravia-native-stamp-v{STAMP_VERSION}", f"package={package}", f"lib_name={lib_name}",
        f"target_os={target_os}", f"rid={rid}", f"profile={profile}", f"flavor={flavor}",
        f"use_default_features={int(use_default)}", f"features={','.join(extra_features)}",
        f"triples={','.join(triple_list)}",
    ]
    for crate in tracked_crates:
        rel_crate = crate.root.relative_to(native_root).as_posix() if crate.root.is_relative_to(native_root) else crate.root.as_posix()
        header_lines.append(f"crate={crate.name}:{rel_crate}")
    header_bytes = ("\n".join(header_lines) + "\n").encode("utf-8")
    hasher.update(header_bytes)
    sources_hasher.update(header_bytes)
    root_hasher.update(header_bytes)

    # Order crates deepest-first so nested crate paths match their owning crate first.
    crates_by_depth = sorted(tracked_crates, key=lambda c: len(c.root.parts), reverse=True)
    crate_hashers = {c.name: hashlib.sha256() for c in tracked_crates}
    crate_reverse_deps: dict[str, set[str]] = {c.name: set() for c in tracked_crates}
    dir_to_name = {c.root: c.name for c in tracked_crates}
    for c in tracked_crates:
        for dep in c.local_deps.values():
            dep_name = dir_to_name.get(dep.target_dir)
            if dep_name:
                crate_reverse_deps.setdefault(dep_name, set()).add(c.name)

    rel_paths: list[str] = []
    for path in files:
        rel_posix = path.relative_to(native_root).as_posix() if path.is_relative_to(native_root) else path.as_posix()
        rel_paths.append(rel_posix)
        raw = path.read_bytes()
        entry_header = f"file\0{rel_posix}\0{len(raw)}\0".encode("utf-8")
        hasher.update(entry_header)
        hasher.update(raw)
        hasher.update(b"\n")
        if rel_posix != "Cargo.lock":
            sources_hasher.update(entry_header)
            sources_hasher.update(raw)
            sources_hasher.update(b"\n")
        owner_crate = next((c.name for c in crates_by_depth if path.is_relative_to(c.root)), None)
        target_hasher = crate_hashers[owner_crate] if owner_crate is not None else root_hasher
        target_hasher.update(entry_header)
        target_hasher.update(raw)
        target_hasher.update(b"\n")

    digest, sources_digest = hasher.hexdigest(), sources_hasher.hexdigest()
    root_digest = root_hasher.hexdigest()
    crate_digests = {name: h.hexdigest()[:16] for name, h in sorted(crate_hashers.items())}
    crate_names = sorted({c.name for c in tracked_crates} | {package, lib_name})
    crate_digests_field = ",".join(f"{name}:{h}" for name, h in sorted(crate_digests.items()))
    stamp_text = "\n".join([
        f"version={STAMP_VERSION}", f"digest={digest}", f"sources_digest={sources_digest}",
        f"root_digest={root_digest}",
        f"target_os={target_os}", f"rid={rid}", f"profile={profile}", f"flavor={flavor}",
        f"package={package}", f"lib_name={lib_name}", f"crates={','.join(crate_names)}",
        f"crate_digests={crate_digests_field}",
        f"file_count={len(rel_paths)}", "",
    ])
    return {
        "version": STAMP_VERSION, "digest": digest, "sources_digest": sources_digest,
        "root_digest": root_digest, "crate_digests": crate_digests,
        "crate_reverse_deps": {k: sorted(v) for k, v in crate_reverse_deps.items()},
        "target_os": target_os, "rid": rid, "profile": profile, "flavor": flavor,
        "package": package, "lib_name": lib_name, "crates": crate_names,
        "file_count": len(rel_paths), "inputs": rel_paths, "stamp_text": stamp_text,
    }


def _parse_stamp_field(stamp_text: str, key: str) -> str:
    prefix = f"{key}="
    for line in stamp_text.splitlines():
        if line.startswith(prefix):
            return line[len(prefix):].strip()
    return ""


def _parse_previous_crates(stamp_text: str) -> set[str]:
    return {item.strip() for item in _parse_stamp_field(stamp_text, "crates").split(",") if item.strip()}


def _parse_crate_digests(stamp_text: str) -> dict[str, str]:
    raw = _parse_stamp_field(stamp_text, "crate_digests")
    parsed: dict[str, str] = {}
    for item in raw.split(","):
        if ":" in item:
            name, val = item.split(":", 1)
            if name.strip():
                parsed[name.strip()] = val.strip()
    return parsed


def _crates_to_invalidate(previous_text: str | None, result: dict) -> set[str]:
    """Select only changed crates + reverse dependents + root package when root workspace inputs are unchanged."""
    all_crates = set(result["crates"]) | (_parse_previous_crates(previous_text) if previous_text else set())
    if not previous_text:
        return all_crates
    prev_root = _parse_stamp_field(previous_text, "root_digest")
    if not prev_root or prev_root != result["root_digest"]:
        return all_crates
    prev_digests = _parse_crate_digests(previous_text)
    if not prev_digests:
        return all_crates
    curr_digests = result["crate_digests"]
    changed = {name for name in (set(prev_digests) | set(curr_digests))
               if prev_digests.get(name) != curr_digests.get(name)}
    if not changed:
        return all_crates
    # Propagate transitively to reverse dependents + always refresh root package/lib.
    affected = set(changed) | {result["package"], result["lib_name"]}
    rev = result.get("crate_reverse_deps", {})
    queue = list(changed)
    while queue:
        cur = queue.pop()
        for consumer in rev.get(cur, ()):
            if consumer not in affected:
                affected.add(consumer)
                queue.append(consumer)
    return affected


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
            candidate = profile_dir / artifact
            if _remove_path(candidate):
                removed.append(str(candidate))
        for subdir, allow_lib in ((".fingerprint", False), ("deps", True), ("build", False), ("incremental", False)):
            sub_path = profile_dir / subdir
            if sub_path.is_dir():
                for child in list(sub_path.iterdir()):
                    if _matches_crate_entry(child.name, variants, allow_lib) and _remove_path(child):
                        removed.append(str(child))

    # When cross-compiling, clean only build-script units in host `<target_dir>/<profile>` so
    # host desktop library artifacts in the same target_dir remain untouched.
    if triple_list:
        host_profile = real_target / profile
        if (host_build := host_profile / "build").is_dir():
            for child in list(host_build.iterdir()):
                if _matches_crate_entry(child.name, variants, False) and _remove_path(child):
                    removed.append(str(child))
        if (host_fp := host_profile / ".fingerprint").is_dir():
            for child in list(host_fp.iterdir()):
                if child.is_dir() and _matches_crate_entry(child.name, variants, False):
                    if any(e.name.startswith(("build-script-", "dep-build-script-")) for e in child.iterdir()):
                        if _remove_path(child):
                            removed.append(str(child))

    for extra in extra_outputs or ():
        if _remove_path(extra):
            removed.append(str(extra))
    return removed


def _write_stamp_atomic(stamp_path: Path, real_target: Path, text: str, clamp_mtime_ns: int | None = None) -> None:
    real_target.mkdir(parents=True, exist_ok=True)
    real_stamp_parent = Path(os.path.realpath(stamp_path.parent))
    real_stamp_parent.mkdir(parents=True, exist_ok=True)
    final_path = real_stamp_parent / stamp_path.name
    tmp_path = real_stamp_parent / f".{stamp_path.name}.tmp.{os.getpid()}"
    tmp_path.write_text(text, encoding="utf-8")
    if clamp_mtime_ns is not None and tmp_path.stat().st_mtime_ns > clamp_mtime_ns:
        os.utime(tmp_path, ns=(clamp_mtime_ns, clamp_mtime_ns))
    os.replace(tmp_path, final_path)


@contextmanager
def _cargo_profile_lock(real_target: Path, profile: str):
    """Acquire Cargo's own `<target_dir>/<profile>/.cargo-lock` exclusively (F25 fix).

    Cargo acquires this flock on both desktop and cross-target builds (such as `Ravia.Host.iOS`
    building `--target aarch64-apple-ios-sim`), so holding it around stamp comparison, build-unit
    invalidation, and stamp writeback prevents concurrent MSBuild nodes from deleting
    `.fingerprint/` directories out from under an active `cargo build` process.
    """
    if fcntl is None:
        yield
        return
    lock_dir = real_target / profile
    lock_dir.mkdir(parents=True, exist_ok=True)
    lock_path = lock_dir / ".cargo-lock"
    with lock_path.open("a+b") as lock_fh:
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
) -> dict:
    """Compare current input digest against the stamp file, invalidating Cargo outputs on mismatch."""
    real_target = Path(os.path.realpath(target_dir))
    stamp_path = stamp_file if stamp_file is not None else default_stamp_path(real_target, target_os, rid, profile, flavor)
    result = compute_stamp(
        manifest_path, package, lib_name, target_os, rid, profile, flavor,
        triples, explicit_features, no_default_features,
    )
    with _cargo_profile_lock(real_target, profile):
        previous_text: str | None = None
        if stamp_path.is_file():
            try:
                previous_text = stamp_path.read_text(encoding="utf-8")
            except OSError:
                previous_text = None

        if previous_text == result["stamp_text"]:
            result.update(changed=False, invalidated=[], stamp_file=str(stamp_path))
            return result

        if post_build:
            if previous_text is not None and _parse_stamp_field(previous_text, "sources_digest") == result["sources_digest"]:
                mtimes = [p.stat().st_mtime_ns for p in (extra_outputs or ()) if p.is_file()]
                clamp_ns = (min(mtimes) - 1_000_000) if mtimes else None
                _write_stamp_atomic(stamp_path, real_target, result["stamp_text"], clamp_mtime_ns=clamp_ns)
                result.update(changed=True, invalidated=[], stamp_file=str(stamp_path))
            else:
                result.update(changed=False, invalidated=[], stamp_file=str(stamp_path))
            return result

        crate_names = _crates_to_invalidate(previous_text, result)
        invalidated = invalidate_cargo_units(real_target, profile, lib_name, crate_names, triples, extra_outputs)
        _write_stamp_atomic(stamp_path, real_target, result["stamp_text"])
        result.update(changed=True, invalidated=invalidated, stamp_file=str(stamp_path))
        return result


def parse_args(argv: list[str]) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Compute Ravia native input stamp and invalidate stale Cargo units.")
    parser.add_argument("--manifest", required=True, help="Path to native/Cargo.toml")
    parser.add_argument("--package", default="ravia_native", help="Cargo package name")
    parser.add_argument("--lib-name", default="", help="Output library base name (defaults to package with _)")
    parser.add_argument("--target-os", default="desktop", choices=("desktop", "ios", "android"))
    parser.add_argument("--rid", default="host", help="Target RID or slice identity (e.g. osx-arm64, ios-xcframework)")
    parser.add_argument("--profile", default="debug", choices=("debug", "release"))
    parser.add_argument("--flavor", default="default", help="Build flavor (default, three, no-software)")
    parser.add_argument("--target-dir", required=True, help="Cargo target root directory")
    parser.add_argument("--stamp-file", default="", help="Explicit path for the stamp file")
    parser.add_argument("--triple", action="append", default=[], help="Cargo target triple (repeatable)")
    parser.add_argument("--features", action="append", default=[], help="Extra Cargo features (comma-separated or repeatable)")
    parser.add_argument("--no-default-features", action="store_true", help="Disable default Cargo features")
    parser.add_argument("--extra-output", action="append", default=[], help="Additional output to invalidate (or clamp mtime under --post-build)")
    parser.add_argument("--post-build", action="store_true", help="Refresh stamp after Cargo succeeds if Cargo updated Cargo.lock")
    parser.add_argument("--list-inputs", action="store_true", help="Print tracked relative input paths and exit without writing stamp")
    parser.add_argument("--json", action="store_true", help="Emit JSON summary to stdout")
    return parser.parse_args(argv)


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
            print(json.dumps(result, indent=2))
        else:
            for rel in result["inputs"]:
                print(rel)
        return 0

    result = sync_stamp(
        manifest, Path(args.target_dir), args.package, lib_name, args.target_os, args.rid,
        args.profile, args.flavor, Path(args.stamp_file) if args.stamp_file else None, triples,
        args.features, args.no_default_features, [Path(p) for p in args.extra_output if p.strip()],
        args.post_build,
    )
    if args.json:
        print(json.dumps({k: v for k, v in result.items() if k != "inputs"}, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
