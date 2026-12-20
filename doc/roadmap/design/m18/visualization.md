# Visualization scales, series, interaction and streaming

[Design status and shared gates](../README.md) · [M18 checklist](../../milestones/m18.md) · [Contract and blocking tests](../../m18-drawing-visualization.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M18 plan and its serial proofs before relying on them.

## Why a general DataView

**Locked.** A plot, waveform and profiler share domain mapping, reduction and interaction. Keep these capabilities in optional Ravia.Visualization. LineChart, BarChart and Sparkline compose the same machinery. A dashboard can omit Drawing and Inspector. An app timeline may consume a scale without accepting DataView's plot layout or introducing a framework Timeline.

**Proposed API** for two registered series. The application owns both data sources.

```razor
<DataView>
    <TimeScale Axis="X" />
    <LinearScale Axis="Y" />
    <GridLines />
    <LineSeries Data="@FrameTimes" />
    <LineSeries Data="@GpuTimes" />
    <Crosshair />
</DataView>
```

Render one measured plot surface. Child declarations contribute descriptors. Avoid one node per datum. Draw axes and grid, clipped series in declared order, then cursor, range selection, labels and accessible summaries.

## Registration under memoization

M18.0 must demonstrate an independently compiled series with two stable IDs A and B. Use a typed cascading context with membership version. A membership or order change must invalidate the declaration fragment before cached children would be skipped. Use a declared order/version input where necessary. Stage the new ordered IDs, reuse descriptors by ID, prune removed entries after a complete pass and publish together. Never clear registrations on an ordinary cache hit.

| Frame | Input | Required output |
|---|---|---|
| 1 | A,B | two distinct descriptors |
| 2 | unchanged, cache hit | A,B remain visible without registration churn |
| 3 | B,A | order reverses, identity survives |
| 4 | B only | A unsubscribed and absent from hover |
| 5 | new B samples | data version changes without rebuilding membership |

If public invalidation cannot guarantee the trace, freeze an explicit ordered typed series parameter at sync and update examples before parallel work. No special Razor lowering or friend access.

## Coordinates and interaction

**Proposed API.** A scale implements Map, TryInvert and bounded tick generation. A view owns domain, measured plot rectangle and range-change source. A series supplies a stable ID, data version, visible-range reader, draw routine and original-sample lookup.

For domain [1000,1100] ms and screen [20,420], x=1025 maps to 120. Zoom by two there. Keep the same 25% fraction, so the new domain is [1012.5,1062.5]. Subtract the visible origin in double precision before narrowing. A vertical axis may invert its screen range. Normalize reversed bounds, pad constant domains and break at non-finite data. Positive logarithmic axes interpolate logs and reject nonpositive values. Categories retain declared order. Define time units and display zone explicitly, e.g. elapsed milliseconds for profiler data.

Generate ticks against measured label spacing. Format directly into arena UTF-8. Pan changes domain. RangeChanged carries source identity so linked axes do not echo updates. Crosshair searches the original visible data and reports a real sample, even if a reduced envelope covers it. Handle empty, one-point and duplicate-time series deterministically.

## Chart reference and series behavior

Use elapsed milliseconds [0,10,20,30] with CPU [8,12,8,8] and GPU [4,4,4,4]. The diagram shows sample markers and a crosshair at 30 ms. The two values at the right represent one shared tooltip.

```text
┌───────────────────────────────────────────────────────────────────────────────┐
│ Frame time (ms)                   [x] CPU     [x] GPU     [ ] Annotations     │
│  12 ┤             ●           │                                               │
│   8 ┤       ●           ●     ●       CPU  8 ms                               │
│   4 ┤       ○     ○     ○     ○       GPU  4 ms                               │
│   0 └───────┬─────┬─────┬─────┬────   elapsed (ms)                            │
│             0    10    20    30                                               │
│ Selection   10–30 ms                    Left / Right inspect samples          │
└───────────────────────────────────────────────────────────────────────────────┘
```

**Proposed behavior for C11b.** Freeze baseline, category width, interval boundary and tie policies at M18.0. Use the same transforms, clipping, original-sample identity and keyboard lookup in DataView and the simple chart wrappers.

| Series | Draw and pick | Reproducible check |
|---|---|---|
| Line | Connect samples in the declared order within a finite run. Pick the nearest original sample for inspection. | Replace CPU at 20 with NaN. No line spans 10 to 30. |
| Area | Close each finite run to its baseline and clip to the plot. A log scale needs an explicit positive baseline. | Fill to zero on a linear scale. The gap stays empty and the tooltip reports the original series value. |
| Bar | Allocate a band per category and stable sub-bands for grouped series. Draw between the baseline and value. Pick the occupied rectangle. | Plot −2 and +3 around zero. They extend in opposite directions and retain their signs when inspected. |
| Scatter | Project independent pairs without connecting segments. Pick by screen distance within the hit radius, then stable ID on ties. | Put two IDs at one location, reorder storage and confirm deterministic selection. |
| Interval | Draw a start/end span in its lane. Use half-open bounds for domain lookup. Reject reversed spans with a diagnostic. | At 10, [0,10) and [10,20) resolve to the second interval only. |

### Overlay and selection trace

1. Place an annotation at elapsed time 10. Enabling annotations projects the marker through the current scale. Pan it offscreen and back. Its value stays fixed in domain coordinates. Passive annotations must not steal pointer capture.
2. With both series visible, inspect 10 using the pointer and keyboard. Expect CPU 12 and GPU 4. Show units, preserve an accessible text equivalent and keep the tooltip within the viewport. Missing samples show an unavailable value. Never interpolate across a gap.
3. Hide CPU using the legend. Remove its marks and tooltip entry while keeping its descriptor and legend focus. Restore CPU and confirm the same ID and order. Keep the fixture's axis range fixed so visibility and rescaling are independently testable.
4. Drag from 30 back to 10. Preview the normalized domain range [10,30]. Release publishes one completed selection with a source ID. A linked view must not echo it. Escape during a replacement drag restores the previous selection. A selection does not implicitly zoom the view.
5. Pan while selected, then remove a series. Preserve the domain selection, discard stale series-specific hover and unsubscribe removed data. Compare wrappers with equivalent DataView configurations. Sparkline may omit axis chrome while preserving sample and gap semantics.

Run these cases with bounded fixture data before C11d adds reduction. At integration replay them against the reduced path, especially gaps, hidden series and tooltip lookup.

## Dense data and third-party series

**Implementation choice.** A producer writes preallocated ring storage and publishes a complete batch with a monotonic version. Readers need a stable snapshot through emission. Use ownership handoff or version validation before publishing output. Never block the UI waiting for the producer. Count overwrites, coalesce wakeups and stop subscriptions on removal.

1. Restrict work to the visible range plus boundary samples needed for clipping. Group by projected screen bin. Preserve temporal order of extrema and representable gaps. For [2,9,1,3] the peak precedes the trough. Sorting extrema by value reverses that excursion.
2. Split on invalid samples. For [2,9,NaN,1,3] draw no connecting line over the gap. If fragments overflow, emit a disconnected min/max envelope and report incomplete. Preflight shared Canvas capacity including labels and gradients.
3. An external waveform can emit a vertical amplitude interval per bin. A histogram aggregates counts, a heatmap aggregates bounded cells. Expose original-sample queries, labelled axes and keyboard inspection for each. Keep domain semantics in the series.

## Acceptance

T3/T4/T6–T8. Compare a 100,000-point workload to a reference and stream one million samples with spikes and alternating gaps. Record visible count, commands, dropped batches, memory, warmed allocations and idle wakes. Exhaust earlier sibling resources. Replay the registration table and linked range change on Web and native. The profiler consumes exported snapshots without recursively sampling itself.

## Implementation mapping

C11a (M18d.1), C11b (M18d.2), C11d (M18d.3), A11d (M18a.3), B11d (M18g), D11b (M18g.2), E11a (M18f), E11b (M18h). Follow the [slice order and ownership](../../milestones/m18.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
