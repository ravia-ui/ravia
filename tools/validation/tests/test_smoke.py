"""Checks which smoke failures may be repeated. Uses shell scripts instead of samples."""

import contextlib
import io
from pathlib import Path
import re
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "tools/validation"))
import smoke

SLOW_START = "FAIL: GPU swapchain init 59.43 ms >= 50.00 ms"
SLOW_FRAMES = "FAIL: Retina frame latency mean=4.359 ms / p95=8.920 ms >= 8.33 ms"
ALLOCATION = "FAIL: GC heap allocated 24 bytes during warm frames"


class SmokeTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="ravia-smoke-")
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.notes = self.root / "out/notes.txt"

    def run_app(self, *attempts):
        """Each attempt is a pair of shell code and the number of runs stays in a file."""
        app = self.root / "Sample"
        cases = "\n".join(f"{n}) {code};;" for n, code in enumerate(attempts, 1))
        app.write_text(f'#!/bin/sh\ncd "{self.root}"; echo x >> runs\ncase $(wc -l < runs | tr -d " ") in\n{cases}\n*) exit 99;; esac\n')
        app.chmod(0o755)
        self.output = io.StringIO()
        with contextlib.redirect_stdout(self.output):
            status = smoke.check([str(app)], self.notes, pause=0)
        return status, len((self.root / "runs").read_text().split())

    @staticmethod
    def fails(*lines, status=1):
        return "".join(f"echo '{line}' >&2; " for line in lines) + f"exit {status}"

    def test_a_pass_runs_once_and_leaves_no_note(self):
        self.assertEqual((0, 1), self.run_app("exit 0"))
        self.assertFalse(self.notes.exists())

    def test_missed_timing_passes_if_the_second_attempt_does_and_is_reported(self):
        self.assertEqual((0, 2), self.run_app(self.fails(SLOW_START, SLOW_FRAMES), "exit 0"))
        for text in (self.notes.read_text(), self.output.getvalue()):
            self.assertIn("Sample passed on the second attempt", text)
            self.assertIn(SLOW_START, text)
            self.assertIn(SLOW_FRAMES, text)

    def test_missed_timing_twice_fails_and_shows_both(self):
        self.assertEqual((1, 2), self.run_app(self.fails(SLOW_START), self.fails(SLOW_FRAMES)))
        self.assertIn("failed twice", self.notes.read_text())
        self.assertIn(f"Second attempt: {SLOW_FRAMES}", self.notes.read_text())

    def test_anything_else_fails_at_once_even_beside_timing(self):
        for lines in ((ALLOCATION,), (SLOW_START, ALLOCATION), ("[M5c.2 smoke-check] FAIL: idle frames demanded = 1 (expected 0).",), ()):
            with self.subTest(lines=lines):
                (self.root / "runs").unlink(missing_ok=True)
                self.assertEqual((3, 1), self.run_app(self.fails(*lines, status=3), "exit 0"))
        self.assertFalse(self.notes.exists())

    def test_a_crash_is_never_repeated(self):
        self.assertEqual((139, 1), self.run_app(f"echo '{SLOW_START}'; kill -SEGV $$", "exit 0"))

    def test_an_allocation_on_the_second_attempt_fails(self):
        self.assertEqual((1, 2), self.run_app(self.fails(SLOW_START), self.fails(ALLOCATION)))

    def test_the_host_reports_exactly_three_kinds_of_missed_timing(self):
        source = "".join(p.read_text() for p in (ROOT / "src/Ravia.Host").glob("RaviaApp.SmokeCheck*.cs"))
        messages = re.findall(r'\$?"(FAIL: [^"]*)', source)
        timing = {m[1] for m in map(smoke.TIMING.match, messages) if m}
        self.assertEqual({"GPU swapchain init", "engine first frame", "Retina frame latency", "frame latency"}, timing)
        self.assertEqual(len([m for m in messages if " ms >= " in m]), len([m for m in messages if smoke.TIMING.match(m)]))


if __name__ == "__main__":
    unittest.main()
