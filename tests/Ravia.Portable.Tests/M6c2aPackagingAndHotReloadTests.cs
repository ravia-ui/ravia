using Ravia.Host;
using Xunit;
using static Ravia.Tests.M6c2aPackagingAndHotReloadTestsSupport;

namespace Ravia.Portable.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M6c2aPackagingAndHotReloadTests
{
    [Fact]
    public void HotReload_ChildTypeOnlyUpdate_PropagatesThroughMemoizedParent_PreservingSiblingMemoization()
    {
        using var arena = new FrameArena();
        var renderer = new MockFrameRenderer();
        var root = new MemoizedParentRoot();
        var scene = new ComponentScene<MemoizedParentRoot>(root);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(640f, 480f, 2f));

        scene.AttachWakeup(null);
        try
        {
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.Equal(1, root.RenderCount);
            Assert.Equal(1, root.Middle.RenderCount);
            Assert.Equal(1, root.Middle.Leaf.RenderCount);
            Assert.Equal(1, root.UntouchedSibling.RenderCount);

            root.Middle.Leaf.SavedValue = 99;
            root.UntouchedSibling.SavedValue = 77;

            // Update ONLY the deeply nested leaf component type while parent + middle are memoized.
            RaviaHotReloadRegistry.NotifyHotReload([typeof(HotReloadLeaf)]);
            Assert.True(controller.IsDirty);
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);

            Assert.Equal(2, root.Middle.Leaf.RenderCount);
            Assert.Equal(99, root.Middle.Leaf.SavedValue);
            Assert.Equal(1, root.UntouchedSibling.RenderCount); // Sibling stayed memoized!
            Assert.Equal(77, root.UntouchedSibling.SavedValue);
            Assert.Equal(1L, scene.Host.HotReloadGeneration);
        }
        finally
        {
            scene.DetachWakeup();
        }
    }

    private sealed class MemoizedParentRoot : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public MemoizedMiddle Middle { get; } = new();
        public HotReloadSibling UntouchedSibling { get; } = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.OpenCol(Style.Default, selfId.Value, 100u);
            if (!b.TryGetChild(selfId, 101u, 1u, out MemoizedMiddle? mid, out ComponentId midId))
            {
                mid = Middle;
                midId = b.MountChild(selfId, 101u, 1u, mid);
            }

            b.RenderChild(mid, midId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 102u, 2u, out HotReloadSibling? sib, out ComponentId sibId))
            {
                sib = UntouchedSibling;
                sibId = b.MountChild(selfId, 102u, 2u, sib);
            }

            b.RenderChild(sib, sibId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class MemoizedMiddle : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public HotReloadLeaf Leaf { get; } = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.OpenCol(Style.Default, selfId.Value, 200u);
            if (!b.TryGetChild(selfId, 201u, 1u, out HotReloadLeaf? leaf, out ComponentId leafId))
            {
                leaf = Leaf;
                leafId = b.MountChild(selfId, 201u, 1u, leaf);
            }

            b.RenderChild(leaf, leafId, paramsChanged: false);
            b.CloseCol();
        }
    }

    private sealed class HotReloadLeaf : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public int SavedValue { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.Box(Style.Default, selfId.Value, 300u);
        }
    }

    private sealed class HotReloadSibling : RaviaComponent
    {
        public int RenderCount { get; private set; }
        public int SavedValue { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.Box(Style.Default, selfId.Value, 400u);
        }
    }
}
