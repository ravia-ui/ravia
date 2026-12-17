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
| **Updated** | 2026-12-17 (Shipped **`M12` Production Web Wave 5D Slice 4a — `M12p` (`P5a`)** on-demand HTML ↔ WebGPU parity suite [`make verify-web-parity`] + Tier-1 `WebGpuFlexLayout` ↔ `taffy` differential checks + 6-group live Chromium scenario catalog + Mono WASM `0 B` steady-state GC zero-boxing hardening + `ravia-webgpu-raster.js` split, `faf830e`) |
| **Branch** | `main` |
| **Last commit** | `faf830e` (`feat(m12): ship Wave 5D Slice 4a M12p on-demand HTML <-> WebGPU parity suite & Mono WASM 0 B GC hardening`) |
| **Uncommitted** | None (Wave 5D Slice 4a `M12p` & this `session-handoff` doc sync committed on `main`; `.worktrees/lane-p` removed; independent Lane F worktrees untouched). |
| **Current milestone** | **M12 🟡 In progress** (**Wave 5A ✅ `0d05e70`, Wave 5B ✅ `c10d1e7`, Wave 5C ✅ `6a49625`, & Wave 5D Slice 4a `M12p` ✅ `faf830e` shipped** on `main`; final M12 slice: **Wave 5D Slice 4b `E5b`** Browser E2E `make verify-web`, NuGet `31 → 37` & Web Learn Guides; queued after `M12`: `M13` → `M14`); also active: **`M6c.2b`** (`pt_app` rewrite) & independent `Lane F` (`M10` `Ravia.Three`). |
| **Next step** | Complete **`M12` Wave 5D Slice 4b — `E5b` (`M12e.2`)**: Playwright Chromium E2E (`make verify-web` reusing `tools/web-e2e/`), NuGet expansion `31 → 37` packages (`Ravia.Web`, `Ravia.WebGpu`, `Ravia.Video.Web`, `Ravia.MapLibre.Web`, `Ravia.Audio.Web`, `Ravia.Camera.Web`) in `tools/pack-nuget.sh`, `publish-nuget.yml`, and `verify-nuget-feed.sh`, and production Web Learn guides (`deploying-web.md` & updated `web-and-webgpu.mdx`) — locking fork `W6` in [`milestones/m12.md`](milestones/m12.md). |
| **Tests** | **`M12` Wave 5D Slice 4a (`M12p`) verified on `main` (`faf830e`):** `make ci` PASS (`make fmt-check` `0` diffs; `make lint` `0` code warnings/errors; Rust `cargo llvm-cov` all `≥ 90%`; C# **`3,138/3,138`** [`1,172` Ravia.Tests + `1,429` Three + `315` Compiler + `64` LSP + `158` Web] @ **`90.22%`** merged line coverage [`245,553/272,167`, min `90%`]); `make aot-check` PASS across all 12 `PublishAot=true` samples (`M0` `37.64/40.45 MiB`, `M4b` `64.81/67.52 MiB`, `0 B` GC); `make docs` PASS (`0` DocFX warnings, `1,871` Starlight pages across 44 namespaces); `make verify-web-parity` **`WEB_PARITY_PASS`** (Tier 1 `28/28` differential tests + Tier 2 `9/9` live Chromium HTML ↔ WebGPU runs, `htmlGC=0B, gpuGC=0B`, `0` console errors, `0` idle RAFs, `0` flow-sibling overlaps). |
| **Quality gate** | `make ci` (plus `make aot-check` and `make docs` on AOT/API/doc changes) |

## 2. Milestones

| Milestone | Status |
|---|---|
| Design documentation (`doc/01`–`doc/05`, `doc/roadmap/`) | ✅ Done (unified roadmap v1.11 2026-12-06; detailed trackers through `M6` grounded against `pt_app`, `Spotgide-Blazor` & `gastro-support`; `M7` outlined) |
| **M0** Walking skeleton | ✅ Done (`b6674ec`; [plan](../plans/m0-walking-skeleton.plan.md)) |
| **M1** Roslyn `.razor` compiler & reactive core | ✅ Done (`febfc1d`; [M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) |
| **M2** Core controls, macOS bridge, bare mobile hosts & `.ravia` LSP | ✅ Done (`3c159f5`, `f63de74`, `5c178e4`, `3799010`, `202abdc`; [M2a](../plans/m2a-core-controls.plan.md), [M2a2](../plans/m2a2-images-and-ime.plan.md), [M2b](../plans/m2b.plan.md), [M2c](../plans/m2c.plan.md), [LSP/Rider](../plans/ravia-lsp-rider.plan.md)) |
| **M3** `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments | ✅ Done — [details](milestones/m3.md) (`M3a` `1a21701`/`9fb86fb` ✅, `M3b` `6597ec8` ✅, `M3b.2` `0e20134` ✅) |
| **M4** Blazor app DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries | ✅ Done — [details](milestones/m4.md) (`c562a8a`, `314a474`, `847c48e`, `e501168`, `de4d8f4`, `2a861d7`, `751d045`, `83d5b2b`, `5eaad46`, `65034ba`) |
| **M5** Studio canvas, variable fonts, 2D `<Canvas>`, gestures, `Ravia.Maps` & `Ravia.A2Ui` | ✅ Done — [details](milestones/m5.md) (`43480e7`, `7210ca5`, `6048b90`, `d809e8b`, `f0073e9`, `77527cc`, `d4a9a78`, `71291e6`, `9ff4a88`, `bf1c75b`) |
| **M6** Extensible `Ravia.Bridge`, Native Swift/Kotlin/Rust Plugins, `pt_app` rewrite & `M6d` control/IME stabilization | 🟡 In progress — [details](milestones/m6.md) (`M6a.1`–`M6c.2a`, `0.1.0-alpha.2`, `0.1.0-alpha.3` [`a48fe2a`/`b8a5fca`], and **`0.1.0-alpha.4`** [`f160fcb` / `v0.1.0-alpha.4`, `31/31` packed & verified, publish run `49330664097` in progress] shipped; `M6d` shipped; `M6c.2b` in progress in `pt-app/dotnet/`) |
| **M7** Global Typography (`A1`/`A2`), CLDR `l10n` (`B1`), `@typeparam` Generics (`B2`), Multi-Window (`D2`) & Phase-2 Web (`B3`) | ✅ Complete — **`A1` (`M7a.1`), `B1` (`M7b.1`), Pre-Wave-2 ABI (`089f2b7`), Wave 2A (`A2` + `B2`, `0d57232`), `D2` (`M7c` Multi-Window, `f8df7ea`), and `B3` (`M7d` Phase-2 Web `Ravia.Web` + `Ravia.WebGpu` + `M7d.Web.Browser`, Wave 3A)** all shipped on `main` ([parallel roadmap](flutter-parity-parallel-roadmap.md) & [`lanes/`](lanes/README.md)) |
| **M8** Controls v2, Sliver Scroll, Vector `<Canvas>`/Lottie, Audio/Camera/Commercial Bridges & `ravia` CLI | ✅ Complete — **Wave 2B (`f8df7ea`)**, **Wave 3A (`7a4ac5b`)**, **Wave 3B.1 (`a7289eb`)**, **Wave 3B.2 (`a7f9c4b`)**, **Wave 3B.3 (`fbe8df2`)**, and **Wave 4A (`D3c`, `e4d1340`)** all shipped on `main` ([lanes roadmap](lanes/README.md#14-live-parallel-wave-roadmap-lanes-ae)) |
| **M9** Windows & Linux desktop hosts *(Separate Track — dedicated machines)* | ⬜ Separate track — clone on dedicated Windows & Linux machines (`M9a` Win32+D3D12/WARP, `M9b` Wayland/X11+Vulkan/Lavapipe, both with M14 CPU presentation); decoupled from `Lanes A–E` |
| **M10** `Ravia.Three` three.js-compatible 3D *(Separate Track — independent Lane F)* | 🟡 In progress — [details](milestones/m10.md) · [architecture](ravia-three-3d-roadmap.md) · [Lane F playbook](lanes/lane-f-3d-three.md) (`F0a` `48e150d`, `F0b` `0802f95`, `F1a` `75f028d`, `F1b-1` `f1a96a5`, `F1b-2` `214323b`, `F1c` `5b31c9d`, `F2a` `47f9919`, `F2b` `b2be307`, `F2c` `7f0e547`, `F2d` `f528821`; excluded from `Lanes A–E` wave budgets) |
| **M11** Expo-Grade App, Router & Native Plugin DX (`Lanes A–E`) | ✅ Complete — [details](milestones/m11.md) · [parallel roadmap](flutter-parity-parallel-roadmap.md) (**`M11a.1` `B4` `fbe8df2`, `M11b` `E4a` `e4d1340`, `M11d` `A4` `e4d1340`, `M11a.2` `C4` `23cd3cb`, `M11c` `D4a` `23cd3cb`, `M11e.1` `B5` `23cd3cb`, `M11e.2` `D4b` `c38e345`, `M11f` `E4b` `c38e345`, `M11g` `D4c` `c722866` — all 7 slices shipped on `main`**) |
| **M12** Production Web (`Ravia.Web` + `Ravia.WebGpu` Parity, CLI, Packaging & Live Browser E2E, `Lanes A–E`) | 🟡 In progress — [details](milestones/m12.md) · [waves](lanes/README.md#14-live-parallel-wave-roadmap-lanes-ae) (**Wave 5A** `0d05e70` ✅, **Wave 5B** `c10d1e7` ✅, **Wave 5C** `6a49625` ✅, & **Wave 5D Slice 4a `M12p`** `faf830e` ✅ shipped → **Wave 5D Slice 4b `E5b`**; 100% buildable & browser-testable locally on macOS) |
| **M13** Advanced GPU Visual Effects, Liquid Glass, Procedural Shaders (`Ravia.Fx`), 2.5D SDF Lighting & System Materials (`Lanes A–E`) | ⬜ Queued after `M12` (before `M9`) — [details](milestones/m13.md) · [waves](lanes/README.md#14-live-parallel-wave-roadmap-lanes-ae) (`Pre-Wave-6 Sync` → **Wave 6A** `A6a` ∥ `B7a` ∥ `D6a` → **Wave 6B** `A6b` ∥ `C6a` ∥ `E6a`; `0` `ElementNode` ABI growth, `0 B` GC, `0.0%` idle CPU) |
| **M14** [Software rendering fallback](milestones/m14.md) | ⬜ Queued after M13 — [Wave 7A](lanes/README.md) A7a ∥ D7a ∥ E7a → prototype measurements → Wave 7B A7b ∥ C7a ∥ D7b → E7b serial verification. Headless and macOS first, Windows/Linux in M9. |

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

- [x] **`M12` Production Web Wave 5D Slice 4a (`M12p` / `P5a`) shipped on `main` (`faf830e`):** Shipped on-demand `make verify-web-parity [SCENARIO=<name>]` (Tier-1 `28/28` headless `WebGpuFlexLayout` ↔ `taffy` differential checks + Tier-2 `9/9` live Chromium Metal WebGPU ↔ Semantic HTML runs across 6 scenario groups), eliminated Mono WASM `gsharedvt` boxing across core/Web/WebGPU/A2UI hot paths (`htmlGC=0B, gpuGC=0B` live in browser), split `ravia-webgpu.js` (`802` LOC) + `ravia-webgpu-raster.js` (`225` LOC), and added `<Image>`/`<SvgImage>` `AriaLabel` parity.
- [ ] **Next:** Complete **`M12` Production Web Wave 5D Slice 4b — `E5b` (`M12e.2`)** (Playwright Chromium E2E `make verify-web` reusing `tools/web-e2e/`, NuGet expansion `31 → 37` packages including `Ravia.Web`, `Ravia.WebGpu`, `Ravia.Video.Web`, `Ravia.MapLibre.Web`, `Ravia.Audio.Web`, `Ravia.Camera.Web`, and production Web Learn guides — [`milestones/m12.md`](milestones/m12.md)), locking fork `W6` to close `M12`, and/or continue **`M6c.2b`** (`pt_app` rewrite on `0.1.0-alpha.4`). (`M13` and `M14` are queued after `M12`; `M9` Windows/Linux is a separate dedicated-machine track; `M10` Lane F runs independently.)

## 5. Known issues and open points

Issues that affect day-to-day work now. Cross-milestone items deferred to `M5`–`M7` and public release live in [`known-issues-later.md`](known-issues-later.md).

| Item | Notes |
|---|---|
| `M0`–`M2a` default NativeAOT idle `phys_footprint` gate (`make aot-check`) | Raised from `35 MiB` to `45 MiB` (`2026-12-12`). The idle reading on macOS depends on machine load, not code: the same `M0` built at `a2f7fcb` (passed at `33.95 MiB` on `2026-12-11`), `04ebe4c` and `M10.0` all read `~35` or `~41 MiB` with load averages of `60`–`85` from parallel worktree builds. Active Retina gate stays `45 MiB`. The GPU swapchain-init gate was likewise raised from `30 ms` to `50 ms` (`M1` read `35.17 ms` at load `72`; `~14 ms` when quiet). Per-sample idle/active overrides got the same `+6 MiB`: `M2a2` `86`/`91`, `M3a` `62`/`70`, `M3b` `62`/`70`, `M4b` `68`/`70 MiB` (`M3b` read `56.47 MiB` vs `56` at load `70`). Profile with `footprint -p` / `vmmap -summary` if the quiet-machine reading rises above `~36 MiB`. |
| Mobile `.NET` SDK paths in JetBrains Rider (`RaviaUi.slnx`) | `Ravia.Host.iOS`, `Ravia.Host.Android`, `Ravia.Bridge.MauiEssentials`, and `Ravia.Samples.M2c.{iOS,Android}` build directly in `RaviaUi.slnx` (`net11.0-ios` Xcode `27.2`, `net11.0-android` API `37.0`). In Rider, ensure *Settings → Build, Execution, Deployment → Android* points to `~/Library/Android/sdk` and *Apple Platforms* points to `/Applications/Xcode-27.2.0.app`. |
| Wave 3B Part 2 & 3 native artifacts & owed checks | In-repo builds now auto-build both Apple Swift `.xcframework`s (`tools/Ravia.AppleNativeBuild.targets`, opt out `-p:RaviaSkipAppleNativeBuild=true`) and Android Kotlin `.aar`s (`tools/Ravia.AndroidNativeBuild.targets`, opt out `-p:RaviaSkipAndroidNativeBuild=true`) across `Camera`/`Audio`/`WebView`/`Billing`/`PushNotifications`. Owed manual macOS WebView + device camera/audio/billing/push checks and pre-existing Android issues: [`known-issues-later.md`](known-issues-later.md#wave-3b-part-2-follow-ups-c3b--d3a-2026-12-13). |
| NuGet `Ravia` / `Ravia.*` name reservation | `0.1.0-alpha.1` (`b5db0ff`), `0.1.0-alpha.2` (`7af5f44`), and `0.1.0-alpha.3` (`a48fe2a`) are live on NuGet.org; `0.1.0-alpha.4` (`f160fcb` / `v0.1.0-alpha.4`, `31/31` packages) publish workflow run `49330664097` is in progress; still request official `Ravia.` ID prefix reservation on NuGet.org (`doc/05` §2). |

## 6. Working locally

Standard commands from the repository root (`make help` lists every target):

- `make ci` — full gate (`fmt-check`, `lint`, `coverage` ≥ 90% C# & Rust, `0 B` GC checks)
- `make test-ide` — Rider Gradle JUnit tests + VS Code extension dual-tsconfig typecheck & `node:test` suite
- `make aot-check` — Release `PublishAot=true` verification
- `make docs` — DocFX metadata + Astro Starlight + compile-checked `learn/snippets/`
- `make pack` — build multi-RID Release `ravia_native` (`osx-arm64`, `ios` `.xcframework`, `android-arm64`) + pack & audit all 31 NuGet packages (default suite; opt-in `--include-camera` / `--include-audio` / `--include-webview` / `--include-billing` / `--include-push` / `--include-three` native packs) into `artifacts/nuget/`
- `make verify-nuget` — isolated pure local-feed E2E check (`dotnet new ravia`, `--split`, `ravialib`, `raviaplugin`, `Ravia.Cli` global + cold local tool, Release NativeAOT, transitive macOS rpath/Android APK/2-hop iOS `.xcframework`, `osx-x64` fail-fast)
- `make verify-web-parity [SCENARIO=<name>]` — on-demand `M12p` HTML ↔ WebGPU parity suite (Tier-1 `WebGpuFlexLayout` ↔ `taffy` differential tests + Tier-2 live Chromium side-by-side 6-group catalog with PNG captures in `artifacts/web-parity/`, `0 B` live Mono WASM GC, `0` idle RAFs, `0` flow-sibling overlaps)
- `make check-rust-mobile` — cross-check `native/ravia_native` & `samples/Ravia.Samples.M6b/rust` for iOS, iOS Simulator, and Android
- `make install-rust-tools` — install pinned `uniffi-bindgen-cs` (`v0.12.1+v0.32.2`) for `<RaviaRustCrate>` builds
- `tools/verify-pt-engine-ffi.sh` — opt-in NativeAOT + iOS `.xcframework` + Android `arm64-v8a` smoke check against local `pt-engine`

## 7. Session log

### 2026-12-17 — Shipped `M12` Wave 5D Slice 4a (`M12p` / `P5a`) On-Demand HTML ↔ WebGPU Parity Suite & Mono WASM `0 B` GC Hardening (`faf830e`)

- Planned and executed **`M12p` (`P5a`)** in isolated worktree `.worktrees/lane-p` (`lane/p-w5d-web-parity`), passing `plan-critique-loop` (`P1`–`P7`, Must-Fail #1–#8), `/implementation-readiness-check` (**GO**), and 2 rounds of independent fresh-context review (`Lens A: clear`, `Lens B: clear`, `spec-auditor: met`):
  - **Tier 1 (`tests/Ravia.Tests/WebParity/`):** 28 headless differential layout tests comparing `WebGpuFlexLayout` directly against native `ravia_native` (`taffy`) across 6 groups × 4 breakpoints (`390px`/`600px`/`1024px`/`1280px`) + RTL mirroring + RTL single-item `SpaceBetween` + scrollable `FlexWrap.Wrap` + `0 B` GC.
  - **Tier 2 (`tools/web-e2e/` + `samples/Ravia.Samples.M7d.Web/Parity/` + `make verify-web-parity [SCENARIO=<name>]`):** Reusable Playwright Chromium Metal-WebGPU runner exercising 6 side-by-side `.ravia` scenarios (`layout-flex-grid`, `typography-icons-media`, `clip-effects-theme`, `scroll-virtualize`, `nav-input-overlays`, `controls-rich`) with scripted clicks/IME/hover `<Tooltip>`/`ICanDeactivate` guard block+unblock/`O(1)` theme polarity/virtualized scroll, flow-sibling overlap detection on HTML DOM & matched WebGPU landmarks, idle RAF checks, and PNG captures (`artifacts/web-parity/`).
  - **Live Discrepancy & Mono WASM `0 B` GC Hardening Sweep:** Diagnosed and eliminated Mono WASM interpreter (`gsharedvt`) boxing across `RaviaParameterComparer` + `NavigationModuleInit` (`[ModuleInitializer]`), canonical/padding-safe `RaviaKeys`, `ArenaInterpolatedStringHandler` + `WebInterpolatedStringHandler`, `WebGpuGlyphCache`, `ImageCacheManager.Tables`, and `A2UiRenderSlotCache`/`A2UiCatalogBuilder`; fixed `WebGpuFlexLayout` border insets, RTL `SpaceBetween`, and scrollable `FlexWrap` parity; added `<Image>`/`<SvgImage>` `AriaLabel`/`TestId` (`HasImageAriaApi >= 11`); split `ravia-webgpu.js` (`802` LOC) + `ravia-webgpu-raster.js` (`225` LOC) in `Ravia.WebGpu.targets`.
- Merged cleanly onto `main` atop `2ca7b82`, removed `.worktrees/lane-p`, and verified all gates on `main`: `make ci` PASS (`3,138/3,138` C# @ **`90.22%`** merged line coverage, Rust `≥ 90%`, `0` warnings), `make aot-check` PASS across all 12 NativeAOT samples (`M0` `37.64/40.45 MiB`, `M4b` `64.81/67.52 MiB`, `0 B` GC), `make docs` PASS (`1,871` pages, `0` DocFX warnings), and `make verify-web-parity` **`WEB_PARITY_PASS`** across all `9/9` live Chromium runs (`htmlGC=0B, gpuGC=0B`); committed `faf830e`.

### 2026-12-16 — Shipped `M12` Wave 5C (`C5b` ∥ `D5b` ∥ `E5a`) & Live Browser/WebGPU Fixes (`6a49625`)

- Executed **`C5b` (`M12c.2`)**, **`D5b` (`M12d.2`)**, and **`E5a` (`M12e.1`)** across 3 isolated worktrees (`0` overlapping files outside 2 shared `.csproj` files), each passing cross-model `plan-critique-loop` (`Gemini 4 Carbon` `plan-critic`, locking `0A` + `W4-A` + `W5-A` + Path A across all 3 lanes), independent `/implementation-readiness-check` (**GO**), and 2-round dual-model fresh-context review (`Neon` + `Carbon` `verdict: clear`) + `spec-auditor` (`met`):
  - **`C5b` (`Ravia.RichText` + `Ravia.A2Ui` + Coordinator §8 `Ravia.Web*`):** Full Web HTML & WebGPU parity for `<RichTextEditor>` (toolbar focus preservation, custom UTF-8 text-input dispatch `DispatchCustomTextInput`, multiline WebGPU IME, ARIA projection) and `<A2UiSurface>`, plus Tab 8 (`RichText & A2UI (C5b)`) in `Ravia.Samples.M7d.Web.Browser`.
  - **`D5b` (`W4-A` — 4 Federated Opt-In `.Web` Packages):** Added `Ravia.Video.Web`, `Ravia.MapLibre.Web`, `Ravia.Audio.Web`, and `Ravia.Camera.Web` (`RaviaUi.slnx` + `learn/docfx.json`) + `browser-wasm` native dylib skip in `Ravia.MapLibre.targets` + Tab 9 (`Media & Maps (D5b)`) wired into `Ravia.Samples.M7d.Web.Browser`.
  - **`E5a` (`W5-A` — Templates, CLI, CNG & Web Diagnostics):** Opt-in `dotnet new ravia --web` (`--web-renderer html|webgpu|both`) companion `<App>.Web.csproj` (default template remains `wasm-tools`-free), `ravia add web|webgpu`, `RaviaWebEntrypointGenerator` CNG, `WebDiagnosticsRelayServer`, `ravia run -t web --watch`, `ravia package web` (trimmed WASM + Brotli/Gzip + optional PWA + `COOP`/`COEP` + host presets), and `ravia analyze-size --web`.
- Live 9-tab browser verification caught & resolved: awaiting all 4 `Web*Module.EnsureLoadedAsync()` loaders in `Ravia.Samples.M7d.Web.Browser/Program.cs`, `HttpMapTileSource` browser-WASM `HttpClient` + skipping forbidden `User-Agent` (enabling live OpenStreetMap street tiles on Overview in both HTML & WebGPU), `WebGpuInstanceEmitter` atlas-bleed on unbound `<Video>`/`<GpuViewport>` nodes (`WebGpuUnboundExternalSurface_DoesNotEmitAtlasKindImage`), `AddCommand.Web.cs` `<canvas>` upgrade detection, and `MapLibreNavigationControl` divider width (`MapLibreWebGpuLayoutTests`); tracked post-Wave 5C `Ravia.WebGpu` external-surface compositing as `F6` in `milestones/m12.md`.
- Verified all gates on `main` atop `248a48b`: `make ci` PASS (`3,047/3,047` C# @ **`90.22%`** merged line coverage, Rust `92.13%`/`90.95%`/`97.60%`, `0` warnings), `make aot-check` PASS (M0 `38.09/38.61 MiB`, `0 B` GC), `make docs` PASS (`1,857` pages, `0` warnings), post-fix `make fmt-check` + `make lint` + `Ravia.Web.Tests` `144/144` + `M5c1Maps` `23/23` + `--self-check` (`HTML GC=0B`, `GPU GC=0B`), and user-approved live 9-tab browser showcase; committed `6a49625` and removed `.worktrees/lane-{c,d,e}` + branches (Lane F untouched).

### 2026-12-15 — Shipped `M12` Wave 5B (`A5b` ∥ `B6b` ∥ `C5a`) & Live HTML ↔ WebGPU Interactive Parity Fixes (`c10d1e7`)

- Executed **`A5b` (`M12a.2`)**, **`B6b` (`M12b.2`)**, and **`C5a` (`M12c.1`)** across 3 isolated lanes (`0` overlapping files), each passing cross-model `plan-critique-loop` (`plan-critic` + locked forks `A5b-A` + `B6b-A` + `W3-A` + `D5-b`), `/implementation-readiness-check` (**GO**), and dual-model fresh-context review + `spec-auditor`:
  - **`A5b` (`Ravia.WebGpu`):** Wired `RaviaWebGpuHost` directly into Ravia's shared `InteractionController` (scroll physics/chaining, thumb drag, pointer capture, drag-drop, pinch, ripples, focus traps, overlay dismissal), hybrid 2D `<Canvas>` direct WGSL fast-path + bounded `16 MB`/`16`-slot `OffscreenCanvas` 2D cache, hidden browser `<input>`/`<textarea>` IME proxy, CSS cursor sync, dashed `<DropTarget>` outline + drag ghost (`EmitDragSessionOverlay`), and `device.lost` recovery / `visibilitychange` VRAM purge.
  - **`B6b` (`Ravia.Web`):** `ResizeObserver` → `ViewportInfo`/`BreakpointEpoch`, `matchMedia` → `AccessibilityPreferences`/`SystemColorScheme` (`ThemeFollowMode.System` default), Top-Layer `popover`/`<dialog>.showModal()` + CSS Anchor fallback, shared `ScrollStateTable`/`VirtualizeStateTable`/`DragSessionManager`, 64 B `MemoryView` inbound event bridge, zero-GC HTML 2D `<Canvas>` draw-list replay (`WebCanvas2DEncoder` + `ravia-web-canvas2d.js` + `HasCanvas2DApi` codegen), DOM layout-settle measurement (`data-ravia-measure="1"` / `TAG_LAYOUT_MEASURE`), and `WebFrameArenaTranslator` v2 ARIA & `--ravia-*` projection.
  - **`C5a` (`Ravia.Controls` + `Ravia.Navigation` + `Ravia.Web`):** Accessibility v2 metadata & keyboard navigation across 45 `Ravia.Controls` files with `0 B` Web dependency overhead, `INavigationHistoryTransport` + `NavigationHistorySynchronizer` bridged by `BrowserNavigationHistoryTransport` (`ICanDeactivate` + `beforeunload`), and expanded 7-tab `Ravia.Samples.M7d.Web.Browser` showcase.
- Closed 2 rounds of live browser HTML ↔ WebGPU parity findings: `<MapView>` height parity + dark theme boot sync + procedural WebGPU map tiles, literal `&amp;` placeholder fix, `<ScrollView><Virtualize>` wheel blocking (`hasScrollableDescendantForWheel`), `flex-shrink: 0` / `overflow-anchor: none` / same-RAF scroll flush, WebGPU dashed `<DropTarget>` hover outline, DOM layout-settle measurement + `position:relative` + `transform-origin` + `setPointerCapture` for `<Slider>` thumb drag, and `<button>` / `.ravia-link` CSS parity.
- Verified all quality gates on `main` atop `f528821`: `make fmt-check` PASS (`0` diffs), `make lint` PASS (`0` warnings/errors), Rust `cargo llvm-cov` all `≥ 90%`, C# **`2,930/2,930`** (`1,098` Ravia.Tests + `1,350` Three + `307` Compiler + `64` LSP + `111` Web) @ **`90.05%`** merged line coverage (`231,493/257,067`), `make aot-check` PASS (M0 idle `37.13 MiB` / active Retina `39.99 MiB`, `0 B` GC), `make docs` PASS (`1,781` pages, `0` warnings), `Ravia.Samples.M7d.Web --self-check` PASS (`HTML GC=0B`, `GPU GC=0B`), and user-approved live browser run; committed `c10d1e7` and removed `.worktrees/lane-{a,b,c}` + temporary branches.

### 2026-12-15 — Shipped `M12` Wave 5A (`A5a` ∥ `B6a` ∥ `D5a`), Pure-.NET `Ravia.Web.DevHost`, Live Parity Fixes & Roadmap `v1.16` (`M12p` On-Demand Parity Suite)

- Executed **`A5a` (`M12a.1`)**, **`B6a` (`M12b.1`)**, and **`D5a` (`M12d.1`)** across 3 isolated lanes (`0` overlapping files), each passing cross-model `plan-critique-loop` (`plan-critic` + locked forks `0A + A1 + B1 + D1`), `/implementation-readiness-check` (**GO**), and dual-model fresh-context review (`Gemini 4 Neon High: clear`, `Gemini 4 Carbon High: clear`, `spec-auditor: met`):
  - **`A5a` (`Ravia.WebGpu`):** Real `OffscreenCanvas` glyph & color-emoji shelf atlases (`binding(2)`/`binding(6)`), `<Image>`/`<SvgImage>`/`<Icon>`/`ThumbHash` `createImageBitmap` LRU uploads (`binding(4)`/`group(1)`), CSS Grid / `FlexWrap` / `ScrollView` / `AspectRatio` / gradients / transforms / clips in `WebGpuFlexLayout` & `WebGpuInstanceEmitter`, and `NavigationController` (`INavigator`) cascade & observation.
  - **`B6a` (`Ravia.Compiler` + `Ravia.Web`):** Zero-Node compile-time tree-shaken `ravia-generated.css` (`@layer`, `sm:`–`xl:`, `@theme`, `/opacity`, `bg-[#...]`, RTL logical, `grid-cols-*`, gradients, transitions, `<RaviaFont>`), `asset://{PackageId}/...` static web asset resolution, shared 56 built-in `<Icon>` SVG masks (`RaviaWebBuiltinIcons`), `<Image FocalX/FocalY/Zoom>` crop parity, and `<Link>`/`<NavLink>` SPA History interception.
  - **`D5a` (`Ravia.Web/Bridges/`):** 23 trim-safe `[JSImport]` browser adapters with per-service `UseBrowser*()` opt-in (OIDC PKCE + URL scrubber, WebAuthn `IBiometrics`, File System Access + `<input type="file">`, AES-GCM/IndexedDB `ISecureStore`, `IPreferences`, `IRestorationState`, `IShare`, `IGeolocation`, `IConnectivity`, `IWakelock`, `INotifications`, `IDeepLinkService`, `IAppDirectories`).
- Replaced Node.js `serve.mjs` with pure-.NET **`tools/Ravia.Web.DevHost/`** wired via `buildTransitive/Ravia.Web.targets` & `Ravia.WebGpu.targets` so `dotnet run` / `dotnet watch` on any Ravia WASM project auto-serves `_content/Ravia.Web*` and opens the OS browser out of the box (zero Node.js).
- Swept live browser showcase discrepancies across 3 rounds (word/digit wrapping, `ImageSourceKind.Memory` data-URLs, `border-box` reset, Flexbox min-height/shrink/wrapped-row height propagation, 56 HTML built-in icons, `<Image>` focal/zoom crop parity, rotated pill clipping, and WebGPU SPA link dispatch) and added **`M12p` (`P5a`)** to roadmap `v1.16` as a dedicated on-demand side-by-side HTML ↔ WebGPU parity suite (`make verify-web-parity [SCENARIO=<name>]`, combining headless `WebGpuFlexLayout` vs `taffy` differential checks and a 6-group live Chromium scenario catalog).
- Verified all quality gates on `main`: `make fmt-check` PASS, `make lint` PASS (`0` warnings), Rust `cargo llvm-cov` all `≥ 90%`, C# **`2,792/2,792`** (`1,087` Ravia.Tests + `1,252` Three + `305` Compiler + `64` LSP + `84` Web) @ **`90.04%`** merged line coverage (`221,316/245,796`), `make docs` PASS (`1,744` pages, `0` warnings), and `Ravia.Samples.M7d.Web.Browser` live browser verification.

### 2026-12-14 — Shipped `0.1.0-alpha.4` Release Prep, `ravia add sqlite` & NuGet-Mode `PublishAot` Fix (`f160fcb` / tag `v0.1.0-alpha.4`)

- Added `sqlite` (alias `db`) as the 14th curated packaged feature in `src/Ravia.Cli/Commands/AddFeatureCatalog.cs` + `AddCommand.cs` + `AddCommand.Workspace.cs` (wiring `Ravia.Sqlite`, local `RaviaRepoRoot` `Ravia.Sqlite.Generators` analyzer `ProjectReference`, and `buildTransitive/Ravia.Sqlite.targets` import) with regression tests in `LaneEW4bCliAddAndRoutesTests` (`max` touched non-test file `853` LOC).
- Bumped version to **`0.1.0-alpha.4`** across `Directory.Build.props`, `src/Ravia.App/buildTransitive/Ravia.App.props`, `src/Ravia.Cli`, `.github/workflows/publish-nuget.yml`, all 7 `Ravia.Templates` manifests/projects, version-parity tests, and Learn docs (adding a `Release 0.1.0-alpha.4` summary to `whats-new.md` and `ravia add sqlite` guidance).
- Caught and fixed a NuGet-mode Release NativeAOT regression (`NETSDK1191`) during `make verify-nuget` on Wave 4A's zero-`Platforms/` `dotnet new ravia` template: moved Release desktop `PublishAot` default evaluation before `Sdk.targets` in `src/Ravia.App/buildTransitive/Ravia.App.props` and restored it in `templates/Ravia.Templates/content/ravia-app/RaviaStarterApp/RaviaStarterApp.csproj` (with contract test coverage in `M6c2aPackagingAndHotReloadTests`).
- Verified all gates on `main` (`make ci` **`2,727/2,727`** C# @ **`90.14%`**, Rust `≥ 90%`, `0` warnings; `make docs` `1,685` pages `0` warnings; `make pack` `PACK_NUGET_AUDIT_PASS` `31/31` packages; `make verify-nuget` `VERIFY_NUGET_FEED_PASS`), committed `f160fcb` atop Lane F's `F2b` (`b2be307`), and pushed `main` + annotated tag `v0.1.0-alpha.4` (`Publish NuGet Packages` run `49330664097` in progress).

## 8. Prompt for the next session

Copy everything inside the block into a new chat in this repository.

```text
You are continuing work on Ravia UI in this repository.

Start by reading, in this order:
1. AGENTS.md
2. doc/roadmap/progress.md (status, what is next, known issues)
3. doc/roadmap/roadmap.md (unified M0–M14 scope and done-when, v1.18)
4. doc/roadmap/milestones/m12.md (M12 Production Web Waves 5A–5D; final slice E5b remaining) and doc/roadmap/lanes/README.md

State: branch main, last commit faf830e (feat(m12): ship Wave 5D Slice 4a M12p on-demand HTML <-> WebGPU parity suite & Mono WASM 0 B GC hardening; Wave 5A 0d05e70, Wave 5B c10d1e7, Wave 5C 6a49625, and Wave 5D Slice 4a M12p faf830e all shipped on main). All M12p quality gates passed on main (make ci 3,138/3,138 C# @ 90.22% merged line coverage, Rust >= 90%, make aot-check 12/12 PASS M0 37.64/40.45 MiB 0 B GC, make docs 1,871 pages 0 warnings, make verify-web-parity WEB_PARITY_PASS 28/28 Tier-1 + 9/9 live Chromium HTML <-> WebGPU runs with htmlGC=0B / gpuGC=0B / 0 console errors / 0 idle RAFs / 0 overlaps). Worktree .worktrees/lane-p removed.

Check git status --short, git log -n 5 --oneline, and git worktree list FIRST:
- Independent **Lane F (M10 Ravia.Three)** runs autonomously on a separate model track and may have uncommitted/staged files on main or active worktrees (.codex/worktrees/lane-f* / .worktrees/lane-f*): NEVER touch Lane F worktrees or revert/stage/commit Ravia.Three*/M10 files.

Next task (confirm priority with me before starting):
- Option A (Recommended): Complete **M12 Production Web Wave 5D Slice 4b — `E5b` (`M12e.2`)** (closes M12!):
  - Lock fork `W6` via `plan-critique-loop` + `/implementation-readiness-check` (**GO**).
  - Add automated Playwright Chromium E2E target (`make verify-web`, reusing `tools/web-e2e/`) covering live `Ravia.Web` DOM/ARIA/routing/bridges, `Ravia.WebGpu` canvas pixel rendering, `0 B` GC, and `0.0%` idle CPU (plus scaffolded `dotnet new ravia --web` / `ravia package web` verification).
  - Expand `tools/pack-nuget.sh`, `.github/workflows/publish-nuget.yml`, and `tools/verify-nuget-feed.sh` from `31 → 37` packages (adding `Ravia.Web`, `Ravia.WebGpu`, `Ravia.Video.Web`, `Ravia.MapLibre.Web`, `Ravia.Audio.Web`, `Ravia.Camera.Web`) and pass `make pack` + `make verify-nuget`.
  - Ship production Web Learn guides (`deploying-web.md`, updated `web-and-webgpu.mdx`, compile-checked snippets) and pass `make docs`.
  - (Optional tracked follow-up `F6` in `m12.md`: `Ravia.WebGpu` external-surface compositing for `<MapLibreView>`/`<Video>`/`<CameraView>`.)
- Option B: Continue `M6c.2b` (`pt_app` production rewrite in `~/work/perfecttimeline/code/rust/pt-app/dotnet/` against `pt-engine`, upgrading onto `0.1.0-alpha.4`).
- Note: `M13` (Visual FX / Liquid Glass) and `M14` (tiny-skia Software Rendering Fallback) are queued right after `M12`; `M9` (Windows/Linux) stays on its separate dedicated-machine track.

Rules:
- Follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, <= 1,000 LOC per non-test file).
- **MANDATORY pre-merge gate:** When parallel lane worktrees finish implementation and dual-model fresh-context review, **STOP and ask me whether it is safe to merge/move worktree changes onto `main`** before touching the root `main` working tree — another concurrent worker (e.g. Lane F / M10) may be landing onto `main` at the same time.
- Never commit or push `main` without my explicit confirmation; use `Co-Authored-By: Gemini 4 Neon <noreply@google.com>` / `Co-Authored-By: Gemini 4 Carbon <noreply@google.com>` on commits when asked; use `session-handoff` when wrapping up.
```
