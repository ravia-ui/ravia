# Ravia UI — Flutter-Parity & Multi-Agent Parallel Roadmap Proposal (`M6d`–`M9`)

| | |
|---|---|
| **Status** | **Approved Architecture & Multi-Agent Plan** (`2026-12-14`, synced with [`roadmap.md`](roadmap.md) `v1.15` — promotes **`M12` Production Web** to the next parallel `Lanes A–E` milestone [Waves `5A`–`5D`], moves **`M9` Windows & Linux** into a separate dedicated-machine track, and keeps **`M10` Lane F** independent) |
| **Goal** | Reach **Flutter-equivalent production app-development capabilities across all platforms** using Ravia's `.ravia` Razor ergonomics, C# 15 NativeAOT, `~35–48 MiB` RAM footprint, `0 B` steady-state GC, and `0.0%` idle CPU |
| **Execution Constraint** | Designed for **concurrent multi-agent sessions on a single Apple Silicon Mac** (macOS + iOS + Android + Web fully buildable & browser-testable locally through `M12`; Windows & Linux desktop hosts isolated on a separate `M9` track for dedicated Windows/Linux machines) |
| **Lane Trackers & Prompts** | [`lanes/README.md`](lanes/README.md) · [`Lane A`](lanes/lane-a-engine-typography-graphics.md) · [`Lane B`](lanes/lane-b-compiler-l10n-web.md) · [`Lane C`](lanes/lane-c-controls-richtext-scroll.md) · [`Lane D`](lanes/lane-d-hosts-bridges-plugins.md) · [`Lane E`](lanes/lane-e-cli-packaging-devtools.md) |

---

## 1. Strategic Summary & Locked Architectural Choices

1. **Monorepo First (`src/Ravia.*`):** All official opt-in controls, media engines, and OS/commercial plugin wrappers live inside this repository for unified CI and synchronized NuGet releases (`0.1.0-alpha.*` → `1.0.0`). Every opt-in feature registers explicitly through `RaviaAppBuilder` / `IRaviaPlugin` so unused packages trim to **`0 B`** under `PublishAot=true`. We only split external repositories later if CI/pack times outgrow monorepo ergonomics.
2. **Immediate Stabilization of Shipped Controls (`M6d`):** Before expanding platform targets, fix broken edge cases in already-shipped controls—specifically mobile multiline `<TextArea>` (`UITextView` / multiline `EditText`), mobile `<RichTextEditor>` soft-keyboard/IME attachment, `<TextInput>`/`<TextArea>` Undo/Redo + >2 KB clipboard paste + UAX #29 extended grapheme cursor movement, and Android local `INotifications` + macOS `IHaptics`.
3. **Global Typography, `l10n`, `.ravia` Generics & Web Prioritized Early (`M7`):** Pull **lazy `0 B` dirty-RAM OS system-font fallback** (CJK/Arabic/Hebrew/Indic without bundling multi-MB fonts), **RTL/BiDi layout & text shaping**, **compile-time `.arb`/`.l10n.json` CLDR pluralization**, and **`@typeparam T` generic `.ravia` components** directly into `M7` alongside macOS multi-window polish and Phase-2 **`Ravia.Web` / `Ravia.WebGpu`**—100% testable on macOS, iOS Simulator/device, Android Emulator/device, and desktop browsers.
4. **Reuse Battle-Tested Native/Rust/.NET SDKs Behind Thin `Ravia.*` Adapters (`M8`):** Never re-implement underlying OS/commercial stacks from scratch when official native SDKs or MIT/Apache-2.0 crates already exist (standalone `Microsoft.Maui.Essentials`, Apple `StoreKit 2` + Google `billing-ktx` v7, APNs + `firebase-messaging`, `LAContext` + Android API 28+ `BiometricPrompt`, OS `WKWebView` / `android.webkit.WebView` over `<NativeHost>`, `AVPlayer`/`ExoPlayer` or Rust audio, `thorvg`/`velato` Lottie, and NativeAOT `Sentry`).
5. **Separate Hardware-Gated Track for Windows & Linux Desktop Hosts (`M9`):** Treat `Win32`+`D3D12` and `Wayland`/`X11`+`Vulkan` desktop hosts as a separate track to be checked out and developed directly on dedicated Windows and Linux machines. Keeping `M7`–`M12` strictly behind `INativeWindowBackend` and `Ravia.Bridge` guarantees all `.ravia` apps and `Ravia.Controls` light up on Windows and Linux without app-code changes.
6. **Finish Production Web Locally on macOS (`M12`, Waves `5A`–`5D`):** Because macOS ships native Metal-backed WebGPU browsers, `wasm32-unknown-unknown`, and `.NET 11` Browser WASM tooling, complete full production Web parity (`Ravia.Web` Semantic HTML + `Ravia.WebGpu` canvas + `Ravia.Controls` + media/maps/bridges + `--web` templates + `ravia package web` + live Chromium/Playwright E2E + NuGet packaging) right here across `Lanes A–E` before moving to Windows/Linux hardware.

---

## 2. Milestone Roadmap (`M6d` → `M12` + Separate `M9` / `M10` Tracks)

```mermaid
flowchart LR
    M6["M6 + M6d: pt_app Parity and Shipped Control/IME Stabilization"] --> M7["M7: Global Fonts, BiDi, CLDR l10n, @typeparam Generics, Multi-Window and Web Foundation"]
    M7 --> M8["M8: Controls v2, Slivers, Audio/Camera, Commercial Bridges and ravia CLI Bundler"]
    M8 --> M11["M11: Expo-Grade DX (Zero-Platforms CNG, @page Typed Router, NativeModule Gen, Image ThumbHash)"]
    M11 --> M12["M12: Production Web (Ravia.Web + Ravia.WebGpu, Parity, Packaging and Browser E2E)"]
    M11 -.-> M9["Separate Track — M9: Windows (Win32/D3D12) and Linux (Wayland/Vulkan) on Dedicated Machines"]
```

