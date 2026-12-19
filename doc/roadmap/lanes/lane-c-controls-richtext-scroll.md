# Lane C — Controls v2, Text Editing, Error Boundaries & Sliver Scroll UX

| | |
|---|---|
| **Status** | ⬜ M15 queued · ✅ Complete through `M14` (`C1`–`C7a`) — all slices shipped on `main` |
| **Next after alpha.5** | ⬜ [M15](../milestones/m15.md) · C8a → C8b |
| **Owned Paths (Read/Write)** | `src/Ravia.Controls/`, `src/Ravia.Fx/` *(M13 Wave 6B and M14 Wave 7B)*, `src/Ravia.Navigation/`, `src/Ravia.RichText/`, `src/Ravia.A2Ui/`, `src/Ravia/Controls/`, `src/Ravia/Interaction/`, `src/Ravia/Components/ErrorBoundary.cs`, `tests/Ravia.Tests/LaneC*.cs`, `tests/Ravia.Web.Tests/LaneC*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneC*Snippets.cs`, `samples/Ravia.Samples.M14/C/` (M14 only), and this file |
| **Off-Limits (Read-Only)** | `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.LanguageServer/`, `src/Ravia.Web*/`, `src/Ravia.Host*/`, `src/Ravia.Bridge*/`, `src/Ravia.Cli/`, `RaviaUi.slnx`, `doc/roadmap/progress.md` |
| **Master Roadmap** | [`../flutter-parity-parallel-roadmap.md`](../flutter-parity-parallel-roadmap.md) |

---

## 1. Wave Queue & Checklist

- [x] **Wave 1 (`C1` — `M6d.1`): `<TextInput>` / `<TextArea>` Undo/Redo, Large Clipboard Paste, UAX #29 Grapheme Clusters & `<ErrorBoundary>`**
  - Add a bounded, zero-steady-state-GC **Undo/Redo history ring** (`Cmd/Ctrl+Z`, `Cmd/Ctrl+Shift+Z`, `Ctrl+Y`, coalesced typing bursts) to `TextInputBuffer` for both `<TextInput>` and `<TextArea>`.
  - Remove the hardcoded `stackalloc byte[2048]` paste limit in `InteractionController.TextInput.cs` so pasting large UTF-8 documents (> 2 KB up to configurable buffer cap) works without truncation or LOH thrashing.
  - Upgrade cursor left/right movement, `Backspace`/`Delete`, and `Alt/Ctrl+Left/Right` word jumps from single `Rune` / ASCII whitespace checks to **UAX #29 Extended Grapheme Clusters** (preserving ZWJ emoji like `👨‍👩‍👧‍👦` and combining marks) and Unicode word boundaries.
  - Ship `<ErrorBoundary>` (`ChildContent`, `ErrorContent` `RenderFragment<Exception>`, `Recover()`, optional `OnError` hook) isolating subtree exceptions via `FrameArena` checkpoint rollback without crashing the frame loop.
- [x] **Wave 2 (`C2` — `M8a.1`): Sliver-Style Multi-Section Virtualized Scroll & Core Form/Navigation Controls**
  - Build a unified multi-section virtualized scroll composition model (`<CustomScrollView>` + collapsing/stretching header + sticky section headers + mixed 1D list & 2D `<VirtualizeGrid>` sections sharing one `ScrollStateTable` physics instance at `0 B` steady-state GC).
  - Ship `Tabs` / `TabBar` + swipeable `TabView`, `RadioGroup` / `RadioButton`, `RangeSlider` (dual-thumb GPU-translated fill/thumbs), and `TimePicker` / `DateTimePicker` / `DateRangePicker` in `Ravia.Controls`.
- [x] **Wave 3a (`C3a` — `M8a.2a`): Generic Pickers, Trees, Chips & Cascading Menus *(depends on Lane B `B2` `@typeparam`)***
  - Ship generic `.ravia` controls: `Autocomplete<T>` / `ComboBox<T>` / `SearchBar` (async typeahead + virtualized popup), multi-select `<Virtualize>`-backed `<Select>`, `Chip` / `FilterChip` / `TagInput`, `Accordion` / `Expander`, virtualized `TreeView<T>`, modal `NavigationDrawer`, and cascading nested `<Menu>` submenus.
