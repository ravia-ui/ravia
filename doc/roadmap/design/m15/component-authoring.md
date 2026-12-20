# Authoring a component with FrameBuilder

[Design status and shared gates](../README.md) · [M15 checklist](../../milestones/m15.md) · [Contract and blocking tests](../../m15-component-authoring.plan.md#must-fail-matrix)

**Scheduled design.** API examples are proposals. Apply the M15 plan and its serial proofs before relying on them.

## Author contract

**Locked.** A custom control is an ordinary `RaviaComponent`. Mounting establishes identity. A developer overriding Render should only have to describe the view and distinguish its independent targets. A second CustomControl base would duplicate lifecycle, focus and event machinery. Keep the low-level builder available to owners of offscreen scenes.

**Proposed API** after the serial signature migration. This entire component has two activations and one derived label. No selfId, slot declaration, closure or per-frame string.

```csharp
public sealed class Stepper : RaviaComponent
{
    private const uint Down = 1, Up = 2;
    private int _value;

    public override void Render(scoped ref FrameBuilder b)
    {
        b.OpenRow(Style.Default);
        try
        {
            b.Button("Decrease"u8, key: Down);
            b.Button($"Increase ({_value})", key: Up);
        }
        finally { b.CloseRow(); }
    }

    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind != UiEventKind.Click) return;
        if (e.StableKey == Down) _value--;
        else if (e.StableKey == Up) _value++;
        else return;
        StateHasChanged();
    }
}
```

One button can omit its key, which defaults to 1. Two separate Stepper instances may both use 1 and 2. Inside repeated fragments use a keyed payload callback as described in [fragment dispatch](razor-and-fragments.md). Effective keys there include the fragment scope.

## Interaction and emission

1. Read `b.GetInteraction(Up)` before emitting the corresponding target. It returns an immutable snapshot of hover, press, focus and focus-ring visibility. Use default under suppression or when disabled. A disabled raw target must omit interactive flags and the handler slot.
2. Resolve local identity once for both lookup and emission. Open the accessible button, emit passive UTF-8 text and close even on truncation. Return the node index for metadata. Route interpolations straight into the arena. Precomputing `var s = $"Increase ({_value})"` defeats this.
3. Translate pointer release, keyboard and accessibility activation through the existing dispatch path. Dispatch owns mutation. Reading IsPressed and incrementing during Render would repeat an action on a layout retry.
4. Preserve explicit handlers for composite controls. Port Slider and NumericField separately. Compare focus traversal, measurement, test IDs, IME composition, touch minima, read-only state, preview and commit against the alpha.5 fixture.

## A third-party drawing control

**Proposed API** for the rendering portion of a draggable marker. The app supplies the style, fill and normalized position. The drag handler uses the last settled content bounds, clamps the pointer fraction and invalidates on change. At zero width defer the edit. Keep the start fraction for cancellation.

```csharp
var c = b.Canvas(style, InteractionMode.Drag);
try
{
    if (c.Width > 0 && c.Height > 0)
        c.DrawCircle(c.Width * fraction, c.Height / 2, 8, fill);
}
finally { c.Dispose(); }
```

Use stable distinct keys even on two passive measured canvases. Keep geometry in logical points. Check the final settled dimensions before accepting hit tests. Supply keyboard adjustment and a semantic value through the existing control APIs. A raw Begin/Commit/End sequence remains available for overlay children.

**Implementation choice subject to M15.0 proof.** Keep one private mutable cursor. Guard every forwarded write with a builder generation, open sequence and mutation revision. Advance both revisions together. A stale copy must fail before mutation. Reject competing builder writes, including interpolated handler construction and owner switches. On failed open skip commit and balance the skipped depth. Release exclusivity in finally. If ref safety or copy safety fails, retain the explicit sequence and review the plan delta.

## Acceptance

- T4/T7. Warm two steppers. Click Up on the second and settle twice. Values are 0 and 1. Repeat with keyboard and assistive activation. A stale ID after remount changes neither.
- T5/T7. From a non-friend package inspect remaining commands, points, gradient entries and UTF-8 bytes after earlier siblings. Test exact fit and one short independently. Reject an oversized batch before writing, draw a smaller fallback, then verify the next sibling. Distinguish truncation from an empty success.
- T5/T6/T8. Copy the scope, draw through one copy, attempt a stale write, throw and render a sibling. Check single commit, restored owner, no leaked skipped depth, CPU/GPU and supported Web parity at two device scales. Include allocation measurements on the successful warmed path.

## Implementation mapping

A8a (M15a), C8a (M15c.1), A8b (M15d), C8b (M15c.2), D8a (M15e), E8a (M15f.1), B8c (M15b.3), E8b (M15f.2). Follow the [slice order and ownership](../../milestones/m15.md#2-steps-per-slice). Record the applicable example, failure case and result under the existing test IDs.