### `M6d` — Shipped Control, Mobile IME & Notification Stabilization · S–M
*(Runs in parallel across **Lanes C, D, E** right after `0.1.0-alpha.3` commits on `main`, alongside or immediately following `M6c.2b.2`–`3` `pt_app` close-out.)*

- **Mobile Multiline & Rich-Text IME (`Lane D` — `D1`):**
  - Switch `IosTextInputOverlay` to mount/pool a multi-line `UITextView` when `NativeTextInputOverlaySpec.IsMultiline == true` (preserving `Return` newline insertion) while keeping `UITextField` for single-line inputs/autofill.
  - Fix `AndroidTextInputOverlay` (`SetSingleLine(false)`, `InputType.ClassText | InputType.TextFlagMultiLine`, top-start gravity, newline `Enter` behavior) when `IsMultiline == true`.
  - Integrate `RichTextEditor` (`Ravia.RichText`) with an active IME input session so tapping `RichTextEditor` on iOS and Android opens the virtual keyboard, streams composition/commits, and respects `SafeAreaInsets.KeyboardBottom`.
  - Implement Android local notifications in `INotifications` (`NotificationManager` + notification channels + Android 13 `POST_NOTIFICATIONS` permission) and macOS trackpad `NSHapticFeedbackManager` in `IHaptics`.
- **Desktop/Core Text Editing & Fault Isolation (`Lane C` — `C1`):**
  - Add bounded zero-GC **Undo/Redo (`Cmd/Ctrl+Z`, `Cmd/Ctrl+Shift+Z` / `Ctrl+Y`)** history ring to `TextInputBuffer` (`<TextInput>` & `<TextArea>`).
  - Remove the 2 KB `stackalloc` paste ceiling in `InteractionController.TextInput.cs` using pooled/unmanaged UTF-8 clipboard reads up to buffer capacity.
  - Upgrade caret movement, `Backspace`/`Delete`, and word jumps (`Alt/Ctrl+Arrow`) from raw `Rune` scalar stepping to **UAX #29 Extended Grapheme Clusters** (preserving ZWJ emoji and combining marks) and Unicode word boundaries.
  - Ship `<ErrorBoundary>` (`ChildContent` + `ErrorContent` `RenderFragment<Exception>` + `Recover()`) isolating component render/lifecycle exceptions without crashing the host frame loop.
- **App Icons, Native Launch Splash & Deterministic Golden Font (`Lane E` — `E1`):**
  - Add `<RaviaIcon>` & `<RaviaSplashScreen>` MSBuild asset generation (rasterizing a single project SVG + background color via `resvg` into iOS Asset Catalogs + `LaunchScreen.storyboard`, Android adaptive icons + Android 12 `SplashScreen` theme, and macOS `.icns`, fixing the missing `LaunchScreen.storyboard` in `Ravia.Templates`).
  - Bundle a deterministic open-source UI test font inside `Ravia.Testing` (`RaviaTestHost`) so golden PNG tests render identically across macOS and Linux/Windows CI runners.

**Done when:** Multiline `<TextArea>` and `<RichTextEditor>` type, wrap, and insert newlines cleanly via soft keyboards on iOS Simulator and Android Emulator; `<TextInput>` Undo/Redo, >64 KB paste, and ZWJ emoji cursor stepping pass `0 B` steady-state GC tests; `<ErrorBoundary>` recovers faults cleanly; Android local notifications fire; and `dotnet new ravia` generates valid iOS/Android/macOS icons and splash screens out of the box.

---

### `M7` — Global Typography, RTL/BiDi, Compile-Time `l10n`, `.ravia` Generics, Multi-Window & Phase-2 Web · L

- **`M7a` — Lazy OS System-Font Fallback & Unicode BiDi/RTL (`Lane A` — `A1`, `A2`):**
  - **Lazy Per-Codepoint OS Font Fallback (`A1`):** Keep startup font loading at `0 B` dirty RAM, and query OS font fallback lazily only when a missing glyph codepoint is encountered—CoreText `CTFontCreateForString` on macOS/iOS and NDK `ASystemFontIterator` / `AMatchingFont` on Android (API 29+)—memory-mapping resolved system font files read-only into `fontdb` so CJK, Arabic, Hebrew, Cyrillic, Devanagari, and Thai render natively without bundling multi-MB `<RaviaFont>` files.
  - **Unicode BiDi & RTL Layout (`A2`):** Replace the LTR-only line stepper in `atlas_rich.rs` with full UAX #9 bidirectional paragraph/span reordering (`unicode-bidi`), mixed LTR/RTL selection & split/visual caret navigation, `Direction` (`Ltr` / `Rtl` / `Auto`) cascading context, RTL Flexbox row mirroring, and RTL `NavHost` swipe-back mirroring.
- **`M7b` — Compile-Time CLDR `l10n` & Generic `.ravia` Compiler DX (`Lane B` — `B1`, `B2`):**
  - **`.arb` / `.l10n.json` Source Generator (`B1`):** Compile localization catalogs + CLDR plural (`zero`/`one`/`two`/`few`/`many`/`other`) and `select` rules into strongly-typed, zero-reflection C# methods formatting UTF-8 directly into `FrameArena` via `ArenaInterpolatedStringHandler` (`0 B` GC); change `Ravia.App.targets` desktop default from `<InvariantGlobalization>true</InvariantGlobalization>` to locale-preserving ICU (`false`, overridable for size-constrained ASCII apps).
  - **Generic `.ravia` Components & Directives (`B2`):** Add `@typeparam T` (with `where` constraints and parameter type inference), `@ref` component reference capture, `@inherits` base-class directive, `@bind:after` / `@bind:event`, multi-argument zero-GC `KeyedEventTable` tuples, logical RTL Tailwind tokens (`ps-*`/`pe-*`, `ms-*`/`me-*`, `start-*`/`end-*`, `text-start`/`text-end`, `rounded-s-*`/`e-*`), and per-side border widths (`border-t-*`, `border-r-*`, `border-b-*`, `border-l-*`).
