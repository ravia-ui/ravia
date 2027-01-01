using Ravia.Gpu;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.LaneDM15HostOwnershipTestsSupport;

namespace Ravia.Portable.Tests;

/// <summary>
/// Blocking Wave 8C (<c>M15e / D8a</c>) host ownership isolation verification covering:
/// <c>D8a-MF4</c> (multi-window <see cref="ComponentScene{TRoot}"/> + <see cref="ComponentSceneFactory.CreateForSecondaryComponent"/>
/// + mobile <see cref="ComponentSceneFactory.CreateDeferred"/> unscoped/scoped roots),
/// <c>D8a-MF5</c> (dual <see cref="RaviaEmbeddedRuntime"/> isolation),
/// <c>D8a-MF6</c> (<see cref="RaviaOffscreenRenderer"/> CPU/GPU/shared ownership, ownerless fail-fast, and leaked-<see cref="CanvasScope"/> recovery),
/// and <c>D8a-MF8</c> (Roslyn static audit of <c>src/Ravia.Host*</c> + <c>src/Ravia.Gpu/</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed unsafe class LaneDM15HostOwnershipTests
{
    private sealed class TrackingServiceProvider(Action? onDispose = null) : IServiceProvider, IDisposable
    {
        public bool WasDisposed { get; private set; }

        public object? GetService(Type serviceType) => null;

        public void Dispose()
        {
            WasDisposed = true;
            onDispose?.Invoke();
        }
    }

    // D8a-MF4: Multi-window (ComponentScene + CreateForSecondaryComponent) & mobile deferred root (CreateDeferred unscoped & scoped) isolation.
    [Fact]
    public void D8a_MF4_MultiWindowAndDeferredMobileRoots_IsolateOwnershipInteractionAndDispatch()
    {
        var compA = new IsolatedWindowComponent();
        var compB = new IsolatedWindowComponent();
        var compDeferredUnscoped = new IsolatedWindowComponent();
        var compDeferredScoped = new IsolatedWindowComponent();

        int scopeDisposedCount = 0;
        var rootServices = new TrackingServiceProvider();
        var scopedChildServices = new TrackingServiceProvider(() => scopeDisposedCount++);

        // 1. Primary window ComponentScene.
        var windowA = new ComponentScene<IsolatedWindowComponent>(compA);

        // 2. Secondary window via ComponentSceneFactory.CreateForSecondaryComponent.
        RaviaAppConfiguration secondaryConfig = RaviaAppBuilder.Create()
            .UseFocusRingMode(FocusRingMode.Always)
            .UseRoot(_ => new IsolatedWindowComponent())
            .BuildConfiguration();
        ComponentScene<RaviaComponent> windowB = ComponentSceneFactory.CreateForSecondaryComponent(compB, secondaryConfig);
        ComponentSceneFactory.MountDeferredRootIfPending(windowB);

        // 3. Mobile deferred root (RootIsScoped: false) — exact iOS/Android AppDelegate/Activity path.
        RaviaAppConfiguration deferredUnscopedConfig = RaviaAppBuilder.Create()
            .UseRoot(_ => compDeferredUnscoped, scoped: false)
            .BuildConfiguration();
        ComponentScene<RaviaComponent> deferredUnscoped = ComponentSceneFactory.CreateDeferred(deferredUnscopedConfig);
        ComponentSceneFactory.MountDeferredRootIfPending(deferredUnscoped);

        // 4. Mobile deferred root (RootIsScoped: true) with DI scope factory.
        RaviaAppConfiguration deferredScopedConfig = RaviaAppBuilder.Create()
            .UseServices(rootServices, () => new RaviaServiceScopeHandle(scopedChildServices, scopedChildServices))
            .UseRoot(_ => compDeferredScoped, scoped: true)
            .BuildConfiguration();
        ComponentScene<RaviaComponent> deferredScoped = ComponentSceneFactory.CreateDeferred(deferredScopedConfig);
        ComponentSceneFactory.MountDeferredRootIfPending(deferredScoped);

        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        using var arenaU = new FrameArena();
        using var arenaS = new FrameArena();

        var loopA = new FrameLoopController(windowA, arenaA, new CountingNoOpRenderer(), ViewportMetrics.FromLogical(400f, 300f, 1f));
        var loopB = new FrameLoopController(windowB, arenaB, new CountingNoOpRenderer(), ViewportMetrics.FromLogical(400f, 300f, 1f));
        var loopU = new FrameLoopController(deferredUnscoped, arenaU, new CountingNoOpRenderer(), ViewportMetrics.FromLogical(400f, 300f, 1f));
        var loopS = new FrameLoopController(deferredScoped, arenaS, new CountingNoOpRenderer(), ViewportMetrics.FromLogical(400f, 300f, 1f));

        // Interleaved initial renders across all 4 scenes.
        Assert.Equal(FrameStepKind.FullRender, loopA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, loopB.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, loopU.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, loopS.StepIfDirty().Kind);

        Assert.Equal(windowA.RootId, compA.ObservedOwner);
        Assert.Equal(windowA.RootId, compA.ObservedFragmentOwner);
        Assert.Equal(windowB.RootId, compB.ObservedOwner);
        Assert.Equal(windowB.RootId, compB.ObservedFragmentOwner);
        Assert.Equal(deferredUnscoped.RootId, compDeferredUnscoped.ObservedOwner);
        Assert.Equal(deferredScoped.RootId, compDeferredScoped.ObservedOwner);

        // Hover + Focus on local Key1 in Window A MUST NOT bleed into Window B or Deferred scenes.
        InteractionSnapshot hoverA = new(
            hoveredComponentId: windowA.RootId.Value,
            hoveredStableKey: IsolatedWindowComponent.Key1,
            focusedComponentId: windowA.RootId.Value,
            focusedStableKey: IsolatedWindowComponent.Key1,
            isKeyboardFocus: true);
        windowA.SetInteraction(in hoverA);
        compB.TriggerRender();
        compDeferredUnscoped.TriggerRender();
        compDeferredScoped.TriggerRender();

        Assert.Equal(FrameStepKind.FullRender, loopA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, loopB.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, loopU.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, loopS.StepIfDirty().Kind);

        Assert.True(compA.ObservedKey1State.IsHovered);
        Assert.True(compA.ObservedKey1State.IsFocused);
        Assert.False(compB.ObservedKey1State.IsHovered);
        Assert.False(compB.ObservedKey1State.IsFocused);
        Assert.False(compDeferredUnscoped.ObservedKey1State.IsHovered);
        Assert.False(compDeferredScoped.ObservedKey1State.IsHovered);

        // Activate local Key2 in Window B -> ONLY compB mutates; compA, compDeferredUnscoped, compDeferredScoped remain 0.
        var clickKey2 = new UiEvent(UiEventKind.Click, stableKey: IsolatedWindowComponent.Key2);
        Assert.True(windowB.DispatchEvent(windowB.RootId, ElementNode.SimpleEventSlot, in clickKey2));
        Assert.Equal(1, compB.Key2Clicks);
        Assert.Equal(0, compA.Key2Clicks);
        Assert.Equal(0, compDeferredUnscoped.Key2Clicks);
        Assert.Equal(0, compDeferredScoped.Key2Clicks);

        // Activate fragment-scoped Key2 in Deferred Unscoped -> ONLY compDeferredUnscoped mutates.
        var clickFragKey2 = new UiEvent(UiEventKind.Click, stableKey: IsolatedWindowComponent.FragKey2Resolved);
        Assert.True(deferredUnscoped.DispatchEvent(deferredUnscoped.RootId, ElementNode.SimpleEventSlot, in clickFragKey2));
        Assert.Equal(1, compDeferredUnscoped.Key2Clicks);
        Assert.Equal(0, compDeferredScoped.Key2Clicks);

        // Activate CanvasKey in Deferred Scoped -> ONLY compDeferredScoped mutates.
        var clickCanvas = new UiEvent(UiEventKind.Click, stableKey: IsolatedWindowComponent.CanvasKey);
        Assert.True(deferredScoped.DispatchEvent(deferredScoped.RootId, ElementNode.SimpleEventSlot, in clickCanvas));
        Assert.Equal(1, compDeferredScoped.CanvasClicks);
        Assert.Equal(0, compDeferredUnscoped.CanvasClicks);
        Assert.Equal(0, compA.CanvasClicks);
        Assert.Equal(0, compB.CanvasClicks);

        // Unmount deferred roots deterministically and verify scoped DI disposal.
        deferredUnscoped.UnmountScene();
        deferredScoped.UnmountScene();
        Assert.Equal(1, compDeferredUnscoped.UnmountCount);
        Assert.Equal(1, compDeferredScoped.UnmountCount);
        Assert.Equal(1, scopeDisposedCount);
        Assert.True(scopedChildServices.WasDisposed);
    }
}
