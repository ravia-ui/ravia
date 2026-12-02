# Ravia UI — Known Issues & Decisions for Later Milestones

Cross-milestone issues, architectural watch-items, and deferred work for `M5`–`M7` and public release. Read this when planning those milestones, not every session. Day-to-day blockers live in [`progress.md`](progress.md) §5.

## Planning Horizon & `pt_app` Reference Point

Detailed implementation plans (`doc/plans/`) and per-milestone progress trackers (`doc/roadmap/milestones/`) currently exist only through **`M0`–`M4`** (`m3.md`, `m4.md`). **Detailed roadmap slices and progress trackers for `M5`, `M6`, and `M7` are not yet written.**

Before starting **`M5`**, **`M6`**, or **`M7`**, create `milestones/m<N>.md` (with `§0` open forks, detailed slices, and done-when checks) and cross-check every requirement against our concrete Flutter + Rust reference app:

- **Flutter UI shell (rewrite target):** `~/work/perfecttimeline/code/rust/pt-app/pt_app`
- **Rust domain engine (kept in Rust):** `~/work/perfecttimeline/code/rust/pt-app/pt-engine`
- **Key reference paths to inspect during milestone planning:**
  - `pt_app/lib/ui/features/templates/views/` (`template_canvas.dart`, `editable_canvas_gestures.dart`, `canvas_image_drop.dart`, `template_editor_shortcuts.dart`, `properties_panel.dart`)
  - `pt_app/lib/ui/core/page_canvas/` (`canvas_text.dart`, `shape_paint.dart`, `offscreen_render.dart`)
  - `pt_app/lib/ui/features/editor/` (`map/map_view.dart`, `map/map_paint.dart`, `views/crop_sheet.dart`)
  - `pt_app/lib/ui/core/widgets/` (`glass.dart`, `pt_sheet.dart`, `pt_menu.dart`, `sliding_segments.dart`)
  - `pt_app/ios/Runner/`, `pt_app/macos/Runner/`, `pt_app/android/app/src/main/kotlin/app/perfecttimeline/pt_app/`
  - `pt_app/rust/src/api/` (`flutter_rust_bridge` surface over `pt-engine`)

## Deferred Items (`M5`–`M7`)

