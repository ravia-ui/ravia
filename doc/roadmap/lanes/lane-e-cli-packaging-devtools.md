# Lane E — `Ravia.Cli` (`doctor`, `run`, `package`), Icons/Splash & DevTools Profilers

| | |
|---|---|
| **Status** | ⬜ M15 queued · ✅ Complete through `M14` (`E1`–`E7b`, closes `M12`, `M13` & `M14`) — all macOS/iOS/Android/Web/headless slices shipped on `main` (Windows & Linux packaging moved to [Lane G](lane-g-windows-host.md) / [Lane H](lane-h-linux-host.md)) |
| **Next after alpha.5** | ⬜ [M15](../milestones/m15.md) · E8a → serial E8b |
| **Owned Paths (Read/Write)** | `src/Ravia.Cli/`, `src/Ravia.Diagnostics/`, `src/Ravia.Testing/`, `src/Ravia.App/`, `templates/Ravia.Templates/`, `tools/rider-plugin/`, `tools/vscode-extension/`, `learn/scripts/`, Web Playwright E2E harness *(for `M12` Wave `5D`)*, `tests/Ravia.Tests/LaneE*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneE*Snippets.cs`, `samples/Ravia.Samples.M14/E/` (M14 only), and this file |
| **Off-Limits (Read-Only)** | `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.Controls/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Web*/`, `RaviaUi.slnx`, `doc/roadmap/progress.md` |
| **Master Roadmap** | [`../flutter-parity-parallel-roadmap.md`](../flutter-parity-parallel-roadmap.md) |

---

## 1. Wave Queue & Checklist

- [x] **Wave 1 (`E1` — `M6d.3`): `<RaviaIcon>` & `<RaviaSplashScreen>` Single-SVG Asset Generator + Deterministic CI Golden Font**
  - Add `ravia assets generate` (in `Ravia.Cli`) + optional MSBuild `<RaviaIcon Include="Assets/app-icon.svg" Background="#..." />` & `<RaviaSplashScreen Include="Assets/splash.svg" Background="#..." />` integration using Ravia's existing `SvgImage` / `resvg` headless rasterizer:
    - **iOS:** `Assets.xcassets/AppIcon.appiconset` + `Splash.imageset` + valid `LaunchScreen.storyboard` (fixing the dangling `UILaunchStoryboardName = LaunchScreen` in `templates/Ravia.Templates`).
    - **Android:** `mipmap-*` adaptive foreground/background PNGs + `mipmap-anydpi-v26/ic_launcher.xml` + Android 12+ `values-v31/styles.xml` `android:windowSplashScreenAnimatedIcon`.
    - **macOS:** Multi-resolution `.iconset` / `.icns` app icon.
  - Bundle a permissive open-source UI metric-consistent font (e.g., Inter subset / OFL-1.1) inside `Ravia.Testing` (`RaviaTestHost` opt-out-able default) so golden PNG screenshot assertions produce identical pixels across macOS, Linux, and Windows CI machines.
- [x] **Wave 2 (`E2` — `M8d.1`): `ravia doctor` Environment Checker & `ravia package` macOS `.app` / `.dmg` / Notarization Bundler**
  - **`ravia doctor` (`--json` + human report):** Validate `.NET 11` SDK & `ios`/`android` workloads, Xcode & Simulator runtimes, Android SDK/NDK/JDK & hardware-accelerated Vulkan AVD (`Ravia_Fast_API35`), `adb` / `iproxy`, and optional `cargo` / `uniffi-bindgen-cs` versions with actionable fix commands.
  - **`ravia package macos`:** Wrap `dotnet publish -c Release` NativeAOT output into a complete macOS **`<AppName>.app`** bundle (`Contents/MacOS`, `Contents/Resources/*.icns`, `Contents/Frameworks` for `<RaviaRustCrate>` / Swift `.xcframework`s, generated `Info.plist` with `NSHighResolutionCapable`, entitlements, ad-hoc or Developer ID `codesign`, optional `xcrun notarytool` + `stapler`, and `.dmg` / `.pkg` archive creation—fixing unbundled `UNUserNotificationCenter` `RequiresAppBundle` out of the box!).
