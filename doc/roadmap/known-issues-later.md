# Ravia UI — Known Issues & Decisions for Later Milestones

Cross-milestone issues, architectural watch-items, and deferred work for `M5`–`M7` and public release. Read this when planning those milestones, not every session. Day-to-day blockers live in [`progress.md`](progress.md) §5.

## Planning Horizon & `pt_app` Reference Point

Detailed implementation plans (`doc/plans/`), per-milestone progress trackers (`doc/roadmap/milestones/`), and 5-swimlane multi-agent trackers (`doc/roadmap/lanes/`) cover **`M0`–`M8`** ([`flutter-parity-parallel-roadmap.md`](flutter-parity-parallel-roadmap.md)). **`M9`** (Windows & Linux desktop hosts) is hardware-gated until dedicated Windows and Linux test machines are available.

- **Flutter UI shell (rewrite target):** `~/work/perfecttimeline/code/rust/pt-app/pt_app`
- **Rust domain engine (kept in Rust):** `~/work/perfecttimeline/code/rust/pt-app/pt-engine`
- **Key reference paths to inspect during milestone planning:**
  - `pt_app/lib/ui/features/templates/views/` (`template_canvas.dart`, `editable_canvas_gestures.dart`, `canvas_image_drop.dart`, `template_editor_shortcuts.dart`, `properties_panel.dart`)
  - `pt_app/lib/ui/core/page_canvas/` (`canvas_text.dart`, `shape_paint.dart`, `offscreen_render.dart`)
  - `pt_app/lib/ui/features/editor/` (`map/map_view.dart`, `map/map_paint.dart`, `views/crop_sheet.dart`)
  - `pt_app/lib/ui/core/widgets/` (`glass.dart`, `pt_sheet.dart`, `pt_menu.dart`, `sliding_segments.dart`)
  - `pt_app/ios/Runner/`, `pt_app/macos/Runner/`, `pt_app/android/app/src/main/kotlin/app/perfecttimeline/pt_app/`
  - `pt_app/rust/src/api/` (`flutter_rust_bridge` surface over `pt-engine`)

## Deferred Items (`M6`–`M7`)

*(All `M5` deferred items shipped in `M5a.1`–`M5b.2`; `M6a.1`–`M6c.2a` shipped `RaviaAppBuilder`/host hooks, Swift/Kotlin plugins, `Ravia.Rust` FFI, `BackdropFilter`/`blur-*`/foldables/`HeroKey`, native Rider & VS Code Live Inspector panels, and NuGet-mode `Ravia.App` + multi-RID native runtime packages [`dbbfe54`].)*

| Item | Target | Notes |
|---|---|---|
| NuGet `Ravia` / `Ravia.*` package ID prefix reservation | `M6c.2b` | `0.1.0-alpha.1` & `0.1.0-alpha.2` are `26/26` live on NuGet.org; request official `Ravia.` prefix reservation (`doc/05` §2). |
| Mobile multiline `<TextArea>`/`<RichTextEditor>` IME, `<TextInput>` Undo/Redo/Paste/UAX #29, Android `INotifications` & `<RaviaIcon>`/Splash | `M6d` (Wave 1) | Tracked with copy-pasteable prompts in [`lanes/lane-c-controls-richtext-scroll.md`](lanes/lane-c-controls-richtext-scroll.md), [`lanes/lane-d-hosts-bridges-plugins.md`](lanes/lane-d-hosts-bridges-plugins.md), and [`lanes/lane-e-cli-packaging-devtools.md`](lanes/lane-e-cli-packaging-devtools.md). |
| Lazy `0 B` dirty-RAM OS system-font fallback (CJK/Arabic/Indic), RTL/BiDi & compile-time CLDR plural `l10n` (`.arb`/`.l10n.json`) | `M7a` / `M7b` (Waves 1–2) | Tracked in [`lanes/lane-a-engine-typography-graphics.md`](lanes/lane-a-engine-typography-graphics.md) and [`lanes/lane-b-compiler-l10n-web.md`](lanes/lane-b-compiler-l10n-web.md) (with Pre-Wave-2 `Style`/`NodeExt` RTL & per-side border ABI sync checkpoint on `main`). |
| `@typeparam T` generic `.ravia` components & target-neutral `.ravia` boundary for Phase-2 Web (`Ravia.Web` + `Ravia.WebGpu`) | `M7b` / `M7d` (Waves 2–3) | Keep app-level `.ravia` controls (`Ravia.Controls`, `Ravia.Maps`, `Ravia.Video`) free of raw `FrameBuilder` / `wgpu` handles in their public markup contracts so `Ravia.Compiler` emits both `Ravia.Gpu` and `Ravia.Web` (Blazor WASM `[JSImport]` + semantic HTML + Tailwind CSS). |
| Sliver scroll, Controls v2, Bezier `<Canvas>`/Lottie, `Ravia.Audio`, `Camera` capture, commercial bridges (`Billing`/`Push`/`<WebView>`), `IRestorationState` & `ravia doctor`/`run --watch`/`package` | `M8` (Waves 2–3) | Monorepo `src/Ravia.*` packages wrapping official SDKs (`Maui.Essentials`, `StoreKit 2`, `billing-ktx` v7, APNs, `firebase-messaging`, `WKWebView`, `thorvg`/`velato`, NativeAOT `Sentry`), trimmed to `0 B` when unused. |
| Windows & Linux desktop hosts (`INativeWindowBackend`) & `osx-x64` / `android-x64` / `win-*` / `linux-*` native NuGet RIDs | `M9` (Wave 4, hardware-gated) | Deferred until Windows & Linux test machines are available: Windows (`Win32` + `D3D12` + TSF + DirectWrite + UIA + MediaFoundation + `.msix`/Velopack + VS extension) and Linux (`Wayland`/`X11` + `Vulkan` + IBus/Fcitx + Fontconfig + AT-SPI + VA-API + XDG Portals + `AppImage`/Flatpak). |

