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
| **Updated** | 2026-12-11 (Shipped, gate-verified, and pushed **Wave 1B `M7` (`A1` lazy `0 B` dirty-RAM OS system-font fallback + `B1` compile-time `.arb`/`.l10n.json` CLDR plural Source Generator & ICU default fix)** across 2 isolated git worktrees with cross-model `plan-critique-loop` + `/implementation-readiness-check` **GO** + dual-model `fresh-context-review-loop`, interactive `M1` & `M4b` `/l10n` showcases, `make ci` `923/923` C# @ `90.02%` & `148/148` Rust @ `92.70%`, `make check-rust-mobile`, `make build-mobile`, `make docs` `892` pages, and `make aot-check`) |
| **Branch** | `main` |
| **Last commit** | Wave 1B (`M7a.1` `A1` + `M7b.1` `B1`) merges (`9e4227b`, `f8d6540`) + post-merge integration commit |
| **Uncommitted** | None (clean `main` at Wave 1B completion) |
| **Current milestone** | **M7 🟡 In progress** ([`flutter-parity-parallel-roadmap.md`](flutter-parity-parallel-roadmap.md) & [`lanes/`](lanes/README.md): **`M6d` Wave 1A (`C1`+`D1`+`E1`)** shipped `a2f7fcb`; **`M7a.1` (`A1`) + `M7b.1` (`B1`) Wave 1B** shipped; next: Pre-Wave-2 `TextDirection`/per-side border ABI header sync → **Wave 2 (`A2` BiDi/RTL, `B2` `@typeparam` generics, `C2` Sliver scroll + Controls v2, `D2` `Maui.Essentials`/Biometrics/macOS multi-window, `E2` `ravia doctor`/`package`)**). |
| **Next step** | Land the small **Pre-Wave-2 ABI Header Sync** (`TextDirection` / per-side border fields on `ElementNode`/`Style`) on `main`, then execute **Wave 2** in 2 hardware-friendly batches (e.g., **Wave 2A**: `A2` BiDi/RTL + `B2` `@typeparam` generics/directives, or **Wave 2B**: `C2` Sliver scroll + Controls v2, `D2` `Maui.Essentials`/Biometrics/macOS multi-window, `E2` `ravia doctor`/`package`). |
| **Tests** | **`RaviaUi` (Wave 1B on `main`):** `make ci` PASS (`142/142` `ravia_native` @ `92.70%`, `6/6` `ravia_m6b_fixture` @ `97.60%`, `923/923` C# @ `90.02%` [`243` Compiler + `52` LSP + `628` Runtime/Controls/CLI]); `make check-rust-mobile` PASS (`ios`, `ios-sim`, `android`); `make build-mobile` PASS (`ravia_native.xcframework` + Release iOS & Android `0` warnings); `make docs` PASS (`0` DocFX warnings, `892` Starlight pages); `make aot-check` PASS on `M2c` (`32.70 MiB`), `M3a` (`46.95 MiB`), `M4b` (`54.06 MiB < 62 MiB`, live ICU + `M7b1LocalizationSelfCheck` PASS, `2.643 ms` Retina, `0 B` GC), `M6b` (`M0` `35.78 MiB` / `M1` `36.22 MiB` showed a ~1.8 MiB macOS WindowServer baseline offset with `0` trim warnings, `0` idle frames, `0 B` GC); max non-test file `986` LOC (`<= 1,000` LOC). |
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
| **M6** Extensible `Ravia.Bridge`, Native Swift/Kotlin/Rust Plugins, `pt_app` rewrite & `M6d` control/IME stabilization | 🟡 In progress — [details](milestones/m6.md) (`M6a.1`–`M6c.2a`, `0.1.0-alpha.2` & `0.1.0-alpha.3` [`a48fe2a`/`b8a5fca`] shipped; **`M6d` Wave 1A (`C1`+`D1`+`E1`) merged locally & gate-verified**; `M6c.2b` in progress in `pt-app/dotnet/`) |
| **M7** Global Typography (`A1`/`A2`), CLDR `l10n` (`B1`), `@typeparam` Generics (`B2`), Multi-Window (`D2`) & Phase-2 Web (`B3`) | 🟡 In progress — **`A1` (`M7a.1`) + `B1` (`M7b.1`) shipped**; Wave 2 (`A2`, `B2`, `D2`) next ([parallel roadmap](flutter-parity-parallel-roadmap.md) & [`lanes/`](lanes/README.md)) |
| **M8** Controls v2, Sliver Scroll, Vector `<Canvas>`/Lottie, Audio/Camera/Commercial Bridges & `ravia` CLI | ⬜ Queued in Waves 2–3 — [parallel roadmap](flutter-parity-parallel-roadmap.md) |
| **M9** Windows & Linux desktop hosts *(hardware-gated)* | ⬜ Deferred until dedicated Windows & Linux test machines are available |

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

- [ ] **Land Pre-Wave-2 ABI Header Sync & Start Wave 2:** Land the small `TextDirection` + per-side border ABI header sync on `main` (preserving `ElementNode == 256 B`), then launch **Wave 2A** (`A2` Unicode BiDi/RTL + `B2` `@typeparam` generics/directives) or **Wave 2B** (`C2` Sliver scroll + Controls v2, `D2` `Maui.Essentials`/Biometrics/macOS multi-window, `E2` `ravia doctor`/`package`).
- [ ] **Close out `M6c.2b` (`pt-app/dotnet/`) & request `Ravia.` NuGet ID prefix reservation (`F4`)** on NuGet.org (`doc/05` §2).

## 5. Known issues and open points

Issues that affect day-to-day work now. Cross-milestone items deferred to `M5`–`M7` and public release live in [`known-issues-later.md`](known-issues-later.md).

| Item | Notes |
|---|---|
| `M0` & `M2b` NativeAOT idle `phys_footprint` on macOS (`make aot-check`) | `Ravia.Samples.M0` passed at `33.95 MiB < 35.00 MiB` (`2026-12-11`), while `M2b` (`MacOsBridge.CreateDefault` + `NSApplication.mainMenu`) measured `35.08 MiB` vs `35.00 MiB` (`0` warnings, `0 B` GC, `0` idle frames, `1.426 ms` Retina; `M2c` passed at `30.95 MiB`, `M3a` at `45.25 MiB`, `M4b` at `45.44 MiB < 62 MiB`). Profile `M2b` with `vmmap -summary` before adjusting gates or trimming baseline allocations. |
| Mobile `.NET` SDK paths in JetBrains Rider (`RaviaUi.slnx`) | `Ravia.Host.iOS`, `Ravia.Host.Android`, `Ravia.Bridge.MauiEssentials`, and `Ravia.Samples.M2c.{iOS,Android}` build directly in `RaviaUi.slnx` (`net11.0-ios` Xcode `27.2`, `net11.0-android` API `37.0`). In Rider, ensure *Settings → Build, Execution, Deployment → Android* points to `~/Library/Android/sdk` and *Apple Platforms* points to `/Applications/Xcode-27.2.0.app`. |
| NuGet `Ravia` / `Ravia.*` name reservation | Both `0.1.0-alpha.1` (`b5db0ff`) and `0.1.0-alpha.2` (`7af5f44`) are verified `26/26` live & indexed on NuGet.org; still request official `Ravia.` ID prefix reservation on NuGet.org (`doc/05` §2). |

## 6. Working locally

Standard commands from the repository root (`make help` lists every target):

- `make ci` — full gate (`fmt-check`, `lint`, `coverage` ≥ 90% C# & Rust, `0 B` GC checks)
- `make test-ide` — Rider Gradle JUnit tests + VS Code extension dual-tsconfig typecheck & `node:test` suite
- `make aot-check` — Release `PublishAot=true` verification
- `make docs` — DocFX metadata + Astro Starlight + compile-checked `learn/snippets/`
- `make pack` — build multi-RID Release `ravia_native` (`osx-arm64`, `ios` `.xcframework`, `android-arm64`) + pack & audit all 26 `0.1.0-alpha.2` NuGet packages into `artifacts/nuget/`
- `make verify-nuget` — isolated pure local-feed E2E check (`dotnet new ravia`, `--split`, `ravialib`, `raviaplugin`, `Ravia.Cli` global + cold local tool, Release NativeAOT, transitive macOS rpath/Android APK/2-hop iOS `.xcframework`, `osx-x64` fail-fast)
- `make check-rust-mobile` — cross-check `native/ravia_native` & `samples/Ravia.Samples.M6b/rust` for iOS, iOS Simulator, and Android
- `make install-rust-tools` — install pinned `uniffi-bindgen-cs` (`v0.12.1+v0.32.2`) for `<RaviaRustCrate>` builds
- `tools/verify-pt-engine-ffi.sh` — opt-in NativeAOT + iOS `.xcframework` + Android `arm64-v8a` smoke check against local `pt-engine`

## 7. Session log

### 2026-12-11 — Shipped Wave 1B (`M7a.1` `A1` OS Font Fallback + `M7b.1` `B1` Compile-Time CLDR `l10n`)

- Coordinated **Wave 1 Batch 1B (`M7a.1` `A1` + `M7b.1` `B1`)** concurrently across `.worktrees/lane-a` (`lane/a-w1`) and `.worktrees/lane-b` (`lane/b-w1`), each passing cross-model `plan-critique-loop` (`Gemini 4 Neon High` planners -> `Gemini 4 Carbon High` critics), independent `/implementation-readiness-check` (**GO**), and dual-model `fresh-context-review-loop` + `spec-auditor` (`verdict: clear` / `spec_verdict: met` on both models):
  - **`A1` (`lane/a-w1`, `716f3a7`):** Lazy `0 B` startup-dirty-RAM per-codepoint OS font fallback (`system_font_fallback*.rs`: Apple CoreText `CTFontCreateForStringWithLanguage` + `hvgl`-only `PingFangUI.ttc` filtering + cascade-list/rasterizable CJK fallback, Android NDK `AFontMatcher` + cached API-28 fallback, `SIGBUS`-proof immutable-root `mmap` + `<= 32 MiB` mutable-font read cap, single-face `.ttc` extraction, `Oblique`/synthetic `FAKE_ITALIC` sync, `400`-base order-independent weight + bonus `swash 0.2.10` `normalized_coords(&[])` axis-leak fix in `atlas.rs`, `ravia_font_get_fallback_stats` / `ravia_font_set_os_fallback_enabled` with full `fontdb` purge), collapsed-by-default `"Global Scripts"` showcase in `samples/Ravia.Samples.M1/`, Learn guide & snippet.
  - **`B1` (`lane/b-w1`, `ddf6a41`):** Zero-GC compile-time `.arb` / `.ravia.l10n.json` CLDR v46 plural/select Roslyn Incremental Source Generator (`RAV040`–`RAV045`, `IUtf8SpanFormattable` `LocalizedText<...>` + 8-byte 0-arg interned literal `.ToString()`, direct `ILocalization` `RaviaCompiledLocalizationBase` with standalone `OwnedObservable` & zero-leak linked passthrough, overflow-safe `CldrOperands` + `decimal.GetBits(frac, stackalloc int[4])`, `GeneratedLocalizationTypeResolver` for same-compilation `@inject`/`.ravia.cs`, LSP completion/hover/Go-to-Definition unwrapping `AppStrings.View`, `Ravia.App.targets` desktop default `<InvariantGlobalization>false</InvariantGlobalization>`), interactive `/l10n` showcase + `[RaviaPreview("M7b1Localization")]` + post-smoke `M7b1LocalizationSelfCheck` in `samples/Ravia.Samples.M4b/`, Learn guide & snippet.
- Merged `lane/a-w1` and `lane/b-w1` onto `main` (`0` conflicts), wired `learn/astro.config.mjs`, added `Ravia.Compiler` pre-build to `Makefile` `fmt-check`, added targeted Wave-1B coverage tests, verified `make ci` (`142/142` `ravia_native` @ `92.70%`, `6/6` `ravia_m6b_fixture` @ `97.60%`, `923/923` C# @ `90.02%`), `make check-rust-mobile`, `make build-mobile` (`0` warnings), `make docs` (`892` pages, `0` warnings), and `make aot-check` (`M4b` `54.06 MiB < 62 MiB` with live ICU & `0 B` GC), shut down `.NET` build servers, and committed & pushed on `main`.

### 2026-12-11 — Designed Flutter-Parity 5-Lane Roadmap (`M6d`–`M9`) & Shipped Wave 1A (`M6d`: `C1` + `D1` + `E1`)

- Authored and pushed (`b8a5fca`) the hardware-aligned Flutter-parity multi-agent parallel roadmap ([`flutter-parity-parallel-roadmap.md`](flutter-parity-parallel-roadmap.md), [`roadmap.md`](roadmap.md) `v1.12`, [`lanes/README.md`](lanes/README.md), and `lane-{a..e}` swimlane trackers) sequencing `M6d` → `M7` (`A1` lazy `0 B` dirty-RAM OS font fallback, `A2` BiDi/RTL, `B1` `.arb`/`.l10n.json` CLDR plural Source Generator, `B2` `@typeparam` generics, `D2` macOS multi-window, `B3` `Ravia.Web`/`Ravia.WebGpu`) → `M8` (Slivers, Controls v2, Vector `<Canvas>`/Lottie, Audio/Camera/StoreKit 2/Play Billing/FCM/`<WebView>`, `IRestorationState`, `ravia doctor`/`run --watch`/`package`) → hardware-gated `M9` (Windows & Linux desktop hosts), with mandatory `samples/` showcase DoD and `-nr:false` `make test-lane`.
- Coordinated **Wave 1 Batch 1A (`M6d`: `C1`, `D1`, `E1`)** concurrently across 3 isolated git worktrees (`.worktrees/lane-{c,d,e}`), each passing cross-model `plan-critique-loop` (**GO**) and dual-model `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`, both `verdict: clear`):
  - **`C1` (`lane/c-w1`, `f2e9844`):** `TextInputBuffer` lazy 64-step/256 KiB Undo/Redo ring (`16 KiB` pages, `0` LOH), `NativeMemory` >2 KB paste, UAX #29 `Utf8TextSegmentation` grapheme & word boundaries, `<ErrorBoundary>` + 16-table `Rollback...` + immediate `UnmountSubtree`, `samples/Ravia.Samples.M4b/M6d1TextAndErrorPage.ravia` (`/text-errors`), and Learn guide.
  - **`D1` (`lane/d-w1`, `e1d2324`):** `IMobileTextInputTarget`, pooled `PassThroughUITextView` (`IosTextInputOverlay`) & dynamic multiline `EditText` (`AndroidTextInputOverlay`), `RichTextEditor.MobileIme` (`"\u200B"` sentinel proxy), zero-`AndroidX` `AndroidNotifications`, `MacOsHaptics`, and `samples/Ravia.Samples.M2c*` showcase.
  - **`E1` (`lane/e-w1`, `e7b484e`):** `ravia assets [generate|--check]` (`<RaviaIcon>`/`<RaviaSplashScreen>` SVG generator → iOS RGB24 `AppIcon-1024.png` + `LaunchScreen.storyboard`, Android adaptive icons + API 31 splash, pure-C# `.icns`), pre-generated starter assets in `Ravia.Templates`, embedded Apache-2.0 `RaviaGoldenSans` CI test font in `Ravia.Testing`, `samples/Ravia.Samples.M3a/` showcase, and Learn guide.
- Merged `lane/{c,d,e}-w1` onto `main` (`99910c9`, `427981b`, `b9fbe7f` — `0` conflicts), fixed `MacOsAppDirectories.cs` `SpecialFolderOption.DoNotVerify` TCC hang & `TestFontOverrideScene.cs` `IRaviaScene` forwarding, verified `make ci` (`904/904` C# @ `90.06%`, `133/133` Rust @ `92.65%`/`97.60%`), `make build-mobile` (`0` warnings), `make docs` (`873` pages, `0` warnings), and `make aot-check` (`M2c` `30.95 MiB`, `M3a` `45.25 MiB`, `M4b` `45.44 MiB`, `0 B` GC; max non-test file `986` LOC), shut down `.NET` build servers, and committed & pushed on `main`.

### 2026-12-09 — Verified `26/26` `0.1.0-alpha.2` Indexed on NuGet.org & Completed `M6c.2b.1` Stage 2 in `pt-app/dotnet/`

- Confirmed all **`26/26` `Ravia.*` `0.1.0-alpha.2`** packages indexed on NuGet.org, upgraded `~/work/perfecttimeline/code/rust/pt-app/dotnet/` (`Directory.Build.props`, `dotnet-tools.json`) to `0.1.0-alpha.2`, removed the temporary Desktop `-Wl,-rpath,@executable_path` `<LinkerArg>` (`G2`) and redundant macOS `AndroidSdkDirectory` override (`G7`), wired `PtRavia.Bridge.Apple` composable iOS `.xcframework` propagation (`G7`), and adopted `<Image DecodeWidth/DecodeHeight/MaxDecodeEdge>` (`G4` — slashing GPU image cache from `32.15 MiB` to `5.76 MiB` and NativeAOT `phys_footprint` from `141.3 MiB` to `82.41–84.31 MiB` at `2560×1600` Retina, `vmmap`-audited).
- Implemented full **`M6c.2b.1` Stage 2** (`0` new Ravia framework gaps): `TimelineViewModel` + `TimelineViewItems`, `AlbumsViewModel`, elevated focus-trapping `PtModalOverlay`, `TimelinePage` (`@implements ICanDeactivate`, `G3` `HeightClass.Compact` vertical scroll vs `SizeClass.Expanded` beside-photo inspector vs Phone sheet), `TimelineHeader`, `TimelinePhotoStage` (`HeroKey`), `TimelineInspector` (prominence, stack winner/split/merge, cover toggle, forget vision, remove), `FilmstripPanel` (`<Virtualize Orientation="Horizontal">` `G1` + scrollable filter bar + `<ShortcutScope>`), `FocusView`, `NoticesPanel`, `AlbumsSheet`, `CreateAlbumSheet`, `AlbumPlaceholderPage`, and Timeline/Focus `[RaviaPreview]` hosts.
- Verified all Stage-2 gates (uncommitted in `pt-app/dotnet/`, `RaviaUi` clean at `8b9126e`): `3/3` `pt_ravia_bridge` Rust tests (`clippy` 0 warnings); `15/15` `PtRavia.Tests` (`0 B` GC + `0` `VisualLinter` issues across Home/Timeline/Phone/CompactHeight/Tablet/Desktop, horizontal `<Virtualize>` scroll, FocusView `HeroKey`, `ICanDeactivate`, Inspector mutations, `AlbumsSheet`/`CreateAlbumSheet`, real `pt-engine` SQLite round-trip); `publish-macos` + `smoke-macos` PASS (`0` trim/AOT warnings, `G2` rpath verified via `otool -l`, `9.94 ms` swapchain, `19.99 ms` first frame, `0` idle frames, `84.31 MiB` idle / `82.41 MiB` active Retina, `5.76 MiB` GPU image cache, `G8` programmatic single-theme `O(1) ThemeSwap PASS`, `4.094 ms` Retina, `0 B` GC/120f); `build-ios` Release PASS (`PtRaviaBridge.framework` + `PtAppleBridge.framework` bundled in `PtRavia.iOS.app/Frameworks/`, `0` macOS leaks); `build-android` Release PASS (`0` `XA4301`, `13/13` `arm64-v8a` `.so`s `>= 16 KB` aligned incl. `libpt_ravia_bridge.so` + `libravia_native.so`); `make preview` PASS (`dotnet tool run ravia`, auto-loaded `PtRavia.Core.RaviaThemeTokens`, `12/12` previews `0` lint violations); `fmt-check` PASS; Flutter non-regression `bridge-test` (`304/304`) & `app-analyze` clean; max non-test file `903` LOC.

### 2026-12-09 — Shipped & Published `Ravia 0.1.0-alpha.2` (`G1`–`G8`, `7af5f44`, Actions Run `48381474178`)

- Planned and locked **`Ravia 0.1.0-alpha.2`** **Path A** (**GO** after `plan-critic`) in [`ravia-010-alpha2-gaps.plan.md`](../plans/ravia-010-alpha2-gaps.plan.md) ([review](../plans/ravia-010-alpha2-gaps.review.md)) closing all 8 Perfect Timeline framework gaps **`G1`–`G8`** ([`pt-rewrite-gaps.md`](pt-rewrite-gaps.md)) while preserving `ElementNode == 256 B`, `LayoutBox == 24 B`, `0 B` steady-state GC, and `≤ 1,000` LOC per non-test file.
- Implemented all 5 phases: **`G1`** horizontal `<Virtualize Orientation="Horizontal">` (`Orientation`, `CompensateOffsetX`, `GapColumn`, type-qualified enum literal parsing); **`G2`** `osx`-guarded `-Wl,-rpath,@executable_path` in `Ravia.Rust.targets` & `Ravia.App.targets`; **`G3`** `ViewportInfo.HeightClass` (`WindowHeightClass`: `Compact < 600` / `Standard >= 600`, bit `7` on `BreakpointEpoch`) & computed `LayoutBox.SizeClass`/`HeightClass`; **`G4`** `<Image>`/`<SvgImage>` physical-pixel `DecodeWidth`/`DecodeHeight`/`MaxDecodeEdge` (`ravia_image_decode_fit`, Apple ImageIO + Rust `image` + `resvg`, PNG RGBA8 buffer reuse) + adaptive `BucketedAtlasAllocator` shelf atlas (`1024×1024` `4 MiB` initial, budget-guarded growth to `2048×2048` `16 MiB`); **`G5`** `[assembly: RaviaThemeTokensAttribute]` auto-discovery + `--theme-type` override in `Ravia.Cli preview`; **`G6`** isolated `DOTNET_CLI_HOME` + cold local-tool restore/run gate (`dotnet tool run ravia -- --version`); **`G7`** Android `<EmbeddedNativeLibrary>` for libraries, composable recursive multi-hop iOS `.xcframework`/`DirectPInvoke` propagation (`Ravia.App`, `Ravia.Rust`, `Ravia.Compiler`, `raviaplugin`), `AndroidApplication`/`Exe` native dedup (`0 XA4301`), macOS `~/Library/Android/sdk` discovery in `Ravia.Rust.props`/`Ravia.Native.android-arm64.props`, and `XAJDV7004` docs; **`G8`** `IRaviaScene.EnableThemeToggleKey` + programmatic `O(1)` `SwapThemePalette` in `RaviaApp.SmokeCheck`; plus version bump to `0.1.0-alpha.2`, new Rust/C# tests, and Learn docs + compile-checked `Alpha2Snippets.cs`.
- Converged `spec-auditor` (`Verdict: met`), `ravia-code-review` (`verdict: clear` after fixing 7 Round-1 findings), and `/apply-code-review` (`TryDecodeUnmanagedMemoryStream` `Length - Position` bounds safety + `DecodeCustomSynchronously` `DecodeEncodedSpan` alignment with regression test).
- Verified & published (`7af5f44`): `make ci` PASS (`fmt-check`, `lint` `0` warnings across full `RaviaUi.slnx` + Rust clippy pedantic/nursery, `124/124` `ravia_native` @ `92.70%`, `6/6` `ravia_m6b_fixture` @ `97.60%`, `855/855` C# tests @ `90.03%` merged coverage); `Ravia.Samples.M4b` Release NativeAOT `--smoke-check` PASS (`0` trim/AOT warnings, `47.92 MiB` idle `< 62 MiB`, `4194304 B` adaptive `1024×1024` GPU image atlas, `O(1) ThemeSwap PASS`, `3.421 ms` Retina, `0 B` GC/120f); `make pack` & `make verify-nuget` PASS locally & on GitHub Actions `xcode-27` (`Publish NuGet Packages` run `48381474178` pushed `26/26` `0.1.0-alpha.2` to NuGet.org); `make docs` PASS (`0` warnings, `860` Starlight pages, GitHub Pages deployed); max non-test file `986` LOC.

### 2026-12-09 — Confirmed `0.1.0-alpha.1` Live on NuGet.org (`b5db0ff`) & Completed `M6c.2b.1` Stage 1 in `pt-app/dotnet/` (Paused for `0.1.0-alpha.2` Gaps `G1`–`G8`)

- Fixed `.github/workflows/publish-nuget.yml` (`runs-on: xcode-27`, `maui-mobile` workload, `--skip-gpu-preview`) and `tools/verify-nuget-feed.sh` (`b5db0ff`), then confirmed all **`26/26` `Ravia.*` `0.1.0-alpha.1`** packages live on NuGet.org.
- Planned and locked **`M6c.2b.1`** **Path A** (`D1`–`D10`, **GO** after `plan-critic` + `/implementation-readiness-check`) in [`m6c2b1-pt-ravia-foundation-home-timeline.plan.md`](../plans/m6c2b1-pt-ravia-foundation-home-timeline.plan.md) ([review](../plans/m6c2b1-pt-ravia-foundation-home-timeline.review.md)) establishing side-by-side `~/work/perfecttimeline/code/rust/pt-app/dotnet/` and the **No-Hack Framework Gap Policy** ([`pt-rewrite-gaps.md`](pt-rewrite-gaps.md)).
- Implemented and verified **`M6c.2b.1` Stage 1** (Phases 0–3, uncommitted in `pt-app/dotnet/` + 1-word `"rlib"` in `pt_app/rust/Cargo.toml`): dual-lane `pt_ravia_bridge` (`3/3` Rust tests, clippy pedantic+nursery `0` warnings), `PtRavia.Bridge.{Abstractions,Rust}`, federated Apple `PtAppleBridge.xcframework` + `PtRavia.Bridge.Apple` (`net11.0;net11.0-ios`), federated Android `pt-android-bridge-release.aar` (compiling 9 upstream pure Kotlin files + ML Kit pins) + `PtRavia.Bridge.Android` (`net11.0-android`), Final-2 `PtRavia.Core` (4 variable fonts, Home feature, `GlassPanel`, `PtCoreServicesPlugin`, thin Desktop/iOS/Android heads), and `PtRavia.Tests` (`8/8` pass: `0 B` GC + `0` `VisualLinter` issues across Phone/Tablet/Desktop, reduced-transparency `GlassPanel`, real `pt-engine` SQLite round-trip); `publish-macos` PASS (`0` trim/AOT warnings, `20.97 ms` warmed first frame, `1` draw call, `3.765 ms` Retina, `0 B` GC/120f); `build-ios` & `build-android` Release compile (`0` errors, `13/13` Android `arm64-v8a` `.so`s `16 KB` aligned); Flutter non-regression `make bridge-test` (`304/304`) & `app-analyze` (`No issues found`); `fmt-check` PASS; max non-test file `788` LOC.
- Logged all 8 real-world Ravia framework gaps (**`G1`–`G8`**) in [`doc/roadmap/pt-rewrite-gaps.md`](pt-rewrite-gaps.md) and paused `pt-app/dotnet/` at the Stage-1 checkpoint for the dedicated `RaviaUi` `0.1.0-alpha.2` sprint.

## 8. Prompt for the next session

Copy everything inside the block into a new chat in this repository.

```text
You are continuing work on Ravia UI in this repository.

Start by reading, in this order:
1. AGENTS.md
2. doc/roadmap/progress.md (status, what is next, known issues)
3. doc/roadmap/flutter-parity-parallel-roadmap.md (Flutter-parity M6d–M9 multi-agent roadmap)
4. doc/roadmap/lanes/README.md (single-Mac 5-swimlane coordination rules)
5. doc/roadmap/lanes/lane-a-engine-typography-graphics.md, lane-b-compiler-l10n-web.md, lane-c-controls-richtext-scroll.md, lane-d-hosts-bridges-plugins.md, lane-e-cli-packaging-devtools.md

State: branch main is clean and pushed with ALL of Wave 1 complete — Wave 1A (`M6d`: `C1`+`D1`+`E1`, `a2f7fcb`) and Wave 1B (`M7a.1` `A1` lazy OS font fallback + `M7b.1` `B1` compile-time CLDR `l10n` Source Generator & ICU default fix). `make ci` (148/148 Rust @ 92.70%/97.60%, 923/923 C# @ 90.02%), `make check-rust-mobile`, `make build-mobile`, `make docs` (892 pages), and `make aot-check` all pass. Check `git status` and `git log -n 5` first.

Next task:
1. Land the small Pre-Wave-2 ABI Header Sync (`TextDirection` + per-side border fields on `ElementNode`/`Style` preserving `ElementNode == 256 B` and `0 B` GC) on `main` (required before branching `A2` and `B2`), OR start Wave 2B (`C2` Sliver scroll + Controls v2, `D2` `Maui.Essentials`/Biometrics/macOS multi-window, `E2` `ravia doctor`/`package`) directly since `C2`/`D2`/`E2` do not touch `ElementNode`/`Style` C-ABI.
2. Execute Wave 2 with Coordinator-managed isolated worktrees, cross-model `plan-critique-loop` + `/implementation-readiness-check` (GO), dual-model `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`), and mandatory interactive `samples/` showcases.

Rules: follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, ≤ 1,000 LOC per non-test file); run `dotnet build-server shutdown` after serial gates; do not commit or push `main` without explicit user confirmation.
```
