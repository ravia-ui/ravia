# Ravia UI — Progress

This file is the **hand-over between sessions**. A new session reads it first (after [`AGENTS.md`](../../AGENTS.md)) to know what is done, what is in flight, and what comes next.

Rules:

- Keep it current and short: facts, status, and pointers, not explanations already in other documents.
- Mark items `[x]` only when they are done **and verified** (`make ci`, `make aot-check`, `make docs` pass as applicable).
- Milestone detail (slices, steps, work found during planning, decisions) lives in one file per milestone under [`milestones/`](milestones/); this file keeps the snapshot, cross-milestone known issues, and the session log.
- Newest session log entry on top. Keep at most the last 5 entries; older detail lives in git history.
- §5 holds only issues that affect day-to-day work now; issues for later milestones live in [`known-issues-later.md`](known-issues-later.md).

---

## 1. Snapshot

| | |
|---|---|
| **Updated** | 2026-12-06 (**`M5b.2`** 2D Virtualized Sticky-Header `<DataGrid>` & Automatic FLIP `transition-layout` Motion shipped & pushed at `d809e8b`) |
| **Branch** | `main` |
| **Last commit** | `d809e8b` Add 2D virtualized DataGrid and FLIP transition-layout motion support |
| **Uncommitted** | `doc/roadmap/` post-commit handoff sync only (working tree was clean at `d809e8b`). |
| **Current milestone** | **M5 🟡 In progress** ([`m5.md`](milestones/m5.md): §0 forks `R1`–`R10` locked; `M5a.1` ✅ `43480e7`; `M5a.2` ✅ `7210ca5`/`4b990bd`; `M5b.1` ✅ `6048b90`/`0c8c2ca`; `M5b.2` ✅ `d809e8b`; `M5c.1`–`M5d` not started). |
| **Next step** | Plan **`M5c.1`** (`Ravia.Maps` 2D Slippy Map, GPX Polylines, `.ravia` Markers & Static Export — reference tile/style server `https://maps.spotgide.com/styles/Spotgide/style.json`) — or independent parallel **`M5d`** (`Ravia.A2Ui`) — with `plan-critique-loop` |
| **Tests** | At `d809e8b` (`M5b.2`): `make ci` PASS (`fmt-check` clean, `lint` `0` compiler/analyzer/trim/AOT/Clippy warnings, `605/605` C# tests [`375` `Ravia.Tests`, `183` `Ravia.Compiler.Tests`, `47` `Ravia.LanguageServer.Tests`] at `90.20%` merged line coverage [`75,806/84,041`], `107/107` Rust tests at `91.99%` line / `94.84%` function coverage); `make check-rust-mobile` PASS (`aarch64-apple-ios`, `aarch64-apple-ios-sim`, `aarch64-linux-android` `0` warnings); `make docs` PASS (`docfx metadata --warningsAsErrors` `0` warnings, `512` API pages, `557` Starlight pages built); `ravia preview --fail-on-lint` PASS down to `260×700` (`0` violations); Release NativeAOT `Ravia.Samples.M4b` publish (`0` trim/AOT warnings, `8.64 ms` swapchain init, `17.19 ms` first frame, `draw_calls=1`, `3.018 ms` mean @ `2048×1360` Retina, `0 B` GC / 120f, `0` live idle frames, active Retina `60.95 MiB < 64 MiB`; live macOS idle `phys_footprint` fluctuated at `58.27–60.61 MiB` alongside `35.92 MiB` on untouched `M0` per §5 WindowServer/Metal note); `ravia-code-review` (`verdict: clear`), `spec-auditor` (`Verdict: met`), external code review applied (`RAV037` nested unkeyed-loop check), live macOS resize FLIP snap fix + Rust `AvailableSpace::MinContent` narrow-viewport fix; `0` ABI struct-size changes (`ElementNode == 256 B`, `Style == 212 B`, `NodeExt == 32 B`, `PrimitiveInstance == 80 B`, `CanvasCommand == 64 B`, `FramePacket == 176 B`); max non-test file `985` LOC (`≤ 1,000`). |
| **Quality gate** | `make ci` (plus `make aot-check` and `make docs` on AOT/API/doc changes) |

## 2. Milestones

| Milestone | Status |
|---|---|
| Design documentation (`doc/01`–`doc/05`, `doc/roadmap/`) | ✅ Done (unified roadmap v1.10 2026-12-03; detailed plans/trackers through `M4`, `M5`–`M7` outlined against `pt_app`, `Spotgide-Blazor` & `gastro-support` reference benchmarks) |
| **M0** Walking skeleton | ✅ Done (`b6674ec`; [plan](../plans/m0-walking-skeleton.plan.md)) |
| **M1** Roslyn `.razor` compiler & reactive core | ✅ Done (`febfc1d`; [M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) |
| **M2** Core controls, macOS bridge, bare mobile hosts & `.ravia` LSP | ✅ Done (`3c159f5`, `f63de74`, `5c178e4`, `3799010`, `202abdc`; [M2a](../plans/m2a-core-controls.plan.md), [M2a2](../plans/m2a2-images-and-ime.plan.md), [M2b](../plans/m2b.plan.md), [M2c](../plans/m2c.plan.md), [LSP/Rider](../plans/ravia-lsp-rider.plan.md)) |
| **M3** `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments | ✅ Done — [details](milestones/m3.md) (`M3a` `1a21701`/`9fb86fb` ✅, `M3b` `6597ec8` ✅, `M3b.2` `0e20134` ✅) |
| **M4** Blazor app DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries | ✅ Done — [details](milestones/m4.md) (`c562a8a`, `314a474`, `847c48e`, `e501168`, `de4d8f4`, `2a861d7`, `751d045`, `83d5b2b`, `5eaad46`, `65034ba`) |
| **M5** Studio canvas, variable fonts, 2D `<Canvas>`, gestures, `Ravia.Maps` & `Ravia.A2Ui` | 🟡 In progress — [details](milestones/m5.md) (`§0` locked `R1`–`R10`; `M5a.1` ✅ `43480e7`; `M5a.2` ✅ `7210ca5`/`4b990bd`; `M5b.1` ✅ `6048b90`/`0c8c2ca`; `M5b.2` ✅ `d809e8b`; `M5c.1`–`M5d` not started) |
| **M6** Extensible `Ravia.Bridge`, Native Swift/Kotlin/Rust Plugins & `pt_app` rewrite | ⬜ Outline only — needs `milestones/m6.md` grounded against `pt_app` & `pt-engine` before starting |
| **M7** Windows/Linux desktop hosts & Phase-2 Web | ⬜ Outline only — needs `milestones/m7.md` before starting |

Milestone scope and "done when": [`doc/roadmap/roadmap.md`](roadmap.md).

## 3. Done

### Documentation (in `doc/` and `learn/`)

- [x] Core architecture & vision docs (`doc/01`–`doc/05`, [`doc/README.md`](../README.md))
- [x] Unified roadmap v1.10 (`M0`–`M7`, anchored to three real-world benchmarks — `pt_app` Flutter+Rust, `Spotgide-Blazor` Blazor+MAUI+Web, and `gastro-support` Flutter+ASP.NET Core .NET 11 — covering multi-platform templates / `.ravia` debugging / `[RaviaPreview]`, unified `IRaviaDriver` live-app E2E & Live Visual Tree/MCP tooling, 5-layer zero-GC UI animations, tablet-first progressive/responsive layouts, 4-tier external `.ravia` component library & Swift/Kotlin/Rust native plugin ecosystem, `Ravia.MapLibre`, `<DataGrid>`, `<SelectionArea>`, `<SvgImage>`, color emoji / `<RichText>` / gradients, `IWebAuthenticator` / deep links / `IPrintService`, and `M5d` `Ravia.A2Ui` v1.0 generative UI renderer) ([`roadmap.md`](roadmap.md))
- [x] Ravia UI Learn documentation site (`learn/`, DocFX + Astro Starlight + compile-checked `learn/snippets/`, `f63de74`)

### Milestone details

Shipped & active milestone detail lives in [`milestones/`](milestones/) and locked plans live in [`../plans/`](../plans/):

- **M0 — Walking skeleton:** ✅ `b6674ec` ([plan](../plans/m0-walking-skeleton.plan.md)) — macOS `wgpu` Metal host, 4 MB Ping-Pong `FrameArena`, `taffy` Flexbox, single-pass SDF + glyph atlas, NativeAOT `< 35 MB`, `0 B` GC
- **M1 — `.razor` compiler & reactive core:** ✅ `febfc1d` ([M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) — Roslyn `IIncrementalGenerator`, compile-time Tailwind, `ComponentHost`, subtree memoization, `Debug` Hot Reload, spring animations
- **M2 — Core controls, macOS bridge, mobile hosts & `.ravia` LSP:** ✅ `3c159f5`, `5c178e4`, `3799010`, `202abdc` — `<ScrollView>`, `<Virtualize>`, `<Popover>`, `<Tooltip>`, `<TextInput>` + IME, `<Image>` LRU, macOS `Ravia.Bridge` + VoiceOver, bare iOS/Android hosts + `Ravia.Bridge.MauiEssentials` + safe areas, `.ravia` extension + `Ravia.LanguageServer` + Rider plugin
- **M3 — `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments:** ✅ `1a21701`, `9fb86fb`, `6597ec8`, `0e20134` ([`m3.md`](milestones/m3.md)) — `<GpuViewport>`, zero-copy YUV `<VideoSurface>` + `<NativeHost>` DRM underlay, zero-GC `RenderFragment` / `RenderFragment<TContext>`, 50-bit `StyleOverride`, blittable `UiCommand`, and built-in `<Video>` / `<VideoScrubber>` controls
- **M4 — Blazor App DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries:** ✅ `c562a8a`..`65034ba` ([`m4.md`](milestones/m4.md)) — dynamic `Style`, `#line` `.ravia` breakpoints, `[CascadingParameter]`, responsive `sm:`–`xl:` + `ViewportInfo`/`BreakpointEpoch`, `Observe(...)`, `@bind`, post-layout GPU `VisualEffect` transitions, CSS Grid, `<Icon>`, SDF tap-ripple, `<AnimatedPresence>`, `<TextArea>`, `Ravia.Navigation` + leave guards + nested shells, 16 `Ravia.Controls` + `<Form>`, `Ravia.Testing` (`IRaviaDriver`, `RaviaTestHost`, `VisualLinter`), `Ravia.Diagnostics` + MCP + `RaviaRemoteDriver`, `Ravia.App` + `Ravia.Templates` (`dotnet new ravia` & `ravialib`) + `[RaviaPreview]` + `src/Ravia.Cli`, `_Imports.ravia`, `[assembly: RaviaAssetPackage]`, custom `@theme` + GPU `/opacity`, compile-time Constructor DI & `[RaviaScoped]`, reactive `ILocalization`, and NuGet `.xml` LSP docs

## 4. Next

The active milestone's remaining steps live in its progress file; this list holds only the next one or two concrete steps.

- [ ] **Plan `M5c.1` (`Ravia.Maps` — 2D Slippy Map, GPX Polylines, `.ravia` Markers & Static Export)** using `plan-critique-loop` ([`m5.md`](milestones/m5.md) §1), referencing the user's map tile/style server at `https://maps.spotgide.com/styles/Spotgide/style.json`
- [ ] *(Optional parallel alternative)* **Plan `M5d` (`Ravia.A2Ui` — A2UI v1.0 Generative UI Renderer)** using `plan-critique-loop` ([`m5.md`](milestones/m5.md) §1)

## 5. Known issues and open points

Issues that affect day-to-day work now. Cross-milestone items deferred to `M5`–`M7` and public release live in [`known-issues-later.md`](known-issues-later.md).

| Item | Notes |
|---|---|
| `M0` & `M2b` NativeAOT idle `phys_footprint` on macOS (`make aot-check`) | `Ravia.Samples.M0` fluctuates around `33.13–35.31 MiB` vs its `35.00 MiB` gate depending on macOS WindowServer/Metal state (while passing `0` warnings, `0 B` GC, `0` idle frames, `1.55 ms` mean Retina frame time; `M3b` improved to `49.74–51.44 MiB < 56 MiB`). `M2b` (`MacOsBridge.CreateDefault` + `NSApplication.mainMenu`) previously measured `39.86 MiB` vs `35 MiB`. Profile `M0` with `vmmap -summary` before adjusting gates or trimming baseline allocations. |
| Mobile `.NET` SDK paths in JetBrains Rider (`RaviaUi.slnx`) | `Ravia.Host.iOS`, `Ravia.Host.Android`, `Ravia.Bridge.MauiEssentials`, and `Ravia.Samples.M2c.{iOS,Android}` build directly in `RaviaUi.slnx` (`net11.0-ios` Xcode `27.2`, `net11.0-android` API `37.0`). In Rider, ensure *Settings → Build, Execution, Deployment → Android* points to `~/Library/Android/sdk` and *Apple Platforms* points to `/Applications/Xcode-27.2.0.app`. |
| NuGet `Ravia` / `Ravia.*` name reservation | Reminder from `doc/05`: publish an alpha placeholder and reserve the `Ravia.*` package prefix on NuGet.org before public announcement (tracked for `M6c` or earlier at user discretion). |

## 6. Working locally

Standard commands from the repository root (`make help` lists every target):

- `make ci` — full gate (`fmt-check`, `lint`, `coverage` ≥ 90% C# & Rust, `0 B` GC checks)
- `make aot-check` — Release `PublishAot=true` verification
- `make docs` — DocFX metadata + Astro Starlight + compile-checked `learn/snippets/`
- `make check-rust-mobile` — cross-check `native/ravia_native` for iOS, iOS Simulator, and Android

## 7. Session log

### 2026-12-06 — Shipped & pushed `M5b.2` (2D Virtualized Sticky-Header `<DataGrid>` & Automatic FLIP `transition-layout` Motion, `d809e8b`)

- Planned and locked `M5b.2` **Path A** (`D1`–`D11`, **GO**) in [`m5b2-datagrid-flip-motion.plan.md`](../plans/m5b2-datagrid-flip-motion.plan.md) after `plan-critic` + `implementation-readiness-check` (`0` Rust/C ABI struct-size changes).
- Implemented all `M5b.2` phases across Core & Hosts (`TransitionProperty.Layout`, `FlipLayoutSpec`, `FrameArena.M5b2.cs`, lazy zero-GC `FlipLayoutTable*.cs` with `stackalloc` single-pass DFS same-frame 0-flicker GPU translates, scroll/overlay/drag-ghost immunity, memoized-child rebasing, live window-resize `snapToLayout` + macOS `onResize` animation ticks, 2D `<ScrollView>` cross-axis fix, demand-driven `ScrollStateTable.AutoScroll.cs`, `DoubleTap` slop disarm), Compiler & LSP (`transition-layout` parsing/spring-vs-timed lowering, uniform `RegisterFlipLayoutTarget` emission, `RAV037` nested unkeyed-loop diagnostic), `Ravia.Controls` (`src/Ravia.Controls/DataGrid/*.cs` 2D H+V virtualized sticky-header `<DataGrid>` with drag/`Shift+Click`/`Arrow`/`Cmd+A` range selection, zero-GC `IDataGridCellTextProvider` TSV copy, edge auto-scroll, right-click context menu, scrollable compact `AdaptiveScaffold` bottom bar, axis-aware `VisualLinter.cs`), `Ravia.Samples.M4b` (`M5b2DataGridFlipPage.ravia`), Learn docs + compile-checked snippets, and a Rust `AvailableSpace::MinContent` word-boundary text-measurement fix (`layout.rs`, `atlas.rs`, `atlas_rich.rs`, `atlas_fonts.rs`) resolving `< 363 pt` narrow-viewport wrapping overflow.
- Converged `ravia-code-review` (`verdict: clear`), `spec-auditor` (`Verdict: met`), external code review (`RAV037` nested unkeyed-loop scope fix in `RazorCodeEmitter.Motion.cs` mirroring `BuildStableKeyExpression`, rejecting the `FlipLayoutTable` false positive), and live UX verification (macOS live resize FLIP snap + `< 363 pt` narrow viewport fix).
- Verified `make ci` PASS (`605/605` C# tests @ `90.20%`, `107/107` Rust tests @ `91.99%`, `0` warnings), `make check-rust-mobile` PASS, `make docs` PASS (`0` warnings, `512` API pages, `557` Starlight pages), `ravia preview --fail-on-lint` PASS down to `260×700` (`0` violations), Release NativeAOT `Ravia.Samples.M4b` publish (`0` trim/AOT warnings, `17.19 ms` first frame, `3.018 ms` mean Retina, `0 B` GC / 120f, `0` live idle frames), and all non-test files `≤ 985` LOC. Committed & pushed on `main` (`d809e8b`).

### 2026-12-05 — Shipped & pushed `M5b.1` (2D `<Canvas>` Vector Primitive, Pinch/Scale/Disambiguator Gestures, Drag-and-Drop, Mouse Cursors & `Shortcuts`/`KeyUp`, `6048b90`)

- Planned and locked `M5b.1` **Path A** (`D1`–`D10`, **GO**) in [`m5b1-canvas-gestures-dnd-cursors-shortcuts.plan.md`](../plans/m5b1-canvas-gestures-dnd-cursors-shortcuts.plan.md) after `plan-critic` + `implementation-readiness-check`.
- Implemented all 8 `M5b.1` phases across Rust (`abi_m5b1.rs`, `abi.rs` `FramePacket == 176 B` / `UTF8_CAPACITY_BYTES = 438_784` / `GPU_LITERAL_PALETTE_TAG = 64`, `abi_validate.rs`, `gpu/canvas_clips.rs`, `gpu/emit_m5b1.rs`, `shaders/primitives.wgsl` `KIND_OVAL = 5` / `KIND_SEGMENT = 6` / `KIND_DASHED_RRECT = 7` with sharp-corner interior projection + `@binding(8)` 4-deep rotated rounded clip chain, `tests_m5b1.rs`, preserving `ElementNode == 256 B` / `Style == 212 B` / `NodeExt == 32 B` / `PrimitiveInstance == 80 B`), Core C# (`CanvasTypes.cs`, `CanvasDrawContext.cs`, `FrameArena.M5b1.cs`, `FrameBuilder.M5b1.cs`, `GestureTypes.cs`, `ShortcutTypes.cs` LIFO scope table, `DragSessionManager.cs`, `HitTester.M5b1.cs`, `InteractionController.{Gestures,Shortcuts}.cs` with unified disambiguator + monotonic live `Stopwatch` / manual test clock, `ScrollStateTable.Physics.cs` nested scroll residual handoff), Hosts/Testing/Diagnostics (`PinchInputEvent` delta + cumulative scale/rotation across `TouchScrollGestureRecognizer`, macOS `Magnify`/`Rotate`/`KeyUp`/`FlagsChanged`/active `<ShortcutScope>` precedence/cursor sync, iOS `MultipleTouchEnabled` + `NSTimer`, Android multi-touch + `Handler.PostDelayed`, un-stubbed `IRaviaDriver.PinchAsync` in `RaviaTestHost.Gestures.cs` / `RaviaRemoteDriver.Gestures.cs` / `RaviaDiagnosticsAgent.Pinch.cs` with uncanceled `finally` cleanup), Compiler/LSP (`<Canvas>` 1-arg & 3-arg `OnPaint`, `<Draggable Payload>`, `<DropTarget TPayload>`, `<Feedback>`, `<ShortcutScope Bindings>`, 13 `cursor-*` tokens, `VirtualCSharpProjector` `__RaviaPaint` overloads), `Ravia.Samples.M4b` Canvas/Gestures showcase (`M5b1CanvasGesturesPage.ravia` with live `RaviaOffscreenRenderer.RenderToPng` export), and Learn guide + compile-checked `M5b1CanvasGesturesSnippets.cs`.
- Converged `ravia-code-review` (`verdict: clear` after fixing sharp-corner `rrect_perimeter_pos` interior projection, translucent polyline opacity multiplication & leading degenerate segment tracking, `RaviaDiagnosticsAgent.Pinch` `finally` cleanup, live monotonic gesture clock, `Style` cursor patch forwarding, LIFO `ShortcutScopeTable` ordering, and duplicate `EmitGestureRegistrationIfNeeded` in `EmitCanvas`) and `spec-auditor` (`Verdict: met`, closing all 7 Round 1 gaps including `Payload`/`TPayload`/`Bindings`, `PinchInputEvent` delta+cumulative scale, 1-arg `OnPaint`, `DoubleTapMaxDelaySeconds = 0.35f`, and all Must-Fail #1–#7 + 7 steady-state `0 B` GC hot-path tests).
- Verified `make ci` PASS (`589/589` C# tests @ `90.12%`, `106/106` Rust tests @ `91.93%`, `0` warnings), `make check-rust-mobile` PASS (`aarch64-apple-ios`, `aarch64-apple-ios-sim`, `aarch64-linux-android`), `make docs` PASS (`0` DocFX warnings, `500` API pages, `544` Starlight pages), Release NativeAOT `Ravia.Samples.M4b` publish & `--smoke-check` PASS (`0` trim/AOT warnings, `19.34 ms` first frame, `53.94 MiB` idle, `2.581 ms` mean Retina frame time, `0 B` GC / 120f, `0` live idle frames), external review + live UX fixes verified via `ravia preview` (phone/tablet/desktop) and regression tests (`BeginDragFeedbackOverlay` `ViewportPoint` placement + default translucent lifted item copy matching source dimensions, initial-press `grabOffset`, macOS 15+ diagonal resize `NSCursor`, responsive `<Canvas>` layout, hit-tested box drag/resize, visual drop feedback), and all non-test files `≤ 985` LOC (`≤ 1,000`). Committed & pushed on `main` (`6048b90`).

### 2026-12-05 — Shipped & pushed `M5a.2` (Float `AspectRatio`, `<Image>` Focal/Zoom Crop, `rotate-*`/Shear/Flips, GPU Gradients, `<SvgImage>` & `RaviaOffscreenRenderer`, `7210ca5`)

- Planned and locked `M5a.2` **Path C** (`D1`–`D9` + Porter-Duff source-over `Style.Background` + compile-time `RAV004` on dynamic `<SvgImage Svg="@expr" />` without `CacheKey`, **GO**) in [`m5a2-crop-rotate-gradients-svg-offscreen.plan.md`](../plans/m5a2-crop-rotate-gradients-svg-offscreen.plan.md) after `plan-critic` + `implementation-readiness-check`.
- Implemented all `M5a.2` phases across Rust (`abi_m5a2.rs`, `abi_validate.rs`, `layout.rs` float `AspectRatio`, `gpu/{frame_extras.rs,emit_m5a2.rs,transform.rs,image_fit.rs,headless.rs,surface.rs,video_renderer.rs}`, `shaders/{primitives.wgsl,video_yuv.wgsl}` analytical 2/3-stop linear/radial gradients + `FrameExtrasUniform` affine shear/flip slots, `svg_raster.rs` pure-Rust `resvg 0.47` blocking external local-file `href`s + deduplicated `Arc` custom-font mirror + asymmetric fit, `image_encode.rs` `png`/`jpeg-encoder 0.7`, `ffi_m5a2.rs`, preserving `ElementNode == 256 B` / `Style == 212 B` / `PrimitiveInstance == 80 B`), Core & GPU C# (`ImageCrop`, `GradientSpec`, `FrameArena.M5a2.cs`, `FrameBuilder.M5a2.cs`, `AnimationPool` `ChRotation`, `StyleOverride` gradient/aspect/rotation/flip fluent API, `ImageCacheManager.Sync.cs`, `RaviaOffscreenRenderer`, `RaviaEncodedImage`), Compiler/LSP/Diagnostics (all M5a.2 Tailwind tokens, `<SvgImage>`, uniform primitive `AttachNodeVisuals`, `VirtualCSharpProjector`, `TailwindStylePatchParser.M5a2.cs`), `Ravia.Samples.M4b` Studio Visuals tab (+ `ShellBranch("studio", "/studio")` wiring, stable button widths, and responsive mobile polish on `M4eDiLocalizationPage`), and Learn guide + compile-checked `M5a2VisualsSnippets.cs`.
- Converged `ravia-code-review` (`verdict: clear` after fixing `usvg` external local-file `href` block, `NodeExtFlags.HasCustomAspectRatio` patch bit, container `_nodeExtScopes` aspect isolation, multi-context `SVG_CUSTOM_FONTS` deduplication + process-wide CAS clear epoch, `ImageCacheManager.Sync` best-fit metadata, `Auto` offscreen layout-settle upgrades, `RaviaStyleMerge` diagnostics priority, and `__gc0_`/`__gc2_` local naming) and `spec-auditor` (`Verdict: met`, closing all 7 Round 1 gaps).
- Verified `make ci` PASS (`565/565` C# tests @ `90.07%`, `99/99` Rust tests @ `92.11%`, `0` warnings), `make check-rust-mobile` PASS (`aarch64-apple-ios`, `aarch64-apple-ios-sim`, `aarch64-linux-android`), `make docs` PASS (`0` DocFX warnings, `481` API pages, `524` Starlight pages), Release NativeAOT `Ravia.Samples.M4b --smoke-check` PASS (`0` trim/AOT warnings, `27.07 ms` first frame, `37.47 MiB` idle, `2.369 ms` mean Retina frame time, `0 B` GC / 120f, `0` idle frames), and all non-test files `≤ 984` LOC (`≤ 1,000`). Committed & pushed on `main` (`7210ca5`).

### 2026-12-05 — Locked `M5` §0 (`R1`–`R10`) & shipped `M5a.1` (Extended Node ABI, Custom Variable Fonts, Typography, Color Emoji, `<RichText>` & `<SelectionArea>`, `43480e7`)

- Created [`doc/roadmap/milestones/m5.md`](milestones/m5.md) grounded against `pt_app`, `Spotgide-Blazor`, and `gastro-support`, locked `M5` §0 forks (`R1`–`R10`), and locked `M5a.1` **Path A** (`D1`–`D12`, **GO**) in [`m5a1-extended-abi-fonts-emoji-richtext-selection.plan.md`](../plans/m5a1-extended-abi-fonts-emoji-richtext-selection.plan.md) after `plan-critic` + `implementation-readiness-check`.
- Implemented all `M5a.1` phases across Rust (`abi_m5a.rs`, `abi_validate.rs`, `atlas_fonts.rs`, `atlas_rich.rs`, `atlas_rich_query.rs`, `atlas_color.rs`, `ffi_m5a.rs`, `gpu/emit_m5a.rs`, `primitives.wgsl` dual-sampled `@binding(6)` premultiplied `Rgba8Unorm` color-emoji atlas with lazy `1×1` placeholder & `16 MiB` LRU budget, preserving `ElementNode == 256 B` / `Style == 212 B` / `PrimitiveInstance == 80 B`), Core C# (`NodeExt`, `FrameArena.M5a.cs`, `FrameBuilder.M5a.cs`, `RaviaFontRegistry` ALC-safe bootstrap & all-renderer sync, `SelectionAreaStateTable*.cs`, `InteractionController.Selection.cs` with clip/overlay-aware hit-testing & behind-text selection quads), Compiler + LSP (`<RaviaFont>` MSBuild props + `[assembly: RaviaFontPackage]`, typography tokens + container inheritance, `<RichText>`/`<Span>` boundary whitespace preservation & `@foreach` keyed `OnClick`, `<SelectionArea>`/`<SelectionOptOut>`/`Selectable="false"`, `RAV035`–`RAV037`, `Ravia.LanguageServer` primitive projection & `<RaviaFont>` completions), Diagnostics/Testing/CLI, `Ravia.Samples.M4b` Typography tab (`M5a1TypographyPage.ravia` + `ShellBranch("typography", "/typography")` + hover/active & inline counter UX), and Learn guide + compile-checked snippets.
- Converged `ravia-code-review` (`verdict: clear`), `spec-auditor` (`Verdict: met (pass)`), and external code review (`ravia_font_clear_custom` native collectible-ALC purge, `RaviaGpuContext` font-sync failure observability + missing-file rejection, Unicode `Rune` double-click word selection).
- Verified `make ci` (`534/534` C# tests @ `90.03%`, `86/86` Rust tests @ `92.12%`, `0` warnings), `make check-rust-mobile` PASS (`aarch64-apple-ios`, `aarch64-apple-ios-sim`, `aarch64-linux-android`), `make docs` PASS (`0` DocFX warnings, `472` API pages, `514` Starlight pages), Release NativeAOT `Ravia.Samples.M4b --smoke-check` PASS (`0` trim/AOT warnings, `27.95 ms` first frame, `36.95 MiB` idle, `1.449 ms` mean Retina frame time, `0 B` GC / 120f, `0` idle frames), and all non-test files `≤ 984` LOC (`≤ 1,000`). Committed & pushed on `main` (`439f8d9`).

### 2026-12-04 — Shipped & committed `M4e` (Portable `.ravia` Component Libraries, Custom `@theme` + `/opacity`, Compile-Time DI & `[RaviaScoped]`, Reactive `ILocalization`, NuGet `.xml` LSP Docs & `dotnet new ravialib`, `65034ba`) — **Closes `M4` ✅**

- Planned and locked `M4e` Path A (`D1`–`D12`, **GO**) in [`m4e-component-libraries-compiler-dx.plan.md`](../plans/m4e-component-libraries-compiler-dx.plan.md) after `plan-critic` review + 2-pass `implementation-readiness-check` (`0` ABI struct size changes).
- Implemented folder-scoped `_Imports.ravia` / `_Imports.razor` & `<RaviaUsing>` (pipe-delimited `_RaviaAssetManifest`/`_RaviaGlobalUsings` in `Ravia.Compiler.props` avoiding `.editorconfig` `;` comments); compile-time `[assembly: RaviaAssetPackage]` + `asset://{PackageId}/...` (`RAV021`) & lazy cached monochrome SVG `RaviaIconAsset` (`<Icon Src="asset://..." />`); project-root `ravia.theme.json`/`ravia.theme.css` (GPU slots `24..63`, `RaviaThemeTokens.g.cs`, `RAV034`) + GPU `/0`–`/100` theme opacity (`THEME_ALPHA_SCALE_FLAG` in `abi.rs`/`primitives.wgsl`/`Geometry.cs`/`ThemePalette.cs`/`TailwindStylePatchParser.Tokens.cs`); zero-NuGet-dep DI core (`IServiceProvider`, `RaviaServiceScopeHandle.From`, `GetOptionalValue<T>`, flat active-service stack, `[RaviaScoped]` unmount/ctor-throw disposal, `Ravia.Navigation` DI, `ComponentScene.initialDarkTheme`) + compile-time Constructor DI (`[RaviaActivator]`, `RAV031`/`RAV032`) & `protected` `@inject` / inherited `[Inject]` (`RAV033`); copy-on-write lock-free `RaviaLocalization` (`InvariantGlobalization`-safe BCP-47 fallback, `ComponentHost._cultureEpoch`, `FrameBuilder.LocalizeUtf8`); mtime-validated `XmlDocumentationResolver` + `XmlDocFormatter` + `LogicalName`/`Link` asset discovery in `Ravia.LanguageServer`; `dotnet new ravialib` in `Ravia.Templates` dogfooded in `Ravia.Controls` (`PrivateAssets="all"`); interactive **DI & L10n** tab in `Ravia.Samples.M4b` using `Microsoft.Extensions.DependencyInjection` `11.0.0`; and Learn guides + compile-checked `M4eEcosystemSnippets.cs`.
- Converged `ravia-code-review` (`verdict: clear`, fixing `RaviaLocalization` copy-on-write race, nullable value-type DI `GetOptionalValue<T>`, peer `.ravia` `@code`/code-behind `[Inject]` inheritance, `protected` `@inject` + `_Imports` `#line` mapping, `XmlDocumentationResolver` mtime cache, `ComponentScene.initialDarkTheme`, and CSS duplicate-color `RAV034`), `spec-auditor` (`Verdict: met`), and external code review (`ProjectDiscovery.cs` `LogicalName` → `Link` → relative-path asset discovery parity with `Ravia.Compiler.props`).
- Verified `make ci` (`506/506` C# tests @ `90.06%`, `80/80` Rust tests @ `92.36%`, `0` warnings), `make pack` PASS (`Ravia.Controls.nupkg` verified zero `Ravia.Compiler` dependency), live `dotnet new ravialib` E2E PASS (`2/2` tests, `0 B` GC, `0` visual issues), `make check-rust-mobile` PASS, `make docs` (`0` DocFX warnings, `457` API pages, `498` Starlight pages), `Ravia.Samples.M4b` Release NativeAOT `--smoke-check` PASS w/ `Microsoft.Extensions.DependencyInjection` (`38.75 MiB` idle, `22.56 ms` first frame, `0 B` GC / 120f, `0` idle frames) and `-p:EnableRaviaDiagnostics=true` (`38.59 MiB` idle, `0` trim/AOT warnings), and all non-test files `≤ 998` LOC. Committed & pushed on `main` (`65034ba`).

## 8. Prompt for the next session

Copy everything inside the block into a new chat in this repository.

```text
You are continuing work on Ravia UI in this repository.

Start by reading, in this order:
1. AGENTS.md
2. doc/roadmap/progress.md (status, what is next, known issues)
3. doc/roadmap/roadmap.md (unified M0–M7 scope and done-when, especially §M5)
4. doc/roadmap/milestones/m5.md (locked M5 §0 forks R1–R10 and M5a.1–M5d slice breakdown)

State: branch main, last commit d809e8b (Add 2D virtualized DataGrid and FLIP transition-layout motion support — M5b.2 shipped & pushed). M0–M4, M5a.1 (43480e7), M5a.2 (7210ca5/4b990bd), M5b.1 (6048b90/0c8c2ca), and M5b.2 (d809e8b) are complete & verified (make ci: 605/605 C# @ 90.20%, 107/107 Rust @ 91.99%, 0 warnings; make check-rust-mobile PASS; make docs 512 API / 557 Starlight pages / 0 warnings; ravia preview --fail-on-lint PASS down to 260×700; Release NativeAOT Ravia.Samples.M4b publish 0 trim/AOT warnings / 17.19 ms first frame / 0 B GC / 0 live idle frames; ravia-code-review verdict: clear; spec-auditor Verdict: met; 0 ABI struct-size changes: ElementNode == 256 B, Style == 212 B, NodeExt == 32 B, PrimitiveInstance == 80 B, CanvasCommand == 64 B, FramePacket == 176 B; all non-test files <= 985 LOC). Check git status and git log first (doc/roadmap/ post-commit handoff sync may still be uncommitted).

Next task:
- Plan **`M5c.1`** (`Ravia.Maps` — 2D Slippy Map over `<Canvas>`, Web Mercator projection, pluggable disk/offline tile cache, GPX polylines, `.ravia` `<MapMarker>` overlays, and `RaviaOffscreenRenderer` static export) — or confirm whether to plan independent parallel **`M5d`** (`Ravia.A2Ui`) first — using `plan-critique-loop` against `doc/roadmap/milestones/m5.md` (`R1`–`R10`).
- Reference map tile/style server provided by the user for maps work (`M5c.1` / `M5c.2`): `https://maps.spotgide.com/styles/Spotgide/style.json` (inspect its tile sources/style JSON when planning `M5c.1` and `M5c.2`).

Rules: follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, ≤ 1,000 LOC per non-test file, and RVIA1001 no `out` discards on [MaybeNullWhen] non-nullable reference parameters); do not commit or push unless I ask; use the session-handoff skill to update doc/roadmap/ when a slice or session wraps up.
```
