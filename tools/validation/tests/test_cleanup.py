"""Lifecycle checks for per-run Rust cleanup. Disposable fixtures only, no Cargo or .NET build."""

import json
import os
from pathlib import Path
import shutil
import signal
import subprocess
import sys
import tempfile
import time
import unittest
from unittest.mock import patch

TOOLS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(TOOLS))
import cleanup

BUILD = "mkdir -p native/target/debug && echo lib > native/target/debug/libravia_native.a"


class CleanupTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="ravia-cl-", dir="/tmp")
        self.addCleanup(temp.cleanup)
        base = Path(temp.name).resolve()
        self.root = base / "repo"
        self.scratch = base / "tmp"
        self.scratch.mkdir()
        for relative in cleanup.LINKS.values():
            (self.root / relative).parent.mkdir(parents=True)
        self.space = cleanup.Workspace(self.root, self.scratch)
        self.link = self.root / "native/target"
        self.env = dict(os.environ, CARGO_HOME=str(base / "cargo"))

    def gate(self, script, **options):
        return cleanup.run(self.space, ["/bin/sh", "-c", script], env=self.env, **options)

    def report(self):
        paths = (self.space.runs / "reports").glob("*.json")
        return json.loads(max(paths, key=lambda p: p.stat().st_mtime_ns).read_text())

    def assert_clean(self):
        self.assertEqual([], list(self.scratch.iterdir()))
        self.assertEqual({"lock", "reports"}, {p.name for p in self.space.runs.iterdir()})
        for name, relative in (("native", "native/target"), ("m6b", "samples/Ravia.Samples.M6b/rust/target")):
            self.assertEqual(self.space.kept / name, (self.root / relative).resolve())

    def wait_for(self, condition, message):
        deadline = time.monotonic() + 15
        while not condition():
            self.assertLess(time.monotonic(), deadline, message)
            time.sleep(0.02)

    def start_runner(self, script, ignored=()):
        """A real runner process, so that it can be signalled or killed."""
        # A test run in the background inherits an ignored SIGINT, which the runner would respect.
        code = ("import signal, sys; sys.path.insert(0, sys.argv[1]); import cleanup; "
                "[signal.signal(n, signal.SIG_DFL) for n in cleanup.WATCHED]; "
                f"[signal.signal(n, signal.SIG_IGN) for n in {[int(n) for n in ignored]}]; "
                "sys.exit(cleanup.run(cleanup.Workspace(sys.argv[2], sys.argv[3]), "
                "['/bin/sh', '-c', sys.argv[4]]))")
        runner = subprocess.Popen([sys.executable, "-B", "-c", code, str(TOOLS), str(self.root),
                                   str(self.scratch), script], env=self.env,
                                  stderr=subprocess.DEVNULL)
        self.addCleanup(lambda: runner.poll() is None and runner.kill())
        self.wait_for((self.root / "ready").exists, "runner did not start its command")
        return runner

    # C1
    def test_success_and_failure_keep_the_exit_code_and_leave_nothing(self):
        for code in (0, 3):
            self.assertEqual(code, self.gate(f"{BUILD}; echo x > $TMPDIR/scratch; exit {code}"))
            self.assert_clean()
            report = self.report()
            self.assertEqual((code, 0), (report["exit"], report["residual_bytes"]))
            self.assertTrue(report["rust_built"])
            self.assertGreater(report["reclaimed_bytes"], 0)
        self.assertEqual(127, cleanup.run(self.space, ["/absent/tool"], env=self.env))
        self.assert_clean()

    def test_signals_stop_the_command_and_clean(self):
        for number in (signal.SIGINT, signal.SIGTERM, signal.SIGHUP, signal.SIGQUIT):
            with self.subTest(number):
                (self.root / "ready").unlink(missing_ok=True)
                runner = self.start_runner(f"{BUILD}; echo $$ > pid; sleep 60 & echo $! > ready; wait")
                self.wait_for(lambda: (self.root / "ready").read_text(), "no process ID")
                runner.send_signal(number)
                self.assertEqual(128 + number, runner.wait(20))
                for name in ("pid", "ready"):  # The command and what it started in the background.
                    self.assertIsNone(cleanup.started(int((self.root / name).read_text())))
                self.assert_clean()

    def test_repeated_signals_cannot_cut_the_cleanup_short(self):
        for attempt in range(6):
            (self.root / "ready").unlink(missing_ok=True)
            runner = self.start_runner(f"{BUILD}; echo $$ > pid; touch ready; sleep 60")
            for _ in range(5):
                if runner.poll() is None:
                    runner.send_signal(signal.SIGTERM)
                time.sleep(0.00001 * attempt)
            self.assertEqual(128 + signal.SIGTERM, runner.wait(20))
            self.assertIsNone(cleanup.started(int((self.root / "pid").read_text())))
            self.assert_clean()

    def test_a_signal_that_the_caller_ignores_stays_ignored(self):
        runner = self.start_runner(f"{BUILD}; touch ready; while [ ! -e go ]; do sleep 0.05; done",
                                   ignored=[signal.SIGHUP])
        runner.send_signal(signal.SIGHUP)
        time.sleep(0.3)
        (self.root / "go").touch()
        self.assertEqual(0, runner.wait(20))
        self.assert_clean()

    def test_a_signal_while_the_command_starts_does_not_orphan_it(self):
        real, children = subprocess.Popen, []

        def start(*args, **options):
            process = real(*args, **options)
            if options.get("start_new_session"):
                children.append(process.pid)
                os.kill(os.getpid(), signal.SIGTERM)
            return process
        with patch.object(subprocess, "Popen", start):
            self.assertEqual(128 + signal.SIGTERM, self.gate("sleep 60"))
        self.assertIsNone(cleanup.started(children[0]))
        self.assert_clean()

    def test_a_signal_after_a_runner_error_does_not_skip_the_cleanup(self):
        real = cleanup.stop_group

        def stop(process):
            os.kill(os.getpid(), signal.SIGTERM)
            real(process)
        with patch.object(cleanup, "wait", side_effect=OSError("no du")), \
                patch.object(cleanup, "stop_group", stop):
            self.assertEqual(1, self.gate("sleep 60"))
        self.assertEqual({"lock", "reports", *(p.name for p in self.space.runs.glob("*.json"))},
                         {p.name for p in self.space.runs.iterdir()})
        self.assertEqual([], list(self.scratch.iterdir()))

    def test_a_signal_during_the_start_waits_until_the_command_is_known(self):
        before = {number: signal.getsignal(number) for number in cleanup.WATCHED}
        signals = cleanup.Signals()
        try:
            signals.hold()
            os.kill(os.getpid(), signal.SIGTERM)
            with self.assertRaises(cleanup.Interrupted) as caught:
                signals.release()
            self.assertEqual(signal.SIGTERM, caught.exception.number)
            os.kill(os.getpid(), signal.SIGINT)  # The second one has no effect.
        finally:
            signals.restore()
        self.assertEqual(before, {number: signal.getsignal(number) for number in cleanup.WATCHED})

    def test_nobody_reading_the_messages_does_not_fail_a_gate(self):
        code = ("import sys; sys.path.insert(0, sys.argv[1]); import cleanup; "
                "sys.exit(cleanup.run(cleanup.Workspace(sys.argv[2], sys.argv[3]), ['true']))")
        read, write = os.pipe()
        os.close(read)
        result = subprocess.run([sys.executable, "-B", "-c", code, str(TOOLS), str(self.root),
                                 str(self.scratch)], env=self.env, stderr=write)
        os.close(write)
        self.assertEqual(0, result.returncode)

    # C2 and C3
    def test_killed_runner_blocks_until_its_child_ends_then_is_recovered(self):
        output = self.root / "samples/App/bin/Debug"
        output.mkdir(parents=True)
        runner = self.start_runner(f"{BUILD}; echo lib > {output}/libravia_native.dylib; echo m > {output}/App.dll; "
                                   "echo $$ > ready; exec sleep 60")
        time.sleep(0.3)
        child = int((self.root / "ready").read_text())
        runner.kill()
        runner.wait()
        abandoned = self.link.resolve().parent
        sibling = self.space.runs / "unrelated"
        sibling.mkdir()
        try:
            with self.assertRaisesRegex(cleanup.Stop, "live processes"):
                self.gate("exit 0")
            self.assertTrue((abandoned / "native/debug/libravia_native.a").exists())
        finally:
            os.kill(child, signal.SIGKILL)
        deadline = time.monotonic() + 10
        while cleanup.group_alive(child) and time.monotonic() < deadline:
            time.sleep(0.05)
        self.assertEqual(0, self.gate("test ! -e native/target/debug"))
        self.assertFalse(abandoned.exists())
        self.assertTrue(sibling.exists())
        self.assertEqual(["App.dll"], [p.name for p in output.iterdir()])

    def test_the_group_alone_keeps_an_abandoned_run_alive(self):
        ident = "0123abcd"
        self.space.runs.mkdir(parents=True)
        process = subprocess.Popen(["/bin/sh", "-c", "sleep 60 & echo; wait"], start_new_session=True,
                                   cwd="/", stdout=subprocess.PIPE)
        self.addCleanup(process.stdout.close)
        process.stdout.readline()
        record = {"id": ident, "paths": [str(p) for p in self.space.owned(ident)],
                  "owner": None, "child": {"pid": process.pid, "started": "another time"}}
        try:
            self.assertTrue(self.space.alive(record))
        finally:
            os.killpg(process.pid, signal.SIGKILL)
            process.wait()
        self.wait_for(lambda: not self.space.alive(record), "still alive")

    def test_a_writer_outside_the_group_cannot_reach_the_kept_build(self):
        writer = ("import os, sys, time; os.setsid(); f = open('native/target/late', 'w'); "
                  "open('writer', 'w').write(str(os.getpid())); time.sleep(60)")
        with patch.object(cleanup, "GRACE_SECONDS", 1):
            self.assertEqual(1, self.gate(f"{BUILD}; {sys.executable} -c \"{writer}\" & "
                                          "while [ ! -s writer ]; do sleep 0.05; done"))
        pid = int((self.root / "writer").read_text())
        try:
            self.assertRegex(self.report()["problems"][0], rf"still used by \S+ \({pid}\)$")
            self.assertFalse((self.space.kept / "native").exists())
            with self.assertRaisesRegex(cleanup.Stop, "live processes"):
                self.gate("exit 0")
        finally:
            os.kill(pid, signal.SIGKILL)
        self.wait_for(lambda: cleanup.started(pid) is None, "writer did not end")
        self.assertEqual(0, self.gate("exit 0"))
        self.assert_clean()

    def test_a_process_that_ends_soon_does_not_fail_the_run(self):
        user = ("import os, time; os.setsid(); f = open('native/target/late', 'w'); open('user', 'w').write('x'); "
                "time.sleep(1.5)")
        self.assertEqual(0, self.gate(f"{BUILD}; {sys.executable} -c \"{user}\" & "
                                      "while [ ! -s user ]; do sleep 0.05; done"))
        self.assert_clean()

    def test_a_run_never_takes_directories_that_exist(self):
        taken, free = "0123abcd", "89abcdef"
        (self.scratch / f"ravia-run-{taken}").mkdir()
        ids = iter([taken, free])
        with patch.object(cleanup.uuid, "uuid4", lambda: type("Id", (), {"hex": next(ids) + "0" * 24})):
            self.assertEqual(0, self.gate("exit 0"))
        self.assertEqual([f"ravia-run-{taken}"], [p.name for p in self.scratch.iterdir()])

    def test_a_missing_tool_or_linked_output_folder_stops_before_the_command(self):
        with patch.object(cleanup.shutil, "which", lambda name: None):
            with self.assertRaisesRegex(cleanup.Stop, "`ps` is missing"):
                self.gate("touch ran")
        elsewhere = self.root / "elsewhere"
        elsewhere.mkdir()
        (self.root / "artifacts").symlink_to(elsewhere)
        with self.assertRaisesRegex(cleanup.Stop, "artifacts is a link"):
            self.gate("touch ran")
        self.assertFalse((self.root / "ran").exists())

    def test_open_files_are_found_below_an_accented_path(self):
        folder = self.root / "zażółć"
        folder.mkdir()
        user = subprocess.Popen(["sleep", "60"], cwd=folder)
        try:
            with patch.dict(os.environ, {"LC_ALL": "C"}):
                self.wait_for(lambda: cleanup.users_of([folder]), "the process was not found")
        finally:
            user.kill()
            user.wait()

    def test_process_in_its_own_session_keeps_an_abandoned_run_alive(self):
        ident = "0123abcd"
        paths = self.space.owned(ident)
        self.space.runs.mkdir(parents=True)
        for path in paths:
            path.mkdir()
        self.space.write({"id": ident, "paths": [str(p) for p in paths],
                          "owner": {"pid": os.getpid(), "started": "another time"}})
        user = subprocess.Popen(["sleep", "60"], cwd=paths[0], start_new_session=True)
        try:
            with self.assertRaisesRegex(cleanup.Stop, "live processes"):
                self.gate("exit 0")
        finally:
            user.kill()
            user.wait()
        self.assertEqual(0, self.gate("exit 0"))
        self.assert_clean()

    # C4
    def test_real_directory_stops_the_run_and_adoption_loses_nothing(self):
        self.link.mkdir()
        (self.link / "mine").write_text("keep")
        with self.assertRaisesRegex(cleanup.Stop, "rust-adopt"):
            self.gate("touch ran")
        self.assertFalse((self.root / "ran").exists())
        self.assertEqual("keep", (self.link / "mine").read_text())
        with open(self.link / "mine"):
            with self.assertRaisesRegex(cleanup.Stop, "in use"):
                self.space.adopt()
        self.space.adopt()
        self.assertEqual("keep", (self.space.kept / "native/mine").read_text())
        self.assertEqual(0, self.gate("test ! -e native/target/mine"))
        self.assertEqual("keep", (self.link / "mine").read_text())

    def test_foreign_link_is_refused(self):
        elsewhere = self.root / "elsewhere"
        elsewhere.mkdir()
        self.link.symlink_to(elsewhere)
        with self.assertRaisesRegex(cleanup.Stop, "does not manage"):
            self.gate("exit 0")
        self.assertEqual(elsewhere, Path(os.readlink(self.link)))

    def test_a_moved_checkout_keeps_its_kept_build(self):
        self.assertEqual(0, self.gate(BUILD, keep=True))
        moved = self.root.with_name("moved")
        self.root.rename(moved)
        self.space = cleanup.Workspace(moved, self.scratch)
        self.assertEqual(0, self.gate("test ! -e native/target/debug"))
        self.assertTrue((moved / "native/target/debug/libravia_native.a").exists())

    # C5
    def test_tampered_manifests_cannot_widen_deletion(self):
        ident = "0123abcd"
        self.space.runs.mkdir(parents=True)
        victim = self.space.runs / "89abcdef"
        victim.mkdir()
        good = [str(p) for p in self.space.owned(ident)]
        for paths in (["/"], [str(victim)], [good[0], str(self.root)], good + [str(victim)]):
            with self.assertRaises(cleanup.Stop):
                self.space.delete({"id": ident, "paths": paths})
        for name in ("", "..", "../../x", "0123ABCD", "0123abcd\n"):
            with self.assertRaises(cleanup.Stop):
                self.space.owned(name)
        # An owned name that is really a link to something else.
        (self.space.runs / ident).symlink_to(victim)
        with self.assertRaises(cleanup.Stop):
            self.space.delete({"id": ident, "paths": good})
        self.assertTrue(victim.is_dir())
        # A parent folder that became a link after the run started.
        (self.space.runs / ident).unlink()
        elsewhere = self.root / "elsewhere"
        (elsewhere / ident).mkdir(parents=True)
        self.space.runs.rename(self.root / "aside")
        self.space.runs.symlink_to(elsewhere)
        with self.assertRaisesRegex(cleanup.Stop, "through a link"):
            self.space.delete({"id": ident, "paths": good})
        self.assertTrue((elsewhere / ident).is_dir())

    def test_links_inside_a_run_are_not_followed(self):
        outside = self.root / "outside"
        outside.mkdir()
        (outside / "file").touch()
        self.assertEqual(0, self.gate("ln -s $PWD/outside native/target/link"))
        self.assertTrue((outside / "file").exists())

    # C6
    @unittest.skipUnless(sys.platform == "darwin", "needs chflags")
    def test_undeletable_file_fails_the_run_and_is_named(self):
        lock_file = f"{BUILD}; chflags uchg native/target/debug/libravia_native.a"
        try:
            self.assertEqual(1, self.gate(lock_file))
            report = self.report()
            self.assertGreater(report["residual_bytes"], 0)
            self.assertIn("bytes left", report["problems"][0])
            with self.assertRaisesRegex(cleanup.Stop, "could not be deleted"):
                self.gate("exit 0")
        finally:
            subprocess.run(["chflags", "-R", "nouchg", str(self.space.runs)], check=True)
        self.assertEqual(0, self.gate("exit 0"))
        self.assert_clean()
        self.assertEqual(9, self.gate(f"{BUILD}; chmod 500 native/target/debug; exit 9"))
        self.assert_clean()

    # C7
    def test_nested_gate_joins_only_a_live_run_of_this_worktree(self):
        self.assertFalse(self.space.inside(None))
        self.assertFalse(self.space.inside("0123abcd"))
        probe = (f"{sys.executable} -B -c \"import sys; sys.path.insert(0, '{TOOLS}'); import cleanup, os; "
                 f"sys.exit(not cleanup.Workspace('{self.root}', '{self.scratch}')"
                 ".inside(os.environ['RAVIA_RUN_ID']))\"")
        self.assertEqual(0, self.gate(probe))
        # `ps` prints local time, so a nested command in another zone once missed its parent.
        self.assertEqual(0, self.gate(f"export TZ=Asia/Tokyo; {probe}"))
        ident = "0123abcd"
        self.space.write({"id": ident, "owner": {"pid": os.getpid(), "started": "another time"}})
        self.assertFalse(self.space.inside(ident))

    def test_a_command_never_waits_for_its_own_parent(self):
        self.space.runs.mkdir(parents=True)
        self.space.write({"id": "0123abcd", "owner": None})
        with cleanup.lock(self.space, "parent"):
            with self.assertRaisesRegex(cleanup.Stop, "could not be confirmed"):
                cleanup.lock(self.space, "child", "0123abcd")

    def test_temporary_files_and_build_nodes_belong_to_the_run(self):
        self.assertEqual(0, self.gate(
            'test "$TMPDIR" = "$RAVIA_RUN_TMP/" && test "$TMP" = "$RAVIA_RUN_TMP" && '
            'test "$TEMP" = "$RAVIA_RUN_TMP" && test "$MSBUILDDISABLENODEREUSE" = 1'))
        if sys.platform == "darwin":  # Shared, like the package cache that its locks protect.
            self.assertEqual(0, self.gate('case "$NUGET_SCRATCH" in "$RAVIA_RUN_TMP"*) exit 1;; */NuGetScratch) ;; '
                                          '*) exit 1;; esac'))

    # C8, at the level this tool can prove
    def test_managed_only_run_reports_no_rust_output(self):
        self.assertEqual(0, self.gate("exit 0"))
        self.assertFalse(self.report()["rust_built"])

    def test_kept_builds_survive_gates_which_never_see_them(self):
        self.assertEqual(0, self.gate(BUILD, keep=True))
        self.assertTrue((self.link / "debug/libravia_native.a").exists())
        self.assertEqual(0, self.gate("test ! -e native/target/debug"))
        self.assertTrue((self.link / "debug/libravia_native.a").exists())
        self.assert_clean()
        output = self.root / "tests/App/bin/Debug"
        output.mkdir(parents=True)
        self.assertEqual(0, self.gate(f"echo lib > {output}/libravia_native.dylib", keep=True))
        self.assertTrue((output / "libravia_native.dylib").exists())

    def test_staged_native_copies_go_but_managed_and_older_outputs_stay(self):
        output = self.root / "tests/App/bin/Debug"
        rust = self.root / "tests/App/obj/Debug/ravia-rust"
        output.mkdir(parents=True)
        (output / "libravia_native.so").write_text("older")
        time.sleep(1.1)
        self.assertEqual(0, self.gate(
            f"{BUILD}; cp -p native/target/debug/libravia_native.a {output}/; echo m > {output}/App.dll; "
            f"echo o > {output}/libother.dylib; mkdir -p {rust}/app.xcframework; echo a > {rust}/libapp.a; "
            f"echo g > {rust}/app.g.cs; mkdir {output}/Packed.app; echo a > {output}/Packed.app/libravia_native.dylib"))
        self.assertTrue((output / "Packed.app/libravia_native.dylib").exists())
        self.assertEqual({"App.dll", "Packed.app", "libother.dylib", "libravia_native.so"},
                         {p.name for p in output.iterdir()})
        self.assertEqual({"app.g.cs"}, {p.name for p in rust.iterdir()})

    def test_cargo_redirects_are_removed_or_refused(self):
        self.env["CARGO_TARGET_DIR"] = "/elsewhere"
        self.assertEqual(0, self.gate('test -z "${CARGO_TARGET_DIR:-}"'))
        home = Path(self.env["CARGO_HOME"])
        home.mkdir()
        (home / "config.toml").write_text('[build]\ntarget-dir = "/elsewhere"\n')
        with self.assertRaisesRegex(cleanup.Stop, "redirect Cargo"):
            self.gate("exit 0")

    @unittest.skipUnless(sys.platform == "darwin", "Only Xcode links proc macros that need the repair")
    def test_cold_macos_builds_get_the_proc_macro_repair(self):
        for key in ("RUSTC_WRAPPER", "CARGO_BUILD_RUSTC_WRAPPER"):
            self.env.pop(key, None)
        wrapper = self.root / "tools/ravia-macos-rustc.sh"
        wrapper.parent.mkdir()
        shutil.copy2(TOOLS.parent / wrapper.name, wrapper)
        supplied = f'test "$RUSTC_WRAPPER" = "{wrapper}"'
        self.assertEqual(0, self.gate(supplied))
        self.assertEqual(0, self.gate(supplied, keep=True))
        # A choice that someone already made wins, including an empty one.
        for key, value in (("RUSTC_WRAPPER", ""), ("RUSTC_WRAPPER", "mine"), ("CARGO_BUILD_RUSTC_WRAPPER", "mine")):
            with self.subTest(key=key, value=value), patch.dict(self.env, {key: value}):
                self.assertEqual(0, self.gate(f'test "${{RUSTC_WRAPPER-}}" = "{value if key[0] == "R" else ""}"'))
        home = Path(self.env["CARGO_HOME"])
        home.mkdir()
        (home / "config.toml").write_text('[build]\nrustc-wrapper = "sccache"\n')
        self.assertEqual(0, self.gate('test -z "${RUSTC_WRAPPER+set}"'))

    def test_a_live_run_in_another_worktree_is_left_alone(self):
        runner = self.start_runner(f"{BUILD}; touch ready; while [ ! -e go ]; do sleep 0.05; done; "
                                   "test -f native/target/debug/libravia_native.a")
        sibling = self.root.with_name("sibling")
        for relative in cleanup.LINKS.values():
            (sibling / relative).parent.mkdir(parents=True)
        space = cleanup.Workspace(sibling, self.scratch)
        self.assertEqual(0, cleanup.run(space, ["/bin/sh", "-c", BUILD], env=self.env))
        space.recover()
        self.assertEqual(1, len(list(self.scratch.iterdir())))
        (self.root / "go").touch()
        self.assertEqual(0, runner.wait(20))
        self.assert_clean()

    def test_runs_in_one_worktree_take_turns(self):
        runner = self.start_runner("touch ready; sleep 1; echo first >> order")
        self.assertEqual(0, self.gate("echo second >> order"))
        self.assertEqual(0, runner.wait(20))
        self.assertEqual(["first", "second"], (self.root / "order").read_text().split())


