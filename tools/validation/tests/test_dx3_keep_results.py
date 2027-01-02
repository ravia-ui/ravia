"""Unit tests for DX3 W1 keep-results and tree-hash command (KR-1..KR-12 + H1..H8, M1..M3)."""

import contextlib
import io
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "tools/validation"))
import changes
import keep_results
import native_flavor
import planner
import tree_ledger


def _manifest_payload():
    return {
        "schema_version": 1,
        "solution": "App.slnx",
        "graph": {"properties": {}, "external": {}, "opaque": [], "standalone": {}},
        "templates": {"format": "fmt.managed", "build": "build.strict"},
        "quick_suites": {"src/A/A.csproj": "test.a"},
        "allowed_skips": [],
        "fixtures": [],
        "full": ["ci.full"],
        "full_integration": [
            "docs.build", "package.pack", "package.verify", "text.whitespace", "validation.selftest",
        ],
        "checks": [
            {"id": "ci.full", "stage": "full", "command": ["make", "ci"], "tools": []},
            {"id": "text.whitespace", "command": ["bash", "tools/validation/textcheck.sh", "whitespace", "{base}"], "tools": []},
            {"id": "validation.selftest", "command": ["make", "baseline-test"], "tools": []},
            {"id": "validation.boundaries", "command": ["make", "check-boundaries"], "tools": [], "covered_by": "ci.full"},
            {"id": "validation.test-sources", "command": ["python3", "-B", "-m", "unittest"],
             "inputs": ["tests/**/*.cs"], "within": "validation.selftest", "covered_by": "validation.selftest", "tools": []},
            {"id": "prep.compiler", "stage": "prerequisite",
             "command": ["dotnet", "build", "src/A/A.csproj"], "tools": [], "covered_by": "ci.full"},
            {"id": "prep.bindings-b", "stage": "prerequisite",
             "command": ["dotnet", "build", "tests/B.Tests/B.Tests.csproj", "-t:Gen"], "tools": [], "covered_by": "ci.full"},
            {"id": "fmt.managed", "command": ["dotnet", "format", "{subject}", "--verify-no-changes", "--include", "{files}"],
             "depends": ["prep.compiler"],
             "depends_for": {"tests/B.Tests/B.Tests.csproj": ["prep.bindings-b"]},
             "tools": [], "covered_by": "ci.full"},
            {"id": "build.strict", "command": ["dotnet", "build", "{subject}"], "tools": [], "covered_by": "ci.full"},
            {"id": "test.a", "suite": True, "command": ["make", "test-lane", "PROJECT=tests/A.Tests/A.Tests.csproj"],
             "projects": ["tests/A.Tests/A.Tests.csproj"], "tools": [], "native_mode": "ManagedOnly",
             "configuration": "Debug", "covered_by": "ci.full"},
            {"id": "test.b", "suite": True, "command": ["make", "test-lane", "PROJECT=tests/B.Tests/B.Tests.csproj"],
             "projects": ["tests/B.Tests/B.Tests.csproj"], "tools": [], "native_mode": "Source", "features": ["default"],
             "configuration": "Debug", "covered_by": "ci.full"},
            {"id": "scan.render-signature", "stage": "integration",
             "command": ["make", "test-lane", "PROJECT=tests/A.Tests/A.Tests.csproj", "FILTER=FullyQualifiedName~ATests"],
             "inputs": ["doc/0*.md"], "tools": [], "covered_by": "ci.full"},
            {"id": "docs.build", "stage": "integration", "command": ["make", "docs"], "tools": []},
            {"id": "package.pack", "stage": "integration", "on": "direct", "command": ["make", "pack"],
             "projects": ["src/A/A.csproj"], "tools": []},
            {"id": "package.verify", "stage": "integration", "on": "direct", "command": ["make", "verify-nuget"],
             "projects": ["src/A/A.csproj"], "depends": ["package.pack"], "tools": []},
        ],
        "modules": [
            {"id": "build-cfg", "layer": "Tooling & Verification", "owner": "Coordinator",
             "inputs": ["Directory.Build.props", "App.slnx", ".gitignore"], "escalate": "Shared build file"},
            {"id": "validation-rules", "layer": "Tooling & Verification", "owner": "B",
             "inputs": ["Makefile", "tools/validation/**"], "checks": ["validation.selftest"],
             "escalate": "Validation rules changed"},
            {"id": "docs", "layer": "Documentation", "owner": "Coordinator",
             "inputs": ["doc/**", "AGENTS.md"], "checks": ["text.whitespace"]},
            {"id": "learn-docs", "layer": "Documentation", "owner": "Coordinator",
             "inputs": ["learn/**"], "integration": ["docs.build"]},
            {"id": "mod-a", "layer": "Ravia UI Runtime", "owner": "A",
             "inputs": ["src/A/**"], "projects": ["src/A/A.csproj"],
             "integration": ["package.pack", "package.verify"]},
            {"id": "mod-b", "layer": "Ravia UI Runtime", "owner": "B",
             "inputs": ["src/B/**"], "projects": ["src/B/B.csproj"]},
            {"id": "tests-a", "layer": "Tests & Verification", "owner": "A",
             "inputs": ["tests/A.Tests/**"], "projects": ["tests/A.Tests/A.Tests.csproj"], "checks": ["test.a"]},
            {"id": "tests-b", "layer": "Tests & Verification", "owner": "B",
             "inputs": ["tests/B.Tests/**"], "projects": ["tests/B.Tests/B.Tests.csproj"], "checks": ["test.b"]},
        ],
    }


def _make_trx(storage_path, rows):
    defs = "".join(
        f'<UnitTest id="id-{i}" name="{tn}" storage="{storage_path}">'
        f'<TestMethod className="{cls}" name="{m}" codeBase="{storage_path}"/></UnitTest>'
        for i, (cls, m, tn, _) in enumerate(rows)
    )
    res = "".join(
        f'<UnitTestResult executionId="e-{i}" testId="id-{i}" testName="{tn}" outcome="{o}" duration="00:00:00.01"/>'
        for i, (_, _, tn, o) in enumerate(rows)
    )
    ran = sum(1 for _, _, _, o in rows if o != "NotExecuted")
    return (
        '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
        f'<Results>{res}</Results><TestDefinitions>{defs}</TestDefinitions>'
        f'<ResultSummary outcome="Completed"><Counters executed="{ran}"/></ResultSummary></TestRun>'
    )


class SyntheticRepo:
    def __init__(self):
        self._tmp = tempfile.TemporaryDirectory(prefix="ravia-keep-")
        self.root = Path(self._tmp.name).resolve()
        self.git("init", "-b", "main")
        self.git("config", "user.name", "Test")
        self.git("config", "user.email", "test@example.com")

    def cleanup(self):
        self._tmp.cleanup()

    def git(self, *args):
        proc = subprocess.run(["git", *args], cwd=self.root, capture_output=True, text=True, check=True)
        return proc.stdout.strip()

    def write(self, rel, content):
        p = self.root / rel
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_text(content, encoding="utf-8")
        return p

    def commit(self, msg):
        self.git("add", "-A")
        self.git("commit", "-m", msg)
        return self.git("rev-parse", "HEAD")


FAKE_ENV = {
    "system": "Darwin", "machine": "arm64", "release": "27.0", "hostname": "test-host",
    "python": "3.13.0", "dotnet": "11.0.100", "dotnet_path": "/usr/local/bin/dotnet",
    "dotnet_sdks": ["11.0.100 [/usr/local/share/dotnet/sdk]"],
    "dotnet_workloads": ["maui-mobile 11.0.0/11.0.100 SDK 11.0.100"],
    "rustc": "rustc 1.95.0 | host: aarch64-apple-darwin", "rustc_path": "/usr/local/bin/rustc",
    "cargo": "cargo 1.95.0", "cargo_path": "/usr/local/bin/cargo",
    "cargo_llvm_cov": "cargo-llvm-cov 0.6.16", "cargo_llvm_cov_path": "/usr/local/bin/cargo-llvm-cov",
    "cargo_clippy": "clippy 0.1.95", "cargo_clippy_path": "/usr/local/bin/cargo-clippy",
    "rustfmt": "rustfmt 1.8.0", "rustfmt_path": "/usr/local/bin/rustfmt",
    "xcode": "Xcode 17.0 | Build 17A1", "xcode_dir": "/Applications/Xcode.app/Contents/Developer",
    "java_home": "/Library/Java/temurin-21", "java": 'openjdk version "21.0.6"',
    "gradle": "Gradle 8.13",
    "node": "v22.0.0", "node_path": "/usr/local/bin/node",
    "pnpm": "10.0.0", "pnpm_path": "/usr/local/bin/pnpm",
    "android_home": "/Users/test/Library/Android/sdk",
    "android_ndk": ["27.0.12077973"],
    "android_ndk_selected": "/Users/test/Library/Android/sdk/ndk/27.0.12077973 (Pkg.Revision=27.0.12077973)",
}


