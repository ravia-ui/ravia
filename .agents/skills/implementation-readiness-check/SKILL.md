---
name: implementation-readiness-check
description: >-
  Plan-mode gate before implementation. Audits a written plan under doc/plans/
  for critique gaps, Closed-decision inconsistencies, zero-GC/NativeAOT/ABI
  blockers, and open slots that would make an implementer guess. Does not edit
  product code.
---

# Implementation readiness check (`RaviaUi`)

Plan mode only. Decide whether a written plan under `doc/plans/` is **GO** for implementation. **Do not implement product code.**

## Workflow

1. **Bind the plan:** Name the exact file (`doc/plans/<name>.plan.md`) and its review file (`doc/plans/<name>.review.md`) if present.
2. **Critique what is written** (without reopening `Accepted` choices):
   - Concrete **Example usage** matching Closed decisions and `doc/01..05`
   - Scope stays within the target milestone (`M0`–`M3`)
   - Concrete **File tree** (`A`/`M`/`D`) and **Reuse map**
   - Blocking **Must-fail matrix** of at most 8 tests (including `0`-byte GC allocation test on hot paths)
   - Final todo includes `make ci` and `fresh-context-review`
   - If `plan-critic` has not yet run on this plan, run it first (defaulting to `gemini-4-neon-high` in Antigravity unless overridden).
3. **Check consistency & guesswork:** Verify every applicable contract slot from [plan-critique-loop](../plan-critique-loop/SKILL.md#7b-consistency-pass--contract-checklist) is locked (`Accepted` or `Provisional`), and no step depends on an `Open` row.
4. **Verify Ravia Invariants gate:** Zero GC allocations in render/layout/input paths, zero value-type boxing via C# 15 shorthand `union`, zero reflection / trim warnings, 0% idle CPU, thin hosts (no `Maui.Controls`), safe FFI (if Rust is used).
5. **Emit verdict** (`GO` | `not ready`) listing any guesswork slots, inconsistencies, critique gaps, or architecture blockers. Stop without implementing.
