using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Portable.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class SpringAnimationAndHotReloadTests
{
    [Fact]
    public void HotReloadUpdateApplication_PreservesState_InvalidatesAssignableTypesAndWakesLoop()
    {
        using var arena = new FrameArena();
        var root = new HotReloadRootComponent();
        var scene = new ComponentScene<HotReloadRootComponent>(root);
        var renderer = new StubRenderer();
        var metrics = ViewportMetrics.FromLogical(400f, 200f, 1f);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);

        int wakeupCalls = 0;
        scene.AttachWakeup(() => Interlocked.Increment(ref wakeupCalls));

        try
        {
            // Initial render mounts DerivedChild and CleanSibling.
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.False(controller.IsDirty);
            Assert.Equal(1, root.DerivedChild!.RenderCalls);
            Assert.Equal(1, root.CleanSibling!.RenderCalls);

            // Mutate live state on DerivedChild; render once to settle.
            root.DerivedChild.Counter = 7;
            root.DerivedChild.TriggerDirty();
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.Equal(2, root.DerivedChild.RenderCalls);
            Assert.Equal(1, root.CleanSibling.RenderCalls); // Memoized!
            Assert.False(controller.IsDirty);

            // ClearCache and empty Type[] must be no-ops (no wakeup or invalidation).
            RaviaHotReloadHandler.ClearCache([typeof(DerivedChildComponent)]);
            RaviaHotReloadRegistry.NotifyHotReload([]);
            RaviaHotReloadRegistry.NotifyHotReload([null!]);
            Assert.Equal(0, wakeupCalls);
            Assert.False(controller.IsDirty);
            Assert.False(scene.Host.HasPendingHotReload);

            // NotifyHotReload with BASE component type invalidates DerivedChild (via IsAssignableFrom),
            // invokes wakeup ONCE, triggers FullRender via StepIfDirty() HasPendingUpdates gate,
            // preserves live Counter == 7, and keeps CleanSibling memoized!
            RaviaHotReloadRegistry.NotifyHotReload([typeof(BaseChildComponent)]);
            Assert.Equal(1, wakeupCalls);
            Assert.True(controller.IsDirty);
            Assert.True(scene.Host.HasPendingHotReload);

            FrameStepResult reloadStep = controller.StepIfDirty();
            Assert.Equal(FrameStepKind.FullRender, reloadStep.Kind);
            Assert.Equal(3, root.DerivedChild.RenderCalls);
            Assert.Equal(7, root.DerivedChild.Counter); // State preserved!
            Assert.Equal(1, root.CleanSibling.RenderCalls); // Untouched sibling still memoized!
            Assert.False(controller.IsDirty);

            // Non-component helper type edit falls back to invalidating all mounted components (1 wakeup).
            RaviaHotReloadRegistry.NotifyHotReload([typeof(NonComponentHelper)]);
            Assert.Equal(2, wakeupCalls);
            Assert.True(controller.IsDirty);
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.Equal(4, root.DerivedChild.RenderCalls);
            Assert.Equal(2, root.CleanSibling.RenderCalls);

            // RaviaHotReloadHandler.UpdateApplication respects MetadataUpdater.IsSupported cleanly.
            RaviaHotReloadHandler.UpdateApplication([typeof(NonComponentHelper)]);
            if (System.Reflection.Metadata.MetadataUpdater.IsSupported)
            {
                Assert.True(controller.IsDirty);
                Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            }

            // Cross-thread StateHasChanged wakes loop and renders cleanly on next StepIfDirty!
            int rendersBeforeBg = root.DerivedChild.RenderCalls;
            int beforeBgWakeups = wakeupCalls;
            var bgThread = new Thread(() => root.DerivedChild.TriggerDirty());
            bgThread.Start();
            bgThread.Join();
            Assert.True(wakeupCalls > beforeBgWakeups);
            Assert.True(controller.IsDirty);
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.Equal(rendersBeforeBg + 1, root.DerivedChild.RenderCalls);
        }
        finally
        {
            scene.DetachWakeup();
        }

        // WeakReference registry never retains disposed/unreferenced hosts.
        WeakReference hostWeak = RegisterTemporaryHost();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        RaviaHotReloadRegistry.NotifyHotReload(null);
        Assert.False(hostWeak.IsAlive);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference RegisterTemporaryHost()
    {
        var tempHost = new ComponentHost();
        RaviaHotReloadRegistry.Register(tempHost, postWakeup: null);
        return new WeakReference(tempHost);
    }

    private static class NonComponentHelper;

    private abstract class BaseChildComponent : RaviaComponent
    {
    }

    private sealed class DerivedChildComponent : BaseChildComponent
    {
        public int Counter { get; set; }
        public int RenderCalls { get; private set; }
        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCalls++;
            b.Text(Style.Default, $"Derived:{Counter}", selfId.Value, 1u);
        }
    }

    private sealed class CleanSiblingComponent : RaviaComponent
    {
        public int RenderCalls { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCalls++;
            b.Text(Style.Default, "CleanSibling"u8, selfId.Value, 1u);
        }
    }

    private sealed class HotReloadRootComponent : RaviaComponent
    {
        public DerivedChildComponent? DerivedChild { get; private set; }
        public CleanSiblingComponent? CleanSibling { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default, selfId.Value, 1u);

            if (!b.TryGetChild(selfId, 1u, 0u, out DerivedChildComponent? d, out ComponentId dId))
            {
                d = new DerivedChildComponent();
                dId = b.MountChild(selfId, 1u, 0u, d);
            }

            DerivedChild = d;
            b.RenderChild(d, dId, paramsChanged: false);

            if (!b.TryGetChild(selfId, 2u, 0u, out CleanSiblingComponent? s, out ComponentId sId))
            {
                s = new CleanSiblingComponent();
                sId = b.MountChild(selfId, 2u, 0u, s);
            }

            CleanSibling = s;
            b.RenderChild(s, sId, paramsChanged: false);

            b.CloseCol();
        }
    }

    private sealed class StubRenderer : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { _ = physicalWidth; _ = physicalHeight; }
        public void SetTheme(in ThemePalette palette) => _ = palette;
        public RaviaRenderStats RenderFrame(FrameArena arena) => new(1, arena.NodeCount, 1, 64);
        public RaviaRenderStats RedrawCached() => new(1, 2, 1, 64);
    }
}
