namespace Ravia.Three.Components;

/// <summary>
/// The box around a canvas that has labels or accessible meshes (plan m10d F3b-4 H3): accessible buttons, then the 3D view,
/// then the labels. A canvas that never had either is a bare viewport, as before.
/// </summary>
public sealed partial class ThreeCanvas
{
    private const uint EpochCascadeCallSite = 4u;
    private const uint AccessibilityCallSite = 5u;
    private const uint OverlayCallSite = 6u;
    private const uint WrapperKey = 0x5448_5752u; // 'THWR'

    // Set after the first render with a label or accessible mesh, never cleared: unwrapping would move the viewport.
    private bool _wrapped;

    private string? Label => AccessibilityLabel ?? AriaLabel;

    /// <summary>Gives Style, TestId and the label to the wrapper, or to the view while there is none.</summary>
    private bool SyncViewIdentity(ThreeView view)
    {
        StyleOverride? style = _wrapped ? null : Style;
        string? testId = _wrapped ? null : TestId, label = _wrapped ? null : Label;
        if (Nullable.Equals(view.Style, style) && string.Equals(view.TestId, testId, StringComparison.Ordinal) &&
            string.Equals(view.AriaLabel, label, StringComparison.Ordinal))
        {
            return false;
        }

        view.Style = style;
        view.TestId = testId;
        view.AriaLabel = label;
        return true;
    }

    /// <summary>Starts a new epoch and, when wrapped, opens the wrapper and renders the accessible buttons under the view.</summary>
    private void BeginOverlay(scoped ref FrameBuilder b, ThreeState state, ComponentId selfId)
    {
        state.RenderEpoch++;
        state.Overlay?.BeginRender();
        if (!_wrapped) return;

        Style style = Ravia.Style.Default with { Width = Dimension.Percent(100), Height = Dimension.Percent(100) };
        Style?.ApplyTo(ref style);

        // The view fills the box exactly as it fills its own node when it is not wrapped.
        style.Position = style.Position == PositionMode.Absolute ? PositionMode.Absolute : PositionMode.Relative;
        style.Overflow = OverflowMode.Clip;
        style.Direction = FlexDirection.Column;
        style.Padding = Edges.Zero;
        style.GapRow = style.GapColumn = 0;
        uint node = b.OpenBox(in style, selfId.Value, WrapperKey);
        if (node != ElementNode.NoneIndex)
        {
            if (!string.IsNullOrEmpty(TestId)) b.SetTestId(node, selfId.Value, WrapperKey, TestId);
            if (!string.IsNullOrEmpty(Label))
            {
                b.SetAccessibilityLabel(node, selfId.Value, WrapperKey, Label);
                b.SetAccessibilityRole(node, selfId.Value, WrapperKey, AccessibilityRole.Group);
            }
        }

        if (!b.TryGetChild(selfId, AccessibilityCallSite, 0u, out ThreeAccessibilityLayer? layer, out ComponentId layerId))
        {
            layer = new ThreeAccessibilityLayer(state);
            layerId = b.MountChild(selfId, AccessibilityCallSite, 0u, layer);
            state.EnsureOverlay().AccessibilityLayer = layer;
        }

        layer.CanvasLabel = Label;
        b.RenderChild(layer, layerId, paramsChanged: false, forceRender: true);
    }

    /// <summary>Renders the labels over the view, closes the wrapper, and settles removals once the render is over.</summary>
    private void EndOverlay(scoped ref FrameBuilder b, ThreeState state, ComponentId selfId)
    {
        if (_wrapped)
        {
            if (!b.TryGetChild(selfId, OverlayCallSite, 0u, out ThreeOverlayLayer? layer, out ComponentId layerId))
            {
                layer = new ThreeOverlayLayer(state);
                layerId = b.MountChild(selfId, OverlayCallSite, 0u, layer);
                state.EnsureOverlay().OverlayLayer = layer;
            }

            b.RenderChild(layer, layerId, paramsChanged: false, forceRender: true);
            b.CloseBox();
        }

        if (state.Overlay is not null)
        {
            b.EnqueuePostPruneCallback(new RaviaCallback(this, static o => ((ThreeCanvas)o).FlushOverlay()));
        }
    }

    /// <summary>
    /// Runs after removed elements unmounted: wraps the canvas after its first label, renders again if a refused label can
    /// now take a freed slot, and refreshes the layers after a proxy went away. Trees no label needs are given back.
    /// </summary>
    private void FlushOverlay()
    {
        if (_state is not { IsDisposed: false, Overlay: { } registry }) return;
        registry.ReleaseUnusedRays();
        if (!_wrapped)
        {
            _wrapped = true;
            StateHasChanged();
        }
        else if (registry.HtmlRefused && registry.HtmlCount < OverlayRegistry.HtmlLimit)
        {
            StateHasChanged();
        }
        else if (registry.LayersStale)
        {
            registry.RefreshLayers();
        }
    }
}
