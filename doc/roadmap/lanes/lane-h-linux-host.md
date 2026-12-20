# Lane H — Linux Desktop Host (`M9b`: Wayland/X11, Vulkan, Lavapipe/CPU Fallback & Portals)

| | |
|---|---|
| **Status** | ⬜ [H-arm64](lane-h-arm64-linux.md) leads implementation after M9.1. [H-x64](lane-h-x64-linux.md) awaits hardware. |
| **Execution Host** | Dedicated Linux machine (Wayland + X11 session, Vulkan + optional Mesa Lavapipe, `.NET 11` SDK, Rust toolchain, `clang`/`lld`, `pkg-config`, `fontconfig`, `libdbus`/XDG Portals) — independent after the [M9.1 handoff](../milestones/m9.md) |
| **M9 design reading** | [Surfaces](../design/m9/surfaces.md) · [Hosting](../design/m9/hosting.md) · [Extensions](../design/m9/extensions.md) · [Builds](../design/m9/builds.md) |
| **Owned Paths (Read/Write)** | `src/Ravia.Host.Linux/`, `src/Ravia.Bridge.Linux/`, `src/Ravia.Video.Linux/`, `src/Ravia.WebView.Linux/`, `src/Ravia.Native.linux-*/`, `native/ravia_native/src/platform/linux/`, `src/Ravia.Cli/Platforms/Linux/`, `tools/linux/`, `tests/Ravia.Host.Linux.Tests/`, Linux Learn guides, `LaneH*Snippets.cs`, and this file |
| **Off-Limits (Read-Only)** | Shared runtime, bridge contracts, ABI, CLI router, root build/pack files, macOS/iOS/Android/Windows host files (`MacOs*`, `Ios*`, `Android*`, `Win32*`), `native/ravia_three/`, `src/Ravia.Three*/`, `tests/Ravia.Three.Tests/`, `doc/roadmap/lanes/lane-f-3d-three.md`, `doc/roadmap/milestones/m10.md` |
| **Master Roadmap** | [M9 scope](../roadmap.md#m9--platform-isolation-native-plugins-and-desktop-hosts--l) · [`../milestones/m14.md`](../milestones/m14.md) |

---

## 1. Linux Step Queue & Checklist (`M9b`)

Follow the [M9 handoff](../milestones/m9.md) and [ownership rules](README.md#m9-integration-windows). Prepare the ARM64 toolchain now. Start H1 on ARM64 from verified M9.1. Follow the numbered steps per machine. Missing x64 results never block the next ARM64 step. Share one Linux host across x64 and ARM64. Record separate results for both.

- [ ] **Step `H1` (`M9b.1`) — Native Rust Engine: Fontconfig Fallback, Vulkan & Mesa Lavapipe / CPU Adapter Selection**
  - Verify `native/ravia_native` builds cleanly on `aarch64-unknown-linux-gnu` first and later on `x86_64-unknown-linux-gnu` in its own queue (default `software-renderer` enabled + `--no-default-features` opt-out cleanly exporting `Unsupported` stubs).
  - Implement lazy `0 B` startup-dirty-RAM OS system-font fallback via **Fontconfig** (CJK, Arabic, Hebrew, Cyrillic, Devanagari, Thai with negative-lookup cache and read-only `mmap`).
  - Verify `wgpu` **Vulkan** swapchain creation on Wayland and X11, and `gpu/adapter_select.rs` enumeration for **Mesa Lavapipe** (`ForceSystemSoftwareAdapter` + `RaviaGpuSelectionReport`).
  - Verify `SW1`–`SW3` startup policy: hardware Vulkan → Mesa Lavapipe where installed → built-in `tiny-skia` CPU fallback with zero `wgpu` initialization when no usable Vulkan ICD/driver exists.
- [ ] **Step `H2` (`M9b.2`) — Thin Wayland (`xdg-shell`) / X11 Host, IBus/Fcitx IME, Compositor Blur & CPU Presenter**
  - Implement thin **Wayland (`xdg-shell`)** and **X11** `INativeWindowBackend` (`src/Ravia.Host.Linux/`): multi-window `IWindowManager`, fractional/HiDPI scaling, custom titlebar / CSD hit-testing, file drag-and-drop (`wl_data_device` / XDND), keyboard/pointer/wheel/cursor routing, and demand-driven `0.0%` idle CPU `poll`/`epoll` loop.
  - Wire **IBus / Fcitx** IME (`zwp_text_input_v3` / XIM) composition and pre-edit for `<TextInput>`, `<TextArea>`, and `<RichTextEditor>`.
  - Wire `M13` `WindowOptions.Material` & `<SystemMaterial>` to Wayland **`ext-background-effect-v1` / compositor blur** with `PrefersReducedTransparency` flat-tint fallback and opaque-root idle bypass.
  - Implement **Linux CPU bitmap presentation** (Wayland `wl_shm` / X11 `XImage` + `MIT-SHM` without initializing Vulkan) and native desktop terminal-failure reporting (stderr + desktop dialog fallback), tested cleanly with no usable Vulkan driver (`VK_ICD_FILENAMES=/dev/null`).
- [ ] **Step `H3` (`M9b.3`) — Linux XDG Desktop Portals `Ravia.Bridge`, AT-SPI Accessibility, `VA-API` & `WebKitGTK`**
  - Implement typed host access and `LinuxNativeViewAdapter<TProps>` where supported. Exercise an app service, native control lifecycle and capability fallback through public APIs. Verify the M9c fixture when available, with final evidence in M9d.
  - Implement Linux `Ravia.Bridge` adapters via **XDG Desktop Portals / D-Bus**: file/folder/save chooser (`IFileDialog`), Secret Service (`ISecureStore`), desktop notifications (`INotifications`), `StatusNotifierItem` tray (`ITrayIcon`), clipboard (Wayland/X11 selection `IClipboard`), launcher (`ILauncher`), preferences (`IPreferences`), connectivity (`IConnectivity`), deep links (`IDeepLinkService`), and printing (`IPrintService`).
  - Implement **`AT-SPI`** accessibility tree over `AccessibilityTreeBuilder` (`IAccessibilityAnnouncer` + semantic roles/states).
  - Implement **`VA-API` / DMA-BUF** zero-copy `<Video>` playback and **`WebKitGTK`** `<WebView>` host (with clean `M14` CPU-mode degradation when GPU rendering is unavailable).
- [ ] **Step `H4` (`M9b.4`) — Linux CLI, `AppImage`/Flatpak Packaging, NuGet `linux-*` (+ Secondary x64) RIDs & End-to-End Verification**
  - Extend `ravia doctor` with Linux toolchain probes (Wayland/X11, Vulkan ICD / Lavapipe, `fontconfig`, XDG Portals, `VA-API`, `WebKitGTK`, `AppImage`/Flatpak tools, CPU fallback probe).
  - Add `ravia package linux` (`.desktop` entry + `AppImage` and Flatpak NativeAOT bundlers).
  - Add **`Ravia.Native.linux-arm64`** first and later **`Ravia.Native.linux-x64`** on its own runner (request secondary android-x64 and osx-x64 CI checks through E) to NuGet packaging with `SW4` desktop symbol audits (`ravia_native::software::` present by default, `0` symbols under `-p:RaviaEnableSoftwareRenderer=false`).
  - Pass full Linux gates: `make ci` (`>= 90%` coverage, `0 B` steady-state GC), `make aot-check` (`< 45 MiB` GPU idle, bounded CPU pixel buffers `<= 64 MiB` @ 4K, `0.0%` idle CPU), packaged app verification across **Hardware Vulkan**, **Mesa Lavapipe**, and **forced built-in CPU rendering** with no usable Vulkan driver, and Linux Learn guides + `LaneH*Snippets.cs` (`make docs` clean, `0` warnings).

---

## 2. Machine ownership and handoff

This page owns the OS contract. Use the launch prompt in the matching machine document. The step numbers identify features, never processors.

| Queue | Start | Responsibility |
|---|---|---|
| [H-arm64](lane-h-arm64-linux.md) | Hardware available, implementation after verified M9.1 | OS integration lead. Deliver the entire shared host, native integration, linux-arm64 package and tests without waiting for x64. |
| [H-x64](lane-h-x64-linux.md) | Native x64 machine available and M9.1 verified | Build from the latest verified shared work, contribute assigned features or fixes, own linux-x64 packaging and native verification. |

The ARM64 lead updates this page. Each machine updates its own queue. After each integrated step, record the SHA, test commands, available features, remaining gaps and next unowned paths. If x64 arrives mid-step it can run earlier cases immediately. Before sharing implementation, record a disjoint file assignment and base here. Merge serially and rerun affected cases on every available architecture. Keep a single `Ravia.Host.Linux` project. Escalate shared ABI, runtime and build changes to A/D/E.

**Current assignment** — All common OS paths belong to H-arm64. No x64 work has been delegated. The x64 package, tests and machine report belong to H-x64.

## 3. Coverage by architecture

Use the checkboxes in §1 for shared implementation. Track native validation separately below with revision and evidence links. An architecture may progress without the other. Only report full OS parity when all applicable checks pass on both. Recheck stale evidence after a shared fix. Unavailable device evidence stays pending.

| Feature | Shared implementation | linux-arm64 | linux-x64 |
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
| Wayland session | Pending | Pending | Awaiting hardware |
| X11 session | Pending | Pending | Awaiting hardware |
| Learn | Pending | Pending | Awaiting hardware |

## 4. Integration record

| Step | Shared SHA | Evidence and open cases | Delegated paths and owner |
|---|---|---|---|
| H1 | Pending | Pending | None |
| H2 | Pending | Pending | None |
| H3 | Pending | Pending | None |
| H4 | Pending | Pending | None |
