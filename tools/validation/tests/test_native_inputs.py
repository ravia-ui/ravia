"""Tests for Step 2.0 shared native Rust input tracking, stamping, and invalidation."""

import importlib.util
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import graph
import planner

ROOT = Path(__file__).resolve().parents[3]
STAMP_SCRIPT = ROOT / "tools/ravia-native-stamp.py"
TARGETS_FILE = ROOT / "tools/Ravia.NativeInputs.targets"


def _load_stamp_module():
    spec = importlib.util.spec_from_file_location("ravia_native_stamp", STAMP_SCRIPT)
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


STAMP = _load_stamp_module()


def _write(path: Path, text: str) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")
    return path


def _make_sample_workspace(root: Path) -> Path:
    native = root / "native"
    _write(
        native / "Cargo.toml",
        """[workspace]
members = ["ravia_native", "ravia_three"]
exclude = ["third_party"]
resolver = "2"

[patch.crates-io]
gpu-alloc = { path = "third_party/gpu-alloc" }
""",
    )
    _write(native / "Cargo.lock", "version = 4\n")
    _write(
        native / "ravia_native/Cargo.toml",
        """[package]
name = "ravia_native"
version = "0.1.0"
edition = "2021"

[lib]
name = "ravia_native"
crate-type = ["staticlib", "cdylib"]

[features]
default = ["software-renderer"]
software-renderer = []
three = ["dep:ravia_three"]

[dependencies]
ravia_three = { path = "../ravia_three", optional = true }
""",
    )
    _write(native / "ravia_native/build.rs", "fn main() {}\n")
    _write(native / "ravia_native/src/lib.rs", "pub fn val() -> i32 { 1001 }\n")
    _write(native / "ravia_native/assets/fallback.ttf", "font-bytes-v1")
    _write(
        native / "ravia_three/Cargo.toml",
        """[package]
name = "ravia_three"
version = "0.1.0"
edition = "2021"

[lib]
name = "ravia_three"
crate-type = ["rlib"]
""",
    )
    _write(native / "ravia_three/build.rs", "fn main() {}\n")
    _write(native / "ravia_three/src/lib.rs", "pub fn three_val() -> i32 { 3 }\n")
    _write(native / "ravia_three/src/shaders/basic.wgsl", "@vertex fn vs() {}\n")
    _write(native / "ravia_three/third_party/ravia_basisu.cpp", "int basisu_ok() { return 1; }\n")
    _write(
        native / "third_party/gpu-alloc/Cargo.toml",
        """[package]
name = "gpu-alloc"
version = "0.6.2"
edition = "2021"
""",
    )
    _write(native / "third_party/gpu-alloc/src/lib.rs", "pub const BLOCK: usize = 1024;\n")
    return native / "Cargo.toml"


def _dynamic_lib_name() -> str:
    if sys.platform == "darwin":
        return "libravia_native.dylib"
    if sys.platform.startswith("win"):
        return "ravia_native.dll"
    return "libravia_native.so"


def _query_probe_symbols(lib_path: Path) -> tuple[int, int]:
    """Load the compiled dynamic library in a fresh subprocess so the OS loader never caches old images."""
    code = (
        "import ctypes, json, sys; "
        "lib = ctypes.CDLL(sys.argv[1]); "
        "lib.ravia_probe_value.restype = ctypes.c_int; "
        "lib.ravia_probe_asset_count.restype = ctypes.c_int; "
        "print(json.dumps([lib.ravia_probe_value(), lib.ravia_probe_asset_count()]))"
    )
    proc = subprocess.run(
        [sys.executable, "-B", "-c", code, str(lib_path)],
        capture_output=True,
        text=True,
        check=True,
    )
    val, count = json.loads(proc.stdout.strip())
    return int(val), int(count)


