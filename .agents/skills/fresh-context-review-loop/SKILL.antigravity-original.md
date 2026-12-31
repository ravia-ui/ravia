---
name: fresh-context-review-loop
description: >-
  Run a token-disciplined multi-round fresh-context read-only code review loop
  (default: parallel dual-lens gemini-4-neon-high Lens A + gemini-4-neon-high Lens B in
  Round 1, hot-file/delta-scoped in Round 2, max 2 rounds), stopping when both
  reviewers find zero critical/high bugs, then running one final make ci and
  NativeAOT check.
---

# Fresh-context review convergence loop (`RaviaUi`)

> **Historical backup notice:** [`SKILL.md`](./SKILL.md) and [`AGENTS.md`](../../../AGENTS.md) are authoritative for current gate and delayed-activation policy (mandatory full gates remain active until DX2 W7 V3 confirms activation and seeds `refs/ravia/verified-integration`).

Use this skill to harden a milestone slice or large diff with two independent, zero-bias fresh-context reviewers while keeping token spend tight — avoiding repeated cold reads of clean files, redundant intermediate delta wake-ups, and repeated coverage/AOT-publish runs.

Builds on [fresh-context-review](../fresh-context-review/SKILL.md) (same grounding, read-only rules, validation discipline, and brief contract).

## Defaults (overridable by the user prompt)

