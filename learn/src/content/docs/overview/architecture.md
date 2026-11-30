---
title: "Architecture & Rendering Pipeline"
description: "Understand Ravia UI's compile-time Roslyn source generator, 4 MB ping-pong FrameArena, Taffy Flexbox layout, and 4-primitive single-pass GPU pipeline."
---

Every Ravia UI frame flows through a deterministic, zero-allocation pipeline designed so that **0 bytes** are allocated on the managed GC heap during steady-state rendering, layout, hit-testing, and GPU submission.

```text
  .ravia + .ravia.cs (or .razor + .razor.cs)
         │  (Build time — Ravia.Compiler Roslyn Source Generator)
         ▼
  C# Render(ref FrameBuilder) + static Style methods + switch DispatchEvent
         │  (Runtime — UI thread, demand-driven only when dirty)
         ▼
  4 MB Ping-Pong FrameArena (256 B ElementNode[] + flat UTF-8 text arena)
         │  (Zero-copy pointer handoff across C# ↔ Rust FFI)
         ▼
  Taffy Flexbox Layout + Swash/Cosmic-Text Glyph Shaping + LayoutBox writeback
         │
         ▼
  Single-Pass wgpu GPU Pipeline (4 primitives: Shadow, Quad, Glyph, Image)
```

## 1. Build-Time Compilation (`Ravia.Compiler`)

The `Ravia.Compiler` incremental Roslyn Source Generator transforms every `.ravia` (and backward-compatible `.razor`) file into a partial class (`.ravia.g.cs`) inheriting from [`RaviaComponent`](/api/ravia/raviacomponent/):

- **Tailwind `Class="..."` parsing:** Every utility token (`p-4`, `bg-surface`, `hover:bg-accent-hover`, `object-cover`, `rounded-xl`) compiles into **static style factory methods** returning a `212`-byte blittable [`Style`](/api/ravia/style/) struct. No CSS parser runs at runtime.
- **Zero-lambda event routing:** Event bindings (`OnClick="Increment"`, `OnInput="HandleInput(e)"`) compile into an integer `eventSlotId` and a `switch` statement inside `DispatchEvent(int slotId, in UiEvent e)`. Zero `Action` delegates or closure objects are allocated per frame, and .NET Hot Reload never encounters rude edits.
- **Zero-GC string interpolation:** `@($"Item #{row.Id:D4}")` writes UTF-8 directly into the unmanaged `FrameArena` via [`ArenaInterpolatedStringHandler`](/api/ravia/arenainterpolatedstringhandler/) (`ref struct`), never allocating heap `string` instances.

## 2. 4 MB Ping-Pong `FrameArena`

[`FrameArena`](/api/ravia/framearena/) pre-allocates two alternating (`A`/`B`) unmanaged buffers holding:

- Fixed-stride `256`-byte [`ElementNode`](/api/ravia/elementnode/) structs (carrying layout style, parent/sibling links, UTF-8 text slice or image handle, scroll offsets, overlay anchor index, and interaction flags).
- A contiguous UTF-8 text byte buffer.
- Output [`LayoutBox`](/api/ravia/layoutbox/) rects written back in-place by Rust Taffy.

Because the engine alternates between two arenas, [`ComponentHost`](/api/ravia/componenthost/) can **memoize unchanged component subtrees** by copying their `ElementNode` slice from the previous frame's arena and rebasing node/text offsets without re-running `Render`.

## 3. Single-Pass 4-Primitive GPU Pipeline (`ravia_native`)

All standard UI elements—drop shadows, rounded quads with anti-aliased borders, subpixel-snapped glyph runs, and `<= 256 px` shelf-atlas images—render in **one single instanced draw call** using a single `80`-byte `PrimitiveInstance` vertex layout in `primitives.wgsl`:

1. **`KIND_SHADOW (0)`** — Analytic rounded-box Gaussian drop shadows.
2. **`KIND_QUAD (1)`** — SDF rounded rectangles, borders, focus rings, scrollbars, carets, selection rects, and IME underlines.
3. **`KIND_GLYPH (2)`** — Dynamic `R8Unorm` glyph atlas sampled with HiDPI global-edge snapping.
4. **`KIND_IMAGE (3)`** — 2-tier bounded `Rgba8Unorm` texture cache: a lazy `2048×2048` shelf atlas (with `1 px` edge-replicated gutters) for `<= 256 px` images and a standalone `@group(1)` texture pool for `> 256 px` hero images.

## 4. `O(1)` Theme Swaps & 0% Idle CPU

- **Theme swaps:** Colors are stored as compact [`ThemeColorId`](/api/ravia/themecolorid/) palette indices inside each GPU instance. Swapping from Dark to Light updates a single `ThemePalette` uniform buffer and replays cached draw batches (`RedrawCached()`) without re-running C# `Render` or Taffy layout.
- **Demand-driven loop:** [`FrameLoopController`](/api/ravia-host/frameloopcontroller/) sleeps on the OS event loop when idle (`0` frames/sec, `0.0%` CPU) and wakes strictly on OS input, window resize, active `UseSpring`/scroll physics, Hot Reload updates, or completed background image decodes.

## Next Steps

- [Startup, WindowOptions & hosting](/fundamentals/startup-and-hosting/)
- [Zero-GC authoring guide](/fundamentals/zero-gc-guide/)
- [Image & GPU Texture Cache](/components/controls/image/)
