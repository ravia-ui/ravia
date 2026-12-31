---
name: fresh-context-review
description: >-
  Run an independent, fresh-context, read-only code review using an isolated
  swarm worker (defaulting to gemini-4-neon-high unless overridden),
  validate each finding against the codebase, apply valid fixes with regression
  tests, delta re-verify with the same reviewer until clear, and run make ci.
---

# Fresh-context code review (`RaviaUi`)

> **Historical backup notice:** [`SKILL.md`](./SKILL.md) and [`AGENTS.md`](../../../AGENTS.md) are authoritative for current gate and delayed-activation policy (mandatory full gates remain active until DX2 W7 V3 confirms activation and seeds `refs/ravia/verified-integration`).

Use this skill when you want a **zero-bias, fresh-eyes review** from an agent that has seen none of the current conversation's reasoning or assumptions — defaulting to `gemini-4-neon-high` (or another requested model such as `gemini-4-argon-high` or `gemini-4-hydrogen-high`) — and then fix every valid finding cleanly through `make ci`.

## Rules

- **Strictly fresh context:** Spawn the reviewer without `fork` so it reads only the repository, docs, skills, and current diff — never the parent conversation.
- **Strictly read-only reviewer:** The reviewer must never edit files, run formatters, or mutate git state. All fixes, tests, and gates are owned by the parent/coordinator.
- **Verify before fixing:** Validate every reported finding directly against source files, `AGENTS.md`, and active plan **Closed decisions** (if any). Fix all valid `critical`, `high`, and `medium` findings (plus trivial in-hunk `low` findings); reject invalid findings explicitly with `path:line` evidence.
- **Reuse the sleeping reviewer for delta checks:** Keep the worker in `waiting` state (zero token cost) while applying fixes, then ping it for delta re-verification instead of killing and respawning it. Kill it only after `verdict: clear` (or user stop).
- **Enforce ≤ 1,000-line non-test file modularity:** Non-test source files exceeding **1,000 lines** (excluding test files/modules) indicate monolithic design and must be flagged at `medium`+ severity and split into smaller cohesive files.
- **One build/test process at a time:** Never run overlapping `dotnet`, `cargo`, or `make` invocations on one checkout.

## Checklist

```text
Fresh-context review:
- [ ] 1. Resolve model & set up Swarm UI (title + plan.json)
- [ ] 2. Spawn fresh, read-only `code-reviewer` worker (no `fork`, `workspace: "inherit"`)
- [ ] 3. Read full report, validate every finding against source & docs
- [ ] 4. Fix valid findings + regression tests
- [ ] 5. Delta re-verify on the same worker until `verdict: clear` (max 2 rounds), then kill worker
- [ ] 6. Run `make ci` (and `make aot-check` if AOT/FFI/host paths changed)
- [ ] 7. Report findings table, verdicts, and gate results to the user
```

## Procedure

### Step 1 — Resolve model & prepare Swarm UI (Antigravity)

1. Call `swarm(action: "models", all: true)` and pick `gemini-4-neon-high` by default (or the matching `-high` model ID when the user requests another model such as `"neon"`, `"argon"`, or `"hydrogen"`).
2. Load the `swarm_pane` skill rules:
   - Call `swarm(action: "title", title: "<Short review title>")`.
   - Write `<appDataDir>/brain/<conversation-id>/.system_generated/swarm/plan.json` with `goal`, `tasks`, and `threads` after spawning the worker.

### Step 2 — Spawn the fresh, read-only reviewer

Call `swarm(action: "add", ...)` with:
- `name`: `"code-reviewer"`
- `model`: resolved model ID (if specified)
- `workspace`: `"inherit"` (read-only audit; no share/branch needed)
- `fork`: **omit** (fresh context!)
- `brief`: self-contained instructions covering:
  1. **Role & constraint:** Strictly read-only `ravia-code-review` auditor; do not edit files, run formatters, or mutate git state.
  2. **Grounding (read first):** `AGENTS.md`, `.agents/roles/ravia-code-review.md`, `.agents/skills/ravia-csharp/SKILL.md`, `.agents/skills/ravia-rust/SKILL.md` (when `native/` Rust code is touched), relevant design docs in `doc/01..05`, and active `doc/plans/<name>.plan.md` (if any).
  3. **Scope:** Exact diff or target surface (e.g. uncommitted working tree via `git status --short` and `git diff HEAD`, or specific projects/crates under `src/`, `native/`, `tests/`, `samples/`).
  4. **What to hunt for:** Per-frame GC heap allocations, value-type boxing / C# 15 shorthand `union` misuse on hot paths, runtime reflection / `IL2026`/`IL3050` trim issues, Hot Reload traps (`static readonly` style fields, anonymous closures), idle CPU spinning, `Maui.Controls`/WinUI 3/raw HTML leakage, HiDPI edge-snapping seams, unbounded texture caches, C#↔Rust FFI `#[repr(C)]` mismatches or panics across `extern "C"`, **non-test source files exceeding 1,000 lines** (excluding test files/modules — flag as at least `medium` design smell requiring decomposition into smaller cohesive files), zero `#[allow(dead_code)]`, `///` docs, and test/allocation-gate quality.
  5. **Done condition:** Post the complete `# ravia-code-review` report to `@coordinator` ordered highest severity first (`critical | high | medium | low`) with exact `path:line`, concrete failure scenario, and fix suggestion (or `verdict: clear`).

End your turn (including the `open_board` link returned by `swarm`) so you wake reactively when `code-reviewer` posts its report.

### Step 3 — Read & validate the report

1. Call `read_board(since: <last_seq>)`. If the output is truncated, read the full saved output file so no finding is missed.
2. Inspect each finding directly in the referenced files:
   - Confirm whether the failure scenario is real and does not contradict an `Accepted` decision or `doc/01..05` invariant.
   - Classify each finding as **valid** (must fix if `critical`/`high`/`medium`, or trivial in-hunk `low`) or **invalid / deferred** (record concrete `path:line` reason).
3. If `code-reviewer` reported `verdict: clear` with zero valid findings, kill the worker (`swarm(action: "kill", name: "code-reviewer")`) and present the report directly to the user — no edits or re-run needed.

### Step 4 — Apply valid fixes & regression tests

1. Apply all valid fixes cleanly in minimal diffs:
   - Add targeted unit/integration regression tests proving each fix (including `0`-byte GC allocation assertions for hot-path fixes).
2. Run fast local verification before re-review:
   - `make fmt && make lint`
   - Targeted `dotnet test` / `cargo test` for touched projects/crates.

### Step 5 — Delta re-verification on the same worker (max 2 rounds)

1. Post a concise bulleted list of the applied fixes (file paths + regression tests) to `@code-reviewer` via `post_message`, then call `swarm_wait(since: <last_seq>)`.
2. If the reviewer catches a remaining issue or regression in the fix, fix it, re-run fast tests, and re-verify (max 2 delta rounds).
3. Once `code-reviewer` posts **`verdict: clear`**, terminate it with `swarm(action: "kill", name: "code-reviewer")`.

### Step 6 — Final quality gates

Run from the repository root:
1. `make ci` (`make fmt-check`, `make lint` with zero warnings, and `make coverage` `>= 90%` line coverage).
2. `make aot-check` (when touching AOT-sensitive runtime, compiler, host, or FFI paths).

### Step 7 — Final report to the user

Present:
- A concise table of the reviewer's findings (severity, issue, fix applied or rejection rationale) with clickable `file://` links.
- Final verdict (`ravia-code-review` with model name).
- Exact gate numbers (`make ci` test count, line coverage %, zero warnings, and AOT/allocation gate results).
