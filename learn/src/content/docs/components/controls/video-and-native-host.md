---
title: "Video & NativeHost"
description: "Use the batteries-included <Video> control with aspect-fit framing, customizable <Controls Context=\"v\"> fragments, and zero-copy hardware NV12/P010 YUV compositing or <NativeHost> DRM underlays."
---

Ravia provides a **two-tier video API** built on single-pass semi-planar YUV (`NV12` 8-bit and `P010` 10-bit HDR10/HLG) compositing with **zero extra RGBA VRAM** and **0 bytes of GC allocation per steady-state frame**:

1. **`<Video>` (`Ravia.Video.Video`)** — Batteries-included built-in control. Start with `<Video Source="@src" Class="flex-1 w-full" />` for automatic controller lifecycle, exact aspect-ratio-locked framing in any layout, and a built-in transport bar (`Play`/`Pause`, `Mute`, `<VideoScrubber>`, time readout). Override `<Controls Context="v">` or `<Overlay Context="v">` with zero-GC `RenderFragment<VideoControlsContext>` slots whenever you want custom controls.
2. **`<VideoSurface>` (core compiler primitive)** — Raw GPU video surface with zero chrome, for completely custom video layouts and low-level event handling.

When `DrmProtected="true"` is set—or whenever you mount `<NativeHost Host="@_surface" />` directly—Ravia automatically switches to **sibling OS underlay mode** with anti-aliased transparent hole-punching so `.ravia` controls float crisply on top of FairPlay / Widevine L1 / PlayReady protected surfaces.

## Quick Example (`<Video>`, `<Controls Context="v">`, & `<VideoSurface>`)

[!code-razor[VideoExample.ravia](../../../../../snippets/Ravia.Learn.Snippets/VideoExample.ravia)]

[!code-csharp[VideoExample.ravia.cs](../../../../../snippets/Ravia.Learn.Snippets/VideoExample.ravia.cs)]

## Enabling `Ravia.Video` in Your Host

`<Video>` controls and portable abstractions live in **`Ravia.Video`** (single-targeted `net11.0`, zero reflection, NativeAOT-ready) so non-video apps stay under the `35 MiB` memory budget. Apple hardware AVFoundation decoding ships in the companion **`Ravia.Video.Apple`** adapter package (`ravia add video` installs both packages and wires platform-conditional registration automatically in single-project apps; in `--split` workspaces it adds `Ravia.Video.Apple` to Apple heads and prints head-wiring instructions):

- **Desktop (macOS arm64):** reference `Ravia.Video` and `Ravia.Video.Apple`, call `builder.UseAppleVideo()` (or `AppleRaviaVideo.RegisterAsDefaultPlatformFactory()` before `RaviaVideo.CreateDefaultFactory`), and pass `VideoPlayerFactory: RaviaVideo.CreateDefaultFactory` with optional `MaxVideoBytes` (default `64 MiB`) on `WindowOptions`.
- **iOS (`IosRaviaAppDelegate`):** reference `Ravia.Video` and `Ravia.Video.Apple`, call `builder.UseAppleVideo()` (or `AppleRaviaVideo.RegisterAsDefaultPlatformFactory()`), and override `VideoPlayerFactory => RaviaVideo.CreateDefaultFactory` (`DefaultMobileVideoBytes = 32 MiB`).
- **Desktop (Windows / Linux) & Headless Tests:** reference `Ravia.Video` and call `builder.UseVideo()` (`RaviaVideo.CreateDefaultFactory` provides deterministic synthetic NV12/P010 fallback when no platform decoder is registered).
- **Android** — In the Android head, import `Ravia.Host.Android` and call `builder.UseAndroidVideo()` in `ConfigureApp`. An activity can also override `VideoPlayerFactory => () => AndroidRaviaVideo.CreateDefaultFactory(this)`. The mobile video budget defaults to 32 MiB. For a native or DRM-protected underlay, call `builder.UseNativeHostUnderlay()` or override `EnableNativeHostUnderlay => true`.

On Android, the `Ravia.App` package brings in `Ravia.Host.Android`, which includes the Core and playback assemblies and depends on `Ravia.Video`. Existing package references and namespaces stay the same. The two support assemblies ship together in the host package.

When building the framework from source, a custom activity without playback can reference the `Ravia.Host.Android.Core` project alone. This path supplies the activity, embedded view and platform hooks. The M10 sample references the `Ravia.Video.Android` project alongside Core to inject a player factory. Use the original host project for the fluent Android builder extensions.

## Built-In `<Video>` Control Parameters

Add `@using Ravia.Video` to use `<Video>` and `<VideoScrubber>`.

