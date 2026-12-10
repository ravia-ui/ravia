---
title: "ScrollView"
description: "Hardware-clipped scrollable viewport with smooth trackpad momentum, rubber-band overscroll, overlay scrollbars, and clip-aware hit-testing."
---

`<ScrollView>` provides a clipped, scrollable container backed by [`ScrollStateTable`](/api/ravia/scrollstatetable/) with smooth macOS trackpad momentum, spring rubber-band overscroll, overlay scrollbars, and clip-aware pointer hit-testing.

## Example

[!code-razor[VirtualFeedExample.razor](../../../../../snippets/Ravia.Learn.Snippets/VirtualFeedExample.razor)]

## Attributes & Events

| Attribute | Type | Default | Description |
|---|---|---|---|
| `Direction` | `ScrollDirection` (`Vertical`, `Horizontal`, `Both`) | `Vertical` | Enabled scroll axes and automatic overflow clipping. |
| `ScrollbarVisibility` | `ScrollbarVisibility` (`Always`, `Auto`, `Never`) | `Always` | Overlay scrollbar visibility policy (`Always` keeps thumbs visible whenever content overflows, `Auto` shows macOS-style overlay thumbs on scroll/drag/hover and smoothly fades them out after scrolling finishes at `0.0%` idle CPU, `Never` hides thumbs). Mutually exclusive with `ShowScrollbar`. |
| `ShowScrollbar` | `bool` | `true` | Shorthand equivalent to `ScrollbarVisibility="Always"` (`true`) or `ScrollbarVisibility="Never"` (`false`). |
| `ScrollToEndKey` | `int` | `0` | Zero-GC programmatic trigger: whenever its non-zero value changes, `<ScrollView>` settles layout and jumps to the end of its primary scroll axis on the same frame. |
| `Class` | `string` | — | Tailwind utilities. Give `<ScrollView>` a bounded size (such as `flex-1` inside a full-height `<Col>` or explicit `h-64`). Adding `flex-col-reverse` on vertical/2D scroll views enables native bottom-anchored scroll physics (starts at the bottom, stays pinned on new messages and keyboard resizes, and preserves reading position when scrolled up). Also supports `flex-row-reverse` (horizontal / both). |
| `@key` | `int` / `uint` / `string` | auto | Stable identity key preserving scroll offset across conditional rerenders. |
| `OnScroll` | Method name (`Handler` or `Handler(e)`) | — | Dispatched when scroll offsets change. |

## How It Works Under the Hood

1. **Zero-copy ABI:** Scroll offsets travel directly on `ElementNode.ScrollOffsetX` / `ScrollOffsetY`. Rust Taffy translates descendant `LayoutBox` coordinates and clips GPU instances along the enabled axes—so GPU pixels and C# [`HitTester`](/api/ravia/hittester/) stay 100% synchronized.
2. **Demand-driven physics:** Trackpad inertia and rubber-band springs tick inside `ScrollStateTable.Step(dt)` only while velocity or overscroll is non-zero, returning to **0% idle CPU** immediately when settled.

:::caution[Important]
Always give `<ScrollView>` a bounded height/width (e.g. `Class="w-full flex-1"` inside `<Col Class="w-full h-full">`). An unconstrained `<ScrollView>` expands to fit all its children and will not scroll.
:::

## Next Steps

- [Virtualize](/components/controls/virtualize/) — Render thousands of rows inside `<ScrollView>` at 120 Hz.
- [Tutorial: Searchable 5,000-row virtualized list](/tutorials/interactive-list/)
