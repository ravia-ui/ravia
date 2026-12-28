# 02 — Core Architecture: Razor Compiler, Frame Arena & Direct GPU

## Canonical Ravia architecture

This is the logical architecture for Ravia on desktop and mobile. Use it to place new code, review dependencies and decide what a change should invalidate. [DX2](build-improvement/dx2-architecture.md) maps these responsibilities to projects, crates and tests. Some boundaries still share assemblies or test suites today.

```text
┌──────────────────────────────────────────────────────────┐
│                       Applications                       │
├──────────────────────────────────────────────────────────┤
│   Controls   │   Maps   │   Video   │  Other plugins     │
├──────────────────────────────────────────────────────────┤
│                    Ravia UI Runtime                      │
│   Components · State · Styling · Input · FrameArena      │
├──────────────────────────────────────────────────────────┤
│                  Rendering Contracts                     │
│   Geometry · Frame packets · Textures · Layout metrics   │
├──────────────────────────────────────────────────────────┤
│     Layout    │ Typography │ Images │ GPU / Software     │
├──────────────────────────────────────────────────────────┤
│                 Platform Abstractions                    │
├──────────┬───────────┬──────────┬──────────┬─────────────┤
│  macOS   │  Windows  │  Linux   │   iOS    │  Android    │
│  Metal   │   DX12    │  Vulkan  │  Metal   │  Vulkan     │
└──────────┴───────────┴──────────┴──────────┴─────────────┘
```

