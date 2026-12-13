namespace Ravia;

public sealed partial class InteractionController
{
    /// <summary>
    /// <see cref="GestureCapabilities.DoubleTapBackgroundOnly"/> seam: returns <c>true</c> when the topmost
    /// transform-aware <see cref="InteractionFlags.Clickable"/> hit at (<paramref name="x"/>, <paramref name="y"/>) is a
    /// different node nested inside <paramref name="target"/>, in which case the tap is neither recognized as the second
    /// tap nor recorded as a first tap, and it clears any pending first tap (0 B GC).
    /// </summary>
    private static bool IsDoubleTapOnClickableChild(FrameArena arena, in GestureTargetTable.Entry target, float x, float y)
    {
        if ((target.Capabilities & GestureCapabilities.DoubleTapBackgroundOnly) == 0)
        {
            return false;
        }

        HitTestMatch clickable = HitTester.HitTest(arena, x, y, InteractionFlags.Clickable);
        if (!clickable.Found ||
            (clickable.ComponentId == target.ComponentId && clickable.StableKey == target.StableKey))
        {
            return false;
        }

        return HitTester.IsNodeDescendantOf(arena.ActiveNodes, target.NodeIndex, clickable.NodeIndex);
    }
}
