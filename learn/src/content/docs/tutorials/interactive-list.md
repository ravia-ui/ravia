---
title: "Tutorial: Searchable 5,000-row virtualized list"
description: "Build a smooth 120 Hz searchable list of 5,000 variable-height rows with ScrollView, Virtualize, TextInput, Popover, and Tooltip."
---

This tutorial walks through `samples/Ravia.Samples.M2a`, which renders **5,000 variable-height rows** with instant search filtering, hover tooltips, a focus-trapped actions popover, and **0 bytes of GC allocation per frame** while scrolling.

Run the complete sample anytime:

```bash
dotnet run --project samples/Ravia.Samples.M2a
```

## 1. Zero-GC Value-Type Row Model (`App.razor.cs`)

Instead of allocating 5,000 heap `string` objects up front or during filtering, `DemoRow` is a `readonly record struct` that filters against a `stackalloc char[48]` buffer:

[!code-csharp[App.razor.cs](../../../../../samples/Ravia.Samples.M2a/App.razor.cs)]

Notice two important patterns:
- **`HandleFilterInput(in UiEvent e)`** reads the committed input via `GetInputText(in e)` and increments `_filterVersion`.
- **`ResetKey="@_filterVersion"`** tells `<Virtualize>` to reset its scroll offset and cached row-height prefix sums whenever the filter changes.

## 2. Declarative View (`App.razor`)

Place `<Virtualize>` **directly inside** `<ScrollView>` so `<Virtualize>` binds to its parent's viewport height and only emits the ~15–20 visible rows (+ `Overscan="4"`):

[!code-razor[App.razor](../../../../../samples/Ravia.Samples.M2a/App.razor)]

:::caution[Important]
Always pass `@key="row.Id"` on the top-level element inside `<Virtualize>` and bind `OnInput="HandleFilterInput(e)"` with the explicit `(e)` parameter when your handler takes `in UiEvent e`.
:::

## 3. Why Scrolling Stays 120 Hz With 5,000 Rows

1. **Fenwick / prefix-sum height tracking:** `<Virtualize>` starts with the estimated `ItemSize="56"` and progressively refines exact row heights from Rust Taffy's `LayoutBox` writeback as variable-height rows (`row.HasNotes`) scroll into view.
2. **Single-pass overlays:** Both `<Tooltip>` and `<Popover>` render via `OverlayPortal` in the same GPU pass—escaping `<ScrollView>`'s clip rect and auto-flipping when near window edges.
3. **Zero heap churn:** `@($"Item #{row.Id:D4} — Ravia GPU Control")` formats directly into `FrameArena`'s unmanaged UTF-8 buffer via `ArenaInterpolatedStringHandler`.

## Next Steps

- [ScrollView](/components/controls/scroll-view/) and [Virtualize](/components/controls/virtualize/)
- [Popover & Tooltip](/components/controls/overlays/)
- [Tutorial: Bounded image gallery & IME search](/tutorials/image-gallery/)
