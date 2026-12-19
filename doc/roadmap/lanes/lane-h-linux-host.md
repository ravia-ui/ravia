# Lane H — Linux Desktop Host (`M9b`: Wayland/X11, Vulkan, Lavapipe/CPU Fallback & Portals)

| | |
|---|---|
| **Status** | ⬜ Separate Machine Track — execute on a dedicated Linux (`linux-x64` / `linux-arm64`) machine (`M9b`) |
| **Execution Host** | Dedicated Linux machine (Wayland + X11 session, Vulkan + optional Mesa Lavapipe, `.NET 11` SDK, Rust toolchain, `clang`/`lld`, `pkg-config`, `fontconfig`, `libdbus`/XDG Portals) — **decoupled from macOS `Lanes A–E`, Windows `Lane G`, and independent `Lane F`** |
| **Owned Paths (Read/Write)** | `native/ravia_native/` *(Linux Fontconfig, Vulkan/Lavapipe, and `linux-*` targets only)*, `src/Ravia.Host/` *(Wayland/X11 `INativeWindowBackend`, IBus/Fcitx IME, `wl_shm`/`XImage` CPU presenter, failure dialog)*, `src/Ravia.Bridge/` *(XDG Desktop Portals, AT-SPI, Secret Service, tray)*, `src/Ravia.Video/` *(`VA-API`/DMA-BUF)*, `src/Ravia.WebView/` *(`WebKitGTK`)*, `src/Ravia.Cli/` *(`ravia doctor` Linux probes & `ravia package linux` `.desktop`/`AppImage`/Flatpak)*, `tools/pack-nuget.sh` / Linux packaging scripts (`Ravia.Native.linux-{x64,arm64}` + `android-x64`/`osx-x64` CI RIDs), `tests/Ravia.Tests/LaneH*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneH*Snippets.cs`, and this file |
| **Off-Limits (Read-Only)** | macOS/iOS/Android/Windows host files (`MacOs*`, `Ios*`, `Android*`, `Win32*`), `native/ravia_three/`, `src/Ravia.Three*/`, `tests/Ravia.Three.Tests/`, `doc/roadmap/lanes/lane-f-3d-three.md`, `doc/roadmap/milestones/m10.md` |
| **Master Roadmap** | [`../roadmap.md#m9--windows--linux-desktop-hosts-separate-hardware-gated-track--dedicated-machines--l`](../roadmap.md) · [`../milestones/m14.md`](../milestones/m14.md) |

---

## 1. Linux Step Queue & Checklist (`M9b`)

All Linux desktop work previously scattered across `Lanes A, D, E` is grouped here as an ordered, self-contained Linux-machine track.

- [ ] **Step `H1` (`M9b.1`) — Native Rust Engine: Fontconfig Fallback, Vulkan & Mesa Lavapipe / CPU Adapter Selection**
  - Verify `native/ravia_native` builds cleanly on `x86_64-unknown-linux-gnu` and `aarch64-unknown-linux-gnu` (default `software-renderer` enabled + `--no-default-features` opt-out cleanly exporting `Unsupported` stubs).
  - Implement lazy `0 B` startup-dirty-RAM OS system-font fallback via **Fontconfig** (CJK, Arabic, Hebrew, Cyrillic, Devanagari, Thai with negative-lookup cache and read-only `mmap`).
  - Verify `wgpu` **Vulkan** swapchain creation on Wayland and X11, and `gpu/adapter_select.rs` enumeration for **Mesa Lavapipe** (`ForceSystemSoftwareAdapter` + `RaviaGpuSelectionReport`).
  - Verify `SW1`–`SW3` startup policy: hardware Vulkan → Mesa Lavapipe where installed → built-in `tiny-skia` CPU fallback with zero `wgpu` initialization when no usable Vulkan ICD/driver exists.
- [ ] **Step `H2` (`M9b.2`) — Thin Wayland (`xdg-shell`) / X11 Host, IBus/Fcitx IME, Compositor Blur & CPU Presenter**
  - Implement thin **Wayland (`xdg-shell`)** and **X11** `INativeWindowBackend` (`src/Ravia.Host/`): multi-window `IWindowManager`, fractional/HiDPI scaling, custom titlebar / CSD hit-testing, file drag-and-drop (`wl_data_device` / XDND), keyboard/pointer/wheel/cursor routing, and demand-driven `0.0%` idle CPU `poll`/`epoll` loop.
  - Wire **IBus / Fcitx** IME (`zwp_text_input_v3` / XIM) composition and pre-edit for `<TextInput>`, `<TextArea>`, and `<RichTextEditor>`.
  - Wire `M13` `WindowOptions.Material` & `<SystemMaterial>` to Wayland **`ext-background-effect-v1` / compositor blur** with `PrefersReducedTransparency` flat-tint fallback and opaque-root idle bypass.
  - Implement **Linux CPU bitmap presentation** (Wayland `wl_shm` / X11 `XImage` + `MIT-SHM` without initializing Vulkan) and native desktop terminal-failure reporting (stderr + desktop dialog fallback), tested cleanly with no usable Vulkan driver (`VK_ICD_FILENAMES=/dev/null`).
