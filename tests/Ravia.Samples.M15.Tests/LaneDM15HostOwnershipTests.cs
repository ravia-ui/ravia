using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Samples.M15.LaneD;
using Xunit;

namespace Ravia.Samples.M15.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed unsafe class LaneDM15HostOwnershipTests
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
        public ComponentId ObservedOwner { get; private set; }
        public ComponentId ObservedFragmentOwner { get; private set; }
        public InteractionState ObservedKey1State { get; private set; }
        public InteractionState ObservedCanvasState { get; private set; }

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
    }

    private sealed class TrackingServiceProvider(Action? onDispose = null) : IServiceProvider, IDisposable
    {
        public object? GetService(Type serviceType) => null;

        public void Dispose() => onDispose?.Invoke();
    }

    private sealed class CountingNoOpRenderer : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            FramePacket packet = arena.BuildPacket();
            if (packet.LayoutBoxesOut != null && packet.NodeCount > 0)
            {
                new Span<LayoutBox>(packet.LayoutBoxesOut, (int)packet.NodeCount).Clear();
            }

            return default;
        }

        public RaviaRenderStats RedrawCached() => default;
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
}
