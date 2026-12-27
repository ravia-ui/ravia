---
title: "Theming & O(1) Palette Swaps"
description: "Switch Light, Dark, and custom ThemePalettes in O(1) GPU time without re-running Render or Flexbox layout."
---

Ravia UI achieves instantaneous **Light ↔ Dark** theme switching with **zero relayout and zero C# `Render` invocations**.

## How Semantic Colors Work

When you write `Class="bg-surface border border-subtle text-primary"`, `Ravia.Compiler` emits [`ColorToken.FromTheme`](/api/ravia/colortoken/#fromtheme-themecolorid) indices rather than hardcoded RGBA floats. On the GPU, `primitives.wgsl` looks up each instance's color index in the active `ThemePalette` uniform buffer (`@group(0) @binding(1)`).

Swapping themes updates that single small GPU uniform buffer and replays cached draw batches (`RedrawCached()`).

## Built-In Palettes

Ravia ships two balanced palettes on [`ThemePalettes`](/api/ravia/themepalettes/):

- **`ThemePalettes.Dark`** — Default dark palette.
- **`ThemePalettes.Light`** — Light palette.

In default desktop apps powered by [`ComponentScene<TRoot>`](/api/ravia-host/componentscene-troot/), pressing **`T`** outside a focused `<TextInput>` swaps between `ThemePalettes.Dark` and `ThemePalettes.Light` in `O(1)` time.

## Customizing a `ThemePalette`

Create a custom palette by cloning a built-in palette and overriding individual [`ThemeColorId`](/api/ravia/themecolorid/) slots, then pass it to `ComponentScene<T>`'s constructor or [`FrameLoopController.SwapThemePalette`](/api/ravia-host/frameloopcontroller/#swapthemepalette-in-themepalette):

```csharp
ThemePalette brand = ThemePalettes.Dark;
brand[ThemeColorId.Accent] = RgbaColor.FromHex(0x6366F1FF);
brand[ThemeColorId.AccentHover] = RgbaColor.FromHex(0x818CF8FF);

var scene = new ComponentScene<App>(new App(), initialPalette: brand);
```

## Context-Aware `badge` Shorthand

In Tailwind classes, `badge` resolves automatically to the right semantic slot for its channel:
- `bg-badge` → `ThemeColorId.BadgeBackground`
- `border-badge` → `ThemeColorId.BadgeBorder`
- `text-badge` → `ThemeColorId.BadgeText`

## Design Systems & Non-Color `@theme` Tokens

Beyond `O(1)` Light/Dark color swaps, you can define compile-time non-color `@theme` tokens (`--spacing-*`, `--radius-*`, `--font-size-*`) in `ravia.theme.css` and switch entire visual design systems (`Default`, `Glass`, `Compact`) at runtime via `Styles/*.ravia.css` and `IAppearanceService` without remounting or losing focus. See [Global Styling & Design Systems](/styling/global-styling-and-design-systems/).

## Next Steps

- [Global Styling & Design Systems](/styling/global-styling-and-design-systems/)
- [Tailwind utility reference](/styling/tailwind-tokens/)
- [Architecture & Rendering Pipeline](/overview/architecture/)