class NativeStampBehaviorTests(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp(prefix="ravia-native-inputs-"))
        self.addCleanup(shutil.rmtree, self.tmp, True)

    def test_new_workspace_crate_automatically_invalidates_all_consumers(self):
        manifest = _make_sample_workspace(self.tmp)
        consumers = [
            ("desktop", "osx-arm64", "debug", "default", []),
            ("desktop", "osx-arm64", "debug", "no-software", []),
            ("desktop", "osx-arm64", "debug", "three", []),
            ("ios", "iossimulator-arm64", "debug", "default", ["aarch64-apple-ios-sim"]),
            ("ios", "ios-xcframework", "release", "three", ["aarch64-apple-ios", "aarch64-apple-ios-sim"]),
            ("android", "android-arm64", "debug", "default", ["aarch64-linux-android"]),
            ("android", "android-arm64", "release", "three", ["aarch64-linux-android"]),
        ]

        before = {
            ident[:4]: STAMP.compute_stamp(
                manifest_path=manifest,
                package="ravia_native",
                lib_name="ravia_native",
                target_os=ident[0],
                rid=ident[1],
                profile=ident[2],
                flavor=ident[3],
                triples=ident[4],
                no_default_features=(ident[3] == "no-software"),
            )
            for ident in consumers
        }

        # Add a new workspace crate (ravia_geometry) without editing any .csproj/.proj files.
        native = manifest.parent
        _write(
            native / "Cargo.toml",
            """[workspace]
members = ["ravia_native", "ravia_three", "ravia_geometry"]
exclude = ["third_party"]
resolver = "2"

[patch.crates-io]
gpu-alloc = { path = "third_party/gpu-alloc" }
""",
        )
        _write(
            native / "ravia_geometry/Cargo.toml",
            """[package]
name = "ravia_geometry"
version = "0.1.0"
edition = "2021"
""",
        )
        _write(native / "ravia_geometry/src/lib.rs", "pub fn snap(v: f32) -> f32 { v.round() }\n")
        _write(native / "ravia_geometry/shaders/quad.wgsl", "@fragment fn fs() {}\n")

        after_add = {}
        for ident in consumers:
            after = STAMP.compute_stamp(
                manifest_path=manifest,
                package="ravia_native",
                lib_name="ravia_native",
                target_os=ident[0],
                rid=ident[1],
                profile=ident[2],
                flavor=ident[3],
                triples=ident[4],
                no_default_features=(ident[3] == "no-software"),
            )
            key = ident[:4]
            after_add[key] = after
            self.assertNotEqual(before[key]["digest"], after["digest"], f"stamp unchanged for {key}")
            self.assertIn("ravia_geometry/Cargo.toml", after["inputs"])
            self.assertIn("ravia_geometry/src/lib.rs", after["inputs"])
            self.assertIn("ravia_geometry/shaders/quad.wgsl", after["inputs"])

        # Editing the new crate changes every consumer's digest too.
        _write(native / "ravia_geometry/src/lib.rs", "pub fn snap(v: f32) -> f32 { v.floor() }\n")
        for ident in consumers:
            key = ident[:4]
            after_edit = STAMP.compute_stamp(
                manifest_path=manifest,
                package="ravia_native",
                lib_name="ravia_native",
                target_os=ident[0],
                rid=ident[1],
                profile=ident[2],
                flavor=ident[3],
                triples=ident[4],
                no_default_features=(ident[3] == "no-software"),
            )
            self.assertNotEqual(after_add[key]["digest"], after_edit["digest"],
                                f"edit to ravia_geometry did not invalidate {key}")

    def test_same_mtime_content_edit_changes_stamp_and_invalidates_units(self):
        manifest = _make_sample_workspace(self.tmp)
        target_dir = self.tmp / "native/target"
        src_file = self.tmp / "native/ravia_native/src/lib.rs"

        first = STAMP.sync_stamp(
            manifest_path=manifest,
            target_dir=target_dir,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="default",
        )
        self.assertTrue(first["changed"])

        # Seed fake Cargo outputs and units for owned + external crates.
        debug_dir = target_dir / "debug"
        owned_lib = _write(debug_dir / "libravia_native.dylib", "old-dylib")
        owned_fp = _write(debug_dir / ".fingerprint/ravia_native-0123456789abcdef/invoked.timestamp", "t")
        owned_dep = _write(debug_dir / "deps/libravia_native-0123456789abcdef.rlib", "rlib")
        owned_inc = _write(debug_dir / "incremental/ravia_native-2abc3def/s.bin", "inc")
        external_fp = _write(debug_dir / ".fingerprint/wgpu-fedcba9876543210/invoked.timestamp", "ext")

        orig_stat = src_file.stat()
        new_text = "pub fn val() -> i32 { 2002 }\n"
        self.assertEqual(len(new_text.encode("utf-8")), orig_stat.st_size)
        src_file.write_text(new_text, encoding="utf-8")
        os.utime(src_file, ns=(orig_stat.st_atime_ns, orig_stat.st_mtime_ns))

        after_stat = src_file.stat()
        self.assertEqual(orig_stat.st_mtime_ns, after_stat.st_mtime_ns)
        self.assertEqual(orig_stat.st_size, after_stat.st_size)

        second = STAMP.sync_stamp(
            manifest_path=manifest,
            target_dir=target_dir,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="default",
        )
        self.assertTrue(second["changed"])
        self.assertNotEqual(first["digest"], second["digest"])
        self.assertFalse(owned_lib.exists())
        self.assertFalse(owned_fp.parent.exists())
        self.assertFalse(owned_dep.exists())
        self.assertFalse(owned_inc.parent.exists())
        # External third-party crate build units remain cached.
        self.assertTrue(external_fp.exists())

    def test_addition_rename_deletion_untracked_and_target_exclusion(self):
        manifest = _make_sample_workspace(self.tmp)
        native = manifest.parent

        def digest():
            return STAMP.compute_stamp(
                manifest_path=manifest,
                package="ravia_native",
                lib_name="ravia_native",
                target_os="desktop",
                rid="osx-arm64",
                profile="debug",
                flavor="default",
            )

        base = digest()

        # Files under target/ directories are strictly ignored.
        _write(native / "target/debug/junk.rs", "ignored")
        _write(native / "ravia_native/target/debug/junk.rs", "ignored")
        _write(native / "third_party/gpu-alloc/target/debug/junk.rs", "ignored")
        after_target_noise = digest()
        self.assertEqual(base["digest"], after_target_noise["digest"])
        self.assertFalse(any("target/" in p for p in after_target_noise["inputs"]))

        # Adding a new untracked source file changes the stamp.
        added_file = _write(native / "ravia_native/src/extra_a.rs", "pub const X: u32 = 7;\n")
        after_add = digest()
        self.assertNotEqual(base["digest"], after_add["digest"])
        self.assertIn("ravia_native/src/extra_a.rs", after_add["inputs"])

        # Renaming the file (identical bytes!) changes the stamp.
        renamed_file = native / "ravia_native/src/extra_b.rs"
        added_file.rename(renamed_file)
        after_rename = digest()
        self.assertNotEqual(after_add["digest"], after_rename["digest"])
        self.assertNotIn("ravia_native/src/extra_a.rs", after_rename["inputs"])
        self.assertIn("ravia_native/src/extra_b.rs", after_rename["inputs"])

        # Deleting the file changes the stamp back to base.
        renamed_file.unlink()
        after_delete = digest()
        self.assertNotEqual(after_rename["digest"], after_delete["digest"])
        self.assertEqual(base["digest"], after_delete["digest"])

        # Vendored patch edit invalidates desktop, iOS, and Android.
        ios_before = STAMP.compute_stamp(
            manifest_path=manifest,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="ios",
            rid="ios-arm64",
            profile="release",
            flavor="default",
            triples=["aarch64-apple-ios"],
        )
        _write(native / "third_party/gpu-alloc/src/lib.rs", "pub const BLOCK: usize = 2048;\n")
        ios_after = STAMP.compute_stamp(
            manifest_path=manifest,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="ios",
            rid="ios-arm64",
            profile="release",
            flavor="default",
            triples=["aarch64-apple-ios"],
        )
        self.assertNotEqual(ios_before["digest"], ios_after["digest"])

    def test_distinct_identities_produce_distinct_stamps_and_do_not_clobber(self):
        manifest = _make_sample_workspace(self.tmp)
        shared_target = self.tmp / "native/target"

        identities = [
            ("desktop", "osx-arm64", "debug", "default", []),
            ("desktop", "osx-arm64", "release", "default", []),
            ("desktop", "osx-arm64", "debug", "no-software", []),
            ("desktop", "osx-arm64", "debug", "three", []),
            ("ios", "ios-arm64", "debug", "default", ["aarch64-apple-ios"]),
            ("ios", "iossimulator-arm64", "debug", "default", ["aarch64-apple-ios-sim"]),
            ("ios", "ios-xcframework", "release", "default", ["aarch64-apple-ios", "aarch64-apple-ios-sim"]),
            ("android", "android-arm64", "debug", "default", ["aarch64-linux-android"]),
            ("android", "android-arm64", "release", "three", ["aarch64-linux-android"]),
        ]

        results = {}
        for target_os, rid, profile, flavor, triples in identities:
            res = STAMP.sync_stamp(
                manifest_path=manifest,
                target_dir=shared_target,
                package="ravia_native",
                lib_name="ravia_native",
                target_os=target_os,
                rid=rid,
                profile=profile,
                flavor=flavor,
                triples=triples,
                no_default_features=(flavor == "no-software"),
            )
            results[(target_os, rid, profile, flavor)] = res

        stamp_files = [res["stamp_file"] for res in results.values()]
        digests = [res["digest"] for res in results.values()]
        self.assertEqual(len(set(stamp_files)), len(identities))
        self.assertEqual(len(set(digests)), len(identities))
        for path in stamp_files:
            self.assertTrue(Path(path).is_file(), f"Missing stamp file {path}")

        # Seed a desktop library and an iOS library in the same shared target root;
        # invalidating iOS must NOT remove desktop's library or desktop's stamp.
        desktop_lib = _write(shared_target / "debug/libravia_native.dylib", "desktop-bin")
        ios_lib = _write(shared_target / "aarch64-apple-ios-sim/debug/libravia_native.a", "ios-bin")
        _write(manifest.parent / "ravia_native/src/lib.rs", "pub fn val() -> i32 { 9999 }\n")

        ios_res = STAMP.sync_stamp(
            manifest_path=manifest,
            target_dir=shared_target,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="ios",
            rid="iossimulator-arm64",
            profile="debug",
            flavor="default",
            triples=["aarch64-apple-ios-sim"],
        )
        self.assertTrue(ios_res["changed"])
        self.assertFalse(ios_lib.exists())
        self.assertTrue(desktop_lib.exists())
        self.assertTrue(Path(results[("desktop", "osx-arm64", "debug", "default")]["stamp_file"]).is_file())

    def test_noop_repeat_keeps_stamp_mtime_and_content_unchanged(self):
        manifest = _make_sample_workspace(self.tmp)
        target_dir = self.tmp / "native/target"

        first = STAMP.sync_stamp(
            manifest_path=manifest,
            target_dir=target_dir,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="default",
        )
        stamp_path = Path(first["stamp_file"])
        # Backdate stamp mtime to make any accidental rewrite immediately detectable.
        old_ns = time.time_ns() - 60_000_000_000
        os.utime(stamp_path, ns=(old_ns, old_ns))
        before_stat = stamp_path.stat()
        before_bytes = stamp_path.read_bytes()

        second = STAMP.sync_stamp(
            manifest_path=manifest,
            target_dir=target_dir,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="default",
        )
        after_stat = stamp_path.stat()
        self.assertFalse(second["changed"])
        self.assertEqual([], second["invalidated"])
        self.assertEqual(before_stat.st_mtime_ns, after_stat.st_mtime_ns)
        self.assertEqual(before_bytes, stamp_path.read_bytes())

    def test_feature_forwarding_build_deps_and_target_specific_crates(self):
        native = self.tmp / "native"
        _write(
            native / "Cargo.toml",
            """[workspace]
members = ["ravia_native", "ravia_gpu", "ravia_three", "ravia_build_helper", "ravia_android_helper", "ravia_apple_helper"]
resolver = "2"
""",
        )
        _write(
            native / "ravia_native/Cargo.toml",
            """[package]
name = "ravia_native"
version = "0.1.0"
edition = "2021"

[features]
default = ["software-renderer"]
software-renderer = []
three = ["ravia_gpu/three"]

[dependencies]
ravia_gpu = { path = "../ravia_gpu" }

[build-dependencies]
ravia_build_helper = { path = "../ravia_build_helper" }

[target.'cfg(target_os = "android")'.dependencies]
ravia_android_helper = { path = "../ravia_android_helper", optional = true }

[target.'cfg(target_vendor = "apple")'.dependencies]
ravia_apple_helper = { path = "../ravia_apple_helper", optional = true }
""",
        )
        _write(native / "ravia_native/src/lib.rs", "")
        _write(
            native / "ravia_gpu/Cargo.toml",
            """[package]
name = "ravia_gpu"
version = "0.1.0"
edition = "2021"

[features]
three = ["dep:ravia_three"]

[dependencies]
ravia_three = { path = "../ravia_three", optional = true }
""",
        )
        _write(native / "ravia_gpu/src/lib.rs", "")
        for name in ("ravia_three", "ravia_build_helper", "ravia_android_helper", "ravia_apple_helper"):
            _write(native / f"{name}/Cargo.toml", f'[package]\nname = "{name}"\nversion = "0.1.0"\nedition = "2021"\n')
            _write(native / f"{name}/src/lib.rs", f"pub const NAME: &str = \"{name}\";\n")

        manifest = native / "Cargo.toml"
        default_stamp = STAMP.compute_stamp(
            manifest_path=manifest,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="default",
        )
        self.assertIn("ravia_gpu", default_stamp["crates"])
        self.assertIn("ravia_build_helper", default_stamp["crates"])
        self.assertNotIn("ravia_three", default_stamp["crates"])

        three_stamp = STAMP.compute_stamp(
            manifest_path=manifest,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="three",
        )
        self.assertIn("ravia_gpu", three_stamp["crates"])
        self.assertIn("ravia_three", three_stamp["crates"])

        # Editing ravia_three's build.rs or third_party/ invalidates three but not default.
        _write(native / "ravia_three/third_party/codec.c", "int v = 1;\n")
        default_after = STAMP.compute_stamp(
            manifest_path=manifest,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="default",
        )
        three_after = STAMP.compute_stamp(
            manifest_path=manifest,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="three",
        )
        self.assertEqual(default_stamp["digest"], default_after["digest"])
        self.assertNotEqual(three_stamp["digest"], three_after["digest"])

        # Target-specific optional dependencies respect target_os/vendor cfg evaluation.
        android_stamp = STAMP.compute_stamp(
            manifest_path=manifest,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="android",
            rid="android-arm64",
            profile="debug",
            flavor="default",
            triples=["aarch64-linux-android"],
            explicit_features=["ravia_android_helper", "ravia_apple_helper"],
        )
        self.assertIn("ravia_android_helper", android_stamp["crates"])
        self.assertNotIn("ravia_apple_helper", android_stamp["crates"])

        ios_stamp = STAMP.compute_stamp(
            manifest_path=manifest,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="ios",
            rid="ios-arm64",
            profile="debug",
            flavor="default",
            triples=["aarch64-apple-ios"],
            explicit_features=["ravia_android_helper", "ravia_apple_helper"],
        )
        self.assertIn("ravia_apple_helper", ios_stamp["crates"])
        self.assertNotIn("ravia_android_helper", ios_stamp["crates"])

    def test_post_build_absorbs_lockfile_only_and_preserves_concurrent_source_edits(self):
        manifest = _make_sample_workspace(self.tmp)
        target_dir = self.tmp / "native/target"
        (manifest.parent / "Cargo.lock").unlink()

        first = STAMP.sync_stamp(
            manifest_path=manifest,
            target_dir=target_dir,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="default",
        )
        stamp_path = Path(first["stamp_file"])
        out_lib = _write(target_dir / "debug/libravia_native.dylib", "built")

        # Cargo generating Cargo.lock during the build is absorbed cleanly into the stamp.
        _write(manifest.parent / "Cargo.lock", "version = 4\n# generated\n")
        post_lock = STAMP.sync_stamp(
            manifest_path=manifest,
            target_dir=target_dir,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="default",
            extra_outputs=[out_lib],
            post_build=True,
        )
        self.assertTrue(post_lock["changed"])
        self.assertLessEqual(stamp_path.stat().st_mtime_ns, out_lib.stat().st_mtime_ns)
        stamp_after_lock = stamp_path.read_text(encoding="utf-8")

        # A concurrent source edit during the build must NOT be swallowed by --post-build.
        _write(manifest.parent / "ravia_native/src/lib.rs", "pub fn val() -> i32 { 7777 }\n")
        post_src = STAMP.sync_stamp(
            manifest_path=manifest,
            target_dir=target_dir,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="default",
            extra_outputs=[out_lib],
            post_build=True,
        )
        self.assertFalse(post_src["changed"])
        self.assertEqual(stamp_after_lock, stamp_path.read_text(encoding="utf-8"))

        # Next pre-build check MUST detect the concurrent edit and invalidate.
        next_pre = STAMP.sync_stamp(
            manifest_path=manifest,
            target_dir=target_dir,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="default",
        )
        self.assertTrue(next_pre["changed"])
        self.assertFalse(out_lib.exists())

    def test_dangling_target_symlink_creates_real_target_and_stamp(self):
        manifest = _make_sample_workspace(self.tmp)
        kept = self.tmp / "artifacts/rust-kept/native"
        link = self.tmp / "native/target"
        link.symlink_to(Path("../artifacts/rust-kept/native"))
        self.assertFalse(kept.exists())

        res = STAMP.sync_stamp(
            manifest_path=manifest,
            target_dir=link,
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="default",
        )
        self.assertTrue(res["changed"])
        self.assertTrue(kept.is_dir())
        self.assertTrue(Path(res["stamp_file"]).is_file())

    def test_msbuild_targets_evaluates_new_crate_and_excludes_target_dir(self):
        _make_sample_workspace(self.tmp)
        native = self.tmp / "native"
        _write(native / "ravia_geometry/Cargo.toml", '[package]\nname = "ravia_geometry"\nversion = "0.1.0"\n')
        _write(native / "ravia_geometry/src/lib.rs", "pub fn ok() {}\n")
        _write(native / "target/debug/should_ignore.rs", "ignored\n")

        dst_targets = self.tmp / "tools/Ravia.NativeInputs.targets"
        dst_targets.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(TARGETS_FILE, dst_targets)
        eval_proj = _write(
            self.tmp / "Eval.proj",
            """<Project>
  <Import Project="tools/Ravia.NativeInputs.targets" />
</Project>
""",
        )

        def eval_items(include_three: str) -> set[str]:
            proc = subprocess.run(
                [
                    "dotnet",
                    "msbuild",
                    str(eval_proj),
                    "-nologo",
                    "-nr:false",
                    f"-p:_RaviaNativeInputsIncludeThree={include_three}",
                    "-getItem:RaviaNativeRustInputs",
                ],
                cwd=self.tmp,
                capture_output=True,
                text=True,
                check=True,
            )
            data = json.loads(proc.stdout)
            return {
                Path(item["FullPath"]).resolve().relative_to(native.resolve()).as_posix()
                for item in data["Items"]["RaviaNativeRustInputs"]
            }

        default_items = eval_items("false")
        self.assertIn("ravia_geometry/Cargo.toml", default_items)
        self.assertIn("ravia_geometry/src/lib.rs", default_items)
        self.assertIn("third_party/gpu-alloc/src/lib.rs", default_items)
        self.assertFalse(any(p.startswith("ravia_three/") for p in default_items))
        self.assertFalse(any(p.startswith("target/") for p in default_items))

        three_items = eval_items("true")
        self.assertIn("ravia_geometry/src/lib.rs", three_items)
        self.assertIn("ravia_three/build.rs", three_items)
        self.assertIn("ravia_three/third_party/ravia_basisu.cpp", three_items)
        self.assertFalse(any(p.startswith("target/") for p in three_items))


