# Ravia UI — Known Issues & Decisions for Later Milestones

Cross-milestone issues, architectural watch-items, and deferred work for `M5`–`M7` and public release. Read this when planning those milestones, not every session. Day-to-day blockers live in [`progress.md`](progress.md) §5.

## Planning Horizon & `pt_app` Reference Point

Detailed implementation plans (`doc/plans/`) and per-milestone progress trackers (`doc/roadmap/milestones/`) exist through **`M0`–`M6`** (`m3.md`, `m4.md`, `m5.md`, `m6.md`). **`M7`** remains an outline — before starting `M7`, create `milestones/m7.md` (with `§0` open forks, detailed slices, and done-when checks).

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
| Detailed `M7` milestone roadmap & progress tracker missing | Before `M7` | `m3.md`–`m6.md` are written; create `doc/roadmap/milestones/m7.md` with `§0` forks and slice checklists before starting `M7`. |
| NuGet `Ravia` / `Ravia.*` package ID prefix reservation | `M6c.2b` | `publish-nuget.yml` (`dbbfe54`) is ready for manual `0.1.0-alpha.1` OIDC push of all 26 packages; once live on NuGet.org, request `Ravia.` prefix reservation (`doc/05` §2). |
| RTL / BiDi & complex script shaping | `M7` | Logical Tailwind tokens (`ps-*`/`pe-*`, `ms-*`/`me-*`, `text-start`/`text-end`) and Unicode BiDi layout reordering for global apps. |
| Windows & Linux desktop hosts (`INativeWindowBackend`) & `osx-x64` / `win-x64` / `linux-x64` native NuGet RIDs | `M7a` | Shipped desktop backend & NuGet native RID today is macOS Apple Silicon (`osx-arm64`, `AppKit` + `CAMetalLayer`). Windows (`Win32` + `D3D12` + TSF IME + UIA + MediaFoundation + Win32 bridge), Linux (`Wayland`/`X11` + `Vulkan` + IBus/Fcitx + AT-SPI + VA-API + XDG Portals), and corresponding `Ravia.Native.*` RID packages remain for 5-OS parity. |
| Target-neutral `.ravia` boundary for Phase-2 Web | `M7b` | Keep app-level `.ravia` controls (`Ravia.Controls`, `Ravia.Maps`, `Ravia.Video`) free of raw `FrameBuilder` / `wgpu` handles in their public markup contracts so `Ravia.Compiler` can emit both `Ravia.Gpu` (native / `Ravia.WebGpu`) and `Ravia.Web` (Blazor WASM `[JSImport]` + semantic HTML + Tailwind CSS, mapping `M4a`'s `sm:`–`xl:` prefixes 1-to-1 to native CSS `@media`). |
