"""Read what a check really executed. An exit code alone proves nothing about tests."""

from collections import Counter
from dataclasses import dataclass, field
from pathlib import Path
import re
import xml.etree.ElementTree as ET

import native_flavor

CARGO = re.compile(r"^test result: (ok|FAILED)\. (\d+) passed; (\d+) failed; (\d+) ignored(?:; (\d+) measured; (\d+) filtered out)?", re.M)
CARGO_ALL = re.compile(r"^test (\S+)(?: - .*)? \.\.\. (ok|FAILED|ignored)(?:\s*\(.*\))?$", re.M)
CARGO_RUNNING_BIN = re.compile(r"^\s*Running\s+(?:(unittests|tests|benches)\s+(\S+)\s+)?\(([^)]+)\)\s*$")
CARGO_RUNNING_COUNT = re.compile(r"^\s*running\s+(\d+)\s+tests?\s*$")
NATIVE_LAYER_META = re.compile(r"^\s*\[native-layer\]\s+(.+)$")
NATIVE_LAYER_DISCOVERED = re.compile(r"^\s*\[native-layer-discovered\]\s+(\S+)\s*$")
UNSUPPORTED_NOTICE = re.compile(
    r"(?i)(?:test-native-layer\b[^\n]*\bunsupported\b|\bunsupported\b[^\n]*\bwindows\b|"
    r"\bnot (?:yet )?supported on windows\b|\bskipped on windows\b)"
)
NODE = re.compile(r"^(?:#|\u2139) (tests|fail|cancelled|skipped|todo) (\d+)$", re.M)
COLOR = re.compile(r"\x1b\[[0-9;]*m")
DURATION = re.compile(r"^(?:(\d+)\.)?(\d{2}):(\d{2}):(\d{2})(?:\.(\d+))?$")
MESSAGE_LIMIT = 600


@dataclass
class Evidence:
    source: str                                    # trx, cargo, node or exit code
    executed: int = 0
    names: set = field(default_factory=set)        # fully qualified method names that ran
    cases: dict = field(default_factory=dict)      # exact case / theory row identity -> execution count
    methods: dict = field(default_factory=dict)    # fully qualified method name -> execution count
    durations: dict = field(default_factory=dict)  # exact case identity -> list of seconds
    failed: dict = field(default_factory=dict)     # name -> message
    skipped: dict = field(default_factory=dict)    # name -> message
    assemblies: dict = field(default_factory=dict)  # test assembly, lower case -> executed tests
    reports: list = field(default_factory=list)    # parsed report metadata
    configuration: str | None = None
    run_id: str | None = None
    package: str | None = None
    features: tuple = ()
    target: str | None = None
    native_flavor: str | None = None
    expected_native_flavor: str | None = None
    problems: list = field(default_factory=list)

    def report(self):
        data = {"source": self.source, "executed": self.executed, "failed": self.failed,
                "skipped": self.skipped}
        if self.source in ("trx", "cargo-package"):
            data["cases"] = dict(sorted(self.cases.items()))
        if self.configuration:
            data["configuration"] = self.configuration
        if self.run_id:
            data["run_id"] = self.run_id
        if self.package:
            data["package"] = self.package
        if self.features:
            data["features"] = list(self.features)
        if self.target:
            data["target"] = self.target
        if self.native_flavor is not None:
            data["native_flavor"] = self.native_flavor
        if self.expected_native_flavor is not None:
            data["expected_native_flavor"] = self.expected_native_flavor
        return data


def parse_duration(text):
    """Parse TRX duration strings (HH:MM:SS.fffffff or D.HH:MM:SS.fffffff) into seconds."""
    if not text:
        return 0.0
    match = DURATION.match(text.strip())
    if not match:
        return 0.0
    days, hours, minutes, seconds, frac = match.groups()
    total = (int(days or 0) * 86400) + (int(hours) * 3600) + (int(minutes) * 60) + int(seconds)
    if frac:
        total += float("0." + frac)
    return round(total, 6)


def is_attachment_mirror(path):
    """True when a path lies inside a VSTest TRX attachment mirror (.../In/<host>/...).

    Works for both default TestResults/ layouts and private --results-directory roots.
    """
    parts = Path(path).parts
    # VSTest writes mirrors under <results_dir>/<deploy_dir>/In/<machine>/.../<file>
    # or <results_dir>/In/<machine>/<file>. Require an 'In' directory segment with at least
    # one subdirectory below it (machine/guid) before the filename, or 'In' under TestResults.
    for index, part in enumerate(parts[:-1]):
        if part == "In":
            if "TestResults" in parts[:index] or len(parts) - 1 - index >= 2:
                return True
    return False


