---
title: Visual Effects, Liquid Glass & Ravia.Fx
description: Use zero-GC Liquid & Fluted Glass backdrop refraction, 2D Mesh Gradients, Dither/Grain, Inner Shadows, Shimmer/Border-Beam, scoped 2.5D SDF LightScene, behind-window SystemMaterial, deterministic multi-frame golden strips, and Diagnostics FX telemetry.
---

Ravia UI ships GPU-accelerated visual effects with **`0 B` steady-state GC**, **`0 B` `ElementNode`/`NodeEffectExt` ABI growth** (`256 B` / `32 B`), **`0.0%` idle CPU** when static or settled, and automatic **M14 capability-disabled & accessibility fallbacks**.

## 1. Tier-1 Core Visual FX (Built Into `Ravia`)

Everyday visual polish is built directly into core `Ravia` and `Ravia.Compiler` with compile-time validated Tailwind utility tokens (plus clean CSS progressive enhancement on `Ravia.Web` and full WGSL parity on `Ravia.WebGpu`):

- **Liquid & Fluted Glass backdrop refraction:** `backdrop-glass`, `backdrop-glass-sm`, `backdrop-glass-md`, `backdrop-glass-lg`, `backdrop-glass-xl`, `backdrop-glass-none`, `backdrop-glass-[<px>]`, `backdrop-fluted`, `backdrop-fluted-sm`, `backdrop-fluted-md`, `backdrop-fluted-lg`, `backdrop-fluted-h`, `backdrop-fluted-none`, `backdrop-fluted-[<freq>]`. Computed analytically inside `blur_kawase.wgsl` (`0` extra render targets or normal-map textures) and automatically substituted with opaque `BackdropFallbackColor` under `PrefersReducedTransparency` or disabled `RenderCapabilities.LiquidGlass`.
- **Analytic Gaussian Inner Shadows:** `shadow-inner`, `shadow-inner-sm`, `shadow-inner-md`, `shadow-inner-lg`, `shadow-inner-none`, and `shadow-inner-<color>` (up to `3` stacked inner shadows per node via `FrameBuilder.AttachInnerShadows`).
- **Anti-banding Dither & Film Grain:** `bg-dither`, `bg-dither-none`, `bg-grain`, `bg-grain-sm`, `bg-grain-md`, `bg-grain-lg`, `bg-grain-none`, `bg-grain-[<0..1>]`.
- **Shimmer & Outer SDF Ring Glow:** `animate-shimmer`, `animate-shimmer-slow`, `animate-shimmer-fast`, `animate-shimmer-none`, `shimmer-<color>`, `ring-glow`, `ring-glow-sm`, `ring-glow-md`, `ring-glow-lg`, `ring-glow-xl`, `ring-glow-accent`, `ring-glow-none`.
- **2D Mesh Gradients & Scoped 2.5D SDF Lighting:** Attach `GpuFxDescriptor.MeshGradient(...)`, `GpuFxDescriptor.LiquidGlass(...)`, `GpuFxDescriptor.FlutedGlass(...)`, and `LightSceneDesc` (`<= 8` lights, `<= 128` occluders) directly via `FrameBuilder` with `0 B` managed allocation:

[!code-csharp[CoreFxAndLightScene.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW6aSnippets.cs#CoreFxAndLightScene)]

## 2. Behind-Window `<SystemMaterial>`, Apple EDR & Low Power Mode

Use `<SystemMaterial>` (or `WindowOptions.Material`) for region-scoped OS behind-window vibrancy (`NSGlassEffectView` on macOS 26+ with `NSVisualEffectView` fallback on macOS 14–25, plus cross-OS `INativeWindowBackend` hooks ready for Windows Mica/Acrylic and Wayland blur):

- **Opaque-fill idle bypass:** Any `<SystemMaterial>` whose background resolves opaque (`alpha == 255`) skips the `NativeHost` hole-punch automatically (`0` compositor overhead).
- **Automatic M14 & `ReducedTransparency` degradation:** Whenever `RenderCapabilities.SystemMaterial` is off, `AccessibilityPreferences.ShouldDegradeGlass` is active, or no `ISystemMaterialProvider` is attached, `<SystemMaterial>` emits an opaque `ElementKind.Container` using `FallbackColor` (zero unbacked transparent holes).
- **Apple Metal EDR & Low Power Mode:** Opt into `Rgba16Float` Extended Dynamic Range via `WindowOptions.EnableEdr = true`, and query `FxFallbackPolicy.ShouldAnimateFx(in prefs, caps, requiredCap, intensity)` so time-varying FX freeze deterministically (`0.0%` idle CPU) whenever `PrefersReducedMotion`, `LowPowerMode`, or `intensity <= 1e-3f` holds.

[!code-csharp[SystemMaterialAndPolicy.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW6aSnippets.cs#SystemMaterialAndPolicy)]

## 3. Installing Opt-In `Ravia.Fx` (`ravia add fx`)

Specialized procedural shaders and declarative high-level FX / lighting components live in the opt-in pure-C# **`Ravia.Fx`** package (`0 B` binary impact when unreferenced):

```bash
# Install Ravia.Fx into single-project (including companion .Web) or --split workspaces
ravia add fx --project MyApp/MyApp.csproj

# Equivalent alias
ravia add effects --project MyApp/MyApp.csproj --dry-run --json
```

`ravia add fx` injects a version-aligned `<PackageReference Include="Ravia.Fx" Version="$(RaviaVersion)" />` (with paired `RaviaRepoRoot` `<ProjectReference>` when dogfooding). In single-project `--web` workspaces it also syncs the companion `<App>.Web.csproj`; in `--split --web` workspaces it injects `Ravia.Fx` into `<App>.Shared.csproj` only so `<App>.Web.csproj` inherits it transitively without duplication. Because `Ravia.Fx` is pure C# over core `FrameArena` ABI, it requires no native permissions, no platform-specific adapter packages, and no `App.cs` registration.

> **Note:** Declarative `Ravia.Fx` component examples (`<FxFill>`, `<FxLayer>`, `<GlassCard>`, `<Shimmer>`, `<LightScene>`) are synced into this section at M13 serial merge alongside the merged `Ravia.Fx` package.

## 4. Deterministic Multi-Frame Golden Strips & M14 Capability Assertions (`Ravia.Testing`)

`RaviaTestHost` provides headless GPU verification for animated FX, accessibility freeze/fallback gates, decay-to-idle discipline, and M14 capability-disabled legibility:

- **`CaptureFrameStripAsync` / `CaptureFrameStripPngAsync` / `AssertMatchesGoldenFrameStripAsync`:** Captures ordered `(frameTimeSeconds, seed)` tiles and stitches them left-to-right into a single pure-C# PNG strip (`FxClockMode.DescriptorOverride` pins shader uniforms per tile; `FxClockMode.VirtualClock` advances `AdvanceTime` in lockstep). `LiquidGlass`/`FlutedGlass` `Seed` (`grainIntensity`) is preserved automatically, arena descriptors are restored in `finally`, and cached GPU batches are refreshed so subsequent `SetTheme()` calls never replay stale tiles.
- **`AssertReducedMotionStaticPhaseAsync` & `AssertLowPowerStaticPhaseAsync`:** Verifies `HasActiveAnimations == false` and bit-identical pixels across distinct `(t0, t1)` timestamps under real `ravia_native` freeze flags.
- **`AssertReducedTransparencyFallbackAsync` & `AssertCapabilityDisabledFallbackAsync`:** Uses `RaviaTestHostOptions.SystemMaterialProvider` and `InitialRenderCapabilities` / `SetRenderCapabilities` to verify real `<SystemMaterial>` underlay transitions (`> 0 → 0`), `VisualLinter` WCAG contrast (including degraded backdrop and `FX_LAYER_FILL` fallbacks in `UiTreeProjector`), interactive control hit-testing, opaque interior fallback pixels, and `0` idle submissions.
- **`AssertZeroIdleTicksAfterDecayAsync`:** Steps virtual time until cooling/decaying FX release animation leases and asserts `0` idle GPU submissions (`FxDecayReport`).

[!code-csharp[FxGoldenStripAndM14Tests.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW6aSnippets.cs#FxGoldenStripAndM14Tests)]

## 5. Live FX, Blur, Lighting & Compute Telemetry (`Ravia.Diagnostics`)

`Ravia.Diagnostics` (`RaviaDiagnosticsAgent`, trimmed cleanly in Release NativeAOT builds via `RaviaDiagnosticsRegistry.IsSupported`) samples active visual-FX passes at **`0 B` steady-state GC** (with an `O(0)` fast path on non-FX frames), filtering by node & ancestor visibility, `RenderCapabilities`, `ShouldDegradeGlass`, `BackdropFallbackSolid`, `intensity > 1e-4f`, and the native `16`-pass blur cap:

- **Frame-Phase & VRAM JSON-RPC (`profiler.getFrames`, `profiler.getVram`):** Surfaces `BackdropBlurCount`, `ForegroundBlurCount`, `LiquidGlassCount`, `FxCoreCount`, `FxProceduralCount`, `FxPassCount`, `InnerShadowCount`, `LightSceneCount`, `LightSourceCount`, `LightOccluderCount`, `FxStagingBytes`, `ViewportPipelineCount`, `ViewportBufferCount`, `ComputeShadersSupported`, `ComputeDispatchCount`, and `ActiveCapabilitiesMask`.
- **On-Device Perf Pill:** Unchanged (`292 pt`) on non-FX apps; expands dynamically with zero-GC UTF-8 tags (`· fx N · blr N · lgt N · cmp N`) clipped cleanly to safe-area bounds when visual FX are active.
- **IDE Profiler Panels (Rider & VS Code):** Displays a compact `FX` column in the Recent Frames table and a conditional `Visual FX & Lighting` row + `WGSL compute` badge in the VRAM tab.

[!code-csharp[DiagnosticsFxTelemetry.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW6aSnippets.cs#DiagnosticsFxTelemetry)]
