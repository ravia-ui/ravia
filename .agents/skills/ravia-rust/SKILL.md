---
name: ravia-rust
description: >-
  Rust coding, FFI safety, GPU/layout determinism, and testing conventions for
  Ravia UI's optional native core (native/ravia_native: wgpu, taffy, glyph
  atlas, shared-memory FrameArena C ABI). Use whenever planning, implementing,
  or reviewing Rust code in RaviaUi.
---

# `RaviaUi` Rust Conventions (`ravia_native`)

Applies whenever Rust crates exist in this repository (e.g., Path A hybrid backend under `native/` / workspace `Cargo.toml` wrapping `wgpu`, `taffy`, and glyph-atlas rendering over the shared `FrameArena` C ABI).

## Core rules

1. **Thin, deterministic native core & clean C#↔Rust boundary:**
   - `ravia_native` owns low-level GPU rendering (`wgpu`), flat-array Flexbox/Grid layout (`taffy`), and glyph/texture atlas management. Component reactivity, `.razor` compilation, and app state stay in C#.
   - Shared-memory `FrameArena` exchange uses zero-serialization `#[repr(C)]` structs whose size, field offsets, and alignment are statically verified (via compile-time size/align assertions in Rust and matching tests in C#) against C# `[StructLayout(LayoutKind.Sequential)]` definitions.
   - Use deterministic ordering (`BTreeMap` / `BTreeSet` / stable dense indices) for layout traversal, atlas packing, and draw-call batching so rendered frames and tests are deterministic across runs and platforms.

2. **FFI & `unsafe` discipline (non-negotiable):**
   - **Zero panics across `extern "C"`:** Unwinding across FFI is immediate undefined behavior. Never use `.unwrap()`, `.expect()`, or unchecked slice indexing on FFI pointers, lengths, handles, or frame-arena indices; wrap FFI entrypoints defensively (`catch_unwind` + structured C error codes) and validate null pointers, alignment, and buffer bounds explicitly.
   - Keep `unsafe` strictly isolated to FFI shims and unavoidable native GPU/window-handle HAL boundaries. Every `unsafe` block must carry a concise `// SAFETY:` comment explaining the exact invariant and who upholds it.
   - Never leak heap allocations or GPU resources across frames: reuse per-frame scratch buffers (`clear()` / arena reset) so steady-state 120 Hz frames perform zero per-frame heap allocations on the Rust side too.

3. **GPU, HiDPI & memory-budget hygiene (~35–45 MB target):**
   - Single-pass instanced rendering (SDF Quads, analytic SDF Shadows, Atlas Sprites, Images) — avoid offscreen render-target ping-ponging for routine shadows/clips so mobile TBDR GPUs stay fast and cool.
   - Snap physical edges globally (`round(x * scale)` and `round((x + w) * scale)` -> `right - left`) so fractional scales (`125%`, `150%`, `2.625x`) never produce 1px seams.
   - Key glyph atlas entries by `(FontId, physical_px_size, subpixel_phase_x)` with 4 horizontal subpixel bins (`0.0`, `0.25`, `0.5`, `0.75`).
   - Enforce bounded, frame-pinned byte-capped LRU limits on standalone image textures and atlas pages, plus an explicit FFI purge entrypoint for mobile background hooks (`DidEnterBackground` / `OnTrimMemory`).
   - Respect `O(1)` `ThemePalette` GPU uniform buffer updates (no relayout required on Light/Dark switch).

4. **Hygiene, modularity, docs & testing:**
   - **Max 1,000 lines per non-test file:** Never produce a non-test `.rs` file exceeding **1,000 lines** (excluding test files/modules). A file over 1,000 lines indicates monolithic design — split cohesive responsibilities into submodules (e.g., `gpu/mod.rs`, `gpu/pipeline.rs`, `gpu/surface.rs`) and place large `#[cfg(test)]` suites in dedicated `tests.rs` submodules or `tests/` rather than bloating production `.rs` files.
   - Zero `#[allow(dead_code)]` or `#![allow(dead_code)]`. Delete unused code or wire it for real use.
   - Pass `cargo clippy --workspace --all-targets -- -D warnings` with workspace `pedantic` + `nursery` lints enabled (narrowly allowing only noisy numeric-cast lints if explicitly documented at workspace level).
   - Public Rust items and FFI functions carry `///` doc comments (including `# Safety` on `unsafe fn` and `# Errors` on fallible functions).
   - Maintain **≥ 90% line coverage** (`make coverage` / `cargo llvm-cov`) on pure layout/atlas/FFI-validation logic with real behavioral and regression tests (headless/mock GPU tests where swapchain hardware is unavailable in CI). Never pad coverage with assertion-free tests.

> For tricky ownership/lifetimes, FFI/memory layout, or hot-path performance tuning, consult `.agents/skills/rust-skills/SKILL.md` on demand.