- **`M7c` — Desktop Multi-Window, Window Chrome & OS File-Drop (`Lane D` — `D2a`):**
  - Replace `MacOsWindowBackend`'s single-window static singleton with multi-window `IWindowManager` (shared font/image caches, independent per-window `FrameArena` & `DpiScale`), `WindowOptions` min/max constraints, programmatic fullscreen/maximize/minimize/position/close-guard hooks (`ICanDeactivate`), inset custom titlebar mode (`fullSizeContentView`), and Finder-to-Ravia OS file drag-and-drop (`NSDraggingDestination`).
- **`M7d` — Phase-2 Web (`Ravia.Web` Semantic HTML + `Ravia.WebGpu` Canvas) (`Lane B` — `B3`):**
  - Target-neutral `.ravia` compiler emission targeting **`Ravia.Web`** (`net11.0-browser` Blazor WASM + `[JSImport]`, zero `IJSRuntime` in app code, semantic HTML + Tailwind CSS, HTML5 `<video>`, `MapLibre GL JS`) for SEO/content/CRUD apps, plus **`Ravia.WebGpu`** (`ravia_native` WASM + WebGPU `<canvas>`) for studio/canvas editors, paired with browser bridges (Web Push VAPID, `beforeunload` wired to `ICanDeactivate`, `history.replaceState`, `BroadcastChannel`, file download, `window.print()`).

**Done when:** Shared `.ravia` apps render unbundled CJK + Arabic/Hebrew RTL paragraphs with compiled pluralized `l10n` at `0 B` steady-state GC across macOS, iOS, and Android; library authors build generic `<Picker TItem>` components in pure `.ravia` markup; desktop apps spawn multiple windows and accept OS dropped files; and the same `.ravia` views compile and run in the browser on `Ravia.Web` (semantic HTML) and `Ravia.WebGpu`.

---

### `M8` — Flutter Production Ecosystem: Controls v2, Slivers, Rich Graphics/Media, Commercial Bridges & `ravia` CLI · L

- **`M8a` — Sliver Multi-Section Scroll & `Ravia.Controls` v2 (`Lane C` — `C2`, `C3`):**
  - **Unified Multi-Section Virtualized Scroll (`C2`):** Flutter `CustomScrollView`/Sliver equivalent supporting collapsing hero app bars, sticky section headers (`position: sticky`), and mixed virtualized 1D lists + 2D grids (`<VirtualizeGrid>`) inside one continuous scroll physics container.
  - **Complete Standard Control Suite (`C2`, `C3`):** `Tabs`/`TabBar`/`TabView`, `RadioGroup`/`RadioButton`, `RangeSlider`, `TimePicker`/`DateTimePicker`/`DateRangePicker`, `Autocomplete`/`ComboBox`/`SearchBar` (async typeahead + virtualized popup), multi-select virtualized `<Select>`, `Chip`/`FilterChip`/`TagInput`, `ColorPicker`, `Accordion`/`Expander`, virtualized `TreeView`, modal `NavigationDrawer`, cascading nested `<Menu>` submenus, draggable `<SplitView>` dividers, `ReorderableList`, `SwipeableRow`/`Dismissible`, `<InteractiveViewer>` (clamped 2D pan/pinch-zoom), and `<DataGrid>` interactive column resize/reorder, sorting, variable row heights, and inline cell editing.
- **`M8b` — Vector `<Canvas>` Paths, Animated Images & Lottie (`Lane A` — `A3`):**
  - Arbitrary filled/stroked Bezier `CanvasPath` (`MoveTo`/`LineTo`/`QuadTo`/`CubicTo`/`ArcTo` + SVG path data), gradient brushes, blend modes, and `DrawText` on `<Canvas>`; Animated GIF / Animated WebP / APNG + AVIF/HEIC image decoding; build-time `ASTC`/`BC7` compressed GPU asset support; and opt-in `Ravia.Lottie` vector animation playback (`thorvg` / `velato`).
- **`M8c` — Reuse-Backed Commercial Bridges, `Audio`, `Camera` Capture, `a11y` v2 & State Restoration (`Lane D` — `D2b`, `D3`):**
  - **Thin `Maui.Essentials` + macOS/Web Bridges (`D2b`):** `ILauncher`, `IPreferences`, `IConnectivity`, `IAppInfo`/`IDeviceInfo`, `IPermissions`, `IGeolocation`, `ISensors`, `IWakelock`, and `IBiometrics` (`LAContext` Face ID/Touch ID, Android API 28+ `BiometricPrompt`, WebAuthn), plus `IAccessibilityAnnouncer` live announcements, `Heading`/`Link`/`Table`/`Dialog` roles, 2D arrow/D-pad spatial `FocusScope`, and Android API 34 continuous predictive-back animation.
  - **Media & Commercial Store Packages (`D3`):** `Ravia.Audio` (UI SFX, streaming playback, lock-screen `MPNowPlayingInfoCenter`/`MediaSession`, microphone capture), `Ravia.Camera` still photo capture + video recording + real multi-lens enumeration, `Ravia.Billing` (Apple `StoreKit 2` Swift `.xcframework` + Google Play Billing `billing-ktx` v7 `.aar` + MSBuild Android `.aar` auto-build parity with `Ravia.AppleNativeBuild.targets`), `Ravia.PushNotifications` (APNs + `firebase-messaging` + Web Push), `Ravia.WebView` (OS `WKWebView` / Android `WebView` over `<NativeHost>` for 3-D Secure checkout & legacy SSO), `IBackgroundTasks` (`BGTaskScheduler`/`WorkManager`), NativeAOT `Sentry` crash-reporting integration guide/hook, Add-to-App `RaviaView` brownfield embedding (`UIView`/`Android.Views.View`/`NSView`), and mobile OS process-death **`IRestorationState`** (restoring navigation stacks, scroll offsets, and form drafts).