def suites(root):
    """Counts and slowest cases of every report below tests/. Used by the baseline measurements."""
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


def _unwrap_command(command):
    """Strip cleanup.py wrapper and leading `env` assignments to expose the underlying command."""
    cmd = list(command)
    if len(cmd) >= 5 and cmd[0] == "python3" and "cleanup.py" in cmd[2] and "--" in cmd:
        cmd = cmd[cmd.index("--") + 1:]
    if cmd[:1] == ["env"]:
        idx = 1
        while idx < len(cmd):
            if cmd[idx] == "-u" and idx + 1 < len(cmd):
                idx += 2
            elif "=" in cmd[idx] or cmd[idx].startswith("-"):
                idx += 1
            else:
                break
        cmd = cmd[idx:]
    return cmd


NATIVE_TEST_TARGETS = frozenset({"test-native-layer", "test-native-consumers"})


def kind(command):
    """Which evidence a command leaves behind."""
    cmd = _unwrap_command(command)
    words = [word for word in cmd if "=" not in word]
    if words[:1] == ["make"] and NATIVE_TEST_TARGETS.intersection(words[1:]):
        return "cargo-package"
    if words[:2] == ["cargo", "test"]:
        return "cargo-package"
    if words[:1] == ["make"] and set(words) & {"test-lane", "test-portable", "test-web-sln"} \
            or words[:2] == ["dotnet", "test"]:
        return "trx"
    if "llvm-cov" in words:
        return "cargo"
    if words[:1] == ["npm"] and words[-1:] == ["test"]:
        return "node"
    return "exit code"


def _norm_crate(name):
    return name.strip().replace("-", "_") if name else ""


def extract_cargo_expectation(command, item=None):
    """Extract expected (crate, features, target) from a `make test-native-layer` or `cargo test` command."""
    cmd = _unwrap_command(command)
    item = item or {}
    crate = None
    features = None
    target = None
    if cmd[:1] == ["make"]:
        kv = dict(word.split("=", 1) for word in cmd[1:] if "=" in word)
        crate = kv.get("CRATE") or kv.get("PACKAGE") or None
        if "test-native-consumers" in cmd[1:]:
            crate = "ravia_native"
        no_default = kv.get("NO_DEFAULT_FEATURES", "").strip().lower() in ("1", "true", "yes")
        if "FEATURES" in kv or no_default:
            raw_f = kv.get("FEATURES", "").strip()
            parsed_f = [f for f in re.split(r"[,\s]+", raw_f) if f] if raw_f else []
            if no_default and "no-default-features" not in parsed_f:
                parsed_f = ["no-default-features", *parsed_f]
            features = tuple(parsed_f)
        target = kv.get("TARGET") or ("lib" if NATIVE_TEST_TARGETS.intersection(cmd[1:]) else None)
        if features is None and NATIVE_TEST_TARGETS.intersection(cmd[1:]) and not item.get("features"):
            features = ("default",)
    elif cmd[:2] == ["cargo", "test"]:
        no_default = "--no-default-features" in cmd
        all_features = "--all-features" in cmd
        parsed_features = []
        i = 2
        while i < len(cmd):
            tok = cmd[i]
            if tok in ("-p", "--package") and i + 1 < len(cmd):
                crate = cmd[i + 1]
                i += 2
                continue
            if tok.startswith("--package="):
                crate = tok.split("=", 1)[1]
            elif tok in ("-F", "--features") and i + 1 < len(cmd):
                parsed_features.extend(f for f in re.split(r"[,\s]+", cmd[i + 1]) if f)
                i += 2
                continue
            elif tok.startswith("--features="):
                parsed_features.extend(f for f in re.split(r"[,\s]+", tok.split("=", 1)[1]) if f)
            elif tok == "--target" and i + 1 < len(cmd):
                target = cmd[i + 1]
                i += 2
                continue
            elif tok.startswith("--target="):
                target = tok.split("=", 1)[1]
            elif tok == "--lib" and target is None:
                target = "lib"
            i += 1
        if all_features:
            features = ("all-features",)
        elif no_default:
            features = tuple(["no-default-features", *parsed_features])
        elif parsed_features:
            features = tuple(["default", *parsed_features])
    if features is None and item.get("features"):
        features = tuple(item["features"])
    if target is None and item.get("rid") and "," not in str(item["rid"]):
        target = str(item["rid"])
    return crate, features or (), target


