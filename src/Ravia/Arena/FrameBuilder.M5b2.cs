namespace Ravia;

public unsafe ref partial struct FrameBuilder
{
    /// <summary>
    /// Registers an emitted node as a declarative FLIP layout-motion target (<c>transition-layout</c>)
    /// on the attached <see cref="IComponentHost"/> (0 B steady-state GC; no-op when interaction is
    /// suppressed, such as inside floating <c>&lt;Draggable&gt;</c> drag-ghost overlays).
    /// </summary>
    public readonly void RegisterFlipLayoutTarget(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        in FlipLayoutSpec spec) =>
        _state.RegisterFlipLayoutTarget(ownerId, stableKey, nodeIndex, in spec);

    /// <summary>
    /// Reads current viewport, content, and offset metrics for a <c>&lt;ScrollView&gt;</c> owned by
    /// (<paramref name="ownerId"/>, <paramref name="stableKey"/>) without mutating scroll state (0 B GC).
    /// </summary>
    public readonly bool TryGetScrollMetrics(
        ComponentId ownerId,
        uint stableKey,
        out float offsetX,
        out float offsetY,
        out float viewportWidth,
        out float viewportHeight,
        out float contentWidth,
        out float contentHeight) =>
        _state.TryGetScrollMetrics(
            ownerId,
            stableKey,
            out offsetX,
            out offsetY,
            out viewportWidth,
            out viewportHeight,
            out contentWidth,
            out contentHeight);
}
