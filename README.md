<p>
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/ravia-ui/ravia/main/assets/brand/ravia-lockup-horizontal-dark.svg" />
    <source media="(prefers-color-scheme: light)" srcset="https://raw.githubusercontent.com/ravia-ui/ravia/main/assets/brand/ravia-lockup-horizontal-light.svg" />
    <img alt="Ravia UI" src="https://raw.githubusercontent.com/ravia-ui/ravia/main/assets/brand/ravia-lockup-horizontal-light.svg" height="64" />
  </picture>
</p>

# Ravia UI

> **Write beautiful native apps with C# and Razor-style components.**
>
> Familiar declarative syntax. Tailwind-style layouts. Direct GPU rendering. No embedded browser.
>
> One component model for desktop, mobile and web.

[![License](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](https://github.com/ravia-ui/ravia/blob/main/LICENSE)
[![Docs](https://img.shields.io/badge/Docs-GitHub_Pages-1f6feb.svg)](https://ravia-ui.github.io/ravia/)

We love how Razor lets us see a screen’s layout and behavior together, so we’re building Ravia to bring that experience to native app development.

Ravia (**Ra**zor **via** GPU, pronounced *RAY-vee-ah*) is an open-source UI framework for C# 15 and .NET 11+. Native apps use NativeAOT and draw directly on the GPU. You can build for macOS, iOS and Android today. Web support is in development.

[Read the docs](https://ravia-ui.github.io/ravia/) · [Build from source](#quick-start-building-from-source) · [Explore the starter app](templates/Ravia.Templates/content/ravia-app/RaviaStarterApp/NotesPage.ravia)

## Writing Components

Here’s a complete `Counter.ravia` component. Tap **Add one** to update the count.

```razor
<Row Class="items-center gap-3 p-4 bg-surface rounded-xl">
    <Text Class="text-lg font-semibold text-primary">Count: @_count</Text>
    <Button OnClick="Increment" Class="px-4 py-2 rounded-lg bg-accent text-white">
        Add one
    </Button>
</Row>

@code {
    private int _count;

    private void Increment()
    {
        _count++;
        StateHasChanged();
    }
}
```

Keep the C# in `@code` or move it into `Counter.ravia.cs`. The compiler checks your layout and style classes at build time.

**Why `.ravia`?** The extension lets Rider and VS Code understand Ravia controls without treating them as HTML tags. The compiler also accepts `.razor` files.

## Project Roadmap

| Status | Features and platforms |
| --- | --- |
| **Available today** | Native apps for macOS, iOS and Android with responsive layouts, navigation, maps and video. Developer tools include Hot Reload, Rider and VS Code extensions, and headless UI tests. |
| **In progress** | Browser support through semantic HTML and WebGPU, plus interactive 3D scenes with `Ravia.Three`. |
| **Up next** | GPU effects such as glass and mesh gradients, followed by a software renderer for desktops where GPU acceleration is unavailable. |
| **Planned** | Native desktop apps for Windows and Linux. |

See the [full roadmap](doc/roadmap/roadmap.md) for milestones and the [progress tracker](doc/roadmap/progress.md) for the latest updates.

## Native Rendering Performance

Ravia renders on demand. The table compares our performance targets with measurements from the first macOS demo (M0) on Apple Silicon. Results will vary with the app and hardware.

| Metric | Target | Measured in `M0` (macOS Apple Silicon NativeAOT) |
| :--- | :--- | :--- |
| **Idle Resident RAM (`phys_footprint`)** | **~35–40 MB** | **38 MiB** idle · **52 MiB** while drawing (`M0`, Retina `1920 × 1240`) |
| **Cold Start to First GPU Frame** | **< 100 ms** | **6.3 ms** swapchain init · **18.9 ms** first rendered frame |
| **Frame Throughput** | **120 Hz** (`< 8.33 ms`) | **2.00 ms** mean · **3.02 ms** p95 (`1` draw call, `260` instances) |
| **Managed GC Allocations / Frame** | **0 bytes** | **0 B** across steady-state layout, UTF-8 text, and GPU submit |
| **Idle CPU Usage** | **0.0%** | **0 frames** rendered when idle (strictly demand-driven loop) |

---

## Architecture Highlights

1. **Compile-Time `.ravia` (Razor-Based) & Tailwind Source Generator (`Ravia.Compiler`) + IDE LSP (`Ravia.LanguageServer`):**
   - Compiles `.ravia` (and backward-compatible `.razor`) components (`<Row>`, `<Col>`, `<Box>`, `<Grid>`, `<Text>`, `<RichText>`, `<SelectionArea>`, `<Button>`, `<Icon>`, `<ScrollView>`, `<Virtualize>`, `<DataGrid>`, `<TextInput>`, `<TextArea>`, `<Popover>`, `<Tooltip>`, `<Image>`, `<SvgImage>`, `<Canvas>`, `<Draggable>`, `<DropTarget>`, `<ShortcutScope>`, `<GpuViewport>`, `<Video>`, `<MapView>`, `<MapLibreView>`, `<A2UiSurface>`, `<NativeHost>`) and validated Tailwind tokens (`flex-row grid-auto-fit-* gap-4 p-6 rounded-xl bg-gradient-to-br rotate-* cursor-* transition-layout sm:*`) into reflection-free C# at build time — with zero-GC `RenderFragment<T>` slots, `StyleOverride`, custom `@theme` tokens, compile-time Constructor DI (`[RaviaScoped]`), reactive `ILocalization`, and portable `.ravia` libraries (`_Imports.ravia`, `asset://{PackageId}/...`, `<RaviaFont>`).
   - Ships `Ravia.LanguageServer` (Roslyn-backed LSP 3.17 with NuGet `.xml` docs) plus installable **JetBrains Rider** (`tools/rider-plugin/`) and **VS Code** (`tools/vscode-extension/`) extensions with syntax highlighting, live `RAV*` + C# diagnostics, quick-fixes, completion, hover, and Go-to-Definition into `.ravia.cs`.
   - Runs on CoreCLR JIT in `Debug` with **sub-200 ms stateful Hot Reload** (`[MetadataUpdateHandler]`), `#line` `.ravia` breakpoints, and `Ravia.Diagnostics` (GPU box-model/pick overlay + live E2E driver/MCP), and compiles to standalone **`PublishAot=true` native machine code** in `Release` on macOS, iOS and Android with zero trim/AOT warnings.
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

## Repository Layout

```text
RaviaUi/
├── doc/                        # Architecture specs (01–05), locked plans (doc/plans/) & roadmap (doc/roadmap/)
├── learn/                      # Ravia UI Learn docs site (Astro Starlight + DocFX API reference)
├── native/ravia_native/        # C ABI, context orchestration and GPU/software rendering
├── native/ravia_images/        # Codecs, SVG, CPU staging and Apple image decoding
├── native/ravia_text/          # Shaping, glyph and icon atlases, and platform font fallback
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
│   ├── Ravia.Host.Android/     # Compatibility façade and existing Android package
│   ├── Ravia.Host.Android.Core/ # SurfaceView/Vulkan host without playback
│   ├── Ravia.Video.Android/    # Optional Android player, frame conversion and registration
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
├── samples/                    # Desktop, mobile and web samples, including maps and 3D scenes
└── tests/                      # ABI parity, 0-GC allocation, UI/visual, A2UI, MapLibre, compiler, and LSP test suites
```

---

## Quick Start (Building an App)

```bash
dotnet tool install -g Ravia.Cli --version 0.1.0-alpha.6
dotnet new install Ravia.Templates::0.1.0-alpha.6
ravia setup                    # installs what is missing for the platforms you choose, after asking
dotnet new ravia -n MyApp
```

You need only the .NET 11 SDK to start; Rust and the Android NDK are not needed. On Windows and Linux you can build Android and web apps; see [Set up your computer](learn/src/content/docs/fundamentals/set-up-your-computer.md).

---

## Quick Start (Building from Source)

### Prerequisites

- **.NET 11 SDK** (`11.0.100`+, pinned in [`global.json`](https://github.com/ravia-ui/ravia/blob/main/global.json))
- **Rust stable toolchain** (`cargo`, `rustfmt`, `clippy`) + [`cargo-llvm-cov`](https://github.com/taiki-e/cargo-llvm-cov) (for the `≥ 90%` Rust coverage gate)
- **Python 3.12+** as `python3` for most Make targets, including `make build` and `make ci` (the Python that comes with macOS is older). If a target reports that `native/target` is a real directory, run `make rust-adopt`. It moves the directory and deletes nothing
- **macOS (Apple Silicon)** with Xcode Command Line Tools to run the native desktop samples
- **C and C++17 compiler** to build the unified native engine (`ravia_native`, which includes 2D rendering, `Ravia.Three`, and software fallback) from source. It compiles the Basis Universal texture transcoder, the Zstd decoder, and `meshoptimizer`:
  - macOS: Xcode Command Line Tools; iOS: full Xcode
  - Android: the Android NDK
  - Windows: Visual Studio Build Tools with the "Desktop development with C++" workload
  - Linux: GCC or Clang with C++ support (for example `build-essential` on Debian and Ubuntu)

### Common Commands

```bash
# List all Makefile targets
make help

# Preview affected checks for current changes, run focused per-edit feedback, or run affected task checks
# (current mandatory full gates remain active until DX2 W7 V3 confirms activation and seeds refs/ravia/verified-integration)
make affected-plan BASE=<commit>
make quick BASE=<commit>
make affected BASE=<commit>
make test-native-layer CRATE=ravia_geometry

# Run the full local CI gate (DX2 boundaries, format check, 0-warning C#/Clippy lint, model tests, and >= 90% C# & Rust coverage)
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
6. [**Unified Implementation Roadmap**](https://github.com/ravia-ui/ravia/blob/main/doc/roadmap/roadmap.md) & [**Live Progress**](https://github.com/ravia-ui/ravia/blob/main/doc/roadmap/progress.md)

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
