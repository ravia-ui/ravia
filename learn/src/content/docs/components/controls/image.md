---
title: "Image & GPU Texture Cache"
description: "Render local, in-memory, and HTTP(S) PNG/JPEG/WebP images with ImageSource cache keys, object-fit modes, 2-tier bounded GPU caching, and TrimImageCache."
---

`<Image>` renders raster images (**PNG**, **JPEG**, **WebP**) asynchronously with **zero LOH managed allocations**, **0 B GC on steady-state cache hits and `<Virtualize>` scrolling**, rounded-corner SDF clipping with anti-aliased borders painted cleanly over photo edges, and a strict byte-capped 2-tier GPU cache.

## Quick Example (All Four Source Modes)

[!code-razor[ImageExamples.razor](../../../../../snippets/Ravia.Learn.Snippets/ImageExamples.razor)]

[!code-csharp[ImageExamples.razor.cs](../../../../../snippets/Ravia.Learn.Snippets/ImageExamples.razor.cs)]

## Embedding Project Images (`<RaviaAsset>`)

To bundle images directly inside your assembly / single-file NativeAOT executable (for example, `assets/images/testimg.jpg`), declare a `<RaviaAsset>` item group in your `.csproj`:

```xml
<ItemGroup>
  <RaviaAsset Include="assets/images/**" />
</ItemGroup>
```

Then reference the image directly by its project-relative path in `.ravia` (or `.razor`):

```razor
<Image Src="assets/images/testimg.jpg" Class="w-40 h-32 rounded-lg object-cover" />
```

What happens automatically at build time and runtime:

1. **MSBuild embedding:** `Ravia.Compiler.props` turns every `<RaviaAsset>` into an `<EmbeddedResource>` with a normalized forward-slash logical name (`assets/images/testimg.jpg`).
2. **Compile-time validation (`RAV021`):** `Ravia.Compiler` verifies every bare relative `Src="..."` (and explicit `asset://...`) literal against your `<RaviaAsset>` manifest—catching typos at compile time with *"did you mean '...'?"* suggestions and emitting a direct `ImageSource.FromEmbedded(typeof(MyComponent).Assembly, "assets/images/testimg.jpg")` call (works in apps and Razor Class Libraries alike).
3. **Zero-copy off-thread decode:** On the decode worker thread, `ImageCacheManager` reads the `UnmanagedMemoryStream` straight out of the binary's mapped resource section (**0 bytes copied, 0 B managed LOH**) and renders at **0 B GC** on steady-state frames.
4. **External files alongside `<RaviaAsset>`:** Prefix with `file://` (e.g., `Src="file://photos/local.jpg"`) or use an absolute path (`/tmp/photo.png`) to load from the filesystem instead of embedded resources. Relative filesystem paths resolve against the working directory first, then `AppContext.BaseDirectory`.

## Understanding `ImageSource` (Embedded, File, Memory Cache Keys, & HTTP(S))

[`ImageSource`](/api/ravia/imagesource/) is a non-boxing `readonly struct` supporting four origin kinds:

| Source Kind | How to construct | What `Location` means |
|---|---|---|
| **Embedded project asset** (`ImageSourceKind.Embedded`) | `<RaviaAsset Include="assets/**" />` + `Src="assets/images/testimg.jpg"` (or `ImageSource.FromEmbedded(typeof(App).Assembly, "assets/images/testimg.jpg")`) | Normalized forward-slash resource logical name read zero-copy from the owning assembly's embedded `UnmanagedMemoryStream`. |
| **Local file** (`ImageSourceKind.File`) | `Src="file://photos/logo.png"`, `Src="/abs/logo.png"`, or `ImageSource.FromFile(path)` | Filesystem path (resolved against CWD then `AppContext.BaseDirectory`) streamed in 16 KiB chunks straight into unmanaged `NativeMemory` (`UnmanagedByteBuffer`). For dynamic embedded asset paths in C#, use `ImageSource.FromEmbedded(typeof(App).Assembly, path)`. |
| **In-memory / procedural bytes** (`ImageSourceKind.Memory`) | `ImageSource.FromBytes(cacheKey, compressedBytes)` | An **arbitrary, caller-chosen cache key string** (e.g., `"app://icons/badge"` or `"ravia://m2a2/hero"`). It is **not** a URL protocol—`ImageCacheManager` uses it as an `O(1)` lookup key `(Kind, Assembly, Location, BucketPx)` so frames never re-hash raw PNG bytes. |
| **Remote HTTP(S)** (`ImageSourceKind.Uri`) | `Src="https://example.com/photo.jpg"` or `ImageSource.FromUri(url)` | Remote URL streamed via [`HttpImageFetcher`](/api/ravia-host/httpimagefetcher/) into a bounded `64 MiB` SHA-256 `ImageDiskCache` and unmanaged `NativeMemory`. |

:::caution[Important]
**HTTP(S) fetching is opt-in.** To enable `http://` and `https://` `<Image>` URLs, pass `ImageFetcherFactory: HttpImageFetcher.CreateDefault` (or your own [`IImageFetcher`](/api/ravia/iimagefetcher/)) in [`WindowOptions`](/api/ravia-host/windowoptions/). Leaving it `null` lets NativeAOT trim HTTP/TLS code out of local-only apps so they stay under `< 35 MiB` idle RAM.
:::