def read_trx(folder, began=0, configuration=None, run_id=None):
    """All reports in a folder that only this check writes to."""
    evidence = Evidence("trx", configuration=configuration, run_id=run_id)
    paths = sorted(Path(folder).glob("*.trx"))
    if not paths:
        evidence.problems.append("No test report was written")
    seen_assemblies = {}
    for path in paths:
        try:
            if path.stat().st_mtime < began:
                evidence.problems.append(f"{path.name} is older than this run")
                continue
            file_assemblies = add_trx(evidence, ET.parse(path).getroot(), path.name)
            for assembly in sorted(file_assemblies):
                if assembly in seen_assemblies:
                    evidence.problems.append(
                        f"Duplicate test report for {assembly}: {seen_assemblies[assembly]} and {path.name}")
                else:
                    seen_assemblies[assembly] = path.name
            evidence.reports.append({"file": path.name, "assemblies": dict(sorted(file_assemblies.items())),
                                     "configuration": configuration, "run_id": run_id})
        except (OSError, ET.ParseError, AttributeError, KeyError, ValueError, TypeError) as exc:
            evidence.problems.append(f"{path.name} cannot be read: {exc!r}")
    return evidence


def add_trx(evidence, root, name):
    outcome = root.find("{*}ResultSummary").get("outcome")
    if outcome not in ("Completed", "Failed"):
        evidence.problems.append(f"{name}: the test run ended as {outcome}")
    cases = {}
    for item in root.iterfind("{*}TestDefinitions/{*}UnitTest"):
        method = item.find("{*}TestMethod")
        assembly = Path(item.get("storage", "").replace("\\", "/")).stem.lower()
        cases[item.get("id")] = (f"{method.get('className')}.{method.get('name')}", assembly,
                                 item.get("name") or "")
    ran = 0
    file_skipped = 0
    file_failed = 0
    file_assemblies = {}
    seen_executions = set()
    for item in root.iterfind("{*}Results/{*}UnitTestResult"):
        full, assembly, def_name = cases[item.get("testId")]
        exec_id = item.get("executionId")
        if exec_id:
            if exec_id in seen_executions:
                evidence.problems.append(f"{name}: duplicate executionId {exec_id}")
            seen_executions.add(exec_id)
        case_name = item.get("testName") or def_name or full
        text = (item.findtext(".//{*}Message") or item.findtext(".//{*}StdOut") or "").strip()[:MESSAGE_LIMIT]
        if item.get("outcome") == "NotExecuted":
            file_skipped += 1
            evidence.skipped[case_name if case_name != full and "(" in case_name else full] = text
            continue
        ran += 1
        evidence.names.add(full)
        evidence.cases[case_name] = evidence.cases.get(case_name, 0) + 1
        evidence.methods[full] = evidence.methods.get(full, 0) + 1
        evidence.durations.setdefault(case_name, []).append(parse_duration(item.get("duration")))
        evidence.assemblies[assembly] = evidence.assemblies.get(assembly, 0) + 1
        file_assemblies[assembly] = file_assemblies.get(assembly, 0) + 1
        if item.get("outcome") != "Passed":
            file_failed += 1
            evidence.failed[case_name] = text or str(item.get("outcome"))
    counted = int(root.find("{*}ResultSummary/{*}Counters").get("executed"))
    if counted != ran:
        evidence.problems.append(f"{name}: counts {counted} executed tests but lists {ran}")
    if ran == 0 and file_skipped == 0:
        evidence.problems.append(f"{name}: no test was executed in this report")
    if outcome == "Failed" and not file_failed:
        evidence.problems.append(f"{name}: the test run failed outside its test cases")
    evidence.executed += ran
    return file_assemblies