- **`M8d` — `ravia` CLI (`doctor`, `run --watch`, `package`) & DevTools Profilers (`Lane E` — `E2`, `E3`):**
  - **`ravia doctor` & `ravia package` (`E2`):** Environment health checker (.NET 11 workloads, Xcode, Android SDK/NDK/JDK/Vulkan AVD, `adb`/`iproxy`, Rust/`uniffi`) and macOS NativeAOT `.app` bundle + `.icns` + `Info.plist` + entitlements + `codesign` + `notarytool` + `.dmg`/`.pkg` packager.
  - **`ravia run --watch`, On-Device Debug HUD & DevTools Profilers (`E3`):** 1-command build + deploy + port-forward + stateful Hot Reload across macOS, iOS Simulator/USB, Android Emulator/USB, and Web; **`#if DEBUG` On-Device Mobile Dev Menu Gesture (3-finger long-press / shake) & Live `0 B GC · FPS · MiB` Perf Pill** (`ArenaOverlayCheckpoint`, `0 B` in Release); **`learn/llms.txt` & `llms-full.txt` generation in `make docs`**; Rider & VS Code panels for **Frame-Phase & Memoization-Miss Profiling**, **Live GPU VRAM Atlas Breakdown**, **Debug HTTP Network Inspector**, and `ravia analyze-size`; plus `XCUITest`/`UiAutomator` native OS permission-dialog tap helpers in `ravia devices`.

**Done when:** Commercial consumer & enterprise apps (`pt_app`, `Spotgide`, `gastro-support`) build, hot-reload via `ravia run --watch`, monetize/authenticate/notify via first-party `Ravia.*` packages, survive mobile background process eviction with state restored, and package into signed macOS `.app`/`.dmg`, iOS `.ipa`, Android `.aab`, and Web bundles.

---

### `M9` — Hardware-Gated Windows & Linux Desktop Hosts · L
*(Scheduled once dedicated Windows and Linux test machines are available.)*

- **`M9a` — Windows Desktop Host (`win-x64`, `win-arm64`):**
  - Thin Win32 `HWND` `INativeWindowBackend` + `wgpu` `Direct3D 12` swapchain (multi-window, per-monitor `WM_DPICHANGED`, custom titlebar hit-testing, Explorer OLE file-drop), TSF/`IMM32` IME, DirectWrite `IDWriteFontFallback` lazy font fallback, Windows UI Automation (`UIA`) accessibility, Media Foundation DXGI zero-copy `<Video>`, `WebView2` `<WebView>` host, Windows Hello `IBiometrics`, Win32 `Ravia.Bridge` (COM dialogs, Credential Manager, Jump Lists/tray/menu), `ravia package` `.msix`/Velopack bundler, and Visual Studio 2022/2026 `.ravia` LSP + Live Inspector extension.
- **`M9b` — Linux Desktop Host (`linux-x64`, `linux-arm64`) & Secondary x64 RIDs:**
  - Thin Wayland (`xdg-shell`) / X11 `INativeWindowBackend` + `wgpu` `Vulkan` swapchain, IBus/Fcitx IME, Fontconfig lazy system-font fallback, `AT-SPI` accessibility, `VA-API`/DMA-BUF `<Video>`, `WebKitGTK` `<WebView>`, XDG Desktop Portals `Ravia.Bridge` (DBus file chooser, Secret Service, notifications, `StatusNotifierItem` tray), `ravia package` `.desktop` + `AppImage`/Flatpak bundler, plus `Ravia.Native.android-x64` (x86_64 Android CI emulators) and `Ravia.Native.osx-x64` RIDs.

**Done when:** Shared `.ravia` applications build, pass `make ci` + `make aot-check` (`< 45 MiB` idle, `0 B` steady-state GC, `0.0%` idle CPU), and package cleanly across all **6 targets: macOS, Windows, Linux, iOS, Android, and Web**.

---

### `M11` — Expo-Grade App, Router & Native Plugin DX (`Lanes A–E`, [`milestones/m11.md`](milestones/m11.md)) · L

- **`M11a` — Compile-Time `@page` Typed Router & `Routes.*` (`Lane B` — `B4`, runnable alongside `M8` Wave 3B Part 3):**
  - `@page "/notes/{NoteId:int}"`, `[SupplyParameterFromQuery]`, and `[RouteOptions(ParentPath, BranchId)]` in `.ravia` compiled into a zero-reflection `IRouteModule` (`ISpanParsable<T>` zero-boxing route binding + Constructor/`[Inject]` DI), strongly-typed `Routes.*` navigation builders, `RAV061` literal link validation, and LSP completion.
- **`M11b` — Zero-`Platforms/` CNG Entrypoints & MSBuild Config Plugins (`Lane E` + `Ravia.App` — `E4a`):**
  - Single `App.cs` (`RaviaAppBuilder`) bootstrapper + `obj/`-generated Desktop/Web/iOS/Android heads (`Platforms/` becomes optional eject-only), MSBuild `Info.plist` & `AndroidManifest.xml` synthesis from `<RaviaPermission>` / `<RaviaDeepLink>`, plugin `buildTransitive` permission contributors + `RAV060` missing-`UsageDescription` compile diagnostic, and clean `Platforms/`-free `dotnet new ravia`.
