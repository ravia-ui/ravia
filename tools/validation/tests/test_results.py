"""Unit tests for DX2 Step 2.1 native package Cargo test result parsing and negative controls."""

from pathlib import Path
import subprocess
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import inventory
import planner
import results


def cargo_pkg_log(crate="ravia_geometry", cases=None, bin_kind="unittests", bin_src="src/lib.rs",
                  triple=None, summary_status="ok", passed=None, failed=None, ignored=None,
                  filtered=0, running_count=None, meta=None, truncate_summary=False,
                  extra_prefix=""):
    cases = list(cases if cases is not None else [
        ("overlay::tests::place_below_clamps", "ok"),
        ("overlay::tests::place_rtl_flips", "ok"),
    ])
    lines = []
    if extra_prefix:
        lines.append(extra_prefix)
    if meta:
        pairs = " ".join(f"{k}={v}" for k, v in meta.items())
        lines.append(f"[native-layer] {pairs}")
    target_dir = f"target/{triple}/debug/deps" if triple else "target/debug/deps"
    lines.append(f"     Running {bin_kind} {bin_src} ({target_dir}/{crate}-a1b2c3d4e5f67890)")
    lines.append("")
    declared = len(cases) if running_count is None else running_count
    lines.append(f"running {declared} test{'s' if declared != 1 else ''}")
    for name, state in cases:
        lines.append(f"test {name} ... {state}")
    lines.append("")
    if not truncate_summary:
        p = sum(1 for _, s in cases if s == "ok") if passed is None else passed
        f = sum(1 for _, s in cases if s == "FAILED") if failed is None else failed
        ig = sum(1 for _, s in cases if s == "ignored") if ignored is None else ignored
        lines.append(
            f"test result: {summary_status}. {p} passed; {f} failed; {ig} ignored; "
            f"0 measured; {filtered} filtered out; finished in 0.01s"
        )
    return "\n".join(lines) + "\n"


class NativePackageKindAndSpecTests(unittest.TestCase):
    def test_native_layer_and_cargo_test_commands_are_test_producing(self):
        cases = [
            (["make", "test-native-layer", "CRATE=ravia_geometry"], "cargo-package"),
            (["make", "test-native-layer", "CRATE=ravia_geometry", "FEATURES=default"], "cargo-package"),
            (["cargo", "test", "--locked", "--manifest-path", "native/Cargo.toml",
              "-p", "ravia_geometry", "--lib"], "cargo-package"),
            ([*planner.RUNNER, "gate", "--", "cargo", "test", "--locked",
              "--manifest-path", "native/Cargo.toml", "-p", "ravia_geometry", "--lib"], "cargo-package"),
            (["env", "CARGO_TARGET_DIR=native/target/three", "cargo", "test",
              "--manifest-path", "native/Cargo.toml", "-p", "ravia_native", "--features", "three", "--lib"],
             "cargo-package"),
            (["cargo", "llvm-cov", "--manifest-path", "native/Cargo.toml", "--workspace"], "cargo"),
            (["dotnet", "test", "tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj"], "trx"),
            (["npm", "--prefix", "tools/ravia-model", "test"], "node"),
            (["cargo", "clippy", "--manifest-path", "native/Cargo.toml"], "exit code"),
        ]
        for command, expected in cases:
            with self.subTest(command=command):
                self.assertEqual(expected, results.kind(command))

    def test_extract_cargo_expectation_parses_make_and_cargo_flags(self):
        self.assertEqual(
            ("ravia_geometry", ("default",), "lib"),
            results.extract_cargo_expectation(
                ["make", "test-native-layer", "CRATE=ravia_geometry"],
                {"features": ["default"]},
            ),
        )
        self.assertEqual(
            ("ravia_native", ("default", "three"), "aarch64-apple-darwin"),
            results.extract_cargo_expectation(
                ["make", "test-native-layer", "CRATE=ravia_native", "FEATURES=default,three",
                 "TARGET=aarch64-apple-darwin"],
            ),
        )
        self.assertEqual(
            ("ravia_geometry", ("default",), "lib"),
            results.extract_cargo_expectation(
                ["cargo", "test", "--locked", "--manifest-path", "native/Cargo.toml",
                 "-p", "ravia_geometry", "--lib"],
                {"features": ["default"]},
            ),
        )
        self.assertEqual(
            ("ravia_native", ("no-default-features",), "x86_64-unknown-linux-gnu"),
            results.extract_cargo_expectation(
                ["cargo", "test", "--package=ravia_native", "--no-default-features",
                 "--target", "x86_64-unknown-linux-gnu", "--lib"],
            ),
        )


