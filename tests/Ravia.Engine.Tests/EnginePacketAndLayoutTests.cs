using Ravia.Gpu;
using Xunit;

namespace Ravia.Engine.Tests;

[Collection("EngineHeadlessAndZeroGc")]
public sealed unsafe class EnginePacketAndLayoutTests
{
    [Fact]
    public void EngineConsumer_ComputesFlexboxGridRtlAndOverlayLayout_Headless()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();

        // Frame 1: Row with fixed child (anchoring an overlay portal) and flex-grow sibling.
        FrameBuilder b = arena.BeginFrame(400f, 200f, 1.5f);
        uint root = b.OpenRow(Style.Default with
        {
            Width = Dimension.Px(400f),
            Height = Dimension.Px(200f),
            Padding = Edges.All(10f),
            GapColumn = 20f,
        });
        uint left = b.OpenBox(Style.Default with
        {
            Width = Dimension.Px(80f),
            Height = Dimension.Px(40f),
            Background = ColorToken.FromRgba(0x22, 0x44, 0x66, 0xFF),
        });
        uint overlay = b.OpenOverlay(
            Style.Default with
            {
                Width = Dimension.Px(60f),
                Height = Dimension.Px(30f),
            },
            placement: OverlayPlacement.BottomStart,
            offsetPx: 4);
        b.CloseOverlay();
        b.CloseBox();
        uint right = b.Box(Style.Default with
        {
            FlexGrow = 1f,
            Height = Dimension.Px(40f),
            Background = ColorToken.FromRgba(0x66, 0x44, 0x22, 0xFF),
        });
        b.CloseRow();

        ctx.ComputeLayout(arena);
        ulong solvesAfterFirst = ctx.LayoutSolveCount;
        Assert.Equal(1UL, solvesAfterFirst);

        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        Assert.Equal(400f, boxes[(int)root].Width, precision: 2);
        Assert.Equal(10f, boxes[(int)left].X, precision: 2);
        Assert.Equal(10f, boxes[(int)left].Y, precision: 2);
        // Right width = 400 - 20(padding) - 80(left) - 20(gap) = 280
        Assert.Equal(110f, boxes[(int)right].X, precision: 2);
        Assert.Equal(280f, boxes[(int)right].Width, precision: 2);
        // Overlay anchored below left (10, 10, 80x40) with 4px offset -> (10, 54)
        Assert.Equal(10f, boxes[(int)overlay].X, precision: 2);
        Assert.Equal(54f, boxes[(int)overlay].Y, precision: 2);

        // Frame 2: Visual-only color update MUST hit LayoutCache (0 additional solves).
        b = arena.BeginFrame(400f, 200f, 1.5f);
        _ = b.OpenRow(Style.Default with
        {
            Width = Dimension.Px(400f),
            Height = Dimension.Px(200f),
            Padding = Edges.All(10f),
            GapColumn = 20f,
        });
        _ = b.OpenBox(Style.Default with
        {
            Width = Dimension.Px(80f),
            Height = Dimension.Px(40f),
            Background = ColorToken.FromRgba(0xAA, 0xBB, 0xCC, 0xFF),
        });
        _ = b.OpenOverlay(
            Style.Default with
            {
                Width = Dimension.Px(60f),
                Height = Dimension.Px(30f),
            },
            placement: OverlayPlacement.BottomStart,
            offsetPx: 4);
        b.CloseOverlay();
        b.CloseBox();
        _ = b.Box(Style.Default with
        {
            FlexGrow = 1f,
            Height = Dimension.Px(40f),
            Background = ColorToken.FromRgba(0xCC, 0xBB, 0xAA, 0xFF),
        });
        b.CloseRow();

        ctx.ComputeLayout(arena);
        Assert.Equal(solvesAfterFirst, ctx.LayoutSolveCount);

