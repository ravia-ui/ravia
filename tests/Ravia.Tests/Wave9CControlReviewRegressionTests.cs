using System.Reflection;
using Ravia.Controls;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tests;

/// <summary>
/// Regression tests for Wave 9C external code review findings on <c>Ravia.Controls</c>:
/// R1 (Chip edge hit-testing), R5 (NavigationDrawer &amp; BottomSheet safe-area preservation),
/// R6 (Dismissible &amp; SwipeableRow collapse with stylesheet height/min-height),
/// R7 (real pointer hover matching on DataGrid, PagerView, SwipeableRow, Dismissible),
/// R12 (RangeSlider value label typography), and R13 (single public control target list).
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class Wave9CControlReviewRegressionTests
{
    private const uint ChipBodyKey = 0x4348_5042u;
    private const uint DrawerPanelKey = 0x4E44_504Eu;
    private const uint SheetPortalKey = 0x4254_5348u;
    private const uint DismissibleRowKey = 0x4453_5257u;
    private const uint SwipeableRowKey = 0x5357_5257u;
    private const uint DataGridRootKey = 0x4447_5254u;
    private const uint PagerViewportKey = 0x5047_5256u;

    [Fact]
    public void R1_Chip_ClicksNearLeftAndRightEdges_FireOnClick_DefaultPx5AndRemovable()
    {
        var scene = new ChipEdgeHitScene();
        using RaviaTestHost<ChipEdgeHitScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 260f });
        _ = host.PumpAndSettle();

        int defaultBodyIdx = FindNodeIndex(host.Arena, scene.DefaultChipId.Value, ChipBodyKey);
        int defaultOuterIdx = FindParentIndex(host.Arena, (uint)defaultBodyIdx);
        LayoutBox defaultOuter = host.Arena.ActiveLayoutBoxes[defaultOuterIdx];
        LayoutBox defaultBody = host.Arena.ActiveLayoutBoxes[defaultBodyIdx];
        Assert.Equal(defaultOuter.Width, defaultBody.Width, 0.5f);
        Assert.True(defaultOuter.Width >= 30f);

        // Click near left edge (x + 3pt) and near right edge (x + width - 3pt) of default chip.
        ClickAt(host, defaultOuter.X + 3f, defaultOuter.Y + (defaultOuter.Height * 0.5f));
        ClickAt(host, defaultOuter.X + defaultOuter.Width - 3f, defaultOuter.Y + (defaultOuter.Height * 0.5f));
        Assert.Equal(2, scene.DefaultClicks);

        // Click near left edge (x + 4pt) and right edge (x + width - 4pt) of px-5 chip (20pt horizontal padding).
        int px5BodyIdx = FindNodeIndex(host.Arena, scene.Px5ChipId.Value, ChipBodyKey);
        int px5OuterIdx = FindParentIndex(host.Arena, (uint)px5BodyIdx);
        LayoutBox px5Outer = host.Arena.ActiveLayoutBoxes[px5OuterIdx];
        LayoutBox px5Body = host.Arena.ActiveLayoutBoxes[px5BodyIdx];
        Assert.Equal(px5Outer.Width, px5Body.Width, 0.5f);
        Assert.Equal(20f, host.Arena.ActiveNodes[px5BodyIdx].Style.Padding.Left);
        Assert.Equal(20f, host.Arena.ActiveNodes[px5BodyIdx].Style.Padding.Right);
        Assert.Equal(0f, host.Arena.ActiveNodes[px5OuterIdx].Style.Padding.Left);
        Assert.Equal(0f, host.Arena.ActiveNodes[px5OuterIdx].Style.Padding.Right);

        ClickAt(host, px5Outer.X + 4f, px5Outer.Y + (px5Outer.Height * 0.5f));
        ClickAt(host, px5Outer.X + px5Outer.Width - 4f, px5Outer.Y + (px5Outer.Height * 0.5f));
        Assert.Equal(2, scene.Px5Clicks);

        // Removable chip: left edge hits body and fires OnClick; right padding remains on outer around remove button.
        int remBodyIdx = FindNodeIndex(host.Arena, scene.RemovableChipId.Value, ChipBodyKey);
        int remOuterIdx = FindParentIndex(host.Arena, (uint)remBodyIdx);
        LayoutBox remOuter = host.Arena.ActiveLayoutBoxes[remOuterIdx];
        Assert.Equal(0f, host.Arena.ActiveNodes[remOuterIdx].Style.Padding.Left);
        Assert.Equal(4f, host.Arena.ActiveNodes[remOuterIdx].Style.Padding.Right);
        Assert.Equal(12f, host.Arena.ActiveNodes[remBodyIdx].Style.Padding.Left);

        ClickAt(host, remOuter.X + 4f, remOuter.Y + (remOuter.Height * 0.5f));
        Assert.Equal(1, scene.RemovableClicks);
    }

    [Fact]
    public void R5_NavigationDrawerAndBottomSheet_PreserveSafeAreaInsets_WithUnstyledAndStylesheetPadding()
    {
        var zeroPadding = StyleOverride.Empty.WithPadding(Edges.Zero);
        var customPadding = StyleOverride.Empty.WithPadding(Edges.All(6f));
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("SafeAreaProbe"),
            "SafeAreaProbe",
            rules:
            [
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.NavigationDrawer), in zeroPadding),
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.BottomSheet), in customPadding),
            ]);

        var safe = new SafeAreaInsets(Top: 20f, Right: 18f, Bottom: 34f, Left: 47f);
        var scene = new SafeAreaOverlayScene { Unstyled = false };
        using RaviaTestHost<SafeAreaOverlayScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 844f, LogicalHeight = 390f, SafeArea = safe });

        host.ComponentHost.AttachStyleProvider(provider);
        _ = host.PumpAndSettle();

        // With stylesheet padding (0 on Drawer, 6 on BottomSheet), safe-area insets are still added.
        int drawerIdx = FindNodeIndex(host.Arena, scene.DrawerId.Value, DrawerPanelKey);
        Edges drawerPad = host.Arena.ActiveNodes[drawerIdx].Style.Padding;
        Assert.Equal(20f, drawerPad.Top);
        Assert.Equal(0f, drawerPad.Right);
        Assert.Equal(34f, drawerPad.Bottom);
        Assert.Equal(47f, drawerPad.Left);

        int sheetIdx = FindNodeIndex(host.Arena, scene.SheetId.Value, SheetPortalKey);
        Edges sheetPad = host.Arena.ActiveNodes[sheetIdx].Style.Padding;
        Assert.Equal(6f, sheetPad.Top);
        Assert.Equal(6f, sheetPad.Right);
        Assert.Equal(6f + 34f, sheetPad.Bottom);
        Assert.Equal(6f, sheetPad.Left);

        // With Unstyled="true", design padding strips to 0 while safe-area insets remain intact.
        scene.SetUnstyled(true);
        _ = host.PumpAndSettle();

        drawerIdx = FindNodeIndex(host.Arena, scene.DrawerId.Value, DrawerPanelKey);
        drawerPad = host.Arena.ActiveNodes[drawerIdx].Style.Padding;
        Assert.Equal(20f, drawerPad.Top);
        Assert.Equal(0f, drawerPad.Right);
        Assert.Equal(34f, drawerPad.Bottom);
        Assert.Equal(47f, drawerPad.Left);

        sheetIdx = FindNodeIndex(host.Arena, scene.SheetId.Value, SheetPortalKey);
        sheetPad = host.Arena.ActiveNodes[sheetIdx].Style.Padding;
        Assert.Equal(0f, sheetPad.Top);
        Assert.Equal(0f, sheetPad.Right);
        Assert.Equal(34f, sheetPad.Bottom);
        Assert.Equal(0f, sheetPad.Left);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void R6_DismissibleAndSwipeableRow_CollapseToZeroHeight_DespiteStylesheetHeightOrMinHeight(bool useMinHeightRule)
    {
        StyleOverride rulePatch = useMinHeightRule
            ? StyleOverride.Empty.WithMinHeight(Dimension.Px(56f)).WithPadding(Edges.Symmetric(8f, 0f)).WithBorderWidth(2f)
            : StyleOverride.Empty.WithHeight(Dimension.Px(60f)).WithPadding(Edges.Symmetric(8f, 0f)).WithBorderWidth(2f);

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("RowCollapseProbe"),
            "RowCollapseProbe",
            rules:
            [
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.Dismissible), in rulePatch),
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.SwipeableRow), in rulePatch),
            ]);

        var scene = new CollapseRowsScene();
        using RaviaTestHost<CollapseRowsScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 300f });

        var reducedMotion = new AccessibilityPreferences(prefersReducedMotion: true);
        _ = host.Controller.UpdateAccessibilityPreferences(in reducedMotion);
        host.ComponentHost.AttachStyleProvider(provider);
        _ = host.PumpAndSettle();

        int dismissIdx = FindNodeIndex(host.Arena, scene.DismissibleId.Value, DismissibleRowKey);
        int swipeIdx = FindNodeIndex(host.Arena, scene.SwipeableId.Value, SwipeableRowKey);
        LayoutBox dismissBox = host.Arena.ActiveLayoutBoxes[dismissIdx];
        LayoutBox swipeBox = host.Arena.ActiveLayoutBoxes[swipeIdx];
        Assert.True(dismissBox.Height >= 56f, $"Expected initial dismissible height >= 56, got {dismissBox.Height}");
        Assert.True(swipeBox.Height >= 56f, $"Expected initial swipeable height >= 56, got {swipeBox.Height}");

        // Swipe Dismissible past full-swipe dismiss threshold and settle collapse.
        SwipeLeft(host, dismissBox.X + dismissBox.Width - 20f, dismissBox.Y + (dismissBox.Height * 0.5f), dismissBox.X + 20f);
        for (int i = 0; i < 60; i++)
        {
            _ = host.AdvanceTime(1f / 60f);
        }

        _ = host.PumpAndSettle();

        // Re-read SwipeableRow box after Dismissible collapses above it, then swipe SwipeableRow.
        swipeIdx = FindNodeIndex(host.Arena, scene.SwipeableId.Value, SwipeableRowKey);
        swipeBox = host.Arena.ActiveLayoutBoxes[swipeIdx];
        SwipeLeft(host, swipeBox.X + swipeBox.Width - 20f, swipeBox.Y + (swipeBox.Height * 0.5f), swipeBox.X + 20f);
        for (int i = 0; i < 60; i++)
        {
            _ = host.AdvanceTime(1f / 60f);
        }

        _ = host.PumpAndSettle();
        Assert.True(scene.DismissibleFired);
        Assert.True(scene.SwipeableFired);

        int collapsedDismissIdx = FindNodeIndex(host.Arena, scene.DismissibleId.Value, DismissibleRowKey);
        int collapsedSwipeIdx = FindNodeIndex(host.Arena, scene.SwipeableId.Value, SwipeableRowKey);
        Assert.Equal(0f, host.Arena.ActiveLayoutBoxes[collapsedDismissIdx].Height, 0.5f);
        Assert.Equal(0f, host.Arena.ActiveLayoutBoxes[collapsedSwipeIdx].Height, 0.5f);
    }

    [Fact]
    public void R7_RealPointerHover_MatchesHoverRulesOnDataGridPagerViewSwipeableRowAndDismissible()
    {
        var baseBg = ColorToken.FromHexRgba(0x112233FFu);
        var hoverBg = ColorToken.FromHexRgba(0x44AA88FFu);
        StyleOverride basePatch = StyleOverride.Empty.WithBackground(baseBg);
        StyleOverride hoverPatch = StyleOverride.Empty.WithBackground(hoverBg);

        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("HoverProbe"),
            "HoverProbe",
            rules:
            [
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid), in basePatch),
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.DataGrid, State: StyleConditionBucket.Hover), in hoverPatch),
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.PagerView), in basePatch),
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.PagerView, State: StyleConditionBucket.Hover), in hoverPatch),
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.SwipeableRow), in basePatch),
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.SwipeableRow, State: StyleConditionBucket.Hover), in hoverPatch),
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.Dismissible), in basePatch),
                new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.Dismissible, State: StyleConditionBucket.Hover), in hoverPatch),
            ]);

        var scene = new FourHoverControlsScene();
        using RaviaTestHost<FourHoverControlsScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 440f, LogicalHeight = 640f });

        host.ComponentHost.AttachStyleProvider(provider);
        _ = host.PumpAndSettle();

        AssertPointerHoverApplies(host, scene.DismissibleId.Value, DismissibleRowKey, baseBg, hoverBg);
        AssertPointerHoverApplies(host, scene.SwipeableId.Value, SwipeableRowKey, baseBg, hoverBg);
        AssertPointerHoverApplies(host, scene.PagerId.Value, PagerViewportKey, baseBg, hoverBg);
        AssertPointerHoverApplies(host, scene.GridId.Value, DataGridRootKey, baseBg, hoverBg);
    }

    [Fact]
    public void R12_RangeSlider_ValueLabel_InheritsTypographyAndNodeExtFromStyleRule()
    {
        var typoRule = StyleOverride.Empty
            .WithFontSize(18f)
            .WithFontWeight(700)
            .WithTextColor(ColorToken.FromTheme(ThemeColorId.Accent))
            .WithLetterSpacing(1.5f);
        ImmutableStyleProvider provider = ImmutableStyleProvider.Create(
            DesignSystemId.FromName("RangeTypo"),
            "RangeTypo",
            rules: [new StyleRuleEntry(new StyleRuleLookupKey(RaviaControlStyleTargets.RangeSlider), in typoRule)]);

        var scene = new RangeSliderTypoScene();
        using RaviaTestHost<RangeSliderTypoScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 120f });

        host.ComponentHost.AttachStyleProvider(provider);
        _ = host.PumpAndSettle();

        int textIdx = FindTextNodeForComponent(host.Arena, scene.RangeSliderId.Value);
        Assert.True(textIdx >= 0, "Expected RangeSlider value label text node.");
        ref readonly ElementNode textNode = ref host.Arena.ActiveNodes[textIdx];
        Assert.Equal(18f, textNode.Style.FontSize);
        Assert.Equal(700, textNode.Style.FontWeight);
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Accent), textNode.Style.TextColor);
        Assert.True(host.Arena.TryGetNodeExt((uint)textIdx, out NodeExt ext));
        Assert.Equal(1.5f, ext.LetterSpacingPx);
    }

    [Fact]
    public void R13_RaviaControls_ExportsOnlySinglePublicTargetList()
    {
        Assembly controlsAsm = typeof(Chip).Assembly;
        Type? handWritten = controlsAsm.GetType("Ravia.Controls.RaviaControlStyleTargets");
        Type? generated = controlsAsm.GetType("Ravia.Controls.RaviaStyleTargets");

        Assert.NotNull(handWritten);
        Assert.True(handWritten!.IsPublic);
        if (generated is not null)
        {
            Assert.False(generated.IsPublic, "Ravia.Controls should not expose a second public RaviaStyleTargets list alongside RaviaControlStyleTargets.");
        }
    }

    private static void AssertPointerHoverApplies<T>(
        RaviaTestHost<T> host,
        uint componentId,
        uint stableKey,
        ColorToken baseBg,
        ColorToken hoverBg)
        where T : RaviaComponent
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, -50f, -50f));
        host.Pump();

        int idx = FindNodeIndex(host.Arena, componentId, stableKey);
        Assert.Equal(baseBg, host.Arena.ActiveNodes[idx].Style.Background);
        LayoutBox box = host.Arena.ActiveLayoutBoxes[idx];
        Assert.True(box.Width > 10f && box.Height > 10f);

        float hx = box.X + 4f;
        float hy = box.Y + box.Height - 4f;
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, hx, hy));
        host.Pump();

        idx = FindNodeIndex(host.Arena, componentId, stableKey);
        Assert.Equal(hoverBg, host.Arena.ActiveNodes[idx].Style.Background);
    }

    private static void ClickAt<T>(RaviaTestHost<T> host, float x, float y)
        where T : RaviaComponent
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, x, y, PointerButton.Primary, clickCount: 1));
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, x, y, PointerButton.Primary, clickCount: 1));
        host.Pump();
    }

    private static void SwipeLeft<T>(RaviaTestHost<T> host, float startX, float y, float endX)
        where T : RaviaComponent
    {
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, startX, y));
        host.Pump();
        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Down, startX, y, PointerButton.Primary, clickCount: 1));
        host.Pump();
        for (int i = 1; i <= 8; i++)
        {
            float x = startX + ((endX - startX) * (i / 8f));
            _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Move, x, y, PointerButton.Primary));
            host.Pump();
        }

        _ = host.Controller.HandlePointerEvent(new PointerInputEvent(PointerEventKind.Up, endX, y, PointerButton.Primary, clickCount: 1));
        _ = host.PumpAndSettle();
    }

    private static int FindNodeIndex(FrameArena arena, uint componentId, uint stableKey)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].ComponentId == componentId && nodes[i].StableKey == stableKey)
            {
                return i;
            }
        }

        throw new Xunit.Sdk.XunitException($"Node not found for componentId={componentId}, stableKey=0x{stableKey:X8}.");
    }

    private static int FindParentIndex(FrameArena arena, uint childIdx)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            uint cur = nodes[i].FirstChildIndex;
            while (cur != ElementNode.NoneIndex)
            {
                if (cur == childIdx)
                {
                    return i;
                }

                cur = nodes[(int)cur].NextSiblingIndex;
            }
        }

        throw new Xunit.Sdk.XunitException($"Parent not found for child node {childIdx}.");
    }

    private static int FindTextNodeForComponent(FrameArena arena, uint componentId)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text && nodes[i].ComponentId == componentId)
            {
                return i;
            }
        }

        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Text)
            {
                return i;
            }
        }

        return -1;
    }

    private sealed class ChipEdgeHitScene : RaviaComponent
    {
        public ComponentId DefaultChipId { get; private set; }
        public ComponentId Px5ChipId { get; private set; }
        public ComponentId RemovableChipId { get; private set; }
        public int DefaultClicks { get; private set; }
        public int Px5Clicks { get; private set; }
        public int RemovableClicks { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Direction = FlexDirection.Column, AlignItems = AlignItems.FlexStart, GapRow = 12f, Padding = Edges.All(12f) });

            if (!b.TryGetChild(selfId, 1u, 1u, out Chip? defChip, out ComponentId defId))
            {
                defChip = new Chip { Label = "All", OnClick = new RaviaCallback(this, static o => ((ChipEdgeHitScene)o!).DefaultClicks++) };
                defId = b.MountChild(selfId, 1u, 1u, defChip);
            }

            DefaultChipId = defId;
            b.RenderChild(defChip, defId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out Chip? px5Chip, out ComponentId px5Id))
            {
                px5Chip = new Chip
                {
                    Label = "Wide",
                    Style = StyleOverride.Empty.WithPaddingLeft(20f).WithPaddingRight(20f),
                    OnClick = new RaviaCallback(this, static o => ((ChipEdgeHitScene)o!).Px5Clicks++),
                };
                px5Id = b.MountChild(selfId, 2u, 1u, px5Chip);
            }

            Px5ChipId = px5Id;
            b.RenderChild(px5Chip, px5Id, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out Chip? remChip, out ComponentId remId))
            {
                remChip = new Chip
                {
                    Label = "Tag",
                    Removable = true,
                    OnClick = new RaviaCallback(this, static o => ((ChipEdgeHitScene)o!).RemovableClicks++),
                    OnRemove = new RaviaCallback(this, static _ => { }),
                };
                remId = b.MountChild(selfId, 3u, 1u, remChip);
            }

            RemovableChipId = remId;
            b.RenderChild(remChip, remId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class SafeAreaOverlayScene : RaviaComponent
    {
        public bool Unstyled { get; set; }
        public ComponentId DrawerId { get; private set; }
        public ComponentId SheetId { get; private set; }

        public void SetUnstyled(bool value)
        {
            Unstyled = value;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) });

            if (!b.TryGetChild(selfId, 1u, 1u, out NavigationDrawer? drawer, out ComponentId dId))
            {
                drawer = new NavigationDrawer
                {
                    IsOpen = true,
                    ChildContent = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) => _ = fb.Text(Style.Default, "DrawerItem"u8)),
                };
                dId = b.MountChild(selfId, 1u, 1u, drawer);
            }

            drawer.Unstyled = Unstyled;
            DrawerId = dId;
            b.RenderChild(drawer, dId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out BottomSheet? sheet, out ComponentId sId))
            {
                sheet = new BottomSheet
                {
                    IsVisible = true,
                    ChildContent = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) => _ = fb.Text(Style.Default, "SheetItem"u8)),
                };
                sId = b.MountChild(selfId, 2u, 1u, sheet);
            }

            sheet.Unstyled = Unstyled;
            SheetId = sId;
            b.RenderChild(sheet, sId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class CollapseRowsScene : RaviaComponent
    {
        public ComponentId DismissibleId { get; private set; }
        public ComponentId SwipeableId { get; private set; }
        public bool DismissibleFired { get; private set; }
        public bool SwipeableFired { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) });

            if (!b.TryGetChild(selfId, 1u, 1u, out Dismissible? dismiss, out ComponentId dId))
            {
                dismiss = new Dismissible
                {
                    Direction = DismissDirection.EndToStart,
                    CollapseOnDismiss = true,
                    OnDismissed = new RaviaCallback<SwipeEdge>(this, static (o, _) => ((CollapseRowsScene)o!).DismissibleFired = true),
                    ChildContent = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) => _ = fb.Box(Style.Default with { Height = Dimension.Px(44f), Width = Dimension.Percent(100f) })),
                };
                dId = b.MountChild(selfId, 1u, 1u, dismiss);
            }

            DismissibleId = dId;
            b.RenderChild(dismiss, dId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out SwipeableRow? swipe, out ComponentId sId))
            {
                swipe = new SwipeableRow
                {
                    FullSwipeEdges = SwipeDismissEdges.Trailing,
                    CollapseOnDismiss = true,
                    OnDismissed = new RaviaCallback<SwipeEdge>(this, static (o, _) => ((CollapseRowsScene)o!).SwipeableFired = true),
                    ChildContent = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) => _ = fb.Box(Style.Default with { Height = Dimension.Px(44f), Width = Dimension.Percent(100f) })),
                };
                sId = b.MountChild(selfId, 2u, 1u, swipe);
            }

            SwipeableId = sId;
            b.RenderChild(swipe, sId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class FourHoverControlsScene : RaviaComponent
    {
        public ComponentId DismissibleId { get; private set; }
        public ComponentId SwipeableId { get; private set; }
        public ComponentId PagerId { get; private set; }
        public ComponentId GridId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), GapRow = 8f, Padding = Edges.All(8f) });

            if (!b.TryGetChild(selfId, 1u, 1u, out Dismissible? dismiss, out ComponentId dId))
            {
                dismiss = new Dismissible
                {
                    Direction = DismissDirection.EndToStart,
                    ChildContent = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) => _ = fb.Box(Style.Default with { Height = Dimension.Px(44f), Width = Dimension.Percent(100f) })),
                };
                dId = b.MountChild(selfId, 1u, 1u, dismiss);
            }

            DismissibleId = dId;
            b.RenderChild(dismiss, dId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 2u, 1u, out SwipeableRow? swipe, out ComponentId sId))
            {
                swipe = new SwipeableRow
                {
                    FullSwipeEdges = SwipeDismissEdges.Trailing,
                    ChildContent = new RenderFragment(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _) => _ = fb.Box(Style.Default with { Height = Dimension.Px(44f), Width = Dimension.Percent(100f) })),
                };
                sId = b.MountChild(selfId, 2u, 1u, swipe);
            }

            SwipeableId = sId;
            b.RenderChild(swipe, sId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 3u, 1u, out PagerView? pager, out ComponentId pId))
            {
                pager = new PagerView
                {
                    PageCount = 2,
                    PageIndex = 0,
                    PageTemplate = new RenderFragment<int>(this, selfId, static (object _, scoped ref FrameBuilder fb, ComponentId _, uint _, in int _) => _ = fb.Box(Style.Default with { Height = Dimension.Px(80f), Width = Dimension.Percent(100f) })),
                };
                pId = b.MountChild(selfId, 3u, 1u, pager);
            }

            PagerId = pId;
            b.RenderChild(pager, pId, paramsChanged: true);

            if (!b.TryGetChild(selfId, 4u, 1u, out DataGrid? grid, out ComponentId gId))
            {
                grid = new DataGrid
                {
                    RowCount = 0,
                    ColumnCount = 1,
                    Style = StyleOverride.Empty.WithHeight(Dimension.Px(140f)),
                };
                gId = b.MountChild(selfId, 4u, 1u, grid);
            }

            GridId = gId;
            b.RenderChild(grid, gId, paramsChanged: true);

            b.CloseCol();
        }
    }

    private sealed class RangeSliderTypoScene : RaviaComponent
    {
        public ComponentId RangeSliderId { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenCol(Style.Default with { Width = Dimension.Percent(100f), Padding = Edges.All(8f) });

            if (!b.TryGetChild(selfId, 1u, 1u, out RangeSlider? slider, out ComponentId rId))
            {
                slider = new RangeSlider
                {
                    Min = 0.0,
                    Max = 100.0,
                    Start = 20.0,
                    End = 80.0,
                    ShowValueLabels = true,
                };
                rId = b.MountChild(selfId, 1u, 1u, slider);
            }

            RangeSliderId = rId;
            b.RenderChild(slider, rId, paramsChanged: true);

            b.CloseCol();
        }
    }
}
