---
name: apply-code-review
description: >-
  Use when the user provides external, PR, or automated code review findings to
  validate against the codebase, selectively apply valid fixes (or tighten
  contracts/simplify rather than over-engineering) with regression tests and
  make ci, and conclude with a candid assessment of whether the review was
  valuable or entering diminishing returns territory and why.
---

# Apply Code Review (`RaviaUi`)

Use this skill whenever the user pastes or references code review feedback (bot reviews, PR comments, external audits, or follow-up review rounds) and wants the agent to **critically validate** each item, apply only justified fixes cleanly, pass quality gates, and give an **honest signal-vs-noise verdict** on whether to keep iterating or stop.

## Core Rules

1. **Validate first — never apply findings blindly:** Read every cited `path:line` and surrounding code, `AGENTS.md`, relevant `doc/01..05` invariants, and any active plan's **Closed decisions** before editing anything.
2. **Prefer simplification over over-engineering:** When a finding exposes an over-broad public API, unsupported multi-owner sharing, or fallout from an earlier review round, prefer **tightening ownership contracts or removing unnecessary surface area** over adding complex new machinery.
3. **Never violate core Ravia invariants to satisfy a nitpick:** Reject or redesign any suggested fix that would introduce per-frame GC allocations, blocking I/O or decoding on the render thread, unbounded RAM/VRAM growth, reflection/AOT warnings, monolithic non-test files (`> 1,000` lines), or coverage erosion below `90%`.
4. **Every applied bug fix gets a regression test:** Prove the bug fails before the fix (including `0`-byte GC assertions for render/layout/input paths).
5. **One build/test process at a time:** Never run overlapping `dotnet`, `cargo`, or `make` invocations on one checkout.
6. **Always close with a candid Review Value Assessment:** Never finish with only a list of edits — explicitly tell the user whether the review round delivered real engineering value or crossed into diminishing returns, and why.

## Checklist

```text
Apply code review:
- [ ] 1. Inspect every finding directly at `path:line` and check architectural invariants
- [ ] 2. Classify each finding: Valid (Fix) | Valid (Simplify/Tighten) | Reject/Defer
- [ ] 3. Apply minimal, cohesive fixes + targeted regression tests (skip if none valid)
- [ ] 4. Verify non-test modified files remain <= 1,000 lines
- [ ] 5. Run `make ci` (and `make aot-check` if AOT/FFI/host paths changed)
- [ ] 6. Present findings disposition table, gate results, and Review Value Assessment
```

## Procedure

### Step 1 — Ground & Validate Every Finding

For each item in the review:
1. Open the exact file and line range cited (plus callers/callees and native/managed counterparts).
2. Verify whether the failure scenario is **actually reachable** in real code or tests.
3. Check for contradictions with:
   - `AGENTS.md` invariants (zero-GC hot path, NativeAOT, 0% idle CPU, thin hosts, `<= 1,000`-line non-test files, `>= 90%` line coverage),
   - `doc/01..05` architecture (e.g., ~35–45 MB memory budget, off-render-thread I/O/decoding, bounded caches),
   - active `doc/plans/*.plan.md` **Closed decisions**.

### Step 2 — Classify Each Finding

Assign one disposition per finding before writing code:

| Disposition | Criteria | Action |
|---|---|---|
| **Valid — Fix** | Real UB/data race, crash/NRE, memory/resource leak, broken invariant, user-facing correctness defect, or a regression introduced by an earlier fix | Implement minimal fix + regression test |
| **Valid — Simplify / Tighten** | Real gap caused by over-broad public API or unsupported multi-owner sharing (e.g., multiple managers/hosts fighting over a 1:1 context) | Tighten/enforce the ownership contract or make the API internal/terminal instead of adding complex routing |
| **Reject / Defer** | False positive; conflicts with Ravia invariants (RAM budget, zero-GC, off-thread I/O); moving-goalpost `N+1` cap escalation against a bounded cache; or exotic setup outside realistic usage | Do not change code; document concrete `path:line` and architectural rationale |

> **Important:** If a reviewer's *problem statement* is valid (e.g., "a live detach leaves dead handles") but their *suggested fix* introduces worse problems (e.g., synchronous disk I/O on the render thread or retaining remote HTTP payloads in RAM), classify it as **Valid — Simplify / Tighten** and fix the root cause cleanly.

If **zero** findings are valid, skip Steps 3–4, do not mutate files, and proceed straight to Step 5 with concrete `path:line` evidence for each rejection plus the Review Value Assessment.

### Step 3 — Apply Valid Fixes & Regression Tests

1. Make minimal, cohesive edits following `ravia-csharp` / `ravia-rust` conventions.
2. Add or update targeted regression tests proving each fixed bug or tightened contract.
3. Check `wc -l` on all modified non-test source files to ensure none exceed **1,000 lines**.

### Step 4 — Verify Quality Gates

Run from the repository root:
1. Targeted `cargo test` / `dotnet test` (including `ZeroGcAllocationGateTests` for any hot-path edit).
2. Full `make ci` (`make fmt-check`, `make lint`, `make coverage >= 90%`).
3. `make aot-check` when touching AOT-sensitive runtime, compiler, host, or FFI paths.
4. Shut down idle MSBuild/Roslyn servers (`dotnet build-server shutdown`) if applicable.

### Step 5 — Final Report & Review Value Assessment

Present three concise sections:

1. **Findings Disposition Table:** Finding, severity, disposition (`Fixed`, `Simplified`, or `Rejected/Deferred`), and clickable `[basename](file:///...)` links with brief rationale.
2. **Verification Summary:** Exact `make ci` results (test counts, Rust & C# line coverage %, zero warnings, AOT/zero-GC status).
3. **Review Value Assessment (Required):** Give a direct, honest verdict using one of:
   - **`High Value — Worth Iterating`:** Caught genuine safety, UB, crash, leak, or realistic correctness defects.
   - **`Mixed — Cleanup Only`:** Caught real regressions from a prior fix or minor contract gaps, mixed with low-value nitpicks or scope creep.
   - **`Diminishing Returns — Recommend Stopping`:** Dominated by hypothetical edge cases, moving-goalpost escalations, or suggestions that trade real invariants for theoretical purity.

   Support the verdict by explicitly checking these **diminishing-returns indicators**:
   - **`N+1` / Moving-goalpost staircase:** Reviewer keeps picking `N = cap + 1` against any finite bounded cache/pool.
   - **Self-inflicted churn:** Findings are mostly fallout from adding non-essential surface area to appease an earlier review round.
   - **Invariant & maintenance pressure:** Fixes are pushing files toward the `1,000`-line cap, adding untested defensive branches that erode `90%` coverage headroom, or fighting RAM/latency/zero-GC goals.
   - **Realistic-usage gap:** Failure scenarios require exotic multi-owner wiring that real hosts do not use.
   - **Clear next-step recommendation:** Explicitly state whether to **stop the review loop and move on** or **continue**, and what severity bar to apply if the user runs another pass.