| Parameter / Slot | Type | Default | Description |
|---|---|---|---|
| `Source` | `string?` | `null` | Local file path, HTTP(S) URL, or deterministic offline pattern (`synthetic://nv12`, `synthetic://p010`). |
| `Class` | `StyleOverride` (`Style`) | — | Compile-time Tailwind sizing/layout utilities applied losslessly to the outer stage box (e.g., `Class="flex-1 w-full"` or `Class="w-96 h-64"`). Interactive variants (`hover:`, `focus:`, `active:`) are rejected with `RAV025`. |
| `Controller` | `IVideoController?` | Auto-created | Optional `VideoController` for imperative `Play()`, `Pause()`, `TogglePlay()`, `SetMuted()`, `ToggleMute()`, `Seek(seconds)`, and live telemetry. |
| `AutoPlay` | `bool` | `true` | Initial uncontrolled playback state on mount and source change. |
| `Playing` / `OnPlayingChanged` | `bool?` / `Action<bool>?` | `null` | Optional controlled two-way playback binding (leave `null` for self-managed playback). |
| `Muted` / `OnMutedChanged` | `bool?` / `Action<bool>?` | `null` | Optional controlled two-way mute binding (leave `null` for self-managed mute). |
| `Loop` | `bool` | `true` | Loops seamlessly upon reaching end of stream. |
| `Volume` | `float` | `1.0` | Linear audio gain in `[0, 1]`. |
| `PlaybackRate` | `float` | `1.0` | Playback speed multiplier (`> 0`). |
| `DrmProtected` | `bool` | `false` | Switches to `<NativeHost>` OS underlay mode (`AVPlayerLayer` on Apple, secure `SurfaceView` on Android). |
| `ShowControls` | `bool` | `true` | Renders the default bottom transport bar when `<Controls>` is not provided. |
| `ShowHud` / `Title` | `bool` / `string?` | `true` / `null` | Renders the default top-left title + playback-state pill when `Title` is non-empty and `<Overlay>` is not provided. |
| `<Controls Context="v">` | `RenderFragment<VideoControlsContext>` | Default bar | Custom bottom controls slot receiving `v.Playing`, `v.Muted`, `v.Progress`, `v.PositionSeconds`, `v.DurationSeconds`, `v.Controller`, and zero-GC `UiCommand` actions `v.TogglePlay` / `v.ToggleMute`. |
| `<Overlay Context="v">` | `RenderFragment<VideoControlsContext>` | Default HUD | Custom overlay slot replacing the top-left HUD pill. |

## Custom Component Fragments & `Class` Overrides

Any custom `RaviaComponent` can declare Blazor-style zero-GC slots and compile-time Tailwind `Class="..."` support:

- **Implicit child content:** declare `[Parameter] public RenderFragment ChildContent { get; set; }` and render `@ChildContent` inside `.ravia` (or `ChildContent.Invoke(ref b)` in C#).
- **Named & typed slots:** declare `[Parameter] public RenderFragment Header { get; set; }` or `[Parameter] public RenderFragment<TContext> ItemTemplate { get; set; }` and invoke `<MyCard><Header>...</Header></MyCard>` or `<MyList><ItemTemplate Context="item">...</ItemTemplate></MyList>` (omitting `Context` defaults to `context`).
- **Component `Class="..."`:** declare `[Parameter] public StyleOverride Style { get; set; }` and call `Style.ApplyTo(ref rootStyle)` inside `Render`. Every Tailwind property, edge, corner, and reset (`p-0`, `rounded-none`, `w-auto`) merges with `0 B` GC and zero boxing.

## Low-Level `<VideoSurface>` Primitive Attributes

Use `<VideoSurface>` when building a completely custom video player component without `<Video>`'s aspect-fit frame or transport bar:

| Attribute | Type | Default | Description |
|---|---|---|---|
| `Source` | `string?` | `null` | Media file path, URI, or `synthetic://nv12` / `synthetic://p010`. |
| `Controller` | `IVideoController?` | `null` | Optional `VideoController` handle for imperative `Seek(seconds)` and live telemetry (`Play()`/`Pause()`/`SetMuted()` commands are handled by `<Video>`; `<VideoSurface>` keeps `Playing`/`Muted` purely declarative). |
| `Playing`, `Muted`, `Loop`, `DrmProtected` | `bool` | `false` | Direct low-level playback flags. |
| `Volume`, `PlaybackRate` | `float` | `1.0` | Linear gain and playback speed. |
| `OnStateChanged`, `OnTimeUpdated`, `OnEnded`, `OnError` | Method | — | Low-level `UiEvent` lifecycle handlers. |
| `Class` | `string` | — | Supports `aspect-*`, `object-contain`/`cover`/`fill`/`none`, rounded corners, and borders. |

## Single-Pass YUV, HDR10 & Zero-Copy Import

- **Apple (macOS & iOS arm64):** `AVPlayer` + `AVPlayerItemVideoOutput` decodes hardware `CVPixelBuffer` frames imported zero-copy through `CVMetalTextureCache` (`wgpu_hal::metal::Device::texture_from_raw`). Color matrix (`BT.601`/`BT.709`/`BT.2020`), range (`Limited`/`Full`), and transfer function (`SDR`, `PQ` HDR10, `HLG`) are auto-detected from CoreVideo attachments, with ACES filmic tone-mapping for HDR content.
- **Android:** Clear video streams direct-buffer `YUV_420_888` planes with `0 B` managed GC per frame. When a phone's decoder uses a vendor format (such as Qualcomm's compressed NV12), Ravia converts the frames on the GPU first; `DrmProtected="true"` binds `MediaPlayer` directly to a hardware-protected `SurfaceView` (`SetSecure(true)`).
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
