# Lane G — Windows Desktop Host (`M9a`: Win32, D3D12, WARP/CPU Fallback & VS Extension)

| | |
|---|---|
| **Status** | ⬜ [G-arm64](lane-g-arm64-windows.md) leads implementation after M9.1. [G-x64](lane-g-x64-windows.md) awaits hardware. |
| **Execution Host** | Dedicated Windows 11 machine (MSVC / `.NET 11` SDK / Rust `msvc` toolchain / Windows SDK / optional Visual Studio 2022/2026) — independent after the [M9.1 handoff](../milestones/m9.md) |
| **M9 design reading** | [Surfaces](../design/m9/surfaces.md) · [Hosting](../design/m9/hosting.md) · [Extensions](../design/m9/extensions.md) · [Builds](../design/m9/builds.md) |
| **Owned Paths (Read/Write)** | `src/Ravia.Host.Windows/`, `src/Ravia.Bridge.Windows/`, `src/Ravia.Video.Windows/`, `src/Ravia.WebView.Windows/`, `src/Ravia.Native.win-*/`, `native/ravia_native/src/platform/windows/`, `src/Ravia.Cli/Platforms/Windows/`, `tools/windows/`, `tests/Ravia.Host.Windows.Tests/`, Windows Learn guides, `LaneG*Snippets.cs`, `tools/vs-extension/`, and this file |
| **Off-Limits (Read-Only)** | Shared runtime, bridge contracts, ABI, CLI router, root build/pack files, macOS/iOS/Android/Linux host files (`MacOs*`, `Ios*`, `Android*`, `Linux*`), `native/ravia_three/`, `src/Ravia.Three*/`, `tests/Ravia.Three.Tests/`, `doc/roadmap/lanes/lane-f-3d-three.md`, `doc/roadmap/milestones/m10.md` |
| **Master Roadmap** | [M9 scope](../roadmap.md#m9--platform-isolation-native-plugins-and-desktop-hosts--l) · [`../milestones/m14.md`](../milestones/m14.md) |

---

## 1. Windows Step Queue & Checklist (`M9a`)

Follow the [M9 handoff](../milestones/m9.md) and [ownership rules](README.md#m9-integration-windows). Prepare the ARM64 toolchain now. Start G1 on ARM64 from verified M9.1. Follow the numbered steps per machine. Missing x64 results never block the next ARM64 step. Share one Windows host across x64 and ARM64. Record separate results for both.

- [ ] **Step `G1` (`M9a.1`) — Native Rust Engine: DirectWrite Fallback, D3D12/HDR & WARP / CPU Adapter Selection**
  - Verify `native/ravia_native` builds cleanly on `aarch64-pc-windows-msvc` first and later on `x86_64-pc-windows-msvc` in its own queue (default `software-renderer` enabled + `--no-default-features` opt-out cleanly exporting `Unsupported` stubs).
  - Implement lazy `0 B` startup-dirty-RAM OS system-font fallback via **DirectWrite `IDWriteFontFallback`** (CJK, Arabic, Hebrew, Cyrillic, Devanagari, Thai with negative-lookup cache and read-only font mapping).
  - Verify `wgpu` **Direct3D 12** swapchain creation, **DXGI `Rgba16Float` HDR** surface support (wired to `M13` `WindowOptions.EnableEdr`), and `gpu/adapter_select.rs` enumeration for **WARP** (`ForceSystemSoftwareAdapter` + `RaviaGpuSelectionReport`).
  - Verify `SW1`–`SW3` startup policy: hardware D3D12 → WARP where supported → built-in `tiny-skia` CPU fallback with zero `wgpu` initialization when neither D3D12 hardware nor WARP is available.
- [ ] **Step `G2` (`M9a.2`) — Thin Win32 `HWND` Host, TSF IME, Windows 11 Mica/Acrylic & Win32 CPU Presenter**
  - Implement thin Win32 `HWND` `INativeWindowBackend` (`src/Ravia.Host.Windows/`): multi-window `IWindowManager`, per-monitor `WM_DPICHANGED`, custom titlebar (`WM_NCHITTEST` hit-testing), Explorer OLE file-drop, keyboard/pointer/wheel/cursor routing, and demand-driven `0.0%` idle CPU message pump.
  - Wire **TSF / `IMM32` IME** composition, candidate window positioning, and dead-key input for `<TextInput>`, `<TextArea>`, and `<RichTextEditor>`.
  - Wire `M13` `WindowOptions.Material` & `<SystemMaterial>` to Windows 11 **`DWMWA_SYSTEMBACKDROP_TYPE` Mica / Acrylic** with `PrefersReducedTransparency` flat-tint fallback and opaque-root idle bypass.
  - Implement **Win32 CPU bitmap presentation** (GDI `BitBlt` / `StretchDIBits` / DIB section onto `HWND` without initializing D3D12) and native Win32 terminal-failure reporting (`TaskDialogIndirect` / `MessageBoxW`), verifying remote desktop (RDP) sessions and GPU-disabled VMs.
- [ ] **Step `G3` (`M9a.3`) — Win32 `Ravia.Bridge`, UIA Accessibility, Media Foundation & `WebView2`**
  - Implement typed host access and `WindowsNativeViewAdapter<TProps>` where supported. Exercise an app service, native control lifecycle and capability fallback through public APIs. Verify the M9c fixture when available, with final evidence in M9d.
  - Implement Win32 `Ravia.Bridge` adapters: COM file/folder/save dialogs (`IFileDialog`), Windows Credential Manager (`ISecureStore`), clipboard (`IClipboard`), launcher (`ILauncher`), preferences (`IPreferences`), connectivity (`IConnectivity`), deep links (`IDeepLinkService`), Jump Lists / `Shell_NotifyIcon` tray / native menu bar (`ITrayIcon` / `IMenuBar`), Windows Toast notifications (`INotifications`), and printing (`IPrintService`).
  - Implement **Windows UI Automation (`UIA`)** provider tree over `AccessibilityTreeBuilder` (`IAccessibilityAnnouncer` + semantic roles/states) and **Windows Hello** (`IBiometrics`).
  - Implement **Media Foundation DXGI** zero-copy `<Video>` playback and **`WebView2`** `<WebView>` host (with clean `M14` CPU-mode degradation when GPU rendering is unavailable).
- [ ] **Step `G4` (`M9a.4`) — Windows CLI, `.msix`/Velopack Packaging, NuGet `win-*` RIDs & End-to-End Verification**
  - Extend `ravia doctor` with Windows toolchain probes (MSVC, Windows SDK, `signtool`, WebView2 runtime, D3D12/WARP/CPU renderer diagnostics).
  - Add `ravia package windows` (`.msix` / Velopack NativeAOT bundler with icons, manifest, and signing hooks).
  - Add **`Ravia.Native.win-arm64`** first and later **`Ravia.Native.win-x64`** on its own runner to NuGet packaging (`SW4` desktop symbol audit verifying `ravia_native::software::` present by default and `0` symbols under `-p:RaviaEnableSoftwareRenderer=false`).
  - Pass full Windows gates: `make ci` (`>= 90%` coverage, `0 B` steady-state GC), `make aot-check` (`< 45 MiB` GPU idle `phys_footprint`/working set, bounded CPU pixel buffers `<= 64 MiB` @ 4K, `0.0%` idle CPU), and packaged app verification across **Hardware D3D12**, **WARP**, and **forced built-in CPU rendering** without a usable graphics API (typing, scrolling, resize, DPI change, theme swap, secondary window, teardown, and terminal failure dialog).
- [ ] **Step `G5` (`M9a.5`) — Visual Studio 2022/2026 `.ravia` Extension & Learn Documentation**
  - Ship Visual Studio 2022/2026 `.ravia` extension (`tools/vs-extension/`) integrating `Ravia.LanguageServer` (syntax, completions, diagnostics, `#line` debugging) and the Live Visual Tree / Property Inspector / Profiler tool window over `Ravia.Diagnostics` JSON-RPC.
  - Publish Windows host & deployment guides in `learn/` with compile-checked `LaneG*Snippets.cs` (`make docs` clean, `0` warnings).

---

## 2. Machine ownership and handoff

This page owns the OS contract. Use the launch prompt in the matching machine document. The step numbers identify features, never processors.

| Queue | Start | Responsibility |
|---|---|---|
| [G-arm64](lane-g-arm64-windows.md) | Hardware available, implementation after verified M9.1 | OS integration lead. Deliver the entire shared host, native integration, win-arm64 package and tests without waiting for x64. |
| [G-x64](lane-g-x64-windows.md) | Native x64 machine available and M9.1 verified | Build from the latest verified shared work, contribute assigned features or fixes, own win-x64 packaging and native verification. |

The ARM64 lead updates this page. Each machine updates its own queue. After each integrated step, record the SHA, test commands, available features, remaining gaps and next unowned paths. If x64 arrives mid-step it can run earlier cases immediately. Before sharing implementation, record a disjoint file assignment and base here. Merge serially and rerun affected cases on every available architecture. Keep a single `Ravia.Host.Windows` project. Escalate shared ABI, runtime and build changes to A/D/E.

**Current assignment** — All common OS paths belong to G-arm64. No x64 work has been delegated. The x64 package, tests and machine report belong to G-x64.

## 3. Coverage by architecture

Use the checkboxes in §1 for shared implementation. Track native validation separately below with revision and evidence links. An architecture may progress without the other. Only report full OS parity when all applicable checks pass on both. Recheck stale evidence after a shared fix. Unavailable device evidence stays pending.

| Feature | Shared implementation | win-arm64 | win-x64 |
|---|---|---|---|
| Engine, ABI and fonts | Pending | Pending | Awaiting hardware |
| GPU and system software fallback | Pending | Pending | Awaiting hardware |
| CPU presentation and recovery | Pending | Pending | Awaiting hardware |
| Window lifecycle, DPI and input | Pending | Pending | Awaiting hardware |
| IME and accessibility | Pending | Pending | Awaiting hardware |
| Services, media and native views | Pending | Pending | Awaiting hardware |
| Explicit plugin registration | Pending | Pending | Awaiting hardware |
| Generated plugin installation after M9c.3 | Pending | Pending | Awaiting hardware |
| NativeAOT, package and clean consumer | Pending | Pending | Awaiting hardware |
| Allocation, idle and performance gates | Pending | Pending | Awaiting hardware |
| Visual Studio and Learn | Pending | Pending | Awaiting hardware |

## 4. Integration record

| Step | Shared SHA | Evidence and open cases | Delegated paths and owner |
|---|---|---|---|
| G1 | Pending | Pending | None |
| G2 | Pending | Pending | None |
| G3 | Pending | Pending | None |
| G4 | Pending | Pending | None |
| G5 | Pending | Pending | None |
