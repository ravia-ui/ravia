namespace Ravia;

public ref partial struct FrameBuilder
{
    /// <summary>
    /// Attaches Accessibility v2 <paramref name="states"/> and optional <paramref name="headingLevel"/> (<c>1..6</c>)
    /// to <paramref name="nodeIndex"/> with 0 B steady-state GC.
    /// </summary>
    public readonly void SetAccessibilityState(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        AccessibilityStates states,
        byte headingLevel = 0) =>
        _state.SetAccessibilityState(nodeIndex, componentId, stableKey, states, headingLevel);

    /// <summary>
    /// Attaches Accessibility v2 table/cell coordinate metadata to <paramref name="nodeIndex"/> with 0 B steady-state GC.
    /// </summary>
    public readonly void SetAccessibilityTableInfo(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        in AccessibilityTableCellInfo tableInfo) =>
        _state.SetAccessibilityTableInfo(nodeIndex, componentId, stableKey, in tableInfo);

    /// <summary>
    /// Marks <paramref name="nodeIndex"/> as a <see cref="FocusScope"/> container supporting 2D directional
    /// arrow-key navigation and/or inline <c>Tab</c> trapping with 0 B steady-state GC.
    /// </summary>
    public readonly void SetFocusScope(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        FocusScopeMode mode) =>
        _state.SetFocusScope(nodeIndex, componentId, stableKey, mode);
}
