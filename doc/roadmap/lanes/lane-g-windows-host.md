# Lane G — Windows Desktop Host (`M9a`: Win32, D3D12, WARP/CPU Fallback & VS Extension)

| | |
|---|---|
| **Status** | ⬜ Separate Machine Track — execute on a dedicated Windows (`win-x64` / `win-arm64`) machine (`M9a`) |
| **Execution Host** | Dedicated Windows 11 machine (MSVC / `.NET 11` SDK / Rust `msvc` toolchain / Windows SDK / optional Visual Studio 2022/2026) — **decoupled from macOS `Lanes A–E` and independent `Lane F`** |
| **Owned Paths (Read/Write)** | `native/ravia_native/` *(Windows DirectWrite, D3D12/WARP, and `win-*` targets only)*, `src/Ravia.Host/` *(Win32 `HWND`, TSF IME, CPU bitmap presenter, failure dialog)*, `src/Ravia.Bridge/` *(Win32 bridges, UIA, Windows Hello)*, `src/Ravia.Video/` *(Media Foundation DXGI)*, `src/Ravia.WebView/` *(`WebView2`)*, `src/Ravia.Cli/` *(`ravia doctor` Windows probes & `ravia package windows` `.msix`/Velopack)*, `tools/pack-nuget.sh` / Windows packaging scripts (`Ravia.Native.win-{x64,arm64}`), `tools/vs-extension/`, `tests/Ravia.Tests/LaneG*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneG*Snippets.cs`, and this file |
| **Off-Limits (Read-Only)** | macOS/iOS/Android/Linux host files (`MacOs*`, `Ios*`, `Android*`, `Linux*`), `native/ravia_three/`, `src/Ravia.Three*/`, `tests/Ravia.Three.Tests/`, `doc/roadmap/lanes/lane-f-3d-three.md`, `doc/roadmap/milestones/m10.md` |
| **Master Roadmap** | [`../roadmap.md#m9--windows--linux-desktop-hosts-separate-hardware-gated-track--dedicated-machines--l`](../roadmap.md) · [`../milestones/m14.md`](../milestones/m14.md) |

---

## 1. Windows Step Queue & Checklist (`M9a`)

All Win32 / Windows desktop work previously scattered across `Lanes A, B, D, E` is grouped here as an ordered, self-contained Windows-machine track.

- [ ] **Step `G1` (`M9a.1`) — Native Rust Engine: DirectWrite Fallback, D3D12/HDR & WARP / CPU Adapter Selection**
  - Verify `native/ravia_native` builds cleanly on `x86_64-pc-windows-msvc` and `aarch64-pc-windows-msvc` (default `software-renderer` enabled + `--no-default-features` opt-out cleanly exporting `Unsupported` stubs).
  - Implement lazy `0 B` startup-dirty-RAM OS system-font fallback via **DirectWrite `IDWriteFontFallback`** (CJK, Arabic, Hebrew, Cyrillic, Devanagari, Thai with negative-lookup cache and read-only font mapping).
  - Verify `wgpu` **Direct3D 12** swapchain creation, **DXGI `Rgba16Float` HDR** surface support (wired to `M13` `WindowOptions.EnableEdr`), and `gpu/adapter_select.rs` enumeration for **WARP** (`ForceSystemSoftwareAdapter` + `RaviaGpuSelectionReport`).
  - Verify `SW1`–`SW3` startup policy: hardware D3D12 → WARP where supported → built-in `tiny-skia` CPU fallback with zero `wgpu` initialization when neither D3D12 hardware nor WARP is available.
- [ ] **Step `G2` (`M9a.2`) — Thin Win32 `HWND` Host, TSF IME, Windows 11 Mica/Acrylic & Win32 CPU Presenter**
  - Implement thin Win32 `HWND` `INativeWindowBackend` (`src/Ravia.Host/`): multi-window `IWindowManager`, per-monitor `WM_DPICHANGED`, custom titlebar (`WM_NCHITTEST` hit-testing), Explorer OLE file-drop, keyboard/pointer/wheel/cursor routing, and demand-driven `0.0%` idle CPU message pump.
  - Wire **TSF / `IMM32` IME** composition, candidate window positioning, and dead-key input for `<TextInput>`, `<TextArea>`, and `<RichTextEditor>`.
  - Wire `M13` `WindowOptions.Material` & `<SystemMaterial>` to Windows 11 **`DWMWA_SYSTEMBACKDROP_TYPE` Mica / Acrylic** with `PrefersReducedTransparency` flat-tint fallback and opaque-root idle bypass.
  - Implement **Win32 CPU bitmap presentation** (GDI `BitBlt` / `StretchDIBits` / DIB section onto `HWND` without initializing D3D12) and native Win32 terminal-failure reporting (`TaskDialogIndirect` / `MessageBoxW`), verifying remote desktop (RDP) sessions and GPU-disabled VMs.