def parse_trx_cases(path, project=None, configuration="Debug"):
    """Structured multiset of test cases and theory rows from one TRX file."""
    root = ET.parse(path).getroot()
    defs = {}
    for item in root.iterfind("{*}TestDefinitions/{*}UnitTest"):
        method = item.find("{*}TestMethod")
        class_full = method.get("className") or ""
        namespace, _, class_name = class_full.rpartition(".")
        assembly = Path(item.get("storage", "").replace("\\", "/")).stem
        defs[item.get("id")] = (assembly, namespace, class_name, class_full, method.get("name") or "",
                                item.get("name") or "")
    records = []
    for item in root.iterfind("{*}Results/{*}UnitTestResult"):
        assembly, namespace, class_name, class_full, method_name, def_name = defs[item.get("testId")]
        full = f"{class_full}.{method_name}" if class_full else method_name
        case_identity = item.get("testName") or def_name or full
        records.append({
            "project": project or assembly,
            "assembly": assembly,
            "namespace": namespace,
            "class_name": class_name,
            "class_full": class_full,
            "method_name": method_name,
            "case_identity": case_identity,
            "outcome": item.get("outcome") or "",
            "duration_seconds": parse_duration(item.get("duration")),
            "configuration": configuration,
        })
    return records


def _binary_crate_and_target(binary_path):
    """Parse Cargo binary path `.../target/[<triple>/](debug|release)/deps/<crate>-<hash>[.exe]`."""
    norm = binary_path.replace("\\", "/")
    parts = norm.split("/")
    stem = Path(norm).name
    if stem.lower().endswith(".exe"):
        stem = stem[:-4]
    crate_ident = re.sub(r"-[0-9a-f]{8,}$", "", stem)
    target_triple = None
    if "deps" in parts:
        deps_idx = parts.index("deps")
        if deps_idx >= 3 and parts[deps_idx - 1] in ("debug", "release") and parts[deps_idx - 2] != "target":
            cand = parts[deps_idx - 2]
            if "-" in cand and cand not in ("no-software", "three"):
                target_triple = cand
    return crate_ident, target_triple


def _parse_native_meta(line):
    match = NATIVE_LAYER_META.match(line)
    if not match:
        return {}
    meta = {}
    for token in match.group(1).split():
        if "=" in token:
            key, val = token.split("=", 1)
            meta[key.strip().lower()] = val.strip()
    return meta


