using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class VideoAndNativeHostTests
{
    [Fact]
    public void FrameBuilder_ViewportDimensions_And_ViewportEpoch_InvalidateMemoizedChildrenOnResize()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var child = new ViewportTrackingChild();
        var root = new ViewportTrackingRoot(child);
        ComponentId rootId = host.MountRoot(root);

        // Frame 1: initial 800x600 viewport.
        host.BeginRenderFrame();
        FrameBuilder b1 = arena.BeginFrame(800f, 600f, 1f, default, host);
        host.RenderRoot(ref b1, rootId);
        Assert.Equal(1, child.RenderCount);
        Assert.Equal(800f, child.LastViewportWidth);
        Assert.Equal(600f, child.LastViewportHeight);
        uint epoch1 = arena.ViewportEpoch;

        // Frame 2: same viewport -> child MUST memoize (0 extra renders).
        host.BeginRenderFrame();
        FrameBuilder b2 = arena.BeginFrame(800f, 600f, 1f, default, host);
        host.RenderRoot(ref b2, rootId);
        Assert.Equal(epoch1, arena.ViewportEpoch);
        Assert.Equal(1, child.RenderCount);
        Assert.True(host.MemoizedSubtreeHitCount >= 1);

        // Frame 3: horizontal resize 1400x600 -> ViewportEpoch increments, child MUST re-render immediately!
        host.BeginRenderFrame();
        FrameBuilder b3 = arena.BeginFrame(1400f, 600f, 1f, default, host);
        host.RenderRoot(ref b3, rootId);
        Assert.NotEqual(epoch1, arena.ViewportEpoch);
        Assert.Equal(2, child.RenderCount);
        Assert.Equal(1400f, child.LastViewportWidth);
        Assert.Equal(600f, child.LastViewportHeight);
    }

    private sealed class ViewportTrackingRoot(ViewportTrackingChild child) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            _ = b.OpenBox(in s);
            if (!b.TryGetChild<ViewportTrackingChild>(selfId, 1u, 0u, out ViewportTrackingChild? mounted, out ComponentId childId))
            {
                mounted = child;
                childId = b.MountChild(selfId, 1u, 0u, mounted);
            }

            b.RenderChild(mounted, childId, paramsChanged: false);
            b.CloseBox();
        }
    }

    private sealed class ViewportTrackingChild : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public float LastViewportWidth { get; private set; }
        public float LastViewportHeight { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            RenderCount++;
            LastViewportWidth = b.ViewportWidth;
            LastViewportHeight = b.ViewportHeight;
            Style s = Style.Default with { Width = Dimension.Px(LastViewportWidth * 0.5f), Height = Dimension.Px(LastViewportHeight * 0.5f) };
            _ = b.Box(in s);
        }
    }
}
