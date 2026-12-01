---
title: "GpuViewport & Custom WGSL"
description: "Render custom WGSL shaders, charts, canvases, and 3D scenes into offscreen wgpu textures composited zero-copy inside Ravia UI with .ravia HUD overlays and 0 B GC per frame."
---

`<GpuViewport>` mounts an [`IGpuViewport`](/api/ravia/igpuviewport/) producer into Ravia's single-pass GPU scene. Offscreen `wgpu` textures render at physical HiDPI resolution and composite zero-copy into the main UI pass—complete with rounded-corner SDF clipping, anti-aliased borders painted cleanly over the viewport, direct `.ravia` HUD overlay children, and **0 bytes of GC allocation per steady-state frame**.

## Quick Example (WGSL Shader + `.ravia` HUD Overlay)

[!code-razor[GpuViewportExample.ravia](../../../../../snippets/Ravia.Learn.Snippets/GpuViewportExample.ravia)]

[!code-csharp[GpuViewportExample.ravia.cs](../../../../../snippets/Ravia.Learn.Snippets/GpuViewportExample.ravia.cs)]

## Markup & Attributes

`<GpuViewport>` is a **container primitive**—it works both self-closing (`<GpuViewport Viewport="@_vp" />`) and with direct `.ravia` child elements that render as HUD overlays clipped to the viewport's bounds.

| Attribute | Type | Default | Description |
|---|---|---|---|
| `Viewport` *(required)* | `IGpuViewport?` | — | Viewport producer instance. When `null`, `<GpuViewport>` lays out normally and paints its background/border without allocating native textures. |
| `Class` | `string` | — | Compile-time Tailwind utilities (`flex-1`, `rounded-xl`, `border`, `overflow-hidden`, etc.). |
| `AriaLabel` | `string` | `""` | Accessible label exposed as `AccessibilityRole.Group` while keeping interactive HUD children discoverable to VoiceOver / TalkBack. |
| `@key` | `int` / `uint` / `string` | auto | Stable identity key when rendering multiple viewports inside loops. |
| `OnPointerDown` / `OnPointerMove` / `OnPointerUp` | Method name | — | Zero-GC pointer callbacks (`in UiEvent e`). Binding `OnPointerMove` enables drag capture (`InteractionFlags.PointerMove \| InteractionFlags.PointerCapture`) and bypasses mobile 8 pt touch-to-scroll cancellation so orbit/pan/brush gestures stay responsive. |
| `OnClick` / `OnPointerEnter` / `OnPointerLeave` | Method name | — | Standard pointer interactions. |

## Implementing `IGpuViewport`

Implement [`IGpuViewport`](/api/ravia/igpuviewport/) and record GPU commands inside `Render(ref GpuViewportRenderContext ctx)`:

- **Pipelines (`ctx.CreatePipeline`):** Create fullscreen or vertex-mesh WGSL render pipelines using [`GpuPipelineDescriptor.Fullscreen`](/api/ravia/gpupipelinedescriptor/) or [`GpuPipelineDescriptor.Mesh`](/api/ravia/gpupipelinedescriptor/). Pipelines and buffers are cached by the caller and rebuilt only when `ctx.DeviceEpoch` changes.
- **Zero-GC Inline Uniforms (`ctx.SetUniform<T>`):** Writes unmanaged uniform structs directly into a per-viewport dynamic uniform slab (`@group(0) @binding(0) var<uniform>`) with 256-byte dynamic alignment and **0 B managed allocation**.
- **Persistent GPU Buffers (`ctx.CreateBuffer` / `ctx.UpdateBuffer`):** Allocate persistent `Vertex` or `Index` buffers (`Uint16` / `Uint32`) and issue `ctx.Draw(...)` or `ctx.DrawIndexed(...)`, optionally scoped with `ctx.SetScissor(...)` and `ctx.ResetScissor()`.
- **Optional Depth Buffer (`GpuViewportDepthFormat.Depth24Plus`):** Opt into a `Depth24Plus` attachment via `Options`. Use `GpuDepthMode.LessWrite` for 3D geometry and `GpuDepthMode.AlwaysNoWrite` for background/skybox passes targeting the same depth-enabled viewport.
- **Coordinate & Alpha Flags (`GpuViewportFlags`):** Set `GpuViewportFlags.FlipY` for OpenGL/bottom-left content and `GpuViewportFlags.PremultipliedAlpha` for premultiplied compositing into Ravia's straight-alpha UI pass.

## 120 Hz Cached Redraw Fast Path & 0% Idle CPU

- **Zero-Lag Layout Sizing:** On full UI renders (`FullRender`), Ravia runs Taffy layout before `PrepareGpuViewports`, so your viewport receives exact physical pixel dimensions (`ctx.PhysicalWidth`, `ctx.PhysicalHeight`, `ctx.DpiScale`) on the very first frame—no 1-frame stale size flicker during window resize.
- **Cached UI Redraw (`CachedViewportRedraw`):** When only a viewport updates (via `WantsAnimationTick` + `Tick(dt)` or async `_host?.RequestRedraw()`), Ravia skips `.ravia` `Render()` and Taffy relayout completely—running only dirty viewport passes and re-presenting the cached UI scene at 120 Hz with **0 B GC**.
- **0% Idle CPU:** When `WantsAnimationTick` is `false` and no redraw is pending, the frame loop sleeps completely until OS input or `RequestRedraw()` wakes it.

## Lifecycle, VRAM Budget & Device Loss

- **Bounded Offscreen VRAM Budget:** Offscreen color + depth attachments are tracked against `WindowOptions.MaxViewportBytes` (default `64 MiB` on desktop, `32 MiB` on mobile). Exceeding the cap returns `RaviaStatus.BudgetExceeded` without crashing the host.
- **Background Purge (`AppLifecycleState.Background` / `MemoryPressureLevel.Critical`):** Mobile and desktop hosts automatically purge offscreen viewport textures to `0 B` in the background and re-allocate cleanly on foreground resume.
- **Android / Device-Loss Recovery (`OnGpuDeviceLost`):** When a mobile surface suspends or the GPU device resets, Ravia invokes `OnGpuDeviceLost()` and increments `ctx.DeviceEpoch` so viewports drop stale `GpuPipelineHandle` / `GpuBufferHandle` values and recreate them lazily on the next render.

## Next Steps

- [Events, focus & keyboard](/components/events-and-focus/)
- [Mobile hosts (iOS & Android)](/fundamentals/mobile-hosts/)
- [`IGpuViewport`](/api/ravia/igpuviewport/) and [`GpuViewportRenderContext`](/api/ravia/gpuviewportrendercontext/) API Reference
