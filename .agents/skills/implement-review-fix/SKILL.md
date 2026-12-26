---
name: implement-review-fix
description: >-
  After implementing a Ravia UI plan, run ravia-code-review and spec-auditor,
  apply required fixes with regression tests, and pass make ci plus NativeAOT
  and zero-GC allocation gates.
---

# Implement, review, fix (`RaviaUi`)

Close the gap between "it compiles" and "the plan, zero-GC/NativeAOT invariants, and quality gates are met." **Do not report complete** until `ravia-code-review`, `spec-auditor` (when implementing a written plan), and `make ci` all pass.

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
- [ ] 2. Load active plan's Closed decisions (if a plan exists under `doc/plans/`)
- [ ] 3. Run fresh-context `ravia-code-review` (defaulting to `gemini-4-neon-high` in Antigravity unless overridden; fix critical, high, medium + trivial in-hunk lows; max 2 quality rounds)
- [ ] 4. If implementing a written plan: run `spec-auditor` (defaulting to `gemini-4-neon-high` in Antigravity unless overridden) and close any blocking gaps
- [ ] 5. Run `make ci` (`fmt-check`, `lint`, `coverage >= 90%`)
- [ ] 6. Run `make aot-check` (when touching AOT-sensitive runtime, compiler, host, or FFI paths)
- [ ] 7. Report summary (findings fixed, verdicts, exact gate metrics)
```

## Fix rules

- **Must fix now:** All valid `critical`, `high`, and `medium` findings, plus trivial in-hunk `low` findings.
- **Max 1,000 lines per non-test file:** Never leave a non-test source file above **1,000 lines** (excluding test files/modules). Treat > 1,000-line production files as a design smell and split them into smaller, cohesive files (updating the active plan's File tree if applicable).
- **Regression tests:** Every valid bug fix gets a targeted unit or integration test proving the bug would fail before the fix (including a `0`-byte GC allocation assertion for any render/layout/input fix).
- **Keep docs & ABI parity in sync:** If public primitives, FFI structs, or milestone status change, keep C#↔Rust struct layout assertions and docs aligned.
- **Never commit automatically** unless the user explicitly asks to commit.