**Capabilities flow down the stack. Change impact follows consumers.** Applications compose features and choose hosts. Features use the portable runtime. The runtime describes work through rendering contracts. Layout, typography, images and renderers implement that work using narrow platform capabilities. The bottom row shows the [default graphics backend for each OS](../native/ravia_native/src/platform/mod.rs#L146).

The rows describe responsibilities. They do not require a separate package per row or a direct import of the row below. Both sides can depend on the same contract. For example, managed GPU bindings consume the runtime's frame packet types. The runtime remains independent of the GPU binding. A host or native façade connects implementations without moving feature policy into the engine.

### Independence rules

1. **Keep lower layers independent.** A reusable implementation must build and run its own unit tests without its consumers. Give it contract fixtures or fake providers when needed. Never import an application, sample or concrete feature into a shared lower layer.
2. **Follow change impact upward.** For a known private change, focus on the owning behavior. At task scope include affected consumers and contract checks. An unchanged prerequisite does not inherit a unit-test obligation from its caller.
3. **Isolate sibling features.** Controls, Maps, Video and other plugins are independent by default. Declare actual dependencies, including optional integrations, at the narrowest owner. A shared runtime alone creates no test dependency between siblings.
4. **Separate building from retesting.** Reuse compatible inputs within the permitted build scope. Build missing or stale prerequisites as needed. A Controls test can render through the GPU without scheduling the GPU unit suite.
5. **Enforce both directions.** Check actual dependencies and test selection. Reject forbidden imports, missing required tests and extra suites with no impact reason. Widen validation for changed shared contracts, uncertain inputs or unknown dependencies. Preserve full integration gates.

The [DX2 verification plan](build-improvement/dx2.plan.md#6-prove-the-workflow-before-switching) defines when reduced checks can take effect. Current contribution gates remain in force until activation. The pipeline below describes frame processing within this architecture.

## 1. The Architectural Insight: Blazor Meets `gpui`

Unlike WPF, WinUI, MAUI, or Avalonia—which retain *every visual widget* as a long-lived `class` on the GC heap—**Blazor and Zed's Rust `gpui` framework share the exact same top-level architecture**:

* Only **stateful components** (`Sidebar`, `Counter`, `OrderEditor`—typically 30–150 per window) persist across frames.
* Visual layout elements (`<Row>`, `<Col>`, `<Box>`, `<Text>`, `<Button>`) are **ephemeral descriptors** emitted top-down during a render pass when state changes.

Blazor Hybrid is only heavy because its render pass boxes attributes into `object`, diffs a heap `RenderTree`, and mutates an embedded browser's HTML DOM. **Ravia keeps the `.razor` top half and replaces the bottom half with a zero-allocation Frame Arena, flat-array Flexbox solver, and direct GPU instanced shaders.**

```
┌───────────────────────────────────────────────────────────────────┐
│  1. Compile Time: Custom Roslyn Razor Source Generator            │
│     • .razor markup + Tailwind tokens -> packed Style structs     │
│     • Emits zero-alloc `Render(ref FrameBuilder)` C# methods      │
└───────────────────────────────┬───────────────────────────────────┘
                                │
                                ▼
┌───────────────────────────────────────────────────────────────────┐
│  2. Dirty Render Pass: 4 MB Ping-Pong Frame Arena (0 GC Bytes)    │
│     • Stateful components live in compact C# state (~KBs)         │
│     • Unchanged subtrees reuse previous frame's Arena slice       │
│     • Dynamic text writes UTF-8 directly via InterpolatedHandler  │
└───────────────────────────────┬───────────────────────────────────┘
                                │
                                ▼
┌───────────────────────────────────────────────────────────────────┐
│  3. Layout Engine: Flat-Array Flexbox & Grid (`Taffy` Model)      │
│     • Computes boxes over contiguous `Span<LayoutNode>` (<0.3 ms) │
└───────────────────────────────┬───────────────────────────────────┘
                                │
                                ▼
┌───────────────────────────────────────────────────────────────────┐
│  4. Direct GPU Renderer: Single-Pass Instanced Shaders            │
│     • 4 primitives: SDF Quad, SDF Shadow, Atlas Sprite, Image     │
│     • Metal / Direct3D 12 / Vulkan (`wgpu`) in 2–3 draw calls     │
└───────────────────────────────────────────────────────────────────┘
```

---

## 2. Layer 1: Custom Razor Source Generator (Zero HTML, Zero Boxing)

`.razor` syntax does not inherently depend on HTML or browsers; `Microsoft.AspNetCore.Razor.Language` parses component tags and `@code` blocks into an AST that a custom **Roslyn Source Generator** compiles directly into C#.

### Developer Authoring Experience (`Counter.razor`)
```razor
<Row Class="p-3 gap-2 bg-surface rounded-md items-center">
    <Text Class="font-bold text-primary">Count: @_count</Text>
    <Button Class="px-3 py-1 bg-accent rounded-sm" OnClick="Increment">+1</Button>
</Row>

@code {
    private int _count;

    private void Increment()
    {
        _count++; // Marks this ComponentId dirty for next vsync
    }
}
```

### Generated C# Output (Zero Heap Allocations)
```csharp
public override void Render(scoped ref FrameBuilder b)
{
    ComponentId selfId = b.OwnerId;

    // 1. Utility classes resolved at compile time into a bit-packed readonly Style struct
    b.OpenRow(in CompiledStyles.Row_01);

    // 2. [InterpolatedStringHandler] formats `_count` as UTF-8 bytes straight into FrameArena!
    //    Zero `System.String` allocations on the GC heap.
    b.Text(in CompiledStyles.Text_01, $"Count: {_count}");

    // 3. Static dispatch slot + ComponentId handle -> zero Action/Delegate closures!
    b.Button(
        in CompiledStyles.Btn_01,
        "+1"u8,
        selfId,
        static s => Unsafe.As<Counter>(s).Increment());

    b.CloseRow();
}
```

### Key Compile-Time Optimizations
* **Compile-Time Tailwind/Flexbox Styles:** Utility classes (`p-3`, `gap-2`, `flex-1`, `items-center`, `rounded-md`) are validated at compile time (producing IDE diagnostics on typos!) and packed into compact value structs—eliminating CSS string parsing and runtime cascade selector matching.
* **`[InterpolatedStringHandler]` UTF-8 Formatting:** `FrameBuilder.Text` accepts a custom `ref struct ArenaInterpolatedStringHandler` that uses `ISpanFormattable` / `IUtf8SpanFormattable` to write numbers, dates, and strings directly into the arena's contiguous UTF-8 byte slab.
* **Static Dispatch Callbacks:** Event handlers (`OnClick`, `OnHover`, `OnChange`) compile to static function pointers paired with a lightweight `ComponentId` or object reference—never allocating `EventCallback` or closure objects per frame.

---

## 3. Layer 2: Stateful Component Table + Ping-Pong `FrameArena`

* **Stateful Components:** Only components containing `@code` state or `[Parameter]` state boundaries allocate a component instance. Even a rich IDE or dashboard typically has only 50–200 active stateful components on screen at once.
* **Ping-Pong `FrameArena` (4 MB Fixed Unmanaged Memory):**
  * Two 2 MB linear bump-allocated unmanaged buffers (`ArenaA` and `ArenaB`) hold `ElementNode` structs, `LayoutNode` structs, hit-test regions, and UTF-8 text slices for the current and previous frames.
  * At the end of a frame, resetting the scratch arena is a single pointer assignment (`offset = 0`)—`O(1)` cleanup, zero GC involvement.
* **Subtree Memoization & `<Virtualize>`:**
  * Each stateful component records its `(StartNodeIndex, NodeCount)` slice in the previous frame's arena. If a child component is not marked dirty and its `IEquatable<T>` parameters match, `FrameBuilder` copies/reuses its cached subtree without re-invoking `Render()`.
  * Large lists/tables (`<Virtualize Items="_items">`) only emit `ElementNode`s for rows intersecting the scroll viewport.

---

## 4. Layer 3: Flat-Array Flexbox & Grid Layout (`Taffy` Model)

Web and Blazor developers strongly prefer **CSS Flexbox and Grid** over verbose XAML grid row/column definitions.
* All `LayoutNode`s live contiguously inside the `FrameArena`.
* Layout runs over `Span<LayoutNode>` using the **`taffy`** Flexbox/Grid algorithm (either called over NativeAOT zero-marshaling C ABI or ported directly to ~4,000 lines of pure struct/span C# math).
* Because nodes sit sequentially in L1/L2 CPU cache with zero pointer chasing, laying out thousands of nodes completes in **~0.2–0.3 ms**.

---

## 5. Layer 4: Direct GPU Primitive Renderer (No Browser, No Skia)

Even 2D vector engines like Skia carry nontrivial CPU path caches and offscreen render-target overhead. Ravia adopts **`gpui`'s single-pass GPU primitive architecture** over **WebGPU (`wgpu-native`) / Metal / Direct3D 12 / Vulkan**:

1. **SDF Quads:** Rectangles, arbitrary per-corner border radii, border strokes, gradients, and clip masks evaluated analytically in a single fragment shader.
2. **Analytic SDF Shadows:** Smooth drop shadows computed mathematically in the shader—zero offscreen Gaussian blur textures or render-pass switches.
3. **Atlas Sprites (Text & Icons):**
   * Text shaped via native OS shapers (**DirectWrite** on Windows, **CoreText** on macOS/iOS, **HarfBuzz / cosmic-text** on Linux/Android) for pixel-perfect kerning, ligatures, and subpixel/grayscale antialiasing.
   * Rasterized glyphs and crisp vector icons are packed into a single shared **GPU Texture Atlas** (~8–12 MB VRAM).
4. **Images & Custom Vector Paths:** Textured quads for bitmaps/photos and tessellated triangles for rare custom charts/curves.

An entire 4K window with 2,000+ UI elements packs into a single **~200 KB `PrimitiveInstance[]` GPU buffer** and renders in **2–3 instanced draw calls**.

---

## 6. Two Practical Engineering Paths to Build the Core

### Path A: Hybrid C# NativeAOT + Thin Rust GPU/Layout Core *(Fastest Time-to-Working-Prototype)*
* Build a tiny (~3 MB) Rust static library (`ravia_native`, Apache-2.0) wrapping battle-tested crates: **`wgpu`** (Metal/D3D12/Vulkan), **`taffy`** (Flexbox/Grid), and glyph atlas management *(drawing inspiration from `gpui`, `gpui-mobile`, and `gpui-dotnet`)*.
* Expose the `FrameArena` shared memory pointer to C# via zero-overhead `[LibraryImport]` C ABI—C# writes `ElementNode` structs directly into shared memory with zero serialization, and Rust computes `taffy` layout + submits `wgpu` draw calls.
* Lets the C# side focus 100% on the **Roslyn `.razor` Source Generator, component model, reactivity, and developer experience** on day one.

### Path B: 100% Pure C# NativeAOT
* Bind directly to **`wgpu-native`** (or **Silk.NET** D3D12/Metal/Vulkan), port `taffy`'s Flexbox math to C# `Span<LayoutNode>`, and call OS DirectWrite/CoreText directly via `[LibraryImport]`.
* Zero Rust toolchain needed when building from source, while preserving the exact same binary size and ~35–40 MB memory profile.

*(Note: Because `FrameBuilder` hides the backend behind a clean internal boundary, Ravia can even start with **Path A** to reach a working cross-platform prototype rapidly and migrate pieces to pure C# only if/when desired.)*

---

## 7. Extensible `<GpuViewport>` & Single-Codebase Maps (`MapLibre`)

Because Ravia already owns a cross-platform `wgpu` (Metal / Vulkan / Direct3D 12) render pipeline, heavy graphical components—most notably **interactive vector maps**—do **not** need per-platform OS view wrappers (Apple MapKit on iOS, Google Maps on Android, WebView on Desktop) or fragile window hole-punching.

### The `<GpuViewport>` Extension Primitive
Ravia exposes a first-class **`IGpuViewport` / `<GpuViewport>`** slot to component authors:
1. Ravia's Flexbox solver computes the exact `(X, Y, Width, Height)` layout box of the viewport element.
2. Ravia provides an offscreen `wgpu` GPU texture (or scoped render pass / command encoder) matching that pixel size and DPI scale.
3. The custom engine renders directly into that texture on the GPU (**zero CPU pixel readback, zero WebView/JS**).
4. Ravia composites the resulting GPU texture in its main UI pass as a standard clipped/rounded quad—allowing **ordinary `.razor` UI overlays (search bars, bottom sheets, tooltips, and live map pins) to composite seamlessly on top at 120 Hz** with zero z-index clipping bugs.

*(Beyond maps, `<GpuViewport>` unlocks single-codebase 3D model viewers, CAD canvases, custom shader data visualizations, and hardware-decoded video across all 5 OSes.)*

### Two Options for Cross-Platform Maps from One Codebase
1. **`Ravia.MapLibre` (Wrapping `MapLibre Native` + `wgpu`):**
   * Rather than porting `MapLibre GL JS`, bind **`MapLibre Native`** (via its C API or Rust **`maplibre-native-rs`**, which supports **WebGPU/`wgpu`**, Metal, and Vulkan natively with zero JavaScript) to `<GpuViewport>`.
   * Gives immediate, 100% compatible Mapbox/OpenStreetMap vector-tile styling, 3D extruded buildings, terrain, and curved street labels across **Windows, macOS, Linux, iOS, and Android** from a single C# component.
2. **`Ravia.Maps` (Lightweight Pure-C# Vector/Raster Tile Engine):**
   * For apps needing crisp 2D maps, routes, and pins without bundling C++ `MapLibre Native`, a < 1 MB pure-C# NativeAOT package can fetch `.mvt` protobuf tiles via `HttpClient`, triangulate geometry on background worker threads, and submit vertex buffers + Ravia's existing glyph atlas directly through `<GpuViewport>`.

### Zero-DOM 120 Hz `.razor` Map Markers
Unlike `MapLibre GL JS` (where repositioning hundreds of HTML DOM markers lags panning) or `MAUI` (where native pins cannot host live UI controls without bitmap rasterization), Ravia projects `(Lat, Lng)` through the map's `4×4` camera matrix on the CPU in nanoseconds and emits regular zero-allocation `FrameArena` quads and text right over the map texture in the **same GPU draw pass**:

```razor
<MapView StyleUrl="https://tiles.openfreemap.org/styles/liberty"
         Center="@_center"
         Zoom="14"
         Class="flex-1 rounded-xl">
    @foreach (var driver in _drivers)
    {
        <MapMarker Coordinates="@driver.Location">
            <Row Class="px-2 py-1 bg-surface rounded-full shadow-sm items-center gap-1">
                <Badge Color="green" />
                <Text Class="text-xs font-bold">@driver.Eta min</Text>
            </Row>
        </MapMarker>
    }
</MapView>
```

---

## 8. Zero-Copy Hardware Video Playback (`<Video>`) & DRM Underlay

Copying decoded 4K 60fps RGBA frames through CPU RAM consumes ~2 GB/sec of memory bandwidth and drains mobile batteries rapidly. Ravia's `<GpuViewport>` architecture supports **zero-copy hardware video playback** across all five platforms from a single `<Video>` `.razor` component, with an automatic `<NativeHost>` underlay fallback strictly for hardware-encrypted DRM streams.

### 1. Zero-Copy Hardware Decoder -> `wgpu` Texture Import
Instead of decoding frames into managed `byte[]` arrays, each platform's dedicated silicon video decoder outputs **YUV (`NV12` / `P010`)** surfaces directly into GPU memory, which `wgpu` imports via native HAL interop handles without copying pixels:

* **macOS & iOS:** `AVFoundation` / `VideoToolbox` -> `CVMetalTextureCache` (`IOSurface` / `MTLTexture`)
* **Android:** `MediaCodec` / `ExoPlayer` -> `AHardwareBuffer` -> imported directly as Vulkan `VkImage`
* **Windows:** Media Foundation (`IMFDXGIDeviceManager`) -> shared `DXGI` texture (`ID3D12Resource` / `ID3D11Texture2D`)
* **Linux:** `VA-API` / `GStreamer` -> `DMA-BUF` -> imported directly as Vulkan `VkImage`

### 2. In-Pass YUV Shader & `.razor` Overlay Controls
* A lightweight (~10-line WGSL) fragment shader samples the hardware Y and UV planes, converts `YUV -> RGB` (including HDR tone-mapping when needed) on the fly inside Ravia's main render pass, and applies rounded corners (`rounded-xl`), clipping, shadows, and opacity at zero extra render-pass cost.
* Playback controls, scrubbers, subtitles, and floating overlays are written as ordinary `.razor` components rendered directly over the video quad at 120 Hz without OS airspace/z-index glitches:

```razor
<Box Class="relative rounded-xl overflow-hidden">
    <Video Source="@_streamUrl" Playing="@_isPlaying" Class="w-full aspect-video" />

    <Row Class="absolute bottom-0 inset-x-0 p-3 bg-black/50 items-center gap-3">
        <Button OnClick="TogglePlay">@(_isPlaying ? "Pause" : "Play")</Button>
        <Slider Value="@_progress" Class="flex-1" />
    </Row>
</Box>
```

### 3. Packaging Strategy
* **`Ravia.Video` (Default — 0 KB Codec Binary Bloat):** Wraps built-in OS media pipelines (`AVPlayer`, `ExoPlayer`/`MediaCodec`, `MediaFoundation`, `GStreamer`) behind a single C# interface—inheriting OS audio synchronization, HLS streaming, and Bluetooth/AirPlay routing with zero bundled codec size.
* **`Ravia.Video.Mpv` (Optional Pro/Desktop Package):** Wraps `libmpv`'s GPU render API (`mpv_render_context`) into `<GpuViewport>` for apps needing MKV, RTSP security streams, or specialized codecs.

### 4. Hardware DRM Exception (Widevine L1 / FairPlay / PlayReady)
For hardware-protected DRM streams, OS security enclaves intentionally block GPU shaders and `wgpu` from reading decoded video memory to prevent screen-capture piracy. When `DrmProtected="true"` is set, `<Video>` automatically switches to `<NativeHost>` **underlay mode**—placing the OS's protected hardware surface *underneath* Ravia's swapchain, punching a transparent hole in Ravia's background quad, and keeping all `.razor` playback UI rendered cleanly on top.


