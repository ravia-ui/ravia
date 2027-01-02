#!/usr/bin/env python3
"""Run the checks that a change needs and give one advisory result. Start it with Make.

Exit codes: 0 when every check passed, or when nothing applied and the text says so. 1 for a
failure. 2 when no plan could be made. 3 when files changed during the run. 4 when the change
needs full validation, which this never starts. Make itself reports any of them as exit 2.
"""

import argparse
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import re
import secrets
import shlex
import shutil
import signal
import subprocess
import sys
import tempfile
import time

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import changes
import choice
import native_flavor
import planner
import results
from choice import label

ROOT = Path(__file__).resolve().parents[2]
REPORTS = "artifacts/validation"
MODES = ("quick", "affected")
BUILT = re.compile(r"^\s+(\S+) -> /.+\.(?:dll|exe)\s*$", re.M)
# Everything else is dropped. Make, MSBuild and the test scripts read the environment, where a stray
# FILTER, SCENARIO or RunAnalyzers would quietly make a check smaller or weaker.
PASSED_ON = {
    "PATH", "HOME", "USER", "LOGNAME", "SHELL", "LANG", "TERM", "TMPDIR", "TMP", "TEMP", "SSH_AUTH_SOCK",
    "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY", "SSL_CERT_FILE", "SSL_CERT_DIR", "NODE_EXTRA_CA_CERTS",
    "DOTNET_ROOT", "DOTNET_HOST_PATH", "DOTNET_CLI_HOME", "DOTNET_NOLOGO", "DOTNET_CLI_TELEMETRY_OPTOUT",
    "MSBUILDDISABLENODEREUSE", "NUGET_PACKAGES", "NUGET_SCRATCH", "NUGET_HTTP_CACHE_PATH", "CARGO_HOME",
    "RUSTUP_HOME", "RUSTC_WRAPPER", "CARGO_BUILD_RUSTC_WRAPPER", "DEVELOPER_DIR", "MACOSX_DEPLOYMENT_TARGET",
    "JAVA_HOME", "ANDROID_HOME", "ANDROID_SDK_ROOT", "ANDROID_NDK_HOME", "ANDROID_NDK_ROOT", "GRADLE_USER_HOME",
    "PNPM_HOME", "COREPACK_HOME", "RAVIA_RUN_ID", "RAVIA_RUN_SHARED", "RAVIA_RUN_TMP", "RAVIA_RUN_EXTERNAL", "RAVIA_TOOLS_DIR",
    "RAVIA_DEV_CACHE_BYPASS",
    "RAVIA_CHROMIUM_PATH", "MAPLIBRE_NATIVE_C_DIR", "SCCACHE_DIR", "SCCACHE_CACHE_SIZE",
    "RAVIA_NUGET_VERIFY_WORKERS", "RAVIA_ANDROID_VERIFY_WORKERS", "RAVIA_AOT_WORKERS", "BASELINE_WORKERS",
    "XDG_CONFIG_HOME", "XDG_CACHE_HOME", "XDG_DATA_HOME",
    "XDG_STATE_HOME",
    # Windows
    "SYSTEMROOT", "WINDIR", "COMSPEC", "PATHEXT", "OS", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "PROGRAMDATA",
    "PROGRAMFILES", "PROGRAMFILES(X86)", "PROCESSOR_ARCHITECTURE", "NUMBER_OF_PROCESSORS"}
PROGRAMS = {"bash": "bash", "cargo": "cargo", "cargo-llvm-cov": "cargo-llvm-cov", "clippy": "cargo-clippy",
            "git": "git", "nm": "nm", "node": "node", "npm": "npm", "pnpm": "pnpm", "python3": "python3",
            "rustfmt": "rustfmt"}
WORKLOADS = ("maui-mobile", "wasm-tools")


class Interrupted(BaseException):
    def __init__(self, number):
        super().__init__(number)
        self.number = number


def show(data):
    """Nobody may be reading any more, for example after `| head`. The report still has to be written."""
    try:
        sys.stdout.buffer.write(data)
        sys.stdout.flush()
    except (OSError, ValueError):
        sys.stdout = open(os.devnull, "w", encoding="utf-8")


def say(text=""):
    show(b"".join(planner.clean(line).encode() + b"\n" for line in text.split("\n")))


