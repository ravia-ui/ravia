---
title: "Video & NativeHost"
description: "Composite zero-copy hardware NV12/P010 YUV video directly in Ravia's single-pass GPU pipeline with HDR10 tone-mapping, plus transparent <NativeHost> underlays for DRM playback."
---

`<Video>` composites semi-planar YUV (`NV12` 8-bit and `P010` 10-bit HDR10/HLG) directly in Ravia's single-pass GPU renderer with **zero extra RGBA VRAM** and **0 bytes of GC allocation per steady-state frame**. When `DrmProtected="true"` is set—or whenever you mount `<NativeHost Host="@_surface" />` directly—Ravia automatically switches to **sibling OS underlay mode** with anti-aliased transparent hole-punching so `.ravia` controls float crisply on top of FairPlay / Widevine L1 / PlayReady protected surfaces.

## Quick Example (`<Video>` + `.ravia` Overlay Controls)

[!code-razor[VideoExample.ravia](../../../../../snippets/Ravia.Learn.Snippets/VideoExample.ravia)]

[!code-csharp[VideoExample.ravia.cs](../../../../../snippets/Ravia.Learn.Snippets/VideoExample.ravia.cs)]

## Enabling `Ravia.Video` in Your Host

Video decoders live in the optional **`Ravia.Video`** package (single-targeted `net11.0`, zero reflection, NativeAOT-ready) so non-video apps avoid linking AVFoundation or Android media bindings and stay under the `35 MiB` memory budget.

- **Desktop (macOS arm64):** pass `VideoPlayerFactory: RaviaVideo.CreateDefaultFactory` and optional `MaxVideoBytes` (default `64 MiB`) on `WindowOptions`.
- **iOS (`IosRaviaAppDelegate`):** override `VideoPlayerFactory => RaviaVideo.CreateDefaultFactory` (`DefaultMobileVideoBytes = 32 MiB`).
- **Android (`AndroidRaviaActivity`):** override `VideoPlayerFactory => () => AndroidRaviaVideo.CreateDefaultFactory(this)` (`DefaultMobileVideoBytes = 32 MiB`). If you use `<NativeHost>` or `<Video DrmProtected="true">` on Android, also override `EnableNativeHostUnderlay => true`.

## `<Video>` Markup & Attributes

`<Video>` is a container primitive supporting both self-closing usage and direct `.ravia` overlay children.

| Attribute | Type | Default | Description |
|---|---|---|---|
| `Source` | `string?` | `null` | Local file path, HTTP(S) URL, or deterministic offline pattern (`synthetic://nv12`, `synthetic://p010`). |
| `Controller` | `IVideoController?` | `null` | Optional `VideoController` handle for imperative `Seek(seconds)` and live telemetry (`PositionSeconds`, `DurationSeconds`, `Progress`). |
| `Playing` | `bool` | `false` | When `true`, advances playback on vsync using zero-relayout `CachedVideoRedraw`; when `false`, sleeps at `0.0%` idle CPU. |
| `Muted` | `bool` | `false` | Mutes audio output. |
| `Loop` | `bool` | `false` | Loops seamlessly upon reaching end of stream. |
| `Volume` | `float` | `1.0` | Linear audio gain in `[0, 1]`. |
| `PlaybackRate` | `float` | `1.0` | Playback speed multiplier (`> 0`). |
| `DrmProtected` | `bool` | `false` | Automatically switches the video slot to `<NativeHost>` underlay mode (`AVPlayerLayer` on Apple, secure `SurfaceView` on Android). |
| `OnStateChanged` | Method (`in UiEvent e`) | — | Fires on playback state transitions (`e.MediaState`). |
| `OnTimeUpdated` | Method (`in UiEvent e`) | — | Throttled `4 Hz` playback timestamp update (`e.MediaPositionSeconds`, `e.MediaDurationSeconds`). |
| `OnEnded` | Method | — | Fires when a non-looping stream completes. |
| `OnError` | Method (`in UiEvent e`) | — | Tag-scoped to `UiEventKind.VideoError` (`e.MediaErrorCode`). |
| `Class` | `string` | — | Supports `aspect-auto`, `aspect-square`, `aspect-video`, `aspect-4/3`, `aspect-9/16`, `object-contain`, `object-cover`, `object-fill`, `object-none`, rounded corners, and borders. |

## Single-Pass YUV, HDR10 & Zero-Copy Import

- **Apple (macOS & iOS arm64):** `AVPlayer` + `AVPlayerItemVideoOutput` decodes hardware `CVPixelBuffer` frames imported zero-copy through `CVMetalTextureCache` (`wgpu_hal::metal::Device::texture_from_raw`). Color matrix (`BT.601`/`BT.709`/`BT.2020`), range (`Limited`/`Full`), and transfer function (`SDR`, `PQ` HDR10, `HLG`) are auto-detected from CoreVideo attachments, with ACES filmic tone-mapping for HDR content.
- **Android:** Clear video streams direct-buffer `YUV_420_888` planes with `0 B` managed GC per frame; `DrmProtected="true"` binds `MediaPlayer` directly to a hardware-protected `SurfaceView` (`SetSecure(true)`).
- **120 Hz Zero-Relayout Playback:** Video frame updates use a dedicated `CachedVideoRedraw` fast path—skipping `.ravia` `Render()` and Taffy relayout completely until UI state changes.

## `<NativeHost>` Underlay Escape Hatch

Use `<NativeHost Host="@_surface" />` whenever an OS surface (DRM video, native camera preview, or platform SDK view) must remain OS-owned:

- **Underlay-Only Model:** Native surfaces are mounted in a dedicated sibling container *behind* Ravia's swapchain while Ravia punches an anti-aliased transparent hole (`alpha = 0`) at exact Flexbox coordinates and dynamically enables transparent swapchain compositing (`PostMultiplied` on Apple Metal, `PreMultiplied` on Android Vulkan).
- **Zero Frame-1 Flash:** `FrameLoopController` runs layout, synchronizes underlay bounds, and activates transparent swapchain mode *before* submitting the first GPU frame.
- **Android `<ScrollView>` Guardrail:** Because Android `SurfaceView` underlays are composited by SurfaceFlinger independently of the Vulkan frame queue, avoid placing `<NativeHost>` or `<Video DrmProtected="true">` inside fast-scrolling `<ScrollView>` lists on Android (use non-DRM `<Video>` inside scrolling feeds for tear-free 120 Hz scrolling).

## Next Steps

- [GpuViewport & Custom WGSL](/components/controls/gpu-viewport/)
- [Mobile hosts (iOS & Android)](/fundamentals/mobile-hosts/)
- [Zero-GC authoring guide](/fundamentals/zero-gc-guide/)