- [x] **Wave 3a (`E3a` — `M8d.2a`): `ravia run --watch` Unified Mobile/Desktop Dev & Hot-Reload CLI**
  - Ship `ravia run [-t macos|ios|android|web] [--device <id>] [--watch]` orchestrating 1-command build, simulator/device launch, automatic `adb forward` / `iproxy` diagnostics tunnel, log streaming, and stateful Hot Reload delta push from Terminal or VS Code.
- [x] **Wave 3b (`E3b` — `M8d.2b`): IDE Frame/VRAM/HTTP Profilers, On-Device `#if DEBUG` Mobile Dev Menu / `0 B GC` Perf Pill, `learn/llms.txt`, `ravia analyze-size` & OS Dialog E2E Helpers**
  - Extend `Ravia.Diagnostics` + Rider & VS Code panels with Frame-Phase timing & Memoization-Miss attribution ("Why did this component re-render?"), live GPU VRAM breakdown, Debug-only `HttpClient` `DelegatingHandler` network inspector, `ravia analyze-size` NativeAOT binary attribution, and `XCUITest`/`uiautomator` native OS permission-dialog helpers in `ravia devices`.
  - **Expo-Grade Mobile Debug HUD & `llms.txt` Fold-In:** Add an `#if DEBUG` **On-Device Mobile Dev Menu Gesture (3-finger long-press / `Cmd+Shift+D`) & Floating Live Perf Pill (`120 fps · ms · 0 B GC · MiB · draws`)** rendered via `ArenaOverlayCheckpoint` (`0 B` steady-state GC, stripped to `0 B` in Release via `Ravia.Diagnostics.IsSupported = false`) with 1-tap Box-Model Pick, Light/Dark/High-Contrast, LTR/RTL, Text Scale, and Error/Network drawer for touchscreens without an `F12` key; plus emit **`llms.txt` & `llms-full.txt`** during `make docs` (`learn/`) from compile-checked guides + `ravia schema`.
- [x] **Wave 4a (`E4a` — `M11b`): Zero-`Platforms/` CNG Entrypoint Synthesis & `<RaviaPermission>` / `<RaviaDeepLink>` MSBuild Config Plugins**
  - Let apps omit `Platforms/{Desktop,iOS,Android}` completely: synthesize `obj/` Desktop/Web `Main`, iOS `AppDelegate`/`Main`, and Android `MainActivity` (auto-wiring `MauiEssentialsBridge.Init` & `OnRequestPermissionsResult`) from a single cross-platform `App.cs` whenever custom `Platforms/*` files are absent (`Platforms/` stays supported as an optional eject override).
  - Synthesize `obj/.../Info.plist` & `AndroidManifest.xml` from `<RaviaPermission Include="..." UsageDescription="..." />` and `<RaviaDeepLink Scheme="..." Host="..." />`, wire `buildTransitive` `<RaviaRequiredPermission>` contributors across `Ravia.*` plugins with compile-time `RAV060` validation on missing iOS `UsageDescription`s, and update `dotnet new ravia` to the clean `Platforms/`-free layout.
- [x] **Wave 4b (`E4b` — `M11f`): `ravia add <feature>`, `ravia package ios|android`, `ravia routes --well-known` & LAN Wi-Fi QR Debug Pairing**
  - Ship `ravia add <feature>` (installing version-matched `Ravia.*` NuGet packages + scaffolding `Use*()` & `<RaviaPermission>`, plus `sqlite` added in `f160fcb`), `ravia package ios` (signed `.ipa`) & `ravia package android` (signed `.aab`/`.apk`), `ravia routes --well-known` (`apple-app-site-association` + `assetlinks.json`), `ravia plugin codegen` CLI driver (wiring `B5`), and interactive `ravia run --watch` hotkeys (`t`/`i`/`r`/`s`) + ephemeral-token LAN Wi-Fi QR pairing for cable-free physical phone debugging.
