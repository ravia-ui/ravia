---
title: "Typography, Color Emoji, RichText & SelectionArea"
description: "Bundling custom variable fonts via <RaviaFont>, Tailwind typography utilities with container inheritance, single-pass premultiplied RGBA8 color emoji, inline <RichText>/<Span>, and zero-GC <SelectionArea>."
---

Ravia UI renders custom variable fonts, color emoji, inline attributed `<RichText>` spans, and read-only `<SelectionArea>` highlights inside the single-pass `BatchKind::Primary` GPU pipeline with **0 B** steady-state GC allocation and zero `ElementNode` / `Style` size growth.

## Custom Variable Fonts (`<RaviaFont>`)

Declare `.ttf`, `.otf`, or `.ttc` fonts directly in any app or `dotnet new ravialib` NuGet library `.csproj`:

```xml
<ItemGroup>
  <RaviaFont Include="assets/fonts/Inter-Variable.ttf" Family="Inter" />
  <RaviaFont Include="assets/fonts/PlayfairDisplay-Variable.ttf" Family="Playfair Display" />
</ItemGroup>
```

- `Ravia.Compiler` embeds each font as an assembly resource, emits `[assembly: RaviaFontPackage(...)]` plus compile-time `RaviaFonts` constants, and emits a **consumer-side** `RaviaFontBootstrap.g.cs` `[ModuleInitializer]` that directly references every local and transitive font anchor so `PublishAot=true` never trims font-only NuGet packages (zero reflection).
- Invalid or missing `Family="..."` declarations, unsupported extensions, or duplicate entries fail the build with **`RAV035`**.
- Variable `wght` axes (`100–900`: `font-thin` through `font-black`) compute exact variable-weight glyph advances via `swash` with zero synthetic bolding.

## Typography Utilities & Container Inheritance

All extended typography tokens compile into the zero-GC `NodeExt` side-table and automatically inherit from parent containers (`<SelectionArea>`, `<Col>`, `<Row>`, `<Box>`) onto descendant `<Text>` and `<RichText>` nodes:

| Utility | Effect |
|---|---|
| `font-[Family_Name]`, `font-sans` | Selects a registered `<RaviaFont>` family (`_` maps to spaces) or resets to system sans-serif |
| `font-thin` .. `font-black` | Continuous `100`–`900` font weight (`font-thin`, `extralight`, `light`, `normal`, `medium`, `semibold`, `bold`, `extrabold`, `black`) |
| `italic`, `not-italic` | Enables or clears italic styling |
| `underline`, `no-underline`, `line-through` | Renders pixel-snapped decoration bars per visual line |
| `tabular-nums`, `normal-nums` | Uniform max-digit advance cells (`tnum`) applied pre-wrap |
| `tracking-tighter` .. `tracking-widest`, `tracking-[Npx\|Nem]` | Pre-wrap horizontal letter spacing |
| `text-left` / `text-start`, `text-center`, `text-right` / `text-end` | Per-visual-line horizontal alignment |
| `text-fade` | Unrotated local-space right/bottom alpha fade active only when content overflows |
| `text-scale-none` | Opts out of `ComponentHost.OsTextScale` accessibility scaling |

## Single-Pass Premultiplied `RGBA8` Color Emoji

Color emoji glyphs (`📸`, `✨`, `🚀`) rasterize lazily into a dedicated premultiplied `Rgba8Unorm` shelf atlas (`@group(0) @binding(6)`) inside the same `BatchKind::Primary` draw call:

- Pure ASCII and General Punctuation (`—`, `…`, `•`, `€`) incur **0 B** color-atlas VRAM (keeping a `1×1` placeholder) and **0 ms** OS emoji font load overhead.
- Color emoji alpha respects both `VisualEffect.Opacity` and `text_color.a`.

## Declarative `<RichText>`, `<Span>` & `<SelectionArea>`

[!code-razor[M5a1TypographyExample.ravia](../../../../snippets/Ravia.Learn.Snippets/M5a1TypographyExample.ravia)]

- **`<RichText>` & `<Span>`:** Exact-case `<Span>` is allowed inside `<RichText>` (lowercase `<span>` remains **`RAV001`**; `<Span>` outside `<RichText>` or box-layout utilities like `p-4`/`bg-surface` on `<Span>` report **`RAV036`**). Both method-group `OnClick="@Open"` and `@foreach` captured-key `OnClick="@(() => OnTagClicked(tag))"` compile to zero-GC keyed dispatch with a `4 px` link-vs-drag threshold.
- **`<SelectionArea>` & Opt-Out:** Non-`Focusable` multi-node selection paints native `SelectionHighlight` quads *strictly behind text glyphs* (`0` `taffy` relayouts on drag, `0` extra `ElementNode`s), supports memoized child subtrees, routes `Cmd/Ctrl+A` and `Cmd/Ctrl+C` after focused `<TextInput>`, and skips `<SelectionOptOut>` or `Selectable="false"` subtrees.

## Low-Level `FrameBuilder` & `RaviaFontRegistry` API

[!code-csharp[M5a1TypographySnippets.cs](../../../../snippets/Ravia.Learn.Snippets/M5a1TypographySnippets.cs)]