- [ ] **Step `G3` (`M9a.3`) — Win32 `Ravia.Bridge`, UIA Accessibility, Media Foundation & `WebView2`**
  - Implement Win32 `Ravia.Bridge` adapters: COM file/folder/save dialogs (`IFileDialog`), Windows Credential Manager (`ISecureStore`), clipboard (`IClipboard`), launcher (`ILauncher`), preferences (`IPreferences`), connectivity (`IConnectivity`), deep links (`IDeepLinkService`), Jump Lists / `Shell_NotifyIcon` tray / native menu bar (`ITrayIcon` / `IMenuBar`), Windows Toast notifications (`INotifications`), and printing (`IPrintService`).
  - Implement **Windows UI Automation (`UIA`)** provider tree over `AccessibilityTreeBuilder` (`IAccessibilityAnnouncer` + semantic roles/states) and **Windows Hello** (`IBiometrics`).
  - Implement **Media Foundation DXGI** zero-copy `<Video>` playback and **`WebView2`** `<WebView>` host (with clean `M14` CPU-mode degradation when GPU rendering is unavailable).
- [ ] **Step `G4` (`M9a.4`) — Windows CLI, `.msix`/Velopack Packaging, NuGet `win-*` RIDs & End-to-End Verification**
  - Extend `ravia doctor` with Windows toolchain probes (MSVC, Windows SDK, `signtool`, WebView2 runtime, D3D12/WARP/CPU renderer diagnostics).
  - Add `ravia package windows` (`.msix` / Velopack NativeAOT bundler with icons, manifest, and signing hooks).
  - Add **`Ravia.Native.win-x64`** and **`Ravia.Native.win-arm64`** to NuGet packaging (`SW4` desktop symbol audit verifying `ravia_native::software::` present by default and `0` symbols under `-p:RaviaEnableSoftwareRenderer=false`).
  - Pass full Windows gates: `make ci` (`>= 90%` coverage, `0 B` steady-state GC), `make aot-check` (`< 45 MiB` GPU idle `phys_footprint`/working set, bounded CPU pixel buffers `<= 64 MiB` @ 4K, `0.0%` idle CPU), and packaged app verification across **Hardware D3D12**, **WARP**, and **forced built-in CPU rendering** without a usable graphics API (typing, scrolling, resize, DPI change, theme swap, secondary window, teardown, and terminal failure dialog).
- [ ] **Step `G5` (`M9a.5`) — Visual Studio 2022/2026 `.ravia` Extension & Learn Documentation**
  - Ship Visual Studio 2022/2026 `.ravia` extension (`tools/vs-extension/`) integrating `Ravia.LanguageServer` (syntax, completions, diagnostics, `#line` debugging) and the Live Visual Tree / Property Inspector / Profiler tool window over `Ravia.Diagnostics` JSON-RPC.
  - Publish Windows host & deployment guides in `learn/` with compile-checked `LaneG*Snippets.cs` (`make docs` clean, `0` warnings).

---

## 2. Copy-Paste Agent Prompt (Dedicated Windows Machine)

```text
You are working as the **Lane G (Windows Desktop Host — M9a)** agent on a dedicated Windows machine in an isolated git worktree (`.worktrees/lane-g`, branch `lane/g-m9a`).

Start by reading, in order:
1. AGENTS.md (and load `ravia-csharp`, `ravia-rust`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, and `implement-review-fix`)
2. doc/roadmap/progress.md
3. doc/roadmap/roadmap.md (M9a scope)
4. doc/roadmap/milestones/m14.md (SW1–SW4 startup policy & CPU fallback contract)
5. doc/roadmap/lanes/lane-g-windows-host.md

Rules & Boundaries:
- Follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls / zero WinUI 3, <= 1,000 LOC per non-test file, >= 90% C# & Rust coverage).
- Never touch Lane F (`native/ravia_three/`, `src/Ravia.Three*/`, `tests/Ravia.Three.Tests/`, `doc/roadmap/lanes/lane-f-3d-three.md`, `doc/roadmap/milestones/m10.md`) or macOS/iOS/Android/Linux host implementations.
- Execute steps G1 → G5 sequentially, running `plan-critique-loop` (`plan-critic` on `gemini-4-neon-high`) + `implementation-readiness-check` (GO) before coding each step, and `fresh-context-review-loop` (dual-lens `gemini-4-neon-high`) + `spec-auditor` after coding.
- Confirm which step (G1–G5) to start before writing code, and never merge/push `main` without explicit operator approval.
```