- [ ] **Step `H3` (`M9b.3`) — Linux XDG Desktop Portals `Ravia.Bridge`, AT-SPI Accessibility, `VA-API` & `WebKitGTK`**
  - Implement Linux `Ravia.Bridge` adapters via **XDG Desktop Portals / D-Bus**: file/folder/save chooser (`IFileDialog`), Secret Service (`ISecureStore`), desktop notifications (`INotifications`), `StatusNotifierItem` tray (`ITrayIcon`), clipboard (Wayland/X11 selection `IClipboard`), launcher (`ILauncher`), preferences (`IPreferences`), connectivity (`IConnectivity`), deep links (`IDeepLinkService`), and printing (`IPrintService`).
  - Implement **`AT-SPI`** accessibility tree over `AccessibilityTreeBuilder` (`IAccessibilityAnnouncer` + semantic roles/states).
  - Implement **`VA-API` / DMA-BUF** zero-copy `<Video>` playback and **`WebKitGTK`** `<WebView>` host (with clean `M14` CPU-mode degradation when GPU rendering is unavailable).
- [ ] **Step `H4` (`M9b.4`) — Linux CLI, `AppImage`/Flatpak Packaging, NuGet `linux-*` (+ Secondary x64) RIDs & End-to-End Verification**
  - Extend `ravia doctor` with Linux toolchain probes (Wayland/X11, Vulkan ICD / Lavapipe, `fontconfig`, XDG Portals, `VA-API`, `WebKitGTK`, `AppImage`/Flatpak tools, CPU fallback probe).
  - Add `ravia package linux` (`.desktop` entry + `AppImage` and Flatpak NativeAOT bundlers).
  - Add **`Ravia.Native.linux-x64`** and **`Ravia.Native.linux-arm64`** (plus secondary CI RIDs **`Ravia.Native.android-x64`** for x86_64 Android emulators and **`Ravia.Native.osx-x64`** where applicable) to NuGet packaging with `SW4` desktop symbol audits (`ravia_native::software::` present by default, `0` symbols under `-p:RaviaEnableSoftwareRenderer=false`).
  - Pass full Linux gates: `make ci` (`>= 90%` coverage, `0 B` steady-state GC), `make aot-check` (`< 45 MiB` GPU idle, bounded CPU pixel buffers `<= 64 MiB` @ 4K, `0.0%` idle CPU), packaged app verification across **Hardware Vulkan**, **Mesa Lavapipe**, and **forced built-in CPU rendering** with no usable Vulkan driver, and Linux Learn guides + `LaneH*Snippets.cs` (`make docs` clean, `0` warnings).

---

## 2. Copy-Paste Agent Prompt (Dedicated Linux Machine)

```text
You are working as the **Lane H (Linux Desktop Host — M9b)** agent on a dedicated Linux machine in an isolated git worktree (`.worktrees/lane-h`, branch `lane/h-m9b`).

Start by reading, in order:
1. AGENTS.md (and load `ravia-csharp`, `ravia-rust`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, and `implement-review-fix`)
2. doc/roadmap/progress.md
3. doc/roadmap/roadmap.md (M9b scope)
4. doc/roadmap/milestones/m14.md (SW1–SW4 startup policy & CPU fallback contract)
5. doc/roadmap/lanes/lane-h-linux-host.md

Rules & Boundaries:
- Follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, <= 1,000 LOC per non-test file, >= 90% C# & Rust coverage).
- Never touch Lane F (`native/ravia_three/`, `src/Ravia.Three*/`, `tests/Ravia.Three.Tests/`, `doc/roadmap/lanes/lane-f-3d-three.md`, `doc/roadmap/milestones/m10.md`) or macOS/iOS/Android/Windows host implementations.
- Execute steps H1 → H4 sequentially, running `plan-critique-loop` (`plan-critic` on `gemini-4-neon-high`) + `implementation-readiness-check` (GO) before coding each step, and `fresh-context-review-loop` (dual-lens `gemini-4-neon-high`) + `spec-auditor` after coding.
- Confirm which step (H1–H4) to start before writing code, and never merge/push `main` without explicit operator approval.
```
