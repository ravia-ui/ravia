---
title: Software Rendering Fallback (Built-In CPU)
description: Run Ravia UI desktop apps cleanly without a hardware GPU via automatic tiny-skia CPU fallback, RenderCapabilities degradation, headless CPU capture, CLI --renderer controls, diagnostics telemetry, and managed RaviaEnableSoftwareRenderer policy.
---

Ravia UI's **Milestone 14 (`M14`)** software rendering fallback ensures desktop applications start, render, stay interactive, and preserve **`0 B` steady-state managed GC** and **`0.0%` idle CPU** even on machines without a hardware GPU or working graphics driver (headless VMs, remote-desktop sessions, CI runners, and constrained virtual machines).

## 1. Automatic Startup Policy & Fallback Chain (`SW1`)

By default (`RaviaRendererMode.Auto`), desktop hosts execute a deterministic startup chain and never hang or silently render a blank window:

1. **Hardware GPU (`HardwareGpu`)** — native Metal / Vulkan / D3D12 `wgpu` surface.
2. **System Software GPU (`SystemSoftwareGpu`)** — OS-provided CPU rasterizer behind `wgpu` (e.g., WARP / Lavapipe) when available.
3. **Built-In CPU (`BuiltInCpu`)** — Ravia's compiled-in `tiny-skia` rasterizer presenting synchronously onto a plain OS bitmap surface (`CALayer` on macOS with `HasMetalLayer = false` and `WgpuInitialized = false`).

### Precedence & CLI / Environment Controls

- **Explicit code mode wins (`SW1`):** `WindowOptions.RendererMode = RaviaRendererMode.HardwareOnly` or `SoftwareOnly` overrides `RAVIA_RENDERER` (and records `IgnoredEnvironmentOverride = true`).
- **`Auto` honors `--renderer` / `RAVIA_RENDERER`:** Pass `--renderer=<auto|hardware|software|system-software>` (or set `RAVIA_RENDERER`) to switch modes without recompiling.
- **Forced `SoftwareOnly` never probes `wgpu`:** Both `wgpu` adapter enumeration and `--warmup-shader-cache` are skipped completely (`WgpuInitialized = false`).
- **Secondary windows inherit the primary backend:** Additional desktop windows inherit the primary window's chosen backend so an app running in `BuiltInCpu` mode never re-probes `wgpu` on new windows.
- **Terminal failure reporting:** If all permitted backends fail (for example, `--renderer=software` on an opt-out binary or `--renderer=hardware` on a GPU-less host), Ravia reports a structured `RaviaRendererFailureMessage` with remediation steps via `IRendererFailureReporter` (never blocking CI/headless sessions when `RAVIA_NO_ERROR_DIALOG=1` or non-interactive stdin/stdout is detected).