def read_cargo_package(text, expected_crate=None, expected_features=None, expected_target=None,
                       discovered_tests=None, allow_filtered=False, require_metadata=False):
    """Strict native single-package Cargo test log parser (DX2 Step 2.1).

    Requires matching package/crate identity, feature set, target, individual executed test lines,
    and a matching `test result:` summary from the same run, with optional discovery reconciliation.
    """
    evidence = Evidence("cargo-package", package=expected_crate,
                        features=tuple(expected_features or ()), target=expected_target)
    clean_text = COLOR.sub("", text or "")
    if UNSUPPORTED_NOTICE.search(clean_text):
        evidence.problems.append("Native package test command reported unsupported platform (not a package pass)")

    meta = {}
    logged_discovered = []
    sections = []
    current = None

    def start_section(bin_kind=None, bin_src=None, bin_path=None):
        return {
            "bin_kind": bin_kind, "bin_src": bin_src, "bin_path": bin_path,
            "crate": None, "triple": None, "declared": None,
            "ok": [], "failed": [], "ignored": [], "summary": None,
        }

    for line in clean_text.splitlines():
        parsed_meta = _parse_native_meta(line)
        if parsed_meta:
            for k, v in parsed_meta.items():
                if k in meta and meta[k] != v:
                    evidence.problems.append(
                        f"Conflicting [native-layer] metadata for {k!r}: {meta[k]!r} vs {v!r}"
                    )
            meta.update(parsed_meta)
            continue

        disc_match = NATIVE_LAYER_DISCOVERED.match(line)
        if disc_match:
            logged_discovered.append(disc_match.group(1))
            continue

        run_bin = CARGO_RUNNING_BIN.match(line)
        if run_bin:
            if current is not None and current["summary"] is None:
                evidence.problems.append("Truncated Cargo test output: section started before prior 'test result:' summary")
                sections.append(current)
            bin_kind, bin_src, bin_path = run_bin.groups()
            current = start_section(bin_kind, bin_src, bin_path)
            current["crate"], current["triple"] = _binary_crate_and_target(bin_path)
            continue

        run_cnt = CARGO_RUNNING_COUNT.match(line)
        if run_cnt:
            if current is None or current["summary"] is not None:
                current = start_section()
            current["declared"] = int(run_cnt.group(1))
            continue

        case_match = CARGO_ALL.match(line)
        if case_match:
            if current is None or current["summary"] is not None:
                current = start_section()
            name, state = case_match.groups()
            if state == "ok":
                current["ok"].append(name)
            elif state == "FAILED":
                current["failed"].append(name)
            elif state == "ignored":
                current["ignored"].append(name)
            continue

        sum_match = CARGO.match(line)
        if sum_match:
            if current is None or current["summary"] is not None:
                current = start_section()
            status, passed, failed, ignored, measured, filtered = sum_match.groups()
            current["summary"] = {
                "status": status, "passed": int(passed), "failed": int(failed),
                "ignored": int(ignored), "measured": int(measured or 0),
                "filtered": int(filtered or 0),
            }
            sections.append(current)
            current = None

    if current is not None:
        evidence.problems.append("Truncated Cargo test output: missing 'test result:' summary")
        sections.append(current)

    if not sections:
        evidence.problems.append("Missing Cargo test output and 'test result:' summary")
        return evidence

    observed_crates = set()
    observed_triples = set()
    observed_kinds = set()
    saw_summary = False
    saw_binary_header = False

    for sec in sections:
        if sec["bin_path"] is not None:
            saw_binary_header = True
            if sec["crate"]:
                observed_crates.add(sec["crate"])
            if sec["triple"]:
                observed_triples.add(sec["triple"])
            if sec["bin_kind"]:
                observed_kinds.add(sec["bin_kind"])
        for name in sec["ok"]:
            evidence.names.add(name)
            evidence.cases[name] = evidence.cases.get(name, 0) + 1
            evidence.methods[name] = evidence.methods.get(name, 0) + 1
        for name in sec["failed"]:
            evidence.names.add(name)
            evidence.cases[name] = evidence.cases.get(name, 0) + 1
            evidence.methods[name] = evidence.methods.get(name, 0) + 1
            evidence.failed[name] = "FAILED"
        for name in sec["ignored"]:
            evidence.skipped[name] = "ignored"

        summary = sec["summary"]
        if summary is None:
            continue
        saw_summary = True
        passed, failed, ignored, filtered = (
            summary["passed"], summary["failed"], summary["ignored"], summary["filtered"],
        )
        evidence.executed += passed + failed
        if summary["status"] != "ok" and failed == 0:
            evidence.problems.append(f"Cargo test binary ended as {summary['status']} without listed failures")
        if len(sec["ok"]) != passed or len(sec["failed"]) != failed or len(sec["ignored"]) != ignored:
            evidence.problems.append(
                f"Truncated or mismatched Cargo test log: listed ({len(sec['ok'])} ok, "
                f"{len(sec['failed'])} failed, {len(sec['ignored'])} ignored) != summary "
                f"({passed} passed, {failed} failed, {ignored} ignored)"
            )
        if sec["declared"] is not None and sec["declared"] != passed + failed + ignored:
            evidence.problems.append(
                f"Cargo test count mismatch: 'running {sec['declared']} tests' != "
                f"{passed + failed + ignored} reported in summary"
            )
        if ignored > 0 and not sec["ignored"]:
            evidence.skipped["Unnamed ignored Rust test"] = "ignored"
        if failed > 0 and not sec["failed"]:
            evidence.failed["Unnamed failed Rust test"] = "FAILED"
        if filtered > 0 and not allow_filtered:
            evidence.problems.append(f"Unexpected filtered out Rust tests: {filtered}")

    if not saw_summary:
        evidence.problems.append("Missing 'test result:' summary")
    if not saw_binary_header:
        evidence.problems.append("Missing Cargo test binary header ('Running ...') — cannot verify package identity")

    if "crate" in meta:
        observed_crates.add(_norm_crate(meta["crate"]))
    elif require_metadata:
        evidence.problems.append("Missing [native-layer] crate metadata")
    if expected_crate:
        want = _norm_crate(expected_crate)
        wrong = sorted(c for c in observed_crates if _norm_crate(c) != want)
        if wrong:
            evidence.problems.append(f"Wrong crate executed: expected {expected_crate!r}, observed {wrong}")
        elif not observed_crates:
            evidence.problems.append(f"Expected crate {expected_crate!r} was not identified in output")
    elif len(observed_crates) == 1:
        evidence.package = next(iter(observed_crates))

    obs_feats = sorted(f for f in re.split(r"[,\s]+", meta["features"]) if f) if "features" in meta else None
    if obs_feats:
        evidence.features = tuple(obs_feats)
        evidence.native_flavor = native_flavor.derive_cargo_flavor(obs_feats)
    elif saw_binary_header:
        bin_paths = [sec["bin_path"].replace("\\", "/") for sec in sections if sec["bin_path"]]
        if any("/target/three/" in p for p in bin_paths):
            evidence.native_flavor = "unknown"
            evidence.problems.append("Observed retired '/target/three/' Cargo binary path in unified engine")
        elif any("/target/no-software/" in p for p in bin_paths):
            evidence.native_flavor = "unknown"
            evidence.problems.append("Observed retired '/target/no-software/' Cargo binary path in unified engine")
        elif not require_metadata:
            evidence.native_flavor = "default"
    if expected_features is not None:
        want_feats = sorted(f for f in expected_features if f)
        evidence.expected_native_flavor = native_flavor.derive_cargo_flavor(want_feats)
        if obs_feats is not None:
            if want_feats != obs_feats:
                evidence.problems.append(f"Feature set mismatch: expected {want_feats}, observed {obs_feats}")
        elif require_metadata and want_feats:
            evidence.problems.append(
                f"Missing [native-layer] feature metadata: cannot verify expected features {want_feats}"
            )
        if evidence.native_flavor and evidence.native_flavor != evidence.expected_native_flavor:
            evidence.problems.append(
                f"Native flavor mismatch: observed {evidence.native_flavor!r}, "
                f"expected {evidence.expected_native_flavor!r}"
            )
    elif require_metadata and not obs_feats:
        evidence.problems.append("Missing [native-layer] feature metadata")

    if expected_target:
        if expected_target == "lib":
            if meta.get("target") and meta["target"] != "lib":
                evidence.problems.append(f"Target mismatch: expected 'lib', observed {meta['target']!r}")
            elif observed_kinds and "unittests" not in observed_kinds:
                evidence.problems.append(f"Target mismatch: expected lib unittests, observed {sorted(observed_kinds)}")
            elif require_metadata and "target" not in meta:
                evidence.problems.append("Missing [native-layer] target metadata: cannot verify expected target 'lib'")
        else:
            meta_target = meta.get("target")
            if meta_target and meta_target != expected_target:
                evidence.problems.append(f"Target mismatch: expected {expected_target!r}, observed {meta_target!r}")
            elif not meta_target and observed_triples and expected_target not in observed_triples:
                evidence.problems.append(
                    f"Target mismatch: expected {expected_target!r}, observed {sorted(observed_triples)}"
                )
            elif not meta_target and not observed_triples:
                evidence.problems.append(
                    f"Target {expected_target!r} was not confirmed in Cargo binary path or metadata"
                )

    effective_discovered = discovered_tests
    if require_metadata and not logged_discovered and discovered_tests is None:
        evidence.problems.append("Missing native test discovery")
    if effective_discovered is None and logged_discovered:
        effective_discovered = logged_discovered

    if effective_discovered is not None:
        expected_list = [t["case_identity"] if isinstance(t, dict) else str(t) for t in effective_discovered]
        if not expected_list:
            evidence.problems.append("Discovered test list is empty; cannot verify coverage of package tests")
        else:
            expected_set = Counter(expected_list)
            executed_set = Counter(evidence.cases)
            if any(n > 1 for n in executed_set.values()):
                evidence.problems.append("Duplicate Rust test execution")
            missing = sorted(expected_set - executed_set)
            unexpected = sorted(executed_set - expected_set)
            if missing:
                evidence.problems.append(f"Missing discovered Rust test(s): {', '.join(missing[:10])}")
            if unexpected:
                evidence.problems.append(f"Unexpected Rust test(s) absent from discovery: {', '.join(unexpected[:10])}")

    return evidence


