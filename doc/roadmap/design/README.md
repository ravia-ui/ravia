# M15–M19 detailed designs

These are scheduled designs. Start with the [roadmap](../roadmap.md), the relevant milestone and its paired plan and critique. Use the worked examples here to turn a slice into failing tests. [Lane queues](../lanes/README.md) identify parallel work and the serial integration gates. No example implies a shipping API, measured result or completed milestone.

## How to interpret a guide

| Status | Meaning |
|---|---|
| **Locked** | Preserve the behavior or boundary. Record a reviewed decision before changing it. |
| **Proposed API** | Preserve the intended author experience. Compile the exact spelling and validate compatibility during sync. |
| **Implementation choice** | The lane may choose the algorithm or representation within the contract. Document the decision and evidence. |
| **Deferred** | Preserve the extension point. Keep the behavior out of the current delivery. |

The milestone owns scope, sequence and file assignments. Its plan owns the accepted decisions and T1–T8. Guides expand the behavior within those decisions. Sample numbers, layouts and suggested algorithms are fixtures unless the plan fixes them. Resolve a contradiction in the milestone decision log before dependent work. Do not silently promote a proposal, reopen a locked choice or infer test success from documentation.

## One end-to-end example

1. A developer creates an ordinary RaviaComponent. FrameBuilder supplies mounted identity and restores the author around nested templates.
2. The app selects Glass and Dark, then Compact. An editor keeps focus and its local padding while geometry is recomputed. The new placement changes styling independently of event ownership.
3. The user drags a handle through a zoomed viewport. The tool snaps in logical points and records one change. Escape or a style-driven coordinate change restores the original.
4. A drawing surface and a generated inspector edit the same model. A separate DataView shows measured frame times. Each package works in isolation.
5. The app docks the editor, moves a factory-backed panel between hosts, replays a synthetic edit and installs editable Timeline source. App-specific semantics stay in the app.

## Shared evidence

