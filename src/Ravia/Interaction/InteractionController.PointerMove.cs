namespace Ravia;

public sealed partial class InteractionController
{
    private InteractionFlags _capturedFlags;

    /// <summary>
    /// True when active pointer capture belongs to a non-<c>&lt;TextInput&gt;</c> target that
    /// explicitly subscribed to <see cref="InteractionFlags.PointerMove"/> + <see cref="InteractionFlags.PointerCapture"/>
    /// (e.g., an interactive <c>&lt;GpuViewport&gt;</c>), allowing mobile touch drags to bypass 8pt scroll promotion.
    /// </summary>
    public bool HasRawPointerMoveCapture(ComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (_pressView != null && _viewClaimed) return true;
        if (!HasPointerCapture)
        {
            return false;
        }

        const InteractionFlags Required = InteractionFlags.PointerMove | InteractionFlags.PointerCapture;
        if ((_capturedFlags & Required) != Required)
        {
            return false;
        }

        return !host.TextInputStates.Contains(_capturedComponentId, _capturedStableKey);
    }

    private bool DispatchCapturedPointerMove(
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers,
        uint hitNodeIndex)
    {
        if ((_capturedFlags & InteractionFlags.PointerCapture) == 0 ||
            (_capturedFlags & InteractionFlags.PointerMove) == 0 ||
            _capturedEventSlotId == 0)
        {
            return false;
        }

        _ = host.DispatchEvent(
            new ComponentId(_capturedComponentId),
            _capturedEventSlotId,
            new UiEvent(
                UiEventKind.PointerMove,
                pointerX: x,
                pointerY: y,
                modifiers: (byte)modifiers,
                nodeIndex: hitNodeIndex,
                stableKey: _capturedStableKey));
        return true;
    }

    private static bool DispatchHoveredPointerMove(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers)
    {
        HitTestMatch moveHit = HitTester.HitTest(arena, x, y, InteractionFlags.PointerMove);
        if (!moveHit.Found || moveHit.EventSlotId == ElementNode.NoEventSlot)
        {
            return false;
        }

        _ = host.DispatchEvent(
            new ComponentId(moveHit.ComponentId),
            moveHit.EventSlotId,
            new UiEvent(
                UiEventKind.PointerMove,
                pointerX: x,
                pointerY: y,
                modifiers: (byte)modifiers,
                nodeIndex: moveHit.NodeIndex,
                stableKey: moveHit.StableKey));
        return true;
    }
}
