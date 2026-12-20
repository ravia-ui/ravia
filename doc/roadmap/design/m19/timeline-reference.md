# Timeline reference application and editable source template

[Design status and shared gates](../README.md) · [M19 checklist](../../milestones/m19.md) · [Contract and blocking tests](../../m19-professional-workspaces.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M19 plan and its serial proofs before relying on them.

## What the developer receives

**Locked.** Timeline is app-owned source. The CLI supplies a starting point a developer can edit freely. No framework Timeline class, Ravia.Timeline package, codec, playback engine or mandatory project format. This example tests whether the common primitives are expressive enough for a professional editor.

```sh
ravia add component timeline --dry-run
ravia add component timeline
```

**Proposed API** after accepting required package references in the app.

```razor
<DockPanel Id="timeline" Title="Timeline">
    <Timeline Document="@Project" />
</DockPanel>
```

A standalone app can mount Timeline directly. Docking is optional. Before E12c use a local stub for workspace fixtures. The finished template must also build in a clean app without Studio.

## Reference view

Illustrative arrangement at 30 frames per second. Transport buttons and media content are app extension points. Use a synthetic playhead, thumbnail colors and deterministic waveform data for the template.

```text
┌────────────────────────────────────────────────────────────────┐
│  ◀  ▶  ■      00:00:04:12       Snap [on]         − ───●── +  │
├──────────────┬─────────────────────────────────────────────────┤
│              │ 0s         2s         4s         6s         8s  │
│              │ ┬──────────┬──────────┬──┬───────┬──────────┬   │
├──────────────┼──────────────────────────│──────────────────────┤
│ Video 1   ◉  │ [ Introduction ]         │[ Main scene       ]  │
│ Video 2   ◉  │          [ Overlay       │      ]               │
│ Audio 1   ◉  │ [ ≋≋≋≋≋≋≋≋≋≋≋≋≋≋≋≋≋≋≋≋≋≋│≋≋≋≋≋≋≋≋≋≋≋≋≋≋≋≋≋≋ ]  │
│ Opacity   ◉  │     ◆─────────◆──────────│────◆                 │
├──────────────┴──────────────────────────│──────────────────────┤
│                 Horizontal viewport                            │
└────────────────────────────────────────────────────────────────┘
```

Keep the track header column fixed during horizontal pan and align the ruler with the clip viewport. Vertical scrolling moves track labels and rows together. Clip the content before drawing the playhead, guides and selection handles. Use ordinary accessible controls for toolbar and track actions. Provide a keyboard-accessible logical selection and numeric alternatives to dragging.

## File and responsibility map

All five files live under `Components/Timeline/` in the application.

| File | App responsibility | Reuse |
|---|---|---|
| Timeline.cs | Mounted component, document parameter, view state, subscriptions and invalidation | [RaviaComponent](../m15/component-authoring.md), [M16 styles](../m16/style-resolution.md) |
| Timeline.Rendering.cs | Visible tracks, ticks, clips, trim handles, labels, synthetic waveform and playhead | Canvas, [time scale and bins](../m18/visualization.md) |
| Timeline.Interaction.cs | Hit regions, tool mode, move/trim policy, time candidates and change records | [viewport](../m17/viewport-and-interaction.md), [snap and history](../m17/snapping-selection-history.md) |
| TimelineDocument.cs | Track ordering, stable IDs, revision, frame rate and edit validation | typed deltas, optional [Inspector](../m18/property-inspector.md) |
| TimelineClip.cs | Integer start, exclusive end, stable clip ID, track, local easing data | [cubic geometry](../m17/geometry-and-bezier.md) |

Use Ravia.Geometry directly for easing. An app can add [Drawing](../m18/drawing.md) for a larger curve editor. Keep optional package dependencies out of the default template unless used. **Implementation choice** for media overlap, ripple edits, linked audio and project serialization belongs to the application. Document the sample's policy before relying on it in tests.

## Render and interaction walkthrough

1. Use integer frames for edits, half-open intervals [start,end) and a minimum duration of one frame. At 30 fps 00:00:04:12 is frame 132. Compute x = contentLeft + (frame − visibleStart) × pointsPerFrame in double precision before narrowing. Invert for input, quantize once from the original drag snapshot and document the tie rule. Derive time labels from the frame index. Never accumulate rounded frame deltas.
2. With contentLeft 120, visibleStart 60 and scale 2, frame 132 appears at x=264. Zoom to 4 there and set visibleStart to 96. The playhead stays at 264. A ruler drag updates the playhead without editing clip history. Keep vertical wheel scrolling independent of explicit zoom gestures.
3. Pick trim handles ahead of clip bodies. A body drag translates both endpoints. A trim changes one endpoint only. Use M17 time-boundary providers for grid, playhead and neighboring clip edges. Exclude the moving selection. Compare distances in logical points. Display the winning guide, clear on bypass or release, and retain hysteresis while latched.
4. At 2 points per frame move [90,120) by 18 frames. Its proposed end 138 is 4 pt from a neighbor at 140. With only this candidate enabled snap to [110,140). Release creates one edit. Undo restores [90,120). Repeat with Escape and with capture loss. Both restore without a new edit. The adjacent clip beginning at 140 owns frame 140.
5. Trim the start of [90,120) past the end. Clamp to 119. Test the reverse edge, keyboard nudges and a visibility toggle. For easing, edit two control handles in normalized clip time. Preserve endpoints and a single-valued time mapping. Evaluate the curve by solving x for local time before reading y. Group handle drag into one change.
6. Query visible rows and intersecting intervals before emission. Include clips beginning offscreen but extending into view. Avoid a node per clip or sample. Budget labels, path points and commands for remaining capacity. Reuse measured geometry and work buffers. Keep idle playback stopped and invalidate only changed views.

## Installation and acceptance

E12c extends AddCommand through a component partial and bundled versioned manifest. Dry run lists exact destination paths, namespace and required references without writes. Check project compatibility, path containment including symlinks, case collisions and existing edits before writing. Fail atomically. An unchanged reinstall is a no-op. Never replace user edits or install packages silently.

T6–T8. Generate a clean app, compile, publish AOT and replay the numeric cases with 1,000 clips. Record visible counts, allocations, dropped work and timing. Measure actual throughput on the target hardware. Edit one installed file, retry, and prove the edit survives. Verify stand-alone operation, keyboard navigation, reduced effects, unavailable media and idle silence.

## Implementation mapping

E12a (M19b.1), E12b (M19c), C12c (M19b.2), E12c (M19d), E12d (M19e). Follow the [slice order and ownership](../../milestones/m19.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