class KeepResultsTests(unittest.TestCase):
    def setUp(self):
        self.repo = SyntheticRepo()
        self.addCleanup(self.repo.cleanup)
        self.repo.write(".gitignore", "bin/\nobj/\nartifacts/\n")
        self.repo.write("Directory.Build.props", "<Project />")
        self.repo.write("Makefile", "all:\n\t@true\n")
        self.repo.write(
            "App.slnx",
            '<Solution><Project Path="src/A/A.csproj"/><Project Path="src/B/B.csproj"/>'
            '<Project Path="tests/A.Tests/A.Tests.csproj"/><Project Path="tests/B.Tests/B.Tests.csproj"/></Solution>',
        )
        self.repo.write("src/A/A.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"/>")
        self.repo.write("src/A/Alpha.cs", "namespace A; public class Alpha { public static int X() => 1; }\n")
        self.repo.write("src/B/B.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"/>")
        self.repo.write("src/B/Beta.cs", "namespace B; public class Beta { public static int Y() => 2; }\n")
        self.repo.write(
            "tests/A.Tests/A.Tests.csproj",
            '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../../src/A/A.csproj"/></ItemGroup></Project>',
        )
        self.repo.write(
            "tests/A.Tests/ATests.cs",
            "namespace A.Tests;\npublic class ATests {\n  [Fact]\n  public void Works() {\n    var msg = \"ok\";\n    Assert.Equal(\"ok\", msg);\n  }\n}\n",
        )
        self.repo.write(
            "tests/B.Tests/B.Tests.csproj",
            '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../../src/B/B.csproj"/></ItemGroup></Project>',
        )
        self.repo.write(
            "tests/B.Tests/BTests.cs",
            "namespace B.Tests;\npublic class BTests {\n  [Fact]\n  public void Works() { Assert.True(true); }\n}\n",
        )
        self.repo.write("doc/notes.md", "# Notes\n")
        self.repo.write("doc/02-architecture.md", "# Arch\n")
        self.repo.write("learn/index.md", "# Learn\n")
        self.repo.write("tools/validation/planner.py", "# planner placeholder\n")
        self.repo.write("tools/validation/coverage.py", "# coverage gate placeholder\n")
        self.repo.write("tools/validation/modules.json", json.dumps(_manifest_payload(), indent=2))
        self.base_sha = self.repo.commit("base")
        self.repo.git("update-ref", changes.VERIFIED_REF, self.base_sha)

    def _write_feed(self, packages=("Ravia.0.1.0.nupkg",)):
        feed_dir = self.repo.root / "artifacts/nuget"
        if feed_dir.exists():
            for old in feed_dir.glob("*.nupkg"):
                old.unlink()
        for name in packages:
            self.repo.write(f"artifacts/nuget/{name}", f"pkg:{name}")
        return keep_results.digest_feed_manifest(self.repo.root)

    def _write_ci_coverage(self, *, run_id="cov-run-1"):
        payload = {
            "configuration": "Debug", "run_id": run_id, "covered": 95, "valid": 100,
            "suites": ["A.Tests", "B.Tests"],
            "native_flavors": {
                "A.Tests": {"flavor": "ManagedOnly", "mode": "ManagedOnly", "library": None, "sha256": None,
                            "verified_by": "absent+stamp", "problems": []},
                "B.Tests": {"flavor": "default", "mode": "Source", "library": "libravia_native.dylib",
                            "sha256": "a" * 64, "verified_by": "symbols", "problems": []},
            },
        }
        return self.repo.write("artifacts/coverage.json", json.dumps(payload, indent=2))

    def _make_record(self, cid, tree, command, *, subject="", run_id=None, status="passed",
                     feed_info=None, feed_producer_digest=None, feed_complete=False, feed_kind=None,
                     external_inputs=None, failure_cause=None, cwd=".", filter_str=None,
                     base_sha=None, run_mode="integration", certifiable_run=True, branch="main",
                     tree_after=None, env=None):
        from datetime import datetime, timezone
        rid = run_id or f"run-{cid}-{subject or 'root'}"
        log_rel = f"artifacts/logs/{rid}.log"
        log_p = self.repo.root / log_rel
        log_p.parent.mkdir(parents=True, exist_ok=True)
        child_p = self.repo.root / f"artifacts/logs/{rid}.raw"
        child_p.write_text(f"PASS {cid}\n", encoding="utf-8")
        ver_sha = base_sha or self.base_sha
        t_after = tree_after or tree
        rec_env = dict(FAKE_ENV if env is None else env)
        env_sha = keep_results.environment_sha256(rec_env)
        now = datetime(2026, 1, 1, tzinfo=timezone.utc)
        rec_feed_kind = feed_kind
        if rec_feed_kind is None:
            if feed_info:
                rec_feed_kind = "optional" if cid == "package.pack-optional" else "default"
            elif feed_complete and cid in keep_results.OPTIONAL_FEED_CONSUMERS:
                rec_feed_kind = "optional"
            elif feed_complete and cid in keep_results.DEFAULT_FEED_CONSUMERS:
                rec_feed_kind = "default"
        rec_feed_digest = feed_info["digest"] if feed_info else None
        rec_feed_packages = feed_info["packages"] if feed_info else None
        rec_ext = dict(external_inputs or {})
        log_sha = keep_results._write_archived_log(
            log_p, child_p, run_id=rid,
            item={"check": cid, "subject": subject, "command": list(command), "cwd": cwd, "filter": filter_str},
            tree_before=tree, tree_after=t_after, started=now, finished=now,
            code=0 if status == "passed" else 1, status=status,
            run_mode=run_mode, certifiable_run=certifiable_run, branch=branch,
            verified_sha=ver_sha, baseline_sha=ver_sha, env_sha256=env_sha,
            feed_complete=feed_complete, feed_kind=rec_feed_kind,
            feed_digest=rec_feed_digest, feed_packages=rec_feed_packages,
            feed_producer_digest=feed_producer_digest, external_inputs=rec_ext,
        )
        child_p.unlink(missing_ok=True)
        ev_rel, ev_sha, ev_ok, ev_src = None, None, None, None
        if cid == "ci.full" and status == "passed":
            cov_p = self._write_ci_coverage()
            cov_arch = f"artifacts/logs/{rid}.evidence.coverage.json"
            cov_arch_p = self.repo.write(cov_arch, cov_p.read_text(encoding="utf-8"))
            ev_payload = {
                "schema_version": keep_results.SCHEMA_VERSION,
                "run_id": rid, "check": "ci.full", "subject": subject,
                "run_mode": run_mode, "certifiable_run": certifiable_run,
                "branch": branch, "verified_sha": ver_sha, "baseline_sha": ver_sha, "env_sha256": env_sha,
                "command": list(command), "cwd": cwd, "filter": filter_str,
                "source": "exit code", "exit_code": 0, "ok": True, "problems": [],
                "executed": 0, "native_flavor": None, "expected_native_flavor": None,
                "tree_before": tree, "tree_after": t_after, "log_sha256": log_sha,
                "coverage_report_path": cov_arch,
                "coverage_report_sha256": keep_results.sha256_file(cov_arch_p),
                "coverage_run_id": "cov-run-1",
            }
            ev_rel = f"artifacts/logs/{rid}.evidence.json"
            ev_p = self.repo.write(ev_rel, json.dumps(ev_payload, indent=2))
            ev_sha = keep_results.sha256_file(ev_p)
            ev_ok, ev_src = True, "exit code"
        return {
            "run_id": rid, "check": cid, "subject": subject,
            "label": keep_results._check_label(cid, subject),
            "run_mode": run_mode, "certifiable_run": certifiable_run,
            "branch": branch, "head_sha": ver_sha,
            "verified_sha": ver_sha, "baseline_sha": ver_sha,
            "command": list(command), "cwd": cwd, "filter": filter_str,
            "tree_before": tree, "tree_after": t_after, "status": status,
            "exit_code": 0 if status == "passed" else 1, "seconds": 1.0,
            "log": log_rel, "log_sha256": log_sha,
            "evidence_path": ev_rel, "evidence_sha256": ev_sha, "evidence_ok": ev_ok, "evidence_source": ev_src,
            "environment": rec_env,
            "feed_complete": feed_complete,
            "feed_kind": rec_feed_kind,
            "feed_digest": rec_feed_digest,
            "feed_packages": rec_feed_packages,
            "feed_producer_digest": feed_producer_digest,
            "external_inputs": rec_ext,
            "failure_cause": failure_cause,
        }

    def _seed_full_pass(self, tree, *, base_sha=None, feed_complete=True, external_inputs=None,
                        ci_tree_after=None, env=None):
        """Build a strict, authentic ledger where every full check passed cleanly on `tree`."""
        ref = base_sha or self.base_sha
        feed_info = self._write_feed(("Ravia.0.1.0.nupkg",))
        rec_env = dict(FAKE_ENV if env is None else env)
        ledger = keep_results.empty_ledger(verified_ref=ref, environment=rec_env)
        cmds = {
            "ci.full": ["make", "ci"],
            "docs.build": ["make", "docs"],
            "package.pack": ["make", "pack"],
            "package.verify": ["make", "verify-nuget"],
            "text.whitespace": ["bash", "tools/validation/textcheck.sh", "whitespace", ref],
            "validation.selftest": ["make", "baseline-test"],
        }
        for cid, cmd in cmds.items():
            ledger["runs"].append(self._make_record(
                cid, tree, cmd, base_sha=ref, env=rec_env,
                tree_after=(ci_tree_after if cid == "ci.full" else None),
                feed_info=feed_info if cid == "package.pack" else None,
                feed_complete=feed_complete if cid in keep_results.FEED_CONSUMERS else False,
                feed_producer_digest=(feed_info["digest"] if (cid in keep_results.FEED_CONSUMERS and feed_complete) else None),
                external_inputs=external_inputs,
            ))
        return ledger

    def test_kr11_tree_hash_includes_untracked_and_preserves_git_index(self):
        self.repo.write("doc/notes.md", "# Notes staged\n")
        self.repo.git("add", "doc/notes.md")
        self.repo.write("doc/unstaged.md", "# Untracked file\n")
        index_path = self.repo.root / ".git/index"
        before_bytes = index_path.read_bytes()
        before_cached = self.repo.git("diff", "--cached")

        tree1 = keep_results.compute_tree_hash(self.repo.root)
        self.assertRegex(tree1, r"^[0-9a-f]{40}$")
        self.assertTrue(keep_results.has_tree_object(self.repo.root, tree1))
        self.assertEqual(before_bytes, index_path.read_bytes(), ".git/index MUST NOT be modified")
        self.assertEqual(before_cached, self.repo.git("diff", "--cached"))

        self.repo.write("doc/unstaged.md", "# Untracked file v2\n")
        tree2 = keep_results.compute_tree_hash(self.repo.root)
        self.assertNotEqual(tree1, tree2)
        self.assertEqual(before_bytes, index_path.read_bytes())

        self.repo.write("bin/ignored.dll", "x")
        self.repo.write("artifacts/extra.txt", "note")
        self.assertEqual(["artifacts/"], keep_results.list_non_output_ignored(self.repo.root))

    def test_exact_match_keeps_all_and_kr10_no_keep_runs_all(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree)

        plan_keep = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertTrue(plan_keep["certifiable"])
        self.assertEqual([], plan_keep["run"])
        self.assertEqual(6, len(plan_keep["keep"]))

        plan_fresh = keep_results.build_keep_plan(self.repo.root, ledger, no_keep=True, current_env=FAKE_ENV)
        self.assertEqual([], plan_fresh["keep"])
        self.assertEqual(6, len(plan_fresh["run"]))
        self.assertTrue(all("no-keep" in item["reason"] for item in plan_fresh["run"]))

    def test_kr1_missing_empty_or_tampered_log_forces_rerun(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree)
        (self.repo.root / ledger["runs"][1]["log"]).unlink()  # docs.build missing
        (self.repo.root / ledger["runs"][2]["log"]).write_text("tampered", encoding="utf-8")  # package.pack digest mismatch
        plan = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        run_ids = {item["check"] for item in plan["run"]}
        self.assertEqual({"docs.build", "package.pack", "package.verify"}, run_ids)

    def test_kr2_and_m2_toolchain_workload_java_ndk_changes_invalidate_reuse(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree)
        for label, mutated in (
            ("dotnet version", {**FAKE_ENV, "dotnet": "11.0.200"}),
            ("workload manifest version", {**FAKE_ENV, "dotnet_workloads": ["maui-mobile 11.0.1/11.0.100 SDK 11.0.100"]}),
            ("java version", {**FAKE_ENV, "java": 'openjdk version "17.0.9"'}),
            ("selected android ndk", {**FAKE_ENV, "android_ndk_selected": "/Users/test/Library/Android/sdk/ndk/26.1 (Pkg.Revision=26.1)"}),
        ):
            with self.subTest(case=label):
                plan = keep_results.build_keep_plan(self.repo.root, ledger, current_env=mutated)
                self.assertEqual([], plan["keep"])
                self.assertEqual(6, len(plan["run"]))

        # M2: Missing active tool identity refuses reuse even if recorded & current match as "missing".
        manifest = _manifest_payload()
        manifest["checks"][-3]["tools"] = ["java"]  # docs.build requires java
        self.repo.write("tools/validation/modules.json", json.dumps(manifest, indent=2))
        self.repo.commit("docs needs java")
        sha2 = self.repo.git("rev-parse", "HEAD")
        self.repo.git("update-ref", changes.VERIFIED_REF, sha2)
        self.repo.write("Directory.Build.props", "<Project><!-- wave2 --></Project>")
        tree2 = keep_results.compute_tree_hash(self.repo.root)
        missing_java_env = {**FAKE_ENV, "java": "missing"}
        ledger2 = self._seed_full_pass(tree2, base_sha=sha2, env=missing_java_env)
        plan_missing = keep_results.build_keep_plan(self.repo.root, ledger2, current_env=missing_java_env)
        self.assertEqual(["docs.build"], [i["check"] for i in plan_missing["run"]])
        self.assertIn("missing active tool identity for java", plan_missing["run"][0]["reason"])

    def test_h1_affected_and_option_a_edits_require_ci_in_integration_mode(self):
        # Ordinary affected edit (including Option A private src/A edit) MUST require ci.full in integration mode!
        manifest = _manifest_payload()
        manifest["modules"][4]["private_inputs"] = ["src/A/Alpha.cs"]
        manifest["modules"][4]["private_checks"] = ["test.a"]
        self.repo.write("tools/validation/modules.json", json.dumps(manifest, indent=2))
        self.repo.commit("add private route")
        sha = self.repo.git("rev-parse", "HEAD")
        self.repo.git("update-ref", changes.VERIFIED_REF, sha)

        self.repo.write("src/A/Alpha.cs", "namespace A; public class Alpha { public static int X() => 7; }\n")
        ledger = keep_results.empty_ledger(verified_ref=sha, environment=dict(FAKE_ENV))

        # Integration mode MUST require ci.full + uncovered integration extras (package.pack, package.verify).
        int_plan = keep_results.build_keep_plan(self.repo.root, ledger, no_keep=True, current_env=FAKE_ENV)
        int_ids = {i["check"] for i in int_plan["run"]}
        self.assertEqual("affected", int_plan["plan_mode"])
        self.assertTrue(int_plan["certifiable"])
        self.assertIn("ci.full", int_ids)
        self.assertLessEqual({"ci.full", "package.pack", "package.verify"}, int_ids)

        # Diagnostic task mode stays separate and explicitly non-certifiable.
        task_plan = keep_results.build_keep_plan(
            self.repo.root, ledger, no_keep=True, current_env=FAKE_ENV, mode="task"
        )
        self.assertFalse(task_plan["certifiable"])
        self.assertNotIn("ci.full", {i["check"] for i in task_plan["run"]})
        self.assertIn("test.a", {i["check"] for i in task_plan["run"]})

    def test_h2_unverified_baseline_and_empty_ledger_cannot_certify(self):
        # Create an untested commit on main (verified-integration stays on base_sha).
        self.repo.write("src/A/Alpha.cs", "namespace A; public class Alpha { public static int X() => 42; }\n")
        self.repo.commit("untested head")
        empty = keep_results.empty_ledger()

        # compare-commit --base HEAD --commit HEAD MUST NOT certify!
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)):
            cmp_forged = keep_results.compare_commit_to_tested(self.repo.root, empty, commit="HEAD", base="HEAD")
        self.assertFalse(cmp_forged["certifiable"])
        self.assertFalse(cmp_forged["exact_match"])
        self.assertTrue(cmp_forged["certification_problems"])

        # Mismatched ledger.verified_ref rejects reuse and certification.
        self.repo.write("Directory.Build.props", "<Project><!-- w --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)
        bad_ledger = self._seed_full_pass(tree, base_sha="1" * 40)
        plan_bad_ref = keep_results.build_keep_plan(self.repo.root, bad_ledger, current_env=FAKE_ENV)
        self.assertFalse(plan_bad_ref["certifiable"])
        self.assertEqual([], plan_bad_ref["keep"])

        # Non-main worktree branch cannot certify live integration runs.
        self.repo.git("checkout", "-b", "topic-lane")
        plan_branch = keep_results.build_keep_plan(self.repo.root, empty, current_env=FAKE_ENV)
        self.assertFalse(plan_branch["certifiable"])
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)):
            with self.assertRaises(keep_results.KeepResultsError):
                keep_results.execute_remaining(
                    self.repo.root, self.repo.root / "artifacts/l.json", self.repo.root / "artifacts/logs"
                )

    def test_h3_replacement_test_fails_on_zero_matches_or_wrong_flavor_even_on_exit_zero(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree0 = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree0)
        # Add purely additive test to B.Tests (declared native_mode=Source, features=[three]) -> keeps ci.full, runs test.b!
        self.repo.write(
            "tests/B.Tests/BTests.cs",
            "namespace B.Tests;\npublic class BTests {\n  [Fact]\n  public void Works() { Assert.True(true); }\n"
            "  [Fact]\n  public void Extra() { Assert.True(true); }\n}\n",
        )
        ledger_path = self.repo.root / "artifacts/ledger.json"
        log_dir = self.repo.root / "artifacts/logs"

        # Case 1: exit 0 with empty TRX (0 executed tests) MUST FAIL!
        def exec_zero_tests(cmd, cwd, env, log_file):
            log_file.write_text("zero tests\n", encoding="utf-8")
            kv = dict(w.split("=", 1) for w in cmd if "=" in w)
            if "TEST_RESULTS" in kv:
                Path(kv["TEST_RESULTS"], "empty.trx").write_text(_make_trx("/tmp/B.Tests.dll", []), encoding="utf-8")
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            keep_results.save_ledger(ledger_path, ledger)
            _, ran_zero = keep_results.execute_remaining(
                self.repo.root, ledger_path, log_dir, only=["test.b"], execute_fn=exec_zero_tests
            )
        self.assertEqual(1, len(ran_zero))
        self.assertEqual("failed", ran_zero[0]["status"])
        self.assertFalse(ran_zero[0]["evidence_ok"])
        self.assertTrue(Path(self.repo.root, ran_zero[0]["evidence_path"]).is_file())

        # Case 2: exit 0 with non-unified library (missing ravia_three_* exports) MUST FAIL!
        b_bin = self.repo.root / "tests/B.Tests/bin/Debug/net11.0"
        b_obj = self.repo.root / "tests/B.Tests/obj/Debug/net11.0"
        b_bin.mkdir(parents=True, exist_ok=True)
        b_obj.mkdir(parents=True, exist_ok=True)
        b_dll = b_bin / "B.Tests.dll"
        b_dll.write_bytes(b"MZ")
        (b_obj / "ravia-native-asset.stamp").write_text("Source|osx-arm64|Debug|abi=1|v=0.1.0||", encoding="utf-8")
        (b_bin / "libravia_native.dylib").write_text("default", encoding="utf-8")

        def exec_wrong_flavor(cmd, cwd, env, log_file):
            log_file.write_text("ran B.Tests\n", encoding="utf-8")
            kv = dict(w.split("=", 1) for w in cmd if "=" in w)
            if "TEST_RESULTS" in kv:
                Path(kv["TEST_RESULTS"], "b.trx").write_text(
                    _make_trx(b_dll, [("B.Tests.BTests", "Works", "B.Tests.BTests.Works", "Passed")]),
                    encoding="utf-8",
                )
            return 0

        def fake_nm(_lib):
            return {"_ravia_context_create"}, "T _ravia_context_create\nt ravia_software::draw\n", None

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                patch.object(native_flavor, "read_native_symbols", fake_nm), \
                contextlib.redirect_stdout(io.StringIO()):
            keep_results.save_ledger(ledger_path, ledger)
            _, ran_bad = keep_results.execute_remaining(
                self.repo.root, ledger_path, log_dir, only=["test.b"], execute_fn=exec_wrong_flavor
            )
        self.assertEqual("failed", ran_bad[0]["status"])
        self.assertTrue(any("ravia_three_" in p for p in ran_bad[0]["evidence_problems"]))

    def test_h4_inter_check_tree_drift_aborts_and_partial_only_is_reported(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        ledger_path = self.repo.root / "artifacts/ledger.json"
        log_dir = self.repo.root / "artifacts/logs"
        calls = []

        def exec_with_drift(cmd, cwd, env, log_file):
            calls.append(cmd)
            log_file.write_text(f"ran {cmd}\n", encoding="utf-8")
            if cmd == ["make", "ci"]:
                # Mutate product code AFTER ci.full returns (between checks)!
                self.repo.write("src/A/Alpha.cs", "namespace A; public class Alpha { public static int X() => 999; }\n")
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_drift, _ = keep_results.execute_remaining(
                self.repo.root, ledger_path, log_dir, no_keep=True, execute_fn=exec_with_drift
            )
        self.assertTrue(plan_drift["reconciliation"]["tree_drifted"])
        self.assertFalse(plan_drift["reconciliation"]["complete_for_final_tree"])
        self.assertIn("ci.full", plan_drift["reconciliation"]["remaining_run"])

        # Partial --only run marks partial_run=True and complete_for_final_tree=False.
        ledger_path2 = self.repo.root / "artifacts/ledger2.json"
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_partial, ran_partial = keep_results.execute_remaining(
                self.repo.root, ledger_path2, log_dir, no_keep=True, only=["docs.build"],
                execute_fn=lambda cmd, cwd, env, lf: (lf.write_text("ok\n", encoding="utf-8"), 0)[1],
            )
        self.assertEqual(1, len(ran_partial))
        self.assertTrue(plan_partial["reconciliation"]["partial_run"])
        self.assertFalse(plan_partial["reconciliation"]["complete_for_final_tree"])

    def test_h5_forged_command_cwd_and_record_rejected(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree)
        # Swap command on ci.full to `make quick` -> MUST NOT keep!
        ledger["runs"][0]["command"] = ["make", "quick"]
        # Swap cwd on docs.build -> MUST NOT keep!
        ledger["runs"][1]["cwd"] = "doc"
        plan = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertEqual({"ci.full", "docs.build"}, {i["check"] for i in plan["run"]})

        # CLI `record` rejects test check without verified --evidence JSON (even in task mode).
        log_f = self.repo.write("artifacts/logs/manual.log", "ran\n")
        err = io.StringIO()
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stderr(err):
            rc = keep_results.main([
                "--root", str(self.repo.root), "record", "--mode", "task",
                "--ledger", str(self.repo.root / "artifacts/rec.json"),
                "--check", "test.a", "--log", str(log_f),
                "--tree-before", tree, "--tree-after", tree,
                "--exit-code", "0", "--command", "make", "test-lane", "PROJECT=tests/A.Tests/A.Tests.csproj",
            ])
        self.assertEqual(2, rc)
        self.assertIn("--evidence", err.getvalue())

    def test_h6_missing_or_mutated_nuget_feed_rebuilds_producer_and_checks_ext_before_after(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree)
        # Delete package.verify log so package.verify must rerun, AND wipe artifacts/nuget!
        (self.repo.root / ledger["runs"][3]["log"]).unlink()
        for pkg in (self.repo.root / "artifacts/nuget").glob("*.nupkg"):
            pkg.unlink()
        plan = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        run_ids = [i["check"] for i in plan["run"]]
        self.assertEqual(["package.pack", "package.verify"], run_ids)

        # Mutating an external reference feed DURING a consumer check marks the check stale!
        ext_file = self.repo.write("artifacts/nuget-previous/ref.nupkg", "v1")
        ledger_path = self.repo.root / "artifacts/ext-ledger.json"
        log_dir = self.repo.root / "artifacts/logs"

        def exec_mutating_ext(cmd, cwd, env, log_file):
            log_file.write_text("ran\n", encoding="utf-8")
            if cmd == ["make", "pack"]:
                self._write_feed(("Ravia.0.1.0.nupkg",))
            elif cmd == ["make", "verify-nuget"]:
                ext_file.write_text("v2-mid-run", encoding="utf-8")
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            _, ran = keep_results.execute_remaining(
                self.repo.root, ledger_path, log_dir, no_keep=True,
                only=["package.verify"], external_paths=["artifacts/nuget-previous"],
                execute_fn=exec_mutating_ext,
            )
        verify_rec = next(r for r in ran if r["check"] == "package.verify")
        self.assertEqual("stale", verify_rec["status"])
        self.assertIn("external reference input changed", verify_rec["mid_drift_reason"])

    def test_h7_wave_failures_survive_plan_change_and_require_run_id_when_ambiguous(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree)
        # Add an unexplained failed replacement run for `test.a` even though `test.a` is NOT in required checks now!
        fail1 = self._make_record("test.a", tree, ["make", "test-lane", "PROJECT=tests/A.Tests/A.Tests.csproj"],
                                  run_id="fail-1", status="failed")
        fail2 = self._make_record("test.a", tree, ["make", "test-lane", "PROJECT=tests/A.Tests/A.Tests.csproj"],
                                  run_id="fail-2", status="failed")
        ledger["runs"].extend([fail1, fail2])
        plan = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertEqual({"test.a (fail-1)", "test.a (fail-2)"}, set(plan["open_unexplained_failures"]))

        # Ambiguous annotate-failure without --run-id MUST fail!
        ledger_path = self.repo.root / "artifacts/h7.json"
        keep_results.save_ledger(ledger_path, ledger)
        err = io.StringIO()
        with contextlib.redirect_stderr(err):
            rc = keep_results.main([
                "--root", str(self.repo.root), "annotate-failure",
                "--ledger", str(ledger_path), "--check", "test.a", "--cause", "one cause",
            ])
        self.assertEqual(2, rc)
        self.assertIn("--run-id", err.getvalue())

        # Annotating fail-1 by --run-id leaves fail-2 untouched!
        with contextlib.redirect_stdout(io.StringIO()):
            rc1 = keep_results.main([
                "--root", str(self.repo.root), "annotate-failure",
                "--ledger", str(ledger_path), "--check", "test.a", "--run-id", "fail-1", "--cause", "cause 1",
            ])
        self.assertEqual(0, rc1)
        reloaded = keep_results.load_ledger(ledger_path)
        by_id = {r["run_id"]: r for r in reloaded["runs"]}
        self.assertEqual("cause 1", by_id["fail-1"]["failure_cause"])
        self.assertIsNone(by_id["fail-2"]["failure_cause"])

    def test_kr3_kr4_and_h8_conditional_helper_and_partial_edits_force_ci_rerun(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree0 = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree0)

        # Exempt doc-only fix keeps ci.full and reruns ONLY text.whitespace!
        self.repo.write("doc/notes.md", "# Notes updated\n")
        plan_doc = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertEqual(["text.whitespace"], [item["check"] for item in plan_doc["run"]])
        self.assertIn("ci.full", {item["check"] for item in plan_doc["keep"]})

        # Product fix reruns ci.full, package.pack, package.verify, text.whitespace while keeping docs.build & validation.selftest!
        self.repo.write("src/A/Alpha.cs", "namespace A; public class Alpha { public static int X() => 2; }\n")
        plan_prod = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertEqual({"ci.full", "package.pack", "package.verify", "text.whitespace"},
                         {item["check"] for item in plan_prod["run"]})
        self.assertEqual({"docs.build", "validation.selftest"}, {item["check"] for item in plan_prod["keep"]})
        self.repo.write("src/A/Alpha.cs", "namespace A; public class Alpha { public static int X() => 1; }\n")

        # Purely additive isolated [Fact] method -> keeps ci.full and runs prep.compiler + fmt.managed + test.a + text.whitespace!
        self.repo.write(
            "tests/A.Tests/ATests.cs",
            "namespace A.Tests;\npublic class ATests {\n  [Fact]\n  public void Works() {\n    var msg = \"ok\";\n    Assert.Equal(\"ok\", msg);\n  }\n"
            "  [Fact]\n  public void AddedCase() { Assert.True(true); }\n}\n",
        )
        plan_ok = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertIn("ci.full", {item["check"] for item in plan_ok["keep"]})
        run_ok = [item["check"] for item in plan_ok["run"]]
        self.assertIn("prep.compiler", run_ok)
        self.assertIn("fmt.managed", run_ok)
        self.assertLess(run_ok.index("prep.compiler"), run_ok.index("fmt.managed"))
        self.assertIn("test.a", run_ok)

        # H8 weakening tricks (including [System.Diagnostics.Conditional] above helper!) MUST rerun ci.full!
        base_with_helper = (
            "namespace A.Tests;\npublic class ATests {\n  [Fact]\n  public void Works() { Check(); }\n"
            "  private static void Check() { Assert.True(true); }\n}\n"
        )
        self.repo.write("tests/A.Tests/ATests.cs", base_with_helper)
        tree_h = keep_results.compute_tree_hash(self.repo.root)
        ledger_h = self._seed_full_pass(tree_h)

        for label, bad_src in (
            ("Conditional attribute above helper",
             "namespace A.Tests;\npublic class ATests {\n  [Fact]\n  public void Works() { Check(); }\n"
             "  [System.Diagnostics.Conditional(\"NEVER_DEFINED\")]\n"
             "  private static void Check() { Assert.True(true); }\n}\n"),
            ("added void helper method",
             base_with_helper[:-2] + "  private static void Helper() {}\n}\n"),
            ("Skip attribute",
             "namespace A.Tests;\npublic class ATests {\n  [Fact(Skip = \"flaky\")]\n  public void Works() { Check(); }\n"
             "  private static void Check() { Assert.True(true); }\n}\n"),
            ("early return in method",
             "namespace A.Tests;\npublic class ATests {\n  [Fact]\n  public void Works() {\n    return;\n    Check();\n  }\n"
             "  private static void Check() { Assert.True(true); }\n}\n"),
            ("preprocessor directive",
             "namespace A.Tests;\npublic class ATests {\n#if DISABLED\n  [Fact]\n  public void Works() { Check(); }\n#endif\n"
             "  private static void Check() { Assert.True(true); }\n}\n"),
        ):
            with self.subTest(case=label):
                self.repo.write("tests/A.Tests/ATests.cs", bad_src)
                plan_bad = keep_results.build_keep_plan(self.repo.root, ledger_h, current_env=FAKE_ENV)
                self.assertIn("ci.full", {i["check"] for i in plan_bad["run"]})

    def test_m1_prerequisites_depends_for_unknown_only_and_blocking_on_failure(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree0 = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree0)
        # Additive test in B.Tests pulls fmt.managed [tests/B.Tests/B.Tests.csproj], which has depends=prep.compiler
        # AND depends_for[B.Tests]=prep.bindings-b!
        self.repo.write(
            "tests/B.Tests/BTests.cs",
            "namespace B.Tests;\npublic class BTests {\n  [Fact]\n  public void Works() { Assert.True(true); }\n"
            "  [Fact]\n  public void More() { Assert.True(true); }\n}\n",
        )
        plan = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        order = [i["check"] for i in plan["run"]]
        self.assertIn("prep.compiler", order)
        self.assertIn("prep.bindings-b", order)
        self.assertIn("fmt.managed", order)
        self.assertLess(order.index("prep.compiler"), order.index("fmt.managed"))
        self.assertLess(order.index("prep.bindings-b"), order.index("fmt.managed"))

        # Unknown --only check raises KeepResultsError.
        ledger_path = self.repo.root / "artifacts/m1.json"
        keep_results.save_ledger(ledger_path, ledger)
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)):
            with self.assertRaises(keep_results.KeepResultsError):
                keep_results.execute_remaining(
                    self.repo.root, ledger_path, self.repo.root / "artifacts/logs", only=["does.not.exist"]
                )

        # Failed prerequisite blocks fmt.managed from running!
        ran_cmds = []

        def fail_prep(cmd, cwd, env, log_file):
            ran_cmds.append(cmd)
            log_file.write_text("out\n", encoding="utf-8")
            return 1 if cmd == ["dotnet", "build", "src/A/A.csproj"] else 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            _, ran = keep_results.execute_remaining(
                self.repo.root, ledger_path, self.repo.root / "artifacts/logs",
                only=["fmt.managed"], execute_fn=fail_prep,
            )
        fmt_rec = next(r for r in ran if r["check"] == "fmt.managed")
        self.assertEqual("blocked", fmt_rec["status"])
        self.assertIn("prep.compiler", fmt_rec["blocked_by"])
        self.assertFalse(any(c[:2] == ["dotnet", "format"] for c in ran_cmds))

    def test_m3_doc_input_invalidates_mid_ci_and_selects_subsumed_scan_replacement(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree_before = keep_results.compute_tree_hash(self.repo.root)
        # Edit doc/02-architecture.md (declared in scan.render-signature.inputs).
        self.repo.write("doc/02-architecture.md", "# Arch updated\n")
        tree_after = keep_results.compute_tree_hash(self.repo.root)

        # 1. Mid-run drift on doc/0*.md during ci.full MUST invalidate ci.full!
        ledger_mid = self._seed_full_pass(tree_before, ci_tree_after=tree_after)
        plan_mid = keep_results.build_keep_plan(self.repo.root, ledger_mid, current_env=FAKE_ENV)
        self.assertIn("ci.full", {i["check"] for i in plan_mid["run"]})

        # 2. Clean ci.full at tree_before followed by a fix in doc/02-architecture.md MUST select scan.render-signature!
        ledger_clean = self._seed_full_pass(tree_before)
        plan_fix = keep_results.build_keep_plan(self.repo.root, ledger_clean, current_env=FAKE_ENV)
        self.assertIn("ci.full", {i["check"] for i in plan_fix["keep"]})
        self.assertIn("scan.render-signature", {i["check"] for i in plan_fix["run"]})

    def test_kr5_planner_edit_keeps_ci_only_with_baseline_test_and_check_boundaries(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree0 = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree0)
        self.repo.write("tools/validation/planner.py", "# planner refined\n")
        plan = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        run_ids = {item["check"] for item in plan["run"]}
        self.assertIn("validation.selftest", run_ids)
        self.assertIn("validation.boundaries", run_ids)
        self.assertIn("ci.full", {item["check"] for item in plan["keep"]})

    def test_kr6_unexplained_prior_failure_stays_open_even_after_passing_rerun(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree)
        failed_rec = {
            **ledger["runs"][1], "run_id": "docs-fail-1", "status": "failed", "exit_code": 1, "failure_cause": None,
        }
        ledger["runs"].insert(1, failed_rec)
        plan = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertIn("docs.build (docs-fail-1)", plan["open_unexplained_failures"])
        self.assertIn("docs.build", {item["check"] for item in plan["run"]})

        failed_rec["failure_cause"] = "fixed missing docfx asset path"
        plan_ok = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertEqual([], plan_ok["open_unexplained_failures"])
        self.assertIn("docs.build", {item["check"] for item in plan_ok["keep"]})

    def test_execute_remaining_and_compare_commit_record_tree_hashes(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        ledger_path = self.repo.root / "artifacts/ledger.json"
        log_dir = self.repo.root / "artifacts/logs"

        def fake_exec(cmd, cwd, env, log_file):
            log_file.write_text(f"ran {cmd}\n", encoding="utf-8")
            if cmd == ["make", "ci"]:
                self._write_ci_coverage()
            elif cmd == ["make", "pack"]:
                self._write_feed(("Ravia.0.1.0.nupkg",))
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_run, ran = keep_results.execute_remaining(
                self.repo.root, ledger_path, log_dir, no_keep=True, execute_fn=fake_exec
            )
        self.assertEqual(6, len(ran))
        self.assertTrue(plan_run["reconciliation"]["complete_for_final_tree"])
        order = [r["check"] for r in ran]
        self.assertLess(order.index("package.pack"), order.index("package.verify"))

        self.repo.commit("wave commit")
        ledger = keep_results.load_ledger(ledger_path)
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)):
            cmp_exact = keep_results.compare_commit_to_tested(self.repo.root, ledger, commit="HEAD")
        self.assertTrue(cmp_exact["certifiable"])
        self.assertTrue(cmp_exact["exact_match"])
        self.assertEqual(0, cmp_exact["rerun_count"])

        self.repo.write("doc/notes.md", "# Wave evidence\n")
        self.repo.commit("add evidence doc")
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)):
            cmp_doc = keep_results.compare_commit_to_tested(self.repo.root, ledger, commit="HEAD")
        self.assertFalse(cmp_doc["exact_match"])
        self.assertEqual(["text.whitespace"], [item["check"] for item in cmp_doc["run"]])

        tested_sha = self.repo.git("rev-parse", "HEAD~1")
        self.repo.write("src/A/Alpha.cs", "namespace A; public class Alpha { public static int X() => 999; }\n")
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)):
            cmp_parent = keep_results.compare_commit_to_tested(self.repo.root, ledger, commit=tested_sha)
        self.assertTrue(cmp_parent["exact_match"], cmp_parent)

        self.repo.commit("untested product edit")
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)):
            cmp_untested = keep_results.compare_commit_to_tested(self.repo.root, ledger, commit="HEAD")
        self.assertFalse(cmp_untested["exact_match"])
        self.assertIn("ci.full", {item["check"] for item in cmp_untested["run"]})

    def test_optional_feed_sync_and_auto_hashed_declared_external_inputs(self):
        manifest = _manifest_payload()
        manifest["full_integration"].extend(["package.pack-optional", "android.adapter-consumers"])
        manifest["checks"].extend([
            {"id": "package.pack-optional", "stage": "integration", "on": "direct",
             "command": ["tools/pack-nuget.sh", "--include-audio"], "projects": ["src/B/B.csproj"], "tools": []},
            {"id": "android.adapter-consumers", "stage": "integration", "on": "direct",
             "command": ["python3", "verify.py"], "projects": ["src/B/B.csproj"],
             "depends": ["package.pack-optional"], "tools": ["python3", "artifacts/nuget-pre-dx3"]},
        ])
        self.repo.write("tools/validation/modules.json", json.dumps(manifest, indent=2))
        self.repo.commit("add optional pack and external feed")
        base_sha = self.repo.git("rev-parse", "HEAD")
        self.repo.git("update-ref", changes.VERIFIED_REF, base_sha)

        pre_dx3 = self.repo.write("artifacts/nuget-pre-dx3/pkg.nupkg", "feed-b-v1")
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree0 = keep_results.compute_tree_hash(self.repo.root)

        ledger = self._seed_full_pass(tree0, base_sha=base_sha, feed_complete=True, external_inputs={})
        opt_feed = self._write_feed(("Ravia.0.1.0.nupkg", "Ravia.Audio.Android.0.1.0.nupkg"))
        ledger["runs"].append(self._make_record(
            "package.pack-optional", tree0, ["tools/pack-nuget.sh", "--include-audio"],
            base_sha=base_sha, feed_info=opt_feed
        ))
        ledger["runs"].append(self._make_record(
            "android.adapter-consumers", tree0, ["python3", "verify.py"],
            base_sha=base_sha, feed_complete=True, feed_producer_digest=opt_feed["digest"], external_inputs={},
        ))
        plan_missing_ext = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertEqual(["android.adapter-consumers"], [i["check"] for i in plan_missing_ext["run"]])
        self.assertIn("not recorded by hash", plan_missing_ext["run"][0]["reason"])

        ext_b = keep_results.compute_external_inputs(self.repo.root, ["artifacts/nuget-pre-dx3"])
        # H21: mutating ledger external_inputs without matching archived log MUST still fail!
        ledger["runs"][-1]["external_inputs"] = dict(ext_b)
        plan_mismatch = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertEqual(["android.adapter-consumers"], [i["check"] for i in plan_mismatch["run"]])
        self.assertIn("external_inputs do not match", plan_mismatch["run"][0]["reason"])

        # Authentic execution-time record carrying ext_b in both ledger and archive keeps cleanly!
        ledger["runs"][-1] = self._make_record(
            "android.adapter-consumers", tree0, ["python3", "verify.py"],
            base_sha=base_sha, feed_complete=True, feed_producer_digest=opt_feed["digest"], external_inputs=ext_b,
        )
        self.assertEqual([], keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)["run"])

        # Editing src/A/Alpha.cs reruns package.pack -> package.pack-optional -> android.adapter-consumers in order!
        self.repo.write("src/A/Alpha.cs", "namespace A; public class Alpha { public static int X() => 42; }\n")
        plan_sync = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        order = [i["check"] for i in plan_sync["run"]]
        self.assertLess(order.index("package.pack"), order.index("package.pack-optional"))
        self.assertLess(order.index("package.pack-optional"), order.index("android.adapter-consumers"))

        # Mutating artifacts/nuget-pre-dx3 invalidates android.adapter-consumers automatically.
        pre_dx3.write_text("feed-b-v2", encoding="utf-8")
        self.repo.write("src/A/Alpha.cs", "namespace A; public class Alpha { public static int X() => 1; }\n")
        plan_mut = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertEqual(["android.adapter-consumers"], [i["check"] for i in plan_mut["run"]])

    def test_m14_restored_kr7_kr8_kr9_kr12_negative_controls(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree0 = keep_results.compute_tree_hash(self.repo.root)

        # KR-7: explicit incomplete feed consumer (`feed_complete=False`) forces rerun even when digest is present.
        ledger_inc = self._seed_full_pass(tree0, feed_complete=False)
        plan_inc = keep_results.build_keep_plan(self.repo.root, ledger_inc, current_env=FAKE_ENV)
        self.assertEqual(["package.verify"], [i["check"] for i in plan_inc["run"]])
        self.assertTrue(
            "not confirmed complete" in plan_inc["run"][0]["reason"]
            or "feed_producer_digest" in plan_inc["run"][0]["reason"],
            plan_inc["run"][0]["reason"],
        )

        # KR-8: mid-check tree drift (`tree_before != tree_after`) touching product code invalidates ci.full;
        # harmless doc-only mid-run drift keeps ci.full.
        self.repo.write("doc/notes.md", "# Mid-run note\n")
        tree_doc = keep_results.compute_tree_hash(self.repo.root)
        ledger_doc_drift = self._seed_full_pass(tree0, ci_tree_after=tree_doc)
        plan_doc_drift = keep_results.build_keep_plan(self.repo.root, ledger_doc_drift, current_env=FAKE_ENV)
        self.assertIn("ci.full", {i["check"] for i in plan_doc_drift["keep"]})

        self.repo.write("src/A/Alpha.cs", "namespace A; public class Alpha { public static int X() => 77; }\n")
        tree_prod = keep_results.compute_tree_hash(self.repo.root)
        ledger_prod_drift = self._seed_full_pass(tree0, ci_tree_after=tree_prod)
        plan_prod_drift = keep_results.build_keep_plan(self.repo.root, ledger_prod_drift, current_env=FAKE_ENV)
        self.assertIn("ci.full", {i["check"] for i in plan_prod_drift["run"]})
        self.assertIn("working tree changed during ci.full",
                      next(i["reason"] for i in plan_prod_drift["run"] if i["check"] == "ci.full"))

        # KR-12: verifier_overrides surfaces pending_independent_verifier_confirmation and NEVER drops from RUN!
        plan_ov = keep_results.build_keep_plan(
            self.repo.root, ledger_prod_drift, current_env=FAKE_ENV,
            verifier_overrides={"package.verify": "planner trigger too broad for comment-only edit"},
        )
        self.assertIn("package.verify", {i["check"] for i in plan_ov["run"]})
        self.assertEqual(1, len(plan_ov["verifier_confirmations_needed"]))
        ov_entry = plan_ov["verifier_confirmations_needed"][0]
        self.assertEqual("package.verify", ov_entry["check"])
        self.assertEqual("pending_independent_verifier_confirmation", ov_entry["status"])

        # KR-9: unusable baseline (deleted refs/ravia/verified-integration) refuses reuse and certification!
        self.repo.git("update-ref", "-d", changes.VERIFIED_REF)
        plan_unusable = keep_results.build_keep_plan(self.repo.root, ledger_doc_drift, current_env=FAKE_ENV)
        self.assertFalse(plan_unusable["certifiable"])
        self.assertEqual([], plan_unusable["keep"])

    def test_h13_nonempty_normalized_fixtures_and_real_manifest_records_only_edit(self):
        # Normalized manifest["fixtures"] is a dict (id -> spec), NOT a list; records-only doc edit MUST NOT crash!
        manifest = _manifest_payload()
        manifest["fixtures"] = [
            {"id": "fixture.a", "owner": "mod-a", "inputs": ["src/A/Alpha.cs"]},
        ]
        self.repo.write("tools/validation/modules.json", json.dumps(manifest, indent=2))
        sha = self.repo.commit("add fixture")
        self.repo.git("update-ref", changes.VERIFIED_REF, sha)

        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree0 = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree0, base_sha=sha)
        self.repo.write("doc/build-improvement/notes.md", "# Wave record\n")
        plan = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertIn("ci.full", {i["check"] for i in plan["keep"]})
        self.assertEqual(["text.whitespace"], [i["check"] for i in plan["run"]])

        # Verify against the REAL repository normalized manifest as well!
        real_manifest = planner.load_manifest(ROOT)
        self.assertIsInstance(real_manifest["fixtures"], dict)
        self.assertTrue(real_manifest["fixtures"])
        self.assertTrue(keep_results.is_non_input_doc("doc/build-improvement/notes.md", real_manifest))
        self.assertFalse(keep_results.is_non_input_doc("doc/02-architecture-and-rendering.md", real_manifest))

    def test_h14_and_m12_silent_zero_byte_check_passes_reconciliation_and_plan_after_run(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        ledger_path = self.repo.root / "artifacts/h14.json"
        log_dir = self.repo.root / "artifacts/h14-logs"

        def exec_silent_whitespace(cmd, cwd, env, log_file):
            if cmd == ["make", "ci"]:
                self._write_ci_coverage()
                log_file.write_text("ci ok\n", encoding="utf-8")
            elif cmd == ["make", "pack"]:
                self._write_feed(("Ravia.0.1.0.nupkg",))
                log_file.write_text("pack ok\n", encoding="utf-8")
            elif cmd[:2] == ["bash", "tools/validation/textcheck.sh"]:
                # Silent exit-0 child writes 0 bytes!
                log_file.write_bytes(b"")
            else:
                log_file.write_text("ok\n", encoding="utf-8")
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_run, ran = keep_results.execute_remaining(
                self.repo.root, ledger_path, log_dir, no_keep=True, execute_fn=exec_silent_whitespace
            )
        self.assertTrue(plan_run["reconciliation"]["complete_for_final_tree"], plan_run["reconciliation"])
        ws_rec = next(r for r in ran if r["check"] == "text.whitespace")
        self.assertEqual("passed", ws_rec["status"])
        self.assertGreater((self.repo.root / ws_rec["log"]).stat().st_size, 0)
        self.assertEqual(self.base_sha, ws_rec["command"][-1])

        # M12: live `plan` right after `run` MUST keep text.whitespace (identical commit-SHA `{base}`)!
        ledger = keep_results.load_ledger(ledger_path)
        live_plan = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertEqual([], live_plan["run"])
        self.assertIn("text.whitespace", {k["check"] for k in live_plan["keep"]})

    def test_h2_round2_diagnostic_topic_records_and_missing_ledger_verified_ref_refused(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)

        # Populated ledger missing verified_ref MUST fail certification and reuse!
        ledger_no_ref = self._seed_full_pass(tree)
        ledger_no_ref["verified_ref"] = None
        plan_no_ref = keep_results.build_keep_plan(self.repo.root, ledger_no_ref, current_env=FAKE_ENV)
        self.assertFalse(plan_no_ref["certifiable"])
        self.assertEqual([], plan_no_ref["keep"])

        # Diagnostic `--mode task` run on topic branch cannot later certify integration on `main`!
        self.repo.git("checkout", "-b", "topic-diag")
        ledger_path = self.repo.root / "artifacts/diag.json"
        log_dir = self.repo.root / "artifacts/diag-logs"
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            keep_results.execute_remaining(
                self.repo.root, ledger_path, log_dir, mode="task", allow_unverified_base=True,
                only=["docs.build"],
                execute_fn=lambda cmd, cwd, env, lf: (lf.write_text("ok\n", encoding="utf-8"), 0)[1],
            )
        diag_ledger = keep_results.load_ledger(ledger_path)
        self.assertIsNone(diag_ledger["verified_ref"])
        self.assertEqual("task", diag_ledger["runs"][0]["run_mode"])
        self.assertFalse(diag_ledger["runs"][0]["certifiable_run"])

        # Switch back to main with identical tree: diagnostic record MUST NOT be reused for integration!
        self.repo.git("checkout", "main")
        diag_ledger["verified_ref"] = self.base_sha
        plan_int = keep_results.build_keep_plan(self.repo.root, diag_ledger, current_env=FAKE_ENV)
        self.assertEqual([], plan_int["keep"])
        self.assertIn("docs.build", {i["check"] for i in plan_int["run"]})

    def test_h5_round2_and_m11_record_rejects_filtered_zero_dup_and_accepts_flags(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)
        # Build provenance-framed integration log for test.a so the rejection tests hit the evidence checks specifically.
        unfiltered_cmd = ["make", "test-lane", "PROJECT=tests/A.Tests/A.Tests.csproj"]
        rec_stub = self._make_record("test.a", tree, unfiltered_cmd, run_id="run-filt-1")
        log_f = self.repo.root / rec_stub["log"]
        log_sha = rec_stub["log_sha256"]
        env_sha = keep_results.environment_sha256(FAKE_ENV)
        prov = {
            "run_mode": "integration", "certifiable_run": True, "branch": "main",
            "verified_sha": self.base_sha, "baseline_sha": self.base_sha, "env_sha256": env_sha,
        }

        # Filtered evidence report imported under an UNFILTERED whole-suite command MUST be rejected!
        ev_filtered = self.repo.write("artifacts/logs/filtered.evidence.json", json.dumps({
            "schema_version": keep_results.SCHEMA_VERSION, **prov,
            "run_id": "run-filt-1", "check": "test.a", "subject": "",
            "command": [*unfiltered_cmd, "FILTER=FullyQualifiedName~Works"],
            "cwd": ".", "filter": "FullyQualifiedName~Works",
            "source": "trx", "exit_code": 0, "ok": True, "problems": [],
            "executed": 1, "native_flavor": "ManagedOnly",
            "native_flavor_record": {"flavor": "ManagedOnly", "mode": "ManagedOnly", "library": None,
                                     "sha256": None, "verified_by": "absent+stamp", "problems": []},
            "tree_before": tree, "tree_after": tree, "log_sha256": log_sha,
        }))
        ledger_path = self.repo.root / "artifacts/h5.json"
        err = io.StringIO()
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stderr(err):
            rc = keep_results.main([
                "--root", str(self.repo.root), "record",
                "--ledger", str(ledger_path), "--check", "test.a",
                "--log", str(log_f), "--evidence", str(ev_filtered),
                "--tree-before", tree, "--tree-after", tree, "--exit-code", "0",
                "--command-json", json.dumps(unfiltered_cmd),
            ])
        self.assertEqual(2, rc)
        self.assertIn("--evidence rejected", err.getvalue())

        # Evidence with executed=0 MUST be rejected!
        rec_zero = self._make_record("test.a", tree, unfiltered_cmd, run_id="run-zero-1")
        ev_zero = self.repo.write("artifacts/logs/zero.evidence.json", json.dumps({
            "schema_version": keep_results.SCHEMA_VERSION, **prov,
            "run_id": "run-zero-1", "check": "test.a", "subject": "",
            "command": unfiltered_cmd,
            "cwd": ".", "filter": None, "source": "trx", "exit_code": 0, "ok": True, "problems": [],
            "executed": 0, "native_flavor": "ManagedOnly",
            "native_flavor_record": {"flavor": "ManagedOnly", "mode": "ManagedOnly", "library": None,
                                     "sha256": None, "verified_by": "absent+stamp", "problems": []},
            "tree_before": tree, "tree_after": tree, "log_sha256": rec_zero["log_sha256"],
        }))
        err2 = io.StringIO()
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stderr(err2):
            rc2 = keep_results.main([
                "--root", str(self.repo.root), "record",
                "--ledger", str(ledger_path), "--check", "test.a",
                "--log", str(self.repo.root / rec_zero["log"]), "--evidence", str(ev_zero),
                "--tree-before", tree, "--tree-after", tree, "--exit-code", "0",
                "--command-json", json.dumps(unfiltered_cmd),
            ])
        self.assertEqual(2, rc2)
        self.assertIn("executed count is invalid", err2.getvalue())

        # M11: `record` accepts commands with real flags (`--include-three`, `--manifest-path`, `-B`) via `--`!
        flagged_cmd = ["tools/verify-nuget-feed.sh", "--include-three", "--manifest-path", "native/Cargo.toml", "-B"]
        rec_flags = self._make_record("docs.build", tree, flagged_cmd, run_id="run-flags-1")
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            rc3 = keep_results.main([
                "--root", str(self.repo.root), "record",
                "--ledger", str(ledger_path), "--check", "docs.build",
                "--log", str(self.repo.root / rec_flags["log"]),
                "--tree-before", tree, "--tree-after", tree, "--exit-code", "0",
                "--", *flagged_cmd,
            ])
        self.assertEqual(0, rc3)
        rec_saved = keep_results.load_ledger(ledger_path)["runs"][-1]
        self.assertEqual(flagged_cmd, rec_saved["command"])
        self.assertEqual("run-flags-1", rec_saved["run_id"])

        # Duplicate run_id in ledger rejects certification and reuse!
        ledger_dup = self._seed_full_pass(tree)
        ledger_dup["runs"].append(dict(ledger_dup["runs"][0]))
        plan_dup = keep_results.build_keep_plan(self.repo.root, ledger_dup, current_env=FAKE_ENV)
        self.assertFalse(plan_dup["certifiable"])
        self.assertEqual([], plan_dup["keep"])

    def test_h6_round2_both_producers_kept_default_feed_on_disk_runs_verify_without_deadlock(self):
        manifest = _manifest_payload()
        manifest["full_integration"].extend(["package.pack-optional", "android.adapter-consumers"])
        manifest["checks"].extend([
            {"id": "package.pack-optional", "stage": "integration", "on": "direct",
             "command": ["tools/pack-nuget.sh", "--include-audio"], "projects": ["src/B/B.csproj"], "tools": []},
            {"id": "android.adapter-consumers", "stage": "integration", "on": "direct",
             "command": ["python3", "verify.py"], "projects": ["src/B/B.csproj"],
             "depends": ["package.pack-optional"], "tools": ["python3"]},
        ])
        self.repo.write("tools/validation/modules.json", json.dumps(manifest, indent=2))
        sha = self.repo.commit("add optional pack")
        self.repo.git("update-ref", changes.VERIFIED_REF, sha)
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree0 = keep_results.compute_tree_hash(self.repo.root)

        ledger = self._seed_full_pass(tree0, base_sha=sha)
        opt_feed = self._write_feed(("Ravia.0.1.0.nupkg", "Ravia.Audio.Android.0.1.0.nupkg"))
        ledger["runs"].append(self._make_record(
            "package.pack-optional", tree0, ["tools/pack-nuget.sh", "--include-audio"],
            base_sha=sha, feed_info=opt_feed,
        ))
        ledger["runs"].append(self._make_record(
            "android.adapter-consumers", tree0, ["python3", "verify.py"],
            base_sha=sha, feed_complete=True, feed_producer_digest=opt_feed["digest"],
        ))
        # Restore the DEFAULT feed on disk and invalidate ONLY package.verify!
        def_feed = self._write_feed(("Ravia.0.1.0.nupkg",))
        (self.repo.root / ledger["runs"][3]["log"]).unlink()  # package.verify log missing
        ledger_path = self.repo.root / "artifacts/h6.json"
        keep_results.save_ledger(ledger_path, ledger)

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_run, ran = keep_results.execute_remaining(
                self.repo.root, ledger_path, self.repo.root / "artifacts/h6-logs",
                execute_fn=lambda cmd, cwd, env, lf: (lf.write_text("verify ok\n", encoding="utf-8"), 0)[1],
            )
        self.assertEqual(["package.verify"], [r["check"] for r in ran])
        self.assertEqual("passed", ran[0]["status"])
        self.assertEqual(def_feed["digest"], ran[0]["feed_producer_digest"])
        self.assertTrue(plan_run["reconciliation"]["complete_for_final_tree"], plan_run["reconciliation"])

    def test_h8_round2_same_line_helper_overload_shadow_and_new_file_helper_force_ci_rerun(self):
        base_src = (
            "namespace A.Tests;\npublic class ATests {\n"
            "  [Fact]\n  public void Works() { Check(1); }\n"
            "  private static void Check(object x) { Assert.NotNull(x); }\n}\n"
        )
        self.repo.write("tests/A.Tests/ATests.cs", base_src)
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree0 = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree0)

        # 1. Same-line helper after [Fact] method body -> MUST rerun ci.full!
        same_line_bad = (
            "namespace A.Tests;\npublic class ATests {\n"
            "  [Fact]\n  public void Works() { Check(1); }\n"
            "  private static void Check(object x) { Assert.NotNull(x); }\n"
            "  [Fact]\n  public void Added() { Assert.True(true); } private static void Check(int x) {}\n}\n"
        )
        self.repo.write("tests/A.Tests/ATests.cs", same_line_bad)
        plan1 = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertIn("ci.full", {i["check"] for i in plan1["run"]})

        # 2. Separate-line method shadowing existing helper name -> MUST rerun ci.full!
        shadow_bad = (
            "namespace A.Tests;\npublic class ATests {\n"
            "  [Fact]\n  public void Works() { Check(1); }\n"
            "  private static void Check(object x) { Assert.NotNull(x); }\n"
            "  [Fact]\n  public void Check() { Assert.True(true); }\n}\n"
        )
        self.repo.write("tests/A.Tests/ATests.cs", shadow_bad)
        plan2 = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertIn("ci.full", {i["check"] for i in plan2["run"]})

        # Restore ATests.cs; test new files under tests/A.Tests/
        self.repo.write("tests/A.Tests/ATests.cs", base_src)

        # 3. New test file with non-test helper method -> MUST rerun ci.full!
        self.repo.write(
            "tests/A.Tests/ExtraBadTests.cs",
            "namespace A.Tests;\npublic sealed class ExtraBadTests {\n"
            "  [Fact]\n  public void NewOne() { Assert.True(true); }\n"
            "  private static void Helper() {}\n}\n",
        )
        plan3 = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertIn("ci.full", {i["check"] for i in plan3["run"]})

        # 4. Clean isolated new test file with only [Fact] methods -> keeps ci.full!
        (self.repo.root / "tests/A.Tests/ExtraBadTests.cs").unlink()
        self.repo.write(
            "tests/A.Tests/ExtraGoodTests.cs",
            "namespace A.Tests;\npublic sealed class ExtraGoodTests {\n"
            "  [Fact]\n  public void NewOne() { Assert.True(true); }\n}\n",
        )
        plan4 = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertIn("ci.full", {i["check"] for i in plan4["keep"]})
        self.assertIn("test.a", {i["check"] for i in plan4["run"]})

    def test_h15_h16_h19_m2_m9_anomalies_cleanup_wrapper_superseding_ndk_sort_and_multi_only(self):
        # M2: natural NDK version sort selects 27.10 over 27.9 AND cargo-llvm-cov/clippy/rustfmt changes invalidate reuse!
        self.assertLess(tree_ledger._version_sort_key("27.9.100"), tree_ledger._version_sort_key("27.10.100"))
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree0 = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree0)
        for tool_key, new_val in (("cargo_llvm_cov", "cargo-llvm-cov 0.7.0"),
                                  ("cargo_clippy", "clippy 0.1.99"),
                                  ("rustfmt", "rustfmt 1.9.0")):
            plan_t = keep_results.build_keep_plan(
                self.repo.root, ledger, current_env={**FAKE_ENV, tool_key: new_val}
            )
            self.assertEqual([], plan_t["keep"], tool_key)

        # H19: annotated failure is NOT closed by a diagnostic pass or a pass whose log was deleted!
        fail_rec = self._make_record(
            "docs.build", tree0, ["make", "docs"], run_id="docs-f1", status="failed", failure_cause="fixed"
        )
        bad_pass = self._make_record(
            "docs.build", tree0, ["make", "docs"], run_id="docs-p-diag", status="passed",
            run_mode="task", certifiable_run=False,
        )
        ledger_h19 = self._seed_full_pass(tree0)
        ledger_h19["runs"] = [r for r in ledger_h19["runs"] if r["check"] != "docs.build"] + [fail_rec, bad_pass]
        plan_h19 = keep_results.build_keep_plan(self.repo.root, ledger_h19, current_env=FAKE_ENV)
        self.assertIn("docs.build (docs-f1)", plan_h19["open_unexplained_failures"])

        # H15: locally excluded source file under .git/info/exclude fails live checkout anomaly check!
        exclude_file = self.repo.root / ".git/info/exclude"
        exclude_file.write_text("src/A/Hidden.cs\n", encoding="utf-8")
        self.repo.write("src/A/Hidden.cs", "namespace A; public class Hidden {}\n")
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)):
            with self.assertRaises(keep_results.KeepResultsError) as exc_h15:
                keep_results.execute_remaining(
                    self.repo.root, self.repo.root / "artifacts/h15.json", self.repo.root / "artifacts/h15-logs"
                )
        self.assertIn("src/A/Hidden.cs", str(exc_h15.exception))
        (self.repo.root / "src/A/Hidden.cs").unlink()
        exclude_file.write_text("", encoding="utf-8")

        # M9: `--only fmt.managed` selects ALL subjects (both A.Tests AND B.Tests)!
        self.repo.write(
            "tests/A.Tests/ATests.cs",
            "namespace A.Tests;\npublic class ATests {\n  [Fact]\n  public void Works() {\n    var msg = \"ok\";\n    Assert.Equal(\"ok\", msg);\n  }\n"
            "  [Fact]\n  public void ExtraA() { Assert.True(true); }\n}\n",
        )
        self.repo.write(
            "tests/B.Tests/BTests.cs",
            "namespace B.Tests;\npublic class BTests {\n  [Fact]\n  public void Works() { Assert.True(true); }\n"
            "  [Fact]\n  public void ExtraB() { Assert.True(true); }\n}\n",
        )
        ledger_m9 = self.repo.root / "artifacts/m9.json"
        keep_results.save_ledger(ledger_m9, ledger)
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            _, ran_m9 = keep_results.execute_remaining(
                self.repo.root, ledger_m9, self.repo.root / "artifacts/m9-logs", only=["fmt.managed"],
                execute_fn=lambda cmd, cwd, env, lf: (lf.write_text("ok\n", encoding="utf-8"), 0)[1],
            )
        fmt_subjects = {r["subject"] for r in ran_m9 if r["check"] == "fmt.managed"}
        self.assertEqual({"tests/A.Tests/A.Tests.csproj", "tests/B.Tests/B.Tests.csproj"}, fmt_subjects)

        # H16: `_run_one_with_evidence` preserves `cleanup.py gate --` wrapper on Cargo workspace commands!
        seen_cmds = []
        wrapped_item = {
            "check": "rust.lint.default", "subject": "", "cwd": ".", "filter": None,
            "command": [
                "python3", "-B", "tools/validation/cleanup.py", "gate", "--",
                "cargo", "clippy", "--manifest-path", "native/Cargo.toml", "--workspace", "--all-targets",
            ],
        }
        fake_manifest = {
            "allowed_skips": {},
            "checks": {
                "rust.lint.default": {
                    "id": "rust.lint.default", "command": wrapped_item["command"],
                    "features": ["default"], "projects": ["native/ravia_native/Cargo.toml"],
                }
            },
        }
        child_log = self.repo.root / "artifacts/h16-child.log"
        ev_path = self.repo.root / "artifacts/h16.evidence.json"
        h16_clippy_log = "\n".join([
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_gpu", "kind": ["lib"]},
                        "features": [], "filenames": ["native/target/debug/deps/libravia_gpu-1.rmeta"]}),
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_three", "kind": ["lib"]},
                        "features": ["basisu", "default"], "filenames": ["native/target/debug/deps/libravia_three-2.rmeta"]}),
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_software", "kind": ["lib"]},
                        "features": [], "filenames": ["native/target/debug/deps/libravia_software-4.rmeta"]}),
            json.dumps({"reason": "compiler-artifact", "target": {"name": "ravia_native", "kind": ["cdylib"]},
                        "features": [],
                        "filenames": ["native/target/debug/deps/libravia_native-3.rmeta"]}),
            "Finished dev",
        ]) + "\n"
        code, ev = keep_results._run_one_with_evidence(
            self.repo.root, wrapped_item, fake_manifest, {}, child_log, ev_path, "run-h16",
            lambda cmd, cwd, env, lf: (
                seen_cmds.append(list(cmd)),
                lf.write_text(h16_clippy_log, encoding="utf-8"),
                0,
            )[2],
        )
        self.assertEqual(0, code)
        self.assertTrue(ev["ok"], ev)
        self.assertEqual(["python3", "-B", "tools/validation/cleanup.py", "gate", "--"], seen_cmds[0][:5])
        self.assertIn("--message-format=json-render-diagnostics", seen_cmds[0])

    def test_h2_round3_import_cannot_relabel_diagnostic_or_unframed_log_as_integration(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)

        # 1. Run docs.build in task mode on a topic branch; switch to main with identical tree ->
        # importing its archived log with `record --mode integration` MUST FAIL!
        self.repo.git("checkout", "-b", "topic-relabel")
        diag_ledger_p = self.repo.root / "artifacts/r3-diag.json"
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            _, diag_ran = keep_results.execute_remaining(
                self.repo.root, diag_ledger_p, self.repo.root / "artifacts/r3-diag-logs",
                mode="task", allow_unverified_base=True, only=["docs.build"],
                execute_fn=lambda cmd, cwd, env, lf: (lf.write_text("docs ok\n", encoding="utf-8"), 0)[1],
            )
        diag_log = self.repo.root / diag_ran[0]["log"]
        self.repo.git("checkout", "main")

        fresh_ledger = self.repo.root / "artifacts/r3-fresh.json"
        err = io.StringIO()
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stderr(err):
            rc = keep_results.main([
                "--root", str(self.repo.root), "record", "--mode", "integration",
                "--ledger", str(fresh_ledger), "--check", "docs.build",
                "--log", str(diag_log), "--tree-before", tree, "--tree-after", tree,
                "--exit-code", "0", "--", "make", "docs",
            ])
        self.assertEqual(2, rc)
        self.assertIn("--log provenance rejected", err.getvalue())

        # 2. Importing a raw/unframed log with `--mode integration` MUST FAIL!
        raw_log = self.repo.write("artifacts/logs/raw.log", "docs ok\n")
        err2 = io.StringIO()
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stderr(err2):
            rc2 = keep_results.main([
                "--root", str(self.repo.root), "record", "--mode", "integration",
                "--ledger", str(fresh_ledger), "--check", "docs.build",
                "--log", str(raw_log), "--tree-before", tree, "--tree-after", tree,
                "--exit-code", "0", "--", "make", "docs",
            ])
        self.assertEqual(2, rc2)
        self.assertIn("[keep-results-meta]", err2.getvalue())

        # 3. Importing the raw log with `--mode task` succeeds as diagnostic only and stays uncertifiable!
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            rc3 = keep_results.main([
                "--root", str(self.repo.root), "record", "--mode", "task",
                "--ledger", str(fresh_ledger), "--check", "docs.build",
                "--log", str(raw_log), "--tree-before", tree, "--tree-after", tree,
                "--exit-code", "0", "--", "make", "docs",
            ])
        self.assertEqual(0, rc3)
        saved = keep_results.load_ledger(fresh_ledger)
        self.assertIsNone(saved["verified_ref"])
        self.assertFalse(saved["runs"][0]["certifiable_run"])

    def test_h5_round3_incomplete_coverage_and_forged_trx_native_record_rejected(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)
        manifest = planner.load_manifest(self.repo.root)
        valid_cov = json.loads(self._write_ci_coverage().read_text(encoding="utf-8"))
        self.assertEqual([], keep_results.validate_ci_coverage_payload(valid_cov, manifest))

        # Missing counters, string counters, bool counters, >100%, wrong config, missing run_id, wrong suites -> ALL rejected!
        for label, bad_cov in (
            ("missing counters", {k: v for k, v in valid_cov.items() if k not in ("covered", "valid")}),
            ("string covered", {**valid_cov, "covered": "1", "valid": 100}),
            ("bool covered", {**valid_cov, "covered": True, "valid": True}),
            ("over 100 percent", {**valid_cov, "covered": 105, "valid": 100}),
            ("wrong configuration", {**valid_cov, "configuration": "Release"}),
            ("missing inner run_id", {k: v for k, v in valid_cov.items() if k != "run_id"}),
            ("missing suite in suites", {**valid_cov, "suites": ["A.Tests"]}),
        ):
            with self.subTest(case=label):
                self.assertTrue(keep_results.validate_ci_coverage_payload(bad_cov, manifest), label)

        # Also prove reuse rejects ci.full if archived coverage has covered="1" or mismatched coverage_run_id!
        ledger = self._seed_full_pass(tree)
        ev_p = self.repo.root / ledger["runs"][0]["evidence_path"]
        ev_d = json.loads(ev_p.read_text(encoding="utf-8"))
        ev_d["coverage_run_id"] = "wrong-inner-id"
        ev_p.write_text(json.dumps(ev_d, indent=2), encoding="utf-8")
        ledger["runs"][0]["evidence_sha256"] = keep_results.sha256_file(ev_p)
        plan_bad_cid = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertIn("ci.full", {i["check"] for i in plan_bad_cid["run"]})

        # TRX archived evidence missing `native_flavor_record` or contradicting expected mode MUST fail!
        cmd_b = ["make", "test-lane", "PROJECT=tests/B.Tests/B.Tests.csproj"]
        rec_b = self._make_record("test.b", tree, cmd_b, run_id="run-b-forged")
        env_sha = keep_results.environment_sha256(FAKE_ENV)
        for bad_name, nrec in (
            ("missing native_flavor_record", None),
            ("contradicting flavor", {"flavor": "ManagedOnly", "mode": "Source", "library": "x",
                                      "sha256": "a" * 64, "verified_by": "symbols", "problems": []}),
            ("missing sha256 on Source", {"flavor": "default", "mode": "Source", "library": "x",
                                          "sha256": None, "verified_by": "symbols", "problems": []}),
        ):
            with self.subTest(trx_case=bad_name):
                ev_b = self.repo.write(f"artifacts/logs/ev-{bad_name.replace(' ', '_')}.json", json.dumps({
                    "schema_version": keep_results.SCHEMA_VERSION,
                    "run_id": "run-b-forged", "check": "test.b", "subject": "",
                    "run_mode": "integration", "certifiable_run": True, "branch": "main",
                    "verified_sha": self.base_sha, "baseline_sha": self.base_sha, "env_sha256": env_sha,
                    "command": cmd_b, "cwd": ".", "filter": None, "source": "trx", "exit_code": 0,
                    "ok": True, "problems": [], "executed": 1, "native_flavor": "default",
                    "native_flavor_record": nrec,
                    "tree_before": tree, "tree_after": tree, "log_sha256": rec_b["log_sha256"],
                }))
                probe = {**rec_b, "evidence_path": str(ev_b), "evidence_sha256": keep_results.sha256_file(ev_b), "evidence_ok": True}
                err_msg = keep_results._verify_archived_evidence(
                    self.repo.root, probe, {"check": "test.b", "subject": "", "command": cmd_b, "cwd": ".", "filter": None},
                    manifest["checks"]["test.b"], manifest=manifest,
                    mode="integration", baseline_verified_sha=self.base_sha, expected_env_sha=env_sha,
                )
                self.assertIsNotNone(err_msg, bad_name)

    def test_h8_round3_inserting_method_inside_inlinedata_group_forces_ci_rerun(self):
        base_theory = (
            "namespace A.Tests;\npublic class ATests {\n"
            "  [InlineData(0)]\n"
            "  [Theory]\n"
            "  [InlineData(1)]\n"
            "  public void Existing(int x) { Assert.True(x >= 0); }\n"
            "}\n"
        )
        self.repo.write("tests/A.Tests/ATests.cs", base_theory)
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree0 = keep_results.compute_tree_hash(self.repo.root)
        ledger = self._seed_full_pass(tree0)

        # Attack: insert `[Xunit.Theory] public void Added(int x)` right after `[InlineData(0)]`, stealing case 0!
        stolen_case = (
            "namespace A.Tests;\npublic class ATests {\n"
            "  [InlineData(0)]\n"
            "  [Xunit.Theory]\n"
            "  public void Added(int x) { Assert.Equal(0, x); }\n"
            "  [Theory]\n"
            "  [InlineData(1)]\n"
            "  public void Existing(int x) { Assert.True(x >= 0); }\n"
            "}\n"
        )
        self.repo.write("tests/A.Tests/ATests.cs", stolen_case)
        plan_bad = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertIn("ci.full", {i["check"] for i in plan_bad["run"]})

        # Clean insertion AFTER `Existing`'s closing brace still keeps ci.full!
        clean_add = (
            "namespace A.Tests;\npublic class ATests {\n"
            "  [InlineData(0)]\n"
            "  [Theory]\n"
            "  [InlineData(1)]\n"
            "  public void Existing(int x) { Assert.True(x >= 0); }\n"
            "  [Fact]\n"
            "  public void CleanAdded() { Assert.True(true); }\n"
            "}\n"
        )
        self.repo.write("tests/A.Tests/ATests.cs", clean_add)
        plan_ok = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        self.assertIn("ci.full", {i["check"] for i in plan_ok["keep"]})
        self.assertIn("test.a", {i["check"] for i in plan_ok["run"]})

    def test_h15_and_m16_round3_mid_command_hidden_file_disqualifies_and_canceled_stage_passes(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        # H15: locally excluded src file appearing DURING docs.build disqualifies the saved record durably!
        exclude_file = self.repo.root / ".git/info/exclude"
        exclude_file.write_text("src/A/HiddenMid.cs\n", encoding="utf-8")
        ledger_p = self.repo.root / "artifacts/h15-mid.json"
        hidden_p = self.repo.root / "src/A/HiddenMid.cs"

        def exec_spawning_hidden(cmd, cwd, env, lf):
            lf.write_text("docs ok\n", encoding="utf-8")
            if cmd == ["make", "docs"]:
                hidden_p.write_text("namespace A; public class HiddenMid {}\n", encoding="utf-8")
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_mid, ran_mid = keep_results.execute_remaining(
                self.repo.root, ledger_p, self.repo.root / "artifacts/h15-mid-logs",
                only=["docs.build"], execute_fn=exec_spawning_hidden,
            )
        self.assertEqual("stale", ran_mid[0]["status"])
        self.assertFalse(ran_mid[0]["certifiable_run"])
        self.assertTrue(plan_mid["reconciliation"]["tree_drifted"])

        # Remove the hidden file and re-plan against the SAME ledger -> docs.build MUST NOT be reused!
        hidden_p.unlink()
        exclude_file.write_text("", encoding="utf-8")
        reloaded = keep_results.load_ledger(ledger_p)
        plan_after = keep_results.build_keep_plan(self.repo.root, reloaded, current_env=FAKE_ENV)
        self.assertIn("docs.build", {i["check"] for i in plan_after["run"]})
        self.assertNotIn("docs.build", {k["check"] for k in plan_after["keep"]})

        # M16: stage an edit and restore the working copy to baseline (index dirty, net tree unchanged) -> MUST NOT abort!
        orig_alpha = (self.repo.root / "src/A/Alpha.cs").read_text(encoding="utf-8")
        self.repo.write("src/A/Alpha.cs", "namespace A; public class Alpha { public static int X() => 555; }\n")
        self.repo.git("add", "src/A/Alpha.cs")
        self.repo.write("src/A/Alpha.cs", orig_alpha)
        tree_now = keep_results.compute_tree_hash(self.repo.root)
        _snap, anomalies = keep_results._check_live_checkout_anomalies(self.repo.root, None, tree_now)
        self.assertEqual([], anomalies)

    def test_m17_round3_failed_restored_shell_script_can_reverify_and_close(self):
        manifest = _manifest_payload()
        manifest["templates"]["shell"] = "text.shell-syntax"
        manifest["checks"].append({
            "id": "text.shell-syntax",
            "command": ["bash", "tools/validation/textcheck.sh", "syntax", "{files}"],
            "tools": [],
        })
        manifest["modules"].append({
            "id": "scripts", "layer": "Tooling & Verification", "owner": "B",
            "inputs": ["scripts/**"], "checks": ["text.whitespace"],
        })
        self.repo.write("tools/validation/modules.json", json.dumps(manifest, indent=2))
        self.repo.write("scripts/check.sh", "#!/usr/bin/env bash\necho ok\n")
        sha = self.repo.commit("add shell check")
        self.repo.git("update-ref", changes.VERIFIED_REF, sha)

        # Edit script with bad syntax -> run text.shell-syntax (fails!), then restore script to baseline & annotate cause!
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        self.repo.write("scripts/check.sh", "#!/usr/bin/env bash\nif then\n")
        ledger_p = self.repo.root / "artifacts/m17.json"
        log_dir = self.repo.root / "artifacts/m17-logs"

        def exec_script(cmd, cwd, env, lf):
            if cmd == ["make", "ci"]:
                self._write_ci_coverage()
            elif cmd == ["make", "pack"]:
                self._write_feed(("Ravia.0.1.0.nupkg",))
            lf.write_text(f"ran {cmd}\n", encoding="utf-8")
            if cmd[:3] == ["bash", "tools/validation/textcheck.sh", "syntax"]:
                content = (self.repo.root / "scripts/check.sh").read_text(encoding="utf-8")
                return 0 if "echo ok" in content else 1
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            keep_results.execute_remaining(
                self.repo.root, ledger_p, log_dir, no_keep=True, execute_fn=exec_script
            )
        # Restore scripts/check.sh to baseline -> text.shell-syntax drops out of ordinary plan!
        self.repo.write("scripts/check.sh", "#!/usr/bin/env bash\necho ok\n")
        with contextlib.redirect_stdout(io.StringIO()):
            rc_ann = keep_results.main([
                "--root", str(self.repo.root), "annotate-failure",
                "--ledger", str(ledger_p), "--check", "text.shell-syntax",
                "--cause", "reverted broken script syntax",
            ])
        self.assertEqual(0, rc_ann)

        # Plan MUST preserve scripts/check.sh scope and schedule text.shell-syntax for re-verification!
        ledger_mid = keep_results.load_ledger(ledger_p)
        plan_recheck = keep_results.build_keep_plan(self.repo.root, ledger_mid, current_env=FAKE_ENV)
        sh_items = [i for i in plan_recheck["run"] if i["check"] == "text.shell-syntax"]
        self.assertEqual(1, len(sh_items))
        self.assertEqual(["bash", "tools/validation/textcheck.sh", "syntax", "scripts/check.sh"], sh_items[0]["command"])

        # Execute remaining -> re-verifies scripts/check.sh, closes the open failure, and completes cleanly!
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_done, ran_done = keep_results.execute_remaining(
                self.repo.root, ledger_p, log_dir, execute_fn=exec_script
            )
        self.assertIn("text.shell-syntax", [r["check"] for r in ran_done])
        self.assertEqual([], plan_done["reconciliation"]["open_unexplained_failures"])
        self.assertTrue(plan_done["reconciliation"]["complete_for_final_tree"], plan_done["reconciliation"])

    def test_m18_round3_diagnostic_run_cli_exits_zero_yet_stays_non_certifiable(self):
        # Create an untested commit on main so baseline is unverified unless --allow-unverified-base is passed.
        self.repo.write("doc/notes.md", "# Unverified commit\n")
        self.repo.commit("unverified")
        self.repo.write("doc/notes.md", "# Unverified working edit\n")
        ledger_p = self.repo.root / "artifacts/m18.json"
        log_dir = self.repo.root / "artifacts/m18-logs"

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                patch.object(keep_results.runner, "stream",
                             side_effect=lambda cmd, cwd, env, lf: (lf.write_text("ok\n", encoding="utf-8"), 0)[1]), \
                contextlib.redirect_stdout(io.StringIO()):
            rc = keep_results.main([
                "--root", str(self.repo.root), "run",
                "--mode", "integration", "--allow-unverified-base", "--base", "HEAD",
                "--ledger", str(ledger_p), "--log-dir", str(log_dir),
            ])
        self.assertEqual(0, rc)
        saved = keep_results.load_ledger(ledger_p)
        self.assertIsNone(saved["verified_ref"])
        self.assertTrue(saved["runs"])
        self.assertTrue(all(not r["certifiable_run"] for r in saved["runs"]))

        # Diagnostic records from that run MUST remain ineligible for integration reuse!
        plan_int = keep_results.build_keep_plan(self.repo.root, saved, current_env=FAKE_ENV)
        self.assertEqual([], plan_int["keep"])

    def test_h21_round4_import_binds_execution_time_feed_and_external_hashes(self):
        manifest = _manifest_payload()
        manifest["full_integration"].extend(["package.pack-optional", "android.adapter-consumers"])
        manifest["checks"].extend([
            {"id": "package.pack-optional", "stage": "integration", "on": "direct",
             "command": ["tools/pack-nuget.sh", "--include-audio"], "projects": ["src/B/B.csproj"], "tools": []},
            {"id": "android.adapter-consumers", "stage": "integration", "on": "direct",
             "command": ["python3", "verify.py"], "projects": ["src/B/B.csproj"],
             "depends": ["package.pack-optional"],
             "tools": ["python3", "artifacts/nuget-pre-dx3", "artifacts/dx3/w1/nuget-pre-dx3.sha256"]},
        ])
        self.repo.write("tools/validation/modules.json", json.dumps(manifest, indent=2))
        sha = self.repo.commit("add adapter consumer external inputs")
        self.repo.git("update-ref", changes.VERIFIED_REF, sha)

        # Create initial Feed B + frozen manifest on disk.
        self.repo.write("artifacts/nuget-pre-dx3/Ravia.0.1.0.nupkg", "orig-ref-pkg")
        self.repo.write("artifacts/dx3/w1/nuget-pre-dx3.sha256", "orig-manifest-hash\n")
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)

        orig_ext = keep_results.compute_external_inputs(
            self.repo.root, ["artifacts/nuget-pre-dx3", "artifacts/dx3/w1/nuget-pre-dx3.sha256"]
        )
        ledger_p = self.repo.root / "artifacts/h21-orig.json"

        def exec_h21(cmd, cwd, env, lf):
            if cmd == ["make", "ci"]:
                self._write_ci_coverage()
            elif cmd == ["make", "pack"]:
                self._write_feed(("Ravia.0.1.0.nupkg",))
            elif cmd == ["tools/pack-nuget.sh", "--include-audio"]:
                self._write_feed(("Ravia.0.1.0.nupkg", "Ravia.Audio.Android.0.1.0.nupkg"))
            lf.write_text("ok\n", encoding="utf-8")
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            _, ran = keep_results.execute_remaining(
                self.repo.root, ledger_p, self.repo.root / "artifacts/h21-logs",
                no_keep=True, execute_fn=exec_h21,
            )
        by_cid = {r["check"]: r for r in ran}
        pack_rec = by_cid["package.pack"]
        cons_rec = by_cid["android.adapter-consumers"]
        orig_def_digest = pack_rec["feed_digest"]
        orig_opt_digest = cons_rec["feed_producer_digest"]

        # Mutate BOTH Feed B reference files AND replace artifacts/nuget with different packages!
        self.repo.write("artifacts/nuget-pre-dx3/Ravia.0.1.0.nupkg", "REPLACED-ref-pkg")
        self.repo.write("artifacts/dx3/w1/nuget-pre-dx3.sha256", "REPLACED-manifest-hash\n")
        new_opt_feed = self._write_feed(("Ravia.0.1.0.nupkg", "Ravia.Extra.0.1.0.nupkg"))

        # Import unchanged android.adapter-consumers archive into a FRESH ledger -> MUST record ORIGINAL hashes!
        fresh_ledger = self.repo.root / "artifacts/h21-fresh.json"
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            rc_imp = keep_results.main([
                "--root", str(self.repo.root), "record", "--mode", "integration",
                "--ledger", str(fresh_ledger), "--check", "android.adapter-consumers",
                "--log", str(self.repo.root / cons_rec["log"]),
                "--tree-before", tree, "--tree-after", tree, "--exit-code", "0",
                "--", "python3", "verify.py",
            ])
        self.assertEqual(0, rc_imp)
        imported_cons = keep_results.load_ledger(fresh_ledger)["runs"][0]
        self.assertEqual(orig_ext, imported_cons["external_inputs"])
        self.assertEqual(orig_opt_digest, imported_cons["feed_producer_digest"])
        # Because live reference files changed, planning against the imported ledger MUST rerun android.adapter-consumers!
        plan_after = keep_results.build_keep_plan(self.repo.root, keep_results.load_ledger(fresh_ledger), current_env=FAKE_ENV)
        self.assertIn("android.adapter-consumers", {i["check"] for i in plan_after["run"]})
        self.assertNotIn("android.adapter-consumers", {k["check"] for k in plan_after["keep"]})

        # Import older package.pack archive while artifacts/nuget holds newer optional packages -> MUST preserve original manifest!
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            rc_pack = keep_results.main([
                "--root", str(self.repo.root), "record", "--mode", "integration",
                "--ledger", str(fresh_ledger), "--check", "package.pack",
                "--log", str(self.repo.root / pack_rec["log"]),
                "--tree-before", tree, "--tree-after", tree, "--exit-code", "0",
                "--", "make", "pack",
            ])
        self.assertEqual(0, rc_pack)
        imported_pack = keep_results.load_ledger(fresh_ledger)["runs"][-1]
        self.assertEqual(orig_def_digest, imported_pack["feed_digest"])
        self.assertNotEqual(new_opt_feed["digest"], imported_pack["feed_digest"])
        self.assertEqual(["Ravia.0.1.0.nupkg"], sorted(imported_pack["feed_packages"]))

        # Passing a contradicting --feed-digest on import MUST be rejected!
        err_fd = io.StringIO()
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stderr(err_fd):
            rc_bad = keep_results.main([
                "--root", str(self.repo.root), "record", "--mode", "integration",
                "--ledger", str(self.repo.root / "artifacts/h21-bad.json"), "--check", "android.adapter-consumers",
                "--log", str(self.repo.root / cons_rec["log"]), "--feed-digest", new_opt_feed["digest"],
                "--tree-before", tree, "--tree-after", tree, "--exit-code", "0",
                "--", "python3", "verify.py",
            ])
        self.assertEqual(2, rc_bad)
        self.assertIn("contradicts archived", err_fd.getvalue())

    def test_h22_round4_reconstructed_and_widened_commands_preserve_cleanup_wrapper(self):
        manifest = _manifest_payload()
        for ck in manifest["checks"]:
            if ck["id"] == "fmt.managed":
                ck["cleanup"] = "gate"
        manifest["checks"].append({
            "id": "android.source-and-pack", "stage": "integration", "on": "direct", "cleanup": "gate",
            "command": ["python3", "-B", "tests/AndroidHostConsumers/verify.py", "source-and-pack"],
            "projects": ["src/B/B.csproj"], "tools": [],
        })
        for mod in manifest["modules"]:
            if mod["id"] == "mod-b":
                mod["integration"] = ["android.source-and-pack"]
        self.repo.write("tools/validation/modules.json", json.dumps(manifest, indent=2))
        self.repo.write("tests/A.Tests/ATests2.cs", "namespace A.Tests;\npublic class ATests2 { [Fact] public void Ok() {} }\n")
        sha = self.repo.commit("add cleanup gate checks")
        self.repo.git("update-ref", changes.VERIFIED_REF, sha)

        # 1. Fail android.source-and-pack, revert src/B so it drops from ordinary plan, annotate -> MUST keep cleanup.py gate --!
        self.repo.write("doc/notes.md", "# wave doc\n")
        tree_now = keep_results.compute_tree_hash(self.repo.root)
        ledger = keep_results.empty_ledger(verified_ref=sha, environment=FAKE_ENV)
        ledger["runs"].append(self._make_record(
            "android.source-and-pack", tree_now,
            ["python3", "-B", "tests/AndroidHostConsumers/verify.py", "source-and-pack"],
            run_id="run-asp-fail", status="failed", failure_cause="fixed android probe", base_sha=sha,
        ))
        plan_drop = keep_results.build_keep_plan(self.repo.root, ledger, current_env=FAKE_ENV)
        asp_items = [i for i in plan_drop["run"] if i["check"] == "android.source-and-pack"]
        self.assertEqual(1, len(asp_items))
        self.assertEqual(
            ["python3", "-B", "tools/validation/cleanup.py", "gate", "--",
             "python3", "-B", "tests/AndroidHostConsumers/verify.py", "source-and-pack"],
            asp_items[0]["command"],
        )

        # 2. Fail fmt.managed on ATests.cs, restore ATests.cs, edit ATests2.cs, annotate -> widened command MUST keep cleanup.py gate --!
        self.repo.write(
            "tests/A.Tests/ATests2.cs",
            "namespace A.Tests;\npublic class ATests2 { [Fact] public void Ok() {} [Fact] public void Ok2() {} }\n",
        )
        tree_fmt = keep_results.compute_tree_hash(self.repo.root)
        ledger_fmt = keep_results.empty_ledger(verified_ref=sha, environment=FAKE_ENV)
        ledger_fmt["runs"].append(self._make_record(
            "fmt.managed", tree_fmt,
            ["dotnet", "format", "tests/A.Tests/A.Tests.csproj", "--verify-no-changes", "--include", "tests/A.Tests/ATests.cs"],
            subject="tests/A.Tests/A.Tests.csproj", run_id="run-fmt-fail", status="failed",
            failure_cause="reverted unformatted edit", base_sha=sha,
        ))
        plan_fmt = keep_results.build_keep_plan(self.repo.root, ledger_fmt, mode="task", current_env=FAKE_ENV)
        fmt_items = [i for i in plan_fmt["run"] if i["check"] == "fmt.managed" and i["subject"] == "tests/A.Tests/A.Tests.csproj"]
        self.assertEqual(1, len(fmt_items))
        self.assertEqual(["python3", "-B", "tools/validation/cleanup.py", "gate", "--"], fmt_items[0]["command"][:5])
        self.assertIn("tests/A.Tests/ATests.cs", fmt_items[0]["command"])
        self.assertIn("tests/A.Tests/ATests2.cs", fmt_items[0]["command"])

    def test_h23_round4_restored_consumer_gets_dependencies_and_feed_binding(self):
        manifest = _manifest_payload()
        manifest["checks"].extend([
            {"id": "android.source-and-pack", "stage": "integration", "on": "direct",
             "command": ["python3", "asp.py"], "projects": ["src/B/B.csproj"], "tools": []},
            {"id": "package.pack-optional", "stage": "integration", "on": "direct",
             "command": ["tools/pack-nuget.sh", "--include-audio"], "projects": ["src/B/B.csproj"], "tools": []},
            {"id": "android.adapter-consumers", "stage": "integration", "on": "direct",
             "command": ["python3", "adapter_verify.py"], "projects": ["src/B/B.csproj"],
             "depends": ["android.source-and-pack", "package.pack-optional"], "tools": []},
        ])
        self.repo.write("tools/validation/modules.json", json.dumps(manifest, indent=2))
        sha = self.repo.commit("add restored consumer deps")
        self.repo.git("update-ref", changes.VERIFIED_REF, sha)

        # Only doc/notes.md is changed (so android.adapter-consumers dropped out of ordinary plan).
        self.repo.write("doc/notes.md", "# Only doc edit remains\n")
        tree = keep_results.compute_tree_hash(self.repo.root)

        # Case A: No feed on disk -> restored android.adapter-consumers MUST schedule android.source-and-pack + package.pack-optional FIRST!
        ledger_a = keep_results.empty_ledger(verified_ref=sha, environment=FAKE_ENV)
        ledger_a["runs"].append(self._make_record(
            "android.adapter-consumers", tree, ["python3", "adapter_verify.py"],
            run_id="run-aac-fail", status="failed", failure_cause="reverted bad adapter edit", base_sha=sha,
        ))
        ledger_a_p = self.repo.root / "artifacts/h23-a.json"
        keep_results.save_ledger(ledger_a_p, ledger_a)

        def exec_h23(cmd, cwd, env, lf):
            if cmd == ["tools/pack-nuget.sh", "--include-audio"]:
                self._write_feed(("Ravia.0.1.0.nupkg", "Ravia.Audio.Android.0.1.0.nupkg"))
            lf.write_text("ok\n", encoding="utf-8")
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_a, ran_a = keep_results.execute_remaining(
                self.repo.root, ledger_a_p, self.repo.root / "artifacts/h23-a-logs", execute_fn=exec_h23
            )
        ran_order = [r["check"] for r in ran_a]
        self.assertIn("android.source-and-pack", ran_order)
        self.assertIn("package.pack-optional", ran_order)
        self.assertIn("android.adapter-consumers", ran_order)
        self.assertLess(ran_order.index("android.source-and-pack"), ran_order.index("android.adapter-consumers"))
        self.assertLess(ran_order.index("package.pack-optional"), ran_order.index("android.adapter-consumers"))
        self.assertTrue(all(r["status"] == "passed" for r in ran_a), ran_a)
        self.assertTrue(plan_a["reconciliation"]["complete_for_final_tree"], plan_a["reconciliation"])

        # Case B: Valid kept feed already on disk -> restored package.verify MUST receive expected_feed_digest and pass directly!
        def_feed = self._write_feed(("Ravia.0.1.0.nupkg",))
        ledger_b = keep_results.empty_ledger(verified_ref=sha, environment=FAKE_ENV)
        ledger_b["runs"].append(self._make_record("package.pack", tree, ["make", "pack"], base_sha=sha, feed_info=def_feed))
        ledger_b["runs"].append(self._make_record(
            "text.whitespace", tree, ["bash", "tools/validation/textcheck.sh", "whitespace", sha], base_sha=sha
        ))
        ledger_b["runs"].append(self._make_record(
            "package.verify", tree, ["make", "verify-nuget"],
            run_id="run-pv-fail", status="failed", failure_cause="fixed nuspec", base_sha=sha,
        ))
        ledger_b_p = self.repo.root / "artifacts/h23-b.json"
        keep_results.save_ledger(ledger_b_p, ledger_b)
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_b, ran_b = keep_results.execute_remaining(
                self.repo.root, ledger_b_p, self.repo.root / "artifacts/h23-b-logs", execute_fn=exec_h23
            )
        self.assertEqual(["package.verify"], [r["check"] for r in ran_b])
        self.assertEqual("passed", ran_b[0]["status"])
        self.assertEqual(def_feed["digest"], ran_b[0]["feed_producer_digest"])
        self.assertTrue(plan_b["reconciliation"]["complete_for_final_tree"], plan_b["reconciliation"])

    def test_h24_round4_postflight_disqualification_propagates_to_archives_and_blocks_import(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        tree = keep_results.compute_tree_hash(self.repo.root)
        exclude_file = self.repo.root / ".git/info/exclude"
        exclude_file.write_text("src/A/LateHidden.cs\n", encoding="utf-8")
        hidden_p = self.repo.root / "src/A/LateHidden.cs"

        # Check 1 (ci.full) and Check 2 (docs.build) run: ci.full passes cleanly, THEN docs.build spawns
        # a locally excluded hidden source file that persists through final postflight!
        ledger_p = self.repo.root / "artifacts/h24.json"

        def exec_h24(cmd, cwd, env, lf):
            if cmd == ["make", "ci"]:
                self._write_ci_coverage()
            elif cmd == ["make", "docs"]:
                hidden_p.write_text("namespace A; public class LateHidden {}\n", encoding="utf-8")
            lf.write_text("ok\n", encoding="utf-8")
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            _, ran = keep_results.execute_remaining(
                self.repo.root, ledger_p, self.repo.root / "artifacts/h24-logs",
                only=["ci.full", "docs.build"], execute_fn=exec_h24,
            )
        ci_rec = next(r for r in ran if r["check"] == "ci.full")
        self.assertEqual("stale", ci_rec["status"])
        self.assertFalse(ci_rec["certifiable_run"])

        # Verify on-disk archive log AND evidence.json were BOTH invalidated!
        meta = keep_results.parse_archived_log_meta(self.repo.root / ci_rec["log"])
        self.assertEqual("stale", meta["status"])
        self.assertFalse(meta["certifiable_run"])
        ev_disk = json.loads((self.repo.root / ci_rec["evidence_path"]).read_text(encoding="utf-8"))
        self.assertFalse(ev_disk["ok"])
        self.assertFalse(ev_disk["certifiable_run"])

        # Remove the hidden file and try to import ci.full's archive into a FRESH ledger -> MUST FAIL!
        hidden_p.unlink()
        exclude_file.write_text("", encoding="utf-8")
        err_imp = io.StringIO()
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stderr(err_imp):
            rc = keep_results.main([
                "--root", str(self.repo.root), "record", "--mode", "integration",
                "--ledger", str(self.repo.root / "artifacts/h24-fresh.json"), "--check", "ci.full",
                "--log", str(self.repo.root / ci_rec["log"]),
                "--evidence", str(self.repo.root / ci_rec["evidence_path"]),
                "--tree-before", tree, "--tree-after", tree, "--exit-code", "0",
                "--", "make", "ci",
            ])
        self.assertEqual(2, rc)
        self.assertIn("--log provenance rejected", err_imp.getvalue())

    def test_m19_round4_harmless_record_edit_during_ci_keeps_ci_passed_and_aborts_next(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        ledger_p = self.repo.root / "artifacts/m19.json"

        def exec_harmless_during_ci(cmd, cwd, env, lf):
            if cmd == ["make", "ci"]:
                self._write_ci_coverage()
                # Add a harmless non-input record file during ci.full!
                self.repo.write("doc/build-improvement/wave-log.md", "# wave log entry\n")
            lf.write_text("ok\n", encoding="utf-8")
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_run, ran = keep_results.execute_remaining(
                self.repo.root, ledger_p, self.repo.root / "artifacts/m19-logs",
                only=["ci.full", "docs.build"], execute_fn=exec_harmless_during_ci,
            )
        # ci.full stayed PASSED and certifiable, while docs.build was aborted cleanly before starting!
        self.assertEqual(["ci.full"], [r["check"] for r in ran])
        self.assertEqual("passed", ran[0]["status"])
        self.assertTrue(ran[0]["certifiable_run"])
        self.assertTrue(plan_run["reconciliation"]["tree_drifted"])

        # Re-planning on the final tree KEEPS ci.full with ZERO unexplained failures!
        reloaded = keep_results.load_ledger(ledger_p)
        plan_next = keep_results.build_keep_plan(self.repo.root, reloaded, current_env=FAKE_ENV)
        self.assertIn("ci.full", {k["check"] for k in plan_next["keep"]})
        self.assertEqual([], plan_next["open_unexplained_failures"])

        # Contrast: editing a real source file DURING ci.full STILL marks ci.full stale!
        ledger_bad_p = self.repo.root / "artifacts/m19-bad.json"

        def exec_src_during_ci(cmd, cwd, env, lf):
            if cmd == ["make", "ci"]:
                self._write_ci_coverage()
                self.repo.write("src/A/Alpha.cs", "namespace A; public class Alpha { public static int X() => 77; }\n")
            lf.write_text("ok\n", encoding="utf-8")
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            _, ran_bad = keep_results.execute_remaining(
                self.repo.root, ledger_bad_p, self.repo.root / "artifacts/m19-bad-logs",
                only=["ci.full"], execute_fn=exec_src_during_ci,
            )
        self.assertEqual("stale", ran_bad[0]["status"])
        self.assertFalse(ran_bad[0]["certifiable_run"])

    def test_m20_round4_widened_shell_scopes_reconcile_for_mixed_and_two_dropped_failures(self):
        manifest = _manifest_payload()
        manifest["templates"]["shell"] = "text.shell-syntax"
        manifest["checks"].append({
            "id": "text.shell-syntax",
            "command": ["bash", "tools/validation/textcheck.sh", "syntax", "{files}"],
            "tools": [],
        })
        manifest["modules"].append({
            "id": "scripts", "layer": "Tooling & Verification", "owner": "B",
            "inputs": ["scripts/**"], "checks": ["text.whitespace"],
        })
        self.repo.write("tools/validation/modules.json", json.dumps(manifest, indent=2))
        self.repo.write("scripts/a.sh", "#!/usr/bin/env bash\necho a\n")
        self.repo.write("scripts/b.sh", "#!/usr/bin/env bash\necho b\n")
        sha = self.repo.commit("add two scripts")
        self.repo.git("update-ref", changes.VERIFIED_REF, sha)

        def exec_ok(cmd, cwd, env, lf):
            if cmd == ["make", "ci"]:
                self._write_ci_coverage()
            lf.write_text("ok\n", encoding="utf-8")
            return 0

        # 1. Mixed case: failed on a.sh (restored + annotated), b.sh currently edited -> ONE run of [a.sh, b.sh] reconciles!
        self.repo.write("scripts/b.sh", "#!/usr/bin/env bash\necho b2\n")
        tree_mix = keep_results.compute_tree_hash(self.repo.root)
        ledger_mix = keep_results.empty_ledger(verified_ref=sha, environment=FAKE_ENV)
        ledger_mix["runs"].append(self._make_record(
            "text.shell-syntax", tree_mix, ["bash", "tools/validation/textcheck.sh", "syntax", "scripts/a.sh"],
            run_id="sh-fail-a", status="failed", failure_cause="reverted a.sh", base_sha=sha,
        ))
        ledger_mix_p = self.repo.root / "artifacts/m20-mix.json"
        keep_results.save_ledger(ledger_mix_p, ledger_mix)
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_mix, ran_mix = keep_results.execute_remaining(
                self.repo.root, ledger_mix_p, self.repo.root / "artifacts/m20-mix-logs", execute_fn=exec_ok
            )
        sh_ran = [r for r in ran_mix if r["check"] == "text.shell-syntax"]
        self.assertEqual(1, len(sh_ran))
        self.assertEqual(["bash", "tools/validation/textcheck.sh", "syntax", "scripts/a.sh", "scripts/b.sh"], sh_ran[0]["command"])
        self.assertTrue(plan_mix["reconciliation"]["complete_for_final_tree"], plan_mix["reconciliation"])
        self.assertEqual([], plan_mix["reconciliation"]["remaining_run"])

        # 2. Two separate dropped failures (Run 1 failed a.sh, Run 2 failed b.sh, BOTH restored & annotated) ->
        # ONE merged [a.sh, b.sh] run closes BOTH failures and reconciles cleanly!
        self.repo.write("scripts/b.sh", "#!/usr/bin/env bash\necho b\n")
        self.repo.write("doc/notes.md", "# doc only\n")
        tree_drop = keep_results.compute_tree_hash(self.repo.root)
        ledger_drop = keep_results.empty_ledger(verified_ref=sha, environment=FAKE_ENV)
        ledger_drop["runs"].append(self._make_record(
            "text.shell-syntax", tree_drop, ["bash", "tools/validation/textcheck.sh", "syntax", "scripts/a.sh"],
            run_id="sh-drop-a", status="failed", failure_cause="reverted a.sh", base_sha=sha,
        ))
        ledger_drop["runs"].append(self._make_record(
            "text.shell-syntax", tree_drop, ["bash", "tools/validation/textcheck.sh", "syntax", "scripts/b.sh"],
            run_id="sh-drop-b", status="failed", failure_cause="reverted b.sh", base_sha=sha,
        ))
        ledger_drop_p = self.repo.root / "artifacts/m20-drop.json"
        keep_results.save_ledger(ledger_drop_p, ledger_drop)
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_drop, ran_drop = keep_results.execute_remaining(
                self.repo.root, ledger_drop_p, self.repo.root / "artifacts/m20-drop-logs", execute_fn=exec_ok
            )
        sh_drop_ran = [r for r in ran_drop if r["check"] == "text.shell-syntax"]
        self.assertEqual(1, len(sh_drop_ran))
        self.assertEqual(["bash", "tools/validation/textcheck.sh", "syntax", "scripts/a.sh", "scripts/b.sh"], sh_drop_ran[0]["command"])
        self.assertEqual([], plan_drop["reconciliation"]["open_unexplained_failures"])
        self.assertTrue(plan_drop["reconciliation"]["complete_for_final_tree"], plan_drop["reconciliation"])

    def test_m21_round4_deleted_failed_script_closes_via_verified_scope_removed_resolution(self):
        manifest = _manifest_payload()
        manifest["templates"]["shell"] = "text.shell-syntax"
        manifest["checks"].append({
            "id": "text.shell-syntax",
            "command": ["bash", "tools/validation/textcheck.sh", "syntax", "{files}"],
            "tools": [],
        })
        manifest["modules"].append({
            "id": "scripts", "layer": "Tooling & Verification", "owner": "B",
            "inputs": ["scripts/**"], "checks": ["text.whitespace"],
        })
        self.repo.write("tools/validation/modules.json", json.dumps(manifest, indent=2))
        sha = self.repo.commit("add shell template for deletion test")
        self.repo.git("update-ref", changes.VERIFIED_REF, sha)

        # Add brand-new broken script scripts/bad.sh + harmless doc edit, fail text.shell-syntax, then DELETE scripts/bad.sh!
        self.repo.write("doc/notes.md", "# wave doc\n")
        self.repo.write("scripts/bad.sh", "#!/usr/bin/env bash\nif then\n")
        ledger_p = self.repo.root / "artifacts/m21.json"

        seen_cmds = []

        def exec_m21(cmd, cwd, env, lf):
            seen_cmds.append(list(cmd))
            if cmd == ["make", "ci"]:
                self._write_ci_coverage()
            lf.write_text("ran\n", encoding="utf-8")
            if cmd[:3] == ["bash", "tools/validation/textcheck.sh", "syntax"]:
                return 1
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            keep_results.execute_remaining(
                self.repo.root, ledger_p, self.repo.root / "artifacts/m21-logs",
                only=["text.shell-syntax"], execute_fn=exec_m21,
            )
        (self.repo.root / "scripts/bad.sh").unlink()

        # Before annotating: unexplained failure MUST stay open with NO pending_scope_removals!
        plan_unann = keep_results.build_keep_plan(self.repo.root, keep_results.load_ledger(ledger_p), current_env=FAKE_ENV)
        self.assertTrue(plan_unann["open_unexplained_failures"])
        self.assertEqual([], plan_unann["pending_scope_removals"])

        # Annotate the failure -> pending_scope_removals lists scripts/bad.sh, NEVER schedules empty syntax check!
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(0, keep_results.main([
                "--root", str(self.repo.root), "annotate-failure",
                "--ledger", str(ledger_p), "--check", "text.shell-syntax",
                "--cause", "deleted broken prototype script",
            ]))
        plan_ann = keep_results.build_keep_plan(self.repo.root, keep_results.load_ledger(ledger_p), current_env=FAKE_ENV)
        self.assertNotIn("text.shell-syntax", {i["check"] for i in plan_ann["run"]})
        self.assertEqual(["scripts/bad.sh"], plan_ann["pending_scope_removals"][0]["removed_files"])

        # Run remaining checks -> records durable scope_removed resolution and closes the wave cleanly!
        seen_cmds.clear()
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_done, _ = keep_results.execute_remaining(
                self.repo.root, ledger_p, self.repo.root / "artifacts/m21-logs", execute_fn=exec_m21
            )
        self.assertFalse(any(c[:3] == ["bash", "tools/validation/textcheck.sh", "syntax"] for c in seen_cmds))
        self.assertEqual([], plan_done["reconciliation"]["open_unexplained_failures"])
        self.assertTrue(plan_done["reconciliation"]["complete_for_final_tree"], plan_done["reconciliation"])
        saved_ledger = keep_results.load_ledger(ledger_p)
        self.assertEqual("scope_removed", saved_ledger["resolutions"][0]["kind"])

        # Re-adding scripts/bad.sh MUST immediately re-open the failure and schedule text.shell-syntax!
        self.repo.write("scripts/bad.sh", "#!/usr/bin/env bash\necho back\n")
        plan_readded = keep_results.build_keep_plan(self.repo.root, saved_ledger, current_env=FAKE_ENV)
        self.assertTrue(plan_readded["open_unexplained_failures"])
        self.assertIn("text.shell-syntax", {i["check"] for i in plan_readded["run"]})

    def test_m22_round4_malformed_coverage_null_and_mixed_suites_fail_live_and_partial_cli(self):
        self.repo.write("Directory.Build.props", "<Project><!-- wave --></Project>")
        # 1. JSON `null` in artifacts/coverage.json MUST fail live capture AND make `--only ci.full` exit 1!
        ledger_null = self.repo.root / "artifacts/m22-null.json"
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                patch.object(
                    keep_results.runner, "stream",
                    side_effect=lambda cmd, cwd, env, lf: (
                        self.repo.write("artifacts/coverage.json", "null"),
                        lf.write_text("ci ok\n", encoding="utf-8"),
                        0,
                    )[2],
                ), contextlib.redirect_stdout(io.StringIO()):
            rc_null = keep_results.main([
                "--root", str(self.repo.root), "run",
                "--ledger", str(ledger_null), "--log-dir", str(self.repo.root / "artifacts/m22-null-logs"),
                "--only", "ci.full",
            ])
        self.assertEqual(1, rc_null)
        rec_null = keep_results.load_ledger(ledger_null)["runs"][0]
        self.assertEqual("failed", rec_null["status"])
        self.assertTrue(any("JSON object" in p for p in rec_null["evidence_problems"]), rec_null["evidence_problems"])

        # 2. Mixed suites list ["A.Tests", null] MUST fail cleanly without raising TypeError!
        ledger_mixed = self.repo.root / "artifacts/m22-mixed.json"
        mixed_cov = json.loads(self._write_ci_coverage().read_text(encoding="utf-8"))
        mixed_cov["suites"] = ["A.Tests", None]
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            _, ran_mixed = keep_results.execute_remaining(
                self.repo.root, ledger_mixed, self.repo.root / "artifacts/m22-mixed-logs",
                only=["ci.full"],
                execute_fn=lambda cmd, cwd, env, lf: (
                    self.repo.write("artifacts/coverage.json", json.dumps(mixed_cov)),
                    lf.write_text("ci ok\n", encoding="utf-8"),
                    0,
                )[2],
            )
        self.assertEqual("failed", ran_mixed[0]["status"])
        self.assertTrue(any("suites" in p for p in ran_mixed[0]["evidence_problems"]), ran_mixed[0]["evidence_problems"])

        # 3. Importing a JSON `null` --evidence file fails cleanly with KeepResultsError (exit 2), not AttributeError!
        tree_now = keep_results.compute_tree_hash(self.repo.root)
        rec_ci = self._make_record("ci.full", tree_now, ["make", "ci"], run_id="run-m22-null-ev")
        null_ev = self.repo.write("artifacts/logs/null-ev.json", "null")
        err_null = io.StringIO()
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stderr(err_null):
            rc_ev = keep_results.main([
                "--root", str(self.repo.root), "record", "--mode", "integration",
                "--ledger", str(self.repo.root / "artifacts/m22-ev.json"), "--check", "ci.full",
                "--log", str(self.repo.root / rec_ci["log"]), "--evidence", str(null_ev),
                "--tree-before", tree_now, "--tree-after", tree_now, "--exit-code", "0",
                "--", "make", "ci",
            ])
        self.assertEqual(2, rc_ev)
        self.assertIn("JSON object", err_null.getvalue())

    def test_m23_and_m24_round5_filtered_make_suite_reconstruction_and_disjoint_filter_convergence(self):
        manifest = _manifest_payload()
        for ck in manifest["checks"]:
            if ck["id"] == "test.a":
                ck["cleanup"] = "gate"
        # Add two disjoint filtered fixture cases mapped to test.a (WITHOUT explicit filtered_command, like make test-lane!).
        manifest["checks"][9]["fixture_cases"] = {
            "src/A/Alpha.cs": "FullyQualifiedName~AlphaTests",
            "src/B/Beta.cs": "FullyQualifiedName~BetaTests",
        }
        self.repo.write("tools/validation/modules.json", json.dumps(manifest, indent=2))
        sha = self.repo.commit("add gate suite without filtered_command")
        self.repo.git("update-ref", changes.VERIFIED_REF, sha)

        # Stage ManagedOnly stamp + dummy A.Tests.dll so real TRX inspection succeeds cleanly.
        bin_dir = self.repo.root / "tests/A.Tests/bin/Debug/net11.0"
        bin_dir.mkdir(parents=True, exist_ok=True)
        dll_p = bin_dir / "A.Tests.dll"
        dll_p.write_text("dll", encoding="utf-8")
        stamp_p = self.repo.root / "tests/A.Tests/obj/Debug/net11.0/ravia-native-asset.stamp"
        stamp_p.parent.mkdir(parents=True, exist_ok=True)
        stamp_p.write_text("ManagedOnly|osx-arm64|Debug|abi=1|v=0.1.0||\n", encoding="utf-8")

        def exec_make_trx(cmd, cwd, env, lf):
            lf.write_text("ran\n", encoding="utf-8")
            trx_arg = next((tok.split("=", 1)[1] for tok in cmd if tok.startswith("TEST_RESULTS=")), None)
            flt_arg = next((tok.split("=", 1)[1] for tok in cmd if tok.startswith("FILTER=")), None)
            if trx_arg:
                rows = []
                if flt_arg is None or "AlphaTests" in flt_arg:
                    rows.append(("A.Tests.AlphaTests", "CaseA", "A.Tests.AlphaTests.CaseA", "Passed"))
                if flt_arg is None or "BetaTests" in flt_arg:
                    rows.append(("A.Tests.BetaTests", "CaseB", "A.Tests.BetaTests.CaseB", "Passed"))
                Path(trx_arg, "out.trx").write_text(_make_trx(str(dll_p), rows), encoding="utf-8")
            return 0

        # M23: Restore an annotated failed filtered Make suite (`test.a`, NO `filtered_command`) after its
        # triggering edit disappears -> MUST preserve `cleanup.py gate --` AND append `FILTER=...`, and pass TRX filter bounds!
        self.repo.write("doc/notes.md", "# doc only\n")
        tree_m23 = keep_results.compute_tree_hash(self.repo.root)
        ledger_m23 = keep_results.empty_ledger(verified_ref=sha, environment=FAKE_ENV)
        ledger_m23["runs"].append(self._make_record(
            "test.a", tree_m23,
            ["make", "test-lane", "PROJECT=tests/A.Tests/A.Tests.csproj", "FILTER=FullyQualifiedName~AlphaTests"],
            filter_str="FullyQualifiedName~AlphaTests", run_id="run-ta-fail-a", status="failed",
            failure_cause="fixed alpha test", base_sha=sha,
        ))
        plan_m23 = keep_results.build_keep_plan(self.repo.root, ledger_m23, mode="task", current_env=FAKE_ENV)
        ta_m23 = [i for i in plan_m23["run"] if i["check"] == "test.a"]
        self.assertEqual(1, len(ta_m23))
        self.assertEqual("FullyQualifiedName~AlphaTests", ta_m23[0]["filter"])
        self.assertEqual(
            ["python3", "-B", "tools/validation/cleanup.py", "gate", "--",
             "make", "test-lane", "PROJECT=tests/A.Tests/A.Tests.csproj", "FILTER=FullyQualifiedName~AlphaTests"],
            ta_m23[0]["command"],
        )

        # Execute restored M23 filtered Make suite through real TRX verification + filter bounds -> passes & reconciles!
        ledger_m23_p = self.repo.root / "artifacts/m23.json"
        keep_results.save_ledger(ledger_m23_p, ledger_m23)
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_m23_done, ran_m23 = keep_results.execute_remaining(
                self.repo.root, ledger_m23_p, self.repo.root / "artifacts/m23-logs",
                mode="task", allow_unverified_base=True, execute_fn=exec_make_trx,
            )
        ta_ran = [r for r in ran_m23 if r["check"] == "test.a"]
        self.assertEqual(1, len(ta_ran))
        self.assertEqual("passed", ta_ran[0]["status"], ta_ran[0])
        self.assertEqual([], plan_m23_done["reconciliation"]["remaining_run"])
        self.assertEqual([], plan_m23_done["reconciliation"]["open_unexplained_failures"])

        # M24: Disjoint filter A (annotated failure) + filter B (currently required in plan) on SAME suite `test.a` ->
        # MUST promote to ONE whole-suite unfiltered run (`filter=None`), execute ONCE, close A, keep B, and converge!
        self.repo.write("doc/notes.md", "# Notes\n")
        fake_plan_b = {
            "mode": "affected", "stale": False, "unresolved": [],
            "baseline": {"sha": sha, "head": sha, "branch": "main", "source": "verified",
                         "usable": True, "verified_sha": sha, "recorded_as_verified": True},
            "checks": [{
                "check": "test.a", "subject": "", "cwd": ".", "depends": [],
                "filter": "FullyQualifiedName~BetaTests",
                "command": ["python3", "-B", "tools/validation/cleanup.py", "gate", "--",
                            "make", "test-lane", "PROJECT=tests/A.Tests/A.Tests.csproj", "FILTER=FullyQualifiedName~BetaTests"],
            }],
            "integration_extras": [], "prerequisites": [],
        }
        tree_m24 = keep_results.compute_tree_hash(self.repo.root)
        ledger_m24 = keep_results.empty_ledger(verified_ref=sha, environment=FAKE_ENV)
        ledger_m24["runs"].append(self._make_record(
            "test.a", tree_m24,
            ["make", "test-lane", "PROJECT=tests/A.Tests/A.Tests.csproj", "FILTER=FullyQualifiedName~AlphaTests"],
            filter_str="FullyQualifiedName~AlphaTests", run_id="run-m24-fail-a", status="failed",
            failure_cause="fixed alpha", base_sha=sha,
        ))
        ledger_m24_p = self.repo.root / "artifacts/m24.json"
        keep_results.save_ledger(ledger_m24_p, ledger_m24)
        base_snap = changes.Snapshot(changes.Baseline(sha=sha, head=sha, branch="main", source="verified"))
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                patch("keep_policy._plan_for_tree", return_value=(base_snap, planner.load_manifest(self.repo.root), fake_plan_b, self.repo.git("rev-parse", f"{sha}^{{tree}}"))), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_m24_pre = keep_results.build_keep_plan(
                self.repo.root, ledger_m24, mode="task", current_env=FAKE_ENV, current_tree=tree_m24,
            )
            self.assertEqual(1, len(plan_m24_pre["run"]))
            self.assertIsNone(plan_m24_pre["run"][0]["filter"])
            self.assertNotIn("FILTER=", " ".join(plan_m24_pre["run"][0]["command"]))

            plan_m24_done, ran_m24 = keep_results.execute_remaining(
                self.repo.root, ledger_m24_p, self.repo.root / "artifacts/m24-logs",
                mode="task", allow_unverified_base=True, execute_fn=exec_make_trx,
            )
        self.assertEqual(1, len(ran_m24))
        self.assertEqual("passed", ran_m24[0]["status"], ran_m24[0])
        self.assertIsNone(ran_m24[0]["filter"])
        self.assertEqual([], plan_m24_done["reconciliation"]["remaining_run"])
        self.assertEqual([], plan_m24_done["reconciliation"]["open_unexplained_failures"])

        # Negative check for M24: a filtered pass (Filter A) MUST NOT satisfy an unfiltered (None) or disjoint (B) requirement!
        self.assertFalse(keep_results._filter_covers("FullyQualifiedName~AlphaTests", None, {"suite": True}))
        self.assertFalse(keep_results._filter_covers("FullyQualifiedName~AlphaTests", "FullyQualifiedName~BetaTests", {"suite": True}))
        self.assertTrue(keep_results._filter_covers(None, "FullyQualifiedName~BetaTests", {"suite": True}))

        # H27 (Round 6): Whole-suite unfiltered TRX missing AlphaTests (Beta-only) MUST NOT close annotated Alpha failure!
        def exec_beta_only_trx(cmd, cwd, env, lf):
            lf.write_text("ran\n", encoding="utf-8")
            trx_arg = next((tok.split("=", 1)[1] for tok in cmd if tok.startswith("TEST_RESULTS=")), None)
            if trx_arg:
                Path(trx_arg, "out.trx").write_text(
                    _make_trx(str(dll_p), [("A.Tests.BetaTests", "CaseB", "A.Tests.BetaTests.CaseB", "Passed")]),
                    encoding="utf-8",
                )
            return 0

        ledger_beta_only_p = self.repo.root / "artifacts/h27-beta-only.json"
        keep_results.save_ledger(ledger_beta_only_p, ledger_m24)
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                patch("keep_policy._plan_for_tree", return_value=(base_snap, planner.load_manifest(self.repo.root), fake_plan_b, self.repo.git("rev-parse", f"{sha}^{{tree}}"))), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_beta_only, _ = keep_results.execute_remaining(
                self.repo.root, ledger_beta_only_p, self.repo.root / "artifacts/h27-beta-logs",
                mode="task", allow_unverified_base=True, execute_fn=exec_beta_only_trx,
            )
        self.assertTrue(
            plan_beta_only["reconciliation"]["open_unexplained_failures"],
            "Beta-only whole-suite TRX MUST NOT close annotated AlphaTests failure!",
        )
        self.assertIn("test.a", plan_beta_only["reconciliation"]["remaining_run"])

        # H27 (Round 6): Whole-suite unfiltered TRX missing BetaTests (Alpha-only) MUST NOT satisfy current Beta obligation!
        def exec_alpha_only_trx(cmd, cwd, env, lf):
            lf.write_text("ran\n", encoding="utf-8")
            trx_arg = next((tok.split("=", 1)[1] for tok in cmd if tok.startswith("TEST_RESULTS=")), None)
            if trx_arg:
                Path(trx_arg, "out.trx").write_text(
                    _make_trx(str(dll_p), [("A.Tests.AlphaTests", "CaseA", "A.Tests.AlphaTests.CaseA", "Passed")]),
                    encoding="utf-8",
                )
            return 0

        ledger_alpha_only_p = self.repo.root / "artifacts/h27-alpha-only.json"
        keep_results.save_ledger(ledger_alpha_only_p, ledger_m24)
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                patch("keep_policy._plan_for_tree", return_value=(base_snap, planner.load_manifest(self.repo.root), fake_plan_b, self.repo.git("rev-parse", f"{sha}^{{tree}}"))), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_alpha_only, _ = keep_results.execute_remaining(
                self.repo.root, ledger_alpha_only_p, self.repo.root / "artifacts/h27-alpha-logs",
                mode="task", allow_unverified_base=True, execute_fn=exec_alpha_only_trx,
            )
        self.assertEqual([], plan_alpha_only["reconciliation"]["open_unexplained_failures"])
        self.assertIn("test.a", plan_alpha_only["reconciliation"]["remaining_run"])

    def test_m25_round5_unrelated_script_pass_cannot_bypass_deleted_scope_resolution(self):
        manifest = _manifest_payload()
        manifest["templates"]["shell"] = "text.shell-syntax"
        manifest["checks"].append({
            "id": "text.shell-syntax",
            "command": ["bash", "tools/validation/textcheck.sh", "syntax", "{files}"],
            "tools": [],
        })
        manifest["modules"].append({
            "id": "scripts", "layer": "Tooling & Verification", "owner": "B",
            "inputs": ["scripts/**"], "checks": ["text.whitespace"],
        })
        manifest["modules"].append({
            "id": "scripts-b", "layer": "Tooling & Verification", "owner": "B",
            "inputs": ["scripts_b/**"], "checks": ["text.whitespace"],
        })
        self.repo.write("tools/validation/modules.json", json.dumps(manifest, indent=2))
        b_orig = (
            "#!/usr/bin/env bash\n"
            "set -euo pipefail\n"
            "printf 'distinct-script-beta-line-1\\n'\n"
            "printf 'distinct-script-beta-line-2\\n'\n"
            "printf 'distinct-script-beta-line-3\\n'\n"
        )
        self.repo.write("scripts_b/b.sh", b_orig)
        sha = self.repo.commit("add scripts_b/b.sh for M25")
        self.repo.git("update-ref", changes.VERIFIED_REF, sha)

        # 1. Add broken scripts/a.sh (sole failed file) -> fail text.shell-syntax -> annotate & delete a.sh -> edit b.sh!
        self.repo.write("scripts/a.sh", "#!/usr/bin/env bash\nif then\n")
        ledger_p = self.repo.root / "artifacts/m25.json"

        def exec_m25(cmd, cwd, env, lf):
            if cmd == ["make", "ci"]:
                self._write_ci_coverage()
            lf.write_text("ok\n", encoding="utf-8")
            if cmd[:3] == ["bash", "tools/validation/textcheck.sh", "syntax"] and "scripts/a.sh" in cmd:
                return 1
            return 0

        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            _, ran_fail = keep_results.execute_remaining(
                self.repo.root, ledger_p, self.repo.root / "artifacts/m25-logs",
                only=["text.shell-syntax"], execute_fn=exec_m25,
            )
            self.assertEqual(["bash", "tools/validation/textcheck.sh", "syntax", "scripts/a.sh"], ran_fail[0]["command"])
            self.assertEqual(0, keep_results.main([
                "--root", str(self.repo.root), "annotate-failure",
                "--ledger", str(ledger_p), "--check", "text.shell-syntax",
                "--cause", "deleted broken scripts/a.sh",
            ]))
        (self.repo.root / "scripts/a.sh").unlink()
        self.repo.write("scripts_b/b.sh", b_orig + "printf 'updated\\n'\n")

        # 2. Partial `--only text.shell-syntax` passes on b.sh -> deleted a.sh failure MUST STAY OPEN (not superseded by b.sh)!
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_partial, ran_partial = keep_results.execute_remaining(
                self.repo.root, ledger_p, self.repo.root / "artifacts/m25-logs",
                only=["text.shell-syntax"], execute_fn=exec_m25,
            )
        self.assertEqual("passed", ran_partial[0]["status"])
        self.assertEqual(["bash", "tools/validation/textcheck.sh", "syntax", "scripts_b/b.sh"], ran_partial[0]["command"])
        self.assertTrue(plan_partial["reconciliation"]["open_unexplained_failures"],
                        "Unrelated b.sh pass must NOT close deleted a.sh without scope_removed!")
        self.assertEqual(["scripts/a.sh"], plan_partial["reconciliation"]["pending_scope_removals"][0]["removed_files"])

        # 3. Clean full reconciliation records durable scope_removed resolution and completes cleanly!
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_full, _ = keep_results.execute_remaining(
                self.repo.root, ledger_p, self.repo.root / "artifacts/m25-logs", execute_fn=exec_m25,
            )
        self.assertEqual([], plan_full["reconciliation"]["open_unexplained_failures"])
        self.assertTrue(plan_full["reconciliation"]["complete_for_final_tree"], plan_full["reconciliation"])
        self.assertEqual("scope_removed", keep_results.load_ledger(ledger_p)["resolutions"][0]["kind"])

        # 4. Subsequent revert of b.sh (dropping b.sh from ordinary plan, returning to base_tree) ->
        # re-running confirms scope_removed on base_tree cleanly without running empty syntax check!
        self.repo.write("scripts_b/b.sh", b_orig)
        with patch.object(keep_results, "environment_fingerprint", return_value=dict(FAKE_ENV)), \
                contextlib.redirect_stdout(io.StringIO()):
            plan_rev, ran_rev = keep_results.execute_remaining(
                self.repo.root, ledger_p, self.repo.root / "artifacts/m25-logs", execute_fn=exec_m25,
            )
        self.assertEqual([], ran_rev)
        self.assertEqual([], plan_rev["reconciliation"]["open_unexplained_failures"])
        self.assertTrue(plan_rev["reconciliation"]["complete_for_final_tree"], plan_rev["reconciliation"])


if __name__ == "__main__":
    unittest.main()