[!code-csharp[Program.cs](../../../../../snippets/Ravia.Learn.Snippets/ProgramSnippets.cs#HttpImageOptions)]

## Attributes & Events

| Attribute | Type | Default | Description |
|---|---|---|---|
| `Src` *(required)* | `ImageSource` or `string` | — | File path literal, `http(s)://` URL literal, or `@_source` expression (`ImageSource`). |
| `Fit` | `ImageFit` (`Fill`, `Cover`, `Contain`, `None`) | `Fill` (or `Class` `object-*`) | Controls aspect-ratio fitting. Overrides `object-fill` / `object-cover` / `object-contain` / `object-none` in `Class`. |
| `DecodeWidth` | `int` (`1..16384`) | unconstrained | Optional physical-pixel width decode ceiling (also supported on `<SvgImage>`). Clamped to `min(layoutPhysicalPx, DecodeWidth)` and never upscales raster images. |
| `DecodeHeight` | `int` (`1..16384`) | unconstrained | Optional physical-pixel height decode ceiling (also supported on `<SvgImage>`). Clamped to `min(layoutPhysicalPx, DecodeHeight)` and never upscales raster images. |
| `MaxDecodeEdge` | `int` (`1..16384`) | unconstrained | Optional physical-pixel longest-edge decode ceiling (also supported on `<SvgImage>`), ideal for capping large background washes (e.g., `MaxDecodeEdge="1024"`). |
| `Placeholder` | `bg-*` token or `@ColorToken` | transparent | Background color shown **only while loading or errored**; once `Ready`, `Class="bg-*"` applies. |
| `Gapless` | `bool` | `false` | When `true`, keeps painting the previously decoded GPU texture while a newly assigned `Src` decodes asynchronously (preventing blank-frame flicker during photo scrubbing or crossfades) and clears cleanly on `Failed`. |
| `Alt` | `string` | `""` | Accessible description preserved for platform accessibility bridges. |
| `@key` | `int` / `uint` / `string` | auto | Stable identity key (required inside `<Virtualize>` / loops). |
| `Class` | `string` | — | Tailwind utilities including `object-fill`, `object-cover`, `object-contain`, `object-none`, `hover:object-*`, `rounded-*`, and `border`. |
| `OnLoad` | Method name | — | Fires on the UI thread when decoded and staged (also fires on cache-hit mounts or `Src` switches). |
| `OnError` | Method name | — | Fires on the UI thread if fetch or decode fails (or exceeds decompression-bomb guardrails). |

`<Image>` is a **leaf control**—adding child elements triggers compile-time error **`RAV003`**.

## How the 2-Tier Bounded GPU Cache Works

1. **Quantized target buckets & decode ceilings:** Physical display sizes quantize to stable power-of-two buckets (`128`, `256`, `512`, `1024`, `2048 px`) so live window resizing and springs never thrash the cache. Explicit `DecodeWidth`, `DecodeHeight`, and `MaxDecodeEdge` ceilings clamp the decode request to `min(layoutPhysicalPx, cap)` (preserving natural aspect ratios and layout dimensions while keeping VRAM tightly bounded).
2. **Off-thread stateless decode:** `ravia_image_decode_fit` runs concurrently on a LIFO visible-first worker pool (using Apple `CGImageSource` subsampled thumbnails on macOS/iOS with exact post-decode clamping and pure Rust `png`/`zune-jpeg`/`image-webp`/`resvg` fallback) and rejects decompression bombs (`> 16,384 px` or `> 128 MiB` RGBA8).
3. **Tier 1 — Adaptive `1024×1024 → 2048×2048` Shelf Atlas (`<= 256 px`):** Stays a `1×1` (`4 B`) placeholder until the first small image uploads, starts at `1024×1024` (`4 MiB`), and grows in place to `2048×2048` (`16 MiB`) only when overflowing within budget. Tiles upload with `1 px` edge-replicated gutters and half-texel-inset UVs (zero bilinear fringes) and batch into the **single UI draw call**.
4. **Tier 2 — Standalone Texture Pool (`> 256 px`):** Hero banners and large photos get dedicated `wgpu::Texture`s swapped via `@group(1)` inside the same `wgpu::RenderPass` while preserving painter's order with `<Popover>`/`<Tooltip>` overlays.
5. **Frame-pinned LRU & `TrimImageCache`:** Every frame pre-pins all visible handles before uploading new textures, evicting stale textures (and reclaiming an idle `16 MiB` shelf atlas when needed) to stay within `WindowOptions.MaxImageCacheBytes` (default `48 MiB`). Call `TrimImageCache(aggressive: false)` from any component to evict off-screen images, or `TrimImageCache(aggressive: true)` (e.g., on memory pressure) to drop GPU image bytes to `0 B`—visible images re-stage seamlessly on the next render.

## Next Steps

- [Tutorial: Bounded image gallery & IME search](/tutorials/image-gallery/)
- [Tailwind utility reference](/styling/tailwind-tokens/)
- [`ImageSource`](/api/ravia/imagesource/) and [`ImageCacheManager`](/api/ravia/imagecachemanager/) API Reference
