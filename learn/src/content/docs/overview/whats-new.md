---
title: "What's New & Roadmap"
description: "Summary of shipped Ravia UI milestones through M3a and upcoming media, map, and web milestones."
---

Ravia UI is developed in verified, NativeAOT-tested vertical milestones. Every feature documented in **Ravia UI Learn** is shipped and verified by `make ci` (`>= 90%` line coverage) and `make aot-check`.

## Shipped Milestones

### Release `0.1.0-alpha.2` — Horizontal `<Virtualize>`, Subsampled `<Image>` Ceilings, HeightClass & Transitive Native Packaging (`G1`–`G8`)
- **Horizontal `<Virtualize Orientation="Horizontal">` (`G1`):** New `Orientation` enum (`Vertical`/`Horizontal`), horizontal spacer & wrapper emission, `GapColumn` & `ScrollStateTable.CompensateOffsetX` scroll-anchor compensation, and type-qualified enum literal support (`ScrollDirection.*`, `Orientation.*`) at `0 B` steady-state GC.
- **Responsive Height Class (`G3`):** Added `WindowHeightClass` (`Compact < 600 pt` / `Standard >= 600 pt`) to `ViewportInfo` (invalidating `BreakpointEpoch` bit `7` only when crossing `600 pt`) plus zero-GC computed `LayoutBox.SizeClass` & `LayoutBox.HeightClass`.
- **Subsampled `<Image>` / `<SvgImage>` Ceilings & Adaptive Shelf Atlas (`G4`):** Added `DecodeWidth`, `DecodeHeight`, and `MaxDecodeEdge` physical-pixel decode ceilings backed by `ravia_image_decode_fit`, `ImageDecodeConstraint`, Apple `CGImageSource` ±1 px clamping, PNG RGBA8 buffer reuse, and an adaptive `BucketedAtlasAllocator` shelf atlas starting at `1024×1024` (`4 MiB`) and growing in place to `2048×2048` (`16 MiB`) only on demand.
- **`ravia preview` Custom Themes & Local Tool Polish (`G5`–`G6`):** Compiler emits `[assembly: RaviaThemeTokensAttribute]`, `ravia preview` auto-discovers project `RaviaThemeTokens` (with `--theme-type` override), and `tools/verify-nuget-feed.sh` isolates `DOTNET_CLI_HOME` and gates cold `dotnet tool restore && dotnet tool run ravia -- --version`.
- **Transitive Class-Library Native Packaging & Single-Theme Smoke Check (`G2`, `G7`, `G8`):** Automatic macOS NativeAOT `-Wl,-rpath,@executable_path`, `Ravia.Rust` Android `<EmbeddedNativeLibrary>` for class libraries, recursive multi-hop multi-TFM iOS `.xcframework` propagation, `XA4301` duplicate `libravia_native.so` elimination, and single-theme (`enableThemeToggleKey: false`) `RaviaApp.SmokeCheck` support.

### Milestone 6c.2a — Multi-RID NuGet Packaging (`0.1.0-alpha.1`), Mobile Hot Reload Polish & Tier-1/2/3 Authoring Guides
- **26-Package Multi-RID NuGet Ecosystem (`0.1.0-alpha.1`):** Shipped `Ravia.Native.osx-arm64` (dynamic `.dylib` + NativeAOT static `.a`), `Ravia.Native.ios` (dual-slice static `ravia_native.xcframework` for `ios-arm64` + `iossimulator-arm64`), and `Ravia.Native.android-arm64` (`arm64-v8a/libravia_native.so` with `SONAME` & `>= 16 KB` ELF alignment), wired through a TFM-grouped `Ravia.App` metapackage, TFM-scoped `Ravia.Testing` (`0 B` macOS native download on mobile restores), standalone `Ravia.Cli` tool bundling, `tools/pack-nuget.sh`, and isolated local-feed E2E verification (`tools/verify-nuget-feed.sh`).
- **Mobile Hot Reload Polish (iOS Simulator & Android Emulator):** Non-blocking `BeginInvokeOnMainThread` wakeups on iOS, `IsDirty || HasActiveAnimations` + captured-`CancellationToken` shutdown/background guards on iOS & Android (`0.0%` idle CPU during backgrounded or surface-detached Hot Reload), iOS `Debug` `UseInterpreter=true` when `UseMonoRuntime=true` (CoreCLR iOS Hot Reload works out of the box), and `RaviaHotReloadRegistry.UpdateCount` / `HotReloadApplied` + `ComponentHost.HotReloadGeneration`.
- **Tier-1 / Tier-2 / Tier-3 Authoring Guides:** Published end-to-end compile-checked Learn guides under [Authoring Libraries & Plugins](/authoring/) covering portable `.ravia` component libraries, custom `<Canvas>`/`<GpuViewport>`/`<NativeHost>` controls, and federated C#/Swift/Kotlin/Rust native plugins.