        // Frame 3: RTL frame flips child order and overlay alignment -> forces solve #2.
        arena.SetDefaultRtl(true);
        b = arena.BeginFrame(400f, 200f, 1.5f);
        _ = b.OpenRow(Style.Default with
        {
            Width = Dimension.Px(400f),
            Height = Dimension.Px(200f),
            Padding = Edges.All(10f),
            GapColumn = 20f,
        });
        uint rtlLeft = b.OpenBox(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) });
        uint rtlOverlay = b.OpenOverlay(
            Style.Default with
            {
                Width = Dimension.Px(60f),
                Height = Dimension.Px(30f),
            },
            placement: OverlayPlacement.BottomStart,
            offsetPx: 4);
        b.CloseOverlay();
        b.CloseBox();
        uint rtlRight = b.Box(Style.Default with { FlexGrow = 1f, Height = Dimension.Px(40f) });
        b.CloseRow();

        ctx.ComputeLayout(arena);
        Assert.Equal(solvesAfterFirst + 1UL, ctx.LayoutSolveCount);
        ReadOnlySpan<LayoutBox> rtlBoxes = arena.ActiveLayoutBoxes;
        Assert.True(rtlBoxes[(int)rtlLeft].X > rtlBoxes[(int)rtlRight].X);
        float rtlAnchorRight = rtlBoxes[(int)rtlLeft].X + rtlBoxes[(int)rtlLeft].Width;
        Assert.Equal(rtlAnchorRight, rtlBoxes[(int)rtlOverlay].X + rtlBoxes[(int)rtlOverlay].Width, precision: 2);

        // Frame 4: 2-column CSS Grid with column span + per-side borders -> forces solve #3.
        arena.SetDefaultRtl(false);
        b = arena.BeginFrame(400f, 200f, 1.5f);
        Style gridStyle = Style.Default with
        {
            Width = Dimension.Px(220f),
            Height = Dimension.Px(120f),
            GapColumn = 10f,
            GapRow = 10f,
        };
        gridStyle.GridColumns = 2;
        uint gridRoot = b.OpenBox(in gridStyle);
        StyleOverride perSideBorders = StyleOverride.Empty
            .WithBorderTop(2f)
            .WithBorderRight(4f)
            .WithBorderBottom(6f)
            .WithBorderLeft(8f);
        b.ApplyStyleOverrideLayout(gridRoot, in perSideBorders);
        Style spanStyle = Style.Default with { Height = Dimension.Px(30f) };
        spanStyle.GridColSpan = 2;
        uint gridBanner = b.Box(in spanStyle);
        uint gridCellA = b.Box(Style.Default with { Height = Dimension.Px(40f) });
        uint gridCellB = b.Box(Style.Default with { Height = Dimension.Px(40f) });
        b.CloseBox();

        ctx.ComputeLayout(arena);
        Assert.Equal(solvesAfterFirst + 2UL, ctx.LayoutSolveCount);
        ReadOnlySpan<LayoutBox> gridBoxes = arena.ActiveLayoutBoxes;
        Assert.Equal(220f, gridBoxes[(int)gridRoot].Width, precision: 2);
        // Inner width = 220 - 8(left border) - 4(right border) = 208; banner spans both columns.
        Assert.Equal(8f, gridBoxes[(int)gridBanner].X, precision: 2);
        Assert.Equal(2f, gridBoxes[(int)gridBanner].Y, precision: 2);
        Assert.Equal(208f, gridBoxes[(int)gridBanner].Width, precision: 2);
        // Row 2 cells split 208 - 10(gap) = 198 -> 99px each.
        Assert.Equal(99f, gridBoxes[(int)gridCellA].Width, precision: 2);
        Assert.Equal(99f, gridBoxes[(int)gridCellB].Width, precision: 2);
        Assert.True(gridBoxes[(int)gridCellB].X > gridBoxes[(int)gridCellA].X);
    }

    [Fact]
    public void EngineConsumer_RejectsNullAndInvalidPackets_SafelyWithoutCrashing()
    {
        using var ctx = new RaviaGpuContext();

        Assert.Equal(RaviaStatus.NullPointer, NativeMethods.LayoutCompute(nint.Zero, null));
        Assert.Equal(RaviaStatus.NullPointer, NativeMethods.LayoutCompute(ctx.Handle, null));

        FramePacket bad = default;
        bad.NodeCount = 1;
        bad.RootNodeIndex = 99;
        Assert.Equal(RaviaStatus.InvalidArgument, NativeMethods.LayoutCompute(ctx.Handle, &bad));

        bad.LogicalWidth = 100f;
        bad.LogicalHeight = 100f;
        bad.DpiScale = 1f;
        Assert.Equal(RaviaStatus.NullPointer, NativeMethods.LayoutCompute(ctx.Handle, &bad));

        ElementNode node = default;
        LayoutBox box = default;
        bad.Nodes = &node;
        bad.LayoutBoxesOut = &box;
        Assert.Equal(RaviaStatus.InvalidPacket, NativeMethods.LayoutCompute(ctx.Handle, &bad));
    }

    [Fact]
    public void EngineConsumer_HeadlessLayoutSteadyState_AllocatesZeroManagedBytes()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();

        static void BuildAndSolve(FrameArena a, RaviaGpuContext c, float width)
        {
            FrameBuilder fb = a.BeginFrame(320f, 200f, 1.5f);
            _ = fb.OpenCol(Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
                GapRow = 8f,
            });
            _ = fb.Box(Style.Default with { Width = Dimension.Px(width), Height = Dimension.Px(32f) });
            _ = fb.Text(Style.Default with { FontSize = 14f }, "Engine consumer steady-state"u8);
            fb.CloseCol();
            c.ComputeLayout(a);
        }

        // Warmup both ping-pong halves and native layout/text caches.
        for (int i = 0; i < 4; i++)
        {
            BuildAndSolve(arena, ctx, 120f + i);
        }

        // Measure 20 steady-state frames (alternating cache-hit and full re-solve): must allocate 0 bytes.
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            BuildAndSolve(arena, ctx, 140f);
            BuildAndSolve(arena, ctx, 140f + (i % 2));
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    [Fact]
    public void EngineConsumer_ImageNaturalDimensionsAndRelease_InvalidatesLayoutCache()
    {
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();

        // Stage a 4x2 straight-alpha RGBA8 image (2:1 natural aspect ratio).
        byte[] pixels = new byte[4 * 2 * 4];
        Array.Fill(pixels, (byte)0xFF);
        ImageHandle handle = ctx.StageRawRgba8(pixels, 4u, 2u);
        Assert.True(handle.IsValid);

        static LayoutBox SolveImage(RaviaGpuContext c, ImageHandle h)
        {
            ElementNode* nodes = stackalloc ElementNode[2];
            LayoutBox* boxes = stackalloc LayoutBox[2];
            nodes[0] = new ElementNode
            {
                Kind = ElementKind.Container,
                FirstChildIndex = 1u,
                NextSiblingIndex = ElementNode.NoneIndex,
                ChildCount = 1u,
                OverlayAnchorIndex = ElementNode.NoneIndex,
                Style = Style.Default with
                {
                    Direction = FlexDirection.Column,
                    Width = Dimension.Px(200f),
                    Height = Dimension.Px(200f),
                    AlignItems = AlignItems.FlexStart,
                },
            };
            nodes[1] = new ElementNode
            {
                Kind = ElementKind.Image,
                FirstChildIndex = ElementNode.NoneIndex,
                NextSiblingIndex = ElementNode.NoneIndex,
                OverlayAnchorIndex = ElementNode.NoneIndex,
                ImageHandle = h,
                Style = Style.Default with
                {
                    Width = Dimension.Px(100f),
                    Height = Dimension.Auto,
                },
            };
            FramePacket packet = new()
            {
                Nodes = nodes,
                LayoutBoxesOut = boxes,
                NodeCount = 2u,
                RootNodeIndex = 0u,
                LogicalWidth = 200f,
                LogicalHeight = 200f,
                DpiScale = 1f,
                OsTextScale = 1f,
            };
            Assert.Equal(RaviaStatus.Ok, NativeMethods.LayoutCompute(c.Handle, &packet));
            return boxes[1];
        }

        LayoutBox liveBox = SolveImage(ctx, handle);
        Assert.Equal(100f, liveBox.Width, precision: 2);
        Assert.Equal(50f, liveBox.Height, precision: 2);
        ulong solvesAfterLive = ctx.LayoutSolveCount;

        // Repeat with identical handle -> cache reuse.
        _ = SolveImage(ctx, handle);
        Assert.Equal(solvesAfterLive, ctx.LayoutSolveCount);

        // Release handle -> natural dimensions become None -> cache invalidates & height collapses to 0.
        ctx.ReleaseImage(handle);
        LayoutBox staleBox = SolveImage(ctx, handle);
        Assert.Equal(solvesAfterLive + 1UL, ctx.LayoutSolveCount);
        Assert.Equal(0f, staleBox.Height, precision: 2);
    }
}
