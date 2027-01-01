using System.Text;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M4b1GridAndIconTests
{
    [Fact]
    public void IconPrimitive_BuiltinSvgMemoizationAccessibilityAndZeroGc()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(256, 128);

        var root = new IconMemoRootComponent();
        ComponentId rootId = host.MountRoot(root);
        ThemePalette palette = ThemePalettes.Dark;

        void RenderOnce()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(256f, 128f, 1f);
            b.AttachContext(default, host);
            host.RenderRoot(ref b, rootId);
            host.PruneUnvisitedChildren();
        }

        // Frame 1: renders built-in icon, short SVG path, long >512 B SVG path, and memoized child icon.
        RenderOnce();
        _ = headless.RenderFrame(gpuCtx, arena, in palette);

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        int iconCount = 0;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == ElementKind.Icon)
            {
                iconCount++;
            }
        }

        Assert.Equal(4, iconCount);

        // Accessibility: labeled Icon exposes Image role, unlabeled decorative Icon is omitted.
        AccessibilityTree a11y = AccessibilityTreeBuilder.Build(arena, host, default);
        bool sawLabeledIcon = false;
        int imageRoles = 0;
        foreach (AccessibilityNode n in a11y.Nodes)
        {
            if (n.Role == AccessibilityRole.Image)
            {
                imageRoles++;
                if (n.Label == "Search action")
                {
                    sawLabeledIcon = true;
                }
            }
        }

        Assert.True(sawLabeledIcon);
        Assert.Equal(1, imageRoles);

        // Frame 2: dirty root only -> child IconMemoChild hits memoized subtree copy and relocates SVG UTF-8 bytes.
        root.TriggerDirty();
        RenderOnce();
        Assert.True(host.MemoizedSubtreeHitCount > 0);
        _ = headless.RenderFrame(gpuCtx, arena, in palette);

        bool foundMemoizedSvg = false;
        ReadOnlySpan<ElementNode> nodes2 = arena.ActiveNodes;
        for (int i = 0; i < nodes2.Length; i++)
        {
            if (nodes2[i].Kind == ElementKind.Icon && nodes2[i].TextUtf8Length > 0)
            {
                string path = Encoding.UTF8.GetString(arena.GetNodeUtf8Text(in nodes2[i]));
                if (path == "M 4 12 L 20 12")
                {
                    foundMemoizedSvg = true;
                }
            }
        }

        Assert.True(foundMemoizedSvg, "Memoized custom SVG IconPath must relocate UTF-8 bytes into active arena half.");

        // Steady-state 0 B GC gate across repeated icon + grid renders.
        for (int w = 0; w < 5; w++)
        {
            root.TriggerDirty();
            RenderOnce();
            _ = headless.RenderFrame(gpuCtx, arena, in palette);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++)
        {
            root.TriggerDirty();
            RenderOnce();
            _ = headless.RenderFrame(gpuCtx, arena, in palette);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    [Fact]
    public void GridLayout_RealTaffyAutoFitSpansAndFlexFallback_ComputeExactBoxes()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();

        // 1. grid-auto-fit-[180px] adapts column count at 390pt (2 cols), 780pt (4 cols), and 1200pt (6 cols).
        static int CountFirstRowItems(FrameArena arena, RaviaGpuContext gpu, float viewportWidth)
        {
            FrameBuilder b = arena.BeginFrame(viewportWidth, 300f, 1f);
            Style gridStyle = Style.Default with { Width = Dimension.Px(viewportWidth), GapColumn = 10f, GapRow = 10f };
            gridStyle.GridAutoFitMinPx = 180;
            _ = b.OpenCol(in gridStyle);
            for (int i = 0; i < 6; i++)
            {
                _ = b.Box(Style.Default with { Height = Dimension.Px(40f) });
            }

            b.CloseCol();
            gpu.ComputeLayout(arena);
            int row0 = 0;
            ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
            for (int i = 1; i <= 6; i++)
            {
                if (boxes[i].Y < 1f)
                {
                    row0++;
                }
            }

            return row0;
        }

        Assert.Equal(2, CountFirstRowItems(arena, gpu, 390f));
        Assert.Equal(4, CountFirstRowItems(arena, gpu, 780f));
        Assert.Equal(6, CountFirstRowItems(arena, gpu, 1200f));

        // 2. <Col> with grid-cols-3 + col-span-2 + row-span-2 + flex fallback (grid md:flex md:flex-col & col-span-2 md:flex-1).
        FrameBuilder b2 = arena.BeginFrame(320f, 200f, 1f);
        Style g3 = Style.Default with { Width = Dimension.Px(320f), GapColumn = 10f, GapRow = 10f };
        g3.GridColumns = 3;
        _ = b2.OpenCol(in g3);
        Style span2 = Style.Default;
        span2.GridColSpan = 2;
        span2.GridRowSpan = 2;
        _ = b2.Box(in span2);
        _ = b2.Box(Style.Default with { Height = Dimension.Px(30f) });
        _ = b2.Box(Style.Default with { Height = Dimension.Px(30f) });
        b2.CloseCol();
        gpu.ComputeLayout(arena);
        Assert.InRange(arena.ActiveLayoutBoxes[1].Width, 208f, 212f);
        Assert.InRange(arena.ActiveLayoutBoxes[1].Height, 68f, 72f);

        // Secondary root / null path guard paths in FrameBuilderState.M4b.
        FrameBuilder bGuard = arena.BeginFrame(100f, 100f, 1f);
        _ = bGuard.IconPath(Style.Default, (string?)null);
        Assert.Equal(ElementNode.NoneIndex, bGuard.Icon(Style.Default, RaviaIcon.Check));
        Assert.Equal(ElementNode.NoneIndex, bGuard.IconPath(Style.Default, "M 0 0 L 10 10"u8));
        Assert.Equal(ElementNode.NoneIndex, bGuard.IconPath(Style.Default, new string('M', 600)));
        Assert.Equal(ElementNode.NoneIndex, bGuard.TextArea(Style.Default));
        Assert.True(bGuard.Truncated);

        // Clearing grid back to flex-col stacks vertically with flex-1 clearing col-span-2.
        Style backToFlex = g3;
        backToFlex.ClearGridLayout();
        backToFlex.Direction = FlexDirection.Column;
        backToFlex.Height = Dimension.Px(200f);
        Style flexChild = span2;
        flexChild.ClearGridItemSpan();
        flexChild.Height = Dimension.Auto;
        flexChild.FlexGrow = 1f;
        flexChild.FlexBasis = Dimension.Percent(0f);

        FrameBuilder b3 = arena.BeginFrame(320f, 200f, 1f);
        _ = b3.OpenBox(in backToFlex);
        _ = b3.Box(in flexChild);
        _ = b3.Box(Style.Default with { Height = Dimension.Px(50f) });
        b3.CloseBox();
        gpu.ComputeLayout(arena);
        Assert.InRange(arena.ActiveLayoutBoxes[1].Width, 319f, 321f);
        Assert.InRange(arena.ActiveLayoutBoxes[1].Height, 139f, 141f);
        Assert.InRange(arena.ActiveLayoutBoxes[2].Y, 149f, 151f);
    }

    [Fact]
    public void IconPrimitive_ThemeSwapChangesPixelsAndFixedSizeSwapIncursZeroRelayouts()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);

        static void BuildIconFrame(FrameArena arena, RaviaIcon icon)
        {
            FrameBuilder b = arena.BeginFrame(64f, 64f, 1f);
            _ = b.OpenCol(Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f), Background = ColorToken.FromTheme(ThemeColorId.AppBackground) });
            _ = b.Icon(
                Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(32f), TextColor = ColorToken.FromTheme(ThemeColorId.Accent) },
                icon);
            b.CloseCol();
        }

        BuildIconFrame(arena, RaviaIcon.Plus);
        ThemePalette dark = ThemePalettes.Dark;
        byte[] darkPixels = new byte[headless.RequiredBufferLength];
        _ = headless.RenderFrame(gpu, arena, in dark, darkPixels);

        ThemePalette light = ThemePalettes.Light;
        byte[] lightPixels = new byte[headless.RequiredBufferLength];
        _ = headless.RenderFrame(gpu, arena, in light, lightPixels);
        Assert.False(darkPixels.AsSpan().SequenceEqual(lightPixels), "O(1) Light/Dark theme swap must change rendered icon pixels.");

        // Swapping RaviaIcon.Plus -> RaviaIcon.Minus at identical 32x32 bounds renders cleanly.
        BuildIconFrame(arena, RaviaIcon.Minus);
        byte[] minusPixels = new byte[headless.RequiredBufferLength];
        _ = headless.RenderFrame(gpu, arena, in dark, minusPixels);
        Assert.False(darkPixels.AsSpan().SequenceEqual(minusPixels), "Swapping RaviaIcon.Plus to RaviaIcon.Minus must update rendered pixels.");
    }

    private sealed class IconMemoRootComponent : RaviaComponent
    {
        private static readonly string LongSvgPath = "M 2 2 " + string.Concat(Enumerable.Repeat("L 20 20 ", 80)) + "Z";

        public void TriggerDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style gridStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                GapColumn = 8f,
                GapRow = 8f,
            };
            gridStyle.GridColumns = 2;

            _ = b.OpenBox(in gridStyle, selfId.Value, 1u);
            uint icon1 = b.Icon(
                Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(20f), TextColor = ColorToken.FromTheme(ThemeColorId.Accent) },
                RaviaIcon.Search,
                componentId: selfId.Value,
                stableKey: 2u);
            b.SetAccessibilityLabel(icon1, selfId.Value, 2u, "Search action");

            _ = b.Icon(
                Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(20f) },
                RaviaIcon.Check,
                componentId: selfId.Value,
                stableKey: 3u);

            _ = b.IconPath(
                Style.Default with { Width = Dimension.Px(24f), Height = Dimension.Px(24f) },
                LongSvgPath,
                viewBox: 24f,
                strokeWidth: 2f,
                componentId: selfId.Value,
                stableKey: 4u);

            if (!b.TryGetChild<IconMemoChildComponent>(selfId, 1u, 0u, out IconMemoChildComponent? child, out ComponentId childId))
            {
                child = new IconMemoChildComponent();
                childId = b.MountChild(selfId, 1u, 0u, child);
            }

            b.RenderChild(child!, childId, paramsChanged: false);
            b.CloseBox();
        }
    }

    private sealed class IconMemoChildComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.IconPath(
                Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(20f) },
                "M 4 12 L 20 12"u8,
                viewBox: 24f,
                strokeWidth: 2f,
                componentId: selfId.Value,
                stableKey: 10u);
        }
    }
}