- [x] **Wave 3b (`C3b` — `M8a.2b`): Interactive Lists, 2D Viewports & `<DataGrid>` v2 *(depends on `C3a`)***
  - Ship `ReorderableList<T>`, `SwipeableRow` (`Dismissible` swipe-to-action), `<InteractiveViewer>` (clamped 2D pan + pinch-zoom + double-tap-zoom), user-draggable `<SplitView>` dividers, `ColorPicker`, and `<DataGrid>` interactive column resize/reorder, sorting, variable row heights, and inline cell editing.
  - **Shipped (`a7f9c4b`):** `ReorderableList<T>` (virtualized drag, keep-alive, keyboard reorder, edge auto-scroll), `SwipeableRow`/`Dismissible` (thresholds, fling, RTL, collapse), resizable `SplitView` H+V, `ColorPicker` (exact RGB↔HSV, compact popover), `<InteractiveViewer>` (GPU-only transform, inertia + clamp, reduced motion), `<DataGrid>` v2 (column resize/auto-fit/reorder, tri-state multi-sort via zero-alloc introsort, Provided/Measured variable row heights via Fenwick tree, inline editing incl. template editors, Alt+S keyboard sort), core seams `GestureCapabilities.DoubleTapBackgroundOnly` + `IOverlayTabHandler`; `M4b` `/lists-viewers-grid` showcase + `[RaviaPreview("M8a2bInteractiveListsGrid")]` + `M8a2bInteractiveListsGridSelfCheck` (`0 B`), Learn guide `guides/interactive-lists-viewers-and-grid`. Plan: [`lane-c-w3b-interactive-lists-datagrid-v2.plan.md`](../../plans/lane-c-w3b-interactive-lists-datagrid-v2.plan.md). Review: 2 rounds dual-model + `spec-auditor` (R2 clear, `0` C/H). Tests: `LaneCW3b` `52/52`.
- [x] **Wave 4 (`C4` — `M11a.2`): Declarative `<Link>` / `<NavLink>`, Typed Route Overloads & `UseUniversalLinks()` *(depends on Lane B `B4`)***
  - Ship declarative `<Link>` / `<NavLink>` components in `Ravia.Navigation` / `Ravia.Controls` supporting both string paths and `B4`-generated typed routes (`To`, `Replace`, `ActiveClass`/`ExactMatch`, keyboard `Enter`/`Space` + `SemanticRole.Link` accessibility, and semantic `<a href>` rendering compatibility on `Ravia.Web`).
  - Add 1-line `UniversalLinkCoordinator` / `UseUniversalLinks()` in `Ravia.Navigation` auto-subscribing to `Ravia.Bridge.IDeepLinkService` (cold-start initial URI + live foreground deep links) and forwarding into `ShellNavigationController.NavigateDeepLinkAsync` / `NavigationController` with zero manual boilerplate.
  - **Converged (`lane/c-w4`):** `RouteTarget`, query-aware `0 B` `NavLinkPathMatcher`, `<Link>`/`<NavLink>` (`Text`/`Icon`/`ChildContent`/`ActiveContent`, WCAG-AA `Badge*` defaults, `44×44` touch targets, `CursorStyle.Pointer`, `AccessibilityRole.Link`, `ICanDeactivate`, `PreserveBranchStack`, `PreventDuplicatePush`), `NavigationController`/`ShellNavigationController` typed & deep-link overloads, `ShellNavHost` cascading `ShellNavigationController`, `DeepLinkRouteResolver`, `UniversalLinkCoordinator` + `inRegister`-guarded `UseUniversalLinks()`, `M4b` `/links-and-universal-links` showcase + `[RaviaPreview("M11a2LinksAndUniversalLinks")]` + `M11a2LinksAndUniversalLinksSelfCheck`, Learn guide & snippets. Plan: [`lane-c-w4-navlink-and-universal-links.plan.md`](../../plans/lane-c-w4-navlink-and-universal-links.plan.md). Review: 2 rounds dual-model + `spec-auditor` (`verdict: clear` / `spec_verdict: met`). Tests: `LaneCW4` + `Navigation` + `M11a` `39/39` PASS (`0 B` GC).
- [x] **Wave 5B (`C5a` — `M12c.1`): `Ravia.Controls` v1+v2 Semantic HTML/ARIA & `NavigationController` ↔ `BrowserHistoryBridge` Sync *(depends on `B6a`)***
  - Deliver semantic HTML/ARIA (`role="grid"`, `tablist`, `combobox`, `slider`, `switch`, `dialog`) and keyboard navigation across `Ravia.Controls` (`<AdaptiveScaffold>`, `<SplitView>`, `<Tabs>`, `<DataGrid>`, `<SliverScrollView>`, pickers, menus, forms).
  - Sync `NavigationController` / `ShellNavigationController` + `ICanDeactivate` cleanly with `BrowserHistoryBridge` (`pushState`/`replaceState`/`popstate`/`beforeunload`) and `<Link>`/`<NavLink>` on Web.
  - **Converged (`lane/c-w5a`):** `INavigationHistoryTransport` + `NavigationHistorySyncOptions` + `NavigationHistorySynchronizer` (`591` + `657` LOC partial split: single-source shell/branch version sync, `CommitDeepLink` single `PushState`, journal-bounded `Go(-delta)`, multi-step Back range-guarded `Pop`, burst-confirm & stale-state safety, `RestoreStack`/`RestoreState` `ReplaceState` sync, `0 B` clean `#fragment` `popstate` & `SyncBeforeUnload`, all-branch `bfcache`-safe `beforeunload`), `NavigationController`/`ShellNavigationController` mutation metadata & `HasAnyDirtyGuard`; v1+v2 semantic ARIA & keyboard parity across all 45 `Ravia.Controls` files (`DataGrid` `Table`/`TableRow`/`TableCell` + viewport pool-slot keys, `Calendar` `Button`+`Label`+ISO `Value`, `AdaptiveScaffold`/`Carousel` `TabList`+`FocusScope`, `SplitView.Divider` `!Resizable`, `BottomSheet` `Dialog`+`HandleKey`+`Escape`, `OverlayHost` per-`entry.Id` keys & exit `Modal` clearing, `SnackbarPresenter` `Group`+leaf `Status`, `SliverAppBar`/`SliverSection` headings, inputs/pickers/menus/forms); tests (`LaneCW5a*` `190/190` + `1/1`, `0 B` GC verified) & `LaneCW5aSnippets.cs`. Plan: [`lane-c-w5a-web-controls-and-nav.plan.md`](../../plans/lane-c-w5a-web-controls-and-nav.plan.md). Review: 2 rounds dual-model + `spec-auditor` (`verdict: clear` / `spec_verdict: met`).
