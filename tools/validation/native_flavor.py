#!/usr/bin/env python3
"""Native engine flavor inspection, reporting, and verification for test reports (DX3 W1).

Every managed test suite declares its expected `native_mode` and `features` in
`tools/validation/modules.json`. This module derives the expected native flavor
(`none`, `default`, `three`, or `no-software`), inspects a suite's actual staged
`libravia_native.{dylib,so,dll}` symbols and MSBuild `ravia-native-asset.stamp`,
and fails closed on missing libraries, unexpected libraries in ManagedOnly/none
suites, symbol/stamp conflicts, or flavor mismatches.
"""

from pathlib import Path
import hashlib
import json
import os
import re
import shutil
import subprocess
import xml.etree.ElementTree as ET

NATIVE_LIB_NAMES = ("libravia_native.dylib", "libravia_native.so", "ravia_native.dll")
VALID_FLAVORS = frozenset({"none", "ManagedOnly", "default", "three", "no-software"})
NATIVE_FLAVORS = frozenset({"default", "three", "no-software"})
HEX64_RE = re.compile(r"^[0-9a-f]{64}$")
DEFINED_EXPORT_RE = re.compile(r"^\s*(?:[0-9a-fA-F]+\s+)?([A-TV-Za-tv-z])\s+(\S+)\s*$")
SOFTWARE_SYMBOL_RE = re.compile(
    r"14ravia_software|ravia_software::|12ravia_native8software|ravia_native::software::"
)
CORE_EXPORT_NAMES = frozenset({"ravia_context_create", "_ravia_context_create"})
THREE_EXPORT_PREFIXES = ("ravia_three_", "_ravia_three_")
CARGO_SOFTWARE_LOG_RE = re.compile(
    r"(?:\b(?:Compiling|Checking|Testing)\s+ravia_software\b|ravia_software-[0-9a-f]{8,})"
)
CARGO_VERBOSE_CRATE_RE = re.compile(r"--crate-name\s+([A-Za-z0-9_-]+)")
CARGO_VERBOSE_CFG_FEATURE_RE = re.compile(
    r"(?:^|\s)--cfg\s+['\"]?feature=(?:\\\"|\")([A-Za-z0-9_-]+)(?:\\\"|\")['\"]?"
)
CARGO_VERBOSE_EXTRA_FILENAME_RE = re.compile(r"-C\s+extra-filename=-([0-9a-f]{8,})")
CARGO_VERBOSE_OUTDIR_RE = re.compile(r"--out-dir\s+([^\s`'\"]+)")
CARGO_RUNNING_BIN_PATH_RE = re.compile(
    r"^\s*Running\s+(?:[^`\n]*\(([^\n)]*[/\\](ravia_[a-z0-9_]+)-([0-9a-f]{8,})[^\n)]*)\)"
    r"|`([^`\s]*[/\\](ravia_[a-z0-9_]+)-([0-9a-f]{8,})[^`\s]*)(?:\s[^`]*)?`)",
    re.MULTILINE,
)
THREE_TARGET_PATH_RE = re.compile(r"[/\\]three[/\\]")
NOSW_TARGET_PATH_RE = re.compile(r"[/\\]no-software[/\\]")


def expected_flavor_for_check(check_entry):
    """Derive expected native flavor from a `modules.json` check entry, or None when undeclared."""
    if not isinstance(check_entry, dict):
        return None
    mode = (check_entry.get("native_mode") or "").strip()
    features = tuple(str(f).strip().lower() for f in (check_entry.get("features") or ()) if str(f).strip())
    if not mode:
        if features:
            return derive_cargo_flavor(features)
        return None
    if mode == "ManagedOnly":
        return "ManagedOnly"
    if mode == "none":
        return "none"
    if mode not in ("Source", "Prebuilt"):
        return "unknown"
    if "three" in features:
        return "three"
    if "no-default-features" in features or "no-software" in features:
        return "no-software"
    if not features or "default" in features:
        return "default"
    return "unknown"


def expected_suite_flavors(manifest):
    """Map every managed test suite stem in `modules.json` to its expected native flavor."""
    mapping = {}
    for check in manifest.get("checks", {}).values():
        if not check.get("suite"):
            continue
        flavor = expected_flavor_for_check(check)
        for project in check.get("projects", ()):
            if project.endswith(".csproj"):
                mapping[Path(project).stem] = flavor
    return mapping


def expected_suite_modes(manifest):
    """Map every managed test suite stem in `modules.json` to its declared `native_mode`."""
    mapping = {}
    for check in manifest.get("checks", {}).values():
        if not check.get("suite"):
            continue
        mode = (check.get("native_mode") or "").strip() or None
        for project in check.get("projects", ()):
            if project.endswith(".csproj"):
                mapping[Path(project).stem] = mode
    return mapping


def derive_cargo_flavor(features):
    """Map Cargo test feature tuples to canonical native flavor names."""
    norm = {str(f).strip().lower() for f in (features or ()) if str(f).strip()}
    if "three" in norm:
        return "three"
    if "no-default-features" in norm or "no-software" in norm:
        return "no-software"
    return "default"


