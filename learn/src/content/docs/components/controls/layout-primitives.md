---
title: "Layout, Text & Bare Markup"
description: "Arrange GPU Flexbox layouts with Row, Col, Column, Box, Text, Br, HTML-style bare text, and inherited typography."
---

Ravia UI uses **CSS Flexbox** (powered natively by Rust `Taffy`) across six core layout and text primitives.

## Primitives

| Primitive | Default Flex Direction | Purpose |
|---|---|---|
| `<Row>` | `FlexDirection.Row` (horizontal; honors `flex-row-reverse`) | Horizontal stack for toolbars, headers, badges, and inline rows. |
| `<Col>` / `<Column>` | `FlexDirection.Column` (vertical; honors `flex-col-reverse`) | Vertical stack for pages, forms, cards, and lists (`<Column>` is an alias for `<Col>`). |
| `<Box>` | Preserves `Class` direction (default `Row`) | Generic styled container, spacer, or visual card. |
| `<Text>` | Leaf node | Renders shaped, subpixel-snapped UTF-8 text via the GPU glyph atlas. |
| `<Br />` / `<br />` | Inline / block break | Inserts a newline inside text runs or a vertical line-height spacer between sibling elements. |

## HTML-Style Bare Text & Inherited Typography

You do not need to wrap every button label or simple string in `<Text>`. Bare text inside `<Button>`, `<Row>`, `<Col>`, `<Box>`, `<Popover>`, or `<Tooltip>` automatically synthesizes a `<Text>` node that **inherits** `text-*` (font size), `font-*` (weight), and `text-<color>` from its enclosing container:

```razor
<Col Class="p-4 bg-surface text-sm text-primary">
    <Button OnClick="Save" Class="px-3 py-2 bg-accent rounded-md font-semibold">
        Save Changes
    </Button>
</Col>
```

Multi-line bare text normalizes HTML whitespace (collapsing indentation/newlines into single spaces), while explicit `<Br />` or `<br />` forces a line break:

[!code-razor[CounterCard.razor](../../../../../snippets/Ravia.Learn.Snippets/CounterCard.razor)]

:::danger[Warning]
Raw browser HTML tags (`<div>`, `<span>`, `<p>`, `<h1>`, `<table>`) are rejected at compile time with **`RAV001`** and a suggestion for the equivalent Ravia primitive.
:::

## CSS Grid & Monochrome `<Icon>`

Ravia exposes `taffy`'s native CSS Grid layout engine directly through compile-time Tailwind classes (`grid`, `grid-cols-1`–`grid-cols-12`, responsive `grid-auto-fit-xs`–`xl` / `grid-auto-fit-[Npx]`, `col-span-1`–`12`, `col-span-full`, and `row-span-1`–`12`) with zero extra ABI bytes (`Style` remains `212` bytes).

For crisp monochrome vector icons, use `<Icon Name="Search" Class="w-5 h-5 text-accent" />` (56 curated built-in icons in `RaviaIcon`) or supply an arbitrary monochrome SVG path via `<Icon Path="M 4 12 L 20 12" ViewBox="24" StrokeWidth="2" />`. Icons are rasterized into the GPU `R8Unorm` glyph atlas at unscaled layout bounds and tinted in `O(1)` via the active `ThemePalette`.

[!code-razor[M4b1PrimitivesExample.ravia](../../../../../snippets/Ravia.Learn.Snippets/M4b1PrimitivesExample.ravia)]

[!code-csharp[M4b1PrimitivesExample.ravia.cs](../../../../../snippets/Ravia.Learn.Snippets/M4b1PrimitivesExample.ravia.cs)]

## Responsive Height Classes (`ViewportInfo.HeightClass`) & `<LayoutBox>`

Every component receives an auto-cascaded [`ViewportInfo`](/api/ravia/viewportinfo/) via `[CascadingParameter]`:

- **`Viewport.SizeClass`** (`WindowSizeClass`): `Compact` (`< 600 pt`), `Medium` (`600..839 pt`), `Expanded` (`>= 840 pt`).
- **`Viewport.HeightClass`** (`WindowHeightClass`): `Compact` (`< 600 pt`, e.g., phone landscape or short split panes) vs. `Standard` (`>= 600 pt`). Crossing `600 pt` height updates `BreakpointEpoch` bit `7` without breaking subtree memoization during smooth vertical resizes within either band.
- **Custom container thresholds (`<LayoutBox>`):** When a pane needs a custom threshold (for example, showing a beside-photo inspector only when container width `>= 900 pt`), wrap it in `<LayoutBox Context="bounds" Class="w-full h-full">` (always give `<LayoutBox>` explicit outer sizing such as `w-full h-full` or `flex-1` so Pass 0 settles before first present) and branch on `bounds.Width >= 900f`, `bounds.SizeClass`, or `bounds.HeightClass` with `0 B` steady-state GC.

## Next Steps

- [Button](/components/controls/button/)
- [Tailwind utility reference](/styling/tailwind-tokens/)
- [Theming & O(1) palette swaps](/styling/theming/)