# Executing


def clean_env(env):
    return {key: value for key, value in env.items() if key.upper() in PASSED_ON or key.startswith("LC_")}


def direct_command(command):
    """The runner already owns the cleanup run, and a second one would stop."""
    size = len(planner.RUNNER)
    return command[size + 2:] if command[:size] == planner.RUNNER and command[size + 1:size + 2] == ["--"] \
        else command


def answers(command, root):
    try:
        return subprocess.run(command, cwd=root, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                              text=True, timeout=60)
    except (OSError, subprocess.TimeoutExpired):
        return None


def has_tool(name, root):
    """True or False, or None for a tool this cannot look for."""
    if "/" in name:
        return (root / name).exists()
    if name in PROGRAMS:
        return shutil.which(PROGRAMS[name]) is not None
    if name == "dotnet":  # Fails when the SDK of global.json is missing.
        found = answers(["dotnet", "--version"], root)
        return found is not None and found.returncode == 0
    if name == "java":  # macOS has a java command even without a Java. Make falls back to Rider's.
        found = answers(["java", "-version"], root)
        return bool(os.environ.get("JAVA_HOME")) or found is not None and found.returncode == 0 \
            or Path("/Applications/Rider.app/Contents/jbr/Contents/Home").is_dir()
    if name == "uniffi-bindgen-cs":
        found = answers(["bash", "tools/install-uniffi-bindgen-cs.sh", "--print-path"], root)
        return found is not None and found.returncode == 0 and Path(found.stdout.strip()).is_file()
    if name == "docfx":
        return "docfx" in (root / "dotnet-tools.json").read_text(encoding="utf-8")
    if name in WORKLOADS:
        found = answers(["dotnet", "workload", "list"], root)
        return found is not None and re.search(rf"^{name}\s", found.stdout, re.M) is not None
    if name == "Chromium":
        # The same places as tools/web-e2e/lib/browser-launcher.mjs.
        if chosen := os.environ.get("RAVIA_CHROMIUM_PATH", "").strip():
            return Path(chosen).exists()
        caches = (Path.home() / "Library/Caches/ms-playwright", Path.home() / ".cache/ms-playwright")
        return any(any(cache.glob("chromium-*")) for cache in caches) or any(map(os.path.exists, (
            "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", "/usr/bin/chromium",
            "/usr/bin/chromium-browser", "/usr/bin/google-chrome")))
    return None


def missing_tools(items, root):
    users = {}
    for item in items:
        for name in item["tools"]:
            users.setdefault(name, []).append(label(item))
    problems = []
    for name, needed in sorted(users.items()):
        found = has_tool(name, root)
        if not found:
            problems.append(f"{name} {'is missing' if found is False else 'cannot be looked for'}, "
                            f"needed by {', '.join(needed)}")
    return problems


def stream(command, cwd, env, log):
    """Show the output while it is written. A file, because a build server can hold a pipe open."""
    with log.open("wb") as sink, log.open("rb") as source:
        try:
            process = subprocess.Popen(command, cwd=cwd, env=env, stdin=subprocess.DEVNULL,
                                       stdout=sink, stderr=subprocess.STDOUT)
        except OSError as exc:
            say(f"{command[0]}: {exc.strerror}")
            return 127
        try:
            while True:
                status = process.poll()
                if text := source.read():
                    show(text)
                if status is not None:
                    return status if status >= 0 else 128 - status
                time.sleep(0.1)
        except BaseException:
            process.terminate()
            raise


