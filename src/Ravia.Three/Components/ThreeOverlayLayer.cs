namespace Ravia.Three.Components;

/// <summary>
/// Draws the canvas's <c>&lt;Html&gt;</c> labels and the focus ring of its accessible meshes over the 3D view (plan m10d F3b-4
/// H5). It adds no node of its own: every box is an absolute child of the canvas wrapper.
/// </summary>
internal sealed class ThreeOverlayLayer(ThreeState state) : RaviaComponent
{
    private const uint HtmlCallSite = 1u;
    private const uint RingKey = 0x5448_4652u; // 'THFR'
    private const float RingWidth = 2;

    internal void Refresh() => StateHasChanged();

    /// <inheritdoc />
    public override void Render(scoped ref FrameBuilder b)
    {
        if (state.Overlay is not { } registry) return;
        ComponentId selfId = b.OwnerId;

        // Label content belongs to its author, which finished rendering before this layer: what the content reads is not
        // counted for the author's page. Reading it here makes the page render again when one of these changes.
        _ = b.Localization;
        _ = b.IsRtl;
        _ = b.IsBreakpointActive(ResponsiveBreakpoints.None);
        _ = b.ViewportWidth;
        for (int i = 0; i < registry.HtmlCount; i++)
        {
            int index = registry.HtmlOrder[i];
            ref OverlayRegistry.HtmlSlot slot = ref registry.Html[index];
            // Removed in this very render: its content may already be invalid. It unmounts after the render.
            if (!registry.IsCurrent(slot)) continue;
            uint sequence = slot.Sequence;
            if (!b.TryGetChild(selfId, HtmlCallSite, sequence, out HtmlSlotHost? host, out ComponentId hostId))
            {
                host = new HtmlSlotHost(state, sequence);
                hostId = b.MountChild(selfId, HtmlCallSite, sequence, host);
            }

            host.Slot = index;
            // The content's components belong to the label's author: skipping one render would unmount them.
            b.RenderChild(host, hostId, paramsChanged: false, forceRender: true);
        }

        RenderFocusRing(ref b, registry, selfId);
    }

    private void RenderFocusRing(scoped ref FrameBuilder b, OverlayRegistry registry, ComponentId selfId)
    {
        InteractionSnapshot focus = b.Interaction;
        if (registry.AccessibilityLayer is not { } layer || focus.FocusedComponentId == 0 || focus.FocusedComponentId != layer.Id.Value ||
            !b.ShouldShowFocusRing(focus.FocusedComponentId, focus.FocusedStableKey))
        {
            return;
        }

        // Focus parked by the accessibility layer after its mesh went away is on the whole view.
        var area = new OverlayRegistry.Bounds(0, 0, state.Size.X, state.Size.Y);
        for (int i = 0; i < registry.ProxyCount; i++)
        {
            ref OverlayRegistry.ProxySlot slot = ref registry.Proxies[registry.ProxyOrder[i]];
            if (!slot.Visible || ThreeAccessibilityLayer.Key(slot.Sequence) != focus.FocusedStableKey) continue;
            area = slot.Area;
            break;
        }

        Style style = ThreeAccessibilityLayer.Cover(area) with
        {
            BorderWidth = RingWidth,
            BorderColor = ColorToken.FromTheme(ThemeColorId.FocusRing),
            BorderRadius = Corners.All(4),
        };
        _ = b.OpenBox(in style, selfId.Value, RingKey);
        b.CloseBox();
    }
}
