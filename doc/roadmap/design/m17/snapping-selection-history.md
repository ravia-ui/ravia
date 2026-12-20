# Selection, snapping, edit history and numeric scrubbing

[Design status and shared gates](../README.md) · [M17 checklist](../../milestones/m17.md) · [Contract and blocking tests](../../m17-geometry-editing.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M17 plan and its serial proofs before relying on them.

## Selection and transaction boundary

**Locked.** Ravia.Editing consumes Geometry and public core APIs. Controls remain independently installable. An app connects typed changes to history. SelectionModel owns stable IDs, primary ID and range anchor. Replace resets the anchor, extend follows the displayed ordering, toggle removes or adds one ID. Prune deleted IDs before routing. Document a deterministic primary fallback when removing the primary. Keep live previews separate from committed records.

Example. Select A and C, start dragging C, and move both by the same snapped delta. Exclude both from candidate discovery. On Escape restore both originals and the prior selection. Rectangle selection uses document coordinates. [Drawing](../m18/drawing.md) adds group and lasso semantics.

## Snap resolver

**Proposed API.** SnapSettings carries enabled kinds, priorities, engage/release radii and bypass policy. A provider fills a bounded caller span with stable ID, kind, candidate position, supported axes and guide geometry. SnapResult returns adjusted position, per-axis latch, ID, kind, distance and guide. Application providers can offer timeline boundaries without introducing time units into Editing.

1. Query nearby grid, endpoint, anchor, edge, center, midpoint, angle, alignment, curve, intersection and equal-spacing candidates. Transform to a common logical-point metric. Exclude the moving selection. Compare the unsnapped proposal to the targets each update.
2. Retain each valid latch until release distance, disappearance or bypass. Fill free axes by configured priority, then distance, then stable ID. A whole-point candidate can take both axes only if both are free or already its own. Never combine one coordinate from a point-only candidate with another target.
3. Apply the result to the original geometry. Render only winning guides in viewport space. Clear guides and latches on bypass, completion, cancellation or deletion. On candidate overflow report it and use bounded deterministic evaluation. Truncating by provider registration order can change the winner.

| Proposed document x at zoom 2 | Target x | Distance | Expected x |
|---|---|---|---|
| 95 | 100 | 10 pt | 95, initially free |
| 97 | 100 | 6 pt | 100, inside 8 pt |
| 95 | 100 | 10 pt | 100, latched within 12 pt |
| 93 | 100 | 14 pt | 93, released |

Repeat with a free y guide, a tie in reverse provider order and a modifier bypass. At zoom 4 the same 8 pt acquisition radius covers two document units.

## History and a scrub fixture

**Proposed API.** EditHistory<TChange> stores typed before/after records with static application callbacks. Reserve a complete group before mutation. BeginEdit rejects nesting. CommitEdit drops redo only on a real new change. CancelEdit restores originals. Undo grouped records in reverse and redo forward. Evict whole oldest groups. Preserve MarkSaved identity across eviction. If a transaction outgrows capacity, restore the original and report failure.

```razor
<NumericField @bind-Value="Rotation" Scrubbable="true"
              DragSpeed="0.1" Decimals="2" Suffix="°" />
```

At 30 degrees a 15 pt horizontal drag previews 31.50. With Shift held from start expect 45.00, with Alt 30.15. Clamp to bounds and round from total displacement. Before threshold retain text editing. During IME composition keep the text editor authoritative.

| Outcome | Binding and history |
|---|---|
| Changed release | EditStarted once, ValueChanged previews, one ValueCommitted and EditEnded(Committed), one history group |
| Return to start | Restore initial value, EditEnded(Unchanged), no commit and preserve redo |
| Escape or lost capture | Restore binding, EditEnded(Cancelled), no commit or history |
| Ordinary click | Text caret and selection work, no scrub session |

Open history on first preview and finish it exactly once at EditEnded. Keep disabled, read-only, spin-button semantics and keyboard behavior. **Deferred** broader compact control families pending this pilot.

## Acceptance

T3–T7. Use the same pre-sized buffers and history in the M17 playground for a photo crop, a Bézier anchor and two time markers. Supply the time provider in the sample. Keep the packages independent of the sample and pt_app. Replay 120 updates, undo once, redo once, then cancel a second drag. Verify savepoint, IDs, guide disappearance and callback order. Include eviction, overflow, target deletion, drag-away-and-back and a subsequent edit. Warm history, provider and pointer buffers before measuring.

## Implementation mapping

C10a (M17c), E10a (M17f), A10b (M17d), C10c (M17e), E10b (M17f.2), C10d (M17g), E10c (M17g.2), E10d (M17h). Follow the [slice order and ownership](../../milestones/m17.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
