using Xunit;

namespace Ravia.Runtime.Tests;

/// <summary>
/// Full-host <c>D9b</c> (<c>M16d.2</c>) platform appearance blocking verification covering
/// Must-Fail gates <c>MF1</c>–<c>MF6</c> and review regressions.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneDM16PlatformAppearanceTests
{
    [Fact]
    public void H12_FreshFrameArenaMarkPreserveFocusAllocatesZeroBytesOnFirstMarkAndGrowth()
    {
        // Warm JIT on a separate arena so measurements isolate FrameArena bitset allocations strictly.
        using (var warmupArena = new FrameArena())
        {
            FrameBuilder wb = warmupArena.BeginFrame(400f, 300f, 1f);
            uint wRoot = wb.OpenCol(Ravia.Style.Default, 1u, 1u);
            wb.MarkPreserveFocus(wRoot);
            wb.CloseCol();
            Assert.True(warmupArena.IsPreserveFocus(wRoot));
        }

        // Fresh FrameArena: 0 B allocated on VERY FIRST mark AND across growth past 8, 16, and 64 distinct nodes!
        using var freshArena = new FrameArena();
        FrameBuilder b = freshArena.BeginFrame(400f, 300f, 1f);
        _ = b.OpenCol(Ravia.Style.Default, 1u, 1u);

        Span<uint> nodeIndices = stackalloc uint[72];
        for (int i = 0; i < nodeIndices.Length; i++)
        {
            nodeIndices[i] = b.Box(Ravia.Style.Default, 1u, (uint)(100 + i));
        }

        uint unmarkedIdx = b.Box(Ravia.Style.Default, 1u, 999u);
        b.CloseCol();

        long beforeFirstMark = GC.GetAllocatedBytesForCurrentThread();
        b.MarkPreserveFocus(nodeIndices[0]);
        long firstMarkDelta = GC.GetAllocatedBytesForCurrentThread() - beforeFirstMark;
        Assert.Equal(0L, firstMarkDelta);

        long beforeGrowth = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 1; i < nodeIndices.Length; i++)
        {
            b.MarkPreserveFocus(nodeIndices[i]);
        }

        for (int i = 0; i < nodeIndices.Length; i++)
        {
            if (!freshArena.IsPreserveFocus(nodeIndices[i]))
            {
                Assert.Fail($"Expected node index {nodeIndices[i]} to be marked preserve-focus.");
            }
        }

        long growthDelta = GC.GetAllocatedBytesForCurrentThread() - beforeGrowth;
        Assert.Equal(0L, growthDelta);
        Assert.False(freshArena.IsPreserveFocus(unmarkedIdx));
    }
}
