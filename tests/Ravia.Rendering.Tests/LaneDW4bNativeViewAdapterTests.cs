using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Tests;
using Xunit;
using static Ravia.Tests.LaneDW4bNativeViewAdapterTestsSupport;

namespace Ravia.Rendering.Tests;

/// <summary>
/// Lane D Wave 4b (<c>M11e.2</c> / <c>D4b</c>): Must-Fail matrix (#1–#8) for
/// <see cref="NativeViewAdapter{TProps}"/>, <see cref="NativeView{TProps}"/>,
/// <see cref="INativeViewRegistry"/>, platform host contracts, opaque swapchain (<c>D10b</c>),
/// and 0 B steady-state GC.
/// </summary>
public sealed class LaneDW4bNativeViewAdapterTests
{
    public readonly record struct SecondaryProps(int Code);

    private sealed class DualNativeViewHost(
        InMemoryNativeViewAdapter<TestNativeProps> first,
        InMemoryNativeViewAdapter<TestNativeProps> second) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            RenderSlot(ref b, selfId, 10u, first, new TestNativeProps("First", 1, true));
            RenderSlot(ref b, selfId, 11u, second, new TestNativeProps("Second", 2, true));

            b.CloseBox();
        }

        private static void RenderSlot(
            scoped ref FrameBuilder b,
            ComponentId selfId,
            uint callSiteId,
            InMemoryNativeViewAdapter<TestNativeProps> adapter,
            TestNativeProps props)
        {
            if (!b.TryGetChild(selfId, callSiteId, 1u, out NativeView<TestNativeProps>? child, out ComponentId childId))
            {
                child = new NativeView<TestNativeProps>();
                childId = b.MountChild(selfId, callSiteId, 1u, child);
            }

            child.Adapter = adapter;
            child.Props = props;
            child.Style = StyleOverride.None
                .WithWidth(Dimension.Px(280f))
                .WithHeight(Dimension.Px(100f));
            b.RenderChild(child, childId, paramsChanged: true);
        }
    }

    private sealed class CapturingSyncContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();
        private readonly Lock _lock = new();

        public int PostCount { get; private set; }

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (_lock)
            {
                PostCount++;
                _queue.Enqueue((d, state));
            }
        }

        public int DrainAll()
        {
            int executed = 0;
            while (true)
            {
                (SendOrPostCallback cb, object? st) item;
                lock (_lock)
                {
                    if (_queue.Count == 0)
                    {
                        break;
                    }

                    item = _queue.Dequeue();
                }

                item.cb(item.st);
                executed++;
            }

            return executed;
        }
    }

    private sealed class ThrowingDetachAdapter : NativeViewAdapter<TestNativeProps>
    {
        public int DisposeCount { get; private set; }

        protected override bool TryEnsureNativeViewCreated() => true;

        protected override nint GetNativeViewHandle() => 0xDEAD;

        protected override nint GetNativeViewControllerHandle() => 0xBEEF;

        protected override void OnPropsUpdated(in TestNativeProps previous, in TestNativeProps next, bool isInitial)
        {
        }

        protected override void OnNativeDetached() => throw new InvalidOperationException("Simulated detach failure.");

        protected override void DisposeNativeView() => DisposeCount++;
    }

    // ---- MF-1: Zero-GC steady-state render, prop diffing & Hidden re-attach ----------------------------------------

    [Fact]
    public void MF1_SteadyState120Frames_ZeroGc_PropDiffAndHiddenReattach()
    {
        using var fx = new NativeViewFixture();
        using var adapter = new InMemoryNativeViewAdapter<TestNativeProps>();
        fx.Host.Adapter = adapter;
        fx.Host.Props = new TestNativeProps("Checkout", 1999, true);

        // Warm up initial mount + VSD stubs past tiered-JIT promotion under coverlet.
        for (int i = 0; i < 32; i++)
        {
            _ = fx.StepDirty();
        }

        Assert.Equal(1, adapter.CreateCount);
        Assert.Equal(1, adapter.AttachCount);
        Assert.Equal(1, adapter.PropsUpdateCount);
        Assert.Equal(1, adapter.InitialPropsUpdateCount);
        Assert.True(adapter.LastWasInitial);

        // 120 dirty frames with unchanged props -> 0 B GC and 0 additional OnPropsUpdated deliveries.
        int updatesBefore = adapter.PropsUpdateCount;
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            _ = fx.StepDirty();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(0, gcDelta);
        Assert.Equal(updatesBefore, adapter.PropsUpdateCount);
        Assert.True(fx.Backend.SyncCount >= 120);

        // Mutate a prop -> exactly 1 OnPropsUpdated(previous, next, isInitial: false) at 0 B GC.
        TestNativeProps mutated = new("Checkout", 2500, true);
        fx.Host.Props = mutated;
        long gcMutateBefore = GC.GetAllocatedBytesForCurrentThread();
        _ = fx.StepDirty();
        long gcMutateDelta = GC.GetAllocatedBytesForCurrentThread() - gcMutateBefore;
        Assert.Equal(0, gcMutateDelta);
        Assert.Equal(updatesBefore + 1, adapter.PropsUpdateCount);
        Assert.False(adapter.LastWasInitial);
        Assert.Equal(1999, adapter.LastPreviousProps.Value);
        Assert.Equal(2500, adapter.LastAppliedProps.Value);

        // Hidden toggle true -> false with UNCHANGED props skips redundant OnPropsUpdated.
        fx.Host.Hidden = true;
        _ = fx.StepDirty();
        Assert.False(adapter.IsAttached);
        Assert.Equal(1, adapter.DetachCount);

        int updatesBeforeReattach = adapter.PropsUpdateCount;
        fx.Host.Hidden = false;
        _ = fx.StepDirty();
        Assert.True(adapter.IsAttached);
        Assert.Equal(2, adapter.AttachCount);
        Assert.Equal(updatesBeforeReattach, adapter.PropsUpdateCount);

        // Hidden toggle true -> mutate while hidden -> false delivers diff once with isInitial: false.
        fx.Host.Hidden = true;
        _ = fx.StepDirty();
        fx.Host.Props = new TestNativeProps("Checkout", 3200, false);
        fx.Host.Hidden = false;
        _ = fx.StepDirty();
        Assert.Equal(updatesBeforeReattach + 1, adapter.PropsUpdateCount);
        Assert.False(adapter.LastWasInitial);
        Assert.Equal(2500, adapter.LastPreviousProps.Value);
        Assert.Equal(3200, adapter.LastAppliedProps.Value);
    }

    // ---- MF-2: Lazy creation & Frame-1 initial prop flush order ----------------------------------------------------

    [Fact]
    public void MF2_LazyCreationBeforeAttachHandleRead_AndSingleInitialPropFlush()
    {
        using var fx = new NativeViewFixture();
        fx.Backend.FailIfHandleZeroOnAttach = true;
        using var adapter = new InMemoryNativeViewAdapter<TestNativeProps>(simulatedViewHandle: 0x4242);
        fx.Host.Adapter = adapter;
        fx.Host.Props = new TestNativeProps("Frame1", 7, true);

        // Frame 1: EnsureCreated runs before AttachUnderlay queries NativeViewHandle; initial props flush once.
        _ = fx.StepDirty();
        Assert.True(adapter.IsCreated);
        Assert.Equal(0x4242, fx.Backend.LastAttachedViewHandle);
        Assert.Equal(1, adapter.InitialPropsUpdateCount);
        Assert.Equal(1, adapter.PropsUpdateCount);
        Assert.Equal("Frame1", adapter.LastAppliedProps.Label);

        // Frame 2: initial props are NOT duplicated.
        _ = fx.StepDirty();
        Assert.Equal(1, adapter.InitialPropsUpdateCount);
        Assert.Equal(1, adapter.PropsUpdateCount);

        // Deferred creation: EnsureCreated does not latch IsCreated until TryEnsureNativeViewCreated returns true,
        // and a deferred 0-handle overlay stays opaque (D10b) until creation succeeds on a later frame.
        bool allowCreate = false;
        using var deferred = new InMemoryNativeViewAdapter<TestNativeProps>(
            simulatedViewHandle: 0x7777,
            canCreate: () => allowCreate);
        Assert.False(deferred.EnsureCreated());
        Assert.False(deferred.IsCreated);
        Assert.Equal(0, deferred.NativeViewHandle);

        using var deferredFx = new NativeViewFixture();
        deferredFx.Host.Adapter = deferred;
        deferredFx.Host.Props = new TestNativeProps("Deferred", 99, true);
        _ = deferredFx.StepDirty();
        Assert.False(deferred.IsCreated);
        Assert.Equal(0, deferredFx.Backend.VisibleTrueUnderlayCount);
        Assert.Equal(0, deferredFx.Renderer.TransparentTrueRequests);

        allowCreate = true;
        Assert.Equal(0x7777, deferred.NativeViewHandle);
        Assert.True(deferred.IsCreated);
        Assert.Equal(1, deferred.CreateCount);
        _ = deferredFx.StepDirty();
        Assert.Equal(0, deferredFx.Backend.VisibleTrueUnderlayCount);
        Assert.Equal(0, deferredFx.Renderer.TransparentTrueRequests);

        // Finding #7: Handle getters return 0 when disposed even if subclass returns a non-zero pointer,
        // and deferred post-detach Dispose() runs in finally even if OnNativeDetached() throws.
        var throwingAdapter = new ThrowingDetachAdapter();
        ((INativeHostSurface)throwingAdapter).OnAttached(0x1234);
        Assert.True(throwingAdapter.IsAttached);
        throwingAdapter.DisposeOrDeferOnDetach();
        Assert.False(throwingAdapter.IsDisposed);
        _ = Assert.Throws<InvalidOperationException>(() => ((INativeHostSurface)throwingAdapter).OnDetached());
        Assert.True(throwingAdapter.IsDisposed);
        Assert.Equal(1, throwingAdapter.DisposeCount);
        Assert.Equal(0, throwingAdapter.NativeViewHandle);
        Assert.Equal(0, throwingAdapter.NativeViewControllerHandle);
    }

    // ---- MF-3: Zero-flash OverlayPortal occlusion & Hidden/null b.Box fallback -------------------------------------

    [Fact]
    public void MF3_OverlayPortalOcclusion_ZeroFlashFallback_AndHiddenOrNullUsesPlainBox()
    {
        using var fx = new NativeViewFixture();
        using var adapter = new InMemoryNativeViewAdapter<TestNativeProps>();
        fx.Host.Adapter = adapter;
        fx.Host.ProvideOccludedFallback = true;
        fx.Host.ProvideUnsupportedFallback = true;

        _ = fx.StepDirty();
        Assert.False(adapter.IsOccluded);
        Assert.Equal(0, fx.Host.OcclusionCallbackCount);

        // While live (!IsOccluded), OccludedFallback must NOT render behind the native view (so transparent
        // native views never bleed "paused" text through).
        Assert.False(HasNodeWithStableKey(fx.Arena.ActiveNodes, RaviaKeys.Combine(11u, 701u)));

        // Frame N opens an intersecting OverlayPortal -> OnOcclusionChanged(true) marks NativeView dirty & wakes
        // the loop; the dirty follow-up frame renders OccludedFallback inside the host box.
        fx.Host.ShowOccludingPortal = true;
        _ = fx.StepDirty();

        Assert.True(adapter.IsOccluded);
        Assert.True(fx.Host.MountedChild!.IsOccluded);
        Assert.Equal(1, fx.Host.OcclusionCallbackCount);
        Assert.True(fx.Host.LastOccludedValue);
        Assert.True(fx.Scene.Host.IsComponentDirty(fx.Host.MountedChild.Id));

        FrameStepResult occludedRender = fx.Loop.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, occludedRender.Kind);

        // Verify ElementKind.NativeHost has OpenBox child (OccludedFill) wrapping OccludedFallback child (no sibling squeeze).
        ReadOnlySpan<ElementNode> nodes = fx.Arena.ActiveNodes;
        int nativeHostIndex = -1;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.NativeHost)
            {
                nativeHostIndex = i;
                break;
            }
        }

        Assert.True(nativeHostIndex >= 0);
        uint occludedFillIdx = nodes[nativeHostIndex].FirstChildIndex;
        Assert.NotEqual(ElementNode.NoneIndex, occludedFillIdx);
        Assert.Equal(ElementNode.NoneIndex, nodes[(int)occludedFillIdx].NextSiblingIndex);
        Assert.NotEqual(ElementNode.NoneIndex, nodes[(int)occludedFillIdx].FirstChildIndex);
        Assert.True(HasNodeWithStableKey(nodes, RaviaKeys.Combine(11u, 701u)));

        // Closing OverlayPortal restores visibility and clears OccludedFallback on the automatic dirty follow-up frame.
        fx.Host.ShowOccludingPortal = false;
        _ = fx.StepDirty();
        Assert.False(adapter.IsOccluded);
        Assert.Equal(2, fx.Host.OcclusionCallbackCount);
        Assert.False(fx.Host.LastOccludedValue);

        FrameStepResult restoredRender = fx.Loop.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, restoredRender.Kind);
        Assert.False(HasNodeWithStableKey(fx.Arena.ActiveNodes, RaviaKeys.Combine(11u, 701u)));

        // Hidden == true emits plain Box (zero ElementKind.NativeHost nodes).
        fx.Host.Hidden = true;
        _ = fx.StepDirty();
        Assert.Equal(0, CountNativeHostNodes(fx.Arena.ActiveNodes));

        // Unregistered ViewKey / null adapter emits OpenBox + UnsupportedFallback (zero ElementKind.NativeHost nodes).
        fx.Host.Hidden = false;
        fx.Host.Adapter = null;
        fx.Host.ViewKey = "missing.view";
        _ = fx.StepDirty();
        Assert.Equal(0, CountNativeHostNodes(fx.Arena.ActiveNodes));
        Assert.True(HasNodeWithStableKey(fx.Arena.ActiveNodes, RaviaKeys.Combine(12u, 702u)));
    }

    // ---- MF-4: Accumulative registry, ViewKey swap & deferred post-detach disposal ---------------------------------

    [Fact]
    public void MF4_AccumulativeRegistry_ViewKeySwap_AndDeferredPostDetachDisposal()
    {
        // Accumulative registration on RaviaAppBuilder (both overloads) and RaviaBridgeServices (both overloads).
        var builder = RaviaAppBuilder.Create()
            .UseNativeView<TestNativeProps>("key.one", static () => new InMemoryNativeViewAdapter<TestNativeProps>(0x11))
            .UseNativeView<TestNativeProps>("key.two", static _ => new InMemoryNativeViewAdapter<TestNativeProps>(0x22))
            .UseNativeView<SecondaryProps>("key.one", static () => new InMemoryNativeViewAdapter<SecondaryProps>(0x33));

        RaviaAppConfiguration config = builder.BuildConfiguration();
        var services = new RaviaBridgeServices();
        using var hostContext = new HeadlessBridgeHostContext("Test", 640f, 480f);
        foreach (Action<RaviaBridgeServices, IBridgeHostContext> configurator in config.BridgeConfigurators)
        {
            configurator(services, hostContext);
        }

        // Also register via RaviaBridgeServices extensions onto the exact same registry.
        _ = services.RegisterNativeView<TestNativeProps>("key.three", static () => new InMemoryNativeViewAdapter<TestNativeProps>(0x44));
        _ = services.RegisterNativeView<TestNativeProps>("key.four", hostContext, static _ => new InMemoryNativeViewAdapter<TestNativeProps>(0x55));

        Assert.True(services.TryGetService<INativeViewRegistry>(out INativeViewRegistry? reg));
        Assert.NotNull(reg);
        Assert.True(reg.Contains<TestNativeProps>("key.one"));
        Assert.True(reg.Contains<TestNativeProps>("key.two"));
        Assert.True(reg.Contains<TestNativeProps>("key.three"));
        Assert.True(reg.Contains<TestNativeProps>("key.four"));
        Assert.True(reg.Contains<SecondaryProps>("key.one"));
        Assert.False(reg.Contains<TestNativeProps>("KEY.ONE")); // Case-sensitive ordinal.

        // ViewKey swap defers Dispose() until OnDetached() executes during DrainPendingDetaches.
        var created = new List<InMemoryNativeViewAdapter<TestNativeProps>>();
        using var fx = new NativeViewFixture();
        _ = fx.Bridge.RegisterNativeView<TestNativeProps>("k1", () =>
        {
            var a = new InMemoryNativeViewAdapter<TestNativeProps>(0x101);
            created.Add(a);
            return a;
        });
        _ = fx.Bridge.RegisterNativeView<TestNativeProps>("k2", () =>
        {
            var a = new InMemoryNativeViewAdapter<TestNativeProps>(0x202);
            created.Add(a);
            return a;
        });

        fx.Host.ViewKey = "k1";
        _ = fx.StepDirty();
        Assert.Single(created);
        InMemoryNativeViewAdapter<TestNativeProps> first = created[0];
        Assert.True(first.IsAttached);
        Assert.False(first.IsDisposed);

        // Track whether Dispose happened strictly AFTER OnDetached (never while still parented).
        fx.Host.ViewKey = "k2";
        // Render frame: NativeView swaps k1 -> k2 and marks first._disposeOnDetach = true;
        // then SyncFromLayout drains pending detach (calling first.OnDetached() -> first.Dispose()).
        _ = fx.StepDirty();
        Assert.Equal(2, created.Count);
        InMemoryNativeViewAdapter<TestNativeProps> second = created[1];
        Assert.False(fx.Backend.DisposedSeenBeforeOnDetached);
        Assert.True(first.IsDisposed);
        Assert.Equal(1, first.DetachCount);
        Assert.Equal(1, first.DisposeCount);
        Assert.True(second.IsAttached);
        Assert.False(second.IsDisposed);

        // Unmounting owned attached adapter defers Dispose until OnDetached drains.
        fx.Host.UnmountNativeView = true;
        _ = fx.StepDirty();
        Assert.True(second.IsDisposed);
        Assert.Equal(1, second.DetachCount);
        Assert.Equal(1, second.DisposeCount);

        // Idempotent double dispose.
        second.Dispose();
        Assert.Equal(1, second.DisposeCount);

        // External Adapter is NOT disposed unless DisposeAdapterOnUnmount == true.
        using var externalKept = new InMemoryNativeViewAdapter<TestNativeProps>(0x303);
        fx.Host.UnmountNativeView = false;
        fx.Host.ViewKey = null;
        fx.Host.Adapter = externalKept;
        fx.Host.DisposeAdapterOnUnmount = false;
        _ = fx.StepDirty();
        Assert.True(externalKept.IsAttached);

        fx.Host.UnmountNativeView = true;
        _ = fx.StepDirty();
        Assert.False(externalKept.IsAttached);
        Assert.False(externalKept.IsDisposed);

        // External Adapter WITH DisposeAdapterOnUnmount == true IS disposed after detach.
        using var externalDisposed = new InMemoryNativeViewAdapter<TestNativeProps>(0x404);
        fx.Host.UnmountNativeView = false;
        fx.Host.Adapter = externalDisposed;
        fx.Host.DisposeAdapterOnUnmount = true;
        _ = fx.StepDirty();
        Assert.True(externalDisposed.IsAttached);

        fx.Host.UnmountNativeView = true;
        _ = fx.StepDirty();
        Assert.True(externalDisposed.IsDisposed);
        Assert.Equal(1, externalDisposed.DisposeCount);
    }

    // ---- MF-5: Coalesced demand-driven NotifyStateChanged() on UI & off-UI threads (0.0% idle CPU) -----------------

    [Fact]
    public void MF5_NotifyStateChanged_WakesHostOnUiThread_AndCoalescesOffUiThread()
    {
        using var fx = new NativeViewFixture();
        using var adapter = new InMemoryNativeViewAdapter<TestNativeProps>();
        fx.Host.Adapter = adapter;

        int wakeupCalls = 0;
        fx.Scene.Host.SetCrossThreadWakeup(() => Interlocked.Increment(ref wakeupCalls));

        var syncCtx = new CapturingSyncContext();
        SynchronizationContext? previousCtx = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(syncCtx);
        try
        {
            _ = fx.StepDirty();
            Assert.False(fx.Scene.Host.IsComponentDirty(fx.Host.MountedChild!.Id));

            // 1. UI-thread NotifyStateChanged() marks <NativeView> dirty AND invokes _crossThreadWakeup (0 B GC).
            int wakeupsBefore = wakeupCalls;
            long gcBefore = GC.GetAllocatedBytesForCurrentThread();
            adapter.NotifyStateChanged();
            long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;

            Assert.Equal(0, gcDelta);
            Assert.True(fx.Scene.Host.IsComponentDirty(fx.Host.MountedChild.Id));
            Assert.Equal(wakeupsBefore + 1, wakeupCalls);

            // Render clears dirty state.
            _ = fx.Loop.StepIfDirty();
            Assert.False(fx.Scene.Host.IsComponentDirty(fx.Host.MountedChild.Id));

            // 2. 10 rapid off-UI-thread NotifyStateChanged() calls coalesce into at most 1 SynchronizationContext.Post.
            int postsBefore = syncCtx.PostCount;
            using (var batchDone = new ManualResetEventSlim(false))
            {
                var worker = new Thread(() =>
                {
                    for (int i = 0; i < 10; i++)
                    {
                        adapter.NotifyStateChanged();
                    }

                    batchDone.Set();
                });
                worker.Start();
                Assert.True(batchDone.Wait(TimeSpan.FromSeconds(5)));
            }

            Assert.Equal(postsBefore + 1, syncCtx.PostCount);

            // 3. Flag clears BEFORE invoking wakeup so a concurrent NotifyStateChanged() during execution is never dropped.
            bool retriggered = false;
            fx.Scene.Host.SetCrossThreadWakeup(() =>
            {
                Interlocked.Increment(ref wakeupCalls);
                if (!retriggered)
                {
                    retriggered = true;
                    using var done = new ManualResetEventSlim(false);
                    var bg = new Thread(() =>
                    {
                        adapter.NotifyStateChanged();
                        done.Set();
                    });
                    bg.Start();
                    done.Wait();
                }
            });

            int drained = syncCtx.DrainAll();
            Assert.Equal(2, drained);
            Assert.Equal(postsBefore + 2, syncCtx.PostCount);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousCtx);
        }

        // Finding #2 regression: off-UI-thread NotifyStateChanged() BEFORE SynchronizationContext capture
        // followed by post-capture off-UI-thread wakeups must never brick _wakePosted across null -> non-null.
        using (var transitionFx = new NativeViewFixture())
        using (var transitionAdapter = new InMemoryNativeViewAdapter<TestNativeProps>())
        {
            transitionFx.Host.Adapter = transitionAdapter;
            int transitionWakeups = 0;
            transitionFx.Scene.Host.SetCrossThreadWakeup(() => Interlocked.Increment(ref transitionWakeups));

            SynchronizationContext? savedCtx = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                // Frame 1 renders with SynchronizationContext.Current == null.
                _ = transitionFx.StepDirty();

                // Off-UI-thread notify while _uiContext is still null.
                using (var bgDone = new ManualResetEventSlim(false))
                {
                    new Thread(() =>
                    {
                        transitionAdapter.NotifyStateChanged();
                        bgDone.Set();
                    }).Start();
                    Assert.True(bgDone.Wait(TimeSpan.FromSeconds(5)));
                }

                Assert.True(transitionWakeups >= 1);

                // Now install a SynchronizationContext and render so NativeView captures it.
                var lateSyncCtx = new CapturingSyncContext();
                SynchronizationContext.SetSynchronizationContext(lateSyncCtx);
                _ = transitionFx.StepDirty();

                // Subsequent off-UI-thread notifications MUST post cleanly (not bricked by _wakePosted == 1).
                using (var bgDone2 = new ManualResetEventSlim(false))
                {
                    new Thread(() =>
                    {
                        for (int i = 0; i < 5; i++)
                        {
                            transitionAdapter.NotifyStateChanged();
                        }

                        bgDone2.Set();
                    }).Start();
                    Assert.True(bgDone2.Wait(TimeSpan.FromSeconds(5)));
                }

                Assert.Equal(1, lateSyncCtx.PostCount);
                Assert.Equal(1, lateSyncCtx.DrainAll());
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(savedCtx);
            }
        }

        // Verify zero background timers in core NativeView / NativeViewAdapter sources.
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string adapterSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia", "NativeHost", "NativeViewAdapter.cs"));
        string viewSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia", "NativeHost", "NativeView.cs"));
        Assert.DoesNotContain("System.Threading.Timer", adapterSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("Task.Delay", adapterSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("System.Threading.Timer", viewSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("Task.Delay", viewSrc, StringComparison.Ordinal);
    }

    // ---- Bonus: Multi-overlay coexistence (2 simultaneous <NativeView> instances) ----------------------------------

    [Fact]
    public void Bonus_TwoSimultaneousNativeViews_AttachAndStayOpaque()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(640, 480);
        var renderer = new SwapchainTrackingRenderer(gpu, headless);
        var backend = new LoopbackOverlayBackend { FailIfHandleZeroOnAttach = true };
        using var nativeHosts = new NativeHostManager(backend);
        using var first = new InMemoryNativeViewAdapter<TestNativeProps>(0xA1);
        using var second = new InMemoryNativeViewAdapter<TestNativeProps>(0xB2);

        var scene = new ComponentScene<DualNativeViewHost>(new DualNativeViewHost(first, second));
        scene.AttachNativeHostManager(nativeHosts);
        var loop = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(640f, 480f, 1f))
        {
            NativeOverlaySink = backend,
        };

        try
        {
            _ = loop.StepIfDirty();
            Assert.True(first.IsAttached);
            Assert.True(second.IsAttached);
            Assert.Equal("First", first.LastAppliedProps.Label);
            Assert.Equal("Second", second.LastAppliedProps.Label);
            Assert.NotEqual(first.NodeKey, second.NodeKey);
            Assert.Equal(2, backend.AttachCount);
            Assert.Equal(0, backend.VisibleTrueUnderlayCount);
            Assert.Equal(0, renderer.TransparentTrueRequests);
        }
        finally
        {
            scene.UnmountScene();
            scene.AttachNativeHostManager(null);
        }
    }

    private static int CountNativeHostNodes(ReadOnlySpan<ElementNode> nodes)
    {
        int count = 0;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.NativeHost)
            {
                count++;
            }
        }

        return count;
    }

    private static bool HasNodeWithStableKey(ReadOnlySpan<ElementNode> nodes, uint stableKey)
    {
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].StableKey == stableKey)
            {
                return true;
            }
        }

        return false;
    }
}
