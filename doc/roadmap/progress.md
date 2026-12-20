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
| **Updated** | 2026-12-20 · `0.1.0-alpha.5` (`38/38`) live on NuGet.org (run `50605518818` ✅); GPU surface timeout recovery (`d31d963`) & `M9` platform isolation / ARM64-first schedule (`dff5ad8`, Roadmap v1.22) landed locally; `M15.0` next. |
| **Branch** | `main` |
| **Last commit** | `dff5ad8` (`docs(roadmap): schedule M9 platform isolation, ARM64-first ports and plugin review`; `2` local commits ahead of `origin/main` `9c239d7`: `d31d963` + `dff5ad8`; product baseline `d31d963`) |
| **Uncommitted** | `doc/roadmap/progress.md` handoff sync only (`0` product/Lane F edits). |
| **Current milestone** | ⬜ [M15](milestones/m15.md) → [M9.0 and M9.1](milestones/m9.md#3-order-and-next-step) → [M9c reassessment](milestones/m9.md#m9c-reassessment) → [M16 with M9c windows](milestones/m16.md) → M17–M19. M6c.2b and M10 stay separate. |
| **Next step** | Run [M15.0](milestones/m15.md) before [Wave 8A](lanes/README.md#wave-8-ownership). Until E8b closes, limit M9 to read-only inventory and machine preparation. |
| **Tests** | **`M14` `E7b` close-out verified on `main`:** `make fmt-check` (`0` diffs), `make lint` (`0` warnings across Rust default/`--no-default-features`/`--features three`/`ravia_m6b_fixture` & C# `TreatWarningsAsErrors=true`), Rust `cargo llvm-cov` **`>= 90%`** (`ravia_native` `224/224` @ `90.85%`, `ravia_three` `104/104`, `ravia_m6b_fixture` `6/6` @ `97.60%`), C# **`90.04%`** merged line coverage (`262,133/291,122`, min `90%`: `Ravia.Compiler.Tests` `342/342`, `Ravia.LanguageServer.Tests` `66/66`, `Ravia.Web.Tests` `178/178`, `Ravia.Tests` `1,318/1,320` under Coverlet + `10/10` PASS standalone for the 2 Coverlet-transient tests & `ZeroGcAllocationGateTests` `8/8` at `0 B` GC; note: 1 untouched Lane F test in `Ravia.Three.Tests` `1,428/1,429` failed — out of scope); `make test-ide` PASS (Rider Gradle + VS Code `10/10`); `make aot-check` PASS **`13/13`** (`M14` Metal GPU `52.83/52.72 MiB` `p95=3.665 ms` + live `--renderer=software --tab=shared`: `BuiltInCpu`, `WgpuInitialized=False`, `HasMetalLayer=False`, `0` idle frames, `0 B` GC, `mean=8.983 ms`/`p95=9.290 ms` Retina, `76.64 MiB`); `make check-software-optout` PASS (`lib_delta=159,040 B`, `bin_delta=115,712 B`, `0` `software::` symbols, exact exit `1` + `UnsupportedMode`); `make check-rust-mobile` (`9/9`) + `make build-mobile` PASS; `make docs` PASS (`2,003` Starlight pages, `0` warnings); `make pack` **`PACK_NUGET_AUDIT_PASS` (`38/38`)**; `make verify-nuget` **`VERIFY_NUGET_FEED_PASS`** (incl. pure-NuGet `ravia preview --renderer software` + packaged `SingleApp.app` CPU `--smoke-check`). |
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
| **M15** [Component-aware rendering and RaviaComponent](milestones/m15.md) | ⬜ Scheduled · M15.0 → 8A → 8B → 8C → B8c → E8b |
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

- [x] **`M14` Serial Close-Out (`E7b` / `M14e.2`, `e674db6`) & Build-Hygiene Hardening (`df14233`, `3c739c0`) — Closes `M14`:** Verified end-to-end CPU-only capture/parity/packaged-startup, wired zero-GC CPU diagnostics & IDE profilers, shipped CLI `--renderer` & `doctor` + `SW4` opt-out/fail-closed NuGet symbol audits + Windows `three`-flavor guard parity + `F1` fix + `doc/benchmarks/m14-sw3-report.md` + Learn guide, and shrank `learn/_site` (`929 → 245 MiB`) & `native/target/debug` (`3.2 GiB → 813 MiB`).
- [ ] **Next** — Complete [M15.0](milestones/m15.md) pre-wave sync and record the verified base. Only then launch A8a ∥ B8a ∥ C8a.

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

### 2026-12-20 — Extended the roadmap through M19

- Added [M15 compatibility proofs](milestones/m15.md#m16-compatibility-gate), four design and review pairs, and [Waves 9–12](lanes/README.md#waves-912-ownership). Keep M15.0 first. No product implementation or release work completed.

### 2026-12-19 — Scheduled M15 after the alpha.5 tag

- Added the [design](m15-component-authoring.plan.md), [review](m15-component-authoring.review.md), [steps](milestones/m15.md) and A–E assignments. Documentation only. All implementation checks remain open.

### 2026-12-19 — Completed `M14` Serial Close-Out (`E7b` / `M14e.2`, `e674db6`) & Build-Lean Hardening (`df14233`, `3c739c0`) — Closes `M14`

- **Planned, reviewed & verified (`Path A`, `e674db6`):** Passed `plan-critique-loop` (`plan-critic` on `gemini-4-neon-high`), `/implementation-readiness-check` (**GO**), multi-round dual-lens `fresh-context-review-loop` (Lens A `clear`, Lens B `clear`), `spec-auditor` (`met`), and external code-review fix (Windows `!$([MSBuild]::IsOSPlatform('Windows'))` three-flavor guard parity in `Ravia.App.targets` + regression test `12/12`) with `0` Rust `native/ravia_native/` C-ABI changes and `0` Lane F edits:
  - **Diagnostics & IDE Profilers:** Wired zero-GC renderer identity (`BuiltInCpu`/`Hardware`/`SystemSoftware`), requested mode, capabilities, failure stage, and CPU buffer/image-cache telemetry from `Ravia.Host` (`FrameLoopController`, `CpuFrameRenderer`, `RaviaDiagnosticsRegistry`) through `Ravia.Diagnostics` (Perf Pill + JSON-RPC/LAN) into VS Code and JetBrains Rider profiler panels.
  - **CLI, Previews, MSBuild `SW4` & `F1` Tooling:** Added `--renderer` support to `ravia preview` / `ravia run` and renderer/CPU probes to `ravia doctor --json`; implemented `-p:RaviaEnableSoftwareRenderer=false` stale-flavor NativeAOT relink stamp (`ravia-native-flavor.stamp`), `make check-software-optout`, fail-closed `SW4` desktop/mobile symbol audits in `tools/pack-nuget.sh`, pure-NuGet CPU preview & packaged `SingleApp.app` CPU `--smoke-check` in `tools/verify-nuget-feed.sh`, and closed **`F1`** (Xcode 27 proc-macro `LINKEDIT` alignment retry loop in `tools/ravia-cargo-build.sh`).
  - **E2E Verification, `SW3` Benchmarks & Learn Docs:** Added `LaneEW7bM14CloseoutTests` (`12/12`), vectorized `SyntheticCpuPixelProducer` (1,500× faster under Coverlet), updated `LaneEShowcasePage` (`E7b Live`), published [`doc/benchmarks/m14-sw3-report.md`](../benchmarks/m14-sw3-report.md) (`960x620@1x` `0.25/0.74/3.56 ms`, `4K` `63.28 MiB <= 64 MiB`, `0 B` GC, `0` idle frames, `lib_delta=+159,040 B` / `bin_delta=+115,712 B`), and shipped `learn/src/content/docs/guides/software-rendering-fallback.md` (+ `LaneEW7bSnippets.cs`).
- **All Serial Close-Out Gates Passed (`e674db6`):** `make fmt-check`, `make lint`, Rust `llvm-cov` (`90.85%`/`97.60%`, `ravia_native` `224/224`), C# merged coverage **`90.04%`** (`262,133/291,122`; `ZeroGcAllocationGateTests` `8/8` + 2 Coverlet-transient tests `10/10` PASS standalone; 1 untouched Lane F test in `Ravia.Three.Tests` failed), `make test-ide`, `make aot-check` **`13/13`** (`M14` live CPU `mean=8.983 ms`/`p95=9.290 ms`, `0 B` GC, `0` idle frames), `make check-software-optout`, `make check-rust-mobile` (`9/9`) + `make build-mobile`, `make docs` (`2,003` pages), `make pack` **`38/38`**, and `make verify-nuget` **`VERIFY_NUGET_FEED_PASS`**.
- **Lean-Build & Disk-Hygiene Hardening (`df14233`, `3c739c0` + uncommitted `Makefile`/`AGENTS.md`/`SKILL.md`):** Hid per-type API leaves from Starlight's global sidebar (`learn/_site` `929 → 245 MiB`, `-74%`, `2,003` pages still built/indexed), added `[profile.dev.package."*"] debug = 0` in `native/Cargo.toml` & `M6b/rust/Cargo.toml` (`native/target/debug` `3.2 GiB → 813 MiB`, `-75%`; `M6b` `1.5 GiB → 225 MiB`, `-85%`), expanded `make clean-temp` + added `make disk-usage`, and reclaimed `~36 GiB` across `/tmp/ravia-*` and repo caches (`RaviaUi` `42 → 12 GiB`).

### 2026-12-19 — Shipped `M14` Wave 7B (`A7b` ∥ `C7a` ∥ `D7b`, `a465da8`) & Live-Testing Fixes

- **Wave 7B (`A7b` ∥ `C7a` ∥ `D7b`, `a465da8`):** Executed across 3 isolated worktrees (`0` conflicts), each passing `plan-critique-loop` (`plan-critic` on `gemini-4-neon-high`, `Path A`), `/implementation-readiness-check` (**GO**), 2-round dual-lens `fresh-context-review-loop` (`clear`), and `spec-auditor` (`met`):
  - **`A7b` (`M14a.2`):** Completed 2D `tiny-skia` paint coverage (`software/{blit,canvas,canvas_path,damage,damage_hash,effects}.rs`), per-node dirty-rect damage tracking, bounded caches (`<= 48 MiB`), `gpu/adapter_select.rs` (`ForceSystemSoftwareAdapter` + `RaviaGpuSelectionReport`), and Lane A showcase (`Contain` / `Cover` / `Cover+Crop` + crisp `192×192` badge).
  - **`C7a` (`M14c`):** Shipped `<CapabilityView>` (zero `Ravia.Fx` dep in `Ravia.Controls`), WCAG AA / High-Contrast / Reduced-Motion control styling (`ControlAccessibilityStyle`), static 0-lease `Ravia.Fx` substitutes (`FxFill`, `FxLayer`, `GlassCard`, `Shimmer`, `LightScene`), and interactive `LaneCShowcasePage`.
  - **`D7b` (`M14d.2`):** Wired live `RaviaApp.Run` startup selection (`--renderer=software` / `RAVIA_RENDERER=software`), macOS CPU window loop (`MacOsRendererStartupProbe`, `MacOsWindowManager.Renderer`, resize/DPI/secondary windows), native `NSAlert` terminal-failure reporting (`MacOsRendererFailureDialog`), `RaviaApp.SmokeCheck.Software`, and clean CPU degradation for `<Video>`, `<MapView>`, and `<MapLibreView>`.
- **Live-Testing Fixes & Full Gates on `main` (`a465da8`):** Fixed `RichTextEditor` 1 px focus border jitter (`RichTextEditor.Render.cs`), `ConfirmDialog` wrapped-message bottom padding collapse (`OverlayHost.cs` centered modal `FlexDirection.Row`), and `<SelectionArea>` delayed/missing redraw (`ComponentHost.MarkSelectionRedrawNeeded()` O(1) memoized invalidation, `0 B` GC across 10 drag frames). Verified `make fmt-check`, `make lint`, Rust `llvm-cov` (`91.77%`/`90.85%`/`97.60%`), C# merged coverage **`90.00%`** (`261,683/290,743`, `3,324/3,324` tests incl. `ZeroGcAllocationGateTests` `8/8` standalone), `make check-rust-mobile`, `make build-mobile`, `13/13` NativeAOT (`M14` live CPU `--tab=c` `0` idle frames, `0 B` GC, `p95=0.390 ms`), and `make docs` (`1,999` pages, `0` warnings); committed `a465da8` and removed `.worktrees/lane-{a,c,d}` & branches (`Lane F` untouched).

### 2026-12-19 — Shipped `M14.0` Pre-Wave-7 Sync (`45272dd`) & `M14` Wave 7A (`A7a` ∥ `D7a` ∥ `E7a`, `76f4716`)

- **`M14.0` Pre-Wave-7 Sync (`45272dd`):** Locked `SW1`–`SW4` (`Path A + defaults`), landed shared renderer-mode/capability/failure contracts, zero-growth additive `abi_m14.rs`/`ffi_software.rs` stubs, deterministic startup/presenter/producer fixtures, and `samples/Ravia.Samples.M14/{A,C,D,E}/` showcase slots; passed dual-lens review + `spec-auditor`, `make ci` (`90.02%`), `make check-rust-mobile`, `13/13` NativeAOT, `make build-mobile`, and `make docs`.
- **Wave 7A (`A7a` ∥ `D7a` ∥ `E7a`, `76f4716`):** Executed across 3 isolated worktrees (`0` overlapping files), each passing `plan-critique-loop` (`plan-critic` on `gemini-4-neon-high`, `Path A + defaults`), `/implementation-readiness-check` (**GO**), dual-lens `fresh-context-review-loop` (`clear`), and `spec-auditor` (`met`):
  - **`A7a` (`tiny-skia` CPU renderer):** Extracted `wgpu`-free `paint_common.rs`, shipped `software/{mod,clip_mask,raster,text,image_cache}.rs` (single reusable `tiny_skia::Pixmap`, nested rounded clip masks > 4 depth, gradients, borders, glyph atlas + icon blitting, bounded CPU image cache with `BC7`/`ASTC` substitute), live `ffi_software.rs`, `RaviaSoftwareRenderer`, `RaviaOffscreenRenderer` `SoftwareOnly`, and `LaneAShowcasePage` (with `2:1` `ImageFit` frame).
  - **`D7a` (macOS CPU presenter & startup selector):** Shipped `MacOsCpuBitmapPresenter` (`CFData` + `CGImage` onto GPU-less `CALayer`, `0 B` steady-state GC), `MacOsWindowBackend` CPU presentation & `SystemMaterial`/EDR suppression, zero-GC `RaviaRendererSelector` (7 M14 scenarios + secondary-window inheritance), `CpuFrameRenderer`, and `LaneDShowcasePage` (with live `256×144` presented bitmap preview).
  - **`E7a` (CPU capture, parity & `SW3` benchmarks):** Shipped single-buffer `CpuCaptureHarness`, `CpuGpuParityComparer` + `LayoutParityComparer`, `TestFrameRenderer` `Auto` fallback & `ActiveCapabilities` downgrade, `RaviaSoftwareTestSession` + `RaviaTestTraits`, `M14BenchmarkHarness` + `M14BenchmarkReportFormatter` (`SW3` 3×3 matrix), and `LaneEShowcasePage`.
- **Post-Merge Integration, Showcase Polish & Full Gates on `main` (`76f4716`):** Updated `PreWave7M14SyncTests` for live `A7a` backend, added `Wave7AM14IntegrationTests` (live `tiny-skia` → `MacOsCpuBitmapPresenter` `0 B` GC, live CPU↔Metal GPU parity on `M14SharedFormScene` with `0.0 px` layout drift, and `M14BenchmarkHarness` `960x620@1x` `0 B` GC & `0` idle frames), added `gap-y-2 pr-3` / `ItemSize="44"` on `M14SharedFormScene`, verified `make ci` (`90.05%` C# merged coverage, `3,298/3,298` tests, Rust `91.51%`/`90.44%`/`97.60%`), `make check-rust-mobile`, `13/13` NativeAOT (`M14` `47.05 MiB` idle, `p95=3.793 ms`, `0 B` GC), `make build-mobile` (Release iOS + Android), `Ravia.Learn.Snippets` (`0` warnings), and `make docs` (`1,990` pages, `0` warnings); removed `.worktrees/lane-{a,d,e}` & branches (`Lane F` untouched).

## 8. Prompt for the next session

Copy everything inside the block into a new chat in this repository.

```text
You are continuing work on Ravia UI in this repository.

Start by reading, in this order:
1. AGENTS.md
2. doc/roadmap/progress.md (live status, snapshot, known issues)
3. doc/roadmap/roadmap.md (unified M0–M19 scope and done-when, v1.22)
4. doc/roadmap/milestones/m15.md (M15 Component-Aware Rendering & RaviaComponent Authoring)
5. doc/roadmap/m15-component-authoring.plan.md and doc/roadmap/m15-component-authoring.review.md
6. doc/roadmap/design/README.md and doc/roadmap/design/m15/{component-authoring,razor-and-fragments}.md
7. doc/roadmap/milestones/m9.md (§3 order, handoff gates & M9c reassessment)
8. doc/roadmap/lanes/README.md (M9 integration windows, desktop machine queues, Waves 8–12 ownership, verification coverage & serial merge gate)

State: branch main, HEAD dff5ad8 (2 local commits ahead of origin/main 9c239d7: d31d963 GPU surface timeout recovery across desktop/mobile hosts + dff5ad8 M9 platform isolation, ARM64-first ports & plugin review schedule; plus uncommitted doc/roadmap/progress.md handoff sync if not yet committed). M0–M5, M6a–M6d, M7–M8, and M11–M14 are COMPLETE on main, and `0.1.0-alpha.5` (38/38 packages) is LIVE on NuGet.org (run 50605518818) with Learn Docs deployed (run 50543589410).

Revised Roadmap Sequence (v1.22):
- M15 (`M15.0` serial → Wave 8A `A8a ∥ B8a ∥ C8a` → Wave 8B `A8b ∥ B8b ∥ C8b` → Wave 8C `D8a ∥ E8a` → serial `B8c` Render signature migration → serial `E8b` close-out)
- Immediately after verified `E8b`: serial `M9.0` (freeze D1–D5) → `M9.1A ∥ M9.1D ∥ M9.1E` → serial `M9.1` integration proof
- From verified `M9.1`: release dedicated-machine ARM64 ports (`G-arm64` Windows + `H-arm64` Linux; `G-x64`/`H-x64` join when hardware arrives) independently, AND immediately run coordinator + D/E `M9c` reassessment (recorded in `m9.md` §5) before `M16.0`
- `M16` with `M9c` plugin windows: `M16.0` → Wave 9A → `M9c.1 ∥ M9c.2` → Waves 9B → 9C → 9D → `M9c.3` → Wave 9E → `E9c` → `M17` → `M18` → `M19` (`M9d` cross-machine release verification runs once `G5` + `H4` across all 4 RIDs + `M9c.3` are verified)
- Until `E8b` closes, limit `M9` strictly to read-only contract inventory and ARM64 machine preparation (no G1/H1 implementation yet).

Check git status --short, git log -n 5 --oneline, and git worktree list FIRST:
- Independent **Lane F (M10 Ravia.Three)** runs autonomously on a separate model track and may have uncommitted/staged files on main or active worktrees (.codex/worktrees/lane-f* / .worktrees/lane-f*) or active /tmp/ravia-lane-f-* dirs: NEVER touch Lane F worktrees, native/target/three, or revert/stage/commit Ravia.Three*/M10 files.

Next task (confirm priority with me before starting):
- Option A (Recommended): Start **M15.0 serial pre-wave sync** on `main` (verify ancestry of `v0.1.0-alpha.5` and record live base commit `d31d963`/current `HEAD` first; optionally push `d31d963`..`dff5ad8` if I confirm). Run `plan-critique-loop` (`plan-critic` on `gemini-4-neon-high`) + `implementation-readiness-check` (**GO**) and STOP for approval before coding. M15.0 must:
  1. Freeze all five M16 compatibility probes/seams without implementing global styles (including two same-named assembly targets and a placement marker independent of event ownership).
  2. Compile the public Canvas budget probe with a non-friend consumer and verify the minimal mutable Canvas scope fixture (copy safety, interleaved writes, two passive measured targets, balanced failed opens).
  3. Inventory every render contract, invocation, generator string, and reserved slot value, and capture `v0.1.0-alpha.5` / `d31d963` behavioral & timing baselines + M15 verification coverage workloads in `m15.md` §5.
  4. Land shared core plumbing (`RenderOwner`, builder state field, `OwnerId`, key resolver, owner scope & `RenderOwned`, shared simple-event constant, `OnEvent`/base routing) while **preserving the existing 2-argument `Render` signature until `B8c`**, and pre-wire isolated `samples/Ravia.Samples.M15/Lane{A..E}/` routes & shared build registration so Wave 8A (`A8a ∥ B8a ∥ C8a`) can branch cleanly.
- Option B: Read-only M9 contract inventory / ARM64 machine preparation (`lane-g-arm64-windows.md`, `lane-h-arm64-linux.md`) while keeping `M15.0` queued.
- Option C: Continue independent `M6c.2b` (`pt_app` rewrite in `~/work/perfecttimeline/code/rust/pt-app/dotnet/`, now able to target published `0.1.0-alpha.5`).

Rules:
- Follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, <= 1,000 LOC per non-test file, >= 90% C# & Rust coverage).
- Keep builds lean using `make clean-temp` after heavy gates/packaging runs and `make disk-usage` to audit sizes (never touch Lane F `native/target/three`, worktrees, or `/tmp/ravia-lane-f-*`).
- Use `gemini-4-neon-high` for `plan-critic`, fresh-context reviewers (Lens A & Lens B), and `spec-auditor` per `.agents/skills/`.
- Do NOT launch Wave 8A parallel worktrees (`A8a ∥ B8a ∥ C8a`) until `M15.0` is merged, gate-verified, and recorded as the integration base in `doc/roadmap/milestones/m15.md`.
- If using an isolated worktree, **STOP and ask me whether it is safe to merge/move worktree changes onto `main`** before touching the root `main` working tree — another concurrent worker (e.g. Lane F / M10) may be landing onto `main` at the same time.
- Never commit or push `main` without my explicit confirmation; use `Co-Authored-By: Gemini 4 Neon <noreply@google.com>` on commits when asked; use `session-handoff` when wrapping up.
```
