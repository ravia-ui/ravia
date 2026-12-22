using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class ZeroGcAllocationGateTests
{
    [Fact]
    public void SteadyState_1000Frames_AllocatesZeroGcBytes()
    {
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();

        // Two warmup frames to settle JIT, static caches, and native scratch buffers.
        for (int i = 0; i < 2; i++)
        {
            Render20NodeFrame(arena, context, i, 2.0f);
        }

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 1000; frame++)
        {
            Render20NodeFrame(arena, context, frame, 2.0f);
        }

        long allocatedDelta = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Assert.Equal(0L, allocatedDelta);
        Assert.Equal(21u, arena.NodeCount);
        Assert.Equal(21, arena.ActiveLayoutBoxes.Length);
    }

    [Fact]
    public void FrameLoopController_ResizeKeyDownAndStep_200Iterations_AllocatesZeroGcBytes()
    {
        using var arena = new FrameArena();
        var scene = new ZeroGcScene();
        var renderer = new ZeroGcRenderer();
        var metricsA = ViewportMetrics.FromLogical(960f, 620f, 2.0f);
        var metricsB = ViewportMetrics.FromLogical(1040f, 680f, 2.0f);
        var controller = new FrameLoopController(scene, arena, renderer, metricsA);

        // Warmup initial render, theme swap, resize, and idle step.
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.T);
        _ = controller.StepIfDirty();
        _ = controller.HandleResize(metricsB);
        _ = controller.HandleResize(metricsA);

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            _ = controller.HandleResize((i & 1) == 0 ? metricsB : metricsA);
            _ = controller.HandleKeyDown(KeyCode.T);
            _ = controller.StepIfDirty();
            _ = controller.StepIfDirty(); // Idle
        }

        long allocatedDelta = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Assert.Equal(0L, allocatedDelta);
        Assert.Equal(203, controller.FullRenderCount);
        Assert.Equal(201, controller.CachedRedrawCount);
    }

    [Fact]
    public void HeadlessGpuSubmission_SteadyStateFramesAndThemeSwaps_AllocateZeroGcBytes()
    {
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(240, 140);
        ThemePalette dark = ThemePalettes.Dark;
        ThemePalette light = ThemePalettes.Light;

        // Warmup GPU submission & glyph atlas upload.
        for (int i = 0; i < 2; i++)
        {
            Render20NodeFrame(arena, context, i, 1.0f);
            _ = headless.RenderFrame(context, arena, in dark);
            _ = headless.SetThemeAndRedraw(in light);
        }

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 12; frame++)
        {
            Render20NodeFrame(arena, context, frame, 1.0f);
            _ = headless.RenderFrame(context, arena, in dark);
            _ = headless.SetThemeAndRedraw(in light);
        }

        long allocatedDelta = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Assert.Equal(0L, allocatedDelta);
    }

    [Fact]
    public void ReactiveFrameHitTestFocusMemoizationAndSpring_AllocateZeroGcBytes()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var root = new ReactiveZeroGcRoot();
        var scene = new ComponentScene<ReactiveZeroGcRoot>(root);
        var renderer = new LayoutZeroGcRenderer(gpu);
        var metrics = ViewportMetrics.FromLogical(640f, 320f, 1f);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);

        // Warmup initial mounts, memoization slices, interaction paths, and spring pool.
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 40f, 30f));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 40f, 30f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 40f, 30f, PointerButton.Primary));
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.Tab, KeyModifiers.None);
        _ = controller.StepIfDirty();
        _ = controller.HandleKeyDown(KeyCode.Tab, KeyModifiers.Shift);
        _ = controller.StepIfDirty();
        _ = controller.TickAnimations(1f / 120f);
        _ = controller.StepIfDirty();

        long memoHitsBefore = scene.Host.MemoizedSubtreeHitCount;
        int cleanRendersBefore = root.CleanChild!.RenderCalls;

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            float px = (i & 1) == 0 ? 40f : 350f;
            _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, px, 30f));
            if ((i % 4) == 0)
            {
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 40f, 30f, PointerButton.Primary));
                _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, 40f, 30f, PointerButton.Primary));
            }

            _ = controller.HandleKeyDown(KeyCode.Tab, (i & 1) == 0 ? KeyModifiers.None : KeyModifiers.Shift);
            _ = controller.TickAnimations(1f / 120f);
            _ = controller.StepIfDirty();
        }

        long allocatedDelta = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Assert.Equal(0L, allocatedDelta);
        Assert.True(scene.Host.MemoizedSubtreeHitCount > memoHitsBefore);
        Assert.Equal(cleanRendersBefore, root.CleanChild.RenderCalls);
    }

    [Fact]
    public void M2aControls_ScrollVirtualizeTextInputAndOverlay_AllocateZeroGcBytes()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var clipboard = new InMemoryClipboard();
        var root = new M2aZeroGcRoot();
        var scene = new ComponentScene<M2aZeroGcRoot>(root);
        scene.AttachPlatformServices(gpu, clipboard);
        var renderer = new LayoutZeroGcRenderer(gpu);
        var metrics = ViewportMetrics.FromLogical(640f, 360f, 1f);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);

        // Warmup initial mounts, Fenwick buffers, TextInput UTF-8 buffer, and overlay traversal.
        _ = controller.StepIfDirty();
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, scene.RootId.Value, 10u, out HitTestMatch inputMatch));
        LayoutBox inputBox = arena.ActiveLayoutBoxes[(int)inputMatch.NodeIndex];
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, inputBox.X + 8f, inputBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, inputBox.X + 8f, inputBox.Y + 10f, PointerButton.Primary));
        _ = controller.HandleTextInput("warm"u8);
        _ = controller.StepIfDirty();
        scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 20u, 0f, 400f, scene.Host);
        _ = controller.StepIfDirty();

        // Warmup overlay hover/hit-test & keystroke/backspace loop.
        _ = controller.HandleTextInput("a"u8);
        _ = controller.HandleKeyDown(KeyCode.Backspace);
        _ = controller.StepIfDirty();

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            // Scroll + 10k-row Virtualize window shift
            float offset = 400f + ((i & 7) * 40f);
            scene.Host.ScrollStates.SetScrollOffset(scene.RootId, 20u, 0f, offset, scene.Host);

            // Uncontrolled TextInput UTF-8 keystroke + backspace + zero-GC TryGetInputUtf8 read
            _ = controller.HandleTextInput("x"u8);
            _ = root.TryReadInputLength(out _);
            _ = controller.HandleKeyDown(KeyCode.Backspace);

            // Overlay pointer hit-test + full layout/render step
            _ = HitTester.HitTest(arena, 260f, 80f, InteractionFlags.Clickable);
            _ = controller.StepIfDirty();
        }

        long allocatedDelta = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Assert.Equal(0L, allocatedDelta);
        Assert.True(arena.HasOverlays);
    }

    private sealed class M2aZeroGcRoot : RaviaComponent
    {
        private readonly int[] _rows = Enumerable.Range(0, 10_000).ToArray();

        public bool TryReadInputLength(out int byteLength)
        {
            if (TryGetInputUtf8(10u, out ReadOnlySpan<byte> utf8))
            {
                byteLength = utf8.Length;
                return true;
            }

            byteLength = 0;
            return false;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            b.OpenCol(Style.Default with { Width = Dimension.Px(640f), Height = Dimension.Px(360f), Padding = Edges.All(8f), GapRow = 8f }, selfId.Value, 1u);

            b.OpenRow(Style.Default with { Width = Dimension.Percent(100f), GapColumn = 8f }, selfId.Value, 2u);
            b.TextInput(
                Style.Default with { Width = Dimension.Px(220f), Height = Dimension.Px(32f), Padding = Edges.All(6f) },
                value: null,
                hasControlledValue: false,
                placeholderUtf8: "Filter"u8,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 10u,
                eventSlotId: 1);

            b.OpenButton(FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(100f), Height = Dimension.Px(32f) }, selfId.Value, 30u);
            b.Text(Style.Default, "Menu"u8, selfId.Value, 31u);
            b.OpenOverlay(
                Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(48f), Background = ColorToken.FromTheme(ThemeColorId.SurfaceElevated) },
                OverlayPlacement.BottomStart,
                offsetPx: 4,
                dismissOnOutsideClick: true,
                trapFocus: false,
                occludesPointer: true,
                componentId: selfId.Value,
                stableKey: 32u);
            b.Text(Style.Default, "Popover"u8, selfId.Value, 33u);
            b.CloseOverlay();
            b.CloseButton();
            b.CloseRow();

            b.OpenScrollView(Style.Default with { Width = Dimension.Percent(100f), FlexGrow = 1f, GapRow = 4f }, ScrollDirection.Vertical, true, selfId.Value, 20u);
            VirtualizeWindow vw = b.BeginVirtualize(selfId.Value, 21u, _rows.Length, estimatedItemSize: 40f, overscan: 2);
            for (int i = vw.StartIndex; i < vw.EndIndex; i++)
            {
                b.BeginVirtualizeItem(vw.SlotIndex, i);
                b.OpenRow(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Px(40f) }, selfId.Value, 1000u + (uint)i);
                b.Text(Style.Default, $"Row {_rows[i]}", selfId.Value, 20_000u + (uint)i);
                b.CloseRow();
                b.EndVirtualizeItem();
            }

            b.EndVirtualize(in vw);
            b.CloseScrollView();

            b.CloseCol();
        }
    }

    private sealed class LayoutZeroGcRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _gpu;

        public LayoutZeroGcRenderer(RaviaGpuContext gpu) => _gpu = gpu;

        public void Resize(uint physicalWidth, uint physicalHeight) { _ = physicalWidth; _ = physicalHeight; }
        public void SetTheme(in ThemePalette palette) => _ = palette;

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            _gpu.ComputeLayout(arena);
            return new RaviaRenderStats(1, arena.NodeCount, 1, 64);
        }

        public RaviaRenderStats RedrawCached() => new(1, 2, 1, 64);
    }

    private sealed class ReactiveZeroGcRoot : RaviaComponent
    {
        private int _clicks;
        public CleanZeroGcChild? CleanChild { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            float springVal = UseSpring(ref b, 1u, (_clicks & 1) == 0 ? 20f : 100f, SpringConfig.Snappy, out bool animating);
            b.OpenCol(Style.Default with { Width = Dimension.Px(640f), Height = Dimension.Px(320f), GapRow = 8f }, selfId.Value, 1u);

            b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with
                {
                    Width = Dimension.Px(120f),
                    Height = Dimension.Px(40f),
                    Flags = animating ? StyleFlags.ActiveMotionNoSnap : StyleFlags.None,
                },
                selfId.Value,
                10u,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
                eventSlotId: 1);
            b.Text(Style.Default, $"Clicks:{_clicks} S:{springVal:F1}", selfId.Value, 11u);
            b.CloseButton();

            if (!b.TryGetChild(selfId, 1u, 0u, out CleanZeroGcChild? child, out ComponentId childId))
            {
                child = new CleanZeroGcChild();
                childId = b.MountChild(selfId, 1u, 0u, child);
            }

            CleanChild = child;
            b.RenderChild(child, childId, paramsChanged: false);

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                _clicks++;
                StateHasChanged();
            }
        }
    }

    private sealed class CleanZeroGcChild : RaviaComponent
    {
        public int RenderCalls { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCalls++;
            b.OpenRow(Style.Default with { Height = Dimension.Px(30f) }, selfId.Value, 1u);
            b.Text(Style.Default, "Memoized Zero-GC Child"u8, selfId.Value, 2u);
            b.CloseRow();
        }
    }

    private sealed class ZeroGcScene : IRaviaScene
    {
        private bool _dark = true;
        private int _frame;

        public ThemePalette InitialPalette => ThemePalettes.Dark;

        public bool OnKeyDown(KeyCode key, ref SceneInvalidation invalidation)
        {
            if (key == KeyCode.T)
            {
                _dark = !_dark;
                invalidation.SwapThemePalette(_dark ? ThemePalettes.Dark : ThemePalettes.Light);
                return true;
            }

            return false;
        }

        public void Render(ref FrameBuilder b, ViewportMetrics viewport)
        {
            _frame++;
            b.OpenCol(Style.Default with
            {
                Width = Dimension.Px(viewport.LogicalWidth),
                Height = Dimension.Px(viewport.LogicalHeight),
            });
            b.Text(Style.Default, $"Frame #{_frame} ({viewport.LogicalWidth:F0}x{viewport.LogicalHeight:F0})");
            b.CloseCol();
        }
    }

    private sealed class ZeroGcRenderer : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight)
        {
            _ = physicalWidth;
            _ = physicalHeight;
        }

        public void SetTheme(in ThemePalette palette) => _ = palette;

        public RaviaRenderStats RenderFrame(FrameArena arena) =>
            new(1, arena.NodeCount, 1, 64);

        public RaviaRenderStats RedrawCached() => new(1, 2, 1, 64);
    }

    private static void Render20NodeFrame(FrameArena arena, RaviaGpuContext context, int frameIndex, float dpiScale)
    {
        FrameBuilder b = arena.BeginFrame(960f, 620f, dpiScale);

        b.OpenCol(Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(24f),
            GapRow = 20f,
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
        });

        b.OpenRow(Style.Default with { Width = Dimension.Percent(100f), AlignItems = AlignItems.Center });
        b.Text(Style.Default with { FontSize = 20f }, "Ravia UI · M0 Direct Metal Skeleton"u8);
        b.Box(Style.Default with { FlexGrow = 1f });
        b.Text(Style.Default with { FontSize = 13f }, $"Scale {dpiScale:F2}x · Frame #{frameIndex}");
        b.CloseRow();

        b.OpenRow(Style.Default with { Width = Dimension.Percent(100f), FlexGrow = 1f, GapColumn = 16f });
        for (int card = 0; card < 3; card++)
        {
            b.OpenCol(Style.Default with
            {
                FlexGrow = 1f,
                Padding = Edges.All(16f),
                GapRow = 8f,
                BorderRadius = Corners.All(12f),
                BorderWidth = 1f,
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
                ShadowOffsetY = 6f,
                ShadowBlur = 16f,
                ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
            });
            b.Text(Style.Default with { FontSize = 12f }, $"Metric #{card + 1}");
            b.Text(Style.Default with { FontSize = 24f }, $"{frameIndex * 10 + card} ms");
            b.Text(Style.Default with { FontSize = 12f }, "0 Bytes GC Allocation"u8);
            b.CloseCol();
        }

        b.CloseRow();

        b.OpenRow(Style.Default with { Width = Dimension.Percent(100f), GapColumn = 8f });
        b.Box(Style.Default with { Width = Dimension.Px(10f), Height = Dimension.Px(10f) });
        b.Text(Style.Default with { FontSize = 13f }, $"Viewport 960x620 · Frame {frameIndex}");
        b.CloseRow();

        b.CloseCol();

        RaviaStatus status = context.TryComputeLayout(arena);
        if (status != RaviaStatus.Ok)
        {
            throw new RaviaNativeException("ravia_layout_compute", status);
        }
    }

    private sealed class BridgeAndA11yZeroGcComponent : RaviaComponent
    {
        public int FrameCounter;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            uint colIdx = b.OpenCol(Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = Edges.All(12f),
                GapRow = 8f,
            }, selfId.Value, 1);
            b.SetAccessibilityLabel(colIdx, selfId.Value, 1, "Zero-GC Bridge Panel");

            uint inputIdx = b.TextInput(
                Style.Default with { Width = Dimension.Px(260f), Height = Dimension.Px(34f) },
                value: null,
                hasControlledValue: false,
                placeholderUtf8: "Enter secret..."u8,
                isPassword: false,
                isReadOnly: false,
                componentId: selfId.Value,
                stableKey: 2);
            b.SetAccessibilityLabel(inputIdx, selfId.Value, 2, "Secret Field");

            b.Image(
                Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(32f) },
                ImageSource.None,
                componentId: selfId.Value,
                stableKey: 3,
                altText: "Brand Emblem");

            uint btnIdx = b.OpenButton(
                FrameBuilder.ButtonDefaultStyle with { Width = Dimension.Px(120f), Height = Dimension.Px(32f) },
                selfId.Value,
                4);
            b.SetAccessibilityLabel(btnIdx, selfId.Value, 4, "Run Action");
            b.Text(Style.Default, $"Frame {FrameCounter}", selfId.Value, 5);
            b.CloseButton();

            b.CloseCol();
        }
    }

    private sealed class ZeroGcLayoutRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _gpu;
        public ZeroGcLayoutRenderer(RaviaGpuContext gpu) => _gpu = gpu;
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            _gpu.ComputeLayout(arena);
            return default;
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            _gpu.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RedrawCached() => default;
    }

    [Fact]
    public void ZeroGcAllocationGate_WithBridgePlaceholderAltAndAriaLabel_InactiveVoiceOver_AllocatesZeroBytes()
    {
        int lazyFactoryInvocations = 0;
        using var bridge = new RaviaBridgeServices(
            clipboard: new InMemoryClipboard(),
            fileDialogFactory: () => { lazyFactoryInvocations++; return new InMemoryFileDialog(); },
            secureStoreFactory: () => { lazyFactoryInvocations++; return new InMemorySecureStore(); });

        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var root = new BridgeAndA11yZeroGcComponent();
        var scene = new ComponentScene<BridgeAndA11yZeroGcComponent>(root);
        scene.AttachBridge(bridge);
        scene.AttachPlatformServices(gpu, clipboard: null);

        var controller = new FrameLoopController(
            scene,
            arena,
            new ZeroGcLayoutRenderer(gpu),
            ViewportMetrics.FromLogical(640f, 360f, 2f));

        // Warmup 3 frames to initialize reusable UTF-8 placeholder byte buffer & static caches.
        for (int i = 0; i < 3; i++)
        {
            root.FrameCounter = i;
            controller.MarkDirty();
            _ = controller.StepIfDirty();
        }

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 120; frame++)
        {
            root.FrameCounter = frame;
            controller.MarkDirty();
            _ = controller.StepIfDirty();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(0L, gcDelta);
        Assert.Equal(0, lazyFactoryInvocations);
    }

    [Fact]
    public void ZeroGcAllocationGate_MobileSafeAreaHapticsTouchAndOverlaySteadyState_AllocatesZeroBytes()
    {
        using var bridge = new InMemoryRaviaBridge();
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var root = new MobileZeroGcRoot();
        var scene = new ComponentScene<MobileZeroGcRoot>(root);
        scene.AttachBridge(bridge);
        scene.AttachPlatformServices(gpu, clipboard: null);

        var metrics = ViewportMetrics.FromLogical(
            390f,
            844f,
            3f,
            new SafeAreaInsets(Top: 59f, Bottom: 34f, KeyboardBottom: 280f));
        var controller = new FrameLoopController(scene, arena, new ZeroGcLayoutRenderer(gpu), metrics);
        using var overlayHost = new InMemoryTextInputOverlayHost();
        using var coordinator = new NativeTextInputOverlayCoordinator(controller, overlayHost);
        var touch = new TouchScrollGestureRecognizer(controller, coordinator);

        // Warmup: initial render, focus single pooled overlay once, warm up haptics + lifecycle + touch paths.
        _ = controller.StepIfDirty();
        var down = new PointerInputEvent(PointerEventKind.Down, 60f, 110f, PointerButton.Primary);
        var up = new PointerInputEvent(PointerEventKind.Up, 60f, 110f, PointerButton.Primary);
        _ = controller.HandlePointerEvent(in down);
        _ = controller.HandlePointerEvent(in up);
        _ = controller.StepIfDirty();
        _ = bridge.Haptics.Trigger(HapticFeedbackKind.Selection);
        controller.HandleLifecycleChanged(AppLifecycleState.Active);
        _ = touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 99, 10f, 10f, 1.0));

        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 120; frame++)
        {
            _ = bridge.Haptics.Trigger(HapticFeedbackKind.Selection);
            controller.HandleLifecycleChanged(AppLifecycleState.Active);
            _ = touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 99, 10f, 10f, 1.0 + (frame * 0.016)));
            controller.MarkDirty();
            _ = controller.StepIfDirty();
            coordinator.Sync();
        }

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(0L, gcDelta);
        Assert.Equal(1, overlayHost.AllocationCount);
    }

    [Fact]
    public void GpuViewport_SteadyState_FullRender_CachedRedraw_SetUniform_And_PointerMove_AllocatesZeroGcBytes()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(128, 128);
        using var vpManager = new GpuViewportManager(headless);

        var viewport = new ZeroGcShaderViewport();
        var root = new ZeroGcViewportRoot(viewport);
        var scene = new ComponentScene<ZeroGcViewportRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new HeadlessViewportZeroGcRenderer(gpuCtx, headless);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(128f, 128f, 1f));

        // Cold path warmup: compiles WGSL pipeline, allocates offscreen texture, primes JIT.
        _ = controller.StepIfDirty();
        var down = new PointerInputEvent(PointerEventKind.Down, 32f, 32f, PointerButton.Primary);
        var move = new PointerInputEvent(PointerEventKind.Move, 48f, 48f);
        var up = new PointerInputEvent(PointerEventKind.Up, 48f, 48f, PointerButton.Primary);
        _ = controller.HandlePointerEvent(in down);
        _ = controller.HandlePointerEvent(in move);
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(in up);
        controller.MarkDirty();
        _ = controller.StepIfDirty();

        // Establish pointer capture and warm up the CachedViewportRedraw fast path (JIT + P/Invoke stub)
        // before entering the 60-frame steady-state drag loop.
        _ = controller.HandlePointerEvent(in down);
        _ = controller.StepIfDirty();
        _ = controller.HandlePointerEvent(in move);
        Assert.Equal(FrameStepKind.CachedViewportRedraw, controller.StepIfDirty().Kind);

        int cachedCount = 0;
        int fullCount = 0;
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++)
        {
            // 1. Captured PointerMove -> RequestRedraw() -> CachedViewportRedraw (0 relayouts, 0 B GC).
            var dragMove = new PointerInputEvent(PointerEventKind.Move, 32f + (i % 40), 48f);
            _ = controller.HandlePointerEvent(in dragMove);
            FrameStepResult cached = controller.StepIfDirty();
            if (cached.Kind == FrameStepKind.CachedViewportRedraw)
            {
                cachedCount++;
            }

            // 2. FullRender with active <GpuViewport> + SetUniform<T> (0 B GC).
            controller.MarkDirty();
            viewport.RequestRedraw();
            FrameStepResult full = controller.StepIfDirty();
            if (full.Kind == FrameStepKind.FullRender)
            {
                fullCount++;
            }
        }

        _ = controller.HandlePointerEvent(in up);

        long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcBefore;
        Assert.Equal(0L, gcDelta);
        Assert.Equal(60, cachedCount);
        Assert.Equal(60, fullCount);
        Assert.True(root.PointerMoveCount >= 60);
    }

    private sealed class HeadlessViewportZeroGcRenderer(RaviaGpuContext ctx, RaviaHeadlessRenderer headless) : IFrameRenderer
    {
        private ThemePalette _palette = ThemePalettes.Dark;

        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) => _palette = palette;
        public bool ComputeLayoutOnly(FrameArena arena) { ctx.ComputeLayout(arena); return true; }
        public RaviaRenderStats RenderFrame(FrameArena arena) => headless.RenderFrame(ctx, arena, in _palette);
        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration) =>
            headless.RenderFrame(ctx, arena, in _palette, out cachedFrameGeneration);
        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _palette = palette;
            return headless.RenderFrame(ctx, arena, in palette, out cachedFrameGeneration);
        }
        public RaviaRenderStats RedrawCached() => headless.SetThemeAndRedraw(in _palette);
        public bool TryRedrawCached(out RaviaRenderStats stats) => headless.TrySetThemeAndRedraw(in _palette, out stats);
        public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats) =>
            headless.TrySetThemeAndRedraw(in _palette, expectedFrameGeneration, out stats);
        public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats)
        {
            _palette = palette;
            return headless.TrySetThemeAndRedraw(in palette, expectedFrameGeneration, out stats);
        }
    }

    private sealed class ZeroGcShaderViewport : IGpuViewport
    {
        private const string Wgsl = """
            struct U { v: vec4<f32> };
            @group(0) @binding(0) var<uniform> u: U;
            @vertex fn vs_main(@builtin(vertex_index) idx: u32) -> @builtin(position) vec4<f32> {
                var p = array<vec2<f32>, 3>(vec2(-1.0, -3.0), vec2(3.0, 1.0), vec2(-1.0, 1.0));
                return vec4<f32>(p[idx], 0.0, 1.0);
            }
            @fragment fn fs_main() -> @location(0) vec4<f32> { return u.v; }
            """;

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct ColorU { public float R, G, B, A; }

        private IGpuViewportInvalidationHost? _host;
        private GpuPipelineHandle _pipe;
        private uint _epoch;
        private float _phase;

        public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _host = host;
        public void RequestRedraw() { _phase += 0.01f; _host?.RequestRedraw(); }
        public void OnGpuDeviceLost() { _pipe = GpuPipelineHandle.None; _epoch = 0; }

        public void Render(ref GpuViewportRenderContext ctx)
        {
            if (!_pipe.IsValid || _epoch != ctx.DeviceEpoch)
            {
                var desc = GpuPipelineDescriptor.Fullscreen<ColorU>(Wgsl);
                _pipe = ctx.CreatePipeline(in desc);
                _epoch = ctx.DeviceEpoch;
            }

            var u = new ColorU { R = 0.2f, G = 0.5f, B = 0.8f + (_phase % 0.1f), A = 1f };
            ctx.Clear(0f, 0f, 0f, 1f);
            ctx.SetPipeline(_pipe);
            ctx.SetUniform(in u);
            ctx.Draw(3);
        }
    }

    private sealed class ZeroGcViewportRoot(ZeroGcShaderViewport vp) : RaviaComponent
    {
        public int PointerMoveCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            b.OpenGpuViewport(
                in s,
                vp,
                selfId.Value,
                10u,
                InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.PointerMove | InteractionFlags.PointerCapture,
                eventSlotId: 1);
            b.CloseGpuViewport();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.PointerMove)
            {
                PointerMoveCount++;
                vp.RequestRedraw();
            }
        }
    }

    private sealed class MobileZeroGcRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            ref readonly SafeAreaInsets safe = ref b.SafeAreaInsets;
            b.OpenCol(
                Style.Default with
                {
                    Width = Dimension.Percent(100f),
                    Height = Dimension.Percent(100f),
                    Padding = new Edges(16f + safe.Top, 16f + safe.Right, 16f + safe.EffectiveBottom, 16f + safe.Left),
                    GapRow = 12f,
                },
                selfId.Value,
                1u);
            b.Text(Style.Default, "Mobile Zero-GC"u8, selfId.Value, 2u);
            b.TextInput(
                Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(40f), Padding = Edges.All(8f) },
                placeholderUtf8: "Hint"u8,
                componentId: selfId.Value,
                stableKey: 10u);
            b.CloseCol();
        }
    }
}
