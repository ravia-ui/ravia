---
title: "Popover & Tooltip"
description: "Single-pass anchored overlays that escape ScrollView clipping, auto-flip at viewport edges, dismiss on outside click, and trap keyboard focus."
---

`<Popover>` and `<Tooltip>` render layered overlays inside Ravia's **single-pass GPU pipeline** using `StyleFlags.OverlayPortal`. Overlays automatically escape ancestor `<ScrollView>` / `overflow-hidden` clip rects, paint on top of base UI and standalone hero images, and auto-flip when they would overflow the window bounds.

## Example

Place `<Tooltip>` and `<Popover>` directly inside their anchor element (such as a `<Button>`):

[!code-razor[OverlaysExample.razor](../../../../../snippets/Ravia.Learn.Snippets/OverlaysExample.razor)]

[!code-csharp[OverlaysExample.razor.cs](../../../../../snippets/Ravia.Learn.Snippets/OverlaysExample.razor.cs)]

## `<Popover>` Attributes & Events

| Attribute | Type | Default | Description |
|---|---|---|---|
| `Open` *(required)* | `bool` | `false` | Controls whether the popover subtree is rendered and active. |
| `Placement` | `OverlayPlacement` | `BottomStart` | Preferred anchor position (`TopStart`, `TopCenter`, `TopEnd`, `BottomStart`, `BottomCenter`, `BottomEnd`, `LeftCenter`, `RightCenter`, `ViewportCenter`). Auto-flips if clipped by the window. |
| `Offset` | `int` (logical px) | `6` | Gap in logical pixels between the anchor and popover edge. |
| `CloseOnOutsideClick` | `bool` | `true` | Fires `OnClose` when clicking outside the popover bounds. |
| `TrapFocus` | `bool` | `false` | Keeps `Tab` / `Shift+Tab` inside the popover while open and restores focus to the trigger when closed. |
| `OnClose` | Method name | — | Invoked on outside click or `Escape`. |
| `Class` | `string` | — | Tailwind utilities (e.g., `w-56 p-3 bg-surface border border-subtle rounded-lg shadow-lg`). |

## `<Tooltip>` Attributes

| Attribute | Type | Default | Description |
|---|---|---|---|
| `Placement` | `OverlayPlacement` | `TopCenter` | Preferred anchor position with automatic viewport edge flipping. |
| `Offset` | `int` (logical px) | `6` | Gap in logical pixels between the anchor and tooltip. |
| `Class` | `string` | — | Tailwind utilities (e.g., `px-2 py-1 bg-surface-elevated border border-subtle rounded-sm text-xs shadow-sm`). |

`<Tooltip>` automatically opens when its parent anchor is hovered or keyboard-focused and stays non-interactive (passes pointer clicks through).

## Next Steps

- [Button](/components/controls/button/)
- [Events, focus & keyboard navigation](/components/events-and-focus/)
- [Tutorial: Searchable 5,000-row virtualized list](/tutorials/interactive-list/)
