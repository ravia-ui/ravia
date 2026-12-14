# Ravia UI — Implementation Roadmap

| | |
|---|---|
| **Status** | v1.15 (2026-12-14) — promotes **`M12` Production Web (`Ravia.Web` Semantic HTML + `Ravia.WebGpu` Engine, Controls/Media/Bridges Parity, `--web` Templates, `ravia package web`, NuGet & Live Browser E2E)** as the next parallel `Lanes A–E` milestone ([`milestones/m12.md`](milestones/m12.md), Waves `5A`–`5D` — 100% buildable & browser-testable on macOS), moves **`M9` Windows & Linux Desktop Hosts** down into a **separate hardware-gated track** (executed later on dedicated Windows & Linux machines), and keeps **`M10` `Ravia.Three`** on its independent Lane F model track; builds on `v1.14` (`M11` ✅ Complete); history in [Changelog](#changelog) |
| **Date** | 2026-12-14 |
| **Based on** | [Vision](../01-vision-and-motivation.md), [Architecture & Rendering](../02-architecture-and-rendering.md), [Cross-Platform & Mobile](../03-cross-platform-and-mobile.md), [Engine Checklist](../05-roadmap-and-engine-checklist.md), Flutter+Rust benchmark `~/work/perfecttimeline/code/rust/pt-app/pt_app` + `pt-engine`, Blazor+MAUI+Web benchmark `~/work/Spotgide/code/frontend/Spotgide-Blazor`, and Flutter+.NET 11 benchmark `~/work/gastro-support/code` |

This roadmap turns Ravia UI's vision—**Flutter-level cross-platform compatibility, Blazor-style `.ravia` control ergonomics, ~35–45 MB NativeAOT footprint, `0 B` steady-state GC, and semantic-HTML Phase-2 Web**—into an ordered series of milestones (`M0`–`M7`). Milestones are sized relatively (**S** ≈ small, **M** ≈ medium, **L** ≈ large) rather than with fixed dates.

Live status, session hand-over, per-milestone slice checklists, and parallel multi-agent swimlane trackers live in [`progress.md`](progress.md), [`milestones/`](milestones/), [`flutter-parity-parallel-roadmap.md`](flutter-parity-parallel-roadmap.md), and [`lanes/`](lanes/README.md).

> **Planning horizon note:** Detailed plans and milestone progress trackers exist for **`M0`–`M6`** (`doc/plans/` + `milestones/m3.md`–`m6.md`), and multi-agent wave trackers + copy-pasteable prompts for **`M6d`–`M8`, `M11`, & `M12` (`Lanes A–E`)** live under [`lanes/`](lanes/README.md), [`milestones/m11.md`](milestones/m11.md), and [`milestones/m12.md`](milestones/m12.md). Two tracks run **separately** outside the active single-Mac `Lanes A–E` wave schedule:
> - **Separate Hardware-Gated Track — `M9` (Windows & Linux desktop hosts):** Moved down the roadmap to be checked out and implemented directly on dedicated Windows & Linux machines.
> - **Separate Independent Model Track — `M10` (`Ravia.Three` 3D, Lane F):** Tracked in [`milestones/m10.md`](milestones/m10.md) and [`lanes/lane-f-3d-three.md`](lanes/lane-f-3d-three.md); treat it as a non-blocker and exclude it when planning parallel waves across `Lanes A–E`.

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
    M0["M0: Walking skeleton"] --> M1["M1: Razor compiler and reactive core"]
    M1 --> M2["M2: Core controls, mobile hosts and LSP"]
    M2 --> M3["M3: GpuViewport, Video, NativeHost and Fragments"]
    M3 --> M4["M4: Blazor app DX, Ravia.Controls and Testing"]
    M4 --> M5["M5: Studio canvas, fonts, 2D Canvas and Maps"]
    M5 --> M6["M6 + M6d: Bridge, Rust FFI, pt_app and IME fixes"]
    M6 --> M7["M7: Global fonts, BiDi, l10n, Generics and Web Foundation"]
    M7 --> M8["M8: Controls v2, Audio/Camera, Bridges and CLI"]
    M8 --> M11["M11: Expo-Grade App, Router and Plugin DX"]
    M11 --> M12["M12: Production Web (Ravia.Web + Ravia.WebGpu, Parity, Packaging and Browser E2E)"]
    M5 -.-> M10["Separate Track — M10: Ravia.Three 3D (Independent Lane F)"]
    M7 -.-> M10
    M11 -.-> M9["Separate Track — M9: Windows and Linux Hosts (Dedicated Machines)"]
```

| Milestone | Outcome | Size | Key risk checks |
|---|---|---|---|
| **M0** Walking skeleton | NativeAOT window, 4 MB Ping-Pong `FrameArena`, `taffy` + `wgpu` single-pass SDF/text, `< 35 MB`, `0 B` GC | M | `0 B` GC & `< 35 MB` baseline |
| **M1** `.razor` compiler & reactive core | Roslyn incremental source generator, compile-time Tailwind, subtree memoization, `Debug` Hot Reload | M | Hot Reload rude-edit safety |
| **M2** Core controls, mobile hosts & LSP | `<ScrollView>`, `<Virtualize>`, `<TextInput>` + IME, `<Image>` LRU, macOS bridge + a11y, bare iOS/Android hosts + `Maui.Essentials`, `.ravia` LSP + Rider plugin | L | Mobile host & `0 B` GC touch/safe-area |
| **M3** `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments | Offscreen `wgpu` slots, zero-copy hardware YUV video + DRM underlay, `RenderFragment<T>`, `StyleOverride`, composite `<Video>` | L | Zero-copy Metal/Vulkan YUV & ABI parity |
| **M4** Blazor app DX, `Ravia.Controls`, Animations, Responsive Layouts, Libraries, `Ravia.Testing` & Dev Tooling | Dynamic `Style`, `#line` `.ravia` breakpoints, `[CascadingParameter]`, `Observe(ViewModel)`, `@bind`, responsive Tailwind (`sm:`–`xl:`, `hidden`) + `ViewportInfo`/`WindowSizeClass` + `taffy` auto-fit `<Grid>` + `<AdaptiveScaffold>`/`<SplitView>`, declarative transitions + GPU `Translate`/`Scale`/`Opacity` + press/ripple & animated Navigation/sheets, standard form kit, Tier-1 `.ravia` component libraries (`_Imports.ravia`, `asset://{PackageId}/...`, NuGet `.xml` LSP docs), `RaviaTestHost`, `dotnet new ravia` & `dotnet new ravialib`, `Ravia.Diagnostics` | L | Zero-GC cascading context, `ElementNode` ABI side-table, `BreakpointEpoch` invalidation, zero-reflection cross-package assets, zero-overhead Debug inspector |
| **M5** Studio canvas, variable fonts, 2D `<Canvas>`, FLIP Drag-and-Drop, `Ravia.Maps` & `Ravia.A2Ui` | 2D `Rotation`/crop, bundled & NuGet-package variable fonts, app-level offscreen PNG export, 2D vector draw-list, pinch/drag-and-drop with FLIP position animations, shortcuts, slippy tile + GPX `Ravia.Maps`, and opt-in `Ravia.A2Ui` (A2UI v1.0 generative UI renderer) | L | Inverse-transform hit-testing, offscreen sync images & NativeAOT zero-reflection A2UI catalogs |
| **M6** (+ **M6d**) Extensible `Ravia.Bridge`, Native Swift/Kotlin/Rust Plugins, `pt_app` rewrite & control/IME stabilization | `RaviaAppBuilder`/`IRaviaPlugin`, `O(1)` generic service registry, iOS/Android/macOS native host hooks, federated Swift (`.xcframework`) & Kotlin (`.aar`) plugin pipeline + `dotnet new raviaplugin`, automated Rust→C# NativeAOT FFI + Cargo/MSBuild, end-to-end `pt_app` rewrite + NuGet launch, plus **`M6d`** mobile multiline `<TextArea>`/`<RichTextEditor>` IME fixes, `<TextInput>` Undo/Redo/>2 KB paste/UAX #29, `<ErrorBoundary>`, Android `INotifications` & `<RaviaIcon>`/Splash | L | `pt-engine` NativeAOT FFI, Swift/Kotlin plugin linking, multiline mobile IME & `FrameArena` fault rollback |
| **M7** Global typography, BiDi/RTL, compile-time `l10n`, `.ravia` generics, macOS multi-window & Phase-2 Web | Lazy `0 B` dirty-RAM OS system-font fallback (`CoreText` + Android NDK), Unicode BiDi/RTL + logical Tailwind tokens & per-side borders, compile-time `.arb`/`.l10n.json` CLDR plural Source Generator (`0 B` GC), `@typeparam T` generic `.ravia` components + `@ref`/`@inherits`, macOS multi-window/file-drop, and target-neutral `Ravia.Web` (semantic HTML) + `Ravia.WebGpu` | L | `0 B` startup dirty RAM font fallback, zero-boxing `@typeparam`, target-neutral `.ravia` boundary |
| **M8** Flutter parity ecosystem: Sliver scroll, Controls v2, Bezier `<Canvas>`/Lottie, Audio/Camera, commercial bridges & `ravia` CLI | Multi-section Sliver scroll, expanded `Ravia.Controls` v2, Bezier `CanvasPath`/`DrawText`/Animated GIF/Lottie, `Ravia.Audio`, `Ravia.Camera` capture, reuse-backed `Maui.Essentials`/Biometrics/StoreKit 2/Play Billing/APNs/FCM/`<WebView>` packages, mobile `IRestorationState`, Add-to-App `RaviaView`, DevTools profilers, and `ravia doctor` / `ravia run --watch` / `ravia package` (`.app`/`.dmg`) | L | Unused monorepo plugins trimmed to `0 B`, `0 B` GC Sliver virtualization & state restoration fidelity |
| **M11** Expo-Grade App, Router & Native Plugin DX (`Lanes A–E`) | Compile-time `@page` & strongly-typed `Routes.*` generator + 1-line `UseUniversalLinks()`, Zero-`Platforms/` CNG entrypoint synthesis & `<RaviaPermission>`/`<RaviaDeepLink>` MSBuild Config Plugins (`RAV060`), `Ravia.WebView` v1.1 `ravia-asset://` bundle scheme & `JsonTypeInfo<T>` typed RPC, zero-GC `<Image ThumbHash TransitionMs>` placeholders & cross-fade, `[RaviaNativeModule]` Swift/Kotlin bridge generator & SwiftUI/Compose `NativeViewAdapter<TProps>`, `ravia add`/`ravia package ios\|android`/`ravia routes --well-known`/Wi-Fi QR debug pairing, and opt-in NativeAOT `Ravia.Sqlite` + shared App-Group storage | L | Zero-reflection `@page` & `NativeModule` codegen, `0` `ElementNode` ABI growth on `ThumbHash`, ejectable `Platforms/` override safety |
| **M12** Production Web (`Ravia.Web` + `Ravia.WebGpu` Parity, CLI, Packaging & Live Browser E2E, `Lanes A–E`) | `Ravia.WebGpu` real glyph/emoji atlas, images, 2D `<Canvas>`, & full input/IME; `Ravia.Compiler` compile-time tree-shaken `ravia-generated.css` & `Ravia.Web` full DOM/Top-Layer/responsive/virtualization/SPA `<Link>` parity; `Ravia.Controls` v1+v2 + `Ravia.RichText` + `Ravia.A2Ui` + `BrowserHistoryBridge` sync; full `Ravia.Bridge` + opt-in Web `<Video>`/`MapLibre`/`Audio`/`Camera` adapters; `dotnet new ravia --web`, `ravia add web\|webgpu`, `ravia package web`, live Chromium/Playwright E2E (`make verify-web`), and `Ravia.Web*` NuGet packaging (`31 → 33+`) | L | `0 B` steady-state GC on DOM & WebGPU, zero-Node compile-time CSS, `0 B` trim for unused Web media/map adapters, live Metal-backed Chromium WebGPU E2E |
| **M9** *(Separate Track — Dedicated Windows & Linux Machines)* Windows & Linux desktop hosts | Win32 `HWND` + `D3D12` (TSF IME, DirectWrite fallback, UIA, MediaFoundation, `.msix`/Velopack, VS extension) and Linux Wayland/X11 + `Vulkan` (IBus/Fcitx, Fontconfig, AT-SPI, VA-API, XDG Portals, `AppImage`/Flatpak) + `android-x64`/`osx-x64` RIDs | L | Cross-OS `INativeWindowBackend` parity & `< 45 MiB` idle NativeAOT on dedicated Windows/Linux hardware |
| **M10** *(Separate Track — Independent Lane F)* `Ravia.Three` — three.js-compatible 3D | three.js-identical imperative API (`Scene`, `PerspectiveCamera`, `Mesh`, `MeshStandardMaterial`, `WebGPURenderer`, `GLTFLoader`, `OrbitControls`, `Raycaster`, `AnimationMixer`) + R3F/`drei`-style `.ravia` layer (`<ThreeCanvas>`, `<Mesh>`, `OnFrame`, `<Html>`), native Rust `wgpu` renderer on the shared device via `<GpuViewport>` (PBR, shadows, IBL, skinning, instancing, post-FX), Phase-2 real-three.js web adapter | L | `0 B` GC with three.js-style mutation, `0 B` size for non-3D apps, visual parity with three.js r186 goldens |

Ravia is **ready for real-world production app rewrites (`pt_app` on macOS, iOS, and Android) after `M6`**, reaches **full Flutter app-development & Expo-grade DX across macOS, iOS, and Android after `M7`–`M8` + `M11`**, ships **production-packaged Semantic HTML + WebGPU Web in `M12`** (all locally testable on macOS), and completes **6-platform parity with Windows and Linux on the separate `M9` track** when executed on dedicated Windows and Linux machines.

---

## 2. Definition of done (every milestone)

Every slice and milestone must satisfy the repository quality gates from [`AGENTS.md`](../../AGENTS.md):

- **Zero GC on hot paths:** `Render(ref FrameBuilder)`, layout, hit-testing, animations, and frame submission allocate **`0` bytes** on the managed GC heap (`GC.GetAllocatedBytesForCurrentThread()` delta `== 0`).
- **NativeAOT & zero warnings:** `<IsAotCompatible>true</IsAotCompatible>`, `<Nullable>enable</Nullable>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, zero `IL2026`/`IL3050` warnings, `make aot-check` green.
- **0.0% idle CPU & bounded memory:** Demand-driven frame loop; no unconditional game-loop ticking when idle; bounded VRAM/image/video caches with mobile background purge.
- **Thin hosts, zero `Microsoft.Maui.Controls`:** Bare `net11.0-ios` / `net11.0-android` and thin native desktop hosts; standalone `<UseMauiEssentials>true</UseMauiEssentials>` only behind `Ravia.Bridge`.
- **Modular files (`≤ 1,000` LOC):** Every non-test `.cs` and `.rs` file stays at or below 1,000 lines.
- **CI & Docs:** `make ci` (`fmt-check`, `lint`, `coverage` ≥ 90% line coverage across C# and Rust), `make aot-check`, and `make docs` (DocFX + Astro Starlight + compile-checked `learn/snippets/`) all pass.
- **Multi-model planning & review convergence:** Every slice runs `plan-critique-loop` (with a **different model** pinned for `plan-critic`) + `implementation-readiness-check` (**GO**) before coding, and `fresh-context-review-loop` (parallel dual-model `gemini-4-neon-high` + `gemini-4-carbon-high` read-only reviewers) + `spec-auditor` after coding.
- **Runnable `samples/` showcase:** Every feature slice ships an interactive, runnable example in `samples/` (plus `[RaviaPreview]` where applicable) so newly delivered capabilities can be visually and interactively reviewed post-merge.
- **Single-Mac parallel worktree isolation:** When running 2–3 concurrent agents across `Lanes A–E` on one Mac, follow [`lanes/README.md`](lanes/README.md) (`.worktrees/lane-{a..e}`, strict directory swimlanes, lane-scoped `make test-lane` with `-nr:false` during concurrent work, and serialized `make ci` + `make aot-check` + `make docs` + `dotnet build-server shutdown` on `main` at merge time). **Lane F (`M10` `Ravia.Three`) runs independently on a separate model track and is excluded from `Lanes A–E` wave-planning budgets (non-blocker).**
- **Plans & progress updated:** Plan locked in `doc/plans/`, progress ticked in `doc/roadmap/progress.md`, `doc/roadmap/milestones/m<N>.md`, or `doc/roadmap/lanes/lane-*.md`.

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

4. **M6d — Shipped Control, Mobile Multiline IME & Notification Stabilization (`Wave 1` Lanes C, D, E — [`flutter-parity-parallel-roadmap.md`](flutter-parity-parallel-roadmap.md)):**
   - **Mobile Multiline & Rich-Text IME (`Lane D` — `D1`):** Pooled multi-line `UITextView` (`IosTextInputOverlay`) & dynamic multiline `EditText` (`AndroidTextInputOverlay`), `RichTextEditor` mobile soft-keyboard IME session wiring, Android `NotificationManager` local `INotifications`, and macOS `NSHapticFeedbackManager` `IHaptics`.
   - **Core Text Editing & Fault Isolation (`Lane C` — `C1`):** Bounded zero-GC Undo/Redo (`Cmd/Ctrl+Z`) on `TextInputBuffer`, >2 KB clipboard paste without `stackalloc` truncation, UAX #29 Extended Grapheme Cluster & Unicode word-boundary navigation, and `<ErrorBoundary>` subtree `FrameArena` rollback.
   - **Icons, Launch Splash & Deterministic Golden Font (`Lane E` — `E1`):** `<RaviaIcon>` & `<RaviaSplashScreen>` single-SVG generator (`resvg` → iOS `AppIcon`/`LaunchScreen.storyboard`, Android adaptive icons + API 31+ splash, macOS `.icns`) and bundled deterministic CI golden test font in `Ravia.Testing`.

**Done when:** `pt_app` runs on macOS, iOS, and Android over Rust `pt-engine` with feature parity against the Flutter shell, within Ravia's memory and `0 B` GC budgets, a reference Swift/Kotlin native plugin packages and runs cleanly through `RaviaAppBuilder`, `Ravia.*` NuGet packages are published, and `M6d` text/IME/icon stabilization passes across macOS, iOS, and Android.

*Status: 🟡 **In progress** ([`milestones/m6.md`](milestones/m6.md) & [`lanes/`](lanes/README.md) — `§0` forks `R1`–`R9` locked; `M6a.1`–`M6c.2a`, `0.1.0-alpha.2`, `0.1.0-alpha.3` (`a48fe2a`), and **`0.1.0-alpha.4`** (`f160fcb` / tag `v0.1.0-alpha.4`, `31/31` verified) shipped; **`M6d` (`C1`, `D1`, `E1`) shipped**; `M6c.2b` `pt_app` rewrite remaining).*

---

### M7 — Global Typography, BiDi/RTL, Compile-Time `l10n`, `.ravia` Generics, Multi-Window & Phase-2 Web · L

**Goal:** Unlock global scripts without font-bundling bloat, bidirectional RTL apps, zero-GC CLDR pluralized localization, generic `.ravia` component authoring (`@typeparam T`), desktop multi-windowing, and Phase-2 Web (`Ravia.Web` semantic HTML + `Ravia.WebGpu` canvas)—100% testable locally on macOS, iOS, Android, and browsers ([`flutter-parity-parallel-roadmap.md`](flutter-parity-parallel-roadmap.md)).

**Slices (Parallelized across Lanes A, B, D — [`lanes/README.md`](lanes/README.md)):**
1. **M7a — Lazy OS System-Font Fallback & Unicode BiDi/RTL (`Lane A` — `A1`, `A2`):**
   - Lazy `0 B` startup-dirty-RAM per-codepoint OS font fallback (`CoreText` `CTFontCreateForString` on macOS/iOS, NDK `ASystemFontIterator` on Android, read-only `mmap` + negative-lookup cache) for CJK, Arabic, Hebrew, Cyrillic, Devanagari, and Thai.
   - Full UAX #9 `unicode-bidi` visual run reordering in `atlas_rich.rs`, `TextDirection` (`Ltr`/`Rtl`/`Auto`), `TextAlign.Start`/`End`, mixed LTR+RTL selection & caret geometry, RTL Flexbox mirroring, and per-side border SDF rendering (`quad.wgsl`).
2. **M7b — Compile-Time CLDR `l10n` & Generic `.ravia` Compiler DX (`Lane B` — `B1`, `B2`):**
   - Roslyn `.arb` / `.l10n.json` Source Generator compiling CLDR plural/select rules into strongly-typed `0 B` GC UTF-8 `ArenaInterpolatedStringHandler` methods, plus removing the forced desktop `InvariantGlobalization=true` default in `Ravia.App.targets`.
   - `@typeparam T` generic `.ravia` components (constraints, type inference, zero-boxing `ComponentHost` diffing, Hot Reload, LSP projection), `@inherits`, `@ref`, `@bind:after`/`@bind:event`, multi-arg `KeyedEventTable`, logical RTL Tailwind tokens (`ps-*`/`pe-*`, `ms-*`/`me-*`, `text-start`/`end`), and per-side borders (`border-t/r/b/l-*`).
3. **M7c — macOS Multi-Window, Window Chrome & OS File-Drop (`Lane D` — `D2`):**
   - Multi-window `IWindowManager` (shared font/image caches, per-window `FrameArena` & `DpiScale`), min/max/fullscreen/maximize/minimize/position/close-guard (`ICanDeactivate`) APIs, inset custom titlebar (`fullSizeContentView`), and Finder `NSDraggingDestination` file-drop.
4. **M7d — Phase-2 Web (`Ravia.Web` Semantic HTML + `Ravia.WebGpu`) (`Lane B` — `B3a`, `B3b`):**
   - **`B3a` (`Ravia.Web`):** Target-neutral `.ravia` emission onto `net11.0-browser` Blazor WASM `[JSImport]` (zero `IJSRuntime` in app code, semantic HTML + Tailwind CSS, HTML5 `<video>`, `MapLibre GL JS`, CSS Anchor Positioning popovers).
   - **`B3b` (`Ravia.WebGpu` & Browser Bridges):** `ravia_native` WASM + WebGPU `<canvas>` for studio/editor apps, plus Web Push (VAPID), `beforeunload` ↔ `ICanDeactivate`, `history.replaceState` URL scrubbing, `BroadcastChannel`, file download, and `window.print()`.

**Done when:** Shared `.ravia` apps render unbundled CJK + RTL Arabic/Hebrew with compiled CLDR plurals at `0 B` GC across macOS/iOS/Android, support generic `@typeparam` `.ravia` components and multi-window desktop UX, and run in the browser on both `Ravia.Web` and `Ravia.WebGpu`.

*Status: ✅ **Done** ([`lanes/README.md`](lanes/README.md) — `A1` `716f3a7`, `B1` `ddf6a41`, Pre-Wave-2 ABI `089f2b7`, `A2`+`B2` `0d57232`, `D2` `f8df7ea`, and `B3` `7a4ac5b` all shipped on `main`).*

---

### M8 — Flutter Parity Ecosystem: Sliver Scroll, Controls v2, Vector `<Canvas>`/Lottie, Media, Commercial Bridges & `ravia` CLI · L

**Goal:** Deliver batteries-included Flutter ecosystem parity across macOS, iOS, Android, and Web inside the `src/Ravia.*` monorepo (wrapping official native/Rust/.NET SDKs behind thin `RaviaAppBuilder` plugins that trim to `0 B` when unused; see [`flutter-parity-parallel-roadmap.md`](flutter-parity-parallel-roadmap.md)).

**Slices (Parallelized across Lanes A, C, D, E):**
1. **M8a — Sliver Multi-Section Scroll & `Ravia.Controls` v2 (`Lane C` — `C2`, `C3a`, `C3b`):**
   - `<CustomScrollView>` (collapsing headers + sticky section headers + mixed virtualized 1D list & 2D `<VirtualizeGrid>` sections over one physics state at `0 B` GC).
   - `Tabs`/`TabView`, `RadioGroup`/`RadioButton`, `RangeSlider`, `TimePicker`/`DateTimePicker`/`DateRangePicker`, `Autocomplete<T>`/`ComboBox<T>`/`SearchBar`, multi-select virtualized `<Select>`, `Chip`/`TagInput`, `ColorPicker`, `Accordion`, virtualized `TreeView<T>`, modal `NavigationDrawer`, nested `<Menu>` submenus, draggable `<SplitView>` dividers, `ReorderableList<T>`, `SwipeableRow`, `<InteractiveViewer>`, and `<DataGrid>` column resize/reorder/sort/variable-height/inline-edit.
2. **M8b — Vector `<Canvas>` Paths, Animated Images & Lottie (`Lane A` — `A3a`, `A3b`):**
   - Zero-GC Bezier `CanvasPath` (`MoveTo`/`LineTo`/`QuadTo`/`CubicTo`/`ArcTo`/SVG paths), gradient brushes, blend modes & `DrawText` on `<Canvas>`; Animated GIF/WebP/APNG + `ASTC`/`BC7` GPU assets; and opt-in `Ravia.Lottie` (`thorvg`/`velato`).
3. **M8c — Reuse-Backed Bridges, `Audio`, `Camera` Capture, `Billing`, `Push`, `<WebView>` & State Restoration (`Lane D` — `D2`, `D3a`–`D3c`):**
   - Thin `Maui.Essentials` + macOS/Web bridges (`ILauncher`, `IPreferences`, `IConnectivity`, `IAppInfo`/`IDeviceInfo`, `IPermissions`, `IGeolocation`, `ISensors`, `IWakelock`), `IBiometrics` (`LAContext` + Android API 28+ `BiometricPrompt` + WebAuthn), `IAccessibilityAnnouncer` + 2D `FocusScope`, and Android API 34 predictive back.
   - Opt-in packages: `Ravia.Audio` (`AVPlayer`/`SoundPool`/`MediaPlayer` + lock-screen media session + mic), `Ravia.Camera` photo/video capture + multi-lens enumeration, `Ravia.Billing` (`StoreKit 2` + Play Billing `billing-ktx` v7, plus MSBuild Android `.aar` auto-build parity with `Ravia.AppleNativeBuild.targets`), `Ravia.PushNotifications` (APNs + `firebase-messaging` + Web Push), `Ravia.WebView` (`WKWebView`/Android `WebView` over `<NativeHost>`), `IBackgroundTasks`, NativeAOT `Sentry` hook, Add-to-App `RaviaView`, and mobile OS process-death **`IRestorationState`**.
4. **M8d — `ravia` CLI (`doctor`, `run --watch`, `package`) & DevTools Profilers (`Lane E` — `E2`, `E3a`, `E3b`):**
   - `ravia doctor`, `ravia package macos` (signed/notarized NativeAOT `.app` + `.dmg`), `ravia run --watch` (1-command mobile/desktop deploy + tunnel + Hot Reload), Rider & VS Code Frame-Phase/Memo-Miss/VRAM/HTTP profilers, **`#if DEBUG` On-Device Mobile Dev Menu Gesture (3-finger long-press / shake) & Live `0 B GC · FPS · MiB` Perf Pill** (`ArenaOverlayCheckpoint`, `0 B` in Release), **`learn/llms.txt` & `llms-full.txt` generation in `make docs`**, `ravia analyze-size`, and `XCUITest`/`uiautomator` OS permission-dialog E2E helpers.

**Done when:** Commercial multi-platform apps (`pt_app`, `Spotgide`, `gastro-support`) build, hot-reload via `ravia run --watch`, monetize/authenticate/notify via first-party `Ravia.*` packages, survive mobile background eviction with state restored, and package into signed macOS `.app`/`.dmg`, iOS `.ipa`, Android `.aab`, and Web bundles.

*Status: ✅ **Done** ([`lanes/`](lanes/README.md) — Wave 2B (`C2`/`D2`/`E2`, `f8df7ea`), Wave 3A (`A3`, `7a4ac5b`), Wave 3B.1 (`C3a`+`E3a`, `a7289eb`), Wave 3B.2 (`C3b`+`D3a`, `a7f9c4b`), Wave 3B.3 (`D3b`+`E3b`, `fbe8df2`), and Wave 4A (`D3c`, `e4d1340`) all shipped on `main`).*

---

### M9 — Windows & Linux Desktop Hosts *(Separate Hardware-Gated Track — Dedicated Machines)* · L

> **Separate Track:** Moved down the roadmap and decoupled from the active macOS `Lanes A–E` schedule (`M11` → `M12`). Clone the repository directly onto dedicated Windows and Linux machines to implement, profile, and package `M9a` and `M9b` natively without blocking Web (`M12`) or `pt_app` (`M6c.2b`).

**Goal:** Complete full 6-target native desktop/mobile/web parity once dedicated Windows and Linux test machines are available.

**Slices:**
1. **M9a — Windows Desktop Host (`win-x64`, `win-arm64`):**
   - Thin Win32 `HWND` `INativeWindowBackend` + `D3D12` swapchain (multi-window, per-monitor `WM_DPICHANGED`, custom titlebar, OLE file-drop), TSF/`IMM32` IME, DirectWrite `IDWriteFontFallback` lazy font fallback, Windows UI Automation (`UIA`), Media Foundation DXGI `<Video>`, `WebView2` `<WebView>`, Windows Hello `IBiometrics`, Win32 `Ravia.Bridge` (COM dialogs, Credential Manager, tray/menu), `ravia package` `.msix`/Velopack bundler, and Visual Studio 2022/2026 `.ravia` extension.
2. **M9b — Linux Desktop Host (`linux-x64`, `linux-arm64`) & Secondary x64 RIDs:**
   - Thin Wayland (`xdg-shell`) / X11 `INativeWindowBackend` + `Vulkan` swapchain, IBus/Fcitx IME, Fontconfig lazy font fallback, `AT-SPI` accessibility, `VA-API`/DMA-BUF `<Video>`, `WebKitGTK` `<WebView>`, XDG Desktop Portals `Ravia.Bridge`, `ravia package` `.desktop` + `AppImage`/Flatpak bundler, plus `Ravia.Native.android-x64` and `Ravia.Native.osx-x64` RIDs.

**Done when:** Shared `.ravia` apps run and package natively across Windows, macOS, Linux, iOS, Android, and Web (`Ravia.Web` + `Ravia.WebGpu`) from one component codebase.

*Status: ⬜ **Deferred until Windows & Linux test hardware is available**.*

---

### M10 — `Ravia.Three` (three.js-Compatible 3D Scene Graph) · L

**Goal:** Let developers and AI agents who know three.js or React Three Fiber build native 3D scenes in Ravia from memory: same class names, argument order, defaults, and units, rendered by a native Rust renderer on Ravia's shared `wgpu` device while keeping `0 B` steady-state GC, `0.0%` idle CPU, NativeAOT, and bounded VRAM. Architecture, API contract, as-built inventory, and forks: [`ravia-three-3d-roadmap.md`](ravia-three-3d-roadmap.md).

**Before starting:** `F0` (`M10.0`) locks forks `T1`–`T13` in [`milestones/m10.md`](milestones/m10.md) §0 and lands the Pre-Wave sync on `main` (empty `Ravia.Three`/`Ravia.Three.Addons`/`Ravia.Native.Three.*` projects + `native/ravia_three` crate, `three` Cargo feature + `ViewportProducer` adapter, viewport MSAA + native producer registration, `<GpuViewport>` gesture-registration fix, packaging/`Makefile` wiring, zero-layout-node 3D child components). Every step runs in its own worktree. After operator approval it lands on `main` as uncommitted changes for full gates and manual testing, and it is committed and pushed only after a second approval ([`lanes/lane-f-3d-three.md`](lanes/lane-f-3d-three.md)). Independent of `M8`/`M9` and driven on a separate model track: **treat Lane F as a non-blocker and do not count it when planning parallel `Lanes A–E` waves.**

**Slices (Lane F steps):**
1. **M10a (`F1`) — Core scene graph, math & first pixels:** three.js math (ported unit tests), `Object3D`/`Scene`/`Mesh`, cameras, `BufferGeometry` + primitive geometries, Basic/Normal/Depth materials, `WebGPURenderer` (linear HDR + 4× MSAA + sRGB, culling, sorting, `Info`), `<ThreeView>`/`<ThreeCanvas>`, `FrameLoop.Demand`, golden harness vs three.js r186, API coverage matrix.
2. **M10b (`F2`) — Lights, PBR, textures, shadows & environment:** Lambert/Phong/Standard/Physical/Toon/Matcap, all core lights, shadow maps, `TextureLoader`/`CanvasTexture`/`VideoTexture`, PMREM/HDR environment, fog, tone mapping.
3. **M10c (`F3a`) ∥ M10d (`F3b`) — Assets ∥ Interaction:** `GLTFLoader` + `KTX2Loader` + `<Gltf>` + `<RaviaModel>` build-time optimization ∥ `Raycaster` + BVH, R3F pointer events on meshes, Orbit/Map/Transform/Drag controls, drei-style `<Html>` and SDF `<Text>`, 3D a11y.
4. **M10e (`F4`) — Animation & scale:** `AnimationMixer`, skinning, morphs, `InstancedMesh`/`BatchedMesh`/`LOD`/`Points`/`Line*`/`Sprite`, Ravia motion integration.
5. **M10f (`F5`) — Custom shading & post-processing:** `NodeMaterial` + TSL-style C# builder → WGSL, `ShaderMaterial` (WGSL), `RenderTarget`/`CubeCamera` (+ as `<Image>` source), post-processing passes.
6. **M10g (`F6`) — DX & agent close-out:** *three.js → Ravia.Three* and *R3F → `.ravia`* Learn guides, examples gallery named after three.js examples, `ravia-three` agent skill + API map, Diagnostics scene inspector + MCP tools, Hot Reload, `dotnet new ravia --3d`.
7. **M10h (`F7`) — Phase-2 Web:** viewport mount hooks on `Ravia.Web`/`Ravia.WebGpu` + `Ravia.Three.Web` package-internal `[JSImport]` adapter to real three.js r186 (optional Rust-on-wasm).

**Done when:** a shared `.ravia` app builds a three.js-style scene (glTF model with PBR + IBL + shadows, `OrbitControls`, raycast-picked `<Html>` labels, skinned animation crossfades, 10k+ instances) that runs on macOS, iOS, and Android at `0 B` steady-state GC and `0.0%` idle CPU when nothing animates, with golden images within tolerance of three.js r186 references. The same `.ravia` sources run in browsers through the real-three.js adapter. The *three.js → Ravia.Three* guide and the API coverage matrix are published, with Tier 1 fully implemented.

*Status: 🟡 **In progress** (`F0a` `48e150d`, `F0b` `0802f95`, `F1a` `75f028d`, `F1b-1` `f1a96a5`; [`milestones/m10.md`](milestones/m10.md) — independent non-blocking track).*

---

### M11 — Expo-Grade App, Router & Native Plugin DX (`Lanes A–E`) · L

**Goal:** Eliminate native project configuration friction, stringly-typed routing boilerplate, and manual C-ABI/JNI plugin glue by adopting Expo's highest-leverage developer-experience patterns (**Continuous Native Generation / Config Plugins**, **Expo Router typed routes & universal links**, **Expo Modules Swift/Kotlin DSL**, **`expo-image` ThumbHash transitions**, **`"use dom"` local asset bundles**, and **1-command `ravia add` / mobile packaging**) strictly **at compile time**, preserving Ravia's `~35–55 MiB` NativeAOT footprint, `0 B` steady-state GC, and `0.0%` idle CPU ([`milestones/m11.md`](milestones/m11.md)).

**Before starting:** Settle `M11` `§0` forks (`X1`–`X7`) in [`milestones/m11.md`](milestones/m11.md) before coding each slice. Note that **`M11a` (`B4` `@page` Typed Router)** runs 100% inside idle **`Lane B`** (`Ravia.Compiler` + `Ravia.LanguageServer`) over already-shipped `RouteRegistry` and can execute immediately as Slot 3 alongside `M8` Wave 3B Part 3 (`D3b`/`D3c` + `E3b`).

**Slices (Parallelized across `Lanes A, B, D, E` — [`lanes/README.md`](lanes/README.md)):**
1. **M11a (`B4` — `Lane B`): Compile-Time `@page` Routing, Strongly-Typed `Routes.*` & `RAV061` Link Validation:**
   - `@page "/notes/{NoteId:int}"` + `[SupplyParameterFromQuery]` + `[RouteOptions(ParentPath, BranchId)]` in `.ravia` compiled by `Ravia.Compiler` into a zero-reflection `IRouteModule` (Constructor/`[Inject]` DI + zero-boxing `ISpanParsable<T>` parameter binding), strongly-typed `Routes.*` builders, compile-time `RAV061` route-literal checks, and LSP completion/hover.
2. **M11b (`E4a` — `Lane E` + `Ravia.App`): Zero-`Platforms/` CNG Entrypoint Synthesis & `<RaviaPermission>` / `<RaviaDeepLink>` Config Plugins:**
   - Single `App.cs` (`RaviaAppBuilder`) bootstrapper with `obj/`-generated Desktop/Web `Main`, iOS `AppDelegate`/`Main`, and Android `MainActivity` (auto-wiring `MauiEssentialsBridge.Init` & `OnRequestPermissionsResult`; `Platforms/` becomes an optional eject override), MSBuild synthesis of `Info.plist` & `AndroidManifest.xml` from `<RaviaPermission>` / `<RaviaDeepLink>`, plugin `buildTransitive` permission contributors + `RAV060` missing-`UsageDescription` compile error, and clean `Platforms/`-free `dotnet new ravia` template.
3. **M11c (`D4a` — `Lane D`): `Ravia.WebView` v1.1 `"use dom"` Asset Scheme (`ravia-asset://`), Typed `JsonTypeInfo<T>` RPC & 1-Line `UseUniversalLinks()`:**
   - Multi-file embedded `<RaviaAsset>` serving via `WKURLSchemeHandler` (`ravia-asset://{PackageId}/...` on Apple) and `WebViewAssetLoader` (`https://appassets.ravia.local/{PackageId}/...` on Android) integrating cleanly with `D3a`'s `AllowedBridgeOrigins`, zero-reflection `PostJson<T>` / `TryReadJson<T>` (`JsonTypeInfo<T>`) helpers over `PostMessage`, `D3a` cookie/ephemeral & macOS cold-load follow-ups, plus 1-line `builder.UseUniversalLinks()` auto-forwarding `IDeepLinkService` (cold + warm) into `ShellNavigationController.NavigateDeepLinkAsync`.
4. **M11d (`A4` — `Lane A` / Core Images): Zero-GC `<Image ThumbHash="..." BlurHash="..." TransitionMs="180">` Inline Placeholders & First-Load Cross-Fade:**
   - Pure-math `ThumbHash` / `BlurHash` decoding into `stackalloc byte[32 * 32 * 4]` (< 50 µs, `0 B` GC) uploaded into Ravia's shelf atlas as the slot's instant placeholder handle, paired with an `AnimationPool`-driven GPU cross-fade on async `Loading` → `Ready` transitions (skipping fade on synchronous LRU cache hits; `0` `ElementNode` C-ABI size growth).
5. **M11e (`B5` + `D4b` — `Lane B` + `Lane D`): `[RaviaNativeModule]` Swift/Kotlin Bridge Generator & SwiftUI/Compose `NativeViewAdapter<TProps>`:**
   - Roslyn `[RaviaNativeModule]` generator emitting `[LibraryImport]`, UTF-8 span marshaling, pooled zero-GC `IValueTaskSource<T>` `[UnmanagedCallersOnly]` async callbacks, Apple `@rpath` resolver, and Android JNI method-ID caching + `ravia plugin codegen` Swift `protocol`/`@_cdecl` & Kotlin `@JvmStatic` stubs (updating `dotnet new raviaplugin`), paired with typed `UIHostingController` (SwiftUI) and `ComposeView` (Jetpack Compose) `NativeViewAdapter<TProps>` wrappers over `D3a`'s `NativeHostLayer.InteractiveOverlay`.
6. **M11f (`E4b` — `Lane E`): `ravia add <feature>`, `ravia package ios|android`, `ravia routes --well-known` & Wi-Fi QR Debug Pairing:**
   - 1-command `ravia add <feature>` (version-matched NuGet + `Use*()` + `<RaviaPermission>` scaffolding), signed `ravia package ios` (`.ipa`) & `ravia package android` (`.aab`/`.apk`), `ravia routes --well-known` (`apple-app-site-association` + `assetlinks.json`), and interactive `ravia run --watch` hotkeys + LAN QR pairing for cable-free physical phone debugging.
7. **M11g (`D4c` — `Lane D`, Opt-in Ecosystem): NativeAOT `Ravia.Sqlite` Local-First Storage & Shared App-Group Containers:**
   - Opt-in `IsAotCompatible=true` `src/Ravia.Sqlite` (`e_sqlite3` + compile-time row mapper + `IRaviaObservable` table-change invalidation for `Observe(...)`, `0 B` render GC) + `IAppDirectories.GetSharedContainerPath(string groupId)` enabling lightweight Swift `WidgetKit` / Live Activities / `AppIntents` and Kotlin `Glance` companion extensions.

**Done when:** A freshly scaffolded `dotnet new ravia` app contains **zero `Platforms/` boilerplate**, declares `@page` routes + `<RaviaPermission>` / `<RaviaDeepLink>` items declaratively with compile-time `RAV060`/`RAV061` validation and `Routes.*` helpers, cross-fades `ThumbHash` `<Image>` placeholders at `0 B` GC, embeds a local `ravia-asset://` `<WebView>` widget with typed `JsonTypeInfo<T>` messages, authors a federated Swift/Kotlin plugin via `[RaviaNativeModule]` with zero hand-written `unsafe` C-ABI/JNI glue, and packages across macOS, iOS, and Android via `ravia package`.

*Status: ✅ **Done** ([`milestones/m11.md`](milestones/m11.md) & [`lanes/`](lanes/README.md) — `M11a.1` `B4` (`fbe8df2`), `M11b` `E4a` (`e4d1340`), `M11d` `A4` (`e4d1340`), `M11a.2` `C4` (`23cd3cb`), `M11c` `D4a` (`23cd3cb`), `M11e.1` `B5` (`23cd3cb`), `M11e.2` `D4b` (`c38e345`), `M11f` `E4b` (`c38e345`), and `M11g` `D4c` (`c722866`) all shipped on `main`; `ravia add sqlite` follow-up `f160fcb`).*

---

### M12 — Production Web (`Ravia.Web` Semantic HTML + `Ravia.WebGpu` Engine, Controls/Media/Bridges Parity & Packaging, `Lanes A–E`) · L

**Goal:** Turn `M7d`'s in-repo Phase-2 Web foundation (`src/Ravia.Web/`, `src/Ravia.WebGpu/`) into a **production-ready, NuGet-packaged, browser-E2E-verified Web target** across both **Semantic HTML + Tailwind CSS (`Ravia.Web`)** and **WebGPU `<canvas>` (`Ravia.WebGpu`)**—100% buildable and testable locally on macOS across parallel `Lanes A–E` Waves `5A`–`5D` ([`milestones/m12.md`](milestones/m12.md)).

**Before starting:** Settle `M12` `§0` forks (`W1`–`W7`) in [`milestones/m12.md`](milestones/m12.md) inside each slice's cross-model `plan-critique-loop`.

**Slices (Parallelized across `Lanes A–E` Waves `5A`–`5D` — [`lanes/README.md`](lanes/README.md)):**
1. **M12a (`A5a`, `A5b` — `Lane A`): `Ravia.WebGpu` Production Engine (`src/Ravia.WebGpu/`):**
   - Real OS-shaped glyph & color-emoji WebGPU shelf atlas (`binding(2)`/`binding(6)`), `<Image>`/`<SvgImage>`/`<Icon>`/`ThumbHash` texture upload (`binding(4)`/`group(1)` + LRU), full `WebGpuFlexLayout` & `WebGpuInstanceEmitter` parity (CSS Grid, `FlexWrap`, `ScrollView`, gradients, clips, transforms), 2D `<Canvas>` vector draw-list, full `<canvas>` scroll/drag/pinch/keyboard + hidden `<input>`/`<textarea>` browser IME overlay, cursors, `device.lost` recovery, and background VRAM purge.
2. **M12b (`B6a`, `B6b` — `Lane B`): `Ravia.Compiler` Web CSS Emitter & `Ravia.Web` Full DOM Parity (`src/Ravia.Compiler/`, `src/Ravia.Web/Rendering/`):**
   - Zero-Node compile-time tree-shaken `ravia-generated.css` covering every used Tailwind token (`sm:`–`xl:`, `@theme`, `/opacity`, `bg-[#...]`, RTL logical, `grid-cols-*`, gradients, transitions, `<RaviaFont>` `@font-face`), `asset://{PackageId}/...` static web assets, `<Link>`/`<NavLink>` SPA History interception, `ResizeObserver` → `ViewportInfo`/`BreakpointEpoch`, `matchMedia` → `AccessibilityPreferences`/`SystemColorScheme`, Top-Layer/CSS Anchor `<Popover>`/`<Dialog>`/`<BottomSheet>`, `<RichText>`/`<SelectionArea>`, DOM `<Virtualize>`, and wheel/contextmenu/pointer/focus/drag-drop delegation.
3. **M12c (`C5a`, `C5b` — `Lane C`): `Ravia.Controls`, `Ravia.Navigation`, `Ravia.RichText` & `Ravia.A2Ui` Web Parity:**
   - Semantic HTML + ARIA (`role="grid"`, `tablist`, `combobox`, `slider`, `switch`, `dialog`) and keyboard navigation across `Ravia.Controls` v1+v2 (`<AdaptiveScaffold>`, `<SplitView>`, `<Tabs>`, `<DataGrid>`, `<SliverScrollView>`, pickers/forms/menus), `NavigationController`/`ShellNavigationController` + `ICanDeactivate` synced to `BrowserHistoryBridge`, `<RichTextEditor>` & `<A2UiSurface>` Web parity, and unified interactive `samples/Ravia.Samples.M12.Web/` showcase.
4. **M12d (`D5a`, `D5b` — `Lane D`): Full `Ravia.Bridge` Browser Parity & Opt-In Web Media/Map Adapters:**
   - Complete `[JSImport]` `Ravia.Bridge` browser adapters (`IWebAuthenticator` OIDC PKCE + URL scrubber, WebAuthn `IBiometrics`, `IFileDialog`, `IShare`, `IGeolocation`, `IPreferences`/`ISecureStore`/`IRestorationState`, `IConnectivity`, `IWakelock`, `INotifications`, `IDeepLinkService`, `IAppDirectories`) plus opt-in zero-bloat HTML5 `<Video>` + `MediaSession`, `Ravia.MapLibre` (`maplibre-gl` matching `M5c.3`), `Ravia.Audio` Web Audio + `MediaRecorder`, and `Ravia.Camera` `getUserMedia`/`BarcodeDetector`.
5. **M12e (`E5a`, `E5b` — `Lane E`): `--web` Templates, `ravia add web|webgpu`, `ravia package web`, Live Browser E2E & NuGet:**
   - `dotnet new ravia --web` (single-project & `--split`), unlock `ravia add web` & `ravia add webgpu`, `ravia run -t web --watch` (HTML & WebGPU modes + live diagnostics bridge), `ravia package web` (trimmed WASM dist + Brotli/Gzip + optional PWA manifest/SW + `COOP`/`COEP` headers + `ravia analyze-size --web`), live Playwright/Chromium browser E2E (`make verify-web`), `Ravia.Web` + `Ravia.WebGpu` NuGet packaging (`pack-nuget.sh` `31 → 33+`, `publish-nuget.yml`, `verify-nuget-feed.sh`), and production Web Learn guides.

**Done when:** A freshly scaffolded `dotnet new ravia --web` (or `ravia add web`/`webgpu`) app builds with compile-time tree-shaken CSS, runs full `Ravia.Controls` + `@page`/`<Link>` SPA history + `<Video>` + `Ravia.MapLibre` + browser bridges on both `Ravia.Web` and `Ravia.WebGpu`, passes live Chromium/Playwright E2E (`0 B` steady-state GC, `0.0%` idle CPU), packages via `ravia package web`, and ships `Ravia.Web` + `Ravia.WebGpu` in `make pack` & `make verify-nuget`.

*Status: ⬜ **Ready to plan** ([`milestones/m12.md`](milestones/m12.md) & [`lanes/README.md`](lanes/README.md) — Wave 5A `A5a` ∥ `B6a` ∥ `D5a` next).*

---

## Changelog

| Version | Date | Summary |
|---|---|---|
| v1.15 | 2026-12-14 | Reorganized post-`M11` execution order: promoted **`M12` Production Web (`Ravia.Web` Semantic HTML + `Ravia.WebGpu` Engine, Controls/Media/Bridges Parity, `--web` Templates, `ravia package web`, NuGet `31 → 33+` & Live Browser E2E, [`milestones/m12.md`](milestones/m12.md))** as the next parallel `Lanes A–E` milestone (Waves `5A`–`5D`, 100% locally buildable and browser-testable on macOS); moved **`M9` Windows & Linux Desktop Hosts** down into a **separate hardware-gated track** to be executed later on dedicated Windows & Linux machines; and kept **`M10` `Ravia.Three`** untouched on its independent Lane F model track. |
| v1.14 | 2026-12-13 | Added **`M11` (`Expo-Grade App, Router & Native Plugin DX`, [`milestones/m11.md`](milestones/m11.md))** across `Lanes A–E` (`M11a` `B4` `@page` & typed `Routes.*` generator, `M11b` `E4a` Zero-`Platforms/` CNG & `<RaviaPermission>`/`<RaviaDeepLink>` MSBuild Config Plugins, `M11c` `D4a` `Ravia.WebView` v1.1 `ravia-asset://` scheme & `JsonTypeInfo<T>` typed RPC + `UseUniversalLinks()`, `M11d` `A4` zero-GC `<Image ThumbHash TransitionMs>`, `M11e` `B5`+`D4b` `[RaviaNativeModule]` Swift/Kotlin bridge generator & SwiftUI/Compose `NativeViewAdapter<TProps>`, `M11f` `E4b` `ravia add`/`ravia package ios\|android`/`ravia routes --well-known`/Wi-Fi QR pairing, and opt-in `M11g` `D4c` NativeAOT `Ravia.Sqlite` + shared App-Group containers), folded Android `.aar` auto-build parity into `D3b` and `#if DEBUG` On-Device Mobile Dev Menu / `0 B GC` Perf Pill + `learn/llms.txt` into `E3b`, and recorded that independent **Lane F (`M10` `Ravia.Three`)** is driven on a separate model track and excluded from `Lanes A–E` parallel wave-planning budgets. |
|---|---|---|
| v1.13 | 2026-12-12 | Added opt-in **`M10` `Ravia.Three`** ([`ravia-three-3d-roadmap.md`](ravia-three-3d-roadmap.md), [`milestones/m10.md`](milestones/m10.md), [`lanes/lane-f-3d-three.md`](lanes/lane-f-3d-three.md)): three.js-identical imperative 3D API + React Three Fiber/`drei`-style `.ravia` layer over a native Rust `wgpu` renderer on the shared device via `<GpuViewport>`, sliced into Lane F steps `F0`–`F7` (`M10.0` Pre-Wave sync & fork lock, `M10a` core scene graph, `M10b` PBR/shadows/IBL, `M10c` glTF ∥ `M10d` interaction, `M10e` animation/instancing, `M10f` node materials/post-FX, `M10g` DX & agent close-out, `M10h` Phase-2 real-three.js web adapter), each developed in its own worktree, landed on `main` uncommitted for the operator's manual testing, and committed and pushed only after approval. |
| v1.12 | 2026-12-10 | Resequenced **`M6d`–`M9`** for full **Flutter Production Parity & Single-Mac 5-Swimlane Multi-Agent Execution** ([`flutter-parity-parallel-roadmap.md`](flutter-parity-parallel-roadmap.md), [`lanes/`](lanes/README.md)): added **`M6d`** (mobile multiline `<TextArea>`/`<RichTextEditor>` IME fixes, `<TextInput>` Undo/Redo/>2 KB paste/UAX #29, `<ErrorBoundary>`, Android `INotifications`, `<RaviaIcon>`/Splash + CI golden font); pulled **Global Typography** (lazy `0 B` dirty-RAM OS font fallback, Unicode BiDi/RTL, compile-time `.arb`/`.l10n.json` CLDR plural Source Generator, `InvariantGlobalization` fix), **`@typeparam T` generic `.ravia` components**, macOS multi-window, and Phase-2 **`Ravia.Web` + `Ravia.WebGpu`** into **`M7`**; added **`M8`** (Sliver scroll, Controls v2, Bezier `<Canvas>`/Lottie, `Ravia.Audio`, `Camera` capture, reuse-backed `Maui.Essentials`/Biometrics/StoreKit 2/Play Billing/APNs/FCM/`<WebView>` packages, `IRestorationState`, Add-to-App `RaviaView`, DevTools profilers, and `ravia doctor`/`run --watch`/`package`); moved hardware-gated **Windows & Linux desktop hosts** to **`M9`**; and mandated cross-model `plan-critique-loop` + dual-model `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) on every slice. |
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
