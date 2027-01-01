---
name: implement-review-fix
description: >-
  After implementing a Ravia UI plan, run ravia-code-review and spec-auditor,
  apply fixes with regression tests and report the checks required at this scope.
---

# Implement, review, fix (`RaviaUi`)

Apply the [repository evidence and gate rules](../../../AGENTS.md#reuse-measurements-and-review-evidence). Separate review, task validation and approved combined verification. Review existing results before requesting a new run.

## Modes

| Mode | When | Review scope |
|---|---|---|
| `full` | First close-out for a feature/plan | Entire `git diff HEAD` + untracked product files |
| `delta` | Follow-up edits after a previous review | Only the diff since the last clean review |

For a review by a different model after the work is on `main`, use [cross-model-review](../cross-model-review/SKILL.md). It does not replace this close-out.

## Checklist

```text
Review-fix:
- [ ] 1. Resolve mode, diff scope & file sizes (`git status --short`, `git diff HEAD --stat`, non-test files <= 1,000 lines)
- [ ] 2. Load the active plan’s decisions and existing evidence, including doc/build-improvement/performance.md for speed work
- [ ] 3. Run fresh-context `ravia-code-review` (defaulting to `gemini-4-neon-high` in Antigravity unless overridden; fix critical, high, medium + trivial in-hunk lows; max 2 quality rounds)
- [ ] 4. If implementing a written plan: run `spec-auditor` (defaulting to `gemini-4-neon-high` in Antigravity unless overridden) and close any blocking gaps
- [ ] 5. Check the task plan. Run affected validation for proven routes or the prescribed reduced lane checks for full escalation and runtime Option A. Check boundaries at lane completion and run make baseline-test for validation tooling. Record omissions and leave unresolved work explicitly open.
- [ ] 6. Only the coordinator runs the approved final wave checks on main after review and fixes. Apply the smaller-run, release and Keep passed results rules in AGENTS.md. Do not start a full run for a review or standalone task.
- [ ] 7. Report summary (findings fixed, verdicts, exact gate metrics, and any outstanding integration obligations)
```

## Fix rules

- **Must fix now:** All valid `critical`, `high`, and `medium` findings, plus trivial in-hunk `low` findings.
- **Max 1,000 lines per non-test file:** Never leave a non-test source file above **1,000 lines** (excluding test files/modules). Treat > 1,000-line production files as a design smell and split them into smaller, cohesive files (updating the active plan's File tree if applicable).
- **Regression tests:** Every valid bug fix gets a targeted unit or integration test proving the bug would fail before the fix (including a `0`-byte GC allocation assertion for any render/layout/input fix).
- **Keep docs & ABI parity in sync:** If public primitives, FFI structs, or milestone status change, keep C#↔Rust struct layout assertions and docs aligned.
- **Never commit automatically** unless the user explicitly asks to commit.
