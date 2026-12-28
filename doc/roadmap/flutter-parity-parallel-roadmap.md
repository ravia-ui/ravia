# Ravia UI — Flutter-Parity & Multi-Agent Parallel Roadmap Proposal (`M6d`–`M19`)

| | |
|---|---|
| **Status** | 2026-12-20 · [Roadmap v1.22](roadmap.md) · [Detailed designs](design/README.md) · M14 complete. Waves 8–12 cover M15–M19 after alpha.5. M9a/b and M10 run separately. |
| **Goal** | Reach **Flutter-equivalent production app-development capabilities across all platforms** using Ravia's `.ravia` Razor ergonomics, C# 15 NativeAOT, `~35–48 MiB` RAM footprint, `0 B` steady-state GC, and `0.0%` idle CPU |
| **Execution Constraint** | Designed for **concurrent multi-agent sessions on a single Apple Silicon Mac** (macOS + iOS + Android + Web fully buildable & browser-testable locally through `M14`; Windows & Linux desktop hosts isolated on a separate `M9` track for dedicated Windows/Linux machines) |
| **Lane Trackers & Prompts** | [`lanes/README.md`](lanes/README.md) · [`Lane A`](lanes/lane-a-engine-typography-graphics.md) · [`Lane B`](lanes/lane-b-compiler-l10n-web.md) · [`Lane C`](lanes/lane-c-controls-richtext-scroll.md) · [`Lane D`](lanes/lane-d-hosts-bridges-plugins.md) · [`Lane E`](lanes/lane-e-cli-packaging-devtools.md) · Separate-machine: [`Lane G` (Windows)](lanes/lane-g-windows-host.md) · [`Lane H` (Linux)](lanes/lane-h-linux-host.md) |

---

## 1. Strategic Summary & Locked Architectural Choices

