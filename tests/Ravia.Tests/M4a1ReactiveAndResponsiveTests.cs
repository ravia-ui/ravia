using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

public sealed class M4a1ReactiveAndResponsiveTests
{
    [Fact]
    public void MustFail2_DisplayNone_ShortCircuitsAllCSharpTraversalsAndAbiParity()
    {
        // ABI parity lock.
        Assert.Equal(1u << 16, (uint)StyleFlags.DisplayNone);
        Assert.Equal(212, Marshal.SizeOf<Style>());
        Assert.Equal(256, Marshal.SizeOf<ElementNode>());
        Assert.True((Style.Default with { Flags = StyleFlags.DisplayNone }).IsDisplayNone);
        Assert.False(Style.Default.IsDisplayNone);

        // Fluent StyleOverride + RaviaStyleMerge verification.
        StyleOverride ov = StyleOverride.Empty
            .WithWidth(Dimension.Px(220f))
            .WithHeight(Dimension.Px(64f))
            .WithMinWidth(Dimension.Px(80f))
            .WithMinHeight(Dimension.Px(24f))
            .WithMaxWidth(Dimension.Px(400f))
            .WithMaxHeight(Dimension.Px(200f))
            .WithDirection(FlexDirection.Column)
            .WithFlexWrap(FlexWrap.Wrap)
            .WithPosition(PositionMode.Absolute)
            .WithDisplayNone(true)
            .WithPadding(new Edges(4f, 8f, 4f, 8f))
            .WithMargin(new Edges(2f, 2f, 2f, 2f))
            .WithInset(new Edges(1f, 2f, 3f, 4f))
            .WithBackground(ColorToken.FromRgba(10, 20, 30, 255))
            .WithBorderRadius(new Corners(6f, 6f, 6f, 6f))
            .WithBorderWidth(2f)
            .WithBorderColor(ColorToken.FromRgba(40, 50, 60, 255))
            .WithTextColor(ColorToken.FromRgba(200, 210, 220, 255))
            .WithFontSize(18f)
            .WithFontWeight(700)
            .WithLineHeight(24f)
            .WithGap(8f)
            .WithGapRow(6f)
            .WithGapColumn(10f)
            .WithFlexGrow(1f)
            .WithFlexShrink(0f)
            .WithFlexBasis(Dimension.Px(50f))
            .WithJustifyContent(JustifyContent.Center)
            .WithAlignItems(AlignItems.Center)
            .WithOverflow(OverflowMode.Clip)
            .WithOverflowY(OverflowAxis.Scroll)
            .WithImageFit(ImageFit.Cover)
            .WithAspectRatio(AspectRatioPreset.Video)
            .WithTextNoWrap(true)
            .WithTextEllipsis(true);

        Style merged = Style.Default;
        RaviaStyleMerge.Apply(ref merged, in ov);
        Assert.True(merged.IsDisplayNone);
        Assert.Equal(Dimension.Px(220f), merged.Width);
        Assert.Equal(Dimension.Px(80f), merged.MinWidth);
        Assert.Equal(Dimension.Px(400f), merged.MaxWidth);
        Assert.Equal(FlexDirection.Column, merged.Direction);
        Assert.Equal(FlexWrap.Wrap, merged.FlexWrap);
        Assert.Equal(PositionMode.Absolute, merged.Position);
        Assert.Equal(OverflowAxis.Scroll, merged.OverflowY);
        Assert.Equal(ImageFit.Cover, merged.ImageFit);
        Assert.Equal(AspectRatioPreset.Video, merged.AspectRatio);
        Assert.Equal(18f, merged.FontSize);
        Assert.Equal(6f, merged.GapRow);
        Assert.Equal(10f, merged.GapColumn);
        Assert.True((merged.Flags & StyleFlags.TextNoWrap) != 0);
        Assert.True((merged.Flags & StyleFlags.TextEllipsis) != 0);

        StyleOverride restored = StyleOverride.Merge(ov, StyleOverride.Empty.WithDisplayNone(false).WithTextNoWrap(false).WithTextEllipsis(false));
        Style mergedVisible = Style.Default;
        RaviaStyleMerge.Apply(ref mergedVisible, in restored);
        Assert.False(mergedVisible.IsDisplayNone);
        Assert.Equal(StyleFlags.None, mergedVisible.Flags & (StyleFlags.TextNoWrap | StyleFlags.TextEllipsis));
        Assert.Equal(Dimension.Px(220f), mergedVisible.Width);

        Style fullReplacement = Style.Default with { Width = Dimension.Px(99f), Direction = FlexDirection.RowReverse };
        RaviaStyleMerge.Apply(ref mergedVisible, in fullReplacement);
        Assert.Equal(Dimension.Px(99f), mergedVisible.Width);
        Assert.Equal(FlexDirection.RowReverse, mergedVisible.Direction);

        // Build a frame with a DisplayNone subtree containing focusable Button, TextInput, ScrollView, and nested OverlayPortal.
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var host = new ComponentHost();
        host.TextInputStates.UseNativeTextInputOverlay = true;
        var controller = new InteractionController();
        var comp = new DisplayNoneTreeComponent { HideSubtree = false };
        ComponentId compId = host.MountRoot(comp);

        void BuildAndLayout(bool hideSubtree)
        {
            comp.HideSubtree = hideSubtree;
            host.MarkComponentDirty(compId);
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(400f, 300f, 1f);
            InteractionSnapshot snap = controller.Snapshot;
            b.AttachContext(in snap, host);
            host.RenderRoot(ref b, compId);
            host.PruneUnvisitedChildren();
            gpu.ComputeLayout(arena);
            host.TextInputStates.SyncFromLayout(arena, 0, host);
        }

        // Frame 1 (visible): focus the hidden-to-be TextInput and verify it is reachable and visible for native overlay.
        BuildAndLayout(hideSubtree: false);
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, compId.Value, 202u, out _));
        controller.SetSnapshot(host, new InteractionSnapshot(0, 0, 0, 0, compId.Value, 202u));
        BuildAndLayout(hideSubtree: false);

        ThemePalette palette = ThemePalettes.Dark;
        Assert.True(host.TextInputStates.TryGetNativeOverlaySpec(
            compId.Value,
            202u,
            in palette,
            out _));

        // Frame 2 (DisplayNone on subtree container): every C# traversal must ignore the subtree & nested overlay.
        BuildAndLayout(hideSubtree: true);

        Assert.False(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, compId.Value, 201u, out _)); // hidden button
        Assert.False(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, compId.Value, 202u, out _)); // hidden TextInput
        Assert.False(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, compId.Value, 203u, out _)); // nested overlay inside DisplayNone
        Assert.True(HitTester.TryFindNodeByKey(arena.ActiveNodes, arena.RootNodeIndex, compId.Value, 301u, out _));  // visible sibling button

        HitTestMatch hit = HitTester.HitTest(arena, 50f, 20f, InteractionFlags.Clickable);
        Assert.True(hit.Found);
        Assert.Equal(301u, hit.StableKey);

        Span<HitTestMatch> chain = stackalloc HitTestMatch[8];
        int chainCount = HitTester.HitTestChain(arena, 50f, 20f, InteractionFlags.Clickable, chain);
        for (int i = 0; i < chainCount; i++)
        {
            Assert.NotEqual(201u, chain[i].StableKey);
            Assert.NotEqual(202u, chain[i].StableKey);
            Assert.NotEqual(203u, chain[i].StableKey);
        }

        // FocusNavigator must skip DisplayNone subtree and only land on visible button 301.
        HitTestMatch nextFocus = FocusNavigator.StepFocus(arena.ActiveNodes, arena.RootNodeIndex, compId.Value, 301u, reverse: false);
        Assert.True(nextFocus.Found);
        Assert.Equal(301u, nextFocus.StableKey);

        // KeyDown on previously focused DisplayNone TextInput must NOT dispatch events.
        comp.KeyDownCount = 0;
        Assert.False(controller.HandleKeyDown(arena, host, KeyCode.A, KeyModifiers.None));
        Assert.Equal(0, comp.KeyDownCount);

        // PageDown scroll fallback must skip DisplayNone ScrollView.
        Assert.False(controller.HandleKeyDown(arena, host, KeyCode.PageDown, KeyModifiers.None));

        // AccessibilityTreeBuilder must exclude DisplayNone subtree and nested overlay.
        InteractionSnapshot a11ySnap = controller.Snapshot;
        AccessibilityTree a11y = AccessibilityTreeBuilder.Build(arena, host, in a11ySnap);
        bool foundVisibleBtn = false;
        for (int i = 0; i < a11y.Nodes.Length; i++)
        {
            uint key = a11y.Nodes[i].StableKey;
            Assert.NotEqual(201u, key);
            Assert.NotEqual(202u, key);
            Assert.NotEqual(203u, key);
            Assert.NotEqual(204u, key);
            Assert.NotEqual(205u, key);
            if (key == 301u)
            {
                foundVisibleBtn = true;
            }
        }

        Assert.True(foundVisibleBtn);

        // NativeOverlayVisibility must return false for focused TextInput inside DisplayNone subtree.
        Assert.False(host.TextInputStates.TryGetNativeOverlaySpec(
            compId.Value,
            202u,
            in palette,
            out _));
    }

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

    // ─── Test helpers & components ───────────────────────────────────────────────

    private sealed class DisplayNoneTreeComponent : RaviaComponent
    {
        public bool HideSubtree;
        public int KeyDownCount;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) };
            Style itemStyle = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(40f) };
            Style scrollStyle = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(60f) };
            Style tallChild = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(200f) };

            b.OpenCol(in rootStyle, selfId.Value, 1u);

            // Hidden subtree container (DisplayNone when HideSubtree == true).
            Style subStyle = HideSubtree
                ? Style.Default with { Flags = StyleFlags.DisplayNone }
                : Style.Default;
            b.OpenCol(in subStyle, selfId.Value, 200u);

            b.OpenButton(in itemStyle, selfId.Value, 201u, InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput, 1);
            b.CloseButton();

            b.TextInput(in itemStyle, "hello", true, default, false, false, selfId.Value, 202u, InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput, 2);

            b.OpenOverlay(in itemStyle, OverlayPlacement.BottomStart, 6, true, false, true, selfId.Value, 203u, InteractionFlags.Clickable, 0);
            b.TextInput(in itemStyle, "overlay", true, default, false, false, selfId.Value, 205u, InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput, 0);
            b.CloseOverlay();

            b.OpenScrollView(in scrollStyle, ScrollDirection.Vertical, true, selfId.Value, 204u, InteractionFlags.Scrollable, 0);
            b.Box(in tallChild, selfId.Value, 206u);
            b.CloseScrollView();

            b.CloseCol();

            // Visible sibling button.
            b.OpenButton(in itemStyle, selfId.Value, 301u, InteractionFlags.Clickable | InteractionFlags.Focusable | InteractionFlags.KeyInput, 3);
            b.CloseButton();

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (e.Kind == UiEventKind.KeyDown)
            {
                KeyDownCount++;
            }
        }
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