- [x] **Wave 5C (`C5b` — `M12c.2`): `Ravia.RichText` & `Ravia.A2Ui` Web Parity + Unified Web Showcase *(depends on `C5a` + `B6b`)***
  - Bring `<RichTextEditor>` (`Ravia.RichText`) and `<A2UiSurface>` (`Ravia.A2Ui`) to full Web parity (semantic ARIA, keyboard/IME, `0 B` steady-state GC) and ship a unified interactive Web showcase (`samples/Ravia.Samples.M12.Web/` or upgraded `M7d.Web.Browser`) covering controls, routing, `<DataGrid>`, `<RichTextEditor>`, and `<A2UiSurface>`.
  - **Converged (`lane/c-w5b`):** `RichTextEditor` (`RichTextEditor.Toolbar.cs` partial split, `Group` root + `ReadOnly ? Group : TextInput` body with `EditorBodyKey` `KeyInput`/`AcceptsTextInput`/`HandleTextInput`, `BlockHeadingWrapperKeyBase` H1–H3 headings, semantic `<button>` toolbar & link bar, `!_isLinkEditorOpen`-guarded mirrored shortcuts, zero `SetAccessibilityValue`); `A2UiSurface` + `RaviaVideoMediaAdapter` full 18-component Accessibility v2 & directional keyboard parity (`Live`-over-`Heading` with `headingLevel = 0`, RTL-mirrored `Tabs` & `chips` `ChoicePicker`, multi-step/filtered single-select `ChoicePicker`, `Hidden` guard, single-activation `OpenButton` `Video`/non-Button `Modal` trigger, `Modal` `Dialog`+`Escape` on `overlayKey`, invalid `Group` wrappers, distinct `DateTimeInput` `"Time"` label); unified `Showcases/C5b/WebRichTextA2UiShowcase.ravia{,.cs}` (RichText + streaming A2UI v1.0 + `0 B` custom `StatusMeter` binder + compact `<DataGrid>`) & `LaneCW5bSnippets.cs`; zero `Ravia.Web*` assembly refs; max non-test LOC `814`. Plan: [`lane-c-w5b-web-richtext-a2ui-showcase.plan.md`](../../plans/lane-c-w5b-web-richtext-a2ui-showcase.plan.md). Review: 2 rounds dual-model (`c-neon-r2: clear` + `c-carbon-r2: clear`) + `spec-auditor: met`. Tests: `Ravia.Tests` `55/55` + `Ravia.Web.Tests` `4/4` PASS (`0 B` GC verified).
