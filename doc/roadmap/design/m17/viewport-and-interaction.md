# Viewport coordinates, capture and editing gestures

[Design status and shared gates](../README.md) · [M17 checklist](../../milestones/m17.md) · [Contract and blocking tests](../../m17-geometry-editing.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M17 plan and its serial proofs before relying on them.

## Coordinate contract

**Locked.** Reuse InteractiveViewer and ViewerTransform for translation and uniform scale. Keep existing bounded defaults. Unbounded editing is opt-in. Work in logical points after the host's single device conversion.

```text
screen = viewerOrigin + pan + zoom * objectToDocument(local)
world  = (screen - viewerOrigin - pan) / zoom
local  = inverse(objectToDocument)(world)
```

At origin (20,10), pan (30,20), zoom 2 and screen (250,150), world is (100,60). To zoom to 4 around that pointer, set pan to (−170,−100). Reprojection must produce the same screen point. Snap and pick in the appropriate metric. Draw a handle at the reprojected center with a constant screen radius.

For fit, subtract padding from available bounds and choose the smaller positive ratio on nondegenerate axes. Clamp zoom before computing centered pan. Handle empty bounds without division. A zero-sized viewport waits for layout. Reset restores the documented initial transform.

## Capture state machine

**Proposed API.** Feed `DragTracker.Update(in UiEvent)` one normalized stream. Read Started, IsDragging, Delta, TotalDelta, Completed and Cancelled. PointerTracker stores samples. Host adapters maintain contact identity upstream because UiEvent has no contact ID. Never guess identity by coordinate equality.

| Transition | Action | Forbidden side effect |
|---|---|---|
| Idle → pending | Remember original point, modality threshold, owner and window | Commit or consume all scrolling |
| Pending → tap | Release below threshold through the ordinary control | Open drag history |
| Pending → owned | Arbitrate axis and gesture, capture once, deliver start with original point | Drop motion before threshold |
| Owned → preview | Derive result from starting snapshot and total movement | Compound rounded deltas |
| Owned → complete | Release once, close changed or unchanged transaction | Commit again on synthetic release |
| Active → cancel | Restore original, release capture and clear latch | Apply a late release |

Give one recognizer ownership. Test a vertical touch on a horizontal scrub inside a ScrollView. A pinch takeover cancels the existing single-pointer edit before beginning two-contact navigation. Ignore unrelated contacts in a different window. Preserve keyboard focus and provide Space-drag and keyboard pan. Schedule edge auto-pan only at a visible active edge. Stop on exit, cancel, settlement or detach.

## Application manipulation

**Implementation choice.** Build a ManipulationSession with stable target IDs, initial bounds, pivot and start pointer. ResizeTracker maps the pointer through the starting inverse and constrains axes around the opposite handle or center. RotationTracker measures signed angle from the starting ray and handles wraparound. Reject an undefined center ray. Recompute from the snapshot for every preview. Apply snapping before committing one typed delta.

App tools can provide constraints without changing host routing. A paint-only appearance change preserves capture. A style-induced coordinate change cancels once before the next delta. Deliberate viewport navigation follows the tool's own arbitration policy. Never let a remounted target inherit stale capture.

## Acceptance

T2/T3/T6/T7. Replay mouse, touch, stylus where supported, keyboard and Web cancellation with controlled timestamps. Compare transform, capture owner, cumulative movement, scroll and callback counts. Include Escape, focus loss, removal, resize during scrub, second pointer, stale release and idle wake count. Verify unchanged InteractiveViewer defaults and zero allocation after warm-up.

## Implementation mapping

C10a (M17c), C10b (M17b), D10a (M17c.2), B10a (M17b.2), C10c (M17e), E10b (M17f.2), C10d (M17g), E10c (M17g.2), E10d (M17h). Follow the [slice order and ownership](../../milestones/m17.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