### Milestone 5b.2 — 2D Virtualized Sticky-Header `<DataGrid>` & Automatic FLIP `transition-layout` Motion
- **Automatic FLIP Layout Motion (`transition-layout`):** Lazy-allocated zero-GC [`FlipLayoutTable`](/api/ravia/fliplayouttable/) composes inverted post-layout GPU translates on Frame `N` itself (0-frame flicker, `0` extra `taffy` relayouts via `LayoutCache::try_reuse`, `0` Rust/ABI changes) with scroll-offset immunity, `OverlayPortal` & drag-ghost isolation, nested FLIP deduplication, memoized-child rebasing, spring default (`duration-*`/`ease-*`/`ease-spring` honored), clean settle-frame snapping restoration, and compile-time loop-key warning `RAV037`.
- **2D Virtualized Sticky-Header `<DataGrid>` (`Ravia.Controls`):** Pure-C# `O(visible rows × visible cols)` grid with dedicated `RowHeaderWidth` sticky gutter, sticky column headers, corner cell, drag/`Shift+Click`/header/keyboard range selection, zero-GC [`IDataGridCellTextProvider`](/api/ravia.controls/idatagridcelltextprovider/) + `Cmd/Ctrl+C` TSV clipboard copy (`IShortcutHandler` beating macOS `mainMenu`), demand-driven edge auto-scroll (`ScrollStateTable.SetAutoScrollVelocity`, `0.0%` idle CPU), right-click `OnContextMenu`, `DoubleTap` drag-slop hardening, and horizontally scrollable compact phone `<AdaptiveScaffold>` bottom bars.

### Milestone 4b.3 — Navigation Leave Guards, Nested Shell Drill-Ins, Context Menus & Mobile Autofill
- **Navigation Leave Guards (`ICanDeactivate` & `@implements`):** Compile-time `@implements <Interface>` directive in `Ravia.Compiler` and `Ravia.LanguageServer`, zero-GC `ICanDeactivate` (`CanDeactivateNow` + `CanDeactivateAsync`) blocking iOS swipe-back synchronously when dirty, descendant `RegisterLeaveGuard`, multi-entry range guards for `TryPopToRootAsync` / `ResetTo`, and re-entrancy/staleness protection.
- **Nested Shell Drill-Ins & Deep-Link Parent Fallback:** `RouteOptions(ParentPath, BranchId)` with `Map`-time placeholder/cycle validation and URL-encoded parent fallback transitions, `ShellNavigationController`, `<ShellNavHost>` (`IsActive` + `InteractionSuppressionScope` isolation), and `<AdaptiveScaffold ShellController OnBeforeSelect>` with a `0 B` GC sync fast path when clean.
- **Right-Click `OnContextMenu` & Pointer-Anchored Menus:** `UiEventKind.ContextMenu`, generated `AcceptsContextMenu(int)`, macOS right-click + `Ctrl+Click` support, `OverlayPlacement.ViewportPoint` 2-axis cursor auto-flip & clamping (`0` ABI struct changes), `<Menu AnchorX AnchorY OnDismiss OnExitComplete>`, and `IOverlayService.ShowContextMenuAsync(items, x, y)`.
- **Mobile `<TextInput Autofill>` Hints:** 11-value `AutofillContentType` enum (`OneTimeCode`, `Email`, `Password`, `NewPassword`, `Username`, `Phone`, `Name`, `PostalCode`, `StreetAddress`, `Url`, `None`) with compile-time validation, shared `MobileAutofillMapping`, iOS `UITextContentType` + `ReloadInputViews()`, and Android API 26+ `AutofillManager.Cancel()` + `SetAutofillHints`.

