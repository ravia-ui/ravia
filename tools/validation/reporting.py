"""Opt-in command timing for the existing Ravia Make recipes."""

import json
import os
from pathlib import Path
import subprocess
import sys
import time


def measure(label, command, trace):
    """Inherit output and preserve child failures, including signal exits."""
    start = time.monotonic_ns()
    status = 1
    try:
        try:
            status = subprocess.run(command).returncode
        except FileNotFoundError:
            status = 127
            print(f"{command[0]}: command not found", file=sys.stderr)
        except PermissionError:
            status = 126
            print(f"{command[0]}: permission denied", file=sys.stderr)
        except KeyboardInterrupt:
            status = 130
        if status < 0:
            status = 128 - status
        return status
    finally:
        record = {"stage": label, "seconds": (time.monotonic_ns() - start) / 1e9,
                  "exit": status}
        try:
            with Path(trace).open("a", encoding="utf-8") as stream:
                stream.write(json.dumps(record) + "\n")
        except OSError as exc:
            if not status:
                raise
            print(f"Could not record {label}: {exc}", file=sys.stderr)
        print(f"[DX1] {label} {record['seconds']:.2f}s exit={status}", file=sys.stderr)


if __name__ == "__main__":
    sys.exit(measure(sys.argv[1], sys.argv[2:], os.environ["RAVIA_TIMINGS"]))
