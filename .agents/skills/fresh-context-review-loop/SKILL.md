---
name: fresh-context-review-loop
description: >-
  Review a Ravia milestone slice or large diff with two independent reviewers
  in Codex or Antigravity. Start with a parallel full diff review, narrow later
  rounds to the files changed by fixes, and run the quality gates once at the end.
---

# Fresh-context review convergence loop (`RaviaUi`)

Use this skill when a large diff needs two complementary reviews and a bounded round of fixes. Use the grounding, read-only brief, and finding format from [fresh-context-review](../fresh-context-review/SKILL.md). Use [Review runners](../fresh-context-review/references/review-runners.md) to choose models and manage reviewers. The loop below defines when to start a fresh reviewer and when to follow up with the same reviewer.

## Rules

- **Two fresh reviewers every round:** Start Reviewer A and Reviewer B concurrently on the same baseline. Use a different agent for each reviewer and each round.
- **Round limit:** Default to two rounds. Honor a user override up to five rounds.
- **Severity scope:** Fix all valid `critical`, `high`, `medium`, and trivial in-hunk `low` findings each pass. Reject invalid findings with `path:line` evidence.
- **Strictly read-only reviewers:** Reviewers never edit files, format code, run `dotnet`/`cargo`/`make`, or mutate git state. The coordinator owns all fixes, tests, and gates.
- **Hot-file scoping on Round 2+:** Track `hot_files` (the `src/` and `native/` files touched by fixes in round `r`). Round `r + 1` briefs must explicitly restrict reviewers to `hot_files` + their direct callers/callees and instruct them **not** to re-read untouched clean modules or large `tests/` files.
- **Max 1,000 non-test lines per file:** Non-test source files must stay at **≤ 1,000 lines** (excluding test projects/files and inline `#[cfg(test)]` modules). Reviewers must flag any new or touched non-test file over 1,000 lines as at least a `medium` design/modularity finding, and the coordinator must split oversized touched files into cohesive files/submodules rather than piling more patches onto a monolith.
- **One build/test process at a time:** Never run overlapping `dotnet`, `cargo`, or `make` processes on one working tree.
- **Zero-edit shortcut:** If Round 1 produces 0 valid findings from both Reviewer A and Reviewer B (zero files modified), skip re-running `make ci` if an earlier result meets the reuse conditions in `AGENTS.md`, and report directly.

## Procedure

### Step 0 — Pre-review invariant matrix self-audit

