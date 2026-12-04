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
| **Updated** | 2026-12-03 (`M4c` `Ravia.Testing` — zero-GC `TestId`, shared `IRaviaDriver`, in-process `RaviaTestHost`, pure-C# multi-bit-depth PNG codec, golden/mockup heatmap diffing, NativeAOT Layout Geometry JSON, 5-rule `VisualLinter` & `0 B` GC harness committed on `main` in `751d045`) |
| **Branch** | `main` |
| **Last commit** | `751d045` Add Ravia.Testing project and integrate TestId support across components for enhanced UI testing (`M4c`) |
| **Uncommitted** | Tracker updates in `doc/roadmap/` (`progress.md`, `roadmap.md`, `milestones/m4.md`) recording `M4c` commit `751d045`. |
| **Current milestone** | **M4 — Blazor App Ergonomics, Responsive Layouts, Navigation, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries: 🟡 In progress** ([`m4.md`](milestones/m4.md): `§0` `R1`–`R11` locked ✅; `M4a.1` ✅ `c562a8a`; `M4a.2` ✅ `314a474`; `M4b.1` ✅ `847c48e`; `M4b.2a` ✅ `e501168`; `M4b.2b` ✅ `de4d8f4`; `M4b.3` ✅ `2a861d7`; `M4c` ✅ `751d045`; `M4d` → `M4e` next). **M0**–**M3** ✅ Done. |
| **Next step** | Plan **M4d** (Templates `dotnet new ravia`, `[RaviaPreview]` headless multi-viewport preview CLI, Live-App E2E `RaviaRemoteDriver : IRaviaDriver`, and `Debug`-only `Ravia.Diagnostics` + MCP bridge) with `plan-critique-loop` against [`m4.md`](milestones/m4.md) §0 `R7`–`R8` |
| **Tests** | At `M4c` (`751d045`): `make ci` PASS (`fmt-check` clean, `lint` `0` warnings across all C#/iOS/Android projects + Rust `clippy` pedantic/nursery clean, `446/446` C# tests [`282` `Ravia.Tests`, `125` `Ravia.Compiler.Tests`, `39` `Ravia.LanguageServer.Tests`] at `90.14%` merged line coverage [`50,750/56,304`], `76/76` Rust tests at `92.20%` line coverage [`12,800/13,883`]); `Ravia.Testing` Release AOT-analyzer build PASS (`0` warnings / `0` errors); Learn docs PASS (`docfx metadata --warningsAsErrors` `0` warnings, `403` API pages across `10` namespaces, Astro Starlight `440` pages); Release NativeAOT `Ravia.Samples.M4b --smoke-check` PASS (`0` trim/AOT warnings, `37.83 MiB` idle / `40.72 MiB` active Retina `phys_footprint`, `13.76 ms` first frame, `1.322 ms` mean Retina frame time, `0 B` GC / 120f, `0` live idle frames); `ravia-code-review` (`verdict: clear`), `spec-auditor` (`Verdict: met`), and external code review converged cleanly; `0` Rust / `0` ABI struct changes; max non-test file `≤ 998` LOC (`≤ 1,000`). |
| **Quality gate** | `make ci` (plus `make aot-check` and `make docs` on AOT/API/doc changes) |

## 2. Milestones

| Milestone | Status |
|---|---|
| Design documentation (`doc/01`–`doc/05`, `doc/roadmap/`) | ✅ Done (unified roadmap v1.10 2026-12-03; detailed plans/trackers through `M4`, `M5`–`M7` outlined against `pt_app`, `Spotgide-Blazor` & `gastro-support` reference benchmarks) |
| **M0** Walking skeleton | ✅ Done (`b6674ec`; [plan](../plans/m0-walking-skeleton.plan.md)) |
| **M1** Roslyn `.razor` compiler & reactive core | ✅ Done (`febfc1d`; [M1a](../plans/m1a-razor-compiler.plan.md), [M1b](../plans/m1b-reactive-core.plan.md)) |
| **M2** Core controls, macOS bridge, bare mobile hosts & `.ravia` LSP | ✅ Done (`3c159f5`, `f63de74`, `5c178e4`, `3799010`, `202abdc`; [M2a](../plans/m2a-core-controls.plan.md), [M2a2](../plans/m2a2-images-and-ime.plan.md), [M2b](../plans/m2b.plan.md), [M2c](../plans/m2c.plan.md), [LSP/Rider](../plans/ravia-lsp-rider.plan.md)) |
| **M3** `<GpuViewport>`, `<Video>`, `<NativeHost>` & Fragments | ✅ Done — [details](milestones/m3.md) (`M3a` `1a21701`/`9fb86fb` ✅, `M3b` `6597ec8` ✅, `M3b.2` `0e20134` ✅) |
| **M4** Blazor app DX, Responsive Layouts, `Ravia.Controls`, Animations, `Ravia.Testing`, Dev Tooling & `.ravia` Libraries | 🟡 In progress — [details](milestones/m4.md) (`§0` `R1`–`R11` locked ✅; `M4a.1` ✅ `c562a8a`; `M4a.2` ✅ `314a474`; `M4b.1` ✅ `847c48e`; `M4b.2a` ✅ `e501168`; `M4b.2b` ✅ `de4d8f4`; `M4b.3` ✅ `2a861d7`; `M4c` ✅ `751d045`; `M4d` → `M4e` next) |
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

- [x] **Finish & commit `M4c` (`Ravia.Testing`: zero-GC `TestId`, shared `IRaviaDriver`, in-process `RaviaTestHost`, pure-C# PNG/heatmap diffing, Layout Geometry JSON, 5-rule `VisualLinter` & `0 B` GC harness)** ([`m4.md`](milestones/m4.md) §1): verified (`446/446` C# tests @ `90.14%`, `76/76` Rust tests @ `92.20%`, Learn docs `440` pages, `Ravia.Testing` Release AOT analyzers `0` warnings, `Ravia.Samples.M4b` NativeAOT `--smoke-check` `37.83 MiB` idle / `40.72 MiB` active / `1.322 ms` / `0 B` GC) and committed (`751d045`)
- [ ] **Plan & implement `M4d` (Templates `dotnet new ravia`, `[RaviaPreview]` headless multi-viewport preview CLI, Live-App E2E `RaviaRemoteDriver : IRaviaDriver` & `Debug`-only `Ravia.Diagnostics` + MCP bridge)** ([`m4.md`](milestones/m4.md) §1): run `plan-critique-loop` against §0 `R7`–`R8`

## 5. Known issues and open points

Issues that affect day-to-day work now. Cross-milestone items deferred to `M5`–`M7` and public release live in [`known-issues-later.md`](known-issues-later.md).

| Item | Notes |
|---|---|
| `M0` & `M2b` NativeAOT idle `phys_footprint` on macOS (`make aot-check`) | `Ravia.Samples.M0` fluctuates around `33.13–35.31 MiB` vs its `35.00 MiB` gate depending on macOS WindowServer/Metal state (while passing `0` warnings, `0 B` GC, `0` idle frames, `1.55 ms` mean Retina frame time; `M3b` improved to `49.74–51.44 MiB < 56 MiB`). `M2b` (`MacOsBridge.CreateDefault` + `NSApplication.mainMenu`) previously measured `39.86 MiB` vs `35 MiB`. Profile `M0` with `vmmap -summary` before adjusting gates or trimming baseline allocations. |
| Mobile `.NET` workloads (`RaviaUi.Mobile.slnx`) | `Ravia.Host.iOS`, `Ravia.Host.Android`, and `Ravia.Bridge.MauiEssentials` live in `RaviaUi.Mobile.slnx` and stay workload-gated; shared mobile logic lives in `src/Ravia.Host/Mobile/*` and is unit-tested under `make ci`, while Rust mobile targets verify via `make check-rust-mobile`. Verify real device/simulator builds once `net11.0-ios` / `net11.0-android` workloads are installed. |
| NuGet `Ravia` / `Ravia.*` name reservation | Reminder from `doc/05`: publish an alpha placeholder and reserve the `Ravia.*` package prefix on NuGet.org before public announcement (tracked for `M6c` or earlier at user discretion). |

## 6. Working locally

Standard commands from the repository root (`make help` lists every target):

- `make ci` — full gate (`fmt-check`, `lint`, `coverage` ≥ 90% C# & Rust, `0 B` GC checks)
- `make aot-check` — Release `PublishAot=true` verification
- `make docs` — DocFX metadata + Astro Starlight + compile-checked `learn/snippets/`
- `make check-rust-mobile` — cross-check `native/ravia_native` for iOS, iOS Simulator, and Android

## 7. Session log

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

### 2026-12-03 — Shipped & committed `M4b.2a` (Animated Navigation, Adaptive Shells, Overlays, Multi-Detent `<BottomSheet>` & `<ScrollView>` Refresh/Paging, `e501168`)

- Planned and locked `M4b.2a` Path A (`D1`–`D14`, **GO**) in [`m4b2a-navigation-adaptive-overlays.plan.md`](../plans/m4b2a-navigation-adaptive-overlays.plan.md) after `plan-critic` review + 2-pass `implementation-readiness-check`.
- Implemented all phases: `OverlayPlacement.ViewportBottom = 10` in Rust/C# (`0` ABI struct-size bloat), `Ravia.Compiler` named-method lowering for arbitrary `[Parameter] RaviaCallback<T>`, `KeyCode.NavigateBack = 22` / `IBackHandler` / `IEdgePanHandler` / `UiEventKind.PointerCancel = 23`, `<ScrollView>` pull-to-refresh & `OnEndReached` + `DisplayNone` scroll preservation, `src/Ravia.Navigation` (`RouteRegistry`, `IRouteModule`, `NavHost`, `DisplayNone` state preservation, settled-width GPU transitions, iOS swipe-back with velocity handoff), `src/Ravia.Controls` (`ControlMetrics`, `<AdaptiveScaffold>` with `RailHeader`, `<SplitView>` with compact swipe-back, thread-safe `OverlayController`/`<OverlayHost>`, `ShowDialogAsync<T>`, adaptive `ShowSheetAsync<T>`, `<ConfirmDialog>`, one-shot-timer `<Snackbar>`, `<Menu>`, dismissible multi-detent `<BottomSheet>`), interactive `samples/Ravia.Samples.M4b`, and Learn docs + compile-checked snippets.
- Converged `ravia-code-review` (`verdict: clear`), `spec-auditor` (`Verdict: met`, all 8 Must-Fail Matrix rows verified), interactive macOS sample UX fixes (narrow rail icon header, compact `<SplitView>` swipe-back & Back button, dismissible `<BottomSheet>`, stateful `<TextInput>` rename modal syncing Master/Detail), and 2 external code review passes (mid-snap drag height continuity + unified detent sanitization).
- Verified `make ci` (`383/383` C# tests @ `90.19%`, `74/74` Rust tests @ `92.25%`, `0` warnings), `make check-rust-mobile` PASS, `make docs` (`0` warnings, `332` API pages, `367` Starlight pages), `Ravia.Samples.M4b` Release NativeAOT `--smoke-check` (`43.91 MiB`, `1.302 ms` mean Retina frame time, `0 B` GC, `0` idle frames), and all non-test files `≤ 990` LOC. Committed & pushed on `main` (`e501168`).

### 2026-12-03 — Shipped & committed `M4b.1` (Engine Foundations: CSS Grid, `<Icon>`, SDF Tap-Ripple, `<AnimatedPresence>` & `<TextArea>`, `847c48e`)

- Planned and locked `M4b.1` Path A (`D1`–`D10`, **GO**) in [`m4b1-grid-icon-ripple-presence-textarea.plan.md`](../plans/m4b1-grid-icon-ripple-presence-textarea.plan.md) after `plan-critic` review + `implementation-readiness-check`.
- Implemented all 5 phases across Rust (`abi_m4b.rs`, `icon_paths.rs`, `icon_atlas.rs`, `atlas_multiline.rs`, `ffi_text.rs`, `gpu/emit_m4b.rs`, `primitives.wgsl`, `layout.rs`), C# core (`GridLayout.cs`, `RaviaIcon.cs`, `RippleEffect.cs`, `RipplePool.cs`, `AnimatedPresence.cs`, `FrameBuilderState.M4b.cs`, `InteractionController.Ripple.cs`, `TextInputBuffer.Multiline.cs`, `TextInputStateTable.Multiline.cs`), Roslyn compiler + LSP (`TailwindParser.GridAndRipple.cs`, `RazorCodeEmitter.M4b.cs`, `VirtualCSharpProjector.M4.cs`), `Ravia.Samples.M3b` (`ResponsiveStatusStrip.ravia`), and Learn docs + compile-checked `M4b1PrimitivesExample`.
- Converged `ravia-code-review` (`verdict: clear`), `spec-auditor` (`Verdict: met`, all 8 Must-Fail Matrix rows verified), and an external code review pass (growing `ComponentHost` post-prune callback queue cleanly past 32 with 0 B steady-state GC, mirroring native's `8 KiB` SVG path cap in `FrameBuilderState.IconPath`, and fixing empty `IconPath("")` built-in icon aliasing).
- Verified `make ci` (`350/350` C# tests @ `90.22%`, `72/72` Rust tests @ `92.17%`, `0` warnings), `make docs` (`0` warnings, `329` pages), `Ravia.Samples.M3b` Release NativeAOT `--smoke-check` (`51.44 MiB < 56 MiB`, `1.965 ms` mean Retina frame time, `0 B` GC, `0` idle frames), and all non-test files `≤ 990` LOC. Committed & pushed on `main` (`847c48e`).

## 8. Prompt for the next session

Copy everything inside the block into a new chat in this repository.

```text
You are continuing work on Ravia UI in this repository.

Start by reading, in this order:
1. AGENTS.md
2. doc/roadmap/progress.md (status, what is next, known issues)
3. doc/roadmap/roadmap.md (unified M0–M7 scope and done-when)
4. doc/roadmap/milestones/m4.md (M4 locked §0 rules R1–R11 & slice breakdown)

State: branch main, last commit 751d045 (M4c `Ravia.Testing`: zero-GC `TestId` across primitives/compiler/LSP/16 controls, shared `IRaviaDriver`, in-process `RaviaTestHost`, pure-C# multi-bit-depth `PngCodec`, golden/mockup heatmap diffing, NativeAOT Layout Geometry JSON, 5-rule `VisualLinter`, and `0 B` GC harness — 446/446 C# tests @ 90.14%, 76/76 Rust tests @ 92.20%, Ravia.Testing Release AOT analyzers 0 warnings, Learn docs 440 pages, Ravia.Samples.M4b NativeAOT --smoke-check 37.83 MiB idle / 40.72 MiB active / 1.322 ms / 0 B GC / 0 idle frames). M0–M3, M4a.1 (c562a8a), M4a.2 (314a474), M4b.1 (847c48e), M4b.2a (e501168), M4b.2b (de4d8f4), M4b.3 (2a861d7), and M4c (751d045) are complete and committed on main. Check git status and git log first.

Next task:
- Plan M4d (Project Templates `dotnet new ravia` / `--split` + `Ravia.App.targets`, `[RaviaPreview]` headless multi-viewport/theme preview CLI `ravia preview`, Live-App E2E `RaviaRemoteDriver : IRaviaDriver` with CI mobile permission pre-grant helpers, and `Debug`-only `Ravia.Diagnostics` `ws://127.0.0.1:5921` JSON-RPC agent + GPU box-model pick overlay + thin MCP bridge) using the plan-critique-loop skill against doc/roadmap/milestones/m4.md §0 R7–R8 and wait for approval before implementing.

Rules: follow all AGENTS.md invariants (0 B steady-state GC, NativeAOT with zero trim/AOT warnings, 0.0% idle CPU, zero Microsoft.Maui.Controls, ≤ 1,000 LOC per non-test file); do not commit or push unless I ask; use the session-handoff skill to update doc/roadmap/ when a slice or session wraps up.
```
