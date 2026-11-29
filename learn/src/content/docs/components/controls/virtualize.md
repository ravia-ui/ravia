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
| `ItemSize` | `float` | `48f` | Initial estimated height (logical px) for unmeasured items. Variable-height rows refine automatically from Taffy `LayoutBox` writeback. |
| `Overscan` | `int` | `3` | Extra items rendered above and below the viewport to eliminate blank edges during fast flings. |
| `ResetKey` | `int` / expression | `0` | Changing `ResetKey` (e.g., after filtering or sorting) resets cached item heights and scroll position cleanly. |
| `Context` | identifier | `context` | Loop variable name exposed inside the child template (e.g., `Context="row"`). |
| `@key` | expression | auto | Optional key for the `<Virtualize>` slot itself. Place `@key="row.Id"` on the top-level row element inside the template! |

:::caution[Important]
**Place `<Virtualize>` directly inside `<ScrollView>`**—do not wrap `<Virtualize>` in an intermediate `<Col>`. Direct nesting lets `<Virtualize>` read the parent `<ScrollView>`'s exact viewport height and scroll offset so it only renders visible rows instead of the entire list.
:::

:::tip
Combining `<Virtualize>` with `<Image>` (flat `struct ImageSlot[]` + LIFO visible-first decode queue) keeps rapid scrolling across 1,000+ avatar rows at **0 B GC** on cache hits while prioritizing visible images first.
:::

## Next Steps

- [ScrollView](/components/controls/scroll-view/)
- [Zero-GC authoring guide](/fundamentals/zero-gc-guide/)
- [Tutorial: Searchable 5,000-row virtualized list](/tutorials/interactive-list/)