| Parameter | Default |
|---|---|
| **Reviewer A** | `gemini-4-neon-high` (Lens A: runtime/engine soundness, 0 B GC hot paths, memoization/rebasing, 0% idle CPU wakeups, hit-testing/focus/springs, C#↔Rust FFI ABI & GPU determinism, plan Closed decisions) |
| **Reviewer B** | `gemini-4-neon-high` (Lens B: `Ravia.Compiler` incremental caching/emission, Hot Reload & EnC safety, NativeAOT/trim/zero-reflection hygiene, thin host boundaries, `<= 1,000` non-test LOC modularity) |
| **Max rounds** | `2` (override up to `3`–`5` when the user asks for extra hardening) |
| **Round 1 scope** | Full diff — both reviewers run **in parallel** on the same baseline tree with complementary lenses, fixing the deduplicated union once |
| **Round 2+ scope** | **Hot-file / delta-scoped only** — only `src/` and `native/` files modified in the previous round + direct callers/callees; skip untouched clean files and skip re-reading `tests/` |
| **Delta re-verify** | **Skipped between rounds** (`r < max_rounds`: kill reviewers once reports are read; the next round's fresh hot-file reviewers verify the fixes). On the **final round (`r == max_rounds`)**, if a reviewer reported any valid `critical` or `high` finding, keep that reviewer sleeping (`waiting`) while fixing and run **1 quick delta check** on it before killing |
| **Stop condition** | End of round `r` when **both** Reviewer A and Reviewer B report **0 valid `critical` or `high` findings** (still fix any valid `medium`s found in that pass), or `r == max_rounds` |
| **Severity scope** | Fix all valid `critical`, `high`, `medium`, and trivial in-hunk `low` findings each pass; reject invalid findings with `path:line` evidence |
| **Gate cadence** | Fast targeted checks (`make fmt && make lint` + targeted `dotnet test --filter <test>` / `cargo test <test>`) per pass; one final `make ci` + `make aot-check` at the end of the loop |

*(Other cost-effective model alternatives when requested: `gemini-4-argon-high`, `gemini-4-hydrogen-high`.)*

## Rules

- **Strictly fresh context every round:** Never pass `fork`. Spawn brand-new read-only workers (`workspace: "inherit"`) using round-scoped roster names (e.g., `neon-a-r1`, `neon-b-r1`, `neon-a-r2`, `neon-b-r2`).
- **Parallel read-only pair per round, then kill (with final-round `C/H` delta guard):** Because reviewers are strictly read-only, run Reviewer A and Reviewer B concurrently on the same snapshot so both audit in parallel with complementary lenses. On non-final rounds (`r < max_rounds`), read both reports and `swarm(action: "kill", ...)` both workers immediately before editing files. On the final round (`r == max_rounds`), kill any reviewer that reported `0` valid `critical`/`high` findings immediately, and keep any reviewer that reported `>= 1` valid `critical`/`high` finding sleeping (`waiting`, 0 tokens) for 1 targeted delta check after applying fixes before killing it.
- **Strictly read-only reviewers:** Reviewers never edit files, format code, run `dotnet`/`cargo`/`make`, or mutate git state. The coordinator owns all fixes, tests, and gates.
- **Hot-file scoping on Round 2+:** Track `hot_files` (the `src/` and `native/` files touched by fixes in round `r`). Round `r + 1` briefs must explicitly restrict reviewers to `hot_files` + their direct callers/callees and instruct them **not** to re-read untouched clean modules or large `tests/` files.
- **Max 1,000 non-test lines per file:** Non-test source files must stay at **≤ 1,000 lines** (excluding test projects/files and inline `#[cfg(test)]` modules). Reviewers must flag any new or touched non-test file over 1,000 lines as at least a `medium` design/modularity finding, and the coordinator must split oversized touched files into cohesive files/submodules rather than piling more patches onto a monolith.
- **One build/test process at a time:** Never run overlapping `dotnet`, `cargo`, or `make` processes on one working tree.
- **Zero-edit shortcut:** If Round 1 produces 0 valid findings from both Reviewer A and Reviewer B (zero files modified), skip re-running `make ci` if it already passed on the current tree and report directly.

## Checklist

```text
Fresh-context review loop:
- [ ] 0. (If cross-cutting invariants touched) 1-turn pre-review invariant matrix self-audit
- [ ] 1. Resolve Reviewer A & B model IDs via swarm(models, all:true) and set Swarm UI title
- [ ] 2. Round 1 (full diff, parallel dual-lens): spawn neon-a-r1 + neon-b-r1 -> read & kill both -> validate & fix union + targeted test filter
- [ ] 3. If valid_ch(A) > 0 || valid_ch(B) > 0: Round 2..=max_rounds (hot-file/delta-scoped, parallel) -> read reports -> kill non-final or C/H-clear workers -> validate & fix + targeted test filter -> on final round, run 1 delta check on any reviewer that had valid C/H, then kill -> stop when valid_ch == 0 or r == max_rounds
- [ ] 4. If any files changed: run final `make ci` + `make aot-check` (if AOT/runtime/compiler/host/FFI paths changed) + `dotnet build-server shutdown`
- [ ] 5. Report round-by-round convergence table, consolidated fixes, verdicts, and gate metrics
```

## Procedure

### Step 0 — Pre-review invariant matrix self-audit (1 turn, when applicable)

If the diff implements or modifies a **cross-cutting invariant** (such as zero-GC render/layout/input paths, ping-pong `FrameArena` memoization/rebasing, Hot Reload / EnC safety, C#↔Rust FFI `#[repr(C)]` ABI, or compiler parsing/emission across multiple constructs), spend **one quick coordinator turn** before spawning reviewers checking the 2D `mode × surface` matrix against `src/` (and `native/` if touched) and adding any obviously missing matrix assertions. This catches multi-cell gaps cheaply before paying fresh-context reviewers to discover them piecemeal.

### Step 1 — Resolve models & initialize Swarm UI

1. Call `swarm(action: "models", all: true)` to confirm exact model IDs for Reviewer A (default `gemini-4-neon-high`) and Reviewer B (default `gemini-4-neon-high`), honoring any user overrides.
2. Call `swarm(action: "title", title: "<Scope> Review Loop (<A> ↔ <B>)")` and maintain `<appDataDir>/brain/<conversation-id>/.system_generated/swarm/plan.json` (per `swarm_pane`) as each round starts and finishes.

### Step 2 — Round 1 (Parallel Full-Diff Dual-Lens Sweep)

Track `any_edits = false` and `hot_files: set[path] = {}`.

1. Spawn `<a-slug>-r1` (Reviewer A, Lens A) and `<b-slug>-r1` (Reviewer B, Lens B) **in parallel** (`workspace: "inherit"`, omit `fork`), both strictly read-only, scoped to the target diff (`git status --short` and `git diff HEAD --stat`, or user-specified scope):
   - **Lens A brief:** Primary focus on runtime/engine soundness — 0 B GC hot paths (no boxing, no C# 15 shorthand `union` boxing, no per-frame closures/strings), `FrameArena` / `FrameBuilder` / subtree memoization & rebasing, 0% idle CPU wakeup/sleep semantics, hit-testing/focus/springs correctness, C#↔Rust FFI `#[repr(C)]` & panic safety (`native/ravia_native` when touched), HiDPI edge snapping, and active plan **Closed-decision** conformance (still report any obvious critical/high bug seen elsewhere).
   - **Lens B brief:** Primary focus on `Ravia.Compiler` incremental generator caching & emission (`.razor`, `.razor.cs`, `@code`, Tailwind tokens, bare text, `<Br />`), Hot Reload & EnC safety (`[MetadataUpdateHandler]`, no `static readonly` style fields or anonymous closures, `.ravia.g.cs` hint suffix), NativeAOT / zero runtime reflection / zero `IL2026`/`IL3050` warnings, thin host boundaries (zero `Maui.Controls`, WinUI 3, or raw HTML/JS interop leakage), and `<= 1,000` non-test LOC modularity (still report any obvious critical/high bug seen elsewhere).
2. Wait via `swarm_wait(mentions_only: true, since: <last_seq>)` until **both** reviewers have posted their reports; call `read_board` (reading any truncated saved output files in full).
3. Terminate both workers immediately via `swarm(action: "kill", ...)` before editing any files.
4. Deduplicate findings across both reports and validate every unique finding directly against source files and `AGENTS.md` / active plan **Closed decisions**. Record `valid_ch_a` and `valid_ch_b` (counts of valid `critical` + `high` findings per reviewer) plus valid `medium`/`low` counts.
5. If there are any valid findings (`critical`, `high`, `medium`, or trivial in-hunk `low`):
   - Set `any_edits = true`.
   - Apply minimal fixes in one batch (splitting any touched non-test file exceeding **1,000 lines**, excluding test files and `#[cfg(test)]` modules, into cohesive files/submodules), record every modified `src/` and `native/` file in `hot_files`, and add targeted regression tests (including `0`-byte GC allocation checks for hot-path fixes).
   - Run fast targeted verification (single build/test process): `make fmt && make lint` + targeted `dotnet test <project> --filter <new_regression_test>` / `cargo test <test_name>` (avoiding full coverage/AOT suites on intermediate passes).
6. **Early stop check:** If `valid_ch_a == 0 && valid_ch_b == 0` (or `max_rounds == 1`), exit the loop and proceed to Step 4.

### Step 3 — Round `r = 2 ..= max_rounds` (Hot-File / Delta-Scoped Parallel Sweep)

For each remaining round `r` while `valid_ch_a + valid_ch_b > 0` and `!hot_files.is_empty()`:

1. Spawn fresh `<a-slug>-r<r>` and `<b-slug>-r<r>` **in parallel** (`workspace: "inherit"`, omit `fork`), read-only, with briefs that:
   - List the exact `hot_files` modified in round `r - 1` and summarize the fixes applied.
   - Explicitly scope inspection to **`hot_files` + their direct callers/callees**, instructing reviewers **not** to re-read untouched clean files and **not** to read large `tests/` files (unless specifically checking a test bug).
2. Wait until both post and read both reports in full.
   - If `r < max_rounds`: immediately `swarm(action: "kill", ...)` both workers before editing.
   - If `r == max_rounds`: validate findings first; immediately `swarm(action: "kill", ...)` any reviewer with `valid_ch == 0`, and keep any reviewer with `valid_ch > 0` sleeping (`waiting`) for Step 3.5.
3. Deduplicate, validate, and record `valid_ch_a` / `valid_ch_b`.
4. If any valid findings exist, fix them, replace `hot_files` with the `src/` and `native/` files modified in this round, add targeted regression tests, and run fast targeted checks (`make fmt && make lint` + targeted test filter).
5. **Final-round `C/H` delta check (only when `r == max_rounds` and any reviewer was kept sleeping with `valid_ch > 0`):**
   - Post a concise bulleted delta summary (modified `hot_files` + regression tests) to the kept reviewer(s) via `post_message`, call `swarm_wait(mentions_only: true, since: <last_seq>)`, read their delta verdict(s), fix any remaining regression if reported, and `swarm(action: "kill", ...)` all remaining workers.
6. Break out of the loop if `valid_ch_a == 0 && valid_ch_b == 0` (or `r == max_rounds`).

### Step 4 — Final close-out gates (once, if `any_edits == true`)

1. Run `make ci` (`fmt-check`, `lint` zero warnings, `coverage >= 90%`).
2. Run `make aot-check` when AOT-sensitive runtime, compiler, host, or FFI files changed.
3. Confirm every touched non-test source file under `src/` and `native/` is `<= 1,000` lines.
4. Run `dotnet build-server shutdown` to leave no idle MSBuild/Roslyn worker processes running.

### Step 5 — Final report to the user

Present:
- Round-by-round convergence table (round, scope `full` vs `hot-files`, reviewer + model, initial `C/H/M/L` counts, valid `C/H` and `M`, outcome).
- Consolidated table of all applied fixes (round/severity, issue, fix & regression test with clickable `file://` links) and any rejected findings with `path:line` rationale.
- Final `make ci` gate numbers (tests passed, line coverage %, zero warnings) and NativeAOT / allocation check results.
