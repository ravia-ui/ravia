---
title: "What's New & Roadmap"
description: "Summary of shipped Ravia UI milestones through M2c and upcoming viewport/media milestones."
---

Ravia UI is developed in verified, NativeAOT-tested vertical milestones. Every feature documented in **Ravia UI Learn** is shipped and verified by `make ci` (`>= 90%` line coverage) and `make aot-check`.

## Shipped Milestones

### First-Class `.ravia` Extension & IDE Tooling (`Ravia.LanguageServer`, JetBrains Rider & VS Code)
- **Dedicated `.ravia` component extension:** Built on Razor markup syntax with paired `.ravia.cs` code-behind (`Ravia.Compiler` registers both `**/*.ravia` and `**/*.razor` for 100% backward compatibility) to avoid ASP.NET/HTML IDE analyzer conflicts.
- **Roslyn-backed LSP (`src/Ravia.LanguageServer`):** Live `RAV001`–`RAV021` + C# diagnostics with exact per-token spans, 1-click `RAV010` Tailwind typo quick-fixes, Tailwind/primitive/C# completion, hover tooltips, semantic highlighting, and Go-to-Definition into `.ravia.cs` and peer `.ravia` components.
- **Installable IDE packages:** Bundled JetBrains Rider plugin (`make build-rider-plugin`) and VS Code / Cursor VSIX extension (`make build-vscode-extension`) sharing `tools/grammar/ravia.tmLanguage.json`.

### Milestone 2c — Bare Mobile Hosts (`iOS` & `Android`), Hybrid `<TextInput>` Overlay, Safe-Area Insets, `IHaptics` & `Ravia.Bridge.MauiEssentials`
- **Cross-platform mobile primitives (`0 B` GC):** `IHaptics` (`HapticFeedbackKind`, `UnsupportedHaptics`, `InMemoryHaptics`) on `IRaviaBridge`; reactive [`SafeAreaInsets`](/api/ravia/safeareainsets/) (`Top`, `Right`, `Bottom`, `Left`, `KeyboardBottom`, `EffectiveBottom`) with `SafeAreaEpoch` memoization invalidation and non-swapchain-resize keyboard updates; additive Tailwind safe-area tokens (`pt-safe`, `pr-safe`, `pb-safe`, `pl-safe`, `p-safe`, `px-safe`, `py-safe`, `pb-keyboard` with `RAV010`/`RAV012`); `AppLifecycleState` / `MemoryPressureLevel` hooks (`Background`/`Critical` -> `TrimImageCache(aggressive: true)` + animation pause); `ScrollPhysicsProfile` (`AppleRubberBand` vs. `AndroidSplineFling`) + `TouchScrollGestureRecognizer` (`InteractionController.HandlePointerCancel`).
- **Single pooled native `<TextInput>` overlay:** Opt-in mobile `NativeTextInputOverlayCoordinator` + `INativeTextInputOverlayHost` suppressing GPU text/caret painting inside the single focused editable box, clipping against scroll/overlay occlusion, resolving Dark/Light palette text colors, and preventing focus-transfer blur races (`0` overlays allocated unfocused).
- **Rust mobile surfaces (`ravia_native`):** `CoreAnimationLayer` (`ios` Metal) and `AndroidNativeWindow` (`android` Vulkan) with `Bgra8Unorm` -> `Rgba8Unorm` format selection (`ElementNode == 256 B`, `Style == 212 B`), cross-checked via `make check-rust-mobile`.
- **Bare mobile hosts & `Ravia.Bridge.MauiEssentials` (unified in `RaviaUi.slnx`):** `Ravia.Host.iOS` (`UIView` + `CAMetalLayer` + `CADisplayLink` + `IosRaviaSceneDelegate` + pooled `UITextField` + on-demand `UIAccessibility`), `Ravia.Host.Android` (bare `Activity` + `SurfaceView`/`ANativeWindow` Vulkan lifecycle + `Choreographer` + pooled `EditText` + TalkBack `AccessibilityNodeProvider`), and standalone `<UseMauiEssentials>true</UseMauiEssentials>` bridge (strictly zero `Microsoft.Maui.Controls`).
- **Sample:** `samples/Ravia.Samples.M2c.Shared` + desktop `Ravia.Samples.M2c` (`< 35 MiB` NativeAOT idle gate) + mobile heads `Ravia.Samples.M2c.iOS` / `Ravia.Samples.M2c.Android`.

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

- **Milestone 3 — `<GpuViewport>` & Zero-Copy Media:** Embedded `<MapView>` (MapLibre) and zero-copy hardware `<Video>` textures composited inside the single-pass GPU scene.