def sha256_file(path):
    digest = hashlib.sha256()
    with Path(path).open("rb") as stream:
        for chunk in iter(lambda: stream.read(65536), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _resolve_case_preserving_dir(candidate, repo_root=None):
    """Return `candidate` verbatim if it exists; else uniquely resolve case-insensitively under `repo_root`."""
    candidate = Path(candidate)
    if candidate.is_dir():
        return candidate, None
    if repo_root is None:
        return candidate, None
    root = Path(repo_root).resolve()
    cand_norm = candidate.as_posix()
    root_norm = root.as_posix().rstrip("/")
    if not cand_norm.lower().startswith(root_norm.lower() + "/"):
        return candidate, None
    rel_parts = [p for p in cand_norm[len(root_norm) + 1:].split("/") if p]
    cur = root
    for seg in rel_parts:
        exact = cur / seg
        if exact.exists():
            cur = exact
            continue
        try:
            matches = [e for e in cur.iterdir() if e.name.lower() == seg.lower()]
        except OSError:
            return candidate, None
        if len(matches) == 1:
            cur = matches[0]
        elif len(matches) > 1:
            return None, f"Ambiguous case-insensitive path resolution for {candidate} at {cur}/{seg}"
        else:
            return candidate, None
    return (cur if cur.is_dir() else candidate), None


def _assembly_stem(value):
    """Normalize an assembly name or path (stripping only .dll/.exe/.csproj, never dotted namespace parts)."""
    name = Path(str(value).replace("\\", "/")).name
    for suffix in (".dll", ".exe", ".csproj"):
        if name.lower().endswith(suffix):
            return name[:-len(suffix)]
    return name


def trx_output_dirs(trx_path, expected_assembly=None, repo_root=None):
    """Unique parent directories of test assemblies recorded in a TRX file.

    Prefers case-preserving `TestMethod/@codeBase` over lowercased `UnitTest/@storage` so
    lookup succeeds on case-sensitive Linux/macOS filesystems. Validates assembly stems when
    `expected_assembly` is supplied.
    """
    dirs = set()
    problems = []
    root = ET.parse(trx_path).getroot()
    want = _assembly_stem(expected_assembly).lower() if expected_assembly else None
    for item in root.iterfind("{*}TestDefinitions/{*}UnitTest"):
        storage = (item.get("storage") or "").strip().replace("\\", "/")
        tm = item.find("{*}TestMethod")
        codebase = ((tm.get("codeBase") if tm is not None else "") or "").strip().replace("\\", "/")
        chosen = codebase or storage
        if not chosen:
            continue
        chosen_p = Path(chosen)
        chosen_stem = _assembly_stem(chosen_p)
        if codebase and storage:
            if chosen_stem.lower() != _assembly_stem(storage).lower():
                problems.append(
                    f"TRX codeBase assembly {chosen_p.name!r} disagrees with storage {Path(storage).name!r}"
                )
                continue
        if want and chosen_stem.lower() != want:
            problems.append(
                f"TRX references assembly {chosen_stem!r}, expected {_assembly_stem(expected_assembly)!r}"
            )
            continue
        resolved, err = _resolve_case_preserving_dir(chosen_p.parent, repo_root=repo_root)
        if err is not None:
            problems.append(err)
            continue
        dirs.add(resolved)
    if problems:
        raise ValueError("; ".join(sorted(set(problems))))
    return sorted(dirs, key=lambda p: p.as_posix())


def _obj_dir_for_output(output_dir):
    """Map `.../bin/<Config>/<Tfm>` to `.../obj/<Config>/<Tfm>`, or None if layout differs."""
    parts = list(Path(output_dir).parts)
    for idx in range(len(parts) - 1, -1, -1):
        if parts[idx].lower() == "bin":
            parts[idx] = "obj"
            return Path(*parts)
    return None


def parse_native_stamp(stamp_path):
    """Parse MSBuild `ravia-native-asset.stamp` written by `Ravia.App.Native.targets`."""
    stamp_path = Path(stamp_path)
    if not stamp_path.is_file():
        return None
    try:
        raw = stamp_path.read_text(encoding="utf-8").strip()
    except OSError as exc:
        return {"problems": [f"Cannot read native asset stamp {stamp_path}: {exc}"]}
    parts = raw.split("|")
    if len(parts) < 5:
        return {"problems": [f"Malformed native asset stamp {stamp_path}: {raw!r}"]}
    mode, rid, config, raw_flavor, sw_token = (p.strip() for p in parts[:5])
    flavor_norm = raw_flavor.lower()
    if sw_token == "sw=true":
        sw_enabled = True
    elif sw_token == "sw=false":
        sw_enabled = False
    else:
        return {"problems": [f"Malformed software flag in native asset stamp {stamp_path}: {sw_token!r}"]}
    if mode == "ManagedOnly":
        stamp_flavor = "ManagedOnly"
    elif flavor_norm == "three":
        stamp_flavor = "three"
    elif not sw_enabled:
        stamp_flavor = "no-software"
    elif flavor_norm in ("", "default"):
        stamp_flavor = "default"
    else:
        stamp_flavor = "unknown"
    return {
        "mode": mode,
        "rid": rid,
        "configuration": config,
        "raw_flavor": flavor_norm,
        "sw": sw_enabled,
        "flavor": stamp_flavor,
        "problems": [],
    }


def read_native_symbols(lib_path):
    """Inspect exported and internal symbols of a native dynamic library via `nm`.

    Returns `(defined_exports: set[str], all_symbols_text: str, error: str | None)`.
    """
    nm = shutil.which("nm")
    if not nm:
        return set(), "", "Tool 'nm' is not available on PATH; cannot verify staged native library symbols"
    lib_p = Path(lib_path)
    exp_flag = "-gD" if lib_p.suffix == ".so" else "-g"
    exp_proc = subprocess.run([nm, exp_flag, str(lib_p)], capture_output=True, text=True, check=False)
    if exp_proc.returncode != 0 and exp_flag == "-gD":
        exp_proc = subprocess.run([nm, "-g", str(lib_p)], capture_output=True, text=True, check=False)
    if exp_proc.returncode != 0:
        detail = (exp_proc.stderr or exp_proc.stdout).strip().splitlines()
        return set(), "", f"nm {exp_flag} failed on {lib_p}: {detail[-1] if detail else exp_proc.returncode}"
    defined_exports = set()
    for line in exp_proc.stdout.splitlines():
        match = DEFINED_EXPORT_RE.match(line)
        if match:
            defined_exports.add(match.group(2))
    all_proc = subprocess.run([nm, str(lib_p)], capture_output=True, text=True, check=False)
    all_text = all_proc.stdout if (all_proc.returncode == 0 and all_proc.stdout.strip()) else exp_proc.stdout
    return defined_exports, all_text, None


def _find_staged_libraries(output_dir):
    output_dir = Path(output_dir)
    found = []
    for name in NATIVE_LIB_NAMES:
        direct = output_dir / name
        if direct.is_file():
            found.append(direct)
        runtimes = output_dir / "runtimes"
        if runtimes.is_dir():
            for candidate in sorted(runtimes.glob(f"*/native/{name}")):
                if candidate.is_file():
                    found.append(candidate)
    return sorted(found, key=lambda p: p.as_posix())


def _rel_or_str(path, repo_root):
    if path is None:
        return None
    p = Path(path)
    if repo_root is not None:
        try:
            return p.resolve().relative_to(Path(repo_root).resolve()).as_posix()
        except ValueError:
            pass
    return p.as_posix()


def inspect_output_dir(output_dir, obj_dir=None, repo_root=None, symbol_reader=None, expected_mode=None):
    """Inspect a suite's output directory and stamp to determine its actual native engine flavor."""
    output_dir = Path(output_dir)
    problems = []
    if not output_dir.is_dir():
        return {
            "flavor": "unknown",
            "mode": "unknown",
            "library": None,
            "sha256": None,
            "stamp_flavor": None,
            "verified_by": "missing-output-dir",
            "problems": [f"Test output directory does not exist: {output_dir}"],
        }

    obj_path = Path(obj_dir) if obj_dir is not None else _obj_dir_for_output(output_dir)
    stamp = parse_native_stamp(obj_path / "ravia-native-asset.stamp") if obj_path is not None else None
    if stamp and stamp.get("problems"):
        problems.extend(stamp["problems"])
        stamp = None

    libs = _find_staged_libraries(output_dir)
    if not libs:
        if stamp and stamp["mode"] == "ManagedOnly":
            if expected_mode and expected_mode != "ManagedOnly":
                problems.append(f"Observed native_mode 'ManagedOnly' != expected {expected_mode!r}")
            return {
                "flavor": "ManagedOnly",
                "mode": "ManagedOnly",
                "library": None,
                "sha256": None,
                "stamp_flavor": "ManagedOnly",
                "verified_by": "absent+stamp",
                "problems": problems,
            }
        if expected_mode and expected_mode not in ("none",):
            problems.append(f"No staged native library and no ManagedOnly stamp (expected native_mode {expected_mode!r})")
        return {
            "flavor": "none",
            "mode": "none",
            "library": None,
            "sha256": None,
            "stamp_flavor": stamp["flavor"] if stamp else None,
            "verified_by": "absent",
            "problems": problems,
        }

    digests = {lib: sha256_file(lib) for lib in libs}
    if len(set(digests.values())) > 1:
        names = ", ".join(_rel_or_str(lib, repo_root) for lib in libs)
        problems.append(f"Multiple distinct native libraries staged in {output_dir}: {names}")

    primary = libs[0]
    reader = symbol_reader or read_native_symbols
    defined_exports, all_text, sym_err = reader(primary)
    verified_by = "symbols"
    if sym_err:
        problems.append(sym_err)
        binary_flavor = "unknown"
    elif not (defined_exports & CORE_EXPORT_NAMES):
        problems.append(f"Staged native library {_rel_or_str(primary, repo_root)} does not export ravia_context_create")
        binary_flavor = "unknown"
    else:
        three_exported = any(sym.startswith(THREE_EXPORT_PREFIXES) for sym in defined_exports)
        has_software = bool(SOFTWARE_SYMBOL_RE.search(all_text))
        if three_exported and has_software:
            binary_flavor = "three"
            if stamp and stamp["sw"] is False:
                problems.append(
                    f"MSBuild stamp claims sw=false, but staged Three library {_rel_or_str(primary, repo_root)} "
                    "contains ravia_software symbols"
                )
        elif three_exported and not has_software:
            problems.append(
                f"Staged Three native library {_rel_or_str(primary, repo_root)} contains no ravia_software symbols "
                "(built with --no-default-features --features three?)"
            )
            binary_flavor = "unknown"
        elif has_software:
            binary_flavor = "default"
        elif stamp and stamp["sw"] is False:
            binary_flavor = "no-software"
            verified_by = "symbols+stamp"
        elif stamp and stamp["sw"] is True:
            problems.append(
                f"MSBuild stamp claims sw=true ({stamp['flavor']!r}), but staged native library "
                f"{_rel_or_str(primary, repo_root)} contains no ravia_software symbols (possible no-software substitution)"
            )
            binary_flavor = "no-software"
            verified_by = "symbols"
        else:
            problems.append(
                f"Cannot confirm default vs no-software flavor for {_rel_or_str(primary, repo_root)} "
                "(no software symbols found and no matching stamp)"
            )
            binary_flavor = "unknown"

        if stamp:
            if stamp["mode"] == "ManagedOnly":
                problems.append(
                    f"Native library {_rel_or_str(primary, repo_root)} is staged in a ManagedOnly output directory"
                )
            elif stamp["sw"] is False and has_software and not three_exported:
                problems.append(
                    f"MSBuild stamp claims sw=false (no-software), but {_rel_or_str(primary, repo_root)} "
                    "contains ravia_software symbols"
                )
            elif stamp["flavor"] in VALID_FLAVORS and binary_flavor in VALID_FLAVORS and stamp["flavor"] != binary_flavor:
                problems.append(
                    f"MSBuild stamp flavor {stamp['flavor']!r} disagrees with staged native library "
                    f"flavor {binary_flavor!r} ({_rel_or_str(primary, repo_root)})"
                )
            if expected_mode and stamp["mode"] != expected_mode:
                problems.append(
                    f"MSBuild stamp mode {stamp['mode']!r} != expected native_mode {expected_mode!r}"
                )
        elif expected_mode in ("Source", "Prebuilt", "ManagedOnly"):
            problems.append(
                f"Missing ravia-native-asset.stamp for {_rel_or_str(primary, repo_root)} "
                f"(cannot confirm expected native_mode {expected_mode!r})"
            )

    return {
        "flavor": binary_flavor,
        "mode": stamp["mode"] if stamp else "unknown",
        "library": _rel_or_str(primary, repo_root),
        "sha256": digests[primary],
        "stamp_flavor": stamp["flavor"] if stamp else None,
        "verified_by": verified_by,
        "problems": problems,
    }


def inspect_trx_files(trx_files, *, expected_assembly=None, expected_mode=None, repo_root=None, symbol_reader=None):
    """Shared TRX -> output-dir native flavor inspection used by runner, scheduler, and keep_results."""
    out_dirs = set()
    for tp in trx_files:
        try:
            for d in trx_output_dirs(tp, expected_assembly=expected_assembly, repo_root=repo_root):
                out_dirs.add(d)
        except (OSError, ET.ParseError, ValueError) as exc:
            return {
                "flavor": "unknown", "mode": "unknown", "library": None, "sha256": None,
                "stamp_flavor": None, "verified_by": "invalid-trx-paths",
                "problems": [str(exc)],
            }
    ordered = sorted(out_dirs, key=lambda p: p.as_posix())
    if len(ordered) == 1:
        return inspect_output_dir(
            ordered[0], repo_root=repo_root, symbol_reader=symbol_reader, expected_mode=expected_mode
        )
    if len(ordered) > 1:
        return {
            "flavor": "unknown", "mode": "unknown", "library": None, "sha256": None,
            "stamp_flavor": None, "verified_by": "ambiguous-trx-dirs",
            "problems": [f"TRX references multiple output directories: {[d.as_posix() for d in ordered]}"],
        }
    return {
        "flavor": "unknown", "mode": "unknown", "library": None, "sha256": None,
        "stamp_flavor": None, "verified_by": "missing-trx-storage",
        "problems": ["TRX lists no test assembly storage path for native flavor check"],
    }


def instrument_cargo_workspace_command(command, expected_flavor):
    """Inject machine-readable Cargo feature emission for workspace clippy/llvm-cov execution (H11).

    Preserves any leading `cleanup.py gate --` wrapper and `env ...` assignments verbatim.
    """
    cmd = [str(tok) for tok in (command or ())]
    if expected_flavor is None or not cmd:
        return cmd
    start = 0
    if len(cmd) >= 5 and cmd[0] == "python3" and "cleanup.py" in cmd[2] and "--" in cmd:
        start = cmd.index("--") + 1
    idx = start
    if idx < len(cmd) and cmd[idx] == "env":
        idx += 1
        while idx < len(cmd):
            tok = cmd[idx]
            if tok == "-u" and idx + 1 < len(cmd):
                idx += 2
            elif "=" in tok and not tok.startswith("-"):
                idx += 1
            elif tok.startswith("-"):
                idx += 1
            else:
                break
    if idx >= len(cmd) or cmd[idx] != "cargo" or idx + 1 >= len(cmd):
        return cmd
    sub = cmd[idx + 1]
    inner_tail = cmd[idx:]
    sep_rel = inner_tail.index("--") if "--" in inner_tail else len(inner_tail)
    insert_at = idx + sep_rel
    if sub == "clippy":
        if any(t == "--message-format" or t.startswith("--message-format=") for t in inner_tail[:sep_rel]):
            return cmd
        return [*cmd[:insert_at], "--message-format=json-render-diagnostics", *cmd[insert_at:]]
    if sub == "llvm-cov":
        if any(t in ("-vv", "-vvv") for t in inner_tail[:sep_rel]):
            return cmd
        return [*cmd[:insert_at], "-vv", *cmd[insert_at:]]
    return cmd


def _parse_cargo_resolved_features(log_text):
    """Extract resolved features, artifact paths, and compiled `--test` binary metadata per `ravia_*` crate (H11/H25)."""
    resolved = {}
    artifact_paths = {}
    test_bin_artifacts = {}
    for raw in (log_text or "").splitlines():
        s = raw.strip()
        if s.startswith("{") and '"compiler-artifact"' in s:
            try:
                obj = json.loads(s)
            except ValueError:
                obj = None
            if isinstance(obj, dict) and obj.get("reason") == "compiler-artifact":
                tgt = obj.get("target") or {}
                kinds = set(tgt.get("kind") or ())
                if "custom-build" not in kinds:
                    cname = str(tgt.get("name") or "").replace("-", "_")
                    if cname.startswith("ravia_"):
                        feats = {str(f).strip().lower() for f in (obj.get("features") or ()) if str(f).strip()}
                        resolved.setdefault(cname, set()).update(feats)
                        fnames = [fn.strip() for fn in (obj.get("filenames") or ()) if isinstance(fn, str) and fn.strip()]
                        artifact_paths.setdefault(cname, []).extend(fnames)
                        if (obj.get("profile") or {}).get("test"):
                            cand = obj.get("executable") or (fnames[0] if fnames else None)
                            if isinstance(cand, str) and cand.strip():
                                norm_cand = cand.strip().replace("\\", "/")
                                m_bin = re.search(rf"(?:^|/)({re.escape(cname)}-([0-9a-f]{{8,}})(?:\.exe)?)$", norm_cand)
                                if m_bin:
                                    out_dir = norm_cand.rsplit("/", 1)[0] if "/" in norm_cand else ""
                                    test_bin_artifacts[(cname, m_bin.group(2))] = {
                                        "features": set(feats),
                                        "out_dir": out_dir,
                                        "executable": norm_cand,
                                    }
                continue
        if "--crate-name" in raw:
            cm = CARGO_VERBOSE_CRATE_RE.search(raw)
            if cm:
                cname = cm.group(1).replace("-", "_")
                if cname.startswith("ravia_"):
                    feats = {m.group(1).strip().lower() for m in CARGO_VERBOSE_CFG_FEATURE_RE.finditer(raw)}
                    resolved.setdefault(cname, set()).update(feats)
                    om = CARGO_VERBOSE_OUTDIR_RE.search(raw)
                    out_dir = om.group(1).replace("\\", "/").rstrip("/") if om else ""
                    if out_dir:
                        artifact_paths.setdefault(cname, []).append(out_dir)
                    if " --test " in f" {raw} ":
                        em = CARGO_VERBOSE_EXTRA_FILENAME_RE.search(raw)
                        if em:
                            test_bin_artifacts[(cname, em.group(1))] = {
                                "features": set(feats),
                                "out_dir": out_dir,
                                "executable": f"{out_dir}/{cname}-{em.group(1)}" if out_dir else "",
                            }
    return resolved, artifact_paths, test_bin_artifacts


def _resolve_cargo_exe_path(raw_path, cwd=None):
    """Resolve `raw_path` against `cwd` (POSIX normalized) without touching the filesystem (H25)."""
    norm = str(raw_path or "").replace("\\", "/").strip()
    if not norm:
        return ""
    base = str(Path(cwd).resolve() if cwd is not None else Path.cwd().resolve()).replace("\\", "/")
    if norm.startswith("/") or (len(norm) >= 2 and norm[1] == ":"):
        return os.path.normpath(norm).replace("\\", "/")
    return os.path.normpath(f"{base}/{norm}").replace("\\", "/")


def _bin_matches_artifact(bin_path, art, crate_name, suffix, cwd=None):
    """True iff `bin_path` resolves to the exact compiled test executable `{out_dir}/{crate}-{suffix}[.exe]` (H25)."""
    norm_bin = str(bin_path or "").replace("\\", "/").strip()
    basename = norm_bin.rsplit("/", 1)[-1]
    if basename not in (f"{crate_name}-{suffix}", f"{crate_name}-{suffix}.exe"):
        return False
    expected_exe = art.get("executable") or (f"{art['out_dir']}/{crate_name}-{suffix}" if art.get("out_dir") else "")
    if not expected_exe:
        return False
    res_bin = _resolve_cargo_exe_path(norm_bin, cwd=cwd)
    res_exp = _resolve_cargo_exe_path(expected_exe, cwd=cwd)
    if res_bin == res_exp:
        return True
    if not res_exp.endswith(".exe") and res_bin == f"{res_exp}.exe":
        return True
    return False


def verify_cargo_workspace_command(command, log_text, expected_flavor, expected_features=(), *, cwd=None):
    """Verify native flavor and resolved per-crate features for workspace Cargo checks (H11)."""
    cmd = list(command or ())
    if len(cmd) >= 5 and cmd[0] == "python3" and "cleanup.py" in cmd[2] and "--" in cmd:
        cmd = cmd[cmd.index("--") + 1:]
    env_vars = {}
    idx = 0
    if cmd[:1] == ["env"]:
        idx = 1
        while idx < len(cmd):
            tok = cmd[idx]
            if tok == "-u" and idx + 1 < len(cmd):
                idx += 2
            elif "=" in tok and not tok.startswith("-"):
                k, v = tok.split("=", 1)
                env_vars[k] = v
                idx += 1
            elif tok.startswith("-"):
                idx += 1
            else:
                break
    inner = cmd[idx:]
    problems = []
    if not inner or inner[0] != "cargo":
        return {
            "flavor": "unknown", "features": [], "verified_by": "cargo-workspace",
            "problems": [f"Expected cargo workspace command for flavor {expected_flavor!r}, got {inner[:2]!r}"],
        }
    no_default = "--no-default-features" in inner
    is_workspace = "--workspace" in inner
    packages = []
    parsed_features = []
    i = 1
    while i < len(inner):
        tok = inner[i]
        if tok in ("-F", "--features") and i + 1 < len(inner):
            parsed_features.extend(f for f in re.split(r"[,\s]+", inner[i + 1]) if f)
            i += 2
            continue
        if tok.startswith("--features="):
            parsed_features.extend(f for f in re.split(r"[,\s]+", tok.split("=", 1)[1]) if f)
        elif tok in ("-p", "--package") and i + 1 < len(inner):
            packages.append(inner[i + 1])
            i += 2
            continue
        elif tok.startswith("--package="):
            packages.append(tok.split("=", 1)[1])
        i += 1
    feat_lower = {f.lower() for f in parsed_features}
    pkg_set = set(packages)
    has_three = any(f == "three" or f.endswith("/three") for f in feat_lower)
    if no_default and not has_three:
        observed = "no-software"
    elif has_three and not no_default:
        observed = "three"
    elif has_three and no_default:
        observed = "unknown"
        problems.append("Cargo workspace command mixes --no-default-features with three feature")
    else:
        observed = "default"

    exp_feats = {str(f).strip().lower() for f in (expected_features or ()) if str(f).strip()}
    if "no-default-features" in exp_feats or "no-software" in exp_feats or expected_flavor == "no-software":
        if not no_default:
            problems.append("Cargo no-software check is missing --no-default-features")
        if "ravia_software" in pkg_set:
            problems.append("Cargo no-software check must not select -p ravia_software")
    if "default" in exp_feats and no_default:
        problems.append("Cargo check declares default features but passed --no-default-features")
    if "three" in exp_feats or expected_flavor == "three":
        if no_default:
            problems.append("Cargo three check must not pass --no-default-features")
        if is_workspace or not pkg_set or "ravia_native" in pkg_set:
            single_native = (not is_workspace and pkg_set == {"ravia_native"})
            if "ravia_native/three" not in feat_lower and not (single_native and "three" in feat_lower):
                problems.append("Cargo three check is missing required package feature 'ravia_native/three'")
        if is_workspace or not pkg_set or "ravia_gpu" in pkg_set:
            single_gpu = (not is_workspace and pkg_set == {"ravia_gpu"})
            if "ravia_gpu/three" not in feat_lower and not (single_gpu and "three" in feat_lower):
                problems.append("Cargo three check is missing required package feature 'ravia_gpu/three'")
        if not has_three:
            problems.append("Cargo three check is missing 'three' feature flag")
    elif expected_flavor == "default" and has_three:
        problems.append(f"Cargo default check unexpectedly enabled three features: {sorted(feat_lower)}")

    target_dir = env_vars.get("CARGO_TARGET_DIR", "")
    if expected_flavor == "three" and target_dir and "three" not in target_dir:
        problems.append(f"Cargo three check used non-three CARGO_TARGET_DIR={target_dir!r}")
    if expected_flavor == "no-software" and target_dir and "no-software" not in target_dir:
        problems.append(f"Cargo no-software check used unexpected CARGO_TARGET_DIR={target_dir!r}")
    if expected_flavor == "default" and target_dir and ("three" in target_dir or "no-software" in target_dir):
        problems.append(f"Cargo default check used non-default CARGO_TARGET_DIR={target_dir!r}")

    text = log_text or ""
    resolved, artifact_paths, test_bin_artifacts = _parse_cargo_resolved_features(text)
    executed_bins = []
    for m in CARGO_RUNNING_BIN_PATH_RE.finditer(text):
        if m.group(1) is not None:
            executed_bins.append((m.group(2), m.group(1), m.group(3)))
        else:
            executed_bins.append((m.group(5), m.group(4), m.group(6)))
    bins_by_crate = {}
    for crate_name, bin_path, bin_hash in executed_bins:
        bins_by_crate.setdefault(crate_name, []).append((bin_path, bin_hash))

    required_crates = set()
    if is_workspace or not pkg_set or "ravia_native" in pkg_set:
        required_crates.add("ravia_native")
    if is_workspace or not pkg_set or "ravia_gpu" in pkg_set:
        required_crates.add("ravia_gpu")
    if (expected_flavor == "three" or observed == "three") and (
        is_workspace or not pkg_set or "ravia_three" in pkg_set or "ravia_native" in pkg_set
    ):
        required_crates.add("ravia_three")

    if not resolved:
        problems.append(
            "Cargo workspace check log contains no resolved per-crate feature evidence "
            "(expected compiler-artifact JSON or verbose --crate-name rustc lines)"
        )
    else:
        for req in sorted(required_crates):
            if req not in resolved:
                problems.append(f"Cargo workspace check log lacks resolved feature evidence for '{req}'")

    is_llvm_cov = "llvm-cov" in inner
    require_sw = ("default" in exp_feats or not exp_feats)
    if expected_flavor == "three" or observed == "three":
        if "ravia_native" in resolved:
            if "three" not in resolved["ravia_native"]:
                problems.append("Observed ravia_native build did not resolve feature 'three'")
            if require_sw and "software-renderer" not in resolved["ravia_native"]:
                problems.append("Observed ravia_native three build did not resolve feature 'software-renderer'")
        if "ravia_gpu" in resolved and "three" not in resolved["ravia_gpu"]:
            problems.append("Observed ravia_gpu build did not resolve feature 'three'")
        if "three" in target_dir:
            for req in sorted(c for c in ("ravia_native", "ravia_gpu") if c in resolved):
                req_paths = artifact_paths.get(req, ())
                if not req_paths or not all(THREE_TARGET_PATH_RE.search(p) for p in req_paths):
                    problems.append(
                        f"Observed '{req}' build artifacts were not placed exclusively under a three target dir"
                    )
        if is_llvm_cov:
            for cov_crate in sorted(c for c in ("ravia_native", "ravia_gpu") if c in required_crates):
                entries = bins_by_crate.get(cov_crate, ())
                if not entries:
                    problems.append(
                        f"Cargo llvm-cov three check lacks test execution for '{cov_crate}' under a three target dir"
                    )
                    continue
                for p, h in entries:
                    if not THREE_TARGET_PATH_RE.search(p):
                        problems.append(
                            f"Cargo llvm-cov three check executed '{cov_crate}' outside a three target dir ({p})"
                        )
                    art = test_bin_artifacts.get((cov_crate, h))
                    if art is None:
                        problems.append(
                            f"Executed '{cov_crate}' test binary ({p}) lacks matching compiled --test artifact evidence for suffix '-{h}'"
                        )
                        continue
                    if not _bin_matches_artifact(p, art, cov_crate, h, cwd=cwd):
                        problems.append(
                            f"Executed '{cov_crate}' test binary ({p}) does not match compiled artifact ({art.get('executable') or art['out_dir']})"
                        )
                    bfeats = art["features"]
                    if "three" not in bfeats:
                        problems.append(
                            f"Executed '{cov_crate}' test binary ({p}) was compiled without feature 'three'"
                        )
                    if cov_crate == "ravia_native" and require_sw and "software-renderer" not in bfeats:
                        problems.append(
                            f"Executed 'ravia_native' three test binary ({p}) was compiled without feature 'software-renderer'"
                        )
            for crate_name, entries in sorted(bins_by_crate.items()):
                if crate_name in ("ravia_native", "ravia_gpu"):
                    continue
                for p, h in entries:
                    if not THREE_TARGET_PATH_RE.search(p):
                        problems.append(
                            f"Cargo llvm-cov three check executed '{crate_name}' outside a three target dir ({p})"
                        )
                    if crate_name in required_crates:
                        art = test_bin_artifacts.get((crate_name, h))
                        if art is None:
                            problems.append(
                                f"Executed '{crate_name}' test binary ({p}) lacks matching compiled --test artifact evidence for suffix '-{h}'"
                            )
                        elif not _bin_matches_artifact(p, art, crate_name, h, cwd=cwd):
                            problems.append(
                                f"Executed '{crate_name}' test binary ({p}) does not match compiled artifact ({art.get('executable') or art['out_dir']})"
                            )
    elif expected_flavor == "default":
        if "ravia_native" in resolved:
            if "three" in resolved["ravia_native"]:
                problems.append("Observed ravia_native default build unexpectedly resolved feature 'three'")
            if "software-renderer" not in resolved["ravia_native"]:
                problems.append("Observed ravia_native default build did not resolve feature 'software-renderer'")
        if "ravia_gpu" in resolved and "three" in resolved["ravia_gpu"]:
            problems.append("Observed ravia_gpu default build unexpectedly resolved feature 'three'")
        for req in sorted(c for c in ("ravia_native", "ravia_gpu") if c in artifact_paths):
            for p in artifact_paths[req]:
                if THREE_TARGET_PATH_RE.search(p) or NOSW_TARGET_PATH_RE.search(p):
                    problems.append(f"Observed '{req}' default build artifact used non-default target dir ({p})")
        if is_llvm_cov:
            for cov_crate in sorted(c for c in ("ravia_native", "ravia_gpu") if c in required_crates):
                entries = bins_by_crate.get(cov_crate, ())
                if not entries:
                    problems.append(
                        f"Cargo llvm-cov default check lacks test execution for '{cov_crate}'"
                    )
                    continue
                for p, h in entries:
                    if THREE_TARGET_PATH_RE.search(p) or NOSW_TARGET_PATH_RE.search(p):
                        problems.append(
                            f"Cargo llvm-cov default check executed '{cov_crate}' under non-default target dir ({p})"
                        )
                    art = test_bin_artifacts.get((cov_crate, h))
                    if art is None:
                        problems.append(
                            f"Executed '{cov_crate}' default test binary ({p}) lacks matching compiled --test artifact evidence for suffix '-{h}'"
                        )
                        continue
                    if not _bin_matches_artifact(p, art, cov_crate, h, cwd=cwd):
                        problems.append(
                            f"Executed '{cov_crate}' default test binary ({p}) does not match compiled artifact ({art.get('executable') or art['out_dir']})"
                        )
                    bfeats = art["features"]
                    if "three" in bfeats:
                        problems.append(
                            f"Executed '{cov_crate}' default test binary ({p}) unexpectedly enabled feature 'three'"
                        )
                    if cov_crate == "ravia_native" and "software-renderer" not in bfeats:
                        problems.append(
                            f"Executed 'ravia_native' default test binary ({p}) was compiled without feature 'software-renderer'"
                        )
            for crate_name, entries in sorted(bins_by_crate.items()):
                if crate_name in ("ravia_native", "ravia_gpu"):
                    continue
                for p, _h in entries:
                    if THREE_TARGET_PATH_RE.search(p) or NOSW_TARGET_PATH_RE.search(p):
                        problems.append(
                            f"Cargo llvm-cov default check executed '{crate_name}' under non-default target dir ({p})"
                        )
    elif expected_flavor == "no-software":
        if "ravia_software" in resolved or "ravia_software" in bins_by_crate or CARGO_SOFTWARE_LOG_RE.search(text):
            problems.append("Cargo no-software log compiled or tested ravia_software")
        if "ravia_native" in resolved:
            for bad_feat in ("software-renderer", "default", "three"):
                if bad_feat in resolved["ravia_native"]:
                    problems.append(f"Observed ravia_native no-software build unexpectedly resolved feature {bad_feat!r}")
        if "ravia_gpu" in resolved and "three" in resolved["ravia_gpu"]:
            problems.append("Observed ravia_gpu no-software build unexpectedly resolved feature 'three'")
        if "no-software" in target_dir:
            for req in sorted(c for c in ("ravia_native", "ravia_gpu") if c in resolved):
                req_paths = artifact_paths.get(req, ())
                if not req_paths or not all(NOSW_TARGET_PATH_RE.search(p) for p in req_paths):
                    problems.append(
                        f"Observed '{req}' no-software build artifacts were not placed exclusively under a no-software target dir"
                    )

    if observed != expected_flavor:
        problems.append(f"Native flavor mismatch: Cargo workspace ran {observed!r}, expected {expected_flavor!r}")
    return {
        "flavor": observed,
        "features": parsed_features or (["no-default-features"] if no_default else ["default"]),
        "packages": packages,
        "resolved_features": {k: sorted(v) for k, v in sorted(resolved.items())},
        "target_dir": target_dir or None,
        "verified_by": "cargo-workspace",
        "problems": problems,
    }


def locate_suite_output_dir(root, suite, configuration="Debug", trx_path=None):
    """Locate the output directory of a built test suite from its TRX or `tests/<suite>/bin/<Config>/`."""
    root = Path(root).resolve()
    if trx_path is not None:
        try:
            dirs = trx_output_dirs(trx_path, expected_assembly=suite, repo_root=root)
        except (OSError, ET.ParseError, ValueError) as exc:
            return None, f"{suite}: {exc}"
        if len(dirs) == 1:
            return dirs[0], None
        if len(dirs) > 1:
            return None, f"{suite}: TRX references multiple assembly output directories: {[d.as_posix() for d in dirs]}"
        return None, f"{suite}: TRX lists no test assembly storage path"

    bin_cfg = root / "tests" / suite / "bin" / configuration
    if not bin_cfg.is_dir():
        return None, f"{suite}: build output directory missing ({bin_cfg.relative_to(root).as_posix()})"
    dll_name = f"{suite}.dll"
    matches = sorted({p.parent for p in bin_cfg.glob(f"*/{dll_name}") if p.is_file()}, key=lambda p: p.as_posix())
    if len(matches) == 1:
        return matches[0], None
    if len(matches) > 1:
        rels = [m.relative_to(root).as_posix() for m in matches]
        return None, f"{suite}: multiple target output directories contain {dll_name}: {rels}"
    if (bin_cfg / dll_name).is_file():
        return bin_cfg, None
    return None, f"{suite}: {dll_name} not found under {bin_cfg.relative_to(root).as_posix()}"


def inspect_suite(root, suite, configuration="Debug", trx_path=None, symbol_reader=None, expected_mode=None):
    """Inspect one test suite's staged native flavor."""
    output_dir, err = locate_suite_output_dir(root, suite, configuration=configuration, trx_path=trx_path)
    if err is not None:
        return {
            "flavor": "unknown",
            "mode": "unknown",
            "library": None,
            "sha256": None,
            "stamp_flavor": None,
            "verified_by": "missing-output-dir",
            "problems": [err],
        }
    return inspect_output_dir(
        output_dir, repo_root=root, symbol_reader=symbol_reader, expected_mode=expected_mode
    )


def verify_suite_flavors(observed_map, expected_map, suites, expected_modes=None):
    """Validate observed per-suite native flavor records against expected flavors and artifact identity.

    Returns a list of problem strings (empty means every suite matched with zero errors).
    """
    problems = []
    if not isinstance(observed_map, dict):
        return ["Missing native_flavors map in report"]
    suite_set = set(suites)
    modes = expected_modes or {}
    for suite in sorted(suite_set):
        expected = expected_map.get(suite)
        if expected not in VALID_FLAVORS:
            problems.append(f"{suite}: expected native flavor is invalid or undeclared ({expected!r})")
            continue
        record = observed_map.get(suite)
        if not isinstance(record, dict):
            problems.append(f"{suite}: missing native_flavor record in report (expected {expected!r})")
            continue
        raw_probs = record.get("problems")
        if isinstance(raw_probs, list):
            for sub_problem in raw_probs:
                problems.append(f"{suite}: {sub_problem}")
        elif raw_probs:
            problems.append(f"{suite}: invalid 'problems' field ({raw_probs!r})")
        observed = record.get("flavor")
        if observed != expected:
            problems.append(f"{suite}: native flavor {observed!r} != expected {expected!r}")
        verified_by = str(record.get("verified_by") or "")
        if expected in NATIVE_FLAVORS:
            if not verified_by.startswith("symbols"):
                problems.append(f"{suite}: native flavor record lacks symbol verification (verified_by={verified_by!r})")
            if not record.get("library"):
                problems.append(f"{suite}: native flavor record is missing staged library path")
            sha = record.get("sha256")
            if not isinstance(sha, str) or not HEX64_RE.fullmatch(sha):
                problems.append(f"{suite}: native flavor record is missing valid 64-hex sha256 ({sha!r})")
        elif expected == "ManagedOnly":
            if verified_by != "absent+stamp" or record.get("library") is not None or record.get("mode") != "ManagedOnly":
                problems.append(
                    f"{suite}: ManagedOnly flavor record lacks authentic absent+stamp proof "
                    f"(verified_by={verified_by!r}, mode={record.get('mode')!r}, library={record.get('library')!r})"
                )
        elif expected == "none":
            if verified_by not in ("absent", "absent+stamp") or record.get("library") is not None:
                problems.append(
                    f"{suite}: none flavor record must have no staged library (verified_by={verified_by!r})"
                )
        exp_mode = modes.get(suite)
        if exp_mode in ("Source", "Prebuilt", "ManagedOnly", "none") and record.get("mode") != exp_mode:
            problems.append(f"{suite}: native mode {record.get('mode')!r} != expected {exp_mode!r}")
    for extra in sorted(set(observed_map) - suite_set):
        problems.append(f"Unexpected native_flavor record for {extra}, which is not an expected suite")
    return problems
