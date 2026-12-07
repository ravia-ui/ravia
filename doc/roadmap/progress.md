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
| **Updated** | 2026-12-07 (**`M5c.3c`** `Ravia.MapLibre` MapLibre GL JS Parity Tier 3 shipped & pushed at `9ff4a88`, completing all of `M5c`; **`M5d`** `Ravia.A2Ui` next — final `M5` slice) |
| **Branch** | `main` |
| **Last commit** | `9ff4a88` Implement offline region management and enhance terrain features in MapLibre |
| **Uncommitted** | `doc/roadmap/` + `doc/plans/m5c3c-maplibre-tier3-parity.plan.md` post-commit handoff sync only (working tree was clean at `9ff4a88`). |
| **Current milestone** | **M5 🟡 In progress** ([`m5.md`](milestones/m5.md): §0 forks `R1`–`R10` locked; `M5a.1` ✅ `43480e7`; `M5a.2` ✅ `7210ca5`/`4b990bd`; `M5b.1` ✅ `6048b90`/`0c8c2ca`; `M5b.2` ✅ `d809e8b`/`22e64a0`; `M5c.1` ✅ `f0073e9`; `M5c.2` ✅ `77527cc`/`a7b67b4`; `M5c.3a` ✅ `d4a9a78`; `M5c.3b` ✅ `71291e6`/`f63f9a6`; **`M5c.3c`** ✅ `9ff4a88`; **`M5d`** next). |
| **Next step** | Plan & implement **`M5d`** (`Ravia.A2Ui` — A2UI v1.0 Generative UI Renderer, final slice of `M5`) using `plan-critique-loop` per locked `R9` ([`m5.md`](milestones/m5.md) §0–§2), then close out `M5` and draft `doc/roadmap/milestones/m6.md` against `pt_app` & `pt-engine`. |
| **Tests** | At `9ff4a88` (`M5c.3c`): `make ci` PASS (`fmt-check` clean, `lint` `0` C# compiler/analyzer/trim/AOT warnings & `0` Rust Clippy `pedantic`/`nursery` warnings, `694/694` C# tests [`463` `Ravia.Tests`, `183` `Ravia.Compiler.Tests`, `48` `Ravia.LanguageServer.Tests`] at `90.06%` merged line coverage [`90,761/100,775`], `111/111` Rust tests at `92.25%` line / `95.10%` function coverage); `65/65` targeted `M5c2`+`M5c3a`+`M5c3b`+`M5c3c` unit/component tests PASS (including `0 B` steady-state GC across open `<MapPopup>` + pan/fling inertia + keyboard nav + `0` idle demands); `RAVIA_LIVE_MAP_TESTS=1` live Spotgide tests `5/5` PASS; `make docs` PASS (`0` DocFX warnings, `664` Starlight pages built); Release NativeAOT `Ravia.Samples.M5c2` (`osx-arm64`) publish `0` trim/AOT warnings + `--warmup-shader-cache` exit `0` + `--smoke-check` PASS (`variedPixels=512`, `idleDemands=0`, `steadyStateGc=0 B`, `40.4 ms` native init/dispose); `spec-auditor` (`Verdict: met`) and `ravia-code-review` (`verdict: clear`) converged; `0` edits in `src/Ravia/` or `native/ravia_native/`; `0` non-test files `> 1,000` LOC (max: `NativeMapLibreEngine.Parity.cs` at `947` LOC). |
| **Quality gate** | `make ci` (plus `make aot-check` and `make docs` on AOT/API/doc changes) |

## 2. Milestones

| Milestone | Status |
|---|---|
| Design documentation (`doc/01`–`doc/05`, `doc/roadmap/`) | ✅ Done (unified roadmap v1.11 2026-12-06; detailed plans/trackers through `M5`, `M6`–`M7` outlined against `pt_app`, `Spotgide-Blazor` & `gastro-support` reference benchmarks) |
| **M0** Walking skeleton | ✅ Done (`b6674ec`; [plan](../plans/m0-walking-skeleton.plan.md)) |
| **M1** Roslyn `.razor` compiler & reactive core | ✅ Done (`febfc1d`; [M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) |
| **M2** Core controls, macOS bridge, bare mobile hosts & `.ravia` LSP | ✅ Done (`3c159f5`, `f63de74`, `5c178e4`, `3799010`, `202abdc`; [M2a](../plans/m2a-core-controls.plan.md), [M2a2](../plans/m2a2-images-and-ime.plan.md), [M2b](../plans/m2b.plan.md), [M2c](../plans/m2c.plan.md), [LSP/Rider](../plans/ravia-lsp-rider.plan.md)) |
| **M3** `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments | ✅ Done — [details](milestones/m3.md) (`M3a` `1a21701`/`9fb86fb` ✅, `M3b` `6597ec8` ✅, `M3b.2` `0e20134` ✅) |
| **M4** Blazor app DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries | ✅ Done — [details](milestones/m4.md) (`c562a8a`, `314a474`, `847c48e`, `e501168`, `de4d8f4`, `2a861d7`, `751d045`, `83d5b2b`, `5eaad46`, `65034ba`) |
| **M5** Studio canvas, variable fonts, 2D `<Canvas>`, gestures, `Ravia.Maps` & `Ravia.A2Ui` | 🟡 In progress — [details](milestones/m5.md) (`§0` locked `R1`–`R10`, `R8` Path 1; `M5a.1` ✅ `43480e7`; `M5a.2` ✅ `7210ca5`/`4b990bd`; `M5b.1` ✅ `6048b90`/`0c8c2ca`; `M5b.2` ✅ `d809e8b`/`22e64a0`; `M5c.1` ✅ `f0073e9`; `M5c.2` ✅ `77527cc`/`a7b67b4`; `M5c.3a` ✅ `d4a9a78`; `M5c.3b` ✅ `71291e6`/`f63f9a6`; `M5c.3c` ✅ `9ff4a88`; `M5d` next) |
| **M6** Extensible `Ravia.Bridge`, Native Swift/Kotlin/Rust Plugins & `pt_app` rewrite | ⬜ Outline only — needs `milestones/m6.md` grounded against `pt_app` & `pt-engine` before starting |
| **M7** Windows/Linux desktop hosts & Phase-2 Web | ⬜ Outline only — needs `milestones/m7.md` before starting |

Milestone scope and "done when": [`doc/roadmap/roadmap.md`](roadmap.md).

## 3. Done

### Documentation (in `doc/` and `learn/`)

- [x] Core architecture & vision docs (`doc/01`–`doc/05`, [`doc/README.md`](../README.md))
- [x] Unified roadmap v1.11 (`M0`–`M7`, anchored to three real-world benchmarks — `pt_app` Flutter+Rust, `Spotgide-Blazor` Blazor+MAUI+Web, and `gastro-support` Flutter+ASP.NET Core .NET 11 — covering multi-platform templates / `.ravia` debugging / `[RaviaPreview]`, unified `IRaviaDriver` live-app E2E & Live Visual Tree/MCP tooling, 5-layer zero-GC UI animations, tablet-first progressive/responsive layouts, 4-tier external `.ravia` component library & Swift/Kotlin/Rust native plugin ecosystem, `Ravia.MapLibre` core + MapLibre GL JS parity `M5c.3`, `<DataGrid>`, `<SelectionArea>`, `<SvgImage>`, color emoji / `<RichText>` / gradients, `IWebAuthenticator` / deep links / `IPrintService`, and `M5d` `Ravia.A2Ui` v1.0 generative UI renderer) ([`roadmap.md`](roadmap.md))
- [x] Ravia UI Learn documentation site (`learn/`, DocFX + Astro Starlight + compile-checked `learn/snippets/`, `f63de74`)

### Milestone details

Shipped & active milestone detail lives in [`milestones/`](milestones/) and locked plans live in [`../plans/`](../plans/):

- **M0 — Walking skeleton:** ✅ `b6674ec` ([plan](../plans/m0-walking-skeleton.plan.md)) — macOS `wgpu` Metal host, 4 MB Ping-Pong `FrameArena`, `taffy` Flexbox, single-pass SDF + glyph atlas, NativeAOT `< 35 MB`, `0 B` GC
- **M1 — `.razor` compiler & reactive core:** ✅ `febfc1d` ([M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) — Roslyn `IIncrementalGenerator`, compile-time Tailwind, `ComponentHost`, subtree memoization, `Debug` Hot Reload, spring animations
- **M2 — Core controls, macOS bridge, mobile hosts & `.ravia` LSP:** ✅ `3c159f5`, `5c178e4`, `3799010`, `202abdc` — `<ScrollView>`, `<Virtualize>`, `<Popover>`, `<Tooltip>`, `<TextInput>` + IME, `<Image>` LRU, macOS `Ravia.Bridge` + VoiceOver, bare iOS/Android hosts + `Ravia.Bridge.MauiEssentials` + safe areas, `.ravia` extension + `Ravia.LanguageServer` + Rider plugin
- **M3 — `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments:** ✅ `1a21701`, `9fb86fb`, `6597ec8`, `0e20134` ([`m3.md`](milestones/m3.md)) — `<GpuViewport>`, zero-copy YUV `<VideoSurface>` + `<NativeHost>` DRM underlay, zero-GC `RenderFragment` / `RenderFragment<TContext>`, 50-bit `StyleOverride`, blittable `UiCommand`, and built-in `<Video>` / `<VideoScrubber>` controls
- **M4 — Blazor App DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries:** ✅ `c562a8a`..`65034ba` ([`m4.md`](milestones/m4.md)) — dynamic `Style`, `#line` `.ravia` breakpoints, `[CascadingParameter]`, responsive `sm:`–`xl:` + `ViewportInfo`/`BreakpointEpoch`, `Observe(...)`, `@bind`, post-layout GPU `VisualEffect` transitions, CSS Grid, `<Icon>`, SDF tap-ripple, `<AnimatedPresence>`, `<TextArea>`, `Ravia.Navigation` + leave guards + nested shells, 16 `Ravia.Controls` + `<Form>`, `Ravia.Testing` (`IRaviaDriver`, `RaviaTestHost`, `VisualLinter`), `Ravia.Diagnostics` + MCP + `RaviaRemoteDriver`, `Ravia.App` + `Ravia.Templates` (`dotnet new ravia` & `ravialib`) + `[RaviaPreview]` + `src/Ravia.Cli`, `_Imports.ravia`, `[assembly: RaviaAssetPackage]`, custom `@theme` + GPU `/opacity`, compile-time Constructor DI & `[RaviaScoped]`, reactive `ILocalization`, and NuGet `.xml` LSP docs

## 4. Next

The active milestone's remaining steps live in its progress file; this list holds only the next one or two concrete steps.

- [ ] **Plan & implement `M5d` (`Ravia.A2Ui` — A2UI v1.0 Generative UI Renderer, final slice of `M5`)** using `plan-critique-loop` per locked `R9` ([`m5.md`](milestones/m5.md) §0–§2): opt-in pure `net11.0` `src/Ravia.A2Ui` + `Ravia.A2Ui.Generators`, NativeAOT `[JsonSerializable]` A2UI v1.0 stream engine, RFC 6901 JSON Pointer reactive 1-way/2-way `@path` bindings (`0 B` steady-state GC), 18 Basic Catalog components, `@checks`/`@accessibility`, `<A2UiSurface>`, and `[A2UiCatalogComponent]` custom catalog binder + JSON Schema manifest generation.
- [ ] Close out **`M5`** and draft `doc/roadmap/milestones/m6.md` grounded against `pt_app` & `pt-engine` before starting `M6`.

## 5. Known issues and open points

Issues that affect day-to-day work now. Cross-milestone items deferred to `M5`–`M7` and public release live in [`known-issues-later.md`](known-issues-later.md).

| Item | Notes |
|---|---|
| `M0` & `M2b` NativeAOT idle `phys_footprint` on macOS (`make aot-check`) | `Ravia.Samples.M0` fluctuates around `33.13–35.31 MiB` vs its `35.00 MiB` gate depending on macOS WindowServer/Metal state (while passing `0` warnings, `0 B` GC, `0` idle frames, `1.55 ms` mean Retina frame time; `M3b` improved to `49.74–51.44 MiB < 56 MiB`). `M2b` (`MacOsBridge.CreateDefault` + `NSApplication.mainMenu`) previously measured `39.86 MiB` vs `35 MiB`. Profile `M0` with `vmmap -summary` before adjusting gates or trimming baseline allocations. |
| Mobile `.NET` SDK paths in JetBrains Rider (`RaviaUi.slnx`) | `Ravia.Host.iOS`, `Ravia.Host.Android`, `Ravia.Bridge.MauiEssentials`, and `Ravia.Samples.M2c.{iOS,Android}` build directly in `RaviaUi.slnx` (`net11.0-ios` Xcode `27.2`, `net11.0-android` API `37.0`). In Rider, ensure *Settings → Build, Execution, Deployment → Android* points to `~/Library/Android/sdk` and *Apple Platforms* points to `/Applications/Xcode-27.2.0.app`. |
| NuGet `Ravia` / `Ravia.*` name reservation | Reminder from `doc/05`: publish an alpha placeholder and reserve the `Ravia.*` package prefix on NuGet.org before public announcement (tracked for `M6c` or earlier at user discretion). |

## 6. Working locally

Standard commands from the repository root (`make help` lists every target):

- `make ci` — full gate (`fmt-check`, `lint`, `coverage` ≥ 90% C# & Rust, `0 B` GC checks)
- `make aot-check` — Release `PublishAot=true` verification
- `make docs` — DocFX metadata + Astro Starlight + compile-checked `learn/snippets/`
- `make check-rust-mobile` — cross-check `native/ravia_native` for iOS, iOS Simulator, and Android

## 7. Session log

### 2026-12-07 — Shipped & pushed `M5c.3c` (`Ravia.MapLibre` MapLibre GL JS Parity Tier 3, `9ff4a88` — Completing All of `M5c`)

- Planned and locked **`M5c.3c`** **Path A** (`D1`–`D8`, **GO** after `plan-critic` + `implementation-readiness-check`) in [`m5c3c-maplibre-tier3-parity.plan.md`](../plans/m5c3c-maplibre-tier3-parity.plan.md) with `0` edits in `native/ravia_native/` and `0` edits in `src/Ravia/`, and compiler-verified (`clang -std=c23`) all 13 Tier 3 `maplibre-native-c` `v0.202612.2` structs and 16 P/Invokes.
- Implemented all Tier 3 parity features across `src/Ravia.MapLibre/` (proactive extractions `OwnedRgbaBuffer.cs`, `MapLibreNativeCallbacks.Transforms.cs`, `MapLibreView.Tier3.cs`; full 11-op offline region lifecycle with `TilePyramid`/`Geometry`, nullable `Get` handling `NotFound -> null`, `ValueSize`-strided `List`/`Merge`, cache DB `Clear`/`Invalidate`/`Pack`/`Reset`, ambient cache size limit, instance + guarded global network status, and dedicated zero-boxing offline queues with `0.0%` idle CPU & zero `RequestDemand()`/`NotifyChanged()`; kinetic pan fling inertia via `MlnUnitBezier (0.25, 1, 0.5, 1)`, 100 ms hold guard, instant `PointerDown` cancel, and unbroken `UserGesture` lifecycle in `MapCameraLifecycleTracker`; keyboard navigation with arrow pan, `Equal`/`Minus` zoom, `Shift+Arrows` rotate/pitch, `Escape`, `Ctrl`/`Alt`/`Meta` ignore, and stateless `e.KeyCode != 0` click guard; 3D `AddRasterDemSourceAsync` + `Set/GetTerrainAsync`/`Set/GetSkyAsync`/`Set/GetLightAsync` with `"null"u8` reset & pre-style FIFO buffering + `MlnMapOptions` skirt/drape memory options; ephemeral `MLN_MAP_MODE_STATIC` `RequestStillImageAsync` + zero-LOH `MapStillImage` + RFC 2083 fixed-32 KiB `ChunkedIdatStream` zero-LOH streaming PNG encoder; zero-GC GPU-projected `<MapPopup>` with auto-flip, clamping, optional SDF tip, close button, click swallow, `CloseOnMapClick`/`CloseOnEscape`, and globe occlusion; full `MockMapLibreEngine` & `UnavailableMapLibreEngine` parity), expanded `samples/Ravia.Samples.M5c2`, updated Learn docs + compile-checked snippets, and added 10 new `M5c3c` unit/component/native tests + live Spotgide Tier 3 test.
- Converged `ravia-code-review` (`verdict: clear`, locking `StillImageJob` synchronous handle dispatch + `RenderSessionDispose`/`MapDispose` under `_handleLock` before `UnregisterStillImageJob` and `RuntimeDispose`, replacing unbounded `MemoryStream` IDAT buffering with fixed 32 KiB SOH `ChunkedIdatStream`, and tightening `ScaleFactor == 0f` inheritance) and `spec-auditor` (`Verdict: met`, adding Must-Fail #3 `0` `NotifyChanged()` + `Cancelled`, #7 non-zero mismatched static-map event filtering + concurrent teardown race, and #8 `<MapPopup>` GPU `VisualEffect` pan reposition / `0` relayout assertions).
- Verified `make ci` PASS (`694/694` C# tests @ `90.06%` [`90,761/100,775`], `111/111` Rust tests @ `92.25%` line / `95.10%` fn, `0` warnings), `65/65` `M5c2`+`M5c3` unit/component tests (`0 B` steady-state GC), `5/5` live Spotgide tests (`614 ms` live Tier 3 snapshot/sky/light/cache/network), `make docs` PASS (`0` DocFX warnings, `664` Starlight pages), Release NativeAOT `Ravia.Samples.M5c2` (`0` trim/AOT warnings, `--warmup-shader-cache` exit `0`, `--smoke-check` PASS `variedPixels=512` / `idleDemands=0` / `steadyStateGc=0 B` / `40.4 ms`), and all non-test files `≤ 1,000` LOC (max `947`). Committed & pushed on `main` (`9ff4a88`).

### 2026-12-07 — Shipped & pushed `M5c.3b` (`Ravia.MapLibre` MapLibre GL JS Parity Tier 2, `71291e6`, `f63f9a6`)

- Planned and locked **`M5c.3b`** **Path A** (`D1`–`D10`, **GO** after `plan-critic` + `implementation-readiness-check`) in [`m5c3b-maplibre-tier2-parity.plan.md`](../plans/m5c3b-maplibre-tier2-parity.plan.md) with `0` edits in `native/ravia_native/` and `0` edits in `src/Ravia/`, and compiler-verified (`clang -std=c23`) all 19 Tier 2 `maplibre-native-c` `v0.202612.2` structs and 22 P/Invokes.
- Implemented all Tier 2 parity features across `src/Ravia.MapLibre/` (proactive extractions `MockMapLibreEngine.Rendering.cs` & `NativeMapLibreEngine.Session.cs`; GeoJSON clustering `MapGeoJsonSourceOptions` + FIFO `Add`+`SetData` + fixed-options guard + `AlreadyExists` fallback + `GetClusterChildrenAsync`/`GetClusterLeavesAsync`/`GetClusterExpansionZoomAsync`; `QuerySourceFeaturesAsync` gated on strict `_deferredSessionQueries` + filtered `QueryRenderedFeatures*Async` + AOT-safe `MapLibreFilterEvaluator`; custom sprites `AddImageAsync`/`RemoveImageAsync`/`HasImageAsync`/`OnStyleImageMissing` + 4-corner `MapImageQuad` overlays with `NativeMemory`-backed zero-LOH `OwnedRgbaBuffer` freed on flush/cancel/fault/dispose; declarative `HttpHeaderRules`/`UrlQueryRules` + dynamic `HttpHeaderTransform`/`UrlTransform` callbacks dispatched before `RuntimeCreateMap` with lock-serialized `TransformCallbackSlot` + `release_user_data` lifetime safety; `OnSourceData` with `0.0%` idle CPU & zero `NotifyChanged()`; `MapEdgeInsets` `CameraPadding` + `SetPadding` + per-transition padding + `FitBounds` margin-vs-padding split + `<MapLibreView CameraPadding />`; full `MockMapLibreEngine` & `UnavailableMapLibreEngine` parity), expanded `samples/Ravia.Samples.M5c2`, updated Learn docs + compile-checked snippets, and added 12 new `M5c3b` unit/component/native tests + live Spotgide Tier 2 test.
- Converged `spec-auditor` (`Verdict: met`, strengthening Must-Fail #1 `0 B` GC window with `host.Pump()` + `CameraPadding` toggle + delta move-count check and Must-Fail #6 pre-`MapReady` `_deferredPadding` assertion) and `ravia-code-review` (`verdict: clear`, adding `s_transformLock` against `DeactivateTransformSlot` TOCTOU races, moving `DeactivateTransformSlotsOnDispose()` inside `_runtimeLock`, adding `try/catch` completion-slot cleanup on `dispatch` exceptions, and updating pre-`MapReady` `FitBounds` padding when `SetPadding` follows).
- Verified `make ci` PASS (`683/683` C# tests @ `90.07%` [`88,230/97,961`], `111/111` Rust tests @ `92.25%` line / `95.10%` fn, `0` warnings), `54/54` `M5c2`+`M5c3a`+`M5c3b` unit/component tests (`0 B` steady-state GC), `4/4` live Spotgide tests, `make docs` PASS (`0` DocFX warnings, `642` Starlight pages), Release NativeAOT `Ravia.Samples.M5c2` (`0` trim/AOT warnings, `--warmup-shader-cache` exit `0`, `--smoke-check` PASS `variedPixels=512` / `idleDemands=0` / `steadyStateGc=0 B` / `48.2 ms`), external review fixes (recursive mock cluster child ID table + iterative `O(P*T)` glob DP), and all non-test files `≤ 1,000` LOC (max `942`). Committed & pushed on `main` (`71291e6`).

### 2026-12-07 — Shipped & pushed `M5c.3a` (`Ravia.MapLibre` MapLibre GL JS Parity Tier 1, `d4a9a78`)

- Sub-sliced `M5c.3` into `M5c.3a` (Tier 1) → `M5c.3b` (Tier 2) → `M5c.3c` (Tier 3), locked **`M5c.3a`** **Path A** (`D1`–`D10`, **GO**) in [`m5c3a-maplibre-tier1-parity.plan.md`](../plans/m5c3a-maplibre-tier1-parity.plan.md) with `0` Rust/C-ABI changes and compiler-verified (`clang -std=c23`) all 8 new `maplibre-native-c` `v0.202612.2` structs.
- Implemented all Tier 1 parity features across `src/Ravia/` (minimal zero-ABI hygiene: `FrameBuilder.EnqueuePostPruneCallback`, synthetic gesture-cancel `isRepeat: true`, post-pan hover restore), `src/Ravia.MapLibre/` (zero-GC `IMapLibreViewEventSink` dual event surface with `<MapLibreView>` callbacks + 16 programmatic `MapLibreController` events, post-acquire `MapCameraLifecycleTracker` + deferred post-acquire `MapIdle`, right-click `OnContextMenu` vs. 4 pt right-drag 3D rotate coexistence, single-fire `OnLoad`/`IsLoaded`, post-prune `OnResize`, 6 interaction toggles, `GetBoundsAsync`/`SetBounds`/`CameraForBoundsAsync`, runtime layer/source mutation & `ListLayersAsync`/`ListSourcesAsync`, non-boxing `MapFeatureId` + feature-state APIs, zero-boxing post-dispatch native cancellation + `MlnStatus.Cancelled` mapping, `MockMapLibreEngine` & `UnavailableMapLibreEngine` parity), `samples/Ravia.Samples.M5c2` (expanded in place + fixed missing `--warmup-shader-cache` handler in `Program.cs`), Learn docs + compile-checked snippets, and 8 blocking Must-Fail + live Spotgide tests.
- Converged `spec-auditor` (`Verdict: met`), `ravia-code-review` (`verdict: clear`, fixing mid-gesture toggle/unmount/Shift-tilt lifecycle leaks, post-acquire `MapIdle` ordering, undersized `ValueSize` guards, nav-button & outside-viewport drag-release `OnMouseLeave`, `MockMapLibreEngine` `_pendingLoadedEvent`/`CancelAnimations`, and zero-GC delta counters), and 2 external review passes (`apply-code-review`: post-dispatch native cancellation + slot reclamation, `UnavailableMapLibreEngine` token checks, live `MlnStatus.Cancelled` mapping, and `ForwardCompletionAsync` token forwarding).
- Verified `make ci` PASS (`670/670` C# tests @ `90.03%`, `111/111` Rust tests @ `92.25%` line / `95.10%` fn, `0` warnings), `41/41` `M5c2`+`M5c3a` unit tests (`0 B` steady-state GC), `3/3` live Spotgide tests, `make docs` PASS (`0` warnings, `623` Starlight pages), Release NativeAOT `Ravia.Samples.M5c2` (`0` trim/AOT warnings, `--warmup-shader-cache` exit `0`, `--smoke-check` PASS `variedPixels=505` / `idleDemands=0` / `steadyStateGc=0 B` / `75.3 ms`), and all non-test files `≤ 1,000` LOC (max `972`). Committed & pushed on `main` (`d4a9a78`).

### 2026-12-06 — Shipped & pushed `M5c.2` (`Ravia.MapLibre` Native Vector & 3D Globe Maps via `maplibre-native-c` + `<GpuViewport>`, `77527cc`, `a7b67b4`) & Queued `M5c.3`

- Planned, locked, and implemented **`M5c.2`** ([`m5c2-ravia-maplibre.plan.md`](../plans/m5c2-ravia-maplibre.plan.md), `R8` Path 1): external RGBA GPU texture import in `ravia_native`'s `<GpuViewport>` (`MTLTexture`/`IOSurface` zero-copy + `VIEWPORT_FLAG_PIXEL_CENTERED` / `GpuViewportFlags.PixelCentered` 1:1 physical-pixel crop-on-resize + RGBA8 fallback), opt-in `src/Ravia.MapLibre` wrapping pinned `maplibre-native-c` (`v0.202612.2`), live vector + 3D globe rendering of Spotgide (`https://maps.spotgide.com/styles/Spotgide/style.json`), dynamic GeoJSON/vector sources & layers, `QueryRenderedFeatures`, `FlyTo`/`FitBounds`/`ResetNorth`/`TogglePitch`/`ZoomBy`, right-click 3D pitch/bearing drag & `MapLibreNavigationControl`, frame-exact `.ravia` `<MapMarker>` overlays via `mln_render_session_projection_create`, `samples/Ravia.Samples.M5c2`, deterministic headless `MockMapLibreEngine`, and Learn docs + compile-checked snippets.
- Resolved live macOS UX and memory issues: eliminated resize squeeze/pin drift via `PixelCentered` 1:1 crop + matching projection offsets, centered globe projection, and bounded native VRAM/heap growth (`TileCacheEnabled=false`, `PrefetchZoomDelta=1`, `MaxAmbientCacheBytes=16 MiB`, `AutoReduceMemoryOnIdle=true`, idle `ReduceMemoryUse` + Apple `malloc_zone_pressure_relief(0, 0)`).
- Converged `ravia-code-review`, `spec-auditor`, and 3 external review rounds (`apply-code-review`): deferred pre-ready `FitBounds`, session-recovery readback/attach-epoch isolation (`_readbackEpoch`, `_sessionAttachEpoch`), uniform generation-tagged static callback pools (`s_engines`, `s_completionSlots`, `s_retireSlots`), pending-completion teardown before unregister, and explicit `MapLibreNativeLoader.EnsureResolverRegistered()` removing the `CA2255` suppression. Added **`M5c.3`** (MapLibre GL JS Parity Tiers 1–3) to `roadmap.md` (`v1.11`), `m5.md`, and `progress.md`.
- Verified `make ci` PASS (`652/652` C# tests @ `90.05%`, `111/111` Rust tests @ `92.25%` line / `95.10%` fn, `0` warnings), `23/23` `M5c2` unit + live Spotgide tests, `make docs` PASS (`0` warnings, `612` Starlight pages), Release NativeAOT `Ravia.Samples.M5c2` (`0` trim/AOT warnings) + `--smoke-check` PASS (`variedPixels=498`, `idleDemands=0`, `steadyStateGc=0 B`, `58.3 ms`), and all non-test files `≤ 1,000` LOC. Committed & pushed on `main` (`77527cc`, `a7b67b4`).

### 2026-12-06 — Shipped & pushed `M5c.1` (`Ravia.Maps` 2D Slippy Map, GPX Polylines, `.ravia` Markers & Offscreen Export, `f0073e9`) & Locked `M5c.2` `R8` to Path 1 (`maplibre-native-c` + `<GpuViewport>`)

- Planned and locked `M5c.1` **Path A** (`D1`–`D12`, **GO**) in [`m5c1-ravia-maps.plan.md`](../plans/m5c1-ravia-maps.plan.md) after `plan-critic` + `implementation-readiness-check` (`0` Rust/C ABI changes).
- Implemented all 5 `M5c.1` phases: core `OnWheel` (`UiEventKind.Wheel = 41`, `AcceptsWheel(slotId, modifiers)` + scroll-bubble isolation), `<MapView>`/`<MapMarker>` compiler/LSP unlock, stateless zero-LOH `ICustomImageLoader` + `ImageCacheManager.Custom.cs` (`InvalidateCustomOwner` purging queued work + `_completions`), `RaviaOffscreenRenderer.MaxLayoutSettlePasses = 5`, `RaviaTestHost.SendWheelAsync`; pure `net11.0` `src/Ravia.Maps` (double-precision `WebMercatorProjection`, antimeridian-aware `GeoBounds` & `FitBounds`, observable `MapController` + `PrefetchViewportAsync`, XXE-safe depth-scoped `GpxParser`, zero-GC Liang-Barsky + Douglas-Peucker `PolylineSimplifier` w/ 2× casing budget, cancellation-preserving bounded LRU `DiskMapTileCache` & `MemoryMapTileCache`, `{z}/{x}/{y}{r}` `HttpMapTileSource` + Spotgide preset + zero-LOH `ProceduralMapTileSource`, token-fenced 4-level ancestor-fallback `MapTilePipeline`, `<MapView>`, `<MapMarker>`, `<MapThumbnailPin>`); `M5c1MapsPage.ravia` + `[RaviaPreview("M5c1Maps")]`; tests & Learn guide + snippets.
- Converged `ravia-code-review` (`verdict: clear`, fixing stale-completion handle race via rotated `_ownerToken` + `_completions` purge, zero-LOH `UnmanagedByteBuffer` in `ProceduralMapTileSource`, 2× casing budget, lazy tracked-byte disk pruning, NaN/`±world` polyline run splits, GPX depth scoping, unwrapped `180°` `FitBounds`), `spec-auditor` (`Verdict: met`), and external review (antimeridian `GeoBounds`/`FitBounds` shortest-arc + cancellation semantics in `DiskMapTileCache`/`HttpMapTileSource`). Investigated Kraków label clipping (confirmed server-side TileServer-GL `tileMargin=0` on `maps.spotgide.com` raster PNGs) and locked `R8` for `M5c.2` (`Ravia.MapLibre`) to **Path 1 (`maplibre-native-c` + `<GpuViewport>` shared texture)**.
- Verified `make ci` PASS (`629/629` C# tests @ `90.09%`, `107/107` Rust tests @ `91.99%`, `0` warnings), `make check-rust-mobile` PASS, `make docs` PASS (`0` warnings, `542` API / `588` Starlight pages), `ravia preview --fail-on-lint` PASS (`8/8` across `260×700`/phone/tablet/desktop × light/dark), Release NativeAOT `Ravia.Samples.M4b` publish (`0` trim/AOT warnings, `15.51 MB`, `30.53 ms` first frame, `2.792 ms` mean Retina, `0 B` GC / 120f, `0` live idle frames), and all non-test files `≤ 986` LOC. Committed & pushed on `main` (`f0073e9`).

## 8. Prompt for the next session

Copy everything inside the block into a new chat in this repository.

```text
You are continuing work on Ravia UI in this repository.

Start by reading, in this order:
1. AGENTS.md
2. doc/roadmap/progress.md (status, what is next, known issues)
3. doc/roadmap/roadmap.md (unified M0–M7 scope and done-when, especially §M5)
4. doc/roadmap/milestones/m5.md (locked M5 §0 forks R1–R10, shipped M5a.1–M5c.3c, and upcoming M5d)

State: branch main, last commit 9ff4a88 (Implement offline region management and enhance terrain features in MapLibre — shipping M5c.3c Tier 3 parity and completing all of M5c for Ravia.MapLibre). M0–M4, M5a.1 (43480e7), M5a.2 (7210ca5/4b990bd), M5b.1 (6048b90/0c8c2ca), M5b.2 (d809e8b/22e64a0), M5c.1 (f0073e9), M5c.2 (77527cc/a7b67b4), M5c.3a (d4a9a78), M5c.3b (71291e6/f63f9a6), and M5c.3c (9ff4a88) are complete & verified (make ci: 694/694 C# @ 90.06%, 111/111 Rust @ 92.25% line / 95.10% fn, 0 warnings; 65/65 M5c2+M5c3 unit/component + 5/5 live Spotgide tests; make docs 0 warnings / 664 Starlight pages; Release NativeAOT Ravia.Samples.M5c2 0 trim/AOT warnings + --warmup-shader-cache exit 0 + --smoke-check PASS variedPixels=512 / idleDemands=0 / steadyStateGc=0 B / 40.4 ms; spec-auditor met, ravia-code-review clear; 0 edits in src/Ravia/ or native/ravia_native/; all non-test files <= 947 LOC). Check git status and git log first (doc/roadmap/ post-commit handoff sync may still be uncommitted).

Next task:
- Plan and implement **`M5d`** (`Ravia.A2Ui` — A2UI v1.0 Generative UI Renderer, final slice of `M5`) using `plan-critique-loop` against `doc/roadmap/milestones/m5.md` §0 `R9` & §1–§2:
  - Opt-in pure `net11.0` `src/Ravia.A2Ui` (+ `Ravia.A2Ui.Generators` Roslyn source generator for `[A2UiCatalogComponent]` reflection-free `Utf8JsonReader` prop binders & static JSON Schema catalog manifests, alongside explicit `IA2UiComponentBinder` + `A2UiCatalogBuilder`).
  - Transport-agnostic NativeAOT `[JsonSerializable]` A2UI v1.0 stream engine (`createSurface`, `updateComponents`, `updateDataModel`, `deleteSurface`, `callRendererFunction`, `userAction`, `callAgentFunction`), flat indexed `A2UiSurfaceState` + RFC 6901 JSON Pointer 1-way/2-way bindings (`0 B` steady-state GC), full Basic Catalog (18 components), built-in formatting/logic functions & `@checks` validation, `@accessibility` mapping, and `<A2UiSurface>`.
- After `M5d` ships and `M5` closes, draft `doc/roadmap/milestones/m6.md` grounded against `pt_app` & `pt-engine` before starting `M6`.

Rules: follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, ≤ 1,000 LOC per non-test file, and RVIA1001 no `out` discards on [MaybeNullWhen] non-nullable reference parameters); do not commit or push unless I ask; use the session-handoff skill to update doc/roadmap/ when a slice or session wraps up.
```
