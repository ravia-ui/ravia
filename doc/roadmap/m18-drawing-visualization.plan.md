# M18 — Drawing, visualization and property inspection

**Detailed designs** · [Drawing documents, tools and Bézier editing](design/m18/drawing.md) · [Visualization scales, series, interaction and streaming](design/m18/visualization.md) · [Typed property inspection and custom editors](design/m18/property-inspector.md)

[Milestone checklist](milestones/m18.md) · [Independent critique](m18-drawing-visualization.review.md) · [Wave 11](lanes/README.md)

**Scheduled design, 2026-12-20.** An app edits and undoes a snapped vector path, inspects typed properties and explores a streaming plot. Each optional package also builds in isolation against public APIs. Examples describe the target API. No implementation or measurements are implied.

## Example usage

```razor
<Row>
    <DrawingSurface Document="@Document" Tool="@Tool" />
    <PropertyInspector Target="@Selected" />
    <DataView>
        <TimeScale Axis="X" />
        <LinearScale Axis="Y" />
        <GridLines />
        <LineSeries Data="@FrameTimes" />
        <Crosshair />
    </DataView>
</Row>
```

```csharp
[Inspectable]
public partial class MaterialSettings
{
    [System.ComponentModel.DataAnnotations.Range(0, 1)]
    public float Roughness { get; set; }
}
```

Select a shape with this material, scrub Roughness, undo and inspect the frame graph. Each change invalidates only participating views. These sample bindings represent typed public contracts.

## Decisions and implementation contract

### Package graph

- Drawing and Visualization independently consume public M15 components, M16 styles, Geometry and Editing. Reuse Controls where appropriate. Neither requires the other. Inspector consumes Controls, with optional history supplied through typed callbacks. Its incremental generator ships only as an analyzer. No reverse core references, friend access, framework-specific Razor lowering, extra FFI or new renderer.
- Prove each package in an isolated application. A third party must be able to implement an equivalent control on the public surface. Escalate missing general primitives through a reviewed delta. Use ordinary M15 interaction and M16 named parts with local overrides. No private child selectors.

**M18.0 public API proof (T1, T4, T8).** Compile a stand-alone consumer against M15's public drawing scope. After a sibling consumes most of the arena, preflight the complete batch including label bytes, path expansion and gradient entries. If it cannot fit, choose a smaller complete preview before writing. If even that cannot fit, report an incomplete result outside the drawing buffer. Verify unchanged cursors on rejection. A11b and C11d repeat with real tools and series at the 11D merge. Resolve missing public capabilities serially before launching 11A.

### Drawing, M18a–c

- DrawingDocument owns ordered layers, groups, stable shape and anchor records, local transforms, visibility, locks and style references. Support lines, rectangles, rounded rectangles, circles, ellipses, polylines, polygons, freehand and Bézier paths, text, images and application-defined shapes. Keep document revision separate from selection and per-view transforms. Store before/after deltas for affected records. Invalidate bounds and caches along changed ancestors.
- DrawingSurface renders visible geometry, then viewport-space overlays. Reuse pre-sized CanvasPath buffers and M17 picking. Never cache arena pointers. Size visible batches before emission and report a deterministic simplified preview when command or point capacity is exhausted. No silent loss on export. A custom tool receives typed begin/update/end/cancel events and a bounded overlay writer. Each tool instance belongs to one surface. Switch or detach cancels outstanding edits.
- Anchor positions use document-local coordinates and incoming/outgoing offsets. Corner is independent, smooth keeps the opposite length on a common tangent, symmetric mirrors the vector, linear suppresses handles, automatic recomputes neighboring tangents with a zero-length guard. Alt breaks symmetry and Shift constrains angle. Double-click splits at the nearest parameter. Delete joins adjacent segments under a documented continuity rule. Clicking the first anchor closes the path. Transform groups relative to a stable pivot and support aspect lock, resize from center, flips and rotation.
- M18 SVG interchange covers path data M/L/Q/C/Z in absolute coordinates, invariant-culture numbers and explicit bounds. Reject unsupported commands and malformed or oversized inputs before changing the document. Prevalidate commands before normalization, then use existing SVG parsing in scratch storage and commit only on full success. Compare normalized geometry within the M17 error budget. Full SVG documents and scripts are excluded.
- Provide accessible object list, keyboard nudge, selection and typed numeric alternatives to handle dragging. Expose bounds and hit targets via public APIs. Do not mount one UI node per path point. Test lasso, marquee, nested groups, rulers and alignment overlays against both shapes and app-owned photos.

### Visualization, M18d

