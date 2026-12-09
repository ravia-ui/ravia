---
title: "Virtualize"
description: "Render tens of thousands of fixed-height or variable-height items at 120 Hz with 0 bytes of GC allocation per scroll frame."
---

`<Virtualize>` windows large collections (`IReadOnlyList<T>`, `List<T>`, arrays, `ReadOnlySpan<T>`) inside a parent `<ScrollView>`, emitting `ElementNode`s **only for the items currently visible in the viewport plus `Overscan`**.

## Example

[!code-razor[VirtualFeedExample.razor](../../../../../snippets/Ravia.Learn.Snippets/VirtualFeedExample.razor)]

[!code-csharp[VirtualFeedExample.razor.cs](../../../../../snippets/Ravia.Learn.Snippets/VirtualFeedExample.razor.cs)]

## Attributes

| Attribute | Type | Default | Description |
|---|---|---|---|
| `Items` *(required)* | `IReadOnlyList<T>` / `List<T>` / `T[]` / `ReadOnlySpan<T>` | — | Source collection indexed directly via `for` loop (zero enumerator boxing!). |
| `Orientation` | `Orientation` (`Vertical`, `Horizontal`) | `Vertical` | Virtualization axis. Use `Orientation="Horizontal"` inside `<ScrollView Direction="Horizontal">` for horizontal filmstrips and photo ribbons (with `GapColumn` & `CompensateOffsetX` support). |
| `ItemSize` | `float` | `40` | Initial estimated item extent (height when vertical, width when horizontal, in logical px). Variable-size items refine automatically from Taffy `LayoutBox` writeback. |
| `Overscan` | `int` | `3` | Extra items rendered before and after the viewport to eliminate blank edges during fast flings. |
| `ResetKey` | `int` / expression | `0` | Changing `ResetKey` (e.g., after filtering or sorting) resets cached item extents cleanly. |
| `Context` | identifier | `context` | Loop variable name exposed inside the child template (e.g., `Context="row"`). |
| `@key` | expression | auto | Optional key for the `<Virtualize>` slot itself. Place `@key="row.Id"` on the top-level item element inside the template! |

## Horizontal Filmstrip Example

```razor
<ScrollView Direction="Horizontal" Class="w-full h-32 gap-2">
    <Virtualize Items="@_photos"
                Orientation="Horizontal"
                ItemSize="88"
                Overscan="4"
                Context="photo">
        <Image Src="@photo.Thumb"
               Class="w-20 h-28 rounded-md"
               Fit="ImageFit.Cover"
               DecodeWidth="164"
               DecodeHeight="232" />
    </Virtualize>
</ScrollView>
```

:::caution[Important]
**Place `<Virtualize>` directly inside `<ScrollView>`** (or inside a single thin `<Row>`/`<Col>` carrying gap styling)—avoid deep non-scroll layout wrappers so `<Virtualize>` reads the enclosing `<ScrollView>`'s exact viewport extent and scroll offset cleanly.
:::

:::tip
Combining `<Virtualize>` with `<Image>` (flat `struct ImageSlot[]` + LIFO visible-first decode queue) keeps rapid scrolling across 1,000+ avatar rows at **0 B GC** on cache hits while prioritizing visible images first.
:::

## Next Steps

- [ScrollView](/components/controls/scroll-view/)
- [Zero-GC authoring guide](/fundamentals/zero-gc-guide/)
- [Tutorial: Searchable 5,000-row virtualized list](/tutorials/interactive-list/)
