# Ravia UI — Implementation Roadmap

| | |
|---|---|
| **Status** | v1.11 (2026-12-06) — unified roadmap combining the original `M0`–`M3` engine plan ([`../05-roadmap-and-engine-checklist.md`](../05-roadmap-and-engine-checklist.md)), three real-world rewrite benchmarks (**`pt_app`** Flutter+Rust, **`Spotgide-Blazor`** Blazor+MAUI+Web, and **`gastro-support`** Flutter+ASP.NET Core .NET 11), multi-platform project templates / `.ravia` debugging / Live Visual Tree, `[RaviaPreview]`, live-app E2E `IRaviaDriver` & MCP tooling, 5-layer zero-GC UI animations, tablet-first progressive/responsive layouts, the 4-tier external `.ravia` component library & Swift/Kotlin/Rust native plugin ecosystem, `Ravia.MapLibre` (`M5c.2` core + `M5c.3` MapLibre GL JS Parity Tiers 1–3), and `Ravia.A2Ui` (A2UI v1.0 generative UI renderer) (`M0`–`M5` detailed; `M6`–`M7` high-level, to be expanded before starting); history in [Changelog](#changelog) |
| **Date** | 2026-12-06 |
| **Based on** | [Vision](../01-vision-and-motivation.md), [Architecture & Rendering](../02-architecture-and-rendering.md), [Cross-Platform & Mobile](../03-cross-platform-and-mobile.md), [Engine Checklist](../05-roadmap-and-engine-checklist.md), Flutter+Rust benchmark `~/work/perfecttimeline/code/rust/pt-app/pt_app` + `pt-engine`, Blazor+MAUI+Web benchmark `~/work/Spotgide/code/frontend/Spotgide-Blazor`, and Flutter+.NET 11 benchmark `~/work/gastro-support/code` |

This roadmap turns Ravia UI's vision—**Flutter-level cross-platform compatibility, Blazor-style `.ravia` control ergonomics, ~35–45 MB NativeAOT footprint, `0 B` steady-state GC, and semantic-HTML Phase-2 Web**—into an ordered series of milestones (`M0`–`M7`). Milestones are sized relatively (**S** ≈ small, **M** ≈ medium, **L** ≈ large) rather than with fixed dates.

Live status, session hand-over, and per-milestone slice checklists live in [`progress.md`](progress.md) and [`milestones/`](milestones/).

> **Planning horizon note:** Detailed plans and milestone progress trackers exist for **`M0`–`M6`** (`doc/plans/` + `milestones/m3.md`, `milestones/m4.md`, `milestones/m5.md`, `milestones/m6.md`). **`M7`** remains a high-level outline—before starting `M7`, create `milestones/m7.md` (with `§0` open forks and slice breakdown).

### Reference Benchmarks (`pt_app`, `Spotgide-Blazor` & `gastro-support`)

When planning **`M4`–`M7`**, use our three real-world production apps as concrete cross-platform & DX reference points:

1. **`pt_app` (Perfect Timeline) — Flutter + Rust Studio/Editor App:**
   - **Flutter UI shell:** `~/work/perfecttimeline/code/rust/pt-app/pt_app` (macOS, iOS, Android; ~300 Dart files + Swift/Kotlin platform channels)
   - **Rust core engine (kept in Rust):** `~/work/perfecttimeline/code/rust/pt-app/pt-engine` (bridged via `pt_app/rust/src/api/` and `flutter_rust_bridge`)
   - **Key reference subsystems:** `properties_panel.dart`, `pt_sheet.dart`, `pt_menu.dart`, `sliding_segments.dart`, `crop_sheet.dart` (`M4`); `template_canvas.dart`, `editable_canvas_gestures.dart`, `canvas_text.dart`, `shape_paint.dart`, `offscreen_render.dart`, `map_view.dart`, `map_paint.dart` (`M5`); `ios/Runner/*.swift`, `macos/Runner/*.swift`, `android/.../*.kt`, `pt_app/rust/src/api/*.rs`, `glass.dart` (`M6`).
2. **`Spotgide-Blazor` — Blazor + .NET MAUI + Web Map/Social Travel Planner:**
   - **Solution:** `~/work/Spotgide/code/frontend/Spotgide-Blazor` (`Spotgide.Maui`, `Spotgide.Maui.Shared` ~160 `.razor` views, `Spotgide.Maui.Web.Client`, `SpotgideLib`, `Zportivity.Mvvm` — targeting iOS, Android, macOS, and Web)
   - **Key reference subsystems:** `ComponentBaseWithViewModel<T>` (`[Inject]`), `ZCalendar`/`ImageCarousel`/`ZRefreshPanel`/`ZInfiniteScroll`/`ExpandablePanel`/`ZValidationContext`, `Styles/app.css` custom `@theme` tokens & gradients/blur (`M4b.2`/`M4e`/`M5a`/`M6c`); `MapControl.ts` (`maplibre-gl` globe, vector tiles, GeoJSON routes, hotspots, heading puck) (`M5c`); Plan Chat color emoji & `ZHtmlInput` Quill rich text (`M5a`/`M6a`); `WebBrowserAuthenticator` (OIDC PKCE), `Plugin.Firebase` push, `QrCodeScannerView`, `Geolocator`, background upload/location services, 6-language runtime localization (`M6a`), and Web parity (`M7b`).
3. **`gastro-support` — Flutter + ASP.NET Core (.NET 11) HORECA Shift-Scheduling App:**
   - **Repository:** `~/work/gastro-support/code` (`apps/gastro_app` Flutter for Web, Android, iOS; `services/` ASP.NET Core .NET 11 backend — rewriting the client in Ravia shares C# DTOs/NodaTime/validation directly and replaces `Patrol` with `IRaviaDriver`)
   - **Key reference subsystems:** `leave_guard.dart` / `back_navigation.dart` (`ICanDeactivate`, nested shell drill-ins, `OneTimeCode` SMS autofill, right-click context menu) (`M4b.3`); `SelectionArea` read-only text copy & `gastro_logo.dart` multi-color SVG logos (`M5a`); `schedule_grid.dart` 50 × 14 2D virtualized sticky-header `<DataGrid>` with range selection, TSV copy & edge auto-scroll (`M5b`); `glass_policy.dart` OS reduced-motion/transparency/high-contrast (`M6c`); and `qr_print_web.dart`, `csv_download_web.dart`, `web_push_*.dart`, `before_unload_web.dart`, `url_scrubber_web.dart`, `session_broadcast_web.dart` (`M6a`/`M7b`).

---

## 1. Overview

```mermaid
flowchart LR
    M0["M0<br/>Walking skeleton"] --> M1["M1<br/>Razor compiler<br/>& reactive core"]
    M1 --> M2["M2<br/>Core controls,<br/>mobile hosts & LSP"]
    M2 --> M3["M3<br/>GpuViewport, Video,<br/>NativeHost & Fragments"]
    M3 --> M4["M4<br/>Blazor app DX,<br/>Ravia.Controls & Testing"]
    M4 --> M5["M5<br/>Studio canvas, fonts,<br/>2D Canvas & Maps"]
    M5 --> M6["M6<br/>Extensible Bridge,<br/>Rust FFI & pt_app"]
    M6 --> M7["M7<br/>Windows/Linux hosts<br/>& Phase-2 Web"]
```

| Milestone | Outcome | Size | Key risk checks |
|---|---|---|---|
| **M0** Walking skeleton | NativeAOT window, 4 MB Ping-Pong `FrameArena`, `taffy` + `wgpu` single-pass SDF/text, `< 35 MB`, `0 B` GC | M | `0 B` GC & `< 35 MB` baseline |
| **M1** `.razor` compiler & reactive core | Roslyn incremental source generator, compile-time Tailwind, subtree memoization, `Debug` Hot Reload | M | Hot Reload rude-edit safety |
| **M2** Core controls, mobile hosts & LSP | `<ScrollView>`, `<Virtualize>`, `<TextInput>` + IME, `<Image>` LRU, macOS bridge + a11y, bare iOS/Android hosts + `Maui.Essentials`, `.ravia` LSP + Rider plugin | L | Mobile host & `0 B` GC touch/safe-area |
| **M3** `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments | Offscreen `wgpu` slots, zero-copy hardware YUV video + DRM underlay, `RenderFragment<T>`, `StyleOverride`, composite `<Video>` | L | Zero-copy Metal/Vulkan YUV & ABI parity |
| **M4** Blazor app DX, `Ravia.Controls`, Animations, Responsive Layouts, Libraries, `Ravia.Testing` & Dev Tooling | Dynamic `Style`, `#line` `.ravia` breakpoints, `[CascadingParameter]`, `Observe(ViewModel)`, `@bind`, responsive Tailwind (`sm:`–`xl:`, `hidden`) + `ViewportInfo`/`WindowSizeClass` + `taffy` auto-fit `<Grid>` + `<AdaptiveScaffold>`/`<SplitView>`, declarative transitions + GPU `Translate`/`Scale`/`Opacity` + press/ripple & animated Navigation/sheets, standard form kit, Tier-1 `.ravia` component libraries (`_Imports.ravia`, `asset://{PackageId}/...`, NuGet `.xml` LSP docs), `RaviaTestHost`, `dotnet new ravia` & `dotnet new ravialib`, `Ravia.Diagnostics` | L | Zero-GC cascading context, `ElementNode` ABI side-table, `BreakpointEpoch` invalidation, zero-reflection cross-package assets, zero-overhead Debug inspector |
| **M5** Studio canvas, variable fonts, 2D `<Canvas>`, FLIP Drag-and-Drop, `Ravia.Maps` & `Ravia.A2Ui` | 2D `Rotation`/crop, bundled & NuGet-package variable fonts, app-level offscreen PNG export, 2D vector draw-list, pinch/drag-and-drop with FLIP position animations, shortcuts, slippy tile + GPX `Ravia.Maps`, and opt-in `Ravia.A2Ui` (A2UI v1.0 generative UI renderer) | L | Inverse-transform hit-testing, offscreen sync images & NativeAOT zero-reflection A2UI catalogs |
| **M6** Extensible `Ravia.Bridge`, Native Swift/Kotlin/Rust Plugins & `pt_app` rewrite | `RaviaAppBuilder`/`IRaviaPlugin`, `O(1)` generic service registry, iOS/Android/macOS native host hooks, federated Swift (`.xcframework`) & Kotlin (`.aar`) plugin pipeline + `dotnet new raviaplugin`, automated Rust→C# NativeAOT FFI + Cargo/MSBuild, end-to-end `pt_app` rewrite + NuGet launch | L | `pt-engine` NativeAOT FFI, Swift/Kotlin plugin linking & multi-OS bundle |
| **M7** Windows/Linux desktop hosts & Phase-2 Web | Win32/D3D12 + Linux Wayland/Vulkan hosts & bridges; target-neutral `.ravia` compiler emitting `Ravia.Web` (Blazor WASM + HTML/Tailwind) & `Ravia.WebGpu` | L | Target-neutral `.ravia` boundary (`Ravia.Gpu` vs `Ravia.Web`) |

Ravia is **ready for real-world production app rewrites (`pt_app` on macOS, iOS, and Android) after `M6`**, and achieves **full 5-OS + Web cross-platform parity after `M7`**.

---

## 2. Definition of done (every milestone)

Every slice and milestone must satisfy the repository quality gates from [`AGENTS.md`](../../AGENTS.md):

- **Zero GC on hot paths:** `Render(ref FrameBuilder)`, layout, hit-testing, animations, and frame submission allocate **`0` bytes** on the managed GC heap (`GC.GetAllocatedBytesForCurrentThread()` delta `== 0`).
- **NativeAOT & zero warnings:** `<IsAotCompatible>true</IsAotCompatible>`, `<Nullable>enable</Nullable>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, zero `IL2026`/`IL3050` warnings, `make aot-check` green.
- **0.0% idle CPU & bounded memory:** Demand-driven frame loop; no unconditional game-loop ticking when idle; bounded VRAM/image/video caches with mobile background purge.
- **Thin hosts, zero `Microsoft.Maui.Controls`:** Bare `net11.0-ios` / `net11.0-android` and thin native desktop hosts; standalone `<UseMauiEssentials>true</UseMauiEssentials>` only behind `Ravia.Bridge`.
- **Modular files (`≤ 1,000` LOC):** Every non-test `.cs` and `.rs` file stays at or below 1,000 lines.
- **CI & Docs:** `make ci` (`fmt-check`, `lint`, `coverage` ≥ 90% line coverage across C# and Rust), `make aot-check`, and `make docs` (DocFX + Astro Starlight + compile-checked `learn/snippets/`) all pass.
- **Plans & progress updated:** Plan locked in `doc/plans/`, progress ticked in `doc/roadmap/progress.md` and `doc/roadmap/milestones/m<N>.md`.

---

## 3. Milestones

### M0 — Walking skeleton · M

**Goal:** Prove the ~35 MB / 120 Hz / `0 B` GC NativeAOT rendering thesis end to end before building the `.razor` compiler.

**Scope:** Native macOS desktop host + `wgpu` Metal swapchain; 4 MB unmanaged Ping-Pong `FrameArena`; hand-written `FrameBuilder` tree; Rust `ravia_native` (`taffy` Flexbox + single-pass SDF quads/shadows + OS-shaped glyph atlas); headless RGBA8 renderer; `PublishAot=true` smoke check.

**Done when:** Compiles with `PublishAot=true`, sits `< 35 MB` resident RAM, idles at `0.0%` CPU, and passes automated `0 B` GC per-frame tests.

*Status: ✅ **Done** (`b6674ec`; plan [`m0-walking-skeleton.plan.md`](../plans/m0-walking-skeleton.plan.md)).*

---

### M1 — Roslyn `.razor` compiler & reactive core · M

**Goal:** Compile declarative `.razor` markup + Tailwind classes into zero-allocation `Render(scoped ref FrameBuilder, ComponentId)` methods with stateful reactivity and sub-200 ms `Debug` Hot Reload.

**Scope:**
- **M1a (`Ravia.Compiler`):** Roslyn `IIncrementalGenerator`, compile-time Tailwind style packing into `static` style methods, `[InterpolatedStringHandler]` UTF-8 arena formatting, static `DispatchEvent(int)` switches, compile-time diagnostics (`RAV*`).
- **M1b (Reactive Core):** `ComponentHost`, dirty `ComponentId` invalidation, unchanged subtree arena-slice memoization, pointer hit-testing, keyboard focus traversal, `RaviaHotReloadHandler` (`[MetadataUpdateHandler]`), spring animations.

**Done when:** Multi-component `.razor` sample apps compile cleanly under NativeAOT, hot-reload live styles/events without rude edits, and maintain `0 B` steady-state GC.

*Status: ✅ **Done** (`febfc1d`; plans [`m1a-razor-compiler.plan.md`](../plans/m1a-razor-compiler.plan.md), [`m1b-reactive-core.plan.md`](../plans/m1b-reactive-core.plan.md)).*

---

### M2 — Core controls, macOS bridge, mobile hosts & `.ravia` LSP · L

**Goal:** Deliver the core primitive suite, desktop IME + macOS `Ravia.Bridge` + VoiceOver, bare iOS/Android hosts with standalone `Maui.Essentials`, and first-class IDE support for `.ravia`.

**Scope:**
- **M2a / M2a2:** `<ScrollView>`, `<Virtualize>`, `<Popover>`, `<Tooltip>`, `<TextInput>`, `<Image>` (subsampled decode + shelf atlas + LRU cache), macOS `NSTextInputClient` IME, clipboard.
- **M2b:** `Ravia.Bridge` (`IClipboard`, `IFileDialog`, `ISecureStore`, `IShare`, `INotifications`, `ITrayIcon`, `IMenuBar`) + macOS `[LibraryImport]` implementation + on-demand `NSAccessibility` VoiceOver + Ravia UI Learn (`learn/`).
- **M2c:** Bare `Ravia.Host.iOS` (`CAMetalLayer`) & `Ravia.Host.Android` (`SurfaceView` + Vulkan), `Ravia.Bridge.MauiEssentials`, `IHaptics`, reactive safe-area/keyboard insets, single pooled native `<TextInput>` overlay, platform scroll physics, mobile lifecycle/memory purge.
- **`.ravia` LSP & Rider Plugin:** Dedicated `.ravia` extension, Roslyn-backed `Ravia.LanguageServer`, TextMate grammar, JetBrains Rider plugin (`tools/rider-plugin/`).

**Done when:** Shared `.ravia` app compiles cleanly across desktop and mobile targets with zero `Microsoft.Maui.Controls`, passing `make ci`, `make aot-check`, `make check-rust-mobile`, and `make docs`.

*Status: ✅ **Done** (`3c159f5`, `f63de74`, `5c178e4`, `3799010`, `202abdc`; plans [`m2a`](../plans/m2a-core-controls.plan.md), [`m2a2`](../plans/m2a2-images-and-ime.plan.md), [`m2b`](../plans/m2b.plan.md), [`m2c`](../plans/m2c.plan.md), [`ravia-lsp-rider`](../plans/ravia-lsp-rider.plan.md)).*

---

### M3 — `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments Foundation · L

**Goal:** Ship custom GPU viewport embedding, zero-copy hardware video playback with DRM underlay fallback, and the zero-GC component composition layer (`RenderFragment<T>`, `StyleOverride`, `UiCommand`) that unlocks reusable controls.

**Slices:**
- **M3a (`<GpuViewport>`):** Offscreen `wgpu` texture/render-pass primitive composited in Ravia's main pass (`1a21701`, `9fb86fb`; [`m3a-gpu-viewport.plan.md`](../plans/m3a-gpu-viewport.plan.md)).
- **M3b (`Ravia.Video` & `<NativeHost>`):** Zero-copy hardware YUV (`NV12`/`P010`) single-pass shader (Apple `CVMetalTextureCache`, Android `ImageReader`, deterministic headless producer) + `<NativeHost>` underlay hole-punching for FairPlay/Widevine DRM (`6597ec8`; [`m3b-video.plan.md`](../plans/m3b-video.plan.md)).
- **M3b.2 (Fragments, Custom Component `Class` & Built-in `<Video>` Control):** Zero-GC `RenderFragment` / `RenderFragment<TContext>`, lossless `StyleOverride`, `UiCommand` dispatch, `IEquatable<Style>`, and high-level `<Video>` control over raw `<VideoSurface>` ([`fragments-and-video-control.plan.md`](../plans/fragments-and-video-control.plan.md)).

*(Note: Original `M3c` Maps is folded into **`M5c`** so it builds directly on `M5a`/`M5b`'s 2D `<Canvas>`, pinch/pan gestures, and app-level offscreen export rather than duplicating draw infrastructure.)*

**Done when:** `M3b.2` passes `make ci`, `make aot-check`, and `make docs` and commits cleanly on `main`.

*Status: ✅ **Done** (`1a21701`, `9fb86fb`, `6597ec8`, `0e20134`; [`milestones/m3.md`](milestones/m3.md)).*

---

### M4 — Blazor App Ergonomics, Responsive Layouts, Navigation, `Ravia.Controls`, Animations, `Ravia.Testing` & Dev Tooling · L

**Goal:** Close the Blazor/Flutter app-authoring, tablet-first responsive layout, motion, testing, and debugging DX gap so multi-screen, ViewModel-driven `.ravia` applications can be scaffolded, adapted across phone/tablet/desktop, animated natively, debugged with breakpoints on desktop/emulators, visually inspected, and widget-tested without boilerplate or GC regressions.

**Before starting:** Settle `M4` §0 forks in [`milestones/m4.md`](milestones/m4.md) (cascading context storage, `Observe` subscription contract, `Ravia.Controls` package boundary, single-project `dotnet new ravia` template layout, `Ravia.Diagnostics` protocol, post-layout GPU transform/opacity ABI side-table, and responsive breakpoints + `taffy` CSS Grid).

**Slices:**
1. **M4a — Reactive App Core, Responsive Engine, Motion & Compiler DX:**
   - Dynamic `Style="@expr"` escape hatch on `.ravia` primitives (merging compile-time `Class` with runtime `Style` / `StyleOverride`).
   - Lift the 1-ternary-per-`Class` limit in `TailwindParser`.
   - Emit C# `#line <line> "<path.ravia>"` directives (and `#line hidden` glue) in `Ravia.Compiler` so native Rider / VS Code / VS breakpoints and stepping bind directly inside `.ravia` files across Desktop, iOS Simulator, and Android Emulator.
   - Zero-GC `[CascadingParameter]` / ambient context stack (theme, `ViewportInfo`, navigation, DI services).
   - **Progressive / Tablet-First Responsive Layouts:** Add `Display.None` (`hidden`), compile-time Tailwind responsive prefixes (`sm:`, `md:`, `lg:`, `xl:`) compiled to zero-GC `b.ViewportWidth` checks (mapping 1-to-1 to CSS `@media` in Phase-2 `Ravia.Web`), cascaded `ViewportInfo` (`WindowSizeClass`: `Compact < 600` / `Medium 600–839` / `Expanded ≥ 840`, `Orientation`, `InputModality` `Touch` vs. `Pointer`, `SafeAreaInsets`), `BreakpointEpoch` subtree memoization invalidation (zero wasted re-renders during smooth resizes inside a class), and `<LayoutBox>` measured-bounds container adaptation over `RegisterLayoutSettleWaiter`.
   - `RaviaComponent.Observe(IRaviaObservable)` auto-subscribe / auto-unmount helper (replaces Flutter `ListenableBuilder`).
   - `@bind-Value` two-way binding and captured-key event lambda lowering (`OnClick="() => Select(el.Id)"` → zero-GC keyed `UiCommand`).
   - **Zero-GC Motion Engine & Declarative Tailwind Transitions:** Expand `AnimationPool` with timed `EasingCurve` tweens, spring initial-velocity handoff, looping curves (`animate-spin`/`animate-pulse`, auto-paused on unmount/background), and `ColorRgba` interpolation; add post-layout GPU `Translate(x,y)`, `Scale(x,y)`, and `Opacity` (animating at 120 Hz with zero `taffy` re-layout); support Tailwind `transition*`, `duration-*`, `ease-*`, `scale-*`, `translate-*`, and `animate-*` tokens with automatic previous-frame style interpolation.
2. **M4b — Animated Navigation, Tablet-Adaptive Overlays & `Ravia.Controls` *(split into `M4b.1` engine foundations + `M4b.2a` navigation/shells/overlays + `M4b.2b` form/media controls + `M4b.3` leave-guards/right-click/autofill polish)*:**
   - *`M4b.1` (Engine Foundations — ✅ `847c48e`):* `<AnimatedPresence>` exit/unmount lifecycle coordinator, exposed **`taffy` CSS Grid** (`grid`, `grid-cols-*`, `grid-auto-fit-*` / `minmax`), monochrome `<Icon>` primitive (56 curated icons + custom SVG path atlas), built-in press feedback & single-pass SDF Material tap-ripple in `primitives.wgsl`, and multi-line wrapped `<TextArea>`.
   - *`M4b.2a` (Navigation, Adaptive Shells, Overlays & Scroll Refresh/Paging — ✅ `e501168`):* `Ravia.Navigation` (`RouteRegistry` + `IRouteModule` reflection-free composable routing, iOS swipe-back with velocity handoff / Android back), `<AdaptiveScaffold>`, `<SplitView>`, animated `ShowDialogAsync<T>` & `ShowSheetAsync<T>`, persistent non-modal multi-detent `<BottomSheet>` (peek / half / full detents over maps), `<Menu>`, `<ConfirmDialog>`, `<Snackbar>`, `ControlMetrics` touch sizing, and `<ScrollView>` pull-to-refresh & `OnEndReached` infinite-scroll hooks.
   - *`M4b.2b` (Standard Form, Media & Validation Controls — ✅ `de4d8f4`):* `<Slider>`, `<Switch>`, `<Checkbox>`, `<SegmentedControl>`, `<Select>`, `<NumericField>`, `<ProgressBar>`/`<Spinner>`, **`<DatePicker>` / `<Calendar>`** (also used by `M5d` A2UI `DateTimeInput`), **`<Carousel>` / `<PagerView>`** (horizontal swipe + snap physics), and lightweight **`<Form>` / `<ValidationMessage>`** helpers.
   - *`M4b.3` (Navigation Leave Guards, Right-Click & OS Autofill Polish — ✅ `2a861d7`):* Dirty-form route leave guards (`ICanDeactivate` + `@implements` intercepting Android back, disabling iOS swipe-back when dirty, blocking tab switches), shell-preserving nested drill-in routes (`ShellNavigationController`, `<ShellNavHost>`) with `RouteOptions` deep-link parent fallback & acyclic validation, secondary-button right-click `OnContextMenu` (`PointerButton.Secondary`, `OverlayPlacement.ViewportPoint`, `ShowContextMenuAsync`), `<TextInput>` OS `AutofillContentType` hints (`OneTimeCode`, `Email`, `Password`, `Username`, etc.), plus compile-time markup entity decoding and global `FocusRingMode` (`Always`/`KeyboardOnly`/`ExplicitOnly`).
3. **M4c — UI Component Testing (`Ravia.Testing`):**
   - Shared **`IRaviaDriver`** automation contract (`FindByKey`, `FindByText`, `Tap`, `DoubleTap`, `LongPress`, `Drag`, `Pinch`, `ScrollUntilVisible`, `EnterText`, `SendKey`, `Back`, `SetViewport`, `SetTheme`, `WaitForSettledAsync`, `GetTree`, `GetRuntimeErrors`, `GetFrameMetrics`, `CaptureScreenshot`) implemented in-process by **`RaviaTestHost`** (RGBA/PNG golden & reference-mockup side-by-side/heatmap diffing, paired PNG + compact Visual Tree / Layout Geometry JSON dumps, and built-in `0 B` GC assertions) so identical C# tests run both headlessly and against live apps in `M4d`.
   - **Automated Visual & Layout Linter Checks:** Deterministic engine assertions flagging silent child overflow/clipping, unexpected text truncation, unintended sibling interactive hit-rect overlap, `< 44×44 pt` touch targets under `InputModality.Touch`, and text-vs-background WCAG AA contrast (`< 4.5:1`).
4. **M4d — Project Templates (`dotnet new ravia`), `[RaviaPreview]`, Live-App E2E Driver, Multi-Platform F5 Debugging & `Ravia.Diagnostics` *(split into `M4d.1` live diagnostics/remote driver/MCP + `M4d.2` templates/preview CLI)*:**
   - *`M4d.1` (`Ravia.Diagnostics`, Live Surface Capture, GPU Box-Model/Pick Overlay, `RaviaRemoteDriver : IRaviaDriver`, Mobile CI Helpers & MCP Bridge — ✅ `83d5b2b`):* Lazy `ravia_surface_capture_rgba8`, `#if DEBUG || RAVIA_DIAGNOSTICS` static `SourceMap` & reflection-free secret-masked `InspectState()`, composite-aware live Tailwind/`StyleOverride` tweaking, `ArenaOverlayCheckpoint` GPU Box-Model & Tap-to-Pick overlay (`F12`, `0 B` steady-state GC), loopback `ws://127.0.0.1:5921` multi-client JSON-RPC 2.0 agent (port-busy ephemeral fallback, CSWSH `Origin` guard, `rpc.cancel` + uncanceled `finally` gesture cleanup, stripped to `0 B` in standard Release NativeAOT), `RaviaRemoteDriver : IRaviaDriver`, `adb`/`xcrun simctl` CI helpers, and BOM-free `RaviaDiagnosticsMcpServer` (`export_e2e_test`).
   - *`M4d.2` (`Ravia.Templates`, `Ravia.App.targets`, `[RaviaPreview]` & `src/Ravia.Cli` — ✅ `5eaad46`):* MAUI-style single-project multi-targeting (`net11.0;net11.0-ios;net11.0-android` + `Platforms/`, zero `Microsoft.Maui.Controls`) plus `--split` shared-library + head-project layout (`dotnet new ravia`); `[RaviaPreview]` + reflection-free `Ravia.Compiler` preview hook; and unified `src/Ravia.Cli` (`ravia preview` headless multi-viewport/theme PNG + annotated redline + Layout Tree JSON, `ravia schema` Tailwind token/component dump, `ravia mcp`, `ravia devices`).
5. **M4e — Portable `.ravia` Component Libraries & App Compiler DX (Tier-1 Ecosystem — ✅ `65034ba`):**
   - **Compiler & Asset Packaging (Blazor RCL + Flutter `ThemeExtension` model):** Folder-scoped `_Imports.ravia` and MSBuild `<RaviaUsing>` global imports; compile-time `[assembly: RaviaAssetPackage(...)]` anchor enabling zero-reflection cross-package embedded assets (`asset://{PackageId}/...` for `<Image>` and `M4b`'s `<Icon>`, validated at compile time by `RAV021`); and `[CascadingParameter]` custom theme-extension conventions.
   - **Custom Brand Themes, Constructor & Property DI, and Localization Ergonomics:** Compile-time custom app `@theme` / `ravia.theme.json` color tokens + Tailwind opacity slash modifiers (`/10`–`/95`) & arbitrary hex (`bg-[#RRGGBBAA]`); **zero-reflection compile-time Constructor DI** (C# primary/public constructors with required + optional/nullable parameters, `IServiceProvider` on `ComponentHost` supporting `Microsoft.Extensions.DependencyInjection` / `Jab` / `RaviaAppBuilder`, opt-in per-component `IServiceScope` disposal on `OnUnmount`, compile-time ambiguity diagnostics, `0 B` steady-state GC) alongside `@inject` / `[Inject]` for Blazor/MVVM migration; and reactive `ILocalization` / culture-epoch invalidation for runtime multi-language switching.
   - **IDE & Testing Integration:** Surface NuGet `.xml` doc comments in `Ravia.LanguageServer` hover/completions; validate `Ravia.Testing` (`M4c`) as a standalone headless widget + `0 B` GC CI harness for third-party libraries.
   - **Library Template (`dotnet new ravialib`):** Added to `M4d`'s `Ravia.Templates`, scaffolding a pure `net11.0` portable Ravia Class Library (`IsAotCompatible`, `TreatWarningsAsErrors`, XML docs, `<RaviaAsset>`, and a `Ravia.Testing` `0 B` GC starter test project), dogfooded end-to-end against `Ravia.Controls` (`M4b`).

**Done when:** A newly scaffolded `dotnet new ravia` multi-screen app (list + inspector form + adaptive sheet + navigation + ViewModel reactivity) debugs with `.ravia` breakpoints on desktop/emulators, exposes its live visual tree & GPU box-model pick overlay via `Ravia.Diagnostics`, runs with `0 B` steady-state GC, and passes `Ravia.Testing` widget tests.

*Status: ✅ **Done** (`c562a8a`, `314a474`, `847c48e`, `e501168`, `de4d8f4`, `2a861d7`, `751d045`, `83d5b2b`, `5eaad46`, `65034ba`; [`milestones/m4.md`](milestones/m4.md)).*

---

### M5 — Studio Canvas, Variable Fonts, 2D `<Canvas>`, Gestures, `Ravia.Maps` & `Ravia.A2Ui` · L

**Goal:** Equip Ravia's native GPU engine for precision page/template editors (`TemplatePageCanvas`), custom typography, 2D vector painting, rich gestures, interactive maps, offscreen PNG export, and opt-in A2UI v1.0 agent-driven generative UI (`Ravia.A2Ui`).

**Before starting:** Create `milestones/m5.md` with detailed `§0` forks and slice breakdown grounded against `~/work/perfecttimeline/code/rust/pt-app/pt_app` (`template_canvas.dart`, `editable_canvas_gestures.dart`, `canvas_text.dart`, `shape_paint.dart`, `offscreen_render.dart`, `map_view.dart`, `map_paint.dart`). Extend `M4a`'s ABI side-table for rotation/typography/crop fields, decide native Rust vs. `<GpuViewport>` architecture for 2D `<Canvas>`, and lock `Ravia.A2Ui` catalog source-generation vs. explicit binder ergonomics (`M5d` can run in parallel with `M5a`–`M5c` as soon as `M4` closes).

**Slices:**
1. **M5a — 2D Crop, Gradients, Color Emoji, `<RichText>`, `<SelectionArea>`, `<SvgImage>`, Custom Variable Fonts & Offscreen Export:**
   - Arbitrary float **`AspectRatio`**, arbitrary runtime RGBA colors, **`<Image>` focal-point + zoom UV crop** (`FocalX`, `FocalY`, `Zoom`), **GPU linear & radial gradients** (`bg-gradient-to-*`, `from-*`/`via-*`/`to-*`) in `primitives.wgsl` (building on `M4a.2`'s `VisualEffect` side-table and 2D rotation/transform stack), and **multi-color `<SvgImage>`** (on-demand HiDPI rasterization via `resvg`/`usvg` into `<Image>`'s LRU cache for brand logos & illustrations, supporting `asset://{PackageId}/...`).
   - **Typography, Color Emoji, Inline Rich Text & Read-Only Text Selection:** Custom bundled variable font registration (`<RaviaFont>` / `<RaviaAsset>` MSBuild bundling across macOS, iOS, Android — including fonts shipped by external NuGet libraries via `M4e`'s compile-time `RaviaAssetPackage` anchor), variable `wght` axis (`100–900`), `Italic`, `LetterSpacing`, `TextAlign`, `TextOverflow.Fade`, `tnum` (tabular figures), opt-out of OS text scaling, an **`RGBA8` color emoji glyph atlas page** (`COLR`/`CBDT`/`sbix` via `swash`/`cosmic-text` + dual-sampling in `primitives.wgsl`), inline **attributed `<RichText>` spans** (mixed weight/italic/color/underline/clickable links in one wrapped paragraph, `0 B` GC over `FrameArena`), and **`<SelectionArea>`** (selectable/copyable read-only `<Text>` & `<RichText>` with `Cmd/Ctrl+C` copy and opt-out regions).
   - App-level **`RaviaOffscreenRenderer`** over `RaviaHeadlessRenderer` supporting live-window coexistence, arbitrary export dimensions, and **synchronous pre-decoded image handles** (zero placeholder frames in exports/thumbnails).
2. **M5b — 2D `<Canvas>` Vector Primitive, 2D Virtualized `<DataGrid>`, Advanced Gestures, FLIP Layout Motion & Shortcuts:**
   - Zero-GC 2D `<Canvas>` draw-list: rects/rounded rects, ovals/ellipses, lines, **dashed lines/outlines**, **stroked polylines with round caps/joins**, circles/pins, and **sub-rect image blitting** (`DrawImageRect`).
   - **2D Virtualized Sticky-Header `<DataGrid>` / `<TableView2D>`:** Simultaneous horizontal + vertical virtualization with pinned header rows and pinned row-header columns, spreadsheet-style cell range selection (mouse drag, `Shift+Click`, `Arrow`/`Shift+Arrow`, `Ctrl/Cmd+A`, `Ctrl/Cmd+C` TSV copy), edge auto-scroll during drag/selection, and right-click context menus (`gastro-support` planning grid benchmark).
   - Multi-touch & trackpad **pinch-scale + focal point**, zero-GC **gesture disambiguator** (eager pan inside scrollables, nested scroll handoff, tap/long-press/drag), **in-app drag-and-drop** (`Draggable<T>` / `DropTarget<T>` with lifted overlay elevation + `GlobalToLocal`), and **desktop mouse cursors**.
   - **Automatic FLIP Layout / Position Animations (`transition-layout`):** Compare `@key`/`StableKey` `LayoutBox` positions across Ping-Pong `FrameArena` frames to spring-glide reordered drag-and-drop items, inserted/removed list rows, and sliding segmented pills using post-layout GPU translates (`0 B` GC).
   - Window/route-scoped **`Shortcuts` / `Actions`** (`Cmd` vs `Ctrl`, `includeRepeats: false`, text-input deferral) plus `KeyUp` and live held-modifier queries (`Alt` suspend snapping).
3. **M5c — `Ravia.Maps` & First-Class `Ravia.MapLibre` (Absorbs Original `M3c`):**
   - **2D Slippy Map (`Ravia.Maps`):** Tile-based slippy map over `M5b`'s 2D `<Canvas>` + pinch/pan gestures: Web Mercator projection, pluggable disk/offline tile cache, GPX polyline layer, GPU-projected `.ravia` `<MapMarker>` overlays, and identical static export via `RaviaOffscreenRenderer` (`pt_app` benchmark).
   - **First-Class Vector Maps (`Ravia.MapLibre` — `M5c.2` core + `M5c.3` MapLibre GL JS Parity Tiers 1–3):** `maplibre-native-c` over `<GpuViewport>` external texture import (mapping cleanly to `maplibre-gl` on `M7b` `Ravia.Web`): custom style URLs, **globe projection**, dynamic vector-tile & GeoJSON sources/layers, route/direction polylines, hotspot/feature hit-testing (`QueryRenderedFeatures`), animated `FlyTo`/`FitBounds`, live GPS + compass heading puck, plus full MapLibre GL JS parity in **`M5c.3`** (Tier 1: camera/gesture/pointer events, bounds & constraints, runtime layer property/filter/visibility mutation, vector `SetFeatureState`, interaction toggles; Tier 2: GeoJSON clustering + queries, runtime sprites/`OnStyleImageMissing`, `TransformRequest`/custom HTTP headers, `QuerySourceFeatures`, `CameraPadding`; Tier 3: offline region packs & cache ops, kinetic fling inertia, keyboard nav, 3D DEM terrain/sky/light, static image export, declarative `<MapPopup>`) (`Spotgide-Blazor` benchmark).
4. **M5d — `Ravia.A2Ui` (A2UI v1.0 Generative UI Renderer, independent parallel slice after `M4`):**
   - Separate, opt-in pure `net11.0` package (`src/Ravia.A2Ui`, depending only on `Ravia` + `Ravia.Controls` + optional `Ravia.Video` adapter — `0 B` overhead for non-using apps and portable to Phase-2 `Ravia.Web`).
   - **NativeAOT Protocol Engine:** Transport-agnostic A2UI v1.0 JSON stream ingestion (`createSurface` with single-message inline init, `updateComponents`, `updateDataModel`, `deleteSurface`, `callRendererFunction`) and `renderer_to_agent` event emission (`userAction`, `callAgentFunction`) using `System.Text.Json` source generation (`[JsonSerializable]`, zero reflection / zero trim warnings; pluggable over A2A, MCP, AG-UI, SSE, WebSockets, or local LLMs).
   - **Reactive Surface & `@path` Data Model:** Flat indexed `A2UiSurfaceState` + RFC 6901 JSON Pointer 1-way/2-way bindings via per-path version epochs / `RaviaObservable`, preserving subtree memoization and **`0 B` steady-state GC** during rendering, scrolling, and animations.
   - **Trusted Basic Catalog & Reflection-Free Custom Catalogs (`@catalogId`):** Full A2UI v1.0 Basic Catalog (`Row`, `Column`, `List`, `Card`, `Tabs`, `Modal`, `Divider`, `Text`, `Image`, `Icon`, `Video`, `AudioPlayer`, `Button`, `TextField`, `CheckBox`, `ChoicePicker`, `Slider`, `DateTimeInput`), built-in formatting/logic functions & `@checks` validation, `@accessibility` → `AccessibilityTreeBuilder` mapping, `<A2UiSurface>` component, and AOT-safe custom catalog registration (`[A2UiCatalogComponent]` binder + JSON Schema catalog manifest generator).

**Done when:** An interactive page-canvas + map sample supports drag/resize/rotate/pinch/snap/undo shortcuts with bundled variable fonts and exports a pixel-accurate offscreen PNG with `0 B` steady-state GC, and an A2UI v1.0 `<A2UiSurface>` sample streams, binds 2-way `@path` inputs, mixes a custom `@catalogId` control, and passes `Ravia.Testing` + NativeAOT `0 B` steady-state GC checks.

*Status: ✅ **Done** (`43480e7`, `7210ca5`/`4b990bd`, `6048b90`/`0c8c2ca`, `d809e8b`/`22e64a0`, `f0073e9`, `77527cc`/`a7b67b4`, `d4a9a78`, `71291e6`/`f63f9a6`, `9ff4a88`/`6b03546`, `bf1c75b`; [`milestones/m5.md`](milestones/m5.md)).*

---

### M6 — Extensible `Ravia.Bridge`, Native Swift/Kotlin/Rust Plugins & `pt_app` Production Validation · L

**Goal:** Enable clean app-level OS integrations, federated third-party native platform plugins (C#, Swift, Kotlin, and Rust without `Maui.Essentials`), and automated Rust domain-engine interop—validated by rewriting **`pt_app` (Perfect Timeline)** on macOS, iOS, and Android against Rust **`pt-engine`**, then shipping public NuGet packages.

**Before starting:** Create `milestones/m6.md` with detailed `§0` forks and slice breakdown grounded against `~/work/perfecttimeline/code/rust/pt-app/pt_app` (`ios/Runner/`, `macos/Runner/`, `android/app/src/main/kotlin/`, `pt_app/rust/src/api/`) and `~/work/perfecttimeline/code/rust/pt-app/pt-engine`. Choose the Rust → C# NativeAOT FFI pipeline (**UniFFI C#** vs. **`csbindgen` + AOT serialization**), lock `RaviaAppBuilder` / `IRaviaPlugin` registration shape, and confirm Swift `.xcframework` / Android Kotlin `.aar` packaging targets.

**Slices:**
1. **M6a — Extensible `Ravia.Bridge`, `RaviaAppBuilder`, Host Hooks & Swift/Kotlin Native Plugins:**
   - **AOT-Trim-Safe Plugin & Service Registration:** Explicit `RaviaAppBuilder` + `IRaviaPlugin` (`builder.UseVideo()`, `builder.UseGeolocation()`, etc. — unused plugins trim to `0 B` under NativeAOT, replacing hardcoded factory slots on `WindowOptions`) backed by an `O(1)` static generic-slot service registry (`RegisterService<T>` / `TryGetService<T>` / `ReplaceService<T>`, zero boxing, zero reflection) on `RaviaBridgeServices`—enabling live-app E2E test builds to swap OS-dialog/hardware-backed `Ravia.Bridge` services (`IFileDialog`, `IGeolocation`, `IShare`, etc.) with deterministic fakes cleanly without touching app UI code.
   - **Expanded Core `Ravia.Bridge`:** `IAppDirectories` (`AppSupport`, `Cache`, `Temp`), folder picker, save-as dialog, multi-file/photo picker, file sharing & OS export saver, **`IWebAuthenticator`** (OAuth2/OIDC PKCE via `ASWebAuthenticationSession` / Chrome Custom Tabs), **`IDeepLinkService`** (`custom://` URL schemes, iOS Universal Links, Android App Links), **`IMediaPicker`** (camera photo/video capture), and optional **`IPrintService`** (A4 document/QR printing via `NSPrintOperation` / `UIPrintInteractionController` / Android `PrintManager` / Web `window.print()`).
   - **Typed OS Host Hooks (Zero Host Forking):** Expose `IAndroidHostHooks` (`CurrentActivity`, permission & `ActivityResult` launchers, `OnCreate`/`OnNewIntent`, foreground-service / lifecycle hooks — for SAF `DocumentFolder`, `content://`, MediaStore, MLKit `PhotoVision`, `VideoExport`, FCM push, GPS/background uploads) and `IAppleHostHooks` (`AppDelegate`/scene callbacks, `OpenUrl`/`ContinueUserActivity`, `DidRegisterForRemoteNotifications`/`DidReceiveRemoteNotification`, `HandleEventsForBackgroundUrl`, security-scoped bookmarks, `excludeFromBackup`) via `IBridgeHostContext` so apps and third-party plugins never fork `Ravia.Host.*`.
   - **Federated Native Swift & Kotlin Platform Plugins, `Ravia.Camera`/`Ravia.RichText` & `dotnet new raviaplugin`:** Support Flutter-style federated native plugins (`Foo.Ravia.Abstractions` + multi-target or per-OS adapters, independent of `Maui.Essentials`):
     - *Apple (Swift — iOS & macOS):* Swift Package exposing a thin `@_cdecl` C-ABI shim + `[UnmanagedCallersOnly]` C# callbacks (`0 B` GC on streaming updates), packed as a prebuilt dynamic `.xcframework` (`ios-arm64`, `ios-arm64-simulator`, `macos-arm64`) and auto-linked via `buildTransitive/*.targets` (`<NativeReference Kind="Framework">`).
     - *Android (Kotlin):* Gradle Kotlin module exposing a `@JvmStatic` facade compiled to `.aar`, packed via `<AndroidLibrary>` + deduplicated NuGet/`<AndroidMavenLibrary>` dependencies and wired to `IAndroidHostHooks`.
     - *Reference Ecosystem Packages & Template:* `dotnet new raviaplugin` scaffolding the shared `net11.0` contract, Swift/Kotlin native modules, `buildTransitive/*.targets`, and a headless `Ravia.Testing` fake-service test project; optional **`Ravia.Camera`** (`<NativeHost>` live camera preview + QR/barcode scanner via `AVCaptureVideoPreviewLayer`/`VNDetectBarcodesRequest` & `CameraX`/MLKit) and optional **`Ravia.RichText`** (structured WYSIWYG rich-text editor over `M5a`'s `<RichText>` + IME).
2. **M6b — Rust App FFI & Multi-Target Cargo/MSBuild Workflow:**
   - Automated Rust → C# NativeAOT binding pipeline for app Rust crates (`pt-engine`: nested structs, tagged enums, `Vec`, `Result`, async progress, raw byte/pixel slices).
   - Unified MSBuild ↔ Cargo targets compiling and bundling both `ravia_native` and app crates for `osx-arm64`, `ios-arm64` (+ simulator `XCFramework`), and `android-arm64`.
3. **M6c — `pt_app` Rewrite, Visual & IDE Inspector Polish, Ecosystem Docs & NuGet Launch:**
   - Full `pt_app` port (Home, Timeline/Filmstrip, Album Editor, Template Canvas Editor, Map, Offscreen Export) on macOS, iOS, and Android with `Ravia.Testing` suite.
   - **Native IDE Inspector Panels:** Add **Live Visual Tree** & **Live Property Explorer** tool windows directly inside `tools/rider-plugin/` and `tools/vscode-extension/` connected to `M4d`'s `Ravia.Diagnostics` JSON-RPC endpoint (tap-to-pick on desktop/emulators, Chrome-style Flexbox box model, live `StyleOverride` tweaking, double-click jump to `.ravia:line`).
   - Visual & DX polish fed back into Ravia: `BackdropFilter` frosted glass (blur + saturation), foreground **element Gaussian blur (`blur-*` / `blur-3xl`)** & multi-shadow, cascaded **OS accessibility & theme preferences** (`PrefersReducedMotion`, `PrefersReducedTransparency` driving `BackdropFilter` solid fallback, `PrefersHighContrast`, live `SystemColorScheme`), shared-element **`HeroKey` route transitions** (e.g., photo grid → `FocusView`), and mobile Hot Reload polish.
   - **Library & Plugin Authoring Guide (`learn/`):** Publish end-to-end Learn guides + compile-checked snippets for Tier-1 `.ravia` component libraries (`Ravia.Controls` reference), Tier-2 GPU/Canvas/NativeHost controls (`Ravia.Video` / `Ravia.Maps`), and Tier-3 federated C#/Swift/Kotlin/Rust platform plugins, alongside claiming the `Ravia` and `Ravia.*` NuGet package prefix (`0.1.0-alpha` / `0.1.0`).

**Done when:** `pt_app` runs on macOS, iOS, and Android over Rust `pt-engine` with feature parity against the Flutter shell, within Ravia's memory and `0 B` GC budgets, a reference Swift/Kotlin native plugin packages and runs cleanly through `RaviaAppBuilder`, and `Ravia.*` NuGet packages are published.

*Status: 🟡 **In progress** ([`milestones/m6.md`](milestones/m6.md) — `§0` forks `R1`–`R9` locked; `M6a.1` shipped `11a6c5a`/`c4a4cc7`; `M6a.2` shipped `9b62291`; `M6b` shipped `4a906b0`; `M6c.1a` shipped `ff4b0d0`/`1a56bd0`; `M6c.1b` shipped `3d01c8b`/`2419e08`; `M6c.2a` shipped `dbbfe54`/`b5db0ff`, `26/26` `0.1.0-alpha.1` live on NuGet.org; `M6c.2b.1` Stage 1 verified in `pt-app/dotnet/`; **`0.1.0-alpha.2` (`G1`–`G8`) implemented & gate-verified locally** in `RaviaUi`, ready for commit & NuGet.org publish before Stage 2 — [`pt-rewrite-gaps.md`](pt-rewrite-gaps.md)).*

---

### M7 — Windows & Linux Desktop Hosts + Phase-2 Web (`Ravia.Web` / `Ravia.WebGpu`) · L

**Goal:** Complete full 5-OS native desktop/mobile parity (matching Flutter's platform reach) and unlock Ravia's semantic-HTML Web advantage.

**Before starting:** Create `milestones/m7.md` with detailed `§0` forks and slice breakdown (Win32/Linux host & bridge parity; target-neutral `.ravia` compiler boundary for `Ravia.Web` vs. `Ravia.WebGpu`).

**Slices:**
1. **M7a — Windows & Linux Desktop Hosts:**
   - **Windows (`Win32` + `D3D12`):** Thin `HWND` `INativeWindowBackend`, TSF/`IMM32` IME, UI Automation accessibility, Media Foundation DXGI `<Video>`, Win32 `Ravia.Bridge` (COM dialogs, Credential Manager, tray/menu bar).
   - **Linux (`Wayland` / `X11` + `Vulkan`):** Thin `INativeWindowBackend`, IBus/Fcitx IME, AT-SPI accessibility, `VA-API`/DMA-BUF `<Video>`, XDG Desktop Portals `Ravia.Bridge`.
2. **M7b — Phase-2 Web (`Ravia.Web` Semantic HTML + `Ravia.WebGpu`):**
   - Target-neutral `.ravia` compiler backend: **`Ravia.Web`** (Blazor WASM `net11.0-browser`, `[JSImport]`, zero `IJSRuntime` in app code, semantic HTML + Tailwind CSS, HTML5 `<video>`, `MapLibre GL JS`) for standard/content apps, plus **`Ravia.WebGpu`** (`ravia_native` WASM + WebGPU `<canvas>`) for studio/canvas apps.
   - **Web App Ergonomics & Browser Bridge (`gastro-support` / `Spotgide` Web parity):** Web Push (VAPID + Service Worker), browser `beforeunload` dirty-form guard wired to `ICanDeactivate`, `history.replaceState` query sync & URL token scrubbing, cross-tab `BroadcastChannel` session sync, browser file/CSV download trigger, and `IPrintService` (`window.print()`).

**Done when:** Shared `.ravia` apps run natively on Windows, macOS, Linux, iOS, and Android, plus Web (`Ravia.Web` semantic HTML and `Ravia.WebGpu` canvas) from one component codebase.

*Status: ⬜ **Not started**.*

---

## Changelog

| Version | Date | Summary |
|---|---|---|
| v1.11 | 2026-12-06 | Added **`M5c.3` (`Ravia.MapLibre` MapLibre GL JS Events & Methods Parity — Tiers 1–3)** immediately after `M5c.2`: Tier 1 (camera/gesture/pointer events, bounds & constraints, runtime layer property/filter/visibility mutation, vector feature state, interaction toggles), Tier 2 (GeoJSON clustering + cluster queries, custom sprites/`OnStyleImageMissing`, `TransformRequest`/custom HTTP headers, `QuerySourceFeatures`, `CameraPadding`), and Tier 3 (offline region downloads & cache ops, kinetic fling inertia, keyboard nav, 3D DEM terrain/sky/light, still image snapshot, `<MapPopup>`). |
| v1.10 | 2026-12-03 | Added **`gastro-support`** (Flutter + ASP.NET Core .NET 11) as Ravia's third real-world reference benchmark and folded its 6 gaps with zero conflict against in-flight `M4b.2a` and upcoming `M4b.2b`: dedicated **`M4b.3`** slice (`ICanDeactivate` dirty-route leave guards blocking back/swipe-back/tabs, nested shell drill-ins with deep-link parent fallback, right-click `OnContextMenu`, `<TextInput>` OS `AutofillContentType` hints); `<SelectionArea>` read-only text selection & `<SvgImage>` multi-color SVG (`M5a`); 2D virtualized sticky-header `<DataGrid>` (`M5b`); optional `IPrintService` (`M6a`); cascaded OS `AccessibilityPreferences` / `SystemColorScheme` (`M6c`); and Web Push / `beforeunload` / `history.replaceState` URL scrubbing / `BroadcastChannel` / browser file download (`M7b`). |
| v1.9 | 2026-12-03 | Added **`Spotgide-Blazor`** (Blazor+MAUI+Web) as Ravia's second reference benchmark alongside `pt_app` and folded its 8 identified gaps without conflicting with in-flight `M4b.1`: `<DatePicker>`/`<Calendar>`, `<Carousel>`/`<PagerView>`, `<ScrollView>` pull-to-refresh & `OnEndReached`, persistent multi-detent `<BottomSheet>`, and `<Form>`/`<ValidationMessage>` (`M4b.2`); custom `@theme` / `ravia.theme.json` + `/opacity` + `bg-[#...]`, zero-reflection compile-time Constructor DI (`IServiceProvider` + primary constructors + opt-in `IServiceScope` disposal) & `@inject`/`[Inject]`, and reactive `ILocalization` (`M4e`); `RGBA8` color emoji atlas, inline attributed `<RichText>` spans, and GPU linear/radial gradients (`M5a`); first-class `Ravia.MapLibre` vector/globe maps (`M5c`); `IWebAuthenticator` (OIDC PKCE), `IDeepLinkService`, `IMediaPicker`, full APNs/background-URL `IAppleHostHooks`, plus optional `Ravia.Camera` QR scanner & `Ravia.RichText` editor (`M6a`); and foreground `blur-*` (`M6c`). |
| v1.8 | 2026-12-02 | Added **`M5d` (`Ravia.A2Ui`)** — opt-in pure `net11.0` A2UI v1.0 generative UI renderer (`<A2UiSurface>`, transport-agnostic NativeAOT `System.Text.Json` source-gen ingestion, flat indexed `A2UiSurfaceState` with RFC 6901 `@path` reactive bindings and `0 B` steady-state GC, full Basic Catalog over `Ravia.Controls` + AOT-safe custom `@catalogId` catalogs & JSON Schema manifest generation), scheduled as an independent parallel slice right after `M4` closes. |
| v1.7 | 2026-12-02 | Added unified **`IRaviaDriver`** live-app E2E automation (no Playwright/Patrol/Appium): shared `IRaviaDriver` contract in `M4c` (`RaviaTestHost`), **`RaviaRemoteDriver : IRaviaDriver`** over `M4d`'s `Debug`-only `ws://127.0.0.1:5921` JSON-RPC endpoint (deterministic `WaitForSettledAsync`, runtime errors/metrics, CI mobile permission pre-grant helpers `adb shell pm grant` / `xcrun simctl privacy grant`, and MCP agent-to-E2E test export), plus E2E `ReplaceService<T>` deterministic `Ravia.Bridge` service fakes on `RaviaAppBuilder` in `M6a`. |
| v1.6 | 2026-12-02 | Added AI-friendly & high-precision visual UI authoring tools: automated visual/layout linter checks (overflow/clipping, interactive overlap, `< 44 pt` touch targets, WCAG contrast) + paired PNG/Layout-JSON dumps & mockup heatmap diffing (`M4c`); `[RaviaPreview]` isolated headless multi-viewport/theme PNG/redline/JSON CLI (`ravia preview`), token/component schema dump, and thin `Ravia.Diagnostics` MCP bridge pulled forward from `M6c` into `M4d`. |
| v1.5 | 2026-12-02 | Added 4-tier external component library & native platform plugin roadmap: dedicated **`M4e`** slice (after `M4b`–`M4d`, zero conflict with in-flight `M4` slices) for Tier-1 `.ravia` Class Libraries (`_Imports.ravia` / `<RaviaUsing>`, compile-time `[assembly: RaviaAssetPackage]` + `asset://{PackageId}/...`, NuGet `.xml` LSP docs, `dotnet new ravialib`), cross-package `<RaviaFont>` in `M5a`, `RaviaAppBuilder` / `IRaviaPlugin` + `O(1)` generic service registry + typed `IAndroidHostHooks`/`IAppleHostHooks` + federated Swift (`.xcframework`) & Kotlin (`.aar`) native plugin pipeline (`dotnet new raviaplugin`) in `M6a`, and Learn authoring guides in `M6c`. |
| v1.4 | 2026-12-02 | Added tablet-first progressive/responsive layouts: `Display.None` (`hidden`), compile-time Tailwind breakpoint prefixes (`sm:`–`xl:`), cascaded `ViewportInfo` / `WindowSizeClass` (`Compact`/`Medium`/`Expanded`, `InputModality`), and `BreakpointEpoch` invalidation (`M4a`), plus `<AdaptiveScaffold>`, `<SplitView>`, and exposed `taffy` auto-fit CSS Grid (`M4b`). |
| v1.3 | 2026-12-02 | Added 5-layer zero-GC animation architecture: expanded `AnimationPool` (tweens, velocity handoff, loops, color lerp), post-layout GPU `Translate`/`Scale`/`Opacity`, and declarative Tailwind transitions (`M4a`); `<AnimatedPresence>`, press/SDF tap-ripple feedback, and gesture-coupled route/sheet transitions (`M4b`); automatic `transition-layout` FLIP position animations for drag-and-drop & reordering (`M5b`); and shared-element `HeroKey` transitions (`M6c`). |
| v1.2 | 2026-12-02 | Added `.ravia` `#line` breakpoint emission (`M4a`), `M4d` (`dotnet new ravia` single-project / `--split` templates, `Ravia.App.targets`, multi-platform F5 debugging, `Ravia.Diagnostics` Debug-only JSON-RPC agent & GPU box-model overlay), and native Rider/VS Code Live Visual Tree & Live Property Explorer panels + optional MCP bridge (`M6c`). |
| v1.1 | 2026-12-02 | Added explicit **`pt_app` & `pt-engine` reference benchmark** paths and key files (`~/work/perfecttimeline/code/rust/pt-app/pt_app`, `pt-engine`) and noted that detailed milestone plans/progress currently cover `M0`–`M4`, while `M5`–`M7` need per-milestone detailed roadmaps & progress files created against `pt_app` before starting. |
| v1.0 | 2026-12-02 | Initial unified `M0`–`M7` roadmap in `doc/roadmap/roadmap.md`, merging [`doc/05-roadmap-and-engine-checklist.md`](../05-roadmap-and-engine-checklist.md) with the `pt_app` (Perfect Timeline) + Rust `pt-engine` rewrite requirements; original `M3c` Maps moved to `M5c` after 2D `<Canvas>`, gestures, and offscreen export. |
