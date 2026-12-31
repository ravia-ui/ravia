---
name: fresh-context-review
description: >-
  Run an independent, read-only code review with a fresh reviewer in Codex or
  Antigravity. Validate findings, apply fixes with regression tests, verify the
  changes with the same reviewer, and run the Ravia quality gates.
---

# Fresh-context code review (`RaviaUi`)

Use this skill to review a Ravia diff with an independent reviewer who starts without the parent conversation, then fix verified findings and run the quality gates.

Read [Review runners](references/review-runners.md) to select the runner and model for this session. Use the runner for setup, starting a reviewer, collecting reports, requesting follow-ups, and releasing the reviewer.

## Rules

- **Strictly fresh context:** Start the reviewer with the runner's fresh context option. Give it only the repository, grounding references, and review scope.
- **Strictly read-only reviewer:** The reviewer must never edit files, run formatters, or mutate git state. All fixes, tests, and gates are owned by the parent/coordinator.
- **Verify before fixing:** Validate every reported finding directly against source files, `AGENTS.md`, and active plan **Closed decisions** (if any). Fix all valid `critical`, `high`, and `medium` findings (plus trivial in-hunk `low` findings); reject invalid findings explicitly with `path:line` evidence.
- **Reuse the reviewer for delta checks:** Keep the reviewer available while applying fixes and request follow-up on the same agent. Release it when the review clears, the round limit is reached, or the user stops the review.
- **Enforce ≤ 1,000-line non-test file modularity:** Non-test source files exceeding **1,000 lines** (excluding test files/modules) indicate monolithic design and must be flagged at `medium`+ severity and split into smaller cohesive files.
- **One build/test process at a time:** Never run overlapping `dotnet`, `cargo`, or `make` invocations on one checkout.

## Checklist

```text
Fresh-context review:
- [ ] 1. Select the runner and resolve the reviewer model
- [ ] 2. Start a fresh read-only reviewer
- [ ] 3. Read full report, validate every finding against source & docs
- [ ] 4. Fix valid findings + regression tests
- [ ] 5. Delta re-verify on the same worker until `verdict: clear` (max 2 rounds), then release the reviewer
- [ ] 6. Run required gates per `AGENTS.md`: full `make ci` + applicable extras (`make aot-check`, etc.) before W7 V3 activation and for all `main` integrations (once W7 V3 seeds `refs/ravia/verified-integration`, task work on proven routes may use `make affected BASE=<task-base>` while recording outstanding integration obligations. Where the plan is full or Option A applies, the reduced lane checks from `AGENTS.md` apply, and the full gates run once on `main`, before the commit). On `main`, stop after the review and the reduced checks, and ask for the user's approval. For the combined work of a wave, the full run follows as the last step before the commit. A change outside a wave needs no full run (`AGENTS.md`).
- [ ] 7. Report findings table, verdicts, and gate results to the user
```

## Procedure

### Step 1 — Resolve the runner and model

Use the single review defaults in [Review runners](references/review-runners.md) and apply any user override for the selected runner.

### Step 2 — Start the fresh reviewer

Start one reviewer with a self-contained brief. Include the absolute checkout path and these instructions:

1. **Role & constraint:** Strictly read-only `ravia-code-review` auditor; do not edit files, run formatters, or mutate git state.
2. **Grounding (read first):** `AGENTS.md`, `.agents/roles/ravia-code-review.md`, `.agents/skills/ravia-csharp/SKILL.md`, `.agents/skills/ravia-rust/SKILL.md` (when `native/` Rust code is touched), relevant design docs in `doc/01..05`, and active `doc/plans/<name>.plan.md` (if any).
3. **Scope:** Exact diff or target surface (e.g. uncommitted working tree via `git status --short` and `git diff HEAD`, or specific projects/crates under `src/`, `native/`, `tests/`, `samples/`).
4. **What to hunt for:** Per-frame GC heap allocations, value-type boxing / C# 15 shorthand `union` misuse on hot paths, runtime reflection / `IL2026`/`IL3050` trim issues, Hot Reload traps (`static readonly` style fields, anonymous closures), idle CPU spinning, `Maui.Controls`/WinUI 3/raw HTML leakage, HiDPI edge-snapping seams, unbounded texture caches, C#↔Rust FFI `#[repr(C)]` mismatches or panics across `extern "C"`, **non-test source files exceeding 1,000 lines** (excluding test files/modules — flag as at least `medium` design smell requiring decomposition into smaller cohesive files), zero `#[allow(dead_code)]`, `///` docs, and test/allocation-gate quality.
5. **Done condition:** Return the complete `# ravia-code-review` report using the runner's reporting channel ordered highest severity first (`critical | high | medium | low`) with exact `path:line`, concrete failure scenario, and fix suggestion (or `verdict: clear`).

### Step 3 — Read & validate the report

1. Collect the full report using the selected runner.
2. Inspect each finding directly in the referenced files:
   - Confirm whether the failure scenario is real and does not contradict an `Accepted` decision or `doc/01..05` invariant.
   - Classify each finding as **valid** (must fix if `critical`/`high`/`medium`, or trivial in-hunk `low`) or **invalid / deferred** (record concrete `path:line` reason).
3. If the reviewer reports `verdict: clear` with zero valid findings, release it and present the report directly.

### Step 4 — Apply valid fixes & regression tests

1. Apply all valid fixes cleanly in minimal diffs:
   - Add targeted unit/integration regression tests proving each fix (including `0`-byte GC allocation assertions for hot-path fixes).
2. Run fast local verification before re-review:
   - Focused feedback: `make quick BASE=<task-base>`, `make test-lane PROJECT=... FILTER=...`, or `make test-native-layer CRATE=... [FILTER=...]` (or `make fmt && make lint` as needed).

### Step 5 — Delta re-verification on the same worker (max 2 rounds)

1. Send the same reviewer a concise summary of the fixes with file paths and regression tests, then collect its delta report.
2. If the reviewer catches a remaining issue or regression in the fix, fix it, re-run fast tests, and re-verify (max 2 delta rounds).
3. Release the reviewer after `verdict: clear` or at the round limit. Report any remaining findings or fixes without a subsequent review as such.

### Step 6 — Final quality gates

**Delayed activation policy (`AGENTS.md`):** Current mandatory full gates (`make ci` + applicable extras) remain active until DX2 W7 V3 confirms activation and seeds `refs/ravia/verified-integration`. Run from the repository root:
1. For integration on `main` (and all close-outs prior to W7 V3 activation): `make ci` (`check-boundaries`, `fmt-check`, `lint` zero warnings, `model-tool-test`, `coverage >= 90%`) plus `make baseline-test` if `tools/validation/` changed, and applicable `make aot-check` / `make aot-check-mobile` / `make docs`.
2. After W7 V3 activation on a task branch with a proven reduced route: `make affected BASE=<task-base>` (explicitly recording all outstanding integration obligations; never substituting for serial Coordinator integration on `main`, and private `src/Ravia/**` edits remain non-replacing under Condition 2 Option A).
3. Where the plan is full or Option A applies: the reduced lane checks under "One full run per integrated result" in `AGENTS.md`. The full gates run once, on the combined files on `main`, before the commit. On `main`, stop after the review and the reduced checks, and ask for the user's approval. For the combined work of a wave, the full run follows as the last step before the commit. A change outside a wave needs no full run (`AGENTS.md`).

### Step 7 — Final report to the user

Present:
- A concise table of the reviewer's findings (severity, issue, fix applied or rejection rationale) with clickable file links.
- Final verdict (`ravia-code-review` with model name).
- Exact gate numbers (`make ci` test count, line coverage %, zero warnings, and AOT/allocation gate results).