def read_log(source, text, **kwargs):
    """Cargo and Node print their counts instead of writing a report."""
    if source == "cargo-package":
        return read_cargo_package(text, **kwargs)
    evidence = Evidence(source)
    text = COLOR.sub("", text)
    if source == "cargo":
        rows = CARGO.findall(text)
        evidence.executed = sum(int(passed) + int(failed) for _, passed, failed, *_ in rows)
        for name, state in CARGO_ALL.findall(text):
            if state == "ignored":
                evidence.skipped[name] = state
            else:
                evidence.names.add(name)
                evidence.cases[name] = evidence.cases.get(name, 0) + 1
                evidence.methods[name] = evidence.methods.get(name, 0) + 1
                if state == "FAILED":
                    evidence.failed[name] = state
        for label, column, found in (("failed", 2, evidence.failed), ("skipped", 3, evidence.skipped)):
            if any(int(row[column]) for row in rows) and not found:
                found[f"Unnamed {label} Rust test"] = ""
    elif source == "node":
        rows = NODE.findall(text)
        counts = {}
        for name, count in rows:
            counts[name] = counts.get(name, 0) + int(count)
        skipped = counts.get("skipped", 0) + counts.get("todo", 0)
        evidence.executed = counts.get("tests", 0) - skipped - counts.get("cancelled", 0)
        for label in ("fail", "cancelled"):
            if counts.get(label):
                evidence.failed[f"{counts[label]} Node tests ({label})"] = ""
        if skipped:
            evidence.skipped[f"{skipped} Node tests"] = ""
    return evidence


