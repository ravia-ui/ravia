# M17 — Geometry and editing foundations

**Detailed designs** · [Geometry, curve insertion and picking](design/m17/geometry-and-bezier.md) · [Viewport coordinates, capture and editing gestures](design/m17/viewport-and-interaction.md) · [Selection, snapping, edit history and numeric scrubbing](design/m17/snapping-selection-history.md)

[Milestone checklist](milestones/m17.md) · [Independent critique](m17-geometry-editing.review.md) · [Wave 10](lanes/README.md)

**Scheduled design, 2026-12-20.** Edit a cubic path in a zoomed viewport, snap it, cancel or commit one undo entry and scrub a numeric field by mouse, touch and keyboard with zero warmed allocations. Examples describe the target API. No implementation or measurements are implied.

## Example usage

```csharp
var path = new CubicBezier(p0, p1, p2, p3);
var midpoint = path.Evaluate(0.5f);
var nearest = path.ClosestPoint(pointerInDocument);
path.Split(0.5f, out var left, out var right);
```

In the playground drag the midpoint at 200% zoom. An eight-point tolerance covers four document units under uniform scale. Move the anchor through 120 updates, release, undo once and verify both adjacent handles return. Escape restores the preview without adding history.

```razor
<NumericField @bind-Value="Rotation" Scrubbable="true"
              DragSpeed="0.1" Decimals="2" Suffix="°"
              ShowSteppers="false" />
```

## Decisions and implementation contract

### Geometry, M17a and M17d

- Ravia.Geometry targets the BCL and System.Numerics alone. Use Vector2 and Matrix3x2, value segments for line, quadratic and cubic Bézier, arc and ellipse, spans for polyline and polygon, and persistent PathGeometry segments with stable anchor IDs. Preserve editable geometry separately from CanvasPath packets. No arena pointers in documents.
- Require finite coordinates and normalized t in [0,1]. Expose Evaluate, Tangent, TryNormal, GetBounds, GetLength, ClosestPoint and Split. Use analytic extrema for bounds, de Casteljau subdivision for Bézier insertion, tolerance-bounded adaptive flattening for length and intersections. Return parameter, point and squared distance from closest-point queries. Flag singular inverses, zero tangents and insufficient scratch capacity explicitly. Bound recursion and output writes. Document approximation and compare with a double-precision reference including loops, cusps, zero-length segments, shared endpoints and large coordinates.
- Test shape bounds expanded for stroke and handle radius, inverse-transform candidates, then test fill winding/even-odd, segment distance or anchor radius. Use screen-space distance under nonuniform scaling. Resolve overlay handles first, then visible unlocked objects front to back with deterministic ID ties. Cull conservatively. Caller-owned candidate spans report overflow and fall back to a bounded scan without dropping nearer targets.

### Viewports and interaction, M17b–c

- Keep [InteractiveViewer](../../src/Ravia.Controls/Viewers/InteractiveViewer.cs) behavior for normal apps. Reuse ViewerTransform for translation and uniform scale. Explicit chain: viewport event → remove viewer origin → inverse view → inverse object. Convert back for overlays. Never mix device pixels with logical points. Extend controller fit/reset and zoom about a fixed cursor. Fit uses padding and handles empty/degenerate bounds. Unbounded editing is opt-in. Keyboard and Space-drag pan, pinch arbitration and visibility-limited edge auto-pan share the demand-driven scheduler. Stop when settled, cancelled or detached.
- Core DragTracker.Update(in UiEvent) yields Started, IsDragging, Delta, TotalDelta, Completed and Cancelled. C10a routes one captured contact upstream of UiEvent. Select the threshold from input modality at capture and deliver a normalized start with its original point after crossing. Track progress from that point. UiEvent has no contact ID. Do not infer identity from coordinates. Freeze replay traces at 10A integration before host and browser work. Ignore duplicate terminal events. Cancel on capture loss, Escape, unmount or a second pointer taking over for pinch. PointerTracker stores samples, Editing owns ResizeTracker, RotationTracker and ManipulationSession. Compute a transformation from the starting geometry on each update to avoid drift. Keep keyboard alternatives and visible focus.

- **Appearance changes during capture (C10a, C10d, T3, T6).** A paint-only switch preserves the active gesture. If a style switch changes the interaction coordinate mapping, cancel the edit once before applying another delta. Restore its starting value, release capture and ignore the stale release. A removed target follows the same cancellation path. Exercise a scrub in a resized container and verify no commit or undo entry. Keep ordinary tool-driven pan and zoom under their existing gesture policy.

### Selection, snapping and history, M17e–f