- [x] **Wave 5C (`E5a` — `M12e.1`): `dotnet new ravia --web`, `ravia add web|webgpu`, `ravia run -t web --watch` & `ravia package web`**
  - Add `--web` option to `dotnet new ravia` (single-project & `--split` `.Web` head using `Ravia.App` CNG `Program.g.cs` + `wwwroot/index.html`), unlock `ravia add web` & `ravia add webgpu` in `AddFeatureCatalog`, polish `ravia run -t web --watch` (HTML/WebGPU renderer toggle + live diagnostics bridge), and ship `ravia package web` (trimmed WASM dist + Brotli/Gzip + optional PWA `manifest.webmanifest`/service worker + `COOP`/`COEP` headers + `ravia analyze-size --web`).
- [x] **Wave 5D (`E5b` — `M12e.2`): Live Chromium/Playwright Browser E2E (`make verify-web`), `Ravia.Web*` NuGet Packaging (`31 → 37`) & Web Learn Guides *(closes `M12`)***
  - Ship automated Playwright/Chromium browser E2E suite (`make verify-web`, runnable on macOS Metal WebGPU & Linux CI) verifying live `Ravia.Web` DOM/a11y/routing and `Ravia.WebGpu` canvas pixel output + `0 B` GC + `0%` idle CPU.
  - Wire `Ravia.Web` & `Ravia.WebGpu` (plus any opt-in Web media/map packages from `D5b`) into `tools/pack-nuget.sh`, `.github/workflows/publish-nuget.yml`, and `tools/verify-nuget-feed.sh`, and publish production Web deployment Learn guides.
- [x] **Wave 6B (`E6a` — `M13e`): `ravia add fx`, Multi-Frame FX Golden Strip Harness (`Ravia.Testing`), Diagnostics FX Telemetry & `Ravia.Fx` NuGet/Learn Close-Out *(closes `M13`, depends on Wave `6A`)***
  - Add `ravia add fx` (alias `effects`) to `AddFeatureCatalog` (`src/Ravia.Cli/`).
  - Extend `Ravia.Testing` (`RaviaTestHost`) with deterministic `(frameTimeSeconds, seed)` multi-frame golden strip PNG capture (`CaptureFrameStripPng`), `ReducedMotion` static-phase snapshot checks, `ReducedTransparency` fallback checks, and `0`-idle-tick decay assertions.
  - Surface live Backdrop/FX/Light pass & `<GpuViewport>` compute counters in `Ravia.Diagnostics` (On-Device Perf Pill & IDE Frame-Phase/VRAM panels), wire `Ravia.Fx` into `tools/pack-nuget.sh`, `.github/workflows/publish-nuget.yml`, and `tools/verify-nuget-feed.sh`, audit `THIRD_PARTY_NOTICES.md` if any MIT `anomalyco/rune` shader snippets were adapted, and publish the Learn *Visual Effects, Liquid Glass & `Ravia.Fx`* guide.

### [M14 software rendering fallback](../milestones/m14.md)

- [x] **Wave 7A (`E7a` — `M14e.1`, `76f4716`)** CPU capture and benchmark harness (`doc/plans/lane-e-w7a-cpu-capture-benchmark.plan.md`).
- [x] **Serial close-out (`E7b` — `M14e.2`, `e674db6`)** Packaged verification, CPU diagnostics/IDE profilers, CLI `--renderer`/`doctor`, `SW4` opt-out & fail-closed symbol audits, `doc/benchmarks/m14-sw3-report.md`, and Learn guide (`doc/plans/lane-e-w7b-m14-closeout.plan.md`).

*(Windows `.msix`/Velopack packaging & fallback verification moved to [Lane G](lane-g-windows-host.md) `G4`; Linux `AppImage`/Flatpak packaging & fallback verification moved to [Lane H](lane-h-linux-host.md) `H4`.)*

### [M15 component-aware rendering and RaviaComponent](../milestones/m15.md)

