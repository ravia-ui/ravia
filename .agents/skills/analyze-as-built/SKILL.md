---
name: analyze-as-built
description: >-
  Read-only walkthrough of how a Ravia UI module, Roslyn generator pass,
  FrameArena/layout/GPU pipeline, host, or bridge works today, grounded strictly
  in src/, native/, tests/, and samples/ (never treating unbuilt M1-M3 or
  Phase-2 Web docs as shipped). Use when asked "how does X work?" or for
  pre-plan orientation.
---

# Analyze as-built (`RaviaUi`)

Read-only orientation of **what exists in the repository today**. Ground every claim in actual source files under `src/`, `native/`, `tests/`, and `samples/`. Do **not** edit product code or describe unbuilt milestone (`M1`–`M3`) or Phase-2 Web features from `doc/` as implemented.

## Grounding order

1. Real source files under `src/` (C# projects: `Ravia.*`) and `native/` (Rust crates, if present)
2. Tests and benchmarks pinning behavior (including `0`-byte GC allocation tests) under `tests/`
3. Sample apps under `samples/`
4. Only for intent vs shipped contrast: `doc/01..05` — label unbuilt items clearly as **planned / future milestone (`M1`/`M2`/`M3`/Phase-2 Web)**

## Workflow

1. Resolve target (C# project / Roslyn generator / `FrameArena` / layout / `wgpu` renderer / native crate / host / `Ravia.Bridge`).
2. Trace the real code path end-to-end (event/state invalidation -> `Render(ref FrameBuilder)` -> layout -> GPU primitive submission -> present).
3. Check unit, integration, and allocation tests that pin invariants, edge cases, and diagnostics.
4. Flag any drift between actual code and `doc/01..05` or `AGENTS.md` invariants.

## Report format

```markdown
# As-built: <Target>

## Summary
<2–4 sentences: what it is and its role today.>

## Location
| Kind | Path |
|---|---|
| Core / Compiler (`src/`) | `src/...` |
| Native (`native/`, if any) | `native/...` |
| Tests (`tests/`) | `tests/...` |

## Responsibilities & non-goals
- ...

## Core types, ABI & public APIs
- ...

## Data flow / call graph
- Caller -> ... -> dependency

## Tests that pin behavior
- ...

## Gaps / drift
- Drift vs `doc/` or `AGENTS.md`, or planned-only items clearly marked **future milestone**.
```