[!code-csharp[DesktopRendererStartupPolicy.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW7bSnippets.cs#DesktopRendererStartupPolicy)]

[!code-csharp[StartupAndFailureReporter.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW7bSnippets.cs#LaneDW7b_StartupAndFailureReporter)]

---

## 2. Capability Contract, Controls & Visual FX Degradation (`SW2`)

In `BuiltInCpu` mode, layout (`taffy`), text shaping (`cosmic-text` / `swash` / BiDi), hit-testing, IME, keyboard navigation, accessibility (`NSAccessibility`), `O(1)`-triggered theme swaps (via clean `FullRender`), `<Image>`, `<SvgImage>`, `<Canvas>`, `<ScrollView>`, `<Virtualize>`, `<DataGrid>`, and `<MapView>` all run with full fidelity and `0 B` steady-state GC.

GPU-only features degrade gracefully via `RenderCapabilities` (`RenderCapabilities.None` on `BuiltInCpu`) and `<CapabilityView>`:

| Feature / Primitive | Hardware GPU | Built-In CPU (`RenderCapabilities.None`) |
|---|---|---|
| Core primitives (`<Box>`, `<Row>`, `<Col>`, `<Text>`, borders, radii, gradients, clips, shadows) | Full GPU pass | Full `tiny-skia` parity |
| `<Image>`, `<SvgImage>`, `<Icon>`, `<Canvas>`, `<MapView>` (2D slippy tiles) | GPU atlas / textures | Full CPU rasterization (`<= 48 MiB` bounded LRU image cache) |
| `backdrop-blur-*`, `backdrop-glass-*`, `backdrop-fluted-*`, `<SystemMaterial>` | Multi-pass Kawase / OS glass | Opaque `BackdropFallbackColor` / `FallbackColor` (zero unbacked transparent holes) |
| `Ravia.Fx` procedural shaders, `<LightScene>`, `<GpuViewport>` | Custom WGSL pipelines | Deterministic fallback fill / `Fallback` render fragment (`0` active animation ticks) |
| `<Video>` / `<MapLibreView>` | Zero-copy GPU surface | Clean `Fallback` render fragment (including `DrmProtected` messaging) or 2D `<MapView>` |

[!code-csharp[ServiceFallbacks.cs](../../../../snippets/Ravia.Learn.Snippets/LaneDW7bSnippets.cs#LaneDW7b_ServiceFallback)]

---

## 3. Headless CPU Capture, `ravia preview --renderer software` & CLI Tools

You can run pixel captures, component previews, and visual parity checks on GPU-less CI runners without initializing `wgpu`:

```bash
# Run a desktop app forced onto the built-in CPU renderer
ravia run --renderer software MyApp/MyApp.csproj

# Render [RaviaPreview] PNGs and index.json strictly on CPU (wgpuInitialized: false)
ravia preview --renderer software MyApp/MyApp.csproj

# Check whether the native desktop runtime includes compiled software fallback
ravia doctor -t desktop
```

- `ravia run --renderer <auto|hardware|software|system-software>` forwards `--renderer=<value>` and `RAVIA_RENDERER=<value>` on desktop targets (`macos`; Windows/Linux desktop hosts are tracked in `M9`) and exits with code `2` on non-desktop targets (`web` guides you to `--web-renderer`; `ios`/`android` are GPU-only per `SW4`).
- `ravia preview --renderer software` records `requestedRendererMode`, `activeBackend: "BuiltInCpu"`, and `wgpuInitialized: false` in `index.json` while preserving project `[assembly: RaviaThemeTokensAttribute]` custom palettes.
- `ravia doctor` includes the advisory `desktop.software-renderer` check confirming compiled `tiny-skia` fallback and the `48 MiB` bounded CPU image cache budget.

[!code-csharp[CpuPreviewRunner.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW7bSnippets.cs#CpuPreviewRunner)]

[!code-csharp[CpuCaptureAndParity.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW7aSnippets.cs#CpuGpuParityExample)]

---

## 4. Live Diagnostics, Perf Pill & IDE Profiler Telemetry (`Ravia.Diagnostics`)

In Debug builds (and trimmed to `0 B` in Release NativeAOT via `RaviaDiagnosticsRegistry.IsSupported`), `Ravia.Diagnostics` surfaces full software-renderer telemetry at `0 B` steady-state GC:

- **`diagnostics.getServerInfo`:** Returns `renderer` (`requestedMode`, `activeBackend`, `activeCapabilitiesMask`, `softwareCompiled`, `wgpuInitialized`, `wgpuProbed`, `lastFailureStage`, `startupAttemptCount`, and `startupAttempts[]`).
- **`profiler.getFrames` & `profiler.getVram`:** Each frame carries `activeBackend`. In `BuiltInCpu` mode, `swapchainEstimatedBytes` and `totalGpuEstimatedBytes` report `0`, while `cpuPixelBufferCount`, `cpuPixelBufferBytes`, and bounded `imageCacheResidentBytes` / `imageCacheBudgetBytes` (`48 MiB`) report live CPU memory footprints.
- **On-Device Perf Pill & Dev Menu:** Unchanged on `HardwareGpu` (`292 pt`). On `BuiltInCpu` or `SystemSoftwareGpu`, the Perf Pill appends a zero-GC `· CPU` / `· SW-GPU` badge and the Dev Menu displays a `Renderer: <Backend> · Caps: 0x...` status strip.
- **VS Code & JetBrains Rider Profilers:** The VRAM / Memory panel automatically switches to CPU memory breakdown (`CPU Pixel Buffers`, `CPU Image Cache`, `0 B` GPU VRAM) when `activeBackend` is `BuiltInCpu`, and the frame timing protocol (`DiagnosticsFrameTimingRecord.activeBackend`) records the active backend per frame.

[!code-csharp[CpuDiagnosticsTelemetry.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW7bSnippets.cs#CpuDiagnosticsTelemetry)]

---

## 5. Unified Engine & Managed Opt-Out Policy (`RaviaEnableSoftwareRenderer`)

Ravia UI ships a **single unified `ravia_native` engine** per supported native target (`Ravia.Native.osx-arm64`, `Ravia.Native.ios`, and `Ravia.Native.android-arm64`) containing 2D rendering, `Ravia.Three` 3D rendering, and the built-in `tiny-skia` CPU renderer (superseding the earlier `M10` split-flavor and `SW4` compile-time exclusion policies while keeping `Ravia.Three` and `Ravia.Three.Addons` optional managed packages and preserving hardware GPU as the default plus all runtime memory, `0 B` GC, and `0.0%` idle CPU budgets).

Permission to use the software renderer is controlled at build/publish time by the `RaviaEnableSoftwareRenderer` MSBuild property, which emits `<RuntimeHostConfigurationOption Include="Ravia.EnableSoftwareRenderer" Value="true|false" />` when explicitly set—working identically for both **Prebuilt** and **Source** builds (including NativeAOT) with **zero native recompilation**:

| `RaviaEnableSoftwareRenderer` | Desktop automatic fallback & direct creation | Mobile direct `RaviaSoftwareRenderer` creation | Mobile host automatic fallback |
|---|---|---|---|
| **Unset (default)** | Allowed | Disabled | Off |
| **`true`** | Allowed | Allowed (explicit direct use only) | Off |
| **`false`** | Disabled (including forced `--renderer=software` → `UnsupportedMode`) | Disabled | Off |

```bash
# Publish a GPU-only desktop NativeAOT binary (works for both Prebuilt and Source apps, zero Cargo rebuild)
dotnet publish MyApp/MyApp.csproj -c Release -p:RaviaEnableSoftwareRenderer=false
```

- **Explicit `false` always wins**, including in `Ravia.Three` apps: automatic startup never falls back to CPU, forced `--renderer=software` fails closed with `UnsupportedMode`, and direct `new RaviaSoftwareRenderer(...)` / `RaviaSoftwareRenderer.TryCreate(...)` fail before native creation (`RaviaStatus.Unsupported`).
- **Truthful capability vs. policy reporting:** `RaviaSoftwareRenderer.QueryNativeCapabilities().IsSoftwareCompiled` truthfully reports compiled engine support (`true` in the unified engine), while startup diagnostics, smoke checks, and `ravia doctor` report the process's managed software-renderer policy separately.
- **Mobile (`iOS` & `Android`):** Hardware GPU remains the sole mobile host presentation backend (mobile host automatic fallback stays off in all configurations). Direct headless/offscreen CPU rendering on mobile is disabled by default unless `<RaviaEnableSoftwareRenderer>true</RaviaEnableSoftwareRenderer>` is explicitly opted in.

---

## 6. `SW3` Release Benchmark Summary (Apple Silicon, `M14SharedFormScene`)

Measured in Release mode across the frozen 3×3 matrix (Static Form, Interactive Typing, 1,000-row Virtualized Scroll × `960x620@1x`, `1920x1240@2x`, `3840x2160@1x`; see `doc/benchmarks/m14-sw3-report.md` for the full CPU vs. Metal GPU tables):

| Resolution | Workload | CPU p50 (ms) | CPU p95 (ms) | CPU Buffers | Cache MiB | Idle Frames | Render GC |
|---|---|---:|---:|---:|---:|---:|---:|
| `960x620@1x` (`p95 <= 33.3 ms` goal) | Static Form | 0.23 | **0.25** | 2 (`4.54 MiB`) | 0.06 | 0 | 0 B |
| `960x620@1x` (`p95 <= 33.3 ms` goal) | Interactive Typing | 0.67 | **0.74** | 2 (`4.54 MiB`) | 0.06 | 0 | 0 B |
| `960x620@1x` (`p95 <= 33.3 ms` goal) | 1,000-Row Scroll | 3.39 | **3.56** | 2 (`4.54 MiB`) | 0.06 | 0 | 0 B |
| `1920x1240@2x` (Retina) | 1,000-Row Scroll | 11.64 | **12.30** | 2 (`18.16 MiB`) | 0.06 | 0 | 0 B |
| `3840x2160@1x` (4K budget `<= 64 MiB`) | Static Form | 2.94 | **7.13** | 2 (`63.28 MiB`) | 0.06 | 0 | 0 B |

In a live standalone Release NativeAOT macOS window (`Ravia.Samples.M14 --renderer=software --tab=shared --smoke-check` at `1920x1240@2x`), `BuiltInCpu` initializes in **`0.37 ms`**, renders warm Retina frames at **`mean = 8.99 ms` / `p95 = 9.29 ms`** with **`0 B` managed GC** and **`0` idle frames**, and keeps `WgpuInitialized = False` and `HasMetalLayer = False`.