- **`M11c` — `Ravia.WebView` v1.1 `"use dom"` Bundle Scheme (`ravia-asset://`), Typed `JsonTypeInfo<T>` RPC & `UseUniversalLinks()` (`Lane D` — `D4a`):**
  - `WKURLSchemeHandler` (`ravia-asset://{PackageId}/...`) & `WebViewAssetLoader` (`https://appassets.ravia.local/{PackageId}/...`) serving multi-file `<RaviaAsset>` web components into `AllowedBridgeOrigins`, zero-reflection `PostJson<T>` / `TryReadJson<T>` (`JsonTypeInfo<T>`) helpers, `D3a` cookie/ephemeral & macOS cold-load follow-ups, plus 1-line `builder.UseUniversalLinks()` (`IDeepLinkService` → `ShellNavigationController.NavigateDeepLinkAsync`).
- **`M11d` — Zero-GC `<Image ThumbHash="..." BlurHash="..." TransitionMs="180">` (`Lane A` — `A4`):**
  - `stackalloc` 32×32 RGBA `ThumbHash`/`BlurHash` shelf-atlas placeholder upload (< 50 µs, `0 B` GC, `0` `ElementNode` ABI growth) + `AnimationPool` GPU cross-fade on async load completion.
- **`M11e` — `[RaviaNativeModule]` Swift/Kotlin Bridge Generator & SwiftUI/Compose `NativeViewAdapter<TProps>` (`Lane B` + `Lane D` — `B5`, `D4b`):**
  - Roslyn `[RaviaNativeModule]` C#↔Swift/Kotlin marshaling generator + `ravia plugin codegen` Swift `protocol`/`@_cdecl` & Kotlin `@JvmStatic` stubs (zero hand-written `unsafe` C-ABI/JNI boilerplate in `dotnet new raviaplugin`), plus typed SwiftUI (`UIHostingController`) & Jetpack Compose (`ComposeView`) `NativeViewAdapter<TProps>` helpers over `NativeHostLayer.InteractiveOverlay`.
- **`M11f` — `ravia add <feature>`, Mobile `ravia package ios|android`, `.well-known` Generator & Wi-Fi QR Pairing (`Lane E` — `E4b`):**
  - 1-command `ravia add <feature>`, signed `.ipa` / `.aab` CLI bundlers, `ravia routes --well-known` (`apple-app-site-association` + `assetlinks.json`), and interactive `ravia run --watch` hotkeys + LAN QR pairing for physical mobile devices.
- **`M11g` — Opt-In NativeAOT `Ravia.Sqlite` & Shared App-Group Storage (`Lane D` — `D4c`):**
  - `IsAotCompatible=true` `Ravia.Sqlite` (`e_sqlite3` + compile-time row mapper + `IRaviaObservable` table invalidation for `Observe(...)`) + `IAppDirectories.GetSharedContainerPath(groupId)` for iOS `WidgetKit` / Live Activities & Android `Glance` extensions.

**Done when:** `dotnet new ravia` scaffolds a `Platforms/`-free app with `@page` typed routes, `<RaviaPermission>`/`<RaviaDeepLink>` manifest synthesis, `ThumbHash` cross-fading `<Image>`s, typed `ravia-asset://` `<WebView>` widgets, zero-`unsafe` `[RaviaNativeModule]` plugins, and 1-command `ravia add` + `ravia package macos|ios|android` builds—passing `make ci`, `make aot-check`, and `make docs` at `0 B` steady-state GC.

---

### `M12` — Production Web (`Ravia.Web` + `Ravia.WebGpu` Parity, CLI & Browser E2E, `Lanes A–E`, [`milestones/m12.md`](milestones/m12.md)) · L

- **`M12a` — `Ravia.WebGpu` Production Engine (`Lane A` — `A5a`, `A5b`, `src/Ravia.WebGpu/`):**
  - Real `OffscreenCanvas` OS-shaped glyph & color-emoji WebGPU shelf atlas (`binding(2)`/`binding(6)`), `<Image>`/`<SvgImage>`/`<Icon>`/`ThumbHash` `createImageBitmap` texture upload (`binding(4)`/`group(1)` + LRU), full `WebGpuFlexLayout`/`WebGpuInstanceEmitter` parity, 2D `<Canvas>` vector draw-list, full scroll/drag/pinch/keyboard + hidden `<input>`/`<textarea>` IME overlay, cursors, `device.lost` recovery & background VRAM purge.
- **`M12b` — `Ravia.Compiler` Web CSS Emitter & `Ravia.Web` Full DOM Parity (`Lane B` — `B6a`, `B6b`, `src/Ravia.Compiler/`, `src/Ravia.Web/Rendering/`):**
  - Zero-Node compile-time tree-shaken `ravia-generated.css` (all Tailwind tokens, `sm:`–`xl:`, `@theme`, `/opacity`, `bg-[#...]`, RTL logical, `grid-cols-*`, gradients, transitions, `<RaviaFont>` `@font-face`), `asset://{PackageId}/...` static web assets, `<Link>`/`<NavLink>` SPA History interception, `ResizeObserver` `ViewportInfo`/`BreakpointEpoch`, `matchMedia` `AccessibilityPreferences`/`SystemColorScheme`, Top-Layer/CSS Anchor popovers/dialogs, `<RichText>`/`<SelectionArea>`, DOM `<Virtualize>`, and full event delegation.
