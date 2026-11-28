---
name: plan-delta
description: >-
  Plan a small Ravia UI follow-up against an existing locked plan (Closed
  decisions + File tree) without running the full plan-critique ritual. Use for
  narrow fixes or scoped follow-ups on an Accepted plan.
---

# Plan delta (`RaviaUi`)

Narrow planning for a **follow-up** on work that already has a locked plan under `doc/plans/`. **Do not implement** until the user asks.

## When to escalate to `plan-critique-loop`

Use [plan-critique-loop](../plan-critique-loop/SKILL.md) instead if:
- No locked parent plan with a **Closed decisions** table exists
- The change flips an **Accepted** decision (requires explicit supersession and path options)
- It changes the `FrameArena` / C#↔Rust FFI ABI, adds a new `.razor` core primitive, switches Backend Path A/B, or adds a new native/NuGet dependency
- It spans into the next milestone (`M0` -> `M1` -> `M2` -> `M3`)

## Workflow

1. **Bind parent plan:** Confirm the parent plan (`doc/plans/<parent>.plan.md`) has a Closed decisions table and this delta respects every `Accepted` row.
2. **State delta goal & non-goals** briefly in chat.
3. **Orient** only on the touched files.
4. **Write delta plan:** `doc/plans/<parent-stem>-delta-<short>.plan.md` containing:
   - Parent plan link
   - Goal & Example usage (or "unchanged; see parent plan")
   - Inherited `Accepted` decisions
   - Delta-only Closed decisions table
   - Out of scope, File tree (`A`/`M`/`D`), Reuse map, Steps, Tests/gates (`make ci`), Success criteria
   - Final todo: `fresh-context-review` (or `implement-review-fix` delta mode)
5. **Mini-critique:** Run `plan-critic` if zero-GC, AOT, FFI, or scope risk is non-trivial.
6. **Stop:** Wait for the user to ask to implement.
