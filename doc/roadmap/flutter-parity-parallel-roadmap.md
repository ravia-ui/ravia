# Ravia UI — Flutter-Parity & Multi-Agent Parallel Roadmap Proposal (`M6d`–`M9`)

| | |
|---|---|
| **Status** | **Draft Proposal for Review** (`2026-12-10`) — standalone roadmap & multi-agent orchestration plan (leaves in-flight `0.1.0-alpha.3` files untouched until reviewed and approved) |
| **Goal** | Reach **Flutter-equivalent production app-development capabilities across all platforms** using Ravia's `.ravia` Razor ergonomics, C# 15 NativeAOT, `~35–48 MiB` RAM footprint, `0 B` steady-state GC, and `0.0%` idle CPU |
| **Execution Constraint** | Designed for **concurrent multi-agent sessions on a single Apple Silicon Mac** (macOS + iOS + Android + Web testable locally through `M8`; Windows & Linux desktop hosts isolated in hardware-gated `M9`) |
| **Lane Trackers & Prompts** | [`lanes/README.md`](lanes/README.md) · [`Lane A`](lanes/lane-a-engine-typography-graphics.md) · [`Lane B`](lanes/lane-b-compiler-l10n-web.md) · [`Lane C`](lanes/lane-c-controls-richtext-scroll.md) · [`Lane D`](lanes/lane-d-hosts-bridges-plugins.md) · [`Lane E`](lanes/lane-e-cli-packaging-devtools.md) |

---

## 1. Strategic Summary & Locked Architectural Choices

1. **Monorepo First (`src/Ravia.*`):** All official opt-in controls, media engines, and OS/commercial plugin wrappers live inside this repository for unified CI and synchronized NuGet releases (`0.1.0-alpha.*` → `1.0.0`). Every opt-in feature registers explicitly through `RaviaAppBuilder` / `IRaviaPlugin` so unused packages trim to **`0 B`** under `PublishAot=true`. We only split external repositories later if CI/pack times outgrow monorepo ergonomics.
2. **Immediate Stabilization of Shipped Controls (`M6d`):** Before expanding platform targets, fix broken edge cases in already-shipped controls—specifically mobile multiline `<TextArea>` (`UITextView` / multiline `EditText`), mobile `<RichTextEditor>` soft-keyboard/IME attachment, `<TextInput>`/`<TextArea>` Undo/Redo + >2 KB clipboard paste + UAX #29 extended grapheme cursor movement, and Android local `INotifications` + macOS `IHaptics`.
3. **Global Typography, `l10n`, `.ravia` Generics & Web Prioritized Early (`M7`):** Pull **lazy `0 B` dirty-RAM OS system-font fallback** (CJK/Arabic/Hebrew/Indic without bundling multi-MB fonts), **RTL/BiDi layout & text shaping**, **compile-time `.arb`/`.l10n.json` CLDR pluralization**, and **`@typeparam T` generic `.ravia` components** directly into `M7` alongside macOS multi-window polish and Phase-2 **`Ravia.Web` / `Ravia.WebGpu`**—100% testable on macOS, iOS Simulator/device, Android Emulator/device, and desktop browsers.
4. **Reuse Battle-Tested Native/Rust/.NET SDKs Behind Thin `Ravia.*` Adapters (`M8`):** Never re-implement underlying OS/commercial stacks from scratch when official native SDKs or MIT/Apache-2.0 crates already exist (standalone `Microsoft.Maui.Essentials`, Apple `StoreKit 2` + Google `billing-ktx` v7, APNs + `firebase-messaging`, `LAContext` + Android API 28+ `BiometricPrompt`, OS `WKWebView` / `android.webkit.WebView` over `<NativeHost>`, `AVPlayer`/`ExoPlayer` or Rust audio, `thorvg`/`velato` Lottie, and NativeAOT `Sentry`).
5. **Hardware-Gated Windows & Linux Desktop Hosts (`M9`):** Defer `Win32`+`D3D12` and `Wayland`/`X11`+`Vulkan` desktop hosts until dedicated Windows and Linux test machines are available. Keeping `M7`–`M8` strictly behind `INativeWindowBackend` and `Ravia.Bridge` guarantees that all `.ravia` apps and `Ravia.Controls` light up on Windows and Linux without app-code changes.

---

## 2. Milestone Roadmap (`M6d` → `M9` / `Ravia 1.0`)

