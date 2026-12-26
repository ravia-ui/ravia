# Ravia UI — Known Issues & Decisions for Later Milestones

Cross-milestone issues, architectural watch-items, and deferred work across the roadmap and public release. Read this when planning those milestones, not every session. Day-to-day blockers live in [`progress.md`](progress.md) §5.

## Conditional styling after M16

[M16 design](m16-global-styling.plan.md) separates conditions from continuous values. Both items below remain unscheduled. Keep them out of the accepted stylesheet grammar until a dedicated implementation passes parity and performance review.

- [ ] **Container queries** (A layout, B compiler/Web, C controls). Reassess before M19 docking. A 200 px panel in a 1200 px window must select the small layout while a wide sibling retains its row. Define named and nearest explicit inline-size containment, nested dependency invalidation, bounded settlement, threshold tests and a deterministic cycle fallback. No global viewport substitution.
- [ ] **Scroll and view timelines** (A animation, B compiler/Web, C scroll). Define range endpoints and clamping, local scroll ownership, reduced motion and initial paint-only interpolation. Verify nested scrolling, programmatic changes, cancellation, no layout loop and no frames after motion settles. No new idle clock.

## Planning Horizon & `pt_app` Reference Point

Detailed implementation plans (`doc/plans/`), per-milestone progress trackers (`doc/roadmap/milestones/`), and parallel lane trackers (`doc/roadmap/lanes/`) include scheduled work through **`M19`** ([`flutter-parity-parallel-roadmap.md`](flutter-parity-parallel-roadmap.md)). The [M9 machine queues](lanes/README.md#desktop-machine-queues) start Windows and Linux on available ARM64 hardware after verified M9.1. Only the x64 queues await hardware.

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
| Windows & Linux desktop hosts (`INativeWindowBackend`) & `osx-x64` / `android-x64` / `win-*` / `linux-*` native NuGet RIDs | [M9](milestones/m9.md) | After the shared M9.1 base, verify each OS on dedicated hardware. Windows (`Win32` + `D3D12` + TSF + DirectWrite + UIA + MediaFoundation + `.msix`/Velopack + VS extension) and Linux (`Wayland`/`X11` + `Vulkan` + IBus/Fcitx + Fontconfig + AT-SPI + VA-API + XDG Portals + `AppImage`/Flatpak). |
| No usable graphics adapter or driver | [M14](milestones/m14.md) + M9 | Verify independent `tiny-skia` rendering and native bitmap presentation. M9 adds WARP and Lavapipe coverage. Persistent device loss and mobile CPU presentation remain follow-ups. |

## Wave 3B Part 2 Follow-ups (`C3b` + `D3a`, 2026-12-13)

Owed manual/device checks and deferred scope after the gate-verified (uncommitted-on-main) Wave 3B Part 2.

| Item | Target | Notes |
|---|---|---|
| Manual macOS `Ravia.WebView` checks | Before commit / `M8` close | Kotoeri IME, trackpad momentum scroll, 2x↔1x display move, live-resize drag, Mission Control (Phase-0 spike S1–S6 passed with synthetic input only). |
| Device checks for `Ravia.Camera` / `Ravia.Audio` | Before `M8` close | iOS multi-lens camera/recording/HEIF orientation/`AVAudioSession` restore/interruptions; macOS camera with TCC permission; Android physical device (Photo\|Video stream combos, `RECORD_AUDIO` prompt, mirroring); iOS/macOS mic + lock-screen NowPlaying/remote commands/route changes; re-check a one-off Android ANR seen under heavy host load on the first Media Lab tap after reinstall. |
| Pre-existing Android/Rust/footprint issues (not Wave 3B) | `M8`/`M9` hardening | `M2c.Android` APKs miss `libravia_native.so` (`AttachRaviaNativeAndroid` target in `Ravia.Host.Android.csproj`) → crash on start; Android NativeAOT publish fails inside `Microsoft.Android.Sdk` 37.2.65 (root-owned workload pack, `XA0009`/`XAPTP7000`) only with `AndroidTypeMapImplementation=llvm-ir`; the default type map works, and phone Release builds are NativeAOT since 2026-12-25 (`make aot-check-mobile`); Android `GpuViewport` camera preview uses an `RGBA_8888` surface some cameras reject; `AndroidExternalTextureSurface` logs "HardwareBuffer.close" per frame; Release Rust on this Mac needs `CARGO_PROFILE_RELEASE_STRIP=none` (Rust 1.95 proc-macro issue); `M2b --smoke-check` footprint gate (`<35 MiB`) reads `~44 MiB` on `main` under load (re-check on a quiet machine). |
| Android camera `.aar` not built by csproj builds | `M8` `D3b` (`tools/Ravia.AndroidNativeBuild.targets`) | The Apple xcframeworks (`RaviaCameraApple`/`RaviaAudioApple`/`RaviaWebViewApple`) are now built automatically by in-repo builds when missing or older than their Swift sources (`tools/Ravia.AppleNativeBuild.targets` + `tools/ensure-apple-xcframework.sh`; opt out with `-p:RaviaSkipAppleNativeBuild=true`). Folded into **`D3b`** ([`lanes/lane-d-hosts-bridges-plugins.md`](lanes/lane-d-hosts-bridges-plugins.md)) to extend the same auto-build pattern to Android `.aar` modules (`Camera`, `Billing`, `PushNotifications`). Camera-only Android apps may need `Xamarin.Kotlin.StdLib`. |
| macOS WebView intermittently inactive on first load | ✅ Fixed in `M11c` (`D4a`, `23cd3cb`) | Hardened in `D4a` (`SyncOverlaySnapshotRects` on attach/update/detach, per-entry `BlockerMask`, guarded `WebViewController.Detach(instance)`, `OverlayInputRouter` drag/capture/resign-key resets, and `LoadHtml` origin seeding). |
| Deferred `D3a` scope | Partially shipped (`D3c` `e4d1340`, `D4a` `23cd3cb`) | ✅ Shipped: Android NowPlaying FGS + `MediaSession` (`D3c` `e4d1340`), `Ravia.WebView` cookie/ephemeral options + `ravia-asset://` embedded bundle scheme + 1-shot frozen occlusion snapshot backdrop (`D4a` `23cd3cb`). Still deferred: mic record-to-file; multi-physical-camera; `AudioUiNotifier` trailing-flush (no-timers rule). |

## M10c Phone Memory and Footprint Limits (2026-12-22)

Open after F3a-3 (`8c7af3d`). Measurements: [verification report](../benchmarks/m10-lane-f-verification.md).

| Item | Target | Notes |
|---|---|---|
| iPhone 13 misses the ≤110 MiB SciFiHelmet + HDR gate in some runs | M10c close | 6 of 10 runs after a fresh install peaked at up to 111.8 MiB, with and without the first review fixes. It seems tied to the first launch after an install; the mechanism is unknown. With NativeAOT three runs in a row peaked at 98.9–102.5 MiB, not yet repeated with a fresh install before each run. |
| Samsung SM-S936B misses the same gate | M10c close, with Lanes A and D | 189.8–191.3 MiB TOTAL PSS with NativeAOT on 2026-12-25 (232.0–239.2 with CoreCLR, 289.6–290.3 before `f9c745c`), about 91 of it without any 3D, which leaves 19 for the whole 3D engine. The operator set an interim limit of 250 MiB; 110 MiB stays the target. See [the numbers and what they are made of](../benchmarks/m10-lane-f-verification.md#samsung-sm-s936b-current-2026-12-25). |
| The final F3a-3 fixes have not run on a phone | Before M10c close | The shared-texture and release fixes made after the iPhone A/B were checked on macOS only. |
| Startup and footprint limits of `make aot-check` are near their margins under load | Before M10 close | M1 reached 45.11 MiB (limit 45) and M14 124.62 ms GPU setup (limit 50) and 134.87 ms first frame (limit 100) on run 1 at a load of about 50; both passed on run 2. Not investigated. |
| An iPhone app outside this repository that uses `RaviaRepoRoot` never gets the engine | Contributors only | Only the repository's own `Directory.Build.targets` adds it (`_RaviaAddHostIosNativeReference`). On CoreCLR the build passes and the app has no engine; with NativeAOT, now the default, the link fails with undefined `ravia_*` symbols. Apps from NuGet and the samples are not affected. |
| Crash reports show no source lines for the Rust engine and the Ravia packages | Before a public release | The engine's Release profile has `debug = 0`, and the NuGet packages contain no `.pdb` (those are in the `.snupkg`, which NativeAOT does not read), so both show function names only. The app's own C# has file and line on both phones, checked by `make aot-check-mobile`. Embedding the symbols in the packages (`DebugType=embedded`) should fix the C# part; not tried. |
| The camera preview fails on the Samsung SM-S936B | Next camera work | The M2c camera page ends in `Faulted`: the phone's camera refuses an RGBA_8888 stream (`No supported stream configurations with format 0x1`). Same with CoreCLR and NativeAOT, seen on 2026-12-25 with Android 17. |
| Enter on a hardware keyboard submits a `<TextInput>` twice on Android | Next input work | In M2c the message is sent, then the empty field is submitted again ("Enter a message before sending"). Same with CoreCLR and NativeAOT; seen with an injected Enter key, not tried with *Done* on the on-screen keyboard. |
