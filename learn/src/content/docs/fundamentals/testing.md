---
title: "UI Testing (Ravia.Testing)"
description: "Headless component testing with RaviaTestHost, shared IRaviaDriver automation, zero-GC TestId lookup, pure-C# PNG golden & mockup heatmap diffing, Layout Geometry JSON dumps, visual/layout linters, and 0 B GC assertions."
---

`Ravia.Testing` provides a test-framework-agnostic, zero-dependency, NativeAOT-compatible testing harness (`net11.0`, works with xUnit, NUnit, MSTest, or TUnit) built directly on Ravia's real layout, interaction, and headless GPU pipeline.

## Zero-GC `TestId` Lookup

Attach `TestId="..."` to any Ravia primitive or `Ravia.Controls` component to give tests refactor-proof element handles decoupled from localized text and call-site `@key` hashes. `TestId` is stored inside `AccessibilityMetadataTable` with **0 B steady-state GC** and **0 ABI struct overhead**:

[!code-razor[M4cTestingExample.ravia](../../../../snippets/Ravia.Learn.Snippets/M4cTestingExample.ravia)]

## Shared `IRaviaDriver` & `RaviaTestHost`

Write portable user flows against `IRaviaDriver` (`FindByKeyAsync`, `FindByTextAsync`, `FindByAriaLabelAsync`, `FindByRoleAsync`, `TapAsync`, `DoubleTapAsync`, `LongPressAsync`, `ContextMenuAsync`, `DragAsync`, `ScrollUntilVisibleAsync`, `EnterTextAsync`, `SendKeyAsync`, `BackAsync`, `SetViewportAsync`, `SetThemeAsync`, `WaitForSettledAsync`, `GetTreeAsync`, `GetRuntimeErrorsAsync`, `GetFrameMetricsAsync`, `CaptureScreenshotAsync`, `CapturePngAsync`). The same test runs headlessly in `RaviaTestHost` today and against live Desktop, iOS Simulator, and Android Emulator apps via `RaviaRemoteDriver` (`M4d`):

[!code-csharp[M4cTestingSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/M4cTestingSnippets.cs)]

## Golden & Mockup Heatmap Diffing + Layout Geometry JSON

- **Lazy headless GPU:** `RaviaTestHost` runs fast layout-only `RaviaGpuContext` by default and initializes `RaviaHeadlessRenderer` lazily on the first `CaptureScreenshotAsync()` / `AssertMatchesGoldenAsync()` call (or eagerly with `EnableGpuRendering = true`).
- **Pure-C# PNG codec:** Encodes straight-`Rgba8Unorm` goldens and decodes 1/2/4/8/16-bit PNGs (Grayscale, RGB, Indexed `PLTE`+`tRNS`, Grayscale+Alpha, RGBA, all 5 filters) so external Figma or macOS reference mockups compare cleanly via `CompareAgainstMockupAsync(..., new MockupDiffOptions { IgnoreRegions = [...] })`.
- **Actionable failure artifacts:** Set `RAVIA_UPDATE_GOLDENS=1` (or `GoldenDiffOptions.UpdateMode = true`) to create/refresh baselines. On mismatch, `Ravia.Testing` writes `.actual.png`, `.diff.png` (grayscale + yellow→orange→magenta heat ramp), `.side-by-side.png`, and NativeAOT source-generated `.layout.json` (with `<TextInput IsPassword="true">` values automatically masked as `•`).

## Automated Visual & Layout Linter

Call `host.AssertNoVisualIssues()` (or `host.RunVisualLint(options)`) to deterministically catch:

1. **`ChildOverflow`** — visible children spilling outside a non-scrolling parent's bounds.
2. **`TextTruncation`** — unexpected single-line (`TextNoWrap`) or wrapped multi-line text clipping measured via `cosmic-text` (`ITextMetricsProvider`).
3. **`InteractiveOverlap`** — unintended hit-rect overlap between non-ancestor visible interactive peers in the same overlay layer.
4. **`TouchTargetSize`** — interactive elements smaller than `44×44 pt` under `InputModality.Touch`.
5. **`WcagContrast`** — text failing WCAG 2.1 AA contrast (`4.5:1` normal, `3.0:1` large) against its alpha-composited ancestor background (exempting placeholders and dimmed/disabled controls by default per WCAG 2.1 SC 1.4.3).
6. **`DuplicateTarget` (opt-in)** — flags every unordered pair of visible interactive or measured `<Canvas>` nodes sharing the same `(ComponentId, StableKey)` (with `"DUPKEY"` redline boxes), or call `host.AssertNoDuplicateTargets()` / `host.TryFindDuplicateTarget(out diag)` directly.

## Identity-Scoped Lookup (`UiTarget.ByIdentity`)

When sibling component instances share the same component-local key (for example, two `Stepper` controls both using `Up = 2u`), inspect and target a specific mounted instance unambiguously with `host.FindAllByStableKey(key)`, `host.FindByIdentity(componentId, stableKey)`, and `UiTarget.ByIdentity(componentId, stableKey)`. Every `UiTreeNode` and `UiElementRef` also exposes its additive `EventSlotId`. See [Custom Controls & 1-Arg `Render` Migration](/components/custom-controls-and-migration/#6-testing--diagnostics-inspection-by-identity).

## Built-In `0 B` GC & `0%` Idle CPU Assertions

- `host.AssertSteadyStateZeroGc()` verifies `0 B` managed allocation across steady-state dirty render/layout/GPU frames.
- `host.AssertZeroGc(h => ...)` measures arbitrary custom frame/input actions synchronously on the calling thread.
- `host.AssertIdleZeroRenders()` confirms `0` frames are submitted when the scene is clean.