```mermaid
flowchart LR
    M6["M6 + M6d: pt_app Parity and Shipped Control/IME Stabilization"] --> M7["M7: Global Fonts, BiDi, CLDR l10n, @typeparam Generics, Multi-Window and Web"]
    M7 --> M8["M8: Controls v2, Slivers, Audio/Camera, Commercial Bridges and ravia CLI Bundler"]
    M8 --> M9["M9 (Hardware-Gated): Windows (Win32/D3D12) and Linux (Wayland/Vulkan) Hosts"]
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
  - **Media & Commercial Store Packages (`D3`):** `Ravia.Audio` (UI SFX, streaming playback, lock-screen `MPNowPlayingInfoCenter`/`MediaSession`, microphone capture), `Ravia.Camera` still photo capture + video recording + real multi-lens enumeration, `Ravia.Billing` (Apple `StoreKit 2` Swift `.xcframework` + Google Play Billing `billing-ktx` v7 `.aar`), `Ravia.PushNotifications` (APNs + `firebase-messaging` + Web Push), `Ravia.WebView` (OS `WKWebView` / Android `WebView` over `<NativeHost>` for 3-D Secure checkout & legacy SSO), `IBackgroundTasks` (`BGTaskScheduler`/`WorkManager`), NativeAOT `Sentry` crash-reporting integration guide/hook, Add-to-App `RaviaView` brownfield embedding (`UIView`/`Android.Views.View`/`NSView`), and mobile OS process-death **`IRestorationState`** (restoring navigation stacks, scroll offsets, and form drafts).
- **`M8d` — `ravia` CLI (`doctor`, `run --watch`, `package`) & DevTools Profilers (`Lane E` — `E2`, `E3`):**
  - **`ravia doctor` & `ravia package` (`E2`):** Environment health checker (.NET 11 workloads, Xcode, Android SDK/NDK/JDK/Vulkan AVD, `adb`/`iproxy`, Rust/`uniffi`) and macOS NativeAOT `.app` bundle + `.icns` + `Info.plist` + entitlements + `codesign` + `notarytool` + `.dmg`/`.pkg` packager.
  - **`ravia run --watch` & DevTools Profilers (`E3`):** 1-command build + deploy + port-forward + stateful Hot Reload across macOS, iOS Simulator/USB, Android Emulator/USB, and Web; Rider & VS Code panels for **Frame-Phase & Memoization-Miss Profiling**, **Live GPU VRAM Atlas Breakdown**, **Debug HTTP Network Inspector**, and `ravia analyze-size`; plus `XCUITest`/`UiAutomator` native OS permission-dialog tap helpers in `ravia devices`.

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

## 3. Single-Mac Multi-Agent Execution Protocol (5 Swimlanes)

To run **2–3 autonomous agents simultaneously on one Mac** without corrupting build outputs, triggering merge conflicts, or tripping memory-sensitive NativeAOT gates:

### A. Directory Ownership Matrix (Zero Code Overlap)

| Lane | Tracker & Prompts | Owned Paths (Read/Write) | Read-Only / Off-Limits |
| :--- | :--- | :--- | :--- |
| **Lane A** | [`lane-a-engine-typography-graphics.md`](lanes/lane-a-engine-typography-graphics.md) | `native/ravia_native/`, `src/Ravia.Gpu/`, `src/Ravia/Canvas/` | `Ravia.Compiler`, `Ravia.Controls`, `Ravia.Host*`, `Ravia.Cli` |
| **Lane B** | [`lane-b-compiler-l10n-web.md`](lanes/lane-b-compiler-l10n-web.md) | `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.Localization*`, `src/Ravia.Web*` | `native/ravia_native/`, `Ravia.Controls`, `Ravia.Host*`, `Ravia.Cli` |
| **Lane C** | [`lane-c-controls-richtext-scroll.md`](lanes/lane-c-controls-richtext-scroll.md) | `src/Ravia.Controls/`, `src/Ravia.RichText/`, `src/Ravia.Navigation/`, `src/Ravia/Controls/`, `src/Ravia/Interaction/` | `native/ravia_native/`, `Ravia.Compiler`, `Ravia.Host*`, `Ravia.Cli` |
| **Lane D** | [`lane-d-hosts-bridges-plugins.md`](lanes/lane-d-hosts-bridges-plugins.md) | `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Camera*/`, `src/Ravia.Video/`, `src/Ravia.{Audio,Billing,PushNotifications,WebView}/` | `native/ravia_native/`, `Ravia.Compiler`, `Ravia.Controls`, `Ravia.Cli` |
| **Lane E** | [`lane-e-cli-packaging-devtools.md`](lanes/lane-e-cli-packaging-devtools.md) | `src/Ravia.Cli/`, `src/Ravia.Diagnostics/`, `src/Ravia.Testing/`, `templates/`, `tools/rider-plugin/`, `tools/vscode-extension/` | `native/ravia_native/`, `Ravia.Compiler`, `Ravia.Controls`, `Ravia.Host*` |

*(Shared core ABI files `src/Ravia/Arena/ElementNode.cs`, `src/Ravia/Primitives/Style.cs`, and `RaviaUi.slnx` are updated **only** during short pre-wave sync commits on `main` or by Lane A when explicitly designated.)*

### B. Wave-by-Wave Concurrency Schedule (Pick Any 2–3 Active Lanes Per Wave)

| Wave | Milestone | Lane A (Rust/Text/2D) | Lane B (Compiler/`l10n`/Web) | Lane C (Controls/Scroll) | Lane D (Hosts/Bridges/Plugins) | Lane E (CLI/Icons/DevTools) |
| :--- | :---: | :--- | :--- | :--- | :--- | :--- |
| **Wave 1** | `M6d` + `M7` Start | **`A1`** Lazy OS Font Fallback (`CoreText` + Android NDK) | **`B1`** `.arb`/`.l10n.json` CLDR Plural Generator + ICU fix | **`C1`** `<TextInput>` Undo/Redo, >2 KB Paste, UAX #29 & `<ErrorBoundary>` | **`D1`** Mobile Multiline `<TextArea>` & `<RichTextEditor>` IME + Android `INotifications` | **`E1`** `<RaviaIcon>` / `<RaviaSplashScreen>` SVG Gen + CI Golden Font |
| **Wave 2** | `M7` Core + `M8` Prep | **`A2`** Unicode BiDi/RTL Shaping & Caret/Selection *(after `A1`)* | **`B2`** `@typeparam T` Generics, `@ref`/`@inherits`, RTL & Per-Side Border Tokens | **`C2`** Sliver Multi-Section Scroll + `Tabs`, `Radio`, `RangeSlider`, `TimePicker` | **`D2`** `Maui.Essentials` Bridges + `IBiometrics` + macOS Multi-Window/File-Drop + `a11y` v2 | **`E2`** `ravia doctor` + `ravia package` (macOS `.app`/`.dmg`/notarize) |
| **Wave 3** | `M7d` Web + `M8` Full | **`A3`** Bezier `CanvasPath`, `DrawText`, Animated GIF/WebP & `Ravia.Lottie` | **`B3`** Phase-2 `Ravia.Web` (Semantic HTML) & `Ravia.WebGpu` *(after `B2`)* | **`C3`** Generic `.ravia` Controls v2 (`Autocomplete`, `TreeView`, `Drawer`, `SwipeableRow`, `ReorderableList`, `DataGrid` v2) *(after `B2`)* | **`D3`** `Ravia.Audio`, `Camera` Capture, `Billing`, `Push`, `<WebView>`, Add-to-App & `IRestorationState` | **`E3`** `ravia run --watch` + IDE Frame/VRAM/Network Profilers + OS Dialog E2E |
| **Wave 4** | `M9` *(Hardware-Gated)* | DirectWrite & Fontconfig Fallback Hooks | Visual Studio 2022/2026 `.ravia` Extension | — | **`M9a`** Win32+D3D12 Host/Bridge + **`M9b`** Linux Wayland/Vulkan Host/Bridge | `.msix`/Velopack & `AppImage`/Flatpak `ravia package` Targets |

---

## 4. Proposed Repo Plumbing (To Apply Only After `0.1.0-alpha.3` Commits & Review Approval)

To keep in-flight uncommitted `0.1.0-alpha.3` files 100% untouched right now, **none of the plumbing edits below have been applied yet**. Once `0.1.0-alpha.3` is committed and you approve this plan, we will apply three tiny repo helpers on `main` before creating worktrees:

1. **`.gitignore`:** Ignore `.worktrees/` (so worktrees live inside `/Users/pawelr/work/RaviaUi/.worktrees/lane-{a..e}`) plus stray sandbox `.nuget/` and `.local/` folders.
2. **`Makefile` Worktree & Scoped-Test Targets (~18 lines):**
   - `make worktree-add LANE=c` → creates `.worktrees/lane-c` on branch `lane/c` from `main`.
   - `make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER=...` → runs fast single-project tests without deleting `tests/*/TestResults` or rebuilding mobile/Rust targets across the whole solution.
3. **`doc/roadmap/roadmap.md` (`v1.12`) & `known-issues-later.md`:** Link this `M6d`–`M9` roadmap and [`lanes/README.md`](lanes/README.md).
