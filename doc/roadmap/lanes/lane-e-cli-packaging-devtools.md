# Lane E — `Ravia.Cli` (`doctor`, `run`, `package`), Icons/Splash & DevTools Profilers

| | |
|---|---|
| **Status** | ✅ Complete through `M15` (`E1`–`E8b`, closes `M12`, `M13`, `M14` & `M15`, `64e0c79`) — all macOS/iOS/Android/Web/headless slices shipped on `main`; Windows & Linux packaging moved to [Lane G](lane-g-windows-host.md) / [Lane H](lane-h-linux-host.md) |
| **Next after M15** | ⬜ [M9.0 → verified M9.1](../milestones/m9.md#3-order-and-next-step) (`M9.1E` after serial `M9.0`) → [M9c decision](../milestones/m9.md#m9c-reassessment) → [M16](../milestones/m16.md) → [M17](../milestones/m17.md) → [M18](../milestones/m18.md) → [M19](../milestones/m19.md) |
| **[M9 window](README.md#m9-integration-windows)** | ✅ `M9.1E` converged on `lane/e-m9-1e` (`Lens A R2: clear`, `Lens B R2 delta: clear`, `spec-auditor delta: met`, ready for serial `M9.1` integration); next: [M9c reassessment](../milestones/m9.md#m9c-reassessment), then `M9c.1` and `M9c.3` resolution and registration. Follow the [M9 checklist](../milestones/m9.md). Leave Windows/Linux implementation paths to G/H. |
| **M9 design reading** | [Builds](../design/m9/builds.md) · [Plugins](../design/m9/plugins.md) · [Extensions](../design/m9/extensions.md) |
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

- [x] **Wave 8C (`E8a` — `M15f.1`)** Diagnostics, examples and benchmarks. Start after all of Wave 8B has merged and passed verification.
  - Design · [Component authoring — Acceptance](../design/m15/component-authoring.md#acceptance) · [Razor and fragments — Migration and acceptance](../design/m15/razor-and-fragments.md#migration-and-acceptance)
  - Show inspection of repeated control targets. Benchmark allocation, timing and idle against alpha.5 on an isolated machine. Prepare compile-checked examples. T7, T8.
  - **Converged (`lane/e-m15-8c`, Path A, `doc/plans/m15-e8a.{plan,review}.md`, readiness **GO**):** Extended `Ravia.Testing` (`UiTarget.ByIdentity` with `0` rejection & `Identity(...)` `Describe()`, additive `EventSlotId` on `UiTreeNode` & `UiElementRef` preserving 14-arg ctor, `RaviaTestHost.{FindByIdentity,FindAllByStableKey,TryFindDuplicateTarget,AssertNoDuplicateTargets}`, colliding `NodeIndex` `exactMatch ?? best` tie-break, opt-in Path A `VisualLintRule.DuplicateTarget = 1 << 5` over `arena.ActiveNodes` with `DisplayNone`/`IsTrackedTarget` parity, all unordered pairs for `>= 3` collisions, arena-only `IgnoreNode` fallback, and `"DUPKEY"` redline) and `Ravia.Diagnostics` (`>` topmost parity & `exactMatch ?? best`, exact hidden colliding `NodeIndex` inspection, `TryBuildHiddenArenaNode` `EventSlotId` + `preferredNodeIndex`, non-nullable `OwnerComponentId`/`OwnerStableKey`/`OwnerEventSlotId` resolved via cross-boundary `ResolveOwnerIdentity`, `DiagnosticsDuplicateTargetInfo` + `"diagnostics.getDuplicateTarget"` in `RaviaDiagnosticsAgent.M15.cs` + `RaviaRemoteDriver.GetDuplicateTargetAsync`, `ElementKind.Canvas => "Canvas"` overlay badge; max non-test file `933` LOC `<= 1,000`); implemented `samples/Ravia.Samples.M15/LaneE/LaneEShowcasePage.cs` (571 LOC; dual `Stepper`s, reorderable `RenderFragment<T>`, dual `b.Canvas`, duplicate toggle, Dark & Light `VisualLinter` clean, `0 B` GC, `0` idle renders), draft compile-checked `learn/snippets/Ravia.Learn.Snippets/M15Components.cs` (538 LOC; 2-arg `Render` preserved until `B8c`), `tests/Ravia.Tests/LaneEM15{DiagnosticsAndTesting,Benchmark}Tests.cs`, and isolated benchmark report `doc/benchmarks/m15.md`.
  - **Review & Verification:** Dual-lens `fresh-context-review-loop` + `spec-auditor` on `Gemini Neon (High)` converged on Round 1 (**Lens A R1: `clear`**, **Lens B R1: `clear`**, **spec-auditor: `met`**) plus external code review (`9/9` findings resolved with regression tests); `LaneDM15|LaneEM15|PreWave8M15|M4c|M4d` `76/76` PASS; Release `Ravia.Learn.Snippets` & `Ravia.Samples.M15` `0` warnings / `0` errors; serialized isolated `-c Release` `RAVIA_ENFORCE_BENCH_CEILINGS=1` `M15BaselineBenchmark|LaneEM15Benchmark` `2/2` PASS (`0 B` GC on all 9 workloads, `5/5` `sync-baseline` workloads within both §5 absolute `p95` ceilings and regression tolerances, incl. `Frag1000` `0.3440 ms`, `-3.0%`); Release NativeAOT `Ravia.Samples.M15` `--smoke-check` (`15.04 ms` swapchain, `23.31 ms` first frame, `42.64 / 52.09 MiB`, `mean=1.394 ms`, `p95=2.486 ms`, `0` idle frames, `0 B` GC/120f) and `--tab=e --smoke-check` (`15.47 ms` swapchain, `26.16 ms` first frame, `37.45 / 40.30 MiB`, `mean=2.905 ms`, `p95=4.093 ms`, `0` idle frames, `0 B` GC/120f) PASS.
- [x] **Serial after B8c (`E8b` — `M15f.2`, `64e0c79`)** Learn, packages and final verification (closes `M15`).
  - Design · [Component authoring — Acceptance](../design/m15/component-authoring.md#acceptance) · [Razor and fragments — Migration and acceptance](../design/m15/razor-and-fragments.md#migration-and-acceptance)
  - **Converged (`main`, `Path A`, `doc/plans/m15-e8b.{plan,review}.md`, readiness **GO**):** Bumped version `0.1.0-alpha.5 → 0.1.0-alpha.6` across build/CLI/workflow/7 templates/Learn/version tests (`E8b-MF1`); authored `custom-controls-and-migration.md` (`FrameBuilder.OwnerId`, `FrameBuilder.RenderChild` vs unsafe direct `child.Render(ref b)`, `SimpleEventSlot`/`MaxGeneratedEventSlot`, clean `obj/` rebuild) + `#region M15OwnerIdAndRenderChild` in `M15Components.cs`; added Group 8 `m15-authoring-canvas` Web parity (`ParityM15AuthoringCanvasScenario.cs` + Mono WASM zero-GC `CanvasUtf8InterpolatedStringHandler.cs` extraction); extracted `tools/verify-nuget-m15-external.sh` Section 5b proving strict allowlist `['Ravia', 'Ravia.Bridge', 'Ravia.Compiler']`, M16 Probe #5, `0 B` GC, and CNG NativeAOT GPU+CPU; fixed `LaneACanvasMarkerControl.cs` GPU `O(1)` ThemeSwap; finalized `doc/benchmarks/m15.md` and recorded all 5 M16 compatibility proofs in [`m15.md`](../milestones/m15.md#5-decisions-taken-in-the-milestone).
  - **Review & Verification:** Dual-lens `fresh-context-review-loop` + `spec-auditor` on `Gemini Neon (High)` converged (**Lens A R2: `clear`**, **Lens B R2: `clear`**, **spec-auditor: `met`**) + 2-round external code review (`9/9` resolved, clean); `make fmt-check` & `make lint` PASS; Rust `399/399` PASS; C# **`3,852/3,852`** PASS / **`90.33%`** merged line coverage; isolated Release `RAVIA_ENFORCE_BENCH_CEILINGS=1` `9/9` PASS @ `0 B` GC; `14/14` NativeAOT PASS (all 6 `M15` tabs GPU + `tab=d` CPU); `make docs` (`2,030` pages, Release `Ravia.Learn.Snippets` `0` warnings); `make pack` (`38/38` `0.1.0-alpha.6`) + full `make verify-nuget` (all sections incl. 5b PASS); full `make verify-web-parity` (`36/36` Tier-1 + `11/11` live Chromium runs @ `0 B` GC); `make build-ios` + iOS Simulator launch smoke & `make build-android` + `Ravia_Fast_API35` Vulkan emulator launch smoke PASS.

### [M9 queue and launch prompts](../milestones/m9.md#3-order-and-next-step)

Use each item only at its [scheduled window](README.md#m9-integration-windows).

- [x] **M9.1E** after serial M9.0. Prove managed-only, prebuilt and source builds. Leave binding declarations to A and shared solution edits to the coordinator.
  - **Converged (`lane/e-m9-1e`, Path A, `doc/plans/m9-1e-isolated-builds-and-native-modes.{plan,review}.md`, readiness **GO**; ready for serial `M9.1` integration):** Extracted Cargo/Rust invocation out of `src/Ravia.Gpu/Ravia.Gpu.csproj` (pure managed IL) into coalesced `src/Ravia.App/msbuild/Ravia.Native.SourceBuild.proj` + unified `src/Ravia.App/buildTransitive/Ravia.App.Native.{props,targets}` supporting `RaviaNativeMode` (`ManagedOnly` | `Prebuilt` | `Source`), `RaviaDesktopHost` (`MacOS` | `Windows` | `Linux` | `None`), `RaviaTargets` (with `RaviaTargetFilter` alias + `RAVIA_TARGETS` pre-restore validation), `RaviaNativeFlavor` (`default` | `three`, preserving `RAVIA_FLAVOR`), dirty-output identity stamp invalidation (`$(IntermediateOutputPath)ravia-native-asset.stamp` before `_CopyFilesMarkedCopyLocal`/`GetCopyToOutputDirectoryItems` + dedicated `_RaviaInvalidateStaleNativeAotBinary` `ravia-native-link.stamp` after `SetupOSSpecificProps` before `LinkNative`, 0 `.stamp` files in `bin/` or publish), and 3-phase `ManagedOnly` copy-local stripping + fail-closed publish (`RAVIA_NATIVE_MODE`). Added per-OS solutions `solutions/Ravia.{Windows,Linux,iOS,Android,Web}.slnx`, `--desktop-heads unified|per-os` split templates (`RaviaStarterApp.{MacOS,Windows,Linux}` + `SplitPerOs.slnx`) with `GlobalPropertiesToRemove` on `.Shared` and post-role pre-restore `../ravia.plugins.generated.props` hooks (incl. Web), `Ravia.Cli` support (`DesktopTargetResolver.cs`, `ravia run --native-mode`/`--rid` + live iOS/Android property forwarding + explicit non-macOS host rejection, `ravia add` Apple-head gating, `ravia doctor --target portable|windows|linux --native-mode` with additive nullable `NativeMode` on `DoctorReport`, `SchemaVersion: "1.0"`), `tools/pack-nuget.sh` pure-IL `Ravia.Gpu` audit + `build-manifest.json` emission, `tools/verify-nuget-m9-modes.sh` (Sections `2c`, `2d`, `2e`, `4c`), and split tests (`tests/Ravia.Portable.Tests/LaneEM9PortableAndFakeHostTests.cs`, `tests/Ravia.Tests/LaneEM9IsolatedBuildsAndNativeModesTests.cs`, `tests/Ravia.Tests/LaneEW7bM14CloseoutTests.cs`; max non-test file `905` LOC `<= 1,000`).
  - **Review & Verification (`lane/e-m9-1e`, all `-nr:false`):** Dual-lens `fresh-context-review-loop` + `spec-auditor` converged (**Lens A R2: `clear`**, **Lens B R2 delta: `clear`**, **spec-auditor delta: `met`**); standalone zero-Cargo `Ravia.Portable.Tests` `8/8` PASS (`0 B` steady-state GC over 120 `FrameLoopController` frames, 0 `libravia_native.*`); `solutions/Ravia.{Core,Windows,Linux}.slnx -p:RaviaNativeMode=ManagedOnly` `8/8` PASS each; `solutions/Ravia.Web.slnx` (`ManagedOnly`), `Ravia.iOS.slnx` (`-p:RaviaIosUseXcframework=false`), `Ravia.Android.slnx`, and `src/Ravia.App/Ravia.App.csproj` (zero `MSB1011`) build `0` warnings / `0` errors; `Ravia.Three.Tests` `-t:_ValidateRaviaNativeFlavor -p:RaviaNativeFlavor=foo` fails with `RAVIA_FLAVOR`; `LaneEM9|LaneEW7b|M6c2aPackaging|LaneEW5a|LaneEW4a|LaneEW4b|LaneEW2` `66/66` PASS & post-delta `LaneEM9|LaneEW4b` `20/20` PASS (incl. real `RaviaTestHost` fail-closed missing-dylib, real Prebuilt NuGet pixel SHA-256 parity, and real `nm` `sw=true ↔ sw=false` symbol switches); `tools/pack-nuget.sh` (`38/38` packages + SW4 + pure-IL `Ravia.Gpu` + `build-manifest.json`) & `tools/verify-nuget-m9-modes.sh` (`2c` app+tests net11.0-only restore / `2d` zero-Rust NativeAOT direct decoupled consumer / `2e` ManagedOnly fail-closed / `4c` `SplitPerOs.MacOS` 0 sidecar dylibs, 0 `.stamp`, trimmed `RaviaDiagnosticsAgent` & `RAVIA_DESKTOP_HOST` guard) PASS; in-repo dirty-output `Source -> Prebuilt (0 Rust on PATH) -> Source` on `solutions/Ravia.MacOS.slnx` (`8/8` Portable + `2/2` MacOS, exact `1` dylib per mode, `0` stale copies) & `Ravia.Cli` `ManagedOnly` (`0` dylibs) PASS; `dotnet format whitespace --no-restore --verify-no-changes` clean.
  - **Phase 6 `M9c` Reassessment Inputs (for Coordinator post-`M9.1` decision in `m9.md` §5):**
    1. **Clean Restore Graph Evidence:** Observed `obj/project.assets.json` closures verified across `Ravia.Core.slnx` (0 native/host/mobile refs), `Ravia.MacOS.slnx` in `Source` & `Prebuilt` (`Ravia.Host.MacOS.Tests` restores `Ravia.Native.osx-arm64` while `Ravia.Portable.Tests` stays pure managed), single-project `M9SingleTargets -p:RaviaTargets=desktop` (`['net11.0']` only, 0 `Ravia.Host.{iOS,Android}`/`MauiEssentials`), `SplitPerOs.Shared` (0 `Ravia.App`/`Ravia.Native.*`/`Ravia.Host.*`), direct decoupled `Ravia.Host` + `Ravia.Native.osx-arm64` consumer (0 `Ravia.App`/cross-OS hosts/mobile RIDs, proving pre-cutover decoupling ready for Serial `M9.1` `Ravia.App.nuspec` cutover in `m9-1e` plan §5.2), and `Ravia.Web.slnx` (`ManagedOnly` clean build).
    2. **Project Boundary Rationale (no unnecessary project proliferation):** `Ravia.Gpu` stays a pure managed binding/interop assembly (zero Cargo targets); `Ravia.Host.{MacOS,Windows,Linux}` isolate OS SDK/P-Invoke/dispatcher dependencies cleanly per platform; `Ravia.Portable.Tests` anchors the zero-Cargo/zero-workload `ManagedOnly` Level 1–2 closure; `Ravia.Host.MacOS.Tests` anchors the OS-specific Level 3–4 native runner without duplicating general `Ravia.Tests` suites.
    3. **D5 Prototype Evidence:** Builds directly on `M9.0`'s `PreWaveM9PluginSchemaTests` (`RAVPLG001`–`RAVPLG006`, reflection-free AOT `ravia.plugins.json` converter, `RaviaPermissionCatalog`, redaction/hygiene) plus `M9.1E-MF6` clean-clone proof that `../ravia.plugins.generated.props` is imported after `<RaviaAppRole>`/`<RaviaDesktopHost>`/`<RaviaTargets>` declarations and evaluated before `dotnet restore` even with deleted `obj/`/`bin/`.
    4. **Estimated D/E Effort & Blocker Inventory per `M9c` Window:**
       - `M9c.1` (Lane E, ~1.5–2 sessions): `NuGet.Protocol` resolution, CPM/feed auth, and deterministic `ravia.plugins.generated.props` emission inside CoreCLR `Ravia.Cli` against D5 frozen test feed; **0 NativeAOT blockers** (CLI runs on CoreCLR; emitted `.props` is pure static MSBuild).
       - `M9c.2` (Lane D, ~1–1.5 sessions): Manual plugin registration fixtures and consumer integration tests independent of CLI orchestration; **0 blockers**.
       - `M9c.3` (Lane E leads / Lane D supports, ~1.5–2 sessions): Generated `UsePlugin(...)` registration, explicit manual override deduplication (preserving NativeAOT trimming & `0 B` steady-state GC), and clean install/remove round-trip verification; **main technical attention point:** keeping generated registration strictly source-generated/static with zero reflection and deterministic deduplication when an app overrides a plugin manually.
    - **Coordinator Serial `M9.1` Handoff:** See `doc/plans/m9-1e-isolated-builds-and-native-modes.plan.md` §5.2 (`Ravia.App.nuspec` `net11.0` cutover + `M6c2aPackagingAndHotReloadTests`, `Ravia.Host.MacOS` `IsPackable=true` + `Ravia.Host.csproj`, `Ravia.Native.*.targets` `RaviaNativeMode` guards, `Ravia.Testing.targets` `Source` guard, `RaviaUi.slnx`, `Makefile`, `learn/docfx.json`).

```text
Take Lane E, M9.1E only. Check the verified revision for serial M9.0 in doc/roadmap/milestones/m9.md §3.
Read AGENTS.md, the M9 decision log, assigned guides in doc/roadmap/design/README.md and the lane playbook.
Prove managed-only, prebuilt and source builds. Leave binding declarations to A and shared solution edits to the coordinator.
Supply the clean restore graph, project boundary rationale, D5 prototype evidence and estimated D/E effort for each M9c window.
Follow the slice planning, review and serial integration rules. Return proof and revision to the coordinator.
```

- [x] **M9c.1** after integrated Wave 9A. Implement resolution and restore against the frozen D5 test feed. Verify D’s fixtures at integration before 9B.
  - **Converged on `lane/e-m9c-1` (Lens A R2 delta: `clear`, Lens B R2: `clear`, `spec-auditor`: `met`, plan `doc/plans/m9c-1-plugin-resolution.plan.md`):** Pure-BCL NuGet resolution (`PluginSemVer.cs`, `PluginCredentialRedactor.cs`, `PluginNuGetFeedClient{,.Config,.Local}.cs`), deterministic cross-machine workspace discovery (`PluginWorkspaceDiscovery{,.Analysis}.cs`), core resolver with full override validation / inactive-override lock reuse / strict `RAVPLG003` manual-overlap & global-version conflict checks (`PluginResolverEngine{,.OverridesAndConflicts}.cs`), deterministic pre-restore `ravia.plugins.generated.props` (self-contained role/RID with preferred-RID-first multi-RID desktop selection, OS-prefix-scoped outer multi-TFM `_RaviaValidatePluginsDrift`, both `RaviaPluginOwner` + `Source` on `<RaviaRequiredPermission>`) & CPM `ravia.plugins.versions.props` (`PluginPropsGenerator.cs`, `src/Ravia.App/buildTransitive/Ravia.App.Plugins.targets`), atomic cross-process-locked workspace transactions (`PluginWorkspaceTransaction.cs`), reflection-free `RaviaPluginCliJsonContext` (`PluginCliReports.cs`), workflow orchestration (`PluginWorkflowService{,.Inspect,.Helpers}.cs`), and CLI command wiring (`AddCommand{,.Plugins}.cs` [+11 lines in `AddCommand.cs`], `PluginCommand{,.Manage}.cs`). All `MF1`–`MF8` blocking proofs + R1/R2 regressions (`26/26` PASS) in `tests/Ravia.Tests/Fixtures/M9PluginTestFeedBuilder.cs`, `tests/Ravia.Tests/LaneEM9c1PluginResolutionTests.cs`, and `tests/Ravia.Tests/LaneEM9c1PreRestoreAndCpmTests.cs`.
  - **Coordinator Serial `E → D` Handoff:** Wire `Ravia.App.Plugins.targets` into `src/Ravia.App/buildTransitive/Ravia.App.targets` and `src/Ravia.App/Ravia.App.nuspec` (4 lines total per plan §10), then run joint verification against Lane D's `M9c.2` external fixture packages.

```text
Take Lane E, M9c.1 only. Check the recorded M9c decision in §5 and the verified revision for integrated Wave 9A in doc/roadmap/milestones/m9.md §3.
Read AGENTS.md, the M9 decision log, assigned guides in doc/roadmap/design/README.md and the lane playbook.
Implement resolution and restore against the frozen D5 test feed. Verify D’s fixtures at integration before 9B.
Follow the slice planning, review and serial integration rules. Return proof and revision to the coordinator.
```

- [x] **M9c.3** after integrated Wave 9D including both earlier plugin slices. With D support verify generated registration, overrides and clean install and removal before 9E.
  - **Converged (`lane/e-m9c-3`, Path A, `doc/plans/m9c-3-plugin-registration.{plan,review}.md`, readiness **GO**):** Built static zero-reflection CNG plugin registration (`RaviaPluginRegistrationGenerator.cs`, `RaviaPluginMetadataVerifier.cs`, `Ravia.App.Plugins.targets` with `<UsingTask>`, `EmitModuleInitializer` test-project opt-out, stale `RaviaPlugins.g.cs` pruning, and pure-BCL `System.Reflection.Metadata` `RAVPLG006` validation including cross-assembly generic base types), runtime `RaviaGeneratedPluginRegistry` + pure `RaviaAppBuilder.BuildConfiguration()` + startup-only `RAVPLG003` duplicate/service/`NativeView`-key conflict enforcement + `RegisterDefaultIfMissing` portable fallbacks + direct `RaviaApp.Run` / mobile fallback preserving `WindowOptions.BridgeFactory`/`ImageFetcherFactory`/`VideoPlayerFactory`, renderer-gated `RaviaWebEntrypointGenerator` `RaviaWebHost` exposure + `RaviaWebHost.RebindBridgeNavigationHooks()`, `H7` Path A (`AndroidVideoPlugin` promoted, `WebVideoPlugin` + `web` entry in `src/Ravia.Video/ravia/ravia.plugin.json`, `android` manifest entry deferred), CLI `.nuspec` dependency topological ordering + `RAVPLG003` cycle rejection + `ravia plugin verify --feed` multi-TFM isolated binary audit, cold-path `Ravia.Diagnostics` `diagnostics.getPlugins` RPC / `RaviaRemoteDriver.GetPluginsAsync` / MCP `get_plugins` gated behind `[FeatureSwitchDefinition("Ravia.Diagnostics.IsSupported")]` (`0 B` Release overhead), `dotnet new raviaplugin --kind native-service|native-view|portable`, and Learn guide + compile-checked snippets (`federated-native-plugins.md`, `LaneEM9c3PluginSnippets.cs`).
  - **Review & Verification:** Dual-lens `fresh-context-review-loop` converged on `Gemini Neon (High)` (**Lens A R2: `clear`**, **Lens B R2: `clear`**, **`spec-auditor` delta: `met`**); `make fmt-check` & `git diff --check` clean; all non-test files `<= 1,000` LOC (max `984`); full `RaviaUi.slnx` + `Ravia.App` Release `0` warnings / `0` errors; `4,964/4,964` C# tests across all 7 projects with **`90.10%` merged C# line coverage** (`319,430/354,537`); Release NativeAOT `PublishAot=true` passed for `Ravia.Samples.M16` (GPU `14.17 ms`/`23.35 ms`/`35.64 MiB`/`0` idle/`0 B` GC & CPU `0.32 ms`/`13.25 ms`/`0` idle/`0 B` GC), `Ravia.Samples.M3b` (GPU `12.22 ms`/`34.53 ms`/`49.03 MiB`/`0` idle/`0 B` GC), and hermetic outside-framework clean-feed consumer (`CleanApp.MacOS`, `0` foreign adapters, `0 B` GC/1,000 frames, `Ravia.Diagnostics.IsSupported == false` snapshot omitted, `RAVPLG006` pre-`CoreCompile`, clean uninstall + CPM); `make docs` `2,141` pages / `0` warnings.

```text
Take Lane E, M9c.3 only. Check the recorded M9c decision in §5 and the verified revision for integrated Wave 9D including both earlier plugin slices in doc/roadmap/milestones/m9.md §3.
Read AGENTS.md, the M9 decision log, assigned guides in doc/roadmap/design/README.md and the lane playbook.
With D support verify generated registration, overrides and clean install and removal before 9E.
Follow the slice planning, review and serial integration rules. Return proof and revision to the coordinator.
```

### [M16 Global styling and runtime appearance](../milestones/m16.md)

[Design](../m16-global-styling.plan.md) · [review](../m16-global-styling.review.md) · [Wave 9 rules](README.md#waves-912-ownership). Use only the listed M16 paths plus this tracker, LaneEM16* tests and the LaneE sample route.

- [x] **Wave 9C (`E9a` — `M16i`)** Effective style inspector. Start after all of Wave 9B has merged and passed verification.
  - Design · [Style resolution — Merge algorithm](../design/m16/style-resolution.md#merge-algorithm) · [Runtime appearance — Invalidation protocol](../design/m16/runtime-appearance.md#invalidation-protocol)
  - Show the winning declaration, discarded layers, scope and source location using lazy debug metadata. Confirm disabled diagnostics add no per-frame work. Verify T2, T7.
  - Scope: `src/Ravia.Diagnostics/Styling/, src/Ravia.Diagnostics/Protocol/`.
  - **Converged (`lane/e-m16-9c`, Path A, `doc/plans/m16-e9a.{plan,review}.md`, readiness **GO**):** Built cold-path `EffectiveStyleInspector` (`EffectiveStyleInspector{,.Properties,.Formatting,.Safety}.cs`) with full-history winning/discarded declarations (`Overridden`, `StrippedByUnstyled`, `SkippedByCapability`, `IgnoredFallback`), step-by-step mutual-exclusion reconciliation matching `ComponentStyleContext` bit-for-bit, lazy `IStyleProvider.TryGetDebugMetadata` lookup with Release-stripped graceful degradation, `TailwindStylePatchParser.M13.cs` FX token parity, safety/capability adjustment reporting (focus ring with `KeyboardOnly`+`IsKeyboardFocus`, `44×44` touch-target minimum, contrast, reduced-transparency/software glass fallback, reduced-motion freeze), NativeAOT source-generated DTOs (`DiagnosticsStyleInspectorTypes.cs`, `RaviaDiagnosticsJsonContext.cs`), bounded JSON-RPC `"diagnostics.inspectEffectiveStyle"` (`RaviaDiagnosticsAgent.Styling.cs`, `RaviaRemoteDriver.Styling.cs`), and interactive `0 B` GC `LaneEShowcasePage` (`LaneEShowcasePage{,.Providers}.cs` guarded `#if DEBUG || RAVIA_DIAGNOSTICS`); all 13 non-test files `<= 1,000` LOC (max `937`).
  - **Review & Verification:** Dual-lens `fresh-context-review-loop` converged (**Lens A R2: `clear`**, **Lens B R2: `clear`**, `spec-auditor` delta resolved); `Ravia.Diagnostics` Release + `Ravia.Samples.M16` (Debug, Release, Release+`EnableRaviaDiagnostics=true`) `0` warnings / `0` errors; `LaneEM16|M4d|M16` `80/80` PASS (incl. T2 cascade/parity + T7 `0 B` GC / `0` debug lookups when disabled or attached-idle); `dotnet format whitespace --verify-no-changes` clean.
- [x] **Wave 9E (`E9b` — `M16h`)** Token adoption and Learn. Start after Wave 9D and the [verified M9c.3 handoff](../milestones/m9.md#3-order-and-next-step).
  - Design · [Stylesheet language — One application, three complete system files](../design/m16/stylesheet-language.md#one-application-three-complete-system-files) · [Style resolution — A property-level oracle](../design/m16/style-resolution.md#a-property-level-oracle) · [Runtime appearance — Public interaction](../design/m16/runtime-appearance.md#public-interaction)
  - Exercise generated radius, spacing and font-size tokens from the B9b schema. Ship three example systems, authoring guide and a standalone template. Test absent styles preserve existing applications. Verify T1, T8.
  - Scope: `learn/, src/Ravia.Cli/`.
  - **Converged (`lane/e-m16-9e`, Path A, `doc/plans/m16-e9b.{plan,review}.md`, readiness **GO**):** Shipped standalone zero-`Platforms/` `dotnet new raviastyled` template (`templates/Ravia.Templates/content/ravia-styled/` with `__RAVIA_SAFE_NAMESPACE__` + `__RAVIA_PROJECT_NAME__`, canonical §2.1/§2.2 `ravia.theme.css` + `Styles/{Default,Glass,Compact}.ravia.css`, `[RaviaStyleTarget]` `Panel`/`Toolbar`, `MainView.ravia`, and `DesignSystemTests.cs`, leaving `ravia-app` 100% untouched); added `ravia styles init` (`StylesCommand.cs` with Roslyn AST `Configure(...)` inspection, `StylesTemplates.cs`, `ravia.theme.json`/`RAV034` guard, independent `UseTheme`/`UseColorScheme`/`UseStyleProviders` wiring with `<RootNamespace>` qualification, `--systems` implicit-`Default`/`RAV096`, sibling `.Web` note, and `AddCommand.Workspace.cs` reuse leaving `AddCommand.cs` untouched) and additive workspace-aware `ravia schema` styling export (`SchemaExporter.Styling.cs`, `SchemaDto.cs`: `styleProperties`, `customThemeTokens`, `designSystems`); upgraded `LaneEShowcasePage` (`LaneEShowcasePage.Tokens.cs`) with canonical token parity, 1-line `RenderTokenAdoptionStrip`, `MaxInspectorLines = 15` (`0` `VisualLinter` clipping at `904 × 470`, `0 B` GC); published compile-checked Learn snippets (`ravia.theme.css`, `Styles/{Default,Glass,Compact}.ravia.css`, `M16StyledExample.ravia`, `M16Snippets.cs` with `#if DEBUG || RAVIA_DIAGNOSTICS`), M16 authoring guide (`global-styling-and-design-systems.md`), verbatim `RAV090`–`RAV099` docs (`compiler-diagnostics.md`), and cross-links (`theming.md`, `theming-di-localization.md`, `templates-preview-cli.md`, 1-line `astro.config.mjs`).
  - **Review & Verification:** Dual-lens `fresh-context-review-loop` + `spec-auditor` converged (**Lens A R2: `clear`**, **Lens B R2: `clear`**, **spec-auditor R2: `met`**); `LaneEM16|M4d2|LaneEW4b|LaneEW6a|Wave9C` **`96/96` PASS** (incl. all `E9b-MF1`–`E9b-MF8`, `T1`, `T8`, `0 B` GC, `VisualLinter` zero-clip); `Ravia.Learn.Snippets` Debug + Release (`0` warnings / `0` errors, dual Native + `RaviaWebDesignSystemCss.g.cs`); `Ravia.Samples.M16` (`0` warnings / `0` errors); `make docs` (`docfx --warningsAsErrors` + Astro Starlight `2,146` pages + `llms.txt`, `0` warnings / `0` errors); `dotnet format whitespace --verify-no-changes` clean; all added/modified non-test files `<= 1,000` LOC (max `647`).
- [ ] **Serial close-out (`E9c` — `M16j`)** Package and certify styles. Start after all of Wave 9E has merged and passed verification.
  - Design · [Stylesheet language — Build and rejection tests](../design/m16/stylesheet-language.md#build-and-rejection-tests) · [Style resolution — Acceptance](../design/m16/style-resolution.md#acceptance) · [Runtime appearance — Acceptance](../design/m16/runtime-appearance.md#acceptance)
  - Pack compiler, runtime and control fixtures together. Build a clean app with an independently compiled control, verify all systems and document measured switch costs and fallback screenshots. Verify T1–T8.
  - Scope: `tools/pack-nuget.sh, learn/`.
  - Implemented on `main` (`8e20e28d`). The remaining checks are listed in [M16](../milestones/m16.md#serial-close-out--e9c).

### [M17 Geometry and editing foundations](../milestones/m17.md)

[Design](../m17-geometry-editing.plan.md) · [review](../m17-geometry-editing.review.md) · [Wave 10 rules](README.md#waves-912-ownership). Use only the listed M17 paths plus this tracker, LaneEM17* tests and the LaneE sample route.

- [ ] **Wave 10A (`E10a` — `M17f`)** Bounded edit history. Start after M17.0 has merged and passed verification.
  - Design · [Snapping selection history — History and a scrub fixture](../design/m17/snapping-selection-history.md#history-and-a-scrub-fixture)
  - Implement typed records, capacity limits, coalescing, saved cursor, branch invalidation and transaction rollback. Verify 120 updates commit one step, cancel none and eviction remains safe. Verify T4, T7.
  - Scope: `src/Ravia.Editing/History/`.
- [ ] **Wave 10C (`E10b` — `M17f.2`)** Input replay fixtures. Start after all of Wave 10B has merged and passed verification.
  - Design · [Viewport and interaction — Capture state machine](../design/m17/viewport-and-interaction.md#capture-state-machine) · [Snapping selection history — Snap resolver](../design/m17/snapping-selection-history.md#snap-resolver)
  - Build deterministic pointer and modifier sequences over the 10B fixture. Verify undo grouping, focus and cancellation through IRaviaDriver. Add snapping coverage after merge. Verify T3, T4.
  - Scope: `src/Ravia.Testing/Driver/, tests/Ravia.Tests/`.
- [ ] **Wave 10D (`E10c` — `M17g.2`)** Playground integration. Start after all of Wave 10C has merged and passed verification.
  - Design · [Geometry and bezier — Acceptance](../design/m17/geometry-and-bezier.md#acceptance) · [Viewport and interaction — Acceptance](../design/m17/viewport-and-interaction.md#acceptance) · [Snapping selection history — History and a scrub fixture](../design/m17/snapping-selection-history.md#history-and-a-scrub-fixture)
  - Combine the merged curve, history, viewport and selection APIs. Document app-defined targets and keyboard equivalents. Use the existing input until the numeric pilot merges. Verify T2, T5.
  - Scope: `learn/, samples/Ravia.Samples.M17/LaneE/`.
- [ ] **Serial close-out (`E10d` — `M17h`)** Consumer verification. Start after all of Wave 10D has merged and passed verification.
  - Design · [Geometry and bezier — Acceptance](../design/m17/geometry-and-bezier.md#acceptance) · [Viewport and interaction — Acceptance](../design/m17/viewport-and-interaction.md#acceptance) · [Snapping selection history — Acceptance](../design/m17/snapping-selection-history.md#acceptance)
  - Add the numeric Learn snippet and connect numeric editing to the reference transaction, rerun browser and device traces with snapping, verify dependency isolation and publish measured budgets in the report. Verify T1–T8.
  - Scope: `tools/pack-nuget.sh, learn/`.

### [M18 Drawing, visualization and property inspection](../milestones/m18.md)

[Design](../m18-drawing-visualization.plan.md) · [review](../m18-drawing-visualization.review.md) · [Wave 11 rules](README.md#waves-912-ownership). Use only the listed M18 paths plus this tracker, LaneEM18* tests and the LaneE sample route.

- [ ] **Wave 11E (`E11a` — `M18f`)** Studio integration. Start after all of Wave 11D has merged and passed verification.
  - Design · [Drawing — Interchange and acceptance](../design/m18/drawing.md#interchange-and-acceptance) · [Visualization — Acceptance](../design/m18/visualization.md#acceptance) · [Property inspector — Third-party editor and transaction](../design/m18/property-inspector.md#third-party-editor-and-transaction) · [Drawing editor](../design/m18/drawing.md#drawing-editor-reference) · [Inspector](../design/m18/property-inspector.md#inspector-reference) · [Chart behaviors](../design/m18/visualization.md#chart-reference-and-series-behavior)
  - Connect selected objects to Inspector, edit history and live phase graphs. Use profiler data through a sample adapter. Compile examples for each isolated package without new Diagnostics dependencies. Verify T4, T5, T8.
  - Scope: `samples/Ravia.Samples.M18/LaneE/, learn/`.
- [ ] **Serial close-out (`E11b` — `M18h`)** Package and certify Studio. Start after all of Wave 11E has merged and passed verification.
  - Design · [Drawing — Interchange and acceptance](../design/m18/drawing.md#interchange-and-acceptance) · [Visualization — Acceptance](../design/m18/visualization.md#acceptance) · [Property inspector — Acceptance](../design/m18/property-inspector.md#acceptance)
  - Inspect runtime dependency closure and compile opt-in and third-party consumers. Test draw → edit → inspect → undo → export together and capture GPU, software and Web differences. Verify T1–T8.
  - Scope: `tools/pack-nuget.sh, learn/`.

### [M19 Professional workspaces and developer tools](../milestones/m19.md)

[Design](../m19-professional-workspaces.plan.md) · [review](../m19-professional-workspaces.review.md) · [Wave 12 rules](README.md#waves-912-ownership). Use only the listed M19 paths plus this tracker, LaneEM19* tests and the LaneE sample route.

- [ ] **Wave 12A (`E12a` — `M19b.1`)** Command infrastructure. Start after M19.0 has merged and passed verification.
  - Design · [Commands and diagnostics — One command across several controls](../design/m19/commands-and-diagnostics.md#one-command-across-several-controls) · [Timeline reference — File and responsibility map](../design/m19/timeline-reference.md#file-and-responsibility-map)
  - Build typed command descriptors, availability and shortcut arbitration using current input routes. Test disabled commands, IME, focused text, modal priority and duplicates. Verify T4, T7.
  - Scope: `src/Ravia.Controls/Commands/`.
- [ ] **Wave 12B (`E12b` — `M19c`)** Profiler and replay. Start after all of Wave 12A has merged and passed verification.
  - Design · [Commands and diagnostics — Diagnostics data flow](../design/m19/commands-and-diagnostics.md#diagnostics-data-flow) · [Timeline reference — Render and interaction walkthrough](../design/m19/timeline-reference.md#render-and-interaction-walkthrough)
  - Add a test-host clock and modifier adapter with capability preflight. Capture bounded traces and expose optional visualizer integration in the sample. Show a frame selection linked to component causes, capture and layout. Replay an edited drag with snapshots. Verify T5, T7.
  - Scope: `src/Ravia.Diagnostics/, src/Ravia.Testing/`.
- [ ] **Wave 12C (`E12c` — `M19d`)** Editable component templates. Start after all of Wave 12B has merged and passed verification.
  - Design · [Timeline reference — What the developer receives](../design/m19/timeline-reference.md#what-the-developer-receives)
  - Implement ravia add component timeline with dry run, dependency reporting, conflict detection and compile tests. Replay move, trim, snap, cancel and undo on a 1,000-clip project. Verify T6, T7.
  - Scope: `src/Ravia.Cli/Commands/, src/Ravia.Cli/Templates/, src/Ravia.Cli/Ravia.Cli.csproj`.
- [ ] **Serial close-out (`E12d` — `M19e`)** Workspace validation. Start after all of Wave 12C has merged and passed verification.
  - Design · [Docking — Persistence and acceptance](../design/m19/docking.md#persistence-and-acceptance) · [Commands and diagnostics — Acceptance](../design/m19/commands-and-diagnostics.md#acceptance) · [Timeline reference — Installation and acceptance](../design/m19/timeline-reference.md#installation-and-acceptance) · [Docking workspace](../design/m19/docking.md#docking-reference)
  - Integrate Studio, template, dockable profiler and inspector. Run integrated browser docking and restore tests after D12b, then repeat device checks. Verify export of a sanitized failure trace, package boundaries and fresh-app install. Verify T1–T8.
  - Scope: `tools/pack-nuget.sh, learn/`.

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
Read doc/roadmap/design/m15/component-authoring.md#acceptance and doc/roadmap/design/m15/razor-and-fragments.md#migration-and-acceptance. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Show inspection of repeated control targets. Benchmark allocation, timing and idle against alpha.5 on an isolated machine. Prepare compile-checked examples. T7, T8.
Verify the LaneE showcase in samples/Ravia.Samples.M15. Keep the existing Render signature. Use filtered make test-lane checks and leave full gates to serial integration.
Record evidence, review verdict and outstanding checks in this lane.
```

### Serial after B8c prompt (`E8b` — Learn, packages and final verification)

```text
Take Lane E, E8b (M15f.2) only. Confirm B8c has merged and passed verification before starting.
Read doc/roadmap/design/m15/component-authoring.md#acceptance and doc/roadmap/design/m15/razor-and-fragments.md#migration-and-acceptance. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
M15 compatibility check: Record all five M16 compatibility proofs including the packaged custom control. Hand the verified E8b revision to the M9.0 coordinator before M16.0.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Validate matching packed runtime/compiler in a clean consumer. Finalize API migration notes, templates and Learn. Record post-migration results including device and Web parity. Close only with verified gates. T1–T8.
Verify the LaneE showcase in samples/Ravia.Samples.M15. Run the serial integration gates in milestones/m15.md.
Record evidence, review verdict and outstanding checks in this lane.
```

### Wave 9C prompt (`E9a` — Effective style inspector)

```text
Take Lane E, E9a (M16i) only after all of Wave 9B is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m16/style-resolution.md#merge-algorithm and doc/roadmap/design/m16/runtime-appearance.md#invalidation-protocol. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m16.md, doc/roadmap/m16-global-styling.plan.md, its review, and the M16 queue in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Diagnostics/Styling/, src/Ravia.Diagnostics/Protocol/ plus assigned tests, showcase and tracker.
Show the winning declaration, discarded layers, scope and source location using lazy debug metadata. Confirm disabled diagnostics add no per-frame work.
Verify T2, T7 and samples/Ravia.Samples.M16/LaneE/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 9E prompt (`E9b` — Token adoption and Learn)

```text
Take Lane E, E9b (M16h) only after Wave 9D and M9c.3 are merged and verified. Confirm the post-plugin base in doc/roadmap/milestones/m9.md §3.
Read doc/roadmap/design/m16/stylesheet-language.md#one-application-three-complete-system-files and doc/roadmap/design/m16/style-resolution.md#a-property-level-oracle and doc/roadmap/design/m16/runtime-appearance.md#public-interaction. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m16.md, doc/roadmap/m16-global-styling.plan.md, its review, and the M16 queue in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane planning, readiness and fresh review rules. Work within learn/, src/Ravia.Cli/ plus assigned tests, showcase and tracker.
Exercise generated radius, spacing and font-size tokens from the B9b schema. Ship three example systems, authoring guide and a standalone template. Test absent styles preserve existing applications.
Verify T1, T8 and samples/Ravia.Samples.M16/LaneE/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Serial close-out prompt (`E9c` — Package and certify styles)

```text
Take Lane E, E9c (M16j) only after all of Wave 9E is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m16/stylesheet-language.md#build-and-rejection-tests and doc/roadmap/design/m16/style-resolution.md#acceptance and doc/roadmap/design/m16/runtime-appearance.md#acceptance. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m16.md, doc/roadmap/m16-global-styling.plan.md, its review, and the M16 queue in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane planning, readiness and fresh review rules. Work within tools/pack-nuget.sh, learn/ plus assigned tests, showcase and tracker.
Pack compiler, runtime and control fixtures together. Build a clean app with an independently compiled control, verify all systems and document measured switch costs and fallback screenshots.
Verify T1–T8 and samples/Ravia.Samples.M16/LaneE/. Run the serial integration gates and record package and benchmark results.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 10A prompt (`E10a` — Bounded edit history)

```text
Take Lane E, E10a (M17f) only after M17.0 is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m17/snapping-selection-history.md#history-and-a-scrub-fixture. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m17.md, doc/roadmap/m17-geometry-editing.plan.md, its review, and the M17 queue in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Editing/History/ plus assigned tests, showcase and tracker.
Implement typed records, capacity limits, coalescing, saved cursor, branch invalidation and transaction rollback. Verify 120 updates commit one step, cancel none and eviction remains safe.
Verify T4, T7 and samples/Ravia.Samples.M17/LaneE/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 10C prompt (`E10b` — Input replay fixtures)

```text
Take Lane E, E10b (M17f.2) only after all of Wave 10B is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m17/viewport-and-interaction.md#capture-state-machine and doc/roadmap/design/m17/snapping-selection-history.md#snap-resolver. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m17.md, doc/roadmap/m17-geometry-editing.plan.md, its review, and the M17 queue in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Testing/Driver/, tests/Ravia.Tests/ plus assigned tests, showcase and tracker.
Build deterministic pointer and modifier sequences over the 10B fixture. Verify undo grouping, focus and cancellation through IRaviaDriver. Add snapping coverage after merge.
Verify T3, T4 and samples/Ravia.Samples.M17/LaneE/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 10D prompt (`E10c` — Playground integration)

```text
Take Lane E, E10c (M17g.2) only after all of Wave 10C is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m17/geometry-and-bezier.md#acceptance and doc/roadmap/design/m17/viewport-and-interaction.md#acceptance and doc/roadmap/design/m17/snapping-selection-history.md#history-and-a-scrub-fixture. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m17.md, doc/roadmap/m17-geometry-editing.plan.md, its review, and the M17 queue in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane planning, readiness and fresh review rules. Work within learn/, samples/Ravia.Samples.M17/LaneE/ plus assigned tests, showcase and tracker.
Combine the merged curve, history, viewport and selection APIs. Document app-defined targets and keyboard equivalents. Use the existing input until the numeric pilot merges.
Verify T2, T5 and samples/Ravia.Samples.M17/LaneE/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Serial close-out prompt (`E10d` — Consumer verification)

```text
Take Lane E, E10d (M17h) only after all of Wave 10D is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m17/geometry-and-bezier.md#acceptance and doc/roadmap/design/m17/viewport-and-interaction.md#acceptance and doc/roadmap/design/m17/snapping-selection-history.md#acceptance. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m17.md, doc/roadmap/m17-geometry-editing.plan.md, its review, and the M17 queue in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane planning, readiness and fresh review rules. Work within tools/pack-nuget.sh, learn/ plus assigned tests, showcase and tracker.
Add the numeric Learn snippet and connect numeric editing to the reference transaction, rerun browser and device traces with snapping, verify dependency isolation and publish measured budgets in the report.
Verify T1–T8 and samples/Ravia.Samples.M17/LaneE/. Run the serial integration gates and record package and benchmark results.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 11E prompt (`E11a` — Studio integration)

```text
Take Lane E, E11a (M18f) only after all of Wave 11D is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m18/drawing.md#interchange-and-acceptance and doc/roadmap/design/m18/visualization.md#acceptance and doc/roadmap/design/m18/property-inspector.md#third-party-editor-and-transaction and doc/roadmap/design/m18/drawing.md#drawing-editor-reference and doc/roadmap/design/m18/property-inspector.md#inspector-reference and doc/roadmap/design/m18/visualization.md#chart-reference-and-series-behavior. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m18.md, doc/roadmap/m18-drawing-visualization.plan.md, its review, and the M18 queue in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane planning, readiness and fresh review rules. Work within samples/Ravia.Samples.M18/LaneE/, learn/ plus assigned tests, showcase and tracker.
Connect selected objects to Inspector, edit history and live phase graphs. Use profiler data through a sample adapter. Compile examples for each isolated package without new Diagnostics dependencies.
Verify T4, T5, T8 and samples/Ravia.Samples.M18/LaneE/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Serial close-out prompt (`E11b` — Package and certify Studio)

```text
Take Lane E, E11b (M18h) only after all of Wave 11E is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m18/drawing.md#interchange-and-acceptance and doc/roadmap/design/m18/visualization.md#acceptance and doc/roadmap/design/m18/property-inspector.md#acceptance. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m18.md, doc/roadmap/m18-drawing-visualization.plan.md, its review, and the M18 queue in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane planning, readiness and fresh review rules. Work within tools/pack-nuget.sh, learn/ plus assigned tests, showcase and tracker.
Inspect runtime dependency closure and compile opt-in and third-party consumers. Test draw → edit → inspect → undo → export together and capture GPU, software and Web differences.
Verify T1–T8 and samples/Ravia.Samples.M18/LaneE/. Run the serial integration gates and record package and benchmark results.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 12A prompt (`E12a` — Command infrastructure)

```text
Take Lane E, E12a (M19b.1) only after M19.0 is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m19/commands-and-diagnostics.md#one-command-across-several-controls and doc/roadmap/design/m19/timeline-reference.md#file-and-responsibility-map. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m19.md, doc/roadmap/m19-professional-workspaces.plan.md, its review, and the M19 queue in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Controls/Commands/ plus assigned tests, showcase and tracker.
Build typed command descriptors, availability and shortcut arbitration using current input routes. Test disabled commands, IME, focused text, modal priority and duplicates.
Verify T4, T7 and samples/Ravia.Samples.M19/LaneE/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 12B prompt (`E12b` — Profiler and replay)

```text
Take Lane E, E12b (M19c) only after all of Wave 12A is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m19/commands-and-diagnostics.md#diagnostics-data-flow and doc/roadmap/design/m19/timeline-reference.md#render-and-interaction-walkthrough. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m19.md, doc/roadmap/m19-professional-workspaces.plan.md, its review, and the M19 queue in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Diagnostics/, src/Ravia.Testing/ plus assigned tests, showcase and tracker.
Add a test-host clock and modifier adapter with capability preflight. Capture bounded traces and expose optional visualizer integration in the sample. Show a frame selection linked to component causes, capture and layout. Replay an edited drag with snapshots.
Verify T5, T7 and samples/Ravia.Samples.M19/LaneE/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Wave 12C prompt (`E12c` — Editable component templates)

```text
Take Lane E, E12c (M19d) only after all of Wave 12B is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m19/timeline-reference.md#what-the-developer-receives. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m19.md, doc/roadmap/m19-professional-workspaces.plan.md, its review, and the M19 queue in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane planning, readiness and fresh review rules. Work within src/Ravia.Cli/Commands/, src/Ravia.Cli/Templates/, src/Ravia.Cli/Ravia.Cli.csproj plus assigned tests, showcase and tracker.
Implement ravia add component timeline with dry run, dependency reporting, conflict detection and compile tests. Replay move, trim, snap, cancel and undo on a 1,000-clip project.
Verify T6, T7 and samples/Ravia.Samples.M19/LaneE/. Use filtered make test-lane checks. Leave shared files and full gates to serial integration.
Record test results, review verdict and remaining integration checks in this lane.
```

### Serial close-out prompt (`E12d` — Workspace validation)

```text
Take Lane E, E12d (M19e) only after all of Wave 12C is merged and verified. Confirm the recorded base.
Read doc/roadmap/design/m19/docking.md#persistence-and-acceptance and doc/roadmap/design/m19/commands-and-diagnostics.md#acceptance and doc/roadmap/design/m19/timeline-reference.md#installation-and-acceptance and doc/roadmap/design/m19/docking.md#docking-reference. Cover the applicable worked cases in tests. Preserve locked behavior and verify proposed APIs against the sync decisions.
Read AGENTS.md, doc/roadmap/milestones/m19.md, doc/roadmap/m19-professional-workspaces.plan.md, its review, and the M19 queue in doc/roadmap/lanes/lane-e-cli-packaging-devtools.md.
Follow the lane planning, readiness and fresh review rules. Work within tools/pack-nuget.sh, learn/ plus assigned tests, showcase and tracker.
Integrate Studio, template, dockable profiler and inspector. Run integrated browser docking and restore tests after D12b, then repeat device checks. Verify export of a sanitized failure trace, package boundaries and fresh-app install.
Verify T1–T8 and samples/Ravia.Samples.M19/LaneE/. Run the serial integration gates and record package and benchmark results.
Record test results, review verdict and remaining integration checks in this lane.
```