class RepositoryIntegrationTests(unittest.TestCase):
    def test_graph_has_zero_unresolved_edges_and_shared_targets_wired(self):
        manifest = planner.load_manifest(ROOT)
        tree = graph.work_tree(ROOT)
        built = graph.build(tree, manifest)
        self.assertEqual([], built.unresolved)

        consumers = (
            ROOT / "src/Ravia.App/msbuild/Ravia.Native.SourceBuild.proj",
            ROOT / "src/Ravia.Three/Ravia.Three.csproj",
            ROOT / "src/Ravia.Host.iOS/Ravia.Host.iOS.csproj",
            ROOT / "src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj",
        )
        for path in consumers:
            text = path.read_text(encoding="utf-8")
            self.assertIn("Ravia.NativeInputs.targets", text, str(path))
            self.assertIn("@(RaviaNativeRustInputs)", text, str(path))
            self.assertIn("$(_RaviaNativeStampScript)", text, str(path))
            for legacy in ("<RaviaRustInputs", "<RaviaThreeRustInputs", "<RaviaIosRustInputs", "<RaviaAndroidRustInputs"):
                self.assertNotIn(legacy, text, str(path))

        # Verify graph.py discovered Ravia.NativeInputs.targets and ravia-native-stamp.py for all 3 .csproj hosts.
        for proj in (
            "src/Ravia.Three/Ravia.Three.csproj",
            "src/Ravia.Host.iOS/Ravia.Host.iOS.csproj",
            "src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj",
        ):
            self.assertIn(proj, built.exact["tools/Ravia.NativeInputs.targets"])
            self.assertIn(proj, built.exact["tools/ravia-native-stamp.py"])

    def test_stamp_workspace_matches_cargo_metadata(self):
        meta = json.loads(
            subprocess.check_output(
                ["cargo", "metadata", "--format-version", "1", "--no-deps", "--manifest-path", str(ROOT / "native/Cargo.toml")],
                text=True,
            )
        )
        cargo_members = {pkg["name"] for pkg in meta["packages"]}

        three_stamp = STAMP.compute_stamp(
            manifest_path=ROOT / "native/Cargo.toml",
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="three",
        )
        self.assertLessEqual(cargo_members, set(three_stamp["crates"]))
        self.assertIn("gpu-alloc", three_stamp["crates"])
        self.assertIn("ravia_three/build.rs", three_stamp["inputs"])
        self.assertIn("ravia_three/third_party/ravia_basisu.cpp", three_stamp["inputs"])
        self.assertIn("third_party/gpu-alloc/src/lib.rs", three_stamp["inputs"])

        default_stamp = STAMP.compute_stamp(
            manifest_path=ROOT / "native/Cargo.toml",
            package="ravia_native",
            lib_name="ravia_native",
            target_os="desktop",
            rid="osx-arm64",
            profile="debug",
            flavor="default",
        )
        self.assertIn("ravia_native", default_stamp["crates"])
        self.assertIn("gpu-alloc", default_stamp["crates"])
        self.assertNotIn("ravia_three", default_stamp["crates"])