- DataView owns axes, visible ranges and interactions. Keep persistent descriptors keyed by series ID. A typed cascading plot context carries a membership version. On membership or order changes force the declaration fragment to run, change the context version, collect ordered IDs, prune removed IDs and reuse unchanged descriptors. Never clear live registrations on a cache hit. M18.0 must prove an external two-series component can use public cascading invalidation for reorder, removal and replay. If that fails, use an explicit typed ordered series parameter and record the syntax delta before fan-out. A single measured plot surface draws bounded data and overlays after registration. Reuse M15 keys and fragment invalidation. Do not put one component per data point. Publish RangeChanged with source identity to prevent linked-axis loops. Apply pan/zoom as data-domain changes.
- Map double-precision data relative to the visible origin before conversion to logical float coordinates. Support linear, positive log, ordered category and time scales. Normalize reversed bounds, pad constant domains and break lines at non-finite or invalid log samples. Format ticks through arena-backed UTF-8. Define the time basis explicitly in the sample. Crosshair reads original samples.
- Use bounded ring buffers with consistent snapshots, versioned updates and one coalesced wake per new batch. Visible-range selection precedes screen-bin reduction. Keep ordered extrema and gaps when representable. If fragmented data exceeds per-bin capacity, emit an unconnected min/max envelope with an incomplete flag. Never bridge a missing interval. Test alternating gaps and two plots after earlier siblings exhaust points, commands, gradients or UTF-8. Re-run B11d on merged 11D before sign-off. Count overwritten samples. Expose axis labels and accessible summaries. LineChart, BarChart and Sparkline compose the same path. A profiler sample consumes exported measurements without polling or instrumenting its own draw recursively.

### Inspector, M18e

- Generate strongly typed descriptors for marked partial classes from public readable instance properties. Skip indexers and statics. Mark init-only and getter-only fields read-only. Diagnose unsupported editable types, ambiguous factories and invalid ranges with member spans. Explicit custom editor mapping takes precedence. Generate direct typed reads and setters. Reject unsupported struct copy-back paths instead of editing a temporary.
- Map booleans to Switch, numeric types to NumericField or ranged Slider, enums to generated typed Select choices, strings to TextInput, colors to ColorPicker, vectors to grouped fields and dates to pickers. Support bounded nested groups with cycle checks and virtualized collections. Preserve stable member identity through target change and cancel incomplete edits. Emit labels, group metadata, value validation and static change callbacks. No runtime property scans, boxed enum lists or per-frame descriptor creation.

## File tree and reuse map

- **A** src/Ravia.Drawing/{Document,Surface,Tools,Paths,Overlays}/. Reuse [CanvasPath](../../src/Ravia/Canvas/CanvasPath.cs), [drawing commands](../../src/Ravia/Canvas/CanvasDrawContext.Vector.cs), M17 geometry and transactions. Test against [vector baselines](../../tests/Ravia.Tests/LaneAW3CanvasVectorTests.cs).
- **A** src/Ravia.Visualization/{Data,Scales,Views,Series}/. Reuse M17 viewport math and [profiler](../../src/Ravia.Diagnostics/Profiler/DiagnosticsProfilerCollector.cs) through sample-only adapters.
- **A** src/Ravia.Inspector/{Editors,Descriptors}/ and src/Ravia.Inspector.Generators/InspectorGenerator.cs. Reuse [NumericField](../../src/Ravia.Controls/Inputs/NumericField.cs), selection controls and existing generator packaging patterns. **M** public Web translation adapters only if parity tests fail.

**Out of scope** — Full illustration suite, video processing, application timeline semantics, general SVG document engine and docking. Keep Studio a sample.

### Closed decisions

| Decision | Choice | Status | Reason |
|---|---|---|---|
| Scope | Drawing, visualization and property inspection | Accepted | User-approved sequence after M15 |
| New packages | Ravia.Drawing, Ravia.Visualization, Ravia.Inspector, Ravia.Inspector.Generators | Provisional | Verify isolated dependency graph at sync |
| API spellings and budgets | Examples and bounds above | Provisional | Compile fixtures and baseline before parallel work |
| Execution | A11a ∥ B11a ∥ C11a → A11b ∥ B11b ∥ C11b → A11c ∥ C11c ∥ D11a → A11d ∥ B11d ∥ C11d → D11b ∥ E11a → E11b | Provisional | Each parallel row works against the previous merged base |

## Phased steps and file ownership

**M18.0** follows M17 geometry, manipulation and history gates. Register four projects, sample and independent consumer fixtures. Freeze document revision, series, editor descriptor, callback, styling-part and overlay contracts. Agree on Canvas capacities and SVG subset. Provide hand-authored descriptor stubs for generator tests. Compile two external series and verify cached-child membership before locking the composition API.

