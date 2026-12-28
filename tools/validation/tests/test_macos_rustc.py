"""Offline checks for Make's Darwin compiler hook. No Cargo build required."""

import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]


class MacRustcTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="cargo with spaces ")
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()
        self.wrapper = self.root / "ravia-macos-rustc.sh"
        shutil.copy2(ROOT / "tools" / self.wrapper.name, self.wrapper)
        self.compiler = self.root / "fake rustc"
        self.compiler.write_text('#!/bin/bash\nset -eu\nprintf "%s\\n" "$@"\nexit "$COMPILER_STATUS"\n')
        self.compiler.chmod(0o755)
        repair = self.root / "ravia-cargo-build.sh"
        repair.write_text('#!/bin/bash\nset -eu\nprintf "%s\\n" "$@" >> "$TRACE"\nexit "$REPAIR_STATUS"\n')
        repair.chmod(0o755)
        self.trace = self.root / "trace"
        self.dylib = self.root / "libexample-123.dylib"

    def compile(self, kind="proc-macro", compiler=0, repair=0):
        args = ["--crate-name", "example", "--crate-type", kind, "-C", "extra-filename=-123",
                "--out-dir", str(self.root), "-C", "opt-level=2"]
        env = dict(os.environ, COMPILER_STATUS=str(compiler), REPAIR_STATUS=str(repair),
                   TRACE=str(self.trace))
        result = subprocess.run([self.wrapper, self.compiler, *args], env=env,
                                text=True, capture_output=True)
        self.assertEqual(args, result.stdout.splitlines())
        return result.returncode

    def test_repairs_only_the_emitted_proc_macro_and_propagates_errors(self):
        self.dylib.touch()
        (self.root / "libother-456.dylib").touch()
        self.assertEqual(29, self.compile(repair=29))
        self.assertEqual(["--fix-macos-dylib", str(self.dylib)], self.trace.read_text().splitlines())

    def test_other_types_failed_compiles_and_queries_do_not_repair(self):
        self.assertEqual(0, self.compile())
        self.dylib.touch()
        self.assertEqual(0, self.compile("cdylib"))
        self.assertEqual(17, self.compile(compiler=17))
        self.assertFalse(self.trace.exists())

    def test_make_respects_user_overrides_and_other_platforms(self):
        shutil.copy2(ROOT / "Makefile", self.root)
        (self.root / "tools").mkdir()
        local = self.root / "tools" / self.wrapper.name
        shutil.copy2(self.wrapper, local)

        def wrapper(platform, target="lint", *make_args, **overrides):
            env = dict(os.environ)
            for key in ("RUSTC_WRAPPER", "CARGO_BUILD_RUSTC_WRAPPER", "MAKEFLAGS", "MAKEOVERRIDES"):
                env.pop(key, None)
            uname = self.root / "uname"
            uname.write_text(f"#!/bin/sh\necho {platform}\n")
            uname.chmod(0o755)
            env["PATH"] = str(self.root) + os.pathsep + env["PATH"]
            env["CARGO_HOME"] = str(self.root)
            env["RAVIA_RUN_EXTERNAL"] = str(self.root)  # Inspect the recipes behind the cleanup runner.
            env.update(overrides)
            # Exercise the target-specific environment with the real recipe replaced.
            return subprocess.check_output(
                ["make", "-s", "-f", "Makefile", "-f", "-", target, *make_args], cwd=self.root, env=env,
                input=target + ':\n\t@echo "$${RUSTC_WRAPPER-unset}"\n', text=True,
                stderr=subprocess.PIPE).strip()

        self.assertEqual(str(local), wrapper("Darwin"))
        self.assertEqual(str(local), wrapper("Darwin", "coverage"))
        self.assertEqual("unset", wrapper("Darwin", "baseline"))
        self.assertEqual("unset", wrapper("Linux"))
        self.assertEqual("custom", wrapper("Darwin", RUSTC_WRAPPER="custom"))
        self.assertEqual("", wrapper("Darwin", RUSTC_WRAPPER=""))
        self.assertEqual("unset", wrapper("Darwin", CARGO_BUILD_RUSTC_WRAPPER="custom"))
        alternate = self.root / "alternate"
        alternate.mkdir()
        (alternate / "config.toml").write_text('[build]\nrustc-wrapper = "sccache"\n')
        self.assertEqual("unset", wrapper("Darwin", "lint", f"CARGO_HOME={alternate}"))
        (self.root / "config.toml").write_text('[build]\nrustc-wrapper = "sccache"\n')
        self.assertEqual("unset", wrapper("Darwin"))
