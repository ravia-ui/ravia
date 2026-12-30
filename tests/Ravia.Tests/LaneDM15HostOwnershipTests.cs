using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Samples.M15.LaneD;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Blocking Wave 8C (<c>M15e / D8a</c>) host ownership isolation verification covering:
/// <c>D8a-MF4</c> (multi-window <see cref="ComponentScene{TRoot}"/> + <see cref="ComponentSceneFactory.CreateForSecondaryComponent"/>
/// + mobile <see cref="ComponentSceneFactory.CreateDeferred"/> unscoped/scoped roots),
/// <c>D8a-MF5</c> (dual <see cref="RaviaEmbeddedRuntime"/> isolation),
/// <c>D8a-MF6</c> (<see cref="RaviaOffscreenRenderer"/> CPU/GPU/shared ownership, ownerless fail-fast, and leaked-<see cref="CanvasScope"/> recovery),
/// <c>D8a-MF7</c> (<c>0 B</c> steady-state GC across multi-window, deferred root, embedded, and warmed <see cref="LaneDShowcasePage"/> + <c>OnUnmount</c> disposal),
/// and <c>D8a-MF8</c> (Roslyn static audit of <c>src/Ravia.Host*</c> + <c>src/Ravia.Gpu/</c>).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed unsafe partial class LaneDM15HostOwnershipTests
{
    private sealed class IsolatedWindowComponent : RaviaComponent
    {
        public const uint Key1 = 1u;
        public const uint Key2 = 2u;
        public const uint CanvasKey = 3u;
        private const uint FragScope = 31u;
        public static readonly uint FragKey2Resolved = RaviaKeys.Combine(FragScope, Key2);

        private static readonly RenderFragmentDelegate s_fragmentThunk = static (object ownerObj, scoped ref FrameBuilder fb, ComponentId _, uint _) =>
        {
            var comp = (IsolatedWindowComponent)ownerObj;
            comp.ObservedFragmentOwner = fb.OwnerId;
            _ = fb.Button($"FragKey2 ({comp.Key2Clicks})", key: Key2);
        };

        public int Key1Clicks { get; private set; }

        public int Key2Clicks { get; private set; }

        public int CanvasClicks { get; private set; }

        public int UnmountCount { get; private set; }

        public ComponentId ObservedOwner { get; private set; }

        public ComponentId ObservedFragmentOwner { get; private set; }

        public InteractionState ObservedKey1State { get; private set; }

        public InteractionState ObservedCanvasState { get; private set; }

        public void TriggerRender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ObservedOwner = b.OwnerId;
            ObservedKey1State = b.GetInteraction(Key1);

            Style rootStyle = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(300f),
                Height = Dimension.Px(200f),
                Padding = Edges.All(8f),
                GapRow = 6f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };

            _ = b.OpenCol(in rootStyle, b.OwnerId.Value, 100u);
            try
            {
                _ = b.Button($"Key1 ({Key1Clicks})", key: Key1);
                _ = b.Button($"Key2 ({Key2Clicks})", key: Key2);

                var frag = new RenderFragment(this, b.OwnerId, s_fragmentThunk, FragScope);
                frag.Invoke(ref b);

                Style canvasStyle = Style.Default with
                {
                    Width = Dimension.Px(140f),
                    Height = Dimension.Px(44f),
                    BorderRadius = Corners.All(6f),
                };
                var c = b.Canvas(in canvasStyle, InteractionMode.Click, key: CanvasKey);
                try
                {
                    ObservedCanvasState = c.State;
                    if (c.IsOpen && c.Width > 0f && c.Height > 0f)
                    {
                        c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromTheme(ThemeColorId.Accent), radius: 6f);
                        c.DrawText(8f, 12f, c.Width - 16f, 12f, ColorToken.FromHexRgba(0xFFFFFFFFu), $"C={CanvasClicks}");
                    }
                }
                finally
                {
                    c.Dispose();
                }
            }
            finally
            {
                b.CloseCol();
            }
        }

        protected override void OnEvent(in UiEvent e)
        {
            if (e.Kind != UiEventKind.Click)
            {
                return;
            }

            if (e.StableKey == Key1)
            {
                Key1Clicks++;
            }
            else if (e.StableKey == Key2 || e.StableKey == FragKey2Resolved)
            {
                Key2Clicks++;
            }
            else if (e.StableKey == CanvasKey)
            {
                CanvasClicks++;
            }
            else
            {
                return;
            }

            StateHasChanged();
        }

        public override void OnUnmount()
        {
            UnmountCount++;
            base.OnUnmount();
        }
    }

    private sealed class LeakingCanvasThrowComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(80f),
                Height = Dimension.Px(40f),
            };
            // Deliberately open CanvasScope, draw, and throw without disposing to verify recovery.
            CanvasScope leaked = b.Canvas(in canvasStyle, InteractionMode.Click, key: 1u);
            leaked.FillRect(0f, 0f, 40f, 20f, ColorToken.FromRgba(239, 68, 68, 255));
            throw new InvalidOperationException("Offscreen leaked CanvasScope sentinel");
        }
    }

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

    private sealed class CountingNoOpRenderer : IFrameRenderer
    {
        public int RenderCount { get; private set; }

        public void Resize(uint physicalWidth, uint physicalHeight) { }

        public void SetTheme(in ThemePalette palette) { }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            // Zero active layout boxes so recycled native arena slabs never leak stale sizes into CanvasSizeStore.
            FramePacket packet = arena.BuildPacket();
            if (packet.LayoutBoxesOut != null && packet.NodeCount > 0)
            {
                new Span<LayoutBox>(packet.LayoutBoxesOut, (int)packet.NodeCount).Clear();
            }

            RenderCount++;
            return default;
        }

        public RaviaRenderStats RedrawCached()
        {
            RenderCount++;
            return default;
        }
    }

    private sealed class StubBridgeHostContext : IBridgeHostContext
    {
        public nint WindowHandle => 0;
        public nint ViewHandle => 0;
        public nint ApplicationHandle => 0;
        public string ApplicationTitle => "D8aHostTest";
        public bool IsMainThread => true;
        public void PostMainThreadAction(Action action) => action();
        public void RequestClose() { }
        public void GetLogicalContentSize(out float width, out float height) { width = 400f; height = 300f; }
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

    // D8a-MF5: Dual RaviaEmbeddedRuntime isolation (OwnerId, dispatch, pause/resume, 5-stage Dispose).
    [Fact]
    public void D8a_MF5_DualRaviaEmbeddedRuntime_IsolatesOwnershipDispatchAndPauseResumeLifecycle()
    {
        var compA = new IsolatedWindowComponent();
        var compB = new IsolatedWindowComponent();
        var rendererA = new CountingNoOpRenderer();
        var rendererB = new CountingNoOpRenderer();

        RaviaAppConfiguration configA = RaviaAppBuilder.Create().UseRoot(_ => compA).BuildConfiguration();
        RaviaAppConfiguration configB = RaviaAppBuilder.Create().UseRoot(_ => compB).BuildConfiguration();

        ViewportMetrics metrics = ViewportMetrics.FromLogical(360f, 240f, 2f);
        using var runtimeA = new RaviaEmbeddedRuntime(configA, new StubBridgeHostContext(), initialRenderer: rendererA, initialMetrics: metrics);
        using var runtimeB = new RaviaEmbeddedRuntime(configB, new StubBridgeHostContext(), initialRenderer: rendererB, initialMetrics: metrics);

        Assert.Equal(FrameStepKind.FullRender, runtimeA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, runtimeB.StepIfDirty().Kind);

        var sceneA = Assert.IsType<ComponentScene<RaviaComponent>>(runtimeA.Scene);
        var sceneB = Assert.IsType<ComponentScene<RaviaComponent>>(runtimeB.Scene);
        Assert.NotSame(sceneA.Host, sceneB.Host);
        Assert.Equal(sceneA.RootId, compA.ObservedOwner);
        Assert.Equal(sceneB.RootId, compB.ObservedOwner);

        // Dispatch local Key2 on Runtime B only.
        var clickKey2 = new UiEvent(UiEventKind.Click, stableKey: IsolatedWindowComponent.Key2);
        Assert.True(sceneB.DispatchEvent(sceneB.RootId, ElementNode.SimpleEventSlot, in clickKey2));
        Assert.Equal(1, compB.Key2Clicks);
        Assert.Equal(0, compA.Key2Clicks);
        Assert.Equal(FrameStepKind.Idle, runtimeA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, runtimeB.StepIfDirty().Kind);

        // Pause Runtime A -> dirtying Runtime A produces Idle while Runtime B remains fully active.
        runtimeA.SetPaused(true);
        Assert.Equal(RaviaEmbeddedState.Paused, runtimeA.State);
        Assert.Equal(RaviaEmbeddedState.Attached, runtimeB.State);

        var clickCanvas = new UiEvent(UiEventKind.Click, stableKey: IsolatedWindowComponent.CanvasKey);
        Assert.True(sceneA.DispatchEvent(sceneA.RootId, ElementNode.SimpleEventSlot, in clickCanvas));
        Assert.True(sceneB.DispatchEvent(sceneB.RootId, ElementNode.SimpleEventSlot, in clickCanvas));
        Assert.Equal(FrameStepKind.Idle, runtimeA.StepIfDirty().Kind);
        Assert.Equal(FrameStepKind.FullRender, runtimeB.StepIfDirty().Kind);

        // Resuming Runtime A renders its pending dirty frame cleanly without disturbing Runtime B.
        int bRendersBeforeResume = rendererB.RenderCount;
        runtimeA.SetPaused(false);
        Assert.Equal(RaviaEmbeddedState.Attached, runtimeA.State);
        Assert.Equal(FrameStepKind.FullRender, runtimeA.StepIfDirty().Kind);
        Assert.Equal(bRendersBeforeResume, rendererB.RenderCount);

        runtimeA.Dispose();
        Assert.True(runtimeA.IsDisposed);
        Assert.Equal(1, compA.UnmountCount);
        Assert.False(runtimeB.IsDisposed);
        Assert.Equal(0, compB.UnmountCount);

        // Runtime B continues rendering after Runtime A is disposed.
        compB.TriggerRender();
        Assert.Equal(FrameStepKind.FullRender, runtimeB.StepIfDirty().Kind);
    }

    // D8a-MF6: RaviaOffscreenRenderer (SoftwareOnly, Auto, CreateShared guard + macOS GPU gated live CreateShared),
    // ownerless RenderToRgba8 fail-fast, leaked-CanvasScope recovery, and live ComponentScene isolation.
    [Fact]
    public void D8a_MF6_RaviaOffscreenRenderer_OwnershipOwnerlessFailFastLeakedCanvasRecoveryAndSharedSurface()
    {
        // 1. CreateShared rejects SoftwareOnly unconditionally.
        using (var dummySurface = new RaviaGpuSurface(0))
        {
            var swOpts = new OffscreenRenderOptions(width: 160u, height: 120u, dpiScale: 1f, theme: ThemePalettes.Dark, rendererMode: RaviaRendererMode.SoftwareOnly);
            _ = Assert.Throws<ArgumentException>(() => RaviaOffscreenRenderer.CreateShared(dummySurface, swOpts));
        }

        // 2. Live ComponentScene running concurrently to verify offscreen throws never bleed into a live scene.
        var liveComp = new IsolatedWindowComponent();
        var liveScene = new ComponentScene<IsolatedWindowComponent>(liveComp);
        using var liveArena = new FrameArena();
        var liveLoop = new FrameLoopController(liveScene, liveArena, new CountingNoOpRenderer(), ViewportMetrics.FromLogical(320f, 220f, 1f));
        Assert.Equal(FrameStepKind.FullRender, liveLoop.StepIfDirty().Kind);
        Assert.Equal(liveScene.RootId, liveComp.ObservedOwner);

        // 3. SoftwareOnly offscreen renderer (unconditional across all CI runners).
        using (var swOffscreen = RaviaOffscreenRenderer.CreateStandalone(
            new OffscreenRenderOptions(width: 320u, height: 220u, dpiScale: 1f, theme: ThemePalettes.Dark, rendererMode: RaviaRendererMode.SoftwareOnly)))
        {
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, swOffscreen.RendererInfo.ActiveBackend);
            VerifyOffscreenOwnershipAndRecovery(swOffscreen, liveComp, liveScene, liveLoop);
        }

        // 4. Auto offscreen renderer (proves resolved hardware GPU or CPU fallback backend).
        bool hasHardwareGpu = false;
        using (var autoOffscreen = RaviaOffscreenRenderer.CreateStandalone(
            new OffscreenRenderOptions(width: 320u, height: 220u, dpiScale: 1f, theme: ThemePalettes.Light, rendererMode: RaviaRendererMode.Auto)))
        {
            hasHardwareGpu = autoOffscreen.RendererInfo.ActiveBackend == RaviaRendererBackendKind.HardwareGpu;
            VerifyOffscreenOwnershipAndRecovery(autoOffscreen, liveComp, liveScene, liveLoop);
        }

        // 5. macOS arm64 hardware GPU gated live CAMetalLayer CreateShared verification.
        if (OperatingSystem.IsMacOS() &&
            RuntimeInformation.ProcessArchitecture == Architecture.Arm64 &&
            hasHardwareGpu)
        {
            _ = NativeLibrary.Load("/System/Library/Frameworks/QuartzCore.framework/QuartzCore");
            nint pool = ObjcAutoreleasePoolPush();
            try
            {
                nint layerCls = ObjcGetClass("CAMetalLayer"u8);
                Assert.NotEqual(0, layerCls);
                nint layer = ObjcMsgSend(layerCls, SelRegisterName("layer"u8));
                Assert.NotEqual(0, layer);

                var desc = new RaviaSurfaceDesc
                {
                    NativeHandlePrimary = layer,
                    NativeHandleSecondary = 0,
                    Kind = RaviaSurfaceKind.CoreAnimationLayer,
                    PresentMode = RaviaPresentMode.FifoVsync,
                    PhysicalWidth = 320u,
                    PhysicalHeight = 220u,
                    DpiScale = 1f,
                    Flags = RaviaSurfaceFlags.None,
                };

                using var liveSurface = new RaviaGpuSurface(in desc);
                using var sharedOffscreen = RaviaOffscreenRenderer.CreateShared(
                    liveSurface,
                    new OffscreenRenderOptions(width: 320u, height: 220u, dpiScale: 1f, theme: ThemePalettes.Dark, rendererMode: RaviaRendererMode.Auto));
                Assert.Equal(RaviaRendererBackendKind.HardwareGpu, sharedOffscreen.RendererInfo.ActiveBackend);
                VerifyOffscreenOwnershipAndRecovery(sharedOffscreen, liveComp, liveScene, liveLoop);
            }
            finally
            {
                ObjcAutoreleasePoolPop(pool);
            }
        }
    }

    // D8a-MF7: 0 B steady-state GC across multi-window, deferred mobile root, dual embedded, and warmed LaneDShowcasePage + OnUnmount disposal.
    [Fact]
    public void D8a_MF7_ZeroGcSteadyState_MultiWindowDeferredEmbeddedAndShowcasePageWithOnUnmountDisposal()
    {
        // 1. Multi-window + deferred mobile root (unscoped & scoped) 0 B steady-state GC.
        {
            var compA = new IsolatedWindowComponent();
            var compB = new IsolatedWindowComponent();
            var compU = new IsolatedWindowComponent();
            var compS = new IsolatedWindowComponent();
            var rootServices = new TrackingServiceProvider();
            var childServices = new TrackingServiceProvider();

            var sceneA = new ComponentScene<IsolatedWindowComponent>(compA);
            RaviaAppConfiguration cfgB = RaviaAppBuilder.Create().UseRoot(_ => new IsolatedWindowComponent()).BuildConfiguration();
            ComponentScene<RaviaComponent> sceneB = ComponentSceneFactory.CreateForSecondaryComponent(compB, cfgB);
            ComponentSceneFactory.MountDeferredRootIfPending(sceneB);

            ComponentScene<RaviaComponent> sceneU = ComponentSceneFactory.CreateDeferred(
                RaviaAppBuilder.Create().UseRoot(_ => compU, scoped: false).BuildConfiguration());
            ComponentSceneFactory.MountDeferredRootIfPending(sceneU);

            ComponentScene<RaviaComponent> sceneS = ComponentSceneFactory.CreateDeferred(
                RaviaAppBuilder.Create()
                    .UseServices(rootServices, () => new RaviaServiceScopeHandle(childServices, childServices))
                    .UseRoot(_ => compS, scoped: true)
                    .BuildConfiguration());
            ComponentSceneFactory.MountDeferredRootIfPending(sceneS);

            using var arenaA = new FrameArena();
            using var arenaB = new FrameArena();
            using var arenaU = new FrameArena();
            using var arenaS = new FrameArena();
            var loopA = new FrameLoopController(sceneA, arenaA, new CountingNoOpRenderer(), ViewportMetrics.FromLogical(320f, 220f, 1f));
            var loopB = new FrameLoopController(sceneB, arenaB, new CountingNoOpRenderer(), ViewportMetrics.FromLogical(320f, 220f, 1f));
            var loopU = new FrameLoopController(sceneU, arenaU, new CountingNoOpRenderer(), ViewportMetrics.FromLogical(320f, 220f, 1f));
            var loopS = new FrameLoopController(sceneS, arenaS, new CountingNoOpRenderer(), ViewportMetrics.FromLogical(320f, 220f, 1f));

            var clickKey2 = new UiEvent(UiEventKind.Click, stableKey: IsolatedWindowComponent.Key2);
            var clickCanvas = new UiEvent(UiEventKind.Click, stableKey: IsolatedWindowComponent.CanvasKey);

            for (int i = 0; i < 6; i++)
            {
                _ = sceneA.DispatchEvent(sceneA.RootId, ElementNode.SimpleEventSlot, in clickKey2);
                _ = sceneB.DispatchEvent(sceneB.RootId, ElementNode.SimpleEventSlot, in clickKey2);
                _ = sceneU.DispatchEvent(sceneU.RootId, ElementNode.SimpleEventSlot, in clickCanvas);
                _ = sceneS.DispatchEvent(sceneS.RootId, ElementNode.SimpleEventSlot, in clickCanvas);
                _ = loopA.StepIfDirty();
                _ = loopB.StepIfDirty();
                _ = loopU.StepIfDirty();
                _ = loopS.StepIfDirty();
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 15; i++)
            {
                _ = sceneA.DispatchEvent(sceneA.RootId, ElementNode.SimpleEventSlot, in clickKey2);
                _ = sceneB.DispatchEvent(sceneB.RootId, ElementNode.SimpleEventSlot, in clickKey2);
                _ = sceneU.DispatchEvent(sceneU.RootId, ElementNode.SimpleEventSlot, in clickCanvas);
                _ = sceneS.DispatchEvent(sceneS.RootId, ElementNode.SimpleEventSlot, in clickCanvas);
                _ = loopA.StepIfDirty();
                _ = loopB.StepIfDirty();
                _ = loopU.StepIfDirty();
                _ = loopS.StepIfDirty();
            }

            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        // 2. Dual RaviaEmbeddedRuntime 0 B steady-state GC.
        {
            var compA = new IsolatedWindowComponent();
            var compB = new IsolatedWindowComponent();
            ViewportMetrics metrics = ViewportMetrics.FromLogical(320f, 220f, 1f);
            using var rtA = new RaviaEmbeddedRuntime(RaviaAppBuilder.Create().UseRoot(_ => compA).BuildConfiguration(), new StubBridgeHostContext(), initialRenderer: new CountingNoOpRenderer(), initialMetrics: metrics);
            using var rtB = new RaviaEmbeddedRuntime(RaviaAppBuilder.Create().UseRoot(_ => compB).BuildConfiguration(), new StubBridgeHostContext(), initialRenderer: new CountingNoOpRenderer(), initialMetrics: metrics);

            var sceneA = (ComponentScene<RaviaComponent>)rtA.Scene;
            var sceneB = (ComponentScene<RaviaComponent>)rtB.Scene;
            var clickKey1 = new UiEvent(UiEventKind.Click, stableKey: IsolatedWindowComponent.Key1);

            for (int i = 0; i < 6; i++)
            {
                _ = sceneA.DispatchEvent(sceneA.RootId, ElementNode.SimpleEventSlot, in clickKey1);
                _ = sceneB.DispatchEvent(sceneB.RootId, ElementNode.SimpleEventSlot, in clickKey1);
                _ = rtA.StepIfDirty();
                _ = rtB.StepIfDirty();
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 15; i++)
            {
                _ = sceneA.DispatchEvent(sceneA.RootId, ElementNode.SimpleEventSlot, in clickKey1);
                _ = sceneB.DispatchEvent(sceneB.RootId, ElementNode.SimpleEventSlot, in clickKey1);
                _ = rtA.StepIfDirty();
                _ = rtB.StepIfDirty();
            }

            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        // 3. LaneDShowcasePage: lazy secondary probe allocation (false on Frame 1), 0 B warmed GC, and OnUnmount() disposal.
        {
            var page = new LaneDShowcasePage();
            var scene = new ComponentScene<LaneDShowcasePage>(page);
            using var arena = new FrameArena();
            var loop = new FrameLoopController(scene, arena, new CountingNoOpRenderer(), ViewportMetrics.FromLogical(960f, 620f, 1f));

            Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
            // Lazy probe MUST NOT be allocated on startup/initial render (--tab=d --smoke-check idle RSS invariant).
            Assert.False(page.HasAllocatedProbe);
            Assert.Equal(scene.RootId, page.LastPageOwner);
            Assert.Equal(scene.RootId, page.LastFragmentOwner);
            Assert.Equal(scene.RootId, page.LastFragmentOwnerAfterAdapter);
            Assert.NotEqual(scene.RootId, page.LastCardOwnerBeforeFragment);
            Assert.Equal(page.LastCardOwnerBeforeFragment, page.LastCardOwnerAfterFragment);
            Assert.True(page.LastAdapterOwner.IsValid);
            Assert.NotEqual(scene.RootId, page.LastAdapterOwner);
            Assert.NotEqual(page.LastCardOwnerBeforeFragment, page.LastAdapterOwner);

            var clickFragBefore = new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.FragBeforeResolvedKey);
            var clickFragAfter = new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.FragAfterResolvedKey);
            var clickCanvas = new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.CanvasTileKey);
            var clickProbe = new UiEvent(UiEventKind.Click, stableKey: LaneDShowcasePage.ProbeButtonKey);

            // First probe click lazily allocates & runs the secondary host probe.
            Assert.True(scene.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, in clickProbe));
            Assert.True(page.HasAllocatedProbe);
            Assert.Equal(1, page.ProbeRunCount);
            Assert.True(page.LastProbeRootOwner.IsValid);
            Assert.True(page.LastProbeNodeCount > 0u);
            Assert.Equal(1, page.LastProbeClicks);
            _ = loop.StepIfDirty();

            // Warm up steady-state controls (fragment buttons, canvas tile, and warmed reused probe).
            for (int i = 0; i < 6; i++)
            {
                Assert.True(scene.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, in clickFragBefore));
                Assert.True(scene.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, in clickFragAfter));
                Assert.True(scene.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, in clickCanvas));
                Assert.True(scene.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, in clickProbe));
                _ = loop.StepIfDirty();
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 15; i++)
            {
                Assert.True(scene.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, in clickFragBefore));
                Assert.True(scene.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, in clickFragAfter));
                Assert.True(scene.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, in clickCanvas));
                Assert.True(scene.DispatchEvent(scene.RootId, ElementNode.SimpleEventSlot, in clickProbe));
                _ = loop.StepIfDirty();
            }

            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.Equal(21, page.FragBeforeClicks);
            Assert.Equal(21, page.FragAfterClicks);
            Assert.Equal(21, page.CanvasClicks);
            Assert.Equal(22, page.ProbeRunCount);

            // Unmount MUST deterministically dispose the secondary FrameArena.
            scene.UnmountScene();
            Assert.False(page.HasAllocatedProbe);
        }
    }

    // D8a-MF8: Roslyn static audit across src/Ravia.Host*, src/Ravia.Gpu/ enforcing 0 direct RaviaComponent.Render(
    // calls (allowlisting strictly the 3 legitimate IRaviaScene.Render calls) and 0 Microsoft.Maui.Controls references.
    [Fact]
    public void D8a_MF8_RoslynStaticAudit_ZeroDirectComponentRenderBypassAndZeroMauiControlsReferences()
    {
        string repoRoot = LocateRepoRoot();
        string[] auditedDirectories =
        [
            Path.Combine(repoRoot, "src", "Ravia.Host"),
            Path.Combine(repoRoot, "src", "Ravia.Host.iOS"),
            Path.Combine(repoRoot, "src", "Ravia.Host.Android"),
            Path.Combine(repoRoot, "src", "Ravia.Host.Android.Core"),
            Path.Combine(repoRoot, "src", "Ravia.Video.Android"),
            Path.Combine(repoRoot, "src", "Ravia.Gpu"),
        ];

        var allowlistedSceneRenders = new HashSet<string>(StringComparer.Ordinal)
        {
            "src/Ravia.Host/FrameLoopController.cs:_scene.Render(ref builder, _metrics)",
            "src/Ravia.Host/FrameLoopController.Settle.cs:_scene.Render(ref settleBuilder, _metrics)",
            "src/Ravia.Host/RaviaApp.cs:scene.Render(ref builder, metrics)",
        };

        var observedAllowed = new HashSet<string>(StringComparer.Ordinal);
        var unexpectedRenderCalls = new List<string>();
        var mauiControlsHits = new List<string>();

        foreach (string dir in auditedDirectories)
        {
            Assert.True(Directory.Exists(dir), $"Expected audited directory to exist: {dir}");

            // Parse every .csproj via XML to ensure zero PackageReference/ProjectReference/Reference/UseMaui for Microsoft.Maui.Controls.
            foreach (string csproj in Directory.EnumerateFiles(dir, "*.csproj", SearchOption.AllDirectories))
            {
                if (IsBuildArtifactPath(csproj))
                {
                    continue;
                }

                string relCsproj = NormalizeRelativePath(repoRoot, csproj);
                XDocument doc = XDocument.Load(csproj);
                foreach (XElement el in doc.Descendants())
                {
                    string localName = el.Name.LocalName;
                    if (localName is "PackageReference" or "ProjectReference" or "Reference" or "FrameworkReference")
                    {
                        string? include = el.Attribute("Include")?.Value ?? el.Attribute("Update")?.Value;
                        if (include is not null && include.Contains("Microsoft.Maui.Controls", StringComparison.OrdinalIgnoreCase))
                        {
                            mauiControlsHits.Add($"{relCsproj}:{localName}({include})");
                        }
                    }
                    else if (string.Equals(localName, "UseMaui", StringComparison.OrdinalIgnoreCase) &&
                             string.Equals(el.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase))
                    {
                        mauiControlsHits.Add($"{relCsproj}:<UseMaui>true</UseMaui>");
                    }
                }
            }

            // Roslyn syntax inspection on every .cs source file across all relevant preprocessor symbol sets.
            string[][] symbolSets =
            [
                [],
                ["DEBUG"],
                ["IOS"],
                ["IOS", "RAVIA_BRIDGE_MAUI_ESSENTIALS"],
                ["ANDROID"],
                ["ANDROID", "RAVIA_BRIDGE_MAUI_ESSENTIALS"],
            ];

            var seenMauiHits = new HashSet<string>(StringComparer.Ordinal);
            var seenUnexpectedCalls = new HashSet<string>(StringComparer.Ordinal);

            foreach (string csFile in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                if (IsBuildArtifactPath(csFile))
                {
                    continue;
                }

                string relativePath = NormalizeRelativePath(repoRoot, csFile);
                string source = File.ReadAllText(csFile);

                for (int s = 0; s < symbolSets.Length; s++)
                {
                    CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithPreprocessorSymbols(symbolSets[s]);
                    SyntaxTree tree = CSharpSyntaxTree.ParseText(source, parseOptions, path: csFile);
                    SyntaxNode root = tree.GetRoot();

                    foreach (UsingDirectiveSyntax usingDir in root.DescendantNodes().OfType<UsingDirectiveSyntax>())
                    {
                        string name = usingDir.NamespaceOrType?.ToString() ?? string.Empty;
                        if (name.Contains("Microsoft.Maui.Controls", StringComparison.Ordinal))
                        {
                            string hit = $"{relativePath}:using {name}";
                            if (seenMauiHits.Add(hit))
                            {
                                mauiControlsHits.Add(hit);
                            }
                        }
                    }

                    foreach (QualifiedNameSyntax qName in root.DescendantNodes().OfType<QualifiedNameSyntax>())
                    {
                        if (qName.ToString().Contains("Microsoft.Maui.Controls", StringComparison.Ordinal))
                        {
                            string hit = $"{relativePath}:{qName}";
                            if (seenMauiHits.Add(hit))
                            {
                                mauiControlsHits.Add(hit);
                            }
                        }
                    }

                    foreach (MemberAccessExpressionSyntax memberAccess in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
                    {
                        if (memberAccess.ToString().Contains("Microsoft.Maui.Controls", StringComparison.Ordinal))
                        {
                            string hit = $"{relativePath}:{memberAccess}";
                            if (seenMauiHits.Add(hit))
                            {
                                mauiControlsHits.Add(hit);
                            }
                        }
                    }

                    foreach (AliasQualifiedNameSyntax aliasQualified in root.DescendantNodes().OfType<AliasQualifiedNameSyntax>())
                    {
                        if (aliasQualified.ToString().Contains("Microsoft.Maui.Controls", StringComparison.Ordinal))
                        {
                            string hit = $"{relativePath}:{aliasQualified}";
                            if (seenMauiHits.Add(hit))
                            {
                                mauiControlsHits.Add(hit);
                            }
                        }
                    }

                    foreach (InvocationExpressionSyntax invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
                    {
                        string? methodName = invocation.Expression switch
                        {
                            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                            IdentifierNameSyntax id => id.Identifier.ValueText,
                            _ => null,
                        };

                        if (!string.Equals(methodName, "Render", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        string normalizedCall = $"{relativePath}:{invocation.ToString().Trim()}";
                        if (allowlistedSceneRenders.Contains(normalizedCall))
                        {
                            _ = observedAllowed.Add(normalizedCall);
                        }
                        else
                        {
                            FileLinePositionSpan span = invocation.GetLocation().GetLineSpan();
                            int line = span.StartLinePosition.Line + 1;
                            string hit = $"{relativePath}:{line} -> {invocation.ToString().Trim()}";
                            if (seenUnexpectedCalls.Add(hit))
                            {
                                unexpectedRenderCalls.Add(hit);
                            }
                        }
                    }
                }
            }
        }

        Assert.Empty(mauiControlsHits);
        Assert.Empty(unexpectedRenderCalls);
        Assert.Equal(allowlistedSceneRenders.Count, observedAllowed.Count);
    }

    private static void VerifyOffscreenOwnershipAndRecovery(
        RaviaOffscreenRenderer offscreen,
        IsolatedWindowComponent liveComp,
        ComponentScene<IsolatedWindowComponent> liveScene,
        FrameLoopController liveLoop)
    {
        byte[] rgba = new byte[offscreen.RequiredRgba8ByteLength];

        // 1. RenderComponentToRgba8 succeeds with OwnerId, Button, GetInteraction, Canvas, and RenderFragment; unmounts after render.
        var comp = new IsolatedWindowComponent();
        RaviaRenderStats stats = offscreen.RenderComponentToRgba8(comp, rgba);
        Assert.True(stats.DrawCalls > 0u);
        Assert.True(comp.ObservedOwner.IsValid);
        Assert.Equal(comp.ObservedOwner, comp.ObservedFragmentOwner);
        Assert.Equal(1, comp.UnmountCount);
        Assert.Contains(rgba, static b => b != 0);

        // 2. Ownerless RenderToRgba8 fails fast with InvalidOperationException BEFORE writing nodes on Button, GetInteraction, and Canvas.
        uint nodesAfterThrow = uint.MaxValue;
        _ = Assert.Throws<InvalidOperationException>(() => offscreen.RenderToRgba8((ref FrameBuilder b) =>
        {
            try
            {
                _ = b.Button("Ownerless"u8, key: 1u);
            }
            finally
            {
                nodesAfterThrow = b.NodeCount;
            }
        }, rgba));
        Assert.Equal(0u, nodesAfterThrow);

        nodesAfterThrow = uint.MaxValue;
        _ = Assert.Throws<InvalidOperationException>(() => offscreen.RenderToRgba8((ref FrameBuilder b) =>
        {
            try
            {
                _ = b.GetInteraction(1u);
            }
            finally
            {
                nodesAfterThrow = b.NodeCount;
            }
        }, rgba));
        Assert.Equal(0u, nodesAfterThrow);

        nodesAfterThrow = uint.MaxValue;
        _ = Assert.Throws<InvalidOperationException>(() => offscreen.RenderToRgba8((ref FrameBuilder b) =>
        {
            try
            {
                Style cs = Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(20f) };
                using CanvasScope scope = b.Canvas(in cs, InteractionMode.Click, key: 1u);
            }
            finally
            {
                nodesAfterThrow = b.NodeCount;
            }
        }, rgba));
        Assert.Equal(0u, nodesAfterThrow);

        // 3. Leaked CanvasScope exception inside RenderComponentToRgba8 propagates cleanly, and BOTH offscreen & live ComponentScene recover.
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => offscreen.RenderComponentToRgba8(new LeakingCanvasThrowComponent(), rgba));
        Assert.Equal("Offscreen leaked CanvasScope sentinel", ex.Message);

        var recoveryComp = new IsolatedWindowComponent();
        RaviaRenderStats recoveryStats = offscreen.RenderComponentToRgba8(recoveryComp, rgba);
        Assert.True(recoveryStats.DrawCalls > 0u);
        Assert.True(recoveryComp.ObservedOwner.IsValid);
        Assert.Equal(1, recoveryComp.UnmountCount);

        liveComp.TriggerRender();
        Assert.Equal(FrameStepKind.FullRender, liveLoop.StepIfDirty().Kind);
        Assert.Equal(liveScene.RootId, liveComp.ObservedOwner);
    }

    private static bool IsBuildArtifactPath(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
        path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeRelativePath(string root, string fullPath) =>
        Path.GetRelativePath(root, fullPath).Replace('\\', '/');

    private static string LocateRepoRoot([CallerFilePath] string callerPath = "")
    {
        string? dir = Path.GetDirectoryName(callerPath);
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "RaviaUi.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new DirectoryNotFoundException("Could not locate RaviaUi repository root from caller file path.");
    }

    private static nint ObjcGetClass(ReadOnlySpan<byte> nulTerminatedAscii)
    {
        fixed (byte* p = nulTerminatedAscii)
        {
            return ObjcGetClassRaw(p);
        }
    }

    private static nint SelRegisterName(ReadOnlySpan<byte> nulTerminatedAscii)
    {
        fixed (byte* p = nulTerminatedAscii)
        {
            return SelRegisterNameRaw(p);
        }
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_autoreleasePoolPush")]
    private static partial nint ObjcAutoreleasePoolPush();

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_autoreleasePoolPop")]
    private static partial void ObjcAutoreleasePoolPop(nint pool);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")]
    private static partial nint ObjcGetClassRaw(byte* name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static partial nint SelRegisterNameRaw(byte* name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial nint ObjcMsgSend(nint receiver, nint selector);
}