**A** samples/Ravia.Samples.M18/{Program.cs,Lane*/}, tests/Ravia.Tests/Lane?M18*Tests.cs and corresponding Web/compiler fixtures, learn/snippets/Ravia.Learn.Snippets/M18Snippets.cs and doc/benchmarks/m18.md. **M** RaviaUi.slnx and relevant build, package and Learn indexes in serial integration. **A** project files under src/<package>/<package>.csproj for the new packages above. **D** none. Paths below narrow the work for each slice. Create cohesive partials and keep non-test files ≤1,000 lines.

| Wave | Owner | Implementation surface | Verification |
|---|---|---|---|
| 11A | A11a · Drawing document | `src/Ravia.Drawing/Document/` | T1, T2 |
| 11A | B11a · Inspector generator | `src/Ravia.Inspector.Generators/` | T5, T7 |
| 11A | C11a · Visualization coordinates | `src/Ravia.Visualization/Scales/, src/Ravia.Visualization/Data/` | T3, T4 |
| 11B | A11b · Drawing surface and tools | `src/Ravia.Drawing/Surface/, src/Ravia.Drawing/Tools/` | T1, T2 |
| 11B | B11b · Typed property editors | `src/Ravia.Inspector/` | T5, T6 |
| 11B | C11b · Charts and plots | `src/Ravia.Visualization/Series/, src/Ravia.Visualization/Views/` | T3, T4 |
| 11C | A11c · Bézier editor | `src/Ravia.Drawing/Tools/, src/Ravia.Drawing/Paths/` | T1, T2 |
| 11C | C11c · Selection overlays | `src/Ravia.Drawing/Overlays/` | T2, T6 |
| 11C | D11a · Mobile editing | `tests/Ravia.Tests/, samples/Ravia.Samples.M18/LaneD/` | T2, T6 |
| 11D | A11d · Geometry capacity and profiling | `src/Ravia.Drawing/Surface/, doc/benchmarks/m18-drawing.md` | T1, T7 |
| 11D | B11d · Web and package parity | `tests/Ravia.Web.Tests/, src/Ravia.Web/Rendering/` | T5, T6 |
| 11D | C11d · Dense series | `src/Ravia.Visualization/Series/, src/Ravia.Visualization/Data/` | T3, T4 |
| 11E | D11b · Device validation | `tests/Ravia.Tests/, samples/Ravia.Samples.M18/LaneD/` | T2, T6 |
| 11E | E11a · Studio integration | `samples/Ravia.Samples.M18/LaneE/, learn/` | T4, T5, T8 |
| Close | E11b · Package and certify Studio | `tools/pack-nuget.sh, learn/` | T1–T8 |

## Must-fail matrix

| ID | Block if |
|---|---|
| T1 | Subdivision changes the path, unsupported SVG mutates state, shapes vanish silently or a frame retains document references incorrectly |
| T2 | A transformed selection drifts, handles scale, a locked object moves, pinch fights drawing or cancel adds an undo record |
| T3 | Scale inverse, linked axes, tick formatting or invalid-data handling corrupts a domain |
| T4 | Sampling silently hides peaks or gaps, rendering creates nodes per point or a producer spins while idle |
| T5 | Inspector boxes values, uses reflection, loses nested edits or silently accepts an unsupported editable member |
| T6 | Keyboard, assistive labels, M16 scopes, reduced effects or backend fallback behavior regress |
| T7 | Steady-state drawing, stream ingestion within capacity, scrubbing or generated setters allocate or emit trim warnings |
| T8 | Independent packaged consumers require a sibling product, internal API or generator runtime dependency |

## Edge cases and architecture risks

| Risk | Required evidence |
|---|---|
| Hidden allocations | Warm independently. Assert zero GC.GetAllocatedBytesForCurrentThread delta over representative repeated render, layout and input loops including failure boundaries within capacity. No boxing, capturing closures or per-frame strings. |
| AOT and reload | Use direct typed calls and generated static callbacks. Test Debug reload and clean Release NativeAOT. XML docs on public members. No reflection or warning suppressions. |
| Rendering and memory | Preserve arena lifetime, native ABI, HiDPI snapping, theme palette, bounded storage, thin hosts and demand-driven rendering. Check GPU, software and Web fallbacks explicitly. Compare RSS, cold start and frame time to the preceding milestone and 35–45 MB, <100 ms and 120 Hz targets. |

## Success criteria

Run the [Ravia Studio checklist](milestones/m18.md) and all eight blockers. Each slice must pass its own planning and readiness review before coding. Run fresh-context-review-loop to clear, then serial make ci (format, lint, ≥90% lines), make aot-check, make docs and make verify-web-parity. Report device gaps explicitly. Extra visual themes and larger stress fixtures are nonblocking.