If the diff implements or modifies a **cross-cutting invariant** (such as zero-GC render/layout/input paths, ping-pong `FrameArena` memoization/rebasing, Hot Reload / EnC safety, C#↔Rust FFI `#[repr(C)]` ABI, or compiler parsing/emission across multiple constructs), spend **one quick coordinator turn** before spawning reviewers checking the 2D `mode × surface` matrix against `src/` (and `native/` if touched) and adding any obviously missing matrix assertions. This catches multi-cell gaps cheaply before paying fresh-context reviewers to discover them piecemeal.

### Step 1 — Resolve models and prepare the runner

Use the loop defaults in [Review runners](../fresh-context-review/references/review-runners.md). Apply any user overrides and initialize the selected runner before starting either reviewer.

### Step 2 — Start the two reviewers for this round

Use distinct round names such as `review_a_r1` and `review_b_r1` in Codex or `neon-a-r1` and `neon-b-r1` in Antigravity (both defaulting to `gemini-4-neon-high` unless overridden). Give each reviewer the absolute checkout path, the target scope, the shared brief, and its lens:

- **Lens A brief:** Primary focus on runtime/engine soundness — 0 B GC hot paths (no boxing, no C# 15 shorthand `union` boxing, no per-frame closures/strings), `FrameArena` / `FrameBuilder` / subtree memoization & rebasing, 0% idle CPU wakeup/sleep semantics, hit-testing/focus/springs correctness, C#↔Rust FFI `#[repr(C)]` & panic safety (`native/ravia_native` when touched), HiDPI edge snapping, and active plan **Closed-decision** conformance (still report any obvious critical/high bug seen elsewhere).
- **Lens B brief:** Primary focus on `Ravia.Compiler` incremental generator caching & emission (`.razor`, `.razor.cs`, `@code`, Tailwind tokens, bare text, `<Br />`), Hot Reload & EnC safety (`[MetadataUpdateHandler]`, no `static readonly` style fields or anonymous closures, `.ravia.g.cs` hint suffix), NativeAOT / zero runtime reflection / zero `IL2026`/`IL3050` warnings, thin host boundaries (zero `Maui.Controls`, WinUI 3, or raw HTML/JS interop leakage), and `<= 1,000` non-test LOC modularity (still report any obvious critical/high bug seen elsewhere).

- **Round 1:** Both reviewers inspect the full target diff. Include any untracked files in scope.
- **Later rounds:** Both reviewers inspect only the `src/` and `native/` files changed by fixes in the previous round and their direct callers and callees. Include the exact file list and a summary of the fixes. Skip untouched clean files and large test files unless checking a test finding.

### Step 3 — Validate, fix, and decide whether to continue

1. Collect both complete reports before editing. Deduplicate findings and validate each against the source, `AGENTS.md`, and any active plan's Closed decisions. Record valid critical and high findings per reviewer, even when both reviewers reported the same issue. Record the valid medium and low counts as well.
2. On rounds before the configured limit, release both reviewers once their reports are collected. On the final allowed round, keep only the reviewers with a valid critical or high finding available for a follow-up.
3. Apply the valid fixes in one batch, add targeted regression tests, and record the `src/` and `native/` files changed by fixes. Run fast local verification (`make quick BASE=<task-base>`, `make test-lane`, or `make test-native-layer`, plus `make fmt && make lint` as needed). Save full coverage and AOT checks for close-out.
4. On the final allowed round, request one targeted delta check from each retained reviewer after the fixes. Give each reviewer the modified paths and regression tests, collect its verdict, and release it. If the check reports a regression, validate and fix it. Report any remaining issues or later fixes that did not receive another review.
5. Stop after fixing the round's findings if neither reviewer had a valid critical or high finding, the round limit is reached, or no `src/` or `native/` files changed for a later round to inspect. Otherwise repeat Steps 2 and 3 with a fresh pair. Between rounds, the next pair reviews the fixes in place of a follow-up with the previous pair.

### Step 4 — Final close-out gates (once, if the review changed files)

**Delayed activation policy (`AGENTS.md`):** Current mandatory full gates (`make ci` + applicable extras) remain active until DX2 W7 V3 confirms activation and seeds `refs/ravia/verified-integration`.
1. For integration on `main` (and all close-outs prior to W7 V3 activation): run `make ci` (`check-boundaries`, `fmt-check`, `lint` zero warnings, `model-tool-test`, `coverage >= 90%`), plus `make baseline-test` if `tools/validation/` changed, and `make aot-check` / applicable extras when AOT-sensitive runtime, compiler, host, or FFI files changed.
2. After W7 V3 activation on a task branch with a proven reduced route: `make affected BASE=<task-base>` is permitted for task close-out only when all outstanding integration obligations are explicitly recorded (never replacing Coordinator serial integration on `main`; private `src/Ravia/**` edits remain non-replacing under Condition 2 Option A).
3. Where the plan is full or Option A applies: the reduced lane checks under "One full run per integrated result" in `AGENTS.md`. The full gates run once, on the combined files on `main`, before the commit. On `main`, stop after the review and the reduced checks, and ask for the user's approval. For the combined work of a wave, the full run follows as the last step before the commit. A change outside a wave needs no full run (`AGENTS.md`).
4. Confirm every touched non-test source file under `src/` and `native/` is `<= 1,000` lines.
5. Run `dotnet build-server shutdown` to leave no idle MSBuild/Roslyn worker processes running.

### Step 5 — Final report to the user

Present:
- Round-by-round convergence table (round, scope `full` vs `hot-files`, reviewer + model, initial `C/H/M/L` counts, valid `C/H` and `M`, outcome).
- Consolidated table of all applied fixes (round/severity, issue, fix & regression test with clickable file links) and any rejected findings with `path:line` rationale.
- Final `make ci` gate numbers (tests passed, line coverage %, zero warnings) and NativeAOT / allocation check results.
