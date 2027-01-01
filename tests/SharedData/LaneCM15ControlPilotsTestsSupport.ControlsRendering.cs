using Xunit;

namespace Ravia.Tests;

/// <summary>Helpers of the <c>LaneCM15ControlPilotsTests</c> cases, used by more than one suite.</summary>
internal static partial class LaneCM15ControlPilotsTestsSupport
{
    internal const uint NumericInputKey = 0x4E55_4D49u;
    internal const uint NumericDecBtnKey = 0x4E55_4D44u;
    internal const uint NumericIncBtnKey = 0x4E55_4D50u;

    internal static int FindSliderThumbNodeIndex(FrameArena arena, int hitNodeIndex)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        uint trackIndex = nodes[hitNodeIndex].FirstChildIndex;
        Assert.NotEqual(ElementNode.NoneIndex, trackIndex);
        uint thumbIndex = nodes[(int)trackIndex].NextSiblingIndex;
        Assert.NotEqual(ElementNode.NoneIndex, thumbIndex);
        return (int)thumbIndex;
    }
}
