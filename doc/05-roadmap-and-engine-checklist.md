# 05 — Execution Roadmap & Engine Design Checklist

This document captures the concrete **M0 -> M3 implementation order**, the **Day-1 backend decision**, and **five essential UI-engine details** to build in from the very beginning so Ravia hits both Blazor-level developer ergonomics and ~35–45 MB / 120 Hz native quality.

---

## 1. Day-1 Decision Before Coding Starts: Backend Path A vs. Path B

Before scaffolding the solution in Milestone 0, lock one of the two internal GPU/layout backend strategies (detailed in [02 — Core Architecture](./02-architecture-and-rendering.md#6-two-practical-engineering-paths-to-build-the-core)):

* **Path A — Hybrid C# NativeAOT + Thin Rust Staticlib (`ravia_native`: `wgpu` + `taffy` + glyph atlas):**
  * *Pros:* Fastest route to a rock-solid cross-platform prototype across Metal, D3D12, Vulkan, iOS, and Android using battle-tested Rust crates over a shared-memory `FrameArena` C ABI (`[LibraryImport]`). Lets C# effort go 100% into the Roslyn `.razor` Source Generator and component experience.
  * *Cons:* Requires both `.NET SDK` and `cargo` when building Ravia's native backend from source (end users consuming NuGet packages only need `.NET SDK`, as prebuilt native staticlibs pack inside NuGet `runtimes/`).
* **Path B — 100% Pure C# NativeAOT (`wgpu-native` C binaries + C# `Span<T>` Flexbox port + OS font shapers):**
  * *Pros:* Single-language contributor repo; easier C#-only debugging across the entire stack.
  * *Cons:* Requires porting ~4,000 lines of Flexbox/Grid math (`taffy`) and glyph-atlas packing into C# up front during M0.

*(Either path exposes the exact same `ref struct FrameBuilder` API to `.razor` components.)*

---

## 2. Ordered Milestone Roadmap (`M0` -> `M3`)

### Milestone 0 (`M0`) — The "35 MB / 120 Hz" Walking Skeleton
Prove the memory, startup, and rendering thesis end-to-end before writing the `.razor` parser:
* Open a native desktop window (< 30 ms cold start) with a Metal / D3D12 / Vulkan (`wgpu`) swapchain.
* Allocate the 4 MB unmanaged Ping-Pong `FrameArena` (`ArenaA` / `ArenaB`).
* Hand-write a 20-node C# `FrameBuilder` tree, compute Flexbox layout, and render **analytic SDF rounded rects, borders, analytic SDF drop shadows, and OS-shaped atlas text** in one GPU pass.
* **Exit Gate:** Compiles cleanly with `PublishAot=true` + `System.GC.ConserveMemory=9`, sits **under 35 MB resident RAM**, idles at **0.0% CPU**, scrolls/resizes smoothly at **120 Hz**, and passes an automated test asserting **`0` bytes allocated on the GC heap per frame**.
* **Post-M0 Action Item (Do Not Forget!):** Immediately upon `M0` passing, **claim the `Ravia` package name on NuGet.org** (publish `0.0.1-alpha` and request NuGet `Ravia.*` package ID prefix reservation) alongside the GitHub organization (`ravia-ui`), as clean 5-letter NuGet names go fast!

### Milestone 1 (`M1`) — Roslyn `.razor` Source Generator & Reactive Core
* Build `Ravia.Compiler` (Roslyn Incremental Source Generator):
  * Parse `.razor` component trees + `@code` blocks into zero-allocation `Render(ref FrameBuilder, ComponentId)` methods.
  * Compile Tailwind-style Flexbox/visual utility classes into bit-packed `readonly struct Style` constants with compile-time diagnostics for invalid tokens or raw HTML tags.
  * Wire `[InterpolatedStringHandler]` UTF-8 arena text formatting and `static` callback function pointers.
* Implement `ComponentId` dirty-flag invalidation, unchanged subtree arena-slice reuse, pointer hit-testing (hover, press, capture, scroll wheel), keyboard focus traversal, and **`Debug` Hot Reload**.

### Milestone 2 (`M2`) — Core Control Suite, Mobile Hosts & `Ravia.Bridge`
* Core controls: `<Row>`, `<Col>`, `<Box>`, `<Text>`, `<Button>`, `<ScrollView>`, `<Virtualize>`, `<Popover>`/`<Tooltip>`, `<Image>`, and `<TextInput>` (desktop caret/selection + mobile single pooled native `UITextField`/`EditText` overlay for IME/autocorrect/autofill).
* Bare `net11.0-ios` (`CAMetalLayer`) and `net11.0-android` (`SurfaceView`) hosts with platform-matched scroll physics (Apple rubber-band spring / Android fling), Dynamic Island & keyboard safe-area insets, and on-demand VoiceOver/TalkBack accessibility tree generation.
* `Ravia.Bridge` interfaces (`IFileDialog`, `ISecureStore`, `IClipboard`, `IShare`, `IHaptics`, `INotifications`, desktop `ITrayIcon` / `IMenuBar`) backed by standalone `Microsoft.Maui.Essentials` on mobile and `[LibraryImport]` OS APIs on desktop.

### Milestone 3 (`M3`) — `<GpuViewport>` Rich Media, Maps & Phase-2 Web
* Public `IGpuViewport` / `<GpuViewport>` offscreen `wgpu` texture & custom render-pass API.
* `Ravia.Video`: Zero-copy hardware YUV (`NV12`/`P010`) decoding -> `wgpu` texture import + 10-line WGSL YUV shader, plus `<NativeHost>` underlay fallback for Widevine/FairPlay/PlayReady DRM.
* `Ravia.MapLibre`: Single-codebase cross-platform vector maps wrapping `MapLibre Native` (`wgpu`) + 120 Hz GPU-projected `.razor` `<MapMarker>` overlays.
* Phase-2 Web evaluation & rollout: `Ravia.Web` (Blazor WASM `[JSImport]` + Tailwind + `MapLibre GL JS`) and/or `Ravia.WebGpu` (`<canvas>` WebGPU workspace target).

---

## 3. Five Critical Engine Details Not to Overlook in `M0` / `M1`

### 1. Instant `.razor` Hot Reload in `Debug` vs. NativeAOT in `Release`
Waiting 15–40 seconds for whole-program `PublishAot=true` linking on every UI tweak would destroy creative flow. Because Ravia code is reflection-free, the **exact same C# source** runs on CoreCLR JIT in `Debug` (with sub-200 ms stateful Hot Reload) and compiles to NativeAOT machine code in `Release`:

* **The Sub-200 ms `Debug` Loop (`F5` / `dotnet watch`, Desktop & Mobile USB/Wi-Fi):**
  1. `Ravia.Compiler` implements Roslyn's **`IIncrementalGenerator`**, regenerating *only* the edited `.razor.g.cs` file in ~5 ms.
  2. Roslyn Edit-and-Continue emits a tiny in-memory IL delta without restarting the process, GPU swapchain, or live component fields.
  3. CoreCLR (and .NET's mobile Hot Reload agent on iOS/Android) automatically invokes:
     ```csharp
     [assembly: System.Reflection.Metadata.MetadataUpdateHandler(typeof(RaviaHotReloadHandler))]
     ```
  4. `RaviaHotReloadHandler.UpdateApplication(Type[]? updatedTypes)` marks only mounted instances of `updatedTypes` dirty and wakes the event loop for 1 vsync frame—redrawing updated styles/layout while preserving live C# state (`_count`, scroll offsets, open modals, active `<Video>`/`<MapView>`).
* **Three Mandatory `Ravia.Compiler` Rules So Hot Reload Never Breaks:**
  1. **Emit `static` Style Methods, Never `static readonly` Style Fields:** .NET Hot Reload does *not* re-run `static readonly` field initializers—meaning `static readonly Style Row_01 = new(...)` would silently ignore style edits until app restart! Emit pure methods (`private static Style Style_Row_01() => new(...)`) instead: method bodies hot-reload 100% of the time in `Debug`, and RyuJIT/LLVM constant-folds and inlines them to identical zero-cost constants under `Release` `PublishAot=true`.
  2. **Emit Explicit `DispatchEvent(int slotId)` Switches Instead of Anonymous Closures:** Adding or reordering C# lambdas renumbers compiler-generated `<>c__DisplayClass` closure types, triggering *"Rude Edit: Restart Required"* errors. Emitting an integer-indexed `switch` dispatcher per component keeps `OnClick`/event edits 100% rude-edit-free *and* zero-allocation.
  3. **Keep AOT & Trim Analyzers Active in `Debug` Builds:** Always set `<EnableAotAnalyzer>true</EnableAotAnalyzer>`, `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`, and `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` in `Debug` as well as `Release` so any accidental reflection call shows an immediate IDE compile error during `Debug` coding rather than failing late during `Release` AOT publish.

### 2. Bounded Async Image Decoding & LRU Texture Cache (Protecting the 40 MB Budget)
Images are the #1 silent memory killer in UI apps: GPUs cannot sample JPEG/PNG bytes directly, so a single 500 KB `4032 × 3024` phone photo expands to **`48.7 MB` of uncompressed RGBA8 pixels** (`15` unscaled thumbnails = **730 MB**!). Worse, allocating `byte[]` buffers >= 85 KB in C# hits the **.NET Large Object Heap (LOH)**, fragmenting managed RAM permanently.

Ravia's `<Image Src="..." />` pipeline prevents both traps via four stages:

1. **Subsample *During* Decode (Matched to Flexbox Physical Size):**
   * Because Flexbox runs first, Ravia knows the target physical box (`layoutWidth * dpiScale`, e.g., `192 × 192 px` for a `w-24 h-24` avatar on `2x` Retina).
   * Platform/SIMD decoders (`CGImageSource` on Apple, `WIC` on Windows, `BitmapFactory.inSampleSize` on Android, or `libjpeg-turbo` / `zune-jpeg`) perform **DCT subsampling during decode**, never allocating the full `4032 × 3024` buffer—shrinking that thumbnail from **48.7 MB -> 147 KB** (~330x smaller) and decoding ~8x faster.
   * Requested dimensions are snapped to step buckets (`128`, `256`, `512`, `1024`, `2048`) so smooth window resizing does not thrash the cache.
2. **Unmanaged Staging Ring Buffer (Zero .NET GC / LOH Pressure):**
   * Background decode workers never `new byte[]` on the managed heap; they decode directly into reusable unmanaged `NativeMemory` staging slabs, submit to the `wgpu` upload queue, and recycle the slab immediately (**0 bytes** on the GC heap or LOH across thousands of scrolled photos).
3. **Two-Tier GPU Storage (Shared Shelf Atlas vs. Standalone Textures):**
   * **Small images (`<= 256 × 256 px` — avatars, thumbnails, icons, badges):** Sub-allocated inside a shared **`2048 × 2048` Dynamic Shelf Texture Atlas (16 MB fixed)** holding ~1,000 thumbnails at once—preserving single-draw-call GPU instancing across complex list rows.
   * **Large images (`> 256 × 256 px` — hero banners, full-screen lightboxes):** Uploaded as standalone GPU textures tracked individually by exact byte footprint.
4. **Frame-Pinned Byte-Capped LRU & Mobile Background Purge:**
   * Enforce a strict configurable byte cap (`MaxImageCacheBytes`, e.g., **24 MB default on mobile, 48 MB on desktop**).
   * Each entry tracks `LastUsedFrameId`: textures referenced in the *current* `FrameArena` are pinned for that frame, while older offscreen entries (`LastUsedFrameId < currentFrame`) are evicted in `O(1)` whenever `UsedBytes + NewBytes > MaxImageCacheBytes`.
   * **Mobile OS Background Hook (`DidEnterBackground` / `OnTrimMemory`):** Immediately purge 100% of offscreen cached textures when backgrounded on iOS/Android—dropping resident RAM back to ~25–30 MB in milliseconds so OS memory killers spare the app, then lazily re-decoding visible items from disk cache on resume.
   * **Static Bundled Assets:** Support build-time GPU block compression (**`ASTC`** on mobile, **`BC7`** on desktop) so packaged illustrations remain **4x–8x smaller directly in VRAM** without RGBA8 expansion.

### 3. `O(1)` Palette-Indexed Theme Tokens (Zero-Relayout Light/Dark Mode)
* Compile semantic utility classes (`bg-surface`, `text-primary`, `border-subtle`, `bg-accent`) into compact **`ThemeColorId` indices** rather than hardcoded RGBA floats inside `ElementNode`.
* Upload the active `ThemePalette` (64–128 RGBA colors = < 2 KB) as a tiny GPU uniform buffer. Toggling Light <-> Dark mode or user accent themes swaps that single uniform buffer and redraws in **1 frame with zero Flexbox re-layout or component re-evaluation**.

### 4. HiDPI Fractional Scaling & Physical Pixel Snapping
While `2x` Retina multiplies integer coordinates cleanly, fractional scales (`125%`, `150%`, `175%` on Windows laptops; `2.625x` / `2.75x` on Android) cause blurry `1px` borders, soft text, and 1-pixel background seams between adjacent panels unless four exact rules are enforced:

1. **Snap Global Edges, Never Widths (Zero 1px Seams):**
   * Rounding `x` and `width` independently causes adjacent Flexbox items to drift apart by 1 physical pixel (`round(1.25) + round(126.25) = 127` vs. `round(127.5) = 128`).
   * Always snap global edges first, then derive size:
     ```csharp
     float physLeft  = MathF.Round(logicalX * scale);
     float physRight = MathF.Round((logicalX + logicalWidth) * scale);
     float physWidth = physRight - physLeft;
     ```
     Shared logical edges pass through the identical `MathF.Round(edge * scale)` evaluation, guaranteeing zero gaps or overlaps at any fractional scale.
2. **Hairline Border Clamping (+ Active Animation Override):**
   * Snap `<= 1px` logical borders via `MathF.Max(1f, MathF.Round(logicalBorder * scale))` aligned inside snapped integer quad edges so hairlines never smear across two pixel columns.
   * *Motion exception:* Temporarily disable integer edge-snapping on nodes with an active `translate` or `scale` animation so slow 120 Hz motion glides smoothly without 1px stair-stepping, re-snapping as soon as the animation settles.
3. **Physical-Size Glyph Shaping + 4 Horizontal Subpixel Bins:**
   * Never rasterize fonts at `1x` and scale textured quads on the GPU. Key the Glyph Atlas by `(FontId, PhysicalPixelSize = fontSize * scale, SubpixelPhaseX)` so OS shapers (DirectWrite / CoreText / HarfBuzz) rasterize vector outlines at exact physical pixel sizes.
   * Snap glyph vertical baselines (`Y`) to integer physical pixels for crisp horizontal stems, while quantizing horizontal `X` offsets into **4 subpixel phase bins (`0.0`, `0.25`, `0.5`, `0.75` px)** for natural kerning at small sizes.
4. **Per-Window Live `DpiScale` (Multi-Monitor Dragging):**
   * Store `DpiScale` per `Window` instance, never as a process global. On `WM_DPICHANGED` (Windows) or `windowDidChangeBackingProperties` (macOS), resize the `wgpu` swapchain, update `window.DpiScale`, and trigger one dirty frame—while the shared Glyph Atlas retains cached glyphs across active monitor scales simultaneously.

### 5. Arena-Backed Spring & Transition Animations (0 GC Timers)
* Never use `System.Threading.Timer` or `async Task.Delay` loops for UI animations.
* Maintain a flat, pre-allocated `AnimationSlot[]` table stepped strictly by vsync `deltaTime` (supporting interruptible velocity-preserving springs and cubic beziers). While at least one slot is active, request the next vsync frame; the instant the last spring settles within epsilon, stop requesting frames so idle CPU returns to **0.0%**.
