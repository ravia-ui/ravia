---
title: "Tailwind Utility Reference"
description: "Complete compile-time Tailwind utility token reference supported by Ravia.Compiler, including spacing, Flexbox, borders, shadows, typography, object-fit, and state variants."
---

`Ravia.Compiler` parses every `Class="..."` string **at compile time** into static C# methods returning a blittable [`Style`](/api/ravia/style/) struct. Unknown tokens fail the build immediately with **`RAV010`** ("Did you mean...?") and malformed arbitrary values fail with **`RAV012`**.

## State Variant Prefixes

Prefix any utility with **`hover:`**, **`focus:`**, or **`active:`** to style interactive states without runtime string parsing:

```razor
<Button Class="bg-accent hover:bg-accent-hover active:bg-accent-pressed focus:ring-2 rounded-md">
    Submit
</Button>
```

Unsupported variant prefixes (such as `dark:` or `md:`) emit **`RAV011`**. For Light/Dark themes, use semantic palette tokens (`bg-app`, `bg-surface`, `text-primary`)—see [Theming & O(1) palette swaps](/styling/theming/).

## Flexbox & Layout

| Category | Supported Tokens |
|---|---|
| **Direction** | `flex-row`, `flex-col`, `flex-row-reverse`, `flex-col-reverse` |
| **Wrap** | `flex-wrap`, `flex-nowrap`, `flex-wrap-reverse` |
| **Flex Grow / Shrink** | `flex-1`, `flex-auto`, `flex-none`, `grow`, `grow-0`, `shrink`, `shrink-0` |
| **Justify Content** | `justify-start`, `justify-end`, `justify-center`, `justify-between`, `justify-around`, `justify-evenly` |
| **Align Items** | `items-stretch`, `items-start`, `items-end`, `items-center` |
| **Position & Inset** | `relative`, `absolute`, `inset-*`, `top-*`, `right-*`, `bottom-*`, `left-*` |
| **Overflow** | `overflow-hidden`, `overflow-visible`, `overflow-scroll`, `overflow-x-*`, `overflow-y-*` |

## Spacing & Sizing

**Scale (`4 px` base):** `0` (0), `px` (1), `0.5` (2), `1` (4), `1.5` (6), `2` (8), `2.5` (10), `3` (12), `3.5` (14), `4` (16), `5` (20), `6` (24), `7` (28), `8` (32), `9` (36), `10` (40), `11` (44), `12` (48), `14` (56), `16` (64), `20` (80), `24` (96), `28` (112), `32` (128), `36` (144), `40` (160), `44` (176), `48` (192), `56` (224), `64` (256), plus arbitrary pixels `[12px]`.

| Category | Supported Tokens |
|---|---|
| **Padding** | `p-*`, `px-*`, `py-*`, `pt-*`, `pr-*`, `pb-*`, `pl-*` |
| **Safe-Area & Keyboard Padding** | `p-safe`, `px-safe`, `py-safe`, `pt-safe`, `pr-safe`, `pb-safe`, `pl-safe`, `pb-keyboard` — compose **additively** with fixed padding (`p-4 pt-safe` = `16 + safe.Top`; `pb-keyboard` uses `max(Bottom, KeyboardBottom)`). State variants (`hover:pt-safe`) are rejected with **`RAV012`**. |
| **Margin** | `m-*`, `mx-*`, `my-*`, `mt-*`, `mr-*`, `mb-*`, `ml-*` |
| **Gap** | `gap-*`, `gap-x-*`, `gap-y-*` |
| **Width / Height** | `w-*`, `h-*`, `min-w-*`, `min-h-*`, `max-w-*`, `max-h-*`, `basis-*` with `auto`, `full`, `1/2`, `1/3`, `2/3`, `1/4`, `3/4`, spacing scale, or arbitrary `[120px]` / `[50%]` |

## Borders, Corners, Shadows & Focus Rings

| Category | Supported Tokens |
|---|---|
| **Border Width** | `border` (1 px), `border-0`, `border-2`, `border-4`, `border-[3px]` |
| **Border Radius** | `rounded-none` (0), `rounded-sm` (4), `rounded` (6), `rounded-md` (8), `rounded-lg` (12), `rounded-xl` (14), `rounded-2xl` (18), `rounded-full` (999), plus directional `rounded-t-*`, `rounded-r-*`, `rounded-b-*`, `rounded-l-*`, `rounded-tl-*`, `rounded-tr-*`, `rounded-br-*`, `rounded-bl-*` |
| **Shadows** | `shadow-none`, `shadow-sm`, `shadow`, `shadow-md`, `shadow-lg`, `shadow-xl` |
| **Focus Rings** | `ring`, `ring-0`, `ring-1`, `ring-2`, `ring-4`, `ring-focus-ring`, `ring-accent` |

## Typography & Image Fit

| Category | Supported Tokens |
|---|---|
| **Font Size** | `text-xs` (12 px), `text-sm` (13 px), `text-base` (14 px), `text-lg` (16 px), `text-xl` (20 px), `text-2xl` (24 px), `text-3xl` (28 px) |
| **Font Weight** | `font-normal` (400), `font-medium` (500), `font-semibold` (600), `font-bold` (700) |
| **Text Wrapping & Ellipsis** | `whitespace-normal`, `whitespace-nowrap`, `text-ellipsis`, `text-clip`, `truncate` (`overflow-hidden whitespace-nowrap text-ellipsis`; propagates to `<Button>` label text) |
| **Image Fit (`<Image>`)** | `object-fill`, `object-cover`, `object-contain`, `object-none` (also supports `hover:object-*` / `focus:object-*`) |

## Colors (Semantic & Literal)

- **Background (`bg-*`):** `bg-app`, `bg-surface`, `bg-surface-elevated`, `bg-surface-hover`, `bg-accent`, `bg-accent-hover`, `bg-accent-pressed`, `bg-accent-muted`, `bg-badge`, `bg-success`, `bg-danger`, `bg-warning`, `bg-selection`, `bg-scrollbar-thumb`, `bg-transparent`.
- **Text (`text-*`):** `text-primary`, `text-secondary`, `text-muted`, `text-accent`, `text-badge`, `text-success`, `text-danger`, `text-warning`.
- **Border (`border-*`):** `border-subtle`, `border-strong`, `border-accent`, `border-badge`, `border-focus-ring`.
- **Literal colors & opacity:** `white`, `black`, or arbitrary hex `[#RGB]`, `[#RRGGBB]`, `[#RRGGBBAA]` with optional `/0`–`/100` opacity (e.g., `bg-[#1E293B]/80`).

:::note
Opacity modifiers (`/N`) apply to literal colors (`white`, `black`, `[#RRGGBB]`), not semantic theme palette indices (`RAV012`).
:::

## Next Steps

- [Theming & O(1) palette swaps](/styling/theming/)
- [Compiler diagnostics (RAV001–RAV020)](/reference/compiler-diagnostics/)