[Rendering design](../m15-component-authoring.plan.md) · [milestone steps](../milestones/m15.md) · [integration rules](README.md#wave-8-ownership). Only the following M15 exceptions extend historical ownership. Use src/Ravia.Testing/, src/Ravia.Diagnostics/, doc/benchmarks/m15.md and M15 Learn snippets in 8C. Templates, Learn navigation and package verification in serial E8b. Own `LaneEM15*Tests.cs` in the relevant test projects, `samples/Ravia.Samples.M15/LaneE/` and this tracker. Shared shell and signatures stay with the serial integrator.

- [ ] **Wave 8C (`E8a` — `M15f.1`)** Diagnostics, examples and benchmarks. Start after all of Wave 8B has merged and passed verification.
  - Show inspection of repeated control targets. Benchmark allocation, timing and idle against alpha.5 on an isolated machine. Prepare compile-checked examples. T7, T8.
- [ ] **Serial after B8c (`E8b` — `M15f.2`)** Learn, packages and final verification. Start after B8c has merged and passed verification.
  - Validate matching packed runtime/compiler in a clean consumer. Finalize API migration notes, templates and Learn. Record post-migration results including device and Web parity. Close only with verified gates. T1–T8.

---

## 2. Copy-Paste Agent Prompts

### Wave 1 Prompt (`E1` — `<RaviaIcon>` / `<RaviaSplashScreen>` Generator & Bundled CI Golden Font)

```text
You are working as the **Lane E (CLI, Templates, Packaging & Testing)** agent in an isolated git worktree of Ravia UI (`.worktrees/lane-e`). Other agents are working concurrently in sibling worktrees on this same Mac.

Start by reading, in order:
1. AGENTS.md (and load `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, and `implement-review-fix`)
2. doc/roadmap/flutter-parity-parallel-roadmap.md
3. doc/roadmap/lanes/README.md
4. doc/roadmap/lanes/lane-e-cli-packaging-devtools.md
5. src/Ravia.Cli/, src/Ravia.Testing/, templates/Ravia.Templates/

Strict Multi-Agent Lane Boundaries:
- Edit ONLY `src/Ravia.Cli/`, `src/Ravia.Testing/`, `templates/Ravia.Templates/`, `tests/Ravia.Tests/LaneEW1AssetsAndGoldenFontTests.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneEW1Snippets.cs`, a dedicated Learn doc page, and `doc/roadmap/lanes/lane-e-cli-packaging-devtools.md`.
- Do NOT edit `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.Controls/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.
- Run fast lane-scoped tests ONLY (`make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER=LaneEW1`). Do NOT run full `make ci` or `make aot-check` concurrently.

Mandatory Multi-Model Workflow (Wave 1 — Slice E1: `<RaviaIcon>` & `<RaviaSplashScreen>` Single-SVG Generator + Bundled CI Golden Font):
1. Run `plan-critique-loop` to draft `doc/plans/lane-e-w1-icons-splash-golden-font.plan.md`. Spawn the fresh-context read-only `plan-critic` on a **different model** than your session (e.g. `gemini-4-neon-high` vs `gemini-4-carbon-high`) -> `.review.md`, covering `ravia assets` SVG-to-platform rasterization (`resvg` via `RaviaGpuContext`), iOS `AppIcon.appiconset` + `LaunchScreen.storyboard`, Android adaptive launcher icons + API 31+ `windowSplashScreenAnimatedIcon`, macOS `.icns` packing, and bundling an Apache-2.0/OFL deterministic test font in `Ravia.Testing` (`0 B` impact on production apps). Pass `implementation-readiness-check` (**GO**) and STOP until I say implement.
2. After GO: implement `E1` (`<= 1,000` LOC per non-test file, zero warnings) and verify generated iOS/Android/macOS asset structures & deterministic golden rendering in unit tests.
3. Converge `fresh-context-review-loop` (`gemini-4-neon-high` Lens A + `gemini-4-carbon-high` Lens B parallel read-only reviewers) + `spec-auditor`, tick `E1` in `lane-e-cli-packaging-devtools.md`, and stop for serial merge.
```

### Wave 2 Prompt (`E2` — `ravia doctor` & `ravia package` macOS `.app` / `.dmg` Bundler)

