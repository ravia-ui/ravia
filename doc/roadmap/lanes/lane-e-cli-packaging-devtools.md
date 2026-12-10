# Lane E — `Ravia.Cli` (`doctor`, `run`, `package`), Icons/Splash & DevTools Profilers

| | |
|---|---|
| **Status** | ⬜ Ready for Wave 1 (after `0.1.0-alpha.3` baseline commit) |
| **Owned Paths (Read/Write)** | `src/Ravia.Cli/`, `src/Ravia.Diagnostics/`, `src/Ravia.Testing/`, `templates/Ravia.Templates/`, `tools/rider-plugin/`, `tools/vscode-extension/`, `tests/Ravia.Tests/LaneE*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneE*Snippets.cs`, and this file |
| **Off-Limits (Read-Only)** | `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.Controls/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `RaviaUi.slnx`, `doc/roadmap/progress.md` |
| **Master Roadmap** | [`../flutter-parity-parallel-roadmap.md`](../flutter-parity-parallel-roadmap.md) |

---

## 1. Wave Queue & Checklist

- [ ] **Wave 1 (`E1` — `M6d.3`): `<RaviaIcon>` & `<RaviaSplashScreen>` Single-SVG Asset Generator + Deterministic CI Golden Font**
  - Add `ravia assets generate` (in `Ravia.Cli`) + optional MSBuild `<RaviaIcon Include="Assets/app-icon.svg" Background="#..." />` & `<RaviaSplashScreen Include="Assets/splash.svg" Background="#..." />` integration using Ravia's existing `SvgImage` / `resvg` headless rasterizer:
    - **iOS:** `Assets.xcassets/AppIcon.appiconset` + `Splash.imageset` + valid `LaunchScreen.storyboard` (fixing the dangling `UILaunchStoryboardName = LaunchScreen` in `templates/Ravia.Templates`).
    - **Android:** `mipmap-*` adaptive foreground/background PNGs + `mipmap-anydpi-v26/ic_launcher.xml` + Android 12+ `values-v31/styles.xml` `android:windowSplashScreenAnimatedIcon`.
    - **macOS:** Multi-resolution `.iconset` / `.icns` app icon.
  - Bundle a permissive open-source UI metric-consistent font (e.g., Inter subset / OFL-1.1) inside `Ravia.Testing` (`RaviaTestHost` opt-out-able default) so golden PNG screenshot assertions produce identical pixels across macOS, Linux, and Windows CI machines.
- [ ] **Wave 2 (`E2` — `M8d.1`): `ravia doctor` Environment Checker & `ravia package` macOS `.app` / `.dmg` / Notarization Bundler**
  - **`ravia doctor` (`--json` + human report):** Validate `.NET 11` SDK & `ios`/`android` workloads, Xcode & Simulator runtimes, Android SDK/NDK/JDK & hardware-accelerated Vulkan AVD (`Ravia_Fast_API35`), `adb` / `iproxy`, and optional `cargo` / `uniffi-bindgen-cs` versions with actionable fix commands.
  - **`ravia package macos`:** Wrap `dotnet publish -c Release` NativeAOT output into a complete macOS **`<AppName>.app`** bundle (`Contents/MacOS`, `Contents/Resources/*.icns`, `Contents/Frameworks` for `<RaviaRustCrate>` / Swift `.xcframework`s, generated `Info.plist` with `NSHighResolutionCapable`, entitlements, ad-hoc or Developer ID `codesign`, optional `xcrun notarytool` + `stapler`, and `.dmg` / `.pkg` archive creation—fixing unbundled `UNUserNotificationCenter` `RequiresAppBundle` out of the box!).
- [ ] **Wave 3 (`E3` — `M8d.2`): `ravia run --watch` Unified Dev Loop, DevTools Frame/VRAM/Network Profilers & OS Dialog E2E Helpers**
  - **`ravia run [-t macos|ios|android|web] [--device <id>] [--watch]`:** 1-command build, simulator/device launch, automatic `adb forward` / `iproxy` diagnostics tunnel, log streaming, and stateful Hot Reload delta driver from Terminal or VS Code.
  - **IDE & `Ravia.Diagnostics` Profilers:** Frame-phase timing (`Render()` vs `Taffy` vs text shaping vs `wgpu` submit) & memoization-miss attribution ("Why did this component re-render?"), live GPU VRAM breakdown (Glyph/Emoji/Image Atlases, Standalone Textures, `<GpuViewport>`s, `<Video>`), Debug-only `HttpClient` `DelegatingHandler` network inspector in Rider & VS Code panels, and `ravia analyze-size` NativeAOT binary/asset attribution.
  - **OS System-Dialog E2E Helpers (`Patrol` Parity):** Extend `ravia devices` + `RaviaRemoteDriver` with `XCUITest` / `simctl` and `uiautomator` system-alert tap/dismiss helpers for end-to-end permission/OAuth/share flows.

---

## 2. Copy-Paste Agent Prompts

### Wave 1 Prompt (`E1` — `<RaviaIcon>` / `<RaviaSplashScreen>` Generator & Bundled CI Golden Font)

```text
You are working as the **Lane E (CLI, Templates, Packaging & Testing)** agent in an isolated git worktree of Ravia UI. Other agents are working concurrently in other worktrees on this same Mac.

Start by reading, in order:
1. AGENTS.md (and load the `ravia-csharp` skill)
2. doc/roadmap/flutter-parity-parallel-roadmap.md
3. doc/roadmap/lanes/README.md
4. doc/roadmap/lanes/lane-e-cli-packaging-devtools.md
5. src/Ravia.Cli/, src/Ravia.Testing/, templates/Ravia.Templates/

Strict Multi-Agent Lane Boundaries:
- You may ONLY edit files under `src/Ravia.Cli/`, `src/Ravia.Testing/`, `templates/Ravia.Templates/`, new `tests/Ravia.Tests/LaneEW1AssetsAndGoldenFontTests.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneEW1Snippets.cs`, a dedicated Learn doc page, and `doc/roadmap/lanes/lane-e-cli-packaging-devtools.md`.
- Do NOT edit `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.Controls/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.
- Run fast scoped tests ONLY (`dotnet test tests/Ravia.Tests/Ravia.Tests.csproj --filter LaneEW1`). Do NOT run full `make ci` or `make aot-check` concurrently.

Your Task (Wave 1 — Slice E1: `<RaviaIcon>` & `<RaviaSplashScreen>` Single-SVG Generator + Bundled CI Golden Font):
1. Run `plan-critique-loop` to write and lock `doc/plans/lane-e-w1-icons-splash-golden-font.plan.md` covering `ravia assets` SVG-to-platform rasterization (`resvg` via `RaviaGpuContext`), iOS `AppIcon.appiconset` + `LaunchScreen.storyboard` (fixing `templates/Ravia.Templates`'s missing storyboard!), Android adaptive launcher icons + API 31+ `windowSplashScreenAnimatedIcon`, macOS `.icns` packing, and bundling an Apache-2.0/OFL deterministic test font in `Ravia.Testing` (`0 B` impact on production apps).
2. Implement `E1` (`<= 1,000` LOC per non-test file, zero warnings), verify generated iOS/Android/macOS asset structures & deterministic golden rendering in unit tests, run `implement-review-fix` (scoped to Lane E tests), tick `E1` in `lane-e-cli-packaging-devtools.md`, and stop for coordinator serial merge.
```

### Wave 2 Prompt (`E2` — `ravia doctor` & `ravia package` macOS `.app` / `.dmg` Bundler)

```text
You are working as the **Lane E (CLI & Packaging)** agent in an isolated git worktree of Ravia UI (`E1` is merged on `main`).

Read `AGENTS.md` (`ravia-csharp`), `doc/roadmap/flutter-parity-parallel-roadmap.md`, `doc/roadmap/lanes/README.md`, and `doc/roadmap/lanes/lane-e-cli-packaging-devtools.md`. Respect Lane E's directory boundaries and scoped-test rules.

Your Task (Wave 2 — Slice E2: `ravia doctor` & `ravia package macos` `.app`/`.dmg`/Notarize Bundler):
1. Run `plan-critique-loop` for `doc/plans/lane-e-w2-doctor-and-macos-bundler.plan.md` covering `ravia doctor` (`--json` + human diagnostics for .NET 11 workloads, Xcode, Android SDK/NDK/JDK/Vulkan AVD, `adb`/`iproxy`, Rust/`uniffi`) and `ravia package macos` (assembling a signed NativeAOT `<App>.app` bundle with `.icns`, `Info.plist`, `Contents/Frameworks` transitive dylibs/XCFrameworks, entitlements, `codesign`, optional `notarytool`, and `.dmg` creation).
2. Implement with injectable process-runner unit tests (`>= 90%` coverage), verify packaging a real NativeAOT sample into `<Sample>.app` + `--smoke-check`, update `lane-e-cli-packaging-devtools.md`, and stop for coordinator serial merge.
```

### Wave 3 Prompt (`E3` — `ravia run --watch`, DevTools Profilers & OS Dialog E2E Helpers)

```text
You are working as the **Lane E (CLI & IDE DevTools)** agent in an isolated git worktree of Ravia UI (`E2` is merged on `main`).

Read `AGENTS.md` (`ravia-csharp`), `doc/roadmap/flutter-parity-parallel-roadmap.md`, `doc/roadmap/lanes/README.md`, and `doc/roadmap/lanes/lane-e-cli-packaging-devtools.md`.

Your Task (Wave 3 — Slice E3: `ravia run --watch`, DevTools Frame/VRAM/Network Profilers & OS Dialog E2E):
1. Run `plan-critique-loop` for `doc/plans/lane-e-w3-run-watch-and-profilers.plan.md` covering `ravia run --watch`, zero-Release-overhead `Ravia.Diagnostics` frame-phase/memoization-miss/VRAM/HTTP telemetry + Rider & VS Code UI tabs, `ravia analyze-size`, and `XCUITest`/`uiautomator` OS permission-dialog helpers.
2. Implement, verify with `dotnet test` + `make test-ide`, update `lane-e-cli-packaging-devtools.md`, and stop for coordinator serial merge.
```