- **`M12c` — `Ravia.Controls`, `Ravia.Navigation`, `Ravia.RichText` & `Ravia.A2Ui` Web Parity (`Lane C` — `C5a`, `C5b`):**
  - Semantic HTML/ARIA + keyboard parity across `Ravia.Controls` v1+v2 (`<DataGrid>`, `<SliverScrollView>`, `<Tabs>`, `<AdaptiveScaffold>`, `<SplitView>`, pickers/forms/menus), `NavigationController`/`ShellNavigationController` + `ICanDeactivate` synced to `BrowserHistoryBridge`, `<RichTextEditor>` & `<A2UiSurface>` Web parity, and unified interactive `samples/Ravia.Samples.M12.Web/` showcase.
- **`M12d` — Full `Ravia.Bridge` Browser Parity & Opt-In Web Media/Map Adapters (`Lane D` — `D5a`, `D5b`, `src/Ravia.Web/Bridges/`):**
  - Full `[JSImport]` `Ravia.Bridge` browser adapters (`IWebAuthenticator`, WebAuthn `IBiometrics`, `IFileDialog`, `IShare`, `IGeolocation`, `IPreferences`/`ISecureStore`/`IRestorationState`, `IConnectivity`, `IWakelock`, `INotifications`, `IDeepLinkService`, `IAppDirectories`) + opt-in HTML5 `<Video>`/`MediaSession`, `Ravia.MapLibre` (`maplibre-gl` matching `M5c.3`), `Ravia.Audio` Web Audio, and `Ravia.Camera` `getUserMedia`/`BarcodeDetector`.
- **`M12e` — `--web` Templates, `ravia add web|webgpu`, `ravia package web`, Live Browser E2E & NuGet (`Lane E` — `E5a`, `E5b`):**
  - `dotnet new ravia --web`, `ravia add web` & `ravia add webgpu`, `ravia run -t web --watch`, `ravia package web` (trimmed WASM dist + Brotli/Gzip + PWA manifest/SW + `COOP`/`COEP` + `analyze-size --web`), live Playwright/Chromium browser E2E (`make verify-web`), `Ravia.Web` + `Ravia.WebGpu` NuGet packaging (`31 → 33+`), and production Web Learn guides.

**Done when:** Shared `.ravia` apps scaffolded via `dotnet new ravia --web` (or `ravia add web|webgpu`) pass live Chromium/Playwright E2E on both `Ravia.Web` and `Ravia.WebGpu` at `0 B` steady-state GC and `0.0%` idle CPU, package cleanly with `ravia package web`, and ship `Ravia.Web*` in `make pack` & `make verify-nuget`.

---

## 3. Single-Mac Multi-Agent Execution Protocol (5 Swimlanes)

To run **2–3 autonomous agents simultaneously across `Lanes A–E` on one Mac** without corrupting build outputs, triggering merge conflicts, or tripping memory-sensitive NativeAOT gates *(note: opt-in **Lane F** / `M10` `Ravia.Three` is completely independent and driven by a separate model—treat Lane F as a non-blocker and exclude it when planning parallel `Lanes A–E` waves)*:

### A. Directory Ownership Matrix (Zero Code Overlap)

| Lane | Tracker & Prompts | Owned Paths (Read/Write) | Read-Only / Off-Limits |
| :--- | :--- | :--- | :--- |
| **Lane A** | [`lane-a-engine-typography-graphics.md`](lanes/lane-a-engine-typography-graphics.md) | `native/ravia_native/`, `src/Ravia.Gpu/`, `src/Ravia/Canvas/`, `src/Ravia.WebGpu/` *(for `M12` Waves `5A`–`5B`)* | `Ravia.Compiler`, `Ravia.Web`, `Ravia.Controls`, `Ravia.Host*`, `Ravia.Cli` |
| **Lane B** | [`lane-b-compiler-l10n-web.md`](lanes/lane-b-compiler-l10n-web.md) | `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.Localization*`, `src/Ravia.Web/Rendering/`, `src/Ravia.Web/RaviaWebHost.cs`, `src/Ravia.Web/wwwroot/ravia-web.*` | `native/ravia_native/`, `Ravia.WebGpu`, `Ravia.Web/Bridges/`, `Ravia.Controls`, `Ravia.Host*`, `Ravia.Cli` |
| **Lane C** | [`lane-c-controls-richtext-scroll.md`](lanes/lane-c-controls-richtext-scroll.md) | `src/Ravia.Controls/`, `src/Ravia.RichText/`, `src/Ravia.Navigation/`, `src/Ravia.A2Ui/`, `src/Ravia/Controls/`, `src/Ravia/Interaction/` | `native/ravia_native/`, `Ravia.Compiler`, `Ravia.Web*`, `Ravia.Host*`, `Ravia.Cli` |
| **Lane D** | [`lane-d-hosts-bridges-plugins.md`](lanes/lane-d-hosts-bridges-plugins.md) | `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Web/Bridges/`, `src/Ravia.Web/wwwroot/ravia-bridges.js`, Web media/map adapters, `src/Ravia.{Camera,Video,Audio,Billing,PushNotifications,WebView,Sqlite}*/` | `native/ravia_native/`, `Ravia.Compiler`, `Ravia.WebGpu`, `Ravia.Web/Rendering/`, `Ravia.Controls`, `Ravia.Cli` |
| **Lane E** | [`lane-e-cli-packaging-devtools.md`](lanes/lane-e-cli-packaging-devtools.md) | `src/Ravia.Cli/`, `src/Ravia.App/`, `src/Ravia.Diagnostics/`, `src/Ravia.Testing/`, `templates/`, `tools/rider-plugin/`, `tools/vscode-extension/`, Web Playwright E2E harness | `native/ravia_native/`, `Ravia.Compiler`, `Ravia.Controls`, `Ravia.Host*`, `Ravia.Web*` |

*(Shared core ABI files `src/Ravia/Arena/ElementNode.cs`, `src/Ravia/Primitives/Style.cs`, and `RaviaUi.slnx` are updated **only** during short pre-wave sync commits on `main` or by Lane A when explicitly designated.)*