| Item | Target | Notes |
|---|---|---|
| Detailed `M5`–`M7` milestone roadmaps & progress trackers missing | Before `M5`, `M6`, `M7` | Only `M0`–`M4` have detailed plans/trackers today. Before planning each later milestone, create `doc/roadmap/milestones/m5.md`, `m6.md`, and `m7.md` with `§0` forks and slice checklists grounded in `~/work/perfecttimeline/code/rust/pt-app/pt_app` and `pt-engine`. |
| `ElementNode` (`256 B`) / `Style` (`212 B`) ABI ceiling | `M5a` | `M4a.2` (`314a474`) shipped the indexed `32 B` `VisualEffect` `FrameArena` side-table (`Translate`, `Scale`, `Opacity`, `RotationRadians`, `OriginX/Y`) plus inverse-rotated managed hit-testing while keeping `ElementNode == 256 B` and `PrimitiveInstance == 80 B`. `M5a` adds `rotate-*` Tailwind tokens, non-uniform scale + rotation shear decomposition, `FontFamilyId`, `Italic`, `LetterSpacing`, `TextAlign`, arbitrary float `AspectRatio`, and `<Image>` focal-point/zoom UV crop (required by `pt_app`'s `template_canvas.dart`, `canvas_text.dart`, `crop_sheet.dart`). |
| Automatic FLIP layout animations & shared-element `HeroKey` transitions | `M5b` / `M6c` | `M5b` adds automatic `transition-layout` FLIP position animations by diffing `@key`/`StableKey` `LayoutBox` rects across Ping-Pong `FrameArena` frames (drag-and-drop sibling gliding, list insertions/reordering, sliding segmented pills like `pt_app`'s `sliding_segments.dart`). `M6c` adds optional cross-route `HeroKey` shared-element transitions (e.g., photo grid → `FocusView`). |
| 2D `<Canvas>` engine architecture | `M5b` | Decide whether `<Canvas>` (ovals, lines, dashed outlines, stroked polylines with round caps/joins, sub-rect image blitting — required by `pt_app`'s `shape_paint.dart`, `template_canvas.dart`, `map_paint.dart`) is a native Rust vector draw-list inside `ravia_native` (sharing `wgpu` + `RaviaHeadlessRenderer` seamlessly) or a C# layer over `<GpuViewport>`. |
| Synchronous preloaded images for offscreen export | `M5a` | `RaviaOffscreenRenderer` (matching `pt_app`'s `offscreen_render.dart` for 300 DPI album export and template card thumbnails) must bind pre-decoded images synchronously so an offscreen render never emits placeholder quads while async decoding is in flight, without stalling the live window's GPU queue. |
| Rust `pt-engine` → C# NativeAOT FFI pipeline | `M6b` | `pt_app` (`~/work/perfecttimeline/code/rust/pt-app/pt_app/rust/src/api/`) relies on `flutter_rust_bridge` across 15 API modules with nested structs, enums, `Vec<T>`, `Result`, and async progress over `pt-engine`. Pick between **UniFFI C# (`uniffi-bindgen-cs`)** and **`csbindgen` + AOT-safe binary/JSON serialization** plus MSBuild↔Cargo cross-compilation for macOS, iOS (`XCFramework`), and Android (`arm64-v8a`). |
| `pt_app` OS-specific native capabilities | `M6a` | Beyond core `Ravia.Bridge`, `pt_app` (`ios/Runner/`, `macos/Runner/`, `android/app/src/main/kotlin/`) needs Apple security-scoped folder bookmarks (`startAccessingSecurityScopedResource`, `excludeFromBackup`), Android SAF `DocumentFolder` / `content://` streaming / MediaStore day picker / `ExportFiles`, and Android MLKit `PhotoVision` + `MediaCodec` `VideoExport` plugged in via host extension hooks without forking `Ravia.Host.*`. |
| `BackdropFilter` glassmorphism & multi-shadow | `M6c` | `pt_app`'s `GlassPanel` (`glass.dart`) uses `BackdropFilter` blur + 1.5× saturation and stacked dual drop shadows (`sh1` + `sh2`). Degrade cleanly to translucent solid fills initially; add backdrop blur/saturation pass during `M6c` visual polish if tile-GPU budget allows. |
| Native Rider & VS Code Live Visual Tree / Property Explorer panels (+ optional MCP bridge) | `M6c` | `M4d` ships the in-app `Ravia.Diagnostics` JSON-RPC 2.0 WebSocket agent (`127.0.0.1:5921`, `adb forward`/iOS tunnel) and in-engine GPU Flexbox box-model & tap-to-pick overlay. Building the native IDE tool windows inside `tools/rider-plugin/` and `tools/vscode-extension/` (Live Visual Tree, Chrome-style Box-Model & Live Property Explorer, double-click jump to `.ravia:line`, plus optional MCP bridge for AI agents) is sequenced in `M6c`. |
| RTL / BiDi & complex script shaping | `M6c` / `M7` | Logical Tailwind tokens (`ps-*`/`pe-*`, `ms-*`/`me-*`, `text-start`/`text-end`) and Unicode BiDi layout reordering for global apps. |
| Windows & Linux desktop hosts (`INativeWindowBackend`) | `M7a` | Shipped desktop backend today is macOS (`AppKit` + `CAMetalLayer`). Windows (`Win32` + `D3D12` + TSF IME + UIA + MediaFoundation + Win32 bridge) and Linux (`Wayland`/`X11` + `Vulkan` + IBus/Fcitx + AT-SPI + VA-API + XDG Portals) remain to reach 5-OS desktop/mobile parity. |
| Android foldable hinge `DisplayFeature` metrics | `M6a` / `M6c` | Expose optional foldable hinge/cutout rects in `ViewportMetrics` via `Ravia.Host.Android` Jetpack WindowManager hook so `<SplitView>` avoids spanning across physical screen folds. |
| Target-neutral `.ravia` boundary for Phase-2 Web | `M7b` | Keep app-level `.ravia` controls (`Ravia.Controls`, `Ravia.Maps`, `Ravia.Video`) free of raw `FrameBuilder` / `wgpu` handles in their public markup contracts so `Ravia.Compiler` can emit both `Ravia.Gpu` (native / `Ravia.WebGpu`) and `Ravia.Web` (Blazor WASM `[JSImport]` + semantic HTML + Tailwind CSS, mapping `M4a`'s `sm:`–`xl:` prefixes 1-to-1 to native CSS `@media`). |
| NuGet `Ravia` / `Ravia.*` package ID prefix reservation | `M6c` (or earlier) | Claim `Ravia` on NuGet.org with an alpha package and request `Ravia.*` prefix reservation (`doc/05` §2). |
