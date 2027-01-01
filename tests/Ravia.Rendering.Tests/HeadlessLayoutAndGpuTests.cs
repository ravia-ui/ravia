using System.Runtime.InteropServices;
using Ravia.Gpu;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed unsafe partial class HeadlessLayoutAndGpuTests
{
    [Fact]
    public void SinglePassRender_ProducesShadowBorderClipRoundedQuadAndGlyphs()
    {
        const uint width = 360;
        const uint height = 220;

        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(width, height);

        BuildShowcaseTestScene(arena, width, height, dpiScale: 1f);

        ThemePalette dark = ThemePalettes.Dark;
        byte[] pixels = new byte[headless.RequiredBufferLength];
        RaviaRenderStats stats = headless.RenderFrame(ctx, arena, in dark, pixels);

        Assert.Equal(1u, stats.DrawCalls);
        Assert.True(stats.InstanceCount >= 4);
        Assert.True(stats.GlyphCount > 0);
        Assert.True(stats.AtlasUsedBytes > 0);

        // Verify LayoutBox writeback into FrameArena.
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        Assert.Equal(4, boxes.Length);
        Assert.Equal(width, boxes[0].Width, 1);
        Assert.Equal(height, boxes[0].Height, 1);
        Assert.Equal(24f, boxes[1].X, 1);
        Assert.Equal(24f, boxes[1].Y, 1);
        Assert.Equal(220f, boxes[1].Width, 1);
        Assert.Equal(100f, boxes[1].Height, 1);
        Assert.True(boxes[2].Width > 10f);
        Assert.True(boxes[2].Height > 10f);

        // Background corner pixel matches ThemePalettes.Dark AppBackground (#0F1117).
        AssertPixelNear(pixels, (int)width, 2, 2, 0x0F, 0x11, 0x17, tolerance: 3);

        // Card interior pixel (avoiding text area near bottom-right of card) matches Surface (#181C26).
        AssertPixelNear(pixels, (int)width, 210, 100, 0x18, 0x1C, 0x26, tolerance: 3);

        // Card top border at (130, 24) matches BorderSubtle (#2D3548) rather than card fill.
        (byte br, byte bg, byte bb, _) = ReadPixel(pixels, (int)width, 130, 24);
        Assert.True(br > 0x20 && bg > 0x28 && bb > 0x38, $"Expected visible border pixel, got ({br},{bg},{bb})");

        // Drop shadow below card at (130, 132) darkens AppBackground (#0F1117).
        (byte sr, byte sg, byte sb, _) = ReadPixel(pixels, (int)width, 130, 132);
        Assert.True(sr < 0x0F && sg < 0x11 && sb < 0x17, $"Expected drop shadow darkening, got ({sr},{sg},{sb})");

        // Overflowing bright red child positioned outside clipped card at (50, 170) MUST be clipped.
        (byte cr, byte cg, byte cb, _) = ReadPixel(pixels, (int)width, 50, 170);
        Assert.True(cr < 40, $"Overflow child was not clipped; red channel={cr}, rgb=({cr},{cg},{cb})");

        // Shaped text region inside card contains bright glyph pixels (#F8FAFC).
        int brightTextPixels = CountBrightPixelsInRect(pixels, (int)width, 32, 32, 160, 44, minLuma: 140);
        Assert.True(brightTextPixels > 20, $"Expected shaped glyphs inside card, found only {brightTextPixels} bright pixels");
    }

    [Fact]
    public void ThemePaletteSwap_UpdatesShadowFillBorderAndTextInO1_WithoutRelayout()
    {
        const uint width = 360;
        const uint height = 220;

        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(width, height);

        BuildShowcaseTestScene(arena, width, height, dpiScale: 1f);

        ThemePalette dark = ThemePalettes.Dark;
        byte[] darkPixels = new byte[headless.RequiredBufferLength];
        RaviaRenderStats darkStats = headless.RenderFrame(ctx, arena, in dark, darkPixels);
        LayoutBox[] boxesBefore = arena.ActiveLayoutBoxes.ToArray();

        // Build distinct light palette with colored shadow & border to verify all 4 channels update via UBO.
        ThemePalette light = ThemePalettes.Light;
        light.SetColor(ThemeColorId.BorderSubtle, ThemeColorRgba.FromHexRgba(0xE11D48FF));
        light.SetColor(ThemeColorId.Shadow, ThemeColorRgba.FromHexRgba(0x1D4ED8AA));

        byte[] lightPixels = new byte[headless.RequiredBufferLength];
        RaviaRenderStats lightStats = headless.SetThemeAndRedraw(in light, lightPixels);

        Assert.Equal(1u, darkStats.DrawCalls);
        Assert.Equal(1u, lightStats.DrawCalls);
        Assert.Equal(darkStats, lightStats);
        Assert.Equal(boxesBefore, arena.ActiveLayoutBoxes.ToArray());

        // 1. Card fill swapped from dark (#181C26) to white (#FFFFFF).
        AssertPixelNear(lightPixels, (int)width, 210, 100, 0xFF, 0xFF, 0xFF, tolerance: 3);

        // 2. Border swapped to vivid crimson (#E11D48).
        (byte lbr, byte lbg, byte lbb, _) = ReadPixel(lightPixels, (int)width, 130, 24);
        Assert.True(lbr > 180 && lbg < 80, $"Expected crimson border after UBO swap, got ({lbr},{lbg},{lbb})");

        // 3. Shadow swapped to blue-tinted shadow (#1D4ED8AA over #F1F5F9).
        (byte lsr, byte lsg, byte lsb, _) = ReadPixel(lightPixels, (int)width, 130, 132);
        Assert.True(lsb > lsr + 10, $"Expected blue-tinted shadow after UBO swap, got ({lsr},{lsg},{lsb})");

        // 4. Text swapped from light-on-dark to dark-on-light (darker pixels inside text bounds).
        int darkTextPixels = CountDarkPixelsInRect(lightPixels, (int)width, 32, 32, 160, 44, maxLuma: 120);
        Assert.True(darkTextPixels > 20, $"Expected dark text glyphs after UBO swap, found {darkTextPixels}");
    }

    [Fact]
    public void TranslucentAndZeroAlphaBorders_CompositeOverOpaqueFill_AndZeroWidthTextStaysHidden()
    {
        const uint width = 200;
        const uint height = 140;

        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(width, height);

        FrameBuilder b = arena.BeginFrame(width, height, 1f);
        b.OpenCol(Style.Default with
        {
            Width = Dimension.Px(width),
            Height = Dimension.Px(height),
            Padding = Edges.All(20f),
            Background = ColorToken.FromRgba(0x00, 0x00, 0x00, 0xFF),
        });

        // White opaque box (#FFFFFFFF) with translucent 40%-alpha blue border (ThemeColorId.BadgeBorder)
        // and a collapsed 0px-wide text child that must NOT bleed unwrapped glyphs outside the box.
        b.OpenCol(Style.Default with
        {
            Width = Dimension.Px(80f),
            Height = Dimension.Px(60f),
            BorderWidth = 4f,
            Background = ColorToken.FromRgba(0xFF, 0xFF, 0xFF, 0xFF),
            BorderColor = ColorToken.FromTheme(ThemeColorId.BadgeBorder),
        });
        b.Text(Style.Default with
        {
            Width = Dimension.Px(0f),
            Height = Dimension.Px(20f),
            FontSize = 18f,
            TextColor = ColorToken.FromRgba(0xFF, 0x00, 0x00, 0xFF),
        }, "UNBOUNDED ZERO WIDTH TEXT"u8);
        b.CloseCol();
        b.CloseCol();

        ThemePalette palette = ThemePalettes.Dark;
        palette.SetColor(ThemeColorId.BadgeBorder, ThemeColorRgba.FromHexRgba(0x0080FF66)); // 40% alpha blue
        byte[] pixels = new byte[headless.RequiredBufferLength];
        RaviaRenderStats stats = headless.RenderFrame(ctx, arena, in palette, pixels);
        Assert.Equal(0u, stats.GlyphCount); // Zero-width text skipped cleanly

        // Top border center pixel (x=50, y=22) must composite 40% blue OVER white (R ~ 153, G ~ 204, B = 255),
        // NOT cut a 60% black hole through the white box (which would give R ~ 0, G ~ 51, B ~ 102).
        (byte r1, byte g1, byte b1, _) = ReadPixel(pixels, (int)width, 50, 22);
        Assert.True(r1 > 130 && g1 > 180 && b1 > 240, $"Translucent border punched hole through fill: ({r1},{g1},{b1})");

        // Swapping border ThemeColorId to alpha=0 must reveal pure white (#FFFFFF) up to the outer edge without eroding border_width.
        palette.SetColor(ThemeColorId.BadgeBorder, ThemeColorRgba.FromHexRgba(0x00000000));
        _ = headless.SetThemeAndRedraw(in palette, pixels);
        AssertPixelNear(pixels, (int)width, 50, 22, 0xFF, 0xFF, 0xFF, tolerance: 2);

        // Padded + bordered `<Text>` pill must inset glyphs inside `(padding + border)` rather than painting over top/left border.
        FrameBuilder b2 = arena.BeginFrame(width, height, 1f);
        b2.OpenCol(Style.Default with
        {
            Width = Dimension.Px(width),
            Height = Dimension.Px(height),
            Background = ColorToken.FromRgba(0x00, 0x00, 0x00, 0xFF),
        });
        b2.Text(Style.Default with
        {
            Padding = new Edges(20f, 20f, 20f, 30f),
            BorderWidth = 2f,
            Background = ColorToken.FromRgba(0x00, 0x00, 0x00, 0xFF),
            BorderColor = ColorToken.FromRgba(0x00, 0x00, 0x00, 0xFF),
            FontSize = 20f,
            TextColor = ColorToken.FromRgba(0xFF, 0xFF, 0xFF, 0xFF),
        }, "PILL"u8);
        b2.CloseCol();

        _ = headless.RenderFrame(ctx, arena, pixels);
        // Left padding band x in [0..30) and top padding band y in [0..20) must contain 0 white glyph pixels,
        // while content interior x in [32..140), y in [22..65) contains bright white glyph pixels.
        Assert.Equal(0, CountBrightPixelsInRect(pixels, (int)width, 0, 0, 28, 60, minLuma: 80));
        Assert.Equal(0, CountBrightPixelsInRect(pixels, (int)width, 0, 0, 140, 18, minLuma: 80));
        Assert.True(CountBrightPixelsInRect(pixels, (int)width, 32, 22, 108, 45, minLuma: 140) > 15);

        // Fixed-width `<Text>` leaf with `OverflowMode.Clip` must clip overflowing glyphs to its own box,
        // and `ActiveMotionNoSnap` fractional quad (`x = 10.6`) must emit subpixel AA at `x = 10` (`pos_px = 10.5`).
        FrameBuilder b3 = arena.BeginFrame(width, height, 1f);
        b3.OpenCol(Style.Default with
        {
            Width = Dimension.Px(width),
            Height = Dimension.Px(height),
            Background = ColorToken.FromRgba(0x00, 0x00, 0x00, 0xFF),
        });
        b3.Text(Style.Default with
        {
            Width = Dimension.Px(28f),
            Height = Dimension.Px(26f),
            Overflow = OverflowMode.Clip,
            FontSize = 18f,
            LineHeight = 24f,
            TextColor = ColorToken.FromRgba(0xFF, 0xFF, 0xFF, 0xFF),
        }, "WWWWWWWWWWWW"u8);
        // Bordered OverflowMode.Clip box (`x=90..150, y=40..70, border=3px blue`) with overflowing red child:
        // padding-box clipping must preserve the 3px blue bottom border (`y=67..69`) without red overwrite.
        b3.OpenCol(Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(40f, float.NaN, float.NaN, 90f),
            Width = Dimension.Px(60f),
            Height = Dimension.Px(30f),
            BorderWidth = 3f,
            Overflow = OverflowMode.Clip,
            Background = ColorToken.FromRgba(0x00, 0x00, 0x00, 0xFF),
            BorderColor = ColorToken.FromRgba(0x00, 0x80, 0xFF, 0xFF),
        });
        b3.Box(Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(10f, float.NaN, float.NaN, 10f),
            Width = Dimension.Px(40f),
            Height = Dimension.Px(40f),
            Background = ColorToken.FromRgba(0xFF, 0x00, 0x00, 0xFF),
        });
        b3.CloseCol();
        b3.Box(Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(50f, float.NaN, float.NaN, 10.6f),
            Width = Dimension.Px(20f),
            Height = Dimension.Px(12f),
            Flags = StyleFlags.ActiveMotionNoSnap,
            Background = ColorToken.FromRgba(0xFF, 0xFF, 0xFF, 0xFF),
        });
        b3.Box(Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(70f, float.NaN, float.NaN, 10f),
            Width = Dimension.Px(20f),
            Height = Dimension.Px(12f),
            Background = ColorToken.FromRgba(0xFF, 0xFF, 0xFF, 0xFF),
        });
        b3.CloseCol();

        _ = headless.RenderFrame(ctx, arena, pixels);
        Assert.True(CountBrightPixelsInRect(pixels, (int)width, 0, 0, 28, 26, minLuma: 80) > 5);
        Assert.Equal(0, CountBrightPixelsInRect(pixels, (int)width, 30, 0, 55, 26, minLuma: 20));

        // Overflowing red child is visible inside padding-box (`y = 60`) and clipped before the 3px blue bottom border (`y = 68`).
        AssertPixelNear(pixels, (int)width, 110, 60, 0xFF, 0x00, 0x00, tolerance: 2);
        AssertPixelNear(pixels, (int)width, 110, 68, 0x00, 0x80, 0xFF, tolerance: 2);

        // Fractional motion quad at x=10.6 covers pixel x=10 (center 10.5) with ~40% subpixel coverage (~102/255),
        // while integer-snapped quad at x=10.0 has 0 bleed at pixel x=9 (center 9.5) and 255 at pixel x=10.
        (byte fracR, _, _, _) = ReadPixel(pixels, (int)width, 10, 56);
        Assert.InRange(fracR, (byte)60, (byte)150);
        (byte snapOutR, _, _, _) = ReadPixel(pixels, (int)width, 9, 76);
        (byte snapInR, _, _, _) = ReadPixel(pixels, (int)width, 10, 76);
        Assert.Equal((byte)0, snapOutR);
        Assert.Equal((byte)255, snapInR);
    }

    [Fact]
    public void TruncateAndNoWrapText_LayoutSingleLineAndRenderClippedEllipsisWithoutOverflow()
    {
        const uint width = 180;
        const uint height = 90;
        using var arena = new FrameArena();
        using var ctx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(width, height);
        byte[] pixels = new byte[width * height * 4];

        FrameBuilder b = arena.BeginFrame(width, height, dpiScale: 1f);
        b.OpenCol(Style.Default with
        {
            Width = Dimension.Px(width),
            Height = Dimension.Px(height),
            Padding = Edges.All(10f),
            GapRow = 10f,
            Background = ColorToken.FromRgba(0x00, 0x00, 0x00, 0xFF),
        });

        // Fixed-width button (80px wide, 32px tall) with `truncate` text label: must stay 1 line and never bleed outside!
        uint btnIdx = b.OpenButton(FrameBuilder.ButtonDefaultStyle with
        {
            Width = Dimension.Px(80f),
            Height = Dimension.Px(32f),
            Padding = new Edges(0f, 8f, 0f, 8f),
            Overflow = OverflowMode.Clip,
            OverflowY = OverflowAxis.Clip,
            Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
            Background = ColorToken.FromRgba(0x00, 0x00, 0x00, 0xFF),
        });
        uint labelIdx = b.Text(
            Style.Default with
            {
                FontSize = 14f,
                LineHeight = 20f,
                Overflow = OverflowMode.Clip,
                Flags = StyleFlags.TextNoWrap | StyleFlags.TextEllipsis,
                TextColor = ColorToken.FromRgba(0xFF, 0xFF, 0xFF, 0xFF),
            },
            "Pulse Success Very Long Button Text"u8);
        b.CloseButton();
        b.CloseCol();

        RaviaRenderStats stats = headless.RenderFrame(ctx, arena, pixels);
        Assert.True(stats.GlyphCount > 0);

        LayoutBox btnBox = arena.ActiveLayoutBoxes[(int)btnIdx];
        LayoutBox labelBox = arena.ActiveLayoutBoxes[(int)labelIdx];
        Assert.Equal(80f, btnBox.Width, precision: 1);
        Assert.Equal(32f, btnBox.Height, precision: 1);
        // Single-line height (20px) and bounded width (<= 64px inner button content width).
        Assert.Equal(20f, labelBox.Height, precision: 1);
        Assert.True(labelBox.Width <= 64.5f, $"Expected truncated label width <= 64px, got {labelBox.Width}");

        // Visible bright pixels inside the button bounds (`x=16..84, y=10..42`) and 0 pixels bleeding outside!
        Assert.True(CountBrightPixelsInRect(pixels, (int)width, 16, 10, 68, 32, minLuma: 60) > 10);
        Assert.Equal(0, CountBrightPixelsInRect(pixels, (int)width, 92, 0, (int)width - 92, (int)height, minLuma: 20));
        Assert.Equal(0, CountBrightPixelsInRect(pixels, (int)width, 0, 44, (int)width, (int)height - 44, minLuma: 20));
    }

    [Fact]
    public void MacOsMetalSurfaceWrapper_PresentsResizesAndSwapsThemeCleanly()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        _ = NativeLibrary.Load("/System/Library/Frameworks/QuartzCore.framework/QuartzCore");
        nint pool = ObjcAutoreleasePoolPush();
        try
        {
            nint layerCls = ObjcGetClass("CAMetalLayer"u8);
            Assert.NotEqual(0, layerCls);
            nint layer = ObjcMsgSend(layerCls, SelRegisterName("layer"u8));
            Assert.NotEqual(0, layer);

            using var arena = new FrameArena();
            using var ctx = new RaviaGpuContext();
            BuildShowcaseTestScene(arena, 200, 120, dpiScale: 2f);

            var desc = new RaviaSurfaceDesc
            {
                NativeHandlePrimary = layer,
                NativeHandleSecondary = 0,
                Kind = RaviaSurfaceKind.CoreAnimationLayer,
                PresentMode = RaviaPresentMode.FifoVsync,
                PhysicalWidth = 400,
                PhysicalHeight = 240,
                DpiScale = 2f,
                Flags = RaviaSurfaceFlags.None,
            };

            var surface = new RaviaGpuSurface(in desc);
            ThemePalette dark = ThemePalettes.Dark;
            surface.SetTheme(in dark);
            RaviaRenderStats first = surface.RenderFrame(ctx, arena);
            Assert.Equal(1u, first.DrawCalls);
            Assert.True(first.GlyphCount > 0);

            surface.SetPresentMode(RaviaPresentMode.Immediate);
            ThemePalette light = ThemePalettes.Light;
            surface.SetTheme(in light);
            RaviaRenderStats cached = surface.RedrawCached();
            Assert.Equal(1u, cached.DrawCalls);

            surface.Resize(3840, 2160);
            surface.Dispose();
            surface.Dispose();
            Assert.Throws<ObjectDisposedException>(() => surface.RedrawCached());
        }
        finally
        {
            ObjcAutoreleasePoolPop(pool);
        }
    }

    [Fact]
    public void GpuWrappers_HandleErrorCodesAndDisposalCleanly()
    {
        var ex1 = Assert.Throws<RaviaNativeException>(() => new RaviaHeadlessRenderer(0, 100));
        Assert.Equal(RaviaStatus.InvalidArgument, ex1.Status);
        Assert.Equal("ravia_headless_create", ex1.Operation);

        var badDesc = default(RaviaSurfaceDesc);
        var ex2 = Assert.Throws<RaviaNativeException>(() => new RaviaGpuSurface(in badDesc));
        Assert.Equal(RaviaStatus.InvalidArgument, ex2.Status);

        var statsA = new RaviaRenderStats(1, 10, 4, 512);
        var statsB = new RaviaRenderStats(1, 10, 4, 512);
        Assert.True(statsA == statsB);
        Assert.False(statsA != statsB);
        Assert.True(statsA.Equals((object)statsB));
        Assert.Equal(statsA.GetHashCode(), statsB.GetHashCode());

        var ctx = new RaviaGpuContext();
        ctx.Dispose();
        ctx.Dispose();
        using var arena = new FrameArena();
        Assert.Throws<ObjectDisposedException>(() => ctx.ComputeLayout(arena));

        var headless = new RaviaHeadlessRenderer(32, 32);
        headless.Dispose();
        headless.Dispose();
        ThemePalette pal = ThemePalettes.Dark;
        Assert.Throws<ObjectDisposedException>(() => headless.SetThemeAndRedraw(in pal));
    }

    private static void BuildShowcaseTestScene(FrameArena arena, uint width, uint height, float dpiScale)
    {
        FrameBuilder b = arena.BeginFrame(width, height, dpiScale);
        b.OpenCol(Style.Default with
        {
            Width = Dimension.Percent(100f),
            Height = Dimension.Percent(100f),
            Padding = Edges.All(24f),
            Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
        });

        b.OpenCol(Style.Default with
        {
            Width = Dimension.Px(220f),
            Height = Dimension.Px(100f),
            Padding = Edges.All(12f),
            Overflow = OverflowMode.Clip,
            BorderRadius = Corners.All(10f),
            BorderWidth = 2f,
            Background = ColorToken.FromTheme(ThemeColorId.Surface),
            BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            ShadowOffsetX = 0f,
            ShadowOffsetY = 8f,
            ShadowBlur = 12f,
            ShadowColor = ColorToken.FromTheme(ThemeColorId.Shadow),
        });

        b.Text(Style.Default with
        {
            FontSize = 20f,
            FontWeight = 700,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        }, "Ravia M0 · GPU"u8);

        // Overflowing red child positioned outside card bounds to assert OverflowMode.Clip.
        b.Box(Style.Default with
        {
            Position = PositionMode.Absolute,
            Inset = new Edges(130f, float.NaN, float.NaN, 10f),
            Width = Dimension.Px(60f),
            Height = Dimension.Px(60f),
            Background = ColorToken.FromRgba(255, 0, 0, 255),
        });

        b.CloseCol();
        b.CloseCol();
    }

    private static (byte R, byte G, byte B, byte A) ReadPixel(byte[] rgba, int stridePixels, int x, int y)
    {
        int idx = ((y * stridePixels) + x) * 4;
        return (rgba[idx], rgba[idx + 1], rgba[idx + 2], rgba[idx + 3]);
    }

    private static void AssertPixelNear(
        byte[] rgba,
        int stridePixels,
        int x,
        int y,
        byte expectedR,
        byte expectedG,
        byte expectedB,
        int tolerance)
    {
        (byte r, byte g, byte b, _) = ReadPixel(rgba, stridePixels, x, y);
        Assert.True(
            Math.Abs(r - expectedR) <= tolerance &&
            Math.Abs(g - expectedG) <= tolerance &&
            Math.Abs(b - expectedB) <= tolerance,
            $"Pixel ({x},{y}) expected ~({expectedR},{expectedG},{expectedB}) ±{tolerance}, got ({r},{g},{b})");
    }

    private static int CountBrightPixelsInRect(byte[] rgba, int stridePixels, int x0, int y0, int w, int h, int minLuma)
    {
        int count = 0;
        for (int y = y0; y < y0 + h; y++)
        {
            for (int x = x0; x < x0 + w; x++)
            {
                (byte r, byte g, byte b, _) = ReadPixel(rgba, stridePixels, x, y);
                if ((r + g + b) / 3 >= minLuma)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static int CountDarkPixelsInRect(byte[] rgba, int stridePixels, int x0, int y0, int w, int h, int maxLuma)
    {
        int count = 0;
        for (int y = y0; y < y0 + h; y++)
        {
            for (int x = x0; x < x0 + w; x++)
            {
                (byte r, byte g, byte b, _) = ReadPixel(rgba, stridePixels, x, y);
                if ((r + g + b) / 3 <= maxLuma)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static nint ObjcGetClass(ReadOnlySpan<byte> nulTerminatedAscii)
    {
        fixed (byte* p = nulTerminatedAscii)
        {
            return ObjcGetClassRaw(p);
        }
    }

    private static nint SelRegisterName(ReadOnlySpan<byte> nulTerminatedAscii)
    {
        fixed (byte* p = nulTerminatedAscii)
        {
            return SelRegisterNameRaw(p);
        }
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_autoreleasePoolPush")]
    private static partial nint ObjcAutoreleasePoolPush();

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_autoreleasePoolPop")]
    private static partial void ObjcAutoreleasePoolPop(nint pool);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")]
    private static partial nint ObjcGetClassRaw(byte* name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static partial nint SelRegisterNameRaw(byte* name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial nint ObjcMsgSend(nint receiver, nint selector);
}