- [x] **Wave 6B (`C6a` — `M13c`): Opt-In `Ravia.Fx` Declarative Controls (`<FxFill>`, `<FxLayer>`, `<GlassCard>`, `<Shimmer>`, Scoped `<LightScene>`) & Interactive Gallery *(depends on Wave `6A` `A6a`/`B7a`/`D6a`)***
  - Build the zero-GC, NativeAOT-clean opt-in `src/Ravia.Fx/` package (`0 B` overhead when unreferenced): typed blittable FX builders (*Liquid Metal*, *Aurora*, *Metaballs*, *Voronoi*, *Swirl*, *Waves*, *Halftone*, *Plastic*, *Neon Heat Glow* with exponential cooling, *Electric*, *Fire*, *Sparkles*, *Pulses*), `<FxFill>`, `<FxLayer>`, `<GlassCard>`, `<Shimmer>`, and scoped 2.5D SDF `<LightScene MaxOccluders="64" FollowPointer="true">` + `<LightSource>` (`0.0%` idle CPU when static/settled; auto-throttled on `ReducedMotion` / OS Low Power Mode), graceful `Ravia.Web` HTML `RenderWeb` degradation, and interactive `/fx-gallery` & `/light-lab` showcases + `[RaviaPreview("M13FxAndLightGallery")]` in `samples/Ravia.Samples.M4b/`.
  - **Converged (`lane/c-w6a`):** Opt-in zero-GC `Ravia.Fx` (`0` refs from `Ravia`/`Ravia.Controls`/`Ravia.Web`), `76 B` blittable `[StructLayout(LayoutKind.Sequential)]` `FxSpec` (all 13 procedural + 5 core factories with exact WGSL `nz()` & parameter parity) + `[ModuleInitializer]` `RaviaParameterComparer.RegisterFastEquality` (`FxSpec`, `InnerShadow?`, `GlassCardVariant`); `NeonHeatCooling`/`NeonHeatTracker` (cold on mount, `[0,2]` clamp, monotonic cooling keys, `<= 1e-3f` omission, `CoolingRate==0` ReducedMotion freeze, mid-pulse disable cancellation); `FxClockHelper` (`60s` wrap-free clock + freeze reset + `IsHtmlFallback` suppression); `<FxFill>`, `<FxLayer>`, `<GlassCard>` (`Liquid`/`Fluted`, `WithBackdropFallbackColor`, sharp-glass partial-cap fallback, `StyleOverride.FxPatch` gating), `<Shimmer>`, scoped 2.5D `<LightScene>` + `<SceneLight>` + `<SceneOccluder>` (alternating frame tokens, pointer-parking without `Hoverable`, nested-scene isolation, `MaxOccluders` cap, empty-scene skip); read-only `FrameBuilder` seam (`ActiveCapabilities`, `IsHtmlFallback`, `ResolveFallbackFill`); `M4b` `/fx-gallery` & `/light-lab` + 22-item `M4bDemoShell` + `[RaviaPreview("M13FxAndLightGallery")]` + `M13FxAndLightGallerySelfCheck` + `LaneCW6aSnippets.cs`. Plan: [`lane-c-w6a-ravia-fx-and-light-scene.plan.md`](../../plans/lane-c-w6a-ravia-fx-and-light-scene.plan.md). Review: 2 rounds dual-lens (`Lens A: clear` + `Lens B: clear`) + `spec-auditor: met`. Tests: `LaneCW6a` `8/8` PASS (`0 B` GC, 18/18 `VisualLinter` Light+Dark viewport passes = `0` violations, Release NativeAOT publish = `0` warnings).

### [M14 software rendering fallback](../milestones/m14.md)

- [x] **Wave 7B (`C7a` — `M14c`, `a465da8`)** Controls and effect substitutes.
  - **Shipped (`a465da8`):** Shared `ControlAccessibilityStyle` helper + zero-GC NativeAOT-safe `<CapabilityView>` (`src/Ravia.Controls/Feedback/CapabilityView.cs`, zero `Ravia.Fx` dependency, `0.0 px` outer-rect parity, `OnUnmount()` on `AllGpu -> None`, unconditional DRM preview suppression when `IsProtectedContent && !IsAvailable`, non-focusable `Group` + `Status`/`LivePolite`, focusable `FallbackActions`, `RaviaWebHost` HTML parity); surgical WCAG AA / focus-ring / Touch `44×44` / reduced-motion (`ProgressBar`) / High-Contrast & Reduced-Transparency scrim+border hardening across `ConfirmDialog`, `Checkbox`, `ProgressBar`, `Menu`/`Menu.Submenu`, `OverlayHost`/`ModalSheet`, `BottomSheet`, `NavigationDrawer`, `SnackbarPresenter`, all 5 picker sheet modals, and `RichTextEditor` (BadgeText inline `Code`/`Link` spans, `Focusable`/`Escape` link-bar buttons, High-Contrast root/toolbar borders, RTL `BlockQuote` padding); theme-adaptive static `Ravia.Fx` substitutes across all 5 components (`FxFill`, `FxLayer`, `GlassCard`, `Shimmer`, `LightScene`) + all 13 procedural specs & `MeshGradient` (preserving `Descriptor.Color0` WGSL parity and GPU `VisualLinter` honesty while resolving `SurfaceElevated`/`Surface` in CPU & High-Contrast with `0` animation leases); idle-rest interactive `samples/Ravia.Samples.M14/C/LaneCShowcasePage.ravia{,.cs}`, compile-checked `LaneCW7aSnippets.cs`, and `LaneCW7a*Tests` (`8/8` Must-Fail passing, `0 B` GC, `0` idle renders, live `tiny-skia` `0.0 px` CPU↔GPU parity). Plan: [`lane-c-w7a-controls-and-fx-fallbacks.plan.md`](../../plans/lane-c-w7a-controls-and-fx-fallbacks.plan.md).

