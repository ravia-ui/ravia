"""Run one sample's smoke check. Repeat it once if it only missed a timing limit.

Timing depends on what else the machine is doing. Allocations, memory, idle frames, rendering errors
and crashes do not, so they always fail at once. Both attempts stay visible in the output and the notes.
"""

from pathlib import Path
import re
import subprocess
import sys
import time

NOTES = Path(__file__).resolve().parents[2] / "artifacts/aot-retries.txt"
PAUSE_SECONDS = 5
FAILURE = re.compile(r"\bFAIL: ")
TIMING = re.compile(r"FAIL: (GPU swapchain init|engine first frame|(Retina )?frame latency) ")


def attempt(command):
    """Returns the exit code and the failures the app reported, while showing its output."""
    failures = []
    with subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, errors="replace") as app:
        for line in app.stdout:
            print(line, end="", flush=True)
            if FAILURE.search(line):
                failures.append(line.strip())
    return app.returncode, failures


def only_timing(status, failures):
    # A negative status is a crash. No reported failure means that something else went wrong.
    return status > 0 and bool(failures) and all(TIMING.match(line) for line in failures)


def check(command, notes=NOTES, pause=PAUSE_SECONDS):
    status, failures = attempt(command)
    if not only_timing(status, failures):
        return status if status >= 0 else 128 - status
    print(f"Only timing limits were missed. Trying once more in {pause} s.", flush=True)
    time.sleep(pause)
    status, second = attempt(command)
    outcome = "passed on the second attempt" if status == 0 else "failed twice"
    text = f"{Path(command[0]).name} {outcome}. First attempt: {'; '.join(failures)}"
    if second:
        text += f". Second attempt: {'; '.join(second)}"
    notes.parent.mkdir(parents=True, exist_ok=True)
    with notes.open("a", encoding="utf-8") as file:
        file.write(text + "\n")
    print(f"RETRIED: {text}", flush=True)
    return status if status >= 0 else 128 - status


def parse_cli(argv):
    """Parse optional leading --notes and --pause flags before the app command.

    Default invocation (`smoke.py <app> [args...]`) stays 100% backward-compatible with Makefile.
    """
    notes = NOTES
    pause = PAUSE_SECONDS
    index = 0
    while index < len(argv):
        arg = argv[index]
        if arg == "--":
            index += 1
            break
        if arg == "--notes":
            if index + 1 >= len(argv):
                raise SystemExit("smoke.py: --notes requires a path")
            notes = Path(argv[index + 1])
            index += 2
        elif arg.startswith("--notes="):
            notes = Path(arg.split("=", 1)[1])
            index += 1
        elif arg == "--pause":
            if index + 1 >= len(argv):
                raise SystemExit("smoke.py: --pause requires a number of seconds")
            pause = float(argv[index + 1])
            index += 2
        elif arg.startswith("--pause="):
            pause = float(arg.split("=", 1)[1])
            index += 1
        else:
            break
    command = argv[index:]
    if not command:
        raise SystemExit("usage: smoke.py [--notes <path>] [--pause <sec>] [--] <app> [args...]")
    return command, notes, pause


if __name__ == "__main__":
    cmd, notes_path, pause_sec = parse_cli(sys.argv[1:])
    sys.exit(check(cmd, notes=notes_path, pause=pause_sec))
