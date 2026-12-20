# Live appearance, invalidation and future conditions

[Design status and shared gates](../README.md) · [M16 checklist](../../milestones/m16.md) · [Contract and blocking tests](../../m16-global-styling.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M16 plan and its serial proofs before relying on them.

## Public interaction

**Proposed API.** Bind the following actions once on a host service. A design system selects typed rules. The color scheme independently selects a palette.

```csharp
Appearance.SetDesignSystem(DesignSystems.Glass);
Appearance.SetColorScheme(ColorScheme.Dark);
Appearance.SetDesignSystem(DesignSystems.Compact);
```

If all calls precede the next frame, observe Compact and Dark together. If issued on distinct frames, retain focus, scroll, selection and component identity throughout. Setting Compact twice does no extra work. Unknown IDs leave the last snapshot intact.

## Window experiment

**Locked.** Track inheritance flags separately from effective values for both axes.

| Step | Window A | Window B | Expected work |
|---|---|---|---|
| Open both under Glass / Light | inherits | inherits | initial mounts |
| Pin B to Glass and Dark | Glass / Light | Glass / Dark | palette work in B only |
| Application selects Compact | Compact / Light | Glass / Dark | remeasure A only |
| Open C | unchanged | unchanged | C starts Compact / Light |
| Clear B's system override | unchanged | Compact / Dark | remeasure B, keep Dark |
| Close C with a queued change | live | live | no calls on disposed C |

Pinning a value that currently equals the default still changes future inheritance. OS scheme updates affect only followers of the OS setting. A host should marshal notifications to its UI thread, coalesce requests and publish one consistent snapshot before building the frame.

## Invalidation protocol

1. M16.0 defines the proposed `InvalidateStyles(uint version, StyleImpact impact)` seam and a fake. D9a produces changes while A9b tests invalidation independently. Connect after 9B.
2. Resolve against immutable generated provider tables. Record provider version and visual placement scope on dependent cached subtrees, including descendants. Push and restore scope on exceptions. For deferred overlays capture placement separately from callback ownership.
3. A palette-only substitution can reuse cached geometry. A paint descriptor change may require re-emission. Typography invalidates text metrics. Spacing or width invalidates layout. Combine impacts conservatively and use full invalidation when dependencies are incomplete. O(1) describes selecting a provider. Record scene rebuild cost separately.
4. Publish a valid Debug edit as a complete new version. Retain the last good provider on failure. A manifest shape change requires rebuilding. Never parse CSS on the frame path.
5. Preserve capture on paint change. If coordinates change during an edit use [M17 cancellation](../m17/viewport-and-interaction.md). Avoid synthetic commits on focus restoration. On reduced transparency or missing renderer support choose the documented opaque fallback.

## Future conditions

**Deferred.** Keep target, condition, declaration and value source distinct in compiler IR. A future container query uses a designated ancestor's logical inline size. For a 1200 px window containing a 200 px panel with two buttons, a 320 px threshold should choose the narrow arrangement. Today viewport utilities continue to see 1200 px. Future settlement needs bounded passes and a defined fallback when size depends on the selected rule.

A scroll timeline could map offsets 100 to 300 into progress 0 to 1, clamped outside the interval. At offset 150 progress is 0.25. Start with paint-only properties and event-driven invalidation. Define zero-range and reduced-motion behavior before shipping. Reject unsupported author syntax today. Add no speculative per-node storage or ticking.

## Acceptance

T4–T7. Record request count, snapshots, dirty subtrees, text measures, layout solves and frames for the window experiment, same-value updates and bad reload. Test reduced effects, keyboard focus, a cached second window and supported Web paths. Measure zero warmed allocation and no frames after settlement.

## Implementation mapping

A9b (M16a.2), D9a (M16d.1), E9a (M16i), A9c (M16a.3), B9d (M16g.1), B9e (M16g.2), D9b (M16d.2), E9b (M16h), E9c (M16j). Follow the [slice order and ownership](../../milestones/m16.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