### [M15 component-aware rendering and RaviaComponent](../milestones/m15.md)

[Rendering design](../m15-component-authoring.plan.md) · [milestone steps](../milestones/m15.md) · [integration rules](README.md#wave-8-ownership). Only the following M15 exceptions extend historical ownership. Use src/Ravia/Arena/FrameBuilder.Interaction.cs in 8A and src/Ravia.Controls/Inputs/{Slider,NumericField}.cs in 8B. Own `LaneCM15*Tests.cs` in the relevant test projects, `samples/Ravia.Samples.M15/LaneC/` and this tracker. Shared shell and signatures stay with the serial integrator.

- [ ] **Wave 8A (`C8a` — `M15c.1`)** Interaction state and button dispatch. Start after M15.0 has merged and passed verification.
  - Implement GetInteraction, Button, presets and duplicate detection. Show a default button and keyed actions under a row. Use the sync fixture until integration. T3, T4, T7.
- [ ] **Wave 8B (`C8b` — `M15c.2`)** Slider and NumericField pilots. Start after all of Wave 8A has merged and passed verification.
  - Port Slider and NumericField where semantics match. Show keyboard, focus, cancellation, IME and value commit behavior. No new control features. T4, T7.

---

## 2. Copy-Paste Agent Prompts

### Wave 1 Prompt (`C1` — Text Editing Polish & `<ErrorBoundary>`)

```text
You are working as the **Lane C (Controls, Text Editing & UX)** agent in an isolated git worktree of Ravia UI (`.worktrees/lane-c`). Other agents are working concurrently in sibling worktrees on this same Mac.

Start by reading, in order:
1. AGENTS.md (and load `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, and `implement-review-fix`)
2. doc/roadmap/flutter-parity-parallel-roadmap.md
3. doc/roadmap/lanes/README.md
4. doc/roadmap/lanes/lane-c-controls-richtext-scroll.md
5. src/Ravia/Controls/TextInputBuffer.cs, TextInputBuffer.Multiline.cs, src/Ravia/Interaction/InteractionController.TextInput.cs, src/Ravia/Components/ComponentHost.cs

Strict Multi-Agent Lane Boundaries:
- Edit ONLY `src/Ravia/Controls/`, `src/Ravia/Interaction/`, `src/Ravia/Components/` (strictly for `<ErrorBoundary>` subtree try/catch & arena rollback), `src/Ravia.Controls/`, `tests/Ravia.Tests/LaneCW1TextAndErrorBoundaryTests.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneCW1Snippets.cs`, a dedicated Learn doc page, and `doc/roadmap/lanes/lane-c-controls-richtext-scroll.md`.
- Do NOT edit `native/ravia_native/`, `src/Ravia.Compiler/`, `src/Ravia.Host*/` (Lane D owns `IosTextInputOverlay`/`AndroidTextInputOverlay`!), `src/Ravia.Bridge*/`, `src/Ravia.Cli/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.
- Run fast lane-scoped tests ONLY (`make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER=LaneCW1`). Do NOT run full `make ci` or `make aot-check` concurrently.

Mandatory Multi-Model Workflow (Wave 1 — Slice C1: `<TextInput>`/`<TextArea>` Undo/Redo, >2 KB Paste, UAX #29 Graphemes & `<ErrorBoundary>`):
1. Run `plan-critique-loop` to draft `doc/plans/lane-c-w1-text-editing-error-boundary.plan.md`. Spawn the fresh-context read-only `plan-critic` on a **different model** than your session (e.g. `gemini-4-neon-high` vs `gemini-4-carbon-high`) -> `.review.md`, covering zero-GC Undo/Redo ring with typing-burst coalescing, >2 KB UTF-8 clipboard paste without LOH allocations, zero-alloc UAX #29 extended grapheme cluster & Unicode word-boundary navigation, and `<ErrorBoundary>` arena-checkpoint rollback. Pass `implementation-readiness-check` (**GO**) and STOP until I say implement.
2. After GO: implement `C1` (`0 B` steady-state GC, `IsAotCompatible=true`, `<= 1,000` LOC per non-test file) and verify with `RaviaTestHost` + `ZeroGcAssert`.
3. Converge `fresh-context-review-loop` (`gemini-4-neon-high` Lens A + `gemini-4-carbon-high` Lens B parallel read-only reviewers) + `spec-auditor`, tick `C1` in `lane-c-controls-richtext-scroll.md`, and stop for serial merge.
```

### Wave 2 Prompt (`C2` — Sliver Multi-Section Scroll & Core Pickers/Tabs/Radio/RangeSlider)

```text
You are working as the **Lane C (Controls & Scroll UX)** agent in `.worktrees/lane-c` (`C1` is merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-c-controls-richtext-scroll.md`. Respect Lane C's directory boundaries and lane-scoped test rules.