Use the relevant examples to exercise the existing blocking tests. The serial owner records shared contracts, fallback decisions, measured budgets and clean consumer results in milestone §5. Follow the [verification inventory](../lanes/README.md#m15m19-verification-coverage). In particular:

- Measure zero managed bytes with GC.GetAllocatedBytesForCurrentThread after warming render, layout, input and applicable animation paths. Include hot failure boundaries within capacity. Keep per-frame values unboxed, text in the UTF-8 arena and callbacks static with typed IDs. No unconditional frame scheduling.
- Publish the public consumer with NativeAOT and zero trim warnings. Use compile-time metadata, thin hosts and existing renderer contracts. Record unsupported backend capabilities and exercise documented fallbacks.
- Run the agreed lane and serial gates. Keep source examples synchronized with compile-checked Learn snippets when the APIs land. Record outstanding hardware verification explicitly.

## Visual references

These layouts illustrate the sample applications. Use the accompanying interaction checks to judge behavior. Exact glyphs, spacing, colors and breakpoints are illustrative.

[Drawing editor](m18/drawing.md#drawing-editor-reference) · [Property inspector](m18/property-inspector.md#inspector-reference) · [Charts](m18/visualization.md#chart-reference-and-series-behavior) · [Docking workspace](m19/docking.md#docking-reference) · [Timeline](m19/timeline-reference.md#reference-view)

## Freezing APIs and performance budgets

The serial sync owner records the shared decisions below in milestone §5 before dependent lanes branch. Use a minimal compiling prototype or fixture when the product implementation belongs to a later slice. At integration repeat the proof against the merged implementation and at close against the packed consumer. Mark each result as prototype, integrated or packaged so a stub cannot be mistaken for product evidence.

| Sync | API decision and proof | Performance workload and recorded limits |
|---|---|---|
| M15.0 | Compile nested and generic fragments, reserved slot boundaries and the external Canvas scope. Keep the two-argument Render until B8c. Record the safe fallback if the scope cannot pass ref and copy tests. | Compare alpha.5 and candidate owner entry, cache hit/miss and dispatch. Record cursor ceilings for commands, points, gradients and UTF-8. Exercise each exact limit and one over. |
| M16.0 | Compile a library manifest and app with two same-named targets. Freeze presence bits, explicit resets, style lookup and host invalidation signature using the fake. | Compare 1,000 controls with no stylesheet, a palette change and a geometry-changing switch. Record layout counts, resolver time and per-control storage. |
| M17.0 | Agree on failure results, coordinate spaces, snap tie rules and transaction termination. Compile a custom provider and typed reversible edit. | Compare 1,000 shapes and 10,000 segments at several zooms. Set error tolerances, work depth, candidate capacity and history bounds. Record worst error and query latency. |
| M18.0 | Demonstrate two external series through reorder, removal and cache replay. Choose cascading registration or the explicit ordered fallback. Freeze chart policies, descriptor callbacks and public capacity checks. | Use 100,000 reference points and a million-sample stream. Set visible-bin, scratch and ingestion limits. Record dropped samples, frame work and earlier sibling exhaustion. |
| M19.0 | Compile fake panel factories, local-only panels, command routing and replay adapters. Freeze layout schema, template manifest and host capability failures. | Set tree depth, panel, trace and save-buffer limits. Exercise the 1,000-clip project at integration. Record visible work, drop and rollback cost, trace loss and restoration quotas. |

### Evidence to record

- **Contract.** Name the owner, consuming slices, exact signature or schema, lifetime, units, failure behavior, test path and verified base commit. Record the rejected alternative if a fallback changes syntax. Update affected examples and notify dependent lanes through the milestone log.
- **Measurement.** Specify build configuration, hardware, backend, viewport, scale, data seed, warm-up, sample count and repeatable command. Compare equivalent workloads on the same host. Record median, p95 and worst observed times by phase, managed bytes, bounded storage and idle wakes. Keep cold setup separate.
- **Pass criteria.** Zero warmed managed allocation, no idle polling, no silent data loss and no trim warnings remain fixed. At 120 Hz the whole frame has about 8.33 ms. Do not assign that entire allowance independently to each component. Record a numeric per-workload ceiling or tolerated baseline delta and its rationale before evaluating the candidate. A workload size alone gives no latency guarantee.
- **Unresolved evidence.** If a measurement needs a later slice or unavailable device, identify the owner, missing evidence and next gate. Do not claim a pass. Hold only work that depends on an unresolved contract. Treat a failed correctness or safety proof as a reason to revise the contract before rollout.

## M15

[Milestone](../milestones/m15.md) · [Plan](../m15-component-authoring.plan.md) · [Critique](../m15-component-authoring.review.md)

| Detailed design | Assigned slices |
|---|---|
| [Authoring a component with FrameBuilder](m15/component-authoring.md) | A8a, C8a, A8b, C8b, D8a, E8a, B8c, E8b |
| [Razor lowering, nested ownership and fragment dispatch](m15/razor-and-fragments.md) | A8a, B8a, C8a, B8b, D8a, E8a, B8c, E8b |

## M16

[Milestone](../milestones/m16.md) · [Plan](../m16-global-styling.plan.md) · [Critique](../m16-global-styling.review.md)

| Detailed design | Assigned slices |
|---|---|
| [Stylesheet language and authoring reference](m16/stylesheet-language.md) | A9a, B9a, C9a, B9b, B9c, C9c, B9e, E9b, E9c |
| [Resolving component styles and named parts](m16/style-resolution.md) | A9a, B9a, C9a, A9b, B9b, B9c, C9b, E9a, A9c, B9d, C9c, B9e, E9b, E9c |
| [Live appearance, invalidation and future conditions](m16/runtime-appearance.md) | A9b, D9a, E9a, A9c, B9d, B9e, D9b, E9b, E9c |

## M17

[Milestone](../milestones/m17.md) · [Plan](../m17-geometry-editing.plan.md) · [Critique](../m17-geometry-editing.review.md)

| Detailed design | Assigned slices |
|---|---|
| [Geometry, curve insertion and picking](m17/geometry-and-bezier.md) | A10a, A10b, C10b, C10c, A10c, E10c, E10d |
| [Viewport coordinates, capture and editing gestures](m17/viewport-and-interaction.md) | C10a, C10b, D10a, B10a, C10c, E10b, C10d, E10c, E10d |
| [Selection, snapping, edit history and numeric scrubbing](m17/snapping-selection-history.md) | C10a, E10a, A10b, C10c, E10b, C10d, E10c, E10d |

## M18

[Milestone](../milestones/m18.md) · [Plan](../m18-drawing-visualization.plan.md) · [Critique](../m18-drawing-visualization.review.md)

| Detailed design | Assigned slices |
|---|---|
| [Drawing documents, tools and Bézier editing](m18/drawing.md) | A11a, A11b, A11c, C11c, D11a, A11d, B11d, D11b, E11a, E11b |
| [Visualization scales, series, interaction and streaming](m18/visualization.md) | C11a, C11b, C11d, A11d, B11d, D11b, E11a, E11b |
| [Typed property inspection and custom editors](m18/property-inspector.md) | B11a, B11b, B11d, D11b, E11a, E11b |

## M19

[Milestone](../milestones/m19.md) · [Plan](../m19-professional-workspaces.plan.md) · [Critique](../m19-professional-workspaces.review.md)

| Detailed design | Assigned slices |
|---|---|
| [Docking, floating panels and durable restoration](m19/docking.md) | C12a, D12a, B12a, C12b, C12c, D12b, E12d |
| [Workspace commands, diagnostics and deterministic replay](m19/commands-and-diagnostics.md) | E12a, B12a, C12b, E12b, C12c, D12b, E12d |
| [Timeline reference application and editable source template](m19/timeline-reference.md) | E12a, E12b, C12c, E12c, E12d |