### B. Mandatory Multi-Model Planning & Code Review Ritual (Every Slice)

Every slice across Lanes A–E must follow Ravia's two-stage **cross-model verification ritual** (preventing single-model blind spots on `0 B` GC, NativeAOT trimming, Hot Reload, and C#↔Rust ABI invariants):

1. **Stage 1 — Pre-Code Planning (`plan-critique-loop` + Cross-Model `plan-critic` + `implementation-readiness-check`):**
   - Load `.agents/skills/plan-critique-loop/SKILL.md` and draft `doc/plans/lane-<x>-<slice>-<slug>.plan.md`.
   - Run the read-only `plan-critic` pass on a **different model** than the drafting coordinator (e.g., if the session runs on `gemini-4-carbon-high`, spawn the fresh-context read-only `plan-critic` swarm worker on `gemini-4-neon-high`, or vice versa) and save `doc/plans/lane-<x>-<slice>-<slug>.review.md` verbatim.
   - Present path options to the user, lock `Closed decisions`, run `.agents/skills/implementation-readiness-check/SKILL.md` to confirm **GO**, and **stop until the user says implement**.
2. **Stage 2 — Post-Code Multi-Model Convergence (`fresh-context-review-loop` + `spec-auditor`):**
   - After implementing and passing lane-scoped tests, load `.agents/skills/fresh-context-review-loop/SKILL.md` and spawn **two parallel, fresh-context, read-only reviewers on distinct models** (`gemini-4-neon-high` for Lens A runtime/engine/`0 B` GC/`0%` idle CPU/ABI + `gemini-4-carbon-high` for Lens B compiler/Hot Reload/NativeAOT/modularity `<= 1,000` LOC, max 2 rounds, hot-file scoped in Round 2).
   - Run `spec-auditor` (via `.agents/skills/implement-review-fix/SKILL.md`) against the locked `.plan.md` `Closed decisions`.
   - *Single-Mac concurrency adaptation:* Inside an active parallel worktree, run lane-scoped `fmt-check` / `lint` / targeted `make test-lane` (`-nr:false`) or `cargo test` during review-fix iterations, reserving full-solution `make ci` + `make aot-check` + `make docs` (followed by `dotnet build-server shutdown`) for the **Serial Merge Gate** on `main` so concurrent worktrees never thrash CPU/RAM or leave orphaned MSBuild daemons.
3. **Stage 3 — Runnable `samples/` Interactive Showcase (Mandatory Definition of Done):**
   - Every slice must ship a live interactive showcase page/route (and `[RaviaPreview]` where applicable) inside a designated `samples/` project (`Ravia.Samples.M4b`, `Ravia.Samples.M2c*`, `Ravia.Samples.M3a`, etc.) so all newly implemented features can be launched and reviewed directly after merge.

### C. Wave-by-Wave Concurrency Schedule (Pick Any 2–3 Active Lanes Per Wave)