Mandatory Multi-Model Workflow (Wave 2 — Slice C2: Sliver Multi-Section Virtualized Scroll & Core Form/Tab Controls):
1. Run `plan-critique-loop` (`doc/plans/lane-c-w2-slivers-and-core-controls.plan.md`) with a contrasting model for `plan-critic`, covering `<CustomScrollView>` (collapsing headers + sticky section headers + virtualized list & `<VirtualizeGrid>` sections over one scroll physics state at `0 B` GC) plus `Tabs`/`TabView`, `RadioGroup`/`RadioButton`, `RangeSlider`, and `TimePicker`/`DateTimePicker`/`DateRangePicker`. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` GC, `0` `VisualLinter` issues across Compact/Medium/Expanded, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `C2`, and stop for serial merge.
```

### Wave 3a Prompt (`C3a` — Generic Pickers, Trees, Chips & Cascading Menus)

```text
You are working as the **Lane C (Controls v2 — Part A)** agent in `.worktrees/lane-c` (Lane B's `B2` `@typeparam` generics and `C2` are merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-c-controls-richtext-scroll.md`.

Mandatory Multi-Model Workflow (Wave 3a — Slice C3a: Generic Pickers, Trees, Chips & Nested Menus):
1. Run `plan-critique-loop` (`doc/plans/lane-c-w3a-generic-pickers-trees-menus.plan.md`) with a contrasting model for `plan-critic`, covering `Autocomplete<T>`/`ComboBox<T>`/`SearchBar`, multi-select virtualized `<Select>`, `Chip`/`TagInput`, `Accordion`, virtualized `TreeView<T>`, modal `NavigationDrawer`, and nested `<Menu>` submenus. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` GC, `0` `VisualLinter` issues, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `C3a`, and stop for serial merge.
```

### Wave 3b Prompt (`C3b` — Interactive Lists, 2D Viewports & `<DataGrid>` v2)

