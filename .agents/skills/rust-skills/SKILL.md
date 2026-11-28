---
name: rust-skills
description: >-
  On-demand deep Rust idioms reference (179 individual rule files under rules/).
  Do NOT load for routine native-backend work covered by ravia-rust. Open ONLY
  when tackling tricky ownership/lifetimes, FFI/memory layout, or hot-path
  wgpu/taffy/atlas performance optimization in native/ravia_native.
license: MIT
metadata:
  author: leonardomso
  version: "1.0.0"
---

# Rust Idioms Reference (On-Demand)

Curated 179-rule catalog for idiomatic, safe, and fast Rust. **Precedence:** `AGENTS.md`, `doc/01..05`, active plans under `doc/plans/`, and `.agents/skills/ravia-rust/SKILL.md` always win over this catalog (notably: zero panics across `extern "C"` FFI boundaries, `#[repr(C)]` parity with C#, deterministic layout/batching, and bounded GPU caches).

## How to use (keep context lean)

1. Do **not** read all rules or paste the catalog into plans/reviews.
2. Pick the relevant prefix below, list `rules/<prefix>-*.md` if needed, and open only the 1–2 files that answer the specific question.
3. Prefer concrete types over traits/generics unless designing an explicit architectural boundary.

## Categories

| Priority | Category | Prefix | Count | When to consult in `RaviaUi` (`ravia_native`) |
|---|---|---|---|---|
| 1 | Memory & Perf | `mem-`, `perf-`, `opt-` | 38 | Hot-path `FrameArena` reads, `taffy` layout pass, glyph/shelf atlas packing, `wgpu` instance buffers |
| 2 | Ownership & Borrowing | `own-` | 12 | Lifetime friction, `Cow`, slice borrowing over shared arena buffers |
| 3 | Error Handling | `err-` | 12 | Fallible FFI boundaries, typed native error codes, zero panics across `extern "C"` |
| 4 | API Design | `api-` | 15 | Internal crate boundaries, `#[non_exhaustive]`, newtypes, `parse-dont-validate` |
| 5 | Anti-patterns | `anti-` | 15 | Auditing subtle clones, per-frame allocations, stringly-typed code, over-abstraction |
| 6 | Type Safety, Testing, Docs, Naming, Structure, Lint | `type-`, `test-`, `doc-`, `name-`, `proj-`, `lint-` | 72 | `#[repr(transparent)]`, newtype IDs, property tests, lint edge cases |
| 7 | Async/Await | `async-` | 15 | Background image/asset decode workers only — keep frame layout & submit synchronous |

## High-signal entry points (`rules/<file>.md`)

- **Memory & Performance:** `perf-iter-lazy.md`, `perf-collect-once.md`, `perf-drain-reuse.md`, `perf-entry-api.md`, `perf-black-box-bench.md`
- **Ownership:** `own-borrow-over-clone.md`, `own-slice-over-vec.md`, `own-cow-conditional.md`
- **Errors:** `err-no-unwrap-prod.md`, `err-doc-errors.md`
- **API & Types:** `api-parse-dont-validate.md`, `api-newtype-safety.md`, `type-repr-transparent.md`, `api-must-use.md`
- **Anti-patterns:** `anti-clone-excessive.md`, `anti-stringly-typed.md`, `anti-over-abstraction.md`
