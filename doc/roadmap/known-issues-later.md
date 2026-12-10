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