- Ravia.Editing consumes Geometry and public core APIs. Controls must remain independently installable. SelectionModel stores stable IDs, range anchor and primary ID. Add, replace, extend, toggle, clear and prune deleted items deterministically. Keep committed selection and live manipulation separate. Rectangular selection operates in document space. M18 supplies drawing-specific groups, overlays and lasso.
- SnapSettings chooses grid, endpoint, anchor, edge, center, angle and alignment candidates. Support midpoint, curve proximity, intersection, equal spacing and typed external providers for guides or time boundaries. Exclude the moving selection. Compare each axis in logical points. Rank by configured priority, distance, then stable ID. A whole-point snap wins both axes if selected. Default engage at 8 pt, release at 12 pt. Modifier bypass clears the latch. SnapResult returns position and per-axis latch, target ID, kind, distance and guide. Retain active latches until release or bypass. Whole-point candidates require both axes available or the same latched target. Compare free candidates by the priority rule above.
- EditHistory<TChange> holds bounded typed before/after deltas and static apply/revert callbacks. Use BeginEdit, CommitEdit, CancelEdit, Undo, Redo and MarkSaved. Reserve storage before mutation. Reject nesting. Drop oldest complete transactions only. A transaction exceeding capacity restores the original and reports failure. Undo grouped records in reverse order, redo in forward order. New commits discard the redo branch. Track savepoint identity through eviction. No-op edits add nothing. Keep independent text/IME and rich document histories authoritative while editing text.

### Numeric editing, M17g

- Scrubbable defaults false. Before the drag threshold a click edits text. Horizontal movement uses DragSpeed, Shift ×10, Alt ×0.1. Apply bounds and precision without cumulative rounding. Preview via ValueChanged, release emits one ValueCommitted only for a real change. On cancel restore the bound original without a commit. Keep keyboard steppers, text commits, spin-button name/value, disabled/read-only, touch scroll and IME paths. The application opens history on first preview and closes on commit or cancellation via EditStarted and exactly one EditEnded outcome (Committed, Unchanged or Cancelled). An unchanged release closes the preview without a history entry or loss of redo. Test drag-away-and-back, the next edit, caret placement, text selection and active IME. Never initiate a scrub mid-composition. E10d owns the final numeric Learn snippet.

### Reference workload and follow-ups

Use the M17 playground to exercise a photo-crop rectangle, a Bézier anchor and two time markers. The sample supplies the marker snap provider. It must not depend on pt_app or introduce a Timeline type in Editing. Record how a consumer can share pre-sized work buffers and history without referencing the sample. Evaluate Vector2/3 input composition, inline labels, compact density, reset actions, knobs and color editing after the numeric pilot. These are candidates, not required package additions.

## File tree and reuse map

- **A** src/Ravia.Geometry/{Curves,Paths,Queries}/, src/Ravia.Editing/{Manipulation,Selection,Snapping,History}/, src/Ravia/Interaction/{DragTracker,PointerTracker}.cs. **M** [ViewerTransformMath](../../src/Ravia.Controls/Viewers/ViewerTransformMath.cs), InteractiveViewerController.cs and [NumericField](../../src/Ravia.Controls/Inputs/NumericField.cs). Use [Slider](../../src/Ravia.Controls/Inputs/Slider.cs) change/commit conventions.
- **M** input adapters only where replay exposes a discrepancy. Reuse [UiEvent](../../src/Ravia/Components/InteractionTypes.cs), [capture](../../src/Ravia/Interaction/InteractionController.cs), [driver](../../src/Ravia.Testing/Driver/IRaviaDriver.cs) and existing text undo tests. No second gesture engine.

**Out of scope** — A document editor, general polygon booleans, CAD offsets, automatic document snapshots and packaged Timeline. Track rotated viewports, minimap and linked navigation as later extensions.

### Closed decisions

| Decision | Choice | Status | Reason |
|---|---|---|---|
| Scope | Geometry and editing foundations | Accepted | User-approved sequence after M15 |
| New packages | Ravia.Geometry, Ravia.Editing | Provisional | Verify isolated dependency graph at sync |
| API spellings and budgets | Examples and bounds above | Provisional | Compile fixtures and baseline before parallel work |
| Execution | A10a ∥ C10a ∥ E10a → A10b ∥ C10b ∥ D10a → B10a ∥ C10c ∥ E10b → A10c ∥ C10d ∥ E10c → E10d | Provisional | Each parallel row works against the previous merged base |

## Phased steps and file ownership

