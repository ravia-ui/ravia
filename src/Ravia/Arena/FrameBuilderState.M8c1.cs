namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal readonly void SetAccessibilityState(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        AccessibilityStates states,
        byte headingLevel = 0)
    {
        EnsureActive();
        if (_componentHost is null || nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        _componentHost.AccessibilityMetadata.SetStateAndHeadingLevel(
            new ComponentId(componentId),
            stableKey,
            nodeIndex,
            states,
            headingLevel,
            _componentHost.CurrentFrame);
    }

    internal readonly void SetAccessibilityTableInfo(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        in AccessibilityTableCellInfo tableInfo)
    {
        EnsureActive();
        if (_componentHost is null || nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        _componentHost.AccessibilityMetadata.SetTableInfo(
            new ComponentId(componentId),
            stableKey,
            nodeIndex,
            in tableInfo,
            _componentHost.CurrentFrame);
    }

    internal readonly void SetFocusScope(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        FocusScopeMode mode)
    {
        EnsureActive();
        if (_componentHost is null || nodeIndex == ElementNode.NoneIndex || mode == FocusScopeMode.None)
        {
            return;
        }

        _componentHost.AccessibilityMetadata.SetFocusScope(
            new ComponentId(componentId),
            stableKey,
            nodeIndex,
            mode,
            _componentHost.CurrentFrame);
    }
}
