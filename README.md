<p>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="./assets/brand/ravia-lockup-horizontal-dark.svg" />
    <source media="(prefers-color-scheme: light)" srcset="./assets/brand/ravia-lockup-horizontal-light.svg" />
    <img alt="Ravia UI" src="assets/brand/ravia-lockup-horizontal-light.svg" height="64" />
  </picture>
</p>

# Ravia UI

> **Ra**zor **via** GPU (`RAY-vee-ah`, `/ˈreɪ.vi.ə/`) — Blazor/Razor-style **`.ravia`** components and Tailwind-style Flexbox layout compiled straight to native Metal, Direct3D 12, and Vulkan frames with **zero embedded browser**.

[![License](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](https://github.com/ravia-ui/ravia/blob/main/LICENSE)
[![Docs](https://img.shields.io/badge/Docs-GitHub_Pages-1f6feb.svg)](https://ravia-ui.github.io/ravia/)

> **Documentation Portal:** **[https://ravia-ui.github.io/ravia/](https://ravia-ui.github.io/ravia/)** *(auto-deployed from `learn/` via GitHub Pages)*

**Ravia UI** is an open-source (Apache 2.0), GPU-accelerated declarative UI framework for **C# 15 / .NET 11+ NativeAOT** targeting **Windows, macOS, Linux, iOS, and Android** (with Phase-2 Web targets).

It builds on Razor's declarative component ergonomics (`@namespace`, `@using`, `@if`, `@for`, `@foreach`, `@key`, `@code`, and code-behind) and CSS Flexbox / Tailwind-style utility classes, using its own dedicated **`.ravia`** file extension (`App.ravia` + `App.ravia.cs`, with backward-compatible `.razor` support) paired with a [`gpui`](https://www.gpui.rs/)-inspired direct-to-GPU architecture — eliminating embedded web engines (`WebView2` / `WebKit`), DOM/CSS trees, runtime reflection, and per-frame garbage collection allocations.

> **Why `.ravia` instead of `.razor`?**
> Even though Ravia UI's markup syntax is based on Razor, standard `.razor` files trigger built-in ASP.NET / Blazor HTML analyzers in IDEs (treating `<Col>` as HTML's void `<col>` table tag and expecting `ComponentBase` instead of `RaviaComponent`). Using **`.ravia`** + **`.ravia.cs`** avoids HTML/Blazor analyzer conflicts cleanly and unlocks first-class IDE support via `Ravia.LanguageServer` (JetBrains Rider plugin + VS Code extension), while `Ravia.Compiler` continues to accept `.razor` files for seamless migration.

---

## Vision & Motivation

Modern C# cross-platform UI stacks force an uncomfortable trade-off: either ship an embedded browser engine (`Blazor Hybrid`, `Electron`) that consumes **250–500+ MB of RAM** for a simple utility app, or wrestle with heavyweight XAML/retained object graphs that struggle with NativeAOT trimming and 120 Hz frame pacing.

Ravia UI is built from first principles around five non-negotiable engineering targets:

| Metric | Target | Measured in `M0` (macOS Apple Silicon NativeAOT) |
| :--- | :--- | :--- |
| **Idle Resident RAM (`phys_footprint`)** | **~35–40 MB** | **33.7 MB** idle · **36.6 MB** active Retina (`1920 × 1240`) |
| **Cold Start to First GPU Frame** | **< 100 ms** | **6.3 ms** swapchain init · **18.9 ms** first rendered frame |
| **Frame Throughput** | **120 Hz** (`< 8.33 ms`) | **2.00 ms** mean · **3.02 ms** p95 (`1` draw call, `260` instances) |
| **Managed GC Allocations / Frame** | **0 bytes** | **0 B** across steady-state layout, UTF-8 text, and GPU submit |
| **Idle CPU Usage** | **0.0%** | **0 frames** rendered when idle (strictly demand-driven loop) |

---

## Architecture Highlights

1. **Compile-Time `.ravia` (Razor-Based) & Tailwind Source Generator (`Ravia.Compiler`) + IDE LSP (`Ravia.LanguageServer`):**
   - Compiles `.ravia` (and backward-compatible `.razor`) components (`<Row>`, `<Col>`, `<Box>`, `<Grid>`, `<Text>`, `<RichText>`, `<SelectionArea>`, `<Button>`, `<Icon>`, `<ScrollView>`, `<Virtualize>`, `<DataGrid>`, `<TextInput>`, `<TextArea>`, `<Popover>`, `<Tooltip>`, `<Image>`, `<SvgImage>`, `<Canvas>`, `<Draggable>`, `<DropTarget>`, `<ShortcutScope>`, `<GpuViewport>`, `<Video>`, `<MapView>`, `<MapLibreView>`, `<A2UiSurface>`, `<NativeHost>`) and validated Tailwind tokens (`flex-row grid-auto-fit-* gap-4 p-6 rounded-xl bg-gradient-to-br rotate-* cursor-* transition-layout sm:*`) into reflection-free C# at build time — with zero-GC `RenderFragment<T>` slots, `StyleOverride`, custom `@theme` tokens, compile-time Constructor DI (`[RaviaScoped]`), reactive `ILocalization`, and portable `.ravia` libraries (`_Imports.ravia`, `asset://{PackageId}/...`, `<RaviaFont>`).
   - Ships `Ravia.LanguageServer` (Roslyn-backed LSP 3.17 with NuGet `.xml` docs) plus installable **JetBrains Rider** (`tools/rider-plugin/`) and **VS Code** (`tools/vscode-extension/`) extensions with syntax highlighting, live `RAV*` + C# diagnostics, quick-fixes, completion, hover, and Go-to-Definition into `.ravia.cs`.
   - Runs on CoreCLR JIT in `Debug` with **sub-200 ms stateful Hot Reload** (`[MetadataUpdateHandler]`), `#line` `.ravia` breakpoints, and `Ravia.Diagnostics` (GPU box-model/pick overlay + live E2E driver/MCP), and compiles to standalone **`PublishAot=true` native machine code** in `Release` with zero trim/AOT warnings.
2. **Zero-GC 4 MB Ping-Pong `FrameArena`:**
   - Pre-allocates two 64-byte-aligned 2 MB unmanaged half-arenas (`ElementNode[4096]`, `LayoutBox[4096]` bidirectional writeback, compact extended side-tables for visual effects / typography / image crops / gradients / 2D `<Canvas>` draw commands / rich-text spans / selection highlights, and a contiguous UTF-8 text slab).
   - Formats dynamic text (`$"FPS: {fps:F1}"`) directly into UTF-8 arena memory via a custom `ref struct` `[InterpolatedStringHandler]` (`InvariantCulture`, zero boxing, zero heap strings).
3. **Seam-Free HiDPI Flexbox & CSS Grid Layout (`Taffy`):**
   - Solves CSS Flexbox and CSS Grid over flat arena arrays with `O(1)` sibling linking, snapping global physical edges (`round(edge * dpiScale)`) rather than independent widths to eliminate 1-pixel seams across fractional DPI scales (`125%`, `150%`, `200%` Retina).
4. **Single-Pass Instanced GPU Pipeline (`wgpu` — Metal / D3D12 / Vulkan):**
   - Renders analytic Gaussian SDF drop shadows, anti-aliased SDF rounded rectangles with hairline inner borders, 2/3-stop analytic linear & radial gradients, SDF tap ripples, native 2D `<Canvas>` vector draw-lists, rotated/clipped frames, multi-color `resvg` `<SvgImage>` & focal/zoom-cropped `<Image>` textures, 4-subpixel-bin OS-shaped & bundled variable-font glyphs (`<RaviaFont>`, `wght` `100–900`), and a lazy `Rgba8Unorm` color-emoji atlas (`COLR`/`CBDT`/`sbix`) in **1 GPU draw call** — plus app-level **`RaviaOffscreenRenderer`** for synchronous high-DPI PNG/JPEG export.
   - **O(1) Light/Dark Theme Swapping:** Semantic `ThemeColorId` tokens (including custom `@theme` slots, gradients & `/opacity`) resolve against a GPU uniform buffer — toggling themes re-presents cached instances in 1 frame with zero Flexbox relayout.
5. **Thin Native Hosts, Extensible `<GpuViewport>`, Native Maps & Generative UI (`Ravia.A2Ui`):**
   - Zero `Microsoft.Maui.Controls`, zero WinUI 3, zero `WebView2`/`WebKit`. Thin native desktop (`AppKit`/`CAMetalLayer`, `Win32`, `Wayland`) and bare mobile (`net11.0-ios`, `net11.0-android`) hosts, paired with `Ravia.Bridge` interfaces, `<GpuViewport>` external GPU texture compositing for zero-copy hardware `<Video>` and native **`Ravia.MapLibre`** vector/3D globe maps, and opt-in **`Ravia.A2Ui`** for NativeAOT [A2UI v1.0](https://a2ui.org/specification/v1.0-a2ui/) agent-driven generative UI.

---

## Project Roadmap

Full milestone & slice breakdown lives in [**`doc/roadmap/roadmap.md`**](https://github.com/ravia-ui/ravia/blob/main/doc/roadmap/roadmap.md) (live status in [**`doc/roadmap/progress.md`**](https://github.com/ravia-ui/ravia/blob/main/doc/roadmap/progress.md)).

- [x] **Milestone 0 (`M0`) — The "35 MB / 120 Hz" Walking Skeleton:** 4 MB Ping-Pong `FrameArena`, zero-GC UTF-8 `ArenaInterpolatedStringHandler`, `ravia_native` (`wgpu` + `taffy` + `cosmic-text`/`swash` variable-font atlas), single-pass WGSL shader, `O(1)` theme swapping, raw macOS `AppKit` + `CAMetalLayer` NativeAOT host, and `--smoke-check` CI gate.
- [x] **Milestone 1 (`M1`) — Roslyn `.ravia`/`.razor` Source Generator & Reactive Core:** `Ravia.Compiler` incremental Razor-based + Tailwind compiler, `ComponentId` dirty-subtree memoization, pointer hit-testing, keyboard focus, zero-GC spring animations, and `Debug` Hot Reload.
- [x] **Milestone 2 (`M2a`–`M2c`) — Core Control Suite, Mobile Hosts, `Ravia.Bridge` & IDE Tooling:** `<ScrollView>`, `<Virtualize>`, `<TextInput>` (macOS IME + pooled mobile native overlay), `<Popover>`/`<Tooltip>`, `<Image>` (subsampled unmanaged decode + byte-capped LRU atlas), bare `net11.0-ios` / `net11.0-android` hosts, on-demand VoiceOver/TalkBack accessibility, `Ravia.Bridge` + standalone `Maui.Essentials`, and first-class `.ravia` IDE tooling (`Ravia.LanguageServer`, Rider plugin, VS Code extension).
- [x] **Milestone 3 (`M3a`–`M3b.2`) — `<GpuViewport>`, Hardware `<Video>`, `<NativeHost>` & Component Fragments:** Offscreen `wgpu` viewport slots, zero-copy hardware YUV (`NV12`/`P010`) video playback + `<NativeHost>` DRM underlay compositing, zero-GC `RenderFragment` / `RenderFragment<TContext>`, 50-bit `StyleOverride` (`Class="..."` on custom controls), blittable `UiCommand`, and the built-in `<Video>` control (`Ravia.Video`).
- [x] **Milestone 4 (`M4a`–`M4e`) — App Ergonomics, Responsive Layouts, Motion, `Ravia.Controls`, Testing, Dev Tooling & `.ravia` Libraries:**
  - *Reactive, responsive & motion core (`M4a`):* dynamic `Style="@expr"`, `#line` `.ravia` breakpoints, zero-GC `[CascadingParameter]`, `Observe(...)`, `@bind-*`, responsive Tailwind (`sm:`–`xl:`, `hidden`), `ViewportInfo`/`WindowSizeClass`, `<LayoutBox>`, and post-layout GPU `Translate`/`Scale`/`Opacity` + declarative Tailwind transitions.
  - *Controls & navigation (`M4b.1`–`M4b.3`):* `<AnimatedPresence>`, `taffy` auto-fit CSS Grid, `<Icon>`, press/SDF tap-ripple, multi-line `<TextArea>`, `Ravia.Navigation` (platform-matched animated routes, reflection-free composable feature routes, `ICanDeactivate` leave guards & nested shell drill-ins), `<AdaptiveScaffold>`, `<SplitView>`, animated dialogs/sheets & persistent multi-detent `<BottomSheet>`, right-click `OnContextMenu`, `<TextInput>` OS autofill hints (`OneTimeCode`/`Email`/`Password`), `<DatePicker>`/`<Calendar>`, `<Carousel>`/`<PagerView>`, pull-to-refresh & infinite-scroll hooks, `<Form>` validation, and standard form controls (`Ravia.Controls`).
  - *Testing, live-app E2E & visual tooling (`M4c`–`M4d`):* shared `IRaviaDriver` contract with headless `RaviaTestHost`, automated visual/layout linter checks (overflow, overlap, touch targets, WCAG contrast) + golden/mockup heatmap diffing, `dotnet new ravia`, `[RaviaPreview]` headless multi-viewport/theme preview CLI (`src/Ravia.Cli`), and `Debug`-only `Ravia.Diagnostics` (`SourceMap`, GPU box-model pick overlay, built-in `RaviaRemoteDriver` live-app E2E automation without Playwright/Patrol/Appium, and an MCP bridge).
  - *Portable `.ravia` component libraries & app DX (`M4e`):* `_Imports.ravia` / `<RaviaUsing>`, compile-time zero-reflection `asset://{PackageId}/...` cross-package assets, custom `@theme` color palettes / `/opacity` / arbitrary hex, compile-time Constructor DI (`IServiceProvider` + primary constructors + `[RaviaScoped]`) & `@inject`/`[Inject]`, reactive `ILocalization`, NuGet `.xml` LSP docs, and `dotnet new ravialib`.
- [x] **Milestone 5 (`M5a`–`M5d`) — Studio Canvas, Typography, Gradients, 2D `<Canvas>`, `<DataGrid>`, Maps & `Ravia.A2Ui`:**
  - *Extended ABI, variable fonts, color emoji, `<RichText>`, `<SelectionArea>`, gradients, `<SvgImage>` & offscreen export (`M5a.1`–`M5a.2`):* zero-bloat `FrameArena` extended side-tables (`ElementNode == 256 B`), `<RaviaFont>` bundled & cross-package variable fonts (`wght` `100–900`, `Italic`, `LetterSpacing`, `TextAlign`, `TextOverflow.Fade`, `tnum`, `text-scale-none`), lazy `Rgba8Unorm` color-emoji atlas, inline attributed `<RichText>` / `<Span>`, read-only `<SelectionArea>` (`Cmd/Ctrl+C`/`A`), float `AspectRatio`, `<Image>` focal-point/zoom UV crop, `rotate-*`/shear, 2/3-stop analytic GPU linear/radial gradients (`O(1)` theme switch), multi-color `resvg` `<SvgImage>`, and shared-device/standalone `RaviaOffscreenRenderer` synchronous PNG/JPEG export.
  - *2D `<Canvas>`, gestures, drag-and-drop, `<DataGrid>` & FLIP motion (`M5b.1`–`M5b.2`):* native zero-GC 2D `<Canvas>` vector draw-list (rects, ovals, dashed outlines, round-cap polylines, `DrawImageRect`, 4-deep rotated rounded clips), multi-touch/trackpad pinch-scale & unified gesture disambiguator, `<Draggable>` / `<DropTarget>` with automatic lifted ghost, 13 `cursor-*` desktop cursors, LIFO `<ShortcutScope>` + `KeyUp`, 2D virtualized sticky-header `<DataGrid>` (range selection, TSV copy, edge auto-scroll, context menu), and automatic FLIP `transition-layout` position animations (`0 B` GC).
  - *2D Slippy Maps (`Ravia.Maps`) & Native Vector/Globe Maps (`Ravia.MapLibre`) (`M5c.1`–`M5c.3c`):* pure `net11.0` `Ravia.Maps` (Web Mercator slippy tiles, disk/memory LRU cache, GPX polylines, `<MapMarker>`, offscreen export) plus opt-in `Ravia.MapLibre` (`maplibre-native-c` composited into `<GpuViewport>` external GPU textures) with full MapLibre GL JS parity across Tiers 1–3 (3D globe, vector/GeoJSON sources & layers, clustering, runtime sprites & `TransformRequest` headers, feature state, interaction toggles, kinetic fling inertia, keyboard nav, 3D DEM terrain/sky/light, offline region packs & cache ops, static snapshots, declarative `<MapPopup>`, and headless `MockMapLibreEngine`).
  - *Generative UI (`Ravia.A2Ui`) (`M5d`):* opt-in pure `net11.0` [A2UI v1.0](https://a2ui.org/specification/v1.0-a2ui/) transport-agnostic renderer (`src/Ravia.A2Ui` + `src/Ravia.A2Ui.Generators` Roslyn source generator + optional `src/Ravia.A2Ui.Video` adapter): NativeAOT `[JsonSerializable]` protocol engine, flat indexed `A2UiSurfaceState` + RFC 6901 JSON Pointer 1-way/2-way bindings (`0 B` steady-state GC), all 18 Basic Catalog components & 14 `InvariantGlobalization`-safe functions, `@checks` validation, `@accessibility` mapping, bounded security/resource limits, `<A2UiSurface>`, and reflection-free `[A2UiCatalogComponent]` custom catalog binders + static JSON Schema manifests.
- [ ] **Milestone 6 (`M6a`–`M6c`) *(Next)* — Extensible `Ravia.Bridge`, Native Swift/Kotlin/Rust Plugins, IDE Inspector & NuGet Launch:** AOT-trim-safe `RaviaAppBuilder` / `IRaviaPlugin`, `O(1)` generic `RaviaBridgeServices` (`TryGetService<T>` / E2E `ReplaceService<T>`), `IWebAuthenticator` (OIDC PKCE), `IDeepLinkService`, `IMediaPicker`, `IPrintService`, typed `IAndroidHostHooks` & `IAppleHostHooks` (push/deep-links/background URLs + `<GpuViewport>` external-texture hook), federated native Swift (`.xcframework`) & Kotlin (`.aar`) plugin pipeline (`dotnet new raviaplugin`, plus optional `Ravia.Camera` QR scanner & `Ravia.RichText` editor), automated Rust → C# NativeAOT FFI + Cargo/MSBuild multi-OS bundling (`pt-engine` / `pt_app` production validation), native Rider/VS Code Live Visual Tree inspector panels, `BackdropFilter` glass + `blur-*` + OS accessibility/theme preferences & `HeroKey` transitions, and `Ravia.*` NuGet launch.
- [ ] **Milestone 7 (`M7a`–`M7b`) — Windows & Linux Desktop Hosts + Phase-2 Web (`Ravia.Web` / `Ravia.WebGpu`):** Thin native Windows (`Win32` + `D3D12`) and Linux (`Wayland`/`X11` + `Vulkan`) desktop hosts & bridges for full 5-OS native parity, plus target-neutral `.ravia` compilation to `Ravia.Web` (semantic HTML + Tailwind via Blazor WASM, zero `IJSRuntime` in app code, Web Push, `beforeunload`/URL scrubbing, browser file download & print) and `Ravia.WebGpu`.

---

## Repository Layout

```text
RaviaUi/
├── doc/                        # Architecture specs (01–05), locked plans (doc/plans/) & roadmap (doc/roadmap/)
├── learn/                      # Ravia UI Learn docs site (Astro Starlight + DocFX API reference)
├── native/ravia_native/        # Thin Rust GPU/layout staticlib & cdylib (wgpu, taffy, cosmic-text, swash, resvg)
├── src/
│   ├── Ravia/                  # Core zero-GC primitives, Style, ThemePalette, FrameArena, DI, Localization, Canvas, FLIP
│   ├── Ravia.Compiler/         # Incremental Roslyn Source Generator for .ravia / .razor, Tailwind, @theme, DI & <RaviaFont>
│   ├── Ravia.Gpu/              # Safe [LibraryImport] bindings for live surfaces, headless & RaviaOffscreenRenderer
│   ├── Ravia.Navigation/       # Reflection-free composable routing, shell drill-ins, swipe-back & ICanDeactivate guards
│   ├── Ravia.Controls/         # Standard zero-GC .ravia controls (AdaptiveScaffold, Dialog/Sheet, Form, Calendar, DataGrid, ...)
│   ├── Ravia.Video/            # Zero-copy hardware YUV video players, DRM underlays & <Video> control
│   ├── Ravia.Maps/             # Pure net11.0 2D slippy map, tile caches, GPX polylines, <MapMarker> & offscreen export
│   ├── Ravia.MapLibre/         # Opt-in native vector & 3D globe maps via maplibre-native-c + <GpuViewport> (GL JS parity)
│   ├── Ravia.A2Ui/             # Opt-in NativeAOT A2UI v1.0 generative UI renderer, Basic Catalog & <A2UiSurface>
│   ├── Ravia.A2Ui.Generators/  # Incremental Roslyn generator for [A2UiCatalogComponent] prop binders & JSON Schema manifests
│   ├── Ravia.A2Ui.Video/       # Optional Ravia.Video adapter for A2UI Basic Catalog Video components
│   ├── Ravia.Host/             # Demand-driven frame loop, diagnostics hooks, and native desktop window host
│   ├── Ravia.Host.iOS/         # Bare net11.0-ios CAMetalLayer host (zero Maui.Controls)
│   ├── Ravia.Host.Android/     # Bare net11.0-android SurfaceView/Vulkan host (zero Maui.Controls)
│   ├── Ravia.Bridge/           # NativeAOT-safe OS capability contracts (clipboard, dialogs, haptics, ...)
│   ├── Ravia.Bridge.MauiEssentials/ # Standalone UseMauiEssentials=true mobile bridge adapter
│   ├── Ravia.Testing/          # Shared IRaviaDriver, headless RaviaTestHost, 0-GC assertions, VisualLinter & PNG diffing
│   ├── Ravia.Diagnostics/      # Debug-only WebSocket JSON-RPC inspector, GPU box-model pick overlay, RaviaRemoteDriver & MCP
│   ├── Ravia.App/              # Single-project multi-target MSBuild SDK props/targets (zero Maui.Controls)
│   ├── Ravia.Cli/              # Unified `ravia` CLI tool (`preview`, `schema`, `mcp`, `devices`)
│   └── Ravia.LanguageServer/   # Roslyn-backed LSP 3.17 language server for .ravia / .razor files
├── templates/
│   └── Ravia.Templates/        # `dotnet new ravia` (single-project / --split) & `dotnet new ravialib`
├── tools/
│   ├── Ravia.Analyzers/        # Repo-wide Roslyn analyzers (e.g., RVIA1001)
│   ├── grammar/                # Shared TextMate grammar & icons for .ravia files
│   ├── rider-plugin/           # JetBrains Rider plugin bundling Ravia.LanguageServer
│   └── vscode-extension/       # VS Code / Cursor VSIX extension bundling Ravia.LanguageServer
├── samples/                    # M0–M5d desktop & mobile showcase apps (incl. M4b/M5 multi-screen & M5c2 MapLibre) + --smoke-check gates
└── tests/                      # ABI parity, 0-GC allocation, UI/visual, A2UI, MapLibre, compiler, and LSP test suites
```

---

## Quick Start (Building from Source)

### Prerequisites

- **.NET 11 SDK** (`11.0.100`+, pinned in [`global.json`](https://github.com/ravia-ui/ravia/blob/main/global.json))
- **Rust stable toolchain** (`cargo`, `rustfmt`, `clippy`) + [`cargo-llvm-cov`](https://github.com/taiki-e/cargo-llvm-cov) (for the `≥ 90%` Rust coverage gate)
- **macOS (Apple Silicon)** with Xcode Command Line Tools for the live `AppKit`/`CAMetalLayer` desktop host (Windows `Win32`/D3D12 and Linux `Wayland`/Vulkan desktop hosts land in `M7a`)

### Common Commands

```bash
# List all Makefile targets
make help

# Run the full local CI gate (format check, 0-warning C#/Clippy lint, and >= 90% C# & Rust coverage)
make ci

# Publish single-file Release NativeAOT binary and run the < 35 MB / 120 Hz / 0-GC smoke gate
make aot-check

# Run the interactive M0 showcase window (press 'T' to toggle Dark/Light theme in O(1), 'Esc' to quit)
dotnet run --project samples/Ravia.Samples.M0

# Run the multi-screen M4b–M5d showcase (Navigation, Controls, DI & L10n, Typography, Studio Canvas, 2D Canvas & DnD, DataGrid & FLIP, Maps, A2UI)
dotnet run --project samples/Ravia.Samples.M4b

# Run the native MapLibre vector & 3D globe map showcase (M5c.2–M5c.3c)
dotnet run --project samples/Ravia.Samples.M5c2

# Build the Ravia UI Learn documentation site (DocFX API metadata + Astro Starlight)
make docs

# Package the JetBrains Rider plugin (.zip) and VS Code extension (.vsix) for .ravia files
make build-rider-plugin
make build-vscode-extension
```

---

## Documentation & Learning Portal (`learn/`)

Read the online docs and full C# API reference at **[https://ravia-ui.github.io/ravia/](https://ravia-ui.github.io/ravia/)**, or run the Astro Starlight portal locally:

```bash
make docs-serve
# Opens at http://localhost:9099/ravia/
```

### Architecture & Design Specifications

1. [**01 — Vision, Problem Statement & Motivation**](https://github.com/ravia-ui/ravia/blob/main/doc/01-vision-and-motivation.md)
2. [**02 — Core Architecture: Razor Compiler, Frame Arena & Direct GPU**](https://github.com/ravia-ui/ravia/blob/main/doc/02-architecture-and-rendering.md)
3. [**03 — Cross-Platform Hosts, Mobile, Web & System Bridge**](https://github.com/ravia-ui/ravia/blob/main/doc/03-cross-platform-and-mobile.md)
4. [**04 — Background Research: Zero-GC C# & Language Design Notes**](https://github.com/ravia-ui/ravia/blob/main/doc/04-background-language-and-compiler-notes.md)
5. [**05 — Execution Roadmap & Engine Design Checklist**](https://github.com/ravia-ui/ravia/blob/main/doc/05-roadmap-and-engine-checklist.md)
6. [**Unified Implementation Roadmap (`M0`–`M7`)**](https://github.com/ravia-ui/ravia/blob/main/doc/roadmap/roadmap.md) & [**Live Progress**](https://github.com/ravia-ui/ravia/blob/main/doc/roadmap/progress.md)

---

## Contributing & Feature Requests Policy

Ravia UI is open-source under the **Apache 2.0** license, and its full source code is publicly available to read, use, fork, and build upon.

> **External Pull Requests Are Disabled:**
> To maintain strict zero-GC hot-path invariants, NativeAOT/C-ABI safety, and tight architectural cohesion during active milestone development, **Ravia UI does not accept external pull requests** (external PRs are automatically closed by CI).

**Feature Requests Are Welcome!**
If there is a UI control, Tailwind token, platform integration, or workflow capability you would like to see in Ravia UI, please submit a [**Feature Request**](https://github.com/ravia-ui/ravia/issues/new?template=feature_request.yml) on GitHub Issues with your concrete use case.

*(See [`CONTRIBUTING.md`](https://github.com/ravia-ui/ravia/blob/main/CONTRIBUTING.md) for full details.)*

---

## License

Licensed under the [**Apache License, Version 2.0**](https://github.com/ravia-ui/ravia/blob/main/LICENSE).
