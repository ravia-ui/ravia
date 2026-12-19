# Lane A — Native Engine, Global Typography & 2D Vector Graphics

| | |
|---|---|
| **Status** | ⬜ M15 queued · ✅ Complete through `M14` (`A1`–`A7b`) — all macOS/iOS/Android/Web/headless slices shipped on `main` (Windows & Linux moved to [Lane G](lane-g-windows-host.md) / [Lane H](lane-h-linux-host.md)) |
| **Next after alpha.5** | ⬜ [M15](../milestones/m15.md) · A8a → A8b |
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

- [ ] **Wave 8A (`A8a` — `M15a`)** Component and fragment ownership. Start after M15.0 has merged and passed verification.
  - Enter owners for mounted renders and both fragment thunks. Prove restoration through cache, throw and repeated items. Show parent-owned actions inside a child. T1, T2, T7.
- [ ] **Wave 8B (`A8b` — `M15d`)** Scoped Canvas drawing. Start after all of Wave 8A has merged and passed verification.
  - Implement exclusive Canvas drawing and balanced disposal. Show two independently measured canvases with drag and keyboard input. Test copies, failed opens and CPU/GPU equivalence. T5, T7.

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
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Enter owners for mounted renders and both fragment thunks. Prove restoration through cache, throw and repeated items. Show parent-owned actions inside a child. T1, T2, T7.
Verify the LaneA showcase in samples/Ravia.Samples.M15. Keep the existing Render signature. Use filtered make test-lane checks and leave full gates to serial integration.
Record evidence, review verdict and outstanding checks in this lane.
```

### Wave 8B prompt (`A8b` — Scoped Canvas drawing)

```text
Take Lane A, A8b (M15d) only. Confirm all of Wave 8A has merged and passed verification before starting.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-a-engine-typography-graphics.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Implement exclusive Canvas drawing and balanced disposal. Show two independently measured canvases with drag and keyboard input. Test copies, failed opens and CPU/GPU equivalence. T5, T7.
Verify the LaneA showcase in samples/Ravia.Samples.M15. Keep the existing Render signature. Use filtered make test-lane checks and leave full gates to serial integration.
Record evidence, review verdict and outstanding checks in this lane.
```
