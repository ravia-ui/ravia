using Ravia.Gpu;
using Xunit;

namespace Ravia.Rendering.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAW3CanvasVectorTests
{
    private sealed class VectorFeatureCanvas : RaviaComponent
    {
        private readonly CanvasPath _curvePath = new();
        private readonly CanvasPath _starPath = CanvasPath.ParseSvg(
            "M 50 5 L 61 38 L 96 38 L 68 58 L 79 92 L 50 71 L 21 92 L 32 58 L 4 38 L 39 38 Z");
        private readonly CanvasPath _arcPath = new();

        public int FrameCounter { get; set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(220f),
                Background = ColorToken.FromRgba(32, 42, 64, 255),
            };
            CanvasDrawContext ctx = b.BeginCanvas(in canvasStyle, out uint nodeIdx, out float w, out float h, selfId.Value, 10u);
            if (w > 0f && h > 0f)
            {
                // 1. Gradient rounded rect + gradient oval (native FrameExtrasTable)
                GradientSpec bgGrad = GradientSpec.Linear(
                    90f,
                    ColorToken.FromRgba(40, 80, 200, 255),
                    ColorToken.FromRgba(180, 50, 140, 255));
                ctx.FillRoundedRectGradient(8f, 8f, 120f, 60f, 10f, in bgGrad);

                GradientSpec ovalGrad = GradientSpec.Radial(
                    ColorToken.FromRgba(255, 240, 100, 255),
                    ColorToken.FromRgba(240, 70, 30, 255));
                ctx.FillOvalGradient(140f, 8f, 70f, 60f, in ovalGrad);

                // 2. Bezier cubic + quad + arc path with theme-dependent fill & dashed stroke
                _curvePath.Clear();
                _curvePath.MoveTo(16f, 130f);
                _curvePath.CubicTo(40f, 75f, 100f, 75f, 124f, 130f);
                _curvePath.QuadTo(70f, 165f, 16f, 130f);
                _curvePath.Close();
                ctx.FillPath(_curvePath, ColorToken.FromTheme(ThemeColorId.Accent), CanvasFillRule.NonZero, opacity: 0.95f);
                ctx.StrokePath(
                    _curvePath,
                    strokeWidth: 3f,
                    color: ColorToken.FromRgba(255, 255, 255, 255),
                    cap: CanvasLineCap.Round,
                    join: CanvasLineJoin.Round,
                    dashLength: 6f,
                    gapLength: 3f);

                _arcPath.Clear();
                _arcPath.MoveTo(150f, 110f);
                _arcPath.ArcTo(24f, 18f, 0f, largeArc: true, sweep: true, 198f, 110f);
                ctx.StrokePath(_arcPath, 4f, ColorToken.FromRgba(80, 245, 180, 255), CanvasLineCap.Square, CanvasLineJoin.Bevel);

                // 3. Origin-conjugated PushTransform + parsed SVG star + premultiplied blend modes
                CanvasTransform starXf = CanvasTransform.Translate(210f, 10f).Rotate(0.15f);
                ctx.PushTransform(in starXf);
                ctx.FillPath(_starPath, ColorToken.FromRgba(255, 210, 60, 255), blendMode: CanvasBlendMode.Screen);
                ctx.PopTransform();

                // Overlapping premultiplied Multiply and Plus blend regions
                ctx.FillRect(220f, 115f, 40f, 40f, ColorToken.FromRgba(200, 120, 80, 255));
                ctx.FillRect(220f, 115f, 40f, 40f, ColorToken.FromRgba(128, 255, 128, 255), blendMode: CanvasBlendMode.Multiply);

                ctx.FillRect(268f, 115f, 40f, 40f, ColorToken.FromRgba(80, 90, 100, 255));
                ctx.FillRect(268f, 115f, 40f, 40f, ColorToken.FromRgba(100, 110, 120, 255), blendMode: CanvasBlendMode.Plus);

                // 4. Zero-GC interpolated UTF-8 DrawText
                ctx.DrawText(
                    16f,
                    180f,
                    maxWidth: 280f,
                    fontSizePx: 16f,
                    color: ColorToken.FromRgba(255, 255, 255, 255),
                    text: $"Frame #{FrameCounter} · Segs {_curvePath.SegmentCount}");
            }

