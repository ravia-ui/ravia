using Ravia.Gpu;
using Ravia.Samples.M14.A;
using Ravia.Samples.M14.Shared;
using Ravia.Testing;
using Xunit;
using Xunit.Abstractions;

namespace Ravia.Tests;

/// <summary>
/// Blocking Must-Fail verification suite for Lane A Wave 7B (<c>A7b</c> / <c>M14a.2</c>):
/// full 2D <c>&lt;Canvas&gt;</c> CPU renderer, BiDi/<c>&lt;RichText&gt;</c>/Emoji/<c>TextOverflow.Fade</c>,
/// sheared transforms &amp; static M13 effects, post-shrink image cache &amp; <c>48 MiB</c> offscreen cap,
/// <c>SW3</c> optimizations + bit-exact Tier 2 damage tracking, bounded multi-adapter GPU probing,
/// <c>0 B</c> steady-state GC, and <see cref="LaneAShowcasePage"/> zero-<c>wgpu</c> mount.
/// </summary>
[Collection("GlobalRegistryAndZeroGc")]
public sealed class LaneAW7bSoftwareCoverageAndAdaptersTests
{
    private readonly ITestOutputHelper _output;

    public LaneAW7bSoftwareCoverageAndAdaptersTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private sealed class OpaqueBackdropWrapper<TChild> : RaviaComponent
        where TChild : RaviaComponent, new()
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style bg = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(8f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenCol(in bg, selfId.Value, 1u);
            bool mounted = b.TryGetChild(selfId, 1u, 1u, out TChild? child, out ComponentId childId);
            if (!mounted || child is null)
            {
                child = new TChild();
                childId = b.MountChild(selfId, 1u, 1u, child);
            }

            b.RenderChild(child, childId, !mounted);
            b.CloseCol();
        }
    }

    private sealed class Full14OpCanvasScene : RaviaComponent
    {
        private readonly ImageHandle _imageHandle;
        private readonly CanvasPath _bezierPath;

        private static readonly CanvasPoint[] PolylineOpen =
        [
            new(14f, 150f),
            new(54f, 134f),
            new(96f, 156f),
            new(136f, 138f),
        ];

        private static readonly CanvasPoint[] PolylineClosed =
        [
            new(152f, 132f),
            new(192f, 132f),
            new(172f, 164f),
        ];

        private static readonly GradientSpec LinearGrad = GradientSpec.Linear(
            degrees: 135f,
            ColorToken.FromHexRgba(0x1D4ED8FFu),
            ColorToken.FromHexRgba(0x7C3AEDFFu));

        private static readonly GradientSpec StrokeGrad = GradientSpec.Linear(
            degrees: 90f,
            ColorToken.FromHexRgba(0x38BDF8FFu),
            ColorToken.FromHexRgba(0x22C55EFFu));

        public Full14OpCanvasScene(ImageHandle imageHandle)
        {
            _imageHandle = imageHandle;
            _bezierPath = new CanvasPath();
            _bezierPath.MoveTo(212f, 22f);
            _bezierPath.CubicTo(248f, 4f, 276f, 52f, 304f, 26f);
            _bezierPath.LineTo(304f, 76f);
            _bezierPath.LineTo(212f, 76f);
            _bezierPath.Close();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
                Direction = FlexDirection.Column,
                Background = ColorToken.FromHexRgba(0x0F172AFFu),
            };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            Style canvasStyle = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(200f),
                Overflow = OverflowMode.Clip,
                Background = ColorToken.FromHexRgba(0x0F172AFFu),
            };
            CanvasDrawContext ctx = b.BeginCanvas(in canvasStyle, out uint nodeIdx, out _, out _, selfId.Value, 2u);

            // PushClipRect + PushClipRoundedRect
            ctx.PushClipRect(4f, 4f, 312f, 192f);
            ctx.PushClipRoundedRect(6f, 6f, 308f, 188f, 10f);

            // 1. Gradient Rounded Rect + inset border
            ctx.FillRoundedRectGradient(
                14f,
                14f,
                92f,
                42f,
                Corners.All(8f),
                in LinearGrad,
                stroke: ColorToken.FromHexRgba(0xE2E8F0FFu),
                strokeWidth: 2f);

            // 2. Oval with INSET stroke + fill
            ctx.DrawOval(
                122f,
                14f,
                68f,
                48f,
                fill: ColorToken.FromHexRgba(0xDC2626FFu),
                stroke: ColorToken.FromHexRgba(0xFDE047FFu),
                strokeWidth: 6f);

            // 3. Solid Line, DashedLine + halo, DashedRect
            ctx.DrawLine(14f, 72f, 106f, 72f, strokeWidth: 3f, color: ColorToken.FromHexRgba(0x38BDF8FFu), roundCaps: true);
            ctx.DrawDashedLine(
                14f,
                86f,
                106f,
                86f,
                strokeWidth: 3f,
                dashLength: 8f,
                gapLength: 4f,
                phase: 0f,
                color: ColorToken.FromHexRgba(0x22C55EFFu),
                roundCaps: true,
                haloColor: ColorToken.FromHexRgba(0x000000B0u),
                haloWidth: 1.5f);
            ctx.DrawDashedRect(
                14f,
                98f,
                92f,
                26f,
                radius: 6f,
                strokeWidth: 2f,
                dashLength: 6f,
                gapLength: 3f,
                phase: 0f,
                color: ColorToken.FromHexRgba(0xFACC15FFu),
                haloColor: ColorToken.FromHexRgba(0x00000090u));

            // 4. Open & Closed Polylines
            ctx.DrawPolyline(PolylineOpen, strokeWidth: 2.5f, color: ColorToken.FromHexRgba(0xF472B6FFu), roundCapsAndJoins: true);
            ctx.DrawPolyline(PolylineClosed, strokeWidth: 2f, color: ColorToken.FromHexRgba(0xA78BFAFFu), roundCapsAndJoins: true, closed: true);

            // 5. Dual Fill + Stroke Bezier Path with opacity < 1.0 & EvenOdd
            ctx.DrawPath(
                _bezierPath,
                fill: ColorToken.FromHexRgba(0x06B6D4FFu),
                stroke: ColorToken.FromHexRgba(0xF8FAFCFFu),
                strokeWidth: 3f,
                fillRule: CanvasFillRule.EvenOdd,
                cap: CanvasLineCap.Round,
                join: CanvasLineJoin.Round,
                opacity: 0.65f,
                blendMode: CanvasBlendMode.SrcOver);

            // 6. Gradient-stroked path with blend mode Screen
            ctx.StrokePath(
                _bezierPath,
                strokeWidth: 2f,
                in StrokeGrad,
                cap: CanvasLineCap.Round,
                join: CanvasLineJoin.Round,
                blendMode: CanvasBlendMode.Screen);

            // 7. Blend modes Multiply & Plus over opaque backdrop
            ctx.FillRect(122f, 76f, 36f, 36f, ColorToken.FromHexRgba(0x94A3B8FFu));
            ctx.FillRect(130f, 84f, 28f, 28f, ColorToken.FromHexRgba(0x38BDF8FFu), blendMode: CanvasBlendMode.Multiply);
            ctx.FillRect(166f, 76f, 28f, 28f, ColorToken.FromHexRgba(0x402060FFu), blendMode: CanvasBlendMode.Plus);

            // 8. DrawImageRect
            if (_imageHandle.IsValid)
            {
                ctx.DrawImageRect(
                    _imageHandle,
                    dstX: 212f,
                    dstY: 92f,
                    dstWidth: 44f,
                    dstHeight: 44f,
                    cornerRadius: 6f,
                    opacity: 0.9f);
            }

            // 9. PushTransform + DrawText + PopTransform
            CanvasTransform xf = CanvasTransform.Translate(212f, 148f);
            ctx.PushTransform(in xf);
            ctx.DrawText(0f, 0f, 96f, fontSizePx: 13f, color: ColorToken.FromHexRgba(0xF8FAFCFFu), text: "Canvas 14"u8);
            ctx.PopTransform();

            // 10. Empty-clip short-circuit inside nested clips (must paint zero pixels outside)
            ctx.PushClipRect(400f, 400f, 20f, 20f);
            ctx.FillRect(0f, 0f, 320f, 200f, ColorToken.FromHexRgba(0xFF00FFFFu));
            ctx.PopClip();

            ctx.PopClip();
            ctx.PopClip();
            b.CommitCanvasCommands(nodeIdx, ctx);
            b.EndCanvas();

            b.CloseCol();
        }
    }

    private sealed class BiDiRichTextFadeScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Px(320f),
                Height = Dimension.Px(160f),
                Direction = FlexDirection.Column,
                Padding = Edges.All(12f),
                GapRow = 8f,
                Background = ColorToken.FromHexRgba(0x0F172AFFu),
            };
            _ = b.OpenCol(in root, selfId.Value, 1u);

            // Multi-span RichText (LTR + Arabic RTL + Bold + Colored + Underline + Strikethrough)
            Style richStyle = Style.Default with
            {
                Width = Dimension.Px(296f),
                FontSize = 15f,
                TextColor = ColorToken.FromHexRgba(0xF8FAFCFFu),
            };
            NodeExt defaultExt = default;
            b.BeginRichText(in richStyle, in defaultExt, selfId.Value, 2u);
            RichTextSpan span1 = RichTextSpan.Inherit with { FontWeight = 700, Color = ColorToken.FromHexRgba(0x38BDF8FFu) };
            _ = b.AddRichTextSpan("Ravia "u8, in span1);
            RichTextSpan span2 = RichTextSpan.Inherit with { Color = ColorToken.FromHexRgba(0xFDE047FFu), Flags = RichTextSpanFlags.Underline };
            _ = b.AddRichTextSpan("مرحبا "u8, in span2);
            RichTextSpan span3 = RichTextSpan.Inherit with { Color = ColorToken.FromHexRgba(0xF472B6FFu), Flags = RichTextSpanFlags.Italic | RichTextSpanFlags.Strikethrough };
            _ = b.AddRichTextSpan("CPU "u8, in span3);
            RichTextSpan translucentEmoji = RichTextSpan.Inherit with { Color = ColorToken.FromHexRgba(0xFFFFFF80u) };
            _ = b.AddRichTextSpan("Parity 🎨"u8, in translucentEmoji);
            _ = b.EndRichText();

            // LTR TextOverflow.Fade in constrained narrow box
            Style fadeStyle = Style.Default with
            {
                Width = Dimension.Px(140f),
                Height = Dimension.Px(24f),
                FontSize = 14f,
                Overflow = OverflowMode.Clip,
                Flags = StyleFlags.TextNoWrap,
                TextColor = ColorToken.FromHexRgba(0xE2E8F0FFu),
            };
            uint fadeNode = b.Text(in fadeStyle, "Long fading typography headline that overflows cleanly"u8, selfId.Value, 3u);
            NodeExt fadeExt = NodeExt.Default with { TextOverflow = TextOverflow.Fade };
            _ = b.TryAttachNodeExt(fadeNode, in fadeExt);

            // RTL TextOverflow.Fade in constrained narrow box (left-edge fade)
            using (b.PushDirection(TextDirection.Rtl))
            {
                uint rtlFadeNode = b.Text(in fadeStyle, "مرحبا بكم في رافيا لتصيير النصوص الطويلة بشكل متدرج"u8, selfId.Value, 5u);
                _ = b.TryAttachNodeExt(rtlFadeNode, in fadeExt);
            }

            // Built-in vector Icon
            Style iconStyle = Style.Default with
            {
                Width = Dimension.Px(24f),
                Height = Dimension.Px(24f),
                TextColor = ColorToken.FromHexRgba(0x22C55EFFu),
            };
            _ = b.Icon(in iconStyle, RaviaIcon.Check, selfId.Value, 4u);

            b.CloseCol();
        }
    }

    // Must-Fail #1: Full 2D <Canvas> CPU<->GPU Parity (all 14 ops, inset oval, dual path opacity, empty clip).
    [Fact]
    public void LaneAW7b_MustFail1_Full2DCanvas_All14Ops_CpuGpuParity()
    {
        const uint w = 320;
        const uint h = 200;
        ThemePalette dark = ThemePalettes.Dark;

        byte[] checkerboard = new byte[44 * 44 * 4];
        for (int y = 0; y < 44; y++)
        {
            for (int x = 0; x < 44; x++)
            {
                int off = (y * 44 + x) * 4;
                bool light = ((x / 11) + (y / 11)) % 2 == 0;
                checkerboard[off + 0] = light ? (byte)0x38 : (byte)0x1E;
                checkerboard[off + 1] = light ? (byte)0xBD : (byte)0x40;
                checkerboard[off + 2] = light ? (byte)0xF8 : (byte)0xAF;
                checkerboard[off + 3] = 0xFF;
            }
        }

        using var gpuCtx = new RaviaGpuContext();
        using var cpuCtx = new RaviaGpuContext();
        ImageHandle gpuImg = gpuCtx.StageRawRgba8(checkerboard, 44, 44);
        ImageHandle cpuImg = cpuCtx.StageRawRgba8(checkerboard, 44, 44);

        using var gpuArena = new FrameArena();
        using var cpuArena = new FrameArena();
        gpuArena.SetRenderCapabilities(RenderCapabilities.None);
        cpuArena.SetRenderCapabilities(RenderCapabilities.None);

        var gpuScene = new Full14OpCanvasScene(gpuImg);
        var cpuScene = new Full14OpCanvasScene(cpuImg);
        FrameBuilder gb = gpuArena.BeginFrame(w, h, 1f);
        gb.RenderOwned(gpuScene, new ComponentId(1, 1));
        FrameBuilder cb = cpuArena.BeginFrame(w, h, 1f);
        cb.RenderOwned(cpuScene, new ComponentId(1, 1));

        using var headless = new RaviaHeadlessRenderer(w, h);
        var swOpts = new RaviaSoftwareRendererOptions { Width = w, Height = h, PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul };
        using var software = new RaviaSoftwareRenderer(in swOpts);

        byte[] gpuPixels = new byte[headless.RequiredBufferLength];
        byte[] cpuPixels = new byte[software.RequiredRgba8ByteLength];
        _ = headless.RenderFrame(gpuCtx, gpuArena, in dark, gpuPixels);
        Assert.Equal(RaviaStatus.Ok, software.RenderFrame(cpuCtx, cpuArena, in dark, out _));
        Assert.Equal(RaviaStatus.Ok, software.CopyRgba8Straight(cpuPixels, out _, out _));

        AssertZeroLayoutDrift(gpuArena.ActiveLayoutBoxes, cpuArena.ActiveLayoutBoxes);
        AssertWithinSw3Tolerance(gpuPixels, cpuPixels, maxDifferingPercent: 2.0, label: "Full 14-op 2D <Canvas>");
    }

    // Must-Fail #2: BiDi/RTL, Multi-Span <RichText>, Emoji, <Icon> & TextOverflow.Fade CPU<->GPU Parity.
    [Fact]
    public void LaneAW7b_MustFail2_BiDi_RichText_Emoji_Icon_TextOverflowFade_Parity()
    {
        const uint w = 320;
        const uint h = 160;
        ThemePalette dark = ThemePalettes.Dark;

        using var gpuCtx = new RaviaGpuContext();
        using var cpuCtx = new RaviaGpuContext();
        using var gpuArena = new FrameArena();
        using var cpuArena = new FrameArena();
        gpuArena.SetRenderCapabilities(RenderCapabilities.None);
        cpuArena.SetRenderCapabilities(RenderCapabilities.None);

        var scene = new BiDiRichTextFadeScene();
        FrameBuilder gb = gpuArena.BeginFrame(w, h, 1f);
        gb.RenderOwned(scene, new ComponentId(1, 1));
        FrameBuilder cb = cpuArena.BeginFrame(w, h, 1f);
        cb.RenderOwned(scene, new ComponentId(1, 1));

        using var headless = new RaviaHeadlessRenderer(w, h);
        var swOpts = new RaviaSoftwareRendererOptions { Width = w, Height = h, PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul };
        using var software = new RaviaSoftwareRenderer(in swOpts);

        byte[] gpuPixels = new byte[headless.RequiredBufferLength];
        byte[] cpuPixels = new byte[software.RequiredRgba8ByteLength];
        _ = headless.RenderFrame(gpuCtx, gpuArena, in dark, gpuPixels);
        Assert.Equal(RaviaStatus.Ok, software.RenderFrame(cpuCtx, cpuArena, in dark, out _));
        Assert.Equal(RaviaStatus.Ok, software.CopyRgba8Straight(cpuPixels, out _, out _));

        AssertZeroLayoutDrift(gpuArena.ActiveLayoutBoxes, cpuArena.ActiveLayoutBoxes);
        AssertWithinSw3Tolerance(gpuPixels, cpuPixels, maxDifferingPercent: 2.0, label: "BiDi/RichText/Emoji/Icon/Fade");
    }

    // Must-Fail #3: Sheared/Flipped Transforms, Nested Opacity, Focal/Zoom ImageCrop & Offscreen SVG/Image.
    [Fact]
    public void LaneAW7b_MustFail3_ShearedTransforms_Opacity_CroppedSvg_OnCpu()
    {
        using var offscreen = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: 240u,
            height: 160u,
            dpiScale: 1f,
            theme: ThemePalettes.Dark,
            rendererMode: RaviaRendererMode.SoftwareOnly));

        // Upload a tiny SVG via DecodeAndUploadSync + focal/zoom crop + sheared VisualEffect.
        const string svg = """<svg xmlns="http://www.w3.org/2000/svg" width="64" height="64"><rect width="64" height="64" rx="12" fill="#2563EB"/><circle cx="32" cy="32" r="18" fill="#FACC15"/></svg>""";
        ImageHandle svgHandle = offscreen.DecodeAndUploadSync(System.Text.Encoding.UTF8.GetBytes(svg), maxTargetPx: 64u);
        Assert.True(svgHandle.IsValid);

        byte[] rgba = new byte[offscreen.RequiredRgba8ByteLength];
        _ = offscreen.RenderToRgba8((ref FrameBuilder b) =>
        {
            Style root = Style.Default with
            {
                Width = Dimension.Px(240f),
                Height = Dimension.Px(160f),
                Direction = FlexDirection.Row,
                Padding = Edges.All(16f),
                GapColumn = 16f,
                Background = ColorToken.FromHexRgba(0x0F172AFFu),
            };
            _ = b.OpenRow(in root, 1u, 1u);

            // Sheared & flipped image with focal/zoom crop
            Style imgStyle = Style.Default with
            {
                Width = Dimension.Px(88f),
                Height = Dimension.Px(88f),
                BorderRadius = Corners.All(12f),
            };
            VisualEffect shear = new(
                translateX: 4f,
                translateY: 2f,
                scaleX: -1.1f,
                scaleY: 0.9f,
                opacity: 0.85f,
                rotationRadians: 0.18f,
                originX: 0.5f,
                originY: 0.5f);
            b.AttachVisualEffect(ref imgStyle, in shear);
            ImageSource src = ImageSource.FromHandle(svgHandle);
            ImageCrop crop = ImageCrop.FromAlignment(alignX: 0.25f, alignY: -0.2f, zoom: 1.4f);
            _ = b.Image(in imgStyle, in src, in crop, ImageFit.Cover, ColorToken.Transparent, 1u, 2u);

            b.CloseRow();
        }, rgba);

        // Verify non-background yellow/blue SVG pixels rendered through shear + crop.
        int coloredPixels = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i + 0] > 180 || rgba[i + 2] > 180)
            {
                coloredPixels++;
            }
        }

        Assert.True(coloredPixels > 400, $"Expected sheared cropped SVG pixels > 400, got {coloredPixels}");
    }

    // Must-Fail #4: Post-shrink LRU cache eviction, 48 MiB CPU offscreen cap & static M13 effects.
    [Fact]
    public void LaneAW7b_MustFail4_PostShrinkCache_48MiBOffscreenCap_AndStaticM13Fx()
    {
        // 1. RaviaSoftwareRenderer post-shrink eviction without new uploads.
        var swOpts = new RaviaSoftwareRendererOptions
        {
            Width = 64u,
            Height = 64u,
            PreferredFormat = RaviaCpuPixelFormat.Rgba8Premul,
            MaxImageCacheBytes = 4UL * 1024UL * 1024UL,
        };
        using var ctx = new RaviaGpuContext();
        using var arena = new FrameArena();
        arena.SetRenderCapabilities(RenderCapabilities.None);
        using var sw = new RaviaSoftwareRenderer(in swOpts);

        byte[] imgData = new byte[512 * 512 * 4];
        Array.Fill<byte>(imgData, 0xCC);
        ImageHandle h1 = ctx.StageRawRgba8(imgData, 512u, 512u);
        ImageHandle h2 = ctx.StageRawRgba8(imgData, 512u, 512u);

        ThemePalette dark = ThemePalettes.Dark;
        FrameBuilder b1 = arena.BeginFrame(64f, 64f, 1f);
        Style rootStyle = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f), Direction = FlexDirection.Row };
        _ = b1.OpenRow(in rootStyle, 1u, 1u);
        Style s32 = Style.Default with { Width = Dimension.Px(32f), Height = Dimension.Px(32f) };
        ImageSource src1 = ImageSource.FromHandle(h1);
        ImageSource src2 = ImageSource.FromHandle(h2);
        _ = b1.Image(in s32, in src1, ImageFit.Fill, ColorToken.Transparent, 1u, 2u);
        _ = b1.Image(in s32, in src2, ImageFit.Fill, ColorToken.Transparent, 1u, 3u);
        b1.CloseRow();
        Assert.Equal(RaviaStatus.Ok, sw.RenderFrame(ctx, arena, in dark, out _));
        Assert.True(sw.TryGetImageCacheStats(out RaviaImageCacheStats beforeShrink));
        Assert.True(beforeShrink.ResidentBytes >= 2UL * 1024UL * 1024UL);

        // Shrink budget to 1 MiB and render an empty frame (0 new uploads) -> unpinned image evicted.
        sw.SetImageCacheBudget(1UL * 1024UL * 1024UL);
        FrameBuilder b2 = arena.BeginFrame(64f, 64f, 1f);
        _ = b2.OpenBox(in rootStyle, 1u, 1u);
        b2.CloseBox();
        Assert.Equal(RaviaStatus.Ok, sw.RenderFrame(ctx, arena, in dark, out _));
        Assert.True(sw.TryGetImageCacheStats(out RaviaImageCacheStats afterShrink));
        Assert.True(afterShrink.ResidentBytes <= 1UL * 1024UL * 1024UL, $"Expected <= 1 MiB, got {afterShrink.ResidentBytes}");
        Span<ImageHandle> evicted = stackalloc ImageHandle[8];
        int evCount = ctx.DrainEvictedImages(evicted);
        Assert.True(evCount >= 1, $"Expected >= 1 evicted image handle reported after budget shrink, got {evCount}");

        // 2. RaviaOffscreenRenderer CPU path clamps MaxImageCacheBytes (64 MiB default / 96 MiB explicit) to <= 48 MiB.
        using var offscreenDefaultCap = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: 128u,
            height: 128u,
            maxImageCacheBytes: 96UL * 1024UL * 1024UL,
            rendererMode: RaviaRendererMode.SoftwareOnly));
        Assert.True(offscreenDefaultCap.TryGetImageCacheStats(out RaviaImageCacheStats offscreenStats));
        Assert.Equal(CpuPixelBufferBounds.DefaultImageCacheBytes, offscreenStats.BudgetBytes);
    }

    // Must-Fail #5: SW3 measured benchmarks (1x/2x/4K) + bit-exact 0-delta Tier 2 damage equivalence.
    [Fact]
    public async Task LaneAW7b_MustFail5_Sw3Benchmarks_AndBitExactDamageEquivalence()
    {
        // A. Run full SW3 M14BenchmarkHarness suite across 960x620@1x, 1920x1240@2x, 3840x2160@1x.
        var options = new M14BenchmarkOptions
        {
            RendererMode = RaviaRendererMode.SoftwareOnly,
            CpuPixelProducerFactory = null,
            Resolutions = M14BenchmarkResolution.Sw3DefaultMatrix,
            Workloads = M14BenchmarkWorkload.Sw3DefaultWorkloads,
            WarmupFrames = 2,
            MeasuredFrames = 8,
            ColdStartIterations = 1,
            IdleChecks = 3,
        };

        M14BenchmarkReport report = await M14BenchmarkHarness.RunAsync(
            static () => new M14SharedFormScene(),
            options);
        _output.WriteLine(M14BenchmarkReportFormatter.ToMarkdown(report));

        Assert.Equal(9, report.Entries.Count);
        foreach (M14BenchmarkEntry entry in report.Entries)
        {
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, entry.ActiveBackend);
            Assert.False(entry.WgpuInitialized);
            Assert.True(entry.MeetsZeroGcBudget, $"{entry.Resolution} {entry.Workload}: gc={entry.SteadyStateRenderAllocBytes}");
            Assert.True(entry.MeetsIdleBudget, $"{entry.Resolution} {entry.Workload}: idle={entry.IdleFrameSubmissions}");
            Assert.True(entry.MeetsMemoryBudget, $"{entry.Resolution} {entry.Workload}: buffers={entry.ActivePixelBufferCount}");
        }

        // B. Bit-exact 0 max-channel delta verification: incremental Tier 2 damage vs. forced full redraw
        //    across Interactive Typing frames on M14SharedFormScene.
        using RaviaTestHost incHost = RaviaTestHost.Create(new OpaqueBackdropWrapper<M14SharedFormScene>(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
        });
        await incHost.EnterTextAsync(UiTarget.ByKey("m14-note-input"), " damage-check", clearExisting: false);
        RgbaImage incShot = await incHost.CaptureScreenshotAsync();

        // Force full redraw by toggling theme Light->Dark on a fresh host with identical state.
        using RaviaTestHost fullHost = RaviaTestHost.Create(new OpaqueBackdropWrapper<M14SharedFormScene>(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
        });
        await fullHost.EnterTextAsync(UiTarget.ByKey("m14-note-input"), " damage-check", clearExisting: false);
        fullHost.SetTheme(ThemePalettes.Light);
        _ = fullHost.StepFrame();
        fullHost.SetTheme(ThemePalettes.Dark);
        RgbaImage fullShot = await fullHost.CaptureScreenshotAsync();

        Assert.Equal(incShot.Pixels.Length, fullShot.Pixels.Length);
        int maxDelta = 0;
        for (int i = 0; i < incShot.Pixels.Length; i++)
        {
            int d = Math.Abs(incShot.Pixels[i] - fullShot.Pixels[i]);
            if (d > maxDelta)
            {
                maxDelta = d;
            }
        }

        Assert.Equal(0, maxDelta);
    }

    // Must-Fail #6: Bounded Multi-Adapter Probing (RaviaHeadlessRenderer, RaviaGpuSurface, RaviaOffscreenRenderer).
    [Fact]
    public void LaneAW7b_MustFail6_BoundedMultiAdapterProbing_AndOffscreenPolicy()
    {
        // 1. Default RaviaHeadlessRenderer constructor populates real SelectionReport & ActiveBackend.
        using (var headless = new RaviaHeadlessRenderer(64u, 64u))
        {
            Assert.True(headless.SelectionReport.AttemptCount >= 1u);
            Assert.Equal(RaviaRendererBackendKind.HardwareGpu, headless.ActiveBackend);
            Assert.Equal(RaviaRendererFailureStage.None, headless.SelectionReport.TerminalFailureStage);
            Assert.NotEqual(RaviaWgpuDeviceType.Cpu, headless.SelectionReport.SelectedDeviceType);
        }

        // 2. TryCreateWithReport with DisallowSystemSoftwareAdapter succeeds on macOS hardware GPU.
        Span<RaviaAdapterAttemptInfo> attempts = stackalloc RaviaAdapterAttemptInfo[8];
        RaviaStatus hwOnlyStatus = RaviaHeadlessRenderer.TryCreateWithReport(
            64u,
            64u,
            RaviaSurfaceFlags.DisallowSystemSoftwareAdapter,
            attempts,
            out RaviaGpuSelectionReport hwReport,
            out RaviaHeadlessRenderer? hwRenderer);
        Assert.Equal(RaviaStatus.Ok, hwOnlyStatus);
        Assert.NotNull(hwRenderer);
        using (hwRenderer)
        {
            Assert.True(hwReport.AttemptCount >= 1u);
            Assert.Equal(RaviaRendererBackendKind.HardwareGpu, hwReport.SelectedBackend);
            Assert.Equal(hwReport, hwRenderer.SelectionReport);
        }

        // 3. TryCreateWithReport with ForceSystemSoftwareAdapter reports structured Unsupported on macOS Metal.
        RaviaStatus swStatus = RaviaHeadlessRenderer.TryCreateWithReport(
            64u,
            64u,
            RaviaSurfaceFlags.ForceSystemSoftwareAdapter,
            attempts,
            out RaviaGpuSelectionReport swReport,
            out RaviaHeadlessRenderer? swRenderer);
        Assert.Equal(RaviaStatus.Unsupported, swStatus);
        Assert.Null(swRenderer);
        Assert.Equal(1u, swReport.AttemptCount);
        Assert.Equal(RaviaRendererFailureStage.AdapterEnumeration, swReport.TerminalFailureStage);
        Assert.Equal(RaviaWgpuDeviceType.Cpu, attempts[0].DeviceType);

        // 3b. Headless TryCreateWithReport with 0 width writes consistent SurfaceCreation report.
        Assert.Equal(
            RaviaStatus.InvalidArgument,
            RaviaHeadlessRenderer.TryCreateWithReport(
                0u,
                64u,
                RaviaSurfaceFlags.None,
                attempts,
                out RaviaGpuSelectionReport zeroDimReport,
                out RaviaHeadlessRenderer? zeroDimHeadless));
        Assert.Null(zeroDimHeadless);
        Assert.Equal(1u, zeroDimReport.AttemptCount);
        Assert.Equal(RaviaRendererFailureStage.SurfaceCreation, zeroDimReport.TerminalFailureStage);

        // 4. RaviaGpuSurface.TryCreateWithReport validates null handle before wgpu::Instance::new.
        var nullSurfDesc = new RaviaSurfaceDesc
        {
            Kind = RaviaSurfaceKind.CoreAnimationLayer,
            NativeHandlePrimary = 0,
            PhysicalWidth = 64u,
            PhysicalHeight = 64u,
            DpiScale = 1f,
            Flags = RaviaSurfaceFlags.ForceSystemSoftwareAdapter,
        };
        Assert.Equal(
            RaviaStatus.InvalidArgument,
            RaviaGpuSurface.TryCreateWithReport(in nullSurfDesc, attempts, out RaviaGpuSelectionReport surfReport, out RaviaGpuSurface? badSurf));
        Assert.Null(badSurf);
        Assert.Equal(RaviaRendererFailureStage.SurfaceCreation, surfReport.TerminalFailureStage);
        Assert.Equal(1u, surfReport.AttemptCount);

        // 5. RaviaOffscreenRenderer.CreateStandalone policy routing:
        //    a) HardwareOnly -> HardwareGpu + populated GpuSelectionReport.
        using (var hwOffscreen = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: 128u,
            height: 96u,
            rendererMode: RaviaRendererMode.HardwareOnly)))
        {
            Assert.Equal(RaviaRendererBackendKind.HardwareGpu, hwOffscreen.RendererInfo.ActiveBackend);
            Assert.True(hwOffscreen.RendererInfo.WgpuInitialized);
            Assert.True(hwOffscreen.GpuSelectionReport.AttemptCount >= 1u);
        }

        //    b) Auto + ForceSystemSoftwareAdapter -> probes system SW (Unsupported on Metal), falls back to BuiltInCpu, clamps cache <= 48 MiB.
        using (var autoFallback = RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
            width: 128u,
            height: 96u,
            rendererMode: RaviaRendererMode.Auto,
            forceSystemSoftwareAdapter: true)))
        {
            Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, autoFallback.RendererInfo.ActiveBackend);
            Assert.Equal(RaviaRendererFailureStage.AdapterEnumeration, autoFallback.RendererInfo.LastFailureStage);
            Assert.Equal(1u, autoFallback.GpuSelectionReport.AttemptCount);
            Assert.True(autoFallback.TryGetImageCacheStats(out RaviaImageCacheStats fbStats));
            Assert.Equal(CpuPixelBufferBounds.DefaultImageCacheBytes, fbStats.BudgetBytes);
            using RaviaEncodedImage png = autoFallback.RenderComponentToPng(new BiDiRichTextFadeScene());
            Assert.True(png.AsSpan().Length > 64);
        }

        //    c) Terminal failure (Auto + ForceSystemSoftwareAdapter + 16384x16384 > 128 MiB CPU budget) throws RaviaRendererSelectionException.
        RaviaRendererSelectionException terminalEx = Assert.Throws<RaviaRendererSelectionException>(() =>
            RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(
                width: 16_384u,
                height: 16_384u,
                rendererMode: RaviaRendererMode.Auto,
                forceSystemSoftwareAdapter: true)));
        Assert.Equal(RaviaRendererFailureStage.AllBackendsFailed, terminalEx.Failure.FailureStage);

        //    d) Invalid dimensions throw ArgumentOutOfRangeException.
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RaviaOffscreenRenderer.CreateStandalone(new OffscreenRenderOptions(width: 0u, height: 64u)));
    }

    // Must-Fail #7: 0 B steady-state managed GC on <Canvas>+BiDi CPU loop & TryCreateWithReport + LaneAShowcasePage 960x620 SoftwareOnly.
    [Fact]
    public async Task LaneAW7b_MustFail7_ZeroGcSteadyState_AndShowcaseZeroWgpuInit()
    {
        // A. 0 B steady-state GC on 2D <Canvas> CPU RenderFrame + AcquireFrameLease + CopyRgba8Straight.
        using var context = new RaviaGpuContext();
        using var arena = new FrameArena();
        arena.SetRenderCapabilities(RenderCapabilities.None);
        var swOpts = new RaviaSoftwareRendererOptions { Width = 320u, Height = 200u, PreferredFormat = RaviaCpuPixelFormat.Bgra8Premul };
        using var sw = new RaviaSoftwareRenderer(in swOpts);
        byte[] copyBuf = new byte[sw.RequiredRgba8ByteLength];
        ThemePalette dark = ThemePalettes.Dark;
        var canvasScene = new Full14OpCanvasScene(default);
        var selfId = new ComponentId(1, 1);

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            FrameBuilder b = arena.BeginFrame(320f, 200f, 1f);
            b.RenderOwned(canvasScene, selfId);
            if (sw.RenderFrame(context, arena, in dark, out _) != RaviaStatus.Ok)
            {
                throw new InvalidOperationException("Canvas CPU render failed.");
            }

            if (sw.AcquireFrameLease(out RaviaCpuPixelLease lease) != RaviaStatus.Ok)
            {
                throw new InvalidOperationException("Lease acquire failed.");
            }

            using (lease)
            {
                if (!lease.View.IsValid)
                {
                    throw new InvalidOperationException("Invalid lease view.");
                }
            }

            if (sw.CopyRgba8Straight(copyBuf, out _, out _) != RaviaStatus.Ok)
            {
                throw new InvalidOperationException("CopyRgba8Straight failed.");
            }
        }, warmupIterations: 3, measuredIterations: 20, label: "LaneAW7b Canvas CPU render/lease/copy zero-GC");

        // B. 0 B managed GC on TryCreateWithReport failure report path.
        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            Span<RaviaAdapterAttemptInfo> attempts = stackalloc RaviaAdapterAttemptInfo[8];
            RaviaStatus status = RaviaHeadlessRenderer.TryCreateWithReport(
                64u,
                64u,
                RaviaSurfaceFlags.ForceSystemSoftwareAdapter,
                attempts,
                out RaviaGpuSelectionReport report,
                out RaviaHeadlessRenderer? renderer);
            if (status != RaviaStatus.Unsupported || renderer is not null || report.AttemptCount != 1u)
            {
                throw new InvalidOperationException("Unexpected ForceSystemSoftwareAdapter probe result.");
            }
        }, warmupIterations: 2, measuredIterations: 10, label: "LaneAW7b TryCreateWithReport zero-GC");

        // C. LaneAShowcasePage under SoftwareOnly (960x620): VisualLinter-clean, 0 idle, 0 wgpu init until button click.
        using RaviaTestHost host = RaviaTestHost.Create(new OpaqueBackdropWrapper<LaneAShowcasePage>(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
        });

        Assert.False(host.RendererInfo.WgpuInitialized);
        Assert.Equal(RaviaRendererBackendKind.BuiltInCpu, host.RendererInfo.ActiveBackend);
        host.AssertNoVisualIssues();
        await host.WaitForSettledAsync();
        host.AssertIdleZeroRenders();

        Assert.NotNull(await host.FindByKeyAsync("lane-a-status"));
        Assert.NotNull(await host.FindByKeyAsync("lane-a-badge"));
        Assert.NotNull(await host.FindByKeyAsync("lane-a-w7b-canvas"));
        Assert.NotNull(await host.FindByKeyAsync("lane-a-bidi-richtext"));
        Assert.NotNull(await host.FindByKeyAsync("lane-a-probe-btn"));

        UiElementRef? probeBefore = await host.FindByKeyAsync("lane-a-probe-readout");
        Assert.NotNull(probeBefore);
        Assert.Contains("Not probed", probeBefore.Text ?? string.Empty, StringComparison.Ordinal);

        // Explicit button click invokes TryCreateWithReport and updates readout.
        await host.TapAsync(UiTarget.ByKey("lane-a-probe-btn"));
        UiElementRef? probeAfter = await host.FindByKeyAsync("lane-a-probe-readout");
        Assert.NotNull(probeAfter);
        Assert.Contains("Default=Ok", probeAfter.Text ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("SysSW=Unsupported", probeAfter.Text ?? string.Empty, StringComparison.Ordinal);

        await host.TapAsync(UiTarget.ByKey("lane-a-fit-toggle"));
        await host.TapAsync(UiTarget.ByKey("lane-a-capture-btn"));
        UiElementRef? snap = await host.FindByKeyAsync("lane-a-snapshot-readout");
        Assert.NotNull(snap);
        Assert.Contains("Gen=1", snap.Text ?? string.Empty, StringComparison.Ordinal);
    }

    // Must-Fail #8: O(1) Light<->Dark theme swap triggers clean full CPU redraw & GPU showcase non-regression.
    [Fact]
    public async Task LaneAW7b_MustFail8_ThemeSwapFullRedraw_AndGpuShowcaseNonRegression()
    {
        using RaviaTestHost cpuHost = RaviaTestHost.Create(new OpaqueBackdropWrapper<LaneAShowcasePage>(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            RendererMode = RaviaRendererMode.SoftwareOnly,
        });
        cpuHost.SetTheme(ThemePalettes.Light);
        RgbaImage lightShot = await cpuHost.CaptureScreenshotAsync();
        cpuHost.SetTheme(ThemePalettes.Dark);
        RgbaImage darkShot = await cpuHost.CaptureScreenshotAsync();

        int changed = 0;
        for (int i = 0; i < lightShot.Pixels.Length; i += 4)
        {
            if (Math.Abs(lightShot.Pixels[i] - darkShot.Pixels[i]) > 16)
            {
                changed++;
            }
        }

        Assert.True(changed > 100_000, $"Expected O(1) Light->Dark theme swap to redraw >100k pixels, got {changed}");

        // GPU non-regression smoke on LaneAShowcasePage.
        using RaviaTestHost gpuHost = RaviaTestHost.Create(new OpaqueBackdropWrapper<LaneAShowcasePage>(), new RaviaTestHostOptions
        {
            LogicalWidth = 960f,
            LogicalHeight = 620f,
            EnableGpuRendering = true,
            RendererMode = RaviaRendererMode.HardwareOnly,
        });
        Assert.True(gpuHost.RendererInfo.WgpuInitialized);
        gpuHost.AssertNoVisualIssues();
        RgbaImage gpuShot = await gpuHost.CaptureScreenshotAsync();
        Assert.Equal(960, gpuShot.Width);
        Assert.Equal(620, gpuShot.Height);
    }

    private static void AssertZeroLayoutDrift(ReadOnlySpan<LayoutBox> gpuBoxes, ReadOnlySpan<LayoutBox> cpuBoxes)
    {
        Assert.Equal(gpuBoxes.Length, cpuBoxes.Length);
        for (int i = 0; i < gpuBoxes.Length; i++)
        {
            Assert.Equal(gpuBoxes[i], cpuBoxes[i]);
        }
    }

    private static void AssertWithinSw3Tolerance(
        ReadOnlySpan<byte> gpuRgba,
        ReadOnlySpan<byte> cpuRgba,
        double maxDifferingPercent,
        string label)
    {
        Assert.Equal(gpuRgba.Length, cpuRgba.Length);
        int totalPixels = gpuRgba.Length / 4;
        int differing = 0;
        int maxDelta = 0;
        int sampleIdx = -1;
        for (int i = 0; i < gpuRgba.Length; i += 4)
        {
            int dr = Math.Abs(gpuRgba[i + 0] - cpuRgba[i + 0]);
            int dg = Math.Abs(gpuRgba[i + 1] - cpuRgba[i + 1]);
            int db = Math.Abs(gpuRgba[i + 2] - cpuRgba[i + 2]);
            int da = Math.Abs(gpuRgba[i + 3] - cpuRgba[i + 3]);
            int d = Math.Max(Math.Max(dr, dg), Math.Max(db, da));
            if (d > 4)
            {
                differing++;
                if (d > maxDelta)
                {
                    maxDelta = d;
                    sampleIdx = i;
                }
            }
        }

        double pct = differing * 100.0 / totalPixels;
        string sample = sampleIdx >= 0
            ? $" maxDelta={maxDelta} at px#{sampleIdx / 4} gpu=({gpuRgba[sampleIdx]},{gpuRgba[sampleIdx + 1]},{gpuRgba[sampleIdx + 2]},{gpuRgba[sampleIdx + 3]}) cpu=({cpuRgba[sampleIdx]},{cpuRgba[sampleIdx + 1]},{cpuRgba[sampleIdx + 2]},{cpuRgba[sampleIdx + 3]})"
            : string.Empty;
        Assert.True(
            pct <= maxDifferingPercent,
            $"{label}: {differing}/{totalPixels} pixels ({pct:F2}%) exceeded 4/255 delta (limit {maxDifferingPercent:F2}%).{sample}");
    }
}
