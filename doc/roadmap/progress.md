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
| **Updated** | 2026-12-04 (`M4d.2` `Ravia.App` MSBuild props/targets, `Ravia.Templates` `dotnet new ravia` single-project & `--split`, `[RaviaPreview]` + `@attribute [...]` compiler/LSP hook, `RaviaPreviewRunner` + `PreviewRedlineRenderer`, and unified `src/Ravia.Cli` committed on `main` in `5eaad46`) |
| **Branch** | `main` |
| **Last commit** | `5eaad46` Add initial project structure for RaviaStarterApp with multi-platform support (`M4d.2`) |
| **Uncommitted** | Tracker updates in `doc/roadmap/` (`progress.md`, `roadmap.md`, `milestones/m4.md`, `known-issues-later.md`) recording `M4d.2` commit `5eaad46`. |
| **Current milestone** | **M4 — Blazor App Ergonomics, Responsive Layouts, Navigation, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries: 🟡 In progress** ([`m4.md`](milestones/m4.md): `§0` `R1`–`R11` locked ✅; `M4a.1` ✅ `c562a8a`; `M4a.2` ✅ `314a474`; `M4b.1` ✅ `847c48e`; `M4b.2a` ✅ `e501168`; `M4b.2b` ✅ `de4d8f4`; `M4b.3` ✅ `2a861d7`; `M4c` ✅ `751d045`; `M4d.1` ✅ `83d5b2b`; `M4d.2` ✅ `5eaad46`; `M4e` final `M4` slice next). **M0**–**M3** ✅ Done. |
| **Next step** | Plan **M4e** (Portable `.ravia` Component Libraries & App Compiler DX: `_Imports.ravia` / `<RaviaUsing>`, `[assembly: RaviaAssetPackage]` + `asset://{PackageId}/...` with `RAV021`, custom `@theme` / `ravia.theme.json` + `/opacity` + `bg-[#...]`, zero-reflection compile-time Constructor DI & `@inject`/`[Inject]`, reactive `ILocalization`, NuGet `.xml` LSP docs, and `dotnet new ravialib` dogfooded against `Ravia.Controls`) with `plan-critique-loop` |
| **Tests** | At `M4d.2` (`5eaad46`): `make ci` PASS (`fmt-check` clean, `lint` `0` warnings across all 34 C#/iOS/Android projects + Rust `clippy` pedantic/nursery clean, `485/485` C# tests [`307` `Ravia.Tests`, `136` `Ravia.Compiler.Tests`, `42` `Ravia.LanguageServer.Tests`] at `90.13%` merged line coverage [`59,128/65,600`], `78/78` Rust tests at `92.36%` line coverage [`14,165/15,247`]); `make pack` PASS (`0` warnings; verified `Ravia.App`, `Ravia.Templates` `content/ravia-app/`, `Ravia.Compiler`, `Ravia.Cli` bundling `Ravia.Compiler.dll` & `libravia_native.dylib`); `make check-rust-mobile` PASS (`aarch64-apple-ios`, `aarch64-apple-ios-sim`, `aarch64-linux-android` `0` warnings); Learn docs PASS (`docfx metadata --warningsAsErrors` `0` warnings, `449` API pages across `12` namespaces, Astro Starlight `488` pages); Release NativeAOT `Ravia.Samples.M4b --smoke-check` PASS both standard stripped (`35.50 MiB` idle / `38.41 MiB` active Retina `phys_footprint`, `15.57 ms` first frame, `1.435 ms` mean Retina frame time, `0 B` GC / 120f, `0` live idle frames) and with `-p:EnableRaviaDiagnostics=true` (`0` trim/AOT warnings, `36.27 MiB` idle / `39.11 MiB` active Retina `phys_footprint`, `13.77 ms` first frame, `1.414 ms` mean Retina frame time, `0 B` GC, `0` live idle frames); E2E `dotnet new ravia` (single-project `net11.0`/`net11.0-ios`/`net11.0-android`, `--split`, `--desktop-only`) built & passed `AppWidgetTests` (`0 B` GC, `0` lint issues) and `ravia preview` rendered `6` artifacts (`0` errors) for `Ravia.Samples.M4b`; `ravia-code-review` (`verdict: clear`), `spec-auditor` (`Verdict: met`), and external code review + delta pass converged cleanly; `0` ABI struct size changes; max non-test file `≤ 929` LOC (`≤ 1,000`). |
| **Quality gate** | `make ci` (plus `make aot-check` and `make docs` on AOT/API/doc changes) |

## 2. Milestones

| Milestone | Status |
|---|---|
| Design documentation (`doc/01`–`doc/05`, `doc/roadmap/`) | ✅ Done (unified roadmap v1.10 2026-12-03; detailed plans/trackers through `M4`, `M5`–`M7` outlined against `pt_app`, `Spotgide-Blazor` & `gastro-support` reference benchmarks) |
| **M0** Walking skeleton | ✅ Done (`b6674ec`; [plan](../plans/m0-walking-skeleton.plan.md)) |
| **M1** Roslyn `.razor` compiler & reactive core | ✅ Done (`febfc1d`; [M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) |
| **M2** Core controls, macOS bridge, bare mobile hosts & `.ravia` LSP | ✅ Done (`3c159f5`, `f63de74`, `5c178e4`, `3799010`, `202abdc`; [M2a](../plans/m2a-core-controls.plan.md), [M2a2](../plans/m2a2-images-and-ime.plan.md), [M2b](../plans/m2b.plan.md), [M2c](../plans/m2c.plan.md), [LSP/Rider](../plans/ravia-lsp-rider.plan.md)) |
| **M3** `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments | ✅ Done — [details](milestones/m3.md) (`M3a` `1a21701`/`9fb86fb` ✅, `M3b` `6597ec8` ✅, `M3b.2` `0e20134` ✅) |
| **M4** Blazor app DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries | 🟡 In progress — [details](milestones/m4.md) (`§0` `R1`–`R11` locked ✅; `M4a.1` ✅ `c562a8a`; `M4a.2` ✅ `314a474`; `M4b.1` ✅ `847c48e`; `M4b.2a` ✅ `e501168`; `M4b.2b` ✅ `de4d8f4`; `M4b.3` ✅ `2a861d7`; `M4c` ✅ `751d045`; `M4d.1` ✅ `83d5b2b`; `M4d.2` ✅ `5eaad46`; `M4e` next) |
| **M5** Studio canvas, variable fonts, 2D `<Canvas>`, gestures, `Ravia.Maps` & `Ravia.A2Ui` | ⬜ Outline only — needs `milestones/m5.md` grounded against `pt_app` before starting (`M5d` `Ravia.A2Ui` can run in parallel once `M4` closes) |
| **M6** Extensible `Ravia.Bridge`, Native Swift/Kotlin/Rust Plugins & `pt_app` rewrite | ⬜ Outline only — needs `milestones/m6.md` grounded against `pt_app` & `pt-engine` before starting |
| **M7** Windows/Linux desktop hosts & Phase-2 Web | ⬜ Outline only — needs `milestones/m7.md` before starting |

Milestone scope and "done when": [`doc/roadmap/roadmap.md`](roadmap.md).

## 3. Done

### Documentation (in `doc/` and `learn/`)

- [x] Core architecture & vision docs (`doc/01`–`doc/05`, [`doc/README.md`](../README.md))
- [x] Unified roadmap v1.10 (`M0`–`M7`, anchored to three real-world benchmarks — `pt_app` Flutter+Rust, `Spotgide-Blazor` Blazor+MAUI+Web, and `gastro-support` Flutter+ASP.NET Core .NET 11 — covering multi-platform templates / `.ravia` debugging / `[RaviaPreview]`, unified `IRaviaDriver` live-app E2E & Live Visual Tree/MCP tooling, 5-layer zero-GC UI animations, tablet-first progressive/responsive layouts, 4-tier external `.ravia` component library & Swift/Kotlin/Rust native plugin ecosystem, `Ravia.MapLibre`, `<DataGrid>`, `<SelectionArea>`, `<SvgImage>`, color emoji / `<RichText>` / gradients, `IWebAuthenticator` / deep links / `IPrintService`, and `M5d` `Ravia.A2Ui` v1.0 generative UI renderer) ([`roadmap.md`](roadmap.md))
- [x] Ravia UI Learn documentation site (`learn/`, DocFX + Astro Starlight + compile-checked `learn/snippets/`, `f63de74`)

### Milestone details

Shipped & active milestone detail lives in [`milestones/`](milestones/) and locked plans live in [`../plans/`](../plans/):

- **M0 — Walking skeleton:** ✅ `b6674ec` ([plan](../plans/m0-walking-skeleton.plan.md)) — macOS `wgpu` Metal host, 4 MB Ping-Pong `FrameArena`, `taffy` Flexbox, single-pass SDF + glyph atlas, NativeAOT `< 35 MB`, `0 B` GC
- **M1 — `.razor` compiler & reactive core:** ✅ `febfc1d` ([M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) — Roslyn `IIncrementalGenerator`, compile-time Tailwind, `ComponentHost`, subtree memoization, `Debug` Hot Reload, spring animations
- **M2 — Core controls, macOS bridge, mobile hosts & `.ravia` LSP:** ✅ `3c159f5`, `5c178e4`, `3799010`, `202abdc` — `<ScrollView>`, `<Virtualize>`, `<Popover>`, `<Tooltip>`, `<TextInput>` + IME, `<Image>` LRU, macOS `Ravia.Bridge` + VoiceOver, bare iOS/Android hosts + `Ravia.Bridge.MauiEssentials` + safe areas, `.ravia` extension + `Ravia.LanguageServer` + Rider plugin
- **M3 — `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments:** ✅ `1a21701`, `9fb86fb`, `6597ec8`, `0e20134` ([`m3.md`](milestones/m3.md)) — `<GpuViewport>`, zero-copy YUV `<VideoSurface>` + `<NativeHost>` DRM underlay, zero-GC `RenderFragment` / `RenderFragment<TContext>`, 50-bit `StyleOverride`, blittable `UiCommand`, and built-in `<Video>` / `<VideoScrubber>` controls

## 4. Next

The active milestone's remaining steps live in its progress file; this list holds only the next one or two concrete steps.

- [x] **Finish & commit `M4d.2` (`Ravia.App`, `Ravia.Templates` `dotnet new ravia` / `--split`, `[RaviaPreview]` & `src/Ravia.Cli`)** ([`m4.md`](milestones/m4.md) §1): verified (`485/485` C# tests @ `90.13%`, `78/78` Rust tests @ `92.36%`, `make pack` / `make check-rust-mobile` / `make docs` `488` pages PASS, `Ravia.Samples.M4b` NativeAOT `--smoke-check` PASS stripped & `-p:EnableRaviaDiagnostics=true` `0` warnings, `dotnet new ravia` & `ravia preview` E2E verified) and committed (`5eaad46`)
- [ ] **Plan & implement `M4e` (Portable `.ravia` Component Libraries & App Compiler DX: `_Imports.ravia` / `<RaviaUsing>`, `[assembly: RaviaAssetPackage]` + `asset://{PackageId}/...` with `RAV021`, custom `@theme` / `ravia.theme.json` + `/opacity` + `bg-[#...]`, compile-time Constructor DI & `@inject`/`[Inject]`, reactive `ILocalization`, NuGet `.xml` LSP docs, and `dotnet new ravialib`)** ([`m4.md`](milestones/m4.md) §1): run `plan-critique-loop` to close `M4`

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

### 2026-12-04 — Shipped & committed `M4d.2` (`Ravia.App`, `Ravia.Templates` `dotnet new ravia` / `--split`, `[RaviaPreview]` & Unified `src/Ravia.Cli`, `5eaad46`)

- Planned and locked `M4d.2` Path A (`D1`–`D12`, **GO**) in [`m4d2-templates-preview-cli.plan.md`](../plans/m4d2-templates-preview-cli.plan.md) after `plan-critic` review + `implementation-readiness-check` (`0` Rust / `0` ABI changes).
- Implemented `[RaviaPreview]` (`RaviaPreviewAttribute`, `IRaviaPreviewProvider`, `RaviaPreviewRegistry`) and `@attribute [...]` directive parsing/emission across `Ravia.Compiler` + `Ravia.LanguageServer` (reflection-free `#if DEBUG || RAVIA_PREVIEW` `RaviaPreviewRegistry.g.cs` with `RAV030` validation for invalid targets, cross-partial constructors, accessibility, signatures, and span-keyed duplicates); NativeAOT `RaviaPreviewRunner`, `PreviewViewportSpec`, pure-C# `PreviewRedlineRenderer`, and `src/Ravia.Testing/buildTransitive/Ravia.Testing.targets`; packable `src/Ravia.App` (`Ravia.App.props`/`targets`, MAUI-style single-project `Platforms/{Desktop,iOS,Android}` scoping, iOS `DirectPInvoke`, `RaviaRepoRoot` local dev mode, zero `Microsoft.Maui.Controls`) and `templates/Ravia.Templates` (`dotnet new ravia` single-project + `--split` + `--desktop-only` + `--ravia-repo` + `--app-id`, multi-screen zero-GC starter app + `AppWidgetTests`); unified CoreCLR `src/Ravia.Cli` (`PackAsTool=true`, `ravia preview` collectible ALC discovery across Exe/Library targets, `ravia schema` single-source-of-truth Tailwind/component dump, `ravia mcp`, `ravia devices` over extended `MobileDiagnosticsHelper`); `Ravia.Samples.M4b` dogfooding; and Learn docs + compile-checked `M4d2PreviewSnippets.cs`.
- Converged `spec-auditor` (`Verdict: met`), `ravia-code-review` (`verdict: clear`, fixing collectible ALC `RaviaPreviewRegistry.UnregisterAssembly` teardown, starter template `NotesPage.ravia` zero-GC `List<NoteItem>` + cached `RowTestId`, duplicate `[RaviaPreview]` span dedup & cross-partial ctor analysis, CLI hardening, linear wildcard matching, and `Ravia.Templates.csproj` `PackagePath="content"`), and external code review + delta pass (process-tree kill/reap on cancellation in `MobileDiagnosticsHelper.SystemProcessCommandRunner` and `ReparsePoint` symlink-cycle skipping in `SchemaExporter`).
- Verified `make ci` (`485/485` C# tests @ `90.13%`, `78/78` Rust tests @ `92.36%`, `0` warnings across all 34 C#/iOS/Android/Rust projects), `make pack` PASS, `make check-rust-mobile` PASS, `make docs` (`0` DocFX warnings, `449` API pages, `488` Starlight pages), `Ravia.Samples.M4b` Release NativeAOT `--smoke-check` PASS stripped (`35.50 MiB`) & `-p:EnableRaviaDiagnostics=true` (`36.27 MiB`, `0` trim/AOT warnings, `0 B` GC, `0` idle frames), E2E `dotnet new ravia` single-project/`--split`/`--desktop-only` + `ravia preview` on `Ravia.Samples.M4b` (`6` artifacts, `0` errors), and all non-test files `≤ 929` LOC. Committed & pushed on `main` (`5eaad46`).

### 2026-12-04 — Shipped & committed `M4d.1` (`Ravia.Diagnostics`, Live Surface Capture, GPU Box-Model/Pick Overlay, `RaviaRemoteDriver`, Mobile CI Helpers, MCP Bridge & `Ravia.Analyzers`, `83d5b2b`)

- Split `M4d` into `M4d.1` + `M4d.2` and locked `M4d.1` Path A (`D1`–`D10`, **GO**) in [`m4d1-diagnostics-remote-driver-mcp.plan.md`](../plans/m4d1-diagnostics-remote-driver-mcp.plan.md) after `plan-critic` review + `implementation-readiness-check` (`0` ABI struct size changes).
- Implemented lazy `ravia_surface_capture_rgba8` live surface readback in Rust/`Ravia.Gpu` (`0 B` idle VRAM, temporary mobile focused `<TextInput>` GPU glyph unsuppression during capture); `#if DEBUG || RAVIA_DIAGNOSTICS` compile-time `SourceMap` (`.ravia` primitives, `@foreach` base-key tracking, parent `0x8000_0000u | callSiteId` fallback for C# `Ravia.Controls`) + reflection-free secret-masked `InspectState()`; `ArenaOverlayCheckpoint` snapshot/restore GPU Box-Model / Safe-Area / Memoization-Flash / HUD & Tap-to-Pick overlay (`HitTester.HitTestAnyVisibleNode`, `KeyCode.F12`, `0 B` steady-state GC); `.targets`-wired loopback `ws://127.0.0.1:5921` multi-client JSON-RPC 2.0 agent (port-busy ephemeral fallback, CSWSH `Origin` `403` guard, bearer auth, cached `[FeatureSwitchDefinition]` `RaviaDiagnosticsRegistry.IsSupported` stripped in standard Release NativeAOT); `RaviaRemoteDriver : IRaviaDriver`, `ArgumentList`-hardened `MobileDiagnosticsHelper`, BOM-free `RaviaDiagnosticsMcpServer` (`export_e2e_test`), plus repo-wide `tools/Ravia.Analyzers` (`RVIA1001` banning `out` discards on `[MaybeNullWhen]`/`[MaybeNull]`/`[CanBeNull]` non-nullable reference `out` parameters).
- Converged `ravia-code-review` (`verdict: clear`, fixing per-frame `UiTreeProjector` allocation via zero-GC `RefreshInspectedNodeIndexZeroGc`, explicit-interface `InspectState` guard, MCP `sendKey` schema/fallback, Retina/mobile `SetViewport`, and iOS/Android `RequestFrame()` wakeups), `spec-auditor` (`Verdict: met`), and external code review (bounded `MaxGestureDurationSeconds = 60.0` / `MaxDragSteps = 1,000`, WebSocket `rpc.cancel` + disconnect propagation, and uncanceled `finally` `HandlePointerCancel`/`TouchEventKind.Cancel` cleanup).
- Verified `make ci` (`462/462` C# tests @ `90.13%`, `78/78` Rust tests @ `92.36%`, `0` warnings across all 31 C#/iOS/Android/Rust projects), `make check-rust-mobile` PASS, `make docs` (`0` DocFX warnings, `434` API pages across `12` namespaces, `472` Starlight pages), `Ravia.Samples.M4b` Release NativeAOT `--smoke-check` PASS both stripped and `-p:EnableRaviaDiagnostics=true` (`0` trim/AOT warnings, `0 B` GC, `0` idle frames), and all non-test files `≤ 998` LOC. Committed & pushed on `main` (`83d5b2b`).

### 2026-12-03 — Shipped & committed `M4c` (`Ravia.Testing` UI Testing Harness & Zero-GC `TestId`, `751d045`)

- Planned and locked `M4c` Path A (`D1`–`D14`, **GO**) in [`m4c-ravia-testing.plan.md`](../plans/m4c-ravia-testing.plan.md) after `plan-critic` review + `implementation-readiness-check` (`0` Rust / `0` ABI changes).
- Implemented zero-GC `TestId` plumbing across core (`AccessibilityMetadataTable`, `TextInputStateTable`, `FrameBuilder.SetTestId`), `Ravia.Compiler` + `Ravia.LanguageServer` (extracting `EmitTooltip` into `RazorCodeEmitter.Overlays.cs` to keep `Controls.cs` at 883 LOC), and all 16 `Ravia.Controls`; built test-framework-agnostic `src/Ravia.Testing` (zero third-party NuGet deps): shared wire-safe `IRaviaDriver`, in-process `RaviaTestHost` + lazy/resizable `TestFrameRenderer` (`NativeMemory` readback slab + dynamic `TrimImageCache`) + synchronous `0 B` GC harness (`ZeroGcAssert`), `UiTreeProjector` + NativeAOT `[JsonSerializable]` `LayoutGeometryJson` (password `\u2022` masking), pure-C# multi-bit-depth (`1/2/4/8/16`-bit) `PngCodec` + golden/mockup heatmap `ImageDiffer`, 5-rule `VisualLinter` (WCAG 2.1 SC 1.4.3 defaults), 6 test suites, and Learn docs + compile-checked `M4cTestingExample.ravia`.
- Converged `ravia-code-review` (`verdict: clear`, fixing 10 findings including closure-free `StepFrame`/`Pump`/`AdvanceTime`/`SetTheme`, outer `<ScrollView>` inner-offset projection + `precise: true` wheel steps, unified `>` tie-breaker, bounded `PumpAndSettle` with `CancellationToken`, unconditional `SetTestId` clear, half-open `IgnoreRegions`, and zlib Adler-32 EOF verification), `spec-auditor` (`Verdict: met`), and external code review (strict `(ComponentId, StableKey)` stale-target rejection, `ImageDiffer` `long`/`Array.MaxLength` overflow guard, plus a zero-GC `RaviaGpuContext._primaryRenderer.SetTarget` weak-handle reuse fix after renderer resize).
- Verified `make ci` (`446/446` C# tests @ `90.14%`, `76/76` Rust tests @ `92.20%`, `0` warnings across all C#/iOS/Android/Rust targets), `Ravia.Testing` Release AOT-analyzer build (`0` warnings), Learn docs (`0` DocFX warnings, `403` API pages, `440` Starlight pages), `Ravia.Samples.M4b` Release NativeAOT `--smoke-check` (`37.83 MiB` idle / `40.72 MiB` active Retina, `13.76 ms` first frame, `1.322 ms` mean Retina frame time, `0 B` GC, `0` idle frames), and all non-test files `≤ 998` LOC. Committed & pushed on `main` (`751d045`).

### 2026-12-03 — Shipped & committed `M4b.3` (Navigation Leave Guards, Nested Shell Drill-Ins, Right-Click `OnContextMenu`, `<TextInput Autofill>` & Global `FocusRingMode`, `2a861d7`)

- Planned and locked `M4b.3` Path A (`D1`–`D9`, **GO**) in [`m4b3-navigation-guards-context-menu-autofill.plan.md`](../plans/m4b3-navigation-guards-context-menu-autofill.plan.md) after `plan-critic` review + `implementation-readiness-check` (single depth-1 Rust `OverlayPlacement.ViewportPoint = 11`, `0` ABI struct size changes).
- Implemented all phases across Rust (`abi.rs`, `overlay.rs`, `layout.rs`), Core (`AutofillContentType`, `UiEventKind.ContextMenu = 24`, `AcceptsContextMenu`, `EmitNode` suppression, suppressed-owner `BackHandler` filtering, focus-trap-confined `HitTester`, `InteractionController.ContextMenu`), `Ravia.Navigation` (`ICanDeactivate`, `LeaveGuardTable`, `RouteOptions` parent fallback & concrete-path mixed literal/param cycle validation, multi-entry guarded `NavigationController`, `NavHost.IsActive`, `ShellNavigationController`, `<ShellNavHost>`), `Ravia.Controls` (`<AdaptiveScaffold ShellController OnBeforeSelect>` 0 B GC fast path, `<Menu AnchorX AnchorY OnDismiss OnExitComplete>`, `ShowContextMenuAsync`, `OverlayHost.ContextMenu`), `Ravia.Compiler` + `Ravia.LanguageServer` (`@implements`, `OnContextMenu`, `<TextInput Autofill>`, plus compile-time HTML/XML markup entity decoding in `RazorParser`), Hosts (`MacOsWindowBackend` right-click + `Ctrl+Click`, `MobileAutofillMapping` with `IosTextContentTypeKind` → official UIKit `UITextContentType.*` + `ReloadInputViews()`, Android API 26+ `AutofillManager.Cancel` + `SetAutofillHints`), global `FocusRingMode` (`Always` / `KeyboardOnly` / `ExplicitOnly` across primitives & all 15 `Ravia.Controls`), upgraded `samples/Ravia.Samples.M4b` (`M4bSpotsPage.ravia`, `M4bItemEditPage.ravia`, `FocusRingMode.ExplicitOnly`), 6 new test suites, and Learn docs + compile-checked `M4b3NavigationContextAutofillExample.ravia`.
- Converged `ravia-code-review` (`verdict: clear`), `spec-auditor` (`Verdict: met`), and 2 external code review passes (fixing C# closure-hoisting allocations on `NavHost.HandleBack` & `AdaptiveScaffold.DispatchEvent`, iOS `UITextContentType` constants, pre-render `ClearUnmountedContextMenu`, mid-swipe `NavHost.SwipeBack` & `_swipeTopEntryKey` resets, `ShellNavigationController` active+target `StackVersion` staleness, and mixed literal/param parent-route cycle detection).
- Verified `make ci` (`426/426` C# tests @ `90.09%`, `76/76` Rust tests @ `92.20%`, `0` warnings across all 28 C#/iOS/Android/Rust targets), `make check-rust-mobile` PASS, Learn docs (`0` DocFX warnings, `365` API pages, `401` Starlight pages), `Ravia.Samples.M4b` Release NativeAOT `--smoke-check` (`35.17 MiB` idle / `38.09 MiB` active Retina, `16.28 ms` first frame, `1.498 ms` mean Retina frame time, `0 B` GC, `0` idle frames), and all non-test files `≤ 998` LOC. Committed & pushed on `main` (`2a861d7`).

### 2026-12-03 — Shipped & committed `M4b.2b` (Standard Form, Media & Validation Controls in `Ravia.Controls`, `de4d8f4`)

- Planned and locked `M4b.2b` Path A (`D1`–`D13`, **GO**) in [`m4b2b-form-media-validation-controls.plan.md`](../plans/m4b2b-form-media-validation-controls.plan.md) after `plan-critic` review + 2-pass `implementation-readiness-check` (`0` Rust / `0` ABI changes).
- Implemented pure-C# engine/compiler/LSP hooks (typed literal attribute lowering for `bool`/numerics/`Nullable<T>`/enums with `@code` guard & `RAV004`, zero-GC Frame-1 `TextInputUtf8Sync`, directional `IHorizontalPanHandler` with radial slop parity + `HitTester.IsPointInsideClippedNode` + D3 overlay/capture/thumb guards, focused `KeyInput` `PageUp`/`PageDown` precedence, semantic `AccessibilityRole`s + `Increment`/`Decrement` actions across macOS/iOS/Android), the complete `Ravia.Controls` suite (`<Switch>`, `<Checkbox>`, `<Slider>`, `<NumericField>`, `<SegmentedControl>`, `<ProgressBar>`, `<Spinner>`, `<Select>` + `SelectSheetModal`, `<Calendar>`, `<DatePicker>` + `DatePickerSheetModal`, `<PagerView>`, `<Carousel>`, `FormContext`, `<Form>`, `<ValidationMessage>`), the 3rd `Controls` tab (`ControlsShowcaseView.ravia`) in `samples/Ravia.Samples.M4b`, 6 test suites, and Learn docs + compile-checked `M4b2bControlsExample.ravia`.
- Converged `ravia-code-review` (`verdict: clear`), `spec-auditor` (`Verdict: met`), and 2 external code-review passes (adding Android `Checkable`/`Checked` + `SeekBar` adjust actions, iOS `AccessibilityIncrement`/`Decrement` + VoiceOver focus preservation on `ValueChanged`, `try`/`finally` sheet-guard reset, `Calendar` `FirstDayOfWeek` bounds normalization, sliding `Carousel` indicator window for `> 12` items, and exact chunked zero-GC `PickerSearchMatcher` for arbitrarily long filters).
- Verified `make ci` (`409/409` C# tests @ `90.15%`, `74/74` Rust tests @ `92.25%`, `0` warnings across C#/iOS/Android/Rust), `make docs` (`0` warnings, `351` API pages, `387` Starlight pages), `Ravia.Samples.M4b` Release NativeAOT `--smoke-check` (`37.19 MiB` idle / `40.11 MiB` active Retina, `23.47 ms` first frame, `1.458 ms` mean Retina frame time, `0 B` GC, `0` idle frames), and all non-test files `≤ 971` LOC. Committed & pushed on `main` (`de4d8f4`).

## 8. Prompt for the next session

Copy everything inside the block into a new chat in this repository.

```text
You are continuing work on Ravia UI in this repository.

Start by reading, in this order:
1. AGENTS.md
2. doc/roadmap/progress.md (status, what is next, known issues)
3. doc/roadmap/roadmap.md (unified M0–M7 scope and done-when)
4. doc/roadmap/milestones/m4.md (M4 locked §0 rules R1–R11 & slice breakdown)

State: branch main, last commit 5eaad46 (M4d.2: `Ravia.App` MSBuild props/targets with `RaviaRepoRoot` + single-project `Platforms/` scoping & zero `Microsoft.Maui.Controls`, `Ravia.Templates` `dotnet new ravia` / `--split` / `--desktop-only`, `[RaviaPreview]` + `@attribute [...]` in `Ravia.Compiler` & LSP, `RaviaPreviewRunner` + `PreviewRedlineRenderer`, and unified `src/Ravia.Cli` `ravia preview`/`schema`/`mcp`/`devices` — 485/485 C# tests @ 90.13%, 78/78 Rust tests @ 92.36%, make pack PASS, make check-rust-mobile PASS, Learn docs 488 pages, Ravia.Samples.M4b NativeAOT --smoke-check PASS both stripped and -p:EnableRaviaDiagnostics=true with 0 warnings / 0 B GC / 0 idle frames). M0–M3, M4a.1 (c562a8a), M4a.2 (314a474), M4b.1 (847c48e), M4b.2a (e501168), M4b.2b (de4d8f4), M4b.3 (2a861d7), M4c (751d045), M4d.1 (83d5b2b), and M4d.2 (5eaad46) are complete and committed on main (note: check git status first in case the doc/roadmap/ handoff updates are still uncommitted).

Next task:
- Plan M4e (final M4 slice — Portable `.ravia` Component Libraries & App Compiler DX: folder-scoped `_Imports.ravia` / `<RaviaUsing>`, compile-time `[assembly: RaviaAssetPackage]` + `asset://{PackageId}/...` zero-reflection embedded images/icons with `RAV021`, custom compile-time `@theme` / `ravia.theme.json` color tokens + Tailwind `/opacity` modifiers & `bg-[#RRGGBBAA]`, zero-reflection compile-time Constructor DI (`IServiceProvider`, optional/nullable params, opt-in `IServiceScope` disposal on `OnUnmount`) & `@inject`/`[Inject]`, reactive `ILocalization` runtime language switching, NuGet `.xml` doc comments in `Ravia.LanguageServer`, and `dotnet new ravialib` template in `Ravia.Templates` dogfooded against `Ravia.Controls`) using the plan-critique-loop skill and wait for approval before implementing.

Rules: follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, ≤ 1,000 LOC per non-test file, and RVIA1001 no `out` discards on [MaybeNullWhen] non-nullable reference parameters); do not commit or push unless I ask; use the session-handoff skill to update doc/roadmap/ when a slice or session wraps up.
```