class Run:
    def __init__(self, root, mode, base, plan, manifest, scratch, execute=stream, run_id=None):
        self.root, self.mode, self.base = root, mode, base
        self.plan, self.manifest, self.scratch, self.execute = plan, manifest, scratch, execute
        self.run_id = run_id
        self.env = clean_env(os.environ)
        # Child checks spawned by runner never read/write the developer cache directly.
        self.env["RAVIA_DEV_CACHE_BYPASS"] = "1"
        self._dev_cache = self._init_quick_dev_cache(root, mode)
        self.done = {}    # label -> record
        self.stale = False
        self.error = None
        everything, self.why = plan["checks"], []
        if mode == "quick":
            picked = choice.quick(plan, manifest, root)
            everything, self.why, self.unchecked = [*picked.chosen.values()], picked.why, picked.unchecked
        else:
            self.unchecked = choice.uncompiled(plan, manifest, root)
        self.items = sorted(everything, key=choice.order)
        chosen = {label(item): item for item in self.items}
        self.left_out = [label(item) for item in plan["checks"] if label(item) not in chosen]
        self.left_out += [f"the rest of {label(item)}" for item in plan["checks"]
                          if chosen.get(label(item), item)["filter"] != item["filter"]]
        self.first = {name["check"]: {**manifest["checks"][name["check"]], "check": name["check"],
                                      "needed_by": name["needed_by"]} for name in plan["prerequisites"]
                      if chosen.keys() & set(name["needed_by"])}

    @staticmethod
    def _init_quick_dev_cache(root, mode):
        """Authorize deferred developer-cache hooks ONLY for `quick` with a valid cleanup.py run grant (W52-GAP-01)."""
        if mode != "quick" or os.name == "nt" or os.environ.get("RAVIA_DEV_CACHE_BYPASS") == "1":
            return None
        cleanup_run_id = os.environ.get("RAVIA_RUN_ID", "")
        grant = os.environ.get("RAVIA_DEV_CACHE_GRANT", "")
        scratch_dir = os.environ.get("RAVIA_DEV_CACHE_SCRATCH", "")
        staged_file = os.environ.get("RAVIA_DEV_CACHE_STAGED_FILE", "")
        if not cleanup_run_id or grant != f"{cleanup_run_id}:quick" or not scratch_dir or not staged_file:
            return None
        import cleanup
        if not cleanup.Workspace(root).inside(cleanup_run_id):
            return None
        try:
            max_bytes = int(os.environ.get("RAVIA_DEV_CACHE_MAX_BYTES", ""))
        except ValueError:
            return None
        if max_bytes <= 0:
            return None
        return {
            "cleanup_run_id": cleanup_run_id,
            "scratch_native": Path(scratch_dir),
            "staged_file": Path(staged_file),
            "max_bytes": max_bytes,
            "rid": os.environ.get("RAVIA_DEV_CACHE_RID") or cleanup._host_rid(),
            "recovered": False,
            "active_scope": None,
            "engine_prep": None,
            "engine_staged": False,
            "staged": [],
            "statuses": [],
            "seq": 0,
        }

    @staticmethod
    def _clear_scratch_contents(scratch_dir: Path):
        if not scratch_dir.is_dir():
            return
        for child in scratch_dir.iterdir():
            if child.is_dir() and not child.is_symlink():
                shutil.rmtree(child)
            else:
                child.unlink()

    def _switch_quick_dev_scope(self, scope):
        ctx = self._dev_cache
        if ctx is None:
            return
        prev = ctx["active_scope"]
        if prev is not None and prev != scope:
            self._clear_scratch_contents(ctx["scratch_native"])
            if prev == ("engine",):
                ctx["engine_prep"] = None
        ctx["active_scope"] = scope

    def _flush_quick_dev_cache(self):
        ctx = self._dev_cache
        if ctx is None or not ctx["statuses"]:
            return
        if "published" in ctx["statuses"]:
            status = "published"
        elif any(s in ("miss", "partial_hit") for s in ctx["statuses"]):
            status = "partial_hit" if "partial_hit" in ctx["statuses"] else "miss"
        elif "hit" in ctx["statuses"]:
            status = "hit"
        else:
            status = ctx["statuses"][-1]
        payload = {"used": True, "status": status, "staged": ctx["staged"]}
        ctx["staged_file"].write_text(json.dumps(payload, indent=2), encoding="utf-8")

    def _dev_cache_prepare_for_check(self, check_spec, command, source):
        ctx = self._dev_cache
        if ctx is None:
            return None
        import developer_cache
        native_mode = (check_spec.get("native_mode") or "").strip()
        config = (check_spec.get("configuration") or "").strip()
        if source == "trx" and native_mode == "Source" and config == "Debug":
            if any("RaviaNativeMode=Prebuilt" in arg or "RaviaNativeMode=ManagedOnly" in arg for arg in command):
                return None
            try:
                if not ctx["recovered"]:
                    developer_cache.recover(self.root)
                    ctx["recovered"] = True
                self._switch_quick_dev_scope(("engine",))
                if ctx["engine_prep"] is None:
                    prep = developer_cache.prepare_engine(
                        self.root, ctx["cleanup_run_id"], ctx["scratch_native"],
                        rid=ctx["rid"], profile="debug", env=self.env, max_bytes=ctx["max_bytes"],
                    )
                    if prep.get("schema_incompatible"):
                        say(f"[{self.mode}] dev-cache disabled ({prep.get('reason')}): run `make clean-dev-cache` to reset")
                    ctx["engine_prep"] = prep
                    ctx["statuses"].append("bypass" if prep.get("bypass") else ("hit" if prep.get("hit") else "miss"))
                    self._flush_quick_dev_cache()
                return ("engine", ctx["engine_prep"])
            except developer_cache.UnsafeStoreError:
                raise
            except Exception as exc:
                say(f"[{self.mode}] dev-cache prepare skipped (treating as miss): {exc}")
                self._clear_scratch_contents(ctx["scratch_native"])
                ctx["engine_prep"] = None
                ctx["active_scope"] = "other"
                return None
        if source == "cargo-package":
            unwrapped = results._unwrap_command(command)
            if unwrapped[:2] == ["make", "test-native-layer"]:
                crate, feats, no_def = "", (), False
                for tok in unwrapped[2:]:
                    if tok.startswith("CRATE="):
                        crate = tok.split("=", 1)[1].strip()
                    elif tok.startswith("FEATURES="):
                        feats = tuple(p for p in re.split(r"[,\s]+", tok.split("=", 1)[1].strip()) if p)
                    elif tok.startswith("NO_DEFAULT_FEATURES="):
                        no_def = tok.split("=", 1)[1].strip().lower() in ("1", "true", "yes")
                if crate:
                    try:
                        if not ctx["recovered"]:
                            developer_cache.recover(self.root)
                            ctx["recovered"] = True
                        self._switch_quick_dev_scope(("crate", crate, feats, no_def))
                        prep = developer_cache.prepare_crate(
                            self.root, ctx["cleanup_run_id"], ctx["scratch_native"],
                            crate=crate, profile="debug", features=feats, no_default_features=no_def,
                            env=self.env, max_bytes=ctx["max_bytes"],
                        )
                        if prep.get("schema_incompatible"):
                            say(f"[{self.mode}] dev-cache disabled ({prep.get('reason')}): run `make clean-dev-cache` to reset")
                        ctx["statuses"].append(
                            "bypass" if prep.get("bypass") else (prep.get("reason", "hit") if prep.get("hit") else "miss")
                        )
                        self._flush_quick_dev_cache()
                        return ("crate", prep)
                    except developer_cache.UnsafeStoreError:
                        raise
                    except Exception as exc:
                        say(f"[{self.mode}] dev-cache prepare skipped (treating as miss): {exc}")
                        self._clear_scratch_contents(ctx["scratch_native"])
                        ctx["engine_prep"] = None
                        ctx["active_scope"] = "other"
                        return None
        # Mark scratch dirty for any other native-building command so a subsequent crate/engine check clears it first.
        if source == "cargo-package" or results._unwrap_command(command)[:1] == ["cargo"] or native_mode == "Source":
            ctx["active_scope"] = "other"
        return None

    def _dev_cache_stage_for_check(self, prepared, passed):
        ctx = self._dev_cache
        if ctx is None or prepared is None or not passed:
            return
        import developer_cache
        kind, prep = prepared
        stage_id = ""
        try:
            if kind == "engine" and not ctx["engine_staged"]:
                stage_id = f"{ctx['cleanup_run_id']}-eng"
                staged = developer_cache.stage_engine(
                    self.root, stage_id, prep, ctx["scratch_native"], env=self.env, max_bytes=ctx["max_bytes"],
                )
                if staged is not None:
                    ctx["staged"].append(staged)
                    ctx["engine_staged"] = True
                    self._flush_quick_dev_cache()
            elif kind == "crate":
                stage_id = f"{ctx['cleanup_run_id']}-c{ctx['seq']}"
                ctx["seq"] += 1
                staged = developer_cache.stage_crate(
                    self.root, stage_id, prep, ctx["scratch_native"], env=self.env, max_bytes=ctx["max_bytes"],
                )
                if staged is not None:
                    ctx["staged"].append(staged)
                    self._flush_quick_dev_cache()
        except developer_cache.UnsafeStoreError:
            raise
        except Exception as exc:
            say(f"[{self.mode}] dev-cache stage skipped (preserving check result): {exc}")
            if stage_id:
                try:
                    developer_cache.abort_staging(self.root, stage_id, None)
                except Exception:
                    pass

    def needs(self, item):
        """Prerequisites, then checks whose result this one uses."""
        return [name for name, first in self.first.items() if label(item) in first["needed_by"]] + \
            [name for name in item["depends"] if name not in self.first]

    def unchanged(self):
        """Look between checks too, so that a late edit does not cost the whole run."""
        if not self.stale:
            self.stale = changes.collect(self.root, self.base).fingerprint != self.plan["source"]
        return not self.stale

    def all(self):
        known = {label(item): item for item in self.items}

        def visit(item):
            name = label(item)
            if name in self.done or self.stale:
                return
            failed = []
            for need in self.needs(item):
                source = self.first.get(need) or known.get(need)
                if source is not None:
                    visit(source)
                if self.done.get(need, {}).get("status") != "passed":
                    failed.append(need)
            if self.stale or not self.unchanged():
                return
            if failed:
                self.done[name] = {"check": name, "status": "blocked", "seconds": 0,
                                   "problems": [f"Not run, because {', '.join(failed)} did not pass"]}
                say(f"\n[{self.mode}] {name}: {self.done[name]['problems'][0]}")
                return
            self.done[name] = self.one(name, item)
        for item in self.items:
            visit(item)
        self.unchanged()

    def one(self, name, item):
        command = direct_command(item["command"])
        source = results.kind(command)
        folder = Path(tempfile.mkdtemp(prefix="check-", dir=self.scratch))
        check_spec = self.manifest["checks"][item["check"]]
        expected_flavor = native_flavor.expected_flavor_for_check(check_spec)
        if source == "trx":
            command = [*command, f"TEST_RESULTS={folder}"] if command[0] == "make" else \
                [*command, "--logger", "trx", "--results-directory", str(folder)]
        elif expected_flavor is not None and results._unwrap_command(command)[:1] == ["cargo"]:
            command = native_flavor.instrument_cargo_workspace_command(command, expected_flavor)
        say(f"\n[{self.mode}] {name}\n  {shlex.join(command)}")
        record = {"check": name, "command": command, "filter": item.get("filter"), "status": "failed",
                  "native_mode": item.get("native_mode"), "configuration": item.get("configuration"),
                  "expected_native_flavor": expected_flavor}
        self.done[name] = record  # Before it starts, so that an interrupted run still lists it.
        dev_prepared = self._dev_cache_prepare_for_check(check_spec, command, source)
        began, clock = time.time() - 1, time.monotonic()
        log = folder / "output.log"
        try:
            code = self.execute(command, self.root / item.get("cwd", "."), self.env, log)
        finally:
            record["seconds"] = round(time.monotonic() - clock, 2)
        text = log.read_text(encoding="utf-8", errors="replace") if log.is_file() else ""
        observed_flavor_record = None
        projects = check_spec["projects"]
        if source == "trx":
            evidence = results.read_trx(folder, began, configuration=item.get("configuration"),
                                        run_id=self.run_id)
            if expected_flavor is not None and evidence.reports:
                trx_files = sorted(folder.glob("*.trx"))
                expected_asm = Path(projects[0]).stem if len(projects) == 1 and projects[0].endswith(".csproj") else None
                observed_flavor_record = native_flavor.inspect_trx_files(
                    trx_files,
                    expected_assembly=expected_asm,
                    expected_mode=item.get("native_mode") or check_spec.get("native_mode"),
                    repo_root=self.root,
                )
                evidence.native_flavor = observed_flavor_record["flavor"]
                evidence.expected_native_flavor = expected_flavor
                evidence.problems.extend(observed_flavor_record.get("problems") or ())
                if expected_asm:
                    evidence.problems.extend(native_flavor.verify_suite_flavors(
                        {expected_asm: observed_flavor_record},
                        {expected_asm: expected_flavor},
                        [expected_asm],
                        expected_modes={expected_asm: item.get("native_mode") or check_spec.get("native_mode")},
                    ))
        elif source == "cargo-package":
            crate, features, target = results.extract_cargo_expectation(command, item)
            unwrapped = results._unwrap_command(command)
            evidence = results.read_cargo_package(
                text,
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
            evidence = results.read_log(source, text)
            if expected_flavor is not None and results._unwrap_command(command)[:1] == ["cargo"]:
                observed_flavor_record = native_flavor.verify_cargo_workspace_command(
                    command, text, expected_flavor, check_spec.get("features", ()),
                    cwd=self.root / item.get("cwd", "."),
                )
                evidence.native_flavor = observed_flavor_record["flavor"]
                evidence.expected_native_flavor = expected_flavor
                evidence.problems.extend(observed_flavor_record["problems"])
        problems = [f"Exit code {code}"] if code else []
        enforce_flavor = expected_flavor if (
            source in ("trx", "cargo-package")
            or (expected_flavor is not None and results._unwrap_command(command)[:1] == ["cargo"])
        ) else None
        problems += results.judge(
            evidence, projects, item.get("filter"), self.manifest["allowed_skips"],
            expected_flavor=enforce_flavor,
        )
        # Deduplicate identical problem lines (e.g., verify_suite_flavors + results.judge mismatch)
        problems = list(dict.fromkeys(problems))
        if item.get("filter") and source in ("trx", "cargo-package"):
            problems += results.check_executed_filter_bounds(evidence, expected_filter=item.get("filter"))
        planned = {Path(node).stem for node in item.get("builds", ())}
        record.update(exit=code, status="failed" if problems else "passed", problems=problems,
                      native_flavor=observed_flavor_record,
                      tests=evidence.report() if source != "exit code" else None,
                      unplanned_builds=sorted(set(BUILT.findall(text)) - planned) if planned else [])
        self._dev_cache_stage_for_check(dev_prepared, record["status"] == "passed")
        return record


# Reporting


def verdict(run):
    """The result and its exit code. Anything short of complete evidence is a failure."""
    expected = {label(item) for item in run.items}
    if run.stale:
        return "stale", 3
    if run.error or any(item["status"] != "passed" for item in run.done.values()) or expected - run.done.keys():
        return "failed", 1
    if run.unchecked:
        return "incomplete", 1
    return ("passed", 0) if expected else ("nothing verified", 0)


def summary(run, result):
    lines = ["", f"{run.mode}: {result.upper()}"]
    for item in run.done.values():
        tests = item.get("tests")
        lines.append(f"  {item['status']:8} {item['check']}  {item.get('seconds', 0):.1f} s"
                     + (f", {tests['executed']} tests" if tests else "")
                     + (", only selected cases" if item.get("filter") else ""))
        lines += [f"           {problem}" for problem in item.get("problems", ())[:20]]
        if len(item.get("problems", ())) > 20:
            lines.append(f"           and {len(item['problems']) - 20} more, see the report")
        for name, reason in sorted((tests or {}).get("skipped", {}).items()):
            if name in run.manifest["allowed_skips"]:
                lines.append(f"           allowed skip: {name}. {run.manifest['allowed_skips'][name]}")
    missing = [label(item) for item in run.items if label(item) not in run.done]
    if missing:
        lines.append("  Not run: " + ", ".join(missing))
    if run.stale:
        lines.append("  Files or commits changed during the run, so it proves nothing. Run it again.")
    if run.error:
        lines.append(f"  The run stopped: {run.error}")
    if run.unchecked:
        lines.append("  Nothing here compiles or tests these changed files: " + ", ".join(run.unchecked))
        lines.append("  Run make affected." if run.mode == "quick" else
                     "  Check them by hand. The plan knows no command for them.")
    if run.mode == "quick" and not any(item.get("tests") for item in run.done.values()):
        lines.append("  No tests ran.")
    if run.left_out:
        lines.append("  Left out, run by make affected: " + ", ".join(run.left_out))
    return lines


def status_prefix(plan):
    return planner.baseline_status_note(plan.get("baseline", {}))


def closing(plan):
    owed = sorted({label(item) for item in plan["integration_extras"]})
    return (status_prefix(plan) + " Integration checks still owed: "
            + (", ".join(owed) if owed else "none beyond those gates"))


def refuse_full(plan):
    commands = [shlex.join(item["command"]) for item in [*plan["checks"], *plan["integration_extras"]]]
    return ["", "This change needs full validation, so nothing was run.",
            *(f"  why: {item['reason']}" for item in plan["escalations"]),
            "Run these instead:", *(f"  {command}" for command in dict.fromkeys(commands))]


def owned(root):
    """Whether something will delete the Rust output of this run."""
    if os.name == "nt" or os.environ.get("RAVIA_RUN_EXTERNAL") == str(root):
        return True
    import cleanup  # Needs a Unix system.
    return cleanup.Workspace(root).inside(os.environ.get("RAVIA_RUN_ID"))


def write(root, report):
    folder = root / REPORTS
    folder.mkdir(parents=True, exist_ok=True)
    path = folder / f"{report['id']}.json"
    path.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    return path.relative_to(root)


def start(root, mode, base=None, execute=stream, *, schedule=False, workers=2):
    clock = time.monotonic()
    now = datetime.now(timezone.utc)
    report = {"schema_version": 1, "id": f"{now:%Y%m%dT%H%M%SZ}-{secrets.token_hex(3)}", "mode": mode,
              "advisory": True, "started": now.isoformat(), "load": os.getloadavg()[0]
              if hasattr(os, "getloadavg") else None,
              # Cleanup ends after this file is written. Its own report has the same ID.
              "cleanup_run": os.environ.get("RAVIA_RUN_ID")}
    try:
        plan = planner.plan(root, base)
        manifest = planner.load_manifest(root)
    except (planner.ManifestError, changes.GitError, OSError) as exc:
        say(f"No plan: {exc}. {planner.FALLBACK}")
        return 2
    report.update(
        advisory=not bool(plan.get("baseline", {}).get("verified_sha")),
        planning_seconds=round(time.monotonic() - clock, 2),
        plan=plan,
    )
    run = None

    def finish(result, code, lines):
        report.update(result=result, exit=code, seconds=round(time.monotonic() - clock, 2),
                      checks=list(run.done.values()) if run else [],
                      left_out=run.left_out if run else [], choices=run.why if run else [],
                      unchecked=run.unchecked if run else [],
                      outstanding=sorted({label(item) for item in plan["integration_extras"]}))
        path = write(root, report)
        for line in [*lines, f"Report: {path}"]:
            say(line)
        say(closing(plan) if plan["mode"] == "affected" else status_prefix(plan))
        return code

    if plan["stale"]:
        return finish("stale", 3, ["Files kept changing while the plan was made, so nothing was run. "
                                    f"Run make {mode} again when they are settled."])
    if plan["mode"] == "full":
        return finish("full validation needed", 4, refuse_full(plan))
    if plan["mode"] == "none":
        return finish("nothing verified", 0, ["No changes since the baseline. Nothing was verified."])
    with tempfile.TemporaryDirectory(prefix="ravia-checks-") as scratch:
        run = Run(root, mode, base, plan, manifest, scratch, execute, run_id=report["id"])
        missing = missing_tools([*run.first.values(), *run.items], root)
        if missing:
            return finish("failed", 1, ["Nothing was run, because tools are missing.",
                                        *(f"  {problem}" for problem in missing),
                                        f"Install them and run make {mode} again, or run make ci."])
        if not run.items and not run.unchecked:
            return finish("nothing verified", 0, ["No task check applies. Nothing was verified."])
        if not owned(root):
            return finish("failed", 1, [f"Nothing was run. Start this with `make {mode}`, which removes "
                                        "the Rust output afterwards."])
        origin = plan["baseline"]
        for line in [f"{len(plan['changed'])} changed files since {(origin['sha'] or 'none')[:12]} ({origin['source']})",
                     *(f"Chose {reason}" for reason in run.why),
                     f"Runs: {', '.join(label(item) for item in run.items) or 'nothing'}"]:
            say(f"[{mode}] {line}")
        if schedule:
            import live_schedule
            try:
                dag = live_schedule.plan_to_jobs(root, plan, manifest, mode=mode)
                if not dag and not run.unchecked:
                    return finish("nothing verified", 0, ["No schedulable checks applied. Nothing was verified."])
                limits = live_schedule._default_limits(workers=workers)
                proven = () if workers == 1 else live_schedule.DEFAULT_PROVEN
                sched_report = live_schedule.submit_jobs(root, dag, limits=limits, proven=proven) if dag else {
                    "outcome": "passed", "problems": [], "jobs": {}, "wall_seconds": 0.0,
                }
                live_schedule.verify_scheduled_results(sched_report, run.items, manifest=manifest)
                report["schedule"] = live_schedule.serialize_report(sched_report)
                # Populate run.done (including tests counts) and judge through unchanged() + verdict() (M3/L11).
                jobs_by_id = sched_report.get("jobs", {})
                for item in run.items:
                    name = label(item)
                    subject = item.get("subject") or ""
                    alt_jid = f"{item['check']}:{Path(subject).stem}" if subject else item["check"]
                    rec = jobs_by_id.get(item["check"]) or jobs_by_id.get(alt_jid)
                    if rec is None:
                        run.done[name] = {
                            "check": name, "command": direct_command(item["command"]), "filter": item.get("filter"),
                            "status": "failed", "seconds": 0.0,
                            "problems": sched_report.get("problems") or ["Scheduled job did not run"],
                        }
                        continue
                    began = rec.get("began")
                    ended = rec.get("ended")
                    secs = round(ended - began, 2) if (began is not None and ended is not None) else 0.0
                    status = rec.get("status", "failed")
                    if status in ("invalid", "not run"):
                        status = "failed"
                    tests_info = rec.get("tests")
                    if tests_info is None and rec.get("cases"):
                        count = sum(rec["cases"].values())
                        tests_info = {"source": "trx", "executed": count, "failed": 0, "skipped": {}}
                    run.done[name] = {
                        "check": name, "command": direct_command(item["command"]), "filter": item.get("filter"),
                        "status": status, "seconds": secs, "exit": rec.get("exit"),
                        "tests": tests_info,
                        "expected_native_flavor": rec.get("expected_native_flavor"),
                        "native_flavor": rec.get("native_flavor"),
                        "problems": list(rec.get("problems") or ()),
                    }
                if sched_report.get("outcome") == "stale":
                    run.stale = True
                elif sched_report.get("outcome") not in ("passed", None) and not any(
                    d["status"] != "passed" for d in run.done.values()
                ):
                    run.error = "; ".join(sched_report.get("problems") or [f"Scheduler ended as {sched_report.get('outcome')}"])
                run.unchanged()
            except Interrupted as exc:
                for item in run.done.values():
                    if "exit" not in item and item["status"] == "failed":
                        item["problems"] = ["Interrupted"]
                return finish("interrupted", 128 + exc.number, summary(run, "interrupted"))
            except (changes.GitError, OSError) as exc:
                run.error = str(exc) or repr(exc)
            result, code = verdict(run)
            return finish(result, code, summary(run, result))
        try:
            run.all()
        except Interrupted as exc:
            for item in run.done.values():
                if "exit" not in item and item["status"] == "failed":
                    item["problems"] = ["Interrupted"]
            return finish("interrupted", 128 + exc.number, summary(run, "interrupted"))
        except Exception as exc:
            import developer_cache
            if isinstance(exc, (changes.GitError, OSError, developer_cache.UnsafeStoreError)):
                run.error = str(exc) or repr(exc)
            else:
                raise
        result, code = verdict(run)
        return finish(result, code, summary(run, result))


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("mode", choices=MODES)
    parser.add_argument("--base", help="commit to compare with, instead of the default baseline")
    parser.add_argument("--schedule", action="store_true",
                        help="opt-in: execute checks via the Step 1.5 bounded scheduler (default remains sequential)")
    parser.add_argument("--workers", type=int, default=2,
                        help="max concurrent workers when --schedule is set (default: 2)")
    args = parser.parse_args(argv)

    def interrupt(number, _):
        for each in (signal.SIGINT, signal.SIGTERM):  # A second one must not cut the report short.
            signal.signal(each, signal.SIG_IGN)
        raise Interrupted(number)
    for number in (signal.SIGINT, signal.SIGTERM):
        signal.signal(number, interrupt)
    try:
        return start(ROOT, args.mode, args.base, schedule=args.schedule, workers=args.workers)
    except Interrupted as exc:
        return 128 + exc.number


if __name__ == "__main__":
    sys.exit(main())