**M17.0** follows M16 packaged style provider. Register Geometry and Editing projects, freeze coordinate spaces, input phases, numeric tolerances, history capacities and fixtures. Agree on an adapter for controls so Ravia.Controls gains no mandatory Editing dependency.

**A** samples/Ravia.Samples.M17/{Program.cs,Lane*/}, tests/Ravia.Tests/Lane?M17*Tests.cs and corresponding Web/compiler fixtures, learn/snippets/Ravia.Learn.Snippets/M17Snippets.cs and doc/benchmarks/m17.md. **M** RaviaUi.slnx and relevant build, package and Learn indexes in serial integration. **A** project files under src/<package>/<package>.csproj for the new packages above. **D** none. Paths below narrow the work for each slice. Create cohesive partials and keep non-test files ≤1,000 lines.

| Wave | Owner | Implementation surface | Verification |
|---|---|---|---|
| 10A | A10a · Geometry kernel | `src/Ravia.Geometry/` | T1, T2 |
| 10A | C10a · Manipulation lifecycle | `src/Ravia/Interaction/, src/Ravia/Components/InteractionTypes.cs` | T3, T7 |
| 10A | E10a · Bounded edit history | `src/Ravia.Editing/History/` | T4, T7 |
| 10B | A10b · Geometry picking | `src/Ravia.Geometry/Queries/` | T1, T2 |
| 10B | C10b · Viewport transforms | `src/Ravia.Controls/Viewers/` | T2, T3 |
| 10B | D10a · Input adapters | `src/Ravia.Host/, src/Ravia.Host.iOS/, src/Ravia.Host.Android/` | T3, T6 |
| 10C | B10a · Web input parity | `src/Ravia.Web/, tests/Ravia.Web.Tests/` | T2, T3 |
| 10C | C10c · Selection and snapping | `src/Ravia.Editing/Selection/, src/Ravia.Editing/Manipulation/, src/Ravia.Editing/Snapping/` | T4, T5 |
| 10C | E10b · Input replay fixtures | `src/Ravia.Testing/Driver/, tests/Ravia.Tests/` | T3, T4 |
| 10D | A10c · Spatial benchmarks | `src/Ravia.Geometry/Queries/, doc/benchmarks/m17-geometry.md` | T1, T7 |
| 10D | C10d · Scrubbable NumericField | `src/Ravia.Controls/Inputs/` | T6, T7 |
| 10D | E10c · Playground integration | `learn/, samples/Ravia.Samples.M17/LaneE/` | T2, T5 |
| Close | E10d · Consumer verification | `tools/pack-nuget.sh, learn/` | T1–T8 |

## Must-fail matrix

| ID | Block if |
|---|---|
| T1 | Split changes shape, extrema are clipped or nearest-point error exceeds the declared tolerance |
| T2 | Round trips drift, focal zoom jumps, degenerate transforms corrupt a selection or handles scale with zoom |
| T3 | A gesture steals scroll incorrectly, loses capture, commits twice or leaks into a second window |
| T4 | Cancellation adds history, grouping, redo, savepoints or bounded eviction fail |
| T5 | Snap tolerance changes with zoom, guides flicker at ties or a moving object snaps to itself |
| T6 | Plain numeric editing regresses or scrubbing breaks commit, IME, accessibility or keyboard behavior |
| T7 | Any warmed pointer, geometry, snap, history or viewport path allocates or wakes while idle |
| T8 | Clean package, platform parity, trim or control-only dependency checks fail |

## Edge cases and architecture risks

| Risk | Required evidence |
|---|---|
| Hidden allocations | Warm independently. Assert zero GC.GetAllocatedBytesForCurrentThread delta over representative repeated render, layout and input loops including failure boundaries within capacity. No boxing, capturing closures or per-frame strings. |
| AOT and reload | Use direct typed calls and generated static callbacks. Test Debug reload and clean Release NativeAOT. XML docs on public members. No reflection or warning suppressions. |
| Rendering and memory | Preserve arena lifetime, native ABI, HiDPI snapping, theme palette, bounded storage, thin hosts and demand-driven rendering. Check GPU, software and Web fallbacks explicitly. Compare RSS, cold start and frame time to the preceding milestone and 35–45 MB, <100 ms and 120 Hz targets. |

## Success criteria

Run the [Geometry Playground checklist](milestones/m17.md) and all eight blockers. Each slice must pass its own planning and readiness review before coding. Run fresh-context-review-loop to clear, then serial make ci (format, lint, ≥90% lines), make aot-check, make docs and make verify-web-parity. Report device gaps explicitly. Extra visual themes and larger stress fixtures are nonblocking.
