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

## Next Steps

- [Button](/components/controls/button/)
- [Tailwind utility reference](/styling/tailwind-tokens/)
- [Theming & O(1) palette swaps](/styling/theming/)
