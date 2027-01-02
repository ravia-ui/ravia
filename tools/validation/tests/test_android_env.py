"""Checks that Cargo gets the NDK compiler for Android. Uses a fake NDK, no compiler and no Cargo build."""

import os
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]
SCRIPT = ROOT / "tools/ravia-cargo-build.sh"


class AndroidEnvironmentTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="ravia-ndk-")
        self.addCleanup(temp.cleanup)
        self.home = Path(temp.name)
        self.env = {"PATH": os.environ["PATH"], "HOME": str(self.home)}

    def ndk(self, folder):
        for host in ("darwin-x86_64", "linux-x86_64"):
            tools = folder / "toolchains/llvm/prebuilt" / host / "bin"
            tools.mkdir(parents=True)
            clang = tools / "aarch64-linux-android28-clang"
            clang.write_text("")
            clang.chmod(0o755)

    def run_script(self, *command):
        return subprocess.run([SCRIPT, "--android-env", *command], env=self.env, capture_output=True, text=True)

    def test_newest_installed_ndk_supplies_every_tool(self):
        self.env["ANDROID_HOME"] = str(self.home / "sdk")
        for version in ("9.0.1", "28.2.1"):
            self.ndk(self.home / "sdk/ndk" / version)
        result = self.run_script("env")
        self.assertEqual(0, result.returncode, result.stderr)
        values = dict(line.split("=", 1) for line in result.stdout.splitlines() if "=" in line)
        for name, tool in (("CC", "aarch64-linux-android28-clang"), ("CXX", "aarch64-linux-android28-clang++"),
                           ("AR", "llvm-ar"), ("RANLIB", "llvm-ranlib")):
            path = Path(values[f"{name}_aarch64_linux_android"])
            self.assertEqual(tool, path.name)
            self.assertIn("28.2.1", path.parts)
        self.assertEqual(values["CC_aarch64_linux_android"], values["CARGO_TARGET_AARCH64_LINUX_ANDROID_LINKER"])

    def test_the_command_keeps_its_arguments_and_exit_code(self):
        self.ndk(self.home / "ndk")
        self.env["ANDROID_NDK_HOME"] = str(self.home / "ndk")
        result = self.run_script("sh", "-c", 'echo "$1"; exit 7', "sh", "two words")
        self.assertEqual((7, "two words\n"), (result.returncode, result.stdout))

    def test_a_missing_ndk_is_named_and_the_command_does_not_run(self):
        self.env["ANDROID_NDK_HOME"] = str(self.home / "missing")
        result = self.run_script("echo", "ran")
        self.assertEqual((1, ""), (result.returncode, result.stdout))
        self.assertIn("Android NDK not found", result.stderr)

    def test_make_supplies_it_to_every_android_check_and_stops_at_the_first_failure(self):
        recipe = subprocess.run(["make", "-n", "check-rust-mobile"], cwd=ROOT, capture_output=True, text=True,
                                check=True).stdout
        android = [line for line in recipe.splitlines() if "--target aarch64-linux-android" in line]
        self.assertEqual(2, len(android))
        for line in android:
            self.assertIn("tools/ravia-cargo-build.sh --android-env cargo check", line)
        self.assertIn("set -e;", recipe)


if __name__ == "__main__":
    unittest.main()
