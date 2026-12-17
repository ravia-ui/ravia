namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal uint OpenVideo(
        in Style style,
        in VideoProps props,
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

        if (props.DrmProtected)
        {
            node->Kind = ElementKind.NativeHost;
            node->NativeHostId = 0;

            if (_componentHost is not null && componentId != 0 && stableKey != 0)
            {
                _ = _componentHost.VideoSlots.AcquireForRender(
                    new ComponentId(componentId),
                    stableKey,
                    nodeIdx,
                    eventSlotId,
                    in props,
                    _componentHost.CurrentFrame,
                    out _,
                    out INativeHostSurface? drmUnderlay);
                node->NativeHostId = _componentHost.NativeHostSlots.AcquireForRender(
                    new ComponentId(componentId),
                    stableKey,
                    nodeIdx,
                    drmUnderlay,
                    _componentHost.CurrentFrame);
            }
        }
        else
        {
            node->Kind = ElementKind.Video;
            node->VideoHandle = VideoHandle.None;

            if (_componentHost is not null && componentId != 0 && stableKey != 0)
            {
                _ = _componentHost.VideoSlots.AcquireForRender(
                    new ComponentId(componentId),
                    stableKey,
                    nodeIdx,
                    eventSlotId,
                    in props,
                    _componentHost.CurrentFrame,
                    out VideoHandle existingHandle,
                    out _);
                node->VideoHandle = existingHandle;
            }
        }

        if (!string.IsNullOrEmpty(ariaLabel))
        {
            SetAccessibilityLabel(nodeIdx, componentId, stableKey, ariaLabel);
        }

        return nodeIdx;
    }

    internal void CloseVideo() => CloseContainer();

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