```text
You are working as the **Lane E (CLI & Packaging)** agent in `.worktrees/lane-e` (`E1` is merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-e-cli-packaging-devtools.md`. Respect Lane E's directory boundaries and lane-scoped test rules.

Mandatory Multi-Model Workflow (Wave 2 — Slice E2: `ravia doctor` & `ravia package macos` `.app`/`.dmg`/Notarize Bundler):
1. Run `plan-critique-loop` (`doc/plans/lane-e-w2-doctor-and-macos-bundler.plan.md`) with a contrasting model for `plan-critic`, covering `ravia doctor` (`--json` + human checks for .NET 11 workloads, Xcode, Android SDK/NDK/JDK/Vulkan AVD, `adb`/`iproxy`, Rust/`uniffi`) and `ravia package macos` (assembling a signed NativeAOT `<App>.app` bundle with `.icns`, `Info.plist`, `Contents/Frameworks` transitive dylibs/XCFrameworks, entitlements, `codesign`, optional `notarytool`, and `.dmg` creation). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`<= 1,000` LOC, injectable process-runner unit tests), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `E2`, and stop for serial merge.
```

### Wave 3a Prompt (`E3a` — `ravia run --watch` Unified Mobile/Desktop Hot-Reload CLI)

```text
You are working as the **Lane E (CLI Dev Loop)** agent in `.worktrees/lane-e` (`E2` is merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-e-cli-packaging-devtools.md`.

Mandatory Multi-Model Workflow (Wave 3a — Slice E3a: `ravia run --watch` Unified Mobile/Desktop Hot-Reload CLI):
1. Run `plan-critique-loop` (`doc/plans/lane-e-w3a-run-watch.plan.md`) with a contrasting model for `plan-critic`, covering 1-command build, simulator/device deploy, `adb forward`/`iproxy` diagnostics tunnel, log streaming, and stateful Hot Reload delta push. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `E3a`, and stop for serial merge.
```

### Wave 3b Prompt (`E3b` — DevTools Frame/VRAM/HTTP Profilers, `analyze-size` & OS Dialog E2E)

```text
You are working as the **Lane E (IDE Profilers & E2E Tooling)** agent in `.worktrees/lane-e` (`E3a` is merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-e-cli-packaging-devtools.md`.

Mandatory Multi-Model Workflow (Wave 3b — Slice E3b: DevTools Frame/VRAM/Network Profilers, On-Device `#if DEBUG` Dev Menu / Perf Pill, `learn/llms.txt`, `analyze-size` & OS Dialog E2E):
1. Run `plan-critique-loop` (`doc/plans/lane-e-w3b-profilers-and-os-e2e.plan.md`) with a contrasting model for `plan-critic`, covering zero-Release-overhead `Ravia.Diagnostics` frame-phase/memoization-miss/VRAM/HTTP telemetry + Rider & VS Code UI tabs, `#if DEBUG` `ArenaOverlayCheckpoint` On-Device Mobile Dev Menu (3-finger long-press / `Cmd+Shift+D`) & Live `0 B GC · FPS · MiB` Perf Pill (`0 B` steady-state GC, `0 B` in Release), `learn/` `llms.txt` + `llms-full.txt` build emission in `make docs`, `ravia analyze-size`, and `XCUITest`/`uiautomator` OS permission-dialog helpers. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement, verify with lane-scoped tests + `make test-ide`, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `E3b`, and stop for serial merge.
```

### Wave 4a Prompt (`E4a` — `M11b` Zero-`Platforms/` CNG & MSBuild Config Plugins)

```text
You are working as the **Lane E (Templates, `Ravia.App` Build Tooling & Config Plugins)** agent in `.worktrees/lane-e` (`E3b` is merged on `main`, and no sibling lane is editing `src/Ravia.App/`). Independent `Lane F` is a non-blocker.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m11.md` (`X2`, `X3`), `src/Ravia.App/buildTransitive/Ravia.App.targets`, `templates/Ravia.Templates/`, and `doc/roadmap/lanes/lane-e-cli-packaging-devtools.md`.

Mandatory Multi-Model Workflow (Wave 4a — Slice E4a / M11b: Zero-`Platforms/` CNG Entrypoints & `<RaviaPermission>` / `<RaviaDeepLink>` Config Plugins):
1. Run `plan-critique-loop` (`doc/plans/lane-e-w4a-zero-platforms-cng-config-plugins.plan.md`) with a contrasting model for `plan-critic`, covering single `App.cs` cross-platform bootstrap, `obj/`-generated Desktop/Web/iOS/Android entrypoints (`MauiEssentialsBridge.Init` & `OnRequestPermissionsResult` auto-wired) with clean per-file `Platforms/*` eject override, MSBuild `Info.plist` & `AndroidManifest.xml` generation from `<RaviaPermission>` & `<RaviaDeepLink>`, `buildTransitive` `<RaviaRequiredPermission>` contributors + `RAV060` missing-iOS-`UsageDescription` diagnostic, and updating `dotnet new ravia` + `make verify-nuget`. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`IsAotCompatible=true`, zero warnings, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `E4a`, and stop for two-approval landing on `main`.
```

### Wave 4b Prompt (`E4b` — `M11f` `ravia add`, Mobile Packaging, `.well-known` & LAN QR Pairing)

```text
You are working as the **Lane E (`Ravia.Cli` Ecosystem & Mobile Packaging)** agent in `.worktrees/lane-e` (`E4a` and `B5` are merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m11.md`, `src/Ravia.Cli/`, and `doc/roadmap/lanes/lane-e-cli-packaging-devtools.md`.

Mandatory Multi-Model Workflow (Wave 4b — Slice E4b / M11f: `ravia add`, `ravia package ios|android`, `ravia routes --well-known`, `ravia plugin codegen` & Wi-Fi QR Pairing):
1. Run `plan-critique-loop` (`doc/plans/lane-e-w4b-cli-add-mobile-package-qr.plan.md`) with a contrasting model for `plan-critic`, covering `ravia add <feature>` (version-aligned NuGet + `Use*()` + `<RaviaPermission>` injection), `ravia package ios` (signed `.ipa`) & `ravia package android` (signed `.aab`/`.apk`), `ravia routes --well-known` (`apple-app-site-association` + `assetlinks.json` from `@page` metadata), `ravia plugin codegen` CLI driver over `B5`, and interactive `ravia run --watch` hotkeys + authenticated LAN Wi-Fi QR pairing in `Ravia.Diagnostics` (`#if DEBUG` only). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`<= 1,000` LOC, injectable process-runner unit tests), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `E4b`, and stop for two-approval landing on `main`.
```

### Wave 5C Prompt (`E5a` — `M12e.1` `--web` Templates, `ravia add web|webgpu`, `ravia run -t web` & `ravia package web`)

```text
You are working as the **Lane E (Web CLI, Templates & Packaging)** agent in `.worktrees/lane-e` (Waves 5A–5B are merged on `main`). Sibling lanes `C5b` (`Ravia.RichText`/`Ravia.A2Ui`) and `D5b` (Web media/map adapters) may run concurrently.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m12.md` (`W5`), `src/Ravia.Cli/`, `templates/Ravia.Templates/`, and `doc/roadmap/lanes/lane-e-cli-packaging-devtools.md`.
Strict Boundaries: edit ONLY `src/Ravia.Cli/`, `src/Ravia.App/`, `src/Ravia.Diagnostics/`, `templates/Ravia.Templates/`, `tests/Ravia.Tests/LaneEW5a*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneEW5aSnippets.cs`, and this file.

Mandatory Multi-Model Workflow (Wave 5C — Slice E5a / M12e.1: `--web` Templates, `ravia add web|webgpu`, `ravia run -t web` & `ravia package web`):
1. Run `plan-critique-loop` (`doc/plans/lane-e-w5a-web-cli-templates-package.plan.md`) with a contrasting model for `plan-critic`, locking fork `W5` (`dotnet new ravia --web` for single-project & `--split`, unlocking `ravia add web` & `ravia add webgpu`, `ravia run -t web --watch` HTML/WebGPU modes + live diagnostics bridge, and `ravia package web` trimmed WASM dist + Brotli/Gzip + PWA manifest/SW + `COOP`/`COEP` headers + `ravia analyze-size --web`). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`<= 1,000` LOC, zero warnings), verify with `make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER=LaneEW5a`, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `E5a`, and stop for serial landing on `main`.
```

### Wave 5D Prompt (`E5b` — `M12e.2` Live Browser E2E Suite, `Ravia.Web*` NuGet Packaging & Web Learn Guides)

```text
You are working as the **Lane E (Browser E2E & Web NuGet Close-Out)** agent in `.worktrees/lane-e` (Waves 5A–5C are merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m12.md` (`W6`), `tools/pack-nuget.sh`, `tools/verify-nuget-feed.sh`, and `doc/roadmap/lanes/lane-e-cli-packaging-devtools.md`.

Mandatory Multi-Model Workflow (Wave 5D — Slice E5b / M12e.2: Live Browser E2E Suite, `Ravia.Web*` NuGet Packaging & Learn Guides — Closes `M12`):
1. Run `plan-critique-loop` (`doc/plans/lane-e-w5b-web-e2e-and-nuget.plan.md`) with a contrasting model for `plan-critic`, locking fork `W6` (Playwright/Chromium browser E2E harness `make verify-web` testing live `Ravia.Web` DOM/a11y/routing + `Ravia.WebGpu` canvas pixel rendering + `0 B` GC + `0%` idle CPU, expanding `tools/pack-nuget.sh` / `publish-nuget.yml` / `tools/verify-nuget-feed.sh` for `Ravia.Web` + `Ravia.WebGpu` + any `D5b` Web packages, and production Web deployment Learn guides). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement, verify `make verify-web`, `make ci`, `make docs`, `make pack`, and `make verify-nuget`, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `E5b`, and stop for final landing on `main`.
```

### Wave 6B Prompt (`E6a` — `M13e` `ravia add fx`, Multi-Frame FX Golden Strip Harness, Diagnostics FX Telemetry & `Ravia.Fx` NuGet/Learn Close-Out)

```text
You are working as the **Lane E (`ravia add fx`, FX Golden Strip Testing, Diagnostics & Packaging)** agent in `.worktrees/lane-e` (`M13` Wave 6A `A6a`/`B7a`/`D6a` are merged on `main`). Sibling lanes `A6b` (`src/Ravia.WebGpu/`) and `C6a` (`src/Ravia.Fx/`, `samples/Ravia.Samples.M4b/`) may run concurrently.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m13.md`, `src/Ravia.Cli/Commands/AddFeatureCatalog.cs`, `src/Ravia.Testing/`, `src/Ravia.Diagnostics/`, and `doc/roadmap/lanes/lane-e-cli-packaging-devtools.md`.
Strict Boundaries: edit ONLY `src/Ravia.Cli/`, `src/Ravia.Testing/`, `src/Ravia.Diagnostics/`, `tools/rider-plugin/` & `tools/vscode-extension/` (only if adding FX/compute profiler counter rows), `tests/Ravia.Tests/LaneEW6a*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneEW6aSnippets.cs`, and this file (Coordinator wires `tools/pack-nuget.sh` / `publish-nuget.yml` / `learn/astro.config.mjs` at serial merge).

Mandatory Multi-Model Workflow (Wave 6B — Slice E6a / M13e: `ravia add fx`, Multi-Frame FX Golden Strip Harness, Diagnostics Telemetry & `Ravia.Fx` Close-Out — Closes `M13`):
M13 compatibility check for M14 — Capture capability-disabled FX and system material fixtures. Assert legible substitutes and zero idle submissions for static fallback scenes.
1. Run `plan-critique-loop` (`doc/plans/lane-e-w6a-fx-cli-testing-diagnostics.plan.md`) using `gemini-4-neon-high` for `plan-critic`, covering `ravia add fx` (`effects` alias), `RaviaTestHost` deterministic `(frameTimeSeconds, seed)` multi-frame golden strip PNG capture + `ReducedMotion` static-phase / `ReducedTransparency` fallback / `0`-idle-tick decay assertions, live FX/blur/light/compute pass counters in `Ravia.Diagnostics`, `Ravia.Fx` NuGet packaging & local-feed audit plan, and the Learn *Visual Effects, Liquid Glass & `Ravia.Fx`* guide. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC on diagnostics/testing hot paths, `<= 1,000` LOC per non-test file), verify with `make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER=LaneEW6a`, converge `fresh-context-review-loop` (`gemini-4-neon-high` Lens A + `gemini-4-neon-high` Lens B) + `spec-auditor`, tick `E6a`, and stop for final `M13` landing on `main`.
```

### Wave 7A prompt (`E7a` — CPU capture and benchmark harness)

```text
Run Lane E slice E7a (M14e.1) once the M14.0 types and fixtures have landed. Read AGENTS.md, doc/roadmap/lanes/README.md, doc/roadmap/milestones/m14.md and this lane tracker. Follow the planning, readiness, review and serial merge rules in the lane playbook.

Drive the M14.0 fixtures through RaviaTestHost using a fake pixel provider until integration. Record backend identity and initialization attempts. Compare deterministic PNGs with bundled fonts, track approved tolerances and measure cold start, frame time, memory, idle frames and steady-state managed allocation. Keep GPU-only suites separate.

Limit product changes to src/Ravia.Testing/, src/Ravia.Diagnostics/, src/Ravia.Cli/ and src/Ravia.App/. Include a runnable samples/Ravia.Samples.M14/E/ page, tests/Ravia.Tests/LaneEW7a*.cs and a dedicated Learn snippet. Keep shared contracts, routes and packaging with the coordinator. Track this slice here and in doc/plans/.
```

### Serial close-out prompt (`E7b` — Packaged verification and diagnostics)

```text
Run Lane E slice E7b (M14e.2) once all Wave 7B branches have merged. Read AGENTS.md, doc/roadmap/lanes/README.md, doc/roadmap/milestones/m14.md and this lane tracker. Follow the planning, readiness, review and serial merge rules in the lane playbook.

Run the M14 checklist on real merged code. Expose requested mode, selected backend and failure reasons in diagnostics. Prove a packaged form starts after injected GPU failure and headless PNGs need no graphics adapter. Report CPU/GPU measurements, size and opt-out behavior. Prepare the Learn guide and snippets. Coordinate CI, packaging and serial release gates with the coordinator.

Limit product changes to src/Ravia.Testing/, src/Ravia.Diagnostics/, src/Ravia.Cli/ and src/Ravia.App/. Include a runnable samples/Ravia.Samples.M14/E/ page, tests/Ravia.Tests/LaneEW7b*.cs and a dedicated Learn snippet. Keep shared contracts, routes and packaging with the coordinator. Track this slice here and in doc/plans/.
```

### Wave 8C prompt (`E8a` — Diagnostics, examples and benchmarks)

```text
Take Lane E, E8a (M15f.1) only. Confirm all of Wave 8B has merged and passed verification before starting.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Show inspection of repeated control targets. Benchmark allocation, timing and idle against alpha.5 on an isolated machine. Prepare compile-checked examples. T7, T8.
Verify the LaneE showcase in samples/Ravia.Samples.M15. Keep the existing Render signature. Use filtered make test-lane checks and leave full gates to serial integration.
Record evidence, review verdict and outstanding checks in this lane.
```

### Serial after B8c prompt (`E8b` — Learn, packages and final verification)

```text
Take Lane E, E8b (M15f.2) only. Confirm B8c has merged and passed verification before starting.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Validate matching packed runtime/compiler in a clean consumer. Finalize API migration notes, templates and Learn. Record post-migration results including device and Web parity. Close only with verified gates. T1–T8.
Verify the LaneE showcase in samples/Ravia.Samples.M15. Run the serial integration gates in milestones/m15.md.
Record evidence, review verdict and outstanding checks in this lane.
```
