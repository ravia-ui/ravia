---
name: plan-critique-loop
description: >-
  Run the Ravia UI planning ritual: problem, clarifying questions, draft plan,
  adversarial critique (plan-critic), path options, lock decisions, consistency
  pass, and GO check. Use when planning a milestone or feature with design forks
  before implementation.
---

# Plan, critique, lock (`RaviaUi`)

Interactive planning. **Do not implement product code** until the user locks a path and asks to implement.

## When to use

User invokes `/plan-critique-loop`, asks to plan a milestone (`M0`–`M3`) or feature, or requests plan-then-critique before coding.

- **Small follow-up on an already locked plan?** Use [plan-delta](../plan-delta/SKILL.md).
- **Plan already written and you only need a GO check?** Use [implementation-readiness-check](../implementation-readiness-check/SKILL.md).

## Grounding

- [`AGENTS.md`](../../../AGENTS.md)
- [`.agents/skills/ravia-csharp/SKILL.md`](../ravia-csharp/SKILL.md)
- [`.agents/skills/ravia-rust/SKILL.md`](../ravia-rust/SKILL.md) (when Rust `native/` backend is in scope)
- Relevant design specifications under `doc/` (`01`–`05`)
- Existing code under `src/`, `native/`, `tests/`, and `samples/` (if present)
- Roles: [plan-creator](../../roles/plan-creator.md) and [plan-critic](../../roles/plan-critic.md)

## Workflow

```text
Plan loop:
- [ ] 1. Problem + constraints
- [ ] 2. Codebase / spec orientation
- [ ] 3. Clarifying questions (batched)
- [ ] 4. Draft plan → doc/plans/<name>.plan.md (Example usage + File tree A/M/D + Reuse map + Must-fail ≤ 8)
- [ ] 5. Adversarial critique (plan-critic) → doc/plans/<name>.review.md
- [ ] 6. Path options → user chooses
- [ ] 7. Lock decisions + revise plan file
- [ ] 7b. Consistency pass + contract checklist → GO
- [ ] 8. Stop (implement only if the user asks)
```

### 1. Problem + constraints

Capture in chat:
- Goal (engine, compiler, layout, GPU, host, or bridge outcome)
- Target milestone/slice (`M0`–`M3`) and doc references (`doc/01..05`)
- Surfaces touched (`src/`, `native/`, `tests/`, `samples/`, `doc/`)
- Explicit non-goals (what later milestones own, e.g. Phase-2 Web)

### 2. Orientation

Inspect existing code and docs before proposing anything:
- Existing C# projects under `src/` (`Ravia.*`) and tests under `tests/`
- Existing Rust crates under `native/` (if Path A is active)
- `doc/05-roadmap-and-engine-checklist.md` (milestone exit gates and critical engine details)

### 3. Clarifying questions

Batch remaining unknowns in one message (backend path A vs B if unlocked, platform targets, ABI shape, API ergonomics, memory/latency budgets). Summarize understanding briefly before drafting.

### 4. Draft plan

Write `doc/plans/<short-kebab-name>.plan.md` following [plan-creator](../../roles/plan-creator.md). Required sections:
- **Example usage** — concrete `.razor` / C# / host call, realistic inputs, observable result
- **File tree** — every path marked `A` / `M` / `D`
- **Reuse map** — existing same-layer code extended, or `"none: searched <terms>"`
- **Must-fail matrix** — at most **8 blocking tests** (including `0`-byte GC allocation test when touching frame/layout/render/input paths)
- Final todo includes fresh-context review before the approved coordinator run of `make ci` and applicable extras per AGENTS.md. Define affected or reduced lane checks separately. Reuse saved performance evidence and state the specific gap for any new timing request.

### 5. Adversarial critique

Run a fresh, read-only `plan-critic` pass (via subagent or swarm, defaulting to `gemini-4-neon-high` in Antigravity unless overridden) and save its report verbatim into `doc/plans/<plan-name>.review.md`.

### 6. Path options

Present **2–3 named options** with pros and cons per remaining fork in **one message**. Recommend one set. **Stop and wait** for the user to choose.

### 7. Lock + revise

Update `doc/plans/<plan-name>.plan.md`:
1. **Decisions (locked)** — short narrative of the chosen path
2. **Closed decisions** table (`Accepted` | `Provisional` | `Open` | `Superseded`)
3. Revised **Out of scope**, **File tree**, **Reuse map**, and **Todos**

### 7b. Consistency pass + contract checklist

Every applicable slot below must be locked as `Accepted` or `Provisional` ("implementer decides" is **not GO**):

| Slot | Lock |
|---|---|
| **Public API / `.razor` / Compiler** | Primitive names, generated `Render(ref FrameBuilder)` shape, compile-time diagnostics, `static` style methods + `DispatchEvent(int)` |
| **Zero-GC & Boxing budget** | `FrameArena` layout, `[InterpolatedStringHandler]` UTF-8 path, inline tagged structs (no shorthand `union` boxing), `0`-byte test assertion |
| **NativeAOT & Hot Reload** | `IsAotCompatible` / trim analyzer compliance, zero reflection, `Debug` Hot Reload vs `Release` `PublishAot=true` parity |
| **C# / Rust ABI & Host boundary** | Exact `#[repr(C)]` / `[StructLayout]` parity (if Path A), error-code FFI contract, thin host / `Ravia.Bridge` boundary (zero `Maui.Controls`) |
| **GPU, HiDPI & Idle CPU** | Single-pass primitive structs, global-edge snapping, `ThemeColorId` uniform palette, bounded LRU image cache, demand-driven 0% idle loop |
| **Performance & Memory gate** | Target RAM (< 35–45 MB), cold start (< 100 ms), frame time (120 Hz / < 8.3 ms), `make ci` |

Only after the consistency pass passes may the plan say **GO — ready to implement**.

### 8. Stop

Do **not** start implementation until the user asks.
