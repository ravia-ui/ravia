namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal uint OpenGpuViewport(
        in Style style,
        IGpuViewport? viewport,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        string? ariaLabel = null)
    {
        EnsureActive();

        uint nodeIdx = OpenContainer(in style, componentId, stableKey, interaction, eventSlotId);
        ElementNode* node = _nodes + nodeIdx;
        node->Kind = ElementKind.GpuViewport;
        node->ViewportHandle = GpuViewportHandle.None;

        if (_componentHost is not null && componentId != 0 && stableKey != 0)
        {
            _ = _componentHost.ViewportSlots.AcquireForRender(
                new ComponentId(componentId),
                stableKey,
                nodeIdx,
                viewport,
                _componentHost.CurrentFrame,
                out GpuViewportHandle existingHandle);
            node->ViewportHandle = existingHandle;
        }

        if (!string.IsNullOrEmpty(ariaLabel))
        {
            SetAccessibilityLabel(nodeIdx, componentId, stableKey, ariaLabel);
        }

        return nodeIdx;
    }

    internal void CloseGpuViewport() => CloseContainer();
}
