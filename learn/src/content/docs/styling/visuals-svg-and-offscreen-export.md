---
title: "Gradients, Crop, Rotation, SvgImage & Offscreen Export"
description: "Arbitrary float aspect ratios, analytical GPU linear & radial gradients, rotation & reflection flips, focal/zoom <Image> crops, pure-Rust resvg <SvgImage>, and high-DPI RaviaOffscreenRenderer export."
---

Ravia UI renders analytical linear/radial gradients, `<Image>` focal/zoom UV crops, smooth `rotate-*` transitions, sheared/mirrored 2D transforms, and multi-color `<SvgImage>` artwork inside the single-pass `BatchKind::Primary` GPU pipeline with **0 B** steady-state GC allocation and **0** Flexbox relayouts on visual mutations.

## Arbitrary Float `AspectRatio`

In addition to built-in presets (`aspect-square`, `aspect-video`, `aspect-4/3`, `aspect-9/16`, `aspect-auto`), any positive ratio compiles into `NodeExt.CustomAspectRatio`:

- Tailwind tokens: `aspect-[21/9]`, `aspect-[3/2]`, `aspect-[1.618]`
- Runtime override: `StyleOverride.Empty.WithAspectRatio(21f / 9f)` (or `WithAspectRatio(AspectRatioPreset.None)` to clear)

## Analytical Linear & Radial GPU Gradients

2-stop and 3-stop linear and radial gradients evaluate analytically in `primitives.wgsl` (`@group(0) @binding(7)` `FrameExtrasUniform`), interpolate colors in **premultiplied alpha** (eliminating dark fringes when fading to transparent), composite **Porter-Duff source-over** `Style.Background`, and resolve theme tokens live for `O(1)` Light/Dark swaps:

| Utility | Effect |
|---|---|
| `bg-gradient-to-t` .. `bg-gradient-to-tl` | 8 cardinal/diagonal linear directions (`0°`–`315°`) |
| `bg-gradient-[135deg]` / `[0.5rad]` / `[0.25turn]` | Arbitrary CSS linear gradient angle |
| `bg-radial` | Analytical radial gradient (auto farthest-corner radius) |
| `from-*`, `via-*`, `to-*` | Start, optional midpoint, and end `ColorToken` stops (theme or hex, with `/alpha`) |
| `from-10%`, `via-50%`, `to-90%`, `from-[35%]` | Explicit stop positions in `[0%, 100%]` |
| `bg-none` | Clears any base gradient |

## Rotation, Shear & Reflection Flips

Post-layout GPU transforms support arbitrary 2D rotation (`rotate-0`..`180`, `-rotate-*`, `rotate-[15deg]`, `rotate-[0.25turn]`), smooth `transition-transform` rotation interpolation (`ChRotation`), nested non-uniform scale + rotation shear, and negative-scale reflection flips (`-scale-x-100`, `-scale-y-100`, `scale-x-[-1]`) with exact GPU ↔ `HitTester` parity and `0` Flexbox relayouts.

## `<Image>` Focal-Point & Zoom Crop

Pan and zoom inside any `<Image>` or `<SvgImage>` across all four `ImageFit` modes (`Cover`, `Contain`, `Fill`, `None`) with **0** `taffy` relayouts:

```xml
<Image Src="assets/hero.jpg" Class="w-full aspect-[16/9]" Fit="Cover" FocalX="0.7" FocalY="0.25" Zoom="1.8" />
```

Or pass a pre-built `ImageCrop` (`ImageCrop.FromFocal(fx, fy, zoom)`, `ImageCrop.FromAlignment(-1..1, -1..1, zoom)`, or `ImageCrop.FromSourceRect(x, y, w, h)`):

```xml
<Image Src="assets/hero.jpg" Crop="@_crop" />
```

## Multi-Color `<SvgImage>` (`resvg`)

`<SvgImage>` rasterizes full multi-color SVG 1.1/2.0 documents via pure-Rust `resvg` / `usvg` / `tiny-skia` at physical HiDPI pixel dimensions into the bounded GPU `ImageCacheManager` LRU cache (upscaling cleanly while preserving logical `viewBox` natural dimensions):

- Embedded/file/URI asset: `<SvgImage Src="assets/logo.svg" Class="w-24 h-24" />`
- Static inline literal (auto-cached in a `static readonly ImageSource`): `<SvgImage Svg="<svg .../>" Class="w-16 h-16" />`
- Dynamic inline expression (requires explicit `CacheKey` — omitted `CacheKey` fails at compile time with **`RAV004`**): `<SvgImage Svg="@_svg" CacheKey="@_svgKey" Class="w-16 h-16" />`
- Registered `<RaviaFont>` custom fonts are automatically mirrored (zero-copy `Arc` sharing) for SVG `<text>` elements.

## High-DPI Offscreen Export (`RaviaOffscreenRenderer`)

Use `RaviaOffscreenRenderer` (`Ravia.Gpu`) for 300 DPI print/photo-book export, social cards, and thumbnails with isolated `RaviaGpuContext` + `FrameArena`, synchronous zero-placeholder image/SVG staging, and zero-LOH unmanaged PNG/JPEG export:

```csharp
using RaviaOffscreenRenderer offscreen = RaviaOffscreenRenderer.CreateStandalone(
    new OffscreenRenderOptions(width: 2480, height: 3508, dpiScale: 300f / 72f));

ImageHandle hero = offscreen.PreloadImageSync(ImageSource.FromFile("hero.jpg"));
using RaviaEncodedImage png = offscreen.RenderComponentToPng(new PosterPage { Hero = ImageSource.FromHandle(hero) });
png.SaveToFile("poster-300dpi.png");
```

Inside a live windowed app, call `surface.CreateOffscreenRenderer(options)` (`RaviaOffscreenRenderer.CreateShared`) to reuse the window's `Arc`-backed `wgpu::Device` and `wgpu::Queue` without allocating a second GPU device.