## Wave 3B Part 2 Follow-ups (`C3b` + `D3a`, 2026-12-13)

Owed manual/device checks and deferred scope after the gate-verified (uncommitted-on-main) Wave 3B Part 2.

| Item | Target | Notes |
|---|---|---|
| Manual macOS `Ravia.WebView` checks | Before commit / `M8` close | Kotoeri IME, trackpad momentum scroll, 2x↔1x display move, live-resize drag, Mission Control (Phase-0 spike S1–S6 passed with synthetic input only). |
| Device checks for `Ravia.Camera` / `Ravia.Audio` | Before `M8` close | iOS multi-lens camera/recording/HEIF orientation/`AVAudioSession` restore/interruptions; macOS camera with TCC permission; Android physical device (Photo\|Video stream combos, `RECORD_AUDIO` prompt, mirroring); iOS/macOS mic + lock-screen NowPlaying/remote commands/route changes; re-check a one-off Android ANR seen under heavy host load on the first Media Lab tap after reinstall. |
| Pre-existing Android/Rust/footprint issues (not Wave 3B) | `M8`/`M9` hardening | `M2c.Android` APKs miss `libravia_native.so` (`AttachRaviaNativeAndroid` target in `Ravia.Host.Android.csproj`) → crash on start; Android NativeAOT publish fails inside `Microsoft.Android.Sdk` 37.2.65 (root-owned workload pack, `XA0009`/`XAPTP7000`; full-trim ILLink used as gate); Android `GpuViewport` camera preview uses an `RGBA_8888` surface some cameras reject; `AndroidExternalTextureSurface` logs "HardwareBuffer.close" per frame; Release Rust on this Mac needs `CARGO_PROFILE_RELEASE_STRIP=none` (Rust 1.95 proc-macro issue); `M2b --smoke-check` footprint gate (`<35 MiB`) reads `~44 MiB` on `main` under load (re-check on a quiet machine). |
| Android camera `.aar` not built by csproj builds | `M8` `D3b` (`tools/Ravia.AndroidNativeBuild.targets`) | The Apple xcframeworks (`RaviaCameraApple`/`RaviaAudioApple`/`RaviaWebViewApple`) are now built automatically by in-repo builds when missing or older than their Swift sources (`tools/Ravia.AppleNativeBuild.targets` + `tools/ensure-apple-xcframework.sh`; opt out with `-p:RaviaSkipAppleNativeBuild=true`). Folded into **`D3b`** ([`lanes/lane-d-hosts-bridges-plugins.md`](lanes/lane-d-hosts-bridges-plugins.md)) to extend the same auto-build pattern to Android `.aar` modules (`Camera`, `Billing`, `PushNotifications`). Camera-only Android apps may need `Xamarin.Kotlin.StdLib`. |
| macOS WebView intermittently inactive on first load | `M11c` (`D4a` `Ravia.WebView` v1.1) | Seen once in M8c2a WebLab (2026-12-13): on the first load the page rendered and `EvaluateJavaScriptAsync` worked, but clicks/text selection did nothing and `PostMessage` returned `false` ("ping refused") although `Url` showed `https://ravia.local/`; a second load fixed it and later runs were fine. Ruled out: generated parameter order (`AllowedBridgeOrigins` is set before the first `Render`) and the managed origin policy (`https://ravia.local` normalizes and is allowed). Suspects: the macOS `OverlayInputSnapshot` (rebuilt only on full frames in `OnNativeHostsSyncedInternal`) holding a stale blocker/occlusion entry from an early frame, and a first-instance replacement leaving the controller attached to a disposed instance. Tracked in **`M11c` (`D4a`)** alongside `ravia-asset://` bundle hosting and cookie/ephemeral `WebViewOptions`. |
| Deferred `D3a` scope | `D3c` & `M11c` (`D4a`) | Android NowPlaying foreground service + `MediaSession` (→ `D3c`); `Ravia.WebView` cookie/ephemeral options + `ravia-asset://` embedded bundle scheme (→ `M11c` `D4a`); mic record-to-file; multi-physical-camera; `AudioUiNotifier` trailing-flush (no-timers rule). |
