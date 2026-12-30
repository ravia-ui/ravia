using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Lane D Wave 4b (<c>M11e.2</c> / <c>D4b</c>): Must-Fail matrix (#1–#8) for
/// <see cref="NativeViewAdapter{TProps}"/>, <see cref="NativeView{TProps}"/>,
/// <see cref="INativeViewRegistry"/>, platform host contracts, opaque swapchain (<c>D10b</c>),
/// and 0 B steady-state GC.
/// </summary>
public sealed class LaneDW4bNativeViewAdapterTests
{
    public readonly record struct TestNativeProps(string Label, int Value, bool Enabled);

    public readonly record struct SecondaryProps(int Code);

    private sealed class LoopbackOverlayBackend : INativeHostBackend, INativeOverlayFrameSink
    {
        private struct Entry
        {
            public uint HostId;
            public INativeHostSurface Surface;
            public INativeOverlayOcclusionListener? Listener;
            public bool Occluded;
        }

        private readonly Entry[] _entries = new Entry[8];
        private int _entryCount;
        private readonly OverlayOcclusionEntry[] _occScratch = new OverlayOcclusionEntry[NativeOverlayOcclusion.MaxEntries];
        private readonly OverlayRect[] _blockerScratch = new OverlayRect[NativeOverlayOcclusion.MaxBlockers];

        public int AttachCount { get; private set; }
        public int DetachCount { get; private set; }
        public int SyncCount { get; private set; }
        public int VisibleTrueUnderlayCount { get; private set; }
        public nint LastAttachedViewHandle { get; private set; }
        public nint LastAttachedVcHandle { get; private set; }
        public bool FailIfHandleZeroOnAttach { get; set; }
        public bool DisposedSeenBeforeOnDetached { get; private set; }

        public void SetUnderlayModeActive(bool active) => _ = active;

        public void AttachUnderlay(uint hostId, INativeHostSurface surface)
        {
            AttachCount++;
            if (surface is INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay } layered)
            {
                LastAttachedViewHandle = layered.NativeViewHandle;
                LastAttachedVcHandle = layered.NativeViewControllerHandle;
                if (FailIfHandleZeroOnAttach && LastAttachedViewHandle == 0 && LastAttachedVcHandle == 0)
                {
                    throw new InvalidOperationException("NativeViewHandle and NativeViewControllerHandle were both 0 on attach.");
                }

                _entries[_entryCount++] = new Entry
                {
                    HostId = hostId,
                    Surface = surface,
                    Listener = surface as INativeOverlayOcclusionListener,
                };
                surface.OnAttached(0xABCD);
                return;
            }

            VisibleTrueUnderlayCount++;
            surface.OnAttached(0xBEEF);
        }

        public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement)
        {
            _ = hostId;
            _ = surface;
            _ = placement;
        }

        public void DetachUnderlay(uint hostId, INativeHostSurface surface)
        {
            DetachCount++;
            if (surface is NativeViewAdapter<TestNativeProps> { IsDisposed: true })
            {
                DisposedSeenBeforeOnDetached = true;
            }
            for (int i = 0; i < _entryCount; i++)
            {
                if (_entries[i].HostId == hostId)
                {
                    Entry removed = _entries[i];
                    int last = --_entryCount;
                    if (i != last)
                    {
                        _entries[i] = _entries[last];
                    }

                    _entries[last] = default;
                    if (removed.Occluded)
                    {
                        removed.Listener?.OnOcclusionChanged(false);
                    }

                    surface.OnDetached();
                    return;
                }
            }

            if (VisibleTrueUnderlayCount > 0)
            {
                VisibleTrueUnderlayCount--;
            }

            surface.OnDetached();
        }

        public void OnNativeHostsSynced(FrameArena arena, bool transparentSwapchainActive)
        {
            _ = transparentSwapchainActive;
            SyncCount++;
            if (_entryCount == 0)
            {
                return;
            }

            int count = NativeOverlayOcclusion.Compute(arena, _occScratch, _blockerScratch, out _, out _);
            ReadOnlySpan<OverlayOcclusionEntry> found = _occScratch.AsSpan(0, count);
            for (int i = 0; i < _entryCount; i++)
            {
                int at = NativeOverlayOcclusion.IndexOfHost(found, _entries[i].HostId);
                bool occluded = at >= 0 && found[at].Occluded;
                if (occluded != _entries[i].Occluded)
                {
                    _entries[i].Occluded = occluded;
                    _entries[i].Listener?.OnOcclusionChanged(occluded);
                }
            }
        }

        public void OnFramePresented()
        {
        }
    }

    private sealed class NativeViewHarnessHost : RaviaComponent
    {
        private static readonly RenderFragmentDelegate s_occludedFallback = RenderOccludedFallback;

        private static readonly RenderFragmentDelegate s_unsupportedFallback = RenderUnsupportedFallback;

        private static void RenderOccludedFallback(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey)
        {
            _ = owner;
            Style box = Ravia.Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            _ = b.Box(in box, ownerId.Value, RaviaKeys.Combine(scopeKey, 701u));
        }

        private static void RenderUnsupportedFallback(object owner, scoped ref FrameBuilder b, ComponentId ownerId, uint scopeKey)
        {
            _ = owner;
            Style box = Ravia.Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(40f),
            };
            _ = b.Box(in box, ownerId.Value, RaviaKeys.Combine(scopeKey, 702u));
        }

        private static readonly RaviaCallbackDelegate<bool> s_onOccluded =
            static (owner, occluded) => ((NativeViewHarnessHost)owner).RecordOcclusion(occluded);

        private static readonly RaviaCallbackDelegate s_onAttached =
            static owner => ((NativeViewHarnessHost)owner).AttachedEventCount++;

        private static readonly RaviaCallbackDelegate s_onDetached =
            static owner => ((NativeViewHarnessHost)owner).DetachedEventCount++;

        public NativeView<TestNativeProps>? MountedChild { get; private set; }
        public NativeViewAdapter<TestNativeProps>? Adapter { get; set; }
        public string? ViewKey { get; set; }
        public TestNativeProps Props { get; set; } = new("Pay", 100, true);
        public bool Hidden { get; set; }
        public bool UnmountNativeView { get; set; }
        public bool DisposeAdapterOnUnmount { get; set; }
        public bool ShowOccludingPortal { get; set; }
        public bool ProvideOccludedFallback { get; set; } = true;
        public bool ProvideUnsupportedFallback { get; set; } = true;
        public int OcclusionCallbackCount { get; private set; }
        public bool LastOccludedValue { get; private set; }
        public int AttachedEventCount { get; private set; }
        public int DetachedEventCount { get; private set; }

        public void Touch() => StateHasChanged();

        private void RecordOcclusion(bool occluded)
        {
            OcclusionCallbackCount++;
            LastOccludedValue = occluded;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Ravia.Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            _ = b.OpenBox(in rootStyle, selfId.Value, 1u);

            if (!UnmountNativeView)
            {
                if (!b.TryGetChild(selfId, 10u, 1u, out NativeView<TestNativeProps>? child, out ComponentId childId))
                {
                    child = new NativeView<TestNativeProps>();
                    childId = b.MountChild(selfId, 10u, 1u, child);
                }

                MountedChild = child;
                child.Adapter = Adapter;
                child.ViewKey = ViewKey;
                child.Props = Props;
                child.Hidden = Hidden;
                child.DisposeAdapterOnUnmount = DisposeAdapterOnUnmount;
                child.AccessibilityLabel = "Test Native View";
                child.Style = StyleOverride.None
                    .WithWidth(Dimension.Px(300f))
                    .WithHeight(Dimension.Px(180f));
                child.OccludedFallback = ProvideOccludedFallback
                    ? new RenderFragment(this, selfId, s_occludedFallback, 11u)
                    : default;
                child.UnsupportedFallback = ProvideUnsupportedFallback
                    ? new RenderFragment(this, selfId, s_unsupportedFallback, 12u)
                    : default;
                child.OnOccludedChanged = new RaviaCallback<bool>(this, s_onOccluded);
                child.OnAttached = new RaviaCallback(this, s_onAttached);
                child.OnDetached = new RaviaCallback(this, s_onDetached);
                b.RenderChild(child, childId, paramsChanged: true);
            }

            if (ShowOccludingPortal)
            {
                Style portalStyle = Ravia.Style.Default with
                {
                    Width = Dimension.Px(320f),
                    Height = Dimension.Px(220f),
                    Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated),
                };
                _ = b.OpenOverlay(
                    in portalStyle,
                    placement: OverlayPlacement.TopStart,
                    offsetPx: 0,
                    dismissOnOutsideClick: false,
                    occludesPointer: true,
                    componentId: selfId.Value,
                    stableKey: 20u);
                b.CloseOverlay();
            }

            b.CloseBox();
        }
    }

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

    private sealed class NativeViewFixture : IDisposable
    {
        public FrameArena Arena { get; } = new();
        public RaviaGpuContext Gpu { get; } = new();
        public RaviaHeadlessRenderer Headless { get; } = new(640, 480);
        public SwapchainTrackingRenderer Renderer { get; }
        public LoopbackOverlayBackend Backend { get; } = new();
        public NativeHostManager NativeHosts { get; }
        public RaviaBridgeServices Bridge { get; } = new();
        public NativeViewHarnessHost Host { get; } = new();
        public ComponentScene<NativeViewHarnessHost> Scene { get; }
        public FrameLoopController Loop { get; }

        public NativeViewFixture()
        {
            Renderer = new SwapchainTrackingRenderer(Gpu, Headless);
            NativeHosts = new NativeHostManager(Backend);
            Scene = new ComponentScene<NativeViewHarnessHost>(Host);
            Scene.AttachBridge(Bridge);
            Scene.AttachNativeHostManager(NativeHosts);
            Loop = new FrameLoopController(Scene, Arena, Renderer, ViewportMetrics.FromLogical(640f, 480f, 1f))
            {
                NativeOverlaySink = Backend,
            };
        }

        public FrameStepResult StepDirty()
        {
            Host.Touch();
            return Loop.StepIfDirty();
        }

        public void Dispose()
        {
            Scene.UnmountScene();
            Scene.AttachNativeHostManager(null);
            NativeHosts.Dispose();
            Bridge.Dispose();
            Headless.Dispose();
            Gpu.Dispose();
            Arena.Dispose();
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

    private sealed class DummyMacOsAdapter(nint handle) : MacOsNativeViewAdapter<TestNativeProps>(retainOnCreate: false, releaseOnDispose: false)
    {
        public int PropsUpdates { get; private set; }
        public int DisposeCalls { get; private set; }

        protected override nint CreateNsView() => handle;

        protected override void OnPropsUpdated(in TestNativeProps previous, in TestNativeProps next, bool isInitial) =>
            PropsUpdates++;

        protected override void DisposeNativeView() => DisposeCalls++;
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

    // ---- MF-6: iOS UIViewController child containment & EndEditing(true) contract ----------------------------------

    [Fact]
    public void MF6_IosViewControllerContainment_AndEndEditingContracts()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();

        string layeringSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Bridge", "NativeHostLayering.cs"));
        Assert.Contains("nint NativeViewControllerHandle => 0;", layeringSrc, StringComparison.Ordinal);

        string iosOverlaySrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.iOS", "IosNativeHostBackend.Overlay.cs"));
        Assert.Contains("NativeViewControllerHandle", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("_metalView.NextResponder", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("_metalView.Window?.RootViewController", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("parentVc.AddChildViewController(childVc);", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("childVc.DidMoveToParentViewController(parentVc);", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("childVc.WillMoveToParentViewController(null);", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("childVc.RemoveFromParentViewController();", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("childVc?.View", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("EndEditing(true)", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("DetachOverlayViewsAndController(in entry);", iosOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("DetachOverlayViewsAndController(in _overlays[i]);", iosOverlaySrc, StringComparison.Ordinal);

        // Deferred Add-to-App RaviaView parent-VC retry must run in OnNativeHostsSynced, TryUpdateOverlay, AND ApplyOverlay.
        int retryOccurrences = CountOccurrences(iosOverlaySrc, "EnsureChildViewControllerAttached(ref entry);");
        Assert.True(retryOccurrences >= 3, $"Expected deferred containment retry in OnNativeHostsSynced, TryUpdateOverlay, and ApplyOverlay, found {retryOccurrences}.");
        // Finding #1: Deferred 0-handle InteractiveOverlay must be consumed without falling through to true underlay.
        Assert.Contains("if (viewHandle == 0 && viewControllerHandle == 0)", iosOverlaySrc, StringComparison.Ordinal);

        string iosAdapterSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.iOS", "IosNativeViewAdapter.cs"));
        Assert.Contains("public static IosNativeViewContent FromView(UIView view)", iosAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("public static IosNativeViewContent FromViewController(UIViewController viewController)", iosAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("public static IosNativeViewContent FromViewHandle(nint viewHandle)", iosAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("public static IosNativeViewContent FromViewControllerHandle(nint viewControllerHandle)", iosAdapterSrc, StringComparison.Ordinal);
        Assert.Contains(".Handle.Handle", iosAdapterSrc, StringComparison.Ordinal);
    }

    // ---- MF-7: Android Context resolution, lifecycle state-machine & zero-AndroidX gate ----------------------------

    [Fact]
    public void MF7_AndroidContextResolution_LifecycleStateMachine_AndZeroAndroidXGate()
    {
        string root = LaneDW3aTestSupport.LocateRepoRoot();

        foreach (string project in new[] { "Ravia.Host.Android", "Ravia.Host.Android.Core", "Ravia.Video.Android" })
        {
            string androidCsproj = File.ReadAllText(Path.Combine(root, "src", project, project + ".csproj"));
            Assert.DoesNotContain("Include=\"Xamarin.AndroidX", androidCsproj, StringComparison.Ordinal);
            Assert.DoesNotContain("Include=\"Microsoft.Maui.Controls", androidCsproj, StringComparison.Ordinal);
            Assert.DoesNotContain("<UseMaui>true</UseMaui>", androidCsproj, StringComparison.Ordinal);
        }

        string hooksSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.Android.Core", "IAndroidHostHooks.cs"));
        Assert.Contains("bool IsStarted => CurrentActivity is { IsDestroyed: false, IsFinishing: false };", hooksSrc, StringComparison.Ordinal);
        Assert.Contains("bool IsResumed => IsStarted;", hooksSrc, StringComparison.Ordinal);
        Assert.Contains("_isStarted = true;", hooksSrc, StringComparison.Ordinal);
        Assert.Contains("_isResumed = true;", hooksSrc, StringComparison.Ordinal);
        Assert.Contains("_isResumed = false;", hooksSrc, StringComparison.Ordinal);
        Assert.Contains("_isStarted = false;", hooksSrc, StringComparison.Ordinal);

        string androidBackendSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.Android.Core", "AndroidNativeHostBackend.cs"));
        Assert.Contains("public interface IAndroidContextNativeHostSurface : IAndroidNativeHostSurface", androidBackendSrc, StringComparison.Ordinal);
        Assert.Contains("View? ResolveNativeView(", androidBackendSrc, StringComparison.Ordinal);

        string androidOverlaySrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.Android.Core", "AndroidNativeHostBackend.Overlay.cs"));
        Assert.Contains("surface is IAndroidContextNativeHostSurface contextSurface", androidOverlaySrc, StringComparison.Ordinal);
        Assert.Contains("contextSurface.ResolveNativeView(rootContext)", androidOverlaySrc, StringComparison.Ordinal);

        string androidAdapterSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.Android.Core", "AndroidNativeViewAdapter.cs"));
        Assert.DoesNotContain("using AndroidX", androidAdapterSrc, StringComparison.Ordinal);
        Assert.DoesNotContain("using Xamarin.AndroidX", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("protected AndroidNativeViewAdapter(IAndroidHostHooks? hooks = null)", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("protected AndroidNativeViewAdapter(Context? context, IAndroidHostHooks? hooks = null)", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("IAndroidContextNativeHostSurface", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("EmitStarted();", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("EmitResumed();", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("EmitPaused();", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("EmitStopped();", androidAdapterSrc, StringComparison.Ordinal);
        Assert.Contains("EmitDestroyed();", androidAdapterSrc, StringComparison.Ordinal);

        // Verify OnNativeDetached does NOT emit terminal Destroyed (preserves re-attach after Hidden toggle).
        int detachStart = androidAdapterSrc.IndexOf("protected override void OnNativeDetached()", StringComparison.Ordinal);
        int detachEnd = androidAdapterSrc.IndexOf("protected override void OnBeforeDisposeNativeView()", StringComparison.Ordinal);
        Assert.True(detachStart >= 0 && detachEnd > detachStart);
        string detachBody = androidAdapterSrc[detachStart..detachEnd];
        Assert.Contains("EmitPaused();", detachBody, StringComparison.Ordinal);
        Assert.Contains("EmitStopped();", detachBody, StringComparison.Ordinal);
        Assert.DoesNotContain("EmitDestroyed();", detachBody, StringComparison.Ordinal);
    }

    // ---- MF-8: Opaque swapchain (D10b), macOS responder hardening, MacOsNativeViewAdapter & LOC gate ---------------

    [Fact]
    public void MF8_OpaqueSwapchain_MacOsResponderHardening_AndModularityLocGate()
    {
        // D10b: Pages with only <NativeView> keep VisibleTrueUnderlayCount == 0 and opaque swapchain.
        using var fx = new NativeViewFixture();
        using var adapter = new InMemoryNativeViewAdapter<TestNativeProps>();
        fx.Host.Adapter = adapter;
        _ = fx.StepDirty();

        Assert.Equal(0, fx.Backend.VisibleTrueUnderlayCount);
        Assert.Equal(0, fx.Renderer.TransparentTrueRequests);
        Assert.False(fx.Renderer.TransparentSwapchainEnabled);

        // MacOsNativeViewAdapter basic handle & disposal contract.
        using var macAdapter = new DummyMacOsAdapter(0x5555);
        Assert.Equal(0x5555, macAdapter.NativeViewHandle);
        Assert.True(macAdapter.IsCreated);
        macAdapter.Dispose();
        Assert.Equal(1, macAdapter.DisposeCalls);
        Assert.Equal(0, macAdapter.NativeViewHandle);

        // macOS responder hardening & SmokeCheck overlay wiring contracts.
        string root = LaneDW3aTestSupport.LocateRepoRoot();
        string macOverlaySrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.MacOS", "MacOsWindowBackend.NativeOverlay.cs"));
        int detachIdx = macOverlaySrc.IndexOf("private bool DetachOverlay(uint hostId)", StringComparison.Ordinal);
        int descendantBeforeReleaseIdx = macOverlaySrc.IndexOf("detachedOwnedFocus", detachIdx, StringComparison.Ordinal);
        int releaseEntryIdx = macOverlaySrc.IndexOf("ReleaseOverlayEntry(in entry);", detachIdx, StringComparison.Ordinal);
        Assert.True(detachIdx >= 0 && descendantBeforeReleaseIdx > detachIdx && descendantBeforeReleaseIdx < releaseEntryIdx);

        int focusAtIdx = macOverlaySrc.IndexOf("private void FocusOverlayAt(float x, float y)", StringComparison.Ordinal);
        int focusDescendantIdx = macOverlaySrc.IndexOf("_selIsDescendantOf", focusAtIdx, StringComparison.Ordinal);
        int makeFirstRespIdx = macOverlaySrc.IndexOf("_selMakeFirstResponder", focusAtIdx, StringComparison.Ordinal);
        Assert.True(focusAtIdx >= 0 && focusDescendantIdx > focusAtIdx && focusDescendantIdx < makeFirstRespIdx);

        string macHostSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host.MacOS", "MacOsWindowBackend.NativeHost.cs"));
        Assert.Contains("if (overlayView != 0)", macHostSrc, StringComparison.Ordinal);
        Assert.Contains("if (surface is INativeHostLayerSurface { Layer: NativeHostLayer.InteractiveOverlay })", macHostSrc, StringComparison.Ordinal);

        string smokeCheckSrc = File.ReadAllText(Path.Combine(root, "src", "Ravia.Host", "RaviaApp.SmokeCheck.Provider.cs"));
        Assert.Contains("backend.AttachNativeOverlayController(controller);", smokeCheckSrc, StringComparison.Ordinal);

        // Non-test file LOC <= 1,000 gate across every new/modified Lane D4b file.
        string[] nonTestFiles =
        [
            "src/Ravia.Bridge/NativeHostLayering.cs",
            "src/Ravia/NativeHost/ComponentHost.NativeViewWakeup.cs",
            "src/Ravia/NativeHost/NativeViewAdapter.cs",
            "src/Ravia/NativeHost/NativeView.cs",
            "src/Ravia/NativeHost/NativeViewRegistry.cs",
            "src/Ravia.Host.MacOS/MacOsNativeViewAdapter.cs",
            "src/Ravia.Host.MacOS/MacOsWindowBackend.NativeHost.cs",
            "src/Ravia.Host.MacOS/MacOsWindowBackend.NativeOverlay.cs",
            "src/Ravia.Host/RaviaApp.SmokeCheck.Provider.cs",
            "src/Ravia.Host.iOS/IosNativeHostBackend.Overlay.cs",
            "src/Ravia.Host.iOS/IosNativeViewAdapter.cs",
            "src/Ravia.Host.Android.Core/IAndroidHostHooks.cs",
            "src/Ravia.Host.Android.Core/AndroidNativeHostBackend.cs",
            "src/Ravia.Host.Android.Core/AndroidNativeHostBackend.Overlay.cs",
            "src/Ravia.Host.Android.Core/AndroidNativeViewAdapter.cs",
            "samples/Ravia.Samples.M8c2a/MacOsNativeControlAdapter.cs",
            "samples/Ravia.Samples.M8c2a/NativeViewLab.ravia",
            "samples/Ravia.Samples.M8c2a/NativeViewLab.ravia.cs",
            "samples/Ravia.Samples.M2c.iOS/IosNativeShowcaseAdapter.cs",
            "samples/Ravia.Samples.M2c.Android/AndroidNativeShowcaseAdapter.cs",
        ];

        foreach (string relPath in nonTestFiles)
        {
            string fullPath = Path.Combine(root, relPath);
            Assert.True(File.Exists(fullPath), $"Expected file '{relPath}' to exist.");
            int lineCount = File.ReadAllLines(fullPath).Length;
            Assert.True(lineCount <= 1000, $"File '{relPath}' has {lineCount} lines (exceeds 1,000 LOC limit).");
        }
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

    private static int CountOccurrences(string source, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = source.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }
}
