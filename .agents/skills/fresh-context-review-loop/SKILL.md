---
name: fresh-context-review-loop
description: >-
  Run an alternating multi-round fresh-context read-only code review convergence
  loop (default: gemini-4-neon-high -> gemini-4-carbon-high, max 5 rounds),
  fixing valid findings with fast checks per pass, stopping when both reviewers
  in a round find zero critical/high/medium bugs (or max rounds reached), then
  running one final make ci and NativeAOT check.
---

# Fresh-context review convergence loop (`RaviaUi`)

Use this skill to iteratively harden a milestone slice or large diff by alternating two independent, zero-bias fresh-context reviewers until **both** converge on zero `critical`/`high`/`medium` defects, without paying full coverage/AOT-publish overhead on every intermediate pass.

Builds on [fresh-context-review](../fresh-context-review/SKILL.md) (same grounding, read-only rules, validation discipline, and brief contract).

## Defaults (overridable by the user prompt)

| Parameter | Default |
|---|---|
| **Reviewer A** | `gemini-4-neon-high` |
| **Reviewer B** | `gemini-4-carbon-high` |
| **Max rounds** | `5` |
| **Stop condition** | End of round `r` when **both** Reviewer A and Reviewer B report **0 valid `critical`, `high`, or `medium` findings** (or `r == max_rounds`) |
| **Severity scope** | Fix all valid `critical`, `high`, `medium`, and trivial in-hunk `low` findings each pass; reject invalid findings with `path:line` evidence |
| **Gate cadence** | Fast checks (`make fmt && make lint` + targeted `dotnet test` / `cargo test`) per pass; one final `make ci` + `make aot-check` at the end of the loop |

*(Other cost-effective model alternatives when requested: `gemini-4-argon-high`, `gemini-4-hydrogen-high`.)*

## Rules

- **Strictly fresh context every half-round:** Never pass `fork`. Spawn a brand-new read-only worker (`workspace: "inherit"`) for each pass using round-scoped roster names (e.g., `neon-r1`, `carbon-r1`, `neon-r2`, `carbon-r2`).
- **One active reviewer at a time:** Keep the current pass's reviewer sleeping (`waiting`) while applying fixes, delta re-verify on that same worker until `verdict: clear` (max 2 delta rounds), then `swarm(action: "kill", ...)` before spawning the next reviewer.
- **Strictly read-only reviewers:** Reviewers never edit files, format code, or mutate git state. The coordinator owns all fixes, tests, and gates.
- **One build/test process at a time:** Never run overlapping `dotnet`, `cargo`, or `make` processes on one working tree.
- **Max 1,000-line non-test file modularity:** Every reviewer pass checks non-test source file lengths (`wc -l`, excluding test files/modules) and flags any non-test file > **1,000 lines** as at least **`medium`** (an indicator of monolithic design that blocks convergence until split into smaller, cohesive files).
- **Zero-edit shortcut:** If Round 1 produces 0 valid findings from both Reviewer A and Reviewer B (zero files modified), skip re-running `make ci` if it already passed on the current tree and report directly.

## Checklist

```text
Fresh-context review loop:
- [ ] 1. Resolve Reviewer A & B model IDs via swarm(models, all:true) and set Swarm UI title
- [ ] 2. For round r = 1..=max_rounds:
  - [ ] 2a. Pass A: spawn fresh Reviewer A -> validate findings -> fix + fast checks -> delta re-verify until clear -> kill
  - [ ] 2b. Pass B: spawn fresh Reviewer B -> validate findings -> fix + fast checks -> delta re-verify until clear -> kill
  - [ ] 2c. Stop if valid_hm(A) == 0 && valid_hm(B) == 0 (or r == max_rounds)
- [ ] 3. If any files changed: run final `make ci` + `make aot-check` (if AOT/FFI/host paths changed)
- [ ] 4. Report round-by-round convergence table, consolidated fixes, verdicts, and gate metrics
```

## Procedure

### Step 1 — Resolve models & initialize Swarm UI

1. Call `swarm(action: "models", all: true)` to confirm exact model IDs for Reviewer A (default `gemini-4-neon-high`) and Reviewer B (default `gemini-4-carbon-high`), honoring any user overrides.
2. Call `swarm(action: "title", title: "<Scope> Review Loop (<A> ↔ <B>)")` and maintain `<appDataDir>/brain/<conversation-id>/.system_generated/swarm/plan.json` (per `swarm_pane`) as each worker is spawned.

### Step 2 — Alternating convergence loop (`r = 1 ..= max_rounds`)

Track `any_edits = false`. For each round `r`:

1. **Pass A (`<a-slug>-r<r>`, model = Reviewer A):**
   - Spawn fresh read-only worker (`workspace: "inherit"`, omit `fork`) with the standard `fresh-context-review` brief scoped to the target diff (`git status --short` and `git diff HEAD --stat`, or the user-specified scope).
   - Call `swarm_wait(mentions_only: true, since: <brief_seq>)`, then `read_board` (read the saved output file if truncated).
   - Validate every reported finding directly against source files and `AGENTS.md` / active plan **Closed decisions**. Record `valid_hm_a` (count of valid `critical` + `high` + `medium` findings).
   - If there are valid findings (any `critical`/`high`/`medium` or trivial in-hunk `low`):
     - Set `any_edits = true`.
     - Apply minimal fixes and add targeted regression tests (including `0`-byte GC allocation checks for hot-path fixes).
     - Run fast local verification: `make fmt && make lint` + targeted `dotnet test` / `cargo test` for touched projects/crates.
     - Post a concise bulleted delta summary to `@<a-slug>-r<r>` and `swarm_wait` until `verdict: clear` (max 2 delta rounds).
   - Terminate `<a-slug>-r<r>` via `swarm(action: "kill", name: "<a-slug>-r<r>")`.

2. **Pass B (`<b-slug>-r<r>`, model = Reviewer B):**
   - Repeat the exact same spawn → validate → fix + fast checks → delta re-verify → kill cycle using Reviewer B, recording `valid_hm_b`.

3. **Convergence check:**
   - If `valid_hm_a == 0 && valid_hm_b == 0`, break out of the loop (converged).
   - Otherwise, if `r < max_rounds`, continue to round `r + 1`.

### Step 3 — Final close-out gates (once, if `any_edits == true`)

1. Run `make ci` (`fmt-check`, `lint` zero warnings, `coverage >= 90%`).
2. Run `make aot-check` when AOT-sensitive runtime, compiler, host, or FFI files changed.

### Step 4 — Final report to the user

Present:
- Round-by-round convergence table (round, reviewer + model, initial `C/H/M/L` counts, valid `C/H/M`, final verdict).
- Consolidated table of all applied fixes (round/severity, issue, fix & regression test with clickable `file://` links).
- Final `make ci` gate numbers (tests passed, line coverage %, zero warnings) and NativeAOT / allocation check results.
