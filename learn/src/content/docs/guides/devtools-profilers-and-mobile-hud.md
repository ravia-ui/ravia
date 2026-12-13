---
title: DevTools Profilers, Mobile Debug HUD & Binary Size Analysis
description: Profile frame phases, memoization misses, live GPU VRAM, redacted HTTP traffic, on-device Mobile Dev Menu, NativeAOT binary size, OS permission dialogs, and llms.txt documentation.
---

Ravia UI ships a **0 B Release-overhead** diagnostics suite (`Ravia.Diagnostics`) gated behind the compile-time trimmable feature switch `Ravia.Diagnostics.IsSupported`. In Release NativeAOT builds, every profiler hook, HTTP wrapper, and in-engine overlay strips completely to `0 B`.

## 1. Frame-Phase Timing & Memoization-Miss Attribution

When an IDE inspector (`Ravia Inspector` in JetBrains Rider or VS Code) or `RaviaRemoteDriver` attaches over loopback `ws://127.0.0.1:5921/`, `FrameLoopController` captures per-frame phase durations:

- **`BuildMs`**: Declarative component tree build time into the ping-pong `FrameArena`.
- **`LayoutMs`**: Pre-render Taffy Flexbox layout solve time (run strictly once per frame via `RaviaContext.LayoutCache`, with zero redundant passes when detached or showing the standalone Perf Pill).
- **`GpuMs`**: GPU command submission and presentation time (`LayoutIncludedInGpu: true` when layout runs inside `RenderFrame`).
- **`AllocBytes`**: Managed GC heap bytes allocated on the UI thread (`0 B` steady-state target).

Simultaneously, `ComponentHost` records every child subtree memoization miss into a bounded `256`-slot zero-GC ring buffer tagged with its exact `MemoizationMissReason` (`FirstRender`, `DirtyState`, `PropsChanged`, `ThemeEpoch`, `LocaleEpoch`, `ViewportEpoch`, `ParentForced`, `DirtyDescendant`, `CascadingChanged`, or `ArenaEvicted`).

[!code-csharp[QueryProfilers.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW3bSnippets.cs#QueryProfilers)]

## 2. Live GPU VRAM Breakdown

`profiler.getVram` aggregates live GPU memory telemetry without modifying native shaders or incurring steady-state GC overhead:

- **Glyph Atlas** (`RaviaRenderStats.AtlasUsedBytes`)
- **Image Cache & Shelf Atlas** (`RaviaImageCacheStats`)
- **Offscreen `<GpuViewport>`** (`GpuViewportStats`)
- **`<Video>` Hardware Textures** (`VideoGpuStats`)
- **Vector `<Canvas>` Staging** (`CanvasCommandCount * 64 + CanvasPointCount * 8`)
- **Double-Buffered Swapchain Estimate** & **Process Physical Footprint** (`TASK_VM_INFO.phys_footprint` on macOS/iOS, working set on Android/Linux/Windows)

## 3. Debug-Only `HttpClient` Network Inspector

Wrap your `HttpClient` handler with `RaviaDiagnosticsRegistry.WrapHttpHandler(...)` in shared application code. The seam lives in `Ravia.Host`, compiles in both Debug and Release (even when `Ravia.Diagnostics` is omitted from Release), and constant-folds to `return inner;` in Release NativeAOT:

[!code-csharp[WrapHttpClient.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW3bSnippets.cs#WrapHttpClient)]

When configuring opt-in body previews inside `#if DEBUG || RAVIA_DIAGNOSTICS`, use `RaviaDiagnosticsHttpHandler.WrapIfSupported`:

[!code-csharp[CustomNetworkOptions.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW3bSnippets.cs#CustomNetworkOptions)]

All captures automatically redact sensitive headers (`Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, `*token*`, `*secret*`, `*key*`, `*auth*`), URI `userinfo`, sensitive query & `#fragment` parameters, and `application/x-www-form-urlencoded` secret fields. Chunked responses of any size stream safely via a non-throwing `PrefixedReadStream` without buffering the full payload.

## 4. On-Device `#if DEBUG` Mobile Dev Menu & Live Perf Pill

Open the interactive in-engine Debug Dev Menu directly on desktop or mobile:

- **Mobile touch gesture:** **3-finger long-press** (`0.60 s`, max drift `24 pt`) — cleanly cancels active pinch, scroll momentum, and pointer press via `TouchScrollGestureRecognizer.Reset()`.
- **1-tap Perf Pill:** Enabled by default on `#if DEBUG` touch hosts (`RAVIA_PERF_PILL=0` to opt out), showing `FPS · ms · 0 B GC · MiB · draws` at `0 B` steady-state GC.
- **Desktop / hardware keyboard:** `Cmd+Shift+D` on Apple (`Ctrl+Shift+D` on Windows/Linux); press `Esc` to close.

The overlay renders inside `ArenaOverlayCheckpoint` with pinned `TextDirection.Ltr`, `NodeExtFlags.IgnoreTextScale`, and explicit absolute hit boxes so RTL and `1.5x` accessibility text scale never misalign taps. Available 1-tap controls include Box-Model overlay, Tap-to-Pick, Memoization Flash, Theme preset cycling (preserving custom `@theme` baselines), Direction (`LTR`/`RTL`), Text Scale (`1.0x`/`1.25x`/`1.5x`), Perf Pill toggle, plus `Errors` and `Network` summary drawers.

## 5. NativeAOT Binary Attribution (`ravia analyze-size`)

Analyze any NativeAOT executable, macOS `.app` bundle, publish directory, or `.csproj` project:

```bash
ravia analyze-size samples/Ravia.Samples.M3a/bin/Release/aot-publish/Ravia.Samples.M3a --top 15
ravia analyze-size MyApp.app --mstat MyApp.mstat --json
```

`ravia analyze-size` parses 64-bit Mach-O `LC_SEGMENT_64`/`section_64` and `LC_SYMTAB` directly in pure C#, clamping every symbol size strictly to its owning section end address (eliminating cross-section gap inflation even on stripped binaries), enriches with `nm` and `.mstat` `PEReader` metadata, and emits actionable hints (`InvariantGlobalization`, `StripSymbols`, Release `Ravia.Diagnostics` leak warnings, duplicate `libravia_native` sidecars, and large bundled assets).

## 6. Native OS Permission-Dialog E2E Helpers

Handle native Android and iOS system permission dialogs cleanly from C# E2E tests or CI scripts:

[!code-csharp[OsDialogHelper.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW3bSnippets.cs#OsDialogHelper)]

Or invoke directly via CLI (exits `0` when handled, `1` when unhandled):

```bash
ravia devices dialog --platform android --action while-using --device emulator-5554 --json
ravia devices dialog --platform ios --action allow --bundle dev.raviaui.samples.m3a --service camera --json
```

## 7. AI-Consumable Documentation (`llms.txt` & `llms-full.txt`)

Running `make docs` (or `pnpm --dir learn run llms:gen`) deterministically emits `/ravia/llms.txt` and `/ravia/llms-full.txt` into `learn/_site/` with resolved compile-checked snippets, DocFX API namespace indexes, and optional `--schema <path>` token summaries.