```text
You are working as the **Lane C (Controls v2 — Part B)** agent in `.worktrees/lane-c` (`C3a` is merged on `main`).

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `fresh-context-review-loop`, `doc/roadmap/flutter-parity-parallel-roadmap.md`, and `doc/roadmap/lanes/lane-c-controls-richtext-scroll.md`.

Mandatory Multi-Model Workflow (Wave 3b — Slice C3b: Interactive Lists, `<InteractiveViewer>` & `<DataGrid>` v2):
1. Run `plan-critique-loop` (`doc/plans/lane-c-w3b-interactive-lists-datagrid-v2.plan.md`) with a contrasting model for `plan-critic`, covering `ReorderableList<T>`, `SwipeableRow`, `<InteractiveViewer>`, user-draggable `<SplitView>` splitters, `ColorPicker`, and `<DataGrid>` column resize/reorder/sorting/variable-height/inline-edit. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` GC, `0` `VisualLinter` issues, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `C3b`, and stop for serial merge.
```

### Wave 4 Prompt (`C4` — `M11a.2` Declarative `<Link>` / `<NavLink>` & `UseUniversalLinks()`)

```text
You are working as the **Lane C (Navigation Ergonomics & Universal Links)** agent in `.worktrees/lane-c` (Lane B's `B4` `@page` Typed Router and `C3b` are merged on `main`). Independent `Lane F` is a non-blocker.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m11.md`, `src/Ravia.Navigation/`, `src/Ravia.Bridge/IDeepLinkService.cs` (read-only!), and `doc/roadmap/lanes/lane-c-controls-richtext-scroll.md`. Edit ONLY Lane C's owned paths (`src/Ravia.Navigation/`, `src/Ravia.Controls/`, `tests/Ravia.Tests/LaneCW4*.cs`, `samples/Ravia.Samples.M4b/`, Learn guide/snippets, and this file). Do NOT edit `src/Ravia.Bridge*/` or `src/Ravia.Compiler/`.

Mandatory Multi-Model Workflow (Wave 4 — Slice C4 / M11a.2: Declarative `<Link>` / `<NavLink>`, Typed Route Overloads & `UseUniversalLinks()`):
1. Run `plan-critique-loop` (`doc/plans/lane-c-w4-navlink-and-universal-links.plan.md`) with a contrasting model for `plan-critic`, covering `<Link>` / `<NavLink>` (`To`, `Replace`, `ActiveClass`, `Exact`, `SemanticRole.Link`, keyboard activation, `ICanDeactivate` leave-guard respect, `0 B` steady-state GC), typed route overloads on `NavigationController` & `ShellNavigationController` matching `B4`'s generated `Routes.*` output, `UniversalLinkCoordinator` / `UseUniversalLinks` auto-binding `IDeepLinkService` (cold-start + foreground events) to `ShellNavigationController.NavigateDeepLinkAsync`, and an interactive showcase in `samples/Ravia.Samples.M4b/`. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `0` `VisualLinter` issues, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `C4`, and stop for two-approval landing on `main`.
```

### Wave 5B Prompt (`C5a` — `M12c.1` `Ravia.Controls` v1+v2 Semantic HTML/ARIA & Navigation History Sync)

```text
You are working as the **Lane C (Web Controls & Navigation Parity)** agent in `.worktrees/lane-c` (Wave 5A `A5a`/`B6a`/`D5a` are merged on `main`). Sibling lanes `A5b` (`src/Ravia.WebGpu/`) and `B6b` (`src/Ravia.Web/Rendering/`) may run concurrently.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m12.md` (`W3`), `src/Ravia.Controls/`, `src/Ravia.Navigation/`, and `doc/roadmap/lanes/lane-c-controls-richtext-scroll.md`.
Strict Boundaries: edit ONLY `src/Ravia.Controls/`, `src/Ravia.Navigation/`, `tests/Ravia.Tests/LaneCW5a*.cs`, `tests/Ravia.Web.Tests/LaneCW5a*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneCW5aSnippets.cs`, and this file. Do NOT edit `src/Ravia.Web*/`, `src/Ravia.Compiler/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.

Mandatory Multi-Model Workflow (Wave 5B — Slice C5a / M12c.1: `Ravia.Controls` v1+v2 Semantic HTML/ARIA & Navigation History Sync):
1. Run `plan-critique-loop` (`doc/plans/lane-c-w5a-web-controls-and-nav.plan.md`) with a contrasting model for `plan-critic`, locking fork `W3` (semantic HTML + ARIA roles & keyboard nav across `Ravia.Controls` v1+v2 including `<AdaptiveScaffold>`, `<SplitView>`, `<Tabs>`, `<DataGrid>`, `<SliverScrollView>`, pickers/forms/menus, plus `NavigationController`/`ShellNavigationController` + `ICanDeactivate` synced cleanly to `BrowserHistoryBridge` and `<Link>`/`<NavLink>`). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `<= 1,000` LOC), verify with `make test-lane`, converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `C5a`, and stop for serial landing on `main`.
```

### Wave 5C Prompt (`C5b` — `M12c.2` `Ravia.RichText` & `Ravia.A2Ui` Web Parity + Unified Web Showcase)

```text
You are working as the **Lane C (Web RichText, A2UI & Showcase)** agent in `.worktrees/lane-c` (`C5a` and Wave 5B are merged on `main`). Sibling lanes `D5b` (Web media/map adapters) and `E5a` (`--web` templates & `ravia package web`) may run concurrently.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m12.md`, `src/Ravia.RichText/`, `src/Ravia.A2Ui/`, and `doc/roadmap/lanes/lane-c-controls-richtext-scroll.md`.

Mandatory Multi-Model Workflow (Wave 5C — Slice C5b / M12c.2: `Ravia.RichText` & `Ravia.A2Ui` Web Parity + Unified Showcase):
1. Run `plan-critique-loop` (`doc/plans/lane-c-w5b-web-richtext-a2ui-showcase.plan.md`) with a contrasting model for `plan-critic`, covering `<RichTextEditor>` and `<A2UiSurface>` full Web parity (`0 B` steady-state GC, ARIA) plus a unified interactive Web showcase combining controls, `@page` routing, `<DataGrid>`, `<RichTextEditor>`, `<A2UiSurface>`, and HTML vs WebGPU toggle. Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `<= 1,000` LOC), converge `fresh-context-review-loop` (`gemini-4-neon-high` + `gemini-4-carbon-high`) + `spec-auditor`, tick `C5b`, and stop for serial landing on `main`.
```

### Wave 6B Prompt (`C6a` — `M13c` Opt-In `Ravia.Fx` Declarative Controls, Scoped `<LightScene>` & Gallery Showcase)

