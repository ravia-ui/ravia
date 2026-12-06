namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal readonly void RegisterFlipLayoutTarget(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        in FlipLayoutSpec spec)
    {
        EnsureActive();
        if (_suppressInteractionDepth > 0 ||
            !ownerId.IsValid ||
            stableKey == 0 ||
            nodeIndex == ElementNode.NoneIndex ||
            _componentHost?.FlipLayouts is not { } flipLayouts)
        {
            return;
        }

        flipLayouts.RegisterTarget(ownerId, stableKey, nodeIndex, in spec, _componentHost.CurrentFrame);
    }

    internal readonly bool TryGetScrollMetrics(
        ComponentId ownerId,
        uint stableKey,
        out float offsetX,
        out float offsetY,
        out float viewportWidth,
        out float viewportHeight,
        out float contentWidth,
        out float contentHeight)
    {
        EnsureActive();
        if (_componentHost is not null && ownerId.IsValid && stableKey != 0)
        {
            return _componentHost.ScrollStates.TryGetMetrics(
                ownerId,
                stableKey,
                out offsetX,
                out offsetY,
                out viewportWidth,
                out viewportHeight,
                out contentWidth,
                out contentHeight);
        }

        offsetX = offsetY = viewportWidth = viewportHeight = contentWidth = contentHeight = 0f;
        return false;
    }
}
