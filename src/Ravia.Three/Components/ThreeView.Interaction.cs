namespace Ravia.Three;

public sealed partial class ThreeView
{
    private ViewRoute? _route;
    bool IViewTarget.Interactive => OwnerState is { IsDisposed: false } s && (s.Control != null || s.Input?.Registry.Count > 0 || s.HasActiveEditor);

    // A second finger ends an edit also where nothing can pinch.
    bool IViewTarget.Navigable => OwnerState is { } s && (s.Control?.CanPinch == true || s.Input?.HoldsEdit == true);
    internal void CancelRoute() => _route?.Reset();
    void IViewTarget.ResetInput() => OwnerState?.Input?.Cancel();
    void IViewLifetime.BeforeDetach()
    {
        // Give the mouse back first, whatever a callback does afterwards.
        try { OwnerState?.UnlockPointer(); }
        finally { _route?.Reset(); }
    }

    /// <inheritdoc/>
    public override void DispatchEvent(int slotId, in UiEvent e)
    {
        if (slotId == 1 && _route is { Sending: true } route && route.Owner.Value == Id.Value &&
            e.StableKey == ViewportStableKey && OwnerState?.Input is { } input)
            input.Dispatch(ref route.Input);
    }
}