            b.CommitCanvasCommands(nodeIdx, ctx);
            b.EndCanvas();
        }
    }

    private static void RenderMountedRoot(
        ComponentHost host,
        ComponentId rootId,
        FrameArena arena,
        float width,
        float height)
    {
        host.BeginRenderFrame();
        InteractionSnapshot empty = default;
        FrameBuilder b = arena.BeginFrame(width, height, 1f, in empty, host);
        host.RenderRoot(ref b, rootId);
        host.PruneUnvisitedChildren();
    }

    [Fact]
    public void Canvas_BezierPath_Gradient_Blend_Text_ZeroGc_And_Pixels()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(320, 220);
        var host = new ComponentHost();
        var root = new VectorFeatureCanvas();
        ComponentId rootId = host.MountRoot(root);

        ThemePalette lightPalette = ThemePalettes.Light;
        byte[] lightPixels = new byte[320 * 220 * 4];

        // Warm up caches and glyph atlas.
        for (int i = 0; i < 3; i++)
        {
            host.MarkComponentDirty(rootId);
            RenderMountedRoot(host, rootId, arena, 320f, 220f);
            _ = headless.RenderFrame(gpu, arena, in lightPalette, lightPixels);
        }

        // Verify Multiply region at (240, 135): (200 * 128 / 255 ~= 100, 120 * 255 / 255 = 120, 80 * 128 / 255 ~= 40)
        int mulIdx = ((135 * 320) + 240) * 4;
        Assert.InRange(lightPixels[mulIdx], 85, 118);
        Assert.InRange(lightPixels[mulIdx + 1], 108, 132);
        Assert.InRange(lightPixels[mulIdx + 2], 30, 55);

        // Verify Plus region at (288, 135): (80+100=180, 90+110=200, 100+120=220)
        int plusIdx = ((135 * 320) + 288) * 4;
        Assert.InRange(lightPixels[plusIdx], 168, 192);
        Assert.InRange(lightPixels[plusIdx + 1], 188, 212);
        Assert.InRange(lightPixels[plusIdx + 2], 208, 232);

        // Verify gradient rect has horizontal variation between x=20 and x=115 at y=36.
        int gLeft = ((36 * 320) + 20) * 4;
        int gRight = ((36 * 320) + 115) * 4;
        Assert.True(lightPixels[gRight] > lightPixels[gLeft] + 40, "Linear gradient should vary across rect width.");

        // Verify DrawText emitted lit white pixels in text band y in [180..205].
        int brightTextPixels = 0;
        for (int y = 180; y < 205; y++)
        {
            for (int x = 16; x < 200; x++)
            {
                int idx = ((y * 320) + x) * 4;
                if (lightPixels[idx] > 200 && lightPixels[idx + 1] > 200 && lightPixels[idx + 2] > 200)
                {
                    brightTextPixels++;
                }
            }
        }

        Assert.True(brightTextPixels > 25, $"Expected DrawText glyphs to render bright pixels, got {brightTextPixels}.");

        // Verify O(1) Light -> Dark theme swap refreshes theme-colored vector path pixels.
        ThemePalette customDark = ThemePalettes.Dark;
        customDark.SetColor(ThemeColorId.Accent, new ThemeColorRgba(0.1f, 0.95f, 0.25f, 1f));
        byte[] darkPixels = new byte[320 * 220 * 4];
        host.MarkComponentDirty(rootId);
        RenderMountedRoot(host, rootId, arena, 320f, 220f);
        _ = headless.RenderFrame(gpu, arena, in customDark, darkPixels);

        // Sample interior of theme-filled curve path at (70, 120).
        int pathIdx = ((120 * 320) + 70) * 4;
        Assert.True(
            darkPixels[pathIdx] != lightPixels[pathIdx] ||
            darkPixels[pathIdx + 1] != lightPixels[pathIdx + 1] ||
            darkPixels[pathIdx + 2] != lightPixels[pathIdx + 2],
            "Theme swap must refresh theme-colored VectorCanvasCache path pixels.");

        // Verify 0 B steady-state GC over 60 rendered frames.
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++)
        {
            root.FrameCounter = i;
            host.MarkComponentDirty(rootId);
            RenderMountedRoot(host, rootId, arena, 320f, 220f);
            _ = headless.RenderFrame(gpu, arena, in customDark);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    private sealed class MemoizedCanvasChild : RaviaComponent
    {
        private readonly CanvasPath _tri = CanvasPath.ParseSvg("M 20 80 L 70 15 L 120 80 Z");

        public int RenderCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            Style s = Style.Default with { Width = Dimension.Px(160f), Height = Dimension.Px(120f) };
            CanvasDrawContext ctx = b.BeginCanvas(in s, out uint nodeIdx, out float w, out float h, selfId.Value, 50u);
            if (w > 0f && h > 0f)
            {
                GradientSpec g = GradientSpec.Linear(90f, ColorToken.FromRgba(240, 80, 60, 255), ColorToken.FromRgba(60, 140, 250, 255));
                ctx.FillPath(_tri, in g);
                ctx.DrawText(12f, 92f, 140f, 14f, ColorToken.FromRgba(255, 255, 255, 255), "MemoCanvas"u8);
            }

            b.CommitCanvasCommands(nodeIdx, ctx);
            b.EndCanvas();
        }
    }

    private sealed class MemoizationHostRoot : RaviaComponent
    {
        private readonly CanvasPath _shiftPath = CanvasPath.ParseSvg("M 0 0 L 10 10 Z");

        public bool ShiftSiblingOffsets { get; set; }
        public MemoizedCanvasChild? Child { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Px(220f),
                Height = Dimension.Px(200f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromRgba(20, 24, 34, 255),
            };
            _ = b.OpenCol(in rootStyle, selfId.Value, 1u);

            // Sibling prefix shifts Utf8Bytes, Gradients, and CanvasPoints offsets when toggled!
            if (ShiftSiblingOffsets)
            {
                Style txtStyle = Style.Default with
                {
                    Height = Dimension.Px(20f),
                    FontSize = 12f,
                    TextColor = ColorToken.FromRgba(200, 200, 200, 255),
                };
                _ = b.Text(in txtStyle, "Prefix UTF-8 bytes shifting slab offset!"u8, selfId.Value, 2u);

                Style preCanvas = Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(20f) };
                CanvasDrawContext preCtx = b.BeginCanvas(in preCanvas, out uint preNode, out _, out _, selfId.Value, 3u);
                GradientSpec shiftGrad = GradientSpec.Linear(45f, ColorToken.FromRgba(10, 20, 30, 255), ColorToken.FromRgba(40, 50, 60, 255));
                preCtx.FillRectGradient(0f, 0f, 20f, 10f, in shiftGrad);
                preCtx.FillPath(_shiftPath, ColorToken.FromRgba(90, 90, 90, 255));
                b.CommitCanvasCommands(preNode, preCtx);
                b.EndCanvas();
            }

            bool mounted = b.TryGetChild(selfId, 100u, 1u, out MemoizedCanvasChild? child, out ComponentId childId);
            if (!mounted || child is null)
            {
                child = new MemoizedCanvasChild();
                childId = b.MountChild(selfId, 100u, 1u, child);
            }

            Child = child;
            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseCol();
        }
    }

    [Fact]
    public void Canvas_Vector_And_Text_SubtreeMemoization_RebasesOffsets()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(220, 200);
        var host = new ComponentHost();
        var root = new MemoizationHostRoot();
        ComponentId rootId = host.MountRoot(root);
        ThemePalette palette = ThemePalettes.Dark;
        byte[] beforeShiftPixels = new byte[220 * 200 * 4];
        byte[] afterShiftPixels = new byte[220 * 200 * 4];

        // Frame 1 & 2: initial layout + canvas settle.
        RenderMountedRoot(host, rootId, arena, 220f, 200f);
        _ = headless.RenderFrame(gpu, arena, in palette, beforeShiftPixels);
        host.MarkComponentDirty(rootId);
        RenderMountedRoot(host, rootId, arena, 220f, 200f);
        _ = headless.RenderFrame(gpu, arena, in palette, beforeShiftPixels);

        int rendersBeforeShift = root.Child!.RenderCount;
        Assert.Equal((uint)"MemoCanvas"u8.Length, arena.Utf8ByteCount);

        // Frame 3: turn on prefix sibling shifting UTF-8, GradientSpec, and CanvasPoints while MemoizedCanvasChild is memoized!
        root.ShiftSiblingOffsets = true;
        host.MarkComponentDirty(rootId);
        RenderMountedRoot(host, rootId, arena, 220f, 200f);

        // Child must NOT have re-rendered (memoized hit!).
        Assert.Equal(rendersBeforeShift, root.Child.RenderCount);

        // Exact UTF-8 byte count: prefix + "MemoCanvas" with ZERO double-copy.
        uint expectedUtf8 = (uint)("Prefix UTF-8 bytes shifting slab offset!"u8.Length + "MemoCanvas"u8.Length);
        Assert.Equal(expectedUtf8, arena.Utf8ByteCount);

        // Must pass Rust ABI validation and render cleanly with identical child pixels (shifted down by 40px).
        _ = headless.RenderFrame(gpu, arena, in palette, afterShiftPixels);

        int matchingPixels = 0;
        for (int y = 20; y < 105; y++)
        {
            for (int x = 15; x < 130; x++)
            {
                int srcIdx = ((y * 220) + x) * 4;
                int dstIdx = (((y + 40) * 220) + x) * 4;
                if (beforeShiftPixels[srcIdx] == afterShiftPixels[dstIdx] &&
                    beforeShiftPixels[srcIdx + 1] == afterShiftPixels[dstIdx + 1] &&
                    beforeShiftPixels[srcIdx + 2] == afterShiftPixels[dstIdx + 2])
                {
                    matchingPixels++;
                }
            }
        }

        Assert.Equal(85 * 115, matchingPixels);
    }

    [Fact]
    public void CanvasPath_AtomicOverflow_And_SvgParser_Contract()
    {
        // Verify SVG parser supports M/m/L/l/H/h/V/v/Q/q/T/t/C/c/S/s/A/a/Z/z including compact arc flags.
        var path = new CanvasPath();
        Assert.True(CanvasPath.TryParseSvg("M 0 0 l 10 0 H 20 V 10 q 5 5 10 0 t 10 0 c 2 4 6 4 8 0 s 6 -4 8 0 a 10 10 0 0120 0 z", path));
        Assert.True(path.SegmentCount >= 9);

        // Verify atomic verb overflow never emits partial verb packets into FrameArena.
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        var hugePath = new CanvasPath();
        hugePath.MoveTo(0f, 0f);
        for (int i = 0; i < 3000; i++)
        {
            hugePath.CubicTo(1f, 2f, 3f, 4f, 5f, 6f); // 4 packets each => 12,002 > MaxCanvasPoints(8192)
        }

        FrameBuilder b = arena.BeginFrame(200f, 200f, 1f);
        Style s = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(200f) };
        CanvasDrawContext ctx = b.BeginCanvas(in s, out uint nodeIdx, out _, out _, 1u, 1u);
        CanvasPath small = CanvasPath.ParseSvg("M 0 0 L 20 20 L 0 20 Z");
        ctx.FillPath(small, ColorToken.FromRgba(255, 0, 0, 255));
        uint cmdsBeforeOverflow = ctx.EmittedCommandCount;
        ctx.FillPath(hugePath, ColorToken.FromRgba(0, 255, 0, 255));
        Assert.True(ctx.Truncated);
        Assert.Equal(cmdsBeforeOverflow, ctx.EmittedCommandCount);
        b.CommitCanvasCommands(nodeIdx, ctx);
        b.EndCanvas();

        // Resulting packet must pass Rust ABI validator cleanly (no partial verb stream!).
        gpu.ComputeLayout(arena);
    }

    [Fact]
    public void DefaultCanvasDrawContext_NeverCrashesOrWipesFrameArena()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        FrameBuilder b = arena.BeginFrame(200f, 200f, 1f);
        Style rootStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(200f) };
        _ = b.OpenCol(in rootStyle, 1u, 1u);
        Style txtStyle = Style.Default with { FontSize = 14f, TextColor = ColorToken.FromRgba(255, 255, 255, 255) };
        _ = b.Text(in txtStyle, "Preserved UTF-8"u8, 1u, 2u);

        uint utf8Before = arena.Utf8ByteCount;
        Assert.Equal((uint)"Preserved UTF-8"u8.Length, utf8Before);

        // Exercise default (inactive) CanvasDrawContext — simulates MaxNodes overflow or skipped subtree.
        CanvasDrawContext inactive = default;
        CanvasTransform xf = CanvasTransform.Translate(10f, 10f);
        inactive.PushTransform(in xf);
        inactive.PushClipRect(0f, 0f, 50f, 50f);
        inactive.FillRect(0f, 0f, 20f, 20f, ColorToken.FromRgba(255, 0, 0, 255));
        inactive.DrawPolyline([new CanvasPoint(0f, 0f), new CanvasPoint(10f, 10f)], 2f, ColorToken.FromRgba(255, 0, 0, 255));
        inactive.FillPath(CanvasPath.ParseSvg("M 0 0 L 10 10 Z"), ColorToken.FromRgba(0, 255, 0, 255));
        inactive.PopClip();
        inactive.PopTransform();
        Assert.True(inactive.Truncated);

        b.CommitCanvasCommands(ElementNode.NoneIndex, inactive);
        b.CloseCol();

        // Prior UTF-8 slab bytes must NOT be wiped to 0!
        Assert.Equal(utf8Before, arena.Utf8ByteCount);
        gpu.ComputeLayout(arena);
    }

    [Fact]
    public void CanvasDrawContext_DeepOverflowTransformsAndClips_NeverPopOuterFrame()
    {
        using var arena = new FrameArena();
        using var gpu = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(120, 120);
        ThemePalette palette = ThemePalettes.Dark;
        byte[] rgba = new byte[120 * 120 * 4];

        FrameBuilder b = arena.BeginFrame(120f, 120f, 1f);
        Style s = Style.Default with
        {
            Width = Dimension.Px(120f),
            Height = Dimension.Px(120f),
            Background = ColorToken.FromRgba(10, 10, 10, 255),
        };
        CanvasDrawContext ctx = b.BeginCanvas(in s, out uint nodeIdx, out _, out _, 1u, 1u);

        // Push outer translation (+60, +60).
        CanvasTransform outerXf = CanvasTransform.Translate(60f, 60f);
        ctx.PushTransform(in outerXf);

        // Push 20 nested identity transforms (> MaxCanvasTransformDepth = 16 -> 5 rejected pushes!).
        CanvasTransform idXf = CanvasTransform.Identity;
        for (int i = 0; i < 20; i++)
        {
            ctx.PushTransform(in idXf);
        }

        Assert.True(ctx.Truncated);

        // Pop all 20 inner transforms — must NOT pop outerXf!
        for (int i = 0; i < 20; i++)
        {
            ctx.PopTransform();
        }

        // Also test > MaxCanvasClipDepth clip overflow pairing.
        ctx.PushClipRect(0f, 0f, 60f, 60f);
        for (int i = 0; i < 12; i++)
        {
            ctx.PushClipRect(0f, 0f, 60f, 60f);
        }

        for (int i = 0; i < 12; i++)
        {
            ctx.PopClip();
        }

        // Draw a 20x20 red square at local (0, 0): MUST appear at (60..80, 60..80), NOT (0..20, 0..20)!
        ctx.FillRect(0f, 0f, 20f, 20f, ColorToken.FromRgba(240, 20, 20, 255));
        ctx.PopClip();
        ctx.PopTransform();
        b.CommitCanvasCommands(nodeIdx, ctx);
        b.EndCanvas();

        _ = headless.RenderFrame(gpu, arena, in palette, rgba);
        int originPx = ((10 * 120) + 10) * 4;
        int shiftedPx = ((70 * 120) + 70) * 4;
        Assert.True(rgba[originPx] < 40, $"Outer transform was popped early! Origin red={rgba[originPx]}");
        Assert.True(rgba[shiftedPx] > 200, $"Expected outer-translated red square at (70,70), got red={rgba[shiftedPx]}");
    }
}