@unittest.skipIf(shutil.which("make") is None, "needs make")
class MakeHandoffTests(unittest.TestCase):
    """The real Makefile with a stand-in for its runner. No recipe of a gate is executed."""

    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()
        (self.root / "tools/validation").mkdir(parents=True)
        shutil.copy2(TOOLS.parents[1] / "Makefile", self.root)
        hook = self.root / "tools/ravia-macos-rustc.sh"
        hook.write_text("#!/bin/sh\necho default\n")
        hook.chmod(0o755)
        (self.root / "tools/validation/cleanup.py").write_text(
            "import sys\nif sys.argv[1] == 'inside': print('no')\n"
            "else: print('RUNNER', *[a.rsplit('/', 1)[-1] for a in sys.argv[1:]]); sys.exit(4)\n")

    def make(self, *arguments, **env):
        clean = {k: v for k, v in os.environ.items()
                 if not k.startswith(("RAVIA_", "MAKE", "MFLAGS"))}
        return subprocess.run(["make", *arguments], cwd=self.root, env=dict(clean, **env),
                              capture_output=True, text=True)

    def test_goals_choose_a_mode_once(self):
        for goals, mode in ((["ci"], "gate"), (["lint", "docs"], "gate"), (["build"], "keep"),
                            (["clean-temp"], "keep"), (["test-lane", "PROJECT=none"], "gate")):
            result = self.make(*goals)
            self.assertEqual(2, result.returncode, result.stderr)
            names = [g for g in goals if "=" not in g]
            self.assertEqual([f"RUNNER {mode} -- make {' '.join(names)}"], result.stdout.splitlines())

    def test_unmanaged_goal_and_dry_run_bypass_the_runner(self):
        self.assertNotIn("RUNNER", self.make("help").stdout)
        for flags in (["-n"], ["-kn"]):
            result = self.make(*flags, "ci")
            self.assertNotIn("RUNNER", result.stdout)
            self.assertIn("dotnet format", result.stdout)
        self.assertIn("RUNNER", self.make("--no-print-directory", "ci").stdout)

    def test_mixed_goals_are_rejected_and_stale_ids_do_not_bypass(self):
        result = self.make("build-release", "test")
        self.assertNotEqual(0, result.returncode)
        self.assertIn("separately", result.stderr)
        self.assertNotIn("RUNNER", result.stdout)
        self.assertIn("RUNNER", self.make("ci", RAVIA_RUN_ID="0123abcd").stdout)

    def test_a_target_directory_on_the_command_line_is_refused(self):
        result = self.make("lint", "CARGO_TARGET_DIR=/elsewhere")
        self.assertNotEqual(0, result.returncode)
        self.assertIn("CARGO_TARGET_DIR cannot be set", result.stderr)
        self.assertNotIn("RUNNER", result.stdout)
        self.assertIn("RUNNER", self.make("lint", CARGO_TARGET_DIR="/elsewhere").stdout)

    def test_baseline_snapshot_owns_its_own_run(self):
        project = "PROJECT="  # An empty project prints usage and builds nothing.
        self.assertNotIn("RUNNER", self.make("test-lane", project,
                                             RAVIA_RUN_EXTERNAL=str(self.root)).stdout)
        self.assertIn("RUNNER", self.make("test-lane", project, RAVIA_RUN_EXTERNAL="/other").stdout)


    def test_lane_fails_without_a_matching_test_and_keeps_the_exit_code(self):
        (self.root / "bin").mkdir()
        dotnet = self.root / "bin/dotnet"
        dotnet.write_text('#!/bin/sh\nprintf "ARG %s\\n" "$@"\nexit "$FAKE_EXIT"\n')
        dotnet.chmod(0o755)
        path = f"{dotnet.parent}{os.pathsep}{os.environ['PATH']}"
        for extra in ([], ["FILTER=FullyQualifiedName~One|FullyQualifiedName~Two"]):
            for reports in ([], [f"TEST_RESULTS={self.root}"]):
                for code in (0, 3):
                    with self.subTest(extra=extra, reports=reports, code=code):
                        result = self.make("test-lane", "PROJECT=tests/A", *extra, *reports, PATH=path,
                                           FAKE_EXIT=str(code), RAVIA_RUN_EXTERNAL=str(self.root))
                        given = [line[4:] for line in result.stdout.splitlines() if line.startswith("ARG ")]
                        self.assertEqual(["--", "RunConfiguration.TreatNoTestsAsError=true"], given[-2:])
                        self.assertEqual(bool(extra), "--filter" in given)
                        self.assertEqual(bool(reports), "--results-directory" in given)
                        self.assertEqual(code == 0, result.returncode == 0)
                        self.assertEqual(code == 3, "Error 3" in result.stderr)

    def test_w52_dev_cache_eligibility_and_hard_bypass(self):
        # Default (RAVIA_DEV_CACHE unset or 0) never passes --dev-cache-scope.
        for env in ({}, {"RAVIA_DEV_CACHE": "0"}):
            res = self.make("test-lane", "PROJECT=tests/Ravia.Controls.Rendering.Tests/Ravia.Controls.Rendering.Tests.csproj", **env)
            self.assertEqual(["RUNNER gate -- make test-lane"], res.stdout.splitlines())
        # Eligible single-goal test-lane (Source Debug) passes --dev-cache-scope=engine.
        res = self.make(
            "test-lane", "PROJECT=tests/Ravia.Controls.Rendering.Tests/Ravia.Controls.Rendering.Tests.csproj",
            RAVIA_DEV_CACHE="1",
        )
        self.assertEqual(["RUNNER gate --dev-cache-scope=engine -- make test-lane"], res.stdout.splitlines())
        # Ineligible test-lane targets (ManagedOnly, none, Prebuilt, Release, bypass) never pass --dev-cache-scope.
        for extra, env in (
            (["PROJECT=tests/Ravia.Audio.Tests/Ravia.Audio.Tests.csproj"], {"RAVIA_DEV_CACHE": "1"}),
            (["PROJECT=tests/Ravia.Compiler.Tests/Ravia.Compiler.Tests.csproj"], {"RAVIA_DEV_CACHE": "1"}),
            (["PROJECT=tests/Ravia.LanguageServer.Tests/Ravia.LanguageServer.Tests.csproj"], {"RAVIA_DEV_CACHE": "1"}),
            (["PROJECT=tests/Ravia.Controls.Rendering.Tests/Ravia.Controls.Rendering.Tests.csproj", "RaviaNativeMode=Prebuilt"], {"RAVIA_DEV_CACHE": "1"}),
            (["PROJECT=tests/Ravia.Controls.Rendering.Tests/Ravia.Controls.Rendering.Tests.csproj", "CONFIGURATION=Release"], {"RAVIA_DEV_CACHE": "1"}),
            (["PROJECT=tests/Ravia.Controls.Rendering.Tests/Ravia.Controls.Rendering.Tests.csproj"], {"RAVIA_DEV_CACHE": "1", "RAVIA_DEV_CACHE_BYPASS": "1"}),
            (["PROJECT=tests/Ravia.Controls.Rendering.Tests/Ravia.Controls.Rendering.Tests.csproj"], {"RAVIA_DEV_CACHE": "1", "CI": "true"}),
        ):
            res = self.make("test-lane", *extra, **env)
            self.assertEqual(["RUNNER gate -- make test-lane"], res.stdout.splitlines(), f"extra={extra} env={env}")
        # Eligible test-native-layer passes crate/features/no-default-features flags.
        res = self.make("test-native-layer", "CRATE=ravia_three", "FEATURES=basisu", "NO_DEFAULT_FEATURES=1", RAVIA_DEV_CACHE="1")
        self.assertEqual(
            ["RUNNER gate --dev-cache-scope=crate --dev-cache-crate=ravia_three --dev-cache-features=basisu --dev-cache-no-default-features -- make test-native-layer"],
            res.stdout.splitlines(),
        )
        # Unapproved crate passes no --dev-cache-scope.
        res = self.make("test-native-layer", "CRATE=ravia_native", RAVIA_DEV_CACHE="1")
        self.assertEqual(["RUNNER gate -- make test-native-layer"], res.stdout.splitlines())
        # Eligible quick passes --dev-cache-scope=quick (deferred inside runner.py).
        res = self.make("quick", RAVIA_DEV_CACHE="1")
        self.assertEqual(["RUNNER gate --dev-cache-scope=quick -- make quick"], res.stdout.splitlines())
        # Integration, affected, coverage, pack, aot-check, lint, test, test-native-consumers, and mixed goals ALWAYS bypass.
        for goals in (
            ["affected"], ["ci"], ["coverage"], ["pack"], ["verify-nuget"], ["aot-check"],
            ["lint"], ["test"], ["test-native-consumers", "FILTER=x"], ["quick", "affected"],
            ["test-lane", "affected", "PROJECT=tests/Ravia.Controls.Rendering.Tests/Ravia.Controls.Rendering.Tests.csproj"],
        ):
            res = self.make(*goals, RAVIA_DEV_CACHE="1")
            self.assertNotIn("--dev-cache-scope", res.stdout, f"goals={goals}: {res.stdout}")

    def test_w52_clean_dev_cache_invokes_purge_mode(self):
        res = self.make("clean-dev-cache")
        self.assertIn("RUNNER purge-dev-cache", res.stdout)

    @unittest.skipUnless(sys.platform == "darwin", "macOS deployment target parity")
    def test_w52_makefile_exports_macosx_deployment_target_to_outer_cleanup(self):
        (self.root / "tools/validation/cleanup.py").write_text(
            "import os, sys\n"
            "if sys.argv[1] == 'inside': print('no')\n"
            "else: print('MDT=' + os.environ.get('MACOSX_DEPLOYMENT_TARGET', '')); sys.exit(4)\n"
        )
        clean = {k: v for k, v in os.environ.items()
                 if not k.startswith(("RAVIA_", "MAKE", "MFLAGS")) and k != "MACOSX_DEPLOYMENT_TARGET"}
        res = subprocess.run(
            ["make", "test-lane", "PROJECT=tests/Ravia.Controls.Rendering.Tests/Ravia.Controls.Rendering.Tests.csproj"],
            cwd=self.root, env=dict(clean, RAVIA_DEV_CACHE="1"), capture_output=True, text=True,
        )
        self.assertIn("MDT=13.0", res.stdout.splitlines())
        res_override = subprocess.run(
            ["make", "test-lane", "PROJECT=tests/Ravia.Controls.Rendering.Tests/Ravia.Controls.Rendering.Tests.csproj"],
            cwd=self.root, env=dict(clean, RAVIA_DEV_CACHE="1", MACOSX_DEPLOYMENT_TARGET="14.2"),
            capture_output=True, text=True,
        )
        self.assertIn("MDT=14.2", res_override.stdout.splitlines())