> **Pre-Wave-2 ABI Sync Checkpoint (15 min on `main` before launching Wave 2):** Lock `TextDirection` (`Ltr`/`Rtl`/`Auto`) and logical/per-side border fields (`border-t`/`r`/`b`/`l`, `ps`/`pe`, `ms`/`me`) in `Style.cs` / `NodeExt.cs` + `native/ravia_native/src/abi*.rs` once on `main` so `Lane A` (`A2` Rust BiDi/shader) and `Lane B` (`B2` C# `TailwindParser` + `@typeparam`) run 100% in parallel with zero `Style.cs` conflict.

| Wave | Milestone | Lane A (Rust/Text/2D) | Lane B (Compiler/`l10n`/Web) | Lane C (Controls/Scroll) | Lane D (Hosts/Bridges/Plugins) | Lane E (CLI/Icons/DevTools) |
| :--- | :---: | :--- | :--- | :--- | :--- | :--- |
| **Wave 1** | `M6d` + `M7` Start | **`A1`** Lazy OS Font Fallback (`CoreText` + Android NDK) | **`B1`** `.arb`/`.l10n.json` CLDR Plural Generator + ICU fix | **`C1`** `<TextInput>` Undo/Redo, >2 KB Paste, UAX #29 & `<ErrorBoundary>` | **`D1`** Mobile Multiline `<TextArea>` & `<RichTextEditor>` IME + Android `INotifications` | **`E1`** `<RaviaIcon>` / `<RaviaSplashScreen>` SVG Gen + CI Golden Font |
| **Wave 2** | `M7` Core + `M8` Prep | **`A2`** Unicode BiDi/RTL Shaping & Caret/Selection *(after `A1` + ABI sync)* | **`B2`** `@typeparam T` Generics, `@ref`/`@inherits`, RTL & Per-Side Border Tokens *(after ABI sync)* | **`C2`** Sliver Multi-Section Scroll + `Tabs`, `Radio`, `RangeSlider`, `TimePicker` | **`D2`** `Maui.Essentials` Bridges + `IBiometrics` + macOS Multi-Window/File-Drop + `a11y` v2 | **`E2`** `ravia doctor` + `ravia package` (macOS `.app`/`.dmg`/notarize) |
| **Wave 3a** | `M7d` HTML Web + `M8` Part 1 | **`A3a`** Bezier `CanvasPath`, Gradient Brushes & `DrawText` | **`B3a`** Phase-2 `Ravia.Web` (Semantic HTML + Tailwind + `MapLibre GL JS`) *(after `B2`)* | **`C3a`** Generic Pickers, Trees & Menus (`Autocomplete<T>`, multi-`Select`, `TreeView<T>`, nested `Menu`, `Chip`, `Accordion`, `Drawer`) *(after `B2`)* | **`D3a`** `Ravia.Audio`, `Ravia.Camera` Photo/Video Capture & `Ravia.WebView` (`<NativeHost>`) | **`E3a`** `ravia run --watch` Unified Mobile/Desktop Hot-Reload CLI |
| **Wave 3b** | `M7d` WebGPU + `M8` Part 2–3 + `M11a` Start | **`A3b`** Animated GIF/WebP/APNG, `ASTC`/`BC7` & `Ravia.Lottie` ✅ | **`B3b`** `Ravia.WebGpu` & Browser Bridges ✅, then **`B4` (`M11a`)** `@page` Typed Router & `Routes.*` *(Slot 3 alongside `D3b`/`D3c` + `E3b`)* | **`C3b`** Interactive Lists, Viewports & Grid v2 ✅ | **`D3b`** `Ravia.Billing` + `Ravia.PushNotifications` + Android `.aar` Auto-Build, then **`D3c`** `IRestorationState`, `IBackgroundTasks` & Add-to-App `RaviaView` | **`E3b`** IDE Frame/Memo-Miss/VRAM/HTTP Profilers, **On-Device `#if DEBUG` Dev Menu / `0 B GC` Perf Pill**, **`learn/llms.txt`**, `ravia analyze-size` & OS Dialog E2E |
| **Wave 4A–4D** | `M8` Close + `M11` Expo DX ✅ | **`A4` (`M11d`)** Zero-GC `<Image ThumbHash BlurHash TransitionMs>` ✅ | **`B5` (`M11e`)** `[RaviaNativeModule]` Swift/Kotlin Marshal & Stub Codegen ✅ | **`C4` (`M11a.2`)** `<Link>`/`<NavLink>` & `UseUniversalLinks()` ✅ | **`D3c`**, **`D4a`**, **`D4b`**, **`D4c` (`M11g`)** `Ravia.Sqlite` & Shared App-Group Storage ✅ | **`E4a` (`M11b`)** Zero-`Platforms/` CNG & **`E4b` (`M11f`)** `ravia add`/mobile `package`/QR ✅ |
| **Wave 5A** | `M12` Production Web — Foundations | **`A5a` (`M12a.1`)** `Ravia.WebGpu` Glyph/Emoji Atlas, Images & Layout/Shader Parity (`src/Ravia.WebGpu/`) | **`B6a` (`M12b.1`)** Compile-Time Tree-Shaken Web CSS (`ravia-generated.css`), `@theme`/`<RaviaFont>` & SPA `<Link>`/`<NavLink>` | — | **`D5a` (`M12d.1`)** Full `Ravia.Bridge` Browser Parity & Storage (`src/Ravia.Web/Bridges/`) | — |
| **Wave 5B** | `M12` Production Web — Interaction & Controls | **`A5b` (`M12a.2`)** `Ravia.WebGpu` 2D `<Canvas>`, Scroll/Pinch/IME Input, Cursors & `device.lost` Recovery | **`B6b` (`M12b.2`)** `Ravia.Web` Full DOM Parity (`ViewportInfo`, `AccessibilityPreferences`, Top-Layer, `<RichText>`, `<Virtualize>`, Events) | **`C5a` (`M12c.1`)** `Ravia.Controls` v1+v2 Semantic HTML/ARIA & `NavigationController` ↔ `BrowserHistoryBridge` Sync | — | — |
| **Wave 5C** | `M12` Production Web — Rich Media & CLI | — | — | **`C5b` (`M12c.2`)** `Ravia.RichText` & `Ravia.A2Ui` Web Parity + `samples/Ravia.Samples.M12.Web/` Showcase | **`D5b` (`M12d.2`)** Opt-In Web `<Video>`, `Ravia.MapLibre` (`maplibre-gl`), `Ravia.Audio` & `Ravia.Camera` Adapters | **`E5a` (`M12e.1`)** `dotnet new ravia --web`, `ravia add web\|webgpu`, `ravia run -t web --watch` & `ravia package web` |
| **Wave 5D** | `M12` Close-Out — Browser E2E & NuGet | — | — | — | — | **`E5b` (`M12e.2`)** Live Chromium/Playwright E2E (`make verify-web`), `Ravia.Web*` NuGet (`31 → 33+`) & Web Learn Guides |
| **Separate Track** | `M9` *(Dedicated Win/Linux Machines)* | DirectWrite & Fontconfig Fallback Hooks | Visual Studio 2022/2026 `.ravia` Extension | — | **`M9a`** Win32+D3D12 Host/Bridge + **`M9b`** Linux Wayland/Vulkan Host/Bridge | `.msix`/Velopack & `AppImage`/Flatpak `ravia package` Targets |

---

## 4. Repo Plumbing Helpers

To keep concurrent single-Mac development friction-free:

1. **`.gitignore`:** Ignores `.worktrees/`, `.nuget/`, and `.local/` (`a48fe2a`).
2. **`Makefile` Worktree & Scoped-Test Targets:**
   - `make worktree-add LANE=c BRANCH=lane/c-w1` → creates `.worktrees/lane-c` on branch `lane/c-w1` from `main`.
   - `make worktree-list` / `make worktree-remove LANE=c` → lists or removes `.worktrees/lane-c`.
   - `make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER=LaneCW1` → runs fast single-project tests (`-nr:false` so parallel worktrees do not leave idle `PPID=1` MSBuild worker nodes) without deleting `tests/*/TestResults` or rebuilding mobile/Rust targets across the whole solution.
3. **`doc/roadmap/roadmap.md` (`v1.15`), `milestones/m11.md`, `milestones/m12.md` & `known-issues-later.md`:** Synced with this `M6d`–`M12` + Separate `M9`/`M10` Tracks sequence and [`lanes/README.md`](lanes/README.md).
