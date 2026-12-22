using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class SpringAnimationAndHotReloadTests
{
    [Fact]
    public void SpringPool_RetargetsInterruptibly_EvictsSettledLru_SettlesToIdleAndReleasesOnUnmount()
    {
        var host = new ComponentHost(animationCapacity: 4);
        var owner = new DummyComponent();
        ComponentId ownerId = host.MountRoot(owner);

        // SpringConfig validation and value semantics
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpringConfig(0f, 10f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpringConfig(100f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpringConfig(100f, 10f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpringConfig(100f, 10f, 1f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpringConfig(100f, 10f, 1f, 0.001f, 0f));
        Assert.True(SpringConfig.Default == SpringConfig.Default);
        Assert.True(SpringConfig.Snappy != SpringConfig.Gentle);
        Assert.Equal(SpringConfig.Default.GetHashCode(), SpringConfig.Default.GetHashCode());

        // First call initializes directly to target with IsActive == false (0% idle CPU).
        float init = host.Animations.UseSpring(ownerId, 1u, 0f, SpringConfig.Snappy, out bool anim0);
        Assert.Equal(0f, init);
        Assert.False(anim0);
        Assert.False(host.Animations.HasActiveAnimations);
        Assert.False(host.Animations.Step(1f / 120f, host));

        // Retarget to 100 -> activates spring.
        _ = host.Animations.UseSpring(ownerId, 1u, 100f, SpringConfig.Snappy, out bool anim1);
        Assert.True(anim1);
        Assert.True(host.Animations.HasActiveAnimations);

        for (int i = 0; i < 6; i++)
        {
            Assert.True(host.Animations.Step(1f / 120f, host));
        }

        float midVal = host.Animations.UseSpring(ownerId, 1u, 100f, SpringConfig.Snappy, out _);
        Assert.InRange(midVal, 1f, 99f);

        // Interruptible mid-flight retarget back to 0: first step preserves upward momentum before reversing smoothly!
        _ = host.Animations.UseSpring(ownerId, 1u, 0f, SpringConfig.Snappy, out bool animRetarget);
        Assert.True(animRetarget);
        Assert.True(host.Animations.Step(1f / 240f, host));
        float afterFirstReverseStep = host.Animations.UseSpring(ownerId, 1u, 0f, SpringConfig.Snappy, out _);
        Assert.True(afterFirstReverseStep > midVal); // Velocity was preserved across retarget!

        // Step until settled within bounded frames -> snaps cleanly to exact target and sleeps (0.0% idle CPU).
        int steps = 0;
        while (host.Animations.HasActiveAnimations && steps < 400)
        {
            _ = host.Animations.Step(1f / 120f, host);
            steps++;
        }

        Assert.False(host.Animations.HasActiveAnimations);
        Assert.Equal(0, host.Animations.ActiveCount);
        Assert.Equal(0f, host.Animations.UseSpring(ownerId, 1u, 0f, SpringConfig.Snappy, out bool settledAnim));
        Assert.False(settledAnim);

        // default(SpringConfig) and NaN targets never crash or leave _activeCount stuck.
        SpringConfig zeroCfg = default;
        Assert.Equal(0f, host.Animations.UseSpring(ownerId, 1u, float.NaN, in zeroCfg, out bool nanAnim));
        Assert.False(nanAnim);
        _ = host.Animations.UseSpring(ownerId, 1u, 50f, in zeroCfg, out bool defaultSanitizedAnim);
        Assert.True(defaultSanitizedAnim);
        while (host.Animations.HasActiveAnimations)
        {
            _ = host.Animations.Step(0.05f, host); // Large clamped dt still converges cleanly!
        }

        Assert.Equal(50f, host.Animations.UseSpring(ownerId, 1u, 50f, in zeroCfg, out _));

        // LRU eviction of settled slots when capacity (4) is exceeded by dynamic keys.
        for (uint k = 10; k < 20; k++)
        {
            Assert.Equal(k, host.Animations.UseSpring(ownerId, k, k, SpringConfig.Default, out _));
        }

        Assert.Equal(4, host.Animations.AllocatedCount);

        // Unmounting component releases active springs immediately so loop returns to 0% idle CPU.
        host.Animations.SetSpringValue(ownerId, 10u, 0f, SpringConfig.Default);
        _ = host.Animations.UseSpring(ownerId, 10u, 100f, SpringConfig.Default, out bool activeBeforeUnmount);
        Assert.True(activeBeforeUnmount);
        Assert.True(host.Animations.HasActiveAnimations);

        host.Clear();
        Assert.False(host.Animations.HasActiveAnimations);
        Assert.Equal(0, host.Animations.AllocatedCount);

        // FrameBuilder.UseSpring null-host fallback returns target safely with isAnimating == false.
        using var arena = new FrameArena();
        FrameBuilder fb = arena.BeginFrame(200f, 100f, 1f);
        Assert.Equal(42f, fb.UseSpring(ownerId, 1u, 42f, SpringConfig.Default, out bool nullHostAnim));
        Assert.False(nullHostAnim);
    }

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

    private sealed class DummyComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.Box(Style.Default, selfId.Value, 1u);
        }
    }

    [Fact]
    public void AnimationPool_LargeTargetMagnitudes_SettleCleanlyWithoutFloatUlpStall()
    {
        var host = new ComponentHost(animationCapacity: 4);
        ComponentId owner = host.MountRoot(new DummyComponent());
        AnimationPool pool = host.Animations;

        // Initialize at 0, then retarget to 16_384f and 100_000f where 1 float ULP > PositionEpsilon (0.001f).
        pool.SetSpringValue(owner, 1u, 0f, SpringConfig.Default);
        pool.SetSpringValue(owner, 2u, 0f, SpringConfig.Default);

        _ = pool.UseSpring(owner, 1u, 16_384f, SpringConfig.Default, out bool anim1);
        _ = pool.UseSpring(owner, 2u, 100_000f, SpringConfig.Default, out bool anim2);
        Assert.True(anim1);
        Assert.True(anim2);
        Assert.True(pool.HasActiveAnimations);

        int steps = 0;
        while (pool.HasActiveAnimations && steps < 600)
        {
            _ = pool.Step(1f / 120f);
            steps++;
        }

        Assert.False(pool.HasActiveAnimations);
        Assert.True(steps < 600, $"Large-magnitude springs stalled after {steps} steps.");
        Assert.Equal(16_384f, pool.UseSpring(owner, 1u, 16_384f, SpringConfig.Default, out bool done1));
        Assert.Equal(100_000f, pool.UseSpring(owner, 2u, 100_000f, SpringConfig.Default, out bool done2));
        Assert.False(done1);
        Assert.False(done2);

        // Unstable huge-stiffness config exceeding Euler's 1/240s stability limit must never leak +/-Infinity as float.
        var unstable = new SpringConfig(1e12f, 1f, 1f);
        pool.SetSpringValue(owner, 3u, 0f, unstable);
        _ = pool.UseSpring(owner, 3u, 100f, unstable, out _);
        for (int i = 0; i < 10 && pool.HasActiveAnimations; i++)
        {
            _ = pool.Step(1f / 60f);
            float sample = pool.UseSpring(owner, 3u, 100f, unstable, out _);
            Assert.True(float.IsFinite(sample), $"Spring leaked non-finite float: {sample}");
        }
    }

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
