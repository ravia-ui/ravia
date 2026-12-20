# Geometry, curve insertion and picking

[Design status and shared gates](../README.md) · [M17 checklist](../../milestones/m17.md) · [Contract and blocking tests](../../m17-geometry-editing.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M17 plan and its serial proofs before relying on them.

## Public geometry

**Locked.** Ravia.Geometry depends only on the BCL and System.Numerics. A drawing tool, a timeline easing editor and a non-UI test must share the same calculations. Use Vector2 and Matrix3x2, value segments for line, quadratic, cubic, arc and ellipse, spans for polylines and polygons and persistent PathGeometry records with stable anchor IDs. A CanvasPath is a transient rendering packet.

**Proposed API** and reference cubic.

```csharp
var curve = new CubicBezier(new Vector2(0, 0), new Vector2(0, 8),
                            new Vector2(8, 8), new Vector2(8, 0));
var point = curve.Evaluate(0.5f);
var hit = curve.ClosestPoint(new Vector2(4, 7));
curve.Split(hit.Parameter, out var left, out var right);
```

Expect point (4,6), hit parameter 0.5, squared distance 1 and horizontal tangent. Exact bounds are [0,8] × [0,6]. Using control hull height 8 as the exact selection bounds would move the transform pivot.

## Construction and error

1. Reject non-finite inputs and parameters outside [0,1]. For controls A,B,C,D interpolate adjacent pairs at t into P,Q,R. Interpolate P,Q and Q,R into U,V, then U,V into X. Return (A,P,U,X) and (X,V,R,D). At 0.5 the inserted anchor X has absolute neighbors (2,6) and (6,6). Preserve original endpoint IDs. An editor can reuse the existing endpoint at t=0 or 1 to avoid duplicates.
2. Solve derivative roots independently for x and y inside the interval. Include endpoints, reduce degenerate equations correctly and handle arc extrema within the swept angle. Expose Tangent and TryNormal. A zero derivative cannot define a normal.
3. **Implementation choice.** Subdivide using caller-provided scratch storage and a depth cap. Track the original parameter interval per work item. For nearest point compare endpoints and candidate intervals, prune only using conservative distance bounds and refine the best surviving intervals. A single Newton seed can miss another branch of a loop.
4. Use tolerance-bounded approximations for length and intersections. Distinguish tolerance reached, capacity exhausted, singular inverse and invalid input. Do not silently return a partial path as complete. Freeze tolerance, transform range, depth, maximum writes and precision baseline in M17.0. Compare with an independent double-precision reference. Keep length error separate from screen-space pick tolerance.

## Picking pipeline

Query visible bounds inflated for stroke width and handle radius. Transform candidates back to object space for fill winding or even-odd tests. Compare final distances in logical screen points, especially under unequal axis scale. Check overlays first, then visible unlocked objects front to back with stable ID ties. A full candidate span requires a bounded fallback scan over the eligible set. A nearer object outside the first batch must still win.

An application shape supplies conservative bounds and a narrow hit test using the same coordinate contract. Keep application records outside the kernel. A spatial index is an implementation choice validated against brute force, including edits that invalidate ancestor bounds.

## Acceptance

T1/T2/T7/T8. Evaluate both halves against the original parameterization at multiple split values. Include loops, cusps, near-linear curves, coincident endpoints, shared intersections, zero length and large coordinates. Invert a singular matrix, overflow scratch by one and pick overlapping locked shapes. Record worst error and warmed allocations with the same fixtures used by [Drawing](../m18/drawing.md).

## Implementation mapping

A10a (M17a), A10b (M17d), C10b (M17b), C10c (M17e), A10c (M17d.2), E10c (M17g.2), E10d (M17h). Follow the [slice order and ownership](../../milestones/m17.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