1. **Monorepo First (`src/Ravia.*`):** All official opt-in controls, media engines, and OS/commercial plugin wrappers live inside this repository for unified CI and synchronized NuGet releases (`0.1.0-alpha.*` → `1.0.0`). Every opt-in feature registers explicitly through `RaviaAppBuilder` / `IRaviaPlugin` so unused packages trim to **`0 B`** under `PublishAot=true`. We only split external repositories later if CI/pack times outgrow monorepo ergonomics.
2. **Immediate Stabilization of Shipped Controls (`M6d`):** Before expanding platform targets, fix broken edge cases in already-shipped controls—specifically mobile multiline `<TextArea>` (`UITextView` / multiline `EditText`), mobile `<RichTextEditor>` soft-keyboard/IME attachment, `<TextInput>`/`<TextArea>` Undo/Redo + >2 KB clipboard paste + UAX #29 extended grapheme cursor movement, and Android local `INotifications` + macOS `IHaptics`.
3. **Global Typography, `l10n`, `.ravia` Generics & Web Prioritized Early (`M7`):** Pull **lazy `0 B` dirty-RAM OS system-font fallback** (CJK/Arabic/Hebrew/Indic without bundling multi-MB fonts), **RTL/BiDi layout & text shaping**, **compile-time `.arb`/`.l10n.json` CLDR pluralization**, and **`@typeparam T` generic `.ravia` components** directly into `M7` alongside macOS multi-window polish and Phase-2 **`Ravia.Web` / `Ravia.WebGpu`**—100% testable on macOS, iOS Simulator/device, Android Emulator/device, and desktop browsers.
4. **Reuse Battle-Tested Native/Rust/.NET SDKs Behind Thin `Ravia.*` Adapters (`M8`):** Never re-implement underlying OS/commercial stacks from scratch when official native SDKs or MIT/Apache-2.0 crates already exist (standalone `Microsoft.Maui.Essentials`, Apple `StoreKit 2` + Google `billing-ktx` v7, APNs + `firebase-messaging`, `LAContext` + Android API 28+ `BiometricPrompt`, OS `WKWebView` / `android.webkit.WebView` over `<NativeHost>`, `AVPlayer`/`ExoPlayer` or Rust audio, `thorvg`/`velato` Lottie, and NativeAOT `Sentry`).
5. [M9](milestones/m9.md) uses [reserved integration windows](lanes/README.md#m9-integration-windows) for shared A/D/E work. G and H own only their respective platform implementations. Verify portability with common fixtures on all four RIDs.
6. **Finish Production Web Locally on macOS (`M12`, Waves `5A`–`5D`):** Because macOS ships native Metal-backed WebGPU browsers, `wasm32-unknown-unknown`, and `.NET 11` Browser WASM tooling, complete full production Web parity (`Ravia.Web` Semantic HTML + `Ravia.WebGpu` canvas + `Ravia.Controls` + media/maps/bridges + `--web` templates + `ravia package web` + live Chromium/Playwright E2E + NuGet packaging) right here across `Lanes A–E` before moving to Windows/Linux hardware.

---

## 2. Milestone Roadmap (`M6d` → `M19` + Separate `M9a` / `M9b` / `M10` Tracks)

```mermaid
flowchart LR
    M6["M6 + M6d: pt_app Parity and Shipped Control/IME Stabilization"] --> M7["M7: Global Fonts, BiDi, CLDR l10n, @typeparam Generics, Multi-Window and Web Foundation"]
    M7 --> M8["M8: Controls v2, Slivers, Audio/Camera, Commercial Bridges and ravia CLI Bundler"]
    M8 --> M11["M11: Expo-Grade DX (Zero-Platforms CNG, @page Typed Router, NativeModule Gen, Image ThumbHash)"]
    M11 --> M12["M12: Production Web (Ravia.Web + Ravia.WebGpu, Parity, Packaging and Browser E2E)"]
    M12 --> M13["M13: GPU Visual FX, Liquid Glass, Ravia.Fx, 2.5D SDF Lighting and System Materials"]
    M13 --> M14["M14: Software rendering fallback (tiny-skia, macOS and headless)"]
    M14 --> Alpha5["v0.1.0-alpha.5"] --> M15["M15: Component-aware rendering and RaviaComponent"]
    M15 --> Sync["M9.0: Serial sync after E8b"]
    Sync --> Split["M9.1A ∥ M9.1D ∥ M9.1E"]
    Split --> Base["M9.1: Verified common base"]
    Base --> Review["Reassess M9c with D and E"]
    Review --> Start["M16.0 → Wave 9A"]
    Start --> Plugins["M9c.1 ∥ M9c.2"]
    Plugins --> Styles["Waves 9B → 9C → 9D"]
    Styles --> Registration["M9c.3: Registration and consumer proof"]
    Registration --> M16["Wave 9E → E9c: M16 close"]
    M16 --> M17["M17: Geometry and editing foundations"]
    M17 --> M18["M18: Drawing, visualization and property inspection"]
    M18 --> M19["M19: Professional workspaces and developer tools"]
    Base --> G["G-arm64: Windows host lead"]
    Base --> H["H-arm64: Linux host lead"]
    Base -. Windows x64 machine available .-> GX["G-x64: join Windows"]
    Base -. Linux x64 machine available .-> HX["H-x64: join Linux"]
    G --> Verify["M9d: Cross-machine verification"]
    H --> Verify
    GX --> Verify
    HX --> Verify
    Registration --> Verify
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

### `M9` — Platform isolation, native plugins and desktop hosts · L
After verified E8b run M9.0, then M9.1A ∥ M9.1D ∥ M9.1E and serial M9.1 integration. Release [G-arm64 and H-arm64](lanes/README.md#desktop-machine-queues) to lead both ports. G-x64 and H-x64 join the same OS queues as their hardware arrives. M9d needs all four native results. On the Mac review [architecture risks](design/README.md#m9-risk-checks) and record the [M9c decision](milestones/m9.md#m9c-reassessment) before M16.0. By default reserve M9c.1 ∥ M9c.2 between 9A and 9B, then M9c.3 between 9D and 9E. M9d gathers joint verification. See the [slice checklist](milestones/m9.md) and [architecture guides](design/README.md#m9).

- **`M9a` — Windows Desktop Host (`win-x64`, `win-arm64`) — [`Lane G`](lanes/lane-g-windows-host.md) (`G1`–`G5`, Windows ARM64 first, x64 later):**
  - Thin Win32 `HWND` `INativeWindowBackend` + `wgpu` `Direct3D 12` swapchain (multi-window, per-monitor `WM_DPICHANGED`, custom titlebar hit-testing, Explorer OLE file-drop, Windows 11 `DWMWA_SYSTEMBACKDROP_TYPE` Mica/Acrylic `<SystemMaterial>` & DXGI `Rgba16Float` HDR from `M13`), TSF/`IMM32` IME, DirectWrite `IDWriteFontFallback` lazy font fallback, Windows UI Automation (`UIA`) accessibility, Media Foundation DXGI zero-copy `<Video>`, `WebView2` `<WebView>` host, Windows Hello `IBiometrics`, Win32 `Ravia.Bridge` (COM dialogs, Credential Manager, Jump Lists/tray/menu), `ravia package` `.msix`/Velopack bundler, and Visual Studio 2022/2026 `.ravia` LSP + Live Inspector extension.
- **`M9b` — Linux Desktop Host (`linux-x64`, `linux-arm64`) & Secondary x64 RIDs — [`Lane H`](lanes/lane-h-linux-host.md) (`H1`–`H4`, Linux ARM64 first, x64 later):**
  - Thin Wayland (`xdg-shell`) / X11 `INativeWindowBackend` + `wgpu` `Vulkan` swapchain (including Wayland `ext-background-effect-v1` / compositor blur for `M13` `<SystemMaterial>`), IBus/Fcitx IME, Fontconfig lazy system-font fallback, `AT-SPI` accessibility, `VA-API`/DMA-BUF `<Video>`, `WebKitGTK` `<WebView>`, XDG Desktop Portals `Ravia.Bridge` (DBus file chooser, Secret Service, notifications, `StatusNotifierItem` tray), `ravia package` `.desktop` + `AppImage`/Flatpak bundler, plus `Ravia.Native.android-x64` (x86_64 Android CI emulators) and `Ravia.Native.osx-x64` RIDs.

For both M9 hosts, verify the [M14 startup policy](milestones/m14.md#startup-policy) in packaged builds: [`Lane G`](lanes/lane-g-windows-host.md) owns Windows (WARP, Win32 CPU bitmap presentation, diagnostics and `.msix`/Velopack packaging) and [`Lane H`](lanes/lane-h-linux-host.md) owns Linux (Lavapipe, Wayland/X11 CPU presentation, diagnostics and `AppImage`/Flatpak packaging).

**Done when:** Shared `.ravia` applications build, pass `make ci` + `make aot-check` (`< 45 MiB` GPU idle, separate CPU pixel budgets, `0 B` steady-state GC, `0.0%` idle CPU), and package cleanly across all **6 targets: macOS, Windows, Linux, iOS, Android, and Web**.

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

### `M13` — Advanced GPU Visual Effects, Liquid Glass, Procedural Shaders (`Ravia.Fx`), 2.5D SDF Lighting & System Materials (`Lanes A–E`, [`milestones/m13.md`](milestones/m13.md)) · L

- **`M13a` — Native & WebGPU WGSL Glass Refraction, Mesh Gradients, Procedural FX, 2.5D Light Pass, Compute & EDR (`Lane A` — `A6a`, `A6b`):**
  - Rounded-box SDF bezel refraction (`∇sd_rounded_box`), chromatic dispersion, fluted glass, Fresnel bevel speculars, and IGN/blue-noise grain inside `blur_kawase.wgsl` (`0` extra passes/VRAM); 2D Coons/bilinear Mesh Gradients, anti-banding Dither/Grain, Inner Shadows, and Shimmer/Border-Beam in `primitives.wgsl`; deterministic `(time, seed)` `rune-fx`-inspired procedural WGSL shaders (`fx_pass.rs`) & scoped 2.5D SDF sphere-traced light pass (`light_pass.rs`); `<GpuViewport>` WGSL Compute (`CreateComputePipeline`, `GpuBufferUsage.Storage`, `DispatchCompute`) & opt-in Apple Metal `Rgba16Float` EDR; plus full `Ravia.WebGpu` WGSL parity (`A6b`).
- **`M13b` — `.ravia` Visual-FX Tailwind Tokens, `<SystemMaterial>` Lowering, LSP & `Ravia.Web` CSS Fallbacks (`Lane B` — `B7a`):**
  - Compile-time Tailwind tokens (`backdrop-glass*`, `backdrop-fluted`, `shadow-inner*`, `bg-dither`, `bg-grain`, `animate-shimmer`, `ring-glow`) + `RAV069` diagnostics + LSP docs, `<SystemMaterial>` primitive lowering, and zero-Node progressive CSS fallbacks in `ravia-generated.css` on `Ravia.Web`.
- **`M13c` — Opt-In `Ravia.Fx` Declarative Controls & Scoped 2.5D `<LightScene>` (`Lane C` — `C6a`, `src/Ravia.Fx/`):**
  - Zero-GC opt-in `Ravia.Fx` library (`0 B` when unreferenced): typed blittable FX builders (*Liquid Metal*, *Aurora*, *Metaballs*, *Voronoi*, *Swirl*, *Waves*, *Halftone*, *Plastic*, *Neon Heat Glow* with exponential cooling, *Electric*, *Fire*, *Sparkles*, *Pulses*), `<FxFill>`, `<FxLayer>`, `<GlassCard>`, `<Shimmer>`, and scoped `<LightScene MaxOccluders="64" FollowPointer="true">` + `<LightSource>` (`0.0%` idle CPU when static/settled; auto-throttled on `ReducedMotion` / OS Low Power Mode), with `/fx-gallery` & `/light-lab` showcases in `samples/Ravia.Samples.M4b/`.
- **`M13d` — Desktop `<SystemMaterial>` Window Vibrancy (`NSGlassEffectView` / `NSVisualEffectView`), EDR Host & Low-Power Policy (`Lane D` — `D6a`):**
  - `WindowOptions.Material` & `<SystemMaterial>` (`Glass`, `Sidebar`, `Header`, `Popover`, `HudWindow`, `UnderWindowBackground`) wired to macOS `CATransaction` `_underlayLayer` + transparent `CAMetalLayer` + `hole_punch.wgsl` (macOS 26+ `NSGlassEffectView` with `NSVisualEffectView` fallback, headless/`ReducedTransparency` flat-tint fallback, opaque-fill idle bypass), Apple EDR headroom & `wantsExtendedDynamicRangeContent`, OS Low Power Mode signal, and cross-OS `INativeWindowBackend` hooks ready for `M9` Windows 11 Mica/Acrylic & Wayland blur.
- **`M13e` — `ravia add fx`, Multi-Frame Golden Strip Testing, Diagnostics FX Telemetry & NuGet/Docs (`Lane E` — `E6a`):**
  - `ravia add fx`, `RaviaTestHost` deterministic `(frameTime, seed)` multi-frame golden strip PNG assertions + `ReducedMotion`/`ReducedTransparency`/`0`-idle-tick checks, live FX/blur/light/compute telemetry in `Ravia.Diagnostics`, `Ravia.Fx` NuGet packaging, and Learn guide.

**Done when:** Core `Ravia` and opt-in `Ravia.Fx` (`ravia add fx`) deliver Liquid/Fluted Glass refraction, Mesh Gradients, Dither/Grain, Inner Shadows, Shimmer, `<SystemMaterial>` window vibrancy, `<GpuViewport>` Compute, Apple EDR, procedural WGSL shaders, and scoped 2.5D SDF `<LightScene>` lighting across macOS, iOS, Android, and Web (`Ravia.Web` CSS fallback + `Ravia.WebGpu` WGSL parity) with `0` `ElementNode` ABI growth, `0 B` steady-state GC, and `0.0%` idle CPU.

---

### `M14` — [Software rendering fallback](milestones/m14.md) · L

During M13, define each effect’s behavior when unavailable. After M13, land shared interfaces and fixtures before branching. The first wave proves that a form can be painted and presented without `wgpu`. Measure that prototype before expanding the 2D feature set. Leave the compiler, Web targets and independent 3D implementation unchanged.

**Done when** — A shared `.ravia` form launches, accepts input and redraws on macOS with GPU initialization disabled, and the same scene produces CPU screenshots headlessly. Automatic selection, forced modes, readable fallbacks and native failure reporting are verified without regressing GPU rendering, `0 B` steady-state managed allocation or idle behavior.

---

### `M15` — [Component-aware rendering and RaviaComponent](milestones/m15.md) · L

Start from the tagged alpha.5 baseline. Follow the [rendering contract](m15-component-authoring.plan.md) and [Wave 8 ownership rules](lanes/README.md#wave-8-ownership). Keep the existing signature throughout 8A–8C. The serial integrator owns the breaking migration and final consumer rebuild. No changes to the alpha.5 release.

### M16 — Global styling and runtime appearance · L

⬜ [Steps and ownership](milestones/m16.md) · [design](m16-global-styling.plan.md) · [critique](m16-global-styling.review.md) · Wave 9 · **Design System Playground**

M16.0 → A9a ∥ B9a ∥ C9a → M9c.1 ∥ M9c.2 → A9b ∥ B9b ∥ D9a → B9c ∥ C9b ∥ E9a → A9c ∥ B9d ∥ C9c → M9c.3 → B9e ∥ D9b ∥ E9b → E9c.

**Done when** — Switch Default, Glass and Compact without remounting. Light, dark and system preference remain independent. A local px-5 changes only horizontal padding, including on a packaged control.

### M17 — Geometry and editing foundations · L

⬜ [Steps and ownership](milestones/m17.md) · [design](m17-geometry-editing.plan.md) · [critique](m17-geometry-editing.review.md) · Wave 10 · **Geometry Playground**

M17.0 → A10a ∥ C10a ∥ E10a → A10b ∥ C10b ∥ D10a → B10a ∥ C10c ∥ E10b → A10c ∥ C10d ∥ E10c → E10d.

**Done when** — Edit a cubic path in a zoomed viewport, snap it, cancel or commit one undo entry and scrub a numeric field by mouse, touch and keyboard with zero warmed allocations.

### M18 — Drawing, visualization and property inspection · XL

⬜ [Steps and ownership](milestones/m18.md) · [design](m18-drawing-visualization.plan.md) · [critique](m18-drawing-visualization.review.md) · Wave 11 · **Ravia Studio**

M18.0 → A11a ∥ B11a ∥ C11a → A11b ∥ B11b ∥ C11b → A11c ∥ C11c ∥ D11a → A11d ∥ B11d ∥ C11d → D11b ∥ E11a → E11b.

**Done when** — An app edits and undoes a snapped vector path, inspects typed properties and explores a streaming plot. Each optional package also builds in isolation against public APIs.

### M19 — Professional workspaces and developer tools · L

⬜ [Steps and ownership](milestones/m19.md) · [design](m19-professional-workspaces.plan.md) · [critique](m19-professional-workspaces.review.md) · Wave 12 · **Studio Workspace**

M19.0 → C12a ∥ D12a ∥ E12a → B12a ∥ C12b ∥ E12b → C12c ∥ D12b ∥ E12c → E12d.

**Done when** — Rearrange and restore a keyboard-accessible workspace, recover a floating panel after its window closes, inspect and replay an interaction, then build an editable Timeline template without a framework timeline dependency.

## 3. Single-Mac Multi-Agent Execution Protocol (5 Swimlanes)

To run **2–3 autonomous agents simultaneously across `Lanes A–E` on one Mac** without corrupting build outputs, triggering merge conflicts, or tripping memory-sensitive NativeAOT gates *(note: opt-in **Lane F** / `M10` `Ravia.Three` is completely independent and driven by a separate model—treat Lane F as a non-blocker and exclude it when planning parallel `Lanes A–E` waves)*:

### A. Directory Ownership Matrix (Zero Code Overlap)

| Lane | Tracker & Prompts | Owned Paths (Read/Write) | Read-Only / Off-Limits |
| :--- | :--- | :--- | :--- |
| **Lane A** | [`lane-a-engine-typography-graphics.md`](lanes/lane-a-engine-typography-graphics.md) | `native/ravia_native/`, `src/Ravia.Gpu/`, `src/Ravia/Canvas/`, `src/Ravia/Viewports/` *(for `M13` `A6a`)*, `src/Ravia.WebGpu/` *(for `M12` Waves `5A`–`5B` & `M13` Wave `6B`)* | `Ravia.Compiler`, `Ravia.Web`, `Ravia.Controls`, `Ravia.Fx`, `Ravia.Host*`, `Ravia.Cli` |
| **Lane B** | [`lane-b-compiler-l10n-web.md`](lanes/lane-b-compiler-l10n-web.md) | `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.Localization*`, `src/Ravia.Web/Rendering/`, `src/Ravia.Web/RaviaWebHost.cs`, `src/Ravia.Web/wwwroot/ravia-web.*` | `native/ravia_native/`, `Ravia.WebGpu`, `Ravia.Web/Bridges/`, `Ravia.Controls`, `Ravia.Fx`, `Ravia.Host*`, `Ravia.Cli` |
| **Lane C** | [`lane-c-controls-richtext-scroll.md`](lanes/lane-c-controls-richtext-scroll.md) | `src/Ravia.Controls/`, `src/Ravia.Fx/` *(M13 and M14)*, `src/Ravia.RichText/`, `src/Ravia.Navigation/`, `src/Ravia.A2Ui/`, `src/Ravia/Controls/`, `src/Ravia/Interaction/` | `native/ravia_native/`, `Ravia.Compiler`, `Ravia.Web*`, `Ravia.Host*`, `Ravia.Cli` |
| **Lane D** | [`lane-d-hosts-bridges-plugins.md`](lanes/lane-d-hosts-bridges-plugins.md) | `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Web/Bridges/`, `src/Ravia.Web/wwwroot/ravia-bridges.js`, Web media/map adapters, `src/Ravia.{Camera,Video,Maps,MapLibre,Audio,Billing,PushNotifications,WebView,Sqlite}*/` | `native/ravia_native/`, `Ravia.Compiler`, `Ravia.WebGpu`, `Ravia.Web/Rendering/`, `Ravia.Controls`, `Ravia.Cli` |
| **Lane E** | [`lane-e-cli-packaging-devtools.md`](lanes/lane-e-cli-packaging-devtools.md) | `src/Ravia.Cli/`, `src/Ravia.App/`, `src/Ravia.Diagnostics/`, `src/Ravia.Testing/`, `templates/`, `tools/rider-plugin/`, `tools/vscode-extension/`, Web Playwright E2E harness | `native/ravia_native/`, `Ravia.Compiler`, `Ravia.Controls`, `Ravia.Host*`, `Ravia.Web*` |

*(Shared core ABI files `src/Ravia/Arena/ElementNode.cs`, `src/Ravia/Primitives/Style.cs`, and `RaviaUi.slnx` are updated **only** during short pre-wave sync commits on `main` or by Lane A when explicitly designated.)*

For M14, each active lane also owns its matching `samples/Ravia.Samples.M14/{A,C,D,E}/` subdirectory. The coordinator registers routes and owns shared fixtures, project files and packaging changes.

For M16–M19 follow the [Wave 9–12 ownership matrix](lanes/README.md#waves-912-ownership). The matching slice paths in each design extend the historical matrix only while executing that slice. Pre-wave rows are coordinator work on the integrated branch.

### B. Mandatory Multi-Model Planning & Code Review Ritual (Every Slice)

Every slice across Lanes A–E must follow Ravia's two-stage **cross-model verification ritual** (preventing single-model blind spots on `0 B` GC, NativeAOT trimming, Hot Reload, and C#↔Rust ABI invariants):

1. **Stage 1 — Pre-Code Planning (`plan-critique-loop` + Fresh-Context `plan-critic` + `implementation-readiness-check`):**
   - Load `.agents/skills/plan-critique-loop/SKILL.md` and draft `doc/plans/lane-<x>-<slice>-<slug>.plan.md`.
   - Run the fresh-context read-only `plan-critic` swarm worker on `gemini-4-neon-high` (unless overridden) and save `doc/plans/lane-<x>-<slice>-<slug>.review.md` verbatim.
   - Present path options to the user, lock `Closed decisions`, run `.agents/skills/implementation-readiness-check/SKILL.md` to confirm **GO**, and **stop until the user says implement**.
2. **Stage 2 — Post-Code Dual-Lens Convergence (`fresh-context-review-loop` + `spec-auditor`):**
   - After implementing and passing lane-scoped tests, load `.agents/skills/fresh-context-review-loop/SKILL.md` and spawn **two parallel, fresh-context, read-only reviewers** (`gemini-4-neon-high` for Lens A runtime/engine/`0 B` GC/`0%` idle CPU/ABI + `gemini-4-neon-high` for Lens B compiler/Hot Reload/NativeAOT/modularity `<= 1,000` LOC, max 2 rounds, hot-file scoped in Round 2).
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
| **Wave 5D** | `M12` Close-Out — Browser E2E & NuGet | **`P5a` (`M12p`)** On-Demand Side-by-Side Parity Suite *(shared A/B/E)* | *(shared `P5a`)* | — | — | **`E5b` (`M12e.2`)** Live Chromium/Playwright E2E (`make verify-web`), `Ravia.Web*` NuGet (`31 → 33+`) & Web Learn Guides |
| **Wave 6A** | `M13` GPU Visual FX, Glass & Materials — Foundations *(after `Pre-Wave-6 Sync`)* | **`A6a` (`M13a.1`)** Native WGSL Liquid/Fluted Glass Refraction, Mesh Gradients, Dither/Grain, Inner Shadows, Shimmer, Procedural FX, 2.5D Light Pass, `<GpuViewport>` Compute & Apple EDR | **`B7a` (`M13b`)** Visual-FX Tailwind Tokens, `<SystemMaterial>` Lowering, LSP & `Ravia.Web` CSS Fallbacks | — | **`D6a` (`M13d`)** macOS `<SystemMaterial>` (`NSGlassEffectView`/`NSVisualEffectView`), EDR Host & OS Low-Power Throttling | — |
| **Wave 6B** | `M13` `Ravia.Fx`, `<LightScene>`, `WebGpu` Parity & Tooling Close-Out | **`A6b` (`M13a.2`)** `Ravia.WebGpu` Liquid Glass, Procedural FX, `<LightScene>` & Compute WGSL Parity (`src/Ravia.WebGpu/`) | — | **`C6a` (`M13c`)** Opt-In `Ravia.Fx` (`<FxFill>`, `<FxLayer>`, `<GlassCard>`, `<Shimmer>`, Scoped `<LightScene>`) & `M4b` Gallery (`src/Ravia.Fx/`) | — | **`E6a` (`M13e`)** `ravia add fx`, Frame-Strip Golden Harness (`RaviaTestHost`), Diagnostics FX Telemetry, `Ravia.Fx` NuGet & Learn Guide |
| **Wave 7A** | M14 prototype | **A7a** `tiny-skia` form in memory | — | — | **D7a** macOS bitmap presenter and fake adapters | **E7a** CPU capture fixtures and benchmarks |
| **Wave 7B** | M14 core UI | **A7b** 2D coverage, caches and adapter retries | — | **C7a** controls and accessible FX fallbacks | **D7b** startup, services and native errors | — |
| **Serial close-out** | M14 integration | — | — | — | — | **E7b** packaged CPU-only verification, diagnostics and Learn |
| **Pre-Wave 8** | [M15.0 serial](milestones/m15.md) | Sync shared core, slot and sample contracts | — | — | — | — |
| **Wave 8A** | [M15 foundation](milestones/m15.md) | A8a owners and fragments | B8a slot and key parity | C8a interaction and buttons | — | — |
| **Wave 8B** | [M15 integration](milestones/m15.md) | A8b scoped Canvas | B8b Web adapters | C8b control pilots | — | — |
| **Wave 8C** | [M15 validation](milestones/m15.md) | — | — | — | D8a hosts and devices | E8a benchmarks and snippets |
| **Serial migration** | [M15b.3](milestones/m15.md) | — | B8c compiler and repository-wide Render change | — | — | — |
| **Serial close-out** | [M15f.2](milestones/m15.md) | — | — | — | — | E8b Learn, packaging and gates |
| **M9.0** | ⬜ [M9](milestones/m9.md) serial after E8b | — | — | — | — | — |
| **M9.1 parallel** | ⬜ [M9](milestones/m9.md) from M9.0 | M9.1A native ABI | — | — | M9.1D host extraction | M9.1E selective builds |
| **M9.1 integration** | ⬜ [M9](milestones/m9.md) serial proof, release G-arm64 and H-arm64 | — | — | — | — | — |
| **M9c reassessment** | ⬜ [Coordinator decision before M16.0](milestones/m9.md#m9c-reassessment) | — | — | — | D manual consumer | E restore and capacity |
| **Pre-Wave 9** | ⬜ [M16.0 serial](milestones/m16.md) | — | — | — | — | — |
| **Wave 9A** | ⬜ [M16](milestones/m16.md) | A9a Typed style runtime | B9a Stylesheet parser | C9a Control inventory | — | — |
| **M9c first window** | ⬜ [M9](milestones/m9.md) after verified 9A | — | — | — | M9c.2 external fixtures | M9c.1 resolver |
| **Wave 9B** | ⬜ [M16](milestones/m16.md) | A9b Context and invalidation | B9b Generated providers | — | D9a Live appearance switching | — |
| **Wave 9C** | ⬜ [M16](milestones/m16.md) | — | B9c Variants and scopes | C9b Control adoption | — | E9a Effective style inspector |
| **Wave 9D** | ⬜ [M16](milestones/m16.md) | A9c Style performance | B9d Web cascade | C9c Composite parts | — | — |
| **M9c integration** | ⬜ [M9](milestones/m9.md) after verified 9D and both plugin slices | — | — | — | Support E | M9c.3 registration and CLI |
| **Wave 9E** | ⬜ [M16](milestones/m16.md) | — | B9e Tooling and reload | — | D9b Platform appearance | E9b Token adoption and Learn |
| **Serial close-out** | 🟡 [M16](milestones/m16.md) (`8e20e28d`) | — | — | — | — | E9c Package and certify styles |
| **Pre-Wave 10** | ⬜ [M17.0 serial](milestones/m17.md) | — | — | — | — | — |
| **Wave 10A** | ⬜ [M17](milestones/m17.md) | A10a Geometry kernel | — | C10a Manipulation lifecycle | — | E10a Bounded edit history |
| **Wave 10B** | ⬜ [M17](milestones/m17.md) | A10b Geometry picking | — | C10b Viewport transforms | D10a Input adapters | — |
| **Wave 10C** | ⬜ [M17](milestones/m17.md) | — | B10a Web input parity | C10c Selection and snapping | — | E10b Input replay fixtures |
| **Wave 10D** | ⬜ [M17](milestones/m17.md) | A10c Spatial benchmarks | — | C10d Scrubbable NumericField | — | E10c Playground integration |
| **Serial close-out** | ⬜ [M17](milestones/m17.md) | — | — | — | — | E10d Consumer verification |
| **Pre-Wave 11** | ⬜ [M18.0 serial](milestones/m18.md) | — | — | — | — | — |
| **Wave 11A** | ⬜ [M18](milestones/m18.md) | A11a Drawing document | B11a Inspector generator | C11a Visualization coordinates | — | — |
| **Wave 11B** | ⬜ [M18](milestones/m18.md) | A11b Drawing surface and tools | B11b Typed property editors | C11b Charts and plots | — | — |
| **Wave 11C** | ⬜ [M18](milestones/m18.md) | A11c Bézier editor | — | C11c Selection overlays | D11a Mobile editing | — |
| **Wave 11D** | ⬜ [M18](milestones/m18.md) | A11d Geometry capacity and profiling | B11d Web and package parity | C11d Dense series | — | — |
| **Wave 11E** | ⬜ [M18](milestones/m18.md) | — | — | — | D11b Device validation | E11a Studio integration |
| **Serial close-out** | ⬜ [M18](milestones/m18.md) | — | — | — | — | E11b Package and certify Studio |
| **Pre-Wave 12** | ⬜ [M19.0 serial](milestones/m19.md) | — | — | — | — | — |
| **Wave 12A** | ⬜ [M19](milestones/m19.md) | — | — | C12a Docking model | D12a Window integration | E12a Command infrastructure |
| **Wave 12B** | ⬜ [M19](milestones/m19.md) | — | B12a Browser workspace parity | C12b Dock interactions | — | E12b Profiler and replay |
| **Wave 12C** | ⬜ [M19](milestones/m19.md) | — | — | C12c Workspace controls | D12b Restore workspace | E12c Editable component templates |
| **Serial close-out** | ⬜ [M19](milestones/m19.md) | — | — | — | — | E12d Workspace validation |
| **Separate Tracks** | `M9a` & `M9b` *(Dedicated Machines)* | — *(moved to [Lane G](lanes/lane-g-windows-host.md) `G1`–`G5` for Windows and [Lane H](lanes/lane-h-linux-host.md) `H1`–`H4` for Linux; single-Mac `Lanes A–E` are complete through `M14`)* | — | — | — | — |

---

## 4. Repo Plumbing Helpers

To keep concurrent single-Mac development friction-free:

1. **`.gitignore`:** Ignores `.worktrees/`, `.nuget/`, and `.local/` (`a48fe2a`).
2. **`Makefile` Worktree & Scoped-Test Targets:**
   - `make worktree-add LANE=c BRANCH=lane/c-w1` → creates `.worktrees/lane-c` on branch `lane/c-w1` from `main`.
   - `make worktree-list` / `make worktree-remove LANE=c` → lists or removes `.worktrees/lane-c`.
   - `make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER=LaneCW1` → runs fast single-project tests (`-nr:false` so parallel worktrees do not leave idle `PPID=1` MSBuild worker nodes) without deleting `tests/*/TestResults` or rebuilding mobile/Rust targets across the whole solution.
3. **`doc/roadmap/roadmap.md` (`v1.22`), `milestones/m9.md`, `milestones/m11.md`, `milestones/m12.md`, `milestones/m13.md`, `milestones/m14.md`, `milestones/m15.md` through `milestones/m19.md` & `known-issues-later.md`:** Synced with this `M6d`–`M19` + Separate `M9a`/`M9b`/`M10` Tracks sequence and [`lanes/README.md`](lanes/README.md).
