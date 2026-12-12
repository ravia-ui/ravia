# Lane E — `Ravia.Cli` (`doctor`, `run`, `package`), Icons/Splash & DevTools Profilers

| | |
|---|---|
| **Status** | ✅ Wave 3a (`E3a` / `M8d.2a`) Implemented — Ready for Wave 3b (`E3b`) |
| **Owned Paths (Read/Write)** | `src/Ravia.Cli/`, `src/Ravia.Diagnostics/`, `src/Ravia.Testing/`, `templates/Ravia.Templates/`, `tools/rider-plugin/`, `tools/vscode-extension/`, `tests/Ravia.Tests/LaneE*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneE*Snippets.cs`, and this file |
| **Off-Limits (Read-Only)** | `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.Controls/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `RaviaUi.slnx`, `doc/roadmap/progress.md` |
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
- [ ] **Wave 3b (`E3b` — `M8d.2b`): IDE Frame/VRAM/HTTP Profilers, `ravia analyze-size` & OS Dialog E2E Helpers**
  - Extend `Ravia.Diagnostics` + Rider & VS Code panels with Frame-Phase timing & Memoization-Miss attribution ("Why did this component re-render?"), live GPU VRAM breakdown, Debug-only `HttpClient` `DelegatingHandler` network inspector, `ravia analyze-size` NativeAOT binary attribution, and `XCUITest`/`uiautomator` native OS permission-dialog helpers in `ravia devices`.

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

Mandatory Multi-Model Workflow (Wave 3b — Slice E3b: DevTools Frame/VRAM/Network Profilers, `analyze-size` & OS Dialog E2E):
1. Run `plan-critique-loop` (`doc/plans/lane-e-w3b-profilers-and-os-e2e.plan.md`) with a contrasting model for `plan-critic`, covering zero-Release-overhead `Ravia.Diagnostics` frame-phase/memoization-miss/VRAM/HTTP telemetry + Rider & VS Code UI tabs, `ravia analyze-size`, and `XCUITest`/`uiautomator` OS permission-dialog helpers. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement, verify with lane-scoped tests + `make test-ide`, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `E3b`, and stop for serial merge.
```