class LiveMsBuildCargoProbeTests(unittest.TestCase):
    """End-to-end proof through real MSBuild + real Cargo in a disposable temp workspace."""

    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp(prefix="ravia-native-probe-"))
        self.addCleanup(shutil.rmtree, self.tmp, True)

        # Copy the real MSBuild coalescer, shared targets, stamp script, and cargo wrapper.
        for rel in (
            "src/Ravia.App/msbuild/Ravia.Native.SourceBuild.proj",
            "tools/Ravia.NativeInputs.targets",
            "tools/ravia-native-stamp.py",
            "tools/ravia-cargo-build.sh",
        ):
            dst = self.tmp / rel
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(ROOT / rel, dst)

        # Create a minimal two-crate Rust workspace with a build.rs scanning assets/.
        native = self.tmp / "native"
        _write(
            native / "Cargo.toml",
            """[workspace]
members = ["ravia_native", "ravia_geometry"]
resolver = "2"
""",
        )
        _write(
            native / "ravia_geometry/Cargo.toml",
            """[package]
name = "ravia_geometry"
version = "0.1.0"
edition = "2021"
""",
        )
        _write(native / "ravia_geometry/src/lib.rs", "pub fn probe_value() -> i32 { 1001 }\n")
        _write(
            native / "ravia_native/Cargo.toml",
            """[package]
name = "ravia_native"
version = "0.1.0"
edition = "2021"

[lib]
name = "ravia_native"
crate-type = ["staticlib", "cdylib"]

[features]
default = ["software-renderer"]
software-renderer = []

[dependencies]
ravia_geometry = { path = "../ravia_geometry" }
""",
        )
        _write(
            native / "ravia_native/build.rs",
            """use std::{env, fs, path::Path};

fn main() {
    let assets_dir = Path::new("assets");
    let count = fs::read_dir(assets_dir)
        .unwrap()
        .filter_map(|e| e.ok())
        .filter(|e| e.path().is_file())
        .count();
    let out_dir = env::var("OUT_DIR").unwrap();
    fs::write(
        Path::new(&out_dir).join("asset_count.rs"),
        format!("pub const ASSET_COUNT: i32 = {count};\\n"),
    )
    .unwrap();
}
""",
        )
        _write(
            native / "ravia_native/src/lib.rs",
            """include!(concat!(env!("OUT_DIR"), "/asset_count.rs"));

#[no_mangle]
pub extern "C" fn ravia_probe_value() -> i32 {
    ravia_geometry::probe_value()
}

#[no_mangle]
pub extern "C" fn ravia_probe_asset_count() -> i32 {
    ASSET_COUNT
}
""",
        )
        _write(native / "ravia_native/assets/a.txt", "alpha\n")
        _write(native / "ravia_native/assets/b.txt", "beta\n")

    def _run_msbuild(self, *extra_args: str) -> subprocess.CompletedProcess:
        proj = self.tmp / "src/Ravia.App/msbuild/Ravia.Native.SourceBuild.proj"
        cmd = [
            "dotnet",
            "msbuild",
            str(proj),
            "-nologo",
            "-nr:false",
            "-t:BuildRaviaNativeDesktop",
            "-p:RaviaNativeProfile=debug",
            *extra_args,
        ]
        env = {k: v for k, v in os.environ.items() if k not in ("CARGO_TARGET_DIR", "RAVIA_CARGO_TARGET_DIR")}
        return subprocess.run(cmd, cwd=self.tmp, env=env, capture_output=True, text=True)

    def test_preserved_mtime_edit_deletion_noop_and_nuget_mode_end_to_end(self):
        # 1. Clean initial build through MSBuild + Cargo.
        r1 = self._run_msbuild()
        self.assertEqual(0, r1.returncode, r1.stdout + r1.stderr)

        dylib = self.tmp / "native/target/debug" / _dynamic_lib_name()
        self.assertTrue(dylib.is_file(), f"Expected built library at {dylib}")
        stamps = list((self.tmp / "native/target/.ravia-stamps").glob("desktop-*-debug-default.stamp"))
        self.assertEqual(1, len(stamps))
        stamp_file = stamps[0]

        self.assertEqual((1001, 2), _query_probe_symbols(dylib))

        # 2. No-op repeat preserves stamp mtime, stamp bytes, and dylib mtime (MSBuild skips Cargo).
        stamp_mtime_1 = stamp_file.stat().st_mtime_ns
        stamp_bytes_1 = stamp_file.read_bytes()
        dylib_mtime_1 = dylib.stat().st_mtime_ns
        r2 = self._run_msbuild()
        self.assertEqual(0, r2.returncode, r2.stdout + r2.stderr)
        self.assertEqual(stamp_mtime_1, stamp_file.stat().st_mtime_ns)
        self.assertEqual(stamp_bytes_1, stamp_file.read_bytes())
        self.assertEqual(dylib_mtime_1, dylib.stat().st_mtime_ns)

        # 3. Same-length, preserved-mtime edit inside ravia_geometry changes LIVE compiled probe behavior!
        geom_lib = self.tmp / "native/ravia_geometry/src/lib.rs"
        orig_stat = geom_lib.stat()
        replacement = "pub fn probe_value() -> i32 { 2002 }\n"
        self.assertEqual(len(replacement.encode("utf-8")), orig_stat.st_size)
        geom_lib.write_text(replacement, encoding="utf-8")
        os.utime(geom_lib, ns=(orig_stat.st_atime_ns, orig_stat.st_mtime_ns))
        self.assertEqual(orig_stat.st_mtime_ns, geom_lib.stat().st_mtime_ns)
        self.assertEqual(orig_stat.st_size, geom_lib.stat().st_size)

        r3 = self._run_msbuild()
        self.assertEqual(0, r3.returncode, r3.stdout + r3.stderr)
        self.assertNotEqual(stamp_bytes_1, stamp_file.read_bytes())
        self.assertEqual((2002, 2), _query_probe_symbols(dylib))

        # 4. File deletion inside assets/ invalidates both MSBuild and Cargo build.rs -> live probe output updates!
        (self.tmp / "native/ravia_native/assets/b.txt").unlink()
        r4 = self._run_msbuild()
        self.assertEqual(0, r4.returncode, r4.stdout + r4.stderr)
        self.assertEqual((2002, 1), _query_probe_symbols(dylib))

        # 5. NuGet mode preservation: RaviaPackNuGet=true AND absent native/Cargo.toml both succeed cleanly.
        dylib.unlink()
        r_pack = self._run_msbuild("-p:RaviaPackNuGet=true")
        self.assertEqual(0, r_pack.returncode, r_pack.stdout + r_pack.stderr)
        self.assertFalse(dylib.exists(), "RaviaPackNuGet=true must not invoke Cargo")

        shutil.rmtree(self.tmp / "native")
        r_absent = self._run_msbuild()
        self.assertEqual(0, r_absent.returncode, r_absent.stdout + r_absent.stderr)
        self.assertFalse((self.tmp / "native").exists(), "Absent native/Cargo.toml must not invoke Cargo")

    def test_workspace_dep_inheritance_per_crate_invalidation_record_clean_and_target_gating(self):
        native = self.tmp / "ws_probe/native"
        _write(
            native / "Cargo.toml",
            """[workspace]
members = ["ravia_native", "ravia_gpu", "ravia_three", "ravia_android_only"]
exclude = ["third_party"]
resolver = "2"

[workspace.dependencies]
ravia_gpu = { path = "ravia_gpu" }
ravia_three = { path = "ravia_three" }

[patch.crates-io]
gpu-alloc = { path = "third_party/gpu-alloc" }
""",
        )
        _write(native / "Cargo.lock", "# lock\n")
        _write(native / "third_party/gpu-alloc/Cargo.toml", '[package]\nname = "gpu-alloc"\nversion = "0.6.0"\n')
        _write(native / "third_party/gpu-alloc/src/lib.rs", "pub fn alloc() {}\n")
        _write(
            native / "ravia_native/Cargo.toml",
            """[package]
name = "ravia_native"
version = "0.1.0"
edition = "2021"

[features]
default = []
three = ["ravia_gpu/three"]

[dependencies]
ravia_gpu = { workspace = true }

[target.'cfg(target_os = "android")'.dependencies]
ravia_android_only = { path = "../ravia_android_only" }
""",
        )
        _write(native / "ravia_native/src/lib.rs", "pub fn a() -> i32 { 1 }\n")
        _write(
            native / "ravia_gpu/Cargo.toml",
            """[package]
name = "ravia_gpu"
version = "0.1.0"
edition = "2021"

[features]
three = ["dep:ravia_three"]

[dependencies]
ravia_three = { workspace = true, optional = true }
""",
        )
        _write(native / "ravia_gpu/src/lib.rs", "pub fn g() {}\n")
        _write(native / "ravia_three/Cargo.toml", '[package]\nname = "ravia_three"\nversion = "0.1.0"\n')
        _write(native / "ravia_three/src/lib.rs", "pub fn t() {}\n")
        _write(native / "ravia_android_only/Cargo.toml", '[package]\nname = "ravia_android_only"\nversion = "0.1.0"\n')
        _write(native / "ravia_android_only/src/lib.rs", "pub fn andr() {}\n")

        manifest = native / "Cargo.toml"
        default_st = STAMP.compute_stamp(manifest, "ravia_native", "ravia_native", "desktop", "osx-arm64", "debug", "default")
        three_st = STAMP.compute_stamp(manifest, "ravia_native", "ravia_native", "desktop", "osx-arm64", "debug", "three")
        android_st = STAMP.compute_stamp(
            manifest, "ravia_native", "ravia_native", "android", "android-arm64", "debug", "default",
            triples=["aarch64-linux-android"],
        )
        self.assertIn("ravia_gpu/src/lib.rs", default_st["inputs"])
        self.assertNotIn("ravia_three/src/lib.rs", default_st["inputs"])
        self.assertIn("ravia_three/src/lib.rs", three_st["inputs"])
        self.assertNotIn("ravia_android_only/src/lib.rs", default_st["inputs"])
        self.assertIn("ravia_android_only/src/lib.rs", android_st["inputs"])

        target_dir = native / "target"
        # First pre-build stamp establishes baseline before Cargo produces build units.
        first = STAMP.sync_stamp(
            manifest, target_dir, "ravia_native", "ravia_native", "desktop", "osx-arm64", "debug", "default",
        )
        self.assertTrue(first["changed"])

        gpu_alloc_unit = target_dir / "debug/deps/libgpu_alloc-1234567890abcdef.rlib"
        ravia_native_unit = target_dir / "debug/deps/libravia_native-1234567890abcdef.rlib"
        top_lib = target_dir / "debug/libravia_native.dylib"
        for p in (gpu_alloc_unit, ravia_native_unit, top_lib):
            _write(p, "bin")

        # Subsequent matching sync (e.g. MSBuild after Makefile pre-build stamp + cargo build) is a no-op!
        noop = STAMP.sync_stamp(
            manifest, target_dir, "ravia_native", "ravia_native", "desktop", "osx-arm64", "debug", "default",
        )
        self.assertFalse(noop["changed"])
        self.assertEqual([], noop["invalidated"])
        self.assertTrue(top_lib.is_file() and gpu_alloc_unit.is_file() and ravia_native_unit.is_file())

        # Edit ONLY ravia_native -> wipes ravia_native + top_lib, keeps untouched gpu-alloc cached!
        _write(native / "ravia_native/src/lib.rs", "pub fn a() -> i32 { 2 }\n")
        after = STAMP.sync_stamp(
            manifest, target_dir, "ravia_native", "ravia_native", "desktop", "osx-arm64", "debug", "default",
        )
        self.assertTrue(after["changed"])
        self.assertFalse(top_lib.is_file())
        self.assertFalse(ravia_native_unit.is_file())
        self.assertTrue(gpu_alloc_unit.is_file(), "untouched gpu-alloc unit should stay cached on ravia_native-only edit")


if __name__ == "__main__":
    unittest.main()
