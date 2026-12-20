# Drawing documents, tools and Bézier editing

[Design status and shared gates](../README.md) · [M18 checklist](../../milestones/m18.md) · [Contract and blocking tests](../../m18-drawing-visualization.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M18 plan and its serial proofs before relying on them.

## Application boundary

**Locked.** Ravia.Drawing is an optional UI package. It depends on public rendering, styling, geometry and editing primitives. It can run without Visualization or Inspector. The application owns the document lifetime, asset lookup, file format and tool choice. Two surfaces may share a document while retaining separate cameras, hover and selection.

**Proposed API.** Mount the same document twice in a test. Give each view its own tool instance.

```razor
<Row>
    <DrawingSurface Document="@Scene" Tool="@Pen" />
    <DrawingSurface Document="@Scene" Tool="@Select" />
</Row>
```

| Record | Durable data | Invalidate when changed |
|---|---|---|
| DrawingDocument | revision, ordered layers, stable ID lookup | affected views |
| Layer or group | child order, local transform, visibility, lock | descendant transforms and ancestor bounds |
| Shape | stable ID, kind, geometry, paint reference, local transform | local path, pick bounds and affected ancestors |
| Path anchor | stable ID, position, incoming and outgoing offsets, mode | adjacent segments and automatic neighbors |
| View | camera, selected IDs, hover, temporary guides | this view only |

Support line, rectangle, rounded rectangle, circle, ellipse, polyline, polygon, freehand, Bézier, text, image and application shapes. Store typed data with stable asset references. A cached path may retain reusable owned storage. It must never retain frame-arena slices.

## Drawing editor reference

**Implementation choice for the Studio sample.** Use this composition to test the tool and overlay contracts. The app supplies the toolbar, layer list and status line. DrawingSurface owns the clipped central view. M18 can demonstrate this with ordinary layout controls before docking exists.

```text
┌───────────────────────────────────────────────────────────────────────────────┐
│ Studio   /   Poster       Undo   Redo        Snap [on]     Zoom 200%          │
├───────────┬───────────────────────────────────────────────┬───────────────────┤
│ Select    │ 0         20        40        60        80    │ Layers            │
│ Pen *     │           · · · · · · │                       │   Title           │
│ Pencil    │        o─────◆─────o  │                       │ > Curve A         │
│ Shape     │             /  ╲      │                       │   Photo [lock]    │
│ Text      │           /      ╲    │                       │                   │
│ Pan       │         □          ╲  │                       │                   │
│           │                      ◆│  x = 40               │                   │
├───────────┴───────────────────────────────────────────────┴───────────────────┤
│ Curve A    /    Anchor 2     Symmetric      Shift constrain    Esc cancel     │
└───────────────────────────────────────────────────────────────────────────────┘
```

The asterisk marks the active tool, the square is the first anchor, diamonds are later anchors and the two circles are tangent handles. The vertical line is a snap guide. The layer list and canvas refer to the same stable shape IDs. Indicate the selected layer and current mode with text as well as color.

1. Select Curve A from Layers. Zoom from 100% to 200% around the second anchor. Its screen center stays fixed and the handles retain their logical hit radius.
2. Drag the last anchor toward x = 40 until the guide engages. Confirm the label and guide agree with the preview. Escape restores the original anchor, removes the guide and leaves Undo unchanged. Repeat and release to enable one undo.
3. Switch to Select and press through an empty part of the curve onto the locked photo. The photo cannot move. Reach the same curve using the accessible object list and nudge it by keyboard.

For a narrow panel, move Layers into a dismissible view and keep the active tool, Undo and current zoom reachable. Restore focus to the invoking control when Layers closes. Test the reduced width inside a wide window using explicit sample layout logic. Future container-query support is independent of this fixture.

## Render and hit-test order

1. Read a consistent revision. Invert visible bounds conservatively and skip hidden subtrees. Locked shapes remain visible. Transform local geometry through group and view transforms. Invalidate bounds up the ancestor chain on edits.
2. Walk visible objects in paint order. Plan command, point, gradient and UTF-8 consumption with the public [Canvas budget](../m15/component-authoring.md). Preflight a complete batch against remaining capacity. If short, choose a declared simplified preview, otherwise signal incomplete outside Canvas. Export must fail explicitly on any loss.
3. Draw clipped content first. Project selection bounds, rulers, tangent lines, handles and guides into viewport coordinates. Draw those last with constant screen sizes. Keep one bounded overlay writer per active tool. No component per path point.
4. Hit test handles first, then visible unlocked objects in reverse paint order using [M17 picking](../m17/geometry-and-bezier.md). Marquee and lasso compare in document space. Offer keyboard nudge, accessible object list, typed bounds and numeric handle inputs.

## Tool protocol

**Proposed API.** A custom tool receives typed Begin, Update, End and Cancel calls with logical and document positions, modifiers, target IDs and a surface-local transaction. Expose bounded overlay output and typed edits. Keep the tool instance local to the view. A custom shape provides bounds, emission and hit testing with the same transform and capacity rules. Register statically at setup.

A photo-crop tool stores the initial image-local rectangle, opposite corner and inverse transform on Begin. Update computes from that snapshot, applies aspect lock or center resize, clamps to image bounds and previews guides. End commits one changed rectangle. Cancel restores the original. The app owns the image and crop operation. Reuse this protocol for select, pan, pen, pencil, shape, text and transform tools. Test flips, stable group pivots and rotation. Tool replacement, pinch takeover or detach ends a preview once.

## Path editor

| Mode | Moving the outgoing offset to (6,8) |
|---|---|
| Corner | Incoming stays independent |
| Smooth | With previous incoming length 5, set incoming to (−3,−4) |
| Symmetric | Set incoming to (−6,−8) |
| Linear | Suppress handles and use straight segments |
| Automatic | Recompute neighboring tangents with a coincident-anchor guard |

Alt breaks symmetry. Shift constrains the angle before computing the opposite handle. A collapsed handle must never produce a non-finite unit vector. Double-click splits at the nearest parameter. For the [reference cubic](../m17/geometry-and-bezier.md), insert (4,6) with offsets (−2,0) and (2,0). Update adjacent offsets in the same history entry. Clicking the first anchor closes the path. **Implementation choice** for deletion is to retain surviving endpoint handles and reconnect, then apply their mode constraints. Lock the continuity policy in A11c and test undo restores exact original controls.

## Interchange and acceptance

T1/T2/T6–T8. Accept bounded absolute M/L/Q/C/Z path data with invariant numbers. Validate all commands before parsing into scratch storage. Round-trip `M0 0 C0 8 8 8 8 0` by evaluated shape. Reject unsupported commands, scripts, malformed and oversized input without revision changes. Full SVG documents are deferred.

In Studio edit a grouped path on one surface, observe the other, undo once, then overflow a second canvas by one point. Verify exact rollback, unchanged cameras, labelled fallback and zero warmed allocation. Test mobile gesture takeover and Web alternatives. Compare visible work to total document size and record actual counts.

## Implementation mapping

A11a (M18a.1), A11b (M18a.2), A11c (M18b), C11c (M18c), D11a (M18c.2), A11d (M18a.3), B11d (M18g), D11b (M18g.2), E11a (M18f), E11b (M18h). Follow the [slice order and ownership](../../milestones/m18.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
