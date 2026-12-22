---
title: "Tier-2: Custom GPU, <Canvas>, <GpuViewport> & <NativeHost> Controls"
description: "Authoring high-frequency 2D vector, custom WGSL, external GPU texture, and native underlay controls grounded in Ravia.Maps, Ravia.MapLibre, and Ravia.Video."
---

Tier-2 controls go beyond Flexbox primitives to paint custom 2D vector geometry (`<Canvas>`), render offscreen GPU passes or zero-copy external textures (`<GpuViewport>`), or composite platform-native views beneath transparent UI regions (`<NativeHost>`).

## Choosing Between `<Canvas>`, `<GpuViewport>`, and `<NativeHost>`

| Primitive | Best For | Rendering Path | Offscreen Export (`RaviaOffscreenRenderer`) |
|---|---|---|---|
| **`<Canvas>`** | Charts, sparklines, slippy map tiles, GPX overlays, studio annotations (`Ravia.Maps`) | Zero-GC 2D vector draw-list inside Ravia's main GPU pass | 100% pixel-identical |
| **`<GpuViewport>`** | Custom WGSL shaders, 3D scenes, vector maps (`Ravia.MapLibre`), hardware video (`Ravia.Video`), GPU camera preview (`Ravia.Camera`) | Offscreen `Rgba8Unorm` texture or zero-copy `IOSurface` / `AHardwareBuffer` composited inside Ravia's main pass (supports rounded corners, overlays, and modals on top) | Supported via headless GPU renderer |
| **`<NativeHost>`** | DRM video (`FairPlay`/`Widevine`), native camera preview layers, legacy OS views | Hole-punched underlay behind a transparent Ravia swapchain (opt-in `EnableNativeHostUnderlay`) | Placeholder / mock backend in headless tests |

## 1. Demand-Driven `<GpuViewport>` & Zero-GC `<Canvas>` Controls

Two rules keep Tier-2 controls within Ravia's `0.0%` idle CPU and `0 B` GC budgets:

1. **Never spin a background timer:** Keep `WantsAnimationTick => false` when idle and call `IGpuViewportInvalidationHost.RequestRedraw()` only when new data, camera input, or decoded frames arrive. This triggers Ravia's zero-relayout `CachedViewportRedraw` fast path (`0` `.ravia` `Render()`, `0` Taffy solves, `0 B` GC).
2. **Handle GPU device loss cleanly:** Mobile surfaces destroy and recreate swapchains across backgrounding (`Android` `SurfaceDestroyed` / `SurfaceCreated`). Always clear cached `GpuPipelineHandle` and `GpuBufferHandle` fields in `IGpuViewport.OnGpuDeviceLost()` and recreate lazily on the next `Render(ref GpuViewportRenderContext)`.

[!code-csharp[Tier2CanvasAndViewport](../../../../snippets/Ravia.Learn.Snippets/M6c2aAuthoringSnippets.cs#Tier2CanvasAndViewport)]

## 2. Streaming External Textures (`IExternalTextureHost`)

When a native engine (e.g., `maplibre-native-c`, `AVFoundation`, `Camera2`/`MediaCodec`) produces GPU surfaces on another thread, publish them through `IExternalTextureHost` (retrieved via `IBridgeHostContext.TryGetHostExtension<IExternalTextureHost>(out IExternalTextureHost? host)`):

- **Apple (`IOSurfaceRef`):** Call `PublishAppleIoSurface(...)` for zero-copy Metal import.
- **Android (`AHardwareBuffer*`):** Call `PublishAndroidHardwareBuffer(...)` for Vulkan 1.1+ external memory import with automatic `RGBA8` `PublishRgba8(...)` fallback on older API 28 devices.
- **Cross-platform CPU fallback:** Call `PublishRgba8(...)` into triple-buffered unmanaged `NativeMemory` staging slabs (zero managed `byte[]` / LOH allocations).

## 3. Bounded VRAM Budgets & Testability

- Respect host VRAM budgets (`MaxViewportBytes`: `64 MiB` desktop / `32 MiB` mobile; `MaxVideoBytes`: `64 MiB` / `32 MiB`) and release transient buffers on `OnMemoryPressure` / background transitions.
- Separate your pure `net11.0` control contract from its native backend (as `Ravia.MapLibre` and `Ravia.Video` do) and ship a deterministic headless mock backend so consumers can run `Ravia.Testing` widget and `0 B` GC tests in CI without hardware decoders or live GPU surfaces.

## Related Guides

- [Custom Controls & 1-Arg `Render` Migration (`CanvasScope` & `CanvasBudget`)](/components/custom-controls-and-migration/)
- [`<GpuViewport>` & Custom WGSL](/components/controls/gpu-viewport/)
- [`<Canvas>`, Gestures & Shortcuts](/components/controls/canvas-gestures-shortcuts/)
- [`<Video>` & `<NativeHost>`](/components/controls/video-and-native-host/)
- [`Ravia.Maps`](/components/controls/maps/) and [`Ravia.MapLibre`](/components/controls/maplibre/)