```text
You are working as the **Lane C (`Ravia.Fx` Declarative Shader Controls & 2.5D `<LightScene>`)** agent in `.worktrees/lane-c` (`M13` Wave 6A `A6a`/`B7a`/`D6a` and the `Pre-Wave-6` `src/Ravia.Fx/Ravia.Fx.csproj` stub are merged on `main`). Sibling lanes `A6b` (`src/Ravia.WebGpu/`) and `E6a` (`src/Ravia.Cli/`, `src/Ravia.Testing/`, `src/Ravia.Diagnostics/`) may run concurrently.

Read `AGENTS.md`, `ravia-csharp`, `plan-critique-loop`, `implementation-readiness-check`, `fresh-context-review-loop`, `doc/roadmap/milestones/m13.md` (`FX3`, `FX4`, `FX7`), `src/Ravia.Fx/`, and `doc/roadmap/lanes/lane-c-controls-richtext-scroll.md`.
Strict Boundaries: edit ONLY `src/Ravia.Fx/`, `src/Ravia.Controls/` (only if optional glass/shimmer control integration is needed), `samples/Ravia.Samples.M4b/`, `tests/Ravia.Tests/LaneCW6a*.cs`, `learn/snippets/Ravia.Learn.Snippets/LaneCW6aSnippets.cs`, and this file. Do NOT edit `native/ravia_native/`, `src/Ravia.WebGpu/`, `src/Ravia.Cli/`, `RaviaUi.slnx`, or `doc/roadmap/progress.md`.

Mandatory Multi-Model Workflow (Wave 6B — Slice C6a / M13c: Opt-In `Ravia.Fx` Package, Scoped 2.5D `<LightScene>` & `M4b` Gallery):
M13 compatibility check for M14 — Demonstrate readable static FX substitutes with the relevant capability disabled. Preserve focus and content, and release unused animation leases.
1. Run `plan-critique-loop` (`doc/plans/lane-c-w6a-ravia-fx-and-light-scene.plan.md`) using `gemini-4-neon-high` for `plan-critic`, locking forks `FX3`/`FX4` (`IsAotCompatible=true` `src/Ravia.Fx/` with `0 B` overhead when unreferenced, typed blittable FX specs for *Liquid Metal*, *Aurora*, *Metaballs*, *Voronoi*, *Swirl*, *Waves*, *Halftone*, *Plastic*, *Neon Heat Glow* with exponential cooling, *Electric*, *Fire*, *Sparkles*, and *Pulses*; `<FxFill>`, `<FxLayer>`, `<GlassCard>`, `<Shimmer>`, and scoped `<LightScene MaxOccluders="64" FollowPointer="true">` + `<LightSource>` sleeping at `0.0%` idle CPU when settled and auto-throttling on `PrefersReducedMotion` / OS Low Power Mode; graceful `RenderWeb` HTML degradation; plus `/fx-gallery` & `/light-lab` routes and `[RaviaPreview("M13FxAndLightGallery")]` in `samples/Ravia.Samples.M4b/`). Pass `implementation-readiness-check` (**GO**) and STOP for approval.
2. Implement (`0 B` steady-state GC, `0` `VisualLinter` issues, `<= 1,000` LOC per non-test file), verify with `make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj FILTER=LaneCW6a`, converge `fresh-context-review-loop` (`gemini-4-neon-high` Lens A + `gemini-4-neon-high` Lens B) + `spec-auditor`, tick `C6a`, and stop for serial landing on `main`.
```

### Wave 7B prompt (`C7a` — Controls and effect substitutes)

```text
Run Lane C slice C7a (M14c) after the Wave 7A benchmark review. Read AGENTS.md, doc/roadmap/lanes/README.md, doc/roadmap/milestones/m14.md and this lane tracker. Follow the planning, readiness, review and serial merge rules in the lane playbook.

Exercise a shared form, virtualized list, menu, selection, text input, RTL text and keyboard focus with CPU capabilities. Verify contrast, hit targets, accessibility and reduced motion. Provide static FX substitutes and accessible preview content for unavailable views. Use merged 7A fixtures while A7b and D7b run.

Limit product changes to src/Ravia.Controls/, src/Ravia.Fx/ and src/Ravia.RichText/. Include a runnable samples/Ravia.Samples.M14/C/ page, tests/Ravia.Tests/LaneCW7a*.cs and a dedicated Learn snippet. Keep shared contracts, routes and packaging with the coordinator. Track this slice here and in doc/plans/.
```

### Wave 8A prompt (`C8a` — Interaction state and button dispatch)

```text
Take Lane C, C8a (M15c.1) only. Confirm M15.0 has merged and passed verification before starting.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-c-controls-richtext-scroll.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Implement GetInteraction, Button, presets and duplicate detection. Show a default button and keyed actions under a row. Use the sync fixture until integration. T3, T4, T7.
Verify the LaneC showcase in samples/Ravia.Samples.M15. Keep the existing Render signature. Use filtered make test-lane checks and leave full gates to serial integration.
Record evidence, review verdict and outstanding checks in this lane.
```

### Wave 8B prompt (`C8b` — Slider and NumericField pilots)

```text
Take Lane C, C8b (M15c.2) only. Confirm all of Wave 8A has merged and passed verification before starting.
Read AGENTS.md, doc/roadmap/m15-component-authoring.plan.md and its review, doc/roadmap/milestones/m15.md and the M15 checklist in doc/roadmap/lanes/lane-c-controls-richtext-scroll.md.
Follow the lane playbook for planning, readiness and fresh-context review. Stay within the assigned paths.
Port Slider and NumericField where semantics match. Show keyboard, focus, cancellation, IME and value commit behavior. No new control features. T4, T7.
Verify the LaneC showcase in samples/Ravia.Samples.M15. Keep the existing Render signature. Use filtered make test-lane checks and leave full gates to serial integration.
Record evidence, review verdict and outstanding checks in this lane.
```
