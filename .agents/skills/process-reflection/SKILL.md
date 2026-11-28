---
name: process-reflection
description: >-
  Retrospective on the Ravia UI agent workflow: friction, repeated manual
  steps, review-round churn, slow tests, and token cost. Produces prioritized
  proposals only until the user says apply.
---

# Process reflection (`RaviaUi`)

Retrospective on **how we work** (skills, roles, `AGENTS.md`, `Makefile`, review cadence), never re-arguing product decisions. **Proposal only** — do not edit workflow files until the user chooses which proposals to apply.

## Scope

- **In scope:** `AGENTS.md`, `.agents/` (skills, roles), `Makefile`, test/AOT/benchmark workflows.
- **Out of scope:** Architectural invariants locked in `doc/01..05`.

## Workflow

1. **Bound the loop:** Name the milestone/slice (`M0`–`M3`) and turn window being reviewed.
2. **Collect friction:** Repeated manual steps, review rounds > 2, duplicate findings across reviewers, slow `dotnet`/`cargo`/AOT/coverage runs, missed zero-GC or trim checks, or C#↔Rust ABI drift.
3. **Audit token cost:** Prompts pasting whole files/diffs instead of paths, full re-reviews where delta mode applied, redundant `make ci` runs, oversized tool outputs pulled into context.
4. **Cluster into ≤ 5 prioritized proposals** (`P1`–`P3`, effort `S/M/L`, pain addressed, token saving, how quality is preserved).
5. **Stop** and ask which proposals to apply.