class NativePackageParserTests(unittest.TestCase):
    def test_windows_rejection_names_the_invoked_native_target_and_is_not_a_pass(self):
        for target in ("test-native-layer", "test-native-consumers"):
            with self.subTest(target=target):
                result = subprocess.run(["make", "OS=Windows_NT", target], cwd=Path(__file__).resolve().parents[3],
                                        text=True, capture_output=True)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn(f"error: {target} is not yet supported on Windows", result.stderr)
                evidence = results.read_cargo_package(result.stdout + result.stderr, expected_crate="ravia_native")
                self.assertTrue(results.judge(evidence))

    def test_valid_native_package_run_passes_with_identity_and_discovery(self):
        discovered = inventory.parse_cargo_list_tests(
            "overlay::tests::place_below_clamps: test\n"
            "overlay::tests::place_rtl_flips: test\n"
            "2 tests, 0 benchmarks\n",
            crate="ravia_geometry",
        )
        log = cargo_pkg_log(
            crate="ravia_geometry",
            triple="aarch64-apple-darwin",
            meta={"crate": "ravia_geometry", "features": "default", "target": "aarch64-apple-darwin"},
            extra_prefix="\x1b[32m   Compiling\x1b[0m ravia_geometry v0.1.0",
        )
        ev = results.read_cargo_package(
            log,
            expected_crate="ravia_geometry",
            expected_features=("default",),
            expected_target="aarch64-apple-darwin",
            discovered_tests=discovered,
        )
        self.assertEqual([], results.judge(ev))
        self.assertEqual(2, ev.executed)
        self.assertEqual("ravia_geometry", ev.package)
        self.assertEqual({"overlay::tests::place_below_clamps", "overlay::tests::place_rtl_flips"}, ev.names)
        rep = ev.report()
        self.assertEqual("ravia_geometry", rep["package"])
        self.assertEqual(["default"], rep["features"])
        self.assertEqual("aarch64-apple-darwin", rep["target"])

    def test_crate_hyphen_normalization_matches_cargo_binary_name(self):
        log = cargo_pkg_log(crate="ravia_geometry")
        ev = results.read_cargo_package(log, expected_crate="ravia-geometry", expected_target="lib")
        self.assertEqual([], results.judge(ev))

    # Required 5 Negative Controls (DX2 §4 Step 2.1)

    def test_negative_control_1_zero_executed_cases_fails(self):
        log = cargo_pkg_log(crate="ravia_geometry", cases=[])
        ev = results.read_cargo_package(log, expected_crate="ravia_geometry")
        problems = results.judge(ev)
        self.assertTrue(any("No test was executed" in p for p in problems), problems)

    def test_negative_control_2_truncated_log_or_missing_summary_fails(self):
        truncated = cargo_pkg_log(crate="ravia_geometry", truncate_summary=True)
        ev = results.read_cargo_package(truncated, expected_crate="ravia_geometry")
        problems = results.judge(ev)
        self.assertTrue(any("Truncated" in p or "missing 'test result:'" in p for p in problems), problems)

        # Forged summary claiming 5 passed while only 2 test lines appeared.
        mismatched = cargo_pkg_log(crate="ravia_geometry", passed=5, running_count=5)
        ev2 = results.read_cargo_package(mismatched, expected_crate="ravia_geometry")
        problems2 = results.judge(ev2)
        self.assertTrue(any("Truncated or mismatched" in p for p in problems2), problems2)

    def test_negative_control_3_wrong_crate_with_passing_tests_fails(self):
        log = cargo_pkg_log(
            crate="ravia_three",
            cases=[("loaders::tests::gltf_ok", "ok"), ("loaders::tests::glb_ok", "ok")],
        )
        ev = results.read_cargo_package(log, expected_crate="ravia_geometry")
        problems = results.judge(ev)
        self.assertTrue(
            any("Wrong crate executed" in p and "ravia_geometry" in p and "ravia_three" in p for p in problems),
            problems,
        )

    def test_negative_control_4_ignored_or_skipped_cases_fail(self):
        log = cargo_pkg_log(
            crate="ravia_geometry",
            cases=[
                ("overlay::tests::place_below_clamps", "ok"),
                ("overlay::tests::place_rtl_flips", "ignored"),
            ],
        )
        ev = results.read_cargo_package(log, expected_crate="ravia_geometry")
        problems = results.judge(ev)
        self.assertTrue(any("Skipped without a listed reason: overlay::tests::place_rtl_flips" in p
                            for p in problems), problems)

        # Summary reports ignored=1 without listing the test name.
        log2 = cargo_pkg_log(
            crate="ravia_geometry",
            cases=[("overlay::tests::place_below_clamps", "ok")],
            passed=1,
            ignored=1,
            running_count=2,
        )
        ev2 = results.read_cargo_package(log2, expected_crate="ravia_geometry")
        problems2 = results.judge(ev2)
        self.assertTrue(any("ignored" in p.lower() or "skipped" in p.lower() for p in problems2), problems2)

    def test_negative_control_5_exit_zero_with_no_evidence_or_windows_unsupported_fails(self):
        for raw_log in (
            "",
            "    Finished `test` profile [unoptimized + debuginfo] target(s) in 0.02s\n",
            "test-native-layer: unsupported on Windows; run full validation (make ci) instead.\n",
            "error: test-native-layer is not yet supported on Windows (managed cleanup/isolation wrapper is Unix-only); run the full native validation path instead.\n",
            "NOTICE: native layer wrapper is not supported on Windows; exiting 0.\n",
        ):
            with self.subTest(raw_log=raw_log):
                ev = results.read_cargo_package(raw_log, expected_crate="ravia_geometry")
                problems = results.judge(ev)
                self.assertTrue(problems, f"Expected failure for {raw_log!r}")
                if "windows" in raw_log.lower():
                    self.assertTrue(any("reported unsupported platform" in p for p in problems), problems)
                self.assertTrue(
                    any("No test was executed" in p or "unsupported" in p.lower() or "Missing" in p
                        for p in problems),
                    problems,
                )

    def test_feature_target_filter_and_discovery_mismatches_fail(self):
        # Feature set mismatch via wrapper metadata.
        bad_feat = cargo_pkg_log(
            crate="ravia_native",
            meta={"crate": "ravia_native", "features": "default", "target": "aarch64-apple-darwin"},
        )
        ev_feat = results.read_cargo_package(
            bad_feat, expected_crate="ravia_native", expected_features=("default", "three"),
        )
        self.assertTrue(any("Feature set mismatch" in p for p in results.judge(ev_feat)), ev_feat.problems)

        # Target mismatch (expected lib unittests, ran integration tests).
        bad_kind = cargo_pkg_log(crate="ravia_geometry", bin_kind="tests", bin_src="tests/int.rs")
        ev_kind = results.read_cargo_package(bad_kind, expected_crate="ravia_geometry", expected_target="lib")
        self.assertTrue(any("Target mismatch" in p for p in results.judge(ev_kind)), ev_kind.problems)

        # Target triple mismatch.
        bad_triple = cargo_pkg_log(crate="ravia_geometry", triple="x86_64-unknown-linux-gnu")
        ev_triple = results.read_cargo_package(
            bad_triple, expected_crate="ravia_geometry", expected_target="aarch64-apple-darwin",
        )
        self.assertTrue(any("Target mismatch" in p for p in results.judge(ev_triple)), ev_triple.problems)

        # Unexpected filtered out tests when unfiltered run expected.
        filtered_log = cargo_pkg_log(crate="ravia_geometry", filtered=3)
        ev_flt = results.read_cargo_package(filtered_log, expected_crate="ravia_geometry", allow_filtered=False)
        self.assertTrue(any("Unexpected filtered out" in p for p in results.judge(ev_flt)), ev_flt.problems)

        # Missing discovered test and unexpected extra test.
        ev_disc = results.read_cargo_package(
            cargo_pkg_log(crate="ravia_geometry"),
            expected_crate="ravia_geometry",
            discovered_tests=["overlay::tests::place_below_clamps", "overlay::tests::missing_case"],
        )
        probs = results.judge(ev_disc)
        self.assertTrue(any("Missing discovered Rust test(s): overlay::tests::missing_case" in p for p in probs), probs)
        self.assertTrue(any("Unexpected Rust test(s) absent from discovery: overlay::tests::place_rtl_flips" in p
                            for p in probs), probs)

        # Empty discovered list fails.
        ev_empty_disc = results.read_cargo_package(
            cargo_pkg_log(crate="ravia_geometry"),
            expected_crate="ravia_geometry",
            discovered_tests=[],
        )
        self.assertTrue(any("Discovered test list is empty" in p for p in results.judge(ev_empty_disc)))

    def test_check_executed_filter_bounds_catches_silent_widening(self):
        ev = results.Evidence(
            source="trx",
            executed=2,
            names={
                "Ravia.Maps.Tests.M5c1MapsProjectionGpxTests.WebMercator_RoundTripAccuracy_AcrossZoom0To20",
                "Ravia.Maps.Tests.M5c1MapsProjectionGpxTests.PolylineSimplifier_DenseStress12000Points_SimplifiesWithinBudget",
            },
        )
        problems = results.check_executed_filter_bounds(
            ev,
            expected_filter="FullyQualifiedName~M5c1MapsProjectionGpxTests.WebMercator",
            required_cases=("FullyQualifiedName~M5c1MapsProjectionGpxTests.WebMercator",),
            forbidden_cases=("FullyQualifiedName~M5c1MapsProjectionGpxTests.PolylineSimplifier",),
        )
        self.assertTrue(any("silently widened during execution" in p for p in problems), problems)
        self.assertTrue(any("Forbidden case" in p for p in problems), problems)

    def test_filtered_native_consumers_require_exact_discovery_with_multiplicity(self):
        cmd = ["make", "test-native-consumers", "FILTER=tests::image_"]
        self.assertEqual("cargo-package", results.kind(cmd))
        self.assertEqual(("ravia_native", ("default",), "lib"), results.extract_cargo_expectation(cmd))
        one, two = "tests::image_decode", "tests::image_release"
        discovery = "".join(f"[native-layer-discovered] {name}\n" for name in (one, two))
        meta = {"crate": "ravia_native", "features": "default", "target": "lib"}

        def problems(names, prefix=discovery):
            log = cargo_pkg_log(crate="ravia_native", cases=[(n, "ok") for n in names], filtered=3, meta=meta)
            return results.read_cargo_package(prefix + log, expected_crate="ravia_native", expected_features=("default",),
                                              expected_target="lib", allow_filtered=True, require_metadata=True).problems

        self.assertEqual([], problems([one, two]))
        self.assertTrue(problems([one, two], ""))
        self.assertTrue(problems([one]))
        self.assertTrue(problems([one, one]))
        self.assertTrue(problems([one, two, one]))
        self.assertTrue(problems([one, "tests::image_other"]))

    def test_require_metadata_and_logged_discovery_reconciliation(self):
        # Missing [native-layer] metadata fails when require_metadata=True.
        no_meta = cargo_pkg_log(crate="ravia_geometry")
        ev_nometa = results.read_cargo_package(
            no_meta, expected_crate="ravia_geometry", expected_features=("default",),
            expected_target="lib", require_metadata=True,
        )
        self.assertTrue(any("Missing [native-layer] feature metadata" in p for p in ev_nometa.problems),
                        ev_nometa.problems)

        # Inline [native-layer-discovered] lines reconcile automatically on unfiltered runs.
        with_disc = (
            "[native-layer] crate=ravia_geometry features=default target=lib\n"
            "[native-layer-discovered] overlay::tests::place_below_clamps\n"
            "[native-layer-discovered] overlay::tests::place_rtl_flips\n"
            "[native-layer-discovered] overlay::tests::missing_from_run\n"
            + cargo_pkg_log(crate="ravia_geometry")
        )
        ev_missing = results.read_cargo_package(
            with_disc, expected_crate="ravia_geometry", expected_features=("default",),
            expected_target="lib", require_metadata=True,
        )
        self.assertTrue(any("Missing discovered Rust test(s): overlay::tests::missing_from_run" in p
                            for p in ev_missing.problems), ev_missing.problems)


if __name__ == "__main__":
    unittest.main()
