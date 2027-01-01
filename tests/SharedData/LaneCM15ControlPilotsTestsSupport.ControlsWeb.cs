namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneCM15ControlPilotsTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneCM15ControlPilotsTestsSupport
{
    internal static int FindParentNodeIndex(FrameArena arena, uint childIndex)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint cur = nodes[i].FirstChildIndex;
            while (cur != ElementNode.NoneIndex)
            {
                if (cur == childIndex)
                {
                    return i;
                }

                cur = nodes[(int)cur].NextSiblingIndex;
            }
        }

        throw new Xunit.Sdk.XunitException($"Parent of node {childIndex} not found.");
    }

    internal static StyleOverride BuildResetPatchOverride()
    {
        Style values = Style.Default with
        {
            Padding = new Edges(0f, 20f, 0f, 20f),
            BorderWidth = 0f,
            Background = ColorToken.Transparent,
        };
        return new StyleOverride(
            in values,
            StyleOverrideMask.PaddingLeft |
            StyleOverrideMask.PaddingRight |
            StyleOverrideMask.BorderWidth |
            StyleOverrideMask.Background);
    }

    internal static StyleOverride BuildDirectP4Px5Border0BgTransparentOverride()
    {
        Style p4Values = Style.Default with { Padding = Edges.All(16f) };
        var p4 = new StyleOverride(
            in p4Values,
            StyleOverrideMask.PaddingTop |
            StyleOverrideMask.PaddingRight |
            StyleOverrideMask.PaddingBottom |
            StyleOverrideMask.PaddingLeft);
        StyleOverride reset = BuildResetPatchOverride();
        return StyleOverride.Merge(in p4, in reset);
    }
}
