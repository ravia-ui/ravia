using Ravia.Controls;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Navigation;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class M4b3ZeroGcTests
{
    private sealed class NativeLayoutRenderer(RaviaGpuContext ctx) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RedrawCached() => default;

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return new RaviaRenderStats(1u, arena.NodeCount, 0u, 0u);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return true;
        }
    }

    private sealed class ZeroGcGuardedPage(bool dirty) : RaviaComponent, ICanDeactivate
    {
        public const uint RowKey = 0x5A47_0001u;
        public const uint InputKey = 0x5A47_0002u;

        public bool IsDirty { get; set; } = dirty;
        public int ContextMenuHits { get; private set; }
        public string InputValue { get; set; } = "123456";

        public bool CanDeactivateNow => !IsDirty;

        public ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(!IsDirty);

        public override bool AcceptsContextMenu(int slotId) => slotId == 1;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                GapRow = 8f,
                Padding = new Edges(12f, 12f, 12f, 12f),
            };
            _ = b.OpenBox(in root);

            Style row = Style.Default with { Width = Dimension.Px(260f), Height = Dimension.Px(44f) };
            _ = b.Box(in row, selfId.Value, RowKey, InteractionFlags.None, 1);

            Style input = Style.Default with
            {
                Width = Dimension.Px(260f),
                Height = Dimension.Px(40f),
                FontSize = 14f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.TextInput(
                in input,
                value: InputValue,
                hasControlledValue: true,
                placeholderUtf8: "OTP"u8,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: InputKey,
                eventSlotId: 2,
                autofill: AutofillContentType.OneTimeCode);

            b.CloseBox();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.ContextMenu)
            {
                ContextMenuHits++;
            }
        }
    }

    private sealed class ZeroGcM4b3ShellScene(ShellNavigationController shell) : RaviaComponent
    {
        private static readonly AdaptiveDestination[] s_destinations =
        [
            new("a", "Explore", RaviaIcon.Home),
            new("b", "Spots", RaviaIcon.MapPin),
        ];

        private static readonly RenderFragmentDelegate s_body = static (owner, ref b, ownerId, _) =>
            ((ZeroGcM4b3ShellScene)owner).RenderShellNav(ref b, ownerId);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, 1u, 0u, out AdaptiveScaffold? scaffold, out ComponentId sid))
            {
                scaffold = new AdaptiveScaffold();
                sid = b.MountChild(selfId, 1u, 0u, scaffold);
            }

            scaffold.Destinations = s_destinations;
            scaffold.ShellController = shell;
            scaffold.Body = new RenderFragment(this, selfId, s_body);
            b.RenderChild(scaffold, sid, paramsChanged: false, forceRender: true);
        }

        private void RenderShellNav(scoped ref FrameBuilder b, ComponentId selfId)
        {
            if (!b.TryGetChild(selfId, 2u, 0u, out ShellNavHost? host, out ComponentId hid))
            {
                host = new ShellNavHost();
                hid = b.MountChild(selfId, 2u, 0u, host);
            }

            host.Controller = shell;
            host.PlatformStyle = NavigationPlatformStyle.Cupertino;
            b.RenderChild(host, hid, paramsChanged: false, forceRender: true);
        }
    }

    [Fact]
    public void M4b3_ZeroGc_SteadyState_HotPaths()
    {
        ZeroGcGuardedPage? homeRoot = null;
        ZeroGcGuardedPage? homeChild = null;
        ZeroGcGuardedPage? spotsRoot = null;

        var routes = new RouteRegistry()
            .Map("/", _ => homeRoot = new ZeroGcGuardedPage(dirty: false), new RouteOptions(BranchId: "a"))
            .Map("/child", _ => homeChild = new ZeroGcGuardedPage(dirty: true), new RouteOptions(ParentPath: "/", BranchId: "a"))
            .Map("/spots", _ => spotsRoot = new ZeroGcGuardedPage(dirty: false), new RouteOptions(BranchId: "b"));

        using var shell = new ShellNavigationController(
            routes,
            [
                new ShellBranch("a", "/"),
                new ShellBranch("b", "/spots"),
            ]);

        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        var root = new ZeroGcM4b3ShellScene(shell);
        var scene = new ComponentScene<ZeroGcM4b3ShellScene>(root);
        var controller = new FrameLoopController(scene, arena, new NativeLayoutRenderer(ctx), ViewportMetrics.FromLogical(1024f, 768f, 1f));
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var coordinator = new NativeTextInputOverlayCoordinator(controller, overlayHost);

        // Warm up initial mounts, route push/pop, mobile overlay focus, and JIT.
        _ = controller.StepIfDirty();
        shell.ActiveController.Push("/child", NavTransitionKind.None);
        _ = controller.StepIfDirty();
        Assert.NotNull(homeRoot);
        Assert.NotNull(homeChild);
        Assert.NotNull(spotsRoot);

        // Focus TextInput on /child so coordinator has an active AutofillContentType.OneTimeCode spec.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 320f, 80f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 320f, 80f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        coordinator.Sync();

        // Warm up secondary pointer hit & miss, CanBeginEdgePan, TrySelectBranchSync, and clean Back fast path.
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 320f, 32f, PointerButton.Secondary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 320f, 32f, PointerButton.Secondary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 950f, 700f, PointerButton.Secondary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 950f, 700f, PointerButton.Secondary));
        // AdaptiveScaffold Expanded sidebar is 248 pt wide, so ShellNavHost leading edge zone is [248..268].
        Assert.Null(scene.Host.TryFindEdgePanHandler(256f, 200f));

        // Warm up clean branch switch via BOTH TrySelectBranchSync and actual AdaptiveScaffold sidebar clicks.
        homeChild.IsDirty = false;
        Assert.NotNull(scene.Host.TryFindEdgePanHandler(256f, 200f));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 100f, 70f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 100f, 70f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Equal(1, shell.SelectedBranchIndex);
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 100f, 28f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 100f, 28f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        Assert.Equal(0, shell.SelectedBranchIndex);

        // Warm up clean HandleBack() sync fast path (popping /child then re-pushing for the steady-state measurement).
        Assert.True(scene.Host.TryHandleBack());
        _ = controller.StepIfDirty();
        shell.ActiveController.Push("/child", NavTransitionKind.None);
        _ = controller.StepIfDirty();
        homeChild!.IsDirty = true;

        // 1. Steady-state ShellNavHost render + dirty CanBeginEdgePan + secondary pointer dispatch & miss + mobile coordinator Sync -> 0 B GC!
        long beforeHotLoop = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 15; i++)
        {
            scene.Host.MarkComponentDirty(scene.RootId);
            _ = controller.StepIfDirty();
            IEdgePanHandler? swipeHandler = scene.Host.TryFindEdgePanHandler(256f, 200f);
            if (swipeHandler is not null)
            {
                throw new InvalidOperationException("Dirty route must block swipe-back.");
            }

            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 320f, 32f, PointerButton.Secondary));
            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 320f, 32f, PointerButton.Secondary));
            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 950f, 700f, PointerButton.Secondary));
            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 950f, 700f, PointerButton.Secondary));
            coordinator.Sync();
        }

        long hotLoopDelta = GC.GetAllocatedBytesForCurrentThread() - beforeHotLoop;
        Assert.Equal(0L, hotLoopDelta);
        Assert.True(homeChild.ContextMenuHits >= 15);

        // 2. Clean <AdaptiveScaffold ShellController> tab switch (click -> DispatchEvent -> TrySelectBranchSync) -> 0 B GC!
        homeChild.IsDirty = false;
        long beforeSwitch = GC.GetAllocatedBytesForCurrentThread();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 100f, 70f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 100f, 70f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 100f, 28f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 100f, 28f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        long switchDelta = GC.GetAllocatedBytesForCurrentThread() - beforeSwitch;

        Assert.Equal(0, shell.SelectedBranchIndex);
        Assert.Equal(0L, switchDelta);

        // 3. Clean HandleBack() sync fast path -> 0 B GC!
        long beforeBack = GC.GetAllocatedBytesForCurrentThread();
        bool handledBack = scene.Host.TryHandleBack();
        long backDelta = GC.GetAllocatedBytesForCurrentThread() - beforeBack;

        Assert.True(handledBack);
        Assert.Equal(0L, backDelta);
    }
}
