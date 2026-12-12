using Ravia.Bridge;

namespace Ravia.Host;

public sealed partial class ComponentScene<TRoot>
{
    /// <inheritdoc />
    public PredictiveBackState PredictiveBackState => _interaction.PredictiveBackState;

    /// <inheritdoc />
    public bool OnPredictiveBack(in PredictiveBackEvent e, FrameArena arena, ref SceneInvalidation invalidation)
    {
        bool handled = _interaction.HandlePredictiveBack(arena, _host, in e);
        if (_host.HasDirtyComponents)
        {
            invalidation.MarkDirty();
        }

        return handled;
    }

    /// <inheritdoc />
    public IWindowCloseGuard? TryGetRootCloseGuard() => _root as IWindowCloseGuard;

    /// <inheritdoc />
    public bool HasInteractiveHitAt(FrameArena arena, float logicalX, float logicalY)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (arena.HasOverlays &&
            (HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal | StyleFlags.OverlayDismissOnOutsideClick, out _) ||
             HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal | StyleFlags.OverlayFocusTrap, out _) ||
             HitTester.TryFindTopmostOverlay(arena, StyleFlags.OverlayPortal | StyleFlags.OverlayOccludesPointer, out _)))
        {
            return true;
        }

        HitTestMatch hit = HitTester.HitTest(
            arena,
            logicalX,
            logicalY,
            InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.PointerCapture);
        return hit.Found && !_host.AccessibilityMetadata.IsNodeDisabled(hit.NodeIndex);
    }
}
