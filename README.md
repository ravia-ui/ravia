<p align="left">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/brand/ravia-lockup-horizontal-dark.svg" />
    <source media="(prefers-color-scheme: light)" srcset="assets/brand/ravia-lockup-horizontal-light.svg" />
    <img alt="Ravia UI" src="assets/brand/ravia-lockup-horizontal-light.svg" height="64" />
  </picture>
</p>

# Ravia UI

> **Ra**zor **via** GPU (`RAY-vee-ah`, `/ˈreɪ.vi.ə/`) — Blazor's `.razor` component ergonomics and Tailwind-style Flexbox layout compiled straight to native Metal, Direct3D 12, and Vulkan frames with **zero embedded browser**.

[![License](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](https://github.com/ravia-ui/ravia/blob/main/LICENSE)

**Ravia UI** is an open-source (Apache 2.0), GPU-accelerated declarative UI framework for **C# 15 / .NET 11+ NativeAOT** targeting **Windows, macOS, Linux, iOS, and Android** (with Phase-2 Web targets).

It combines the productive `.razor` component model and CSS Flexbox / Tailwind-style utility classes of Blazor with a [`gpui`](https://www.gpui.rs/)-inspired direct-to-GPU architecture — eliminating embedded web engines (`WebView2` / `WebKit`), DOM/CSS trees, runtime reflection, and per-frame garbage collection allocations.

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

1. **Compile-Time `.razor` & Tailwind Source Generator (`Ravia.Compiler`):**
   - Compiles `.razor` components (`<Row>`, `<Col>`, `<Box>`, `<Text>`, `<Button>`, `<ScrollView>`, `<TextInput>`, `<Video>`, `<MapView>`) and validated Tailwind tokens (`flex-row gap-4 p-6 rounded-xl bg-surface text-primary`) into reflection-free C# at build time.
   - Runs on CoreCLR JIT in `Debug` with **sub-200 ms stateful Hot Reload** (`[MetadataUpdateHandler]`) and compiles to standalone **`PublishAot=true` native machine code** in `Release` with zero trim/AOT warnings.
2. **Zero-GC 4 MB Ping-Pong `FrameArena`:**
   - Pre-allocates two 64-byte-aligned 2 MB unmanaged half-arenas (`ElementNode[4096]`, `LayoutBox[4096]` bidirectional writeback, and a contiguous UTF-8 text slab).
   - Formats dynamic text (`$"FPS: {fps:F1}"`) directly into UTF-8 arena memory via a custom `ref struct` `[InterpolatedStringHandler]` (`InvariantCulture`, zero boxing, zero heap strings).
3. **Seam-Free HiDPI Flexbox Layout (`Taffy`):**
   - Solves CSS Flexbox over flat arena arrays with `O(1)` sibling linking, snapping global physical edges (`round(edge * dpiScale)`) rather than independent widths to eliminate 1-pixel seams across fractional DPI scales (`125%`, `150%`, `200%` Retina).
4. **Single-Pass Instanced GPU Pipeline (`wgpu` — Metal / D3D12 / Vulkan):**
   - Renders analytic Gaussian SDF drop shadows, anti-aliased SDF rounded rectangles with hairline inner borders, hierarchical padding-box clips, and 4-subpixel-bin OS-shaped glyphs (`SFNS.ttf` `mmap` variable-font `wght` on macOS + embedded Apache-2.0 fallback font) in **1 GPU draw call**.
   - **O(1) Light/Dark Theme Swapping:** Semantic `ThemeColorId` tokens resolve against a 1 KB GPU uniform buffer — toggling themes re-presents cached instances in 1 frame with zero Flexbox relayout.
5. **Thin Native Hosts & Extensible `<GpuViewport>`:**
   - Zero `Microsoft.Maui.Controls`, zero WinUI 3, zero `WebView2`/`WebKit`. Thin native desktop (`AppKit`/`CAMetalLayer`, `Win32`, `Wayland`) and bare mobile (`net11.0-ios`, `net11.0-android`) hosts, paired with `Ravia.Bridge` interfaces and `<GpuViewport>` for zero-copy hardware `<Video>` and single-codebase `MapLibre` vector maps.

---

## Project Roadmap

- [x] **Milestone 0 (`M0`) — The "35 MB / 120 Hz" Walking Skeleton:** 4 MB Ping-Pong `FrameArena`, zero-GC UTF-8 `ArenaInterpolatedStringHandler`, `ravia_native` (`wgpu` + `taffy` + `cosmic-text`/`swash` variable-font atlas), single-pass WGSL shader, `O(1)` theme swapping, raw macOS `AppKit` + `CAMetalLayer` NativeAOT host, and `--smoke-check` CI gate.
- [ ] **Milestone 1 (`M1`) — Roslyn `.razor` Source Generator & Reactive Core:** `Ravia.Compiler` incremental `.razor` + Tailwind compiler, `ComponentId` dirty-subtree memoization, pointer hit-testing, keyboard focus, zero-GC spring animations, and `Debug` Hot Reload.
- [ ] **Milestone 2 (`M2`) — Core Control Suite, Mobile Hosts & `Ravia.Bridge`:** `<ScrollView>`, `<Virtualize>`, `<TextInput>`, `<Image>` (subsampled unmanaged decode + byte-capped LRU atlas), bare `net11.0-ios` / `net11.0-android` hosts, VoiceOver/TalkBack accessibility, and `Ravia.Bridge`.
- [ ] **Milestone 3 (`M3`) — `<GpuViewport>` Rich Media, Maps & Phase-2 Web:** Zero-copy hardware YUV `<Video>`, `Ravia.MapLibre`, and Phase-2 Web targets (`Ravia.Web` / `Ravia.WebGpu`).

---

## Repository Layout

```text
RaviaUi/
├── doc/                        # Architecture & roadmap specifications (01 through 05)
├── native/ravia_native/        # Thin Rust GPU/layout staticlib & cdylib (wgpu, taffy, cosmic-text)
├── src/
│   ├── Ravia/                  # Core zero-GC primitives, Style, ThemePalette, FrameArena, FrameBuilder
│   ├── Ravia.Gpu/              # Safe [LibraryImport] bindings for live surfaces & headless rendering
│   └── Ravia.Host/             # Demand-driven frame loop, diagnostics, and native OS window host
├── samples/Ravia.Samples.M0/   # M0 120 Hz showcase app + NativeAOT --smoke-check telemetry gate
└── tests/Ravia.Tests/          # ABI parity, 0-GC allocation gates, HiDPI snapping & headless GPU tests
```

---

## Quick Start (Building from Source)

### Prerequisites

- **.NET 11 SDK** (`11.0.100`+, pinned in [`global.json`](https://github.com/ravia-ui/ravia/blob/main/global.json))
- **Rust stable toolchain** (`cargo`, `rustfmt`, `clippy`) + [`cargo-llvm-cov`](https://github.com/taiki-e/cargo-llvm-cov) (for the `≥ 90%` Rust coverage gate)
- **macOS (Apple Silicon)** with Xcode Command Line Tools for the live `M0` `AppKit`/`CAMetalLayer` host (Windows `Win32`/D3D12 and Linux `Wayland`/Vulkan window backends land in `M0.1`)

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
```

---

## Design Documentation

1. [**01 — Vision, Problem Statement & Motivation**](https://github.com/ravia-ui/ravia/blob/main/doc/01-vision-and-motivation.md)
2. [**02 — Core Architecture: Razor Compiler, Frame Arena & Direct GPU**](https://github.com/ravia-ui/ravia/blob/main/doc/02-architecture-and-rendering.md)
3. [**03 — Cross-Platform Hosts, Mobile, Web & System Bridge**](https://github.com/ravia-ui/ravia/blob/main/doc/03-cross-platform-and-mobile.md)
4. [**04 — Background Research: Zero-GC C# & Language Design Notes**](https://github.com/ravia-ui/ravia/blob/main/doc/04-background-language-and-compiler-notes.md)
5. [**05 — Execution Roadmap & Engine Design Checklist**](https://github.com/ravia-ui/ravia/blob/main/doc/05-roadmap-and-engine-checklist.md)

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
