using Xunit;

namespace Ravia.Runtime.Tests;

public sealed class FrameBuilderFluentTests
{
    private sealed class LeafChild : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Fluent(selfId)
                .Text(Style.Default, "Leaf"u8, stableKey: 1u);
        }
    }

    private sealed class FluentAndScopeSceneComponent : RaviaComponent
    {
        public int Count { get; private set; } = 7;

        public void SetCount(int value)
        {
            Count = value;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            var f = b.Fluent(selfId);
            using (f.ScopeColumn(Style.Default, stableKey: 1u))
            {
                f.OpenRow(Style.Default, stableKey: 2u)
                    .Text(Style.Default, "Static"u8, stableKey: 3u)
                    .Text(Style.Default, $"Count={Count}", stableKey: 4u)
                    .CloseRow()
                 .OpenCol(Style.Default, stableKey: 5u)
                    .Box(Style.Default, stableKey: 6u)
                    .CloseCol()
                 .OpenColumn(Style.Default, stableKey: 7u)
                    .OpenBox(Style.Default, stableKey: 8u)
                        .Box(Style.Default, stableKey: 9u)
                    .CloseBox()
                 .CloseColumn()
                 .OpenButton(FrameBuilder.ButtonDefaultStyle, stableKey: 10u)
                    .Text(Style.Default, "Go"u8, stableKey: 11u)
                 .CloseButton()
                 .OpenBox(Style.Default, stableKey: 12u)
                    .Close();

                if (!b.TryGetChild<LeafChild>(selfId, 1u, 0u, out LeafChild? child, out ComponentId childId))
                {
                    child = new LeafChild();
                    childId = b.MountChild(selfId, 1u, 0u, child);
                }

                b.RenderChild(child, childId, paramsChanged: false);
            }
        }
    }

    [Fact]
    public unsafe void FluentBuilderAndContainerScopes_BuildValidTreeWithZeroGcAllocations()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new FluentAndScopeSceneComponent();
        ComponentId rootId = host.MountRoot(root);

        // Two warmup frames to settle both ping-pong halves, child mount, and JIT.
        for (int w = 0; w < 2; w++)
        {
            root.SetCount(w);
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 2f, default, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            FramePacket pkt = arena.BuildPacket();
            Assert.Equal(13u, pkt.NodeCount);
            Assert.False(fb.Truncated);
        }

        // Steady-state zero-GC verification across 60 frames with dynamic interpolated text (no xUnit asserts inside loop).
        uint lastNodeCount = 0;
        int lastDepth = -1;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++)
        {
            root.SetCount(i);
            host.BeginRenderFrame();
            FrameBuilder fb = arena.BeginFrame(800f, 600f, 2f, default, host);
            host.RenderRoot(ref fb, rootId);
            host.PruneUnvisitedChildren();
            FramePacket pkt = arena.BuildPacket();
            lastNodeCount = pkt.NodeCount;
            lastDepth = fb.Depth;
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
        Assert.Equal(13u, lastNodeCount);
        Assert.Equal(0, lastDepth);

        // Verify interpolated text wrote "Count=59" directly into UTF-8 arena.
        FramePacket finalPkt = arena.BuildPacket();
        ElementNode textNode = finalPkt.Nodes[3];
        Assert.Equal(ElementKind.Text, textNode.Kind);
        ReadOnlySpan<byte> utf8 = arena.GetNodeUtf8Text(in textNode);
        Assert.True(utf8.SequenceEqual("Count=59"u8));
        Assert.Equal(rootId.Value, textNode.ComponentId);
        Assert.Equal(4u, textNode.StableKey);
    }

    [Fact]
    public void ContainerScopes_DirectExtensionsAndIdempotentDispose_CloseBalanced()
    {
        using var arena = new FrameArena();
        var id = new ComponentId(42u);

        FrameBuilder fb = arena.BeginFrame(800f, 600f, 2f);
        using (fb.ScopeCol(Style.Default, id, stableKey: 1u))
        {
            using (fb.ScopeRow(Style.Default, id, stableKey: 2u))
            {
                using (fb.ScopeBox(Style.Default, id, stableKey: 3u))
                {
                    fb.Fluent()
                        .Box(Style.Default, stableKey: 4u);
                }

                FrameContainerScope btnScope = fb.ScopeButton(FrameBuilder.ButtonDefaultStyle, id, stableKey: 5u);
                fb.Text(Style.Default, "Click"u8, id.Value, stableKey: 6u);
                btnScope.Dispose();
                btnScope.Dispose(); // Idempotent double dispose must not underflow stack.
            }

            using (fb.ScopeColumn(Style.Default, id, stableKey: 7u))
            {
                var f = fb.Fluent(id);
                using (f.ScopeRow(Style.Default, stableKey: 8u))
                using (f.ScopeCol(Style.Default, stableKey: 9u))
                using (f.ScopeBox(Style.Default, stableKey: 10u))
                using (f.ScopeButton(FrameBuilder.ButtonDefaultStyle, stableKey: 11u))
                {
                    f.Text(Style.Default, "Nested"u8, stableKey: 12u);
                }
            }
        }

        FramePacket pkt = arena.BuildPacket();
        Assert.Equal(0, fb.Depth);
        Assert.Equal(12u, pkt.NodeCount);
        Assert.False(fb.Truncated);
    }

    [Fact]
    public void DefaultFluentFrameBuilder_ThrowsInvalidOperationException()
    {
        Assert.Throws<InvalidOperationException>(() =>
        {
            FluentFrameBuilder uninit = default;
            uninit.Box(Style.Default);
        });

        Assert.Throws<InvalidOperationException>(() =>
        {
            FluentFrameBuilder uninit = default;
            int n = 42;
            uninit.Text(Style.Default, $"Val={n}");
        });
    }
}