### Milestone 4a.1 — Reactive App Core, Responsive Engine & Compiler DX
- **Zero-GC Reactive Core:** Thread-safe [`RaviaObservable`](/api/ravia/raviaobservable/) (`Lock`-guarded deferred compaction), `RaviaComponent.Observe(ref slot, next)` & `INotifyPropertyChanged` bridge, `<CascadingValue>` / `[CascadingParameter]` (zero-boxing generic slot stacks with selective memoization & `Name`-scoped providers), and zero-closure [`RaviaCallback<T>`](/api/ravia/raviacallback-t/).
- **Responsive & Container-Adaptive Engine:** Standard Tailwind width breakpoints (`sm: 640`, `md: 768`, `lg: 1024`, `xl: 1280`) + Material `WindowSizeClass` (`600`/`840`) in auto-cascaded [`ViewportInfo`](/api/ravia/viewportinfo/) with `BreakpointEpoch` selective memoization, `InputModality` tracking (`Pointer` ↔ `Touch`), `StyleFlags.DisplayNone` (`hidden`/`flex`/`block`) short-circuited across Rust Taffy/wgpu and all C# traversals, and gated `<LayoutBox Context="bounds">`.
- **Compiler DX & LSP:** Multi-ternary `Class="..."`, dynamic `Style="@expr"` (`StyleOverride` + `Style`) + fluent `StyleOverride.With*` builders, two-way `@bind-Value` / `@bind-<Prop>` (`RAV027`), single-argument captured-key lambdas (`() => Method(arg)` / `Member.Method(arg)`, zero `<>c__DisplayClass`, `RAV028`), statement-boundary `#line` PDB mapping, and full `Ravia.LanguageServer` projection & completions.

### Milestone 3a — `<GpuViewport>` / `IGpuViewport` Offscreen `wgpu` Texture & Custom WGSL Render-Pass Foundation
- **`<GpuViewport>` primitive unlocked (`RAV005` removed for `<GpuViewport>`):** Container control supporting both self-closing usage and direct `.ravia` HUD overlays composited zero-copy inside Ravia's single-pass UI scene (with rounded-corner SDF clipping, deferred anti-aliased borders, `FlipY` & `PremultipliedAlpha`, and `AccessibilityRole.Group` preserving HUD children for VoiceOver/TalkBack).
- **Zero-GC custom WGSL API (`IGpuViewport` & `GpuViewportRenderContext`):** Build fullscreen or vertex/index mesh pipelines (`Depth24Plus` + `DepthMode.AlwaysNoWrite` / `LessWrite`), update persistent GPU buffers, push 0-GC inline dynamic uniforms (`SetUniform<T>`), and handle Android/surface device loss cleanly via `OnGpuDeviceLost()` + `DeviceEpoch`.
- **120 Hz `CachedViewportRedraw` fast path & `OnPointerMove`:** Zero-lag layout sizing on `FullRender`, cached-UI redraw (0 `.ravia` `Render()`, 0 Taffy relayout, 0 B GC) for animated or async viewports, `0%` idle CPU when paused, and `UiEventKind.PointerMove` (`InteractionFlags.PointerMove | PointerCapture`) with mobile drag passthrough past the 8 pt scroll slop.
- **Bounded VRAM & lifecycle hygiene:** Strict `MaxViewportBytes` VRAM budget (`64 MiB` desktop / `32 MiB` mobile), automatic background/memory-pressure purge to `0 B`, and unified `GpuViewportManager` lifecycle across macOS, iOS, and Android hosts.
- **Sample:** `samples/Ravia.Samples.M3a` (interactive procedural WGSL shader viewport with `.ravia` HUD controls + NativeAOT `--smoke-check`).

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
Primitives reserved for upcoming milestones (`<Video>`, `<MapView>`, `<MapMarker>`, `<NativeHost>`) currently emit compiler diagnostic **`RAV005`** until implemented.
:::

- **Milestone 3b — Zero-Copy `<Video>` & `<NativeHost>` DRM:** Hardware-decoded video textures imported into `<GpuViewport>` and platform `<NativeHost>` escape hatch for DRM-protected media.
- **Milestone 3c — Embedded `<MapView>` & `<MapMarker>`:** MapLibre GPU tile rendering composited directly inside Ravia's single-pass scene with `.ravia` marker overlays.
- **Milestone 3d — Phase-2 Web Adapters:** Optional `Ravia.Web` / `Ravia.WebGpu` browser targets.