def _matches_filter_term(term, case_name):
    """True when `case_name` satisfies one `FullyQualifiedName~X` or Cargo substring term."""
    if "~" in term:
        key, _, value = term.partition("~")
        if key != "FullyQualifiedName" or not value:
            return False
        folded = case_name.casefold()
        if "." in value:
            return value.casefold() in folded
        return value.casefold() in set(re.split(r"[.+]", folded))
    return term.casefold() in case_name.casefold()


def check_executed_filter_bounds(evidence, expected_filter=None, required_cases=(), forbidden_cases=()):
    """Verify executed test identities honor required/forbidden bounds and did not silently widen."""
    problems = []
    executed = sorted(evidence.names)
    if expected_filter:
        terms = [t for t in expected_filter.split("|") if t]
        widened = [name for name in executed if not any(_matches_filter_term(t, name) for t in terms)]
        if widened:
            problems.append(
                f"Filter '{expected_filter}' silently widened during execution; "
                f"unexpected test(s) ran outside filter: {', '.join(widened[:10])}"
            )
    for req in sorted(required_cases):
        if not any(_matches_filter_term(req, name) for name in executed):
            problems.append(f"Required case '{req}' did not execute")
    for forb in sorted(forbidden_cases):
        hits = [name for name in executed if _matches_filter_term(forb, name)]
        if hits:
            problems.append(f"Forbidden case '{forb}' executed: {', '.join(hits[:5])}")
    return problems


def judge(evidence, projects=(), terms=None, allowed=None, expected_flavor=None):
    """Why this evidence is not a pass. Empty means it is one."""
    problems = list(evidence.problems)
    if expected_flavor is not None:
        if not evidence.native_flavor:
            problems.append(f"Missing native flavor in test evidence (expected {expected_flavor!r})")
        elif evidence.native_flavor not in native_flavor.VALID_FLAVORS:
            problems.append(f"Unknown native flavor {evidence.native_flavor!r} (expected {expected_flavor!r})")
        elif evidence.native_flavor != expected_flavor:
            problems.append(
                f"Native flavor mismatch: observed {evidence.native_flavor!r}, expected {expected_flavor!r}"
            )
    if evidence.source == "exit code":
        return list(dict.fromkeys(problems))
    allowed = allowed or {}
    problems += [f"Failed: {name}" for name in sorted(evidence.failed)]
    problems += [f"Skipped without a listed reason: {name}" for name in sorted(evidence.skipped)
                 if name not in allowed]
    if not evidence.executed:
        problems.append("No test was executed")
        return problems
    for project in projects:
        assembly = Path(project).stem
        if evidence.source == "trx" and not evidence.assemblies.get(assembly.lower()):
            problems.append(f"No test of {assembly} was executed")
    names = [name.casefold() for name in evidence.names]
    parts = {part for name in names for part in re.split(r"[.+]", name)}
    for term in terms.split("|") if terms else ():
        if evidence.source in ("cargo", "cargo-package") and "~" not in term:
            if not any(term.casefold() in n for n in names):
                problems.append(f"Filter term {term} matched no executed test")
            continue
        key, _, value = term.partition("~")
        if key != "FullyQualifiedName" or not value:
            problems.append(f"Filter term {term} cannot be checked against the report")
        elif value.casefold() not in parts and not ("." in value and any(value.casefold() in n for n in names)):
            # A name without a dot is a class. CameraTests must not count because OrthographicCameraTests ran.
            problems.append(f"Filter term {term} matched no executed test")
    return problems
