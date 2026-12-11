---
title: "BiDi, RTL Layout & Per-Side Borders"
description: "Configure Unicode UAX #9 bidirectional text shaping, RTL Flexbox/Grid/Overlay mirroring, bidirectional caret and multi-segment selection geometry, and analytical per-side border SDF shaders with 0 B GC."
---

Ravia UI provides first-class **Unicode Bidirectional Algorithm (`UAX #9`)** text shaping, **Right-to-Left (`RTL`)** Flexbox/CSS Grid/Overlay layout mirroring, bidirectional caret/hit-testing/selection geometry, and **analytical per-side border SDF shaders** — all running directly on the GPU with **`0 B` steady-state managed GC allocations** and **`0 B` startup dirty RAM**.

## Scoping Reading & Layout Direction (`<Directionality>`)

Wrap any subtree in [`<Directionality>`](/api/ravia/directionality/) or set `FrameArena.DefaultRtl = true` to mirror Flexbox `<Row>` order, `<Column>` start/end alignment, CSS Grid column tracks, and logical `<Popover>` / `<Tooltip>` placements (`BottomStart` ↔ `BottomEnd`, `TopStart` ↔ `TopEnd`):

| `TextDirection` | Behavior on Containers | Behavior on `<Text>` / `<RichText>` / Inputs |
|---|---|---|
| `Inherit` (`0`) | Inherits parent's resolved direction (or `FrameArena.DefaultRtl`). | Inherits paragraph base direction from container. |
| `Ltr` (`1`) | Forces Left-to-Right layout (`Row` left→right, `BottomStart` left-aligned). | Forces `UAX #9` base level `0` (LTR), while still visually reordering embedded RTL runs. |
| `Rtl` (`2`) | Mirrors `Row` (`Row ↔ RowReverse`), `Column` `FlexStart ↔ FlexEnd`, `Grid` columns, and logical `Start`/`End` overlays. | Forces `UAX #9` base level `1` (RTL); logical `TextAlign.Start` right-aligns, ellipsis `…` sits on the visual left, and `TextOverflow.Fade` attenuates the overflowing visual left edge. |
| `Auto` (`3`) | Preserves container direction. | Uses `UAX #9` first-strong character detection per paragraph, falling back to container `ambientRtl` for neutral-only paragraphs (such as `"$42.00"`). |

## Bidirectional Caret, Hit-Testing & Multi-Segment Selection (`0 B` GC)

All seven direction-aware [`ITextMetricsProvider`](/api/ravia/itextmetricsprovider/) overloads are implemented directly by [`RaviaGpuContext`](/api/ravia.gpu/raviagpucontext/) over zero-GC `NativeAOT` P/Invokes:

- **Downstream run-boundary caret placement:** Placing the caret at a logical byte offset sitting on an LTR↔RTL run boundary attaches to the leading edge of the next logical cluster (and `byteIndex == 0` in pure RTL sits at the visual right edge, while `byteIndex == len` sits at visual left `0`).
- **Disjoint multi-segment selection rectangles:** Selecting a logical byte slice that crosses a BiDi direction boundary emits **separate disjoint `SelectionRect`s** on the same visual line so unselected intermediate glyphs are never highlighted.
- **GPOS marks & multi-scalar ligatures:** Zero-advance combining diacritics coalesce onto their base glyph while multi-scalar ligatures (such as Arabic `"لا"`) subdivide cleanly during pointer hit-testing and partial selection.

[!code-csharp[LaneAW2Snippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneAW2Snippets.cs)]

## Analytical Per-Side Borders (`StyleOverride`)

Per-side border widths (`Top`, `Right`, `Bottom`, `Left`) are encoded in `NodeLayoutExt` using compact Q12.4 (`1/16 px`) precision (`0..=4095.9375 px`) and evaluated analytically in a single GPU fragment shader pass:

- **Uniform fast path:** When all four physical sides are equal, the shader executes a single-instruction uniform SDF path (`inner_dist = dist + b`).
- **Exact CSS Level 3 elliptical inner corners & crescents:** Asymmetric borders with rounded corners (`WithBorderLeft(4f)` + `rounded-lg`, or `WithBorderTop(2f).WithBorderLeft(6f)` + `rounded-xl`) evaluate exact elliptical inner corners (`rx = r - b_h`, `ry = r - b_v`) with zero phantom bleed on zero-width sides and smooth tip decay on single-side rounded crescents.
- **Independent layout & media insets:** `taffy` layout, content clipping, `<Text>`, `<Icon>`, `<Image>`, `<Video>`, and `<GpuViewport>` inset each edge independently by `[top, right, bottom, left]`.
