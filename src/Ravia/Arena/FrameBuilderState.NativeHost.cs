namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal uint OpenNativeHost(
        in Style style,
        INativeHostSurface? host,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        string? ariaLabel = null)
    {
        EnsureActive();

        uint nodeIdx = OpenContainer(in style, componentId, stableKey, interaction, eventSlotId);
        if (nodeIdx == ElementNode.NoneIndex)
        {
            return ElementNode.NoneIndex;
        }

        ElementNode* node = _nodes + nodeIdx;
        node->Kind = ElementKind.NativeHost;
        node->NativeHostId = 0;

        if (_componentHost is not null && componentId != 0 && stableKey != 0)
        {
            node->NativeHostId = _componentHost.NativeHostSlots.AcquireForRender(
                new ComponentId(componentId),
                stableKey,
                nodeIdx,
                host,
                _componentHost.CurrentFrame);
        }

        if (!string.IsNullOrEmpty(ariaLabel))
        {
            SetAccessibilityLabel(nodeIdx, componentId, stableKey, ariaLabel);
        }

        return nodeIdx;
    }

    internal void CloseNativeHost() => CloseContainer();
}
