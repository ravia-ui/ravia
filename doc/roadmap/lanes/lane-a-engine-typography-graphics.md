# Lane A — Native Engine, Global Typography & 2D Vector Graphics

| | |
|---|---|
| **Status** | ⬜ M15 queued · ✅ Complete through `M14` (`A1`–`A7b`) — all macOS/iOS/Android/Web/headless slices shipped on `main` (Windows & Linux moved to [Lane G](lane-g-windows-host.md) / [Lane H](lane-h-linux-host.md)) |
| **Next after alpha.5** | ⬜ [M15](../milestones/m15.md) · A8a → A8b |
| **After M15** | ⬜ [M9.0 → verified M9.1](../milestones/m9.md#3-order-and-next-step) → [M9c decision](../milestones/m9.md#m9c-reassessment) → [M16](../milestones/m16.md) → [M17](../milestones/m17.md) → [M18](../milestones/m18.md) |
| **[M9 window](README.md#m9-integration-windows)** | ⬜ After serial M9.0, M9.1A shared surface ABI and native modules. Follow the [M9 checklist](../milestones/m9.md). Leave Windows/Linux implementation paths to G/H. |
| **M9 design reading** | [Surfaces](../design/m9/surfaces.md) · [Builds](../design/m9/builds.md) |
| **Owned Paths (Read/Write)** | `native/ravia_native/`, `src/Ravia.Gpu/`, `src/Ravia/Canvas/`, `src/Ravia/Images/`, `src/Ravia/Viewports/` *(for `M13` `A6a` Compute)*, `src/Ravia/Arena/FrameBuilderState.Images.cs`, **`src/Ravia.WebGpu/`** *(for `M12` Waves `5A`–`5B` & `M13` Wave `6B`)*, `tests/Ravia.Tests/LaneA*.cs`, `tests/Ravia.Web.Tests/LaneA*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneA*Snippets.cs`, **`samples/Ravia.Samples.M7d.Web/Showcases/WebGpuAtlasShowcase.ravia` (+ `.ravia.cs`)** *(isolated Wave `5A` showcase per Option `0A`; do not edit `Program.cs`, `WebShowcaseApp.ravia`, `BrowserShowcaseApp.ravia`, or `.csproj`)*, `samples/Ravia.Samples.M14/A/` (M14 only), and this file |
| **Off-Limits (Read-Only)** | `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.Web/`, `src/Ravia.Controls/`, `src/Ravia.Fx/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Cli/`, `RaviaUi.slnx`, `doc/roadmap/progress.md` |
| **Master Roadmap** | [`../flutter-parity-parallel-roadmap.md`](../flutter-parity-parallel-roadmap.md) |

---

## 1. Wave Queue & Checklist

- [x] **Wave 1 (`A1` — `M7a.1`): Lazy `0 B` Dirty-RAM OS System-Font Fallback (`macOS`, `iOS`, `Android`)**
  - Keep startup `system_fonts.rs` footprint unchanged (`0 B` dirty RAM—never call `fontdb::load_system_fonts()`).
  - When shaping encounters a missing glyph codepoint (`glyph_id == 0`) across registered `<RaviaFont>` faces and primary Latin/Emoji fonts, lazily query the OS font fallback table for that scalar:
    - **macOS & iOS:** CoreText `CTFontCreateForString` -> `CTFontCopyAttribute(..., kCTFontURLAttribute)` -> read-only `mmap` (`fontdb::Source::SharedFile`) + negative-lookup cache so unmapped codepoints never re-query per frame.
    - **Android (API 29+):** NDK `ASystemFontIterator` / `AMatchingFont` (`libandroid.so` `dlsym` with API 28 `/system/fonts/` read-only `mmap` fallback).
  - Verify CJK (Japanese/Chinese/Korean), Arabic, Hebrew, Cyrillic, Devanagari, and Thai render zero-tofu glyphs in `RaviaHeadlessRenderer` with `0 B` steady-state GC.
- [x] **Wave 2 (`A2` — `M7a.2`): Unicode BiDi (`UAX #9`) & RTL Text Shaping + Per-Side Border Shaders *(depends on `A1` + Pre-Wave-2 ABI Sync)***
  - Replace the LTR-only line stepper (`x_pen += step`) in `native/ravia_native/src/atlas_rich.rs` (`shape_prewrapped_rich_lines`) with `unicode-bidi` level resolution and visual run reordering across wrapped paragraphs and multi-span `<RichText>`.
  - Implement `TextDirection` (`Ltr`, `Rtl`, `Auto` first-strong heuristic), `TextAlign.Start`/`End`, RTL Flexbox row mirroring (`taffy`), bidirectional hit-testing/selection/caret rects (`atlas_caret.rs`, `atlas_rich_query.rs`), and per-side border SDF evaluation in `quad.wgsl` against the locked Pre-Wave-2 ABI fields.
- [x] **Wave 3a (`A3a` — `M8b.1`): General 2D `<Canvas>` Bezier Paths, Gradient Brushes & `DrawText`**
  - Add zero-GC `CanvasPath` (`MoveTo`, `LineTo`, `QuadTo`, `CubicTo`, `ArcTo`, `Close`, SVG path data) with GPU tessellation, linear/radial gradient brushes, blend modes, and `DrawText` on `CanvasDrawContext`.
- [x] **Wave 3b (`A3b` — `M8b.2`): Animated GIF/WebP/APNG, `ASTC`/`BC7` Compressed Assets & `Ravia.Lottie`**
  - Add demand-driven Animated GIF / Animated WebP / APNG decoding (`0.0%` idle CPU when paused/offscreen), AVIF/HEIC decode hooks, build-time `ASTC`/`BC7` GPU texture loading, and opt-in `Ravia.Lottie` vector animation playback (`thorvg` / `velato`).
- [x] **Wave 4 (`A4` — `M11d`): Zero-GC `<Image>` `ThumbHash` / `BlurHash` Placeholders & First-Load Cross-Fade (`TransitionMs`)**
  - Add optional `ThumbHash`, `BlurHash`, and `TransitionMs` parameters to `<Image>` (`src/Ravia/Images/`, `ImageSlotTable`, `FrameBuilderState.Images.cs`) with **`0` `ElementNode` C-ABI struct size growth** (`ElementNode == 256 B` preserved).
  - Decode 28-byte `ThumbHash` / `BlurHash` strings directly into `stackalloc byte[32 * 32 * 4]` (< 50 µs, `0 B` GC) uploaded once per slot into `ImageCacheManager` via `ravia_image_upload_rgba8`, and drive an `AnimationPool` GPU cross-fade strictly when an async load transitions from `Loading` → `Ready` (skipping fade on synchronous warm LRU cache hits).
- [x] **Wave 5A (`A5a` — `M12a.1`): `Ravia.WebGpu` Real Glyph/Emoji Atlas, `<Image>`/`<SvgImage>`/`<Icon>`/`ThumbHash` Upload & Full Layout/Shader Parity**
  - Replace the 1×1 fallback textures bound to `binding(2)` (glyph atlas), `binding(4)` (image shelf), `binding(6)` (emoji atlas), and `group(1) binding(0)` (standalone image) in `src/Ravia.WebGpu/` (`ravia-webgpu.js`, `IWebGpuBackend.cs`, `WebGpuInstanceEmitter.cs`) with real `OffscreenCanvas` OS-shaped HiDPI glyph/emoji rasterization and `createImageBitmap` → `copyExternalImageToTexture` bounded LRU image slots (`0 B` steady-state C# GC).
  - Expand `WebGpuFlexLayout` & `WebGpuInstanceEmitter` for CSS Grid (`grid-cols-*`), `FlexWrap`, `ScrollView` clipping/offsets, `AspectRatio`, gradients, transforms, opacity, and reduced-transparency `BackdropFilter` degradation.
- [x] **Wave 5B (`A5b` — `M12a.2`): `Ravia.WebGpu` 2D `<Canvas>` Vector Draw-List, Full `<canvas>` Input/IME & Lifecycle Recovery**
  - Render 2D `<Canvas>` draw-list commands (`CanvasPath`, strokes, fills, gradients, `DrawText`) in `Ravia.WebGpu`.
  - Wire wheel/touch scroll physics, pointer capture/drag/pinch, keyboard focus + hidden `<input>`/`<textarea>` browser IME overlay for `<TextInput>`/`<TextArea>`, CSS cursors, `device.lost` recovery, and `document.visibilitychange` background VRAM purge (`0.0%` idle CPU).
- [x] **Wave 6A (`A6a` — `M13a.1`): Native WGSL Liquid/Fluted Glass Refraction, Mesh Gradients, Procedural FX, 2.5D SDF Light Pass, `<GpuViewport>` Compute & Apple EDR *(after `M12` + `Pre-Wave-6 Sync`)***
  - Upgrade `blur_kawase.wgsl` (`fs_backdrop_composite`) with analytical rounded-box SDF bezel refraction (`∇sd_rounded_box`), optional 3-tap chromatic dispersion, 1D sinusoidal fluted-glass displacement, Fresnel bevel rim speculars, and IGN/blue-noise grain (`0` extra passes/VRAM beyond `BackdropBlur`; degrades cleanly under `FramePacketFlags.ReducedTransparency`).
  - Add 2D Coons/bilinear Mesh Gradients (`O(1)` theme-aware), 8-bit anti-banding Dither & Film Grain, analytic Gaussian Inner Shadows, and instanced Shimmer / SDF Border-Beam to `primitives.wgsl` (`0` `ElementNode`/`NodeEffectExt` ABI growth).
  - Add deterministic `(TimeSeconds, Seed)` `rune-fx`-class procedural WGSL shaders (`fx_pass.rs`: *Liquid Metal*, *Aurora*, *Metaballs*, *Voronoi*, *Swirl*, *Waves*, *Halftone*, *Plastic*, *Neon Heat Glow*, *Pulses*, *Electric*, *Fire*, *Sparkles*) and scoped 2.5D SDF sphere-tracing (`light_pass.rs`, up to `64`–`128` occluder slabs & `8` lights).
  - Add `<GpuViewport>` WGSL Compute (`CreateComputePipeline`, `GpuBufferUsage.Storage`, `DispatchCompute`) in `ravia_native` + `Ravia.Gpu` (`GpuViewportRenderContext`) and opt-in Apple Metal `Rgba16Float` EDR surface support (`surface.rs`), showcased in `samples/Ravia.Samples.M3a/`.
- [x] **Wave 6B (`A6b` — `M13a.2`): `Ravia.WebGpu` Liquid Glass, Procedural FX, `<LightScene>` & Compute WGSL Parity *(depends on `A6a`)***
  - Port segmented Liquid/Fluted Glass refraction, Mesh Gradients, Dither/Grain, Inner Shadows, Shimmer, `Ravia.Fx` procedural WGSL passes, scoped 2.5D SDF `<LightScene>`, and WebGPU compute viewport dispatch into `src/Ravia.WebGpu/`, and add a `visual-fx-glass-light` scenario group to `make verify-web-parity`.

### [M14 software rendering fallback](../milestones/m14.md)

- [x] **Wave 7A (`A7a` — `M14a.1`)** Headless `tiny-skia` prototype ([plan](../../plans/lane-a-w7a-tiny-skia-prototype.plan.md), [review](../../plans/lane-a-w7a-tiny-skia-prototype.review.md), `76f4716`). Implemented `paint_common.rs`, `software/{mod,clip_mask,raster,text,image_cache}.rs`, wired `ffi_software.rs`, `RaviaSoftwareRenderer.RequiredRgba8ByteLength`, `RaviaOffscreenRenderer` `SoftwareOnly`, `LaneAShowcasePage`, `LaneAW7aSnippets`, and `LaneAW7aSoftwareRendererTests`.
- [x] **Wave 7B (`A7b` — `M14a.2`)** 2D coverage and native adapter retries ([plan](../../plans/lane-a-w7b-software-coverage-and-adapters.plan.md), [review](../../plans/lane-a-w7b-software-coverage-and-adapters.review.md), `a465da8`). Implemented full 14-op 2D `<Canvas>` CPU renderer (`software/{canvas,canvas_path}.rs`), `software/{blit,effects,damage}.rs`, `TextOverflow::Fade`, color-emoji alpha, deep/empty `ClipMaskPool`, post-shrink LRU image cache eviction, bounded multi-adapter probing (`gpu/adapter_select.rs`, `RaviaGpuSurface`/`RaviaHeadlessRenderer`/`RaviaOffscreenRenderer`), `LaneAShowcasePage` `A7b` demo, `LaneAW7bSnippets`, `tests_software_w7b.rs`, and `LaneAW7bSoftwareCoverageAndAdaptersTests` (Tier 2 damage tracker kept: `5.4×–23.3×` dirty typing speedup, `0` max-channel delta, `0 B` steady-state GC).

*(Windows `DirectWrite`/D3D12/WARP work moved to [Lane G](lane-g-windows-host.md) `G1`; Linux `Fontconfig`/Vulkan/Lavapipe work moved to [Lane H](lane-h-linux-host.md) `H1`.)*

### [M15 component-aware rendering and RaviaComponent](../milestones/m15.md)

[Rendering design](../m15-component-authoring.plan.md) · [milestone steps](../milestones/m15.md) · [integration rules](README.md#wave-8-ownership). Only the following M15 exceptions extend historical ownership. Use src/Ravia/Components/{ComponentHost.Memoization,RenderFragment}.cs in 8A, then src/Ravia/Arena/FrameBuilder.CanvasScope.cs, FrameBuilderState*.cs and related handler guards in 8B. Own `LaneAM15*Tests.cs` in the relevant test projects, `samples/Ravia.Samples.M15/LaneA/` and this tracker. Shared shell and signatures stay with the serial integrator.

- [x] **Wave 8A (`A8a` — `M15a`)** Component and fragment ownership ([plan](../../plans/m15-a8a.plan.md), [review](../../plans/m15-a8a.review.md)). Start after M15.0 has merged and passed verification.
  - Design · [Component authoring — Author contract](../design/m15/component-authoring.md#author-contract) · [Razor and fragments — Walk a forwarded template](../design/m15/razor-and-fragments.md#walk-a-forwarded-template)
  - Enter owners for mounted renders and both fragment thunks. Prove restoration through cache, throw and repeated items. Show parent-owned actions inside a child. T1, T2, T7.
  - [M16 compatibility](../milestones/m15.md#m16-compatibility-gate) · Test insertion-site cascading markers, callback ownership and cache invalidation independently.
  - **Converged (`lane/a-w8a`, ready for serial integration):**
    - Wired upfront `builder._state.EnsureActive()` + `builder.RenderOwned(...)` in `src/Ravia/Components/ComponentHost.Memoization.cs` (`555` LOC) and `using RenderOwnerScope scope = b.EnterOwnerScope(_ownerId, effectiveScope);` in both `RenderFragment.Invoke` overloads in `src/Ravia/Components/RenderFragment.cs` (`242` LOC).
    - Implemented public-API-only interactive showcase in `samples/Ravia.Samples.M15/LaneA/LaneAShowcasePage.cs` (`339` LOC) and blocking `A8a-MF1`–`A8a-MF8` + showcase test suite (`9` tests) in `tests/Ravia.Tests/LaneAM15OwnershipAndFragmentsTests.cs`.
    - Lane-scoped gates passed (`0` warnings, `0 B` steady-state GC): `dotnet build samples/Ravia.Samples.M15/Ravia.Samples.M15.csproj -nr:false -p:TreatWarningsAsErrors=true`, `make test-lane ... FILTER="LaneAM15|FragmentsAndVideoControl|SubtreeMemoization|PreWave8M15CanvasScope"` (`38/38`), `FILTER="PreWave8M15Sync&FullyQualifiedName!~MT6"` (`4/4`; `MT6` fails strictly on deferred `Program.cs:125`: `Expected pre-A8a OwnerId == None, observed 65537`), `Ravia.Web.Tests` `FILTER="LaneBW3WebHost|Wave3AWebEdgeCase"` (`20/20`), and `dotnet format whitespace --verify-no-changes` on all touched files.
    - **Review Verdict:** R1 dual-lens (`neon-a-a-r1: clear`, `neon-a-b-r1: clear`, `0` C/H/M) + `spec-auditor: met`.
    - **Serial Integration Checklist (deferred shared-file touchups on `main` merge):** (1) `samples/Ravia.Samples.M15/Program.cs:125` (`OwnerId == ComponentId.None` → `OwnerId == rootId`), (2) `tests/Ravia.Tests/LaneCW1TextAndErrorBoundaryTests.cs:736` (`new ComponentId(1u)` → `new ComponentId(1, 1)` + assert `CurrentException` message `"Standalone arena fault"`), (3) `tests/Ravia.Tests/PreWave8M15SyncTests.cs:732` (remove redundant manual `EnterOwnerScope` inside `M15BaselineBenchmark`'s `Frag1000` thunk). Full `make ci`, `make aot-check`, and `make docs` run at serial integration.
- [x] **Wave 8B (`A8b` — `M15d`)** Scoped Canvas drawing ([plan](../../plans/m15-a8b.plan.md), [review](../../plans/m15-a8b.review.md)). Start after all of Wave 8A has merged and passed verification.
  - Design · [Component authoring — A third-party drawing control](../design/m15/component-authoring.md#a-third-party-drawing-control)
  - Verify remaining commands, points, gradients and UTF-8 bytes from an external consumer, including an exact fit and a rejected batch followed by fallback.
  - Implement exclusive Canvas drawing and balanced disposal. Show two independently measured canvases with drag and keyboard input. Test copies, failed opens and CPU/GPU equivalence. T5, T7.
  - [M16 compatibility](../milestones/m15.md#m16-compatibility-gate) · Prove external drawing controls can use public metadata with no internal access.
  - **Converged (`lane/a-w8b`, ready for serial integration):**
    - Made `CanvasDrawContext.DrawPolyline` reject atomically when `(uint)points.Length > available` (or `available < 2`) before mutating `_points` (`src/Ravia/Canvas/CanvasDrawContext.cs`, `679` LOC).
    - Deduplicated `FrameBuilder.Canvas` onto `InteractionPresets.FromMode(mode)` with `scoped in Style` ref-safety across `FrameBuilder.Canvas` / `BeginCanvasCore` / `BeginCanvas` (`src/Ravia/Arena/FrameBuilderState.M5b1.cs`, `178` LOC), added `CanvasScope.State` & `CanvasScope.StableKey` (preserving post-dispose `NodeIndex` and `StableKey` for public metadata), and implemented full 1:1 guarded forwarding split cleanly across `src/Ravia/Arena/FrameBuilder.CanvasScope.cs` (`382` LOC) and `src/Ravia/Arena/FrameBuilder.CanvasScope.Vector.cs` (`338` LOC; `EnsureLiveAndAdvanceRevision()` before `if (!_isOpen) return;` on every mutating method; `0` Rust/ABI changes, 2-arg `Render` preserved).
    - Implemented public-API-only `samples/Ravia.Samples.M15/LaneA/LaneACanvasMarkerControl.cs` (`360` LOC; two independently measured canvases, reused `CanvasPath`, `stackalloc` a11y value, drag/cancel/Escape/keyboard/cursor/a11y/focus-ring + `Click` live `RemainingBudget` telemetry) and updated `samples/Ravia.Samples.M15/LaneA/LaneAShowcasePage.cs` (`387` LOC) to a compact 2-column layout fitting `960 × 620` without clipping.
    - Added blocking `A8b-MF1`–`A8b-MF8` suites in `tests/Ravia.Tests/LaneAM15CanvasScopeTests.cs` (`7` tests incl. all 30 stale-copy ops, `1×`/`2×` `HardwareOnly`↔`SoftwareOnly` offscreen parity, CPU↔GPU `SW3` showcase parity, and `0 B` GC) and true non-friend `tests/Ravia.Compiler.Tests/LaneAM15NonFriendCanvasTests.cs` (`4` tests incl. M16 Probe #5, all-4-resource exact-fit/one-short, preflight & atomic post-rejection fallback, `scoped in Style` helper ref-safety, and `0 B` GC).
    - **Verification & Review Verdict:** `dotnet build samples/Ravia.Samples.M15/Ravia.Samples.M15.csproj -nr:false -p:TreatWarningsAsErrors=true` (`0` warnings/errors); `Ravia.Tests` (`LaneAM15|PreWave8M15CanvasScope|M5b1Canvas`, `36/36` PASS); `Ravia.Compiler.Tests` (`LaneAM15|M15NonFriend`, `8/8` PASS); `dotnet format whitespace --no-restore --verify-no-changes` PASS. Dual-lens review (`Lens A R1: clear`, `Lens B R1: 0 C/H, 1 medium + 2 low resolved & regression-tested`) + `spec-auditor: met`. Full `make ci`, `make aot-check`, `make docs`, and post-merge Web scoped-Canvas integration test run at serial integration.

### [M9 queue and launch prompts](../milestones/m9.md#3-order-and-next-step)

Use each item only at its [scheduled window](README.md#m9-integration-windows).

- [x] **M9.1A** after serial M9.0. Own managed ABI types, Rust platform dispatch and layout and lifetime tests. Leave native build targets to E.
  - **Converged (`lane/a-m9-1a`, base `be53f9f`, ready for serial `M9.1` integration):**
    - Split `native/ravia_native/src/platform/` into per-OS subdirectories (`apple/{mod,surface,font_fallback,image_decode}.rs`, `android/{mod,surface,font_fallback}.rs`, `windows/{mod,surface,font_fallback}.rs`, `linux/{mod,surface,font_fallback}.rs`), migrated `system_font_fallback_{apple,android}.rs` and `image_decode_apple.rs` into `platform/`, wired `platform/mod.rs` dispatch (`surface_wgpu_backends`, `supports_edr_rgba16f`, `preferred_transparent_alpha_mode`, `create_wgpu_surface`, `open_surface_device`, `configure_surface_edr`, `query_os_font_fallback`, `decode_with_os_fast_path`), locked `A1.1` (32-bit X11 XID `1..=u32::MAX` + `xid_to_c_ulong`) & `A2.1` (Windows `DX12` + optional `HINSTANCE`), and added panic-contained `drain_on_drop` + `impl Drop for RaviaSurface` (`gpu/surface.rs`, `914` LOC).
    - Extended `src/Ravia.Gpu/RaviaGpuTypes.cs` (`387` LOC) with non-throwing `0 B` GC `RaviaNativeSurfaceHandle.From*` factories and `HasValidHandleShape`, and co-located `TryCreateWithReport` + `TryCreateFromHandleWithReport` in `src/Ravia.Gpu/RaviaGpuSurface.cs` (`686` LOC; `RaviaSoftwareRenderer.cs` `469` LOC).
    - Added `tests/Ravia.Tests/LaneAM9SurfaceAbiAndPlatformTests.cs` (`5/5` PASS incl. `0 B` GC `MF7`, OS-aware unsupported-kind rejection, Apple CoreText/`CGImageSource` parity) and expanded `native/ravia_native/src/tests_m9_abi.rs` (`8/8` PASS incl. 64/32-bit layout checks, fake-boundary `raw-window-handle` builders for all 5 live kinds & macOS live `CAMetalLayer` `Drop` drain).
    - **Lane-scoped gates & Review Verdict:** `cargo fmt --all -- --check` (`0` diffs), `cargo clippy --all-targets -- -D warnings` + `--no-default-features` (`0` warnings), `cargo test -p ravia_native` (`253/253`), `--no-default-features tests_m9_abi` (`8/8`), `cargo llvm-cov -p ravia_native` (`90.87%` line cov), mobile Rust cross-check (`aarch64-apple-ios`, `aarch64-apple-ios-sim`, `aarch64-linux-android` PASS), `solutions/Ravia.Core.slnx -p:RaviaNativeMode=ManagedOnly` (`5/5`), `Ravia.Tests` `LaneAM9` (`5/5`), `Ravia.Host.MacOS.Tests` `MF2` (`1/1`), `dotnet format whitespace --no-restore --verify-no-changes` (`0` diffs), max touched non-test LOC `932` (`<= 1,000`). Dual-lens review converged on Round 1 (`Lens A R1: clear`, `Lens B R1: clear`, `spec-auditor: met`, `0C/0H/0M/2L` polished & re-verified). Full `make ci`, `make aot-check`, and `make docs` run at serial `M9.1` integration.

```text
Take Lane A, M9.1A only. Check the verified revision for serial M9.0 in doc/roadmap/milestones/m9.md §3.
Read AGENTS.md, the M9 decision log, assigned guides in doc/roadmap/design/README.md and the lane playbook.
Own managed ABI types, Rust platform dispatch and layout and lifetime tests. Leave native build targets to E.
Document which OS variation requires each new abstraction and supply the shared ABI and performance evidence.
Follow the slice planning, review and serial integration rules. Return proof and revision to the coordinator.
```

### [M16 Global styling and runtime appearance](../milestones/m16.md)

[Design](../m16-global-styling.plan.md) · [review](../m16-global-styling.review.md) · [Wave 9 rules](README.md#waves-912-ownership). Use only the listed M16 paths plus this tracker, LaneAM16* tests and the LaneA sample route.

- [x] **Wave 9A (`A9a` — `M16a.1`)** Typed style runtime. Start after M16.0 has merged and passed verification.
  - Design · [Stylesheet language — Grammar and property inventory](../design/m16/stylesheet-language.md#grammar-and-property-inventory) · [Style resolution — Merge algorithm](../design/m16/style-resolution.md#merge-algorithm)
  - Implement the immutable provider lookup, typed property masks, explicit clears and no-provider fast path against frozen fixtures. Compare the resolved fields for p-4 plus px-5 and border-0. Verify T1, T2.
  - Scope: `src/Ravia/Styling/, src/Ravia/Primitives/StyleOverride*.cs`.
  - **Converged (`lane/a-m16-9a`, base `e790b90` / `M16.0` `584f571`, ready for serial `A → B → C` merge + `F1` proof):** Implemented SoA `ImmutableStyleProvider` (`907` LOC; inline `in`-ref binary search, index HeapSort, optional cold public-class debug table), `StyleOverride.M16.cs` (`900` LOC; masked `Equals`/`GetHashCode` delegated from `StyleOverride.cs` `962` LOC, per-edge/symmetric spacing/margin/radius builders, exact `Clear*` + `WithSolidBackground` contract), `StyleResolver.cs` (`846` LOC; `StyleImpactClassifier` schema-aligned `Classify` + `ClassifyProviderSwitch`, unconditional cold `TraceRoot`/`TracePart` sharing `ComponentStyleContext.FillCascadeBuckets` `569` LOC), `LaneAShowcasePage.cs` (`371` LOC), and `A9a-MF1`–`A9a-MF8` in `LaneAM16TypedStyleRuntimeTests.cs` (`ManagedOnly`) & `LaneAM16StyleRuntimeTests.cs`. Gates: `Ravia.Samples.M16` build (`0` warnings), `Ravia.Portable.Tests` `ManagedOnly` (`14/14` PASS), `Ravia.Tests` (`28/28` PASS, `0 B` steady-state GC), `dotnet format whitespace --verify-no-changes` (`0` diffs). Review: Round 1 `Lens A: clear`, `Lens B: clear`, `spec-auditor: met` (`Gemini Neon (High)`). Full `make ci`, `make aot-check`, `make docs`, and `F1` proof deferred to serial merge on `main`.
- [x] **Wave 9B (`A9b` — `M16a.2`)** Context and invalidation. Start after Wave 9A and the [verified M9c.1 and M9c.2 handoff](../milestones/m9.md#3-order-and-next-step).
  - Design · [Style resolution — Merge algorithm](../design/m16/style-resolution.md#merge-algorithm) · [Runtime appearance — Invalidation protocol](../design/m16/runtime-appearance.md#invalidation-protocol)
  - Wire lookup to the builder, scope checkpoints, primitive emission and component cache. Prove an authored fragment inherits the visual scope at its insertion point. Count cache hits, remeasures and paints. Verify T2, T4.
  - Scope: `src/Ravia/Arena/, src/Ravia/Components/`.
  - **Converged (`lane/a-m16-9b`, base `1d0b856`, [plan](../../plans/m16-a9b.plan.md), [review](../../plans/m16-a9b.review.md), ready for serial `F2` merge):** Wired `IComponentHost.NotifyStyleRead`/`NotifyStyleScopeRead` with non-notifying `CaptureStyleScopeChainRaw`/`MatchesActiveStyleScopeChain`, `StyleScopeCheckpoint`, replace-restore `EnterStyleScopeChain` for deferred overlays, `RenderOwned`/`RenderFragment`/`ErrorBoundary` (`ComponentHost.ErrorBoundary.cs`) scope & style-flag rollback, dual-epoch selective `ComponentHost.InvalidateStyles` (`None` = 0-work, `PaletteOnly` = 0 geometry dirty marks / 100% memo hits / 0 `_themeEpoch` mutation, `Paint`/`Metrics`/`Layout`/`Full` = selective dirtying + dynamic fragment bubbling + foreign-child safety + conservative incomplete/overflow/deferred-presence fallback), `SwitchStyleProvider`, `StyleInvalidationStats` & `StyleInvalidationWorkPlan`, `MemoizationMissReason.{StyleVersion,StyleScope}`, `PrimitiveStyleTargets` + styled primitive helpers (`FrameBuilder.StyledPrimitives.cs`) & style-aware M15 `FrameBuilder.Button` with `ActiveStyleProvider is null` fast path, upgraded `LaneAShowcasePage.cs`, and `A9b-MF1`–`A9b-MF8` suites. Review converged in 2 rounds (`Lens A R2: 0 C/H + 1 M fixed`, `Lens B R2: clear`, `spec-auditor R2: met`; `Gemini Neon (High)`).
- [x] **Wave 9D (`A9c` — `M16a.3`)** Style performance. Start after all of Wave 9C has merged and passed verification.
  - Design · [Style resolution — Merge algorithm](../design/m16/style-resolution.md#merge-algorithm) · [Runtime appearance — Invalidation protocol](../design/m16/runtime-appearance.md#invalidation-protocol)
  - Profile 1,000 styled controls and repeated switches. Compare unstyled app, palette-only redraw, layout-changing system and effects fallbacks against the baseline. Verify T4, T7.
  - Scope: `src/Ravia/Styling/, src/Ravia.WebGpu/`.
  - **Converged (`lane/a-m16-9d`, base `6d4a3b0`, [plan](../../plans/m16-a9c.plan.md), [review](../../plans/m16-a9c.review.md), ready for serial `A9c → B9d → C9c` merge):** Added cold-built per-target/per-class SoA range & bitmask indexing (`ImmutableStyleProvider.Indexing.cs` `356` LOC, `ImmutableStyleProvider.cs` `860` LOC), zero-copy base-only `in StyleOverride` cascade & `[InlineArray(8)]` `PublicClassRangeCache` (`ComponentStyleContext.cs` `310` LOC, `.Cascade.cs` `570` LOC, `.Indexed.cs` `615` LOC; `0` ABI/Rust changes), Path A public-API WebGPU M16 appearance/invalidation & O(1) `PaletteOnly` redraw wiring (`RaviaWebGpuHost.cs` `748` LOC, `RaviaWebGpuHost.Styling.cs` `555` LOC), single-exit `HighContrast` `255` opaque backdrop fallback parity (`WebGpuInstanceEmitter.M13.cs` `890` LOC, `.Helpers.cs` `520` LOC), zero-extra-arena `LaneAPerformanceProbe.cs` (`216` LOC) + upgraded `LaneAShowcasePage.cs` (`731` LOC), and `A9c-MF1`–`A9c-MF8` across `Ravia.Portable.Tests`, `Ravia.Tests`, and `Ravia.Web.Tests`. **Release (`RAVIA_ENFORCE_BENCH_CEILINGS=1`, 20 warmup / 100 samples, real `ImmutableStyleProvider`, `0 B` GC on all):** `NoStylesheet` `0.4525/0.4625 ms` (M16.0 `0.4525/0.4693`, ceiling `<=2.50`), `PaletteOnly` `0.0008/0.0008 ms` (M16.0 `0.0005/0.0006`, ceiling `<=0.10`), `GeometrySwitch_FullFx` `0.3281/0.3461 ms` (M16.0 `0.3568/0.3683`, ceiling `<=1.25`), `GeometrySwitch_1000` `1.1912/1.2702 ms` (M16.0 `1.3720/1.4325`, ceiling `<=3.50`), `ResponsiveXl_HoverFocus` indexed `2.1197 ms` vs unindexed `5.7162 ms` (**`2.70×` speedup**, `0 B` GC). **Gates:** `Ravia.Samples.M16` build (`0` warnings), `Ravia.Portable.Tests` `LaneAM16` (`24/24` PASS), `Ravia.Web.Tests` `LaneAM16|LaneAW6b|WebGpu` (`55/55` PASS), `Ravia.Tests` `LaneAM16|PreWave9M16|Wave9AM16|Wave9BM16` (`17/17` PASS), `dotnet format whitespace --verify-no-changes` (`0` diffs). **Review:** Round 2 `Lens A: clear`, `Lens B: clear`, `spec-auditor: met`. Full `make ci`, `make aot-check`, and `make docs` deferred to serial merge on `main`.

### [M17 Geometry and editing foundations](../milestones/m17.md)

[Design](../m17-geometry-editing.plan.md) · [review](../m17-geometry-editing.review.md) · [Wave 10 rules](README.md#waves-912-ownership). Use only the listed M17 paths plus this tracker, LaneAM17* tests and the LaneA sample route.

- [ ] **Wave 10A (`A10a` — `M17a`)** Geometry kernel. Start after M17.0 has merged and passed verification.
  - Design · [Geometry and bezier — Public geometry](../design/m17/geometry-and-bezier.md#public-geometry)
  - Implement value types, bounds, subdivision, closest points, length, intersections and containment. Compare endpoints, degenerate paths, self-crossings and randomized split equivalence. Verify T1, T2.
  - Scope: `src/Ravia.Geometry/`.
- [ ] **Wave 10B (`A10b` — `M17d`)** Geometry picking. Start after all of Wave 10A has merged and passed verification.
  - Design · [Geometry and bezier — Picking pipeline](../design/m17/geometry-and-bezier.md#picking-pipeline) · [Snapping selection history — Snap resolver](../design/m17/snapping-selection-history.md#snap-resolver)
  - Reject by bounds then run precise fill, stroke and anchor tests. Compare visible results with a brute-force oracle. Profile before adding an index. Verify T1, T2.
  - Scope: `src/Ravia.Geometry/Queries/`.
- [ ] **Wave 10D (`A10c` — `M17d.2`)** Spatial benchmarks. Start after all of Wave 10C has merged and passed verification.
  - Design · [Geometry and bezier — Picking pipeline](../design/m17/geometry-and-bezier.md#picking-pipeline)
  - Profile 1,000 shapes and 10,000 segments at several zooms. Compare allocations, query latency and approximation error to baseline. Keep linear scan unless measurements justify indexing. Verify T1, T7.
  - Scope: `src/Ravia.Geometry/Queries/, doc/benchmarks/m17-geometry.md`.

### [M18 Drawing, visualization and property inspection](../milestones/m18.md)

[Design](../m18-drawing-visualization.plan.md) · [review](../m18-drawing-visualization.review.md) · [Wave 11 rules](README.md#waves-912-ownership). Use only the listed M18 paths plus this tracker, LaneAM18* tests and the LaneA sample route.

- [ ] **Wave 11A (`A11a` — `M18a.1`)** Drawing document. Start after M18.0 has merged and passed verification.
  - Design · [Drawing — Application boundary](../design/m18/drawing.md#application-boundary)
  - Store stable shape and anchor IDs, ordered layers, local transforms, revisions and bounded edits. Verify group movement, hidden and locked filtering and undo without retaining frame data. Verify T1, T2.
  - Scope: `src/Ravia.Drawing/Document/`.
- [ ] **Wave 11B (`A11b` — `M18a.2`)** Drawing surface and tools. Start after all of Wave 11A has merged and passed verification.
  - Design · [Drawing — Tool protocol](../design/m18/drawing.md#tool-protocol) · [Drawing editor](../design/m18/drawing.md#drawing-editor-reference)
  - Preflight public Canvas budgets and verify the incomplete result when even the fallback cannot fit.
  - Build visible geometry into reusable Canvas paths. Route pointer and keyboard gestures to select, pan, pen, pencil, shape, text and custom tools. Verify tool cancellation and culling. Verify T1, T2.
  - Scope: `src/Ravia.Drawing/Surface/, src/Ravia.Drawing/Tools/`.
- [ ] **Wave 11C (`A11c` — `M18b`)** Bézier editor. Start after all of Wave 11B has merged and passed verification.
  - Design · [Drawing — Path editor](../design/m18/drawing.md#path-editor)
  - Add handle modes, exact insertion, break symmetry, deletion and path closing. Round-trip the defined SVG path subset. Use a tool-local overlay via the frozen interface. Verify T1, T2.
  - Scope: `src/Ravia.Drawing/Tools/, src/Ravia.Drawing/Paths/`.
- [ ] **Wave 11D (`A11d` — `M18a.3`)** Geometry capacity and profiling. Start after all of Wave 11C has merged and passed verification.
  - Design · [Drawing — Render and hit-test order](../design/m18/drawing.md#render-and-hit-test-order) · [Visualization — Dense data and third-party series](../design/m18/visualization.md#dense-data-and-third-party-series)
  - Validate clipped and cached submission with 1,000 shapes and 10,000 segments. Report overflow and fallback quality. Verify steady-state path rebuilding at several zooms. Verify T1, T7.
  - Scope: `src/Ravia.Drawing/Surface/, doc/benchmarks/m18-drawing.md`.

---

## 2. Copy-Paste Agent Prompts

### Wave 1 Prompt (`A1` — Lazy OS System-Font Fallback)

```text
You are working as the **Lane A (Native Engine & Global Typography)** agent in an isolated git worktree of Ravia UI (`.worktrees/lane-a`). Other agents are working concurrently in sibling worktrees on this same Mac.

Start by reading, in order:
1. AGENTS.md (and load `ravia-rust`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, and `implement-review-fix`)
2. doc/roadmap/flutter-parity-parallel-roadmap.md
3. doc/roadmap/lanes/README.md
4. doc/roadmap/lanes/lane-a-engine-typography-graphics.md
5. native/ravia_native/src/system_fonts.rs, atlas_fonts.rs, atlas.rs, atlas_rich.rs

Strict Multi-Agent Lane Boundaries:
- Edit ONLY `native/ravia_native/`, `src/Ravia.Gpu/` (only if an FFI test/diagnostic helper is needed; `0` C-ABI struct layout changes!), `tests/Ravia.Tests/LaneAW1FontFallbackTests.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneAW1Snippets.cs`, a dedicated Learn doc page if needed, and `doc/roadmap/lanes/lane-a-engine-typography-graphics.md`.
- Do NOT edit `ElementNode`/`Style` sizes, `src/Ravia.Compiler/`, `src/Ravia.Controls/`, `src/Ravia.Host*/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.
- Run fast lane-scoped checks ONLY (`cargo fmt --manifest-path native/Cargo.toml --all -- --check`, `cargo clippy --manifest-path native/Cargo.toml --all-targets -- -D warnings`, `cargo test --manifest-path native/Cargo.toml`, `make check-rust-mobile`, and `make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER=LaneAW1`). Do NOT run full `make ci` or `make aot-check` concurrently while sibling worktrees are active.

Mandatory Multi-Model Workflow (Wave 1 — Slice A1: Lazy 0-Dirty-RAM OS System-Font Fallback):
1. Run `plan-critique-loop` to draft `doc/plans/lane-a-w1-os-font-fallback.plan.md`. Spawn the fresh-context read-only `plan-critic` on a **different model** than your session (e.g. `gemini-4-neon-high` vs `gemini-4-carbon-high`) -> `doc/plans/lane-a-w1-os-font-fallback.review.md`. Present path options, lock `Closed decisions` with me, run `implementation-readiness-check` (**GO**), and STOP until I say implement.
2. After GO: implement `A1` (`0 B` steady-state GC, `0 B` startup dirty RAM, `<= 1,000` LOC per non-test file) with headless glyph/pixel tests for CJK, Arabic, Hebrew, Cyrillic, Devanagari, and Thai, plus an interactive showcase in `samples/` (e.g. `samples/Ravia.Samples.M1/` or assigned non-overlapping sample) as part of Definition of Done.
3. Run `fresh-context-review-loop` (`gemini-4-neon-high` Lens A + `gemini-4-carbon-high` Lens B parallel read-only reviewers, using lane-scoped Rust/C# tests during fix passes) + `spec-auditor`, tick `A1` in `lane-a-engine-typography-graphics.md`, and report ready for serial merge.
```

### Wave 2 Prompt (`A2` — Unicode BiDi/RTL Shaping & Per-Side Border Shaders)

```text
You are working as the **Lane A (Native Engine & Global Typography)** agent in `.worktrees/lane-a` (`A1` and the Pre-Wave-2 `TextDirection`/per-side border ABI header sync are merged on `main`).

Read `AGENTS.md`, `ravia-rust`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, `doc/roadmap/lanes/README.md`, and `doc/roadmap/lanes/lane-a-engine-typography-graphics.md`. Respect Lane A's directory boundaries and lane-scoped test rules.

Mandatory Multi-Model Workflow (Wave 2 — Slice A2: Unicode BiDi UAX #9, RTL Layout & Per-Side Border Shaders):
1. Run `plan-critique-loop` (`doc/plans/lane-a-w2-bidi-rtl-borders.plan.md`) with a contrasting model for `plan-critic`, covering `unicode-bidi` visual run reordering in `atlas_rich.rs`, `Ltr`/`Rtl`/`Auto` first-strong directionality, `TextAlign.Start`/`End`, mixed LTR+RTL selection & caret rects (`atlas_caret.rs`, `atlas_rich_query.rs`), RTL Taffy mirroring, and per-side border SDF rendering in `quad.wgsl`. Pass `implementation-readiness-check` (**GO**) and STOP until I say implement.
2. After GO: implement with `0 B` steady-state GC and `<= 1,000` LOC per non-test file, run `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor` + lane-scoped tests & `make check-rust-mobile`, tick `A2`, and stop for serial merge.
```

### Wave 3a Prompt (`A3a` — 2D `<Canvas>` Bezier Paths, Gradient Brushes & `DrawText`)

```text
You are working as the **Lane A (Native Engine & 2D Graphics)** agent in `.worktrees/lane-a`.

Read `AGENTS.md`, `ravia-rust`, `ravia-csharp`, `plan-critique-loop`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-a-engine-typography-graphics.md`.

Mandatory Multi-Model Workflow (Wave 3a — Slice A3a: Bezier `CanvasPath`, Gradient Brushes & `DrawText`):
1. Run `plan-critique-loop` (`doc/plans/lane-a-w3a-canvas-paths-text.plan.md`) with a contrasting model for `plan-critic`, covering zero-GC `CanvasPath` (`MoveTo`/`LineTo`/`QuadTo`/`CubicTo`/`ArcTo`/SVG path GPU tessellation), gradient brushes, blend modes, and `DrawText` on `CanvasDrawContext`. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` GC, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `A3a`, and stop for serial merge.
```

### Wave 3b Prompt (`A3b` — Animated GIF/WebP/APNG, `ASTC`/`BC7` & `Ravia.Lottie`)

```text
You are working as the **Lane A (Native Engine & Animated Media)** agent in `.worktrees/lane-a` (`A3a` is merged on `main`).

Read `AGENTS.md`, `ravia-rust`, `ravia-csharp`, `plan-critique-loop`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-a-engine-typography-graphics.md`.

Mandatory Multi-Model Workflow (Wave 3b — Slice A3b: Animated Images, Compressed GPU Assets & `Ravia.Lottie`):
1. Run `plan-critique-loop` (`doc/plans/lane-a-w3b-animated-images-lottie.plan.md`) with a contrasting model for `plan-critic`, covering demand-driven Animated GIF/WebP/APNG frame scheduling (`0.0%` idle CPU when paused/offscreen), `ASTC`/`BC7` GPU texture upload, and opt-in `Ravia.Lottie` (`thorvg`/`velato`). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` GC, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `A3b`, and stop for serial merge.
```

### Wave 4 Prompt (`A4` — `M11d` Zero-GC `<Image>` ThumbHash/BlurHash & First-Load Cross-Fade)

```text
You are working as the **Lane A (Images & GPU Animation)** agent in `.worktrees/lane-a` (`A1`–`A3b` are merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `ravia-rust`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m11.md` (`X5`), and `doc/roadmap/lanes/lane-a-engine-typography-graphics.md`. Note: independent Lane F (`M10` `Ravia.Three`) is a non-blocker; stay strictly within Lane A's owned paths (`src/Ravia/Images/`, `src/Ravia/Arena/FrameBuilderState.Images.cs`, `src/Ravia.Gpu/`, and `native/ravia_native/` only if shader mix is needed—keep `ElementNode == 256 B` unchanged!).

Mandatory Multi-Model Workflow (Wave 4 — Slice A4 / M11d: Zero-GC `<Image>` ThumbHash/BlurHash Placeholders & First-Load Cross-Fade):
1. Run `plan-critique-loop` (`doc/plans/lane-a-w4-image-thumbhash-transitions.plan.md`) with a contrasting model for `plan-critic`, covering zero-GC `stackalloc byte[32 * 32 * 4]` ThumbHash & BlurHash decoders uploaded via `ravia_image_upload_rgba8`, `ImageSlotTable` async-vs-warm-hit tracking so synchronous LRU cache hits never flicker, `AnimationPool` GPU cross-fade (`TransitionMs`, respecting `AccessibilityPreferences.PrefersReducedMotion` & `0.0%` idle CPU once settled), and an interactive gallery showcase in `samples/Ravia.Samples.M2a2/`. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `0` `ElementNode` size growth, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `A4`, and stop for two-approval landing on `main`.
```

### Wave 5A Prompt (`A5a` — `M12a.1` `Ravia.WebGpu` Glyph/Emoji Atlas, Images & Full Layout/Shader Parity)

```text
You are working as the **Lane A (WebGPU Engine & Graphics)** agent in `.worktrees/lane-a` (`A1`–`A4` are merged on `main`). Sibling lanes `B6a` (`src/Ravia.Compiler/`, `src/Ravia.Web/Rendering/`) and `D5a` (`src/Ravia.Web/Bridges/`) may run concurrently; independent `Lane F` (`M10`) and separate `M9` (Windows/Linux) are non-blockers.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m12.md` (`W1`), `src/Ravia.WebGpu/`, and `doc/roadmap/lanes/lane-a-engine-typography-graphics.md`.
Strict Boundaries: edit ONLY `src/Ravia.WebGpu/`, `tests/Ravia.Web.Tests/LaneAW5a*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneAW5aSnippets.cs`, `samples/Ravia.Samples.M7d.Web/Showcases/WebGpuAtlasShowcase.ravia` (+ `.ravia.cs`, isolated showcase per Option 0A — do NOT touch `Program.cs`, `WebShowcaseApp.ravia`, `BrowserShowcaseApp.ravia`, or `.csproj`), and this file. Do NOT edit `src/Ravia.Web/`, `src/Ravia.Compiler/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.

Mandatory Multi-Model Workflow (Wave 5A — Slice A5a / M12a.1: `Ravia.WebGpu` Glyph/Emoji Atlas, Images & Layout/Shader Parity):
1. Run `plan-critique-loop` (`doc/plans/lane-a-w5a-webgpu-atlas-images-layout.plan.md`) with a contrasting model for `plan-critic`, locking fork `W1` (`OffscreenCanvas` OS-shaped HiDPI glyph & color-emoji shelf atlas on `binding(2)`/`binding(6)` + `createImageBitmap` `<Image>`/`<SvgImage>`/`<Icon>`/`ThumbHash` upload on `binding(4)`/`group(1)` with bounded VRAM LRU) and full `WebGpuFlexLayout` / `WebGpuInstanceEmitter` parity (CSS Grid, `FlexWrap`, `ScrollView`, gradients, clips, transforms, opacity). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state C# GC, `<= 1,000` LOC per non-test file), verify with `make test-lane PROJECT=tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj FILTER=LaneAW5a`, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `A5a`, and stop for serial landing on `main`.
```

### Wave 5B Prompt (`A5b` — `M12a.2` `Ravia.WebGpu` 2D `<Canvas>`, Full Input/IME & Lifecycle Recovery)

```text
You are working as the **Lane A (WebGPU Engine & Input)** agent in `.worktrees/lane-a` (`A5a` is merged on `main`). Sibling lanes `B6b` (`src/Ravia.Web/Rendering/`) and `C5a` (`src/Ravia.Controls/`, `src/Ravia.Navigation/`) may run concurrently.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m12.md`, `src/Ravia.WebGpu/`, and `doc/roadmap/lanes/lane-a-engine-typography-graphics.md`.

Mandatory Multi-Model Workflow (Wave 5B — Slice A5b / M12a.2: `Ravia.WebGpu` 2D `<Canvas>`, Full Input/IME & Lifecycle Recovery):
1. Run `plan-critique-loop` (`doc/plans/lane-a-w5b-webgpu-canvas-input-ime.plan.md`) with a contrasting model for `plan-critic`, covering 2D `<Canvas>` vector draw-list rendering, wheel/touch scroll physics, pointer capture/drag/pinch, keyboard focus + hidden `<input>`/`<textarea>` browser IME overlay for `<TextInput>`/`<TextArea>`, CSS cursors, `device.lost` recovery, and `document.visibilitychange` background VRAM purge (`0.0%` idle CPU). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `<= 1,000` LOC), verify with `make test-lane PROJECT=tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj FILTER=LaneAW5b`, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `A5b`, and stop for serial landing on `main`.
```

### Wave 6A Prompt (`A6a` — `M13a.1` Native WGSL Liquid/Fluted Glass, Mesh Gradients, Procedural FX, 2.5D Light Pass, Compute & EDR)

```text
You are working as the **Lane A (Native GPU Visual Effects, Lighting & Compute)** agent in `.worktrees/lane-a` (`M12` Waves 5A–5D and the `Pre-Wave-6` `NodeEffectExt`/`GpuFxDescriptor`/compute ABI header sync are merged on `main`). Sibling lanes `B7a` (`src/Ravia.Compiler/`, `src/Ravia.Web/Rendering/`) and `D6a` (`src/Ravia.Host*/`, `src/Ravia.Bridge*/`) may run concurrently; independent `Lane F` (`M10`) and separate `M9` (Windows/Linux) are non-blockers.

Read `AGENTS.md`, `ravia-rust`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m13.md` (`FX1`–`FX4`, `FX6`), `native/ravia_native/src/gpu/blur_pass.rs`, `native/ravia_native/src/shaders/{primitives,blur_kawase}.wgsl`, and `doc/roadmap/lanes/lane-a-engine-typography-graphics.md`.
Strict Boundaries: edit ONLY `native/ravia_native/`, `src/Ravia.Gpu/`, `src/Ravia/Viewports/`, `samples/Ravia.Samples.M3a/`, `tests/Ravia.Tests/LaneAW6a*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneAW6aSnippets.cs`, and this file. Keep `ElementNode == 256 B` and `NodeEffectExt == 32 B` unchanged!

Mandatory Multi-Model Workflow (Wave 6A — Slice A6a / M13a.1: Native WGSL Liquid/Fluted Glass, Mesh Gradients, Procedural FX, 2.5D Light Pass, Compute & EDR):
M13 compatibility check for M14 — When an effect capability is absent, skip GPU-only work and resolve a legible base fill with no extra animation ticks.
1. Run `plan-critique-loop` (`doc/plans/lane-a-w6a-native-fx-glass-light-compute.plan.md`) using `gemini-4-neon-high` for `plan-critic`, locking forks `FX2`/`FX4`/`FX6` (analytical SDF bezel refraction, dispersion, fluted glass, Fresnel bevel rim & grain in `blur_kawase.wgsl`; 2D Mesh Gradients, Dither/Grain, Inner Shadows & Shimmer/Border-Beam in `primitives.wgsl`; deterministic `(TimeSeconds, Seed)` procedural WGSL shaders `fx_pass.rs`; scoped 2.5D SDF sphere-traced light pass `light_pass.rs`; `<GpuViewport>` WGSL Compute dispatch & opt-in Apple Metal `Rgba16Float` EDR; plus an interactive compute/FX/EDR showcase in `samples/Ravia.Samples.M3a/`). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `0.0%` idle CPU when static/settled or under `ReducedMotion`, `<= 1,000` LOC per non-test file), verify with `cargo test --manifest-path native/Cargo.toml`, `cargo clippy --manifest-path native/Cargo.toml --all-targets -- -D warnings`, `make check-rust-mobile`, and `make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER=LaneAW6a`, converge `fresh-context-review-loop` (`gemini-4-neon-high` Lens A + `gemini-4-neon-high` Lens B) + `spec-auditor`, tick `A6a`, and stop for serial landing on `main`.
```

### Wave 6B Prompt (`A6b` — `M13a.2` `Ravia.WebGpu` Visual FX, `<LightScene>` & Compute Parity)

```text
You are working as the **Lane A (`Ravia.WebGpu` Visual FX & Compute Parity)** agent in `.worktrees/lane-a` (`A6a`, `B7a`, and `D6a` are merged on `main`). Sibling lanes `C6a` (`src/Ravia.Fx/`, `samples/Ravia.Samples.M4b/`) and `E6a` (`src/Ravia.Cli/`, `src/Ravia.Testing/`, `src/Ravia.Diagnostics/`) may run concurrently.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m13.md` (`FX7`), `src/Ravia.WebGpu/`, and `doc/roadmap/lanes/lane-a-engine-typography-graphics.md`.
Strict Boundaries: edit ONLY `src/Ravia.WebGpu/`, `tests/Ravia.Web.Tests/LaneAW6b*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneAW6bSnippets.cs`, and this file.

Mandatory Multi-Model Workflow (Wave 6B — Slice A6b / M13a.2: `Ravia.WebGpu` Liquid Glass, Procedural FX, `<LightScene>` & Compute WGSL Parity):
1. Run `plan-critique-loop` (`doc/plans/lane-a-w6b-webgpu-fx-glass-light-compute.plan.md`) using `gemini-4-neon-high` for `plan-critic`, porting `A6a`'s segmented Dual-Kawase + Liquid/Fluted Glass refraction, Mesh Gradients, Dither/Grain, Inner Shadows, Shimmer, procedural WGSL passes, scoped 2.5D SDF `<LightScene>`, and WebGPU compute viewport dispatch into `src/Ravia.WebGpu/`, plus a `visual-fx-glass-light` scenario group for `make verify-web-parity`. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state C# GC, `<= 1,000` LOC), verify with `make test-lane PROJECT=tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj FILTER=LaneAW6b`, converge `fresh-context-review-loop` (`gemini-4-neon-high` Lens A + `gemini-4-neon-high` Lens B) + `spec-auditor`, tick `A6b`, and stop for serial landing on `main`.
```

### Wave 7A prompt (`A7a` — Headless `tiny-skia` prototype)

```text
Run Lane A slice A7a (M14a.1) once the M14.0 types and fixtures have landed. Read AGENTS.md, doc/roadmap/lanes/README.md, doc/roadmap/milestones/m14.md and this lane tracker. Follow the planning, readiness, review and serial merge rules in the lane playbook.

Share layout, glyph masks and paint order before GPU uploads. Draw the fixture form with text, a clipped rounded box and a decoded image into reusable CPU memory. Verify stride, alpha and bounds, CPU-only capture and an unchanged GPU reference. D7a and E7a use fixtures until integration.

Limit product changes to native/ravia_native/ and src/Ravia.Gpu/. Include a runnable samples/Ravia.Samples.M14/A/ page, tests/Ravia.Tests/LaneAW7a*.cs and a dedicated Learn snippet. Keep shared contracts, routes and packaging with the coordinator. Track this slice here and in doc/plans/.
```

### Wave 7B prompt (`A7b` — 2D coverage and native adapter retries)

```text
Run Lane A slice A7b (M14a.2) after the Wave 7A benchmark review. Read AGENTS.md, doc/roadmap/lanes/README.md, doc/roadmap/milestones/m14.md and this lane tracker. Follow the planning, readiness, review and serial merge rules in the lane playbook.

Complete the M14 compatibility matrix, including BiDi, emoji, paths, transforms, clipping and image lifetime. Bound caches and optimize measured bottlenecks. Expose bounded per-adapter attempts and report the actual device class to D7b. Test failed device creation, unsupported formats, CPU pixels and GPU regressions.

Limit product changes to native/ravia_native/ and src/Ravia.Gpu/. Include a runnable samples/Ravia.Samples.M14/A/ page, tests/Ravia.Tests/LaneAW7b*.cs and a dedicated Learn snippet. Keep shared contracts, routes and packaging with the coordinator. Track this slice here and in doc/plans/.
```

### Wave 8A prompt (`A8a` — Component and fragment ownership)

```text
Take Lane A, A8a (M15a) only. Confirm M15.0 has merged and passed verification before starting.
Read doc/roadmap/design/m15/component-authoring.md#author-contract and doc/roadmap/design/m15/razor-and-fragments.md#walk-a-forwarded-template. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
M15 compatibility check: Test insertion-site cascading markers, callback ownership and cache invalidation independently.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Enter owners for mounted renders and both fragment thunks. Prove restoration through cache, throw and repeated items. Show parent-owned actions inside a child. T1, T2, T7.
Verify the LaneA showcase in samples/Ravia.Samples.M15. Keep the existing Render signature. Use filtered make test-lane checks and leave full gates to serial integration.
Record evidence, review verdict and outstanding checks in this lane.
```

### Wave 8B prompt (`A8b` — Scoped Canvas drawing)

```text
Take Lane A, A8b (M15d) only. Confirm all of Wave 8A has merged and passed verification before starting.
Read doc/roadmap/design/m15/component-authoring.md#a-third-party-drawing-control. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Verify remaining commands, points, gradients and UTF-8 bytes from an external consumer, including an exact fit and a rejected batch followed by fallback.
M15 compatibility check: Prove external drawing controls can use public metadata with no internal access.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Implement exclusive Canvas drawing and balanced disposal. Show two independently measured canvases with drag and keyboard input. Test copies, failed opens and CPU/GPU equivalence. T5, T7.
Verify the LaneA showcase in samples/Ravia.Samples.M15. Keep the existing Render signature. Use filtered make test-lane checks and leave full gates to serial integration.
Record evidence, review verdict and outstanding checks in this lane.
```

### Wave 9A prompt (`A9a` — Typed style runtime)

```text
Take Lane A, A9a (M16a.1) only after M16.0 is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m16/stylesheet-language.md#grammar-and-property-inventory and doc/roadmap/design/m16/style-resolution.md#merge-algorithm. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m16.md, doc/roadmap/m16-global-styling.plan.md, its review, and the M16 queue in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia/Styling/, src/Ravia/Primitives/StyleOverride*.cs plus assigned tests, showcase and tracker.
Implement the immutable provider lookup, typed property masks, explicit clears and no-provider fast path against frozen fixtures. Compare the resolved fields for p-4 plus px-5 and border-0.
Verify T1, T2 and samples/Ravia.Samples.M16/LaneA/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 9B prompt (`A9b` — Context and invalidation)

```text
Take Lane A, A9b (M16a.2) only after Wave 9A and M9c.1 and M9c.2 are merged and verified. Confirm the post-plugin base in doc/roadmap/milestones/m9.md §3.
Read doc/roadmap/design/m16/style-resolution.md#merge-algorithm and doc/roadmap/design/m16/runtime-appearance.md#invalidation-protocol. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m16.md, doc/roadmap/m16-global-styling.plan.md, its review, and the M16 queue in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia/Arena/, src/Ravia/Components/ plus assigned tests, showcase and tracker.
Wire lookup to the builder, scope checkpoints, primitive emission and component cache. Prove an authored fragment inherits the visual scope at its insertion point. Count cache hits, remeasures and paints.
Verify T2, T4 and samples/Ravia.Samples.M16/LaneA/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 9D prompt (`A9c` — Style performance)

```text
Take Lane A, A9c (M16a.3) only after all of Wave 9C is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m16/style-resolution.md#merge-algorithm and doc/roadmap/design/m16/runtime-appearance.md#invalidation-protocol. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m16.md, doc/roadmap/m16-global-styling.plan.md, its review, and the M16 queue in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia/Styling/, src/Ravia.WebGpu/ plus assigned tests, showcase and tracker.
Profile 1,000 styled controls and repeated switches. Compare unstyled app, palette-only redraw, layout-changing system and effects fallbacks against the baseline.
Verify T4, T7 and samples/Ravia.Samples.M16/LaneA/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 10A prompt (`A10a` — Geometry kernel)

```text
Take Lane A, A10a (M17a) only after M17.0 is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m17/geometry-and-bezier.md#public-geometry. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m17.md, doc/roadmap/m17-geometry-editing.plan.md, its review, and the M17 queue in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Geometry/ plus assigned tests, showcase and tracker.
Implement value types, bounds, subdivision, closest points, length, intersections and containment. Compare endpoints, degenerate paths, self-crossings and randomized split equivalence.
Verify T1, T2 and samples/Ravia.Samples.M17/LaneA/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 10B prompt (`A10b` — Geometry picking)

```text
Take Lane A, A10b (M17d) only after all of Wave 10A is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m17/geometry-and-bezier.md#picking-pipeline and doc/roadmap/design/m17/snapping-selection-history.md#snap-resolver. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m17.md, doc/roadmap/m17-geometry-editing.plan.md, its review, and the M17 queue in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Geometry/Queries/ plus assigned tests, showcase and tracker.
Reject by bounds then run precise fill, stroke and anchor tests. Compare visible results with a brute-force oracle. Profile before adding an index.
Verify T1, T2 and samples/Ravia.Samples.M17/LaneA/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 10D prompt (`A10c` — Spatial benchmarks)

```text
Take Lane A, A10c (M17d.2) only after all of Wave 10C is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m17/geometry-and-bezier.md#picking-pipeline. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m17.md, doc/roadmap/m17-geometry-editing.plan.md, its review, and the M17 queue in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Geometry/Queries/, doc/benchmarks/m17-geometry.md plus assigned tests, showcase and tracker.
Profile 1,000 shapes and 10,000 segments at several zooms. Compare allocations, query latency and approximation error to baseline. Keep linear scan unless measurements justify indexing.
Verify T1, T7 and samples/Ravia.Samples.M17/LaneA/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 11A prompt (`A11a` — Drawing document)

```text
Take Lane A, A11a (M18a.1) only after M18.0 is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m18/drawing.md#application-boundary. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m18.md, doc/roadmap/m18-drawing-visualization.plan.md, its review, and the M18 queue in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Drawing/Document/ plus assigned tests, showcase and tracker.
Store stable shape and anchor IDs, ordered layers, local transforms, revisions and bounded edits. Verify group movement, hidden and locked filtering and undo without retaining frame data.
Verify T1, T2 and samples/Ravia.Samples.M18/LaneA/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 11B prompt (`A11b` — Drawing surface and tools)

```text
Take Lane A, A11b (M18a.2) only after all of Wave 11A is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m18/drawing.md#tool-protocol and doc/roadmap/design/m18/drawing.md#drawing-editor-reference. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Preflight public Canvas budgets and verify the incomplete result when even the fallback cannot fit.
Read AGENTS.md, doc/roadmap/milestones/m18.md, doc/roadmap/m18-drawing-visualization.plan.md, its review, and the M18 queue in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Drawing/Surface/, src/Ravia.Drawing/Tools/ plus assigned tests, showcase and tracker.
Build visible geometry into reusable Canvas paths. Route pointer and keyboard gestures to select, pan, pen, pencil, shape, text and custom tools. Verify tool cancellation and culling.
Verify T1, T2 and samples/Ravia.Samples.M18/LaneA/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 11C prompt (`A11c` — Bézier editor)

```text
Take Lane A, A11c (M18b) only after all of Wave 11B is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m18/drawing.md#path-editor. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m18.md, doc/roadmap/m18-drawing-visualization.plan.md, its review, and the M18 queue in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Drawing/Tools/, src/Ravia.Drawing/Paths/ plus assigned tests, showcase and tracker.
Add handle modes, exact insertion, break symmetry, deletion and path closing. Round-trip the defined SVG path subset. Use a tool-local overlay via the frozen interface.
Verify T1, T2 and samples/Ravia.Samples.M18/LaneA/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 11D prompt (`A11d` — Geometry capacity and profiling)

```text
Take Lane A, A11d (M18a.3) only after all of Wave 11C is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m18/drawing.md#render-and-hit-test-order and doc/roadmap/design/m18/visualization.md#dense-data-and-third-party-series. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m18.md, doc/roadmap/m18-drawing-visualization.plan.md, its review, and the M18 queue in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Drawing/Surface/, doc/benchmarks/m18-drawing.md plus assigned tests, showcase and tracker.
Validate clipped and cached submission with 1,000 shapes and 10,000 segments. Report overflow and fallback quality. Verify steady-state path rebuilding at several zooms.
Verify T1, T7 and samples/Ravia.Samples.M18/LaneA/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```