class CleanupDevCacheLifecycleTests(unittest.TestCase):
    """End-to-end cleanup.py <-> developer_cache lifecycle, bypass, deferred quick, and safety tests."""

    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="ravia-cldc-", dir="/tmp")
        self.addCleanup(temp.cleanup)
        base = Path(temp.name).resolve()
        self.root = base / "repo"
        self.scratch = base / "tmp"
        self.scratch.mkdir()
        for relative in cleanup.LINKS.values():
            (self.root / relative).parent.mkdir(parents=True)
        self.space = cleanup.Workspace(self.root, self.scratch)
        self.env = dict(os.environ, CARGO_HOME=str(base / "cargo"))

    def _report(self):
        paths = (self.space.runs / "reports").glob("*.json")
        return json.loads(max(paths, key=lambda p: p.stat().st_mtime_ns).read_text())

    def _make_fake_entry(self, kind="engine", key="deadbeef", payload_text="lib-bytes"):
        entry = self.root / "artifacts/rust-developer/entries" / kind / key
        (entry / "payload").mkdir(parents=True, exist_ok=True)
        (self.root / "artifacts/rust-developer/schema.json").write_text('{"schema_version":1}\n')
        pfile = entry / "payload/libravia_native.dylib"
        pfile.write_text(payload_text)
        import hashlib
        digest = hashlib.sha256(payload_text.encode()).hexdigest()
        manifest = {
            "schema_version": 1, "kind": kind, "key": key, "worktree": str(self.root),
            "last_used_ns": 12345, "created_ns": 12345,
            "files": [{"payload_rel": "libravia_native.dylib", "target_rel": "debug/libravia_native.dylib",
                       "size": len(payload_text), "sha256": digest}],
        }
        (entry / "manifest.json").write_text(json.dumps(manifest))
        return entry

    def test_bypass_performs_zero_reads_and_zero_writes_and_sets_bypass_env(self):
        entry = self._make_fake_entry()
        manifest_path = entry / "manifest.json"
        before_text = manifest_path.read_text()
        out = self.root / "child.env"
        with patch.object(cleanup.developer_cache, "recover", side_effect=AssertionError("recover must not run on bypass")), \
                patch.object(cleanup.developer_cache, "prepare_engine", side_effect=AssertionError("prepare must not run on bypass")), \
                patch.object(cleanup.developer_cache, "stats", side_effect=AssertionError("stats must not run on bypass")):
            env = dict(self.env, RAVIA_DEV_CACHE="1", RAVIA_DEV_CACHE_GRANT="12345678:quick")
            code = cleanup.run(
                self.space,
                ["/bin/sh", "-c", f"env > {out}"],
                env=env,
                dev_cache_scope="none",
            )
        self.assertEqual(0, code)
        child_env = dict(line.split("=", 1) for line in out.read_text().splitlines() if "=" in line)
        self.assertEqual("1", child_env.get("RAVIA_DEV_CACHE_BYPASS"))
        self.assertNotIn("RAVIA_DEV_CACHE", child_env)
        self.assertNotIn("RAVIA_DEV_CACHE_GRANT", child_env)
        self.assertEqual(before_text, manifest_path.read_text())
        rep = self._report()
        self.assertEqual("bypass", rep["dev_cache_status"])
        self.assertNotIn("dev_cache_retained_bytes", rep)
        self.assertEqual(0, rep["residual_bytes"])

    def test_quick_unused_managed_only_never_touches_developer_cache(self):
        with patch.object(cleanup.developer_cache, "recover", side_effect=AssertionError("must not recover on unused quick")), \
                patch.object(cleanup.developer_cache, "prepare_engine", side_effect=AssertionError("must not prepare on unused quick")), \
                patch.object(cleanup.developer_cache, "stats", side_effect=AssertionError("must not stat on unused quick")):
            code = cleanup.run(
                self.space,
                ["/bin/sh", "-c", 'test -n "$RAVIA_DEV_CACHE_GRANT" && test -n "$RAVIA_DEV_CACHE_STAGED_FILE"'],
                env=dict(self.env, RAVIA_DEV_CACHE="1"),
                dev_cache_scope="quick",
            )
        self.assertEqual(0, code)
        self.assertFalse((self.root / "artifacts/rust-developer").exists())
        rep = self._report()
        self.assertEqual("unused", rep["dev_cache_status"])
        self.assertEqual(0, rep["residual_bytes"])

    def test_quick_commits_after_finish_on_success_and_aborts_on_failure(self):
        events = []

        def fake_commit(root, run_id, staged, *, max_bytes):
            # Confirm disposable scratch has already been deleted before commit_publish!
            self.assertEqual([], list(self.scratch.iterdir()))
            events.append(("commit", run_id, staged["key"]))
            return {"published": True, "bytes": 12}

        def fake_abort(root, run_id, staged):
            events.append(("abort", run_id, staged["key"]))

        script_ok = (
            'printf \'{"used": true, "status": "miss", "staged": [{"run_id": "%s-eng", "kind": "engine", "key": "k1"}]}\' '
            '"$RAVIA_RUN_ID" > "$RAVIA_DEV_CACHE_STAGED_FILE"'
        )
        with patch.object(cleanup.developer_cache, "commit_publish", side_effect=fake_commit), \
                patch.object(cleanup.developer_cache, "abort_staging", side_effect=fake_abort), \
                patch.object(cleanup.developer_cache, "stats", return_value={"retained_bytes": 1234, "entry_count": 1}):
            self.assertEqual(0, cleanup.run(self.space, ["/bin/sh", "-c", script_ok], env=self.env, dev_cache_scope="quick"))
            rep_ok = self._report()
            self.assertEqual("published", rep_ok["dev_cache_status"])
            self.assertEqual(1234, rep_ok["dev_cache_retained_bytes"])
            self.assertEqual(0, rep_ok["residual_bytes"])

            # Non-zero exit must read staged file before finish() deletes TMPDIR and call abort_staging!
            self.assertEqual(5, cleanup.run(
                self.space, ["/bin/sh", "-c", script_ok + "; exit 5"], env=self.env, dev_cache_scope="quick",
            ))
            rep_fail = self._report()
            self.assertEqual("aborted", rep_fail["dev_cache_status"])
            self.assertEqual(0, rep_fail["residual_bytes"])

        self.assertEqual(["commit", "abort"], [e[0] for e in events])

    def test_max_bytes_zero_purges_and_bypasses_on_quick(self):
        self._make_fake_entry()
        code = cleanup.run(
            self.space,
            ["/bin/sh", "-c", 'test "$RAVIA_DEV_CACHE_BYPASS" = "1" && test -z "$RAVIA_DEV_CACHE_GRANT"'],
            env=dict(self.env, RAVIA_DEV_CACHE_MAX_BYTES="0"),
            dev_cache_scope="quick",
        )
        self.assertEqual(0, code)
        rep = self._report()
        self.assertEqual("bypass", rep["dev_cache_status"])
        self.assertEqual(0, rep["dev_cache_retained_bytes"])
        self.assertEqual(0, cleanup.developer_cache.stats(self.root)["entry_count"])

    def test_unsafe_symlink_store_fails_hard_without_outside_deletion(self):
        outside = self.root.parent / "outside-keep"
        outside.mkdir()
        sentinel = outside / "keep.txt"
        sentinel.write_text("precious")
        dev_root = self.root / "artifacts/rust-developer"
        dev_root.parent.mkdir(parents=True, exist_ok=True)
        dev_root.symlink_to(outside)
        with self.assertRaises(cleanup.Stop):
            cleanup.run(self.space, ["true"], env=self.env, dev_cache_scope="engine")
        self.assertTrue(sentinel.is_file())

    @unittest.skipUnless(sys.platform == "darwin", "macOS deployment target parity")
    def test_darwin_default_deployment_target_matches_prepare_stage_and_child(self):
        seen_envs = []

        def fake_prepare(root, run_id, scratch, *, rid, profile, env, max_bytes):
            seen_envs.append(("prepare", env.get("MACOSX_DEPLOYMENT_TARGET")))
            return {"hit": False, "bypass": False, "rid": rid, "profile": profile, "key": "k", "input_digest": "d"}

        def fake_stage(root, run_id, prep, scratch, *, env, max_bytes):
            seen_envs.append(("stage", env.get("MACOSX_DEPLOYMENT_TARGET")))
            return None

        env_no_mdt = {k: v for k, v in self.env.items() if k != "MACOSX_DEPLOYMENT_TARGET"}
        out = self.root / "child_mdt.txt"
        with patch.object(cleanup.developer_cache, "prepare_engine", side_effect=fake_prepare), \
                patch.object(cleanup.developer_cache, "stage_engine", side_effect=fake_stage):
            code = cleanup.run(
                self.space,
                ["/bin/sh", "-c", f'printf "%s" "$MACOSX_DEPLOYMENT_TARGET" > {out}'],
                env=env_no_mdt,
                dev_cache_scope="engine",
            )
        self.assertEqual(0, code)
        self.assertEqual("13.0", out.read_text())
        self.assertEqual([("prepare", "13.0"), ("stage", "13.0")], seen_envs)

        # Explicit caller override is respected identically everywhere.
        seen_envs.clear()
        with patch.object(cleanup.developer_cache, "prepare_engine", side_effect=fake_prepare), \
                patch.object(cleanup.developer_cache, "stage_engine", side_effect=fake_stage):
            code = cleanup.run(
                self.space,
                ["/bin/sh", "-c", f'printf "%s" "$MACOSX_DEPLOYMENT_TARGET" > {out}'],
                env=dict(env_no_mdt, MACOSX_DEPLOYMENT_TARGET="14.5"),
                dev_cache_scope="engine",
            )
        self.assertEqual(0, code)
        self.assertEqual("14.5", out.read_text())
        self.assertEqual([("prepare", "14.5"), ("stage", "14.5")], seen_envs)

    def test_oserror_in_stage_and_publish_still_runs_finish_and_aborts_staging(self):
        import errno
        aborted = []

        def fake_prepare(root, run_id, scratch, *, rid, profile, env, max_bytes):
            return {"hit": False, "bypass": False, "rid": rid, "profile": profile, "key": "k1", "input_digest": "d1"}

        def fake_abort(root, run_id, staged):
            aborted.append(run_id)

        # 1. Plain OSError (ENOSPC) during stage_engine preserves passing exit code (L2), runs finish() (residual=0), and aborts staging.
        with patch.object(cleanup.developer_cache, "prepare_engine", side_effect=fake_prepare), \
                patch.object(cleanup.developer_cache, "stage_engine", side_effect=OSError(errno.ENOSPC, "No space left")), \
                patch.object(cleanup.developer_cache, "abort_staging", side_effect=fake_abort):
            code = cleanup.run(self.space, ["/bin/sh", "-c", BUILD], env=self.env, dev_cache_scope="engine")
        self.assertEqual(0, code)
        self.assertEqual([], list(self.scratch.iterdir()))
        self.assertEqual(self.space.kept / "native", (self.root / "native/target").resolve())
        rep_stage = self._report()
        self.assertEqual(0, rep_stage["residual_bytes"])
        self.assertEqual("aborted", rep_stage["dev_cache_status"])
        self.assertEqual(1, len(aborted))

        # 2. Plain OSError during commit_publish preserves exit code (L2), aborts staging, and emits report cleanly.
        aborted.clear()
        with patch.object(cleanup.developer_cache, "prepare_engine", side_effect=fake_prepare), \
                patch.object(cleanup.developer_cache, "stage_engine",
                             side_effect=lambda root, run_id, *a, **kw: {"run_id": run_id, "kind": "engine", "key": "k1"}), \
                patch.object(cleanup.developer_cache, "commit_publish", side_effect=OSError(errno.EIO, "I/O error")), \
                patch.object(cleanup.developer_cache, "abort_staging", side_effect=fake_abort):
            code = cleanup.run(self.space, ["/bin/sh", "-c", BUILD], env=self.env, dev_cache_scope="engine")
        self.assertEqual(0, code)
        self.assertEqual([], list(self.scratch.iterdir()))
        rep_pub = self._report()
        self.assertEqual(0, rep_pub["residual_bytes"])
        self.assertEqual("aborted", rep_pub["dev_cache_status"])
        self.assertEqual(1, len(aborted))

        # 3. UnsafeStoreError during stage_engine still fails hard (exit 1) AFTER finish() cleans scratch.
        aborted.clear()
        with patch.object(cleanup.developer_cache, "prepare_engine", side_effect=fake_prepare), \
                patch.object(cleanup.developer_cache, "stage_engine",
                             side_effect=cleanup.developer_cache.UnsafeStoreError("symlink escape")), \
                patch.object(cleanup.developer_cache, "abort_staging", side_effect=fake_abort):
            code = cleanup.run(self.space, ["/bin/sh", "-c", BUILD], env=self.env, dev_cache_scope="engine")
        self.assertEqual(1, code)
        self.assertEqual([], list(self.scratch.iterdir()))
        rep_unsafe = self._report()
        self.assertEqual(0, rep_unsafe["residual_bytes"])
        self.assertTrue(any("dev-cache stage" in p for p in rep_unsafe.get("problems", ())))

    def test_toml_decode_error_in_prepare_stage_and_publish_preserves_cleanup_and_exit_code(self):
        import tomllib
        toml_err = tomllib.TOMLDecodeError("invalid Cargo.toml", "bad =", 0)

        # Prepare TOMLDecodeError -> treated as miss, command runs & cleans cleanly.
        with patch.object(cleanup.developer_cache, "prepare_engine", side_effect=toml_err):
            self.assertEqual(0, cleanup.run(self.space, ["/bin/sh", "-c", BUILD], env=self.env, dev_cache_scope="engine"))
        self.assertEqual([], list(self.scratch.iterdir()))
        self.assertEqual(0, self._report()["residual_bytes"])

        # Stage TOMLDecodeError -> finish() still cleans scratch (residual=0), passing exit code preserved.
        fake_prep = lambda root, run_id, scratch, *, rid, profile, env, max_bytes: {
            "hit": False, "bypass": False, "rid": rid, "profile": profile, "key": "k1", "input_digest": "d1",
        }
        with patch.object(cleanup.developer_cache, "prepare_engine", side_effect=fake_prep), \
                patch.object(cleanup.developer_cache, "stage_engine", side_effect=toml_err):
            self.assertEqual(0, cleanup.run(self.space, ["/bin/sh", "-c", BUILD], env=self.env, dev_cache_scope="engine"))
        self.assertEqual([], list(self.scratch.iterdir()))
        self.assertEqual(self.space.kept / "native", (self.root / "native/target").resolve())
        rep_s = self._report()
        self.assertEqual(0, rep_s["residual_bytes"])
        self.assertEqual("aborted", rep_s["dev_cache_status"])

        # Publish TOMLDecodeError -> aborts staging, keeps exit 0, residual 0.
        with patch.object(cleanup.developer_cache, "prepare_engine", side_effect=fake_prep), \
                patch.object(cleanup.developer_cache, "stage_engine",
                             side_effect=lambda root, run_id, *a, **kw: {"run_id": run_id, "kind": "engine", "key": "k1"}), \
                patch.object(cleanup.developer_cache, "commit_publish", side_effect=toml_err):
            self.assertEqual(0, cleanup.run(self.space, ["/bin/sh", "-c", BUILD], env=self.env, dev_cache_scope="engine"))
        self.assertEqual([], list(self.scratch.iterdir()))
        self.assertEqual("aborted", self._report()["dev_cache_status"])

        # Schema incompatibility emits clear warning suggesting make clean-dev-cache (L4).
        notes = []
        with patch.object(cleanup, "say", side_effect=notes.append), \
                patch.object(cleanup.developer_cache, "prepare_engine", return_value={
                    "hit": False, "bypass": False, "schema_incompatible": True, "reason": "schema_version=99",
                    "rid": "osx-arm64", "profile": "debug",
                }):
            self.assertEqual(0, cleanup.run(self.space, ["true"], env=self.env, dev_cache_scope="engine"))
        self.assertTrue(any("make clean-dev-cache" in n for n in notes), notes)

    def test_n1_prepare_error_after_partial_restore_clears_scratch_before_command(self):
        def partial_prepare(root, run_id, scratch, **kw):
            (Path(scratch) / "debug").mkdir(parents=True, exist_ok=True)
            (Path(scratch) / "debug/partial.o").write_text("stale-partial")
            raise OSError("disk read error mid-restore")

        seen = self.root / "scratch_list.txt"
        with patch.object(cleanup.developer_cache, "prepare_crate", side_effect=partial_prepare):
            code = cleanup.run(
                self.space,
                ["/bin/sh", "-c", f"ls -A native/target > {seen}"],
                env=self.env,
                dev_cache_scope="crate",
                dev_cache_crate="ravia_three",
            )
        self.assertEqual(0, code)
        self.assertEqual("", seen.read_text().strip())
        self.assertEqual(0, self._report()["residual_bytes"])


if __name__ == "__main__":
    unittest.main()
