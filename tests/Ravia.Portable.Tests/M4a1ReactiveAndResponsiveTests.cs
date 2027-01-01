using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Portable.Tests;

public sealed class M4a1ReactiveAndResponsiveTests
{
    [Fact]
    public void MustFail3_BreakpointEpoch_SelectiveMemoization_And_InputModalityFlip()
    {
        // ViewportInfo thresholds check (Material WindowSizeClass + Tailwind sm/md/lg/xl).
        SafeAreaInsets zeroSafe = SafeAreaInsets.Zero;
        ViewportInfo compact = ViewportInfo.Create(500f, 800f, 2f, in zeroSafe, InputModality.Touch);
        Assert.Equal(WindowSizeClass.Compact, compact.SizeClass);
        Assert.Equal(ViewportOrientation.Portrait, compact.Orientation);
        Assert.Equal(ResponsiveBreakpoints.None, compact.Breakpoints);
        Assert.Equal(InputModality.Touch, compact.InputModality);

        ViewportInfo mediumSm = ViewportInfo.Create(640f, 600f, 1f, in zeroSafe, InputModality.Pointer);
        Assert.Equal(WindowSizeClass.Medium, mediumSm.SizeClass);
        Assert.Equal(ViewportOrientation.Landscape, mediumSm.Orientation);
        Assert.Equal(ResponsiveBreakpoints.Sm, mediumSm.Breakpoints);

        ViewportInfo expandedXl = ViewportInfo.Create(1280f, 720f, 1f, in zeroSafe, InputModality.Pointer);
        Assert.Equal(WindowSizeClass.Expanded, expandedXl.SizeClass);
        Assert.Equal(ResponsiveBreakpoints.Sm | ResponsiveBreakpoints.Md | ResponsiveBreakpoints.Lg | ResponsiveBreakpoints.Xl, expandedXl.Breakpoints);

        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new BreakpointMemoRootComponent();
        ComponentId rootId = host.MountRoot(root);
        SafeAreaInsets safeArea = default;

        void Render(float width, float height, InputModality modality = InputModality.Pointer)
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(width, height, 1f, in safeArea, modality);
            InteractionSnapshot snap = default;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // Frame 1: 900px (Expanded, sm+md active, lg inactive).
        Render(900f, 600f);
        Assert.Equal(1, root.StaticChild.RenderCount);
        Assert.Equal(1, root.BreakpointChild.RenderCount);
        Assert.Equal(1, root.ViewportChild.RenderCount);
        Assert.False(root.BreakpointChild.LastLgActive);
        uint bpEpoch1 = arena.BreakpointEpoch;
        uint vpEpoch1 = arena.ViewportEpoch;

        // Frame 2: resize 900px -> 950px (SAME breakpoint bucket!).
        // ViewportEpoch increments, BreakpointEpoch stays UNCHANGED!
        // BreakpointChild MUST stay memoized; ViewportChild MUST re-render!
        Render(950f, 600f);
        Assert.Equal(bpEpoch1, arena.BreakpointEpoch);
        Assert.NotEqual(vpEpoch1, arena.ViewportEpoch);
        Assert.Equal(1, root.StaticChild.RenderCount);
        Assert.Equal(1, root.BreakpointChild.RenderCount);
        Assert.Equal(2, root.ViewportChild.RenderCount);

        // Frame 3: resize 950px -> 1050px (crosses lg: 1024px!).
        // BreakpointEpoch increments -> BreakpointChild re-renders; StaticChild stays memoized!
        Render(1050f, 600f);
        Assert.NotEqual(bpEpoch1, arena.BreakpointEpoch);
        Assert.Equal(1, root.StaticChild.RenderCount);
        Assert.Equal(2, root.BreakpointChild.RenderCount);
        Assert.True(root.BreakpointChild.LastLgActive);
        Assert.Equal(3, root.ViewportChild.RenderCount);

        // FrameLoopController InputModality flip test: Touch -> Pointer flips modality & marks layout dirty.
        using var loopArena = new FrameArena();
        var backend = new CountingMockBackend();
        var scene = new ComponentScene<ViewportCascadeConsumerComponent>(new ViewportCascadeConsumerComponent());
        var loop = new FrameLoopController(
            scene,
            loopArena,
            backend,
            ViewportMetrics.FromLogical(800f, 600f, 1f, initialModality: InputModality.Pointer));

        Assert.Equal(InputModality.Pointer, loop.ActiveInputModality);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.Equal(InputModality.Pointer, loopArena.ViewportInfo.InputModality);

        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, 10f, 10f, modality: InputModality.Touch));
        Assert.Equal(InputModality.Touch, loop.ActiveInputModality);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.Equal(InputModality.Touch, loopArena.ViewportInfo.InputModality);

        loop.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, 12f, 12f, modality: InputModality.Pointer));
        Assert.Equal(InputModality.Pointer, loop.ActiveInputModality);
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.Equal(InputModality.Pointer, loopArena.ViewportInfo.InputModality);
    }

    [Fact]
    public void MustFail8_LayoutBox_GatedSettlePass_RunsOnceOnSteadyState()
    {
        using var arena = new FrameArena();
        var backend = new CountingMockBackend();
        var comp = new DualLayoutBoxComponent();
        var scene = new ComponentScene<DualLayoutBoxComponent>(comp);
        var loop = new FrameLoopController(scene, arena, backend, ViewportMetrics.FromLogical(600f, 400f, 1f));

        // Frame 1 (initial): bounded pre-present ComputeLayoutOnly settle + 1 RenderFrame!
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        int afterInitialLayoutOnly = backend.LayoutOnlyCalls;
        Assert.InRange(afterInitialLayoutOnly, 1, 2);
        Assert.Equal(1, backend.RenderCalls);
        Assert.True(comp.LastBoxA.IsValid);
        Assert.True(comp.LastBoxB.IsValid);
        Assert.Equal(300f, comp.LastBoxA.Width);
        Assert.Equal(150f, comp.LastBoxB.Width);

        // Frame 2 (steady-state dirty frame without resize): ZERO ComputeLayoutOnly calls (1x layout total)!
        comp.BumpCounter();
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.Equal(afterInitialLayoutOnly, backend.LayoutOnlyCalls);
        Assert.Equal(2, backend.RenderCalls);

        // Frame 3 (viewport resize): pre-present ComputeLayoutOnly settle runs so <LayoutBox> sees new width before present!
        Assert.Equal(FrameStepKind.FullRender, loop.HandleResize(ViewportMetrics.FromLogical(900f, 500f, 1f)).Kind);
        int afterResizeLayoutOnly = backend.LayoutOnlyCalls;
        Assert.InRange(afterResizeLayoutOnly - afterInitialLayoutOnly, 1, 2);
        Assert.Equal(3, backend.RenderCalls);
        Assert.Equal(450f, comp.LastBoxA.Width);
        Assert.Equal(225f, comp.LastBoxB.Width);

        // Frame 4 (steady-state again after resize): still 0 extra ComputeLayoutOnly calls!
        comp.BumpCounter();
        Assert.Equal(FrameStepKind.FullRender, loop.StepIfDirty().Kind);
        Assert.Equal(afterResizeLayoutOnly, backend.LayoutOnlyCalls);
        Assert.Equal(4, backend.RenderCalls);
    }

    private sealed class StaticMemoChild : RaviaComponent
    {
        public int RenderCount;
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style def = Style.Default;
            b.Box(in def, selfId.Value, 1u);
        }
    }

    private sealed class BreakpointReaderChild : RaviaComponent
    {
        public int RenderCount;
        public bool LastLgActive;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            LastLgActive = b.IsBreakpointActive(ResponsiveBreakpoints.Lg);
            Style def = Style.Default;
            b.Box(in def, selfId.Value, 1u);
        }
    }

    private sealed class ViewportReaderChild : RaviaComponent
    {
        public int RenderCount;
        public float LastWidth;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            LastWidth = b.ViewportWidth;
            Style def = Style.Default;
            b.Box(in def, selfId.Value, 1u);
        }
    }

    private sealed class BreakpointMemoRootComponent : RaviaComponent
    {
        public StaticMemoChild StaticChild { get; } = new();
        public BreakpointReaderChild BreakpointChild { get; } = new();
        public ViewportReaderChild ViewportChild { get; } = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style def = Style.Default;
            b.OpenCol(in def, selfId.Value, 1u);

            if (!b.TryGetChild<StaticMemoChild>(selfId, 1u, 0u, out _, out ComponentId c1))
            {
                c1 = b.MountChild(selfId, 1u, 0u, StaticChild);
            }

            b.RenderChild(StaticChild, c1, paramsChanged: false);

            if (!b.TryGetChild<BreakpointReaderChild>(selfId, 2u, 0u, out _, out ComponentId c2))
            {
                c2 = b.MountChild(selfId, 2u, 0u, BreakpointChild);
            }

            b.RenderChild(BreakpointChild, c2, paramsChanged: false);

            if (!b.TryGetChild<ViewportReaderChild>(selfId, 3u, 0u, out _, out ComponentId c3))
            {
                c3 = b.MountChild(selfId, 3u, 0u, ViewportChild);
            }

            b.RenderChild(ViewportChild, c3, paramsChanged: false);

            b.CloseCol();
        }
    }

    private sealed class ViewportCascadeConsumerComponent : RaviaComponent
    {
        public ViewportInfo Viewport { get; private set; }

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            if (b.TryReadCascadingValue<ViewportInfo>(null, out ViewportInfo vp) && !vp.Equals(Viewport))
            {
                Viewport = vp;
                return true;
            }

            return false;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style def = Style.Default;
            b.Box(in def, selfId.Value, 1u);
        }
    }

    private sealed class ObservableSubscriberComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style def = Style.Default;
            b.Box(in def, selfId.Value, 1u);
        }
    }

    private sealed class DualLayoutBoxComponent : RaviaComponent
    {
        public int Counter;
        public LayoutBox LastBoxA;
        public LayoutBox LastBoxB;

        public void BumpCounter()
        {
            Counter++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style def = Style.Default;
            b.OpenCol(in def, selfId.Value, 1u);

            uint nodeA = b.OpenBox(in def, selfId.Value, 10u);
            LastBoxA = b.BeginLayoutBox(selfId, 10u, nodeA);
            b.CloseBox();

            uint nodeB = b.OpenBox(in def, selfId.Value, 20u);
            LastBoxB = b.BeginLayoutBox(selfId, 20u, nodeB);
            b.CloseBox();

            b.CloseCol();
        }
    }

    private sealed class CountingMockBackend : IFrameRenderer
    {
        public int LayoutOnlyCalls;
        public int RenderCalls;

        public void Resize(uint physicalWidth, uint physicalHeight) { }

        public void SetTheme(in ThemePalette palette) { }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            LayoutOnlyCalls++;
            ApplySyntheticLayout(arena);
            return true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderCalls++;
            ApplySyntheticLayout(arena);
            return default;
        }

        public RaviaRenderStats RedrawCached() => default;

        private static unsafe void ApplySyntheticLayout(FrameArena arena)
        {
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            LayoutBox* boxes = arena.GetActiveLayoutBoxesPointer();
            float vpW = arena.LogicalWidth;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i].StableKey == 10u)
                {
                    boxes[i] = new LayoutBox(0f, 0f, vpW * 0.5f, 100f, vpW * 0.5f, 100f);
                }
                else if (nodes[i].StableKey == 20u)
                {
                    boxes[i] = new LayoutBox(0f, 100f, vpW * 0.25f, 80f, vpW * 0.25f, 80f);
                }
                else
                {
                    boxes[i] = new LayoutBox(0f, 0f, vpW, arena.LogicalHeight, vpW, arena.LogicalHeight);
                }
            }
        }
    }

    [Fact]
    public void Round1Regressions_DisplayNoneA11yAndTextInput_TouchCancelModality_ViewportInfoEquality()
    {
        // 1. AccessibilityTreeBuilder skips DisplayNone overlays and hidden descendant text.
        using var arena = new FrameArena();
        SafeAreaInsets zeroSafe = default;
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f, in zeroSafe, InputModality.Pointer);
        Style rootStyle = Style.Default with { Width = Dimension.Px(800f), Height = Dimension.Px(600f) };
        Style hiddenStyle = Style.Default with { Flags = StyleFlags.DisplayNone };
        Style visibleBtn = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(40f) };

        b.OpenCol(in rootStyle, 1u, 1u);
        b.OpenButton(in visibleBtn, 1u, 10u);
        b.Text(in visibleBtn, "Visible"u8, 1u, 11u);
        b.OpenBox(in hiddenStyle, 1u, 12u);
        b.Text(in visibleBtn, "SecretHidden"u8, 1u, 13u);
        b.CloseBox();
        b.CloseButton();
        b.OpenOverlay(in hiddenStyle, componentId: 1u, stableKey: 20u);
        b.Text(in visibleBtn, "HiddenModalText"u8, 1u, 21u);
        b.CloseOverlay();
        b.CloseCol();

        // Give every node non-zero synthetic screen bounds so AccessibilityTreeBuilder only skips DisplayNone nodes.
        unsafe
        {
            LayoutBox* boxes = arena.GetActiveLayoutBoxesPointer();
            for (int i = 0; i < arena.ActiveNodes.Length; i++)
            {
                boxes[i] = new LayoutBox(0f, 0f, 120f, 40f, 120f, 40f);
            }
        }

        InteractionSnapshot emptyInteraction = default;
        AccessibilityTree a11yTree = AccessibilityTreeBuilder.Build(arena, host: null, in emptyInteraction);
        AccessibilityNode btnNode = default;
        bool foundBtn = false;
        bool foundHiddenOverlay = false;
        foreach (AccessibilityNode n in a11yTree.Nodes)
        {
            if (n.StableKey == 10u) { btnNode = n; foundBtn = true; }
            if (n.StableKey is 20u or 21u) { foundHiddenOverlay = true; }
        }

        Assert.True(foundBtn);
        Assert.Equal("Visible", btnNode.Label);
        Assert.False(foundHiddenOverlay);

        // 2. Hidden DisplayNone TextInput cannot be mutated via HandleTextInput or Accessibility SetValue/SetSelectedRange
        //    even when it previously held focus before its ancestor toggled to DisplayNone.
        var interaction = new InteractionController();
        var host = new ComponentHost();
        var dummyComp = new ObservableSubscriberComponent();
        ComponentId compId = host.MountRoot(dummyComp);
        using var arena2 = new FrameArena();
        host.BeginRenderFrame();
        FrameBuilder b2 = arena2.BeginFrame(800f, 600f, 1f, in zeroSafe, InputModality.Pointer);
        b2.AttachContext(in emptyInteraction, host);
        b2.OpenCol(in rootStyle, compId.Value, 1u);
        b2.OpenBox(in rootStyle, compId.Value, 30u);
        b2.TextInput(in visibleBtn, value: "initial", hasControlledValue: true, componentId: compId.Value, stableKey: 31u);
        b2.CloseBox();
        b2.CloseCol();
        host.PruneUnvisitedChildren();

        Assert.True(interaction.TryPerformAccessibilityFocus(arena2, host, compId.Value, 31u));
        Assert.Equal(31u, interaction.Snapshot.FocusedStableKey);

        // Next frame toggles parent Box to DisplayNone while focus snapshot still references 31u.
        host.BeginRenderFrame();
        FrameBuilder b3 = arena2.BeginFrame(800f, 600f, 1f, in zeroSafe, InputModality.Pointer);
        b3.AttachContext(in emptyInteraction, host);
        b3.OpenCol(in rootStyle, compId.Value, 1u);
        b3.OpenBox(in hiddenStyle, compId.Value, 30u);
        b3.TextInput(in visibleBtn, value: "initial", hasControlledValue: true, componentId: compId.Value, stableKey: 31u);
        b3.CloseBox();
        b3.CloseCol();
        host.PruneUnvisitedChildren();

        Assert.False(interaction.HandleTextInput(arena2, host, "typed"u8));
        Assert.False(interaction.TryPerformAccessibilitySetValue(arena2, host, compId.Value, 31u, "hacked"));
        Assert.False(interaction.TryPerformAccessibilitySetSelectedRange(arena2, host, compId.Value, 31u, 0, 3));
        Assert.Equal("initial", host.TextInputStates.GetTextString(compId.Value, 31u));

        // 3. TouchScrollGestureRecognizer HandleCancel preserves InputModality.Touch on cancelScroll.
        var mockBackend = new CountingMockBackend();
        using var touchArena = new FrameArena();
        var touchScene = new ComponentScene<ObservableSubscriberComponent>(new ObservableSubscriberComponent());
        var controller = new FrameLoopController(
            touchScene,
            touchArena,
            mockBackend,
            ViewportMetrics.FromLogical(400f, 800f, 2f, initialModality: InputModality.Touch));
        _ = controller.StepIfDirty();
        var touchRec = new TouchScrollGestureRecognizer(controller);
        touchRec.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, pointerId: 1, x: 100f, y: 200f, timestampSeconds: 0.01));
        touchRec.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, pointerId: 1, x: 100f, y: 140f, timestampSeconds: 0.025));
        Assert.True(touchRec.IsDragging);
        touchRec.ProcessTouch(new TouchInputEvent(TouchEventKind.Cancel, pointerId: 1, x: 100f, y: 140f, timestampSeconds: 0.03));
        _ = controller.StepIfDirty();
        Assert.Equal(InputModality.Touch, touchArena.InputModality);

        // 4. ViewportInfo.Equals matches GetHashCode quantization (DpiScale rounded to milli-units).
        var vp1 = new ViewportInfo(WindowSizeClass.Medium, ViewportOrientation.Landscape, InputModality.Pointer, ResponsiveBreakpoints.Sm | ResponsiveBreakpoints.Md, 2.0001f, zeroSafe);
        var vp2 = new ViewportInfo(WindowSizeClass.Medium, ViewportOrientation.Landscape, InputModality.Pointer, ResponsiveBreakpoints.Sm | ResponsiveBreakpoints.Md, 2.0002f, zeroSafe);
        Assert.Equal(vp1.GetHashCode(), vp2.GetHashCode());
        Assert.True(vp1.Equals(vp2));
    }
}
