---
title: "What's New & Roadmap"
description: "Summary of shipped Ravia UI milestones through M2b and upcoming mobile/viewport milestones."
---

Ravia UI is developed in verified, NativeAOT-tested vertical milestones. Every feature documented in **Ravia UI Learn** is shipped and verified by `make ci` (`>= 90%` line coverage) and `make aot-check`.

## Shipped Milestones

### Milestone 2b — `Ravia.Bridge`, Native macOS OS Capabilities & On-Demand VoiceOver (`NSAccessibility`)
- **`Ravia.Bridge` contracts:** Zero-dependency, NativeAOT-safe interfaces (`IClipboard`, `IFileDialog`, `ISecureStore`, `IShare`, `INotifications`, `IMenuBar`, `ITrayIcon`), lazy `RaviaBridgeServices`, `InMemoryRaviaBridge` test doubles, and `RaviaComponent.Bridge` + `RunAsync` backed by `RaviaUiSynchronizationContext`.
- **Native macOS Cocoa `[LibraryImport]` adapters (`MacOsBridge.CreateDefault`):** `NSOpenPanel`/`NSSavePanel` (deferred top-level modal execution), Keychain Services `SecItem*` (lazy `Security.framework`, atomic upsert, unmanaged buffer zeroing), unified `NSPasteboard`, `NSSharingServicePicker`, `UNUserNotificationCenter` (with clean `RequiresAppBundle` guard when unbundled + arm64 `ObjCBlock` completion blocks), `NSApplication.mainMenu` (synthesized index-0 App menu + `Cmd+*` precedence), and strictly lazy `NSStatusItem` tray icons.
- **On-demand macOS VoiceOver (`NSAccessibility`):** Zero-GC `AccessibilityMetadataTable`, `AriaLabel` & `<Image Alt>` in `Ravia.Compiler`, clip/overlay/focus-trap-aware `AccessibilityTreeBuilder`, password redaction (`AXSecureTextField`), and lazy `RaviaAccessibilityElement` proxies (`0 B` GC and `0%` CPU when inactive).
- **Sample:** `samples/Ravia.Samples.M2b` (strict `< 35 MiB` NativeAOT idle gate).

### Milestone 2a.2 — Bounded `<Image>` Pipeline & macOS `NSTextInputClient` IME
- **`<Image>` primitive unlocked:** Supports local file paths, `ImageSource.FromBytes(cacheKey, bytes)`, and opt-in HTTP(S) URLs (`WindowOptions.ImageFetcherFactory = HttpImageFetcher.CreateDefault`) with a bounded `64 MiB` LRU `ImageDiskCache`.
- **Stateless native decoders:** Pure Rust (`png`, `zune-jpeg`, `image-webp`) plus Apple `CGImageSource` subsampled fast-path on macOS, producing zero-LOH straight-alpha `RGBA8` buffers.
- **2-tier bounded GPU cache:** Lazy `1×1 → 2048×2048` shelf atlas (`1 px` edge-replicated gutters) for `<= 256 px` tiles + standalone pool for `> 256 px` heroes, frame-pinned LRU eviction, `ImageFit` (`object-fill`/`cover`/`contain`/`none`), and `TrimImageCache(aggressive)`.
- **macOS `NSTextInputClient` IME:** Native dead keys (`Option+E`), press-and-hold accents (`replacementRange`), CJK candidate popups positioned at the caret, preedit + active sub-clause underlines, commit-only `OnInput`, and automatic password/read-only suppression.
- **Sample:** `samples/Ravia.Samples.M2a2`.

### Milestone 2a — Core Interactive Controls
- **`<ScrollView>`:** Vertical/horizontal/2D scrolling, macOS trackpad momentum & rubber-band overscroll physics, clip-aware hit-testing, and overlay scrollbars.
- **`<Virtualize>`:** Zero-GC windowing over `IReadOnlyList<T>` / `ReadOnlySpan<T>` with fixed or variable row heights (`LayoutBox` writeback), `Overscan`, and `ResetKey`.
- **`<TextInput>`:** Zero-GC UTF-8 editing buffer, caret & selection, double/triple-click selection, word navigation, horizontal scrolling, clipboard (`Cmd+C/V/X/A`), and password masking.
- **`<Popover>` & `<Tooltip>`:** Single-pass `OverlayPortal` z-ordering that escapes ancestor clips, smart viewport auto-flipping, outside-click dismissal, and keyboard focus trapping.
- **Sample:** `samples/Ravia.Samples.M2a`.

### Milestone 1a & 1b — `Ravia.Compiler`, Reactive Core & Hot Reload
- Full Roslyn `.razor` + `.razor.cs` code-behind compiler with compile-time Tailwind token validation (`RAV001`–`RAV020`), HTML-style bare text, inherited typography, `<Column>`, and `<Br />`/`<br />`.
- [`ComponentHost`](/api/ravia/componenthost/) subtree memoization, `@key` reconciliation, hit-testing, focus traversal, `UseSpring` physics, live Hot Reload (`[MetadataUpdateHandler]`), and `FluentFrameBuilder` / `FrameContainerScope`.
- **Sample:** `samples/Ravia.Samples.M1`.

### Milestone 0 — Walking Skeleton
- 4 MB ping-pong `FrameArena`, Rust `wgpu` + `Taffy` + glyph atlas staticlib (`libravia_native.a`), thin macOS `CAMetalLayer` host, `O(1)` GPU theme swaps, `0%` idle CPU, `< 35 MiB` NativeAOT idle footprint, and `--smoke-check`.
- **Sample:** `samples/Ravia.Samples.M0`.

## Upcoming Milestones (Not Yet Shipped)

:::note
Primitives reserved for upcoming milestones (`<Video>`, `<MapView>`, `<MapMarker>`, `<GpuViewport>`, `<NativeHost>`) currently emit compiler diagnostic **`RAV005`** until implemented.
:::

- **Milestone 2c — Mobile Hosts & `Maui.Essentials` Bridge:** Bare `net11.0-ios` (`CAMetalLayer` + native `UITextField` overlay) and `net11.0-android` (`SurfaceView` + `EditText` overlay) hosts, plus mobile `Ravia.Bridge` implementations backed by standalone `Maui.Essentials`.
- **Milestone 3 — `<GpuViewport>` & Zero-Copy Media:** Embedded `<MapView>` (MapLibre) and zero-copy hardware `<Video>` textures composited inside the single-pass GPU scene.
