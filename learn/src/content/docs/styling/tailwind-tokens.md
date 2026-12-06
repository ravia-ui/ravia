---
title: "Tailwind Utility Reference"
description: "Complete compile-time Tailwind utility token reference supported by Ravia.Compiler, including spacing, Flexbox, borders, shadows, typography, object-fit, and state variants."
---

`Ravia.Compiler` parses every `Class="..."` string **at compile time** into static C# methods returning a blittable [`Style`](/api/ravia/style/) struct. Unknown tokens fail the build immediately with **`RAV010`** ("Did you mean...?") and malformed arbitrary values fail with **`RAV012`**.

## Responsive & Interactive Variant Prefixes

Prefix any utility with an optional responsive width breakpoint (**`sm:`** `≥ 640 pt`, **`md:`** `≥ 768 pt`, **`lg:`** `≥ 1024 pt`, **`xl:`** `≥ 1280 pt`) and/or an interactive state (**`hover:`**, **`focus:`**, **`active:`**) in `[breakpoint]?:[state]?:utility` order:

```razor
<Button Class="hidden md:flex bg-accent hover:bg-accent-hover md:hover:bg-accent-pressed active:bg-accent-pressed focus:ring-2 rounded-md">
    Submit
</Button>
```

- **Multiple ternaries in `Class="..."`:** Interleave any number of `@(cond ? "tokens" : "other")` branches with static tokens (`O(N)` linear codegen, `0 B` GC).
- **Dynamic `Style="@expr"` escape hatch:** Pass a runtime [`StyleOverride`](/api/ravia/styleoverride/) (partial merge via fluent `StyleOverride.Empty.WithWidth(...)`) or full [`Style`](/api/ravia/style/) on any primitive or custom component. `Style="@expr"` applies **after** `Class` + responsive deltas and **before** `hover:`/`focus:`/`active:`.
- Unsupported prefixes (`dark:`, `2xl:`, or reversed `hover:md:`) emit **`RAV011`**. For Light/Dark themes, use semantic palette tokens (`bg-app`, `bg-surface`, `text-primary`)—see [Theming & O(1) palette swaps](/styling/theming/).

## Flexbox & Layout

| Category | Supported Tokens |
|---|---|
| **Display Visibility** | `hidden` (`StyleFlags.DisplayNone` — zero layout, paint, hit-test, focus, a11y), `flex`, `block` (clears `DisplayNone` without mutating `Direction`) |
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
| **GPU Opacity & Transforms** | `opacity-0`–`opacity-100`, `opacity-[0.35]`, `scale-*` / `scale-x-*` / `scale-y-*` / `scale-[1.03]`, `translate-x-*` / `translate-y-*` / `-translate-x-*` / `-translate-y-*`, `origin-center` / `origin-top-left` / … (0 Flexbox relayouts; supported in base, `sm:`–`xl:`, `hover:`/`focus:`/`active:`, and custom component `StyleOverride`) |
| **Transitions & Presets** | `transition`, `transition-none`, `transition-all`, `transition-colors`, `transition-opacity`, `transition-shadow`, `transition-transform`, `transition-layout`, `duration-0`–`duration-1000`, `duration-[250ms]`, `ease-linear` / `ease-in` / `ease-out` / `ease-in-out` / `ease-spring`, `animate-none` / `animate-spin` / `animate-pulse` / `animate-bounce` / `animate-ping` (base & conditional ternaries only) |

## Colors (Semantic & Literal)

- **Background (`bg-*`):** `bg-app`, `bg-surface`, `bg-surface-elevated`, `bg-surface-hover`, `bg-accent`, `bg-accent-hover`, `bg-accent-pressed`, `bg-accent-muted`, `bg-badge`, `bg-success`, `bg-danger`, `bg-warning`, `bg-selection`, `bg-scrollbar-thumb`, `bg-transparent`.
- **Text (`text-*`):** `text-primary`, `text-secondary`, `text-muted`, `text-accent`, `text-badge`, `text-success`, `text-danger`, `text-warning`.
- **Border (`border-*`):** `border-subtle`, `border-strong`, `border-accent`, `border-badge`, `border-focus-ring`.
- **Literal colors & opacity:** `white`, `black`, or arbitrary hex `[#RGB]`, `[#RRGGBB]`, `[#RRGGBBAA]` with optional `/0`–`/100` opacity (e.g., `bg-[#1E293B]/80`).

:::note
Opacity modifiers (`/N`) apply to literal colors (`white`, `black`, `[#RRGGBB]`), not semantic theme palette indices (`RAV012`).
:::

## CSS Grid & SDF Ripple Tokens

| Category | Tokens | Notes |
| --- | --- | --- |
| Grid container | `grid`, `grid-cols-1`…`grid-cols-12` | Fixed equal-width tracks (`repeat(N, 1fr)`); `flex`/`block` restores Flexbox cleanly. |
| Responsive auto-fit grid | `grid-auto-fit-xs` (`120px`), `sm` (`160px`), `md` (`220px`), `lg` (`280px`), `xl` (`340px`), `grid-auto-fit-[Npx]` | `repeat(auto-fit, minmax(minPx, 1fr))` (`1..4096` px). |
| Grid item spans | `col-span-1`…`col-span-12`, `col-span-full`, `row-span-1`…`row-span-12` | `flex-1` / `basis-*` clears grid spans cleanly. |
| GPU SDF tap ripple | `ripple`, `ripple-accent`, `ripple-none` | Base or conditional ternary only (`RAV012` under variant prefixes; `RAV029` on custom components). |

## Next Steps

- [Theming & O(1) palette swaps](/styling/theming/)
- [Animations & transitions](/styling/animations/)
- [Compiler diagnostics (RAV001–RAV029)](/reference/compiler-diagnostics/)
