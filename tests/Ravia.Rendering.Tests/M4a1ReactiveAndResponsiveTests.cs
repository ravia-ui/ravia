using System.Runtime.InteropServices;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Rendering.Tests;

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
}
