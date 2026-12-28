# Ravia UI — Progress

This file is the **hand-over between sessions**. A new session reads it first (after [`AGENTS.md`](../../AGENTS.md)) to know what is done, what is in flight, and what comes next.

Rules:

- Keep it current and short: facts, status, and pointers, not explanations already in other documents.
- Mark items `[x]` only when they are done **and verified** (`make ci`, `make aot-check`, `make docs` pass as applicable).
- Milestone detail (slices, steps, work found during planning, decisions) lives in one file per milestone under [`milestones/`](milestones/); this file keeps the snapshot, cross-milestone known issues, and the session log.
- Newest session log entry on top. Keep at most the last 5 entries; older detail lives in git history.
- §5 holds only issues that affect day-to-day work now; issues for later milestones live in [`known-issues-later.md`](known-issues-later.md).

---

## 1. Snapshot

| | |
|---|---|
| **Updated** | 2026-12-28 · **`E9c` (`M16j`) implemented on `main` (`8e20e28d`)**: packaged styling check, browser scenario, Glass fallbacks and the M16 report. Its final checks wait for the WebGPU layout work in [issue #17](https://github.com/ravia-ui/ravia/issues/17). |
| **Branch** | `main` |
| **Last commit** | `8e20e28d` (`feat(m16): package and check global styling end to end (E9c)`) |
| **Uncommitted** | Check `git status --short` for current changes. The [DX2 handoff](../build-improvement/progress.md) is tracked separately. |
| **Current milestone** | 🟡 [M16](milestones/m16.md) in progress (`M16.0` ✅ `584f571` → Wave `9A` ✅ `f218555` → `M9c.1 ∥ M9c.2` ✅ `9144cbe` → Wave `9B` ✅ `52ce7d8` → Wave `9C` ✅ `60dc35c` → Wave `9D` ✅ `d2e3e6f` → `M9c.3` ✅ `954060b5` → **Wave `9E` ✅ `b03f037a`** → **`E9c` (`M16j`)** 🟡 `8e20e28d`, final checks open); [M9](milestones/m9.md) `M9.1` ✅ `26b2c00`, `M9c.1 ∥ M9c.2` ✅ `9144cbe`, `M9c.3` ✅ `954060b5`, **`G-arm64` / `H-arm64`** independent off `26b2c00`, `M9d` waits for `G5 + H4` across all four RIDs. M6c.2b and M10 stay separate. |
| **Next step** | WebGPU layout rework ([issue #17](https://github.com/ravia-ui/ravia/issues/17)), then the open `E9c` checks and M16 close. Independently, **`G-arm64`** / **`H-arm64`** off `26b2c00` on dedicated ARM64 machines. |
| **Tests** | **`E9c` (`8e20e28d`):** `make ci` stopped at 1 failing test of 2,098 in `Ravia.Tests` (6,216 B instead of 0 B in `M4cZeroGcAndTestIdTests`, then 3 of 3 runs passed with its class). Format, lint, Rust tests and coverage, and the other C# projects pass: LanguageServer 148, Host.MacOS 25, Compiler 547, Portable 65, Web 233, Three 2,547. Merged C# coverage of the same run is **90.09%** (333,826 of 370,528 lines). `make docs`, `make baseline-test` and 12 browser comparison runs pass. **Not run on this version:** AOT, packaging, `verify-web`, sample timing and phones. |
| **Quality gate** | `make ci` (plus `make aot-check` and `make docs` on AOT/API/doc changes) |

## 2. Milestones

| Milestone | Status |
|---|---|
| Design documentation (`doc/01`–`doc/05`, `doc/roadmap/`) | [Roadmap v1.29](roadmap.md) · planning through M19. Implementation status is tracked per milestone below. |
| **M0** Walking skeleton | ✅ Done (`b6674ec`; [plan](../plans/m0-walking-skeleton.plan.md)) |
| **M1** Roslyn `.razor` compiler & reactive core | ✅ Done (`febfc1d`; [M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) |
| **M2** Core controls, macOS bridge, bare mobile hosts & `.ravia` LSP | ✅ Done (`3c159f5`, `f63de74`, `5c178e4`, `3799010`, `202abdc`; [M2a](../plans/m2a-core-controls.plan.md), [M2a2](../plans/m2a2-images-and-ime.plan.md), [M2b](../plans/m2b.plan.md), [M2c](../plans/m2c.plan.md), [LSP/Rider](../plans/ravia-lsp-rider.plan.md)) |
| **M3** `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments | ✅ Done — [details](milestones/m3.md) (`M3a` `1a21701`/`9fb86fb` ✅, `M3b` `6597ec8` ✅, `M3b.2` `0e20134` ✅) |
| **M4** Blazor app DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries | ✅ Done — [details](milestones/m4.md) (`c562a8a`, `314a474`, `847c48e`, `e501168`, `de4d8f4`, `2a861d7`, `751d045`, `83d5b2b`, `5eaad46`, `65034ba`) |
| **M5** Studio canvas, variable fonts, 2D `<Canvas>`, gestures, `Ravia.Maps` & `Ravia.A2Ui` | ✅ Done — [details](milestones/m5.md) (`43480e7`, `7210ca5`, `6048b90`, `d809e8b`, `f0073e9`, `77527cc`, `d4a9a78`, `71291e6`, `9ff4a88`, `bf1c75b`) |
| **M6** Extensible `Ravia.Bridge`, Native Swift/Kotlin/Rust Plugins, `pt_app` rewrite & `M6d` control/IME stabilization | 🟡 In progress — [details](milestones/m6.md) (`M6a.1`–`M6c.2a`, `0.1.0-alpha.2`, `0.1.0-alpha.3` [`a48fe2a`], `0.1.0-alpha.4` [`f160fcb`, `31/31`], **`0.1.0-alpha.5`** [`e6a30bf`/`9c239d7`, `38/38` live on NuGet.org, run `50605518818` ✅], & `M6d` shipped; `M6c.2b` in progress in `pt-app/dotnet/`) |
| **M7** Global Typography (`A1`/`A2`), CLDR `l10n` (`B1`), `@typeparam` Generics (`B2`), Multi-Window (`D2`) & Phase-2 Web (`B3`) | ✅ Complete — **`A1` (`M7a.1`), `B1` (`M7b.1`), Pre-Wave-2 ABI (`089f2b7`), Wave 2A (`A2` + `B2`, `0d57232`), `D2` (`M7c` Multi-Window, `f8df7ea`), and `B3` (`M7d` Phase-2 Web `Ravia.Web` + `Ravia.WebGpu` + `M7d.Web.Browser`, Wave 3A)** all shipped on `main` ([parallel roadmap](flutter-parity-parallel-roadmap.md) & [`lanes/`](lanes/README.md)) |
| **M8** Controls v2, Sliver Scroll, Vector `<Canvas>`/Lottie, Audio/Camera/Commercial Bridges & `ravia` CLI | ✅ Complete — **Wave 2B (`f8df7ea`)**, **Wave 3A (`7a4ac5b`)**, **Wave 3B.1 (`a7289eb`)**, **Wave 3B.2 (`a7f9c4b`)**, **Wave 3B.3 (`fbe8df2`)**, and **Wave 4A (`D3c`, `e4d1340`)** all shipped on `main` ([lanes roadmap](lanes/README.md#14-live-parallel-wave-roadmap-lanes-ae)) |
| **M9** [Platform isolation, plugins and desktop hosts](milestones/m9.md) | 🟡 In progress (`M9.0` ✅ `ed7869f`; `M9.1` ✅ `26b2c00`; M9c reassessment recorded `584f571`; `M9c.1 ∥ M9c.2` ✅ `9144cbe`; **`M9c.3` ✅ `954060b5`**; **`G-arm64` / `H-arm64`** released on `26b2c00`) · [Schedule](lanes/README.md#m9-integration-windows) · [Designs](design/README.md#m9). Start [G-arm64](lanes/lane-g-arm64-windows.md) and [H-arm64](lanes/lane-h-arm64-linux.md) off `26b2c00`. [G-x64](lanes/lane-g-x64-windows.md) and [H-x64](lanes/lane-h-x64-linux.md) await hardware. `M9d` waits for `G5` and `H4` across all four RIDs. |
| **M10** `Ravia.Three` three.js-compatible 3D *(Separate Track — independent Lane F)* | 🟡 In progress — [details](milestones/m10.md) · [architecture](ravia-three-3d-roadmap.md) · [Lane F playbook](lanes/lane-f-3d-three.md) (`F0a` `48e150d`, `F0b` `0802f95`, `F1a` `75f028d`, `F1b-1` `f1a96a5`, `F1b-2` `214323b`, `F1c` `5b31c9d`, `F2a` `47f9919`, `F2b` `b2be307`, `F2c` `7f0e547`, `F2d` `f528821`; excluded from `Lanes A–E` wave budgets) |
| **M11** Expo-Grade App, Router & Native Plugin DX (`Lanes A–E`) | ✅ Complete — [details](milestones/m11.md) · [parallel roadmap](flutter-parity-parallel-roadmap.md) (**`M11a.1` `B4` `fbe8df2`, `M11b` `E4a` `e4d1340`, `M11d` `A4` `e4d1340`, `M11a.2` `C4` `23cd3cb`, `M11c` `D4a` `23cd3cb`, `M11e.1` `B5` `23cd3cb`, `M11e.2` `D4b` `c38e345`, `M11f` `E4b` `c38e345`, `M11g` `D4c` `c722866` — all 7 slices shipped on `main`**) |
| **M12** Production Web (`Ravia.Web` + `Ravia.WebGpu` Parity, CLI, Packaging & Live Browser E2E, `Lanes A–E`) | ✅ Complete — [details](milestones/m12.md) · [waves](lanes/README.md#14-live-parallel-wave-roadmap-lanes-ae) (**Wave 5A** `0d05e70` ✅, **Wave 5B** `c10d1e7` ✅, **Wave 5C** `6a49625` ✅, **Wave 5D Slice 4a `M12p`** `faf830e` ✅, & **Wave 5D Slice 4b `E5b`** `8e0ac7d` ✅ — all 11 slices shipped on `main`) |
| **M13** Advanced GPU Visual Effects, Liquid Glass, Procedural Shaders (`Ravia.Fx`), 2.5D SDF Lighting & System Materials (`Lanes A–E`) | ✅ Complete — [details](milestones/m13.md) · [waves](lanes/README.md#14-live-parallel-wave-roadmap-lanes-ae) (**Pre-Wave-6 Sync** `7941f0e` ✅, **Wave 6A** `A6a` ∥ `B7a` ∥ `D6a` `b136d45` ✅, & **Wave 6B** `A6b` ∥ `C6a` ∥ `E6a` `6295d39` ✅ — all 7 slices shipped on `main`; `0` `ElementNode` ABI growth, `0 B` GC, `0.0%` idle CPU) |
| **M14** [Software rendering fallback](milestones/m14.md) | ✅ Complete — **`M14.0` (`45272dd`), Wave 7A (`76f4716`), Wave 7B (`a465da8`), and serial `E7b` close-out (`e674db6`) shipped on `main`** ([`SW3` report](../benchmarks/m14-sw3-report.md)). Headless and macOS complete; Windows/Linux in separate `M9` track. |
| **M15** [Component-aware rendering and RaviaComponent](milestones/m15.md) | ✅ Complete — **`M15.0`** (`ff28e74`) ✅ · **Wave 8A (`566789d`)** ✅ · **Wave 8B (`53423a6`)** ✅ · **Wave 8C (`1a21497`)** ✅ · **Serial `B8c` (`d0262a7`)** ✅ · **Serial `E8b` (`64e0c79`)** ✅ (hands off 5 M16 proofs + `0.1.0-alpha.6` baseline to `M9.0`) |
| **M16** [Global styling and runtime appearance](milestones/m16.md) | 🟡 In progress — `M16.0` ✅ `584f571` → Wave `9A` ✅ `f218555` → `M9c.1 ∥ M9c.2` ✅ `9144cbe` → Wave `9B` ✅ `52ce7d8` → Wave `9C` ✅ `60dc35c` → Wave `9D` ✅ `d2e3e6f` → `M9c.3` ✅ `954060b5` → **Wave `9E` ✅ `b03f037a`** → **`E9c` (`M16j`)** 🟡 `8e20e28d`, final checks open · [Wave 9 design](m16-global-styling.plan.md) · Design System Playground |
| **M17** [Geometry and editing foundations](milestones/m17.md) | ⬜ Queued after M16 · [Wave 10 design](m17-geometry-editing.plan.md) · Geometry Playground |
| **M18** [Drawing, visualization and property inspection](milestones/m18.md) | ⬜ Queued after M17 · [Wave 11 design](m18-drawing-visualization.plan.md) · Ravia Studio |
| **M19** [Professional workspaces and developer tools](milestones/m19.md) | ⬜ Queued after M18 · [Wave 12 design](m19-professional-workspaces.plan.md) · Studio Workspace |

Milestone scope and "done when": [`doc/roadmap/roadmap.md`](roadmap.md).

## 3. Done

### Documentation (in `doc/` and `learn/`)

- [x] Core architecture & vision docs (`doc/01`–`doc/05`, [`doc/README.md`](../README.md))
- [x] Unified roadmap v1.11 (`M0`–`M7`, anchored to three real-world benchmarks — `pt_app` Flutter+Rust, `Spotgide-Blazor` Blazor+MAUI+Web, and `gastro-support` Flutter+ASP.NET Core .NET 11 — covering multi-platform templates / `.ravia` debugging / `[RaviaPreview]`, unified `IRaviaDriver` live-app E2E & Live Visual Tree/MCP tooling, 5-layer zero-GC UI animations, tablet-first progressive/responsive layouts, 4-tier external `.ravia` component library & Swift/Kotlin/Rust native plugin ecosystem, `Ravia.MapLibre` core + MapLibre GL JS parity `M5c.3`, `<DataGrid>`, `<SelectionArea>`, `<SvgImage>`, color emoji / `<RichText>` / gradients, `IWebAuthenticator` / deep links / `IPrintService`, and `M5d` `Ravia.A2Ui` v1.0 generative UI renderer) ([`roadmap.md`](roadmap.md))
- [x] Ravia UI Learn documentation site (`learn/`, DocFX + Astro Starlight + compile-checked `learn/snippets/`, `f63de74`; GitHub Pages auto-deploy at `https://ravia-ui.github.io/ravia/` via `.github/workflows/docs.yml`, `11a6c5a`)

### Milestone details

Shipped & active milestone detail lives in [`milestones/`](milestones/) and locked plans live in [`../plans/`](../plans/):

- **M0 — Walking skeleton:** ✅ `b6674ec` ([plan](../plans/m0-walking-skeleton.plan.md)) — macOS `wgpu` Metal host, 4 MB Ping-Pong `FrameArena`, `taffy` Flexbox, single-pass SDF + glyph atlas, NativeAOT `< 35 MB`, `0 B` GC
- **M1 — `.razor` compiler & reactive core:** ✅ `febfc1d` ([M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) — Roslyn `IIncrementalGenerator`, compile-time Tailwind, `ComponentHost`, subtree memoization, `Debug` Hot Reload, spring animations
- **M2 — Core controls, macOS bridge, mobile hosts & `.ravia` LSP:** ✅ `3c159f5`, `5c178e4`, `3799010`, `202abdc` — `<ScrollView>`, `<Virtualize>`, `<Popover>`, `<Tooltip>`, `<TextInput>` + IME, `<Image>` LRU, macOS `Ravia.Bridge` + VoiceOver, bare iOS/Android hosts + `Ravia.Bridge.MauiEssentials` + safe areas, `.ravia` extension + `Ravia.LanguageServer` + Rider plugin
- **M3 — `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments:** ✅ `1a21701`, `9fb86fb`, `6597ec8`, `0e20134` ([`m3.md`](milestones/m3.md)) — `<GpuViewport>`, zero-copy YUV `<VideoSurface>` + `<NativeHost>` DRM underlay, zero-GC `RenderFragment` / `RenderFragment<TContext>`, 50-bit `StyleOverride`, blittable `UiCommand`, and built-in `<Video>` / `<VideoScrubber>` controls
- **M4 — Blazor App DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries:** ✅ `c562a8a`..`65034ba` ([`m4.md`](milestones/m4.md)) — dynamic `Style`, `#line` `.ravia` breakpoints, `[CascadingParameter]`, responsive `sm:`–`xl:` + `ViewportInfo`/`BreakpointEpoch`, `Observe(...)`, `@bind`, post-layout GPU `VisualEffect` transitions, CSS Grid, `<Icon>`, SDF tap-ripple, `<AnimatedPresence>`, `<TextArea>`, `Ravia.Navigation` + leave guards + nested shells, 16 `Ravia.Controls` + `<Form>`, `Ravia.Testing` (`IRaviaDriver`, `RaviaTestHost`, `VisualLinter`), `Ravia.Diagnostics` + MCP + `RaviaRemoteDriver`, `Ravia.App` + `Ravia.Templates` (`dotnet new ravia` & `ravialib`) + `[RaviaPreview]` + `src/Ravia.Cli`, `_Imports.ravia`, `[assembly: RaviaAssetPackage]`, custom `@theme` + GPU `/opacity`, compile-time Constructor DI & `[RaviaScoped]`, reactive `ILocalization`, and NuGet `.xml` LSP docs
- **M5 — Studio Canvas, Variable Fonts, 2D `<Canvas>`, Gestures, `Ravia.Maps`, `Ravia.MapLibre` & `Ravia.A2Ui`:** ✅ `43480e7`..`bf1c75b` ([`m5.md`](milestones/m5.md)) — `ElementNode == 256 B` extended side-tables, bundled variable fonts (`<RaviaFont>`), `Rgba8Unorm` color emoji, `<RichText>` + `<SelectionArea>`, float `AspectRatio`, `<Image>` focal/zoom crop, `rotate-*`/shear, GPU gradients, `resvg` `<SvgImage>`, `RaviaOffscreenRenderer`, native 2D `<Canvas>`, pinch/gesture disambiguator, `<Draggable>`/`<DropTarget>`, 13 `cursor-*`, `<ShortcutScope>`, 2D virtualized `<DataGrid>`, automatic FLIP `transition-layout`, pure `Ravia.Maps` (2D slippy + GPX), native `Ravia.MapLibre` (`maplibre-native-c` + `<GpuViewport>` + MapLibre GL JS parity Tiers 1–3), and opt-in `Ravia.A2Ui` + `Ravia.A2Ui.Generators` (A2UI v1.0 generative UI renderer)

## 4. Next

The active milestone's remaining steps live in its progress file; this list holds only the next one or two concrete steps.

- [x] **`E9c` implementation (`8e20e28d`):** packaged styling check, `m16-global-styling`, Glass fallbacks and [the M16 report](../benchmarks/m16.md).
- [ ] **Next (Mac)** — Plan and build the WebGPU layout rework ([issue #17](https://github.com/ravia-ui/ravia/issues/17)). Earlier work is saved in `.local/webgpu-layout-followup/` on this Mac. Then run the open `E9c` checks and close [M16](milestones/m16.md).
- [ ] **Next (Dedicated ARM64 machines, independent)** — Launch **`G-arm64`** ([Windows ARM64 host](lanes/lane-g-arm64-windows.md)) and **`H-arm64`** ([Linux ARM64 host](lanes/lane-h-arm64-linux.md)) off verified `M9.1` (`26b2c00`).

## 5. Known issues and open points

Issues that affect day-to-day work now. Cross-milestone items deferred to `M5`–`M7` and public release live in [`known-issues-later.md`](known-issues-later.md).

| Item | Notes |
|---|---|
| NativeAOT memory limits (`make aot-check`) | M0 and M1 use the default idle and active limits of `45 MiB`. The idle limit increased from `35 MiB` on 2026-12-12. M2a keeps the `45 MiB` idle target and uses smoke limits of `50 MiB` idle and `60 MiB` active for interactive controls. The GPU swapchain-init gate was likewise raised from `30 ms` to `50 ms` (`M1` read `35.17 ms` at load `72`; `~14 ms` when quiet). Per-sample idle/active overrides: `M2a2` `86`/`91`, `M3a` `62`/`70`, `M3b` `62`/`70`, `M4b` `70`/`72 MiB` (bumped +2 MiB in `6295d39` for `Ravia.Fx` + `/fx-gallery` + `/light-lab`; warm `M4b` reads `61.83/64.47 MiB`). Profile with `footprint -p` / `vmmap -summary` if quiet `M0` rises above `~36 MiB`. |
| Mobile `.NET` SDK paths in JetBrains Rider (`RaviaUi.slnx`) | `Ravia.Host.iOS`, `Ravia.Host.Android`, `Ravia.Bridge.MauiEssentials`, and `Ravia.Samples.M2c.{iOS,Android}` build directly in `RaviaUi.slnx` (`net11.0-ios` Xcode `27.2`, `net11.0-android` API `37.0`). In Rider, ensure *Settings → Build, Execution, Deployment → Android* points to `~/Library/Android/sdk` and *Apple Platforms* points to `/Applications/Xcode-27.2.0.app`. |
| Wave 3B Part 2 & 3 native artifacts & owed checks | In-repo builds now auto-build both Apple Swift `.xcframework`s (`tools/Ravia.AppleNativeBuild.targets`, opt out `-p:RaviaSkipAppleNativeBuild=true`) and Android Kotlin `.aar`s (`tools/Ravia.AndroidNativeBuild.targets`, opt out `-p:RaviaSkipAndroidNativeBuild=true`) across `Camera`/`Audio`/`WebView`/`Billing`/`PushNotifications`. Owed manual macOS WebView + device camera/audio/billing/push checks and pre-existing Android issues: [`known-issues-later.md`](known-issues-later.md#wave-3b-part-2-follow-ups-c3b--d3a-2026-12-13). |
| Zero-allocation tests that fail now and then | `M4cZeroGcAndTestIdTests.SteadyStateZeroGc_PassesOnGpuEnabledAndPostResizePaths_AndDetectsAllocations` measured 6,216 B once in a full run and passes alone. The cause is not known. A similar case is in [issue #3](https://github.com/ravia-ui/ravia/issues/3) |
| C# coverage margin | 90.09% with a minimum of 90%. New code without tests can fail the gate |
| NuGet `Ravia` / `Ravia.*` name reservation | `0.1.0-alpha.1`–`0.1.0-alpha.5` (`38/38` live on NuGet.org via run `50605518818` ✅; Learn Docs deployed via `50543589410` ✅) are published. Still request official `Ravia.` ID prefix reservation on NuGet.org (`doc/05` §2). |

## 6. Working locally

Standard commands from the repository root (`make help` lists every target):

- `make ci` — full gate (`fmt-check`, `lint`, `coverage` ≥ 90% C# & Rust, `0 B` GC checks)
- `make test-ide` — Rider Gradle JUnit tests + VS Code extension dual-tsconfig typecheck & `node:test` suite
- `make aot-check` — Release `PublishAot=true` verification (`15/15` samples incl. `M14` GPU + CPU, `M15`, & `M16` GPU + CPU; auto-cleans `aot-publish/` unless `KEEP_AOT_PUBLISH=1`)
- `make check-software-optout` — verifies `-p:RaviaEnableSoftwareRenderer=false` (`0` `software::` symbols, exact exit `1` + `UnsupportedMode`, GPU smoke PASS, and binary size deltas)
- `make clean-temp` — reclaims disposable build/test/AOT/mobile/docs/packaging temp directories (`TestResults`, `aot-publish*`, NativeAOT `osx-arm64` intermediates, `llvm-cov-target`, `no-software`, mobile Rust targets, `M6b/rust/target`, `learn/{_site,api}`, `artifacts/*`) while preserving incremental `native/target/{debug,release,three}`
- `make disk-usage` — reports top workspace, `native/target/*`, and `/tmp/ravia-*` disk consumers
- `make docs` — DocFX metadata + Astro Starlight + compile-checked `learn/snippets/`
- `make pack` — build multi-RID Release `ravia_native` (`osx-arm64`, `ios` `.xcframework`, `android-arm64`) + pack & audit all 40 default NuGet packages (including `Ravia.Host.MacOS`, `Ravia.Video.Apple`, `Ravia.Fx`, and the 6 `Ravia.Web*` packages; opt-in `--include-camera` / `--include-audio` / `--include-webview` / `--include-billing` / `--include-push` / `--include-three` native packs) into `artifacts/nuget/`
- `make verify-nuget` — isolated pure local-feed E2E check (`dotnet new ravia` with `0 B` `Ravia.Fx` bloat check, isolated `FxApp` `ravia add fx` NativeAOT publish, `--split`, `--web`, `--split --web`, `ravialib`, `raviaplugin`, `Ravia.Cli` global + cold local tool, Release NativeAOT, `ravia package web`, transitive macOS rpath/Android APK/2-hop iOS `.xcframework`, `osx-x64` fail-fast)
- `make verify-web` — live Playwright Chromium E2E suite (Suite A: 9-tab `Ravia.Samples.M7d.Web.Browser` HTML + WebGPU + `0 B` GC + `0` idle RAFs + `beforeunload` leave-guard; Suite B: scaffolded `dotnet new ravia --web --web-renderer both` + `ravia package web --pwa --host-preset all --coop-coep` with `_headers`, `crossOriginIsolated`, active SW, SPA fallback, and modal/routing checks)
- `make verify-web-parity [SCENARIO=<name>]` — on-demand `M12p`/`M13`/`M15` HTML ↔ WebGPU parity suite (Tier-1 `WebGpuFlexLayout` ↔ `taffy` differential tests + Tier-2 live Chromium side-by-side 8-group catalog incl. `visual-fx-glass-light` & `m15-authoring-canvas`, with PNG captures in `artifacts/web-parity/`, `0 B` live Mono WASM GC, `0` idle RAFs, `0` flow-sibling overlaps)
- `make check-rust-mobile` — cross-check `native/ravia_native` & `samples/Ravia.Samples.M6b/rust` for iOS, iOS Simulator, and Android
- `make install-rust-tools` — install pinned `uniffi-bindgen-cs` (`v0.12.1+v0.32.2`) for `<RaviaRustCrate>` builds
- `tools/verify-pt-engine-ffi.sh` — opt-in NativeAOT + iOS `.xcframework` + Android `arm64-v8a` smoke check against local `pt-engine`

## 7. Session log

### 2026-12-28 — Implemented `E9c` (`8e20e28d`), final checks open

- **Shipped:** clean-feed check for a packed control library, app and template. Browser scenario `m16-global-styling`. Readable Glass fallbacks. WebGPU percentages applied once. [M16 report](../benchmarks/m16.md).
- **Review:** 13 rounds with `gpt-6.3-astra` (high). The larger WebGPU layout rework left M16 and became [issue #17](https://github.com/ravia-ui/ravia/issues/17).
- **Checks:** one allocation test failed in `make ci` and passed when repeated. Coverage is 90.09%. AOT, packaging, timing and phone checks were left out by operator decision.

### 2026-12-27 — Shipped Wave `9E` (`b03f037a`, `B9e ∥ D9b ∥ E9b` + `F5`) — Released Serial Close-Out `E9c` (`M16j`)

- **Parallel lanes (`B9e ∥ D9b ∥ E9b`) planned, built, reviewed & integrated serially `B → D → E` + `F5` (`b03f037a`, `0` Rust/C-ABI edits, `0` Lane F edits):** Every lane passed `plan-critic`, `/implementation-readiness-check` (**GO**), dual-lens `fresh-context-review-loop`, `spec-auditor` (`met`), cross-lane `F5` integration (`Wave9EM16F5IntegrationTests`), and 6 rounds of `gpt-6.3-astra` (high) cross-model review (**92+** findings resolved across R1–R5 + 7 surgical R6 fixes `M53`/`M55`/`M57`/`M59`/`M61`/`L20`/`L21`):
  - **`B9e` (Lane B):** `.ravia.css` & `ravia.theme.css` LSP completion, hover, go-to-definition (`CompilationReference` source navigation), cross-file rename with two-pass MSBuild item evaluation & `O(1)` bucketed `PhysicalPathSet`, quick-fix suggestions, semantic tokens, VS Code extension selectors/watchers (`13/13`), and provenance-locked atomic style hot reload (`RaviaStyleReloadRegistry`, immutable `__Generation` swap, weak tracked types, filtered rollback).
  - **`D9b` (Lane D):** macOS/iOS/Android platform appearance & accessibility bridges, `MobileOverlayAppearancePolicy`, binary-compatible 11/13-param `RaviaEmbeddedRuntime` with scoped per-view bridge isolation (`ScopedEmbeddedBridge`, zero eager lazy-factory materialization), opt-in zero-GC double-buffered `FrameArena` focus-preservation bitsets (memoization + `ErrorBoundary` rollback safe), and `LaneDShowcasePage` live gesture/focus verification.
  - **`E9b` (Lane E):** `ravia styles init` & `ravia schema` styling export with two-pass MSBuild config evaluation (`MSBuildProjectFullPath`/`MSBuildProjectExtension`) & Roslyn `AnalyzeControlFlow` `App.cs` wiring, standalone `ravia-styled` template (Default/Glass/Compact), zero-GC page-owned UTF-8 `LaneEShowcasePage` inspector (384+ unseen states at `0 B` GC, WCAG AA contrast & `EffectiveStyleInspector` parity), and Learn Global Styling guide + compile-checked snippets.
- **Gates verified (`b03f037a`):** `dotnet format whitespace --verify-no-changes` & `git diff --check` (`0` diffs), max non-test file `997` LOC (`<= 1,000`), zero-warning `TreatWarningsAsErrors=true` builds (full `RaviaUi.slnx` Debug, Release `Ravia.Host.{MacOS,iOS,Android}`, Debug+Release `Ravia.Learn.Snippets`), `tools/vscode-extension` **`13/13`** PASS, full 7-project C# suite **`5,290/5,290`** PASS @ **`90.03%`** merged line coverage (`330,743/367,374` lines), Release NativeAOT `Ravia.Samples.M16` 6-tab GPU+CPU smoke matrix PASS (GPU default `20.48 ms` / `38.45 MiB`, `--tab={b,d,e}`, CPU `--renderer=software --tab={shared,d}`, `0` idle, **`0 B` GC**), `make docs` (`2,153` Starlight pages, `0` warnings, `llms.txt`), `dotnet build-server shutdown && make clean-temp`; `.worktrees/lane-{b,d,e}` removed (unrelated worktrees untouched).

### 2026-12-27 — Shipped `M9c.3` (`954060b5`, Generated CNG Plugin Registration, Binary Audit, Diagnostics & Templates) — Released Wave `9E`

- **Implementation & 6-round `claude-opus-5-6` cross-model review (`954060b5`, `0` Rust/C-ABI edits, `0` Lane F edits):** Passed `plan-critic`, `/implementation-readiness-check` (**GO**), dual-lens `fresh-context-review-loop`, `spec-auditor` (`met`), and 6 rounds of `claude-opus-5-6` (high) cross-model review resolving **28/28** findings (`H1`–`H2`, `M1`–`M8`, `L1`–`L18`; final verdict **clear**, `0` open):
  - **CNG static registration & binary audit (`src/Ravia.App/Cng/`, `src/Ravia.Cli/Plugins/`, `src/Ravia/App/`):** Shipped `RaviaPluginRegistrationGenerator`, pure-BCL `System.Reflection.Metadata` `RaviaPluginMetadataVerifier` (`RAVPLG003`/`RAVPLG006`, distinguishing unresolved third-party base assemblies from known non-plugin framework/SDK/`Ravia.*` types, handling corrupt `.nupkg`/DLLs cleanly in `ravia plugin verify`), transitive dependency closure in `PluginPropsGenerator`, stable Kahn ordering with `RegisterManualPluginAlias` preserving `IsAnonymousManual: true`, and explicit app/host `VideoPlayerFactory`/`ImageFetcherFactory` protection across all 6 desktop/mobile hosts (syncing bridge `IVideoPlayerFactory` only when a generated plugin actually replaced the context factory).
  - **First-party fallbacks, diagnostics, templates & clean-consumer proof:** Migrated first-party portable fallbacks (`UseCamera`/`UseAudio`/`UseWebView`/`UseVideo`) and the `raviaplugin` template to `RegisterDefaultIfMissing`; shipped `diagnostics.getPlugins` RPC & MCP `get_plugins` (reporting registered, fallback-installed, manual, and skipped plugins); extended `dotnet new raviaplugin` with `--kind native-service|native-view|portable-control` (safe commented `TODO:` native-view guidance, verified against `InMemoryNativeViewAdapter` test-double leakage); compiled all 4 Web entrypoint modes + `WebDiagnosticsBridge` via Roslyn; proved clean-feed Release NativeAOT `CleanApp.MacOS` (`RaviaApp.Run` live smoke, `0 B` GC, `0` idle); updated Learn docs & compile-checked snippets.
- **Gates verified (`954060b5`):** `make fmt-check` (C#, `0` diffs), zero-warning `TreatWarningsAsErrors=true` builds (`Ravia.App` Release, `Ravia.Host.{iOS,Android}`, `Ravia.Learn.Snippets`, all test projects; max modified non-test file `992` LOC), full 7-project C# suite on pre-R6 baseline **`5,103/5,103`** PASS @ **`90.05%`** merged line coverage (`320,693/356,121` lines) + final R6 2-file delta (`L17`/`L18`) `54/54` PASS, Release NativeAOT `Ravia.Samples.M16` GPU (`26.49 ms`, `36.28 MiB` idle, `0` idle, **`0 B` GC/120f**) & CPU (`13.78 ms`, `0` idle, **`0 B` GC/24f**), `Ravia.Samples.M3b` GPU (`49.00 MiB` idle, `0` idle, **`0 B` GC/120f**), `make docs` (`2,145` Starlight pages, `0` warnings, `llms.txt`), `dotnet build-server shutdown && make clean-temp`.

### 2026-12-26 — Shipped Wave `9D` (`d2e3e6f`, `A9c ∥ B9d ∥ C9c` + `F4`) — Released `M9c.3`

- **Parallel lanes (`A9c ∥ B9d ∥ C9c`) planned, built, reviewed & integrated serially `A → B → C` (`d2e3e6f`, `0` Rust/C-ABI edits, `0` Lane F edits):** Locked state-outer/breakpoint-inner cascade across Native & Web; every lane passed `plan-critic`, `/implementation-readiness-check` (**GO**), dual-lens `fresh-context-review-loop`, `spec-auditor` (`met`), cross-lane `F4` integration (`Wave9DM16F4IntegrationTests`), showcase typography/glass polish, and 6-round `claude-opus-5-6` (high) cross-model review (**29** findings resolved across `M1`–`M10` & `L1`–`L19`; final verdict **clear**, 0 open):
  - **`A9c` (Lane A):** Pre-indexed `ImmutableStyleProvider` SoA target/class ranges & condition/breakpoint/feature bitmasks, WebGPU host styling + appearance coordination (with base palette restore & OS scheme refresh), 1,000-control style performance & switch-cost benchmarks, and `LaneAShowcasePage`.
  - **`B9d` (Lane B):** Unified state-outer/breakpoint-inner Web CSS cascade (`WebCssDesignSystemEmitter`, `WebCssStylesheetEmitter`), unconditional 4-layer composed `background-image`, atomic O(1) root switching (incl. `InvertColors` & explicit root `dir`), per-subtree RTL parity across Native & Web (incl. component `Class="dir-rtl"` / `md:dir-rtl` via `b.PushDirection` + `WebDirectionScope`, keeping `dir-auto` text-only), stylesheet declaration-order multi-class precedence (incl. wrapper `IStyleProvider` `(rank, attributeIndex)` tie-breaking), and `LaneBShowcasePage`.
  - **`C9c` (Lane C):** Published composite `@part`s for `Slider` (`track`/`fill`/`thumb`), `NumericField`, `DataGrid` (`header`/`row`/`cell` once-per-frame idle resolution, top/bottom uniform row border conversion with neutralized horizontal borders, cleared selection gradients), `TreeView` (`row`/`label`), `CustomKnob`, and `Acme/Meter`, plus `LaneCShowcasePage`.
- **Gates verified (`d2e3e6f`):** `make fmt-check` (C#, `0` diffs), clean `dotnet build RaviaUi.slnx --no-incremental -nr:false -p:TreatWarningsAsErrors=true` (`0` errors, `0` C# warnings), all modified non-test files `<= 971` LOC, **`4,951/4,951`** C# tests across all 7 projects with **`90.16%`** C# merged line coverage (`317,692/352,371` lines), Release NativeAOT `make aot-check` on `Ravia.Samples.M16` GPU (`29.42 ms` first frame, `0` idle, `37.02 MiB` idle, **`0 B` GC/120f**) & CPU (`15.18 ms`, `0` idle, **`0 B` GC/24f**), `make docs` (`2,133` Starlight pages, `0` warnings/errors); copied Wave 9D plans/reviews to `doc/plans/`, removed `.worktrees/lane-{a,b,c}` (unrelated worktrees untouched), `dotnet build-server shutdown && make clean-temp`.

### 2026-12-25 — Shipped Wave `9C` (`60dc35c`, `B9c ∥ C9b ∥ E9a` + `F3`) — Released Wave `9D`

- **Parallel lanes (`B9c ∥ C9b ∥ E9a`) planned, built, reviewed & integrated serially `B → C → E` (`60dc35c`, `0` Rust/C-ABI edits, `0` Lane F edits):** Every lane passed `plan-critic`, `/implementation-readiness-check` (**GO**), dual-lens `fresh-context-review-loop`, `spec-auditor` (`met`), cross-lane `F3` integration (`Wave9CM16F3IntegrationTests`), and 4 rounds of external code review (**22** findings resolved across `R1`–`R22`; final verdict **clear**):
  - **`B9c` (Lane B):** Lowered `StyleVariant`, `<StyleScope>`, `Unstyled`, and declared `@part`s through the sync contract, generated typed selectors for handwritten controls, reported `RAV098` for `disabled:` on built-in primitives, and expanded `LaneBShowcasePage`.
  - **`C9b` (Lane C):** Adopted `ControlRootStyleHelper` across all 55 concrete `Ravia.Controls` components with post-resolution safe-area insets (`NavigationDrawer`/`BottomSheet`), collapse overrides (`Dismissible`/`SwipeableRow`), real-pointer hover (`DataGrid`/`PagerView`/`SwipeableRow`/`Dismissible`), full-width `Chip` hit-target body padding, `RangeSlider` typography, deduplicated core `FrameBuilder.{ApplyStyleChannels,ApplyTypographyNodeExt}`, and `LaneCShowcasePage`.
  - **`E9a` (Lane E):** Shipped `EffectiveStyleInspector`, `diagnostics.inspectEffectiveStyle` RPC, lazy debug metadata, capability & shadow/border focus-ring safety parity, host + live-swapped palette resolution, zero-GC memoization-safe styled-root node + active condition tracking on `ComponentHost`, inner-part `OwnerStyleTargetName`/`StyledRootNodeIndex` navigation, and live-scheme `LaneEShowcasePage`.
- **Gates verified (`60dc35c`):** `dotnet format RaviaUi.slnx --no-restore --verify-no-changes` (`0` diffs), `git diff --check` clean, 140 modified/added non-test `.cs` files `<= 1,000` LOC, `2,653/2,653` C# tests (`TreatWarningsAsErrors=true`, `0` warnings: `Ravia.Compiler.Tests` `471/471`, `Ravia.Portable.Tests` `44/44`, `Ravia.Host.MacOS.Tests` `21/21`, `Ravia.LanguageServer.Tests` `84/84`, `Ravia.Web.Tests` `199/199` incl. isolated `1/1` pass, `Ravia.Tests` `1,834/1,834`), Release AOT builds (`0` warnings) + NativeAOT `Ravia.Samples.M16` GPU (`--smoke-check`, `--tab={b,c,e}`: `0` idle, `39.05–52.42 MiB`, `mean=2.061–2.916 ms`, **`0 B` GC/120f**) + CPU (`BuiltInCpu --tab=shared`: `0` idle, `mean=8.923 ms`, **`0 B` GC/24f**), `make docs` (`0` DocFX warnings, `2,130` Starlight pages); removed `.worktrees/lane-{b,c,e}` (unrelated worktrees untouched), `dotnet build-server shutdown && make clean-temp`.

## 8. Prompt for the next session

For the product roadmap, copy the first block. The [DX2 handoff](#build-improvement-after-dx13) is separate.

```text
You are continuing work on Ravia UI in this repository.

Start by reading, in this order:
1. AGENTS.md
2. doc/roadmap/progress.md (live status, snapshot, known issues)
3. doc/roadmap/roadmap.md (unified M0–M19 scope and done-when, v1.29)
4. doc/roadmap/milestones/m16.md (M16 Global Styling: everything is implemented, the open checks are in E9c and §6)
5. doc/benchmarks/m16.md (measured results and known gaps)
6. doc/roadmap/lanes/README.md (worktree protocol, §1.4 Live Parallel Wave Roadmap, and serial merge gate)

State: branch main, E9c (M16j) committed at 8e20e28d and pushed, followed by a roadmap commit. doc/build-improvement/** belongs to the separate build improvement track. make ci stopped at one allocation test that passes when repeated (M4cZeroGcAndTestIdTests). Merged C# coverage is 90.09%. AOT, packaging, verify-web, sample timing and phone checks were left open on purpose. Check git status --short, git log -n 5 --oneline, and git worktree list FIRST.

- Independent **Lane F (M10 Ravia.Three)** and any unrelated sibling worktrees (e.g., `.worktrees/lane-f`, `.worktrees/lane-dx1-0`, `.worktrees/claude-port`) may be active on separate tracks: NEVER touch unrelated worktrees, `native/target/three`, or `/tmp/ravia-lane-f-*`.
- Dedicated **Lane G (`Ravia.Host.Windows`)** and **Lane H (`Ravia.Host.Linux`)** are off-limits to Mac lanes.

Next task (confirm priority with me before starting):
- Option A (Recommended on Mac): WebGPU layout rework, https://github.com/ravia-ui/ravia/issues/17. Read the issue and its comment, then .local/webgpu-layout-followup/README.md (earlier work, comparison tool and reviews, local to this Mac). Plan it with plan-critique-loop before coding. When it is done, run the open E9c checks (make ci, make aot-check, make aot-check-mobile, make pack, make verify-nuget, make verify-web, make verify-web-parity, sample timing, phones), update doc/benchmarks/m16.md and close M16 to unlock M17.0.
- Option B (Dedicated Windows/Linux ARM64 machines): Start **`G-arm64`** (`doc/roadmap/lanes/lane-g-arm64-windows.md`) and/or **`H-arm64`** (`doc/roadmap/lanes/lane-h-arm64-linux.md`) independently off verified `M9.1` (`26b2c00`).

Rules:
- Follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, <= 1,000 LOC per non-test file, >= 90% C# & Rust coverage).
- Keep builds lean using `make clean-temp` after heavy gates and remove finished lane worktrees (`make worktree-remove`, never touching unrelated/Lane F worktrees).
- Use `gemini-4-neon-high` for `plan-critic`, fresh-context reviewers (Lens A & Lens B), and `spec-auditor` (or `cross-model-review` when requested).
- Before landing any completed worktrees onto `main`, stop and ask me first (another agent such as Lane F or DX1 may be landing on `main`).
- Never commit or push `main` without my explicit confirmation; use `Co-Authored-By: Gemini 4 Neon <noreply@google.com>` on commits when asked; use `session-handoff` when wrapping up — and always sync `doc/roadmap/lanes/README.md` (§1.4 Live Parallel Wave Roadmap) alongside `progress.md`, `roadmap.md`, and `milestones/m<N>.md`.
```

### Build improvement after DX1.3

```text
Coordinate DX2 in RaviaUi after DX1.3. Read AGENTS.md, the canonical architecture in doc/02-architecture-and-rendering.md and doc/build-improvement/{progress.md,lanes/README.md,dx2.plan.md,dx2-architecture.md,dx2.review.md,milestones/dx2.md,dx2-evidence.md}. Follow the W0–W7 schedule.

Check git status, git log -5, git worktree list and make help. DX1.3 is complete on main at 5d02e1f6 and blocks nothing. Read section 12 of doc/build-improvement/dx1-3.plan.md. Preserve unrelated work. Do not resume DX1.4–DX1.7.

Start W0 on the verified main base in a dedicated worktree. Complete DX2.0 by recording what landed, runner and coverage behavior, failures and owners. Then implement 1.0, inventory cases, fixtures, hidden builds, timings and coverage, and prove missing or duplicate results fail. Obtain independent review and run the current gates.

Prepare W1 assignments and reserve shared files. Only after W0 is verified and integrated on main, launch A for native rebuild tracking, B for routing foundations and C for Maps and fake MapLibre isolation in separate worktrees. D verifies independently. Serialize integration and performance measurements.

Record evidence, blockers and next steps. Keep current validation policy until W7. Do not commit, merge or push without my approval.
```
