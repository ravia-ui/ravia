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
| **Updated** | 2026-12-21 · **M15 Wave 8B (`53423a6`, `A8b ∥ B8b ∥ C8b`) shipped on `main` & pushed**; Wave 8A (`566789d`), `M15.0` (`ff28e74`); `0.1.0-alpha.5` (`38/38`) live on NuGet.org (`50605518818` ✅); **Wave 8C (`D8a ∥ E8a`)** next. |
| **Branch** | `main` |
| **Last commit** | `53423a6` (`feat(m15): land Wave 8B (A8b/B8b/C8b) scoped canvas, web adapters, and control pilots`, plus roadmap handoff sync; synced with `origin/main`) |
| **Uncommitted** | None (clean `main` working tree after handoff sync; `.worktrees/lane-{a,b,c}` removed; independent Lane F active in `.worktrees/lane-f`). |
| **Current milestone** | 🟡 [M15](milestones/m15.md) (`M15.0` ✅ `ff28e74` · **Wave 8A** ✅ `566789d` · **Wave 8B** ✅ `53423a6` · **Wave 8C `D8a ∥ E8a`** next) → serial `B8c` → `E8b` → [M9.0 and M9.1](milestones/m9.md#3-order-and-next-step) → [M9c reassessment](milestones/m9.md#m9c-reassessment) → [M16 with M9c windows](milestones/m16.md) → M17–M19. M6c.2b and M10 stay separate. |
| **Next step** | Branch **Wave 8C (`D8a ∥ E8a`)** from verified Wave 8B (`53423a6` + handoff sync). Until `E8b` closes, limit `M9` to read-only contract inventory and ARM64 machine preparation. |
| **Tests** | **Wave 8B (`53423a6`) verified on `main`:** all 3 lanes passed `plan-critic`, dual-lens `fresh-context-review-loop`, & `spec-auditor` (`met`) on `Gemini Neon (High)`, plus 2-round external code review (all findings & gaps resolved, clean); `make fmt-check` (`0` diffs); strict C# `TreatWarningsAsErrors=true` (`0` C# compiler/analyzer/AOT warnings); `ravia_native` clippy (`0` warnings, `0` Rust/ABI changes, `native/target/three` untouched); C# merged line coverage **`90.20%`** (`267,682/296,778`, min `90%`) with **`3,595/3,595` C# tests verified passing**: `Ravia.Tests` `1,455/1,455`, `Ravia.Compiler.Tests` `358/358`, `Ravia.Web.Tests` `188/188` (incl. cross-lane `Wave8BM15IntegrationTests` HTML + WebGPU @ `0 B` GC), `Ravia.LanguageServer.Tests` `67/67`, `Ravia.Three.Tests` `1,527/1,527`; `Ravia.Samples.M15` Release NativeAOT `--warmup-shader-cache` & `--smoke-check` PASS (`16.17 ms` swapchain init, `23.32 ms` first frame, `1` draw call / `259` instances, `0` idle frames, `36.81 / 39.67 MiB`, `mean=1.478 ms`, `p95=2.831 ms`, `0 B` GC/120f); `M14` GPU + CPU & `M0` PASS; `make docs` PASS (`2,022` Starlight pages, `0` DocFX warnings). |
| **Quality gate** | `make ci` (plus `make aot-check` and `make docs` on AOT/API/doc changes) |

## 2. Milestones

| Milestone | Status |
|---|---|
| Design documentation (`doc/01`–`doc/05`, `doc/roadmap/`) | [Roadmap v1.22](roadmap.md) · planning through M19. Implementation status is tracked per milestone below. |
| **M0** Walking skeleton | ✅ Done (`b6674ec`; [plan](../plans/m0-walking-skeleton.plan.md)) |
| **M1** Roslyn `.razor` compiler & reactive core | ✅ Done (`febfc1d`; [M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) |
| **M2** Core controls, macOS bridge, bare mobile hosts & `.ravia` LSP | ✅ Done (`3c159f5`, `f63de74`, `5c178e4`, `3799010`, `202abdc`; [M2a](../plans/m2a-core-controls.plan.md), [M2a2](../plans/m2a2-images-and-ime.plan.md), [M2b](../plans/m2b.plan.md), [M2c](../plans/m2c.plan.md), [LSP/Rider](../plans/ravia-lsp-rider.plan.md)) |
| **M3** `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments | ✅ Done — [details](milestones/m3.md) (`M3a` `1a21701`/`9fb86fb` ✅, `M3b` `6597ec8` ✅, `M3b.2` `0e20134` ✅) |
| **M4** Blazor app DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries | ✅ Done — [details](milestones/m4.md) (`c562a8a`, `314a474`, `847c48e`, `e501168`, `de4d8f4`, `2a861d7`, `751d045`, `83d5b2b`, `5eaad46`, `65034ba`) |
| **M5** Studio canvas, variable fonts, 2D `<Canvas>`, gestures, `Ravia.Maps` & `Ravia.A2Ui` | ✅ Done — [details](milestones/m5.md) (`43480e7`, `7210ca5`, `6048b90`, `d809e8b`, `f0073e9`, `77527cc`, `d4a9a78`, `71291e6`, `9ff4a88`, `bf1c75b`) |
| **M6** Extensible `Ravia.Bridge`, Native Swift/Kotlin/Rust Plugins, `pt_app` rewrite & `M6d` control/IME stabilization | 🟡 In progress — [details](milestones/m6.md) (`M6a.1`–`M6c.2a`, `0.1.0-alpha.2`, `0.1.0-alpha.3` [`a48fe2a`], `0.1.0-alpha.4` [`f160fcb`, `31/31`], **`0.1.0-alpha.5`** [`e6a30bf`/`9c239d7`, `38/38` live on NuGet.org, run `50605518818` ✅], & `M6d` shipped; `M6c.2b` in progress in `pt-app/dotnet/`) |
| **M7** Global Typography (`A1`/`A2`), CLDR `l10n` (`B1`), `@typeparam` Generics (`B2`), Multi-Window (`D2`) & Phase-2 Web (`B3`) | ✅ Complete — **`A1` (`M7a.1`), `B1` (`M7b.1`), Pre-Wave-2 ABI (`089f2b7`), Wave 2A (`A2` + `B2`, `0d57232`), `D2` (`M7c` Multi-Window, `f8df7ea`), and `B3` (`M7d` Phase-2 Web `Ravia.Web` + `Ravia.WebGpu` + `M7d.Web.Browser`, Wave 3A)** all shipped on `main` ([parallel roadmap](flutter-parity-parallel-roadmap.md) & [`lanes/`](lanes/README.md)) |
| **M8** Controls v2, Sliver Scroll, Vector `<Canvas>`/Lottie, Audio/Camera/Commercial Bridges & `ravia` CLI | ✅ Complete — **Wave 2B (`f8df7ea`)**, **Wave 3A (`7a4ac5b`)**, **Wave 3B.1 (`a7289eb`)**, **Wave 3B.2 (`a7f9c4b`)**, **Wave 3B.3 (`fbe8df2`)**, and **Wave 4A (`D3c`, `e4d1340`)** all shipped on `main` ([lanes roadmap](lanes/README.md#14-live-parallel-wave-roadmap-lanes-ae)) |
| **M9** [Platform isolation, plugins and desktop hosts](milestones/m9.md) | ⬜ [Schedule](lanes/README.md#m9-integration-windows) · [Designs](design/README.md#m9). E8b → M9.0 → M9.1A ∥ M9.1D ∥ M9.1E → serial M9.1. Start [G-arm64](lanes/lane-g-arm64-windows.md) and [H-arm64](lanes/lane-h-arm64-linux.md) independently. [G-x64](lanes/lane-g-x64-windows.md) and [H-x64](lanes/lane-h-x64-linux.md) await hardware. Record the [M9c decision](milestones/m9.md#m9c-reassessment) before M16.0. M9d waits for G5 and H4 across all four RIDs plus M9c.3. |
| **M10** `Ravia.Three` three.js-compatible 3D *(Separate Track — independent Lane F)* | 🟡 In progress — [details](milestones/m10.md) · [architecture](ravia-three-3d-roadmap.md) · [Lane F playbook](lanes/lane-f-3d-three.md) (`F0a` `48e150d`, `F0b` `0802f95`, `F1a` `75f028d`, `F1b-1` `f1a96a5`, `F1b-2` `214323b`, `F1c` `5b31c9d`, `F2a` `47f9919`, `F2b` `b2be307`, `F2c` `7f0e547`, `F2d` `f528821`; excluded from `Lanes A–E` wave budgets) |
| **M11** Expo-Grade App, Router & Native Plugin DX (`Lanes A–E`) | ✅ Complete — [details](milestones/m11.md) · [parallel roadmap](flutter-parity-parallel-roadmap.md) (**`M11a.1` `B4` `fbe8df2`, `M11b` `E4a` `e4d1340`, `M11d` `A4` `e4d1340`, `M11a.2` `C4` `23cd3cb`, `M11c` `D4a` `23cd3cb`, `M11e.1` `B5` `23cd3cb`, `M11e.2` `D4b` `c38e345`, `M11f` `E4b` `c38e345`, `M11g` `D4c` `c722866` — all 7 slices shipped on `main`**) |
| **M12** Production Web (`Ravia.Web` + `Ravia.WebGpu` Parity, CLI, Packaging & Live Browser E2E, `Lanes A–E`) | ✅ Complete — [details](milestones/m12.md) · [waves](lanes/README.md#14-live-parallel-wave-roadmap-lanes-ae) (**Wave 5A** `0d05e70` ✅, **Wave 5B** `c10d1e7` ✅, **Wave 5C** `6a49625` ✅, **Wave 5D Slice 4a `M12p`** `faf830e` ✅, & **Wave 5D Slice 4b `E5b`** `8e0ac7d` ✅ — all 11 slices shipped on `main`) |
| **M13** Advanced GPU Visual Effects, Liquid Glass, Procedural Shaders (`Ravia.Fx`), 2.5D SDF Lighting & System Materials (`Lanes A–E`) | ✅ Complete — [details](milestones/m13.md) · [waves](lanes/README.md#14-live-parallel-wave-roadmap-lanes-ae) (**Pre-Wave-6 Sync** `7941f0e` ✅, **Wave 6A** `A6a` ∥ `B7a` ∥ `D6a` `b136d45` ✅, & **Wave 6B** `A6b` ∥ `C6a` ∥ `E6a` `6295d39` ✅ — all 7 slices shipped on `main`; `0` `ElementNode` ABI growth, `0 B` GC, `0.0%` idle CPU) |
| **M14** [Software rendering fallback](milestones/m14.md) | ✅ Complete — **`M14.0` (`45272dd`), Wave 7A (`76f4716`), Wave 7B (`a465da8`), and serial `E7b` close-out (`e674db6`) shipped on `main`** ([`SW3` report](../benchmarks/m14-sw3-report.md)). Headless and macOS complete; Windows/Linux in separate `M9` track. |
| **M15** [Component-aware rendering and RaviaComponent](milestones/m15.md) | 🟡 In progress — **`M15.0`** (`ff28e74`) ✅ · **Wave 8A (`566789d`)** ✅ · **Wave 8B (`53423a6`)** ✅ · Wave 8C (`D8a ∥ E8a`) next → B8c → E8b |
| **M16** [Global styling and runtime appearance](milestones/m16.md) | ⬜ After M9.1 and reassessment · 9A → M9c.1 ∥ M9c.2 → 9B → 9C → 9D → M9c.3 → 9E → E9c · [Wave 9 design](m16-global-styling.plan.md) · Design System Playground |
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

- [x] **Wave 8B (`53423a6`, `A8b ∥ B8b ∥ C8b`):** Landed `FrameBuilder.CanvasScope{,.Vector}.cs` + atomic `DrawPolyline` + `scoped in Style` + `State`/`StableKey` + non-friend `CanvasBudget` M16 Probe #5 & `InteractionController.HandleWindowResignKey` `isRepeat: true` synthetic-release distinction (`A8b`), `RaviaWebHost` single live `FrameBuilder` + `RenderOwned` Tier-3 fallback + normal-vs-exceptional `CloseScratchRoot` + upfront `ValidateFragmentOwnerMounted` (`B8b`), incremental `Slider` & `NumericField` pilots + M16 Probe #4 + low-level call inventory (`C8b`), updated `samples/Ravia.Samples.M15/Lane{A,B,C}/`, and cross-lane `Wave8BM15IntegrationTests.cs` (`RaviaWebHost` + `RaviaWebGpuHost` @ `0 B` GC).
- [ ] **Next** — Launch **Wave 8C (`D8a ∥ E8a`)** in isolated worktrees branched from verified Wave 8B (`53423a6` + handoff sync): `D8a` (`Ravia.Camera.Web` adapter + multi-window/headless/desktop/iOS/Android host & device checks, exclusive device access, `T6`), `E8a` (`Ravia.Testing`, diagnostics, Release benchmarks against §5 `sync-baseline`, and Learn snippets, `T7`/`T8`), then integrate serially `D → E` on `main`.

## 5. Known issues and open points

Issues that affect day-to-day work now. Cross-milestone items deferred to `M5`–`M7` and public release live in [`known-issues-later.md`](known-issues-later.md).

| Item | Notes |
|---|---|
| NativeAOT memory limits (`make aot-check`) | M0 and M1 use the default idle and active limits of `45 MiB`. The idle limit increased from `35 MiB` on 2026-12-12. M2a keeps the `45 MiB` idle target and uses smoke limits of `50 MiB` idle and `60 MiB` active for interactive controls. The GPU swapchain-init gate was likewise raised from `30 ms` to `50 ms` (`M1` read `35.17 ms` at load `72`; `~14 ms` when quiet). Per-sample idle/active overrides: `M2a2` `86`/`91`, `M3a` `62`/`70`, `M3b` `62`/`70`, `M4b` `70`/`72 MiB` (bumped +2 MiB in `6295d39` for `Ravia.Fx` + `/fx-gallery` + `/light-lab`; warm `M4b` reads `61.83/64.47 MiB`). Profile with `footprint -p` / `vmmap -summary` if quiet `M0` rises above `~36 MiB`. |
| Mobile `.NET` SDK paths in JetBrains Rider (`RaviaUi.slnx`) | `Ravia.Host.iOS`, `Ravia.Host.Android`, `Ravia.Bridge.MauiEssentials`, and `Ravia.Samples.M2c.{iOS,Android}` build directly in `RaviaUi.slnx` (`net11.0-ios` Xcode `27.2`, `net11.0-android` API `37.0`). In Rider, ensure *Settings → Build, Execution, Deployment → Android* points to `~/Library/Android/sdk` and *Apple Platforms* points to `/Applications/Xcode-27.2.0.app`. |
| Wave 3B Part 2 & 3 native artifacts & owed checks | In-repo builds now auto-build both Apple Swift `.xcframework`s (`tools/Ravia.AppleNativeBuild.targets`, opt out `-p:RaviaSkipAppleNativeBuild=true`) and Android Kotlin `.aar`s (`tools/Ravia.AndroidNativeBuild.targets`, opt out `-p:RaviaSkipAndroidNativeBuild=true`) across `Camera`/`Audio`/`WebView`/`Billing`/`PushNotifications`. Owed manual macOS WebView + device camera/audio/billing/push checks and pre-existing Android issues: [`known-issues-later.md`](known-issues-later.md#wave-3b-part-2-follow-ups-c3b--d3a-2026-12-13). |
| NuGet `Ravia` / `Ravia.*` name reservation | `0.1.0-alpha.1`–`0.1.0-alpha.5` (`38/38` live on NuGet.org via run `50605518818` ✅; Learn Docs deployed via `50543589410` ✅) are published. Still request official `Ravia.` ID prefix reservation on NuGet.org (`doc/05` §2). |

## 6. Working locally

Standard commands from the repository root (`make help` lists every target):

- `make ci` — full gate (`fmt-check`, `lint`, `coverage` ≥ 90% C# & Rust, `0 B` GC checks)
- `make test-ide` — Rider Gradle JUnit tests + VS Code extension dual-tsconfig typecheck & `node:test` suite
- `make aot-check` — Release `PublishAot=true` verification (`13/13` samples incl. `M14` GPU + CPU; auto-cleans `aot-publish/` unless `KEEP_AOT_PUBLISH=1`)
- `make check-software-optout` — verifies `-p:RaviaEnableSoftwareRenderer=false` (`0` `software::` symbols, exact exit `1` + `UnsupportedMode`, GPU smoke PASS, and binary size deltas)
- `make clean-temp` — reclaims disposable build/test/AOT/mobile/docs/packaging temp directories (`TestResults`, `aot-publish*`, NativeAOT `osx-arm64` intermediates, `llvm-cov-target`, `no-software`, mobile Rust targets, `M6b/rust/target`, `learn/{_site,api}`, `artifacts/*`) while preserving incremental `native/target/{debug,release,three}`
- `make disk-usage` — reports top workspace, `native/target/*`, and `/tmp/ravia-*` disk consumers
- `make docs` — DocFX metadata + Astro Starlight + compile-checked `learn/snippets/`
- `make pack` — build multi-RID Release `ravia_native` (`osx-arm64`, `ios` `.xcframework`, `android-arm64`) + pack & audit all 38 default NuGet packages (including `Ravia.Fx` and the 6 `Ravia.Web*` packages; opt-in `--include-camera` / `--include-audio` / `--include-webview` / `--include-billing` / `--include-push` / `--include-three` native packs) into `artifacts/nuget/`
- `make verify-nuget` — isolated pure local-feed E2E check (`dotnet new ravia` with `0 B` `Ravia.Fx` bloat check, isolated `FxApp` `ravia add fx` NativeAOT publish, `--split`, `--web`, `--split --web`, `ravialib`, `raviaplugin`, `Ravia.Cli` global + cold local tool, Release NativeAOT, `ravia package web`, transitive macOS rpath/Android APK/2-hop iOS `.xcframework`, `osx-x64` fail-fast)
- `make verify-web` — live Playwright Chromium E2E suite (Suite A: 9-tab `Ravia.Samples.M7d.Web.Browser` HTML + WebGPU + `0 B` GC + `0` idle RAFs + `beforeunload` leave-guard; Suite B: scaffolded `dotnet new ravia --web --web-renderer both` + `ravia package web --pwa --host-preset all --coop-coep` with `_headers`, `crossOriginIsolated`, active SW, SPA fallback, and modal/routing checks)
- `make verify-web-parity [SCENARIO=<name>]` — on-demand `M12p`/`M13` HTML ↔ WebGPU parity suite (Tier-1 `WebGpuFlexLayout` ↔ `taffy` differential tests + Tier-2 live Chromium side-by-side 7-group catalog incl. `visual-fx-glass-light`, with PNG captures in `artifacts/web-parity/`, `0 B` live Mono WASM GC, `0` idle RAFs, `0` flow-sibling overlaps)
- `make check-rust-mobile` — cross-check `native/ravia_native` & `samples/Ravia.Samples.M6b/rust` for iOS, iOS Simulator, and Android
- `make install-rust-tools` — install pinned `uniffi-bindgen-cs` (`v0.12.1+v0.32.2`) for `<RaviaRustCrate>` builds
- `tools/verify-pt-engine-ffi.sh` — opt-in NativeAOT + iOS `.xcframework` + Android `arm64-v8a` smoke check against local `pt-engine`

## 7. Session log

### 2026-12-21 — Shipped M15 Wave 8B (`53423a6`, `A8b ∥ B8b ∥ C8b`) — Ready for Wave 8C

- **Parallel lanes (`A8b ∥ B8b ∥ C8b`) built, reviewed & landed serially `A → B → C` (`53423a6`):** Each lane passed `plan-critique-loop` (`plan-critic` on `gemini-4-neon-high`), `/implementation-readiness-check` (**GO**), dual-lens `fresh-context-review-loop`, `spec-auditor` (`met`), and 2-round external code review (all P2/P3 findings & coverage gaps resolved, Round 2 clean) with `0` Rust/ABI changes and `0` Lane F edits:
  - **`M15d / A8b` (Lane A):** Made `CanvasDrawContext.DrawPolyline` reject atomically before point mutation; expanded `FrameBuilder.CanvasScope{,.Vector}.cs` + `FrameBuilderState.M5b1.cs` onto `InteractionPresets.FromMode`, `scoped in Style`, `State`/`StableKey`, and full 1:1 guarded vector/clip/transform/gradient/path/text forwarding; marked `InteractionController.HandleWindowResignKey` synthetic `PointerUp` with `isRepeat: true` so drag controls keep genuine release coordinates without focus-loss zero-jumps; shipped `LaneACanvasMarkerControl` + 2-column `LaneAShowcasePage`, `LaneAM15CanvasScopeTests` (`1×`/`2×` CPU↔GPU `SW3` parity, focus-loss & suppression regressions), and non-friend `LaneAM15NonFriendCanvasTests` (M16 Probe #5).
  - **`M15b.2 / B8b` (Lane B):** Removed split by-value `FrameBuilder` copy in `RaviaWebHost.cs`; added `RenderRootFallback`, normal-vs-exceptional `CloseScratchRoot(bool unwindingException)` (explicitly rejecting leaked `CanvasScope`s on normal return while leaving thrown exceptions unmasked), `_scratchFrameBuilder.RenderOwned` Tier-3 fallback (`0` direct `.Render(` calls in `src/Ravia.Web/`), and upfront `ValidateFragmentOwnerMounted`; shipped `LaneBShowcasePage` updates, compiled `.ravia` `LaneBM15WebParentFixture`, and `LaneBM15WebAdaptersTests` (`0 B` GC).
  - **`M15c.2 / C8b` (Lane C):** Incrementally ported `Slider` and `NumericField` pilots (separated structural/visual defaults, `GetInteraction`, `SimpleEventSlot -> OnEvent`, mid-drag `Disabled`/`PushSuppressInteraction`/`HandleWindowResignKey` cleanup, legacy slot compatibility, remaining low-level calls documented in `lane-c-controls-richtext-scroll.md`), updated `LaneCShowcasePage`, and added compiled `.ravia` Probe #4 + `LaneCM15ControlPilotsTests` (`0 B` GC).
  - **Cross-lane integration (`Wave8BM15IntegrationTests.cs`):** Verified expanded `CanvasScope` and ported `Slider`/`NumericField` (incl. WebGPU stepper/text input) across both `RaviaWebHost` and `RaviaWebGpuHost` at `0 B` steady-state GC.
- **Gates verified (`53423a6`):** `make fmt-check` (`0` diffs), strict `RaviaUi.slnx` lint build (`0` errors, `0` C# warnings), `ravia_native` clippy (`0` warnings, `native/target/three` untouched), C# merged line coverage **`90.20%`** (`267,682/296,778`, **`3,595/3,595`** C# tests verified passing), `Ravia.Samples.M15` Release NativeAOT (`16.17 ms` swapchain init, `23.32 ms` first frame, `36.81 / 39.67 MiB`, `mean=1.478 ms`, `p95=2.831 ms`, `0` idle frames, `0 B` GC/120f), `M14` GPU + CPU & `M0` PASS, `make docs` (`2,022` Starlight pages, `0` DocFX warnings), all touched non-test files `<= 972` LOC, `.worktrees/lane-{a,b,c}` removed, and `dotnet build-server shutdown && make clean-temp`.

### 2026-12-21 — Shipped M15 Wave 8A (`566789d`, `A8a ∥ B8a ∥ C8a`) — Ready for Wave 8B

- **Parallel lanes (`A8a ∥ B8a ∥ C8a`) built, reviewed & landed serially `A → B → C` (`566789d`):** Each lane passed `plan-critique-loop` (`plan-critic` on `gemini-4-neon-high`), `/implementation-readiness-check` (**GO**), dual-lens `fresh-context-review-loop` (`clear`/`clear` on `Gemini Neon (High)`), `spec-auditor` (`met`), and 2-round external code review (`7/7` resolved, Round 3 clean) with `0` Rust/ABI changes and `0` Lane F edits:
  - **`M15a / A8a` (Lane A):** Wired `ComponentHost.Memoization.cs` (`RenderRoot`/`RenderChild` via `RenderOwned` + upfront `EnsureActive()`) and `RenderFragment.cs` (`EnterFragmentOwnerScope` live `ComponentHost.IsMounted` check + owner-scope restore on plain & generic thunks while preserving standalone hostless rendering), added `LaneAM15OwnershipAndFragmentsTests.cs`, populated `LaneAShowcasePage.cs`, and upgraded `M15SyncSmokeVerifier` (`OwnerId == rootId`), `LaneCW1TextAndErrorBoundaryTests`, and `PreWave8M15SyncTests`.
  - **`M15b.1 / B8a` (Lane B):** Extracted `RazorCodeEmitter.Dispatch.cs` (`93` LOC; `MaxGeneratedEventSlot = 65534` / `RAV003`, `SimpleEventSlot` forwarding to `base.DispatchEvent`), added full cross-assembly `ComponentMetadataTable` identity (`AssemblyName`, `CurrentAssemblyName`, `IsExternAliasOnly`, `IsSymbolAccessibleWithin`, multi-arity collapse, `isCrossAssemblyAmbiguous` propagated to `RazorCodeEmitter.Fragments.cs` as `RAV003`, and `IsExternAliasOnly` filtered in LSP `CompletionHandler.cs`), fixed `ImageCompilerTests.cs`, added `LaneBM15CompilerSlotsAndParityTests.cs` + LSP regression test, and populated `LaneBShowcasePage.ravia{,.cs}`.
  - **`M15c.1 / C8a` (Lane C):** Implemented `FrameBuilder.Interaction.cs` (`InteractionState`, `readonly GetInteraction`, `InteractionPresets` + `FromMode` for `A8b` reuse, 2 zero-GC `Button` overloads with `ArenaInterpolatedStringHandler.MatchesCursor` ping-pong generation validation + neutral palette + `ViewportInfo`-backed `isTouch` + pre-`OpenButton` overflow guards, and `DuplicateTargetDiagnostic`/`DuplicateTargetDiagnostics.TryFind` with `DisplayNone`-subtree exclusion & `baseNodeIndex` partial-slice overload), added `LaneCM15InteractionAndButtonsTests.cs`, and populated `LaneCShowcasePage.cs`.
  - **Cross-lane integration (`Wave8AM15IntegrationTests.cs`):** Verified generated `.ravia` parent + handwritten `HandwrittenCard` + plain & repeated `RenderFragment<T>` + mixed generated & `SimpleEventSlot` event routing at `0 B` steady-state GC.
- **Gates verified (`566789d`):** `make fmt-check` (`0` diffs), `ravia_native` clippy (`0` warnings, `native/target/three` untouched), strict C# `--no-incremental -p:TreatWarningsAsErrors=true` (`0` C# warnings), Rust `ravia_native` `llvm-cov` **`90.71%`** (`228/228`), C# merged line coverage **`90.17%`** (`266,819/295,895`, **`3,564/3,564`** C# tests verified passing), `Ravia.Samples.M15` Release NativeAOT (`14.02 ms` swapchain init, `20.32 ms` first frame, `1` draw call / `259` instances, `0` idle frames, `36.53 / 39.33 MiB`, `p95=2.842 ms`, `0 B` GC/120f), `M0`/`M1`/`M4b`/`M14` CPU PASS, `make docs` (`2,022` Starlight pages, `0` DocFX warnings), all touched non-test files `<= 992` LOC, `.worktrees/lane-{a,b,c}` removed, and `dotnet build-server shutdown && make clean-temp`.

### 2026-12-21 — Completed `M15.0` Serial Pre-Wave Sync (`ff28e74`) — Ready for Wave 8A

- **Planned, built & hardened (`Path A + Defaults`, `ff28e74`):** Passed `plan-critique-loop` (`plan-critic` on `gemini-4-neon-high`), `/implementation-readiness-check` (**GO**), 4-round dual-lens `fresh-context-review-loop` (Lens A `clear`, Lens B `clear`), `spec-auditor` (`met`), and 4-round external static audit (`9/9` findings resolved: `0 P0 · 0 P1 · 0 P2 · 0 P3`) with `0` Rust/ABI changes and `0` Lane F edits:
  - **Shared ownership & simple-event plumbing (`src/Ravia/`):** Landed `RenderOwner`, `FrameBuilderState._owner`, `FrameBuilder.OwnerId`, `RenderOwnerScope` (`EnterOwnerScope`), `RenderOwned`, `RequireOwner`/`ResolveKey`/`RequireOwnerAndResolveKey`, frozen `MaxGeneratedEventSlot = 65534` & `SimpleEventSlot = 65535` (`sizeof(ElementNode) == 256`), and `RaviaComponent.OnEvent(in UiEvent)` routed once from base `DispatchEvent` — preserving the existing 2-arg `Render(scoped ref FrameBuilder b, ComponentId selfId)` until serial `B8c`.
  - **Public `CanvasBudget`, guarded `CanvasScope`, & exclusivity hardening:** Shipped `InteractionMode`, `CanvasBudget`, `FrameBuilder.RemainingCanvasBudget`, `CanvasDrawContext.IsOpen`/`RemainingBudget`, minimal core `[UnscopedRef] FrameBuilder.Canvas` + `CanvasScope` (`FillRect`, `scoped ReadOnlySpan<byte>` & interpolated `DrawText`, `Dispose`), arena-mirrored scope/handler sequence tokens (blocking copied builders, retained raw `CanvasDrawContext`s, cross-arena reassignment, ping-pong & scoped-to-raw stale handlers, competing/copied handlers via `TryBeginWrite()`, and pre-open `HasFreeNodeExtSlot` exhaustion), and `ErrorBoundary` checkpoint restore.
  - **Showcase, M16 probes & Release `sync-baseline`:** Pre-wired non-friend NativeAOT `samples/Ravia.Samples.M15/` (`Shared` + isolated `LaneA..E`, registered in `RaviaUi.slnx`, `Makefile` `AOT_PROJECTS` `14/14`, and `Ravia.Tests.csproj`), froze all 5 M16 compatibility probes (including two same-named `Shared.Ui.Badge` assemblies `Acme.Ui`/`Contoso.Ui`, independent `PlacementMarker` cascading value, and Probe #3 cache-invalidation seams in `ComponentHost.Memoization.cs`), and recorded Render/slot inventory + Release `sync-baseline` timings (`0 B` GC) in [`milestones/m15.md`](milestones/m15.md) §5.
- **Gates verified (`ff28e74`):** `make fmt-check` (`0` diffs), strict C# `--no-incremental -p:TreatWarningsAsErrors=true` (`0` C# warnings), `ravia_native` clippy (`0` warnings), Rust `llvm-cov` `90.94%`, C# merged coverage **`90.12%`** (`265,668/294,784`), `PreWave8M15`+Canvas `38/38` & `M15NonFriendExternalConsumerTests` `4/4` (`0 B` GC), `Ravia.Web.Tests` `178/178`, `Ravia.Samples.M15` NativeAOT (`0 B` GC, `0` idle frames, `p95=1.419–2.513 ms`), `make docs` (`2,018` pages, `0` warnings), and `dotnet build-server shutdown && make clean-temp`.

### 2026-12-20 — Extended the roadmap through M19

- Added [M15 compatibility proofs](milestones/m15.md#m16-compatibility-gate), four design and review pairs, and [Waves 9–12](lanes/README.md#waves-912-ownership). Keep M15.0 first. No product implementation or release work completed.

### 2026-12-19 — Scheduled M15 after the alpha.5 tag

- Added the [design](m15-component-authoring.plan.md), [review](m15-component-authoring.review.md), [steps](milestones/m15.md) and A–E assignments. Documentation only. All implementation checks remain open.

## 8. Prompt for the next session

Copy everything inside the block into a new chat in this repository.

```text
You are continuing work on Ravia UI in this repository.

Start by reading, in this order:
1. AGENTS.md
2. doc/roadmap/progress.md (live status, snapshot, known issues)
3. doc/roadmap/roadmap.md (unified M0–M19 scope and done-when, v1.22)
4. doc/roadmap/milestones/m15.md (M15 Component-Aware Rendering & RaviaComponent Authoring — read §5 frozen M15.0 + Wave 8A + Wave 8B contracts and Wave 8C handoffs)
5. doc/roadmap/m15-component-authoring.plan.md and doc/roadmap/m15-component-authoring.review.md
6. doc/roadmap/design/m15/{component-authoring,razor-and-fragments}.md
7. doc/roadmap/lanes/README.md (Wave 8 ownership, serial merge gate, verification coverage)

State: branch main, M15.0 (ff28e74), Wave 8A (566789d), and Wave 8B (53423a6 + handoff sync) are committed on main and pushed to origin/main (clean main working tree; .worktrees/lane-{a,b,c} removed). M0–M5, M6a–M6d, M7–M8, M11–M14, M15.0, Wave 8A, and Wave 8B are COMPLETE on main, and `0.1.0-alpha.5` (38/38 packages) is LIVE on NuGet.org. Existing 2-arg `Render(scoped ref FrameBuilder b, ComponentId selfId)` is preserved until serial `B8c`.

Check git status --short, git log -n 5 --oneline, and git worktree list FIRST:
- Independent **Lane F (M10 Ravia.Three)** runs autonomously on a separate model track (currently active in `.worktrees/lane-f` and landing onto `main` independently): NEVER touch Lane F worktrees, `native/target/three`, `/tmp/ravia-lane-f-*`, or revert/stage/commit `Ravia.Three*`/`M10` files.

Next task (confirm priority with me before starting):
- Option A (Recommended): Start **M15 Wave 8C (`D8a ∥ E8a`)** in two isolated worktrees branched from verified Wave 8B (`53423a6` + handoff sync), following `plan-critique-loop` (`plan-critic` on `gemini-4-neon-high`) + `implementation-readiness-check` (**GO**) per lane before coding, and serial `D → E` merge gate on `main` (STOP and ask before touching root `main` working tree):
  - **`M15e / D8a` (Lane D):** `Ravia.Camera.Web` adapter (`WebCameraAdapterRegistry.cs`, closing `F3`) and host/device checks — verify multi-window, headless, desktop, iOS, and Android (reuse an existing emulator per AGENTS.md; D has exclusive device access; `T6`), and update `samples/Ravia.Samples.M15/LaneD/`.
  - **`M15f.1 / E8a` (Lane E):** `Ravia.Testing`, diagnostics, Release benchmarks against §5 `sync-baseline`, and draft Learn snippets (`learn/snippets/Ravia.Learn.Snippets/M15Components.cs`) — verify inspection and driver identity, measure before/after in isolation (`T7`, `T8`), and update `samples/Ravia.Samples.M15/LaneE/`.
- Option B: Continue independent `M6c.2b` (`pt_app` rewrite in `~/work/perfecttimeline/code/rust/pt-app/dotnet/`) or read-only `M9` ARM64 machine prep (`lane-g-arm64-windows.md`, `lane-h-arm64-linux.md`).

Rules:
- Follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, <= 1,000 LOC per non-test file, >= 90% C# & Rust coverage).
- Keep builds lean using `make clean-temp` after heavy gates and remove finished lane worktrees (`make worktree-remove`, never touching Lane F).
- Use `gemini-4-neon-high` for `plan-critic`, fresh-context reviewers (Lens A & Lens B), and `spec-auditor`.
- Preserve the existing 2-arg `Render` signature across Wave 8C (cut over atomically only in serial `B8c`).
- If using isolated worktrees, **STOP and ask me whether it is safe to merge/move worktree changes onto `main`** before touching the root `main` working tree — Lane F may be landing onto `main` at the same time.
- Never commit or push `main` without my explicit confirmation; use `Co-Authored-By: Gemini 4 Neon <noreply@google.com>` on commits when asked; use `session-handoff` when wrapping up.
```
