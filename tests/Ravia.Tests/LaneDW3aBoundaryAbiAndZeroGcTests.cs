using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

/// <summary>Lane D Wave 3a — Must-Fail #8 (WebView rows): Swift ABI parity, package boundaries and 0 B GC seam paths.</summary>
public sealed class LaneDW3aBoundaryAbiAndZeroGcTests
{
    [Fact]
    public void ZeroGc_WebViewSteadyStateRerender_120Frames()
    {
        using var fx = new WebViewFixture();
        fx.Web.Source = "https://a.example/";
        for (int i = 0; i < 8; i++)
        {
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            fx.Host.Touch();
            _ = fx.Loop.StepIfDirty();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta);
        Assert.Single(fx.Service.Instances);
        Assert.True(fx.Backend.SyncCount >= 120);
    }

    [Fact]
    public void ZeroGc_OcclusionRouterAndFrameMath_120Frames()
    {
        using var fx = new WebViewFixture();
        fx.Web.Source = "https://a.example/";
        _ = fx.Loop.StepIfDirty();
        var entries = new OverlayOcclusionEntry[NativeOverlayOcclusion.MaxEntries];
        var blockers = new OverlayRect[NativeOverlayOcclusion.MaxBlockers];
        NativeHostPlacement placement = LaneDW3aTestSupport.Placement(10.4f, 20f, 300f, 200f, 0f, 0f, 200f, 150f);
        var snap = default(OverlayInputSnapshot);
        _ = snap.TryAddBlocker(new OverlayRect(50, 50, 20, 20));
        _ = snap.TryAddOverlay(new OverlayRect(0, 0, 200, 200), 1, false);
        var state = default(OverlayRouterState);
        float sink = 0f;

        Run(1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Run(120);
        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, delta);
        Assert.NotEqual(0f, sink);

        void Run(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                int count = NativeOverlayOcclusion.Compute(fx.Arena, entries, blockers, out int blockerCount, out int mask);
                sink += count + blockerCount + mask + NativeOverlayOcclusion.IndexOfHost(entries.AsSpan(0, count), 1u);
                NativeOverlayFrameMath.Compute(in placement, 600f, containerFlipped: i % 2 == 0, 2f, out OverlayFrames f);
                NativeOverlayFrameMath.ComputePixels(in placement, 2.625f, out OverlayPixelFrames px);
                sink += f.ClipX + px.ClipLeft;
                OverlayRoute down = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Down, i % 200, 10, 1));
                _ = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Drag, (i * 7) % 300, 10, 1));
                _ = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Up, 5, 10, 0));
                _ = OverlayInputRouter.Decide(ref state, in snap, new OverlayInputEvent(OverlayInputKind.Key, firstResponderInOverlay: true));
                _ = OverlayInputRouter.OnSnapshotChanged(ref state, in snap);
                sink += (int)down.Target;
            }
        }
    }
}
